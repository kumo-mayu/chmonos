using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Xunit;

namespace Chmonos.Core.Tests;

/// <summary>
/// 商品の全件読み込みの控え（<see cref="ItemLoadCache"/>・<c>items.cache</c>）：照らして使う・違う物だけ開く・捨てて全部読む・
/// 書き直す時（全件の読みの後・新しすぎる項目は外す）・書いた物と重なった読み。
/// 「次の起動」は新しい <see cref="ItemRepository"/> で作る。開いた商品のファイルは開き方を差し替えて数える（控えのファイルは数えない）。
/// 書き直しは実時間で待たない（<see cref="ItemRepository.LoadCacheSchedule"/> の待ちを差し替え、<see cref="ItemRepository.RewriteLoadCacheAsync"/> を直に呼ぶ）。
/// </summary>
public sealed class ItemLoadCacheTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bam-item-load-cache-" + Guid.NewGuid().ToString("N"));
    private readonly AppPaths _paths;
    private int _opens;

    public ItemLoadCacheTests()
    {
        _paths = new AppPaths(_root);
        _paths.EnsureCreated();
        JsonStore.s_openForTest.Value = path =>
        {
            Interlocked.Increment(ref _opens);
            return JsonStore.OpenShared(path);
        };
    }

    public void Dispose()
    {
        JsonStore.s_openForTest.Value = null;
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static ItemRecord Item(string id, string name = "商品") => new()
    {
        Id = id,
        Booth = new BoothBlock { Name = name + id },
    };

    /// <summary>次の起動に当たる置き場。書き直しは試験が呼ぶまで走らせず、時計は書いた物が「新しすぎ」にならない先へ進めておく。</summary>
    private ItemRepository Repo(Action? scheduled = null)
    {
        var repo = new ItemRepository(_paths) { UtcNow = () => DateTime.UtcNow.AddMinutes(1) };
        repo.LoadCacheSchedule.Delay = _ =>
        {
            scheduled?.Invoke();
            return new TaskCompletionSource().Task;
        };
        return repo;
    }

    /// <summary>3件を書き、全件を読んで控えを書いた状態を作る。</summary>
    private async Task WithCacheAsync(params string[] ids)
    {
        var writer = Repo();
        foreach (var id in ids)
        {
            await writer.SaveAsync(Item(id));
        }

        await writer.LoadAllAsync();
        await writer.RewriteLoadCacheAsync();
        Assert.True(File.Exists(_paths.ItemLoadCacheFile));
    }

    private async Task<IReadOnlyList<ItemRecord>> LoadAllCountingAsync(ItemRepository repo)
    {
        Interlocked.Exchange(ref _opens, 0);
        return (await repo.LoadAllAsync()).Items;
    }

    private static string NameOf(IEnumerable<ItemRecord> items, string id) => items.Single(item => item.Id == id).Booth!.Name!;

    [Fact]
    public async Task 控えがあれば_次の起動の全件の読みは商品のファイルを開かない()
    {
        await WithCacheAsync("1", "2", "3");

        var items = await LoadAllCountingAsync(Repo());

        Assert.Equal(0, _opens);
        Assert.Equal(["1", "2", "3"], items.Select(item => item.Id).Order(StringComparer.Ordinal));
        Assert.Equal("商品2", NameOf(items, "2"));
    }

    [Fact]
    public async Task 控えが無ければ全部開く()
    {
        var writer = Repo();
        foreach (var id in new[] { "1", "2", "3" })
        {
            await writer.SaveAsync(Item(id));
        }

        var items = await LoadAllCountingAsync(Repo());

        Assert.Equal(3, _opens);
        Assert.Equal(3, items.Count);
    }

    [Theory]
    [InlineData("壊れた中身")]
    [InlineData("{\"version\":1,\"format\":3,\"app\":\"x\"}\n{\"id\":\"1\"")]
    [InlineData("")]
    public async Task 壊れた控えは捨てて全部読む(string content)
    {
        await WithCacheAsync("1", "2", "3");
        File.WriteAllText(_paths.ItemLoadCacheFile, content);

        var items = await LoadAllCountingAsync(Repo());

        Assert.Equal(3, _opens);
        Assert.Equal(3, items.Count);
    }

    [Theory]
    [InlineData("\"version\":1", "\"version\":999")]
    [InlineData("\"format\":", "\"format\":9")]
    [InlineData("\"app\":\"", "\"app\":\"0")]
    public async Task 版の違う控えは捨てて全部読む(string from, string to)
    {
        await WithCacheAsync("1", "2", "3");
        var lines = File.ReadAllLines(_paths.ItemLoadCacheFile);
        Assert.Contains(from, lines[0]);
        lines[0] = lines[0].Replace(from, to);
        File.WriteAllLines(_paths.ItemLoadCacheFile, lines);

        await LoadAllCountingAsync(Repo());

        Assert.Equal(3, _opens);
    }

    [Fact]
    public async Task 日時だけ違う物は開き直して今の中身を返す()
    {
        await WithCacheAsync("1", "2", "3");

        // 外で書き換えた（大きさは同じ・日時が違う）
        var path = _paths.ItemFile("2");
        var text = File.ReadAllText(path).Replace("商品2", "改名2");
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(-30));

        var items = await LoadAllCountingAsync(Repo());

        Assert.Equal(1, _opens);
        Assert.Equal("改名2", NameOf(items, "2"));
        Assert.Equal("商品1", NameOf(items, "1"));
    }

    [Fact]
    public async Task 控えの後にアプリが書いた物は_書き直す前に閉じても次の起動で今の中身を読む()
    {
        await WithCacheAsync("1", "2", "3");
        var app = Repo();
        await app.LoadAllAsync();
        await app.SaveAsync(Item("2", "直した"));

        // 書き直さずに閉じた（控えは書く前の物のまま）
        var items = await LoadAllCountingAsync(Repo());

        Assert.Equal(1, _opens);
        Assert.Equal("直した2", NameOf(items, "2"));
    }

    [Fact]
    public async Task アプリが書いた後に書き直した控えは_書いた中身を開かずに返す()
    {
        await WithCacheAsync("1", "2", "3");
        var app = Repo();
        await app.LoadAllAsync();
        await app.SaveAsync(Item("2", "直した"));
        await app.RewriteLoadCacheAsync();

        var items = await LoadAllCountingAsync(Repo());

        Assert.Equal(0, _opens);
        Assert.Equal("直した2", NameOf(items, "2"));
    }

    [Fact]
    public async Task 更新日時が新しすぎる物は控えに入れない()
    {
        await WithCacheAsync("1", "2", "3");
        var app = Repo();
        await app.LoadAllAsync();
        var written = DateTime.UtcNow.AddMinutes(5);
        File.SetLastWriteTimeUtc(_paths.ItemFile("3"), written);
        await app.LoadAllAsync();

        // 3 が書かれた1秒後を「今」とする：日時の目の中でまた書かれても気付けるよう、3 は入れない（1・2 は数分前に書いた事になる）
        app.UtcNow = () => written.AddSeconds(1);
        await app.RewriteLoadCacheAsync();

        await LoadAllCountingAsync(Repo());
        Assert.Equal(1, _opens);
    }

    [Fact]
    public async Task 外で消した商品は返さず_書き直した控えからも落ちる()
    {
        await WithCacheAsync("1", "2", "3");
        File.Delete(_paths.ItemFile("3"));

        var app = Repo();
        var items = await LoadAllCountingAsync(app);
        Assert.Equal(["1", "2"], items.Select(item => item.Id).Order(StringComparer.Ordinal));

        await app.RewriteLoadCacheAsync();
        Assert.DoesNotContain("\"id\":\"3\"", File.ReadAllText(_paths.ItemLoadCacheFile));
    }

    [Fact]
    public async Task 全件の読みが済むまでは書き直しを始めない()
    {
        await WithCacheAsync("1", "2", "3");
        var scheduled = 0;
        var app = Repo(() => Interlocked.Increment(ref scheduled));

        // 起動の直後に1件書いた：この時の写しは1件だけで、書き直すと3件の控えを1件で潰す
        await app.SaveAsync(Item("2", "直した"));
        Assert.Equal(0, scheduled);

        await app.LoadAllAsync();

        // 予約は裏のスレッド（Task.Run）で待ちに入るので、読み終えた直後には数がまだ 0 の事がある（全テストの負荷の時に落ちた）。
        // 入るまで待つ。10秒は上限で、通る時はすぐ抜ける
        SpinWait.SpinUntil(() => Volatile.Read(ref scheduled) >= 1, TimeSpan.FromSeconds(10));
        Assert.Equal(1, Volatile.Read(ref scheduled));
    }

    [Fact]
    public async Task 読み戻しは先に書いた物を控えの古い物で潰さない()
    {
        await WithCacheAsync("1", "2", "3");
        var app = Repo();

        // 最初の全件の読みの前に書いた（写しには書いた物が入っている）
        await app.SaveAsync(Item("2", "直した"));
        var items = await LoadAllCountingAsync(app);

        // 潰すと、控えの古い日時が今のファイルと合わずに開き直す（中身は合っても1回多く開く）
        Assert.Equal(0, _opens);
        Assert.Equal("直した2", NameOf(items, "2"));
    }

    [Fact]
    public async Task 重なった全件の読みと点検は_控えを1回だけ読み戻して同じ物を返す()
    {
        await WithCacheAsync("1", "2", "3");
        var app = Repo();
        Interlocked.Exchange(ref _opens, 0);

        var check = app.FindUnreadableAsync();
        var reads = await Task.WhenAll(
            app.LoadAllAsync(),
            app.LoadAllAsync(new Progress<int>()),
            app.LoadAllAsync());

        Assert.Empty(await check);
        Assert.Equal(0, _opens);
        Assert.All(reads, result => Assert.Equal(3, result.Items.Count));
        var first = reads[0].Items.Single(item => item.Id == "1");
        Assert.Same(first, reads[1].Items.Single(item => item.Id == "1"));
    }

    [Fact]
    public async Task 読めない商品は控えに入らず_次の起動の点検でも拾う()
    {
        await WithCacheAsync("1", "2");
        File.WriteAllText(_paths.ItemFile("4"), "{ 壊れた");
        var app = Repo();
        await app.LoadAllAsync();
        await app.RewriteLoadCacheAsync();
        Assert.DoesNotContain("\"id\":\"4\"", File.ReadAllText(_paths.ItemLoadCacheFile));

        var unreadable = await Repo().FindUnreadableAsync();

        Assert.Equal(["4"], unreadable.Select(failure => failure.ItemId));
    }
}

using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.Core.Tests;

/// <summary>
/// 起動の読み込みの控え（<see cref="ExtensionSearchCache"/>）：照らして使う・違う物だけ開く・捨てて全部読む・書き直す時と並行。
/// docs/spec/local-api-extensions-search.md「起動の読み込みの控え」。名前空間・欄・商品 ID・値はどれも作り物
/// </summary>
public sealed class ExtensionSearchCacheTests : IDisposable
{
    private const string Ns = "outfit-checker";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-ext-cache-tests", Guid.NewGuid().ToString("N"));

    private readonly AppPaths _paths;

    private DataStore _store;

    // 起動の読み込みが開いた商品（控えで足りなかった物）
    private readonly List<string> _opened = [];

    public ExtensionSearchCacheTests()
    {
        _paths = new AppPaths(_root);
        _paths.EnsureCreated();
        _store = new DataStore(_paths);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ExtensionRepository Repo => _store.Extensions;

    private string CachePath => ExtensionSearchCache.PathOf(_paths, Ns);

    private static ExtensionField Field(string key, string type, bool search = true, bool editable = false) => new()
    {
        Key = key,
        Label = key,
        Type = type,
        Search = search ? true : null,
        Editable = editable ? true : null,
        Options = type == ExtensionFieldTypes.Choice ? [new() { Value = "a", Label = "A" }, new() { Value = "b", Label = "B" }] : null,
    };

    private static ExtensionField[] Fields(string polyType = ExtensionFieldTypes.Number) =>
    [
        Field("poly", polyType),
        Field("grade", ExtensionFieldTypes.Choice),
        Field("made", ExtensionFieldTypes.Date),
        Field("note", ExtensionFieldTypes.Number, search: false),
        Field("tags", ExtensionFieldTypes.TextList, search: false, editable: true),
    ];

    private async Task DeclareAsync(params ExtensionField[] fields)
        => await Repo.ChangeSchemaAsync(Ns, current => (current ?? new ExtensionSchemaFile { Label = "作り物", Software = "作り物の道具" }) with { Fields = fields });

    private async Task PutAsync(string itemId, object values)
    {
        var parsed = JsonSerializer.SerializeToElement(values).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.Ordinal);
        await Repo.ChangeValuesAsync(Ns, ExtensionTarget.Item(itemId)!, (_, _) => new ExtensionValueFile { Values = parsed });
    }

    private string ValueFile(string itemId) => Repo.ValuePath(Ns, ExtensionTarget.Item(itemId)!);

    private ExtensionSearchField Indexed(string key) => Repo.SearchIndex.Current.Field(Ns, key)!;

    /// <summary>アプリを開き直す（新しい置き場で起動の読み込みをし、開いた商品を数える）。</summary>
    private async Task RestartAsync()
    {
        _opened.Clear();
        _store = new DataStore(_paths);
        Repo.AfterSearchIndexRead = target =>
        {
            _opened.Add(target.Key);
            return Task.CompletedTask;
        };
        await Repo.LoadSearchIndexAsync();
    }

    /// <summary>作り物の3件を書き、1回起動して控えを作る。</summary>
    private async Task SeedAsync()
    {
        await DeclareAsync(Fields());
        await PutAsync("9600001", new { poly = 1500.5, grade = "a", made = "2026-12-01", note = 1, tags = new[] { "x" } });
        await PutAsync("9600002", new { poly = 70000, grade = "b", tags = Array.Empty<string>() });
        await PutAsync("9600003", new { note = 2 });
        await PutAsync("9600006", new { poly = 9 });
        await RestartAsync();
    }

    private void AssertSeedValues()
    {
        Assert.True(Indexed("poly").TryGetValue("9600001", out var poly));
        Assert.Equal(1500.5, poly);
        Assert.True(Indexed("grade").TryGetValue("9600002", out var grade));
        Assert.Equal("b", grade);
        Assert.True(Indexed("made").TryGetValue("9600001", out var made));
        Assert.Equal(new DateOnly(2026, 12, 1), made);
        Assert.False(Indexed("poly").TryGetValue("9600003", out _));
        Assert.True(Indexed("tags").IsFilled("9600001"));
        Assert.False(Indexed("tags").IsFilled("9600002"));
        Assert.True(Indexed("poly").IsLoaded);
    }

    [Fact]
    public async Task 控えが無ければ全部開いて控えを作り_次の起動は開かずに同じ値を入れる()
    {
        await SeedAsync();
        Assert.Equal(["9600001", "9600002", "9600003", "9600006"], _opened.Order());
        Assert.True(File.Exists(CachePath));
        AssertSeedValues();

        await RestartAsync();
        Assert.Empty(_opened);
        AssertSeedValues();
    }

    [Fact]
    public async Task 大きさか日時が違う物と増えた物だけ開き_消えた物は値が無い()
    {
        await SeedAsync();

        // 読み込みをしていない置き場（アプリの外で書いたのと同じ：控えは直さない）
        _store = new DataStore(_paths);

        // 日時だけが違う：大きさが同じ値に書き直し、日時は控えと違う決まった値にする（書いた時刻の差に頼らない）
        var sameLength = File.ReadAllBytes(ValueFile("9600001")).Length;
        await PutAsync("9600001", new { poly = 1600.5, grade = "a", made = "2026-12-01", note = 1, tags = new[] { "x" } });
        Assert.Equal(sameLength, File.ReadAllBytes(ValueFile("9600001")).Length);
        File.SetLastWriteTimeUtc(ValueFile("9600001"), new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        // 大きさだけが違う：書いた後に日時を控えの時の値へ戻す
        var cachedTime = File.GetLastWriteTimeUtc(ValueFile("9600006"));
        await PutAsync("9600006", new { poly = 123456.25 });
        File.SetLastWriteTimeUtc(ValueFile("9600006"), cachedTime);

        await PutAsync("9600004", new { poly = 5 });
        File.Delete(ValueFile("9600002"));

        // 写しから戻した物：中身は前と違い、日時は控えより古い（比べるのは「等しいか」で「新しいか」ではない）
        File.WriteAllText(ValueFile("9600003"), """{"values":{"poly":7}}""");
        File.SetLastWriteTimeUtc(ValueFile("9600003"), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        await RestartAsync();
        Assert.Equal(["9600001", "9600003", "9600004", "9600006"], _opened.Order());
        Assert.True(Indexed("poly").TryGetValue("9600001", out var changed));
        Assert.Equal(1600.5, changed);
        Assert.True(Indexed("poly").TryGetValue("9600006", out var resized));
        Assert.Equal(123456.25, resized);
        Assert.True(Indexed("poly").TryGetValue("9600003", out var restored));
        Assert.Equal(7.0, restored);
        Assert.True(Indexed("poly").TryGetValue("9600004", out var added));
        Assert.Equal(5.0, added);
        Assert.False(Indexed("grade").TryGetValue("9600002", out _));

        // 開いた物で控えを作り直したので、次は開かない
        await RestartAsync();
        Assert.Empty(_opened);
    }

    public static TheoryData<string> BrokenCaches => new()
    {
        "壊れた",
        "版が違う",
        "列が欠けた",
    };

    [Theory]
    [MemberData(nameof(BrokenCaches))]
    public async Task 控えが読めない時は捨てて全部開き_検索は壊れず控えを作り直す(string broken)
    {
        await SeedAsync();
        switch (broken)
        {
            case "壊れた":
                File.WriteAllText(CachePath, "{\"version\":2,\"ids\":[");
                break;
            case "版が違う":
                File.WriteAllText(CachePath, File.ReadAllText(CachePath).Replace("\"version\":2", "\"version\":1"));
                break;
            default:
                File.WriteAllText(CachePath, File.ReadAllText(CachePath).Replace("\"ticks\":[", "\"ticksGone\":["));
                break;
        }

        await RestartAsync();
        Assert.Equal(4, _opened.Count);
        AssertSeedValues();
        Assert.False(Repo.SearchIndex.Current.HasFailed);

        await RestartAsync();
        Assert.Empty(_opened);
        AssertSeedValues();
    }

    [Fact]
    public async Task 宣言の欄の型が変わったら控えを捨てて全部開く()
    {
        await SeedAsync();

        _store = new DataStore(_paths);
        await DeclareAsync(Fields(polyType: ExtensionFieldTypes.Text));

        await RestartAsync();
        Assert.Equal(4, _opened.Count);

        // 数の値は文字の欄には型が合わないので持たない（控えの数を使っていない）
        Assert.False(Indexed("poly").TryGetValue("9600001", out _));
    }

    [Fact]
    public async Task 書き込みの後は間を置いてまとめて書き直し_次の起動は開かない()
    {
        await SeedAsync();
        var delays = 0;
        var never = new TaskCompletionSource();
        Repo.SearchCacheSchedule.Delay = _ =>
        {
            Interlocked.Increment(ref delays);
            return never.Task;
        };
        var before = File.ReadAllBytes(CachePath);

        await PutAsync("9600001", new { poly = 1 });
        await PutAsync("9600002", new { poly = 2 });
        await PutAsync("9600005", new { poly = 3 });

        // 書くたびには書き直さない。待ちは最初の書き込みの1回だけで、間の書き込みはそこにまとめる（いつ書くかは CacheRewriteScheduleTests）。
        // 待ちは裏のスレッド（Task.Run）で入るので、入るまで待ってから数える（10秒は上限で、通る時はすぐ抜ける）
        SpinWait.SpinUntil(() => Volatile.Read(ref delays) >= 1, TimeSpan.FromSeconds(10));
        Assert.Equal(1, Volatile.Read(ref delays));
        Assert.Equal(before, File.ReadAllBytes(CachePath));

        // 間が過ぎた（試験が時を決める）
        await Repo.RewriteStaleSearchCachesAsync();
        Assert.NotEqual(before, File.ReadAllBytes(CachePath));

        await RestartAsync();
        Assert.Empty(_opened);
        Assert.True(Indexed("poly").TryGetValue("9600005", out var value));
        Assert.Equal(3.0, value);
    }

    [Fact]
    public async Task アプリが書いた商品は_大きさと日時が控えと同じでも書き直しで開く()
    {
        await SeedAsync();
        Repo.SearchCacheSchedule.Delay = _ => new TaskCompletionSource().Task;

        // 日時の目が粗い置き場で、控えと同じ目の中に同じ大きさの値を書き直したのと同じ形を作る
        var cachedTime = File.GetLastWriteTimeUtc(ValueFile("9600001"));
        await PutAsync("9600001", new { poly = 1600.5, grade = "a", made = "2026-12-01", note = 1, tags = new[] { "x" } });
        File.SetLastWriteTimeUtc(ValueFile("9600001"), cachedTime);

        await Repo.RewriteStaleSearchCachesAsync();
        await RestartAsync();
        Assert.Empty(_opened);
        Assert.True(Indexed("poly").TryGetValue("9600001", out var value));
        Assert.Equal(1600.5, value);
    }

    [Fact]
    public async Task 控えを読んだ後_錠を取る前に書いた値を_控えの古い値で上書きしない()
    {
        await SeedAsync();

        _store = new DataStore(_paths);
        Task? write = null;
        Repo.AfterSearchCacheRead = async _ =>
        {
            // 控えは前の値 1500.5 を持っている。ここで書いた値は、列挙が錠の中なら日時の違いで開き直される
            write = PutAsync("9600001", new { poly = 2 });
            await write;
        };
        await Repo.LoadSearchIndexAsync();
        await write!;

        Assert.True(Indexed("poly").TryGetValue("9600001", out var value));
        Assert.Equal(2.0, value);
    }

    [Fact]
    public async Task 検索できるだけのURLの欄も_控えから読んだ起動で候補の材料が欠けない()
    {
        // 控えは持つ欄の生の値を書き、欄の印（型・search・editable）は候補を持つかで変わらない。
        // 候補を持つ欄を広げる前に書いた控え（同じ版・同じ欄の印）から読んでも、URL と書いた時（ファイルの日時）が入る
        await DeclareAsync(Field("page", ExtensionFieldTypes.Url));
        await PutAsync("9600001", new { page = "https://example.com/a" });
        await RestartAsync();
        Assert.Equal("https://example.com/a", Indexed("page").Urls!["9600001"].Url);

        await RestartAsync();
        Assert.Empty(_opened);
        var use = Indexed("page").Urls!["9600001"];
        Assert.Equal("https://example.com/a", use.Url);
        Assert.Equal(File.GetLastWriteTimeUtc(ValueFile("9600001")).Ticks, use.Ticks);
    }
}

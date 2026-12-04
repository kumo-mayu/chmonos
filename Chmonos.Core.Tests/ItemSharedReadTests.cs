using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Xunit;

namespace Chmonos.Core.Tests;

/// <summary>
/// 重なった全件の読み込みが1本の読みに乗る事（<see cref="ItemRepository"/> の ReadAllSharedAsync）と、
/// 同時に読んだ1件が控えと同じ実体を返す事。
/// 起動の直後は全件の読み込みが最大5本重なり、控えが空のうちはどれも全部のファイルを自分で読んでいた（2026-12-04 の洗い出し）。
///
/// 重なりは時間で作らない。開き方を差し替えて（<see cref="JsonStore.s_openForTest"/>）最初の1回を止め、
/// 止めている間に次の呼び出しを始める。
/// </summary>
public sealed class ItemSharedReadTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bam-item-shared-" + Guid.NewGuid().ToString("N"));
    private readonly AppPaths _paths;

    public ItemSharedReadTests()
    {
        _paths = new AppPaths(_root);
        _paths.EnsureCreated();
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

    /// <summary>
    /// 最初に開く1回だけを、開いた後で止める。止まった事を <see cref="Entered"/> で知らせ、<see cref="Release"/> で進める。
    /// 開いた回数も数える。
    /// </summary>
    private sealed class BlockFirstOpen
    {
        private readonly ManualResetEventSlim _gate = new(false);
        private int _opens;

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Opens => Volatile.Read(ref _opens);

        public FileStream Open(string path)
        {
            var stream = JsonStore.OpenShared(path);
            if (Interlocked.Increment(ref _opens) == 1)
            {
                Entered.SetResult();
                _gate.Wait();
            }

            return stream;
        }

        public void Release() => _gate.Set();
    }

    [Fact]
    public async Task 最中の全件の読みに_後から呼んだ読み込みと点検が乗る()
    {
        var writer = new ItemRepository(_paths);
        foreach (var id in new[] { "1", "2", "3" })
        {
            await writer.SaveAsync(Item(id));
        }

        // 控えが空の別の入れ物（起動の直後と同じ）
        var repo = new ItemRepository(_paths);
        var block = new BlockFirstOpen();
        JsonStore.s_openForTest.Value = block.Open;

        var first = repo.LoadAllAsync();
        await block.Entered.Task;
        var second = repo.LoadAllAsync();
        var misnamed = repo.FindMisnamedAsync();
        var unreadable = repo.FindUnreadableAsync();
        block.Release();

        var a = await first;
        var b = await second;
        Assert.Empty(await misnamed);
        Assert.Empty(await unreadable);

        Assert.Equal(3, a.Items.Count);
        Assert.Equal(3, block.Opens);
        Assert.All(a.Items, item => Assert.Same(item, b.Items.Single(other => other.Id == item.Id)));
    }

    [Fact]
    public async Task 乗った所の取り消しでは_共有の読みは止まらない()
    {
        var writer = new ItemRepository(_paths);
        await writer.SaveAsync(Item("1"));
        await writer.SaveAsync(Item("2"));

        var repo = new ItemRepository(_paths);
        var block = new BlockFirstOpen();
        JsonStore.s_openForTest.Value = block.Open;

        using var cancel = new CancellationTokenSource();
        var first = repo.LoadAllAsync(cancellationToken: cancel.Token);
        await block.Entered.Task;
        var second = repo.LoadAllAsync();
        cancel.Cancel();
        block.Release();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Equal(2, (await second).Items.Count);
    }

    /// <summary>
    /// 書いた後に呼んだ読み込みは、書く前に始まった読みに乗らない（書いた物が見えなくなる）。
    /// 止めた読みは書く前の中身を開いたままにしておく。
    /// </summary>
    [Fact]
    public async Task 読みの最中に商品を書いたら_後から呼んだ読み込みは乗らずに新しい物を返す()
    {
        var writer = new ItemRepository(_paths);
        await writer.SaveAsync(Item("1", "前"));

        var repo = new ItemRepository(_paths);
        var block = new BlockFirstOpen();
        JsonStore.s_openForTest.Value = block.Open;

        var first = repo.LoadAllAsync();
        await block.Entered.Task;
        await repo.SaveAsync(Item("1", "後"));
        var second = repo.LoadAllAsync();
        block.Release();

        // 止めた読みは書く前に開いたので、前の中身のまま（乗ると後から呼んだ所もこれを受け取る）
        Assert.Equal("前1", (await first).Items.Single().Booth.Name);
        Assert.Equal("後1", (await second).Items.Single().Booth.Name);
    }

    /// <summary>同じファイルを同時に読んだ1件は、先に控えた方の実体を返す（同じ中身の実体を二重に持たない）。</summary>
    [Fact]
    public async Task 同時に読んだ1件は_先に控えた実体を返す()
    {
        var writer = new ItemRepository(_paths);
        await writer.SaveAsync(Item("1"));

        var repo = new ItemRepository(_paths);
        var block = new BlockFirstOpen();
        JsonStore.s_openForTest.Value = block.Open;

        var slow = Task.Run(() => repo.LoadAsync("1"));
        await block.Entered.Task;
        var fast = await repo.LoadAsync("1");
        block.Release();

        Assert.Same(fast, await slow);
    }
}

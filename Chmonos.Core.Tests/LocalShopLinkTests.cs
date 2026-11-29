using System.Text.Json;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Xunit;

namespace Chmonos.Core.Tests;

/// <summary>
/// 手元のショップ（local- の鍵）を BOOTH のショップへ紐付ける（ユーザ判断 2026-11-28）。商品・星とメモ・外のソフトの情報を移し、
/// 移す先に既にある物は移す先を残して元の鍵に残す。やりかけの記録で囲み、止まったら続きを当てる。
/// 商品は数件だけ作る（大量に作ると試験が重くなる）。
/// </summary>
public sealed class LocalShopLinkTests : IDisposable
{
    private const string ShopName = "手元の店";
    private const string To = "sampleshop";
    private const string Url = "https://sampleshop.booth.pm/";
    private const string Ns1 = "outfit-checker";
    private const string Ns2 = "other-tool";

    private static readonly string From = LocalShopKey.For(ShopName);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "bam-shoplink-" + Guid.NewGuid().ToString("N"));
    private readonly DataStore _store;

    public LocalShopLinkTests()
    {
        var paths = new AppPaths(_root);
        paths.EnsureCreated();
        _store = new DataStore(paths);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private LocalShopLinker Linker() => new(_store.Items, _store.ShopNotes, _store.Extensions);

    private CommandHandler Handler() => new(null!, null!)
    {
        PendingOperations = _store.PendingOperations,
        ShopLinker = Linker(),
        Extensions = _store.Extensions,
    };

    private PendingOperationRunner Runner() => new(_store.PendingOperations, null!, null, null, null, null, _store.Extensions, Linker());

    private Task SaveItemAsync(string id, string shopName, string? memo = null) => _store.Items.SaveAsync(new ItemRecord
    {
        Id = id,
        Booth = new BoothBlock(),
        Local = new LocalBlock { Memo = memo, Shop = new LocalShop { Name = shopName, Subdomain = LocalShopKey.For(shopName) } },
    });

    private async Task<LocalShop?> ShopOfAsync(string id) => (await _store.Items.LoadAsync(id))?.Local.Shop;

    private Task NoteAsync(string key, bool favorite, string? memo)
        => _store.ShopNotes.UpdateAsync(list => [.. list, new ShopNoteRecord { Subdomain = key, NameHint = ShopName, IsFavorite = favorite, Memo = memo }]);

    private Task ValueAsync(string ns, string key, int value)
        => _store.Extensions.ChangeValuesAsync(ns, ExtensionTarget.Shop(key)!, (_, _) => new ExtensionValueFile { Values = { ["a"] = JsonSerializer.SerializeToElement(value) } });

    private int? ValueOf(string ns, string key)
        => _store.Extensions.LoadValues(ns, ExtensionTarget.Shop(key)!)?.Values["a"].GetInt32();

    [Fact]
    public async Task 紐付け_その鍵の商品と星とメモと値を移す()
    {
        await SaveItemAsync("local-aaaa0001", ShopName, memo: "商品のメモ");
        await SaveItemAsync("local-aaaa0002", ShopName);
        await SaveItemAsync("local-aaaa0003", "別の手元の店");
        await NoteAsync(From, favorite: true, memo: "店のメモ");
        await ValueAsync(Ns1, From, 1);
        await _store.Extensions.ChangeMemoAsync(Ns1, ExtensionTarget.Shop(From)!, _ => new ExtensionMemoFile { Memo = JsonSerializer.SerializeToElement("印") });

        var result = await Handler().ExecuteAsync(new UiCommand.LinkLocalShop(From, " " + Url + " "));

        var outcome = Assert.IsType<CommandResult.LocalShopLinked>(result).Outcome;
        Assert.Equal(["local-aaaa0001", "local-aaaa0002"], outcome.MovedItemIds);
        Assert.False(outcome.MemoKept);
        Assert.Empty(outcome.KeptNamespaces);

        var moved = await ShopOfAsync("local-aaaa0001");
        Assert.Equal(To, moved!.Subdomain);
        Assert.Equal(Url, moved.Url);
        Assert.Equal(ShopName, moved.Name);
        Assert.Equal("商品のメモ", (await _store.Items.LoadAsync("local-aaaa0001"))!.Local.Memo);
        Assert.Equal(To, (await ShopOfAsync("local-aaaa0002"))!.Subdomain);
        Assert.Equal(LocalShopKey.For("別の手元の店"), (await ShopOfAsync("local-aaaa0003"))!.Subdomain);

        var notes = _store.ShopNotes.Load();
        var note = Assert.Single(notes);
        Assert.Equal(To, note.Subdomain);
        Assert.True(note.IsFavorite);
        Assert.Equal("店のメモ", note.Memo);
        Assert.Equal(ShopName, note.NameHint);
        Assert.Equal(notes, outcome.Notes);

        Assert.Equal(1, ValueOf(Ns1, To));
        Assert.Null(ValueOf(Ns1, From));
        Assert.NotNull(_store.Extensions.LoadMemo(Ns1, ExtensionTarget.Shop(To)!));
        Assert.Empty(_store.PendingOperations.Load());
    }

    /// <summary>移す先に星・メモ・値が既にあれば移す先を残し、元の鍵に残す（ユーザ判断 2026-11-28「A」）。星とメモ・名前空間はそれぞれで決める。</summary>
    [Fact]
    public async Task 紐付け_移す先にある物は移す先を残し元の鍵に残す()
    {
        await SaveItemAsync("local-aaaa0001", ShopName);
        await NoteAsync(From, favorite: true, memo: "元のメモ");
        await NoteAsync(To, favorite: false, memo: "先のメモ");
        await ValueAsync(Ns1, From, 1);
        await ValueAsync(Ns1, To, 2);
        await ValueAsync(Ns2, From, 3);

        var outcome = Assert.IsType<CommandResult.LocalShopLinked>(await Handler().ExecuteAsync(new UiCommand.LinkLocalShop(From, Url))).Outcome;

        Assert.True(outcome.MemoKept);
        Assert.Equal([Ns1], outcome.KeptNamespaces);

        var notes = _store.ShopNotes.Load();
        var target = ShopNotes.Of(notes, To)!;
        Assert.True(target.IsFavorite);
        Assert.Equal("先のメモ", target.Memo);
        var source = ShopNotes.Of(notes, From)!;
        Assert.False(source.IsFavorite);
        Assert.Equal("元のメモ", source.Memo);

        Assert.Equal(2, ValueOf(Ns1, To));
        Assert.Equal(1, ValueOf(Ns1, From));
        Assert.Equal(3, ValueOf(Ns2, To));
        Assert.Null(ValueOf(Ns2, From));
    }

    /// <summary>
    /// 紐付けで移した値は、元と先の両方を「chmonos」が変えたと知らせる。移す先を残して元に残した名前空間は、どちらの値も変わらないので知らせない
    /// （ユーザ判断 2026-11-29。前は画面からの紐付けの値が変化の知らせに流れなかった）
    /// </summary>
    [Fact]
    public async Task 紐付け_移した値は元と先を知らせ_元に残した名前空間は知らせない()
    {
        await SaveItemAsync("local-aaaa0001", ShopName);
        await ValueAsync(Ns1, From, 1);
        await ValueAsync(Ns1, To, 2);
        await ValueAsync(Ns2, From, 3);
        var seen = new List<ExtensionValueChange>();
        _store.Extensions.ValuesChanged += change => { lock (seen) { seen.Add(change); } };

        Assert.IsType<CommandResult.LocalShopLinked>(await Handler().ExecuteAsync(new UiCommand.LinkLocalShop(From, Url)));

        Assert.Equal(
            [new ExtensionValueChange(Ns2, ExtensionTarget.Shop(From)!, ExtensionWriters.Chmonos), new ExtensionValueChange(Ns2, ExtensionTarget.Shop(To)!, ExtensionWriters.Chmonos)],
            seen);
    }

    /// <summary>商品 ID の付け替えは今までどおり、移す先を残した名前空間の元を消す（ショップの付け替えだけが元を残す）。</summary>
    [Fact]
    public async Task 値の移し_商品IDの付け替えの既定は元を消す()
    {
        var from = ExtensionTarget.Shop(From)!;
        var to = ExtensionTarget.Shop(To)!;
        await ValueAsync(Ns1, From, 1);
        await ValueAsync(Ns1, To, 2);

        Assert.Equal([Ns1], await _store.Extensions.MoveTargetAsync(from, to));

        Assert.Null(ValueOf(Ns1, From));
        Assert.Equal(2, ValueOf(Ns1, To));
    }

    [Theory]
    [InlineData("https://local-1234abcd.booth.pm/")]
    [InlineData("https://example.com/")]
    [InlineData("")]
    public async Task 紐付け_BOOTHのショップのURLでなければ記録を書かずに断る(string url)
    {
        await SaveItemAsync("local-aaaa0001", ShopName);

        var failed = Assert.IsType<CommandResult.Failed>(await Handler().ExecuteAsync(new UiCommand.LinkLocalShop(From, url)));

        Assert.Equal(LocalShopLinker.UnreadableUrl, failed.Message);
        Assert.Equal(From, (await ShopOfAsync("local-aaaa0001"))!.Subdomain);
        Assert.False(File.Exists(_store.PendingOperations.Path));
    }

    [Fact]
    public async Task 紐付け_元が手元のショップでなければ断る()
    {
        var failed = Assert.IsType<CommandResult.Failed>(await Handler().ExecuteAsync(new UiCommand.LinkLocalShop("othershop", Url)));
        Assert.Equal(LocalShopLinker.NotLocal, failed.Message);
    }

    [Fact]
    public async Task 紐付け_記録を書けなければ始めない()
    {
        await SaveItemAsync("local-aaaa0001", ShopName);
        await NoteAsync(From, favorite: true, memo: null);
        Directory.CreateDirectory(_store.PendingOperations.Path);

        Assert.IsType<CommandResult.Failed>(await Handler().ExecuteAsync(new UiCommand.LinkLocalShop(From, Url)));

        Assert.Equal(From, (await ShopOfAsync("local-aaaa0001"))!.Subdomain);
        Assert.True(ShopNotes.Of(_store.ShopNotes.Load(), From)!.IsFavorite);
    }

    /// <summary>
    /// 止まった紐付けは次の起動で続ける。移すのは記録に載った商品だけ（止まった後に同じ名前で作った商品は動かさない）。
    /// 同じ記録を2回当てても同じ結果。
    /// </summary>
    [Fact]
    public async Task 紐付け_止まった続きは記録した商品だけを移し何回当てても同じ()
    {
        // 1件目は移し終え、2件目はまだ・星とメモと値はまだ、で止まった様子
        await _store.Items.SaveAsync(new ItemRecord
        {
            Id = "local-aaaa0001",
            Booth = new BoothBlock(),
            Local = new LocalBlock { Shop = new LocalShop { Name = ShopName, Subdomain = To, Url = Url } },
        });
        await SaveItemAsync("local-aaaa0002", ShopName);
        await SaveItemAsync("local-aaaa0003", ShopName);
        await NoteAsync(From, favorite: true, memo: "店のメモ");
        await ValueAsync(Ns1, From, 1);

        for (var round = 0; round < 2; round++)
        {
            await _store.PendingOperations.UpdateAsync(list => [.. list, new PendingOperation
            {
                Id = Guid.NewGuid().ToString("N"),
                Kind = PendingOperationKind.LinkLocalShop,
                StartedAt = DateTimeOffset.Now,
                ShopFrom = From,
                ShopTo = To,
                ShopUrl = Url,
                ShopItems = ["local-aaaa0001", "local-aaaa0002"],
            }]);

            Assert.Equal(1, await Runner().ResumeAsync());

            Assert.Equal(To, (await ShopOfAsync("local-aaaa0001"))!.Subdomain);
            Assert.Equal(To, (await ShopOfAsync("local-aaaa0002"))!.Subdomain);
            Assert.Equal(From, (await ShopOfAsync("local-aaaa0003"))!.Subdomain);
            var note = Assert.Single(_store.ShopNotes.Load());
            Assert.Equal(To, note.Subdomain);
            Assert.Equal("店のメモ", note.Memo);
            Assert.Equal(1, ValueOf(Ns1, To));
            Assert.Null(ValueOf(Ns1, From));
            Assert.Empty(_store.PendingOperations.Load());
        }
    }

    /// <summary>始めた後に人が別のショップへ直した商品は、錠の中の今の値で見て戻さない。</summary>
    [Fact]
    public async Task 紐付け_始めた後に別のショップへ直した商品は動かさない()
    {
        await SaveItemAsync("local-aaaa0001", ShopName);
        var holders = await Linker().HoldersAsync(From, CancellationToken.None);
        await _store.Items.ChangeLocalAsync(
            "local-aaaa0001",
            local => local with { Shop = new LocalShop { Name = "直した店", Subdomain = LocalShopKey.For("直した店") } },
            [LocalField.Shop]);

        var outcome = await Linker().RunAsync(From, To, Url, holders, CancellationToken.None);

        Assert.Empty(outcome.MovedItemIds);
        Assert.Equal(LocalShopKey.For("直した店"), (await ShopOfAsync("local-aaaa0001"))!.Subdomain);
    }

    [Fact]
    public void 星とメモの移し_移す物が無ければ書かない()
    {
        var now = DateTimeOffset.Now;
        IReadOnlyList<ShopNoteRecord> records =
        [
            new ShopNoteRecord { Subdomain = From, Memo = "元のメモ" },
            new ShopNoteRecord { Subdomain = To, Memo = "先のメモ" },
        ];

        var (changed, kept) = ShopNotes.Move(records, From, To, now);

        Assert.Null(changed);
        Assert.True(kept);
        Assert.Equal((null, false), ShopNotes.Move([], From, To, now));
    }
}

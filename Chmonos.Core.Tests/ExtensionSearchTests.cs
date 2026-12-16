using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.Core.Tests;

/// <summary>
/// 拡張の検索：メモリに持つ欄（<see cref="ExtensionSearchIndex"/>）と、拡張の条件（<see cref="ExtensionCondition"/>）。
/// docs/spec/local-api-extensions-search.md。名前空間・欄・商品 ID・値はどれも作り物
/// </summary>
public sealed class ExtensionSearchTests : IDisposable
{
    private const string Ns = "outfit-checker";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-ext-search-tests", Guid.NewGuid().ToString("N"));

    private DataStore _store;

    public ExtensionSearchTests()
    {
        new AppPaths(_root).EnsureCreated();
        _store = new DataStore(new AppPaths(_root));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ExtensionRepository Repo => _store.Extensions;

    private static ExtensionField Field(string key, string type, bool search = true, bool editable = false) => new()
    {
        Key = key,
        Label = key,
        Type = type,
        Search = search ? true : null,
        Editable = editable ? true : null,
        Options = type == ExtensionFieldTypes.Choice ? [new() { Value = "a", Label = "A" }, new() { Value = "b", Label = "B" }] : null,
    };

    /// <summary>数・真偽・選択肢は search、メモ代わりの数は持たない、人が直す文字の一覧は editable だけ。</summary>
    private static ExtensionField[] Fields(bool polySearch = true) =>
    [
        Field("poly", ExtensionFieldTypes.Number, search: polySearch),
        Field("fits", ExtensionFieldTypes.Bool),
        Field("grade", ExtensionFieldTypes.Choice),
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

    private ExtensionSearchField? Indexed(string key) => Repo.SearchIndex.Current.Field(Ns, key);

    /// <summary>作り物の3件を書いてから、新しい置き場で起動の読み込みをする。</summary>
    private async Task SeedAndLoadAsync()
    {
        await DeclareAsync(Fields());
        await PutAsync("9600001", new { poly = 1500.5, fits = true, grade = "a", note = 1, tags = new[] { "x" } });
        await PutAsync("9600002", new { poly = 70000, fits = false, grade = "b", tags = Array.Empty<string>() });
        await PutAsync("9600003", new { note = 2 });
        _store = new DataStore(new AppPaths(_root));
        await Repo.LoadSearchIndexAsync();
    }

    [Fact]
    public async Task 起動で読むのは_searchの欄の値とeditableの欄の値がある商品だけ()
    {
        await SeedAndLoadAsync();

        var view = Repo.SearchIndex.Current;
        Assert.True(view.IsReady);
        Assert.True(Indexed("poly")!.TryGetValue("9600001", out var poly));
        Assert.Equal(1500.5, poly);
        Assert.True(Indexed("fits")!.TryGetValue("9600002", out var fits));
        Assert.Equal(false, fits);
        Assert.True(Indexed("grade")!.TryGetValue("9600002", out var grade));
        Assert.Equal("b", grade);
        Assert.False(Indexed("poly")!.TryGetValue("9600003", out _));

        // search の無い欄は持たない。editable だけの欄は値を持たず、値のある商品だけ（空の一覧は未入力）
        Assert.Null(Indexed("note"));
        Assert.Null(Indexed("tags")!.Values);
        Assert.True(Indexed("tags")!.IsFilled("9600001"));
        Assert.False(Indexed("tags")!.IsFilled("9600002"));
    }

    [Fact]
    public async Task 書いた_消した_移した_宣言を変えた時に_持つ物を合わせる()
    {
        await SeedAndLoadAsync();

        await PutAsync("9600003", new { poly = 10 });
        Assert.True(Indexed("poly")!.TryGetValue("9600003", out var written));
        Assert.Equal(10.0, written);

        await Repo.DeleteTargetAsync(ExtensionTarget.Item("9600003")!);
        Assert.False(Indexed("poly")!.TryGetValue("9600003", out _));

        await Repo.MoveTargetAsync(ExtensionTarget.Item("9600001")!, ExtensionTarget.Item("9600004")!);
        Assert.False(Indexed("poly")!.TryGetValue("9600001", out _));
        Assert.True(Indexed("poly")!.TryGetValue("9600004", out _));

        // search を外すと捨てる。宣言から外して隠した欄は無い物と数える
        await DeclareAsync(Fields(polySearch: false));
        Assert.Null(Indexed("poly"));
        await DeclareAsync(Fields().Where(field => field.Key != "fits").ToArray());
        Assert.Null(Indexed("fits"));

        // 付け直すと裏で読み、読み終えると値が戻る
        var loaded = new TaskCompletionSource();
        Repo.SearchIndex.Loaded += () =>
        {
            if (Indexed("poly") is { IsLoaded: true })
            {
                loaded.TrySetResult();
            }
        };
        await DeclareAsync(Fields());
        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(Indexed("poly")!.TryGetValue("9600004", out var moved));
        Assert.Equal(1500.5, moved);

        await Repo.DeleteNamespaceValuesAsync(Ns, ExtensionWriters.User);
        Assert.False(Indexed("poly")!.TryGetValue("9600004", out _));
        Assert.False(Indexed("tags")!.IsFilled("9600004"));
    }

    /// <summary>付け直した欄の裏の読み込みが予期しない例外で止まっても、失敗の印を付ける（「読み込んでいます」のままにしない）</summary>
    [Fact]
    public async Task 付け直した欄の読み込みが予期しない例外で止まっても_失敗の印を付ける()
    {
        await SeedAndLoadAsync();
        await DeclareAsync(Fields(polySearch: false));
        Assert.Null(Indexed("poly"));

        Repo.AfterSearchIndexRead = _ => throw new InvalidOperationException("作り物の予期しない例外");
        var failed = new TaskCompletionSource();
        Repo.SearchIndex.Loaded += () =>
        {
            if (Indexed("poly") is { IsFailed: true })
            {
                failed.TrySetResult();
            }
        };
        await DeclareAsync(Fields());
        await failed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(Indexed("poly")!.IsLoaded);
    }

    [Fact]
    public async Task 起動の読み込みの途中に書いた値を_古い値で上書きしない()
    {
        await DeclareAsync(Fields());
        await PutAsync("9600001", new { poly = 1 });
        _store = new DataStore(new AppPaths(_root));

        // 読み込みが 9600001 を読む所で、同じ商品へ新しい値を書く。読み込みは付け先ごとに錠を取るので、書き込みは読み込みの後に入る
        // （錠を取らずに読むと、書き込みが先に済み、その後で読み込みが古い値 1 を入れてしまう）
        Task? write = null;
        Repo.AfterSearchIndexRead = async target =>
        {
            if (write is null && target.Key == "9600001")
            {
                write = PutAsync("9600001", new { poly = 2 });
                await Task.WhenAny(write, Task.Delay(500));
            }
        };
        await Repo.LoadSearchIndexAsync();
        await write!;

        Assert.True(Indexed("poly")!.TryGetValue("9600001", out var value));
        Assert.Equal(2.0, value);
    }

    // ---- 条件 ----

    private static ItemRecord Item(string id) => new() { Id = id, Booth = new BoothBlock { Name = "作り物の商品" } };

    private static readonly ItemRecord[] Items = [Item("9600001"), Item("9600002"), Item("9600003")];

    private string[] Hits(SearchModuleState state, bool exclude = false, ExtensionSearchView? view = null, AvatarRegistry? avatars = null)
    {
        var context = new SearchModuleContext(
            () => AvatarCompatibilityIndex.Build(avatars ?? new AvatarRegistry()), ModificationUsage.Empty, RecentTimes.Empty, null, DateTimeOffset.Now)
        {
            Items = Items,
            Extensions = view ?? Repo.SearchIndex.Current,
        };
        var condition = SearchModuleConditions.Build(state, context)!;
        Assert.True(condition.IsActive);
        return Items.Where(item => exclude ? condition.MatchesExcluded(item, context) : condition.Matches(item, context)).Select(item => item.Id).ToArray();
    }

    private static SearchModuleState State(string key, string ns = Ns) => new()
    {
        Kind = nameof(SearchModuleKind.Extension),
        Fields = [ExtensionCondition.Reference(ns, key)],
    };

    [Fact]
    public async Task 数は小数の境で照らし_記録の無い商品は切り替えで出す()
    {
        await SeedAndLoadAsync();

        Assert.Equal(["9600001"], Hits(State("poly") with { Min = "1500.5", Max = "2000" }));
        Assert.Equal(["9600002"], Hits(State("poly") with { Min = "1500.6", MaxEnabled = false }));

        // 足しただけ（値で絞らない）でも、既定は記録のある商品だけ
        Assert.Equal(["9600001", "9600002"], Hits(State("poly") with { MinEnabled = false, MaxEnabled = false }));
        Assert.Equal(["9600003"], Hits(State("poly") with { MinEnabled = false, MaxEnabled = false, ShowMatched = false, ShowUnspecified = true }));
        Assert.Equal(["9600001", "9600003"], Hits(State("poly") with { Max = "2000", MinEnabled = false, ShowUnspecified = true }));

        // 両方外した形は作らない（記録のある商品に戻す）
        Assert.Equal(["9600001", "9600002"], Hits(State("poly") with { MinEnabled = false, MaxEnabled = false, ShowMatched = false }));

        // 除く時は、値のある商品のうち当たらない物だけ（値の無い商品は範囲の外とは言えない）
        Assert.Equal(["9600002"], Hits(State("poly") with { Max = "2000", MinEnabled = false }, exclude: true));
        Assert.Equal(["9600002"], Hits(State("poly") with { Max = "2000", MinEnabled = false, ShowUnspecified = true }, exclude: true));
    }

    [Fact]
    public async Task 真偽は三項_選択肢はORとAND()
    {
        await SeedAndLoadAsync();

        Assert.Equal(["9600001"], Hits(State("fits") with { Choice = ExtensionCondition.YesKey }));
        Assert.Equal(["9600002"], Hits(State("fits") with { Choice = ExtensionCondition.NoKey }));
        Assert.Equal(["9600001", "9600002"], Hits(State("fits") with { Choice = SearchModuleConditions.BothKey }));
        Assert.Equal(["9600002"], Hits(State("fits") with { Choice = ExtensionCondition.YesKey }, exclude: true));

        Assert.Equal(["9600002"], Hits(State("grade") with { Items = ["b"] }));
        Assert.Equal(["9600001", "9600002"], Hits(State("grade") with { Items = ["a", "b"] }));

        // 1つの商品の値は1つなので、2つを AND にすると当たらない。宣言に無い値も当たらない
        Assert.Empty(Hits(State("grade") with { Items = ["a", "b"], MatchAll = true }));
        Assert.Empty(Hits(State("grade") with { Items = ["z"] }));
    }

    [Fact]
    public async Task 欄が無い_読み終えていない時は_記録の無い商品も除く時も当たらない()
    {
        await SeedAndLoadAsync();

        var unspecified = new Func<SearchModuleState, SearchModuleState>(state => state with { ShowMatched = false, ShowUnspecified = true });
        Assert.Empty(Hits(unspecified(State("poly", "other-tool"))));
        Assert.Empty(Hits(unspecified(State("missing"))));
        Assert.Empty(Hits(State("missing") with { Max = "10" }, exclude: true));

        // search の無い欄・まだ作っていない型（editable だけの文字の一覧）も同じ
        Assert.Empty(Hits(unspecified(State("note"))));
        Assert.Empty(Hits(unspecified(State("tags"))));

        // 起動の読み込みの前
        Assert.Empty(Hits(unspecified(State("poly")), view: ExtensionSearchView.Empty));
        Assert.Empty(Hits(State("poly") with { Max = "10" }, exclude: true, view: ExtensionSearchView.Empty));
    }
    /// <summary>同じ欄の範囲どうしは和集合（spec search-filters.md「同じ種類どうしは和集合」に乗る）。別の種類・別の型との間は AND のまま</summary>
    [Fact]
    public async Task 同じ欄の範囲を2つ置くと_どちらかに当たる商品()
    {
        await SeedAndLoadAsync();
        var context = new SearchModuleContext(
            () => AvatarCompatibilityIndex.Build(new AvatarRegistry()), ModificationUsage.Empty, RecentTimes.Empty, null, DateTimeOffset.Now)
        {
            Items = Items,
            Extensions = Repo.SearchIndex.Current,
            SavedSearches =
            [
                new SearchHistoryEntry
                {
                    Name = "少ないか多い",
                    Modules =
                    [
                        State("poly") with { Min = "0", Max = "2000" },
                        State("poly") with { Min = "50000", Max = "100000" },
                    ],
                },
                new SearchHistoryEntry
                {
                    Name = "少ないか多いのA",
                    Modules =
                    [
                        State("poly") with { Min = "0", Max = "2000" },
                        State("grade") with { Items = ["a"] },
                        State("poly") with { Min = "50000", Max = "100000" },
                    ],
                },
            ],
        };

        string[] Use(string name)
        {
            var condition = SearchModuleConditions.Build(new SearchModuleState { Kind = nameof(SearchModuleKind.SavedSearch), Items = [name] }, context)!;
            return Items.Where(item => condition.Matches(item, context)).Select(item => item.Id).ToArray();
        }

        Assert.Equal(["9600001", "9600002"], Use("少ないか多い"));
        Assert.Equal(["9600001"], Use("少ないか多いのA"));
    }
    /// <summary>読み終えた知らせは置き場の錠を放してから流す（受け手が数え直しで置き場に書いても待ち合わない）</summary>
    [Fact]
    public async Task 読み終えた知らせの中で置き場に書いても_待ち合わない()
    {
        await DeclareAsync(Fields(polySearch: false));
        await Repo.LoadSearchIndexAsync();
        var written = new TaskCompletionSource<(bool Done, long Ms)>();
        var entered = 0;
        Repo.SearchIndex.Loaded += () =>
        {
            // 知らせは宣言を書いた所と FillAsync の2か所から同時に来得る。書くのは1回だけにする
            // （IsCompleted を見てから書くと、2つが同時に入って2回書く）
            if (Indexed("poly") is { IsLoaded: true } && Interlocked.Exchange(ref entered, 1) == 0)
            {
                // 錠の中で流すと、この書き込みは知らせが返るまで錠を取れない（5秒は待ち合いを見分けるだけの長さ）
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var done = PutAsync("9600001", new { poly = 1 }).Wait(TimeSpan.FromSeconds(5));
                written.TrySetResult((done, clock.ElapsedMilliseconds));
            }
        };

        await DeclareAsync(Fields());

        // 時々落ちた（2026-12-02。どの確かめで落ちたか分からず、再現もしなかった）。次に落ちた時に
        // 「知らせが来なかった」か「書き込みが5秒で終わらなかった」かを分けて残す（ユーザ判断 2026-12-03「A」）
        var finished = await Task.WhenAny(written.Task, Task.Delay(TimeSpan.FromSeconds(20)));
        Assert.True(finished == written.Task, $"20秒待っても、poly を読み終えた知らせの中で書く所まで来なかった（受け手に入った={entered}）");
        var (done, ms) = await written.Task;
        Assert.True(done, $"知らせの中の書き込みが5秒で終わらなかった（{ms}ms。錠の中で知らせているか、ひどく混んでいる）");
    }

    /// <summary>日付・文字の一覧・avatarList・文字・URL の欄を作り物の3件に書いて、起動の読み込みをする。</summary>
    private async Task SeedOtherTypesAsync()
    {
        await DeclareAsync(
            Field("tested", ExtensionFieldTypes.Date),
            Field("words", ExtensionFieldTypes.TextList),
            Field("fitted", ExtensionFieldTypes.AvatarList),
            Field("memo", ExtensionFieldTypes.Text),
            Field("page", ExtensionFieldTypes.Url));
        await PutAsync("9600001", new { tested = "2026-03-10", words = new[] { "x", "y" }, fitted = new[] { "9700001" }, memo = "ＡＢＣの試し", page = "https://example.com/One" });
        await PutAsync("9600002", new { tested = "2026-05-01", words = new[] { "y" }, fitted = new[] { "9700003" }, memo = "別の字", page = "https://example.org/two" });
        await PutAsync("9600003", new { });
        _store = new DataStore(new AppPaths(_root));
        await Repo.LoadSearchIndexAsync();
    }

    [Fact]
    public async Task 日付は始まりと終わりで照らし_除く時は値のある商品だけ()
    {
        await SeedOtherTypesAsync();

        Assert.Equal(["9600001"], Hits(State("tested") with { Min = "2026-03-01", Max = "2026/3/31" }));
        Assert.Equal(["9600002"], Hits(State("tested") with { Min = "2026年4月1日", MaxEnabled = false }));
        Assert.Equal(["9600001", "9600002"], Hits(State("tested") with { MinEnabled = false, MaxEnabled = false }));

        // 読めない字は制限しない（公開日の条件の空欄と同じ）
        Assert.Equal(["9600001", "9600002"], Hits(State("tested") with { Min = "あいう", MaxEnabled = false }));
        Assert.Equal(["9600002"], Hits(State("tested") with { Max = "2026-03-31", MinEnabled = false }, exclude: true));
        Assert.Equal(["9600001", "9600003"], Hits(State("tested") with { Max = "2026-03-31", MinEnabled = false, ShowUnspecified = true }));
    }

    [Fact]
    public async Task 日付の範囲どうしは同じ欄だけ和集合の鍵を持つ_読み込み前も同じ()
    {
        await SeedOtherTypesAsync();
        var context = new SearchModuleContext(
            () => AvatarCompatibilityIndex.Build(new AvatarRegistry()), ModificationUsage.Empty, RecentTimes.Empty, null, DateTimeOffset.Now)
        {
            Items = Items,
            Extensions = Repo.SearchIndex.Current,
        };
        var date = SearchModuleConditions.Build(State("tested") with { Min = "2026-03-01", MaxEnabled = false }, context)!;
        var words = SearchModuleConditions.Build(State("words") with { Items = ["x"] }, context)!;
        Assert.Equal($"Extension:{ExtensionCondition.Reference(Ns, "tested")}", SearchModuleConditions.OrGroupKey(SearchModuleKind.Extension, date));
        Assert.Null(SearchModuleConditions.OrGroupKey(SearchModuleKind.Extension, words));

        // 読み込み前（材料に欄が無い）も、境の字を持つので同じ鍵（数で読めない日付の字でも）
        var unloaded = SearchModuleConditions.Build(State("tested") with { Min = "2026-03-01", MaxEnabled = false }, SearchModuleContext.Unused)!;
        Assert.Equal($"Extension:{ExtensionCondition.Reference(Ns, "tested")}", SearchModuleConditions.OrGroupKey(SearchModuleKind.Extension, unloaded));
    }

    [Fact]
    public async Task 文字の一覧は字のままORとAND()
    {
        await SeedOtherTypesAsync();

        Assert.Equal(["9600001", "9600002"], Hits(State("words") with { Items = ["y"] }));
        Assert.Equal(["9600001"], Hits(State("words") with { Items = ["x", "y"], MatchAll = true }));
        Assert.Equal(["9600001", "9600002"], Hits(State("words") with { Items = ["x", "y"] }));
        Assert.Empty(Hits(State("words") with { Items = ["X"] }));
        Assert.Equal(["9600002"], Hits(State("words") with { Items = ["x"] }, exclude: true));
    }

    [Fact]
    public async Task avatarListはアバターのIDと_共通素体の仲間で当たる()
    {
        await SeedOtherTypesAsync();
        var avatars = new AvatarRegistry
        {
            Entries =
            [
                new() { ItemId = "9700001", BoothName = "作り物のアバター1", BaseName = "作り物の素体" },
                new() { ItemId = "9700002", BoothName = "作り物のアバター2", BaseName = "作り物の素体" },
                new() { ItemId = "9700003", BoothName = "作り物のアバター3" },
            ],
        };

        Assert.Equal(["9600001"], Hits(State("fitted") with { Items = [SearchModuleConditions.AvatarKey + "9700001"] }, avatars: avatars));

        // 同じ素体の仲間どうしへは広げない（対応アバターの条件で、アバターの札が仲間の対応に当たらないのと同じ）
        Assert.Empty(Hits(State("fitted") with { Items = [SearchModuleConditions.AvatarKey + "9700002"] }, avatars: avatars));

        // 共通素体の札は、仲間のどれかが一覧にあれば当たる
        Assert.Equal(["9600001"], Hits(State("fitted") with { Items = [SearchModuleConditions.BaseKey + "作り物の素体"] }, avatars: avatars));
        Assert.Equal(["9600001", "9600002"], Hits(State("fitted") with { Items = [SearchModuleConditions.BaseKey + "作り物の素体", SearchModuleConditions.AvatarKey + "9700003"] }, avatars: avatars));
        Assert.Empty(Hits(State("fitted") with { Items = [SearchModuleConditions.BaseKey + "作り物の素体", SearchModuleConditions.AvatarKey + "9700003"], MatchAll = true }, avatars: avatars));

        // 頭の無い値（API の values）は ID と読む
        Assert.Equal(["9600002"], Hits(State("fitted") with { Items = ["9700003"] }, avatars: avatars));
    }

    [Fact]
    public async Task 文字とURLは含むで_全角半角と大文字小文字を畳む()
    {
        await SeedOtherTypesAsync();

        Assert.Equal(["9600001"], Hits(State("memo") with { Items = ["abc"] }));
        Assert.Equal(["9600001"], Hits(State("page") with { Items = ["ＯＮＥ"] }));
        Assert.Equal(["9600001", "9600002"], Hits(State("page") with { Items = ["example"] }));

        // 空の字は値で絞らない（記録のある商品だけ）
        Assert.Equal(["9600001", "9600002"], Hits(State("memo") with { Items = ["  "] }));
        Assert.Equal(["9600002"], Hits(State("memo") with { Items = ["abc"] }, exclude: true));
    }

    /// <summary>「含む」の字を幾つか書くと、OR（既定）はどれかを、AND はすべてを含む商品。空の字は読まない（2026-12-05 までは1つ目だけを読んでいた）</summary>
    [Fact]
    public async Task 文字の含むは幾つも書け_ANDとORで照らし_空の字は除く()
    {
        await SeedOtherTypesAsync();

        Assert.Equal(["9600001", "9600002"], Hits(State("memo") with { Items = ["abc", "別"] }));
        Assert.Empty(Hits(State("memo") with { Items = ["abc", "別"], MatchAll = true }));
        Assert.Equal(["9600001"], Hits(State("memo") with { Items = ["abc", "試し"], MatchAll = true }));
        Assert.Equal(["9600002"], Hits(State("page") with { Items = ["example", "TWO"], MatchAll = true }));

        // 空の字は「何でも含む」と読まない（OR で全部を通さない・AND で他の字の邪魔をしない）
        Assert.Equal(["9600001"], Hits(State("memo") with { Items = ["", "abc", " "] }));
        Assert.Equal(["9600001"], Hits(State("memo") with { Items = ["abc", "　"], MatchAll = true }));

        // 除く時は、値のある商品のうち当たらない物
        Assert.Equal(["9600002"], Hits(State("memo") with { Items = ["abc", "試し"], MatchAll = true }, exclude: true));
    }

    private const string Terms = "作り物の規約";

    /// <summary>group にまとめた選択肢 grade と真偽 fits・まとめない数 poly。9600003 はまとめた欄に値が無い。</summary>
    private async Task SeedGroupAsync()
    {
        await DeclareAsync(
            Field("poly", ExtensionFieldTypes.Number),
            Field("fits", ExtensionFieldTypes.Bool) with { Group = Terms },
            Field("grade", ExtensionFieldTypes.Choice) with { Group = Terms });
        await PutAsync("9600001", new { poly = 1, fits = true, grade = "a" });
        await PutAsync("9600002", new { poly = 2, fits = false });
        await PutAsync("9600003", new { poly = 3 });
        _store = new DataStore(new AppPaths(_root));
        await Repo.LoadSearchIndexAsync();
    }

    private static SearchModuleState GroupState(params (string Key, string Value)[] rows) => new()
    {
        Kind = nameof(SearchModuleKind.ExtensionGroup),
        Choice = ExtensionCondition.Reference(Ns, Terms),
        Fields = rows.Select(row => ExtensionCondition.Reference(Ns, row.Key)).ToList(),
        Items = rows.Select(row => row.Value).ToList(),
    };

    [Fact]
    public async Task groupは行どうしAND_指定なしの行は絞らず_記録の無い商品はどの欄にも値が無い物()
    {
        await SeedGroupAsync();

        Assert.Equal(["9600001"], Hits(GroupState(("fits", "yes"))));
        Assert.Equal(["9600002"], Hits(GroupState(("fits", "no"))));
        Assert.Equal(["9600001"], Hits(GroupState(("fits", "yes"), ("grade", "a"))));
        Assert.Empty(Hits(GroupState(("fits", "no"), ("grade", "a"))));

        // 値の空の行は「指定なし」
        Assert.Equal(["9600001"], Hits(GroupState(("fits", ""), ("grade", "a"))));

        // 行が無くても、記録のある商品（まとめたどれかの欄に値がある）だけ
        Assert.Equal(["9600001", "9600002"], Hits(GroupState()));

        // 記録の無い商品は、まとめたどの欄にも値が無い商品（9600002 は grade が無くても fits がある）
        Assert.Equal(["9600003"], Hits(GroupState() with { ShowMatched = false, ShowUnspecified = true }));
        Assert.Equal(["9600001", "9600003"], Hits(GroupState(("grade", "a")) with { ShowUnspecified = true }));

        // 除く時は、どれかの欄に値のある商品のうち当たらない物だけ
        Assert.Equal(["9600002"], Hits(GroupState(("fits", "yes")), exclude: true));
    }

    [Fact]
    public async Task groupの無くなった行は絞らず_group全体が無い時と読み終える前は当てない()
    {
        await SeedGroupAsync();

        // 宣言に無い欄・group の外の欄の行は絞らない
        Assert.Equal(["9600001"], Hits(GroupState(("gone", "yes"), ("grade", "a"))));
        Assert.Equal(["9600001", "9600002"], Hits(GroupState(("poly", "yes"))));

        // group ごと無い・名前空間が違う
        Assert.Empty(Hits(GroupState(("fits", "yes")) with { Choice = ExtensionCondition.Reference(Ns, "無いまとまり") }));
        Assert.Empty(Hits(GroupState() with { Choice = ExtensionCondition.Reference(Ns, "無いまとまり"), ShowMatched = false, ShowUnspecified = true }));

        // 読み終える前は、記録の無い商品とも言えない
        Assert.Empty(Hits(GroupState() with { ShowUnspecified = true }, view: ExtensionSearchView.Empty));
    }

    [Fact]
    public void groupの指紋は行の対で見て_指定なしの行と書かない行は同じ()
    {
        var yesNo = GroupState(("fits", "yes"), ("grade", "b"));
        var swapped = GroupState(("fits", "no"), ("grade", "a")) with { Items = ["b", "yes"], Fields = [ExtensionCondition.Reference(Ns, "fits"), ExtensionCondition.Reference(Ns, "grade")] };
        Assert.NotEqual(yesNo.Fingerprint, swapped.Fingerprint);

        // 行の順は結果を変えない
        Assert.Equal(yesNo.Fingerprint, GroupState(("grade", "b"), ("fits", "yes")).Fingerprint);

        // 指定なしの行は書かない行と同じ
        Assert.Equal(GroupState(("fits", "yes")).Fingerprint, GroupState(("fits", "yes"), ("grade", "")).Fingerprint);
    }

    // ---- 条件「編集状況」の、人が直せる欄（editable）の項目 ----

    private static SearchModuleState EditState(string choice, bool matchAll, params string[] fields) => new()
    {
        Kind = nameof(SearchModuleKind.Unedited),
        Choice = choice,
        Fields = fields,
        MatchAll = matchAll,
    };

    private static string Ext(string key) => EditFieldsMissing.ExtensionKeyOf(Ns, key);

    [Fact]
    public async Task 編集状況のeditableの欄は_値がある商品だけが入力済み()
    {
        await SeedAndLoadAsync();

        // 9600001 は一覧に1つ、9600002 は空の一覧（未入力）、9600003 は値が無い
        Assert.Equal(["9600002", "9600003"], Hits(EditState(EditStatusCondition.MissingKey, false, Ext("tags"))));
        Assert.Equal(["9600001"], Hits(EditState(EditStatusCondition.FilledKey, false, Ext("tags"))));

        // 組み込みの項目と一緒に（作り物の商品はユーザータグが無い＝どれも未入力）
        Assert.Equal(["9600002", "9600003"], Hits(EditState(EditStatusCondition.MissingKey, true, "userTags", Ext("tags"))));
        Assert.Equal(["9600001", "9600002", "9600003"], Hits(EditState(EditStatusCondition.MissingKey, false, "userTags", Ext("tags"))));
        Assert.Equal(["9600001"], Hits(EditState(EditStatusCondition.FilledKey, true, "userTags", Ext("tags"))));
    }

    [Fact]
    public async Task 編集状況のeditableの欄は_読み終える前はどちらにも当たらない()
    {
        await SeedAndLoadAsync();

        // 入力済みのみは未入力の反対なので、照らせない時に外さないと全部に当たる
        Assert.Empty(Hits(EditState(EditStatusCondition.MissingKey, false, "userTags", Ext("tags")), view: ExtensionSearchView.Empty));
        Assert.Empty(Hits(EditState(EditStatusCondition.FilledKey, false, Ext("tags")), view: ExtensionSearchView.Empty));
        Assert.Empty(Hits(EditState(EditStatusCondition.FilledKey, true, Ext("tags")), view: ExtensionSearchView.Empty));
    }

    [Fact]
    public async Task 編集状況の無くなった欄とeditableでない欄は数えず_全部無ければ当たらない()
    {
        await SeedAndLoadAsync();

        // 残りの項目（ユーザータグ）だけで照らす
        Assert.Equal(["9600001", "9600002", "9600003"], Hits(EditState(EditStatusCondition.MissingKey, true, "userTags", Ext("gone"), Ext("poly"))));

        // 全部の項目が無くなったら、未入力のみ・入力済みのみのどちらにも当たらない
        Assert.Empty(Hits(EditState(EditStatusCondition.MissingKey, false, Ext("gone"), Ext("poly"))));
        Assert.Empty(Hits(EditState(EditStatusCondition.FilledKey, true, Ext("gone"))));

        // 宣言から editable を外すと、その欄は数えない
        await DeclareAsync(Fields().Select(field => field.Key == "tags" ? field with { Editable = null } : field).ToArray());
        Assert.Empty(Hits(EditState(EditStatusCondition.MissingKey, false, Ext("tags"))));
    }

    [Fact]
    public void 編集状況の状態は_ほかのソフトの欄だけでも既定に戻さない()
    {
        var (fields, extensions) = EditFieldsMissing.ParseAll([Ext("tags"), "知らない", Ext("tags"), "ext:形が違う"]);
        Assert.Empty(fields);
        Assert.Equal([Ext("tags")], extensions);
        Assert.Equal((Ns, "tags"), EditFieldsMissing.ParseExtensionKey(Ext("tags")));

        // 組み込みだけを見る口（v1.2.0 と同じ読み方）は、ext だけなら既定
        Assert.Equal([EditField.UserTags], EditFieldsMissing.Parse([Ext("tags")]));

        // 指紋は項目の名前を並べ替えて入れるので、ext の項目の有無で変わり、並びでは変わらない
        Assert.NotEqual(EditState("unedited", false, "memo").Fingerprint, EditState("unedited", false, "memo", Ext("tags")).Fingerprint);
        Assert.Equal(EditState("unedited", false, Ext("tags"), "memo").Fingerprint, EditState("unedited", false, "memo", Ext("tags")).Fingerprint);
    }
}

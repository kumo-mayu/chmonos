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

    private string[] Hits(SearchModuleState state, bool exclude = false, ExtensionSearchView? view = null)
    {
        var context = new SearchModuleContext(
            () => AvatarCompatibilityIndex.Build(new AvatarRegistry()), ModificationUsage.Empty, RecentTimes.Empty, null, DateTimeOffset.Now)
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
        var written = new TaskCompletionSource<bool>();
        Repo.SearchIndex.Loaded += () =>
        {
            if (Indexed("poly") is { IsLoaded: true } && !written.Task.IsCompleted)
            {
                // 錠の中で流すと、この書き込みは知らせが返るまで錠を取れない（5秒は待ち合いを見分けるだけの長さ）
                written.TrySetResult(PutAsync("9600001", new { poly = 1 }).Wait(TimeSpan.FromSeconds(5)));
            }
        };

        await DeclareAsync(Fields());
        Assert.True(await written.Task.WaitAsync(TimeSpan.FromSeconds(20)));
    }
}

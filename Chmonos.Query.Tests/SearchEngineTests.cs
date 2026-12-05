using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Chmonos.Query.Search;

namespace Chmonos.Query.Tests;

/// <summary>検索の式（AND・OR・NOT）・並べ替えと続きの印・選択肢の件数（docs/spec/local-api-shapes.md）。</summary>
public sealed class SearchEngineTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 12, 12, 0, 0, TimeSpan.FromHours(9));

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-query-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private static ItemRecord Item(string id, string name, Func<BoothBlock, BoothBlock>? booth = null, Func<LocalBlock, LocalBlock>? local = null)
    {
        var record = new ItemRecord
        {
            Id = id,
            Booth = new BoothBlock { Name = name },
            Local = new LocalBlock { LocalFiles = [new LocalFileRecord { Hash = id.PadLeft(64, '0'), Paths = [$@"D:\files\{id}.zip"], SizeBytes = 1 }] },
        };
        return record with { Booth = booth?.Invoke(record.Booth) ?? record.Booth, Local = local?.Invoke(record.Local) ?? record.Local };
    }

    /// <summary>作り物の5件（名前・ID は作り物）。</summary>
    private async Task<QuerySnapshot> SnapshotAsync(Func<DataStore, Task>? seed = null)
    {
        var store = new DataStore(new AppPaths(_root));
        ItemRecord[] items =
        [
            Item("9700001", "夏の水着", booth => booth with { Category = new BoothCategory { Id = 1, Name = "3D衣装" }, Tags = ["夏"], WishListsCount = 300 },
                local => local with { Purchases = [new Purchase { Kind = PurchaseKind.ForSelf, Price = 1500 }], IsFavorite = true }),
            Item("9700002", "冬のコート", booth => booth with { Category = new BoothCategory { Id = 1, Name = "3D衣装" }, Tags = ["冬"], WishListsCount = 100 },
                local => local with { Purchases = [new Purchase { Kind = PurchaseKind.ForSelf, Price = 3000 }] }),
            Item("9700003", "夏の帽子", booth => booth with { Category = new BoothCategory { Id = 2, Name = "3D小物" }, Tags = ["夏"], WishListsCount = 300, IsAdult = true }),
            Item("9700004", "素材集", booth => booth with
            {
                WishListsCount = 50,
                Description = "作り物の説明。秘密の手順が書いてある",
                H2Sections = [new H2Section { Heading = "使い方", Text = "見出しの下の作り物の文" }],
            }, local => local with { IsHidden = true }),
            Item("9700005", "対応つきの髪", booth => booth with { Category = new BoothCategory { Id = 3, Name = "3D装飾品" }, WishListsCount = 10 },
                local => local with { Avatars = [new AvatarLink { AvatarItemId = "7000001", Source = AvatarLinkSource.SupportSection }] }),
        ];

        foreach (var item in items)
        {
            await store.Items.SaveAsync(item);
        }

        if (seed is not null)
        {
            await seed(store);
        }

        return await QuerySnapshot.LoadAsync(store);
    }

    private static string[] Ids(QuerySnapshot snapshot, SearchExpression? where, bool includeHidden = true, bool includeAdult = true)
        => SearchEngine.Filter(snapshot, where, includeHidden, includeAdult, null, Now).Select(item => item.Id).ToArray();

    private static SearchExpression Condition(ConditionRequest request) => new() { Condition = request };

    /// <summary>
    /// 要求で省いた「非表示・R-18 も返す」は既定の true になる（2026-10-14・使い手の試作で見つかった：省くと非表示の商品が外れ、条件「非表示」が0件だった）。
    /// API が読むのと同じ、コードから作った読み方で読む
    /// </summary>
    [Fact]
    public void 省いた非表示とR18の指定は_既定のtrueで読む()
    {
        var search = JsonSerializer.Deserialize("""{"where":{"text":"x"}}""", QueryJson.Context.SearchRequest)!;
        Assert.True(search.IncludeHidden);
        Assert.True(search.IncludeAdult);

        var facets = JsonSerializer.Deserialize("{}", QueryJson.Context.FacetsRequest)!;
        Assert.True(facets.IncludeHidden);
        Assert.True(facets.IncludeAdult);

        Assert.False(JsonSerializer.Deserialize("""{"includeHidden":false}""", QueryJson.Context.SearchRequest)!.IncludeHidden);
    }

    /// <summary>
    /// textOptions の中で省いた区別は、画面の既定と同じに読む（かなは区別する・大文字小文字と全角半角は区別しない）。
    /// 前は targets だけ書くと、かなを区別しなくなっていた（2026-11-28）
    /// </summary>
    [Fact]
    public void 省いた区別は_画面の既定と同じに読む()
    {
        var screen = Core.Services.SearchOptions.Default;
        var options = JsonSerializer.Deserialize("""{"where":{"text":"x"},"textOptions":{"targets":["name"]}}""", QueryJson.Context.SearchRequest)!.TextOptions!;
        Assert.Equal(screen.KanaSensitive, options.KanaSensitive);
        Assert.Equal(screen.CaseSensitive, options.CaseSensitive);
        Assert.Equal(screen.WidthSensitive, options.WidthSensitive);
        Assert.True(options.KanaSensitive);

        Assert.False(JsonSerializer.Deserialize("""{"textOptions":{"kanaSensitive":false}}""", QueryJson.Context.SearchRequest)!.TextOptions!.KanaSensitive);
    }

    /// <summary>属性の範囲は、省いた側を端まで（0・100）で探す（2026-10-14・前は省くと 0 と読み、黙って0件だった）。</summary>
    [Fact]
    public async Task 属性の範囲は_省いた側を端までとして探す()
    {
        var store = new DataStore(new AppPaths(_root));
        await store.Items.SaveAsync(Item("9700011", "作り物の高い", local: local => local with { Attributes = new Dictionary<string, int> { ["かわいさ"] = 80 } }));
        await store.Items.SaveAsync(Item("9700012", "作り物の低い", local: local => local with { Attributes = new Dictionary<string, int> { ["かわいさ"] = 30 } }));
        var snapshot = await QuerySnapshot.LoadAsync(store);

        SearchExpression? Where(string range) => JsonSerializer.Deserialize(
            """{"where":{"condition":{"kind":"attribute","ranges":[{"name":"かわいさ" """ + range + "}]}}}", QueryJson.Context.SearchRequest)!.Where;

        Assert.Equal(["9700011"], Ids(snapshot, Where(""","min":50""")));
        Assert.Equal(["9700012"], Ids(snapshot, Where(""","max":50""")));
        Assert.Equal(["9700011", "9700012"], Ids(snapshot, Where("")));
    }

    [Fact]
    public async Task 文字列と条件を_ANDとORとNOTで組める()
    {
        var snapshot = await SnapshotAsync();

        Assert.Equal(["9700001", "9700003"], Ids(snapshot, new() { Text = "夏" }));
        Assert.Equal(["9700001"], Ids(snapshot, new()
        {
            And = [new() { Text = "夏" }, Condition(new() { Kind = "category", Values = ["3D衣装"] })],
        }));
        Assert.Equal(["9700001", "9700002", "9700003"], Ids(snapshot, new()
        {
            Or = [new() { Text = "夏" }, Condition(new() { Kind = "category", Values = ["3D衣装"] })],
        }));
        Assert.Equal(["9700002", "9700004", "9700005"], Ids(snapshot, new() { Not = new() { Text = "夏" } }));

        // NOT (夏 AND 3D衣装) = 夏でない OR 3D衣装でない
        Assert.Equal(["9700002", "9700003", "9700004", "9700005"], Ids(snapshot, new()
        {
            Not = new() { And = [new() { Text = "夏" }, Condition(new() { Kind = "category", Values = ["3D衣装"] })] },
        }));
    }

    [Fact]
    public async Task 説明文は写しに持たず_本文を探すときだけファイルから読む()
    {
        var snapshot = await SnapshotAsync();

        Assert.All(snapshot.Items, item => Assert.Null(item.Booth.Description));
        Assert.All(snapshot.Items, item => Assert.Empty(item.Booth.H2Sections));

        // 既定の対象（名前・ショップ・メモ）に本文は入らないので、前置き main: で探す
        Assert.Empty(Ids(snapshot, new() { Text = "秘密" }));
        Assert.Equal(["9700004"], Ids(snapshot, new() { Text = "main:秘密" }));
        Assert.Equal(["9700004"], Ids(snapshot, new() { Text = "main:見出しの下" }));
    }

    [Fact]
    public async Task NOTの範囲は_画面の除くと同じく_値の分からない商品も外す()
    {
        var snapshot = await SnapshotAsync();
        var paid = Condition(new() { Kind = "price", Min = 1000, Max = 2000 });

        Assert.Equal(["9700001"], Ids(snapshot, paid));

        // 払った額を入れていない3件は「範囲の外」とは言えないので、NOT でも出さない
        Assert.Equal(["9700002"], Ids(snapshot, new() { Not = paid }));

        // NOT を2回重ねると元に戻る
        Assert.Equal(["9700001"], Ids(snapshot, new() { Not = new() { Not = paid } }));
    }

    [Fact]
    public async Task 絞らない値の条件は_すべてに当たり_NOTで何にも当たらない()
    {
        var snapshot = await SnapshotAsync();
        var both = Condition(new() { Kind = "favorite", Choice = "both" });
        var noBounds = Condition(new() { Kind = "wishCount" });

        Assert.Equal(5, Ids(snapshot, both).Length);
        Assert.Empty(Ids(snapshot, new() { Not = both }));
        Assert.Equal(5, Ids(snapshot, noBounds).Length);
        Assert.Empty(Ids(snapshot, new() { Not = noBounds }));
    }

    [Fact]
    public async Task 非表示とR18は既定で返し_外すこともできる()
    {
        var snapshot = await SnapshotAsync();

        Assert.Equal(5, Ids(snapshot, null).Length);
        Assert.Equal(["9700001", "9700002", "9700005"], Ids(snapshot, null, includeHidden: false, includeAdult: false));
    }

    [Fact]
    public async Task 対応アバターは画面と同じ数え方で当てる()
    {
        var snapshot = await SnapshotAsync();

        Assert.Equal(["9700005"], Ids(snapshot, Condition(new() { Kind = "avatar", Avatars = ["7000001"] })));

        // 対応の指定が無い商品だけ
        Assert.Equal(["9700001", "9700002", "9700003", "9700004"], Ids(snapshot, Condition(new() { Kind = "avatar", Matched = false, Unspecified = true })));
    }

    /// <summary>
    /// 条件「最近」も画面の「表示するもの」と同じ2つを持つ（2026-12-02。前は API で記録の無い商品を探せなかった）。
    /// 省けば今までどおり記録のある商品だけ
    /// </summary>
    [Fact]
    public async Task 最近は記録の無い商品だけ_両方も選べ_両方外すと断る()
    {
        var snapshot = await SnapshotAsync(store => store.Recent.SaveAsync(new RecentLog
        {
            Entries = [new RecentEntry { ItemId = "9700001", UsedAt = Now.AddDays(-1) }, new RecentEntry { ItemId = "9700002", UsedAt = Now.AddDays(-30) }],
        }));

        Assert.Equal(["9700001"], Ids(snapshot, Condition(new() { Kind = "recent", Recent = "used", FromDays = 0, ToDays = 7 })));
        Assert.Equal(["9700003", "9700004", "9700005"], Ids(snapshot, Condition(new() { Kind = "recent", Recent = "used", Matched = false, Unspecified = true })));
        Assert.Equal(["9700001", "9700002", "9700003", "9700004", "9700005"], Ids(snapshot, Condition(new() { Kind = "recent", Recent = "used", Unspecified = true })));
        Assert.Equal("invalidCondition", Assert.Throws<QueryException>(() => Ids(snapshot, Condition(new() { Kind = "recent", Matched = false }))).Code);
    }

    [Fact]
    public void プロファイルは_変換元と変換先の欄に分けて積み_素体経由と確認待ちは既定で含める()
    {
        var state = ConditionKinds.ToState(new ConditionRequest
        {
            Kind = "profile",
            SourceAvatars = ["7000001"],
            DestinationAvatars = ["7000002"],
            DestinationBases = ["作り物素体"],
        });

        Assert.Equal(nameof(SearchModuleKind.Profile), state.Kind);
        Assert.Equal(["from:avatar:7000001", "to:avatar:7000002", "to:base:作り物素体"], state.Items);
        Assert.True(state.Flag);
        Assert.True(state.Toggles![Chmonos.Core.Services.SearchModuleConditions.IncludeUnconfirmedToggle]);
        Assert.False(state.Toggles![Chmonos.Core.Services.SearchModuleConditions.CounterpartToggle]);
        Assert.False(state.Toggles![Chmonos.Core.Services.SearchModuleConditions.RequireBothToggle]);

        var empty = ConditionKinds.ToState(new ConditionRequest { Kind = "profile", ViaBase = false, IncludeUnconfirmed = false, ShowCounterpart = true });
        Assert.Empty(empty.Items);
        Assert.False(empty.Flag);
        Assert.False(empty.Toggles![Chmonos.Core.Services.SearchModuleConditions.IncludeUnconfirmedToggle]);
        Assert.True(empty.Toggles![Chmonos.Core.Services.SearchModuleConditions.CounterpartToggle]);
    }

    [Theory]
    [InlineData("""{"condition":{"kind":"無い種類"}}""", "unknownCondition")]
    [InlineData("""{"condition":{"kind":"favorite","choice":"maybe"}}""", "invalidChoice")]
    [InlineData("""{"condition":{"kind":"gift","options":{"includeEverything":true}}}""", "invalidOption")]
    [InlineData("""{"condition":{"kind":"boothTag","values":["夏"],"match":"most"}}""", "invalidCondition")]
    [InlineData("""{"condition":{"kind":"avatar","matched":false,"unspecified":false}}""", "invalidCondition")]
    [InlineData("""{"text":"夏","condition":{"kind":"favorite"}}""", "invalidExpression")]
    [InlineData("""{}""", "invalidExpression")]
    public async Task 読めない式は_決まった名前の誤りで返す(string json, string code)
    {
        var snapshot = await SnapshotAsync();
        var where = JsonSerializer.Deserialize("{\"where\":" + json + "}", QueryJson.Context.SearchRequest)!.Where;

        var error = Assert.Throws<QueryException>(() => SearchEngine.Filter(snapshot, where, true, true, null, Now));
        Assert.Equal(400, error.Status);
        Assert.Equal(code, error.Code);
    }

    [Fact]
    public async Task 深すぎる式は断る()
    {
        var snapshot = await SnapshotAsync();
        var where = new SearchExpression { Text = "夏" };
        for (var depth = 0; depth < SearchEngine.MaxDepth; depth++)
        {
            where = new SearchExpression { Not = where };
        }

        Assert.Equal("expressionTooDeep", Assert.Throws<QueryException>(() => Ids(snapshot, where)).Code);
    }

    [Fact]
    public async Task 空の枝を大量に並べても_段の数の上限で断る()
    {
        var snapshot = await SnapshotAsync();

        // 葉が1つも無いので、葉の数の上限には触れない（点検30）
        var wide = new SearchExpression { And = Enumerable.Range(0, SearchEngine.MaxNodes).Select(_ => new SearchExpression { And = [] }).ToList() };
        Assert.Equal("expressionTooLarge", Assert.Throws<QueryException>(() => Ids(snapshot, wide)).Code);

        // 上限の中なら、空の and はすべてに当たる
        Assert.Equal(5, Ids(snapshot, new() { And = [new() { And = [] }, new() { Or = [new() { And = [] }] }] }).Length);
    }

    [Fact]
    public async Task 並べ替えて続きの印で分けると_全部を1回ずつ返す()
    {
        var snapshot = await SnapshotAsync();
        var sort = new[] { new SortRequest("wishCount", "desc") };
        var seen = new List<string>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = SearchEngine.Search(snapshot, new SearchRequest { Sort = sort, Limit = 2, Cursor = cursor }, Now);
            Assert.Equal(5, page.Total);
            seen.AddRange(page.Items.Select(item => item.Id));
            cursor = page.NextCursor;
            pages++;
        }
        while (cursor is not null);

        Assert.Equal(3, pages);

        // スキ数の多い順。同じ数（300）は ID の順
        Assert.Equal(["9700001", "9700003", "9700002", "9700004", "9700005"], seen);
    }

    /// <summary>
    /// 要約に添えた並べる欄の値は、並べ替えの鍵と同じ（Web の API-GAPS G8）。入手日は購入1件の日付のうち最も早い物で、
    /// 商品の入手日の欄とは違い得る。払った額は自分用だけで、額の無い購入しか無ければ null
    /// </summary>
    [Fact]
    public async Task 要約に添えた並べる欄の値は_並べ替えの鍵と同じ()
    {
        var store = new DataStore(new AppPaths(_root));
        ItemRecord[] items =
        [
            // 購入の日付が商品の入手日より早い・自分用と贈った
            Item("9600001", "作り物A", booth => booth with { PublishedAt = new DateTimeOffset(2025, 1, 2, 3, 4, 5, TimeSpan.FromHours(9)), WishListsCount = 7, PriceText = "¥ 500" },
                local => local with
                {
                    AcquiredAt = new DateOnly(2025, 6, 1),
                    Purchases =
                    [
                        new Purchase { Kind = PurchaseKind.ForSelf, Price = 500, PurchasedAt = new DateOnly(2025, 3, 1) },
                        new Purchase { Kind = PurchaseKind.Given, Price = 800 },
                    ],
                }),

            // 購入記録が無く、商品の入手日だけ
            Item("9600002", "作り物B", local: local => local with { AcquiredAt = new DateOnly(2024, 12, 31) }),

            // 額の無い購入だけ（払った額は分からない）・無料
            Item("9600003", "作り物C", local: local => local with { Purchases = [new Purchase { Kind = PurchaseKind.ForSelf }] }),
            Item("9600004", "作り物D", local: local => local with { Purchases = [new Purchase { Kind = PurchaseKind.ForSelf, Price = 0 }] }),
        ];
        foreach (var item in items)
        {
            await store.Items.SaveAsync(item);
        }

        var snapshot = await QuerySnapshot.LoadAsync(store);
        var summaries = SearchEngine.Search(snapshot, new SearchRequest(), Now).Items.ToDictionary(summary => summary.Id);
        var keys = SearchEngine.SortOf([new("publishedAt"), new("acquiredAt"), new("wishCount"), new("paid")]);

        foreach (var item in snapshot.Items)
        {
            var summary = summaries[item.Id];
            Assert.Equal(keys[0].Value(item, snapshot).Number, summary.PublishedAt?.UtcTicks);
            Assert.Equal(keys[1].Value(item, snapshot).Number, summary.AcquiredAt?.DayNumber);
            Assert.Equal(keys[2].Value(item, snapshot).Number, summary.WishCount);
            Assert.Equal(keys[3].Value(item, snapshot).Number, summary.Paid);
        }

        Assert.Equal(new DateOnly(2025, 3, 1), summaries["9600001"].AcquiredAt);
        // 詳細の acquiredAt も要約と同じ値（2026-10-14 に揃えた）。商品の欄に入れた値そのものは acquiredAtEntered
        var detail = ItemMapper.Detail(snapshot.ItemsById["9600001"], snapshot);
        Assert.Equal(new DateOnly(2025, 3, 1), detail.AcquiredAt);
        Assert.Equal(new DateOnly(2025, 6, 1), detail.AcquiredAtEntered);
        Assert.Equal(500, summaries["9600001"].Paid);
        Assert.Equal("¥ 500", summaries["9600001"].PriceText);
        Assert.Equal(new DateOnly(2024, 12, 31), summaries["9600002"].AcquiredAt);
        Assert.Null(summaries["9600003"].Paid);
        Assert.Equal(0, summaries["9600004"].Paid);
    }

    /// <summary>
    /// 送れる unitypackage を持つかで絞る（Unity の API-GAPS 3-9）。判断は <c>/v1/unitypackages</c> と同じ：
    /// 見つからないファイル・外したファイル・見つからないフォルダの中の物は送れないので数えない
    /// </summary>
    [Fact]
    public async Task 送れるunitypackageを持つかで絞ると_unitypackagesの一覧と同じ商品に当たる()
    {
        var store = new DataStore(new AppPaths(_root));
        UnityPackageSummary[] package = [new UnityPackageSummary { Entry = "a.unitypackage", Roots = ["Assets/A"] }];
        ItemRecord[] items =
        [
            Item("9600011", "zipの中にある", local: local => local with { LocalFiles = [local.LocalFiles[0] with { UnityPackages = package }] }),
            Item("9600012", "zipの中に無い"),
            Item("9600013", "フォルダの中にある", local: local => local with
            {
                LocalFiles = [],
                LocalFolders = [new LocalFolderRecord { Path = @"D:\folders\c", UnityPackages = ["c.unitypackage"] }],
            }),
            Item("9600014", "見つからないzip", local: local => local with
            {
                LocalFiles = [local.LocalFiles[0] with { UnityPackages = package, MissingSince = Now }],
            }),
            Item("9600015", "外したzip", local: local => local with { LocalFiles = [local.LocalFiles[0] with { UnityPackages = package, Detached = true }] }),
            Item("9600016", "見つからないフォルダ", local: local => local with
            {
                LocalFiles = [],
                LocalFolders = [new LocalFolderRecord { Path = @"D:\folders\f", UnityPackages = ["f.unitypackage"], MissingSince = Now }],
            }),

            // 単体の unitypackage（zip に入っていない物）も送れる（点検40：要約が無いので漏れていた）
            Item("9600017", "単体のunitypackage", local: local => local with
            {
                LocalFiles = [local.LocalFiles[0] with { Paths = [@"D:\files\g.unitypackage"] }],
            }),

            // 要約をまだ書いていない zip も、中身の一覧にあれば送れる（カードの右クリックと同じ判断。入る先は分からないので空）
            Item("9600018", "要約がまだのzip", local: local => local with
            {
                LocalFiles = [local.LocalFiles[0] with { Contents = ["Unity/h.unitypackage", "readme.txt"] }],
            }),
        ];
        foreach (var item in items)
        {
            await store.Items.SaveAsync(item);
        }

        var snapshot = await QuerySnapshot.LoadAsync(store);
        var listed = Catalogs.UnityPackages(snapshot, null).Select(entry => entry.ItemId).Distinct().Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["9600011", "9600013", "9600017", "9600018"], listed);
        Assert.Equal("g.unitypackage", Catalogs.UnityPackages(snapshot, null).Single(entry => entry.ItemId == "9600017").Entry);
        var unsummarized = Catalogs.UnityPackages(snapshot, null).Single(entry => entry.ItemId == "9600018");
        Assert.Equal("Unity/h.unitypackage", unsummarized.Entry);
        Assert.Empty(unsummarized.Roots);

        string[] Search(bool? has) => SearchEngine.Search(snapshot, new SearchRequest { HasUnityPackage = has, Sort = [new("id")] }, Now)
            .Items.Select(item => item.Id).ToArray();
        Assert.Equal(listed, Search(true));
        Assert.Equal(["9600012", "9600014", "9600015", "9600016"], Search(false));
        Assert.Equal(8, Search(null).Length);

        var facets = SearchEngine.Facets(snapshot, new FacetsRequest { HasUnityPackage = true, Fields = ["category"] }, Now);
        Assert.Equal(4, facets.Total);

        var request = JsonSerializer.Deserialize("""{"hasUnityPackage":true}""", QueryJson.Context.SearchRequest)!;
        Assert.True(request.HasUnityPackage);
    }

    [Fact]
    public async Task 続きの印は_同じ並べ方にだけ使える()
    {
        var snapshot = await SnapshotAsync();
        var first = SearchEngine.Search(snapshot, new SearchRequest { Sort = [new SortRequest("wishCount")], Limit = 2 }, Now);

        Assert.Equal("invalidCursor", Assert.Throws<QueryException>(() =>
            SearchEngine.Search(snapshot, new SearchRequest { Sort = [new SortRequest("name")], Cursor = first.NextCursor }, Now)).Code);
        Assert.Equal("invalidCursor", Assert.Throws<QueryException>(() =>
            SearchEngine.Search(snapshot, new SearchRequest { Cursor = "読めない印" }, Now)).Code);
    }

    [Fact]
    public async Task 選択肢の件数は_式に当たった商品の中で数える()
    {
        var snapshot = await SnapshotAsync();
        var answer = SearchEngine.Facets(snapshot, new FacetsRequest { Where = new() { Text = "夏" }, Fields = ["category", "boothTag", "avatar"] }, Now);

        Assert.Equal(2, answer.Total);
        Assert.Equal([("3D小物", 1), ("3D衣装", 1)], answer.Fields["category"].Select(value => (value.Value, value.Count)));
        Assert.Equal([("夏", 2)], answer.Fields["boothTag"].Select(value => (value.Value, value.Count)));
        Assert.Equal(new AvatarGroupCounts(0, 2), answer.AvatarGroups);

        Assert.Equal("unknownFacet", Assert.Throws<QueryException>(() =>
            SearchEngine.Facets(snapshot, new FacetsRequest { Fields = ["price"] }, Now)).Code);
    }

    [Fact]
    public async Task 要求のJSONは_camelCaseで読み_答えは日本語のまま書く()
    {
        var snapshot = await SnapshotAsync();
        var request = JsonSerializer.Deserialize(
            """{"where":{"and":[{"text":"夏"},{"not":{"condition":{"kind":"adult","choice":"adult"}}}]},"sort":[{"field":"id"}],"limit":10}""",
            QueryJson.Context.SearchRequest)!;

        var page = SearchEngine.Search(snapshot, request, Now);
        var json = JsonSerializer.Serialize(page, QueryJson.Context.SearchPage);

        Assert.Equal(["9700001"], page.Items.Select(item => item.Id));
        Assert.Contains("\"name\":\"夏の水着\"", json);
        Assert.Contains("\"nextCursor\":null", json);
    }
    /// <summary>条件「保存した検索」（2026-11-27）：今の中身で当て、文字を外せ、名前が無ければ何にも当たらない。保存した検索が変わると写しを読み直す</summary>
    [Fact]
    public async Task 保存した検索の条件は_今の中身で当て_文字を外すと広がり_無い名前は当たらない()
    {
        var store = new DataStore(new AppPaths(_root));
        var first = await SnapshotAsync();
        await store.SavedSearches.SaveAsync(new Chmonos.Core.Services.SavedSearchList
        {
            Entries =
            [
                new SearchHistoryEntry
                {
                    Name = "夏の衣装",
                    Text = "夏",
                    Modules = [new SearchModuleState { Kind = "Category", Items = ["3D衣装"] }],
                },
            ],
        });
        var snapshot = await QuerySnapshot.LoadAsync(store);

        Assert.Equal(["9700001"], Ids(snapshot, Condition(new() { Kind = "savedSearch", Values = ["夏の衣装"] })));
        Assert.Equal(["9700001", "9700002"], Ids(snapshot, Condition(new() { Kind = "savedSearch", Values = ["夏の衣装"], UseText = false })));
        Assert.Empty(Ids(snapshot, Condition(new() { Kind = "savedSearch", Values = ["無い"] })));
        Assert.Equal(5, Ids(snapshot, new() { Not = Condition(new() { Kind = "savedSearch", Values = ["無い"] }) }).Length);
        Assert.Equal("invalidCondition", Assert.Throws<QueryException>(() => Ids(snapshot, Condition(new() { Kind = "savedSearch" }))).Code);
        Assert.Empty(Ids(first, Condition(new() { Kind = "savedSearch", Values = ["夏の衣装"] })));
        Assert.Equal(StorePart.SavedSearches, StoreChanges.Classify(new AppPaths(_root), new AppPaths(_root).SavedSearchesFile)?.Part);
    }

    /// <summary>作り物のソフトの宣言（数・真偽・選択肢は search）と値を置く。</summary>
    private static async Task SeedExtensionsAsync(DataStore store)
    {
        ExtensionField[] fields =
        [
            new() { Key = "poly", Label = "ポリゴン数", Type = ExtensionFieldTypes.Number, Search = true },
            new() { Key = "fits", Label = "合う", Type = ExtensionFieldTypes.Bool, Search = true },
            new() { Key = "grade", Label = "等級", Type = ExtensionFieldTypes.Choice, Search = true, Options = [new() { Value = "a", Label = "A" }, new() { Value = "b", Label = "B" }] },
            new() { Key = "words", Label = "語", Type = ExtensionFieldTypes.TextList, Search = true },
            new() { Key = "fitted", Label = "試着", Type = ExtensionFieldTypes.AvatarList, Search = true },
            new() { Key = "tested", Label = "試した日", Type = ExtensionFieldTypes.Date, Search = true },
        ];
        await store.Extensions.ChangeSchemaAsync("outfit-checker", _ => new ExtensionSchemaFile { Label = "作り物", Software = "作り物の道具", Fields = fields });
        await PutExtensionAsync(store, "9700001", """{ "poly": 1500.5, "fits": true, "grade": "a", "words": ["x", "y"], "fitted": ["9800001"], "tested": "2026-03-10" }""");
        await PutExtensionAsync(store, "9700002", """{ "poly": 70000, "fits": false, "grade": "b", "words": ["y"] }""");
    }

    private static Task PutExtensionAsync(DataStore store, string itemId, string json)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
        return store.Extensions.ChangeValuesAsync("outfit-checker", ExtensionTarget.Item(itemId)!, (_, _) => new ExtensionValueFile { Values = new(values, StringComparer.Ordinal) });
    }

    [Fact]
    public async Task 拡張の条件は_欄の型で値を読み分け_書いた値は写しを作り直さずに出る()
    {
        DataStore? seeded = null;
        var snapshot = await SnapshotAsync(async store =>
        {
            seeded = store;
            await SeedExtensionsAsync(store);
        });
        ConditionRequest Extension(string field, double? max = null, string? choice = null, IReadOnlyList<string>? values = null, bool? matched = null, bool? unspecified = null)
            => new() { Kind = "extension", Namespace = "Outfit-Checker", Field = field, Max = max, Choice = choice, Values = values, Matched = matched, Unspecified = unspecified };

        Assert.Equal(["9700001"], Ids(snapshot, Condition(Extension("poly", max: 1500.5))));
        Assert.Equal(["9700002"], Ids(snapshot, Condition(Extension("fits", choice: "no"))));
        Assert.Equal(["9700001", "9700002"], Ids(snapshot, Condition(Extension("grade", values: ["a", "b"]))));
        Assert.Equal(["9700003", "9700004", "9700005"], Ids(snapshot, Condition(Extension("poly", matched: false, unspecified: true))));

        // not は値のある商品だけを返す（値の無い商品は範囲の外とは言えない）
        Assert.Equal(["9700002"], Ids(snapshot, new SearchExpression { Not = Condition(Extension("poly", max: 2000)) }));

        // 欄やソフトが無い条件は当たらない（断らない）。not でも当たらない
        Assert.Empty(Ids(snapshot, Condition(Extension("missing", unspecified: true))));
        Assert.Empty(Ids(snapshot, new SearchExpression { Not = Condition(new() { Kind = "extension", Namespace = "other-tool", Field = "poly" }) }));

        // 写しを作った後に書いた値も、次の問い合わせから出る（置き場が書き込みに合わせて持つ）
        await PutExtensionAsync(seeded!, "9700003", """{ "poly": 10 }""");
        Assert.Equal(["9700001", "9700003"], Ids(snapshot, Condition(Extension("poly", max: 1500.5))));

        Assert.Equal("invalidCondition", Assert.Throws<QueryException>(() => Ids(snapshot, Condition(Extension("poly", matched: false)))).Code);
        Assert.Equal("invalidCondition", Assert.Throws<QueryException>(() => Ids(snapshot, Condition(new() { Kind = "extension", Namespace = "a b", Field = "poly" }))).Code);
        Assert.Equal("invalidChoice", Assert.Throws<QueryException>(() => Ids(snapshot, Condition(Extension("fits", choice: "maybe")))).Code);

        // 数を double で受けても、価格は整数だけ（小数を黙って切り捨てない）
        Assert.Equal("invalidCondition", Assert.Throws<QueryException>(() => Ids(snapshot, Condition(new() { Kind = "price", Min = 0.5 }))).Code);
        Assert.Contains(Catalogs.ConditionKinds(), kind => kind.Kind == "extension" && kind.Shape == "extension");
    }

    [Fact]
    public async Task 編集状況の項目に_人が直せる欄をextの名前で書ける()
    {
        var snapshot = await SnapshotAsync(async store =>
        {
            await SeedExtensionsAsync(store);
            await store.Extensions.ChangeSchemaAsync("outfit-checker", schema => schema! with
            {
                Fields = [.. schema!.Fields, new() { Key = "fitsWell", Label = "よく合う", Type = ExtensionFieldTypes.Bool, Editable = true }],
            });
            await PutExtensionAsync(store, "9700001", """{ "fitsWell": false }""");
        });
        ConditionRequest Edit(string choice, params string[] fields) => new() { Kind = "editStatus", Choice = choice, Fields = fields };

        // 真偽の「いいえ」も人が選んだ値なので入力済み。名前空間は extension と同じく畳む
        Assert.Equal(["9700001"], Ids(snapshot, Condition(Edit("edited", "ext:Outfit-Checker/fitsWell"))));
        Assert.Equal(["9700002", "9700003", "9700004", "9700005"], Ids(snapshot, Condition(Edit("unedited", "ext:outfit-checker/fitsWell"))));

        // 宣言に無い欄は断らず、全部の項目が無ければ当たらない（not でも当たらない）
        Assert.Empty(Ids(snapshot, Condition(Edit("unedited", "ext:outfit-checker/missing"))));
        Assert.Empty(Ids(snapshot, new SearchExpression { Not = Condition(Edit("edited", "ext:outfit-checker/missing")) }));
        Assert.Equal("invalidCondition", Assert.Throws<QueryException>(() => Ids(snapshot, Condition(Edit("unedited", "ext:a b/fitsWell")))).Code);
        Assert.Equal("invalidCondition", Assert.Throws<QueryException>(() => Ids(snapshot, Condition(Edit("unedited", "ext:outfit-checker/")))).Code);
    }

    [Fact]
    public async Task 拡張の欄の件数は_選択肢と真偽を値ごとに_数は記録のある無いだけを数え_whereの拡張の条件で絞る()
    {
        var snapshot = await SnapshotAsync(async store =>
        {
            await SeedExtensionsAsync(store);
            await store.Extensions.ChangeSchemaAsync("outfit-checker", schema => schema! with
            {
                Fields = [.. schema!.Fields, new() { Key = "count", Label = "回数", Type = ExtensionFieldTypes.Number, Editable = true }],
            });
        });
        string[] fields = ["extension:outfit-checker/grade", "extension:Outfit-Checker/fits", "extension:outfit-checker/poly"];

        var all = SearchEngine.Facets(snapshot, new FacetsRequest { Fields = fields }, Now);
        Assert.Equal([("a", "A", 1), ("b", "B", 1)], all.Fields[fields[0]].Select(value => (value.Value, value.Name, value.Count)));
        Assert.Equal([("no", 1), ("yes", 1)], all.Fields[fields[1]].Select(value => (value.Value, value.Count)));
        Assert.Empty(all.Fields[fields[2]]);
        Assert.Equal(new AvatarGroupCounts(2, all.Total - 2), all.ExtensionGroups![fields[2]]);
        Assert.Null(all.AvatarGroups);

        // 文字の一覧と avatarList は値ごと（avatarList は ID のまま）、日付は記録のある／無いだけ
        string[] lists = ["extension:outfit-checker/words", "extension:outfit-checker/fitted", "extension:outfit-checker/tested"];
        var listed = SearchEngine.Facets(snapshot, new FacetsRequest { Fields = lists }, Now);
        Assert.Equal([("y", 2), ("x", 1)], listed.Fields[lists[0]].Select(value => (value.Value, value.Count)));
        Assert.Equal([("9800001", (string?)null, 1)], listed.Fields[lists[1]].Select(value => (value.Value, value.Name, value.Count)));
        Assert.Empty(listed.Fields[lists[2]]);
        Assert.Equal(new AvatarGroupCounts(1, listed.Total - 1), listed.ExtensionGroups![lists[2]]);

        // where に拡張の条件を書くと、その中で数える
        var narrowed = SearchEngine.Facets(snapshot, new FacetsRequest
        {
            Where = Condition(new() { Kind = "extension", Namespace = "outfit-checker", Field = "poly", Max = 2000 }),
            Fields = fields,
        }, Now);
        Assert.Equal(1, narrowed.Total);
        Assert.Equal([("a", 1)], narrowed.Fields[fields[0]].Select(value => (value.Value, value.Count)));
        Assert.Equal(new AvatarGroupCounts(1, 0), narrowed.ExtensionGroups![fields[2]]);

        // 宣言に無い欄・ソフト・search の無い欄・形の違う名前は、決まった欄の打ち間違いと同じく断る
        foreach (var unknown in new[] { "extension:outfit-checker/missing", "extension:other-tool/poly", "extension:outfit-checker/count", "extension:outfit-checker", "extension:a b/poly", "outfit-checker/poly" })
        {
            Assert.Equal("unknownFacet", Assert.Throws<QueryException>(() =>
                SearchEngine.Facets(snapshot, new FacetsRequest { Fields = [unknown] }, Now)).Code);
        }

        // 省いた時は今までの6つだけ（拡張の欄は頼んだ時だけ）
        Assert.Null(SearchEngine.Facets(snapshot, new FacetsRequest(), Now).ExtensionGroups);
    }

    /// <summary>group の部品：行どうし AND・行の件数は facets の欄ごとに数え、ほかの行は where に書く。書き出して戻すと同じ指紋</summary>
    [Fact]
    public async Task 拡張のgroupの条件は_行どうしANDで絞り_行の件数はほかの行のもとでfacetsで数える()
    {
        var snapshot = await SnapshotAsync(async store =>
        {
            await SeedExtensionsAsync(store);
            await store.Extensions.ChangeSchemaAsync("outfit-checker", schema => schema! with
            {
                Fields = schema!.Fields.Select(field => field.Key is "fits" or "grade" ? field with { Group = "作り物の規約" } : field).ToList(),
            });
        });
        ConditionRequest Group(params (string Field, string Value)[] rows) => Grouped("作り物の規約", null, null, rows);
        ConditionRequest Grouped(string group, bool? matched, bool? unspecified, params (string Field, string Value)[] rows)
            => new() { Kind = "extensionGroup", Namespace = "Outfit-Checker", Group = group, Matched = matched, Unspecified = unspecified, Rows = rows.Select(row => new ExtensionGroupRowRequest(row.Field, row.Value)).ToList() };

        Assert.Equal(["9700001"], Ids(snapshot, Condition(Group(("fits", "yes"), ("grade", "a")))));
        Assert.Empty(Ids(snapshot, Condition(Group(("fits", "yes"), ("grade", "b")))));
        Assert.Equal(["9700001", "9700002"], Ids(snapshot, Condition(Group())));
        Assert.Equal(["9700003", "9700004", "9700005"], Ids(snapshot, Condition(Grouped("作り物の規約", false, true))));
        Assert.Equal(["9700002"], Ids(snapshot, new SearchExpression { Not = Condition(Group(("fits", "yes"))) }));

        // 無くなった行は絞らず、group ごと無ければ当たらない
        Assert.Equal(["9700002"], Ids(snapshot, Condition(Group(("gone", "yes"), ("fits", "no")))));
        Assert.Empty(Ids(snapshot, Condition(Grouped("無いまとまり", null, true))));

        // 行 grade の件数は、ほかの行（fits=no）を where に書いて欄ごとに数える
        var counted = SearchEngine.Facets(snapshot, new FacetsRequest { Where = Condition(Group(("fits", "no"))), Fields = ["extension:outfit-checker/grade"] }, Now);
        Assert.Equal([("b", 1)], counted.Fields["extension:outfit-checker/grade"].Select(value => (value.Value, value.Count)));

        Assert.Equal("invalidCondition", Assert.Throws<QueryException>(() => Ids(snapshot, Condition(Group(("fits", "yes"), ("fits", "no"))))).Code);
        Assert.Equal("invalidCondition", Assert.Throws<QueryException>(() => Ids(snapshot, Condition(Group(("fits", ""))))).Code);
        Assert.Equal("invalidCondition", Assert.Throws<QueryException>(() => Ids(snapshot, Condition(Grouped(" ", null, null)))).Code);
        Assert.Contains(Catalogs.ConditionKinds(), kind => kind.Kind == "extensionGroup");

        // 画面の状態（指定なしの行も値の空の行で持つ）を書き出して戻すと、同じ指紋になる
        var state = new SearchModuleState
        {
            Kind = nameof(SearchModuleKind.ExtensionGroup),
            Choice = ExtensionCondition.Reference("outfit-checker", "作り物の規約"),
            Fields = [ExtensionCondition.Reference("outfit-checker", "fits"), ExtensionCondition.Reference("outfit-checker", "grade")],
            Items = ["", "a"],
            ShowUnspecified = true,
        };
        var (query, unconverted) = SavedSearchExport.Of(new SearchHistoryEntry { Modules = [state] }, SearchModuleContext.Unused);
        Assert.Empty(unconverted);
        var request = query.Where!.Condition ?? query.Where.And!.Single().Condition!;
        Assert.Equal(["grade=a"], request.Rows!.Select(row => $"{row.Field}={row.Value}"));
        Assert.Equal(state.Fingerprint, ConditionKinds.ToState(request).Fingerprint);
    }

    [Fact]
    public void 保存した検索の拡張の条件は_APIの形に書き出せ_同じ状態に戻る()
    {
        var state = new SearchModuleState
        {
            Kind = nameof(SearchModuleKind.Extension),
            Fields = [ExtensionCondition.Reference("outfit-checker", "poly")],
            Min = "0.5",
            MaxEnabled = false,
            ShowUnspecified = true,
        };
        var (query, unconverted) = SavedSearchExport.Of(new SearchHistoryEntry { Modules = [state] }, SearchModuleContext.Unused);

        Assert.Empty(unconverted);
        var request = query.Where!.Condition ?? query.Where.And!.Single().Condition!;
        Assert.Equal(("extension", "outfit-checker", "poly", 0.5, (double?)null, true), (request.Kind, request.Namespace, request.Field, request.Min, request.Max, request.Unspecified));
        Assert.Equal(state.Fingerprint, (ConditionKinds.ToState(request) with { Max = null }).Fingerprint);
    }

    /// <summary>
    /// 数の欄の「外れ値を無視」（ユーザ判断 2026-12-02）：宣言に ignoreOutliers がある欄では、外れ値の商品を結果から外す（価格と同じく既定で外し、
    /// 上限を書いても外し、除く時も出さない）。宣言に無い欄・max を宣言した欄では切り替えを読まない。件数の where も同じ判定で絞る
    /// </summary>
    [Fact]
    public async Task 拡張の数の欄は_外れ値を無視すると外れ値の商品を結果から外す()
    {
        var store = new DataStore(new AppPaths(_root));

        // 10〜200 の20件と、桁違いの 100000 が1件（95%の位置は 200、その5倍の 1000 以上が外れ値）。値の無い商品が1件
        var values = Enumerable.Range(1, 20).Select(index => index * 10.0).Append(100000).ToList();
        for (var index = 0; index <= values.Count; index++)
        {
            await store.Items.SaveAsync(Item($"96{index:00000}", $"作り物の小物{index}"));
        }

        ExtensionField Weight(string key) => new() { Key = key, Label = "重さ", Type = ExtensionFieldTypes.Number, Search = true, IgnoreOutliers = true };
        await store.Extensions.ChangeSchemaAsync("weigher", _ => new ExtensionSchemaFile
        {
            Label = "作り物の計り",
            Software = "作り物のソフト",
            Fields = [Weight("weight"), Weight("plain") with { IgnoreOutliers = null }, Weight("capped") with { Max = 500 }],
        });
        for (var index = 0; index < values.Count; index++)
        {
            var number = values[index].ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            var json = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>($$"""{ "weight": {{number}}, "plain": {{number}}, "capped": {{number}} }""")!;
            await store.Extensions.ChangeValuesAsync("weigher", ExtensionTarget.Item($"96{index:00000}")!, (_, _) => new ExtensionValueFile { Values = new(json, StringComparer.Ordinal) });
        }

        var snapshot = await QuerySnapshot.LoadAsync(store);
        ConditionRequest Weighing(string field, double? min = null, double? max = null, bool? ignore = null, bool? unspecified = null)
            => new() { Kind = "extension", Namespace = "weigher", Field = field, Min = min, Max = max, IgnoreOutliers = ignore, Unspecified = unspecified };
        const string outlier = "9600020";
        const string valueless = "9600021";

        // 既定（省く）で外す。切ると出る。上限を外れ値より上に書いても外す
        Assert.Equal(11, Ids(snapshot, Condition(Weighing("weight", min: 100))).Length);
        Assert.DoesNotContain(outlier, Ids(snapshot, Condition(Weighing("weight", min: 100))));
        Assert.Contains(outlier, Ids(snapshot, Condition(Weighing("weight", min: 100, ignore: false))));
        Assert.Equal(12, Ids(snapshot, Condition(Weighing("weight", min: 100, ignore: false))).Length);
        Assert.Equal(20, Ids(snapshot, Condition(Weighing("weight", max: 200000))).Length);

        // 「記録の無い商品」を足しても外れ値の商品は戻らない。除く時も出さない（価格で外れ値だけの商品と同じ）
        Assert.Equal([.. Enumerable.Range(10, 11).Select(index => $"96{index - 1:00000}"), valueless], Ids(snapshot, Condition(Weighing("weight", min: 100, unspecified: true))));
        Assert.Equal(9, Ids(snapshot, new SearchExpression { Not = Condition(Weighing("weight", min: 100)) }).Length);
        Assert.Contains(outlier, Ids(snapshot, new SearchExpression { Not = Condition(Weighing("weight", max: 50, ignore: false)) }));
        Assert.DoesNotContain(outlier, Ids(snapshot, new SearchExpression { Not = Condition(Weighing("weight", max: 50)) }));

        // 宣言に ignoreOutliers が無い欄・max を宣言した欄は、切り替えを読まない
        Assert.Equal(12, Ids(snapshot, Condition(Weighing("plain", min: 100))).Length);
        Assert.Equal(12, Ids(snapshot, Condition(Weighing("capped", min: 100))).Length);

        // 件数の where も同じ判定（記録のある商品の数も外れ値を除く）
        var facets = SearchEngine.Facets(snapshot, new FacetsRequest { Where = Condition(Weighing("weight", min: 100)), Fields = ["extension:weigher/weight"] }, Now);
        Assert.Equal(11, facets.Total);
        Assert.Equal(new AvatarGroupCounts(11, 0), facets.ExtensionGroups!["extension:weigher/weight"]);

        // 書き出しは既定（外す）を省き、切った時だけ false を書く。戻すと同じ指紋（画面の既定も入）
        foreach (var ignore in new[] { true, false })
        {
            var state = ConditionKinds.ToState(Weighing("weight", min: 100, ignore: ignore ? null : false));
            Assert.Equal(ignore, state.IgnoreOutliers);
            var (query, unconverted) = SavedSearchExport.Of(new SearchHistoryEntry { Modules = [state] }, SearchModuleContext.Unused);
            Assert.Empty(unconverted);
            var request = query.Where!.Condition ?? query.Where.And!.Single().Condition!;
            Assert.Equal(ignore ? null : false, request.IgnoreOutliers);
            Assert.Equal(state.Fingerprint, ConditionKinds.ToState(request).Fingerprint);
        }
    }

    /// <summary>同じ欄の範囲を2つ置いた保存した検索は、OR のまとまりに書き出す（別の欄・別の種類とは AND）</summary>
    [Fact]
    public void 保存した検索の同じ欄の範囲2つは_ORに書き出す()
    {
        SearchModuleState Poly(string min, string max) => new()
        {
            Kind = nameof(SearchModuleKind.Extension),
            Fields = [ExtensionCondition.Reference("outfit-checker", "poly")],
            Min = min,
            Max = max,
        };
        var other = new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = [ExtensionCondition.Reference("outfit-checker", "size")], Min = "1", Max = "2" };
        var (query, unconverted) = SavedSearchExport.Of(new SearchHistoryEntry { Modules = [Poly("0", "2000"), other, Poly("50000", "100000")] }, SearchModuleContext.Unused);

        Assert.Empty(unconverted);
        var and = query.Where!.And!;
        Assert.Equal(2, and.Count);
        Assert.Equal([0d, 50000d], and[0].Or!.Select(leaf => leaf.Condition!.Min!.Value));
        Assert.Equal("size", and[1].Condition!.Field);
    }

    /// <summary>日付・avatarList・文字の「含む」も、書き出して読み直すと同じ状態（指紋）に戻る。型は状態に無いので、字の形で読み分ける</summary>
    [Fact]
    public void 保存した検索の日付_アバター_含むの条件も_APIの形から同じ状態に戻る()
    {
        SearchModuleState Of(string key) => new() { Kind = nameof(SearchModuleKind.Extension), Fields = [ExtensionCondition.Reference("outfit-checker", key)] };
        var date = Of("tested") with { Min = "2026-03-01", Max = "2026-03-31" };
        var avatars = Of("fitted") with { Items = [SearchModuleConditions.BaseKey + "作り物の素体", SearchModuleConditions.AvatarKey + "9700001"], MatchAll = true, MinEnabled = false, MaxEnabled = false };
        var text = Of("memo") with { Items = ["試し"], MinEnabled = false, MaxEnabled = false };

        // 「含む」の字を幾つか（2026-12-05）。AND は match: all、OR は match を書かない
        var texts = Of("memo") with { Items = ["試し", "別"], MatchAll = true, MinEnabled = false, MaxEnabled = false };
        var anyTexts = texts with { MatchAll = false };

        foreach (var state in new[] { date, avatars, text, texts, anyTexts })
        {
            var (query, unconverted) = SavedSearchExport.Of(new SearchHistoryEntry { Modules = [state] }, SearchModuleContext.Unused);
            Assert.Empty(unconverted);
            var request = query.Where!.Condition!;
            Assert.Equal(state.Fingerprint, ConditionKinds.ToState(request).Fingerprint);
        }

        var dateRequest = SavedSearchExport.Of(new SearchHistoryEntry { Modules = [date] }, SearchModuleContext.Unused).Query.Where!.Condition!;
        Assert.Equal((new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31), (double?)null), (dateRequest.From, dateRequest.To, dateRequest.Min));
        var avatarRequest = SavedSearchExport.Of(new SearchHistoryEntry { Modules = [avatars] }, SearchModuleContext.Unused).Query.Where!.Condition!;
        Assert.Equal(["9700001"], avatarRequest.Avatars!);
        Assert.Equal(["作り物の素体"], avatarRequest.Bases!);
        Assert.Null(avatarRequest.Values);
        var textsRequest = SavedSearchExport.Of(new SearchHistoryEntry { Modules = [texts] }, SearchModuleContext.Unused).Query.Where!.Condition!;
        Assert.Equal(["試し", "別"], textsRequest.Values!);
        Assert.Equal("all", textsRequest.Match);
        Assert.Null(SavedSearchExport.Of(new SearchHistoryEntry { Modules = [anyTexts] }, SearchModuleContext.Unused).Query.Where!.Condition!.Match);
    }

    [Fact]
    public void 拡張の条件で数の境と日付の境を一緒に書くと断る()
    {
        var error = Assert.Throws<QueryException>(() => ConditionKinds.ToState(new ConditionRequest
        {
            Kind = "extension", Namespace = "outfit-checker", Field = "tested", Min = 1, From = new DateOnly(2026, 1, 1),
        }));
        Assert.Equal("invalidCondition", error.Code);
    }
}

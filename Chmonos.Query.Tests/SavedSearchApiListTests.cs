using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Chmonos.Query.Search;

namespace Chmonos.Query.Tests;

/// <summary>
/// 保存した検索の一覧（<c>/v1/saved-searches</c>・docs/spec/local-api-internal.md ⑤）。
/// 戻した式を <c>POST /v1/search</c> の本文として読んで探した答えが、条件 <c>savedSearch</c> の答えと同じかを、条件の種類を混ぜて確かめる。
/// </summary>
public sealed class SavedSearchApiListTests : IDisposable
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

    private static SearchModuleState Module(string kind, Func<SearchModuleState, SearchModuleState>? change = null)
        => change?.Invoke(new SearchModuleState { Kind = kind }) ?? new SearchModuleState { Kind = kind };

    /// <summary>作り物の5件と、種類を混ぜた保存した検索（名前・ID は作り物）。</summary>
    private async Task<QuerySnapshot> SnapshotAsync()
    {
        var store = new DataStore(new AppPaths(_root));
        ItemRecord[] items =
        [
            Item("9700001", "夏の水着", booth => booth with { Category = new BoothCategory { Id = 1, Name = "3D衣装" }, Tags = ["夏"], WishListsCount = 300 },
                local => local with { Purchases = [new Purchase { Kind = PurchaseKind.ForSelf, Price = 1500 }], IsFavorite = true }),
            Item("9700002", "冬のコート", booth => booth with { Category = new BoothCategory { Id = 1, Name = "3D衣装" }, Tags = ["冬"], WishListsCount = 100 },
                local => local with { Purchases = [new Purchase { Kind = PurchaseKind.ForSelf, Price = 3000 }] }),
            Item("9700003", "夏の帽子", booth => booth with { Category = new BoothCategory { Id = 2, Name = "3D小物" }, Tags = ["夏"], WishListsCount = 300, IsAdult = true }),
            Item("9700004", "素材集", booth => booth with { WishListsCount = 50 }, local => local with { IsHidden = true }),
            Item("9700005", "対応つきの髪", booth => booth with { Category = new BoothCategory { Id = 3, Name = "3D装飾品" }, WishListsCount = 10 },
                local => local with { Avatars = [new AvatarLink { AvatarItemId = "7000001", Source = AvatarLinkSource.SupportSection }] }),
        ];

        foreach (var item in items)
        {
            await store.Items.SaveAsync(item);
        }

        await store.SavedSearches.SaveAsync(new Chmonos.Core.Services.SavedSearchList
        {
            Entries =
            [
                new SearchHistoryEntry
                {
                    Name = "文字と対象", Text = "夏", Targets = ["name", "知らない対象"], KanaInsensitive = true, Folder = "季節",
                    Modules = [Module("Category", state => state with { Items = ["3D衣装", "3D小物"] }), Module("Price", state => state with { Min = "", Max = "2000" })],
                },

                // 範囲の同じ種類は「どれかに当たる」、除くは全部通る
                new SearchHistoryEntry
                {
                    Name = "範囲", Sort = "名前順", View = ResultView.List,
                    Modules =
                    [
                        Module("WishList", state => state with { Min = "0", Max = "50" }),
                        Module("WishList", state => state with { Min = "250", Max = "400" }),
                        Module("WishList", state => state with { Min = "290", MaxEnabled = false, Exclude = true }),
                    ],
                },
                new SearchHistoryEntry
                {
                    Name = "選ぶと除く", KeepSort = true, KeepView = true,
                    Modules =
                    [
                        Module("Adult", state => state with { Choice = "general" }),
                        Module("Avatar", state => state with { Items = ["avatar:7000001"], Exclude = true }),
                        Module("BoothTag", state => state with { Items = ["冬"], Enabled = false }),
                        Module("Shop", state => state with { Items = [] }),
                    ],
                },
                new SearchHistoryEntry
                {
                    Name = "入れ子",
                    Modules =
                    [
                        Module("SavedSearch", state => state with { Items = ["文字と対象"], IgnoreText = true }),
                        Module("PublishedAt", state => state with { Min = "", Max = "", Exclude = true }),
                    ],
                },
                new SearchHistoryEntry
                {
                    Name = "書けない物", Text = "夏", SearchAlternates = true,
                    Modules =
                    [
                        Module("UnityProjectContents", state => state with { Items = ["D:/proj"] }),
                        Module("Recent", state => state with { Min = "0", Max = "7", ShowUnspecified = true }),
                        Module("FutureKind", state => state with { Items = ["x"] }),
                    ],
                },
                new SearchHistoryEntry { Name = "輪A", Modules = [Module("SavedSearch", state => state with { Items = ["輪B"] })] },
                new SearchHistoryEntry { Name = "輪B", Modules = [Module("SavedSearch", state => state with { Items = ["輪A"] })] },
            ],
        });

        return await QuerySnapshot.LoadAsync(store);
    }

    private static string[] Ids(QuerySnapshot snapshot, SearchExpression? where, TextOptionsRequest? options = null)
        => SearchEngine.Filter(snapshot, where, true, true, options, Now).Select(item => item.Id).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task 戻した式を検索の本文として読むと_条件savedSearchと同じ商品に当たる()
    {
        var snapshot = await SnapshotAsync();
        var page = SavedSearchApiList.Page(snapshot, null, null, Now);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(page, QueryJson.Context.SavedSearchPage));

        foreach (var item in json.RootElement.GetProperty("items").EnumerateArray())
        {
            var name = item.GetProperty("name").GetString()!;
            if (item.GetProperty("unconverted").GetArrayLength() > 0 || item.GetProperty("inCycle").GetBoolean())
            {
                continue;
            }

            // 外のツールと同じ道：答えの search をそのまま検索の本文として読む
            var request = JsonSerializer.Deserialize(item.GetProperty("search").GetRawText(), QueryJson.Context.SearchRequest)!;
            var expected = Ids(snapshot, new SearchExpression { Condition = new ConditionRequest { Kind = "savedSearch", Values = [name] } });
            Assert.Equal(expected, Ids(snapshot, request.Where, request.TextOptions));
        }

        // search の中は値のある欄だけ（null を書かない）。外側の欄は答えの決まりどおり null も書く
        static IEnumerable<JsonElement> Walk(JsonElement element)
            => element.ValueKind switch
            {
                JsonValueKind.Object => element.EnumerateObject().SelectMany(property => Walk(property.Value).Prepend(property.Value)),
                JsonValueKind.Array => element.EnumerateArray().SelectMany(Walk),
                _ => [],
            };
        var items = json.RootElement.GetProperty("items").EnumerateArray().ToList();
        Assert.All(items, item => Assert.DoesNotContain(Walk(item.GetProperty("search")), value => value.ValueKind == JsonValueKind.Null));
        Assert.Equal(JsonValueKind.Null, items[1].GetProperty("folder").ValueKind);
        Assert.Equal(JsonValueKind.Null, items[2].GetProperty("sort").ValueKind);
        Assert.False(items[2].GetProperty("search").TryGetProperty("textOptions", out _));

        // 確かめた物が空振りでない（当たる物も外れる物もある）
        Assert.Equal(["9700001"], Ids(snapshot, new SearchExpression { Condition = new ConditionRequest { Kind = "savedSearch", Values = ["文字と対象"] } }));
        Assert.Equal(["9700004", "9700005"], Ids(snapshot, new SearchExpression { Condition = new ConditionRequest { Kind = "savedSearch", Values = ["範囲"] } }));
        Assert.Equal(["9700001", "9700002", "9700004"], Ids(snapshot, new SearchExpression { Condition = new ConditionRequest { Kind = "savedSearch", Values = ["選ぶと除く"] } }));
    }

    [Fact]
    public async Task 一覧は人が決めた並びで_名前とフォルダと含める物と要約を出す()
    {
        var snapshot = await SnapshotAsync();
        var page = SavedSearchApiList.Page(snapshot, null, null, Now);

        Assert.Equal(["文字と対象", "範囲", "選ぶと除く", "入れ子", "書けない物", "輪A", "輪B"], page.Items.Select(item => item.Name).ToArray());
        Assert.Equal(7, page.Total);
        Assert.Null(page.NextCursor);

        var text = page.Items[0];
        Assert.Equal("季節", text.Folder);
        Assert.Equal("夏", text.Text);
        Assert.StartsWith("夏", text.Summary);
        Assert.Equal("入手日が新しい順", text.Sort);
        Assert.Equal("card", text.View);
        Assert.False(text.KeepSort || text.KeepView);
        Assert.Equal(["name"], text.Search.TextOptions!.Targets);
        Assert.False(text.Search.TextOptions.KanaSensitive);

        Assert.Equal(("名前順", "list"), (page.Items[1].Sort, page.Items[1].View));
        var kept = page.Items[2];
        Assert.Equal((null, null, true, true), (kept.Sort, kept.View, kept.KeepSort, kept.KeepView));
        Assert.Null(kept.Search.TextOptions);

        // 効かせていない・絞らない条件は入れない（選ぶ条件と、除く対応アバターの2つだけ）
        var and = kept.Search.Where!.And!;
        Assert.Equal(2, and.Count);
        Assert.Equal("adult", and[0].Condition!.Kind);
        Assert.Equal("avatar", and[1].Not!.Condition!.Kind);

        // 入れ子は名前のまま。日付の無い作り物では、空欄の境の日付の条件は絞らないので入らない
        var nested = page.Items[3].Search.Where!.Condition!;
        Assert.Equal(("savedSearch", false), (nested.Kind, nested.UseText));

        Assert.Null(page.Items[5].Search.Where!.Condition!.UseText);
        Assert.True(page.Items[5].InCycle && page.Items[6].InCycle);
        Assert.False(page.Items[0].InCycle);
    }

    [Fact]
    public async Task 書けない条件と別表記は_式から落としてunconvertedで言う()
    {
        var snapshot = await SnapshotAsync();
        var item = SavedSearchApiList.Page(snapshot, null, null, Now).Items.Single(entry => entry.Name == "書けない物");

        Assert.Equal(
            [("searchAlternates", "searchAlternates"), ("UnityProjectContents", "unsupportedKind"), ("FutureKind", "unsupportedKind")],
            item.Unconverted.Select(part => (part.Kind, part.Reason)).ToArray());
        // 最近が式に入るようになったので、文字は And の中にある
        Assert.Equal("夏", Assert.Single(Expressions(item.Search.Where!), expression => expression.Text is not null).Text);

        // 「記録の無い商品も表示」の最近は、2026-12-02 から recent の unspecified で書ける
        var recent = Assert.Single(Expressions(item.Search.Where!).Select(expression => expression.Condition).OfType<ConditionRequest>(), condition => condition.Kind == "recent");
        Assert.True(recent.Unspecified);
        Assert.Null(recent.Matched);
    }

    private static IEnumerable<SearchExpression> Expressions(SearchExpression expression)
        => new[] { expression }.Concat((expression.And ?? []).Concat(expression.Or ?? []).Concat(expression.Not is { } not ? [not] : []).SelectMany(Expressions));

    [Fact]
    public async Task 続きの印で分けて返し_別の一覧の印は断る()
    {
        var snapshot = await SnapshotAsync();
        var first = SavedSearchApiList.Page(snapshot, null, 3, Now);
        Assert.Equal(["文字と対象", "範囲", "選ぶと除く"], first.Items.Select(item => item.Name).ToArray());
        Assert.NotNull(first.NextCursor);

        var second = SavedSearchApiList.Page(snapshot, first.NextCursor, 200, Now);
        Assert.Equal(["入れ子", "書けない物", "輪A", "輪B"], second.Items.Select(item => item.Name).ToArray());
        Assert.Null(second.NextCursor);

        Assert.Equal("invalidCursor", Assert.Throws<QueryException>(() => SavedSearchApiList.Page(snapshot, "abc", 10, Now)).Code);
        var recentCursor = ListPages.Take(new[] { 1, 2 }, value => [ListPages.Text(value)], (left, right) => string.CompareOrdinal(left[0], right[0]), "recent", 1, null, 1).NextCursor;
        Assert.Equal("invalidCursor", Assert.Throws<QueryException>(() => SavedSearchApiList.Page(snapshot, recentCursor, 10, Now)).Code);
    }

    /// <summary>
    /// 上の作り物に無かった種類（ユーザータグ・属性の幅・改変・日付の「どれか」・書けない値）も、式に戻して同じ商品に当たり、
    /// null の欄を書かない（試験の点検 2026-11-28 の保存した検索の中4。期待は手で数えた ID）
    /// </summary>
    [Fact]
    public async Task 上に無い種類も_戻した式で同じ商品に当たり_書けない値はunconvertedで言う()
    {
        var store = new DataStore(new AppPaths(Path.Combine(_root, "kinds")));
        static DateTimeOffset Jst(int month, int day) => new(2025, month, day, 12, 0, 0, TimeSpan.FromHours(9));
        ItemRecord[] items =
        [
            Item("9700101", "作り物A", booth => booth with { PublishedAt = Jst(3, 1) },
                local => local with { UserTags = [new UserTagAssignment { Top = "季節", Subs = ["夏"] }], Attributes = new Dictionary<string, int> { ["かわいい"] = 80 } }),
            Item("9700102", "作り物B", booth => booth with { PublishedAt = Jst(11, 20) },
                local => local with { UserTags = [new UserTagAssignment { Top = "季節" }], Attributes = new Dictionary<string, int> { ["かわいい"] = 20 } }),
            Item("9700103", "作り物C", booth => booth with { PublishedAt = Jst(6, 1) }),
        ];
        foreach (var item in items)
        {
            await store.Items.SaveAsync(item);
        }

        static SearchHistoryEntry Entry(string name, params SearchModuleState[] modules) => new() { Name = name, Modules = modules };
        await store.SavedSearches.SaveAsync(new Chmonos.Core.Services.SavedSearchList
        {
            Entries =
            [
                Entry("小分類", Module("UserTag", state => state with { UserTags = [new UserTagCondition { Top = "季節", Subs = ["夏"] }] })),
                Entry("小分類なし", Module("UserTag", state => state with { UserTags = [new UserTagCondition { Top = "季節", NoSub = true }] })),
                Entry("属性の幅", Module("Attribute", state => state with { Ranges = [new AttributeRange("かわいい", 50, 100)] })),

                // 日付の同じ種類は「どれか」：3月と11月のどちらか、から11月15日〜25日を除く
                Entry(
                    "日付のどれか",
                    Module("PublishedAt", state => state with { Min = "2025-01-01", Max = "2025-03-31" }),
                    Module("PublishedAt", state => state with { Min = "2025-11-01", Max = "2025-11-30" }),
                    Module("PublishedAt", state => state with { Min = "2025-11-15", Max = "2025-11-25", Exclude = true })),

                // 改変は記録の無い作り物なので、どの商品も使っていない（当たる物は無い）
                Entry("改変", Module("Modification", state => state with { Modifications = [new ModificationCondition { Avatar = "7000001" }] })),
                Entry("書けない値", Module("Avatar", state => state with { Items = ["知らない鍵"] })),
            ],
        });
        var snapshot = await QuerySnapshot.LoadAsync(store);

        var page = SavedSearchApiList.Page(snapshot, null, null, Now);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(page, QueryJson.Context.SavedSearchPage));
        var expected = new Dictionary<string, string[]>
        {
            ["小分類"] = ["9700101"],
            ["小分類なし"] = ["9700102"],
            ["属性の幅"] = ["9700101"],
            ["日付のどれか"] = ["9700101"],
            ["改変"] = [],
        };

        foreach (var item in json.RootElement.GetProperty("items").EnumerateArray())
        {
            var name = item.GetProperty("name").GetString()!;
            var search = item.GetProperty("search");
            Assert.DoesNotContain("null", search.GetRawText(), StringComparison.Ordinal);
            if (!expected.TryGetValue(name, out var ids))
            {
                continue;
            }

            Assert.Equal(0, item.GetProperty("unconverted").GetArrayLength());
            var request = JsonSerializer.Deserialize(search.GetRawText(), QueryJson.Context.SearchRequest)!;
            var core = Ids(snapshot, new SearchExpression { Condition = new ConditionRequest { Kind = "savedSearch", Values = [name] } });
            Assert.True(ids.SequenceEqual(core), $"Core {name}: [{string.Join(",", core)}]");
            var api = Ids(snapshot, request.Where, request.TextOptions);
            Assert.True(ids.SequenceEqual(api), $"API {name}: [{string.Join(",", api)}]");

            // 書き込みの道で保存の形へ戻して書き出し直すと、同じ式になる（読む口の答えを書く口が断らない）
            var context = snapshot.ConditionContext(Now);
            var entry = Search.SavedSearchImport.ToEntry(JsonSerializer.Deserialize(search.GetRawText(), QueryJson.Context.SavedSearchQuery), context);
            Assert.Equal(
                JsonSerializer.Serialize(JsonSerializer.Deserialize(search.GetRawText(), QueryJson.Context.SavedSearchQuery), QueryJson.Context.SavedSearchQuery),
                JsonSerializer.Serialize(SavedSearchExport.Of(entry, context).Query, QueryJson.Context.SavedSearchQuery));
        }

        // 種類ごとの形：日付は同じ種類の or と not、ユーザータグは小分類と「小分類なし」
        var dates = page.Items.Single(item => item.Name == "日付のどれか").Search.Where!.And!;
        Assert.Equal(2, dates[0].Or!.Count);
        Assert.Equal("publishedAt", dates[1].Not!.Condition!.Kind);
        Assert.Equal(["夏"], page.Items.Single(item => item.Name == "小分類").Search.Where!.Condition!.Tags![0].Subs);
        Assert.True(page.Items.Single(item => item.Name == "小分類なし").Search.Where!.Condition!.Tags![0].NoSub);
        var attribute = page.Items.Single(item => item.Name == "属性の幅").Search.Where!.Condition!;
        Assert.Equal(new AttributeRangeRequest("かわいい", 50, 100), Assert.Single(attribute.Ranges!));
        Assert.Equal("7000001", page.Items.Single(item => item.Name == "改変").Search.Where!.Condition!.Modifications![0].Avatar);

        var unsupported = page.Items.Single(item => item.Name == "書けない値");
        Assert.Equal([("avatar", "unsupportedValue")], unsupported.Unconverted.Select(part => (part.Kind, part.Reason)).ToArray());
        Assert.Null(unsupported.Search.Where);
    }

    // ---- 保存の形へ戻す（外から使う API の保存した検索の書き込み・2026-12-04。SavedSearchImport） ----

    [Fact]
    public async Task 書き出した式を保存の形へ戻して書き出し直すと_送った式と同じになる()
    {
        var snapshot = await SnapshotAsync();
        var context = snapshot.ConditionContext(Now);
        var page = SavedSearchApiList.Page(snapshot, null, null, Now);
        var checkedCount = 0;
        foreach (var item in page.Items.Where(item => item.Unconverted.Count == 0))
        {
            var sent = JsonSerializer.Serialize(item.Search, QueryJson.Context.SavedSearchQuery);
            var entry = SavedSearchImport.ToEntry(JsonSerializer.Deserialize(sent, QueryJson.Context.SavedSearchQuery), context);
            var (back, unconverted) = SavedSearchExport.Of(entry, context);
            Assert.Empty(unconverted);
            Assert.Equal(sent, JsonSerializer.Serialize(back, QueryJson.Context.SavedSearchQuery));
            checkedCount++;
        }

        // 文字と対象・範囲の or と除く・選ぶと除く・入れ子・輪 を通した
        Assert.True(checkedCount >= 5, $"{checkedCount}");
    }

    [Fact]
    public async Task 省いた既定は埋めて受け_文字の照らし方を省くと検索の既定になる()
    {
        var snapshot = await SnapshotAsync();
        var entry = SavedSearchImport.ToEntry(
            Query("""{"where":{"and":[{"text":" 夏 "},{"condition":{"kind":"avatar","avatars":["7000001"]}}]}}"""), snapshot.ConditionContext(Now));

        Assert.Equal("夏", entry.Text);
        Assert.False(entry.CaseSensitive || entry.WidthSensitive || entry.KanaInsensitive);
        Assert.Equal(["avatar:7000001"], Assert.Single(entry.Modules).Items);
    }

    [Theory]
    [InlineData("""{"where":{"and":[{"condition":{"kind":"wishCount","min":0,"max":50}},{"condition":{"kind":"wishCount","min":250}}]}}""", "unsupportedSearch")]
    [InlineData("""{"where":{"or":[{"condition":{"kind":"category","values":["3D衣装"]}},{"condition":{"kind":"shop","values":["x"]}}]}}""", "unsupportedSearch")]
    [InlineData("""{"where":{"or":[{"condition":{"kind":"wishCount","min":0}},{"text":"夏"}]}}""", "unsupportedSearch")]
    [InlineData("""{"where":{"not":{"text":"夏"}}}""", "unsupportedSearch")]
    [InlineData("""{"where":{"not":{"condition":{"kind":"adult","choice":"general"}}}}""", "unsupportedSearch")]
    [InlineData("""{"where":{"and":[{"and":[{"text":"夏"}]}]}}""", "unsupportedSearch")]
    [InlineData("""{"where":{"and":[{"text":"夏"},{"text":"冬"}]}}""", "unsupportedSearch")]
    [InlineData("""{"where":{"and":[{"condition":{"kind":"category","values":["3D衣装"]}},{"text":"夏"}]}}""", "unsupportedSearch")]
    [InlineData("""{"where":{"condition":{"kind":"shop","values":[]}}}""", "unsupportedSearch")]
    [InlineData("""{"textOptions":{"caseSensitive":true}}""", "unsupportedSearch")]
    [InlineData("""{"where":{"text":"夏"},"textOptions":{"targets":["知らない"]}}""", "unknownTarget")]
    [InlineData("""{"where":{"condition":{"kind":"知らない種類"}}}""", "unknownCondition")]
    [InlineData("""{"where":{"and":[{"text":"夏"}],"not":{"condition":{"kind":"category","values":["3D衣装"]}}}}""", "invalidExpression")]
    public async Task 保存の形に戻すと条件が変わる式と読めない値は_400で断る(string body, string code)
    {
        var snapshot = await SnapshotAsync();

        var problem = Assert.Throws<QueryException>(() => SavedSearchImport.ToEntry(Query(body), snapshot.ConditionContext(Now)));

        Assert.Equal(400, problem.Status);
        Assert.Equal(code, problem.Code);
    }

    private static SavedSearchQuery Query(string json) => JsonSerializer.Deserialize(json, QueryJson.Context.SavedSearchQuery)!;
}

using System.Text.Json;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Xunit;

namespace Chmonos.App.Tests;

/// <summary>検索の表示順を拡張データの欄で選ぶ。</summary>
public class SearchExtensionSortTests
{
    private const string Ns = "fitting";

    private static readonly ExtensionField Polygons = new() { Key = "polygons", Label = "ポリゴン数", Type = ExtensionFieldTypes.Number, Search = true };

    private static readonly ExtensionField Size = new()
    {
        Key = "size", Label = "大きさ", Type = ExtensionFieldTypes.Choice, Search = true,
        Options = [new ExtensionChoice { Value = "s", Label = "小" }, new ExtensionChoice { Value = "l", Label = "大" }],
    };

    private static Task DeclareAsync(TestApp app, params ExtensionField[] fields)
        => app.Services.Store.Extensions.ChangeSchemaAsync(Ns, _ => new ExtensionSchemaFile { Label = "作り物の道具", Software = "作り物のソフト", Fields = fields });

    private static Task WriteAsync(TestApp app, string itemId, string json)
        => app.Services.Store.Extensions.ChangeValuesAsync(
            Ns, ExtensionTarget.Item(itemId)!, (_, _) => new ExtensionValueFile { Values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)! }, changedBy: Ns);

    private static async Task SeedAsync(TestApp app)
    {
        for (var index = 1; index <= 4; index++)
        {
            await app.AddItemAsync(Make.Item($"300000{index}", $"作り物の衣装{index}"));
        }

        await DeclareAsync(
            app,
            Polygons,
            Size,
            new ExtensionField { Key = "page", Label = "ページ", Type = ExtensionFieldTypes.Url, Search = true },
            new ExtensionField { Key = "hidden", Label = "検索しない", Type = ExtensionFieldTypes.Number });
        await WriteAsync(app, "3000001", """{"polygons": 2000, "size": "l"}""");
        await WriteAsync(app, "3000002", """{"polygons": 9000, "size": "s"}""");
        await WriteAsync(app, "3000003", """{"polygons": 500, "size": "l"}""");
    }

    private static async Task<SearchViewModel> StartLoadedAsync(TestApp app)
    {
        var search = (await app.StartAsync()).Search;
        await app.Services.Store.Extensions.LoadSearchIndexAsync();
        await UiThread.Until(() => search.SortFields.Any(field => field.Kind == SortKind.Extension && field.Software is not null), "欄が表示順に並ぶ");
        await app.SettleAsync();
        return search;
    }

    private static string Order(SearchViewModel search) => string.Concat(search.DisplayItems.OfType<ItemCardViewModel>().Select(card => card.Item.Id[^1]));

    private static SortMenuEntry? Plugins(SearchViewModel search) => search.SortMenu.SingleOrDefault(entry => entry.Label == SearchModuleCatalog.OtherSoftware);

    [Fact]
    public Task ソフトの段の下に_並べられる欄だけが宣言の順に並ぶ() => TestApp.Run(async app =>
    {
        await SeedAsync(app);
        var search = await StartLoadedAsync(app);

        var software = Assert.Single(Plugins(search)!.Children);
        Assert.Equal("作り物の道具", software.Label);
        Assert.Equal(["ポリゴン数", "大きさ"], software.Children.Select(entry => entry.Label));
        Assert.False(Plugins(search)!.IsChecked);
    });

    [Fact]
    public Task ソフトをつないでいなければ_プラグインの段を出さない() => TestApp.Run(async app =>
        Assert.Null(Plugins((await app.StartAsync()).Search)));

    [Fact]
    public Task 選ぶとその値で並び_値の無い商品は向きによらず後ろ() => TestApp.Run(async app =>
    {
        await SeedAsync(app);
        var search = await StartLoadedAsync(app);

        Plugins(search)!.Children[0].Children[0].ChooseCommand!.Execute(null);
        await app.SettleAsync();
        Assert.Equal("2134", Order(search));
        Assert.Equal("大きい順", search.DescendingLabel);
        Assert.True(Plugins(search)!.IsChecked && Plugins(search)!.Children[0].IsChecked);

        search.SortsAscending = true;
        await app.SettleAsync();
        Assert.Equal("3124", Order(search));

        // 選択肢は宣言の順が既定
        Plugins(search)!.Children[0].Children[1].ChooseCommand!.Execute(null);
        await app.SettleAsync();
        Assert.True(search.SortsAscending);
        Assert.Equal("2134", Order(search));
    });

    [Fact]
    public Task 並べている間に値が書かれると_並べ直す() => TestApp.Run(async app =>
    {
        await SeedAsync(app);
        var search = await StartLoadedAsync(app);
        search.SortField = search.SortFields.First(field => field.ExtensionField == "fitting/polygons");
        await app.SettleAsync();

        await WriteAsync(app, "3000004", """{"polygons": 99999}""");

        await UiThread.Until(() => Order(search) == "4213", "書いた値で並べ直す");
    });

    /// <summary>欄は起動の裏で読む。読み終える前に既定へ戻して書くと、覚えていた順が毎回消える。</summary>
    [Fact]
    public Task 次の起動でも_欄を読み終えた後にその順で並び_覚えた順を上書きしない() => TestApp.Run(async app =>
    {
        await SeedAsync(app);
        var saved = new SearchSortState { Kind = "Extension", ExtensionField = "fitting/polygons", Descending = false };
        await app.Services.SettingsStore.UpdateUiStateAsync(state => state with { SearchSort = saved });

        var search = (await app.StartAsync()).Search;
        await app.SettleAsync();
        Assert.Equal(saved, app.Services.SettingsStore.UiState.SearchSort);

        await app.Services.Store.Extensions.LoadSearchIndexAsync();
        await UiThread.Until(() => Order(search) == "3124", "読み終えた後に並ぶ");
        Assert.Equal("ポリゴン数", search.SortField.Label);
        Assert.Equal(saved, app.Services.SettingsStore.UiState.SearchSort);
    });

    [Fact]
    public Task 欄が無くなると_既定の順へ戻る() => TestApp.Run(async app =>
    {
        await SeedAsync(app);
        var search = await StartLoadedAsync(app);
        search.SortField = search.SortFields.First(field => field.ExtensionField == "fitting/polygons");

        await DeclareAsync(app, Size);

        await UiThread.Until(() => search.SortField.Kind == SortKind.Category, "既定へ戻る");
        Assert.True(search.SortsAscending);
        Assert.Equal(["大きさ"], Plugins(search)!.Children[0].Children.Select(entry => entry.Label));
    });

    [Fact]
    public Task 保存した検索の言い方から_欄と向きを戻す() => TestApp.Run(async app =>
    {
        await SeedAsync(app);
        var search = await StartLoadedAsync(app);

        search.ApplySaved(new SearchHistoryEntry { Sort = "作り物の道具：ポリゴン数 が小さい順" });
        await app.SettleAsync();

        Assert.Equal("fitting/polygons", search.Sort.ExtensionField);
        Assert.Equal("3124", Order(search));
    });
}

using System.Text.Json;
using System.Windows;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace ViewShot;

/// <summary>
/// 条件「ほかのソフトの情報」（docs/spec/local-api-extensions-search.md「検索の条件」）。欄の型ごとの節（数・真偽・選択肢）と、
/// 照らせない時の文（欄が無い）を撮る。メニューの並びと文言は試験（SearchExtensionModuleTests）で見る
/// </summary>
internal static partial class Scenes
{
    private const string ExtensionNs = "fitting";

    private static IEnumerable<Scene> SearchExtensionScenes =>
    [
        new("search-extension-types", "ほかのソフトの情報：数（範囲を入れた）・真偽（はい）・選択肢（1つ積んだ）の3つの条件", async context =>
        {
            var (search, root) = await StartExtensionFiltersAsync(context);
            var number = AddExtension(search, "作り物の試着ツール：ポリゴン数");
            number.MinText = "20000";
            number.MaxText = "70000";
            var flag = AddExtension(search, "作り物の試着ツール：揺れものあり");
            flag.SelectedBool = flag.BoolOptions[0];
            var size = AddExtension(search, "作り物の試着ツール：大きさ");
            size.Choices.Add("大きい");
            await context.SettleAsync();
            return FiltersShot(root);
        }),
        new("search-extension-problem", "ほかのソフトの情報：欄が無くなった条件（保存した時の名前と「この条件の欄はありません」）と、記録の無い商品も出す数の条件", async context =>
        {
            var (search, root) = await StartExtensionFiltersAsync(context);
            var number = AddExtension(search, "作り物の試着ツール：ポリゴン数");
            number.ShowUnspecified = true;
            search.ApplySaved(new SearchHistoryEntry
            {
                Modules =
                [
                    number.Save(),
                    new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = [$"{ExtensionNs}/gone"], Summary = "作り物の試着ツール：テクスチャの枚数：3〜8" },
                ],
            });
            await context.SettleAsync();
            return FiltersShot(root);
        }),
    ];

    /// <summary>作り物の8件のうち偶数番に値を書き、数・真偽・選択肢の欄を宣言して読み込む。</summary>
    private static async Task<(SearchViewModel Search, FrameworkElement Root)> StartExtensionFiltersAsync(SceneContext context)
    {
        var (search, root) = await StartCatalogFiltersAsync(context);
        var repo = context.Services.Store.Extensions;
        await repo.ChangeSchemaAsync(ExtensionNs, _ => new ExtensionSchemaFile
        {
            Label = "作り物の試着ツール",
            Fields =
            [
                new() { Key = "polygons", Label = "ポリゴン数", Type = ExtensionFieldTypes.Number, Search = true },
                new() { Key = "physbones", Label = "揺れものあり", Type = ExtensionFieldTypes.Bool, Search = true },
                new()
                {
                    Key = "size", Label = "大きさ", Type = ExtensionFieldTypes.Choice, Search = true,
                    Options = [new() { Value = "s", Label = "小さい" }, new() { Value = "l", Label = "大きい" }],
                },
            ],
        });
        var items = search.CreateModuleContext().Items;
        for (var index = 0; index < items.Count; index += 2)
        {
            var values = JsonSerializer.SerializeToElement(new { polygons = 15000 + (index * 9000), physbones = index % 4 == 0, size = index < 4 ? "s" : "l" })
                .EnumerateObject().ToDictionary(pair => pair.Name, pair => pair.Value.Clone(), StringComparer.Ordinal);
            await repo.ChangeValuesAsync(ExtensionNs, ExtensionTarget.Item(items[index].Id)!, (_, _) => new ExtensionValueFile { Values = values });
        }

        await repo.LoadSearchIndexAsync();
        await SceneContext.UntilAsync(() => search.ModuleMenu.Any(heading => heading.Title == SearchModuleCatalog.OtherSoftware), "ほかのソフトの欄がメニューに並ぶ");
        return (search, root);
    }

    private static ExtensionModule AddExtension(SearchViewModel search, string label)
    {
        var before = search.Modules.ToList();
        search.ModuleMenu.Where(heading => heading.Title == SearchModuleCatalog.OtherSoftware)
            .SelectMany(heading => heading.Entries).OfType<SearchModuleMenuEntry>()
            .First(entry => entry.Label == label).AddCommand.Execute(null);
        return (ExtensionModule)search.Modules.Except(before).Single();
    }
}

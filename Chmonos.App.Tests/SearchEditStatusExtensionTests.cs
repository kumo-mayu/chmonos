using System.Text.Json;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>
/// 条件「編集状況」の項目に並ぶ、ほかのソフトの人が直せる欄（editable）。
/// docs/spec/local-api-extensions-search.md「条件「編集状況」に、人が直せる欄を足す」
/// </summary>
public class SearchEditStatusExtensionTests
{
    private const string Ns = "fitting";

    private static readonly ExtensionField[] Fields =
    [
        // ソフトが入れる欄（search だけ）は人の入れ忘れではないので、項目に並べない
        new() { Key = "polygons", Label = "ポリゴン数", Type = ExtensionFieldTypes.Number, Search = true },
        new() { Key = "count", Label = "回数", Type = ExtensionFieldTypes.Number, Editable = true },
        new() { Key = "good", Label = "よく合う", Type = ExtensionFieldTypes.Bool, Editable = true },
    ];

    private static async Task<SearchViewModel> StartLoadedAsync(TestApp app)
    {
        for (var index = 1; index <= 5; index++)
        {
            await app.AddItemAsync(Make.Item($"300000{index}", $"作り物の衣装{index}"));
        }

        var repo = app.Services.Store.Extensions;
        await repo.ChangeSchemaAsync(Ns, _ => new ExtensionSchemaFile { Label = "作り物の道具", Software = "作り物のソフト", Fields = Fields });

        // 数の 0 と真偽の「いいえ」も人が入れた値（入力済み）
        await WriteAsync(repo, "3000001", """{"polygons": 1000, "count": 3, "good": true}""");
        await WriteAsync(repo, "3000002", """{"count": 0, "good": false}""");
        await WriteAsync(repo, "3000003", """{"polygons": 9000}""");
        var search = (await app.StartAsync()).Search;
        await repo.LoadSearchIndexAsync();
        await app.SettleAsync();
        return search;
    }

    private static Task WriteAsync(ExtensionRepository repo, string itemId, string json)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
        return repo.ChangeValuesAsync(Ns, ExtensionTarget.Item(itemId)!, (_, _) => new ExtensionValueFile { Values = values }, changedBy: ExtensionWriters.User);
    }

    private static UneditedModule Open(SearchViewModel search, params string[] fields)
    {
        search.ApplySaved(new SearchHistoryEntry
        {
            Modules = [new SearchModuleState { Kind = nameof(SearchModuleKind.Unedited), Choice = EditStatusCondition.MissingKey, Fields = fields }],
        });
        return search.Modules.OfType<UneditedModule>().Single();
    }

    private static string Ext(string key) => EditFieldsMissing.ExtensionKeyOf(Ns, key);

    [Fact]
    public Task 項目にはeditableの欄だけを並べ_入れると値の無い商品に絞る() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var module = Open(search, "userTags");
        await app.SettleAsync();

        Assert.Equal(["作り物の道具：回数", "作り物の道具：よく合う"], module.Fields.Where(toggle => toggle.Field is null).Select(toggle => toggle.Label));
        Assert.Equal("作り物の道具：回数（3）", module.Fields.Single(toggle => toggle.ExtensionKey == Ext("count")).Display);

        var count = module.Fields.Single(toggle => toggle.ExtensionKey == Ext("count"));
        count.IsOn = true;
        module.Fields.Single(toggle => toggle.Field == EditField.UserTags).IsOn = false;
        await UiThread.Until(() => search.ResultSummary == "3 件", "回数の無い商品に絞る");
        Assert.Equal([Ext("count")], module.Save().Fields);
        Assert.Equal("編集状況：作り物の道具：回数が未入力", module.SummaryText);

        // 最後の1つは外せない
        count.IsOn = false;
        Assert.True(count.IsOn);

        // 値を入れると結果と項目の数から外れる。項目は作り直さない（数が一度消え、フォーカスも外れるため）
        await WriteAsync(app.Services.Store.Extensions, "3000003", """{"polygons": 9000, "count": 1}""");
        await UiThread.Until(() => search.ResultSummary == "2 件", "値を入れた商品が外れる");
        Assert.Same(count, module.Fields.Single(toggle => toggle.ExtensionKey == Ext("count")));
        Assert.Equal("作り物の道具：回数（2）", count.Display);

        module.Selected = module.Options.Single(option => option.Key == EditStatusCondition.FilledKey);
        await UiThread.Until(() => search.ResultSummary == "3 件", "入力済みの商品に絞る");
    });

    [Fact]
    public Task 宣言から消えた欄は_薄くして書き戻し_数えない() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var module = Open(search, "memo", Ext("gone"), Ext("count"));
        await app.SettleAsync();

        var gone = module.Fields.Single(toggle => toggle.ExtensionKey == Ext("gone"));
        Assert.True(gone.IsMissing);
        Assert.True(gone.IsOn);
        Assert.Equal("この欄はありません", gone.MissingText);

        // 保存し直しても消えない（正本は読んだままの名前）
        Assert.Equal(["memo", Ext("gone"), Ext("count")], module.Save().Fields);

        // 宣言から editable を外すと、入れたまま「ありません」になる
        await app.Services.Store.Extensions.ChangeSchemaAsync(Ns, schema => schema! with
        {
            Fields = [.. schema!.Fields.Select(field => field.Key == "count" ? field with { Editable = null } : field)],
        });
        await UiThread.Until(() => module.Fields.Single(toggle => toggle.ExtensionKey == Ext("count")).IsMissing, "回数が無くなる");
        Assert.Equal(["memo", Ext("gone"), Ext("count")], module.Save().Fields);
    });
}

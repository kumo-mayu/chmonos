using System.Text.Json;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Chmonos.Query.Search;

namespace Chmonos.App.Tests;

/// <summary>
/// 条件「ほかのソフトの情報」の group の部品（docs/spec/local-api-extensions-search.md「欄をまとめる（group）」）：
/// メニューの並び・行の選択肢と件数・行どうしの AND・記録のある／無い・無くなった行とまとまり・保存と読み戻し・API の道との指紋
/// </summary>
public class SearchExtensionGroupModuleTests
{
    private const string Ns = "license";

    private static readonly ExtensionField[] Fields =
    [
        new() { Key = "polygons", Label = "ポリゴン数", Type = ExtensionFieldTypes.Number, Search = true },
        new()
        {
            Key = "stream", Label = "配信", Type = ExtensionFieldTypes.Choice, Search = true, Group = "規約",
            Options = [new() { Value = "ok", Label = "可" }, new() { Value = "ng", Label = "不可" }],
        },
        new() { Key = "commercial", Label = "商用", Type = ExtensionFieldTypes.Bool, Search = true, Group = "規約" },
    ];

    /// <summary>作り物の5件：1〜3 は両方の欄・4 は商用だけ・5 は記録の無い商品。</summary>
    private static async Task<SearchViewModel> StartAsync(TestApp app)
    {
        for (var index = 1; index <= 5; index++)
        {
            await app.AddItemAsync(Make.Item($"300000{index}", $"作り物の衣装{index}"));
        }

        var repo = app.Services.Store.Extensions;
        await repo.ChangeSchemaAsync(Ns, _ => new ExtensionSchemaFile { Label = "作り物の規約メモ", Fields = Fields });
        await WriteAsync(repo, "3000001", """{"stream": "ok", "commercial": true}""");
        await WriteAsync(repo, "3000002", """{"stream": "ok", "commercial": false}""");
        await WriteAsync(repo, "3000003", """{"stream": "ng", "commercial": true}""");
        await WriteAsync(repo, "3000004", """{"commercial": false}""");

        var search = (await app.StartAsync()).Search;
        await repo.LoadSearchIndexAsync();
        await UiThread.Until(() => Entries(search).Count > 0, "ほかのソフトの欄がメニューに並ぶ");
        return search;
    }

    private static Task WriteAsync(ExtensionRepository repo, string itemId, string json)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
        return repo.ChangeValuesAsync(Ns, ExtensionTarget.Item(itemId)!, (_, _) => new ExtensionValueFile { Values = values });
    }

    private static List<SearchModuleMenuEntry> Entries(SearchViewModel search)
        => search.ModuleMenu.Where(heading => heading.Title == SearchModuleCatalog.OtherSoftware)
            .SelectMany(heading => heading.Entries).OfType<SearchModuleMenuEntry>().ToList();

    private static async Task<ExtensionGroupModule> AddAsync(TestApp app, SearchViewModel search)
    {
        var before = search.Modules.ToList();
        Entries(search).Single(entry => entry.Label == "作り物の規約メモ：規約").AddCommand.Execute(null);
        await app.SettleAsync();
        return (ExtensionGroupModule)search.Modules.Except(before).Single();
    }

    private static ExtensionGroupRow Row(ExtensionGroupModule module, string key) => module.Rows.Single(row => row.Key == key);

    private static void Select(ExtensionGroupModule module, string key, string value)
    {
        var row = Row(module, key);
        row.Selected = row.Options.Single(option => option.Key == value);
    }

    private static List<string> Displays(ExtensionGroupRow row) => row.Options.Select(option => option.Display).ToList();

    [Fact]
    public Task メニューにはまとまりが1つだけ並び_まとめた欄は単独の欄から外す() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);

        var entries = Entries(search);
        Assert.Equal(["作り物の規約メモ：ポリゴン数", "作り物の規約メモ：規約"], entries.Select(entry => entry.Label));
        Assert.Equal(SearchModuleKind.ExtensionGroup, entries[1].Kind);
        Assert.Equal("このソフトが記録した値をまとめて絞ります。", entries[1].Hint);
    });

    [Fact]
    public Task 行は1欄1行で_選択肢と真偽に件数を出し_行どうしはAND() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        var module = await AddAsync(app, search);

        Assert.Equal("作り物の規約メモ：規約", module.Label);
        Assert.Equal("作り物の規約メモの「規約」", module.Description);
        Assert.Equal(["配信", "商用"], module.Rows.Select(row => row.Label));
        Assert.Equal(["指定なし（4）", "可（2）", "不可（1）"], Displays(Row(module, "stream")));
        Assert.Equal(["指定なし（4）", "はい（2）", "いいえ（2）"], Displays(Row(module, "commercial")));
        Assert.Equal(["記録のある商品のみ（4）", "記録の無い商品のみ（1）", "両方（5）"], module.RecordOptions.Select(option => option.Display));
        Assert.Same(module.RecordOptions[0], module.SelectedRecord);

        // 足しただけでは記録のある商品だけ（単独の欄と同じ既定）
        await UiThread.Until(() => search.ResultSummary == "4 件", "記録のある商品だけ");

        // 行ごとの件数は、同じ部品のほかの行のもとで数える（自分の行は数えない）
        Select(module, "stream", "ok");
        await UiThread.Until(() => search.ResultSummary == "2 件", "配信が可");
        Assert.Equal(["指定なし（4）", "可（2）", "不可（1）"], Displays(Row(module, "stream")));
        Assert.Equal(["指定なし（2）", "はい（1）", "いいえ（1）"], Displays(Row(module, "commercial")));

        Select(module, "commercial", ExtensionCondition.YesKey);
        await UiThread.Until(() => search.ResultSummary == "1 件", "配信が可で商用がはい");
        Assert.Equal(["指定なし（2）", "可（1）", "不可（1）"], Displays(Row(module, "stream")));
        Assert.Equal("記録のある商品のみ（1）", module.RecordOptions[0].Display);
        Assert.Equal("作り物の規約メモ：規約：配信「可」・商用「はい」", module.SummaryText);

        // 記録の無い商品も出す（どの欄にも値の無い商品だけ。商用だけの商品は記録のある側）
        module.SelectedRecord = module.RecordOptions[2];
        await UiThread.Until(() => search.ResultSummary == "2 件", "記録の無い商品も含める");
        Assert.Equal((true, true), (module.ShowMatched, module.ShowUnspecified));
        Assert.Equal("作り物の規約メモ：規約：配信「可」・商用「はい」（記録の無い商品も含める）", module.SummaryText);

        // 指定なしに戻すと、その行は絞らない
        Select(module, "commercial", ExtensionGroupRow.NoneKey);
        Select(module, "stream", ExtensionGroupRow.NoneKey);
        await UiThread.Until(() => search.ResultSummary == "5 件", "どの行も指定なし");
        Assert.False(module.IsActive);
    });

    [Fact]
    public Task 欄が無くなった行は絞らず_この欄はありませんと出し_保存し直しても残す() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        var state = new SearchModuleState
        {
            Kind = nameof(SearchModuleKind.ExtensionGroup),
            Choice = $"{Ns}/規約",
            Fields = [$"{Ns}/gone", $"{Ns}/stream"],
            Items = ["x", "ok"],
        };
        search.ApplySaved(new SearchHistoryEntry { Modules = [state] });
        await UiThread.Until(() => search.ResultSummary == "2 件", "無くなった行は絞らない");

        var module = search.Modules.OfType<ExtensionGroupModule>().Single();
        var gone = Row(module, "gone");
        Assert.True(gone.IsMissing);
        Assert.Equal("この欄はありません", gone.MissingText);
        Assert.Equal("ok", Row(module, "stream").Selected.Key);

        var saved = module.Save();
        Assert.Equal([$"{Ns}/gone", $"{Ns}/stream"], saved.Fields);
        Assert.Equal(["x", "ok"], saved.Items);
        Assert.Equal(state.Fingerprint, saved.Fingerprint);
    });

    [Fact]
    public Task まとまりごと無い条件は何も当てず_理由を出す() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.ApplySaved(new SearchHistoryEntry
        {
            Modules = [new SearchModuleState { Kind = nameof(SearchModuleKind.ExtensionGroup), Choice = $"{Ns}/無いまとまり", Fields = [$"{Ns}/stream"], Items = ["ok"] }],
        });
        await UiThread.Until(() => search.ResultSummary == "0 件", "まとまりが無い");

        var module = search.Modules.OfType<ExtensionGroupModule>().Single();
        Assert.Equal("この条件の欄はありません", module.ProblemText);
        Assert.Empty(module.Rows);
        Assert.False(module.ShowsRecordToggles);
        Assert.Equal([$"{Ns}/stream"], module.Save().Fields);
    });

    [Fact]
    public Task 保存した検索に入れて読み戻すと_同じ行と値の条件になる() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        var module = await AddAsync(app, search);
        Select(module, "stream", "ok");
        Select(module, "commercial", ExtensionCondition.NoKey);
        await UiThread.Until(() => search.ResultSummary == "1 件", "配信が可で商用がいいえ");
        await search.SaveCurrentSearchAsync("作り物の保存");

        search.ClearFiltersCommand.Execute(null);
        await app.SettleAsync();
        search.ApplySaved(app.Services.Store.SavedSearches.Load().Entries.Single(entry => entry.Name == "作り物の保存"));
        await UiThread.Until(() => search.ResultSummary == "1 件", "保存した検索を開く");

        var restored = search.Modules.OfType<ExtensionGroupModule>().Single();
        Assert.Equal($"{Ns}/規約", restored.Reference);
        Assert.Equal("ok", Row(restored, "stream").Selected.Key);
        Assert.Equal(ExtensionCondition.NoKey, Row(restored, "commercial").Selected.Key);
    });

    /// <summary>
    /// 画面は行を宣言の順に書き、API は rows に書いた順で書く。行を「欄=値」の対で並べ替えて比べるので同じ指紋になり、
    /// 値を入れ替えた条件は別の指紋になる（欄と値を別々に並べ替えると、入れ替えた条件が同じ指紋になる）
    /// </summary>
    [Fact]
    public Task 画面で作った条件と_APIの道で作った同じ意味の条件は_指紋が同じ() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        var module = await AddAsync(app, search);
        Select(module, "stream", "ok");
        Select(module, "commercial", ExtensionCondition.NoKey);
        await app.SettleAsync();

        var screen = module.Save();
        var api = ConditionKinds.ToState(new ConditionRequest
        {
            Kind = "extensionGroup",
            Namespace = Ns,
            Group = "規約",
            Rows = [new("commercial", "no"), new("stream", "ok")],
        });
        Assert.Equal(api.Fingerprint, screen.Fingerprint);

        var swapped = api with { Fields = [$"{Ns}/stream", $"{Ns}/commercial"], Items = ["no", "ok"] };
        Assert.NotEqual(api.Fingerprint, swapped.Fingerprint);
    });
}

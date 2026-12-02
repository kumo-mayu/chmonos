using System.Globalization;
using System.Text.Json;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>
/// 条件「ほかのソフトの情報」の数の節の目盛り（docs/spec/local-api-extensions-search.md「検索の条件」の目盛りの表）：
/// 宣言の scale・foldBelow・ignoreOutliers・step で、つまみと分布の帯を今の検索のスライダと同じ配り方にする
/// </summary>
public class SearchExtensionScaleTests
{
    private const string Ns = "measure";

    /// <summary>作り物の商品に数を1つずつ書き、検索の画面を開いて欄を足す。</summary>
    private static async Task<(SearchViewModel Search, ExtensionModule Module)> StartAsync(TestApp app, ExtensionField field, IReadOnlyList<double> values)
    {
        for (var index = 0; index < values.Count; index++)
        {
            await app.AddItemAsync(Make.Item($"31{index:00000}", $"作り物の小物{index}"));
        }

        var repo = app.Services.Store.Extensions;
        await repo.ChangeSchemaAsync(Ns, _ => new ExtensionSchemaFile { Label = "作り物の計り", Software = "作り物のソフト", Fields = [field] });
        for (var index = 0; index < values.Count; index++)
        {
            var json = $$"""{"{{field.Key}}": {{values[index].ToString("R", CultureInfo.InvariantCulture)}}}""";
            var parsed = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
            await repo.ChangeValuesAsync(Ns, ExtensionTarget.Item($"31{index:00000}")!, (_, _) => new ExtensionValueFile { Values = parsed });
        }

        var search = (await app.StartAsync()).Search;
        await repo.LoadSearchIndexAsync();
        var label = $"作り物の計り：{field.Label}";
        await UiThread.Until(
            () => search.ModuleMenu.SelectMany(heading => heading.Entries).OfType<SearchModuleMenuEntry>().Any(entry => entry.Label == label),
            "欄がメニューに並ぶ");
        var before = search.Modules.ToList();
        search.ModuleMenu.SelectMany(heading => heading.Entries).OfType<SearchModuleMenuEntry>().Single(entry => entry.Label == label).AddCommand.Execute(null);
        var module = (ExtensionModule)search.Modules.Except(before).Single();
        await app.SettleAsync();
        Assert.True(module.IsNumber);
        return (search, module);
    }

    private static List<int> FilledBars(ExtensionModule module)
        => module.Histogram.Select((bar, index) => (bar, index)).Where(pair => pair.bar.Height > 0).Select(pair => pair.index).ToList();

    [Fact]
    public Task 対数の目盛りは_左端を0にして端からの差に1を足した対数で配り_帯も同じ配り方で数える() => TestApp.Run(async app =>
    {
        var field = new ExtensionField { Key = "polygons", Label = "ポリゴン数", Type = ExtensionFieldTypes.Number, Search = true, Scale = "log" };
        var (_, module) = await StartAsync(app, field, [1000, 2500.5, 9000]);

        Assert.Equal("0", module.MinimumLabel);
        Assert.Equal("9000", module.MaximumLabel);

        // 100·ln(1+v)/ln(1+9000)：1000 → 75.9（帯の30本目）・2500.5 → 85.9（34本目）・9000 → 100（最後）
        Assert.Equal([30, 34, 39], FilledBars(module));
        module.MinText = "1000";
        Assert.Equal(75.88, module.LowPosition, 2);

        // 真ん中は e^(ln 9001 / 2) − 1 ＝ 93.87…。整数でない値を持つ欄なので、有効数字3桁に丸める
        module.LowPosition = 50;
        Assert.Equal("93.9", module.MinText);
        Assert.Contains("目盛は対数です。", module.MinHint);
    });

    [Fact]
    public Task 刻みを宣言した欄は_つまみから入れた数を刻みに合わせる() => TestApp.Run(async app =>
    {
        var field = new ExtensionField { Key = "rate", Label = "評価", Type = ExtensionFieldTypes.Number, Search = true, Min = 0, Max = 5, Step = 0.5 };
        var (_, module) = await StartAsync(app, field, [1, 3.5, 5]);

        // 直線（既定）：37% は 1.85 → 刻み 0.5 で 2
        module.LowPosition = 37;
        Assert.Equal("2", module.MinText);
        Assert.Equal("この数以上の商品を表示します。", module.MinHint);
        Assert.False(module.SupportsOutliers);
    });

    [Fact]
    public Task 畳みと外れ値は価格と同じ配り方で_外れ値は目盛と帯だけから外し_絞り込みは変えない() => TestApp.Run(async app =>
    {
        var field = new ExtensionField
        {
            Key = "weight", Label = "重さ", Type = ExtensionFieldTypes.Number, Search = true, Unit = "g",
            Scale = "log", FoldBelow = 50, IgnoreOutliers = true,
        };

        // 10〜200 の20件と、桁違いの 100000 が1件。95%の位置は 200 で、その5倍の 1000 以上が外れ値
        var (search, module) = await StartAsync(app, field, [.. Enumerable.Range(1, 20).Select(index => index * 10.0), 100000]);

        Assert.True(module.SupportsOutliers);
        Assert.True(module.OutliersApply);
        Assert.True(module.IgnoreOutliers);
        Assert.Equal("外れ値（1000g以上）を無視", module.OutlierLabel);
        Assert.Equal("200", module.MaximumLabel);
        Assert.Contains("左の1目盛が 0〜50g、その先は対数です。", module.MinHint);
        Assert.Equal("21 件", search.ResultSummary);

        // 左の1目盛（10%）が 0〜50 の直線、その先が 50〜200 の対数。値が全部整数の欄なので、つまみの数も整数
        module.LowPosition = 10;
        Assert.Equal("50", module.MinText);
        module.LowPosition = 5;
        Assert.Equal("25", module.MinText);
        module.MinText = "100";
        Assert.Equal(10 + (Math.Log(2) / Math.Log(4) * 90), module.LowPosition, 6);

        // 外れ値を戻すと右端が 100000 まで伸びる。照らすのは下限・上限の字だけなので、件数は変わらない
        module.MinText = null;
        await UiThread.Until(() => search.ResultSummary == "21 件", "下限を消す");
        module.IgnoreOutliers = false;
        Assert.Equal("100000", module.MaximumLabel);
        await app.SettleAsync();
        Assert.Equal("21 件", search.ResultSummary);

        // 保存の形に残り、クリアで既定（入）に戻る
        Assert.False(module.Save().IgnoreOutliers);
        module.Clear();
        Assert.True(module.IgnoreOutliers);
        Assert.Equal("200", module.MaximumLabel);
    });

    [Fact]
    public Task 宣言にmaxがある欄は_外れ値が端を動かさないので押せない() => TestApp.Run(async app =>
    {
        var field = new ExtensionField
        {
            Key = "size", Label = "大きさ", Type = ExtensionFieldTypes.Number, Search = true, Max = 500, IgnoreOutliers = true,
        };
        var (_, module) = await StartAsync(app, field, [.. Enumerable.Range(1, 20).Select(index => index * 10.0), 100000]);

        Assert.True(module.SupportsOutliers);
        Assert.False(module.OutliersApply);
        Assert.Equal("500", module.MaximumLabel);
        Assert.Equal("外れ値を無視", module.OutlierLabel);
    });
}

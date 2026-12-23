using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// 統計の棒の区切り：支出の推移は自動・月・四半期・年、価格帯は標準・500円・1,000円から選ぶ。
/// 選んだ物は開き直した画面にも引き継ぐ（アプリを閉じるまで）。
/// </summary>
public sealed class StatsBarUnitTests
{
    private static readonly DateOnly Today = new(2026, 11, 19);

    private static ItemRecord Item(string id, int price, DateOnly at) => new()
    {
        Id = id,
        Booth = new BoothBlock { Name = "item " + id, FetchedAt = DateTimeOffset.Now },
        Local = new LocalBlock
        {
            LocalFiles = [new LocalFileRecord { Hash = "h" + id, Paths = [@"C:\none\" + id + ".zip"], SizeBytes = 1 }],
            Purchases = [new Purchase { VariationId = 1, Price = price, PurchasedAt = at }],
        },
    };

    [Fact]
    public void 期間の候補の読み上げの名前は_表示の字と同じ()
        => Assert.All(StatsViewModel.Ranges, option => Assert.Equal(option.Label, option.ToString()));

    [Fact]
    public Task 区切りを選ぶと棒が並び直り_開き直しても続く() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Item("1", 700, new DateOnly(2026, 11, 5)));
        await app.AddItemAsync(Item("2", 1200, new DateOnly(2026, 10, 1)));
        await app.AddItemAsync(Item("3", 300, new DateOnly(2024, 1, 10)));
        var main = await app.StartAsync();

        var stats = new StatsViewModel(app.Services, main, Today);
        await UiThread.Until(() => !stats.IsLoading && stats.Chart.Count > 0, "統計の集計");

        // 既定は今までどおり：直近12ヶ月は月で12本、断りは無い
        Assert.True(stats.ChartUnitAuto);
        Assert.True(stats.PriceStepStandard);
        Assert.Equal(12, stats.Chart.Count);
        Assert.Equal(7, stats.PriceBuckets.Count);
        Assert.False(stats.HasChartNote);

        // 2025年12月〜2026年11月は、四半期だと両端の棒が欠ける
        stats.ChartUnitQuarter = true;
        Assert.Equal(["10-12", "1-3", "4-6", "7-9", "10-12"], stats.Chart.Select(bar => bar.Label));
        Assert.Equal(["2025", "2026", "", "", ""], stats.Chart.Select(bar => bar.YearLabel));
        Assert.Equal("2026年10〜12月：¥1,900／2 件", stats.Chart[^1].Tooltip);
        Assert.Contains("端の棒", stats.ChartNote);

        stats.ChartUnitYear = true;
        Assert.False(stats.ChartUnitQuarter);
        Assert.Equal(["2025", "2026"], stats.Chart.Select(bar => bar.Label));

        // 全期間は35ヶ月。自動なら年だが、月を選べば月で並ぶ。端の断りは要らない
        stats.Range = StatsViewModel.Ranges.First(option => option.Kind == StatsRangeKind.All);
        await UiThread.Until(() => stats.Chart.Count == 3, "全期間の集計");
        Assert.False(stats.HasChartNote);
        stats.ChartUnitMonth = true;
        Assert.Equal(35, stats.Chart.Count);
        Assert.True(stats.ChartMinWidth > 0);

        stats.PriceStep500 = true;
        Assert.Equal(["1 件", "1 件", "1 件"], stats.PriceBuckets.Select(row => row.ValueText));

        var reopened = new StatsViewModel(app.Services, main, Today);
        await UiThread.Until(() => !reopened.IsLoading && reopened.Chart.Count > 0, "統計の集計");
        Assert.True(reopened.ChartUnitMonth);
        Assert.True(reopened.PriceStep500);
        stats.OnLeaving();
        reopened.OnLeaving();
        await app.SettleAsync();
    });
}

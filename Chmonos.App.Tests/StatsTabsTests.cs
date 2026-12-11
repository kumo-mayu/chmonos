using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// 統計の3つのタブ（2026-12-11・UI/UX 改善 §6）：出し分け・期間の欄を出すタブと出さないタブ・選んだタブをアプリを閉じるまで覚えること・
/// 削った「買った時からの価格の動き」「軸どうしの関係」が画面の側に残っていないこと。
/// </summary>
public sealed class StatsTabsTests
{
    private static readonly DateOnly Today = new(2026, 11, 19);

    private static ItemRecord Item(string id, string shop, int price, DateOnly at) => new()
    {
        Id = id,
        Booth = new BoothBlock
        {
            Name = "item " + id,
            FetchedAt = DateTimeOffset.Now,
            Shop = new BoothShop { Subdomain = shop, Name = shop, Url = $"https://{shop}.booth.pm/" },
        },
        Local = new LocalBlock
        {
            LocalFiles = [new LocalFileRecord { Hash = "h" + id, Paths = [@"C:\none\" + id + ".zip"], SizeBytes = 1 }],
            Purchases = [new Purchase { VariationId = 1, Price = price, PurchasedAt = at }],
        },
    };

    [Fact]
    public Task タブで中身と期間の欄を出し分け_選んだタブを開き直しても覚えている() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Item("1", "now", 100, new DateOnly(2026, 11, 5)));
        var main = await app.StartAsync();

        var stats = new StatsViewModel(app.Services, main, Today);
        Assert.Equal(["支出・所持", "容量・整理", "タグ・属性"], stats.Tabs.Select(tab => tab.Label));
        Assert.Equal(["StatsTab.spending", "StatsTab.storage", "StatsTab.tags"], stats.Tabs.Select(tab => tab.AutomationId));

        // 初めは「支出・所持」。期間の欄を出す
        Assert.Equal("spending", stats.SelectedTab);
        Assert.True(stats.ShowsSpending);
        Assert.False(stats.ShowsStorage);
        Assert.False(stats.ShowsTags);
        Assert.True(stats.ShowsPeriodControls);

        // 「容量・整理」は全部を数える欄だけなので、期間の欄を出さない
        stats.SelectedTab = "storage";
        Assert.True(stats.ShowsStorage);
        Assert.False(stats.ShowsSpending);
        Assert.False(stats.ShowsPeriodControls);

        // 「タグ・属性」はユーザータグが期間で変わるので出す
        stats.SelectedTab = "tags";
        Assert.True(stats.ShowsTags);
        Assert.True(stats.ShowsPeriodControls);

        // 知らない鍵は無視する
        stats.SelectedTab = "nothing";
        Assert.Equal("tags", stats.SelectedTab);

        // 画面は開くたびに作り直す。作り直しても選んだタブのまま
        stats.SelectedTab = "storage";
        stats.OnLeaving();
        var reopened = new StatsViewModel(app.Services, main, Today);
        Assert.Equal("storage", reopened.SelectedTab);
        Assert.False(reopened.ShowsPeriodControls);
        await UiThread.Until(() => !reopened.IsLoading, "統計の集計");
        reopened.OnLeaving();
        await app.SettleAsync();
    });

    [Fact]
    public Task 期間を替えても容量と整理の欄は全部を数えたまま() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Item("1", "now", 100, new DateOnly(2026, 11, 5)));
        await app.AddItemAsync(Item("2", "old", 0, new DateOnly(2020, 3, 1)));
        var main = await app.StartAsync();

        var stats = new StatsViewModel(app.Services, main, Today);
        await UiThread.Until(() => !stats.IsLoading && stats.Shops.Count > 0, "統計の集計");

        // 既定の直近12ヶ月：支出・所持の欄は期間の分だけ
        Assert.Equal(["now"], stats.Shops.Select(row => row.Label));
        // 容量・整理の欄は全部（未処理の金額が未設定は、期間の外の商品も数える）
        Assert.Equal(1, stats.Backlog.Single(row => row.Label == "金額が未設定").Count);

        stats.Range = StatsViewModel.Ranges.First(option => option.Kind == StatsRangeKind.LastYear);
        await UiThread.Until(() => stats.Shops.Count == 0, "去年の集計");
        Assert.Equal(1, stats.Backlog.Single(row => row.Label == "金額が未設定").Count);
        stats.OnLeaving();
        await app.SettleAsync();
    });

    [Fact]
    public void 削った欄の値を画面の側に持たない()
    {
        var names = typeof(StatsViewModel).GetProperties().Select(property => property.Name).ToHashSet();
        Assert.DoesNotContain("PriceChanges", names);
        Assert.DoesNotContain("HasPriceChanges", names);
        Assert.DoesNotContain("AttributeCorrelations", names);
        Assert.DoesNotContain("HasCorrelations", names);
        Assert.DoesNotContain("CorrelationNote", names);
        Assert.Null(typeof(StatsViewModel).Assembly.GetType("Chmonos.App.ViewModels.PriceChangeRowViewModel"));
    }
}

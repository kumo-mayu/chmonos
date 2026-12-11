using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// 統計の「金額の記録が無い商品」：支出の上の帯は期間の数の文だけ。編集の口は「容量・整理」の「未処理」の「金額が未設定」で、
/// 期間に関係なく全部の商品を編集の画面へ積んで開く（2026-12-11 の3タブ化で帯のボタンから移した）。
/// </summary>
public sealed class StatsUnpricedEditTests
{
    private static ItemRecord Item(string id, params Purchase[] purchases) => new()
    {
        Id = id,
        Booth = new BoothBlock
        {
            Name = "item " + id,
            FetchedAt = DateTimeOffset.Now,
            Shop = new BoothShop { Subdomain = "s", Name = "s", Url = "https://s.booth.pm/" },
        },
        Local = new LocalBlock
        {
            LocalFiles = [new LocalFileRecord { Hash = "h" + id, Paths = [@"C:\none\" + id + ".zip"], SizeBytes = 1 }],
            Purchases = [.. purchases],
        },
    };

    [Fact]
    public Task 未処理の金額が未設定は全期間の商品を編集の画面へ積んで開く() => TestApp.Run(async app =>
    {
        var date = new DateOnly(2026, 11, 5);
        await app.AddItemAsync(Item("1000001", new Purchase { VariationId = 1, Price = 500, PurchasedAt = date }));
        await app.AddItemAsync(Item("1000002", new Purchase { VariationId = 1, Price = 0, PurchasedAt = date }));
        await app.AddItemAsync(Item("1000003", new Purchase { VariationId = 1, Price = 800, Kind = PurchaseKind.Received, PurchasedAt = date }));
        // 期間（既定の直近12ヶ月）の外。帯の数には入らず、未処理の行には入る
        await app.AddItemAsync(Item("1000004", new Purchase { VariationId = 1, Price = 0, PurchasedAt = new DateOnly(2020, 1, 1) }));
        var main = await app.StartAsync();
        var stats = new StatsViewModel(app.Services, main, new DateOnly(2026, 11, 19));
        await UiThread.Until(() => !stats.IsLoading && stats.HasUnpricedNote, "統計の集計");
        Assert.StartsWith("この期間に、金額の記録が無い商品が 2 件", stats.UnpricedNote);

        var row = stats.Backlog.Single(r => r.Label == "金額が未設定");
        Assert.Equal(3, row.Count);
        row.OpenCommand.Execute(null);
        await app.SettleAsync();

        var edit = Assert.IsType<EditViewModel>(main.CurrentViewModel);
        Assert.Equal(["1000002", "1000003", "1000004"], edit.QueueTiles.Select(tile => tile.ItemId).Order());
        stats.OnLeaving();
        await app.SettleAsync();
    });
}

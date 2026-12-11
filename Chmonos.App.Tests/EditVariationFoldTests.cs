using Chmonos.App.ViewModels;

namespace Chmonos.App.Tests;

/// <summary>
/// 編集画面のバリエーション：買っていない行はチェック・名前・今の価格の1行に畳み、チェックした行だけ金額などを出す（ユーザ判断 2026-12-11・E1）。
/// 出し分けは XAML が IsPurchased と ShowsFoldedPrice を見る
/// </summary>
public class EditVariationFoldTests
{
    private static OrderedVariationInput Row(int? listPrice) => new()
    {
        Name = "ミナト用", ListPriceText = listPrice is { } p ? $"¥{p}" : "-", ListPrice = listPrice, IsInitialized = true,
    };

    [Fact]
    public void 買っていない行だけ_名前の右に今の価格を出す()
    {
        var row = Row(500);
        Assert.False(row.IsPurchased);
        Assert.True(row.ShowsFoldedPrice);

        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        row.IsPurchased = true;
        Assert.False(row.ShowsFoldedPrice);
        Assert.Contains(nameof(OrderedVariationInput.ShowsFoldedPrice), changed);
    }

    [Fact]
    public void 今の価格が無い行は_畳んでも価格を出さない()
        => Assert.False(Row(null).ShowsFoldedPrice);

    [Fact]
    public void チェックを外して畳んでも_入れた金額と日付は消さない()
    {
        var row = Row(500);
        row.IsPurchased = true;
        row.Price = "450";
        row.PurchasedAt = "2026-12-01";

        row.IsPurchased = false;

        Assert.Equal("450", row.Price);
        Assert.Equal("2026-12-01", row.PurchasedAt);
    }
}

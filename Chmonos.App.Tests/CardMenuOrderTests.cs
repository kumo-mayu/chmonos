using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;

namespace Chmonos.App.Tests;

/// <summary>
/// 商品のカード・行の右クリック（<c>CardMenu</c>）の並びと出し分け（ユーザ判断 2026-12-11・ui-ux-improvements §2 の 7）：
/// （選んでいる最中だけ）商品ページ / 開く・Unity・編集 / BOOTH・ショップ・コピー・商品ページ / お気に入り・改変・選ぶ / 更新通知 / 隠す。
/// 画面の作りで有り得ない項目（選ぶ帯の無い画面の「選ぶ」・通知の無い商品の更新通知）は出さず、空になった群の区切りも出さない。
/// メニューは1つを検索・ショップ・フォルダ・アバター・改変・編集画面の続く商品で使い回すので、ここで見れば全部の画面で同じになる。
/// </summary>
public class CardMenuOrderTests
{
    private const string Separator = "|";

    private sealed class Row(ItemCardViewModel? card) : IHasItemCard
    {
        public ItemCardViewModel? Card { get; } = card;
    }

    /// <summary>宛先と画面で出し分けた後に見えている項目の並び（区切りは「|」）。</summary>
    private static List<string> Shown(object? target, bool hostCanSelect)
    {
        var menu = (ContextMenu)new ItemCardResources()["CardMenu"];
        ItemCardResources.ApplyCardMenuVisibility(menu, target, hostCanSelect);
        return menu.Items.OfType<Control>()
            .Where(item => item.Visibility == Visibility.Visible)
            .Select(item => item is System.Windows.Controls.Separator ? Separator : AutomationProperties.GetAutomationId(item))
            .ToList();
    }

    private static readonly string[] Common =
    [
        "CardMenu.OpenParent", "CardMenu.UnityParent", "CardMenu.Edit",
        Separator,
        "CardMenu.OpenBooth", "CardMenu.OpenShop", "CardMenu.CopyParent",
    ];

    [Fact]
    public Task 選ぶ帯のある画面のカードは_6つの群のうち更新通知の無い5つを並べる() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("1000001", "作り物の衣装A"));
        var card = (await app.StartAsync()).Search.ListItems.Single();

        Assert.Equal(
            [.. Common, "CardMenu.OpenItem", Separator, "CardMenu.Favorite", "CardMenu.AddToModification", "CardMenu.Select", Separator, "CardMenu.Hide"],
            Shown(card, hostCanSelect: true));
    });

    [Fact]
    public Task 選んでいる最中は_商品ページを開くが一番上の群へ移る() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("1000001", "作り物の衣装A"));
        var card = (await app.StartAsync()).Search.ListItems.Single();
        card.IsSelectionMode = true;

        Assert.Equal(
            ["CardMenu.OpenItemTop", Separator, .. Common, Separator, "CardMenu.Favorite", "CardMenu.AddToModification", "CardMenu.Select", Separator, "CardMenu.Hide"],
            Shown(card, hostCanSelect: true));
    });

    [Fact]
    public Task 未読の更新がある商品だけ_更新通知の群を出す() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("1000001", "作り物の衣装A"));
        var card = (await app.StartAsync()).Search.ListItems.Single();
        card.ShowUpdateCommand = new RelayCommand(() => { });
        card.MarkUpdateReadCommand = new RelayCommand(() => { });
        card.HasUpdate = true;

        Assert.Equal(
            [.. Common, "CardMenu.OpenItem", Separator, "CardMenu.Favorite", "CardMenu.AddToModification", "CardMenu.Select", Separator,
                "CardMenu.ShowUpdate", "CardMenu.MarkUpdateRead", Separator, "CardMenu.Hide"],
            Shown(card, hostCanSelect: true));
    });

    [Fact]
    public Task 選ぶ帯の無い画面と行の一覧では_選ぶを出さない() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("1000001", "作り物の衣装A"));
        var card = (await app.StartAsync()).Search.ListItems.Single();
        string[] expected = [.. Common, "CardMenu.OpenItem", Separator, "CardMenu.Favorite", "CardMenu.AddToModification", Separator, "CardMenu.Hide"];

        Assert.Equal(expected, Shown(card, hostCanSelect: false));
        Assert.Equal(expected, Shown(new Row(card), hostCanSelect: true));
        // 商品が手元に無い行も並びは同じ（押せないのは商品の状態なので、隠さずに薄くする。CardMenuStateTests）
        Assert.Equal(expected, Shown(new Row(null), hostCanSelect: false));
    });

    [Fact]
    public Task どの出し分けでも_区切りは頭と末尾に来ず_2本続かない() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("1000001", "作り物の衣装A"));
        var card = (await app.StartAsync()).Search.ListItems.Single();
        object?[] targets = [card, new Row(card), new Row(null), null];

        foreach (var target in targets)
        {
            foreach (var selecting in new[] { false, true })
            {
                card.IsSelectionMode = selecting;
                foreach (var canSelect in new[] { false, true })
                {
                    var keys = Shown(target, canSelect);
                    Assert.NotEqual(Separator, keys[0]);
                    Assert.NotEqual(Separator, keys[^1]);
                    Assert.DoesNotContain(Enumerable.Range(1, keys.Count - 1), index => keys[index] == Separator && keys[index - 1] == Separator);
                }
            }
        }
    });
}

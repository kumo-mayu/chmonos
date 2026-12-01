using System.Windows.Controls;
using Chmonos.App.Controls;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// 札の右クリック「このまとまりをすべて選択」（ユーザ判断 2026-12-01）。
/// Ctrl+クリックと同じ足し引き：ほかの選択は外さず、全部選ばれているときは同じ項目が「選択を解除」になり、そのまとまりだけを外す。
/// </summary>
public class SearchDividerSelectGroupTests
{
    private static async Task<SearchViewModel> ShopsAsync(TestApp app)
    {
        // 作り物の店A（2件）・作り物の店B（1件）。ショップ順の札が2枚
        await app.AddItemAsync(Make.Item("1000001", "作り物の商品1", shop: "作り物の店A"));
        await app.AddItemAsync(Make.Item("1000002", "作り物の商品2", shop: "作り物の店B"));
        await app.AddItemAsync(Make.Item("1000003", "作り物の商品3", shop: "作り物の店A"));
        var search = (await app.StartAsync()).Search;
        search.SortField = search.SortFields.First(field => field.Kind == SortKind.Shop);
        return search;
    }

    private static string[] Selected(SearchViewModel search)
        => [.. search.DisplayItems.OfType<ItemCardViewModel>().Where(card => card.IsSelected).Select(card => card.Item.Id).Order()];

    [Fact]
    public Task まとまりの商品だけを今の選択に足し_全部選ばれていれば同じ項目でそのまとまりだけ外す() => TestApp.Run(async app =>
    {
        var search = await ShopsAsync(app);
        var a = search.ShownDividers.Single(divider => divider.Label == "作り物の店A");
        var b = search.ShownDividers.Single(divider => divider.Label == "作り物の店B");

        Assert.Equal(2, search.CardsOfDivider(a).Count);

        // 別のまとまりの1件を選んだ状態から足す（外さない）
        search.CardsOfDivider(b)[0].IsSelected = true;
        a.SelectGroup!();
        Assert.Equal(["1000001", "1000002", "1000003"], Selected(search));
        Assert.True(a.IsGroupAllSelected!());

        // 一部だけ選ばれているときは足す
        search.ClearSelection();
        search.CardsOfDivider(a)[0].IsSelected = true;
        Assert.False(a.IsGroupAllSelected!());
        a.SelectGroup!();
        Assert.Equal(2, Selected(search).Length);

        // 全部選ばれているときは、そのまとまりだけ外す
        search.CardsOfDivider(b)[0].IsSelected = true;
        a.SelectGroup!();
        Assert.Equal(["1000002"], Selected(search));
        Assert.Equal(1, search.SelectedCount);
    });

    [Fact]
    public Task メニューの項目は_全部選ばれているときだけ言い方が替わる() => TestApp.Run(async app =>
    {
        var search = await ShopsAsync(app);
        var a = search.ShownDividers.Single(divider => divider.Label == "作り物の店A");

        var menu = SortDividerBorder.BuildMenu(a)!;
        var items = menu.Items.OfType<MenuItem>().Select(item => (string)item.Header).ToList();
        Assert.Equal(["ショップを開く", "BOOTHで開く", SortDividerBorder.SelectGroupHeader, "まとまりごとに区切りを表示"], items);

        var select = menu.Items.OfType<MenuItem>().Single(item => (string)item.Header == SortDividerBorder.SelectGroupHeader);
        select.Command!.Execute(null);
        Assert.True(a.IsGroupAllSelected!());
        menu.RaiseEvent(new System.Windows.RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.Equal(SortDividerBorder.DeselectGroupHeader, (string)select.Header);

        select.Command!.Execute(null);
        menu.RaiseEvent(new System.Windows.RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.Equal(SortDividerBorder.SelectGroupHeader, (string)select.Header);
    });
}

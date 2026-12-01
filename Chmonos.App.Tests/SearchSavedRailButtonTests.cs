using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;

namespace Chmonos.App.Tests;

/// <summary>
/// 絞り込み欄を畳んでいる間の「保存した検索」のボタン（ユーザ判断 2026-12-01・U2）。
/// 畳んだ帯のボタンは畳んでいる間だけ見え、押すと欄の中のボタンと同じ一覧（同じポップアップ）をその帯のボタンの右に開く。
/// 欄を開いている間は帯のボタンは出ず、一覧は今までどおり欄の中の行の下に開く
/// </summary>
public class SearchSavedRailButtonTests
{
    private static async Task<(SearchView View, HwndSource Source)> ShowAsync(TestApp app, SearchViewModel search)
    {
        var view = new SearchView { DataContext = search, Width = 1280, Height = 800 };
        var source = new HwndSource(new HwndSourceParameters("SearchSavedRailButtonTests")
        {
            WindowStyle = 0,
            ParentWindow = new IntPtr(-3),
            Width = 1,
            Height = 1,
        })
        {
            RootVisual = new Canvas { Children = { view } },
        };
        view.UpdateLayout();
        await app.SettleAsync();
        return (view, source);
    }

    [Fact]
    public Task 帯のボタンは畳んでいる間だけ出て_押すと同じ一覧を帯のボタンの右に開く() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("1000001", "作り物の商品1"));
        var search = (await app.StartAsync()).Search;
        var (view, source) = await ShowAsync(app, search);
        using var _ = source;
        var rail = (Button)view.FindName("SavedRailButton");
        var inside = (ToggleButton)view.FindName("SavedSearchesButton");
        var popup = (Popup)view.FindName("SavedSearchPopup");

        // 開いている間：帯のボタンは出ず、一覧は欄の中の行の下
        Assert.False(search.IsFilterPanelCollapsed);
        Assert.False(rail.IsVisible);
        Assert.True(inside.IsVisible);
        Assert.Same(view.FindName("SavedAnchorRow"), popup.PlacementTarget);
        Assert.Equal(PlacementMode.Bottom, popup.Placement);

        // 畳んだ間：欄の中のボタンは出ず、帯のボタンが出る
        search.ToggleFilterPanelCommand.Execute(null);
        view.UpdateLayout();
        await app.SettleAsync();
        Assert.True(rail.IsVisible);
        Assert.False(inside.IsVisible);
        Assert.Same(rail, popup.PlacementTarget);
        Assert.Equal(PlacementMode.Right, popup.Placement);
        Assert.Equal("保存した検索", AutomationProperties.GetName(rail));

        // 押すと同じ一覧（同じポップアップ）が開く
        rail.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.True(popup.IsOpen);
        Assert.True(inside.IsChecked);
        popup.IsOpen = false;

        // 開き直すと欄の中のボタンの行の下に戻る
        search.ToggleFilterPanelCommand.Execute(null);
        view.UpdateLayout();
        await app.SettleAsync();
        Assert.False(rail.IsVisible);
        Assert.Same(view.FindName("SavedAnchorRow"), popup.PlacementTarget);
    });

    [Fact]
    public Task 帯のボタンの点は_欄の中のボタンと同じ値で出る() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("1000001", "作り物の商品1"));
        var search = (await app.StartAsync()).Search;
        var (view, source) = await ShowAsync(app, search);
        using var _ = source;
        search.ToggleFilterPanelCommand.Execute(null);
        view.UpdateLayout();
        var rail = (Button)view.FindName("SavedRailButton");

        Assert.False(search.ShowsCurrentSaved);

        search.QueryText = "作り物";
        await search.SaveCurrentSearchAsync("夏の衣装");
        await app.SettleAsync();
        Assert.True(search.ShowsCurrentSaved);
        Assert.Equal("夏の衣装", AutomationProperties.GetHelpText(rail));
    });
}

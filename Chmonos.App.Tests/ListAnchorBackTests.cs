using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// 戻る・進むで来た通知・タグの管理・属性の管理の一覧を、離れたときの位置へ戻す（U4・ユーザ判断 2026-12-01）。
/// 履歴が位置を控えて新しい画面に預けることと、View 側の当て方（読み込みの続きで当て直す・人が触ったらやめる・隠した一覧でも読む）を見る。
/// </summary>
public class ListAnchorBackTests
{
    private static readonly ListAnchor Remembered = new("item:sub:作り物の甲/小の一/1000001", -12);

    [Fact]
    public Task タグの管理は_商品ページから戻ると離れたときの位置を預かる() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("1000001", "作り物の衣装"));
        await app.Store.UserTags.SaveAsync(new UserTagMaster { Tops = [new UserTagTop { Name = "作り物の甲", Subs = [new UserTagSub { Name = "小の一" }] }] });
        var main = await app.StartAsync();
        main.ShowTagManageCommand.Execute(null);
        var tags = Assert.IsType<TagManageViewModel>(main.CurrentViewModel);
        Assert.Null(tags.ListPosition.Pending); // ナビから開いたら先頭から
        tags.ListPosition.Reader = () => Remembered;

        main.ShowItem((await app.Store.Items.LoadAsync("1000001"))!);
        main.GoBack();

        var back = Assert.IsType<TagManageViewModel>(main.CurrentViewModel);
        Assert.NotSame(tags, back);
        Assert.Equal(Remembered, back.ListPosition.Pending);
        await app.SettleAsync();
    });

    [Fact]
    public Task 属性の管理は_商品ページから戻ると離れたときの位置を預かる() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("1000001", "作り物の衣装"));
        var main = await app.StartAsync();
        main.ShowAttributeManageCommand.Execute(null);
        var attributes = Assert.IsType<AttributeManageViewModel>(main.CurrentViewModel);
        Assert.Null(attributes.ListPosition.Pending);
        attributes.ListPosition.Reader = () => Remembered;

        main.ShowItem((await app.Store.Items.LoadAsync("1000001"))!);
        main.GoBack();

        Assert.Equal(Remembered, Assert.IsType<AttributeManageViewModel>(main.CurrentViewModel).ListPosition.Pending);
        await app.SettleAsync();
    });

    [Fact]
    public Task 今の通知は_商品ページから戻ると離れたときの位置を預かる() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("1000001", "作り物の衣装"));
        var main = await app.StartAsync();
        main.ShowInbox();
        var inbox = Assert.IsType<InboxViewModel>(main.CurrentViewModel);
        Assert.Null(inbox.ListPosition.Pending);
        inbox.ListPosition.Reader = () => Remembered;

        main.ShowItem((await app.Store.Items.LoadAsync("1000001"))!);
        main.GoBack();

        Assert.Equal(Remembered, Assert.IsType<InboxViewModel>(main.CurrentViewModel).ListPosition.Pending);
        await app.SettleAsync();
    });

    [Fact]
    public Task 読み足しで組み直したら当て直し_人が触ったら当てるのをやめる() => WithKeeper((view, list, lines, slot) =>
    {
        // 戻した直後は、まだ上の分しか読めていない（タグの管理は小分類ごとに商品を読み足す）
        lines.Add("key0");
        lines.Add("key1");
        Settle(view);
        slot.Hold(new ListAnchor("key12", 0));

        foreach (var index in Enumerable.Range(2, 18))
        {
            lines.Add($"key{index}");
        }

        Settle(view);
        Assert.Equal(12 * RowHeight, Viewer(list).VerticalOffset, 1);

        // 上に段が増えても、見ていた物を同じ高さに保つ
        lines.Insert(0, "added0");
        lines.Insert(0, "added1");
        Settle(view);
        Assert.Equal(14 * RowHeight, Viewer(list).VerticalOffset, 1);

        // 人がホイールを回したら、それ以降の組み直しでは引き戻さない
        view.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
        Assert.Null(slot.Pending);
        Viewer(list).ScrollToVerticalOffset(0);
        lines.Insert(0, "added2");
        Settle(view);
        Assert.Equal(0, Viewer(list).VerticalOffset, 1);
    });

    [Fact]
    public Task 商品ページを重ねて一覧を隠している間も_位置を読める() => WithKeeper((view, list, lines, slot) =>
    {
        foreach (var index in Enumerable.Range(0, 20))
        {
            lines.Add($"key{index}");
        }

        Settle(view);
        Viewer(list).ScrollToVerticalOffset(5 * RowHeight + 10);
        Settle(view);

        // タグ・属性の管理は、右の欄に商品ページを重ねる間、一覧の外の枠を Hidden にする
        view.Visibility = Visibility.Hidden;
        Settle(view);

        Assert.Equal(new ListAnchor("key5", -10), slot.Capture());
    });

    private const double RowHeight = 40;

    /// <summary>仮想化した一覧（管理の画面・通知と同じ組み方）を、外に出さない窓に置いて結ぶ。行は文字列で、そのまま鍵にする。</summary>
    private static Task WithKeeper(Action<Border, ItemsControl, ObservableCollection<object>, ListPositionSlot> body) => UiThread.Run(() =>
    {
        var lines = new ObservableCollection<object>();
        var slot = new ListPositionSlot();
        var list = new ItemsControl { ItemsSource = lines };
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);
        ScrollViewer.SetCanContentScroll(list, true);
        var viewer = new FrameworkElementFactory(typeof(ScrollViewer), "PART_Viewer");
        viewer.SetValue(ScrollViewer.CanContentScrollProperty, true);
        viewer.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        viewer.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        list.Template = new ControlTemplate(typeof(ItemsControl)) { VisualTree = viewer };
        list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        list.ItemContainerStyle = new Style(typeof(ContentPresenter)) { Setters = { new Setter(FrameworkElement.HeightProperty, RowHeight) } };

        var host = new Border { Height = 200, Width = 200, Child = list, DataContext = slot };
        _ = new ListAnchorKeeper(host, list, context => context is ListPositionSlot found ? (found, lines) : null,
            line => line as string, line => line is string key ? [key] : [], evenIfHidden: true);

        using var source = new HwndSource(new HwndSourceParameters("ListAnchorBackTests")
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP だけ（出さない）
            ExtendedWindowStyle = 0x00000080, // WS_EX_TOOLWINDOW
            PositionX = -30000,
            PositionY = -30000,
            Width = 1,
            Height = 1,
        })
        {
            RootVisual = host,
        };

        Settle(host);
        body(host, list, lines, slot);
    });

    private static ScrollViewer Viewer(ItemsControl list) => (ScrollViewer)list.Template.FindName("PART_Viewer", list)
        ?? throw new InvalidOperationException();

    private static void Settle(FrameworkElement element)
    {
        element.UpdateLayout();
        element.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        element.UpdateLayout();
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Chmonos.App.Controls;
using Chmonos.App.Tests.Support;

namespace Chmonos.App.Tests;

/// <summary>
/// 右クリックのメニューが開いている間の印（2026-12-03 の画面の確かめ①⑥）。メニューは開かずに、開いた・閉じたの出来事を起こして見る。
/// </summary>
public class MenuOpenMarkTests
{
    private static void Raise(ContextMenu menu, RoutedEvent routedEvent) => menu.RaiseEvent(new RoutedEventArgs(routedEvent, menu));

    [Fact]
    public Task 開いた先の行にだけ印が立ち_閉じると下りる() => UiThread.Run(() =>
    {
        var menu = new ContextMenu();
        var right = new Border { ContextMenu = menu };
        var other = new Border { ContextMenu = menu };

        // 1つのメニューを行で使い回す。止められて開かなかった行（other）の受け手は、次に開いた先が違うので印を立てない
        MenuOpenMark.Watch(other, menu);
        MenuOpenMark.Watch(right, menu);
        menu.PlacementTarget = right;
        Raise(menu, ContextMenu.OpenedEvent);

        Assert.True(MenuOpenMark.GetIsOpen(right));
        Assert.False(MenuOpenMark.GetIsOpen(other));

        Raise(menu, ContextMenu.ClosedEvent);
        Assert.False(MenuOpenMark.GetIsOpen(right));

        // 次に別の行で開いても、前の行の受け手は残っていない
        MenuOpenMark.Watch(other, menu);
        menu.PlacementTarget = other;
        Raise(menu, ContextMenu.OpenedEvent);
        Assert.True(MenuOpenMark.GetIsOpen(other));
        Assert.False(MenuOpenMark.GetIsOpen(right));
    });

    [Fact]
    public Task 説明文はメニューが開いている間だけフォーカスの無い選択も描き_閉じると元に戻す() => UiThread.Run(() =>
    {
        var box = new RichTextBox(new FlowDocument(new Paragraph(new Run("本文"))));
        var menu = new ContextMenu();
        Assert.False(box.IsInactiveSelectionHighlightEnabled);

        TextMenu.KeepSelectionWhileOpen(box, menu);
        Assert.True(box.IsInactiveSelectionHighlightEnabled);

        Raise(menu, ContextMenu.ClosedEvent);
        Assert.False(box.IsInactiveSelectionHighlightEnabled);
    });
}

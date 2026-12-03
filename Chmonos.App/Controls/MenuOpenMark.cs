using System.Windows;
using System.Windows.Controls;

namespace Chmonos.App.Controls;

/// <summary>
/// 右クリックのメニューが開いている間、その持ち主（リストの行・カード）に印 <see cref="IsOpenProperty"/> を立てる（2026-12-03 の画面の確かめ⑥）。
///
/// メニューが開くとマウスはメニューに移り、行の「乗せたとき」の色が消えるので、どの行のメニューか分からなかった。
/// エクスプローラと同じく、開いている間は乗せたときの色を残す（スタイルの Trigger がこの印を見る）。選択は変えない。
///
/// メニューは行ごとではなく1つを使い回す（<c>CardMenu</c> は資源）ので、開いた先（<see cref="ContextMenu.PlacementTarget"/>）が自分のときだけ立てる。
/// 開く前の出来事（ContextMenuOpening）は、ほかの受け手が止めると開かずに終わる。開いた（Opened）時に立て、閉じた（Closed）時に下ろす
/// </summary>
public static class MenuOpenMark
{
    public static readonly DependencyProperty TrackProperty = DependencyProperty.RegisterAttached(
        "Track", typeof(bool), typeof(MenuOpenMark), new PropertyMetadata(false, OnTrackChanged));

    public static bool GetTrack(DependencyObject element) => (bool)element.GetValue(TrackProperty);

    public static void SetTrack(DependencyObject element, bool value) => element.SetValue(TrackProperty, value);

    /// <summary>メニューが開いている間だけ真。スタイルが読む（書くのはここだけ）。</summary>
    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.RegisterAttached(
        "IsOpen", typeof(bool), typeof(MenuOpenMark), new PropertyMetadata(false));

    public static bool GetIsOpen(DependencyObject element) => (bool)element.GetValue(IsOpenProperty);

    public static void SetIsOpen(DependencyObject element, bool value) => element.SetValue(IsOpenProperty, value);

    private static readonly ContextMenuEventHandler OpeningHandler = OnOpening;

    private static void OnTrackChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not FrameworkElement owner)
        {
            return;
        }

        owner.RemoveHandler(FrameworkElement.ContextMenuOpeningEvent, OpeningHandler);
        if ((bool)e.NewValue)
        {
            // 中の部品（説明の文字など）が済んだ印を付けても、メニューは行の物が開くので受ける
            owner.AddHandler(FrameworkElement.ContextMenuOpeningEvent, OpeningHandler, handledEventsToo: true);
        }
    }

    private static void OnOpening(object sender, ContextMenuEventArgs e)
    {
        // 開く直前に替わる事がある（フォルダの行は DataTrigger で別のメニュー）ので、出来事の時点の物を見る
        if (sender is FrameworkElement owner && owner.ContextMenu is { } menu)
        {
            Watch(owner, menu);
        }
    }

    /// <summary>
    /// 次に開いたときに、開いた先が <paramref name="owner"/> なら印を立てる。試験はここを呼んで、メニューの Opened・Closed を起こす。
    /// 止められて開かなかった時の受け手は、次に誰かが開いた時に先が違うので何もせず外れる
    /// </summary>
    internal static void Watch(FrameworkElement owner, ContextMenu menu)
    {
        void Opened(object sender, RoutedEventArgs args)
        {
            menu.Opened -= Opened;
            if (!ReferenceEquals(menu.PlacementTarget, owner))
            {
                return;
            }

            SetIsOpen(owner, true);
            menu.Closed += Closed;
        }

        void Closed(object sender, RoutedEventArgs args)
        {
            menu.Closed -= Closed;
            owner.ClearValue(IsOpenProperty);
        }

        menu.Opened += Opened;
    }
}

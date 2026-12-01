using System.Windows;
using System.Windows.Controls;

namespace Chmonos.App.Controls;

/// <summary>
/// 画面の主の検索欄の印。Ctrl+F（割り当て <c>FindInPage</c>）は、今の画面に見えている印の欄があればそこへ移して字を全部選び、
/// 無ければ画面内検索を開く（U6・ユーザ判断 2026-12-01「検索欄への移動で良い気がします。判断変更です。」。
/// 2026-09-20・B2 の「どの画面でも画面内検索」を変えた）。
/// </summary>
/// <remarks>
/// 印は1つの画面に主の欄1つだけ付ける（見方で欄が入れ替わる画面は、見方ごとに1つ）。保存した検索の絞り・右の欄の中の商品の絞り・
/// 設定の中の追加欄には付けない（画面の一覧そのものを探す欄ではない）。
/// 欄が畳まれて見えない・押せないときは画面内検索へ落とす。勝手に開くと、ユーザが畳んだ状態を書き換えてしまう。
/// </remarks>
public static class ScreenSearchBox
{
    public static readonly DependencyProperty IsTargetProperty = DependencyProperty.RegisterAttached(
        "IsTarget", typeof(bool), typeof(ScreenSearchBox), new PropertyMetadata(false));

    public static bool GetIsTarget(DependencyObject element) => (bool)element.GetValue(IsTargetProperty);

    public static void SetIsTarget(DependencyObject element, bool value) => element.SetValue(IsTargetProperty, value);

    /// <summary>今見えていて打てる、印の付いた欄。印が UserControl（<see cref="SearchAddBox"/>）に付いていれば、中の TextBox。</summary>
    public static TextBox? FindTarget(DependencyObject screen)
    {
        var marked = VisualTreeFinder.FindDescendantBreadthFirst<FrameworkElement>(
            screen, element => GetIsTarget(element) && element.IsVisible && element.IsEnabled);
        return marked as TextBox ?? (marked is null ? null : VisualTreeFinder.FindDescendantBreadthFirst<TextBox>(marked, box => box.IsVisible && box.IsEnabled));
    }

    /// <summary>主の検索欄へ移して字を全部選ぶ。欄が無ければ false（呼んだ側が画面内検索を開く）。</summary>
    public static bool TryFocus(DependencyObject screen)
    {
        if (FindTarget(screen) is not { } box)
        {
            return false;
        }

        box.Focus();
        box.SelectAll();
        return true;
    }

    /// <summary>
    /// Ctrl+F の行き先。主の検索欄の中にフォーカスがあれば画面内検索を開き、無ければ欄へ移る（欄も無ければ画面内検索）。
    /// 欄のある画面では Ctrl+F が欄へ移るだけで、画面内検索を呼ぶ手が無かった。欄にいる時に押し直した人は、
    /// すでに欄へ移りたい訳ではないので、次の候補の画面内検索へ回す（ユーザ判断 2026-12-01「Aで良いかな」）。
    /// 印が部品に付く欄（<see cref="SearchAddBox"/>）も、中の TextBox にフォーカスがあれば「欄にいる」と数える。
    /// </summary>
    public static void RouteFind(DependencyObject screen, Action openFind)
    {
        if (FindTarget(screen) is { IsKeyboardFocusWithin: true } || !TryFocus(screen))
        {
            openFind();
        }
    }
}

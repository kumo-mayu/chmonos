using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Chmonos.App.Controls;

/// <summary>
/// 三角（ToggleButton）と見出しの字を別々に置いた欄の見出しを、見出しの帯のどこを押しても開閉させる
/// （ユーザ判断 2026-12-11・P4。TriangleExpander の欄は見出し全体が押せるのに、バリエーション・ローカルファイルは三角だけで、当たり判定が欄ごとに違った）。
/// 付けた要素の中で最初に見つかる ToggleButton を開閉の印とする。見出しの中のボタン・入力欄・リンクを押した時は開閉しない（その操作だけ）。
/// キーボードは今までどおり三角に止まって Space で開閉する
/// </summary>
public static class HeaderClickToggle
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(HeaderClickToggle), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    /// <summary>押し始めた見出し。押したまま外へ出て離したら開閉しない（ボタンと同じ手触り）</summary>
    private static readonly DependencyProperty PressedProperty = DependencyProperty.RegisterAttached(
        "Pressed", typeof(bool), typeof(HeaderClickToggle), new PropertyMetadata(false));

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement header)
        {
            return;
        }

        header.MouseLeftButtonDown -= OnDown;
        header.MouseLeftButtonUp -= OnUp;
        if (e.NewValue is true)
        {
            header.MouseLeftButtonDown += OnDown;
            header.MouseLeftButtonUp += OnUp;
            header.Cursor ??= Cursors.Hand;
        }
    }

    private static void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement header)
        {
            header.SetValue(PressedProperty, ShouldToggle(e.OriginalSource as DependencyObject, header));
        }
    }

    private static void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement header || header.GetValue(PressedProperty) is not true)
        {
            return;
        }

        header.SetValue(PressedProperty, false);
        if (ShouldToggle(e.OriginalSource as DependencyObject, header) && Toggle(header))
        {
            e.Handled = true;
        }
    }

    /// <summary>
    /// 押した所で開閉してよいか。見出しの中のボタン（三角そのものも。三角は自分で開閉する）・入力欄・リンクの上なら開閉しない
    /// </summary>
    internal static bool ShouldToggle(DependencyObject? source, DependencyObject header)
    {
        for (var node = source; node is not null && !ReferenceEquals(node, header); node = Parent(node))
        {
            if (node is ButtonBase or TextBoxBase or Hyperlink or Selector)
            {
                return false;
            }
        }

        return source is not null;
    }

    /// <summary>見出しの中の開閉の印（最初の ToggleButton）を切り替える。印が無い・押せないなら何もしない。</summary>
    internal static bool Toggle(DependencyObject header)
    {
        if (VisualTreeFinder.FindDescendant<ToggleButton>(header) is not { IsEnabled: true } toggle)
        {
            return false;
        }

        toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, toggle.IsChecked != true);
        return true;
    }

    private static DependencyObject? Parent(DependencyObject node)
        => node is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node)
            : LogicalTreeHelper.GetParent(node);
}

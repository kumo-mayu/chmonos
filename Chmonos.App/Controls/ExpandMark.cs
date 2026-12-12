using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Chmonos.App.Controls;

/// <summary>
/// 開閉の三角の絵（形・大きさ・色・向き・乗せた時の色）。見た目は Themes/Controls.xaml の型1つで描く。
///
/// 押す部品は置く側のまま（Expander・ExpandToggle・木の行の Button）。設定の検索（SettingsSearchFilter）は Expander の型で欄を見分けるので、
/// 部品を替えずに絵だけを揃える。乗せた・開いたは置く側から渡す（押せる所は見出し全体なので、絵の上に乗った時だけでは足りない）。
/// 押せない時の薄い色は、親から継ぐ IsEnabled で決まる。
/// </summary>
public sealed class ExpandMark : Control
{
    public static readonly DependencyProperty IsExpandedProperty = DependencyProperty.Register(
        nameof(IsExpanded), typeof(bool), typeof(ExpandMark), new FrameworkPropertyMetadata(false));

    public static readonly DependencyProperty IsHotProperty = DependencyProperty.Register(
        nameof(IsHot), typeof(bool), typeof(ExpandMark), new FrameworkPropertyMetadata(false));

    public static readonly DependencyProperty IsSmallProperty = DependencyProperty.Register(
        nameof(IsSmall), typeof(bool), typeof(ExpandMark), new FrameworkPropertyMetadata(false));

    static ExpandMark()
    {
        FocusableProperty.OverrideMetadata(typeof(ExpandMark), new FrameworkPropertyMetadata(false));
    }

    /// <summary>開いている（三角が下を向く）。</summary>
    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    /// <summary>押せる所に乗っている（縁と三角を強調の色にする）。</summary>
    public bool IsHot
    {
        get => (bool)GetValue(IsHotProperty);
        set => SetValue(IsHotProperty, value);
    }

    /// <summary>丸の無い小さい三角（木の行。縦の線を三角の真下に下ろす所は幅 18 に収める）。既定は丸付き（欄・束の見出し）。</summary>
    public bool IsSmall
    {
        get => (bool)GetValue(IsSmallProperty);
        set => SetValue(IsSmallProperty, value);
    }

    // 絵だけの部品。読み上げ・自動操作の窓口は置く側の押す部品が持つ
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}

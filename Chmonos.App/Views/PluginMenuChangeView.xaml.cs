using System.Windows;
using System.Windows.Controls;

namespace Chmonos.App.Views;

/// <summary>メニューの項目の節（2つの許しの窓で共通。DataContext は <see cref="ViewModels.PluginMenuChangeLines"/>）。</summary>
public partial class PluginMenuChangeView : UserControl
{
    /// <summary>
    /// 並びを自分の枠（高さ 340）で送るか。窓全体を送る manifest の窓では false にして枠を外す
    /// （ScrollViewer は送れない時もホイールを受け取って止めるので、高さを無限にするだけでは足りない）。
    /// </summary>
    public static readonly DependencyProperty ScrollsOwnListProperty = DependencyProperty.Register(
        nameof(ScrollsOwnList), typeof(bool), typeof(PluginMenuChangeView), new PropertyMetadata(true, OnScrollsOwnListChanged));

    /// <summary>追加する項目の見出し（manifest の窓では、ほかの節と並ぶのでメニューの物と分かる見出しにする）。</summary>
    public static readonly DependencyProperty AddedHeadingProperty = DependencyProperty.Register(
        nameof(AddedHeading), typeof(string), typeof(PluginMenuChangeView), new PropertyMetadata("追加する項目"));

    public PluginMenuChangeView() => InitializeComponent();

    public bool ScrollsOwnList
    {
        get => (bool)GetValue(ScrollsOwnListProperty);
        set => SetValue(ScrollsOwnListProperty, value);
    }

    public string AddedHeading
    {
        get => (string)GetValue(AddedHeadingProperty);
        set => SetValue(AddedHeadingProperty, value);
    }

    private static void OnScrollsOwnListChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        // 外すだけ（窓ごとに1回決まり、開いている間に戻す事は無い）
        if (sender is PluginMenuChangeView view && !(bool)e.NewValue && view.Content is ScrollViewer { Content: UIElement list } scroller)
        {
            scroller.Content = null;
            view.Content = list;
        }
    }
}

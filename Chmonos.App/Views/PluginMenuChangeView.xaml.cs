using System.Windows;
using System.Windows.Controls;

namespace Chmonos.App.Views;

/// <summary>メニューの項目の節（2つの許しの窓で共通。DataContext は <see cref="ViewModels.PluginMenuChangeLines"/>）。</summary>
public partial class PluginMenuChangeView : UserControl
{
    /// <summary>並びを送り始める高さ。許し直しの窓は 340（窓の中で送るのはここだけ）。</summary>
    public static readonly DependencyProperty ListMaxHeightProperty = DependencyProperty.Register(
        nameof(ListMaxHeight), typeof(double), typeof(PluginMenuChangeView), new PropertyMetadata(340.0));

    /// <summary>追加する項目の見出し（manifest の窓では、ほかの節と並ぶのでメニューの物と分かる見出しにする）。</summary>
    public static readonly DependencyProperty AddedHeadingProperty = DependencyProperty.Register(
        nameof(AddedHeading), typeof(string), typeof(PluginMenuChangeView), new PropertyMetadata("追加する項目"));

    public PluginMenuChangeView() => InitializeComponent();

    public double ListMaxHeight
    {
        get => (double)GetValue(ListMaxHeightProperty);
        set => SetValue(ListMaxHeightProperty, value);
    }

    public string AddedHeading
    {
        get => (string)GetValue(AddedHeadingProperty);
        set => SetValue(AddedHeadingProperty, value);
    }
}

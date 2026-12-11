using System.Windows;
using System.Windows.Controls;

namespace Chmonos.App.Controls;

/// <summary>検索の書き方の早見表。<see cref="SearchSyntaxHint"/> の「?」から開くポップアップの中身。</summary>
public partial class SearchSyntaxSheet : UserControl
{
    /// <summary>
    /// 前置きをすべて出すか（検索画面）。切ると、タグ・属性の管理の商品の検索で効く name・shop・memo だけを出す
    /// （効かない前置きを並べると、書いても当たらない物を案内してしまう）
    /// </summary>
    public static readonly DependencyProperty AllFieldsProperty = DependencyProperty.Register(
        nameof(AllFields), typeof(bool), typeof(SearchSyntaxSheet),
        new PropertyMetadata(true, (d, _) => ((SearchSyntaxSheet)d).Apply()));

    public bool AllFields
    {
        get => (bool)GetValue(AllFieldsProperty);
        set => SetValue(AllFieldsProperty, value);
    }

    public SearchSyntaxSheet()
    {
        InitializeComponent();
        Apply();
    }

    private void Apply()
    {
        var all = AllFields ? Visibility.Visible : Visibility.Collapsed;
        var items = AllFields ? Visibility.Collapsed : Visibility.Visible;
        AllFieldsText.Visibility = all;
        Examples.Visibility = all;
        ItemFieldsText.Visibility = items;
    }
}

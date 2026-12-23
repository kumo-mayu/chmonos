using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

public partial class StatsView : UserControl
{
    private StatsViewModel? _watched;

    public StatsView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_watched is not null)
        {
            _watched.PropertyChanged -= OnStatsChanged;
        }

        _watched = e.NewValue as StatsViewModel;
        if (_watched is not null)
        {
            _watched.PropertyChanged += OnStatsChanged;
        }
    }

    private void OnStatsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StatsViewModel.ChartMinWidth))
        {
            SizeChart();
        }

        // タブを替えたら頭から見せる（前のタブの流した位置は別の中身なので意味が無い。設定のカテゴリと同じ）
        if (e.PropertyName == nameof(StatsViewModel.SelectedTab))
        {
            PageScroll.ScrollToTop();
        }
    }

    /// <summary>
    /// 2つの欄を横に並べる最小の幅。横棒の行は名前（132）と額・件数（約130）と余白で300ほど使うので、
    /// これより狭いと1列の棒が120を割り、長さの違いが読めない
    /// </summary>
    internal const double PairMinWidth = 880;

    private bool _stackedPairs;

    private void OnPanelsSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
        {
            ApplyPairLayout(e.NewSize.Width < PairMinWidth);
        }
    }

    /// <summary>2つ並びの欄（アバターとショップ・カテゴリと価格帯）を、狭い時は縦に積む。</summary>
    private void ApplyPairLayout(bool stacked)
    {
        if (stacked == _stackedPairs)
        {
            return;
        }

        _stackedPairs = stacked;
        foreach (var pair in new[] { AvatarShopPair, CategoryPricePair })
        {
            var first = (FrameworkElement)pair.Children[0];
            var second = (FrameworkElement)pair.Children[1];
            Grid.SetColumnSpan(first, stacked ? 2 : 1);
            Grid.SetColumnSpan(second, stacked ? 2 : 1);
            Grid.SetColumn(second, stacked ? 0 : 1);
            Grid.SetRow(second, stacked ? 1 : 0);
            first.Margin = new Thickness(0, 0, stacked ? 0 : 8, 0);
            second.Margin = stacked ? new Thickness(0, 16, 0, 0) : new Thickness(8, 0, 0, 0);
        }
    }

    /// <summary>
    /// 棒の並びの幅を、見えている幅と最小の幅の広い方に決める。
    /// 横に流せる入れ物は中身を幅の制限なしで測るので、任せると棒の幅が金額の字の長さで決まり、入り切る本数でも流れてしまう
    /// </summary>
    private void SizeChart()
    {
        if (ChartScroll.ViewportWidth > 0)
        {
            ChartContent.Width = Math.Max(ChartScroll.ViewportWidth, _watched?.ChartMinWidth ?? 0);
        }
    }

    /// <summary>棒の並びの長さが変わったら、いちばん新しい所（右端）から見せる。</summary>
    private void OnChartScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ViewportWidthChange != 0)
        {
            SizeChart();
        }

        if (e.ExtentWidthChange != 0)
        {
            ChartScroll.ScrollToRightEnd();
        }
    }

    /// <summary>タブの帯で Enter を押すと中身へ移る（←→ はタブを移るので渡さない。設定の画面の横並びのカテゴリと同じ）。</summary>
    private void OnTabKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None
            && PageScroll.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)))
        {
            e.Handled = true;
        }
    }
}

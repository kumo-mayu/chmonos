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
        // タブを替えたら頭から見せる（前のタブの流した位置は別の中身なので意味が無い。設定のカテゴリと同じ）
        if (e.PropertyName == nameof(StatsViewModel.SelectedTab))
        {
            PageScroll.ScrollToTop();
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

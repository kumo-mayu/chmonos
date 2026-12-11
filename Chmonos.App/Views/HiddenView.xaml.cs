using System.Windows;
using System.Windows.Controls;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

public partial class HiddenView : UserControl
{
    public HiddenView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private HiddenViewModel? _watched;

    /// <summary>
    /// 非表示にした商品の商品ページへ行って戻ると、流した位置が失われていた（open.md 50）。この画面は開くたびに作り直されるので、
    /// 商品ページへ移る直前の位置を静的な値に預け、戻って読み終えたときに1回だけ戻す。
    /// 読み終えるまで待つのは、行が入る前は画面が短く、その位置まで流せないため
    /// </summary>
    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_watched is not null)
        {
            _watched.OpeningItem -= RememberScroll;
            _watched.PropertyChanged -= OnHiddenChanged;
        }

        _watched = e.NewValue as HiddenViewModel;
        if (_watched is not null)
        {
            _watched.OpeningItem += RememberScroll;
            _watched.PropertyChanged += OnHiddenChanged;
        }
    }

    private void RememberScroll() => HiddenViewModel.PendingScrollOffset = PageScroll.VerticalOffset;

    private void OnHiddenChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(HiddenViewModel.IsLoading) || sender is not HiddenViewModel { IsLoading: false }
            || HiddenViewModel.PendingScrollOffset is not { } offset)
        {
            return;
        }

        HiddenViewModel.PendingScrollOffset = null;
        Dispatcher.BeginInvoke(() =>
        {
            PageScroll.UpdateLayout();
            PageScroll.ScrollToVerticalOffset(offset);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }
}

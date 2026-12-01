using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

/// <summary>
/// アバターの管理の右の詳細（1枚の ScrollViewer）を、戻る・進むで来たときに離れたときの位置へ戻す（U4・ユーザ判断 2026-12-01）。
/// 一覧ではないので <see cref="ListAnchorKeeper"/> は使えない（行の鍵が無い）。商品ページと同じく px の位置を預かる。
/// </summary>
/// <remarks>
/// 詳細の中身（改変の一覧・素体を使うアバターなど）は開いた後に組まれて伸びる。1回だけ当てると、組まれる前の短い高さに切り詰められるので、
/// 中身が伸びるたびに当て直し、人が画面を触った（流す・押す・キー）ところでやめる。右の欄を Hidden にしている間（商品ページを重ねた間）も位置は読める。
/// </remarks>
internal sealed class DetailScrollKeeper
{
    private readonly FrameworkElement _view;
    private readonly ScrollViewer _viewer;
    private AvatarsViewModel? _current;
    private bool _scheduled;

    public DetailScrollKeeper(FrameworkElement view, ScrollViewer viewer)
    {
        _view = view;
        _viewer = viewer;
        view.DataContextChanged += (_, e) => Attach(e.NewValue as AvatarsViewModel);
        view.Loaded += (_, _) => Schedule();
        viewer.ScrollChanged += (_, e) =>
        {
            // 中身が伸びた（高さの変わり）時だけ当て直す。当てた結果の ScrollChanged では、位置が届いていれば何もしない
            if (e.ExtentHeightChange != 0)
            {
                Schedule();
            }
        };

        // 人が使い始めたら引き戻さない。右の欄の外（左の一覧）も見る：別の行を選んだ時に、前の位置へ飛ばないように
        view.PreviewMouseWheel += (_, _) => _current?.ReleaseDetailScroll();
        view.PreviewMouseDown += (_, _) => _current?.ReleaseDetailScroll();
        view.PreviewKeyDown += (_, _) => _current?.ReleaseDetailScroll();
        Attach(view.DataContext as AvatarsViewModel);
    }

    private void Attach(AvatarsViewModel? model)
    {
        if (_current is not null)
        {
            _current.DetailScrollReader = null;
        }

        _current = model;
        if (model is not null)
        {
            model.DetailScrollReader = () => _viewer.VerticalOffset;
            Schedule();
        }
    }

    /// <summary>1回の組み直しで知らせが何度も来るので、まとめて1回当てる。配置が済んでから当てるため Loaded の優先度で待つ。</summary>
    private void Schedule()
    {
        if (_scheduled || _current?.PendingDetailScroll is null || !_view.IsLoaded)
        {
            return;
        }

        _scheduled = true;
        _view.Dispatcher.InvokeAsync(Apply, DispatcherPriority.Loaded);
    }

    private void Apply()
    {
        _scheduled = false;
        if (_current?.PendingDetailScroll is { } offset && _view.IsLoaded)
        {
            _viewer.UpdateLayout();
            _viewer.ScrollToVerticalOffset(offset);
        }
    }
}

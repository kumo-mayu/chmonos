using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

/// <summary>
/// 戻る・進むで来た画面の一覧を、離れたときの位置へ戻す（U4・ユーザ判断 2026-12-01。通知・タグの管理・属性の管理・アバターの管理の左の一覧）。
/// 画面の View に1つ置き、画面の預かり（<see cref="ListPositionSlot"/>）と一覧を結ぶ。
/// </summary>
/// <remarks>
/// <para>
/// 当てる時機：これらの画面は中身を裏で何回かに分けて読む（通知は知らせのファイル、タグは大分類を読んでから開いた小分類ごとに商品を読む。
/// 幅が決まるまで商品の段も組まない）。1回だけ当てると、読み足しで上に段が増えて見ていた物が下へずれる。
/// そこで一覧を組み直すたびに当て直し、人が一覧を触った（流した・押した・キーを打った）ところで預かりを捨てる。
/// 戻す先の物が無ければ（消えた・絞りで外れた）何もしない＝先頭のまま。
/// </para>
/// <para>
/// 同じ型の画面が続くと View は使い回されるので、Loaded ではなく DataContext の付け替えで結び直す（ショップの一覧と同じ）。
/// </para>
/// </remarks>
internal sealed class ListAnchorKeeper
{
    private readonly FrameworkElement _view;
    private readonly ItemsControl _list;
    private readonly Func<object?, (ListPositionSlot Slot, INotifyCollectionChanged Lines)?> _attach;
    private readonly Func<object, string?> _keyOf;
    private readonly Func<object, IEnumerable<string>> _keysOf;
    private readonly bool _evenIfHidden;
    private readonly Func<object?, bool>? _loadMore;
    private (ListPositionSlot Slot, INotifyCollectionChanged Lines)? _current;
    private bool _scheduled;

    /// <param name="attach">DataContext から預かりと一覧の行の集まりを引く（その画面でなければ null）。</param>
    /// <param name="keyOf">行から鍵を引く（読むとき。先頭に見えていた行）。</param>
    /// <param name="keysOf">行が持つ鍵（当てるとき。カードの段なら段の全部のカード。列の数が変わっても探し当てられるように）。</param>
    /// <param name="loadMore">
    /// 戻す先の行がまだ読めていない時に呼ぶ（引数は DataContext）。続きを読み始めたら true。読んだ分の組み直しで、また当て直す。
    /// 保管した通知が100件ずつ後から読む作りなので、離れた時に読んでいた所まで自分で読み足すために使う
    /// </param>
    /// <param name="evenIfHidden">一覧を Hidden にしている間も位置を読む（<see cref="ListScrollAnchor.Capture(ItemsControl, Func{object, string?}, bool)"/>）。</param>
    public ListAnchorKeeper(
        FrameworkElement view,
        ItemsControl list,
        Func<object?, (ListPositionSlot Slot, INotifyCollectionChanged Lines)?> attach,
        Func<object, string?> keyOf,
        Func<object, IEnumerable<string>> keysOf,
        bool evenIfHidden = false,
        Func<object?, bool>? loadMore = null)
    {
        _loadMore = loadMore;
        _view = view;
        _list = list;
        _attach = attach;
        _keyOf = keyOf;
        _keysOf = keysOf;
        _evenIfHidden = evenIfHidden;

        view.DataContextChanged += (_, e) => Attach(e.NewValue);
        view.Loaded += (_, _) => Schedule();
        // 1つの画面で見方ごとに一覧を出し替えるとき（アバターの管理：アバター・共通素体・変換）は、出てから当てる。
        // 素体の見方は一覧を読み終えてから切り替わるので、畳んだ（Collapsed）一覧に当てて空振りしたままになっていた
        list.IsVisibleChanged += (_, _) => Schedule();

        // 人が画面を使い始めたら、読み込みの続きで引き戻さない。一覧の外（左の一覧・検索欄）も見る：
        // タグの管理で別の大分類を選んで戻したときに、組み直しで覚えた位置へ飛ばないように
        view.PreviewMouseWheel += (_, _) => Release();
        view.PreviewMouseDown += (_, _) => Release();
        view.PreviewKeyDown += (_, _) => Release();
        Attach(view.DataContext);
    }

    private void Attach(object? dataContext)
    {
        if (_current is { } old)
        {
            old.Lines.CollectionChanged -= OnLinesChanged;
            old.Slot.Reader = null;
        }

        _retries = 0;
        _current = _attach(dataContext);
        if (_current is { } now)
        {
            now.Slot.Reader = () => ListScrollAnchor.Capture(_list, _keyOf, _evenIfHidden);
            now.Lines.CollectionChanged += OnLinesChanged;
            Schedule();
        }
    }

    private void Release() => _current?.Slot.Release();

    private void OnLinesChanged(object? sender, NotifyCollectionChangedEventArgs e) => Schedule();

    /// <summary>
    /// 組み直しの知らせは1回の組み直しで何十も来るので、まとめて1回当てる。Loaded の優先度で待つと、
    /// 幅から段を切り直す分まで配置が済んでから当てられる。
    /// 一覧の組み直し以外で位置がずれるとき（選んだ行の見出しを開いた。アバターの管理）は、View からも呼ぶ
    /// </summary>
    public void Schedule()
    {
        if (_scheduled || _current?.Slot.Pending is null || !_view.IsLoaded)
        {
            return;
        }

        _scheduled = true;
        _view.Dispatcher.InvokeAsync(Apply, DispatcherPriority.Loaded);
    }

    private void Apply()
    {
        _scheduled = false;
        // 畳んだ一覧は配置が無く測れない。出たところで IsVisibleChanged からまた来る（隠した〈Hidden〉一覧は配置が残るので当てる）
        var laidOut = _list.IsVisible || (_evenIfHidden && _list.Visibility == Visibility.Visible && _list.ActualHeight > 0);
        if (_current?.Slot.Pending is { } anchor && _view.IsLoaded && laidOut)
        {
            // 無ければ続きを読む。読めたら Lines が変わり、また Schedule される。読み切っても無ければそのまま（先頭）
            var restored = ListScrollAnchor.Restore(_list, anchor, _keysOf);
            if (!restored)
            {
                _loadMore?.Invoke(_view.DataContext);
                return;
            }

            // 出したばかりの一覧は、当てた位置が配置の後で戻されることがある（アバターの管理の素体の見方。2026-12-01 の試験で、
            // 見方を切り替えた直後に当てると、一覧の板が別の位置を保ったまま流れなかった）。先頭に着いていなければ、手が空いた所で当て直す
            if (_retries < MaxRetries && ListScrollAnchor.Capture(_list, _keyOf, _evenIfHidden)?.Key != anchor.Key)
            {
                _retries++;
                _view.Dispatcher.InvokeAsync(Apply, DispatcherPriority.ContextIdle);
                return;
            }

            _retries = 0;
        }
    }

    /// <summary>当て直しの上限。一覧の端で先頭に着けない（戻す先が終わりの近く）時に回り続けないように。数回で着かなければ着かない。</summary>
    private const int MaxRetries = 5;

    private int _retries;
}

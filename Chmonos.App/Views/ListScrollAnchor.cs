using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Chmonos.App.Controls;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

/// <summary>
/// 仮想化した一覧の位置を、先頭に見えていた項目で読み出し・戻す（<see cref="ListAnchor"/>）。
/// 画面は開き直すたびに作り直すので、位置は画面の履歴に預け、戻ったときに一覧を組み終えてから当てる。
/// </summary>
internal static class ListScrollAnchor
{
    /// <summary>今の位置を読む。先頭にいるとき・まだ組めていないときは null（戻すときも先頭のままでよい）。</summary>
    /// <param name="keyOf">一覧の項目（行・カード）から鍵を引く。行なら先頭のカードの鍵。</param>
    /// <param name="evenIfHidden">
    /// 隠した（Hidden）一覧でも読む。タグ・属性の管理は商品ページを右の欄に重ねる間、一覧を Hidden にして配置を残すので、
    /// そこから別の画面へ移っても位置を控えられるように（畳んだ〈Collapsed〉一覧は配置が無いので、どのみち読めない）
    /// </param>
    public static ListAnchor? Capture(ItemsControl list, Func<object, string?> keyOf, bool evenIfHidden = false)
        => VisualTreeFinder.FindDescendantBreadthFirst<ScrollViewer>(list) is { } viewer ? Capture(viewer, list, keyOf, evenIfHidden) : null;

    /// <summary>
    /// 一覧を外の ScrollViewer の中に置いているとき（ショップの中：1本のスクロール）の読み出し。
    /// 一覧は仮想化しない（全部の項目の入れ物がある）ので、位置は外の ScrollViewer の上端からのずれで持つ
    /// </summary>
    public static ListAnchor? Capture(ScrollViewer viewer, ItemsControl list, Func<object, string?> keyOf, bool evenIfHidden = false)
    {
        var shown = list.IsVisible || (evenIfHidden && list.Visibility == Visibility.Visible && list.ActualHeight > 0);
        if (!shown || viewer.VerticalOffset <= 0 || FindItemsHost(list) is not { } host)
        {
            return null;
        }

        object? top = null;
        var topY = 0.0;
        foreach (var (child, item) in Realized(list, host, evenIfHidden))
        {
            var y = child.TranslatePoint(new Point(0, 0), viewer).Y;
            if (y + child.ActualHeight <= 0)
            {
                continue;
            }

            if (top is null || y < topY)
            {
                top = item;
                topY = y;
            }
        }

        return top is not null && keyOf(top) is { } key ? new ListAnchor(key, topY) : null;
    }

    /// <summary>覚えた項目を、覚えたときと同じ高さに戻す。項目が無ければ何もしない（先頭のまま）。</summary>
    /// <param name="keysOf">一覧の項目が持つ鍵。行なら行に並ぶカード全部（列数が変わっても、その行を探し当てられるように）。</param>
    /// <returns>
    /// 戻す先の項目があって当てたか。無ければ false（まだ読めていない・消えた・畳んだ見出しの中で見えない）。続きを読むかは呼んだ側が決める。
    /// </returns>
    public static bool Restore(ItemsControl list, ListAnchor anchor, Func<object, IEnumerable<string>> keysOf)
    {
        var index = -1;
        for (var i = 0; i < list.Items.Count; i++)
        {
            if (keysOf(list.Items[i]).Contains(anchor.Key, StringComparer.Ordinal))
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            return false;
        }

        list.UpdateLayout();
        if (VisualTreeFinder.FindDescendantBreadthFirst<ScrollViewer>(list) is not { } viewer)
        {
            return true;
        }

        if (list.IsGrouping)
        {
            return RestoreGrouped(list, viewer, list.Items[index], anchor);
        }

        // 行単位で流す一覧（リストの表示）は、位置がそのまま行の番号。行の途中の高さは持てないので行の頭に合わせる
        if (viewer.CanContentScroll && VirtualizingPanel.GetScrollUnit(list) == ScrollUnit.Item)
        {
            viewer.ScrollToVerticalOffset(index);
            return true;
        }

        // px で流す一覧は、画面外の行の高さが見積もりなので、行の番号から量を計算しても合わない。
        // いったんその行を作って見える所へ出し、実際の高さを測ってから、覚えたずれに合わせて寄せる
        if (FindItemsHost(list) is VirtualizingStackPanel panel)
        {
            panel.BringIndexIntoViewPublic(index);
        }
        else if (list.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement element)
        {
            element.BringIntoView();
        }

        list.UpdateLayout();
        if (list.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement container)
        {
            var y = container.TranslatePoint(new Point(0, 0), viewer).Y;
            viewer.ScrollToVerticalOffset(viewer.VerticalOffset + y - anchor.Offset);
        }

        return true;
    }

    /// <summary>
    /// 外の ScrollViewer の中の、仮想化していない一覧の戻し。項目の入れ物は全部あるので、実際の位置を測って寄せる。
    /// 項目が無ければ false（呼んだ側が、どこに置くかを決める）
    /// </summary>
    public static bool Restore(ScrollViewer viewer, ItemsControl list, ListAnchor anchor, Func<object, IEnumerable<string>> keysOf)
    {
        var index = -1;
        for (var i = 0; i < list.Items.Count; i++)
        {
            if (keysOf(list.Items[i]).Contains(anchor.Key, StringComparer.Ordinal))
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            return false;
        }

        list.UpdateLayout();
        if (list.ItemContainerGenerator.ContainerFromIndex(index) is not FrameworkElement container)
        {
            return false;
        }

        var y = container.TranslatePoint(new Point(0, 0), viewer).Y;
        viewer.ScrollToVerticalOffset(viewer.VerticalOffset + y - anchor.Offset);
        return true;
    }

    /// <summary>
    /// 見出しでまとめた一覧（アバターの管理の左）の戻し。板の子は見出しの入れ物（GroupItem）で、行はその中の板にある。
    /// 位置も平らな番号ではない（行で流す一覧では見出しも1目盛り）ので、番号から位置を計算できない。
    /// 行を作らせて見える所へ出し（ScrollIntoView は見出しの中も探す）、実際の高さを測って寄せる。
    /// 行が畳んだ見出しの中にあって見えなければ false（見出しは開かない。呼んだ側が、どこに置くかを決める）
    /// </summary>
    private static bool RestoreGrouped(ItemsControl list, ScrollViewer viewer, object item, ListAnchor anchor)
    {
        if (list is ListBox box)
        {
            box.ScrollIntoView(item);
        }

        list.UpdateLayout();
        if (FindItemsHost(list) is not { } host || Find() is null)
        {
            return false;
        }

        if (!(viewer.CanContentScroll && VirtualizingPanel.GetScrollUnit(list) == ScrollUnit.Item) || host is not IScrollInfo info)
        {
            viewer.ScrollToVerticalOffset(viewer.VerticalOffset + Top() - anchor.Offset);
            list.UpdateLayout();
            return true;
        }

        // 行で流す一覧は位置が px でないので、量を足せない。1目盛りずつ流して測り直し、覚えたずれに合わせる。
        // ScrollIntoView は行を下端か上端に出すので、動かす量は見える行の数ほど。止まった（端に着いた）ら打ち切る。
        // 上限の 200 は、見える行の数（窓を縦いっぱいにしても数十）より十分大きい数
        for (var step = 0; step < 200 && Top() < anchor.Offset - 0.5 && Step(info.LineUp); step++)
        {
        }

        for (var step = 0; step < 200 && Top() > anchor.Offset + 0.5 && Step(info.LineDown); step++)
        {
        }

        return true;

        FrameworkElement? Find() => Realized(list, host, false).FirstOrDefault(found => Equals(found.Item, item)).Container;

        // 流すと入れ物が使い回されることがあるので、毎回探し直す。見えなくなったら（流しすぎ）上端の外として扱う
        double Top() => Find() is { } container ? container.TranslatePoint(new Point(0, 0), viewer).Y : double.NegativeInfinity;

        bool Step(Action scroll)
        {
            var before = viewer.VerticalOffset;
            scroll();
            list.UpdateLayout();
            return viewer.VerticalOffset != before;
        }
    }

    /// <summary>
    /// 作られていて見えている行の入れ物と、その行。使い回しを待っている入れ物も板の子に残る（前の位置のまま）ので、行とつながっている物だけを返す。
    /// 見出しでまとめた一覧は、板の子が見出しの入れ物（GroupItem）なので、その中の板へ降りる（畳んだ見出しの中は見えないので出ない）
    /// </summary>
    private static IEnumerable<(FrameworkElement Container, object Item)> Realized(ItemsControl list, Panel panel, bool evenIfHidden)
    {
        // 見出しの中の板は、その見出しの作り手が入れ物を行に結ぶ。一覧の作り手に聞いても見出しの中の行は分からない
        var generator = ((IItemContainerGenerator)list.ItemContainerGenerator).GetItemContainerGeneratorForPanel(panel);
        foreach (var child in panel.Children.OfType<FrameworkElement>())
        {
            var item = generator.ItemFromContainer(child);
            // 隠した一覧の中では IsVisible がどれも false なので、入れ物そのものの Visibility で見る
            if (item == DependencyProperty.UnsetValue || (evenIfHidden ? child.Visibility != Visibility.Visible : !child.IsVisible))
            {
                continue;
            }

            if (child is GroupItem group)
            {
                if (VisualTreeFinder.FindDescendantBreadthFirst<Panel>(group, inner => inner.IsItemsHost) is { } inner)
                {
                    foreach (var found in Realized(list, inner, evenIfHidden))
                    {
                        yield return found;
                    }
                }

                continue;
            }

            yield return (child, item);
        }
    }

    private static Panel? FindItemsHost(ItemsControl list)
    {
        // 行の中の一覧（カードを横に並べる ItemsControl）の板も IsItemsHost なので、持ち主で見分ける
        return VisualTreeFinder.FindDescendantBreadthFirst<Panel>(list, panel => panel.IsItemsHost && ReferenceEquals(ItemsControl.GetItemsOwner(panel), list));
    }
}

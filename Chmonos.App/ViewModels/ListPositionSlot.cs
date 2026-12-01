namespace Chmonos.App.ViewModels;

/// <summary>
/// 戻る・進むで来たときに、一覧を離れたときの位置へ戻すための預かり（U4・ユーザ判断 2026-12-01：
/// 通知・タグの管理・属性の管理にも、ショップと同じ戻し方を広げる）。
/// </summary>
/// <remarks>
/// 画面は開くたびに作り直すので、位置は画面の履歴に預け、戻る・進むで開き直したときだけ当てる（ナビから開けば預かりが無く、先頭から）。
/// 位置は View の一覧しか知らないので、読む手順は View が付ける（<see cref="Reader"/>）。
/// ショップの一覧は先に作った同じ形を自分で持っている（<see cref="ShopsViewModel"/>）。
/// </remarks>
public sealed class ListPositionSlot
{
    /// <summary>View が今の位置を読む手順。View が離れたら null に戻す。</summary>
    public Func<ListAnchor?>? Reader { get; set; }

    /// <summary>まだ当て終えていない位置。View は一覧を組み直すたびに当て直し、人が一覧を動かしたら捨てる。</summary>
    public ListAnchor? Pending { get; private set; }

    /// <summary>離れるときの位置。画面の履歴が控えに入れる。</summary>
    public ListAnchor? Capture() => Reader?.Invoke();

    /// <summary>戻る・進むで開き直したときに、覚えていた位置を預ける。</summary>
    public void Hold(ListAnchor? anchor) => Pending = anchor;

    /// <summary>
    /// 当てるのをやめる。人が一覧を流した・押した後に、読み込みの続きで組み直されても引き戻さないように
    /// </summary>
    public void Release() => Pending = null;
}

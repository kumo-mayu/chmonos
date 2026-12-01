namespace Chmonos.App.ViewModels;

/// <summary>
/// アバターの管理：右の詳細を流していた位置を、戻る・進むで来たときに戻す（U4・ユーザ判断 2026-12-01）。
/// 右の詳細は一覧ではなく1枚の ScrollViewer なので、一覧の位置（<see cref="ListAnchor"/>）ではなく、商品ページと同じく px の位置で持つ。
/// 読む・当てるのは View。中身（改変・素体の使い手など）は後から組まれて長くなるので、View は伸びるたびに当て直し、人が触ったらやめる。
/// </summary>
public sealed partial class AvatarsViewModel
{
    /// <summary>View が右の詳細の今の位置を読む手順。View が離れたら null に戻す。</summary>
    public Func<double>? DetailScrollReader { get; set; }

    /// <summary>まだ当て終えていない位置。無ければ null（ナビから開いた・人が触った）。</summary>
    public double? PendingDetailScroll { get; private set; }

    /// <summary>離れるときの位置（先頭なら 0）。画面の履歴が控えに入れる。</summary>
    public double CaptureDetailScroll() => DetailScrollReader?.Invoke() ?? 0;

    /// <summary>戻る・進むで開き直したときに、覚えていた位置を預ける。先頭（0 以下）は預けない。</summary>
    public void HoldDetailScroll(double offset) => PendingDetailScroll = offset > 0 ? offset : null;

    /// <summary>当てるのをやめる。人が流した・押した後に、中身が伸びても引き戻さないように。</summary>
    public void ReleaseDetailScroll() => PendingDetailScroll = null;
}

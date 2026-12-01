namespace Chmonos.App.ViewModels;

/// <summary>
/// アバターの管理：右の詳細を流していた位置を、戻る・進むで来たときに戻す（U4・ユーザ判断 2026-12-01）。
/// 右の詳細は一覧ではなく1枚の ScrollViewer なので、一覧の位置（<see cref="ListAnchor"/>）ではなく、商品ページと同じく px の位置で持つ。
/// 読む・当てるのは View。中身（改変・素体の使い手など）は後から組まれて長くなるので、View は伸びるたびに当て直し、人が触ったらやめる。
/// 左の一覧は、通知・タグの管理と同じく先頭に見えていた行で預かる（<see cref="ListPositionSlot"/>）。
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

    // 左の一覧の位置（U4 の残り・ユーザ判断 2026-12-01「Aにしましょう」）。見方ごとに一覧が別なので預かりも分ける
    // （1つの預かりに一覧を3つ結ぶと、結ぶたびに前の読み手を外して消し合う）。履歴は今の見方の1つだけを控えて戻す

    /// <summary>アバターの見方の左の一覧（見出しでまとめた一覧）の位置。</summary>
    public ListPositionSlot AvatarListPosition { get; } = new();

    /// <summary>共通素体の見方の左の一覧の位置。</summary>
    public ListPositionSlot BaseListPosition { get; } = new();

    /// <summary>変換の見方の左の一覧（追加した組の節と、群でまとめた商品の行）の位置。</summary>
    public ListPositionSlot ConversionListPosition { get; } = new();

    /// <summary>今の見方の左の一覧の預かり。</summary>
    public ListPositionSlot CurrentListPosition => IsConversionMode ? ConversionListPosition : IsBaseMode ? BaseListPosition : AvatarListPosition;

    /// <summary>
    /// 変換の一覧を1回読み終えたか。読む前の一覧は節だけなので、戻す先の行が無いのが「まだ読めていない」のか「消えた」のかを、これで分ける
    /// </summary>
    public bool IsConversionListLoaded { get; private set; }
}

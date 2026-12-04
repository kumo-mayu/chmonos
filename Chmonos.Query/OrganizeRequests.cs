namespace Chmonos.Query;

// 2026-12-04 に足した書き込みの要求（改変の名前・複製・削除・写真、タグと属性の整理、保存した検索。docs/spec/local-api-organize.md）

/// <summary>書き込みの要求：改変を複製する。名前を省くと「〇〇のコピー」、アバターを省くと複製元と同じアバター。</summary>
public sealed record ModificationDuplicateRequest(string? Name, string? AvatarId);

/// <summary>書き込みの要求：改変の写真を外す（ファイル名を1つ以上。外した写真は消え、元に戻せない）。</summary>
public sealed record ModificationImagesRemoveRequest(IReadOnlyList<string> Names);

/// <summary>書き込みの要求：改変の写真を動かす（<paramref name="Delta"/> は前へ負・後ろへ正の数）。</summary>
public sealed record ModificationImageMoveRequest(string Name, int Delta);

/// <summary>書き込みの要求：ユーザータグの名前を変える（<paramref name="Sub"/> を省くと大分類。今ある名前を指すと 409。まとめるのは別の道）。</summary>
public sealed record UserTagRenameRequest(string? Top, string? Sub, string? NewName);

/// <summary>ユーザータグを1つまとめる：<paramref name="Top"/>（<paramref name="Sub"/> を書くとその大分類の小分類）を、同じ段の <paramref name="Into"/> へ寄せる。</summary>
public sealed record UserTagMergeEntry(string? Top, string? Sub, string? Into);

/// <summary>書き込みの要求：ユーザータグをまとめる（200件まで。元に戻せないので確かめの窓を通す）。</summary>
public sealed record UserTagMergeRequest(IReadOnlyList<UserTagMergeEntry>? Merges);

/// <summary>ユーザータグ1つ（<paramref name="Sub"/> を省くと大分類ごと）。</summary>
public sealed record UserTagTarget(string? Top, string? Sub);

/// <summary>書き込みの要求：ユーザータグを消す（付けていた商品からも外す。200件まで。確かめの窓を通す）。</summary>
public sealed record UserTagDeleteRequest(IReadOnlyList<UserTagTarget>? Tags);

/// <summary>書き込みの要求：小分類を別の大分類へ移す（移し先に同じ名前の小分類があれば 409）。</summary>
public sealed record UserTagMoveRequest(string? Top, string? Sub, string? ToTop, bool? DropEmptySourceTop);

/// <summary>大分類1つを、別の大分類 <paramref name="Into"/> の小分類にする。</summary>
public sealed record UserTagNestEntry(string? Top, string? Into);

/// <summary>書き込みの要求：大分類を別の大分類の下へ入れる（200件まで。確かめの窓を通す）。</summary>
public sealed record UserTagNestRequest(IReadOnlyList<UserTagNestEntry>? Nests);

/// <summary>書き込みの要求：ユーザータグのメモ（null か空で消す）。</summary>
public sealed record UserTagMemoRequest(string? Top, string? Sub, string? Memo);

/// <summary>書き込みの要求：ユーザータグを並べ替える（<paramref name="Top"/> を書くとその小分類。書かなかった名前は後ろに今の順で残る）。</summary>
public sealed record UserTagOrderRequest(string? Top, IReadOnlyList<string>? Names);

/// <summary>書き込みの要求：属性の名前を変える（今ある名前を指すと 409。まとめるのは別の道）。</summary>
public sealed record AttributeRenameRequest(string? Name, string? NewName);

/// <summary>属性を1つまとめる。<paramref name="Keep"/> は両方に値がある商品で残す側（<c>target</c>：寄せ先〔既定〕・<c>source</c>：寄せ元）。</summary>
public sealed record AttributeMergeEntry(string? Name, string? Into, string? Keep);

/// <summary>書き込みの要求：属性をまとめる（200件まで。確かめの窓を通す）。</summary>
public sealed record AttributeMergeRequest(IReadOnlyList<AttributeMergeEntry>? Merges);

/// <summary>書き込みの要求：属性の名前を並べる（消す：200件まで・並べ替え）。</summary>
public sealed record AttributeNamesRequest(IReadOnlyList<string>? Names);

/// <summary>書き込みの要求：属性のメモ（null か空で消す）。</summary>
public sealed record AttributeMemoRequest(string? Name, string? Memo);

/// <summary>書き込みの要求：編集画面で最初から並べる属性か。</summary>
public sealed record AttributeDefaultRequest(string? Name, bool? IsDefault);

/// <summary>確かめの窓を待つ書き込みの状態（<see cref="ConfirmStatus.State"/>。docs/spec/local-api-organize.md「答えの形」）。</summary>
public static class ConfirmStates
{
    /// <summary>窓の列で待っている・窓を出している（人がまだ答えていない）。</summary>
    public const string Pending = "pending";

    /// <summary>人が許し、行っている（取り消しはもう効かない）。</summary>
    public const string Running = "running";

    /// <summary>行った。</summary>
    public const string Done = "done";

    /// <summary>人が［キャンセル］・閉じた（code confirmationDenied。何も変えていない）。</summary>
    public const string Denied = "denied";

    /// <summary>窓を出す番に画面が開いていなかった（code approvalUnavailable。人は窓を見ていないので「断った」と言わない）。</summary>
    public const string Unavailable = "approvalUnavailable";

    /// <summary>窓の間に対象が消えた・外れた（code changedWhileConfirming。どれも行っていない）。</summary>
    public const string Changed = "changedWhileConfirming";

    /// <summary>許した後に行えなかった・窓を出す番に許しが無くなった（code と detail に理由）。</summary>
    public const string Failed = "failed";

    /// <summary>ソフトが取り消した（取り消しの答えにだけ出る。控えはすぐ捨てる）。</summary>
    public const string Cancelled = "cancelled";

    public static readonly IReadOnlyList<string> All = [Pending, Running, Done, Denied, Unavailable, Changed, Failed, Cancelled];

    /// <summary>もう変わらない状態か。</summary>
    public static bool IsFinal(string state) => state is not (Pending or Running);
}

/// <summary>
/// 確かめの窓を待つ書き込み1件（202 の本文と <c>GET /v1/confirms/{confirmId}</c>）。まとめて書いている途中の 202（<see cref="AcceptedAnswer"/>）とは
/// <see cref="ConfirmId"/> の有無で見分ける
/// </summary>
/// <param name="State"><see cref="ConfirmStates"/> の値。</param>
/// <param name="Heading">窓の見出し（API が保存先の記録から作った文）。</param>
/// <param name="Count">窓に並べた対象の数。</param>
/// <param name="Code">done 以外で終わった時の誤りの code（同じ道をその場で行った時の誤りと同じ語）。</param>
/// <param name="Detail">人向けの文。</param>
/// <param name="Trusted">人が［信頼して実行］を押した・窓を出す番には信頼済みだったので窓を出さずに行った。</param>
/// <param name="Busy">行ったが、まとめて書いている途中で写しをまだ差し替えていない（その種類。終わったら変化の知らせで伝える）。</param>
public sealed record ConfirmStatus(
    string ConfirmId, string State, string Heading, int Count, DateTimeOffset CreatedAt, DateTimeOffset? FinishedAt,
    string? Code, string? Detail, bool Trusted, string? Busy);

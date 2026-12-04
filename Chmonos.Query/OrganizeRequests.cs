namespace Chmonos.Query;

// 2026-12-04 に足した書き込みの要求（改変の名前・複製・削除・写真、タグと属性の整理、保存した検索。docs/spec/local-api-organize.md）

/// <summary>書き込みの要求：改変を複製する。名前を省くと「〇〇のコピー」、アバターを省くと複製元と同じアバター。</summary>
public sealed record ModificationDuplicateRequest(string? Name, string? AvatarId);

/// <summary>書き込みの要求：改変の写真を外す（ファイル名を1つ以上。外した写真は消え、元に戻せない）。</summary>
public sealed record ModificationImagesRemoveRequest(IReadOnlyList<string> Names);

/// <summary>書き込みの要求：改変の写真を動かす（<paramref name="Delta"/> は前へ負・後ろへ正の数）。</summary>
public sealed record ModificationImageMoveRequest(string Name, int Delta);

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

namespace Chmonos.Core.Models;

/// <summary>
/// 管理から外した操作の出どころ（<see cref="ExcludedEntry.Reason"/>）。画面が書く文と、API が返す英字の値の対応を1か所に置く（ユーザ判断・案 A）。
///
/// **記録には日本語の文のまま書き続ける**：配った版（v1.0.0〜）の <c>excluded.json</c> もこの文で書かれていて、
/// 「非表示・除外」の一覧は <see cref="DisplayTextOf"/> で今の画面の名前に直して見せる。値に書き換えると、前の版の記録と見せ方が割れる。
/// API の値は、文を言い換えても外の道具が壊れないように、ここで文から引く。文を変えるときは、前の文も表に残す（前に書いた記録が読めるように）。
/// </summary>
public static class ExcludeSources
{
    /// <summary>未確定の画面で1つを外した。</summary>
    public const string ResolveText = "未確定画面から除外";

    /// <summary>未確定の画面で、元の zip と、そこから展開した物を一緒に外した。</summary>
    public const string ResolveArchiveText = "未確定画面から元zipごと除外";

    /// <summary>未確定の画面で、チェックした物をまとめて外した。</summary>
    public const string ResolveBulkText = "未確定画面からまとめて除外";

    /// <summary>フォルダビューで、フォルダの中の未確定をまとめて外した。</summary>
    public const string FolderViewText = "フォルダビューからフォルダごと除外";

    /// <summary>表に無い文（前の版・手で書いた記録・試験の作り物）。</summary>
    public const string Other = "other";

    private static readonly Dictionary<string, string> Values = new(StringComparer.Ordinal)
    {
        [ResolveText] = "resolve",
        [ResolveArchiveText] = "resolveArchive",
        [ResolveBulkText] = "resolveBulk",
        [FolderViewText] = "folderView",
    };

    /// <summary>
    /// 一覧に出す文。画面の名前は「未特定」に変わったが、記録の文は前の版でも読めるように「未確定」のままなので、出す時だけ今の名前にする。
    /// 表に無い文（手で書いた記録など）は触らない。
    /// </summary>
    public static string DisplayTextOf(string? reason) => reason switch
    {
        null => string.Empty,
        ResolveText => "未特定の画面から除外",
        ResolveArchiveText => "未特定の画面から元のzipごと除外",
        ResolveBulkText => "未特定の画面からまとめて除外",
        _ => reason,
    };

    /// <summary>
    /// 記録の文から API の値を引く。文が無い（null）なら null のまま返す：「出どころの記録が無い」と「知らない文がある」は別の事実なので、
    /// どちらも <see cref="Other"/> にまとめない。
    /// </summary>
    public static string? ValueOf(string? reason)
        => reason is null ? null : Values.GetValueOrDefault(reason, Other);
}

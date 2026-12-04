namespace Chmonos.Core.Storage;

/// <summary>
/// 外のソフトの情報の値が変わった事（<see cref="ExtensionRepository.ValuesChanged"/>）。API の変化の知らせ（<c>/v1/changes</c>）に流す元。
/// メモ欄は持ち主しか読めないので、ここには出さない（spec「誰が読めるか」）
/// </summary>
/// <param name="ChangedBy">書いた側（<see cref="ExtensionWriters"/>）。ソフトが自分の書き込みと人・Chmonos の書き込みを見分けるため。</param>
public sealed record ExtensionValueChange(string Namespace, ExtensionTarget Target, string ChangedBy)
{
    /// <summary>
    /// 在れば、<see cref="ExtensionTarget.Kind"/> の種類のこれらの鍵がまとめて変わった（<see cref="Target"/> は種類を示す代表の1つ）。
    /// 名前空間の値を全部消した時に使う：付け先ごとに流すと数千件で知らせの控え（1,000件）からあふれるので、
    /// まとめて書く口と同じく種類ごとに1件にする
    /// </summary>
    public IReadOnlyList<string>? Keys { get; init; }
}

/// <summary>名前空間の情報の量（<see cref="ExtensionRepository.Usage"/>）。付け先の数と、値・メモ欄のファイルの合計の大きさ。</summary>
public sealed record ExtensionUsage(int Targets, long Bytes);

/// <summary>
/// 知らせの <c>changedBy</c> の値（ユーザ判断 2026-11-29）。ソフトが書いた時は、その名前空間をそのまま入れる
/// （書けるのは持ち主だけなので、名前空間で書いたソフトが決まる）
/// </summary>
public static class ExtensionWriters
{
    /// <summary>人が画面で直した（<c>editable</c> の欄）。</summary>
    public const string User = "user";

    /// <summary>Chmonos が付け先に付いて移した（商品 ID の付け替え・統合・ショップの紐付け）。値の中身は変えていない。</summary>
    public const string Chmonos = "chmonos";
}

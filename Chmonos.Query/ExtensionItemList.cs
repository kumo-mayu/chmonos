using Chmonos.Core.Storage;

namespace Chmonos.Query;

/// <param name="Ids">値を書いた商品の ID（ID の文字の順）。</param>
/// <param name="Total">全部の数（写しにある商品だけ）。</param>
/// <param name="NextCursor">続きの印（無ければ null）。</param>
public sealed record ExtensionItemPage(string Namespace, IReadOnlyList<string> Ids, int Total, string? NextCursor);

/// <summary>
/// そのソフトが値を書いた商品の一覧（<c>GET /v1/extensions/{ns}/items</c>。docs/spec/local-api-extensions-api.md「値を書いた商品の一覧」）。
/// ソフトが同期し直す時に、どの商品に値を置いたかを1件ずつ聞かずに知るための物。
/// 値のファイルの名前だけで数え、中身は開かない（200件の答えのために200個のファイルを読まない）。値そのものは <c>POST /v1/items/batch</c> の
/// <c>include=extensions</c> か1件の URL で読む。続きの印は内部の一覧と同じ作り（<see cref="ListPages"/>）
/// </summary>
public static class ExtensionItemList
{
    private const string ListName = "extensionItems";

    public static ExtensionItemPage Page(QuerySnapshot snapshot, string ns, string? cursor, int? limit)
    {
        // 写しに無い商品のファイル（外す片付けが途中で止まった・写しの読み直しより先に書けた）は入れない：
        // 一覧に出すと、続けて items/batch で引いた時に missing になり、ソフトが「在る」と「無い」を取り違える
        var ids = new ExtensionRepository(snapshot.Paths).ItemIdsWithValues(ns)
            .Where(snapshot.ItemsById.ContainsKey)
            .ToList();

        static IReadOnlyList<string> Key(string id) => [id];
        static int Compare(IReadOnlyList<string> left, IReadOnlyList<string> right) => string.CompareOrdinal(left[0], right[0]);

        var (page, next) = ListPages.Take(ids, Key, Compare, ListName + ":" + ns, keyLength: 1, cursor, limit);
        return new ExtensionItemPage(ns, page, ids.Count, next);
    }
}

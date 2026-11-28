using System.Text.Json.Serialization;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.Query;

/// <param name="Ids">値を書いた商品の ID（ID の文字の順）。</param>
/// <param name="Total">全部の数（写しにある商品だけ）。</param>
/// <param name="NextCursor">続きの印（無ければ null）。</param>
/// <param name="OrphanedIds">
/// 持ち主が <c>?include=orphaned</c> を付けた時だけ：商品はもう無いのに値かメモ欄のファイルが残った ID（ID の文字の順・ページに分けず全部）。
/// 付けない時は欄ごと出さない（今までの答えを1文字も変えない）
/// </param>
public sealed record ExtensionItemPage(
    string Namespace,
    IReadOnlyList<string> Ids,
    int Total,
    string? NextCursor,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? OrphanedIds = null);

/// <summary>
/// そのソフトが値を書いた商品の一覧（<c>GET /v1/extensions/{ns}/items</c>。docs/spec/local-api-extensions-api.md「値を書いた商品の一覧」）。
/// ソフトが同期し直す時に、どの商品に値を置いたかを1件ずつ聞かずに知るための物。
/// 値のファイルの名前だけで数え、中身は開かない（200件の答えのために200個のファイルを読まない）。値そのものは <c>POST /v1/items/batch</c> の
/// <c>include=extensions</c> か1件の URL で読む。続きの印は内部の一覧と同じ作り（<see cref="ListPages"/>）
/// </summary>
public static class ExtensionItemList
{
    private const string ListName = "extensionItems";

    /// <param name="includeOrphaned">残った値の ID も返すか。持ち主かどうかは呼ぶ側（API）が確かめる。</param>
    public static ExtensionItemPage Page(QuerySnapshot snapshot, string ns, string? cursor, int? limit, bool includeOrphaned = false)
    {
        var repository = new ExtensionRepository(snapshot.Paths);

        // 写しに無い商品のファイル（外す片付けが途中で止まった・写しの読み直しより先に書けた）は入れない：
        // 一覧に出すと、続けて items/batch で引いた時に missing になり、ソフトが「在る」と「無い」を取り違える
        var ids = repository.ItemIdsWithValues(ns)
            .Where(snapshot.ItemsById.ContainsKey)
            .ToList();

        static IReadOnlyList<string> Key(string id) => [id];
        static int Compare(IReadOnlyList<string> left, IReadOnlyList<string> right) => string.CompareOrdinal(left[0], right[0]);

        var (page, next) = ListPages.Take(ids, Key, Compare, ListName + ":" + ns, keyLength: 1, cursor, limit);
        return new ExtensionItemPage(ns, page, ids.Count, next, includeOrphaned ? OrphanedIds(snapshot, repository, ns) : null);
    }

    /// <summary>
    /// 残った値の ID：写しに無く、商品の記録のファイルも無い物（<see cref="IsOrphaned"/>）。ページに分けないのは、
    /// 外す片付けが途中で止まった分だけで普段は0件に近く、続きの印を2本持たせるより1回で全部返す方が使う側も迷わないため [仮] 2026-11-28
    /// </summary>
    private static IReadOnlyList<string> OrphanedIds(QuerySnapshot snapshot, ExtensionRepository repository, string ns)
        => [.. repository.ItemIdsWithFiles(ns).Where(id => IsOrphaned(snapshot, repository, ExtensionTarget.Item(id)!))];

    /// <summary>
    /// 商品はもう無いのに残った付け先か。写しに無いだけでなく記録のファイルも無い物に絞る：付け替えの直後など、
    /// 写しの読み直しより先に記録ができた商品を「残った」と見せると、同期するソフトが生きている値を消してしまう
    /// </summary>
    public static bool IsOrphaned(QuerySnapshot snapshot, ExtensionRepository repository, ExtensionTarget target)
        => target.Kind == ExtensionTarget.Items
            && !snapshot.ItemsById.ContainsKey(target.Key)
            && !repository.TargetExists(target);
}

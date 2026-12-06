using Chmonos.App.Controls;
using Chmonos.Core.Storage;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 編集画面の URL の欄と、検索の条件の URL の「を含む」の欄の候補（docs/spec/local-api-extensions-api.md「URL の型」の候補。
/// ユーザ判断 2026-12-05 案1、検索の条件は同じ日の案A）。
/// 材料は同じソフトの同じ欄にほかの商品が入れた値（索引の <see cref="ExtensionSearchField.Urls"/>。ファイルは開かない）。
/// <list type="number">
/// <item>よく使う始まり：ドメインまで、またはパスの区切り（/）までの頭のうち、2件以上の商品が使う物を、件数の多い順に。打った字で始まる物だけ</item>
/// <item>使った URL：打った字を含む URL 全体を、最近書いた順に（1回しか出ない物もここ）</item>
/// </list>
/// 始まりを選ぶと欄にその頭が入り、続きを打てる（SuggestBox の KeepsCommittedText）。
/// URL は覚えにくく、同じ置き場の URL は頭がそろう（例 https://booth.pm/ja/items/）ので、頭を先に出す
/// </summary>
public sealed class ExtensionUrlSuggestions
{
    /// <summary>候補の窓に出す始まりの数。多いと使った URL が窓の下へ押し出される</summary>
    public const int ShownHeads = 8;

    /// <summary>候補の窓に出す URL の数（窓は流せるが、何千件も並べても選べない）。</summary>
    public const int ShownUrls = 30;

    /// <summary>1つの URL から作る頭の数の上限。ドメイン・言語・種類・置き場の数段で足りる（file:/// はドライブとフォルダの数段）。深い段は候補に出しても選ばれない</summary>
    public const int MaxHeadsPerUrl = 12;

    /// <summary>頭にする部分の長さの上限（字）。窓の幅 360 に入るのは 60 字ほどで、これより長い頭は始まりとして選べない</summary>
    public const int MaxHeadLength = 512;

    /// <summary>群の見出し（<see cref="SuggestInfo.Group"/> の番号で引く）。</summary>
    public static IReadOnlyList<string> Headings { get; } = ["よく使う始まり", "使ったURL"];

    private readonly Dictionary<string, int> _headCounts;
    private readonly HashSet<string> _heads;

    private ExtensionUrlSuggestions(List<(string Head, int Count)> heads, List<string> urls)
    {
        _headCounts = heads.ToDictionary(head => head.Head, head => head.Count, StringComparer.Ordinal);
        _heads = [.. _headCounts.Keys];
        Entries = [.. heads.Select(head => head.Head), .. urls];
    }

    /// <summary>SuggestBox に渡す並び（始まりを件数の順、その後に URL を最近の順。同じ字は1回だけ）。</summary>
    public IReadOnlyList<string> Entries { get; }

    public static ExtensionUrlSuggestions Empty { get; } = new([], []);

    /// <summary>候補を作る。<paramref name="exceptItemId"/> は開いている商品（自分の値は欄に入っているので数えない）。</summary>
    public static ExtensionUrlSuggestions Build(IReadOnlyDictionary<string, ExtensionUrlUse>? uses, string? exceptItemId = null)
    {
        if (uses is null || uses.Count == 0)
        {
            return Empty;
        }

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var latest = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var (itemId, use) in uses)
        {
            if (itemId == exceptItemId)
            {
                continue;
            }

            latest[use.Url] = latest.TryGetValue(use.Url, out var seen) ? Math.Max(seen, use.Ticks) : use.Ticks;
            foreach (var head in HeadsOf(use.Url))
            {
                counts[head] = counts.GetValueOrDefault(head) + 1;
            }
        }

        // 1件しか使わない頭は「よく使う」ではない（その URL は使った URL の群に出る）
        var heads = counts.Where(pair => pair.Value >= 2)
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => (pair.Key, pair.Value))
            .ToList();
        var headSet = heads.Select(head => head.Key).ToHashSet(StringComparer.Ordinal);
        var urls = latest.Where(pair => !headSet.Contains(pair.Key))
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Key)
            .ToList();
        return new ExtensionUrlSuggestions(heads, urls);
    }

    /// <summary>
    /// URL の頭（ドメインまで、パスの区切りまで）。<c>https://booth.pm/ja/items/1</c> → <c>https://booth.pm/</c>・<c>https://booth.pm/ja/</c>・
    /// <c>https://booth.pm/ja/items/</c>。<c>?</c>・<c>#</c> より後の / は区切りにしない。<c>file:///</c> だけの頭は出さない（全部の file に当たり、絞れない）
    /// </summary>
    public static IEnumerable<string> HeadsOf(string url)
    {
        var start = url.IndexOf("://", StringComparison.Ordinal);
        if (start < 0)
        {
            yield break;
        }

        var end = url.IndexOfAny(['?', '#']);

        // 頭は浅い所だけ作る。区切りの多い長い URL（値の上限 16KB の中に / を数千）だと、頭ごとに部分の文字列を作る分が
        // 長さのおよそ二乗に膨らみ、数百件で画面が固まりメモリが膨らむ（Codex の点検 2026-12-06 の2件目）。
        // 手で選ぶ始まりは、ドメインとその下の数段で足りる（候補の窓に出すのも ShownHeads の 8 個）
        var limit = Math.Min(end < 0 ? url.Length : end, MaxHeadLength);
        var made = 0;
        for (var slash = url.IndexOf('/', start + 3); slash >= 0 && slash < limit && made < MaxHeadsPerUrl; slash = url.IndexOf('/', slash + 1))
        {
            // 最後の / の後に字が無ければ、それは URL 全体（頭ではない）
            if (slash > start + 3 && slash + 1 < url.Length)
            {
                made++;
                yield return url[..(slash + 1)];
            }
        }
    }

    /// <summary>群（0：よく使う始まり・1：使った URL）。</summary>
    public SuggestInfo? Info(string entry) => new(_heads.Contains(entry) ? 0 : 1, []);

    /// <summary>
    /// 打った字で当てる。始まりは打った字で始まり、それより長い物（同じ字だけなら選んでも何も変わらない）。URL は打った字を含む物（打った字と同じ物は除く）。
    /// 始まりには件数を添える
    /// </summary>
    public SuggestMatch? Match(string entry, string text)
    {
        if (_headCounts.TryGetValue(entry, out var count))
        {
            return entry.StartsWith(text, StringComparison.OrdinalIgnoreCase) && entry.Length > text.Length
                ? new SuggestMatch($"{count:N0}件")
                : null;
        }

        return entry.Contains(text, StringComparison.OrdinalIgnoreCase) && !string.Equals(entry, text, StringComparison.OrdinalIgnoreCase)
            ? new SuggestMatch(string.Empty)
            : null;
    }
}

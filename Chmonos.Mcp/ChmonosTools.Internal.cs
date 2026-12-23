using System.Globalization;
using System.Text.Json.Nodes;

namespace Chmonos.Mcp;

/// <summary>
/// 最近・登録したフォルダ・除外したファイル・未特定のファイル・変換の組を読む道具（docs/spec/mcp-internal-lists.md）。
/// どれも読むだけ。表示の設定で隠す商品に触れる行は、ほかの読む道具と同じく落として数を添える
/// </summary>
internal static partial class ChmonosTools
{
    /// <summary>全部を引いてから絞る一覧の頁の上限（1頁 200 件＝API の上限で2万件。隠す商品を集める上限と同じ）。</summary>
    private const int MaxListPages = 100;

    private const string CursorSchema = """
        "cursor": { "type": "string", "description": "前の答えの nextCursor（続きを引く）" },
        "limit": { "type": "integer", "minimum": 1, "maximum": 100, "description": "返す件数（既定 30。答えが長ければ自動で減らし、nextCursor で続きを示す）" }
        """;

    private static IEnumerable<Tool> InternalTools =>
    [
        new("list_recent", "最近の商品",
            "最近の商品を新しい順に返す。kind で日時の種類を選ぶ：viewed（商品ページを開いた）・used（使った）・added（取り込んだ）。その種類の日時が無い商品は返さない。",
            $$"""
            { "type": "object", "properties": {
                "kind": { "type": "string", "enum": ["viewed", "used", "added"], "description": "日時の種類（既定 viewed）" },
                {{PagingSchema}}
            } }
            """, null, RecentAsync),

        new("list_folders", "登録したフォルダ",
            "商品として登録したフォルダ（商品・場所・ファイルの数・大きさ）。state は前の取り込みで見た present（あった）か missing（見つからなかった）で、今のディスクは見ない。",
            $$"""
            { "type": "object", "properties": {
                "query": { "type": "string", "description": "商品名・場所に含まれる文字" },
                "missing_only": { "type": "boolean", "description": "見つからなかったフォルダだけ" },
                {{PagingSchema}}
            } }
            """, null, FoldersAsync),

        new("list_excluded_files", "除外したファイル",
            "管理対象から除外したファイル（場所・ハッシュ・日時）。除外した日時の新しい順。戻すのは Chmonos の画面で行う。",
            $$"""{ "type": "object", "properties": { {{CursorSchema}} } }""", null, ExcludedFilesAsync),

        new("list_unresolved_files", "未特定のファイル",
            "どの商品のファイルか決まっていないファイル（場所・大きさ・商品の候補）。場所の順。"
            + "candidateItemIds と samePathItemIds は推定で、決まった物ではない。商品を決めるのは Chmonos の画面で行う。",
            $$"""{ "type": "object", "properties": { {{CursorSchema}} } }""", null, UnresolvedFilesAsync),

        new("list_conversion_pairs", "変換の組",
            "使う人が足した衣装の変換の組（from に対応する衣装を to に着せられる。逆向きは別の組）。端はアバターの avatarId（名前は get_avatar で引く）か共通素体の baseName。ツールの名前とメモが付く。",
            $$"""{ "type": "object", "properties": { {{PagingSchema}} } }""", null, ConversionPairsAsync),
    ];

    private static async Task<string> RecentAsync(ToolCall call)
    {
        var key = (call.Args.String("kind") ?? "viewed") switch
        {
            "viewed" => "viewedAt",
            "used" => "usedAt",
            "added" => "addedAt",
            _ => throw new ToolArgumentException("kind は viewed・used・added のどれかです。"),
        };
        var rows = await AllRowsAsync(call, "/v1/recent");
        var visibility = await Visibility.LoadAsync(call.Bridge, call.CancellationToken);
        var omitted = visibility.Scrub(rows);

        // 記録の時差は書いた時の PC の物なので、文字列のままでは並べられない
        var list = rows
            .Select(row => (Row: row, At: TimeOf(row?[key])))
            .Where(entry => entry.At is not null)
            .OrderByDescending(entry => entry.At)
            .Select(entry => entry.Row);
        return Page(call, list, omitted);
    }

    private static DateTimeOffset? TimeOf(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text)
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

    private static async Task<string> FoldersAsync(ToolCall call)
    {
        var missingOnly = call.Args.Bool("missing_only") == true;
        var query = call.Args.String("query");
        var rows = await AllRowsAsync(call, "/v1/folders");
        var visibility = await Visibility.LoadAsync(call.Bridge, call.CancellationToken);
        var omitted = visibility.Scrub(rows);
        return Page(call, rows.Where(row =>
            Contains(row, query, "itemName", "path")
            && (!missingOnly || row?["state"]?.GetValue<string>() == "missing")), omitted);
    }

    private static Task<string> ExcludedFilesAsync(ToolCall call) => CursorPageAsync(call, "/v1/excluded", _ => 0);

    private static async Task<string> UnresolvedFilesAsync(ToolCall call)
    {
        var visibility = await Visibility.LoadAsync(call.Bridge, call.CancellationToken);
        return await CursorPageAsync(call, "/v1/unresolved", rows =>
        {
            var omitted = 0;
            for (var i = rows.Count - 1; i >= 0; i--)
            {
                if (rows[i] is not JsonObject row)
                {
                    continue;
                }

                // 候補の ID だけ消しても、場所（ファイル名）が隠した商品を言い当てるので行ごと落とす
                if (Mentions(row["candidateItemIds"]) || Mentions(row["samePathItemIds"]) || visibility.IsHidden(row["notOnBooth"]?["itemId"]))
                {
                    rows.RemoveAt(i);
                    omitted++;
                    continue;
                }

                // ダウンロード元の URL は渡さない：署名などが付き得て、AI の提供元へ出ていく。商品の手掛かりは candidateItemIds に出ている
                row.Remove("zoneHostUrl");
                row.Remove("zoneReferrerUrl");
            }

            return omitted;
        });

        bool Mentions(JsonNode? ids) => ids is JsonArray array && array.Any(visibility.IsHidden);
    }

    private static async Task<string> ConversionPairsAsync(ToolCall call)
    {
        var pairs = await AllRowsAsync(call, "/v1/conversion-pairs");
        var visibility = await Visibility.LoadAsync(call.Bridge, call.CancellationToken);
        var (_, _, hiddenBases) = await VisibleBasesAsync(call, visibility);
        var omitted = 0;
        for (var i = pairs.Count - 1; i >= 0; i--)
        {
            // 片方の端だけ消しても、何に変換するかの組として読めない
            if (IsHiddenEnd(pairs[i]?["from"]) || IsHiddenEnd(pairs[i]?["to"]))
            {
                pairs.RemoveAt(i);
                omitted++;
            }
        }

        return Page(call, pairs, omitted);

        bool IsHiddenEnd(JsonNode? end)
            => visibility.IsHidden(end?["avatarId"])
                || (end?["baseName"] is JsonValue value && value.TryGetValue<string>(out var name) && hiddenBases.Contains(name));
    }

    /// <summary>API の一覧の全部の頁を引く（通訳の側で絞る・並べ替える一覧）。読めない答えを「無い」と取り違えないよう断る。</summary>
    private static async Task<JsonArray> AllRowsAsync(ToolCall call, string path)
    {
        var all = new JsonArray();
        string? cursor = null;
        for (var page = 0; page < MaxListPages; page++)
        {
            var (rows, next) = await RowsAsync(call, path, cursor, 200);
            foreach (var row in rows)
            {
                all.Add(row?.DeepClone());
            }

            if (next is null)
            {
                return all;
            }

            if (next == cursor)
            {
                throw new ToolProblemException("Chmonos の一覧の答えが読めませんでした。");
            }

            cursor = next;
        }

        throw new ToolProblemException($"件数が多すぎて読みきれませんでした（{MaxListPages * 200:N0}件まで）。");
    }

    /// <summary>
    /// API の続きの印をそのまま渡す一覧（未特定は数万件になり得るので、呼び出しのたびに全部は引かない）。
    /// 長すぎれば件数を減らして引き直す（通訳の側で切ると、続きの印と合わなくなる。<see cref="SearchAsync"/> と同じ）
    /// </summary>
    /// <param name="hide">隠す行を落とし、落とした数を返す。</param>
    private static async Task<string> CursorPageAsync(ToolCall call, string path, Func<JsonArray, int> hide)
    {
        var limit = call.Args.Int("limit", AnswerShaper.ListDefaultLimit, 1, AnswerShaper.ListMaxLimit);
        while (true)
        {
            var (rows, next, total) = await PageOfAsync(call, path, call.Args.String("cursor"), limit);
            var omitted = hide(rows);
            var answer = new JsonObject
            {
                ["total"] = total,
                ["returned"] = rows.Count,
                ["nextCursor"] = next,
                ["items"] = new JsonArray(rows.Select(row => AnswerShaper.Slim(row)).ToArray()),
            };
            if (omitted > 0)
            {
                answer["omittedByDisplaySettings"] = omitted;
            }

            var text = answer.ToJsonString(AnswerShaper.Json);
            if (text.Length <= AnswerShaper.MaxAnswerChars || limit == 1)
            {
                return text.Length <= AnswerShaper.MaxAnswerChars ? text : AnswerShaper.FitSingle(answer);
            }

            limit = Math.Max(1, limit / 2);
        }
    }

    private static async Task<(JsonArray Rows, string? Next)> RowsAsync(ToolCall call, string path, string? cursor, int limit)
    {
        var (rows, next, _) = await PageOfAsync(call, path, cursor, limit);
        return (rows, next);
    }

    private static async Task<(JsonArray Rows, string? Next, JsonNode? Total)> PageOfAsync(ToolCall call, string path, string? cursor, int limit)
    {
        var query = $"{path}?limit={limit}" + (cursor is null ? string.Empty : "&cursor=" + Uri.EscapeDataString(cursor));
        var answer = await Tool.CallAsync(call.Bridge.GetAsync(query, call.CancellationToken));
        return answer?["items"] is JsonArray rows
            ? (rows, answer["nextCursor"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null, answer["total"]?.DeepClone())
            : throw new ToolProblemException("Chmonos の一覧の答えが読めませんでした。");
    }
}

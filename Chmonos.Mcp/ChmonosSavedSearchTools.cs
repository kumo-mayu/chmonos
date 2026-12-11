using System.Text.Json.Nodes;
using Chmonos.Core.Models;

namespace Chmonos.Mcp;

/// <summary>
/// 保存した検索を読む・変える道具（ユーザ判断 2026-12-04「足した書き込みは全部 MCP の道具にも出す」「進めましょう」。docs/spec/mcp-saved-searches.md）。書く種類は API の <c>savedSearches</c>。
/// 消すは改変の削除と同じく、通訳の中で確かめの結果を問い合わせて待つ（<see cref="ChmonosWriteTools.ConfirmedAsync"/>）。
/// 条件（<c>search</c>）は <see cref="SavedSearchShaper"/> で、表示の設定で隠す物を指す条件を印に替えて渡す（読む道具と、足す・名前の変更・フォルダの答え）。
/// 要約 <c>summary</c> と検索文字列 <c>text</c> は渡さない（条件の言い直しなので、伏せた条件が漏れる）。並べ替えの答えは名前・フォルダ・形だけ
/// </summary>
internal static class ChmonosSavedSearchTools
{
    private const string Scope = ApiScopes.Edit;

    public static IReadOnlyList<Tool> All { get; } =
    [
        new("list_saved_searches", "保存した検索の一覧",
            "Chmonos の保存した検索（人が決めた並び）。search は search_items の where と同じ形 { where, textOptions }。"
            + "表示の設定で隠している商品・アバターを指す条件は { \"withheld\": { reason, kind } } の印に替えてあり（数は withheldConditions）、印の入った search は add_saved_search にも search_items にも渡せない。"
            + "保存した検索をそのまま使うなら search_items の where に { \"condition\": { \"kind\": \"savedSearch\", \"values\": [名前] } } を渡す。"
            + "unconverted は式に書けず落とした物（落とした分だけ画面より広い）、inCycle はたどると自分に戻る物（何にも当たらない）。",
            $$"""
            { "type": "object", "properties": {
                "query": { "type": "string", "description": "名前・フォルダに含まれる文字" },
                "offset": { "type": "integer", "minimum": 0, "description": "何件目から返すか（前の答えの nextOffset）" },
                "limit": { "type": "integer", "minimum": 1, "maximum": {{AnswerShaper.ListMaxLimit}}, "description": "返す件数（既定 {{AnswerShaper.ListDefaultLimit}}）" }
            } }
            """, null, ListAsync),

        new("add_saved_search", "保存した検索を足す",
            "Chmonos の保存した検索を足す（一覧の末尾。folder を書くとそのフォルダの最後）。search は API の GET /v1/saved-searches の search と同じ形 { where, textOptions }："
            + "where は search_items の where と同じ式で、検索文字列は先頭の text の葉、条件は and でつなぐ。同じ範囲・日付の種類は or で1つにまとめ、除く物は not で後ろに置く。"
            + "保存すると条件が変わる形は断られ、保存するとなる形が文で返る。表示順は含めない（呼び出しても今の表示順のまま）。同じ名前があれば断る。",
            """
            { "type": "object", "required": ["name"], "properties": {
                "name": { "type": "string", "description": "名前（100文字まで）" },
                "folder": { "type": "string", "description": "入れるフォルダ（省くとフォルダの外）" },
                "view": { "type": "string", "enum": ["card", "list"], "description": "呼び出した時の形（省くと今の形のまま）" },
                "search": { "type": "object", "description": "検索の中身 { where, textOptions }（省くと何も絞らない）" }
            } }
            """, Scope, call =>
            {
                // 読む道具が伏せた印を送り返されたら、API に送る前に断る（印だけ落として保存すると条件が広がる）
                var search = call.Args.Node("search");
                SavedSearchShaper.RejectWithheld(search, "search");
                return WriteAsync(call, HttpMethod.Post, "/v1/saved-searches", new JsonObject
                {
                    ["name"] = Required(call, "name"),
                    ["folder"] = call.Args.String("folder"),
                    ["view"] = call.Args.String("view"),
                    ["search"] = search,
                });
            }),

        new("rename_saved_search", "保存した検索の名前を変える",
            "保存した検索の名前を変える（ほかの保存した検索の条件の名前も付いていく）。今ある名前を指すと断る。",
            """
            { "type": "object", "required": ["name", "new_name"], "properties": {
                "name": { "type": "string", "description": "今の名前" },
                "new_name": { "type": "string", "description": "新しい名前" }
            } }
            """, Scope, call => WriteAsync(call, HttpMethod.Put, "/v1/saved-searches/name",
                new JsonObject { ["name"] = Required(call, "name"), ["newName"] = Required(call, "new_name") })),

        new("move_saved_search_to_folder", "保存した検索をフォルダへ移す",
            "保存した検索をフォルダへ移す（folder を省くとフォルダの外へ。無いフォルダは作る）。",
            """
            { "type": "object", "required": ["name"], "properties": {
                "name": { "type": "string", "description": "保存した検索の名前" },
                "folder": { "type": "string", "description": "移す先のフォルダ（省くとフォルダの外）" }
            } }
            """, Scope, call => WriteAsync(call, HttpMethod.Put, "/v1/saved-searches/folder",
                new JsonObject { ["name"] = Required(call, "name"), ["folder"] = call.Args.String("folder") })),

        new("reorder_saved_searches", "保存した検索を並べ替える",
            "保存した検索の並びを変える（書いた名前を先頭から順に。書かなかった物は後ろに今の順で残る）。答えは並べた後の名前とフォルダ。",
            """
            { "type": "object", "required": ["names"], "properties": {
                "names": { "type": "array", "items": { "type": "string" }, "minItems": 1, "description": "並べる順の名前" }
            } }
            """, Scope, async call =>
            {
                var names = call.Args.Strings("names");
                if (names.Count == 0)
                {
                    throw new ToolArgumentException("names に名前を1つ以上渡してください。");
                }

                var answer = await Tool.CallAsync(call.Bridge.WriteAsync(HttpMethod.Put, "/v1/saved-searches/order",
                    new JsonObject { ["names"] = new JsonArray(names.Select(name => (JsonNode?)JsonValue.Create(name)).ToArray()) }, call.CancellationToken));
                if (answer?["items"] is not JsonArray items)
                {
                    return Done("並べ替えました。");
                }

                return AnswerShaper.Fit(new JsonObject
                {
                    ["items"] = new JsonArray(items.Select(item => (JsonNode?)Short(item)).ToArray()),
                    ["total"] = answer["total"]?.DeepClone(),
                    ["nextCursor"] = answer["nextCursor"]?.DeepClone(),
                });
            }),

        new("delete_saved_searches", "保存した検索を削除する",
            "保存した検索を削除する（200件まで）。ほかの保存した検索が条件に使っていれば、その条件は何にも当たらなくなる。"
            + "元に戻せないので、Chmonos の画面に確認の窓が出て、使う人が［実行］を押した時だけ消す。何件でも窓は1回。"
            + "答えが state: pending なら、同じ依頼を送り直さず、少し後に get_confirm で結果を確認する。",
            """
            { "type": "object", "required": ["names"], "properties": {
                "names": { "type": "array", "items": { "type": "string" }, "minItems": 1, "maxItems": 200, "description": "消す保存した検索の名前（200件まで）" }
            } }
            """, Scope, async call =>
            {
                var names = call.Args.Strings("names");
                if (names.Count == 0)
                {
                    throw new ToolArgumentException("names に名前を1つ以上渡してください。");
                }

                var answer = await Tool.CallAsync(call.Bridge.PostAsync("/v1/saved-searches/delete",
                    new JsonObject { ["names"] = new JsonArray(names.Select(name => (JsonNode?)JsonValue.Create(name)).ToArray()) }, call.CancellationToken));
                return await ChmonosWriteTools.ConfirmedAsync(call, answer, "保存した検索を削除しました。", null);
            }, Destructive: true),
    ];

    private static string Required(ToolCall call, string name)
        => call.Args.String(name) ?? throw new ToolArgumentException($"{name} を渡してください。");

    /// <summary>
    /// 窓の要らない書き込み。答えは書いた1件（search は <see cref="SavedSearchShaper"/> で隠す物を伏せた形）。
    /// 表示の設定は書く前に読む：書いた後に「集めきれない」で断ると、済んだ書き込みを誤りと言い、送り直しが 409 になる
    /// </summary>
    private static async Task<string> WriteAsync(ToolCall call, HttpMethod method, string path, JsonObject body)
    {
        var shaper = await SavedSearchShaper.LoadAsync(call.Bridge, call.CancellationToken);
        var answer = await Tool.CallAsync(call.Bridge.WriteAsync(method, path, body, call.CancellationToken));
        if (answer?["name"] is null)
        {
            return Done("変えました。");
        }

        var shaped = shaper.Shape(answer);
        var reply = new JsonObject { ["state"] = "done", ["savedSearch"] = shaped };
        if (reply.ToJsonString(AnswerShaper.Json).Length > AnswerShaper.MaxAnswerChars)
        {
            SavedSearchShaper.WithholdTooLong(shaped);
        }

        return AnswerShaper.Guard(reply.ToJsonString(AnswerShaper.Json));
    }

    /// <summary>API の一覧を引く頁の上限（1頁 200 件＝API の上限で1万件）。保存した検索は人が1件ずつ作るので、ふつうはずっと少ない。</summary>
    private const int MaxPages = 50;

    private static async Task<string> ListAsync(ToolCall call)
    {
        var shaper = await SavedSearchShaper.LoadAsync(call.Bridge, call.CancellationToken);
        var all = new List<JsonObject>();
        string? cursor = null;
        for (var page = 0; ; page++)
        {
            if (page == MaxPages)
            {
                throw new ToolProblemException("保存した検索が多すぎて読みきれませんでした（1万件まで）。");
            }

            var path = "/v1/saved-searches?limit=200" + (cursor is null ? string.Empty : "&cursor=" + Uri.EscapeDataString(cursor));
            var answer = await Tool.CallAsync(call.Bridge.GetAsync(path, call.CancellationToken));
            if (answer?["items"] is not JsonArray items)
            {
                throw new ToolProblemException("Chmonos の保存した検索の答えが読めませんでした。");
            }

            all.AddRange(items.Select(shaper.Shape));
            var next = answer["nextCursor"] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > 0 ? text : null;
            if (next is null || next == cursor)
            {
                break;
            }

            cursor = next;
        }

        var query = call.Args.String("query");
        var matched = all.Where(entry => query is null
            || new[] { "name", "folder" }.Any(key => entry[key] is JsonValue value && value.TryGetValue<string>(out var text)
                && text.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();
        return Page(matched, call.Args.Int("offset", 0, 0, int.MaxValue), call.Args.Int("limit", AnswerShaper.ListDefaultLimit, 1, AnswerShaper.ListMaxLimit));
    }

    /// <summary>
    /// 通訳の側で区切る（<see cref="AnswerShaper.Page"/> は使わない：入れ子の一覧と長い文字を切るので、条件の値が「…ほか N 件」に化け、送り返すと切った値で保存される）。
    /// 収まらなければ件数を半分にし、1件でも収まらなければその条件を丸ごと伏せる
    /// </summary>
    private static string Page(List<JsonObject> items, int offset, int limit)
    {
        var count = limit;
        while (true)
        {
            var slice = items.Skip(offset).Take(count).Select(item => (JsonObject)item.DeepClone()).ToList();
            var answer = new JsonObject
            {
                ["total"] = items.Count,
                ["offset"] = offset,
                ["returned"] = slice.Count,
                ["nextOffset"] = offset + slice.Count < items.Count ? offset + slice.Count : null,
                ["items"] = new JsonArray(slice.ToArray<JsonNode?>()),
            };
            var text = answer.ToJsonString(AnswerShaper.Json);
            if (text.Length <= AnswerShaper.MaxAnswerChars)
            {
                return text;
            }

            if (count == 1)
            {
                SavedSearchShaper.WithholdTooLong(slice[0]);
                return AnswerShaper.Guard(answer.ToJsonString(AnswerShaper.Json));
            }

            count = Math.Max(1, count / 2);
        }
    }

    private static string Done(string message)
        => AnswerShaper.Fit(new JsonObject { ["state"] = "done", ["message"] = message + "（Chmonos が取り込みの途中なら、一覧に入るのは取り込みの後です）" });

    private static JsonObject Short(JsonNode? item) => new()
    {
        ["name"] = item?["name"]?.DeepClone(),
        ["folder"] = item?["folder"]?.DeepClone(),
        ["view"] = item?["view"]?.DeepClone(),
    };
}

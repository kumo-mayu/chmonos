using System.Text.Json.Nodes;

namespace Chmonos.Mcp;

/// <summary>
/// 保存した検索を変える道具（ユーザ判断 2026-12-04「足した書き込みは全部 MCP の道具にも出す」。docs/spec/mcp.md「保存した検索の道具」）。種類は API の <c>savedSearches</c>。
/// 消すは改変の削除と同じく、通訳の中で確かめの結果を問い合わせて待つ（<see cref="ChmonosWriteTools.ConfirmedAsync"/>）。
/// **答えは名前・フォルダ・形だけ**にし、API の答えの条件（<c>search</c>）と要約は渡さない：保存した検索の条件には非表示にした商品のアバターの ID・名前が入り得るが、
/// 条件を開いて表示の設定で落とす決まりはまだ無い（読む道具も無い）。足す道具は AI が書いた条件なので、返さなくても困らない
/// </summary>
internal static class ChmonosSavedSearchTools
{
    private const string Scope = "savedSearches";

    public static IReadOnlyList<Tool> All { get; } =
    [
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
            """, Scope, call => WriteAsync(call, HttpMethod.Post, "/v1/saved-searches", new JsonObject
            {
                ["name"] = Required(call, "name"),
                ["folder"] = call.Args.String("folder"),
                ["view"] = call.Args.String("view"),
                ["search"] = call.Args.Node("search"),
            })),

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
            + "答えが state: pending なら、同じ依頼を送り直さず、少し後に get_confirm で結果を確かめる。",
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

    /// <summary>窓の要らない書き込み。答えは書いた1件の名前・フォルダ・形だけ（条件と要約は渡さない。型の説明を見る）。</summary>
    private static async Task<string> WriteAsync(ToolCall call, HttpMethod method, string path, JsonObject body)
    {
        var answer = await Tool.CallAsync(call.Bridge.WriteAsync(method, path, body, call.CancellationToken));
        return answer?["name"] is not null
            ? AnswerShaper.Fit(new JsonObject { ["state"] = "done", ["savedSearch"] = Short(answer) })
            : Done("変えました。");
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

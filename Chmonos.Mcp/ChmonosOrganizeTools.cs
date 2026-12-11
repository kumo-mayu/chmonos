using System.Text.Json.Nodes;
using Chmonos.Core.Models;

namespace Chmonos.Mcp;

/// <summary>
/// ユーザータグと属性を整理する道具（ユーザ判断 2026-12-04「足した書き込みは全部 MCP の道具にも出す」。docs/spec/mcp.md「整理の道具」）。種類は API の <c>organize</c>。
/// AI が表記揺れを何十件もまとめて直す使い方を考え、まとめる・消す・入れ子は1回の呼び出しに何件でも入れる（窓は1回）。
/// 窓の要る道具は改変の削除と同じく、通訳の中で確かめの結果を問い合わせて待つ（<see cref="ChmonosWriteTools.ConfirmedAsync"/>）。
/// 分類の名前は商品ごとの物ではないので、表示の設定で隠す物は無い（読む道具 list_classifications も隠さない）
/// </summary>
internal static class ChmonosOrganizeTools
{
    private const string Scope = ApiScopes.Organize;

    private const string NameTaken = "今ある名前を指すと断る（まとめない。まとめるときは merge_ の道具を使う）。";

    private const string ConfirmNote = "元に戻せないので、Chmonos の画面に確認の窓が出て、使う人が［実行］を押した時だけ変える。何件でも窓は1回。"
        + "答えが state: pending なら、同じ依頼を送り直さず、少し後に get_confirm で結果を確認する。";

    public static IReadOnlyList<Tool> All { get; } =
    [
        new("rename_user_tag", "ユーザータグの名前を変える",
            "ユーザータグの名前を変える（sub を書くと小分類）。付けた商品と保存した検索も付いていく。" + NameTaken + "答えは変えた後のユーザータグの一覧。",
            """
            { "type": "object", "required": ["top", "new_name"], "properties": {
                "top": { "type": "string", "description": "大分類の今の名前" },
                "sub": { "type": "string", "description": "小分類の今の名前（大分類の名前を変えるときは省く）" },
                "new_name": { "type": "string", "description": "新しい名前" }
            } }
            """, Scope, call => WriteAsync(call, HttpMethod.Put, "/v1/user-tags/name",
                new JsonObject { ["top"] = Required(call, "top"), ["sub"] = call.Args.String("sub"), ["newName"] = Required(call, "new_name") })),

        new("merge_user_tags", "ユーザータグをまとめる",
            "表記揺れなどのユーザータグを、別の今あるユーザータグへまとめる（付けた商品と保存した検索も寄せ先の名前になる）。sub を書くと、同じ大分類の小分類 sub を小分類 into へ。" + ConfirmNote,
            """
            { "type": "object", "required": ["merges"], "properties": {
                "merges": { "type": "array", "minItems": 1, "maxItems": 200, "description": "まとめる組（200件まで）", "items": {
                    "type": "object", "required": ["top", "into"], "properties": {
                        "top": { "type": "string", "description": "まとめる大分類（sub を書くときはその小分類の大分類）" },
                        "sub": { "type": "string", "description": "まとめる小分類" },
                        "into": { "type": "string", "description": "寄せ先の大分類（sub を書いたときは同じ大分類の小分類）" }
                    } } }
            } }
            """, Scope, call => ConfirmedAsync(call, "/v1/user-tags/merge", "merges", "ユーザータグをまとめました。"), Destructive: true),

        new("delete_user_tags", "ユーザータグを削除する",
            "ユーザータグを削除する（付けていた商品からも外れる。sub を省くと大分類ごと）。" + ConfirmNote,
            """
            { "type": "object", "required": ["tags"], "properties": {
                "tags": { "type": "array", "minItems": 1, "maxItems": 200, "description": "消すユーザータグ（200件まで）", "items": {
                    "type": "object", "required": ["top"], "properties": {
                        "top": { "type": "string", "description": "大分類" },
                        "sub": { "type": "string", "description": "小分類（省くと大分類ごと）" }
                    } } }
            } }
            """, Scope, call => ConfirmedAsync(call, "/v1/user-tags/delete", "tags", "ユーザータグを削除しました。"), Destructive: true),

        new("move_user_tag_sub", "小分類を別の大分類へ移す",
            "小分類を別の大分類へ移す（付けた商品も付いていく）。移し先に同じ名前の小分類があれば断る。",
            """
            { "type": "object", "required": ["top", "sub", "to_top"], "properties": {
                "top": { "type": "string", "description": "今の大分類" },
                "sub": { "type": "string", "description": "移す小分類" },
                "to_top": { "type": "string", "description": "移し先の大分類" },
                "drop_empty_source_top": { "type": "boolean", "description": "小分類が無くなった元の大分類を商品から外すか（省くと外さない）" }
            } }
            """, Scope, call => WriteAsync(call, HttpMethod.Post, "/v1/user-tags/move", new JsonObject
            {
                ["top"] = Required(call, "top"), ["sub"] = Required(call, "sub"), ["toTop"] = Required(call, "to_top"),
                ["dropEmptySourceTop"] = call.Args.Bool("drop_empty_source_top"),
            })),

        new("nest_user_tags", "大分類を別の大分類の小分類にする",
            "小分類を持たない大分類を、別の大分類の小分類にする（付けた商品は「入れ先＋小分類」になる）。" + ConfirmNote,
            """
            { "type": "object", "required": ["nests"], "properties": {
                "nests": { "type": "array", "minItems": 1, "maxItems": 200, "description": "入れる組（200件まで）", "items": {
                    "type": "object", "required": ["top", "into"], "properties": {
                        "top": { "type": "string", "description": "小分類にする大分類" },
                        "into": { "type": "string", "description": "入れ先の大分類" }
                    } } }
            } }
            """, Scope, call => ConfirmedAsync(call, "/v1/user-tags/nest", "nests", "大分類を小分類にしました。"), Destructive: true),

        new("set_user_tag_memo", "ユーザータグのメモを書く",
            "ユーザータグのメモを書く（sub を書くと小分類。空で消す）。",
            """
            { "type": "object", "required": ["top", "memo"], "properties": {
                "top": { "type": "string", "description": "大分類" },
                "sub": { "type": "string", "description": "小分類" },
                "memo": { "type": "string", "description": "メモ（空で消す）" }
            } }
            """, Scope, call => WriteAsync(call, HttpMethod.Put, "/v1/user-tags/memo",
                new JsonObject { ["top"] = Required(call, "top"), ["sub"] = call.Args.String("sub"), ["memo"] = call.Args.String("memo") })),

        new("reorder_user_tags", "ユーザータグを並べ替える",
            "ユーザータグの並びを変える（top を書くとその小分類。書かなかった名前は後ろに今の順で残る）。",
            """
            { "type": "object", "required": ["names"], "properties": {
                "top": { "type": "string", "description": "小分類を並べるときの大分類" },
                "names": { "type": "array", "items": { "type": "string" }, "minItems": 1, "description": "並べる順の名前" }
            } }
            """, Scope, call => WriteAsync(call, HttpMethod.Put, "/v1/user-tags/order",
                new JsonObject { ["top"] = call.Args.String("top"), ["names"] = Names(call, "names") })),

        new("rename_attribute", "属性の名前を変える",
            "属性の名前を変える（付けた商品・保存した検索も付いていく）。" + NameTaken + "答えは変えた後の属性の一覧。",
            """
            { "type": "object", "required": ["name", "new_name"], "properties": {
                "name": { "type": "string", "description": "今の名前" },
                "new_name": { "type": "string", "description": "新しい名前" }
            } }
            """, Scope, call => WriteAsync(call, HttpMethod.Put, "/v1/attributes/name",
                new JsonObject { ["name"] = Required(call, "name"), ["newName"] = Required(call, "new_name") })),

        new("merge_attributes", "属性をまとめる",
            "属性を別の今ある属性へまとめる。両方に値がある商品は keep の側の値を残す（target：寄せ先〔省いたとき〕・source：寄せ元）。" + ConfirmNote,
            """
            { "type": "object", "required": ["merges"], "properties": {
                "merges": { "type": "array", "minItems": 1, "maxItems": 200, "description": "まとめる組（200件まで）", "items": {
                    "type": "object", "required": ["name", "into"], "properties": {
                        "name": { "type": "string", "description": "まとめる属性" },
                        "into": { "type": "string", "description": "寄せ先の属性" },
                        "keep": { "type": "string", "enum": ["target", "source"], "description": "両方に値がある商品で残す側" }
                    } } }
            } }
            """, Scope, call => ConfirmedAsync(call, "/v1/attributes/merge", "merges", "属性をまとめました。"), Destructive: true),

        new("delete_attributes", "属性を削除する",
            "属性を削除する（付けていた商品からも値が外れる）。" + ConfirmNote,
            """
            { "type": "object", "required": ["names"], "properties": {
                "names": { "type": "array", "items": { "type": "string" }, "minItems": 1, "maxItems": 200, "description": "消す属性の名前（200件まで）" }
            } }
            """, Scope, call => ConfirmedAsync(call, "/v1/attributes/delete", "names", "属性を削除しました。"), Destructive: true),

        new("set_attribute_memo", "属性のメモを書く",
            "属性のメモを書く（空で消す）。",
            """
            { "type": "object", "required": ["name", "memo"], "properties": {
                "name": { "type": "string", "description": "属性の名前" },
                "memo": { "type": "string", "description": "メモ（空で消す）" }
            } }
            """, Scope, call => WriteAsync(call, HttpMethod.Put, "/v1/attributes/memo",
                new JsonObject { ["name"] = Required(call, "name"), ["memo"] = call.Args.String("memo") })),

        new("set_attribute_default", "最初から並べる属性を決める",
            "Chmonos の編集画面で最初から並べる属性かを決める。",
            """
            { "type": "object", "required": ["name", "is_default"], "properties": {
                "name": { "type": "string", "description": "属性の名前" },
                "is_default": { "type": "boolean", "description": "最初から並べるなら true" }
            } }
            """, Scope, call => WriteAsync(call, HttpMethod.Put, "/v1/attributes/default", new JsonObject
            {
                ["name"] = Required(call, "name"),
                ["isDefault"] = call.Args.Bool("is_default") ?? throw new ToolArgumentException("is_default に true か false を渡してください。"),
            })),

        new("reorder_attributes", "属性を並べ替える",
            "属性の並びを変える（書かなかった名前は後ろに今の順で残る）。",
            """
            { "type": "object", "required": ["names"], "properties": {
                "names": { "type": "array", "items": { "type": "string" }, "minItems": 1, "description": "並べる順の名前" }
            } }
            """, Scope, call => WriteAsync(call, HttpMethod.Put, "/v1/attributes/order", new JsonObject { ["names"] = Names(call, "names") })),
    ];

    private static string Required(ToolCall call, string name)
        => call.Args.String(name) ?? throw new ToolArgumentException($"{name} を渡してください。");

    private static JsonArray Names(ToolCall call, string name)
    {
        var names = call.Args.Strings(name);
        return names.Count == 0
            ? throw new ToolArgumentException($"{name} に名前を1つ以上渡してください。")
            : new JsonArray(names.Select(entry => (JsonNode?)JsonValue.Create(entry)).ToArray());
    }

    /// <summary>窓の要らない書き込み。答えは書いた後の一覧（大きければ AnswerShaper が切る）。</summary>
    private static async Task<string> WriteAsync(ToolCall call, HttpMethod method, string path, JsonObject body)
        => AnswerShaper.Fit(await Tool.CallAsync(call.Bridge.WriteAsync(method, path, body, call.CancellationToken)));

    /// <summary>
    /// 元に戻せない書き込み。組の配列は道具の引数をそのまま API へ渡す（名前の綴りは AI が書いた物。API が本文の形と今の記録を確かめ、窓の行は保存先の記録から作る）
    /// </summary>
    private static async Task<string> ConfirmedAsync(ToolCall call, string path, string field, string doneMessage)
    {
        if (call.Args.Node(field) is not JsonArray entries || entries.Count == 0)
        {
            throw new ToolArgumentException($"{field} を1つ以上渡してください。");
        }

        var answer = await Tool.CallAsync(call.Bridge.PostAsync(path, new JsonObject { [field] = entries }, call.CancellationToken));
        return await ChmonosWriteTools.ConfirmedAsync(call, answer, doneMessage, null);
    }
}

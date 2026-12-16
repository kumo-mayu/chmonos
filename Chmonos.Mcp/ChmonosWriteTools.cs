using System.Text.Json.Nodes;
using Chmonos.Core.Models;

namespace Chmonos.Mcp;

/// <summary>
/// 改変を変える道具（docs/spec/mcp.md「書き込みの道具」）。種類は API の <c>modifications</c>。
/// 元に戻せない物（削除・写真を外す）は、API が Chmonos の画面に確かめの窓を出して 202 と確かめの ID で答えるので、通訳の中で結果を問い合わせ直し、
/// AI からは1回の呼び出しで結果が返る形にする。待ちきれなければ「まだ待っている」と ID を返し、<c>get_confirm</c> で問い合わせ直してもらう。
/// 表示の設定で隠したアバターの改変は、読むときと同じく答えない・変えない
/// </summary>
internal static class ChmonosWriteTools
{
    private const string Scope = ApiScopes.Organize;

    /// <summary>写真1枚の上限（API の上限と同じ 20MB。読む前に断り、大きなファイルをメモリへ読まない）。</summary>
    private const long MaxImageBytes = 20 * 1024 * 1024;

    /// <summary>1回で消せる改変の数（API と同じ）。</summary>
    private const int MaxBatch = 200;

    /// <summary>
    /// 確かめの状態（API の <c>ConfirmStates</c> と同じ語。通訳は API に話すだけで Query の部品を参照しないので、語だけ写す）
    /// </summary>
    private static class ConfirmStates
    {
        public const string Pending = "pending";
        public const string Running = "running";
        public const string Done = "done";
        public const string Denied = "denied";
    }

    public static IReadOnlyList<Tool> All { get; } =
    [
        new("rename_modification", "改変の名前を変える",
            "改変の名前を変える。同じアバターに同じ名前の改変があれば断る。答えは変えた後の改変。",
            """
            { "type": "object", "required": ["id", "name"], "properties": {
                "id": { "type": "string", "description": "改変の ID（list_modifications の id）" },
                "name": { "type": "string", "description": "新しい名前" }
            } }
            """, Scope, RenameAsync),

        new("duplicate_modification", "改変を複製する",
            "改変を複製する（使った商品・メモ・Unity プロジェクトを写す。外した行・blueprint ID・写真は写さない）。答えは新しい改変。",
            """
            { "type": "object", "required": ["id"], "properties": {
                "id": { "type": "string", "description": "複製元の改変の ID" },
                "name": { "type": "string", "description": "新しい改変の名前（省くと「〇〇のコピー」）" },
                "avatar_id": { "type": "string", "description": "新しい改変のアバターの ID（省くと複製元と同じ）" }
            } }
            """, Scope, DuplicateAsync),

        new("delete_modifications", "改変を削除する",
            "改変を削除する（貼った写真も消え、元に戻せない）。Chmonos の画面に確認の窓が出て、使う人が［実行］を押した時だけ消す。何件でも窓は1回。"
            + "答えが state: pending なら、使う人がまだ答えていない：同じ依頼を送り直さず、少し後に get_confirm で結果を確認する。",
            """
            { "type": "object", "required": ["ids"], "properties": {
                "ids": { "type": "array", "items": { "type": "string" }, "minItems": 1, "maxItems": 200, "description": "消す改変の ID（200件まで）" }
            } }
            """, Scope, DeleteAsync, Destructive: true),

        new("add_modification_image", "改変に写真を足す",
            "改変に写真を足す（末尾に付く）。path は手元の画像ファイル（PNG・JPEG・WebP など、20MB まで）の完全なパス。答えは足した後の改変（imageNames に写真の名前）。",
            """
            { "type": "object", "required": ["id", "path"], "properties": {
                "id": { "type": "string", "description": "改変の ID" },
                "path": { "type": "string", "description": "画像ファイルの完全なパス" }
            } }
            """, Scope, AddImageAsync),

        new("remove_modification_images", "改変の写真を外す",
            "改変の写真を外す（ファイルも消え、元に戻せない）。names は写真の名前（list_modifications に id を渡した答えの imageNames）。"
            + "Chmonos の画面に確認の窓が出て、使う人が［実行］を押した時だけ外す。答えが state: pending なら、送り直さず get_confirm で確認する。",
            """
            { "type": "object", "required": ["id", "names"], "properties": {
                "id": { "type": "string", "description": "改変の ID" },
                "names": { "type": "array", "items": { "type": "string" }, "minItems": 1, "maxItems": 200, "description": "外す写真の名前" }
            } }
            """, Scope, RemoveImagesAsync, Destructive: true),

        new("move_modification_image", "改変の写真を動かす",
            "改変の写真の並びを動かす（delta：前へは負、後ろへは正。端で止まる）。",
            """
            { "type": "object", "required": ["id", "name", "delta"], "properties": {
                "id": { "type": "string", "description": "改変の ID" },
                "name": { "type": "string", "description": "動かす写真の名前（imageNames）" },
                "delta": { "type": "integer", "minimum": -200, "maximum": 200, "description": "動かす数（前へは負、後ろへは正）" }
            } }
            """, Scope, MoveImageAsync),

        new("get_confirm", "確認の結果",
            "元に戻せない変更の道具（delete_modifications・remove_modification_images・merge_user_tags など）が state: pending で返した確認の結果を確認する（使う人が答えるまで少し待つ）。"
            + "同じ依頼を送り直すと窓がもう1つ出るので、送り直さずにこれを使う。",
            """
            { "type": "object", "required": ["confirm_id"], "properties": {
                "confirm_id": { "type": "string", "description": "前の答えの confirmId" }
            } }
            """, null, ConfirmAsync),
    ];

    // ---- 道具の中身 ----

    private static string PathOf(string id) => "/v1/modifications/" + Uri.EscapeDataString(id);

    private static string Required(ToolCall call, string name)
        => call.Args.String(name) ?? throw new ToolArgumentException($"{name} を渡してください。");

    private static async Task<string> RenameAsync(ToolCall call)
    {
        var id = Required(call, "id");
        var name = Required(call, "name");
        var visibility = await VisibleAsync(call, [id]);
        var answer = await Tool.CallAsync(call.Bridge.WriteAsync(HttpMethod.Put, PathOf(id) + "/name", new JsonObject { ["name"] = name }, call.CancellationToken));
        return ModificationAnswer(visibility, answer);
    }

    private static async Task<string> DuplicateAsync(ToolCall call)
    {
        var id = Required(call, "id");
        var avatar = call.Args.String("avatar_id");
        var visibility = await VisibleAsync(call, [id]);
        if (visibility.IsHidden(avatar is null ? null : JsonValue.Create(avatar)))
        {
            throw new ToolProblemException("このアバターは、Chmonos の表示の設定で隠している商品なので使えません。");
        }

        var body = new JsonObject { ["name"] = call.Args.String("name"), ["avatarId"] = avatar };
        var answer = await Tool.CallAsync(call.Bridge.PostAsync(PathOf(id) + "/duplicate", body, call.CancellationToken));
        return ModificationAnswer(visibility, answer);
    }

    private static async Task<string> DeleteAsync(ToolCall call)
    {
        var ids = call.Args.Strings("ids");
        if (ids.Count == 0)
        {
            throw new ToolArgumentException("ids に消す改変の ID を1つ以上渡してください。");
        }

        if (ids.Count > MaxBatch)
        {
            throw new ToolArgumentException($"ids は {MaxBatch} 件までです。");
        }

        await VisibleAsync(call, ids);
        var body = new JsonObject { ["ids"] = new JsonArray(ids.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray()) };
        var answer = await Tool.CallAsync(call.Bridge.PostAsync("/v1/modifications/delete", body, call.CancellationToken));
        return await ConfirmedAsync(call, answer, $"{ids.Count} 件の改変を削除しました。", null);
    }

    private static async Task<string> AddImageAsync(ToolCall call)
    {
        var id = Required(call, "id");
        var path = Required(call, "path");
        if (!Path.IsPathFullyQualified(path))
        {
            throw new ToolArgumentException("path は画像ファイルの完全なパス（C:\\… など）で渡してください。");
        }

        if (Tool.IsNetworkOrDevicePath(path))
        {
            throw new ToolArgumentException("path はこの PC のドライブにある画像ファイル（C:\\… など）にしてください。ネットワークの場所は読みません。");
        }

        // 画像でないファイル（鍵や設定など）を読んで送らない。拡張子の線は画面へのドロップと同じ
        if (!Core.Services.DropRouting.LooksLikeImage(path))
        {
            throw new ToolArgumentException("path は画像ファイル（png・jpg・webp・gif・bmp）にしてください。");
        }

        var visibility = await VisibleAsync(call, [id]);

        // 通訳の中で読む（API はバイトで受ける。パスで受けると、どのソフトにも使う人のファイルを Chmonos に読ませる口になる。
        // 通訳は使う人の権限で動く手元のプロセスなので、ここで読んでも読めるファイルは変わらない。docs/spec/local-api-organize.md）
        byte[] bytes;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                throw new ToolProblemException("そのパスにファイルがありません。");
            }

            if (file.Length > MaxImageBytes)
            {
                throw new ToolProblemException("画像は 20MB までです。");
            }

            bytes = await File.ReadAllBytesAsync(path, call.CancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ToolProblemException("画像ファイルを読めませんでした（ほかのアプリが開いている・読む権限が無いなど）。");
        }

        if (bytes.Length == 0)
        {
            throw new ToolProblemException("画像ファイルが空です。");
        }

        var answer = await Tool.CallAsync(call.Bridge.WriteBytesAsync(HttpMethod.Post, PathOf(id) + "/images", bytes, "application/octet-stream", call.CancellationToken));
        return ModificationAnswer(visibility, answer);
    }

    private static async Task<string> RemoveImagesAsync(ToolCall call)
    {
        var id = Required(call, "id");
        var names = call.Args.Strings("names");
        if (names.Count == 0)
        {
            throw new ToolArgumentException("names に外す写真の名前を1つ以上渡してください。");
        }

        var visibility = await VisibleAsync(call, [id]);
        var answer = await Tool.CallAsync(call.Bridge.PostAsync(PathOf(id) + "/images/remove", new JsonObject
        {
            ["names"] = new JsonArray(names.Select(name => (JsonNode?)JsonValue.Create(name)).ToArray()),
        }, call.CancellationToken));
        return await ConfirmedAsync(call, answer, $"写真 {names.Count} 枚を外しました。", visibility);
    }

    private static async Task<string> MoveImageAsync(ToolCall call)
    {
        var id = Required(call, "id");
        var name = Required(call, "name");
        var delta = call.Args.Int("delta", 0, -200, 200);
        if (delta == 0)
        {
            throw new ToolArgumentException("delta に動かす数（前へは負、後ろへは正）を渡してください。");
        }

        var visibility = await VisibleAsync(call, [id]);
        var answer = await Tool.CallAsync(call.Bridge.PostAsync(PathOf(id) + "/images/move", new JsonObject { ["name"] = name, ["delta"] = delta }, call.CancellationToken));
        return ModificationAnswer(visibility, answer);
    }

    private static async Task<string> ConfirmAsync(ToolCall call)
    {
        var id = Required(call, "confirm_id");
        var status = await Tool.CallAsync(call.Bridge.GetAsync($"/v1/confirms/{Uri.EscapeDataString(id)}", call.CancellationToken));
        return await ConfirmedAsync(call, status, "確認の窓で［実行］が押され、変えました。", null);
    }

    // ---- 共通 ----

    /// <summary>
    /// 改変が表示の設定で隠したアバターの物なら断る（読むときと同じ。改変の名前もアバターの名前を含むことが多く、変えた後の答えで名前が出る）。
    /// 無い改変は API に任せる（404 の文をそのまま返す）
    /// </summary>
    private static async Task<Visibility> VisibleAsync(ToolCall call, IReadOnlyList<string> ids)
    {
        var visibility = await Visibility.LoadAsync(call.Bridge, call.CancellationToken);
        if (visibility.HiddenIds.Count == 0)
        {
            return visibility;
        }

        var all = await Tool.CallAsync(call.Bridge.GetAsync("/v1/modifications", call.CancellationToken)) as JsonArray ?? [];
        var wanted = ids.ToHashSet(StringComparer.Ordinal);
        if (all.Any(modification => modification?["id"]?.GetValue<string>() is { } id && wanted.Contains(id) && visibility.IsHidden(modification["avatarId"])))
        {
            throw new ToolProblemException("アバターを Chmonos の表示の設定で隠している改変なので、変えません。");
        }

        return visibility;
    }

    /// <summary>
    /// 改変1件を AI に返す形にする（隠す物を落とす。写真は場所を落として名前だけ imageNames に）。読む道具（list_modifications の id）と変える道具で同じ形にする
    /// </summary>
    internal static string ModificationAnswer(Visibility visibility, JsonNode? modification)
    {
        if (modification is not JsonObject obj)
        {
            return AnswerShaper.Fit(modification);
        }

        // 写真の名前は外す・動かすのに要る（images は絵の場所なので答えから落ちる。AnswerShaper）
        if (obj["images"] is JsonArray images)
        {
            obj["imageNames"] = new JsonArray(images.Select(image => (JsonNode?)JsonValue.Create(image?["name"]?.GetValue<string>())).ToArray());
        }

        var hidden = visibility.Scrub(obj);
        if (hidden > 0)
        {
            obj["omittedByDisplaySettings"] = hidden;
        }

        return AnswerShaper.Fit(obj);
    }

    /// <summary>
    /// 元に戻せない書き込みの答えを読む。信頼したソフトなら API がその場で行って答える（204 は本文なし・写真を外すは改変）。
    /// 確かめの控え（confirmId）なら、終わるまで問い合わせ直す（<see cref="ChmonosBridge.ConfirmWait"/> まで）。
    /// </summary>
    internal static async Task<string> ConfirmedAsync(ToolCall call, JsonNode? answer, string doneMessage, Visibility? visibility)
    {
        if (answer?["confirmId"]?.GetValue<string>() is not { } confirmId)
        {
            // 信頼したソフトで、その場で行った
            if (answer?["busy"] is not null)
            {
                return AnswerShaper.Fit(new JsonObject { ["state"] = "done", ["message"] = doneMessage + "（Chmonos が取り込みの途中なので、答えに入るのは取り込みの後です）" });
            }

            return visibility is not null && answer is JsonObject
                ? ModificationAnswer(visibility, answer)
                : AnswerShaper.Fit(new JsonObject { ["state"] = "done", ["message"] = doneMessage });
        }

        // 1回の問い合わせの待ちは API の上限（30秒）まで、通訳の時間切れ（45秒）の中に収める
        var started = DateTimeOffset.UtcNow;
        var status = answer;
        while (status?["state"]?.GetValue<string>() is ConfirmStates.Pending or ConfirmStates.Running)
        {
            var left = call.Bridge.ConfirmWait - (DateTimeOffset.UtcNow - started);
            if (left <= TimeSpan.Zero)
            {
                break;
            }

            var seconds = (int)Math.Clamp(Math.Ceiling(left.TotalSeconds), 1, 30);
            status = await Tool.CallAsync(call.Bridge.GetAsync($"/v1/confirms/{Uri.EscapeDataString(confirmId)}?wait={seconds}", call.CancellationToken));
        }

        var state = status?["state"]?.GetValue<string>();
        switch (state)
        {
            case ConfirmStates.Done:
                return AnswerShaper.Fit(new JsonObject { ["state"] = ConfirmStates.Done, ["message"] = doneMessage });
            case ConfirmStates.Pending or ConfirmStates.Running:
                return AnswerShaper.Fit(new JsonObject
                {
                    ["state"] = state,
                    ["confirmId"] = confirmId,
                    ["message"] = state == ConfirmStates.Pending
                        ? "Chmonos の画面に確認の窓を出し、使う人が答えるのを待っています。同じ依頼を送り直さず、少し後に get_confirm に confirm_id を渡して結果を確認してください。"
                        : "使う人が［実行］を押し、変えている途中です。少し後に get_confirm で結果を確認してください。",
                });
            case ConfirmStates.Denied:
                throw new ToolProblemException("使う人が Chmonos の確認の窓で［キャンセル］を押したので、何も変えていません。");
            default:
                throw new ToolProblemException(
                    $"変えられませんでした（{status?["code"]?.GetValue<string>() ?? state}）：{status?["detail"]?.GetValue<string>() ?? "理由は書かれていませんでした。"}");
        }
    }
}

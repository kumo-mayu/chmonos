using System.Text.Json.Nodes;
using Chmonos.Core.Models;

namespace Chmonos.Mcp;

/// <summary>
/// 統計を読む道具と、アバターの登録簿・共通素体・ショップのメモ・ファイルのバリエーションを書く道具（docs/spec/mcp-registry.md）。
/// 書き込みの道具は API の書き込みの種類（<see cref="Tool.WriteScope"/>）を持ち、許しを求めるときにその種類も求める。
/// 表示の設定で隠す商品（非表示・隠す R-18）は、読む道具と同じく答えに出さず、書き込みでも名指しさせない（隠した物を AI が触れないように）
/// </summary>
internal static partial class ChmonosTools
{
    /// <summary>素体の画像として読むファイルの上限（API の上限と同じ 20MB。超えるファイルは読まずに断る）。</summary>
    private const long MaxImageFileBytes = 20 * 1024 * 1024;

    /// <summary>
    /// 足した道具。<see cref="All"/> から読むので、静的な欄の初期化の順（別のファイルの部分クラスでは決まらない）に頼らないよう、呼ぶたびに作る
    /// </summary>
    private static IEnumerable<Tool> RegistryTools =>
    [
        new("get_stats", "統計",
            "Chmonos の統計（画面の「統計」と同じ数え方。持っている商品＝ファイルかフォルダのある商品を数える）。part で返す部分を選ぶ："
            + "overview（件数・支出とディスクの合計・積み残し）・spending（月と年・ショップ・カテゴリ・タグごとの支出）・disk（ディスクの使用量・重複しているファイル・重い商品）・"
            + "counts（カテゴリ・タグ・アバターごとの件数）・attributes（属性の分布と相関）。記録の値から数え、ファイルを読み直さない。",
            """
            { "type": "object", "properties": {
                "part": { "type": "string", "enum": ["overview", "spending", "disk", "counts", "attributes"], "description": "返す部分（既定 overview）" }
            } }
            """, null, StatsAsync),

        new("update_avatar", "アバターを直す",
            "登録簿のアバター1体の名前・別名・持っているか・メモを書き換える。渡した項目だけを変える。name を空文字にすると自動の名前に戻る。"
            + "memo を空文字にするとメモを消す。owned は手で「持っている」にするか（本体のファイルがあれば外しても持っている）。",
            """
            { "type": "object", "required": ["id"], "properties": {
                "id": { "type": "string", "description": "アバターの ID（list_avatars の id）" },
                "name": { "type": "string", "description": "表示する名前（空文字で自動の名前に戻す）" },
                "add_aliases": { "type": "array", "items": { "type": "string" }, "maxItems": 20, "description": "足す別名（2字以上）" },
                "remove_aliases": { "type": "array", "items": { "type": "string" }, "maxItems": 20, "description": "外す別名" },
                "owned": { "type": "boolean", "description": "手で「持っている」にする（true）・外す（false）" },
                "memo": { "type": "string", "description": "メモ（空文字で消す）" }
            } }
            """, ApiScopes.Edit, UpdateAvatarAsync),

        new("set_avatar_base", "アバターの共通素体",
            "アバターを共通素体に入れる（action: set。一覧にある素体だけ）か、外す（action: remove。名前から推して入っていた物も外れる）。素体を新しく作るのは edit_avatar_base。",
            """
            { "type": "object", "required": ["avatar_id", "base_name", "action"], "properties": {
                "avatar_id": { "type": "string", "description": "アバターの ID" },
                "base_name": { "type": "string", "description": "共通素体の名前（list_avatar_bases の name）" },
                "action": { "type": "string", "enum": ["set", "remove"] }
            } }
            """, ApiScopes.Edit, SetAvatarBaseAsync),

        new("edit_avatar_base", "共通素体を足す・名前を変える・画像を付ける",
            "共通素体を足す（action: add）・名前を変える（action: rename。new_name が既にある素体の名前なら断る。1つにまとめるのは Chmonos の画面で）・"
            + "画像を付ける（action: set_image。image_path はこの PC の画像ファイルの完全なパス。前の画像と差し替える）。素体を消す道具は無い。",
            """
            { "type": "object", "required": ["action", "name"], "properties": {
                "action": { "type": "string", "enum": ["add", "rename", "set_image"] },
                "name": { "type": "string", "description": "共通素体の名前（add では足す名前）" },
                "new_name": { "type": "string", "description": "rename の新しい名前" },
                "image_path": { "type": "string", "description": "set_image の画像ファイル（png・jpg・webp・gif。20MB まで）の完全なパス" }
            } }
            """, ApiScopes.Edit, EditAvatarBaseAsync),

        new("set_shop_memo", "ショップのメモ",
            "ショップのメモを書く（空文字で消す。星は変えない）。shop は list_classifications の shops の key。",
            """
            { "type": "object", "required": ["shop", "memo"], "properties": {
                "shop": { "type": "string", "description": "ショップの key" },
                "memo": { "type": "string", "description": "メモ（空文字で消す）" }
            } }
            """, ApiScopes.Edit, ShopMemoAsync),

        new("set_file_variations", "ファイルのバリエーション",
            "商品の手元のファイルが、どのバリエーション（BOOTH の種類）の物かを付け直す。variations はファイルのハッシュ → バリエーション ID（外すなら null）。"
            + "ハッシュとバリエーション ID は get_item の files・variations で調べる。名指ししなかったファイルは今のまま。推して決めず、分かった物だけ渡す。",
            """
            { "type": "object", "required": ["item_id", "variations"], "properties": {
                "item_id": { "type": "string", "description": "商品の ID" },
                "variations": { "type": "object", "additionalProperties": { "type": ["integer", "null"] }, "description": "例：{\"<ファイルのハッシュ>\": 12345}" }
            } }
            """, ApiScopes.Edit, FileVariationsAsync),
    ];

    private static async Task<string> StatsAsync(ToolCall call)
    {
        var part = call.Args.String("part") ?? "overview";
        if (part is not ("overview" or "spending" or "disk" or "counts" or "attributes"))
        {
            throw new ToolArgumentException("part は overview・spending・disk・counts・attributes のどれかで渡してください。");
        }

        // 表示の設定に従う：非表示と、隠す設定の R-18 は集計から外す（名前の出る行に隠した商品が出ないように。「AI に見せる」を許した分は含める）。
        // 外した後も、商品やアバターを名指しする行は念のため落とす（アバターの行は登録簿の名前で、隠した商品のアバターもあり得る）
        var visibility = await Visibility.LoadAsync(call.Bridge, call.CancellationToken);
        var stats = await Tool.CallAsync(call.Bridge.GetAsync(
            $"/v1/stats?includeHidden={(visibility.ShowHidden ? "true" : "false")}&includeAdult={(visibility.ShowAdult ? "true" : "false")}", call.CancellationToken)) as JsonObject
            ?? throw new ToolProblemException("Chmonos の統計を読めませんでした。");
        var omitted = visibility.Scrub(stats);

        JsonObject answer;
        if (part == "overview")
        {
            // 一覧を除いた数だけ（長い一覧は部分を選んで引く）
            answer = new JsonObject
            {
                ["ownedCount"] = stats["ownedCount"]?.DeepClone(),
                ["knownCount"] = stats["knownCount"]?.DeepClone(),
                ["spending"] = ScalarsOf(stats["spending"]),
                ["disk"] = ScalarsOf(stats["disk"]),
                ["backlog"] = stats["backlog"]?.DeepClone(),
                ["note"] = (visibility.ShowHidden, visibility.ShowAdult) switch
                {
                    (false, false) => "非表示の商品と、表示の設定で隠している R-18 は数えていません。",
                    (false, true) => "非表示の商品は数えていません。",
                    (true, false) => "表示の設定で隠している R-18 は数えていません。",
                    _ => null,
                },
            };
        }
        else
        {
            answer = new JsonObject { [part] = stats[part]?.DeepClone() };
        }

        if (omitted > 0)
        {
            answer["omittedByDisplaySettings"] = omitted;
        }

        return AnswerShaper.Fit(answer);
    }

    /// <summary>オブジェクトの数と文字だけを写す（一覧は落とす）。</summary>
    private static JsonObject ScalarsOf(JsonNode? node)
    {
        var result = new JsonObject();
        if (node is JsonObject source)
        {
            foreach (var (key, value) in source)
            {
                if (value is JsonValue)
                {
                    result[key] = value.DeepClone();
                }
            }
        }

        return result;
    }

    /// <summary>表示の設定で隠す商品（アバター）なら、書く前に断る（隠した物の ID を AI が知っていても触らせない）。</summary>
    private static async Task RefuseHiddenAsync(ToolCall call, string id, string what)
    {
        var visibility = await Visibility.LoadAsync(call.Bridge, call.CancellationToken);
        if (visibility.HiddenIds.Contains(id))
        {
            throw new ToolProblemException($"この{what}は、Chmonos の表示の設定で隠している商品なので変えません。");
        }
    }

    /// <summary>
    /// 空文字も値として読む文字列（名前・メモを空文字で戻す・消すため。<see cref="ToolArgs.String"/> は空を「渡していない」に倒す）。渡していなければ null
    /// </summary>
    private static string? TextOrEmpty(ToolCall call, string name) => call.Args.Node(name) switch
    {
        null => null,
        JsonValue value when value.TryGetValue<string>(out var text) => text.Trim(),
        _ => throw new ToolArgumentException($"{name} は文字列で渡してください。"),
    };

    private static string Required(ToolCall call, string name)
        => call.Args.String(name) is { Length: > 0 } value ? value : throw new ToolArgumentException($"{name} を渡してください。");

    private static async Task<string> UpdateAvatarAsync(ToolCall call)
    {
        var id = Required(call, "id");
        var name = TextOrEmpty(call, "name");
        var memo = TextOrEmpty(call, "memo");
        var owned = call.Args.Bool("owned");
        var add = call.Args.Strings("add_aliases");
        var remove = call.Args.Strings("remove_aliases");
        if (name is null && memo is null && owned is null && add.Count == 0 && remove.Count == 0)
        {
            throw new ToolArgumentException("変える項目（name・add_aliases・remove_aliases・owned・memo）を1つ以上渡してください。");
        }

        await RefuseHiddenAsync(call, id, "アバター");
        var path = "/v1/avatars/" + Uri.EscapeDataString(id);

        // 1項目ずつ送る（API は項目ごとの道）。途中で断られたら、そこまでに変えた物は残る：何を変えたかを答えに書く
        var done = new JsonArray();
        JsonNode? last = null;
        async Task SendAsync(HttpMethod method, string suffix, JsonObject body, string label)
        {
            try
            {
                last = await Tool.CallAsync(call.Bridge.WriteAsync(method, path + suffix, body, call.CancellationToken));
            }
            catch (ToolProblemException problem) when (done.Count > 0)
            {
                throw new ToolProblemException($"{problem.Message}（ここまでに変えた物：{string.Join("、", done.Select(item => item!.GetValue<string>()))}）");
            }

            done.Add(label);
        }

        if (name is not null)
        {
            await SendAsync(HttpMethod.Put, "/name", new JsonObject { ["name"] = name }, "名前");
        }

        foreach (var alias in add)
        {
            await SendAsync(HttpMethod.Post, "/aliases", new JsonObject { ["text"] = alias }, "別名を足す：" + alias);
        }

        foreach (var alias in remove)
        {
            await SendAsync(HttpMethod.Post, "/aliases/remove", new JsonObject { ["text"] = alias }, "別名を外す：" + alias);
        }

        if (owned is { } value)
        {
            await SendAsync(HttpMethod.Put, "/owned", new JsonObject { ["value"] = value }, "持っている");
        }

        if (memo is not null)
        {
            await SendAsync(HttpMethod.Put, "/memo", new JsonObject { ["memo"] = memo }, "メモ");
        }

        return AnswerShaper.Fit(new JsonObject { ["changed"] = done, ["avatar"] = last?.DeepClone() });
    }

    private static async Task<string> SetAvatarBaseAsync(ToolCall call)
    {
        var id = Required(call, "avatar_id");
        var baseName = Required(call, "base_name");
        var action = call.Args.String("action");
        var suffix = action switch
        {
            "set" => "/base",
            "remove" => "/base/remove",
            _ => throw new ToolArgumentException("action は set か remove で渡してください。"),
        };

        await RefuseHiddenAsync(call, id, "アバター");
        var avatar = await Tool.CallAsync(call.Bridge.WriteAsync(
            action == "set" ? HttpMethod.Put : HttpMethod.Post,
            "/v1/avatars/" + Uri.EscapeDataString(id) + suffix,
            new JsonObject { ["baseName"] = baseName },
            call.CancellationToken));
        return AnswerShaper.Fit(avatar);
    }

    private static async Task<string> EditAvatarBaseAsync(ToolCall call)
    {
        var name = Required(call, "name");
        switch (call.Args.String("action"))
        {
            case "add":
                return AnswerShaper.Fit(WithoutMembers(await Tool.CallAsync(call.Bridge.WriteAsync(
                    HttpMethod.Post, "/v1/avatar-bases", new JsonObject { ["name"] = name }, call.CancellationToken))));
            case "rename":
                return AnswerShaper.Fit(WithoutMembers(await Tool.CallAsync(call.Bridge.WriteAsync(
                    HttpMethod.Post, "/v1/avatar-bases/rename", new JsonObject { ["name"] = name, ["newName"] = Required(call, "new_name") }, call.CancellationToken))));
            case "set_image":
            {
                var (bytes, contentType) = ReadImageFile(Required(call, "image_path"));
                await Tool.CallAsync(call.Bridge.WriteBytesAsync(HttpMethod.Put, "/v1/avatar-bases/image?name=" + Uri.EscapeDataString(name), bytes, contentType, call.CancellationToken));
                return AnswerShaper.Fit(new JsonObject { ["done"] = true, ["message"] = "共通素体に画像を付けました。" });
            }

            default:
                throw new ToolArgumentException("action は add・rename・set_image のどれかで渡してください。");
        }
    }

    /// <summary>
    /// 素体の答えから仲間の ID（<c>members</c>）と素体の商品（<c>itemId</c>）を落とす。隠したアバターが仲間にいると ID が出るため
    /// （<c>list_avatar_bases</c> は表示の設定で抜く。書いた答えでは素体の名前と結果だけが要るので、抜かずに欄ごと落とす）
    /// </summary>
    private static JsonNode? WithoutMembers(JsonNode? answer)
    {
        if (answer?["base"] is JsonObject group)
        {
            group.Remove("members");
            group.Remove("itemId");
        }

        return answer;
    }

    /// <summary>
    /// 画像ファイルを読む。拡張子で画像に絞り、大きさを読む前に確かめる（AI が渡した場所の、画像でない・大きいファイルを読み込まない）。
    /// 画像として読めるかは Chmonos が確かめる（API の 400 notImage）
    /// </summary>
    private static (byte[] Bytes, string ContentType) ReadImageFile(string path)
    {
        var contentType = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => throw new ToolArgumentException("image_path は png・jpg・webp・gif のファイルにしてください。"),
        };
        if (!Path.IsPathFullyQualified(path))
        {
            throw new ToolArgumentException("image_path は完全なパスで渡してください。");
        }

        if (Tool.IsNetworkOrDevicePath(path))
        {
            throw new ToolArgumentException("image_path はこの PC のドライブにある画像ファイル（C:\\… など）にしてください。ネットワークの場所は読みません。");
        }

        var file = new FileInfo(path);
        if (!file.Exists)
        {
            throw new ToolArgumentException("image_path のファイルが見つかりません。");
        }

        if (file.Length > MaxImageFileBytes)
        {
            throw new ToolArgumentException("画像が大きすぎます（20MB まで）。");
        }

        try
        {
            return (File.ReadAllBytes(path), contentType);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ToolProblemException("画像のファイルを読めませんでした。");
        }
    }

    private static async Task<string> ShopMemoAsync(ToolCall call)
    {
        var shop = Required(call, "shop");
        var memo = TextOrEmpty(call, "memo") ?? throw new ToolArgumentException("memo を渡してください（消すなら空文字）。");
        return AnswerShaper.Fit(await Tool.CallAsync(call.Bridge.WriteAsync(
            HttpMethod.Put, "/v1/shops/" + Uri.EscapeDataString(shop) + "/memo", new JsonObject { ["memo"] = memo }, call.CancellationToken)));
    }

    private static async Task<string> FileVariationsAsync(ToolCall call)
    {
        var id = Required(call, "item_id");
        if (call.Args.Node("variations") is not JsonObject variations || variations.Count == 0)
        {
            throw new ToolArgumentException("variations はファイルのハッシュ → バリエーション ID（外すなら null）のオブジェクトで、1つ以上渡してください。");
        }

        foreach (var (hash, value) in variations)
        {
            if (value is not null && (value is not JsonValue number || !number.TryGetValue<long>(out _)))
            {
                throw new ToolArgumentException($"variations の {hash} の値は、バリエーション ID の整数か null で渡してください。");
            }
        }

        await RefuseHiddenAsync(call, id, "商品");
        var item = await Tool.CallAsync(call.Bridge.WriteAsync(
            HttpMethod.Patch, "/v1/items/" + Uri.EscapeDataString(id) + "/file-variations", new JsonObject { ["variations"] = variations.DeepClone() }, call.CancellationToken));

        // 商品の答えは長いので、付け直したファイルの行だけを返す
        var files = new JsonArray((item?["files"] as JsonArray ?? [])
            .Where(file => file?["hash"]?.GetValue<string>() is { } hash && variations.Any(pair => string.Equals(pair.Key, hash, StringComparison.OrdinalIgnoreCase)))
            .Select(file => (JsonNode?)new JsonObject { ["hash"] = file!["hash"]!.DeepClone(), ["variationId"] = file["variationId"]?.DeepClone() })
            .ToArray());
        return AnswerShaper.Fit(new JsonObject { ["itemId"] = id, ["files"] = files });
    }
}

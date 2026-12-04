using System.Text.Json.Nodes;

namespace Chmonos.Mcp;

/// <summary>
/// 保存した検索を AI に渡す形にする（docs/spec/mcp-saved-searches.md「隠した物を指す条件」・2026-12-04）。
/// 保存した検索の条件には、表示の設定で隠している商品（アバター）の ID が入り得る。ID だけ抜くと条件の意味が変わり（たいてい広がる）、
/// AI がそれを送り返すと壊れた保存ができるので、**隠した物を指す条件はひとまとまりごと印 <see cref="MarkerKey"/> に置き換える**。
/// 印の中は理由と条件の種類だけ（ID・名前・値を写さない）。印は API の式として読めないので、送り返されても通訳が先に断る（<see cref="RejectWithheld"/>）
/// </summary>
internal sealed class SavedSearchShaper
{
    /// <summary>伏せた条件の印の欄の名前。API の式（and・or・not・text・condition）に無い名前なので、ほかの値と混ざらない。</summary>
    public const string MarkerKey = "withheld";

    /// <summary>
    /// 中を見て隠す物を探せる条件の種類（API の <c>ConditionKinds</c> と同じ並び。2026-12-04）。ここに無い種類は伏せる（fail-closed）：
    /// 後から商品の ID を持つ種類が足されたときに、見ずに通して漏らさないため
    /// </summary>
    private static readonly HashSet<string> KnownKinds = new(StringComparer.Ordinal)
    {
        "category", "boothTag", "shop", "wishCount", "price", "saleStatus", "publishedAt", "adult", "owned", "gift", "freePaid",
        "userTag", "attribute", "avatar", "profile", "favorite", "acquiredAt", "hidden", "editStatus", "modification", "unityProject",
        "path", "recent", "brokenZip", "missingFile", "notOnBooth", "updateNotice", "savedSearch", "extension", "extensionGroup",
    };

    /// <summary>アバター（商品）の ID を並べる欄（avatar・extension の avatarList は <c>avatars</c>、profile は向きごと）。</summary>
    private static readonly string[] AvatarIdKeys = ["avatars", "sourceAvatars", "destinationAvatars"];

    /// <summary>共通素体の名前を並べる欄。素体の名前は隠したアバターの名前と同じことが多い（list_avatar_bases と同じ扱い）。</summary>
    private static readonly string[] BaseNameKeys = ["bases", "sourceBases", "destinationBases"];

    private readonly Visibility _visibility;
    private readonly HashSet<string> _hiddenBases;

    private SavedSearchShaper(Visibility visibility, HashSet<string> hiddenBases)
    {
        _visibility = visibility;
        _hiddenBases = hiddenBases;
    }

    /// <summary>表示の設定と、隠す素体の名前を読む（呼び出しのたびに読む。設定を変えたらすぐ効く）。</summary>
    public static async Task<SavedSearchShaper> LoadAsync(ChmonosBridge bridge, CancellationToken cancellationToken)
    {
        var visibility = await Visibility.LoadAsync(bridge, cancellationToken);

        // 人が「素体ではない」とした物も、条件には名前が残り得るので含めて引く
        if (await Tool.CallAsync(bridge.GetAsync("/v1/avatar-bases?include=rejected", cancellationToken)) is not JsonArray bases)
        {
            throw new ToolProblemException(Visibility.IncompleteRefusal);
        }

        // list_avatar_bases と同じ決まり：隠す物を含み、見せてよい仲間が1体も残らない素体の名前は隠す
        var hiddenBases = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in bases.OfType<JsonObject>())
        {
            if (entry["name"] is not JsonValue nameValue || !nameValue.TryGetValue<string>(out var name))
            {
                continue;
            }

            var members = (entry["members"] as JsonArray ?? []).ToList();
            var anyHidden = visibility.IsHidden(entry["itemId"]) || members.Any(visibility.IsHidden);
            if (anyHidden && members.All(visibility.IsHidden))
            {
                hiddenBases.Add(name);
            }
        }

        return new SavedSearchShaper(visibility, hiddenBases);
    }

    /// <summary>
    /// API の保存した検索1件を AI に渡す形にする。要約 <c>summary</c> と検索文字列 <c>text</c> は渡さない（条件をそのまま言い直した物なので、伏せた条件が漏れる）。
    /// 伏せた数を <c>withheldConditions</c> に添える
    /// </summary>
    public JsonObject Shape(JsonNode? entry)
    {
        var (search, withheld) = ShapeSearch(entry?["search"]);
        var shaped = new JsonObject
        {
            ["name"] = entry?["name"]?.DeepClone(),
            ["folder"] = entry?["folder"]?.DeepClone(),
            ["view"] = entry?["view"]?.DeepClone(),
            ["sort"] = entry?["sort"]?.DeepClone(),
            ["keepSort"] = entry?["keepSort"]?.DeepClone(),
            ["keepView"] = entry?["keepView"]?.DeepClone(),
            ["search"] = search,
            ["unconverted"] = entry?["unconverted"]?.DeepClone(),
            ["inCycle"] = entry?["inCycle"]?.DeepClone(),
        };
        if (withheld > 0)
        {
            shaped["withheldConditions"] = withheld;
        }

        return shaped;
    }

    /// <summary>
    /// 条件が長すぎて答えに収まらない1件の <c>search</c> を印に替える。
    /// 途中で切ると（一覧の「…ほか N 件」・文字の「…（N字のうち）」）、送り返したときに切った値を保存してしまうので、切らずに丸ごと伏せる
    /// </summary>
    public static void WithholdTooLong(JsonObject shaped)
        => shaped["search"] = Marker("tooLong", null);

    private (JsonNode? Search, int Withheld) ShapeSearch(JsonNode? search)
    {
        if (search is not JsonObject original)
        {
            return (null, 0);
        }

        var copy = (JsonObject)original.DeepClone();
        var withheld = 0;
        switch (copy["where"])
        {
            // 照らす単位（API の書き出しは条件を一番上の and に並べる）ごとに見る。not・or もその単位ごと伏せる（中の隠さない値だけを残すと意味が変わる）
            case JsonObject { } where when where["and"] is JsonArray units:
                for (var i = 0; i < units.Count; i++)
                {
                    if (Refers(units[i]))
                    {
                        units[i] = Marker("displaySettings", KindOf(units[i]));
                        withheld++;
                    }
                }

                break;

            case JsonObject where when Refers(where):
                copy["where"] = Marker("displaySettings", KindOf(where));
                withheld++;
                break;
        }

        return (copy, withheld);
    }

    /// <summary>この式のどこかが隠す物を指すか。読めない形・知らない種類・知らない欄も「指す」に倒す（見ずに通さない）。</summary>
    private bool Refers(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return node is not null;
        }

        foreach (var (key, value) in obj)
        {
            var refers = key switch
            {
                "and" or "or" => value is not JsonArray list || list.Any(Refers),
                "not" => Refers(value),
                "text" => value is not JsonValue text || !text.TryGetValue<string>(out var words) || MentionsHiddenId(words),
                "condition" => ConditionRefers(value),
                _ => true,
            };
            if (refers)
            {
                return true;
            }
        }

        return false;
    }

    private bool ConditionRefers(JsonNode? node)
    {
        if (node is not JsonObject condition || condition["kind"] is not JsonValue kindValue
            || !kindValue.TryGetValue<string>(out var kind) || !KnownKinds.Contains(kind))
        {
            return true;
        }

        if (AvatarIdKeys.Any(key => condition[key] is JsonArray ids && ids.Any(_visibility.IsHidden)))
        {
            return true;
        }

        if (BaseNameKeys.Any(key => condition[key] is JsonArray names
            && names.Any(name => name is JsonValue value && value.TryGetValue<string>(out var text) && _hiddenBases.Contains(text))))
        {
            return true;
        }

        // 改変の条件はアバターごと（ModificationRequest の avatar はアバターの商品 ID。改変の名前もアバターの名前を含むことが多い）
        return condition["modifications"] is JsonArray groups && groups.Any(group => group is JsonObject row && _visibility.IsHidden(row["avatar"]));
    }

    /// <summary>
    /// 検索文字列に隠す商品の ID が語として入っているか（<c>id:</c> の前置きで隠した商品を名指しできる）。
    /// 前後が英数字なら別の語の一部として数えない。名前は見分けない（ありふれた語と区別できない。spec の「見分けない物」）
    /// </summary>
    private bool MentionsHiddenId(string text)
    {
        foreach (var id in _visibility.HiddenIds)
        {
            for (var at = text.IndexOf(id, StringComparison.Ordinal); at >= 0; at = text.IndexOf(id, at + 1, StringComparison.Ordinal))
            {
                var end = at + id.Length;
                if ((at == 0 || !char.IsAsciiLetterOrDigit(text[at - 1])) && (end == text.Length || !char.IsAsciiLetterOrDigit(text[end])))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>伏せた単位の種類（条件の種類か text。and・or で種類が混ざれば null）。種類は値を含まないので渡してよい。</summary>
    private static string? KindOf(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return null;
        }

        if (obj.ContainsKey("text"))
        {
            return "text";
        }

        if (obj["condition"]?["kind"] is JsonValue kind && kind.TryGetValue<string>(out var name) && KnownKinds.Contains(name))
        {
            return name;
        }

        if (obj["not"] is { } inner)
        {
            return KindOf(inner);
        }

        var kinds = (obj["or"] as JsonArray ?? obj["and"] as JsonArray)?.Select(KindOf).Distinct().ToList();
        return kinds is [{ } only] ? only : null;
    }

    private static JsonObject Marker(string reason, string? kind)
    {
        var inner = new JsonObject { ["reason"] = reason };
        if (kind is not null)
        {
            inner["kind"] = kind;
        }

        return new JsonObject { [MarkerKey] = inner };
    }

    /// <summary>
    /// AI が伏せた印を含む式を送ってきたら、API に送る前に断る（印は式として読めないが、AI が印だけ消して送り直すと条件が広がるので、文で理由を言う）。
    /// </summary>
    public static void RejectWithheld(JsonNode? node, string argument)
    {
        if (Contains(node))
        {
            throw new ToolArgumentException(
                $"{argument} に伏せた条件（{MarkerKey}）が入っています。表示の設定で隠している物を指す条件なので、送り返せず、印を消して送ると条件が変わります。"
                + "保存した検索をそのまま使うなら、search_items の where に { \"condition\": { \"kind\": \"savedSearch\", \"values\": [名前] } } を渡してください。");
        }

        static bool Contains(JsonNode? node) => node switch
        {
            JsonObject obj => obj.ContainsKey(MarkerKey) || obj.Any(pair => Contains(pair.Value)),
            JsonArray array => array.Any(Contains),
            _ => false,
        };
    }
}

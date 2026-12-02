namespace Chmonos.Query;

/// <summary>
/// 商品1件の答えに、頼まれたときだけ足す物（<c>?include=avatarLinks,allFiles</c>）。2026-10-12・ユーザ判断：
/// 既定の答えは結果だけにし、どう決まったか・人が何を打ち消したか・長くなる一覧は頼まれたときだけ返す。
/// </summary>
[Flags]
public enum ItemIncludes
{
    None = 0,

    /// <summary>対応アバターの紐付けの帳簿（出どころ・確認済み・候補・消した、検出した日時）。</summary>
    AvatarLinks = 1,

    /// <summary>外した・古い版のファイルも返す（既定は「ある」「見つからない」だけ）。</summary>
    AllFiles = 2,

    /// <summary>zip の中のファイルの一覧。</summary>
    Contents = 4,

    /// <summary>画像の全部（既定はサムネイルだけ）。</summary>
    Images = 8,

    /// <summary>記録の古さ（BOOTH の情報を最後に取った日時）。</summary>
    Meta = 16,

    /// <summary>バリエーションごとの向き先を、人が決めた行と検出した行に分けて（既定の答えは合わせた結果だけ）。</summary>
    VariationTargets = 32,

    /// <summary>BOOTH で見つけた中身の更新の控え（見つけた日時と、その後に新しいファイルを取り込んだか）。</summary>
    ContentUpdate = 64,

    /// <summary>変換扱いのつなぎ先の帳簿（人が外した物も状態つきで。既定の <c>conversion.targets</c> は外した物を除く）。</summary>
    ConversionTargets = 128,

    /// <summary>
    /// 外のソフトの情報（拡張データ）の値。宣言にある欄だけで、メモ欄と隠した欄は入れない（local-api-extensions-api.md）。
    /// 1件と batch は置き場のファイルから全部の欄を読む。一覧・検索（<see cref="Includes.ParseSummary"/>）はメモリにある欄だけ（<see cref="ItemExtensionMemory"/>）
    /// </summary>
    Extensions = 256,
}

/// <summary><c>include</c> の名前を読む。名前は外との約束。知らない名前は黙って飛ばさず誤りで返す（綴りの間違いに気付けるように）。</summary>
public static class Includes
{
    public static IReadOnlyDictionary<string, ItemIncludes> ItemNames { get; } = new Dictionary<string, ItemIncludes>(StringComparer.Ordinal)
    {
        ["avatarLinks"] = ItemIncludes.AvatarLinks,
        ["allFiles"] = ItemIncludes.AllFiles,
        ["contents"] = ItemIncludes.Contents,
        ["images"] = ItemIncludes.Images,
        ["meta"] = ItemIncludes.Meta,
        ["variationTargets"] = ItemIncludes.VariationTargets,
        ["contentUpdate"] = ItemIncludes.ContentUpdate,
        ["conversionTargets"] = ItemIncludes.ConversionTargets,
        ["extensions"] = ItemIncludes.Extensions,
    };

    public static ItemIncludes ParseItem(string? text)
        => Names(text, ItemNames.Keys).Aggregate(ItemIncludes.None, (all, name) => all | ItemNames[name]);

    /// <summary>
    /// 一覧・検索の要約に足せる物（<c>GET /v1/items?include=</c>・検索の体の <c>include</c>）。要約は1回で200件まで返すので、
    /// ファイルを読む物（帳簿・中身の一覧など）は受けず、メモリから組める <c>extensions</c> だけ
    /// </summary>
    public static IReadOnlyDictionary<string, ItemIncludes> SummaryNames { get; } = new Dictionary<string, ItemIncludes>(StringComparer.Ordinal)
    {
        ["extensions"] = ItemIncludes.Extensions,
    };

    /// <summary>要約の <c>include</c>（名前の配列。空の名前は飛ばす）。知らない名前は 400 <c>unknownInclude</c>。</summary>
    public static ItemIncludes ParseSummary(IReadOnlyList<string>? names)
        => Names(names is null ? null : string.Join(',', names.Where(name => name is not null)), SummaryNames.Keys)
            .Aggregate(ItemIncludes.None, (all, name) => all | SummaryNames[name]);

    /// <summary>商品以外の答えの <c>include</c>（改変の <c>detached</c>・共通素体の <c>rejected</c>）。名前が1つの物は、あるかだけを返す。</summary>
    public static bool ParseFlag(string? text, string name) => Names(text, [name]).Count > 0;

    private static IReadOnlyList<string> Names(string? text, IEnumerable<string> known)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var names = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var allowed = known.ToList();
        foreach (var name in names)
        {
            if (!allowed.Contains(name))
            {
                throw QueryException.Invalid("unknownInclude", $"include に使えない名前です: {name}（{string.Join("・", allowed)}）");
            }
        }

        return names;
    }
}

using System.Text.Json.Serialization;
using System.Globalization;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.Query.Search;

/// <summary>
/// 検索の式の葉の「条件」（画面の絞り込みの条件1つ。docs/spec/local-api-shapes.md「検索の式」）。
/// 種類ごとに使う欄だけを書く。**保存の形（<see cref="SearchModuleState"/>）をそのまま外へ出さない**：中を直しても外の約束が壊れないよう、
/// ここで受けて保存の形へ変換し、判定は画面と同じ <see cref="SearchModuleConditions"/> で作る。
/// 「除く」は式の <c>not</c> で書く（値の分からない商品も外す決まりは、画面の「除く」と同じに効く）。
/// 書くときは値のある欄だけ（<c>/v1/saved-searches</c> の <c>search</c> で書く。答えの「null も省かない」決まりの例外・ユーザ判断 2026-11-27）。
/// </summary>
public sealed class ConditionRequest
{
    /// <summary>種類（<see cref="ConditionKinds"/> の名前）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Kind { get; init; }

    /// <summary>拡張：ソフトの名前空間。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Namespace { get; init; }

    /// <summary>拡張：欄の名前。値は欄の型で読み分ける（数は min・max、日付は from・to、真偽は choice、選択肢と文字の一覧は values と match、avatarList は avatars・bases と match、文字・URL は values に「含む」の字を幾つかと match。空の字は読まない）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Field { get; init; }

    /// <summary>拡張の group の部品：宣言の group の名前。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Group { get; init; }

    /// <summary>拡張の group の部品：値を選んだ行（欄の名前と、選択肢の値か yes・no）。書かない欄は「指定なし」。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ExtensionGroupRowRequest>? Rows { get; init; }

    /// <summary>積む値（カテゴリ・BOOTHタグ・ショップの鍵・フォルダ・Unity プロジェクト）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Values { get; init; }

    /// <summary>対応アバター：アバターの商品 ID。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Avatars { get; init; }

    /// <summary>対応アバター：共通素体の名前。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Bases { get; init; }

    /// <summary>積んだ値どうしのつなぎ方。<c>any</c>（既定）か <c>all</c>。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Match { get; init; }

    /// <summary>選ぶ条件の選択肢（<c>/v1/search/conditions</c> に一覧がある）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Choice { get; init; }

    /// <summary>選ぶ条件の補助の切り替え（名前は <c>/v1/search/conditions</c>）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, bool>? Options { get; init; }

    /// <summary>対応アバター：素体経由も当てるか（既定 true。画面の「素体経由を含める」）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ViaBase { get; init; }

    /// <summary>対応アバター：持っているバリエーションの分だけで照らすか（既定 false。画面の「持っているバリエーションの分だけ」）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? OwnedVariationsOnly { get; init; }

    /// <summary>対応アバター：変換経由も当てるか（既定 false。画面の「変換経由を含める」）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ViaConversion { get; init; }

    /// <summary>プロファイル：自動で推して確認していないつなぎ先も当てるか（既定 true。画面の「確認待ちも含める」）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IncludeUnconfirmed { get; init; }

    /// <summary>プロファイル：変換元のアバターの商品 ID（逆方向で当てる）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? SourceAvatars { get; init; }

    /// <summary>プロファイル：変換元の共通素体の名前。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? SourceBases { get; init; }

    /// <summary>プロファイル：変換先のアバターの商品 ID（順方向で当てる）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? DestinationAvatars { get; init; }

    /// <summary>プロファイル：変換先の共通素体の名前。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? DestinationBases { get; init; }

    /// <summary>プロファイル：片方だけ送ったとき、空の側の候補（反対の向きの物）も当てるか（既定 false。画面の「組み合わせられるプロファイルも含める」）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ShowCounterpart { get; init; }

    /// <summary>プロファイル：両方送ったとき、1つの商品で変換元から変換先への変換が済むものだけにするか（既定 false。画面の「両方を持つ商品のみ」）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RequireBoth { get; init; }

    /// <summary>対応アバター：対応している商品を出すか（既定 true）。最近：記録のある商品を出すか（既定 true）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Matched { get; init; }

    /// <summary>対応アバター：対応の指定が無い商品を出すか（既定 false）。最近：記録の無い商品を出すか（既定 false）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Unspecified { get; init; }

    /// <summary>ショップ：お気に入りのショップの商品も当てるか。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IncludeFavoriteShops { get; init; }

    /// <summary>範囲の下限（含む）。送らなければ制限しない。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Min { get; init; }

    /// <summary>範囲の上限（含む）。送らなければ制限しない。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Max { get; init; }

    /// <summary>価格の元：<c>paid</c>（払った額・既定）か <c>booth</c>（BOOTH の価格）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; init; }

    /// <summary>価格：種類ごとの価格が全部範囲に入る商品だけ（既定 false：どれか1つが入れば当たる）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AllVariations { get; init; }

    /// <summary>価格：数の分からない商品も当てる（既定 false）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IncludeUnknown { get; init; }

    /// <summary>BOOTH の価格・ほかのソフトの数の欄（宣言に ignoreOutliers がある欄）：桁違いに大きい数（外れ値）を照らす数から外す（既定 true。拡張の欄は外れ値の商品が当たらない）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IgnoreOutliers { get; init; }

    /// <summary>日付の始まり（含む）。送らなければ制限しない。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? From { get; init; }

    /// <summary>日付の終わり（含む）。送らなければ制限しない。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? To { get; init; }

    /// <summary>入手日：<c>first</c>（最初の購入だけ・既定）か <c>all</c>（購入ごとの日付のどれか）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Scope { get; init; }

    /// <summary>属性：属性ごとの値の幅。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AttributeRangeRequest>? Ranges { get; init; }

    /// <summary>ユーザータグ：大分類ごとの条件。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<UserTagRequest>? Tags { get; init; }

    /// <summary>改変：アバターごとの条件。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ModificationRequest>? Modifications { get; init; }

    /// <summary>編集状況の見る項目・更新通知ありの見る種類。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Fields { get; init; }

    /// <summary>最近：<c>used</c>（Unity送信・既定）・<c>viewed</c>（商品閲覧）・<c>added</c>（取り込み）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Recent { get; init; }

    /// <summary>最近：何日前から（0 は今日）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? FromDays { get; init; }

    /// <summary>最近：何日前まで。送らなければそれより前もすべて。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ToDays { get; init; }

    /// <summary>保存した検索：元の検索文字列も照らすか（既定 true。画面の「検索文字列も使う」）。名前は <see cref="Values"/> の1つ目（名前の一覧は <c>GET /v1/saved-searches</c>）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? UseText { get; init; }
}

/// <summary>属性の範囲。省いた側は端まで（min は 0・max は 100。属性の値は 0〜100）。</summary>
/// <remarks>前は省けない数の欄で、省くと 0 と読んで 0〜0 を探し、黙って0件になった（2026-10-14・使い手の試作で見つかった）。値段の範囲と同じく片側を省ける</remarks>
public sealed record AttributeRangeRequest(string Name, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Min = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Max = null);

/// <param name="Subs">小分類（どれか・すべてかは <paramref name="Match"/>）。</param>
/// <param name="NoSub">小分類を付けていない物も当てる。</param>
public sealed record UserTagRequest(string Top, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Subs = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Match = null, bool NoSub = false);

/// <param name="Modifications">改変の ID。空ならそのアバターの改変のどれかに使った商品。</param>
public sealed record ModificationRequest(string Avatar, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Modifications = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Match = null);

/// <summary>API の条件の種類の名前と、画面の条件の種類の対応（名前は外との約束）。</summary>
public static class ConditionKinds
{
    public static IReadOnlyList<(string Name, SearchModuleKind Kind)> All { get; } =
    [
        ("category", SearchModuleKind.Category),
        ("boothTag", SearchModuleKind.BoothTag),
        ("shop", SearchModuleKind.Shop),
        ("wishCount", SearchModuleKind.WishList),
        ("price", SearchModuleKind.Price),
        ("saleStatus", SearchModuleKind.EndOfSale),
        ("publishedAt", SearchModuleKind.PublishedAt),
        ("adult", SearchModuleKind.Adult),
        ("owned", SearchModuleKind.Owned),
        ("gift", SearchModuleKind.Gift),
        ("freePaid", SearchModuleKind.FreePaid),
        ("userTag", SearchModuleKind.UserTag),
        ("attribute", SearchModuleKind.Attribute),
        ("avatar", SearchModuleKind.Avatar),
        ("profile", SearchModuleKind.Profile),
        ("favorite", SearchModuleKind.Favorite),
        ("acquiredAt", SearchModuleKind.AcquiredAt),
        ("hidden", SearchModuleKind.Hidden),
        ("editStatus", SearchModuleKind.Unedited),
        ("modification", SearchModuleKind.Modification),
        ("unityProject", SearchModuleKind.UnityProject),
        ("path", SearchModuleKind.Path),
        ("recent", SearchModuleKind.Recent),
        ("brokenZip", SearchModuleKind.BrokenZip),
        ("missingFile", SearchModuleKind.MissingFile),
        ("notOnBooth", SearchModuleKind.NotOnBooth),
        ("updateNotice", SearchModuleKind.Updated),
        ("savedSearch", SearchModuleKind.SavedSearch),
        ("extension", SearchModuleKind.Extension),
        ("extensionGroup", SearchModuleKind.ExtensionGroup),
    ];

    public static SearchModuleKind? Of(string? name)
        => All.FirstOrDefault(pair => string.Equals(pair.Name, name, StringComparison.Ordinal)) is { Name: not null } found ? found.Kind : null;

    /// <summary>
    /// API の条件を保存の形へ変える。読めない値は黙って既定にせず <see cref="QueryException"/> にする
    /// （画面の状態は手で壊れた物を既定で読むが、API はプログラムが書くので、間違いを返した方が早く気付ける）。
    /// </summary>
    public static SearchModuleState ToState(ConditionRequest request)
    {
        var kind = Of(request.Kind) ?? throw QueryException.Invalid("unknownCondition", $"知らない条件の種類です: {request.Kind}");
        var state = new SearchModuleState { Kind = kind.ToString() };
        var matchAll = MatchAll(request.Match);

        if (SearchModuleConditions.ChoiceOf(kind) is { } choice)
        {
            var key = request.Choice ?? choice.Keys[0];
            if (!choice.Keys.Contains(key))
            {
                throw QueryException.Invalid("invalidChoice", $"{request.Kind} の選択肢にありません: {key}（{string.Join("・", choice.Keys)}）");
            }

            Dictionary<string, bool>? toggles = null;
            foreach (var (name, on) in request.Options ?? new Dictionary<string, bool>())
            {
                if (choice.Flag?.StateKey != name)
                {
                    throw QueryException.Invalid("invalidOption", $"{request.Kind} の切り替えにありません: {name}");
                }

                toggles = new Dictionary<string, bool> { [name] = on };
            }

            return state with { Choice = key, Toggles = toggles };
        }

        switch (kind)
        {
            case SearchModuleKind.Avatar:
                var showMatched = request.Matched ?? true;
                var showUnspecified = request.Unspecified ?? false;
                if (!showMatched && !showUnspecified)
                {
                    throw QueryException.Invalid("invalidCondition", "avatar の matched と unspecified を両方 false にはできません。");
                }

                return state with
                {
                    Items = [.. (request.Avatars ?? []).Select(id => SearchModuleConditions.AvatarKey + id), .. (request.Bases ?? []).Select(name => SearchModuleConditions.BaseKey + name)],
                    MatchAll = matchAll,
                    Flag = request.ViaBase ?? true,
                    ShowMatched = showMatched,
                    ShowUnspecified = showUnspecified,
                    Toggles = new Dictionary<string, bool>
                    {
                        [SearchModuleConditions.OwnedVariationsToggle] = request.OwnedVariationsOnly ?? false,
                        [SearchModuleConditions.ViaConversionToggle] = request.ViaConversion ?? false,
                    },
                };

            // 変換ツールのプロファイル（画面の「プロファイル」・案B）。変換元は逆方向、変換先は順方向で当てる。どちらも送らなければ、プロファイルの商品すべて
            case SearchModuleKind.Profile:
                static IEnumerable<string> Keys(string side, IReadOnlyList<string>? avatars, IReadOnlyList<string>? bases)
                    => (avatars ?? []).Select(id => side + SearchModuleConditions.AvatarKey + id)
                        .Concat((bases ?? []).Select(name => side + SearchModuleConditions.BaseKey + name));
                return state with
                {
                    Items =
                    [
                        .. Keys(SearchModuleConditions.SourceKey, request.SourceAvatars, request.SourceBases),
                        .. Keys(SearchModuleConditions.DestinationKey, request.DestinationAvatars, request.DestinationBases),
                    ],
                    Flag = request.ViaBase ?? true,
                    Toggles = new Dictionary<string, bool>
                    {
                        [SearchModuleConditions.IncludeUnconfirmedToggle] = request.IncludeUnconfirmed ?? true,
                        [SearchModuleConditions.CounterpartToggle] = request.ShowCounterpart ?? false,
                        [SearchModuleConditions.RequireBothToggle] = request.RequireBoth ?? false,
                    },
                };

            case SearchModuleKind.Category or SearchModuleKind.BoothTag or SearchModuleKind.Shop or SearchModuleKind.UnityProject or SearchModuleKind.Path:
                return state with
                {
                    Items = request.Values ?? [],
                    MatchAll = matchAll,
                    IncludeFavorites = kind == SearchModuleKind.Shop && request.IncludeFavoriteShops == true,
                };

            case SearchModuleKind.WishList or SearchModuleKind.Price:
                // 数は拡張の欄の小数のために double で受けるが、スキ数・価格は整数だけ（小数を黙って切り捨てない）
                if ((request.Min is { } low && low != Math.Floor(low)) || (request.Max is { } high && high != Math.Floor(high)))
                {
                    throw QueryException.Invalid("invalidCondition", $"{request.Kind} の min・max は整数です。");
                }

                var source = request.Source ?? SearchModuleConditions.PaidSource;
                if (kind == SearchModuleKind.Price && source is not (SearchModuleConditions.PaidSource or SearchModuleConditions.BoothSource))
                {
                    throw QueryException.Invalid("invalidCondition", $"price の source は paid か booth です: {source}");
                }

                return state with
                {
                    Choice = kind == SearchModuleKind.Price ? source : null,
                    Min = request.Min?.ToString(CultureInfo.InvariantCulture),
                    Max = request.Max?.ToString(CultureInfo.InvariantCulture),
                    MinEnabled = request.Min is not null,
                    MaxEnabled = request.Max is not null,
                    MatchAll = request.AllVariations == true,
                    Flag = request.IncludeUnknown == true,
                    IgnoreOutliers = request.IgnoreOutliers ?? true,
                };

            case SearchModuleKind.PublishedAt or SearchModuleKind.AcquiredAt:
                var scope = request.Scope ?? SearchModuleConditions.FirstPurchase;
                if (scope is not (SearchModuleConditions.FirstPurchase or SearchModuleConditions.AllPurchases))
                {
                    throw QueryException.Invalid("invalidCondition", $"scope は first か all です: {scope}");
                }

                return state with
                {
                    Choice = scope,
                    Min = request.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Max = request.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    MinEnabled = request.From is not null,
                    MaxEnabled = request.To is not null,
                };

            case SearchModuleKind.Attribute:
                return state with
                {
                    Ranges = (request.Ranges ?? []).Select(range => new AttributeRange(range.Name, range.Min ?? 0, range.Max ?? 100)).ToList(),
                    MatchAll = matchAll,
                };

            case SearchModuleKind.UserTag:
                return state with
                {
                    UserTags = (request.Tags ?? []).Select(tag => new UserTagCondition
                    {
                        Top = tag.Top,
                        Subs = tag.Subs ?? [],
                        NoSub = tag.NoSub,
                        MatchAll = MatchAll(tag.Match),
                    }).ToList(),
                    MatchAll = matchAll,
                };

            case SearchModuleKind.Modification:
                return state with
                {
                    Modifications = (request.Modifications ?? []).Select(group => new ModificationCondition
                    {
                        Avatar = group.Avatar,
                        Modifications = group.Modifications ?? [],
                        MatchAll = MatchAll(group.Match),
                    }).ToList(),
                    MatchAll = matchAll,
                };

            // ほかのソフトの人が直せる欄は ext:名前空間/欄 で書く。形だけ確かめ、宣言に無い欄は断らない（extension と同じく、宣言は写しの外で変わる。
            // 無い欄は数えず、全部の項目が無ければ当たらない。spec local-api-extensions-search.md「条件「編集状況」に、人が直せる欄を足す」）
            case SearchModuleKind.Unedited:
                var fields = new List<string>();
                foreach (var field in request.Fields ?? [])
                {
                    // 名前空間は extension の namespace と同じく畳んで書く（大文字で書いた条件も、画面で足した条件と同じ欄を指す）
                    if (EditFieldsMissing.ParseExtensionKey(field) is { } reference
                        && ExtensionNamespace.Normalize(reference.Namespace) is { } editableNs
                        && reference.Key.Trim().Length > 0)
                    {
                        fields.Add(EditFieldsMissing.ExtensionKeyOf(editableNs, reference.Key.Trim()));
                        continue;
                    }

                    if (!EditFieldsMissing.All.Any(known => EditFieldsMissing.KeyOf(known) == field))
                    {
                        throw QueryException.Invalid("invalidCondition", $"editStatus の項目にありません: {field}");
                    }

                    fields.Add(field);
                }

                return state with
                {
                    Choice = Pick(request.Choice ?? EditStatusCondition.MissingKey, [EditStatusCondition.MissingKey, EditStatusCondition.FilledKey, EditStatusCondition.NeutralKey]),
                    Fields = fields,
                    MatchAll = matchAll,
                };

            case SearchModuleKind.Updated:
                var kinds = request.Fields ?? [];
                foreach (var name in kinds)
                {
                    if (!UpdateNoticeCondition.AllKinds.Any(known => UpdateNoticeCondition.KeyOf(known) == name))
                    {
                        throw QueryException.Invalid("invalidCondition", $"updateNotice の種類にありません: {name}");
                    }
                }

                return state with
                {
                    Choice = Pick(request.Choice ?? UpdateNoticeCondition.UpdatedKey, [UpdateNoticeCondition.UpdatedKey, UpdateNoticeCondition.OtherKey, UpdateNoticeCondition.NeutralKey]),
                    Fields = kinds,
                    MatchAll = matchAll,
                };

            case SearchModuleKind.Recent:
                if (request.FromDays is < 0 || request.ToDays is < 0)
                {
                    throw QueryException.Invalid("invalidCondition", "recent の日数は 0 以上です。");
                }

                // 画面の「表示するもの」と同じ2つ（対応アバターの欄を借りる。docs/spec/search-recent.md）。記録の無い商品だけを探す道に要る
                var showRecorded = request.Matched ?? true;
                var showRecordless = request.Unspecified ?? false;
                if (!showRecorded && !showRecordless)
                {
                    throw QueryException.Invalid("invalidCondition", "recent の matched と unspecified を両方 false にはできません。");
                }

                return state with
                {
                    Choice = Pick(request.Recent ?? "used", ["used", "viewed", "added"]),
                    Min = (request.FromDays ?? 0).ToString(CultureInfo.InvariantCulture),
                    Max = request.ToDays?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                    ShowMatched = showRecorded,
                    ShowUnspecified = showRecordless,
                };

            // 欄やソフトが無い・まだ作っていない型の欄は、当たらない条件として受ける（宣言は写しの外で変わるので、ここでは断らない。spec「付け先の変化・守り・ほかの口」）
            case SearchModuleKind.Extension:
                var extensionNs = ExtensionNamespace.Normalize(request.Namespace)
                    ?? throw QueryException.Invalid("invalidCondition", $"extension の namespace の形が合いません: {request.Namespace}");
                if (string.IsNullOrWhiteSpace(request.Field))
                {
                    throw QueryException.Invalid("invalidCondition", "extension は field に欄の名前を書きます。");
                }

                var showValued = request.Matched ?? true;
                var showValueless = request.Unspecified ?? false;
                if (!showValued && !showValueless)
                {
                    throw QueryException.Invalid("invalidCondition", "extension の matched と unspecified を両方 false にはできません。");
                }

                if (request.Choice is { } flagKey && flagKey is not (ExtensionCondition.YesKey or ExtensionCondition.NoKey or SearchModuleConditions.BothKey))
                {
                    throw QueryException.Invalid("invalidChoice", $"extension の choice は yes・no・both です: {flagKey}");
                }

                // 数の境と日付の境は状態の同じ欄（Min・Max）に入るので、両方は受けない（どちらで読むかは宣言の型で決まり、片方が黙って消える）
                if ((request.Min is not null || request.Max is not null) && (request.From is not null || request.To is not null))
                {
                    throw QueryException.Invalid("invalidCondition", "extension の min・max と from・to は一緒に書けません。");
                }

                var extensionLow = request.Min is { } extensionMin ? ExtensionCondition.FormatDouble(extensionMin) : request.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var extensionHigh = request.Max is { } extensionMax ? ExtensionCondition.FormatDouble(extensionMax) : request.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                return state with
                {
                    Fields = [ExtensionCondition.Reference(extensionNs, request.Field.Trim())],
                    Min = extensionLow,
                    Max = extensionHigh,
                    MinEnabled = extensionLow is not null,
                    MaxEnabled = extensionHigh is not null,
                    Choice = request.Choice,

                    // avatarList のアバター・共通素体は、対応アバターと同じ鍵で積む（画面の候補と同じ形。書き出しも同じ鍵から avatars・bases に戻す）
                    Items = [.. request.Values ?? [], .. (request.Avatars ?? []).Select(id => SearchModuleConditions.AvatarKey + id), .. (request.Bases ?? []).Select(name => SearchModuleConditions.BaseKey + name)],
                    MatchAll = matchAll,
                    ShowMatched = showValued,
                    ShowUnspecified = showValueless,

                    // 既定は価格と同じく外す（画面の既定も入なので、同じ意味の条件が同じ指紋になる）。宣言に ignoreOutliers の無い欄では読まない
                    IgnoreOutliers = request.IgnoreOutliers ?? true,
                };

            // group や欄が無い時も、extension と同じく断らずに受ける（無くなった行は絞らず、group ごと無ければ当たらない。spec「欄をまとめる（group）」）。
            // 値が宣言の選択肢にあるかも見ない（宣言は写しの外で変わる）。同じ欄の2行は、どちらで読むかが決まらないので断る
            case SearchModuleKind.ExtensionGroup:
                var groupNs = ExtensionNamespace.Normalize(request.Namespace)
                    ?? throw QueryException.Invalid("invalidCondition", $"extensionGroup の namespace の形が合いません: {request.Namespace}");
                if (string.IsNullOrWhiteSpace(request.Group))
                {
                    throw QueryException.Invalid("invalidCondition", "extensionGroup は group にまとまりの名前を書きます。");
                }

                var showGrouped = request.Matched ?? true;
                var showUngrouped = request.Unspecified ?? false;
                if (!showGrouped && !showUngrouped)
                {
                    throw QueryException.Invalid("invalidCondition", "extensionGroup の matched と unspecified を両方 false にはできません。");
                }

                var rowKeys = new List<string>();
                var rowValues = new List<string>();
                foreach (var row in request.Rows ?? [])
                {
                    if (string.IsNullOrWhiteSpace(row?.Field) || string.IsNullOrWhiteSpace(row.Value))
                    {
                        throw QueryException.Invalid("invalidCondition", "extensionGroup の rows は field と value を書きます（指定なしの欄は書きません）。");
                    }

                    var rowKey = ExtensionCondition.Reference(groupNs, row.Field.Trim());
                    if (rowKeys.Contains(rowKey))
                    {
                        throw QueryException.Invalid("invalidCondition", $"extensionGroup の rows に同じ欄が2つあります: {row.Field.Trim()}");
                    }

                    rowKeys.Add(rowKey);
                    rowValues.Add(row.Value.Trim());
                }

                return state with
                {
                    Choice = ExtensionCondition.Reference(groupNs, request.Group.Trim()),
                    Fields = rowKeys,
                    Items = rowValues,
                    ShowMatched = showGrouped,
                    ShowUnspecified = showUngrouped,
                };

            // 名前が無い・保存した検索に無い・輪のときも、画面と同じく何にも当たらない条件として受ける（名前の間違いは0件で分かる）
            case SearchModuleKind.SavedSearch:
                if (request.Values is not [var savedName] || savedName.Trim().Length == 0)
                {
                    throw QueryException.Invalid("invalidCondition", "savedSearch は values に保存した検索の名前を1つ書きます。");
                }

                return state with { Items = [savedName.Trim()], IgnoreText = request.UseText == false };

            default:
                throw QueryException.Invalid("unknownCondition", $"知らない条件の種類です: {request.Kind}");
        }
    }

    private static bool MatchAll(string? match) => match switch
    {
        null or "any" => false,
        "all" => true,
        _ => throw QueryException.Invalid("invalidCondition", $"match は any か all です: {match}"),
    };

    private static string Pick(string value, string[] allowed)
        => allowed.Contains(value)
            ? value
            : throw QueryException.Invalid("invalidChoice", $"選択肢にありません: {value}（{string.Join("・", allowed)}）");
}

/// <summary>拡張の group の部品の行1つ（<see cref="ConditionRequest.Rows"/>）。</summary>
/// <param name="Field">欄の名前（group にまとめた選択肢か真偽の欄）。</param>
/// <param name="Value">選択肢の値か、真偽の <c>yes</c>・<c>no</c>。</param>
public sealed record ExtensionGroupRowRequest(string? Field, string? Value);

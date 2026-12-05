using System.Globalization;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.Core.Services;

/// <summary>
/// ほかのソフトの情報の欄1つで絞る条件（docs/spec/local-api-extensions-search.md「検索の条件」）。照らすのは商品に付けた値だけで、
/// メモリに持つ欄（宣言で <c>search: true</c>）の値を材料（<see cref="SearchModuleContext.Extensions"/>）から引く。
/// 部品は欄の型で決まる：数は範囲（小数も持つので double で照らす。宣言が許せば「外れ値を無視」で外れ値の商品を外す）・日付は始まり・終わり・真偽は三項・
/// 選択肢と文字の一覧と avatarList は候補から積む（AND／OR）・文字と URL は「含む」の字を幾つか（AND／OR）。表はまだ作っていない（その型の欄では当たらない）。group にまとめた欄は <see cref="ExtensionGroupCondition"/> でも絞れる（この条件も欄1つでそのまま使える）。
///
/// どの型にも「記録のある商品」（<paramref name="showMatched"/>）・「記録の無い商品」（<paramref name="showUnspecified"/>）を持つ
/// （条件「最近」・対応アバターと同じ形。両方外した形は作らない）。値の無い商品は値の条件と照らさず、出すかどうかだけ。
///
/// **当たらない時**：欄やソフトが無い（宣言から外した・消した）・欄を読み終えていない（起動の裏の読み込みの途中・<c>search</c> を付けた直後）・
/// まだ作っていない型。この時は除く時も当たらない（「記録の無い商品」も、無いとは言えないので出さない）。
/// 画面の Unity プロジェクトの中身の条件が、調べ終えるまで「入っていない」と見るのと同じく、分かるまで当てない。
///
/// 状態は型を持たない（宣言で決まる）ので、同じ欄を型ごとに読み分ける：<see cref="SearchModuleState.Min"/>・<see cref="SearchModuleState.Max"/> は
/// 数か日付の字、<see cref="SearchModuleState.Items"/> は積んだ値か、文字・URL の「含む」の字（全部。畳むと空の字は除く）
/// </summary>
/// <param name="min">数の下限（null は制限しない）。</param>
/// <param name="max">数の上限（null は制限しない）。</param>
/// <param name="minText">効かせた下限の字（日付は照らす時に読む。年の無い日付は今日で決まるため）。効かせていない・空は null。</param>
/// <param name="maxText">効かせた上限の字。</param>
/// <param name="boolKey">真偽で選んだ物（<see cref="YesKey"/>・<see cref="NoKey"/>・<see cref="SearchModuleConditions.BothKey"/>）。</param>
/// <param name="choices">選択肢・文字の一覧・avatarList で積んだ値（avatarList は対応アバターと同じ鍵）。文字・URL は「含む」の字（畳むと空の字は除く）。</param>
/// <param name="matchAll">積んだ値を全部満たすか（選択肢は1つの商品の値が1つなので、2つ以上を AND にすると当たらない）。</param>
/// <param name="ignoreOutliers">
/// 数の欄の「外れ値を無視」（状態の <see cref="SearchModuleState.IgnoreOutliers"/>）。宣言が外れ値を許す欄（<see cref="OutlierFenceOf"/>）でだけ効き、
/// 外れ値の商品は当たらず、除く時も出さない（価格の条件と同じ。ユーザ判断 2026-12-02）。
/// </param>
public sealed class ExtensionCondition(
    string ns,
    string key,
    double? min,
    double? max,
    string? minText,
    string? maxText,
    string boolKey,
    IReadOnlyList<string> choices,
    bool matchAll,
    bool showMatched,
    bool showUnspecified,
    bool ignoreOutliers = false) : ItemCondition
{
    /// <summary>真偽の「はい」（状態の <see cref="SearchModuleState.Choice"/>）。欄は <see cref="SearchModuleState.Fields"/> の1つ目に <c>名前空間/欄</c> で書く。</summary>
    public const string YesKey = "yes";

    public const string NoKey = "no";

    private ExtensionSearchField? _field;
    private DateOnly? _since;
    private DateOnly? _till;
    private IReadOnlyList<string> _needles = [];
    private double? _fence;

    // avatarList の積んだ値ごとの、当たるアバターの ID の集まり（共通素体は仲間を広げておく。照らす度に引かない）
    private IReadOnlyList<IReadOnlySet<string>> _avatarTargets = [];

    public string Namespace { get; } = ns;

    public string Key { get; } = key;

    /// <summary>
    /// 検索の条件に使える型か（画面のメニュー・部品と、Core の照らし方で同じ物を見る）。
    /// 表は「どれかの行が合う」の形が決まっていないので外す（spec の表）
    /// </summary>
    public static bool IsSearchable(string? type) => type is ExtensionFieldTypes.Number or ExtensionFieldTypes.Bool or ExtensionFieldTypes.Choice
        or ExtensionFieldTypes.Date or ExtensionFieldTypes.TextList or ExtensionFieldTypes.AvatarList or ExtensionFieldTypes.Text or ExtensionFieldTypes.Url;

    /// <summary>状態の <see cref="SearchModuleState.Fields"/> に書く形（<c>名前空間/欄</c>。名前空間に <c>/</c> は入らない）。</summary>
    public static string Reference(string ns, string key) => $"{ns}/{key}";

    /// <summary><see cref="Reference"/> の形を分ける。形が合わなければ null。</summary>
    public static (string Namespace, string Key)? ParseReference(string? reference)
        => reference?.IndexOf('/') is > 0 and var slash && slash < reference.Length - 1
            ? (reference[..slash], reference[(slash + 1)..])
            : null;

    /// <summary>保存の形から作る（<see cref="SearchModuleConditions.From"/>）。欄の書いていない状態は、どの欄にも無い名前として当たらない。</summary>
    public static ExtensionCondition From(SearchModuleState state)
    {
        var (ns, key) = ParseReference(state.Fields.FirstOrDefault()) ?? (string.Empty, string.Empty);
        var showUnspecified = state.ShowUnspecified;
        return new ExtensionCondition(
            ns,
            key,
            state.MinEnabled ? ParseDouble(state.Min) : null,
            state.MaxEnabled ? ParseDouble(state.Max) : null,
            state.MinEnabled && !string.IsNullOrWhiteSpace(state.Min) ? state.Min : null,
            state.MaxEnabled && !string.IsNullOrWhiteSpace(state.Max) ? state.Max : null,
            state.Choice is YesKey or NoKey ? state.Choice : SearchModuleConditions.BothKey,
            state.Items,
            state.MatchAll,
            state.ShowMatched || !showUnspecified,
            showUnspecified,
            state.IgnoreOutliers);
    }

    /// <summary>
    /// 数の欄の外れ値の境（この値以上が外れ値）。宣言に <c>ignoreOutliers: true</c> があり、<c>max</c> が無い数の欄だけ（max があれば右端はそれで決まり、
    /// 画面のチェックも押せない）。境は欄の記録のある値の全部から決める（絞る前。画面のスライダの「外れ値（Ng以上）」と同じ物を照らす）。
    /// 値が無い・基準が0以下なら null（外れ値なし。価格と同じ <see cref="Outliers.UpperFence(IEnumerable{double})"/>）
    /// </summary>
    public static double? OutlierFenceOf(ExtensionSearchField field)
        => field.Field.Type == ExtensionFieldTypes.Number && field.Field.IgnoreOutliers == true && field.Field.Max is null && field.Values is { } values
            ? Outliers.UpperFence(values.Values.OfType<double>())
            : null;

    /// <summary>状態に書く数（小数も、言語の設定によらず同じ字にする）。</summary>
    public static string FormatDouble(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>
    /// 状態の数を読む。画面の欄に打った字（全角・「1,000」）も、ほかの範囲の条件と同じく畳んでから読む。
    /// 畳むのは部品ではなくここ：状態には打った字のまま入り、保存した検索・API も同じ関数で読むので、部品だけで畳むと結果が食い違う
    /// </summary>
    public static double? ParseDouble(string? text)
        => double.TryParse(SearchModuleConditions.Fold(text), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;

    /// <summary>
    /// 文字の一覧の値が積んだ値と同じか。外のソフトが書いた値なので、選択肢と同じく字のまま比べる
    /// （画面の候補・件数・API の facets も同じ比べ方にして、件数と結果を食い違わせない）
    /// </summary>
    public static bool SameText(string value, string chosen) => string.Equals(value, chosen, StringComparison.Ordinal);

    /// <summary>
    /// avatarList の積んだ値1つで当たるアバターの ID（対応アバターの条件と同じ鍵）。アバターの札はその ID、
    /// 共通素体の札は仲間のアバター全部（対応アバターの条件で、素体の札が仲間に対応する商品へ広がるのと同じ）。頭の無い値は ID と読む（API の values）
    /// </summary>
    public static IReadOnlySet<string> AvatarTargets(string chosen, AvatarCompatibilityIndex compatibility)
        => chosen.StartsWith(SearchModuleConditions.AvatarKey, StringComparison.Ordinal)
            ? new HashSet<string>(StringComparer.Ordinal) { chosen[SearchModuleConditions.AvatarKey.Length..] }
            : chosen.StartsWith(SearchModuleConditions.BaseKey, StringComparison.Ordinal)
                ? compatibility.MembersOf(chosen[SearchModuleConditions.BaseKey.Length..]).ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal) { chosen };

    /// <summary>材料の中の欄を引く。照らせない時（上の「当たらない時」）は null にする。日付の境・含む字・アバターの仲間はここで1回だけ読む</summary>
    public override void Prepare(SearchModuleContext context)
    {
        var field = context.Extensions.Field(Namespace, Key);
        _field = field is { IsLoaded: true, Values: not null } && IsSearchable(field.Field.Type) ? field : null;
        _fence = ignoreOutliers && _field is { } held ? OutlierFenceOf(held) : null;
        switch (_field?.Field.Type)
        {
            case ExtensionFieldTypes.Date:
                // 読めない字は制限しない（公開日の条件で、読めない境が手元の端を指して何も外さないのと同じ結果）
                var today = DateOnly.FromDateTime(context.Now.LocalDateTime);
                _since = minText is null ? null : DateText.Parse(minText, isEnd: false, today);
                _till = maxText is null ? null : DateText.Parse(maxText, isEnd: true, today);
                break;
            case ExtensionFieldTypes.Text or ExtensionFieldTypes.Url:
                // 検索欄の文字と同じ畳み方（全角半角・大文字小文字を気にせず打てる）。2026-12-05 までは1つ目の字だけを読み、2つ目以降を無視していた。
                // 畳むと空の字は除く：画面の空の欄・API の空の字を「何でも含む」と読むと、OR では全部を通してしまう
                _needles = choices.Select(chosen => SearchQuery.Normalize(chosen?.Trim())).Where(needle => needle.Length > 0).ToList();
                break;
            case ExtensionFieldTypes.AvatarList:
                _avatarTargets = choices.Select(chosen => AvatarTargets(chosen, context.Compatibility)).ToList();
                break;
        }
    }

    /// <summary>照らせない欄か（画面が「この条件の欄はありません」などを出す時に使う）。<see cref="Prepare"/> の後に読む。</summary>
    public bool IsUnavailable => _field is null;

    /// <summary>
    /// 範囲の欄（数・日付）か。同じ欄の範囲どうしは和集合でつなぐ（<see cref="SearchModuleConditions.OrGroupKey"/>。公開日・価格と同じ）。<see cref="Prepare"/> の後に読む。
    /// 欄を照らせない時（読み込みの途中・API の書き出しで材料が無い）は、境の字を持つかで見る（読み終える前と後で書き出す式が変わらないように。
    /// 数で読めるかで見ると、日付の字の条件が読み込みの前だけ AND になる）
    /// </summary>
    public bool IsRange => _field is { } prepared
        ? prepared.Field.Type is ExtensionFieldTypes.Number or ExtensionFieldTypes.Date
        : minText is not null || maxText is not null;

    /// <summary>
    /// 両方を出し、値でも絞らない時だけ、何も絞らない（条件「最近」と同じ）。「記録のある商品」だけの時は、値で絞らなくても記録の無い商品が外れる。
    /// 照らせない欄は、何も当たらない条件として効かせる（黙って全部を通すと、欄が無くなった事に気付けない）
    /// </summary>
    public override bool IsActive => _field is null || !(showMatched && showUnspecified && !FiltersValue);

    public override bool Matches(ItemRecord item, SearchModuleContext context)
    {
        if (_field is not { } field)
        {
            return false;
        }

        if (!field.TryGetValue(item.Id, out var value))
        {
            return showUnspecified;
        }

        return showMatched && ValueMatches(field.Field.Type, value);
    }

    /// <summary>
    /// 除く時は、値のある商品のうち、除かない時に当たらない物だけ（範囲・日付の決まり：値の分からない商品は「範囲の外」とは言えない。ユーザ判断 2026-10-01）。
    /// 値の無い商品は除く時も出さない。照らせない欄はどれも出さない。
    /// 無視している外れ値の商品も除く時に出さない（価格で、外れ値だけの商品が「数の分からない商品」として除く側にも出ないのと同じ）
    /// </summary>
    public override bool MatchesExcluded(ItemRecord item, SearchModuleContext context)
        => _field is { } field && field.TryGetValue(item.Id, out var value) && !IsOutlier(value) && !Matches(item, context);

    /// <summary>値が値の条件に当たるか（「記録のある商品」の件数を数える時にも使う）。無視している外れ値は当たらない。<see cref="Prepare"/> の後に呼ぶ。</summary>
    public bool ValueMatches(string type, object value) => type switch
    {
        ExtensionFieldTypes.Number => value is double number && !IsOutlier(number) && (min is null || number >= min) && (max is null || number <= max),
        ExtensionFieldTypes.Date => value is DateOnly date && (_since is null || date >= _since) && (_till is null || date <= _till),
        ExtensionFieldTypes.Bool => value is bool flag && boolKey switch
        {
            YesKey => flag,
            NoKey => !flag,
            _ => true,
        },
        ExtensionFieldTypes.Choice => value is string chosen
            && (choices.Count == 0 || (matchAll ? choices.All(choice => choice == chosen) : choices.Contains(chosen))),
        ExtensionFieldTypes.TextList => value is string[] texts
            && (choices.Count == 0 || (matchAll
                ? choices.All(choice => texts.Any(text => SameText(text, choice)))
                : choices.Any(choice => texts.Any(text => SameText(text, choice))))),
        ExtensionFieldTypes.AvatarList => value is string[] avatars
            && (_avatarTargets.Count == 0 || (matchAll
                ? _avatarTargets.All(targets => avatars.Any(targets.Contains))
                : _avatarTargets.Any(targets => avatars.Any(targets.Contains)))),
        ExtensionFieldTypes.Text or ExtensionFieldTypes.Url => value is string text
            && ContainsNeedles(SearchQuery.Normalize(text)),
        _ => false,
    };

    /// <summary>
    /// 無視している外れ値か。上限を書いていても外す（価格と同じ：上限を境より上に置いても、外れ値は照らす数に入らない）。
    /// 条件が何も絞らない時（<see cref="IsActive"/> が false。価格で境を効かせていない時と同じ）は照らされないので、外れ値も出る
    /// </summary>
    private bool ContainsNeedles(string normalized)
        => _needles.Count == 0 || (matchAll
            ? _needles.All(needle => normalized.Contains(needle, StringComparison.Ordinal))
            : _needles.Any(needle => normalized.Contains(needle, StringComparison.Ordinal)));

    private bool IsOutlier(object value) => _fence is { } fence && value is double number && number >= fence;

    private bool FiltersValue => _field?.Field.Type switch
    {
        ExtensionFieldTypes.Number => min is not null || max is not null,
        ExtensionFieldTypes.Date => _since is not null || _till is not null,
        ExtensionFieldTypes.Bool => boolKey != SearchModuleConditions.BothKey,
        ExtensionFieldTypes.Choice or ExtensionFieldTypes.TextList or ExtensionFieldTypes.AvatarList => choices.Count > 0,
        ExtensionFieldTypes.Text or ExtensionFieldTypes.Url => _needles.Count > 0,
        _ => false,
    };
}

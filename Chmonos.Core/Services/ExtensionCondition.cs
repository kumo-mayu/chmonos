using System.Globalization;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.Core.Services;

/// <summary>
/// ほかのソフトの情報の欄1つで絞る条件（docs/spec/local-api-extensions-search.md「検索の条件」）。照らすのは商品に付けた値だけで、
/// メモリに持つ欄（宣言で <c>search: true</c>）の値を材料（<see cref="SearchModuleContext.Extensions"/>）から引く。
/// 部品は欄の型で決まる：数は範囲（小数も持つので double で照らす）・真偽は三項・選択肢は候補から積む（AND／OR）。
/// 日付・文字・一覧・avatarList・group はまだ作っていない（その型の欄では当たらない）。
///
/// どの型にも「記録のある商品」（<paramref name="showMatched"/>）・「記録の無い商品」（<paramref name="showUnspecified"/>）を持つ
/// （条件「最近」・対応アバターと同じ形。両方外した形は作らない）。値の無い商品は値の条件と照らさず、出すかどうかだけ。
///
/// **当たらない時**：欄やソフトが無い（宣言から外した・消した）・欄を読み終えていない（起動の裏の読み込みの途中・<c>search</c> を付けた直後）・
/// まだ作っていない型。この時は除く時も当たらない（「記録の無い商品」も、無いとは言えないので出さない）。
/// 画面の Unity プロジェクトの中身の条件が、調べ終えるまで「入っていない」と見るのと同じく、分かるまで当てない。
/// </summary>
/// <param name="min">数の下限（null は制限しない）。</param>
/// <param name="max">数の上限（null は制限しない）。</param>
/// <param name="boolKey">真偽で選んだ物（<see cref="YesKey"/>・<see cref="NoKey"/>・<see cref="SearchModuleConditions.BothKey"/>）。</param>
/// <param name="choices">選択肢で積んだ値。</param>
/// <param name="matchAll">積んだ値を全部満たすか（1つの商品の値は1つなので、2つ以上を AND にすると当たらない）。</param>
public sealed class ExtensionCondition(
    string ns,
    string key,
    double? min,
    double? max,
    string boolKey,
    IReadOnlyList<string> choices,
    bool matchAll,
    bool showMatched,
    bool showUnspecified) : ItemCondition
{
    /// <summary>真偽の「はい」（状態の <see cref="SearchModuleState.Choice"/>）。欄は <see cref="SearchModuleState.Fields"/> の1つ目に <c>名前空間/欄</c> で書く。</summary>
    public const string YesKey = "yes";

    public const string NoKey = "no";

    private ExtensionSearchField? _field;

    public string Namespace { get; } = ns;

    public string Key { get; } = key;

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
            state.Choice is YesKey or NoKey ? state.Choice : SearchModuleConditions.BothKey,
            state.Items,
            state.MatchAll,
            state.ShowMatched || !showUnspecified,
            showUnspecified);
    }

    /// <summary>状態に書く数（小数も、言語の設定によらず同じ字にする）。</summary>
    public static string FormatDouble(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>
    /// 状態の数を読む。画面の欄に打った字（全角・「1,000」）も、ほかの範囲の条件と同じく畳んでから読む。
    /// 畳むのは部品ではなくここ：状態には打った字のまま入り、保存した検索・API も同じ関数で読むので、部品だけで畳むと結果が食い違う
    /// </summary>
    public static double? ParseDouble(string? text)
        => double.TryParse(SearchModuleConditions.Fold(text), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;

    /// <summary>材料の中の欄を引く。照らせない時（上の「当たらない時」）は null にする。</summary>
    public override void Prepare(SearchModuleContext context)
    {
        var field = context.Extensions.Field(Namespace, Key);
        _field = field is { IsLoaded: true, Values: not null }
            && field.Field.Type is ExtensionFieldTypes.Number or ExtensionFieldTypes.Bool or ExtensionFieldTypes.Choice
                ? field
                : null;
    }

    /// <summary>照らせない欄か（画面が「この条件の欄はありません」などを出す時に使う）。<see cref="Prepare"/> の後に読む。</summary>
    public bool IsUnavailable => _field is null;

    /// <summary>
    /// 数の欄（範囲）か。同じ欄の範囲どうしは和集合でつなぐ（<see cref="SearchModuleConditions.OrGroupKey"/>）。<see cref="Prepare"/> の後に読む。
    /// 欄を照らせない時（読み込みの途中・API の書き出しで材料が無い）は、下限か上限を持つかで見る（読み終える前と後で書き出す式が変わらないように）
    /// </summary>
    public bool IsRange => _field is { } prepared ? prepared.Field.Type == ExtensionFieldTypes.Number : min is not null || max is not null;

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
    /// 値の無い商品は除く時も出さない。照らせない欄はどれも出さない
    /// </summary>
    public override bool MatchesExcluded(ItemRecord item, SearchModuleContext context)
        => _field is { } field && field.TryGetValue(item.Id, out _) && !Matches(item, context);

    /// <summary>値が値の条件に当たるか（「記録のある商品」の件数を数える時にも使う）。</summary>
    public bool ValueMatches(string type, object value) => type switch
    {
        ExtensionFieldTypes.Number => value is double number && (min is null || number >= min) && (max is null || number <= max),
        ExtensionFieldTypes.Bool => value is bool flag && boolKey switch
        {
            YesKey => flag,
            NoKey => !flag,
            _ => true,
        },
        ExtensionFieldTypes.Choice => value is string chosen
            && (choices.Count == 0 || (matchAll ? choices.All(choice => choice == chosen) : choices.Contains(chosen))),
        _ => false,
    };

    private bool FiltersValue => _field?.Field.Type switch
    {
        ExtensionFieldTypes.Number => min is not null || max is not null,
        ExtensionFieldTypes.Bool => boolKey != SearchModuleConditions.BothKey,
        ExtensionFieldTypes.Choice => choices.Count > 0,
        _ => false,
    };
}

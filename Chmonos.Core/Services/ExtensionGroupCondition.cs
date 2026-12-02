using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.Core.Services;

/// <summary>
/// ほかのソフトの情報で、宣言の <c>group</c> にまとめた欄（選択肢と真偽）を1つの部品で絞る条件
/// （docs/spec/local-api-extensions-search.md「欄をまとめる（group）」）。行は1欄1つで、行どうしは AND。値を選んだ行だけが絞る（「指定なし」の行は状態に書かない）。
///
/// 状態の持ち方：<see cref="SearchModuleState.Choice"/> に <c>名前空間/group</c>（全部の行が「指定なし」でも、どのまとまりかが残るように）、
/// <see cref="SearchModuleState.Fields"/> に値を選んだ行の <c>名前空間/欄</c>、<see cref="SearchModuleState.Items"/> に同じ順でその値
/// （選択肢の値か <see cref="ExtensionCondition.YesKey"/>・<see cref="ExtensionCondition.NoKey"/>）。どれも v1.2.0 にある欄なので、書き戻しても落ちない。
///
/// 「記録のある商品」・「記録の無い商品」の切り替えは部品に1つで、「記録の無い商品」は今の宣言で同じ group のどの欄にも値が無い商品。
///
/// **欄が無い時**：宣言から外した・group から外した・型を変えた行は絞らない（画面は「この欄はありません」と出す）。
/// group の欄が1つも無い（ソフトを消した・group をやめた）時は、単独の欄の条件と同じく何も当てない（黙って全部を通すと、無くなった事に気付けない）。
/// 宣言を読み終える前・欄の値を読み終える前は、分かるまで何も当てない（<see cref="ExtensionCondition"/> と同じ）
/// </summary>
public sealed class ExtensionGroupCondition(
    string ns,
    string group,
    IReadOnlyList<(string Key, string Value)> rows,
    bool showMatched,
    bool showUnspecified) : ItemCondition
{
    // 今の宣言で同じ group の欄（「記録のある／無い」を見る）と、絞る行のうち照らせる物
    private IReadOnlyList<ExtensionSearchField> _members = [];
    private IReadOnlyList<(ExtensionSearchField Field, string Value)> _active = [];
    private bool _unavailable = true;

    public string Namespace { get; } = ns;

    public string Group { get; } = group;

    /// <summary>値を選んだ行（状態に書いた順）。</summary>
    public IReadOnlyList<(string Key, string Value)> Rows { get; } = rows;

    /// <summary>group にまとめられる型か（宣言の検証 <c>invalidGroup</c> と同じ）。</summary>
    public static bool IsGroupable(string? type) => type is ExtensionFieldTypes.Choice or ExtensionFieldTypes.Bool;

    /// <summary>宣言の欄が、この group の行になるか（search を付けた選択肢・真偽で、group の名前が同じ）。</summary>
    public static bool BelongsTo(ExtensionField field, string group)
        => IsGroupable(field.Type) && field.Search == true && string.Equals(field.Group?.Trim(), group, StringComparison.Ordinal);

    /// <summary>今の宣言で、名前空間 <paramref name="ns"/> の group にまとめた欄（宣言の順）。画面の行と、記録のある／無いの判定で同じ物を見る。</summary>
    public static IReadOnlyList<ExtensionSearchField> Members(ExtensionSearchView view, string ns, string group)
        => view.Namespaces.GetValueOrDefault(ns) is { } fields
            ? fields.Values.Where(entry => BelongsTo(entry.Field, group)).OrderBy(entry => entry.Order).ToList()
            : [];

    /// <summary>保存の形から作る。<c>Fields</c> と <c>Items</c> は同じ順の対で、値の空の行・形の合わない行は「指定なし」と読む。</summary>
    public static ExtensionGroupCondition From(SearchModuleState state)
    {
        var (ns, group) = ExtensionCondition.ParseReference(state.Choice) ?? (string.Empty, string.Empty);
        var rows = new List<(string, string)>();
        for (var i = 0; i < state.Fields.Count && i < state.Items.Count; i++)
        {
            if (ExtensionCondition.ParseReference(state.Fields[i]) is var (rowNs, key) && rowNs == ns && !string.IsNullOrEmpty(state.Items[i]))
            {
                rows.Add((key, state.Items[i]));
            }
        }

        var showUnspecified = state.ShowUnspecified;
        return new ExtensionGroupCondition(ns, group, rows, state.ShowMatched || !showUnspecified, showUnspecified);
    }

    public override void Prepare(SearchModuleContext context)
    {
        var view = context.Extensions;
        _members = view.IsReady ? Members(view, Namespace, Group) : [];

        // 読み終えていない欄が1つでもあれば、記録の無い商品も言えないので当てない
        _unavailable = _members.Count == 0 || _members.Any(entry => !entry.IsLoaded || entry.Values is null);
        _active = _unavailable
            ? []
            : Rows.Select(row => (Field: _members.FirstOrDefault(entry => entry.Field.Key == row.Key), row.Value))
                .Where(row => row.Field is not null)
                .Select(row => (row.Field!, row.Value))
                .ToList();
    }

    /// <summary>照らせないか（group の欄が無い・読み込みの途中）。<see cref="Prepare"/> の後に読む。</summary>
    public bool IsUnavailable => _unavailable;

    /// <summary>両方を出し、どの行も絞らない時だけ、何も絞らない。照らせない時は何も当たらない条件として効かせる。</summary>
    public override bool IsActive => _unavailable || !(showMatched && showUnspecified && _active.Count == 0);

    public override bool Matches(ItemRecord item, SearchModuleContext context)
    {
        if (_unavailable)
        {
            return false;
        }

        if (!HasAnyValue(item.Id))
        {
            return showUnspecified;
        }

        return showMatched && _active.All(row => RowMatches(row.Field, row.Value, item.Id));
    }

    /// <summary>除く時は、どれかの欄に値のある商品のうち、除かない時に当たらない物だけ（単独の欄の条件と同じ決まり）。</summary>
    public override bool MatchesExcluded(ItemRecord item, SearchModuleContext context)
        => !_unavailable && HasAnyValue(item.Id) && !Matches(item, context);

    /// <summary>行1つが商品の値に当たるか（値の無い商品は当たらない）。</summary>
    public static bool RowMatches(ExtensionSearchField field, string value, string itemId)
        => field.TryGetValue(itemId, out var held) && field.Field.Type switch
        {
            ExtensionFieldTypes.Bool => held is bool flag && (value == ExtensionCondition.YesKey ? flag : value == ExtensionCondition.NoKey && !flag),
            ExtensionFieldTypes.Choice => held is string chosen && chosen == value,
            _ => false,
        };

    private bool HasAnyValue(string itemId) => _members.Any(entry => entry.TryGetValue(itemId, out _));
}

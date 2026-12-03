using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.Query.Search;

/// <summary>
/// まだ読めていない拡張の欄1つ（一覧・検索・件数の答えの <c>extensionsUnavailable</c>。docs/spec/local-api-extensions-search.md「メモリに持つ欄」）。
/// 読めていない欄は値を省き・条件に当てず・0件で数えるので、この印が無いと「値が無い」と見分けられない（ユーザ判断 2026-12-03）
/// </summary>
/// <param name="Field">畳んだ <c>名前空間/欄</c>（facets でも <c>extension:</c> を付けない）。</param>
/// <param name="Reason">
/// <see cref="ExtensionUnavailableReasons.Loading"/>（待てば読み終える）か <see cref="ExtensionUnavailableReasons.Failed"/>（起動し直すまで読まない）。
/// 使い手の動き（待って問い直すか、諦めるか）が変わるので分ける
/// </param>
public sealed record ExtensionUnavailable(string Field, string Reason);

/// <summary><see cref="ExtensionUnavailable.Reason"/> の値。</summary>
public static class ExtensionUnavailableReasons
{
    public const string Loading = "loading";
    public const string Failed = "failed";

    public static IReadOnlyList<string> All { get; } = [Loading, Failed];
}

/// <summary>
/// 頼まれた拡張の欄のうち、まだ読めていない物を集める。判定は、その欄を使う所の「当たらない」判定とそろえる
/// （値の欄は <c>Values</c>、編集状況の欄は <c>Filled</c>、group は今の宣言のまとまりの欄）。頼まれていない欄の状態は書かない
/// </summary>
internal sealed class ExtensionAvailability(SearchModuleContext context)
{
    private readonly ExtensionSearchView _view = context.Extensions;
    private readonly SortedDictionary<string, string> _found = new(StringComparer.Ordinal);
    private readonly HashSet<string> _visitedSaved = new(StringComparer.Ordinal);

    /// <summary>集めた物（欄の名前の順）。無ければ null（答えに欄ごと書かない）。</summary>
    public IReadOnlyList<ExtensionUnavailable>? Result
        => _found.Count == 0 ? null : _found.Select(pair => new ExtensionUnavailable(pair.Key, pair.Value)).ToList();

    /// <summary>一覧・検索の <c>include=extensions</c> が入れる欄（メモリに値を持つ欄）のうち、読み終えていない物。</summary>
    public void AddHeld()
    {
        foreach (var (ns, fields) in _view.Namespaces)
        {
            foreach (var (key, field) in fields)
            {
                if (field is { Values: not null, IsLoaded: false })
                {
                    Add(ns, key, field);
                }
            }
        }

        // 宣言を読み終える前は、どの欄があるかも分からず、名前を挙げられない（外から使う API は起動の読み込みを待つので、起動の読み込みが失敗した時だけ）
    }

    /// <summary>値を見る欄（include・facets・条件 extension）1つ。宣言を読み終えて無い欄・editable だけの欄は、読めていないのではないので書かない。</summary>
    public void AddValueField(string ns, string key)
    {
        var field = _view.Field(ns, key);
        if (field is { Values: not null, IsLoaded: false } || (field is null && !_view.IsReady))
        {
            Add(ns, key, field);
        }
    }

    /// <summary>条件1つ（保存の形）。保存した検索は中の有効な条件をたどる（輪は1度たどった名前で止める）。</summary>
    public void AddCondition(SearchModuleState? state)
    {
        if (state is null || !state.Enabled || !Enum.TryParse<SearchModuleKind>(state.Kind, out var kind))
        {
            return;
        }

        switch (kind)
        {
            case SearchModuleKind.Extension:
                if (ExtensionCondition.ParseReference(state.Fields.FirstOrDefault()) is var (ns, key))
                {
                    AddValueField(ns, key);
                }

                break;

            case SearchModuleKind.ExtensionGroup:
                // 宣言を読み終える前は group の欄が分からない（欄でない group の名前は一覧に混ぜない）
                if (_view.IsReady && ExtensionCondition.ParseReference(state.Choice) is var (groupNs, group))
                {
                    foreach (var member in ExtensionGroupCondition.Members(_view, groupNs, group))
                    {
                        if (!member.IsLoaded)
                        {
                            Add(groupNs, member.Field.Key, member);
                        }
                    }
                }

                break;

            case SearchModuleKind.Unedited:
                foreach (var name in state.Fields)
                {
                    if (EditFieldsMissing.ParseExtensionKey(name) is var (editableNs, editableKey))
                    {
                        var field = _view.Field(editableNs, editableKey);
                        if (field is { Filled: not null, IsLoaded: false } || (field is null && !_view.IsReady))
                        {
                            Add(editableNs, editableKey, field);
                        }
                    }
                }

                break;

            case SearchModuleKind.SavedSearch:
                var savedName = state.Items.FirstOrDefault()?.Trim() ?? string.Empty;
                if (_visitedSaved.Add(savedName) && SavedSearches.Find(context.SavedSearches, savedName) is { } entry)
                {
                    foreach (var inner in entry.Modules)
                    {
                        AddCondition(inner);
                    }
                }

                break;
        }
    }

    private void Add(string ns, string key, ExtensionSearchField? field)
        => _found[ExtensionCondition.Reference(ns, key)] = field is { IsFailed: true } || _view.HasFailed
            ? ExtensionUnavailableReasons.Failed
            : ExtensionUnavailableReasons.Loading;
}

using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.Query.Search;

/// <summary>
/// 外から送られた検索の式（<c>GET /v1/saved-searches</c> の <c>search</c> と同じ形）を、保存した検索の1件へ戻す（外から使う API の保存した検索の書き込み・2026-12-04。
/// docs/spec/local-api-saved-searches.md）。<see cref="SavedSearchExport"/> の逆向き。
///
/// **<see cref="SavedSearchExport"/> が出す形だけを受ける。**保存の形は「文字1つと条件の並びを AND でつなぐ」だけで、木を持たない。
/// 書き出しは並びを組み直す（同じ範囲・日付の種類は or にまとめる・絞らない条件は落とす・除くを持たない種類の除くは読まない）ので、
/// それ以外の形を並びへ置くと、読み直した時に送った条件と違う条件（たいてい広い）になる。例：<c>and: [price A, price B]</c> は2つの条件として並び、読むと or。
/// そこで、戻した1件をもう一度書き出し、送った式（葉ごとに書き出しの書き方へ揃えた物）と同じでなければ 400 で断る。黙って広げない
/// </summary>
public static class SavedSearchImport
{
    private const string Code = "unsupportedSearch";

    /// <summary>
    /// 式を保存の形の中身（文字・照らし方・条件の並び）にする。名前・フォルダ・表示順などは呼ぶ側が付ける。
    /// 戻せない形・値は <see cref="QueryException"/>（400）
    /// </summary>
    public static SearchHistoryEntry ToEntry(SavedSearchQuery? search, SearchModuleContext context)
    {
        var where = search?.Where;
        var textOptions = search?.TextOptions;
        if (where is not null)
        {
            // 一番上の節も1つだけ（and と並べた not などを黙って落とすと、送った物より広い検索を残す）
            RequireOneOf(where);
        }

        var top = where is null ? [] : where.And ?? [where];
        if (where?.And is { Count: 0 })
        {
            throw Unsupported("and が空です。何も絞らないときは where を省いてください。");
        }

        string? text = null;
        var modules = new List<SearchModuleState>();
        var expected = new List<SearchExpression>();
        foreach (var node in top)
        {
            RequireOneOf(node);
            if (node.Text is { } leafText)
            {
                if (text is not null)
                {
                    throw Unsupported("text は1つまでです（保存した検索の検索文字列は1つ）。");
                }

                text = leafText.Trim();
                if (text.Length == 0)
                {
                    throw Unsupported("text が空です。");
                }

                expected.Add(new SearchExpression { Text = text });
            }
            else if (node.Condition is { } condition)
            {
                var state = ConditionKinds.ToState(condition);
                modules.Add(state);
                expected.Add(Normalized(state, context));
            }
            else if (node.Not is { } not)
            {
                RequireOneOf(not);
                if (not.Condition is null)
                {
                    throw Unsupported("not の中は条件（condition）1つだけにしてください（保存した検索の「除く」）。");
                }

                var state = ConditionKinds.ToState(not.Condition);
                if (!SearchModuleConditions.SupportsExclude(Enum.Parse<SearchModuleKind>(state.Kind)))
                {
                    throw Unsupported($"{not.Condition.Kind} は除けません（not は付けられません）。");
                }

                state = state with { Exclude = true };
                modules.Add(state);
                expected.Add(Normalized(state, context));
            }
            else if (node.Or is { } or)
            {
                // 保存の形で or を持てるのは、同じ範囲・日付の種類（同じ欄の範囲）の「どれかに当たる」だけ
                if (or.Count < 2 || or.Any(member => member.Condition is null || member.And is not null || member.Or is not null || member.Not is not null || member.Text is not null))
                {
                    throw Unsupported("or は、同じ範囲・日付の種類の条件（condition）を2つ以上並べた形だけを保存できます。");
                }

                var members = new List<SearchExpression>();
                foreach (var member in or)
                {
                    var state = ConditionKinds.ToState(member.Condition!);
                    modules.Add(state);
                    members.Add(Normalized(state, context));
                }

                expected.Add(new SearchExpression { Or = members });
            }
            else
            {
                throw Unsupported("and の中に and は書けません（保存した検索は1段の AND だけ）。");
            }
        }

        if (text is null && textOptions is not null)
        {
            throw Unsupported("textOptions は text を書いたときだけ書けます。");
        }

        var targets = textOptions?.Targets?.Distinct(StringComparer.Ordinal).ToList() ?? [];
        foreach (var target in targets)
        {
            if (!SearchQuery.FieldNames.ContainsKey(target))
            {
                throw QueryException.Invalid("unknownTarget", $"知らない対象です: {target}（{string.Join("・", SearchQuery.FieldNames.Keys)}）");
            }
        }

        // 照らし方を省いたら検索の既定（POST /v1/search と同じ：対象は既定・区別しない・かなは区別する）
        var options = textOptions ?? new TextOptionsRequest();
        var entry = new SearchHistoryEntry
        {
            Text = text ?? string.Empty,
            Targets = targets,
            CaseSensitive = options.CaseSensitive,
            WidthSensitive = options.WidthSensitive,
            KanaInsensitive = !options.KanaSensitive,
            Modules = modules,
        };

        var (exported, unconverted) = SavedSearchExport.Of(entry, context);
        if (unconverted.Count > 0)
        {
            throw Unsupported($"保存の形に書けない条件があります: {string.Join("・", unconverted.Select(part => part.Kind))}");
        }

        var expectedQuery = new SavedSearchQuery(
            expected.Count switch { 0 => null, 1 => expected[0], _ => new SearchExpression { And = expected } },
            text is null ? null : options with { Targets = targets.Count > 0 ? targets : null });
        var json = QueryJson.Context;
        if (JsonSerializer.Serialize(exported, json.SavedSearchQuery) != JsonSerializer.Serialize(expectedQuery, json.SavedSearchQuery))
        {
            throw Unsupported(
                "この形では保存できません。保存すると条件の形が変わり、送った条件と違う物に当たります"
                + "（text は先頭・同じ範囲や日付の種類は or で1つにまとめる・除く物は not で後ろ・絞らない条件は書かない）。"
                + $"保存すると次の形になります: {JsonSerializer.Serialize(exported, json.SavedSearchQuery)}");
        }

        return entry;
    }

    /// <summary>条件1つを書き出しの書き方へ揃える（省いた既定を埋める）。絞らない条件は書き出しで落ちるので断る</summary>
    private static SearchExpression Normalized(SearchModuleState state, SearchModuleContext context)
        => SavedSearchExport.Of(new SearchHistoryEntry { Modules = [state] }, context).Query.Where
            ?? throw Unsupported($"{ConditionKinds.All.FirstOrDefault(pair => pair.Kind.ToString() == state.Kind).Name ?? state.Kind} の条件が何も絞っていません。絞らない条件は書かないでください。");

    /// <summary>式の1つの節に書けるのは1つだけ（検索の式と同じ決まり）。</summary>
    private static void RequireOneOf(SearchExpression node)
    {
        var count = (node.And is null ? 0 : 1) + (node.Or is null ? 0 : 1) + (node.Not is null ? 0 : 1) + (node.Text is null ? 0 : 1) + (node.Condition is null ? 0 : 1);
        if (count != 1)
        {
            throw QueryException.Invalid("invalidExpression", "式の1つの節には and・or・not・text・condition のどれか1つだけを書いてください。");
        }
    }

    private static QueryException Unsupported(string message) => QueryException.Invalid(Code, message);
}

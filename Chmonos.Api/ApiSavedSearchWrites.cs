using System.Text.Json;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Chmonos.Query;
using Chmonos.Query.Search;

namespace Chmonos.Api;

/// <summary>
/// 保存した検索の書き込み（ユーザ判断 2026-12-04「1-7は全部足しても良い」の 2。docs/spec/local-api-saved-searches.md）。種類は <see cref="ApiWriteKinds.SavedSearches"/>。
/// 書き込みは全部 <see cref="UiCommand.ChangeSavedSearches"/>（画面と同じ。変え方を関数で渡し、錠の中で今の並びに当てる）。
/// 「同じ名前か」「まだあるか」も**その関数の中で**見る：<see cref="SavedSearches.Add"/> は同じ名前を置き換え、<see cref="SavedSearches.Rename"/> は重なると黙って何もしないので、
/// 錠の外で確かめただけだと、確かめた後に同じ名前ができた時に、足すが確かめの無い上書きになる（画面の輪の断りと同じ形）。
/// 消すは元に戻せないので確かめの窓を通す。名前は消した後に別の物へ付け直せる（改変の ID と違う）ので、窓の前後で「名前がある」ではなく「中身が同じ」を見る
/// </summary>
internal static partial class ApiEndpoints
{
    /// <summary>画面へ知らせる種類。名前の変更は前と後の名前を Ids に入れて別の種類で知らせる（画面の今の条件「保存した検索」を付いていかせる）。</summary>
    private const string SavedSearchesKind = "savedSearches";

    private const string SavedSearchesRenamed = "savedSearchesRenamed";

    /// <summary>名前・フォルダの長さ。画面の名前の欄（SavedSearchNameDialogViewModel.MaxNameLength）と同じ</summary>
    private const int MaxSavedSearchName = 100;

    private static void MapSavedSearchWrites(WebApplication app)
    {
        var json = QueryJson.Context;

        app.MapPost("/v1/saved-searches", async (ApiState state, ApiWriter writer, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.SavedSearchAddRequest);
            writer.Guard(context, ApiWriteKinds.SavedSearches);
            var name = SavedSearchName(body.Name, "name");
            var folder = string.IsNullOrWhiteSpace(body.Folder) ? null : SavedSearchName(body.Folder, "folder");
            if (body.Sort is { ValueKind: not JsonValueKind.Null })
            {
                throw QueryException.Invalid("sortNotAccepted", "sort は受けません（表示順の名前は画面の言い方です）。足した保存した検索は表示順を含めず、呼び出しても今の表示順のままです。");
            }

            ResultView? view = body.View switch
            {
                null => null,
                "card" => ResultView.Card,
                "list" => ResultView.List,
                _ => throw QueryException.Invalid("invalidView", "view は card か list です（省くと含めない）。"),
            };

            // 表示順は含めない（KeepSort）。立てないと、読む口は null の表示順を「入手日が新しい順」と言い、呼び出すと人の今の表示順を戻してしまう
            var now = state.Clock();
            var entry = SavedSearchImport.ToEntry(body.Search, state.Snapshot.ConditionContext(now)) with
            {
                Name = name, View = view, KeepSort = true, KeepView = view is null, UsedAt = now,
            };

            (IReadOnlyList<SearchHistoryEntry> Next, string? Refused) Add(IReadOnlyList<SearchHistoryEntry> list)
            {
                if (SavedSearches.Find(list, name) is not null)
                {
                    return (list, "taken");
                }

                // フォルダは足した後に移す（今あるフォルダの綴りに寄せる。大文字と小文字だけ違うフォルダを2つ作らない）
                var next = SavedSearches.Add(list, entry);
                next = folder is null ? next : SavedSearches.MoveToFolder(next, name, folder);
                return SavedSearchReferences.InCycle(next, name) ? (list, "cycle") : (next, null);
            }

            // 先に今の記録で断る（断る時に何も書かない・画面へ知らせない）。錠の中でもう一度見る（確かめた後に同じ名前ができても置き換えない）
            ThrowRefused(Add(state.Store.SavedSearches.Load().Entries).Refused, name, null);
            string? refused = null;
            var busy = await ChangeSavedAsync(state, writer, SavedSearchesKind, [name], list =>
            {
                (var next, refused) = Add(list);
                return next;
            }, context.RequestAborted);
            ThrowRefused(refused, name, null);
            return SavedAnswer(state, busy, name, StatusCodes.Status201Created);
        })
            .Takes<SavedSearchAddRequest>().Answers<SavedSearchRef>(
                "保存した検索を足す（末尾。search は GET /v1/saved-searches の search と同じ形で、保存の形に戻せない式は 400 unsupportedSearch。sort は受けない。同じ名前は 409 savedSearchNameTaken。201。書き込み）")
            .Produces<SavedSearchRef>(201);

        app.MapPut("/v1/saved-searches/name", async (ApiState state, ApiWriter writer, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.SavedSearchRenameRequest);
            writer.Guard(context, ApiWriteKinds.SavedSearches);
            var name = SavedSearchName(body.Name, "name");
            var newName = SavedSearchName(body.NewName, "newName");
            var current = RequireSaved(state.Store.SavedSearches.Load().Entries, name).Name!.Trim();
            if (string.Equals(current, newName, StringComparison.Ordinal))
            {
                return SavedAnswer(state, null, current, StatusCodes.Status200OK);
            }

            // 大文字と小文字だけを変えるのは同じ物の名前の変更（Core の Rename も通す）。先に今の記録で、続けて錠の中でもう一度見る
            string? Refusal(IReadOnlyList<SearchHistoryEntry> list)
                => SavedSearches.Find(list, name) is null ? "missing"
                    : !SavedSearches.SameName(name, newName) && SavedSearches.Find(list, newName) is not null ? "taken"
                    : null;

            ThrowRefused(Refusal(state.Store.SavedSearches.Load().Entries), newName, name);
            string? refused = null;
            var busy = await ChangeSavedAsync(state, writer, SavedSearchesRenamed, [current, newName], list =>
            {
                refused = Refusal(list);
                return refused is null ? SavedSearches.Rename(list, name, newName) : list;
            }, context.RequestAborted);
            ThrowRefused(refused, newName, name);
            return SavedAnswer(state, busy, newName, StatusCodes.Status200OK);
        })
            .Takes<SavedSearchRenameRequest>().Answers<SavedSearchRef>(
                "保存した検索の名前を変える（ほかの保存した検索の条件 savedSearch の名前も付いていく。今ある名前を指すと 409 savedSearchNameTaken。書き込み）");

        app.MapPut("/v1/saved-searches/folder", async (ApiState state, ApiWriter writer, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.SavedSearchFolderRequest);
            writer.Guard(context, ApiWriteKinds.SavedSearches);
            var name = SavedSearchName(body.Name, "name");
            var folder = string.IsNullOrWhiteSpace(body.Folder) ? null : SavedSearchName(body.Folder, "folder");
            RequireSaved(state.Store.SavedSearches.Load().Entries, name);
            string? refused = null;
            var busy = await ChangeSavedAsync(state, writer, SavedSearchesKind, [name], list =>
            {
                refused = SavedSearches.Find(list, name) is null ? "missing" : null;
                return refused is null ? SavedSearches.MoveToFolder(list, name, folder) : list;
            }, context.RequestAborted);
            ThrowRefused(refused, name, name);
            return SavedAnswer(state, busy, name, StatusCodes.Status200OK);
        })
            .Takes<SavedSearchFolderRequest>().Answers<SavedSearchRef>(
                "保存した検索をフォルダへ移す（folder が null か空ならフォルダの外へ。無いフォルダは作る。移した先の最後に置く。書き込み）");

        app.MapPut("/v1/saved-searches/order", async (ApiState state, ApiWriter writer, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.SavedSearchNamesRequest);
            writer.Guard(context, ApiWriteKinds.SavedSearches);
            var names = SavedSearchNamesOf(body.Names, batch: false);
            var stored = state.Store.SavedSearches.Load().Entries;
            foreach (var name in names)
            {
                RequireSaved(stored, name);
            }

            var busy = await ChangeSavedAsync(state, writer, SavedSearchesKind, names, list => SavedSearches.Reorder(list, names), context.RequestAborted);
            return busy is not null
                ? Results.Json(new AcceptedAnswer(busy), json.AcceptedAnswer, statusCode: StatusCodes.Status202Accepted)
                : ApiHost.Json(SavedSearchApiList.Page(state.Snapshot, null, null, state.Clock()), json.SavedSearchPage);
        })
            .Takes<SavedSearchNamesRequest>().Answers<SavedSearchPage>(
                "保存した検索を並べ替える（書いた名前を先頭から書いた順に。書かなかった物は後ろに今の順で残る。答えは一覧の1ページ目。書き込み）");

        app.MapPost("/v1/saved-searches/delete", async (ApiState state, ApiWriter writer, ApiClientRequests requests, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.SavedSearchNamesRequest);
            writer.Guard(context, ApiWriteKinds.SavedSearches);
            var names = SavedSearchNamesOf(body.Names, batch: true);
            var stored = state.Store.SavedSearches.Load().Entries;

            // 頼まれた時の中身を控える。窓の前後で同じ名前の物が別の中身に替わっていたら、人が見た物と違うので消さない
            var seen = names.ToDictionary(name => name, name => Print(RequireSaved(stored, name)), StringComparer.Ordinal);
            var lines = names.Select(name => SavedDeleteLine(stored, RequireSaved(stored, name))).ToList();
            return await ConfirmedAsync(
                requests, context, ApiWriteKinds.SavedSearches,
                $"次の {names.Count} 件の保存した検索を削除します。元に戻せません。", lines,
                () =>
                {
                    ChangedSince(state.Store.SavedSearches.Load().Entries, seen);
                    return Task.CompletedTask;
                },
                async () =>
                {
                    // 照らし直しと消すを同じ錠の中で行う（照らした後・消す前に、ほかの所から同じ名前が付け直されても消さない）
                    QueryException? changed = null;
                    var command = new UiCommand.ChangeSavedSearches(saved =>
                    {
                        try
                        {
                            ChangedSince(saved.Entries, seen);
                        }
                        catch (QueryException problem)
                        {
                            changed = problem;
                            return saved;
                        }

                        return new SavedSearchList { Entries = names.Aggregate(saved.Entries, SavedSearches.Remove) };
                    });
                    var busy = await writer.RunManyAsync([command], SavedSearchesKind, names, [state.Paths.SavedSearchesFile]);
                    return changed is not null ? throw changed : busy;
                },
                Results.NoContent);
        })
            .Takes<SavedSearchNamesRequest>().Produces(204).Produces<ConfirmStatus>(202)
            .WithSummary("保存した検索を消す（200件まで。元に戻せないので Chmonos の画面で1回確認する：202 と confirmId を返し、結果は /v1/confirms/{confirmId}。信頼したソフトはその場で行い 204。書き込み）");
    }

    /// <summary>保存した検索を1回変える（関数は錠の中で今の並びに当てる）。写しの読み直しまで済ませ、取り込みの途中なら途中の種類を返す</summary>
    private static async Task<string?> ChangeSavedAsync(
        ApiState state, ApiWriter writer, string kind, IReadOnlyList<string> names,
        Func<IReadOnlyList<SearchHistoryEntry>, IReadOnlyList<SearchHistoryEntry>> change, CancellationToken cancellationToken)
        => await writer.RunAsync(
            new UiCommand.ChangeSavedSearches(saved => new SavedSearchList { Entries = change(saved.Entries) }),
            kind, names, [state.Paths.SavedSearchesFile], cancellationToken);

    /// <summary>錠の中で断った時の答え（何も書いていない）。</summary>
    private static void ThrowRefused(string? refused, string name, string? target)
    {
        switch (refused)
        {
            case "taken":
                throw new QueryException(409, "savedSearchNameTaken", $"保存した検索「{name}」は既にあります。別の名前にしてください。");
            case "cycle":
                throw new QueryException(409, "savedSearchCycle", $"条件の保存した検索をたどると「{name}」に戻るため、保存できません。");
            case "missing":
                throw SavedNotFound(target ?? name);
        }
    }

    private static IResult SavedAnswer(ApiState state, string? busy, string name, int status)
    {
        if (busy is not null)
        {
            return Results.Json(new AcceptedAnswer(busy), QueryJson.Context.AcceptedAnswer, statusCode: StatusCodes.Status202Accepted);
        }

        var found = SavedSearchApiList.One(state.Snapshot, name, state.Clock());
        return found is null
            ? Results.Json(new AcceptedAnswer("write"), QueryJson.Context.AcceptedAnswer, statusCode: StatusCodes.Status202Accepted)
            : Results.Json(found, QueryJson.Context.SavedSearchRef, statusCode: status);
    }

    private static string SavedSearchName(string? value, string field)
    {
        var name = RequiredName(value, field);
        return name.Length <= MaxSavedSearchName
            ? name
            : throw QueryException.Invalid("invalidName", $"{field} は {MaxSavedSearchName} 文字までです。");
    }

    /// <summary>名前の並び。消すは 200 件まで（まとめての上限）。並べ替えは数が一覧の長さで決まるので上限を掛けない</summary>
    private static List<string> SavedSearchNamesOf(IReadOnlyList<string>? values, bool batch)
    {
        if (batch)
        {
            RequireBatch(values, "names");
        }
        else if (values is not { Count: > 0 })
        {
            throw QueryException.Invalid("invalidIds", "names に名前を1つ以上書いてください。");
        }

        var names = values!.Select(value => RequiredName(value, "names[]")).ToList();
        return names.Distinct(StringComparer.CurrentCultureIgnoreCase).Count() == names.Count
            ? names
            : throw QueryException.Invalid("duplicateIds", "names に同じ名前が2回あります。");
    }

    private static SearchHistoryEntry RequireSaved(IReadOnlyList<SearchHistoryEntry> entries, string name)
        => SavedSearches.Find(entries.Where(entry => entry is not null), name) is { IsNamed: true } entry ? entry : throw SavedNotFound(name);

    private static QueryException SavedNotFound(string name)
        => QueryException.NotFound("savedSearchNotFound", $"保存した検索「{name}」はありません（名前は GET /v1/saved-searches の name）。");

    /// <summary>中身の控え（保存の形の JSON。名前・フォルダ・条件・含める物の全部を比べる）。</summary>
    private static string Print(SearchHistoryEntry entry) => JsonSerializer.Serialize(entry, JsonStore.Options);

    /// <summary>頼まれた時から、どれかが無くなった・中身が替わったら 409 changedWhileConfirming（どれも消さない）。</summary>
    private static void ChangedSince(IReadOnlyList<SearchHistoryEntry> entries, IReadOnlyDictionary<string, string> seen)
    {
        foreach (var (name, print) in seen)
        {
            if (SavedSearches.Find(entries.Where(entry => entry is not null), name) is not { } now || Print(now) != print)
            {
                throw new QueryException(409, "changedWhileConfirming", $"確認している間に保存した検索「{name}」が変わりました。何も消していません。");
            }
        }
    }

    /// <summary>窓の1行：保存先の今の名前と、フォルダ・ほかの保存した検索から条件として使われている数（消すとその条件は何にも当たらなくなる）。</summary>
    private static string SavedDeleteLine(IReadOnlyList<SearchHistoryEntry> entries, SearchHistoryEntry entry)
    {
        var name = entry.Name!.Trim();
        var users = entries.Count(other => other is not null && !SavedSearches.SameName(other.Name, name)
            && other.Modules.Any(module => module is not null && module.Kind == SavedSearchReferences.Kind && module.Items.Any(item => SavedSearches.SameName(item, name))));
        var parts = new List<string>();
        if (SavedSearches.FolderOf(entry) is { } folder)
        {
            parts.Add($"フォルダ「{folder}」");
        }

        if (users > 0)
        {
            parts.Add($"ほかの保存した検索 {users} 件が条件に使っている");
        }

        return parts.Count == 0 ? $"「{name}」" : $"「{name}」（{string.Join("・", parts)}）";
    }
}

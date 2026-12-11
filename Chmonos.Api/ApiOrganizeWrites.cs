using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Query;

namespace Chmonos.Api;

/// <summary>
/// ユーザータグと属性の整理（ユーザ判断 2026-12-04「1-7は全部足しても良い」の 1。docs/spec/local-api-organize-tags.md）。種類は <see cref="ApiWriteKinds.Organize"/>。
/// 名前の変更は、今ある名前を指すと 409 で断り、まとめない（命令の <see cref="UiCommand.RenameUserTag"/>・<see cref="UiCommand.RenameAttribute"/> は
/// 今ある名前を指すと統合になるので、API の側で分ける）。まとめるのは <c>into</c> を書く別の道にし、消す・大分類の入れ子と同じく元に戻せないので確かめの窓を通す。
/// 名前の比べ方は命令の側と同じ（大文字と小文字は同じ名前。<see cref="StringComparison.CurrentCultureIgnoreCase"/>）。違う比べ方で「今ある名前か」を見ると、
/// 大文字と小文字だけ違う名前への変更が通り、命令の中で黙って統合される
/// </summary>
internal static partial class ApiEndpoints
{
    /// <summary>
    /// 整理の「確かめてから書く」を1つずつにする（改変の名前の <see cref="CreatingModification"/> と同じ理由：確かめた後に別の要求が同じ名前にしない）。
    /// 窓の後に行う分も同じ錠で行う
    /// </summary>
    private static readonly SemaphoreSlim Organizing = new(1, 1);

    private const string TagsRewritten = "userTagsRewritten";
    private const string AttributesRewritten = "attributesRewritten";

    private static bool SameName(string? left, string? right) => string.Equals(left, right, StringComparison.CurrentCultureIgnoreCase);

    private static void MapOrganizeWrites(WebApplication app)
    {
        var json = QueryJson.Context;
        IResult TagsAnswer(ApiState state) => ApiHost.Json(Catalogs.UserTags(state.Snapshot), json.IReadOnlyListUserTagTopRef);
        IResult AttributesAnswer(ApiState state) => ApiHost.Json(Catalogs.Attributes(state.Snapshot), json.IReadOnlyListAttributeEntryRef);

        // ---- ユーザータグ ----

        app.MapPut("/v1/user-tags/name", async (ApiState state, ApiWriter writer, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.UserTagRenameRequest);
            writer.Guard(context, ApiWriteKinds.Organize);
            var top = RequiredName(body.Top, "top");
            var sub = OptionalName(body.Sub, "sub");
            var newName = RequiredName(body.NewName, "newName");
            await Organizing.WaitAsync(context.RequestAborted);
            try
            {
                var master = state.Store.UserTags.Load();
                RequireTag(state, master, top, sub);
                var current = TagSpelling(state, master, top, sub);
                if (string.Equals(current, newName, StringComparison.Ordinal))
                {
                    return TagsAnswer(state);
                }

                // 大文字と小文字だけを変えるのは同じ物の名前の変更（命令も改名として扱う）。ほかの今ある名前を指したら、まとめずに断る
                if (!SameName(current, newName) && (sub is null ? TopKnown(state, master, newName) : SubKnown(state, master, top, newName)))
                {
                    throw new QueryException(409, "userTagNameTaken",
                        $"「{newName}」は既にあります。名前の変更ではまとめません。まとめるときは POST /v1/user-tags/merge を使ってください。");
                }

                var ids = ItemsTagged(state, top, sub);
                return await RunOrganizeAsync(writer, new UiCommand.RenameUserTag(top, sub, newName), TagsRewritten, ids, TagFiles(state, ids), context, () => TagsAnswer(state));
            }
            finally
            {
                Organizing.Release();
            }
        })
            .Takes<UserTagRenameRequest>().Answers<IReadOnlyList<UserTagTopRef>>(
                "ユーザータグの名前を変える（sub を省くと大分類。付けた商品と保存した検索の条件も付いていく。今ある名前を指すと 409 userTagNameTaken でまとめない。書き込み）");

        app.MapPost("/v1/user-tags/merge", async (ApiState state, ApiWriter writer, ApiClientRequests requests, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.UserTagMergeRequest);
            writer.Guard(context, ApiWriteKinds.Organize);
            var merges = TagMergesOf(body.Merges);
            CheckTagMerges(state, state.Store.UserTags.Load(), merges, conflict: false);

            // 窓の行は保存先の今の記録から作る（綴りは一覧の物。ソフトが送った綴りは使わない）
            var master = state.Store.UserTags.Load();
            var lines = merges.Select(merge =>
            {
                var count = ItemsTagged(state, merge.Top, merge.Sub).Count;
                var top = TagSpelling(state, master, merge.Top, null);
                return merge.Sub is null
                    ? $"「{top}」→「{TagSpelling(state, master, merge.Into, null)}」（商品 {count} 件）"
                    : $"「{top}／{TagSpelling(state, master, merge.Top, merge.Sub)}」→「{top}／{TagSpelling(state, master, merge.Top, merge.Into)}」（商品 {count} 件）";
            }).ToList();
            return await ConfirmedAsync(
                requests, context, ApiWriteKinds.Organize,
                $"次の {merges.Count} 件のユーザータグを統合します。付けていた商品と保存した検索の名前も書き換わり、元に戻せません。", lines,
                () =>
                {
                    CheckTagMerges(state, state.Store.UserTags.Load(), merges, conflict: true);
                    return Task.CompletedTask;
                },
                () => OrganizeManyAsync(writer, TagsRewritten, () =>
                {
                    // 寄せ先は一覧の綴りで渡す（命令は商品の側をこの綴りに書き換える。送った綴りのままだと、大文字と小文字だけ違う名前が商品に残る）
                    var now = state.Store.UserTags.Load();
                    var ids = merges.SelectMany(merge => ItemsTagged(state, merge.Top, merge.Sub)).Distinct(StringComparer.Ordinal).ToList();
                    var commands = merges.Select(merge => (UiCommand)new UiCommand.RenameUserTag(
                        merge.Top, merge.Sub, merge.Sub is null ? TagSpelling(state, now, merge.Into, null) : TagSpelling(state, now, merge.Top, merge.Into))).ToList();
                    return (commands, ids, TagFiles(state, ids));
                }),
                () => TagsAnswer(state));
        })
            .Takes<UserTagMergeRequest>().Answers<IReadOnlyList<UserTagTopRef>>(
                "ユーザータグをまとめる（200件まで。sub を書くと同じ大分類の小分類どうし。元に戻せないので Chmonos の画面で1回確認する：202 と confirmId。信頼したソフトはその場で行い 200。書き込み）")
            .Produces<ConfirmStatus>(202);

        app.MapPost("/v1/user-tags/delete", async (ApiState state, ApiWriter writer, ApiClientRequests requests, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.UserTagDeleteRequest);
            writer.Guard(context, ApiWriteKinds.Organize);
            var targets = TagTargetsOf(body.Tags);
            var master = state.Store.UserTags.Load();
            foreach (var (top, sub) in targets)
            {
                RequireTag(state, master, top, sub);
            }

            var lines = targets.Select(target =>
            {
                var count = ItemsTagged(state, target.Top, target.Sub).Count;
                var top = TagSpelling(state, master, target.Top, null);
                if (target.Sub is { } sub)
                {
                    return $"「{top}／{TagSpelling(state, master, target.Top, sub)}」（商品 {count} 件）";
                }

                var subs = master.Tops.FirstOrDefault(entry => SameName(entry.Name, target.Top))?.Subs.Count ?? 0;
                return $"「{top}」（商品 {count} 件" + (subs > 0 ? $"・小分類 {subs} 個も消える）" : "）");
            }).ToList();
            return await ConfirmedAsync(
                requests, context, ApiWriteKinds.Organize,
                $"次の {targets.Count} 件のユーザータグを削除します。付けていた商品からも外れ、元に戻せません。", lines,
                () =>
                {
                    var now = state.Store.UserTags.Load();
                    foreach (var (top, sub) in targets)
                    {
                        RequireTag(state, now, top, sub, conflict: true);
                    }

                    return Task.CompletedTask;
                },
                () => OrganizeManyAsync(writer, TagsRewritten, () =>
                {
                    var ids = targets.SelectMany(target => ItemsTagged(state, target.Top, target.Sub)).Distinct(StringComparer.Ordinal).ToList();
                    return (targets.Select(target => (UiCommand)new UiCommand.DeleteUserTag(target.Top, target.Sub)).ToList(), ids, TagFiles(state, ids));
                }),
                () => TagsAnswer(state));
        })
            .Takes<UserTagDeleteRequest>().Answers<IReadOnlyList<UserTagTopRef>>(
                "ユーザータグを消す（200件まで。sub を省くと大分類ごと。付けていた商品からも外す。元に戻せないので Chmonos の画面で1回確認する：202 と confirmId。信頼したソフトはその場で行い 200。書き込み）")
            .Produces<ConfirmStatus>(202);

        app.MapPost("/v1/user-tags/move", async (ApiState state, ApiWriter writer, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.UserTagMoveRequest);
            writer.Guard(context, ApiWriteKinds.Organize);
            var top = RequiredName(body.Top, "top");
            var sub = RequiredName(body.Sub, "sub");
            var toTop = RequiredName(body.ToTop, "toTop");
            if (SameName(top, toTop))
            {
                throw QueryException.Invalid("sameName", "toTop に今と違う大分類を書いてください。");
            }

            await Organizing.WaitAsync(context.RequestAborted);
            try
            {
                // 命令は一覧にある大分類・小分類だけを移す（一覧に無いと何もせずに成功で返るので、ここで断る）
                var master = state.Store.UserTags.Load();
                if (!master.Tops.Any(entry => SameName(entry.Name, top) && entry.Subs.Any(entry => SameName(entry.Name, sub))))
                {
                    throw QueryException.NotFound("userTagNotFound", $"一覧に小分類「{top}／{sub}」はありません。");
                }

                if (!master.Tops.Any(entry => SameName(entry.Name, toTop)))
                {
                    throw QueryException.NotFound("userTagNotFound", $"一覧に大分類「{toTop}」はありません。");
                }

                // 移し先に同じ名前があると命令はまとめる（元に戻せない）。名前の変更と同じく、黙ってまとめずに断る
                if (SubKnown(state, master, toTop, sub))
                {
                    throw new QueryException(409, "userTagNameTaken", $"「{toTop}」に同じ名前の小分類「{sub}」が既にあります。移すとまとまるので、移しません。");
                }

                var ids = ItemsTagged(state, top, sub);
                return await RunOrganizeAsync(
                    writer, new UiCommand.MoveUserTagSub(top, sub, toTop, body.DropEmptySourceTop == true), TagsRewritten, ids, TagFiles(state, ids), context,
                    () => TagsAnswer(state),
                    result => result is CommandResult.UserTagsRewritten { Result.WasMoved: false }
                        ? QueryException.NotFound("userTagNotFound", $"小分類「{top}／{sub}」を移せませんでした（一覧から消えた）。")
                        : null);
            }
            finally
            {
                Organizing.Release();
            }
        })
            .Takes<UserTagMoveRequest>().Answers<IReadOnlyList<UserTagTopRef>>(
                "小分類を別の大分類へ移す（付けた商品も付いていく。dropEmptySourceTop=true で、小分類が無くなった元の大分類を商品から外す。移し先に同じ名前があれば 409 userTagNameTaken。書き込み）");

        app.MapPost("/v1/user-tags/nest", async (ApiState state, ApiWriter writer, ApiClientRequests requests, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.UserTagNestRequest);
            writer.Guard(context, ApiWriteKinds.Organize);
            var nests = NestsOf(body.Nests);
            var master = state.Store.UserTags.Load();
            CheckNests(state, master, nests, conflict: false);
            var lines = nests.Select(nest =>
            {
                var into = master.Tops.First(entry => SameName(entry.Name, nest.Into));
                var merging = into.Subs.Any(sub => SameName(sub.Name, nest.Top));
                return $"「{TagSpelling(state, master, nest.Top, null)}」→「{into.Name}」の小分類（商品 {ItemsTagged(state, nest.Top, null).Count} 件"
                    + (merging ? "・同じ名前の小分類とまとまる）" : "）");
            }).ToList();
            return await ConfirmedAsync(
                requests, context, ApiWriteKinds.Organize,
                $"次の {nests.Count} 件の大分類を、別の大分類の小分類にします。付けていた商品と保存した検索も書き換わり、元に戻せません。", lines,
                () =>
                {
                    CheckNests(state, state.Store.UserTags.Load(), nests, conflict: true);
                    return Task.CompletedTask;
                },
                () => OrganizeManyAsync(writer, TagsRewritten, () =>
                {
                    var ids = nests.SelectMany(nest => ItemsTagged(state, nest.Top, null)).Distinct(StringComparer.Ordinal).ToList();
                    return (nests.Select(nest => (UiCommand)new UiCommand.NestUserTagTop(nest.Top, nest.Into)).ToList(), ids, TagFiles(state, ids));
                }),
                () => TagsAnswer(state));
        })
            .Takes<UserTagNestRequest>().Answers<IReadOnlyList<UserTagTopRef>>(
                "大分類を別の大分類の小分類にする（200件まで。小分類を持つ大分類は 409 userTagHasSubs。元に戻せないので Chmonos の画面で1回確認する：202 と confirmId。信頼したソフトはその場で行い 200。書き込み）")
            .Produces<ConfirmStatus>(202);

        app.MapPut("/v1/user-tags/memo", async (ApiState state, ApiWriter writer, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.UserTagMemoRequest);
            writer.Guard(context, ApiWriteKinds.Organize);
            var top = RequiredName(body.Top, "top");
            var sub = OptionalName(body.Sub, "sub");
            RequireListedTag(state.Store.UserTags.Load(), top, sub);
            var memo = string.IsNullOrWhiteSpace(body.Memo) ? null : body.Memo;
            return await RunOrganizeAsync(writer, new UiCommand.SetUserTagMemo(top, sub, memo), "userTags", [], [state.Paths.UserTagsFile], context, () => TagsAnswer(state));
        })
            .Takes<UserTagMemoRequest>().Answers<IReadOnlyList<UserTagTopRef>>("ユーザータグのメモを書く（一覧にある物だけ。null か空で消す。書き込み）");

        app.MapPut("/v1/user-tags/order", async (ApiState state, ApiWriter writer, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.UserTagOrderRequest);
            writer.Guard(context, ApiWriteKinds.Organize);
            var top = OptionalName(body.Top, "top");
            var names = OrderOf(body.Names);
            var master = state.Store.UserTags.Load();
            foreach (var name in names)
            {
                RequireListedTag(master, top ?? name, top is null ? null : name);
            }

            if (top is not null)
            {
                RequireListedTag(master, top, null);
            }

            return await RunOrganizeAsync(writer, new UiCommand.ReorderUserTags(names, top), "userTags", [], [state.Paths.UserTagsFile], context, () => TagsAnswer(state));
        })
            .Takes<UserTagOrderRequest>().Answers<IReadOnlyList<UserTagTopRef>>(
                "ユーザータグを並べ替える（top を書くとその小分類。書かなかった名前は後ろに今の順で残る。書き込み）");

        // ---- 属性 ----

        app.MapPut("/v1/attributes/name", async (ApiState state, ApiWriter writer, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.AttributeRenameRequest);
            writer.Guard(context, ApiWriteKinds.Organize);
            var name = RequiredName(body.Name, "name");
            var newName = RequiredName(body.NewName, "newName");
            await Organizing.WaitAsync(context.RequestAborted);
            try
            {
                var master = state.Store.Attributes.Load();
                RequireAttribute(state, master, name);
                var current = AttributeSpelling(state, master, name);
                if (string.Equals(current, newName, StringComparison.Ordinal))
                {
                    return AttributesAnswer(state);
                }

                if (!SameName(current, newName) && AttributeKnown(state, master, newName))
                {
                    throw new QueryException(409, "attributeNameTaken",
                        $"「{newName}」は既にあります。名前の変更ではまとめません。まとめるときは POST /v1/attributes/merge を使ってください。");
                }

                var ids = ItemsRated(state, name);
                return await RunOrganizeAsync(
                    writer, new UiCommand.RenameAttribute(current, newName), AttributesRewritten, ids, AttributeFiles(state, ids), context, () => AttributesAnswer(state));
            }
            finally
            {
                Organizing.Release();
            }
        })
            .Takes<AttributeRenameRequest>().Answers<IReadOnlyList<AttributeEntryRef>>(
                "属性の名前を変える（付けた商品・カードの属性・保存した検索の条件も付いていく。今ある名前を指すと 409 attributeNameTaken でまとめない。書き込み）");

        app.MapPost("/v1/attributes/merge", async (ApiState state, ApiWriter writer, ApiClientRequests requests, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.AttributeMergeRequest);
            writer.Guard(context, ApiWriteKinds.Organize);
            var merges = AttributeMergesOf(body.Merges);
            var master = state.Store.Attributes.Load();
            CheckAttributeMerges(state, master, merges, conflict: false);
            var lines = merges.Select(merge =>
            {
                var from = AttributeSpelling(state, master, merge.Name);
                var into = AttributeSpelling(state, master, merge.Into);
                var conflicts = ValueConflicts(state, merge.Name, merge.Into);
                return $"「{from}」→「{into}」（商品 {ItemsRated(state, merge.Name).Count} 件"
                    + (conflicts > 0 ? $"・値が食い違う {conflicts} 件は「{(merge.Keep == AttributeMergeValue.UseSource ? from : into)}」の値を残す）" : "）");
            }).ToList();
            return await ConfirmedAsync(
                requests, context, ApiWriteKinds.Organize,
                $"次の {merges.Count} 件の属性を統合します。付けていた商品・カードの属性・保存した検索の名前も書き換わり、元に戻せません。", lines,
                () =>
                {
                    CheckAttributeMerges(state, state.Store.Attributes.Load(), merges, conflict: true);
                    return Task.CompletedTask;
                },
                () => OrganizeManyAsync(writer, AttributesRewritten, () =>
                {
                    var now = state.Store.Attributes.Load();
                    var ids = merges.SelectMany(merge => ItemsRated(state, merge.Name)).Distinct(StringComparer.Ordinal).ToList();
                    var commands = merges.Select(merge => (UiCommand)new UiCommand.RenameAttribute(
                        AttributeSpelling(state, now, merge.Name), AttributeSpelling(state, now, merge.Into), merge.Keep)).ToList();
                    return (commands, ids, AttributeFiles(state, ids));
                }),
                () => AttributesAnswer(state));
        })
            .Takes<AttributeMergeRequest>().Answers<IReadOnlyList<AttributeEntryRef>>(
                "属性をまとめる（200件まで。両方に値がある商品は keep の側を残す：target〔既定〕・source。元に戻せないので Chmonos の画面で1回確認する：202 と confirmId。信頼したソフトはその場で行い 200。書き込み）")
            .Produces<ConfirmStatus>(202);

        app.MapPost("/v1/attributes/delete", async (ApiState state, ApiWriter writer, ApiClientRequests requests, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.AttributeNamesRequest);
            writer.Guard(context, ApiWriteKinds.Organize);
            var names = NamesOf(body.Names);
            var master = state.Store.Attributes.Load();
            foreach (var name in names)
            {
                RequireAttribute(state, master, name);
            }

            var lines = names.Select(name => $"「{AttributeSpelling(state, master, name)}」（商品 {ItemsRated(state, name).Count} 件）").ToList();
            return await ConfirmedAsync(
                requests, context, ApiWriteKinds.Organize,
                $"次の {names.Count} 件の属性を削除します。付けていた商品からも値が外れ、元に戻せません。", lines,
                () =>
                {
                    var now = state.Store.Attributes.Load();
                    foreach (var name in names)
                    {
                        RequireAttribute(state, now, name, conflict: true);
                    }

                    return Task.CompletedTask;
                },
                () => OrganizeManyAsync(writer, AttributesRewritten, () =>
                {
                    var now = state.Store.Attributes.Load();
                    var ids = names.SelectMany(name => ItemsRated(state, name)).Distinct(StringComparer.Ordinal).ToList();
                    return (names.Select(name => (UiCommand)new UiCommand.DeleteAttribute(AttributeSpelling(state, now, name))).ToList(), ids, AttributeFiles(state, ids));
                }),
                () => AttributesAnswer(state));
        })
            .Takes<AttributeNamesRequest>().Answers<IReadOnlyList<AttributeEntryRef>>(
                "属性を消す（200件まで。付けていた商品からも外す。元に戻せないので Chmonos の画面で1回確認する：202 と confirmId。信頼したソフトはその場で行い 200。書き込み）")
            .Produces<ConfirmStatus>(202);

        app.MapPut("/v1/attributes/memo", async (ApiState state, ApiWriter writer, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.AttributeMemoRequest);
            writer.Guard(context, ApiWriteKinds.Organize);
            var name = RequireListedAttribute(state.Store.Attributes.Load(), RequiredName(body.Name, "name"));
            var memo = string.IsNullOrWhiteSpace(body.Memo) ? null : body.Memo;
            return await RunOrganizeAsync(writer, new UiCommand.SetAttributeMemo(name, memo), "attributes", [], [state.Paths.AttributesFile], context, () => AttributesAnswer(state));
        })
            .Takes<AttributeMemoRequest>().Answers<IReadOnlyList<AttributeEntryRef>>("属性のメモを書く（一覧にある物だけ。null か空で消す。書き込み）");

        app.MapPut("/v1/attributes/default", async (ApiState state, ApiWriter writer, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.AttributeDefaultRequest);
            writer.Guard(context, ApiWriteKinds.Organize);
            var name = RequireListedAttribute(state.Store.Attributes.Load(), RequiredName(body.Name, "name"));
            if (body.IsDefault is not { } isDefault)
            {
                throw QueryException.Invalid("invalidDefault", "isDefault に true か false を書いてください。");
            }

            return await RunOrganizeAsync(writer, new UiCommand.SetAttributeDefault(name, isDefault), "attributes", [], [state.Paths.AttributesFile], context, () => AttributesAnswer(state));
        })
            .Takes<AttributeDefaultRequest>().Answers<IReadOnlyList<AttributeEntryRef>>("編集画面で最初から並べる属性かを決める（一覧にある物だけ。書き込み）");

        app.MapPut("/v1/attributes/order", async (ApiState state, ApiWriter writer, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.AttributeNamesRequest);
            writer.Guard(context, ApiWriteKinds.Organize);
            var names = OrderOf(body.Names);
            var master = state.Store.Attributes.Load();
            foreach (var name in names)
            {
                RequireListedAttribute(master, name);
            }

            return await RunOrganizeAsync(writer, new UiCommand.ReorderAttributes(names), "attributes", [], [state.Paths.AttributesFile], context, () => AttributesAnswer(state));
        })
            .Takes<AttributeNamesRequest>().Answers<IReadOnlyList<AttributeEntryRef>>("属性を並べ替える（書かなかった名前は後ろに今の順で残る。書き込み）");
    }

    // ---- 行う ----

    /// <summary>窓の要らない整理を1つ行う。書き換える商品の札を持ったまま書き、読み直してから答える。</summary>
    private static async Task<IResult> RunOrganizeAsync(
        ApiWriter writer, UiCommand command, string kind, IReadOnlyList<string> itemIds, IEnumerable<string> files, HttpContext context,
        Func<IResult> answer, Func<CommandResult, QueryException?>? refused = null)
    {
        using var claims = writer.ClaimItems(itemIds);
        var (busy, result) = await writer.RunWithResultAsync(command, kind, _ => (itemIds, files), context.RequestAborted);
        if (refused?.Invoke(result) is { } problem)
        {
            throw problem;
        }

        return busy is not null
            ? Results.Json(new AcceptedAnswer(busy), QueryJson.Context.AcceptedAnswer, statusCode: StatusCodes.Status202Accepted)
            : answer();
    }

    /// <summary>
    /// 窓で人が許した整理を行う。書き換える商品は**ここで**拾う（要求を受けた時に拾うと、窓を待つ間にその名前を付けた商品が読み直しから漏れる）。
    /// 命令は <see cref="ApiWriter.RunManyAsync"/> で順に流す
    /// </summary>
    private static async Task<string?> OrganizeManyAsync(
        ApiWriter writer, string kind, Func<(IReadOnlyList<UiCommand> Commands, IReadOnlyList<string> Ids, IEnumerable<string> Files)> plan)
    {
        await Organizing.WaitAsync();
        try
        {
            var (commands, ids, files) = plan();
            using var claims = writer.ClaimItems(ids);
            return await writer.RunManyAsync(commands, kind, ids, files);
        }
        finally
        {
            Organizing.Release();
        }
    }

    /// <summary>ユーザータグの整理で書くファイル（一覧・保存した検索の条件・書き換える商品）。</summary>
    private static IEnumerable<string> TagFiles(ApiState state, IReadOnlyList<string> itemIds)
        => [state.Paths.UserTagsFile, state.Paths.SavedSearchesFile, .. itemIds.Select(state.Paths.ItemFile)];

    /// <summary>属性の整理で書くファイル（一覧・保存した検索の条件・設定のカードの属性・書き換える商品）。</summary>
    private static IEnumerable<string> AttributeFiles(ApiState state, IReadOnlyList<string> itemIds)
        => [state.Paths.AttributesFile, state.Paths.SavedSearchesFile, state.Paths.SettingsFile, .. itemIds.Select(state.Paths.ItemFile)];

    // ---- 本文 ----

    private static string RequiredName(string? value, string field)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? throw QueryException.Invalid("invalidName", $"{field} を書いてください。") : trimmed;
    }

    private static string? OptionalName(string? value, string field) => value is null ? null : RequiredName(value, field);

    private static string TagLabel(string top, string? sub) => sub is null ? top : $"{top}／{sub}";

    private sealed record TagMerge(string Top, string? Sub, string Into);

    private sealed record TagNest(string Top, string Into);

    private sealed record AttributeMerge(string Name, string Into, AttributeMergeValue Keep);

    private static void RequireBatch<T>(IReadOnlyList<T>? values, string field)
    {
        if (values is not { Count: > 0 })
        {
            throw QueryException.Invalid("invalidIds", $"{field} を1つ以上書いてください。");
        }

        if (values.Count > MaxBatch)
        {
            throw QueryException.Invalid("tooMany", $"{field} は {MaxBatch} 件までです。");
        }
    }

    /// <summary>
    /// まとめる組（同じ元が2回・元が別の組の寄せ先にもなる形は 400）。続けて寄せる形（A→B・B→C）は、窓に並べた行と結果が食い違い、
    /// 書き換える商品も前もって拾えないので断る（同じ寄せ先へ幾つも寄せるのは通す）
    /// </summary>
    private static List<TagMerge> TagMergesOf(IReadOnlyList<UserTagMergeEntry>? entries)
    {
        RequireBatch(entries, "merges");
        var merges = entries!.Select(entry => new TagMerge(
            RequiredName(entry?.Top, "merges[].top"), OptionalName(entry?.Sub, "merges[].sub"), RequiredName(entry?.Into, "merges[].into"))).ToList();
        foreach (var merge in merges)
        {
            if (SameName(merge.Sub ?? merge.Top, merge.Into))
            {
                throw QueryException.Invalid("sameName", $"「{TagLabel(merge.Top, merge.Sub)}」の into に、違う名前を書いてください。");
            }
        }

        var sources = merges.Select(merge => (merge.Sub is null ? null : merge.Top, merge.Sub ?? merge.Top)).ToList();
        if (sources.Distinct(PairComparer.Instance).Count() != sources.Count)
        {
            throw QueryException.Invalid("duplicateIds", "merges に同じユーザータグが2回あります。");
        }

        if (merges.Any(merge => sources.Contains((merge.Sub is null ? null : merge.Top, merge.Into), PairComparer.Instance)))
        {
            throw QueryException.Invalid("chainedMerge", "寄せ先を、同じ要求の中で別の物へ寄せる事はできません。2回に分けて送ってください。");
        }

        return merges;
    }

    private static List<(string Top, string? Sub)> TagTargetsOf(IReadOnlyList<UserTagTarget>? entries)
    {
        RequireBatch(entries, "tags");
        var targets = entries!.Select(entry => (RequiredName(entry?.Top, "tags[].top"), OptionalName(entry?.Sub, "tags[].sub"))).ToList();
        if (targets.Select(target => (target.Item2 is null ? null : target.Item1, target.Item2 ?? target.Item1)).Distinct(PairComparer.Instance).Count() != targets.Count)
        {
            throw QueryException.Invalid("duplicateIds", "tags に同じユーザータグが2回あります。");
        }

        return targets;
    }

    private static List<TagNest> NestsOf(IReadOnlyList<UserTagNestEntry>? entries)
    {
        RequireBatch(entries, "nests");
        var nests = entries!.Select(entry => new TagNest(RequiredName(entry?.Top, "nests[].top"), RequiredName(entry?.Into, "nests[].into"))).ToList();
        if (nests.Any(nest => SameName(nest.Top, nest.Into)))
        {
            throw QueryException.Invalid("sameName", "into に、入れる大分類と違う大分類を書いてください。");
        }

        if (nests.Select(nest => nest.Top).Distinct(StringComparer.CurrentCultureIgnoreCase).Count() != nests.Count)
        {
            throw QueryException.Invalid("duplicateIds", "nests に同じ大分類が2回あります。");
        }

        if (nests.Any(nest => nests.Any(other => SameName(other.Top, nest.Into))))
        {
            throw QueryException.Invalid("chainedMerge", "入れ先の大分類を、同じ要求の中で別の大分類へ入れる事はできません。2回に分けて送ってください。");
        }

        return nests;
    }

    private static List<AttributeMerge> AttributeMergesOf(IReadOnlyList<AttributeMergeEntry>? entries)
    {
        RequireBatch(entries, "merges");
        var merges = entries!.Select(entry => new AttributeMerge(
            RequiredName(entry?.Name, "merges[].name"),
            RequiredName(entry?.Into, "merges[].into"),
            entry?.Keep switch
            {
                null or "target" => AttributeMergeValue.KeepTarget,
                "source" => AttributeMergeValue.UseSource,
                _ => throw QueryException.Invalid("invalidKeep", "keep は target（寄せ先の値を残す）か source（寄せ元の値を残す）です。"),
            })).ToList();
        if (merges.Any(merge => SameName(merge.Name, merge.Into)))
        {
            throw QueryException.Invalid("sameName", "into に、違う名前を書いてください。");
        }

        if (merges.Select(merge => merge.Name).Distinct(StringComparer.CurrentCultureIgnoreCase).Count() != merges.Count)
        {
            throw QueryException.Invalid("duplicateIds", "merges に同じ属性が2回あります。");
        }

        if (merges.Any(merge => merges.Any(other => SameName(other.Name, merge.Into))))
        {
            throw QueryException.Invalid("chainedMerge", "寄せ先を、同じ要求の中で別の物へ寄せる事はできません。2回に分けて送ってください。");
        }

        return merges;
    }

    private static List<string> NamesOf(IReadOnlyList<string>? values)
    {
        RequireBatch(values, "names");
        var names = values!.Select(value => RequiredName(value, "names[]")).ToList();
        return names.Distinct(StringComparer.CurrentCultureIgnoreCase).Count() == names.Count
            ? names
            : throw QueryException.Invalid("duplicateIds", "names に同じ名前が2回あります。");
    }

    /// <summary>並べ替えの名前（数は一覧の長さで決まるので、まとめての上限は掛けない）。</summary>
    private static List<string> OrderOf(IReadOnlyList<string>? values)
    {
        if (values is not { Count: > 0 })
        {
            throw QueryException.Invalid("invalidIds", "names に並べる名前を1つ以上書いてください。");
        }

        var names = values.Select(value => RequiredName(value, "names[]")).ToList();
        return names.Distinct(StringComparer.CurrentCultureIgnoreCase).Count() == names.Count
            ? names
            : throw QueryException.Invalid("duplicateIds", "names に同じ名前が2回あります。");
    }

    /// <summary>(大分類か null, 名前) の組を、命令と同じ比べ方で比べる。</summary>
    private sealed class PairComparer : IEqualityComparer<(string? Top, string Name)>
    {
        public static readonly PairComparer Instance = new();

        public bool Equals((string? Top, string Name) left, (string? Top, string Name) right)
            => (left.Top is null) == (right.Top is null) && (left.Top is null || SameName(left.Top, right.Top)) && SameName(left.Name, right.Name);

        public int GetHashCode((string? Top, string Name) value)
            => HashCode.Combine(value.Top is null ? 0 : StringComparer.CurrentCultureIgnoreCase.GetHashCode(value.Top), StringComparer.CurrentCultureIgnoreCase.GetHashCode(value.Name));
    }

    // ---- ユーザータグの今の記録 ----

    /// <summary>今ある大分類か（一覧と、一覧に無いまま商品に付いている名前の両方。どちらへ名前を変えても命令はまとめる）。</summary>
    private static bool TopKnown(ApiState state, UserTagMaster master, string top)
        => master.Tops.Any(entry => SameName(entry.Name, top))
            || state.Snapshot.Items.Any(item => item.Local.UserTags.Any(assignment => SameName(assignment.Top, top)));

    private static bool SubKnown(ApiState state, UserTagMaster master, string top, string sub)
        => master.Tops.Any(entry => SameName(entry.Name, top) && entry.Subs.Any(entry => SameName(entry.Name, sub)))
            || state.Snapshot.Items.Any(item => item.Local.UserTags.Any(assignment => SameName(assignment.Top, top) && assignment.Subs.Any(name => SameName(name, sub))));

    /// <summary>その名前を付けた商品（<paramref name="sub"/> を省くと大分類が付いた商品）。</summary>
    private static List<string> ItemsTagged(ApiState state, string top, string? sub)
        => state.Snapshot.Items
            .Where(item => item.Local.UserTags.Any(assignment => SameName(assignment.Top, top) && (sub is null || assignment.Subs.Any(name => SameName(name, sub)))))
            .Select(item => item.Id)
            .ToList();

    /// <summary>保存先の綴り（一覧の物、一覧に無ければ商品に付いた物）。</summary>
    private static string TagSpelling(ApiState state, UserTagMaster master, string top, string? sub)
    {
        var listed = master.Tops.FirstOrDefault(entry => SameName(entry.Name, top));
        if (sub is null)
        {
            return listed?.Name
                ?? state.Snapshot.Items.SelectMany(item => item.Local.UserTags).FirstOrDefault(assignment => SameName(assignment.Top, top))?.Top
                ?? top;
        }

        return listed?.Subs.FirstOrDefault(entry => SameName(entry.Name, sub))?.Name
            ?? state.Snapshot.Items.SelectMany(item => item.Local.UserTags)
                .Where(assignment => SameName(assignment.Top, top))
                .SelectMany(assignment => assignment.Subs)
                .FirstOrDefault(name => SameName(name, sub))
            ?? sub;
    }

    /// <summary>今あるか（無ければ 404。窓の前と後の照らし直しでは 409 changedWhileConfirming）。</summary>
    private static void RequireTag(ApiState state, UserTagMaster master, string top, string? sub, bool conflict = false)
    {
        if (sub is null ? TopKnown(state, master, top) : SubKnown(state, master, top, sub))
        {
            return;
        }

        throw conflict
            ? new QueryException(409, "changedWhileConfirming", $"確認している間にユーザータグ「{TagLabel(top, sub)}」が無くなりました。何も変えていません。")
            : QueryException.NotFound("userTagNotFound", $"ユーザータグ「{TagLabel(top, sub)}」は見つかりません。");
    }

    /// <summary>一覧にあるか（メモと並べ替えは一覧の物だけ。命令は一覧に無い名前を黙って飛ばすので、ここで 404）。</summary>
    private static void RequireListedTag(UserTagMaster master, string top, string? sub)
    {
        var listed = master.Tops.FirstOrDefault(entry => SameName(entry.Name, top));
        if (listed is null || sub is not null && !listed.Subs.Any(entry => SameName(entry.Name, sub)))
        {
            throw QueryException.NotFound("userTagNotFound", $"一覧にユーザータグ「{TagLabel(top, sub)}」はありません。");
        }
    }

    private static void CheckTagMerges(ApiState state, UserTagMaster master, IReadOnlyList<TagMerge> merges, bool conflict)
    {
        foreach (var merge in merges)
        {
            RequireTag(state, master, merge.Top, merge.Sub, conflict);
            if (merge.Sub is null)
            {
                RequireTag(state, master, merge.Into, null, conflict);
            }
            else
            {
                RequireTag(state, master, merge.Top, merge.Into, conflict);
            }
        }
    }

    /// <summary>
    /// 入れる大分類と入れ先が一覧にあり、入れる大分類が小分類を持たない（命令と同じ前提。持っていると命令は断る）。
    /// </summary>
    private static void CheckNests(ApiState state, UserTagMaster master, IReadOnlyList<TagNest> nests, bool conflict)
    {
        foreach (var nest in nests)
        {
            foreach (var top in new[] { nest.Top, nest.Into })
            {
                if (!master.Tops.Any(entry => SameName(entry.Name, top)))
                {
                    throw conflict
                        ? new QueryException(409, "changedWhileConfirming", $"確認している間に大分類「{top}」が一覧から無くなりました。何も変えていません。")
                        : QueryException.NotFound("userTagNotFound", $"一覧に大分類「{top}」はありません。");
                }
            }

            var hasSubs = master.Tops.First(entry => SameName(entry.Name, nest.Top)).Subs.Count > 0
                || state.Snapshot.Items.Any(item => item.Local.UserTags.Any(assignment => SameName(assignment.Top, nest.Top) && assignment.Subs.Count > 0));
            if (hasSubs)
            {
                throw conflict
                    ? new QueryException(409, "changedWhileConfirming", $"確認している間に大分類「{nest.Top}」に小分類が付きました。何も変えていません。")
                    : new QueryException(409, "userTagHasSubs", $"大分類「{nest.Top}」には小分類があるので、別の大分類の下へ入れられません。");
            }
        }
    }

    // ---- 属性の今の記録 ----

    private static bool AttachedTo(LocalBlock local, string name)
        => local.Attributes.Keys.Any(key => SameName(key, name)) || ItemAttributes.Pending(local).Any(key => SameName(key, name));

    private static bool AttributeKnown(ApiState state, AttributeMaster master, string name)
        => master.Attributes.Any(entry => SameName(entry.Name, name)) || state.Snapshot.Items.Any(item => AttachedTo(item.Local, name));

    /// <summary>その属性が付いた商品（値がある・値はまだ）。</summary>
    private static List<string> ItemsRated(ApiState state, string name)
        => state.Snapshot.Items.Where(item => AttachedTo(item.Local, name)).Select(item => item.Id).ToList();

    private static string AttributeSpelling(ApiState state, AttributeMaster master, string name)
        => master.Attributes.FirstOrDefault(entry => SameName(entry.Name, name))?.Name
            ?? state.Snapshot.Items.SelectMany(item => item.Local.Attributes.Keys.Concat(ItemAttributes.Pending(item.Local))).FirstOrDefault(key => SameName(key, name))
            ?? name;

    /// <summary>両方に値があり、値が食い違う商品の数（まとめるとどちらかの値が消える。窓に出して人が決める）。</summary>
    private static int ValueConflicts(ApiState state, string from, string into)
    {
        static int? ValueOf(LocalBlock local, string name)
            => local.Attributes.Where(pair => SameName(pair.Key, name)).Select(pair => (int?)pair.Value).FirstOrDefault();

        return state.Snapshot.Items.Count(item => ValueOf(item.Local, from) is { } left && ValueOf(item.Local, into) is { } right && left != right);
    }

    private static void RequireAttribute(ApiState state, AttributeMaster master, string name, bool conflict = false)
    {
        if (!AttributeKnown(state, master, name))
        {
            throw conflict
                ? new QueryException(409, "changedWhileConfirming", $"確認している間に属性「{name}」が無くなりました。何も変えていません。")
                : QueryException.NotFound("attributeNotFound", $"属性「{name}」は見つかりません。");
        }
    }

    /// <summary>一覧にある属性の綴り（無ければ 404。メモ・既定・並べ替えは一覧の物だけ）。</summary>
    private static string RequireListedAttribute(AttributeMaster master, string name)
        => master.Attributes.FirstOrDefault(entry => SameName(entry.Name, name))?.Name
            ?? throw QueryException.NotFound("attributeNotFound", $"一覧に属性「{name}」はありません。");

    private static void CheckAttributeMerges(ApiState state, AttributeMaster master, IReadOnlyList<AttributeMerge> merges, bool conflict)
    {
        foreach (var merge in merges)
        {
            RequireAttribute(state, master, merge.Name, conflict);
            RequireAttribute(state, master, merge.Into, conflict);
        }
    }
}

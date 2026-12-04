using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Query;

namespace Chmonos.Api;

/// <summary>
/// 改変の名前の変更・複製・削除と写真（ユーザ判断 2026-12-04「1-7は全部足しても良い」の 4。docs/spec/local-api-organize.md）。
/// 種類は今の <see cref="ApiScopes.Modifications"/>。元に戻せない物（改変の削除・写真を外す）は、1回の要求に何件でも入れられる形にし、
/// 行う前に確かめの窓を1回だけ出す（<see cref="ConfirmedAsync"/>。要求は待たせず 202 と confirmId で答える）。名前の変更・複製・写真の追加と並べ替えは戻せるので窓を出さない。
/// 写真は本文の画像のバイトで受ける（ローカルのパスで受けると、ブラウザのページを含むどのソフトにも、使う人のファイルを Chmonos に読ませる口になる）
/// </summary>
internal static partial class ApiEndpoints
{
    /// <summary>1回の要求で消せる数（人が窓で1度に見て決められる量。通知の既読の 200 と揃えた）。</summary>
    private const int MaxBatch = 200;

    /// <summary>写真1枚の大きさの上限。商品の画像の取り込みと同じく圧縮して保存するが、読み込む前に断る（巨大な本文でメモリを使わせない）。</summary>
    private const int MaxImageBytes = 20 * 1024 * 1024;

    private static void MapModificationWrites(WebApplication app)
    {
        var json = QueryJson.Context;

        app.MapPut("/v1/modifications/{id}/name", async (ApiState state, ApiWriter writer, HttpContext context, string id) =>
        {
            var body = await ReadAsync(context.Request, json.NameRequest);
            writer.Guard(context, ApiScopes.Modifications);
            var name = body.Name?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                throw QueryException.Invalid("invalidName", "name を書いてください。");
            }

            // 同じ名前の確かめと書くのを、改変を作る要求と同じ錠で1つずつにする
            await CreatingModification.WaitAsync(context.RequestAborted);
            try
            {
                var record = await GuardModificationAsync(writer, state, context, id);
                await RequireFreeNameAsync(state, record.AvatarItemId, name, id, context);
                return await ModificationAfterWriteAsync(state, writer, new UiCommand.RenameModification(id, name), id, context);
            }
            finally
            {
                CreatingModification.Release();
            }
        })
            .Takes<NameRequest>().Answers<ModificationRef>("改変の名前を変える（同じアバターに同じ名前があれば 409。書き込み）");

        app.MapPost("/v1/modifications/{id}/duplicate", async (ApiState state, ApiWriter writer, HttpContext context, string id) =>
        {
            var body = await ReadAsync(context.Request, json.ModificationDuplicateRequest);
            var name = body.Name?.Trim();
            if (body.Name is not null && string.IsNullOrEmpty(name))
            {
                throw QueryException.Invalid("invalidName", "name は省くか、空でない名前を書いてください。");
            }

            await CreatingModification.WaitAsync(context.RequestAborted);
            try
            {
                var source = await GuardModificationAsync(writer, state, context, id);
                var avatarId = body.AvatarId is null ? source.AvatarItemId : RequireAvatar(state.Store, body.AvatarId).ItemId;
                if (name is not null)
                {
                    await RequireFreeNameAsync(state, avatarId, name, null, context);
                }

                var (busy, result) = await writer.RunWithResultAsync(
                    new UiCommand.DuplicateModification(id, name, body.AvatarId is null ? null : avatarId),
                    "modifications",
                    result => result is CommandResult.ModificationCreated created
                        ? ([created.Record.Id], [state.Paths.ModificationFile(created.Record.Id)])
                        : ([], []),
                    context.RequestAborted);
                if (result is not CommandResult.ModificationCreated made)
                {
                    throw new QueryException(500, "commandFailed", "改変を複製できませんでした。");
                }

                context.Response.Headers.Location = $"/v1/modifications/{made.Record.Id}";
                return busy is not null
                    ? Results.Json(new AcceptedAnswer(busy), json.AcceptedAnswer, statusCode: StatusCodes.Status202Accepted)
                    : Results.Json(Catalogs.Modification(state.Snapshot, made.Record.Id), json.ModificationRef, statusCode: StatusCodes.Status201Created);
            }
            finally
            {
                CreatingModification.Release();
            }
        })
            .Takes<ModificationDuplicateRequest>().Produces<ModificationRef>(201)
            .WithSummary("改変を複製する（外した行・blueprint ID・写真は写さない。name を省くと「〇〇のコピー」。書き込み）");

        app.MapPost("/v1/modifications/delete", async (ApiState state, ApiWriter writer, ApiClientRequests requests, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.IdsRequest);
            writer.Guard(context, ApiScopes.Modifications);
            var ids = BatchOf(body.Ids, "ids", "改変の ID");
            var records = await CurrentModificationsAsync(state, ids, context.RequestAborted);

            // 窓の文は保存先の今の記録から作る（ソフトが送った名前は使わない）
            var avatars = state.Store.Avatars.Load().Entries.ToDictionary(entry => entry.ItemId, AvatarNames.ShownName, StringComparer.Ordinal);
            var lines = records.Select(record =>
                $"{record.Name}（{avatars.GetValueOrDefault(record.AvatarItemId) ?? record.AvatarItemId}）"
                + (record.Images.Count > 0 ? $"・写真 {record.Images.Count} 枚" : string.Empty)).ToList();
            return await ConfirmedAsync(
                requests, context, ApiScopes.Modifications, $"次の {records.Count} 件の改変を削除します。貼った写真も消え、元に戻せません。", lines,
                async () =>
                {
                    // 窓の間に消えた改変があれば、どれも消さずに断る（人が見た物と違う物を消さない）
                    await CurrentModificationsAsync(state, ids, CancellationToken.None, conflict: true);
                    return await writer.RunManyAsync(
                        [.. ids.Select(id => (UiCommand)new UiCommand.DeleteModification(id))], "modifications", ids, ids.Select(state.Paths.ModificationFile));
                },
                Results.NoContent);
        })
            .Takes<IdsRequest>().Produces(204).Produces<ConfirmStatus>(202)
            .WithSummary("改変を削除する（200件まで。元に戻せないので Chmonos の画面で1回確かめる：202 と confirmId を返し、結果は /v1/confirms/{confirmId}。信頼したソフトはその場で行い 204。書き込み）");

        app.MapPost("/v1/modifications/{id}/images", async (ApiState state, ApiWriter writer, HttpContext context, string id) =>
        {
            await GuardModificationAsync(writer, state, context, id);
            if (context.Request.ContentLength is > MaxImageBytes)
            {
                throw new QueryException(413, "imageTooLarge", "画像は 20MB までです。");
            }

            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await context.Request.Body.ReadAsync(chunk, context.RequestAborted)) > 0)
            {
                if (buffer.Length + read > MaxImageBytes)
                {
                    throw new QueryException(413, "imageTooLarge", "画像は 20MB までです。");
                }

                buffer.Write(chunk, 0, read);
            }

            if (buffer.Length == 0)
            {
                throw QueryException.Invalid("emptyBody", "本文に画像のバイト（PNG・JPEG・WebP など）を入れてください。");
            }

            var command = new UiCommand.AddModificationImage(id, buffer.ToArray());
            if (await writer.RunAsync(command, "modifications", [id], [state.Paths.ModificationFile(id)], context.RequestAborted) is { } busy)
            {
                return Results.Json(new AcceptedAnswer(busy), json.AcceptedAnswer, statusCode: StatusCodes.Status202Accepted);
            }

            return ApiHost.Json(Catalogs.Modification(state.Snapshot, id, includeDetached: true), json.ModificationRef);
        })
            .Answers<ModificationRef>("改変に写真を足す（本文に画像のバイト。末尾に付く。画像として読めなければ 500 commandFailed。書き込み）");

        app.MapPost("/v1/modifications/{id}/images/remove", async (ApiState state, ApiWriter writer, ApiClientRequests requests, HttpContext context, string id) =>
        {
            var body = await ReadAsync(context.Request, json.ModificationImagesRemoveRequest);
            writer.Guard(context, ApiScopes.Modifications);
            var names = BatchOf(body.Names, "names", "写真のファイル名");
            var record = await GuardModificationAsync(writer, state, context, id);
            RequireImages(record, names);
            return await ConfirmedAsync(
                requests, context, ApiScopes.Modifications, $"改変「{record.Name}」の写真 {names.Count} 枚を削除します。元に戻せません。", names,
                async () =>
                {
                    var current = await state.Store.Modifications.LoadAsync(id, CancellationToken.None)
                        ?? throw new QueryException(409, "changedWhileConfirming", "確かめている間に改変が消えました。何も削除していません。");
                    RequireImages(current, names, conflict: true);
                    return await writer.RunManyAsync(
                        [.. names.Select(name => (UiCommand)new UiCommand.RemoveModificationImage(id, name))], "modifications", [id], [state.Paths.ModificationFile(id)]);
                },
                () => ApiHost.Json(Catalogs.Modification(state.Snapshot, id, includeDetached: true), json.ModificationRef));
        })
            .Takes<ModificationImagesRemoveRequest>().Answers<ModificationRef>("改変の写真を外す（ファイルも消える。元に戻せないので Chmonos の画面で1回確かめる：202 と confirmId。信頼したソフトはその場で行い 200。書き込み）")
            .Produces<ConfirmStatus>(202);

        app.MapPost("/v1/modifications/{id}/images/move", async (ApiState state, ApiWriter writer, HttpContext context, string id) =>
        {
            var body = await ReadAsync(context.Request, json.ModificationImageMoveRequest);
            var record = await GuardModificationAsync(writer, state, context, id);
            RequireImages(record, [body.Name]);
            if (body.Delta == 0)
            {
                throw QueryException.Invalid("invalidDelta", "delta に動かす数（前へは負、後ろへは正）を書いてください。");
            }

            return await ModificationAfterWriteAsync(state, writer, new UiCommand.MoveModificationImage(id, body.Name, body.Delta), id, context);
        })
            .Takes<ModificationImageMoveRequest>().Answers<ModificationRef>("改変の写真を動かす（delta：前へは負、後ろへは正。端で止まる。書き込み）");
    }

    /// <summary>まとめての要求の ID・名前（1〜200件・空と重なりは入力の誤り）。</summary>
    private static IReadOnlyList<string> BatchOf(IReadOnlyList<string>? values, string field, string what)
    {
        if (values is not { Count: > 0 } list || list.Any(string.IsNullOrEmpty))
        {
            throw QueryException.Invalid("invalidIds", $"{field} に{what}を1つ以上書いてください。");
        }

        if (list.Count > MaxBatch)
        {
            throw QueryException.Invalid("tooMany", $"{field} は {MaxBatch} 件までです。");
        }

        if (list.Distinct(StringComparer.Ordinal).Count() != list.Count)
        {
            throw QueryException.Invalid("duplicateIds", $"{field} に同じ物が2回あります。");
        }

        return list;
    }

    /// <summary>保存先の今の改変（どれか無ければ 404。窓の後の照らし直しでは 409）。</summary>
    private static async Task<IReadOnlyList<ModificationRecord>> CurrentModificationsAsync(
        ApiState state, IReadOnlyList<string> ids, CancellationToken cancellationToken, bool conflict = false)
    {
        var records = new List<ModificationRecord>(ids.Count);
        foreach (var id in ids)
        {
            ModificationRecord? record = null;
            try
            {
                record = await state.Store.Modifications.LoadAsync(id, cancellationToken);
            }
            catch (ArgumentException)
            {
                // 改変の ID の形でない。無いのと同じに答える
            }

            records.Add(record ?? throw (conflict
                ? new QueryException(409, "changedWhileConfirming", $"確かめている間に改変 {id} が消えました。何も削除していません。")
                : QueryException.NotFound("modificationNotFound", $"改変 {id} は見つかりません。")));
        }

        return records;
    }

    /// <summary>名前の写真が改変にあるか（無ければ 404。窓の後の照らし直しでは 409）。</summary>
    private static void RequireImages(ModificationRecord record, IReadOnlyList<string> names, bool conflict = false)
    {
        foreach (var name in names)
        {
            if (!record.Images.Any(image => string.Equals(image.FileName, name, StringComparison.OrdinalIgnoreCase)))
            {
                throw conflict
                    ? new QueryException(409, "changedWhileConfirming", $"確かめている間に写真 {name} が外れました。何も削除していません。")
                    : QueryException.NotFound("imageNotFound", $"この改変に写真 {name} はありません。");
            }
        }
    }

    /// <summary>そのアバターに同じ名前の改変が無いか（<paramref name="self"/> は名前を変える改変自身。無ければ 409）。</summary>
    private static async Task RequireFreeNameAsync(ApiState state, string avatarId, string name, string? self, HttpContext context)
    {
        var existing = await state.Store.Modifications.LoadAllAsync(context.RequestAborted);
        if (existing.Modifications.Any(record => record.Id != self
                && record.AvatarItemId == avatarId && string.Equals(record.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            throw new QueryException(409, "modificationNameTaken", "このアバターに同じ名前の改変が既にあります。");
        }
    }
}

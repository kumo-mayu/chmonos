using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Query;

namespace Chmonos.Api;

/// <summary>
/// 統計を読む道と、アバターの登録簿・共通素体・ショップのメモ・ファイルのバリエーションを書く道（2026-12-04。ユーザ「1-7は全部足しても良い」の 3・5・6・7。
/// docs/spec/local-api-registry.md）。
///
/// 出すのは取り返しのつく物だけ：素体を消す（<see cref="UiCommand.DeleteBase"/>）・画像を外す・名前を変えて別の素体と1つにする（統合）は、
/// 確かめの窓が API に入るまで出さない（取り消せない。後で足す）。名前の変更は、変えた先の名前が既にあれば 409 で断る（統合にしない）。
/// 書く前の確かめは保存先の今の登録簿で行う（写しは取り込みの間は古い。対応アバターの道と同じ・点検38）。答えは写しから作る
/// </summary>
internal static partial class ApiEndpoints
{
    /// <summary>
    /// 素体の画像として受け取る大きさの上限。BOOTH から画像を受け取るときの上限（<c>BoothClient.MaxImageBytes</c>・20MB）に揃えた：
    /// 商品の画像と同じ圧縮を通すので、それより大きい絵は商品の画像でも扱っていない
    /// </summary>
    private const int BaseImageBytes = 20 * 1024 * 1024;

    private static void MapRegistry(WebApplication app)
    {
        var json = QueryJson.Context;

        // ---- 統計（読むだけ。どのトークンでも読める） ----

        app.MapGet("/v1/stats", (ApiState state, bool? includeHidden, bool? includeAdult) =>
        {
            // 写しは1回だけ取る（数える間に差し替わっても、同じ写しの数で答える）
            var snapshot = state.Snapshot;
            var unresolved = state.UnresolvedList.Count(snapshot);
            return ApiHost.Json(StatsAnswers.Build(snapshot, includeHidden ?? true, includeAdult ?? true, unresolved), json.StatsAnswer);
        })
            .Answers<StatsAnswer>(
                "統計（画面の統計と同じ数え方。支出・ディスクの使用量と重複・カテゴリ・タグ・アバターごとの件数・属性・積み残し）。記録の値から数え、ファイルを読み直さない。includeHidden・includeAdult=false で外す");

        // ---- アバターの登録簿（アバターの管理の画面と同じ命令） ----

        app.MapPut("/v1/avatars/{id}/name", async (ApiState state, ApiWriter writer, HttpContext context, string id) =>
        {
            var body = await ReadAsync(context.Request, json.AvatarNameRequest);
            writer.Guard(context, ApiWriteKinds.Avatars);
            RequireAvatar(state.Store, id);
            return await AvatarAfterWriteAsync(state, writer, new UiCommand.SetAvatarName(id, body.Name?.Trim() ?? string.Empty), id, context);
        })
            .Takes<AvatarNameRequest>().Answers<AvatarEntryRef>("アバターの名前を付ける（空か null で自動の名前に戻す。書き込み）");

        app.MapPost("/v1/avatars/{id}/aliases", async (ApiState state, ApiWriter writer, HttpContext context, string id) =>
        {
            var body = await ReadAsync(context.Request, json.AliasRequest);
            writer.Guard(context, ApiWriteKinds.Avatars);
            RequireAvatar(state.Store, id);

            // 画面と同じく2字から（1字の別名は、検出の照合でほかの名前の中に紛れて当たる）。命令は黙って捨てるので、ここで断る
            var text = body.Text?.Trim() ?? string.Empty;
            if (text.Length < 2)
            {
                throw QueryException.Invalid("invalidAlias", "text には2字以上の別名を書いてください。");
            }

            return await AvatarAfterWriteAsync(state, writer, new UiCommand.AddAvatarAlias(id, text), id, context);
        })
            .Takes<AliasRequest>().Answers<AvatarEntryRef>("アバターに別名を足す（消した別名なら戻す。書き込み）");

        app.MapPost("/v1/avatars/{id}/aliases/remove", async (ApiState state, ApiWriter writer, HttpContext context, string id) =>
        {
            var body = await ReadAsync(context.Request, json.AliasRequest);
            writer.Guard(context, ApiWriteKinds.Avatars);
            var entry = RequireAvatar(state.Store, id);
            var text = body.Text?.Trim() ?? string.Empty;
            if (!entry.Aliases.Any(alias => !alias.Rejected && string.Equals(alias.Text, text, StringComparison.CurrentCultureIgnoreCase)))
            {
                throw QueryException.NotFound("aliasNotFound", "このアバターにその別名はありません。");
            }

            return await AvatarAfterWriteAsync(state, writer, new UiCommand.RemoveAvatarAlias(id, text), id, context);
        })
            .Takes<AliasRequest>().Answers<AvatarEntryRef>("アバターの別名を外す（自動で覚えた別名は消した印を残し、次の検出でも戻らない。書き込み）");

        app.MapPut("/v1/avatars/{id}/owned", async (ApiState state, ApiWriter writer, HttpContext context, string id) =>
        {
            var body = await ReadAsync(context.Request, json.FlagRequest);
            writer.Guard(context, ApiWriteKinds.Avatars);
            RequireAvatar(state.Store, id);
            return await AvatarAfterWriteAsync(state, writer, new UiCommand.SetAvatarOwned(id, body.Value), id, context);
        })
            .Takes<FlagRequest>().Answers<AvatarEntryRef>("アバターを手で「持っている」にする・外す（本体のファイルを持っていれば外しても持っている。書き込み）");

        app.MapPut("/v1/avatars/{id}/memo", async (ApiState state, ApiWriter writer, HttpContext context, string id) =>
        {
            var body = await ReadAsync(context.Request, json.MemoRequest);
            writer.Guard(context, ApiWriteKinds.Avatars);
            RequireAvatar(state.Store, id);
            return await AvatarAfterWriteAsync(state, writer, new UiCommand.SetAvatarMemo(id, body.Memo), id, context);
        })
            .Takes<MemoRequest>().Answers<AvatarEntryRef>("アバターのメモを書く（null か空で消す。書き込み）");

        app.MapPut("/v1/avatars/{id}/base", async (ApiState state, ApiWriter writer, HttpContext context, string id) =>
        {
            var body = await ReadAsync(context.Request, json.BaseLinkRequest);
            writer.Guard(context, ApiWriteKinds.Avatars);
            RequireAvatar(state.Store, id);

            // 一覧にある素体だけ（命令は無い名前なら素体を作るが、綴りの違いで素体が増えないよう、作るのは POST /v1/avatar-bases に分ける）
            var baseName = RequireBase(state.Store, body.BaseName);
            return await AvatarAfterWriteAsync(state, writer, new UiCommand.SetAvatarBase(id, baseName), id, context);
        })
            .Takes<BaseLinkRequest>().Answers<AvatarEntryRef>("アバターの共通素体を決める（一覧にある素体だけ。書き込み）");

        app.MapPost("/v1/avatars/{id}/base/remove", async (ApiState state, ApiWriter writer, HttpContext context, string id) =>
        {
            var body = await ReadAsync(context.Request, json.BaseLinkRequest);
            writer.Guard(context, ApiWriteKinds.Avatars);
            var entry = RequireAvatar(state.Store, id);

            // 手で決めた所属が無ければ、名前から推した所属を見る（命令はどちらも外す。答えの baseName と同じ見方）
            var registry = state.Store.Avatars.Load();
            var current = string.IsNullOrWhiteSpace(entry.BaseName) ? AvatarCompatibilityIndex.Build(registry).BaseNameOf(id) : entry.BaseName;
            if (!AvatarBaseNames.Same(current?.Trim(), body.BaseName?.Trim()))
            {
                throw QueryException.NotFound("notInBase", "このアバターはその共通素体に入っていません。");
            }

            return await AvatarAfterWriteAsync(state, writer, new UiCommand.RemoveAvatarFromBase(id, current!), id, context);
        })
            .Takes<BaseLinkRequest>().Answers<AvatarEntryRef>("アバターを共通素体から外す（名前から推した仲間は「素体に入れない」の印を立てる。書き込み）");

        // ---- 共通素体 ----

        app.MapPost("/v1/avatar-bases", async (ApiState state, ApiWriter writer, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.NameRequest);
            writer.Guard(context, ApiWriteKinds.Avatars);
            var name = NameText.Normalize(body.Name ?? string.Empty);
            if (name.Length == 0)
            {
                throw QueryException.Invalid("invalidName", "name に共通素体の名前を書いてください。");
            }

            var (busy, result) = await writer.RunWithResultAsync(
                new UiCommand.AddBase(name), "avatars", _ => ([], [state.Paths.AvatarRegistryFile]), context.RequestAborted);
            if (busy is not null)
            {
                return Results.Json(new AcceptedAnswer(busy), json.AcceptedAnswer, statusCode: StatusCodes.Status202Accepted);
            }

            var outcome = result is CommandResult.BaseAdded added ? added.Outcome : AvatarBaseAddOutcome.AlreadyThere;
            var text = outcome switch
            {
                AvatarBaseAddOutcome.Added => "added",
                AvatarBaseAddOutcome.Restored => "restored",
                _ => "alreadyThere",
            };

            // 足した・戻したときは 201（もうあったときは何も書いていないので 200）
            return Results.Json(
                new AvatarBaseAddAnswer(text, BaseOf(state.Snapshot, name)),
                json.AvatarBaseAddAnswer,
                statusCode: outcome == AvatarBaseAddOutcome.AlreadyThere ? StatusCodes.Status200OK : StatusCodes.Status201Created);
        })
            .Takes<NameRequest>().Answers<AvatarBaseAddAnswer>("共通素体を足す（どのアバターにもまだ結ばない。消していた素体なら戻す。書き込み）");

        app.MapPost("/v1/avatar-bases/rename", async (ApiState state, ApiWriter writer, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.BaseRenameRequest);
            writer.Guard(context, ApiWriteKinds.Avatars);
            var oldName = RequireBase(state.Store, body.Name);
            var newName = NameText.Normalize(body.NewName ?? string.Empty);
            if (newName.Length == 0)
            {
                throw QueryException.Invalid("invalidName", "newName に新しい名前を書いてください。");
            }

            // 変えた先の名前が既にある（消した素体も）なら断る。統合は取り消せないので画面に残す。
            // 大文字小文字だけを変えるのは同じ素体なので通す。
            // ここは早く断るための確かめで、決め手は命令（NoMerge）が登録簿の錠の中で行う確かめ。ここを通った後に別の要求が
            // 同じ名前へ改名しても、統合にはならずに 409 になる（Codex の点検 2026-12-06・1件目）
            if (!AvatarBaseNames.Same(oldName, newName)
                && state.Store.Avatars.Load().BaseGroups.Any(group => AvatarBaseNames.Same(group.Name, newName)))
            {
                throw new QueryException(409, "baseNameTaken", "その名前の共通素体が既にあります。1つにまとめるのは Chmonos の画面で行ってください。");
            }

            // 命令は宣言している商品の記録と保存した検索の「base:名前」も書き換えるので、それも写しの読み直しに入れる
            // （直後の GET /v1/items/{id}・/v1/saved-searches が前の名前のまま、にしない）
            var declaring = state.Snapshot.Items
                .Where(item => item.Local.AvatarBases.Any(link => AvatarBaseNames.Same(link.BaseName, oldName)))
                .Select(item => item.Id)
                .ToList();
            var (busy, result) = await writer.RunWithResultAsync(
                new UiCommand.RenameBase(oldName, newName, NoMerge: true),
                "avatarBases",
                _ => (declaring, [state.Paths.AvatarRegistryFile, state.Paths.SavedSearchesFile, .. declaring.Select(state.Paths.ItemFile)]),
                context.RequestAborted,
                failure: failed => failed is CommandResult.BaseNameTaken
                    ? new QueryException(409, "baseNameTaken", "その名前の共通素体が既にあります。1つにまとめるのは Chmonos の画面で行ってください。")
                    : null);
            if (busy is not null)
            {
                return Results.Json(new AcceptedAnswer(busy), json.AcceptedAnswer, statusCode: StatusCodes.Status202Accepted);
            }

            var rewritten = result is CommandResult.Counted counted ? counted.Count : 0;
            return ApiHost.Json(new AvatarBaseRenameAnswer(BaseOf(state.Snapshot, newName), rewritten), json.AvatarBaseRenameAnswer);
        })
            .Takes<BaseRenameRequest>().Answers<AvatarBaseRenameAnswer>(
                "共通素体の名前を変える（アバターの所属・商品の宣言・保存した検索の条件も付いていく。変えた先の名前が既にあれば 409。書き込み）");

        app.MapPut("/v1/avatar-bases/image", async (ApiState state, ApiWriter writer, HttpContext context, string? name) =>
        {
            writer.Guard(context, ApiWriteKinds.Avatars);
            var baseName = RequireBase(state.Store, name);
            var bytes = await ReadImageAsync(context);
            var busy = (await writer.RunWithResultAsync(
                new UiCommand.SetBaseImage(baseName, bytes),
                "avatars",
                _ => ([], [state.Paths.AvatarRegistryFile]),
                context.RequestAborted,
                failure: failed => QueryException.Invalid("notImage", failed.Message))).Busy;
            return busy is not null
                ? Results.Json(new AcceptedAnswer(busy), json.AcceptedAnswer, statusCode: StatusCodes.Status202Accepted)
                : Results.NoContent();
        })
            // 受ける種類（Accepts）は書かない：書くと Content-Type が違う要求を、許しを見る前に 415 で断る（形は圧縮の部品が中身で見る）
            .Produces(StatusCodes.Status204NoContent)
            .WithSummary("共通素体に画像を付ける（本文は画像のバイト列・20MB まで。name は素体の名前。前の画像と差し替える。書き込み）");

        // ---- ショップのメモ（タグ・属性・メモの許し） ----

        app.MapPut("/v1/shops/{key}/memo", async (ApiState state, ApiWriter writer, HttpContext context, string key) =>
        {
            var body = await ReadAsync(context.Request, json.MemoRequest);
            writer.Guard(context, ApiWriteKinds.Tags);
            var shop = Catalogs.Shop(state.Snapshot, key);
            var memo = string.IsNullOrWhiteSpace(body.Memo) ? null : body.Memo;

            // 見分け用の名前は今の名前を控え、uuid は渡さない（今の控えのまま。ショップの画面と同じ当て方）
            var command = new UiCommand.ChangeShopNote(shop.Key, shop.Name, null, note => note with { Memo = memo });
            if (await writer.RunAsync(command, "shops", [shop.Key], [state.Paths.ShopNotesFile], context.RequestAborted) is { } busy)
            {
                return Results.Json(new AcceptedAnswer(busy), json.AcceptedAnswer, statusCode: StatusCodes.Status202Accepted);
            }

            return ApiHost.Json(Catalogs.Shop(state.Snapshot, shop.Key), json.ShopEntryRef);
        })
            .Takes<MemoRequest>().Answers<ShopEntryRef>("ショップのメモを書く（null か空で消す。星は変えない。書き込み）");

        // ---- ファイルとバリエーションの対応（商品の記録に書くので、編集画面で開いている商品は断る） ----

        app.MapPatch("/v1/items/{id}/file-variations", async (ApiState state, ApiWriter writer, HttpContext context, string id) =>
        {
            var body = await ReadAsync(context.Request, json.FileVariationsRequest);

            // 許しを先に見る（許していないソフトには、中身の誤りより先に 403 を返す。ほかの道と同じ順）
            using var claim = writer.GuardItem(context, id, ApiWriteKinds.Variations);
            if (body.Variations is not { Count: > 0 } wanted)
            {
                throw QueryException.Invalid("invalidVariations", "variations にファイルのハッシュとバリエーション ID（外すなら null）を1つ以上書いてください。");
            }

            var item = await CurrentItemAsync(state, id, context);

            // 当てられるのは、その商品のファイルと、その商品のバリエーション（BOOTH の種類と購入の記録にある種類）だけ
            var hashes = item.Local.LocalFiles.Select(file => file.Hash).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var variations = item.Booth.Variations.Select(variation => variation.Id)
                .Concat(item.Local.Purchases.Select(purchase => purchase.VariationId).OfType<long>())
                .ToHashSet();
            foreach (var (hash, variationId) in wanted)
            {
                if (!hashes.Contains(hash))
                {
                    throw QueryException.Invalid("unknownFile", $"{hash} はこの商品のファイルのハッシュではありません。");
                }

                if (variationId is { } value && !variations.Contains(value))
                {
                    throw QueryException.Invalid("unknownVariation", $"バリエーション {value} はこの商品の種類にありません。");
                }
            }

            return await ItemAfterWriteAsync(state, writer, new UiCommand.SetFileVariations(id, wanted), id, context);
        })
            .Takes<FileVariationsRequest>().Answers<ItemDetail>("ファイルがどのバリエーションの物かを付け直す（名指ししたファイルだけ。null で外す。書き込み）");
    }

    /// <summary>登録簿に書いた後の答え：そのアバター。取り込みの途中なら 202。</summary>
    private static async Task<IResult> AvatarAfterWriteAsync(ApiState state, ApiWriter writer, UiCommand command, string id, HttpContext context)
    {
        if (await writer.RunAsync(command, "avatars", [id], [state.Paths.AvatarRegistryFile], context.RequestAborted) is { } busy)
        {
            return Results.Json(new AcceptedAnswer(busy), QueryJson.Context.AcceptedAnswer, statusCode: StatusCodes.Status202Accepted);
        }

        return ApiHost.Json(
            Catalogs.Avatars(state.Snapshot).FirstOrDefault(avatar => avatar.Id == id)
                ?? throw QueryException.NotFound("avatarNotFound", $"登録簿にないアバターです: {id}"),
            QueryJson.Context.AvatarEntryRef);
    }

    /// <summary>写しの共通素体1つ（消した物も）。読み直しの後に無ければ null。</summary>
    private static AvatarBaseRef? BaseOf(QuerySnapshot snapshot, string name)
        => Catalogs.AvatarBases(snapshot, includeRejected: true).FirstOrDefault(group => AvatarBaseNames.Same(group.Name, name));

    /// <summary>画像の本文を上限まで読む（大きすぎれば 413。空なら 400）。</summary>
    private static async Task<byte[]> ReadImageAsync(HttpContext context)
    {
        if (context.Request.ContentLength > BaseImageBytes)
        {
            throw new QueryException(413, "bodyTooLarge", $"画像が大きすぎます（上限 {BaseImageBytes:N0} バイト）。");
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[64 * 1024];
        int read;
        while ((read = await context.Request.Body.ReadAsync(chunk, context.RequestAborted)) > 0)
        {
            if (buffer.Length + read > BaseImageBytes)
            {
                throw new QueryException(413, "bodyTooLarge", $"画像が大きすぎます（上限 {BaseImageBytes:N0} バイト）。");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.Length > 0 ? buffer.ToArray() : throw QueryException.Invalid("emptyImage", "本文に画像のバイト列を送ってください。");
    }
}

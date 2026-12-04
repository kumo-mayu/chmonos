using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Chmonos.Query;

namespace Chmonos.Api;

/// <summary>
/// 外のソフトの情報の値をまとめて書く（<c>POST /v1/extensions/{ns}/batch</c>。docs/spec/local-api-extensions-api.md「まとめて書く」）。
/// 1件ずつの PUT を何万回も受けると、ファイルの書き込み・変化の知らせ・画面の数え直しが同じ回数起きるため、1回で200件まで受ける。
/// 変化の知らせは1回の batch につき付け先の種類ごとに1件（<see cref="PublishBatchValues"/>）。
/// 先に全部を確かめ、1件でも誤りがあれば何も書かない（ユーザ判断 2026-11-28）。書くのは1件ずつ今の PUT・PATCH と同じ命令で、錠も1件ずつ取り直す
/// </summary>
internal static partial class ApiEndpoints
{
    /// <summary>
    /// まとめて書く体の上限。1件の値の上限（16KB）に、1件の URL と同じく JSON の書き方の違い（\u 書き・空白）の余裕を4倍見て、件数の上限を掛けた（12.5MiB）。
    /// これを超える体は読み切らずに断る
    /// </summary>
    private const int ExtensionBatchBodyBytes = ExtensionLimits.BatchEntries * ExtensionLimits.ValueBytes * 4;

    private static void MapExtensionBatch(WebApplication app)
    {
        app.MapPost("/v1/extensions/{ns}/batch", async (ApiState state, ApiWriter writer, ChangeFeed feed, HttpContext context, string ns) =>
        {
            var name = RequireNamespace(ns);
            RequireOwner(writer, context, name);
            var body = await ReadLimitedAsync(context, QueryJson.Context.ExtensionBatchRequest, ExtensionBatchBodyBytes);
            var entries = body.Entries ?? throw QueryException.Invalid("invalidBatch", "entries に書く物の配列を書いてください。");

            // 件数は一番先に見る（付け先の値を200件より多く読んでから断らない）。code は items/batch とそろえた
            if (entries.Count > ExtensionLimits.BatchEntries)
            {
                throw QueryException.Invalid("invalidLimit", $"一度に書けるのは {ExtensionLimits.BatchEntries} 件までです。");
            }

            var checkedEntries = CheckBatch(state, name, entries);
            return ApiHost.Json(await WriteBatchAsync(state, writer, feed, context, name, checkedEntries), QueryJson.Context.ExtensionBatchAnswer);
        })
            .Takes<ExtensionBatchRequest>()
            .Answers<ExtensionBatchAnswer>("ソフトの情報の値をまとめて書く（持ち主だけ。200件まで。1件ずつ put か patch。先に全部を確かめ、1件でも誤りがあれば何も書かず、何件目が何の誤りかを errors で返す。変化の知らせは付け先の種類ごとに1件。書き込み extensions）")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);
    }

    private sealed record CheckedBatchEntry(int Index, ExtensionTarget Target, bool Replace, IReadOnlyDictionary<string, System.Text.Json.JsonElement> Values);

    /// <summary>
    /// 全部を確かめる。1件でも誤りがあれば、全部の誤りを errors に載せて断る（書く前に返すので何も書かない）。
    /// 確かめは錠の外で今のファイルに当てる。書く時に錠の中でもう一度当てる（その間に宣言が変われば <see cref="ExtensionBatchAnswer.Failed"/>）
    /// </summary>
    private static List<CheckedBatchEntry> CheckBatch(ApiState state, string ns, IReadOnlyList<ExtensionBatchEntry?> entries)
    {
        var snapshot = state.Snapshot;
        var schema = state.Store.Extensions.LoadSchema(ns);
        var errors = new List<(int Status, BatchEntryError Error)>();
        var result = new List<CheckedBatchEntry>();
        var seen = new HashSet<ExtensionTarget>();
        for (var index = 0; index < entries.Count; index++)
        {
            var (entry, status, problem) = CheckBatchEntry(state, snapshot, schema, ns, entries[index], index, seen);
            if (entry is not null)
            {
                result.Add(entry);
            }
            else
            {
                errors.Add((status, problem!));
            }
        }

        if (errors.Count == 0)
        {
            return result;
        }

        // 全体はいつも 400 invalidBatch にし、1件ずつの状態と code は errors に入れる（ユーザ判断 2026-11-28）。
        // 最初の1件の物で全体を返すと、同じ中身でも並べた順で 409 や 413 に変わり、状態で分けるソフトが迷う。
        // 404 を全体に出すと、URL を打ち間違えた時の 404 とも見分けられない。体そのものが大きすぎる 413 は読む前に返すので別
        var (_, first) = errors[0];
        throw new QueryException(
            400,
            "invalidBatch",
            $"{errors.Count} 件の誤りがあるので、何も書いていません（最初は {first.Index} 番目：{first.Detail}）。")
        {
            Errors = [.. errors.Select(error => error.Error)],
        };
    }

    private static (CheckedBatchEntry? Entry, int Status, BatchEntryError? Error) CheckBatchEntry(
        ApiState state, QuerySnapshot snapshot, ExtensionSchemaFile? schema, string ns, ExtensionBatchEntry? entry, int index, HashSet<ExtensionTarget> seen)
    {
        (CheckedBatchEntry?, int, BatchEntryError?) Fail(int status, string code, string detail) => (null, status, new BatchEntryError(index, status, code, detail));

        if (entry is null)
        {
            return Fail(400, "invalidEntry", "entries に null は書けません。");
        }

        bool replace;
        switch (entry.Mode)
        {
            case null or "patch":
                replace = false;
                break;
            case "put":
                replace = true;
                break;
            default:
                return Fail(400, "invalidEntry", "mode は put か patch です。");
        }

        if (entry.Values is null)
        {
            return Fail(400, "invalidEntry", "values に欄と値を書いてください。");
        }

        ExtensionTarget target;
        try
        {
            target = ResolveBatchTarget(snapshot, entry.Target, entry.Key);
        }
        catch (QueryException exception)
        {
            return Fail(exception.Status, exception.Code, exception.Message);
        }

        // 同じ付け先を2件書くと、2件目の確かめ（重ねた後の大きさ・PATCH の重ね）が1件目を書く前の値に当たって正しくならない
        if (!seen.Add(target))
        {
            return Fail(400, "duplicateTarget", $"付け先 {target} が2回あります（1回にまとめてください）。");
        }

        if (!state.Store.Extensions.TargetExists(target))
        {
            return Fail(404, "targetNotFound", $"付け先 {target} は見つかりません。");
        }

        var (_, problem) = ExtensionValues.Apply(schema, state.Store.Extensions.LoadValues(ns, target), entry.Values, replace);
        return problem is not null
            ? Fail(problem.Status, problem.Code, problem.Message)
            : (new CheckedBatchEntry(index, target, replace, entry.Values), 0, null);
    }

    /// <summary>付け先を1件の URL と同じ道で引く（写しで引いた物自身の鍵に直す）。全体は鍵を省くか <c>global</c>。</summary>
    private static ExtensionTarget ResolveBatchTarget(QuerySnapshot snapshot, string? kind, string? key)
    {
        if (kind == ExtensionTarget.GlobalKind)
        {
            return key is null or ExtensionTarget.GlobalKind
                ? ExtensionTarget.Global
                : throw QueryException.Invalid("invalidEntry", "global の key は省くか global です。");
        }

        if (string.IsNullOrEmpty(key))
        {
            throw QueryException.Invalid("invalidEntry", "key に付け先の鍵を書いてください。");
        }

        return kind switch
        {
            ExtensionTarget.Items => ResolveItem(snapshot, key),
            ExtensionTarget.Modifications => ResolveModification(snapshot, key),
            ExtensionTarget.Files => ResolveFile(snapshot, key),
            ExtensionTarget.Shops => ResolveShop(snapshot, key),
            _ => throw QueryException.Invalid("invalidEntry", "target は items・modifications・files・shops・global のどれかです。"),
        };
    }

    /// <summary>
    /// 1件ずつ、今の PUT・PATCH と同じ命令で書く（錠は1件ごとに取り直す。全部を1回の錠で抱えると、その間ほかの書き込みと商品を外す片付けが待たされる）。
    /// 変化の知らせは命令では流さず（<c>ChangedBy</c> を null にして置き場の出来事を止める）、最後に付け先の種類ごとに1件にまとめて流す
    /// （ユーザ判断 2026-12-01）。止めるのはこの batch の命令だけなので、並んで来たほかの書き込みの知らせは今どおり1件ずつ流れる
    /// （batch の間だけ置き場の出来事を全部止める作りにすると、それを落とす）。途中で止まっても finally で流すので、書けた件の知らせを失わない。
    /// 画面への知らせも最後に1回。やりかけの記録には載せない：1件ずつは今の PUT と同じで、送り直せば同じ結果になる
    /// </summary>
    private static async Task<ExtensionBatchAnswer> WriteBatchAsync(
        ApiState state, ApiWriter writer, ChangeFeed feed, HttpContext context, string ns, IReadOnlyList<CheckedBatchEntry> entries)
    {
        var written = new List<ExtensionBatchWritten>();
        var missing = new List<ExtensionBatchTargetRef>();
        var failed = new List<BatchEntryError>();
        var itemIds = new List<string>();

        // 知らせに載せる種類と鍵（書いた順）。錠の中で書く値ができた時点で控える：命令の戻りを待って控えると、書いた後に要求が切れて抜けた件を落とす
        // （書けなかった件を余分に知らせても、受け手が読み直すだけで害は無い）
        var changed = new List<(string Kind, List<string> Keys)>();
        try
        {
            foreach (var entry in entries)
            {
                var gone = false;
                ExtensionProblem? refused = null;
                ExtensionValueFile? file = null;
                var command = new UiCommand.ChangeExtensionValues(ns, entry.Target, (schema, current) =>
                {
                    // 確かめた後に商品・改変を外した物は書かない（外した後の値を残さない。items/batch の missing とそろえた）
                    if (!state.Store.Extensions.TargetExists(entry.Target))
                    {
                        gone = true;
                        return null;
                    }

                    var (values, problem) = ExtensionValues.Apply(schema, current, entry.Values, entry.Replace);
                    refused = problem;
                    file = values is null ? null : new ExtensionValueFile { Values = values };
                    if (file is not null)
                    {
                        var index = changed.FindIndex(group => group.Kind == entry.Target.Kind);
                        if (index < 0)
                        {
                            changed.Add((entry.Target.Kind, []));
                            index = changed.Count - 1;
                        }

                        changed[index].Keys.Add(entry.Target.Key);
                    }

                    return file;
                }, ChangedBy: null);
                await writer.ExecuteAsync(command, context.RequestAborted);

                if (gone)
                {
                    missing.Add(new ExtensionBatchTargetRef(entry.Index, entry.Target.Kind, entry.Target.Key));
                }
                else if (refused is not null)
                {
                    // 確かめた後に宣言が変わった（欄を外した・消し始めた・型を変えた）。この件だけ書かずに続ける（ユーザ判断 2026-11-28）
                    failed.Add(new BatchEntryError(entry.Index, refused.Status, refused.Code, refused.Message));
                }
                else if (file is not null)
                {
                    written.Add(new ExtensionBatchWritten(entry.Index, entry.Target.Kind, entry.Target.Key, ValueTag(file, showHidden: false)));
                    if (entry.Target.Kind == ExtensionTarget.Items)
                    {
                        itemIds.Add(entry.Target.Key);
                    }
                }
            }
        }
        finally
        {
            PublishBatchValues(feed, ns, changed, state.Clock());
            if (written.Count > 0)
            {
                writer.NoteWritten("extensions", itemIds);
            }
        }

        return new ExtensionBatchAnswer(ns, written, missing, failed);
    }

    /// <summary>
    /// まとめて書いた値の知らせ。種類ごとに1件で、parts は鍵を省いた <c>[ns, 付け先の種類]</c>（「この種類のどれかが変わった」。全体は1件の時と同じ形）。
    /// 商品は書いた ID を itemIds に載せる：見張りの <c>changed</c> も1件の知らせに変わった商品の ID を全部載せるので、それにそろえた。
    /// 改変・ファイル・ショップは書いた鍵を keys に載せる：鍵が無いと受け手はどれを読み直すか決められず、値のある付け先を引く口も商品にしか無い
    /// （ユーザ判断 2026-12-01「Bにしましょう」）。全体は鍵が1つなので載せない。
    /// 同じ batch で同じ付け先は2回書けないので、どちらも多くても200件。changedBy は1件の時と同じく名前空間。
    /// 設定の「情報を消す」も同じ形で流す（<see cref="PublishValues"/>。changedBy は user。鍵は値のあった付け先の全部で、200件を超え得る）
    /// </summary>
    private static void PublishBatchValues(ChangeFeed feed, string ns, IReadOnlyList<(string Kind, List<string> Keys)> changed, DateTimeOffset at, string? changedBy = null)
    {
        changedBy ??= ns;
        foreach (var (kind, keys) in changed)
        {
            var isItems = kind == ExtensionTarget.Items;
            var hasKeys = !isItems && kind != ExtensionTarget.GlobalKind;
            feed.Publish("extensions", [ns, kind], isItems ? keys : [], null, at, changedBy: changedBy, keys: hasKeys ? keys : null);
        }
    }
}

using System.Text.Json;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Chmonos.Query;

namespace Chmonos.Api;

/// <summary>
/// ソフトごとの許し（plan 31・docs/spec/api-clients.md）：ソフトが許しを求め、人が画面で許したときだけ、そのソフトだけのトークンを1回返す。
/// 求めるのと結果を取るのはトークンなし（トークンを持たないソフトが来る道）。Host とオリジンの守りは他の道と同じ
/// </summary>
internal static class ApiClientEndpoints
{
    public const string RequestPath = "/v1/clients/request";

    public const string ResultPath = "/v1/clients/request/result";

    /// <summary>名前の長さの上限。窓とログに出す物で、長い名前で窓を埋められないように（ふつうのソフトの名前は数十字に収まる）。</summary>
    internal const int MaxNameLength = 64;

    /// <summary>結果を待つ上限（秒）。道具の HTTP の時間切れ（HttpClient の既定は100秒）より十分短く。</summary>
    internal const int MaxWaitSeconds = 30;

    public static void Map(WebApplication app)
    {
        var json = QueryJson.Context;

        app.MapPost(RequestPath, async (ApiState state, ApiClientRequests requests, IConnectionOwners owners, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.ClientRequestBody);
            PluginManifest? manifest = null;
            string name;
            IReadOnlyList<string> orderedScopes;
            string? ns;
            if (body.Manifest is { ValueKind: not JsonValueKind.Null } element)
            {
                // 2つの形を混ぜると、どちらが効くかをソフトが取り違える（docs/spec/plugin-manifest.md「送る口と流れ」）
                if (body.Name is not null || body.Scopes is not null || body.Namespace is not null)
                {
                    throw QueryException.Invalid("invalidRequest", "manifest を書くときは、name・scopes・namespace は manifest の中に書いてください。");
                }

                manifest = PluginManifests.Check(element);
                (name, orderedScopes, ns) = (manifest.Name, manifest.Scopes, manifest.Namespace);
            }
            else
            {
                (name, orderedScopes, ns) = CheckRequest(body.Name, body.Scopes, body.Namespace);
            }

            // 接続を開いた exe は、答えを返す前に引く（返して接続が閉じると TCP の表から消える）。
            // ブラウザのページなら、オリジンも添える（許可したオリジンの決まりは守りで通っている）。
            // 止めているかを見るのに要るので、画面の有無より先に引く
            var exePath = owners.ExePathOf(context.Connection.LocalPort, context.Connection.RemotePort);
            var origin = context.Request.Headers.Origin is { Count: > 0 } header ? header.ToString() : null;

            // 人が拒否を続けたソフトは、窓を出さずに断る（人が設定で止めを外せば、また聞く）。
            // 名前空間より先に見る：止めているソフトに、名前空間の持ち主が居るかどうかを答えない（止めた事を先に伝える）
            if (state.Clients.IsBlocked(name, exePath, origin))
            {
                throw new QueryException(403, "requestBlocked", "このソフトの求めは、拒否が続いたため止めています。Chmonos の設定の「API」で止めを外してから、もう一度求めてください。");
            }

            // 画面を出していない（--headless で窓が無い）なら、待たせずに断る
            if (!requests.CanAsk)
            {
                throw new QueryException(503, "approvalUnavailable", "Chmonos の画面を開いてから、もう一度求めてください。");
            }

            // 名前の違うソフトが今の許しを持つ名前空間は断る（ユーザ判断）。2つのソフトが同じ置き場に書けるようにはしない。
            // exe の場所が変わった同じ名前のソフト（Moved）と、前の持ち主と違うソフトが名乗った値の残る名前空間（Left）は、
            // 許しの窓で前の持ち主を見せて人が決める（ユーザ判断。窓に出す中身は列が窓を出す直前に作り直す）
            if (ns is not null && state.Clients.ClaimOf(ns, name, exePath, origin).Claim == NamespaceClaim.Held)
            {
                throw new QueryException(409, "namespaceTaken",
                    $"名前空間「{ns}」は、ほかのソフトが使っています。別の名前空間で求めるか、Chmonos の設定の「API」の「つないでいるソフト」で、前のソフトの許可を取り消してから求めてください。");
            }

            // 欄の宣言は、窓を出す前に今の宣言に当てる（PUT …/schema と同じ確かめ。型を変えた・消している途中の欄は 409 で、人に聞かない）。
            // 前の持ち主の値が残る名前空間なら、その宣言に当てる（残った値の型と食い違う欄を許させない）
            if (manifest?.Schema is { } schema && ns is not null
                && ExtensionSchemas.Replace(state.Store.Extensions.LoadSchema(ns), schema.Label, name, schema.Fields).Problem is { } problem)
            {
                throw new QueryException(problem.Status, problem.Code, problem.Message) { Part = PluginManifests.PartSchema };
            }

            // トークンの無い求めは、manifest が前に許した物と同じでもいつも窓を出す（黙って通すと、名前と exe を真似たソフトに窓なしでトークンが渡る）
            var requestId = requests.Submit(new ApiClientRequestInfo(
                    name, exePath, origin, orderedScopes, state.Clients.HasSame(name, exePath, origin), state.Clients.RefusalsLeft(name, exePath, origin), ns,
                    Manifest: manifest))
                ?? throw new QueryException(429, "tooManyRequests", "答えを待っている求めが多すぎます。先の求めに答えてから、もう一度求めてください。");

            Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{name}」が許しを求めた");
            NoStore(context);
            return Results.Json(new ClientRequestAccepted(requestId, ApiClientRequests.Pending), json.ClientRequestAccepted, statusCode: StatusCodes.Status202Accepted);
        })
            .Takes<ClientRequestBody>()
            .Produces<ClientRequestAccepted>(StatusCodes.Status202Accepted, "application/json")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .WithSummary("ソフトが許しを求める（トークンなし。Chmonos の画面に窓を出し、人が許すか拒否するかを選ぶ）");

        app.MapPost(ResultPath, async (ApiState state, ApiClientRequests requests, ApiWriter writer, ChangeFeed feed, HttpContext context) =>
        {
            var body = await ReadAsync(context.Request, json.ClientResultRequest);
            if (string.IsNullOrEmpty(body.RequestId))
            {
                throw QueryException.Invalid("invalidRequest", "requestId を書いてください。");
            }

            var wait = TimeSpan.FromSeconds(Math.Clamp(body.Wait ?? 0, 0, MaxWaitSeconds));
            var collected = await requests.CollectAsync(body.RequestId, wait, context.RequestAborted)
                ?? throw QueryException.NotFound("requestNotFound", "この requestId の求めはありません。時間が経ったか、後の許可・取り消しで無効になったか、Chmonos が起動し直しました。もう一度求めてください。");
            var answer = collected.Answer;
            if (collected.Manifest is { Schema: { } schema, Namespace: { } ns } manifest)
            {
                answer = await WriteSchemaAsync(state, writer, feed, answer, manifest.Name, ns, schema);
            }

            // トークンが入る答えは、間に入る物に残させない
            NoStore(context);
            return Results.Json(answer, json.ClientResultAnswer);
        })
            .Takes<ClientResultRequest>()
            .Produces<ClientResultAnswer>(StatusCodes.Status200OK, "application/json")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("許しの結果を取る（トークンなし。許されたら、そのソフトだけのトークンを1回だけ返す。wait 秒まで決まるのを待つ）");

        app.MapGet("/v1/clients/me", (ApiState state, HttpContext context) =>
        {
            var caller = ApiCallerInfo.Of(context);

            // 「AI に見せる」の許しは、索引ではなく控えのファイルの行から読む（索引は見張りが読み直すまで古い。
            // 設定で外した直後の呼び出しから、通訳が伏せる側に戻るように）。行が無ければ許していない
            var row = caller.Client is { } owner ? state.Clients.LoadRow(owner.Id) : null;
            var answer = caller.Client is { } client
                ? new ClientSelfAnswer("client", client.Id, client.Name, ["read", .. client.Scopes], client.Namespace,
                    row?.ShowHiddenToAi == true, row?.ShowAdultToAi == true)
                : new ClientSelfAnswer("legacy", null, null, state.AllowWrites ? ["read", .. ApiScopes.Writes] : ["read"]);
            return ApiHost.Json(answer, json.ClientSelfAnswer);
        })
            .Produces<ClientSelfAnswer>(StatusCodes.Status200OK, "application/json")
            .WithSummary("今のトークンが誰で、何を許されているか（legacy は api.json のトークン）");

        app.MapGet(ManifestPath, (ApiState state, ApiClientRequests requests, HttpContext context) =>
        {
            var client = RequireClient(context);
            var now = requests.ManifestStateOf(client.Id);
            NoStore(context);
            return Results.Json(ManifestAnswerOf(state, client.Id, now.State, now.SchemaCode), json.ClientManifestAnswer);
        })
            .Produces<ClientManifestAnswer>(StatusCodes.Status200OK, "application/json")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithSummary("送り直した manifest の状態と、今の許し（ソフトのトークンで）");

        app.MapPut(ManifestPath, async (ApiState state, ApiClientRequests requests, IConnectionOwners owners, HttpContext context) =>
        {
            var client = RequireClient(context);
            PluginManifest manifest;
            try
            {
                using var document = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);

                // 初回の口（request）と同じく { "manifest": … } で包む（配る前に決めた）。
                // ソフトは同じ manifest を初回と2回目で同じ形で送れ、取り違えない。包みの外は今は何も読まない（後から足す余地）
                if (document.RootElement is not { ValueKind: JsonValueKind.Object } root
                    || !root.TryGetProperty("manifest", out var element) || element.ValueKind != JsonValueKind.Object)
                {
                    throw QueryException.Invalid("invalidRequest", "manifest は { \"manifest\": { … } } の形で包んで送ってください（許可を求める時と同じ形）。");
                }

                manifest = PluginManifests.Check(element);
            }
            catch (JsonException)
            {
                throw QueryException.Invalid("invalidJson", "送られた JSON が読めません。");
            }

            // 送り直しの接続の exe（別のソフトの見分け・起動の比べ・指紋の控え直しに使う）。答えを返して接続が閉じると TCP の表から消えるので、ここで引く
            var exePath = owners.ExePathOf(context.Connection.LocalPort, context.Connection.RemotePort);

            // 行は求めた時に名前・exe・オリジンで分けたのに、送り直しはトークンだけで行を決める。同じ名前の別のソフトが同じ控えのファイルから
            // 相手のトークンを読んで送ると、相手の登録を書き換えてしまう（減る所は聞かずに）。行の exe と接続の exe が両方分かって違えば、何も書かずに断り、
            // 求め直させる（ソフトを更新して置き場所が変わった時も新しい行として窓で聞く：ユーザ判断 2026-12-15）。
            // 分からない（null）・ブラウザのページ（オリジンで見分ける）は今のまま。大小文字は求めた時の見分け（ApiClientRecord.IsSame）と同じく分けない
            if (client.Origin is null && client.ExePath is not null && exePath is not null
                && !string.Equals(client.ExePath, exePath, StringComparison.OrdinalIgnoreCase))
            {
                throw new QueryException(409, "otherProgram", "このトークンは別のソフトの物です。許可を求め直してください。");
            }

            // 名前の変更は 409 にせず、比べで「聞く変更」にして窓で「旧 → 新」を聞く（ユーザ判断。名前空間を持つソフトは
            // request で求め直すと別のソフトと見られ、人が設定で前の許可を取り消すまで名前を変えられなかった）。トークンで本人と分かるこの口だけで受け、
            // トークンの無い request の口は、名前が違えば別のソフトのまま（黙って通すと別の台本にトークンが渡る）

            // 欄の宣言は先に今の宣言に当てる（PUT …/schema と同じ。型を変えた・消している途中の欄は 409 で、全体を受けず、人に聞かない）
            if (manifest is { Schema: { } schema, Namespace: { } schemaNs } && state.Clients.SchemaProblem(schemaNs, client.Name, schema) is { } problem)
            {
                throw new QueryException(problem.Status, problem.Code, problem.Message) { Part = PluginManifests.PartSchema };
            }

            NoStore(context);

            // 起動を書いたが、この接続では起動できない（exe を引けない・UNC・ブラウザのページ）なら、全体は受けて答えに添える
            var launch = manifest.Launch is not null && !PluginLaunches.IsLaunchable(client.Origin, exePath) ? PluginLaunches.Unavailable : null;

            // 保存先を運んでいる間は断る。何も変わらない送り直しも、錠の中で今の行と比べるために書き込みの門を通るので待たされる
            if (StoreWriteGate.IsHeld)
            {
                throw ApiWriter.StoreBusy(context);
            }

            // 聞かずに書けるなら書く（何も変わらない・減るだけ・欄だけ）。錠の中で今の行と比べ直すので、錠の外で見た行が古くても許しを広げない
            var (write, code) = await requests.ApplyQuietlyAsync(client.Id, manifest, exePath);
            if (write == ManifestWrite.Gone)
            {
                throw new QueryException(401, "unauthorized", "トークンが違います。許可を求めて受け取ったトークンを Authorization: Bearer で送ってください。");
            }

            if (write != ManifestWrite.Stale)
            {
                if (write == ManifestWrite.Written)
                {
                    Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{client.Name}」が manifest を送り直した（聞かずに書いた）");
                }

                return Results.Json(ManifestAnswerOf(state, client.Id, ApiClientRequests.Approved, code, launch), json.ClientManifestAnswer);
            }

            // ここからは人に聞く。止めている・画面が無いは、許しを求めるのと同じ数え方・同じ文。
            // 名前を変えるなら、新しい名前で止めているソフトも止める（止めた名前へ、窓を通って化けさせない）
            var renamed = !string.Equals(manifest.Name, client.Name, StringComparison.Ordinal);
            if (state.Clients.IsBlocked(client.Name, client.ExePath, client.Origin)
                || (renamed && state.Clients.IsBlocked(manifest.Name, client.ExePath, client.Origin)))
            {
                throw new QueryException(403, "requestBlocked", "このソフトの求めは、拒否が続いたため止めています。Chmonos の設定の「API」で止めを外してから、もう一度求めてください。");
            }

            if (!requests.CanAsk)
            {
                throw new QueryException(503, "approvalUnavailable", "Chmonos の画面を開いてから、もう一度送ってください。");
            }

            // 名前空間を変えるなら、名前の違うソフト・同じ名前の別の行が持つ名前空間は断る（送り直しの口では、ほかの行を置き換えない）
            if (manifest.Namespace is { } ns && ApiClientRequests.CompareNow(client, manifest, exePath).NamespaceChanged
                && state.Clients.ClaimOf(ns, client.Name, client.ExePath, client.Origin).Claim is NamespaceClaim.Held or NamespaceClaim.Moved)
            {
                throw new QueryException(409, "namespaceTaken",
                    $"名前空間「{ns}」は、ほかのソフトが使っています。別の名前空間で送るか、Chmonos の設定の「API」の「つないでいるソフト」で、前のソフトの許可を取り消してから送ってください。")
                    { Part = PluginManifests.PartNamespace };
            }

            // 新しい名前が、同じ実行ファイル（オリジン）の別のソフトの名前と重なる：同じソフトの行が2つになるので断る（送り直しでは別の行を置き換えない。名前空間と同じ）
            if (renamed && state.Clients.NameTaken(client.Id, manifest.Name, client.ExePath, client.Origin))
            {
                throw new QueryException(409, "nameTaken",
                    $"名前「{manifest.Name}」は、同じ実行ファイルのほかのソフトが使っています。別の名前で送るか、Chmonos の設定の「API」の「つないでいるソフト」で、そのソフトの許可を取り消してから送ってください。")
                    { Part = PluginManifests.PartName };
            }

            if (!requests.SubmitManifest(client.Id, manifest, exePath))
            {
                throw new QueryException(429, "tooManyRequests", "答えを待っている求めが多すぎます。先の求めに答えてから、もう一度送ってください。");
            }

            Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{client.Name}」が manifest を送り直し、増えた所の許しを求めた");
            return Results.Json(ManifestAnswerOf(state, client.Id, ApiClientRequests.Pending, null, launch), json.ClientManifestAnswer, statusCode: StatusCodes.Status202Accepted);
        })
            .Accepts<JsonElement>("application/json")
            .Produces<ClientManifestAnswer>(StatusCodes.Status200OK, "application/json")
            .Produces<ClientManifestAnswer>(StatusCodes.Status202Accepted, "application/json")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .WithSummary("manifest を送り直す（ソフトのトークンで。本文は request と同じ { \"manifest\": … }。同じ・減るだけ・欄だけは聞かずに書く。名前・権限・メニュー・名前空間・起動が増えた・変わった時（起動は実行ファイルが変わった時も）だけ人に聞き、許すまでは前のまま。接続の実行ファイルがトークンの行と違えば何も書かずに 409 otherProgram）");
    }

    public const string ManifestPath = "/v1/clients/me/manifest";

    /// <summary>今の行の許し（読み取りは種類に足して返す。GET /v1/clients/me と同じ）と、送り直しの状態。</summary>
    private static ClientManifestAnswer ManifestAnswerOf(ApiState state, string clientId, string stateName, string? schemaCode, string? launch = null)
    {
        var row = state.Clients.ById(clientId);
        return new ClientManifestAnswer(
            stateName,
            ["read", .. row?.Scopes ?? []],
            row?.AskedScopes ?? [],
            row?.Namespace,
            state.Clients.MenuOf(clientId),
            schemaCode is null ? null : "failed",
            schemaCode,
            PluginLaunches.StateOf(row, launch == PluginLaunches.Unavailable));
    }

    /// <summary>ソフトごとのトークンの要求か。api.json のトークンはどのソフトか分からず、行が無いので断る。</summary>
    private static ApiClientRecord RequireClient(HttpContext context)
        => ApiCallerInfo.Of(context).Client
            ?? throw new QueryException(403, "clientTokenRequired",
                "manifest の送り直しは、ソフトごとのトークンで使います。/v1/clients/request で許可を求めて、受け取ったトークンを使ってください。");

    /// <summary>
    /// 求めの形（名前・書き込みの種類・名前空間）を確かめ、整えた物（前後の空白を除いた名前・決まった順の種類・小文字の名前空間）を返す。合わなければ 400。
    /// 状態の要らない確かめだけを持つ（止めている・画面が無い・名前空間の持ち主は、exe が要るので口に残す）。
    /// <c>request</c> の口と manifest（<see cref="PluginManifests"/>）の両方から呼ぶ：写して二重にすると、片方だけ直って誤りの名前がずれる
    /// </summary>
    internal static (string Name, IReadOnlyList<string> Scopes, string? Namespace) CheckRequest(string? rawName, IReadOnlyList<string?>? rawScopes, string? rawNamespace)
    {
        var name = (rawName ?? string.Empty).Trim();
        if (name.Length == 0 || name.Length > MaxNameLength || name.Any(char.IsControl))
        {
            throw QueryException.Invalid("invalidName", $"name に、ソフトの名前を{MaxNameLength}字までで書いてください（改行などの制御文字は使えません）。");
        }

        var scopes = new List<string>();
        foreach (var scope in rawScopes ?? [])
        {
            // 読むのはいつも許すので、read は書いてあっても無くてもよい
            if (scope == "read")
            {
                continue;
            }

            if (scope is null || !ApiScopes.IsKnown(scope))
            {
                throw QueryException.Invalid("unknownScope", $"scopes に知らない種類があります。使えるのは read と {string.Join("・", ApiScopes.All)} です。");
            }

            if (!scopes.Contains(scope))
            {
                scopes.Add(scope);
            }
        }

        // 名前空間（外のソフトの情報の置き場。docs/spec/local-api-extensions.md「名前空間の決まり」）
        string? ns = null;
        if (rawNamespace is not null)
        {
            ns = ExtensionNamespace.Normalize(rawNamespace)
                ?? throw QueryException.Invalid("invalidNamespace",
                    $"namespace は{ExtensionNamespace.MinLength}〜{ExtensionNamespace.MaxLength}字の英小文字・数字・ハイフンで、英小文字で始めてください（chmonos で始まる名前と、nul などの Windows の予約の名前は使えません）。");
        }

        return (name, ApiScopes.All.Where(scopes.Contains).ToList(), ns);
    }

    /// <summary>
    /// 許した manifest の欄の宣言を書く（行を書いた後。docs/spec/plugin-manifest.md「書く順」）。<c>PUT …/schema</c> と同じく、
    /// 錠の中で今の宣言に <see cref="ExtensionSchemas.Replace"/> を当てる。書けなければトークンは渡したまま、答えに schema: failed と code を添える
    /// （トークンを渡さないと、許した行だけが残ってソフトが使えない。ソフトは宣言を送り直せばよい）
    /// </summary>
    private static async Task<ClientResultAnswer> WriteSchemaAsync(
        ApiState state, ApiWriter writer, ChangeFeed feed, ClientResultAnswer answer, string software, string ns, PluginManifestSchema schema)
    {
        return await WriteManifestSchemaAsync(state, writer, feed, software, ns, schema) is { } code
            ? answer with { Schema = "failed", SchemaCode = code }
            : answer;
    }

    /// <summary>
    /// manifest の欄の宣言を書く（初回の口と送り直しの口で共用）。錠の中で今の宣言に <see cref="ExtensionSchemas.Replace"/> を当て、
    /// 今の宣言と同じなら書かず知らせない（送り直しは起動のたびに来るので、毎回 extensions の知らせを出すと、ほかのソフトが毎回読み直す）。
    /// 書けたか変わらなければ null、書けなければ誤りの code
    /// </summary>
    internal static async Task<string?> WriteManifestSchemaAsync(ApiState state, ApiWriter writer, ChangeFeed feed, string software, string ns, PluginManifestSchema schema)
    {
        ExtensionProblem? refused = null;
        var unchanged = false;
        try
        {
            var command = new UiCommand.ChangeExtensionSchema(ns, current =>
            {
                var (file, problem) = ExtensionSchemas.Replace(current, schema.Label, software, schema.Fields);
                refused = problem;
                unchanged = file is not null && current is not null
                    && JsonSerializer.Serialize(file, JsonStore.Options) == JsonSerializer.Serialize(current, JsonStore.Options);
                return unchanged ? null : file;
            });
            await writer.RunWithResultAsync(command, "extensions", _ => ([], []), CancellationToken.None);
        }
        catch (QueryException exception)
        {
            Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{software}」の欄の宣言を書けなかった（{exception.Code}）");
            return exception.Code;
        }

        if (refused is not null)
        {
            return refused.Code;
        }

        if (!unchanged)
        {
            // ほかのソフトが宣言を読み直せるように知らせる（PUT …/schema と同じ）
            feed.Publish("extensions", [ns, "schema"], [], null, state.Clock());
        }

        return null;
    }

    /// <summary>
    /// 送り直しで名前を変えた後、名前空間の宣言に書いたソフトの名前を合わせる（manifest に schema が無い・置き場を外した行でも：宣言は許しを取り消しても残り、
    /// 設定に名前で出すので、古い名前が残ると同じソフトが2つの名前で出る）。宣言の名前が前の名前の時だけ変える：
    /// 違う名前（引き継いだ前の持ち主が宣言したまま）は、このソフトが宣言した物ではないので触らない。欄は変えないので、値の読み手への知らせも出す（PUT …/schema と同じ）
    /// </summary>
    internal static async Task RenameSchemaSoftwareAsync(ApiState state, ApiWriter writer, ChangeFeed feed, string ns, string before, string after)
    {
        var changed = false;
        var command = new UiCommand.ChangeExtensionSchema(ns, current =>
        {
            changed = current is not null && string.Equals(current.Software, before, StringComparison.Ordinal);
            return changed ? current! with { Software = after } : null;
        });
        await writer.RunWithResultAsync(command, "extensions", _ => ([], []), CancellationToken.None);
        if (changed)
        {
            feed.Publish("extensions", [ns, "schema"], [], null, state.Clock());
        }
    }

    private static void NoStore(HttpContext context) => context.Response.Headers.CacheControl = "no-store";

    /// <summary>仕様書の印：要求の本文の型（省ける欄を必須にしないよう、ほかの道と同じく型を知らせる）。</summary>
    private static RouteHandlerBuilder Takes<T>(this RouteHandlerBuilder builder)
        where T : notnull
    {
        ApiOpenApi.NoteRequestType(typeof(T));
        return builder.Accepts<T>("application/json");
    }

    private static async Task<T> ReadAsync<T>(HttpRequest request, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
        where T : class
        => await JsonSerializer.DeserializeAsync(request.Body, type)
            ?? throw QueryException.Invalid("invalidJson", "送られた JSON が空です。");
}

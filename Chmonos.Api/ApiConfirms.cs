using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Chmonos.Query;

namespace Chmonos.Api;

/// <summary>確かめの窓に出す物（docs/spec/local-api-organize.md「確かめの窓」）。</summary>
/// <param name="Name">頼んだソフトの名前（許した時の物。api.json のトークンなら、そう言う名前）。</param>
/// <param name="ExePath">許した時の exe（引けなかった・api.json のトークンなら null）。</param>
/// <param name="Origin">ブラウザのページなら、許した時のオリジン。</param>
/// <param name="Heading">何をするか（例「次の 3 件の改変を削除します」）。API が保存先の今の記録から作る（ソフトが送った文は使わない）。</param>
/// <param name="Lines">対象1つずつの行（名前と、付いている商品の数など）。</param>
/// <param name="CanTrust">［信頼して実行］を出すか（許しの行の無い api.json のトークンは覚える場所が無いので出さない）。</param>
public sealed record ApiConfirmRequestInfo(string Name, string? ExePath, string? Origin, string Heading, IReadOnlyList<string> Lines, bool CanTrust);

/// <summary>確かめの窓の答え。<paramref name="Trust"/> は［信頼して実行］を押した（次からこのソフトには窓を出さない）。</summary>
public sealed record ApiConfirmDecision(bool Approved, bool Trust = false)
{
    /// <summary>答えなかった・やめた（どちらも行わない。許しの窓と違い、拒否の回数には数えない）。</summary>
    public static ApiConfirmDecision Dismissed { get; } = new(false);
}

/// <summary>
/// 対象が頼まれた時のままかの照らし直し（道ごとに作る。変わっていれば 409 <c>changedWhileConfirming</c> を投げる）。
/// 窓を出す直前と、人が答えた後の2回呼ぶ（列で待つ間に消えた物を並べた窓を出さない・窓の間に消えた物を行わない）。要求（HttpContext）を掴まない
/// </summary>
internal delegate Task ApiConfirmCheck();

/// <summary>
/// 元に戻せない書き込みを、確かめの窓の後に行う事（道ごとに作って <see cref="ApiClientRequests.RequestConfirm"/> に渡す）。
/// 照らし直し（<see cref="ApiConfirmCheck"/>）の後に呼ぶ。
/// 返すのは、まとめて書いている途中で写しをまだ差し替えていない時のその種類（<see cref="AcceptedAnswer.Busy"/> と同じ。無ければ null）。
/// 要求（HttpContext）を掴まない：202 で答えた後、要求はもう終わっている
/// </summary>
internal delegate Task<string?> ApiConfirmedWork();

/// <summary>
/// 元に戻せない書き込みの確かめ（ユーザ判断 2026-12-04「まとめて一回の窓だが、このソフトを信頼するのようなボタンで次からは聞かなくすることもできるようにしよう」）。
/// 窓は許しの窓と同じ1本の列で1つずつ出す（窓を重ねない）。要求は窓を待たせず 202 と確かめの ID で答え、ソフトは <c>GET /v1/confirms/{id}</c> で結果を問い合わせる
/// （ユーザ判断 2026-12-04「Bにしましょう」。人が答えるまで1本の要求を待たせると道具の時間切れに当たる。許しの求め・Unity へ送るのと揃える）。
/// 人が許した事は列の流れの中で1つずつ行う（窓の後の照らし直しと行う事の間に、次の確かめの実行が割り込まない）。
/// 信頼は許しの控えの行（<see cref="ApiClientRecord.Trusted"/>）に覚え、索引ではなく控えのファイルの行から読む（設定で外した直後も窓を出すように）
/// </summary>
internal sealed partial class ApiClientRequests
{
    /// <summary>api.json のトークンの持ち主の印（許しの行の ID は GUID で、空にならない）。</summary>
    private const string LegacyOwner = "";

    /// <summary>列に入っている・出している確かめの数（<see cref="MaxPending"/> に数える。許して行っている物・終わった物は数えない）。</summary>
    private int _confirms;

    /// <summary>
    /// 列に積んで、まだ流れが取り出していない札の数（取り消した物の札も数える）。取り消しは札を列から抜けないので、
    /// <see cref="_confirms"/> だけで断ると、先頭の窓を開いたまま送っては取り消す繰り返しで列が限りなく伸びる（Codex の点検 2026-12-06 の3件目）
    /// </summary>
    private int _confirmTickets;

    /// <summary>
    /// 列に積める確かめの札の上限（取り消した札を含む）。生きている物は <see cref="MaxPending"/>（8）までなので、その4倍の 32 にして、
    /// 窓を開いている間にソフトが数回取り消して送り直すくらいは断らない。札は ID だけで小さいが、数を区切らないと読み捨てる量が限り無くなる
    /// </summary>
    internal const int MaxQueuedConfirms = MaxPending * 4;

    /// <summary>
    /// 列に積む確かめの札。中身（行う事・照らし直し・窓の行）は控え（<see cref="_confirmsById"/>）にだけ持ち、取り出す時に引く。
    /// 取り消すと控えから外すので、列に残った札は重い中身を掴まない
    /// </summary>
    private sealed record ConfirmTicket(string Id);

    /// <summary>確かめの控え。終わった物は <see cref="KeepDecided"/> だけ残す（許しの結果と同じ長さ。ソフトが問い合わせ直す間隔は数秒〜数十秒の見込み）。</summary>
    private readonly Dictionary<string, ConfirmEntry> _confirmsById = new(StringComparer.Ordinal);

    private sealed class ConfirmEntry(
        string id, string owner, string scope, ApiConfirmRequestInfo info, string? clientId, ApiConfirmCheck check, ApiConfirmedWork work, DateTimeOffset createdAt)
    {
        public string Id { get; } = id;

        /// <summary>頼んだソフト（許しの行の ID。api.json のトークンなら <see cref="LegacyOwner"/>）。ほかのソフトには見せない。</summary>
        public string Owner { get; } = owner;

        /// <summary>この道の書き込みの種類（窓を出す番に、まだ許されているか見直す）。</summary>
        public string Scope { get; } = scope;

        public ApiConfirmRequestInfo Info { get; } = info;

        /// <summary>信頼を書く行（api.json のトークンなら null）。</summary>
        public string? ClientId { get; } = clientId;

        public ApiConfirmCheck Check { get; } = check;

        /// <summary>照らし直しの後に行う事（<see cref="Check"/> は含まない）。</summary>
        public ApiConfirmedWork Work { get; } = work;

        public DateTimeOffset CreatedAt { get; } = createdAt;

        // 以下は _lock の中で読み書きする
        public string State { get; set; } = ConfirmStates.Pending;

        public bool Counted { get; set; } = true;

        public string? Code { get; set; }

        public string? Detail { get; set; }

        public bool Trusted { get; set; }

        public string? Busy { get; set; }

        public DateTimeOffset? FinishedAt { get; set; }

        /// <summary>ソフトが取り消した（窓を出していれば閉じる）。</summary>
        public CancellationTokenSource Cancel { get; } = new();

        /// <summary>終わったら終わる（結果を待っている問い合わせを起こす）。</summary>
        public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ConfirmStatus Status() => new(Id, State, Info.Heading, Info.Lines.Count, CreatedAt, FinishedAt, Code, Detail, Trusted, Busy);
    }

    private const string UnavailableMessage = "元に戻せない変更は、Chmonos の画面で確かめてから行います。画面を開いてから、もう一度送ってください。";

    private static string OwnerOf(ApiCallerInfo caller) => caller.Client?.Id ?? LegacyOwner;

    /// <summary>
    /// 元に戻せない書き込みを頼む。信頼したソフトなら null を返す（呼んだ側がその場で照らし直して <paramref name="work"/> を行う）。
    /// ほかは列に入れて、確かめの控え（pending）を返す。窓を出せなければ 503 <c>approvalUnavailable</c>、列が溢れていれば 429
    /// </summary>
    public ConfirmStatus? RequestConfirm(
        ApiCallerInfo caller, string scope, string heading, IReadOnlyList<string> lines, ApiConfirmCheck check, ApiConfirmedWork work)
    {
        ApiClientRecord? row = null;
        if (caller.Client is { } client)
        {
            // 索引（caller.Client）は見張りが読み直すまで古い。設定で信頼を外した直後に窓を出さずに通さないよう、ファイルの行で見る
            row = _book.LoadRow(client.Id)
                ?? throw new QueryException(403, "scopeNotGranted", "このソフトの許しは取り消されています。");
            if (row.Trusted)
            {
                Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{row.Name}」を信頼しているので、確かめずに行う（{lines.Count} 件）");
                return null;
            }
        }

        if (!CanAsk)
        {
            throw new QueryException(503, "approvalUnavailable", UnavailableMessage);
        }

        var info = new ApiConfirmRequestInfo(row?.Name ?? caller.Label, row?.ExePath, row?.Origin, heading, lines, CanTrust: row is not null);
        lock (_lock)
        {
            ForgetConfirms();
            if (_byId.Values.Count(waiting => waiting.State == Pending) + _menus.Count + _manifests.Count + _confirms >= MaxPending)
            {
                throw new QueryException(429, "tooManyRequests", "確かめを待っている変更が多すぎます。前の確かめに答えてから、もう一度送ってください。");
            }

            // 取り消した札が列に溜まっている（先頭の窓に人が答えるまで流れが読まない）。窓を閉じれば読み捨てて空く
            if (_confirmTickets >= MaxQueuedConfirms)
            {
                throw new QueryException(429, "tooManyRequests", "確かめを待っている変更が多すぎます。前の確かめに答えてから、もう一度送ってください。");
            }

            // ID は URL に入れる（トークンを付けた問い合わせで、持ち主にしか見せないので、合言葉にしなくてよい）
            var entry = new ConfirmEntry(Guid.NewGuid().ToString("N"), OwnerOf(caller), scope, info, row?.Id, check, work, _clock());
            _confirms++;
            _confirmsById[entry.Id] = entry;
            if (_queue.Writer.TryWrite(new ConfirmTicket(entry.Id)))
            {
                _confirmTickets++;
            }
            return entry.Status();
        }
    }

    /// <summary>
    /// 確かめの今の状態。終わっていなければ <paramref name="wait"/> まで待つ。知らない ID・期限切れ・ほかのソフトの物は null（どれも同じ 404 にして、在るかを漏らさない）
    /// </summary>
    public async Task<ConfirmStatus?> FindConfirmAsync(string id, ApiCallerInfo caller, TimeSpan wait, CancellationToken cancellationToken)
    {
        ConfirmEntry? entry;
        lock (_lock)
        {
            ForgetConfirms();
            entry = _confirmsById.GetValueOrDefault(id);
            if (entry is null || entry.Owner != OwnerOf(caller))
            {
                return null;
            }
        }

        if (wait > TimeSpan.Zero && !entry.Finished.Task.IsCompleted)
        {
            // API が止まるときは待ちを解く（許しの結果の待ちと同じ）
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
            try
            {
                await entry.Finished.Task.WaitAsync(wait, linked.Token);
            }
            catch (TimeoutException)
            {
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
            }
        }

        lock (_lock)
        {
            return entry.Status();
        }
    }

    /// <summary>
    /// ソフトが取り消す（要らなくなった）。まだ人が答えていなければ列から外し（窓を出していれば閉じる）、控えもすぐ捨てる
    /// （残すと、送っては取り消す繰り返しで控えが増える）。人が許した後・終わった後は 409 <c>confirmEnded</c>（許した後は最後まで行う）。
    /// 知らない ID・ほかのソフトの物は null
    /// </summary>
    public ConfirmStatus? CancelConfirm(string id, ApiCallerInfo caller)
    {
        ConfirmEntry? entry;
        lock (_lock)
        {
            ForgetConfirms();
            entry = _confirmsById.GetValueOrDefault(id);
            if (entry is null || entry.Owner != OwnerOf(caller))
            {
                return null;
            }

            // 許すのと取り消すのは、どちらも錠の中で pending から動かすので、片方だけが起きる
            if (entry.State != ConfirmStates.Pending)
            {
                throw new QueryException(409, "confirmEnded", entry.State == ConfirmStates.Running
                    ? "人が許して行っているところなので、取り消せません。"
                    : "もう終わっています。GET /v1/confirms/{confirmId} で結果を見てください。");
            }

            Complete(entry, ConfirmStates.Cancelled, null, null);
            _confirmsById.Remove(entry.Id);
        }

        // 錠の外で：窓を閉じるのは画面のスレッドへ頼む事がある
        entry.Cancel.Cancel();
        entry.Finished.TrySetResult();
        Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{entry.Info.Name}」が元に戻せない変更（{entry.Info.Lines.Count} 件）の確かめを取り消した");
        return entry.Status();
    }

    /// <summary>終わった状態にする（錠の中で呼ぶ）。列の数からも外す。</summary>
    private void Complete(ConfirmEntry entry, string state, string? code, string? detail)
    {
        entry.State = state;
        entry.Code = code;
        entry.Detail = detail;
        entry.FinishedAt = _clock();
        Uncount(entry);
    }

    /// <summary>列の数から外す（錠の中で呼ぶ。1回だけ）。</summary>
    private void Uncount(ConfirmEntry entry)
    {
        if (entry.Counted)
        {
            entry.Counted = false;
            _confirms--;
        }
    }

    /// <summary>終わってから長く問い合わせの無い控えを捨てる（錠の中で呼ぶ）。</summary>
    private void ForgetConfirms()
    {
        var now = _clock();
        foreach (var id in _confirmsById.Values
                     .Where(entry => entry.FinishedAt is { } finished && ConfirmStates.IsFinal(entry.State) && now - finished > KeepDecided)
                     .Select(entry => entry.Id)
                     .ToList())
        {
            _confirmsById.Remove(id);
        }
    }

    /// <summary>終わった事を控えに書き、待っている問い合わせを起こす。</summary>
    private void Finish(ConfirmEntry entry, string state, string? code, string? detail)
    {
        lock (_lock)
        {
            Complete(entry, state, code, detail);
        }

        entry.Finished.TrySetResult();
    }

    /// <summary>列の番が来た確かめを窓で聞き、許されたら行う。API が止まるなら false（列を終える）。</summary>
    private async Task<bool> AskConfirmAsync(ConfirmEntry entry)
    {
        try
        {
            lock (_lock)
            {
                // 列で待つ間にソフトが取り消した：窓を出さない
                if (entry.State != ConfirmStates.Pending)
                {
                    return true;
                }
            }

            // 入口の守りの結果は、番が来る頃には古い（列で待つ間に、設定で種類を外した・取り消した・信頼した）。行をもう一度読む
            var trustedNow = false;
            if (entry.ClientId is { } owner)
            {
                ApiClientRecord? row;
                try
                {
                    row = _book.LoadRow(owner);
                }
                catch (Exception exception)
                {
                    // 許したソフトの記録（api-clients.json）を読めない（手で書き換えて壊した、など）。例外を抜けさせると、ただ1本の
                    // 列の流れ（AskLoopAsync）が終わり、後の確かめ・許しの求め・メニューが全部止まる（Codex の点検 2026-12-06 の5件目）。
                    // 許しを確かめられないので行わず、この確かめだけを終える
                    Core.Diagnostics.AppLog.Error("外から使う API の、確かめの前にソフトの許しを読み直す", exception);
                    Finish(entry, ConfirmStates.Failed, "commandFailed", "このソフトの許しを確かめられなかったので、何も変えていません。Chmonos のログを見てください。");
                    return true;
                }

                if (row is null || !row.Scopes.Contains(entry.Scope, StringComparer.Ordinal))
                {
                    Finish(entry, ConfirmStates.Failed, "scopeNotGranted", "確かめを待つ間に、このソフトの許しが取り消された・変わったので、何も変えていません。");
                    return true;
                }

                trustedNow = row.Trusted;
            }

            // 列で待つ間に対象が消えた・外れたら、窓を出さずに終える（人に、もう無い物を並べた窓を見せない）
            if (await CheckBeforeAskingAsync(entry) is false)
            {
                return true;
            }

            ApiConfirmDecision decision;
            if (trustedNow)
            {
                decision = new ApiConfirmDecision(true);
            }
            else
            {
                // 画面の有無は1回だけ読む（許しの窓と同じ。2回読むと「聞けなかった」と「断った」を取り違える）
                var approvals = _approvals is { CanAsk: true } open ? open : null;
                if (approvals is null)
                {
                    Finish(entry, ConfirmStates.Unavailable, "approvalUnavailable", UnavailableMessage);
                    return true;
                }

                using var linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, entry.Cancel.Token);
                try
                {
                    decision = await approvals.AskConfirmAsync(entry.Info, linked.Token);
                }
                catch (OperationCanceledException) when (_stop.IsCancellationRequested)
                {
                    Finish(entry, ConfirmStates.Unavailable, "approvalUnavailable", UnavailableMessage);
                    return false;
                }
                catch (OperationCanceledException)
                {
                    decision = ApiConfirmDecision.Dismissed;
                }
                catch (Exception exception)
                {
                    Core.Diagnostics.AppLog.Error("外から使う API の、元に戻せない変更を確かめる", exception);
                    decision = ApiConfirmDecision.Dismissed;
                }
            }

            lock (_lock)
            {
                // 窓の間にソフトが取り消した：人が押しても行わない（ソフトはもう要らないと言った）
                if (entry.State != ConfirmStates.Pending)
                {
                    return true;
                }

                if (decision.Approved)
                {
                    // ここから先は取り消しが効かない（人が許した後は最後まで行う。途中まで消して止めない）
                    entry.State = ConfirmStates.Running;
                    entry.Trusted = trustedNow || decision.Trust;
                    Uncount(entry);
                }
            }

            Core.Diagnostics.AppLog.Note(
                "外から使う API",
                $"ソフト「{entry.Info.Name}」の元に戻せない変更（{entry.Info.Lines.Count} 件）を"
                + (trustedNow ? "信頼しているので確かめずに行う" : decision.Approved ? decision.Trust ? "信頼して行う" : "行う" : "行わなかった"));
            if (!decision.Approved)
            {
                Finish(entry, ConfirmStates.Denied, "confirmationDenied", "Chmonos の確かめの窓で取り消されたので、何も変えていません。");
                return true;
            }

            if (decision.Trust && entry.ClientId is { } clientId)
            {
                try
                {
                    await _book.SetTrustedAsync(clientId);
                }
                catch (Exception exception)
                {
                    // 信頼を書けなくても、人が許した変更は行う（次にまた窓が出るだけ）。例外を抜けさせると列の流れが終わる
                    Core.Diagnostics.AppLog.Error("外から使う API の、ソフトの信頼を書く", exception);
                }
            }

            await RunConfirmedAsync(entry);
            return true;
        }
        finally
        {
            lock (_lock)
            {
                Uncount(entry);
            }
        }
    }

    /// <summary>人が許した事を行う。どの失敗も控えの code と文にする（例外を抜けさせると、後の窓が全部 pending のまま残る）。</summary>
    private async Task<bool> CheckBeforeAskingAsync(ConfirmEntry entry)
    {
        try
        {
            await entry.Check();
            return true;
        }
        catch (QueryException problem)
        {
            Finish(entry, problem.Code == ConfirmStates.Changed ? ConfirmStates.Changed : ConfirmStates.Failed, problem.Code, problem.Message);
        }
        catch (Exception exception)
        {
            // 例外を抜けさせると列の流れが終わる
            Core.Diagnostics.AppLog.Error("外から使う API の、確かめの前に対象を照らす", exception);
            Finish(entry, ConfirmStates.Failed, "commandFailed", "対象を確かめられませんでした。Chmonos のログを見てください。");
        }

        return false;
    }

    private async Task RunConfirmedAsync(ConfirmEntry entry)
    {
        string state = ConfirmStates.Done;
        string? code = null;
        string? detail = null;
        string? busy = null;
        try
        {
            // 窓の間に引越し・書き出し・戻すが始まった（入口の守りと同じ断り。行わない）
            if (StoreWriteGate.IsHeld)
            {
                throw new QueryException(503, "storeBusy", "保存先を運んでいる途中だったので、何も変えていません。終わってから、もう一度送ってください。");
            }

            // 窓の間に消えた・外れた物があれば、どれも行わない（人が見た物と違う物を変えない）
            await entry.Check();
            busy = await entry.Work();
        }
        catch (QueryException problem)
        {
            state = problem.Code == ConfirmStates.Changed ? ConfirmStates.Changed : ConfirmStates.Failed;
            code = problem.Code;
            detail = problem.Message;
        }
        catch (Exception exception)
        {
            Core.Diagnostics.AppLog.Error("外から使う API の、人が許した変更を行う", exception);
            state = ConfirmStates.Failed;
            code = "commandFailed";
            detail = "変更の途中で失敗しました。Chmonos のログを見てください。";
        }

        lock (_lock)
        {
            entry.Busy = busy;
        }

        Finish(entry, state, code, detail);
    }
}

/// <summary>確かめの問い合わせと取り消しの道、元に戻せない書き込みの道が使う共通の入口（docs/spec/local-api-organize.md「答えの形」）。</summary>
internal static partial class ApiEndpoints
{
    private static void MapConfirms(WebApplication app)
    {
        var json = QueryJson.Context;
        var states = string.Join("・", ConfirmStates.All);

        app.MapGet("/v1/confirms/{confirmId}", async (ApiClientRequests requests, HttpContext context, string confirmId, int? wait) =>
        {
            var seconds = Math.Clamp(wait ?? 0, 0, ApiClientEndpoints.MaxWaitSeconds);
            return await requests.FindConfirmAsync(confirmId, ApiCallerInfo.Of(context), TimeSpan.FromSeconds(seconds), context.RequestAborted) is { } found
                ? ApiHost.Json(found, json.ConfirmStatus)
                : throw ConfirmNotFound();
        })
            .Answers<ConfirmStatus>("確かめの窓を待つ書き込みの結果（自分が頼んだ物だけ。wait 秒〔30まで〕終わるのを待つ。終わってから10分覚えている）")
            .WithDescription($"state：{states}。誤りの code：confirmNotFound");

        app.MapPost("/v1/confirms/{confirmId}/cancel", (ApiClientRequests requests, HttpContext context, string confirmId) =>
            requests.CancelConfirm(confirmId, ApiCallerInfo.Of(context)) is { } cancelled
                ? ApiHost.Json(cancelled, json.ConfirmStatus)
                : throw ConfirmNotFound())
            .Answers<ConfirmStatus>("確かめの窓を待つ書き込みを取り消す（人が答える前だけ。窓を出していれば閉じる。控えはすぐ捨てる）")
            .WithDescription("誤りの code：confirmNotFound・confirmEnded（人が許した後・終わった後）");
    }

    private static QueryException ConfirmNotFound()
        => QueryException.NotFound("confirmNotFound", "この確かめは見つかりません（終わってから10分過ぎた・Chmonos を起動し直した・取り消した・ほかのソフトが頼んだ物）。");

    /// <summary>
    /// 元に戻せない書き込みを、確かめの窓を通して行う。信頼したソフトならその場で行い、<paramref name="answer"/> の答え（道ごとの 200・204）か、
    /// まとめて書いている途中なら 202 <c>{busy}</c>。ほかは 202 と確かめの控え（<c>confirmId</c>）と <c>Location</c>。
    /// 次の道（整理・保存した検索）も、見出しと行と「照らし直し」（<paramref name="check"/>。窓の前と後に呼ぶ）と「行う事」を渡すだけで使える
    /// </summary>
    private static async Task<IResult> ConfirmedAsync(
        ApiClientRequests requests, HttpContext context, string scope, string heading, IReadOnlyList<string> lines,
        ApiConfirmCheck check, ApiConfirmedWork work, Func<IResult> answer)
    {
        var json = QueryJson.Context;
        if (requests.RequestConfirm(ApiCallerInfo.Of(context), scope, heading, lines, check, work) is { } accepted)
        {
            context.Response.Headers.Location = $"/v1/confirms/{accepted.ConfirmId}";
            return Results.Json(accepted, json.ConfirmStatus, statusCode: StatusCodes.Status202Accepted);
        }

        // 信頼したソフト：道の確かめの後に、読み直した今の記録でもう一度照らしてから行う（窓の後と同じ順）
        await check();
        return await work() is { } busy
            ? Results.Json(new AcceptedAnswer(busy), json.AcceptedAnswer, statusCode: StatusCodes.Status202Accepted)
            : answer();
    }
}

using Chmonos.Core.Models;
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
/// 元に戻せない書き込みの確かめ（ユーザ判断 2026-12-04「まとめて一回の窓だが、このソフトを信頼するのようなボタンで次からは聞かなくすることもできるようにしよう」）。
/// 窓は許しの窓と同じ1本の列で1つずつ出す（窓を重ねない）。要求は窓の答えまで待つ（数分かかり得る。ソフトが切ったら窓を閉じ、何もしない）。
/// 信頼は許しの控えの行（<see cref="ApiClientRecord.Trusted"/>）に覚え、索引ではなく控えのファイルの行から読む（設定で外した直後も窓を出すように）
/// </summary>
internal sealed partial class ApiClientRequests
{
    /// <summary>列に入っている・出している確かめの数（<see cref="MaxPending"/> に数える）。</summary>
    private int _confirms;

    private sealed class ConfirmEntry(ApiConfirmRequestInfo info, string? clientId, CancellationToken aborted)
    {
        public ApiConfirmRequestInfo Info { get; } = info;

        /// <summary>信頼を書く行（api.json のトークンなら null）。</summary>
        public string? ClientId { get; } = clientId;

        /// <summary>頼んだ要求が切れた（ソフトが待つのをやめた）。窓を閉じ、行わない。</summary>
        public CancellationToken Aborted { get; } = aborted;

        public TaskCompletionSource<string> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>
    /// 人に確かめる。信頼したソフトなら聞かずに戻る。窓を出せなければ 503 <c>approvalUnavailable</c>、
    /// 人が［キャンセル］・閉じたら 403 <c>confirmationDenied</c>、列が溢れていれば 429。戻ったら行ってよい
    /// </summary>
    public async Task ConfirmAsync(ApiCallerInfo caller, string heading, IReadOnlyList<string> lines, CancellationToken aborted)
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
                return;
            }
        }

        if (!CanAsk)
        {
            throw new QueryException(503, "approvalUnavailable", "元に戻せない変更は、Chmonos の画面で確かめてから行います。画面を開いてから、もう一度送ってください。");
        }

        var info = new ApiConfirmRequestInfo(row?.Name ?? caller.Label, row?.ExePath, row?.Origin, heading, lines, CanTrust: row is not null);
        var entry = new ConfirmEntry(info, row?.Id, aborted);
        lock (_lock)
        {
            if (_byId.Values.Count(waiting => waiting.State == Pending) + _menus.Count + _manifests.Count + _confirms >= MaxPending)
            {
                throw new QueryException(429, "tooManyRequests", "確かめを待っている変更が多すぎます。前の確かめに答えてから、もう一度送ってください。");
            }

            _confirms++;
            _queue.Writer.TryWrite(entry);
        }

        var state = await entry.Done.Task.WaitAsync(aborted);
        switch (state)
        {
            case Approved:
                return;
            case Unavailable:
                throw new QueryException(503, "approvalUnavailable", "元に戻せない変更は、Chmonos の画面で確かめてから行います。画面を開いてから、もう一度送ってください。");
            default:
                throw new QueryException(403, "confirmationDenied", "Chmonos の確かめの窓で取り消されたので、何も変えていません。");
        }
    }

    /// <summary>列の番が来た確かめを窓で聞く。API が止まるなら false（列を終える）。</summary>
    private async Task<bool> AskConfirmAsync(ConfirmEntry entry)
    {
        try
        {
            // 列で待つ間にソフトが切った：窓を出さない
            if (entry.Aborted.IsCancellationRequested)
            {
                entry.Done.TrySetResult(Denied);
                return true;
            }

            // 画面の有無は1回だけ読む（許しの窓と同じ。2回読むと「聞けなかった」と「断った」を取り違える）
            var approvals = _approvals is { CanAsk: true } open ? open : null;
            if (approvals is null)
            {
                entry.Done.TrySetResult(Unavailable);
                return true;
            }

            ApiConfirmDecision decision;
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, entry.Aborted))
            {
                try
                {
                    decision = await approvals.AskConfirmAsync(entry.Info, linked.Token);
                }
                catch (OperationCanceledException) when (_stop.IsCancellationRequested)
                {
                    entry.Done.TrySetResult(Denied);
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

            // 窓の間にソフトが切ったら、人が押しても行わない（答えを受け取る相手がいない。行えば、ソフトの知らない変更になる）
            if (entry.Aborted.IsCancellationRequested)
            {
                decision = ApiConfirmDecision.Dismissed;
            }

            if (decision is { Approved: true, Trust: true } && entry.ClientId is { } clientId)
            {
                await _book.SetTrustedAsync(clientId);
            }

            Core.Diagnostics.AppLog.Note(
                "外から使う API",
                $"ソフト「{entry.Info.Name}」の元に戻せない変更（{entry.Info.Lines.Count} 件）を{(decision.Approved ? decision.Trust ? "信頼して行った" : "行った" : "行わなかった")}");
            entry.Done.TrySetResult(decision.Approved ? Approved : Denied);
            return true;
        }
        finally
        {
            lock (_lock)
            {
                _confirms--;
            }
        }
    }
}

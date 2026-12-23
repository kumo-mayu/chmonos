using Chmonos.Core.Commands;
using Chmonos.Core.Storage;
using Chmonos.Query;

namespace Chmonos.Api;

/// <summary>外から使う API が書いた物（画面へ知らせる。<paramref name="Kind"/> は items・notifications など、<paramref name="Ids"/> は書いた物の ID）。</summary>
/// <param name="AvatarMove">
/// 改変のアバターを変えた時だけ：どのアバターからどのアバターへ移したか。画面の今の検索の条件「改変」の札を、画面の「変更…」と同じく
/// 前のアバターの下から移すのに要る（移さないと、改変の一覧を読み直した時に札が黙って外れる。docs/history/modifications.md §11）
/// </param>
public sealed record ApiWrite(string Kind, IReadOnlyList<string> Ids, ApiModificationMove? AvatarMove = null);

/// <summary>改変 <paramref name="Id"/> のアバターを <paramref name="From"/> から <paramref name="To"/> へ変えた。<paramref name="SavedSearches"/> は書き換えた保存した検索の数。</summary>
public sealed record ApiModificationMove(string Id, string From, string To, int SavedSearches);

/// <summary>
/// 書き込みの API がアプリから受け取る物（docs/history/headless-core-2026-10-13.md 段3）。API のライブラリはアプリを参照しないので、口を渡してもらう。
/// </summary>
/// <param name="Execute">命令の口。書くのは必ずここから（書き込みは UiCommand を通す決まり）。アプリは起点を API にして呼ぶ（「人が押した」優先度を掛けない）。</param>
/// <param name="Written">書いたことをアプリ（画面）へ知らせる。画面が無ければ何もしない。</param>
/// <param name="ClaimItem">
/// 商品へ書く札を取る。編集画面で開いていれば null（外から書かない。人が後から保存すると API の分が消える。ユーザ判断）。
/// 書き終えるまで札を持つ（その間に編集画面を開いても、読むのは書いた後になる）
/// </param>
/// <param name="Unity">Unity へ送る口（アプリが持つ。Unity のエディタの窓を操作するのはアプリの部品）。無ければ送る URL は 503。</param>
/// <param name="ShowItem">窓を開いて商品のページを表示する（段4。画面無しなら窓を作る）。表示できなければ false。無ければ 503。</param>
/// <param name="Reveal">
/// 商品の場所をエクスプローラで開く（段4。場所の指定は省ける）。結果の種類（opened・noLocation・ambiguous・unknownPath・missing）を返す。無ければ 503
/// </param>
/// <param name="Approvals">ソフトの許しを人に聞く口（plan 31）。無ければ許しを求められても 503 で断る。</param>
public sealed record ApiWriteHooks(
    Func<UiCommand, CancellationToken, Task<CommandResult>> Execute,
    Action<ApiWrite>? Written = null,
    Func<string, IDisposable?>? ClaimItem = null,
    IApiUnity? Unity = null,
    Func<string, Task<bool>>? ShowItem = null,
    Func<Core.Models.ItemRecord, string?, Task<string>>? Reveal = null,
    IApiClientApprovals? Approvals = null);

/// <summary>
/// 書き込みの URL の共通の守りと、書いた後の始末。
/// 守り：書き込みを許していなければ 403・アプリから口を受け取っていなければ 503・保存先を運んでいる間（引越し・書き出し・戻す）は待たせずに 503。
/// 始末：書いたファイルを写しの読み直しに入れ、今すぐ読み直してから答える（直後の GET と同じ答えにする）。
/// まとめて書いている間（取り込み）は写しを差し替えないので、「受け付けた」と返し、終わったら変化の知らせ（SSE・changes）で伝える
/// </summary>
internal sealed class ApiWriter(ApiState state, StoreSync sync, ApiWriteHooks? hooks)
{
    /// <summary>Unity へ送る口（アプリが渡さなければ null）。</summary>
    public IApiUnity? Unity => hooks?.Unity;

    /// <summary>画面で開く口（アプリが渡さなければ null）。</summary>
    public Func<string, Task<bool>>? ShowItem => hooks?.ShowItem;

    /// <summary>エクスプローラで開く口（アプリが渡さなければ null）。</summary>
    public Func<Core.Models.ItemRecord, string?, Task<string>>? Reveal => hooks?.Reveal;

    /// <summary>
    /// 書いてよいかを確かめる。だめなら誤りの答えを投げる。
    /// api.json のトークン（古い1本）は「ほかのアプリからの変更を許す」（<c>allowWrites</c>）で決め、
    /// ソフトごとのトークンは、そのソフトに人が許した許可（<see cref="ApiWriteKind.Scope"/>）で決める（plan 31。allowWrites は見ない）
    /// </summary>
    /// <param name="kind">この道の書き込み（<see cref="ApiWriteKinds"/>）。省けない：入れ忘れた道が黙って通らないように。</param>
    public void Guard(HttpContext context, ApiWriteKind kind)
    {
        var caller = ApiCallerInfo.Of(context);

        // api.json のトークンには名前空間が無いので、外のソフトの情報は書かせない（読むのは許す。spec「付け先の変化・守り・ほかの口」）
        if (caller.Client is null && kind.Scope is null)
        {
            throw new QueryException(403, "scopeNotGranted", "ソフトの情報を書くには、ソフトごとの許しが要ります（POST /v1/clients/request で namespace を名乗って求めてください）。");
        }

        // 古い1本に渡さない道（v1.2.0 に無かった道）は、allowWrites でも書かせない。人が許しの窓で選んだソフトだけ
        // （allowWrites だけで通すと、版を上げただけで黙って広がる。許可を5つにまとめても、古い1本で書ける道は前と同じに保つ）
        if (caller.Client is null && !kind.Legacy)
        {
            throw new QueryException(403, "scopeNotGranted",
                $"この変更には、ソフトごとの許しが要ります（POST /v1/clients/request で {kind.Scope} を求めてください）。");
        }

        // 自分の置き場（Scope が null）は許可を問わない。承認したソフトなら書け、名乗った名前空間かは道の側で見る
        if (caller.Client is { } client)
        {
            if (kind.Scope is { } scope && !client.Scopes.Contains(scope, StringComparer.Ordinal))
            {
                throw new QueryException(403, "scopeNotGranted",
                    $"このソフトには「{Core.Models.ApiScopes.Label(scope)}」が許されていません（{scope}）。Chmonos の設定の「API」の「つないでいるソフト」で許してください。");
            }
        }
        else if (!state.AllowWrites)
        {
            throw new QueryException(403, "writesDisabled", "書き込みが許されていません。Chmonos の設定の「API」で書き込みを許してください。");
        }

        if (hooks is null)
        {
            throw new QueryException(503, "writesUnavailable", "この API は書き込みを受け付けていません。");
        }

        if (StoreWriteGate.IsHeld)
        {
            throw StoreBusy(context);
        }
    }

    /// <summary>保存先を運んでいる間（引越し・書き出し・戻す）の断り。門の前で待たせない。</summary>
    internal static QueryException StoreBusy(HttpContext context)
    {
        context.Response.Headers.RetryAfter = "5";
        return new QueryException(503, "storeBusy", "保存先を運んでいる途中です。少し待ってから、もう一度送ってください。");
    }

    /// <summary>
    /// 商品に書いてよいかを確かめ（在るか・編集画面で開いていないか）、書く札を返す。**書き終えるまで手放さない**（using で持つ）。
    /// 入口で1回見るだけだと、見た後に開いた編集画面が古い値を読み、後の保存で API の分を消す
    /// </summary>
    /// <param name="checkEditing">編集画面で開いているかも見るか（商品の記録を書くとき。足跡のように商品の記録の外へ書くときは見ない）。</param>
    public IDisposable GuardItem(HttpContext context, string itemId, ApiWriteKind kind, bool checkEditing = true)
    {
        Guard(context, kind);
        if (!state.Snapshot.ItemsById.ContainsKey(itemId))
        {
            throw QueryException.NotFound("itemNotFound", $"商品 {itemId} は見つかりません。");
        }

        if (!checkEditing || hooks!.ClaimItem is not { } claim)
        {
            return NoClaim.Instance;
        }

        return claim(itemId)
            ?? throw new QueryException(409, "itemBeingEdited", "この商品は Chmonos の編集画面で開いています。編集を終えてから、もう一度送ってください。");
    }

    /// <summary>
    /// 何件もの商品へ書く札をまとめて取る（タグと属性の整理は、その名前を付けた商品を全部書き換える）。
    /// どれかが編集画面で開いていれば、取った札を返して 409（開いている画面が後で保存すると、古い名前が戻る。<see cref="GuardItem"/> と同じ理由）
    /// </summary>
    public IDisposable ClaimItems(IEnumerable<string> itemIds)
    {
        if (hooks?.ClaimItem is not { } claim)
        {
            return NoClaim.Instance;
        }

        var claims = new List<IDisposable>();
        foreach (var itemId in itemIds)
        {
            if (claim(itemId) is not { } held)
            {
                claims.ForEach(taken => taken.Dispose());
                throw new QueryException(409, "itemBeingEdited",
                    $"書き換える商品 {itemId} を Chmonos の編集画面で開いています。編集を終えてから、もう一度送ってください。");
            }

            claims.Add(held);
        }

        return new Claims(claims);
    }

    private sealed class Claims(List<IDisposable> claims) : IDisposable
    {
        public void Dispose() => claims.ForEach(claim => claim.Dispose());
    }

    private sealed class NoClaim : IDisposable
    {
        public static readonly NoClaim Instance = new();

        public void Dispose()
        {
        }
    }

    /// <summary>命令を流すだけ（続けて別の命令を流す前段。一覧に足してから商品に付ける、など）。失敗したら 500。</summary>
    /// <param name="writtenKind">書いた物の種類（画面へ知らせる。一覧に足したら候補を作り直させる）。</param>
    public async Task ExecuteAsync(UiCommand command, CancellationToken cancellationToken, string? writtenKind = null)
    {
        if (await hooks!.Execute(command, cancellationToken) is CommandResult.Failed failed)
        {
            throw new QueryException(500, "commandFailed", failed.Message);
        }

        if (writtenKind is not null)
        {
            hooks.Written?.Invoke(new ApiWrite(writtenKind, []));
        }
    }

    /// <summary>
    /// 書いた事を画面へ1回だけ知らせる（<see cref="ExecuteAsync"/> で何件も流した後。1件ごとに知らせると、まとめて書く200件で画面が200回数え直す）
    /// </summary>
    public void NoteWritten(string kind, IReadOnlyList<string> ids) => hooks!.Written?.Invoke(new ApiWrite(kind, ids));

    /// <summary>
    /// 命令をいくつか順に流し（確かめの窓で人が許した、まとめての削除など）、書いたファイルを読み直してから返す。答えは <see cref="RunAsync"/> と同じ。
    /// 要求の取り消しは渡さない：人が許した後にソフトが切っても、途中まで消して止めない（半端に残すと、どれが消えたか分からない）。
    /// 途中で失敗したら、そこまでに書いた分は読み直しに入れてから 500 で何件目かを言う
    /// </summary>
    public async Task<string?> RunManyAsync(IReadOnlyList<UiCommand> commands, string kind, IReadOnlyList<string> ids, IEnumerable<string> writtenFiles)
    {
        var files = writtenFiles.ToList();
        string? failure = null;
        var done = 0;
        foreach (var command in commands)
        {
            if (await hooks!.Execute(command, CancellationToken.None) is CommandResult.Failed failed)
            {
                failure = failed.Message;
                break;
            }

            done++;
        }

        foreach (var file in files)
        {
            sync.Note(file);
        }

        hooks!.Written?.Invoke(new ApiWrite(kind, ids));
        if (failure is not null)
        {
            await sync.ApplyPendingAsync(CancellationToken.None);
            throw new QueryException(500, "commandFailed", $"{commands.Count} 件のうち {done + 1} 件目で止まりました（{done} 件は済んでいます）。{failure}");
        }

        if (sync.Busy is { } busy)
        {
            return busy;
        }

        return await sync.ApplyPendingAsync(CancellationToken.None) ? null : sync.Busy ?? "write";
    }

    /// <summary>
    /// 命令を流し、書いたファイルを読み直してから返す。写しを差し替えたら null、まとめて書いている途中で差し替えなかったら、その途中の種類（202 で答える）。
    /// 命令が失敗したら 500（commandFailed。詳しくは命令の文）
    /// </summary>
    public async Task<string?> RunAsync(UiCommand command, string kind, IReadOnlyList<string> ids, IEnumerable<string> writtenFiles, CancellationToken cancellationToken)
        => (await RunWithResultAsync(command, kind, _ => (ids, writtenFiles), cancellationToken)).Busy;

    /// <summary>
    /// <see cref="RunAsync"/> と同じ。書いた物が命令の結果で決まるとき（改変を作ると ID が決まる）に、結果から ID と書いたファイルを決める
    /// </summary>
    /// <param name="avatarMove">画面へ知らせる改変のアバターの移し（<see cref="ApiWrite.AvatarMove"/>。改変のアバターを変える道だけ）。</param>
    public async Task<(string? Busy, CommandResult Result)> RunWithResultAsync(
        UiCommand command, string kind, Func<CommandResult, (IReadOnlyList<string> Ids, IEnumerable<string> Files)> written, CancellationToken cancellationToken,
        Func<CommandResult, ApiModificationMove?>? avatarMove = null,
        Func<CommandResult.Failed, QueryException?>? failure = null)
    {
        var result = await hooks!.Execute(command, cancellationToken);
        if (result is CommandResult.Failed failed)
        {
            // 命令の失敗が送り手の誤り（画像として読めない など）なら、道が 4xx の答えに読み替える。読み替えなければ 500
            throw failure?.Invoke(failed) ?? new QueryException(500, "commandFailed", failed.Message);
        }

        var (ids, writtenFiles) = written(result);
        foreach (var file in writtenFiles)
        {
            sync.Note(file);
        }

        hooks.Written?.Invoke(new ApiWrite(kind, ids, avatarMove?.Invoke(result)));
        if (sync.Busy is { } busy)
        {
            return (busy, result);
        }

        // 錠を待つ間に取り込みが始まったら、差し替えずに戻る。そのときは「受け付けた」で答える
        return (await sync.ApplyPendingAsync(cancellationToken) ? null : sync.Busy ?? "write", result);
    }
}

/// <summary>
/// 書き込みの道の種類。人が許す許可（<paramref name="Scope"/>。5つにまとめた <see cref="Core.Models.ApiScopes"/>）と、
/// api.json のトークン（古い1本）にも許す道か（<paramref name="Legacy"/>）を組にする。
/// 許可をまとめても古い1本で書ける道を広げないため、道ごとの印を許可と別に持つ
/// </summary>
/// <param name="Scope">要る許可。null は自分の置き場（許可を問わず、承認したソフトの名前空間だけ）。</param>
/// <param name="Legacy">v1.2.0 の api.json のトークンで書けた道か。</param>
internal sealed record ApiWriteKind(string? Scope, bool Legacy);

/// <summary>書き込みの道の一覧（名前はまとめる前の種類。どの許可に入るかと、古い1本に許すかをここで決める）。</summary>
internal static class ApiWriteKinds
{
    public static ApiWriteKind Marks { get; } = new(Core.Models.ApiScopes.Edit, Legacy: true);
    public static ApiWriteKind Recent { get; } = new(Core.Models.ApiScopes.Edit, Legacy: true);
    public static ApiWriteKind Notifications { get; } = new(Core.Models.ApiScopes.Edit, Legacy: true);
    public static ApiWriteKind Tags { get; } = new(Core.Models.ApiScopes.Edit, Legacy: true);
    public static ApiWriteKind Avatars { get; } = new(Core.Models.ApiScopes.Edit, Legacy: true);
    public static ApiWriteKind Modifications { get; } = new(Core.Models.ApiScopes.Organize, Legacy: true);
    public static ApiWriteKind Unity { get; } = new(Core.Models.ApiScopes.Unity, Legacy: true);
    public static ApiWriteKind Open { get; } = new(Core.Models.ApiScopes.Open, Legacy: true);

    // 古い1本には許さない（許しの窓で人が選んだソフトだけ）
    public static ApiWriteKind Variations { get; } = new(Core.Models.ApiScopes.Edit, Legacy: false);
    public static ApiWriteKind SavedSearches { get; } = new(Core.Models.ApiScopes.Edit, Legacy: false);
    public static ApiWriteKind Organize { get; } = new(Core.Models.ApiScopes.Organize, Legacy: false);

    /// <summary>自分の置き場（外のソフトの情報）。許可のチェックは無いが、名前空間の無い api.json のトークンには許さない。</summary>
    public static ApiWriteKind Extensions { get; } = new(null, Legacy: false);
}

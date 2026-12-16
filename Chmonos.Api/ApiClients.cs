using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Chmonos.Query;

namespace Chmonos.Api;

/// <summary>ソフトが名前空間を名乗れるか（<see cref="ApiClientBook.ClaimOf"/>）。</summary>
public enum NamespaceClaim
{
    /// <summary>名乗れる（誰も使っていない・同じソフト・前の持ち主と同じソフト）。</summary>
    Free,

    /// <summary>名前の違う別のソフトの今の許しがある（断る。ユーザ判断）。</summary>
    Held,

    /// <summary>今の許しは無いが、前の持ち主と違うソフト（持ち主が分からないのも）の値が残っている（窓で知らせ、許せば引き継ぐ）。</summary>
    Left,

    /// <summary>同じ名前のソフトの今の許しがあるが、exe かオリジンが違う・引けない（入れ直した見込み。窓で知らせ、許せば前の行と置き換える）。</summary>
    Moved,
}

/// <summary>
/// 名前空間の持ち主の状態（窓を出す直前に控え、受け取る時に保存の錠の中で照らし直す。違えば許しを渡さない）。
/// </summary>
/// <param name="Claim">名乗れるか。</param>
/// <param name="Holder">場所の変わった同じソフトの今の行（<see cref="NamespaceClaim.Moved"/> の時だけ。許すとこの行を置き換える）。</param>
/// <param name="Owner">前の持ち主の記録（<see cref="NamespaceClaim.Moved"/> は今の行の持ち主、<see cref="NamespaceClaim.Left"/> は取り消した持ち主。記録が無ければ null）。</param>
public sealed record NamespaceClaimState(NamespaceClaim Claim, ApiClientRowStamp? Holder = null, ApiNamespaceOwner? Owner = null)
{
    public static NamespaceClaimState Free { get; } = new(NamespaceClaim.Free);
}

/// <summary>許しを求めてきたソフト（窓に出す物）。</summary>
/// <param name="Name">ソフトが名乗った名前（本人の確かめではない）。</param>
/// <param name="ExePath">接続を開いた exe（TCP の表から引いた物。引けなければ null）。</param>
/// <param name="Origin">ブラウザのページから求めたときのオリジン（許可したオリジンの決まりを通った物だけ）。</param>
/// <param name="Scopes">欲しい書き込みの種類（<see cref="ApiScopes"/>。知っている物だけ）。</param>
/// <param name="Replaces">前に許した同じソフト（名前・exe・オリジンが同じ）がある。許すと前のトークンは使えなくなる。</param>
/// <param name="RefusalsLeft">あと何回拒否したら止めるか（上限が0で数えないときは null）。窓が「あと1回」を言うため。</param>
/// <param name="Namespace">ソフトが名乗った名前空間（外のソフトの情報の置き場。名乗らなければ null）。</param>
/// <param name="Claim">名乗った名前空間の持ち主の状態（窓に知らせを出すため。名乗らなければ null）。</param>
/// <param name="NamespaceEntries">残っている情報の件数（<see cref="NamespaceClaim.Left"/> の時に窓に出す。ファイルを数えるだけで中身は読まない）。</param>
/// <param name="Manifest">
/// manifest で求めた時の中身（docs/spec/plugin-manifest.md。欄の宣言・メニュー・起動を窓に出し、許したら行と宣言を書く）。今の形で求めたら null。
/// 名前・種類・名前空間は上の欄と同じ物（確かめて整えた後）
/// </param>
/// <param name="Change">
/// 許したソフトが送り直した manifest の、前の許しとの違い（<c>PUT /v1/clients/me/manifest</c>。窓は変わった所だけを出す）。初回の求めは null。
/// この時の <see cref="Scopes"/> は増えた種類だけ、<see cref="Namespace"/> は変えた時だけ。<see cref="Name"/> は許した時の名前のまま
/// （窓の見出しと拒否の数え方。名前を変えた時の新しい名前は <see cref="PluginManifestChange.NameAfter"/>）
/// </param>
/// <param name="SameName">
/// 前に許した、名前が同じで exe が違うソフトの行（ブラウザのページは除く。窓で「置き換えて許す」「別のソフトとして許す」を人に選ばせる。
/// 名前空間の置き換え（<see cref="NamespaceClaim.Moved"/>）の時と送り直しの時は空）。列が窓を出す直前に作る
/// </param>
/// <param name="ShownName">送り直しの窓の見出しに出す名前（行の番号付き。初回の求めは null で、<see cref="Name"/> を出す）。</param>
public sealed record ApiClientRequestInfo(
    string Name, string? ExePath, string? Origin, IReadOnlyList<string> Scopes, bool Replaces, int? RefusalsLeft = null, string? Namespace = null,
    NamespaceClaimState? Claim = null, int NamespaceEntries = 0, PluginManifest? Manifest = null, PluginManifestChange? Change = null,
    IReadOnlyList<ApiClientSameName>? SameName = null, string? ShownName = null);

/// <summary>名前が同じで exe が違う、前に許した行1つ（窓に出す物）。</summary>
/// <param name="Id">行の ID（「置き換えて許す」で消す行を指す）。</param>
/// <param name="ShownName">人に見せる名前（番号付き）。</param>
/// <param name="ExePath">行の exe（引けなかったら null）。</param>
public sealed record ApiClientSameName(string Id, string ShownName, string? ExePath);

/// <summary>送り直しの manifest を行に書いた結果（<see cref="ApiClientBook.WriteManifestAsync"/>）。</summary>
internal enum ManifestWrite
{
    /// <summary>書いた。</summary>
    Written,

    /// <summary>今の行と同じなので書かなかった。</summary>
    Unchanged,

    /// <summary>
    /// 今の控えでは比べが合わない（窓の間に行が変わった・錠の外で見たより増えていた・変えた先の名前がほかの行と重なった）ので書かなかった。
    /// </summary>
    Stale,

    /// <summary>行が無い（取り消された）。</summary>
    Gone,
}

/// <summary>同じソフトの行の ID と、その時の権限（<see cref="ApiScopes.All"/> の順に「,」でつないだ物）。古い許しを見分けるために照らす。</summary>
public sealed record ApiClientRowStamp(string Id, string Scopes);

/// <summary>結果を取った答えと、トークンを渡した時だけ、続けて書く manifest（欄の宣言は行の後に書く）。</summary>
internal sealed record ClientCollected(ClientResultAnswer Answer, PluginManifest? Manifest);

/// <summary>
/// 人の答え。許したときの <see cref="Scopes"/> は、人が選んだ書き込みの種類（求められた物のうち、窓で外さなかった物）。
/// 許さなかった答えは2つに分ける：人が［拒否］をマウスでクリックした（<see cref="Refused"/>。止めるまでの回数に数える）と、
/// 答えずに閉じた・API が止まって閉じた・聞けなかった（<see cref="Dismissed"/>。人が決めていないので数えない）。ソフトへの答えはどちらも denied
/// </summary>
/// <param name="ReplaceId">
/// 「置き換えて許す」で消す前の行の ID（<see cref="ApiClientRequestInfo.SameName"/> の中の物）。null は「別のソフトとして許す」（行を分けて番号を振る）か、同じ名前の行が無い普段の許し
/// </param>
public sealed record ApiClientDecision(bool Approved, IReadOnlyList<string> Scopes, bool Refused = false, string? ReplaceId = null)
{
    /// <summary>答えなかった（窓を閉じた・API が止まった・聞けなかった）。拒否に数えない。</summary>
    public static ApiClientDecision Dismissed { get; } = new(false, []);

    /// <summary>人が［拒否］をマウスでクリックした。拒否に数える（キーで押したときは数えない。窓の側が見分ける）。</summary>
    public static ApiClientDecision Refusal { get; } = new(false, [], Refused: true);
}

/// <summary>
/// 許しを人に聞く口（アプリが渡す。API のライブラリはアプリを参照しない）。
/// </summary>
public interface IApiClientApprovals
{
    /// <summary>
    /// 今、窓を出して聞けるか。画面を出さない起動で窓が無いときは false（すぐ断る。待たせない。まとめ役の判断）。
    /// 起動の引数ではなく今の窓の有無で答えるので、通知領域から窓を開いた後は聞ける
    /// </summary>
    bool CanAsk { get; }

    /// <summary>窓を出して聞く。取り消されたら（API が止まる）窓を閉じて拒否で返す。</summary>
    Task<ApiClientDecision> AskAsync(ApiClientRequestInfo request, CancellationToken cancellationToken);

    /// <summary>
    /// 許したソフトが項目の宣言を変えた：足す・変わる・消える項目を並べて聞く（plan 44 の②）。答えの分け方は <see cref="AskAsync"/> と同じ。
    /// 既定は聞かずに「答えなかった」（窓を持たない口は、宣言を変えさせない）
    /// </summary>
    Task<ApiClientDecision> AskMenuAsync(PluginMenuRequestInfo request, CancellationToken cancellationToken)
        => Task.FromResult(ApiClientDecision.Dismissed);

    /// <summary>
    /// 元に戻せない書き込み（消す・まとめるなど）を、行う前に人に確かめる（ユーザ判断・docs/spec/local-api-organize.md）。
    /// 既定は聞かずに「答えなかった」（窓を持たない口は、元に戻せない書き込みを通さない）
    /// </summary>
    Task<ApiConfirmDecision> AskConfirmAsync(ApiConfirmRequestInfo request, CancellationToken cancellationToken)
        => Task.FromResult(ApiConfirmDecision.Dismissed);
}

/// <summary>項目の宣言を変えたいソフト（窓に出す物）。</summary>
/// <param name="Name">ソフトの人に見せる名前（行の番号付き。<see cref="ApiClientRecord.ShownName"/>）。</param>
/// <param name="ExePath">許した時の exe（引けなかったら null）。</param>
/// <param name="Origin">ブラウザのページなら、許した時のオリジン。</param>
/// <param name="Change">前の宣言から変わった所。</param>
/// <param name="IsFirst">前に許した宣言が無い（窓の見出しを「足そうとしています」にする）。</param>
/// <param name="RefusalsLeft">あと何回拒否したら止めるか（許しの窓と同じ）。</param>
public sealed record PluginMenuRequestInfo(string Name, string? ExePath, string? Origin, PluginMenuChange Change, bool IsFirst, int? RefusalsLeft = null);

/// <summary>今の要求が誰か（<see cref="ApiHost"/> の守りが決めて、要求に添える）。</summary>
/// <param name="Client">ソフトごとのトークンなら、そのソフト。api.json のトークン（古い1本）なら null。</param>
internal sealed record ApiCallerInfo(ApiClientRecord? Client)
{
    public const string ItemKey = "chmonos.caller";

    public static ApiCallerInfo Legacy { get; } = new((ApiClientRecord?)null);

    public bool IsLegacy => Client is null;

    /// <summary>ログに添える名前。</summary>
    public string Label => Client is { } client ? $"ソフト「{client.ShownName}」" : "api.json のトークン";

    public static ApiCallerInfo Of(HttpContext context)
        => context.Items.TryGetValue(ItemKey, out var value) && value is ApiCallerInfo caller ? caller : Legacy;
}

/// <summary>
/// 許したソフトの控え（<c>api-clients.json</c>）の写しと、トークンから引く索引。
/// 写しは入れ物ごと差し替えるので、照らす途中で揺れない。ファイルの変化（見張り）・自分の書き込み・設定画面の変更で読み直す
/// </summary>
internal sealed class ApiClientBook(Func<DataStore> store, Func<DateTimeOffset> clock)
{
    /// <summary>
    /// 最後に使った日時を書く間隔。要求ごとに書くと、そのたびに保存先へ書き、見張りが拾って読み直す（SSE をつないだ道具は数秒ごとに問い合わせる）。
    /// 設定の一覧で「いつ使ったか」を見る目安には10分の粗さで足りる
    /// </summary>
    internal static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(10);

    private sealed record Index(
        IReadOnlyDictionary<string, ApiClientRecord> ByHash,
        IReadOnlyList<ApiClientRecord> All,
        IReadOnlyList<ApiClientRefusal> Refusals,
        int RefusalLimit,
        IReadOnlyDictionary<string, IReadOnlyList<PluginMenuItemRef>> Menus,
        IReadOnlyList<ApiNamespaceOwner> Owners);

    private volatile Index _index = new(
        new Dictionary<string, ApiClientRecord>(StringComparer.Ordinal), [], [], ApiClientList.DefaultRefusalLimit,
        new Dictionary<string, IReadOnlyList<PluginMenuItemRef>>(StringComparer.Ordinal), []);

    /// <summary>
    /// 人が許した項目の宣言（plan 44 の②。無ければ空）。読み直すときに入口と同じ検証を通して作っておく
    /// （右クリックのたびに検証し直さない。手で書いた控えの合わない宣言は出さない）
    /// </summary>
    public IReadOnlyList<PluginMenuItemRef> MenuOf(string clientId) => _index.Menus.GetValueOrDefault(clientId) ?? [];

    /// <summary>許した項目の宣言を控えに書く（人が許した・消えるだけの変更）。同じ錠の中で今の行に当て、行が取り消されていれば書かない。</summary>
    public async Task SetMenuAsync(string clientId, IReadOnlyList<PluginMenuItemRef> items)
    {
        await store().ApiClients.UpdateAsync(list => list with
        {
            Clients = (list.Clients ?? [])
                .Select(client => client?.Id != clientId ? client! : client with { Menu = items.Count == 0 ? null : PluginMenus.ToRecords(items) })
                .ToList(),
        });
        Reload();
    }

    /// <summary>
    /// 確かめの窓の［信頼して実行］を控えに書く（<see cref="ApiClientRecord.Trusted"/>）。同じ錠の中で今の行に当て、行が取り消されていれば書かない
    /// （窓を出している間に取り消された・求め直して行が置き換わったソフトには付けない）
    /// </summary>
    public async Task SetTrustedAsync(string clientId)
    {
        await store().ApiClients.UpdateAsync(list => list with
        {
            Clients = (list.Clients ?? []).Select(client => client?.Id != clientId ? client! : client with { Trusted = true }).ToList(),
        });
        Reload();
    }

    /// <summary>
    /// 消えるだけの宣言を、錠の中で今のメニューに対して確かめ直してから書く。書いたら true。
    /// 錠の外の控え（<see cref="MenuOf"/>）で「消えるだけ」と見ても、その間に人が設定で項目を外していれば、
    /// 宣言で置き換えると外した項目が許し直し無しに戻る（ユーザ判断）。
    /// 今のメニューに対しても消えるだけでなければ書かずに false を返し、呼び手は人に聞く道へ進む
    /// </summary>
    public async Task<bool> SetMenuIfOnlyRemovesAsync(string clientId, IReadOnlyList<PluginMenuItemRef> items)
    {
        var written = false;
        await store().ApiClients.UpdateAsync(list =>
        {
            written = false;
            var clients = list.Clients ?? [];
            if (clients.FirstOrDefault(client => client?.Id == clientId) is not { } row
                || !PluginMenus.Diff(PluginMenus.FromRecords(row.Menu), items).OnlyRemoves)
            {
                return list;
            }

            written = true;
            return list with
            {
                Clients = clients
                    .Select(client => client?.Id != clientId ? client! : client with { Menu = items.Count == 0 ? null : PluginMenus.ToRecords(items) })
                    .ToList(),
            };
        });
        Reload();
        return written;
    }

    /// <summary>ソフトごとに、最後に使った日時を最後に書いた時刻（書く間隔を空けるため）。</summary>
    private readonly ConcurrentDictionary<string, DateTimeOffset> _touched = new(StringComparer.Ordinal);

    /// <summary>一覧が変わったかもしれない（読み直した）。設定の画面が一覧を出し直す。裏のスレッドから来る。</summary>
    public event Action? Changed;

    public IReadOnlyList<ApiClientRecord> All => _index.All;

    /// <summary>今の控えの、この ID のソフト（取り消されていれば null）。出来事を積むたびに今の許しを見るため。</summary>
    public ApiClientRecord? ById(string clientId) => _index.All.FirstOrDefault(client => client.Id == clientId);

    /// <summary>読み直しに振る通番（読み始める前に取る）。</summary>
    private long _reloads;

    /// <summary>今の索引を作った読み直しの通番（<see cref="_publishLock"/> の中で読み書きする）。</summary>
    private long _published;

    private readonly object _publishLock = new();

    /// <summary>読み終えてから索引を出す前に呼ぶ（試験が、2本の読み直しの終わる順を決めるため）。</summary>
    internal Action? AfterLoadForTest { get; set; }

    /// <summary>
    /// 読み直す。読めなければ（手で壊した JSON）誰のトークンも通さない（空として扱い、ログに残す）。
    /// 見張り・設定の画面・自分の書き込みから同時に来るので、後に読み始めた方が先に出していたら、古い方は出さずに捨てる
    /// （捨てないと、取り消す前の一覧を読んだ方が後から索引を出し、取り消したトークンが次の読み直しまで効く）。
    /// 全体を錠で1本にしないのは、ファイルを読む間、画面のスレッドから来た読み直しを待たせないため。
    /// 書いた側は書き終えてから読み直すので、いちばん後に読み始めた物がいつも書いた後の値を持ち、捨てられない
    /// </summary>
    public void Reload()
    {
        var generation = Interlocked.Increment(ref _reloads);
        ApiClientList list;
        try
        {
            list = store().ApiClients.Load();
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            Core.Diagnostics.AppLog.Error("外から使う API の、許したソフトの一覧を読む", exception);
            list = new ApiClientList();
        }

        AfterLoadForTest?.Invoke();

        var clients = (list.Clients ?? [])
            .Where(client => client is not null && !string.IsNullOrEmpty(client.TokenHash) && !string.IsNullOrEmpty(client.Id))
            .Select(Normalize)
            .ToList();

        // 同じ ID の行が2つある（手で書いた控え）：出来事の列・項目の宣言は ID で引くので、片方を残すと、残らなかった方のトークンの持ち主へ
        // 他方の列が渡り得る。どちらが本物かは控えから決められないので、両方とも通さない（許しを広げない側へ倒す。ファイルは書き換えない）
        var duplicated = clients.GroupBy(client => client.Id, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        if (duplicated.Count > 0)
        {
            Core.Diagnostics.AppLog.Note("外から使う API", $"許したソフトの一覧に同じ ID の行が{duplicated.Count}組あるので、その行のトークンは通さない");
            clients = clients.Where(client => !duplicated.Contains(client.Id)).ToList();
        }
        var byHash = new Dictionary<string, ApiClientRecord>(StringComparer.Ordinal);
        foreach (var client in clients)
        {
            byHash.TryAdd(client.TokenHash.ToLowerInvariant(), client);
        }

        // 拒否の記録より前の控えには欄が無いので、null は空として受ける
        var refusals = (list.Refusals ?? []).Where(refusal => refusal is not null && !string.IsNullOrEmpty(refusal.Name)).ToList();
        var menus = new Dictionary<string, IReadOnlyList<PluginMenuItemRef>>(StringComparer.Ordinal);
        foreach (var client in clients.Where(client => client.Menu is { Count: > 0 }))
        {
            menus.TryAdd(client.Id, PluginMenus.FromRecords(client.Menu));
        }

        lock (_publishLock)
        {
            if (generation < _published)
            {
                return;
            }

            _published = generation;
            _index = new Index(byHash, clients, refusals, Math.Max(0, list.RefusalLimit), menus, ApiNamespaceOwners.Effective(list with { Clients = clients }));
        }

        // 知らせは錠の外で（受け手は画面のスレッドへ渡して待つことがあり、画面のスレッドから来た読み直しと待ち合う）
        Changed?.Invoke();
    }

    /// <summary>
    /// 控えの行を、この版が照らす形に整える（読み直しと、錠の中で行を比べ直す所で同じ物を使う。形がずれると確かめ直しが毎回外れる）。
    /// 知らない種類（新しい版が足した物）は、この版では許していない物として扱う
    /// </summary>
    private static ApiClientRecord Normalize(ApiClientRecord client) => client with
    {
        Scopes = (client.Scopes ?? []).Where(ApiScopes.IsKnown).Distinct(StringComparer.Ordinal).ToList(),

        // 求めた種類も同じ扱い。欄の無い前の控えは既定の空、手で書いた null は読む時に EmptyForNull が空にするが、
        // 型を通さずに作った行でも落ちないよう、ここでも空にする。知らない種類は、この版では求められていない物として比べる
        AskedScopes = (client.AskedScopes ?? []).Where(ApiScopes.IsKnown).Distinct(StringComparer.Ordinal).ToList(),

        // 手で書いた控えの、決まりに合わない名前空間は無い物とする（フォルダの名前になるので、外へ出る名前を通さない）
        Namespace = ExtensionNamespace.Normalize(client.Namespace),

        // 手で書いた控えの、exe の無い起動は無い物とする（起動する物が無い）。引数の null は空（引数なしの起動）
        Launch = client.Launch is { ExePath.Length: > 0 } launch ? launch with { Args = launch.Args ?? [], ExeSha256 = launch.ExeSha256 ?? string.Empty } : null,

        // 番号は 2 から（手で書いた 0・1・負の数は番号なしとして見せる）
        NameNumber = client.NameNumber is >= 2 ? client.NameNumber : null,
    };

    /// <summary>
    /// 送り直しの manifest を行に書く（docs/spec/plugin-manifest.md「送り直しの比べ」）。錠の中で今の行（整えた物）を <paramref name="apply"/> に渡し、
    /// 返った行の名前・種類・求めた種類・メニュー・名前空間・起動だけを書く（トークンや日時は今の値のまま）。
    /// 錠の外の写しで比べて書くと、間に人が設定で外した権限・項目を manifest が許し直し無しに戻す（<see cref="SetMenuIfOnlyRemovesAsync"/> と同じ考え）。
    /// 名前空間の持ち主の記録も同じ錠の中で合わせる（<see cref="AddAsync"/> と同じ）
    /// </summary>
    /// <param name="apply">今の行と、今の控えで名前空間を名乗れるかを引く関数を受け、書く行を返す。書かない（今の行では比べが合わない）なら null。</param>
    public async Task<ManifestWrite> WriteManifestAsync(string clientId, Func<ApiClientRecord, Func<string, NamespaceClaimState>, ApiClientRecord?> apply)
    {
        var result = ManifestWrite.Gone;
        await store().ApiClients.TryUpdateAsync(
            list =>
            {
                result = ManifestWrite.Gone;
                var clients = list.Clients ?? [];
                var matches = clients.Where(client => client is not null && client.Id == clientId).ToList();
                if (matches.Count != 1 || string.IsNullOrEmpty(matches[0].TokenHash))
                {
                    // 取り消された・手で書いた控えに同じ ID が2つ（読み直しも通さない行）
                    return null;
                }

                var raw = matches[0];
                var row = Normalize(raw);
                var owners = ApiNamespaceOwners.Effective(list with { Clients = clients });
                var next = apply(row, ns => ClaimOf(clients, owners, ns, row.Name, row.ExePath, row.Origin));
                if (next is null)
                {
                    result = ManifestWrite.Stale;
                    return null;
                }

                if (PluginManifestUpdates.SameState(row, next))
                {
                    // 何も変わらない送り直し（起動のたびに来る）は書かない。書くと見張りが拾って読み直す
                    result = ManifestWrite.Unchanged;
                    return null;
                }

                // 名前を変えた先に、同じ名前・exe・オリジンの別の行がある（窓の間に request で許された）。書くと同じソフトの行が2つになり、
                // 次の求め直しが両方を置き換える。入口でも断るが、窓の間に増えた物はここで拾う
                if (!string.Equals(next.Name, row.Name, StringComparison.Ordinal) && NameTaken(clients, clientId, next.Name, row.ExePath, row.Origin))
                {
                    result = ManifestWrite.Stale;
                    return null;
                }

                result = ManifestWrite.Written;
                var written = raw with { Name = next.Name, Scopes = next.Scopes, AskedScopes = next.AskedScopes, AskedScopesRecorded = next.AskedScopesRecorded, Menu = next.Menu, Namespace = next.Namespace, Launch = next.Launch, LaunchRemoved = next.LaunchRemoved, Version = next.Version };
                var numbered = list;
                if (!string.Equals(next.Name, row.Name, StringComparison.Ordinal))
                {
                    // 番号は同じ名前の中の順なので、名前を変えたら変えた先で振り直す（変えた先に同じ名前の行が無ければ番号なし）。
                    // 残すと「〇〇 2」が「△△ 2」になり、変えた先にほかの行があれば同じ見た目の名前が2つ並ぶ
                    var number = (int?)null;
                    if (clients.Any(client => client is not null && client.Id != clientId && string.Equals(client.Name, next.Name, StringComparison.Ordinal)))
                    {
                        (numbered, var assigned) = list.NextNameNumber(next.Name);
                        number = assigned;
                    }

                    written = written with { NameNumber = number };
                }

                return ApiNamespaceOwners.Track(
                    list, numbered with { Clients = clients.Select(client => ReferenceEquals(client, raw) ? written : client).ToList() }, clock());
            },
            CancellationToken.None);
        if (result == ManifestWrite.Written)
        {
            Reload();
        }

        return result;
    }

    /// <summary>
    /// 控えのファイルから今の行を読む（整えた物。無い・同じ ID が2つなら null）。送り直しの窓の中身は、索引ではなくこの行から作る：
    /// 索引は見張りが読み直すまで古いことがあり、古い行で比べると、人が設定で外した項目を「同じ」と見て窓に出さない
    /// </summary>
    public ApiClientRecord? LoadRow(string clientId)
    {
        var matches = (store().ApiClients.Load().Clients ?? []).Where(client => client is not null && client.Id == clientId).ToList();
        return matches.Count == 1 && !string.IsNullOrEmpty(matches[0].TokenHash) ? Normalize(matches[0]) : null;
    }

    /// <summary>欄の宣言を今の宣言に当てた時の誤り（無ければ null）。窓を出す前と、許した後に錠の中で行を書く前に見る。</summary>
    public ExtensionProblem? SchemaProblem(string ns, string software, PluginManifestSchema schema)
        => ExtensionSchemas.Replace(store().Extensions.LoadSchema(ns), schema.Label, software, schema.Fields).Problem;

    /// <summary>
    /// <c>Authorization</c> の値からソフトを引く。トークンの SHA-256 で索引を引く（ハッシュは送られた値から予め作れないので、
    /// 引く時間から控えのトークンを推し量れない）
    /// </summary>
    public ApiClientRecord? Find(string authorization)
    {
        const string prefix = "Bearer ";
        if (!authorization.StartsWith(prefix, StringComparison.Ordinal) || authorization.Length == prefix.Length)
        {
            return null;
        }

        return _index.ByHash.GetValueOrDefault(HashOf(authorization[prefix.Length..]));
    }

    public static string HashOf(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    /// <summary>
    /// 送り直しで名前を変えた先が、ほかの行（同じ名前・exe・オリジン）と重なるか。台本の通訳（pwsh・python）は exe が同じなので、名前だけで分かれた行は普通にある。
    /// 重なったまま書くと同じソフトの行が2つになり、次の求め直しの置き換えが両方を消す（どちらを残すかは人が決める事なので、送り直しでは変えない）
    /// </summary>
    public bool NameTaken(string clientId, string name, string? exePath, string? origin) => NameTaken(_index.All, clientId, name, exePath, origin);

    private static bool NameTaken(IEnumerable<ApiClientRecord?> clients, string clientId, string name, string? exePath, string? origin)
        => clients.Any(client => client is not null && client.Id != clientId && client.IsSame(name, exePath, origin));

    /// <summary>前に許した同じソフト（名前・exe・オリジンが同じ）があるか。</summary>
    public bool HasSame(string name, string? exePath, string? origin) => _index.All.Any(client => client.IsSame(name, exePath, origin));

    /// <summary>このソフトが名前空間を名乗れるか（docs/spec/local-api-extensions.md「名前空間の取り合い」「許しを取り消した後の名前空間」）。</summary>
    public NamespaceClaimState ClaimOf(string ns, string name, string? exePath, string? origin)
    {
        var index = _index;
        return ClaimOf(index.All, index.Owners, ns, name, exePath, origin);
    }

    /// <summary>名前空間に残っている情報の件数（値かメモ欄のある付け先の数。ファイルの名前を数えるだけで中身は開かない）。</summary>
    public int EntriesOf(string ns) => store().Extensions.Usage(ns).Targets;

    /// <summary>
    /// 名乗れるかを決める（入口・窓を出す直前・受け取る時の錠の中で同じ物を使い、控えと照らす形をそろえる）。
    /// 今の許しの行に名前の違うソフトがあれば <see cref="NamespaceClaim.Held"/>（断る。ユーザ判断）。
    /// 同じ名前の行が1つだけで、exe かオリジンが違う・どちらも引けない（同じとみなす手掛かりが無い）なら <see cref="NamespaceClaim.Moved"/>
    /// （入れ直した見込みなので窓で知らせる。名前はソフトが自由に付けるので、名前が同じでも黙って置き換えない）。同じ名前の行が2つ以上は手で書いた控えなので断る。
    /// 行が無く値かメモ欄が残っていれば、前の持ち主の記録と同じソフト（オリジンか exe。引けなければ同じとみなさない）の時だけ黙って名乗れ、
    /// ほかは <see cref="NamespaceClaim.Left"/>（記録が無い時も。窓で知らせ、許せば残った値の持ち主になってメモ欄・外した欄まで読み書きできる）。
    /// 宣言だけが残る名前空間は名乗れる（設定の「情報を消す」は宣言を残すので、消した後に使えるように）
    /// </summary>
    private NamespaceClaimState ClaimOf(IEnumerable<ApiClientRecord?> clients, IReadOnlyList<ApiNamespaceOwner> owners, string ns, string name, string? exePath, string? origin)
    {
        var holders = clients
            .OfType<ApiClientRecord>()
            .Where(client => string.Equals(ExtensionNamespace.Normalize(client.Namespace), ns, StringComparison.Ordinal))
            .ToList();
        var owner = owners.FirstOrDefault(owner => owner.Namespace == ns);
        if (holders.Count > 0)
        {
            if (holders.Count > 1 || !string.Equals(holders[0].Name, name, StringComparison.Ordinal))
            {
                return new NamespaceClaimState(NamespaceClaim.Held);
            }

            // 同じソフトの今の行がある：求め直し（行を置き換える）。exe もオリジンも引けない物どうしは同じとみなさない
            var holder = holders[0];
            return holder.IsSame(name, exePath, origin) && (exePath is not null || origin is not null)
                ? NamespaceClaimState.Free
                : new NamespaceClaimState(NamespaceClaim.Moved, StampOf(holder), owner);
        }

        if (!store().Extensions.HasValues(ns))
        {
            return NamespaceClaimState.Free;
        }

        return owner is not null && owner.IsSameSoftware(exePath, origin)
            ? NamespaceClaimState.Free
            : new NamespaceClaimState(NamespaceClaim.Left, Owner: owner);
    }

    /// <summary>
    /// 拒否が続いて止めているソフトか（窓を出さずに断る）。上限が0のときは止めない
    /// （0 にすると設定の画面が止めの記録も消すが、手で書いた控えでも、0 は「毎回聞く」にそろえる）
    /// </summary>
    public bool IsBlocked(string name, string? exePath, string? origin)
    {
        var index = _index;
        return index.RefusalLimit > 0 && index.Refusals.Any(refusal => refusal.BlockedAt is not null && refusal.IsSame(name, exePath, origin));
    }

    /// <summary>あと何回拒否したら止めるか（上限が0なら null）。</summary>
    public int? RefusalsLeft(string name, string? exePath, string? origin)
    {
        var index = _index;
        if (index.RefusalLimit <= 0)
        {
            return null;
        }

        var count = index.Refusals.FirstOrDefault(refusal => refusal.IsSame(name, exePath, origin))?.Count ?? 0;

        // 上限を下げた後は、数がもう上限を超えていることがある。次の拒否で止まるので「あと1回」にそろえる
        return Math.Max(1, index.RefusalLimit - count);
    }

    /// <summary>
    /// 人が［拒否］を押した：回数を1つ足し、上限に届いたら止める。上限が0なら数えない（覚えない）。
    /// 控えの今の値に当てる（設定の画面が同時に止めを外しても、外した後の値に足す）
    /// </summary>
    public async Task RefuseAsync(string name, string? exePath, string? origin, DateTimeOffset now)
    {
        await store().ApiClients.UpdateAsync(list =>
        {
            var limit = list.RefusalLimit;
            if (limit <= 0)
            {
                return list;
            }

            var refusals = (list.Refusals ?? []).Where(refusal => refusal is not null).ToList();
            var before = refusals.FirstOrDefault(refusal => refusal.IsSame(name, exePath, origin));
            var count = (before?.Count ?? 0) + 1;
            var after = new ApiClientRefusal
            {
                Name = name,
                ExePath = exePath,
                Origin = origin,
                Count = count,
                LastRefusedAt = now,
                BlockedAt = before?.BlockedAt ?? (count >= limit ? now : null),
            };
            return list with { Refusals = [.. refusals.Where(refusal => !ReferenceEquals(refusal, before)), after] };
        });
        Reload();
    }

    /// <summary>許可したら、そのソフトの拒否の記録を消す（回数を0に戻す。ユーザ判断）。</summary>
    public async Task ForgetRefusalsAsync(string name, string? exePath, string? origin)
    {
        // 記録が無ければ書かない（許すたびに控えを書いて、見張りに読み直させない）
        if (!_index.Refusals.Any(refusal => refusal.IsSame(name, exePath, origin)))
        {
            return;
        }

        await store().ApiClients.UpdateAsync(list => list with
        {
            Refusals = (list.Refusals ?? []).Where(refusal => refusal is not null && !refusal.IsSame(name, exePath, origin)).ToList(),
        });
        Reload();
    }

    /// <summary>
    /// 許したソフトを控えに足す（前に許した同じソフトの行は置き換える：トークンを失くして求め直したときに、古い行が溜まらないように）。
    /// API が自分の控えとして書く（api.json と同じ。人の操作は窓で済んでいる）。同じ入れ物の錠の中で今の値に当てる。
    /// 置き換えるのは、今の同じソフトの行が、窓を出した時の <paramref name="replaces"/>（無ければ null）のままのときだけ。
    /// 違えば（許した後に取り消された・別の求めで許し直された・設定で権限を変えた）書かずに false：古い許しの結果を後から受け取って、
    /// 新しい許しや取り消し、人が外した権限を上書きさせない。
    /// 名前空間を名乗るなら、持ち主の状態も窓を出した時の <paramref name="claim"/> と照らす（窓が人に見せた前の持ち主と違う相手の値を渡さない）
    /// </summary>
    /// <param name="schema">manifest の欄の宣言（無ければ null）。今の宣言に当てて、窓の間に型が合わなくなった・消している途中になったら書かない。</param>
    /// <param name="sameName">窓に出した、名前が同じで exe が違う行（無ければ null か空）。窓の間に増えた・減った・権限が変わったら書かない。</param>
    /// <param name="replaceId">人が「置き換えて許す」で選んだ行の ID（「別のソフトとして許す」と普段の許しは null）。</param>
    public async Task<bool> AddAsync(
        ApiClientRecord record, ApiClientRowStamp? replaces, NamespaceClaimState? claim, CancellationToken cancellationToken, PluginManifestSchema? schema = null,
        IReadOnlyList<ApiClientRowStamp>? sameName = null, string? replaceId = null)
    {
        var added = await store().ApiClients.TryUpdateAsync(
            list =>
            {
                var clients = list.Clients ?? [];
                if (!Equals(SameRow(clients, record.Name, record.ExePath, record.Origin), replaces))
                {
                    return null;
                }

                // 窓に出した同じ名前の行と今の行が違う（窓の間に取り消された・別の求めで許された・権限を変えた）。
                // 人が見た相手と違う行を消したり、見ていない行と並べて番号を振ったりしない（求め直してもらう）
                var movedHolder = claim is { Claim: NamespaceClaim.Moved, Holder: { } h } ? h.Id : null;
                var sameNow = SameNameRows(clients, record.Name, record.ExePath, record.Origin, movedHolder);
                if (!sameNow.Select(StampOf).SequenceEqual(sameName ?? []))
                {
                    return null;
                }

                var replaced = replaceId is null ? null : sameNow.FirstOrDefault(client => client.Id == replaceId);
                if (replaceId is not null && replaced is null)
                {
                    return null;
                }

                // 番号：置き換えたら前の行の番号を引き継ぎ、別のソフトとして許したら次の番号を振る（控えた最後の番号より後。取り消した番号を使い回さない）。
                // 同じ場所から求め直した（トークンを失くした）行は、前の行の番号のまま（「〇〇 2」が求め直しで「〇〇」に戻ると、どちらか分からなくなる）
                var numbered = list;
                if (replaced is not null)
                {
                    record = record with { NameNumber = replaced.NameNumber is >= 2 ? replaced.NameNumber : null };
                }
                else if (sameNow.Count > 0)
                {
                    (numbered, var number) = list.NextNameNumber(record.Name);
                    record = record with { NameNumber = number };
                }
                else if (clients.FirstOrDefault(client => client is not null && client.IsSame(record.Name, record.ExePath, record.Origin)) is { } again)
                {
                    record = record with { NameNumber = again.NameNumber is >= 2 ? again.NameNumber : null };
                }
                else if (movedHolder is not null && clients.FirstOrDefault(client => client?.Id == movedHolder) is { } movedRow)
                {
                    // 名前空間の置き換えも前の行の番号を引き継ぐ（「〇〇 2」が置き場所を変えて「〇〇」になると、番号の無い行と同じ名前に見える）
                    record = record with { NameNumber = movedRow.NameNumber is >= 2 ? movedRow.NameNumber : null };
                }

                // 窓を出している間に、名前空間の持ち主が変わった（別のソフトが許された・前の行が取り消された・値が残った・消えた）。
                // 人が窓で見た相手と違うので、2つのソフトが同じ置き場に書けるようにも、見ていない持ち主の値を渡す事もしない（求め直してもらう）
                if (record.Namespace is { } ns)
                {
                    var now = ClaimOf(clients, ApiNamespaceOwners.Effective(list with { Clients = clients }), ns, record.Name, record.ExePath, record.Origin);
                    if (now.Claim == NamespaceClaim.Held || !Equals(now, claim))
                    {
                        return null;
                    }

                    // 窓を出している間に、欄の型が今の宣言と合わなくなった（ほかの道で宣言を変えた・欄を値ごと消し始めた）。
                    // 求めを受けた時と同じ確かめ（ExtensionSchemas.Replace）を今の宣言に当てる。宣言の錠の外で読むので、
                    // この後の書き込みとの間に変わった分は、書く時の同じ確かめが拾う（答えの schema: failed）
                    if (schema is not null
                        && ExtensionSchemas.Replace(store().Extensions.LoadSchema(ns), schema.Label, record.Name, schema.Fields).Problem is not null)
                    {
                        return null;
                    }
                }

                // 場所の変わった同じソフトを許した：前の行を置き換える（残すと、同じ名前空間を2つの行が名乗る）。値と宣言のファイルには触らない
                var moved = record.Namespace is not null && claim is { Claim: NamespaceClaim.Moved, Holder: { } holder } ? holder.Id : null;

                // 名前空間の持ち主の記録も同じ錠の中で合わせる（置き換えで前の行の名前空間が名乗られなくなったら、取り消した日時を付けて残す。
                // 引き継いだ名前空間は、新しい行が持ち主の記録を上書きする）
                // 「置き換えて許す」の前の行も同じく消す（前の行のトークン・起動の許しは使えなくなる。前の行が名前空間を名乗っていれば、取り消しと同じく持ち主の記録に残る）
                return ApiNamespaceOwners.Track(
                    list,
                    numbered with
                    {
                        Clients =
                        [
                            .. clients.Where(client => client is null
                                || (!client.IsSame(record.Name, record.ExePath, record.Origin) && client.Id != moved && client.Id != replaced?.Id)),
                            record,
                        ],
                    },
                    record.GrantedAt);
            },
            cancellationToken);
        if (added)
        {
            Reload();
        }

        return added;
    }

    /// <summary>今の索引で、同じソフト（名前・exe・オリジンが同じ）の行の ID と権限（無ければ null）。許した時の行を控えておくため。</summary>
    public ApiClientRowStamp? SameRow(string name, string? exePath, string? origin) => SameRow(_index.All, name, exePath, origin);

    /// <summary>
    /// 同じソフトの行を ID と権限で表す。ID だけで照らすと、設定の画面がチェックを外しても行の ID は変わらない（Scopes だけ書き換える）ので、
    /// 外す前に許した結果を後から受け取ると、外した権限が戻る。権限は索引と同じく知っている物だけを
    /// 決まった順にそろえる（控えは索引から、照らす相手は生の控えから取るので、形をそろえないと毎回食い違う）。
    /// 最後に使った日時・項目の宣言の書き込みは権限を変えないので、古い許しを失効させない
    /// </summary>
    private static ApiClientRowStamp? SameRow(IEnumerable<ApiClientRecord?> clients, string name, string? exePath, string? origin)
        => clients.FirstOrDefault(client => client is not null && !string.IsNullOrEmpty(client.Id) && client.IsSame(name, exePath, origin)) is { } row
            ? StampOf(row)
            : null;

    /// <summary>
    /// 前に許した、名前が同じで exe が違う行（許しの窓で置き換えか別のソフトかを聞く相手）。ブラウザのページ（オリジン）は求め側・行側とも対象外
    /// （オリジンが違えば別のページ）。名前空間の置き換え（<see cref="NamespaceClaim.Moved"/>）の時と、同じ場所の行がある（トークンを失くして求め直した）時は聞かない（今までどおり置き換える）
    /// </summary>
    public IReadOnlyList<ApiClientRecord> SameNameRows(string name, string? exePath, string? origin, string? movedHolder)
        => SameNameRows(_index.All, name, exePath, origin, movedHolder);

    private static List<ApiClientRecord> SameNameRows(IEnumerable<ApiClientRecord?> clients, string name, string? exePath, string? origin, string? movedHolder)
        => origin is not null || movedHolder is not null || clients.Any(client => client is not null && client.IsSame(name, exePath, origin))
            ? []
            : [.. clients.OfType<ApiClientRecord>()
                .Where(client => !string.IsNullOrEmpty(client.Id) && client.Origin is null
                    && string.Equals(client.Name, name, StringComparison.Ordinal) && !client.IsSame(name, exePath, origin))
                .OrderBy(client => client.GrantedAt)];

    internal static ApiClientRowStamp StampOf(ApiClientRecord row)
        => new(row.Id, string.Join(",", ApiScopes.All.Where(scope => (row.Scopes ?? []).Contains(scope, StringComparer.Ordinal))));

    /// <summary>
    /// 使った印。前に書いてから <see cref="TouchInterval"/> 経っていれば、最後に使った日時を書く。書けなくても答えは止めない（ログに残す）
    /// </summary>
    public void Touch(ApiClientRecord client)
    {
        var now = clock();
        var last = _touched.GetOrAdd(client.Id, client.LastUsedAt ?? DateTimeOffset.MinValue);
        if (now - last < TouchInterval || !_touched.TryUpdate(client.Id, now, last))
        {
            return;
        }

        _ = TouchCoreAsync(client.Id, now);
    }

    /// <summary>ソフトごとに、最後に取りに来た日時を最後に書いた時刻。</summary>
    private readonly ConcurrentDictionary<string, DateTimeOffset> _polled = new(StringComparer.Ordinal);

    /// <summary>
    /// 出来事を取りに来た印（plan 44）。控えに書くのは使った日時と同じく <see cref="TouchInterval"/> ごと：
    /// 取りに来るのは長く待つ問い合わせの繰り返しで、何も起きなければ30秒ごと、起きればもっと頻繁に来る。正確な時刻は列（<see cref="PluginEventHub"/>）がメモリに持つ
    /// </summary>
    public void NotePolled(ApiClientRecord client)
    {
        var now = clock();
        var last = _polled.GetOrAdd(client.Id, client.LastPolledAt ?? DateTimeOffset.MinValue);
        if (now - last < TouchInterval || !_polled.TryUpdate(client.Id, now, last))
        {
            return;
        }

        _ = TouchCoreAsync(client.Id, now, polled: true);
    }

    private async Task TouchCoreAsync(string clientId, DateTimeOffset now, bool polled = false)
    {
        try
        {
            await store().ApiClients.UpdateAsync(list => list with
            {
                Clients = (list.Clients ?? [])
                    .Select(client => client?.Id != clientId ? client! : polled ? client with { LastPolledAt = now } : client with { LastUsedAt = now })
                    .ToList(),
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Core.Diagnostics.AppLog.Error("外から使う API の、ソフトの最後に使った日時を書く", exception);
        }
    }
}

/// <summary>
/// 許しを求める要求の列（plan 31）。窓は1つずつ出し（列を1本の流れで回す）、同じソフト（名前・exe・オリジンが同じ）から重ねて来た要求は1つにまとめる。
/// トークンは結果を取りに来たときに作って1回だけ渡し、控えにはハッシュだけを書く。平文はどこにも残さない
/// </summary>
internal sealed partial class ApiClientRequests
{
    /// <summary>まだ答えていない要求の上限。人が1つずつ答える窓なので、これを超えて溜まるのは道具の誤りか嫌がらせ（429 で断る）。</summary>
    internal const int MaxPending = 8;

    /// <summary>
    /// 決まった結果を取りに来るのを待つ間。道具が問い合わせ直す間隔は数秒〜数十秒の見込みで、人が窓に答えた後に道具を閉じていたら取りに来ない。
    /// 過ぎたら捨てる（許しても受け取られなかった物は控えに書かない）
    /// </summary>
    internal static readonly TimeSpan KeepDecided = TimeSpan.FromMinutes(10);

    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Denied = "denied";
    public const string Delivered = "delivered";

    /// <summary>
    /// 列で窓を出す番が来た時に、窓を出せなかった（画面を閉じていた）。人は窓を見ていないので「拒否」と言わない。
    /// 入口の 503 と同じ code の語にして、ソフトが同じ扱い（画面を開いてもらってから送り直す）にできるようにする
    /// </summary>
    public const string Unavailable = "approvalUnavailable";

    private readonly object _lock = new();
    private readonly Dictionary<string, Entry> _byId = new(StringComparer.Ordinal);
    private readonly Channel<object> _queue = Channel.CreateUnbounded<object>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stop = new();
    private readonly IApiClientApprovals? _approvals;
    private readonly ApiClientBook _book;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Task _loop;

    public ApiClientRequests(IApiClientApprovals? approvals, ApiClientBook book, Func<DateTimeOffset> clock)
    {
        _approvals = approvals;
        _book = book;
        _clock = clock;
        _loop = Task.Run(AskLoopAsync);
    }

    private sealed class Entry(string id, ApiClientRequestInfo info)
    {
        public string Id { get; } = id;

        public ApiClientRequestInfo Info { get; } = info;

        public string State { get; set; } = Pending;

        public IReadOnlyList<string> Scopes { get; set; } = [];

        public DateTimeOffset? DecidedAt { get; set; }

        public string? ClientId { get; set; }

        /// <summary>窓を出した時の、同じソフトの行の ID と権限（無ければ null）。受け取るときに今の行と照らす。</summary>
        public ApiClientRowStamp? ReplacesWhenAsked { get; set; }

        /// <summary>窓を出した時の名前空間の持ち主の状態（名乗らなければ null）。受け取るときに錠の中で今の状態と照らす。</summary>
        public NamespaceClaimState? ClaimWhenAsked { get; set; }

        /// <summary>窓に出した、名前が同じで exe が違う行（受け取る時に今の行と照らす）。</summary>
        public IReadOnlyList<ApiClientRowStamp> SameNameWhenAsked { get; set; } = [];

        /// <summary>人が「置き換えて許す」で選んだ前の行の ID（それ以外は null）。</summary>
        public string? ReplaceId { get; set; }

        /// <summary>決まったら終わる（結果を待っている問い合わせを起こす）。</summary>
        public TaskCompletionSource Decided { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>今、人に聞けるか（聞けなければ入口で断る）。</summary>
    public bool CanAsk => _approvals?.CanAsk == true;

    /// <summary>
    /// 要求を列に入れ、結果を取る合言葉を返す。同じソフトの答えていない要求があれば、それを返す（窓を重ねない）。
    /// 列が溢れていれば null
    /// </summary>
    public string? Submit(ApiClientRequestInfo info)
    {
        lock (_lock)
        {
            Forget();
            var waiting = _byId.Values.Where(entry => entry.State == Pending).ToList();
            if (waiting.FirstOrDefault(entry => SameSoftware(entry.Info, info)) is { } same)
            {
                return same.Id;
            }

            if (waiting.Count + _menus.Count + _manifests.Count + _confirms >= MaxPending)
            {
                return null;
            }

            var entry = new Entry(ApiFiles.NewToken(), info);
            _byId[entry.Id] = entry;
            _queue.Writer.TryWrite(entry);
            return entry.Id;
        }
    }

    private static bool SameSoftware(ApiClientRequestInfo a, ApiClientRequestInfo b)
        => string.Equals(a.Name, b.Name, StringComparison.Ordinal)
            && string.Equals(a.ExePath, b.ExePath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.Origin, b.Origin, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 結果を取る。決まっていなければ <paramref name="wait"/> まで待つ。許されていれば、ここでトークンを作って控えに書き、1回だけ返す。
    /// 知らない合言葉（期限切れも）は null
    /// </summary>
    public async Task<ClientCollected?> CollectAsync(string requestId, TimeSpan wait, CancellationToken cancellationToken)
    {
        if (await CollectAnswerAsync(requestId, wait, cancellationToken) is not var (answer, manifest))
        {
            return null;
        }

        // 欄の宣言は行を書いた後に書く（docs/spec/plugin-manifest.md「書く順」）：宣言は UiCommand を通る別の置き場で錠が違う。
        // 受け取る時の照らし直し（AddAsync）を通った後でないと、失効した求めが名前空間の宣言を書き換える
        return new ClientCollected(answer, answer.Token is not null ? manifest : null);
    }

    private async Task<(ClientResultAnswer Answer, PluginManifest? Manifest)?> CollectAnswerAsync(string requestId, TimeSpan wait, CancellationToken cancellationToken)
    {
        Entry? entry;
        lock (_lock)
        {
            Forget();
            entry = _byId.GetValueOrDefault(requestId);
        }

        if (entry is null)
        {
            return null;
        }

        if (wait > TimeSpan.Zero && !entry.Decided.Task.IsCompleted)
        {
            // API が止まるときは待ちを解く（解かないと、待ち受けを止めるのがこの待ちの終わりまで止まる。SSE を閉じるのと同じ）
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
            try
            {
                await entry.Decided.Task.WaitAsync(wait, linked.Token);
            }
            catch (TimeoutException)
            {
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
            }
        }

        string? token = null;
        lock (_lock)
        {
            // 待っている間に、同じソフトの後の答えで失効した（ExpireOlder）
            if (!_byId.ContainsKey(entry.Id))
            {
                return null;
            }

            if (entry.State != Approved)
            {
                return (new ClientResultAnswer(entry.State, null, entry.State == Delivered ? entry.ClientId : null, entry.State == Delivered ? entry.Scopes : null), null);
            }

            // 渡すのは1回だけ。錠の中で状態を進めてから作る（同時に2つ取りに来ても、2本目は delivered）
            entry.State = Delivered;
            token = ApiFiles.NewToken();
            entry.ClientId = Guid.NewGuid().ToString("N");
        }

        var record = new ApiClientRecord
        {
            Id = entry.ClientId,
            Name = entry.Info.Name,
            ExePath = entry.Info.ExePath,
            Origin = entry.Info.Origin,
            Scopes = entry.Scopes,
            Namespace = entry.Info.Namespace,
            Version = entry.Info.Manifest?.Version,
            TokenHash = ApiClientBook.HashOf(token),
            GrantedAt = _clock(),

            // 求めた種類（人が外した種類を、送り直しのたびに聞き直さないため。docs/spec/plugin-manifest.md「askedScopes」）
            AskedScopes = entry.Info.Scopes,
            AskedScopesRecorded = true,

            // manifest のメニューは、窓で人が見たので行と一緒に書く（別に聞き直さない。空の並びは書かない：消す宣言と同じ）
            Menu = entry.Info.Manifest?.Menu is { Count: > 0 } menu ? PluginMenus.ToRecords(menu) : null,

            // 起動も窓で人が見た（コマンドライン全体）ので、許した時の exe の指紋と一緒に控える。起動できない行・指紋が取れない exe は控えない（答えに launch: unavailable）
            Launch = entry.Info.Manifest?.Launch is { } launch && entry.Info.ExePath is { } exe && PluginLaunches.IsLaunchable(entry.Info.Origin, exe)
                ? PluginLaunches.RecordOf(exe, launch.Args, PluginLaunches.FingerprintOf(exe))
                : null,
        };
        bool added;
        try
        {
            added = await _book.AddAsync(
                record, entry.ReplacesWhenAsked, entry.ClaimWhenAsked, CancellationToken.None, entry.Info.Manifest?.Schema, entry.SameNameWhenAsked, entry.ReplaceId);
        }
        catch
        {
            // 控えに書けなければ渡さない（渡したトークンが使えないまま残る）。もう一度取りに来れば作り直す
            lock (_lock)
            {
                entry.State = Approved;
                entry.ClientId = null;
            }

            throw;
        }

        if (!added)
        {
            // 窓を出した後に、同じソフトの行が取り消された・別の求めで許し直された・設定で権限を変えた。この許しは古いので捨てる（期限切れと同じ答え）
            lock (_lock)
            {
                _byId.Remove(entry.Id);
            }

            Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{record.Name}」の前の許しを、後の取り消し・許し直し・権限の変更・名前空間の持ち主の変化があったので渡さなかった");
            return null;
        }

        Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{record.Name}」を許した（許したこと：{(record.Scopes.Count == 0 ? "読み取りだけ" : string.Join("・", record.Scopes))}）");
        if (entry.ClaimWhenAsked is { Claim: NamespaceClaim.Moved or NamespaceClaim.Left } taken)
        {
            // 値も前の持ち主の exe も書かない（exe のパスには Windows のユーザー名が入る）。名前空間と名前だけ
            Core.Diagnostics.AppLog.Note(
                "外から使う API",
                $"ソフト「{record.Name}」が名前空間「{record.Namespace}」を{(taken.Claim == NamespaceClaim.Moved ? "前の許しから置き換えた" : "前の持ち主から引き継いだ")}");
        }

        var launchAnswer = PluginLaunches.StateOf(record, entry.Info.Manifest?.Launch is not null && record.Launch is null);
        return (new ClientResultAnswer(Approved, token, record.Id, record.Scopes, Launch: launchAnswer), entry.Info.Manifest);
    }

    /// <summary>
    /// 人が同じソフトの新しい求めに［許可］か［拒否］で答えた：前に許してまだ受け取られていない求めを捨てる（錠の中で呼ぶ）。
    /// 残すと、後から受け取った古い許しが、新しい許し（選び直した種類）や拒否を上書きする。人の後の答えを勝たせる。
    /// 答えずに閉じた（Dismissed）は人が決めていないので、前の許しを残す
    /// </summary>
    private void ExpireOlder(Entry decided)
    {
        foreach (var id in _byId.Values
                     .Where(entry => !ReferenceEquals(entry, decided) && entry.State == Approved && SameSoftware(entry.Info, decided.Info))
                     .Select(entry => entry.Id)
                     .ToList())
        {
            _byId.Remove(id);
        }
    }

    /// <summary>決まってから長く取りに来ない物を捨てる（錠の中で呼ぶ）。</summary>
    private void Forget()
    {
        var now = _clock();
        foreach (var id in _byId.Values.Where(entry => entry.DecidedAt is { } decided && now - decided > KeepDecided).Select(entry => entry.Id).ToList())
        {
            _byId.Remove(id);
        }
    }

    /// <summary>項目の宣言の聞き直し1つ（ソフトごとに、まだ窓を出していない物は1つにまとめる）。</summary>
    private sealed class MenuEntry(string clientId, IReadOnlyList<PluginMenuItemRef> declaration)
    {
        public string ClientId { get; } = clientId;

        /// <summary>聞く宣言。窓を出すまでに同じソフトが送り直したら、新しい方に差し替える（古い宣言を聞いても、すぐ聞き直しになる）。</summary>
        public IReadOnlyList<PluginMenuItemRef> Declaration { get; set; } = declaration;

        public bool Shown { get; set; }
    }

    /// <summary>窓をまだ出していない・出している宣言（ソフトの ID ごとに最後の1つ）。</summary>
    private readonly Dictionary<string, MenuEntry> _menus = new(StringComparer.Ordinal);

    /// <summary>ソフトごとの最後の聞き直しの結果（denied を GET で返すため。起動の間だけ）。</summary>
    private readonly Dictionary<string, string> _menuStates = new(StringComparer.Ordinal);

    /// <summary>
    /// 宣言の聞き直しを列に入れる。同じソフトの窓をまだ出していない求めがあれば、その宣言を差し替える。列が溢れていれば false。
    /// 窓を出している最中に別の宣言が来たら、後ろに並べる（出している窓の宣言は変えない：人が見ている物と違う物を許させない）
    /// </summary>
    public bool SubmitMenu(string clientId, IReadOnlyList<PluginMenuItemRef> declaration)
    {
        lock (_lock)
        {
            if (_menus.TryGetValue(clientId, out var waiting) && !waiting.Shown)
            {
                waiting.Declaration = declaration;
                return true;
            }

            if (_byId.Values.Count(entry => entry.State == Pending) + _menus.Count + _manifests.Count + _confirms >= MaxPending)
            {
                return false;
            }

            var entry = new MenuEntry(clientId, declaration);
            _menus[clientId] = entry;
            _menuStates[clientId] = Pending;
            _queue.Writer.TryWrite(entry);
        }

        MenusChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// 宣言の聞き直しが列に入った・取り下げた・答えが出た（<see cref="MenuStateOf"/> の pending が変わり得る）。錠の外・要求か列のスレッドから来る。
    /// 設定の「つないでいるソフト」が「許可を待っています」を出し直す
    /// </summary>
    public event Action? MenusChanged;

    /// <summary>
    /// 聞き直しを取り下げる（控えと同じ宣言を送り直した。まだ窓を出していなければ聞かない）。
    /// 出している窓は閉じない（人が答えれば、その答えのとおりにする）
    /// </summary>
    public void WithdrawMenu(string clientId)
    {
        lock (_lock)
        {
            if (_menus.TryGetValue(clientId, out var waiting) && !waiting.Shown)
            {
                _menus.Remove(clientId);
            }

            _menuStates.Remove(clientId);
        }

        MenusChanged?.Invoke();
    }

    /// <summary>このソフトの宣言の状態（pending・denied・approved・approvalUnavailable）と、聞いている宣言。</summary>
    public (string State, IReadOnlyList<PluginMenuItemRef>? Pending) MenuStateOf(string clientId)
    {
        lock (_lock)
        {
            if (_menus.TryGetValue(clientId, out var waiting))
            {
                return (Pending, waiting.Declaration);
            }

            return (_menuStates.GetValueOrDefault(clientId) ?? Approved, null);
        }
    }

    /// <summary>
    /// 宣言の聞き直しを1つ聞く。許したら控えに書き、拒否なら前の宣言のまま（拒否の数え方は許しの窓と同じ）。
    /// 止まった（API を止める）ときは false
    /// </summary>
    private async Task<bool> AskMenuAsync(MenuEntry entry)
    {
        IReadOnlyList<PluginMenuItemRef> declaration;
        lock (_lock)
        {
            // 取り下げた（控えと同じ宣言を送り直した・消えるだけにした）求めは列に残っているが、窓を出さずに飛ばす
            // （出すと、取り下げた宣言を後で聞き、送り直すと2回聞くことになる）
            if (!_menus.TryGetValue(entry.ClientId, out var latest) || !ReferenceEquals(latest, entry))
            {
                return true;
            }

            entry.Shown = true;
            declaration = entry.Declaration;
        }

        var state = Denied;
        try
        {
            // 比べる元は控えのファイルの行（manifest の列と同じ。索引は見張りが読み直すまで古いことがあり、
            // 古い索引で「消えるだけ」と見ると、間に人が設定で外した項目を宣言が許し直し無しに戻す）
            if (_book.LoadRow(entry.ClientId) is not { } client)
            {
                // 列に並んでいる間に取り消された
                return true;
            }

            var current = PluginMenus.FromRecords(client.Menu);
            if (PluginMenus.Same(current, declaration))
            {
                state = Approved;
                return true;
            }

            var change = PluginMenus.Diff(current, declaration);
            if (change.OnlyRemoves)
            {
                // 入口と同じく、錠の中で今のメニューに対して確かめ直してから書く。読んでから書くまでの間に人が設定で項目を外していれば
                // 消えるだけではなくなるので、書かずに行を読み直して窓で聞く
                if (await _book.SetMenuIfOnlyRemovesAsync(entry.ClientId, declaration))
                {
                    state = Approved;
                    return true;
                }

                if (_book.LoadRow(entry.ClientId) is not { } reread)
                {
                    return true;
                }

                client = reread;
                current = PluginMenus.FromRecords(client.Menu);
                if (PluginMenus.Same(current, declaration))
                {
                    state = Approved;
                    return true;
                }

                change = PluginMenus.Diff(current, declaration);
            }

            var blocked = _book.IsBlocked(client.Name, client.ExePath, client.Origin);

            // 止めの方を先に言う（入口と同じ順。画面を開いても窓は出ない）。止めていないのに窓を出せないなら、人は見ていないので拒否にしない
            // 画面の有無は1回だけ読む（2回読むと、間に閉じた・開いた時に「聞けなかった」と「拒否」を取り違える）
            var approvals = _approvals is { CanAsk: true } open ? open : null;
            if (!blocked && approvals is null)
            {
                state = Unavailable;
                Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{client.Name}」の項目の宣言を、画面が開いていないので聞けなかった");
                return true;
            }

            var info = new PluginMenuRequestInfo(
                client.ShownName, client.ExePath, client.Origin, change, current.Count == 0, _book.RefusalsLeft(client.Name, client.ExePath, client.Origin));
            ApiClientDecision decision;
            try
            {
                decision = !blocked && approvals is not null
                    ? await approvals.AskMenuAsync(info, _stop.Token)
                    : ApiClientDecision.Dismissed;
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception exception)
            {
                Core.Diagnostics.AppLog.Error("外から使う API の、項目の宣言の許しを聞く", exception);
                decision = ApiClientDecision.Dismissed;
            }

            await RememberAsync(new ApiClientRequestInfo(client.Name, client.ExePath, client.Origin, [], true), decision);
            if (decision.Approved)
            {
                // 聞いている間に取り消されていたら書かない（SetMenuAsync は今の行にだけ当てる）
                await _book.SetMenuAsync(entry.ClientId, declaration);
                state = Approved;
            }

            Core.Diagnostics.AppLog.Note(
                "外から使う API",
                $"ソフト「{client.Name}」の項目の宣言を{(decision.Approved ? "許した" : blocked ? "止めているので断った" : "許さなかった")}（足す {change.Added.Count}・変わる {change.Changed.Count}・消える {change.Removed.Count}）");
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // 控えに書けなくても流れは止めない（止めると後の求めが全部 pending のまま残る）
            Core.Diagnostics.AppLog.Error("外から使う API の、項目の宣言を書く", exception);
            return true;
        }
        finally
        {
            lock (_lock)
            {
                if (_menus.TryGetValue(entry.ClientId, out var latest) && ReferenceEquals(latest, entry))
                {
                    _menus.Remove(entry.ClientId);
                    _menuStates[entry.ClientId] = state;
                }
            }

            MenusChanged?.Invoke();
        }
    }

    /// <summary>
    /// 許した manifest の欄の宣言を書く口（ApiHost が渡す。<c>UiCommand.ChangeExtensionSchema</c> を通すので、書く物を持たないこの列には無い）。
    /// 引数はソフトの名前・名前空間・宣言。書けたか変わらなければ null、書けなければ誤りの code を返す
    /// </summary>
    public Func<string, string, PluginManifestSchema, Task<string?>>? WriteSchema { get; set; }

    /// <summary>
    /// 名前を変えた時に、欄の宣言に書いたソフトの名前を合わせる口（ApiHost が渡す。<see cref="WriteSchema"/> と同じく <c>UiCommand.ChangeExtensionSchema</c> を通す）。
    /// 引数は名前空間・前の名前・新しい名前。宣言の名前が前の名前の時だけ書き換える
    /// </summary>
    public Func<string, string, string, Task>? RenameSchemaSoftware { get; set; }

    /// <summary>
    /// 名前を変える送り直しを許して行を書いた後の始末。新しい名前の拒否の記録も消す（前の名前の記録は <see cref="RememberAsync"/> が消す。
    /// 新しい名前の記録が残ると、人が許したばかりの行が次の送り直しで止まる）。持っている名前空間の宣言の名前を合わせる：
    /// 宣言は許しを取り消しても残り、設定に名前で出すので、manifest に schema が無い・置き場を外した行でも合わせる。
    /// 宣言の錠（<c>ExtensionRepository.ChangeSchemaAsync</c> の SemaphoreSlim）は、行の錠（<c>JsonFileStore.TryUpdateAsync</c> の SemaphoreSlim）と別の物で、
    /// 行の錠の中で宣言を待つと錠を入れ子にする事になる（固まり得る）ので、行を書いた後に書く（初回の口の「行が先・宣言が後」と同じ順）。
    /// 書けなくても行は戻さない（ログに残す）
    /// </summary>
    private async Task RenameAsync(ApiClientRecord before, PluginManifest manifest)
    {
        await _book.ForgetRefusalsAsync(manifest.Name, before.ExePath, before.Origin);
        if (manifest.Namespace is not { } ns || RenameSchemaSoftware is not { } rename)
        {
            return;
        }

        try
        {
            await rename(ns, before.Name, manifest.Name);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !_stop.IsCancellationRequested)
        {
            // 窓の列の流れの中で呼ぶので、投げると後の求めが全部 pending のまま残る（WriteManifestSchemaAsync と同じ）
            Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{manifest.Name}」の欄の宣言（名前空間 {ns}）の名前を合わせられなかった（{exception.GetType().Name}）");
        }
    }

    /// <summary>送り直しの manifest の聞き直し1つ（ソフトごとに、まだ窓を出していない物は1つにまとめる。<see cref="MenuEntry"/> と同じ）。</summary>
    private sealed class ManifestEntry(string clientId, PluginManifest manifest, string? exePath)
    {
        public string ClientId { get; } = clientId;

        /// <summary>聞く manifest。窓を出すまでに同じソフトが送り直したら、新しい方に差し替える。</summary>
        public PluginManifest Manifest { get; set; } = manifest;

        /// <summary>送り直しの接続の exe（窓を出す時には接続が閉じて引けないので、受けた時に控える。manifest と一緒に差し替える）。</summary>
        public string? ExePath { get; set; } = exePath;

        public bool Shown { get; set; }
    }

    /// <summary>送り直しの manifest の結果（GET で返す。起動の間だけ）。</summary>
    internal sealed record ManifestState(string State, string? SchemaCode = null);

    private readonly Dictionary<string, ManifestEntry> _manifests = new(StringComparer.Ordinal);

    private readonly Dictionary<string, ManifestState> _manifestStates = new(StringComparer.Ordinal);

    /// <summary>
    /// 比べる（今の行と送られた manifest と、送り直しの接続の exe）。起動は行に控えた起動（引数と exe）と比べる：
    /// 接続の exe が控えと違えば、同じ引数でも窓を出す（違う exe を黙って起動する物にしない）
    /// </summary>
    internal static PluginManifestChange CompareNow(ApiClientRecord row, PluginManifest manifest, string? exePath)
        => PluginManifestUpdates.Compare(
            row, PluginMenus.FromRecords(row.Menu), row.Launch is { } launch ? new PluginManifestLaunch(launch.Args) : null, manifest, exePath, row.Launch?.ExePath);

    /// <summary>
    /// 送り直しで控え直す exe の指紋を、錠の外で取る（数十 MB を読む。錠の中で読むと、その間ほかの書き込みが待つ）。
    /// 取るのは起動を書いた manifest が、起動できる接続から来た時だけ（起動しないソフトの exe は読まない）
    /// </summary>
    private static PluginExeFingerprint? FingerprintFor(PluginManifest manifest, ApiClientRecord? row, string? exePath)
        => manifest.Launch is not null && exePath is not null && PluginLaunches.IsLaunchable(row?.Origin, exePath)
            ? PluginLaunches.FingerprintOf(exePath)
            : null;

    /// <summary>
    /// 聞かずに書く（何も変わらない・減るだけ・欄だけの変更）。錠の中で今の行と比べ直し、聞く変更が入っていたら書かずに <see cref="ManifestWrite.Stale"/>
    /// （呼び手は聞く道へ進む）。行を書けたら、続けて欄の宣言を書く（行が先・宣言が後は初回の口と同じ）。
    /// 起動を許したソフトが同じ場所の exe から送れば、控えた exe の指紋を黙って新しくする（ソフトの更新。トークンを持って動いている exe なので聞かない）
    /// </summary>
    /// <param name="exePath">送り直しの接続の exe（引けなければ null）。</param>
    public async Task<(ManifestWrite Write, string? SchemaCode)> ApplyQuietlyAsync(string clientId, PluginManifest manifest, string? exePath)
    {
        // 指紋は、索引の行が同じ場所の exe を控えている時だけ取る（違う場所なら窓の道で取る）。索引が古くても、錠の中で比べ直す
        var known = _book.ById(clientId);
        var fingerprint = known?.Launch is { } launch && string.Equals(launch.ExePath, exePath, StringComparison.OrdinalIgnoreCase)
            ? FingerprintFor(manifest, known, exePath)
            : null;
        var write = await _book.WriteManifestAsync(clientId, (row, _) =>
        {
            var change = CompareNow(row, manifest, exePath);
            return change.NeedsAsking ? null : PluginManifestUpdates.Apply(row, manifest, change, [], exePath, fingerprint);
        });
        if (write is ManifestWrite.Stale or ManifestWrite.Gone)
        {
            return (write, null);
        }

        lock (_lock)
        {
            // 聞いている途中の前の送り直しは取り下げる（まだ窓を出していなければ。出している窓は人の答えのとおりにする）
            if (_manifests.TryGetValue(clientId, out var waiting) && !waiting.Shown)
            {
                _manifests.Remove(clientId);
            }
        }

        WithdrawOlderMenu(clientId, manifest);
        var code = await WriteManifestSchemaAsync(clientId, manifest);
        lock (_lock)
        {
            _manifestStates[clientId] = new ManifestState(Approved, code);
        }

        return (write, code);
    }

    /// <summary>行を書いた後の欄の宣言。自分の置き場は許可を問わないので、名前空間を名乗った manifest なら書く（初回の口と同じ）。</summary>
    private async Task<string?> WriteManifestSchemaAsync(string clientId, PluginManifest manifest)
    {
        if (manifest is not { Schema: { } schema, Namespace: { } ns } || _book.ById(clientId) is not { } row)
        {
            return null;
        }

        try
        {
            return WriteSchema is { } write ? await write(row.Name, ns, schema) : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !_stop.IsCancellationRequested)
        {
            // 窓の列の流れの中でも呼ばれる。ここで投げると流れが止まり、後の求めが全部 pending のまま残るので、何が起きてもこの求めだけ失敗で答える。
            // ログには名前空間と名前と例外の種類だけ（例外の文に、ソフトが送った欄の表示名などが入り得る）
            Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{row.Name}」の manifest の欄の宣言（名前空間 {ns}）を書けなかった（{exception.GetType().Name}）");
            return "writeFailed";
        }
    }

    /// <summary>
    /// manifest がメニューを書いたら、まだ窓を出していない <c>PUT /v1/plugin/menu</c> の聞き直しを取り下げる
    /// （メニューの口で同じ宣言が来た時と同じ扱い。残すと、後で古い宣言を聞いて許され、manifest の宣言を上書きする）。
    /// menu の無い manifest はメニューに触らないので取り下げない
    /// </summary>
    private void WithdrawOlderMenu(string clientId, PluginManifest manifest)
    {
        if (manifest.Menu is null)
        {
            return;
        }

        bool waiting;
        lock (_lock)
        {
            waiting = _menus.TryGetValue(clientId, out var menu) && !menu.Shown;
        }

        // 毎回の送り直しで知らせを出さないよう、待っている聞き直しがある時だけ取り下げる
        if (waiting)
        {
            WithdrawMenu(clientId);
        }
    }

    /// <summary>
    /// 送り直しの manifest を聞く列に入れる。同じソフトの窓をまだ出していない求めがあれば差し替える。列が溢れていれば false。
    /// 窓を出している最中なら後ろに並べる（人が見ている物と違う物を許させない）
    /// </summary>
    public bool SubmitManifest(string clientId, PluginManifest manifest, string? exePath)
    {
        lock (_lock)
        {
            if (_manifests.TryGetValue(clientId, out var waiting) && !waiting.Shown)
            {
                waiting.Manifest = manifest;
                waiting.ExePath = exePath;
                return true;
            }

            if (_byId.Values.Count(entry => entry.State == Pending) + _menus.Count + _manifests.Count + _confirms >= MaxPending)
            {
                return false;
            }

            var entry = new ManifestEntry(clientId, manifest, exePath);
            _manifests[clientId] = entry;
            _manifestStates[clientId] = new ManifestState(Pending);
            _queue.Writer.TryWrite(entry);
            return true;
        }
    }

    /// <summary>このソフトの送り直しの状態（pending・denied・approved・approvalUnavailable と、欄の宣言を書けなかった code）。送っていなければ approved。</summary>
    public ManifestState ManifestStateOf(string clientId)
    {
        lock (_lock)
        {
            return _manifests.ContainsKey(clientId) ? new ManifestState(Pending) : _manifestStates.GetValueOrDefault(clientId) ?? new ManifestState(Approved);
        }
    }

    /// <summary>
    /// 送り直しの manifest を1つ聞く。窓には変わった所だけを出し、許したら錠の中で窓を出した時の行と照らしてから、行と宣言を書く。
    /// 拒否・閉じた・聞けなかった・窓の間に行が変わったら前の内容のまま（拒否の数え方は許しの窓と同じ）。止まった（API を止める）ときは false
    /// </summary>
    private async Task<bool> AskManifestAsync(ManifestEntry entry)
    {
        PluginManifest manifest;
        string? exePath;
        lock (_lock)
        {
            if (!_manifests.TryGetValue(entry.ClientId, out var latest) || !ReferenceEquals(latest, entry))
            {
                return true;
            }

            entry.Shown = true;
            manifest = entry.Manifest;
            exePath = entry.ExePath;
        }

        var state = new ManifestState(Denied);
        try
        {
            // 列に並んでいる間に取り消された
            if (_book.LoadRow(entry.ClientId) is not { } row)
            {
                return true;
            }

            var change = CompareNow(row, manifest, exePath);
            if (!change.NeedsAsking)
            {
                // 並んでいる間に、聞く所が無くなった（設定で許した・別の送り直しで書いた）。列から外すのは書き終えた後の finally
                // （先に外すと、書けなかった時に状態が pending のまま残る）
                var (write, code) = await ApplyQuietlyAsync(entry.ClientId, manifest, exePath);
                state = write is ManifestWrite.Stale or ManifestWrite.Gone ? new ManifestState(Denied) : new ManifestState(Approved, code);
                return true;
            }

            // 名前空間を変えるなら、窓を出す直前の持ち主を控えて窓に出す（初回の口と同じ）。名前の違うソフトが持つ・同じ名前の別の行が持つ（Moved）なら、
            // 窓を出さずに断る（Moved を許すと、別の行を置き換えることになる。送り直しの口ではしない）
            NamespaceClaimState? claim = null;
            var taken = false;
            var entries = 0;
            if (change.NamespaceChanged && manifest.Namespace is { } ns)
            {
                try
                {
                    claim = _book.ClaimOf(ns, row.Name, row.ExePath, row.Origin);
                    taken = claim.Claim is NamespaceClaim.Held or NamespaceClaim.Moved;
                    entries = claim.Claim == NamespaceClaim.Left ? _book.EntriesOf(ns) : 0;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Core.Diagnostics.AppLog.Error("外から使う API の、名前空間の持ち主を見る", exception);
                    taken = true;
                }
            }

            // 名前を変えるなら、新しい名前で止めている・同じ名前の別の行がある時も窓を出さずに断る（入口と同じ。止めた名前へ、窓を通って化けさせない）
            var renamed = change.NameChanged;
            var blocked = _book.IsBlocked(row.Name, row.ExePath, row.Origin) || (renamed && _book.IsBlocked(manifest.Name, row.ExePath, row.Origin));
            taken |= renamed && _book.NameTaken(row.Id, manifest.Name, row.ExePath, row.Origin);

            // 止め・持ち主の断りを先に言う（入口と同じ順）。その上で窓を出せないなら、人は見ていないので拒否にしない
            // 画面の有無は1回だけ読む（2回読むと、間に閉じた・開いた時に「聞けなかった」と「拒否」を取り違える）
            var approvals = _approvals is { CanAsk: true } open ? open : null;
            if (!blocked && !taken && approvals is null)
            {
                state = new ManifestState(Unavailable);
                Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{row.Name}」の manifest の送り直しを、画面が開いていないので聞けなかった");
                return true;
            }

            // 窓の名前・拒否の数え方は許した時の名前のまま（ほかの送り直しと同じ）。新しい名前は Change に載せて窓に「旧 → 新」で出す
            var info = new ApiClientRequestInfo(
                row.Name, row.ExePath, row.Origin, change.AddedScopes, Replaces: false, _book.RefusalsLeft(row.Name, row.ExePath, row.Origin),
                change.NamespaceChanged ? manifest.Namespace : null, claim, entries, manifest, change, ShownName: row.ShownName);
            ApiClientDecision decision;
            try
            {
                decision = !blocked && !taken && approvals is not null
                    ? await approvals.AskAsync(info, _stop.Token)
                    : ApiClientDecision.Dismissed;
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception exception)
            {
                Core.Diagnostics.AppLog.Error("外から使う API の、manifest の送り直しの許しを聞く", exception);
                decision = ApiClientDecision.Dismissed;
            }

            await RememberAsync(info, decision);
            if (!decision.Approved)
            {
                Core.Diagnostics.AppLog.Note(
                    "外から使う API",
                    $"ソフト「{row.Name}」の manifest の送り直しを{(blocked ? "止めているので断った" : taken ? "名前空間か名前をほかのソフトが使っているので断った" : "許さなかった")}");
                return true;
            }

            // 人が選べるのは増えた種類の中だけ。窓を出した時の行と、名前空間の持ち主・欄の型を錠の中で照らす（違えば書かない：人が見た違いと今の違いがずれている）
            var chosen = change.AddedScopes.Where(scope => decision.Scopes.Contains(scope, StringComparer.Ordinal)).ToList();

            // 許した起動の exe の指紋は、錠の外で取る（数十 MB を読む間、ほかの書き込みを待たせない）
            var fingerprint = FingerprintFor(manifest, row, exePath);
            var written = await _book.WriteManifestAsync(entry.ClientId, (now, claimOf) =>
            {
                if (!PluginManifestUpdates.SameState(now, row))
                {
                    return null;
                }

                if (change.NamespaceChanged && manifest.Namespace is { } target && !Equals(claimOf(target), claim))
                {
                    return null;
                }

                if (manifest is { Schema: { } schema, Namespace: { } at } && _book.SchemaProblem(at, now.Name, schema) is not null)
                {
                    return null;
                }

                return PluginManifestUpdates.Apply(now, manifest, change, chosen, exePath, fingerprint);
            });
            if (written is ManifestWrite.Stale or ManifestWrite.Gone)
            {
                Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{row.Name}」の manifest の送り直しを、窓の間に許しが変わったので書かなかった");
                return true;
            }

            WithdrawOlderMenu(entry.ClientId, manifest);
            if (renamed)
            {
                await RenameAsync(row, manifest);
            }

            state = new ManifestState(Approved, await WriteManifestSchemaAsync(entry.ClientId, manifest));
            Core.Diagnostics.AppLog.Note(
                "外から使う API",
                $"ソフト「{row.Name}」の manifest の送り直しを許した（増えた種類 {change.AddedScopes.Count}・許した {chosen.Count}{(renamed ? $"・名前を「{manifest.Name}」へ" : string.Empty)}）");
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // 控えに書けなくても流れは止めない（止めると後の求めが全部 pending のまま残る）
            Core.Diagnostics.AppLog.Error("外から使う API の、manifest の送り直しを書く", exception);
            return true;
        }
        finally
        {
            lock (_lock)
            {
                if (_manifests.TryGetValue(entry.ClientId, out var latest) && ReferenceEquals(latest, entry))
                {
                    _manifests.Remove(entry.ClientId);
                    _manifestStates[entry.ClientId] = state;
                }
            }
        }
    }

    /// <summary>窓を1つずつ出す流れ。止まるときは今の窓を閉じ、残りは答えずに捨てる（結果を取りに来ても見つからない）。</summary>
    private async Task AskLoopAsync()
    {
        try
        {
            await foreach (var queued in _queue.Reader.ReadAllAsync(_stop.Token))
            {
                bool keepGoing;
                try
                {
                    keepGoing = await HandleQueuedAsync(queued);
                }
                catch (OperationCanceledException) when (_stop.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    // 流れは1本だけで、作り直さない。1件の思わぬ例外で終わると、後の確かめ・許しの求め・メニュー・manifest が
                    // 全部 pending のまま残り、API を止めて起こし直すまで戻らない（壊れた・null の行の
                    // 混ざった api-clients.json で起きた）。その1件だけを終えて、次へ進む
                    Core.Diagnostics.AppLog.Error("外から使う API の、列の1件を聞く", exception);
                    EndQueuedAfterFailure(queued);
                    keepGoing = true;
                }

                if (!keepGoing)
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// 思わぬ例外で聞き終えられなかった1件を終える。許しの求めは「聞けなかった」（人が決めていないので拒否に数えない。ソフトは求め直せる）、
    /// 確かめは「失敗」（何も変えていない）。メニューと manifest は、それぞれの finally が待ちから外す
    /// </summary>
    private void EndQueuedAfterFailure(object queued)
    {
        if (queued is Entry entry)
        {
            lock (_lock)
            {
                if (entry.State == Pending)
                {
                    entry.State = Unavailable;
                    entry.DecidedAt = _clock();
                }
            }

            entry.Decided.TrySetResult();
        }
        else if (queued is ConfirmTicket ticket)
        {
            ConfirmEntry? confirm;
            lock (_lock)
            {
                confirm = _confirmsById.GetValueOrDefault(ticket.Id);
            }

            if (confirm is { State: ConfirmStates.Pending })
            {
                Finish(confirm, ConfirmStates.Failed, "commandFailed", "確認を聞けなかったので、何も変えていません。Chmonos のログを見てください。");
            }
        }
    }

    /// <summary>列の1件を聞く。流れを終える時（API が止まった）は false。</summary>
    private async Task<bool> HandleQueuedAsync(object queued)
    {
        // 項目の宣言の聞き直しも同じ1本の流れで聞く（窓を重ねない・数え方を揃える）
        if (queued is MenuEntry menu)
        {
            if (!await AskMenuAsync(menu))
            {
                return false;
            }

            return true;
        }

        // 元に戻せない書き込みの確かめも同じ1本の流れ（許しの窓の上に確かめの窓を重ねない。ApiConfirms.cs）
        // 列には ID の札だけを積む。取り消した物は控えから外れているので、窓を出さずに読み捨てる
        if (queued is ConfirmTicket ticket)
        {
            ConfirmEntry? confirm;
            lock (_lock)
            {
                _confirmTickets--;
                confirm = _confirmsById.GetValueOrDefault(ticket.Id);
            }

            if (confirm is null)
            {
                return true;
            }

            if (!await AskConfirmAsync(confirm))
            {
                return false;
            }

            return true;
        }

        // 送り直しの manifest も同じ流れ（窓を重ねない・拒否の数え方を揃える）
        if (queued is ManifestEntry manifest)
        {
            if (!await AskManifestAsync(manifest))
            {
                return false;
            }

            return true;
        }

        var entry = (Entry)queued;
        var info = entry.Info;

        // 前の窓の拒否で止まったソフトの求めが列に残っていたら、窓を出さずに断る（拒否の書き込みは前の回で済んでいる）。
        // 窓を出す直前の回数で「あと1回」を言い直す（列に入れた時の数は、前の窓の拒否より古いことがある）
        var blocked = _book.IsBlocked(info.Name, info.ExePath, info.Origin);
        info = info with { RefusalsLeft = _book.RefusalsLeft(info.Name, info.ExePath, info.Origin) };

        // 名前空間の持ち主も窓を出す直前に見直し、窓の知らせはこの控えから作る（列で待つ間に持ち主が変わり得る）。
        // 名前の違うソフトが持つようになっていたら、窓を出さずに断る（入口と同じ。人が決めていないので数えない）
        NamespaceClaimState? claim = null;
        var taken = false;
        if (info.Namespace is { } ns)
        {
            try
            {
                claim = _book.ClaimOf(ns, info.Name, info.ExePath, info.Origin);
                taken = claim.Claim == NamespaceClaim.Held;
                info = info with { Claim = claim, NamespaceEntries = claim.Claim == NamespaceClaim.Left ? _book.EntriesOf(ns) : 0 };
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // 置き場のフォルダをなめる間に消された（設定の「情報を消す」）など。流れを止めると後の求めが全部 pending のまま残るので、
                // この求めだけ窓を出さずに断る（人が決めていないので数えない。ソフトは求め直せば今の状態で聞かれる）
                Core.Diagnostics.AppLog.Error("外から使う API の、名前空間の持ち主を見る", exception);
                taken = true;
            }
        }

        // 窓を出す前の行を控える（答えた後に控えると、答えてすぐの取り消しが答えより先に読まれ、取り消した後の「行なし」を
        // 置き換えてよい行と取り違える）。窓を出している間に取り消されたら、許しても渡さない（人が後でした取り消しを勝たせる）
        // 名前が同じで exe が違う前の行も、窓を出す直前に見て窓に出す（置き換えか別のソフトかを人が選ぶ。どちらかを勝手に決めない）
        var sameName = _book.SameNameRows(info.Name, info.ExePath, info.Origin, claim is { Claim: NamespaceClaim.Moved, Holder: { } holder } ? holder.Id : null);
        info = info with { SameName = [.. sameName.Select(row => new ApiClientSameName(row.Id, row.ShownName, row.ExePath))] };
        lock (_lock)
        {
            entry.ReplacesWhenAsked = _book.SameRow(info.Name, info.ExePath, info.Origin);
            entry.ClaimWhenAsked = claim;
            entry.SameNameWhenAsked = [.. sameName.Select(ApiClientBook.StampOf)];
        }

        // 止め・持ち主の断りを先に言う（入口と同じ順）。その上で窓を出せないなら、人は見ていないので拒否（denied）にしない
        // 画面の有無は1回だけ読む（2回読むと、間に閉じた・開いた時に「聞けなかった」と「拒否」を取り違える）
        var approvals = _approvals is { CanAsk: true } open ? open : null;
        var unavailable = !blocked && !taken && approvals is null;
        ApiClientDecision decision;
        try
        {
            decision = !blocked && !taken && approvals is not null
                ? await approvals.AskAsync(info, _stop.Token)
                : ApiClientDecision.Dismissed;
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception exception)
        {
            Core.Diagnostics.AppLog.Error("外から使う API の許しを聞く", exception);
            decision = ApiClientDecision.Dismissed;
        }

        // 回数を書き終えてから結果を知らせる（先に知らせると、ソフトがすぐ求め直したときに数える前の回数で窓が出る）
        await RememberAsync(info, decision);

        lock (_lock)
        {
            entry.State = decision.Approved ? Approved : unavailable ? Unavailable : Denied;

            // 人が選べるのは求められた物の中だけ（窓が求められていない物を足して返しても、許さない）
            entry.Scopes = decision.Approved
                ? ApiScopes.All.Where(scope => decision.Scopes.Contains(scope) && entry.Info.Scopes.Contains(scope)).ToList()
                : [];
            entry.DecidedAt = _clock();

            // 選べるのは窓に出した行だけ（窓が知らない ID を返しても消さない）
            entry.ReplaceId = decision.Approved && decision.ReplaceId is { } replaceId && info.SameName!.Any(row => row.Id == replaceId) ? replaceId : null;
            if (decision.Approved || decision.Refused)
            {
                ExpireOlder(entry);
            }
        }

        if (!decision.Approved)
        {
            Core.Diagnostics.AppLog.Note(
                "外から使う API",
                unavailable ? $"ソフト「{info.Name}」の求めを、画面が開いていないので聞けなかった"
                    : blocked ? $"ソフト「{info.Name}」の求めを、止めているので断った"
                    : taken ? $"ソフト「{info.Name}」の求めを、名前空間「{info.Namespace}」をほかのソフトが使い始めたので断った"
                    : $"ソフト「{info.Name}」の求めを断った");
        }

        entry.Decided.TrySetResult();
        return true;
    }

    /// <summary>
    /// 拒否を数える・許可で0に戻す。数えるのは人が［拒否］をマウスでクリックしたときだけ（キーで押した・閉じた・API が止まった・聞けなかったは数えない）。
    /// 書けなくても流れは止めない（止めると、後の求めが全部 pending のまま残る）。ログに残す
    /// </summary>
    private async Task RememberAsync(ApiClientRequestInfo info, ApiClientDecision decision)
    {
        try
        {
            if (decision.Approved)
            {
                // 0に戻すのは人が［許可］を押した時（トークンを受け取りに来なくても、人は許している）
                await _book.ForgetRefusalsAsync(info.Name, info.ExePath, info.Origin);
            }
            else if (decision.Refused)
            {
                await _book.RefuseAsync(info.Name, info.ExePath, info.Origin, _clock());
                if (_book.IsBlocked(info.Name, info.ExePath, info.Origin))
                {
                    Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{info.Name}」は拒否が続いたので、次から窓を出さずに断る");
                }
            }
        }
        catch (Exception exception)
        {
            // 書けない以外（読み直しの知らせを受けた側の例外など）も受ける。1つでも抜けると窓の流れが終わり、後の求めが全部 pending のまま残る
            Core.Diagnostics.AppLog.Error("外から使う API の、拒否の回数を書く", exception);
        }
    }

    /// <summary>
    /// 止める（API が止まるとき）。開いている窓は取り消しで閉じる。流れの終わりは待たない：
    /// 止めるのが画面のスレッドから来ると、窓を閉じるのにも画面のスレッドが要り、待つと固まる
    /// </summary>
    public void Stop()
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        _stop.Cancel();
        _queue.Writer.TryComplete();
    }

    /// <summary>流れが終わるまで待つ（試験）。</summary>
    internal Task Completion => _loop;
}

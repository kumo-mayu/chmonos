using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Chmonos.Core.Booth;
using Chmonos.Core.Commands;
using Chmonos.Core.Images;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Chmonos.Api.Tests;

/// <summary>
/// 改変の名前の変更・複製・削除・写真の道と、元に戻せない変更の確かめの窓・信頼（ユーザ判断 2026-12-04・docs/spec/local-api-organize.md）。
/// 命令は本物の <see cref="CommandHandler"/> と改変の作業で通す（BOOTH の口は投げる作り物）。窓は作り物（押したボタンを決めておく）。名前・ID は作り物
/// </summary>
public sealed class ApiModificationWriteTests : IAsyncLifetime
{
    private const string Legacy = "test-token-legacy-mod-0123456789";
    private const string Granted = "test-token-granted-mod-0123456789";
    private const string ReadOnly = "test-token-readonly-mod-0123456789";
    private const string Other = "test-token-other-mod-0123456789";
    private const string AvatarId = "7000001";

    /// <summary>1×1 の PNG（作り物の写真）。</summary>
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    /// <summary>色の違う 1×1 の PNG（同じ写真は2枚にならないので、2枚目に使う）。</summary>
    private static readonly byte[] PngRed = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private readonly Approvals _approvals = new();
    private WebApplication? _app;
    private DataStore _store = null!;
    private HttpClient _client = null!;
    private DateTimeOffset _now = new(2026, 12, 4, 9, 0, 0, TimeSpan.FromHours(9));
    private TaskCompletionSource? _commandGate;
    private readonly TaskCompletionSource _commandStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true, AllowWrites = true });
        JsonStore.Write(_store.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [Client("granted", Granted, ApiScopes.Organize), Client("readonly", ReadOnly, ApiScopes.Edit), Client("other", Other, ApiScopes.Organize)],
        });
        JsonStore.Write(_store.Paths.AvatarRegistryFile, new AvatarRegistry { Entries = [new AvatarRegistryEntry { ItemId = AvatarId, BoothName = "作り物のアバター" }] });
        await _store.Modifications.SaveAsync(new ModificationRecord { Id = "mod-0001", AvatarItemId = AvatarId, Name = "作り物の改変" });
        await _store.Modifications.SaveAsync(new ModificationRecord { Id = "mod-0002", AvatarItemId = AvatarId, Name = "作り物の改変・二" });

        // BOOTH の口は投げる作り物（改変の写真は手元で圧縮するだけで、通信しない）
        var settings = new AppSettings { FetchIntervalMs = 0, SaveImages = false };
        var booth = new BoothClient(new HttpClient(new NoNetwork()), settings, (_, _) => Task.CompletedTask);
        var modifications = new ModificationService(_store, new ImagePipeline(booth, _store.Paths, settings));
        var handler = new CommandHandler(null!, null!, modifications: modifications);
        var hooks = new ApiWriteHooks(
            async (command, token) =>
            {
                // 許した後の実行の途中を止めて見る試験のため、削除の命令の前で止められるようにする
                if (_commandGate is { } gate && command is UiCommand.DeleteModification)
                {
                    _commandStarted.TrySetResult();
                    await gate.Task;
                }

                return await handler.ExecuteAsync(command, cancellationToken: token, origin: CommandOrigin.Api);
            },
            Approvals: _approvals);
        (_app, _, _) = await ApiHost.BuildAsync(new ApiHostOptions(_root, 0, Legacy, [], Clock: () => _now, Watch: false, Store: _store, Writes: hooks));
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{new Uri(_app.Urls.Single()).Port}"), Timeout = TimeSpan.FromSeconds(20) };
        Use(Granted);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static ApiClientRecord Client(string id, string token, params string[] scopes) => new()
    {
        Id = id, Name = "作り物の道具" + id, TokenHash = ApiClientBook.HashOf(token), Scopes = scopes, GrantedAt = DateTimeOffset.UnixEpoch,
    };

    private void Use(string token) => _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> BodyOf(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    private static async Task<string?> CodeOf(HttpResponseMessage response) => (await BodyOf(response)).GetProperty("code").GetString();

    private Task<HttpResponseMessage> DeleteAsync(params string[] ids)
        => _client.PostAsync("/v1/modifications/delete", Json(JsonSerializer.Serialize(new { ids })));

    /// <summary>窓を待たせずに 202 で受け付けたのを確かめ、確かめの ID を返す。</summary>
    private static async Task<string> AcceptedIdAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await BodyOf(response);
        Assert.Equal("pending", body.GetProperty("state").GetString());
        var id = body.GetProperty("confirmId").GetString()!;
        Assert.Equal($"/v1/confirms/{id}", response.Headers.Location?.OriginalString);
        return id;
    }

    /// <summary>終わるまで待って結果を読む（API の wait で待つので、試験は時間を数えない）。</summary>
    private async Task<JsonElement> ResultAsync(string id)
    {
        var response = await _client.GetAsync($"/v1/confirms/{id}?wait=15");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await BodyOf(response);
    }

    private static void AssertFinished(JsonElement result, string state, string? code)
    {
        Assert.Equal(state, result.GetProperty("state").GetString());
        Assert.Equal(code, result.GetProperty("code").GetString());
    }

    [Fact]
    public async Task 名前の変更は_書いて改変を返し_同じアバターの同じ名前は409()
    {
        var response = await _client.PutAsync("/v1/modifications/mod-0001/name", Json("""{"name":"作り物の改変・新"}"""));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("作り物の改変・新", (await BodyOf(response)).GetProperty("name").GetString());
        Assert.Equal("作り物の改変・新", (await _store.Modifications.LoadAsync("mod-0001"))!.Name);

        var taken = await _client.PutAsync("/v1/modifications/mod-0001/name", Json("""{"name":"作り物の改変・二"}"""));
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Empty(_approvals.Asked);
    }

    [Fact]
    public async Task 複製は_201で新しい改変を返し_窓を出さない()
    {
        var response = await _client.PostAsync("/v1/modifications/mod-0001/duplicate", Json("""{"name":"作り物の改変・写し"}"""));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await BodyOf(response)).GetProperty("id").GetString()!;
        Assert.Equal("作り物の改変・写し", (await _store.Modifications.LoadAsync(id))!.Name);
        Assert.Equal($"/v1/modifications/{id}", response.Headers.Location?.OriginalString);
        Assert.Empty(_approvals.Asked);
    }

    [Fact]
    public async Task 種類を許していないソフトは_削除も名前の変更も403で_窓を出さない()
    {
        Use(ReadOnly);
        var deleted = await DeleteAsync("mod-0001");
        Assert.Equal(HttpStatusCode.Forbidden, deleted.StatusCode);
        Assert.Equal("scopeNotGranted", await CodeOf(deleted));
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.PutAsync("/v1/modifications/mod-0001/name", Json("""{"name":"別"}"""))).StatusCode);
        Assert.Empty(_approvals.Asked);
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0001"));
    }

    [Fact]
    public async Task 削除は_202で受け付け_まとめて1回だけ窓で聞き_許したら全部消して問い合わせにdoneを返す()
    {
        _approvals.Next = new ApiConfirmDecision(true);
        var id = await AcceptedIdAsync(await DeleteAsync("mod-0001", "mod-0002"));
        var result = await ResultAsync(id);
        AssertFinished(result, "done", null);
        Assert.Equal(2, result.GetProperty("count").GetInt32());
        Assert.False(result.GetProperty("trusted").GetBoolean());

        var asked = Assert.Single(_approvals.Asked);
        Assert.Equal(2, asked.Lines.Count);
        Assert.True(asked.CanTrust);
        Assert.Contains("作り物の改変", asked.Lines[0]);
        Assert.Null(await _store.Modifications.LoadAsync("mod-0001"));
        Assert.Null(await _store.Modifications.LoadAsync("mod-0002"));

        // 消したファイルを写しの読み直しに入れている（入れないと直後の GET が消した改変を返す）
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/v1/modifications/mod-0001")).StatusCode);
    }

    [Fact]
    public async Task 窓の間に対象が消えたら_許してもchangedWhileConfirmingでどれも消さない()
    {
        _approvals.Next = new ApiConfirmDecision(true);
        _approvals.WhileShown = () => _store.Modifications.DeleteAsync("mod-0002");
        var id = await AcceptedIdAsync(await DeleteAsync("mod-0001", "mod-0002"));
        AssertFinished(await ResultAsync(id), "changedWhileConfirming", "changedWhileConfirming");
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0001"));
    }

    [Fact]
    public async Task api_jsonのトークンは_改変は書けても_タグの整理と保存した検索は書けない()
    {
        // 許可を5つにまとめても、古い1本で書ける道は v1.2.0 と同じに保つ（改変は organize に入ったが、タグの整理・保存した検索は 2026-12-04 からの道）
        Use(Legacy);
        foreach (var (method, path) in new[] { (HttpMethod.Put, "/v1/user-tags/order"), (HttpMethod.Put, "/v1/saved-searches/name") })
        {
            var refused = await _client.SendAsync(new HttpRequestMessage(method, path) { Content = new StringContent("{}", Encoding.UTF8, "application/json") });
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("scopeNotGranted", (await BodyOf(refused)).GetProperty("code").GetString());
        }

        // /v1/clients/me は許可の名前で答える（一部の道は上のとおり断る。docs/spec/api-clients.md）
        var me = await BodyOf(await _client.GetAsync("/v1/clients/me"));
        Assert.Contains(ApiScopes.Organize, me.GetProperty("scopes").EnumerateArray().Select(scope => scope.GetString()));
    }

    [Fact]
    public async Task 削除は_窓でキャンセルされたらdeniedで何も消さない()
    {
        _approvals.Next = ApiConfirmDecision.Dismissed;
        var id = await AcceptedIdAsync(await DeleteAsync("mod-0001", "mod-0002"));
        AssertFinished(await ResultAsync(id), "denied", "confirmationDenied");
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0001"));
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0002"));
    }

    [Fact]
    public async Task 削除は_画面が無ければ503で窓を出さずに何も消さない()
    {
        _approvals.CanAsk = false;
        var response = await DeleteAsync("mod-0001");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("approvalUnavailable", await CodeOf(response));
        Assert.Empty(_approvals.Asked);
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0001"));
    }

    [Fact]
    public async Task 無い改変が混じれば_窓を出さずに404で何も消さない()
    {
        var response = await DeleteAsync("mod-0001", "mod-0999");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(_approvals.Asked);
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0001"));
    }

    [Fact]
    public async Task 信頼して実行したソフトは_次から窓を出さず_信頼を外すとまた聞く()
    {
        _approvals.Next = new ApiConfirmDecision(true, Trust: true);
        var first = await ResultAsync(await AcceptedIdAsync(await DeleteAsync("mod-0001")));
        AssertFinished(first, "done", null);
        Assert.True(first.GetProperty("trusted").GetBoolean());
        Assert.Single(_approvals.Asked);
        Assert.True(_store.ApiClients.Load().Clients.Single(client => client.Id == "granted").Trusted);

        // 信頼したので、窓の答えが「キャンセル」でも聞かずに、その場で行って 204（202 にしない）
        _approvals.Next = ApiConfirmDecision.Dismissed;
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync("mod-0002")).StatusCode);
        Assert.Single(_approvals.Asked);

        // 設定の「確認を戻す」と同じ書き方で外す。見張りを止めているので索引は古いまま：ファイルの行で読まないと、ここで窓を出さずに消す
        await _store.Modifications.SaveAsync(new ModificationRecord { Id = "mod-0003", AvatarItemId = AvatarId, Name = "作り物の改変・三" });
        await _store.ApiClients.UpdateAsync(list => list with
        {
            Clients = list.Clients.Select(client => client.Id == "granted" ? client with { Trusted = false } : client).ToList(),
        });
        AssertFinished(await ResultAsync(await AcceptedIdAsync(await DeleteAsync("mod-0003"))), "denied", "confirmationDenied");
        Assert.Equal(2, _approvals.Asked.Count);
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0003"));
    }

    [Fact]
    public async Task api_jsonのトークンは_信頼のボタンを出さずに聞く()
    {
        Use(Legacy);
        _approvals.Next = new ApiConfirmDecision(true, Trust: true);
        AssertFinished(await ResultAsync(await AcceptedIdAsync(await DeleteAsync("mod-0001"))), "done", null);
        Assert.False(Assert.Single(_approvals.Asked).CanTrust);
        Assert.All(_store.ApiClients.Load().Clients, client => Assert.False(client.Trusted));
    }

    [Fact]
    public async Task 写真は_本文で足し_動かし_外すときだけ窓で聞く()
    {
        Assert.Equal(HttpStatusCode.InternalServerError, (await _client.PostAsync("/v1/modifications/mod-0001/images", new ByteArrayContent([1, 2, 3]))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsync("/v1/modifications/mod-0001/images", new ByteArrayContent(Png))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsync("/v1/modifications/mod-0001/images", new ByteArrayContent(PngRed))).StatusCode);
        var images = (await _store.Modifications.LoadAsync("mod-0001"))!.Images.Select(image => image.FileName).ToList();
        Assert.Equal(2, images.Count);

        var moved = await _client.PostAsync("/v1/modifications/mod-0001/images/move", Json(JsonSerializer.Serialize(new { name = images[1], delta = -1 })));
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal([images[1], images[0]], (await _store.Modifications.LoadAsync("mod-0001"))!.Images.Select(image => image.FileName));
        Assert.Empty(_approvals.Asked);

        _approvals.Next = new ApiConfirmDecision(true);
        var removed = await _client.PostAsync("/v1/modifications/mod-0001/images/remove", Json(JsonSerializer.Serialize(new { names = images })));
        AssertFinished(await ResultAsync(await AcceptedIdAsync(removed)), "done", null);
        Assert.Equal(2, Assert.Single(_approvals.Asked).Lines.Count);
        Assert.Empty((await _store.Modifications.LoadAsync("mod-0001"))!.Images);
    }

    private Task WindowShownAsync() => _approvals.Shown.WaitAsync(TimeSpan.FromSeconds(10)).ContinueWith(shown => Assert.True(shown.Result, "窓が出ませんでした"));

    private Task<HttpResponseMessage> CancelAsync(string id) => _client.PostAsync($"/v1/confirms/{id}/cancel", null);

    [Fact]
    public async Task 窓を出す番に画面が閉じていたら_approvalUnavailableで何も消さない()
    {
        _approvals.Hold = new TaskCompletionSource();
        _approvals.Next = new ApiConfirmDecision(true);
        var first = await AcceptedIdAsync(await DeleteAsync("mod-0001"));
        await WindowShownAsync();
        var second = await AcceptedIdAsync(await DeleteAsync("mod-0002"));

        _approvals.CanAsk = false;
        _approvals.Hold.SetResult();
        AssertFinished(await ResultAsync(first), "done", null);
        AssertFinished(await ResultAsync(second), "approvalUnavailable", "approvalUnavailable");
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0002"));
        Assert.Single(_approvals.Asked);
    }

    [Fact]
    public async Task ほかのソフトの確かめは_読めず取り消せず_404で在るかも言わない()
    {
        _approvals.Hold = new TaskCompletionSource();
        _approvals.Next = new ApiConfirmDecision(true);
        var id = await AcceptedIdAsync(await DeleteAsync("mod-0001"));
        await WindowShownAsync();

        foreach (var other in new[] { Other, Legacy })
        {
            Use(other);
            var read = await _client.GetAsync($"/v1/confirms/{id}");
            Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
            Assert.Equal("confirmNotFound", await CodeOf(read));
            Assert.Equal(HttpStatusCode.NotFound, (await CancelAsync(id)).StatusCode);
        }

        // 知らない ID と同じ答え
        Assert.Equal("confirmNotFound", await CodeOf(await _client.GetAsync("/v1/confirms/0123456789abcdef0123456789abcdef")));

        Use(Granted);
        _approvals.Hold.SetResult();
        AssertFinished(await ResultAsync(id), "done", null);
    }

    [Fact]
    public async Task 取り消すと_窓を閉じて何も消さず_控えもすぐ捨てて_列の数から外す()
    {
        _approvals.Hold = new TaskCompletionSource();
        _approvals.Next = new ApiConfirmDecision(true);
        var id = await AcceptedIdAsync(await DeleteAsync("mod-0001"));
        await WindowShownAsync();
        var window = _approvals.LastToken;
        _approvals.PressAnyway = true;

        // 列の上限（許しの求めと合わせて8）まで溜める
        var queued = new List<string>();
        for (var i = 0; i < 7; i++)
        {
            queued.Add(await AcceptedIdAsync(await DeleteAsync("mod-0002")));
        }

        Assert.Equal((HttpStatusCode)429, (await DeleteAsync("mod-0002")).StatusCode);

        var cancelled = await CancelAsync(id);
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        Assert.Equal("cancelled", (await BodyOf(cancelled)).GetProperty("state").GetString());
        Assert.True(window.IsCancellationRequested);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/v1/confirms/{id}")).StatusCode);

        // 取り消した分は列の数から外れる（外さないと、送っては取り消すだけで列が詰まる）
        queued.Add(await AcceptedIdAsync(await DeleteAsync("mod-0002")));

        // 列で待っている物・次に出した窓も、取り消せば行わない
        foreach (var waiting in queued)
        {
            Assert.Equal(HttpStatusCode.OK, (await CancelAsync(waiting)).StatusCode);
        }

        _approvals.Hold = null;
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0001"));
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0002"));

        // 列は詰まらずに次を聞く
        AssertFinished(await ResultAsync(await AcceptedIdAsync(await DeleteAsync("mod-0002"))), "done", null);
        Assert.Null(await _store.Modifications.LoadAsync("mod-0002"));
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0001"));
    }

    [Fact]
    public async Task 先頭の窓を開いたまま送っては取り消しても_列は上限で止まり_取り消した物の中身を手放し_窓を閉じれば残りが流れる()
    {
        // Codex の点検 2026-12-06 の3件目：取り消した物が列に残り、行う事を掴んだまま限りなく伸びた
        var requests = _app!.Services.GetRequiredService<ApiClientRequests>();
        _approvals.Hold = new TaskCompletionSource();
        var head = await AcceptedIdAsync(await DeleteAsync("mod-0001"));
        await WindowShownAsync();

        // 取り消さずに残す1件（窓を閉じた後に、これだけが窓に出て行われる）
        var ran = false;
        var kept = requests.RequestConfirm(ApiCallerInfo.Legacy, ApiScopes.Organize, "残す", ["行"], () => Task.CompletedTask, () =>
        {
            ran = true;
            return Task.FromResult<string?>(null);
        })!;

        // 送っては取り消す。生きている数は 2 のままなので、列の長さの上限だけが止める
        var released = new List<WeakReference>();
        var refused = false;
        for (var i = 0; i < ApiClientRequests.MaxQueuedConfirms * 2 && !refused; i++)
        {
            refused = SendAndCancel(requests, released);
        }

        Assert.True(refused, "列の長さの上限で断りませんでした");
        Assert.Equal(ApiClientRequests.MaxQueuedConfirms - 1, released.Count);
        Assert.Equal((HttpStatusCode)429, (await DeleteAsync("mod-0002")).StatusCode);

        // 取り消した物の行う事は、列に札が残っていても掴まれていない
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.All(released, weak => Assert.False(weak.IsAlive, "取り消した物の行う事が手放されていません"));

        // 窓を閉じる（先頭を取り消す）と、取り消した札は窓を出さずに読み捨て、残した1件だけを聞く
        _approvals.Hold = null;
        _approvals.Next = new ApiConfirmDecision(true);
        Assert.Equal(HttpStatusCode.OK, (await CancelAsync(head)).StatusCode);
        Use(Legacy);
        AssertFinished(await ResultAsync(kept.ConfirmId), "done", null);
        Assert.True(ran);
        Assert.Equal(["残す"], _approvals.Asked.Skip(1).Select(asked => asked.Heading));

        // 列は空いて、次を受け付けて行う
        Use(Granted);
        AssertFinished(await ResultAsync(await AcceptedIdAsync(await DeleteAsync("mod-0002"))), "done", null);
        Assert.Null(await _store.Modifications.LoadAsync("mod-0002"));
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0001"));
    }

    [Fact]
    public async Task 列で待つ間に許しの記録が読めなくなっても_その確かめだけを失敗で終え_列は止まらない()
    {
        // Codex の点検 2026-12-06 の5件目：番が来た時の許しの読み直しの例外で、ただ1本の列の流れが終わっていた
        Use(Granted);
        _approvals.Hold = new TaskCompletionSource();
        var head = await AcceptedIdAsync(await DeleteAsync("mod-0001"));
        await WindowShownAsync();
        var waiting = await AcceptedIdAsync(await DeleteAsync("mod-0002"));

        // 手で書き換えて壊した形
        var good = File.ReadAllText(_store.Paths.ApiClientsFile);
        File.WriteAllText(_store.Paths.ApiClientsFile, "{ 壊れた");
        _approvals.Hold = null;
        _approvals.Next = new ApiConfirmDecision(true);
        var requests = _app!.Services.GetRequiredService<ApiClientRequests>();
        var granted = new ApiCallerInfo(Client("granted", Granted, ApiScopes.Organize));
        Assert.NotNull(requests.CancelConfirm(head, granted));

        // 記録が壊れたままの間に番が来て終わる（HTTP は鍵の確かめで記録を読むので、列の部品へ直に聞く）
        var ended = await requests.FindConfirmAsync(waiting, granted, TimeSpan.FromSeconds(15), CancellationToken.None);
        Assert.Equal("failed", ended?.State);
        Assert.Equal("commandFailed", ended?.Code);
        File.WriteAllText(_store.Paths.ApiClientsFile, good);
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0002"));

        // 記録を戻せば、次の確かめは窓に出て行われる（列の流れが生きている）
        AssertFinished(await ResultAsync(await AcceptedIdAsync(await DeleteAsync("mod-0002"))), "done", null);
        Assert.Null(await _store.Modifications.LoadAsync("mod-0002"));
    }

    /// <summary>
    /// 重い中身を掴む確かめを1つ送ってすぐ取り消す。断られたら true。
    /// 中身を作るのを別の関数にして、試験の関数の中の変数が掴み続けないようにする（弱い参照で手放したかを見るため）
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static bool SendAndCancel(ApiClientRequests requests, List<WeakReference> released)
    {
        var payload = new byte[1024];
        ApiConfirmedWork work = () => Task.FromResult<string?>(payload.Length.ToString());
        try
        {
            var status = requests.RequestConfirm(ApiCallerInfo.Legacy, ApiScopes.Organize, "取り消す", ["行"], () => Task.CompletedTask, work)!;
            Assert.NotNull(requests.CancelConfirm(status.ConfirmId, ApiCallerInfo.Legacy));
        }
        catch (Chmonos.Query.QueryException problem) when (problem.Status == 429)
        {
            return true;
        }

        released.Add(new WeakReference(payload));
        return false;
    }

    [Fact]
    public async Task 人が許した後は_取り消しが409で効かず_最後まで全部消す()
    {
        _commandGate = new TaskCompletionSource();
        _approvals.Next = new ApiConfirmDecision(true);
        var id = await AcceptedIdAsync(await DeleteAsync("mod-0001", "mod-0002"));
        await _commandStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var cancel = await CancelAsync(id);
        Assert.Equal(HttpStatusCode.Conflict, cancel.StatusCode);
        Assert.Equal("confirmEnded", await CodeOf(cancel));
        Assert.Equal("running", (await BodyOf(await _client.GetAsync($"/v1/confirms/{id}"))).GetProperty("state").GetString());

        _commandGate.SetResult();
        AssertFinished(await ResultAsync(id), "done", null);
        Assert.Null(await _store.Modifications.LoadAsync("mod-0001"));
        Assert.Null(await _store.Modifications.LoadAsync("mod-0002"));
    }

    [Fact]
    public async Task 終わった確かめは_10分だけ覚えて捨てる()
    {
        _approvals.Next = new ApiConfirmDecision(true);
        var id = await AcceptedIdAsync(await DeleteAsync("mod-0001"));
        AssertFinished(await ResultAsync(id), "done", null);

        _now += TimeSpan.FromMinutes(9);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/v1/confirms/{id}")).StatusCode);
        _now += TimeSpan.FromMinutes(2);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/v1/confirms/{id}")).StatusCode);
    }

    [Fact]
    public async Task 列で待つ間に対象が消えたら_窓を出さずにchangedWhileConfirmingで終わる()
    {
        _approvals.Hold = new TaskCompletionSource();
        _approvals.Next = new ApiConfirmDecision(true);
        var first = await AcceptedIdAsync(await DeleteAsync("mod-0001"));
        await WindowShownAsync();
        var second = await AcceptedIdAsync(await DeleteAsync("mod-0002"));

        await _store.Modifications.DeleteAsync("mod-0002");
        _approvals.Hold.SetResult();
        AssertFinished(await ResultAsync(first), "done", null);
        AssertFinished(await ResultAsync(second), "changedWhileConfirming", "changedWhileConfirming");

        // もう無い改変を並べた窓を出していない
        Assert.Single(_approvals.Asked);
    }

    [Fact]
    public async Task 列で待つ間に種類を外されたら_窓を出さずにscopeNotGrantedで終わる()
    {
        _approvals.Hold = new TaskCompletionSource();
        _approvals.Next = new ApiConfirmDecision(true);
        var first = await AcceptedIdAsync(await DeleteAsync("mod-0001"));
        await WindowShownAsync();
        var second = await AcceptedIdAsync(await DeleteAsync("mod-0002"));

        await _store.ApiClients.UpdateAsync(list => list with
        {
            Clients = list.Clients.Select(client => client.Id == "granted" ? client with { Scopes = [] } : client).ToList(),
        });
        _approvals.Hold.SetResult();
        AssertFinished(await ResultAsync(first), "done", null);
        AssertFinished(await ResultAsync(second), "failed", "scopeNotGranted");
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0002"));
        Assert.Single(_approvals.Asked);
    }

    /// <summary>作り物の窓：押すボタンを決めておき、聞かれた物を控える。</summary>
    private sealed class Approvals : IApiClientApprovals
    {
        public bool CanAsk { get; set; } = true;

        public ApiConfirmDecision Next { get; set; } = ApiConfirmDecision.Dismissed;

        public List<ApiConfirmRequestInfo> Asked { get; } = [];

        public Task<ApiClientDecision> AskAsync(ApiClientRequestInfo request, CancellationToken cancellationToken)
            => Task.FromResult(ApiClientDecision.Dismissed);

        /// <summary>窓を出している間に起きる事（人が見ている間に別の所で改変が消えた、など）。</summary>
        public Func<Task>? WhileShown { get; set; }

        /// <summary>窓を出したまま人が答えないでいる（解くまで答えを返さない）。</summary>
        public TaskCompletionSource? Hold { get; set; }

        /// <summary>取り消しで窓を閉じられても、押すボタン（<see cref="Next"/>）を返す（取り消しと人の答えが重なった時）。</summary>
        public bool PressAnyway { get; set; }

        /// <summary>窓を出すたびに1つ増える（試験が窓の出たのを待つ）。</summary>
        public SemaphoreSlim Shown { get; } = new(0);

        /// <summary>最後に出した窓の取り消し（ソフトが取り消したら窓を閉じる）。</summary>
        public CancellationToken LastToken { get; private set; }

        public async Task<ApiConfirmDecision> AskConfirmAsync(ApiConfirmRequestInfo request, CancellationToken cancellationToken)
        {
            lock (Asked)
            {
                Asked.Add(request);
                LastToken = cancellationToken;
            }

            Shown.Release();
            if (Hold is { } hold)
            {
                try
                {
                    await hold.Task.WaitAsync(cancellationToken);
                }
                catch (OperationCanceledException) when (PressAnyway)
                {
                    // 窓が閉じられるのと同じ時に人が［実行］を押した
                }
            }

            if (WhileShown is { } during)
            {
                await during();
            }

            return Next;
        }
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new InvalidOperationException("BOOTH へ問い合わせてはいけません。");
    }
}

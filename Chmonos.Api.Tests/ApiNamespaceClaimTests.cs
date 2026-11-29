using System.Net;
using System.Text;
using System.Text.Json;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// 許しを取り消した後の名前空間（docs/spec/local-api-extensions.md「許しを取り消した後の名前空間」）：値が残る名前空間は、
/// 前の持ち主と同じソフト（オリジンか exe）でなければ 409 で断る。止めているソフトには先に 403。
/// 取り消しは設定の画面と同じ命令の口（本物の <see cref="CommandHandler"/>）を通す。名前・パス・名前空間は作り物
/// </summary>
public sealed class ApiNamespaceClaimTests : IAsyncLifetime
{
    private const string LegacyToken = "test-token-ns-claim-0123456789";
    private const string Ns = "outfit-checker";
    private const string ExeA = @"C:\作り物\道具\Tool.exe";
    private const string ExeB = @"C:\作り物\別の道具\Other.exe";
    private const string Page = "http://localhost:5173";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private readonly Approvals _approvals = new();
    private readonly Owners _owners = new();
    private WebApplication? _app;
    private ApiState _state = null!;
    private DataStore _store = null!;
    private CommandHandler _handler = null!;
    private HttpClient _client = null!;
    private DateTimeOffset _now = new(2026, 11, 29, 9, 0, 0, TimeSpan.FromHours(9));

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true, AllowedOrigins = [Page] });
        _handler = new CommandHandler(null!, null!) { ApiClients = _store.ApiClients, Extensions = _store.Extensions };
        var writes = new ApiWriteHooks((command, token) => _handler.ExecuteAsync(command, cancellationToken: token), Approvals: _approvals);
        (_app, _state, _) = await ApiHost.BuildAsync(new ApiHostOptions(
            _root, 0, LegacyToken, [Page], Clock: () => _now, Watch: false, Store: _store, Writes: writes, Owners: _owners));
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{new Uri(_app.Urls.Single()).Port}") };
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

    private Task<HttpResponseMessage> RequestAsync(string name, string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/clients/request")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { name, scopes = new[] { ApiScopes.Extensions }, @namespace = Ns }), Encoding.UTF8, "application/json"),
        };
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return _client.SendAsync(request);
    }

    private static async Task<string?> CodeOf(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString();

    private async Task<HttpResponseMessage> ResultAsync(string requestId)
        => await _client.PostAsync("/v1/clients/request/result",
            new StringContent(JsonSerializer.Serialize(new { requestId, wait = 5 }), Encoding.UTF8, "application/json"));

    /// <summary>名前空間を名乗って許され、トークンを受け取り、値を1つ書いた（を控えとファイルで作る）後に、設定の画面と同じ命令で取り消す。</summary>
    private async Task GrantWriteAndRevokeAsync(string name, string? exe, string? origin = null)
    {
        _owners.Path = exe;
        var response = await RequestAsync(name, origin);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var requestId = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("requestId").GetString()!;
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, [ApiScopes.Extensions]));
        Assert.Equal(HttpStatusCode.OK, (await ResultAsync(requestId)).StatusCode);
        WriteValue();

        _now = _now.AddHours(1);
        await _handler.ExecuteAsync(new UiCommand.ChangeApiClients(list => list with { Clients = [] }));
        _state.Clients.Reload();
    }

    /// <summary>名前空間の全体の値を1つ置く（値の中身は照らす所で読まない）。</summary>
    private void WriteValue()
    {
        Directory.CreateDirectory(_store.Extensions.NamespaceDir(Ns));
        File.WriteAllText(Path.Combine(_store.Extensions.NamespaceDir(Ns), "global.json"), """{ "version": 1, "values": { "size": 1 } }""");
    }

    [Fact]
    public async Task 取り消した後に値が残る名前空間を_別のexeのソフトが名乗ると409()
    {
        await GrantWriteAndRevokeAsync("作り物の道具", ExeA);

        _owners.Path = ExeB;
        var response = await RequestAsync("作り物の道具");

        Assert.Equal((HttpStatusCode.Conflict, "namespaceTaken"), (response.StatusCode, await CodeOf(response)));
        Assert.Equal(0, _approvals.Pending);
    }

    [Fact]
    public async Task 許しのある別のソフトが持つ名前空間は_大文字で名乗っても409_exeの場所が変わった同じ名前のソフトも今は409()
    {
        _owners.Path = ExeA;
        var response = await RequestAsync("作り物の道具");
        var requestId = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("requestId").GetString()!;
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, [ApiScopes.Extensions]));
        Assert.Equal(HttpStatusCode.OK, (await ResultAsync(requestId)).StatusCode);

        _owners.Path = ExeB;
        var other = await _client.PostAsync("/v1/clients/request", new StringContent(
            """{ "name": "別の作り物", "scopes": ["extensions"], "namespace": "Outfit-Checker" }""", Encoding.UTF8, "application/json"));
        Assert.Equal((HttpStatusCode.Conflict, "namespaceTaken"), (other.StatusCode, await CodeOf(other)));

        // [仮] 入れ直して場所が変わった同じソフト：知らせる窓を作るまでは断る
        var moved = await RequestAsync("作り物の道具");
        Assert.Equal((HttpStatusCode.Conflict, "namespaceTaken"), (moved.StatusCode, await CodeOf(moved)));

        // 同じソフト（名前・exe が同じ）の求め直しは通る
        _owners.Path = ExeA;
        Assert.Equal(HttpStatusCode.Accepted, (await RequestAsync("作り物の道具")).StatusCode);
    }

    [Fact]
    public async Task 取り消した後でも_前の持ち主と同じexeなら名前が違っても名乗れる()
    {
        await GrantWriteAndRevokeAsync("作り物の道具", ExeA);

        _owners.Path = ExeA.ToUpperInvariant();
        var response = await RequestAsync("作り物の道具 2");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(Ns, (await _approvals.NextAsync()).Info.Namespace);
    }

    [Fact]
    public async Task exeが引けなかったソフトどうしは同じとみなさず409()
    {
        await GrantWriteAndRevokeAsync("作り物の道具", exe: null);

        _owners.Path = null;
        var response = await RequestAsync("作り物の道具");

        Assert.Equal((HttpStatusCode.Conflict, "namespaceTaken"), (response.StatusCode, await CodeOf(response)));
    }

    [Fact]
    public async Task ブラウザからはオリジンで照らし_同じオリジンなら通り_オリジンの無いソフトは409()
    {
        await GrantWriteAndRevokeAsync("作り物のページ", @"C:\作り物\Browser.exe", Page);

        _owners.Path = ExeA;
        var plain = await RequestAsync("作り物のページ");
        Assert.Equal((HttpStatusCode.Conflict, "namespaceTaken"), (plain.StatusCode, await CodeOf(plain)));

        // ブラウザを入れ直して exe が変わっても、同じオリジンなら同じページ
        _owners.Path = @"C:\作り物\新しいBrowser.exe";
        Assert.Equal(HttpStatusCode.Accepted, (await RequestAsync("作り物のページ", Page)).StatusCode);
    }

    [Fact]
    public async Task 持ち主の記録が無く値が残る名前空間は_誰が名乗っても409()
    {
        // 別の PC から戻した保存先（api-clients.json は書き出しに入らないので、値だけが来る）
        WriteValue();

        _owners.Path = ExeA;
        var response = await RequestAsync("作り物の道具");

        Assert.Equal((HttpStatusCode.Conflict, "namespaceTaken"), (response.StatusCode, await CodeOf(response)));
        Assert.Contains("残った情報を消して", JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task 情報を消して宣言だけになった名前空間は_別のソフトでも名乗れる()
    {
        await GrantWriteAndRevokeAsync("作り物の道具", ExeA);
        File.WriteAllText(_store.Extensions.SchemaPath(Ns), """{ "version": 1, "label": "作り物", "software": "作り物の道具", "fields": [] }""");
        await _handler.ExecuteAsync(new UiCommand.DeleteExtensionNamespaceValues(Ns));

        _owners.Path = ExeB;
        var response = await RequestAsync("別の作り物");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task 止めているソフトには_名前空間が取られていても先に403で答える()
    {
        await GrantWriteAndRevokeAsync("作り物の道具", ExeA);
        await _store.ApiClients.UpdateAsync(list => list with
        {
            Refusals = [new ApiClientRefusal { Name = "別の作り物", ExePath = ExeB, Count = 3, LastRefusedAt = _now, BlockedAt = _now }],
        });
        _state.Clients.Reload();

        _owners.Path = ExeB;
        var response = await RequestAsync("別の作り物");

        Assert.Equal((HttpStatusCode.Forbidden, "requestBlocked"), (response.StatusCode, await CodeOf(response)));
    }

    [Fact]
    public async Task 窓を出している間に別のソフトの値が残る名前空間になったら_許しを渡さない()
    {
        _owners.Path = ExeB;
        var response = await RequestAsync("別の作り物");
        var requestId = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("requestId").GetString()!;
        var asked = await _approvals.NextAsync();

        // 窓を出している間に、別のソフトが許されて値を書き、取り消された
        await _store.ApiClients.UpdateAsync(list => list with
        {
            NamespaceOwners = [new ApiNamespaceOwner { Namespace = Ns, Name = "作り物の道具", ExePath = ExeA, GrantedAt = _now, ReleasedAt = _now }],
        });
        WriteValue();
        _state.Clients.Reload();
        asked.Answer(new ApiClientDecision(true, [ApiScopes.Extensions]));

        Assert.Equal(HttpStatusCode.NotFound, (await ResultAsync(requestId)).StatusCode);
        Assert.Empty(_store.ApiClients.Load().Clients);
    }

    /// <summary>作り物の exe を引く口（試験が途中で変える）。</summary>
    private sealed class Owners : IConnectionOwners
    {
        public string? Path { get; set; }

        public string? ExePathOf(int serverPort, int clientPort) => Path;
    }

    /// <summary>作り物の聞く口：聞かれた物を並べ、試験が答えるまで待つ。</summary>
    private sealed class Approvals : IApiClientApprovals
    {
        private readonly System.Threading.Channels.Channel<Asked> _asked = System.Threading.Channels.Channel.CreateUnbounded<Asked>();

        public bool CanAsk => true;

        public int Pending => _asked.Reader.Count;

        public async Task<ApiClientDecision> AskAsync(ApiClientRequestInfo request, CancellationToken cancellationToken)
        {
            var asked = new Asked(request);
            await _asked.Writer.WriteAsync(asked, cancellationToken);
            return await asked.Decision.Task.WaitAsync(cancellationToken);
        }

        public async Task<Asked> NextAsync() => await _asked.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class Asked(ApiClientRequestInfo info)
    {
        public ApiClientRequestInfo Info { get; } = info;

        public TaskCompletionSource<ApiClientDecision> Decision { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Answer(ApiClientDecision decision) => Decision.SetResult(decision);
    }
}

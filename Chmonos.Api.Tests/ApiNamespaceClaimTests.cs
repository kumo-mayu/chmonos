using System.Net;
using System.Text;
using System.Text.Json;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// 名前空間の取り合い（docs/spec/local-api-extensions.md「名前空間の取り合い」「許しを取り消した後の名前空間」）：名前の違うソフトが持つ名前空間は 409。
/// 値が残る名前空間を前の持ち主と違うソフト（オリジンか exe）が名乗った・同じ名前のソフトが exe の場所を変えた時は、許しの窓に知らせて人が決める。止めているソフトには先に 403。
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

    private static async Task<string> RequestIdOf(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("requestId").GetString()!;
    }

    /// <summary>名前空間を名乗って許され、トークンを受け取る（取り消さない）。</summary>
    private async Task GrantAsync(string name, string? exe)
    {
        _owners.Path = exe;
        var requestId = await RequestIdOf(await RequestAsync(name));
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, [ApiScopes.Extensions]));
        Assert.Equal(HttpStatusCode.OK, (await ResultAsync(requestId)).StatusCode);
    }

    private string ValueFile => Path.Combine(_store.Extensions.NamespaceDir(Ns), "global.json");

    [Fact]
    public async Task 取り消した後に値が残る名前空間を別のexeのソフトが名乗ると_窓に前の持ち主と件数を出し_許すと引き継いで記録が替わる()
    {
        await GrantWriteAndRevokeAsync("作り物の道具", ExeA);

        _owners.Path = ExeB;
        var requestId = await RequestIdOf(await RequestAsync("別の作り物"));
        var asked = await _approvals.NextAsync();

        Assert.Equal(NamespaceClaim.Left, asked.Info.Claim!.Claim);
        Assert.Equal(("作り物の道具", ExeA, true), (asked.Info.Claim.Owner!.Name, asked.Info.Claim.Owner.ExePath, asked.Info.Claim.Owner.ReleasedAt is not null));
        Assert.Equal(1, asked.Info.NamespaceEntries);

        asked.Answer(new ApiClientDecision(true, [ApiScopes.Extensions]));
        Assert.Equal(HttpStatusCode.OK, (await ResultAsync(requestId)).StatusCode);

        var saved = _store.ApiClients.Load();
        Assert.Equal(ExeB, saved.Clients.Single().ExePath);
        var owner = saved.NamespaceOwners.Single();
        Assert.Equal(("別の作り物", ExeB, (DateTimeOffset?)null), (owner.Name, owner.ExePath, owner.ReleasedAt));
        Assert.True(File.Exists(ValueFile));
    }

    [Fact]
    public async Task 知らせのある窓の拒否も止めるまでの回数に数え_行も値もそのまま()
    {
        await GrantWriteAndRevokeAsync("作り物の道具", ExeA);

        _owners.Path = ExeB;
        var requestId = await RequestIdOf(await RequestAsync("別の作り物"));
        (await _approvals.NextAsync()).Answer(ApiClientDecision.Refusal);

        var answer = JsonDocument.Parse(await (await ResultAsync(requestId)).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("denied", answer.GetProperty("state").GetString());
        var saved = _store.ApiClients.Load();
        Assert.Equal(1, saved.Refusals.Single(refusal => refusal.Name == "別の作り物").Count);
        Assert.Empty(saved.Clients);
        Assert.Equal(("作り物の道具", ExeA), (saved.NamespaceOwners.Single().Name, saved.NamespaceOwners.Single().ExePath));
        Assert.True(File.Exists(ValueFile));
    }

    [Fact]
    public async Task 許しのある名前の違うソフトが持つ名前空間は_大文字で名乗っても409()
    {
        await GrantAsync("作り物の道具", ExeA);

        // 同じ exe でも、名前が違えば別のソフト（ユーザ判断 2026-11-29：今の 409 のまま）
        foreach (var exe in new[] { ExeB, ExeA })
        {
            _owners.Path = exe;
            var other = await _client.PostAsync("/v1/clients/request", new StringContent(
                """{ "name": "別の作り物", "scopes": ["extensions"], "namespace": "Outfit-Checker" }""", Encoding.UTF8, "application/json"));
            Assert.Equal((HttpStatusCode.Conflict, "namespaceTaken"), (other.StatusCode, await CodeOf(other)));
        }

        Assert.Equal(0, _approvals.Pending);
    }

    [Fact]
    public async Task 同じソフトがexeの場所を変えて求め直すと_窓に前後のexeを出し_許すと前の行を置き換えて値は残る()
    {
        await GrantAsync("作り物の道具", ExeA);
        var before = _store.ApiClients.Load().Clients.Single();
        WriteValue();

        _owners.Path = ExeB;
        var requestId = await RequestIdOf(await RequestAsync("作り物の道具"));
        var asked = await _approvals.NextAsync();

        Assert.Equal(NamespaceClaim.Moved, asked.Info.Claim!.Claim);
        Assert.Equal(before.Id, asked.Info.Claim.Holder!.Id);
        Assert.Equal((ExeA, ExeB), (asked.Info.Claim.Owner!.ExePath, asked.Info.ExePath));
        Assert.False(asked.Info.Replaces);

        asked.Answer(new ApiClientDecision(true, [ApiScopes.Extensions]));
        Assert.Equal(HttpStatusCode.OK, (await ResultAsync(requestId)).StatusCode);

        // 前の行は消え（同じ名前空間を2つの行が名乗らない）、前のトークンは使えない。値はそのまま
        var saved = _store.ApiClients.Load();
        Assert.Equal(ExeB, saved.Clients.Single().ExePath);
        Assert.NotEqual(before.Id, saved.Clients.Single().Id);
        Assert.Equal(("作り物の道具", ExeB), (saved.NamespaceOwners.Single().Name, saved.NamespaceOwners.Single().ExePath));
        Assert.True(File.Exists(ValueFile));
    }

    [Fact]
    public async Task 同じ名前でexeが引けない求め直しは_同じとみなさず場所の変わった知らせを出す()
    {
        await GrantAsync("作り物の道具", exe: null);

        _owners.Path = null;
        await RequestIdOf(await RequestAsync("作り物の道具"));
        var asked = await _approvals.NextAsync();

        Assert.Equal(NamespaceClaim.Moved, asked.Info.Claim!.Claim);
        asked.Answer(ApiClientDecision.Dismissed);
    }

    [Fact]
    public async Task 取り消した後でも_前の持ち主と同じexeなら名前が違っても知らせずに名乗れる()
    {
        await GrantWriteAndRevokeAsync("作り物の道具", ExeA);

        _owners.Path = ExeA.ToUpperInvariant();
        var response = await RequestAsync("作り物の道具 2");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var asked = await _approvals.NextAsync();
        Assert.Equal(Ns, asked.Info.Namespace);
        Assert.Equal(NamespaceClaimState.Free, asked.Info.Claim);
    }

    [Fact]
    public async Task exeが引けなかったソフトどうしは同じとみなさず_取り消した後の知らせを出す()
    {
        await GrantWriteAndRevokeAsync("作り物の道具", exe: null);

        _owners.Path = null;
        await RequestIdOf(await RequestAsync("作り物の道具"));

        Assert.Equal(NamespaceClaim.Left, (await _approvals.NextAsync()).Info.Claim!.Claim);
    }

    [Fact]
    public async Task ブラウザからはオリジンで照らし_同じオリジンなら知らせず_オリジンの無いソフトには知らせる()
    {
        await GrantWriteAndRevokeAsync("作り物のページ", @"C:\作り物\Browser.exe", Page);

        _owners.Path = ExeA;
        await RequestIdOf(await RequestAsync("作り物のページ"));
        var plain = await _approvals.NextAsync();
        Assert.Equal((NamespaceClaim.Left, Page), (plain.Info.Claim!.Claim, plain.Info.Claim.Owner!.Origin));
        plain.Answer(ApiClientDecision.Dismissed);

        // ブラウザを入れ直して exe が変わっても、同じオリジンなら同じページ
        _owners.Path = @"C:\作り物\新しいBrowser.exe";
        await RequestIdOf(await RequestAsync("作り物のページ", Page));
        Assert.Equal(NamespaceClaimState.Free, (await _approvals.NextAsync()).Info.Claim);
    }

    [Fact]
    public async Task 持ち主の記録が無く値が残る名前空間は_前の持ち主の無い知らせを出す()
    {
        // 別の PC から戻した保存先（api-clients.json は書き出しに入らないので、値だけが来る）
        WriteValue();

        _owners.Path = ExeA;
        await RequestIdOf(await RequestAsync("作り物の道具"));
        var asked = await _approvals.NextAsync();

        Assert.Equal(new NamespaceClaimState(NamespaceClaim.Left), asked.Info.Claim);
        Assert.Equal(1, asked.Info.NamespaceEntries);
    }

    [Fact]
    public async Task 窓を出している間に前の持ち主が替わったら_許しを渡さない()
    {
        await GrantWriteAndRevokeAsync("作り物の道具", ExeA);

        _owners.Path = ExeB;
        var requestId = await RequestIdOf(await RequestAsync("別の作り物"));
        var asked = await _approvals.NextAsync();

        // 窓に出した持ち主（作り物の道具）から、別のソフトに替わった（間に許されて取り消された）
        await _store.ApiClients.UpdateAsync(list => list with
        {
            NamespaceOwners = [new ApiNamespaceOwner { Namespace = Ns, Name = "三つ目の作り物", ExePath = @"C:\作り物\Third.exe", GrantedAt = _now, ReleasedAt = _now }],
        });
        _state.Clients.Reload();
        asked.Answer(new ApiClientDecision(true, [ApiScopes.Extensions]));

        Assert.Equal(HttpStatusCode.NotFound, (await ResultAsync(requestId)).StatusCode);
        Assert.Empty(_store.ApiClients.Load().Clients);
    }

    [Fact]
    public async Task 場所の変わった知らせの窓の間に前の行が取り消されたら_許しを渡さない()
    {
        await GrantAsync("作り物の道具", ExeA);
        WriteValue();

        _owners.Path = ExeB;
        var requestId = await RequestIdOf(await RequestAsync("作り物の道具"));
        var asked = await _approvals.NextAsync();

        await _handler.ExecuteAsync(new UiCommand.ChangeApiClients(list => list with { Clients = [] }));
        _state.Clients.Reload();
        asked.Answer(new ApiClientDecision(true, [ApiScopes.Extensions]));

        Assert.Equal(HttpStatusCode.NotFound, (await ResultAsync(requestId)).StatusCode);
        Assert.Empty(_store.ApiClients.Load().Clients);
    }

    [Fact]
    public async Task 列で待つ間に名前の違うソフトが名前空間を持ったら_窓を出さずに断る()
    {
        // 名前空間を名乗らない求めの窓で、列の流れを止めておく
        _owners.Path = @"C:\作り物\前の窓.exe";
        var first = new HttpRequestMessage(HttpMethod.Post, "/v1/clients/request")
        {
            Content = new StringContent("""{ "name": "前の窓" }""", Encoding.UTF8, "application/json"),
        };
        await RequestIdOf(await _client.SendAsync(first));
        var blocking = await _approvals.NextAsync();

        _owners.Path = ExeB;
        var requestId = await RequestIdOf(await RequestAsync("別の作り物"));
        await _store.ApiClients.UpdateAsync(list => list with
        {
            Clients = [new ApiClientRecord { Id = "held", Name = "作り物の道具", ExePath = ExeA, Namespace = Ns, TokenHash = new string('a', 64), GrantedAt = _now }],
        });
        _state.Clients.Reload();
        blocking.Answer(ApiClientDecision.Dismissed);

        var answer = JsonDocument.Parse(await (await ResultAsync(requestId)).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("denied", answer.GetProperty("state").GetString());
        Assert.Equal(0, _approvals.Pending);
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

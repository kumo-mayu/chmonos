using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// 名前が同じで exe が違うソフトの求め（docs/spec/api-clients.md「同じ名前のソフト」）：窓に前の行が渡る・置き換えて許すと前のトークンは使えない・
/// 別のソフトとして許すと番号が付き、取り消しても番号を使い回さない・名前空間を持つソフトは今まで通り・版を控える。名前・パスは作り物
/// </summary>
public sealed class ApiClientSameNameTests : IAsyncLifetime
{
    private const string LegacyToken = "test-token-same-name-0123456789ab";
    private const string Name = "作り物の道具";
    private const string ExeA = @"C:\作り物\前の場所\Tool.exe";
    private const string ExeB = @"C:\作り物\新しい場所\Tool.exe";
    private const string ExeC = @"C:\作り物\三つ目\Tool.exe";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private readonly Approvals _approvals = new();
    private readonly Owners _owners = new();
    private WebApplication? _app;
    private ApiState _state = null!;
    private DataStore _store = null!;
    private CommandHandler _handler = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true });
        _handler = new CommandHandler(null!, null!) { ApiClients = _store.ApiClients, Extensions = _store.Extensions };
        var writes = new ApiWriteHooks((command, token) => _handler.ExecuteAsync(command, cancellationToken: token), Approvals: _approvals);
        (_app, _state, _) = await ApiHost.BuildAsync(new ApiHostOptions(
            _root, 0, LegacyToken, [], Clock: () => new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.FromHours(9)), Watch: false, Store: _store, Writes: writes, Owners: _owners));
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

    [Fact]
    public async Task 名前が同じで_exe_が違う求めは_窓に前の行の場所が渡る_普段の求めは空()
    {
        var (_, first) = await GrantAsync(ExeA, decision: null);
        Assert.Empty(first.SameName ?? []);
        var before = Assert.Single(_state.Clients.All);

        var (_, asked) = await GrantAsync(ExeB, decision: null);

        var shown = Assert.Single(asked.SameName!);
        Assert.Equal((before.Id, Name, ExeA), (shown.Id, shown.ShownName, shown.ExePath));
        Assert.Equal(ExeB, asked.ExePath);
    }

    [Fact]
    public async Task 置き換えて許すと前の行が消え_前のトークンは使えなくなる()
    {
        var (old, _) = await GrantAsync(ExeA, decision: null);
        var before = Assert.Single(_state.Clients.All);

        var (fresh, _) = await GrantAsync(ExeB, decision: before.Id);

        var row = Assert.Single(_store.ApiClients.Load().Clients);
        Assert.Equal(ExeB, row.ExePath);
        Assert.Null(row.NameNumber);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(old));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(fresh));
    }

    [Fact]
    public async Task 別のソフトとして許すと行を分け_番号2を振り_版も控える()
    {
        var (old, _) = await GrantAsync(ExeA, decision: null);

        var (fresh, _) = await GrantAsync(ExeB, decision: null);

        var rows = _store.ApiClients.Load().Clients.OrderBy(row => row.GrantedAt).ThenBy(row => row.NameNumber ?? 1).ToList();
        Assert.Equal([null, 2], rows.Select(row => row.NameNumber));
        Assert.Equal([Name, $"{Name} 2"], rows.Select(row => row.ShownName));
        Assert.All(rows, row => Assert.Equal("0.4.0", row.Version));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(old));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(fresh));
    }

    [Fact]
    public async Task 番号の付いた行を取り消しても_次に別のソフトとして許すと3になり_残った行の番号は変えない()
    {
        await GrantAsync(ExeA, decision: null);
        await GrantAsync(ExeB, decision: null);
        var second = _state.Clients.All.Single(row => row.NameNumber == 2);
        await RevokeAsync(second.Id);

        var (_, asked) = await GrantAsync(ExeC, decision: null);

        Assert.Equal([Name], asked.SameName!.Select(row => row.ShownName));
        Assert.Equal(3, _store.ApiClients.Load().Clients.Single(row => row.ExePath == ExeC).NameNumber);

        // 最初の行を取り消しても、残った「〇〇 3」は付け直さない
        await RevokeAsync(_state.Clients.All.Single(row => row.ExePath == ExeA).Id);
        Assert.Equal(3, Assert.Single(_store.ApiClients.Load().Clients).NameNumber);
    }

    [Fact]
    public async Task 番号の付いた行を置き換えると番号を引き継ぎ_同じ場所から求め直しても番号のまま()
    {
        await GrantAsync(ExeA, decision: null);
        await GrantAsync(ExeB, decision: null);
        var second = _state.Clients.All.Single(row => row.NameNumber == 2);

        await GrantAsync(ExeC, decision: second.Id);
        Assert.Equal(2, _store.ApiClients.Load().Clients.Single(row => row.ExePath == ExeC).NameNumber);

        // トークンを失くして同じ場所から求め直した：同じ名前の問いは出さず（今までどおり自分の行を置き換える）、番号は前のまま
        var (_, again) = await GrantAsync(ExeC, decision: null, replaces: true);
        Assert.Empty(again.SameName ?? []);
        Assert.Equal(2, _store.ApiClients.Load().Clients.Single(row => row.ExePath == ExeC).NameNumber);
        Assert.Equal(2, _store.ApiClients.Load().Clients.Count);
    }

    [Fact]
    public async Task 名前空間を持つソフトの置き換えは今まで通りで_同じ名前の問いは出さない()
    {
        await GrantAsync(ExeA, decision: null, ns: "outfit-checker");

        var (_, asked) = await GrantAsync(ExeB, decision: null, ns: "outfit-checker");

        Assert.Equal(NamespaceClaim.Moved, asked.Claim?.Claim);
        Assert.Empty(asked.SameName ?? []);
        var row = Assert.Single(_store.ApiClients.Load().Clients);
        Assert.Equal(ExeB, row.ExePath);
        Assert.Null(row.NameNumber);
    }

    [Fact]
    public async Task 番号の付いた行が名前空間の置き換えで場所を変えても番号を引き継ぐ()
    {
        await GrantAsync(ExeA, decision: null);
        await GrantAsync(ExeB, decision: null, ns: "outfit-checker");

        var (_, asked) = await GrantAsync(ExeC, decision: null, ns: "outfit-checker");

        Assert.Equal(NamespaceClaim.Moved, asked.Claim?.Claim);
        var rows = _store.ApiClients.Load().Clients;
        Assert.Equal(2, rows.Count);
        Assert.Equal(2, rows.Single(row => row.ExePath == ExeC).NameNumber);
        Assert.Null(rows.Single(row => row.ExePath == ExeA).NameNumber);
    }

    [Fact]
    public async Task 置き換える行が窓の間に取り消されたら_許しを渡さない()
    {
        await GrantAsync(ExeA, decision: null);
        var before = Assert.Single(_state.Clients.All);
        _owners.Current = ExeB;
        var requestId = await RequestAsync(ManifestOf(null));
        var asked = await _approvals.NextAsync();
        await RevokeAsync(before.Id);
        asked.Answer(new ApiClientDecision(true, [], ReplaceId: before.Id));

        using var result = await ResultAsync(requestId);

        Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
        Assert.Empty(_store.ApiClients.Load().Clients);
    }

    [Fact]
    public async Task 送り直しで名前を変えた先に場所の違う同じ名前の行があれば番号を振り_版の変化も書く()
    {
        await GrantAsync(ExeA, decision: null);
        var (token, _) = await GrantAsync(ExeB, decision: null, name: "作り物の別の道具");

        var (status, _) = await PutAsync(token, ManifestOf(null, version: "0.5.0"));
        Assert.True(status is HttpStatusCode.OK or HttpStatusCode.Accepted, status.ToString());

        // 名前を変えたので窓で聞かれる（許す）
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, []));
        var renamed = await WaitAsync(() => _store.ApiClients.Load().Clients.SingleOrDefault(row => row.ExePath == ExeB && row.Name == Name));
        Assert.Equal(2, renamed.NameNumber);
        Assert.Equal("0.5.0", renamed.Version);
    }

    private static string ManifestOf(string? ns, string name = Name, string version = "0.4.0")
        => $$"""
            { "manifestVersion": 1, "name": "{{name}}", "version": "{{version}}"{{(ns is null ? string.Empty : $", \"namespace\": \"{ns}\"")}}, "scopes": [] }
            """;

    /// <summary>
    /// <paramref name="exe"/> から許しを求め、人が許して（<paramref name="decision"/> は「置き換えて許す」の行。null は別のソフトとして・普段の許し）、トークンと窓に渡った中身を返す。
    /// </summary>
    private async Task<(string Token, ApiClientRequestInfo Info)> GrantAsync(
        string exe, string? decision, string? ns = null, string name = Name, bool replaces = false)
    {
        _owners.Current = exe;
        var requestId = await RequestAsync(ManifestOf(ns, name));
        var asked = await _approvals.NextAsync();
        Assert.Equal(replaces, asked.Info.Replaces);
        asked.Answer(new ApiClientDecision(true, [], ReplaceId: decision));
        using var result = await ResultAsync(requestId);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        return ((await JsonOf(result)).GetProperty("token").GetString()!, asked.Info);
    }

    private async Task<string> RequestAsync(string manifest)
    {
        using var request = await _client.PostAsync("/v1/clients/request",
            new StringContent($$"""{ "manifest": {{manifest}} }""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        return (await JsonOf(request)).GetProperty("requestId").GetString()!;
    }

    private Task<HttpResponseMessage> ResultAsync(string requestId)
        => _client.PostAsync("/v1/clients/request/result",
            new StringContent(JsonSerializer.Serialize(new { requestId, wait = 5 }), Encoding.UTF8, "application/json"));

    private async Task<HttpStatusCode> MeAsync(string token)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, "/v1/clients/me");
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _client.SendAsync(message);
        return response.StatusCode;
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> PutAsync(string token, string manifest)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, "/v1/clients/me/manifest") { Content = new StringContent("{\"manifest\":" + manifest + "}", Encoding.UTF8, "application/json") };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _client.SendAsync(message);
        return (response.StatusCode, await JsonOf(response));
    }

    private async Task RevokeAsync(string clientId)
    {
        await _handler.ExecuteAsync(new UiCommand.ChangeApiClients(list => list with { Clients = list.Clients.Where(row => row.Id != clientId).ToList() }));
        _state.Clients.Reload();
    }

    /// <summary>窓の答えは列の流れが書くので、書かれるまで待つ（5秒で諦める）。</summary>
    private static async Task<T> WaitAsync<T>(Func<T?> read)
        where T : class
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            if (read() is { } value)
            {
                return value;
            }

            Assert.True(DateTime.UtcNow < until, "書かれなかった");
            await Task.Delay(20);
        }
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrEmpty(text))
        {
            return default;
        }

        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private sealed class Owners : IConnectionOwners
    {
        public volatile string? Current = ExeA;

        public string? ExePathOf(int serverPort, int clientPort) => Current;
    }

    /// <summary>作り物の聞く口：聞かれた物を並べ、試験が答えるまで待つ。</summary>
    private sealed class Approvals : IApiClientApprovals
    {
        private readonly System.Threading.Channels.Channel<Asked> _asked = System.Threading.Channels.Channel.CreateUnbounded<Asked>();

        public bool CanAsk => true;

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

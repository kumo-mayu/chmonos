using System.Net;
using System.Text;
using System.Text.Json;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// <c>POST /v1/clients/request</c> が manifest を受ける（docs/spec/plugin-manifest.md「送る口と流れ」の初回）：窓の情報・許した時に行
/// （askedScopes・メニュー）を先に、欄の宣言を後に書く・型を変えた／消している途中の欄は 409・窓の間に型が合わなくなったら渡さない・
/// トークンの無い送り直しはいつも窓を出す・誤りの答えの part。宣言は本物の <see cref="CommandHandler"/> で書く。名前・パスは作り物
/// </summary>
public sealed class ApiClientManifestRequestTests : IAsyncLifetime
{
    private const string LegacyToken = "test-token-manifest-0123456789";
    private const string Ns = "outfit-checker";
    private const string Exe = @"C:\作り物\道具\Tool.exe";

    private const string Manifest = """
        { "manifestVersion": 1, "name": "作り物の道具", "version": "0.4.0", "namespace": "outfit-checker",
          "scopes": ["tags", "extensions", "watch.itemOpened"],
          "schema": { "label": "作り物の欄", "fields": [ { "key": "fitsWell", "label": "よく合う", "type": "bool", "editable": true } ] },
          "menu": { "items": [ { "id": "preview", "label": "確認", "where": ["item"], "needs": ["name"] } ] },
          "launch": { "args": ["--from-chmonos"] } }
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private readonly Approvals _approvals = new();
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
            _root, 0, LegacyToken, [], Clock: () => new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.FromHours(9)), Watch: false, Store: _store, Writes: writes, Owners: new Owners()));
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
    public async Task 許すと_行に求めた種類とメニューを書き_欄の宣言を書いてトークンを渡す()
    {
        var requestId = await RequestIdOf(await RequestAsync(Manifest));
        var asked = await _approvals.NextAsync();

        // 窓の情報に欄・メニュー・起動が載る（見た目は後の commit）
        Assert.Equal("0.4.0", asked.Info.Manifest!.Version);
        Assert.Equal("fitsWell", Assert.Single(asked.Info.Manifest.Schema!.Fields).Key);
        Assert.Equal("preview", Assert.Single(asked.Info.Manifest.Menu!).Id);
        Assert.Equal(["--from-chmonos"], asked.Info.Manifest.Launch!.Args);
        Assert.Equal(Ns, asked.Info.Namespace);

        // 人は見張りを外した
        asked.Answer(new ApiClientDecision(true, [ApiScopes.Tags, ApiScopes.Extensions]));
        var (status, body) = await ResultAsync(requestId);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(string.IsNullOrEmpty(body.GetProperty("token").GetString()));
        Assert.False(body.TryGetProperty("schema", out _));
        var row = Assert.Single(_state.Clients.All);
        Assert.Equal([ApiScopes.Tags, ApiScopes.Extensions], row.Scopes);
        Assert.Equal([ApiScopes.Tags, ApiScopes.Extensions, ApiScopes.WatchItemOpened], row.AskedScopes);
        Assert.Equal("preview", Assert.Single(row.Menu!).Id);
        var schema = _store.Extensions.LoadSchema(Ns)!;
        Assert.Equal("作り物の欄", schema.Label);
        Assert.Equal("作り物の道具", schema.Software);
        Assert.Equal("fitsWell", Assert.Single(schema.Fields).Key);
    }

    [Fact]
    public async Task 人が置き場の許しを外したら_宣言は書かずに答えで知らせる()
    {
        var requestId = await RequestIdOf(await RequestAsync(Manifest));
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, [ApiScopes.Tags]));
        var (status, body) = await ResultAsync(requestId);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("failed", body.GetProperty("schema").GetString());
        Assert.Equal("scopeNotGranted", body.GetProperty("schemaCode").GetString());
        Assert.Null(_store.Extensions.LoadSchema(Ns));
    }

    [Fact]
    public async Task トークンの無い送り直しは_前と同じmanifestでもいつも窓を出す()
    {
        var first = await RequestIdOf(await RequestAsync(Manifest));
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, [ApiScopes.Tags, ApiScopes.Extensions]));
        Assert.Equal(HttpStatusCode.OK, (await ResultAsync(first)).Status);

        var second = await RequestIdOf(await RequestAsync(Manifest));
        var asked = await _approvals.NextAsync();
        Assert.True(asked.Info.Replaces);
        asked.Answer(ApiClientDecision.Refusal);
        Assert.Equal("denied", (await ResultAsync(second)).Body.GetProperty("state").GetString());
    }

    [Fact]
    public async Task 今の形と一緒に書くと400()
    {
        var body = $$"""{ "name": "作り物の道具", "manifest": {{Manifest}} }""";
        using var response = await RequestAsync(body, wrap: false);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalidRequest", (await ProblemOf(response)).GetProperty("code").GetString());
        Assert.Equal(0, _approvals.Pending);
    }

    [Fact]
    public async Task 誤りの答えに欄の名前が付く()
    {
        using var response = await RequestAsync(Manifest.Replace("\"label\": \"確認\"", "\"label\": \"\"", StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ProblemOf(response);
        Assert.Equal("invalidLabel", problem.GetProperty("code").GetString());
        Assert.Equal("menu", problem.GetProperty("part").GetString());
        Assert.Equal(0, _approvals.Pending);
    }

    [Fact]
    public async Task 型を変えた欄は窓を出さずに409()
    {
        await DeclareAsync("""[ { "key": "fitsWell", "label": "よく合う", "type": "number" } ]""");

        using var response = await RequestAsync(Manifest);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ProblemOf(response);
        Assert.Equal("fieldTypeChanged", problem.GetProperty("code").GetString());
        Assert.Equal("schema", problem.GetProperty("part").GetString());
        Assert.Equal(0, _approvals.Pending);
    }

    [Fact]
    public async Task 消している途中の欄は窓を出さずに409()
    {
        Directory.CreateDirectory(_store.Extensions.NamespaceDir(Ns));
        await File.WriteAllTextAsync(_store.Extensions.SchemaPath(Ns),
            """{ "label": "作り物の欄", "software": "作り物の道具", "fields": [], "deleting": [ { "key": "fitsWell", "operationId": "op-1" } ] }""");

        using var response = await RequestAsync(Manifest);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("fieldBeingDeleted", (await ProblemOf(response)).GetProperty("code").GetString());
        Assert.Equal(0, _approvals.Pending);
    }

    [Fact]
    public async Task 窓の間に欄の型が合わなくなったら_行も宣言も書かずに渡さない()
    {
        var requestId = await RequestIdOf(await RequestAsync(Manifest));
        var asked = await _approvals.NextAsync();

        // 窓を出している間に、ほかの道で同じ欄を違う型で宣言した
        await DeclareAsync("""[ { "key": "fitsWell", "label": "よく合う", "type": "number" } ]""");
        asked.Answer(new ApiClientDecision(true, [ApiScopes.Tags, ApiScopes.Extensions]));

        Assert.Equal(HttpStatusCode.NotFound, (await ResultAsync(requestId)).Status);
        Assert.Empty(_state.Clients.All);
        Assert.Equal("number", Assert.Single(_store.Extensions.LoadSchema(Ns)!.Fields).Type.ToString(), ignoreCase: true);
    }

    [Fact]
    public async Task 窓の間に同じソフトの行が変わったら_宣言を書かない()
    {
        var requestId = await RequestIdOf(await RequestAsync(Manifest));
        var asked = await _approvals.NextAsync();

        // 窓を出している間に、同じソフトの行が別の道で書かれた（求め直して許された・設定で変えた）。この許しは古い
        await _handler.ExecuteAsync(new UiCommand.ChangeApiClients(list => list with
        {
            Clients = [new ApiClientRecord { Id = "other", Name = "作り物の道具", ExePath = Exe, TokenHash = new string('0', 64) }],
        }));
        _state.Clients.Reload();
        asked.Answer(new ApiClientDecision(true, [ApiScopes.Tags, ApiScopes.Extensions]));

        Assert.Equal(HttpStatusCode.NotFound, (await ResultAsync(requestId)).Status);
        Assert.Null(_store.Extensions.LoadSchema(Ns));
    }

    [Fact]
    public async Task 仕様書の誤りの答えに_partが載る()
    {
        using var response = await _client.GetAsync("/v1/openapi.json");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var problem = document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("ProblemDetails");
        Assert.True(problem.GetProperty("properties").TryGetProperty("part", out _));
    }

    private async Task DeclareAsync(string fields)
    {
        var result = await _handler.ExecuteAsync(new UiCommand.ChangeExtensionSchema(Ns, current =>
        {
            var parsed = JsonSerializer.Deserialize(fields, Chmonos.Query.QueryJson.Context.IReadOnlyListExtensionField)!;
            return Chmonos.Core.Services.ExtensionSchemas.Replace(current, "作り物の欄", "作り物の道具", parsed).File;
        }));
        Assert.IsType<CommandResult.ExtensionSchemaChanged>(result);
    }

    private Task<HttpResponseMessage> RequestAsync(string manifest, bool wrap = true)
        => _client.PostAsync("/v1/clients/request",
            new StringContent(wrap ? $$"""{ "manifest": {{manifest}} }""" : manifest, Encoding.UTF8, "application/json"));

    private static async Task<string> RequestIdOf(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("requestId").GetString()!;
        }
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> ResultAsync(string requestId)
    {
        using var response = await _client.PostAsync("/v1/clients/request/result",
            new StringContent(JsonSerializer.Serialize(new { requestId, wait = 5 }), Encoding.UTF8, "application/json"));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (response.StatusCode, document.RootElement.Clone());
    }

    private static async Task<JsonElement> ProblemOf(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private sealed class Owners : IConnectionOwners
    {
        public string? ExePathOf(int serverPort, int clientPort) => Exe;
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

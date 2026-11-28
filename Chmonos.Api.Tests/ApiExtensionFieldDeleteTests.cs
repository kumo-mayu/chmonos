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
/// 欄を値ごと消す <c>DELETE /v1/extensions/{ns}/fields/{key}</c>（docs/spec/local-api-extensions-api.md）：202 と記録の ID・裏で消し終える・
/// 宣言からも外す・持ち主だけ・消している間の書き込みと宣言し直しは 409・記録を書けなければ始めない・変化の知らせ。
/// 命令の口は本物の <see cref="CommandHandler"/>（やりかけの記録まで通す）。名前空間・欄・値は作り物
/// </summary>
public sealed class ApiExtensionFieldDeleteTests : IAsyncLifetime
{
    private const string Legacy = "extension-delete-legacy-token-0123456789";
    private const string TokenA = "extension-delete-token-a-0123456789";
    private const string TokenB = "extension-delete-token-b-0123456789";
    private const string ItemId = "9600001";
    private const string Ns = "outfit-checker";
    private const string DeletePath = "/v1/extensions/outfit-checker/fields/polyCount";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private WebApplication? _app;
    private DataStore _store = null!;
    private HttpClient _client = null!;

    private static ApiClientRecord Client(string id, string token, string? ns, params string[] scopes) => new()
    {
        Id = id, Name = "作り物の道具" + id, TokenHash = ApiClientBook.HashOf(token), Scopes = scopes, Namespace = ns,
        GrantedAt = DateTimeOffset.UnixEpoch,
    };

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true, AllowWrites = true });
        JsonStore.Write(_store.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [Client("a", TokenA, Ns, ApiScopes.Extensions), Client("b", TokenB, "other-tool", ApiScopes.Extensions)],
        });
        await _store.Items.SaveAsync(new ItemRecord { Id = ItemId, Booth = new BoothBlock { Name = "作り物の帽子" } });
        await _store.Extensions.ChangeSchemaAsync(Ns, _ => new ExtensionSchemaFile
        {
            Label = "作り物",
            Software = "作り物の道具a",
            Fields =
            [
                new ExtensionField { Key = "polyCount", Label = "数", Type = ExtensionFieldTypes.Number },
                new ExtensionField { Key = "note", Label = "メモ", Type = ExtensionFieldTypes.Text },
            ],
        });

        var handler = new CommandHandler(null!, null!) { Extensions = _store.Extensions, PendingOperations = _store.PendingOperations };
        var hooks = new ApiWriteHooks((command, token) => handler.ExecuteAsync(command, cancellationToken: token));
        (_app, _, _) = await ApiHost.BuildAsync(new ApiHostOptions(_root, 0, Legacy, [], Watch: false, Store: _store, Writes: hooks));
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

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpMethod method, string path, string? body = null, string token = TokenA)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        using var response = await _client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    private static string Code(JsonElement problem) => problem.GetProperty("code").GetString()!;

    private string ValueFile => Path.Combine(_root, "extensions", Ns, "items", ItemId + ".json");

    /// <summary>裏の本体が終わるのを待つ（やりかけの記録が消えるまで。時計ではなく状態で待ち、上限は試験が止まらないための物）。</summary>
    private async Task WaitFinishedAsync()
    {
        for (var i = 0; i < 500 && (_store.Extensions.LoadSchema(Ns)?.Deleting is not null || (await _store.PendingOperations.LoadAsync()).Count > 0); i++)
        {
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task 持ち主が消すと_202_で受け_裏で値と宣言から欄を消し_知らせを流す()
    {
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Put, $"/v1/items/{ItemId}/extensions/{Ns}", """{ "values": { "polyCount": 7, "note": "残す" } }""")).Status);
        await HideAsync();

        var (status, body) = await SendAsync(HttpMethod.Delete, DeletePath);

        Assert.Equal(HttpStatusCode.Accepted, status);
        Assert.Equal(Ns, body.GetProperty("namespace").GetString());
        Assert.Equal("polyCount", body.GetProperty("key").GetString());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("operationId").GetString()));
        await WaitFinishedAsync();

        var (_, values) = await SendAsync(HttpMethod.Get, $"/v1/items/{ItemId}/extensions/{Ns}?include=hidden");
        Assert.Equal(["note"], values.GetProperty("values").EnumerateObject().Select(property => property.Name).ToArray());
        var (_, schema) = await SendAsync(HttpMethod.Get, $"/v1/extensions/{Ns}?include=hidden");
        Assert.Equal(["note"], schema.GetProperty("fields").EnumerateArray().Select(field => field.GetProperty("key").GetString()!).ToArray());
        Assert.Empty(schema.GetProperty("hiddenFields").EnumerateArray());
        Assert.False(schema.TryGetProperty("deletingFields", out var deleting) && deleting.ValueKind != JsonValueKind.Null);

        // 消す前に宣言から外した時の1回の後に、消し始めた時と、消し終えた時の2回（付け先ごとには流さない）
        // 2回目は記録を消した後に流れるので、届くまで待つ（上限は試験が止まらないための物）
        List<string> extensionChanges = [];
        for (var i = 0; i < 500 && extensionChanges.Count < 4; i++)
        {
            var (_, changes) = await SendAsync(HttpMethod.Get, "/v1/changes?since=0", token: TokenB);
            extensionChanges = changes.GetProperty("changes").EnumerateArray()
                .Where(change => change.GetProperty("kind").GetString() == "extensions")
                .Select(change => string.Join('/', change.GetProperty("parts").EnumerateArray().Select(part => part.GetString())))
                .ToList();
            await Task.Delay(extensionChanges.Count < 4 ? 10 : 0);
        }

        Assert.Equal([$"{Ns}/items/{ItemId}", $"{Ns}/schema", $"{Ns}/schema", $"{Ns}/schema"], extensionChanges);
    }

    [Theory]
    [InlineData(TokenB, HttpStatusCode.Forbidden, "notOwner")]
    [InlineData(Legacy, HttpStatusCode.Forbidden, "scopeNotGranted")]
    public async Task 消せるのは持ち主だけ(string token, HttpStatusCode expected, string code)
    {
        var (status, body) = await SendAsync(HttpMethod.Delete, DeletePath, token: token);

        Assert.Equal((expected, code), (status, Code(body)));
        Assert.Contains(_store.Extensions.LoadSchema(Ns)!.Fields, field => field.Key == "polyCount");
        Assert.False(File.Exists(_store.PendingOperations.Path));
    }

    [Theory]
    [InlineData("/v1/extensions/outfit-checker/fields/missing", HttpStatusCode.NotFound, "fieldNotFound")]
    [InlineData("/v1/extensions/outfit-checker/fields/1bad", HttpStatusCode.BadRequest, "invalidField")]
    public async Task 知らない欄と形の合わない名前は断り_記録を書かない(string path, HttpStatusCode expected, string code)
    {
        var (status, body) = await SendAsync(HttpMethod.Delete, path);

        Assert.Equal((expected, code), (status, Code(body)));
        Assert.False(File.Exists(_store.PendingOperations.Path));
    }

    /// <summary>
    /// 宣言に残る欄は 409 fieldStillDeclared で断り、記録も宣言も値も変えない（2段。ユーザ判断 2026-11-28）
    /// </summary>
    [Fact]
    public async Task 宣言に残る欄は_409_で断り_何も変えない()
    {
        await SendAsync(HttpMethod.Put, $"/v1/items/{ItemId}/extensions/{Ns}", """{ "values": { "polyCount": 7 } }""");

        var (status, body) = await SendAsync(HttpMethod.Delete, DeletePath);

        Assert.Equal((HttpStatusCode.Conflict, "fieldStillDeclared"), (status, Code(body)));
        Assert.Contains(_store.Extensions.LoadSchema(Ns)!.Fields, field => field.Key == "polyCount");
        Assert.Null(_store.Extensions.LoadSchema(Ns)!.Deleting);
        Assert.False(File.Exists(_store.PendingOperations.Path));
        Assert.Contains("polyCount", File.ReadAllText(ValueFile));
    }

    /// <summary>消す前に、polyCount を宣言から外す（2段の1段目。値は残って隠れる）。</summary>
    private async Task HideAsync()
        => Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Put, $"/v1/extensions/{Ns}/schema",
            """{ "label": "作り物", "fields": [ { "key": "note", "label": "メモ", "type": "text" } ] }""")).Status);

    [Fact]
    public async Task 記録を書けなければ始めず_500_で何も変えない()
    {
        await SendAsync(HttpMethod.Put, $"/v1/items/{ItemId}/extensions/{Ns}", """{ "values": { "polyCount": 7 } }""");
        await HideAsync();
        Directory.CreateDirectory(_store.PendingOperations.Path);

        var (status, body) = await SendAsync(HttpMethod.Delete, DeletePath);

        Assert.Equal((HttpStatusCode.InternalServerError, "commandFailed"), (status, Code(body)));
        Assert.Contains(_store.Extensions.LoadSchema(Ns)!.Hidden, field => field.Key == "polyCount");
        Assert.Contains("polyCount", File.ReadAllText(ValueFile));
    }

    /// <summary>消している途中の印がある間は、その欄の PUT・PATCH・宣言し直しを 409 fieldBeingDeleted で断り、ほかの欄は書ける。</summary>
    [Fact]
    public async Task 消している間は同じ欄の書き込みと宣言し直しを_409_で断る()
    {
        await _store.Extensions.ChangeSchemaAsync(Ns, current => current! with
        {
            Fields = [.. current.Fields.Where(field => field.Key != "polyCount")],
            Deleting = [new ExtensionFieldDeletion { Key = "polyCount", OperationId = "running" }],
        });

        var path = $"/v1/items/{ItemId}/extensions/{Ns}";
        Assert.Equal("fieldBeingDeleted", Code((await SendAsync(HttpMethod.Put, path, """{ "values": { "polyCount": 1 } }""")).Body));
        Assert.Equal("fieldBeingDeleted", Code((await SendAsync(HttpMethod.Patch, path, """{ "values": { "polyCount": 1 } }""")).Body));
        var redeclare = """{ "label": "作り物", "fields": [ { "key": "polyCount", "label": "数", "type": "number" } ] }""";
        var (status, body) = await SendAsync(HttpMethod.Put, $"/v1/extensions/{Ns}/schema", redeclare);
        Assert.Equal((HttpStatusCode.Conflict, "fieldBeingDeleted"), (status, Code(body)));
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Patch, path, """{ "values": { "note": "書ける" } }""")).Status);

        // 持ち主には消している途中の欄の名前を見せる
        var (_, schema) = await SendAsync(HttpMethod.Get, $"/v1/extensions/{Ns}?include=hidden");
        Assert.Equal(["polyCount"], schema.GetProperty("deletingFields").EnumerateArray().Select(key => key.GetString()!).ToArray());
    }
}

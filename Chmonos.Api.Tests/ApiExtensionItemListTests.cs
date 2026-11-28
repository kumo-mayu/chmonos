using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// そのソフトが値を書いた商品の一覧 <c>GET /v1/extensions/{ns}/items</c>（docs/spec/local-api-extensions-api.md「値を書いた商品の一覧」）：
/// ID の順・続きの印・メモ欄だけの商品と写しに無い商品を入れない・ファイルの名前だけで数える・読むのは許したソフトならどれも。
/// 商品・ソフトの名前・名前空間は作り物
/// </summary>
public sealed class ApiExtensionItemListTests : IAsyncLifetime
{
    private const string Legacy = "extension-list-legacy-token-0123456789";
    private const string TokenA = "extension-list-token-a-0123456789";
    private const string TokenB = "extension-list-token-b-0123456789";
    private const string Ns = "outfit-checker";
    private const string Other = "other-tool";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private WebApplication? _app;
    private DataStore _store = null!;
    private HttpClient _client = null!;

    private static ApiClientRecord Client(string id, string token, string? ns, params string[] scopes) => new()
    {
        Id = id, Name = "作り物の道具" + id, TokenHash = ApiClientBook.HashOf(token), Scopes = scopes, Namespace = ns,
        GrantedAt = DateTimeOffset.UnixEpoch,
    };

    private static ExtensionSchemaFile Schema(string software) => new()
    {
        Label = "作り物",
        Software = software,
        Fields = [new ExtensionField { Key = "note", Label = "メモ", Type = ExtensionFieldTypes.Text }],
    };

    private async Task WriteValueAsync(string ns, string itemId)
        => await _store.Extensions.ChangeValuesAsync(ns, ExtensionTarget.Item(itemId)!, (_, _) =>
            new ExtensionValueFile { Values = new() { ["note"] = JsonDocument.Parse("\"あり\"").RootElement.Clone() } });

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true, AllowWrites = true });
        JsonStore.Write(_store.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [Client("a", TokenA, Ns, ApiScopes.Extensions), Client("b", TokenB, Other, ApiScopes.Extensions)],
        });
        foreach (var id in new[] { "9800001", "9800002", "9800003", "9800004", "9800005" })
        {
            await _store.Items.SaveAsync(new ItemRecord { Id = id, Booth = new BoothBlock { Name = "作り物の帽子" } });
        }

        await _store.Extensions.ChangeSchemaAsync(Ns, _ => Schema("作り物の道具a"));
        await _store.Extensions.ChangeSchemaAsync(Other, _ => Schema("作り物の道具b"));

        // 並びを見るため、書く順と ID の順を変えておく
        await WriteValueAsync(Ns, "9800003");
        await WriteValueAsync(Ns, "9800001");
        await WriteValueAsync(Ns, "9800005");
        await WriteValueAsync(Other, "9800002");

        // メモ欄だけの商品（持ち主しか読めないので、ほかのソフトに在ることも見せない）
        await _store.Extensions.ChangeMemoAsync(Ns, ExtensionTarget.Item("9800004")!, _ => new ExtensionMemoFile { Memo = JsonDocument.Parse("{}").RootElement.Clone() });

        // 写しに無い商品のファイル（外す片付けが途中で止まった時に残り得る）
        await WriteValueAsync(Ns, "9809999");

        (_app, _, _) = await ApiHost.BuildAsync(new ApiHostOptions(_root, 0, Legacy, [], Watch: false, Store: _store));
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

    private async Task<(HttpStatusCode Status, JsonElement Body)> GetAsync(string path, string token = TokenA)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    private static List<string> Ids(JsonElement page) => [.. page.GetProperty("ids").EnumerateArray().Select(id => id.GetString()!)];

    [Theory]
    [InlineData(TokenA)]
    [InlineData(TokenB)]
    [InlineData(Legacy)]
    public async Task 値を書いた商品を_ID_の順に返し_メモ欄だけと写しに無い商品は入れない(string token)
    {
        var (status, page) = await GetAsync($"/v1/extensions/{Ns}/items", token);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["9800001", "9800003", "9800005"], Ids(page));
        Assert.Equal(3, page.GetProperty("total").GetInt32());
        Assert.Equal(Ns, page.GetProperty("namespace").GetString());
        Assert.Equal(JsonValueKind.Null, page.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task 続きの印で残りを返し_ほかの名前空間の印は断る()
    {
        var (_, first) = await GetAsync($"/v1/extensions/{Ns}/items?limit=2");
        Assert.Equal(["9800001", "9800003"], Ids(first));
        var cursor = first.GetProperty("nextCursor").GetString()!;

        var (_, second) = await GetAsync($"/v1/extensions/{Ns}/items?limit=2&cursor={Uri.EscapeDataString(cursor)}");
        Assert.Equal(["9800005"], Ids(second));
        Assert.Equal(JsonValueKind.Null, second.GetProperty("nextCursor").ValueKind);

        // 同じ形の印でも、ほかのソフトの一覧の続きとしては受けない（違う一覧の位置で続けない）
        var (status, problem) = await GetAsync($"/v1/extensions/{Other}/items?limit=2&cursor={Uri.EscapeDataString(cursor)}");
        Assert.Equal((HttpStatusCode.BadRequest, "invalidCursor"), (status, problem.GetProperty("code").GetString()));
    }

    /// <summary>名前だけで数えるので、中身の読めないファイルでも一覧には出る（中身を開いていない事の確かめ）。</summary>
    [Fact]
    public async Task 中身を開かずにファイルの名前で数える()
    {
        File.WriteAllText(_store.Extensions.ValuePath(Ns, ExtensionTarget.Item("9800002")!), "{ 壊れた");

        var (status, page) = await GetAsync($"/v1/extensions/{Ns}/items");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["9800001", "9800002", "9800003", "9800005"], Ids(page));
    }

    [Theory]
    [InlineData("/v1/extensions/no-such-tool/items", HttpStatusCode.NotFound, "extensionNotFound")]
    [InlineData("/v1/extensions/X!/items", HttpStatusCode.BadRequest, "invalidNamespace")]
    [InlineData("/v1/extensions/outfit-checker/items?limit=201", HttpStatusCode.BadRequest, "invalidLimit")]
    [InlineData("/v1/extensions/outfit-checker/items?cursor=abc", HttpStatusCode.BadRequest, "invalidCursor")]
    [InlineData("/v1/extensions/outfit-checker/items?include=orphaned,values", HttpStatusCode.BadRequest, "unknownInclude")]
    public async Task 宣言の無い名前空間と読めない引数は断る(string path, HttpStatusCode expected, string code)
    {
        var (status, problem) = await GetAsync(path);

        Assert.Equal((expected, code), (status, problem.GetProperty("code").GetString()));
    }
}

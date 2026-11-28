using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// 商品の答えの <c>include=extensions</c>（docs/spec/local-api-extensions-api.md）：1件と batch で頼んだ時だけ欄を出し、
/// 宣言にある欄だけを入れる（メモ欄・宣言から外した欄・表から外した列は入れない）。商品・ソフトの名前・名前空間は作り物
/// </summary>
public sealed class ApiExtensionIncludeTests : IAsyncLifetime
{
    private const string Legacy = "extension-include-legacy-0123456789";
    private const string TokenA = "extension-include-a-0123456789";
    private const string WithValues = "9600011";
    private const string WithoutValues = "9600012";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private WebApplication? _app;
    private DataStore _store = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true });
        JsonStore.Write(_store.Paths.ApiClientsFile, new ApiClientList
        {
            Clients =
            [
                new ApiClientRecord
                {
                    Id = "a", Name = "作り物の道具a", TokenHash = ApiClientBook.HashOf(TokenA), Scopes = [ApiScopes.Extensions],
                    Namespace = "outfit-checker", GrantedAt = DateTimeOffset.UnixEpoch,
                },
            ],
        });
        await _store.Items.SaveAsync(new ItemRecord { Id = WithValues, Booth = new BoothBlock { Name = "作り物の帽子" } });
        await _store.Items.SaveAsync(new ItemRecord { Id = WithoutValues, Booth = new BoothBlock { Name = "作り物の靴" } });

        await SchemaAsync("outfit-checker",
            new ExtensionField { Key = "polyCount", Label = "数", Type = ExtensionFieldTypes.Number },
            new ExtensionField
            {
                Key = "results", Label = "結果", Type = ExtensionFieldTypes.Table,
                Columns = [new ExtensionField { Key = "note", Label = "メモ", Type = ExtensionFieldTypes.Text }],
            });
        await SchemaAsync("other-tool", new ExtensionField { Key = "rank", Label = "順位", Type = ExtensionFieldTypes.Text });
        await SchemaAsync("empty-tool", new ExtensionField { Key = "unused", Label = "使わない", Type = ExtensionFieldTypes.Text });

        // 保存した値には、宣言から外した欄（oldScore）と表から外した列（oldColumn）も残っている（PUT でも残す決まり）
        var item = ExtensionTarget.Item(WithValues)!;
        await ValuesAsync("outfit-checker", item, """{ "polyCount": 70000, "oldScore": 3, "results": [ { "note": "合う", "oldColumn": "古い" } ] }""");
        await ValuesAsync("other-tool", item, """{ "rank": "A" }""");
        await _store.Extensions.ChangeMemoAsync("outfit-checker", item, _ => new ExtensionMemoFile { Memo = Parse("""{ "secret": "持ち主だけ" }""") });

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

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private Task SchemaAsync(string ns, params ExtensionField[] fields)
        => _store.Extensions.ChangeSchemaAsync(ns, _ => new ExtensionSchemaFile { Label = "作り物", Software = "作り物の道具", Fields = fields });

    private Task ValuesAsync(string ns, ExtensionTarget target, string values)
        => _store.Extensions.ChangeValuesAsync(ns, target, (_, _) => new ExtensionValueFile
        {
            Values = Parse(values).EnumerateObject().ToDictionary(property => property.Name, property => property.Value.Clone(), StringComparer.Ordinal),
        });

    private async Task<JsonElement> SendAsync(HttpMethod method, string path, string? body = null, string token = TokenA)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        using var response = await _client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {text}");
        return Parse(text);
    }

    /// <summary>見せてよい欄だけが入ったかを照らす（持ち主のトークンでも、隠した欄とメモ欄は入らない）。</summary>
    private static void AssertVisibleOnly(JsonElement extensions)
    {
        Assert.Equal(["other-tool", "outfit-checker"], extensions.EnumerateObject().Select(property => property.Name).ToArray());

        var outfit = extensions.GetProperty("outfit-checker");
        Assert.Equal(["polyCount", "results"], outfit.EnumerateObject().Select(property => property.Name).ToArray());
        Assert.Equal(70000, outfit.GetProperty("polyCount").GetInt32());
        var row = Assert.Single(outfit.GetProperty("results").EnumerateArray().ToList());
        Assert.Equal(["note"], row.EnumerateObject().Select(property => property.Name).ToArray());
        Assert.Equal("A", extensions.GetProperty("other-tool").GetProperty("rank").GetString());

        Assert.DoesNotContain("持ち主だけ", extensions.GetRawText());
        Assert.DoesNotContain("oldScore", extensions.GetRawText());
    }

    [Theory]
    [InlineData(TokenA)]
    [InlineData(Legacy)]
    public async Task 一件で頼むと宣言にある欄だけを名前空間ごとに返す(string token)
    {
        var body = await SendAsync(HttpMethod.Get, $"/v1/items/{WithValues}?include=extensions", token: token);

        AssertVisibleOnly(body.GetProperty("extensions"));
    }

    [Fact]
    public async Task 値の無い商品は空の物を返し_頼まなければ欄ごと出さない()
    {
        var empty = (await SendAsync(HttpMethod.Get, $"/v1/items/{WithoutValues}?include=extensions")).GetProperty("extensions");
        Assert.Equal(JsonValueKind.Object, empty.ValueKind);
        Assert.Empty(empty.EnumerateObject());

        Assert.False((await SendAsync(HttpMethod.Get, $"/v1/items/{WithValues}")).TryGetProperty("extensions", out _));
        Assert.False((await SendAsync(HttpMethod.Get, $"/v1/items/{WithValues}?include=meta")).TryGetProperty("extensions", out _));
    }

    [Fact]
    public async Task batch_で頼むと商品ごとに返し_頼まなければ欄ごと出さない()
    {
        var asked = (await SendAsync(HttpMethod.Post, "/v1/items/batch", $$"""{ "ids": ["{{WithValues}}", "{{WithoutValues}}"], "include": ["extensions"] }"""))
            .GetProperty("items").EnumerateArray().ToDictionary(item => item.GetProperty("id").GetString()!);
        AssertVisibleOnly(asked[WithValues].GetProperty("extensions"));
        Assert.Empty(asked[WithoutValues].GetProperty("extensions").EnumerateObject());

        var plain = (await SendAsync(HttpMethod.Post, "/v1/items/batch", $$"""{ "ids": ["{{WithValues}}"] }""")).GetProperty("items");
        Assert.False(Assert.Single(plain.EnumerateArray().ToList()).TryGetProperty("extensions", out _));
    }

    /// <summary>
    /// 一覧・検索の答えはメモリにある欄だけを返す決まりで、その段はまだ作っていない。それまでは頼まれたら 400 で断る
    /// （黙って読まずにいると、頼んだ側が「値が無い」と見分けられない。ユーザ判断 2026-11-28）。頼まなければ今までどおり返す
    /// </summary>
    [Fact]
    public async Task 一覧と検索は_include_extensions_を頼まれたら断る()
    {
        foreach (var (method, path, body) in new (HttpMethod, string, string?)[]
        {
            (HttpMethod.Get, "/v1/items?include=extensions", null),
            (HttpMethod.Post, "/v1/search", """{ "include": ["extensions"] }"""),
        })
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TokenA);
            if (body is not null)
            {
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            }

            using var response = await _client.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("unknownInclude", await response.Content.ReadAsStringAsync());
        }

        Assert.Equal(2, (await SendAsync(HttpMethod.Get, "/v1/items")).GetProperty("items").GetArrayLength());
        Assert.Equal(2, (await SendAsync(HttpMethod.Post, "/v1/search", """{ "include": [] }""")).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task 一つのソフトの値が壊れていても_ほかのソフトの値と商品の答えは返す()
    {
        File.WriteAllText(_store.Extensions.ValuePath("other-tool", ExtensionTarget.Item(WithValues)!), "{ 壊れた");

        var extensions = (await SendAsync(HttpMethod.Get, $"/v1/items/{WithValues}?include=extensions")).GetProperty("extensions");

        Assert.Equal(["outfit-checker"], extensions.EnumerateObject().Select(property => property.Name).ToArray());
    }
}

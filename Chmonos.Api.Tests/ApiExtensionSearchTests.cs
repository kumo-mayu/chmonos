using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// 検索の条件 <c>extension</c> と件数の欄 <c>extension:名前空間/欄</c> を、HTTP の体（JSON）で送って確かめる
/// （docs/spec/local-api-extensions-search.md。SearchEngine を直に呼ぶ試験では、JSON の名前・小数の読み方・既定の値が確かめられない）。
/// 商品・ソフトの名前・名前空間は作り物
/// </summary>
public sealed class ApiExtensionSearchTests : IAsyncLifetime
{
    private const string Token = "extension-search-0123456789";
    private const string Low = "9600021";
    private const string High = "9600022";
    private const string Recordless = "9600023";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private WebApplication? _app;
    private DataStore _store = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true });
        foreach (var (id, name) in new[] { (Low, "作り物の帽子"), (High, "作り物の靴"), (Recordless, "作り物の手袋") })
        {
            await _store.Items.SaveAsync(new ItemRecord { Id = id, Booth = new BoothBlock { Name = name } });
        }

        await _store.Extensions.ChangeSchemaAsync("outfit-checker", _ => new ExtensionSchemaFile
        {
            Label = "作り物",
            Software = "作り物の道具",
            Fields =
            [
                new() { Key = "poly", Label = "ポリゴン数", Type = ExtensionFieldTypes.Number, Search = true },
                new() { Key = "fits", Label = "合う", Type = ExtensionFieldTypes.Bool, Search = true },
                new() { Key = "grade", Label = "等級", Type = ExtensionFieldTypes.Choice, Search = true, Options = [new() { Value = "a", Label = "A" }, new() { Value = "b", Label = "B" }] },
            ],
        });
        await ValuesAsync(Low, """{ "poly": 1500.25, "fits": true, "grade": "a" }""");
        await ValuesAsync(High, """{ "poly": 1500.75, "fits": false, "grade": "a" }""");

        // 写しは読み込みを待たずに作る形があるので、読み終えてから立てる（読み終える前は拡張の条件が当たらない）
        await _store.Extensions.LoadSearchIndexAsync();
        (_app, _, _) = await ApiHost.BuildAsync(new ApiHostOptions(_root, 0, Token, [], Watch: false, Store: _store));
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

    private Task ValuesAsync(string itemId, string values)
        => _store.Extensions.ChangeValuesAsync("outfit-checker", ExtensionTarget.Item(itemId)!, (_, _) => new ExtensionValueFile
        {
            Values = JsonDocument.Parse(values).RootElement.EnumerateObject().ToDictionary(property => property.Name, property => property.Value.Clone(), StringComparer.Ordinal),
        });

    private async Task<(HttpStatusCode Status, JsonElement Body)> PostAsync(string path, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await _client.SendAsync(request);
        return (response.StatusCode, JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone());
    }

    private async Task<string[]> IdsAsync(string condition)
    {
        var (status, body) = await PostAsync("/v1/search", $$"""{ "where": { "condition": {{condition}} } }""");
        Assert.True(status == HttpStatusCode.OK, $"{(int)status} {body}");
        return [.. body.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetString()!).Order(StringComparer.Ordinal)];
    }

    [Fact]
    public async Task 条件extensionは_JSONの名前空間と欄と小数の下限と記録のある無いで絞る()
    {
        // 小数の下限は丸めずに照らす（1500.5 は 1500.25 を外し、1500.75 を残す）。名前空間は大文字でも読む
        Assert.Equal([High], await IdsAsync("""{ "kind": "extension", "namespace": "Outfit-Checker", "field": "poly", "min": 1500.5 }"""));

        // matched を省くと記録のある商品（既定 true）。unspecified を足すと記録の無い商品も出る
        Assert.Equal([Low, High], await IdsAsync("""{ "kind": "extension", "namespace": "outfit-checker", "field": "poly", "min": 1500.0 }"""));
        Assert.Equal([High, Recordless], await IdsAsync("""{ "kind": "extension", "namespace": "outfit-checker", "field": "poly", "min": 1500.5, "unspecified": true }"""));
        Assert.Equal([Recordless], await IdsAsync("""{ "kind": "extension", "namespace": "outfit-checker", "field": "poly", "matched": false, "unspecified": true }"""));

        // 真偽は choice、選択肢は values
        Assert.Equal([High], await IdsAsync("""{ "kind": "extension", "namespace": "outfit-checker", "field": "fits", "choice": "no" }"""));
        Assert.Equal([Low, High], await IdsAsync("""{ "kind": "extension", "namespace": "outfit-checker", "field": "grade", "values": ["a"] }"""));

        // 両方 false は 400
        var (status, body) = await PostAsync("/v1/search", """{ "where": { "condition": { "kind": "extension", "namespace": "outfit-checker", "field": "poly", "matched": false, "unspecified": false } } }""");
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalidCondition", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task 件数のextensionの欄は_値ごとの数と記録のある無いの数を返し_知らない欄は400()
    {
        var (status, body) = await PostAsync("/v1/search/facets", """
            {
              "where": { "condition": { "kind": "extension", "namespace": "outfit-checker", "field": "poly", "min": 1500.5, "unspecified": true } },
              "fields": ["extension:outfit-checker/grade", "extension:outfit-checker/poly"]
            }
            """);
        Assert.True(status == HttpStatusCode.OK, $"{(int)status} {body}");
        Assert.Equal(2, body.GetProperty("total").GetInt32());
        var grade = body.GetProperty("fields").GetProperty("extension:outfit-checker/grade").EnumerateArray().Single();
        Assert.Equal(("a", "A", 1), (grade.GetProperty("value").GetString(), grade.GetProperty("name").GetString(), grade.GetProperty("count").GetInt32()));
        var groups = body.GetProperty("extensionGroups").GetProperty("extension:outfit-checker/poly");
        Assert.Equal((1, 1), (groups.GetProperty("matched").GetInt32(), groups.GetProperty("unspecified").GetInt32()));

        (status, body) = await PostAsync("/v1/search/facets", """{ "fields": ["extension:outfit-checker/missing"] }""");
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("unknownFacet", body.GetProperty("code").GetString());
    }
}

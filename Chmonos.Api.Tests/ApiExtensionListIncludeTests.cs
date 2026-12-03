using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// 一覧と検索の答えの <c>include=extensions</c>（docs/spec/local-api-extensions-search.md「メモリに持つ欄」）：
/// メモリに持つ欄（<c>search: true</c>）の値だけを、1件の GET と同じ形で返し、値のファイルは開かない。
/// 商品・ソフトの名前・名前空間・値は作り物
/// </summary>
public sealed class ApiExtensionListIncludeTests : IAsyncLifetime
{
    private const string Token = "extension-list-include-0123456789";
    private const string Ns = "outfit-checker";
    private const string WithValues = "9600041";
    private const string WithoutValues = "9600042";

    // メモリに持つ欄（search）。型ごとに1つ
    private static readonly string[] HeldKeys = ["avatars", "fits", "grade", "link", "made", "note", "poly", "tags"];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private WebApplication? _app;
    private DataStore _store = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true });
        foreach (var (id, name) in new[] { (WithValues, "作り物の帽子"), (WithoutValues, "作り物の靴") })
        {
            await _store.Items.SaveAsync(new ItemRecord { Id = id, Booth = new BoothBlock { Name = name } });
        }

        await _store.Extensions.ChangeSchemaAsync(Ns, _ => new ExtensionSchemaFile
        {
            Label = "作り物",
            Software = "作り物の道具",
            Fields =
            [
                new() { Key = "poly", Label = "ポリゴン数", Type = ExtensionFieldTypes.Number, Search = true },
                new() { Key = "fits", Label = "合う", Type = ExtensionFieldTypes.Bool, Search = true },
                new() { Key = "grade", Label = "等級", Type = ExtensionFieldTypes.Choice, Search = true, Options = [new() { Value = "a", Label = "A" }] },
                new() { Key = "made", Label = "作った日", Type = ExtensionFieldTypes.Date, Search = true },
                new() { Key = "tags", Label = "札", Type = ExtensionFieldTypes.TextList, Search = true },
                new() { Key = "avatars", Label = "試したアバター", Type = ExtensionFieldTypes.AvatarList, Search = true },
                new() { Key = "note", Label = "ひとこと", Type = ExtensionFieldTypes.Text, Search = true },
                new() { Key = "link", Label = "ページ", Type = ExtensionFieldTypes.Url, Search = true },

                // メモリに持たない欄：search の無い欄・editable だけの欄（値は持たず「値がある商品」だけ）・表
                new() { Key = "comment", Label = "感想", Type = ExtensionFieldTypes.Text },
                new() { Key = "checked", Label = "見た", Type = ExtensionFieldTypes.Bool, Editable = true },
                new() { Key = "rows", Label = "表", Type = ExtensionFieldTypes.Table, Columns = [new() { Key = "size", Label = "大きさ", Type = ExtensionFieldTypes.Text }] },
            ],
            Hidden = [new() { Key = "old", Label = "古い欄", Type = ExtensionFieldTypes.Text, Search = true }],
        });
        await ValuesAsync(WithValues, """
            {
              "poly": 1500.25, "fits": false, "grade": "a", "made": "2026-11-01", "tags": ["赤", "青"], "avatars": ["9600051"],
              "note": "作り物の文", "link": "https://example.com/a", "comment": "読まない", "checked": true,
              "rows": [{ "size": "M" }], "old": "隠した"
            }
            """);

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
        => _store.Extensions.ChangeValuesAsync(Ns, ExtensionTarget.Item(itemId)!, (_, _) => new ExtensionValueFile
        {
            Values = JsonDocument.Parse(values).RootElement.EnumerateObject().ToDictionary(property => property.Name, property => property.Value.Clone(), StringComparer.Ordinal),
        });

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpMethod method, string path, string? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        using var response = await _client.SendAsync(request);
        return (response.StatusCode, JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone());
    }

    private async Task<Dictionary<string, JsonElement>> ListAsync(HttpMethod method, string path, string? body = null)
    {
        var (status, answer) = await SendAsync(method, path, body);
        Assert.True(status == HttpStatusCode.OK, $"{(int)status} {answer}");
        return answer.GetProperty("items").EnumerateArray().ToDictionary(item => item.GetProperty("id").GetString()!, item => item);
    }

    private static readonly (HttpMethod Method, string Path, string? Body)[] Lists =
    [
        (HttpMethod.Get, "/v1/items?include=extensions", null),
        (HttpMethod.Get, "/v1/items?include=%20extensions%20,", null),
        (HttpMethod.Post, "/v1/search", """{ "include": ["extensions"] }"""),
    ];

    [Fact]
    public async Task 一覧と検索の_include_extensions_は_メモリにある欄だけを1件のGETと同じ値で返す()
    {
        var (status, detail) = await SendAsync(HttpMethod.Get, $"/v1/items/{WithValues}?include=extensions");
        Assert.Equal(HttpStatusCode.OK, status);
        var full = detail.GetProperty("extensions").GetProperty(Ns);

        foreach (var (method, path, body) in Lists)
        {
            var items = await ListAsync(method, path, body);
            var extensions = items[WithValues].GetProperty("extensions");
            Assert.Equal([Ns], extensions.EnumerateObject().Select(property => property.Name).ToArray());
            var held = extensions.GetProperty(Ns);

            // メモリに持たない欄（search の無い欄・editable だけ・表・隠した欄）は入らない
            Assert.Equal(HeldKeys, held.EnumerateObject().Select(property => property.Name).ToArray());
            foreach (var property in held.EnumerateObject())
            {
                Assert.True(JsonElement.DeepEquals(full.GetProperty(property.Name), property.Value), $"{path} {property.Name}: {property.Value} / {full.GetProperty(property.Name)}");
            }

            // 値の無い商品は空（1件と同じ）
            Assert.Empty(items[WithoutValues].GetProperty("extensions").EnumerateObject());
        }

        // 1件の GET には全部の見える欄が出る（比べた相手が、メモリにある欄より多い事を確かめる）
        Assert.Contains("comment", full.EnumerateObject().Select(property => property.Name));
        Assert.DoesNotContain("old", full.EnumerateObject().Select(property => property.Name));
    }

    /// <summary>
    /// 読めていない欄の一覧（<c>extensionsUnavailable</c>）は、ある時だけ書く。この試験は読み込みを待ってから立てるので、どの答えにも欄ごと無い
    /// （読み込み中・失敗の姿は Query の ExtensionAvailabilityTests）
    /// </summary>
    [Fact]
    public async Task 全部読めていれば_一覧と検索と件数の答えに_extensionsUnavailable_を書かない()
    {
        foreach (var (method, path, body) in Lists.Append((HttpMethod.Post, "/v1/search", """
            { "include": ["extensions"], "where": { "condition": { "kind": "extension", "namespace": "outfit-checker", "field": "poly", "min": 1 } } }
            """)))
        {
            var (status, answer) = await SendAsync(method, path, body);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.False(answer.TryGetProperty("extensionsUnavailable", out _), path);
        }

        var (facetStatus, facets) = await SendAsync(HttpMethod.Post, "/v1/search/facets", """{ "fields": ["extension:outfit-checker/grade"] }""");
        Assert.Equal(HttpStatusCode.OK, facetStatus);
        Assert.Equal(1, facets.GetProperty("extensionGroups").GetProperty("extension:outfit-checker/grade").GetProperty("matched").GetInt32());
        Assert.False(facets.TryGetProperty("extensionsUnavailable", out _));
    }

    [Fact]
    public async Task 頼まなければ_extensions_の欄は出さない()
    {
        foreach (var (method, path, body) in new (HttpMethod, string, string?)[]
        {
            (HttpMethod.Get, "/v1/items", null),
            (HttpMethod.Post, "/v1/search", """{ "include": [] }"""),
            (HttpMethod.Post, "/v1/search", "{}"),
        })
        {
            var items = await ListAsync(method, path, body);
            Assert.All(items.Values, item => Assert.False(item.TryGetProperty("extensions", out _), path));
        }
    }

    [Fact]
    public async Task 値のファイルを開かず_メモリの値を返す()
    {
        // 置き場を通さずに値のファイルを消す（置き場はメモリを直さない）。1件の GET はファイルを読むので消えて見え、一覧はメモリの値のまま
        File.Delete(_store.Extensions.ValuePath(Ns, ExtensionTarget.Item(WithValues)!));

        var (_, detail) = await SendAsync(HttpMethod.Get, $"/v1/items/{WithValues}?include=extensions");
        Assert.Empty(detail.GetProperty("extensions").EnumerateObject());

        foreach (var (method, path, body) in Lists)
        {
            var held = (await ListAsync(method, path, body))[WithValues].GetProperty("extensions").GetProperty(Ns);
            Assert.Equal(1500.25, held.GetProperty("poly").GetDouble());
            Assert.Equal("2026-11-01", held.GetProperty("made").GetString());
        }
    }

    [Theory]
    [InlineData("GET", "/v1/items?include=meta", null)]
    [InlineData("GET", "/v1/items?include=extensions,avatarLinks", null)]
    [InlineData("POST", "/v1/search", """{ "include": ["images"] }""")]
    public async Task 一覧と検索は_extensions_のほかの名前を断る(string method, string path, string? body)
    {
        var (status, answer) = await SendAsync(new HttpMethod(method), path, body);
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("unknownInclude", answer.GetProperty("code").GetString());
    }

    /// <summary>検索の体の include は配列だけ（batch と違い、カンマ区切りの文字列は読まない）。形の誤りは 400 で返し、内部の誤り（500）にしない</summary>
    [Fact]
    public async Task 検索の体のincludeを文字列で送ると400()
    {
        var (status, answer) = await SendAsync(HttpMethod.Post, "/v1/search", """{ "include": "extensions" }""");
        Assert.True(status == HttpStatusCode.BadRequest, $"{(int)status} {answer}");
    }
}

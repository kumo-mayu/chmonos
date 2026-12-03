using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// API を本当に待ち受けさせて HTTP で叩く（守り・口・誤りの答え）。保存先は作り物の写し（一時フォルダ）、ポートは空いている番号。
/// 名前・ID は作り物。
/// </summary>
public sealed class ApiHostTests : IAsyncLifetime
{
    private const string Token = "test-token-0123456789abcdef";
    private const string Origin = "http://localhost:5173";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private WebApplication? _app;
    private HttpClient _client = null!;
    private int _port;

    public async Task InitializeAsync()
    {
        var store = new DataStore(new AppPaths(_root));
        await store.Items.SaveAsync(new ItemRecord
        {
            Id = "9600001",
            Booth = new BoothBlock { Name = "作り物の夏服", Tags = ["夏"] },
            Local = new LocalBlock { LocalFiles = [new LocalFileRecord { Hash = new string('A', 64), Paths = [@"D:\files\summer.zip"], SizeBytes = 1 }] },
        });
        await store.Items.SaveAsync(new ItemRecord { Id = "9600002", Booth = new BoothBlock { Name = "作り物の冬服" } });

        var images = Path.Combine(_root, "images", "9600001");
        Directory.CreateDirectory(images);
        await File.WriteAllBytesAsync(Path.Combine(images, "0011223344.webp"), [1, 2, 3]);

        (_app, _, _) = await ApiHost.BuildAsync(new ApiHostOptions(_root, 0, Token, [Origin]));
        await _app.StartAsync();
        _port = new Uri(_app.Urls.Single()).Port;
        _client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_port}") };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private HttpRequestMessage Request(HttpMethod method, string path, bool token = true, string? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (token)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        }

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        return request;
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private static async Task AssertProblem(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(code, (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task 動いているかとバージョンは_トークンなしで答える()
    {
        var health = await JsonOf(await _client.SendAsync(Request(HttpMethod.Get, "/v1/health", token: false)));
        Assert.Equal("ok", health.GetProperty("status").GetString());
        Assert.Equal(2, health.GetProperty("itemCount").GetInt32());

        var version = await JsonOf(await _client.SendAsync(Request(HttpMethod.Get, "/v1/version", token: false)));
        Assert.Equal("v1", version.GetProperty("api").GetString());
        Assert.Contains("他の人に渡したり", version.GetProperty("notice").GetString());
    }

    [Fact]
    public async Task 仕様書はトークンなしで返し_URLと答えの型が載っている()
    {
        var response = await _client.SendAsync(Request(HttpMethod.Get, "/v1/openapi.json", token: false));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var document = await JsonOf(response);

        Assert.Equal("Chmonos API", document.GetProperty("info").GetProperty("title").GetString());
        var paths = document.GetProperty("paths");
        foreach (var path in new[] { "/v1/items/{id}", "/v1/search", "/v1/search/facets", "/v1/files/lookup", "/v1/changes", "/v1/events", "/v1/items/{id}/unitypackage-assets", "/v1/unitypackages/lookup", "/v1/unity-scans", "/v1/files/locations", "/v1/zip-images/lookup", "/v1/notifications/archive/{month}", "/v1/unresolved/candidates", "/v1/recent", "/v1/folders", "/v1/excluded", "/v1/unresolved", "/v1/conversion-pairs", "/v1/saved-searches" })
        {
            Assert.True(paths.TryGetProperty(path, out _), path);
        }

        // 1件ずつ引く GET と、まとめて引く POST の両方が載る（plan 32）
        Assert.True(paths.GetProperty("/v1/files/lookup").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/v1/files/lookup").TryGetProperty("post", out _));

        // アプリからの知らせの口は外の道具向けではないので載せない
        Assert.False(paths.TryGetProperty("/internal/busy", out _));
        // トークンの要る URL にだけ、Bearer の印を付ける
        Assert.Equal("bearer", document.GetProperty("components").GetProperty("securitySchemes").GetProperty("bearer").GetProperty("scheme").GetString());
        Assert.True(paths.GetProperty("/v1/items/{id}").GetProperty("get").TryGetProperty("security", out _));
        Assert.False(paths.GetProperty("/v1/health").GetProperty("get").TryGetProperty("security", out _));

        var schemas = document.GetProperty("components").GetProperty("schemas");
        Assert.True(schemas.TryGetProperty("ItemDetail", out var detail));
        Assert.True(detail.GetProperty("properties").TryGetProperty("compatibleAvatars", out _));
        Assert.True(schemas.TryGetProperty("SearchRequest", out _));
    }

    /// <summary>
    /// 仕様書の「必須」と誤りの答えを、実際の受け方に合わせる（2026-10-14。仕様書から作ったコードが、省ける欄を全部送らせていた）。
    /// 要求の省ける欄・頼んだときだけ出す欄は必須にしない。書き込みの道にも誤りの答えを載せる。送る状態の値は列挙する
    /// </summary>
    [Fact]
    public async Task 仕様書は_省ける欄を必須にせず_書き込みの誤りと送る状態の値を載せる()
    {
        var document = await JsonOf(await _client.SendAsync(Request(HttpMethod.Get, "/v1/openapi.json", token: false)));
        var schemas = document.GetProperty("components").GetProperty("schemas");

        static IReadOnlyList<string> Required(JsonElement schema)
            => schema.TryGetProperty("required", out var required) ? required.EnumerateArray().Select(name => name.GetString()!).ToList() : [];

        Assert.Empty(Required(schemas.GetProperty("UnitySendRequest")));
        Assert.Empty(Required(schemas.GetProperty("RevealRequest")));
        Assert.DoesNotContain("detached", Required(schemas.GetProperty("ModificationMemberRef")));
        Assert.Contains("itemId", Required(schemas.GetProperty("ModificationMemberRef")));

        // 要求の中の入れ子の型も、省ける欄だけを外す（点検40：最上位にしか効いていなかった）
        var choice = Required(schemas.GetProperty("UnitySendChoice"));
        Assert.DoesNotContain("zipHash", choice);
        Assert.Contains("index", choice);
        Assert.Contains("entry", choice);

        var send = document.GetProperty("paths").GetProperty("/v1/items/{id}/send-to-unity").GetProperty("post").GetProperty("responses");
        Assert.True(send.TryGetProperty("409", out _));
        Assert.True(send.TryGetProperty("403", out _));

        var states = schemas.GetProperty("UnitySendStatus").GetProperty("properties").GetProperty("state").GetProperty("enum")
            .EnumerateArray().Select(value => value.GetString()).ToList();
        Assert.Contains("imported", states);
        Assert.Contains("editorClosed", states);
    }

    /// <summary>
    /// 頼んだときだけ出す欄（<c>include=</c>）は答えの仕様書でも必須にしない（出さないときは項目ごと無いので、必須だと仕様書から作ったコードが読めない）。
    /// ふつうの欄は必須のまま（一覧が空で通る試験にしないため）
    /// </summary>
    [Fact]
    public async Task 仕様書は_頼んだときだけ出す欄を必須にせず_ふつうの欄は必須にする()
    {
        var document = await JsonOf(await _client.SendAsync(Request(HttpMethod.Get, "/v1/openapi.json", token: false)));
        var schemas = document.GetProperty("components").GetProperty("schemas");

        static IReadOnlyList<string> Required(JsonElement schema)
            => schema.TryGetProperty("required", out var required) ? required.EnumerateArray().Select(name => name.GetString()!).ToList() : [];

        var detail = Required(schemas.GetProperty("ItemDetail"));
        foreach (var name in new[] { "images", "avatarLinks", "meta", "variationTargetSources", "conversionTargets", "contentUpdate", "extensions" })
        {
            Assert.DoesNotContain(name, detail);
        }

        Assert.Contains("id", detail);
        Assert.Contains("folders", detail);

        // 保存した検索の search の中は値のある欄だけを書くので、省く欄は必須にしない。外側の欄は null でも書くので必須のまま
        Assert.Empty(Required(schemas.GetProperty("SavedSearchQuery")));
        Assert.DoesNotContain("values", Required(schemas.GetProperty("ConditionRequest")));
        Assert.DoesNotContain("condition", Required(schemas.GetProperty("SearchExpression")));
        Assert.DoesNotContain("targets", Required(schemas.GetProperty("TextOptionsRequest")));
        var saved = Required(schemas.GetProperty("SavedSearchRef"));
        foreach (var name in new[] { "name", "folder", "sort", "view", "search", "unconverted" })
        {
            Assert.Contains(name, saved);
        }

        Assert.Contains("conversion", detail);

        // 一覧・検索の要約の extensions も頼んだときだけ（2026-12-03）
        var summary = Required(schemas.GetProperty("ItemSummary"));
        Assert.DoesNotContain("extensions", summary);
        Assert.Contains("id", summary);

        // 読めていない拡張の欄の一覧は、ある時だけ書く（2026-12-03）。理由は列挙する
        Assert.DoesNotContain("extensionsUnavailable", Required(schemas.GetProperty("SearchPage")));
        Assert.Contains("items", Required(schemas.GetProperty("SearchPage")));
        Assert.DoesNotContain("extensionsUnavailable", Required(schemas.GetProperty("FacetsAnswer")));
        var reasons = schemas.GetProperty("ExtensionUnavailable").GetProperty("properties").GetProperty("reason").GetProperty("enum")
            .EnumerateArray().Select(value => value.GetString()).ToList();
        Assert.Equal(["loading", "failed"], reasons);

        var file = Required(schemas.GetProperty("FileRef"));
        Assert.DoesNotContain("contents", file);
        Assert.Contains("hash", file);

        // 内部の一覧（2026-11-27）は続きの印も null で必ず返す
        foreach (var page in new[] { "RecentPage", "FolderPage", "ExcludedPage", "UnresolvedPage" })
        {
            Assert.Equal(["items", "nextCursor", "total"], Required(schemas.GetProperty(page)).Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public async Task 答えにETagを付け_変わっていなければ304を返す()
    {
        var first = await _client.SendAsync(Request(HttpMethod.Get, "/v1/items/9600001"));
        var tag = first.Headers.ETag;
        Assert.NotNull(tag);

        var again = Request(HttpMethod.Get, "/v1/items/9600001");
        again.Headers.IfNoneMatch.Add(tag);
        var unchanged = await _client.SendAsync(again);
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Empty(await unchanged.Content.ReadAsByteArrayAsync());

        // 頼む物（include）が違えば中身が違うので、印も違う
        var included = await _client.SendAsync(Request(HttpMethod.Get, "/v1/items/9600001?include=avatarLinks"));
        Assert.NotEqual(tag, included.Headers.ETag);

        // 弱い印（W/）も中身が同じなら同じと見る（点検31）
        var weak = Request(HttpMethod.Get, "/v1/items/9600001");
        weak.Headers.TryAddWithoutValidation("If-None-Match", "W/" + tag!.Tag);
        Assert.Equal(HttpStatusCode.NotModified, (await _client.SendAsync(weak)).StatusCode);

        // POST（batch・検索）は 304 を返さない
        var batch = Request(HttpMethod.Post, "/v1/items/batch", body: """{"ids":["9600001"]}""");
        var batchTag = (await _client.SendAsync(batch)).Headers.ETag;
        var batchAgain = Request(HttpMethod.Post, "/v1/items/batch", body: """{"ids":["9600001"]}""");
        batchAgain.Headers.IfNoneMatch.Add(batchTag!);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(batchAgain)).StatusCode);
    }

    /// <summary>まとめて引く件数は検索の limit と同じ上限（200件）。上限を外しても落ちる試験が無かった（2026-11-28 の点検）</summary>
    [Fact]
    public async Task まとめて引くのは上限の件数までで_1件多いと断る()
    {
        static string Ids(int count) => JsonSerializer.Serialize(new { ids = Enumerable.Range(0, count).Select(index => (9700000 + index).ToString()).ToArray() });

        var atLimit = await _client.SendAsync(Request(HttpMethod.Post, "/v1/items/batch", body: Ids(Chmonos.Query.Search.SearchEngine.MaxLimit)));
        Assert.Equal(HttpStatusCode.OK, atLimit.StatusCode);
        Assert.Equal(Chmonos.Query.Search.SearchEngine.MaxLimit, (await JsonOf(atLimit)).GetProperty("missing").GetArrayLength());

        var over = await _client.SendAsync(Request(HttpMethod.Post, "/v1/items/batch", body: Ids(Chmonos.Query.Search.SearchEngine.MaxLimit + 1)));
        await AssertProblem(over, HttpStatusCode.BadRequest, "invalidLimit");
    }

    [Fact]
    public async Task トークンが無い_違うときは断る()
    {
        var none = await _client.SendAsync(Request(HttpMethod.Get, "/v1/items", token: false));
        await AssertProblem(none, HttpStatusCode.Unauthorized, "unauthorized");
        Assert.Equal("Bearer", none.Headers.WwwAuthenticate.Single().Scheme);

        var wrong = Request(HttpMethod.Get, "/v1/items", token: false);
        wrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");
        await AssertProblem(await _client.SendAsync(wrong), HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Fact]
    public async Task Hostが自分でなければ断る()
    {
        // 他所のドメインを 127.0.0.1 へ向け直す手口（DNS rebinding）は、Host が他所のまま届く
        var request = Request(HttpMethod.Get, "/v1/health", token: false);
        request.Headers.Host = $"evil.example:{_port}";
        await AssertProblem(await _client.SendAsync(request), HttpStatusCode.BadRequest, "invalidHost");

        var localhost = Request(HttpMethod.Get, "/v1/health", token: false);
        localhost.Headers.Host = $"localhost:{_port}";
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(localhost)).StatusCode);
    }

    [Fact]
    public async Task 許可したオリジンのページにだけCORSの許可を出す()
    {
        var preflight = Request(HttpMethod.Options, "/v1/items", token: false);
        preflight.Headers.Add("Origin", Origin);
        preflight.Headers.Add("Access-Control-Request-Method", "GET");
        preflight.Headers.Add("Access-Control-Request-Headers", "authorization");
        var answer = await _client.SendAsync(preflight);
        Assert.Equal(HttpStatusCode.NoContent, answer.StatusCode);
        Assert.Equal(Origin, answer.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("Authorization", answer.Headers.GetValues("Access-Control-Allow-Headers").Single());

        // 許したページが ETag で取り直せるように、印を見せ、If-None-Match を許す（点検31）
        Assert.Contains("If-None-Match", answer.Headers.GetValues("Access-Control-Allow-Headers").Single());

        // 拡張データの書き込みで上書きを防ぐ印 If-Match も許す（許さないと、ブラウザが本番の要求を送らない。Codex 点検 2026-12-01 の 6）
        Assert.Contains("If-Match", answer.Headers.GetValues("Access-Control-Allow-Headers").Single().Split(", "));

        var allowed = Request(HttpMethod.Get, "/v1/items");
        allowed.Headers.Add("Origin", Origin);
        var page = await _client.SendAsync(allowed);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal(Origin, page.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("ETag", page.Headers.GetValues("Access-Control-Expose-Headers").Single());

        var other = Request(HttpMethod.Get, "/v1/health", token: false);
        other.Headers.Add("Origin", "https://evil.example");
        await AssertProblem(await _client.SendAsync(other), HttpStatusCode.Forbidden, "originNotAllowed");
    }

    [Fact]
    public async Task 商品と検索を答える()
    {
        var item = await JsonOf(await _client.SendAsync(Request(HttpMethod.Get, "/v1/items/9600001")));
        Assert.Equal("作り物の夏服", item.GetProperty("name").GetString());
        Assert.False(item.TryGetProperty("avatarLinks", out _));

        var included = await JsonOf(await _client.SendAsync(Request(HttpMethod.Get, "/v1/items/9600001?include=avatarLinks")));
        Assert.Equal(JsonValueKind.Array, included.GetProperty("avatarLinks").GetProperty("avatars").ValueKind);

        var search = await JsonOf(await _client.SendAsync(Request(HttpMethod.Post, "/v1/search", body: """{"where":{"text":"夏"}}""")));
        Assert.Equal(["9600001"], search.GetProperty("items").EnumerateArray().Select(entry => entry.GetProperty("id").GetString()));

        var list = await JsonOf(await _client.SendAsync(Request(HttpMethod.Get, "/v1/items?sort=id:desc&limit=1")));
        Assert.Equal("9600002", list.GetProperty("items")[0].GetProperty("id").GetString());
        Assert.Equal(JsonValueKind.String, list.GetProperty("nextCursor").ValueKind);

        var batch = await JsonOf(await _client.SendAsync(Request(HttpMethod.Post, "/v1/items/batch", body: """{"ids":["9600002","9999999"]}""")));
        Assert.Equal("9600002", batch.GetProperty("items")[0].GetProperty("id").GetString());
        Assert.Equal("9999999", batch.GetProperty("missing")[0].GetString());

        var lookup = await JsonOf(await _client.SendAsync(Request(HttpMethod.Get, "/v1/files/lookup?path=" + Uri.EscapeDataString(@"d:\FILES\summer.zip"))));
        Assert.Equal("9600001", lookup[0].GetProperty("itemId").GetString());
    }

    [Fact]
    public async Task 読めない問い合わせは_決まった名前の誤りで返す()
    {
        await AssertProblem(await _client.SendAsync(Request(HttpMethod.Get, "/v1/items/9999999")), HttpStatusCode.NotFound, "itemNotFound");
        await AssertProblem(await _client.SendAsync(Request(HttpMethod.Get, "/v1/items/9600001?include=avatars")), HttpStatusCode.BadRequest, "unknownInclude");
        await AssertProblem(await _client.SendAsync(Request(HttpMethod.Post, "/v1/search", body: "{ 読めない")), HttpStatusCode.BadRequest, "invalidJson");
        await AssertProblem(await _client.SendAsync(Request(HttpMethod.Post, "/v1/search", body: """{"where":{"condition":{"kind":"無い"}}}""")), HttpStatusCode.BadRequest, "unknownCondition");
        await AssertProblem(await _client.SendAsync(Request(HttpMethod.Get, "/v1/items?limit=999")), HttpStatusCode.BadRequest, "invalidLimit");
    }

    [Fact]
    public async Task 画像は写しが知っている名前だけ返す()
    {
        var image = await _client.SendAsync(Request(HttpMethod.Get, "/v1/images/9600001/0011223344.webp"));
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/webp", image.Content.Headers.ContentType?.MediaType);
        Assert.Equal([1, 2, 3], await image.Content.ReadAsByteArrayAsync());

        // 保存先の外を組ませない（名前で場所を組まず、写しの一覧から選ぶ）
        await AssertProblem(await _client.SendAsync(Request(HttpMethod.Get, "/v1/images/9600001/..%5C..%5Csettings.json")), HttpStatusCode.NotFound, "imageNotFound");
        await AssertProblem(await _client.SendAsync(Request(HttpMethod.Get, "/v1/images/9600001/settings.json")), HttpStatusCode.NotFound, "imageNotFound");
    }
}

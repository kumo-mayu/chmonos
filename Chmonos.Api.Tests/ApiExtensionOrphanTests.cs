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
/// 商品はもう無いのに残った値（docs/spec/local-api-extensions-api.md「値を書いた商品の一覧」の「残った値」）：
/// 持ち主だけが一覧の <c>?include=orphaned</c> で見つけ、値・メモ欄を読んで消せる。書くのは今どおり断り、ほかのソフトには見せない。
/// 試験ごとにアプリを立て直すので、試験の数を絞り1つの中で続けて確かめる（Api.Tests を重くしない）。商品・ソフトの名前・名前空間は作り物
/// </summary>
public sealed class ApiExtensionOrphanTests : IAsyncLifetime
{
    private const string Legacy = "extension-orphan-legacy-token-0123456789";
    private const string TokenA = "extension-orphan-token-a-0123456789";
    private const string TokenB = "extension-orphan-token-b-0123456789";
    private const string Ns = "outfit-checker";
    private const string Other = "other-tool";

    private const string Live = "9800001";          // 写しにある商品
    private const string LeftValue = "9809999";     // 値とメモ欄が残った商品
    private const string LeftMemo = "9809998";      // メモ欄だけが残った商品
    private const string OtherLeft = "9809997";     // ほかのソフトの値だけが残った商品
    private const string NotLoaded = "9809996";     // 記録はあるが写しの読み直しの前の商品
    private const string NoFile = "9809995";        // 何も無い商品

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

    private async Task WriteMemoAsync(string ns, string itemId)
        => await _store.Extensions.ChangeMemoAsync(ns, ExtensionTarget.Item(itemId)!, _ => new ExtensionMemoFile { Memo = JsonDocument.Parse("{\"sync\":1}").RootElement.Clone() });

    private string ValueFile(string ns, string id) => _store.Extensions.ValuePath(ns, ExtensionTarget.Item(id)!);

    private string MemoFile(string ns, string id) => _store.Extensions.MemoPath(ns, ExtensionTarget.Item(id)!);

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true, AllowWrites = true });
        JsonStore.Write(_store.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [Client("a", TokenA, Ns, ApiScopes.Extensions), Client("b", TokenB, Other, ApiScopes.Extensions)],
        });
        await _store.Items.SaveAsync(new ItemRecord { Id = Live, Booth = new BoothBlock { Name = "作り物の帽子" } });
        await _store.Extensions.ChangeSchemaAsync(Ns, _ => Schema("作り物の道具a"));
        await _store.Extensions.ChangeSchemaAsync(Other, _ => Schema("作り物の道具b"));

        await WriteValueAsync(Ns, Live);
        await WriteValueAsync(Ns, LeftValue);
        await WriteMemoAsync(Ns, LeftValue);
        await WriteMemoAsync(Ns, LeftMemo);
        await WriteValueAsync(Other, OtherLeft);

        // 名前が商品の ID の形に合わないファイルは拾わない（手で置いた物）
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(ValueFile(Ns, Live))!, "not-an-id.json"), "{}");

        // 命令の口は本物の CommandHandler（DELETE が UiCommand を通り、錠の中の確かめまで通す）
        var handler = new CommandHandler(null!, null!) { Extensions = _store.Extensions };
        var hooks = new ApiWriteHooks((command, token) => handler.ExecuteAsync(command, cancellationToken: token));
        (_app, _, _) = await ApiHost.BuildAsync(new ApiHostOptions(_root, 0, Legacy, [], Watch: false, Store: _store, Writes: hooks));
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{new Uri(_app.Urls.Single()).Port}") };

        // 写しを作った後に記録ができた商品（付け替えの直後など）。見張りを止めてあるので写しには入らない
        await _store.Items.SaveAsync(new ItemRecord { Id = NotLoaded, Booth = new BoothBlock { Name = "作り物の靴" } });
        await WriteValueAsync(Ns, NotLoaded);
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

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpMethod method, string path, string token = TokenA, string? body = null)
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

    private static string? Code(JsonElement problem) => problem.ValueKind == JsonValueKind.Object && problem.TryGetProperty("code", out var code) ? code.GetString() : null;

    private static List<string> Strings(JsonElement page, string name) => [.. page.GetProperty(name).EnumerateArray().Select(id => id.GetString()!)];

    [Fact]
    public async Task 一覧は持ち主が頼んだ時だけ残った_ID_を返し_付けない時とほかのソフトには見せない()
    {
        // 持ち主：値かメモ欄の残った商品だけ。記録のある商品・ほかのソフトの分・形の外れたファイルは入れない
        var (status, page) = await SendAsync(HttpMethod.Get, $"/v1/extensions/{Ns}/items?include=orphaned&limit=1");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal([LeftMemo, LeftValue], Strings(page, "orphanedIds"));
        Assert.Equal([Live], Strings(page, "ids"));
        Assert.Equal(1, page.GetProperty("total").GetInt32());

        // 付けない時は今のまま（欄ごと出さない）
        var (_, plain) = await SendAsync(HttpMethod.Get, $"/v1/extensions/{Ns}/items");
        Assert.False(plain.TryGetProperty("orphanedIds", out _));
        Assert.Equal([Live], Strings(plain, "ids"));

        // ほかのソフト・古いトークンが付けたら断る（黙って外すと「0件」と取り違える）
        foreach (var (token, code) in new[] { (TokenB, "notOwner"), (Legacy, "scopeNotGranted") })
        {
            var (refused, problem) = await SendAsync(HttpMethod.Get, $"/v1/extensions/{Ns}/items?include=orphaned", token);
            Assert.Equal((HttpStatusCode.Forbidden, code), (refused, Code(problem)));
        }
    }

    [Fact]
    public async Task 持ち主は残った値とメモ欄を読め_ほかのソフトとファイルの無い商品は今どおり_404()
    {
        var (status, values) = await SendAsync(HttpMethod.Get, $"/v1/items/{LeftValue}/extensions/{Ns}?include=hidden");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("あり", values.GetProperty("values").GetProperty("note").GetString());

        var (memoStatus, memo) = await SendAsync(HttpMethod.Get, $"/v1/items/{LeftMemo}/extensions/{Ns}/memo");
        Assert.Equal(HttpStatusCode.OK, memoStatus);
        Assert.Equal(1, memo.GetProperty("memo").GetProperty("sync").GetInt32());

        // ほかのソフトには、ファイルが在っても無い商品として答える
        foreach (var token in new[] { TokenB, Legacy })
        {
            var (refused, problem) = await SendAsync(HttpMethod.Get, $"/v1/items/{LeftValue}/extensions/{Ns}", token);
            Assert.Equal((HttpStatusCode.NotFound, "itemNotFound"), (refused, Code(problem)));
        }

        // 持ち主でも、ファイルの無い商品・ほかの名前空間にだけ残った商品・写しの読み直しの前の商品は今どおり
        foreach (var id in new[] { NoFile, OtherLeft, NotLoaded })
        {
            var (missing, problem) = await SendAsync(HttpMethod.Get, $"/v1/items/{id}/extensions/{Ns}");
            Assert.Equal((HttpStatusCode.NotFound, "itemNotFound"), (missing, Code(problem)));
        }
    }

    [Fact]
    public async Task 残った商品への書き込みは今どおり断り_ファイルを変えない()
    {
        var before = File.ReadAllText(ValueFile(Ns, LeftValue));
        var beforeMemo = File.ReadAllText(MemoFile(Ns, LeftValue));

        var put = await SendAsync(HttpMethod.Put, $"/v1/items/{LeftValue}/extensions/{Ns}", body: """{ "values": { "note": "書き換え" } }""");
        var patch = await SendAsync(HttpMethod.Patch, $"/v1/items/{LeftValue}/extensions/{Ns}", body: """{ "values": { "note": "書き換え" } }""");
        var memo = await SendAsync(HttpMethod.Put, $"/v1/items/{LeftValue}/extensions/{Ns}/memo", body: """{ "memo": null }""");
        var batch = await SendAsync(
            HttpMethod.Post,
            $"/v1/extensions/{Ns}/batch",
            body: $$"""{ "entries": [ { "target": "items", "key": "{{LeftValue}}", "mode": "patch", "values": { "note": "書き換え" } } ] }""");

        Assert.Equal((HttpStatusCode.NotFound, "itemNotFound"), (put.Status, Code(put.Body)));
        Assert.Equal((HttpStatusCode.NotFound, "itemNotFound"), (patch.Status, Code(patch.Body)));
        Assert.Equal((HttpStatusCode.NotFound, "itemNotFound"), (memo.Status, Code(memo.Body)));
        Assert.Equal((HttpStatusCode.BadRequest, "invalidBatch"), (batch.Status, Code(batch.Body)));
        var refused = Assert.Single(batch.Body.GetProperty("errors").EnumerateArray());
        Assert.Equal((404, "itemNotFound"), (refused.GetProperty("status").GetInt32(), refused.GetProperty("code").GetString()));
        Assert.Equal(before, File.ReadAllText(ValueFile(Ns, LeftValue)));
        Assert.Equal(beforeMemo, File.ReadAllText(MemoFile(Ns, LeftValue)));
    }

    [Fact]
    public async Task 持ち主は残った値とメモ欄を名指しで消せ_ほかのソフトは消せない()
    {
        var (refused, problem) = await SendAsync(HttpMethod.Delete, $"/v1/items/{LeftValue}/extensions/{Ns}", TokenB);
        Assert.Equal((HttpStatusCode.Forbidden, "notOwner"), (refused, Code(problem)));
        Assert.True(File.Exists(ValueFile(Ns, LeftValue)));

        // 値を消してもメモ欄は残る（今の DELETE と同じ）。残っている間は一覧にも出る
        var (deleted, _) = await SendAsync(HttpMethod.Delete, $"/v1/items/{LeftValue}/extensions/{Ns}");
        Assert.Equal(HttpStatusCode.NoContent, deleted);
        Assert.False(File.Exists(ValueFile(Ns, LeftValue)));
        Assert.True(File.Exists(MemoFile(Ns, LeftValue)));
        var (_, page) = await SendAsync(HttpMethod.Get, $"/v1/extensions/{Ns}/items?include=orphaned");
        Assert.Equal([LeftMemo, LeftValue], Strings(page, "orphanedIds"));

        var (memoDeleted, _) = await SendAsync(HttpMethod.Delete, $"/v1/items/{LeftValue}/extensions/{Ns}/memo");
        Assert.Equal(HttpStatusCode.NoContent, memoDeleted);
        Assert.False(File.Exists(MemoFile(Ns, LeftValue)));

        // 名指しした1件だけを消す。ファイルが無くなれば、持ち主にも今どおり 404
        Assert.True(File.Exists(MemoFile(Ns, LeftMemo)));
        var (_, after) = await SendAsync(HttpMethod.Get, $"/v1/extensions/{Ns}/items?include=orphaned");
        Assert.Equal([LeftMemo], Strings(after, "orphanedIds"));
        var (gone, goneProblem) = await SendAsync(HttpMethod.Delete, $"/v1/items/{LeftValue}/extensions/{Ns}");
        Assert.Equal((HttpStatusCode.NotFound, "itemNotFound"), (gone, Code(goneProblem)));

        // 変化の知らせは今の DELETE と同じ形で流す
        var (_, changes) = await SendAsync(HttpMethod.Get, "/v1/changes?since=0", TokenB);
        Assert.Contains(
            changes.GetProperty("changes").EnumerateArray(),
            change => change.GetProperty("kind").GetString() == "extensions"
                && string.Join('/', change.GetProperty("parts").EnumerateArray().Select(part => part.GetString())) == $"{Ns}/items/{LeftValue}");
    }
}

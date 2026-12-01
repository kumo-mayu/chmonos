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
/// 外のソフトの情報の値をまとめて書く <c>POST /v1/extensions/{ns}/batch</c>（docs/spec/local-api-extensions-api.md「まとめて書く」）：
/// 1件でも誤りがあれば何も書かない・件数の上限・確かめた後に付け先が消えた件の missing・錠の中で断った件の failed・持ち主だけ・
/// 変化の知らせは付け先の種類ごとに1件（並んで来たほかの書き込みの知らせは1件ずつのまま）。
/// 命令の口は本物の <see cref="CommandHandler"/>。商品・ソフトの名前・名前空間は作り物
/// </summary>
public sealed class ApiExtensionBatchTests : IAsyncLifetime
{
    private const string Legacy = "extension-batch-legacy-token-0123456789";
    private const string TokenA = "extension-batch-token-a-0123456789";
    private const string TokenB = "extension-batch-token-b-0123456789";
    private const string Ns = "outfit-checker";
    private const string BatchPath = "/v1/extensions/outfit-checker/batch";

    /// <summary>
    /// 試験の大半で使う商品の数（送る3件と、誤りの件が指す1件）。上限の200件を書く試験だけ、商品を足してから API を立て直す
    /// （毎回201件を作ると、この組だけで Api.Tests が重くなった：統合の前後で86秒→105秒）
    /// </summary>
    private const int ItemCount = 4;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private WebApplication? _app;
    private DataStore _store = null!;
    private HttpClient _client = null!;

    /// <summary>命令を流す直前に割り込む（確かめた後・書く前に付け先が消えた・宣言が変わった、を作る）。</summary>
    private Func<UiCommand, Task>? _beforeExecute;

    private static string ItemId(int index) => (9700000 + index).ToString(System.Globalization.CultureInfo.InvariantCulture);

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
        await SaveItemsAsync(0, ItemCount);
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

        await StartHostAsync();
    }

    private async Task SaveItemsAsync(int from, int to)
    {
        for (var i = from; i < to; i++)
        {
            await _store.Items.SaveAsync(new ItemRecord { Id = ItemId(i), Booth = new BoothBlock { Name = "作り物の帽子" } });
        }
    }

    /// <summary>API を立てる。商品の写しは立てた時に読むので、商品を足した後は止めてから立て直す。</summary>
    private async Task StartHostAsync()
    {
        var handler = new CommandHandler(null!, null!) { Extensions = _store.Extensions };
        var hooks = new ApiWriteHooks(async (command, token) =>
        {
            if (_beforeExecute is { } before)
            {
                await before(command);
            }

            return await handler.ExecuteAsync(command, cancellationToken: token);
        });
        (_app, _, _) = await ApiHost.BuildAsync(new ApiHostOptions(_root, 0, Legacy, [], Watch: false, Store: _store, Writes: hooks));
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{new Uri(_app.Urls.Single()).Port}") };
    }

    public async Task DisposeAsync()
    {
        await StopHostAsync();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private async Task StopHostAsync()
    {
        _client.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
            _app = null;
        }
    }

    private async Task<(HttpStatusCode Status, JsonElement Body, string? Tag)> SendAsync(HttpMethod method, string path, string? body = null, string token = TokenA)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        using var response = await _client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone(), response.Headers.ETag?.Tag);
    }

    private Task<(HttpStatusCode Status, JsonElement Body, string? Tag)> BatchAsync(IEnumerable<string> entries, string token = TokenA)
        => SendAsync(HttpMethod.Post, BatchPath, $$"""{ "entries": [ {{string.Join(",", entries)}} ] }""", token);

    private static string Entry(int item, string values, string mode = "patch")
        => $$"""{ "target": "items", "key": "{{ItemId(item)}}", "mode": "{{mode}}", "values": {{values}} }""";

    private string ValueFile(int item) => Path.Combine(_root, "extensions", Ns, "items", ItemId(item) + ".json");

    private static string Code(JsonElement problem) => problem.GetProperty("code").GetString()!;

    private static (int Status, string Code) OnlyError(JsonElement problem)
    {
        var error = Assert.Single(problem.GetProperty("errors").EnumerateArray());
        return (error.GetProperty("status").GetInt32(), error.GetProperty("code").GetString()!);
    }

    private async Task<List<string>> ExtensionChangesAsync()
    {
        var (_, changes, _) = await SendAsync(HttpMethod.Get, "/v1/changes?since=0", token: TokenB);
        return changes.GetProperty("changes").EnumerateArray()
            .Where(change => change.GetProperty("kind").GetString() == "extensions")
            .Select(change => string.Join('/', change.GetProperty("parts").EnumerateArray().Select(part => part.GetString())))
            .ToList();
    }

    /// <summary>値の知らせの parts・itemIds・changedBy（宣言の知らせは除く）。</summary>
    private async Task<List<(string Parts, List<string> ItemIds, string? ChangedBy)>> ValueChangesAsync()
    {
        var (_, changes, _) = await SendAsync(HttpMethod.Get, "/v1/changes?since=0", token: TokenB);
        return changes.GetProperty("changes").EnumerateArray()
            .Where(change => change.GetProperty("kind").GetString() == "extensions" && change.GetProperty("parts")[1].GetString() != "schema")
            .Select(change => (
                string.Join('/', change.GetProperty("parts").EnumerateArray().Select(part => part.GetString())),
                change.GetProperty("itemIds").EnumerateArray().Select(id => id.GetString()!).ToList(),
                change.TryGetProperty("changedBy", out var by) ? by.GetString() : null))
            .ToList();
    }

    [Fact]
    public async Task put_と_patch_と全体をまとめて書け_付け先の種類ごとに1件知らせる()
    {
        await _store.Extensions.ChangeValuesAsync(Ns, ExtensionTarget.Item(ItemId(1))!, (_, _) =>
            new ExtensionValueFile { Values = new() { ["note"] = JsonDocument.Parse("\"前から\"").RootElement.Clone() } });

        var (status, body, _) = await BatchAsync(
        [
            Entry(0, """{ "polyCount": 1, "note": "一" }""", "put"),
            Entry(1, """{ "polyCount": 2 }"""),
            """{ "target": "global", "values": { "note": "全体" } }""",
        ]);

        Assert.Equal(HttpStatusCode.OK, status);
        var written = body.GetProperty("written").EnumerateArray().ToList();
        Assert.Equal([0, 1, 2], written.Select(entry => entry.GetProperty("index").GetInt32()));
        Assert.Empty(body.GetProperty("missing").EnumerateArray());
        Assert.Empty(body.GetProperty("failed").EnumerateArray());

        // patch は名指しした欄だけ書くので、前からの欄が残る
        var (_, read, tag) = await SendAsync(HttpMethod.Get, $"/v1/items/{ItemId(1)}/extensions/{Ns}", token: TokenB);
        Assert.Equal("前から", read.GetProperty("values").GetProperty("note").GetString());
        Assert.Equal(2, read.GetProperty("values").GetProperty("polyCount").GetInt32());
        Assert.Equal(tag, written[1].GetProperty("etag").GetString());

        var (_, global, _) = await SendAsync(HttpMethod.Get, $"/v1/extensions/{Ns}/data", token: TokenB);
        Assert.Equal("全体", global.GetProperty("values").GetProperty("note").GetString());

        // 鍵を省いた範囲の知らせ。商品は書いた ID を itemIds に載せる
        AssertChanges([($"{Ns}/items", [ItemId(0), ItemId(1)], Ns), ($"{Ns}/global", [], Ns)], await ValueChangesAsync());
    }

    [Fact]
    public async Task 商品以外の付け先は_書いた鍵を_keys_に載せ_商品と全体には載せない()
    {
        // 改変・ファイル・ショップは鍵が無いと、受け手はどれを読み直すか決められない（値のある付け先を引く口も商品にしか無い。ユーザ判断 2026-12-01）
        // ショップとファイルは記録に在る物だけが付け先になるので、2つのショップと1つのファイルを持つ商品を足して立て直す
        var hash = new string('a', 64);
        await StopHostAsync();
        await _store.Items.SaveAsync(new ItemRecord
        {
            Id = "9709001",
            Booth = new BoothBlock { Name = "作り物の靴", Shop = new BoothShop { Name = "作り物の店", Subdomain = "sample-shop" } },
            Local = new LocalBlock { LocalFiles = [new LocalFileRecord { Hash = hash.ToUpperInvariant(), Paths = [@"D:\作り物\shoes.zip"], SizeBytes = 1 }] },
        });
        await _store.Items.SaveAsync(new ItemRecord
        {
            Id = "9709002",
            Booth = new BoothBlock { Name = "作り物の鞄", Shop = new BoothShop { Name = "作り物の店2", Subdomain = "other-shop" } },
        });
        await StartHostAsync();
        var (status, body, _) = await BatchAsync(
        [
            Entry(0, """{ "note": "一" }"""),
            """{ "target": "shops", "key": "Sample-Shop", "values": { "note": "店" } }""",
            """{ "target": "shops", "key": "other-shop", "values": { "note": "店2" } }""",
            $$"""{ "target": "files", "key": "{{hash}}", "values": { "note": "ファイル" } }""",
            """{ "target": "global", "values": { "note": "全体" } }""",
        ]);
        Assert.True(status == HttpStatusCode.OK, body.ToString());

        var (_, changes, _) = await SendAsync(HttpMethod.Get, "/v1/changes?since=0", token: TokenB);
        var keys = changes.GetProperty("changes").EnumerateArray()
            .Where(change => change.GetProperty("kind").GetString() == "extensions" && change.GetProperty("parts")[1].GetString() != "schema")
            .Select(change => $"{change.GetProperty("parts")[1].GetString()}:{(change.TryGetProperty("keys", out var list) ? string.Join(',', list.EnumerateArray().Select(key => key.GetString())) : "なし")}")
            .ToList();

        // 鍵は付け先の決まりでそろえた形（ショップは小文字・ファイルは大文字）
        Assert.Equal(["items:なし", "shops:sample-shop,other-shop", $"files:{hash.ToUpperInvariant()}", "global:なし"], keys);
    }

    private static void AssertChanges(
        IReadOnlyList<(string Parts, List<string> ItemIds, string? ChangedBy)> expected, IReadOnlyList<(string Parts, List<string> ItemIds, string? ChangedBy)> actual)
        => Assert.Equal(
            expected.Select(change => $"{change.Parts} [{string.Join(',', change.ItemIds)}] {change.ChangedBy}"),
            actual.Select(change => $"{change.Parts} [{string.Join(',', change.ItemIds)}] {change.ChangedBy}"));

    /// <summary>誤りの1件は最後に置く（先頭だと、最初で止まるだけの作りでも通る）。前の正しい件も書かれず、知らせも流れない。</summary>
    [Theory]
    [InlineData("""{ "target": "items", "key": "9700003", "values": { "nothing": 1 } }""", HttpStatusCode.BadRequest, "unknownField")]
    [InlineData("""{ "target": "items", "key": "9700003", "values": { "polyCount": "多い" } }""", HttpStatusCode.BadRequest, "invalidValue")]
    [InlineData("""{ "target": "items", "key": "9799999", "values": { "polyCount": 1 } }""", HttpStatusCode.NotFound, "itemNotFound")]
    [InlineData("""{ "target": "shelves", "key": "a", "values": { "polyCount": 1 } }""", HttpStatusCode.BadRequest, "invalidEntry")]
    [InlineData("""{ "target": "items", "key": "9700003", "mode": "replace", "values": { "polyCount": 1 } }""", HttpStatusCode.BadRequest, "invalidEntry")]
    [InlineData("""{ "target": "items", "key": "9700003" }""", HttpStatusCode.BadRequest, "invalidEntry")]
    [InlineData("null", HttpStatusCode.BadRequest, "invalidEntry")]
    [InlineData("""{ "target": "items", "key": "9700000", "values": { "polyCount": 1 } }""", HttpStatusCode.BadRequest, "duplicateTarget")]
    public async Task 一件でも誤りがあれば何も書かず_何件目が何の誤りかを返す(string bad, HttpStatusCode expected, string code)
    {
        var (status, problem, _) = await BatchAsync([Entry(0, """{ "polyCount": 1 }"""), Entry(1, """{ "polyCount": 2 }"""), bad]);

        // 全体はいつも 400 invalidBatch。1件の状態と code は、1件の URL で送った時と同じ物を errors に入れる
        Assert.Equal((HttpStatusCode.BadRequest, "invalidBatch"), (status, Code(problem)));
        var error = Assert.Single(problem.GetProperty("errors").EnumerateArray());
        Assert.Equal(2, error.GetProperty("index").GetInt32());
        Assert.Equal((int)expected, error.GetProperty("status").GetInt32());
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.False(File.Exists(ValueFile(0)));
        Assert.False(File.Exists(ValueFile(1)));
        Assert.Empty(await ExtensionChangesAsync());
    }

    [Fact]
    public async Task 大きすぎる値と消している途中の欄は_1件の状態を添えて断り_何も書かない()
    {
        var (status, problem, _) = await BatchAsync([Entry(0, """{ "polyCount": 1 }"""), Entry(1, $$"""{ "note": "{{new string('あ', ExtensionLimits.ValueBytes)}}" }""")]);
        Assert.Equal((HttpStatusCode.BadRequest, "invalidBatch"), (status, Code(problem)));
        Assert.Equal((413, "extensionTooLarge"), OnlyError(problem));
        Assert.False(File.Exists(ValueFile(0)));

        await _store.Extensions.ChangeSchemaAsync(Ns, current => current! with
        {
            Fields = [.. current.Fields.Where(field => field.Key != "polyCount")],
            Deleting = [new ExtensionFieldDeletion { Key = "polyCount", OperationId = "running" }],
        });
        (status, problem, _) = await BatchAsync([Entry(0, """{ "note": "一" }"""), Entry(1, """{ "polyCount": 1 }""")]);
        Assert.Equal((HttpStatusCode.BadRequest, "invalidBatch"), (status, Code(problem)));
        Assert.Equal((409, "fieldBeingDeleted"), OnlyError(problem));
        Assert.False(File.Exists(ValueFile(0)));
        Assert.Empty(await ExtensionChangesAsync());
    }

    [Fact]
    public async Task 誤りが何件もあれば全部を送った順に返す()
    {
        var (status, problem, _) = await BatchAsync([Entry(0, """{ "nothing": 1 }"""), Entry(1, """{ "polyCount": 1 }"""), Entry(2, """{ "polyCount": "x" }""")]);

        Assert.Equal((HttpStatusCode.BadRequest, "invalidBatch"), (status, Code(problem)));
        Assert.Equal(
            [(0, "unknownField"), (2, "invalidValue")],
            problem.GetProperty("errors").EnumerateArray().Select(error => (error.GetProperty("index").GetInt32(), error.GetProperty("code").GetString())));
        Assert.False(File.Exists(ValueFile(1)));
    }

    [Fact]
    public async Task 二百件までは書け_二百一件は何も書かずに断る()
    {
        var (over, problem, _) = await BatchAsync(Enumerable.Range(0, ExtensionLimits.BatchEntries + 1).Select(i => Entry(i, """{ "polyCount": 1 }""")));
        Assert.Equal((HttpStatusCode.BadRequest, "invalidLimit"), (over, Code(problem)));
        Assert.False(File.Exists(ValueFile(0)));

        // 200件の違う付け先が要るので、この試験だけ商品を足して立て直す（201件目の断りは件数だけで決まり、商品は要らない）
        await StopHostAsync();
        await SaveItemsAsync(ItemCount, ExtensionLimits.BatchEntries);
        await StartHostAsync();
        var (status, body, _) = await BatchAsync(Enumerable.Range(0, ExtensionLimits.BatchEntries).Select(i => Entry(i, """{ "polyCount": 1 }""")));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(ExtensionLimits.BatchEntries, body.GetProperty("written").GetArrayLength());
        Assert.True(File.Exists(ValueFile(ExtensionLimits.BatchEntries - 1)));

        // 200件でも知らせは1件（1件ずつ流すと、5回の batch で控えの1,000件があふれる）
        var change = Assert.Single(await ValueChangesAsync());
        Assert.Equal($"{Ns}/items", change.Parts);
        Assert.Equal(Enumerable.Range(0, ExtensionLimits.BatchEntries).Select(ItemId), change.ItemIds);
    }

    /// <summary>
    /// batch の途中に来たほかの書き込み（画面からの書き込み）の知らせと、batch の後の1件の PUT の知らせは、1件ずつのまま落とさない。
    /// batch の間だけ置き場の出来事を止める作りだと、途中の書き込みの知らせが落ちる
    /// </summary>
    [Fact]
    public async Task batch_の途中のほかの書き込みと_PUT_は1件ずつ知らせる()
    {
        var handler = new CommandHandler(null!, null!) { Extensions = _store.Extensions };
        _beforeExecute = async command =>
        {
            if (command is UiCommand.ChangeExtensionValues { Target.Key: var key } && key == ItemId(1))
            {
                await handler.ExecuteAsync(new UiCommand.ChangeExtensionValues(Ns, ExtensionTarget.Item(ItemId(3))!, (_, _) =>
                    new ExtensionValueFile { Values = new() { ["note"] = JsonDocument.Parse("\"人が直した\"").RootElement.Clone() } }, ExtensionWriters.User));
            }
        };

        var (status, _, _) = await BatchAsync([Entry(0, """{ "polyCount": 1 }"""), Entry(1, """{ "polyCount": 2 }""")]);
        Assert.Equal(HttpStatusCode.OK, status);
        _beforeExecute = null;
        var (put, _, _) = await SendAsync(HttpMethod.Put, $"/v1/items/{ItemId(2)}/extensions/{Ns}", """{ "values": { "polyCount": 3 } }""");
        Assert.Equal(HttpStatusCode.OK, put);

        AssertChanges(
            [
                ($"{Ns}/items/{ItemId(3)}", [ItemId(3)], ExtensionWriters.User),
                ($"{Ns}/items", [ItemId(0), ItemId(1)], Ns),
                ($"{Ns}/items/{ItemId(2)}", [ItemId(2)], Ns),
            ],
            await ValueChangesAsync());
    }

    [Theory]
    [InlineData(TokenB, "notOwner")]
    [InlineData(Legacy, "scopeNotGranted")]
    public async Task 持ち主のソフトでなければ断る(string token, string code)
    {
        var (status, problem, _) = await BatchAsync([Entry(0, """{ "polyCount": 1 }""")], token);

        Assert.Equal((HttpStatusCode.Forbidden, code), (status, Code(problem)));
        Assert.False(File.Exists(ValueFile(0)));
    }

    [Fact]
    public async Task entries_が無ければ_400()
    {
        var (status, problem, _) = await SendAsync(HttpMethod.Post, BatchPath, "{}");

        Assert.Equal((HttpStatusCode.BadRequest, "invalidBatch"), (status, Code(problem)));
    }

    /// <summary>確かめた後・書く前に商品を外した件は書かずに missing で返し、ほかの件は書く（外した後の値を残さない）。</summary>
    [Fact]
    public async Task 書く前に付け先が消えた件は_missing_で返し_ほかは書く()
    {
        _beforeExecute = command =>
        {
            if (command is UiCommand.ChangeExtensionValues { Target.Key: var key } && key == ItemId(1))
            {
                File.Delete(_store.Paths.ItemFile(ItemId(1)));
            }

            return Task.CompletedTask;
        };

        var (status, body, _) = await BatchAsync([Entry(0, """{ "polyCount": 1 }"""), Entry(1, """{ "polyCount": 2 }"""), Entry(2, """{ "polyCount": 3 }""")]);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal([0, 2], body.GetProperty("written").EnumerateArray().Select(entry => entry.GetProperty("index").GetInt32()));
        var missing = Assert.Single(body.GetProperty("missing").EnumerateArray());
        Assert.Equal((1, "items", ItemId(1)), (missing.GetProperty("index").GetInt32(), missing.GetProperty("target").GetString(), missing.GetProperty("key").GetString()));
        Assert.False(File.Exists(ValueFile(1)));
        Assert.True(File.Exists(ValueFile(2)));
        AssertChanges([($"{Ns}/items", [ItemId(0), ItemId(2)], Ns)], await ValueChangesAsync());
    }

    /// <summary>確かめた後に欄を消し始めた件は、錠の中の確かめで断って failed に入れ、ほかの件は書く。</summary>
    [Fact]
    public async Task 書く前に宣言が変わった件は_failed_で返し_ほかは書く()
    {
        _beforeExecute = async command =>
        {
            if (command is UiCommand.ChangeExtensionValues { Target.Key: var key } && key == ItemId(1))
            {
                await _store.Extensions.ChangeSchemaAsync(Ns, current => current! with
                {
                    Fields = [.. current.Fields.Where(field => field.Key != "polyCount")],
                    Deleting = [new ExtensionFieldDeletion { Key = "polyCount", OperationId = "running" }],
                });
            }
        };

        var (status, body, _) = await BatchAsync([Entry(0, """{ "polyCount": 1 }"""), Entry(1, """{ "polyCount": 2 }"""), Entry(2, """{ "note": "三" }""")]);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal([0, 2], body.GetProperty("written").EnumerateArray().Select(entry => entry.GetProperty("index").GetInt32()));
        var failed = Assert.Single(body.GetProperty("failed").EnumerateArray());
        Assert.Equal((1, "fieldBeingDeleted"), (failed.GetProperty("index").GetInt32(), failed.GetProperty("code").GetString()));
        Assert.False(File.Exists(ValueFile(1)));

        // 部分的に断った batch でも、書けた件は知らせる
        AssertChanges([($"{Ns}/items", [ItemId(0), ItemId(2)], Ns)], await ValueChangesAsync());
    }

    /// <summary>途中で書けずに止まった batch でも、止まるまでに書けた件は知らせる（知らせは最後にまとめて流すので、止まった時も流す）。</summary>
    [Fact]
    public async Task 途中で止まった_batch_でも書けた件は知らせる()
    {
        _beforeExecute = command => command is UiCommand.ChangeExtensionValues { Target.Key: var key } && key == ItemId(2)
            ? throw new IOException("作り物の書けない事")
            : Task.CompletedTask;

        var (status, _, _) = await BatchAsync([Entry(0, """{ "polyCount": 1 }"""), Entry(1, """{ "polyCount": 2 }"""), Entry(2, """{ "polyCount": 3 }""")]);

        Assert.NotEqual(HttpStatusCode.OK, status);
        Assert.True(File.Exists(ValueFile(1)));
        Assert.False(File.Exists(ValueFile(2)));
        AssertChanges([($"{Ns}/items", [ItemId(0), ItemId(1)], Ns)], await ValueChangesAsync());
    }
}

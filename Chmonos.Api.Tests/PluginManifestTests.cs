using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chmonos.Api.Tests.Robustness;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Chmonos.Query;

namespace Chmonos.Api.Tests;

/// <summary>
/// manifest の検証（docs/spec/plugin-manifest.md）：正しい形・各欄の誤り・1つでも誤りなら全体を受けない・今の口の確かめと同じ誤りの名前。
/// まだ口には繋いでいないので、検証の関数を直に呼ぶ
/// </summary>
public sealed class PluginManifestTests
{
    private const string Valid = """
        { "manifestVersion": 1,
          "name": " 試着チェッカー ",
          "version": "0.4.0",
          "namespace": "Outfit-Checker",
          "scopes": ["watch.itemOpened", "read", "extensions", "tags", "tags"],
          "schema": { "label": "試着チェッカー", "fields": [ { "key": "fitsWell", "label": "よく合う", "type": "bool", "editable": true } ] },
          "menu": { "items": [ { "id": "preview", "label": "衣装をプレビュー", "where": ["item"], "needs": ["itemId", "unityPackages"] } ] },
          "launch": { "args": ["--from-chmonos", "C:/Tools/試着 チェッカー/run.ps1"] },
          "futureField": { "ignored": true } }
        """;

    [Fact]
    public void 正しい形は_今の口と同じに整えて受ける()
    {
        var manifest = Check(Valid);

        Assert.Equal(1, manifest.ManifestVersion);
        Assert.Equal("試着チェッカー", manifest.Name);
        Assert.Equal("0.4.0", manifest.Version);
        Assert.Equal("outfit-checker", manifest.Namespace);

        // read は落とし、重なりを除いて、書き込み → 見張りの決まった順（request の口と同じ）
        Assert.Equal(["tags", "extensions", "watch.itemOpened"], manifest.Scopes);
        Assert.Equal("試着チェッカー", manifest.Schema!.Label);
        Assert.Equal("fitsWell", Assert.Single(manifest.Schema.Fields).Key);
        var item = Assert.Single(manifest.Menu!);
        Assert.Equal("preview", item.Id);
        Assert.Equal(["itemId", "unityPackages"], item.Needs);
        Assert.Equal(["--from-chmonos", "C:/Tools/試着 チェッカー/run.ps1"], manifest.Launch!.Args);
    }

    [Fact]
    public void 書いていない部分は触らない()
    {
        var manifest = Check("""{ "manifestVersion": 1, "name": "道具", "version": null, "schema": null, "menu": null, "launch": null }""");

        Assert.Null(manifest.Version);
        Assert.Null(manifest.Namespace);
        Assert.Empty(manifest.Scopes);
        Assert.Null(manifest.Schema);
        Assert.Null(manifest.Menu);
        Assert.Null(manifest.Launch);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{ "args": null }""")]
    [InlineData("""{ "args": [] }""")]
    public void 引数の無い起動も受ける(string launch)
        => Assert.Empty(Check(With("launch", launch)).Launch!.Args);

    [Fact]
    public void メニューの空の並びは_消す宣言として受ける()
        => Assert.Empty(Check(With("menu", """{ "items": [] }""")).Menu!);

    /// <summary>
    /// 正しい manifest の1つの欄だけを誤りにする。どの行も、ほかの欄は正しいまま全体が断られる（半分だけ受けない）。
    /// 欄の名前（part）と、今の口と同じ code を返す
    /// </summary>
    [Theory]
    [InlineData("manifestVersion", null, "manifestVersion", "manifestVersionRequired")]
    [InlineData("manifestVersion", "null", "manifestVersion", "manifestVersionRequired")]
    [InlineData("manifestVersion", "2", "manifestVersion", "unknownManifestVersion")]
    [InlineData("manifestVersion", "1.5", "manifestVersion", "unknownManifestVersion")]
    [InlineData("manifestVersion", "\"1\"", "manifestVersion", "unknownManifestVersion")]
    [InlineData("name", null, "name", "invalidName")]
    [InlineData("name", "\"  \"", "name", "invalidName")]
    [InlineData("name", "\"改行\\nあり\"", "name", "invalidName")]
    [InlineData("name", "5", "name", "invalidManifest")]
    [InlineData("version", "\"\"", "version", "invalidVersion")]
    [InlineData("version", "\"012345678901234567890123456789012\"", "version", "invalidVersion")]
    [InlineData("version", "\"1.0\\t2\"", "version", "invalidVersion")]
    [InlineData("version", "4", "version", "invalidManifest")]
    [InlineData("namespace", "\"Outfit_Checker\"", "namespace", "invalidNamespace")]
    [InlineData("namespace", "\"chmonos-x\"", "namespace", "invalidNamespace")]
    [InlineData("namespace", null, "namespace", "namespaceRequired")]
    [InlineData("scopes", "[\"everything\"]", "scopes", "unknownScope")]
    [InlineData("scopes", "[1]", "scopes", "unknownScope")]
    [InlineData("scopes", "\"tags\"", "scopes", "invalidManifest")]
    [InlineData("scopes", "[\"tags\"]", "schema", "extensionsRequired")]
    [InlineData("schema", "{ \"label\": \"\", \"fields\": [] }", "schema", "invalidSchema")]
    [InlineData("schema", "{ \"label\": \"欄\" }", "schema", "invalidSchema")]
    [InlineData("schema", "{ \"label\": \"欄\", \"fields\": \"x\" }", "schema", "invalidJson")]
    [InlineData("schema", "{ \"label\": \"欄\", \"fields\": [ { \"key\": \"a\", \"label\": \"A\", \"type\": \"bool\" }, { \"key\": \"A\", \"label\": \"A\", \"type\": \"bool\" } ] }", "schema", "duplicateField")]
    [InlineData("schema", "[]", "schema", "invalidManifest")]
    [InlineData("menu", "{}", "menu", "invalidRequest")]
    [InlineData("menu", "[]", "menu", "invalidRequest")]
    [InlineData("menu", "{ \"items\": [ { \"id\": \"a\", \"label\": \"\", \"where\": [\"item\"] } ] }", "menu", "invalidLabel")]
    [InlineData("menu", "{ \"items\": [ { \"id\": \"a\", \"label\": \"A\", \"where\": [\"desktop\"] } ] }", "menu", "unknownWhere")]
    [InlineData("launch", "\"pwsh.exe\"", "launch", "invalidManifest")]
    [InlineData("launch", "{ \"exe\": \"C:/Tools/other.exe\" }", "launch", "invalidLaunch")]
    [InlineData("launch", "{ \"args\": [], \"workingDirectory\": \"C:/\" }", "launch", "invalidLaunch")]
    [InlineData("launch", "{ \"args\": \"--x\" }", "launch", "invalidLaunch")]
    [InlineData("launch", "{ \"args\": [1] }", "launch", "invalidLaunch")]
    [InlineData("launch", "{ \"args\": [null] }", "launch", "invalidLaunch")]
    [InlineData("launch", "{ \"args\": [\"a\\nb\"] }", "launch", "invalidLaunch")]
    public void 一つの欄の誤りで_全体を受けない(string key, string? value, string part, string code)
    {
        var exception = Assert.Throws<QueryException>(() => Check(With(key, value)));

        Assert.Equal(400, exception.Status);
        Assert.Equal(part, exception.Part);
        Assert.Equal(code, exception.Code);
    }

    [Fact]
    public void 起動の引数は数と長さに上限がある()
    {
        var many = JsonSerializer.Serialize(new { args = Enumerable.Repeat("a", PluginManifests.MaxLaunchArgs + 1) });
        var longArg = JsonSerializer.Serialize(new { args = new[] { new string('a', PluginManifests.MaxLaunchArgLength + 1) } });
        var limit = JsonSerializer.Serialize(new { args = Enumerable.Repeat(new string('a', PluginManifests.MaxLaunchArgLength), PluginManifests.MaxLaunchArgs) });

        Assert.Equal("invalidLaunch", Assert.Throws<QueryException>(() => Check(With("launch", many))).Code);
        Assert.Equal("invalidLaunch", Assert.Throws<QueryException>(() => Check(With("launch", longArg))).Code);
        Assert.Equal(PluginManifests.MaxLaunchArgs, Check(With("launch", limit)).Launch!.Args.Count);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"manifest\"")]
    public void オブジェクトでない物は受けない(string json)
        => Assert.Equal("invalidManifest", Assert.Throws<QueryException>(() => Check(json)).Code);

    /// <summary>名前・種類・名前空間は request の口の確かめ（<see cref="ApiClientEndpoints.CheckRequest"/>）と同じ誤りを返す（写していない事の確かめ）。</summary>
    [Theory]
    [InlineData("", null, null)]
    [InlineData("道具", "everything", null)]
    [InlineData("道具", null, "Bad_NS")]
    [InlineData("道具", "extensions", null)]
    public void 名前と種類と名前空間は_requestの口と同じ誤りの名前(string name, string? scope, string? ns)
    {
        var scopes = scope is null ? null : new[] { scope };
        var expected = Assert.Throws<QueryException>(() => ApiClientEndpoints.CheckRequest(name, scopes, ns));
        var manifest = JsonSerializer.Serialize(new { manifestVersion = 1, name, scopes, @namespace = ns });

        var actual = Assert.Throws<QueryException>(() => Check(manifest));

        Assert.Equal((expected.Status, expected.Code, expected.Message), (actual.Status, actual.Code, actual.Message));
    }

    /// <summary>欄の宣言は <c>PUT …/schema</c> の確かめ（<see cref="ExtensionSchemas.Check"/>）と同じ誤りを返す。</summary>
    [Theory]
    [InlineData("""{ "label": "欄", "fields": [ { "key": "a", "label": "A", "type": "unknownType" } ] }""")]
    [InlineData("""{ "label": "欄", "fields": [ { "key": "1bad", "label": "A", "type": "bool" } ] }""")]
    [InlineData("""{ "label": "欄", "fields": [ null ] }""")]
    public void 欄の宣言は_schemaの口と同じ誤りの名前(string schema)
    {
        var body = JsonSerializer.Deserialize(schema, QueryJson.Context.ExtensionSchemaRequest)!;
        var (_, _, expected) = ExtensionSchemas.Check(body.Label, body.Fields);
        Assert.NotNull(expected);

        var actual = Assert.Throws<QueryException>(() => Check(With("schema", schema)));

        Assert.Equal((expected.Status, expected.Code, expected.Message), (actual.Status, actual.Code, actual.Message));
        Assert.Equal(PluginManifests.PartSchema, actual.Part);
    }

    /// <summary>メニューは <c>PUT /v1/plugin/menu</c> の確かめ（<see cref="PluginMenus.Parse"/>）と同じ誤りを返す。</summary>
    [Theory]
    [InlineData("""{ "items": [ { "id": "a b", "label": "A", "where": ["item"] } ] }""")]
    [InlineData("""{ "items": [ { "id": "a", "label": "A", "where": ["item"] }, { "id": "a", "label": "B", "where": ["item"] } ] }""")]
    [InlineData("""{ "items": [ { "id": "a", "label": "A", "where": ["item"], "needs": ["secret"] } ] }""")]
    [InlineData("""{ "items": [ { "id": "a", "label": "A", "where": ["shop"], "when": { "owned": true } } ] }""")]
    public void メニューは_menuの口と同じ誤りの名前(string menu)
    {
        using var document = JsonDocument.Parse(menu);
        var expected = Assert.Throws<QueryException>(() => PluginMenus.Parse(document.RootElement));

        var actual = Assert.Throws<QueryException>(() => Check(With("menu", menu)));

        Assert.Equal((expected.Status, expected.Code, expected.Message), (actual.Status, actual.Code, actual.Message));
        Assert.Equal(PluginManifests.PartMenu, actual.Part);
    }

    private static PluginManifest Check(string json)
    {
        using var document = JsonDocument.Parse(json);
        return PluginManifests.Check(document.RootElement);
    }

    /// <summary>正しい manifest の1つの欄を差し替える（null なら欄ごと消す）。</summary>
    private static string With(string key, string? value)
    {
        var root = JsonNode.Parse(Valid)!.AsObject();
        root.Remove(key);
        if (value is not null)
        {
            root[key] = JsonNode.Parse(value);
        }

        return root.ToJsonString();
    }
}

/// <summary>
/// 許しの行の askedScopes（ソフトが求めた種類）：控えに書けて読み直せる・欄の無い前の控えと null は空として読む・書き出しに入らない。
/// </summary>
public sealed class ApiClientAskedScopesTests : LocalApiFixture
{
    [Fact]
    public async Task 求めた種類は控えに書けて_読み直しても残る()
    {
        await ReplaceClients(Record("a", TokenA) with { Scopes = [ApiScopes.Tags], AskedScopes = [ApiScopes.Tags, ApiScopes.Extensions] });

        Assert.Contains("\"askedScopes\"", await File.ReadAllTextAsync(Store.Paths.ApiClientsFile), StringComparison.Ordinal);
        Assert.Equal([ApiScopes.Tags, ApiScopes.Extensions], State.Clients.ById("a")!.AskedScopes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task 欄の無い前の控えとnullは_空として読む(bool writeNull)
    {
        await ReplaceClients(Record("a", TokenA));
        var document = JsonNode.Parse(await File.ReadAllTextAsync(Store.Paths.ApiClientsFile))!;
        var row = document["clients"]![0]!.AsObject();
        row.Remove("askedScopes");
        if (writeNull)
        {
            row["askedScopes"] = null;
        }

        await File.WriteAllTextAsync(Store.Paths.ApiClientsFile, document.ToJsonString());
        State.Clients.Reload();

        var client = State.Clients.ById("a");
        Assert.NotNull(client);
        Assert.NotNull(client.AskedScopes);
        Assert.Empty(client.AskedScopes);
    }

    [Fact]
    public async Task 控えた印は_空の求めでも書けて読み直せ_欄の無い前の控えでは立たない()
    {
        // 空の askedScopes を「何も求めなかった」と「欄の無い前の行」に分ける印（Codex の点検 2026-12-01 の 5）
        await ReplaceClients(Record("a", TokenA) with { AskedScopes = [], AskedScopesRecorded = true }, Record("b", TokenB));

        var text = await File.ReadAllTextAsync(Store.Paths.ApiClientsFile);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, "\"askedScopesRecorded\": true"));
        Assert.True(State.Clients.ById("a")!.AskedScopesRecorded);
        Assert.Empty(State.Clients.ById("a")!.AskedScopes);
        Assert.False(State.Clients.ById("b")!.AskedScopesRecorded);
    }

    [Fact]
    public async Task 控えの知らない求めた種類は捨てて読む()
    {
        await ReplaceClients(Record("a", TokenA) with { AskedScopes = ["future.scope", ApiScopes.Tags, ApiScopes.Tags] });

        Assert.Equal([ApiScopes.Tags], State.Clients.ById("a")!.AskedScopes);
    }

    [Fact]
    public async Task 求めた種類は書き出しに入らない()
    {
        // exe の場所（Windows のユーザー名）と並ぶ許しの行の欄。別の PC へ戻すと、人が見ていない求めの控えが生き返る
        await ReplaceClients(Record("a", TokenA) with { AskedScopes = [ApiScopes.Tags] });
        var zip = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            BackupArchive.Export(Store.Paths.Root, zip, includeImages: false);

            using var archive = ZipFile.OpenRead(zip);
            Assert.DoesNotContain(archive.Entries, entry => entry.Name.Equals(AppPaths.ApiClientsFileName, StringComparison.OrdinalIgnoreCase));
            foreach (var entry in archive.Entries.Where(entry => entry.Length > 0))
            {
                using var reader = new StreamReader(entry.Open());
                Assert.DoesNotContain("askedScopes", await reader.ReadToEndAsync(), StringComparison.Ordinal);
            }
        }
        finally
        {
            File.Delete(zip);
        }
    }
}

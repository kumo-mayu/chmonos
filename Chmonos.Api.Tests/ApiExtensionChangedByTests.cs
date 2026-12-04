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
/// ソフトの情報の値の変化の知らせ（<c>/v1/changes</c>）の <c>changedBy</c> と、書く道ごとに1回だけ流れる事（docs/spec/local-api-extensions-api.md「URL と答えの形」）。
/// 知らせは置き場の出来事から流すので、API・画面の命令・移す処理のどれも同じ道を通る（ユーザ判断 2026-11-29）。商品・名前空間は作り物
/// </summary>
public sealed class ApiExtensionChangedByTests : IAsyncLifetime
{
    private const string Legacy = "extension-changedby-legacy-token-0123456789";
    private const string TokenA = "extension-changedby-token-a-0123456789";
    private const string TokenB = "extension-changedby-token-b-0123456789";
    private const string Ns = "outfit-checker";
    private const string ItemA = "9600011";
    private const string ItemB = "9600012";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private WebApplication? _app;
    private DataStore _store = null!;
    private CommandHandler _handler = null!;
    private HttpClient _client = null!;

    private static ApiClientRecord Client(string id, string token, string? ns) => new()
    {
        Id = id, Name = "作り物の道具" + id, TokenHash = ApiClientBook.HashOf(token), Scopes = [ApiScopes.Extensions], Namespace = ns,
        GrantedAt = DateTimeOffset.UnixEpoch,
    };

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true, AllowWrites = true });
        JsonStore.Write(_store.Paths.ApiClientsFile, new ApiClientList { Clients = [Client("a", TokenA, Ns), Client("b", TokenB, "other-tool")] });
        await _store.Items.SaveAsync(new ItemRecord { Id = ItemA, Booth = new BoothBlock { Name = "作り物の帽子" } });
        await _store.Items.SaveAsync(new ItemRecord { Id = ItemB, Booth = new BoothBlock { Name = "作り物の靴" } });
        await _store.Extensions.ChangeSchemaAsync(Ns, _ => new ExtensionSchemaFile
        {
            Software = "作り物の道具a",
            Fields = [new ExtensionField { Key = "note", Label = "メモ", Type = ExtensionFieldTypes.Text, Editable = true }],
        });

        _handler = new CommandHandler(null!, null!) { Extensions = _store.Extensions };
        var hooks = new ApiWriteHooks((command, token) => _handler.ExecuteAsync(command, cancellationToken: token));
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

    private async Task<HttpStatusCode> SendAsync(HttpMethod method, string path, string? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TokenA);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        using var response = await _client.SendAsync(request);
        return response.StatusCode;
    }

    /// <summary>ソフトの情報の値の知らせを「parts を / でつないだ物 → changedBy」で並べる。読むのはほかのソフト（知らせはどのソフトも読める）。</summary>
    private async Task<List<(string Parts, string? ChangedBy)>> ExtensionChangesAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/changes?since=0");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TokenB);
        using var response = await _client.SendAsync(request);
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        return body.GetProperty("changes").EnumerateArray()
            .Where(change => change.GetProperty("kind").GetString() == "extensions")
            .Select(change => (
                string.Join('/', change.GetProperty("parts").EnumerateArray().Select(part => part.GetString())),
                change.TryGetProperty("changedBy", out var by) ? by.GetString() : null))
            .ToList();
    }

    private static ExtensionValueFile Note(string text)
        => new() { Values = new(StringComparer.Ordinal) { ["note"] = JsonSerializer.SerializeToElement(text) } };

    /// <summary>API から書くと1回だけ流れ、changedBy は書いたソフトの名前空間（書く道ごとに流していた頃の呼び出しと二重にならない）。</summary>
    [Fact]
    public async Task APIから書くと1回だけ流れ_changedByはその名前空間()
    {
        Assert.Equal(HttpStatusCode.OK, await SendAsync(HttpMethod.Put, $"/v1/items/{ItemA}/extensions/{Ns}", """{ "values": { "note": "合う" } }"""));
        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(HttpMethod.Delete, $"/v1/items/{ItemA}/extensions/{Ns}"));

        Assert.Equal([($"{Ns}/items/{ItemA}", Ns), ($"{Ns}/items/{ItemA}", Ns)], await ExtensionChangesAsync());
    }

    /// <summary>画面の命令（起点は App）で人が直した値は changedBy が user。宣言の知らせには changedBy を付けない。</summary>
    [Fact]
    public async Task 画面の命令で直した値はchangedByがuser()
    {
        var result = await _handler.ExecuteAsync(
            new UiCommand.ChangeExtensionValues(Ns, ExtensionTarget.Item(ItemA)!, (_, _) => Note("人が直した"), ExtensionWriters.User));

        Assert.IsType<CommandResult.ExtensionValuesChanged>(result);
        Assert.Equal([($"{Ns}/items/{ItemA}", ExtensionWriters.User)], await ExtensionChangesAsync());
    }

    /// <summary>設定の「情報を消す」は、付け先ごとでなく種類ごとに1件（まとめて書く口と同じ形）で、changedBy は user。</summary>
    [Fact]
    public async Task 情報を消すと種類ごとに1件だけ流れ_changedByはuser()
    {
        await _store.Extensions.ChangeValuesAsync(Ns, ExtensionTarget.Item(ItemA)!, (_, _) => Note("前から"));
        await _store.Extensions.ChangeValuesAsync(Ns, ExtensionTarget.Item(ItemB)!, (_, _) => Note("前から"));

        await _handler.ExecuteAsync(new UiCommand.DeleteExtensionNamespaceValues(Ns));

        Assert.Equal([($"{Ns}/items", ExtensionWriters.User)], await ExtensionChangesAsync());
    }

    /// <summary>付け先に付いて移した値は、元と先の両方が changedBy chmonos で流れる。断った書き込み（変え方が null）は流さない。</summary>
    [Fact]
    public async Task 移した値は元と先が流れ_書かなかった命令は流れない()
    {
        await _store.Extensions.ChangeValuesAsync(Ns, ExtensionTarget.Item(ItemA)!, (_, _) => Note("前から"));
        await _handler.ExecuteAsync(new UiCommand.ChangeExtensionValues(Ns, ExtensionTarget.Item(ItemB)!, (_, _) => null, ExtensionWriters.User));

        await _store.Extensions.MoveTargetAsync(ExtensionTarget.Item(ItemA)!, ExtensionTarget.Item(ItemB)!);

        Assert.Equal(
            [($"{Ns}/items/{ItemA}", ExtensionWriters.Chmonos), ($"{Ns}/items/{ItemB}", ExtensionWriters.Chmonos)],
            await ExtensionChangesAsync());
    }
}

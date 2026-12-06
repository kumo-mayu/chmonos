using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Chmonos.Core.Booth;
using Chmonos.Core.Commands;
using Chmonos.Core.Images;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// 統計を読む道と、アバターの登録簿・共通素体・ショップのメモ・ファイルのバリエーションを書く道（2026-12-04。docs/spec/local-api-registry.md）。
/// 書き込みは本物の <see cref="CommandHandler"/> とアバターの作業を通し、保存先に書けたかを見る。種類の無いトークンは 403。名前・ID は作り物
/// </summary>
[Collection(nameof(StoreWriteGateCollection))]
public sealed class ApiRegistryTests : IAsyncLifetime
{
    private const string Writer = "registry-writer-token-0123456789";
    private const string Reader = "registry-reader-token-0123456789";
    private const string ItemId = "9620001";
    private const string AvatarId = "9620002";
    private const string Hash = "AA00000000000000000000000000000000000000000000000000000000000001";
    private const string Shop = "sakuhin-test";

    // 1×1 の PNG（作り物の絵）
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private WebApplication? _app;
    private DataStore _store = null!;
    private HttpClient _client = null!;
    private AvatarService _avatars = null!;
    private Func<UiCommand, Task>? _beforeExecute;

    private static ApiClientRecord Client(string id, string token, IReadOnlyList<string> scopes) => new()
    {
        Id = id, Name = "作り物の道具" + id, TokenHash = ApiClientBook.HashOf(token), Scopes = scopes, GrantedAt = DateTimeOffset.UnixEpoch,
    };

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        _store.Paths.EnsureCreated();
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true, AllowWrites = false });
        JsonStore.Write(_store.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [Client("w", Writer, [ApiScopes.Avatars, ApiScopes.Tags, ApiScopes.Variations]), Client("r", Reader, [])],
        });
        await _store.Items.SaveAsync(new ItemRecord
        {
            Id = ItemId,
            Booth = new BoothBlock
            {
                Name = "作り物の帽子",
                Shop = new BoothShop { Name = "作り物の店", Subdomain = Shop },
                Variations = [new BoothVariation { Id = 11, Name = "通常版", Price = 500 }, new BoothVariation { Id = 12, Name = "差分版", Price = 800 }],
            },
            Local = new LocalBlock { LocalFiles = [new LocalFileRecord { Hash = Hash, SizeBytes = 100, Paths = ["D:/作り物/帽子.zip"] }] },
        });
        await _store.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries =
            [
                new AvatarRegistryEntry
                {
                    ItemId = AvatarId, BoothName = "作り物のアバター", AvatarOverride = true,
                    Aliases = [new AvatarAlias { Text = "つくもの", Source = nameof(AvatarLinkSource.Manual) }],
                },
            ],
            BaseGroups = [new AvatarBaseGroup { Name = "作り物の素体" }, new AvatarBaseGroup { Name = "別の素体" }],
        });

        // 待ちを渡すと PC で1つの門を使わない（作り物の口なので BOOTH へ出ない）
        var settings = new AppSettings { FetchIntervalMs = 0, SaveImages = false };
        var booth = new BoothClient(new HttpClient(new Unreachable()), settings, (_, _) => Task.CompletedTask);
        var images = new ImagePipeline(booth, _store.Paths, settings);
        var items = new ItemService(_store, booth, images);
        var avatars = new AvatarService(_store, settings, client: null, images: images);
        var handler = new CommandHandler(null!, items, new EditService(_store), avatarEditor: avatars, shopNotes: _store.ShopNotes);
        _avatars = avatars;
        var hooks = new ApiWriteHooks(
            async (command, token) =>
            {
                // 入口の確かめを通った後・命令が錠を取る前に、別の書き手を割り込ませる（同時の改名の再現）
                if (_beforeExecute is { } before)
                {
                    await before(command);
                }

                return await handler.ExecuteAsync(command, cancellationToken: token, origin: CommandOrigin.Api);
            },
            ClaimItem: _ => new CancellationTokenSource());
        (_app, _, _) = await ApiHost.BuildAsync(new ApiHostOptions(_root, 0, "legacy-token-registry-0123456789", [], Watch: false, Store: _store, Writes: hooks));
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{new Uri(_app.Urls.Single()).Port}"), Timeout = TimeSpan.FromSeconds(10) };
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

    private sealed class Unreachable : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new InvalidOperationException("この道は BOOTH へ問い合わせないはず");
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpMethod method, string path, string? json, string token = Writer)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using var response = await _client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    private static string? Code(JsonElement body) => body.ValueKind == JsonValueKind.Object && body.TryGetProperty("code", out var code) ? code.GetString() : null;

    private AvatarRegistryEntry Avatar() => _store.Avatars.Load().Entries.Single(entry => entry.ItemId == AvatarId);

    public static TheoryData<string, string, string> Writes => new()
    {
        { "PUT", $"/v1/avatars/{AvatarId}/name", """{"name":"新しい名前"}""" },
        { "POST", $"/v1/avatars/{AvatarId}/aliases", """{"text":"べつめい"}""" },
        { "POST", $"/v1/avatars/{AvatarId}/aliases/remove", """{"text":"つくもの"}""" },
        { "PUT", $"/v1/avatars/{AvatarId}/owned", """{"value":true}""" },
        { "PUT", $"/v1/avatars/{AvatarId}/memo", """{"memo":"作り物のメモ"}""" },
        { "PUT", $"/v1/avatars/{AvatarId}/base", """{"baseName":"作り物の素体"}""" },
        { "POST", $"/v1/avatars/{AvatarId}/base/remove", """{"baseName":"作り物の素体"}""" },
        { "POST", "/v1/avatar-bases", """{"name":"新しい素体"}""" },
        { "POST", "/v1/avatar-bases/rename", """{"name":"作り物の素体","newName":"改めた素体"}""" },
        { "PUT", $"/v1/shops/{Shop}/memo", """{"memo":"作り物のメモ"}""" },
        { "PATCH", $"/v1/items/{ItemId}/file-variations", $$$"""{"variations":{"{{{Hash}}}":11}}""" },
    };

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task 種類を許していないソフトは_どの道も403で何も書かない(string method, string path, string body)
    {
        var before = File.ReadAllText(_store.Paths.AvatarRegistryFile);
        var (status, answer) = await SendAsync(new HttpMethod(method), path, body, Reader);
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("scopeNotGranted", Code(answer));
        Assert.Equal(before, File.ReadAllText(_store.Paths.AvatarRegistryFile));
        Assert.False(File.Exists(_store.Paths.ShopNotesFile));
        Assert.Null((await _store.Items.LoadAsync(ItemId))!.Local.LocalFiles[0].VariationId);
    }

    [Fact]
    public async Task 素体の画像も_種類を許していなければ403()
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, "/v1/avatar-bases/image?name=作り物の素体") { Content = new ByteArrayContent(Png) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Reader);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(request)).StatusCode);
        Assert.Null(_store.Avatars.Load().BaseGroups.Single(group => group.Name == "作り物の素体").Image);
    }

    [Fact]
    public async Task アバターの名前_別名_持っている_メモを書ける()
    {
        var (status, answer) = await SendAsync(HttpMethod.Put, $"/v1/avatars/{AvatarId}/name", """{"name":" 新しい名前 "}""");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("新しい名前", answer.GetProperty("name").GetString());
        Assert.Equal("新しい名前", Avatar().DisplayName);

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, $"/v1/avatars/{AvatarId}/aliases", """{"text":"べつめい"}""")).Status);
        (status, answer) = await SendAsync(HttpMethod.Post, $"/v1/avatars/{AvatarId}/aliases/remove", """{"text":"つくもの"}""");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["べつめい"], answer.GetProperty("aliases").EnumerateArray().Select(alias => alias.GetString()));

        (status, answer) = await SendAsync(HttpMethod.Put, $"/v1/avatars/{AvatarId}/owned", """{"value":true}""");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(answer.GetProperty("isOwned").GetBoolean());
        Assert.True(Avatar().IsOwnedManually);

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Put, $"/v1/avatars/{AvatarId}/memo", """{"memo":"作り物のメモ"}""")).Status);
        Assert.Equal("作り物のメモ", Avatar().Memo);

        // 空にすると自動の名前に戻る
        (_, answer) = await SendAsync(HttpMethod.Put, $"/v1/avatars/{AvatarId}/name", """{"name":""}""");
        Assert.Null(Avatar().DisplayName);
        Assert.Equal("作り物のアバター", answer.GetProperty("name").GetString());
    }

    [Fact]
    public async Task アバターの書き込みは_不正な入力を断り何も書かない()
    {
        var before = File.ReadAllText(_store.Paths.AvatarRegistryFile);
        var cases = new (HttpMethod Method, string Path, string Body, HttpStatusCode Status, string Code)[]
        {
            (HttpMethod.Put, "/v1/avatars/9629999/name", """{"name":"x"}""", HttpStatusCode.BadRequest, "unknownAvatar"),
            (HttpMethod.Post, $"/v1/avatars/{AvatarId}/aliases", """{"text":"あ"}""", HttpStatusCode.BadRequest, "invalidAlias"),
            (HttpMethod.Post, $"/v1/avatars/{AvatarId}/aliases/remove", """{"text":"ないもの"}""", HttpStatusCode.NotFound, "aliasNotFound"),
            (HttpMethod.Put, $"/v1/avatars/{AvatarId}/base", """{"baseName":"無い素体"}""", HttpStatusCode.BadRequest, "unknownBase"),
            (HttpMethod.Post, $"/v1/avatars/{AvatarId}/base/remove", """{"baseName":"作り物の素体"}""", HttpStatusCode.NotFound, "notInBase"),
            (HttpMethod.Post, "/v1/avatar-bases", """{"name":"  "}""", HttpStatusCode.BadRequest, "invalidName"),
            (HttpMethod.Post, "/v1/avatar-bases/rename", """{"name":"作り物の素体","newName":"別の素体"}""", (HttpStatusCode)409, "baseNameTaken"),
            (HttpMethod.Post, "/v1/avatar-bases/rename", """{"name":"無い素体","newName":"x"}""", HttpStatusCode.BadRequest, "unknownBase"),
            (HttpMethod.Put, $"/v1/avatars/{AvatarId}/memo", "{", HttpStatusCode.BadRequest, "invalidJson"),
        };

        foreach (var (method, path, body, status, code) in cases)
        {
            var (actual, answer) = await SendAsync(method, path, body);
            Assert.True(status == actual && code == Code(answer), $"{path} {body} → {actual} {Code(answer)}");
        }

        Assert.Equal(before, File.ReadAllText(_store.Paths.AvatarRegistryFile));
    }

    [Fact]
    public async Task 素体を足し_アバターを入れて外し_名前を変えられる()
    {
        var (status, answer) = await SendAsync(HttpMethod.Post, "/v1/avatar-bases", """{"name":"新しい素体"}""");
        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal("added", answer.GetProperty("outcome").GetString());
        (status, answer) = await SendAsync(HttpMethod.Post, "/v1/avatar-bases", """{"name":"新しい素体"}""");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("alreadyThere", answer.GetProperty("outcome").GetString());

        (status, answer) = await SendAsync(HttpMethod.Put, $"/v1/avatars/{AvatarId}/base", """{"baseName":"作り物の素体"}""");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("作り物の素体", answer.GetProperty("baseName").GetString());

        // 名前を変えると、アバターの所属も付いていく
        (status, answer) = await SendAsync(HttpMethod.Post, "/v1/avatar-bases/rename", """{"name":"作り物の素体","newName":"改めた素体"}""");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("改めた素体", answer.GetProperty("base").GetProperty("name").GetString());
        Assert.Equal("改めた素体", Avatar().BaseName);
        Assert.DoesNotContain(_store.Avatars.Load().BaseGroups, group => group.Name == "作り物の素体");

        (status, answer) = await SendAsync(HttpMethod.Post, $"/v1/avatars/{AvatarId}/base/remove", """{"baseName":"改めた素体"}""");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("baseName").ValueKind);
        Assert.Null(Avatar().BaseName);
    }

    /// <summary>
    /// 入口の確かめを通った後に、別の要求が同じ名前へ先に改名しても、統合にはならずに 409 baseNameTaken になり何も書き換えない
    /// （Codex の点検 2026-12-06・1件目。前は後の方が統合になり、統合元の画像が消えた）
    /// </summary>
    [Fact]
    public async Task 入口の後に改名先ができても統合せずに断り_画像も記録も残す()
    {
        Assert.Equal(BaseImageOutcome.Set, await _avatars.SetBaseImageAsync("作り物の素体", Png));
        Assert.Equal(BaseImageOutcome.Set, await _avatars.SetBaseImageAsync("別の素体", Png));
        await _store.Items.SaveAsync(new ItemRecord
        {
            Id = "9620003",
            Booth = new BoothBlock { Name = "作り物の服" },
            Local = new LocalBlock { AvatarBases = [new AvatarBaseLink { BaseName = "作り物の素体", Confirmed = true }] },
        });
        var image = _store.Avatars.Load().BaseGroups.Single(group => group.Name == "作り物の素体").Image!;
        var itemBefore = File.ReadAllText(_store.Paths.ItemFile("9620003"));

        // 別の要求（別の素体 → 改めた素体）が、この要求の入口の確かめの後・錠の前に済んだ形
        _beforeExecute = async command =>
        {
            if (command is UiCommand.RenameBase { NewName: "改めた素体" })
            {
                _beforeExecute = null;
                await _avatars.RenameBaseAsync("別の素体", "改めた素体");
            }
        };

        var (status, answer) = await SendAsync(HttpMethod.Post, "/v1/avatar-bases/rename", """{"name":"作り物の素体","newName":"改めた素体"}""");
        Assert.Equal((HttpStatusCode)409, status);
        Assert.Equal("baseNameTaken", Code(answer));

        var groups = _store.Avatars.Load().BaseGroups;
        Assert.Equal(image, groups.Single(group => group.Name == "作り物の素体").Image);
        Assert.NotNull(groups.Single(group => group.Name == "改めた素体").Image);
        Assert.True(File.Exists(Path.Combine(_store.Paths.BaseImagesDir, image)));
        Assert.Equal(itemBefore, File.ReadAllText(_store.Paths.ItemFile("9620003")));
    }

    [Fact]
    public async Task 素体に画像を付けられ_画像でない物と空と無い素体は断る()
    {
        async Task<(HttpStatusCode, string?)> PutAsync(string name, byte[] bytes)
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, "/v1/avatar-bases/image?name=" + Uri.EscapeDataString(name)) { Content = new ByteArrayContent(bytes) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Writer);
            using var response = await _client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            return (response.StatusCode, text.Length == 0 ? null : Code(JsonDocument.Parse(text).RootElement));
        }

        Assert.Equal((HttpStatusCode.BadRequest, "notImage"), await PutAsync("作り物の素体", Encoding.UTF8.GetBytes("画像ではない")));
        Assert.Equal((HttpStatusCode.BadRequest, "emptyImage"), await PutAsync("作り物の素体", []));
        Assert.Equal((HttpStatusCode.BadRequest, "unknownBase"), await PutAsync("無い素体", Png));
        Assert.Null(_store.Avatars.Load().BaseGroups.Single(group => group.Name == "作り物の素体").Image);

        Assert.Equal((HttpStatusCode.NoContent, (string?)null), await PutAsync("作り物の素体", Png));
        Assert.NotNull(_store.Avatars.Load().BaseGroups.Single(group => group.Name == "作り物の素体").Image);
    }

    [Fact]
    public async Task ショップのメモを書け_無いショップは404()
    {
        var (status, answer) = await SendAsync(HttpMethod.Put, $"/v1/shops/{Shop}/memo", """{"memo":"作り物のメモ"}""");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("作り物のメモ", answer.GetProperty("memo").GetString());
        var note = Assert.Single(_store.ShopNotes.Load());
        Assert.Equal(Shop, note.Subdomain);
        Assert.Equal("作り物のメモ", note.Memo);
        Assert.False(note.IsFavorite);

        (status, answer) = await SendAsync(HttpMethod.Put, "/v1/shops/nai-mise/memo", """{"memo":"x"}""");
        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("shopNotFound", Code(answer));

        // 空で消す
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Put, $"/v1/shops/{Shop}/memo", """{"memo":""}""")).Status);
        Assert.DoesNotContain(_store.ShopNotes.Load(), record => record.Memo is not null);
    }

    [Fact]
    public async Task ファイルのバリエーションを付け外しでき_その商品に無い物は断る()
    {
        var (status, answer) = await SendAsync(HttpMethod.Patch, $"/v1/items/{ItemId}/file-variations", $$$"""{"variations":{"{{{Hash.ToLowerInvariant()}}}":12}}""");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(12, answer.GetProperty("files")[0].GetProperty("variationId").GetInt64());
        Assert.Equal(12, (await _store.Items.LoadAsync(ItemId))!.Local.LocalFiles[0].VariationId);

        var cases = new (string Body, string Code)[]
        {
            ($$$"""{"variations":{"{{{Hash}}}":99}}""", "unknownVariation"),
            ("""{"variations":{"BB00":11}}""", "unknownFile"),
            ("""{"variations":{}}""", "invalidVariations"),
        };
        foreach (var (body, code) in cases)
        {
            (status, answer) = await SendAsync(HttpMethod.Patch, $"/v1/items/{ItemId}/file-variations", body);
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal(code, Code(answer));
        }

        Assert.Equal(12, (await _store.Items.LoadAsync(ItemId))!.Local.LocalFiles[0].VariationId);
        (status, _) = await SendAsync(HttpMethod.Patch, $"/v1/items/{ItemId}/file-variations", $$$"""{"variations":{"{{{Hash}}}":null}}""");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Null((await _store.Items.LoadAsync(ItemId))!.Local.LocalFiles[0].VariationId);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Patch, "/v1/items/9629999/file-variations", $$$"""{"variations":{"{{{Hash}}}":11}}""")).Status);
    }

    [Fact]
    public async Task 統計は読むだけのソフトでも読め_画面の集計と同じ数()
    {
        var (status, answer) = await SendAsync(HttpMethod.Get, "/v1/stats", null, Reader);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(1, answer.GetProperty("ownedCount").GetInt32());
        Assert.Equal(1, answer.GetProperty("knownCount").GetInt32());
        Assert.Equal(100, answer.GetProperty("disk").GetProperty("logicalBytes").GetInt64());
        Assert.True(answer.GetProperty("scope").GetProperty("includeHidden").GetBoolean());
    }
}

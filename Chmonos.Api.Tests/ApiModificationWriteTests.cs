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
/// 改変の名前の変更・複製・削除・写真の道と、元に戻せない変更の確かめの窓・信頼（ユーザ判断 2026-12-04・docs/spec/local-api-organize.md）。
/// 命令は本物の <see cref="CommandHandler"/> と改変の作業で通す（BOOTH の口は投げる作り物）。窓は作り物（押したボタンを決めておく）。名前・ID は作り物
/// </summary>
public sealed class ApiModificationWriteTests : IAsyncLifetime
{
    private const string Legacy = "test-token-legacy-mod-0123456789";
    private const string Granted = "test-token-granted-mod-0123456789";
    private const string ReadOnly = "test-token-readonly-mod-0123456789";
    private const string AvatarId = "7000001";

    /// <summary>1×1 の PNG（作り物の写真）。</summary>
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    /// <summary>色の違う 1×1 の PNG（同じ写真は2枚にならないので、2枚目に使う）。</summary>
    private static readonly byte[] PngRed = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private readonly Approvals _approvals = new();
    private WebApplication? _app;
    private DataStore _store = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true, AllowWrites = true });
        JsonStore.Write(_store.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [Client("granted", Granted, ApiScopes.Modifications), Client("readonly", ReadOnly, ApiScopes.Tags)],
        });
        JsonStore.Write(_store.Paths.AvatarRegistryFile, new AvatarRegistry { Entries = [new AvatarRegistryEntry { ItemId = AvatarId, BoothName = "作り物のアバター" }] });
        await _store.Modifications.SaveAsync(new ModificationRecord { Id = "mod-0001", AvatarItemId = AvatarId, Name = "作り物の改変" });
        await _store.Modifications.SaveAsync(new ModificationRecord { Id = "mod-0002", AvatarItemId = AvatarId, Name = "作り物の改変・二" });

        // BOOTH の口は投げる作り物（改変の写真は手元で圧縮するだけで、通信しない）
        var settings = new AppSettings { FetchIntervalMs = 0, SaveImages = false };
        var booth = new BoothClient(new HttpClient(new NoNetwork()), settings, (_, _) => Task.CompletedTask);
        var modifications = new ModificationService(_store, new ImagePipeline(booth, _store.Paths, settings));
        var handler = new CommandHandler(null!, null!, modifications: modifications);
        var hooks = new ApiWriteHooks((command, token) => handler.ExecuteAsync(command, cancellationToken: token, origin: CommandOrigin.Api), Approvals: _approvals);
        (_app, _, _) = await ApiHost.BuildAsync(new ApiHostOptions(_root, 0, Legacy, [], Watch: false, Store: _store, Writes: hooks));
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{new Uri(_app.Urls.Single()).Port}"), Timeout = TimeSpan.FromSeconds(20) };
        Use(Granted);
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

    private static ApiClientRecord Client(string id, string token, params string[] scopes) => new()
    {
        Id = id, Name = "作り物の道具" + id, TokenHash = ApiClientBook.HashOf(token), Scopes = scopes, GrantedAt = DateTimeOffset.UnixEpoch,
    };

    private void Use(string token) => _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> BodyOf(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    private static async Task<string?> CodeOf(HttpResponseMessage response) => (await BodyOf(response)).GetProperty("code").GetString();

    private Task<HttpResponseMessage> DeleteAsync(params string[] ids)
        => _client.PostAsync("/v1/modifications/delete", Json(JsonSerializer.Serialize(new { ids })));

    [Fact]
    public async Task 名前の変更は_書いて改変を返し_同じアバターの同じ名前は409()
    {
        var response = await _client.PutAsync("/v1/modifications/mod-0001/name", Json("""{"name":"作り物の改変・新"}"""));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("作り物の改変・新", (await BodyOf(response)).GetProperty("name").GetString());
        Assert.Equal("作り物の改変・新", (await _store.Modifications.LoadAsync("mod-0001"))!.Name);

        var taken = await _client.PutAsync("/v1/modifications/mod-0001/name", Json("""{"name":"作り物の改変・二"}"""));
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Empty(_approvals.Asked);
    }

    [Fact]
    public async Task 複製は_201で新しい改変を返し_窓を出さない()
    {
        var response = await _client.PostAsync("/v1/modifications/mod-0001/duplicate", Json("""{"name":"作り物の改変・写し"}"""));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await BodyOf(response)).GetProperty("id").GetString()!;
        Assert.Equal("作り物の改変・写し", (await _store.Modifications.LoadAsync(id))!.Name);
        Assert.Equal($"/v1/modifications/{id}", response.Headers.Location?.OriginalString);
        Assert.Empty(_approvals.Asked);
    }

    [Fact]
    public async Task 種類を許していないソフトは_削除も名前の変更も403で_窓を出さない()
    {
        Use(ReadOnly);
        var deleted = await DeleteAsync("mod-0001");
        Assert.Equal(HttpStatusCode.Forbidden, deleted.StatusCode);
        Assert.Equal("scopeNotGranted", await CodeOf(deleted));
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.PutAsync("/v1/modifications/mod-0001/name", Json("""{"name":"別"}"""))).StatusCode);
        Assert.Empty(_approvals.Asked);
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0001"));
    }

    [Fact]
    public async Task 削除は_まとめて1回だけ窓で聞き_許したら全部消す()
    {
        _approvals.Next = new ApiConfirmDecision(true);
        var response = await DeleteAsync("mod-0001", "mod-0002");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var asked = Assert.Single(_approvals.Asked);
        Assert.Equal(2, asked.Lines.Count);
        Assert.True(asked.CanTrust);
        Assert.Contains("作り物の改変", asked.Lines[0]);
        Assert.Null(await _store.Modifications.LoadAsync("mod-0001"));
        Assert.Null(await _store.Modifications.LoadAsync("mod-0002"));

        // 消したファイルを写しの読み直しに入れている（入れないと直後の GET が消した改変を返す）
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/v1/modifications/mod-0001")).StatusCode);
    }

    [Fact]
    public async Task 窓の間に対象が消えたら_許しても409でどれも消さない()
    {
        _approvals.Next = new ApiConfirmDecision(true);
        _approvals.WhileShown = () => _store.Modifications.DeleteAsync("mod-0002");
        var response = await DeleteAsync("mod-0001", "mod-0002");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("changedWhileConfirming", await CodeOf(response));
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0001"));
    }

    [Fact]
    public async Task api_jsonのトークンは_整理と保存した検索の種類を持たない()
    {
        Use(Legacy);
        var me = await BodyOf(await _client.GetAsync("/v1/clients/me"));
        var scopes = me.GetProperty("scopes").EnumerateArray().Select(scope => scope.GetString()).ToList();
        Assert.Contains(ApiScopes.Modifications, scopes);
        Assert.DoesNotContain(ApiScopes.Organize, scopes);
        Assert.DoesNotContain(ApiScopes.SavedSearches, scopes);
    }

    [Fact]
    public async Task 削除は_窓でキャンセルされたら403で何も消さない()
    {
        _approvals.Next = ApiConfirmDecision.Dismissed;
        var response = await DeleteAsync("mod-0001", "mod-0002");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("confirmationDenied", await CodeOf(response));
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0001"));
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0002"));
    }

    [Fact]
    public async Task 削除は_画面が無ければ503で窓を出さずに何も消さない()
    {
        _approvals.CanAsk = false;
        var response = await DeleteAsync("mod-0001");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("approvalUnavailable", await CodeOf(response));
        Assert.Empty(_approvals.Asked);
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0001"));
    }

    [Fact]
    public async Task 無い改変が混じれば_窓を出さずに404で何も消さない()
    {
        var response = await DeleteAsync("mod-0001", "mod-0999");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(_approvals.Asked);
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0001"));
    }

    [Fact]
    public async Task 信頼して実行したソフトは_次から窓を出さず_信頼を外すとまた聞く()
    {
        _approvals.Next = new ApiConfirmDecision(true, Trust: true);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync("mod-0001")).StatusCode);
        Assert.Single(_approvals.Asked);
        Assert.True(_store.ApiClients.Load().Clients.Single(client => client.Id == "granted").Trusted);

        // 信頼したので、窓の答えが「キャンセル」でも聞かずに行う
        _approvals.Next = ApiConfirmDecision.Dismissed;
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync("mod-0002")).StatusCode);
        Assert.Single(_approvals.Asked);

        // 設定の「確認を戻す」と同じ書き方で外す。見張りを止めているので索引は古いまま：ファイルの行で読まないと、ここで窓を出さずに消す
        await _store.Modifications.SaveAsync(new ModificationRecord { Id = "mod-0003", AvatarItemId = AvatarId, Name = "作り物の改変・三" });
        await _store.ApiClients.UpdateAsync(list => list with
        {
            Clients = list.Clients.Select(client => client.Id == "granted" ? client with { Trusted = false } : client).ToList(),
        });
        var again = await DeleteAsync("mod-0003");
        Assert.Equal(HttpStatusCode.Forbidden, again.StatusCode);
        Assert.Equal(2, _approvals.Asked.Count);
        Assert.NotNull(await _store.Modifications.LoadAsync("mod-0003"));
    }

    [Fact]
    public async Task api_jsonのトークンは_信頼のボタンを出さずに聞く()
    {
        Use(Legacy);
        _approvals.Next = new ApiConfirmDecision(true, Trust: true);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync("mod-0001")).StatusCode);
        Assert.False(Assert.Single(_approvals.Asked).CanTrust);
        Assert.All(_store.ApiClients.Load().Clients, client => Assert.False(client.Trusted));
    }

    [Fact]
    public async Task 写真は_本文で足し_動かし_外すときだけ窓で聞く()
    {
        Assert.Equal(HttpStatusCode.InternalServerError, (await _client.PostAsync("/v1/modifications/mod-0001/images", new ByteArrayContent([1, 2, 3]))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsync("/v1/modifications/mod-0001/images", new ByteArrayContent(Png))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsync("/v1/modifications/mod-0001/images", new ByteArrayContent(PngRed))).StatusCode);
        var images = (await _store.Modifications.LoadAsync("mod-0001"))!.Images.Select(image => image.FileName).ToList();
        Assert.Equal(2, images.Count);

        var moved = await _client.PostAsync("/v1/modifications/mod-0001/images/move", Json(JsonSerializer.Serialize(new { name = images[1], delta = -1 })));
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal([images[1], images[0]], (await _store.Modifications.LoadAsync("mod-0001"))!.Images.Select(image => image.FileName));
        Assert.Empty(_approvals.Asked);

        _approvals.Next = new ApiConfirmDecision(true);
        var removed = await _client.PostAsync("/v1/modifications/mod-0001/images/remove", Json(JsonSerializer.Serialize(new { names = images })));
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Equal(2, Assert.Single(_approvals.Asked).Lines.Count);
        Assert.Empty((await _store.Modifications.LoadAsync("mod-0001"))!.Images);
    }

    /// <summary>作り物の窓：押すボタンを決めておき、聞かれた物を控える。</summary>
    private sealed class Approvals : IApiClientApprovals
    {
        public bool CanAsk { get; set; } = true;

        public ApiConfirmDecision Next { get; set; } = ApiConfirmDecision.Dismissed;

        public List<ApiConfirmRequestInfo> Asked { get; } = [];

        public Task<ApiClientDecision> AskAsync(ApiClientRequestInfo request, CancellationToken cancellationToken)
            => Task.FromResult(ApiClientDecision.Dismissed);

        /// <summary>窓を出している間に起きる事（人が見ている間に別の所で改変が消えた、など）。</summary>
        public Func<Task>? WhileShown { get; set; }

        public async Task<ApiConfirmDecision> AskConfirmAsync(ApiConfirmRequestInfo request, CancellationToken cancellationToken)
        {
            lock (Asked)
            {
                Asked.Add(request);
            }

            if (WhileShown is { } during)
            {
                await during();
            }

            return Next;
        }
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new InvalidOperationException("BOOTH へ問い合わせてはいけません。");
    }
}

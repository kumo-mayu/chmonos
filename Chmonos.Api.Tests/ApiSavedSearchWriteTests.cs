using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// 保存した検索の書き込みの道（ユーザ判断 2026-12-04・docs/spec/local-api-saved-searches.md）。命令は本物の <see cref="CommandHandler"/> と設定の作業で通す。
/// 窓は作り物。名前・ID は作り物
/// </summary>
public sealed class ApiSavedSearchWriteTests : IAsyncLifetime
{
    private const string Granted = "test-token-granted-saved-0123456789";
    private const string OrganizeOnly = "test-token-orgonly-saved-0123456789";
    private const string Trusted = "test-token-trusted-saved-0123456789";
    private const string Legacy = "test-token-legacy-saved-0123456789";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private readonly Approvals _approvals = new();
    private readonly List<ApiWrite> _written = [];
    private WebApplication? _app;
    private StoreSync _sync = null!;
    private DataStore _store = null!;
    private HttpClient _client = null!;

    /// <summary>命令を流す直前に1回だけ行う事（先の確かめの後・錠の前に、ほかの所から書かれたのを作る）。</summary>
    private Func<Task>? _beforeCommand;

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true, AllowWrites = true });
        JsonStore.Write(_store.Paths.ApiClientsFile, new ApiClientList
        {
            Clients =
            [
                Client("granted", Granted, false, ApiScopes.SavedSearches),
                Client("orgonly", OrganizeOnly, false, ApiScopes.Organize),
                Client("trusted", Trusted, true, ApiScopes.SavedSearches),
            ],
        });
        await _store.Items.SaveAsync(new ItemRecord { Id = "9500001", Booth = new BoothBlock { Name = "作り物の商品", WishListsCount = 30 } });
        await _store.SavedSearches.SaveAsync(new SavedSearchList
        {
            Entries =
            [
                new SearchHistoryEntry
                {
                    Name = "夏", Text = "夏", Targets = ["name"], KanaInsensitive = true, Sort = "名前順", View = ResultView.List, Folder = "季節",
                    Modules =
                    [
                        new SearchModuleState { Kind = "WishList", Min = "0", Max = "50" },
                        new SearchModuleState { Kind = "WishList", Min = "250", Max = "400" },
                        new SearchModuleState { Kind = "Category", Items = ["3D衣装"], Exclude = true },
                    ],
                },
                new SearchHistoryEntry { Name = "冬", Text = "冬" },
                new SearchHistoryEntry { Name = "夏を使う", Modules = [new SearchModuleState { Kind = "SavedSearch", Items = ["夏"] }] },
            ],
        });

        var handler = new CommandHandler(null!, null!, settings: new SettingsService(_store));
        var hooks = new ApiWriteHooks(
            async (command, token) =>
            {
                if (Interlocked.Exchange(ref _beforeCommand, null) is { } before)
                {
                    await before();
                }

                return await handler.ExecuteAsync(command, cancellationToken: token, origin: CommandOrigin.Api);
            },
            Written: write =>
            {
                lock (_written)
                {
                    _written.Add(write);
                }
            },
            Approvals: _approvals);
        (_app, _, _sync) = await ApiHost.BuildAsync(new ApiHostOptions(_root, 0, Legacy, [], Watch: false, Store: _store, Writes: hooks));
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

    private static ApiClientRecord Client(string id, string token, bool trusted, params string[] scopes) => new()
    {
        Id = id, Name = "作り物の道具" + id, TokenHash = ApiClientBook.HashOf(token), Scopes = scopes, GrantedAt = DateTimeOffset.UnixEpoch, Trusted = trusted,
    };

    private void Use(string token) => _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static StringContent Json(object body) => Json(JsonSerializer.Serialize(body));

    private static async Task<JsonElement> BodyOf(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    private static async Task<string?> CodeOf(HttpResponseMessage response) => (await BodyOf(response)).GetProperty("code").GetString();

    private async Task<string> AcceptedIdAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await BodyOf(response);
        Assert.Equal("pending", body.GetProperty("state").GetString());
        return body.GetProperty("confirmId").GetString()!;
    }

    private async Task<JsonElement> ResultAsync(string id)
        => await BodyOf(await _client.GetAsync($"/v1/confirms/{id}?wait=15"));

    private static void AssertFinished(JsonElement result, string state, string? code)
    {
        Assert.Equal(state, result.GetProperty("state").GetString());
        Assert.Equal(code, result.GetProperty("code").GetString());
    }

    private IReadOnlyList<string?> StoredNames() => _store.SavedSearches.Load().Entries.Select(entry => entry.Name).ToList();

    private string StoredFile() => File.ReadAllText(_store.Paths.SavedSearchesFile);

    /// <summary>読む口の1件（名前で）。</summary>
    private async Task<JsonElement?> ListedAsync(string name)
    {
        var page = await BodyOf(await _client.GetAsync("/v1/saved-searches"));
        foreach (var item in page.GetProperty("items").EnumerateArray())
        {
            if (item.GetProperty("name").GetString() == name)
            {
                return item;
            }
        }

        return null;
    }

    // ---- 種類 ----

    [Fact]
    public async Task 種類を許していないソフトとapi_jsonのトークンは_どの道も403で何も変えない()
    {
        var before = StoredFile();
        foreach (var token in new[] { OrganizeOnly, Legacy })
        {
            Use(token);
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.PostAsync("/v1/saved-searches", Json(new { name = "新しい" }))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.PutAsync("/v1/saved-searches/name", Json(new { name = "冬", newName = "x" }))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.PutAsync("/v1/saved-searches/folder", Json(new { name = "冬", folder = "x" }))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.PutAsync("/v1/saved-searches/order", Json(new { names = new[] { "冬" } }))).StatusCode);
            var delete = await _client.PostAsync("/v1/saved-searches/delete", Json(new { names = new[] { "冬" } }));
            Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
            Assert.Equal("scopeNotGranted", await CodeOf(delete));
        }

        Assert.Empty(_approvals.Asked);
        Assert.Equal(before, StoredFile());
    }

    // ---- 足す ----

    [Fact]
    public async Task 読む口のsearchをそのまま足すと_読み直した条件が送った条件と同じで_表示順は含めない()
    {
        var original = (await ListedAsync("夏"))!.Value;
        var search = original.GetProperty("search").GetRawText();

        var response = await _client.PostAsync("/v1/saved-searches", Json($$"""{"name":"夏の写し","folder":"季節","view":"list","search":{{search}}}"""));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Empty(_approvals.Asked);
        var listed = (await ListedAsync("夏の写し"))!.Value;
        Assert.Equal(search, listed.GetProperty("search").GetRawText());
        Assert.Equal(original.GetProperty("summary").GetString(), listed.GetProperty("summary").GetString());
        Assert.Equal("季節", listed.GetProperty("folder").GetString());
        Assert.Equal("list", listed.GetProperty("view").GetString());
        Assert.True(listed.GetProperty("keepSort").GetBoolean());
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("sort").ValueKind);
        Assert.Equal(search, (await BodyOf(response)).GetProperty("search").GetRawText());

        // フォルダの最後に置く（並びの末尾ではなく、季節の行のすぐ後ろ）
        Assert.Equal(["夏", "夏の写し", "冬", "夏を使う"], StoredNames());
        Assert.Contains(_written, write => write.Kind == "savedSearches");
    }

    [Fact]
    public async Task 保存の形に戻せない条件とsortは_400で何も書かない()
    {
        var before = StoredFile();

        var widened = await _client.PostAsync("/v1/saved-searches", Json("""
            {"name":"広がる","search":{"where":{"and":[{"condition":{"kind":"wishCount","min":0,"max":50}},{"condition":{"kind":"wishCount","min":250}}]}}}
            """));
        Assert.Equal(HttpStatusCode.BadRequest, widened.StatusCode);
        Assert.Equal("unsupportedSearch", await CodeOf(widened));

        var sorted = await _client.PostAsync("/v1/saved-searches", Json("""{"name":"並び","sort":"名前順"}"""));
        Assert.Equal(HttpStatusCode.BadRequest, sorted.StatusCode);
        Assert.Equal("sortNotAccepted", await CodeOf(sorted));

        var view = await _client.PostAsync("/v1/saved-searches", Json("""{"name":"形","view":"grid"}"""));
        Assert.Equal("invalidView", await CodeOf(view));
        Assert.Equal(before, StoredFile());
    }

    [Fact]
    public async Task 同じ名前は大文字小文字と前後の空白が違っても_409で今の物を置き換えない()
    {
        await _client.PostAsync("/v1/saved-searches", Json(new { name = "Summer" }));
        var before = StoredFile();

        var response = await _client.PostAsync("/v1/saved-searches", Json("""{"name":"  summer ","search":{"where":{"text":"上書き"}}}"""));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("savedSearchNameTaken", await CodeOf(response));
        Assert.Equal(before, StoredFile());
    }

    [Fact]
    public async Task 先の確かめの後に画面が同じ名前で保存しても_錠の中で断り_画面の物を置き換えない()
    {
        // 先の確かめは通り、命令を流す直前に画面が同じ名前で保存した（Core の Add は同じ名前を置き換えるので、錠の中で見ないと API の物で上書きになる）
        _beforeCommand = () => _store.SavedSearches.TryUpdateAsync(list => new SavedSearchList
        {
            Entries = SavedSearches.Add(list.Entries, new SearchHistoryEntry { Name = "画面の物", Text = "画面" }),
        });

        var response = await _client.PostAsync("/v1/saved-searches", Json("""{"name":"画面の物","search":{"where":{"text":"API"}}}"""));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("savedSearchNameTaken", await CodeOf(response));
        Assert.Equal("画面", SavedSearches.Find(_store.SavedSearches.Load().Entries, "画面の物")!.Text);
    }

    [Fact]
    public async Task 条件の保存した検索をたどると自分に戻る物は_409で書かない()
    {
        var before = StoredFile();

        // 「夏を使う」の名前で、条件に「夏を使う」自身を入れる（足すと輪）
        var cycle = await _client.PostAsync("/v1/saved-searches", Json("""
            {"name":"輪","search":{"where":{"condition":{"kind":"savedSearch","values":["輪"]}}}}
            """));

        Assert.Equal(HttpStatusCode.Conflict, cycle.StatusCode);
        Assert.Equal("savedSearchCycle", await CodeOf(cycle));
        Assert.Equal(before, StoredFile());
    }

    // ---- 名前の変更・フォルダ・並べ替え ----

    [Fact]
    public async Task 名前の変更は_条件の名前も付いていき_画面へ前と後の名前で知らせる()
    {
        var response = await _client.PutAsync("/v1/saved-searches/name", Json(new { name = "夏", newName = "真夏" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("真夏", (await BodyOf(response)).GetProperty("name").GetString());
        Assert.Equal(["真夏", "冬", "夏を使う"], StoredNames());
        Assert.Equal(["真夏"], _store.SavedSearches.Load().Entries[2].Modules.Single().Items);
        var write = Assert.Single(_written, write => write.Kind == "savedSearchesRenamed");
        Assert.Equal(["夏", "真夏"], write.Ids);
    }

    [Fact]
    public async Task 名前の変更で今ある名前は409_無い名前は404_大文字小文字だけは通る()
    {
        var taken = await _client.PutAsync("/v1/saved-searches/name", Json(new { name = "夏", newName = " 冬 " }));
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal("savedSearchNameTaken", await CodeOf(taken));

        var missing = await _client.PutAsync("/v1/saved-searches/name", Json(new { name = "無い", newName = "x" }));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("savedSearchNotFound", await CodeOf(missing));
        Assert.Equal(["夏", "冬", "夏を使う"], StoredNames());

        await _client.PostAsync("/v1/saved-searches", Json(new { name = "spring" }));
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsync("/v1/saved-searches/name", Json(new { name = "spring", newName = "Spring" }))).StatusCode);
        Assert.Contains("Spring", StoredNames());
    }

    [Fact]
    public async Task フォルダへの出し入れと並べ替えは窓なしで_書かなかった物は後ろに残る()
    {
        var into = await _client.PutAsync("/v1/saved-searches/folder", Json(new { name = "冬", folder = "季節" }));
        Assert.Equal(HttpStatusCode.OK, into.StatusCode);
        Assert.Equal("季節", (await BodyOf(into)).GetProperty("folder").GetString());

        var outOf = await _client.PutAsync("/v1/saved-searches/folder", Json(new { name = "夏", folder = (string?)null }));
        Assert.Equal(JsonValueKind.Null, (await BodyOf(outOf)).GetProperty("folder").ValueKind);

        var order = await _client.PutAsync("/v1/saved-searches/order", Json(new { names = new[] { "夏を使う", "冬" } }));
        Assert.Equal(HttpStatusCode.OK, order.StatusCode);
        Assert.Equal(["夏を使う", "冬", "夏"], StoredNames());
        Assert.Equal(3, (await BodyOf(order)).GetProperty("total").GetInt32());

        var missing = await _client.PutAsync("/v1/saved-searches/order", Json(new { names = new[] { "無い" } }));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Empty(_approvals.Asked);
    }

    // ---- 消す ----

    [Fact]
    public async Task 消すは_202で1回だけ窓で聞き_許すとまとめて消える()
    {
        _approvals.Next = new ApiConfirmDecision(true);
        var id = await AcceptedIdAsync(await _client.PostAsync("/v1/saved-searches/delete", Json(new { names = new[] { "夏", "冬" } })));

        AssertFinished(await ResultAsync(id), "done", null);
        var asked = Assert.Single(_approvals.Asked);
        Assert.Equal(["「夏」（フォルダ「季節」・ほかの保存した検索 1 件が条件に使っている）", "「冬」"], asked.Lines);
        Assert.Equal(["夏を使う"], StoredNames());
        Assert.Null(await ListedAsync("夏"));
    }

    [Fact]
    public async Task 消すを窓でキャンセルされたら_何も変えない_無い名前は窓を出さずに404()
    {
        var before = StoredFile();
        var id = await AcceptedIdAsync(await _client.PostAsync("/v1/saved-searches/delete", Json(new { names = new[] { "冬" } })));
        AssertFinished(await ResultAsync(id), "denied", "confirmationDenied");

        var missing = await _client.PostAsync("/v1/saved-searches/delete", Json(new { names = new[] { "冬", "無い" } }));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Single(_approvals.Asked);
        Assert.Equal(before, StoredFile());
    }

    [Fact]
    public async Task 窓の間に同じ名前の中身が替わったら_許してもchangedWhileConfirmingでどれも消さない()
    {
        _approvals.Next = new ApiConfirmDecision(true);
        _approvals.WhileShown = () => _store.SavedSearches.TryUpdateAsync(list => new SavedSearchList
        {
            Entries = [.. list.Entries.Select(entry => entry.Name == "冬" ? entry with { Text = "別の中身" } : entry)],
        }).ContinueWith(_ => { });
        var id = await AcceptedIdAsync(await _client.PostAsync("/v1/saved-searches/delete", Json(new { names = new[] { "夏", "冬" } })));

        AssertFinished(await ResultAsync(id), "changedWhileConfirming", "changedWhileConfirming");
        Assert.Equal(["夏", "冬", "夏を使う"], StoredNames());
    }

    [Fact]
    public async Task 列で待つ間に消えたら_窓を出さずにchangedWhileConfirmingで終わる()
    {
        _approvals.Hold = new TaskCompletionSource();
        _approvals.Next = new ApiConfirmDecision(true);
        var first = await AcceptedIdAsync(await _client.PostAsync("/v1/saved-searches/delete", Json(new { names = new[] { "夏を使う" } })));
        await _approvals.Shown.WaitAsync(TimeSpan.FromSeconds(15));
        var second = await AcceptedIdAsync(await _client.PostAsync("/v1/saved-searches/delete", Json(new { names = new[] { "冬" } })));

        await _store.SavedSearches.TryUpdateAsync(list => new SavedSearchList { Entries = [.. list.Entries.Where(entry => entry.Name != "冬")] });
        _approvals.Hold.SetResult();

        AssertFinished(await ResultAsync(first), "done", null);
        AssertFinished(await ResultAsync(second), "changedWhileConfirming", "changedWhileConfirming");
        Assert.Single(_approvals.Asked);
    }

    [Fact]
    public async Task 信頼したソフトは_窓を出さずにその場で消して204()
    {
        Use(Trusted);
        var response = await _client.PostAsync("/v1/saved-searches/delete", Json(new { names = new[] { "冬" } }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(_approvals.Asked);
        Assert.Equal(["夏", "夏を使う"], StoredNames());
        Assert.Null(await ListedAsync("冬"));
    }

    /// <summary>作り物の窓：押すボタンを決めておき、聞かれた物を控える。</summary>
    private sealed class Approvals : IApiClientApprovals
    {
        public bool CanAsk { get; set; } = true;

        public ApiConfirmDecision Next { get; set; } = ApiConfirmDecision.Dismissed;

        public List<ApiConfirmRequestInfo> Asked { get; } = [];

        public Func<Task>? WhileShown { get; set; }

        public TaskCompletionSource? Hold { get; set; }

        public SemaphoreSlim Shown { get; } = new(0);

        public Task<ApiClientDecision> AskAsync(ApiClientRequestInfo request, CancellationToken cancellationToken)
            => Task.FromResult(ApiClientDecision.Dismissed);

        public async Task<ApiConfirmDecision> AskConfirmAsync(ApiConfirmRequestInfo request, CancellationToken cancellationToken)
        {
            lock (Asked)
            {
                Asked.Add(request);
            }

            Shown.Release();
            if (Hold is { } hold)
            {
                await hold.Task.WaitAsync(cancellationToken);
            }

            if (WhileShown is { } during)
            {
                await during();
            }

            return Next;
        }
    }
}

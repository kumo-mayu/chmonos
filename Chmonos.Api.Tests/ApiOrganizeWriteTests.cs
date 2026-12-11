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
/// ユーザータグと属性の整理の道（ユーザ判断 2026-12-04・docs/spec/local-api-organize-tags.md）。命令は本物の <see cref="CommandHandler"/> と
/// タグ・属性・設定の作業で通す（保存した検索の条件が付いていくのは設定の作業の中なので、渡さないと黙って何もしない）。窓は作り物。名前・ID は作り物
/// </summary>
public sealed class ApiOrganizeWriteTests : IAsyncLifetime
{
    private const string Granted = "test-token-granted-org-0123456789";
    private const string TagsOnly = "test-token-tagsonly-org-0123456789";
    private const string Trusted = "test-token-trusted-org-0123456789";
    private const string Legacy = "test-token-legacy-org-0123456789";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private readonly Approvals _approvals = new();
    private WebApplication? _app;
    private StoreSync _sync = null!;
    private DataStore _store = null!;
    private HttpClient _client = null!;

    /// <summary>編集画面で開いている商品（作り物の札。この ID の札は取れない）。</summary>
    private string? _editing;

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true, AllowWrites = true });
        JsonStore.Write(_store.Paths.ApiClientsFile, new ApiClientList
        {
            Clients =
            [
                Client("granted", Granted, false, ApiScopes.Organize),
                Client("tagsonly", TagsOnly, false, ApiScopes.Edit),
                Client("trusted", Trusted, true, ApiScopes.Organize),
            ],
        });
        await _store.UserTags.SaveAsync(new UserTagMaster
        {
            Tops = [Top("衣装", "夏", "冬"), Top("Cloth"), Top("小物"), Top("髪型")],
        });
        await _store.Attributes.SaveAsync(new AttributeMaster
        {
            Attributes = [new AttributeDefinition { Name = "質感" }, new AttributeDefinition { Name = "Texture" }, new AttributeDefinition { Name = "色味" }],
        });
        await SaveItemAsync("9400001", [new UserTagAssignment { Top = "衣装", Subs = ["夏"] }], new() { ["質感"] = 80, ["Texture"] = 30 });
        await SaveItemAsync("9400002", [new UserTagAssignment { Top = "Cloth" }, new UserTagAssignment { Top = "小物" }], new() { ["質感"] = 50 });
        await SaveItemAsync("9400003", [new UserTagAssignment { Top = "髪型" }], new() { ["色味"] = 10 });
        await _store.SavedSearches.SaveAsync(new SavedSearchList
        {
            Entries =
            [
                new SearchHistoryEntry
                {
                    Name = "保存",
                    Modules =
                    [
                        new SearchModuleState { Kind = "UserTag", UserTags = [new UserTagCondition { Top = "Cloth" }] },
                        new SearchModuleState { Kind = "Attribute", Ranges = [new AttributeRange("質感", 10, 90)] },
                    ],
                },
            ],
        });

        var handler = new CommandHandler(
            null!, null!,
            userTags: new UserTagService(_store),
            attributes: new AttributeService(_store),
            settings: new SettingsService(_store));
        var hooks = new ApiWriteHooks(
            (command, token) => handler.ExecuteAsync(command, cancellationToken: token, origin: CommandOrigin.Api),
            ClaimItem: id => id == _editing ? null : new CancellationTokenSource(),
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

    private static UserTagTop Top(string name, params string[] subs)
        => new() { Name = name, Subs = subs.Select(sub => new UserTagSub { Name = sub }).ToList() };

    private Task SaveItemAsync(string id, IReadOnlyList<UserTagAssignment> tags, Dictionary<string, int> attributes)
        => _store.Items.SaveAsync(new ItemRecord
        {
            Id = id, Booth = new BoothBlock { Name = "作り物の商品" + id }, Local = new LocalBlock { UserTags = tags, Attributes = attributes },
        });

    private static ApiClientRecord Client(string id, string token, bool trusted, params string[] scopes) => new()
    {
        Id = id, Name = "作り物の道具" + id, TokenHash = ApiClientBook.HashOf(token), Scopes = scopes, GrantedAt = DateTimeOffset.UnixEpoch, Trusted = trusted,
    };

    private void Use(string token) => _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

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
    {
        var response = await _client.GetAsync($"/v1/confirms/{id}?wait=15");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await BodyOf(response);
    }

    private static void AssertFinished(JsonElement result, string state, string? code)
    {
        Assert.Equal(state, result.GetProperty("state").GetString());
        Assert.Equal(code, result.GetProperty("code").GetString());
    }

    private async Task<IReadOnlyList<string>> TopsOfAsync(string id)
        => (await _store.Items.LoadAsync(id))!.Local.UserTags.Select(tag => tag.Top).ToList();

    private IReadOnlyList<string> SavedTops()
        => _store.SavedSearches.Load().Entries.Single().Modules.Single(module => module.Kind == "UserTag").UserTags.Select(tag => tag.Top).ToList();

    private IReadOnlyList<string> SavedRanges()
        => _store.SavedSearches.Load().Entries.Single().Modules.Single(module => module.Kind == "Attribute").Ranges.Select(range => range.Name).ToList();

    /// <summary>API の写しの一覧（直後の GET が書いた後の答えか。商品のファイルを読み直しに入れ忘れると、前の名前が「一覧に無い名前」として残る）。</summary>
    private async Task<IReadOnlyList<string>> CatalogTopsAsync()
        => (await BodyOf(await _client.GetAsync("/v1/user-tags"))).EnumerateArray().Select(top => top.GetProperty("name").GetString()!).ToList();

    private async Task<IReadOnlyList<string>> CatalogAttributesAsync()
        => (await BodyOf(await _client.GetAsync("/v1/attributes"))).EnumerateArray().Select(entry => entry.GetProperty("name").GetString()!).ToList();

    // ---- 種類 ----

    [Fact]
    public async Task 種類を許していないソフトとapi_jsonのトークンは_どの道も403で何も変えない()
    {
        foreach (var token in new[] { TagsOnly, Legacy })
        {
            Use(token);
            var rename = await _client.PutAsync("/v1/user-tags/name", Json(new { top = "髪型", newName = "ヘア" }));
            Assert.Equal(HttpStatusCode.Forbidden, rename.StatusCode);
            Assert.Equal("scopeNotGranted", await CodeOf(rename));
            var merge = await _client.PostAsync("/v1/attributes/merge", Json(new { merges = new[] { new { name = "Texture", into = "質感" } } }));
            Assert.Equal(HttpStatusCode.Forbidden, merge.StatusCode);
        }

        Assert.Empty(_approvals.Asked);
        Assert.Equal(["髪型"], await TopsOfAsync("9400003"));
    }

    // ---- 名前の変更 ----

    [Fact]
    public async Task 名前の変更は_窓なしで商品と保存した検索も書き換え_直後の一覧に前の名前が残らない()
    {
        var response = await _client.PutAsync("/v1/user-tags/name", Json(new { top = "Cloth", newName = "服" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(_approvals.Asked);
        Assert.Equal(["服", "小物"], await TopsOfAsync("9400002"));
        Assert.Equal(["服"], SavedTops());
        var tops = await CatalogTopsAsync();
        Assert.Contains("服", tops);
        Assert.DoesNotContain("Cloth", tops);
    }

    [Fact]
    public async Task 名前の変更で今ある名前を指すと_大文字小文字が違っても409でまとめない()
    {
        var response = await _client.PutAsync("/v1/user-tags/name", Json(new { top = "髪型", newName = "cloth" }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("userTagNameTaken", await CodeOf(response));
        Assert.Equal(["髪型"], await TopsOfAsync("9400003"));
        Assert.Equal(4, _store.UserTags.Load().Tops.Count);

        var sub = await _client.PutAsync("/v1/user-tags/name", Json(new { top = "衣装", sub = "夏", newName = "冬" }));
        Assert.Equal(HttpStatusCode.Conflict, sub.StatusCode);

        var attribute = await _client.PutAsync("/v1/attributes/name", Json(new { name = "Texture", newName = "質感" }));
        Assert.Equal(HttpStatusCode.Conflict, attribute.StatusCode);
        Assert.Equal("attributeNameTaken", await CodeOf(attribute));
        Assert.Equal(3, _store.Attributes.Load().Attributes.Count);
    }

    [Fact]
    public async Task 大文字と小文字だけの変更は_同じ物の名前の変更として通る()
    {
        var response = await _client.PutAsync("/v1/user-tags/name", Json(new { top = "Cloth", newName = "CLOTH" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["CLOTH", "小物"], await TopsOfAsync("9400002"));
    }

    [Fact]
    public async Task 編集画面で開いている商品を書き換える名前の変更は_409で何も変えない()
    {
        _editing = "9400002";
        var response = await _client.PutAsync("/v1/user-tags/name", Json(new { top = "Cloth", newName = "服" }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("itemBeingEdited", await CodeOf(response));
        Assert.Equal(["Cloth", "小物"], await TopsOfAsync("9400002"));
    }

    // ---- まとめる ----

    [Fact]
    public async Task まとめるは_202で1回だけ窓で聞き_許すと商品と保存した検索が寄せ先の綴りになる()
    {
        _approvals.Next = new ApiConfirmDecision(true);
        var id = await AcceptedIdAsync(await _client.PostAsync("/v1/user-tags/merge",
            Json(new { merges = new object[] { new { top = "cloth", into = "衣装" }, new { top = "小物", into = "衣装" } } })));

        AssertFinished(await ResultAsync(id), "done", null);
        var asked = Assert.Single(_approvals.Asked);
        Assert.Equal(["「Cloth」→「衣装」（商品 1 件）", "「小物」→「衣装」（商品 1 件）"], asked.Lines);
        Assert.Equal(["衣装"], await TopsOfAsync("9400002"));
        Assert.Equal(["衣装"], SavedTops());
        var tops = await CatalogTopsAsync();
        Assert.DoesNotContain("Cloth", tops);
        Assert.DoesNotContain("小物", tops);
    }

    [Fact]
    public async Task まとめるで続けて寄せる形と無い名前は_窓を出さずに断る()
    {
        var chained = await _client.PostAsync("/v1/user-tags/merge",
            Json(new { merges = new object[] { new { top = "Cloth", into = "小物" }, new { top = "小物", into = "衣装" } } }));
        Assert.Equal(HttpStatusCode.BadRequest, chained.StatusCode);
        Assert.Equal("chainedMerge", await CodeOf(chained));

        var missing = await _client.PostAsync("/v1/user-tags/merge", Json(new { merges = new object[] { new { top = "無い名前", into = "衣装" } } }));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Empty(_approvals.Asked);
    }

    [Fact]
    public async Task まとめるを窓でキャンセルされたら_何も変えない()
    {
        var id = await AcceptedIdAsync(await _client.PostAsync("/v1/user-tags/merge", Json(new { merges = new object[] { new { top = "Cloth", into = "衣装" } } })));

        AssertFinished(await ResultAsync(id), "denied", "confirmationDenied");
        Assert.Equal(["Cloth", "小物"], await TopsOfAsync("9400002"));
    }

    [Fact]
    public async Task 窓の間に対象が外れたら_許してもchangedWhileConfirmingでどれも変えない()
    {
        _approvals.Next = new ApiConfirmDecision(true);
        _approvals.WhileShown = DropSmallGoodsAsync;
        var id = await AcceptedIdAsync(await _client.PostAsync("/v1/user-tags/merge",
            Json(new { merges = new object[] { new { top = "小物", into = "Cloth" }, new { top = "髪型", into = "Cloth" } } })));

        AssertFinished(await ResultAsync(id), "changedWhileConfirming", "changedWhileConfirming");

        // 残っていた「髪型」も寄せない（人が見た物と違う物を行わない）
        Assert.Equal(["髪型"], await TopsOfAsync("9400003"));
    }

    [Fact]
    public async Task 列で待つ間に対象が外れたら_窓を出さずにchangedWhileConfirmingで終わる()
    {
        _approvals.Hold = new TaskCompletionSource();
        _approvals.Next = new ApiConfirmDecision(true);
        var first = await AcceptedIdAsync(await _client.PostAsync("/v1/user-tags/delete", Json(new { tags = new[] { new { top = "髪型" } } })));
        await _approvals.Shown.WaitAsync(TimeSpan.FromSeconds(15));
        var second = await AcceptedIdAsync(await _client.PostAsync("/v1/user-tags/delete", Json(new { tags = new[] { new { top = "小物" } } })));

        await DropSmallGoodsAsync();
        _approvals.Hold.SetResult();

        AssertFinished(await ResultAsync(first), "done", null);
        AssertFinished(await ResultAsync(second), "changedWhileConfirming", "changedWhileConfirming");
        Assert.Single(_approvals.Asked);
    }

    /// <summary>別の所で「小物」を一覧と商品から外し、API の写しに読ませる（見張りを止めているので、ファイルを名指しして読み直す）。</summary>
    private async Task DropSmallGoodsAsync()
    {
        await _store.UserTags.TryUpdateAsync(master => new UserTagMaster { Tops = master.Tops.Where(top => top.Name != "小物").ToList() });
        var item = (await _store.Items.LoadAsync("9400002"))!;
        await _store.Items.SaveAsync(item with { Local = item.Local with { UserTags = [new UserTagAssignment { Top = "Cloth" }] } });
        _sync.Note(_store.Paths.ItemFile("9400002"));
        _sync.Note(_store.Paths.UserTagsFile);
        await _sync.ApplyPendingAsync();
    }

    [Fact]
    public async Task 信頼したソフトは_窓を出さずにその場で消して一覧を返す()
    {
        Use(Trusted);
        var response = await _client.PostAsync("/v1/user-tags/delete", Json(new { tags = new object[] { new { top = "衣装", sub = "夏" }, new { top = "髪型" } } }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(_approvals.Asked);
        Assert.Empty(await TopsOfAsync("9400003"));
        Assert.Equal(["衣装"], await TopsOfAsync("9400001"));
        Assert.Empty((await _store.Items.LoadAsync("9400001"))!.Local.UserTags.Single().Subs);
    }

    // ---- 入れ子・移動・メモ・並べ替え ----

    [Fact]
    public async Task 入れ子は_小分類を持つ大分類なら409で_許せば商品が入れ先の小分類になる()
    {
        var refused = await _client.PostAsync("/v1/user-tags/nest", Json(new { nests = new[] { new { top = "衣装", into = "Cloth" } } }));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("userTagHasSubs", await CodeOf(refused));

        _approvals.Next = new ApiConfirmDecision(true);
        var id = await AcceptedIdAsync(await _client.PostAsync("/v1/user-tags/nest", Json(new { nests = new[] { new { top = "髪型", into = "小物" } } })));
        AssertFinished(await ResultAsync(id), "done", null);

        var tag = Assert.Single((await _store.Items.LoadAsync("9400003"))!.Local.UserTags);
        Assert.Equal("小物", tag.Top);
        Assert.Equal(["髪型"], tag.Subs);
    }

    [Fact]
    public async Task 小分類の移動は_窓なしで移し_移し先に同じ名前があれば409()
    {
        await _store.UserTags.SaveAsync(new UserTagMaster { Tops = [Top("衣装", "夏", "冬"), Top("Cloth", "冬"), Top("小物"), Top("髪型")] });
        var taken = await _client.PostAsync("/v1/user-tags/move", Json(new { top = "衣装", sub = "冬", toTop = "Cloth" }));
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal("userTagNameTaken", await CodeOf(taken));

        var moved = await _client.PostAsync("/v1/user-tags/move", Json(new { top = "衣装", sub = "夏", toTop = "Cloth", dropEmptySourceTop = true }));
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Empty(_approvals.Asked);
        var tag = Assert.Single((await _store.Items.LoadAsync("9400001"))!.Local.UserTags);
        Assert.Equal("Cloth", tag.Top);
        Assert.Equal(["夏"], tag.Subs);
    }

    [Fact]
    public async Task メモと並べ替えは_窓なしで一覧に書き_一覧に無い名前は404()
    {
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsync("/v1/user-tags/memo", Json(new { top = "衣装", sub = "夏", memo = "作り物のメモ" }))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsync("/v1/user-tags/order", Json(new { names = new[] { "髪型", "小物" } }))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PutAsync("/v1/user-tags/memo", Json(new { top = "無い名前", memo = "x" }))).StatusCode);

        var master = _store.UserTags.Load();
        Assert.Equal("作り物のメモ", master.Tops.Single(top => top.Name == "衣装").Subs.Single(sub => sub.Name == "夏").Memo);
        Assert.Equal(["髪型", "小物", "衣装", "Cloth"], master.Tops.Select(top => top.Name));
        Assert.Empty(_approvals.Asked);
    }

    // ---- 属性 ----

    [Fact]
    public async Task 属性のまとめるは_食い違う値の件数と残す側を窓に出し_許すと寄せ元の値で書く()
    {
        _approvals.Next = new ApiConfirmDecision(true);
        var id = await AcceptedIdAsync(await _client.PostAsync("/v1/attributes/merge",
            Json(new { merges = new[] { new { name = "質感", into = "texture", keep = "source" } } })));

        AssertFinished(await ResultAsync(id), "done", null);
        Assert.Equal(["「質感」→「Texture」（商品 2 件・値が食い違う 1 件は「質感」の値を残す）"], Assert.Single(_approvals.Asked).Lines);
        var item = (await _store.Items.LoadAsync("9400001"))!;
        Assert.Equal(80, item.Local.Attributes["Texture"]);
        Assert.False(item.Local.Attributes.ContainsKey("質感"));
        Assert.Equal(["Texture"], SavedRanges());
        Assert.DoesNotContain("質感", await CatalogAttributesAsync());
    }

    [Fact]
    public async Task 属性の名前の変更と削除とメモと既定と並べ替え()
    {
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsync("/v1/attributes/name", Json(new { name = "質感", newName = "手触り" }))).StatusCode);
        Assert.Equal(["手触り"], SavedRanges());
        Assert.Equal(50, (await _store.Items.LoadAsync("9400002"))!.Local.Attributes["手触り"]);

        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsync("/v1/attributes/memo", Json(new { name = "色味", memo = "作り物のメモ" }))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsync("/v1/attributes/default", Json(new { name = "色味", isDefault = true }))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsync("/v1/attributes/order", Json(new { names = new[] { "色味" } }))).StatusCode);
        var first = _store.Attributes.Load().Attributes[0];
        Assert.Equal(("色味", "作り物のメモ", true), (first.Name, first.Memo, first.IsDefault));
        Assert.Empty(_approvals.Asked);

        _approvals.Next = new ApiConfirmDecision(true);
        var id = await AcceptedIdAsync(await _client.PostAsync("/v1/attributes/delete", Json(new { names = new[] { "色味" } })));
        AssertFinished(await ResultAsync(id), "done", null);
        Assert.Equal(["「色味」（商品 1 件）"], Assert.Single(_approvals.Asked).Lines);
        Assert.Empty((await _store.Items.LoadAsync("9400003"))!.Local.Attributes);
        Assert.DoesNotContain("色味", await CatalogAttributesAsync());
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

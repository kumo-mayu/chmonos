using Chmonos.Core.Booth;
using Chmonos.Core.Commands;
using Chmonos.Core.Images;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Chmonos.Query;
using Chmonos.Sdk;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// sdk/csharp/ChmonosClient.cs の「よく使う物」の関数（ページ送り・商品の書き込み・確認の窓の待ち・Unity へ送る待ち・拡張の欄）を本物の API に当てる。
/// 命令は本物の <see cref="CommandHandler"/> と保存で通し、許しと確認の窓・Unity は作り物。動いている Chmonos の札・利用者のフォルダには触れない。名前・ID は作り物
/// </summary>
public sealed class SdkCsharpHelperTests : IAsyncLifetime
{
    private const string AvatarId = "9600510";
    private const string Ns = "sdk-test";
    private static readonly string[] Items = ["9600501", "9600502", "9600503", "9600504", "9600505"];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private readonly Approvals _approvals = new();
    private readonly FakeUnity _unity = new();
    private readonly List<string> _shown = [];
    private WebApplication? _app;
    private DataStore _store = null!;
    private ChmonosClient _client = null!;

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true });
        foreach (var id in Items)
        {
            await _store.Items.SaveAsync(new ItemRecord { Id = id, Booth = new BoothBlock { Name = "作り物の上着" + id[^1] } });
        }

        await _store.Items.SaveAsync(new ItemRecord { Id = AvatarId, Booth = new BoothBlock { Name = "作り物のアバター" } });
        await _store.Avatars.SaveAsync(new AvatarRegistry { Entries = [new AvatarRegistryEntry { ItemId = AvatarId, BoothName = "作り物のアバター", AvatarOverride = true }] });
        await _store.UserTags.SaveAsync(new UserTagMaster { Tops = [new UserTagTop { Name = "作り物" }] });
        await _store.Attributes.SaveAsync(new AttributeMaster { Attributes = [new AttributeDefinition { Name = "かわいさ" }] });
        await _store.Extensions.ChangeSchemaAsync(Ns, _ => new ExtensionSchemaFile
        {
            Label = "作り物",
            Software = "作り物のSDK道具",
            Fields = [new ExtensionField { Key = "note", Label = "メモ", Type = ExtensionFieldTypes.Text }],
        });

        // BOOTH の口は投げる作り物（改変の作成・削除は手元だけで、通信しない）
        var settings = new AppSettings { FetchIntervalMs = 0, SaveImages = false };
        var booth = new BoothClient(new HttpClient(new NoNetwork()), settings, (_, _) => Task.CompletedTask);
        var handler = new CommandHandler(
            null!, null!, new EditService(_store),
            userTags: new UserTagService(_store),
            attributes: new AttributeService(_store),
            modifications: new ModificationService(_store, new ImagePipeline(booth, _store.Paths, settings)))
        {
            Recent = _store.Recent,
            Extensions = _store.Extensions,
        };
        var hooks = new ApiWriteHooks(
            (command, token) => handler.ExecuteAsync(command, cancellationToken: token, origin: CommandOrigin.Api),
            Unity: _unity,
            ShowItem: id =>
            {
                lock (_shown)
                {
                    _shown.Add(id);
                }

                return Task.FromResult(true);
            },
            Approvals: _approvals);
        (_app, _, _) = await ApiHost.BuildAsync(new ApiHostOptions(
            _root, 0, "test-token-sdk-helper-0123456789", [], Watch: false, Store: _store, Writes: hooks, Owners: new Owners()));
        await _app.StartAsync();

        var manifest = new ChmonosManifest("作り物のSDK道具") { Namespace = Ns };
        foreach (var scope in new[] { "edit", "organize", "unity", "open" })
        {
            manifest.Scopes.Add(scope);
        }

        var options = new ChmonosOptions { BaseUrl = $"http://127.0.0.1:{new Uri(_app.Urls.Single()).Port}", TokenFile = Path.Combine(_root, "sdk", "tokens.json") };
        _client = await ChmonosClient.ConnectAsync(manifest, options).WaitAsync(TimeSpan.FromSeconds(10));
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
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

    [Fact]
    public async Task ページ送りで全件が来て_maxで切れる()
    {
        // 1ページ2件で送り、続きの印を辿って全部（商品5件とアバター1件）が来る
        var listed = await _client.FetchAllAsync("/v1/items?sort=id", pageSize: 2);
        Assert.Equal([.. Items, AvatarId], listed.Select(item => ChmonosJson.Str((Dictionary<string, object>)item, "id")));
        var searched = await _client.FetchAllAsync("/v1/search", new Dictionary<string, object> { ["where"] = new Dictionary<string, object> { ["text"] = "上着" } }, pageSize: 2);
        Assert.Equal(5, searched.Count);

        Assert.Equal(5, (await _client.SearchAllAsync(new Dictionary<string, object> { ["text"] = "上着" })).Count);
        Assert.Equal(3, (await _client.SearchAllAsync(new Dictionary<string, object> { ["text"] = "上着" }, max: 3)).Count);
        Assert.Equal(6, (await _client.ListItemsAsync()).Count);
        Assert.Equal(2, (await _client.ListItemsAsync(max: 2)).Count);

        var batch = await _client.GetItemsAsync([Items[0], "9600599"]);
        Assert.Equal("作り物の上着1", ChmonosJson.Str((Dictionary<string, object>)Assert.Single(ChmonosJson.List(batch, "items")), "name"));
        Assert.Equal("9600599", Assert.Single(ChmonosJson.List(batch, "missing")));
    }

    [Fact]
    public async Task お気に入りとメモとタグと属性と対応アバターが書け_一覧が読める()
    {
        var item = Items[0];
        Assert.True(ChmonosJson.Bool(await _client.SetFavoriteAsync(item), "isFavorite"));
        await _client.SetMemoAsync(item, "作り物のメモ");
        await _client.AddTagAsync(item, "作り物");
        await _client.SetAttributesAsync(item, new Dictionary<string, int?> { ["かわいさ"] = 80 });
        await _client.AddAvatarAsync(item, AvatarId);
        await _client.SetHiddenAsync(Items[1]);
        await _client.MarkUsedAsync(item);
        await _client.ShowItemAsync(item);

        var saved = (await _store.Items.LoadAsync(item))!.Local;
        Assert.True(saved.IsFavorite);
        Assert.Equal("作り物のメモ", saved.Memo);
        Assert.Equal("作り物", Assert.Single(saved.UserTags).Top);
        Assert.Equal(80, saved.Attributes["かわいさ"]);
        Assert.Contains(saved.Avatars, link => link.AvatarItemId == AvatarId && !link.Rejected);
        Assert.True((await _store.Items.LoadAsync(Items[1]))!.Local.IsHidden);
        Assert.Equal([item], _shown);

        await _client.RemoveTagAsync(item, "作り物");
        await _client.RemoveAvatarAsync(item, AvatarId);
        saved = (await _store.Items.LoadAsync(item))!.Local;
        Assert.Empty(saved.UserTags);
        Assert.DoesNotContain(saved.Avatars, link => link.AvatarItemId == AvatarId && !link.Rejected);

        Assert.Equal("作り物", ChmonosJson.Str(Assert.Single(await _client.ListUserTagsAsync()), "name"));
        Assert.Contains(await _client.ListAttributesAsync(), attribute => ChmonosJson.Str(attribute, "name") == "かわいさ");
        Assert.Equal(AvatarId, ChmonosJson.Str(Assert.Single(await _client.ListAvatarsAsync()), "id"));
        Assert.Equal(AvatarId, ChmonosJson.Str(await _client.GetAvatarAsync(AvatarId), "id"));
        Assert.True(ChmonosJson.Long(await _client.GetChangesAsync(), "sequence") > 0);
    }

    [Fact]
    public async Task 確認の窓が要る削除は_許せばdoneまで待ち_拒めば誤りで_待つのをやめれば取り消せる()
    {
        var first = await _client.CreateModificationAsync(AvatarId, "作り物の改変");
        var firstId = ChmonosJson.Str(first, "id");
        await _client.AddModificationItemAsync(firstId, Items[0]);
        Assert.Equal(Items[0], ChmonosJson.Str(Assert.Single(ChmonosJson.Objs(await _client.GetModificationAsync(firstId), "members")), "itemId"));

        // 拒む：何も消えず、控えの code の誤り
        _approvals.Next = ApiConfirmDecision.Dismissed;
        var denied = await Assert.ThrowsAsync<ChmonosException>(() => _client.DeleteModificationsAsync([firstId]));
        Assert.Equal("confirmationDenied", denied.Code);
        Assert.Single(await _client.ListModificationsAsync());

        // 許す：done まで待って控えを返し、消えている
        _approvals.Next = new ApiConfirmDecision(true);
        var done = await _client.DeleteModificationsAsync([firstId]);
        Assert.Equal("done", ChmonosJson.Str(done, "state"));
        Assert.Empty(await _client.ListModificationsAsync());

        // 窓を開いたまま待つのをやめると pending の控えが返り、取り消せる
        var second = ChmonosJson.Str(await _client.CreateModificationAsync(AvatarId, "作り物の改変・二"), "id");
        _approvals.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = await _client.DeleteModificationsAsync([second], TimeSpan.FromSeconds(1));
        Assert.Equal("pending", ChmonosJson.Str(pending, "state"));
        var cancelled = await _client.CancelConfirmAsync(ChmonosJson.Str(pending, "confirmId"));
        Assert.Equal("cancelled", ChmonosJson.Str(cancelled, "state"));
        Assert.Single(await _client.ListModificationsAsync());
    }

    [Fact]
    public async Task Unityへ送って終わりまで待て_止められる()
    {
        var ended = await _client.SendToUnityAsync(Items[0], wait: true);
        Assert.Equal("imported", ChmonosJson.Str(ended, "state"));
        Assert.True(_unity.Polled >= 2);

        var started = await _client.SendToUnityAsync(Items[1]);
        Assert.Equal("sending", ChmonosJson.Str(started, "state"));
        Assert.Equal("stopped", ChmonosJson.Str(await _client.CancelSendAsync(ChmonosJson.Str(started, "sendId")), "state"));
    }

    [Fact]
    public async Task 拡張の欄をまとめて書いて読め_誤りは1件ずつ返る()
    {
        var entries = new[]
        {
            new Dictionary<string, object> { ["target"] = "items", ["key"] = Items[0], ["values"] = new Dictionary<string, object> { ["note"] = "作り物の値" } },
        };
        var written = await _client.WriteExtensionsAsync(Ns, entries);
        Assert.Single(ChmonosJson.List(written, "written"));
        var values = await _client.GetExtensionValuesAsync(Ns, "items", Items[0]);
        Assert.Equal("作り物の値", ChmonosJson.Str(ChmonosJson.Obj(values, "values"), "note"));

        var wrong = new[] { new Dictionary<string, object> { ["target"] = "items", ["key"] = Items[0], ["values"] = new Dictionary<string, object> { ["unknown"] = 1L } } };
        var refused = await Assert.ThrowsAsync<ChmonosException>(() => _client.WriteExtensionsAsync(Ns, wrong));
        Assert.Equal("invalidBatch", refused.Code);
        Assert.Equal("unknownField", ChmonosJson.Str(Assert.Single(refused.Errors), "code"));
    }

    [Fact]
    public async Task SendRawAsyncでETagを読み_古いIf_Matchは412_同じIf_None_Matchは304を状態で返す()
    {
        var path = "/v1/items/" + Items[0] + "/extensions/" + Ns;
        var body = new Dictionary<string, object> { ["values"] = new Dictionary<string, object> { ["note"] = "1回目" } };
        Assert.Equal(200, (await _client.SendRawAsync(new HttpMethod("PUT"), path, body)).Status);

        var read = await _client.SendRawAsync(HttpMethod.Get, path);
        Assert.Equal(200, read.Status);
        var etag = read.Header("etag");
        Assert.False(string.IsNullOrEmpty(etag));
        Assert.Equal("1回目", ChmonosJson.Str(ChmonosJson.Obj(read.Body as Dictionary<string, object>, "values"), "note"));
        Assert.Equal(304, (await _client.SendRawAsync(HttpMethod.Get, path, headers: new Dictionary<string, string> { ["If-None-Match"] = etag })).Status);

        // 読んだ時の ETag で書けば通り、同じ ETag でもう一度書くと（中身が変わったので）412
        body["values"] = new Dictionary<string, object> { ["note"] = "2回目" };
        Assert.Equal(200, (await _client.SendRawAsync(new HttpMethod("PUT"), path, body, new Dictionary<string, string> { ["If-Match"] = etag })).Status);
        body["values"] = new Dictionary<string, object> { ["note"] = "3回目" };
        var stale = await _client.SendRawAsync(new HttpMethod("PUT"), path, body, new Dictionary<string, string> { ["If-Match"] = etag });
        Assert.Equal(412, stale.Status);
        Assert.False(string.IsNullOrEmpty(ChmonosJson.Str(stale.Body as Dictionary<string, object>, "code")));

        // トークンは上書きさせない・道の確かめも同じ
        await Assert.ThrowsAsync<ArgumentException>(() => _client.SendRawAsync(HttpMethod.Get, path, headers: new Dictionary<string, string> { ["authorization"] = "Bearer x" }));
        await Assert.ThrowsAsync<ArgumentException>(() => _client.SendRawAsync(HttpMethod.Get, "//example.invalid" + path));
    }

    private sealed class Owners : IConnectionOwners
    {
        public string? ExePathOf(int serverPort, int clientPort) => @"C:\作り物\道具\Tool.exe";
    }

    /// <summary>作り物の窓：許しの求めは全部の許可で許し、確認の窓は決めておいたボタンを押す（Hold があれば、取り消されるまで開いたまま）。</summary>
    private sealed class Approvals : IApiClientApprovals
    {
        public ApiConfirmDecision Next { get; set; } = ApiConfirmDecision.Dismissed;

        public TaskCompletionSource? Hold { get; set; }

        public bool CanAsk => true;

        public Task<ApiClientDecision> AskAsync(ApiClientRequestInfo request, CancellationToken cancellationToken)
            => Task.FromResult(new ApiClientDecision(true, [ApiScopes.Edit, ApiScopes.Organize, ApiScopes.Unity, ApiScopes.Open]));

        public async Task<ApiConfirmDecision> AskConfirmAsync(ApiConfirmRequestInfo request, CancellationToken cancellationToken)
        {
            if (Hold is { } hold)
            {
                await hold.Task.WaitAsync(cancellationToken);
            }

            return Next;
        }
    }

    /// <summary>作り物の Unity：送りは初めの1回だけ sending と答え、2回目からは取り込んだ。止めると stopped。</summary>
    private sealed class FakeUnity : IApiUnity
    {
        private readonly Dictionary<string, int> _reads = [];
        private readonly Dictionary<string, UnitySendStatus> _sends = [];

        public int Polled { get; private set; }

        public UnitySendStatus? Last { get; private set; }

        public IReadOnlyList<UnityEditorRef> OpenEditors() => [new UnityEditorRef(1, "作り物", @"C:\作り物\Project")];

        public (UnitySendStatus Started, Task<UnitySendStatus> Finished) Start(ItemRecord item, UnitySendRequest request)
        {
            var status = Status(Guid.NewGuid().ToString("N"), item.Id, UnitySendStates.Sending);
            lock (_sends)
            {
                _sends[status.SendId] = status;
                _reads[status.SendId] = 0;
            }

            Last = status;
            return (status, new TaskCompletionSource<UnitySendStatus>().Task);
        }

        public (UnitySendStatus Started, Task<UnitySendStatus> Finished) StartModification(UnityModificationSend send)
            => throw new NotSupportedException();

        public UnitySendStatus? Find(string sendId)
        {
            lock (_sends)
            {
                if (!_sends.TryGetValue(sendId, out var status))
                {
                    return null;
                }

                Polled++;
                return ++_reads[sendId] == 1 ? status : status with { State = UnitySendStates.Imported, EndedAt = DateTimeOffset.Now };
            }
        }

        public (UnitySendStatus Current, Task<UnitySendStatus> Finished) Cancel(string sendId)
        {
            UnitySendStatus status;
            lock (_sends)
            {
                status = _sends[sendId];
            }

            return (status, Task.FromResult(status with { State = UnitySendStates.Stopped, EndedAt = DateTimeOffset.Now }));
        }

        private static UnitySendStatus Status(string sendId, string itemId, string state)
            => new(sendId, itemId, null, "作り物", "Assets/作り物.unitypackage", null, @"C:\作り物\Project", state, null, DateTimeOffset.Now, null, []);
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new InvalidOperationException("BOOTH へ問い合わせてはいけません。");
    }
}

using System.Net;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Chmonos.Sdk;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// sdk/csharp/ChmonosClient.cs（プラグイン向けの1ファイルのクライアント。この試験の csproj が写さずに取り込む）を本物の API に当てる：
/// 許可を求めてトークンを受け取り控える・2回目は控えたトークンで窓を出さない・読む・項目が押されたらタグを付けて結果を返す・bye・誤りの code。
/// 動いている Chmonos の札・利用者のフォルダには触れない（BaseUrl と TokenFile を試験の一時フォルダへ向ける）。名前・ID は作り物
/// </summary>
public sealed class SdkCsharpClientTests : IAsyncLifetime
{
    private const string LegacyToken = "test-token-sdk-0123456789";
    private const string Item = "9600401";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private readonly Approvals _approvals = new();
    private readonly PluginEventHub _hub = new(() => DateTimeOffset.Now);
    private readonly List<string> _log = [];
    private WebApplication? _app;
    private ApiState _state = null!;
    private DataStore _store = null!;
    private string _baseUrl = null!;

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true });
        await _store.Items.SaveAsync(new ItemRecord { Id = Item, Booth = new BoothBlock { Name = "作り物の上着" } });
        await _store.UserTags.SaveAsync(new UserTagMaster { Tops = [new UserTagTop { Name = "作り物" }] });

        var writes = new ApiWriteHooks(ExecuteAsync, Approvals: _approvals);
        (_app, _state, _) = await ApiHost.BuildAsync(new ApiHostOptions(
            _root, 0, LegacyToken, [], Watch: false, Store: _store, Writes: writes, Owners: new Owners(), Plugins: _hub));
        await _app.StartAsync();
        _baseUrl = $"http://127.0.0.1:{new Uri(_app.Urls.Single()).Port}";
    }

    public async Task DisposeAsync()
    {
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
    public async Task 許可を求めて読み_押された項目でタグを付けて結果を返し_2回目は窓を出さない()
    {
        var tokenFile = Path.Combine(_root, "sdk", "tokens.json");
        var options = new ChmonosOptions { BaseUrl = _baseUrl, TokenFile = tokenFile, Log = line => { lock (_log) { _log.Add(line); } } };

        // 初回：窓が出て、人が許すとつながる
        var connecting = ChmonosClient.ConnectAsync(Manifest(), options);
        var asked = await _approvals.NextAsync();
        Assert.Equal("作り物の道具", asked.Info.Name);
        Assert.Equal("add-tag", Assert.Single(asked.Info.Manifest!.Menu!).Id);
        asked.Answer(new ApiClientDecision(true, [ApiScopes.Edit]));
        using var chmonos = await connecting.WaitAsync(TimeSpan.FromSeconds(10));

        // トークンは控えのファイルにだけあり、知らせ（ログ）には出ない
        var tokens = (Dictionary<string, object>)ChmonosJson.Parse(File.ReadAllText(tokenFile));
        var token = ChmonosJson.Str(tokens, _baseUrl);
        Assert.False(string.IsNullOrEmpty(token));
        lock (_log)
        {
            Assert.NotEmpty(_log);
            Assert.DoesNotContain(_log, line => line.Contains(token));
        }

        // 読む
        var item = await chmonos.GetItemAsync(Item);
        Assert.Equal("作り物の上着", ChmonosJson.Str(item, "name"));

        // 無い商品は code 付きの誤り
        var missing = await Assert.ThrowsAsync<ChmonosException>(() => chmonos.GetItemAsync("9600499"));
        Assert.Equal((int)HttpStatusCode.NotFound, missing.Status);
        Assert.False(string.IsNullOrEmpty(missing.Code));

        // 項目が押されたら、受け取った商品にタグを付けて結果を返す
        using var stop = new CancellationTokenSource();
        var handled = new TaskCompletionSource<ChmonosEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = chmonos.RunAsync(async e =>
        {
            await chmonos.AddTagAsync(ChmonosJson.Str(e.Items[0], "itemId"), "作り物");
            handled.TrySetResult(e);
            return "付けました";
        }, stop.Token);

        var clientId = Assert.Single(_state.Clients.All).Id;
        await WaitUntilAsync(() => _hub.IsResponding(clientId));
        Assert.True((await _hub.SendMenuAsync(clientId, "add-tag", PluginMenus.WhereItem, [Item])).Sent);

        var pressed = await handled.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("menu", pressed.Kind);
        Assert.Equal("add-tag", pressed.MenuId);
        Assert.Equal("作り物の上着", ChmonosJson.Str(pressed.Items[0], "name"));
        var saved = await _store.Items.LoadAsync(Item);
        Assert.Equal("作り物", Assert.Single(saved!.Local!.UserTags).Top);

        // 止めると bye を送り、次に取りに来るまで応答していない扱いになる。結果を返す所で誤りが出ていれば RunAsync が投げる
        stop.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(_hub.IsResponding(clientId));

        // 2回目：控えたトークンで manifest を送り直すだけで、窓は出ない
        using var again = await ChmonosClient.ConnectAsync(Manifest(), options).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, _approvals.Pending);
        Assert.Equal("作り物の上着", ChmonosJson.Str(await again.GetItemAsync(Item), "name"));
    }

    [Fact]
    public async Task 許可されなければ_ChmonosExceptionで止まり_トークンを控えない()
    {
        var tokenFile = Path.Combine(_root, "sdk", "denied.json");
        var connecting = ChmonosClient.ConnectAsync(Manifest(), new ChmonosOptions { BaseUrl = _baseUrl, TokenFile = tokenFile });
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(false, []));

        var error = await Assert.ThrowsAsync<ChmonosException>(() => connecting.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("denied", error.Code);
        Assert.False(File.Exists(tokenFile));
    }

    [Fact]
    public void JSONの読み書きは_入れ子_null_数_エスケープを保つ()
    {
        var text = ChmonosJson.Write(new Dictionary<string, object?>
        {
            ["s"] = "改行\n\"引用\"\\", ["n"] = null, ["i"] = 12L, ["d"] = 0.5, ["b"] = true, ["a"] = new object[] { "x", 1, new List<object>() },
        });
        var back = (Dictionary<string, object>)ChmonosJson.Parse(text);

        Assert.Equal("改行\n\"引用\"\\", back["s"]);
        Assert.Null(back["n"]);
        Assert.Equal(12L, back["i"]);
        Assert.Equal(0.5, back["d"]);
        Assert.Equal(true, back["b"]);
        Assert.Equal(3, ((List<object>)back["a"]).Count);
        Assert.Equal("é", ChmonosJson.Parse("\"\\u00e9\""));
    }

    [Fact]
    public async Task ループバック以外にはつながない()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => ChmonosClient.ConnectAsync(Manifest(), new ChmonosOptions { BaseUrl = "http://example.invalid:1" }));
    }

    private static ChmonosManifest Manifest()
    {
        var manifest = new ChmonosManifest("作り物の道具") { Version = "0.1.0" };
        manifest.Scopes.Add("edit");
        manifest.MenuItems.Add(ChmonosManifest.MenuItem("add-tag", "タグを付ける", ["item"], ["name"]));
        return manifest;
    }

    // タグの足し引きだけを本物の保存で行う作り物の命令の口
    private async Task<CommandResult> ExecuteAsync(UiCommand command, CancellationToken cancellationToken)
    {
        if (command is UiCommand.ChangeItemLocal change)
        {
            return await _store.Items.ChangeLocalAsync(change.ItemId, change.Change, change.Owns, cancellationToken)
                ? new CommandResult.ItemSaved(change.ItemId)
                : new CommandResult.Failed("商品がありません。");
        }

        return new CommandResult.Failed("作り物の口では書けない命令です。");
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "時間内に条件が満たされませんでした。");
            await Task.Delay(20);
        }
    }

    private sealed class Owners : IConnectionOwners
    {
        public string? ExePathOf(int serverPort, int clientPort) => @"C:\作り物\道具\Tool.exe";
    }

    /// <summary>作り物の聞く口：聞かれた物を並べ、試験が答えるまで待つ。</summary>
    private sealed class Approvals : IApiClientApprovals
    {
        private readonly System.Threading.Channels.Channel<Asked> _asked = System.Threading.Channels.Channel.CreateUnbounded<Asked>();

        public bool CanAsk => true;

        public int Pending => _asked.Reader.Count;

        public async Task<ApiClientDecision> AskAsync(ApiClientRequestInfo request, CancellationToken cancellationToken)
        {
            var asked = new Asked(request);
            await _asked.Writer.WriteAsync(asked, cancellationToken);
            return await asked.Decision.Task.WaitAsync(cancellationToken);
        }

        public async Task<Asked> NextAsync() => await _asked.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
    }

    private sealed class Asked(ApiClientRequestInfo info)
    {
        public ApiClientRequestInfo Info { get; } = info;

        public TaskCompletionSource<ApiClientDecision> Decision { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Answer(ApiClientDecision decision) => Decision.SetResult(decision);
    }
}

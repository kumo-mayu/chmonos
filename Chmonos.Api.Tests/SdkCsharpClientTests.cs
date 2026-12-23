using System.Net;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Chmonos.Sdk;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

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
    private readonly Owners _owners = new();
    private readonly PluginEventHub _hub = new(() => DateTimeOffset.Now);
    private readonly List<string> _log = [];
    private WebApplication? _app;
    private ApiState _state = null!;
    private DataStore _store = null!;
    private string _baseUrl = null!;
    private int _port;

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true });
        await _store.Items.SaveAsync(new ItemRecord { Id = Item, Booth = new BoothBlock { Name = "作り物の上着" } });
        await _store.UserTags.SaveAsync(new UserTagMaster { Tops = [new UserTagTop { Name = "作り物" }] });

        await StartHostAsync(_hub, 0);
    }

    // API を起こす。Chmonos を起動し直した時と同じく、同じ保存先に新しい知らせの口（通番と epoch が新しい）で起こし直せる
    private async Task StartHostAsync(PluginEventHub hub, int port)
    {
        var writes = new ApiWriteHooks(ExecuteAsync, Approvals: _approvals);
        (_app, _state, _) = await ApiHost.BuildAsync(new ApiHostOptions(
            _root, port, LegacyToken, [], Watch: false, Store: _store, Writes: writes, Owners: _owners, Plugins: hub));
        await _app.StartAsync();
        _port = new Uri(_app.Urls.Single()).Port;
        _baseUrl = $"http://127.0.0.1:{_port}";
    }

    private async Task StopHostAsync()
    {
        await _app!.StopAsync();
        await _app.DisposeAsync();
        _app = null;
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
        var token = SavedToken(tokenFile);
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

        // 止めると bye を送り、次に取りに来るまで応答していない扱いになる
        stop.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(_hub.IsResponding(clientId));

        // 2回目：控えたトークンで manifest を送り直すだけで、窓は出ない
        using var again = await ChmonosClient.ConnectAsync(Manifest(), options).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, _approvals.Pending);
        Assert.Equal("作り物の上着", ChmonosJson.Str(await again.GetItemAsync(Item), "name"));
    }

    [Fact]
    public async Task manifestで許可を増やすと_人が許すまでManifestStateがpending()
    {
        var options = new ChmonosOptions { BaseUrl = _baseUrl, TokenFile = Path.Combine(_root, "sdk", "tokens.json") };
        using (var first = await ConnectApprovedAsync(options))
        {
            Assert.Equal("approved", first.ManifestState);
        }

        // 同じ manifest なら聞かずに approved
        using (var same = await ChmonosClient.ConnectAsync(Manifest(), options).WaitAsync(TimeSpan.FromSeconds(10)))
        {
            Assert.Equal("approved", same.ManifestState);
        }

        // 許可を増やすと窓の列に入り、つないだ時点では pending
        var grown = Manifest();
        grown.Scopes.Add("unity");
        using var chmonos = await ChmonosClient.ConnectAsync(grown, options).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("pending", chmonos.ManifestState);
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, [ApiScopes.Edit, ApiScopes.Watch, ApiScopes.Unity]));

        // 許した後の書き込みが終わるまで待つ（試験の後片付けでフォルダを消す時に、書きかけのファイルに当たらないよう）
        var until = DateTime.UtcNow.AddSeconds(10);
        while (ChmonosJson.Str(await chmonos.GetAsync("/v1/clients/me/manifest") as Dictionary<string, object>, "state") != "approved")
        {
            Assert.True(DateTime.UtcNow < until, "許した後の状態が approved になりませんでした。");
            await Task.Delay(20);
        }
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

    // 期待値は experiments/SdkPythonCheck/check.py と同じ（両言語のソフトが同じ名前なら同じフォルダを使う）
    [Theory]
    [InlineData("作り物の道具", "作り物の道具-71d9556a")]
    [InlineData("a:b", "a_b-6783a31e")]
    [InlineData("a?b", "a_b-c2a7b64a")]
    [InlineData("CON.tool", "CON_tool-79ff6cc9")]
    [InlineData("..", "__-5ec1f7e7")]
    [InlineData("abc. ", "abc_ -df7f2436")]
    [InlineData("My Tool", "My Tool-2f28f300")]
    public void トークンの控えのフォルダ名は_使えない字を置き換えて名前のハッシュを添える(string name, string folder)
    {
        Assert.Equal(folder, ChmonosClient.TokenFolderName(name));
    }

    [Fact]
    public async Task 控えに別の保存先のトークンがあっても_書き足す時に消さず_一時ファイルを残さない()
    {
        var tokenFile = Path.Combine(_root, "sdk", "tokens.json");
        Directory.CreateDirectory(Path.GetDirectoryName(tokenFile)!);
        File.WriteAllText(tokenFile, ChmonosJson.Write(new Dictionary<string, object?> { ["作り物の別の保存先"] = "fake-token-other" }));

        using var chmonos = await ConnectApprovedAsync(new ChmonosOptions { BaseUrl = _baseUrl, TokenFile = tokenFile });
        var tokens = (Dictionary<string, object>)ChmonosJson.Parse(File.ReadAllText(tokenFile));
        Assert.Equal("fake-token-other", ChmonosJson.Str(tokens, "作り物の別の保存先"));
        Assert.False(string.IsNullOrEmpty(SavedToken(tokenFile)));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(tokenFile)!, "*.tmp"));
    }

    [Fact]
    public async Task 同じ名前の別のexeの2つのソフトは_同じ控えにそれぞれのトークンを足し_交互につないでも窓を出さず互いを書き換えない()
    {
        // 同じ名前の別のソフト（例えば同じ名前の Python と Unity の道具）は同じ控えのファイルを使う
        var tokenFile = Path.Combine(_root, "sdk", "tokens.json");
        const string first = @"C:\作り物\道具\Tool.exe";
        const string second = @"C:\作り物\別の道具\Unity.exe";
        var options = new ChmonosOptions { BaseUrl = _baseUrl, TokenFile = tokenFile };

        _owners.Exe = first;
        (await ConnectApprovedAsync(options)).Dispose();
        _owners.Exe = second;
        // 前のソフトのトークンは otherProgram で飛ばし、自分の許可を求める（窓は1回）
        (await ConnectApprovedAsync(options)).Dispose();

        var tokens = ChmonosJson.List((Dictionary<string, object>)ChmonosJson.Parse(File.ReadAllText(tokenFile)), _baseUrl);
        Assert.Equal(2, tokens.Count);
        var rows = _store.ApiClients.Load().Clients;
        Assert.Equal(2, rows.Count);
        var before = JsonOfRows();

        // 交互につなぐ：どちらも控えの中の自分のトークンで、窓を出さない
        foreach (var exe in new[] { first, second, first })
        {
            _owners.Exe = exe;
            using var again = await ChmonosClient.ConnectAsync(Manifest(), options).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("approved", again.ManifestState);
        }

        Assert.Equal(0, _approvals.Pending);
        Assert.Equal(tokens.Cast<string>(), ChmonosJson.List((Dictionary<string, object>)ChmonosJson.Parse(File.ReadAllText(tokenFile)), _baseUrl).Cast<string>());
        Assert.Equal(before, JsonOfRows());

        // 後のソフトが減らした manifest（聞かずに書かれる）を送っても、前のソフトの行は書き換わらない
        var fewer = new ChmonosManifest("作り物の道具") { Version = "0.1.0" };
        fewer.Scopes.Add("edit");
        _owners.Exe = second;
        using (var reduced = await ChmonosClient.ConnectAsync(fewer, options).WaitAsync(TimeSpan.FromSeconds(10)))
        {
            Assert.Equal("approved", reduced.ManifestState);
        }

        var after = _store.ApiClients.Load().Clients;
        var firstRow = after.Single(row => row.ExePath == first);
        Assert.Contains(ApiScopes.Watch, firstRow.Scopes);
        Assert.NotNull(firstRow.Menu);
        var secondRow = after.Single(row => row.ExePath == second);
        Assert.DoesNotContain(ApiScopes.Watch, secondRow.Scopes);
        Assert.Equal(0, _approvals.Pending);
    }

    [Fact]
    public async Task 控えの前の形_1つの文字列_も読み_取り消されたトークンは捨てて新しい物を足す()
    {
        var tokenFile = Path.Combine(_root, "sdk", "tokens.json");
        Directory.CreateDirectory(Path.GetDirectoryName(tokenFile)!);
        File.WriteAllText(tokenFile, ChmonosJson.Write(new Dictionary<string, object?> { [_baseUrl] = "fake-token-revoked" }));

        using var chmonos = await ConnectApprovedAsync(new ChmonosOptions { BaseUrl = _baseUrl, TokenFile = tokenFile });

        var tokens = ChmonosJson.List((Dictionary<string, object>)ChmonosJson.Parse(File.ReadAllText(tokenFile)), _baseUrl);
        var token = Assert.IsType<string>(Assert.Single(tokens));
        Assert.NotEqual("fake-token-revoked", token);
    }

    // 控えのこの保存先のトークン（1つだけのはず）
    private string SavedToken(string tokenFile)
        => Assert.IsType<string>(Assert.Single(ChmonosJson.List((Dictionary<string, object>)ChmonosJson.Parse(File.ReadAllText(tokenFile)), _baseUrl)));

    // 行の比べ（使った日時は要求のたびに書かれるので外す）
    private string JsonOfRows()
        => System.Text.Json.JsonSerializer.Serialize(_store.ApiClients.Load().Clients.Select(row => row with { LastUsedAt = null, LastPolledAt = null }).OrderBy(row => row.Id).ToList());

    [Fact]
    public async Task 許しの口が無い古いChmonosなら_chmonosTooOldで止まる()
    {
        // 本物の API でも、無い道は code の無い 404（古い Chmonos に許しの口が無い時と同じ形）
        using (var chmonos = await ConnectApprovedAsync(new ChmonosOptions { BaseUrl = _baseUrl, TokenFile = Path.Combine(_root, "sdk", "tokens.json") }))
        {
            var missing = await Assert.ThrowsAsync<ChmonosException>(() => chmonos.GetAsync("/v1/no-such-route"));
            Assert.Equal(404, missing.Status);
            Assert.Null(missing.Code);
        }

        // 古い Chmonos：どの道も code の無い 404。控えたトークンがあっても無くても chmonosTooOld
        await using var old = await StartStubAsync(context =>
        {
            context.Response.StatusCode = 404;
            return Task.CompletedTask;
        });
        var tokenFile = Path.Combine(_root, "sdk", "old.json");
        var first = await Assert.ThrowsAsync<ChmonosException>(() => ChmonosClient.ConnectAsync(Manifest(), new ChmonosOptions { BaseUrl = old.Url, TokenFile = tokenFile }));
        Assert.Equal("chmonosTooOld", first.Code);
        Assert.Contains("v" + ChmonosClient.SdkVersion, first.Message);

        File.WriteAllText(tokenFile, ChmonosJson.Write(new Dictionary<string, object?> { [old.Url] = "fake-token-0123456789" }));
        var again = await Assert.ThrowsAsync<ChmonosException>(() => ChmonosClient.ConnectAsync(Manifest(), new ChmonosOptions { BaseUrl = old.Url, TokenFile = tokenFile }));
        Assert.Equal("chmonosTooOld", again.Code);

        // v1.2.0 の形：トークンの合わない要求（トークンなしも）は道を選ぶ前に 401 unauthorized
        await using var v12 = await StartStubAsync(context =>
        {
            context.Response.StatusCode = 401;
            context.Response.ContentType = "application/problem+json";
            return context.Response.WriteAsync("{\"title\":\"unauthorized\",\"code\":\"unauthorized\"}");
        });
        var v12Tokens = Path.Combine(_root, "sdk", "v12.json");
        var fresh = await Assert.ThrowsAsync<ChmonosException>(() => ChmonosClient.ConnectAsync(Manifest(), new ChmonosOptions { BaseUrl = v12.Url, TokenFile = v12Tokens }));
        Assert.Equal("chmonosTooOld", fresh.Code);
        File.WriteAllText(v12Tokens, ChmonosJson.Write(new Dictionary<string, object?> { [v12.Url] = "fake-token-0123456789" }));
        var stale = await Assert.ThrowsAsync<ChmonosException>(() => ChmonosClient.ConnectAsync(Manifest(), new ChmonosOptions { BaseUrl = v12.Url, TokenFile = v12Tokens }));
        Assert.Equal("chmonosTooOld", stale.Code);
    }

    [Theory]
    [InlineData("requestBlocked", false)]
    [InlineData("clientTokenRequired", true)]
    public async Task 控えのトークンへの403は_古い形だけ捨て_止められた物は残して誤りで返す(string code, bool dropped)
    {
        // 止められた（requestBlocked）トークンは有効なので、捨てると許可が消える
        await using var stub = await StartStubAsync(context =>
        {
            context.Response.StatusCode = 403;
            context.Response.ContentType = "application/problem+json";
            return context.Response.WriteAsync("{\"title\":\"x\",\"code\":\"" + code + "\"}");
        });
        var tokenFile = Path.Combine(_root, "sdk", "forbidden-" + code + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(tokenFile)!);
        File.WriteAllText(tokenFile, ChmonosJson.Write(new Dictionary<string, object?> { [stub.Url] = "fake-token-0123456789" }));

        if (!dropped)
        {
            var error = await Assert.ThrowsAsync<ChmonosException>(() => ChmonosClient.ConnectAsync(Manifest(), new ChmonosOptions { BaseUrl = stub.Url, TokenFile = tokenFile }).WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal(code, error.Code);
        }
        else
        {
            // 捨てたあと求め直しの口も 403 を返すので、どのみち誤りになる。控えから消えた事だけ見る
            await Assert.ThrowsAsync<ChmonosException>(() => ChmonosClient.ConnectAsync(Manifest(), new ChmonosOptions { BaseUrl = stub.Url, TokenFile = tokenFile }).WaitAsync(TimeSpan.FromSeconds(10)));
        }

        var kept = File.ReadAllText(tokenFile).Contains("fake-token-0123456789");
        Assert.Equal(!dropped, kept);
    }

    [Fact]
    public async Task ページ送りで前と同じ続きの印が返ったら_誤りにして止める()
    {
        // 何を聞かれても、同じ続きの印を返す作り物の口（manifest の送り直しにも approved で答える）
        var asked = 0;
        await using var loop = await StartStubAsync(context =>
        {
            Interlocked.Increment(ref asked);
            context.Response.ContentType = "application/json";
            return context.Response.WriteAsync("{\"state\":\"approved\",\"items\":[1],\"nextCursor\":\"same\"}");
        });
        var tokenFile = Path.Combine(_root, "sdk", "loop.json");
        Directory.CreateDirectory(Path.GetDirectoryName(tokenFile)!);
        File.WriteAllText(tokenFile, ChmonosJson.Write(new Dictionary<string, object?> { [loop.Url] = "fake-token-0123456789" }));
        using var chmonos = await ChmonosClient.ConnectAsync(Manifest(), new ChmonosOptions { BaseUrl = loop.Url, TokenFile = tokenFile }).WaitAsync(TimeSpan.FromSeconds(10));

        var error = await Assert.ThrowsAsync<ChmonosException>(() => chmonos.FetchAllAsync("/v1/items").WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("cursorRepeated", error.Code);
        // 送り直し1回と、ページ2回だけ
        Assert.Equal(3, asked);
    }

    [Theory]
    [InlineData("http://example.invalid/v1/items")]
    [InlineData("//example.invalid/v1/items")]
    [InlineData("/\\example.invalid/v1/items")]
    [InlineData("v1/items")]
    public async Task 道に外のURLを渡すと_送らずに断る(string path)
    {
        using var chmonos = await ConnectApprovedAsync(new ChmonosOptions { BaseUrl = _baseUrl, TokenFile = Path.Combine(_root, "sdk", "tokens.json") });
        await Assert.ThrowsAsync<ArgumentException>(() => chmonos.GetAsync(path));
    }

    [Fact]
    public async Task 転送には従わず_転送先へトークンを送らない()
    {
        // 転送先：来た要求を数える
        var reached = 0;
        await using var target = await StartStubAsync(context =>
        {
            Interlocked.Increment(ref reached);
            context.Response.StatusCode = 200;
            return context.Response.WriteAsync("{\"state\":\"approved\"}");
        });
        // 転送元：何を聞かれても 302 で転送先へ
        await using var source = await StartStubAsync(context =>
        {
            context.Response.StatusCode = 302;
            context.Response.Headers.Location = target.Url + context.Request.Path;
            return Task.CompletedTask;
        });

        // 控えたトークンがあれば、初めの manifest の送り直しから Authorization が付く
        var tokenFile = Path.Combine(_root, "sdk", "redirect.json");
        Directory.CreateDirectory(Path.GetDirectoryName(tokenFile)!);
        File.WriteAllText(tokenFile, ChmonosJson.Write(new Dictionary<string, object?> { [source.Url] = "fake-token-0123456789" }));

        var error = await Assert.ThrowsAsync<ChmonosException>(() => ChmonosClient.ConnectAsync(Manifest(), new ChmonosOptions { BaseUrl = source.Url, TokenFile = tokenFile }));
        Assert.Equal(302, error.Status);
        Assert.Equal(0, reached);
    }

    [Fact]
    public async Task Chmonosを閉じて起動し直すと_札を探し直してつなぎ直し_押された項目を受けられる()
    {
        var runningDir = Path.Combine(_root, "running");
        var badge = WriteBadge(runningDir, _port);
        using var chmonos = await ConnectApprovedAsync(new ChmonosOptions { RunningDir = runningDir, TokenFile = Path.Combine(_root, "sdk", "tokens.json"), Log = Log });
        Assert.Equal(_root, chmonos.Store);
        var waits = new Waits();
        chmonos.Delay = waits.DelayAsync;

        using var stop = new CancellationTokenSource();
        var pressed = System.Threading.Channels.Channel.CreateUnbounded<ChmonosEvent>();
        var reconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = chmonos.RunAsync(e =>
        {
            pressed.Writer.TryWrite(e);
            return Task.FromResult("受けました");
        }, stop.Token, onReconnected: () =>
        {
            reconnected.TrySetResult();
            return Task.CompletedTask;
        });
        await WaitUntilAsync(() => _hub.IsResponding(Assert.Single(_state.Clients.All).Id));

        // 閉じる（札も消える）。つながらないので、まず3秒待つ
        await StopHostAsync();
        File.Delete(badge);
        Assert.Equal(TimeSpan.FromSeconds(3), await waits.NextAsync());

        // 探しても札が無いので、待ちを延ばして探し続ける（例外で終わらない）
        waits.Go();
        Assert.Equal(TimeSpan.FromSeconds(6), await waits.NextAsync());
        Assert.False(running.IsCompleted);

        // 起動し直す（ポートは選び直される）。札を読み直して新しいポートへつなぐ
        var hub = new PluginEventHub(() => DateTimeOffset.Now);
        await StartHostAsync(hub, 0);
        WriteBadge(runningDir, _port);
        waits.Go();
        await reconnected.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var clientId = Assert.Single(_state.Clients.All).Id;
        await WaitUntilAsync(() => hub.IsResponding(clientId));
        Assert.True((await hub.SendMenuAsync(clientId, "add-tag", PluginMenus.WhereItem, [Item])).Sent);
        var e = await pressed.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("add-tag", e.MenuId);

        stop.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal([TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6)], waits.All);
    }

    [Fact]
    public async Task 保存先を指定せずにつないでも_つなぎ直しは最初の保存先だけを待ち_別の保存先にはつながない()
    {
        var runningDir = Path.Combine(_root, "running");
        var badge = WriteBadge(runningDir, _port);
        using var chmonos = await ConnectApprovedAsync(new ChmonosOptions { RunningDir = runningDir, TokenFile = Path.Combine(_root, "sdk", "tokens.json"), Log = Log });
        var waits = new Waits();
        chmonos.Delay = waits.DelayAsync;

        using var stop = new CancellationTokenSource();
        var reconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = chmonos.RunAsync(_ => Task.FromResult("受けました"), stop.Token, onReconnected: () =>
        {
            reconnected.TrySetResult();
            return Task.CompletedTask;
        });
        await WaitUntilAsync(() => _hub.IsResponding(Assert.Single(_state.Clients.All).Id));

        // 保存先 A を閉じ、別の保存先 B の Chmonos だけを起動する（札だけが別の保存先を指す、動いている API）
        await StopHostAsync();
        File.Delete(badge);
        Assert.Equal(TimeSpan.FromSeconds(3), await waits.NextAsync());
        await StartHostAsync(new PluginEventHub(() => DateTimeOffset.Now), 0);
        var other = WriteBadge(runningDir, _port, Path.Combine(_root, "別の保存先"), "other.json");

        // B にはつながず（許しも求めない）、A を待ち続ける
        waits.Go();
        Assert.Equal(TimeSpan.FromSeconds(6), await waits.NextAsync());
        Assert.False(reconnected.Task.IsCompleted);
        Assert.Equal(0, _approvals.Pending);
        Assert.Equal(_root, chmonos.Store);
        lock (_log)
        {
            Assert.Contains(_log, line => line == _root + " の Chmonos を待っています。");
        }

        // A を起動し直すと A につなぐ（B の札は残したまま）
        var hub = new PluginEventHub(() => DateTimeOffset.Now);
        await StopHostAsync();
        await StartHostAsync(hub, 0);
        File.Delete(other);
        WriteBadge(runningDir, _port);
        WriteBadge(runningDir, 1, Path.Combine(_root, "別の保存先"), "other.json");
        waits.Go();
        await reconnected.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(_root, chmonos.Store);
        Assert.Equal(0, _approvals.Pending);

        stop.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task 起動し直しをresetで知ると_返せない結果は諦めて_待たずにつなぎ直して購読し直す()
    {
        var tokenFile = Path.Combine(_root, "sdk", "tokens.json");
        using var chmonos = await ConnectApprovedAsync(new ChmonosOptions { BaseUrl = _baseUrl, TokenFile = tokenFile, Log = Log });
        var waits = new Waits();
        chmonos.Delay = waits.DelayAsync;
        await chmonos.SubscribeAsync(new[] { PluginEventHub.ItemOpened });

        using var stop = new CancellationTokenSource();
        var pressed = System.Threading.Channels.Channel.CreateUnbounded<ChmonosEvent>();
        var others = System.Threading.Channels.Channel.CreateUnbounded<ChmonosEvent>();
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reconnected = 0;
        var count = 0;
        var running = chmonos.RunAsync(async e =>
        {
            pressed.Writer.TryWrite(e);
            // 1件目は、試験が Chmonos を起動し直すまで処理を終えない（結果を返す先が新しい Chmonos になる）
            return Interlocked.Increment(ref count) == 1 ? await release.Task : "受けました";
        }, stop.Token, onOther: e =>
        {
            others.Writer.TryWrite(e);
            return Task.CompletedTask;
        }, onReconnected: async () =>
        {
            Interlocked.Increment(ref reconnected);
            await chmonos.SubscribeAsync(new[] { PluginEventHub.ItemOpened });
        });

        var clientId = Assert.Single(_state.Clients.All).Id;
        await WaitUntilAsync(() => _hub.IsResponding(clientId));
        Assert.True((await _hub.SendMenuAsync(clientId, "add-tag", PluginMenus.WhereItem, [Item])).Sent);
        await pressed.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        // 処理の間に同じポートで起動し直す。次の問い合わせは古い epoch なので reset が返る
        var port = _port;
        await StopHostAsync();
        var hub = new PluginEventHub(() => DateTimeOffset.Now);
        await StartHostAsync(hub, port);
        release.SetResult("付けました");

        // 購読し直したので、新しい Chmonos の知らせが届く
        await WaitUntilAsync(() => hub.Watches(PluginEventHub.ItemOpened));
        hub.PublishItemOpened(Item);
        var opened = await others.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(PluginEventHub.ItemOpened, opened.Kind);

        // 新しい Chmonos で押された項目も受ける
        Assert.True((await hub.SendMenuAsync(clientId, "add-tag", PluginMenus.WhereItem, [Item])).Sent);
        Assert.Equal("add-tag", (await pressed.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10))).MenuId);

        stop.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, reconnected);
        // Chmonos は動いていたので待っていない
        Assert.Empty(waits.All);
        var token = SavedToken(tokenFile);
        lock (_log)
        {
            Assert.Contains(_log, line => line.Contains("諦めて"));
            Assert.DoesNotContain(_log, line => line.Contains(token));
        }
    }

    [Fact]
    public async Task つながらずに待っている間でも_止めるとすぐ抜ける()
    {
        using var chmonos = await ConnectApprovedAsync(new ChmonosOptions { BaseUrl = _baseUrl, TokenFile = Path.Combine(_root, "sdk", "tokens.json") });
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // 本物の長さで待つ（止めなければ抜けない）
        chmonos.Delay = (wait, cancellationToken) =>
        {
            waiting.TrySetResult();
            return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        };

        using var stop = new CancellationTokenSource();
        var reconnected = false;
        var running = chmonos.RunAsync(_ => Task.FromResult("受けました"), stop.Token, onReconnected: () =>
        {
            reconnected = true;
            return Task.CompletedTask;
        });
        await WaitUntilAsync(() => _hub.IsResponding(Assert.Single(_state.Clients.All).Id));

        await StopHostAsync();
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
        stop.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(reconnected);
    }

    [Fact]
    public async Task 溜まりすぎて捨てられた知らせの数を_onDroppedとLastDroppedで知る()
    {
        using var chmonos = await ConnectApprovedAsync(new ChmonosOptions { BaseUrl = _baseUrl, TokenFile = Path.Combine(_root, "sdk", "tokens.json") });
        await chmonos.SubscribeAsync(new[] { PluginEventHub.ItemOpened });
        await chmonos.PollEventsAsync(0);
        Assert.Equal(0, chmonos.LastDropped);

        // 列の上限（256件）を超えて溜める
        for (var i = 0; i < 300; i++) _hub.PublishItemOpened(Item);

        using var stop = new CancellationTokenSource();
        var dropped = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = chmonos.RunAsync(_ => Task.FromResult("受けました"), stop.Token, onDropped: count =>
        {
            dropped.TrySetResult(count);
            return Task.CompletedTask;
        });
        Assert.Equal(44, await dropped.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        stop.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(chmonos.LastReset);
    }

    [Fact]
    public async Task 止めたら_取ってきた残りの項目には手を付けず_始めた処理の結果は返す()
    {
        using var chmonos = await ConnectApprovedAsync(new ChmonosOptions { BaseUrl = _baseUrl, TokenFile = Path.Combine(_root, "sdk", "tokens.json") });
        await chmonos.PollEventsAsync(0);
        var clientId = Assert.Single(_state.Clients.All).Id;
        // 2つ押されてから取りに行く（1回の問い合わせで2つ届く）
        Assert.True((await _hub.SendMenuAsync(clientId, "add-tag", PluginMenus.WhereItem, [Item])).Sent);
        Assert.True((await _hub.SendMenuAsync(clientId, "add-tag", PluginMenus.WhereItem, [Item])).Sent);

        using var stop = new CancellationTokenSource();
        var handled = 0;
        var running = chmonos.RunAsync(_ =>
        {
            // 1つ目の処理の中で止める
            Interlocked.Increment(ref handled);
            stop.Cancel();
            return Task.FromResult("受けました");
        }, stop.Token);
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, handled);
    }

    [Fact]
    public async Task 結果を返す時に通信が切れても_一緒に受け取った残りの押しは_つなぎ直した後に1回ずつ処理する()
    {
        using var chmonos = await ConnectApprovedAsync(new ChmonosOptions { BaseUrl = _baseUrl, TokenFile = Path.Combine(_root, "sdk", "tokens.json") });
        var waits = new Waits();
        chmonos.Delay = waits.DelayAsync;
        await chmonos.PollEventsAsync(0);
        var clientId = Assert.Single(_state.Clients.All).Id;
        var sent = new List<long>();
        for (var i = 0; i < 3; i++)
        {
            sent.Add((await _hub.SendMenuAsync(clientId, "add-tag", PluginMenus.WhereItem, [Item])).Seq);
        }

        using var stop = new CancellationTokenSource();
        var handled = new List<long>();
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = chmonos.RunAsync(async e =>
        {
            handled.Add(e.Seq);
            if (handled.Count == 1)
            {
                // 1件目の処理の間に API だけが止まる（Chmonos は同じ起動のまま。設定で API を止めて始め直した時と同じ）
                await StopHostAsync();
            }

            if (handled.Count == 3)
            {
                all.TrySetResult();
            }

            return "受けました";
        }, stop.Token);

        await waits.NextAsync();
        await StartHostAsync(_hub, _port);
        waits.Go();
        await all.Task.WaitAsync(TimeSpan.FromSeconds(10));
        stop.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(sent, handled);
    }

    [Fact]
    public async Task 項目の処理が空の文を返したら_終わりましたで返す()
    {
        using var chmonos = await ConnectApprovedAsync(new ChmonosOptions { BaseUrl = _baseUrl, TokenFile = Path.Combine(_root, "sdk", "tokens.json") });
        var results = new TaskCompletionSource<PluginMenuResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _hub.MenuResult += result => results.TrySetResult(result);
        using var stop = new CancellationTokenSource();
        var running = chmonos.RunAsync(_ => Task.FromResult(""), stop.Token);
        var clientId = Assert.Single(_state.Clients.All).Id;
        await WaitUntilAsync(() => _hub.IsResponding(clientId));

        Assert.True((await _hub.SendMenuAsync(clientId, "add-tag", PluginMenus.WhereItem, [Item])).Sent);
        var got = await results.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(got.Ok);
        Assert.Equal("終わりました", got.Message);

        stop.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task 利用者の処理が通信と関係ない誤りを投げたら_つなぎ直さずにそのまま外へ出す()
    {
        using var chmonos = await ConnectApprovedAsync(new ChmonosOptions { BaseUrl = _baseUrl, TokenFile = Path.Combine(_root, "sdk", "tokens.json") });
        var waits = new Waits();
        chmonos.Delay = waits.DelayAsync;
        await chmonos.SubscribeAsync(new[] { PluginEventHub.ItemOpened });

        using var stop = new CancellationTokenSource();
        var running = chmonos.RunAsync(_ => Task.FromResult("受けました"), stop.Token,
            onOther: _ => throw new IOException("作り物のファイルの誤り"));
        await WaitUntilAsync(() => _hub.IsResponding(Assert.Single(_state.Clients.All).Id));

        _hub.PublishItemOpened(Item);
        var error = await Assert.ThrowsAsync<IOException>(() => running.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("作り物のファイルの誤り", error.Message);
        Assert.Empty(waits.All);
    }

    private void Log(string line)
    {
        lock (_log)
        {
            _log.Add(line);
        }
    }

    private async Task<ChmonosClient> ConnectApprovedAsync(ChmonosOptions options)
    {
        var connecting = ChmonosClient.ConnectAsync(Manifest(), options);
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, [ApiScopes.Edit, ApiScopes.Watch]));
        return await connecting.WaitAsync(TimeSpan.FromSeconds(10));
    }

    // 動いている Chmonos の札。プロセスは試験のプロセス自身（生きていて始まった時刻が合う）にして、ポートだけ作り物の API に向ける
    private string WriteBadge(string dir, int port, string? storeRoot = null, string file = "test.json")
    {
        Directory.CreateDirectory(dir);
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var path = Path.Combine(dir, file);
        File.WriteAllText(path, ChmonosJson.Write(new Dictionary<string, object?>
        {
            ["processId"] = (long)me.Id,
            ["startedAt"] = me.StartTime.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            ["storeRoot"] = storeRoot ?? _root,
            ["port"] = (long)port,
            ["version"] = "0.0.0",
        }));
        return path;
    }

    // 決まった答えだけを返す作り物の口（127.0.0.1 の空いたポート）
    private static async Task<Stub> StartStubAsync(RequestDelegate handle)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.Run(handle);
        await app.StartAsync();
        return new Stub(app, app.Urls.Single().Replace("localhost", "127.0.0.1").TrimEnd('/'));
    }

    private sealed class Stub(WebApplication app, string url) : IAsyncDisposable
    {
        public string Url { get; } = url;

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private static ChmonosManifest Manifest()
    {
        var manifest = new ChmonosManifest("作り物の道具") { Version = "0.1.0" };
        manifest.Scopes.Add("edit");
        manifest.Scopes.Add("watch");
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
        public volatile string? Exe = @"C:\作り物\道具\Tool.exe";

        public string? ExePathOf(int serverPort, int clientPort) => Exe;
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

    /// <summary>作り物の待ち：待つ長さを控え、試験が Go するまで（または止めるまで）返さない。</summary>
    private sealed class Waits
    {
        private readonly System.Threading.Channels.Channel<TimeSpan> _asked = System.Threading.Channels.Channel.CreateUnbounded<TimeSpan>();
        private readonly SemaphoreSlim _go = new(0);

        public List<TimeSpan> All { get; } = [];

        public async Task DelayAsync(TimeSpan wait, CancellationToken cancellationToken)
        {
            lock (All)
            {
                All.Add(wait);
            }

            _asked.Writer.TryWrite(wait);
            await _go.WaitAsync(cancellationToken);
        }

        public async Task<TimeSpan> NextAsync() => await _asked.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        public void Go() => _go.Release();
    }

    private sealed class Asked(ApiClientRequestInfo info)
    {
        public ApiClientRequestInfo Info { get; } = info;

        public TaskCompletionSource<ApiClientDecision> Decision { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Answer(ApiClientDecision decision) => Decision.SetResult(decision);
    }
}

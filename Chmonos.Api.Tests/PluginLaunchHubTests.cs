using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// オンデマンド起動の列の側（docs/spec/plugin-launch.md）：終わる知らせ（bye）の後は応答していない・起動の前に古い出来事を捨てて dropped に数える・
/// 起動待ちは最初に取りに来た時に積む・時間を過ぎたら捨てる・待つ間の2つ目の押しは断る・取り消し。時計は差し替え、プロセスは起動しない。名前・ID は作り物
/// </summary>
public sealed class PluginLaunchHubTests : IAsyncLifetime
{
    private const string LegacyToken = "test-token-launch-hub-0123456789";
    private const string ToolToken = "tool-token-launch-hub-0123456789";
    private const string Item = "9600401";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private readonly PluginEventHub _hub;
    private WebApplication? _app;
    private HttpClient _client = null!;
    private DateTimeOffset _now = new(2026, 11, 30, 9, 0, 0, TimeSpan.FromHours(9));

    public PluginLaunchHubTests() => _hub = new PluginEventHub(() => _now);

    private static PluginMenuSpot Spot => PluginMenuSpot.Items(PluginMenus.WhereItem, [Item]);

    public async Task InitializeAsync()
    {
        var store = new DataStore(new AppPaths(_root));
        JsonStore.Write(store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true });
        await store.Items.SaveAsync(new ItemRecord { Id = Item, Booth = new BoothBlock { Name = "作り物の上着" } });
        JsonStore.Write(store.Paths.ApiClientsFile, new ApiClientList
        {
            Clients =
            [
                new ApiClientRecord
                {
                    Id = "tool", Name = "作り物の道具", ExePath = @"C:\作り物\Tool.exe", TokenHash = ApiClientBook.HashOf(ToolToken), GrantedAt = _now,
                    Menu = [new PluginMenuItemRecord { Id = "preview", Label = "確認", Where = [PluginMenus.WhereItem], Needs = ["itemId"] }],
                },
            ],
        });

        var writes = new ApiWriteHooks((_, _) => Task.FromResult<Core.Commands.CommandResult>(new Core.Commands.CommandResult.Done()));
        (_app, _, _) = await ApiHost.BuildAsync(new ApiHostOptions(
            _root, 0, LegacyToken, [], Clock: () => _now, Watch: false, Store: store, Writes: writes, Plugins: _hub));
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{new Uri(_app.Urls.Single()).Port}") };
        await WaitUntilAsync(() => _hub.MenusFor(Spot).Count == 1);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    [Fact]
    public async Task 終わると知らせた後は_待っている問い合わせが残っても応答していない_次に取りに来たら応答中()
    {
        await PollAsync(0);
        Assert.True(_hub.IsResponding("tool"));

        var waiting = GetAsync("/v1/plugin/events?after=0&wait=2");
        await WaitUntilAsync(() => _hub.PollStateOf("tool").Waiting);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Post, PluginEndpoints.ByePath)).StatusCode);

        Assert.False(_hub.IsResponding("tool"));
        Assert.False((await _hub.SendMenuAsync("tool", "preview", Spot)).Sent);

        // 残っていた問い合わせが返っても（最後に取りに来た時刻が今になっても）応答していないまま
        (await waiting).Dispose();
        Assert.False(_hub.IsResponding("tool"));

        await PollAsync(0);
        Assert.True(_hub.IsResponding("tool"));
    }

    [Fact]
    public async Task 終わると知らせたら_残っている長い待ちは待ちの終わりを待たずに空で返る()
    {
        await PollAsync(0);
        var waiting = GetAsync("/v1/plugin/events?after=0&wait=30");
        await WaitUntilAsync(() => _hub.PollStateOf("tool").Waiting);
        var started = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Post, PluginEndpoints.ByePath)).StatusCode);

        // 待ちは 30 秒。起こさなければ 10 秒では返らない
        using var response = await waiting.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(5));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(_hub.IsResponding("tool"));
    }

    [Fact]
    public async Task 起動の前に古い出来事を捨てると_次の取りに来で_dropped_に数え_待たずに返り続けない()
    {
        await PollAsync(0);
        Assert.True((await _hub.SendMenuAsync("tool", "preview", Spot)).Sent);
        Assert.True((await _hub.SendMenuAsync("tool", "preview", Spot)).Sent);

        Assert.Equal(2, _hub.DropQueued("tool"));

        var answer = await PollAsync(0);
        Assert.Empty(answer.GetProperty("events").EnumerateArray());
        Assert.Equal(2, answer.GetProperty("dropped").GetInt64());
        Assert.Equal(2, answer.GetProperty("last").GetInt64());

        // 受けた last で聞き直せば、もう dropped は立たない（立ち続けると、待つ問い合わせが待たずに返り続ける）
        Assert.Equal(0, (await PollAsync(2)).GetProperty("dropped").GetInt64());
    }

    /// <summary>
    /// 起動の直前の捨てる所は、起動待ちをまだ積んでいない時だけ捨てる（review-2026-12-04 の残りの3か所の5）。
    /// 持った後・捨てる前にソフトが取りに来ると、起動待ちの押しが列に積まれているので、それごと捨てない
    /// </summary>
    [Fact]
    public async Task 起動の直前に捨てるのは_起動待ちをまだ積んでいない時だけ()
    {
        // 持っていなければ（起動しない）捨てない
        await PollAsync(0);
        Assert.True((await _hub.SendMenuAsync("tool", "preview", Spot)).Sent);
        _hub.ProcessEnded("tool");
        Assert.Equal(0, _hub.DropQueuedForLaunch("tool"));

        // 持っている間は捨てる
        var held = await _hub.HoldForLaunchAsync("tool", "preview", Spot);
        Assert.True(held.Held);
        Assert.Equal(1, _hub.DropQueuedForLaunch("tool"));

        // 持った後にソフトが取りに来て積んだら、捨てない（積んだ押しが残る）
        _hub.CancelLaunch("tool");
        Assert.True((await _hub.HoldForLaunchAsync("tool", "preview", Spot)).Held);
        var answer = await PollAsync(1);
        Assert.Single(answer.GetProperty("events").EnumerateArray());
        Assert.Equal(0, _hub.DropQueuedForLaunch("tool"));
    }

    [Fact]
    public async Task 起動待ちは最初に取りに来た時に積み_通番を知らせる_待つ間の2つ目の押しは断る()
    {
        var held = await _hub.HoldForLaunchAsync("tool", "preview", Spot);
        Assert.True(held.Held);
        Assert.True(_hub.IsLaunchWaiting("tool"));

        var second = await _hub.HoldForLaunchAsync("tool", "preview", Spot);
        Assert.False(second.Held);
        Assert.Equal(PluginMenuBlock.LaunchWaiting, second.Reason.Block);
        Assert.False(held.Delivered.IsCompleted);

        var answer = await PollAsync(0);
        var menu = Assert.Single(answer.GetProperty("events").EnumerateArray());
        Assert.Equal("menu", menu.GetProperty("kind").GetString());
        Assert.Equal(Item, menu.GetProperty("menu").GetProperty("items")[0].GetProperty("itemId").GetString());
        Assert.Equal(menu.GetProperty("seq").GetInt64(), await held.Delivered.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(_hub.IsLaunchWaiting("tool"));

        // 積んだ押しは、ふつうに押した物と同じく結果を受けられる
        var result = await SendAsync(HttpMethod.Post, $"/v1/plugin/events/{menu.GetProperty("seq").GetInt64()}/result", $$"""{"ok":true,"message":"開きました","epoch":"{{_hub.Epoch}}"}""");
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
    }

    [Fact]
    public async Task 起動待ちは時間を過ぎたら捨て_後から取りに来ても積まない_次の押しは持てる()
    {
        var held = await _hub.HoldForLaunchAsync("tool", "preview", Spot);
        _now += PluginEventHub.LaunchWait + TimeSpan.FromSeconds(1);

        Assert.False(_hub.IsLaunchWaiting("tool"));
        var again = await _hub.HoldForLaunchAsync("tool", "preview", Spot);
        Assert.True(again.Held);
        Assert.Null(await held.Delivered.WaitAsync(TimeSpan.FromSeconds(5)));

        _now += PluginEventHub.LaunchWait + TimeSpan.FromSeconds(1);
        Assert.Empty((await PollAsync(0)).GetProperty("events").EnumerateArray());
        Assert.Null(await again.Delivered.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task 時間を過ぎた起動待ちの取り消しも_まだ積んでいないのでtrue()
    {
        var held = await _hub.HoldForLaunchAsync("tool", "preview", Spot);
        _now += PluginEventHub.LaunchWait + TimeSpan.FromSeconds(1);

        Assert.True(_hub.CancelLaunch("tool"));
        Assert.Null(await held.Delivered.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(_hub.CancelLaunch("tool"));
    }

    [Fact]
    public async Task 起動待ちを取り消すと積まない()
    {
        var held = await _hub.HoldForLaunchAsync("tool", "preview", Spot);

        Assert.True(_hub.CancelLaunch("tool"));
        Assert.False(_hub.CancelLaunch("tool"));

        Assert.Null(await held.Delivered.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Empty((await PollAsync(0)).GetProperty("events").EnumerateArray());
    }

    [Fact]
    public async Task 起動待ちは_起動の前から待っている問い合わせには渡さない()
    {
        var waiting = GetAsync("/v1/plugin/events?after=0&wait=1");
        await WaitUntilAsync(() => _hub.PollStateOf("tool").Waiting);
        var held = await _hub.HoldForLaunchAsync("tool", "preview", Spot);

        using (var old = await waiting)
        {
            using var document = JsonDocument.Parse(await old.Content.ReadAsStringAsync());
            Assert.Empty(document.RootElement.GetProperty("events").EnumerateArray());
        }

        Assert.False(held.Delivered.IsCompleted);
        Assert.Single((await PollAsync(0)).GetProperty("events").EnumerateArray());
    }

    [Fact]
    public void 起動の確かめは_起動を許していない行では起動できない()
        => Assert.Equal(PluginLaunchCheck.Unavailable, _hub.VerifyLaunch("tool").Check);

    private Task<HttpResponseMessage> GetAsync(string path) => SendAsync(HttpMethod.Get, path);

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ToolToken);
        if (body is not null)
        {
            request.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        }

        return _client.SendAsync(request);
    }

    /// <summary>待たずに1回取りに来る。</summary>
    private async Task<JsonElement> PollAsync(long after)
    {
        using var response = await GetAsync($"/v1/plugin/events?after={after}&wait=0");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static async Task WaitUntilAsync(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            await Task.Delay(25);
        }

        Assert.True(done());
    }
}

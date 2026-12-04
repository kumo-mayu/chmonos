using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Controls;
using Chmonos.Api;
using Chmonos.App.Services;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>
/// 外のソフトのオンデマンド起動の画面の側（docs/spec/plugin-launch.md）：押して起動し取りに来たら渡す・起動しない時・閉じた直後・
/// 二重起動・帯の文・灰色にしない。起動は作り物（実際のプロセスを起動しない）、exe は一時ファイル、待つ時間は作り物の時計。名前は作り物
/// </summary>
public sealed class ApiPluginLaunchTests
{
    private const string Token = "plugin-launch-token-0123456789";
    private const string Name = "作り物_道具";

    private sealed class FakeProcess : IPluginProcess
    {
        private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool HasExited => _exited.Task.IsCompleted;

        public Task Exited => _exited.Task;

        public void Exit() => _exited.TrySetResult();

        public int Disposed { get; private set; }

        public void Dispose() => Disposed++;
    }

    private sealed class FakeLauncher : IPluginLauncher
    {
        public List<PluginLaunchTarget> Started { get; } = [];

        public List<FakeProcess> Processes { get; } = [];

        public bool Fail { get; set; }

        public IPluginProcess Start(PluginLaunchTarget target)
        {
            if (Fail)
            {
                throw new System.ComponentModel.Win32Exception(2);
            }

            Started.Add(target);
            var process = new FakeProcess();
            Processes.Add(process);
            return process;
        }
    }

    private sealed record Setup(TestApp App, MainViewModel Main, HttpClient Client, FakeLauncher Launcher, ManualTime Time, string ExePath)
    {
        public PluginMenuService Menus => App.Services.PluginMenus;

        public string[] Ids => [Main.Search.ListItems[0].Item.Id];

        public PluginMenuSoftware Software => Assert.Single(Menus.Build(PluginMenus.WhereItem, Ids));

        public Task PressAsync() => Menus.PressAsync(Software, Software.Items[0], PluginMenus.WhereItem, Ids);

        public async Task<JsonElement> PollAsync()
            => JsonDocument.Parse(await Client.GetStringAsync("/v1/plugin/events?after=0&wait=0")).RootElement;

        public async Task WatchAsync()
        {
            await Menus.LaunchWatch!;
            await App.SettleAsync();
        }
    }

    private static int FreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static Task Run(Func<Setup, Task> body, bool canLaunch = true) => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("9600801", "作り物の商品1"));

        // 起動の口と時計は、帯の係を作る前（アプリを始める前）に差し込む
        var launcher = new FakeLauncher();
        var time = new ManualTime();
        app.Services.PluginLauncher = launcher;
        app.Services.PluginLaunchTime = time;
        if (canLaunch)
        {
            app.Services.PluginEvents.CanLaunch = () => true;
        }

        // 起動する exe は一時ファイル（中身の指紋を控えに書く）
        var exePath = Path.Combine(app.Services.Paths.Root, "作り物の道具.exe");
        File.WriteAllBytes(exePath, Encoding.UTF8.GetBytes("作り物の実行ファイル"));
        var bytes = File.ReadAllBytes(exePath);
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Clients =
            [
                new ApiClientRecord
                {
                    Id = "tool", Name = Name, ExePath = exePath,
                    TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Token))).ToLowerInvariant(),
                    Menu = [new PluginMenuItemRecord { Id = "send", Label = "送る", Where = ["item"], Needs = ["name"] }],
                    Launch = new ApiClientLaunchRecord
                    {
                        ExePath = exePath, Args = ["--from", "作り物 の 引数"],
                        ExeSha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), ExeSize = bytes.Length,
                    },
                },
            ],
        });

        var main = await app.StartAsync();
        await app.SettleAsync();
        var port = FreePort();
        JsonStore.Write(app.Services.Paths.ApiSettingsFile, new ApiSettings { Enabled = true, Port = port });
        await app.Services.Api.ApplyAsync();
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        try
        {
            await app.SettleAsync();
            await body(new Setup(app, main, client, launcher, time, exePath));
        }
        finally
        {
            await app.Services.Api.StopAsync();
        }
    });

    [Fact]
    public Task 起動を許したソフトは応答していなくても灰色にせず_押すと起動し_取りに来たら渡して結果で帯を替える() => Run(async setup =>
    {
        var menus = setup.Menus;
        var root = PluginMenuItems.Root(menus, menus.Build(PluginMenus.WhereItem, setup.Ids), PluginMenus.WhereItem, setup.Ids)!;
        Assert.True(root.IsEnabled);
        var leaf = (MenuItem)((MenuItem)root.Items[0]!).Items[0]!;
        Assert.True(leaf.IsEnabled);
        Assert.Equal("押すと作り物_道具を起動します。", leaf.ToolTip);

        await setup.PressAsync();
        var target = Assert.Single(setup.Launcher.Started);
        Assert.Equal(setup.ExePath, target.ExePath);
        Assert.Equal(["--from", "作り物 の 引数"], target.Args);
        Assert.Equal(Path.GetDirectoryName(setup.ExePath), target.WorkingDirectory);
        Assert.Equal("作り物_道具を起動しています…", menus.NoticeText);
        Assert.False(menus.NoticeFailed);

        var polled = await setup.PollAsync();
        var events = polled.GetProperty("events");
        var menu = Assert.Single(events.EnumerateArray());
        Assert.Equal("menu", menu.GetProperty("kind").GetString());
        await setup.WatchAsync();
        Assert.Equal("作り物_道具に送りました。", menus.NoticeText);

        var seq = menu.GetProperty("seq").GetInt64();
        var posted = await setup.Client.PostAsync(
            $"/v1/plugin/events/{seq}/result", new StringContent(JsonSerializer.Serialize(new { ok = true, message = "開きました", epoch = polled.GetProperty("epoch").GetString() }), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        await setup.App.SettleAsync();
        Assert.Equal("作り物_道具：開きました", menus.NoticeText);

        // 応答している間は起動せずに送る
        await setup.PressAsync();
        Assert.Single(setup.Launcher.Started);
        Assert.Equal("作り物_道具に送りました。", menus.NoticeText);
    });

    [Fact]
    public Task 起動して30秒取りに来なければ捨てて応答が無いと言い_後から来ても渡さない() => Run(async setup =>
    {
        await setup.PressAsync();
        setup.Time.Advance(PluginEventHub.LaunchWait);
        await setup.WatchAsync();
        Assert.Equal("作り物_道具を起動しましたが、応答がありません。", setup.Menus.NoticeText);
        Assert.True(setup.Menus.NoticeFailed);
        Assert.False(setup.App.Services.PluginEvents.IsLaunchWaiting("tool"));
        Assert.Empty((await setup.PollAsync()).GetProperty("events").EnumerateArray());
    });

    [Fact]
    public Task 取りに来る前に終わったらすぐ捨てて言い_次の押しはまた起動する() => Run(async setup =>
    {
        await setup.PressAsync();
        setup.Launcher.Processes[0].Exit();
        await setup.WatchAsync();
        Assert.Equal("作り物_道具は起動しましたが、すぐに終わりました。", setup.Menus.NoticeText);
        Assert.False(setup.App.Services.PluginEvents.IsLaunchWaiting("tool"));

        await setup.PressAsync();
        Assert.Equal(2, setup.Launcher.Started.Count);
    });

    [Fact]
    public Task 起動できなければ捨てて言う() => Run(async setup =>
    {
        setup.Launcher.Fail = true;
        await setup.PressAsync();
        Assert.Equal("作り物_道具を起動できませんでした。", setup.Menus.NoticeText);
        Assert.True(setup.Menus.NoticeFailed);
        Assert.False(setup.App.Services.PluginEvents.IsLaunchWaiting("tool"));
    });

    [Fact]
    public Task 起動待ちの間の押しは待っていると言い_起動したプロセスが生きていて応答しなければ二重に起動しない() => Run(async setup =>
    {
        await setup.PressAsync();
        await setup.PressAsync();
        Assert.Single(setup.Launcher.Started);
        Assert.Equal("作り物_道具の起動を待っています。", setup.Menus.NoticeText);

        setup.Time.Advance(PluginEventHub.LaunchWait);
        await setup.WatchAsync();
        await setup.PressAsync();
        Assert.Single(setup.Launcher.Started);
        Assert.Equal("作り物_道具が応答していません。", setup.Menus.NoticeText);
    });

    [Fact]
    public Task 起動したプロセスが閉じた直後の押しは_60秒を待たずに起動する() => Run(async setup =>
    {
        await setup.PressAsync();
        await setup.PollAsync();
        await setup.WatchAsync();
        Assert.True(setup.App.Services.PluginEvents.IsResponding("tool"));

        setup.Launcher.Processes[0].Exit();
        await Task.Delay(50);
        await setup.App.SettleAsync();
        Assert.False(setup.App.Services.PluginEvents.IsResponding("tool"));

        // 控えから外した時に Process を手放す（review-2026-12-04 の残りの3か所の7）
        Assert.Equal(1, setup.Launcher.Processes[0].Disposed);

        await setup.PressAsync();
        Assert.Equal(2, setup.Launcher.Started.Count);
        Assert.Equal("作り物_道具を起動しています…", setup.Menus.NoticeText);
    });

    [Fact]
    public Task 起動を外したソフトは灰色のまま起動せず_応答していないと言う() => Run(async setup =>
    {
        Assert.True(setup.Software.Launches);

        var settings = new SettingsViewModel(setup.App.Services, setup.Main);
        settings.ApiClients.Single().RemoveLaunchCommand.Execute(null);
        await setup.App.SettleAsync();
        settings.OnLeaving();

        var software = setup.Software;
        Assert.False(software.Launches);
        Assert.False(software.Reason.IsOk);
        await setup.PressAsync();
        Assert.Empty(setup.Launcher.Started);
        Assert.Equal("作り物_道具が応答していません。", setup.Menus.NoticeText);
    });

    [Fact]
    public Task 確かめている間に起動を外されたら_前の実行ファイルで起動せず_起動待ちを捨てて応答していないと言う() => Run(async setup =>
    {
        // 確かめ（exe を読む所）に待ちを差し込み、その間に設定で起動を外す
        var inside = new SemaphoreSlim(0);
        var release = new SemaphoreSlim(0);
        setup.App.Services.PluginEvents.LaunchFingerprintOf = path =>
        {
            var print = PluginLaunches.FingerprintOf(path);
            inside.Release();
            release.Wait();
            return print;
        };

        var press = setup.PressAsync();
        await inside.WaitAsync();

        var settings = new SettingsViewModel(setup.App.Services, setup.Main);
        settings.ApiClients.Single().RemoveLaunchCommand.Execute(null);
        await setup.App.SettleAsync();
        settings.OnLeaving();

        release.Release();
        await press;

        Assert.Empty(setup.Launcher.Started);
        Assert.False(setup.App.Services.PluginEvents.IsLaunchWaiting("tool"));
        Assert.Equal("作り物_道具が応答していません。", setup.Menus.NoticeText);
        Assert.True(setup.Menus.NoticeFailed);
    });

    /// <summary>起動しないと決まった押しでは、列に残る出来事を捨てない（review-2026-12-04 の残りの3か所の5。前は持つ前に捨てていた）。</summary>
    [Fact]
    public Task 確かめている間に起動を外されて起動しなかった時は_列に残る出来事を捨てない() => Run(async setup =>
    {
        // ソフトが取りに来ていた間に押した出来事を列に残し、ソフトが終わった（応答していない）
        var hub = setup.App.Services.PluginEvents;
        await setup.PollAsync();
        Assert.True((await hub.SendMenuAsync("tool", "send", PluginMenuSpot.Items(PluginMenus.WhereItem, setup.Ids))).Sent);
        hub.ProcessEnded("tool");

        var inside = new SemaphoreSlim(0);
        var release = new SemaphoreSlim(0);
        hub.LaunchFingerprintOf = path =>
        {
            var print = PluginLaunches.FingerprintOf(path);
            inside.Release();
            release.Wait();
            return print;
        };

        var press = setup.PressAsync();
        await inside.WaitAsync();
        var settings = new SettingsViewModel(setup.App.Services, setup.Main);
        settings.ApiClients.Single().RemoveLaunchCommand.Execute(null);
        await setup.App.SettleAsync();
        settings.OnLeaving();
        release.Release();
        await press;

        Assert.Empty(setup.Launcher.Started);
        var polled = await setup.PollAsync();
        Assert.Single(polled.GetProperty("events").EnumerateArray());
        Assert.Equal(0, polled.GetProperty("dropped").GetInt64());
    });

    [Fact]
    public void 起動の照らし直しは_行が無い_起動を外した_exeと引数と指紋のどれかが違う時に合わない()
    {
        var launch = new ApiClientLaunchRecord { ExePath = @"C:\作り物\道具.exe", Args = ["--a", "b"], ExeSha256 = "ab12", ExeSize = 10 };
        var row = new ApiClientRecord { Id = "tool", Name = Name, Launch = launch };
        var target = new PluginLaunchTarget(launch.ExePath, ["--a", "b"], @"C:\作り物", new PluginExeFingerprint("AB12", 10));

        Assert.True(PluginLaunches.Matches(row, target));
        Assert.False(PluginLaunches.Matches(null, target));
        Assert.False(PluginLaunches.Matches(row with { LaunchRemoved = true }, target));
        Assert.False(PluginLaunches.Matches(row with { Launch = launch with { ExePath = @"C:\作り物\別.exe" } }, target));
        Assert.False(PluginLaunches.Matches(row with { Launch = launch with { Args = ["--a"] } }, target));
        Assert.False(PluginLaunches.Matches(row with { Launch = launch with { ExeSha256 = "cd34" } }, target));
        Assert.False(PluginLaunches.Matches(row with { Launch = launch with { ExeSize = 11 } }, target));
        Assert.False(PluginLaunches.Matches(row, target with { Fingerprint = null }));
    }

    [Fact]
    public Task 起動できない状況では灰色で起動しない() => Run(async setup =>
    {
        var menus = setup.Menus;
        var software = setup.Software;
        Assert.False(software.Reason.IsOk);
        Assert.False(software.Launches);

        await setup.PressAsync();
        Assert.Empty(setup.Launcher.Started);
        Assert.Equal("作り物_道具が応答していません。", menus.NoticeText);
    }, canLaunch: false);

    [Fact]
    public Task 実行ファイルが無い時と変わった時は起動せずに言う() => Run(async setup =>
    {
        File.WriteAllBytes(setup.ExePath, Encoding.UTF8.GetBytes("更新した作り物の実行ファイル"));
        await setup.PressAsync();
        Assert.Equal("作り物_道具の実行ファイルが許可した時と変わっています。一度自分で起動してください。", setup.Menus.NoticeText);

        File.Delete(setup.ExePath);
        await setup.PressAsync();
        Assert.Equal("作り物_道具の実行ファイルが見つかりません。", setup.Menus.NoticeText);
        Assert.Empty(setup.Launcher.Started);
        Assert.False(setup.App.Services.PluginEvents.IsLaunchWaiting("tool"));
    });

    [Fact]
    public Task 人の押し以外の出来事では起動しない() => Run(async setup =>
    {
        setup.App.Services.PluginEvents.PublishItemOpened(setup.Ids[0]);
        setup.App.Services.PluginEvents.PublishSelection("search", setup.Ids);
        await setup.App.SettleAsync();
        Assert.Empty(setup.Launcher.Started);
    });

    [Fact]
    public void 管理者で動いている時と窓が無い時は起動しない()
    {
        Assert.False(PluginMenuService.MayLaunch(elevated: true, windowShown: true));
        Assert.False(PluginMenuService.MayLaunch(elevated: false, windowShown: false));
        Assert.True(PluginMenuService.MayLaunch(elevated: false, windowShown: true));
    }

    [Fact]
    public void 本物の起動はシェルを通さず引数を1つずつ渡し_Chmonosの環境変数を渡さない()
    {
        const string Probe = "CHMONOS_LAUNCH_PROBE_TOKEN";
        Environment.SetEnvironmentVariable(Probe, Token);
        try
        {
            var info = ProcessPluginLauncher.StartInfoOf(new PluginLaunchTarget(@"C:\作り物\道具.exe", ["--a", "空白 のある 引数", "\"引用\""], @"C:\作り物"));
            Assert.False(info.UseShellExecute);
            Assert.Equal(string.Empty, info.Arguments);
            Assert.Equal(["--a", "空白 のある 引数", "\"引用\""], info.ArgumentList);
            Assert.Equal(@"C:\作り物", info.WorkingDirectory);
            Assert.DoesNotContain(info.Environment.Keys, name => name.StartsWith("CHMONOS_", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(info.Environment.Values, value => value == Token);
        }
        finally
        {
            Environment.SetEnvironmentVariable(Probe, null);
        }
    }
}

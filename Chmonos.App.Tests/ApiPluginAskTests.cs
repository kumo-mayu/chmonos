using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chmonos.Api;
using Chmonos.App.Services;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Chmonos.Query;

namespace Chmonos.App.Tests;

/// <summary>
/// 押した時に聞く窓の画面の側（docs/spec/plugin-menu-ask.md）：窓で聞いて OK の時だけ答えを添えて送る・キャンセルは送らず帯も変えない・
/// 候補1つは窓を出さない・動いていなければ聞いてから起動し起動待ちに答えが載る・送れない時は聞かない・窓の入力の確かめ。
/// 窓は作り物の聞き手（出さない）、起動は作り物。名前・ID は作り物
/// </summary>
public sealed class ApiPluginAskTests
{
    private const string Token = "plugin-ask-token-0123456789";
    private const string Name = "作り物_道具";
    private const string TwoPackages = "9600821";
    private const string OnePackage = "9600822";

    private sealed class FakeProcess : IPluginProcess
    {
        public bool HasExited => false;

        public Task Exited { get; } = new TaskCompletionSource().Task;

        public void Dispose()
        {
        }
    }

    private sealed class FakeLauncher : IPluginLauncher
    {
        public List<PluginLaunchTarget> Started { get; } = [];

        public IPluginProcess Start(PluginLaunchTarget target)
        {
            Started.Add(target);
            return new FakeProcess();
        }
    }

    /// <summary>窓の代わり：見せられた中身を控え、<see cref="Answer"/> で答える（null ならキャンセル）。</summary>
    private sealed class FakeAsker
    {
        public List<PluginAskDialogViewModel> Shown { get; } = [];

        public Func<PluginAskDialogViewModel, bool> Answer { get; set; } = _ => false;

        public bool Ask(PluginAskDialogViewModel model)
        {
            Shown.Add(model);
            return Answer(model);
        }
    }

    private sealed record Setup(TestApp App, HttpClient Client, FakeLauncher Launcher, FakeAsker Asker)
    {
        public PluginMenuService Menus => App.Services.PluginMenus;

        public Task PressAsync(string itemId)
        {
            var software = Assert.Single(Menus.Build(PluginMenus.WhereItem, [itemId]));
            return Menus.PressAsync(software, software.Items[0], PluginMenus.WhereItem, [itemId]);
        }

        public async Task<JsonElement> EventsAsync()
            => JsonDocument.Parse(await Client.GetStringAsync("/v1/plugin/events?after=0&wait=0")).RootElement.GetProperty("events");
    }

    private static int FreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static readonly PluginMenuAskRecord[] PackageAndMemo =
    [
        new() { Id = "pkg", Type = PluginMenuAsks.UnityPackage },
        new() { Id = "memo", Type = PluginMenuAsks.Text, Label = "メモ" },
    ];

    private static Task Run(Func<Setup, Task> body, PluginMenuAskRecord[]? asks = null, bool launch = false) => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item(TwoPackages, "作り物の上着") with
        {
            Local = new LocalBlock
            {
                LocalFiles =
                [
                    new LocalFileRecord { Hash = new string('A', 64), Paths = [@"D:\作り物\coat-a.unitypackage"], SizeBytes = 10 },
                    new LocalFileRecord { Hash = new string('B', 64), Paths = [@"D:\作り物\coat-b.unitypackage"], SizeBytes = 10 },
                ],
            },
        });
        await app.AddItemAsync(Make.Item(OnePackage, "作り物の帽子") with
        {
            Local = new LocalBlock { LocalFiles = [new LocalFileRecord { Hash = new string('C', 64), Paths = [@"D:\作り物\hat.unitypackage"], SizeBytes = 10 }] },
        });

        // 聞き手と起動の口は、帯の係を作る前（アプリを始める前）に差し込む
        var launcher = new FakeLauncher();
        var asker = new FakeAsker();
        app.Services.PluginLauncher = launcher;
        app.Services.PluginAsker = asker.Ask;
        ApiClientLaunchRecord? launchRecord = null;
        if (launch)
        {
            app.Services.PluginEvents.CanLaunch = () => true;
            var exePath = Path.Combine(app.Services.Paths.Root, "作り物の道具.exe");
            File.WriteAllBytes(exePath, Encoding.UTF8.GetBytes("作り物の実行ファイル"));
            var bytes = File.ReadAllBytes(exePath);
            launchRecord = new ApiClientLaunchRecord
            {
                ExePath = exePath, Args = [], ExeSha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), ExeSize = bytes.Length,
            };
        }

        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Clients =
            [
                new ApiClientRecord
                {
                    Id = "tool", Name = Name, ExePath = launchRecord?.ExePath,
                    TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Token))).ToLowerInvariant(),
                    Menu = [new PluginMenuItemRecord { Id = "fit", Label = "試着", Where = ["item"], Needs = ["name"], Ask = asks ?? PackageAndMemo }],
                    Launch = launchRecord,
                },
            ],
        });

        await app.StartAsync();
        await app.SettleAsync();
        var port = FreePort();
        JsonStore.Write(app.Services.Paths.ApiSettingsFile, new ApiSettings { Enabled = true, Port = port });
        await app.Services.Api.ApplyAsync();
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        try
        {
            await app.SettleAsync();
            await body(new Setup(app, client, launcher, asker));
        }
        finally
        {
            await app.Services.Api.StopAsync();
        }
    });

    /// <summary>窓で2つ目の unitypackage を選び、メモを打って OK。</summary>
    private static bool PickSecond(PluginAskDialogViewModel model)
    {
        var list = Assert.IsType<PluginAskListField>(model.Fields[0]);
        Assert.False(model.CanOk);
        list.Selected = list.Options.Single(option => option.Label == "coat-b.unitypackage");
        ((PluginAskTextField)model.Fields[1]).Text = "試す";
        Assert.True(model.CanOk);
        return true;
    }

    [Fact]
    public Task 押すと窓で聞き_OKなら答えを添えて送る() => Run(async setup =>
    {
        await setup.EventsAsync();
        setup.Asker.Answer = PickSecond;

        await setup.PressAsync(TwoPackages);

        var model = Assert.Single(setup.Asker.Shown);
        Assert.Equal("作り物_道具：試着", model.Title);
        Assert.Equal("unitypackage", model.Fields[0].Label);
        Assert.Equal("作り物_道具に送りました。", setup.Menus.NoticeText);
        var answers = Assert.Single((await setup.EventsAsync()).EnumerateArray()).GetProperty("menu").GetProperty("answers");
        Assert.Equal("coat-b.unitypackage", answers.GetProperty("pkg").GetProperty("entry").GetString());
        Assert.Equal("試す", answers.GetProperty("memo").GetString());
    });

    [Fact]
    public Task キャンセルなら送らず_帯も変えない() => Run(async setup =>
    {
        await setup.EventsAsync();

        await setup.PressAsync(TwoPackages);

        Assert.Single(setup.Asker.Shown);
        Assert.False(setup.Menus.HasNotice);
        Assert.Empty((await setup.EventsAsync()).EnumerateArray());
    });

    [Fact]
    public Task 候補が1つでほかに聞く物が無ければ_窓を出さずに送る() => Run(
        async setup =>
        {
            await setup.EventsAsync();

            await setup.PressAsync(OnePackage);

            Assert.Empty(setup.Asker.Shown);
            var answers = Assert.Single((await setup.EventsAsync()).EnumerateArray()).GetProperty("menu").GetProperty("answers");
            Assert.Equal("hat.unitypackage", answers.GetProperty("pkg").GetProperty("entry").GetString());
        },
        [new() { Id = "pkg", Type = PluginMenuAsks.UnityPackage }]);

    [Fact]
    public Task 動いていなければ聞いてから起動し_起動待ちに答えが載る() => Run(
        async setup =>
        {
            setup.Asker.Answer = model =>
            {
                // 聞いている間はまだ起動しない（キャンセルなら起動しない）
                Assert.Empty(setup.Launcher.Started);
                return PickSecond(model);
            };

            await setup.PressAsync(TwoPackages);

            Assert.Single(setup.Launcher.Started);
            var answers = Assert.Single((await setup.EventsAsync()).EnumerateArray()).GetProperty("menu").GetProperty("answers");
            Assert.Equal("試す", answers.GetProperty("memo").GetString());
        },
        launch: true);

    [Fact]
    public Task 動いていなくてキャンセルなら起動しない() => Run(
        async setup =>
        {
            await setup.PressAsync(TwoPackages);

            Assert.Single(setup.Asker.Shown);
            Assert.Empty(setup.Launcher.Started);
            Assert.False(setup.App.Services.PluginEvents.IsLaunchWaiting("tool"));
        },
        launch: true);

    [Fact]
    public Task 応答も起動もできなければ_聞かずに理由を言う() => Run(async setup =>
    {
        // 一度も取りに来ていない・起動を許していない
        var software = Assert.Single(setup.Menus.Build(PluginMenus.WhereItem, [TwoPackages]));
        await setup.Menus.PressAsync(software, software.Items[0], PluginMenus.WhereItem, [TwoPackages]);

        Assert.Empty(setup.Asker.Shown);
        Assert.Equal("作り物_道具が応答していません。", setup.Menus.NoticeText);
    });

    private static PluginAskDialogViewModel Model(params PluginMenuAskRef[] asks)
        => new("作り物_道具", "試着", new PluginAskPlan(asks.Select(ask => new PluginAskQuestion(ask, [])).ToList(), new Dictionary<string, string> { ["auto"] = "鍵" }));

    [Fact]
    public void 数は範囲と整数を確かめ_打ち始めてから合わない時だけ言う()
    {
        var model = Model(new PluginMenuAskRef("n", PluginMenuAsks.Number, "数", Min: 1, Max: 10, Integer: true));
        var field = (PluginAskNumberField)model.Fields[0];

        Assert.False(model.CanOk);
        Assert.False(field.HasError);
        Assert.Equal("1〜10", field.RangeText);

        field.Text = "2.5";
        Assert.False(model.CanOk);
        Assert.Equal("1〜10の整数を入力してください。", field.ErrorText);

        field.Text = "11";
        Assert.False(model.CanOk);

        field.Text = "3";
        Assert.True(model.CanOk);
        Assert.False(field.HasError);
        Assert.Equal(new Dictionary<string, string> { ["auto"] = "鍵", ["n"] = "3" }, model.Picks());
    }

    [Fact]
    public void 文字と選択肢は既定の値で始まり_選択肢は選ぶまでOKを押せない()
    {
        using var text = JsonDocument.Parse("\"はじめ\"");
        using var choice = JsonDocument.Parse("\"座り\"");
        var withDefaults = Model(
            new PluginMenuAskRef("t", PluginMenuAsks.Text, "名前", MaxLength: 5, Default: text.RootElement.Clone()),
            new PluginMenuAskRef("c", PluginMenuAsks.Choice, "ポーズ", Default: choice.RootElement.Clone(), Options: ["立ち", "座り"]));
        Assert.True(withDefaults.CanOk);
        Assert.Equal("座り", withDefaults.Picks()["c"]);

        var noDefault = Model(new PluginMenuAskRef("c", PluginMenuAsks.Choice, "ポーズ", Options: ["立ち", "座り"]));
        Assert.False(noDefault.CanOk);
        Assert.Equal("すべての項目に答えると押せます。", noDefault.CommitHint);
        ((PluginAskChoiceField)noDefault.Fields[0]).Selected = "立ち";
        Assert.Equal(string.Empty, noDefault.CommitHint);
        Assert.True(noDefault.CanOk);

        // 貼り付けた改行は入れられない
        var textField = (PluginAskTextField)withDefaults.Fields[0];
        textField.Text = "a\nb";
        Assert.False(withDefaults.CanOk);
    }
}

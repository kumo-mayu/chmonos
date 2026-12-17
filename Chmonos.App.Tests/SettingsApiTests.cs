using System.IO;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>
/// 設定の「API」の節（外から使う API の設定。docs/spec/local-api.md・2026-10-12）。書くのは api-settings.json だけで、api.json は読むだけ。
/// </summary>
public sealed class SettingsApiTests
{
    private static ApiSettings Saved(TestApp app) => JsonStore.Read<ApiSettings>(app.Services.Paths.ApiSettingsFile) ?? new ApiSettings();

    [Fact]
    public Task 開発者向けは既定で畳み_開けば開いたまま() => TestApp.Run(async app =>
    {
        SettingsViewModel.ResetSectionsForTest();
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);

        // ポート・トークンなどは自作のツールからつなぐ人だけが触るので畳んでおく（ユーザ判断 2026-12-11）
        Assert.False(settings.ApiDeveloperOpen);

        settings.ApiDeveloperOpen = true;
        Assert.True(new SettingsViewModel(app.Services, main).ApiDeveloperOpen);
        SettingsViewModel.ResetSectionsForTest();
    });

    [Theory]
    [InlineData(80, 1024)]
    [InlineData(70000, 65535)]
    [InlineData(40000, 40000)]
    public Task ポートは_使える範囲に丸めてAPIの設定へ保存する(int typed, int saved) => TestApp.Run(async app =>
    {
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);

        settings.ApiPort = typed;
        await app.SettleAsync();

        Assert.Equal(saved, settings.ApiPort);
        Assert.Equal(saved, Saved(app).Port);
        Assert.Equal(typed == saved ? string.Empty : $"APIのポートに入れられるのは 1024〜65535です。{saved}にしました。", settings.Notes[nameof(SettingsViewModel.ApiPort)]);
    });

    [Fact]
    public Task 許可するオリジンは_ブラウザが送る形にそろえて追加し_削除できる() => TestApp.Run(async app =>
    {
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);

        settings.NewApiOrigin = " http://LocalHost:5173/ ";
        settings.AddApiOriginCommand.Execute(null);
        await app.SettleAsync();
        Assert.Equal(["http://localhost:5173"], settings.ApiOrigins.Select(row => row.Origin));
        Assert.Equal(["http://localhost:5173"], Saved(app).AllowedOrigins);
        Assert.Equal(string.Empty, settings.NewApiOrigin);

        settings.NewApiOrigin = "http://localhost:5173";
        settings.AddApiOriginCommand.Execute(null);
        Assert.Equal("既にあります。", settings.ApiOriginNotice);

        // 打ち直すと、前の知らせは消える
        settings.NewApiOrigin = "http://localhost:5173/page?x=1";
        Assert.Equal(string.Empty, settings.ApiOriginNotice);
        settings.AddApiOriginCommand.Execute(null);
        Assert.Equal("http://localhost:5173 の形で入力してください。", settings.ApiOriginNotice);

        settings.ApiOrigins.Single().RemoveCommand.Execute(null);
        await app.SettleAsync();
        Assert.Empty(settings.ApiOrigins);
        Assert.Empty(Saved(app).AllowedOrigins);
    });

    [Theory]
    [InlineData("http://localhost:5173", "http://localhost:5173")]
    [InlineData("https://example.test", "https://example.test")]
    [InlineData("http://127.0.0.1:8080/", "http://127.0.0.1:8080")]
    [InlineData("localhost:5173", null)]
    [InlineData("ftp://localhost", null)]
    [InlineData("http://localhost:5173/app", null)]
    [InlineData("http://user@localhost:5173", null)]
    [InlineData("", null)]
    public void オリジンの形を読む(string text, string? expected) => Assert.Equal(expected, SettingsViewModel.NormalizeOrigin(text));

    [Fact]
    public Task 手で書いた設定と_画面が触っていない項目を消さない() => TestApp.Run(async app =>
    {
        // 手で書いたファイル（許可するページが null の、欠けた配列）
        await File.WriteAllTextAsync(app.Services.Paths.ApiSettingsFile, """{ "port": 41000, "allowedOrigins": null }""");
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        Assert.Equal(41000, settings.ApiPort);
        Assert.Empty(settings.ApiOrigins);

        settings.NewApiOrigin = "http://localhost:3000";
        settings.AddApiOriginCommand.Execute(null);
        await app.SettleAsync();

        Assert.Equal(41000, Saved(app).Port);
        Assert.Equal(["http://localhost:3000"], Saved(app).AllowedOrigins);
    });

    [Fact]
    public Task APIは既定でオフで_止まっていると言う() => TestApp.Run(async app =>
    {
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);

        Assert.False(settings.ApiEnabled);
        Assert.Equal("止まっています。", settings.ApiStatusText);
    });

    /// <summary>空いているポート（試験どうしでぶつからないよう、OS に選ばせる）。</summary>
    private static int FreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>
    /// API はアプリと同じプロセスで動く（docs/history/headless-core-2026-10-13.md 段2）。オンにしたらすぐ待ち受け、
    /// 外の道具が読む api.json にこのプロセスの番号とポートを書く。オフにしたらすぐ止め、api.json を「止まった」にする（ユーザ判断 2026-10-13）
    /// </summary>
    [Fact]
    public Task オンにするとすぐ待ち受けて答え_オフにするとすぐ止まる() => TestApp.Run(async app =>
    {
        var port = FreePort();
        JsonStore.Write(app.Services.Paths.ApiSettingsFile, new ApiSettings { Port = port });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        try
        {
            settings.ApiEnabled = true;
            await UiThread.Until(() => app.Services.Api.State == Services.ApiRunState.Running, "API が待ち受ける");

            Assert.Equal($"ポート {port} で動いています。", settings.ApiStatusText);
            var endpoint = JsonStore.Read<ApiEndpointRecord>(app.Services.Paths.ApiFile)!;
            Assert.Equal((port, (int?)Environment.ProcessId), (endpoint.Port, endpoint.ProcessId));
            using (var http = new System.Net.Http.HttpClient())
            {
                var health = await http.GetAsync($"http://127.0.0.1:{port}/v1/health");
                Assert.Equal(System.Net.HttpStatusCode.OK, health.StatusCode);
            }

            settings.ApiEnabled = false;
            await UiThread.Until(() => app.Services.Api.State == Services.ApiRunState.Stopped, "API が止まる");

            Assert.Equal("止まっています。", settings.ApiStatusText);
            Assert.Null(JsonStore.Read<ApiEndpointRecord>(app.Services.Paths.ApiFile)!.ProcessId);
            Assert.False(Saved(app).Enabled);
        }
        finally
        {
            await app.Services.Api.StopAsync();
            settings.OnLeaving();
        }
    });

    [Fact]
    public Task ポートがほかに使われていれば_待ち受けられないと言い_変えれば待ち受ける() => TestApp.Run(async app =>
    {
        // 待ち受けられなかったことはログに残す（アプリの動き）。この試験はそれをわざと起こす
        app.AllowLoggedFailures = true;
        var busy = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        busy.Start();
        var taken = ((System.Net.IPEndPoint)busy.LocalEndpoint).Port;
        JsonStore.Write(app.Services.Paths.ApiSettingsFile, new ApiSettings { Port = taken });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        try
        {
            settings.ApiEnabled = true;
            await UiThread.Until(() => app.Services.Api.State == Services.ApiRunState.Failed, "待ち受けられない");
            Assert.Equal(
                $"ポート {taken} で待ち受けられませんでした。ほかのアプリが使っているときは、ポートを変えてください。",
                settings.ApiStatusText);

            // ポートを変えたら、その場で待ち受け直す（起動し直さなくてよい）
            var free = FreePort();
            settings.ApiPort = free;
            await UiThread.Until(() => app.Services.Api.State == Services.ApiRunState.Running, "変えたポートで待ち受ける");
            Assert.Equal($"ポート {free} で動いています。", settings.ApiStatusText);
        }
        finally
        {
            busy.Stop();
            await app.Services.Api.StopAsync();
            settings.OnLeaving();
        }
    });

    /// <summary>
    /// 起動したときに待ち受けられず、後で設定の画面を開いてポートを変えた場合（2026-11-13 に実機で見つけた形。plan 48）。
    /// 上の試験は画面でオンにして失敗させるので、この道を通っていなかった
    /// </summary>
    [Fact]
    public Task 起動のときに待ち受けられなくても_設定の画面でポートを変えれば待ち受け直す() => TestApp.Run(async app =>
    {
        app.AllowLoggedFailures = true;
        var busy = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        busy.Start();
        var taken = ((System.Net.IPEndPoint)busy.LocalEndpoint).Port;
        JsonStore.Write(app.Services.Paths.ApiSettingsFile, new ApiSettings { Enabled = true, Port = taken });
        var main = await app.StartAsync();
        SettingsViewModel? settings = null;
        try
        {
            // 起動したときと同じく、画面を開く前に設定どおりに始めようとする
            await app.Services.Api.ApplyAsync();
            Assert.Equal(Services.ApiRunState.Failed, app.Services.Api.State);

            settings = new SettingsViewModel(app.Services, main);
            Assert.Equal(
                $"ポート {taken} で待ち受けられませんでした。ほかのアプリが使っているときは、ポートを変えてください。",
                settings.ApiStatusText);

            var free = FreePort();
            settings.ApiPort = free;
            await UiThread.Until(() => app.Services.Api.State == Services.ApiRunState.Running, "変えたポートで待ち受ける");
            Assert.Equal($"ポート {free} で動いています。", settings.ApiStatusText);
        }
        finally
        {
            busy.Stop();
            await app.Services.Api.StopAsync();
            settings?.OnLeaving();
        }
    });

    [Fact]
    public Task 画面を出さない起動の自動の取り込みは_APIの設定へ保存し_ほかの欄は残す() => TestApp.Run(async app =>
    {
        JsonStore.Write(app.Services.Paths.ApiSettingsFile, new ApiSettings { Port = 40001, AllowedOrigins = ["http://localhost:5173"] });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        Assert.False(settings.ApiImportOnHeadlessLaunch);

        settings.ApiImportOnHeadlessLaunch = true;
        await app.SettleAsync();

        var saved = Saved(app);
        Assert.True(saved.ImportOnHeadlessLaunch);
        Assert.Equal(40001, saved.Port);
        Assert.Equal(["http://localhost:5173"], saved.AllowedOrigins);
        Assert.True(new SettingsViewModel(app.Services, main).ApiImportOnHeadlessLaunch);
    });

    [Fact]
    public Task トークンを作り直すと_止まっていればトークンだけ変わり_動いていれば新しいトークンで待ち受け直す() => TestApp.Run(async app =>
    {
        var port = FreePort();
        JsonStore.Write(app.Services.Paths.ApiSettingsFile, new ApiSettings { Port = port });
        JsonStore.Write(app.Services.Paths.ApiFile, new ApiEndpointRecord { Port = port, Token = "old-token" });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        try
        {
            await settings.RenewApiTokenAsync();
            var renewed = JsonStore.Read<ApiEndpointRecord>(app.Services.Paths.ApiFile)!;
            Assert.NotEqual("old-token", renewed.Token);
            Assert.Null(renewed.ProcessId);
            Assert.Equal(Services.ApiRunState.Stopped, app.Services.Api.State);
            Assert.Equal("トークンを作り直しました。ツールには、保存先のapi.jsonから読み直させてください。", settings.ApiTokenNotice);

            settings.ApiEnabled = true;
            await UiThread.Until(() => app.Services.Api.State == Services.ApiRunState.Running, "API が待ち受ける");
            var before = JsonStore.Read<ApiEndpointRecord>(app.Services.Paths.ApiFile)!.Token;

            await settings.RenewApiTokenAsync();
            Assert.Equal(Services.ApiRunState.Running, app.Services.Api.State);
            var after = JsonStore.Read<ApiEndpointRecord>(app.Services.Paths.ApiFile)!.Token;
            Assert.NotEqual(before, after);

            using var http = new System.Net.Http.HttpClient();
            async Task<System.Net.HttpStatusCode> ItemsWith(string token)
            {
                using var request = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, $"http://127.0.0.1:{port}/v1/items?limit=1");
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                return (await http.SendAsync(request)).StatusCode;
            }

            Assert.Equal(System.Net.HttpStatusCode.Unauthorized, await ItemsWith(before!));
            Assert.Equal(System.Net.HttpStatusCode.OK, await ItemsWith(after!));
        }
        finally
        {
            await app.Services.Api.StopAsync();
            settings.OnLeaving();
        }
    });

    [Fact]
    public Task ほかのアプリからの変更を許すは_APIの設定へ保存し_ほかの欄は残す() => TestApp.Run(async app =>
    {
        JsonStore.Write(app.Services.Paths.ApiSettingsFile, new ApiSettings { Port = 40002, AllowedOrigins = ["http://localhost:5173"] });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        Assert.False(settings.ApiAllowWrites);

        settings.ApiAllowWrites = true;
        await app.SettleAsync();

        var saved = Saved(app);
        Assert.True(saved.AllowWrites);
        Assert.Equal(40002, saved.Port);
        Assert.Equal(["http://localhost:5173"], saved.AllowedOrigins);
        Assert.False(saved.Enabled);
        settings.OnLeaving();
    });

    private static ApiClientRecord FakeClient(string id, string name, params string[] scopes) => new()
    {
        Id = id,
        Name = name,
        ExePath = @"C:\作り物\" + name + ".exe",
        Scopes = scopes,
        TokenHash = new string('0', 63) + id[^1],
        GrantedAt = new DateTimeOffset(2026, 11, 11, 9, 0, 0, TimeSpan.FromHours(9)),
    };

    [Fact]
    public Task つないでいるソフトは_権限のチェックで書き換え_ほかのソフトとほかの欄は残す() => TestApp.Run(async app =>
    {
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [FakeClient("a1", "作り物の道具", ApiScopes.Edit), FakeClient("b2", "別の作り物", ApiScopes.Unity)],
        });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);

        Assert.True(settings.HasApiClients);
        var row = settings.ApiClients.First();
        Assert.Equal("作り物の道具", row.Name);
        Assert.Equal("まだ使っていません", row.LastUsedText);

        // 並びはいつも全部の種類。持っている物だけにチェック
        Assert.Equal(ApiScopes.Writes, row.Scopes.Select(choice => choice.Scope));
        Assert.Equal(ApiScopes.Watches, row.Watches.Select(choice => choice.Scope));
        Assert.Equal([ApiScopes.Edit], row.Scopes.Where(choice => choice.IsChecked).Select(choice => choice.Scope));

        row.Scopes.Single(choice => choice.Scope == ApiScopes.Organize).IsChecked = true;
        row.Scopes.Single(choice => choice.Scope == ApiScopes.Edit).IsChecked = false;
        await app.SettleAsync();

        var saved = app.Services.Store.ApiClients.Load().Clients;
        Assert.Equal([ApiScopes.Organize], saved.Single(client => client.Id == "a1").Scopes);
        Assert.Equal([ApiScopes.Unity], saved.Single(client => client.Id == "b2").Scopes);
        Assert.Equal(new string('0', 63) + "1", saved.Single(client => client.Id == "a1").TokenHash);
        settings.OnLeaving();
    });

    [Fact]
    public Task すべて許可とすべて外すは_その組だけを1回で書き_ほかの組とほかのソフトは残す() => TestApp.Run(async app =>
    {
        // 変更する操作と知らせる操作は別の組（ユーザ判断 2026-11-18）。片方を許すつもりで、もう片方まで動かさない
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [FakeClient("a1", "作り物の道具", ApiScopes.Edit, ApiScopes.Watch), FakeClient("b2", "別の作り物", ApiScopes.Unity)],
        });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        var row = settings.ApiClients.First();

        row.AllowAllScopesCommand.Execute(null);
        await app.SettleAsync();
        var saved = app.Services.Store.ApiClients.Load().Clients;
        Assert.Equal([.. ApiScopes.Writes, ApiScopes.Watch], saved.Single(client => client.Id == "a1").Scopes);
        Assert.Equal([ApiScopes.Unity], saved.Single(client => client.Id == "b2").Scopes);

        row = settings.ApiClients.First();
        row.ClearAllScopesCommand.Execute(null);
        await app.SettleAsync();
        Assert.Equal([ApiScopes.Watch], app.Services.Store.ApiClients.Load().Clients.Single(client => client.Id == "a1").Scopes);

        row = settings.ApiClients.First();
        row.Watches.Single().IsChecked = false;
        await app.SettleAsync();
        Assert.Empty(app.Services.Store.ApiClients.Load().Clients.Single(client => client.Id == "a1").Scopes);
        settings.OnLeaving();
    });

    [Fact]
    public Task 手で権限をnullにしたソフトも_チェックで書き換えて保存する() => TestApp.Run(async app =>
    {
        // 手で直した api-clients.json の "scopes": null は空として受ける（CLAUDE.md「欠けた配列は空」）。
        // 書き換えは client.Scopes を ?. なしで読むので、読むときの EmptyForNull（JsonStore）が外れると黙って保存されなくなる
        // （Codex の点検 2026-11-13 の件11。コードだけを読むと起きるように見えた）
        // 書き出しは null の欄を省くので、手で書いた形を文字のまま置く
        File.WriteAllText(app.Services.Paths.ApiClientsFile, """
            { "clients": [ { "id": "a1", "name": "作り物の道具", "exePath": "C:\\作り物\\道具.exe", "scopes": null,
              "tokenHash": "0000000000000000000000000000000000000000000000000000000000000001", "grantedAt": "2026-11-11T09:00:00+09:00" } ] }
            """);
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);

        settings.ApiClients.Single().Scopes.Single(choice => choice.Scope == ApiScopes.Organize).IsChecked = true;
        await app.SettleAsync();

        Assert.Equal([ApiScopes.Organize], app.Services.Store.ApiClients.Load().Clients.Single().Scopes);
        settings.OnLeaving();
    });

    /// <summary>作り物の宣言：押せる項目1つと、子を2つ持つ親（plan 44 の②）。</summary>
    private static IReadOnlyList<PluginMenuItemRecord> FakeMenu() =>
    [
        new PluginMenuItemRecord { Id = "open", Label = "開く_1", Where = ["item"], Needs = ["files"] },
        new PluginMenuItemRecord
        {
            Id = "parent", Label = "作り物の親",
            Children =
            [
                new PluginMenuItemRecord { Id = "c1", Label = "子1", Where = ["item", "selection"], Needs = ["name", "tags"] },
                new PluginMenuItemRecord { Id = "c2", Label = "子2", Where = ["selection"] },
            ],
        },
    ];

    [Fact]
    public Task 許したメニューの項目は_押せる項目ごとに窓と同じ形で並べ_既定は畳み_作り直しても開いたまま() => TestApp.Run(async app =>
    {
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [FakeClient("a1", "作り物の道具") with { Menu = FakeMenu() }, FakeClient("b2", "別の作り物")],
        });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);

        var menu = settings.ApiClients.First().Menu;
        Assert.True(menu.IsVisible);
        Assert.False(menu.IsExpanded);
        Assert.Equal("メニューの項目（3）", menu.Title);

        // 子を持つ親は行にしない。下の段は「親 ▸ 子」、商品ID はいつも渡すので書く。「_」はそのまま（TextBlock に置く）
        Assert.Equal(
            [
                ("開く_1", "表示する場所：商品の右クリック　渡す情報：商品ID・ファイルの場所"),
                ("作り物の親 ▸ 子1", "表示する場所：商品の右クリック・複数選択のバー　渡す情報：商品ID・名前・タグ"),
                ("作り物の親 ▸ 子2", "表示する場所：複数選択のバー　渡す情報：商品ID"),
            ],
            menu.Lines.Select(line => (line.Label, line.Detail)));
        Assert.False(menu.IsPending);
        Assert.Equal(string.Empty, menu.PendingText);

        // 宣言の無いソフトは何も出さない
        Assert.False(settings.ApiClients.Last().Menu.IsVisible);

        // 使った日時を書いて行を作り直しても、開いたまま
        menu.IsExpanded = true;
        await app.Services.Store.ApiClients.UpdateAsync(list => list with
        {
            Clients = list.Clients.Select(client => client with { LastUsedAt = DateTimeOffset.Now }).ToList(),
        });
        settings.LoadApiClients();
        Assert.NotSame(menu, settings.ApiClients.First().Menu);
        Assert.True(settings.ApiClients.First().Menu.IsExpanded);
        Assert.False(settings.ApiClients.Last().Menu.IsExpanded);

        // 画面を開き直したら畳む
        settings.OnLeaving();
        var reopened = new SettingsViewModel(app.Services, main);
        Assert.False(reopened.ApiClients.First().Menu.IsExpanded);
        reopened.OnLeaving();
    });

    [Fact]
    public Task 控えの合わない宣言は_許した項目として並べない() => TestApp.Run(async app =>
    {
        // 手で書き換えた控え（知らない出す場所）。メニューに出ないので、設定でも見せない
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [FakeClient("a1", "作り物の道具") with { Menu = [new PluginMenuItemRecord { Id = "x", Label = "作り物", Where = ["notification"] }] }],
        });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);

        Assert.False(settings.ApiClients.Single().Menu.IsVisible);
        settings.OnLeaving();
    });

    [Fact]
    public Task メニューから外すと_項目だけを控えから消し_トークンと権限は残す() => TestApp.Run(async app =>
    {
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [FakeClient("a1", "作り物の道具", ApiScopes.Edit) with { Menu = FakeMenu() }, FakeClient("b2", "別の作り物") with { Menu = FakeMenu() }],
        });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        settings.ApiClients.First().Menu.IsExpanded = true;

        settings.ApiClients.First().Menu.RemoveCommand.Execute(null);
        await app.SettleAsync();

        var saved = app.Services.Store.ApiClients.Load().Clients;
        var removed = saved.Single(client => client.Id == "a1");
        Assert.Null(removed.Menu);
        Assert.Equal([ApiScopes.Edit], removed.Scopes);
        Assert.Equal(new string('0', 63) + "1", removed.TokenHash);
        Assert.Equal(2, saved.Single(client => client.Id == "b2").Menu!.Count);
        Assert.False(settings.ApiClients.First().Menu.IsVisible);
        Assert.True(settings.ApiClients.Last().Menu.IsVisible);
        settings.OnLeaving();
    });

    [Fact]
    public Task 起動を外すボタンは_起動を許したソフトにだけ出し_押すと印を付けて控えは残す() => TestApp.Run(async app =>
    {
        var launch = new ApiClientLaunchRecord { ExePath = @"C:\作り物\作り物の道具.exe", Args = ["--serve"], ExeSha256 = new string('a', 64), ExeSize = 10 };
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Clients =
            [
                FakeClient("a1", "作り物の道具", ApiScopes.Edit) with { Launch = launch },
                FakeClient("b2", "起動を許していない物"),
                FakeClient("c3", "ブラウザのページ") with { ExePath = null, Origin = "http://localhost:5173", Launch = launch },
                FakeClient("d4", "もう1つの起動する物") with { Launch = launch },
            ],
        });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        Assert.Equal([true, false, false, true], settings.ApiClients.Select(row => row.CanRemoveLaunch));

        settings.ApiClients.First().RemoveLaunchCommand.Execute(null);
        await app.SettleAsync();

        var saved = app.Services.Store.ApiClients.Load().Clients;
        var removed = saved.Single(client => client.Id == "a1");
        Assert.True(removed.LaunchRemoved);
        Assert.Equal(launch.ExePath, removed.Launch!.ExePath);
        Assert.Equal(launch.Args, removed.Launch.Args);
        Assert.Equal(launch.ExeSha256, removed.Launch.ExeSha256);
        Assert.Equal([ApiScopes.Edit], removed.Scopes);
        Assert.False(saved.Single(client => client.Id == "d4").LaunchRemoved);
        Assert.Equal([false, false, false, true], settings.ApiClients.Select(row => row.CanRemoveLaunch));
        settings.OnLeaving();
    });

    [Fact]
    public Task つないでいるソフトの取り消しは_確かめてから控えから消す() => TestApp.Run(async app =>
    {
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [FakeClient("a1", "作り物の道具", ApiScopes.Edit), FakeClient("b2", "別の作り物")],
        });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        var answer = false;
        settings.ConfirmRevokeApiClient = _ => answer;

        settings.ApiClients.First().RevokeCommand.Execute(null);
        await app.SettleAsync();
        Assert.Equal(2, app.Services.Store.ApiClients.Load().Clients.Count);

        answer = true;
        settings.ApiClients.First().RevokeCommand.Execute(null);
        await app.SettleAsync();
        Assert.Equal(["b2"], app.Services.Store.ApiClients.Load().Clients.Select(client => client.Id));
        Assert.Equal(["別の作り物"], settings.ApiClients.Select(row => row.Name));
        settings.OnLeaving();
    });

    [Fact]
    public Task 知らせる操作のチェックは_書き込みの許しと並べて残す() => TestApp.Run(async app =>
    {
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [FakeClient("a1", "作り物の道具", ApiScopes.Edit, ApiScopes.Watch)],
        });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        var row = settings.ApiClients.Single();
        Assert.Equal([ApiScopes.Watch], row.Watches.Where(choice => choice.IsChecked).Select(choice => choice.Scope));

        // 書き込みのチェックを入れても見張りの許しは消えない（並べ直しは全部の種類の順）
        row.Scopes.Single(choice => choice.Scope == ApiScopes.Organize).IsChecked = true;
        await app.SettleAsync();
        Assert.Equal([ApiScopes.Edit, ApiScopes.Organize, ApiScopes.Watch], app.Services.Store.ApiClients.Load().Clients.Single().Scopes);

        row = settings.ApiClients.Single();
        // 見張りのチェックを外しても書き込みの許しは残る
        row.Watches.Single(choice => choice.Scope == ApiScopes.Watch).IsChecked = false;
        await app.SettleAsync();
        Assert.Equal([ApiScopes.Edit, ApiScopes.Organize], app.Services.Store.ApiClients.Load().Clients.Single().Scopes);
        settings.OnLeaving();
    });

    /// <summary>
    /// 「AI に見せる」のチェック（docs/spec/mcp.md「表示の設定」・2026-12-04）は MCP の通訳の行にだけ出し、非表示と R-18 を別々に書く。
    /// ほかの許し（書き込みの種類）は変えず、外すと次に読む値から切になる
    /// </summary>
    [Fact]
    public Task AIに見せるチェックは_MCPの行にだけ出し_非表示とR18を別々に書く() => TestApp.Run(async app =>
    {
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [FakeClient("a1", "作り物の道具", ApiScopes.Edit), FakeClient("m1", "作り物のAI（MCP）", ApiScopes.Organize)],
        });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        Assert.Equal([false, true], settings.ApiClients.Select(row => row.IsMcp));

        ApiClientRecord Saved() => app.Services.Store.ApiClients.Load().Clients.Single(client => client.Id == "m1");
        var mcp = settings.ApiClients.Single(row => row.IsMcp);
        Assert.False(mcp.ShowHiddenToAi.IsChecked);
        Assert.False(mcp.ShowAdultToAi.IsChecked);

        mcp.ShowHiddenToAi.IsChecked = true;
        await app.SettleAsync();
        Assert.True(Saved().ShowHiddenToAi);
        Assert.False(Saved().ShowAdultToAi);

        mcp = settings.ApiClients.Single(row => row.IsMcp);
        Assert.True(mcp.ShowHiddenToAi.IsChecked);
        mcp.ShowAdultToAi.IsChecked = true;
        await app.SettleAsync();
        Assert.True(Saved().ShowHiddenToAi);
        Assert.True(Saved().ShowAdultToAi);

        settings.ApiClients.Single(row => row.IsMcp).ShowHiddenToAi.IsChecked = false;
        await app.SettleAsync();
        Assert.False(Saved().ShowHiddenToAi);
        Assert.True(Saved().ShowAdultToAi);
        Assert.Equal([ApiScopes.Organize], Saved().Scopes);

        // 通訳でないソフトの行は触らない
        var other = app.Services.Store.ApiClients.Load().Clients.Single(client => client.Id == "a1");
        Assert.False(other.ShowHiddenToAi || other.ShowAdultToAi);
        settings.OnLeaving();
    });

    [Fact]
    public void 許しの窓は_知らせる操作を変更と分けて並べ_チェックした物だけ許す()
    {
        var model = new ApiClientApprovalViewModel(new Chmonos.Api.ApiClientRequestInfo(
            "作り物の道具", null, null, [ApiScopes.Edit, ApiScopes.Watch], Replaces: false));

        Assert.Equal([ApiScopes.Edit], model.Scopes.Select(choice => choice.Scope));
        Assert.Equal([ApiScopes.Watch], model.Watches.Select(choice => choice.Scope));
        Assert.True(model.HasWatches);

        model.Watches.Single(choice => choice.Scope == ApiScopes.Watch).IsChecked = false;
        Assert.Equal([ApiScopes.Edit], model.Approve().Scopes);

        // 見張りだけを求めたときは「読み取りだけ」と言わない
        var watchOnly = new ApiClientApprovalViewModel(new Chmonos.Api.ApiClientRequestInfo("作り物の道具", null, null, [ApiScopes.Watch], Replaces: false));
        Assert.False(watchOnly.HasScopes);
        Assert.Equal("変更は求めていません。", watchOnly.NoScopesText);
        Assert.Equal("読み取りだけを許可します。", new ApiClientApprovalViewModel(
            new Chmonos.Api.ApiClientRequestInfo("作り物の道具", null, null, [], Replaces: false)).NoScopesText);
    }

    [Fact]
    public void 許しの窓は_求められた種類を既定でチェックし_外した物は許さない()
    {
        var model = new ApiClientApprovalViewModel(new Chmonos.Api.ApiClientRequestInfo(
            "作り物の道具", null, "http://localhost:5173", [ApiScopes.Edit, ApiScopes.Unity], Replaces: true));

        Assert.Equal("「作り物の道具」のAPI利用許可", model.Heading);
        Assert.Equal("確認できませんでした", model.ExePathText);
        Assert.False(model.HasExePath);
        Assert.True(model.HasOrigin);
        Assert.All(model.Scopes, choice => Assert.True(choice.IsChecked));

        model.Scopes.Single(choice => choice.Scope == ApiScopes.Unity).IsChecked = false;
        var decision = model.Approve();
        Assert.True(decision.Approved);
        Assert.Equal([ApiScopes.Edit], decision.Scopes);
    }

    [Fact]
    public Task 許したソフトが無ければ_空の文を出す() => TestApp.Run(async app =>
    {
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        Assert.False(settings.HasApiClients);
        Assert.Empty(settings.ApiClients);
        Assert.False(settings.HasApiBlockedClients);
        Assert.Equal(ApiClientList.DefaultRefusalLimit, settings.ApiRefusalLimit);
        settings.OnLeaving();
    });

    private static ApiClientRefusal FakeRefusal(string name, int count, bool blocked) => new()
    {
        Name = name,
        ExePath = @"C:\作り物\" + name + ".exe",
        Count = count,
        LastRefusedAt = new DateTimeOffset(2026, 11, 11, 10, 0, 0, TimeSpan.FromHours(9)),
        BlockedAt = blocked ? new DateTimeOffset(2026, 11, 11, 10, 0, 0, TimeSpan.FromHours(9)) : null,
    };

    [Fact]
    public Task 止めているソフトだけを並べ_止めを外すと回数ごと消し_ほかの記録と許しは残す() => TestApp.Run(async app =>
    {
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [FakeClient("a1", "作り物の道具", ApiScopes.Edit)],
            Refusals = [FakeRefusal("止めた作り物", 3, blocked: true), FakeRefusal("1回拒否した作り物", 1, blocked: false), FakeRefusal("別の止めた作り物", 3, blocked: true)],
        });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);

        // 上限に届いていない（まだ窓が出る）ソフトは出さない
        Assert.Equal(["止めた作り物", "別の止めた作り物"], settings.ApiBlockedClients.Select(row => row.Name));
        Assert.Equal(@"C:\作り物\止めた作り物.exe", settings.ApiBlockedClients[0].WhereText);
        Assert.StartsWith("止めた日時：", settings.ApiBlockedClients[0].BlockedText);

        settings.ApiBlockedClients[0].UnblockCommand.Execute(null);
        await app.SettleAsync();

        var saved = app.Services.Store.ApiClients.Load();
        Assert.Equal(["1回拒否した作り物", "別の止めた作り物"], saved.Refusals.Select(refusal => refusal.Name));
        Assert.Equal(["a1"], saved.Clients.Select(client => client.Id));
        Assert.Equal(["別の止めた作り物"], settings.ApiBlockedClients.Select(row => row.Name));
        settings.OnLeaving();
    });

    [Theory]
    [InlineData(5, 5)]
    [InlineData(-1, 0)]
    [InlineData(99, 10)]
    public Task 止めるまでの回数は_範囲に丸めて控えに書き_0なら今の止めと回数も消す(int typed, int saved) => TestApp.Run(async app =>
    {
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Refusals = [FakeRefusal("止めた作り物", 3, blocked: true), FakeRefusal("1回拒否した作り物", 1, blocked: false)],
        });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);

        settings.ApiRefusalLimit = typed;
        await app.SettleAsync();

        var list = app.Services.Store.ApiClients.Load();
        Assert.Equal(saved, settings.ApiRefusalLimit);
        Assert.Equal(saved, list.RefusalLimit);
        Assert.Equal(saved == 0 ? 0 : 2, list.Refusals.Count);
        Assert.Equal(saved == 0 ? 0 : 1, settings.ApiBlockedClients.Count);
        Assert.Equal(
            typed == saved ? string.Empty : $"止めるまでの拒否の回数に入れられるのは 0〜10 回です。{saved} 回にしました。",
            settings.Notes[nameof(SettingsViewModel.ApiRefusalLimit)]);
        settings.OnLeaving();
    });

    [Fact]
    public void 許しの窓は_マウスで拒否をクリックしたときだけ拒否に数え_キーと閉じたときは数えない()
    {
        var info = new Chmonos.Api.ApiClientRequestInfo("作り物の道具", null, null, [], Replaces: false);

        // × や Esc で閉じた（DialogResult は false か null）
        Assert.Equal(Chmonos.Api.ApiClientDecision.Dismissed, new ApiClientApprovalViewModel(info).Decide(false));
        Assert.Equal(Chmonos.Api.ApiClientDecision.Dismissed, new ApiClientApprovalViewModel(info).Decide(null));

        // マウスで［拒否］をクリックした
        var clicked = new ApiClientApprovalViewModel(info);
        clicked.NotePointerDown();
        clicked.Deny();
        var decision = clicked.Decide(false);
        Assert.False(decision.Approved);
        Assert.True(decision.Refused);

        // Enter・Space で［拒否］が押された（押すより先にキーが来る）。ソフトへの答えは denied だが数えない
        var keyed = new ApiClientApprovalViewModel(info);
        keyed.NoteKey();
        keyed.Deny();
        Assert.Equal(Chmonos.Api.ApiClientDecision.Dismissed, keyed.Decide(false));

        // ［拒否］の上で押したまま外へずらして放し、後で Space を押した
        var dragged = new ApiClientApprovalViewModel(info);
        dragged.NotePointerDown();
        dragged.NoteKey();
        dragged.Deny();
        Assert.False(dragged.Decide(false).Refused);

        Assert.True(new ApiClientApprovalViewModel(info).Decide(true).Approved);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(null, false)]
    public void 許しの窓は_次の拒否で止まるときだけ知らせる(int? left, bool shown)
        => Assert.Equal(shown, new ApiClientApprovalViewModel(
            new Chmonos.Api.ApiClientRequestInfo("作り物の道具", null, null, [], Replaces: false, RefusalsLeft: left)).LastRefusal);

    [Fact]
    public Task APIの設定を保存できなかったら_窓で知らせ_欄を保存してある値へ戻す() => TestApp.Run(async app =>
    {
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        settings.ApiAllowWrites = true;
        await app.SettleAsync();
        settings.ApiAllowWrites = false;
        await app.SettleAsync();

        // 設定のファイルを読むだけにして、保存を失敗させる（失敗はログにも残るのが正しいので、ログの失敗は許す）
        app.AllowLoggedFailures = true;
        var file = app.Services.Paths.ApiSettingsFile;
        File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.ReadOnly);
        try
        {
            settings.ApiAllowWrites = true;
            await app.SettleAsync();

            var notice = Assert.Single(app.Notices, request => request.Caption == "APIの設定を保存できませんでした");
            Assert.StartsWith("APIの設定を保存できなかったので、変える前のままです。", notice.Text);
            Assert.Equal(System.Windows.MessageBoxImage.Warning, notice.Icon);

            // できなかった事の窓のボタンは「閉じる」（ui-dialogs.md「ボタン」）
            Assert.Equal(["閉じる"], notice.Labels);
            Assert.False(settings.ApiAllowWrites);
            Assert.False(Saved(app).AllowWrites);
        }
        finally
        {
            File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
        }
    });
}

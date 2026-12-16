using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Chmonos.App.Tests.Support;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>
/// 外から使う API の対応アバターと改変の書き込み（段3c。ユーザ判断 2026-10-13：B）。アプリの本物の命令の口を通す。
/// 名前・ID・パスは作り物
/// </summary>
public sealed class ApiCurationTests
{
    private const string Outfit = "9600401";
    private const string AvatarA = "9600402";
    private const string AvatarB = "9600403";
    private const string Hat = "9600404";
    private const string Body = "作り物素体";

    private static int FreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>衣装1つ・アバター2体（どちらも確認待ちの推定で衣装に付いている）・アバターでない帽子・共通素体1つ。</summary>
    private static async Task<HttpClient> StartAsync(TestApp app)
    {
        var outfit = Make.Item(Outfit, "作り物の衣装");
        outfit = outfit with
        {
            Local = outfit.Local with
            {
                Avatars =
                [
                    new AvatarLink { AvatarItemId = AvatarA, Name = "アバターA", Source = AvatarLinkSource.H2Link },
                    new AvatarLink { AvatarItemId = AvatarB, Name = "アバターB", Source = AvatarLinkSource.H2Link },
                ],
            },
        };
        await app.AddItemAsync(outfit);
        await app.AddItemAsync(Make.Item(AvatarA, "作り物アバターA"));
        await app.AddItemAsync(Make.Item(AvatarB, "作り物アバターB"));
        await app.AddItemAsync(Make.Item(Hat, "作り物の帽子"));
        await app.Store.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries =
            [
                new AvatarRegistryEntry { ItemId = AvatarA, BoothName = "作り物アバターA", AvatarOverride = true },
                new AvatarRegistryEntry { ItemId = AvatarB, BoothName = "作り物アバターB", AvatarOverride = true },
                new AvatarRegistryEntry { ItemId = Hat, BoothName = "作り物の帽子", AvatarOverride = false },
            ],
            BaseGroups = [new AvatarBaseGroup { Name = Body, IsManual = true }],
        });
        await app.StartAsync();

        var port = FreePort();
        JsonStore.Write(app.Services.Paths.ApiSettingsFile, new ApiSettings { Enabled = true, AllowWrites = true, Port = port });
        await app.Services.Api.ApplyAsync();
        var token = JsonStore.Read<ApiEndpointRecord>(app.Services.Paths.ApiFile)!.Token;
        var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string url, string body)
        => client.PostAsync(url, new StringContent(body, Encoding.UTF8, "application/json"));

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string url, string body)
        => client.PutAsync(url, new StringContent(body, Encoding.UTF8, "application/json"));

    private static async Task<string> CodeOf(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString()!;

    private static async Task<AvatarLink> LinkAsync(TestApp app, string avatarId)
        => (await app.Store.Items.LoadAsync(Outfit))!.Local.Avatars.Single(link => link.AvatarItemId == avatarId);

    private static async Task Run(Func<TestApp, HttpClient, Task> body) => await TestApp.Run(async app =>
    {
        var client = await StartAsync(app);
        try
        {
            await body(app, client);
        }
        finally
        {
            client.Dispose();
            await app.Services.Api.StopAsync();
        }
    });

    [Fact]
    public Task 確認待ちは名指しした物だけ確認済みになる() => Run(async (app, client) =>
    {
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, $"/v1/items/{Outfit}/avatars/confirm", $$"""{"avatarIds":["{{AvatarA}}"]}""")).StatusCode);

        Assert.True((await LinkAsync(app, AvatarA)).Confirmed);
        Assert.False((await LinkAsync(app, AvatarB)).Confirmed);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(client, $"/v1/items/{Outfit}/avatars/confirm", """{"avatarIds":[]}""")).StatusCode);
    });

    [Fact]
    public Task 消すと消した印が残り_足し直すと確認済みで戻る() => Run(async (app, client) =>
    {
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, $"/v1/items/{Outfit}/avatars/remove", $$"""{"avatarId":"{{AvatarB}}"}""")).StatusCode);
        var removed = await LinkAsync(app, AvatarB);
        Assert.Equal((true, AvatarLinkSource.Manual), (removed.Rejected, removed.Source));

        // 消した物をもう一度消すことはできない（付いていない）
        Assert.Equal("avatarNotLinked", await CodeOf(await PostAsync(client, $"/v1/items/{Outfit}/avatars/remove", $$"""{"avatarId":"{{AvatarB}}"}""")));

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, $"/v1/items/{Outfit}/avatars", $$"""{"avatarId":"{{AvatarB}}"}""")).StatusCode);
        var restored = await LinkAsync(app, AvatarB);
        Assert.Equal((false, true), (restored.Rejected, restored.Confirmed));
        Assert.Equal(2, (await app.Store.Items.LoadAsync(Outfit))!.Local.Avatars.Count);
    });

    [Fact]
    public Task アバターでない商品と自分自身は対応アバターにできない() => Run(async (app, client) =>
    {
        Assert.Equal("unknownAvatar", await CodeOf(await PostAsync(client, $"/v1/items/{Outfit}/avatars", $$"""{"avatarId":"{{Hat}}"}""")));
        Assert.Equal("selfLink", await CodeOf(await PostAsync(client, $"/v1/items/{AvatarA}/avatars", $$"""{"avatarId":"{{AvatarA}}"}""")));
    });

    [Fact]
    public Task 共通素体は一覧の綴りで足し_消すと印が残る() => Run(async (app, client) =>
    {
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, $"/v1/items/{Outfit}/avatar-bases", """{"baseName":" 作り物素体 "}""")).StatusCode);
        var added = Assert.Single((await app.Store.Items.LoadAsync(Outfit))!.Local.AvatarBases);
        Assert.Equal((Body, AvatarLinkSource.Manual, true), (added.BaseName, added.Source, added.Confirmed));

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, $"/v1/items/{Outfit}/avatar-bases/remove", $$"""{"baseName":"{{Body}}"}""")).StatusCode);
        Assert.True(Assert.Single((await app.Store.Items.LoadAsync(Outfit))!.Local.AvatarBases).Rejected);

        Assert.Equal("unknownBase", await CodeOf(await PostAsync(client, $"/v1/items/{Outfit}/avatar-bases", """{"baseName":"無い素体"}""")));
    });

    [Fact]
    public Task 改変を作り_メモとblueprintと使った物を書き_外して戻す() => Run(async (app, client) =>
    {
        var created = await PostAsync(client, "/v1/modifications", $$"""{"avatarId":"{{AvatarA}}","name":"普段着"}""");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
        Assert.Equal($"/v1/modifications/{id}", created.Headers.Location?.OriginalString);

        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(client, "/v1/modifications", $$"""{"avatarId":"{{AvatarA}}","name":"普段着"}""")).StatusCode);
        Assert.Equal("unknownAvatar", await CodeOf(await PostAsync(client, "/v1/modifications", $$"""{"avatarId":"{{Hat}}","name":"帽子の改変"}""")));
        Assert.DoesNotContain(app.Store.Avatars.Load().Entries, entry => entry.ItemId == Hat && entry.AvatarOverride == true);

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(client, $"/v1/modifications/{id}/memo", """{"memo":"夏用"}""")).StatusCode);
        Assert.Equal("invalidBlueprintId", await CodeOf(await PutAsync(client, $"/v1/modifications/{id}/blueprint-id", """{"blueprintId":"avtr_xyz"}""")));
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(client, $"/v1/modifications/{id}/blueprint-id",
            """{"blueprintId":"avtr_01234567-89ab-cdef-0123-456789abcdef"}""")).StatusCode);

        Assert.Equal("unknownFile", await CodeOf(await PostAsync(client, $"/v1/modifications/{id}/members", $$"""{"itemId":"{{Outfit}}","fileHash":"00ff"}""")));
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, $"/v1/modifications/{id}/members", $$"""{"itemId":"{{Outfit}}"}""")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, $"/v1/modifications/{id}/members", $$"""{"itemId":"{{Outfit}}","package":"Outfit.unitypackage"}""")).StatusCode);

        // 同じ商品が2行あるので、絞らずに外そうとすると断る
        Assert.Equal("memberAmbiguous", await CodeOf(await PostAsync(client, $"/v1/modifications/{id}/members/detach", $$"""{"itemId":"{{Outfit}}"}""")));
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, $"/v1/modifications/{id}/members/detach",
            $$"""{"itemId":"{{Outfit}}","package":"Outfit.unitypackage"}""")).StatusCode);

        var record = (await app.Store.Modifications.LoadAsync(id))!;
        Assert.Equal(("夏用", "avtr_01234567-89ab-cdef-0123-456789abcdef"), (record.Memo, record.BlueprintId));
        Assert.Equal([false, true], record.Members.Select(member => member.Detached));

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, $"/v1/modifications/{id}/members/restore", $$"""{"itemId":"{{Outfit}}"}""")).StatusCode);
        Assert.All((await app.Store.Modifications.LoadAsync(id))!.Members, member => Assert.False(member.Detached));
    });

    [Fact]
    public Task Unityプロジェクトは_Assetsのあるフォルダだけ結べる() => Run(async (app, client) =>
    {
        var created = await PostAsync(client, "/v1/modifications", $$"""{"avatarId":"{{AvatarB}}","name":"制服"}""");
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
        var project = Path.GetDirectoryName(app.NewFile(Path.Combine("Project", "Assets", "a.txt")))!;
        project = Path.GetDirectoryName(project)!;

        Assert.Equal("notUnityProject", await CodeOf(await PutAsync(client, $"/v1/modifications/{id}/unity-project",
            JsonSerializer.Serialize(new { path = Path.GetDirectoryName(project) }))));
        // \\ で始まる道は、在る所を指していても Assets を見る前に断る（UNC なら見るだけで別の PC へ繋ぎに行く）
        Assert.Equal("notUnityProject", await CodeOf(await PutAsync(client, $"/v1/modifications/{id}/unity-project",
            JsonSerializer.Serialize(new { path = @"\\?\" + project }))));
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(client, $"/v1/modifications/{id}/unity-project", JsonSerializer.Serialize(new { path = project }))).StatusCode);
        Assert.Equal(project, (await app.Store.Modifications.LoadAsync(id))!.UnityProject);

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(client, $"/v1/modifications/{id}/unity-project", """{"path":null}""")).StatusCode);
        Assert.Null((await app.Store.Modifications.LoadAsync(id))!.UnityProject);
    });

    /// <summary>
    /// 改変のアバターを変える（U9 の API。ユーザ判断 2026-12-01「4を今やりましょう」）。画面の「変更…」と同じ命令なので、
    /// 元のアバターの商品の行が外れ、blueprint ID は既定で残り、保存した検索と画面の今の検索の札も新しいアバターの下へ移る。
    /// 変化の知らせには改変と保存した検索の両方が載る
    /// </summary>
    [Fact]
    public Task 改変のアバターを変えると_元のアバターの行が外れ_保存した検索と今の検索の札も移る() => Run(async (app, client) =>
    {
        const string Blueprint = "avtr_01234567-89ab-cdef-0123-456789abcdef";
        var created = await PostAsync(client, "/v1/modifications", $$"""{"avatarId":"{{AvatarA}}","name":"普段着"}""");
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
        await PostAsync(client, $"/v1/modifications/{id}/members", $$"""{"itemId":"{{AvatarA}}"}""");
        await PostAsync(client, $"/v1/modifications/{id}/members", $$"""{"itemId":"{{Outfit}}"}""");
        await PutAsync(client, $"/v1/modifications/{id}/blueprint-id", $$"""{"blueprintId":"{{Blueprint}}"}""");

        await app.Services.Commands.ExecuteAsync(new Core.Commands.UiCommand.ChangeSavedSearches(_ => new Core.Services.SavedSearchList
        {
            Entries =
            [
                new SearchHistoryEntry
                {
                    Name = "普段着の物",
                    Modules = [new SearchModuleState
                    {
                        Kind = nameof(SearchModuleKind.Modification),
                        Enabled = true,
                        Modifications = [new ModificationCondition { Avatar = AvatarA, Modifications = [id] }],
                    }],
                },
            ],
        }));
        var main = app.Main!;
        var condition = Assert.IsType<ViewModels.ModificationModule>(SearchModules.Add(main.Search, SearchModuleKind.Modification));
        condition.Load(new SearchModuleState
        {
            Kind = nameof(SearchModuleKind.Modification),
            Enabled = true,
            Modifications = [new ModificationCondition { Avatar = AvatarA, Modifications = [id] }],
        });
        var since = JsonDocument.Parse(await client.GetStringAsync("/v1/changes")).RootElement.GetProperty("sequence").GetInt64();

        var moved = await PutAsync(client, $"/v1/modifications/{id}/avatar", $$"""{"avatarId":"{{AvatarB}}"}""");
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal(AvatarB, JsonDocument.Parse(await moved.Content.ReadAsStringAsync()).RootElement.GetProperty("avatarId").GetString());

        var record = (await app.Store.Modifications.LoadAsync(id))!;
        Assert.Equal((AvatarB, "普段着", Blueprint), (record.AvatarItemId, record.Name, record.BlueprintId));
        Assert.Equal([Outfit], record.Members.Select(member => member.ItemId));

        var saved = Assert.Single(Assert.Single(app.Store.SavedSearches.Load().Entries).Modules.Single().Modifications);
        Assert.Equal((AvatarB, id), (saved.Avatar, Assert.Single(saved.Modifications)));
        await UiThread.Until(() => condition.Rows.SingleOrDefault()?.Avatar == AvatarB, "今の検索の札も新しいアバターの下へ移る");
        Assert.Equal([id], condition.Rows.Single().Chips.Select(chip => chip.Key));

        var parts = JsonDocument.Parse(await client.GetStringAsync($"/v1/changes?since={since}")).RootElement.GetProperty("changes")
            .EnumerateArray().SelectMany(change => change.GetProperty("parts").EnumerateArray().Select(part => part.GetString())).ToList();
        Assert.Contains("modifications", parts);
        Assert.Contains("savedSearches", parts);

        // 外すと答えたときだけ blueprint ID を外す
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(client, $"/v1/modifications/{id}/avatar", $$"""{"avatarId":"{{AvatarA}}","clearBlueprintId":true}""")).StatusCode);
        record = (await app.Store.Modifications.LoadAsync(id))!;
        Assert.Equal((AvatarA, (string?)null), (record.AvatarItemId, record.BlueprintId));

        // 今と同じアバターなら何も書かない（blueprint ID も外さない。外すのは blueprint-id の口）
        await PutAsync(client, $"/v1/modifications/{id}/blueprint-id", $$"""{"blueprintId":"{{Blueprint}}"}""");
        var before = (await app.Store.Modifications.LoadAsync(id))!;
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(client, $"/v1/modifications/{id}/avatar", $$"""{"avatarId":"{{AvatarA}}","clearBlueprintId":true}""")).StatusCode);
        var same = (await app.Store.Modifications.LoadAsync(id))!;
        Assert.Equal((Blueprint, before.UpdatedAt), (same.BlueprintId, same.UpdatedAt));
    });

    [Fact]
    public Task 改変のアバターは_アバターでない商品と無い改変へは変えない() => Run(async (app, client) =>
    {
        var created = await PostAsync(client, "/v1/modifications", $$"""{"avatarId":"{{AvatarA}}","name":"普段着"}""");
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;

        // アバターでない帽子・登録簿に無い商品・アバターを書き忘れた本文は 400（命令は登録簿に無い商品をアバターとして足すので、通すと登録簿が汚れる）
        Assert.Equal("unknownAvatar", await CodeOf(await PutAsync(client, $"/v1/modifications/{id}/avatar", $$"""{"avatarId":"{{Hat}}"}""")));
        Assert.Equal("unknownAvatar", await CodeOf(await PutAsync(client, $"/v1/modifications/{id}/avatar", """{"avatarId":"9600499"}""")));
        Assert.Equal("unknownAvatar", await CodeOf(await PutAsync(client, $"/v1/modifications/{id}/avatar", """{}""")));
        Assert.DoesNotContain(app.Store.Avatars.Load().Entries, entry => entry.ItemId == "9600499" || (entry.ItemId == Hat && entry.AvatarOverride == true));
        Assert.Equal(AvatarA, (await app.Store.Modifications.LoadAsync(id))!.AvatarItemId);

        Assert.Equal("modificationNotFound", await CodeOf(await PutAsync(client, "/v1/modifications/mod-00000000/avatar", $$"""{"avatarId":"{{AvatarB}}"}""")));
    });

    /// <summary>
    /// 取り込みの途中（写しを差し替えない間）に作った改変へ続けて書け、同じ名前は重ねて作れない（点検38：前は写しで確かめていて、404 になり、同じ名前も通った）
    /// </summary>
    [Fact]
    public Task 取り込みの途中に作った改変へ続けて書け_同じ名前は断る() => Run(async (app, client) =>
    {
        app.Services.Api.NoteBusy("import", "import");
        try
        {
            var created = await PostAsync(client, "/v1/modifications", $$"""{"avatarId":"{{AvatarA}}","name":"水着"}""");
            Assert.Equal(System.Net.HttpStatusCode.Accepted, created.StatusCode);
            var location = created.Headers.Location!.OriginalString;

            Assert.Equal(System.Net.HttpStatusCode.Accepted, (await PutAsync(client, $"{location}/memo", """{"memo":"夏"}""")).StatusCode);
            Assert.Equal(System.Net.HttpStatusCode.Conflict, (await PostAsync(client, "/v1/modifications", $$"""{"avatarId":"{{AvatarA}}","name":"水着"}""")).StatusCode);

            // 取り込みの途中に入った商品も、使った物として足せる（点検39）
            await app.Store.Items.SaveAsync(Make.Item("9600409", "取り込み中に入った靴"));
            Assert.Equal(System.Net.HttpStatusCode.Accepted, (await PostAsync(client, $"{location}/members", """{"itemId":"9600409"}""")).StatusCode);

            // 取り込みの途中に足した対応アバターも、続けて消せる
            Assert.Equal(System.Net.HttpStatusCode.Accepted, (await PostAsync(client, $"/v1/items/{Outfit}/avatars/remove", $$"""{"avatarId":"{{AvatarA}}"}""")).StatusCode);
            Assert.Equal(System.Net.HttpStatusCode.Accepted, (await PostAsync(client, $"/v1/items/{Outfit}/avatars", $$"""{"avatarId":"{{AvatarA}}"}""")).StatusCode);
            Assert.Equal(System.Net.HttpStatusCode.Accepted, (await PostAsync(client, $"/v1/items/{Outfit}/avatars/remove", $$"""{"avatarId":"{{AvatarA}}"}""")).StatusCode);
            Assert.True((await LinkAsync(app, AvatarA)).Rejected);
        }
        finally
        {
            app.Services.Api.NoteBusy("import", null);
        }
    });

    /// <summary>開いている改変の詳細は、API が書いた値に合わせる。打っている途中の欄は残す（点検38）。</summary>
    [Fact]
    public Task 開いている改変の詳細は_打っていない欄だけ新しい値に合わせる() => Run(async (app, client) =>
    {
        var created = await PostAsync(client, "/v1/modifications", $$"""{"avatarId":"{{AvatarB}}","name":"制服"}""");
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
        var main = app.Main!;
        main.ShowModification((await app.Store.Modifications.LoadAsync(id))!);
        var hub = Assert.IsType<ViewModels.ModificationHubViewModel>(main.CurrentViewModel);
        await UiThread.Until(() => hub.Detail is ViewModels.ModificationViewModel, "改変を右に選んだ改変の画面で開く");
        var detail = Assert.IsType<ViewModels.ModificationViewModel>(hub.Detail);

        Assert.Equal(System.Net.HttpStatusCode.OK, (await PutAsync(client, $"/v1/modifications/{id}/memo", """{"memo":"冬"}""")).StatusCode);
        await UiThread.Until(() => detail.MemoInput == "冬", "打っていないメモの欄が新しい値になる");

        // 前後に空白を付けて打ち、保存し終えた欄は、打っている途中とは見ない（保存は空白を除いて書く。点検39）
        detail.MemoInput = " 秋 ";
        // 打ち終えるのを待つ間（0.8秒）は待たずに、待っている保存を今書かせる（この試験だけで約1.1秒かかっていた）
        await detail.FlushPendingWritesAsync();
        await UiThread.Until(() => detail.Record.Memo == "秋", "空白を除いて保存する");
        Assert.Equal(System.Net.HttpStatusCode.OK, (await PutAsync(client, $"/v1/modifications/{id}/memo", """{"memo":"冬"}""")).StatusCode);
        await UiThread.Until(() => detail.MemoInput == "冬", "保存した後の欄は新しい値になる");

        detail.BlueprintInput = "avtr_打っている途中";
        Assert.Equal(System.Net.HttpStatusCode.OK, (await PutAsync(client, $"/v1/modifications/{id}/memo", """{"memo":"春"}""")).StatusCode);
        await UiThread.Until(() => detail.MemoInput == "春", "メモはまた新しい値になる");
        Assert.Equal("avtr_打っている途中", detail.BlueprintInput);
    });
}

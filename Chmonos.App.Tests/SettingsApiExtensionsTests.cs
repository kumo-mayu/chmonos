using System.IO;
using System.Text.Json;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>
/// 設定の「つないでいるソフト」の、ソフトが書いた情報の量と「情報を消す」（docs/spec/local-api-extensions.md「画面」・2026-11-29）。
/// 名前空間・欄・値は作り物
/// </summary>
public sealed class SettingsApiExtensionsTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static ApiClientRecord Client(string id, string name, string? ns) => new()
    {
        Id = id,
        Name = name,
        ExePath = @"C:\作り物\" + name + ".exe",
        Scopes = [ApiScopes.Marks],
        TokenHash = new string('0', 63) + id[^1],
        GrantedAt = new DateTimeOffset(2026, 11, 11, 9, 0, 0, TimeSpan.FromHours(9)),
        Namespace = ns,
    };

    private static async Task WriteValueAsync(ExtensionRepository repo, string ns, ExtensionTarget target)
        => await repo.ChangeValuesAsync(ns, target, (_, _) => new ExtensionValueFile
        {
            Values = new(StringComparer.Ordinal) { ["note"] = Json("\"作り物の値\"") },
        });

    private static async Task WriteMemoAsync(ExtensionRepository repo, string ns, ExtensionTarget target)
        => await repo.ChangeMemoAsync(ns, target, _ => new ExtensionMemoFile { Memo = Json("{\"sync\":\"作り物の印\"}") });

    /// <summary>名前空間 tool-a に、値のある商品2つ・値とメモの両方がある商品1つ（=同じ商品）・メモ欄だけの商品1つ。付け先は3つ。</summary>
    private static async Task SeedAsync(ExtensionRepository repo, string ns = "tool-a", string software = "作り物の道具")
    {
        await repo.ChangeSchemaAsync(ns, _ => new ExtensionSchemaFile
        {
            Label = "作り物の表示名",
            Software = software,
            Fields = [new ExtensionField { Key = "note", Label = "ひとこと", Type = ExtensionFieldTypes.Text }],
        });
        await WriteValueAsync(repo, ns, ExtensionTarget.Item("1000001")!);
        await WriteValueAsync(repo, ns, ExtensionTarget.Item("1000002")!);
        await WriteMemoAsync(repo, ns, ExtensionTarget.Item("1000001")!);
        await WriteMemoAsync(repo, ns, ExtensionTarget.Item("1000003")!);
    }

    private static string ExpectedText(ExtensionRepository repo, string ns, int targets)
    {
        // 宣言を除いた、値とメモ欄のファイルの実際の大きさの合計
        var bytes = Directory.EnumerateFiles(repo.NamespaceDir(ns), "*.json", SearchOption.AllDirectories)
            .Where(file => Path.GetFileName(file) != ExtensionRepository.SchemaFileName)
            .Sum(file => new FileInfo(file).Length);
        Assert.True(bytes > 0);
        return $"情報 {targets} 件・{DisplayText.Size(bytes)}";
    }

    [Fact]
    public Task 宣言が1つ読めなくても_ほかのソフトの行は出し_読めない名前空間は名前で出す() => TestApp.Run(async app =>
    {
        await SeedAsync(app.Store.Extensions);
        await SeedAsync(app.Store.Extensions, "tool-b", "別の作り物");
        File.WriteAllText(app.Store.Extensions.SchemaPath("tool-b"), "{ 壊れた");

        // 読めない宣言はログに残す（確かめたい事の一部なので、ログの失敗では落とさない）
        app.AllowLoggedFailures = true;
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [Client("a1", "作り物の道具", "tool-a")],
        });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        await settings.RefreshApiExtensionsAsync();

        Assert.True(settings.ApiClients.First(client => client.Id == "a1").Extension.HasInfo);
        Assert.Contains(settings.ApiExtensionLeftovers, row => row.Name == "tool-b");
    });

    [Fact]
    public Task ソフトの行に_付け先の数とファイルの大きさを出す() => TestApp.Run(async app =>
    {
        await SeedAsync(app.Store.Extensions);
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Clients = [Client("a1", "作り物の道具", "tool-a"), Client("b2", "別の作り物", null)],
        });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        await settings.RefreshApiExtensionsAsync();

        var row = settings.ApiClients.First(client => client.Id == "a1");
        Assert.True(row.Extension.HasInfo);
        Assert.Equal(ExpectedText(app.Store.Extensions, "tool-a", 3), row.Extension.CountText);

        // 名前空間を名乗っていないソフトには出さず、持ち主のいる名前空間は別の行にもしない
        Assert.False(settings.ApiClients.First(client => client.Id == "b2").Extension.HasInfo);
        Assert.Empty(settings.ApiExtensionLeftovers);
        settings.OnLeaving();
    });

    [Fact]
    public Task 許可を取り消した後も_情報が残る間は行を残す() => TestApp.Run(async app =>
    {
        await SeedAsync(app.Store.Extensions);

        // 宣言の無い名前空間（持ち主の分からない値）は、名前空間の名前で出す
        await WriteValueAsync(app.Store.Extensions, "no-schema", ExtensionTarget.Global);
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList { Clients = [Client("a1", "作り物の道具", "tool-a")] });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        await settings.RefreshApiExtensionsAsync();
        Assert.Equal(["no-schema"], settings.ApiExtensionLeftovers.Select(row => row.Name));

        // 取り消すと、ソフトの行は消え、宣言のソフト名で情報の行が残る
        settings.ConfirmRevokeApiClient = _ => true;
        settings.ApiClients.Single().RevokeCommand.Execute(null);
        await app.SettleAsync();

        Assert.Empty(settings.ApiClients);
        Assert.Equal(["作り物の道具", "no-schema"], settings.ApiExtensionLeftovers.Select(row => row.Name).Order(StringComparer.Ordinal).Reverse());
        Assert.Equal(ExpectedText(app.Store.Extensions, "tool-a", 3), settings.ApiExtensionLeftovers.Single(row => row.Name == "作り物の道具").Extension.CountText);

        // 開き直しても残る（控えから作り直した画面）
        var reopened = new SettingsViewModel(app.Services, main);
        await reopened.RefreshApiExtensionsAsync();
        Assert.Equal(2, reopened.ApiExtensionLeftovers.Count);
        settings.OnLeaving();
        reopened.OnLeaving();
    });

    [Fact]
    public Task 情報を消すは_窓でやめれば消さず_消せば値とメモを消して知らせを_user_で流す() => TestApp.Run(async app =>
    {
        var repo = app.Store.Extensions;
        await SeedAsync(repo);
        await SeedAsync(repo, "tool-b", "別の作り物");
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList { Clients = [Client("a1", "作り物の道具", "tool-a")] });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        await settings.RefreshApiExtensionsAsync();

        var seen = new List<ExtensionValueChange>();
        repo.ValuesChanged += seen.Add;
        string? asked = null;
        var answer = false;
        settings.ConfirmDeleteApiExtension = info => { asked = info.CountText; return answer; };
        var row = settings.ApiClients.Single();

        // 窓でやめると何も消えない
        row.Extension.DeleteCommand.Execute(null);
        await app.SettleAsync();
        Assert.Equal(row.Extension.CountText, asked);
        Assert.Equal(3, repo.Usage("tool-a").Targets);
        Assert.Empty(seen);

        answer = true;
        row.Extension.DeleteCommand.Execute(null);
        await UiThread.Until(() => !row.Extension.HasInfo, "情報を消し終わる");

        Assert.Equal(new ExtensionUsage(0, 0), repo.Usage("tool-a"));
        Assert.Empty(repo.ValueTargets("tool-a"));

        // 宣言は残し、ほかの名前空間には触れない
        Assert.NotNull(repo.LoadSchema("tool-a"));
        Assert.Equal(3, repo.Usage("tool-b").Targets);

        // 付け先の種類ごとに1件、値のあった鍵をまとめて user で流す（付け先ごとに流すと知らせの控えからあふれる。メモ欄だけの付け先は入れない）
        var change = Assert.Single(seen);
        Assert.Equal("tool-a", change.Namespace);
        Assert.Equal(ExtensionTarget.Items, change.Target.Kind);
        Assert.Equal(ExtensionWriters.User, change.ChangedBy);
        Assert.Equal(["1000001", "1000002"], change.Keys!.Order(StringComparer.Ordinal));
        settings.OnLeaving();
    });

    [Fact]
    public Task 残っている情報の行から消すと_行も消える() => TestApp.Run(async app =>
    {
        await SeedAsync(app.Store.Extensions);
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        await settings.RefreshApiExtensionsAsync();
        settings.ConfirmDeleteApiExtension = _ => true;

        var leftover = Assert.Single(settings.ApiExtensionLeftovers);
        leftover.Extension.DeleteCommand.Execute(null);
        await UiThread.Until(() => settings.ApiExtensionLeftovers.Count == 0, "行が消える");
        Assert.False(settings.HasApiExtensionLeftovers);
        Assert.Equal(new ExtensionUsage(0, 0), app.Store.Extensions.Usage("tool-a"));
        settings.OnLeaving();
    });
}

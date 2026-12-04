using System.Text.Json.Nodes;
using Chmonos.Api;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.Mcp.Tests;

/// <summary>
/// 保存した検索を読む・変える道具（docs/spec/mcp-saved-searches.md）：許しで savedSearches を求める・消すは確かめの窓を通訳の中で待つ・
/// 足すは条件を API へそのまま渡し、戻せない条件は API の断りの文を返す・隠した物を指す条件は印に替え、印を送り返すと断る。
/// API は一時フォルダの保存先で、命令は流すだけ（隠した物の試験だけ保存した検索の命令を保存先に当てる）。名前は作り物
/// </summary>
public sealed class McpSavedSearchToolTests : IAsyncLifetime
{
    private readonly McpHarness _harness = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    private async Task<ModelContextProtocol.Client.McpClient> ConnectAsync()
    {
        var (storeRoot, port) = await _harness.StartApiAsync("store-a", fill: store =>
            store.SavedSearches.SaveAsync(new SavedSearchList
            {
                Entries = [new SearchHistoryEntry { Name = "作り物の夏", Text = "夏" }, new SearchHistoryEntry { Name = "作り物の冬", Text = "冬" }],
            }).GetAwaiter().GetResult());
        _harness.Announce(storeRoot, port, 101);
        return await _harness.ConnectAsync(_harness.Options());
    }

    /// <summary>流した命令（保存した検索を変える関数）を、作り物の今の並びに当てる。</summary>
    private IReadOnlyList<SearchHistoryEntry> Applied(params SearchHistoryEntry[] stored)
        => Assert.IsType<UiCommand.ChangeSavedSearches>(Assert.Single(_harness.Commands)).Change(new SavedSearchList { Entries = stored }).Entries;

    [Fact]
    public async Task 許しで保存した検索の種類を求め_消すは窓の答えを通訳の中で待ってdoneを返す()
    {
        var client = await ConnectAsync();
        var approval = Task.Run(async () =>
        {
            var asked = await _harness.Approvals.NextAsync();
            Assert.Contains("savedSearches", asked.Info.Scopes);
            asked.Decision.TrySetResult(new ApiClientDecision(true, ["savedSearches"]));
        });
        var confirm = Task.Run(async () =>
        {
            var shown = await _harness.Approvals.NextConfirmAsync();
            Assert.Equal(["「作り物の夏」", "「作り物の冬」"], shown.Info.Lines);
            shown.Decision.TrySetResult(new ApiConfirmDecision(true));
        });

        var (isError, text) = await McpHarness.CallAsync(client, "delete_saved_searches", new { names = new[] { "作り物の夏", "作り物の冬" } });

        Assert.False(isError, text);
        Assert.Equal("done", JsonNode.Parse(text)!["state"]!.GetValue<string>());
        await approval;
        await confirm;
        var left = Applied(new SearchHistoryEntry { Name = "作り物の夏", Text = "夏" }, new SearchHistoryEntry { Name = "作り物の冬", Text = "冬" });
        Assert.Empty(left);
    }

    [Fact]
    public async Task 足すは条件をAPIへそのまま渡し_書いた後の1件が読めなければ済んだ文だけを返す()
    {
        var client = await ConnectAsync();
        _ = _harness.Approvals.ApproveNextAsync("savedSearches");

        var (isError, text) = await McpHarness.CallAsync(client, "add_saved_search", new
        {
            name = "作り物の秋",
            folder = "季節",
            search = new { where = new { and = new object[] { new { text = "秋" }, new { condition = new { kind = "avatar", avatars = new[] { "7000001" } } } } } },
        });

        Assert.False(isError, text);
        Assert.DoesNotContain("7000001", text);
        Assert.DoesNotContain("search", JsonNode.Parse(text)!.ToJsonString());
        var added = Assert.Single(Applied());
        Assert.Equal(("作り物の秋", "季節", "秋", true), (added.Name, added.Folder, added.Text, added.KeepSort));
        Assert.Equal(["avatar:7000001"], Assert.Single(added.Modules).Items);
    }

    [Fact]
    public async Task 保存の形に戻せない条件と今ある名前は_APIの断りの文を返して何も流さない()
    {
        var client = await ConnectAsync();
        _ = _harness.Approvals.ApproveNextAsync("savedSearches");

        var (wideError, wide) = await McpHarness.CallAsync(client, "add_saved_search", new
        {
            name = "作り物の広がる",
            search = new { where = new { and = new object[] { new { condition = new { kind = "wishCount", min = 0, max = 50 } }, new { condition = new { kind = "wishCount", min = 250 } } } } },
        });
        Assert.True(wideError, wide);
        Assert.Contains("unsupportedSearch", wide);

        var (takenError, taken) = await McpHarness.CallAsync(client, "rename_saved_search", new { name = "作り物の夏", new_name = "作り物の冬" });
        Assert.True(takenError, taken);
        Assert.Contains("savedSearchNameTaken", taken);
        Assert.Empty(_harness.Commands);
    }

    [Fact]
    public async Task 並べ替えとフォルダは窓なしで命令を流す()
    {
        var client = await ConnectAsync();
        _ = _harness.Approvals.ApproveNextAsync("savedSearches");

        var (isError, text) = await McpHarness.CallAsync(client, "reorder_saved_searches", new { names = new[] { "作り物の冬" } });

        Assert.False(isError, text);
        Assert.Equal(["作り物の冬", "作り物の夏"],
            Applied(new SearchHistoryEntry { Name = "作り物の夏" }, new SearchHistoryEntry { Name = "作り物の冬" }).Select(entry => entry.Name));
        Assert.Equal(1, _harness.Approvals.AskedCount);
    }

    // ---- 隠した物を指す条件（2026-12-04。台の 9700002 は非表示、9700003 は R-18） ----

    /// <summary>保存した検索の命令を保存先に当てる API（足した後の1件と一覧を、本物の書き出しの形で読む）。</summary>
    private async Task<(ModelContextProtocol.Client.McpClient Client, string StoreRoot)> ConnectApplyingAsync(bool showAdult = false)
    {
        var (storeRoot, port) = await _harness.StartApiAsync("store-a", showAdult: showAdult, applySavedSearches: true);
        _harness.Announce(storeRoot, port, 101);
        var client = await _harness.ConnectAsync(_harness.Options());
        _ = _harness.Approvals.ApproveNextAsync("savedSearches");
        return (client, storeRoot);
    }

    private static object Avatars(params string[] ids) => new { condition = new { kind = "avatar", avatars = ids } };

    private static async Task<JsonObject> AddAsync(ModelContextProtocol.Client.McpClient client, string name, params object[] units)
    {
        var (isError, text) = await McpHarness.CallAsync(client, "add_saved_search", new { name, search = new { where = new { and = units } } });
        Assert.False(isError, text);
        return JsonNode.Parse(text)!["savedSearch"]!.AsObject();
    }

    private static async Task<JsonObject> ListedAsync(ModelContextProtocol.Client.McpClient client, string name)
    {
        var (isError, text) = await McpHarness.CallAsync(client, "list_saved_searches");
        Assert.False(isError, text);
        Assert.DoesNotContain("summary", text);
        return JsonNode.Parse(text)!["items"]!.AsArray().Single(item => item!["name"]!.GetValue<string>() == name)!.AsObject();
    }

    private static JsonNode Withheld(string kind) => new JsonObject { ["withheld"] = new JsonObject { ["reason"] = "displaySettings", ["kind"] = kind } };

    [Fact]
    public async Task 隠したアバターを指す条件はまとまりごと印に替え_IDも見える仲間も渡さない_足した答えと一覧で同じ()
    {
        var (client, _) = await ConnectApplyingAsync();

        var added = await AddAsync(client, "作り物の隠した物", new { text = "夏" }, Avatars("9700001", "9700002"));
        var listed = await ListedAsync(client, "作り物の隠した物");

        foreach (var entry in new[] { added, listed })
        {
            Assert.DoesNotContain("9700002", entry.ToJsonString());
            Assert.DoesNotContain("9700001", entry.ToJsonString());
            var units = entry["search"]!["where"]!["and"]!.AsArray();
            Assert.True(JsonNode.DeepEquals(new JsonObject { ["text"] = "夏" }, units[0]), units.ToJsonString());
            Assert.True(JsonNode.DeepEquals(Withheld("avatar"), units[1]), units.ToJsonString());
            Assert.Equal(1, entry["withheldConditions"]!.GetValue<int>());
            Assert.Null(entry["text"]);
        }
    }

    [Fact]
    public async Task 隠した物を指さない条件は_APIの条件のまま渡し印も数も付けない()
    {
        var (client, _) = await ConnectApplyingAsync();

        var entry = await ListedAsync(client, (await AddAsync(client, "作り物の見える", new { text = "夏" }, Avatars("9700001")))["name"]!.GetValue<string>());

        Assert.Null(entry["withheldConditions"]);
        Assert.DoesNotContain("withheld", entry.ToJsonString());
        Assert.Equal(["9700001"], entry["search"]!["where"]!["and"]![1]!["condition"]!["avatars"]!.AsArray().Select(id => id!.GetValue<string>()));
    }

    [Fact]
    public async Task 検索文字列で隠した商品のIDを名指しする物と_除くで隠したアバターを指す物も印に替える()
    {
        var (client, _) = await ConnectApplyingAsync();

        var entry = await AddAsync(client, "作り物の名指し", new { text = "id:9700002" }, new { not = Avatars("9700002") });

        Assert.DoesNotContain("9700002", entry.ToJsonString());
        Assert.Equal([Withheld("text").ToJsonString(), Withheld("avatar").ToJsonString()],
            entry["search"]!["where"]!["and"]!.AsArray().Select(unit => unit!.ToJsonString()));
        Assert.Equal(2, entry["withheldConditions"]!.GetValue<int>());
    }

    [Fact]
    public async Task 印の入った条件を送り返すと_足すも探すもAPIへ送る前に断る()
    {
        var (client, _) = await ConnectApplyingAsync();
        var listed = await ListedAsync(client, (await AddAsync(client, "作り物の隠した物", Avatars("9700002")))["name"]!.GetValue<string>());
        var sent = _harness.Commands.Count;

        var (addError, add) = await McpHarness.CallAsync(client, "add_saved_search", new { name = "作り物の写し", search = listed["search"] });
        var (searchError, search) = await McpHarness.CallAsync(client, "search_items", new { where = listed["search"]!["where"] });

        Assert.True(addError, add);
        Assert.Contains("withheld", add);
        Assert.Contains("savedSearch", add);
        Assert.True(searchError, search);
        Assert.Contains("withheld", search);
        Assert.Equal(sent, _harness.Commands.Count);
    }

    [Fact]
    public async Task 表示の設定でR18を隠すと_次の一覧からR18のアバターを指す条件を印に替える()
    {
        var (client, storeRoot) = await ConnectApplyingAsync(showAdult: true);
        var shown = await AddAsync(client, "作り物の大人", Avatars("9700003"));
        Assert.Null(shown["withheldConditions"]);

        Chmonos.Core.Storage.JsonStore.Write(new Chmonos.Core.Storage.AppPaths(storeRoot).SettingsFile, new AppSettings { ShowAdult = false });
        await _harness.ReloadAsync(storeRoot);
        var hidden = await ListedAsync(client, "作り物の大人");

        Assert.DoesNotContain("9700003", hidden.ToJsonString());
        // 条件1つの保存は、API が and に包まずに書き出す（式の一番上が条件そのもの）
        Assert.True(JsonNode.DeepEquals(Withheld("avatar"), hidden["search"]!["where"]), hidden.ToJsonString());
    }
}

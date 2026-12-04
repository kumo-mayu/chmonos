using System.Text.Json.Nodes;
using Chmonos.Api;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.Mcp.Tests;

/// <summary>
/// 保存した検索を変える道具（docs/spec/mcp.md「保存した検索の道具」）：許しで savedSearches を求める・消すは確かめの窓を通訳の中で待つ・
/// 足すは条件を API へそのまま渡し、戻せない条件は API の断りの文を返す・答えに条件を入れない。API は一時フォルダの保存先で、命令は流すだけ（保存先は変えない）。名前は作り物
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
    public async Task 足すは条件をAPIへそのまま渡し_答えに条件を入れない()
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
}

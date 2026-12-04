using System.Text.Json.Nodes;
using Chmonos.Api;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;

namespace Chmonos.Mcp.Tests;

/// <summary>
/// ユーザータグと属性を整理する道具（docs/spec/mcp.md「整理の道具」）：許しで organize を求める・まとめるは確かめの窓を通訳の中で待つ・
/// 名前の変更で今ある名前を指すと API の 409 の文を返す。API は一時フォルダの保存先で、命令は流すだけ（保存先は変えない）。名前は作り物
/// </summary>
public sealed class McpOrganizeToolTests : IAsyncLifetime
{
    private readonly McpHarness _harness = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    private async Task<ModelContextProtocol.Client.McpClient> ConnectAsync()
    {
        var (storeRoot, port) = await _harness.StartApiAsync("store-a", fill: store =>
        {
            store.UserTags.SaveAsync(new UserTagMaster { Tops = [new UserTagTop { Name = "衣装" }, new UserTagTop { Name = "Cloth" }] }).GetAwaiter().GetResult();
            store.Attributes.SaveAsync(new AttributeMaster { Attributes = [new AttributeDefinition { Name = "質感" }, new AttributeDefinition { Name = "Texture" }] })
                .GetAwaiter().GetResult();
        });
        _harness.Announce(storeRoot, port, 101);
        return await _harness.ConnectAsync(_harness.Options());
    }

    [Fact]
    public async Task 許しで整理の種類を求め_まとめるは窓の答えを通訳の中で待ってdoneを返す()
    {
        var client = await ConnectAsync();
        var approval = Task.Run(async () =>
        {
            var asked = await _harness.Approvals.NextAsync();
            Assert.Contains("organize", asked.Info.Scopes);
            asked.Decision.TrySetResult(new ApiClientDecision(true, ["organize"]));
        });
        var confirm = Task.Run(async () =>
        {
            var shown = await _harness.Approvals.NextConfirmAsync();
            Assert.Equal(["「Cloth」→「衣装」（商品 0 件）"], shown.Info.Lines);
            shown.Decision.TrySetResult(new ApiConfirmDecision(true));
        });

        var (isError, text) = await McpHarness.CallAsync(client, "merge_user_tags", new { merges = new[] { new { top = "cloth", into = "衣装" } } });

        Assert.False(isError, text);
        Assert.Equal("done", JsonNode.Parse(text)!["state"]!.GetValue<string>());
        await approval;
        await confirm;
        var rename = Assert.IsType<UiCommand.RenameUserTag>(Assert.Single(_harness.Commands));
        Assert.Equal(("cloth", null, "衣装"), (rename.Top, rename.Sub, rename.NewName));
    }

    [Fact]
    public async Task 名前の変更で今ある名前を指すと_まとめずにAPIの断りの文を返す()
    {
        var client = await ConnectAsync();
        _ = _harness.Approvals.ApproveNextAsync("organize");

        var (isError, text) = await McpHarness.CallAsync(client, "rename_attribute", new { name = "Texture", new_name = "質感" });

        Assert.True(isError, text);
        Assert.Contains("attributeNameTaken", text);
        Assert.Empty(_harness.Commands);
    }

    [Fact]
    public async Task 窓の要らない道具は_書いた後の一覧を返す()
    {
        var client = await ConnectAsync();
        _ = _harness.Approvals.ApproveNextAsync("organize");

        var (isError, text) = await McpHarness.CallAsync(client, "set_attribute_default", new { name = "質感", is_default = true });

        Assert.False(isError, text);
        var command = Assert.IsType<UiCommand.SetAttributeDefault>(Assert.Single(_harness.Commands));
        Assert.Equal(("質感", true), (command.Name, command.IsDefault));
    }
}

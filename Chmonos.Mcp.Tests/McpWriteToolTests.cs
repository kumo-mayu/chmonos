using System.Text.Json.Nodes;
using Chmonos.Api;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;

namespace Chmonos.Mcp.Tests;

/// <summary>
/// 改変を変える道具（docs/spec/mcp.md「変える道具」）：確かめの窓を通訳の中で待って1回の呼び出しで結果を返す・待ちきれなければ ID を返して get_confirm で問い合わせ直す・
/// 写真はパスを通訳が読んでバイトで送る・種類を許していないトークン・表示の設定で隠したアバターの改変。API は一時フォルダの保存先で、命令は流すだけ（保存先は変えない）
/// </summary>
public sealed class McpWriteToolTests : IAsyncLifetime
{
    private readonly McpHarness _harness = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    private static JsonNode Parse(string text) => JsonNode.Parse(text)!;

    /// <summary>改変を2つ（ふつうの物と、表示の設定で隠した商品をアバターにした物）置いた保存先で API を立て、通訳をつなぐ。</summary>
    private async Task<ModelContextProtocol.Client.McpClient> ConnectAsync(TimeSpan? wait = null)
    {
        var (storeRoot, port) = await _harness.StartApiAsync("store-a", fill: store =>
        {
            store.Modifications.SaveAsync(new ModificationRecord { Id = "mod-0001", AvatarItemId = "9700001", Name = "作り物の改変" }).GetAwaiter().GetResult();
            store.Modifications.SaveAsync(new ModificationRecord { Id = "mod-0002", AvatarItemId = "9700002", Name = "作り物の隠した改変" }).GetAwaiter().GetResult();
        });
        _harness.Announce(storeRoot, port, 101);
        return await _harness.ConnectAsync(_harness.Options(wait: wait));
    }

    private int CommandCount()
    {
        lock (_harness.Commands)
        {
            return _harness.Commands.Count;
        }
    }

    [Fact]
    public async Task 許しで改変の種類を求め_削除は窓の答えを通訳の中で待って1回の呼び出しでdoneを返す()
    {
        var client = await ConnectAsync();
        var approval = Task.Run(async () =>
        {
            var asked = await _harness.Approvals.NextAsync();
            Assert.Contains("organize", asked.Info.Scopes);
            asked.Decision.TrySetResult(new ApiClientDecision(true, ["organize"]));
        });
        var confirm = Task.Run(async () => (await _harness.Approvals.NextConfirmAsync()).Decision.TrySetResult(new ApiConfirmDecision(true)));

        var (isError, text) = await McpHarness.CallAsync(client, "delete_modifications", new { ids = new[] { "mod-0001" } });
        Assert.False(isError, text);
        Assert.Equal("done", Parse(text)["state"]!.GetValue<string>());
        await approval;
        await confirm;
        Assert.IsType<UiCommand.DeleteModification>(Assert.Single(_harness.Commands));
    }

    [Fact]
    public async Task 待ちきれなければ_pendingとIDを返し_get_confirmで後から結果を返す()
    {
        var client = await ConnectAsync(TimeSpan.FromSeconds(1));
        _ = _harness.Approvals.ApproveNextAsync("organize");

        var (isError, text) = await McpHarness.CallAsync(client, "delete_modifications", new { ids = new[] { "mod-0001" } });
        Assert.False(isError, text);
        var pending = Parse(text);
        Assert.Equal("pending", pending["state"]!.GetValue<string>());
        Assert.Contains("get_confirm", pending["message"]!.GetValue<string>());
        Assert.Equal(0, CommandCount());

        (await _harness.Approvals.NextConfirmAsync()).Decision.TrySetResult(new ApiConfirmDecision(true));
        (isError, text) = await McpHarness.CallAsync(client, "get_confirm", new { confirm_id = pending["confirmId"]!.GetValue<string>() });
        Assert.False(isError, text);
        Assert.Equal("done", Parse(text)["state"]!.GetValue<string>());
        Assert.Equal(1, CommandCount());
    }

    [Fact]
    public async Task 窓でキャンセルされたら_何も変えていないと誤りで返す()
    {
        var client = await ConnectAsync();
        _ = _harness.Approvals.ApproveNextAsync("organize");
        var confirm = Task.Run(async () => (await _harness.Approvals.NextConfirmAsync()).Decision.TrySetResult(ApiConfirmDecision.Dismissed));

        var (isError, text) = await McpHarness.CallAsync(client, "remove_modification_images", new { id = "mod-0001", names = new[] { "a.webp" } });

        // 写真が無いので、窓を出す前に API が 404 で断る（窓を出さない）
        Assert.True(isError);
        Assert.Contains("imageNotFound", text);

        (isError, text) = await McpHarness.CallAsync(client, "delete_modifications", new { ids = new[] { "mod-0001" } });
        Assert.True(isError);
        Assert.Contains("キャンセル", text);
        await confirm;
        Assert.Equal(0, CommandCount());
    }

    [Fact]
    public async Task 写真は_通訳がパスのファイルを読んでバイトで送る()
    {
        var client = await ConnectAsync();
        _ = _harness.Approvals.ApproveNextAsync("organize");
        var file = Path.Combine(_harness.Root, "作り物の写真.png");
        var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
        await File.WriteAllBytesAsync(file, bytes);

        var (isError, text) = await McpHarness.CallAsync(client, "add_modification_image", new { id = "mod-0001", path = file });
        Assert.False(isError, text);
        var sent = Assert.IsType<UiCommand.AddModificationImage>(Assert.Single(_harness.Commands));
        Assert.Equal(bytes, sent.Bytes);

        (isError, text) = await McpHarness.CallAsync(client, "add_modification_image", new { id = "mod-0001", path = "作り物の写真.png" });
        Assert.True(isError);
        Assert.Contains("完全なパス", text);
        (isError, text) = await McpHarness.CallAsync(client, "add_modification_image", new { id = "mod-0001", path = Path.Combine(_harness.Root, "無い.png") });
        Assert.True(isError);
        Assert.Contains("ファイルがありません", text);
        Assert.Equal(1, CommandCount());
    }

    /// <summary>ネットワークの道（UNC など）と画像でないファイルは、読む前に断る（有るかを見るだけで別の PC へ繋ぎに行く・鍵などを送らない）</summary>
    [Theory]
    [InlineData(@"\\作り物のサーバ\共有\写真.png", "ネットワーク")]
    [InlineData(@"\\?\UNC\作り物のサーバ\共有\写真.png", "ネットワーク")]
    [InlineData(@"\\.\C:\写真.png", "ネットワーク")]
    [InlineData("//作り物のサーバ/共有/写真.png", "ネットワーク")]
    [InlineData(@"C:\作り物\秘密.txt", "画像ファイル")]
    public async Task 写真は_ネットワークの道と画像でないファイルを読まずに断る(string path, string expected)
    {
        var client = await ConnectAsync();
        _ = _harness.Approvals.ApproveNextAsync("organize");

        var (isError, text) = await McpHarness.CallAsync(client, "add_modification_image", new { id = "mod-0001", path });

        Assert.True(isError);
        Assert.Contains(expected, text);
        Assert.Equal(0, CommandCount());
    }

    [Fact]
    public async Task 読むだけで許したトークンは_変える道具でつないでいるソフトで許すよう言う()
    {
        var client = await ConnectAsync();
        _ = _harness.Approvals.ApproveNextAsync();

        var (isError, text) = await McpHarness.CallAsync(client, "rename_modification", new { id = "mod-0001", name = "作り物の改変・新" });
        Assert.True(isError);
        Assert.Contains("scopeNotGranted", text);
        Assert.Contains("つないでいるソフト", text);
        Assert.Equal(0, CommandCount());
    }

    [Fact]
    public async Task 表示の設定で隠したアバターの改変は_変えずに断る()
    {
        var client = await ConnectAsync();
        _ = _harness.Approvals.ApproveNextAsync("organize");

        var (isError, text) = await McpHarness.CallAsync(client, "rename_modification", new { id = "mod-0002", name = "作り物の改変・新" });
        Assert.True(isError);
        Assert.Contains("隠している", text);
        Assert.DoesNotContain("作り物の隠した改変", text);

        (isError, text) = await McpHarness.CallAsync(client, "delete_modifications", new { ids = new[] { "mod-0001", "mod-0002" } });
        Assert.True(isError);
        Assert.Equal(0, CommandCount());

        // 隠していない改変は変えられ、答えに写真の名前の欄が付く
        (isError, text) = await McpHarness.CallAsync(client, "rename_modification", new { id = "mod-0001", name = "作り物の改変・新" });
        Assert.False(isError, text);
        Assert.NotNull(Parse(text)["imageNames"]);
    }
}

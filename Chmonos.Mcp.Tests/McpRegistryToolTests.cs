using System.Text.Json.Nodes;
using Chmonos.Core.Models;

namespace Chmonos.Mcp.Tests;

/// <summary>
/// 2026-12-04 に足した道具（docs/spec/mcp-registry.md）：統計を読む・アバターの登録簿・共通素体・ショップのメモ・ファイルのバリエーションを書く。
/// API の命令の口は作り物（何も書かない）なので、ここは道具 → API の道と、許しの種類・表示の設定・引数の断りを見る。書いた中身は API の試験が見る。名前・ID は作り物
/// </summary>
public sealed class McpRegistryToolTests : IAsyncLifetime
{
    private const string AvatarId = "9700010";
    private const string Hash = "DD00000000000000000000000000000000000000000000000000000000000001";

    private readonly McpHarness _harness = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    private async Task<ModelContextProtocol.Client.McpClient> ConnectAsync(IReadOnlyList<string> granted)
    {
        var (storeRoot, port) = await _harness.StartApiAsync("store-a", fill: store =>
        {
            store.Items.SaveAsync(new ItemRecord
            {
                Id = "9700011",
                Booth = new BoothBlock
                {
                    Name = "作り物の服",
                    Shop = new BoothShop { Name = "作り物の店", Subdomain = "sakuhin-mise" },
                    Variations = [new BoothVariation { Id = 21, Name = "通常版", Price = 500 }],
                },
                Local = new LocalBlock { LocalFiles = [new LocalFileRecord { Hash = Hash, SizeBytes = 300, Paths = ["D:/作り物/服.zip"] }] },
            }).GetAwaiter().GetResult();
            store.Avatars.SaveAsync(new AvatarRegistry
            {
                Entries = [new AvatarRegistryEntry { ItemId = AvatarId, BoothName = "作り物のアバター", AvatarOverride = true }],
                BaseGroups = [new AvatarBaseGroup { Name = "作り物の素体" }, new AvatarBaseGroup { Name = "別の素体" }],
            }).GetAwaiter().GetResult();
        });
        _harness.Announce(storeRoot, port, 101);
        var client = await _harness.ConnectAsync(_harness.Options());
        _ = Task.Run(async () => (await _harness.Approvals.NextAsync()).Decision.TrySetResult(new Api.ApiClientDecision(true, granted)));
        return client;
    }

    [Fact]
    public async Task 許された種類で_書き込みの道具がAPIの道へ届く()
    {
        var client = await ConnectAsync([ApiScopes.Edit]);

        var (isError, text) = await McpHarness.CallAsync(client, "update_avatar", new { id = AvatarId, name = "新しい名前", add_aliases = new[] { "べつめい" }, memo = "" });
        Assert.False(isError, text);
        Assert.Equal(["名前", "別名を足す：べつめい", "メモ"], JsonNode.Parse(text)!["changed"]!.AsArray().Select(node => node!.GetValue<string>()));

        (isError, text) = await McpHarness.CallAsync(client, "set_avatar_base", new { avatar_id = AvatarId, base_name = "作り物の素体", action = "set" });
        Assert.False(isError, text);

        // もうある素体を足すと、その素体を返す。仲間の ID（隠したアバターも入り得る）は答えに入れない
        (isError, text) = await McpHarness.CallAsync(client, "edit_avatar_base", new { action = "add", name = "作り物の素体" });
        Assert.False(isError, text);
        Assert.Equal("alreadyThere", JsonNode.Parse(text)!["outcome"]!.GetValue<string>());
        Assert.Null(JsonNode.Parse(text)!["base"]!["members"]);
        Assert.Null(JsonNode.Parse(text)!["base"]!["itemId"]);

        // 画像は PC のファイルを読んで、バイト列で送る（1×1 の作り物の PNG）
        var png = Path.Combine(_harness.Root, "作り物の絵.png");
        File.WriteAllBytes(png, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
        (isError, text) = await McpHarness.CallAsync(client, "edit_avatar_base", new { action = "set_image", name = "作り物の素体", image_path = png });
        Assert.False(isError, text);

        // 変えた先の名前が既にあれば断る（1つにまとめるのは画面で）
        (isError, text) = await McpHarness.CallAsync(client, "edit_avatar_base", new { action = "rename", name = "作り物の素体", new_name = "別の素体" });
        Assert.True(isError);
        Assert.Contains("既にあります", text);

        (isError, text) = await McpHarness.CallAsync(client, "set_shop_memo", new { shop = "sakuhin-mise", memo = "作り物のメモ" });
        Assert.False(isError, text);

        (isError, text) = await McpHarness.CallAsync(client, "set_file_variations", new { item_id = "9700011", variations = new Dictionary<string, long?> { [Hash] = 21 } });
        Assert.False(isError, text);
        Assert.Equal(Hash, JsonNode.Parse(text)!["files"]![0]!["hash"]!.GetValue<string>());

        (isError, text) = await McpHarness.CallAsync(client, "set_file_variations", new { item_id = "9700011", variations = new Dictionary<string, long?> { [Hash] = 99 } });
        Assert.True(isError);
        Assert.Contains("バリエーション 99", text);
    }

    [Fact]
    public async Task 許されていない種類と_隠した商品と_おかしな引数は断る()
    {
        var client = await ConnectAsync([ApiScopes.Organize]);

        var (isError, text) = await McpHarness.CallAsync(client, "update_avatar", new { id = AvatarId, owned = true });
        Assert.True(isError);
        Assert.Contains("許されていません", text);

        // 非表示の商品は、ID を知っていても書かない（API に届く前に断る）
        (isError, text) = await McpHarness.CallAsync(client, "set_file_variations", new { item_id = "9700002", variations = new Dictionary<string, long?> { [Hash] = 21 } });
        Assert.True(isError);
        Assert.Contains("隠している", text);

        (isError, text) = await McpHarness.CallAsync(client, "update_avatar", new { id = AvatarId });
        Assert.True(isError);
        Assert.Contains("1つ以上", text);

        (isError, text) = await McpHarness.CallAsync(client, "edit_avatar_base", new { action = "set_image", name = "作り物の素体", image_path = "画像.txt" });
        Assert.True(isError);
        Assert.Contains("png", text);

        // ネットワークの道は、有るかを見る前に断る（見るだけで別の PC へ繋ぎに行く）
        foreach (var unc in new[] { @"\\作り物のサーバ\共有\画像.png", @"\\?\UNC\作り物のサーバ\共有\画像.png" })
        {
            (isError, text) = await McpHarness.CallAsync(client, "edit_avatar_base", new { action = "set_image", name = "作り物の素体", image_path = unc });
            Assert.True(isError);
            Assert.Contains("ネットワーク", text);
        }
    }

    [Fact]
    public async Task 統計は_隠した商品を数えずに部分ごとに返す()
    {
        var client = await ConnectAsync([]);

        var (isError, text) = await McpHarness.CallAsync(client, "get_stats");
        Assert.False(isError, text);
        var overview = JsonNode.Parse(text)!;
        Assert.Equal(1, overview["ownedCount"]!.GetValue<int>());
        Assert.Equal(300, overview["disk"]!["logicalBytes"]!.GetValue<long>());
        Assert.Null(overview["disk"]!["duplicates"]);

        (isError, text) = await McpHarness.CallAsync(client, "get_stats", new { part = "counts" });
        Assert.False(isError, text);
        Assert.NotNull(JsonNode.Parse(text)!["counts"]!["categories"]);

        (isError, text) = await McpHarness.CallAsync(client, "get_stats", new { part = "all" });
        Assert.True(isError);
    }
}

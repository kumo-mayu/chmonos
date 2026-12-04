using System.Text.Json.Nodes;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.Mcp.Tests;

/// <summary>
/// 設定の「つないでいるソフト」で人が通訳に許した「AI に見せる」（docs/spec/mcp.md「表示の設定」・ユーザ判断 2026-12-04）。
/// 非表示と R-18 は別々に許し、許した分だけ伏せない。許しは控えの行にあり、通訳は呼び出しのたびに <c>GET /v1/clients/me</c> で読む。
/// 試験は控えのファイルを直に書く（設定の画面の <c>UiCommand.ChangeApiClients</c> と同じファイル。台は見張りを止めているので、読み直しを待たずに効くかも見る）
/// </summary>
public sealed class McpAiShowTests : IAsyncLifetime
{
    private readonly McpHarness _harness = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    private static JsonNode Parse(string text) => JsonNode.Parse(text)!;

    /// <summary>
    /// 台の3件（帽子・非表示の靴 9700002・R-18 の服 9700003）に、非表示かつ R-18 の 9700004 と、
    /// その3件を対応アバターに持つ見せてよい 9700005 を足す（参照を落とすか・残すかを見る）
    /// </summary>
    private static void Fill(DataStore store)
    {
        store.Items.SaveAsync(new ItemRecord
        {
            Id = "9700004",
            Booth = new BoothBlock { Name = "作り物の隠した大人の靴", IsAdult = true },
            Local = new LocalBlock { IsHidden = true },
        }).GetAwaiter().GetResult();
        store.Items.SaveAsync(new ItemRecord
        {
            Id = "9700005",
            Booth = new BoothBlock { Name = "作り物の対応服" },
            Local = new LocalBlock
            {
                Avatars =
                [
                    new AvatarLink { AvatarItemId = "9700001", Confirmed = true },
                    new AvatarLink { AvatarItemId = "9700002", Confirmed = true },
                    new AvatarLink { AvatarItemId = "9700003", Confirmed = true },
                    new AvatarLink { AvatarItemId = "9700004", Confirmed = true },
                ],
            },
        }).GetAwaiter().GetResult();
    }

    /// <summary>R-18 を表示しない設定で立て、通訳を許し、最初の呼び出しを済ませる（許しの行ができる）。</summary>
    private async Task<(ModelContextProtocol.Client.McpClient Client, DataStore Store)> ConnectAsync()
    {
        var (storeRoot, port) = await _harness.StartApiAsync("store-a", showAdult: false, fill: Fill);
        _harness.Announce(storeRoot, port, 101);
        var client = await _harness.ConnectAsync(_harness.Options());
        _ = _harness.Approvals.ApproveNextAsync();
        var (isError, text) = await McpHarness.CallAsync(client, "search_items");
        Assert.False(isError, text);
        return (client, new DataStore(new AppPaths(storeRoot)));
    }

    /// <summary>設定の画面が書くのと同じく、控えの行に許しを書く（見張りは止めてあり、索引は読み直さない）。</summary>
    private static Task AllowAsync(DataStore store, bool hidden, bool adult)
        => store.ApiClients.UpdateAsync(list => list with
        {
            Clients = list.Clients.Select(client => client with { ShowHiddenToAi = hidden, ShowAdultToAi = adult }).ToList(),
        });

    private static IReadOnlyList<string> Visible(bool hidden, bool adult)
    {
        var ids = new List<string> { "9700001" };
        if (hidden)
        {
            ids.Add("9700002");
        }

        if (adult)
        {
            ids.Add("9700003");
        }

        if (hidden && adult)
        {
            ids.Add("9700004");
        }

        return ids;
    }

    /// <summary>検索・商品1件・参照（対応アバター）・統計のどれでも、許した分だけが見え、許さない分は伏せる。</summary>
    private static async Task AssertShownAsync(ModelContextProtocol.Client.McpClient client, bool hidden, bool adult)
    {
        var visible = Visible(hidden, adult);

        var (isError, text) = await McpHarness.CallAsync(client, "search_items", new { sort = "id:asc" });
        Assert.False(isError, text);
        Assert.Equal([.. visible, "9700005"], Parse(text)["items"]!.AsArray().Select(item => item!["id"]!.GetValue<string>()));

        (isError, text) = await McpHarness.CallAsync(client, "search_items", new { query = "対応服" });
        Assert.False(isError, text);
        var summary = Parse(text);
        Assert.Equal(visible, summary["items"]!.AsArray().Single()!["avatarIds"]!.AsArray().Select(id => id!.GetValue<string>()).Order(StringComparer.Ordinal));
        Assert.Equal(4 - visible.Count, summary["omittedByDisplaySettings"]?.GetValue<int>() ?? 0);

        (isError, text) = await McpHarness.CallAsync(client, "get_item", new { id = "9700005" });
        Assert.False(isError, text);
        Assert.Equal(visible, Parse(text)["compatibleAvatars"]!.AsArray().Select(avatar => avatar!["avatarId"]!.GetValue<string>()).Order(StringComparer.Ordinal));

        foreach (var id in new[] { "9700002", "9700003", "9700004" })
        {
            (isError, text) = await McpHarness.CallAsync(client, "get_item", new { id });
            Assert.True(visible.Contains(id) != isError, $"{id}: {text}");
            (isError, text) = await McpHarness.CallAsync(client, "get_item_description", new { id });
            Assert.True(visible.Contains(id) != isError, $"{id}: {text}");
        }

        // 統計の注は、数えなかった物だけを言う（両方見せるなら注は無い）
        (isError, text) = await McpHarness.CallAsync(client, "get_stats");
        Assert.False(isError, text);
        var note = Parse(text)["note"]?.GetValue<string>() ?? string.Empty;
        Assert.Equal(!hidden, note.Contains("非表示"));
        Assert.Equal(!adult, note.Contains("R-18"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task 許した分だけ伏せず_許さない分は今まで通り伏せる(bool hidden, bool adult)
    {
        var (client, store) = await ConnectAsync();
        await AllowAsync(store, hidden, adult);
        await AssertShownAsync(client, hidden, adult);
    }

    [Fact]
    public async Task 許しを外した直後の呼び出しから伏せに戻る()
    {
        var (client, store) = await ConnectAsync();
        await AllowAsync(store, true, true);
        await AssertShownAsync(client, true, true);

        await AllowAsync(store, false, false);
        await AssertShownAsync(client, false, false);
    }

    [Fact]
    public async Task 許しの控えが読めなければ伏せる()
    {
        var (client, store) = await ConnectAsync();
        await AllowAsync(store, true, true);

        // 手で壊した控え：API は誰も許していないとして答える（動いている API の索引は古いままトークンを通す）
        await File.WriteAllTextAsync(store.Paths.ApiClientsFile, "{ \"version\": 1, \"clients\": [ { \"showHiddenToAi\": true, ");
        await AssertShownAsync(client, false, false);
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// 統計を読む道（GET /v1/stats。2026-12-04）：作り物の商品で、ディスクの使用量・重複・件数が合うか。非表示を外す引数で集計の範囲が変わるか。
/// 数え方そのものは Core の統計の試験が見る。ここは API の写しから同じ集計を通して、約束の名前で返すか。名前・ID・場所は作り物
/// </summary>
public sealed class ApiStatsTests : IAsyncLifetime
{
    private const string Token = "stats-token-0123456789abcdef";
    private const string Same = "CC00000000000000000000000000000000000000000000000000000000000001";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private WebApplication? _app;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var store = new DataStore(new AppPaths(_root));
        JsonStore.Write(store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true });

        // 同じ中身のファイルを2つの商品が別の場所に持つ（重複1組・空くのは1つ分）。片方は非表示。もう1つは情報だけ（所持していない）
        await store.Items.SaveAsync(new ItemRecord
        {
            Id = "9630001",
            Booth = new BoothBlock { Name = "作り物の服", Category = new BoothCategory { Id = 1, Name = "3D衣装" } },
            Local = new LocalBlock { LocalFiles = [new LocalFileRecord { Hash = Same, SizeBytes = 1000, Paths = ["D:/作り物/服.zip"] }] },
        });
        await store.Items.SaveAsync(new ItemRecord
        {
            Id = "9630002",
            Booth = new BoothBlock { Name = "作り物の服の写し", Category = new BoothCategory { Id = 1, Name = "3D衣装" } },
            Local = new LocalBlock { IsHidden = true, LocalFiles = [new LocalFileRecord { Hash = Same, SizeBytes = 1000, Paths = ["E:/作り物/服.zip"] }] },
        });
        await store.Items.SaveAsync(new ItemRecord { Id = "9630003", Booth = new BoothBlock { Name = "作り物の靴" } });

        (_app, _, _) = await ApiHost.BuildAsync(new ApiHostOptions(_root, 0, Token, [], Watch: false, Store: store));
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{new Uri(_app.Urls.Single()).Port}") };
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private async Task<JsonElement> StatsAsync(string query = "")
    {
        using var response = await _client.GetAsync("/v1/stats" + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    [Fact]
    public async Task 既定は全部を数え_同じ中身の写しを重複として返す()
    {
        var stats = await StatsAsync();
        Assert.Equal(2, stats.GetProperty("ownedCount").GetInt32());
        Assert.Equal(3, stats.GetProperty("knownCount").GetInt32());

        var disk = stats.GetProperty("disk");
        Assert.Equal(1000, disk.GetProperty("logicalBytes").GetInt64());
        Assert.Equal(2000, disk.GetProperty("physicalBytes").GetInt64());
        Assert.Equal(1000, disk.GetProperty("reclaimableBytes").GetInt64());
        var duplicate = Assert.Single(disk.GetProperty("duplicates").EnumerateArray());
        Assert.Equal("sameFile", duplicate.GetProperty("kind").GetString());
        Assert.True(duplicate.GetProperty("crossesItems").GetBoolean());
        Assert.Equal(["9630001", "9630002"], duplicate.GetProperty("places").EnumerateArray().Select(place => place.GetProperty("itemId").GetString()).Order());

        var category = Assert.Single(stats.GetProperty("counts").GetProperty("categories").EnumerateArray());
        Assert.Equal("3D衣装", category.GetProperty("label").GetString());
        Assert.Equal(2, category.GetProperty("itemCount").GetInt32());

        // 積み残しは全商品で数える（タグの無い3件・非表示1件・決まっていないファイルの記録は無い）
        var backlog = stats.GetProperty("backlog");
        Assert.Equal(3, backlog.GetProperty("needsUserTagCount").GetInt32());
        Assert.Equal(1, backlog.GetProperty("hiddenCount").GetInt32());
        Assert.Equal(0, backlog.GetProperty("unresolvedCount").GetInt32());
    }

    [Fact]
    public async Task 非表示を外すと_その商品の容量と重複が抜ける()
    {
        var stats = await StatsAsync("?includeHidden=false");
        Assert.False(stats.GetProperty("scope").GetProperty("includeHidden").GetBoolean());
        Assert.Equal(1, stats.GetProperty("ownedCount").GetInt32());
        Assert.Equal(1000, stats.GetProperty("disk").GetProperty("physicalBytes").GetInt64());
        Assert.Empty(stats.GetProperty("disk").GetProperty("duplicates").EnumerateArray());

        // 範囲ごとに作り直す（前の範囲の答えを使い回さない）
        Assert.Equal(2, (await StatsAsync()).GetProperty("ownedCount").GetInt32());
    }
}

using System.Text.Json.Nodes;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.Mcp.Tests;

/// <summary>最近・フォルダ・除外・未特定・変換の組を読む道具（docs/spec/mcp-internal-lists.md）。隠した商品（台の 9700002）に触れる行を落とすかを見る。名前・ID は作り物</summary>
public sealed class McpInternalListToolTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Day = new(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(9));

    private readonly McpHarness _harness = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    private async Task<ModelContextProtocol.Client.McpClient> ConnectAsync(Action<DataStore> fill)
    {
        var (storeRoot, port) = await _harness.StartApiAsync("store-a", fill: fill);
        _harness.Announce(storeRoot, port, 101);
        var client = await _harness.ConnectAsync(_harness.Options());
        _ = _harness.Approvals.ApproveNextAsync();
        return client;
    }

    private static async Task<JsonNode> ReadAsync(ModelContextProtocol.Client.McpClient client, string tool, object? args = null)
    {
        var (isError, text) = await McpHarness.CallAsync(client, tool, args);
        Assert.False(isError, text);
        Assert.True(text.Length <= AnswerShaper.MaxAnswerChars);
        return JsonNode.Parse(text)!;
    }

    private static IEnumerable<string> Values(JsonNode answer, string key) => answer["items"]!.AsArray().Select(row => row![key]!.GetValue<string>());

    private static UnresolvedFile Unresolved(int number, IReadOnlyList<string>? candidates = null, IReadOnlyList<string>? samePath = null, BoothNotFoundNote? note = null) => new()
    {
        Hash = number.ToString("X64"),
        Paths = [$"D:/作り物/{number:D5}.zip"],
        SizeBytes = 10,
        ModifiedAtUtc = Day,
        FirstSeenAt = Day,
        ZoneHostUrl = "https://example.invalid/file?signature=himitsu",
        ZoneReferrerUrl = "https://example.invalid/himitsu",
        CandidateItemIds = candidates ?? [],
        SamePathItemIds = samePath ?? [],
        NotOnBooth = note,
    };

    [Fact]
    public async Task 最近は種類ごとに新しい順で_隠した商品は出さない()
    {
        var client = await ConnectAsync(store => JsonStore.Write(store.Paths.RecentFile, new RecentLog
        {
            Entries =
            [
                // 時差が違うので、文字列で比べると順が逆になる
                new RecentEntry { ItemId = "9700001", ViewedAt = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(9)) },
                new RecentEntry { ItemId = "9700003", ViewedAt = new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.Zero), UsedAt = Day },
                new RecentEntry { ItemId = "9700002", ViewedAt = Day, UsedAt = Day },
            ],
        }));

        var answer = await ReadAsync(client, "list_recent");
        Assert.Equal(["9700003", "9700001"], Values(answer, "itemId"));
        Assert.Equal(1, answer["omittedByDisplaySettings"]!.GetValue<int>());
        Assert.Equal(["9700003"], Values(await ReadAsync(client, "list_recent", new { kind = "used" }), "itemId"));

        var (isError, _) = await McpHarness.CallAsync(client, "list_recent", new { kind = "opened" });
        Assert.True(isError);
    }

    [Fact]
    public async Task フォルダは名前と場所と見つからない物で絞れ_隠した商品は出さない()
    {
        var client = await ConnectAsync(store =>
        {
            foreach (var (id, hidden, missing) in new[] { ("9700021", false, false), ("9700022", false, true), ("9700023", true, true) })
            {
                store.Items.SaveAsync(new ItemRecord
                {
                    Id = id,
                    Booth = new BoothBlock { Name = "作り物の" + id },
                    Local = new LocalBlock
                    {
                        IsHidden = hidden,
                        LocalFolders = [new LocalFolderRecord { Path = "D:/作り物/" + id, MissingSince = missing ? Day : null }],
                    },
                }).GetAwaiter().GetResult();
            }
        });

        var answer = await ReadAsync(client, "list_folders");
        Assert.Equal(["9700021", "9700022"], Values(answer, "itemId"));
        Assert.Equal(1, answer["omittedByDisplaySettings"]!.GetValue<int>());
        Assert.Equal(["9700022"], Values(await ReadAsync(client, "list_folders", new { missing_only = true }), "itemId"));
        Assert.Equal(["9700021"], Values(await ReadAsync(client, "list_folders", new { query = "9700021" }), "itemId"));
    }

    [Fact]
    public async Task 未特定は隠した商品に触れる行を落とし_ダウンロード元のURLを渡さない()
    {
        var client = await ConnectAsync(store => JsonStore.Write(store.Paths.UnresolvedFile, new List<UnresolvedFile>
        {
            Unresolved(1, candidates: ["9700001"]),
            Unresolved(2, candidates: ["9700001", "9700002"]),
            Unresolved(3, samePath: ["9700002"]),
            Unresolved(4, note: new BoothNotFoundNote { ItemId = "9700002", CheckedAt = Day }),
        }));

        var answer = await ReadAsync(client, "list_unresolved_files");
        Assert.Equal([1.ToString("X64")], Values(answer, "hash"));
        Assert.Equal(3, answer["omittedByDisplaySettings"]!.GetValue<int>());
        Assert.DoesNotContain("himitsu", answer.ToJsonString());
    }

    [Fact]
    public async Task 未特定と除外は_続きの印をたどると抜けも重なりも無く全部読める()
    {
        // 1件およそ300字。100件頼むと上限の8,000字を超え、件数を減らして引き直す道を通る
        var client = await ConnectAsync(store =>
        {
            JsonStore.Write(store.Paths.UnresolvedFile, Enumerable.Range(1, 130).Select(number => Unresolved(number)).ToList());
            JsonStore.Write(store.Paths.ExcludedFile, Enumerable.Range(1, 130)
                .Select(number => new ExcludedEntry { Hash = number.ToString("X64"), Paths = [$"D:/作り物/{number:D5}.zip"], ExcludedAt = Day.AddMinutes(number) }).ToList());
        });

        foreach (var tool in new[] { "list_unresolved_files", "list_excluded_files" })
        {
            var seen = new List<string>();
            string? cursor = null;
            do
            {
                var answer = await ReadAsync(client, tool, new { cursor, limit = 100 });
                Assert.Equal(130, answer["total"]!.GetValue<int>());
                seen.AddRange(Values(answer, "hash"));
                cursor = answer["nextCursor"]?.GetValue<string>();
            }
            while (cursor is not null && seen.Count <= 130);

            Assert.Equal(130, seen.Count);
            Assert.Equal(130, seen.Distinct().Count());
        }
    }

    [Fact]
    public async Task 変換の組は_隠したアバターと_見せてよい仲間のいない素体の組を落とす()
    {
        var client = await ConnectAsync(store =>
        {
            store.Avatars.SaveAsync(new AvatarRegistry
            {
                Entries =
                [
                    new AvatarRegistryEntry { ItemId = "9700001", BoothName = "作り物の帽子", AvatarOverride = true, BaseName = "見せる素体" },
                    new AvatarRegistryEntry { ItemId = "9700002", BoothName = "作り物の隠した靴", AvatarOverride = true, BaseName = "隠れる素体" },
                ],
                BaseGroups = [new AvatarBaseGroup { Name = "見せる素体" }, new AvatarBaseGroup { Name = "隠れる素体" }],
            }).GetAwaiter().GetResult();
            JsonStore.Write(store.Paths.ConversionPairsFile, new ConversionPairFile
            {
                Pairs =
                [
                    new ConversionPair { From = ConversionEnd.Avatar("9700001"), To = ConversionEnd.Base("見せる素体"), Tool = "残る組" },
                    new ConversionPair { From = ConversionEnd.Avatar("9700001"), To = ConversionEnd.Avatar("9700002"), Tool = "先を隠した組" },
                    new ConversionPair { From = ConversionEnd.Base("隠れる素体"), To = ConversionEnd.Avatar("9700001"), Tool = "素体を隠した組" },
                ],
            });
        });

        var answer = await ReadAsync(client, "list_conversion_pairs");
        Assert.Equal(["残る組"], Values(answer, "tool"));
        Assert.Equal(2, answer["omittedByDisplaySettings"]!.GetValue<int>());
        Assert.DoesNotContain("隠れる素体", answer.ToJsonString());
    }
}

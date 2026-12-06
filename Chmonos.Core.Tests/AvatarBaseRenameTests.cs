using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Xunit;

namespace Chmonos.Core.Tests;

/// <summary>
/// 共通素体の名前の変更が統合になるときの見分けと、確認に出す数（ユーザ判断 2026-09-29：確認なしで統合されていた）。
/// </summary>
public class AvatarBaseRenameTests : IDisposable
{
    private readonly string _root;
    private readonly DataStore _store;
    private readonly AvatarService _service;

    public AvatarBaseRenameTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "bam-baserename-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(_root);
        paths.EnsureCreated();
        _store = new DataStore(paths);
        _service = new AvatarService(_store);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void AnotherBasesNameIsAMerge()
        => Assert.Equal("素体B", AvatarBaseRename.MergeTarget(["素体A", "素体B"], "素体A", "素体B"));

    /// <summary>統合の判定は Core の改名と同じく、大文字小文字と前後の空白を見ない。統合先は一覧にある方の書き方で返す。</summary>
    [Fact]
    public void IgnoresCaseAndSurroundingSpacesLikeTheRename()
        => Assert.Equal("Base B", AvatarBaseRename.MergeTarget(["Base A", "Base B"], "Base A", "  base b "));

    [Fact]
    public void ANewNameIsNotAMerge()
        => Assert.Null(AvatarBaseRename.MergeTarget(["素体A", "素体B"], "素体A", "素体C"));

    /// <summary>大文字小文字だけを変えるのは自分自身の名前の変更で、統合ではない（確認を出さない）。</summary>
    [Fact]
    public void ChangingOnlyTheCaseIsNotAMerge()
        => Assert.Null(AvatarBaseRename.MergeTarget(["base a", "素体B"], "base a", "Base A"));

    /// <summary>
    /// 確認に出す商品の数（<see cref="AvatarService.CountItemsUsingBaseAsync"/>）が、統合で書き換わる商品の数と一致する。
    /// 所属のアバターも統合先へ移る。
    /// </summary>
    [Fact]
    public async Task TheCountShownBeforeMergingIsWhatTheMergeRewrites()
    {
        await _store.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries =
            [
                new AvatarRegistryEntry { ItemId = "1", BoothName = "アバター1", BaseName = "素体A" },
                new AvatarRegistryEntry { ItemId = "2", BoothName = "アバター2", BaseName = "素体B" },
            ],
            BaseGroups = [new AvatarBaseGroup { Name = "素体A" }, new AvatarBaseGroup { Name = "素体B" }],
        });

        await SaveItemAsync("10", "素体A");
        await SaveItemAsync("11", "素体A");
        await SaveItemAsync("12", "素体B");

        var shown = await _service.CountItemsUsingBaseAsync("素体A");
        var rewritten = await _service.RenameBaseAsync("素体A", "素体B");

        Assert.Equal(2, shown);
        Assert.Equal(shown, rewritten);
        Assert.Equal(3, await _service.CountItemsUsingBaseAsync("素体B"));

        var registry = _store.Avatars.Load();
        Assert.All(registry.Entries, entry => Assert.Equal("素体B", entry.BaseName));
        Assert.DoesNotContain(registry.BaseGroups, group => group.Name == "素体A");
    }

    /// <summary>
    /// 消した素体と同じ名前に改名すると、消した行へ吸い込まれず、名前を引き継いで一覧に残る（ユーザ判断 2026-09-29）。
    /// 前は消した行へ統合され、改名した素体が一覧から消えた。所属と商品の宣言も新しい名前で残る
    /// </summary>
    [Fact]
    public async Task RenamingToADeletedBasesNameTakesOverTheName()
    {
        await _store.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries = [new AvatarRegistryEntry { ItemId = "1", BoothName = "アバター1", BaseName = "素体A" }],
            BaseGroups =
            [
                new AvatarBaseGroup { Name = "素体A", IsManual = true },
                new AvatarBaseGroup { Name = "消した素体", Rejected = true },
            ],
        });
        await SaveItemAsync("10", "素体A");

        await _service.RenameBaseAsync("素体A", "消した素体");

        var registry = _store.Avatars.Load();
        var group = Assert.Single(registry.BaseGroups, group => group.Name == "消した素体");
        Assert.False(group.Rejected);
        Assert.True(group.IsManual);
        Assert.DoesNotContain(registry.BaseGroups, group => group.Name == "素体A");
        Assert.Equal("消した素体", Assert.Single(registry.Entries).BaseName);
        Assert.Equal(1, await _service.CountItemsUsingBaseAsync("消した素体"));
    }

    /// <summary>確認の窓は一覧に出ている素体の名前だけで見分けるので、消した素体の名前は統合と数えない。</summary>
    [Fact]
    public void ADeletedBasesNameIsNotAMergeWhenOnlyListedNamesArePassed()
        => Assert.Null(AvatarBaseRename.MergeTarget(["素体A"], "素体A", "消した素体"));

    /// <summary>
    /// 改名は、対応の宣言だけでなく、バリエーションの対応・変換のつなぎ先・新しい版の向き先も書き換える（洗い出し 2026-11-10・D2）。
    /// 前は対応の宣言だけで、改名すると変換経由が黙って効かなくなった。宣言を持たず、ほかの欄だけで名指ししている商品も書き換える
    /// </summary>
    [Fact]
    public async Task RenamingRewritesTheVariationConversionAndUpdateTargetsToo()
    {
        await _store.Avatars.SaveAsync(new AvatarRegistry { BaseGroups = [new AvatarBaseGroup { Name = "素体A" }] });
        await _store.Items.SaveAsync(new ItemRecord
        {
            Id = "10",
            Booth = new BoothBlock(),
            Local = ReferencingEverywhere("素体A"),
        });

        Assert.Equal(1, await _service.CountItemsUsingBaseAsync("素体A"));
        Assert.Equal(1, await _service.RenameBaseAsync("素体A", "素体C"));

        var local = (await _store.Items.LoadAsync("10"))!.Local;
        Assert.Equal(["素体C"], local.VariationTargets[0].Bases);
        Assert.Equal(["素体C"], local.VariationTargets[0].RejectedBases!);
        Assert.Equal(["素体C"], local.DetectedVariationTargets[0].Bases);
        Assert.Equal("素体C", Assert.Single(local.Conversion!.Targets).BaseName);
        Assert.Equal(["素体C"], local.ContentUpdate!.ForBases!);
    }

    /// <summary>削除は、その素体だけを向き先にしていたバリエーションの行と、変換のつなぎ先を消す（対応の宣言から消すのと同じ）。</summary>
    [Fact]
    public async Task DeletingRemovesTheBaseFromTheVariationAndConversionTargets()
    {
        await _store.Avatars.SaveAsync(new AvatarRegistry { BaseGroups = [new AvatarBaseGroup { Name = "素体A" }] });
        await _store.Items.SaveAsync(new ItemRecord
        {
            Id = "10",
            Booth = new BoothBlock(),
            Local = ReferencingEverywhere("素体A") with { ContentUpdate = null },
        });

        Assert.Equal(1, await _service.DeleteBaseAsync("素体A"));

        var local = (await _store.Items.LoadAsync("10"))!.Local;
        Assert.Empty(local.DetectedVariationTargets);
        Assert.Null(local.Conversion);

        // 外した記録からも消えた名前を外す。向き先も外した物も無くなった行は持たない
        Assert.Empty(local.VariationTargets);
    }

    /// <summary>
    /// 統合しない改名（API の道）は、改名先が既にあれば登録簿・商品の記録を何も書き換えずに null で止める（Codex の点検 2026-12-06・1件目）。
    /// 消した印の付いた同名の行も「既にある」に数える（API の入口の確かめと同じ答え）。大文字小文字だけの改名とまだ無い名前は通す
    /// </summary>
    [Fact]
    public async Task RenamingWithoutMergeStopsWithoutWritingWhenTheNameIsTaken()
    {
        await _store.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries =
            [
                new AvatarRegistryEntry { ItemId = "1", BoothName = "アバター1", BaseName = "素体A" },
                new AvatarRegistryEntry { ItemId = "2", BoothName = "アバター2", BaseName = "素体B" },
            ],
            BaseGroups =
            [
                new AvatarBaseGroup { Name = "素体A" },
                new AvatarBaseGroup { Name = "素体B" },
                new AvatarBaseGroup { Name = "消した素体", Rejected = true },
            ],
        });
        await SaveItemAsync("10", "素体A");
        var registryBefore = File.ReadAllText(_store.Paths.AvatarRegistryFile);
        var itemBefore = File.ReadAllText(_store.Paths.ItemFile("10"));

        Assert.Null(await _service.RenameBaseWithoutMergeAsync("素体A", " 素体b "));
        Assert.Null(await _service.RenameBaseWithoutMergeAsync("素体A", "消した素体"));
        Assert.Equal(registryBefore, File.ReadAllText(_store.Paths.AvatarRegistryFile));
        Assert.Equal(itemBefore, File.ReadAllText(_store.Paths.ItemFile("10")));

        Assert.Equal(1, await _service.RenameBaseWithoutMergeAsync("素体A", "素体a"));
        Assert.Equal(1, await _service.RenameBaseWithoutMergeAsync("素体a", "素体C"));
        var registry = _store.Avatars.Load();
        Assert.Equal(["消した素体", "素体B", "素体C"], registry.BaseGroups.Select(group => group.Name).Order(StringComparer.Ordinal));
        Assert.Equal("素体C", registry.Entries.Single(entry => entry.ItemId == "1").BaseName);
    }

    private static LocalBlock ReferencingEverywhere(string baseName) => new()
    {
        VariationTargets = [new VariationTarget { VariationId = 1, Bases = [baseName], RejectedBases = [baseName] }],
        DetectedVariationTargets = [new VariationTarget { VariationId = 1, Bases = [baseName] }],
        Conversion = new ConversionSetting
        {
            Targets = [new ConversionTarget { BaseName = baseName, Forward = true, Confirmed = true }],
        },
        ContentUpdate = new ContentUpdate { FoundAt = DateTimeOffset.UnixEpoch, ForBases = [baseName] },
    };

    private async Task SaveItemAsync(string id, string baseName)
        => await _store.Items.SaveAsync(new ItemRecord
        {
            Id = id,
            Booth = new BoothBlock(),
            Local = new LocalBlock { AvatarBases = [new AvatarBaseLink { BaseName = baseName, Confirmed = true }] },
        });
}

using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Xunit;

namespace Chmonos.Core.Tests;

/// <summary>
/// 無料のバリエーションのダウンロードの ID と、手元のファイルのダウンロード元の記録が合えば、そのバリエーションを付ける
/// （ユーザ判断 2026-12-02「合えば自動で付ける」「購入の行も足す」。<c>Services/FreeDownloadVariations</c>）。
/// 保存の口を通して見る（取り直し＝<c>ChangeBoothAsync</c>・ファイルを足す＝<c>ChangeLocalAsync</c>）。値は作り物
/// </summary>
public class FreeDownloadVariationsTests : IDisposable
{
    private const string ItemId = "9800001";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-free-download-tests", Guid.NewGuid().ToString("N"));

    private readonly DataStore _store;

    public FreeDownloadVariationsTests()
    {
        _store = new DataStore(new AppPaths(_root));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private static BoothVariation Variation(long id, string name, int price = 0, params long[] downloadables)
        => new() { Id = id, Name = name, Price = price, DownloadableIds = downloadables.Length == 0 ? null : downloadables };

    private static LocalFileRecord File(string hash, long? downloadableId, long? variationId = null)
        => new()
        {
            Hash = hash.PadLeft(64, '0'),
            Paths = [$"D:/files/{hash}.zip"],
            SizeBytes = 1,
            VariationId = variationId,
            DownloadSource = downloadableId is null ? null : new DownloadSource { DownloadableId = downloadableId },
        };

    private async Task SeedAsync(IReadOnlyList<BoothVariation> variations, IReadOnlyList<LocalFileRecord> files, IReadOnlyList<Purchase>? purchases = null)
        => await _store.Items.SaveAsync(new ItemRecord
        {
            Id = ItemId,
            Booth = new BoothBlock { Name = "作り物の無料素材", Variations = variations },
            Local = new LocalBlock { LocalFiles = files, Purchases = purchases ?? [] },
        });

    /// <summary>ふつうの取り直しで ID が初めて入った（前の版で取った商品は ID を持っていない）。</summary>
    private Task RefetchAsync(params BoothVariation[] variations)
        => _store.Items.ChangeBoothAsync(ItemId, booth => booth with { Variations = variations });

    private async Task<LocalBlock> LocalAsync() => (await _store.Items.LoadAsync(ItemId))!.Local;

    [Fact]
    public async Task 取り直しでIDが入ると_合うファイルにバリエーションと0円の購入の行を付ける()
    {
        await SeedAsync([Variation(101, "Aちゃん用"), Variation(102, "Bちゃん用")], [File("a", 5001), File("b", 5002), File("c", null)]);

        await RefetchAsync(Variation(101, "Aちゃん用", 0, 5001), Variation(102, "Bちゃん用", 0, 5009));

        var local = await LocalAsync();
        Assert.Equal([101L, null, null], local.LocalFiles.Select(file => file.VariationId));
        var purchase = Assert.Single(local.Purchases);
        Assert.Equal((101L, 0, PurchaseKind.ForSelf, "Aちゃん用"), (purchase.VariationId!.Value, purchase.Price!.Value, purchase.Kind, purchase.NameSnapshot));
    }

    [Fact]
    public async Task 人が外した物は_同じ中身の取り直しで付け直さない()
    {
        await SeedAsync([Variation(101, "Aちゃん用")], [File("a", 5001)]);
        await RefetchAsync(Variation(101, "Aちゃん用", 0, 5001));
        Assert.Equal(101, (await LocalAsync()).LocalFiles[0].VariationId);

        await _store.Items.ChangeLocalAsync(ItemId, local => local with { LocalFiles = [local.LocalFiles[0] with { VariationId = null }] }, [LocalField.LocalFiles]);
        await RefetchAsync(Variation(101, "Aちゃん用", 0, 5001));

        Assert.Null((await LocalAsync()).LocalFiles[0].VariationId);
    }

    [Fact]
    public async Task 付いている物は変えず_購入の行も重ねない()
    {
        await SeedAsync([Variation(101, "Aちゃん用"), Variation(102, "Bちゃん用")], [File("a", 5001, variationId: 102), File("b", 5002)],
            [new Purchase { VariationId = 101, Price = 0 }]);

        await RefetchAsync(Variation(101, "Aちゃん用", 0, 5001, 5002), Variation(102, "Bちゃん用"));

        var local = await LocalAsync();
        Assert.Equal([102L, 101L], local.LocalFiles.Select(file => file.VariationId!.Value));
        Assert.Single(local.Purchases);
    }

    [Fact]
    public async Task 同じIDが2つのバリエーションに出たら付けない()
    {
        await SeedAsync([Variation(101, "Aちゃん用"), Variation(102, "セット")], [File("a", 5001)]);

        await RefetchAsync(Variation(101, "Aちゃん用", 0, 5001), Variation(102, "セット", 0, 5001));

        var local = await LocalAsync();
        Assert.Null(local.LocalFiles[0].VariationId);
        Assert.Empty(local.Purchases);
    }

    /// <summary>足す購入の行は0円なので、値段の付いたバリエーションには付けない（BOOTH は有料に ID を出さないが、その守り）。</summary>
    [Fact]
    public async Task 値段の付いたバリエーションには付けない()
    {
        await SeedAsync([Variation(101, "有料版", 500)], [File("a", 5001)]);

        await RefetchAsync(Variation(101, "有料版", 500, 5001));

        Assert.Null((await LocalAsync()).LocalFiles[0].VariationId);
    }

    [Fact]
    public async Task IDを持つ商品に_新しくファイルを足すと付ける()
    {
        await SeedAsync([Variation(101, "Aちゃん用", 0, 5001)], [File("a", null)]);

        await _store.Items.ChangeLocalAsync(ItemId, local => local with { LocalFiles = [.. local.LocalFiles, File("b", 5001)] }, [LocalField.LocalFiles]);

        var local = await LocalAsync();
        Assert.Equal([null, 101L], local.LocalFiles.Select(file => file.VariationId));
        Assert.Single(local.Purchases);
    }

    [Fact]
    public async Task 人が外した物は_新しい版のファイルが足された取り直しでも付け直さない()
    {
        await SeedAsync([Variation(101, "Aちゃん用")], [File("a", 5001)]);
        await RefetchAsync(Variation(101, "Aちゃん用", 0, 5001));
        await _store.Items.ChangeLocalAsync(ItemId, local => local with { LocalFiles = [local.LocalFiles[0] with { VariationId = null }] }, [LocalField.LocalFiles]);

        await RefetchAsync(Variation(101, "Aちゃん用", 0, 5001, 5003));

        Assert.Null((await LocalAsync()).LocalFiles[0].VariationId);
    }
}

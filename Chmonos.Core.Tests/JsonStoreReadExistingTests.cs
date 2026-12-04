using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Xunit;

namespace Chmonos.Core.Tests;

/// <summary>
/// 在ると分かっているファイルを読む道（<see cref="JsonStore.ReadExistingAsync{T}"/>。商品の全件の読み込みが通る）。
/// 在るかを問わずに開くので、無い・開けない時の扱いが <see cref="JsonStore.ReadAsync{T}"/> と同じかを確かめる。
/// </summary>
public sealed class JsonStoreReadExistingTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bam-json-existing-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_directory, "1.json");

    public JsonStoreReadExistingTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        JsonStore.s_openForTest.Value = null;
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public async Task いつもの読み方と同じ物を読む()
    {
        // 溜めの大きさの境目を跨ぐよう、長い説明を持たせる
        var item = new ItemRecord { Id = "1", Booth = new BoothBlock { Name = "商品", Description = new string('あ', 50_000) } };
        JsonStore.Write(FilePath, item);

        var read = await JsonStore.ReadExistingAsync<ItemRecord>(FilePath);

        Assert.Equal(JsonStore.Read<ItemRecord>(FilePath)!.Booth.Description, read!.Booth.Description);
        Assert.Equal("商品", read.Booth.Name);
    }

    [Fact]
    public async Task 無ければ_いつもの読み方と同じく無いとして返す()
    {
        Assert.Null(await JsonStore.ReadExistingAsync<ItemRecord>(FilePath));
    }

    [Fact]
    public async Task 開くのが一瞬拒否されても_待って開き直して読める()
    {
        JsonStore.Write(FilePath, new ItemRecord { Id = "1", Booth = new BoothBlock { Name = "商品" } });
        var opens = 0;
        JsonStore.s_openForTest.Value = path =>
        {
            if (++opens <= 2)
            {
                throw new UnauthorizedAccessException("作り物：消された物");
            }

            return JsonStore.OpenShared(path);
        };

        Assert.Equal("商品", (await JsonStore.ReadExistingAsync<ItemRecord>(FilePath))!.Booth.Name);
        Assert.Equal(3, opens);
    }

    [Fact]
    public async Task 壊れていれば_いつもの読み方と同じく投げる()
    {
        File.WriteAllText(FilePath, "{ \"id\": ");

        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => JsonStore.ReadExistingAsync<ItemRecord>(FilePath));
    }
}

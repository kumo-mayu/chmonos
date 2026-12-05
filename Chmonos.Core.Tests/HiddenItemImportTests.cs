using System.IO.Compression;
using System.Security.Cryptography;
using Chmonos.Core.Images;
using Chmonos.Core.Models;
using Chmonos.Core.Scanning;
using Chmonos.Core.Storage;
using Xunit;

namespace Chmonos.Core.Tests;

/// <summary>
/// 取り込みで非表示の商品にファイルが付いたら、結果に載せる（主画面の帯で解除するかを聞くため。ユーザ判断 2026-12-04）。
/// 取り込み直しは持っているファイルも「既にある商品」に数えるので、**新しく付いたときだけ**載ることを確かめる。
/// 非表示そのものは外さない（押したときだけ外す）。
/// </summary>
public sealed class HiddenItemImportTests : IDisposable
{
    private const string ItemId = "4243";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "bam-hidden-import-" + Guid.NewGuid().ToString("N"));
    private readonly string _source;
    private readonly DataStore _store;
    private readonly OffUiThreadTests.OfflineClient _client = new();
    private readonly ImportPipeline _pipeline;

    public HiddenItemImportTests()
    {
        var paths = new AppPaths(Path.Combine(_root, "library"));
        paths.EnsureCreated();
        _store = new DataStore(paths);
        _source = Path.Combine(_root, "source");
        Directory.CreateDirectory(_source);

        var settings = new AppSettings { SaveImages = false };
        _pipeline = new ImportPipeline(_store, _client, new ImagePipeline(_client, paths, settings), settings);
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
    }

    /// <summary>取得済みの商品と、その商品のURLを中に書いた zip。</summary>
    private async Task<string> SetUpAsync(bool hidden)
    {
        await _store.Items.SaveAsync(new ItemRecord
        {
            Id = ItemId,
            Booth = new BoothBlock { FetchedAt = DateTimeOffset.Now, Name = "作り物の商品" },
            Local = new LocalBlock { IsHidden = hidden },
        });
        await _store.Items.SaveDescriptionHtmlAsync(ItemId, "<p>説明</p>");

        var zip = Path.Combine(_source, "asset.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(archive.CreateEntry("readme.txt").Open());
            writer.Write($"https://booth.pm/ja/items/{ItemId}");
        }

        return zip;
    }

    [Fact]
    public async Task 非表示の商品に新しいファイルが付くと_結果に載り_非表示は外さない()
    {
        await SetUpAsync(hidden: true);

        var summary = await _pipeline.RunAsync([_source]);

        var found = Assert.Single(summary.HiddenItemsAttached);
        Assert.Equal(ItemId, found.ItemId);
        var saved = await _store.Items.LoadAsync(ItemId);
        Assert.True(saved!.Local.IsHidden);
        Assert.Single(saved.Local.LocalFiles);
    }

    [Fact]
    public async Task 同じ取り込みをもう一度走らせても_載らない()
    {
        await SetUpAsync(hidden: true);
        await _pipeline.RunAsync([_source]);

        var second = await _pipeline.RunAsync([_source]);

        Assert.Empty(second.HiddenItemsAttached);
    }

    [Fact]
    public async Task 非表示でない商品は_載らない()
    {
        await SetUpAsync(hidden: false);

        var summary = await _pipeline.RunAsync([_source]);

        Assert.Equal(1, summary.ItemsAlreadyKnown);
        Assert.Empty(summary.HiddenItemsAttached);
    }

    /// <summary>最後のファイルを外して「非表示にして残す」と、外した印が残る。同じファイルは戻らないので、付いたとは言わない。</summary>
    [Fact]
    public async Task 外した印のあるファイルは_戻らないので載らない()
    {
        var zip = await SetUpAsync(hidden: true);
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zip)));
        await _store.Items.ChangeLocalAsync(
            ItemId,
            current => current with
            {
                LocalFiles = [new LocalFileRecord { Hash = hash, Paths = [zip], SizeBytes = new FileInfo(zip).Length, Detached = true }],
            },
            [LocalField.LocalFiles]);

        var summary = await _pipeline.RunAsync([_source]);

        Assert.Empty(summary.HiddenItemsAttached);
        var saved = await _store.Items.LoadAsync(ItemId);
        Assert.True(saved!.Local.LocalFiles.Single().Detached);
    }
}

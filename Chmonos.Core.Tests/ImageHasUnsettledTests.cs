using Chmonos.Core.Images;
using Chmonos.Core.Storage;
using Xunit;

namespace Chmonos.Core.Tests;

/// <summary>
/// 商品ごとにフォルダを1回列挙して決着を見る形（<see cref="ImagePipeline.HasUnsettled"/>）が、
/// 1枚ずつ問い合わせる形（<see cref="ImagePipeline.IsSettled"/>）と同じ答えを出す事。
/// 起動の画像の作業が全商品の全部の絵で1枚ごとに在るかを問い合わせていた（2026-12-04 の洗い出し）。
/// </summary>
public sealed class ImageHasUnsettledTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bam-unsettled-" + Guid.NewGuid().ToString("N"));
    private readonly AppPaths _paths;
    private readonly ImagePipeline _images;

    private const string A = "https://booth.pximg.net/a.jpg";
    private const string B = "https://booth.pximg.net/b.jpg";

    public ImageHasUnsettledTests()
    {
        _paths = new AppPaths(_root);
        _paths.EnsureCreated();
        // 決着を見るだけで BOOTH へは問い合わせない
        _images = new ImagePipeline(null!, _paths);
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

    private string Put(string name, DateTime? written = null)
    {
        var directory = Directory.CreateDirectory(_paths.ItemImagesDir("1")).FullName;
        var path = Path.Combine(directory, name);
        File.WriteAllBytes(path, []);
        if (written is { } at)
        {
            File.SetLastWriteTimeUtc(path, at);
        }

        return path;
    }

    private void AssertSameAsOneByOne(bool expected)
    {
        var oneByOne = new[] { A, B }.Any(url => !_images.IsSettled("1", url));
        Assert.Equal(expected, oneByOne);
        Assert.Equal(expected, _images.HasUnsettled("1", [A, B]));
    }

    [Fact]
    public void フォルダが無ければ_決着していない()
        => AssertSameAsOneByOne(true);

    [Fact]
    public void 両方手元にあれば_決着している()
    {
        Put(ImagePipeline.FileNameFor(A));
        Put(ImagePipeline.FileNameFor(B).ToUpperInvariant());
        AssertSameAsOneByOne(false);
    }

    [Fact]
    public void 片方が無ければ_決着していない()
    {
        Put(ImagePipeline.FileNameFor(A));
        AssertSameAsOneByOne(true);
    }

    [Fact]
    public void 無かった印と休みの印も_決着に数える()
    {
        Put(ImagePipeline.MissingMarkerFor(A));
        Put(ImagePipeline.RetryMarkerFor(B), DateTime.UtcNow.AddDays(-1));
        AssertSameAsOneByOne(false);
    }

    [Fact]
    public void 休みの印が古ければ_決着していない()
    {
        Put(ImagePipeline.FileNameFor(A));
        Put(ImagePipeline.RetryMarkerFor(B), DateTime.UtcNow.AddDays(-30));
        AssertSameAsOneByOne(true);
    }

    [Fact]
    public void 絵が無い商品は_見ない()
        => Assert.False(_images.HasUnsettled("1", []));
}

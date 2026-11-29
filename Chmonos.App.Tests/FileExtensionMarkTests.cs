using System.Text.Json;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>
/// 商品ページのローカルファイルの欄の行の印（docs/spec/local-api-extensions.md「ローカルファイルの欄の行」・2026-11-29）：
/// 値のあるファイルの行だけに印が付き、押して出す値はソフトごとの節。メモ欄だけのファイルには付けない。名前空間・欄・値は作り物
/// </summary>
public sealed class FileExtensionMarkTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static async Task DeclareAsync(ExtensionRepository repo, string ns, string software)
        => await repo.ChangeSchemaAsync(ns, _ => new ExtensionSchemaFile
        {
            Label = software,
            Software = software,
            Fields = [new ExtensionField { Key = "note", Label = "ひとこと", Type = ExtensionFieldTypes.Text }],
        });

    private static async Task WriteAsync(ExtensionRepository repo, string ns, string hash, string value)
        => await repo.ChangeValuesAsync(ns, ExtensionTarget.File(hash)!, (_, _) => new ExtensionValueFile
        {
            Values = new(StringComparer.Ordinal) { ["note"] = Json($"\"{value}\"") },
        });

    private static ItemViewModel Open(TestApp app, MainViewModel main, ItemRecord item)
        => new(item, app.Services, main, main.Thumbnails);

    [Fact]
    public Task 値のあるファイルの行だけに印が付き_ソフトごとの節と行が出る() => TestApp.Run(async app =>
    {
        var withValues = Make.File(@"D:\files\作り物A.zip");
        var memoOnly = Make.File(@"D:\files\作り物B.zip");
        var plain = Make.File(@"D:\files\作り物C.zip");
        var item = Make.Item("1000001", "作り物の衣装").WithFiles(withValues, memoOnly, plain);
        await app.AddItemAsync(item);
        var repo = app.Store.Extensions;
        await DeclareAsync(repo, "tool-a", "作り物の道具A");
        await DeclareAsync(repo, "tool-b", "作り物の道具B");
        await WriteAsync(repo, "tool-a", withValues.Hash, "Aの値");
        await WriteAsync(repo, "tool-b", withValues.Hash, "Bの値");
        await repo.ChangeMemoAsync("tool-a", ExtensionTarget.File(memoOnly.Hash)!, _ => new ExtensionMemoFile { Memo = Json("{\"sync\":\"作り物の印\"}") });
        var main = await app.StartAsync();

        var page = Open(app, main, item);
        await UiThread.Until(() => page.LocalFiles.Any(row => row.HasExtensions), "印が付く");

        Assert.Equal([true, false, false], page.LocalFiles.Select(row => row.HasExtensions));
        var sections = page.LocalFiles[0].ExtensionSections;
        Assert.Equal(["作り物の道具A", "作り物の道具B"], sections.Select(section => section.Title));
        var row = Assert.Single(Assert.Single(sections[0].Groups).Rows);
        Assert.Equal("ひとこと", row.Label);
        Assert.Equal("Aの値", row.Text);
        Assert.Equal("Bの値", Assert.Single(Assert.Single(sections[1].Groups).Rows).Text);
    });

    [Fact]
    public Task 値の無い商品では印が付かない() => TestApp.Run(async app =>
    {
        var item = Make.Item("1000001", "作り物の衣装").WithFiles(Make.File(@"D:\files\作り物A.zip"), Make.File(@"D:\files\作り物B.zip"));
        await app.AddItemAsync(item);
        await DeclareAsync(app.Store.Extensions, "tool-a", "作り物の道具A");
        // ほかの商品のファイルに値があっても、この商品の行には付かない
        await WriteAsync(app.Store.Extensions, "tool-a", Make.HashOf(@"D:\files\別のファイル.zip"), "別の値");
        var main = await app.StartAsync();

        var page = Open(app, main, item);
        await Task.Delay(300);

        Assert.All(page.LocalFiles, row => Assert.False(row.HasExtensions));
    });

    [Fact]
    public Task 隠した欄だけの値のファイルには印が付かない() => TestApp.Run(async app =>
    {
        var file = Make.File(@"D:\files\作り物A.zip");
        var item = Make.Item("1000001", "作り物の衣装").WithFiles(file);
        await app.AddItemAsync(item);
        var repo = app.Store.Extensions;
        await repo.ChangeSchemaAsync("tool-a", _ => new ExtensionSchemaFile
        {
            Label = "作り物の道具A",
            Fields = [],
            Hidden = [new ExtensionField { Key = "note", Label = "ひとこと", Type = ExtensionFieldTypes.Text }],
        });
        await WriteAsync(repo, "tool-a", file.Hash, "出ない値");
        var main = await app.StartAsync();

        var page = Open(app, main, item);
        await Task.Delay(300);

        Assert.False(page.LocalFiles.Single().HasExtensions);
    });
}

using System.Text.Json;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>
/// 改変の画面とショップの画面の「ほかのソフトの情報」の節（ユーザ判断 2026-11-29）：値があれば出て、無ければ節ごと出ない。
/// 名前空間・欄・値は作り物
/// </summary>
public class ExtensionScreensTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static async Task WriteAsync(ExtensionRepository repo, ExtensionTarget target)
    {
        await repo.ChangeSchemaAsync("tool-a", _ => new ExtensionSchemaFile
        {
            Label = "作り物の道具",
            Fields = [new ExtensionField { Key = "note", Label = "ひとこと", Type = ExtensionFieldTypes.Text }],
        });
        await repo.ChangeValuesAsync("tool-a", target, (_, _) => new ExtensionValueFile
        {
            Values = new(StringComparer.Ordinal) { ["note"] = Json("\"作り物の値\"") },
        });
    }

    [Fact]
    public Task 改変の画面は値があれば節を出し_無ければ出さない() => TestApp.Run(async app =>
    {
        await WriteAsync(app.Store.Extensions, ExtensionTarget.Modification("mod-0000a001")!);
        var main = await app.StartAsync();

        var with = new ModificationViewModel(
            new ModificationRecord { Id = "mod-0000a001", AvatarItemId = "1000001", Name = "夏の改変" }, app.Services, main, main.Thumbnails);
        await UiThread.Until(() => with.Extensions.HasSections, "節が読まれる");
        var row = Assert.Single(Assert.Single(Assert.Single(with.Extensions.Sections).Groups).Rows);
        Assert.Equal("作り物の値", row.Text);

        // 値の無い別の改変には出さない（読み終えるのを待つため、少し置いてから確かめる）
        var without = new ModificationViewModel(
            new ModificationRecord { Id = "mod-0000a002", AvatarItemId = "1000001", Name = "冬の改変" }, app.Services, main, main.Thumbnails);
        await Task.Delay(300);
        Assert.False(without.Extensions.HasSections);
    });

    [Fact]
    public Task ショップの画面は値があれば節を出し_無ければ出さない() => TestApp.Run(async app =>
    {
        var file = app.NewFile(@"shop\作り物.zip");
        await app.AddItemAsync(Make.Item("1000001", "作り物の衣装").WithFiles(Make.File(file)));
        await WriteAsync(app.Store.Extensions, ExtensionTarget.Shop("sample-shop")!);
        var main = await app.StartAsync();

        await main.ShowShopAsync("sample-shop");
        var shop = Assert.IsType<ShopViewModel>(main.CurrentViewModel);
        await UiThread.Until(() => shop.Extensions.HasSections, "節が読まれる");
        Assert.Equal("作り物の値", Assert.Single(Assert.Single(Assert.Single(shop.Extensions.Sections).Groups).Rows).Text);

        // 値が空になったショップには出さない（開き直して確かめる）
        await app.Store.Extensions.ChangeValuesAsync(
            "tool-a", ExtensionTarget.Shop("sample-shop")!, (_, _) => new ExtensionValueFile { Values = new(StringComparer.Ordinal) });
        await main.ShowShopAsync("sample-shop");
        var again = Assert.IsType<ShopViewModel>(main.CurrentViewModel);
        await Task.Delay(300);
        Assert.False(again.Extensions.HasSections);
    });
}

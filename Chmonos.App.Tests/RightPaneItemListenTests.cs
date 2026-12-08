using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Tests;

/// <summary>右の欄に重ねた商品ページが、もう出なくなったら使っている商品の見張りを聞くのをやめる（Gemini レビュー件1）。名前は作り物。</summary>
public sealed class RightPaneItemListenTests
{
    private static async Task<(FolderViewModel Folder, MainViewModel Main)> OpenFolderAsync(TestApp app)
    {
        await app.AddItemAsync(Make.Item("1000001", "作り物の帽子"));
        await app.AddItemAsync(Make.Item("1000002", "作り物の靴"));
        var main = await app.StartAsync();
        main.ShowFolders();
        await app.SettleAsync();
        return (Assert.IsType<FolderViewModel>(main.CurrentViewModel), main);
    }

    [Fact]
    public Task 閉じたページは見張りを聞かない() => TestApp.Run(async app =>
    {
        var (folder, main) = await OpenFolderAsync(app);
        folder.RightItem.Open(main.Search.ListItems[0].Item);
        var page = folder.RightItem.Page!;
        Assert.True(page.ListensToUsedItems);

        folder.RightItem.Close();
        await app.SettleAsync();

        Assert.False(page.ListensToUsedItems);
    });

    [Fact]
    public Task 別の商品に差し替えたら前のページは見張りを聞かない() => TestApp.Run(async app =>
    {
        var (folder, main) = await OpenFolderAsync(app);
        folder.RightItem.Open(main.Search.ListItems[0].Item);
        var first = folder.RightItem.Page!;

        folder.RightItem.Open(main.Search.ListItems[1].Item);
        await app.SettleAsync();

        Assert.False(first.ListensToUsedItems);
        Assert.True(folder.RightItem.Page!.ListensToUsedItems);
    });

    [Fact]
    public Task 持ち主の画面を離れたら重ねたページは見張りを聞かない() => TestApp.Run(async app =>
    {
        var (folder, main) = await OpenFolderAsync(app);
        folder.RightItem.Open(main.Search.ListItems[0].Item);
        var page = folder.RightItem.Page!;

        main.ShowSearch();
        await app.SettleAsync();

        Assert.False(page.ListensToUsedItems);
    });

    [Fact]
    public Task フォルダの右に組み込んだ商品ページは_左で別の物を選ぶと見張りを聞かない() => TestApp.Run(async app =>
    {
        var path = app.NewFile(@"lib\a\dress.zip");
        await app.AddItemAsync(Make.Item("9900601", "作り物のドレス").WithFiles(Make.File(path)));
        var main = await app.StartAsync();
        main.ShowFoldersCommand.Execute(null);
        var folders = Assert.IsType<FolderViewModel>(main.CurrentViewModel);
        await UiThread.Until(() => folders.EmptyText != "読み込んでいます…", "フォルダビューの読み込みが済む");
        while (folders.Rows.FirstOrDefault(row => row.CanExpand && !row.IsExpanded) is { } closed)
        {
            folders.ToggleCommand.Execute(closed);
        }

        folders.Selected = folders.Rows.First(row => row.Name == "dress.zip");
        await app.SettleAsync();
        var page = Assert.IsType<ItemViewModel>(folders.Detail);
        Assert.True(page.ListensToUsedItems);

        folders.Selected = folders.Rows.First(row => row.CanExpand);
        await app.SettleAsync();

        Assert.NotSame(page, folders.Detail);
        Assert.False(page.ListensToUsedItems);
    });

    [Fact]
    public Task タグの管理の画面を離れても重ねたページは見張りを聞かない() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("1000001", "作り物の帽子"));
        var main = await app.StartAsync();
        main.ShowTagManageCommand.Execute(null);
        await app.SettleAsync();
        var tags = Assert.IsType<TagManageViewModel>(main.CurrentViewModel);
        tags.RightItem.Open(main.Search.ListItems[0].Item);
        var page = tags.RightItem.Page!;

        main.ShowSearch();
        await app.SettleAsync();

        Assert.False(page.ListensToUsedItems);
    });
}

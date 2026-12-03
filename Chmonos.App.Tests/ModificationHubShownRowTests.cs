using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Commands;

namespace Chmonos.App.Tests;

/// <summary>
/// 改変の画面の左の一覧で、右に出している行に薄い青を付ける（2026-12-03 の画面の確かめ④）。
/// 開け閉めはアプリを閉じるまで覚える（<c>HubExpansion</c>）ので、ほかの試験と重ならない商品IDを使う。
/// </summary>
public class ModificationHubShownRowTests
{
    [Fact]
    public Task 右に出した行だけが印を持ち_別の行を選ぶと移り_一覧を組み直しても残る() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("1781001", "作り物のアバター"));
        await app.AddItemAsync(Make.Item("1781002", "作り物の衣装"));
        var main = await app.StartAsync();
        foreach (var name in new[] { "作り物の夏", "作り物の冬" })
        {
            var created = Assert.IsType<CommandResult.ModificationCreated>(
                await app.Services.Commands.ExecuteAsync(new UiCommand.CreateModification("1781001", name)));
            await app.Services.Commands.ExecuteAsync(new UiCommand.AddModificationMember(created.Record.Id, new Chmonos.Core.Models.ModificationMember { ItemId = "1781002" }));
        }

        var hub = new ModificationHubViewModel(app.Services, main, main.Thumbnails, ModificationHubLevel.Avatar);
        await UiThread.Until(() => hub.Groups.Count > 0, "一覧が出る");
        var avatar = Assert.IsType<HubAvatarGroup>(Assert.Single(hub.Groups));
        Assert.False(avatar.IsShown);

        hub.ShowAvatarCommand.Execute(avatar.AvatarItemId);
        Assert.True(avatar.IsShown);
        Assert.All(avatar.Modifications, mod => Assert.False(mod.IsShown));

        var summer = avatar.Modifications.Single(mod => mod.Record.Name == "作り物の夏");
        hub.ShowModificationCommand.Execute(summer);
        Assert.False(avatar.IsShown);
        Assert.True(summer.IsShown);
        Assert.False(avatar.Modifications.Single(mod => mod != summer).IsShown);

        // 探す語を変えると一覧の行は作り直される。右に出したままの改変の行に、新しい行でも印が付く
        hub.Query = "作り物の夏";
        await UiThread.Until(() => hub.Groups.OfType<HubAvatarGroup>().SelectMany(group => group.Modifications).Count() == 1, "絞り込む");
        Assert.True(Assert.Single(hub.Groups.OfType<HubAvatarGroup>().Single().Modifications).IsShown);
    });
}

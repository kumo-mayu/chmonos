using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// 改変の画面の右を切り替えた・画面を離れた時、前に右へ組み込んだ物へ後始末を伝える（外部監査）。
/// 伝えないと、前の改変の画面の「プロジェクトから探す」などが取り消されずに走り、
/// 使用アイテムの商品ページ（組み込み）は使っている商品の見張りを聞き続けて、行を選ぶたびに増えていた。名前は作り物。
/// </summary>
public sealed class ModificationHubLeavingTests
{
    private static async Task<(ModificationHubViewModel Hub, MainViewModel Main)> OpenHubAsync(TestApp app)
    {
        await app.AddItemAsync(Make.Item("9900001", "作り物のアバター"));
        await app.AddItemAsync(Make.Item("9900002", "作り物の衣装"));
        await app.AddItemAsync(Make.Item("9900003", "作り物の靴"));
        var main = await app.StartAsync();
        foreach (var name in new[] { "夏の改変", "冬の改変" })
        {
            var created = Assert.IsType<CommandResult.ModificationCreated>(
                await app.Services.Commands.ExecuteAsync(new UiCommand.CreateModification("9900001", name)));
            foreach (var itemId in new[] { "9900002", "9900003" })
            {
                await app.Services.Commands.ExecuteAsync(new UiCommand.AddModificationMember(
                    created.Record.Id, new ModificationMember { ItemId = itemId }));
            }
        }

        var hub = new ModificationHubViewModel(app.Services, main, main.Thumbnails, ModificationHubLevel.Modification);
        await UiThread.Until(() => hub.Lines.OfType<HubModLine>().Count() == 2, "一覧が並ぶ");
        return (hub, main);
    }

    [Fact]
    public Task 使用アイテムの行を選び直すと_前の商品ページは見張りを聞かない() => TestApp.Run(async app =>
    {
        var (hub, _) = await OpenHubAsync(app);
        var members = hub.Lines.OfType<HubModLine>().First().Row.Members;

        hub.ShowMemberCommand.Execute(members[0]);
        var first = Assert.IsType<HubItemDetail>(hub.Detail).Page!;
        await UiThread.Until(() => first.ListensToUsedItems, "前のページが聞き始める");

        hub.ShowMemberCommand.Execute(members[1]);
        var second = Assert.IsType<HubItemDetail>(hub.Detail).Page!;
        await UiThread.Until(() => second.ListensToUsedItems, "次のページが聞き始める");
        await app.SettleAsync();

        Assert.False(first.ListensToUsedItems);

        // 画面を離れた時も、右に出している商品ページへ伝える
        hub.OnLeaving();
        Assert.False(second.ListensToUsedItems);
    });

    [Fact]
    public Task 別の改変を選ぶと_前の改変の画面の読み込みを取り消す() => TestApp.Run(async app =>
    {
        var (hub, _) = await OpenHubAsync(app);
        var lines = hub.Lines.OfType<HubModLine>().ToList();

        hub.ShowModificationCommand.Execute(lines[0].Row);
        var first = Assert.IsType<ModificationViewModel>(hub.Detail);
        Assert.False(first.HasLeft);

        hub.ShowModificationCommand.Execute(lines[1].Row);
        var second = Assert.IsType<ModificationViewModel>(hub.Detail);
        await app.SettleAsync();

        Assert.NotSame(first, second);
        Assert.True(first.HasLeft);
        Assert.False(second.HasLeft);
    });
}

using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>統計の「アバター別の所持数」は上位だけを出し、「すべて表示」で残りを出す（仮想化しない一覧に数百行を作ると開くたびに固まるため）。</summary>
public sealed class StatsAvatarCollapseTests
{
    private const int AvatarCount = StatsViewModel.AvatarCollapsedRows + 3;

    private static ItemRecord Costume(string id, string? avatarId)
    {
        var item = Make.Item(id, "作り物の衣装 " + id).WithFiles(Make.File(@"C:\none\" + id + ".zip"));
        return avatarId is null
            ? item
            : item with
            {
                Local = item.Local with
                {
                    Avatars = [new AvatarLink { AvatarItemId = avatarId, Name = "作り物のアバター " + avatarId, Source = AvatarLinkSource.SupportSection, Confirmed = true }],
                },
            };
    }

    [Fact]
    public Task 上位だけを出し_未設定の行は残し_すべて表示で全部出す() => TestApp.Run(async app =>
    {
        for (var i = 0; i < AvatarCount; i++)
        {
            await app.AddItemAsync(Costume("98100" + i.ToString("00"), "98200" + i.ToString("00")));
        }

        await app.AddItemAsync(Costume("9810099", null));
        var main = await app.StartAsync();
        var stats = new StatsViewModel(app.Services, main, new DateOnly(2026, 11, 19));
        await UiThread.Until(() => !stats.IsLoading && stats.Avatars.Count > 0, "統計の集計");

        Assert.True(stats.HasMoreAvatars);
        Assert.Equal(StatsViewModel.AvatarCollapsedRows, stats.Avatars.Count(row => !row.IsResidual));
        Assert.True(stats.Avatars[^1].IsResidual);
        Assert.Equal($"残り {AvatarCount - StatsViewModel.AvatarCollapsedRows} 件を表示", stats.AvatarsFoldText);

        // ボタンは押すたびに広げる・畳むを入れ替え、文言も押した時に起きる事へ替わる
        stats.ToggleAvatarsCommand.Execute(null);
        Assert.True(stats.ShowAllAvatars);
        Assert.Equal(AvatarCount, stats.Avatars.Count(row => !row.IsResidual));
        Assert.True(stats.Avatars[^1].IsResidual);
        Assert.Equal($"上位 {StatsViewModel.AvatarCollapsedRows} 件だけにする", stats.AvatarsFoldText);

        // 「持っているアバターだけ」に切り替えると畳み直す（持っているアバターは無いので行も無い）
        stats.OwnedAvatarsOnly = true;
        Assert.False(stats.ShowAllAvatars);
        Assert.False(stats.HasMoreAvatars);
        stats.OnLeaving();
        await app.SettleAsync();
    });
}

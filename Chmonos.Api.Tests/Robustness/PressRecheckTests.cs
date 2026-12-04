using System.Net;
using Chmonos.Core.Models;

namespace Chmonos.Api.Tests.Robustness;

/// <summary>
/// 押した物を詰めている間に、人が設定でメニューを外した・ソフトを止めたら、詰め終えても列に積まない・起動待ちを持たない
/// （review-2026-12-04 の残りの3か所の6。前は錠の中で取り消しだけを見直していた）。
/// </summary>
public sealed class PressRecheckTests : LocalApiFixture
{
    private const string ItemId = "9600901";

    private static PluginMenuSpot Spot => PluginMenuSpot.Items(PluginMenus.WhereItem, [ItemId]);

    private async Task PollAsync()
    {
        using var response = await Client.SendAsync(Request(HttpMethod.Get, "/v1/plugin/events?after=0&wait=0"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task 詰める間に宣言から外れたら_列に積まない()
    {
        await PollAsync();
        Hub.AfterPressedForTest = () => ReplaceClients(Record("a", TokenA) with { Menu = null }, Record("b", TokenB)).GetAwaiter().GetResult();

        var sent = await Hub.SendMenuAsync("a", "preview", Spot);

        Assert.False(sent.Sent);
        Assert.Equal(PluginMenuBlock.Gone, sent.Reason.Block);
    }

    [Fact]
    public async Task 詰める間に止めたら_列に積まない()
    {
        await PollAsync();
        Hub.AfterPressedForTest = () =>
        {
            Store.ApiClients.UpdateAsync(list => list with
            {
                Refusals = [new ApiClientRefusal { Name = "作り物の道具a", Count = 3, LastRefusedAt = Now, BlockedAt = Now }],
            }).GetAwaiter().GetResult();
            State.Clients.Reload();
        };

        var sent = await Hub.SendMenuAsync("a", "preview", Spot);
        Assert.False(sent.Sent);
        Assert.Equal(PluginMenuBlock.Gone, sent.Reason.Block);
    }

    [Fact]
    public async Task 詰める間に宣言から外れたら_起動待ちを持たない()
    {
        // 持つ前の確かめは通り、詰める間に人が設定でメニューを外した
        Hub.AfterPressedForTest = () => ReplaceClients(Record("a", TokenA) with { Menu = null }, Record("b", TokenB)).GetAwaiter().GetResult();
        var held = await Hub.HoldForLaunchAsync("a", "preview", Spot);
        Assert.False(held.Held);
        Assert.Equal(PluginMenuBlock.Gone, held.Reason.Block);
        Assert.False(Hub.IsLaunchWaiting("a"));
    }
}

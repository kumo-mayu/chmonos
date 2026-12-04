using System.Net;
using System.Text.Json;
using Chmonos.Core.Models;

namespace Chmonos.Api.Tests.Robustness;

/// <summary>項目の宣言の聞き直しが、ほかのソフトへ見えず、拒否・取り消しの後に宣言やソフトを戻さないこと。</summary>
public sealed class MenuReapprovalTests : LocalApiFixture
{
    private const string Changed = """{"items":[{"id":"changed","label":"変更後","where":["item"],"needs":["files"]}]}""";

    [Fact]
    public async Task 別ソフトの許可待ち宣言は_自分のGETに現れず_拒否なら旧宣言が残る()
    {
        using var response = await Client.SendAsync(Request(HttpMethod.Put, "/v1/plugin/menu", Changed));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var decision = await Approvals.Next();
        var mine = await GetJson("/v1/plugin/menu");
        Assert.Equal("preview", mine.GetProperty("items")[0].GetProperty("id").GetString());
        Assert.Equal("changed", mine.GetProperty("pending")[0].GetProperty("id").GetString());
        var other = await GetJson("/v1/plugin/menu", TokenB);
        Assert.Equal(JsonValueKind.Null, other.GetProperty("pending").ValueKind);
        decision.SetResult(ApiClientDecision.Refusal);
        for (var i = 0; i < 200; i++)
        {
            mine = await GetJson("/v1/plugin/menu");
            if (mine.GetProperty("state").GetString() == "denied") break;
            await Task.Delay(10);
        }
        Assert.Equal("denied", mine.GetProperty("state").GetString());
        Assert.Equal("preview", mine.GetProperty("items")[0].GetProperty("id").GetString());
    }

    /// <summary>
    /// 列で待つ宣言の「消えるだけ」は、索引ではなく控えのファイルで比べる（review-2026-12-04 の残りの3か所の1）。
    /// 索引（見張りが読み直すまで古い）では消えるだけに見えても、間に人が設定で外した項目を宣言が戻すなら窓で聞く
    /// </summary>
    [Fact]
    public async Task 列で待つ宣言は_人が外した項目を索引が古いまま戻さず_窓で聞く()
    {
        // b の窓を開けたままにして、a の宣言を列に並べる（x を足す宣言なので入口では聞く側へ回る）
        using var holding = await Client.SendAsync(Request(HttpMethod.Put, "/v1/plugin/menu", Changed, TokenB));
        Assert.Equal(HttpStatusCode.Accepted, holding.StatusCode);
        var first = await Approvals.Next();
        using var queued = await Client.SendAsync(Request(HttpMethod.Put, "/v1/plugin/menu", """{"items":[{"id":"x","label":"足す","where":["item"]}]}"""));
        Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);

        // 索引は preview と x を持つが、その後に人が設定で x を外した（ファイルだけ変わり、見張りは止めてあるので索引は古いまま）
        var x = new PluginMenuItemRecord { Id = "x", Label = "足す", Where = ["item"] };
        var a = Record("a", TokenA);
        await ReplaceClients(a with { Menu = [.. a.Menu!, x] }, Record("b", TokenB));
        await Store.ApiClients.UpdateAsync(list => list with { Clients = [a, Record("b", TokenB)] });

        first.SetResult(ApiClientDecision.Dismissed);
        var second = await Approvals.Next();
        Assert.Equal(["preview"], Store.ApiClients.Load().Clients.Single(client => client.Id == "a").Menu!.Select(item => item.Id));
        second.SetResult(ApiClientDecision.Dismissed);
        for (var i = 0; i < 400 && Requests.MenuStateOf("a").Pending is not null; i++) await Task.Delay(10);
        Assert.Equal(["preview"], Store.ApiClients.Load().Clients.Single(client => client.Id == "a").Menu!.Select(item => item.Id));
    }

    [Fact]
    public async Task 宣言を聞いている間の取消後に許可しても_ソフトも宣言も復活しない()
    {
        using var response = await Client.SendAsync(Request(HttpMethod.Put, "/v1/plugin/menu", Changed));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var decision = await Approvals.Next();
        await ReplaceClients(Record("b", TokenB));
        decision.SetResult(new ApiClientDecision(true, []));
        for (var i = 0; i < 200 && Requests.MenuStateOf("a").Pending is not null; i++) await Task.Delay(10);
        Assert.Null(Requests.MenuStateOf("a").Pending);
        Assert.DoesNotContain(Store.ApiClients.Load().Clients, client => client.Id == "a");
        Assert.Empty(State.Clients.MenuOf("a"));
        using var revoked = await Client.SendAsync(Request(HttpMethod.Get, "/v1/plugin/menu"));
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }
}

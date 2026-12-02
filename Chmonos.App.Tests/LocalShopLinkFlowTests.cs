using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Booth;

namespace Chmonos.App.Tests;

/// <summary>
/// 手元のショップの画面の「BOOTHのショップに紐付ける…」（ユーザ判断 2026-11-28）。
/// 出し分け・窓に打った URL が命令として届く事・メモを書き切ってから送る事・済んだ後に移す先を開く事・
/// 元に残した時だけ知らせる事・失敗の1行。商品は2件だけ作る。BOOTH へは問い合わせない。
/// </summary>
public class LocalShopLinkFlowTests
{
    private const string ShopName = "作り物の手元の店";
    private const string To = "samplelink";
    private const string Url = "https://samplelink.booth.pm/";
    private static readonly string From = LocalShopKey.For(ShopName);

    private static ItemRecord LocalItem(string id, string name) => new()
    {
        Id = id,
        Booth = new BoothBlock(),
        Local = new LocalBlock
        {
            DisplayName = name,
            LocalFiles = [Make.File($@"D:\files\{id}.zip")],
            Shop = new LocalShop { Name = ShopName, Subdomain = From },
        },
    };

    private static async Task<(MainViewModel Main, ShopViewModel Shop)> OpenLocalShopAsync(TestApp app)
    {
        await app.AddItemAsync(LocalItem("local-aaaa0001", "作り物の手元の商品A"));
        await app.AddItemAsync(LocalItem("local-aaaa0002", "作り物の手元の商品B"));
        var main = await app.StartAsync();
        await main.ShowShopAsync(From);
        var shop = Assert.IsType<ShopViewModel>(main.CurrentViewModel);
        await app.SettleAsync();
        return (main, shop);
    }

    [Fact]
    public Task ボタンは手元のショップにだけ出て_BOOTHのショップでは出ない() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("1000001", "BOOTHの商品"));
        var (main, local) = await OpenLocalShopAsync(app);
        Assert.True(local.IsLocalShop);
        Assert.True(local.LinkToBoothCommand.CanExecute(null));

        await main.ShowShopAsync("sample-shop");
        var booth = Assert.IsType<ShopViewModel>(main.CurrentViewModel);
        Assert.False(booth.IsLocalShop);
        Assert.False(booth.LinkToBoothCommand.CanExecute(null));
    });

    [Fact]
    public Task 窓に打ったURLで商品が全部移り_移す先のショップが開く() => TestApp.Run(async app =>
    {
        var (main, shop) = await OpenLocalShopAsync(app);
        app.AnswerLocalShopLink = model =>
        {
            model.Url = "  " + Url + "  ";
            return true;
        };

        await shop.LinkToBoothAsync();

        Assert.Single(app.LocalShopLinkDialogs);
        foreach (var id in new[] { "local-aaaa0001", "local-aaaa0002" })
        {
            var moved = (await app.Store.Items.LoadAsync(id))!.Local.Shop!;
            Assert.Equal(To, moved.Subdomain);
            Assert.Equal(Url, moved.Url);
        }

        // 移す先のショップの画面が開く。移した商品が検索の写しにも反映されている
        var opened = Assert.IsType<ShopViewModel>(main.CurrentViewModel);
        Assert.Equal(To, opened.Shop.Subdomain);
        Assert.False(opened.IsLocalShop);
        Assert.Empty(app.Notices);
        // 紐付けそのものは BOOTH へ問い合わせない。来てよいのは、開いた移す先のショップがバナーを取りに行く1本だけ
        // （ShopViewModel.EnsureBannerAsync。裏で走るので、この確かめより先に終わるかは CPU の混み方で変わる。
        // 前は「0件」と確かめていて、混んでいない時だけ落ちた）
        Assert.All(app.Booth.Requests, url => Assert.Equal(BoothClient.ShopItemsUrl(To), url));
    });

    [Fact]
    public Task 待っているメモを書き切ってから送る_移す先にメモが付く() => TestApp.Run(async app =>
    {
        var (_, shop) = await OpenLocalShopAsync(app);
        shop.Memo = "移す前に打ったメモ";
        app.AnswerLocalShopLink = model =>
        {
            model.Url = Url;
            return true;
        };

        await shop.LinkToBoothAsync();

        var notes = app.Store.ShopNotes.Load();
        Assert.Equal("移す前に打ったメモ", notes.Single(note => note.Subdomain == To).Memo);
        Assert.DoesNotContain(notes, note => note.Subdomain == From && note.Memo is not null);
    });

    [Fact]
    public Task 移す先にメモが既にあれば_元に残して窓で知らせる() => TestApp.Run(async app =>
    {
        var (_, shop) = await OpenLocalShopAsync(app);
        await app.Store.ShopNotes.UpdateAsync(list =>
            [.. list, new ShopNoteRecord { Subdomain = To, NameHint = "移す先", Memo = "移す先のメモ" }]);
        shop.Memo = "手元のメモ";
        app.AnswerLocalShopLink = model =>
        {
            model.Url = Url;
            return true;
        };

        await shop.LinkToBoothAsync();

        var notes = app.Store.ShopNotes.Load();
        Assert.Equal("移す先のメモ", notes.Single(note => note.Subdomain == To).Memo);
        Assert.Equal("手元のメモ", notes.Single(note => note.Subdomain == From).Memo);

        var notice = Assert.Single(app.Notices);
        Assert.Contains("メモ", notice.Text);
        Assert.DoesNotContain(From, notice.Text);
    });

    [Fact]
    public void 知らせの文は_ほかのソフトの情報を残した時だけ言い_名前空間の名前を出さない()
    {
        var kept = new Chmonos.Core.Services.LocalShopLinkOutcome(To, [], false, ["secret-ns"], []);
        var text = ShopViewModel.KeptNoticeText(kept);
        Assert.Contains("ほかのソフトの情報", text);
        Assert.DoesNotContain("secret-ns", text);
        Assert.DoesNotContain("メモ", text);

        Assert.Equal(string.Empty, ShopViewModel.KeptNoticeText(new Chmonos.Core.Services.LocalShopLinkOutcome(To, [], false, [], [])));
    }

    [Fact]
    public Task 読めないURLは_ボタンの下の1行に出して何も移さない() => TestApp.Run(async app =>
    {
        var (main, shop) = await OpenLocalShopAsync(app);
        app.AnswerLocalShopLink = model =>
        {
            model.Url = "これはURLではない";
            return true;
        };

        await shop.LinkToBoothAsync();

        Assert.True(shop.HasLinkError);
        Assert.Equal(Chmonos.Core.Services.LocalShopLinker.UnreadableUrl, shop.LinkError);
        Assert.Same(shop, main.CurrentViewModel);
        Assert.Equal(From, (await app.Store.Items.LoadAsync("local-aaaa0001"))!.Local.Shop!.Subdomain);

        // 次に押すと前の1行は消える
        app.AnswerLocalShopLink = _ => false;
        await shop.LinkToBoothAsync();
        Assert.False(shop.HasLinkError);
    });

    [Fact]
    public Task 窓をキャンセルすると何もしない() => TestApp.Run(async app =>
    {
        var (main, shop) = await OpenLocalShopAsync(app);

        await shop.LinkToBoothAsync();

        Assert.Single(app.LocalShopLinkDialogs);
        Assert.Same(shop, main.CurrentViewModel);
        Assert.Equal(From, (await app.Store.Items.LoadAsync("local-aaaa0001"))!.Local.Shop!.Subdomain);
    });

    [Fact]
    public void 窓は空のURLでは押せない()
    {
        var model = new LocalShopLinkDialogViewModel(ShopName);
        Assert.False(model.CanCommit);
        model.Url = "   ";
        Assert.False(model.CanCommit);
        model.Url = Url;
        Assert.True(model.CanCommit);
    }
}

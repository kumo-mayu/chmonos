using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Scanning;

namespace Chmonos.App.Tests;

/// <summary>
/// 非表示の商品にファイルが付いたら、主画面の帯で非表示を解除するかを聞く（ユーザ判断 2026-12-04・12-05）。
/// 自動では外さず、押したときに帯に載せた商品だけを外す。
/// </summary>
public class HiddenAttachNoticeTests
{
    private static async Task<MainViewModel> StartAsync(TestApp app)
    {
        var hidden = Make.Item("9710001", "作り物の隠した商品", "shop-a");
        await app.Services.Store.Items.SaveAsync(hidden with { Local = hidden.Local with { IsHidden = true } });
        var other = Make.Item("9710002", "作り物のもう1つの隠した商品", "shop-a");
        await app.Services.Store.Items.SaveAsync(other with { Local = other.Local with { IsHidden = true } });
        await app.Services.Store.Items.SaveAsync(Make.Item("9710003", "作り物の見える商品", "shop-a"));
        var adult = Make.Item("9710004", "作り物のR-18の商品", "shop-a");
        await app.Services.Store.Items.SaveAsync(adult with { Booth = adult.Booth with { IsAdult = true } });
        return await app.StartAsync();
    }

    [Fact]
    public void 文は件数で言い_商品名は出さない()
    {
        Assert.Equal(string.Empty, MainViewModel.HiddenAttachText(0));
        Assert.Equal("非表示の商品にファイルを紐付けました。", MainViewModel.HiddenAttachText(1));
        Assert.Equal("非表示の商品 3 件にファイルを紐付けました。", MainViewModel.HiddenAttachText(3));
    }

    [Fact]
    public Task 未確定から非表示の商品へ登録すると出て_非表示でない商品とR18の商品では出ない() => TestApp.Run(async app =>
    {
        var main = await StartAsync(app);

        await main.NoteResolveSettledAsync("9710003");
        await main.NoteResolveSettledAsync("9710004");
        Assert.False(main.HasHiddenAttachNotice);

        await main.NoteResolveSettledAsync("9710001");
        Assert.True(main.HasHiddenAttachNotice);
        Assert.Equal("非表示の商品にファイルを紐付けました。", main.HiddenAttachNoticeText);

        // 同じ商品へもう1回登録しても1件のまま。別の商品は束ねる
        await main.NoteResolveSettledAsync("9710001");
        main.NoteHiddenAttached([new HiddenItemAttached("9710002", "作り物のもう1つの隠した商品")]);
        Assert.Equal("非表示の商品 2 件にファイルを紐付けました。", main.HiddenAttachNoticeText);

        // 出しただけでは外さない
        Assert.True((await app.Services.Store.Items.LoadAsync("9710001"))!.Local.IsHidden);
    });

    [Fact]
    public Task 解除を押すと_帯に載せた商品だけを外して帯を畳む() => TestApp.Run(async app =>
    {
        var main = await StartAsync(app);
        var third = Make.Item("9710005", "作り物の載せていない隠した商品", "shop-a");
        await app.Services.Store.Items.SaveAsync(third with { Local = third.Local with { IsHidden = true } });

        main.NoteHiddenAttached([new HiddenItemAttached("9710001", "x"), new HiddenItemAttached("9710002", "y")]);
        await main.UnhideAttachedAsync();

        Assert.False(main.HasHiddenAttachNotice);
        Assert.False((await app.Services.Store.Items.LoadAsync("9710002"))!.Local.IsHidden);
        Assert.False((await app.Services.Store.Items.LoadAsync("9710001"))!.Local.IsHidden);
        Assert.True((await app.Services.Store.Items.LoadAsync("9710005"))!.Local.IsHidden);
    });

    [Fact]
    public Task 閉じると_非表示のまま帯を畳む() => TestApp.Run(async app =>
    {
        var main = await StartAsync(app);
        main.NoteHiddenAttached([new HiddenItemAttached("9710001", "x")]);

        main.DismissHiddenAttachCommand.Execute(null);

        Assert.False(main.HasHiddenAttachNotice);
        Assert.True((await app.Services.Store.Items.LoadAsync("9710001"))!.Local.IsHidden);
    });
}

using Chmonos.App.ViewModels;
using Chmonos.Core.Services;
using Xunit;

namespace Chmonos.App.Tests;

/// <summary>
/// 窓の確定ボタンが押せない間に出す理由（CommitHint）。押せる間は空で、条件が変われば今当てはまる理由に替わる。
/// 吹き出しの出方は XAML（App.xaml の CommitButton・PrimaryCommitButton）で、ここでは文だけを確かめる
/// </summary>
public class DialogCommitHintTests
{
    [Fact]
    public void LocalItemName_名前が空の間だけ理由を言う()
    {
        var model = new LocalItemNameDialogViewModel();
        Assert.Equal("商品名を入れると押せます。", model.CommitHint);

        model.Name = "  ";
        Assert.Equal("商品名を入れると押せます。", model.CommitHint);

        model.Name = "作り物の商品";
        Assert.Equal(string.Empty, model.CommitHint);
    }

    [Fact]
    public void LocalShopLink_URLが空の間だけ理由を言う()
    {
        var model = new LocalShopLinkDialogViewModel("作り物のショップ");
        Assert.Equal("ショップのURLを入れると押せます。", model.CommitHint);

        model.Url = "https://example.booth.pm/";
        Assert.Equal(string.Empty, model.CommitHint);
    }

    [Fact]
    public void ModificationName_作る窓は名前が空の間だけ理由を言う()
    {
        var model = new ModificationNameDialogViewModel(ModificationNameDialogViewModel.Purpose.Create, "作り物のアバター", string.Empty, []);
        Assert.Equal("改変の名前を入れると押せます。", model.CommitHint);

        model.Name = "普段着";
        Assert.Equal(string.Empty, model.CommitHint);
    }

    [Fact]
    public void UnityPick_何も選ばない間とフォルダを選んだ間で理由を言い分ける()
    {
        var image = new UnityImageMatch("Assets/X/A/a.png", "a.png", UnityImageMatchKind.SameImage);
        var model = new UnityPickDialogViewModel("Unityで選択", [image], []);
        Assert.True(model.CanPick);
        Assert.Equal(string.Empty, model.CommitHint);

        model.Selected = model.Rows[0];
        Assert.False(model.CanPick);
        Assert.Equal("フォルダの中の行を選ぶと押せます。", model.CommitHint);

        model.Selected = null;
        Assert.Equal("一覧から1つ選ぶと押せます。", model.CommitHint);
    }
}

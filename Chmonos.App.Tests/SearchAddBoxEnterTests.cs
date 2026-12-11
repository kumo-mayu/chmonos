using System.Windows.Input;
using Chmonos.App.Controls;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Tests;

/// <summary>
/// 探すのと足すのを兼ねる欄（<see cref="SearchAddBox"/>）の Enter（ユーザ判断 2026-12-11・A1）。
/// 素の Enter は Submit（探す・選ぶ）、Ctrl+Enter は「追加」と同じ Add。修飾キーは引数で渡す（実キーボードに左右されない）
/// </summary>
public class SearchAddBoxEnterTests
{
    private sealed record Box(SearchAddBox Control, List<string> Ran);

    private static Box Make(string text, bool submitAdds = false)
    {
        var ran = new List<string>();
        var add = new RelayCommand(() => ran.Add("add"));
        var box = new SearchAddBox
        {
            AddCommand = add,
            SubmitCommand = submitAdds ? add : new RelayCommand(() => ran.Add("submit")),
        };
        ((System.Windows.Controls.TextBox)box.FindName("Input")).Text = text;
        return new Box(box, ran);
    }

    [Fact]
    public Task 素のEnterは探すだけで_追加は動かさない() => UiThread.Run(() =>
    {
        var box = Make("新しい名前");

        Assert.True(box.Control.HandleEnter(ModifierKeys.None));
        Assert.Equal(["submit"], box.Ran);
    });

    [Fact]
    public Task CtrlEnterは追加を押したのと同じ() => UiThread.Run(() =>
    {
        var box = Make("新しい名前");

        Assert.True(box.Control.HandleEnter(ModifierKeys.Control));
        Assert.Equal(["add"], box.Ran);
    });

    [Fact]
    public Task CtrlEnterでも_空白だけで追加が押せない間は足さない() => UiThread.Run(() =>
    {
        var box = Make("   ");

        Assert.True(box.Control.HandleEnter(ModifierKeys.Control));
        Assert.Empty(box.Ran);
    });

    [Fact]
    public Task ほかの修飾キー付きのEnterは受けない() => UiThread.Run(() =>
    {
        var box = Make("新しい名前");

        Assert.False(box.Control.HandleEnter(ModifierKeys.Shift));
        Assert.False(box.Control.HandleEnter(ModifierKeys.Control | ModifierKeys.Shift));
        Assert.Empty(box.Ran);
    });

    /// <summary>足すだけの欄（設定の API の接続元）は Submit に Add と同じ物を渡し、Enter のまま足す。</summary>
    [Fact]
    public Task 足すだけの欄は素のEnterでも足す() => UiThread.Run(() =>
    {
        var box = Make("http://localhost:5173", submitAdds: true);

        box.Control.HandleEnter(ModifierKeys.None);
        Assert.Equal(["add"], box.Ran);
    });
}

using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Chmonos.App.Controls;
using Chmonos.App.Tests.Support;

namespace Chmonos.App.Tests;

/// <summary>
/// バリエーション・ローカルファイルの欄の見出しは、帯のどこを押しても開閉し、中のボタンでは開閉しない（ユーザ判断 2026-12-11・P4）。
/// 押した所で開閉するかの判定と、開閉の印の切り替えを確かめる（マウスの出来事そのものは台で起こせないので、判定の関数を直に呼ぶ）
/// </summary>
public class HeaderClickToggleTests
{
    private sealed record Header(Border Root, ToggleButton Triangle, TextBlock Title, Button Add, TextBlock InsideButton);

    private static Header Make()
    {
        var triangle = new ToggleButton();
        var title = new TextBlock { Text = "ローカルファイル" };
        var inside = new TextBlock { Text = "追加…" };
        var add = new Button { Content = inside };
        var row = new StackPanel();
        row.Children.Add(triangle);
        row.Children.Add(title);
        row.Children.Add(add);
        var root = new Border { Child = row };
        return new Header(root, triangle, title, add, inside);
    }

    [Fact]
    public Task 見出しの字や空いた所を押すと開閉する() => UiThread.Run(() =>
    {
        var header = Make();

        Assert.True(HeaderClickToggle.ShouldToggle(header.Title, header.Root));
        Assert.True(HeaderClickToggle.ShouldToggle(header.Root, header.Root));
        Assert.True(HeaderClickToggle.Toggle(header.Root));
        Assert.True(header.Triangle.IsChecked);
        Assert.True(HeaderClickToggle.Toggle(header.Root));
        Assert.False(header.Triangle.IsChecked);
    });

    [Fact]
    public Task 見出しの中のボタンと三角そのものを押しても_見出しの側では開閉しない() => UiThread.Run(() =>
    {
        var header = Make();

        // ボタンの中の字を押しても、ボタンの操作だけ
        Assert.False(HeaderClickToggle.ShouldToggle(header.InsideButton, header.Root));
        Assert.False(HeaderClickToggle.ShouldToggle(header.Add, header.Root));
        // 三角は自分で開閉するので、見出しの側でもう一度切り替えると元に戻ってしまう
        Assert.False(HeaderClickToggle.ShouldToggle(header.Triangle, header.Root));
    });

    [Fact]
    public Task 開閉の印が押せないときは何もしない() => UiThread.Run(() =>
    {
        var header = Make();
        header.Triangle.IsEnabled = false;

        Assert.False(HeaderClickToggle.Toggle(header.Root));
        Assert.NotEqual(true, header.Triangle.IsChecked);
    });
}

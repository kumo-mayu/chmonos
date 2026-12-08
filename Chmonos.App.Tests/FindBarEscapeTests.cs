using System.Windows;
using System.Windows.Controls;
using Chmonos.App.Tests.Support;

namespace Chmonos.App.Tests;

/// <summary>画面内検索の帯の ↑・↓・× にいる時の Esc は、帯を閉じる側へ回す（Gemini レビュー F1）。</summary>
public sealed class FindBarEscapeTests
{
    private static (Border Bar, Button Close, Button Outside) Build()
    {
        var close = new Button { Content = "×" };
        var bar = new Border { Child = new StackPanel { Children = { new TextBox(), close } } };
        var outside = new Button { Content = "外" };
        var root = new Grid { Children = { bar, outside } };
        root.Measure(new Size(400, 200));
        return (bar, close, outside);
    }

    [Fact]
    public Task 帯のボタンにいる時は帯の中とみなす() => UiThread.Run(() =>
    {
        var (bar, close, _) = Build();

        Assert.True(MainWindow.IsInFindBar(close, bar));
    });

    [Fact]
    public Task 帯の外や閉じた帯では帯の中とみなさない() => UiThread.Run(() =>
    {
        var (bar, close, outside) = Build();

        Assert.False(MainWindow.IsInFindBar(outside, bar));
        Assert.False(MainWindow.IsInFindBar(null, bar));

        bar.Visibility = Visibility.Collapsed;
        Assert.False(MainWindow.IsInFindBar(close, bar));
    });
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Chmonos.App.Controls;
using Chmonos.App.Tests.Support;

namespace Chmonos.App.Tests;

/// <summary>折り返しても行の頭が揃い、行の間が空く並べ方（<see cref="GapWrapPanel"/>）の置き方。</summary>
public class GapWrapPanelTests
{
    private static GapWrapPanel Build(double width, params FrameworkElement[] children)
    {
        var panel = new GapWrapPanel { Gap = 6, LineGap = 4 };
        foreach (var child in children)
        {
            panel.Children.Add(child);
        }

        panel.Measure(new Size(width, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
        return panel;
    }

    private static Border Box(double width) => new() { Width = width, Height = 20 };

    [Fact]
    public Task ちょうど入る幅では1行に並ぶ() => UiThread.Run(() =>
    {
        var last = Box(40);
        var panel = Build(106, Box(60), last);

        Assert.Equal(new Size(106, 20), panel.DesiredSize);
        Assert.Equal(new Rect(66, 0, 40, 20), LayoutInformation.GetLayoutSlot(last));
    });

    [Fact]
    public Task 折り返した行は左端から始まり_上の行との間が空く() => UiThread.Run(() =>
    {
        var last = Box(40);
        var panel = Build(105, Box(60), last);

        Assert.Equal(new Size(60, 44), panel.DesiredSize);
        Assert.Equal(new Rect(0, 24, 40, 20), LayoutInformation.GetLayoutSlot(last));
    });

    [Fact]
    public Task 出していない子は_間も取らない() => UiThread.Run(() =>
    {
        var hidden = Box(30);
        hidden.Visibility = Visibility.Collapsed;
        var last = Box(40);
        Build(200, hidden, last);

        Assert.Equal(new Rect(0, 0, 40, 20), LayoutInformation.GetLayoutSlot(last));
    });
}

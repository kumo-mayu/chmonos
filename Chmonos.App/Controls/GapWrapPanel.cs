using System.Windows;
using System.Windows.Controls;

namespace Chmonos.App.Controls;

/// <summary>
/// 横に並べて折り返し、間（<see cref="Gap"/>・<see cref="LineGap"/>）をパネルが空ける。操作のボタンの並びに使う。
///
/// <see cref="WrapPanel"/> でボタンの左の余白を間にすると、折り返した行の先頭にも余白が残って字下げに見え、
/// 上下の行の間は空かずに枠どうしが付く。
/// </summary>
public sealed class GapWrapPanel : Panel
{
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(
        nameof(Gap), typeof(double), typeof(GapWrapPanel),
        new FrameworkPropertyMetadata(6.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty LineGapProperty = DependencyProperty.Register(
        nameof(LineGap), typeof(double), typeof(GapWrapPanel),
        new FrameworkPropertyMetadata(6.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>同じ行の子と子の間。</summary>
    public double Gap
    {
        get => (double)GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    /// <summary>折り返した行と行の間。</summary>
    public double LineGap
    {
        get => (double)GetValue(LineGapProperty);
        set => SetValue(LineGapProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        }

        return Layout(availableSize.Width, arrange: false);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width, arrange: true);
        return finalSize;
    }

    /// <summary>行を決める。測る時と置く時で同じ決め方にする（食い違うと、測った高さと置いた位置がずれる）。</summary>
    private Size Layout(double width, bool arrange)
    {
        var line = new List<UIElement>();
        var lineWidth = 0.0;
        var lineHeight = 0.0;
        var top = 0.0;
        var widest = 0.0;

        void EndLine()
        {
            if (arrange)
            {
                var x = 0.0;
                foreach (var child in line)
                {
                    child.Arrange(new Rect(x, top, child.DesiredSize.Width, lineHeight));
                    x += child.DesiredSize.Width + Gap;
                }
            }

            widest = Math.Max(widest, lineWidth);
            top += lineHeight;
            line.Clear();
            lineWidth = 0;
            lineHeight = 0;
        }

        foreach (UIElement child in InternalChildren)
        {
            // 出していない子と空の文は、間も取らない（取ると次の子が字下げに見える）
            var size = child.DesiredSize;
            if (size.Width <= 0)
            {
                if (arrange)
                {
                    child.Arrange(new Rect(0, top, 0, 0));
                }

                continue;
            }

            // 測った幅で置いた時に、丸めの誤差で最後の子が次の行へ落ちないだけの遊び
            const double slack = 0.01;
            if (line.Count > 0 && lineWidth + Gap + size.Width > width + slack)
            {
                EndLine();
                top += LineGap;
            }

            lineWidth += (line.Count > 0 ? Gap : 0) + size.Width;
            lineHeight = Math.Max(lineHeight, size.Height);
            line.Add(child);
        }

        EndLine();
        return new Size(widest, top);
    }
}

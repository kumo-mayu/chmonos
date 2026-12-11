using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Chmonos.App.Controls;

/// <summary>
/// つまみ2つの1本のスライダー（下限と上限。ユーザ判断 2026-12-11・Q3。WPF に無いので作った）。
///
/// 値は位置（<see cref="Minimum"/>〜<see cref="Maximum"/>）で持ち、数への割り戻しは ViewModel がする（対数の配り方などは VM の物を使う）。
/// つまみはそれぞれ Tab で止まり、←→・Home・End・PageUp・PageDown で動く。**追い越さない**：下は上を、上は下を越えない（同じ値は許す。ちょうどその数を指せる）。
/// 同じ値でも重ならないよう、下のつまみは値の左、上のつまみは値の右に描く。
/// </summary>
public sealed class RangeSlider : FrameworkElement
{
    /// <summary>つまみの幅（px）。普通のスライダーのつまみと同じ大きさ（Controls.xaml の SliderThumb の形）。</summary>
    internal const double ThumbWidth = 11;

    private const double ThumbHeight = 18;
    private const double TrackHeight = 4;
    private const double TickHeight = 4;

    private readonly Grid _root = new();
    private readonly Canvas _canvas = new() { Height = ThumbHeight, ClipToBounds = false };
    private readonly Border _track = new() { Height = TrackHeight, BorderThickness = new Thickness(1) };
    private readonly Rectangle _selection = new() { Height = TrackHeight };
    private readonly TickBar _ticks = new() { Height = TickHeight, Margin = new Thickness(0, 2, 0, 0), Placement = TickBarPlacement.Bottom };

    public RangeSlider()
    {
        Lower = new RangeSliderThumb(this, isLower: true);
        Upper = new RangeSliderThumb(this, isLower: false);

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _canvas.Children.Add(_track);
        _canvas.Children.Add(_selection);
        _canvas.Children.Add(Lower);
        _canvas.Children.Add(Upper);
        Grid.SetRow(_ticks, 1);
        _root.Children.Add(_canvas);
        _root.Children.Add(_ticks);

        _track.SetResourceReference(Border.BackgroundProperty, "SliderTrack");
        _track.SetResourceReference(Border.BorderBrushProperty, "SliderTrackBorder");
        _selection.SetResourceReference(Shape.FillProperty, "Accent");
        _ticks.SetResourceReference(TickBar.FillProperty, "SliderTick");

        // 目盛はつまみの中心が通る幅に引く（下のつまみの右端〜上のつまみの左端が値の位置）
        _ticks.Margin = new Thickness(ThumbWidth, 2, ThumbWidth, 0);
        _ticks.SetBinding(TickBar.MinimumProperty, new System.Windows.Data.Binding(nameof(Minimum)) { Source = this });
        _ticks.SetBinding(TickBar.MaximumProperty, new System.Windows.Data.Binding(nameof(Maximum)) { Source = this });
        _ticks.SetBinding(TickBar.TickFrequencyProperty, new System.Windows.Data.Binding(nameof(TickFrequency)) { Source = this });

        AddVisualChild(_root);
        AddLogicalChild(_root);
        _canvas.MouseLeftButtonDown += OnTrackDown;
        _canvas.Background = Brushes.Transparent;
        SnapsToDevicePixels = true;
    }

    internal RangeSliderThumb Lower { get; }

    internal RangeSliderThumb Upper { get; }

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(RangeSlider), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(RangeSlider), new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty LowerValueProperty = DependencyProperty.Register(
        nameof(LowerValue), typeof(double), typeof(RangeSlider),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty UpperValueProperty = DependencyProperty.Register(
        nameof(UpperValue), typeof(double), typeof(RangeSlider),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty SmallChangeProperty = DependencyProperty.Register(
        nameof(SmallChange), typeof(double), typeof(RangeSlider), new PropertyMetadata(1.0));

    public static readonly DependencyProperty LargeChangeProperty = DependencyProperty.Register(
        nameof(LargeChange), typeof(double), typeof(RangeSlider), new PropertyMetadata(10.0));

    public static readonly DependencyProperty TickFrequencyProperty = DependencyProperty.Register(
        nameof(TickFrequency), typeof(double), typeof(RangeSlider), new PropertyMetadata(10.0));

    public static readonly DependencyProperty LowerNameProperty = DependencyProperty.Register(
        nameof(LowerName), typeof(string), typeof(RangeSlider), new PropertyMetadata(string.Empty, OnLowerName));

    public static readonly DependencyProperty UpperNameProperty = DependencyProperty.Register(
        nameof(UpperName), typeof(string), typeof(RangeSlider), new PropertyMetadata(string.Empty, OnUpperName));

    public static readonly DependencyProperty LowerAutomationIdProperty = DependencyProperty.Register(
        nameof(LowerAutomationId), typeof(string), typeof(RangeSlider),
        new PropertyMetadata(string.Empty, (d, e) => AutomationProperties.SetAutomationId(((RangeSlider)d).Lower, (string?)e.NewValue ?? string.Empty)));

    public static readonly DependencyProperty UpperAutomationIdProperty = DependencyProperty.Register(
        nameof(UpperAutomationId), typeof(string), typeof(RangeSlider),
        new PropertyMetadata(string.Empty, (d, e) => AutomationProperties.SetAutomationId(((RangeSlider)d).Upper, (string?)e.NewValue ?? string.Empty)));

    /// <summary>読み上げで値として言う文（「500円」「下限なし」など）。位置（0〜100）は数として意味が無いので、数の方を言わせる。</summary>
    public static readonly DependencyProperty LowerValueTextProperty = DependencyProperty.Register(
        nameof(LowerValueText), typeof(string), typeof(RangeSlider), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty UpperValueTextProperty = DependencyProperty.Register(
        nameof(UpperValueText), typeof(string), typeof(RangeSlider), new PropertyMetadata(string.Empty));

    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }

    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    public double LowerValue { get => (double)GetValue(LowerValueProperty); set => SetValue(LowerValueProperty, value); }

    public double UpperValue { get => (double)GetValue(UpperValueProperty); set => SetValue(UpperValueProperty, value); }

    public double SmallChange { get => (double)GetValue(SmallChangeProperty); set => SetValue(SmallChangeProperty, value); }

    public double LargeChange { get => (double)GetValue(LargeChangeProperty); set => SetValue(LargeChangeProperty, value); }

    public double TickFrequency { get => (double)GetValue(TickFrequencyProperty); set => SetValue(TickFrequencyProperty, value); }

    public string LowerName { get => (string)GetValue(LowerNameProperty); set => SetValue(LowerNameProperty, value); }

    public string UpperName { get => (string)GetValue(UpperNameProperty); set => SetValue(UpperNameProperty, value); }

    public string LowerAutomationId { get => (string)GetValue(LowerAutomationIdProperty); set => SetValue(LowerAutomationIdProperty, value); }

    public string UpperAutomationId { get => (string)GetValue(UpperAutomationIdProperty); set => SetValue(UpperAutomationIdProperty, value); }

    public string LowerValueText { get => (string)GetValue(LowerValueTextProperty); set => SetValue(LowerValueTextProperty, value); }

    public string UpperValueText { get => (string)GetValue(UpperValueTextProperty); set => SetValue(UpperValueTextProperty, value); }

    private static void OnLowerName(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => AutomationProperties.SetName(((RangeSlider)d).Lower, (string?)e.NewValue ?? string.Empty);

    private static void OnUpperName(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => AutomationProperties.SetName(((RangeSlider)d).Upper, (string?)e.NewValue ?? string.Empty);

    /// <summary>
    /// 片方のつまみを動かす。**相手を越えない所で止める**（VM も止めるが、部品の側でも止めて、つまみが一瞬でも入れ替わって見えないようにする）。
    /// 値はバインドを残したまま書く（<see cref="DependencyObject.SetCurrentValue"/>）。VM が丸めて知らせ直した値がそのまま位置になる
    /// </summary>
    internal void Move(bool lower, double value)
    {
        var low = Math.Min(Minimum, Maximum);
        var high = Math.Max(Minimum, Maximum);
        if (lower)
        {
            SetCurrentValue(LowerValueProperty, Math.Clamp(value, low, Math.Clamp(UpperValue, low, high)));
        }
        else
        {
            SetCurrentValue(UpperValueProperty, Math.Clamp(value, Math.Clamp(LowerValue, low, high), high));
        }
    }

    /// <summary>
    /// つまみのキー。←↓ で減らし →↑ で増やす（普通のスライダーと同じ向き）。Home・End はそのつまみの動ける端
    /// （下のつまみの End は上のつまみの所、上のつまみの Home は下のつまみの所）。修飾キー付きは受けない（割り当てに渡す）。
    /// </summary>
    internal bool HandleKey(bool lower, Key key)
    {
        var current = lower ? LowerValue : UpperValue;
        double? step = key switch
        {
            Key.Left or Key.Down => -SmallChange,
            Key.Right or Key.Up => SmallChange,
            Key.PageDown => -LargeChange,
            Key.PageUp => LargeChange,
            _ => null,
        };

        if (key is Key.Home or Key.End)
        {
            Move(lower, key == Key.Home ? (lower ? Minimum : LowerValue) : (lower ? UpperValue : Maximum));
            return true;
        }

        if (step is not { } delta || delta == 0)
        {
            return false;
        }

        // VM が数へ丸めて同じ位置へ戻すと、1刻みではつまみが動かない（対数の左端では位置 1〜4 が同じ 0 に丸まる）。
        // 位置が変わるまで刻みを重ねる。端を越えたらそこで止める
        for (var times = 1; ; times++)
        {
            var target = current + (delta * times);
            Move(lower, target);
            var now = lower ? LowerValue : UpperValue;
            if (now != current || target <= Math.Min(Minimum, Maximum) || target >= Math.Max(Minimum, Maximum))
            {
                return true;
            }
        }
    }

    /// <summary>値の動く幅（px）。つまみ2つぶんを除いた所。</summary>
    private double Usable => Math.Max(1, _canvas.ActualWidth - (2 * ThumbWidth));

    private double Span => Math.Max(double.Epsilon, Maximum - Minimum);

    /// <summary>値の位置（px。下のつまみの右端＝上のつまみの左端）。</summary>
    private double XOf(double value) => ThumbWidth + (Math.Clamp((value - Minimum) / Span, 0, 1) * Usable);

    internal double ValueAt(double x) => Minimum + (Math.Clamp((x - ThumbWidth) / Usable, 0, 1) * Span);

    /// <summary>
    /// 帯を押したら、近い方のつまみをそこへ寄せて、そのつまみに止まる（同じ所なら、押した側に合わせて選ぶ）。
    /// つまみの上を押したときはつまみが受けて止める（Thumb が Handled にする）ので、ここへは来ない
    /// </summary>
    private void OnTrackDown(object sender, MouseButtonEventArgs e)
    {
        var x = e.GetPosition(_canvas).X;
        var lowX = XOf(LowerValue);
        var highX = XOf(UpperValue);
        var lower = Math.Abs(x - lowX) < Math.Abs(x - highX) || (lowX == highX && x < lowX);
        Move(lower, ValueAt(x));
        (lower ? Lower : Upper).Focus();
        e.Handled = true;
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _root;

    protected override System.Collections.IEnumerator LogicalChildren => new[] { _root }.GetEnumerator();

    protected override Size MeasureOverride(Size availableSize)
    {
        _root.Measure(availableSize);
        return _root.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _root.Arrange(new Rect(finalSize));
        var width = _canvas.ActualWidth;
        var top = (ThumbHeight - TrackHeight) / 2;

        _track.Width = Math.Max(0, width - (2 * ThumbWidth) + 2);
        Canvas.SetLeft(_track, ThumbWidth - 1);
        Canvas.SetTop(_track, top);

        var lowX = XOf(LowerValue);
        var highX = XOf(UpperValue);
        _selection.Width = Math.Max(0, highX - lowX);
        Canvas.SetLeft(_selection, lowX);
        Canvas.SetTop(_selection, top);

        Canvas.SetLeft(Lower, lowX - ThumbWidth);
        Canvas.SetLeft(Upper, highX);
        return finalSize;
    }
}

/// <summary>
/// <see cref="RangeSlider"/> のつまみ1つ。Tab で止まり、キーで値を動かす。
/// 矢印を値へ渡すかを型で決めている所（割り当て・画像送り・並びの移動）は、この型もスライダーとして扱う。
/// </summary>
public sealed class RangeSliderThumb : Thumb
{
    private readonly RangeSlider _owner;
    private double _grab;

    internal RangeSliderThumb(RangeSlider owner, bool isLower)
    {
        _owner = owner;
        IsLower = isLower;
        Width = RangeSlider.ThumbWidth;
        Height = 18;
        Focusable = true;
        IsTabStop = true;
        Cursor = Cursors.Hand;
        SetResourceReference(TemplateProperty, "RangeSliderThumbTemplate");

        // 尖った角が値の位置（下は右下・上は左下）。同じ値で並んでも、2つが向かい合う形で読める
        SetResourceReference(TagProperty, isLower ? "RangeSliderThumbLower" : "RangeSliderThumbUpper");
        DragStarted += (_, e) => _grab = e.HorizontalOffset;
        DragDelta += (_, _) =>
        {
            var x = Mouse.GetPosition((IInputElement)VisualParent).X - _grab;
            _owner.Move(IsLower, _owner.ValueAt(IsLower ? x + RangeSlider.ThumbWidth : x));
        };
    }

    public bool IsLower { get; }

    internal RangeSlider Owner => _owner;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        base.OnMouseLeftButtonDown(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.None && _owner.HandleKey(IsLower, e.Key))
        {
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new RangeSliderThumbPeer(this);
}

/// <summary>
/// つまみの読み上げ。スライダーとして名前（「価格の下限」）と値を言う。値の範囲（位置）は自動操作から動かせるように出し、
/// 言わせる値は数の文（<see cref="RangeSlider.LowerValueText"/>）にする。
/// </summary>
internal sealed class RangeSliderThumbPeer(RangeSliderThumb owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider, IValueProvider
{
    private RangeSlider Slider => owner.Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

    protected override string GetClassNameCore() => nameof(RangeSliderThumb);

    protected override bool IsContentElementCore() => true;

    protected override bool IsControlElementCore() => true;

    public override object? GetPattern(PatternInterface patternInterface) => patternInterface switch
    {
        PatternInterface.RangeValue => this,
        PatternInterface.Value => this,
        _ => base.GetPattern(patternInterface),
    };

    double IRangeValueProvider.Value => owner.IsLower ? Slider.LowerValue : Slider.UpperValue;

    bool IRangeValueProvider.IsReadOnly => !owner.IsEnabled;

    double IRangeValueProvider.Maximum => Slider.Maximum;

    double IRangeValueProvider.Minimum => Slider.Minimum;

    double IRangeValueProvider.LargeChange => Slider.LargeChange;

    double IRangeValueProvider.SmallChange => Slider.SmallChange;

    void IRangeValueProvider.SetValue(double value) => Slider.Move(owner.IsLower, value);

    string IValueProvider.Value => owner.IsLower ? Slider.LowerValueText : Slider.UpperValueText;

    bool IValueProvider.IsReadOnly => true;

    void IValueProvider.SetValue(string value) => throw new InvalidOperationException("値は位置で動かします。");
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Chmonos.App.Controls;

/// <summary>
/// 検索欄の右端の ×（型は App.xaml の ClearFieldButton）を、ViewModel にクリアのコマンドが無い欄でも使えるようにする。
/// 押すと欄の字を空にして欄へフォーカスを戻す。字のある間だけ出す——結び付けた値は Delay で遅れて入るので、
/// それで出し入れすると打った字と食い違う。欄そのものの字で決める（Gemini の画面のレビュー §4：全部の検索欄に ×）
/// </summary>
public static class ClearTextButton
{
    public static readonly DependencyProperty TargetProperty =
        DependencyProperty.RegisterAttached("Target", typeof(TextBox), typeof(ClearTextButton),
            new PropertyMetadata(null, OnTargetChanged));

    public static TextBox? GetTarget(DependencyObject d) => (TextBox?)d.GetValue(TargetProperty);
    public static void SetTarget(DependencyObject d, TextBox? value) => d.SetValue(TargetProperty, value);

    // 欄ごとの「字が変わった」の受け口。外すときに同じ物を外すため、ボタンに預ける
    private static readonly DependencyProperty HandlerProperty =
        DependencyProperty.RegisterAttached("Handler", typeof(TextChangedEventHandler), typeof(ClearTextButton));

    private static void OnTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ButtonBase button)
            return;
        if (e.OldValue is TextBox old && button.GetValue(HandlerProperty) is TextChangedEventHandler oldHandler)
            old.TextChanged -= oldHandler;
        button.Click -= OnClick;
        if (e.NewValue is not TextBox target)
            return;

        TextChangedEventHandler handler = (_, _) => Update(button, target);
        button.SetValue(HandlerProperty, handler);
        target.TextChanged += handler;
        button.Click += OnClick;
        Update(button, target);
    }

    private static void Update(ButtonBase button, TextBox target)
        => button.Visibility = target.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    private static void OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not DependencyObject d || GetTarget(d) is not { } target)
            return;
        target.Clear();
        target.Focus();
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Chmonos.App.Controls;

/// <summary>
/// 検索の書き方の案内。既定は入力欄の下の1行（詳しくはホバー）。<see cref="IsButton"/> を入れると、
/// 押して開閉する「?」ボタンと早見表のポップアップになる。
/// </summary>
public partial class SearchSyntaxHint : UserControl
{
    public static readonly DependencyProperty IsButtonProperty = DependencyProperty.Register(
        nameof(IsButton), typeof(bool), typeof(SearchSyntaxHint),
        new PropertyMetadata(false, (d, _) => ((SearchSyntaxHint)d).Apply()));

    /// <summary>「?」ボタンとポップアップで出すか。</summary>
    public bool IsButton
    {
        get => (bool)GetValue(IsButtonProperty);
        set => SetValue(IsButtonProperty, value);
    }

    public static readonly DependencyProperty AllFieldsProperty = DependencyProperty.Register(
        nameof(AllFields), typeof(bool), typeof(SearchSyntaxHint),
        new PropertyMetadata(false, (d, _) => ((SearchSyntaxHint)d).Apply()));

    /// <summary>早見表に前置きをすべて出すか（検索画面）。切ると name・shop・memo だけ（<see cref="SearchSyntaxSheet.AllFields"/>）。</summary>
    public bool AllFields
    {
        get => (bool)GetValue(AllFieldsProperty);
        set => SetValue(AllFieldsProperty, value);
    }

    public SearchSyntaxHint()
    {
        InitializeComponent();
        Apply();
    }

    /// <summary>早見表が開いているか（試験で読む）。</summary>
    public bool IsSheetOpen => SheetPopup.IsOpen;

    private void Apply()
    {
        LineHint.Visibility = IsButton ? Visibility.Collapsed : Visibility.Visible;
        ButtonHint.Visibility = IsButton ? Visibility.Visible : Visibility.Collapsed;
        Sheet.AllFields = AllFields;
    }

    // 開いたら中へ止まり先を移す。読み上げが中身を読み、Esc で閉じられるように
    private void OnSheetOpened(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => SheetPanel.Focus());

    private void OnSheetClosed(object? sender, EventArgs e)
    {
        // 外を押して閉じたときは押した先を奪わない。止まり先が行き場を失ったときだけボタンへ戻す（保存した検索の一覧と同じ）
        if (Keyboard.FocusedElement is null || SheetPanel.IsKeyboardFocusWithin)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (Keyboard.FocusedElement is null || SheetPanel.IsKeyboardFocusWithin)
                {
                    SheetButton.Focus();
                }
            });
        }
    }

    private void OnSheetKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SheetPopup.IsOpen = false;
            SheetButton.Focus();
            e.Handled = true;
        }
    }
}

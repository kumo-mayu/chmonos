using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Chmonos.App.Controls;

/// <summary>
/// 検索と追加を1本にした欄（タグの管理・属性の管理の左。ユーザ指示 2026-10-02）。
/// 打つと一覧が絞られる。欄の右の「追加」か Ctrl+Enter で <see cref="AddCommand"/>、欄で Enter を押すと <see cref="SubmitCommand"/> が動く
/// （探すのと足すのを兼ねる欄では、Enter は探す・選ぶだけで足さない。ユーザ判断 2026-12-11・A1。足すだけの欄は Submit に Add と同じ物を渡す）。
/// 足せなかった理由は <see cref="NoticeText"/> として欄のすぐ下に出す
/// </summary>
public partial class SearchAddBox : UserControl
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(nameof(Text), typeof(string), typeof(SearchAddBox),
            new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty PlaceholderProperty =
        DependencyProperty.Register(nameof(Placeholder), typeof(string), typeof(SearchAddBox),
            new PropertyMetadata(string.Empty, (d, e) => ((SearchAddBox)d).Watermark.Text = e.NewValue as string ?? string.Empty));

    /// <summary>欄のすぐ下の1行（「既にあります」）。空でも1行分の場所は残る（出入りで下の一覧が動かないように）。</summary>
    public static readonly DependencyProperty NoticeTextProperty =
        DependencyProperty.Register(nameof(NoticeText), typeof(string), typeof(SearchAddBox),
            new PropertyMetadata(string.Empty, (d, e) => ((SearchAddBox)d).Notice.Text = e.NewValue as string ?? string.Empty));

    /// <summary>欄の下の知らせが、打ち直しや別の操作の要る物か（警告の色）。足せたことを言うときは false にする。</summary>
    public static readonly DependencyProperty NoticeIsWarningProperty =
        DependencyProperty.Register(nameof(NoticeIsWarning), typeof(bool), typeof(SearchAddBox), new PropertyMetadata(true));

    /// <summary>「追加」を押したとき。</summary>
    public static readonly DependencyProperty AddCommandProperty =
        DependencyProperty.Register(nameof(AddCommand), typeof(ICommand), typeof(SearchAddBox));

    /// <summary>欄で素の Enter を押したとき。探すのと足すのを兼ねる欄では足さない（同じ名前を選ぶ・何もしない）。</summary>
    public static readonly DependencyProperty SubmitCommandProperty =
        DependencyProperty.Register(nameof(SubmitCommand), typeof(ICommand), typeof(SearchAddBox));

    /// <summary>
    /// 「追加」の吹き出し。探すのと足すのを兼ねる欄では Ctrl+Enter を出す（Enter では足さないので、足すキーを見せる）。
    /// 足すだけの欄（Enter で足す）は付けなくてよい
    /// </summary>
    public static readonly DependencyProperty AddToolTipProperty =
        DependencyProperty.Register(nameof(AddToolTip), typeof(string), typeof(SearchAddBox),
            new PropertyMetadata(null, (d, e) => ((SearchAddBox)d).AddButton.ToolTip = e.NewValue as string));

    public string? AddToolTip
    {
        get => (string?)GetValue(AddToolTipProperty);
        set => SetValue(AddToolTipProperty, value);
    }

    /// <summary>
    /// 欄の右端に検索の書き方の「?」を出すか（タグ・属性の管理。ユーザ判断 2026-12-11・§8：欄の下の常設の案内をやめ、検索画面の欄と同じ形にそろえる）。
    /// 足すだけの欄（設定・アバター）は書き方を使わないので出さない
    /// </summary>
    public static readonly DependencyProperty ShowsSyntaxHintProperty =
        DependencyProperty.Register(nameof(ShowsSyntaxHint), typeof(bool), typeof(SearchAddBox),
            new PropertyMetadata(false, (d, e) => ((SearchAddBox)d).ApplySyntaxHint((bool)e.NewValue)));

    public bool ShowsSyntaxHint
    {
        get => (bool)GetValue(ShowsSyntaxHintProperty);
        set => SetValue(ShowsSyntaxHintProperty, value);
    }

    // 「?」は幅 22＋右の空き 5、× は約 22。打った文字が「?」と × の下に潜らないよう、その分だけ右を空ける（× は「?」の左）
    private void ApplySyntaxHint(bool shows)
    {
        SyntaxHint.Visibility = shows ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Margin = shows ? new Thickness(0, 0, 30, 0) : new Thickness(0, 0, 5, 0);
        Input.Padding = shows ? new Thickness(8, 0, 56, 0) : new Thickness(8, 0, 30, 0);
        Watermark.Margin = shows ? new Thickness(10, 0, 32, 0) : new Thickness(10, 0, 0, 0);
    }

    public SearchAddBox()
    {
        InitializeComponent();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public string NoticeText
    {
        get => (string)GetValue(NoticeTextProperty);
        set => SetValue(NoticeTextProperty, value);
    }

    public bool NoticeIsWarning
    {
        get => (bool)GetValue(NoticeIsWarningProperty);
        set => SetValue(NoticeIsWarningProperty, value);
    }

    public ICommand? AddCommand
    {
        get => (ICommand?)GetValue(AddCommandProperty);
        set => SetValue(AddCommandProperty, value);
    }

    public ICommand? SubmitCommand
    {
        get => (ICommand?)GetValue(SubmitCommandProperty);
        set => SetValue(SubmitCommandProperty, value);
    }

    /// <summary>
    /// 読み上げ・自動操作が見る欄の名前。部品に付けた名前は中の欄まで届かないので写す（SuggestBox と同じ）
    /// </summary>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (Input is not null && e.Property == System.Windows.Automation.AutomationProperties.NameProperty)
        {
            System.Windows.Automation.AutomationProperties.SetName(Input, e.NewValue as string ?? string.Empty);
        }
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        Watermark.Visibility = Input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        // 空白だけでは足せない（押しても「名前を入れてください」と言うだけになる）ので、押せないままにする
        AddButton.IsEnabled = Input.Text.Trim().Length > 0;
    }

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = HandleEnter(Keyboard.Modifiers);
        }
    }

    /// <summary>
    /// 欄で Enter を押した。素の Enter は <see cref="SubmitCommand"/>（探す・選ぶ）、Ctrl+Enter は「追加」と同じ <see cref="AddCommand"/>
    /// （ユーザ判断 2026-12-11・A1：探すつもりの Enter で足されていた）。ほかの修飾キー付きは受けない。
    /// 修飾キーは引数で受ける（実キーボードの状態を読むと試験が左右される・docs/dev/app-tests.md）
    /// </summary>
    internal bool HandleEnter(ModifierKeys modifiers)
    {
        if (modifiers is not (ModifierKeys.None or ModifierKeys.Control))
        {
            return false;
        }

        // Ctrl+Enter は「追加」を押したのと同じ。空白だけで「追加」が押せない間は足さない
        var command = modifiers == ModifierKeys.None ? SubmitCommand
            : AddButton.IsEnabled ? AddCommand
            : null;

        // 打ってすぐ Enter を押すと、結び付けの待ち（Delay=200）で画面の側の文字がまだ前の物のまま。先に流し込む
        Input.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
        }

        // 窓の Ctrl+Enter（変換の「確認済みにして次へ」など）へ抜けさせない
        return true;
    }

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        // 打ってすぐ押すと、結び付けの待ち（Delay=200）で画面の側の文字がまだ前の物のまま。先に流し込む
        Input.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

        if (AddCommand?.CanExecute(null) == true)
        {
            AddCommand.Execute(null);
        }
    }
}

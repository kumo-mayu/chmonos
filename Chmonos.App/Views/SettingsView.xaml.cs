using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

public partial class SettingsView : UserControl
{
    /// <summary>
    /// ショートカットを打ち込む欄の印。窓全体のショートカットはこの欄では働かせない
    /// （Ctrl+F を割り当てようとして検索へ飛ばないため）。
    /// </summary>
    public const string ShortcutCaptureTag = "shortcut-capture";

    public SettingsView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private SettingsViewModel? _watched;

    /// <summary>
    /// 非表示にした商品の商品ページへ行って戻ると、流した位置が失われていた（open.md 50）。設定の画面は開くたびに作り直されるので、
    /// 商品ページへ移る直前の位置を静的な値に預け、戻って読み終えたときに1回だけ戻す。
    /// 読み終えるまで待つのは、行が入る前は画面が短く、その位置まで流せないため
    /// </summary>
    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_watched is not null)
        {
            _watched.OpeningItem -= RememberScroll;
            _watched.PropertyChanged -= OnSettingsChanged;
        }

        _watched = e.NewValue as SettingsViewModel;
        if (_watched is not null)
        {
            _watched.OpeningItem += RememberScroll;
            _watched.PropertyChanged += OnSettingsChanged;
        }
    }

    private void RememberScroll() => SettingsViewModel.PendingScrollOffset = PageScroll.VerticalOffset;

    private SettingsSearchFilter? _filter;

    /// <summary>字の型（Style）で、項目・説明・小見出し・区切り線を見分ける。説明は Caption を土台にした型（FieldNotice・EmptyNote）も含む。</summary>
    private SettingsSearchRole Classify(FrameworkElement element)
    {
        if (element is Border { Child: null, Height: 1 })
        {
            return SettingsSearchRole.Divider;
        }

        if (element is TextBlock block)
        {
            if (StyleChainHas(block, "AreaTitle") || StyleChainHas(block, "SubTitle"))
            {
                return SettingsSearchRole.Heading;
            }

            if (StyleChainHas(block, "Caption"))
            {
                return SettingsSearchRole.Note;
            }
        }

        return SettingsSearchRole.Row;
    }

    private bool StyleChainHas(FrameworkElement element, string resourceKey)
    {
        if (TryFindResource(resourceKey) is not Style target)
        {
            return false;
        }

        for (var style = element.Style; style is not null; style = style.BasedOn)
        {
            if (ReferenceEquals(style, target))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>探す欄の字が入ったら当てる。節の開閉は結び付けの値のまま（探している間の物は保存しない）。</summary>
    private void ApplySearch(SettingsViewModel settings)
    {
        _filter ??= new SettingsSearchFilter(SectionsPanel, Classify);
        settings.SearchMatchCount = _filter.Apply(settings.SearchText);
        PageScroll.ScrollToTop();
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && SettingsSearchBox.Text.Length > 0)
        {
            SettingsSearchBox.Clear();
            e.Handled = true;
        }
    }

    private void OnSettingsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.SearchText) && sender is SettingsViewModel searching)
        {
            ApplySearch(searching);
            return;
        }

        if (e.PropertyName != nameof(SettingsViewModel.IsLoading) || sender is not SettingsViewModel { IsLoading: false }
            || SettingsViewModel.PendingScrollOffset is not { } offset)
        {
            return;
        }

        SettingsViewModel.PendingScrollOffset = null;
        Dispatcher.BeginInvoke(() =>
        {
            PageScroll.UpdateLayout();
            PageScroll.ScrollToVerticalOffset(offset);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// 欄を選んでキーを押すと、そのキーに割り当てる（#43）。
    /// 修飾キーだけの段階ではまだ決めない。Backspace・Delete で外す。Tab は次の欄へ（奪うと抜けられない）。
    /// </summary>
    /// <summary>
    /// ショートカットの欄で割り当てずに通すキー。Tab・Shift+Tab は欄を移る、Esc はやめる。
    /// Shift+Tab を割り当てに取ると、キーボードだけでは前の欄へ戻れずに閉じ込められる。Ctrl+Tab などは割り当てられるまま残す
    /// </summary>
    internal static bool PassesThrough(Key key, ModifierKeys modifiers)
        => (modifiers == ModifierKeys.None && key is Key.Tab or Key.Escape)
            || (modifiers == ModifierKeys.Shift && key == Key.Tab);

    private void OnShortcutKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ShortcutRow row } || DataContext is not SettingsViewModel settings)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        if (PassesThrough(key, modifiers))
        {
            return;
        }

        e.Handled = true;
        settings.AssignShortcut(row, modifiers == ModifierKeys.None && key is Key.Back or Key.Delete
            ? string.Empty
            : Services.Shortcuts.Format(key, modifiers));
    }
}

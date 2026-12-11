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

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_watched is not null)
        {
            _watched.PropertyChanged -= OnSettingsChanged;
        }

        _watched = e.NewValue as SettingsViewModel;
        if (_watched is not null)
        {
            _watched.PropertyChanged += OnSettingsChanged;
        }
    }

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

    /// <summary>
    /// 探す欄の字が入ったら当てる。全カテゴリの枠を当て、当たった数を左の一覧へ渡す（今のカテゴリに当たりが無ければ、当たった最初のカテゴリへ移る）。
    /// 枠の Tag はカテゴリの鍵
    /// </summary>
    private void ApplySearch(SettingsViewModel settings)
    {
        _filter ??= new SettingsSearchFilter(SectionsPanel, Classify);
        settings.SearchMatchCount = _filter.Apply(settings.SearchText);
        settings.ApplyCategoryHits(settings.SearchMatchCount is null
            ? null
            : _filter.Hits
                .Where(hit => hit.Key.Tag is string)
                .GroupBy(hit => (string)hit.Key.Tag)
                .ToDictionary(group => group.Key, group => group.Sum(hit => hit.Value)));
        PageScroll.ScrollToTop();
    }

    /// <summary>
    /// カテゴリの一覧から右の中身へ移る（docs/spec/ui-keyboard.md）。Enter・→ で右の最初の操作できる所へ。
    /// Tab でも一覧の次（右の中身）へ移るが、→ は一覧を左右に並べた形から自然に手が行くので足す
    /// </summary>
    private void OnCategoryKeyDown(object sender, KeyEventArgs e)
    {
        // 上に横並びのときは ←→ がカテゴリを移るので、→ は中身へ渡さない
        if ((e.Key == Key.Enter || (e.Key == Key.Right && !_narrowCategories)) && Keyboard.Modifiers == ModifierKeys.None
            && PageScroll.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)))
        {
            e.Handled = true;
        }
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && SettingsSearchBox.Text.Length > 0)
        {
            SettingsSearchBox.Clear();
            e.Handled = true;
        }
    }

    /// <summary>
    /// カテゴリの一覧を左に置くのに要る幅。左の一覧 176 と、右の行でいちばん横に長い物（ショートカットの行：ラベル 220・欄 170・「既定に戻す」）が
    /// 枠と余白込みで切れずに収まる幅。幅 900 の窓（ナビを開いた形）で画面は 692 になり、これを下回る
    /// </summary>
    private const double SideCategoriesMinWidth = 780;

    private bool _narrowCategories;

    private static readonly ItemsPanelTemplate s_wrapPanel = new(new FrameworkElementFactory(typeof(WrapPanel)));

    private static readonly ItemsPanelTemplate s_stackPanel = new(new FrameworkElementFactory(typeof(StackPanel)));

    private void OnCategoryGridSizeChanged(object sender, SizeChangedEventArgs e)
        => ApplyCategoryLayout(e.NewSize.Width < SideCategoriesMinWidth);

    /// <summary>狭いときはカテゴリの一覧を上に横並び、広いときは左に縦並びにする。</summary>
    private void ApplyCategoryLayout(bool narrow)
    {
        if (narrow == _narrowCategories)
        {
            return;
        }

        _narrowCategories = narrow;
        CategoryTopRow.Height = narrow ? GridLength.Auto : new GridLength(0);
        CategoryColumn.Width = new GridLength(narrow ? 0 : 176);
        Grid.SetRow(CategoryPane, narrow ? 0 : 1);
        Grid.SetColumnSpan(CategoryPane, narrow ? 2 : 1);
        CategoryPane.BorderThickness = narrow ? new Thickness(0, 0, 0, 1) : new Thickness(0, 0, 1, 0);
        CategoryList.ItemsPanel = narrow ? s_wrapPanel : s_stackPanel;
    }

    private void OnSettingsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.SearchText) && sender is SettingsViewModel searching)
        {
            ApplySearch(searching);
        }
        else if (e.PropertyName == nameof(SettingsViewModel.SelectedCategory))
        {
            // カテゴリを替えたら右は頭から見せる（前のカテゴリの流した位置は別の中身なので意味が無い）
            PageScroll.ScrollToTop();
        }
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

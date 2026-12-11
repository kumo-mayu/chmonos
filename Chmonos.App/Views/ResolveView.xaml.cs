using System.Windows;
using System.Windows.Controls;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

public partial class ResolveView : UserControl
{
    private ResolveViewModel? _model;

    public ResolveView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_model is not null)
            {
                _model.DecisionFocusRequested -= OnDecisionFocusRequested;
                _model.CandidatesFocusRequested -= OnCandidatesFocusRequested;
                _model.ItemIdFocusRequested -= OnItemIdFocusRequested;
                _model.ListFocusRequested -= OnListFocusRequested;
                _model.PropertyChanged -= OnModelPropertyChanged;
            }

            _model = DataContext as ResolveViewModel;
            if (_model is not null)
            {
                _model.DecisionFocusRequested += OnDecisionFocusRequested;
                _model.CandidatesFocusRequested += OnCandidatesFocusRequested;
                _model.ItemIdFocusRequested += OnItemIdFocusRequested;
                _model.ListFocusRequested += OnListFocusRequested;
                _model.PropertyChanged += OnModelPropertyChanged;
            }
        };
    }

    /// <summary>
    /// 商品IDの欄の上に落とされた物も、ウィンドウと同じ振り分けに回す（ユーザ指示 2026-09-17：画面のどこに落としても同じ）。
    /// 欄は文字のドロップを自分で受けて止めるので、ウィンドウまで届かない。欄のドロップを切ると、今度はその場所が受け先から外れて何も起きない
    /// （実際にドラッグして確かめた）。先に受けて、欄には渡さない。
    /// </summary>
    private void OnIdBoxPreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) || MainWindow.ReadText(e.Data) is not null
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnIdBoxPreviewDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (Window.GetWindow(this)?.DataContext is MainViewModel main)
        {
            MainWindow.Handle(main, e.Data.GetData(DataFormats.FileDrop) as string[], MainWindow.ReadText(e.Data),
                e.Data.GetDataPresent(DataFormats.Bitmap));
        }
    }

    /// <summary>
    /// 「BOOTHに無い商品として登録する」の枠に落とした画像は、登録と一緒に入れる画像として添える（ユーザ判断 2026-09-29）。
    /// **画像だけのときに限って受ける。**zip や商品ページはいつも通りウィンドウの振り分け（取り込み・商品IDとして入れる）に任せる。
    /// 画像も普段は振り分けで「取り込み」に積まれてしまうので、この枠の上だけは先に受けて止める。
    /// </summary>
    private void OnLocalBoxPreviewDragOver(object sender, DragEventArgs e)
    {
        if (DroppedImages(e) is not null)
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void OnLocalBoxPreviewDrop(object sender, DragEventArgs e)
    {
        if (DroppedImages(e) is { } images && _model is not null)
        {
            e.Handled = true;
            _model.AddLocalImages(images);
        }
    }

    private static string[]? DroppedImages(DragEventArgs e)
        => e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths
            && paths.All(Core.Services.DropRouting.LooksLikeImage)
                ? paths
                : null;

    /// <summary>
    /// 選んだ行まで一覧を送る。「元zipで登録」や確定の後に選ぶ行が画面の外だと、左で何を選んでいるか分からなかった（ユーザ判断 2026-09-17）。
    /// 選択が変わった直後は検索を消した後の並べ直しが済んでいないことがあるので、描画の後に送る。
    /// </summary>
    private void OnModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ResolveViewModel.Selected) && _model?.Selected is { } selected)
        {
            Dispatcher.BeginInvoke(() => FilesList.ScrollIntoView(selected), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // 押したボタンは終わるまで押せなくなり、キーボードのフォーカスが入れ物（右側の ScrollViewer）へ落ちる
        // （実機で、「この名前で登録する」を Enter で押した後、フォーカスが名前の無い入れ物に止まっていた）。
        // 片付けた後は知らせ（ItemIdFocusRequested）で欄へ戻すが、失敗して同じ行に残ったときも、落ちたままにしない
        if (e.PropertyName == nameof(ResolveViewModel.IsBusy) && _model is { IsBusy: false, HasSelection: true })
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (IsFocusLost())
                {
                    FocusItemIdBox();
                }
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private static bool IsFocusLost() => System.Windows.Input.Keyboard.FocusedElement is null or Window or ScrollViewer;

    /// <summary>
    /// 右クリックした行を先に選ぶ（ユーザ指示 2026-09-20・M2）。
    /// 未確定の操作は「選んでいる物」に効くので、選ばずにメニューを出すと、別の行に効いてしまう。
    /// </summary>
    private void OnFileRowRightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is System.Windows.DependencyObject source
            && ItemsControl.ContainerFromElement(FilesList, source) is System.Windows.Controls.ListBoxItem row)
        {
            row.IsSelected = true;
        }
    }

    /// <summary>
    /// 束の見出しの文字の所を押したとき。束を開き、束を対象にする（2026-12-11・設計 B。前はzipの中身の束だけで、元zipが一覧にあればzipの行へ選び替えていた）。
    /// 三角の所は見出しの型の外（この入れ物に入らない）なので、今までどおり開け閉めだけ。見出しのチェックはチェックに任せる。
    /// 押し下げで受けて止めるのは、止めないと見出しの開け閉めのボタンが押し上げで束を閉じてしまうため
    /// </summary>
    private void OnGroupHeaderPreviewMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement header
            || header.DataContext is not System.Windows.Data.CollectionViewGroup group
            || group.Items.Count == 0)
        {
            return;
        }

        for (var node = e.OriginalSource as DependencyObject; node is not null && !ReferenceEquals(node, header); node = ParentOf(node))
        {
            if (node is System.Windows.Controls.Primitives.ButtonBase)
            {
                return;
            }
        }

        e.Handled = true;
        for (DependencyObject? node = header; node is not null; node = ParentOf(node))
        {
            if (node is Expander expander)
            {
                expander.IsExpanded = true;
                break;
            }
        }

        _model?.ActivateGroupCommand.Execute(group.Name);
    }

    /// <summary>文字の一部（Run）は見た目の木に居ないので、そのときは論理の木で親をたどる。</summary>
    private static DependencyObject? ParentOf(DependencyObject node)
        => node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
            ? System.Windows.Media.VisualTreeHelper.GetParent(node)
            : LogicalTreeHelper.GetParent(node);

    /// <summary>
    /// 「商品IDで登録」の欄を画面に入れる。候補は欄より下にあり、押した結果が見えなかった（ユーザ判断 2026-09-17）。
    /// 別のタブから商品IDのタブへ切り替えた直後は欄がまだ並んでいないので、並べ終えてから送る
    /// </summary>
    private void OnDecisionFocusRequested()
        => Dispatcher.BeginInvoke(() => DecisionCard.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);

    /// <summary>「候補」の欄を画面に入れる。自動検索のボタンは上にあり、進み具合と結果は下の候補の欄に出る（ユーザ指示 2026-09-29）。</summary>
    private void OnCandidatesFocusRequested() => CandidatesCard.BringIntoView();

    /// <summary>
    /// 商品IDの欄へフォーカスを戻す（キーボードだけで1件ずつ片付ける。ユーザ判断 2026-10-01）。
    /// 片付けた直後は次の行を選び直して右側を描き直している最中なので、描き終えてから移す。
    /// 片付けて移るときは、左の一覧・検索欄（一覧の右クリックで除外したなど）と、この画面の外（フォルダビューの木）にいる人は動かさない。
    /// </summary>
    private void OnItemIdFocusRequested(ItemIdFocusReason reason)
        => Dispatcher.BeginInvoke(() =>
        {
            if (reason == ItemIdFocusReason.Settled && !IsFocusLost()
                && (!IsKeyboardFocusWithin || FilesList.IsKeyboardFocusWithin || FilterBox.IsKeyboardFocusWithin))
            {
                return;
            }

            FocusItemIdBox();
        }, System.Windows.Threading.DispatcherPriority.Loaded);

    /// <summary>
    /// 一覧で Delete：選んだ行（チェックがあればチェックした物）を除外する（2026-12-11・ユーザ判断 G）。一覧にいるときだけ——入力欄の Delete は文字を消すキー。
    /// 修飾キー付きは見ない（Ctrl+Delete は設定のショートカットとして窓で受ける）
    /// </summary>
    private void OnFilesListPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Delete && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.None
            && e.OriginalSource is not TextBox && _model?.ExcludeByShortcut() == true)
        {
            e.Handled = true;
        }
    }

    /// <summary>
    /// 入力欄で Esc：一覧の選んだ行へ戻る（2026-12-11・ユーザ判断 §5「Escで外には出られるよね？」。除外の Ctrl+Delete は欄の外でだけ効くため）。
    /// 上へ浮かぶ方で受ける：候補の吹き出しなど、欄の中で Esc を使う物が先に受けて止めたときは動かない
    /// </summary>
    private void OnViewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape && e.OriginalSource is TextBox && _model is { HasSelection: true } model)
        {
            model.LeaveInput();
            e.Handled = true;
        }
    }

    private void OnListFocusRequested()
        => Dispatcher.BeginInvoke(() =>
        {
            if (!FilesList.IsVisible)
            {
                return;
            }

            // 束で分けた一覧は、行の入れ物が束の中にあり、一覧の生成器からは引けない。見えている行から探す
            if (FilesList.SelectedItem is { } selected && FindRow(FilesList, selected) is { } row)
            {
                row.Focus();
                return;
            }

            FilesList.Focus();
        }, System.Windows.Threading.DispatcherPriority.Loaded);

    private static ListBoxItem? FindRow(DependencyObject parent, object item)
    {
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, index);
            if (child is ListBoxItem row && ReferenceEquals(row.DataContext, item))
            {
                return row;
            }

            if (FindRow(child, item) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private void FocusItemIdBox()
    {
        if (ItemIdBox.IsVisible && ItemIdBox.IsEnabled)
        {
            ItemIdBox.Focus();
            ItemIdBox.SelectAll();
        }
    }
}

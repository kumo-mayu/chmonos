using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

/// <summary>
/// 商品のカードの見た目と、カードの上の操作（検索画面から移した。中身は変えていない）。
/// 操作は、カードの Tag に入れた入れ物の画面（<see cref="IItemCardHost"/>）へ返す。
/// </summary>
public partial class ItemCardResources : ResourceDictionary
{
    public ItemCardResources()
    {
        InitializeComponent();
    }

    /// <summary>
    /// カードを並べている画面。カードの枠の Tag に入れてある（ContextMenu が視覚ツリーの外に出るので、元から Tag に置いていた）。
    /// カードの中の部品から押されたときは、枠まで遡って探す。
    /// </summary>
    private static IItemCardHost? HostOf(object sender)
    {
        for (var node = sender as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is FrameworkElement { Tag: IItemCardHost host })
            {
                return host;
            }
        }

        return null;
    }

    /// <summary>サムネイル上の横位置に応じて、そのitemのギャラリー画像を切り替える。</summary>
    private void OnThumbnailMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not ItemCardViewModel card)
        {
            return;
        }

        if (element.ActualWidth <= 0)
        {
            return;
        }

        card.ShowImageAt(e.GetPosition(element).X / element.ActualWidth, element.ActualWidth);
    }

    /// <summary>
    /// 札に乗った・離れた。絵の上に中身を重ねるかは ViewModel が決める（絵に乗っている間はなぞって送るので重ねない）。
    /// 乗ったことを ViewModel に持たせるのは、描く台と試験から同じ姿を作れるようにするため
    /// </summary>
    private void OnChipsMouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ItemCardViewModel card })
        {
            return;
        }

        // 掃くように動かしている間は乗るたびに数え直すので、止まるまで出ない（ギャラリーの乗せて切り替えと同じ作法。メモ37-②）。
        // マウスは1つなので、待ちの時計は全カードで1つを使い回す
        _peekTimer.Stop();
        _peekCard = card;
        if (card.PeekDelayMs <= 0)
        {
            card.SetPointerOnChips(true);
            return;
        }

        _peekTimer.Interval = TimeSpan.FromMilliseconds(card.PeekDelayMs);
        _peekTimer.Start();
    }

    private void OnChipsMouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ItemCardViewModel card })
        {
            return;
        }

        // 待っている最中に離れたら取り消す。出ていれば、離れたらすぐ下ろす
        _peekTimer.Stop();
        _peekCard = null;
        card.SetPointerOnChips(false);
    }

    private static readonly DispatcherTimer _peekTimer = new();

    private static ItemCardViewModel? _peekCard;

    static ItemCardResources() => _peekTimer.Tick += (_, _) =>
    {
        _peekTimer.Stop();
        _peekCard?.SetPointerOnChips(true);
    };

    /// <summary>キーボードでカードに止まった・離れた。止まっている間は乗せたときと同じ中身を重ねる（ユーザ判断 2026-10-04）。</summary>
    private void OnCardFocusChanged(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ItemCardViewModel card } element)
        {
            card.SetKeyboardFocus(element.IsKeyboardFocused);
        }
    }

    /// <summary>
    /// カードのクリック。
    ///
    /// 何も選んでいないときは商品ページへ移る（普段の主操作）。
    /// 1件でも選んでいるときは選択の切り替えにする。選んでいる最中に
    /// 少しずれただけで別画面へ飛ばされると、操作が途切れてしまうため。
    /// Ctrl・Shift を押しながらなら、選んでいなくても選ぶ（Explorer と同じ。ユーザ指示 2026-11-12）。
    /// </summary>
    private void OnCardClick(object sender, MouseButtonEventArgs e)
    {
        // マウスで開いたなら、戻ったときに止まり直す必要は無い（止まる印が急に出ると驚く）
        _returnTo = null;
        if (SelectByModifiedClick(sender))
        {
            e.Handled = true;
            return;
        }

        ActivateCard(sender);
    }

    /// <summary>
    /// Ctrl・Shift を押しながらのクリックを選ぶ操作として画面へ渡す。渡したら true（商品ページは開かない）。
    /// 修飾キーはマウスのクリックでだけ見る：Enter・Space は修飾キー付きを受けない（<see cref="IsActivateKey"/>）、
    /// 読み上げの「押す」には修飾キーが無い
    /// </summary>
    private static bool SelectByModifiedClick(object sender)
    {
        var modifiers = Keyboard.Modifiers;
        var control = modifiers.HasFlag(ModifierKeys.Control);
        var shift = modifiers.HasFlag(ModifierKeys.Shift);
        return (control || shift)
            && sender is FrameworkElement { DataContext: ItemCardViewModel card }
            && HostOf(sender) is ICardClickSelectionHost host
            && host.SelectByClick(card, control, shift);
    }

    /// <summary>左上のチェック・リストの選ぶ列で1件を切り替えた。次の Shift+クリックの起点にする</summary>
    private void OnSelectBoxClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ItemCardViewModel card } && HostOf(sender) is ICardClickSelectionHost host)
        {
            host.NoteSelectionAnchor(card);
        }
    }

    /// <summary>右クリックのメニューの「選ぶ」。チェックと同じく次の Shift+クリックの起点にする</summary>
    private void OnMenuSelectClick(object sender, RoutedEventArgs e)
    {
        if (MenuTarget(sender) is { Host: ICardClickSelectionHost host } target)
        {
            host.NoteSelectionAnchor(target.Card);
        }
    }

    /// <summary>
    /// 読み上げ・自動操作の「押す」（ItemCardBorder）。カードに止まって Enter を押したのと同じ
    /// （戻ってきたときに止まり直す所まで同じにする。読み上げで開いて戻ると、どのカードにいたかが分からなくなる）
    /// </summary>
    private void OnCardInvoked(object? sender, EventArgs e)
    {
        if (sender is not null)
        {
            RememberForReturn(sender);
            ActivateCard(sender);
        }
    }

    /// <summary>読み上げ・自動操作の「押す」（ItemListView の行）。行に止まって Enter を押したのと同じ</summary>
    private void OnListRowInvoked(object sender, RoutedEventArgs e)
    {
        RememberForReturn(sender);
        ActivateRow(sender);
        e.Handled = true;
    }

    private static void ActivateCard(object sender)
    {
        if (sender is not FrameworkElement { DataContext: ItemCardViewModel card })
        {
            return;
        }

        if (card.IsSelectionMode)
        {
            card.IsSelected = !card.IsSelected;
            (HostOf(sender) as ICardClickSelectionHost)?.NoteSelectionAnchor(card);
            return;
        }

        HostOf(sender)?.OpenItem(card);
    }

    /// <summary>
    /// リストの行のクリック（ユーザ指示 2026-09-14）。商品の行はカードと同じ（選んでいる最中は選択の切り替え、ほかは商品ページ）。
    /// フォルダの行（フォルダビュー）はそのフォルダへ移る。Ctrl・Shift+クリックもカードと同じ（フォルダの行は選べないので今までどおり移る）
    /// </summary>
    private void OnListRowClick(object sender, MouseButtonEventArgs e)
    {
        _returnTo = null;
        if (SelectByModifiedClick(sender))
        {
            e.Handled = true;
            return;
        }

        ActivateRow(sender);
    }

    private static void ActivateRow(object sender)
    {
        if (sender is FrameworkElement { DataContext: FolderBrowserFolderCard folder })
        {
            if (HostOf(sender) is FolderViewDetail detail)
            {
                detail.OpenFolderCommand.Execute(folder);
            }

            return;
        }

        ActivateCard(sender);
    }

    /// <summary>
    /// キーボードで止まったカード・行の Enter・Space は、押したのと同じ（点検 2026-09-23）。
    /// 中の部品（ボタン）に止まっているときの Enter・Space はその部品の物なので、カード・行そのものに止まっているときだけ受ける
    /// </summary>
    private static bool IsActivateKey(object sender, KeyEventArgs e) =>
        ReferenceEquals(e.OriginalSource, sender)
        && e.Key is Key.Enter or Key.Space
        && Keyboard.Modifiers == ModifierKeys.None;

    private void OnCardKeyDown(object sender, KeyEventArgs e)
    {
        if (IsActivateKey(sender, e))
        {
            RememberForReturn(sender);
            ActivateCard(sender);
            e.Handled = true;
            return;
        }

        // カードは縦横に並ぶので、矢印で隣のカードへ移る。行ごとの一覧（ListBox）に任せると、
        // 行そのものは止まれない作りなので矢印が効かなかった
        // （WPF の方向の移動 MoveFocus は、カードを後から作る入れ物をまたげず動かなかったので、並びの位置から自分で探す）
        var direction = e.Key switch
        {
            Key.Left => (X: -1, Y: 0),
            Key.Right => (X: 1, Y: 0),
            Key.Up => (X: 0, Y: -1),
            Key.Down => (X: 0, Y: 1),
            _ => (X: 0, Y: 0),
        };
        if (direction != (0, 0) && ReferenceEquals(e.OriginalSource, sender) && Keyboard.Modifiers == ModifierKeys.None
            && sender is FrameworkElement element)
        {
            NeighborCard(element, direction.X, direction.Y)?.Focus();
            e.Handled = true;
        }
    }

    /// <summary>
    /// 矢印の向きにある隣のカード。横は同じ段の中でいちばん近いもの、縦は次の段のうち横の位置がいちばん近いもの。
    /// 探すのは同じ一覧（いちばん近い ListBox・無ければ ItemsControl）の中の、今作られているカードだけ
    /// </summary>
    private static FrameworkElement? NeighborCard(FrameworkElement from, int dx, int dy)
    {
        DependencyObject? root = null;
        for (var node = VisualTreeHelper.GetParent(from); node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is ListBox)
            {
                root = node;
                break;
            }

            root ??= node as ItemsControl;
        }

        if (root is not Visual scope)
        {
            return null;
        }

        var here = from.TransformToAncestor(scope).TransformBounds(new Rect(from.RenderSize));
        FrameworkElement? best = null;
        var bestScore = double.MaxValue;
        foreach (var card in Descendants(scope).OfType<Controls.ItemCardBorder>())
        {
            if (ReferenceEquals(card, from) || !card.IsVisible || !card.Focusable)
            {
                continue;
            }

            var there = card.TransformToAncestor(scope).TransformBounds(new Rect(card.RenderSize));
            var sameRow = Math.Abs(there.Top - here.Top) < here.Height / 2;
            double score;
            if (dx != 0)
            {
                var gap = (there.Left - here.Left) * dx;
                if (!sameRow || gap <= 0)
                {
                    continue;
                }

                score = gap;
            }
            else
            {
                var gap = (there.Top - here.Top) * dy;
                if (sameRow || gap <= 0)
                {
                    continue;
                }

                // 近い段を先に、同じ段の中では横の位置が近い方
                score = gap * 10000 + Math.Abs(there.Left - here.Left);
            }

            if (score < bestScore)
            {
                bestScore = score;
                best = card;
            }
        }

        return best;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (var deeper in Descendants(child))
            {
                yield return deeper;
            }
        }
    }

    private void OnListRowKeyDown(object sender, KeyEventArgs e)
    {
        if (IsActivateKey(sender, e))
        {
            RememberForReturn(sender);
            ActivateRow(sender);
            e.Handled = true;
        }
    }

    /// <summary>
    /// キーで開いたカード・行。戻ってきた画面は作り直されるので、止まっていた所が分からなくなり、
    /// Tab を頭から押し直すことになった。開いた物（画面の間で同じ物が残る）を覚えておき、作り直された部品がそれなら止まり直す。
    /// 画面が弱い参照で持つだけにし、覚えた物が一覧から消えても残さない
    /// </summary>
    private static WeakReference<object>? _returnTo;

    private static void RememberForReturn(object sender) =>
        _returnTo = sender is FrameworkElement { DataContext: { } data } ? new WeakReference<object>(data) : null;

    private void OnCardLoaded(object sender, RoutedEventArgs e)
    {
        if (_returnTo is null
            || !_returnTo.TryGetTarget(out var target)
            || sender is not FrameworkElement { DataContext: { } data } element
            || !ReferenceEquals(data, target))
        {
            return;
        }

        // 画面を差し替えた直後は、一覧そのものなどへ止まり先が動く。落ち着いてから止まり直す
        element.Dispatcher.BeginInvoke(
            () => RestoreFocus(element, target),
            System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    private static void RestoreFocus(FrameworkElement element, object target)
    {
        if (_returnTo is null || !_returnTo.TryGetTarget(out var still) || !ReferenceEquals(still, target) || !element.IsLoaded)
        {
            return;
        }

        // 戻る間に別の所へ止まっていれば（マウスで入力欄を押したなど）、そちらを奪わない。
        // 止まり先が無い・窓そのもの・この部品を含む一覧そのもの、のときだけ止まり直す
        var focused = Keyboard.FocusedElement as DependencyObject;
        var free = focused is null or Window
            || (focused is ItemsControl list && list.IsAncestorOf(element));
        if (!free)
        {
            _returnTo = null;
            return;
        }

        // 隠れている方（カードとリストの両方に同じ物がある）には止まれないので、覚えたまま見える方を待つ
        if (element.Focus())
        {
            _returnTo = null;
        }
    }

    /// <summary>
    /// 開くたびに、項目の「押せるか」と吹き出しを今の値で組み直す。メニューは全カードで1つを使い回し、
    /// 項目の状態は宛先の中身（ファイルの有無・更新の知らせ・お気に入り）から決めるが、その変わった知らせは受けない。
    /// 同じ商品に2回続けて開くと宛先が同じ物のままで、WPF は束縛を引き直さず、前の状態が残る。宛先を外して付け直して引き直させる
    /// </summary>
    private void OnCardMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu)
        {
            // 宛先は押した物から引き継ぐ値（自分では持たない）。付け直すときも、外して引き継ぎに戻す（値を書き込むと次のカードでも残る）
            menu.DataContext = null;
            menu.ClearValue(FrameworkElement.DataContextProperty);

            var context = (menu.PlacementTarget as FrameworkElement)?.DataContext;
            // 開いた画面（カードの枠かその上の Tag）が選ぶ帯を持つか。リストの行は枠より上に Tag を持つことがあるので遡る
            var canSelect = (menu.PlacementTarget is { } placed ? HostOf(placed) : null)?.MenuCommands.CanSelect ?? false;
            ApplyCardMenuVisibility(menu, context, canSelect);

            // プラグインの項目（plan 44 の②）は開いた商品で押せるかが決まるので、開くたびに作り直す
            var card = context as ItemCardViewModel ?? (context as IHasItemCard)?.Card;
            // アバターの管理の行は、アバターの場所の項目を先に（同じ項目が両方にあればアバターとして送る）
            var itemId = card?.Item.Id;
            List<Chmonos.Api.PluginMenuSpot> spots = itemId is null ? [] : [Chmonos.Api.PluginMenuSpot.Items(Chmonos.Api.PluginMenus.WhereItem, [itemId])];
            if (itemId is not null && menu.PlacementTarget is { } target && PluginMenuItems.GetIsAvatarRow(target))
            {
                spots.Insert(0, Chmonos.Api.PluginMenuSpot.Avatar(itemId));
            }

            PluginMenuItems.AttachTo(menu, PluginMenusOf(menu.PlacementTarget), spots);
        }
    }

    /// <summary>
    /// 項目を出すかを宛先と画面で決め（<see cref="CardMenuState.IsShown"/>）、出す項目が無くなった群の区切りも消す
    /// （頭・末尾の区切りと、続く2本を残さない）。後から足されたプラグインの項目（Tag 付き）は数えない——開くたびに作り直される
    /// </summary>
    internal static void ApplyCardMenuVisibility(ItemsControl menu, object? target, bool hostCanSelect)
    {
        const string Prefix = "CardMenu.";
        Separator? pending = null;
        var anyShown = false;
        foreach (var element in menu.Items.OfType<Control>().Where(item => item.Tag is null))
        {
            if (element is Separator separator)
            {
                separator.Visibility = Visibility.Collapsed;
                if (anyShown)
                {
                    pending = separator;
                }

                continue;
            }

            var id = AutomationProperties.GetAutomationId(element);
            var shown = !id.StartsWith(Prefix, StringComparison.Ordinal) || CardMenuState.IsShown(id[Prefix.Length..], target, hostCanSelect);
            element.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            if (shown)
            {
                if (pending is not null)
                {
                    pending.Visibility = Visibility.Visible;
                }

                pending = null;
                anyShown = true;
            }
        }
    }

    /// <summary>
    /// プラグインの項目の係（カードを置いた窓の主画面が持つ。主の窓の外・試験の台では無い）。
    /// <c>Application.MainWindow</c> は使わない：最初に作った窓（保存先の確かめ・既に起動している、の窓）を指すことがある
    /// </summary>
    internal static Services.PluginMenuService? PluginMenusOf(DependencyObject? target)
        => target is null ? null : (Window.GetWindow(target)?.DataContext as MainViewModel)?.PluginMenus;

    /// <summary>選択の帯の「▾」のボタン（お気に入り・タグ・属性・その他）。押すとボタンの下にメニューを開く。</summary>
    private void OnSelectionMenuClick(object sender, RoutedEventArgs e) => Controls.MenuButton.OpenBelow(sender, e);

    private void OnSelectionMenuKeyDown(object sender, KeyEventArgs e) => Controls.MenuButton.OpenOnArrowDown(sender, e);

    /// <summary>選び始めてボタンが出た。帯の幅は変わらないので、ここで畳むかを決める。</summary>
    private void OnSelectionButtonsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && (sender as FrameworkElement)?.Parent is FrameworkElement { Parent: Border bar })
        {
            SelectionBarFold.Apply(bar);
        }
    }

    /// <summary>帯の幅か左の文の幅が変わった。1行に入り切らなければ右寄りのボタンを「その他」へ畳む（<see cref="SelectionBarFold"/>）。</summary>
    private void OnSelectionBarSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged)
        {
            return;
        }

        // 帯の Border 自身か、その中の左の文の塊（SplitRowPanel の子）から来る
        var bar = sender as Border ?? ((sender as FrameworkElement)?.Parent as FrameworkElement)?.Parent as Border;
        if (bar is not null)
        {
            SelectionBarFold.Apply(bar);
        }
    }

    /// <summary>
    /// 「その他 ▾」の「プラグイン」（plan 44 の②）。中身は開くたびに、帯を持つ画面の今の選択で組む（ソフトごとの段）。
    /// 前は帯の「プラグイン ▾」ボタンだったが、帯の並びを決め直したときに「その他」へ畳んだ（ユーザ判断 2026-11-20）
    /// </summary>
    private void OnSelectionMoreOpened(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu opened)
        {
            SelectionBarFold.ShowFolded(opened);
        }

        if (sender is not ContextMenu { DataContext: IPluginSelectionSource source } menu
            || menu.Items.OfType<MenuItem>().FirstOrDefault(item => AutomationProperties.GetAutomationId(item) == "SelectionBar.More.Plugins") is not { } plugins)
        {
            return;
        }

        plugins.Items.Clear();
        var service = source.PluginMenus;
        var ids = source.SelectedItemIdsForPlugins();
        foreach (var item in PluginMenuItems.SoftwareItems(service, service.Build(Chmonos.Api.PluginMenus.WhereSelection, ids), Chmonos.Api.PluginMenus.WhereSelection, ids))
        {
            plugins.Items.Add(item);
        }

        plugins.IsEnabled = plugins.Items.Count > 0;
    }

    /// <summary>お気に入りの星（#70）。カードのクリックへは流さない——流すと商品ページへ移ってしまう。</summary>
    private void OnFavoriteClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ItemCardViewModel card } && HostOf(sender) is { } host)
        {
            host.ToggleFavoriteAsync(card).Forget();
            e.Handled = true;
        }
    }

    /// <summary>読み上げ・自動操作から星を押した（PressableBorder）。マウスで押したのと同じ</summary>
    private void OnFavoriteInvoked(object? sender, EventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ItemCardViewModel card } && HostOf(sender) is { } host)
        {
            host.ToggleFavoriteAsync(card).Forget();
        }
    }

    /// <summary>右クリックのメニューの項目から、押されたカードと、カードを並べている画面を取り出す（メニューは画面の木の外に出る）。</summary>
    /// <remarks>
    /// 行（アバター・改変のリストなど <see cref="IHasItemCard"/>）から開いたメニューは、行の持つカードを宛先にする
    /// （メモ9-④ 2026-10-02：アバターのカードの右クリックにお気に入りが無く、星のある検索のカードとできることが分かれていた）
    /// </remarks>
    private static (ItemCardViewModel Card, IItemCardHost Host)? MenuTarget(object sender)
        => sender is MenuItem item
            && (item.DataContext as ItemCardViewModel ?? (item.DataContext as IHasItemCard)?.Card) is { } card
            && ItemsControl.ItemsControlFromItemContainer(item) is ContextMenu { PlacementTarget: { } target }
            && HostOf(target) is { } host
                ? (card, host)
                : null;

    /// <summary>右クリックのメニューの「お気に入りに追加／外す」（キーボードから星へ届く道。Shift+F10）。</summary>
    private void OnMenuFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (MenuTarget(sender) is { } target)
        {
            target.Host.ToggleFavoriteAsync(target.Card).Forget();
        }
    }

    /// <summary>右クリックのメニューの「商品ページを開く」（選んでいる最中の「中を見る」と同じ）。</summary>
    private void OnMenuOpenItemClick(object sender, RoutedEventArgs e)
    {
        if (MenuTarget(sender) is { } target)
        {
            // キー（Shift+F10 のメニューを Enter）で開いたなら、戻ったらこのカードに止まり直す。マウスで押したならしない（カードのクリックと同じ）
            _returnTo = null;
            if (InputManager.Current.MostRecentInputDevice is KeyboardDevice)
            {
                RememberForReturn(sender);
            }

            target.Host.OpenItem(target.Card);
        }
    }

    /// <summary>選択中でも商品ページへ移れる出口。</summary>
    private void OnOpenItemClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ItemCardViewModel card } && HostOf(sender) is { } host)
        {
            host.OpenItem(card);
            e.Handled = true;
        }
    }

    /// <summary>読み上げ・自動操作から「中を見る」を押した（PressableBorder）。マウスで押したのと同じ</summary>
    private void OnOpenItemInvoked(object? sender, EventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ItemCardViewModel card } && HostOf(sender) is { } host)
        {
            host.OpenItem(card);
        }
    }

    /// <summary>
    /// 中クリックでBOOTHを開く近道。
    /// 知っている人だけが使うので、カードに出口を増やさずに済む（右クリックにも同じ項目がある）。
    /// </summary>
    private void OnCardMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle
            || sender is not FrameworkElement { DataContext: ItemCardViewModel card }
            || HostOf(sender) is not { } host)
        {
            return;
        }

        host.OpenBooth(card);
        e.Handled = true;
    }

    private void OnThumbnailMouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ItemCardViewModel card })
        {
            card.ResetImage();
        }
    }
}

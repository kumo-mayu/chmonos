using System.Collections.ObjectModel;
using System.Globalization;
using Chmonos.App.Services;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

/// <summary>右の一覧の1行。子フォルダのカードと商品のカードを混ぜて並べる（行に切るのは検索画面と同じ理由：仮想化）。</summary>
public sealed class FolderBrowserRow
{
    public ObservableCollection<object> Cards { get; } = [];
}

/// <summary>
/// 子フォルダのカード。商品のカードと同じ大きさにする（ユーザ指示 2026-09-14「もしかしたら変わるかもしれないが、まずは商品カードサイズで」）。
/// 押すと木の中でそのフォルダへ移る。右クリックはフォルダの操作（open.md 92 行）。
/// </summary>
public sealed class FolderBrowserFolderCard
{
    /// <summary>木の行の鍵（1本道の段を畳んだ先のフォルダで作る。木と同じ決め方）。</summary>
    public required string Key { get; init; }

    public required string Path { get; init; }

    public required string Name { get; init; }

    public required int ItemCount { get; init; }

    public required int UnresolvedCount { get; init; }

    /// <summary>取り外したドライブ。薄く出す。</summary>
    public bool IsDim { get; init; }

    /// <summary>探しているときの、今のフォルダから見た場所（どこにあるフォルダかが分かるように）。</summary>
    public string SubText { get; init; } = string.Empty;

    public bool HasSubText => SubText.Length > 0;

    public string CountText => UnresolvedCount > 0 && FolderViewModel.ShowsUnresolvedNow
        ? $"商品 {ItemCount}・未確定 {UnresolvedCount}"
        : $"商品 {ItemCount}";

    public bool HasUnresolved => UnresolvedCount > 0;

    /// <summary>未確定を出していないときの小さな札。件数は出さず、あることだけ分かるように（ユーザ指示 2026-09-15）。</summary>
    public bool HasUnresolvedMark => UnresolvedCount > 0 && !FolderViewModel.ShowsUnresolvedNow;

    internal FolderViewNode? Node { get; init; }

    // ---- リストの行で使う（商品の行と同じ列に並べる・ユーザ指示 2026-09-14） ----

    /// <summary>フォルダの行。絵の代わりにフォルダの印、ショップの列に場所、札の列に数を出す。</summary>
    public bool IsFolder => true;

    /// <summary>名前の列は商品の行と同じ型を使うので、R-18 の印の欄も持つ（フォルダには付かない）。</summary>
    public string AdultMark => string.Empty;

    /// <summary>
    /// 商品の列（ユーザータグ・文字の列など。ユーザ判断 2026-11-20 で選べるようになった）にも同じ型を使うので、空の中身を持つ。
    /// 持たないと、行ごとに結び付けが失敗して、そのたびに記録を書く（流すのが重くなる）
    /// </summary>
    public ItemListRow ListRow => ItemListRow.Empty;

    public CardInfo ListInfo => s_emptyInfo;

    private static readonly CardInfo s_emptyInfo = new();
}

/// <summary>
/// 右に出すフォルダ（ユーザ指示 2026-09-14）。検索画面と同じカードで商品を並べ、先頭に子フォルダのカードを置く。
/// 文字で探すことはできるが、絞り込みは付けない。
///
/// 並べるのは**そのフォルダの直下**（エクスプローラと同じ。深い所へは子フォルダのカードから降りる）。
/// 文字で探しているときは、**この下の全部**から探す（どこにあったか覚えていないときに探せるように）。
/// 非表示・R-18 を出さない設定は、検索画面・ショップの画面と同じ決め事で外す。
/// </summary>
public sealed class FolderViewDetail : ViewModelBase, IItemCardHost, IItemImagesListener, ICardClickSelectionHost, IPluginSelectionSource
{
    /// <summary>カード1枚ぶんの幅（カード228＋間14）。検索画面と同じ。</summary>
    private static double CardSlotWidth => CardMetrics.SlotWidth;

    /// <summary>一覧の左右の余白（18×2）と縦のスクロールバーのぶん。</summary>
    private const double ListChrome = 36 + 18;

    private readonly MainViewModel _main;
    private readonly AppServiceContainer _services;
    private readonly IReadOnlyList<FolderBrowserFolderCard> _childFolders;
    private readonly IReadOnlyList<FolderBrowserFolderCard> _allFolders;
    private readonly List<ItemRecord> _directItems;
    private readonly List<ItemRecord> _allItems;
    private readonly Dictionary<string, ItemCardViewModel> _cards = new(StringComparer.Ordinal);
    private string _query = string.Empty;
    private int _columns = 1;
    private int _excluded;

    internal FolderViewDetail(
        FolderViewModel owner,
        MainViewModel main,
        AppServiceContainer services,
        IReadOnlyList<FolderBrowserFolderCard> childFolders,
        IReadOnlyList<FolderBrowserFolderCard> allFolders,
        IEnumerable<ItemRecord> directItems,
        IEnumerable<ItemRecord> allItems)
    {
        Owner = owner;
        _main = main;
        _services = services;
        _childFolders = childFolders;
        _allFolders = allFolders;
        _directItems = directItems.DistinctBy(item => item.Id).OrderBy(item => item.DisplayName, NaturalComparer.Instance).ToList();
        _allItems = allItems.DistinctBy(item => item.Id).OrderBy(item => item.DisplayName, NaturalComparer.Instance).ToList();

        _isListMode = ItemListMode.IsList(services, "folder");
        OpenFolderCommand = new RelayCommand(parameter => Owner.OpenFolder(parameter as FolderBrowserFolderCard));
        _hideItem = new RelayCommand(parameter =>
        {
            if (parameter is ItemCardViewModel card)
            {
                // 書くのは検索画面と同じ命令。この一覧からもその場で外す（外したのに残って見えないように）
                _main.Search.HideItemCommand.Execute(card);
                _directItems.RemoveAll(item => item.Id == card.Item.Id);
                _allItems.RemoveAll(item => item.Id == card.Item.Id);
                Rebuild();
            }
        });
    }

    /// <summary>フォルダビュー。上の操作（検索で絞る・エクスプローラ・取り込み元・監視・未確定）はそちらが持つ。</summary>
    public FolderViewModel Owner { get; }

    /// <summary>フォルダの右クリック（子フォルダのカード・リストのフォルダの行）が命令を引く入口。木の行と同じ名前（<see cref="FolderViewModel.FolderMenu"/>）。</summary>
    public FolderViewModel FolderMenu => Owner;

    public required string Path { get; init; }

    public required string Title { get; init; }

    /// <summary>この下の商品の数（木の行の「商品 n」と同じ数え方）。</summary>
    public required int ItemCount { get; init; }

    public required IReadOnlyList<UnresolvedFile> Unresolved { get; init; }

    public bool IsOffline { get; init; }

    /// <summary>取り外した・見つからないフォルダでは押せない。理由と次の手を吹き出しに出す（`ui-empty-and-errors.md`）。</summary>
    public string RevealHint => IsOffline
        ? "取り外しているか見つかりません。つなぎ直すと開けます。"
        : "このフォルダをエクスプローラで開きます。";

    public string ImportHint => IsOffline
        ? "取り外しているか見つかりません。つなぎ直すと取り込めます。"
        : "このフォルダを取り込みます。進み具合は下のバーに表示されます。";

    private bool _isWatched;

    /// <summary>監視フォルダか。切り替えたらその場で書き換える（右を作り直すと、探していた語や見ていた所が戻る）。</summary>
    public bool IsWatched
    {
        get => _isWatched;
        set
        {
            if (SetField(ref _isWatched, value))
            {
                OnPropertyChanged(nameof(WatchStateText));
                OnPropertyChanged(nameof(WatchButtonText));
            }
        }
    }

    /// <summary>監視の行のすぐ下の知らせ。この詳細は選び直すたびに作るので、別のフォルダを選べば消える</summary>
    public AreaNotice WatchNote { get; } = new();

    public string WatchStateText => IsWatched ? "監視中" : "監視していません";

    public string WatchButtonText => IsWatched ? "監視をやめる" : "監視フォルダにする";

    public string CountText => Unresolved.Count > 0 && FolderViewModel.ShowsUnresolvedNow
        ? $"この下に 商品 {ItemCount} 件・未確定 {Unresolved.Count} 件"
        : $"この下に 商品 {ItemCount} 件";

    /// <summary>未確定の案内と「管理対象から除外する」を出すか。左の「未確定」を切っているときは出さない（ユーザ指示 2026-09-15）。</summary>
    public bool HasUnresolved => Unresolved.Count > 0 && FolderViewModel.ShowsUnresolvedNow;

    /// <summary>未確定を出していないときの小さな札（あることだけ分かるように）。</summary>
    public bool HasUnresolvedMark => Unresolved.Count > 0 && !FolderViewModel.ShowsUnresolvedNow;

    /// <summary>左の「未確定」を切り替えたとき。件数の出し方・案内・子フォルダのカードの件数を出し直す。</summary>
    internal void RefreshUnresolvedShown()
    {
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HasUnresolved));
        OnPropertyChanged(nameof(HasUnresolvedMark));

        // 行を作り直すと、子フォルダのカードの結び付けも読み直される
        Rebuild();
    }

    public string UnresolvedText => $"この下に未確定のファイルが {Unresolved.Count} 件あります。「未確定として開く」から確定できます。"
        + "要らないものは「管理対象から除外する」で片付けられます。ファイルは削除しません。";

    public string ExcludeText => $"この下の未確定 {Unresolved.Count} 件を管理対象から除外する";

    // ---- 文字で探す（絞り込みは付けない・ユーザ指示） ----

    public string Query
    {
        get => _query;
        set
        {
            if (SetField(ref _query, value))
            {
                OnPropertyChanged(nameof(HasQuery));
                Rebuild();
            }
        }
    }

    public bool HasQuery => Query.Length > 0;

    /// <summary>欄の × で打った文字を消す（open.md 89 行）。</summary>
    public RelayCommand ClearQueryCommand => _clearQuery ??= new RelayCommand(() => Query = string.Empty);

    private RelayCommand? _clearQuery;

    public ObservableCollection<FolderBrowserRow> Rows { get; } = [];

    // ---- カードかリストか（ユーザ指示 2026-09-14。検索画面と同じ作り。どちらで出すかはフォルダビューとして覚える） ----

    private bool _isListMode;
    private ItemListColumns? _listColumns;
    private IReadOnlyList<object> _listItems = [];

    public bool IsListMode
    {
        get => _isListMode;
        set
        {
            if (SetField(ref _isListMode, value))
            {
                OnPropertyChanged(nameof(IsCardMode));
                ItemListMode.Save(_services, "folder", value);
            }
        }
    }

    public bool IsCardMode
    {
        get => !_isListMode;
        set => IsListMode = !value;
    }

    /// <summary>切り替えを押したときだけ変える（点いているかは読むだけ。検索画面と同じ）。</summary>
    public RelayCommand ShowCardsCommand => _showCards ??= new RelayCommand(() => IsListMode = false);

    public RelayCommand ShowListCommand => _showList ??= new RelayCommand(() => IsListMode = true);

    private RelayCommand? _showCards;
    private RelayCommand? _showList;

    public ItemListColumns ListColumns => _listColumns ??= new ItemListColumns(_services.PaneWidths, "folder", hasSelect: true, shopHeader: "ショップ・場所");

    /// <summary>リストに並べる物（先に子フォルダ、続けて商品。カードと同じ並び）。</summary>
    public IReadOnlyList<object> ListItems => _listItems;

    public bool IsEmpty { get; private set; }

    public string EmptyText { get; private set; } = string.Empty;

    /// <summary>外している商品があれば、そう書く（数えた商品が見当たらないと、壊れて見える）。</summary>
    public string ExcludedText => _excluded > 0
        ? $"非表示・R-18 を表示しない設定で {_excluded} 件を表示していません。"
        : string.Empty;

    public bool HasExcluded => _excluded > 0;

    public RelayCommand OpenFolderCommand { get; }

    /// <summary>一覧の幅から列数を決める（WPFには仮想化するWrapPanelが無いので、行に切って並べる）。</summary>
    public void SetViewportWidth(double width)
    {
        _viewportWidth = width;
        var columns = Math.Max(1, (int)((width - ListChrome) / CardSlotWidth));
        if (columns == _columns && Rows.Count > 0)
        {
            return;
        }

        _columns = columns;

        // 並べる物はまだ探し直さなくてよい（幅とカードの大きさだけが変わった）。行に切り直すだけにする
        if (_listItems.Count > 0)
        {
            LayoutRows();
        }
        else
        {
            Rebuild();
        }
    }

    private double _viewportWidth;

    /// <summary>カードの大きさが変わった（一覧の右下のスライダー）。覚えている幅で割り直す（列数が同じなら何もしない）。</summary>
    public void RelayoutForCardSize()
    {
        if (_viewportWidth > 0)
        {
            SetViewportWidth(_viewportWidth);
        }

        // 読む大きさの刻みを越えたときだけ読み直させる（検索と同じ）
        if (_cardEdgePixels != CardMetrics.EdgePixels)
        {
            _cardEdgePixels = CardMetrics.EdgePixels;
            foreach (var card in _cards.Values)
            {
                card.NoteCardEdgeChanged();
            }
        }
    }

    private int _cardEdgePixels = CardMetrics.EdgePixels;

    /// <summary>ずれた所だけを抜き差しする（検索と同じ。丸ごと作り直すと、見えているカードを毎回作り直してカクつく）。</summary>
    private void LayoutRows() => CardRowLayout.Apply(Rows, _listItems, _columns, () => new FolderBrowserRow(), row => row.Cards);

    internal void Rebuild()
    {
        var needle = Query.Trim();
        var folders = needle.Length == 0
            ? _childFolders
            : _allFolders.Where(folder => Hits(folder.Name, needle)).ToList();
        var candidates = needle.Length == 0
            ? _directItems
            : _allItems.Where(item => ItemHits(item, needle)).ToList();

        // 検索画面・ショップの画面と同じ決め事で外す（ShopService の見える条件と同じ）
        var visible = candidates.Where(item => !item.Local.IsHidden && (_services.Settings.ShowAdult || !item.Booth.IsAdult)).ToList();
        _excluded = candidates.Count - visible.Count;

        var cards = folders.Cast<object>().Concat(visible.Select(CardFor)).ToList();
        _listItems = cards;
        OnPropertyChanged(nameof(ListItems));
        LayoutRows();

        IsEmpty = cards.Count == 0;
        EmptyText = needle.Length > 0
            ? $"この下に「{needle}」に当てはまる商品・フォルダはありません。"
            : HasUnresolved
                ? "このフォルダの直下には、管理している商品も子フォルダもありません。未確定のファイルは上の「未確定として開く」から片付けられます。"
                : "このフォルダの直下には、管理している商品も子フォルダもありません。";
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(ExcludedText));
        OnPropertyChanged(nameof(HasExcluded));
    }

    /// <summary>カードは探し直しても作り直さない（なぞって選んだ絵や星の状態を残す）。</summary>
    private ItemCardViewModel CardFor(ItemRecord item)
    {
        if (!_cards.TryGetValue(item.Id, out var card))
        {
            // 右の欄のカードにも「更新あり」の札と「既読にする」を出す（ユーザ判断 2026-10-02「検索にも出しましょう」）
            card = _main.Search.CreateCardWithUpdates(item);
            card.SelectionChanged += OnCardSelectionChanged;
            card.IsSelectionMode = HasSelection;
            _cards[item.Id] = card;
        }

        return card;
    }

    /// <summary>商品名・ショップ名・この商品のファイル名で探す。大文字小文字・かなの種類・全角半角を区別しない（画面内検索と同じ）。</summary>
    private static bool ItemHits(ItemRecord item, string needle)
        => Hits(item.DisplayName, needle)
            || Hits(item.Booth.Shop?.Name, needle)
            || item.Local.OwnedFiles.SelectMany(file => file.Paths).Any(path => Hits(System.IO.Path.GetFileName(path), needle));

    private static bool Hits(string? text, string needle)
        => text is not null && CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, needle, Views.FindInPage.Options) >= 0;

    // ---- まとめて操作（検索画面と同じ・ユーザ指示 2026-09-14：フォルダも検索と同等の発見手段なので同等にする） ----

    private bool _isSendingToUnity;

    /// <summary>「まとめて編集する」で送った商品。画面の履歴の控えに預け、戻った時に選び直す（<see cref="SentToEditIds"/>）。</summary>
    private HashSet<string> _sentToEdit = new(StringComparer.Ordinal);

    /// <summary>離れる時に預ける、編集へ送って今も選んでいる商品の ID。送っていなければ null（商品ページなどで離れた時は選びを戻さない）。</summary>
    internal IReadOnlyList<string>? SentToEditIds()
        => _sentToEdit.Count == 0 ? null : SelectedCards().Select(card => card.Item.Id).Where(_sentToEdit.Contains).ToList();

    /// <summary>戻った時に、編集へ送っていた商品を選び直す。右の一覧に出ているカードだけが対象（出ていない物は選べない）。</summary>
    internal void ReselectSentToEdit(IReadOnlyList<string>? ids)
    {
        if (ids is not { Count: > 0 })
        {
            return;
        }

        var wanted = ids.ToHashSet(StringComparer.Ordinal);
        ChangeSelectionTogether(() =>
        {
            foreach (var card in _cards.Values.Where(card => wanted.Contains(card.Item.Id)))
            {
                card.IsSelected = true;
            }
        });
    }
    private string _unityQueueText = string.Empty;

    public RelayCommand SelectAllCommand => _selectAll ??= new RelayCommand(SelectAllShown);

    /// <summary>右の欄の商品を全部選ぶ（帯の「すべて選択」・Ctrl+A。フォルダは選べないので飛ばす）</summary>
    public void SelectAllShown() => CardClickSelection.SelectAll(ShownCards(), ChangeSelectionTogether);

    /// <summary>右の欄の商品の選び方を反転する（Ctrl+Shift+I。<see cref="CardClickSelection.Invert"/>）</summary>
    public void InvertSelection() => _clickSelection.Invert(ShownCards(), _cards.Values, ChangeSelectionTogether);

    private List<ItemCardViewModel> ShownCards() => _listItems.OfType<ItemCardViewModel>().ToList();

    public RelayCommand ClearSelectionCommand => _clearSelection ??= new RelayCommand(ClearSelection);

    public RelayCommand SendSelectionToEditCommand => _sendToEdit ??= new RelayCommand(() =>
    {
        var ids = SelectedCards().Select(card => card.Item.Id).ToList();
        if (ids.Count > 0)
        {
            // 選んでいた物は解除しない（検索と同じ・open.md 135 行、ユーザ判断 2026-11-20）。この画面は戻るたびに作り直すので、
            // 送った組を画面の履歴の控えへ預け、戻ったら選び直す（SentToEditIds）
            _sentToEdit = ids.ToHashSet(StringComparer.Ordinal);
            _main.ShowEditAsync(ids).Forget();
        }
    });

    public RelayCommand AddSelectionToModificationCommand => _addToModification ??= new RelayCommand(
        () => ItemSelectionActions.AddToModificationAsync(_services, SelectedCards()).Forget());

    public RelayCommand SendSelectionToUnityCommand => _sendToUnity ??= new RelayCommand(
        () => ItemSelectionActions.SendToUnityAsync(
            _services, SelectedCards(), sending => IsSendingToUnity = sending, text => UnityQueueText = text,
            _main.Search.NoteItemChanged).Forget(),
        () => !IsSendingToUnity);

    /// <summary>選んだ物に未読の更新があるか（検索の画面と同じ出し方）。</summary>
    public bool HasSelectedUpdates => _cards.Values.Any(card => card.IsSelected && card.HasUpdate);

    /// <summary>選んだ物のうち未読の更新がある商品を、まとめて既読にする（検索の画面と同じ道。1回の命令にまとめる）。</summary>
    public RelayCommand MarkSelectionReadCommand => _markSelectionRead ??= new RelayCommand(
        () => _main.Search.MarkUpdatesReadAsync(SelectedCards().Where(card => card.HasUpdate).ToList()).Forget(),
        () => HasSelectedUpdates);

    private RelayCommand? _markSelectionRead;
    private RelayCommand? _selectAll;
    private RelayCommand? _clearSelection;
    private RelayCommand? _sendToEdit;
    private RelayCommand? _addToModification;
    private RelayCommand? _sendToUnity;

    public bool IsSendingToUnity
    {
        get => _isSendingToUnity;
        private set
        {
            if (SetField(ref _isSendingToUnity, value))
            {
                OnPropertyChanged(nameof(ShowsSelectionBar));
                RelayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>帯を出すか。選んでいる間と、Unity へ送っている間（E10：1件でも進み具合を出す）。</summary>
    public bool ShowsSelectionBar => HasSelection || IsSendingToUnity || Bulk.IsRefreshing;

    /// <summary>帯の「お気に入り ▾」「タグ・属性 ▾」「その他 ▾」（検索の画面と同じ中身。ユーザ判断 2026-11-20）。</summary>
    public SelectionBulkActions Bulk => _bulk ??= new SelectionBulkActions(
        _services, _main, () => SelectedCards(), ApplyBulkChanged, () => OnPropertyChanged(nameof(ShowsSelectionBar)));

    private SelectionBulkActions? _bulk;

    /// <summary>
    /// まとめた操作で書いた記録を当てる。検索の写しへも渡す（戻ったときに古い星・タグが出ないように）。
    /// この画面のカードは作り直さず（選択を保つ）、星だけ揃える。非表示にした物は、1件の「非表示にする」と同じくこの一覧から外す
    /// </summary>
    private void ApplyBulkChanged(IReadOnlyList<ItemRecord> items)
    {
        _main.Search.NoteItemsChanged(items, keepSelection: true);
        var hidden = false;
        foreach (var item in items)
        {
            ReplaceIn(_directItems, item);
            ReplaceIn(_allItems, item);
            if (_cards.TryGetValue(item.Id, out var card))
            {
                card.IsFavorite = item.Local.IsFavorite;
            }

            if (item.Local.IsHidden)
            {
                _directItems.RemoveAll(entry => entry.Id == item.Id);
                _allItems.RemoveAll(entry => entry.Id == item.Id);
                if (card is not null)
                {
                    card.IsSelected = false;
                }

                hidden = true;
            }
        }

        if (hidden)
        {
            Rebuild();
        }

        static void ReplaceIn(List<ItemRecord> list, ItemRecord item)
        {
            var index = list.FindIndex(entry => entry.Id == item.Id);
            if (index >= 0)
            {
                list[index] = item;
            }
        }
    }

    /// <summary>送るのをやめる（E7）。</summary>
    public RelayCommand StopUnityCommand => _stopUnity ??= new RelayCommand(Services.UnityImportQueue.Stop);

    private RelayCommand? _stopUnity;

    public string UnityQueueText
    {
        get => _unityQueueText;
        private set
        {
            if (SetField(ref _unityQueueText, value))
            {
                OnPropertyChanged(nameof(HasUnityQueueText));
            }
        }
    }

    public bool HasUnityQueueText => UnityQueueText.Length > 0;

    public int SelectedCount => _cards.Values.Count(card => card.IsSelected);

    public bool HasSelection => SelectedCount > 0;

    public string SelectionText => $"{SelectedCount} 件を選択中";

    /// <summary>ファイルを割り振れるか（検索の画面と同じ。帯は3つの画面で同じ型なので、どこから押しても同じサブ画面が開く）。</summary>
    public bool CanOpenFilePool => SelectedCount >= 2;

    public RelayCommand OpenFilePoolCommand => _openFilePool ??= new RelayCommand(
        () => _main.ShowFilePool(SelectedCards().Select(card => card.Item.Id).ToList()));

    private RelayCommand? _openFilePool;

    /// <summary>選んだカード。表示中の並びを先に、探し直して見えなくなった物を後に（検索画面と同じ）。</summary>
    private List<ItemCardViewModel> SelectedCards()
    {
        var cards = _listItems.OfType<ItemCardViewModel>().Where(card => card.IsSelected).ToList();
        cards.AddRange(_cards.Values.Where(card => card.IsSelected && !cards.Contains(card)));
        return cards;
    }

    public void ClearSelection() => ChangeSelectionTogether(() =>
    {
        _clickSelection.Forget();
        foreach (var card in _cards.Values.Where(card => card.IsSelected).ToList())
        {
            card.IsSelected = false;
        }
    });

    private readonly CardClickSelection _clickSelection = new();

    /// <summary>Ctrl・Shift+クリックで選ぶ（検索画面と同じ）。範囲は右の欄の並びの商品だけ（フォルダは選べないので飛ばす）</summary>
    public bool SelectByClick(ItemCardViewModel card, bool control, bool shift)
        => _clickSelection.Click(card, control, shift, ShownCards(), _cards.Values, ChangeSelectionTogether);

    public void NoteSelectionAnchor(ItemCardViewModel card) => _clickSelection.NoteAnchor(card);

    private bool _batchingSelection;

    /// <summary>
    /// まとめて選ぶ・外す間は、1件ごとの知らせを止め、最後に1回だけ知らせる（外部の点検 2026-10-07）。
    /// 1件ごとに知らせると、そのたびに全部のカードへ「選ぶ操作中か」を配り直し、件数も数え直すので、
    /// 2万件を全部選ぶと約4億回になり、その間ずっと画面が止まっていた
    /// </summary>
    private void ChangeSelectionTogether(Action change)
    {
        _batchingSelection = true;
        try
        {
            change();
        }
        finally
        {
            // 途中で例外が出ても、止めた知らせは必ず1回出す（帯や押せる・押せないが古いまま残らないように）
            _batchingSelection = false;
            OnCardSelectionChanged();
        }
    }

    /// <summary>1件でも選ぶと、カード全体が選択の的になる（検索画面と同じ。中を見るのは専用のボタンへ）。</summary>
    private void OnCardSelectionChanged()
    {
        if (_batchingSelection)
        {
            return;
        }

        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(HasSelectedUpdates));
        OnPropertyChanged(nameof(ShowsSelectionBar));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(CanOpenFilePool));
        _bulk?.NoteSelectionChanged();

        var selecting = HasSelection;
        foreach (var card in _cards.Values)
        {
            card.IsSelectionMode = selecting;
        }

        RelayCommand.RaiseCanExecuteChanged();

        // 購読しているソフトへ（plan 44）。ID は流すときに読む
        _services.PluginSelection.Note("folder", () => Services.PluginSelectionBatcher.SelectedIds(_listItems.OfType<ItemCardViewModel>(), _cards.Values));
    }

    /// <summary>帯の「プラグイン ▾」が送る選択（plan 44 の②。選択の出来事と同じ並べ方）。</summary>
    public IReadOnlyList<string> SelectedItemIdsForPlugins()
        => Services.PluginSelectionBatcher.SelectedIds(_listItems.OfType<ItemCardViewModel>(), _cards.Values);

    /// <summary>プラグインの項目の係（帯の「プラグイン ▾」を出すか）。</summary>
    public Services.PluginMenuService PluginMenus => _services.PluginMenus;

    // ---- カードの操作（検索画面と同じ・IItemCardHost） ----

    /// <summary>右の欄の中で開く（左の木の選びと、この一覧の流した位置を残す・open.md 95 行）。</summary>
    public void OpenItem(ItemCardViewModel card) => Owner.OpenItemInRightPane(card.Item);

    /// <summary>裏の取得がこの商品の画像を置いた。作ってあるカードだけ描き直す（まだ作っていないカードは作るときに絵を探す）。</summary>
    void IItemImagesListener.NoteItemImagesSaved(string itemId)
    {
        if (_cards.TryGetValue(itemId, out var card))
        {
            card.RefreshImages();
        }
    }

    public void OpenBooth(ItemCardViewModel? card) => _main.Search.OpenBooth(card);

    public Task ToggleFavoriteAsync(ItemCardViewModel card) => _main.Search.ToggleFavoriteAsync(card);

    /// <summary>
    /// カードの右クリックのメニュー。「開く」「Unity」も含めて検索画面と同じ命令を借りる（ユーザ指示 2026-09-19）。差し替えるのは2つ：
    /// 「改変に追加…」は、選んでいる最中に選んだ物の上で押したら選んだ全部（帯の「改変に追加…」と同じ）。
    /// 「非表示にする」は、この画面の一覧からもその場で外す
    /// </summary>
    public CardMenuCommands MenuCommands => _menuCommands ??= CardMenuCommands.BorrowedFrom(_main.Search) with
    {
        CanSelect = true,
        CardAddToModificationCommand = new RelayCommand(
            parameter => ItemSelectionActions.AddToModificationAsync(_services, ItemSelectionActions.CardsForMenu(SearchViewModel.AsCard(parameter), SelectedCards())).Forget(),
            parameter => SearchViewModel.AsCard(parameter) is not null),
        HideItemCommand = _hideItem,
    };

    private CardMenuCommands? _menuCommands;

    private readonly RelayCommand _hideItem;
}

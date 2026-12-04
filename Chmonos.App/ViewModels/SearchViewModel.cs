using System.IO;
using System.Collections.ObjectModel;
using System.Windows.Media.Imaging;
using Chmonos.App.Services;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 結果一覧の1行。仮想化の単位。
///
/// 中身は商品のカード（ItemCardViewModel）と、検索の並べ替えの区切りの札（SortDivider）。足し引きできる一覧にしてある。列数が変わるたびに行を全部作り直していた頃は、
/// ナビや絞り込みを畳むと見えている行のカードの見た目が全部作り直され、画面が 146〜380ms 固まった（U28）。
/// 並びの合っているカードには触らず、ずれた所だけを抜き差しする（<c>SearchViewModel.RebuildRows</c>）。
/// </summary>
public sealed class CardRow
{
    public ObservableCollection<object> Cards { get; } = [];
}

/// <summary>
/// 検索画面。アプリの生存期間中1つだけ持ち回るので、条件やスクロール位置がそのまま残る。
///
/// 絞り込み（離散値）と文字列検索を分けているのは、
/// 「なぜこの結果になったか」が分かるようにするため。
/// </summary>
public sealed partial class SearchViewModel : ViewModelBase, IItemCardHost, ISelectionScreen, ICardClickSelectionHost, IPluginSelectionSource
{
    /// <summary>カード1枚が占める幅（カードの幅 + 右の間。一覧の右下のスライダーで変わる）。列数の計算に使う。</summary>
    private static double CardSlotWidth => global::Chmonos.App.Services.CardMetrics.SlotWidth;

    /// <summary>最後に知らされた一覧の幅。カードの大きさが変わったときに、幅の知らせを待たずに割り直すため。</summary>
    private double _viewportWidth;

    /// <summary>結果一覧の左右の余白（ScrollViewerのPadding分）。</summary>
    private const double ResultsPadding = 36;

    private readonly AppServiceContainer _services;
    private readonly ThumbnailLoader _thumbnails;
    private readonly Dictionary<string, ItemCardViewModel> _cards = new(StringComparer.Ordinal);

    /// <summary>
    /// 商品ごとの検索対象文字列。正規化が高くつくので読み込み時に1度だけ作る。
    /// 入力1文字ごとに作り直すと、全商品ぶんの説明文を毎回畳むことになる。
    /// </summary>
    private Dictionary<string, Core.Services.SearchHaystack> _haystacks = new(StringComparer.Ordinal);

    /// <summary>
    /// カードと検索用の文字列を作ったときの記録の指紋（<see cref="Core.Services.ItemFingerprint"/>）。
    /// 読み直しで指紋が同じ商品は、カードも文字列も作り直さない。1件だけ差し替えた商品（編集の保存など）は
    /// ここから外し、次の読み直しで必ず作り直させる（差し替えた記録とディスクの記録が同じとは限らない）。
    /// 指紋を取った記録の実体も持ち、次の読み直しで同じ実体が来たら指紋を取り直さない
    /// </summary>
    private Dictionary<string, (ItemRecord Source, Guid Print)> _fingerprints = new(StringComparer.Ordinal);

    /// <summary>カードを作った・読み直させたときの、画像のフォルダの更新時刻。</summary>
    private Dictionary<string, DateTime> _imageStamps = new(StringComparer.Ordinal);

    /// <summary>
    /// 前の読み直しで「絵が1枚でもあるか」を調べた答えと、そのときのフォルダの日時。
    /// 取り込み中の読み直し（10秒ごと）で、日時の変わっていない商品のフォルダを列挙し直さないため
    /// </summary>
    private Dictionary<string, (DateTime Stamp, bool HasImage)> _imagePresence = new(StringComparer.Ordinal);

    private List<ItemRecord> _allItems = [];

    /// <summary>全件を読み終えて写しを差し替えたとき（使っている商品の見張りが、持っている商品で調べ直す）。</summary>
    public event EventHandler? ItemsLoaded;
    private List<ItemCardViewModel> _matches = [];
    private string _queryText = string.Empty;
    private Core.Services.SearchNode _queryNode = new Core.Services.SearchNode.All();
    private bool _searchAlternates;
    private Core.Services.AvatarCompatibilityIndex? _compatibility;

    /// <summary>素体の索引と検索欄の <c>avatar:</c> が引く登録簿。索引と同じときに捨てる（1回の絞り込みで2度読まない）。</summary>
    private AvatarRegistry? _avatarRegistry;

    /// <summary>検索欄の記法が見る、商品の記録の外の事実。絞り込みの1回ごとに作り直す（既読・登録簿の変化を拾うため）。</summary>
    private Core.Services.SearchFacts? _searchFacts;
    private bool _isLoading;
    private bool _isFilterPanelCollapsed;
    private int _columns = 1;
    private SortOption _sort = DefaultSort;

    /// <summary>並べ替えに使う項目（M5）。BuildFacets で作り直す。</summary>
    private SortField _sortField = DefaultSortField;

    /// <summary>「最近」の足跡。絞り込み1回ぶんの間だけ持つ写し</summary>
    private RecentTimes? _recentTimes;

    /// <summary>改変から引いた「どのアバターにどの商品を使ったか」。null は「まだ読んでいない」</summary>
    private ModificationUsage? _modificationUsage;
    private List<string> _attributeNames = [];

    /// <summary>ライブラリにあるBOOTHタグの全種類。候補の元。</summary>
    private List<string> _boothTagNames = [];

    private MainViewModel? _main;

    /// <summary>「取り込み中に n 件増えました」の1行を出すために見る。</summary>
    public MainViewModel? Main => _main;

    private readonly System.Windows.Threading.Dispatcher _dispatcher;

    public SearchViewModel(AppServiceContainer services, ThumbnailLoader thumbnails)
    {
        _services = services;
        _thumbnails = thumbnails;
        // 表示順のメニューの印は今の項目から作る。項目を替える所（選ぶ・履歴から戻す・組み直す）はどれも SortField を知らせるので、ここで続けて知らせる
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SortField))
            {
                OnPropertyChanged(nameof(SortMenu));
            }
        };
        global::Chmonos.App.Services.CardMetrics.Changed += RelayoutForCardSize;
        _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _services.Store.Extensions.SearchIndex.Loaded += OnExtensionsLoaded;
        _services.Store.Extensions.ValuesChanged += OnExtensionValuesChanged;
        ClearFiltersCommand = new RelayCommand(() => ClearFiltersKeepingHistoryAsync().Forget());
        SelectAllCommand = new RelayCommand(SelectAllShown);
        ClearSelectionCommand = new RelayCommand(ClearSelection);
        SendSelectionToEditCommand = new RelayCommand(SendSelectionToEdit, () => SelectedCount > 0);
        AddSelectionToModificationCommand = new RelayCommand(() => AddSelectionToModificationAsync().Forget(), () => SelectedCount > 0);
        SendSelectionToUnityCommand = new RelayCommand(() => SendSelectionToUnityAsync().Forget(), () => SelectedCount > 0 && !IsSendingToUnity);
        // 行き先が無いものは押せなくする（ユーザ指示 2026-09-20・R1）。押しても黙って何も起きなかった。
        // 理由はカードのツールチップ（ItemCardViewModel の OpenBoothTip など）で出す
        OpenBoothCommand = new RelayCommand(
            parameter => OpenBooth(AsCard(parameter)),
            parameter => AsCard(parameter) is { HasBoothPage: true });
        OpenShopCommand = new RelayCommand(
            parameter => OpenShop(AsCard(parameter)),
            parameter => AsCard(parameter) is { HasShop: true });
        CopyLinkCommand = new RelayCommand(
            parameter => CopyLink(AsCard(parameter)),
            parameter => AsCard(parameter) is { HasBoothPage: true });
        CopyIdCommand = new RelayCommand(
            parameter => CopyId(AsCard(parameter)),
            parameter => AsCard(parameter) is not null);
        EditItemCommand = new RelayCommand(parameter => EditItemAsync(AsCard(parameter)).Forget());
        RevealCommand = new RelayCommand(parameter => Reveal(AsCard(parameter)));
        CardUnpackCommand = new RelayCommand(parameter =>
        {
            if (AsCard(parameter) is { } card)
            {
                ItemFileActions.UnpackAsync(_services, card.Item, NoteItemChanged).Forget();
            }
        });
        CardSendToUnityCommand = new RelayCommand(parameter => CardUnityAsync(
            AsCard(parameter), "Unityへ送る", "Unityへ送るunitypackageを選んでください。", "送る",
            (card, packages) => ItemUnityActions.SendAsync(_services, card.Item, packages, SendUi, presenceChanged: NoteItemChanged)).Forget());
        CardSendToUnityWithRecordCommand = new RelayCommand(parameter => CardUnityAsync(
            AsCard(parameter), "改変に追加して送る", "改変に追加してUnityへ送るunitypackageを選んでください。", "次へ",
            (card, packages) => ItemUnityActions.SendWithRecordAsync(_services, card.Item, packages,
                (text, failed) => TellSent("改変に追加して送る", text, failed), SendUi)).Forget());
        CardSelectInUnityCommand = new RelayCommand(parameter =>
        {
            if (AsCard(parameter) is { } card)
            {
                ItemUnityActions.SelectItemAsync(_services, card.Item, (text, failed) => Tell("Unityで選択", text, failed)).Forget();
            }
        });
        HideItemCommand = new RelayCommand(parameter => HideItemAsync(AsCard(parameter)).Forget());
        CardAddToModificationCommand = new RelayCommand(
            parameter => AddCardsToModificationAsync(AsCard(parameter)).Forget(), parameter => AsCard(parameter) is not null);
        ToggleFilterPanelCommand = new RelayCommand(ToggleFilterPanel);
        _isFilterPanelCollapsed = services.UiState.FilterPanelCollapsed;
        _openUnityOnly = services.UiState.SearchOpenUnityOnly;
        RestoreSort(services.UiState.SearchSort);
        _isListMode = ItemListMode.IsList(services, "search");

        // 前回の条件を値まで戻す（ユーザ判断 2026-09-16 Q10。前は種類だけ戻していた）
        InitializeModules(services.UiState.SearchModules);

        StartFirstOpenProjectsCheck();
        ReloadAsync().Forget();
    }

    /// <summary>
    /// 絞り込みパネルを畳んでいるか。
    ///
    /// 畳んでも条件は外さない。**畳むのは見えなくすることで、外すことではない**ので、
    /// 畳んだ姿に効いている条件の数を出して、結果が絞られていることが分かるようにする。
    /// </summary>
    public bool IsFilterPanelCollapsed
    {
        get => _isFilterPanelCollapsed;
        private set
        {
            if (SetField(ref _isFilterPanelCollapsed, value))
            {
                FilterPane.IsCollapsed = value;
            }
        }
    }

    private PaneColumn? _filterPane;

    /// <summary>
    /// 絞り込み欄の列。開いたときの幅はドラッグで変えられる（ユーザ判断 2026-09-14）。
    /// 畳んだときの幅（34）は、開くボタンと縦書きの見出しが通る分だけで変えない。
    /// </summary>
    public PaneColumn FilterPane => _filterPane ??= new PaneColumn(_services.PaneWidths, "search.filter", collapsedWidth: 34, followsResetAll: true)
    {
        IsCollapsed = IsFilterPanelCollapsed,
    };

    public RelayCommand ToggleFilterPanelCommand { get; }

    private void ToggleFilterPanel()
    {
        IsFilterPanelCollapsed = !IsFilterPanelCollapsed;
        var collapsed = IsFilterPanelCollapsed;
        _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.ChangeUiState(
            state => state with { FilterPanelCollapsed = collapsed })).Forget();
    }

    /// <summary>画面遷移のために親を後から渡す（生成順の都合でコンストラクタでは受け取れない）。</summary>
    public void AttachMain(MainViewModel main)
    {
        _main = main;

        // リストの列（使った改変の数・新しい版・アバターの名前）の材料。検索・フォルダ・ショップのカードはどれもここの決め方を指す。
        // 引くのは列を描くときだけ（改変は主の画面の見張りが持つ答えを使い、行ごとに読まない）
        var sources = new ItemListRowSources(
            () => _main?.UsedItems.Current ?? Core.Services.UsedItems.Empty,
            itemId => _itemsById.GetValueOrDefault(itemId)?.DisplayName);
        _cardInfo.RowSources = sources;
        _plainCardInfo.RowSources = sources;
    }

    /// <summary>
    /// 商品を開く。**ここで検索の履歴を1件積む**（ユーザ指示）。
    ///
    /// 絞り込みは打つたびに変わるので、変わるたびに残すとゴミになる。
    /// 「探して見つけた」が一区切りで、実りのあった検索だけが残る。
    /// </summary>
    /// <summary>
    /// 裏の取得がこの商品の画像を置いた（UIスレッドで呼ばれる）。カードを描き直させる。
    /// 一覧ごと組み直さないのは、絞り込みやスクロール位置を崩さないため。
    /// </summary>
    public void NoteItemImagesSaved(string itemId)
    {
        if (_cards.TryGetValue(itemId, out var card))
        {
            card.RefreshImages();
        }
    }

    public void OpenItem(ItemCardViewModel card)
    {
        RecordHistoryAsync().Forget();
        _main?.ShowItem(card.Item);
    }

    // ---- 検索の履歴 ----

    public int TotalCount => _allItems.Count;

    /// <summary>読んである全商品から1件を引く。持っているアバターの絵に、その商品の1枚目を使うため（U18）。</summary>
    /// ID の表で引く。アバターの管理は行ごとに2回呼ぶ（約400行）ので、2000件を頭から探すと1回の組み直しで約160万回比べていた
    public ItemRecord? FindItem(string itemId) => _itemsById.GetValueOrDefault(itemId);

    /// <summary>ID から引く表。<see cref="_allItems"/> と同じ時機に作り直し、1件の差し替えも両方へ当てる。</summary>
    private Dictionary<string, ItemRecord> _itemsById = new(StringComparer.Ordinal);

    /// <summary>
    /// その商品のカード（右クリックを借りる画面のため・M2）。手元に無ければ null。
    /// 検索のカードは貸さない：カードの選ぶ箱を押すと検索の選択に数えられ、検索の全カードが「押すと選択の切り替え」に
    /// 変わる（よその画面で押しても商品ページへ行かなくなる）。カードの ViewModel は部品を持たないので、作る代償は小さい
    /// </summary>
    public ItemCardViewModel? CardFor(string itemId) => FindItem(itemId) is { } item ? ToCard(item, _plainCardInfo) : null;

    /// <summary>
    /// そのファイルを持っている（外していない）別の商品。商品ページの灰色の行で、
    /// 「この商品に戻す」を押す前に戻せないことを見せるため。読んである写しから引くので、
    /// 最後に読み直してからの紐付けは見えない（押したときに保存側で改めて確かめる）。
    /// </summary>
    /// <summary>
    /// 読んである全商品の写し（取り出した時点のもの）。ショップ一覧・ショップ画面が、開くたびに
    /// 全商品のJSONを読み直さずに数えるため（ユーザ指示 2026-09-12）。
    /// **画面のスレッドで呼ぶ。**お気に入りの切り替えがこの一覧をその場で書き換えるので、
    /// 裏で数える側には取り出した写しを渡す。新しくなる時機は検索画面と同じ（取り込み後・編集を終えた後など）
    /// </summary>
    public IReadOnlyList<ItemRecord> SnapshotItems() => _allItems.ToList();

    /// <summary>
    /// 全商品。検索の写しがあればそれを、まだ読んでいなければ（起動直後・0件）ディスクから読む。
    /// 候補・名前で引く・持っているファイルを集める、のような「最後に読み直した時点の姿で足りる」所のため。
    /// 前はこうした所が開くたび・押すたびに全件のJSONを読み直していた（2000件で約0.6秒）。
    /// **保存した直後の値が要る所では使わない**（写しが新しくなるのは検索の読み直し・1件の差し替えのとき）。
    /// **画面のスレッドで呼ぶ**（写しを取り出すのは <see cref="SnapshotItems"/> と同じく画面のスレッド）
    /// </summary>
    public async Task<IReadOnlyList<ItemRecord>> ItemsAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = SnapshotItems();
        if (snapshot.Count > 0)
        {
            return snapshot;
        }

        return (await _services.Store.Items.LoadAllAsync(cancellationToken: cancellationToken)).Items;
    }

    public ItemRecord? FindFileOwner(string hash, string exceptItemId) => _allItems.FirstOrDefault(item =>
        item.Id != exceptItemId
        && item.Local.AttachedFiles.Any(file => string.Equals(file.Hash, hash, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// 所持している商品のID（所持＝ファイルかフォルダを1つ以上持つ）。
    /// 商品ページの対応アバターの札を「所持」の色にするのに使う（U25）。
    /// 検索画面は起動時に全商品を読んでいるので、札のために200件以上を読み直さない
    /// </summary>
    /// <summary>
    /// 変換経由の索引（docs/spec/conversion.md）を、手元の全商品から組む。商品ページの「変換経由」の段に使う。
    /// 組むのはプロファイルの商品（変換扱いを持つ物）だけを拾う1周で、手元の数千件でも軽いので、開くたびに組む（控えると、変換扱いを変えたときに古くなる）
    /// </summary>
    internal Core.Services.ConversionIndex ConversionIndexFor(Core.Services.AvatarCompatibilityIndex compatibility)
        => Core.Services.ConversionIndex.Build(
            compatibility,
            _allItems,
            _services.Settings.IncludeUnconfirmedConversion,
            _services.Settings.UseDetectedVariationTargets,
            _services.Store.ConversionPairs.Load().Pairs);

    public IReadOnlySet<string> OwnedItemIds() => _allItems
        .Where(item => item.IsOwned)
        .Select(item => item.Id)
        .ToHashSet(StringComparer.Ordinal);

    public int ShopCount => _allItems
        .Select(item => item.ShopSubdomain)
        .Where(subdomain => subdomain is not null)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Count();

    /// <summary>
    /// 編集を待っている件数（ナビのバッジ）。取り込みの③がまだの商品は数えない——
    /// 数えると、押して開いた編集画面にその商品が出てこない（U8・U10）
    /// </summary>
    public int NeedsEditCount => _allItems.Count(CountsAsNeedsEdit);

    /// <summary>
    /// ナビの「未:」に数える商品か。編集の順番（<c>BuildDefaultQueueAsync</c>）と同じ条件にそろえる。
    /// 「所持している商品だけ」（設定）が入っているときは、情報だけの商品も数えない——数えると、押して開いた編集画面に出てこない（③待ちと同じ理由）。
    /// 検索の条件「編集状況」の未入力は、画面で自由に絞る道具なので、この切り替えには従わない
    /// </summary>
    internal bool CountsAsNeedsEdit(ItemRecord item)
        => item.Local.UserTags.Count == 0
            && _main?.IsAwaitingDetection(item.Id) != true
            && (!_services.Settings.EditOwnedOnly || item.IsOwned);

    /// <summary>設定の切り替えで数が変わったことを、ナビへ知らせる。</summary>
    internal void NoteNeedsEditCountChanged() => OnPropertyChanged(nameof(NeedsEditCount));

    /// <summary>
    /// 一覧を下へ読み進めているか。取り込みで増えた商品を黙って入れるか、
    /// 「押すと反映」の1行にするかの分かれ目（U10）。画面の側が知らせる
    /// </summary>
    public bool IsScrolledDown { get; set; }

    /// <summary>
    /// 一覧をどこまで送っていたか。**商品を開いて戻ったときに、同じ所へ返すために持つ。**
    ///
    /// この画面（ViewModel）はアプリの生存期間中1つを持ち回しているが、
    /// 主画面の `ContentControl` は行き来のたびに View を作り直すので、
    /// スクロール位置だけは View と一緒に捨てられていた。条件も並びも残るのに足元だけ戻る、
    /// という直しにくい見え方になっていたので、画面の側から預かる。
    ///
    /// カードとリストで別に持つのは、送る単位が違うため（カードは画素・リストは行）。
    /// 覚えるのはアプリを閉じるまで（`ui-state.json` には書かない。
    /// 起動し直したときは、前に見ていた途中ではなく先頭から見たいはず）
    /// </summary>
    public double CardScrollOffset { get; set; }

    /// <inheritdoc cref="CardScrollOffset"/>
    public double ListScrollOffset { get; set; }

    /// <summary>
    /// 速く流しているかを知らせる（U12・U27）。流している間はカードの絵を小さく読み、
    /// 止まったら小さく読んだカードだけ正規の大きさで読み直させる。
    /// </summary>
    public void SetFastScrolling(bool fast)
    {
        if (_thumbnails.IsFastScrolling == fast)
        {
            return;
        }

        _thumbnails.IsFastScrolling = fast;
        if (!fast)
        {
            foreach (var card in _cards.Values)
            {
                card.NoteScrollSettled();
            }
        }
    }

    /// <summary>件数。設定「非表示にしている件数を検索結果に出す」が入っていれば、隠している数も添える。</summary>
    public string ResultSummary => _hiddenCount > 0 && _services.Settings.ShowHiddenCountInSearch
        ? $"{_matches.Count} 件（+{_hiddenCount} 件非表示）"
        : $"{_matches.Count} 件";

    public bool IsEmpty => !IsLoading && _matches.Count == 0;

    /// <summary>
    /// 結果一覧の表示幅が変わったときに呼ぶ。列数が変わったときだけ行を組み直す。
    /// </summary>
    public void SetViewportWidth(double width)
    {
        _viewportWidth = width;
        var columns = Math.Max(1, (int)((width - ResultsPadding) / CardSlotWidth));
        if (columns == _columns)
        {
            return;
        }

        _columns = columns;
        RebuildRows();
    }

    /// <summary>
    /// カードの大きさが変わった（一覧の右下のスライダー）。一覧の幅は変わらないので知らせが来ない。覚えている幅で割り直す。
    /// **列数が変わらなければ行に触らない**——カードの大きさは見た目の側（DynamicResource）が変えるので、
    /// ドラッグの間に行を組み直し続けるとカクつく
    /// </summary>
    private void RelayoutForCardSize()
    {
        if (_viewportWidth > 0)
        {
            SetViewportWidth(_viewportWidth);
        }

        if (_cardEdgePixels != global::Chmonos.App.Services.CardMetrics.EdgePixels)
        {
            _cardEdgePixels = global::Chmonos.App.Services.CardMetrics.EdgePixels;
            foreach (var card in _cards.Values)
            {
                card.NoteCardEdgeChanged();
            }
        }
    }

    /// <summary>絵を読んだ大きさ。刻みを越えたときだけカードに読み直させる（ドラッグの間に毎回読み直さない）。</summary>
    private int _cardEdgePixels = global::Chmonos.App.Services.CardMetrics.EdgePixels;

    /// <summary>
    /// 読み直しは投げっぱなしの道が複数ある（取り込みの進捗・起動時の裏の作業・編集の後・商品ページの操作）。
    /// **2本重ねない。**重なるとカードを作り直す途中で一覧の差し替えが競り、選択が落ち、
    /// 先に終わった方が「読み込み中」を下ろしてしまう。
    /// 走っている最中に来た分は、終わってから1回だけやり直す（同じ読み直しを何本も並べない）。
    /// </summary>
    private readonly SemaphoreSlim _reloadGate = new(1, 1);

    private bool _reloadAgain;

    /// <summary>
    /// 読み直しがファイルを読み始めてから、1件の差し替え・足し（<see cref="NoteItemChanged"/>・<see cref="NoteItemSaved"/>）で
    /// 変えた商品。読み直しの最中だけ持つ（null なら読み直していない）。
    ///
    /// 読み直しは初めにファイルを全部読み、裏で並べ替えと検索用の文字列を作ってから写しを丸ごと差し替える。
    /// その間に編集画面で保存した1件は、読み直しが先に読んだ古い中身で上書きされ、次に読み直すまで古いまま残った
    /// （大量の未編集を片付けているときに、保存した一部が検索に出ない・「未:」が減らない、と報告された）。
    /// 差し替え終えたところで、ここに覚えた商品を当て直す。覚えた中身は保存の直後にファイルから読んだ物で、
    /// 読み直しが読んだ物より後なので新しい（ユーザ判断 2026-09-29：もう1周読み直すより、新しい方を残す）
    /// </summary>
    private Dictionary<string, ItemRecord>? _notedSinceLoad;

    private void RememberNoted(ItemRecord item)
    {
        if (_notedSinceLoad is { } noted)
        {
            noted[item.Id] = item;
        }
    }

    public async Task ReloadAsync()
    {
        if (!await _reloadGate.WaitAsync(0))
        {
            _reloadAgain = true;
            return;
        }

        try
        {
            do
            {
                _reloadAgain = false;
                await ReloadCoreAsync();
            }
            while (_reloadAgain);
        }
        finally
        {
            _reloadGate.Release();
        }
    }

    private async Task ReloadCoreAsync()
    {
        IsLoading = true;

        // 「まとめて編集する」で送った分は選んだままにする。読み始めた時点の組で決める（ナビで検索へ戻った時の読み直しは、
        // 戻った後に済むことがあり、その時には組を捨てている）
        var keepSelected = _sentToEdit;

        // 読む前に覚え始める（読んだ後に始めると、読んでから覚え始めるまでの間の保存を取りこぼす）
        _notedSinceLoad = new Dictionary<string, ItemRecord>(StringComparer.Ordinal);
        try
        {
            var loaded = await _services.Store.Items.LoadAllAsync();

            // 前の指紋と文字列は画面のスレッドで写してから裏へ渡す（1件の差し替えが画面のスレッドで書き換えるため）
            var previousPrints = new Dictionary<string, (ItemRecord Source, Guid Print)>(_fingerprints, StringComparer.Ordinal);
            var previousHaystacks = new Dictionary<string, Core.Services.SearchHaystack>(_haystacks, StringComparer.Ordinal);
            var checkImagesPending = _main?.IsImporting == true && _services.Settings.SaveImages;

            // 並べ替えと検索用の文字列作りは、はっきり画面のスレッドの外で行う（夜の調査 2026-09-13）。
            // await の続きは画面のスレッドに戻るので、ここにそのまま書くと画面のスレッドで走り、
            // 2000件で約0.5秒、読み込むたびに画面が止まっていた（起動・取り込みや編集の後の読み直し）。
            // 作り終えてから画面のスレッドで差し替えるので、作っている途中の表を画面が読むことは無い
            var previousStamps = _imageStamps;
            var previousPresence = _imagePresence;
            var (sorted, built, prints, imagePending, stamps, presenceMemo, unread) = await Task.Run(() =>
            {
                // 外付けのドライブ文字が変わっていないかを読み直す（通し番号を読むので、ここで）。
                // 表は書かない：控えるのは取り込みとフォルダビューを開いた時（ユーザ判断 2026-09-14）
                try
                {
                    _services.Volumes.RefreshRemap();
                }
                catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException
                                                      or System.Text.Json.JsonException)
                {
                    Core.Diagnostics.AppLog.Error("検索：ドライブ文字の読み替えを確かめる", exception);
                }

                // 未確定で登録した1件を足す所（NoteItemAdded）と同じ決まりで並べる
                var sortedItems = Core.Services.ItemOrder.LibraryOrder(loaded.Items);

                // 記録が前と同じ商品は、文字列もカードも前の物を使う。取り込み中は10秒ごとに読み直すが、
                // 変わるのはその間に増えた・進んだ数件だけで、残りの2000件ぶんの文字列作り（約0.5秒）とカード作りは無駄だった
                // 指紋は、前に取った記録と同じ実体（参照が同じ）なら前の物を使う。全件の読み込みは変わっていないファイルの
                // 記録を控えから同じ実体で返すので、取り直すのは変わった商品だけになる（2万件で取り直し約1秒・割り当て 81MB。
                // 2026-12-04 の洗い出し）。実体は書き換えられない形なので、同じ実体なら指紋も同じ
                var fingerprints = new Dictionary<string, (ItemRecord Source, Guid Print)>(sortedItems.Count, StringComparer.Ordinal);
                foreach (var item in sortedItems)
                {
                    fingerprints[item.Id] = previousPrints.TryGetValue(item.Id, out var known) && ReferenceEquals(known.Source, item)
                        ? known
                        : (item, Core.Services.ItemFingerprint.Of(item));
                }

                // 検索対象の文字列はここで作る。正規化は全商品の説明文を畳むので、
                // UIスレッドに乗せると読み込みのたびに画面が固まる
                var haystacks = sortedItems.ToDictionary(
                    item => item.Id,
                    item => previousPrints.TryGetValue(item.Id, out var print) && print.Print == fingerprints[item.Id].Print
                             && previousHaystacks.TryGetValue(item.Id, out var kept)
                        ? kept
                        : Core.Services.SearchText.Build(item, _services.KanjiReadings),
                    StringComparer.Ordinal);

                // API が同じ記録の物から借りられるように覚える（使い回した文字列も、今の記録の物で）。SearchText.Remember に理由
                foreach (var item in sortedItems)
                {
                    Core.Services.SearchText.Remember(item, haystacks[item.Id]);
                }

                // 画像のフォルダの更新時刻。使い回すカードは絵の並びを覚えているので、フォルダが変わった商品
                // （商品ページで画像を消した・取り直したなど、記録は変わらずに絵だけ変わる）は読み直させる
                // 前の日時が無い最初の読み直しだけ、親の images を1回列挙して取る（2万件で1つずつは 1.2〜1.6秒、列挙は 20〜30ms）。
                // 列挙の日時はファイルを足した・消した直後に古いことがあるので、前と比べる2回目からは1つずつ問い合わせる（ImageFolderPresence）
                var listed = previousStamps.Count == 0
                    ? Core.Images.ImageFolderPresence.ListStamps(_services.Paths.ImagesDir)
                    : null;
                var imageStamps = new Dictionary<string, DateTime>(sortedItems.Count, StringComparer.Ordinal);
                foreach (var item in sortedItems)
                {
                    imageStamps[item.Id] = listed is null
                        ? Core.Images.ImageFolderPresence.Stamp(_services.Paths.ItemImagesDir(item.Id))
                        : listed.GetValueOrDefault(item.Id, DateTime.MinValue);
                }

                // 取り込み中に「画像を取得中」を出す商品（絵がまだ1枚も無い）。フォルダを見るのはここで済ませる。
                // 画面のスレッドでカードを作るたびに見ていて、2000件なら読み直しのたびに2000回フォルダを開いていた。
                // さらに、上で取った日時が前の読み直しと同じ商品は前の答えを使う（取り込み中の読み直し 201ms → 40ms。
                // ImageFolderPresence）
                var pending = new HashSet<string>(StringComparer.Ordinal);
                var presence = previousPresence;
                if (checkImagesPending)
                {
                    (pending, presence) = Core.Images.ImageFolderPresence.FindWithoutImages(
                        sortedItems
                            .Where(item => item.Booth.Images.Count > 0)
                            .Select(item => (item.Id, imageStamps[item.Id])),
                        previousPresence,
                        id => Core.Images.ImageFolderPresence.HasAnyImage(_services.Paths.ItemImagesDir(id)));
                }

                // 未読の更新の知らせ（カードの札・条件「更新あり」）も同じ時点で読む
                return (sortedItems, haystacks, fingerprints, pending, imageStamps, presence, ReadUnreadUpdates());
            });

            await WaitFirstOpenProjectsCheckAsync();

            var noted = _notedSinceLoad;
            _allItems = sorted;
            ItemsLoaded?.Invoke(this, EventArgs.Empty);
            var byId = new Dictionary<string, ItemRecord>(sorted.Count, StringComparer.Ordinal);
            foreach (var item in sorted)
            {
                byId[item.Id] = item;
            }

            _itemsById = byId;
            _haystacks = built;
            _favoriteShops = Core.Services.ShopNotes.FavoriteKeys(_services.Store.ShopNotes.Load());

            RunOnUiThread(() =>
            {
                // カードは絞り込みのたびには作り直さず、itemごとに1つを使い回す。
                // 作り直すと、件数に比例した生成コストがキー入力のたびに掛かる。
                // 読み直しでも、記録とカードに効く値が前と同じ商品は前のカードを使う（見えているカードの絵や
                // なぞりの途中の状態もそのまま残る）。選択だけは今までどおり読み直しで外す（「まとめて編集する」で送った分は残す。KeepsSelection）
                var previousCards = new Dictionary<string, ItemCardViewModel>(_cards, StringComparer.Ordinal);
                _cards.Clear();
                var reused = 0;
                foreach (var item in _allItems)
                {
                    var pendingImage = imagePending.Contains(item.Id);
                    var imagesChanged = !previousStamps.TryGetValue(item.Id, out var stamp) || stamp != stamps[item.Id];
                    if (previousCards.Remove(item.Id, out var kept)
                        && previousPrints.TryGetValue(item.Id, out var print) && print.Print == prints[item.Id].Print
                        && CardStillFits(kept, item, pendingImage)
                        // 絵の読み直しは「画像を取得中」の札も下ろすので、札を出したままにする物は作り直す
                        && !(imagesChanged && pendingImage))
                    {
                        kept.SelectionChanged -= OnCardSelectionChanged;
                        kept.IsSelected = KeepsSelection(kept, keepSelected);
                        kept.SelectionChanged += OnCardSelectionChanged;
                        if (imagesChanged)
                        {
                            kept.RefreshImages();
                        }

                        _cards[item.Id] = kept;
                        reused++;
                        continue;
                    }

                    if (kept is not null)
                    {
                        kept.SelectionChanged -= OnCardSelectionChanged;
                    }

                    var card = ToCard(item, pendingImage);
                    card.IsSelected = KeepsSelection(kept, keepSelected);
                    card.SelectionChanged += OnCardSelectionChanged;
                    _cards[item.Id] = card;
                }

                foreach (var gone in previousCards.Values)
                {
                    gone.SelectionChanged -= OnCardSelectionChanged;
                }

                _fingerprints = prints;
                _imageStamps = stamps;
                _imagePresence = presenceMemo;
                // 効き目を画面なしで数えるための足跡（CHMONOS_UITRACE のときだけ書く）
                Core.Services.UiTrace.Write("速さ", $"検索の読み直し：{_allItems.Count} 件のうちカードを作った {_allItems.Count - reused} 件");

                OnCardSelectionChanged();

                _unreadUpdates = unread.Unread;
                _unreadStamp = unread.Stamp;
                ApplyUpdatesToCards();

                // カテゴリ（自分で入れた分類を含む）・タグ・アバターなどの候補は、全商品から組み直す
                BuildFacets();
                ApplyFilters();
                OnPropertyChanged(nameof(TotalCount));
                OnPropertyChanged(nameof(ShopCount));
                OnPropertyChanged(nameof(NeedsEditCount));

                // 読み直しの最中に保存した商品を、保存した中身で当て直す（読み直しが読んだ古い中身を残さない）。
                // 入れ物は差し替える前に受け取っておく——別のスレッドから呼ばれたときはここが後回しになり、
                // 先に finally が覚えるのをやめるため
                if (noted is { Count: > 0 })
                {
                    // 当て直しの中でも覚える（その入れ物がまだ生きていれば書き足す）ので、写しを取ってから回す
                    foreach (var item in noted.Values.ToList())
                    {
                        NoteItemSaved(item);
                    }
                }

                // 手元の物が全部取り外し中の商品の帯。ディスクを見るので、カードを作った後に裏で確かめる
                RefreshDetached();

                // 全件の読み込みと検索対象の文字列作りが出したゴミを、ここでOSへ返させる（#71）
                Chmonos.App.Services.MemoryTrim.Request();
            });
        }
        finally
        {
            // 読めずに抜けたときも覚えるのをやめる（1件の差し替えはもう写しに入っている）
            _notedSinceLoad = null;
            IsLoading = false;
        }
    }

}

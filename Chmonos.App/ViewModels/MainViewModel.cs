using System.IO;
using Chmonos.App.Services;
using Chmonos.Core.Models;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 画面の切り替えと、ナビに出す件数を持つ。
/// 画面はタブではなく同一ウィンドウ内の差し替えにする（決定事項）。
/// </summary>
public sealed partial class MainViewModel : ViewModelBase
{
    private readonly AppServiceContainer _services;
    private object? _currentViewModel;
    private readonly Services.PluginScreenTracker _pluginScreen;
    private int _unresolvedCount;
    private int _needsEditCount;
    private int _unreadCount;
    private bool _isNavCollapsed;

    public MainViewModel(AppServiceContainer services)
    {
        _services = services;
        Thumbnails = new ThumbnailLoader(services.Settings.ThumbnailCacheBudgetMb);

        // 同梱の辞書などは起動中に増えも減りもしないので、起動したときに1回だけ確かめる（BundledAssets）
        var missingAssets = services.FindMissingAssets();
        _hasMissingAssets = missingAssets.Count > 0;
        if (_hasMissingAssets)
        {
            Chmonos.Core.Diagnostics.AppLog.Warn("同梱のファイル", $"assets に見つからない：{string.Join("、", missingAssets)}");
        }

        // カードの大きさとリストの行の高さ（一覧の右下のスライダー）。検索画面が列を割る前に決めておく
        ItemViewSize.Initialize(services);

        // 表示の大きさ。主の窓はこの後に作られ、作るときに倍率を読む（App.xaml の AppZoomTransform）
        AppZoom.Initialize(services);

        // 前のバックアップの書きかけが残ったときの帯
        WatchLeftBackupWriting();

        // 1行の見出しの大きさ。帯は開くときに資源を読む（App.xaml の CompactHeaderHeight）
        Controls.CompactHeader.Apply(services.Settings.CompactHeaderPercent);

        // 検索画面は使い捨てにせず1つだけ持ち回る。
        // 商品ページから戻った時に、絞り込み条件やスクロール位置を保つため。
        // 通信の様子はアプリに1つ。常設の行も取り込み画面も、ここを見る
        BoothActivity = new BoothActivityViewModel(services.Client, System.Windows.Threading.Dispatcher.CurrentDispatcher);

        // 開いている画面をソフトへ知らせる係（screenChanged）。画面の差し替えは CurrentViewModel が伝え、画面の中の変化は係が聞く
        _pluginScreen = new Services.PluginScreenTracker(
            services.PluginEvents, System.Windows.Threading.Dispatcher.CurrentDispatcher, services.PluginScreenTime);

        // Unity へ送っている間は、**どの画面でも**下の帯に進み具合と「中止」を出す（ユーザ判断 2026-09-20）。
        // 前は始めた画面にしか「中止」が無く、別の画面へ移ると止める手立てが無くなっていた
        Services.UnityImportQueue.RunningChanged += running => RunOnUiThread(() => IsSendingToUnity = running);
        Services.UnityImportQueue.ProgressChanged += text => RunOnUiThread(() => UnitySendText = text);

        // 一時展開の間も同じ場所に進み具合と「中止」を出す（MainViewModel.Unpacking.cs）。知らせは画面のスレッドで届く
        ItemFileActions.UnpackingChanged += RefreshUnpacking;

        Search = new SearchViewModel(services, Thumbnails);
        Search.AttachMain(this);

        // 裏の取得が画像を置いたら、開いている画面へ知らせる。知らせないと起動し直すまで空のままだった。
        // 検索画面は持ち回るので常に、商品ページはそれが今の画面のときだけ。編集画面の上の帯も同じ
        // （確定の直後に移ると帯の札は絵の無いまま作られ、知らせないと空のままだった。2026-09-28 の総チェック）。
        // ここ（アプリと同じ寿命）で1回だけ繋ぐので、画面ごとに外し忘れて残ることが無い。
        // フォルダビュー・改変の画面（組み込んだ商品ページ）とショップ（カード）は、画面の側の受け口へ配る（洗い出し 6）
        services.Images.ItemImagesSaved += itemId => RunOnUiThread(() =>
        {
            Search.NoteItemImagesSaved(itemId);
            CurrentItemPage?.NoteImagesSaved(itemId);
            (CurrentViewModel as EditViewModel)?.NoteImagesSaved(itemId);
            (CurrentViewModel as IItemImagesListener)?.NoteItemImagesSaved(itemId);
        });

        // 未確定から登録した後の対応アバターの判定が終わった。検索の写しは黙って読み直し（カードの「対応 n体」・条件）、
        // 開いている商品ページは「表示する」を出す（勝手に入れ替えると欄が伸びて下が急にずれる。ユーザ判断 2026-10-06）
        services.Commands.AvatarsDetectedAfterRegistration += () => RunOnUiThread(NoteAvatarsDetectedAfterRegistration);

        // 前回の履歴をスロットに出す。検索画面は使い回すので1回読めばよい
        Search.RestoreHistory();
        Search.RestoreSavedSearches();
        Import = new ImportViewModel(services, this);

        // 初回の読み込みは非同期に走るので、件数が確定したタイミングで表示を更新する。
        Search.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(SearchViewModel.TotalCount)
                or nameof(SearchViewModel.ShopCount)
                or nameof(SearchViewModel.NeedsEditCount))
            {
                OnPropertyChanged(nameof(LibrarySummary));
                NeedsEditCount = Search.NeedsEditCount;
            }
        };

        // 書きかけが増えたり消えたりすると「未:」の数も変わる（未から編へ移るので）
        Drafts.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(NeedsEditBadgeCount));
            NoteDraftsChanged();
        };

        // ナビは**今いる画面を押しても何もしない**（2026-09-20）。
        // 検索と取り込み以外は押すたびに画面を作り直すので、履歴に積むかどうかの判定（同じ参照か）を
        // 必ずすり抜け、同じ画面が2つ積まれていた。抜けるのに戻るを2回押す羽目になり、
        // そのたびに読み込みも走る
        ShowSearchCommand = new RelayCommand(Unless<SearchViewModel>(ShowSearch));
        ShowImportCommand = new RelayCommand(Unless<ImportViewModel>(ShowImport));
        ShowEditCommand = new RelayCommand(() => ShowEditAsync().Forget());
        ShowResolveCommand = new RelayCommand(Unless<ResolveViewModel>(ShowResolve));
        // 保管した通知を見ているときにナビの「通知」を押したら、今の通知を開く（同じ通知の画面でも見方が違う）
        ShowInboxCommand = new RelayCommand(() =>
        {
            if (CurrentViewModel is not InboxViewModel { IsArchiveMode: false })
            {
                ShowInbox();
            }
        });
        ShowShopsCommand = new RelayCommand(Unless<ShopsViewModel>(ShowShops));
        ShowStatsCommand = new RelayCommand(Unless<StatsViewModel>(ShowStats));
        ShowAvatarsCommand = new RelayCommand(Unless<AvatarsViewModel>(ShowAvatars));
        ShowModificationsCommand = new RelayCommand(Unless<ModificationHubViewModel>(() => ShowModifications()));
        ShowFoldersCommand = new RelayCommand(Unless<FolderViewModel>(() => ShowFolders()));
        ShowSettingsCommand = new RelayCommand(Unless<SettingsViewModel>(ShowSettings));
        ShowTagManageCommand = new RelayCommand(Unless<TagManageViewModel>(ShowTagManage));
        ShowAttributeManageCommand = new RelayCommand(Unless<AttributeManageViewModel>(ShowAttributeManage));
        ShowHiddenCommand = new RelayCommand(Unless<HiddenViewModel>(ShowHidden));
        ToggleNavCommand = new RelayCommand(ToggleNav);
        ApplyPendingCommand = new RelayCommand(() => ReloadLibraryAsync().Forget());

        _isNavCollapsed = services.UiState.NavCollapsed;

        RefreshCounts();
        NoteInterruptedImportChanged();
        ShowStartScreen();
        ListenToStartupWork();
        ListenToRegistrations();
        ListenToApiWrites();

        // 使っている商品の見張り（docs/spec/used-updates.md）。検索の写しを読み終えるたびに調べ直す
        UsedItems = new UsedItemsWatch(_services, () => Search.SnapshotItems());
        Search.ItemsLoaded += (_, _) => UsedItems.RequestAsync().Forget();
        // 特定のアバター向けの更新は、そのアバターで使っている所だけ数える（ユーザ判断 2026-11-09）
        Search.IsUsedItem = item => UsedItems.Current.Of(item, _services.Store.Avatars.Load()).IsUsed;
        UsedItems.Changed += (_, _) => RunOnUiThread(Search.NoteUsedItemsChanged);

        // 取り外し中の帯の確かめが終わったら、開いているショップのカードにも付け直す（先に開いた時・つなぎ直した時）
        Search.DetachedApplied += (_, _) => (CurrentViewModel as ShopViewModel)?.ApplyDetached();

        // 改変を書いたら改変の数だけ数え直す（錠の中から来るので、裏へ回す。プロジェクトは調べ直さない）
        _services.Store.Modifications.Written += () => Task.Run(() => UsedItems.NoteModificationsChangedAsync()).Forget();

        // 起動したときの作業はプロセスで1回だけ。画面の無い起動の後に窓を開いたときは済んでいるので、起動時だけの自動の取り込みもしない
        var launched = _services.Startup.Start();
        StartWatchScan(launched);

        // 開いている間の監視（plan 49）。設定が入のときだけ張り、設定の変化に合わせて張る・止める
        StartLiveWatch();
    }

    /// <summary>
    /// 起動したときにどの画面を出すか。
    ///
    /// 商品が1件もないうちは検索画面に意味がない。空の一覧の横で
    /// 「まだ登録されていません」が3つ並ぶだけで、次に何をすればよいかも出てこない。
    /// 何もない人には入口を1つに絞る。
    ///
    /// 取り込みは走ったが1件も確定しなかった場合は、作業は未確定側に溜まっているので
    /// そちらへ送る（また取り込み画面に出しても、同じことをもう一度やらせるだけ）。
    ///
    /// 件数はファイルの数え上げだけで分かるので、検索の読み込みを待たない。
    /// </summary>
    private void ShowStartScreen()
    {
        if (_services.Store.Items.EnumerateItemIds().Count > 0)
        {
            ShowSearch();
            return;
        }

        // ナビの件数は裏で数える（RefreshCounts）ので、まだ入っていない。ここでは記録を直に見る（商品が0件のときだけ）。
        // 知りたいのは在るかだけなので、頭だけ読む（画面のスレッド。丸ごと読むと未確定が数万件あるとき起動が数百ms 止まる）
        if (Core.Storage.JsonStore.ArrayHasItems(_services.Store.Unresolved.Path))
        {
            ShowResolve();
            return;
        }

        ShowImport();
    }

    /// <summary>
    /// ナビを畳んでアイコンだけにするか。
    /// 完全に消さないのは、どこにいるかと残作業の件数が見えなくなるため。
    /// </summary>
    public bool IsNavCollapsed
    {
        get => _isNavCollapsed;
        private set
        {
            if (SetField(ref _isNavCollapsed, value))
            {
                NavPane.IsCollapsed = value;
            }
        }
    }

    private PaneColumn? _navPane;

    /// <summary>
    /// ナビの列。開いたときの幅はドラッグで変えられる（ユーザ判断 2026-09-14）。
    /// 畳んだときの幅（56）は、アイコン16pxに左右の余白を足した値で変えない。
    /// </summary>
    public PaneColumn NavPane => _navPane ??= new PaneColumn(_services.PaneWidths, "nav", collapsedWidth: 56, followsResetAll: true)
    {
        IsCollapsed = IsNavCollapsed,
    };

    public RelayCommand ToggleNavCommand { get; }

    private RelayCommand? _goBack;
    private RelayCommand? _goForward;

    /// <summary>左上の戻る・進む（ユーザ指示 2026-09-20・M7）。キーとマウスのボタンと同じ道を通す。</summary>
    public RelayCommand GoBackCommand => _goBack ??= new RelayCommand(() => GoBack(), () => CanGoBack);

    public RelayCommand GoForwardCommand => _goForward ??= new RelayCommand(() => GoForward(), () => CanGoForward);

    private void ToggleNav()
    {
        IsNavCollapsed = !IsNavCollapsed;
        var collapsed = IsNavCollapsed;
        SaveUiStateAsync(state => state with { NavCollapsed = collapsed }).Forget();
    }

    /// <summary>
    /// 画面が覚えている状態（ナビの畳み方・ウィンドウの位置）を書き戻す。
    /// 設定とは別のファイル（ui-state.json・技術的負債 3-2）。書き込みは UiCommand.ChangeUiState で、変え方だけを渡す。
    /// </summary>
    public Task SaveUiStateAsync(Func<Core.Models.UiState, Core.Models.UiState> update)
        => _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.ChangeUiState(update));

    public ThumbnailLoader Thumbnails { get; }

    /// <summary>今BOOTHに対して何をしているか。全画面で同じものを見る。</summary>
    public BoothActivityViewModel BoothActivity { get; }

    private bool _isSendingToUnity;
    private string _unitySendText = string.Empty;

    /// <summary>Unity へ送っている最中か（送信は1本ずつなので、アプリに1つ）。</summary>
    public bool IsSendingToUnity
    {
        get => _isSendingToUnity;
        private set => SetField(ref _isSendingToUnity, value);
    }

    /// <summary>送っている最中の1行（始めた画面の1行と同じ文）。</summary>
    public string UnitySendText
    {
        get => _unitySendText;
        private set => SetField(ref _unitySendText, value);
    }

    /// <summary>送るのをやめる。どの画面からでも同じ物が止まる。</summary>
    public RelayCommand StopUnityCommand => _stopUnity ??= new RelayCommand(Services.UnityImportQueue.Stop);

    private RelayCommand? _stopUnity;

    // ---- 長い作業（対応アバターの検出・未確定の候補を検索・保存先の移動・バックアップの書き出しと戻す）----

    private LongJobLease? _longJob;
    private string _longJobText = string.Empty;
    private string _longJobNote = string.Empty;
    private int _longJobDone;
    private int _longJobTotal;
    private RelayCommand? _stopLongJob;

    /// <summary>
    /// 分単位で掛かる作業が走っている最中か（ユーザ判断 2026-09-21・C1/C2）。
    ///
    /// **始めた画面にしか止める手立てが無いと、画面を移った時点で止められなくなる。**
    /// Unity へ送るときの帯と同じ形で、どの画面でも進み具合と「中止」を出す。
    ///
    /// **帯は1本しか持てない**（ユーザ判断 2026-10-01）。前は検出の最中に書き出しや候補の検索を始められ、
    /// 後から始めた方が帯と「中止」の宛先を上書きし、先に終わった方が帯ごと消していた（走っている作業が見えず、止められなくなる）。
    /// 走っている間はほかの長い作業を始める口をすべて押せなくし、理由に <see cref="LongJobBlockedNote"/> を出す
    /// </summary>
    public bool IsLongJobRunning => _longJob is not null;

    /// <summary>進み具合の1行（始めた画面に出るものと同じ文）。</summary>
    public string LongJobText
    {
        get => _longJobText;
        private set => SetField(ref _longJobText, value);
    }

    /// <summary>件数が分かっているか。分かるまで（数え始めの間）は、長さの無い流れる棒で出す（一時展開の帯と同じ）。</summary>
    public bool HasLongJobProgress => _longJobTotal > 0;

    /// <summary>進み具合の割合（0〜1）。件数が分かるまでは 0。</summary>
    public double LongJobProgress => _longJobTotal > 0
        ? Math.Clamp((double)_longJobDone / _longJobTotal, 0, 1)
        : 0;

    /// <summary>この間できなくなる作業。**黙って押せなくしない**（ユーザ指示 2026-09-21・C1）。</summary>
    public string LongJobNote
    {
        get => _longJobNote;
        private set => SetField(ref _longJobNote, value);
    }

    /// <summary>
    /// 帯に「中止」を出すか。止める口を預けた作業だけ出す。
    /// バックアップから戻すも止められる（止めた・失敗したときは Core が展開した物を消すので、戻す先は空に戻る。2026-10-02）。
    /// </summary>
    public bool CanStopLongJob => _longJob?.Stop is not null;

    /// <summary>
    /// ほかの長い作業を始める口が押せない理由（走っていなければ空）。どの画面の口も同じ文にする。
    /// 止められる作業なら止める道を、止める口の無い作業なら終わった後に起きることを言う。
    /// </summary>
    public string LongJobBlockedNote => _longJob switch
    {
        null => string.Empty,
        { Stop: null } job => $"{job.Doing}。終わったら開き直します。",
        { } job => $"{job.Doing}。終わるか、下のバーで中止してからお試しください。",
    };

    public RelayCommand StopLongJobCommand => _stopLongJob ??= new RelayCommand(
        () => _longJob?.Stop?.Cancel(),
        () => CanStopLongJob);

    /// <summary>
    /// 長い作業を始める。止める口を預かり、帯を出す。**ほかの長い作業が走っていれば始めずに null を返す**
    /// （押す口は押せなくしてあるが、押してから始めるまでに窓を挟む物があり、その間に別の作業が始まり得る）。
    /// 返した物を Dispose すると帯を畳む。始めた本人の分だけを畳む（後から来た物が先の作業の帯を消さない）。
    /// </summary>
    /// <param name="doing">何をしているか（「対応アバターを検出しています」）。ほかの口の押せない理由に使う。</param>
    /// <param name="note">この間できなくなること（帯に出す）。</param>
    /// <param name="stop">止める口。null なら帯に「中止」を出さない。</param>
    /// <param name="stopHint">「中止」の吹き出し。止めたときに何が残るかは作業ごとに違うので、作業の側が言う。</param>
    public IDisposable? BeginLongJob(string doing, string note, CancellationTokenSource? stop, string stopHint = DefaultStopHint)
    {
        if (_longJob is not null)
        {
            return null;
        }

        _longJob = new LongJobLease(this, doing, stop);
        LongJobStopHint = stopHint;
        LongJobNote = note;
        LongJobText = string.Empty;
        SetLongJobCounts(0, 0);
        RaiseLongJob();
        return _longJob;
    }

    /// <summary>進み具合を帯へ流す（始めた画面の表示とは別に、どの画面でも見えるように）。</summary>
    /// <param name="text">進み具合の1行。</param>
    /// <param name="done">済んだ件数。</param>
    /// <param name="total">全体の件数。0 なら分かっていない（棒は流れる）。</param>
    public void ReportLongJob(string text, int done = 0, int total = 0)
    {
        // 畳んだ後に裏から遅れて届いた分で、終わった作業の棒が帯に残らないようにする
        if (_longJob is null)
        {
            return;
        }

        SetLongJobCounts(done, total);
        LongJobText = text;
    }

    private void SetLongJobCounts(int done, int total)
    {
        _longJobDone = done;
        _longJobTotal = total;
        OnPropertyChanged(nameof(HasLongJobProgress));
        OnPropertyChanged(nameof(LongJobProgress));
    }

    private void EndLongJob(LongJobLease job)
    {
        if (!ReferenceEquals(_longJob, job))
        {
            return;
        }

        _longJob = null;
        LongJobText = string.Empty;
        LongJobNote = string.Empty;
        SetLongJobCounts(0, 0);
        RaiseLongJob();
    }

    private const string DefaultStopHint = "この作業をやめます。";

    /// <summary>
    /// 「中止」の吹き出し（ユーザ判断 2026-10-02「A」）。前はどの作業も「そこまでに書き込んだ分はそのまま残ります」で、
    /// 止めると書いた物を消す書き出し・戻すと食い違っていた。
    /// </summary>
    public string LongJobStopHint
    {
        get => _longJobStopHint;
        private set => SetField(ref _longJobStopHint, value);
    }

    private string _longJobStopHint = DefaultStopHint;

    private void RaiseLongJob()
    {
        OnPropertyChanged(nameof(IsLongJobRunning));
        OnPropertyChanged(nameof(CanStopLongJob));
        OnPropertyChanged(nameof(LongJobBlockedNote));
        RelayCommand.RaiseCanExecuteChanged();
    }

    /// <summary>走っている長い作業1本。Dispose で帯を畳む（2回呼んでも、後から始めた別の作業の帯は消さない）。</summary>
    private sealed class LongJobLease(MainViewModel owner, string doing, CancellationTokenSource? stop) : IDisposable
    {
        public string Doing { get; } = doing;

        public CancellationTokenSource? Stop { get; } = stop;

        public void Dispose() => owner.EndLongJob(this);
    }

    public SearchViewModel Search { get; }

    /// <summary>商品を使っている改変と Unity のプロジェクト（使っている商品の更新の促し）。</summary>
    public UsedItemsWatch UsedItems { get; }

    public ImportViewModel Import { get; }

    public RelayCommand ShowSearchCommand { get; }

    public RelayCommand ShowImportCommand { get; }

    public RelayCommand ShowEditCommand { get; }

    public RelayCommand ShowResolveCommand { get; }

    public bool IsResolveActive => CurrentViewModel is ResolveViewModel;

    public RelayCommand ShowInboxCommand { get; }

    public bool IsInboxActive => CurrentViewModel is InboxViewModel;

    public RelayCommand ShowShopsCommand { get; }

    public bool IsShopsActive => CurrentViewModel is ShopsViewModel or ShopViewModel;

    /// <summary>その画面に**いなければ**開く（ナビの二度押しで同じ画面を積み直さない）。</summary>
    private Action Unless<T>(Action show) => () =>
    {
        if (CurrentViewModel is not T)
        {
            show();
        }
    };

    public RelayCommand ShowFoldersCommand { get; }

    public bool IsFoldersActive => CurrentViewModel is FolderViewModel;

    /// <summary>
    /// フォルダビュー（ユーザ仕様 2026-09-13）。記録は他の画面でも変わるので、開くたびに作る。
    /// 行の控えを渡すと、その行を選んで開く（戻るで戻ったとき）。
    /// </summary>
    public void ShowFolders(FolderRowRef? select = null)
        => CurrentViewModel = new FolderViewModel(_services, this, Thumbnails, select);

    /// <summary>このフォルダの下にファイルを持つ商品だけで検索する（フォルダビューからの導線）。</summary>
    public void ShowItemsInFolder(string path)
    {
        Search.ShowOnlyFolder(path);
        ShowSearch();
    }

    /// <summary>
    /// ショップ一覧。検索と違って持ち回さないのは、集計が取り込みや編集で変わるため。
    /// 開き直した時点で数え直すが、**全商品のJSONは読み直さない**——検索画面が起動時に読んだ写しから数える
    /// （ユーザ指示 2026-09-12：開くのが遅い）。写しが新しくなる時機は検索画面と同じ。
    /// </summary>
    public void ShowShops() => CurrentViewModel = new ShopsViewModel(_services, this, Thumbnails);

    public void ShowShop(Core.Services.ShopSummary shop)
        => CurrentViewModel = new ShopViewModel(shop, _services, this, Thumbnails);

    /// <summary>サブドメインからショップ画面を開く。商品ページの作者名からの経路。</summary>
    public async Task ShowShopAsync(string subdomain)
    {
        // ショップ一覧と同じく、全商品のJSONは読み直さずに写しから数える
        var items = Search.SnapshotItems();
        var shops = await Task.Run(() => _services.Shops.Summarize(items));
        var shop = shops.FirstOrDefault(entry =>
            string.Equals(entry.Subdomain, subdomain, StringComparison.OrdinalIgnoreCase));

        if (shop is not null)
        {
            ShowShop(shop);
        }
    }

    public RelayCommand ShowStatsCommand { get; }

    public bool IsStatsActive => CurrentViewModel is StatsViewModel;

    /// <summary>
    /// 統計。集計は取り込み・編集のたびに変わるので、開き直した時点で数え直す
    /// （ショップ一覧と同じ扱い）。
    /// </summary>
    public void ShowStats() => CurrentViewModel = new StatsViewModel(_services, this);

    public RelayCommand ShowAvatarsCommand { get; }

    public bool IsAvatarsActive => CurrentViewModel is AvatarsViewModel;

    /// <summary>アバターの管理。検出や編集で中身が変わるので、開き直した時点で読み直す。</summary>
    public void ShowAvatars() => CurrentViewModel = new AvatarsViewModel(_services, this);

    /// <summary>
    /// このアバターを選んだ状態でアバター画面を開く（U13）。商品ページの対応アバターの札から、
    /// 手元に持っていないアバターのときに使う（持っていればその商品ページへ行く）。外の BOOTH へは飛ばさない。
    /// </summary>
    public void ShowAvatar(string itemId) => CurrentViewModel = new AvatarsViewModel(_services, this, itemId);

    /// <summary>
    /// アバターの札から開く。手元に持っていればその商品ページ（戻ると元の画面へ）、持っていなければアバター画面でそのアバターを選んだ状態。
    /// 商品ページの対応アバターの札・「プラグインの情報」の札・改変とショップの画面の同じ札で共有する
    /// </summary>
    public async Task OpenAvatarPageAsync(string avatarItemId)
    {
        var avatar = await _services.Store.Items.LoadAsync(avatarItemId);
        if (avatar is null)
        {
            ShowAvatar(avatarItemId);
            return;
        }

        ShowItem(avatar);
    }

    /// <summary>戻る・進むで、アバターの画面を見ていた状態（選んでいたアバターと、素体の詳細を見ていた素体）で開く。</summary>
    public void ShowAvatarAt(string? itemId, string? baseName) => CurrentViewModel = new AvatarsViewModel(_services, this, itemId, baseName);

    public RelayCommand ShowModificationsCommand { get; }

    public bool IsModificationsActive => CurrentViewModel is ModificationHubViewModel;

    /// <summary>
    /// 改変の画面（Unityプロジェクト・アバター・改変の3つの見方）。記録は他の画面でも変わるので、開くたびに読み直す。
    /// 見方と右側に出していたものを渡すと、その状態で開く（戻るで戻ったとき）。
    /// </summary>
    public void ShowModifications(ModificationHubLevel? level = null, ModificationHubSelection? selection = null)
        => CurrentViewModel = new ModificationHubViewModel(_services, this, Thumbnails, level, selection);

    public RelayCommand ShowSettingsCommand { get; }

    public bool IsSettingsActive => CurrentViewModel is SettingsViewModel;

    /// <summary>設定。保存先の使用量を数え直すので、開くたびに作る。</summary>
    public void ShowSettings() => CurrentViewModel = new SettingsViewModel(_services, this);

    /// <summary>
    /// 設定を、指したカテゴリを選んで開く（ほかの画面の「設定」の文字から。ユーザ判断 2026-12-11 の左にカテゴリの形で、
    /// 開いた先に目当ての項目が無いと、どのカテゴリかを探し直すことになる）。選んだカテゴリは左の一覧で選んだのと同じく覚える
    /// </summary>
    public void ShowSettingsAt(string category)
    {
        SettingsViewModel.Remember(category);
        if (CurrentViewModel is SettingsViewModel settings)
        {
            settings.SelectedCategory = category;
            return;
        }

        ShowSettings();
    }

    public RelayCommand ShowTagManageCommand { get; }

    public bool IsTagManageActive => CurrentViewModel is TagManageViewModel;

    /// <summary>
    /// 検索画面の事実（未読の更新の表・アバターの登録簿）が変わった（点検27）。タグの管理・属性の管理の検索欄は同じ事実を借りて
    /// <c>has:update</c>・<c>avatar:</c> を照らすので、開いていれば絞り直してもらう。開いていなければ、次に開いたときに作り直される
    /// </summary>
    internal void NoteSearchFactsChanged()
    {
        switch (CurrentViewModel)
        {
            case TagManageViewModel tags:
                tags.RefilterForSearchFacts();
                break;
            case AttributeManageViewModel attributes:
                attributes.RefilterForSearchFacts();
                break;
        }
    }

    /// <summary>タグの管理を開く。マスタは画面の外からも書き換わるので、毎回読み直す。</summary>
    public void ShowTagManage() => CurrentViewModel = new TagManageViewModel(_services, this);

    public RelayCommand ShowAttributeManageCommand { get; }

    public bool IsAttributeManageActive => CurrentViewModel is AttributeManageViewModel;

    public void ShowAttributeManage() => CurrentViewModel = new AttributeManageViewModel(_services, this);

    /// <summary>隠したもの（ユーザ判断 2026-12-11：設定から外し、管理の並びに独立した画面として置く）。</summary>
    public RelayCommand ShowHiddenCommand { get; }

    public bool IsHiddenActive => CurrentViewModel is HiddenViewModel;

    public void ShowHidden() => CurrentViewModel = new HiddenViewModel(_services, this);

    /// <summary>要確認の未読件数。「新しく起きたこと」なので、0のときはバッジ自体を出さない。</summary>
    public int UnreadCount
    {
        get => _unreadCount;
        private set
        {
            if (SetField(ref _unreadCount, value))
            {
                OnPropertyChanged(nameof(HasUnread));
            }
        }
    }

    public bool HasUnread => UnreadCount > 0;

    public void ShowInbox() => CurrentViewModel = new InboxViewModel(_services, this);

    /// <summary>保管した通知の見方で通知の画面を開く（いちばん新しい月）。履歴に積むので、戻るで今の通知へ戻る。</summary>
    public void ShowInboxArchive() => CurrentViewModel = new InboxViewModel(_services, this, archive: new ArchiveOpening());

    /// <summary>要確認を開き、その商品の「商品の更新」の知らせまで送る（ショップの「更新あり」から）。</summary>
    public void ShowInboxFor(string itemId) => CurrentViewModel = new InboxViewModel(_services, this, itemId);

    /// <summary>件数だけを数え直す。画面側から既読にしたときなどに呼ぶ（待ちの控えは画面のスレッドで触るので運ぶ）。</summary>
    public void RefreshBadges() => RunOnUiThread(RefreshCounts);

    /// <summary>
    /// 未確定画面を開く。毎回作り直すのは、取り込みや除外で中身が変わるため。
    /// 開き直した時点の unresolved.json をそのまま読む。
    /// </summary>
    public void ShowResolve() => CurrentViewModel = new ResolveViewModel(_services, this);

    /// <summary>
    /// ウィンドウが手前に戻ったときに呼ばれる。
    ///
    /// アプリの外で変わったものを読み直す口。いまはUnityが開いているかだけ。
    /// 常時見張るのは無駄なので、人が戻ってきた瞬間に合わせる。
    /// </summary>
    /// <summary>
    /// いま開いている商品の操作の持ち主。商品ページならその画面、編集画面なら今の商品の分
    /// （ユーザ判断：画像の追加などの編集は両方で同等にする。落とす・貼る・画像が届いた知らせもこれに向ける）。
    /// フォルダ・改変の画面の右の欄に組み込んだ商品ページも含める（ユーザ判断 2026-11-19・open.md 95 行：
    /// 組み込んだページでも、落とした・貼った画像を商品の画像として受ける。前は既定の規則に回っていた）
    /// </summary>
    public ItemViewModel? CurrentItemPage
        => CurrentViewModel as ItemViewModel
            ?? (CurrentViewModel as EditViewModel)?.ItemPage
            ?? (CurrentViewModel as IEmbeddedItemPageHost)?.EmbeddedItemPage;

    /// <summary>
    /// 未確定から登録した後の対応アバターの判定が終わった（UIスレッド）。検索の写しは黙って読み直し、開いている商品ページ
    /// （フォルダビュー・改変の画面に組み込んだ物も）には「表示する」を出させる（ユーザ判断 2026-10-06）
    /// </summary>
    internal void NoteAvatarsDetectedAfterRegistration()
    {
        ReloadLibraryAsync().Forget();
        if ((CurrentItemPage ?? (CurrentViewModel as IEmbeddedItemPageHost)?.EmbeddedItemPage) is { } page)
        {
            page.NoteAvatarsDetectedAsync().Forget();
        }
    }

    /// <summary>
    /// いま出している改変の詳細（単独の画面でも、改変の画面に組み込んだ物でも）。
    /// 落とした物の行き先を決めるのに要る（B5）。
    /// </summary>
    public ModificationViewModel? CurrentModification
        => CurrentViewModel as ModificationViewModel
            ?? (CurrentViewModel as ModificationHubViewModel)?.Detail as ModificationViewModel;

    /// <summary>
    /// ドライブの抜き差しが落ち着いた（<c>DriveChangeWatcher</c>）。カードの帯「取り外し中」を付け直す。
    /// 確かめはドライブの根だけを裏で見る（ファイルは走査しない）。
    /// </summary>
    public void NoteDrivesChanged() => Search.RefreshDetached(refreshRemap: true);

    public void NoteWindowActivated()
    {
        (CurrentViewModel as ItemViewModel)?.NoteUnityChanged();

        // 改変の画面は「読み直す」のボタンを持たない代わりに、戻ってくるたびに読み直す
        // （Unity を開いて戻る・Hub や VCC でプロジェクトを作って戻る・外で記録を直して戻る）
        (CurrentViewModel as ModificationHubViewModel)?.NoteWindowActivated();

        // フォルダビューも同じ。取り込みや未確定の片付けを別の画面でした後に、木を読み直す
        (CurrentViewModel as FolderViewModel)?.NoteWindowActivated();

        // 取り込み画面は、外で監視フォルダにファイルを置いて戻ってきた分を数え直す（ユーザ 2026-11-06）
        (CurrentViewModel as ImportViewModel)?.NoteWindowActivated();

        // 開いたまま日をまたいだら、「最近」の今日・何日を数え直す
        (CurrentViewModel as SearchViewModel)?.NoteMaybeNewDay();

        // Unity を開いて・閉じて戻ったら、「今開いているプロジェクト」を見直す
        (CurrentViewModel as SearchViewModel)?.NoteOpenProjectsMaybeChanged();

        // Unity で入れて戻ったら、使っている商品の促しを見直す（開いているプロジェクトだけ調べ直す）
        UsedItems.RequestAsync().Forget();
    }

    public object? CurrentViewModel
    {
        get => _currentViewModel;
        private set
        {
            // 離れる画面を履歴に積む（U23）。戻るで来たときと、同じ商品を開き直すときは積まない
            var navigation = _nextNavigation;
            _nextNavigation = Navigation.Push;
            SettlePendingBack(navigation, value);
            if (navigation is Navigation.Push or Navigation.Forward
                && _currentViewModel is not null && !ReferenceEquals(_currentViewModel, value))
            {
                Remember(_currentViewModel);
            }

            // 商品ページを離れるたびに、商品ごとの流した位置を控える（サブ画面から開くときに戻す。ShowItemFromSubWindow）。
            // 履歴の控えとは別：履歴は1件ごとで、同じ商品でも開いた回ごとに違う位置を持つ
            if (_currentViewModel is ItemViewModel { IsEmbedded: false } leavingItem && !ReferenceEquals(leavingItem, value))
            {
                _itemScrollById[leavingItem.Item.Id] = leavingItem.CaptureScrollOffset();
            }

            // 新しい画面へ移ったら「進む」は捨てる（ブラウザと同じ。枝分かれした先は決まらない）
            if (navigation == Navigation.Push && !ReferenceEquals(_currentViewModel, value))
            {
                ClearForward();
            }

            // 取り込み元・監視を外した知らせは、外したその画面でだけ戻せるようにする。画面を移った後に戻すと、
            // 開き直した画面の一覧は読み直されず、戻ったのに一覧に出ない（点検 2026-09-28）
            if (!ReferenceEquals(_currentViewModel, value))
            {
                DismissFolderRemovedCommand.Execute(null);
            }

            // 編集画面を離れるときは、今の商品の入力を書きかけとして控える（別の画面へ移っても消さない・ユーザ判断）
            var leftEditWithDraft = false;
            if (_currentViewModel is EditViewModel leavingEdit && !ReferenceEquals(leavingEdit, value))
            {
                leavingEdit.CaptureDraft();
                leftEditWithDraft = leavingEdit.KeptDraftHere;
            }

            if (!ReferenceEquals(_currentViewModel, value))
            {
                NoteScreenChangeForDrafts(leftEditWithDraft, value);
            }

            // 離れるときは、待っている自動保存を今書く（I10：打ち終えてすぐ移ると 0.8 秒の待ちごと捨てられていた）。
            // 窓は開いたままなので、ここでは待たない
            if (_currentViewModel is IPendingWrites leavingScreen && !ReferenceEquals(leavingScreen, value))
            {
                leavingScreen.FlushPendingWritesAsync().Forget();
            }

            // 止める物・外す購読は、離れる画面自身に任せる（ここに手書きで並べると書き忘れる）
            if (_currentViewModel is ILeavingScreen leaving && !ReferenceEquals(leaving, value))
            {
                leaving.OnLeaving();
            }

            // 一覧を離れたら「押すと反映」は役目を終える。
            // 守っていたのは「読んでいる最中に足元を動かさない」ことだけなので、
            // 離れた時点で黙って最新にしてよい
            if (HasPendingItems && !ReferenceEquals(_currentViewModel, value))
            {
                ReloadLibraryAsync().Forget();
            }

            // カードの大きさ・行の高さは画面ごとに覚える（ユーザ指示 2026-11-18）。新しい画面が組まれる前に当て、
            // 前の画面の大きさで1回組んでから組み直す無駄とちらつきを避ける
            if (!ReferenceEquals(_currentViewModel, value))
            {
                ItemViewSize.Current.UseScreen(value);
            }

            if (SetField(ref _currentViewModel, value))
            {
                // 画面を移るのは手が止まる所。前の画面が作ったものをここで返させる（#71）。
                // 編集画面で30件送った後、何もしなければ440MBを握ったままだった
                Services.MemoryTrim.Request();

                (value as SearchViewModel)?.NoteShown();

                // 購読しているソフトへ「開いている画面」（ここが画面を移る唯一の所なので、画面ごとに書かない）
                _pluginScreen.NoteScreen(value);

                OnPropertyChanged(nameof(IsSearchActive));
                OnPropertyChanged(nameof(IsImportActive));
                OnPropertyChanged(nameof(IsEditActive));
                OnPropertyChanged(nameof(IsResolveActive));
                OnPropertyChanged(nameof(IsInboxActive));
                OnPropertyChanged(nameof(IsShopsActive));
                OnPropertyChanged(nameof(IsFoldersActive));
                OnPropertyChanged(nameof(IsStatsActive));
                OnPropertyChanged(nameof(IsAvatarsActive));
                OnPropertyChanged(nameof(IsModificationsActive));
                OnPropertyChanged(nameof(IsSettingsActive));
                OnPropertyChanged(nameof(IsTagManageActive));
                OnPropertyChanged(nameof(IsAttributeManageActive));
                OnPropertyChanged(nameof(IsHiddenActive));
                OnPropertyChanged(nameof(CanGoBack));
                OnPropertyChanged(nameof(BackButtonText));
                OnPropertyChanged(nameof(CanGoForward));
                OnPropertyChanged(nameof(BackTip));
                OnPropertyChanged(nameof(ForwardTip));
            }
        }
    }

    /// <summary>
    /// 編集画面を開く。前回の続きが残っていればそこから、無ければuserTag未設定のitemを積む。
    /// 検索から複数選んで入る経路は <paramref name="itemIds"/> で指定する。
    /// </summary>
    public async Task ShowEditAsync(IReadOnlyList<string>? itemIds = null)
    {
        // 取り込みの③がまだの商品は編集に出さない（U8・U10）。検索の複数選択から
        // 取り込み中の商品が混ざって来ることがあるので、入口で外す
        if (itemIds is not null)
        {
            var allowed = itemIds.Where(id => !IsAwaitingDetection(id)).ToList();
            if (allowed.Count == 0)
            {
                Services.Notice.Show(
                    "選んだ商品は取り込みの途中です。対応アバターの検出が終わると編集できます。",
                    "まだ編集できません",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Information);
                return;
            }

            itemIds = allowed;
        }

        var edit = new EditViewModel(_services, this, Thumbnails);
        CurrentViewModel = edit;

        if (itemIds is null)
        {
            await edit.ResumeAsync();
        }
        else
        {
            await edit.StartAsync(itemIds);
        }
    }

    /// <summary>
    /// 編集の書きかけ（アプリに1つ）。未編集の順番と指定して入った順番で共有する。
    /// </summary>
    public EditDraftStore Drafts { get; } = new();

    /// <summary>
    /// 保存先を運び終えて開き直す途中か（ユーザ判断 2026-09-23）。
    /// 閉じるときの書き出し（窓の位置・メモ）は**古い保存先**へ行く。引越しなら消したはずのフォルダを作り直し、
    /// 戻す・置き換えなら次の起動で読まれない場所に書くだけなので、閉じるときに何も書かない。
    /// </summary>
    public bool IsRelocatingStore { get; private set; }

    public void BeginRelocationRestart() => IsRelocatingStore = true;

    /// <summary>
    /// 待っている自動保存を今書く（ユーザ判断 2026-09-20・I10）。
    /// **押さずに残る欄は 0.8 秒待ってから書く**ので、打ち終えてすぐ閉じると、その待ちごと捨てられていた。
    /// 閉じる前と、画面を離れるときに呼ぶ。
    ///
    /// 今の画面だけでなく、**中に組み込んだ商品ページ・改変も拾う**
    /// （フォルダや改変の右に出した商品のメモが、単独の商品ページなら残るのに消えていた）。
    /// </summary>
    /// <returns>書き終わりまでの待ち。閉じる前は待つ——投げっぱなしにすると、窓が閉じた時点で切られる。</returns>
    public Task FlushPendingWritesAsync()
    {
        // 組み込んだ物は、組み込んだ画面が自分で拾う（フォルダ・改変・編集の中の商品ページ）。
        // 一覧の大きさ（右下のスライダー）は画面に属さないので、ここで一緒に書く。
        // 検索の履歴と足跡は画面のスレッドの外で書いている（BackgroundWriteQueue）。プールのスレッドは窓が閉じると切られるので、
        // 閉じる直前に開いた商品の分が落ちないよう、ここで書き終わりを待つ
        return Task.WhenAll(
            (CurrentViewModel as IPendingWrites)?.FlushPendingWritesAsync() ?? Task.CompletedTask,
            ItemViewSize.Current.FlushAsync(),
            AppZoom.Current.FlushAsync(),
            Search.FlushModulesAsync(),
            Registrations.WhenWrittenAsync(),
            _services.BackgroundWrites.WhenIdleAsync());
    }

    /// <summary>
    /// 書きかけが残っているか（今の編集画面の入力も拾ってから見る）。通知領域から終えるとき、尋ねる前に窓を出すかを決める
    /// </summary>
    public bool HasDrafts()
    {
        (CurrentViewModel as EditViewModel)?.CaptureDraft();
        return Drafts.HasAny;
    }

    /// <summary>
    /// 閉じる前に、書きかけが残っていれば尋ねる（ユーザ判断）。閉じるのをやめるなら true。
    /// 「移動する」なら、書きかけの商品だけを並べて編集画面を開く。
    /// </summary>
    public bool ShouldCancelCloseForDrafts()
    {
        (CurrentViewModel as EditViewModel)?.CaptureDraft();
        if (!Drafts.HasAny)
        {
            return false;
        }

        var answer = Views.ChoiceDialog.Ask(
            "編集途中の商品があります",
            "編集途中の商品があります。編集画面に移動しますか？",
            $"このまま終了すると、編集途中の商品（{Drafts.Count} 件）の保存していない入力は消えてしまいます。\n\n"
            + "「移動する」\n編集途中の商品だけを並べて編集画面を開きます\n\n"
            + "「終了する」\n入力を捨てて終了します",
            "移動する",
            "終了する");

        switch (answer)
        {
            case Views.ChoiceDialogResult.First:
                ShowEditAsync(Drafts.ItemIds).Forget();
                return true;

            case Views.ChoiceDialogResult.Second:
                return false;

            default:
                // キャンセルは「閉じるのをやめる」
                return true;
        }
    }

    /// <summary>
    /// 商品ページを開く。検索画面のインスタンスは保持したままなので、
    /// 戻ったときに絞り込み条件もスクロール位置もそのまま残る。
    /// </summary>
    /// <summary>
    /// その改変を右に選んだ、改変の画面を開く（ユーザ指示 2026-11-18：左の一覧の無い単独の画面で開かない）。
    /// 商品ページ・アバターの管理から開いても戻る（Alt+←）で元の画面へ戻れる（画面の差し替えは履歴に積まれる）。
    /// 見方は改変の見方に決める：プロジェクト・アバターの見方では改変が畳まれた見出しの中に入るが、改変の見方なら左の一覧に選んだ行がそのまま見える
    /// </summary>
    public void ShowModification(Core.Models.ModificationRecord record)
        => ShowModifications(ModificationHubLevel.Modification,
            new ModificationHubSelection(ModificationHubSelectionKind.Modification, record.Id));

    public void ShowItem(Core.Models.ItemRecord item) => ShowItem(item, restoreScrollOffset: null);

    /// <summary>
    /// 商品ごとの、最後に離れたときの流した位置（商品 ID → px）。主の窓の商品ページを離れるたびに書き、サブ画面から開くときだけ読む。
    /// 保存先には書かず、アプリを閉じれば消える（画面の履歴の位置と同じ扱い）。1件は数十バイトで、見た商品の数しか増えない
    /// </summary>
    private readonly Dictionary<string, double> _itemScrollById = new(StringComparer.Ordinal);

    /// <summary>
    /// サブ画面（ファイルの割り振り）から商品ページを開く。進むのと同じく履歴に積むが、流した位置は**その商品を最後に離れたときの位置**から
    /// （ユーザ指示 2026-11-11「スクロール量の保持は商品ごとに独立」：a を流して b を開き、a に戻ったら a の流した位置で開いてほしい）。
    /// 初めて開く商品は先頭から。検索などから進むときは今までどおり先頭から（item-page.md）
    /// </summary>
    public void ShowItemFromSubWindow(Core.Models.ItemRecord item)
    {
        // 今出ている商品を押し直したときも、離れる前の位置を控えてから読む（控えるのは差し替えの中なので、先に読む）
        if (CurrentViewModel is ItemViewModel { IsEmbedded: false } current)
        {
            _itemScrollById[current.Item.Id] = current.CaptureScrollOffset();
        }

        ShowItem(item, _itemScrollById.TryGetValue(item.Id, out var offset) ? offset : null);
    }

    /// <param name="restoreScrollOffset">
    /// 戻る・進むで開き直すときの、離れたときの流した位置（画面の履歴の控えが持つ）。ほかの入口は null。
    /// </param>
    private void ShowItem(Core.Models.ItemRecord item, double? restoreScrollOffset)
    {
        // 「閲覧」の足跡。待たずに走らせる——足跡のために画面が止まる理由が無い。
        // **戻るで来たときは付けない**（履歴をたどっただけで「最近見たもの」の並びが動いていた）
        if (_nextNavigation is not Navigation.Back)
        {
            _services.Recent.TouchAsync(item.Id, Core.Services.RecentKind.Viewed).Forget();
        }

        // 購読しているソフトへ「商品ページを開いた」（plan 44）。開き直し（取り直し・API が書いた後）では出さない：
        // API の書き込みで開き直すたびに出すと、ソフトが受けて書く → 開き直し → また出す、の輪になる
        if (_nextNavigation is not Navigation.Replace)
        {
            _services.PluginEvents.PublishItemOpened(item.Id);
        }

        // 流した位置の決まり（ItemViewModel.Scroll.cs）：開き直し（履歴に積まない差し替え）は今の位置を保ち、
        // 戻る・進むは控えの位置へ、どちらでもなければ先頭から。画面へ差し込む前に伝える（View は差し込まれた時点で読む）
        CurrentViewModel = new ItemViewModel(item, _services, this, Thumbnails)
        {
            KeepsScrollPosition = _nextNavigation is Navigation.Replace,
            RestoreScrollOffset = restoreScrollOffset,
        };
    }

    /// <summary>
    /// 今の商品ページを開き直す（取り直した・ファイルを外した・IDを変えた後）。
    /// 履歴には積まない——積むと、戻るを押すたびに同じ商品の古い姿が出てくる
    /// </summary>
    public void ReplaceItem(Core.Models.ItemRecord item)
    {
        _nextNavigation = Navigation.Replace;
        ShowItem(item);
    }

    /// <summary>今の画面を履歴に積まずに検索へ戻す（開いていた物が無くなったとき）。</summary>
    public void ReplaceWithSearch()
    {
        _nextNavigation = Navigation.Replace;
        ShowSearch();
    }

    /// <summary>未確定の件数。「残っている作業量」を示すので、ファイルの数ではなく登録する回数で数える（<see cref="UnresolvedUnitCounter"/>）。</summary>
    public int UnresolvedCount
    {
        get => _unresolvedCount;
        private set => SetField(ref _unresolvedCount, value);
    }

    /// <summary>userTagが未設定のitem数。こちらも総数で示す。</summary>
    public int NeedsEditCount
    {
        get => _needsEditCount;
        private set
        {
            if (SetField(ref _needsEditCount, value))
            {
                OnPropertyChanged(nameof(NeedsEditBadgeCount));
            }
        }
    }

    /// <summary>
    /// ナビの「未:」に出す数。未編集のうち、書きかけの無いもの。
    /// 「編:」（書きかけのある商品）と**重ならない数え方**にする（ユーザ指示）——未編集の商品に書きかけができると、
    /// 未から編へ1件移る。数え方は検索の未編集と同じ（ユーザータグが無く、取り込みの③を待っていない）
    /// </summary>
    public int NeedsEditBadgeCount => NeedsEditCount - Drafts.ItemIds.Count(id =>
        Search.FindItem(id) is { } item && Search.CountsAsNeedsEdit(item));

    /// <summary>
    /// ナビの頭の件数。内部の言葉（item）を画面に出さない決め事なので日本語で言う
    /// （前は「123 items / 45 shops」と英語のまま出ていた）。
    /// </summary>
    public string LibrarySummary => $"商品 {Search.TotalCount:N0} 件・{Search.ShopCount:N0} ショップ";

    public void ShowSearch()
    {
        // 改変は別の画面で増えたり減ったりする。戻ってきた時点で読み直させる
        Search.NoteModificationsChanged();

        // 開いた・送った足跡で「最近」の結果と並びが変わる。絞り直したなら、日の替わりもその中で見ている
        if (!Search.NoteMaybeRecentChanged())
        {
            Search.NoteMaybeNewDay();
        }

        // ほかの画面にいる間に Unity を開いた・閉じたかもしれない（スイッチ「開いているUnity」の灰色）
        Search.NoteOpenProjectsMaybeChanged();

        CurrentViewModel = Search;
    }

    /// <summary>今のショートカットの割り当て（#43）。設定画面で保存するとすぐ変わる。</summary>
    public ShortcutSettings Shortcuts => _services.Settings.Shortcuts ?? new ShortcutSettings();

    /// <summary>
    /// ショートカットの操作を今の画面で行う。その画面に無い操作・今は押せない操作なら false
    /// （キーは他へ流れる。Ctrl+Enter が保存できないときは、欄の改行として働く）。
    /// </summary>
    public bool RunShortcut(ShortcutAction action)
    {
        switch (action)
        {
            case ShortcutAction.SaveAndNext when CurrentViewModel is EditViewModel edit:
                return Run(edit.SaveAndNextCommand);

            // 未確定では「確かめた商品で確定して次の行へ」（ユーザ判断 2026-10-01）。この1件を決めて次へ、は編集画面の保存して次へと同じ意味なので同じキー。
            // フォルダビューの右に組み込んだ未確定も同じ部品なので、同じキーで確定する
            case ShortcutAction.SaveAndNext when (CurrentViewModel as ResolveViewModel
                                                  ?? (CurrentViewModel as FolderViewModel)?.Detail as ResolveViewModel) is { } resolve:
                return resolve.AssignByShortcut();
            // 未確定の「除外する」（ユーザ判断 2026-12-11・G）。入力欄の中では欄に譲る（MainWindow.TryShortcut）。組み込んだ未確定も同じ
            case ShortcutAction.ResolveExclude when (CurrentViewModel as ResolveViewModel
                                                     ?? (CurrentViewModel as FolderViewModel)?.Detail as ResolveViewModel) is { } resolve:
                return resolve.ExcludeByShortcut();
            case ShortcutAction.Skip when CurrentViewModel is EditViewModel edit:
                return Run(edit.SkipCommand);
            case ShortcutAction.Previous when CurrentViewModel is EditViewModel edit:
                return Run(edit.BackCommand);
            case ShortcutAction.Back:
                // どの画面でも直前の画面へ（U23）。編集画面も同じ（ユーザ判断 2026-09-12）——
                // 以前は編集画面だけ「前の1件へ」にしていたが、入力欄にいると効かず、他の画面と食い違っていた。
                // 前の1件へは「← 前へ」ボタンか Ctrl+P（Previous）で行く。離れるときに書きかけは控えるので、戻っても入力は消えない
                // 右の欄に重ねた商品ページは、画面の履歴より先に閉じる（ユーザ判断 2026-11-19・open.md 95 行：Alt+← も「← 一覧に戻る」と同じ）。
                // 重ねたのは画面を移っていないので履歴に積んでいない。1段だけなので、閉じた後の戻るは画面の履歴へ回る。
                // 左上の「←」は行き先の画面を名乗るので、今までどおり画面の履歴だけを辿る
                if (CurrentViewModel is IRightPaneItemHost host && host.RightItem.Close())
                {
                    return true;
                }

                if (!CanGoBack)
                {
                    return false;
                }

                GoBack();
                return true;
            case ShortcutAction.Forward:
                // 戻った先からまた進む（ユーザ指示 2026-09-20・M7）。進む先が無ければ譲る
                if (!CanGoForward)
                {
                    return false;
                }

                GoForward();
                return true;

            // 表示の大きさ（ユーザ指示 2026-09-29）。どの画面でも、文字の欄の中でも働く。
            // 端の段で押しても受け取ったことにする（キーを欄へ流しても何も起きないので）
            case ShortcutAction.ZoomIn:
                AppZoom.Current.ZoomIn();
                return true;
            case ShortcutAction.ZoomOut:
                AppZoom.Current.ZoomOut();
                return true;
            case ShortcutAction.ZoomReset:
                AppZoom.Current.Reset();
                return true;
            default:
                return false;
        }

        static bool Run(RelayCommand command)
        {
            if (!command.CanExecute(null))
            {
                return false;
            }

            command.Execute(null);
            return true;
        }
    }

    /// <summary>このショップの商品を検索画面で見せる。ショップ画面から検索の絞り込みを使うための入口（#55）。</summary>
    public void ShowItemsOfShop(string shopKey, string shopName)
    {
        Search.ShowOnlyShop(shopKey, shopName);
        ShowSearch();
    }

    /// <summary>このuserTagが付いているitemを検索画面で見せる。件数から中身へ辿るための入口。</summary>
    public void ShowItemsWithTag(string top, string? sub = null)
    {
        Search.ShowOnly(top, sub);
        ShowSearch();
    }

    /// <summary>この属性を評価しているitemを検索画面で見せる。</summary>
    public void ShowItemsWithAttribute(string name)
    {
        Search.ShowOnlyAttribute(name);
        ShowSearch();
    }

    /// <summary>
    /// 未確定の画面で登録して、まだ編集へ送っていない商品のID。画面は開くたびに作り直すので、主画面が持つ
    /// （ユーザ判断 2026-09-17：「最後に登録した商品を開く」で確かめて戻ると、まとめて編集へ送る対象が消えていた）。
    /// </summary>
    public List<string> ResolveSettledItemIds { get; } = [];

    public void ShowImport()
    {
        // 設定画面で「起動時に取り込む」を変えて戻ってきたときに、監視フォルダの説明を合わせる（U7）
        Import.NoteShown();
        CurrentViewModel = Import;
    }

    /// <summary>
    /// マスタ（分類・属性）だけが変わったときに呼ぶ。itemには触っていないので、
    /// 全件の読み直しはせず、絞り込みの選択肢だけを作り直す。
    /// </summary>
    public void RefreshMasters() => Search.RefreshFacets();

    /// <summary>取り込み後など、ライブラリが変わったときに呼ぶ。</summary>
    public async Task ReloadLibraryAsync()
    {
        // 読み直しを始めた時点で、そこまでに増えた分は一覧へ入る
        _reflectedAdded = _importWork?.AddedCount ?? 0;
        _lastReflectAt = Uptime.Elapsed;

        await Search.ReloadAsync();
        RefreshCounts();
        OnPropertyChanged(nameof(LibrarySummary));
        ClearPendingItems();
    }

    private bool _isImporting;

    /// <summary>
    /// 取り込みが走っているか。
    ///
    /// 保存先の引越しを塞ぐために要る。走っている最中に運ぶと、
    /// 運び終わった後の書き込みが**元の場所へ**行ってしまう。
    /// </summary>
    public bool IsImporting
    {
        get => _isImporting;
        set
        {
            if (SetField(ref _isImporting, value))
            {
                RelayCommand.RaiseCanExecuteChanged();

                // 外から使う API は、取り込みの間は古い答えを返し続け、終わってから読み直す（docs/spec/local-api.md「同期」）
                _services.Api.NoteBusy(value ? "import" : null);
                NoteInterruptedImportChanged();

                // 取り込みが終わったら（中断を含む）③待ちの印は全部外れる。
                // ②③の途中で止めた商品は「取り込み中」の札のまま一覧に残っているので、読み直して外す
                if (!value)
                {
                    var hadAwaiting = _lastAwaitingCount > 0;
                    _importWork = null;
                    _lastAwaitingCount = 0;
                    OnEditGateChanged();
                    if (hadAwaiting)
                    {
                        ReloadLibraryAsync().Forget();
                    }
                }
            }
        }
    }

    /// <summary>
    /// 前回の取り込みが途中で止まったままか。**どの画面からでも分かるように、下の帯に出す**
    /// （ユーザ指摘 2026-09-22：「アプリを途中で落とした場合に再開ボタンが取り込み画面にないのは変」）。
    ///
    /// 帯は常設ではない。**前回の続きが残っている間**と、**通信している間**だけ出す（ユーザ判断 2026-09-22）。
    /// 走っている最中は通信の帯が同じ場所に出るので、こちらは出さない（2本並べない）。
    /// 半端なままだと、②が済んでいない商品は説明文が無く、③が走っていないので編集にも出てこない
    /// ——解消するまで出し続ける（未確定・要確認・形式の変化と同じ扱い）。
    /// </summary>
    public bool HasInterruptedImport
        => !IsImporting && _interruptedImport is { HasProgress: true };

    /// <summary>
    /// 同梱の辞書などが見つからないまま起動したか。**画面全体の状態なので下の帯に出す**（ユーザ判断 2026-10-07）。
    /// 閉じるボタンは付けない：開き直すまで直らず、出ている間ずっと検索の一部が効かない
    /// </summary>
    public bool HasMissingAssets => _hasMissingAssets;

    private readonly bool _hasMissingAssets;

    public string MissingAssetsText => HasMissingAssets ? Chmonos.App.Services.BundledAssets.MissingText : string.Empty;

    public string InterruptedImportText
        => _interruptedImport is { HasProgress: true } state ? state.Text : string.Empty;

    /// <summary>
    /// 取り込みの続きの記録。**読むのは <see cref="NoteInterruptedImportChanged"/> のときだけ、裏で**（2026-09-24）。
    /// 前は帯の2つの値が読まれるたびに画面のスレッドでファイルを読んでいて、取り込みの開始・終わりに知らせ直すたびに2回読んでいた
    /// </summary>
    private Core.Scanning.ImportState? _interruptedImport;

    /// <summary>読み直しの番号。遅れて届いた古い読みで新しい読みを上書きしない。</summary>
    private int _interruptedImportRead;

    /// <summary>記録を読み直して帯を出し入れする。取り込みの開始・中断・「やめる」から呼ぶ。</summary>
    public void NoteInterruptedImportChanged()
    {
        var turn = Interlocked.Increment(ref _interruptedImportRead);
        var store = _services.Store.ImportState;
        Task.Run(() =>
            {
                Core.Scanning.ImportState? state;
                try
                {
                    state = store.Load();
                }
                catch (Exception exception) when (exception is IOException or System.Text.Json.JsonException)
                {
                    // 読めない記録は「続きは無い」と同じに扱う（前は結び付けの中で投げて、帯が出ないだけだった）
                    Core.Diagnostics.AppLog.Error("主画面：取り込みの続きの記録を読む", exception);
                    state = null;
                }

                RunOnUiThread(() =>
                {
                    if (turn != Volatile.Read(ref _interruptedImportRead))
                    {
                        return;
                    }

                    _interruptedImport = state;
                    OnPropertyChanged(nameof(HasInterruptedImport));
                    OnPropertyChanged(nameof(InterruptedImportText));
                });
            })
            .Forget();
    }

    private int _pendingItemCount;

    /// <summary>
    /// 取り込み中に増えて、まだ一覧へ反映していない件数。
    ///
    /// **件数とバッジは即座に更新するが、一覧そのものは勝手に並び替えない。**
    /// 読んでいる最中に足元が動くと、どこを見ていたか分からなくなる。
    /// 反映する時機はユーザに選ばせる。
    /// </summary>
    public int PendingItemCount
    {
        get => _pendingItemCount;
        private set
        {
            if (SetField(ref _pendingItemCount, value))
            {
                OnPropertyChanged(nameof(HasPendingItems));
                OnPropertyChanged(nameof(PendingItemText));
            }
        }
    }

    public bool HasPendingItems => PendingItemCount > 0;

    public string PendingItemText => $"取り込み中に {PendingItemCount} 件増えました。押すと一覧に反映します。";

    /// <summary>反映するボタン。一覧を読み直して1行を消す。</summary>
    public RelayCommand ApplyPendingCommand { get; }

    /// <summary>取り込みが商品を1件ぶん見えるようにした。</summary>
    public void NotePendingItems(int count) => RunOnUiThread(() => PendingItemCount = count);

    /// <remarks>
    /// ファイル（未確定・要確認）は裏で読み、数だけを画面のスレッドで入れる（2026-09-24）。
    /// 前は画面のスレッドで2つのファイルを同期で読んでいて、取り込み中は③待ちが変わるたび（1件ごと）に呼ばれていた。
    /// 呼ばれた順と届く順が入れ替わっても古い数で上書きしないよう、最後に頼んだ読みだけを当てる。
    ///
    /// ファイルから数える分は、2つのファイルが前と同じなら読まない（<see cref="Core.Services.NavCountReader"/>）うえに、
    /// 間を詰めて頼まれたら <see cref="CountsInterval"/> に1回へまとめる（2026-09-29）。
    /// 「未:」の数（検索が抱える一覧から数える・ファイルを読まない）は、頼まれるたびにすぐ入れる。
    /// 画面のスレッドから呼ぶ。
    /// </remarks>
    private void RefreshCounts()
    {
        NeedsEditCount = Search.NeedsEditCount;

        // 要確認の数が変わる所（既読にした・知らせが増えた）は、カードの「更新あり」と条件「更新あり」も変わる。
        // 知らせのファイルが前と同じなら読まない（検索の側で日時と大きさを比べる）
        Search.NoteNotificationsMaybeChanged();

        if (_countsQueued)
        {
            // 後でまとめて読む分がもう待っている。その読みが今の頼みも拾う
            return;
        }

        var wait = _lastCountsAt is { } countedAt ? countedAt + CountsInterval - Uptime.Elapsed : TimeSpan.Zero;
        if (wait > TimeSpan.Zero)
        {
            _countsQueued = true;
            ReadCountsLaterAsync(wait).Forget();
            return;
        }

        ReadCounts();
    }

    /// <summary>
    /// ナビの件数を数え直す間隔の下限。取り込み中は商品1件ごと（BOOTH の間隔で約1.5秒おき）に、
    /// ①で③待ちが増え③で減るので、1件につき2回ほど頼まれる。その2回を1回にまとめるのに1.5秒の間隔より短く、
    /// バッジの数が遅れても人が気付かない長さとして1秒にした。間が空いていれば頼まれてすぐ読む（遅らせるのは続けて来た分だけ）。
    /// </summary>
    /// <remarks>
    /// 試験は 0 にする（<c>TestApp</c>）。ナビの数を待つ試験が、まとめるための1秒を毎回実際に待っていて、
    /// 画面の側の一式が30秒を超えた（2026-10-02。1件 約1.02秒の試験が20件ほど並んだ）。まとめる決まりそのものは変えない
    /// </remarks>
    internal TimeSpan CountsInterval { get; set; } = TimeSpan.FromSeconds(1);

    private TimeSpan? _lastCountsAt;

    /// <summary>
    /// 短い間隔を数える時計（起動からの経過）。**壁の時計で数えない**（外部の点検 2026-10-06）：
    /// Windows の時計を1時間戻すと、1秒のまとめ待ちが1時間になり、その間の件数の読み直しが全部飛ばされていた。
    /// 予定日・暦の日付は今までどおり壁の時計
    /// </summary>
    private static readonly System.Diagnostics.Stopwatch Uptime = System.Diagnostics.Stopwatch.StartNew();

    /// <summary>まとめて後で読む分が待っているか。画面のスレッドだけが触る。</summary>
    private bool _countsQueued;

    private async Task ReadCountsLaterAsync(TimeSpan wait)
    {
        await Task.Delay(wait);
        RunOnUiThread(() =>
        {
            _countsQueued = false;
            ReadCounts();
        });
    }

    private Core.Services.NavCountReader? _countReader;

    private void ReadCounts()
    {
        _lastCountsAt = Uptime.Elapsed;
        var turn = Interlocked.Increment(ref _countsRead);
        var reader = _countReader ??= new Core.Services.NavCountReader(_services.Store);
        var store = _services.Store;

        // 未確定の画面と同じ単位で数えるための材料。検索の写しは画面のスレッドで写してから渡す
        var items = Search.SnapshotItems();
        var importFolders = _services.Settings.ImportFolders.ToList();
        Task.Run(() =>
            {
                // 読めなければ投げる（Forget がログに残す）。数は古いまま残るだけ
                var reading = reader.ReadWithUnresolved();

                // 札の未確定は登録する回数で数える（UnresolvedUnitCounter）。読み手が数えるのはファイルの数なので単位に直す。
                // 記録は読み手がこの回に読んだ物を使い、変わっていない回は読まない（前はここでもう1回読んでいた）
                var (units, rebuiltRows) = _unitCounter.Count(reading, store.Unresolved.Load, items, importFolders);
                var counts = reading.Counts with { Unresolved = units };

                RunOnUiThread(() =>
                {
                    // 行を組み直して数えたときは、その後で使い終わった分を返させる。未確定が数万件あると、記録を読んで行を組むのに
                    // 100MB 単位のゴミが出る。取り込みの終わりの詰め直し（検索の読み直しの後）より後に出るので、画面を移るまで
                    // 握ったままだった（8万件の取り込みの後 463／372MB のまま。2026-09-30 に測った）。
                    // 増えた量が小さければ MemoryTrim は何もしないので、普通の件数では素通りになる
                    if (rebuiltRows)
                    {
                        Services.MemoryTrim.Request();
                    }

                    if (turn != Volatile.Read(ref _countsRead))
                    {
                        return;
                    }

                    UnresolvedCount = counts.Unresolved;
                    UnreadCount = counts.Unread;
                    StructureAlert = counts.StructureAlert;
                    StructureAlertTitle = counts.AlertTitle;
                    _structureAlertKind = counts.AlertKind;
                });
            })
            .Forget();
    }

    /// <summary>件数の読み直しの番号。</summary>
    private int _countsRead;

    /// <summary>未確定を登録する回数で数え、材料が同じ間は覚えておく（<see cref="UnresolvedUnitCounter"/>）。</summary>
    private readonly UnresolvedUnitCounter _unitCounter = new();

    private string _structureAlert = string.Empty;

    /// <summary>
    /// BOOTHから取れる情報の形が変わった疑いの知らせ（アプリ全体の話）。
    /// 帯は知らせがあるときだけ出すので、押せるかどうかの判定は付けない（付けると、
    /// 知らせが後から来たときに「押せない」が残る）。
    /// 読み取りが戻れば自分で消える（`DetectPageStructureAsync` が解消済みにする）
    /// </summary>
    public string StructureAlert
    {
        get => _structureAlert;
        private set
        {
            if (SetField(ref _structureAlert, value))
            {
                OnPropertyChanged(nameof(HasStructureAlert));
            }
        }
    }

    public bool HasStructureAlert => StructureAlert.Length > 0;

    private RelayCommand? _showStructureAlertCommand;

    /// <summary>
    /// 帯の見出し（知らせの見出し。BOOTH の作りの変化か、変換ツールのプロファイルが読めないか）。
    /// 2つ目の知らせ（プロファイル・2026-11-09）を足したときに、記録の見出しを出す形にした
    /// </summary>
    public string StructureAlertTitle
    {
        get => _structureAlertTitle;
        private set => SetField(ref _structureAlertTitle, value);
    }

    private string _structureAlertTitle = string.Empty;

    private NotificationKind? _structureAlertKind;

    public RelayCommand ShowStructureAlertCommand => _showStructureAlertCommand ??= new RelayCommand(
        () => Services.Notice.Show(
            StructureAlert + (_structureAlertKind == NotificationKind.ProfileFilesUnreadable
                ? "\n\n変換ツールの更新で、プロファイルのファイル名の決まりが変わったかもしれません。変換経由の対応アバターと検索の条件「プロファイル」に使える情報が減りますが、手元のデータはそのままです。"
                    + "\nアプリの更新で読めるようになれば、この知らせは消えます。"
                : "\n\n対応アバターの検出と検索に使える情報が減りますが、手元のデータはそのままです。"
                    + "\nBOOTHの商品ページの作りが元に戻れば、この知らせは消えます。"),
            StructureAlertTitle.Length > 0 ? StructureAlertTitle : "BOOTHの情報の形式が変わったかもしれません",
            System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Information));
}

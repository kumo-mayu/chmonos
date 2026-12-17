using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;
using Chmonos.App.Controls;
using Chmonos.App.Services;
using Chmonos.Core.Booth;
using Chmonos.Core.Commands;
using Chmonos.Core.Images;
using Chmonos.Core.Models;
using Chmonos.Core.Scanning;
using Chmonos.Core.Services;
using BoothZipInspector;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 商品ページ。BOOTHの商品ページを参考にしつつ、ローカルの情報から組み立てる。
/// 閲覧専用にしているのは決定事項（編集はEdit画面へ一本化し、保存経路を1つに保つ）。
/// </summary>
public sealed partial class ItemViewModel : ViewModelBase, IInAppLinkNavigator, ITextMenuHost, IGalleryHost, IPendingWrites, ILeavingScreen
{
    private readonly AppServiceContainer _services;
    private readonly MainViewModel _main;
    private readonly ThumbnailLoader _thumbnails;
    private int _selectedIndex;

    /// <param name="forEditing">
    /// 編集画面の中に入れる（今開いている商品の分）。「使う」操作（Unityへ送る・展開して開く・改変）は
    /// 出さないので、そのためのzipの読み取りもしない。
    /// </param>
    public ItemViewModel(
        ItemRecord item,
        AppServiceContainer services,
        MainViewModel main,
        ThumbnailLoader thumbnails,
        bool forEditing = false)
    {
        Item = item;
        _services = services;
        _main = main;
        _thumbnails = thumbnails;
        ShowsUseActions = !forEditing;

        // メモはこの画面でも書ける。編集画面の中に入れているときは、右の欄と二重になるので出さない
        ShowsMemoEditor = !forEditing;
        _memoDraft = item.Local.Memo ?? string.Empty;

        // 戻るは画面の履歴を遡る。以前は開くときに戻り先を1つ受け取っていた
        BackCommand = new RelayCommand(main.GoBack);

        // 仮IDの商品はBOOTHに存在しない。押せてしまうと「取り直したのに何も変わらない」
        // という説明の付かない結果になるので、押せなくして理由をツールチップに置く
        RefreshCommand = new RelayCommand(
            () => RefreshAsync().Forget(),
            () => !IsRefreshing && !item.IsLocalOnly);

        // 作者名からはアプリ内のショップ画面へ送る（BOOTHへは「BOOTHで開く」がある）。
        // 戻るとこの商品ページへ帰る（画面の履歴）。
        // 自分で入れたショップにも飛べる。ショップ画面は鍵で束ねているので、
        // 手元だけの鍵でもその1店として開ける
        OpenShopCommand = new RelayCommand(
            () => main.ShowShopAsync(item.ShopSubdomain!).Forget(),
            () => item.ShopSubdomain is not null);
        // 仮IDの商品にはBOOTHページが無い。押せると404へ送ることになる
        OpenBoothCommand = new RelayCommand(OpenBooth, () => !item.IsLocalOnly);
        CopyIdCommand = new RelayCommand(CopyId);
        CopyPathCommand = new RelayCommand(parameter => CopyPath(parameter as string), parameter => parameter is string { Length: > 0 });
        PreviousImageCommand = new RelayCommand(() => GoToImage(-1), () => CanGoPreviousImage);
        NextImageCommand = new RelayCommand(() => GoToImage(1), () => CanGoNextImage);
        // 商品ページの中でその場で直す操作は、取り込みの③が済むまで塞ぐ（ユーザ判断）。
        // 見る・Unityへ送る・改変に足す・お気に入りは塞がない（対応アバターの書き込みと取り合わない）
        MoveImageBackCommand = new RelayCommand(() => MoveImageAsync(-1).Forget(), () => CanMoveImageBack && !IsEditLocked);
        MoveImageForwardCommand = new RelayCommand(() => MoveImageAsync(1).Forget(), () => CanMoveImageForward && !IsEditLocked);
        PinThumbnailCommand = new RelayCommand(() => PinThumbnailAsync(true).Forget(), () => CurrentImage is not null && !CurrentIsPinned && !IsEditLocked);
        UnpinThumbnailCommand = new RelayCommand(() => PinThumbnailAsync(false).Forget(), () => CurrentIsPinned && !IsEditLocked);
        RemoveImageCommand = new RelayCommand(() => RemoveImageAsync().Forget(), () => CurrentIsUserAdded && !IsEditLocked);
        AddImageCommand = new RelayCommand(() => AddImageAsync().Forget(), () => !IsEditLocked);
        ChangeIdCommand = new RelayCommand(() => ChangeIdAsync().Forget(), () => !IsEditLocked);
        FindOnBoothCommand = new RelayCommand(() => ChangeIdAsync(search: true).Forget(), () => !IsEditLocked && ShowsNotFoundOnBooth);
        // 一度userTagを付けたitemは既定の編集キューに載らないので、ここから開く経路が要る
        EditCommand = new RelayCommand(() => main.ShowEditAsync([item.Id]).Forget(), () => !IsEditLocked);
        OpenInExplorerCommand = new RelayCommand(OpenInExplorer, parameter => parameter is string);
        UnpackCommand = new RelayCommand(
            parameter => UnpackAsync(parameter as LocalFileRow).Forget(),
            parameter => parameter is LocalFileRow { CanUnpack: true });
        UnregisterFolderCommand = new RelayCommand(
            parameter => UnregisterFolderAsync(parameter as string).Forget(),
            parameter => parameter is string && !IsEditLocked);
        DetachFileCommand = new RelayCommand(
            parameter => DetachFileAsync(parameter as LocalFileRow).Forget(),
            parameter => parameter is LocalFileRow { IsDetached: false } && !IsEditLocked);
        ForgetOldVersionCommand = new RelayCommand(parameter => ForgetOldVersionAsync(parameter as LocalFileRow).Forget());
        ReattachFileCommand = new RelayCommand(
            parameter => ReattachFileAsync(parameter as LocalFileRow).Forget(),
            parameter => parameter is LocalFileRow { CanReattach: true } && !IsEditLocked);
        InitAttachCommand();
        SelectImageCommand = new RelayCommand(SelectImage, parameter => parameter is GalleryImage);
        FetchImagesCommand = new RelayCommand(() => FetchImagesAsync().Forget(), () => HasMissingImages);
        AddAvatarCommand = new RelayCommand(parameter => AddAvatarAsync(parameter as string).Forget(), _ => !IsEditLocked);
        SendToUnityCommand = new RelayCommand(
            SendToUnity,
            parameter => parameter is Core.Services.UnityPackageEntry);
        SendToUnityWithRecordCommand = new RelayCommand(
            parameter => SendToUnityWithRecordAsync(parameter).Forget(),
            parameter => parameter is Core.Services.UnityPackageEntry);
        SelectInUnityCommand = new RelayCommand(
            parameter => SelectInUnityAsync(parameter).Forget(),
            parameter => parameter is Core.Services.UnityPackageEntry);
        SelectImageInUnityCommand = new RelayCommand(() => ItemUnityActions.SelectItemAsync(
            _services, Item, Notices.LineOrWindow("Unityで選択", text => UnityRecordNotice = text)).Forget());
        AddToModificationCommand = new RelayCommand(() => AddToModificationAsync().Forget());
        OpenModificationCommand = new RelayCommand(
            parameter => OpenModification(parameter as UsedInModificationRowViewModel),
            parameter => parameter is UsedInModificationRowViewModel);
        ToggleSectionCommand = new RelayCommand(
            parameter =>
            {
                if (parameter is SectionRow row)
                {
                    row.IsOpen = !row.IsOpen;
                    OnPropertyChanged(nameof(ToggleAllSectionsText));
                }
            },
            parameter => parameter is SectionRow);
        CopySectionCommand = new RelayCommand(
            parameter => CopySection(parameter as SectionRow),
            parameter => parameter is SectionRow { IsRemoved: false });
        ToggleAllSectionsCommand = new RelayCommand(ToggleAllSections,() => Sections.Count > 0);
        SetRoleBoothCommand = new RelayCommand(
            () => SetRoleAsync(Core.Models.ImageRole.Booth).Forget(),
            () => CurrentImage is { IsImage: true } && !IsEditLocked);
        SetRoleModifiedCommand = new RelayCommand(
            () => SetRoleAsync(Core.Models.ImageRole.Modified).Forget(),
            () => CurrentImage is { IsImage: true } && !IsEditLocked);
        SetRoleOtherCommand = new RelayCommand(
            () => SetRoleAsync(Core.Models.ImageRole.Other).Forget(),
            () => CurrentImage is { IsImage: true } && !IsEditLocked);

        _pageSections = item.Booth.H2Sections.Select(section => new SectionRow(section)).ToList();
        Sections = _pageSections;

        BuildGallery();
        BuildVariations();
        BuildLocalFiles();
        BuildLocalFolders();

        if (!ShowsUseActions)
        {
            return;
        }

        // zip の中の unitypackage と、Unityのどこに入るかは読むのに時間が掛かるので待たない。行を出してから埋まる
        LoadUnityPackagesAsync().Forget();

        // 改変はファイルを読むので待たない。空で描いてから埋まる
        LoadModificationsAsync().Forget();

        // プラグインの情報もファイルを読むので待たない。一番下の節なので、後から出ても上の欄を押し下げない。
        // 編集画面の中では読まない（編集画面には次の段で直せる欄の節を別に作るので、二重になる）
        LoadExtensionsAsync().Forget();

        // 変わった所の印。開く時点で当てる（後から当てると上の帯が後から現れて本文を押し下げる）。
        // 編集画面の中では出さない（入力の場で、既読の操作を混ぜない）
        LoadChanges();
        ListenToUsedItems();
    }

    public ItemRecord Item { get; private set; }

    /// <summary>プラグインの項目の係（上の帯の「プラグイン ▾」を出すか）。</summary>
    public Services.PluginMenuService PluginMenus => _services.PluginMenus;

    public RelayCommand BackCommand { get; }

    /// <summary>戻るの文言。行き先は画面の履歴の直前の画面。</summary>
    public string BackText => _main.BackButtonText;

    public RelayCommand OpenShopCommand { get; }

    /// <summary>
    /// ショップ名の中クリック：BOOTH のショップのページをブラウザで開く。左クリックはアプリのショップの画面。
    /// 手元だけのショップには BOOTH のページが無いので押せない（中クリックしても何も起きない）
    /// </summary>
    public RelayCommand OpenShopInBoothCommand => _openShopInBooth ??= new RelayCommand(
        () => Services.Shell.OpenUrl(BoothLinks.ShopPage(Item)),
        () => BoothLinks.ShopPage(Item) is not null);

    private RelayCommand? _openShopInBooth;

    /// <summary>
    /// この商品を今すぐ取り直す。
    ///
    /// 普段は次回取得予定を待つが、外部で更新を知ったときに待てないことがある。
    /// 走るのは普段と同じ処理（商品JSON → 説明文 → 画像 → ショップのアイコン）で、
    /// 違うのは予定日を待たずに始める点だけ。
    /// </summary>
    public RelayCommand RefreshCommand { get; }

    private bool _isRefreshing;
    private string _refreshStatus = string.Empty;

    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set
        {
            if (SetField(ref _isRefreshing, value))
            {
                OnPropertyChanged(nameof(RefreshButtonText));
                RelayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// 何を取り直すのかを名前に入れる。
    ///
    /// 「今すぐ取り直す」は動作しか言っておらず、**何の話か分からない**。
    /// 隣が「この商品を編集」「BOOTHで開く」と対象を名乗っているので、ここだけ浮いていた。
    ///
    /// 「画像再取得」にしないのは狭すぎるため。実際に取り直すのは商品情報が主で、
    /// 名前・価格・バリエーション・タグ・販売状況・説明文が入れ替わる。画像はその後に続く。
    /// 「BOOTHから」と言うことで、**自分で入れたものは変わらない**ことも同時に伝わる。
    ///
    /// 「BOOTHから取り直す」だと**ファイルをダウンロードするように読めた**（ユーザ指摘）。
    /// 取り直すのは商品ページに載っている情報だけなので、そう名乗る
    /// </summary>
    public string RefreshButtonText => IsRefreshing ? "取り直しています…" : "商品情報を取り直す";

    public string OpenBoothTip => Item.IsLocalOnly
        ? "BOOTHに無い商品なので開けません。"
        : "BOOTHの商品ページをブラウザで開きます。アプリの外へ出ます。";

    public string RefreshButtonTip => Item.IsLocalOnly
        ? "BOOTHに無い商品なので取り直せません。"
        : "BOOTHの情報だけを取り直します。メモやタグは残ります。";

    public string RefreshStatus
    {
        get => _refreshStatus;
        private set
        {
            if (SetField(ref _refreshStatus, value))
            {
                OnPropertyChanged(nameof(HasRefreshStatus));
            }
        }
    }

    public bool HasRefreshStatus => RefreshStatus.Length > 0;

    // 操作の結果の知らせは、押した欄の下へ出す（ユーザの方針）。
    // 上の段の RefreshStatus は「取り直す」の結果だけ（ボタンと同じ段なので今のまま）
    /// <summary>IDのコピー・IDを変えるの結果（IDの行の下）。</summary>
    public AreaNotice IdNotice { get; } = new();

    /// <summary>外したファイルを戻す・一時的に展開して開くの失敗（ファイルの欄の下）。</summary>
    public AreaNotice FilesNotice { get; } = new();

    /// <summary>共通素体を足す・対応アバターの保存の失敗（対応アバターの欄の下）。</summary>
    public AreaNotice AvatarsNotice { get; } = new();

    /// <summary>画像の追加・動かす・サムネイル・削除の結果（ギャラリーの下）。</summary>
    public AreaNotice GalleryNotice { get; } = new();

    /// <summary>「非表示」の保存の失敗（そのチェックの下）。</summary>
    public AreaNotice VisibilityNotice { get; } = new();

    /// <summary>変わったところの帯の「既読にする」の失敗（帯の下）。</summary>
    public AreaNotice ChangesNotice { get; } = new();

    private async Task RefreshAsync()
    {
        IsRefreshing = true;
        RefreshStatus = string.Empty;

        try
        {
            var result = await _services.Commands.ExecuteAsync(new UiCommand.RefreshItem(Item.Id));

            if (result is CommandResult.Failed failure)
            {
                RunOnUiThread(() => RefreshStatus = failure.Message);
                return;
            }

            // 取り直しでは画像が増える（印が外れて取れるようになったものも含む）。
            // 画像フォルダの一覧は覚えているので、捨てないと増えたぶんが出てこない
            _thumbnails.ForgetDirectory(_services.Paths.ItemImagesDir(Item.Id));

            // 取り直した中身で開き直す。画像の枚数が変わることもあるので、画面ごと作り直す
            var updated = await _services.Store.Items.LoadAsync(Item.Id);
            RunOnUiThread(() =>
            {
                if (updated is not null)
                {
                    ReplaceSelf(updated, $"「{updated.DisplayName}」の商品情報を取り直しました。");
                }
            });
        }
        catch (Exception exception)
        {
            // **どの失敗でも理由を出す。**前は IOException と HttpRequestException だけを受けていたので、
            // JSON が壊れていた・書き込めなかった といった失敗は、ボタンが元に戻るだけで
            // 何も起きなかったように見えていた（ログには Forget() が残す）。
            // 落ちた事実はログにも残す——画面の1行は消えるが、後から追えるようにしておく
            Core.Diagnostics.AppLog.Error("商品情報の取り直し", exception);
            // 例外の文はそのまま出さない（英語や内部のパスが混ざる）。見当と次の一手だけ
            RunOnUiThread(() => RefreshStatus = $"取り直せませんでした。{Core.Services.FailureText.Cause(exception)}");
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    /// <summary>着せているアバターを足す。候補から選ぶ（登録簿に無い名前は受け取らない）。</summary>
    /// <summary>対応アバターを手で足す。検出が拾えなかったときの補い。</summary>
    public RelayCommand AddAvatarCommand { get; }

    /// <summary>「対応アバターを足す」の候補。既に宣言されているものは出さない。共通素体は「（共通素体）」を添えて混ぜる。</summary>
    public IReadOnlyList<string> SupportSuggestions { get; private set; } = [];

    /// <summary>候補に出した名前から登録簿のIDを引く（候補の頭に絵を出すため）。</summary>
    private Dictionary<string, string> _avatarIdsByName = new(StringComparer.CurrentCulture);

    private Dictionary<string, Controls.SuggestInfo> _supportSuggestInfo = new(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>「対応アバターを足す」の候補の群と、名前以外で当たる語（呼び方）。</summary>
    public Func<string, Controls.SuggestInfo?> SupportSuggestInfoSelector => name => _supportSuggestInfo.GetValueOrDefault(name);

    public IReadOnlyList<string> SupportGroupHeadings => AvatarSuggestionText.Headings;

    /// <summary>
    /// 「対応アバターを足す」の候補の頭に出す絵。持っていれば商品の1枚目、持っていなければ控えの1枚。
    /// 似た名前のアバターを名前だけで選ぶと取り違える。
    /// 共通素体の行は素体の絵（<see cref="AvatarBaseIcons"/>）。素体かは確定の時と同じ表で先に見る（同じ名前のアバターと取り違えない）
    /// </summary>
    public Func<string, System.Windows.Media.ImageSource?> AvatarIconSelector => name => SupportIconOf(name, _thumbnails.LoadForTile);

    /// <summary>
    /// その候補の頭の絵に乗せた時の大きな絵（ユーザ判断「候補の欄の絵：アバターの管理の外の欄にも」）。
    /// 乗せた時に初めて読む。場所の決め方は頭の絵と同じ1つ
    /// </summary>
    public Func<string, Action, System.Windows.Media.ImageSource?> AvatarHoverIconSelector => (name, onLoaded) =>
        SupportIconOf(name, path => _thumbnails.PeekForCard(path, onLoaded));

    private System.Windows.Media.Imaging.BitmapSource? SupportIconOf(string name, Func<string, System.Windows.Media.Imaging.BitmapSource?> load)
        => _baseNamesBySuggestion.TryGetValue(name, out var baseName)
            ? AvatarBaseIcons.Load(_services, baseName, _main.Search.FindItem, load)
            : _avatarIdsByName.TryGetValue(name, out var id) ? AvatarIcon(id, load) : null;

    /// <summary>アバター1体の絵（商品IDから）。編集の画面のバリエーションの対応を足す欄の候補が、同じ絵を使う。</summary>
    public System.Windows.Media.ImageSource? AvatarIconOf(string avatarItemId) => AvatarIcon(avatarItemId, _thumbnails.LoadForTile);

    /// <summary>アバター1体の絵に乗せた時の大きな絵（編集の画面の同じ欄。ユーザ判断）。乗せた時に初めて読む</summary>
    public System.Windows.Media.ImageSource? AvatarHoverIconOf(string avatarItemId, Action onLoaded)
        => AvatarIcon(avatarItemId, path => _thumbnails.PeekForCard(path, onLoaded));

    /// <summary>共通素体の絵（素体の名前から）。</summary>
    public System.Windows.Media.ImageSource? BaseIconOf(string baseName)
        => AvatarBaseIcons.Load(_services, baseName, _main.Search.FindItem, _thumbnails.LoadForTile);

    /// <summary>共通素体の絵に乗せた時の大きな絵（編集の画面の同じ欄。ユーザ判断）。乗せた時に初めて読む</summary>
    public System.Windows.Media.ImageSource? BaseHoverIconOf(string baseName, Action onLoaded)
        => AvatarBaseIcons.Load(_services, baseName, _main.Search.FindItem, path => _thumbnails.PeekForCard(path, onLoaded));

    private System.Windows.Media.Imaging.BitmapSource? AvatarIcon(
        string avatarItemId,
        Func<string, System.Windows.Media.Imaging.BitmapSource?> load)
        => Core.Services.AvatarImageSync.IconPath(_services.Paths, avatarItemId, _main.Search.FindItem(avatarItemId), _services.Settings.ShowRemovedBoothImages) is { } path
            ? load(path)
            : null;

    public RelayCommand OpenBoothCommand { get; }

    /// <summary>この商品のIDを写す。統合先の指定に使う。</summary>
    public RelayCommand CopyIdCommand { get; }

    /// <summary>ファイルやフォルダの場所を写す（場所は吹き出しにしか出ず、字を選べないため）。</summary>
    public RelayCommand CopyPathCommand { get; }

    // ギャラリー。閲覧は矢印、操作は右クリックのメニュー
    public RelayCommand PreviousImageCommand { get; }

    public RelayCommand NextImageCommand { get; }

    public RelayCommand MoveImageBackCommand { get; }

    public RelayCommand MoveImageForwardCommand { get; }

    public RelayCommand PinThumbnailCommand { get; }

    public RelayCommand UnpinThumbnailCommand { get; }

    public RelayCommand RemoveImageCommand { get; }

    public RelayCommand AddImageCommand { get; }

    /// <summary>
    /// この商品まるごとを別のIDへ移す。
    /// 「この商品から外す」とは別——あちらはファイル、こちらは商品ごと。
    /// </summary>
    public RelayCommand ChangeIdCommand { get; }

    public RelayCommand EditCommand { get; }

    /// <summary>
    /// 取り込みの③（対応アバターの検出）がまだで、直す操作を塞いでいるか。
    /// 検出の途中で対応アバターや画像を直すと、検出の書き込みと取り合いになる
    /// </summary>
    public bool IsEditLocked => _main.IsAwaitingDetection(Item.Id);

    public string EditLockText => "取り込みの途中です。対応アバターの検出が終わると編集できます。";

    public string EditButtonTip => IsEditLocked ? EditLockText : "カテゴリ・ユーザータグ・属性などを直す画面を開きます";

    /// <summary>
    /// 画面内検索。畳んだ説明の中に一致があれば開いて見せる（ユーザ判断）。
    /// 畳んだ中身は画面に作られていないので、開かないと探しようがない。開いたものは開いたままにする
    /// （閉じ直すと、印を付けた場所が消える）
    /// </summary>
    public void RevealMatches(string text)
    {
        var compare = System.Globalization.CultureInfo.CurrentCulture.CompareInfo;
        foreach (var section in Sections.Where(section =>
                     !section.IsOpen && compare.IndexOf(section.Text, text, Views.FindInPage.Options) >= 0))
        {
            section.IsOpen = true;
        }

        OnPropertyChanged(nameof(ToggleAllSectionsText));
    }

    /// <summary>取り込みの③が済んだと主画面から知らされた。塞いでいた操作を開ける。</summary>
    public void RefreshEditLock()
    {
        OnPropertyChanged(nameof(IsEditLocked));
        OnPropertyChanged(nameof(EditButtonTip));
        RelayCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// 編集画面の中に入れたときの、開き直しの受け口（ユーザ判断：編集画面でも商品ページと同じ操作をする）。
    /// 取り直し・ファイルやフォルダを外した・IDを変えた後、商品ページなら画面ごと開き直すが、
    /// 編集画面では画面を移らずに編集の中で読み直す。null（商品ページ）なら今まで通り商品ページを開き直す。
    /// 引数は開き直した商品。商品が消えたときは null。
    /// </summary>
    public Action<ItemRecord?>? Replaced { get; set; }

    /// <summary>
    /// 組み込んだ持ち主が、このページをまだ出しているか。false なら開き直しが済んでも帯で知らせる。
    /// </summary>
    /// <remarks>
    /// <see cref="Replaced"/> を渡すと持ち主が差し替えを引き受けるので、単独の商品ページと違って
    /// 「離れた後に済んだ」ことが帯に出ていなかった（取り直しを待つ間に別の行・別の画面へ移ると、済んだことに気付けない）。
    /// 見えているかは持ち主にしか分からないので問い合わせる。null（編集画面）は今までどおり知らせない
    /// （編集画面は順番の中で読み直すので、前の商品の知らせを出すと次の商品の編集中に割り込む）。
    /// </remarks>
    public Func<bool>? IsShownByOwner { get; set; }

    /// <summary>
    /// 「使う」操作（Unityへ送る・展開して開く）を出すか。編集画面では出さない（ユーザ判断：
    /// 編集画面はJSONに関わる操作と確かめたいものを見せる所。その商品に何をしたいかを網羅するのは商品ページ）。
    /// </summary>
    public bool ShowsUseActions { get; }

    /// <summary>
    /// フォルダビューの右側に組み込んだとき（ユーザ判断：商品ページをそのまま右に組み込む）。
    /// 戻るを隠し、左右の列を幅に合わせる（改変の画面に改変の画面を組み込んだのと同じ）。
    /// </summary>
    public bool IsEmbedded { get; init; }

    /// <summary>戻るを出すか。組み込みのときと、戻る先が無いときは出さない。</summary>
    public bool ShowsBack => !IsEmbedded && _main.CanGoBack;

    /// <summary>本文の幅の下限。これより狭い入れ物では、本文が横に送れる。</summary>
    /// <remarks>
    /// 単独の画面では、左の列の最小（260）＋右の列の最小320＋余白と内側の余白80。
    /// 覚えた左の幅（既定660・最大1100）で下限を決めていたときは、窓が狭いと右が約130pxまで潰れた。
    /// 今は覚えた幅を窓に合わせて頭打ちにする（PaneGrid）ので、下限は縮めきった形で決める
    /// </remarks>
    public double BodyMinWidth => MinBodyWidth(IsEmbedded, LeftPane.MinPixels);

    /// <summary>
    /// 組み込んだとき（フォルダビューの右・改変の画面の右）の下限は、左の列の最小＋右の列の最小（320。ItemView.xaml の列の MinWidth）
    /// ＋本文の左右の余白（20×2）ちょうど。組み込む側の欄は 360 まで狭くなるので、単独の画面の下限（左の最小＋400）を当てると
    /// 縮められる所まで縮めずに横へ送らせることになる。
    /// 前は 0（下限なし）にしていた。列の最小の合計より狭い入れ物では、列は最小の幅のまま入れ物からはみ出し、
    /// 横に送る棒も出ないので、右の列（名前・価格・ローカルファイル）が切れたまま届かなかった。
    /// 改変の詳細で入れた直し（<see cref="ModificationViewModel.MinBodyWidth"/>）と同じ考え方。
    /// 単独の画面の 400 は前からの値（右の最小と余白に、40 のゆとり）。
    /// </summary>
    internal static double MinBodyWidth(bool embedded, double leftMin) => leftMin + (embedded ? 320 + 40 : 400);

    private PaneColumn? _leftPane;

    /// <summary>
    /// 左の列（ギャラリーと説明）。ドラッグで幅を変えられる（ユーザ判断）。
    /// フォルダビューに組み込んだときも動かせる（ユーザ指示：前は決め打ちの割合で動かせなかった）。
    /// 右側は窓より狭いので、組み込んだときは別の鍵（既定と範囲が小さい）で覚える
    /// </summary>
    public PaneColumn LeftPane => _leftPane ??= CreateLeftPane();

    /// <summary>組み込んだときに左の列の幅を覚える鍵。組み込む画面ごとに広さが違うので分ける（既定はフォルダビュー）。</summary>
    public string EmbeddedPaneKey { get; init; } = "folder.item.left";

    private PaneColumn CreateLeftPane()
    {
        var pane = new PaneColumn(_services.PaneWidths, IsEmbedded ? EmbeddedPaneKey : "item.left");
        pane.PropertyChanged += (_, _) => OnPropertyChanged(nameof(BodyMinWidth));
        return pane;
    }

    /// <summary>開き直す。編集画面に入っていれば持ち主に任せ、商品ページなら画面ごと作り直す。</summary>
    /// <param name="awayText">このページを離れていたときに下の帯へ出す文。null なら「更新しました」。</param>
    /// <remarks>
    /// **このページがもう出ていなければ、画面を差し替えない。**取り直しは BOOTH の順番を待つので、
    /// 待つ間に別の画面へ移れる。前はそこへ商品ページを引き戻し、今いた画面は履歴に積まれず消えていた。
    /// 離れていたら帯で知らせるだけにする（登録し終えた商品の知らせと同じ考え方）。
    /// 組み込んだときの確かめは持ち主（<see cref="Replaced"/> を渡した画面）がする。
    /// </remarks>
    private void ReplaceSelf(ItemRecord? updated, string? awayText = null)
    {
        // 検索の一覧は読み込んだ写しを持っている。取り直し・フォルダの登録を外す・外したファイルを戻すの結果は、
        // 知らせないと全件の読み直しまでカードと所持・容量の絞り込みに出ない。
        // ここは開き直すどの道も通るので、1か所で知らせる。消えた商品は、呼ぶ側が全件を読み直してある
        if (updated is not null)
        {
            _main.Search.NoteItemChanged(updated);
        }

        if (Replaced is { } replaced)
        {
            // 知らせるかは差し替えの前に聞く（持ち主が差し替えると、このページは出ていないことになる）。
            // 持ち主には知らせた後も渡す：木の読み直しや手元の控えの更新は、見えていなくても要る
            if (updated is not null && IsShownByOwner is { } isShown && !isShown())
            {
                _main.NoteItemChangedAway(updated, awayText ?? $"「{updated.DisplayName}」を更新しました。");
            }

            replaced(updated);
            return;
        }

        if (!ReferenceEquals(_main.CurrentViewModel, this))
        {
            // 消えた商品は開く先が無いので知らせない（検索の一覧からは読み直しで消えている）
            if (updated is not null)
            {
                _main.NoteItemChangedAway(updated, awayText ?? $"「{updated.DisplayName}」を更新しました。");
            }

            return;
        }

        if (updated is not null)
        {
            _main.ReplaceItem(updated);
        }
        else
        {
            // 登録を外した商品のページは履歴に積まない（取り直し・IDの付け替えと同じ扱い）。
            // 積むと、直後の「戻る」が無いものへ戻ろうとして更にもう1つ前へ飛ぶ
            _main.ReplaceWithSearch();
        }
    }

    public RelayCommand OpenInExplorerCommand { get; }

    /// <summary>いま出ている画像に役割を付ける。3つで固定</summary>
    public RelayCommand SetRoleBoothCommand { get; }

    public RelayCommand SetRoleModifiedCommand { get; }

    public RelayCommand SetRoleOtherCommand { get; }

    /// <summary>
    /// お気に入りの星。
    /// 保存は検索のカードと同じ道（お気に入りの項目だけを書く）なので、その間の取り込みや検出の書き込みを潰さない。
    /// </summary>
    public bool IsFavorite => Item.Local.IsFavorite;

    public string FavoriteGlyph => IsFavorite ? "★" : "☆";

    public string FavoriteTip => IsFavorite ? "お気に入りから外す" : "お気に入りに追加";

    private RelayCommand? _toggleFavoriteCommand;

    public RelayCommand ToggleFavoriteCommand => _toggleFavoriteCommand ??= new RelayCommand(() => ToggleFavoriteAsync().Forget());

    private async Task ToggleFavoriteAsync()
    {
        var next = !IsFavorite;
        SetFavorite(next);

        var result = await _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.SaveItemLocal(
            Item.Id, Item.Local with { IsFavorite = next }, Core.Models.LocalOwners.Favorite));

        if (result is Core.Commands.CommandResult.Failed)
        {
            // 書けなかったら戻す。付いたように見えて次に開くと消えている、を起こさない
            SetFavorite(!next);
            return;
        }

        // 検索の一覧は読み込んだ写しを持っている。戻ったときに古い星が出ないよう知らせる
        _main.Search.NoteFavoriteChanged(Item.Id, next);
    }

    /// <summary>
    /// 対応アバターの札から、そのアバターを開く（ユーザ判断）。
    /// 手元に持っていればその商品ページ（戻るとこの商品へ）、持っていなければアバター画面でそのアバターを選んだ状態。
    /// 外の BOOTH へは飛ばさない（作者名からショップへ行くのと同じく、アプリの中で完結させる）。
    /// </summary>
    private async Task OpenAvatarAsync(string avatarItemId)
    {
        var avatar = await _services.Store.Items.LoadAsync(avatarItemId);
        if (avatar is null)
        {
            _main.ShowAvatar(avatarItemId);
            return;
        }

        _main.ShowItem(avatar);
    }

    private void SetFavorite(bool value)
    {
        Item = Item with { Local = Item.Local with { IsFavorite = value } };
        OnPropertyChanged(nameof(IsFavorite));
        OnPropertyChanged(nameof(FavoriteGlyph));
        OnPropertyChanged(nameof(FavoriteTip));
    }

    /// <summary>zipの中の <c>.unitypackage</c> をUnityへ送る。</summary>
    public RelayCommand SendToUnityCommand { get; }

    public RelayCommand SendToUnityWithRecordCommand { get; }

    /// <summary>unitypackage の入り先を、いま開いている Unity のプロジェクトタブで示す（入っていなければ言うだけ）。</summary>
    public RelayCommand SelectInUnityCommand { get; }

    /// <summary>手で Unity へ置いた画像を示す（画像は行ごとに「Unity ▾」を持たないので、ファイルの欄に1つ）。</summary>
    public RelayCommand SelectImageInUnityCommand { get; }

    public bool HasSelectableImage => CardMenuState.HasSelectableImage(Item);

    public RelayCommand AddToModificationCommand { get; }

    /// <summary>見つからないファイルの札から、取り込みへ。移した先のフォルダを取り込むと付け直す。</summary>
    public RelayCommand ShowImportCommand => _main.ShowImportCommand;

    public RelayCommand OpenModificationCommand { get; }

    public RelayCommand UnregisterFolderCommand { get; }

    /// <summary>
    /// フォルダの紐付けを解除する。ファイルには触らない。
    /// zipを後から手に入れると、展開先は自動で対象外になるが登録は残り、容量が二重に乗る。
    /// 外す前の記録のまま戻せるので窓で聞かず、下の帯に［戻す］を出す（点検 S6）。
    /// </summary>
    private async Task UnregisterFolderAsync(string? folderPath)
    {
        if (folderPath is null)
        {
            return;
        }

        var itemId = Item.Id;
        var record = Item.Local.LocalFolders.FirstOrDefault(folder => string.Equals(
            System.IO.Path.TrimEndingDirectorySeparator(folder.Path),
            System.IO.Path.TrimEndingDirectorySeparator(folderPath),
            StringComparison.OrdinalIgnoreCase));
        var result = await _services.Commands.ExecuteAsync(new UiCommand.UnregisterFolder(itemId, folderPath));

        var reloaded = await _services.Store.Items.LoadAsync(itemId);
        if (reloaded is not null)
        {
            ReplaceSelf(reloaded);
        }

        // 帯は置き換えた後に出す（開いている画面が替わると帯は消える）。戻す処理はこのページを掴まず、今開いている同じ商品の画面を読み直す
        if (result is CommandResult.ItemSaved && record is not null)
        {
            _main.NoteUndoable(
                $"「{System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(folderPath))}」の登録を外しました。",
                "フォルダの登録を戻す",
                async () =>
                {
                    var restored = await _services.Commands.ExecuteAsync(new UiCommand.RestoreFolder(itemId, record));
                    if (restored is CommandResult.Failed failed)
                    {
                        Services.Notice.Show(failed.Message, "フォルダの登録を戻す");
                    }

                    _main.NoteItemsChangedBySubWindow([itemId]);
                });
        }
    }

    public RelayCommand DetachFileCommand { get; }

    /// <summary>灰色の行（外したファイル）をこの商品に戻す（ユーザ判断）。</summary>
    public RelayCommand ReattachFileCommand { get; }

    /// <summary>古い版の行を記録から消す。</summary>
    public RelayCommand ForgetOldVersionCommand { get; }

    /// <summary>
    /// 古い版の記録を片付ける。窓で聞かない：消すのはもうどこにも無いファイルの記録だけで、ディスクにも新しい版にも触らない。
    /// 最後の1行でも聞かない（商品の情報は残り、古い版はもう所持していない物）。
    /// </summary>
    private async Task ForgetOldVersionAsync(LocalFileRow? row)
    {
        if (row is null)
        {
            return;
        }

        var result = await _services.Commands.ExecuteAsync(new UiCommand.ForgetOldVersion(Item.Id, row.Hash));
        if (result is CommandResult.Failed failed)
        {
            FilesNotice.Warn(failed.Message);
        }

        if (await _services.Store.Items.LoadAsync(Item.Id) is { } reloaded)
        {
            // 「見つかりません」の印は古い版を数えないので、検索の写しは片付けで変わらないが、行の数と容量の写しを揃える
            _main.Search.NoteItemChanged(reloaded);
            ReplaceSelf(reloaded);
        }
    }

    private async Task ReattachFileAsync(LocalFileRow? row)
    {
        if (row is null)
        {
            return;
        }

        var result = await _services.Commands.ExecuteAsync(new UiCommand.ReattachFile(Item.Id, row.Hash));
        if (result is CommandResult.Failed failed)
        {
            FilesNotice.Warn(failed.Message);
            return;
        }

        // 未確定が1件減るので、ナビの件数を数え直す
        _main.RefreshBadges();

        var reloaded = await _services.Store.Items.LoadAsync(Item.Id);
        if (reloaded is not null)
        {
            ReplaceSelf(reloaded);
        }
    }

    /// <summary>
    /// ファイルをこの商品から外して未確定へ戻す。間違って紐付いたものを直す唯一の道。
    ///
    /// **IDを書き換える形にはしない。**商品IDはファイル名にもフォルダ名にもなっていて、
    /// 対応アバターの宣言など他所からも参照されている。書き換えると参照が迷子になる。
    /// 「このファイルの行き先が違う」が本当にやりたいことなので、ファイルの側を動かす。
    /// </summary>

    /// <summary>
    /// 商品まるごとを別のIDへ移す。
    ///
    /// **「この商品から外す」とは別の操作。**あちらは*ファイル*を動かすもので、
    /// こちらは*商品ごと*を動かすもの。同じボタンに畳むと、押した結果が
    /// 「メモが残る／残らない」で変わることになる。
    ///
    /// 何が移って何が移らないかは、下見の画面で全部出してから押させる。
    /// </summary>
    /// <param name="search">開いてすぐ自動検索を始めるか（商品ページの「同じ商品をBOOTHで探す」）。</param>
    /// <param name="prefillToId">窓の欄に先に入れておく移す先のID（通知の「もう一度操作する」）。下見はまだ取らない。</param>
    internal async Task ChangeIdAsync(bool search = false, string? prefillToId = null)
    {
        var model = new ChangeItemIdDialogViewModel(_services, Item.Id, Item.DisplayName, ReplacementClues.From(Item));
        if (prefillToId is not null)
        {
            model.IdInput = prefillToId;
        }

        // 窓を出す前に始める。窓は開いている間ずっと結果を待つので、進み具合はそのまま窓に出る
        if (search)
        {
            model.SearchCommand.Execute(null);
        }

        if (!model.Ask() || model.Plan is null)
        {
            return;
        }

        var toId = model.ToId;
        var result = await _services.Commands.ExecuteAsync(
            new UiCommand.ChangeItemId(Item.Id, toId, model.SkippedPurchases));

        if (result is CommandResult.Failed failed)
        {
            IdNotice.Warn(failed.Message);
            return;
        }

        // 元の商品が消えて件数が変わるので、一覧を読み直す。
        // 読み直さないと、ナビの件数と検索の一覧が消えたはずの商品を数え続ける
        await _main.ReloadLibraryAsync();

        // 移した先の商品で開き直す。元の商品はもう無いので、ここに残せない
        // （編集画面なら、編集の順番の中の商品を移した先に差し替える）
        ReplaceSelf(await _services.Store.Items.LoadAsync(toId));
    }
    /// <summary>
    /// 「この商品から外す」の確かめの本文。聞くのはほかの商品にも付けている時だけで、未確定ではなくそちらに残ることと、戻し方を言う
    /// （ほかの商品が持つ間は「この商品に戻す」が通らないので、［追加…］で選び直して「両方に付ける」）。
    /// </summary>
    internal static string DetachQuestion(string fileName, IReadOnlyList<string> otherHolderNames)
    {
        var who = otherHolderNames.Count == 1
            ? $"「{otherHolderNames[0]}」"
            : $"「{otherHolderNames[0]}」ほか {otherHolderNames.Count - 1} 件の商品";
        return $"{fileName} をこの商品から外します。\n\n"
            + $"ファイルは削除しません。{who}には登録されたまま残ります。\n"
            + $"戻すときは「追加…」でファイルを選び、「{(otherHolderNames.Count == 1 ? "両方に付ける" : "すべてに付ける")}」を押します。";
    }

    private async Task DetachFileAsync(LocalFileRow? row)
    {
        if (row is null)
        {
            return;
        }

        // ほかの商品にも付けている（両方に付けた）ファイルは未確定に戻らない（shared-files.md）。行き先を言い分ける。
        // 持ち主は検索の写しで見る（画面のスレッドで取り出す。命令は錠の中の今の値でもう一度見る）
        var otherHolders = _main.Search.SnapshotItems()
            .Where(other => other.Id != Item.Id && other.Local.AttachedFiles.Any(
                file => string.Equals(file.Hash, row.Hash, StringComparison.OrdinalIgnoreCase)))
            .Select(other => other.DisplayName)
            .ToList();
        // 外した行は灰色で残り、その行の「この商品に戻す」で戻せるので聞かない（点検 S6）。
        // ほかの商品にも付いているファイルだけは、その行から戻せない（ReattachFile は OwnedElsewhere で断る）ので、戻し方を言って聞く
        if (otherHolders.Count > 0)
        {
            var answer = Services.Notice.Show(
                DetachQuestion(row.FileName, otherHolders),
                "この商品から外す",
                System.Windows.MessageBoxButton.OKCancel,
                System.Windows.MessageBoxImage.Question,
                System.Windows.MessageBoxResult.Cancel, labels: new(Yes: "外す"));

            if (answer != System.Windows.MessageBoxResult.OK)
            {
                return;
            }
        }

        // 手元に何も無くなるときだけ、商品を残すか聞く。
        // まだ他が残っていれば所持のままなので、聞くことが無い
        var deleteWhenEmpty = false;
        var hideWhenEmpty = false;
        // 古い版の行は持ち物に数えない（所持の答えと同じ。⑤-B）。古い版だけが残る外し方も最後のファイルとして聞く
        if (LocalFiles.Count(file => !file.IsDetached && !file.IsOldVersion) == 1 && LocalFolders.Count == 0)
        {
            // 「はい／いいえ」は本文と対応を覚えないと押せない。ボタンに何が起きるかを名乗らせる（ユーザ指示）。
            // **非表示で残すのを勧め、削除は特別な操作にする**（ユーザ判断）——残せば外した印も残り、
            // 次の取り込みで同じ商品が作り直されない。削除すると印も消え、再取り込みの対象になる
            var choice = Views.ChoiceDialog.Ask(
                "商品を残しますか",
                "これが最後のファイルです。この商品をどうしますか？",
                "「非表示にして残す（おすすめ）」\n検索に表示しなくなります。「隠したもの」から戻せます。\n\n"
                + "「残す」\n商品の情報をそのまま残します。\n\n"
                + "「完全に削除」\nメモやユーザータグも削除します。元に戻せません。次の取り込みで、また登録されることがあります。",
                "非表示にして残す（おすすめ）",
                "残す",
                "完全に削除");

            if (choice == Views.ChoiceDialogResult.Cancel)
            {
                return;
            }

            hideWhenEmpty = choice == Views.ChoiceDialogResult.First;
            deleteWhenEmpty = choice == Views.ChoiceDialogResult.Third;
        }

        var result = await _services.Commands.ExecuteAsync(
            new UiCommand.DetachFile(Item.Id, row.Hash, deleteWhenEmpty));

        if (result is CommandResult.FileDetached { Outcome: Core.Services.DetachOutcome.ItemDeleted })
        {
            // 開いていた商品が消えたので、戻る先は検索（編集画面なら次の商品へ）。一覧からも消えている必要がある
            await _main.ReloadLibraryAsync();
            ReplaceSelf(null);
            return;
        }

        // 「非表示にして残す」：外した後で、非表示の印だけを書く（ほかの項目は保存の直前に読み直したものが残る）。
        // 検索の一覧は写しを持っているので読み直す（読み直さないと、非表示にした商品が一覧に残る）
        if (hideWhenEmpty
            && result is CommandResult.FileDetached { Outcome: Core.Services.DetachOutcome.ItemNowEmpty }
            && await _services.Store.Items.LoadAsync(Item.Id) is { } emptied)
        {
            await _services.Commands.ExecuteAsync(new UiCommand.SaveItemLocal(
                Item.Id, emptied.Local with { IsHidden = true }, LocalOwners.Visibility));
            await _main.ReloadLibraryAsync();
        }

        // 未確定が1件増えるので、ナビの件数を数え直す
        _main.RefreshBadges();

        var reloaded = await _services.Store.Items.LoadAsync(Item.Id);
        if (reloaded is not null)
        {
            ReplaceSelf(reloaded);
        }
    }

    public RelayCommand SelectImageCommand { get; }

    /// <summary>この商品の画像を行列の先頭で取る。未取得があるときだけ押せる。</summary>
    public RelayCommand FetchImagesCommand { get; }

    public ObservableCollection<GalleryImage> Images { get; } = [];

    /// <summary>一覧に出す枠。画像に「足す」枠を1つ足したもの。</summary>
    public ObservableCollection<GalleryImage> GalleryTiles { get; } = [];

    /// <summary>小さな絵の並びを畳んでいるか（<see cref="IGalleryHost"/>。次に起動した時まで覚える）。</summary>
    public bool GalleryTilesFolded
    {
        get => _services.PaneWidths.IsCollapsed(GalleryFoldKey.Tiles);
        set
        {
            if (GalleryTilesFolded != value)
            {
                _services.PaneWidths.SetCollapsed(GalleryFoldKey.Tiles, value);
                OnPropertyChanged();
            }
        }
    }

    public ObservableCollection<VariationRow> Variations { get; } = [];

    private static bool s_variationsExpanded = true;

    /// <summary>
    /// バリエーションの欄を開いているか（ユーザ判断：「アイテムのバリエーションは折り畳めるべき」）。
    /// 種類の多い商品では欄が縦に長く伸び、下の対応アバターや属性まで遠くなる。
    /// 商品を移っても保つ（アプリを閉じるまで。ローカルファイル・編集画面の購入した欄と同じ）
    /// </summary>
    public bool IsVariationsExpanded
    {
        get => s_variationsExpanded;
        set
        {
            if (s_variationsExpanded != value)
            {
                s_variationsExpanded = value;
                OnPropertyChanged(nameof(IsVariationsExpanded));
                OnPropertyChanged(nameof(VariationsToggleName));
            }
        }
    }

    /// <summary>
    /// 欄を開閉する三角の、読み上げ・自動操作での名前。**押すと起きることを言う**（「すべて折りたたむ／すべて開く」と同じ）。
    /// 前は開いていても閉じていても「バリエーションを開く」で、開いている欄で読むと逆の意味になった（ユーザ判断）。
    /// 開閉そのものは、切り替えのボタンの入・切としても出ている（入＝開いている）
    /// </summary>
    public string VariationsToggleName => ToggleName("バリエーション", IsVariationsExpanded);

    /// <summary>欄を開閉する三角の名前。ほかの欄（ローカルファイル）と語を揃えるために1か所で作る。</summary>
    internal static string ToggleName(string section, bool expanded) => expanded ? $"{section}を折りたたむ" : $"{section}を広げる";

    /// <summary>見出しの右に出す数。畳んでいても何件あるかは分かるように。</summary>
    public string VariationsCountText => $"{Variations.Count(row => !row.IsNoticeOnly)} 件";

    public ObservableCollection<LocalFileRow> LocalFiles { get; } = [];

    public string Name => Item.DisplayName;

    public string ShopName => Item.ShopName ?? "(ショップ不明)";

    public string ShopSubdomain => Item.ShopSubdomain ?? string.Empty;

    /// <summary>ショップをユーザが入れたか。観測と入力の区別を隠さない。</summary>
    public bool HasUserShop => Item.HasUserShop;

    /// <summary>
    /// 自分で入れたショップであることを示す1行。
    /// BOOTHのショップに結び付いているなら、そちらの店であることも言う。
    /// </summary>
    public string UserShopNotice => Item.Local.Shop is { IsOnBooth: true } shop
        ? $"BOOTHの {shop.Subdomain} に自分で紐付けたショップです"
        : "このショップ名は自分で入れたものです";

    /// <summary>
    /// 分類。ユーザが入れたものを優先する。親は同梱の表から引く
    /// （ユーザには子の名前しか入れさせないので、こちらで補う）。
    /// </summary>
    public string CategoryText => _services.Categories.TextFor(Item.Local.Category, Item.Booth.Category);

    /// <summary>分類をユーザが入れたか。観測と入力の区別を隠さない。</summary>
    public bool HasUserCategory => Item.HasUserCategory;

    public string IdText => $"ID {Item.Id}";

    /// <summary>
    /// 商品IDを写す。**IDそのものだけを写す**——「ID 12345」ごと写しても貼れない。
    ///
    /// 統合先の指定をIDやBOOTHのリンクで行うので、その商品のIDを
    /// 手で書き写さずに取り出せる必要がある。UI要素は増やさず、
    /// 出ているIDそのものを押せるようにした。
    /// </summary>
    public string IdCopyTip => Item.IsLocalOnly
        ? "クリックすると仮のIDをコピーします。右クリックでIDを変えられます"
        : "クリックすると商品IDをコピーします。右クリックでIDを変えられます";

    /// <summary>
    /// BOOTHに無い商品として登録したもの。**BOOTHへは問い合わせない。**
    /// 商品ページに常設で出す——登録時に言うだけでは、半年後に
    /// 「なぜこの商品だけ情報が増えないのか」の理由が思い出せない。
    /// </summary>
    public bool IsLocalOnly => Item.IsLocalOnly;

    /// <summary>名前をユーザが付けたか。観測と入力の区別を隠さない。</summary>
    public bool HasUserName => Item.Local.DisplayName is { Length: > 0 };

    /// <summary>
    /// ユーザが名付けたことを示す1行。BOOTHの名前も取れているなら並べて出す
    /// （どちらの名前で覚えていても辿り着けるように）。
    /// </summary>
    public string UserNameNotice => Item.Booth.Name is { Length: > 0 } booth
        ? $"この名前は自分で付けたものです。BOOTHでの名前は「{booth}」"
        : "この名前は自分で付けたものです";

    /// <summary>
    /// BOOTHで見つからなくなった商品（販売終了の印。一度も取れていない物も）。作者が消して新しいIDで出し直したことがあるので、
    /// 探す道（「同じ商品をBOOTHで探す」→「IDを変える」の自動検索）を添える（ユーザ判断）。
    /// **仮IDの商品には出さない**：もともとBOOTHに無い物として登録していて「見つからなくなった」のではない。
    /// 本物のIDを探すなら「IDを変える」の窓に同じ自動検索がある
    /// </summary>
    public bool ShowsNotFoundOnBooth => !Item.IsLocalOnly && Item.Local.IsDelisted;

    public string NotFoundOnBoothNotice => Item.Booth.WasEverFetched
        ? "BOOTHでこの商品が見つかりません。販売終了か、非公開になっています。"
        : "BOOTHでこの商品が見つかりません。登録してから一度も情報を取得できていません。";

    /// <summary>「同じ商品をBOOTHで探す」。押すと「IDを変える」の窓を開き、自動検索を始める。</summary>
    public RelayCommand FindOnBoothCommand { get; }

    public string LocalOnlyNotice
        => $"BOOTHに無い商品として、仮のID {Item.Id} で登録しています。BOOTHからは情報を取得しません。";

    public string PublishedText => Item.Booth.PublishedAt is null
        ? string.Empty
        : $"公開 {Item.Booth.PublishedAt:yyyy-MM-dd}";

    public string WishText => $"♡ {Item.Booth.WishListsCount:N0}";

    public IReadOnlyList<string> Tags => Item.Booth.Tags;

    /// <summary>BOOTHのタグの見出しに添える件数。畳んでいても何件あるかは分かるように。</summary>
    public string BoothTagsCountText => $"（{Tags.Count}）";

    private ChipStrip<string>? _tagStrip;

    /// <summary>
    /// 並べるタグの札（ユーザ指示：多い商品を開くのが遅い）。畳んでいる間は作らず、
    /// 多い商品は最初の一部と「残り n 件を表示」だけ。作った札は隠すだけで捨てない（<see cref="ChipStrip{TSource}"/>）。
    /// BOOTHのタグはこの画面を開いている間は変わらないので、最初に見られたときに1回だけ組む
    /// </summary>
    public ObservableCollection<object> TagTiles
    {
        get
        {
            if (_tagStrip is null)
            {
                _tagStrip = ChipLists.TagStrip();
                _tagStrip.Reset(Tags, IsBoothTagsExpanded, showAll: false);
            }

            return _tagStrip.Tiles;
        }
    }

    /// <summary>
    /// BOOTHのタグを開いているか（ユーザ指示：多過ぎる商品があるので畳める）。
    /// 商品ページと編集画面で共通で、商品を移っても保つ（<see cref="SectionFolds"/>）。
    /// </summary>
    public bool IsBoothTagsExpanded
    {
        get => SectionFolds.BoothTagsExpanded;
        set
        {
            if (SectionFolds.BoothTagsExpanded != value)
            {
                SectionFolds.BoothTagsExpanded = value;
                OnPropertyChanged(nameof(IsBoothTagsExpanded));

                // 畳んでいる間は札を作らない。開いたときに作る。畳んでも作った札は捨てない
                _tagStrip?.SetExpanded(value);
            }
        }
    }

    public IReadOnlyList<UserTagAssignment> UserTags => Item.Local.UserTags;

    public bool HasUserTags => Item.Local.UserTags.Count > 0;

    private IReadOnlyList<string>? _userTagChips;

    /// <summary>
    /// ユーザータグの札（ユーザ判断「商品ページでは既定で全て出す」）。前は大分類だけで、小分類は持っていても出していなかった。
    /// 札は「大分類 / 小分類」の1枚にし、小分類の無い大分類は大分類だけ（おすすめで決めた。1枚の札だけで、どの大分類の小分類かが読める）
    /// </summary>
    public IReadOnlyList<string> UserTagChips => _userTagChips ??= UserTagLabels(Item.Local.UserTags);

    internal static IReadOnlyList<string> UserTagLabels(IEnumerable<UserTagAssignment> tags)
        => tags.SelectMany(tag => (tag.Subs ?? []).Count == 0
                ? [tag.Top]
                : tag.Subs!.Select(sub => $"{tag.Top} / {sub}"))
            .ToList();

    /// <summary>見出しに添える札の数。畳んでいても何枚あるかは分かるように（BOOTHのタグと同じ）。</summary>
    public string UserTagsCountText => $"（{UserTagChips.Count}）";

    /// <summary>
    /// ユーザータグの欄を開いているか（BOOTHのタグと揃えて畳める。既定は開く）。
    /// 開け閉めは BOOTH のタグと同じく、商品ページと編集画面で共通にし、商品を移っても保つ（<see cref="SectionFolds"/>）
    /// </summary>
    public bool IsUserTagsExpanded
    {
        get => SectionFolds.UserTagsExpanded;
        set
        {
            if (SectionFolds.UserTagsExpanded != value)
            {
                SectionFolds.UserTagsExpanded = value;
                OnPropertyChanged(nameof(IsUserTagsExpanded));
            }
        }
    }

    /// <summary>
    /// 属性の欄を開いているか（ユーザ指示：ほかの欄と同じ三角で畳める。既定は開く）。
    /// 開け閉めはユーザータグと同じく、商品を移っても保つ（<see cref="SectionFolds"/>）
    /// </summary>
    public bool IsAttributesExpanded
    {
        get => SectionFolds.AttributesExpanded;
        set
        {
            if (SectionFolds.AttributesExpanded != value)
            {
                SectionFolds.AttributesExpanded = value;
                OnPropertyChanged(nameof(IsAttributesExpanded));
            }
        }
    }

    /// <summary>見出しに添える数。畳んでいても何個あるかは分かるように（ユーザータグと同じ）。</summary>
    public string AttributesCountText => $"（{Attributes.Count}）";

    /// <summary>
    /// 商品説明のh2セクション。
    ///
    /// **長すぎることがある**（Wendyは説明だけで画面を6枚ぶん流れる）ので、
    /// セクションごとに畳める。既定は全部開いた状態。
    /// </summary>
    public IReadOnlyList<SectionRow> Sections { get; private set; } = [];

    /// <summary>今のページの見出し（<see cref="Sections"/> から BOOTH で消えた見出しの行を除いた物）。</summary>
    private readonly IReadOnlyList<SectionRow> _pageSections;

    /// <summary>
    /// 1つずつ押さずにまとめて畳む／開く。
    ///
    /// 見出しだけ見て目当てを探したい場面と、通して読みたい場面の両方がある。
    /// いま1つでも開いていれば「すべて畳む」、全部畳んでいれば「すべて広げる」（「開く」は「Unityを開く」と取り違える。ユーザ判断）。
    /// </summary>
    public RelayCommand ToggleAllSectionsCommand { get; }

    /// <summary>見出しを押して1つだけ畳む／開く。</summary>
    public RelayCommand ToggleSectionCommand { get; }

    /// <summary>見出しの右クリック「段落をコピー」。見出しの文字と本文を改行でつないで写す（ユーザ指示）。</summary>
    public RelayCommand CopySectionCommand { get; }

    public string ToggleAllSectionsText => Sections.Any(section => section.IsOpen)
        ? "すべて折りたたむ"
        : "すべて広げる";

    private void ToggleAllSections()
    {
        // 1つでも開いていれば畳む側に寄せる。「全部開く」を押したのに
        // 半分閉じたままになるのを避ける
        var open = Sections.Any(section => section.IsOpen);
        foreach (var section in Sections)
        {
            section.IsOpen = !open;
        }

        OnPropertyChanged(nameof(ToggleAllSectionsText));
    }

    public bool HasSections => Item.Booth.H2Sections.Count > 0;

    public string? Description => Item.Booth.Description;

    public bool HasDescription => !string.IsNullOrWhiteSpace(Item.Booth.Description);

    public string? Memo => Item.Local.Memo;

    public bool HasMemo => !string.IsNullOrWhiteSpace(Item.Local.Memo);

    private string _memoDraft = string.Empty;
    private string _memoSaveText = string.Empty;
    private MemoAutoSave<string>? _memoSave;

    /// <summary>
    /// 商品のメモ。**ここで書けて、押さずに残る**（ユーザ判断）。
    /// 前は編集画面でしか書けず、しかもそこだけ「保存して次へ」で書く手動保存で、
    /// ほかのメモ（分類・属性・アバター・改変・ショップ）と作法が違っていた。
    /// 編集画面の中に入れているときは出さない（同じ物を2か所で書かせない）。
    /// </summary>
    /// <summary>メモの欄を出すか（編集画面の中に入れているときは出さない）。</summary>
    public bool ShowsMemoEditor { get; }

    public string MemoDraft
    {
        get => _memoDraft;
        set
        {
            if (SetField(ref _memoDraft, value ?? string.Empty))
            {
                // 打っている間は待ち、止まってから1回書く（ほかのメモと同じ 0.8 秒）
                MemoSaveText = "書いています…";
                (_memoSave ??= new MemoAutoSave<string>(SaveMemoAsync, MemoSaveWaitForTest)).Edited(Item.Id, _memoDraft);
            }
        }
    }

    /// <summary>
    /// 保存できているかを出す（ユーザ判断）。押さずに書く欄は、
    /// **書けたのかどうかが画面から分からない**（0.8 秒待つので、打ってすぐ閉じると落ちる）。
    /// </summary>
    public string MemoSaveText
    {
        get => _memoSaveText;
        private set
        {
            if (SetField(ref _memoSaveText, value))
            {
                OnPropertyChanged(nameof(HasMemoSaveText));
            }
        }
    }

    public bool HasMemoSaveText => MemoSaveText.Length > 0;

    /// <summary>打った時点の文を書く（<see cref="MemoAutoSave{TOwner}"/>）。この画面は商品1つの物なので、持ち主はいつも同じ商品。</summary>
    private async Task SaveMemoAsync(string itemId, string text)
    {
        var memo = text.Trim();
        var result = await _services.Commands.ExecuteAsync(new UiCommand.SaveItemLocal(
            itemId,
            Item.Local with { Memo = memo.Length == 0 ? null : memo },
            LocalOwners.ItemPageMemo));

        MemoSaveText = result is CommandResult.Failed failed ? failed.Message : "保存しました。";
        Interlocked.Increment(ref _memoSaves);

        if (await _services.Store.Items.LoadAsync(Item.Id) is { } saved)
        {
            // 打っている間に外で書き換わっていたら、書き終えた今、開き直して映す（まだ打ち足していれば次の保存まで待つ）
            if (_changedOutside && _memoDraft.Trim() == (saved.Local.Memo ?? string.Empty)
                && (ReferenceEquals(_main.CurrentViewModel, this) || Replaced is not null))
            {
                _changedOutside = false;
                ReplaceSelf(saved);
                return;
            }

            Item = saved;
            OnPropertyChanged(nameof(Memo));
            OnPropertyChanged(nameof(HasMemo));
            _main.Search.NoteItemChanged(saved);
        }
    }

    /// <summary>
    /// メモを書いた回数。外の変更で開き直す側が、読んでいる間に書き終えたかを見て、
    /// 書き終えていれば読み直す（読んだ記録が保存より古いまま開き直すと、メモ欄が空になる）。
    /// 保存の続きと知らせの受け手がどのスレッドで走っても数え違えないよう、Interlocked で数える
    /// </summary>
    internal int MemoSaves => Volatile.Read(ref _memoSaves);

    private int _memoSaves;

    /// <summary>外（API）で書き換わったが、メモを打っている途中なので開き直しを待っている（書き終えたら開き直す）。</summary>
    private bool _changedOutside;

    /// <summary>開き直しを待っているか（試験が、外の変更がこのページへ届いた後に「まだ開き直していない」を確かめるため）。</summary>
    internal bool IsWaitingToReopen => _changedOutside;

    /// <summary>
    /// メモの自動保存の待ちの差し替え（試験。最初に打つ前に入れる）。0.8 秒の待ちのままだと、混んだ PC では API の書き込みを
    /// 待つ間に切れて先に書き終え、「打っている途中」を確かめられなかった（CPU を混ませると 200 回中 4〜11 回）
    /// </summary>
    internal TimeSpan? MemoSaveWaitForTest { get; set; }

    /// <summary>
    /// この商品が外（外から使う API）で書き換わった。開き直して今の値を映す（前はお気に入り・メモなどが古いまま残った）。
    /// メモを打っている途中なら、打った分を消さないよう、書き終えるまで待ってから開き直す
    /// </summary>
    internal void NoteChangedOutside(ItemRecord updated)
    {
        // 編集画面の中の商品ページは持ち主が保存を受け持つ（開いている間は API が書かない）
        if (!ShowsMemoEditor)
        {
            return;
        }

        if (_memoDraft.Trim() != (Item.Local.Memo ?? string.Empty))
        {
            _changedOutside = true;
            return;
        }

        ReplaceSelf(updated);
    }

    /// <summary>待っているメモを今書く（画面を離れる前・閉じる前に呼ぶ。I10：打ってすぐ閉じると落ちていた）。</summary>
    public Task FlushPendingWritesAsync() => _memoSave?.FlushAsync() ?? Task.CompletedTask;

    public IReadOnlyList<AttributeBar> Attributes { get; private set; } = [];

    public bool HasAttributes => Attributes.Count > 0;

    /// <summary>フォルダとして所有しているもの。zipが残っていない展開済みの配布物。</summary>
    public IReadOnlyList<LocalFolderRow> LocalFolders { get; private set; } = [];

    public bool HasLocalFolders => LocalFolders.Count > 0;

    public string FileSummary => Item.HasOwnedFiles
        ? $"{Item.Local.OwnedFiles.Count} 件 / {Core.Models.DisplayText.Size(Item.LogicalSizeBytes)}"
        : "ファイルなし";

    /// <summary>
    /// 同じ中身が複数箇所にある物があるか。件数と容量の数え方の注釈（「同じ中身のファイルは1件として…」）は、
    /// 数え方が見た目と食い違う商品でだけ出す（重複の無い商品では常に出ていて、読んでも何も分からない）
    /// </summary>
    public bool HasDuplicateFiles => Item.Local.OwnedFiles.Any(file => file.Paths.Count > 1);

    /// <summary>
    /// 入手日。手入力が無ければファイルの日付で代え、代えたことを明記する。
    /// 補った値を手入力と同じ顔で出すと、記録として信用できなくなる。
    /// </summary>
    public string AcquiredText
    {
        get
        {
            var acquired = AcquiredDateResolver.Resolve(Item);
            return Core.Models.DisplayText.AcquiredDate(acquired.Value, acquired.IsFallback);
        }
    }

    // 無いときの印は、すぐ上の入手日と同じ「—」にそろえる（並ぶ3行で記号が割れないように。ユーザ判断）
    public string LastFetchedText => Item.Local.LastFetchedAt is null
        ? Core.Models.DisplayText.NoDate
        : Item.Local.LastFetchedAt.Value.ToString("yyyy-MM-dd");

    public string NextFetchText => Item.Local.NextFetchDueAt is null
        ? Core.Models.DisplayText.NoDate
        : Item.Local.NextFetchDueAt.Value.ToString("yyyy-MM-dd");

    public bool NotifyOnUpdate => Item.Local.NotifyOnUpdate;

    private RelayCommand? _toggleNotify;

    private bool _isTogglingNotify;

    /// <summary>
    /// 「更新通知」のチェックで切り替える（ユーザ判断-④「商品ページから更新通知は変更できて良い」）。
    /// 前は見せるだけで、変えるには編集画面を開く必要があった。書くのは編集画面と同じ命令で、持ち主はこの項目だけ。
    /// 押した結果の知らせは出さない（チェックの状態で分かる）
    /// </summary>
    /// <summary>「アバター」の欄（編集ページと同じ部品）。</summary>
    public ItemAvatarRegistration AvatarRegistration => _avatarRegistration ??= new ItemAvatarRegistration(_services, _main, Item.Id);

    private ItemAvatarRegistration? _avatarRegistration;

    public RelayCommand ToggleNotifyCommand => _toggleNotify ??= new RelayCommand(() => ToggleNotifyAsync().Forget());

    private async Task ToggleNotifyAsync()
    {
        // 「非表示」と同じ：反転の値は保存し終えた後の Item から作るので、保存中の2回目は受けず、見た目だけ今の値に戻す
        if (_isTogglingNotify)
        {
            OnPropertyChanged(nameof(NotifyOnUpdate));
            return;
        }

        _isTogglingNotify = true;
        try
        {
            await SaveLocalAsync(Item.Local with { NotifyOnUpdate = !Item.Local.NotifyOnUpdate }, LocalOwners.UpdateNotice);
        }
        finally
        {
            _isTogglingNotify = false;
            OnPropertyChanged(nameof(NotifyOnUpdate));
        }
    }

    /// <summary>
    /// 検索とショップの件数から除いているか。
    ///
    /// **自分で設定したものなので、設定した本人に見えていないといけない。**
    /// 件数が合わないときに、除いたせいなのかを確かめる先がここ以外に無い。
    /// </summary>
    public bool IsHidden => Item.Local.IsHidden;

    private RelayCommand? _toggleHidden;

    /// <summary>
    /// 「非表示」のチェックで、非表示にする・解除する（ユーザ判断、
    /// チェック1つにした）。
    /// 状態のすぐ横で戻せるので、カードの右クリックのような「元に戻す」の帯は出さない
    /// </summary>
    public RelayCommand ToggleHiddenCommand => _toggleHidden ??= new RelayCommand(() => ToggleHiddenAsync().Forget());

    private bool _isTogglingHidden;

    private async Task ToggleHiddenAsync()
    {
        // 反転の値は保存し終えた後の Item から作るので、保存中の2回目は同じ値を書いてしまう。
        // 受けなかった2回目もチェックの見た目は動くので、知らせ直して今の値に戻す
        if (_isTogglingHidden)
        {
            OnPropertyChanged(nameof(IsHidden));
            return;
        }

        _isTogglingHidden = true;
        try
        {
            await SaveLocalAsync(Item.Local with { IsHidden = !Item.Local.IsHidden }, LocalOwners.Visibility, VisibilityNotice);
        }
        finally
        {
            _isTogglingHidden = false;

            // チェックは押した時点で見た目だけ先に動く。保存に失敗しても、保存した値に合わせ直す
            OnPropertyChanged(nameof(IsHidden));
        }

        // 検索とショップの一覧は写しを持っているので読み直す（読み直さないと、非表示にした商品が一覧に残る）
        await _main.ReloadLibraryAsync();
    }

    /// <summary>
    /// 販売終了かどうか。
    ///
    /// **「終了」と「まだ確かめていない」を同じ顔にしない。**
    /// 見つからない回数を溜めてから終了と判断する作りなので、
    /// 途中の状態を「販売中」と言い切ると嘘になる。
    /// </summary>
    public string DelistedText => Item.Local.IsDelisted
        ? "終了"
        : Item.Local.ConsecutiveNotFoundCount > 0
            ? $"確認中（{Item.Local.ConsecutiveNotFoundCount} 回見つかりません）"
            : "販売中";

    /// <summary>
    /// アバターの検出をいつ走らせたか。
    /// 対応アバターが空のとき、検出していないのか検出して無かったのかを分ける。
    /// </summary>
    public string AvatarsDetectedText => Item.Local.AvatarsDetectedAt is null
        ? "まだ検出していません"
        : Item.Local.AvatarsDetectedAt.Value.ToString("yyyy-MM-dd");

    /// <summary>
    /// この画面が決めた項目だけを書く。<paramref name="owns"/> に無い項目は、
    /// 保存の直前に読み直したものが残る。開いている間に検出や取り込みが書いたものを、
    /// 古い写しで潰さないため。
    /// </summary>
    private Task SaveLocalAsync(LocalBlock local, IReadOnlyCollection<LocalField> owns, AreaNotice? notice = null)
        => RunItemCommandAsync(new UiCommand.SaveItemLocal(Item.Id, local, owns), notice);

    /// <summary>
    /// この商品の記録を書く命令を通し、書いた後の記録を読み直して対応アバターを組み直す。
    /// 失敗は、その欄の下へ出す。呼び手が渡さなければ対応アバターの欄（呼び手の大半）
    /// </summary>
    private async Task RunItemCommandAsync(UiCommand command, AreaNotice? notice = null)
        => await RunItemCommandCoreAsync(command, notice);

    /// <summary><see cref="RunItemCommandAsync"/> の本体。書けたら true、失敗（知らせは出し済み）なら false（成否で次へ進むかを決める呼び手のため）。</summary>
    private async Task<bool> RunItemCommandCoreAsync(UiCommand command, AreaNotice? notice = null)
    {
        var failureNotice = notice ?? AvatarsNotice;
        var saved = true;
        try
        {
            var result = await _services.Commands.ExecuteAsync(command);
            if (result is CommandResult.Failed failed)
            {
                failureNotice.Warn(failed.Message);
                saved = false;
            }
        }
        catch (Exception exception)
        {
            saved = false;
            // 命令は書けなかった例外（ファイルを掴まれた・ドライブが外れた）をそのまま投げ、入口は Forget() でログに残すだけなので、
            // 対応アバターを消した・足したのに何も起きなかったように見えた（b94dd15 と同じ直し）。
            // 書けなくても下で読み直す：見た目を保存した値に合わせる
            Core.Diagnostics.AppLog.Error("商品ページの保存", exception);
            failureNotice.Warn($"保存できませんでした。{Core.Services.FailureText.Cause(exception)}");
        }

        var reloaded = await _services.Store.Items.LoadAsync(Item.Id);
        if (reloaded is not null)
        {
            Item = reloaded;
            BuildAvatars();

            // 検索の一覧は読み込んだ写しを持っている。知らせないと、戻っても対応アバターの絞り込みに出ない（メモの保存と同じ）
            _main.Search.NoteItemChanged(reloaded);
        }

        return saved;
    }

    /// <summary>
    /// 本文中のBOOTH商品リンクのうち、ライブラリに持っているものはアプリ内で開く。
    /// 対応アバターなど、説明文から辿った先が手元にある商品であることは多い。
    /// </summary>
    public bool CanNavigate(Uri uri)
    {
        var itemId = BoothUrlExtractor.TryExtractItemId(uri.AbsoluteUri);
        return itemId is not null && _services.Store.Items.Exists(itemId);
    }

    public void Navigate(Uri uri)
    {
        var itemId = BoothUrlExtractor.TryExtractItemId(uri.AbsoluteUri);
        if (itemId is not null)
        {
            OpenLinkedItemAsync(itemId).Forget();
        }
    }

    private async Task OpenLinkedItemAsync(string itemId)
    {
        var record = await _services.Store.Items.LoadAsync(itemId);
        if (record is not null)
        {
            _main.ShowItem(record);
        }
    }

    // ---- 説明文の右クリック----

    bool ITextMenuHost.IsInLibrary(string itemId) => _services.Store.Items.Exists(itemId);

    void ITextMenuHost.OpenItem(string itemId) => OpenLinkedItemAsync(itemId).Forget();

    /// <summary>
    /// 説明文から見つけた商品を、貼り付けたときと同じ一覧の窓に並べて登録する（1件ずつ門を通し、人が押した優先度は命令の入口で掛かる）。
    /// </summary>
    void ITextMenuHost.RegisterItems(IReadOnlyList<string> itemIds) => _main.ChooseFoundItemsToRegisterAsync(itemIds).Forget();

    /// <summary>
    /// 商品IDをクリップボードへ。
    ///
    /// **IDそのものだけを写す。**画面には「ID 12345」と出ているが、
    /// その飾りごと写しても貼り先で使えない。
    /// </summary>
    private void CopyPath(string? path)
    {
        // 他のアプリがクリップボードを掴んでいることがある。次に押せば入る
        UnityRecordNotice = path is not null && _services.CopyText(path)
            ? "パスをコピーしました。"
            : "コピーできませんでした。もう一度押してください。";
    }

    /// <summary>見出しと本文を改行でつないだ、段落の写し。本文の無い見出しは見出しだけ。</summary>
    internal static string SectionCopyText(SectionRow row)
        => row.Text.Length > 0 ? $"{row.Heading}\n{row.Text}" : row.Heading;

    private void CopySection(SectionRow? row)
    {
        if (row is not null && !Services.ClipboardText.TrySet(SectionCopyText(row)))
        {
            // 他のアプリがクリップボードを掴んでいることがある。次に押せば入る
            IdNotice.Warn("コピーできませんでした。もう一度押してください。");
        }
    }

    private void CopyId()
    {
        // 他のアプリがクリップボードを掴んでいることがある。次に押せば入る
        if (Services.ClipboardText.TrySet(Item.Id))
        {
            IdNotice.Show($"{Item.Id} をコピーしました。");
        }
        else
        {
            IdNotice.Warn("コピーできませんでした。もう一度押してください。");
        }
    }

    private void OpenBooth()
    {
        if (BoothLinks.ItemPage(Item) is { } url)
        {
            Services.Shell.OpenUrl(url);
        }
    }

}

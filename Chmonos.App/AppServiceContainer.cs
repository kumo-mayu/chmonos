using System.IO;
using System.Net.Http;
using Chmonos.Core.Booth;
using Chmonos.Core.Commands;
using Chmonos.Core.Images;
using Chmonos.Core.Models;
using Chmonos.Core.Resolution;
using Chmonos.Core.Scanning;
using Chmonos.Core.Search;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.App;

/// <summary>
/// 構成ルート。DIコンテナは使わず、依存の順にここで組み立てる。
/// 何がどこに依存しているかをこの1ファイルで追えるようにするため。
/// </summary>
public sealed class AppServiceContainer : IDisposable
{
    private readonly HttpClient _httpClient;
    private SingleInstanceLock? _instanceLock;

    public AppServiceContainer()
        : this(AppPaths.Default)
    {
    }

    /// <summary>
    /// 保存先と、外へ出る所を渡して組む。**アプリは上の引数なしの方だけを使う**（既定の値がアプリの動き）。
    /// 試験（<c>Chmonos.App.Tests</c> の <c>TestApp</c>）が、一時フォルダの保存先と通信しない作り物で
    /// ViewModel を組むための入口（ユーザ判断 2026-09-30：計算で決まる文言やボタンの出し分けを、起動して撮らずに確かめる）
    /// </summary>
    /// <param name="http">BOOTH への通信の出口。渡さなければ本物。試験は決まった応答を返す作り物を渡す。</param>
    /// <param name="boothDelay">
    /// 問い合わせの間の待ち。渡さなければ本物の待ち。試験は待たない物を渡す（相手が作り物なので空ける意味が無い）。
    /// **通信の出口が本物のまま、これだけを渡すと投げる**（下に理由）。
    /// </param>
    /// <param name="cleanUpTemporaryUnpacks">
    /// 前回の一時展開を消すか。置き場所は保存先ごとだが、保存先ごとに分ける前の版の置き場所（全部の起動が共有する）も
    /// 一緒に片付けるので、試験からは消さない（隣で動いている前の版のアプリが、エクスプローラで開いている中身を消してしまう）
    /// </param>
    /// <param name="searchBridge">
    /// 辞書の橋渡し。渡さなければ保存先に索引の控えを組む（アプリの動き）。試験は一式で1つを使い回す——
    /// 保存先は試験ごとに新しく、英語の語を引く試験は毎回 JMdict（63MB）から索引を組み直して1件 約3秒かかっていた（2026-10-14 に測った）。
    /// 索引は組んだ後に書き換えないので、保存先が違っても同じ物を使える
    /// </param>
    /// <param name="kanjiReadings">
    /// 漢字の読みの表。渡さなければ保存先の控えから読む（アプリの動き）。試験は一式で1つを使い回す——
    /// 控えから読むのにも1回 約16ms・4MB かかり、商品を置く試験のたびに読み直して一式の 5.8秒を占めていた（2026-10-05 に測った）。
    /// 表は読んだ後に書き換えないので、保存先が違っても同じ物を使える
    /// </param>
    internal AppServiceContainer(
        AppPaths paths,
        HttpMessageHandler? http = null,
        Func<TimeSpan, CancellationToken, Task>? boothDelay = null,
        bool cleanUpTemporaryUnpacks = true,
        KanjiReadings? kanjiReadings = null,
        SearchBridge? searchBridge = null)
    {
        // 待ちを差し替えた BoothClient は、間隔を空けず、PC で1つの門にも入らない（BoothClient の組み立てに理由）。
        // 相手が作り物のときだけ許される形なので、本物の BOOTH へ出る組み立てでは受け付けない（絶対に破らない決め事1）
        if (boothDelay is not null && http is null)
        {
            throw new ArgumentException(
                "BOOTH への通信の出口が本物のときは、問い合わせの間の待ちを差し替えられません。", nameof(boothDelay));
        }

        Paths = paths;
        Paths.EnsureCreated();

        // 裏の作業で黙って飛ばした失敗も、後から追えるように書き残す（技術的負債 2-1）
        Core.Diagnostics.AppLog.Use(new Core.Diagnostics.LogFile(Paths.LogFile));

        _instanceLock = SingleInstanceLock.TryAcquire(Paths);
        IsSingleInstance = _instanceLock is not null;

        // **組み立ての途中で失敗したら、取った錠と出口を放してから投げ直す**（外部の点検 2026-10-06）。
        // 設定の JSON が壊れているなどで止まると、呼んだ側はこの一式を受け取れず片付けられないので、
        // 錠を握ったまま残り、開き直すと「既に起動しています」になっていた
        try
        {

            Store = new DataStore(Paths);

            // 一時展開（#56）と Unity へ送る前の取り出しの置き場所は、保存先ごと（ユーザ判断 2026-09-30）。
            // 前は全部の保存先が1つの置き場所を使い、下の片付けが、保存先の違う別のアプリ（普段使いと確かめ用の写し）の
            // 展開した物まで消していた。「1つ目のときだけ」の判定（二重起動の錠）は保存先ごとなので、片付ける範囲も保存先ごとにする
            TemporaryUnpacker.UseStore(Paths.Root);

            // 前回閉じたときに消し残った一時展開。二重に起動した側が消すと、
            // 先に動いている方がエクスプローラで開いている中身を消してしまうので、1つ目のときだけ
            if (IsSingleInstance && cleanUpTemporaryUnpacks)
            {
                new TemporaryUnpacker().CleanUp();
            }
            // 設定を持つのは SettingsService だけ。画面は写しを持たず、書くときは UiCommand.ChangeSettings を通す（技術的負債 1-1）
            SettingsStore = new SettingsService(Store);

            // 自動の転送を切った出口で組む（転送先への問い合わせも門を通すため）。期限は BoothClient が本文の受信まで持つ
            _httpClient = BoothClient.CreateHttpClient(http);
            // 設定は値ではなく「今の設定を返すもの」で渡す。値で渡すと、設定画面で保存しても
            // 起動し直すまで効かなかった（画像の長辺・画質・取得の間隔など。SettingsSource に理由）
            Client = new BoothClient(_httpClient, () => Settings, boothDelay);
            Images = new ImagePipeline(Client, Paths, () => Settings);

            // 検出は梯子の③なので、取り込みより先に組み立てる
            Avatars = new AvatarService(Store, () => Settings, Client, Images);

            // unitypackage の中身は取り込みの裏で1度だけ読み、ハッシュごとの控えに置く（2026-09-13 ユーザ判断）。
            // 商品ページや改変の画面は zip を解く前に控えを見る
            var unityPackagePaths = new UnityPackagePathStore(Paths);
            UnityHandoff.UsePathStore(unityPackagePaths);
            ZipImages = new ZipImageStore(Paths);
            UnityScans = new UnityScanStore(Paths);
            // VPM の控えも同じ時に読む（plan 40）。manifest と package.json の十数個だけで、商品の照合に比べて軽い。
            // 全部を読めなかったときは null にして、控えの前の VPM と履歴を残す（欠けた読みを「外した」と記録しない）
            ScanUnityProject = (project, items, progress, token) => Services.UnityProjectItemScan.RunWithImages(project, items, ZipImages, progress, token)
                with { Vpm = Core.Services.VpmPackages.TryRead(project) };
            UnityPackages = new UnityPackageCatalog(Store, unityPackagePaths, ZipImages);

            // 外付けはドライブ文字が変わる。取り込みとフォルダビューを開いた時に文字と通し番号の組を控える（2026-09-14 ユーザ判断）
            Volumes = new VolumeTable(Store, new Services.VolumeReader());
            // 見つからなくなった日時の見回りは、取り込みと起動時の見回りで1つを分け合う（1本ずつ回して重ならないように。ユーザ判断 2026-10-05）
            // 控えた文字に別のディスクが来ている間は、その上を「つながっていない」と同じに扱う（2026-10-05・点検の2）
            MissingMarks = new MissingMarksSweep(Store, volumes: Volumes);
            // 前からのファイルの行にダウンロード元を1回だけ読んで埋める（ユーザ判断 2026-11-10）。見方は見つからない印の見回りと同じ作り
            DownloadSourceSweep = new DownloadSourceSweep(Store, () => new FilePresenceProbe(volumes: Volumes.Snapshot()));
            // 変換ツールのプロファイルの見回り（docs/spec/conversion.md）。控えから見分けるので zip は開かない。取り込みの終わりと起動時の見回りで使う
            Conversion = new ConversionScan(Store, unityPackagePaths);
            Import = new ImportPipeline(Store, Client, Images, () => Settings, Avatars, UnityPackages, Volumes, MissingMarks, Conversion);
            Items = new ItemService(Store, Client, Images, () => Settings)
            {
                // 取り直しで中身の更新を見つけたら、検出し直してから促す更新かを見分ける（docs/spec/used-updates.md）
                UsedUpdates = new UsedUpdateRecorder(Store, token => Avatars.DetectAsync(cancellationToken: token)),
            };
            Backlog = new ImageBacklog(Store, Images);
            AvatarImages = new AvatarImageSync(Store, Client, Images);
            Watch = new FolderWatch(Store);

            // 辞書は実行ファイルの隣に配られる。索引は最初に必要になったときだけ組む
            Bridge = searchBridge ?? new SearchBridge(new JapaneseDictionary(
                Path.Combine(AppContext.BaseDirectory, "assets", "JMdict_e.gz"),
                Paths.SearchBridgeCacheFile));

            // 辞書に載っていない造語の読みは、漢字1字ごとの音訓から組み立てる。
            // 字の表は控えから読む（gz の XML から組むと 0.3秒・19.5MB、控えなら 14ms・4.1MB。2026-09-24 の実測）
            KanjiReadings = kanjiReadings ?? new KanjiReadings(
                Path.Combine(AppContext.BaseDirectory, "assets", "kanjidic2.xml.gz"),
                Paths.KanjiReadingsCacheFile);

            // 検索の「名前」「ショップ」の並べ替えの鍵（名前の読み）。名前ごとに1度だけ作って控える
            NameOrder = new Core.Services.NameCollation(KanjiReadings);
            Due = new DueRefresh(Store, Items);
            // 登録簿を渡すと、ファイル名の中のアバターの名前を検索語から外す（「商品名_アバター名」で AND 検索が0件になっていた。
            // 2026-09-29 の再調整で最も効いた分）。押すたびに読み直すので、検出で登録簿が増えればそのまま効く
            Resolver = new FallbackResolver(Client, Bridge, KanjiReadings, () => Store.Avatars.Load());
            // 未確定の自動検索の控え（先回りと再検索。ユーザ判断 2026-11-11）。書くのは先回り（裏の作業）と命令（再検索・片付いた物を外す）だけ
            CandidateSearches = new CandidateSearchCache(Store.UnresolvedSearches);
            Edit = new EditService(Store);
            Notifications = new NotificationService(Store, () => Settings);
            UserTags = new UserTagService(Store);
            Attributes = new AttributeService(Store);
            Shops = new ShopService(Store, () => Settings, Client);
            Stats = new StatsService(Store);
            Recent = new Services.RecentTracker(Store, BackgroundWrites);
            Modifications = new ModificationService(Store, Images);
            // 見つからない記録のまとめての片付け。数えるのは読むだけなので画面から直に呼び、消すのは UiCommand を通す
            // 在るかは見回りと同じ見方で確かめる（控えたディスクの番号で、同じ文字に来た別のディスクを見分ける）
            MissingRecords = new MissingRecordCleaner(Store, () => new FilePresenceProbe(volumes: Volumes.Snapshot()));

            Commands = new CommandHandler(
                Import, Items, Edit, new UnpackedFolderRemover(DeleteToRecycleBin, UnpackedFolderRemover.RegisteredFoldersIn(Store)), Resolver, Notifications, UserTags, Attributes,
                Modifications, Avatars, UnityPackages, SettingsStore, Avatars, Shops, Images, Client, Store.VideoTitles, Store.ShopNotes,
                new MissingFileFinder(Store, Volumes), Volumes, Store.ImportState, new BrokenItemRepair(Store, Items, Notifications),
                storeRoot: Paths.Root,
                importedItems: new ImportedItemRemoval(Store))
            {
                RegistrationQueue = Store.RegistrationQueue,
                CandidateSearches = CandidateSearches,
                ApiSettings = Store.ApiSettings,
                ApiClients = Store.ApiClients,
                PendingOperations = Store.PendingOperations,
                MissingRecords = MissingRecords,
                DuplicateRemover = new DuplicateFileRemover(Store, DeleteToRecycleBin, sweep: MissingMarks),
                Recent = Store.Recent,
                UnityScans = UnityScans,
                ConversionPairs = Store.ConversionPairs,
                Extensions = Store.Extensions,
                ShopLinker = new LocalShopLinker(Store.Items, Store.ShopNotes, Store.Extensions),
            };

            // 商品ページの動画の欄のタイトル。控えを読み、無いか30日を過ぎていれば YouTube に聞いて控える（ユーザ判断 2026-09-14）
            YouTube = new Services.YouTubeInfo(Store.VideoTitles, Commands);

            // ドラッグで変えた画面の幅（ユーザ判断 2026-09-14）。書くのは UiCommand.ChangeUiState
            PaneWidths = new Services.PaneWidths(SettingsStore, Commands);

            // 統計の欄を開いているか（ユーザ判断 2026-11-19・open.md 110）。書くのは UiCommand.ChangeUiState
            StatsPanels = new Services.StatsPanels(SettingsStore, Commands);
        }
        catch
        {
            _httpClient?.Dispose();
            _instanceLock?.Dispose();
            _instanceLock = null;
            throw;
        }
    }

    /// <summary>
    /// Unity Hub・VCC・ALCOM が手元にあるかを調べる。レジストリと実マシンのファイルを見るので、
    /// 試験は決まった答えに差し替える（改変の画面のボタンと空の文・設定の説明の文が、これで決まる）
    /// </summary>
    internal Func<Services.UnityTools> DetectUnityTools { get; set; } = Services.UnityTools.Detect;

    /// <summary>
    /// 開いている間に監視フォルダを見張る部品を作る（plan 49）。本物は Windows の見張りと実時間の待ち・時計。
    /// 試験は作り物の出来事と、待つと進む作り物の時計に差し替える（実際のファイルの出来事・時計に結果を左右させない）
    /// </summary>
    internal Func<FolderWatch, LiveFolderWatch> CreateLiveFolderWatch { get; set; } = watch => new LiveFolderWatch(
        FileSystemFolderEvents.TryCreate,
        watch.FindNewAsync,
        new FileSettleProbe(),
        (span, token) => Task.Delay(span, token),
        TimeProvider.System,
        folder => new FilePresenceProbe().OfFolder(folder) == FilePresence.Present);

    /// <summary>
    /// 同梱の <c>assets</c> に無い物を調べる。実行ファイルの隣を見るので、試験は決まった答えに差し替える
    /// （主の窓の帯が、これで出る）
    /// </summary>
    internal Func<IReadOnlyList<string>> FindMissingAssets { get; set; } = Services.BundledAssets.Missing;

    /// <summary>
    /// ファイルを選んだ状態でエクスプローラを開く（書き出したバックアップの「エクスプローラで開く」）。
    /// 試験で本物のエクスプローラを開くと使う人の画面に出るので、試験は渡された道を控えるだけの物に差し替える
    /// </summary>
    internal Func<string, Task> RevealInFolder { get; set; } = ViewModels.ExplorerReveal.SelectAsync;

    /// <summary>
    /// 文字をクリップボードへ写す。書けたら true。試験で本物のクリップボードを書き換えると、使う人が写していた物が消えるので、
    /// 試験は写した文字を控えるだけの物に差し替える（アバターの ID のコピー。2026-10-02）
    /// </summary>
    internal Func<string, bool> CopyText { get; set; } = Services.ClipboardText.TrySet;

    /// <summary>
    /// 新しい版を GitHub に聞く（tag の名前・聞けなければ null）。試験は差し替えて通信しない。
    /// BOOTH への通信とは別の HttpClient を使う（BOOTH の門と取り違えない）
    /// </summary>
    internal Func<CancellationToken, Task<string?>> FetchLatestVersion { get; set; }
        = token => Core.Services.UpdateCheck.FetchLatestAsync(UpdateHttp.Value, Services.AppVersion.Text, token);

    private static readonly Lazy<HttpClient> UpdateHttp = new(() => new HttpClient());

    /// <summary>ブラウザでページを開く。試験は差し替えて、開いた先を控える。</summary>
    internal Func<string, bool> OpenUrl { get; set; } = Services.Shell.OpenUrl;

    /// <summary>Unity Hub・VCC の一覧から Unity のプロジェクトを集める。実マシンの一覧を読むので、試験は差し替える。</summary>
    internal Func<IReadOnlyList<UnityProjectCandidate>> DiscoverUnityProjects { get; set; } = () => UnityProjects.Discover();

    /// <summary>開いている Unity を数える。実マシンのプロセスを見るので、試験は差し替える。</summary>
    internal Func<IReadOnlyList<Services.OpenUnityEditor>> OpenUnityEditors { get; set; } = Services.UnityEditors.Open;

    /// <summary>プロジェクトの中に入っている商品を調べる（重いので裏で呼ぶ）。試験は作り物の結果に差し替えられる。</summary>
    internal Func<string, IReadOnlyList<ItemRecord>, IProgress<int>?, CancellationToken, Core.Services.UnityProjectScan> ScanUnityProject { get; set; }

    /// <summary>プロジェクトのフォルダが在るか（試験が「確かめられない」を作るために差し替える）。</summary>
    internal Func<string, Core.Services.DiskAnswer> ProjectFolderState { get; set; } = Core.Services.DiskCheck.FolderState;

    public UnityScanStore UnityScans { get; }

    /// <summary>zip の中の画像の控え。</summary>
    public ZipImageStore ZipImages { get; }

    /// <summary>ドラッグで変えられる画面の幅。</summary>
    public Services.PaneWidths PaneWidths { get; }

    /// <summary>統計の欄を開いているか（次の起動まで覚える）。</summary>
    public Services.StatsPanels StatsPanels { get; }

    /// <summary>YouTube の動画のタイトル（商品ページの動画の欄）。</summary>
    public Services.YouTubeInfo YouTube { get; }

    /// <summary>unitypackage の中身を1度だけ読んで残す（取り込みの裏・手でファイルを付けた後）。</summary>
    public UnityPackageCatalog UnityPackages { get; }

    /// <summary>ドライブ文字と通し番号の組。フォルダビューが、文字の変わった外付けを今の文字で出すのに使う。</summary>
    public VolumeTable Volumes { get; }

    /// <summary>
    /// フォルダをごみ箱へ送る。完全削除にしないのは、判定を誤ったときに取り返しがつくようにするため。
    /// **ごみ箱へ送れないときは消さない**（2026-10-07）。前はネットワークのドライブなどで黙って完全に消していた。
    /// ネットワーク・取り外せるドライブはごみ箱が無いので先に断る。ごみ箱に入りきらない大きさは、
    /// Windows に「完全に削除しますか」を聞かせる（聞かずに完全に消す設定で呼んでいた）。
    /// </summary>
    private static Task DeleteToRecycleBin(string path, CancellationToken cancellationToken)
    {
        if (!Services.RecycleBin.HasRecycleBin(path))
        {
            throw new NotRecyclableException("ごみ箱を使えないドライブなので、削除しません。");
        }

        Services.RecycleBin.Send(path);
        return Task.CompletedTask;
    }

    public AppPaths Paths { get; }

    /// <summary>外から使う API を、設定に合わせて同じプロセスで始める・止める。取り込みの始まりと終わりもここから伝える。</summary>
    public Services.ApiRunner Api => _api ??= new(Store, new Chmonos.Api.ApiWriteHooks(
        // 書き込みは命令の口だけを通る。起点を API にして、「人が押した」優先度を掛けない（ユーザ判断 2026-10-13）
        (command, cancellationToken) => Commands.ExecuteAsync(command, cancellationToken: cancellationToken, origin: CommandOrigin.Api),
        NoteApiWrite,
        EditGate.TryBeginApiWrite,
        ApiUnity ??= new Services.ApiUnitySender(this),
        itemId => ShowItemInWindow?.Invoke(itemId) ?? Task.FromResult(false),
        (item, path) => Services.ApiReveal.RevealAsync(item, path, Volumes),
        // ソフトの許しは主の窓で聞く（窓が見えていなければ断る。plan 31）
        ApprovalsForTest ?? new Services.ApiClientApprovalPrompt(() => MainWindowForApprovals?.Invoke())), PluginEvents);

    /// <summary>
    /// 許しを聞く口の差し替え（試験。API を作る前に入れる）。本物は窓を出すので、試験では答えを待たせて「聞いている間」を作れない
    /// </summary>
    internal Chmonos.Api.IApiClientApprovals? ApprovalsForTest { get; set; }

    /// <summary>許しを聞く窓の持ち主になる主の窓（App が差し込む。画面のスレッドで呼ぶ。画面無しでまだ開いていなければ null）。</summary>
    internal Func<System.Windows.Window?>? MainWindowForApprovals { get; set; }

    /// <summary>
    /// API の「Unity へ送る」の送り手。試験は Unity を動かさない作り物に差し替える（API を初めて使う前に入れる）。
    /// Unity を実際に動かす確かめは、ユーザが「試して」と言ったときだけ
    /// </summary>
    internal Services.ApiUnitySender? ApiUnity { get; set; }

    /// <summary>外から使う API が書いた（主画面が受けて、検索の写しと開いている画面に知らせる。画面が無ければ誰も受けない）。</summary>
    public event Action<Chmonos.Api.ApiWrite>? ApiWritten;

    /// <summary>API が書いたことを画面へ知らせる（書き込みの URL のほか、Unity へ送った後の足跡・印も。点検37）。</summary>
    internal void NoteApiWrite(Chmonos.Api.ApiWrite write) => ApiWritten?.Invoke(write);

    /// <summary>編集画面で開いている商品と API の書き込みの順序を決める札（開いていれば API は 409 で断る。点検37）。</summary>
    public Services.ItemEditGate EditGate { get; } = new();

    /// <summary>API の「画面で開く」で、窓を開いて商品のページを表示する（App が差し込む。表示できなければ false）。</summary>
    internal Func<string, Task<bool>>? ShowItemInWindow { get; set; }

    private Services.ApiRunner? _api;

    /// <summary>複数選択の変化をまとめてソフトへ知らせる係（plan 44。誰も購読していなければ何もしない）。</summary>
    internal Services.PluginSelectionBatcher PluginSelection => _pluginSelection ??= new(PluginEvents);

    /// <summary>
    /// ソフトへの出来事の列（plan 44）。API の係（<see cref="Api"/>）とは別に持つ：画面が出来事を出すたびに API の係を作ると、
    /// 試験が API を初めて使う前に差し替える部品（<see cref="ApiUnity"/>）より先に本物で組んでしまう
    /// </summary>
    public Chmonos.Api.PluginEventHub PluginEvents { get; } = new();

    private Services.PluginSelectionBatcher? _pluginSelection;

    /// <summary>
    /// 開いている画面の知らせで、右の欄の変化をまとめる時間を測る時計（<see cref="Services.PluginScreenTracker"/>）。
    /// 試験は主画面を作る前に作り物へ差し替え、時計を待たずに 300ms の前後を確かめる
    /// </summary>
    internal TimeProvider PluginScreenTime { get; set; } = TimeProvider.System;

    /// <summary>
    /// プラグインが足した項目と、押した後の下の帯（plan 44 の②）。ソフトの結果と項目の変化は裏のスレッドから来るので、
    /// 画面のスレッドへ渡す（画面の無い試験では、その場で動かす）
    /// </summary>
    public Services.PluginMenuService PluginMenus => _pluginMenus ??= new(PluginEvents, action =>
    {
        if (System.Windows.Application.Current?.Dispatcher is { HasShutdownStarted: false } dispatcher)
        {
            dispatcher.BeginInvoke(action);
        }
        else
        {
            action();
        }
    }, PluginLauncher, PluginLaunchTime, PluginAsker);

    private Services.PluginMenuService? _pluginMenus;

    /// <summary>外のソフトを起動する口（オンデマンド起動）。試験は <see cref="PluginMenus"/> を作る前に作り物へ差し替え、実際のプロセスを起動しない。</summary>
    internal Services.IPluginLauncher PluginLauncher { get; set; } = new Services.ProcessPluginLauncher();

    /// <summary>押した時に聞く窓を出す口（null は本物の窓）。試験は <see cref="PluginMenus"/> を作る前に作り物へ差し替え、窓を出さずに答える。</summary>
    internal Func<ViewModels.PluginAskDialogViewModel, bool>? PluginAsker { get; set; }

    /// <summary>起動を待つ30秒を測る時計。試験は作り物へ差し替え、時計を待たずに時間切れを確かめる。</summary>
    internal TimeProvider PluginLaunchTime { get; set; } = TimeProvider.System;

    /// <summary>
    /// 動いている Chmonos の一覧に、このプロセスの札を書く（docs/spec/running-instances.md）。画面あり・画面無しのどちらも App の起動の同じ所から呼ぶ。
    /// API が待ち受けを始めた・止めた・ポートを変えたら書き直す（待とうとしただけの番号は書かない：始める途中・始められなかったときは null）。
    /// 消すのは呼んだ側（閉じるときに Dispose）。置き場が無ければ（試験・道具で環境変数が無い）書かずに null
    /// </summary>
    /// <param name="directory">置き場。アプリは <see cref="RunningInstances.Directory"/>、試験は一時フォルダを渡す。</param>
    internal RunningInstanceRecorder? RecordRunning(bool headless, string? directory)
    {
        int? ListeningPort() => Api.State == Services.ApiRunState.Running ? Api.Port : null;

        var recorder = RunningInstanceRecorder.Start(directory, new RunningInstanceRecord
        {
            ProcessId = Environment.ProcessId,
            StartedAt = RunningInstances.CurrentProcessStartedAt(),
            StoreRoot = Paths.Root,
            Port = ListeningPort(),
            ApiFile = Paths.ApiFile,
            ExePath = Environment.ProcessPath,
            Version = Services.AppVersion.Text,
            Headless = headless,
        });
        if (recorder is not null)
        {
            Api.StateChanged += () => recorder.UpdatePort(ListeningPort);
        }

        return recorder;
    }

    /// <summary>
    /// 書き込みの途中で落ちて残った <c>*.tmp</c> を片付ける。**窓を出した後に裏で呼ぶ**（2026-09-24）。
    ///
    /// 本体を残したまま置き換えだけ失敗した物なので、消して困る物は無い。
    /// 直下と items/ だけを見ていた頃は、images/&lt;商品&gt;/ や modifications/ に残った分が永久に消えなかったので、保存先の全体を見る。
    /// 全体を再帰でたどるので、画像が1万枚を超える保存先では窓が出るまでの待ちに乗っていた。
    /// 消すのは10分より古い物だけなので、起動直後に裏の作業が書き始めた分とはぶつからない。
    /// ファイルを消すのは書き込みなので、保存先を運ぶ間の門（書いている数）に入ってから行う
    /// </summary>
    /// <summary>起動したときの裏の作業。画面に依存しないので、画面の無い起動でも同じ物を回す（docs/history/headless-core-2026-10-13.md）。</summary>
    public Services.StartupWork Startup => _startup ??= new(this);

    private Services.StartupWork? _startup;

    /// <summary>取り込みを走らせる係。画面からも画面の無い起動からも同じ道を通す（docs/history/headless-core-2026-10-13.md 段1b）。</summary>
    public Services.ImportRunner Imports => _imports ??= new(this);

    private Services.ImportRunner? _imports;

    /// <summary>
    /// 「このIDで登録」の順番待ち。プロセスに1つ（画面の無い起動でも前の起動の続きを流し、後から開いた窓も同じ列を映す）。
    /// 登録できた商品を控えと検索の写しへ足すのは主画面の役で、窓を開くまでは誰も受けない（<see cref="RegistrationSettled"/>）
    /// </summary>
    public ViewModels.RegistrationQueue Registrations => _registrations ??= new ViewModels.RegistrationQueue(
        Commands,
        () => Settings.FetchIntervalMs,
        itemId => RegistrationSettled?.Invoke(itemId) ?? Task.CompletedTask,
        Commands.HoldAfterRegistration,
        RegisteredBeforeAsync);

    private ViewModels.RegistrationQueue? _registrations;

    /// <summary>登録できた商品を、画面に知らせる前に主画面の控えと検索の写しへ足す（主画面が差し込む）。</summary>
    public Func<string, Task>? RegistrationSettled { get; set; }

    /// <summary>
    /// このファイルが既にこの商品に入っているか（未確定から消えて、商品の記録が持っている）。読むだけなので命令を通さない。
    /// 前の起動で登録の後、添えた画像を入れる前に閉じた登録を、記録から続けるときに見分ける。
    /// </summary>
    private async Task<bool> RegisteredBeforeAsync(string itemId, string hash)
    {
        if (await Store.Items.LoadAsync(itemId) is not { } item
            || !item.Local.LocalFiles.Any(file => string.Equals(file.Hash, hash, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        // 未確定にまだ在るなら、商品に入っていても命令に任せる（命令が今の決まりで片付ける）
        var unresolved = await Store.Unresolved.LoadAsync();
        return !unresolved.Any(file => string.Equals(file.Hash, hash, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>前の起動で残った登録の列を続ける。窓を出した後（画面の無い起動では起動の後）に呼ぶ（起動時の裏の作業とは別の列）。</summary>
    public async Task ResumeRegistrationsAsync()
    {
        List<QueuedRegistration> saved;
        try
        {
            saved = await Store.RegistrationQueue.LoadAsync();
        }
        catch (Exception exception) when (exception is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            // 読めない記録で起動を止めない。続けられないことはログに残す
            Core.Diagnostics.AppLog.Error("登録の列の再開", exception);
            return;
        }

        Registrations.Resume(saved);
    }

    public void SweepStaleTemporaryFilesLater()
        => Task.Run(async () =>
        {
            // 商品を消す途中で止まって残った画像の退避を、元へ戻すか消す。商品の錠を取ってから門に入るので、門の外で呼ぶ
            await Store.Items.RecoverRemovingImagesAsync();

            using var writing = await Core.Storage.StoreWriteGate.EnterAsync();
            var deleted = JsonStore.DeleteStaleTemporaryFiles(Paths.Root, includeSubdirectories: true);

            // 前のバックアップの書き出しが途中で止まっていたら、書き出し先に残った書きかけを消す
            if (CleanUpBackupWriting(Paths.Root, onLeft: NoteBackupWritingLeft))
            {
                UiTrace.Write("速さ", "起動時の片付け：前のバックアップの書きかけを消した");
            }
            UiTrace.Write("速さ", $"起動時の片付け：書きかけ {deleted} 件を消した（窓を出した後に裏で）");
        }).Forget();

    /// <summary>
    /// 前のバックアップの書き出しが残した書きかけを、ごみ箱へ送る（点検29・ユーザ判断 2026-11-20）。
    /// 書きかけの場所は保存先の中の手で直せる記録から読むので、名前の形が合うだけの使う人のファイルを指され得る。
    /// ごみ箱の無いドライブ（取り外せる・ネットワーク・UNC）では **Windows を呼ばずに**残す。呼ぶと「完全に削除しますか」の窓が出て、
    /// 起動の片付けは書き込みの門を持ったまま答えを待ち、使う人には何の窓かも分からない（完全に消すと取り戻せないので、消す側にも倒さない）
    /// </summary>
    /// <param name="shell">Windows の削除を呼ぶ所（試験で差し替える。<see cref="Services.RecycleBin.Send"/>）。</param>
    /// <param name="hasRecycleBin">ごみ箱のあるドライブか（試験で差し替える。既定は <see cref="Services.RecycleBin.HasRecycleBin"/>）。</param>
    internal static bool CleanUpBackupWriting(
        string root,
        Func<string, ushort, (int Result, bool Aborted)>? shell = null,
        Func<string, bool>? hasRecycleBin = null,
        Action<string>? onLeft = null)
        => Core.Storage.BackupWritingRecord.CleanUp(root, path =>
        {
            if (!(hasRecycleBin ?? Services.RecycleBin.HasRecycleBin)(path))
            {
                throw new NotRecyclableException("ごみ箱を使えないドライブなので、削除しません。");
            }

            Services.RecycleBin.Send(path, shell);
        }, onLeft);

    /// <summary>
    /// 起動の片付けが、ごみ箱へ送れず残したバックアップの書きかけの場所（無ければ null）。起動後の帯で使う人へ知らせる
    /// （ユーザ判断 2026-11-20。残すだけでログにしか書かず、書きかけが何GBも残ったままになっていた）。
    /// 片付けは窓を出した後の裏で走るので、帯の側は <see cref="BackupWritingLeftFound"/> でも受ける
    /// </summary>
    public string? LeftBackupWriting { get; private set; }

    public event Action<string>? BackupWritingLeftFound;

    internal void NoteBackupWritingLeft(string temporaryFile)
    {
        LeftBackupWriting = temporaryFile;
        BackupWritingLeftFound?.Invoke(temporaryFile);
    }

    public DataStore Store { get; }

    /// <summary>記録しているファイルとフォルダの場所を見て、見つからなくなった日時を付け外しする（取り込みと起動時の見回り）。</summary>
    public MissingMarksSweep MissingMarks { get; }

    /// <summary>まだ読んでいないファイルの行に、ダウンロード元を読んで書く起動時の見回り。</summary>
    public DownloadSourceSweep DownloadSourceSweep { get; }

    /// <summary>手元のプロファイルを見つけ、変換扱いのつなぎ先を確認待ちで書く見回り。</summary>
    public ConversionScan Conversion { get; }

    /// <summary>
    /// アバターの登録簿・ユーザタグ・属性の一覧の、ファイルが変わっていなければ読み直さない写し（<see cref="Services.StoreFileCache{T}"/>）。
    /// 商品ページ・編集の1件ごとのように、同じ物を何度も読む所で使う
    /// </summary>
    public Services.StoreFileCache<AvatarRegistry> CachedAvatars => _cachedAvatars ??= new(Store.Avatars);

    /// <inheritdoc cref="CachedAvatars"/>
    public Services.StoreFileCache<UserTagMaster> CachedUserTags => _cachedUserTags ??= new(Store.UserTags);

    /// <inheritdoc cref="CachedAvatars"/>
    public Services.StoreFileCache<AttributeMaster> CachedAttributes => _cachedAttributes ??= new(Store.Attributes);

    private Services.StoreFileCache<AvatarRegistry>? _cachedAvatars;
    private Services.StoreFileCache<UserTagMaster>? _cachedUserTags;
    private Services.StoreFileCache<AttributeMaster>? _cachedAttributes;

    /// <summary>改変の記録を作る・消す・読む</summary>
    public IModificationService Modifications { get; }

    /// <summary>見つからないファイル・フォルダの記録をまとめて消す（数えるだけなら画面から直に呼んでよい）。</summary>
    public MissingRecordCleaner MissingRecords { get; }

    /// <summary>「最近」の足跡を打つ。itemのJSONではなく recent.json に集める</summary>
    public Services.RecentTracker Recent { get; }

    /// <summary>
    /// 商品を開くたびの小さな書き込み（検索の履歴・足跡）を、画面のスレッドの外で順に書く列。
    /// 閉じる前と保存先を運ぶ前に、書き終わりを待つ（<c>MainViewModel.FlushPendingWritesAsync</c>）
    /// </summary>
    public BackgroundWriteQueue BackgroundWrites { get; } = new();

    /// <summary>
    /// 現在の設定（<see cref="SettingsService.Current"/>）。書くと差し替わる。
    /// サービスには値ではなく「今の設定を読む関数」を渡しているので、差し替えはすぐ効く。
    /// サムネイルの保持上限だけは起動時に決まる（読み込み器を作り直すと復号し直しになるため）。
    /// </summary>
    public AppSettings Settings => SettingsStore.Current;

    /// <summary>画面が覚えている状態（ui-state.json）。書くのは UiCommand.ChangeUiState。</summary>
    public UiState UiState => SettingsStore.UiState;

    public IBoothClient Client { get; }

    public ImagePipeline Images { get; }

    public ImportPipeline Import { get; }

    /// <summary>前の取り込みで残った画像を、次の起動で取り直す（梯子の⑤の再開）。</summary>
    public ImageBacklog Backlog { get; }

    /// <summary>持っていないアバターの1枚目を取って置く（U18）。起動時の裏の取得で、⑤の後に回す。</summary>
    public AvatarImageSync AvatarImages { get; }

    /// <summary>監視フォルダに新しいファイルが無いかを見る。起動時に走らせてよい唯一の走査。</summary>
    public FolderWatch Watch { get; }

    /// <summary>打った語から同じものの別表記を作る。通信はしない（同梱の辞書だけ）。</summary>
    public SearchBridge Bridge { get; }

    /// <summary>商品名の読みを組み立てる。造語の複合語はここでしか読めない。</summary>
    /// <summary>同梱したBOOTHのカテゴリ表。候補と、親の補完に使う。</summary>
    public Core.Services.CategoryTable Categories { get; } = Core.Services.CategoryTable.Bundled();

    public KanjiReadings KanjiReadings { get; }

    /// <summary>名前の読みの順（検索の並べ替え）。字の表は KanjiReadings と共有する。</summary>
    public Core.Services.NameCollation NameOrder { get; }

    /// <summary>⑦ 期限の来た商品を取り直す。梯子のいちばん下。</summary>
    public DueRefresh Due { get; }

    public ItemService Items { get; }

    public FallbackResolver Resolver { get; }

    /// <summary>未確定の自動検索の控え（<c>unresolved-searches.json</c>）。読むのは画面から直に、書くのは命令と先回り。</summary>
    public CandidateSearchCache CandidateSearches { get; }

    public EditService Edit { get; }

    public NotificationService Notifications { get; }

    public UserTagService UserTags { get; }

    public AttributeService Attributes { get; }

    public ShopService Shops { get; }

    public StatsService Stats { get; }

    public AvatarService Avatars { get; }

    public SettingsService SettingsStore { get; }


    // 多重起動の錠は、引越しの間も放さない（前は放す口があり、その間に2つ目のアプリが元の保存先へ書けた。
    // 理由は SettingsViewModel.RelocateAsync）。放すのはプロセスを閉じるとき（Dispose）だけ

    public CommandHandler Commands { get; }

    /// <summary>ロックを取れたか。取れていなければ既に別のインスタンスが起動している。</summary>
    public bool IsSingleInstance { get; }

    public void Dispose()
    {
        _httpClient.Dispose();
        _instanceLock?.Dispose();
        _instanceLock = null;
    }
}

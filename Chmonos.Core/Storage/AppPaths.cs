namespace Chmonos.Core.Storage;

/// <summary>
/// 保存先の解決。データは全てただのJSONファイルとして置き、ユーザが直接開けるようにする。
/// </summary>
public sealed class AppPaths
{
    public AppPaths(string root)
    {
        Root = root;
    }

    /// <summary>保存先を差し替える環境変数（2026-09-14 にアプリの名前と一緒に BOOTH_ASSET_MANAGER_HOME から改名）。</summary>
    public const string RootVariable = "CHMONOS_HOME";

    /// <summary>
    /// 既定の場所（<c>location.json</c> の置き場と、それが無いときの保存先）を差し替える環境変数。試験と確かめの道具のためのもの。
    /// 詳しくは <see cref="StoreLocation.DefaultRoot"/>。
    /// </summary>
    public const string DefaultRootVariable = "CHMONOS_DEFAULT_HOME";

    /// <summary>
    /// 今回の保存先。優先順位は 環境変数 &gt; 設定した場所 &gt; 既定
    /// （<see cref="StoreLocation.Resolve"/>）。
    ///
    /// 起動中は変わらない。全サービスが起動時にこれを受け取るので、
    /// 途中で差し替えるには全部を作り直す必要がある。設定からの変更は再起動で効かせる。
    /// </summary>
    public static AppPaths Default { get; } = new(StoreLocation.Resolve().Path);

    public string Root { get; }

    public string ItemsDir => Path.Combine(Root, "items");

    public string ImagesDir => Path.Combine(Root, "images");

    public string UserTagsFile => Path.Combine(Root, "userTags.json");

    public string AttributesFile => Path.Combine(Root, "attributes.json");

    public string AvatarRegistryFile => Path.Combine(Root, "avatar-registry.json");

    public string UnresolvedFile => Path.Combine(Root, "unresolved.json");

    public string ExcludedFile => Path.Combine(Root, "excluded.json");

    /// <summary>
    /// 検索の橋渡しに使う索引。同梱の辞書から手元で組んだもので、消しても作り直せる。
    /// 保存先に置くのは、辞書を差し替えたときに一緒に作り直せる場所だから。
    /// </summary>
    public string SearchBridgeCacheFile => Path.Combine(Root, "search-bridge.cache");

    /// <summary>KANJIDIC2 から組んだ字の表の控え（造語変換の読み）。橋渡しの控えと同じく、消してよい物。</summary>
    public string KanjiReadingsCacheFile => Path.Combine(Root, "kanji-readings.cache");

    /// <summary>
    /// 商品の全件読み込みの控え（<see cref="ItemLoadCache"/>）。消しても次の起動で全部読み直して作り直す。
    /// 名前が .cache で終わるので、バックアップの書き出しと形式の控えには入らない（<see cref="BackupArchive"/>・<see cref="StoreFormat"/>）
    /// </summary>
    public string ItemLoadCacheFile => Path.Combine(Root, ItemLoadCache.FileName);

    public string NotificationsFile => Path.Combine(Root, "notifications.json");

    /// <summary>通知に残す件数を超えた古い既読・解消済みの保管庫（月ごとの <c>yyyy-MM.jsonl.gz</c>。<see cref="Storage.NotificationArchive"/>）。</summary>
    public const string NotificationArchiveDirName = NotificationArchive.DirName;

    public string NotificationArchiveDir => Path.Combine(Root, NotificationArchiveDirName);

    /// <summary>検索の履歴。人が読めるので、要らない行を手で消せる</summary>
    public string SearchHistoryFile => Path.Combine(Root, "search-history.json");

    /// <summary>保存した検索。名前を付けて残した検索の並び。人が読めるので、手で並べ替え・消せる</summary>
    public string SavedSearchesFile => Path.Combine(Root, "saved-searches.json");

    /// <summary>「最近」の足跡。itemのJSONを足跡で埋めないために分けてある</summary>
    public string RecentFile => Path.Combine(Root, "recent.json");

    /// <summary>改変の記録。1改変1ファイル（1つにまとめると壊れたときに全部失う）</summary>
    public string ModificationsDir => Path.Combine(Root, "modifications");

    public string ModificationFile(string id) => Path.Combine(ModificationsDir, $"{StoreIds.RequireModificationId(id)}.json");

    /// <summary>
    /// 改変に貼った画像。<c>images/</c> 直下は商品IDのフォルダが並ぶ場所なので、
    /// ショップアイコンの <c>_shops</c> と同じ避け方にする
    /// （<c>mod-</c> で始まる商品IDが将来出ない保証が無い）。
    /// </summary>
    public string ModificationImagesDir(string id) => Path.Combine(ImagesDir, "_mods", StoreIds.RequireModificationId(id));

    /// <summary>
    /// 持っていないアバターの1枚目（U18）。持っているアバターは商品の画像を使うので、ここには置かない。
    /// <c>images/</c> 直下は商品IDのフォルダが並ぶ場所なので、<c>_shops</c>・<c>_mods</c> と同じ避け方にする
    /// </summary>
    public string AvatarImagesDir(string avatarItemId) => Path.Combine(AvatarImagesRoot, StoreIds.RequireItemId(avatarItemId));

    /// <summary>持っていないアバターの1枚目の置き場の親（<c>images/_avatars</c>）。消す前に、この中に収まるかを確かめる</summary>
    public string AvatarImagesRoot => Path.Combine(ImagesDir, "_avatars");

    /// <summary>
    /// 共通素体に人が付けた画像（<c>images/_bases</c>）。素体は名前がキーで、改名・統合で名前が変わるので、素体ごとのフォルダにせず平らに置く
    /// （名前は中身のハッシュ）。<c>_shops</c>・<c>_mods</c> と同じく、商品IDのフォルダと重ならない名前にする
    /// </summary>
    public string BaseImagesDir => Path.Combine(ImagesDir, "_bases");

    /// <summary>改変に貼った画像の置き場の親（<c>images/_mods</c>）。消す前に、この中に収まるかを確かめる</summary>
    public string ModificationImagesRoot => Path.Combine(ImagesDir, "_mods");

    public string ShopBannersFile => Path.Combine(Root, "shop-banners.json");

    /// <summary>ショップに人が付けた星とメモ。バナーの取得の記録（機械が書く）とは分ける。</summary>
    public string ShopNotesFile => Path.Combine(Root, "shops.json");

    /// <summary>人が足した変換の組（<see cref="Models.ConversionPairFile"/>）。商品の変換扱いとは別に、組だけを1ファイルに持つ。</summary>
    public string ConversionPairsFile => Path.Combine(Root, "conversion-pairs.json");

    /// <summary>外のソフトの情報（拡張データ。<see cref="ExtensionRepository"/>）。名前空間ごとのフォルダを持つ。</summary>
    public string ExtensionsDir => Path.Combine(Root, "extensions");

    /// <summary>
    /// 検索用に読んだ拡張の値の控え（名前空間ごとに <c>&lt;名前空間&gt;.cache</c>。<see cref="ExtensionSearchCache"/>）。消しても次の起動で全部読み直して作り直す。
    /// <c>extensions/</c> の外に置くのは、<c>extensions/&lt;名前空間&gt;/</c> の *.json は情報の量（Usage）と付け先の一覧が数えるため。
    /// 名前が .cache で終わるので、バックアップの書き出しには入らない（<see cref="BackupArchive"/>）
    /// </summary>
    public string ExtensionSearchCacheDir => Path.Combine(Root, ExtensionSearchCache.FolderName);

    /// <summary>YouTube の動画のタイトルの控え（30日で取り直す・<see cref="Models.VideoTitleRecord"/>）。</summary>
    public string VideoTitlesFile => Path.Combine(Root, "video-titles.json");

    /// <summary>ドライブ文字と、そこに見えたボリュームの通し番号の組。外付けの文字が変わっても同じボリュームと分かるため</summary>
    public string VolumesFile => Path.Combine(Root, "volumes.json");

    /// <summary>画面が覚えている状態（<see cref="Models.UiState"/>）。消してよい（次の起動が既定の見た目で始まるだけ）</summary>
    public string UiStateFile => Path.Combine(Root, "ui-state.json");

    /// <summary>新しい版の確認の記録（最後に確かめた日時・最新の版・閉じた版）。</summary>
    public string UpdateCheckFile => Path.Combine(Root, "update-check.json");

    /// <summary>失敗の書き残し（<see cref="Diagnostics.AppLog"/>）。消してよい</summary>
    public string LogFile => Path.Combine(Root, "logs", "app.log");

    public string EditSessionFile => Path.Combine(Root, "edit-session.json");

    /// <summary>未確定の画面で押して、まだ終わっていない登録の列（<see cref="Models.QueuedRegistration"/>）。次の起動で続ける</summary>
    public string RegistrationQueueFile => Path.Combine(Root, "registration-queue.json");

    /// <summary>
    /// 未確定の自動検索の控え（<see cref="Resolution.CandidateSearchCache"/>・ユーザ判断 2026-11-11）。保存先の直下の .json なので、
    /// 引越し・書き出し・形式を上げる前の控えにそのまま付いていく
    /// </summary>
    public string UnresolvedSearchesFile => Path.Combine(Root, "unresolved-searches.json");

    /// <summary>始めて、まだ終わっていない操作（IDの変更・タグや属性の名前の変更。<see cref="Models.PendingOperation"/>）。次の起動で続ける</summary>
    public string PendingOperationsFile => Path.Combine(Root, "pending-operations.json");

    public string ScanCacheFile => Path.Combine(Root, "scan-cache.json");

    /// <summary>
    /// unitypackage の中身の全部のパスの控え。zip のハッシュごとに1ファイル。
    /// 1つのファイルにまとめると、2000件の規模で数十MBを書くたびに丸ごと書き直すことになるので分ける。
    /// 消しても作り直せる（取り込みの裏で読み直す）
    /// </summary>
    public string UnityPackagesDir => Path.Combine(Root, "unitypackages");

    /// <summary>zip の中の画像の大きさと CRC の控え（<see cref="ZipImageStore"/>）。</summary>
    public string ZipImagesDir => Path.Combine(Root, "zipimages");

    public string ZipImageFile(string hash) => Path.Combine(ZipImagesDir, StoreIds.RequirePackageHash(hash).ToUpperInvariant() + ".json");

    /// <summary>
    /// プロジェクトの中を調べた結果の控え（<see cref="UnityScanStore"/>）。見つかった商品は調べ直せるが、VPM の履歴は前の控えから引き継いで足す物で作り直せないので、
    /// 書き出しと形式の控えに入れる。
    /// </summary>
    public const string UnityScansDirName = "unityscans";

    public string UnityScanFile(string key) => Path.Combine(Root, UnityScansDirName, key + ".json");

    public string UnityPackageFile(string hash) => Path.Combine(UnityPackagesDir, StoreIds.RequirePackageHash(hash).ToUpperInvariant() + ".json");

    /// <summary>中断した取り込みの記録。最後まで終われば消える。</summary>
    public string ImportStateFile => Path.Combine(Root, "import-state.json");

    public string SettingsFile => Path.Combine(Root, "settings.json");

    /// <summary>外から使う API が動いている所（ポート・トークン。API が書く）。</summary>
    public string ApiFile => Path.Combine(Root, ApiFileName);

    public const string ApiFileName = "api.json";

    /// <summary>外から使う API の設定（ポート・許可するオリジン。人と設定画面が書く）。</summary>
    public string ApiSettingsFile => Path.Combine(Root, "api-settings.json");

    /// <summary>外から使う API に許したソフトの一覧（トークンのハッシュ・権限。docs/spec/api-clients.md）。</summary>
    public string ApiClientsFile => Path.Combine(Root, ApiClientsFileName);

    public const string ApiClientsFileName = "api-clients.json";

    public string LockFile => Path.Combine(Root, "app.lock");

    public string ItemFile(string itemId) => Path.Combine(ItemsDir, $"{StoreIds.RequireItemId(itemId)}.json");

    /// <summary>
    /// アプリが最後に書いた商品の記録の控え（<c>items/.prev/{id}.json</c>。ユーザ判断 2026-10-05）。
    /// 本体が手で直して壊れたとき・ディスクや同期ソフトの事故で読めなくなったときに、通知の画面から戻す元。
    /// 全件の読み込みは <c>items</c> の直下だけを列挙するので、ここの物は商品に数えない
    /// </summary>
    public string ItemCopyFile(string itemId) => Path.Combine(ItemsDir, ".prev", $"{StoreIds.RequireItemId(itemId)}.json");

    /// <summary>
    /// 読めなかった商品の記録をよけておく所（<c>items/_broken</c>）。戻す・作り直すときに本体をここへ移す。
    /// 消さずに残すのは、壊れた中にしか無い入力（タグ・メモ）を後から手で救えるようにするため
    /// </summary>
    public string BrokenItemsDir => Path.Combine(ItemsDir, "_broken");

    /// <summary>表示用の説明HTML。検索には使わないので、開いた時だけ読む。</summary>
    public string ItemHtmlFile(string itemId) => Path.Combine(ItemsDir, $"{StoreIds.RequireItemId(itemId)}.h2.html");

    public string ItemImagesDir(string itemId) => Path.Combine(ImagesDir, StoreIds.RequireItemId(itemId));

    /// <summary>
    /// ショップのアイコン置き場。商品IDと衝突しないよう、専用の名前にしてある
    /// （<c>images/</c> 直下は商品IDのフォルダが並ぶ場所なので）。
    /// </summary>
    public string ShopIconsDir => Path.Combine(ImagesDir, "_shops");

    /// <summary>
    /// ショップのアイコン。名前に元URLのハッシュを含める。
    ///
    /// ショップがアイコンを差し替えると商品JSONのURLが変わるので、
    /// 名前も変わって別ファイルになり、次のitem取得で自動的に落とし直される。
    /// 商品画像と同じ考え方（あちらは差し込みで番号がずれるのを避けるため）。
    /// </summary>
    public string ShopIconFile(string subdomain, string? thumbnailUrl)
        => Path.Combine(
            ShopIconsDir,
            thumbnailUrl is null
                ? $"{Sanitize(subdomain)}.webp"
                : $"{Sanitize(subdomain)}_{ShortHash.Of(thumbnailUrl)}.webp");

    /// <summary>
    /// 手元にあるショップのアイコンを探す。
    ///
    /// 名前にURLのハッシュが入るので、差し替えがあると複数残る。
    /// 出すのは一番新しく取ったもの（古いものは商品画像と同じく消さずに残す）。
    /// 読む側がURLを知らなくて済むので、取得元が増えても表示は変わらない。
    /// </summary>
    public string? FindShopIcon(string subdomain)
    {
        if (!Directory.Exists(ShopIconsDir))
        {
            return null;
        }

        return Directory
            .EnumerateFiles(ShopIconsDir, $"{Sanitize(subdomain)}_*.webp")
            .Where(path => !path.EndsWith("_banner.webp", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    /// <summary>
    /// アイコンの置き場を1回だけ列挙した表。多くの店を続けて引く所（ショップ一覧の集計）で使う。
    /// 店ごとに <see cref="FindShopIcon"/> を呼ぶと置き場を店の数だけ列挙してしまう。
    /// </summary>
    public ShopIconIndex ReadShopIconIndex() => ShopIconIndex.Read(ShopIconsDir);

    public string ShopBannerFile(string subdomain)
        => Path.Combine(ShopIconsDir, $"{Sanitize(subdomain)}_banner.webp");

    /// <summary>サブドメインはURLの一部なので概ね安全だが、念のためファイル名に使えない字を落とす。</summary>
    internal static string Sanitize(string name)
        => string.Concat(name.Select(character =>
            Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(ItemsDir);
        Directory.CreateDirectory(ImagesDir);
    }
}

using Chmonos.Core.Scanning;

namespace Chmonos.Core.Commands;

/// <summary>
/// UIからバックエンドへの依頼。UIはこれを組み立てて渡すだけで、実処理には触れない。
/// 継承をこのファイル内に閉じているので、ケースの一覧はここを見れば分かる。
///
/// 参照実装（vrc-osc-recorder）と違い、結果は相関IDとポーリングではなく戻り値で返す。
/// あちらはOSC受信という継続的な外部イベント源のために非同期のチャネルが要ったが、
/// こちらの操作は全て「ユーザの操作に対する応答」なので、その仕組みは要らない。
/// </summary>
public abstract record UiCommand
{
    private protected UiCommand() { }

    /// <summary>指定フォルダを取り込む（走査 → BoothID解決 → BOOTH取得）。</summary>
    /// <summary>
    /// フォルダを取り込む。<paramref name="Work"/> は走っている最中にも足せるので、
    /// 画面は同じ集合に積むだけでよく、2本目の取り込みを起こさずに済む。
    /// </summary>
    public record ScanFolders(Scanning.ImportWorkSet Work) : UiCommand
    {
        public ScanFolders(IReadOnlyList<string> folders)
            : this(new Scanning.ImportWorkSet(folders))
        {
        }
    }

    /// <summary>
    /// 未確定ファイルに商品IDを与えて確定させる。
    /// <paramref name="RequestsLeft"/> は、手元に無い商品を取るときの BOOTH への問い合わせの残りの数（画面が目安の時間を出す。問い合わせの間隔と順番は変わらない）。
    /// </summary>
    public record AssignItemId(string Hash, string ItemId, IProgress<int>? RequestsLeft = null) : UiCommand;

    /// <summary>
    /// 未確定ファイルを「BOOTHに無い商品」として登録する。
    /// 仮IDを与えるので、BOOTHへは問い合わせない。
    /// 複数のファイルを1つの商品にまとめるときも1回の命令で渡す（ユーザ指示 2026-10-02：選んだ物をまとめて仮IDで登録したい）。
    /// 仮IDは先頭のファイルから決まる。1件ずつ命令を重ねると、途中で失敗したときに半分だけ登録された商品が残る
    /// </summary>
    public record RegisterLocalItem(IReadOnlyList<string> Hashes, string DisplayName) : UiCommand
    {
        public RegisterLocalItem(string hash, string displayName)
            : this([hash], displayName)
        {
        }
    }

    /// <summary>
    /// ファイルを持たない「BOOTHに無い商品」を名前だけで作る（2026-11-20 のメモ「ファイルの無いlocalItemが作成できない」）。
    /// 仮IDは乱数で決める（<see cref="Models.LocalItemId.NewUnique"/>）。BOOTHへは問い合わせない。ファイルは後から商品ページで追加する
    /// </summary>
    public record CreateLocalItem(string DisplayName) : UiCommand;

    /// <summary>
    /// 未確定ファイルを、BOOTHで見つからなかった商品IDのまま登録する（ユーザ判断 2026-09-29）。
    /// 「BOOTHで公開されていない」商品として持ち、⑦で確かめ直して、公開されたら情報を取る。BOOTHへは問い合わせない。
    /// </summary>
    public record AssignUnpublishedItemId(string Hash, string ItemId, string DisplayName) : UiCommand;

    /// <summary>
    /// 設定を変える。変え方を関数で渡し、ディスクの今の設定に錠の中で当てる（技術的負債 1-1・1-4）。
    /// 画面は自分の写しを丸ごと書かない——別の画面が書いた項目を古い値で消してしまう。
    /// </summary>
    public record ChangeSettings(Func<Models.AppSettings, Models.AppSettings> Change) : UiCommand;

    /// <summary>画面が覚えている状態（ui-state.json）を変える。設定と同じく変え方を関数で渡す。</summary>
    public record ChangeUiState(Func<Models.UiState, Models.UiState> Change) : UiCommand;

    // ---- アバターの登録簿（アバター画面）。前は画面がサービスを直に呼んでいた（技術的負債 3-1） ----

    /// <summary>アバターに名前を付ける。空にすると自動の名前に戻る。</summary>
    public record SetAvatarName(string ItemId, string Name) : UiCommand;

    public record SetAvatarMemo(string ItemId, string? Memo) : UiCommand;

    /// <summary>手で「持っている」にする（ファイルが無くても持っている扱い）。</summary>
    public record SetAvatarOwned(string ItemId, bool Owned) : UiCommand;

    /// <summary>アバターとして扱うかを手で決める。null で規則の判定に戻す。</summary>
    public record SetAvatarOverride(string ItemId, bool? Value) : UiCommand;

    /// <summary>
    /// 商品を、人がアバターと指定した物として登録簿に載せる（無ければ作る。ユーザ判断 2026-10-07）。
    /// 作者がカテゴリを3Dキャラクターにしていないと、登録簿に載らず、アバターの管理から扱いを変えられなかった
    /// </summary>
    public record RegisterAvatar(string ItemId) : UiCommand;

    /// <summary>アバターの共通素体を決める。null で所属を外す。</summary>
    public record SetAvatarBase(string ItemId, string? BaseName) : UiCommand;

    /// <summary>アバターをこの素体から外す。名前から推した仲間も外せる（印を立てる。メモ46）。</summary>
    public record RemoveAvatarFromBase(string ItemId, string BaseName) : UiCommand;

    /// <summary>共通素体の一致から衣装の互換を広げるか。</summary>
    public record SetBaseInferClothing(string Name, bool Infer) : UiCommand;

    /// <summary>共通素体の中のアバターの並びを決める（商品ID の順）。null で並べていない状態（既定の順）に戻す。</summary>
    public record SetBaseMemberOrder(string Name, IReadOnlyList<string>? Order) : UiCommand;

    /// <summary>共通素体に配布商品を結ぶ。null で外す。</summary>
    public record SetBaseItemId(string Name, string? ItemId) : UiCommand;

    /// <summary>共通素体に画像を1枚付ける（前の画像と差し替える）。商品の画像と同じ圧縮を通す（ユーザ判断 2026-11-20・152）</summary>
    public record SetBaseImage(string Name, byte[] Bytes) : UiCommand;

    /// <summary>共通素体に付けた画像を外す。表示は素体の商品の1枚目に戻る</summary>
    public record RemoveBaseImage(string Name) : UiCommand;

    /// <summary>共通素体の名前を変える。商品の宣言も書き換える（結果は書き換えた商品の数）。</summary>
    /// <param name="NoMerge">
    /// 新しい名前の素体が既にあっても統合しない（ローカル API の道。統合は取り消せないので画面に残す）。
    /// そのときは何も変えずに <see cref="CommandResult.BaseNameTaken"/> を返す。確かめは登録簿の錠の中で行う（Codex の点検 2026-12-06）
    /// </param>
    public record RenameBase(string OldName, string NewName, bool NoMerge = false) : UiCommand;

    /// <summary>共通素体を消す。取り消せない（結果は書き換えた商品の数）。</summary>
    public record DeleteBase(string Name) : UiCommand;

    /// <summary>共通素体を手で足す（結果は <see cref="CommandResult.BaseAdded"/>）。検出し直しでは消えない。</summary>
    public record AddBase(string Name) : UiCommand;

    public record AddAvatarAlias(string ItemId, string Text) : UiCommand;

    public record RemoveAvatarAlias(string ItemId, string Text) : UiCommand;

    /// <summary>BOOTH に問い合わせてアバターかどうかを確かめ直す。</summary>
    public record RecheckAvatar(string ItemId) : UiCommand;

    // ---- 編集キューの位置（edit-session.json） ----

    /// <summary>
    /// 順番を積み直す。保存した印は空に戻る。入り直して順番を詰めたときは位置も一緒に渡す
    /// （順番と位置を2回に分けて書くと、間で落ちたときに位置が先頭に戻る）。
    /// </summary>
    public record StartEditSession(IReadOnlyList<string> ItemIds, int Index = 0) : UiCommand;

    public record AdvanceEditSession(int Index) : UiCommand;

    public record NoteEditSaved(string ItemId) : UiCommand;

    /// <summary>商品番号を付け替えたので、編集キューの中の番号も付け替える。</summary>
    public record ReplaceEditSessionItemId(string FromId, string ToId) : UiCommand;

    public record ClearEditSession() : UiCommand;

    /// <summary>
    /// まだ終わっていない登録の列（registration-queue.json）を変える。列を持つのは主画面1つで、積む・済んだ・やめたを変え方で渡す（メモ60）。
    /// </summary>
    public record ChangeRegistrationQueue(Func<List<Models.QueuedRegistration>, List<Models.QueuedRegistration>> Change) : UiCommand;

    // ---- 設定画面から戻す操作 ----

    public record UnhideItem(string ItemId) : UiCommand;

    /// <summary>「この商品のものではない」と外した記録を捨てる。まとめて渡せる（1つの商品は1回だけ書く）。</summary>
    public record ForgetDetached(IReadOnlyList<Services.DetachedKey> Records) : UiCommand;

    /// <summary>
    /// 管理から外したファイルを戻す（元の場所に在れば、その場で未確定に戻す。結果は CommandResult.ExclusionLifted）。
    /// まとめて渡せる：数千件でも除外と未確定の記録はそれぞれ1回だけ書く（open.md 132・171）
    /// </summary>
    public record RestoreExcluded(IReadOnlyList<string> Hashes) : UiCommand;

    /// <summary>既にどこかの商品が持っているファイルを、未確定の一覧から取り除く（結果は取り除いた数）。</summary>
    public record ReconcileUnresolved() : UiCommand;

    // ---- BOOTH への問い合わせ（画面が BoothClient・ShopService を直に呼んでいた。優先度は CommandHandler の中で決める） ----

    /// <summary>手元に無い店のアイコンを順に取る（ショップの一覧を開いたとき・梯子の⑥）。<paramref name="OnFetched"/> は1件ごとに呼ぶ。</summary>
    public record SyncShopIcons(
        IReadOnlyList<Services.ShopSummary> Shops,
        Func<string, string, Task>? OnFetched = null) : UiCommand;

    /// <summary>ショップの画面を開いたときに、バナーが手元に無ければ取る。</summary>
    public record EnsureShopBanner(string Subdomain) : UiCommand;

    /// <summary>ショップのバナーとアイコンを取り直す（人が押した）。</summary>
    public record RefreshShopImages(string Subdomain) : UiCommand;

    /// <summary>ブラウザから落とされた BOOTH の画像を取る（画像置き場の URL だけ。確かめるのは DropRouting）。</summary>
    public record FetchBoothImage(string Url) : UiCommand;

    /// <summary>検索の履歴を変える（積む・消す・全部消す）。変え方を関数で渡し、錠の中で今の履歴に当てる。</summary>
    public record ChangeSearchHistory(Func<Services.SearchHistoryList, Services.SearchHistoryList> Change) : UiCommand;

    /// <summary>保存した検索を変える（保存・上書き・名前の変更・削除・並べ替え）。変え方を関数で渡し、錠の中で今の並びに当てる。</summary>
    public record ChangeSavedSearches(Func<Services.SavedSearchList, Services.SavedSearchList> Change) : UiCommand;

    /// <summary>
    /// ショップの星・メモを変える（shops.json・ユーザ判断 2026-09-16）。変え方を関数で渡し、錠の中で今の値に当てる。
    /// <paramref name="NameHint"/> は見分け用の名前の控え、<paramref name="Uuid"/> はサブドメインが変わったときの手がかり。
    /// </summary>
    public record ChangeShopNote(
        string Subdomain,
        string? NameHint,
        string? Uuid,
        Func<Models.ShopNoteRecord, Models.ShopNoteRecord> Change) : UiCommand;

    /// <summary>
    /// 人が足した変換の組を変える（conversion-pairs.json・ユーザ判断 2026-11-20）。変え方（<see cref="Services.ConversionPairs"/> の足す・外す）を関数で渡し、
    /// 錠の中で今の値に当てる。
    /// </summary>
    public record ChangeConversionPairs(Func<Models.ConversionPairFile, Models.ConversionPairFile> Change) : UiCommand;

    /// <summary>
    /// 外のソフトの情報の宣言を変える（extensions/&lt;名前空間&gt;/schema.json。docs/spec/local-api-extensions.md）。
    /// 変え方を関数で渡し、錠の中で今の宣言に当てる（断るときは関数が null を返し、理由は呼び手が関数の外へ控える）。
    /// <see cref="ReplaceUnreadable"/> は今の宣言が読めない時に無い物として当てる（宣言の PUT だけ。<c>ExtensionRepository.ChangeSchemaAsync</c>）
    /// </summary>
    public record ChangeExtensionSchema(string Namespace, Func<Models.ExtensionSchemaFile?, Models.ExtensionSchemaFile?> Change) : UiCommand
    {
        public bool ReplaceUnreadable { get; init; }
    }

    /// <summary>
    /// 外のソフトの情報の値を変える（extensions/&lt;名前空間&gt;/&lt;付け先&gt;/&lt;鍵&gt;.json）。変え方には錠の中で今の宣言と値を渡す
    /// （宣言の置き換えと重ねない。値の確かめは今の宣言に当てる）。断るときは関数が null を返し、理由は呼び手が関数の外へ控える。
    /// <paramref name="ChangedBy"/> は変化の知らせの <c>changedBy</c>（ソフトはその名前空間・人は <see cref="Storage.ExtensionWriters.User"/>）。
    /// 起点（<see cref="CommandOrigin"/>）から推さずに名指しさせるのは、試験の組み立てが API の命令を起点を付けずに流すため。
    /// null なら置き場は知らせない：まとめて書く口（<c>POST /v1/extensions/{ns}/batch</c>）が、書き終えてから付け先の種類ごとに1件にまとめて流す
    /// （1件ずつ流すと、数千件の同期で知らせの控えからあふれる。ユーザ判断 2026-12-01）
    /// </summary>
    public record ChangeExtensionValues(
        string Namespace,
        Storage.ExtensionTarget Target,
        Func<Models.ExtensionSchemaFile?, Models.ExtensionValueFile?, Models.ExtensionValueFile?> Change,
        string? ChangedBy) : UiCommand;

    /// <summary>
    /// 外のソフトの情報の欄を値ごと消し始める（<c>DELETE /v1/extensions/{ns}/fields/{key}</c>）。やりかけの記録と宣言の印までを待ち、
    /// 全部の付け先から値を消す本体は裏で走る。記録を書けなければ始めず失敗を返す。結果は <see cref="CommandResult.ExtensionFieldDeleteStarted"/>
    /// </summary>
    public record DeleteExtensionField(string Namespace, string Key) : UiCommand;

    /// <summary>
    /// 外のソフトの情報を名前空間ごと消す（設定の「つないでいるソフト」の「情報を消す」）。値とメモ欄を全部消し、宣言は残す。
    /// 変化の知らせは changedBy が user。結果は <see cref="CommandResult.ExtensionNamespaceValuesDeleted"/>
    /// </summary>
    public record DeleteExtensionNamespaceValues(string Namespace) : UiCommand;

    /// <summary>
    /// 編集画面の「保存」で、人が直せる欄（<c>editable</c>）の値を書く（<see cref="Services.ExtensionEdits"/>）。直した欄だけを書き、
    /// 開いた後にソフトが同じ欄を変えていたら <paramref name="Choice"/> に従う（Ask なら書かずにぶつかりを返す）。知らせの changedBy は user。
    /// 結果は <see cref="CommandResult.ExtensionEditsSaved"/>
    /// </summary>
    public record SaveExtensionEdits(
        Storage.ExtensionTarget Target,
        IReadOnlyList<Services.ExtensionEdit> Edits,
        Services.ExtensionConflictChoice Choice = Services.ExtensionConflictChoice.Ask) : UiCommand;

    /// <summary>外のソフトのメモ欄を変える（値の横の &lt;鍵&gt;.memo.json）。メモが null ならファイルを消す。</summary>
    public record ChangeExtensionMemo(
        string Namespace,
        Storage.ExtensionTarget Target,
        Func<Models.ExtensionMemoFile?, Models.ExtensionMemoFile?> Change) : UiCommand;

    /// <summary>
    /// 動画のタイトルを控える（video-titles.json）。<paramref name="Title"/> が null なら控えを消す（非公開・削除で取れなくなった）。
    /// 書くついでに30日を過ぎた控えも落とす（YouTube の開発者ポリシー・<see cref="Services.VideoTitleBook"/>）。
    /// </summary>
    public record RememberVideoTitle(string VideoId, string? Title) : UiCommand;

    /// <summary>30日を過ぎた動画のタイトルの控えを消す（起動時）。結果は消した数。</summary>
    public record PruneVideoTitles() : UiCommand;

    /// <summary>IDを変更したら何が起きるかの下見。書き込まない。</summary>
    public record PlanItemIdChange(string FromId, string ToId) : UiCommand;

    /// <summary>商品まるごとを別のIDへ移す。移し終えたら元の商品は消える。</summary>
    public record ChangeItemId(
        string FromId,
        string ToId,
        IReadOnlySet<int>? SkippedPurchases = null) : UiCommand;

    /// <summary>自分で足す画像を1枚入れる。BOOTHと同じ圧縮を通す。</summary>
    public record AddUserImage(string ItemId, byte[] Bytes, string? Caption = null) : UiCommand;

    /// <summary>自分で足した画像を消す。ファイルごと消える。</summary>
    public record RemoveUserImage(string ItemId, string FileName) : UiCommand;

    /// <summary>自分で足した画像の並びを1つ動かす（-1 で前へ、+1 で後ろへ）。</summary>
    public record MoveUserImage(string ItemId, string FileName, int Delta) : UiCommand;

    /// <summary>サムネイルに使う1枚を指名する。null で指名を外す。</summary>
    public record PinThumbnail(string ItemId, string? FileName) : UiCommand;

    /// <summary>画像に役割を付ける。出どころから決まる値と同じなら記録されない</summary>
    public record SetImageRole(
        string ItemId,
        string FileName,
        Models.ImageRole Role,
        bool IsUserAdded) : UiCommand;

    /// <summary>1件のitemをBOOTHから取り直す。</summary>
    public record RefreshItem(string ItemId) : UiCommand;

    /// <summary>この商品の未取得の画像を、行列の先頭で取る。</summary>
    public record FetchItemImages(string ItemId) : UiCommand;

    /// <summary>
    /// ファイルを持たない商品として登録する。
    /// 贈った商品や、気になっている未購入品の入口。取り込みからは入らない。
    /// </summary>
    public record RegisterItem(string ItemId) : UiCommand;

    /// <summary>
    /// ファイルを管理対象から外す。再スキャンで未確定に出てこなくなる。1個でもまとめてでもこれ1本で、記録は1回で書く
    /// （1個ずつ命令を呼ぶと、フォルダごと外したときに 5,000 個で2分半かかっていた）。
    /// 戻すときは同じ一覧と、結果（<see cref="CommandResult.FilesExcluded"/>）の足したハッシュを <see cref="UndoExclude"/> に渡す。
    /// </summary>
    public record ExcludeFiles(IReadOnlyList<Models.UnresolvedFile> Files, string? Reason = null) : UiCommand;

    /// <summary>
    /// 外した直後に戻す。外す前の未確定の記録を戻し、除外の記録からは <paramref name="ExcludedHashes"/>（今回足した物）だけを消す。
    /// 前は一覧のハッシュで全部消していて、前から除外していた物の記録（日時・理由）まで消えていた（2026-10-05）。
    /// </summary>
    public record UndoExclude(IReadOnlyList<Models.UnresolvedFile> Files, IReadOnlyCollection<string> ExcludedHashes) : UiCommand;

    /// <summary>アーカイブの展開先フォルダを削除する。展開元のzipが残っていることを確かめてから消す。</summary>
    public record RemoveUnpackedFolders(IReadOnlyList<UnpackedFolder> Folders) : UiCommand;

    /// <summary>
    /// 同じ中身のファイルの1か所をごみ箱へ送る（統計の「空けられる場所」。ユーザ判断 2026-11-20）。
    /// 同じ中身のほかのファイルが今も在ると確かめてから送る。<paramref name="Hash"/> は記録のハッシュ
    /// </summary>
    public record RemoveDuplicatePlace(string Hash, string Path) : UiCommand;

    /// <summary>
    /// zip と展開したフォルダの組で、zip だけをごみ箱へ送る（統計の「空けられる場所」。ユーザ判断 2026-11-20。展開したフォルダには触らない）。
    /// 展開したフォルダが今も在ると確かめてから送る
    /// </summary>
    public record RemoveArchiveOfUnpacked(string ItemId, string Path) : UiCommand;

    /// <summary>
    /// 画面の入力を保存する。<c>local</c> のうち <paramref name="Owns"/> で名指しした項目だけを書く。
    /// 名指ししなかった項目は、保存の直前に読み直したものが残る。
    /// </summary>
    public record SaveItemLocal(
        string ItemId,
        Models.LocalBlock Local,
        IReadOnlyCollection<Models.LocalField> Owns) : UiCommand;

    /// <summary>
    /// 商品の欄を、錠の中で今の値に当てて変える（<paramref name="Owns"/> の欄だけ）。外から使う API の足し引き（タグを1つ足す・属性を1つ書く）が使う：
    /// 読んでから値ごと書くと、間に画面や別の要求が書いた分を消す。
    /// <paramref name="Change"/> が null を返すと商品が無いときと同じ答え（失敗）になるので、変える物が無いときも今の値を返す（中身が同じなら書かない）
    /// </summary>
    public record ChangeItemLocal(
        string ItemId,
        Func<Models.LocalBlock, Models.LocalBlock?> Change,
        IReadOnlyCollection<Models.LocalField> Owns) : UiCommand;

    /// <summary>
    /// 確認待ちの対応アバターを確認済みにする（商品ページ・編集画面の札・右クリック・「すべて確認済みにする」）。
    /// 名指しした ID のうち、今の記録で確認待ちの物だけを錠の中で変える。
    /// </summary>
    public record ConfirmAvatars(string ItemId, IReadOnlyList<string> AvatarItemIds) : UiCommand;

    /// <summary>
    /// 選んだ商品へ同じ変更をまとめて当てる（選択の帯のタグ・属性・お気に入り・非表示・更新の通知。ユーザ判断 2026-11-20）。
    /// 商品ごとに錠の中で今の値に当て、既にそうなっている商品は書かずに数える。結果は <see cref="CommandResult.ItemsChanged"/>
    /// </summary>
    public record ChangeItems(IReadOnlyList<string> ItemIds, Services.BulkItemChange Change) : UiCommand;

    /// <summary>
    /// 対応アバター・共通素体の行を足す・消す・戻す（商品ページ・編集画面）。変え方を渡し、**錠の中で今の一覧に当てる**
    /// （点検22：画面の写しの一覧を丸ごと書き戻すと、開いている間に検出が足した・確認済みにした行を古い一覧に戻した）。
    /// 変えない方は null。
    /// </summary>
    public record ChangeAvatarLinks(
        string ItemId,
        Func<IReadOnlyList<Models.AvatarLink>, IReadOnlyList<Models.AvatarLink>>? Avatars = null,
        Func<IReadOnlyList<Models.AvatarBaseLink>, IReadOnlyList<Models.AvatarBaseLink>>? Bases = null) : UiCommand;

    /// <summary>
    /// 商品の「変換扱い」（プロファイルとして扱うか・つなぎ先）を変える（商品ページの「変換扱い」の欄。<c>docs/spec/conversion.md</c>）。
    /// 変え方を渡し、**錠の中で今の値に当てる**（開いている間に見回りが推した値を書き直していても、古い写しで戻さない）。
    /// 変え方は <see cref="Services.ConversionEdits"/> の関数で作る（何も決めていない形を null に揃える）
    /// </summary>
    public record ChangeConversion(
        string ItemId,
        Func<Models.ConversionSetting?, Models.ConversionSetting?> Change) : UiCommand;

    /// <summary>userTagをマスタへ追加する。<paramref name="Sub"/> を省くとトップだけを足す。</summary>
    public record AddUserTag(string Top, string? Sub = null) : UiCommand;

    /// <summary>属性をマスタへ追加する。</summary>
    public record AddAttribute(string Name) : UiCommand;

    /// <summary>
    /// userTagを改名する。<paramref name="Sub"/> を省くとトップの改名。
    /// item側は名前で参照しているので全itemの書き換えを伴い、既存の名前を指すと統合になる。
    /// </summary>
    public record RenameUserTag(string Top, string? Sub, string NewName) : UiCommand;

    /// <summary>userTagをマスタから消し、付けていたitemからも外す。<paramref name="Sub"/> を省くとトップ。</summary>
    public record DeleteUserTag(string Top, string? Sub = null) : UiCommand;

    /// <summary>userTagのメモを書き換える。item側には影響しない。</summary>
    public record SetUserTagMemo(string Top, string? Sub, string? Memo) : UiCommand;

    /// <summary>
    /// userTagを並べ替える。<paramref name="Top"/> を省くとトップレベル、指定するとその配下のサブ。
    /// マスタの並びは検索の絞り込みや編集の候補にそのまま出るので、追加順に縛られないようにする。
    /// </summary>
    public record ReorderUserTags(IReadOnlyList<string> Names, string? Top = null) : UiCommand;

    /// <summary>
    /// サブレベルを別のトップへ移す。削除して付け直すとitemの割当てが失われるので、
    /// 移動を専用の操作として持つ。
    /// </summary>
    /// <param name="DropEmptySourceTop">
    /// サブが無くなった元のトップをitemから外すか。他の理由で付いている可能性があるので、
    /// アプリでは決めずにユーザに聞く。
    /// </param>
    public record MoveUserTagSub(string FromTop, string Sub, string ToTop, bool DropEmptySourceTop) : UiCommand;

    /// <summary>
    /// 小分類を持たない大分類を、別の大分類の小分類にする。付いていた商品は「入れ先＋小分類（元の名前）」に書き換わる。
    /// 小分類を持つ大分類では断る（<see cref="CommandResult.Failed"/>）。
    /// </summary>
    public record NestUserTagTop(string Top, string IntoTop) : UiCommand;

    /// <summary>
    /// 属性を改名する。既存の名前を指すと統合になり、両方に値が入っているitemでは
    /// <paramref name="Keep"/> の側の値を残す。
    /// </summary>
    public record RenameAttribute(
        string OldName,
        string NewName,
        Services.AttributeMergeValue Keep = Services.AttributeMergeValue.KeepTarget) : UiCommand;

    /// <summary>属性をマスタから消し、付けていたitemからも評価を外す。</summary>
    public record DeleteAttribute(string Name) : UiCommand;

    /// <summary>属性のメモを書き換える。item側には影響しない。</summary>
    public record SetAttributeMemo(string Name, string? Memo) : UiCommand;

    // --- 改変の記録 ---

    /// <summary>改変を作る。アバターが登録簿に無ければその場で足す</summary>
    public record CreateModification(string AvatarItemId, string Name) : UiCommand;

    /// <summary>
    /// 改変を複製する。外した行・blueprint ID・写真は写さない。
    /// 名前は画面の窓で聞いた物（feedback 2026-11-18）。null なら「〇〇のコピー」を Core が決める（外から使う道と前の呼び方のため）。
    /// <paramref name="AvatarItemId"/> は複製先のアバター（U9・2026-12-01）。null なら複製元と同じアバター
    /// </summary>
    public record DuplicateModification(string Id, string? Name = null, string? AvatarItemId = null) : UiCommand;

    /// <summary>
    /// 今ある改変のアバターを変える（U9・ユーザ判断 2026-12-01）。ID と写真はそのまま。元のアバターの商品の行と行の「確認した」を外し、
    /// <paramref name="ClearBlueprint"/> なら blueprint ID も外す。保存した検索の、前のアバターの下のこの改変も新しいアバターの下へ移す。
    /// 結果は <see cref="CommandResult.ModificationAvatarChanged"/>
    /// </summary>
    public record ChangeModificationAvatar(string Id, string AvatarItemId, bool ClearBlueprint) : UiCommand;

    /// <summary>改変を消す。**貼った画像も一緒に消える**。聞くのは画面側</summary>
    public record DeleteModification(string Id) : UiCommand;

    public record RenameModification(string Id, string Name) : UiCommand;

    public record SetModificationMemo(string Id, string? Memo) : UiCommand;

    /// <summary>VRChat の blueprint ID（<c>avtr_…</c>）。空で外す（ユーザ指示 2026-09-19）</summary>
    public record SetModificationBlueprintId(string Id, string? BlueprintId) : UiCommand;

    /// <summary>Unityプロジェクトを紐付ける。null で外す</summary>
    public record SetModificationProject(string Id, string? Path) : UiCommand;

    /// <summary>
    /// Unity プロジェクトの場所を付け替える（フォルダを移した・名前を変えた。ユーザ判断 2026-11-10）。
    /// 改変の紐付け・プロジェクトを調べた控え・保存した検索の条件の、<paramref name="From"/> を <paramref name="To"/> に替える。
    /// 結果は <see cref="CommandResult.UnityProjectRelocated"/>
    /// </summary>
    public record RelocateUnityProject(string From, string To) : UiCommand;

    /// <summary>
    /// 使ったものの更新の促しに、この改変で「確認した」を押す（改変ごと・ユーザ判断 2026-11-09・<c>docs/spec/used-updates.md</c>）。
    /// その商品の行（外した行を除く）に今の日時を書く。後でまた更新が来れば、行の札はまた出る。
    /// </summary>
    public record CheckModificationUpdate(string Id, string ItemId) : UiCommand;

    /// <summary>
    /// 商品ページの「確認した」：中身の更新の促しを、この商品では消す（<c>docs/spec/used-updates.md</c>）。
    /// 控えが無ければ何もしない。改変の行の札は改変ごとに確認するので、ここでは消さない。
    /// </summary>
    public record CheckContentUpdate(string ItemId) : UiCommand;

    /// <summary>使ったものを足す。**末尾に付く**（並びが導入の順）</summary>
    public record AddModificationMember(string Id, Models.ModificationMember Member) : UiCommand;

    /// <summary>使ったものをいくつか、1回の保存で足す。途中で失敗して一部だけ残ることが無い</summary>
    public record AddModificationMembers(string Id, IReadOnlyList<Models.ModificationMember> Members) : UiCommand;

    // 使ったものを指すのは**位置ではなく行そのもの**（ユーザ判断 2026-09-21・J5）。
    // 画面は読み込んだ時点の位置を送るので、その間に並びが変わると別の行に当たっていた。
    // 並びは配列の順のまま（人が並べ替えられる）で、指し方だけを変える

    /// <summary>外す・戻す（行と記録は残す。ユーザ指示 2026-09-19）。</summary>
    public record SetModificationMemberDetached(string Id, Models.ModificationMember Member, bool Detached) : UiCommand;

    /// <summary>完全に消す（外した行の「削除」から。記録も残らない）。</summary>
    public record RemoveModificationMember(string Id, Models.ModificationMember Member) : UiCommand;

    public record MoveModificationMember(string Id, Models.ModificationMember Member, int Delta) : UiCommand;

    /// <summary>商品の欄ごと動かす（送る順が商品ごとのとき。欄の中の行は一緒に動く。ユーザ判断 2026-11-20）。<c>Delta</c> は欄の数。</summary>
    public record MoveModificationItem(string Id, string ItemId, int Delta) : UiCommand;

    /// <summary>同じ商品の欄の中で行（ファイル）を動かす。ほかの商品の行の位置は変えない。</summary>
    public record MoveModificationMemberInItem(string Id, Models.ModificationMember Member, int Delta) : UiCommand;

    /// <summary>
    /// 手で足した使ったもの（どのファイルか分からない行）に、Unityへ送るときに選んだファイルを記録する。
    /// 2つ選べば、その行の場所に2行並ぶ
    /// </summary>
    public record RecordModificationMemberFiles(
        string Id, Models.ModificationMember Member, IReadOnlyList<Models.ModificationMember> Members) : UiCommand;

    /// <summary>
    /// 記録した使ったファイルを人が選び直す（ユーザ指示 2026-11-11）。<c>Files</c> が空なら記録を空に戻し、2つならその行の場所に2行並ぶ。
    /// 上の <see cref="RecordModificationMemberFiles"/> は「記録の無い行に、送るときに選んだ物を入れる」専用で、記録のある行・外した行は書かない
    /// （送る道の競合の守り）。選び直しはその守りを外すので、命令を分けた
    /// </summary>
    public record ChangeModificationMemberFiles(
        string Id, Models.ModificationMember Member, IReadOnlyList<Models.ModificationMemberFile> Files) : UiCommand;

    /// <summary>改変に画像を足す。商品と同じ圧縮を通す</summary>
    public record AddModificationImage(string Id, byte[] Bytes) : UiCommand;

    public record RemoveModificationImage(string Id, string FileName) : UiCommand;

    public record MoveModificationImage(string Id, string FileName, int Delta) : UiCommand;

    /// <summary>編集画面で最初から並べる属性かを切り替える</summary>
    public record SetAttributeDefault(string Name, bool IsDefault) : UiCommand;

    /// <summary>属性を並べ替える。並びは検索の候補にも編集の候補にもそのまま出る。</summary>
    public record ReorderAttributes(IReadOnlyList<string> Names) : UiCommand;

    /// <summary>確定する前にIDの中身を見る。既に持っていればBOOTHへは行かない。</summary>
    public record PreviewItem(string ItemId) : UiCommand;

    /// <summary>手掛かりの無いファイルについて、BOOTH内検索から候補を出す。</summary>
    /// <summary>
    /// 手掛かりの無いファイルについて、BOOTH内検索から候補を出す。
    /// このコマンドだけ進捗の受け口を持つ。取得を1件ずつ間隔を空けて行うため
    /// 待ち時間が長く、黙って待たせるわけにいかないため。
    /// <c>Listed</c> は未確定の一覧にあるファイルの場所。同じフォルダの兄弟の zip の間で変わる語（アバター名など）を検索語から外すのに使う。
    /// <c>Layout</c> は使う人が指定したフォルダの置き方から読んだフォルダ名（<c>docs/spec/folder-layout.md</c>）。画面が手元の商品と設定から組む（読むだけ）。
    /// <c>Owners</c> はこの対象で引く未確定のファイルのハッシュ。**控えのある対象なら、結果で控えを置き換える**（「再検索」。ユーザ判断 2026-11-11）。
    /// 控えの無い対象には書かない。
    /// </summary>
    public record ProposeCandidates(
        string FilePath,
        IProgress<Resolution.ResolveProgress>? Progress = null,
        IReadOnlyCollection<string>? Listed = null,
        Resolution.FolderLayoutHint? Layout = null,
        IReadOnlyCollection<string>? Owners = null) : UiCommand;

    /// <summary>
    /// 決まった・外した・未確定から消えたファイルを、自動検索の控えの持ち主から外す（持ち主の居なくなった控えは消す）。
    /// <c>Remaining</c> を渡したときは、<c>Hashes</c> ではなく「未確定に残っているファイル」だけを残す（一覧を全件読み直したとき）。
    /// </summary>
    public record ForgetCandidateSearches(
        IReadOnlyCollection<string> Hashes,
        IReadOnlySet<string>? Remaining = null) : UiCommand;

    /// <summary>
    /// BOOTH で見つからなくなった商品の、新しいIDの候補を探す（「IDを変える」の自動検索。ユーザ判断 2026-10-06）。
    /// **何も書かない。**選んだ候補はIDの欄に入るだけで、移すのは下見を見てから。
    /// 名前と場所は画面が手元の記録から読んで渡す（読むだけの処理は画面から直に呼んでよい）。
    /// </summary>
    public record FindReplacementItem(
        string FromId,
        string? PreviousName,
        string? ShopSubdomain,
        IReadOnlyList<string> Paths,
        IProgress<Resolution.ResolveProgress>? Progress = null) : UiCommand;

    /// <summary>
    /// 対応アバターを検出する（人が押したとき）。
    ///
    /// **取り込みの中の③とは別物。**あちらは待てるので <c>Detection</c> のまま、
    /// こちらは画面の前で結果を待っているので、ここを通して <c>User</c> に乗る。
    /// </summary>
    public record DetectAvatars(IProgress<Services.AvatarDetectProgress>? Progress = null) : UiCommand;

    /// <summary>フォルダを商品に紐付ける。zipが手元に無く展開したものだけが残っている場合に使う。</summary>
    public record RegisterFolder(string ItemId, string FolderPath, IProgress<int>? RequestsLeft = null) : UiCommand;

    /// <summary>フォルダの紐付けを解除する。zipを後から手に入れたときに使う。ファイルには触らない。</summary>
    public record UnregisterFolder(string ItemId, string FolderPath) : UiCommand;

    /// <summary>
    /// ファイルをこの商品から外して未確定へ戻す。間違った紐付けの直し方。
    /// IDは書き換えない（他所から名前で参照されているため）。
    /// </summary>
    /// <param name="DeleteItemWhenEmpty">
    /// 外した結果、手元に何も無くなるときに商品ごと消すか。
    /// 情報だけ残す状態は贈った商品と同じで、それ自体は普通の状態なので既定では消さない。
    /// </param>
    public record DetachFile(string ItemId, string Hash, bool DeleteItemWhenEmpty = false) : UiCommand;

    /// <summary>
    /// 同じ場所で新しい中身に置き換わった古い版の記録を、商品から消す（商品ページの「古い版の記録を片付ける」・2026-10-05・点検の8）。
    /// ディスクには触らない。まだ古い版のときだけ消す。
    /// </summary>
    public record ForgetOldVersion(string ItemId, string Hash) : UiCommand;

    /// <summary>外したファイルをこの商品に戻す（灰色の行の「この商品に戻す」）。未確定からは取り除く。</summary>
    public record ReattachFile(string ItemId, string Hash) : UiCommand;

    /// <summary>
    /// 途中で止まった取り込みの続きを捨てる（import-state.json を空にする）。取れた商品は消さない。
    /// 前は画面が直に書いていて、保存先を運んでいる間の門（StoreWriteGate）も通っていなかった。
    /// </summary>
    public record DiscardInterruptedImport() : UiCommand;

    /// <summary>
    /// 分類・属性の一覧に無い名前を指している商品を探し、要確認へ出す（要確認の画面を開くたび）。
    /// 知らせを書くので書き込みとして通す。結果は <see cref="CommandResult.Counted"/>（見つけた件数）。
    /// </summary>
    public record DetectOrphanReferences() : UiCommand;

    /// <summary>
    /// 記録したパスのドライブ文字と通し番号の組を確かめ直し、volumes.json に控える（フォルダビューを開くたび）。
    /// 結果は <see cref="CommandResult.VolumesObserved"/>（元の文字 → 今の文字の読み替え）。
    /// </summary>
    public record ObserveVolumes(IReadOnlyList<string> RecordedPaths) : UiCommand;

    /// <summary>
    /// ファイルがどの種類（BOOTHのバリエーション）のものかを付け直す。値が null なら外す。
    /// 名指ししなかったファイルは今のまま。
    /// </summary>
    public record SetFileVariations(string ItemId, IReadOnlyDictionary<string, long?> VariationByHash) : UiCommand;

    /// <summary>
    /// 使おうとして見たファイルの在る・無いを、記録の「見つからなくなった日時」に当てる（商品ページ・開く・Unityへ送る。ユーザ判断 2026-10-04）。
    /// 書いたら <see cref="CommandResult.ItemSaved"/>、変える物が無ければ <see cref="CommandResult.Done"/>。
    /// </summary>
    public record NoteFilePresence(string ItemId, IReadOnlyList<Services.FileSighting> Sightings) : UiCommand;

    /// <summary>保存先を1つの zip に書き出す（#61）。</summary>
    public record ExportBackup(
        string Root,
        string ZipPath,
        bool IncludeImages,
        IProgress<Storage.BackupProgress>? Progress = null) : UiCommand;

    /// <summary>
    /// バックアップの zip を空の場所へ展開し、次の起動からそこを開くよう <c>location.json</c> を書き換える（#61）。
    /// 開き直すのは呼ぶ側。書き換えに失敗したら展開した物を消して失敗を返す
    /// </summary>
    public record RestoreBackup(
        string ZipPath,
        string DestinationRoot,
        IProgress<Storage.BackupProgress>? Progress = null) : UiCommand;

    /// <summary>
    /// 保存先を引っ越す・置き換える（ユーザ判断 2026-09-20・E8）。
    /// **ここを通すのは、書き込みを止めてから運ぶため**——前は画面が直に呼んでいて、
    /// 運んでいる間の書き込みが素通りし、コピー済みへ書いた分が元を消すときに失われていた。
    /// 画面のスレッドも塞いでいた（数GBならその間ずっと無反応）。
    /// 運べたら、元を消す前に <c>location.json</c> を運んだ先へ書き換える（書けなければ運んだ物を消して元のまま）。開き直すのは呼ぶ側
    /// </summary>
    public record MoveStore(
        string Source,
        string Destination,
        bool Replace,
        IProgress<Storage.StoreMoveProgress>? Progress = null) : UiCommand;

    /// <summary>
    /// 展開フォルダで登録していた商品を、隣に現れたzipで登録し直す（結果は <see cref="CommandResult.ArchiveSwapped"/>）。
    /// zip が除外してある・ほかの商品が持つときは、何も書かずにそう返る。窓で聞いて頼まれたときだけ、
    /// <paramref name="LiftExclusion"/>（除外を解いて付ける）・<paramref name="OtherHolders"/>（ほかの商品から外して付ける・両方に付ける）を決めて呼び直す。
    /// </summary>
    public record SwapFolderForArchive(
        string ItemId,
        string FolderPath,
        bool LiftExclusion = false,
        Services.OtherHolders OtherHolders = Services.OtherHolders.Ask) : UiCommand;

    /// <summary>
    /// 商品ページで選んだ・落としたファイルを、この商品に結ぶ（結果は <see cref="CommandResult.FileAttached"/>）。
    /// 作者が同じ物を新しいIDで出し直したとき、ファイルの手掛かりは古いIDを指すので、取り込みでは結べない（ユーザ指示 2026-10-06）。
    /// 除外している・ほかの商品が持つときは、何も書かずにそう返る。窓で聞いて頼まれたときだけ、
    /// <paramref name="LiftExclusion"/>・<paramref name="OtherHolders"/> を決めて呼び直す（<see cref="SwapFolderForArchive"/> と同じ）。
    /// </summary>
    public record AttachFile(
        string ItemId,
        string Path,
        bool LiftExclusion = false,
        Services.OtherHolders OtherHolders = Services.OtherHolders.Ask) : UiCommand;

    /// <summary>
    /// <paramref name="SourceItemId"/> の記録にあるファイル（<paramref name="Hash"/>）を、記録を写してこの商品に結ぶ
    /// （ファイルの割り振りのサブ画面・plan 30。結果は <see cref="CommandResult.FileAttached"/>）。
    /// <see cref="AttachFile"/> と違ってファイルを読まないので、見つからないファイルも付けられ、大きい zip を読み直さない。
    /// 除外・ほかの持ち主の扱いは <see cref="AttachFile"/> と同じ（割り振る画面は <c>Share</c> で呼ぶ）。
    /// </summary>
    public record AttachRecordedFile(
        string ItemId,
        string Hash,
        string SourceItemId,
        bool LiftExclusion = false,
        Services.OtherHolders OtherHolders = Services.OtherHolders.Ask) : UiCommand;

    /// <summary>
    /// zip を一時フォルダへ展開する（#56）。展開先は <see cref="CommandResult.Unpacked"/> で返る。
    /// 中止したときは結果を返さず、<see cref="OperationCanceledException"/> を投げる（書きかけは消してある）。
    /// </summary>
    public record UnpackToTemporary(
        string ZipPath,
        IProgress<Services.TemporaryUnpackProgress>? Progress = null) : UiCommand;

    /// <summary>要確認の既読・未読を切り替える。消さずに既読にするのは「見た」と「無かった」を分けるため。</summary>
    public record SetNotificationRead(string Id, bool IsRead) : UiCommand;

    /// <summary>
    /// 「最近」の足跡を1つ打つ（外から使う API の「使った」。docs/history/headless-core-2026-10-13.md 段3）。
    /// 画面は足跡を裏の列で書く（<c>RecentTracker</c>。開くたびに画面を止めないため）。書き方（<see cref="Services.RecentActivity.Touch"/>）は同じ
    /// </summary>
    public record TouchRecent(string ItemId, Services.RecentKind Kind, DateTimeOffset At) : UiCommand;

    /// <summary>要確認をまとめて既読にする。</summary>
    public record MarkAllNotificationsRead : UiCommand;

    /// <summary>指した要確認だけをまとめて既読にする（束ごとの「まとめて既読」）。</summary>
    public record MarkNotificationsRead(IReadOnlyList<string> Ids) : UiCommand;

    /// <summary>用が済んだ要確認に「解消済み」の印を付ける（消さずに残す）。</summary>
    public record ResolveNotifications(IReadOnlyList<string> Ids) : UiCommand;

    /// <summary>読めない商品の記録を探して要確認に出す（読めるようになった物は解消済みにする）。結果は件数。</summary>
    public record DetectUnreadableItems : UiCommand;

    /// <summary>
    /// 中断した取り込みが新しく作った商品を消す（中断の窓の「中断して、この取り込みで新しく登録した n 件を削除する」・open 119）。
    /// 人が手を入れた商品は残す。ディスクのファイルには触らず、消した商品のファイルは未確定に戻す。取り込みが止まってから送る。結果は <see cref="CommandResult.ImportedItemsDeleted"/>
    /// </summary>
    public record DeleteImportedItems : UiCommand;

    /// <summary>
    /// 前の起動で途中で止まった操作（IDの変更・タグや属性の名前の変更）の続きを済ませる（pending-operations.json。ユーザ判断 2026-10-06「A」）。
    /// 起動したときに主画面が1回送る。通知の「今すぐ続ける」は <paramref name="OperationId"/> でその1件だけを送る（ユーザ判断 2026-11-18・open 145）。
    /// BOOTHへは問い合わせない。結果は扱った記録の件数
    /// </summary>
    /// <param name="OperationId">続ける記録の ID。null なら残っている物を全部。</param>
    /// <summary>
    /// 手元のショップ（<paramref name="FromKey"/> は <c>local-</c> の鍵）を、貼った URL の BOOTH のショップへ紐付ける（ユーザ判断 2026-11-28）。
    /// その鍵の商品を全部移し、星・メモ・外のソフトの情報も移す。BOOTH へは問い合わせない（<see cref="Services.LocalShopLinker"/>）
    /// </summary>
    public record LinkLocalShop(string FromKey, string Url) : UiCommand;

    public record ResumePendingOperations(string? OperationId = null) : UiCommand;

    /// <summary>
    /// 読めない商品の記録を、アプリが最後に書いた版の控えに戻す（通知の「1つ前の版に戻す」）。
    /// 壊れた記録は items/_broken へよけて残す。
    /// </summary>
    public record RestoreItemCopy(string ItemId) : UiCommand;

    /// <summary>
    /// 読めない商品の記録をよけ、BOOTH から取り直して新しく作る（通知の「BOOTHから作り直す」）。
    /// BOOTH への問い合わせなので、ここを通して人が押した優先度で並ぶ。
    /// </summary>
    public record RebuildItemFromBooth(string ItemId) : UiCommand;

    /// <summary>
    /// 要確認を1件足す。同じIDの未読があれば差し替える（溜めても読む手間が増えるだけ）。
    /// 画面から書くので `UiCommand` を通す。
    /// </summary>
    public record AddNotification(Models.NotificationRecord Record) : UiCommand;

    /// <summary>
    /// 見つからない手元のファイルを、選んだフォルダの中から**中身で**探して結び直す（G17）。
    /// 結果は <see cref="CommandResult.MissingFilesSearched"/> で返る。
    /// <paramref name="Folders"/> は窓で選んだ探す場所（監視フォルダ＋この回だけ足した場所。点検 11-A）。null なら監視フォルダ。
    /// 足した場所は監視にも設定にも書かない。
    /// </summary>
    /// <summary>見つからないファイル・フォルダの記録を、数えた控えの範囲でまとめて消す（ユーザ判断 2026-10-07）。</summary>
    public record ForgetMissingFiles(Services.MissingRecordPlan Plan) : UiCommand;

    /// <summary>形式を上げる前に取った控え（<c>format-backups</c>）を全部消す（設定の「データ」・ユーザ判断 2026-10-08）。</summary>
    public record DeleteFormatBackups : UiCommand;

    /// <summary>
    /// 通知の保管庫が設定の容量を超えていたら、古い月から丸ごと消す。最後に残った月は消さずに新しい側の半分を残す（ユーザ判断 2026-11-10）。
    /// **アプリを閉じるときに1回だけ送る**（人の操作ではないが、保存先に書く操作なので命令を通す。動画のタイトルの整理と同じ）。
    /// </summary>
    /// <param name="RewriteLimit">
    /// 最後の月を半分に書き直す間の上限。門が開くのを待つ上限（呼び手の取り消し）とは分ける：
    /// 50MB の月の書き直しは約3秒かかり（2026-11-10 に測った）、門を待つための短い上限に入れるとほぼ毎回打ち切られていた。null なら呼び手の取り消しだけ
    /// </param>
    public record TrimNotificationArchive(TimeSpan? RewriteLimit = null) : UiCommand;

    /// <summary>
    /// 外から使う API の設定（api-settings.json）を変える（設定の「API」・2026-10-12）。設定と同じく変え方を関数で渡し、
    /// ディスクの今の値に錠の中で当てる（手でファイルを書き換えていても、画面が触っていない項目を古い値で消さない）。
    /// </summary>
    public record ChangeApiSettings(Func<Models.ApiSettings, Models.ApiSettings> Change) : UiCommand;

    /// <summary>
    /// 外から使う API に許したソフトの一覧（api-clients.json）を変える（設定の「つないでいるソフト」：権限を変える・取り消す。plan 31）。
    /// 許す・使った日時は API が同じ入れ物の錠の中で書くので、丸ごと書き戻さず、今の値に当てる関数で渡す
    /// </summary>
    public record ChangeApiClients(Func<Models.ApiClientList, Models.ApiClientList> Change) : UiCommand;

    /// <summary>新しい版の確認の記録を変える（新しい版の帯を × で閉じた版を覚える。ユーザ判断 2026-10-08）。</summary>
    public record ChangeUpdateCheck(Func<Services.UpdateCheckRecord, Services.UpdateCheckRecord> Change) : UiCommand;

    /// <summary>
    /// 見つからないファイル・登録フォルダを、選んだフォルダの中から探して結び直す（取り込み画面・商品ページ・検索の選択の帯）。
    /// <paramref name="ItemIds"/> を渡すとその商品の分だけを探す（null は全商品。ユーザ判断 2026-11-20）。
    /// </summary>
    public record FindMissingFiles(
        IProgress<(int Hashed, string? Detail)>? Progress = null,
        IReadOnlyList<string>? Folders = null,
        IReadOnlyList<string>? ItemIds = null) : UiCommand;

    /// <summary>
    /// 見つからない登録フォルダの場所を、探した結果の候補から人が選んだ場所に差し替える（見つからない・移動の点検 10-A）。
    /// 商品ごとの錠の中で今の値に当てる。成功は <see cref="CommandResult.ItemSaved"/>。
    /// </summary>
    public record RelocateFolder(string ItemId, string FromPath, string ToPath) : UiCommand;
}

/// <summary>コマンドの実行結果。</summary>
public abstract record CommandResult
{
    private protected CommandResult() { }

    public record Imported(ImportSummary Summary) : CommandResult;

    /// <summary>自分で足した画像が入った。</summary>
    public record UserImageAdded(string ItemId, string FileName) : CommandResult;

    /// <summary>IDを変更したら何が起きるかの下見。まだ何も書いていない。</summary>
    public record ItemIdChangePlanned(Services.ItemIdChangePlan Plan) : CommandResult;

    public record ItemSaved(string ItemId) : CommandResult;

    /// <summary>ファイルを外した結果。商品が空になったか、消したかまで返す。</summary>
    public record FileDetached(string ItemId, Services.DetachOutcome Outcome) : CommandResult;

    /// <summary>指名された商品の画像を取り終えた。落とせた枚数を持つ。</summary>
    public record ImagesFetched(string ItemId, int Downloaded) : CommandResult;

    public record Done : CommandResult;

    /// <summary>
    /// ファイルを管理対象から外した。<paramref name="AddedHashes"/> は今回除外の記録に足した物（前から除外していた物は入らない）。
    /// 外した直後に戻すときは、これを <see cref="UiCommand.UndoExclude"/> に渡す。
    /// </summary>
    public record FilesExcluded(IReadOnlyList<string> AddedHashes) : CommandResult;

    /// <summary>除外を解除した。ハッシュごとに、未確定に戻したか（戻せなかった理由）を持つ。</summary>
    public record ExclusionLifted(IReadOnlyDictionary<string, Services.ExclusionLiftOutcome> Outcomes) : CommandResult;

    public record UnpackedFoldersRemoved(IReadOnlyList<UnpackedFolderRemoval> Results) : CommandResult;

    public record DuplicatePlaceRemoved(Services.DuplicateRemoval Result) : CommandResult;

    public record UserTagsChanged(Models.UserTagMaster Master) : CommandResult;

    /// <summary>改名・削除の結果。書き換えたitem数を持つのは、何が起きたかを画面に出すため。</summary>
    public record UserTagsRewritten(Services.UserTagEditResult Result) : CommandResult;

    public record AttributesChanged(Models.AttributeMaster Master) : CommandResult;

    /// <summary>改変を作った。画面はこのIDを開く</summary>
    public record ModificationCreated(Models.ModificationRecord Record) : CommandResult;

    /// <summary>改変のアバターを変えた。保存した検索をどこまで書けたかも持つ</summary>
    public record ModificationAvatarChanged(Services.ModificationAvatarChangeResult Result) : CommandResult;

    /// <summary>改変の一覧が変わった（作った・消した）</summary>
    public record ModificationsChanged() : CommandResult;

    /// <summary>Unity プロジェクトの場所を付け替えた。どこまで書けたかを持つ（途中で書けなかった物があっても、書けた分は戻さない）</summary>
    public record UnityProjectRelocated(Services.UnityProjectRelocation Result) : CommandResult;

    /// <summary>設定を書いた。書いた後の設定を持つ。</summary>
    public record SettingsChanged(Models.AppSettings Settings) : CommandResult;

    /// <summary>済んだ。数を持つ（書き換えた商品の数・取り除いた数など）。</summary>
    public record Counted(int Count) : CommandResult;

    /// <summary>選んだ商品へまとめて当てた（<see cref="UiCommand.ChangeItems"/>）。書いた・既にそうだった・消えていた数。</summary>
    public record ItemsChanged(Services.BulkItemChangeOutcome Outcome) : CommandResult;

    /// <summary>取り込みが作った商品を消した。消した数と、人が手を入れていたので残した数。</summary>
    public record ImportedItemsDeleted(Services.ImportedItemsRemoved Result) : CommandResult;

    /// <summary>共通素体を手で足した。足したか・戻したか・もうあったかを持つ。</summary>
    public record BaseAdded(Services.AvatarBaseAddOutcome Outcome) : CommandResult;

    /// <summary>ドライブ文字の組を確かめた。元の文字 → 今の文字の読み替えを持つ。</summary>
    public record VolumesObserved(IReadOnlyDictionary<string, string> Remap) : CommandResult;

    /// <summary>ショップのバナーを確かめた。手元に無く BOOTH にも無ければ null。</summary>
    public record ShopBannerEnsured(string? Path) : CommandResult;

    /// <summary>ショップの画像を取り直した。</summary>
    public record ShopImagesRefreshed(Services.ShopImageRefresh Result) : CommandResult;

    /// <summary>BOOTH から画像を取った。</summary>
    public record ImageFetched(byte[] Bytes) : CommandResult;

    /// <summary>検索の履歴を書いた。書いた後の履歴を持つ。</summary>
    public record SearchHistoryChanged(Services.SearchHistoryList History) : CommandResult;

    /// <summary>保存した検索を書いた。書いた後の並びを持つ。</summary>
    public record SavedSearchesChanged(Services.SavedSearchList Saved) : CommandResult;

    /// <summary>ショップの星・メモを変えた結果（書いた後の全店ぶん）。</summary>
    public record ShopNotesChanged(IReadOnlyList<Models.ShopNoteRecord> Notes) : CommandResult;

    /// <summary>手元のショップを紐付けた（<see cref="UiCommand.LinkLocalShop"/>）。</summary>
    public record LocalShopLinked(Services.LocalShopLinkOutcome Outcome) : CommandResult;

    /// <summary>変換の組を変えた結果（書いた後の全部）。</summary>
    public record ConversionPairsChanged(Models.ConversionPairFile Pairs) : CommandResult;

    /// <summary>外のソフトの情報の宣言を変えた結果（書いた宣言。書かなかったら null）。</summary>
    public record ExtensionSchemaChanged(Models.ExtensionSchemaFile? Schema) : CommandResult;

    /// <summary>外のソフトの情報の値を変えた結果（書いた後の値。断ったら null・消したら欄が空）。</summary>
    public record ExtensionValuesChanged(Models.ExtensionValueFile? Values) : CommandResult;

    /// <summary>欄を値ごと消し始めた結果（裏の本体が終わる時と、断った理由）。</summary>
    public record ExtensionFieldDeleteStarted(Services.ExtensionFieldDeleteStart Start) : CommandResult;

    /// <summary>名前空間の情報を消した結果（値を消した付け先の数）。</summary>
    public record ExtensionNamespaceValuesDeleted(int Targets) : CommandResult;

    /// <summary>メモ欄を変えた結果（書いた後のメモ。断ったら null）。</summary>
    public record ExtensionMemoChanged(Models.ExtensionMemoFile? Memo) : CommandResult;

    /// <summary>編集画面からソフトの情報を書いた結果（<see cref="UiCommand.SaveExtensionEdits"/>）。</summary>
    public record ExtensionEditsSaved(Services.ExtensionEditOutcome Outcome) : CommandResult;

    /// <summary>属性の改名・削除の結果。書き換えたitem数を持つ。</summary>
    public record AttributesRewritten(Services.AttributeEditResult Result) : CommandResult;

    public record PreviewLoaded(Services.ItemPreview Preview) : CommandResult;

    /// <summary>
    /// BOOTHが「その商品は無い」と答えた（一時的に届かないのとは分ける）。
    /// このときだけ、見つからないIDのまま登録する道（<see cref="UiCommand.AssignUnpublishedItemId"/>）を出す。
    /// </summary>
    public record PreviewNotOnBooth(string ItemId, string Message) : CommandResult;

    /// <param name="BoothUnreachable">BOOTH に届かなかったか（E3）。0件でも「無い」と言い切らないため。</param>
    public record CandidatesProposed(
        IReadOnlyList<Resolution.ResolutionCandidate> Candidates, bool BoothUnreachable = false) : CommandResult;

    public record ReplacementsFound(Resolution.ReplacementProposal Proposal) : CommandResult;

    public record AvatarsDetected(Services.AvatarDetectResult Result) : CommandResult;

    public record Failed(string Message) : CommandResult;

    /// <summary>
    /// 統合しない改名（<see cref="UiCommand.RenameBase.NoMerge"/>）で、新しい名前の素体が既にあった。何も書き換えていない。
    /// <see cref="Failed"/> として扱える。API は 409 baseNameTaken に読み替える
    /// </summary>
    public record BaseNameTaken(string Name) : Failed("その名前の共通素体が既にあります。");

    /// <summary>
    /// <see cref="UiCommand.RegisterItem"/> が登録できなかった。<see cref="Failed"/> として扱える（1件の登録はそのまま文を出す）。
    /// まとめての登録は、BOOTHに無いのか届かなかったのかで分けて1つの窓にまとめるので、文を読み解かずに分けられるよう種類を添える。
    /// </summary>
    /// <param name="NotOnBooth">BOOTHが「その商品は無い」と答えた（IDが違う・非公開・削除）。false は届かなかった（待てば取れることがある）。</param>
    public record RegisterFailed(string Message, bool NotOnBooth) : Failed(Message);

    /// <summary>一時フォルダへ展開した。</summary>
    public record Unpacked(string Folder) : CommandResult;

    /// <summary>見つからないファイルを探した結果（G17）。</summary>
    public record MissingFilesSearched(Services.MissingFileSearchResult Result) : CommandResult;

    public record MissingRecordsForgotten(Services.MissingRecordCleanup Result) : CommandResult;

    /// <summary>展開フォルダをzipへ切り替えた結果。</summary>
    public record ArchiveSwapped(Services.ArchiveSwapOutcome Outcome) : CommandResult;

    /// <summary>商品ページからファイルを結んだ結果。</summary>
    public record FileAttached(Services.FileAttachOutcome Outcome) : CommandResult;

    /// <summary>バックアップを書き出した。</summary>
    public record BackupExported(Storage.BackupResult Result) : CommandResult;

    /// <summary>バックアップを展開した。</summary>
    public record BackupRestored(int Files) : CommandResult;

    /// <summary>保存先を運んだ（引越し・置き換え）。失敗も結果の中に入っている。</summary>
    public record StoreMoved(Storage.StoreMoveResult Result) : CommandResult;
}

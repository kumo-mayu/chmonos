namespace Chmonos.Core.Models;

/// <summary>
/// 設定（<c>settings.json</c>）。既定値はそのまま初回起動時の設定になる。
/// recordにしているのは、1項目だけ変えて保存し直す（<c>with</c>）用途があるため。
/// </summary>
public sealed record AppSettings
{
    // --- 表示 ---

    public bool ShowSubTagsInList { get; init; }

    /// <summary>
    /// 商品カードに属性の札の段を出すか（ユーザ判断 2026-10-06）。**既定は出さない**——既定のカードが縦に長い印象があり、
    /// 出さないとその段のぶんカードの縦幅が縮む。リストの「属性」の列と、乗せたときの重ねの属性の棒は、この設定では消さない。
    /// どの属性を出すかの <see cref="CardAttributes"/> はこれと独立に覚える（切っても選んだ属性は消えない）
    /// </summary>
    public bool ShowCardAttributes { get; init; }

    /// <summary>統計の集計に非表示の商品を含めるか（統計の上の帯の切り替え。ユーザ判断 2026-11-20・既定は含める＝前と同じ）。</summary>
    public bool StatsIncludeHidden { get; init; } = true;

    /// <summary>統計の集計にR-18の商品を含めるか。<see cref="ShowAdult"/>（検索の表示）とは別の値（ユーザ判断 2026-11-20）。</summary>
    public bool StatsIncludeAdult { get; init; } = true;

    /// <summary>R-18を表示するか。オフのときは検索・ショップ件数から除くが、統計の金額には含める。</summary>
    public bool ShowAdult { get; init; } = true;

    /// <summary>
    /// BOOTH から消えた画像（手元に残っている物）も見せるか。既定はオフ（ユーザ判断 2026-10-07）：作者が見せたくなくて外した画像のことがある。
    /// 画像のファイルは消さない（入れれば今まで通り「削除済」として並ぶ）
    /// </summary>
    public bool ShowRemovedBoothImages { get; init; }

    /// <summary>
    /// 商品ページの対応アバターに、共通素体経由で対応するアバターも点線の札で並べるか（ユーザ指示 2026-11-04・既定はオン）。
    /// 検索の「素体経由を含める」で当たるのに、商品ページには書かれていない食い違いを埋める。保存はせず表示のたびに計算する
    /// </summary>
    public bool ShowAvatarsViaBase { get; init; } = true;

    /// <summary>
    /// 対応アバターを共通素体ごとにまとめて並べるか（ユーザ指示 2026-11-04・既定はオン）。商品ページの札と、検索の対応アバターの候補に効く。
    /// 素体の中の順は <see cref="AvatarBaseGroup.MemberOrder"/>
    /// </summary>
    public bool GroupAvatarsByBase { get; init; } = true;

    /// <summary>
    /// アバターの候補と札の字に商品IDを添えるか（「名前（商品ID）」。ユーザ判断 2026-11-27・既定は切）。
    /// アバターの商品IDは基本的に重要では無いので、既定は名前だけ。切でも候補の欄にIDを打てば当たる。
    /// 欠けたJSON（前の版の設定）は切で読む
    /// </summary>
    public bool ShowAvatarItemIds { get; init; }

    /// <summary>
    /// 商品ページの対応アバターに、変換経由で使えるアバターも並べるか（<c>docs/spec/conversion.md</c>「設定」・既定は入・ユーザ判断 2026-11-06）。
    /// 素体経由と同じ作りで、保存はせず表示のたびに計算する（<see cref="Services.ConversionIndex"/>）
    /// </summary>
    public bool ShowAvatarsViaConversion { get; init; } = true;

    /// <summary>
    /// 変換経由の計算に、確認していない（自動で推した）プロファイルのつなぎ先も使うか（既定は切・ユーザ判断 2026-11-06「基本不要」）。
    /// 推定を勝手に入れない決まりのため、既定では人が決めたつなぎ先だけを使う
    /// </summary>
    public bool IncludeUnconfirmedConversion { get; init; }

    /// <summary>
    /// 読み上げソフト・自動操作（UI Automation）に、主の窓の中身を伝えるか（ユーザ判断 2026-11-08・既定はオン）。
    /// 伝えている間は、画面を組むたびに読み上げ用の木も組み直す。読み取るソフトが常駐しているだけで乗り、
    /// 商品ページを開くのに 約178ms → 切ると約133ms（実入力だけで操作して測った。2026-11-08）。
    /// 切ると読み上げソフト・音声での操作・画面の中身を読むほかのソフトからは、窓の中が見えなくなる。効くのはアプリを開き直してから
    /// </summary>
    public bool ExposeScreenToAutomation { get; init; } = true;

    /// <summary>
    /// 持っているバリエーションの分を見分けるとき、検出したバリエーションの向き先（名前にアバター名が入っている物）も使うか
    /// （ユーザ判断 2026-11-07・既定はオン）。オフなら、人が編集の画面で決めた向き先だけを使う。
    /// 商品ページの薄い札と、検索の「持っているバリエーションの分だけ」の両方に効く（<c>docs/spec/conversion.md</c>）
    /// </summary>
    public bool UseDetectedVariationTargets { get; init; } = true;

    /// <summary>
    /// 編集の画面で、買っていないバリエーションの行にも対応の欄を見せるか（ユーザ指示 2026-11-07・既定はオフ：画面がうるさい）。
    /// 見せないときも場所は残し、買った印を付けたときに下の行が縦にずれないようにする
    /// </summary>
    public bool ShowVariationTargetsForUnpurchased { get; init; }

    /// <summary>非表示中の件数を検索結果に出すか。既定はオフ（人前で開いても気付かれないように）。</summary>
    public bool ShowHiddenCountInSearch { get; init; }

    /// <summary>
    /// 検索の絞り込みで、追加する条件を同じ種類の条件のすぐ下に置くか（ユーザ判断 2026-10-01）。既定はオフ（いちばん下に追加）。
    /// 入れると、同じ種類の一番上の塊の最後の直後に入る（「同じ種類の条件を隣に並べる」で集まる位置と同じ）。
    /// </summary>
    public bool PlaceNewConditionNearSameKind { get; init; }

    /// <summary>
    /// 検索の「＋ 条件を追加」で、プラグインの欄をソフトごとの段に分けず「ソフトの名前：欄の名前」で1段に並べるか（ユーザ判断 2026-12-05）。
    /// 既定はオフ（「プラグイン ▸ ソフトの名前 ▸ 欄」の入れ子。右クリックの「プラグイン ▸」と同じ形）。
    /// 偽を既定にしたので、この欄の無い前の settings.json は入れ子で読む（版を上げる読み替えは要らない）
    /// </summary>
    public bool FlatPluginConditionMenu { get; init; }

    /// <summary>
    /// 検索の一覧（カード・リスト）を、ホイールで滑らかに流すか（ユーザ指示 2026-11-15：飛んだように見えて集中が切れる。
    /// ユーザ判断 2026-11-20：設定の項目にし、試しに入れて触ってから決める）。**既定は入** ［要確認］——試すには入っていないと触れないため。
    /// 切ると WPF の既定のまま、1回ごとに決まった量が飛ぶ
    /// </summary>
    public bool SmoothScrolling { get; init; } = true;

    /// <summary>
    /// 検索をカテゴリ・ショップ・公開日・入手日で並べたとき、まとまりの境目に区切りの札を入れるか（ユーザ判断 2026-10-01：図書館やビデオショップの分類の札）。
    /// 既定は入れる。札は商品ではないので、件数・選ぶ・まとめて操作には入らない
    /// </summary>
    public bool ShowSortDividers { get; init; } = true;

    /// <summary>
    /// 統計のグラフの軸などの金額の短い表記を「千・万・億」にするか（ユーザ判断 2026-11-20）。既定は切で、k・M・B（前からの表記）。
    /// 日本語の桁は万（10の4乗）で区切るので、1.2万・350万・1.5億の形になる
    /// </summary>
    public bool ShortYenInKanji { get; init; }

    /// <summary>
    /// 商品カードの札とリストの「属性」の列に出す属性の名前（ユーザ判断 2026-10-04：出す属性は設定で選ぶ）。並べた順に出す。
    /// **空なら属性の管理の並びの上から**——属性を作っただけの人にも、何も選ばずに出るようにする。
    /// 選んでいない状態と「何も出さない」を分けないのは、カードの札の高さはどちらでも同じで、
    /// 出したくない人は評価しなければ札は出ないため。手で書いた JSON の null も空と同じに読む（使う側が <c>?? []</c>）
    /// </summary>
    public IReadOnlyList<string> CardAttributes { get; init; } = [];

    /// <summary>
    /// 属性の管理で名前を変えた・統合したときの、<see cref="CardAttributes"/> の書き換え（ユーザ判断 2026-10-04）。
    /// 名前が付いてこないと、設定で選んだ属性が黙って札から消える。統合先がもう選ばれていれば1つにする。
    /// 属性の名前は大文字小文字を区別せずに同じ物と見る（属性の管理と同じ）。
    /// </summary>
    public AppSettings WithCardAttributeRenamed(string oldName, string newName)
    {
        var names = new List<string>();
        foreach (var name in CardAttributes ?? [])
        {
            var next = string.Equals(name, oldName, StringComparison.CurrentCultureIgnoreCase) ? newName : name;
            if (!names.Contains(next, StringComparer.CurrentCultureIgnoreCase))
            {
                names.Add(next);
            }
        }

        return this with { CardAttributes = names };
    }

    /// <summary>属性を消したとき、<see cref="CardAttributes"/> からも外す。</summary>
    public AppSettings WithCardAttributeRemoved(string name)
        => this with
        {
            CardAttributes = (CardAttributes ?? []).Where(entry => !string.Equals(entry, name, StringComparison.CurrentCultureIgnoreCase)).ToList(),
        };

    /// <summary>
    /// 商品カードの幅（DIP）。一覧の右下のスライダーで変え、カードを並べる画面すべてで共有する（ユーザ判断 2026-09-29）。
    /// 前の設定の「サムネイルの大きさ（小・中・大）」を置き換えた。228 はその「中」で、ずっと使ってきた大きさ。
    /// 範囲の外の値（手で書き換えた JSON）は、使う側（<c>CardMetrics</c>）が範囲に収めて読む
    /// </summary>
    public int CardWidth { get; init; } = 228;

    /// <summary>
    /// 商品のリストの1行の高さ（DIP）。行の頭の絵はこの高さに合わせて大きさが変わる。カードと同じスライダーで、
    /// リストで出しているときに変える（ユーザ判断 2026-09-29）。52 は前の既定（絵40＋上下の余白）
    /// </summary>
    public int ListRowHeight { get; init; } = 52;

    /// <summary>
    /// カードの大きさ・リストの行の高さを画面ごとに覚えるか（ユーザ指示 2026-11-18「デフォは独立」）。
    /// 切ると <see cref="CardWidth"/>・<see cref="ListRowHeight"/> の1つの値をすべての画面で使う（2026-09-29 からの形）。
    /// 欠けていれば入（既定）。古い版がこのファイルを書くと欄は消えるが、既定に戻るだけで大きさは失わない
    /// </summary>
    public bool ItemViewSizePerScreen { get; init; } = true;

    /// <summary>
    /// 画面ごとの大きさ（<see cref="ItemViewSizePerScreen"/> が入のとき）。鍵は画面の名前（<c>"search"</c>・<c>"folder"</c> など。
    /// カードかリストかを覚える鍵と同じ・App の <c>ItemViewSize.ScreenKeyOf</c>）。**無い画面は <see cref="CardWidth"/>・<see cref="ListRowHeight"/> で開く**——
    /// 画面ごとに切り替えた時は、ここを空にして今の1つの値を全部の画面の最初の値にする（ユーザ判断 2026-11-19。消すのは
    /// 切り替えた時だけ）。<c>null</c> は空。設定の画面の「すべて元の幅に戻す」では消さない（大きさは幅ではない）
    /// </summary>
    public IReadOnlyDictionary<string, ItemViewSizeEntry>? ItemViewSizes { get; init; }

    /// <summary>
    /// 表示の大きさ（%）。アプリ全体（主の窓・小窓・メニュー・吹き出し）を大きく・小さくする（ユーザ指示 2026-09-29）。
    /// 設定画面と Ctrl＋＋／Ctrl＋－／Ctrl＋0 で変える。段は <see cref="DisplayZoom.Steps"/>。
    /// 段にない値（手で書き換えた JSON）は、使う側が <see cref="DisplayZoom.Normalize"/> で近い段に丸めて読む
    /// </summary>
    public int DisplayZoomPercent { get; init; } = DisplayZoom.DefaultPercent;

    /// <summary>
    /// 流した時に上へ重ねる1行の見出しの大きさ（%。ユーザ判断 2026-11-20）。高さと字の大きさを同じ倍率で変える。
    /// 段は <see cref="CompactHeaderSize.Steps"/>。段にない値は使う側が <see cref="CompactHeaderSize.Normalize"/> で丸めて読む
    /// </summary>
    public int CompactHeaderPercent { get; init; } = CompactHeaderSize.DefaultPercent;

    /// <summary>
    /// 表示の色（明るい／暗い／Windows に合わせる。ユーザ指示 2026-09-29）。変えるとその場で全体の色が変わる。
    /// 既定を Windows に合わせるにしたのは、暗い色で使っている人は Windows の側で既に選んでいるため
    /// </summary>
    public ColorThemeMode ColorTheme { get; init; } = ColorThemeMode.System;

    /// <summary>VCC と ALCOM の両方があるとき、改変の画面から開く方（ユーザ指示 2026-09-29）。</summary>
    public ProjectManagerChoice ProjectManager { get; init; } = ProjectManagerChoice.VccLink;

    /// <summary>
    /// 改変の画面の着替えで、VRChat の OSC へ送るポート（ユーザ指示 2026-10-06）。既定は VRChat が受ける 9000 番。
    /// VRChat の起動の引数で受け口を変えている人や、ほかの道具が 9000 番を先に取っている人のため。「すべて既定に戻す」で戻る
    /// </summary>
    public int OscPort { get; init; } = Services.VrcOsc.DefaultPort;

    /// <summary>
    /// 改変の「使ったものを順にUnityへ送る」を、記録の通りの順で送るか（ユーザ判断 2026-11-20・open.md「1商品1欄」）。
    /// 偽（既定）は**商品ごと**：商品はその商品が記録に初めて出る順、同じ商品の中は記録の順（<see cref="Services.ModificationSendPlan.InSendOrder{T}"/>）。
    /// 画面で同じ商品の行を1つの欄にまとめたので、見える順と送る順を揃えるのが既定。依存物を別の商品の間に挟んだ記録をそのまま再現したい人のために、記録の順も残す。
    /// 列挙にしないのは、保存する列挙に値を足すと前の版がファイルごと読めなくなるため（data-format.md「形式を上げる変更」）
    /// </summary>
    public bool SendModificationInRecordOrder { get; init; }

    /// <summary>
    /// Unity へ送るとき、送る前の確認と送った結果を窓で出さず、結果を Windows の通知で知らせるか（ユーザ判断 2026-11-03）。
    /// 何度も送る人には、毎回の確認と、Unity の手前へ主の窓が戻ってくる結果の窓が邪魔になる。
    /// 送れなかったときと、別のプロジェクトへ送る・飛ばす物があるときの確認は、オンでも窓で出す（読まずに進むと困る物）。
    /// 既定は今までどおり窓
    /// **2026-11-19 から書かない古い欄**：1つのチェックが「確認しない」と「結果は Windows の通知」の2つを決めていたのを、下の3つに分けた（open.md 167）。
    /// 下の欄が無い（null）間だけ、ここから読み替える（入れていた人は「確認しない」「Windowsの通知」のまま。使う人の今の動きを変えない）。
    /// 消さないのは、前の版の settings.json を読むためと、前の版に戻したときに前の動きのまま残すため（欄を足すだけなので形式の版は上げない。data-format.md）
    /// </summary>
    public bool QuietUnitySend { get; init; }

    /// <summary>
    /// Unity へ送った結果（送れた・止めた）を知らせるか（親。ユーザ判断 2026-11-19・open.md 167）。null は前の版の設定で、知らせる。
    /// 切っても、送れなかった・別のプロジェクトへ送る・飛ばす物があるときはウィンドウで言う（読まずに進むと困る物）。
    /// 読むときは <see cref="NotifiesUnitySendResult"/>
    /// </summary>
    public bool? NotifyUnitySendResult { get; init; }

    /// <summary>
    /// 知らせ方を Windows の通知にするか（偽ならウィンドウ）。親が切れている間も値は残す。null は前の版の設定で、<see cref="QuietUnitySend"/> から読み替える。
    /// 列挙にしないのは、保存する列挙に値を足すと前の版がファイルごと読めなくなるため（data-format.md「形式を上げる変更」）。
    /// 読むときは <see cref="UnitySendResultByToast"/>
    /// </summary>
    public bool? UnitySendResultToast { get; init; }

    /// <summary>
    /// Unity へ送る前に「送ります」の確認を出すか（ユーザ判断 2026-11-19「送る前に確認するを別のチェックに分ける」）。
    /// null は前の版の設定で、<see cref="QuietUnitySend"/> の逆。読むときは <see cref="ConfirmsUnitySend"/>
    /// </summary>
    public bool? ConfirmUnitySend { get; init; }

    /// <summary>
    /// 1件だけ Unity へ送った時、入った物（中身が枝分かれする最初のフォルダ。<see cref="Services.UnityImportedFolder"/>）を Unity のプロジェクトタブで選ぶか
    /// （ユーザ判断 2026-11-25）。既定は切：Unity の検索欄と選択をこちらが書き換えるので、望む人だけが入れる。新しい欄なので前の版からの読み替えは無い
    /// </summary>
    public bool SelectAfterUnitySend { get; init; }

    /// <summary>送った結果を知らせるか（前の版の設定は知らせる）。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NotifiesUnitySendResult => NotifyUnitySendResult ?? true;

    /// <summary>結果を Windows の通知で言うか（前の版の設定は <see cref="QuietUnitySend"/> のまま）。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool UnitySendResultByToast => UnitySendResultToast ?? QuietUnitySend;

    /// <summary>送る前に確認するか（前の版の設定は <see cref="QuietUnitySend"/> の逆）。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ConfirmsUnitySend => ConfirmUnitySend ?? !QuietUnitySend;

    /// <summary>
    /// サムネイルにどの役割の画像を出すか。
    ///
    /// 既定は「デフォルト」。商品ごとの★の指名が効くのはこのときだけ。
    /// </summary>
    public ThumbnailRole ThumbnailRole { get; init; } = ThumbnailRole.Default;

    /// <summary>
    /// 商品ページのギャラリーを、サムネイル一覧に乗せるだけで切り替えるか。
    /// オフのときはクリックだけで切り替える。検索結果のカードは常にホバー切り替え。
    /// </summary>
    public bool GallerySwitchOnHover { get; init; } = true;

    /// <summary>
    /// サムネイルに乗ってから切り替わるまでの滞留時間（ミリ秒）。
    /// 一覧が複数行になると、下の行へ向かう途中の行を通過するだけで画像が変わってしまう。
    /// 止まったときだけ切り替えることで、移動方向にも枚数にも左右されなくなる。
    /// 0にすると即時切り替えになる。
    /// </summary>
    public int GalleryHoverDelayMs { get; init; } = 150;

    /// <summary>
    /// 商品ページと編集画面の「手元のファイル」の表示順（ユーザ指示 2026-11-11）。既定は記録の順（前からの並び）。
    /// 古い settings.json には欄が無く、そのとき既定になる（形式の版は上げない）。読めない値も既定（<see cref="FileOrderJsonConverter"/>）
    /// </summary>
    [System.Text.Json.Serialization.JsonConverter(typeof(FileOrderJsonConverter))]
    public FileOrder FileOrder { get; init; } = FileOrder.Added;

    /// <summary>
    /// <see cref="FileOrder"/> の向き（ユーザ判断 2026-11-11）。false は追加した順なら古い物が上・名前なら昇順・大きさなら小さい物が上。
    /// 並べる物と別の欄にする（並べる物ごとに選択肢を倍に増やさない。検索の表示順と同じ分け方）
    /// </summary>
    public bool FileOrderDescending { get; init; }

    /// <summary>並べる物と向きの組（計算で出せる値なので書き出さない）。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public FileSort FileSort => new(FileOrder, FileOrderDescending);

    // --- 編集 ---

    /// <summary>編集キューを終えたあと、自動で検索画面へ戻るか。</summary>
    public bool ReturnToSearchWhenEditDone { get; init; } = true;

    /// <summary>自動で戻るまでの秒数。終わったことを読む間を置く。</summary>
    public int ReturnToSearchDelaySeconds { get; init; } = 3;

    /// <summary>
    /// 編集画面の上に、続く商品を小さな絵で並べるか（ユーザ指示 2026-09-12）。
    /// 何が続くかを見ながら進めたい人向けで、要らない人もいるので消せる。既定は出す。
    /// </summary>
    public bool ShowEditQueueStrip { get; init; } = true;

    /// <summary>
    /// 編集の流れ（未編集の順番）を、所持している商品だけにするか（ユーザ判断 2026-11-27）。
    /// 所持はファイルかフォルダを1つ以上持つこと。URL や文だけで登録した商品（情報だけ）は順番に入れず、ナビの「未:」の数からも外す。
    /// 既定は入れる。古い設定ファイルには無い項目なので、欠けていれば既定（入）で読まれる
    /// </summary>
    public bool EditOwnedOnly { get; init; } = true;

    // --- 取り込み ---

    /// <summary>
    /// 取り込み元の履歴（フォルダとファイル）。**何を読んだかを確かめるための記録で、取り込みの対象ではない**
    /// （ユーザ判断 2026-09-21・G3/G4）。取り込み画面の一覧から1件ずつ対象に積む。
    /// 監視の対象とは別（履歴にファイルが入っても監視はしない）。
    /// </summary>
    public IReadOnlyList<string> ImportFolders { get; init; } = [];

    /// <summary>
    /// 監視フォルダ。起動時に、この中に新しいファイルが無いかを見る。
    ///
    /// <see cref="ImportFolders"/> とは意味が違うので別に持つ。
    /// あちらは「ここから取り込んだことがある」という履歴で、欠落復旧の再スキャン範囲。
    /// こちらは<b>ユーザが「ここを見ておいて」と指示した</b>もので、
    /// 起動時に勝手に走査してよい唯一の範囲。
    ///
    /// 履歴を監視に流用しないのは、**一度取り込んだだけのフォルダを
    /// 以後ずっと見に行くのは指示していない読み取り**だから。
    /// </summary>
    public IReadOnlyList<string> WatchedFolders { get; init; } = [];

    /// <summary>
    /// フォルダの置き方の指定（<c>docs/spec/folder-layout.md</c>）。未確定の自動検索が、フォルダ名を商品名・ショップ名の手掛かりに使う。
    /// 使う人が自分の並べ方を教える物で、既定は空（推し量って作らない。置き方に合わないファイルにフォルダ名を当てると外す）。
    /// </summary>
    public IReadOnlyList<FolderLayoutRule> FolderLayouts { get; init; } = [];

    /// <summary>
    /// 窓や取り込み画面へ落としたら、そのまま取り込みを始めるか。**既定は入**（#38・ユーザ判断）。
    /// 落とす操作自体がはっきりした指示なので、もう一度「開始」を押させる理由が無い。
    /// 走っている最中に落とした分は今の取り込みに積む。
    /// </summary>
    public bool StartImportOnDrop { get; init; } = true;

    /// <summary>
    /// 起動したとき、監視フォルダに新しいファイルがあれば取り込みを始めるか。**既定は切**（ユーザ判断）。
    /// 起動しただけで BOOTH への通信が走るのを嫌う人がいる。対象は監視フォルダの新着と、前回途中で止まった取り込みの続き
    /// （続きはユーザ判断 2026-09-29。起動時に勝手に走査してよいのは、監視フォルダと前回頼まれた対象だけ。履歴は積まない）。
    /// </summary>
    public bool StartImportOnLaunch { get; init; }

    /// <summary>
    /// アプリを開いている間も監視フォルダを見張り、新しいファイルが置かれたら下の帯で知らせるか（plan 49・ユーザ判断 2026-11-13
    /// 「常時監視自体にオンオフをつけて、そのうえでオンの時は既定で帯を出し、設定から自動取り込みを許可できるようにしよう」）。
    /// **既定は切**：切なら前と全く同じ（新着を見るのは起動時と「新しいファイルを取り込む」を押したときだけ）。<c>docs/spec/folder-watch.md</c>
    /// </summary>
    public bool WatchFoldersWhileOpen { get; init; }

    /// <summary>
    /// 開いている間に見つけた新しいファイルを、帯で知らせる代わりにそのまま取り込むか（同じユーザ判断）。**既定は切**。
    /// <see cref="WatchFoldersWhileOpen"/> が入のときだけ効く（切なら値は残すが使わない）。取り込みは人が始めた取り込みと同じ道・同じ優先度
    /// </summary>
    public bool AutoImportWatchedFiles { get; init; }

    // --- 更新 ---

    /// <summary>商品情報の更新間隔（日）。</summary>
    public int RefreshIntervalDays { get; init; } = 7;

    /// <summary>更新予定日のばらつき（±日）。取得が特定の日に集中するのを防ぐ。</summary>
    public int RefreshJitterDays { get; init; } = 3;

    public bool NotifyOnUpdateByDefault { get; init; } = true;

    /// <summary>
    /// 使っていない間もBOOTHから取り続けるか。
    ///
    /// 前の取り込みで取り切れなかった画像を、次の起動で取り直す（梯子の⑤の再開）。
    /// 従量制の回線や、しばらく静かにしておきたい場面があるので切れるようにする。
    /// 通信の様子は常設の1行に出るので、**勝手に何かしていると見えるものには
    /// 止める手段が要る**。
    /// </summary>
    public bool ResumeFetchInBackground { get; init; } = true;

    /// <summary>
    /// 未確定の自動検索を、通信の門が空いているときに先回りして走らせ、結果を控えるか（ユーザ判断 2026-11-10・plan 21）。
    /// **既定はオフ**：未確定が数百件あると、1件あたり数本で数十分ほど門を使う。量の多い通信を黙って始めないため、使う人が選んで入れる。
    /// 「起動したとき、裏で取得を始める」がオフなら起動したときは始めない（その設定が止める裏の取得の1つ）
    /// </summary>
    public bool PrefetchCandidateSearch { get; init; }

    /// <summary>
    /// 新しい版を確かめるか（ユーザ判断 2026-10-08）。1日1回まで GitHub の Releases に問い合わせる。
    /// BOOTH 以外への通信なので、勝手に通信していると見えるものには止める手段を付ける
    /// </summary>
    public bool CheckForUpdates { get; init; } = true;

    /// <summary>非公開と判断するまでの404の連続回数。一時エラーはここに数えない。</summary>
    public int NotFoundThreshold { get; init; } = 3;

    /// <summary>
    /// 販売終了と見なした商品を確かめ直す間隔（日）。
    ///
    /// 止めないのは、止めた瞬間に「戻ったこと」を知る手段が無くなるため。
    /// 30日より延ばさないのは、**確かめる間隔が「復活している期間」より長いと
    /// 原理的に取り逃す**から。季節ものは1ヶ月ほどしか公開されない。
    /// 100件溜まっても年1,200リクエスト（ゲートを占めるのは年30分）で、
    /// 延ばして浮くのは年に十数分でしかない。
    /// </summary>
    public int DelistedRecheckDays { get; init; } = 30;

    /// <summary>要確認の履歴を残す件数。超えたら古い既読・解消済みを保管庫へ移す（保管の容量が 0 なら捨てる）。</summary>
    public int NotificationRetentionCount { get; init; } = 200;

    /// <summary>
    /// 通知の保管に使う容量（MB。ユーザ判断 2026-11-10：既定 50・上限なし・0 なら保管しない）。
    /// 消すのはアプリを閉じるときだけで、超えていれば古い月から丸ごと消す。最後の1つの月は消さずに新しい側の半分を残す（<see cref="Storage.NotificationArchive.TrimAsync"/>）。
    /// </summary>
    public int NotificationArchiveMegabytes { get; init; } = 50;

    /// <summary>
    /// 保管の容量をバイトで。**手で負の数を書かれたら null**（読めない値）。画面の欄は負の数を断るが、JSON は手で直せる。
    /// 0 に寄せると「閉じるときに全部消す」になるので、壊さない側（保管はする・閉じるときは消さない）に倒す。
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long? NotificationArchiveBytes => NotificationArchiveMegabytes < 0 ? null : (long)NotificationArchiveMegabytes * 1024 * 1024;

    /// <summary>
    /// 検索の履歴を残す件数。
    ///
    /// 横に並ぶスロットなので、増やすほど端まで送る手間が増える。
    /// 名前を付けたものはこの件数では落とさない。
    /// </summary>
    public int SearchHistoryCount { get; init; } = Services.SearchHistory.DefaultLimit;

    // --- 取得のマナー ---

    /// <summary>BOOTHへのリクエスト間隔（ミリ秒）。直列で必ず間隔を空ける。</summary>
    public int FetchIntervalMs { get; init; } = MinFetchIntervalMs;

    /// <summary>
    /// 間隔の下限。**1.5秒より詰めない**（CLAUDE.md の絶対に破らないこと・ユーザ判断 2026-09-11）。
    /// 設定画面は以前500msまで下げられ、約束と食い違っていた。広げるのは自由。
    /// 試験では通信を待たせないため0を使うので、下限は <c>BoothClient</c> ではなく設定の入口で守る。
    /// </summary>
    public const int MinFetchIntervalMs = 1500;

    /// <summary>
    /// 約束の範囲に戻す。1.5秒より短く保存された設定もここで直る。
    /// </summary>
    public AppSettings Normalized()
    {
        var result = this;
        if (result.FetchIntervalMs < MinFetchIntervalMs)
        {
            result = result with { FetchIntervalMs = MinFetchIntervalMs };
        }

        // 手で消した・壊れた settings.json でショートカットが丸ごと null になっていたら既定に戻す
        if (result.Shortcuts is null)
        {
            result = result with { Shortcuts = new ShortcutSettings() };
        }

        return result;
    }

    /// <summary>
    /// 「すべての設定を既定に戻す」（メモ29・ユーザ判断 2026-10-04）。**使う人の環境に特有の物だけ残し、それ以外は既定に戻す。**
    /// 残すのは取り込み元（<see cref="ImportFolders"/>）と監視するフォルダ（<see cref="WatchedFolders"/>）、フォルダの置き方（<see cref="FolderLayouts"/>）。
    /// アバター検出の見出し語（<see cref="AvatarSupportHeadings"/>・<see cref="AvatarIgnoredHeadings"/>）も残す（ユーザ判断 2026-10-04「ユーザの環境特有の調整です」）。
    /// 画面からは変えられず、手で書き足した語は使う人が調べて決めた物。画面のボタンで黙って消すと、何が消えたか気付けない。
    /// **画面に出していない欄は、どれも同じ理由で残す**（settings.json を手で書いて調整する値。担当AUD の点検 2026-10-04）。
    /// 画面に出していない欄を足したら、ここにも足す（試験 <c>AppSettingsResetTests</c> が、画面の欄と残す欄の一覧を固定している）。
    /// 非表示・除外・外した記録は別のファイル、保存先は location.json にあり、ここには無い（なので触れない）。
    /// **既定の側から組む**（<c>new AppSettings()</c> に残す物だけ写す）。欄を足したら黙って既定に戻る側に倒れる。
    /// 環境に特有の欄を足したときは、ここに名指しで足す（試験 <c>AppSettingsResetTests</c> が、残す欄の一覧を固定している）
    /// </summary>
    public AppSettings ResetToDefaults(bool keepNotificationArchiveCapacity = false) => new()
    {
        // 通知の保管の容量は、大きくしていた人が既定の 50MB に戻すと閉じるときに保管庫が削られる。
        // 窓のチェックで今の値を残せる（ユーザ判断 2026-11-10）。呼び方の既定は戻す側
        NotificationArchiveMegabytes = keepNotificationArchiveCapacity ? NotificationArchiveMegabytes : new AppSettings().NotificationArchiveMegabytes,
        ImportFolders = ImportFolders,
        WatchedFolders = WatchedFolders,
        FolderLayouts = FolderLayouts,
        // 画面ごとに覚えたカードの大きさ・行の高さは、使う人がその画面で手で合わせた調整なので、一括の既定に戻すでは消さない。
        // 戻すのは全部の画面で使う1つの値（CardWidth・ListRowHeight）だけ（open.md 84・ユーザ判断 2026-11-20）
        ItemViewSizes = ItemViewSizes,
        AvatarSupportHeadings = AvatarSupportHeadings,
        AvatarIgnoredHeadings = AvatarIgnoredHeadings,
        GalleryHoverDelayMs = GalleryHoverDelayMs,
        ReturnToSearchDelaySeconds = ReturnToSearchDelaySeconds,
        RefreshJitterDays = RefreshJitterDays,
        NotFoundThreshold = NotFoundThreshold,
        DelistedRecheckDays = DelistedRecheckDays,
        FetchIntervalMaxMs = FetchIntervalMaxMs,
        MaxRetryAfterWaitSeconds = MaxRetryAfterWaitSeconds,
        ShopBannerMaxEdgePixels = ShopBannerMaxEdgePixels,
        ThumbnailCacheBudgetMb = ThumbnailCacheBudgetMb,
    };

    /// <summary>
    /// ショートカットの割り当て（#43）。設定画面で変えられる（ユーザ判断）。
    /// 既定：保存して次へ＝Ctrl+Enter、スキップ＝Ctrl+N、前へ＝Ctrl+P、画面の中を探す＝Ctrl+F、戻る＝Alt+←。
    /// </summary>
    public ShortcutSettings Shortcuts { get; init; } = new();

    /// <summary>
    /// 429を受けたときに自動で広げる間隔の上限（ミリ秒）。
    /// 「速すぎる」と言われたら次から遅くするのが筋なので、受けるたびに間隔を倍にして、ここで頭打ちにする。
    /// </summary>
    public int FetchIntervalMaxMs { get; init; } = 30000;

    /// <summary>
    /// Retry-Afterで指示された待ち時間に付き合う上限（秒）。
    /// これを超える指示は「今は相手にする気が無い」ということなので、待たずに諦めて次回の実行に回す。
    /// </summary>
    public int MaxRetryAfterWaitSeconds { get; init; } = 60;

    // --- 画像 ---

    /// <summary>
    /// 画像を取ってディスクに置くか。既定は入。
    ///
    /// 切ると梯子の**④⑤⑥がまるごと落ちる**（①②③だけになる）。
    /// 取得の76%が画像なので、切れば取り込みは4分の1の時間で終わる。
    /// 検索・絞り込み・統計は商品JSONだけで成立するので**機能は何も失われない**——
    /// 一覧とギャラリーが文字だけになる。
    ///
    /// 切り替えは保存した直後の取得から効く（サービスは今の設定を毎回読む。<c>SettingsSource</c>）。
    /// 後から入にしたとき、今ある商品の分は次の起動で <c>ImageBacklog</c> がそのまま拾う
    /// （対象は商品JSONの枚数とディスクの差で決まるので、新しい仕組みは要らない）。
    /// </summary>
    public bool SaveImages { get; init; } = true;

    /// <summary>保存する画像の長辺（px）。</summary>
    public int ImageMaxEdgePixels { get; init; } = 384;

    /// <summary>
    /// ショップのバナーの長辺。BOOTHは960px幅で出しているので、それを上回る値にしてある。
    /// 原寸（4KB〜4MB）をそのまま置くと重いため、必ずここまで落とす。
    /// </summary>
    public int ShopBannerMaxEdgePixels { get; init; } = 1200;

    /// <summary>
    /// 改変に貼る写真の長辺（px）。**商品画像とは別に持つ。**
    ///
    /// 用途が違う。商品画像は一覧に並ぶサムネイルだが、改変の写真は
    /// **見て「何を使ったか」を思い出すためのもの**なので、細部が要る。
    ///
    /// 768にした理由は表示の枠。改変詳細の大きい画像は420px（DIP）で、
    /// 150%のDPIでは630物理pxになる。**500pxだとそこで拡大されてぼやける。**
    ///
    /// 容量は問題にならない。実測（2048pxの写真・webp q80）で
    /// 384px=6.2KB／500px=8.6KB／**768px=14.0KB**／原寸=45.6KB。
    /// 500から768へ上げる代償は1枚あたり5.4KBで、
    /// 400枚貼っても6MB——アセット本体が2.5GBある中では無視できる。
    /// </summary>
    public int ModificationImageMaxEdgePixels { get; init; } = 768;

    /// <summary>
    /// 改変の写真を原寸で保存するか。**既定は切。**
    ///
    /// 原寸は4Kのスクリーンショットで1枚200KB前後に伸びる。
    /// 逃げ道としては要るが、既定にすると気付かないうちに膨らむ。
    /// </summary>
    public bool SaveModificationImagesAtOriginalSize { get; init; }

    /// <summary>
    /// ショップのバナーを確かめ直すまでの日数。
    /// 後から付けたショップもあれば、差し替えられることもあるので、一度の結果で決めつけない。
    /// 毎回見に行くとページ1枚ぶんの通信が要るため、間隔を空ける。
    /// </summary>
    public int ShopBannerRecheckDays { get; init; } = 30;

    /// <summary>
    /// 復号済みサムネイルを保持する上限（MB）。超えたら最後に見てから古いものから捨てる。
    /// 保持しているのは圧縮前の生ピクセルで、ディスク上の30倍以上になる点に注意。
    ///
    /// 既定は132MB（下の <see cref="DefaultThumbnailCacheBudgetMb"/>）。192MBでは2000件を最後までスクロールすると
    /// それだけで作業セットが600MBを超え（#71）、32MBでは速く流して戻ったときに読み直しでカクついた（U12）。
    /// 設定画面には出していない。settings.json に書いた値をそのまま使う
    /// </summary>
    public int ThumbnailCacheBudgetMb { get; init; } = DefaultThumbnailCacheBudgetMb;

    /// <remarks>
    /// U12（ユーザ判断 2026-09-11）：一覧として不便なので、あと100MB使ってよい。32MBでは
    /// 速く流して戻ったときに読み直しが起き、カクついた。作業セットの目標は300〜400MB。
    /// </remarks>
    public const int DefaultThumbnailCacheBudgetMb = 132;

    /// <summary>WebPの品質（0-100）。</summary>
    public int ImageQuality { get; init; } = 80;

    /// <summary>
    /// 「対応アバター」を宣言している見出し。ここに載る節のリンクだけを対応表明として読む。
    /// 見出しは出品者の自由記述なので、揺れが出たらユーザが足せるようにする。
    /// </summary>
    public IReadOnlyList<string> AvatarSupportHeadings { get; init; } = DefaultAvatarSupportHeadings;

    /// <summary>
    /// 対応を宣言する見出しの既定。**保存済みの設定にも、使うときに合わせて足す**
    /// （<see cref="AvatarSupportHeadings"/> は settings.json に丸ごと保存されるので、
    /// 既定に語を足しても今の利用者には届かない）。
    ///
    /// 検索用〜セットアップ済は 2026-09-11 に足した。所持207件の実データで、
    /// 「🔍検索用🔍」（アバターの商品IDで探す人向けに対応アバターのURLを並べる）や
    /// 「プリセットについて」「位置設定済アバター」の下に対応の一覧が置かれていた。
    /// </summary>
    public static IReadOnlyList<string> DefaultAvatarSupportHeadings { get; } =
    [
        "対応アバター", "対応モデル", "対応リスト", "対応表", "対応一覧", "Supported", "Compatible",
        "検索用", "プリセット", "位置設定済", "設定済みアバター", "セットアップ済",
    ];

    /// <summary>
    /// 読まない見出し。クレジット節のリンクは宣伝画像に使ったモデルへの謝辞で、
    /// 実測では34件中0件しかアバターではなかった。
    /// </summary>
    public IReadOnlyList<string> AvatarIgnoredHeadings { get; init; } =
        ["クレジット", "credit", "thanks", "さんくす", "使用素材", "利用規約", "規約",
         "注意", "更新", "履歴", "導入", "マニュアル", "同梱", "内容物"];

    /// <summary>対応アバターを検出し直すまでの日数。</summary>
    public int AvatarDetectRecheckDays { get; init; } = 90;

    // 画面が覚えている状態（ナビ・絞り込み欄の畳み方・積んだ条件・窓の位置）は ui-state.json（UiState）へ分けた（技術的負債 3-2）
}

/// <summary>
/// ショートカットの割り当て。**キーの書き方は人が読める文字で持つ**（"Ctrl+Enter"・"Alt+Left"）。
/// settings.json を開いて直せるようにするため。空文字は「割り当てなし」。
/// </summary>
public sealed record ShortcutSettings
{
    /// <summary>
    /// 編集画面の「保存して次へ」と、未確定の画面の「このIDで確定する」（ユーザ判断 2026-10-01）。
    /// どちらも「この1件を決めて次へ」なので1つのキーにする（設定は1つのキーを1つの操作にしか付けない）。
    /// </summary>
    public string SaveAndNext { get; init; } = "Ctrl+Enter";

    /// <summary>
    /// 編集画面の「スキップ」。Ctrl+N＝次（ユーザ判断 2026-10-02）。**文字の欄の中でも働く**——編集画面はほぼ常に欄の中にいる（B11）。
    /// 前の Ctrl+Shift+→ は欄の「1語ずつ選ぶ」を取り上げ、前へと Shift の要る・要らないが揃わなかった。
    /// Ctrl+N は文字の欄で使う操作が無く、このアプリには「新規」も無いのでぶつからない
    /// </summary>
    public string Skip { get; init; } = "Ctrl+N";

    /// <summary>
    /// 編集画面の「← 前へ」。Ctrl+P＝前（ユーザ判断 2026-10-02）。スキップと同じく**文字の欄の中でも働く**。
    /// 前の Ctrl+Shift+← は欄の「1語ずつ選ぶ」に譲って欄の外だけで効かせていた（2026-09-28）が、文字の操作とぶつからないキーに移したので譲る物が無い。
    /// このアプリに「印刷」は無い。Microsoft IME の変換中の Ctrl+P（全角英数）は IME が先に受ける
    /// </summary>
    public string Previous { get; init; } = "Ctrl+P";

    /// <summary>画面の中の文字を探す帯を出す（どの画面でも同じ・B2）。</summary>
    public string FindInPage { get; init; } = "Ctrl+F";

    /// <summary>直前の画面へ戻る（どの画面でも。編集画面の「前の1件へ」は「← 前へ」ボタンと <see cref="Previous"/>）。</summary>
    public string Back { get; init; } = "Alt+Left";

    /// <summary>戻った先からまた進む（ユーザ指示 2026-09-20・M7。ブラウザと同じ形）。</summary>
    public string Forward { get; init; } = "Alt+Right";

    /// <summary>
    /// 表示を1段大きくする（ユーザ指示 2026-09-29）。ブラウザや多くのアプリと同じ Ctrl＋＋。
    /// OemPlus は US 配列の「=」、JIS 配列の「;」のキーで、Shift を足した「＋」とテンキーの＋でも働く
    /// （<c>Shortcuts.Matches</c>）。**文字の欄の中でも働く**——欄でこのキーに割り当てのある操作は無い。
    /// 前の版の settings.json にはこの項目が無い。読むと既定が入る
    /// </summary>
    public string ZoomIn { get; init; } = "Ctrl+OemPlus";

    /// <summary>表示を1段小さくする。Ctrl＋－（テンキーの－でも働く）。</summary>
    public string ZoomOut { get; init; } = "Ctrl+OemMinus";

    /// <summary>表示の大きさを 100% に戻す。Ctrl＋0（テンキーの0でも働く）。</summary>
    public string ZoomReset { get; init; } = "Ctrl+D0";

    /// <summary>
    /// 未確定の「除外する」（2026-12-11・ユーザ判断 G）。登録の Ctrl+Enter と対の「この1件を片付けて次へ」。
    /// **入力欄の中では効かない**（欄の Ctrl+Delete は「後ろの1語を消す」。Delete は欄に譲るキー：<c>Shortcuts.YieldsToText</c>）。欄から出るのは Esc。
    /// 前の版の設定には無いので、無ければこの既定で読む
    /// </summary>
    public string ResolveExclude { get; init; } = "Ctrl+Delete";
}

/// <summary>
/// ウィンドウの位置・大きさ・最大化。**位置と大きさは画面の画素（物理ピクセル）**で持つ（2026-09-29）。
/// 前は WPF の DIP で持っていたが、モニターごとの拡大率（Per-Monitor V2）では DIP の座標がモニターの間で重なり、
/// 拡大率の違うモニターで閉じると別の場所・別の大きさで開いた。
/// </summary>
/// <summary>1つの画面のカードの幅とリストの行の高さ（DIP。<see cref="AppSettings.ItemViewSizes"/>）。範囲の外の値は使う側が収めて読む</summary>
public sealed record ItemViewSizeEntry
{
    public int CardWidth { get; init; } = 228;

    public int ListRowHeight { get; init; } = 52;
}

public sealed record WindowPlacement
{
    public double Left { get; init; }

    public double Top { get; init; }

    public double Width { get; init; }

    public double Height { get; init; }

    /// <summary>
    /// 最大化していたか。
    /// 位置と大きさは「最大化を解除したときの姿」を保存する。
    /// 最大化中の値を書くと、解除したときに画面いっぱいのまま戻らなくなる。
    /// </summary>
    public bool IsMaximized { get; init; }
}

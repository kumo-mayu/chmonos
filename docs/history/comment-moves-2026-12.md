# コメントから移した経緯（2026-12）

コードのコメントを「今も守る制約・意外な動き・数値の根拠」だけに短くしたとき、history や git log に見つからなかった経緯を1行ずつ残す。形式は「ファイル:要点」。

## Chmonos.Mcp

- AnswerShaper.cs:`search_items` の件数の上限は前は50で、本物の要約では収まらず件数を半分にして引き直し、ほぼ25件で返っていた（50と頼んで25件が来るのは AI に分かりにくい）ので30にした（2026-11-13）
- AnswerShaper.cs:省略の答えの引き直し方を道具ごとに渡すのは、前はどの道具でも「limit を減らして」と言い、limit の無い道具（商品1件など）で AI が無い引数を付けて呼び直しかねなかったため（2026-11-13）
- McpProgram.cs:stderr のログを UTF-8 にしたのは、既定の Shift_JIS だと Claude Code のログで字化けしたため（2026-11-13 に実機でつないで確認）
- ChmonosTools.cs:一覧を1件ずつ削るのは、配列ごと Slim に渡すと上限が50だった時に limit 31〜50 で続きの印と食い違い、切った分を取れなくなったため（2026-11-13 の点検 M4）
- ChmonosTools.cs:`max_chars` を JSON にした後の長さで二分探索するのは、制御文字が `\uXXXX` の6字になり、6,000字の本文が3万字を超えたため（2026-11-13 の点検 M3）
- PlainJsonEncoder.cs:Claude Code から呼んで、全角空白と絵文字が既定の書き方では `\uXXXX` で返るのを確認（2026-11-13）

## Chmonos.Api

- ApiServer.cs:API は前は別の実行ファイル（`Chmonos.Api.exe`）で、アプリの書き込みの門・商品の錠をすり抜けずに書き込みを足せなかったため、アプリと同じプロセスにした。トークンの作り直しも前は別の実行ファイルの `--new-token` だった（headless-core-2026-10-13 段2）
- ApiServer.cs:待ち受けを始めてから記録を書き終えるまでを1つの失敗の扱いで覆うのは、前は記録の保存が失敗すると待ち受けが誰にも持たれず残り、オフにしても止まらず古いトークンで答え続けたため（点検36）
- ApiSync.cs:書き込みの API の読み直しを1つずつにするのは、前は錠を待つ間に取り込みが始まると、差し替えていないのに書けたと答えたため（点検37）
- ApiUnityEndpoints.cs:配列の中の null を 400 にするのは、前は null で落ちて 500 になったため（点検40）
- PluginLaunches.cs:答えの `launch` を行から決めるのは、前は unavailable の時しか返さず、起動を外されたソフトの送り直しが 200 で何も無かったため（Gemini の点検 P2・2026-12-01）
- PluginManifestUpdates.cs:名前の変更を 409 にしないのは、前は 409 で request で求め直させたが、名前空間を持つソフトは名前が違うと別のソフトと見られ求め直せなかったため（Gemini の点検 P1）

## Chmonos.Query

- SearchExpression.cs:`textOptions` の大文字小文字の既定を「区別する」にしたのは、前は false で、targets だけ書くと黙って区別しなくなっていたため（2026-11-28 の試験で見つけ、画面に揃えた）
- Search/ConditionRequest.cs:数の範囲の片側を省けるのは、前は省けない欄で省くと 0 と読んで 0〜0 を探し黙って0件になったため（2026-10-14・使い手の試作で見つかった）
- Catalogs.cs:unityPackage の zip を要約だけでなく中身の一覧からも数えるのは、前は要約だけを見ていて、送れるのに一覧と hasUnityPackage から漏れたため（点検40）
- Contracts.cs:要約の欄を商品の欄そのものにしないのは、前は同じ名前なのに違う値になり得たため（2026-10-14・ユーザ判断で揃えた）

## Chmonos.App と tools（2026-12-17）

- SearchViewModel.Modules.cs:既定に「お気に入り」を入れた直後、選ぶ形の条件が先頭（お気に入りのみ）で始まり初回の検索が0件になっていた。足しただけでは絞らない形に直した（2026-09-30）
- SearchViewModel.Modules.cs:条件の保存を閉じる前に今書くのは、条件を変えて0.5秒以内に閉じると遅らせた保存が走らず次の起動に残らなかったため（2026-09-30）
- SearchViewModel.cs:指紋を同じ実体なら再利用するのは、2万件で取り直し約1秒・割り当て81MBだったため（2026-12-04 の洗い出し）
- ItemRows.cs:記録の場所の有無確認は、前は記録のパスが空のときだけ「見つかりません」を出し、移したファイルも普通の行で出ていたため（点検 2026-09-30 B）
- ItemCardViewModel.cs:アバター管理のカードに選ぶ箱を出さないのは、出すと選べても送る先が無かったため（メモ9-⑤ 2026-10-02）
- SearchViewModel.ShowOnly.cs:編集で候補・範囲が変わったら絞り直すのは、前は全件を読み直すまで古いままだったため（外部の点検 2026-10-07）
- ResolveViewModel.cs:登録の一括を1回の命令で渡すのは、前は1件目で商品を作り残りを1件ずつ確定の命令で足していて、途中失敗で半分だけ登録された商品が残ったため（日付不明・��
- ResolveViewModel.cs:一覧の読み直しをディスクを見る所だけ裏で行うのは、前は画面のスレッドで同期に読み取り込み元が外付けだと数秒止まったため（2026-09-24・��
- ResolveViewModel.ArchiveContent.cs:根にしてよいフォルダを狭くするのは、作り物を %TEMP% に置くと .url を目印に Temp 全体が根になったため（2026-09-17・��
- ResolveViewModel.ArchiveContent.cs:数えた後は始めた時の商品に固定するのは、待つ間に別の商品を選ぶと別の商品へ登録していたため（外部の点検 2026-10-06・��
- InboxViewModel.cs:束の入れ子の一覧は見える行だけ作るのは、知らせ1000件で開くのに約7秒固まったため（2026-09-24・��
- AvatarsViewModel.cs:同じ名前を許すので日付が見分けの手掛かり等は docs/history/modifications.md Q27 に既にあり
- AvatarsViewModel.cs:書き込みの失敗を押した欄の下に出すのは、前は一律で上の段に出し押した所から遠く幅が狭いと切れたため（2026-10-03）
- AvatarsViewModel.cs:打ちかけを行の選び直しで残すのは、前は黙って消え同じ画面のメモだけが書き切られる食い違いがあったため（日付不明）
- ResolveViewModel.Target.cs / ResolveViewModel.Queue.cs:対象を1か所で決める・登録の列を行ごとに持つのは、前は種類ごとに別のボタンで効く先がばらばらだった／登録の進みが1組で全体の操作が止まったため（日付不明）
- ItemViewModel.cs:お気に入りの星は前は検索のカードでしか付けられなかった
- MainViewModel.cs:ナビの頭の件数を日本語で言うのは、前は「123 items / 45 shops」と英語のまま出ていたため
- ItemSelectionActions.cs:送れる物が複数ある商品を1件ずつ番号付きで聞くのは、前はまとめて1つの窓にチェックで並べていたため
- ItemSelectionActions.cs:既に入っている商品を重ねて足さないのは、前は商品ページの道だけ重ねていたため
- MainViewModel.Drop.cs:前はいつも取り込みに積んでいた
- ItemAvatarRegistration.cs:アバター登録の書き込み失敗を画面で言うのは、前はログに残るだけで押しても何も起きないように見えたため（外部の点検 2026-10-07）
- ItemSelectionActions.cs:改変へ足すとき保存の失敗を見るのは、前は商品ごとに保存して失敗を見ず、足せていないのに「追加しました」と言うことがあったため（Codex の点検 2026-11-03）
- ItemUnityActions.cs:改変へ行を足す保存を改変ごとに1回でまとめるのは、前は1行ずつで途中の失敗により一部だけ残り、やり直すと2重になったため（Codex の点検 2026-11-03）
- ItemViewModel.Unity.cs:送る道の記録を使い回さないのは、前は使い回して重ねていたため（Codex の点検 2026-11-03）
- MainViewModel.Drop.cs:ドロップで画面を移さないのは、前は取り込み画面へ移り見ていた画面が勝手に替わったため（点検 2026-09-23・動線の点検 A2）
- MainViewModel.Background.cs:待っても戻らない物を取り込み画面で言うのは、前は外付けと同じに黙っていたため（移動の点検 9・2026-10-05）
- ItemListColumns.cs:列の出し分けの注釈は実装に合わせた（前は逆に書いてあった。2026-09-20）
- FolderViewModel.cs:前は足すだけで外せなかった
- FolderViewModel.cs:（前は毎回、木の全部の行を作ってから捨てていた）
- ImportViewModel.cs:前は全部をこの1行に繋げていて、ボタンの横で切れて「見つかりませんでした」の手前までしか読めなかった。
- ImportViewModel.cs:前は黙って飛ばしていて、探す物がそこにあったのかが分からなかった。
- ImportViewModel.cs:以前は設定に関係なく「見つけても勝手には取り込みません」と出していて、入にした人には嘘になっていた。
- ImportViewModel.cs:前は何も起きないまま帯が「始めています…」で止まっていた。
- ImportViewModel.cs:（前は走っていると映らず、中断も押せず、取り込み中に塞ぐ保存先の変更も押せた）
- ImportViewModel.cs:前は数えるだけで画面のどこにも出ず、そのファイルは商品にも未確定にも入らないまま黙って消えたように見えた。
- ImportViewModel.cs:（前は1行につないでいて、2種類が重なると、どの次の手がどの件の話か読みにくかった）
- ModificationHubViewModel.cs:前は確かめずに差し替えていたので、別の行を選んだ後でも前の商品へ引き戻していた。
- ModificationHubViewModel.cs:（前は画面のスレッドで zip を開いていた）
- ModificationNameDialogViewModel.cs:前は右のアバターの枠の下端に名前の欄があり、改変が多いと流した先になり、欄の Enter でも作れなかった。複製は名前を聞かずに「〇〇のコピー」で作っていた。
- ModificationNameDialogViewModel.cs:（前は作る時に別の窓で聞き直していた）
- ModificationViewModel.cs:前は全部送っていて、古い版や別の種類まで入った
- ModificationViewModel.cs:前は画面のスレッドでその場で読み、送るたびに1枚ぶん止まっていた
- ModificationViewModel.cs:（前は古いまま残った）
- ModificationViewModel.cs:前は確かめずに差し替わり、何を指していたか分からなくなった。前の名前と場所を出し、戻し方を書く。
- ModificationViewModel.cs:前は外すと確かめずに行ごと消え、どのファイル・どの unitypackage を使ったかの記録も戻らなかった。
- ModificationVpmRows.cs:前は API でしか読めなかった
- SettingsViewModel.cs:前は黙って丸めていて、500 と打っても 365 で保存され、何も言われなかった。
- SettingsViewModel.cs:前は書くのを待たずに読み直していて、消したはずの履歴が検索画面に残って見えることがあった。
- SettingsViewModel.cs:（前は何も出ず、一覧も古いままだった）
- SettingsViewModel.cs:前は帯も中止の口も無く、書き出し中に星を押すと、見た目はすぐ付くのに保存は終わるまで約65秒待たされた。
- SettingsViewModel.cs:前は投げっぱなしで、書けない場所だと何も言わずに止まり、「次の起動から使います」とも出なかった。
- SettingsViewModel.cs:前はここで閉じ直していたが、命令が一度開けた隙間に待っていた書き込みが古い保存先へ流れていた。
- ModificationViewModel.cs:紐付けの差し替えを確かめてから行うのは、前は確かめずに差し替わり、何を指していたか分からなくなったため
- App.xaml.cs:2026-11-28 の点検で、HTTP/保存先まわりに通る試験が無かった事が分かった（調べていない・docs 未確認）
- App.xaml.cs:2026-10-01 の点検で、環境変数と無関係な本番の location.json を消す経路を見つけた（押されてはいない）（docs 未確認）
- AppServiceContainer.cs:2026-10-02 アバター ID のコピー（docs 未確認）
- Services/UnityImportQueue.cs:2026-10-14 使い手の試作 4-1。API 側は editorClosed にして直した（docs 未確認）
- Services/PluginMenuService.cs:review-2026-12-04 の残りの3か所の5（捨てるのは起動すると決まった後）
- Services/Shortcuts.cs:2026-10-02 まで前へだけは欄に譲っていたが、既定を Ctrl+P に移して譲る理由が無くなった
- Services/Shortcuts.cs:Alt＋← は 2026-09-12、Ctrl+Shift＋→ は B11 で欄の中でも横取りに決めた
- Services/UnityProjectTab.cs:2026-09-19 まで開くタブの決め方が「全部」だった
- ViewShot/Scenes.Screens.cs:2026-11-07 多い一覧を、見えている分から作る直しの確かめと組む時間の比べ
- ViewShot/Scenes.SearchModuleReview.cs:2026-11-20 の撮影で失敗した場面（チップの折り畳み）
- Controls/ProgressiveItems.cs:点検 2026-10-01 と同じ形の記述
- AppTheme.cs:主窓を DWM で隠す方式の実測（隠す前 560〜607ms・隠した後 538〜597ms・空の暗い地のコマ約0.3秒・2回目で見せる案は3巡中2巡で白1コマ残る）（2026-09-30）※
- FilePoolRows.cs/FilePoolViewModel.cs:ファイル割り振りのチェック数え直しの測定（5000個で1.0〜1.8秒）（2026-11-13）※
- FirstRunStoreCheck.cs:初回「はじめる」で版を確かめる前に location.json を書くと新バージョンのデータで止まり選び直せなかった穴（点検 2026-11-10）
- IItemImagesListener.cs / IPendingWrites.cs:画像取得通知・未保存の書き込みの配線が一部の画面だけで漏れていた洗い出し（2026-09-29 / 2026-09-20）
- RegistrationQueue.cs:画像を入れ終わる前に列から外すと閉じた時に画像が入らず続かなかった（外部の点検 2026-10-06）
- StatsViewModel.cs:12ヶ月選択で買った月が1つだと棒1本だけ浮く不具合（点検 2026-09-23）
- UnresolvedUnitCounter.cs:2回目が始まると同じ行を2本が並んで組んでいた（8万件で各4秒・ゴミ2倍）の足跡確認（2026-09-30）

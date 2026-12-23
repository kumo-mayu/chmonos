# 文書の入口

守ってほしい決め事は `CLAUDE.md`。ここはそれ以外の文書の索引。

## リポジトリの地図

| 置き場 | 中身 |
|---|---|
| `Chmonos.App/` | 画面（WPF）。`Views/`・`ViewModels/`・`Controls/`（`SuggestBox`・`ColumnsPanel` など共通の部品）・`Services/` |
| `Chmonos.Core/` | 画面に依存しない本体。`Booth/`（通信のゲート）・`Commands/`（`UiCommand`）・`Models/`・`Storage/`・`Scanning/`（取り込み）・`Resolution/`（商品IDの特定）・`Search/`・`Services/`・`Images/` |
| `Chmonos.Core.Tests/` | 既定のテスト一式（通信しない） |
| `Chmonos.App.Tests/` | 画面の側（ViewModel・App の Services）の試験。ファイルの頭文字で3つのプロジェクトに分けて走らせる（I〜R は `Chmonos.App.Tests.IR/`、S〜Z は `Chmonos.App.Tests.SZ/`。どちらもファイルを持たず参照するだけ）。窓を出さず、一時フォルダの保存先と作り物の BOOTH で組む。書き方は `docs/dev/app-tests.md` |
| `Chmonos.Query/` | 外から使う API の中身（読むだけの問い合わせ層。HTTP を持たない）：保存先の写し・答えの形・検索の式・選択肢の件数・読み直し（`docs/spec/local-api.md`） |
| `Chmonos.Api/` | 外から使う API のライブラリ（HTTP の口と守り・同期）。アプリ（`Chmonos.exe`）と同じプロセスで動く。前は別の実行ファイル `Chmonos.Api.exe` だった（2026-10-13 に廃止） |
| `Chmonos.Query.Tests/`・`Chmonos.Api.Tests/` | 問い合わせ層の試験（答えの見本 `Golden/`）と、API を本当に待ち受けさせて叩く試験 |
| `Chmonos.Mcp/`・`Chmonos.Mcp.Tests/` | AI（MCP の使い手）からローカル API への通訳（`Chmonos.exe --mcp`。stdio・読む道具と書き込みの道具・許し・答えの切り詰め）と、その試験（一時フォルダの保存先で API を立て、公式の MCP の使い手でつなぐ）。[mcp.md](spec/mcp.md) |
| `BoothZipInspector/`・`BoothIdResolver/`（と `.Tests`） | zip の手掛かり読み・商品IDの特定のライブラリ（本体が使う） |
| `experiments/` | 採否を決めるための計測・試しの実行ファイル（BOOTH へ実際に問い合わせるものもここ）。一覧は `experiments/README.md` |
| `research/`（直下） | 初期の調査に使ったスクリプトと結果（結果の JSON は無視）。**調査の文書は `docs/research/`** |
| `mock/` | 画面のモック（Claude Design のキャンバス。`*.dc.html` が1画面ずつ）。今の画面とは違う所がある。キャンバスの道具ごと書き出した1枚の HTML は、許諾の無い他社のコードとフォントを含むので置かない（2026-10-07 に履歴からも外した） |
| `design/icon/` | アプリのアイコンの元の SVG と、`.ico` を作り直す台本（`design/icon/README.md`） |
| `tools/comment-diff.mjs` | 指定した版から変えた .cs・.xaml を、コメントと文字列の外の空白を除いて比べ、コメント以外が変わったファイルを挙げる（コメントだけを直した時の確かめ。`node tools/comment-diff.mjs <版>`） |
| `tools/wording.mjs` | 画面に表示される文を App と Core から集め、書き方の決まりに外れていそうな所に印を付ける（使い方はスキル `ui-wording`） |
| `tools/SandboxGen/` | 確かめ用の写しを、作り物のデータで組み立てる道具（アプリと同じ道で書く・BOOTH へ問い合わせない）。ソリューションには入れていない。呼ぶのは `ui-check` の `New-ChmonosSandbox -Recipe` |
| `tools/ViewShot/` | 窓を出さずに、画面や部品を作り物のデータで組んで PNG に描く台。前後の画像を比べる `diff` も持つ。見た目だけの確かめはアプリを起動せずにこれで行う（使い方と、確かめられない物はスキル `ui-check`「窓を出さずに描く」） |
| `tools/plugin-sample/` | 外のソフトから右クリックに項目を足すプラグインの最小の見本（PowerShell 7 の台本1本。探す・許可を求める・宣言・待つ・結果を返す）。[plugins.md](spec/plugins.md) |
| `sdk/` | プラグインを作る人向けの SDK（AI にも渡す1枚 `sdk/README.md`・Python と C# の1ファイルのクライアントと雛形）。C# の exe の雛形 `sdk/csharp/console` はソリューションの `sdk` フォルダに入れ、普段の `dotnet build Chmonos.sln` で一緒にビルドする（クライアントを直して雛形が通らなくなったら気づける）。C# のクライアントは `Chmonos.Api.Tests` が取り込んで本物の API に当てる。API の仕様を変えたら `sdk/README.md` も直す |
| `.claude/skills/`・`.claude/rules/` | 繰り返す手順（`ui-check`・`ui-wording`・`perf-measure`・`feedback-log`・`wrap-up`・`parallel-fix`・`public-docs`）と、App・Core のコードを触るときだけ読み込まれる決め事（`screen-and-wording.md`）。写しの保存先の一覧は `ui-check/sandboxes.md`、確かめの道具の一覧は `ui-check/tools.md` |
| `docs/history/author-memos/` | 作者の出発点のメモ（`作業方針メモ.md`・`モック用画面メモ.md`・`Re画面として不足しているもの（重要度順）.txt`）。2026-09-24 に直下から移した（中身は変えていない）。書き直さない |

## 文書の種類

- **`spec/`** — 話題ごとの**今の決め事**。1ファイル200行まで。冒頭に要点・コードの場所・経緯へのリンクがある。**作業の前にまず読む。**
- **`dev/`** — 作るときの落とし穴（[wpf.md](dev/wpf.md)：XAML・一覧・絵のメモリ・XML／[powershell.md](dev/powershell.md)：確かめと作り物のデータのスクリプト／
  [app-tests.md](dev/app-tests.md)：画面の側の試験の書き方・何を試験で確かめて何を画面で見るか・試験を重くしない書き方（本体の試験も）と重い試験の探し方）。書く前に読む。
  [file-lifecycle.md](dev/file-lifecycle.md) は手元のファイルが取り込み・未特定・外す・見つからない・移動・一時展開でどう記録され変わるかの地図（2026-10-05 にコードから。気になった所の一覧つき）。
  [ui-shots.md](dev/ui-shots.md) は画面の静止画の網羅の表（画面・状態 → 描画台の場面名・描けない物）と、全部を撮って索引付きの zip にまとめる `ViewShot catalog` の使い方。
  [ui-paths/](dev/ui-paths/README.md) は画面ごとの操作の経路（目的ごとの手順・手数・画面の間の行き来・部品の一覧。2026-11-15 にコードから。頻度はユーザが付ける）。
  [release-handoff-2026-10-07.md](dev/release-handoff-2026-10-07.md) は公開の準備への申し送り（配る形・コード署名・データの置き場の説明・実機で確かめた動き・配ってはいけない物）。
  [build.md](dev/build.md) はビルドとテスト、配る物（実行ファイル1つ＋`assets`）の組み方（2026-10-07 に直下の README から移した。直下の README は使う人向け）。
  [large-classes.md](dev/large-classes.md) は大きなクラスを分ける決め事（触るときにその分だけ分ける・分ける前に試験を足す）と残り（2026-11-20 に open.md から移した）。
  [signing.md](dev/signing.md) はコード署名をしない判断（2026-10-07）と、配る zip の手順（tag から GitHub Actions で1回だけ組む）。SignPath の調べも残してある。
- **`booth/`** — BOOTH の商品ページの原稿（[item-page.md](booth/item-page.md)。BOOTH は Markdown が効かないので本文は素の文字）と、配る zip に入れる [zip-README.txt](booth/zip-README.txt)、書き足す候補の一覧 [additions-2026-10-07.md](booth/additions-2026-10-07.md)。書き方と点検は `public-docs` スキル。
- **`history/`** — 決めたときの経緯（grill・当時の数字・訂正）。書かれた時点の記録なので、今の決め事と食い違う所がある（そのときは spec が正）。
- **`research/`** — 調査と計測の記録。
- **`feedback/`** — 画面への意見。`open.md` が未対応・記録のみ、`done-YYYY-MM.md`（2026-09〜）が直した記録（09 は U番号・D番号。大きいので丸ごと読まない）、`done-index.md` がその見出しの1件1行の索引（`ファイル:行` 付き。探す時はここを Grep する。`feedback-log` スキルの台本が作り直す）、`ui-flows-2026-09-15.md` が画面と状態ごとの操作の動線と、意図と違う動き・その画面に無い機能の一覧（UI 案を練るときの材料）、`ui-consistency-2026-09-20.md` が語・メニュー・窓・入力・空表示の**揃っていない所**の一覧（同じく材料。W/R/M/B/D/E/I/V の番号で指す）、`behavior-2026-09-20.md` が**動き**の変な所の一覧（中断・待ち・同時に走ったときの取り違え・保存の競合・裏の作業・データの決め事。L/C/N/P/G/X/J/Q の番号で指す）、`review-2026-09-23.md` がその後の全体の点検と直した記録（判断をもらった2件を含む）、`review-2026-09-29.md` が直しの漏れの洗い出し、`review-2026-09-30-store-incident.md` が道具が友人の写しを開いて動かした件（2026-09-30）、`overnight-2026-09-29.md`・`overnight-2026-09-30.md` が夜の作業の報告、`notice-placement-2026-10-03.md` が操作の知らせの置き場の洗い出し（メモ20-②③）、`manual-check-2026-09-28.md`・`manual-check-2026-10-02.md`（この2つは役目を終えた）・`manual-check-2026-10-03.md`・`manual-check-2026-10-04.md`・`manual-check-2026-10-04-night.md` が、人が見ないと決められない物の確認項目。
- **`features.md`** — 機能の一覧（何・なぜ・状態・出典）。1行が長いので行を Grep して直す。

## spec（今の決め事）

| ファイル | 話題 |
|---|---|
| [data-model.md](spec/data-model.md) | 保存するファイルの一覧、商品の `booth`／`local`、手元のファイル、所持の数え方 |
| [data-writing.md](spec/data-writing.md) | 書き方（持ち主の項目だけを錠の中で重ねる・書き手が複数いるファイル・計算で出せる値を書かない・手で直した JSON・やりかけの記録・JSON から来た値の形） |
| [data-format.md](spec/data-format.md) | 保存データの形式の版（ファイルごと・保存先ごと）、起動したときの確かめ、形式を上げる前の控え、新しい版の確認 |
| [local-api.md](spec/local-api.md) | 外から使う API：アプリと同じプロセスがローカルの HTTP で答える（設定でオン）、読むだけ、同期・守り・ブラウザから・共通の決まり |
| [local-api-shapes.md](spec/local-api-shapes.md) | 外から使う API の URL の一覧（広めの案）・商品1件の形・検索の式（AND・OR・NOT）・SSE の出来事 |
| [local-api-internal.md](spec/local-api-internal.md) | 外から使う API で今まで出していなかった内部の情報：出す・出さない・後回しの仕分け（2026-11-27）と作る順、内部の一覧（recent・folders・excluded・unresolved）と取り込みの進み具合の形 |
| [local-api-extensions.md](spec/local-api-extensions.md) | [採用]・宣言と値の読み書きを作った 外のソフトが商品・改変・ファイル・ショップ・全体に自分の情報を置く（拡張データ）：名前空間・欄の宣言と型（表を含む）・持ち主だけが読めるメモ欄・人は見るだけ・別のファイルに置く |
| [local-api-extensions-api.md](spec/local-api-extensions-api.md) | [採用]・一部実装 拡張データの URL と答えの形・値の確かめ・ETag と 412・付け先の変化（商品 ID の付け替え・統合・削除・改変の削除）に付いていく処理 |
| [local-api-extensions-search.md](spec/local-api-extensions-search.md) | [採用]・まだ作っていない 拡張データの検索とメモリ：`search: true` の欄だけメモリに持つ・欄ごとの検索の条件（型から今の部品を当てはめる）・仕様として出来ない事 |
| [local-api-organize.md](spec/local-api-organize.md) | 外から使う API の整理の書き込み（改変の名前の変更・複製・削除・写真ほか）と、元に戻せない変更の確かめの窓（202 と問い合わせ）・ソフトの信頼 |
| [local-api-organize-tags.md](spec/local-api-organize-tags.md) | 外から使う API のユーザータグと属性の整理（名前の変更・まとめる・消す・小分類の移動・入れ子・メモ・並べ替え。今ある名前への名前の変更は 409） |
| [local-api-saved-searches.md](spec/local-api-saved-searches.md) | 外から使う API の保存した検索の書き込み（足す・名前の変更・フォルダ・並べ替え・消す。条件は読む口の search の形で、保存の形に戻すと変わる式は 400・同じ名前は 409） |
| [local-api-registry.md](spec/local-api-registry.md) | 外から使う API の統計を読む道と、アバターの登録簿・共通素体・ショップのメモ・ファイルのバリエーションを書く道 |
| [local-api-stored.md](spec/local-api-stored.md) | 外から使う API で手元に控えた情報を読む道：unitypackage の中身と GUID の逆引き（持ち方とメモリの計測）ほか、控えごとの URL・形・出す範囲 |
| [api-clients.md](spec/api-clients.md) | 外から使う API のソフトごとの許し：許しを求める流れ・窓・書き込みの種類・ハッシュの控え（`api-clients.json`）・設定の「つないでいるソフト」・古い `api.json` のトークンの扱い |
| [api-clients-blocking.md](spec/api-clients-blocking.md) | 外から使う API で、拒否が続いたソフトを止める（数え方・上限・置き場・設定の「止めているソフト」。api-clients.md から分けた） |
| [plugins.md](spec/plugins.md) | [採用]・①②とも実装 許したソフトが右クリックなどに項目を宣言して足し、押されたら宣言した情報を詰めて知らせる・画面の操作の購読。届け方はソフトが取りに来る（長く待つ GET）。v1.3.0 に入れる見込み |
| [plugin-manifest.md](spec/plugin-manifest.md) | [実装中] 外のソフトの manifest（名前・名前空間・権限・欄の宣言・メニュー・起動を1つにまとめて送り、窓1回で許す）：形・確かめる順・`launch`・行の `askedScopes`。済んだのは型と検証・初回の口・窓・送り直しの口 |
| [plugin-launch.md](spec/plugin-launch.md) | [実装中] オンデマンド起動：押した時に止まっているソフトを Chmonos が起動する。守り・起動できない行（`unavailable`）・行の `launch`（exe と指紋）・押した時の確かめ・送り直しでの比べと黙った更新・`POST /v1/plugin/bye`・古い出来事を捨てる・起動待ち。済んだのは API と控えの側 |
| [plugins-menu.md](spec/plugins-menu.md) | プラグインの②：項目の宣言（`PUT /v1/plugin/menu` の検証・控え・変わったら聞き直す窓）・画面の「ほかのソフト」（出す所・押せない理由・応答していない）・押したときの `menu` の出来事・結果を返す口・決めた数 |
| [plugin-menu-ask.md](spec/plugin-menu-ask.md) | メニューの項目を押した時に聞く `ask`：種類と検証・押せる条件（1件だけ・候補が無い）・候補1つは聞かない・知らせの `answers` |
| [mcp.md](spec/mcp.md) | AI から使う：`Chmonos.exe --mcp` が MCP のサーバ（stdio）として API に通訳する。起動の分かれ方・探す・許し・トークンの控え・表示の設定・読む道具と改変を変える道具・確かめの待ち方・答えの上限・退けた案 |
| [mcp-registry.md](spec/mcp-registry.md) | MCP の道具：統計・アバターの登録簿・共通素体・ショップのメモ・ファイルのバリエーション |
| [mcp-internal-lists.md](spec/mcp-internal-lists.md) | MCP の道具：最近・フォルダ・除外・未特定・変換の組を読む |
| [mcp-saved-searches.md](spec/mcp-saved-searches.md) | MCP の道具：保存した検索を読む・変える。条件の中の隠す物を印 `withheld` に替える決まり |
| [running-instances.md](spec/running-instances.md) | 動いている Chmonos の一覧：保存先によらない置き場に1本ごとの札（保存先・ポート・api.json の場所・exe）。トークンは書かない・落ちた残りの片付け・読む側の手引き |
| [headless.md](spec/headless.md) | 画面を出さずに動かす（--headless）：起動の守り・通知領域のアイコン・窓を開く／閉じる／終える・画面に依存しない係 |
| [architecture.md](spec/architecture.md) | `UiCommand` を通す物、持ち主を宣言した書き込み、スレッドとディスク、画面の履歴、partial の分け方、試験 |
| [import.md](spec/import.md) | 取り込みの周回と梯子、積む・取り消す・中断、未特定の一覧の合わせ方、⑦ 取り直し |
| [folder-watch.md](spec/folder-watch.md) | 開いている間の監視フォルダの見張り：設定の入り切り、下の帯と自動の取り込み、新しいかの判定・書き終わりの待ち方、取り込み中の後回し、あふれ・張り直し、当てにならない場所 |
| [missing-search.md](spec/missing-search.md) | 取り込み画面の「見つからないファイルを探す」：探す範囲の窓、結び直し・日時の書き方、登録したフォルダの候補と差し替え |
| [background-and-network.md](spec/background-and-network.md) | BOOTH への通信の決め事、優先度、起動時の裏の作業、失敗の書き残し（`logs/app.log`） |
| [id-resolution.md](spec/id-resolution.md) | 商品IDの手掛かり、ファイル名からの自動検索、未特定の画面、「この商品から外す」 |
| [shared-files.md](spec/shared-files.md) | 1つのファイルを2つ以上の商品に付ける：付けるときの窓（付け直す・両方に付ける）、片方の操作がもう片方にどう効くか、容量の合計を1回だけ数える |
| [file-pool.md](spec/file-pool.md) | ファイルの割り振り（サブ画面）：選んだ商品のファイルの溜まり・付いている商品の数の絞り・名前の頭での組・記録から付ける・外す |
| [folder-layout.md](spec/folder-layout.md) | フォルダの置き方（1つ上が商品名・2つ上がショップ名など）を指定して、自動検索の手掛かりにする |
| [private-items.md](spec/private-items.md) | BOOTH に無い商品（仮ID `local-`）、人が入れる名前・カテゴリ・ショップ、「IDを変更」 |
| [search.md](spec/search.md) | 文字列の構文、表記をまたぐ辞書、結果のカード（絞り込みは下） |
| [search-filters.md](spec/search-filters.md) | 検索の絞り込み：条件の種類と意味・同じ種類を複数・「除く」・見出しのメニュー・編集状況・照らし方と選択肢の件数・入口と履歴 |
| [search-recent.md](spec/search-recent.md) | 検索の条件「最近」：最後にそれをしてからの日数の分布とつまみ2つのスライダー・帯の範囲（一週間〜全期間）・はみ出しの寄せ方・除くと記録の無い商品・表示順のボタン |
| [search-saved.md](spec/search-saved.md) | 保存した検索：保存する物・「条件を追加」の隣のボタンから開く一覧・保存の小窓・呼び出して置き換える決まり・キーボード |
| [search-selection.md](spec/search-selection.md) | 選んだときの下の帯：並び・入り切らないときに「その他」へ畳む・タグと属性の足す・外す・その他の中身・書き方 |
| [item-page.md](spec/item-page.md) | 商品ページ、画像（自分で足す・サムネイルの指名）、手元のファイル、購入記録 |
| [edit-screen.md](spec/edit-screen.md) | 編集画面（順番・書きかけ・保存する項目・ファイルを足す・キー） |
| [item-page-text-menu.md](spec/item-page-text-menu.md) | 説明文・メモの右クリック：リンクを開く・コピー・商品として登録、選んだ範囲の商品をまとめて登録（26 の窓） |
| [avatars.md](spec/avatars.md) | 対応アバターの検出、登録簿、所有アバター |
| [avatar-bases.md](spec/avatar-bases.md) | 共通素体、相性の3段階、商品ページの素体経由の札と素体ごとのまとめ・素体の中の並び |
| [conversion.md](spec/conversion.md) | **下書き（v1.3.0・全部［案］）**：変換ツール（もちふぃった～）のプロファイルで使える対応アバター。変換扱い・判定の段・画面 |
| [modifications.md](spec/modifications.md) | 改変の記録（構成物・画像・Unity プロジェクト）、改変の画面、「Unityで選択」 |
| [modification-members.md](spec/modification-members.md) | 改変の詳細の「使用アイテム」（1商品1欄・番号と送る順・並べ替え・見せる順） |
| [unity.md](spec/unity.md) | Unity への受け渡し（窓を名指しして送る・連続送り・入り先・プロジェクトタブ・VCC） |
| [unity-vpm.md](spec/unity-vpm.md) | Unity プロジェクトの VPM（読むだけで控える・改変の画面に並べる・同じ GUID の物を送る前に言う） |
| [unity-select.md](spec/unity-select.md) | Unity で選ぶ（手で置いた画像を選ぶ・改変の入り先を開く・1件だけ送った後に入ったフォルダを選ぶ・GUID で今の場所を探す） |
| [folder-view.md](spec/folder-view.md) | フォルダビューの根の決め方、右に出す物、ドライブ文字の読み替え、速さ |
| [item-list-columns.md](spec/item-list-columns.md) | 商品のリストの列：画面ごとに出す列を選ぶ（見出しの右クリック・ドラッグの並べ替え・覚える所）・列の一覧と値・幅 |
| [ui-rules.md](spec/ui-rules.md) | ナビ、並べ替えの出し方、窓と画面の状態、画面の幅、ドロップ、キー |
| [used-updates.md](spec/used-updates.md) | **作っている途中（v1.3.0）**：使っている商品（改変・Unity のプロジェクト）の更新を促す。追加だけの更新の見分け・控え・消える条件 |
| [notifications.md](spec/notifications.md) | 通知の画面（旧「要確認」）：束8つ・行・既読と解消済み・形式の変化の帯 |
| [shops.md](spec/shops.md) | ショップの中：バナーの畳み・1本のスクロール・1行の見出しとメモ・一覧の仮想化・戻る進むでの位置の戻し |
| [stats.md](spec/stats.md) | 統計の画面：3つのタブ（支出・所持／容量・整理／タグ・属性）と期間の欄を出すタブ・選んだタブを覚える・削った欄 |
| [ui-colors.md](spec/ui-colors.md) | 色の表（明るい・暗い）の鍵と役割、色を直に書かない決まり、表示の色の切り替え、暗い表のコントラスト、標準の部品の見た目 |
| [ui-writing.md](spec/ui-writing.md) | 画面の文言の書き方（1つの文言に載せるもの・長さ・要素ごとの型・正確さを落とさない） |
| [ui-terms.md](spec/ui-terms.md) | 画面の用語表の入口（内部の言葉・同じ操作の動詞・決めた呼び方）。`tools/wording.mjs` が読む |
| [ui-terms-avoid.md](spec/ui-terms-avoid.md) | 画面の用語表の続き（使わない語・揃える表記・まだ決めていない揺れ）。`tools/wording.mjs` が読んで印を付ける |
| [ui-dialogs.md](spec/ui-dialogs.md) | 別の窓（ダイアログ）の Enter・Esc、ボタンの並びと名前、取り返しの一文、確認と失敗のアイコン |
| [ui-subwindows.md](spec/ui-subwindows.md) | サブ画面（主の窓を塞がない別の窓）：何をサブ画面にするか・1種類につき1つ・閉じ方・キー・開いている間に記録が変わったとき |
| [ui-input.md](spec/ui-input.md) | 候補の付け方、Enter で決める範囲、名前の変え方、メモの保存、編集画面の保存の分かれ方、右クリックのメニュー、読み上げの名前 |
| [ui-keyboard.md](spec/ui-keyboard.md) | キーの割り当て（Ctrl+F・Ctrl+Enter・Alt+矢印など）、キーボードだけで進める決まり（並び・止まり直し・条件の2段の止まり・乗せたときだけ出すボタン） |
| [ui-empty-and-errors.md](spec/ui-empty-and-errors.md) | 空の表示の3通りの書き分け、押せない理由の表示、知らせずに捨てない失敗、エラーの型、利用者に見せない文、知らせの置き場の共通の決まり |
| [tags.md](spec/tags.md) | タグの管理・属性の管理（大分類／小分類、名前の変更・統合・削除、並べ方、小分類の中を探す、メモ） |

## history（経緯）

| ファイル | 中身 |
|---|---|
| [grill-1-overview.md](history/grill-1-overview.md) | 最初の詳細検討（商品とファイル、要確認の一本化） |
| [grill-2-ui-and-data-model.md](history/grill-2-ui-and-data-model.md) | モック後の UI とデータの形（ファイル構成・購入記録・画面の決まり） |
| [avatars.md](history/avatars.md) | 対応アバターと共通素体の実測・操作の一覧・再測定と採用した案 |
| [ui-revision.md](history/ui-revision.md) | 使ってみて出た指摘（絞り込み・文字列・辞書・ドロップ・購入記録・外す・初期設定・監視） |
| [import-order.md](history/import-order.md) | 取り込みの順序（梯子）を決めた理由 |
| [import-concurrency.md](history/import-concurrency.md) | 取り込み中もアプリを使える（優先度・持ち主・印・⑦） |
| [booth-machine-gate-2026-09-30.md](history/booth-machine-gate-2026-09-30.md) | BOOTH への問い合わせの門を PC で1つにした経緯（選んだ仕組み・2つのプロセスで測った間・一時展開の置き場所を保存先ごとに） |
| [dotnet10-2026-09-30.md](history/dotnet10-2026-09-30.md) | .NET 9 から .NET 10 へ上げた記録（上げた物・絵と木の比べ・配る物の大きさ・速さとメモリ・互換性の表・確かめていない事） |
| [rename-chmonos-2026-10-01.md](history/rename-chmonos-2026-10-01.md) | コード・実行ファイル・リポジトリ・写しの置き場の名前を Chmonos に揃えた記録（変えた物・残した物・確かめ） |
| [private-items.md](history/private-items.md) | 非公開商品の取り込み（38問） |
| [user-images.md](history/user-images.md) | 自分で足す画像 |
| [modifications.md](history/modifications.md) | 改変の記録と改変の画面の刷新 |
| [unity-handoff.md](history/unity-handoff.md) | Unity への受け渡しの実測（シェル・メニュー・ログ監視・プロジェクトタブ・VCC） |
| [folder-view.md](history/folder-view.md) | フォルダビューの根の決め方の試しと速さ |
| [tech-debt-2026-09-14.md](history/tech-debt-2026-09-14.md) | 技術的負債の洗い出しと直した記録 |
| [ui-wording-2026-09-24.md](history/ui-wording-2026-09-24.md) | 画面の文言の AI らしさの点検（型と件数・元になった決め事・手本）と、書き方の決まり・用語表・点検の道具を作り直した理由 |
| [app-tests-2026-09-30.md](history/app-tests-2026-09-30.md) | 画面の側の試験の一式を作った経緯（なぜ・どう組んだか・途中で踏んだ物・書いていて見つけた食い違い） |
| [search-redesign.md](history/search-redesign.md) | 検索画面の刷新（ユーザの案の原文・実装前の照合・決めること） |
| [search-modules-2026-10-01.md](history/search-modules-2026-10-01.md) | 検索の条件を同じ種類で複数・「除く」・編集状況にした記録（ユーザ判断・実装で決めた所・照らす重さの前後） |
| [keyboard-groups-2026-10-01.md](history/keyboard-groups-2026-10-01.md) | 並びは Tab で1回、中は矢印にした経緯（キーボードだけで進める） |
| [keyboard-cards-2026-10-01.md](history/keyboard-cards-2026-10-01.md) | カードの一覧も並びに入れ、キーボードで届かない所を塞いだ経緯（担当KEY2） |
| [search-2026-10-02.md](history/search-2026-10-02.md) | 検索の手直し（2026-10-02 のメモ1・2と「更新あり」の件） |
| [saved-search-button-2026-10-05.md](history/saved-search-button-2026-10-05.md) | 保存した検索の置き場を、畳める節からボタンの一覧へ変えた経緯 |
| [zip-prototype-instructions.md](history/zip-prototype-instructions.md) | zip から商品IDを当てる試作の指示書 |
| [zip-inspector-readme.md](history/zip-inspector-readme.md) | その試作（BoothZipInspector・BoothIdResolver）の使い方。元は直下の README（2026-09-18 に移した） |
| [author-memos/](history/author-memos/) | 作者の出発点のメモ（`作業方針メモ.md`・`モック用画面メモ.md`・`Re画面として不足しているもの（重要度順）.txt`。2026-09-07〜08）。grill-1・grill-2 はこれを前提に決め事を確定させた。2026-09-24 に直下から移した（中身は変えていない） |

## research（調査）

| ファイル | 中身 |
|---|---|
| [mochifitter.md](research/mochifitter.md) | 衣装の変換ツール もちふぃった～ とプロファイルの単位・向き（v1.3.0 の「変換」の下調べ） |
| [id-resolution.md](research/id-resolution.md) | zip → 商品IDの特定（18本・319本での実測） |
| [zip-linking.md](research/zip-linking.md)・[zip-linking-followup.md](research/zip-linking-followup.md) | 並行調査（PDF・CSV・他ツールのDB） |
| [fuzzy-search.md](research/fuzzy-search.md) | 曖昧検索・類義語の調査（入れない推し） |
| [ui-wording.md](research/ui-wording.md) | UI 文言の総調査と用語（2026-09-09 の時点。今の用語表は spec/ui-terms.md） |
| [memory-budget.md](research/memory-budget.md) | メモリの上限と測り方 |
| [large-files-2026-09-30.md](research/large-files-2026-09-30.md) | 大容量のファイル（大きな zip・中身の多い zip・重い unitypackage・大量のファイル）での固まりとメモリ |
| [store-transfer-2026-10-01.md](research/store-transfer-2026-10-01.md) | 保存先の引越しとバックアップを作り物の2GBで通した（時間・メモリ・一致・途中で止めたときの残り） |
| [item-page-open-2026-09-30.md](research/item-page-open-2026-09-30.md) | 商品ページを開く速さ（説明の長さと UI Automation の相手で変わる内訳・履歴と足跡の書き込みを画面のスレッドの外へ・説明を後で作る試作と View を持ち回す試作の数字） |
| [startup-dotnet10-2026-10-01.md](research/startup-dotnet10-2026-10-01.md) | .NET 10 で起動が遅くなった所（JIT が 1 関数あたり約 1.4 倍）と、縮める手（事前翻訳・PGO・段階の翻訳）の効き目 |
| [search-modules-2026-10-01.md](research/search-modules-2026-10-01.md) | 検索の条件の案（2026-10-01 に実装。変えた所は §12）：同じ種類を複数・「除く」・未編集を項目ごとに・同じ種類を隣に並べる。条件ごとの照らす重さ・照らす順・選択肢の件数の計測 |
| [antivirus.md](research/antivirus.md) | セキュリティソフトに怪しまれない作り |
| [youtube-terms.md](research/youtube-terms.md) | YouTube の絵とタイトルを手元に置いてよいか（絵は置かない・題は30日） |
| [booth-terms.md](research/booth-terms.md) | BOOTH・pixiv の規約とアプリの通信・名前（通信は許される範囲・名前は公開前に見直す） |
| [modification-canvas.md](research/modification-canvas.md) | 改変キャンバス（未実装） |
| [alcom.md](research/alcom.md) | ALCOM（VCC の代わりのツール）の置き場所・外から呼ぶ口・この PC の入り方と連携の案（未実装） |

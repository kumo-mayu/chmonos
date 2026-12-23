# UI 検証の落とし穴と対処法

[SKILL.md](SKILL.md) のフローで詰まったときに参照する。いずれも実際に発生した事象。

## UI トレースログ（撮影せずに文言・動作を検証する）

`Start-ChmonosApp` はデフォルトで環境変数 `CHMONOS_UITRACE` を付与して起動する（`-NoTrace` で無効化）。この変数が有効な場合のみ、
アプリは表示したダイアログ文言・押下ボタン・選択ダイアログの応答・実行した `UiCommand` と結果・Unity 取り込み結果を 1 行ずつ出力する（`Core/Services/UiTrace.cs`）。

```powershell
Get-ChmonosTrace -Kind 知らせ -Last 5
Wait-ChmonosTrace -Like '*既に全部入っていました*'   # 出力まで待機
Get-ChmonosTrace -Saved tagcheck -Kind 命令          # 前回起動分（サンドボックス名または Save-ChmonosTrace で付けた名前）
```

- トレースログはサンドボックス別ファイル（`%TEMP%\chmonos-ui-check\<サンドボックス>.uitrace.log`）。同一サンドボックスで次回起動すると前回分は履歴
  （`%TEMP%\chmonos-uitrace-history`・最新 40 件）へ退避される。検証ごとに保持するなら `Save-ChmonosTrace -Name round1`。
- 通知ダイアログ（`Services.Notice`）は自前 WPF ウィンドウ（`Views/NoticeWindow`・AutomationId `ChmonosNotice`）で、本文もボタンも UIA ツリーに出る（本文は TextBox の Name）。
  それでも文言検証はトレースログの方が高速かつ確実（撮影はレイアウトや配色確認のみ）。ファイル／フォルダ選択ダイアログのみ OS 標準ダイアログ（`Select-ChmonosFolder`）。

## UI Automation

- GridView（リスト表示）の行は `ListItem` ではなく `DataItem`。改変画面のように 1 画面に複数一覧があると他一覧の行も混ざるため、行内固有のボタン（「Unity ▾」等）で絞り込む
- 仮想化リストは画面内に描画されている行しか要素が存在しない。「折りたたんだら減るはず」を要素数で検証すると、下方の行が新たに描画されて逆に増えることがある。折りたたみ対象行の有無で判定する
- 画面外要素の BoundingRectangle は空または無限大になる。座標計算前に必ず `Get-ChmonosCenter` を通す
- 商品ページ・編集画面の対応アバターチップ（`ItemAvatarChip`）は、ホバーまたはフォーカスまで内部要素を遅延生成する（`Controls/AvatarChip`）。
  チップ内の ✓・×（`ItemAvatarConfirm`・`ItemAvatarReject`）とコンテキストメニューは、先に UIA の `SetFocus` でフォーカスを当てると出現する
- オーナー付きダイアログ（`ShowDialog`・通知ダイアログ）はメインウィンドウの子要素として出現する（デスクトップ直下ではない）。撮影時は `-Element` に Window 要素を渡す。
  通知ダイアログはメインウィンドウ表示前やアプリ背面時はオーナー無しでデスクトップ直下に出る（`Get-ChmonosDialog` は両方を探索する）
- 「はい・いいえ」のみの通知ダイアログは Esc・× ボタン無効（MessageBox と同仕様）。閉じるにはどちらかのボタンを押す（`Close-ChmonosDialog -Button`）
- `Close-ChmonosDialog` は UIA の Invoke でボタンを押す。**押せない・閉じない場合は「閉じられない:」で始まる文字列を返す**（以前は Enter 送信で閉じており、「いいえ」指定なのにデフォルトの「はい」が押された事例あり・2026-09-30）。ボタン名不一致時は実在ボタン名一覧を返す
- `SendMessage` 系の合成クリックは WPF に届かない
- `GridSplitter` の派生コントロールは ClassName が `GridSplitter` のまま出力される
- **操作可能なコントロールには AutomationId が付与されている**（2026-09-30。`docs/spec/ui-input.md`「読み上げの名前」）。カード・お気に入り星・リスト行・チップ・下部バー・
  未確定行と候補・ファイル行のボタンとメニュー・取り込み結果・設定欄はいずれも UIA 操作可能（実アプリ検証済み）。
  以前の「カードクリックは実入力」「ItemsControl 内は実入力」は不要。ID 一覧は `Get-ChmonosIds` で確認する
- **カード一覧に「行コンテナ」要素は出ない**（2026-09-30）。以前は `ListBox` 配下に行（`ListItem`・型名）が並びその中にカードがあったが、
  現在はカード（`ListItem`・ID `ItemCard`／`ShopCard`）が `CardRowsListBox` 直下に並ぶ。一覧の `ListItem` 数が現在生成されているカード枚数になる。
  一覧自体は SelectionPattern を持たない（ScrollPattern のみ）。タグ／属性管理の行は `CardRowItems` としてツリーに残るが、デフォルトの `Get-ChmonosElements` からは除外される
- 素の `ItemsControl` は現在も子要素を UIA に公開しない。要素が出ない場合は画面側が `Controls/ContentItemsControl` になっているか確認して報告する（スクリプト側で回避しない）
- AutomationId も Name も無くて操作できない要素は報告する（表示文言や順序に依存すると文言変更で検証が壊れる）。商品ページの ID コピーは `ItemIdCopy`（Name「ID 1234567」・2026-09-30 追加）。
  ナビボタンは `Nav.Search`・`Nav.Import`・`Nav.Settings`…（`Nav.<画面>`。戻る・進む・開閉は `Nav.Back`・`Nav.Forward`・`Nav.Toggle`）、
  改変画面の上部切替は `ModificationHubLevel.Project`／`.Avatar`／`.Modification`、
  左ペイン一覧行は `FolderTreeRow`・`TagTopRow`・`AttributeRow`・`AvatarRow`・`AvatarBaseRow`・`ModificationMemberRow`（Name＝行名）、
  ショップ星は `ShopFavorite`（ショップ画面）・`ShopCardFavorite`（一覧カード）、統計行は `StatsShopRow`・`StatsCategoryRow`、商品ページのショップ名は `ItemShopLink`。
  **Expander ヘッダのクリック部（商品説明・BOOTHのタグ・対応アバター・動画など）は状態で Name が変わる**：「商品説明を広げる」⇄「商品説明を折りたたむ」。
  Expander 本体（`ItemDescriptionExpander` 等、Name は「商品説明」固定）を `Set-ChmonosToggleById` で開閉するのが確実。
  リスト行は `ItemListRow`、未確定行は `ResolveFileRow`、未確定フィルタ欄は `ResolveFilter`、検索の「＋ 条件を追加」は `SearchAddModule`（2026-09-30 追加）
- **トグル・チェックボックスは Invoke で状態が反転する。**初期展開済みのセクションを閉じてしまうことがある（Name も状態で変化：「ローカルファイルを広げる」⇄「ローカルファイルを折りたたむ」）。
  現在状態を確認して必要なときだけ切り替える `Set-ChmonosToggleById` を使う
- **ボタン・メニュー項目の Name に含まれる `_` はそのまま出力される**（以前は WPF がアクセスキー記号として先頭 1 つを除去していた。`Services/AutomationNames` で保護）。Name 未設定でヘッダ文字列をそのまま読ませているメニュー項目のみ、先頭の `_` が消える。
  ファイル名絞り込みでは `_` を含まないフィクスチャ名にするか `-Like` でパターンマッチする
- **`SuggestBox` は UI Automation だけでは候補確定できない。**テキスト入力と候補（`Candidates`）表示はできるが、候補行は SelectionItemPattern のみで選択しても確定しない。`Select-ChmonosSuggestion`（実クリック）を使う（アプリ側修正課題として報告済み・2026-09-30）
- **設定の数値入力欄は入力だけでは保存されない**（LostFocus で保存する仕様）。UIA で値を入れても画面表示が変わるだけで `settings.json` は更新されない
- **モーダルダイアログ表示中でも、背面のメインウィンドウ要素は UIA Invoke で反応してしまう。**ユーザには押せない状態のまま検証が進み、ダイアログ応答待ちの処理が走らない
  （最後のファイルを外すと「商品を残しますか」が出るが、応答せず進めて外れていなかった事例あり）。操作後はトレースログでコマンド結果（`DetachFile → …`）を確認する。
  `Show-ChmonosScreen`・`Open-ChmonosItem` はダイアログ表示中なら中断して通知する
- **ドロップダウンメニュー（行の［開く ▾］等）はアプリが背面にあると 1 秒未満で閉じる。**メニュー展開から項目クリックまでを 1 回の呼び出しで行う（`Invoke-ChmonosMenuById`）。
  検索の「＋ 条件を追加」は 2 階層（カテゴリ見出し→条件項目）で、見出しを展開するまで下位項目は存在しない（同関数が順展開して探索する）
- **UIA ツリー全走査は実行中アプリの UI スレッドをブロックする**（`Get-ChmonosIds`・`*` 付き `Get-ChmonosById`・`Get-ChmonosTexts`）。
  パフォーマンス・UI フリーズ計測中は絶対に呼ばない（ツール由来のストールが計測値に混入する）
- **検索フィルタは同一種類を複数配置できる**（候補積上型とユーザータグ・2026-10-01）。1 個目は従来 ID（`SearchModule.Category.Input`）、
  2 個目以降は種類名に連番が付く（`SearchModule.Category-2.Input`、Name「カテゴリ（2つ目）で絞り込む」）。連番は上から順で並べ替えると振り直される。
  `SearchModule.Category.*` の `*` マッチでは 2 個目が漏れる（`SearchModule.Category-*.*` も併用）。`SearchModule.Avatar*` は `AvatarUnconfirmed` も一致する。
  条件メニュー「…」（`SearchModule.<種類>.Menu`）はホバーまたはフォーカスまで透明だが、UIA ツリー上は存在し Invoke で開ける。
  「除く」は `.Menu.Exclude`（トグル）、除外中のみヘッダに除外バッジ `.Excluded`（クリックで解除）が表示される
- 検索に前回のフィルタ条件が残っていると `id:` 検索で商品が見つからない（例：「壊れたzip：ある」）。`Open-ChmonosItem` は自動でフィルタをクリアして再検索し、戻り値にその旨を記載する

## 実入力（mouse_event）

UI Automation で操作できない箇所（`SuggestBox` の候補確定・ホバー・スプリッタドラッグ・右クリックメニュー表示）のみ使用。
カード・星・行・チップ・メニュー項目は UIA 操作できるため実入力不要（2026-09-30 確認済み）。

- **実行前に必ずユーザへ通知する。**`-UserWasTold` はそのガード引数であり、未指定では実行されない
- **他インスタンス起動中は `Lock-ChmonosScreen` で画面ロックを取得してから実行する**（未取得だと送出せず停止する）
- 座標は必ず `Get-ChmonosCenter` から取得する。アプリ非前面・ウィンドウ外座標・別ウィンドウ被覆時は送出せず停止する
  （UIA で要素未検出→空矩形→画面左上のデスクトップを誤クリック・ドラッグした事故あり・2026-09-14）
- **折りたたまれた非表示チップにも BoundingRectangle が返る。**検索フィルタのチップが「選んだ値をほか n 件表示」で畳まれていると、隠れたチップも UIA に存在し座標を返す（`IsEnabled` が False）。
  その座標を右クリックすると手前の別チップに当たり誤操作になる（2026-11-25：共通素体チップのつもりが先頭アバターを開きバグと誤認）。座標クリック前に `IsEnabled` を確認し、畳まれていれば「ほか n 件表示」で展開する
- ホバー見た目・ドラッグは実入力でも完全に検証しきれないことが多い。その場合は「実マウスでの確認が必要」と正直に報告する
- ウィンドウ最大化時の BoundingRectangle は `(-8, -8)` から始まる
- ポップアップ・メニュー・ツールチップは別ウィンドウで描画されるため PrintWindow では写らない。デスクトップ画面キャプチャ（`CopyFromScreen`）を使う
- Alt キー単体送信は禁止（`keybd_event` で前面化しようとする小細工等）。キー解放時にウィンドウのシステムメニューが開き、以降のキー入力が吸われる。前面化は `[ChmonosWin]::Bring` を使う
- ダイアログ表示中にメインウィンドウを前面化すると、ダイアログが背面に隠れて押せなくなる（`Invoke-ChmonosRealClick` はダイアログ側を前面化する）

## 起動直後・一瞬だけ表示される要素

- `Save-ChmonosShotAround` はビューポート外の要素を撮影できない（拒否される）。先に `Set-ChmonosScrollPercent` でスクロールする
- `Save-ChmonosShot`（PrintWindow）は現在フレームを再描画して撮るため、**起動直後の白いウィンドウは写らない。**
  実画面の過渡状態を撮るには `Measure-ChmonosLaunch`・`Measure-ChmonosFrames`（画面直接キャプチャ。ウィンドウが可視である必要あり）を使う
- 統計値は全フレームから算出し、画像はピクセル変化があったフレームのみ `%TEMP%\chmonos-shots\<名前>\` に保存する（全フレーム保存すると数百 MB になる）
- 変更前後の比較は `-Exe` でビルドを切り替え交互に計測する（`perf-measure` スキル準拠）

## Unity 連携

Unity を実際に動かす検証（改変画面の「Unity ▾」・「Unityで選択」）は、ユーザが「試して」と明示したときのみ（2026-09-15）。
Unity が前面に出てフォーカスを奪うため、ユーザが見ていられるタイミングで実施する。他エージェントとは並列実行しない。

`scripts/unity-kit.ps1`（`ui-kit` 読み込み後にドットソース）：
`Get-UnityEditors` / `Get-UnityWindows [-Title]` / `Wait-UnityImportWindow` / `Save-UnityShot -Window $w -Name x`（背面でも撮影可）/
`Close-UnityImport -Button Import|Cancel|OK -UserWasTold`（閉じたことを確認してリトライ。Unity は 1 回目のクリックがウィンドウアクティブ化に消費される）。

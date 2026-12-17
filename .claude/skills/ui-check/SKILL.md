---
name: ui-check
description: Chmonos の UI を検証する（サンドボックスで起動し、UI Automation で操作し、PrintWindow でスクリーンショットを撮って確認し、本番データが変更されていないことを検証する）。画面・レイアウト・文言を修正したあと、ユーザから「確かめて」「起動して」「〇〇のデータで見れますか」と依頼されたとき、UI 不具合を調査するときに使う。
---

# UI 検証

**UI Automation は「要素が存在するか」しか返さない。「どこに描画されているか」は分からない。**レイアウト崩れを見落とさないよう、**必ずスクリーンショット画像で確認する**。

## ヘッドレス描画ツール（見た目のみの検証はまず ViewShot を使う）

`tools/ViewShot` はアプリを起動せず、画面やコントロールをフィクスチャデータで構築して PNG にレンダリングする。ウィンドウを出さないため画面を占有せず、並列実行できる。
アプリ本体と同一の XAML・リソースディクショナリ・ViewModel で描画する（保存先は実行ごとの一時フォルダ、外部通信は無効。本番データにも BOOTH にも触れない）。

| 検証したい内容 | 使うツール |
|---|---|
| 配置・折り返し・配色・バッジ・文言の収まり・ライト/ダークテーマ・幅や拡大率の変化 | **ViewShot**（1 シーン 2〜4 秒。18 シーン×明暗で約 15 秒） |
| 見た目を変えない変更（AutomationId 追加・リファクタリング）でリグレッションが無いこと | **ViewShot の `diff`**（変更前後を描画してピクセル比較） |
| クリック時の挙動・画面遷移・入力・パフォーマンス・実データでの表示 | アプリを起動（下の「基本フロー」） |

```powershell
dotnet run --project tools/ViewShot -- list                                   # シーン一覧
dotnet run --project tools/ViewShot -- shot resolve-broken-zip --theme both    # 1 シーンをライト/ダーク両方で撮影
dotnet run --project tools/ViewShot -- shot item-files-states --width 1280,1440,1600   # 幅を変えて撮影
dotnet run --project tools/ViewShot -- shot search-cards --scale 1,1.5 --zoom 125      # Windows DPI スケールと設定の「表示の大きさ」
dotnet run --project tools/ViewShot -- shot --all --theme both --out $env:TEMP\chmonos-shots\before   # 全シーン
dotnet run --project tools/ViewShot -- diff $env:TEMP\chmonos-shots\before $env:TEMP\chmonos-shots\after --out $env:TEMP\chmonos-shots\diff
```

- **全シーンを一覧確認・共有する**：`dotnet run --project tools/ViewShot -- catalog [--out <空フォルダ>] [--only プレフィックス,…]`。
  全シーンをライト/ダーク（一部は幅 900 も）でレンダリングし、画面別フォルダ・`index.html`（サムネイル・クリック原寸・テーマ切替・名前フィルタ）・`summary.txt` を生成して zip 化する。
  失敗しても中断せずインデックスに記録し、最後に枚数・所要時間内訳・失敗数・zip サイズを出力する（2026-10-05 時点：329 シーン・718 枚・12 並列で約 3 分・zip 約 89MB）。画面・状態とシーンの対応は `docs/dev/ui-shots.md`
- **実運用に近い全体確認（リリース前など）**：`dotnet run --project tools/ViewShot -- tour`。ウィンドウサイズ 5 種×明暗×データ量（空・24 件・277 件）×スクロール位置でウィンドウ全体を撮影し、
  画面ごとに横並びのインデックスを生成する（サンドボックス `showcase`・`tour-dense` が必要。[sandboxes.md](sandboxes.md)）。シーンと軸は `docs/dev/ui-shots.md`「通しで見る」。
  ViewShot で描画できないツールチップ・メニュー・プルダウンを画面別に通し撮影するのは `scripts/popups-tour.ps1`（実アプリ起動・マウス操作あり）
- **1 画面のみ修正したときは全撮り直ししない**：`catalog --changed --from <前回出力先>`。変更ファイルに関係する画面のシーンだけ再撮影し、残りは前回画像をコピーしてインデックスを再構築する。
  対象シーン確認は `--changed --dry`。前回比較は `diff <前回出力先> <今回出力先>`（画面別フォルダごと比較）
- 出力先はデフォルトで `%TEMP%\chmonos-shots\view\<シーン>-<light|dark>[-w幅][-s倍率][-z大きさ].png`。出力行のパスを `Read` で確認する
- 各シーンは対象領域でクロップ出力される（ウィンドウ全体は重い）。全体撮影は `--full`、任意範囲は `--crop x,y,幅,高さ`（DIP）
- `diff` は差分ピクセル数・差分領域・最大色差を出力し、`--out` に前・後・差分（赤）を並べた画像を出力する。完全一致なら終了コード 0。
  ViewShot は同一入力で決定論的に同一ピクセルを出力するため（2 回実行で 34 枚すべて一致）、1 ピクセルでも違えば見た目が変わっている
- **AutomationId・ControlType・有効状態の修正（見た目不変）は `peers <シーン>`**：UI Automation ツリーをテキスト出力する。変更前後で出力してテキスト diff で検証する
  （形式：「ControlType（コントロール型）「Name」 #AutomationId [パターン…]」。画面外・非表示要素にはフラグが付く。メニューやツールチップは出力されない）
- 名前に `first-frame` を含むシーンは、初回レイアウトのみで描画した 1 フレーム（非同期・遅延ロードを待たない。画像はプレースホルダのグレーのまま）。テーマ・幅の組み合わせ指定は不可
- アプリ起動中で実行ファイルがロックされてビルドできない場合は、別ディレクトリへビルドして実行する：
  `dotnet build tools/ViewShot -o <作業用フォルダ>\viewshot` → `<作業用フォルダ>\viewshot\ViewShot.exe shot …`
- 結果に「知らせの窓が出ようとした」「アプリのログに n 行」「落ち着かなかった」「見たい所が見つからなかった」が出た場合、シーンが期待状態になっていない

**シーンの追加**：`tools/ViewShot/Scenes.*.cs` に記述して登録する（書き方は `Scenes.cs` 冒頭）。フィクスチャデータ（`Fake`）を保存先に書き込み、
`context.StartAsync()` で ViewModel を構築して対象画面へ遷移し、ViewModel プロパティで状態を作る。外部から作れない状態（取り込み結果・一時展開の進捗など）は
`Backdoor.cs` に注入メソッドを追加する。修正対象画面にシーンが無い場合は、修正前にシーンを追加しておく（次回以降の修正でも再利用できる）。
`SuggestBox` にフォーカスが残ったまま候補ポップアップが開いていると、撮影完了後にプロセスが終了しない（ウィンドウクローズ時のマウスキャプチャ解放で WPF がハングする。2026-11-09 `search-profile`）。撮影前に `Keyboard.ClearFocus()` で閉じること。

**ViewShot で検証できない項目**（実アプリを起動して検証する）：

- インタラクション・別ウィンドウ要素：ホバー色とツールチップ・コンテキストメニューやプルダウン（別ポップアップウィンドウ）・アニメーション・不確定プログレスバー・フォーカス枠と Tab 移動・ドラッグ
- OS 描画要素：ウィンドウタイトルバーと枠・OS のファイル／フォルダ選択ダイアログ・起動直後の白いフレーム
- スクロール中の挙動（ちらつき・サムネイル遅延描画）。スクロール後の静的レイアウトはシーンでスクロール位置を指定すれば描画可能
- フォントレンダリング：ViewShot はグレースケールアンチエイリアス。実画面は ClearType のため字の太さの印象が若干異なる
- ローカル環境依存箇所：改変画面の「Unityプロジェクト」セクション（Unity Hub 一覧）・Unity／VCC／ALCOM ボタン（インストール状況に依存）。
  現在日付依存箇所（カレンダーの「今日」）は日付が変わると `diff` に出る
- メインウィンドウを祖先に辿るバインディング（`RelativeSource FindAncestor`）や `Window.GetWindow` 依存箇所（コンテンツをウィンドウから切り離して描画するため無効）。
  現状 1 箇所：ナビ折りたたみ時の項目表示（名前は幅で切れるが件数バッジが出ない）
- 画像はバックグラウンドでデコードされる。ViewShot は「描画画像が 0.4 秒変化しなくなるまで」待つため通常は完了するが、画像がグレーのままなら「落ち着かなかった」警告が出ていないか確認する

## 基本フロー（実アプリ起動）

検証時間の多くは準備や手探りに費やされていた（2026-09-30 は 1 日で 4〜5 時間）。
**scratchpad にスクリプトを書き直す前に、既存のヘルパー関数を探す。**不足があれば `scripts/` に追加する（scratchpad に置くと再利用されない）。

```powershell
. "D:\work\ClaudeCode\chmonos\.claude\skills\ui-check\scripts\ui-kit.ps1"   # 起動・検索・操作・待機・撮影・トレース・サンドボックス
. "D:\work\ClaudeCode\chmonos\.claude\skills\ui-check\scripts\ui-ops.ps1"   # 商品を開く・取り込み・結果読取・テーマ・連続撮影
Use-ChmonosStore tagcheck        # 操作対象のサンドボックスを指定（シェルは毎回新規のため都度実行）
```

1. ビルド（`dotnet build`）。確認用アプリが実行ファイルをロックしていれば先に `Stop-ChmonosApp`。
   ユーザが「画面はまだ使わないで」と言っている場合は、閉じずに別ディレクトリへビルドして `Start-ChmonosApp -Exe` で起動する
   （`dotnet build Chmonos.App -o <作業用フォルダ>\buildcheck`）。
2. `Save-ProductionBaseline`
3. サンドボックスを選ぶ（[sandboxes.md](sandboxes.md)）。書き込みを伴う検証なら先に `Backup-ChmonosSandbox -Store <サンドボックス>`。
4. `Start-ChmonosApp -Store <サンドボックス>`（本番・`D:\storage\chmonos`・`friendtest` は拒否される）
5. 操作は **AutomationId 優先**（`Invoke-ChmonosById`・`Set-ChmonosToggleById`・`Invoke-ChmonosMenuById`。画面内の ID 一覧は `Get-ChmonosIds`）。
   ID が無い要素のみ Name で操作（`Invoke-ChmonosByName`）。複合操作は `Open-ChmonosItem`・`Invoke-ChmonosImport`。待機は `Wait-*`（固定の `Start-Sleep` を並べない）。
   文言表示の確認はトレースログ（`Get-ChmonosTrace`）で行う。スクリーンショットは配置・配色・サイズ確認のみ。
6. `Save-ChmonosShot`（`-Region` または `Save-ChmonosShotAround` で対象領域のみ）→ `Read` で目視確認。同一状態を再撮影しない。
7. `Stop-ChmonosApp` → `Restore-ChmonosSandbox -Store <サンドボックス> -Done` → `Test-ProductionUntouched`。結果を報告に記載する（「本番データは変更されていない」まで）。
8. UI を修正した場合は、該当画面用のサンドボックスで再起動し、開いたまま引き渡す。画面を見て判断を仰ぐ質問の際も開いた状態で聞く。

複数枚を連続撮影する場合は、手順を 1 本のスクリプト（scratchpad の自分専用フォルダ）にまとめて 1 回で実行する。
書く前に `docs/dev/powershell.md` を確認する（サイレントに別挙動になる落とし穴対策）。

## リファレンス一覧

| 目的 | 参照先 |
|---|---|
| ヘルパー関数一覧・引数・並列可否 | [tools.md](tools.md) |
| サンドボックス選定・レシピ生成・フィクスチャファイル | [sandboxes.md](sandboxes.md) |
| UIA で見つからない／押せない・実入力・Unity 連携 | [pitfalls.md](pitfalls.md) |
| 速度・UI フリーズ・メモリ計測 | `perf-measure` スキル（`perf-kit.ps1`） |

よく使う関数：

| やりたいこと | 関数 |
|---|---|
| 現在の画面の AutomationId 一覧 | `Get-ChmonosIds`（ID・ControlType・Name・件数） |
| ID でクリック／トグルを明示状態に／テキスト取得 | `Invoke-ChmonosById -Id ItemCardFavorite -Like '商品名*'` ／ `Set-ChmonosToggleById -Id ItemFilesToggle` ／ `Get-ChmonosTextById SearchResultSummary` |
| メニュー項目をクリック | `Invoke-ChmonosMenuById -Menu ItemFileOpenMenu -MenuLike 'a.zip*' -Item ItemFileOpenMenu.Unpack` |
| 商品ページを開く | `Open-ChmonosItem -Id 90000003`（検索欄に `id:` を入力してカードを押下） |
| フォルダを取り込み完了まで待機し結果取得 | `Invoke-ChmonosImport -Path <フォルダ>`（戻り値の `Lines`・`Trace`） |
| ダイアログのボタンを押す | `Close-ChmonosDialog -Button 'いいえ' -Like '監視*'`（戻り値が「閉じた:」で始まるか確認） |
| テーマを変更して起動／元に戻す | `Set-ChmonosTheme -Store x -Theme dark` ／ `Restore-ChmonosTheme -Store x` |
| 検索フィルタ条件を追加 | `Add-ChmonosSearchCondition -Kind BrokenZip`（追加された要素は `SearchModule.BrokenZip.*`） |
| 起動直後の白いフレーム数を計測 | `Measure-ChmonosLaunch -Store x -Theme dark` |
| 大容量／多ファイル／破損 zip・読取不可フォルダ生成 | `fixtures.ps1`（`New-ChmonosFixtureZip` 等） |
| サンドボックスのバックアップ・復元 | `Backup-ChmonosSandbox` ／ `Restore-ChmonosSandbox` |
| レシピからサンドボックス生成 | `New-ChmonosSandbox -Name x -Recipe movecheck` |
| 前回起動のトレースログを読む | `Get-ChmonosTrace -Saved <サンドボックス名>`（起動のたびに履歴へ退避される） |

## 禁止事項・制約

- **本番・`D:\storage\chmonos`（ユーザ普段使いの保存先）・`friendtest` を開かない・書き換えない。**ユーザ自身が起動したアプリ（環境変数なし＝`location.json` が指す `D:\storage\chmonos`）はユーザのもの。スクリプトで終了・操作しない。
- **実入力（`mouse_event`）は実行前にユーザへ通知する。**UI Automation で操作できない箇所のみ（[pitfalls.md](pitfalls.md)）。
- **サンドボックスへの変更は復元するか報告に記載する。**`Backup-ChmonosSandbox` → `Restore-ChmonosSandbox` を使えば復元と一致検証ができる。
- **友人データサンドボックスのスクリーンショット・商品名・ID を外部送信しない・ドキュメントやコミットに書かない。**件数と傾向のみ記載する（`CLAUDE.md`「友人のデータは第三者のもの」）。
  スクリーンショットは `%TEMP%\chmonos-shots` に保存し、リポジトリに入れない。
- **Unity を実際に動かす検証は、ユーザが「試して」と明示したときのみ。**報告には「Unity 実機検証は未実施（指示があれば実施）」と記載する。
- **サンドボックス起動でも BOOTH へ通信し得る**（起動時バックグラウンド処理：期限切れ商品・残り画像）。繰り返し再起動する検証では、
  バックグラウンド取得をオフにしたサンドボックスを使う（[sandboxes.md](sandboxes.md) の「バックグラウンド取得」列。レシピ生成サンドボックスはオフ）。
  新バージョン確認も 1 日 1 回 GitHub へ通信する。設定の「APIを使う」がオンのサンドボックスでは、ローカル API が `127.0.0.1` で待ち受ける（受信のみで BOOTH へは通信しない。`docs/spec/local-api.md`）。

## 並列で検証するとき

二重起動排他は**保存先ごと**（`<保存先>\app.lock`）のため、**サンドボックスが異なれば同時に複数インスタンスを起動できる**。
スクリプト側も起動インスタンスをサンドボックスごとに管理する（`%TEMP%\chmonos-ui-check\<サンドボックス>.json`）。ルールは 4 つ：

1. **スクリプト読み込み後に `Use-ChmonosStore <自分のサンドボックス>` を実行する。**複数インスタンス起動中に未指定だと関数はエラーを返す
   （暗黙に最後のインスタンスを対象にすると、別エージェントのアプリを誤操作・終了してしまう）。1 本のみ起動中なら省略可能。
2. **同一サンドボックスを複数エージェントで共有しない。**足りなければレシピまたは `-From` で自分用サンドボックスを作成する。
3. **BOOTH への通信は全インスタンス合算で直列・1.5 秒以上空ける**（`BoothMachineGate` 未実装の古いビルドが 1 本でも混ざると違反する。スクリプトが監視しているのは本スクリプト起動分のみ）。
   - 並列起動できるのは、バックグラウンド取得オフ（`resumeFetchInBackground: false` かつ `startImportOnLaunch` 未設定）のサンドボックスのみ。`Start-ChmonosApp` がチェックして拒否する。
   - 並列実行中は BOOTH 通信を発生させる操作を行わない：Zone.Identifier や zip 内 URL 付きファイルの取り込み・商品情報再取得・
     未確定の自動検索・ショップ画像取得・「足りない情報を取得」・対応アバター検出。**これらが必要な検証は他インスタンスを閉じて単独で行う。**
   - スクリプトは本スクリプト起動分のみ把握しており、ユーザ自身が起動しているアプリの通信はカウントしていない。
   - **アプリ側のゲートは PC 全体で 1 つ**（`BoothMachineGate`・`docs/spec/background-and-network.md`）。ゲート実装済みビルド同士なら複数インスタンスでも合算で直列・1.5 秒以上が保証される（ユーザ起動アプリ・評価ツールも同じゲート）。ただしスクリプト側の上記制限は現状維持。
     **制限緩和は親エージェント側が判断する。**緩和時の確認点：
     - 起動する全インスタンスがゲート実装済みビルドか（2026-09-30 以前の別フォルダ exe が混ざると違反する）。
     - 通信総量は減らない。バックグラウンド取得オンのサンドボックスを複数起動すると、その数だけ⑦（期限再取得）が BOOTH へ飛ぶ。間隔は守られるが総量が増える。
     - 2 本が同時通信すると 1 本あたりの所要時間は倍になる（交互実行）。取り込み速度・「残り時間」の検証は従来どおり単独で行う。
   - **一時展開ディレクトリは保存先ごとに分離されている。**あるサンドボックスのアプリを起動・終了しても、別サンドボックスの「一時的に展開して開く」の展開物は削除されない。
4. **実入力と画面直接キャプチャは排他（1 エージェントずつ）。**マウス・前面ウィンドウ・デスクトップ画面は PC 全体で共有リソース。
   他インスタンス起動中は、`Lock-ChmonosScreen`（デフォルト 10 分）で画面ロックを取得したエージェントのみ使用可能。完了後は `Unlock-ChmonosScreen`。

| 並列実行可（UI Automation・ウィンドウメッセージ・PrintWindow） | 並列実行不可（画面ロック取得が必要） |
|---|---|
| 要素検索・操作（`Invoke-ChmonosById`・`Invoke-ChmonosMenuById`・`Invoke-ChmonosByName`・`ByText`・`Invoke-ChmonosElement`・`Set-ChmonosText`・`Step-ChmonosScroll`） | `Invoke-ChmonosRealClick`・`Invoke-ChmonosClick` |
| 待機（`Wait-*`）・ダイアログ操作（`Get-ChmonosDialog`・`Close-ChmonosDialog`） | `Invoke-ChmonosMenuItem`（クリック側。`-Expand` は可）・`Close-ChmonosDialog -RealClick`・`Select-ChmonosSuggestion` |
| スクリーンショット（`Save-ChmonosShot`・`Save-ChmonosShotAround`）・トレースログ | `Show-ChmonosFront`・キー送信（`SendKeys`） |
| `ui-ops.ps1` の操作（商品を開く・取り込み・テーマ・条件・フォルダ選択ダイアログ） | `Measure-ChmonosLaunch`・`Measure-ChmonosFrames`（画面直接キャプチャ） |
| フィクスチャ生成・サンドボックスのバックアップ／復元（自分のサンドボックス） | デスクトップ全体キャプチャ（ポップアップ・ツールチップ）・Unity 実機検証 |

並列実行可能な関数でも、**メニューとポップアップ**は他アプリが前面に出ると閉じる。開けなかった場合はリトライする。
ホバー・キーボードフォーカス・ドラッグの視覚確認は並列検証できない。**速度・メモリ計測も他アプリ稼働中はぶれる**ため単独実行する。

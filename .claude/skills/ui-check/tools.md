# UI 検証ヘルパー関数一覧

配置場所は `.claude/skills/ui-check/scripts/`。PowerShell 呼び出しごとに新規シェルになるため、毎回ドットソースで読み込む。
**並列**列：○＝他エージェントと並列実行可／×＝画面リソース（マウス・前面・画面キャプチャ）を使うため `Lock-ChmonosScreen` 取得後に実行。

| ファイル | 用途 | 読み込み順 |
|---|---|---|
| `ui-kit.ps1` | 起動・検索・操作・待機・撮影・トレースログ・サンドボックス・本番比較 | 最初 |
| `ui-ops.ps1` | 頻出操作（商品を開く・取り込み・テーマ・検索条件）・連続撮影 | `ui-kit` の後 |
| `fixtures.ps1` | テストフィクスチャファイル生成（アプリ非依存・単独読込可） | 任意 |
| `sandbox-recipes.ps1` | サンドボックスレシピ（`New-ChmonosSandbox -Recipe` が内部読込。直接読まない） | — |
| `exception-fixtures.ps1` | 既存サンドボックスに例外状態フィクスチャ（未接続ドライブ・ドライブ文字リマップ・見つからない・破損 zip・外した・旧版・確認不可・非公開・販売終了・未特定グループ等）を追加する。`Add-ChmonosExceptionFixtures -Store <サンドボックス> [-Set <セット>] [-OfflineLetter Q -TableLetter R -SerialLetter S]`（実体は `tools/SandboxGen/ExceptionFixtures.cs`。アプリ終了後に実行） | 直接呼び出し |
| `ui-popups.ps1` | ViewShot で描画できない要素を撮影（ウィンドウサイズ・ツールチップ・メニュー・プルダウン・ホバー色）。デスクトップ画面からクロップ | `ui-kit` の後 |
| `popups-tour.ps1` | 画面別にツールチップ・メニュー・プルダウン・ダイアログを通し撮影し、一覧 HTML を生成（呼び出し方はスクリプト冒頭参照。マウス移動あり） | 直接呼び出し |
| `unity-kit.ps1` | Unity ウィンドウ操作（[pitfalls.md](pitfalls.md)） | `ui-kit` の後 |
| `../perf-measure/scripts/perf-kit.ps1` | UI フリーズ・メモリ・画像差分比較（`perf-measure` スキル） | `ui-kit` の後 |

## 起動とターゲット指定（ui-kit）

| 関数 | 用途 | 並列 |
|---|---|---|
| `Start-ChmonosApp -Store x [-Exe <別ビルド>] [-AllowNew] [-NoTrace] [-IsolateTemp] [-SettleSeconds 6]` | `CHMONOS_HOME` を設定して起動。短い名前は `%LOCALAPPDATA%\Chmonos-sandboxes\<名前>`。**本番と `friendtest` は拒否。**同一サンドボックスが起動中なら拒否。他インスタンス起動中はバックグラウンド取得オフのサンドボックスのみ許可 | ○ |
| `Use-ChmonosStore x` | このシェルの操作対象サンドボックスを指定（並列時は読み込み直後に毎回実行） | ○ |
| `Stop-ChmonosApp [-Store x]` | 本スクリプトで起動したアプリを終了。複数起動中で対象未指定なら終了せずメッセージを返す | ○ |
| `Get-ChmonosApp [-Store]` / `Get-ChmonosRoot [-Store]` | プロセス取得／メインウィンドウの UIA 要素取得 | ○ |
| `Get-ChmonosRunning` | 本スクリプトで起動し稼働中のアプリ一覧 | ○ |
| `Get-ChmonosAppTemp [-Store]` | アプリの一時フォルダ（一時展開先 `Chmonos\unpacked` の親）。並列起動時はサンドボックスごとに分離 | ○ |
| `Lock-ChmonosScreen [-Store] [-Minutes 10]` / `Unlock-ChmonosScreen` | 画面リソース（実入力・画面キャプチャ）のロック取得／解放 | ○ |
| `Start-ChmonosSecond [-Store]`（ui-ops） | 同一サンドボックスで 2 インスタンス目を起動し、「既に起動しています」ダイアログを返す | ○ |

ターゲット解決順：`-Store` → `Use-ChmonosStore`（同シェルで `Start-ChmonosApp` したサンドボックス）→ 環境変数 `CHMONOS_UI_STORE` → 起動中が 1 本のみならそれ。

## AutomationId による検索・操作（ui-kit。優先使用）

操作可能なコントロールには AutomationId が付与されている（一覧は `docs/spec/ui-input.md`「読み上げの名前」。画面確認は `Get-ChmonosIds`）。
Name（表示文言）やインデックスに依存すると文言変更で壊れるため、ID がある要素は ID で操作する。
行ごとに繰り返す要素は同一 ID が並ぶため、`-Name`／`-Like`（行の名前）または `-Index` で絞り込む。

| 関数 | 用途 | 並列 |
|---|---|---|
| `Get-ChmonosIds [-Like 'Import*']` | 現在画面の AutomationId 一覧（ID・ControlType・件数・有効状態・Name） | ○ |
| `Get-ChmonosById -Id x [-Name/-Like] [-Scope $el]` | ID で検索（`*` ワイルドカード可。メニュー内・別ウィンドウも対象） | ○ |
| `Wait-ChmonosById -Id x` / `Get-ChmonosTextById x` | 出現まで待機／Name（表示テキスト）取得 | ○ |
| `Invoke-ChmonosById -Id x [-Like '商品名*'] [-Index n]` | ID で検索して操作。戻り値は「押した:」「無い:」「押せない:」 | ○ |
| `Set-ChmonosToggleById -Id x [-Off]` | トグル／チェックを指定状態にする（単なる Invoke だと反転してしまう要素向け。Expander 本体は ExpandCollapsePattern で開閉） | ○ |
| `Set-ChmonosValueById -Id x -Value v` | テキスト欄に値を入力（`SuggestBox` は内部の入力欄へ設定。**候補確定は `Select-ChmonosSuggestion`**） | ○ |
| `Invoke-ChmonosMenuById -Menu x -Item y [-MenuLike] [-ItemLike] [-OpenOnly]` | メニューを開き項目をクリック（「＋ 条件を追加」の 2 階層・行の［開く ▾］等） | ○ |
| `Get-ChmonosWindows` | アプリの全ウィンドウ取得（メインウィンドウ・メニュー・オーナー無しダイアログ） | ○ |

## 汎用検索・操作・待機（ui-kit。ID が無い要素向け）

| 関数 | 用途 | 並列 |
|---|---|---|
| `Get-ChmonosElements -Type DataItem [-Name/-Like] [-Scope $el] [-Store]` | 要素検索 | ○ |
| `Get-ChmonosTexts [-Like '*件*']` | 表示中のテキスト一覧取得 | ○ |
| `Invoke-ChmonosByName -Name '改変' [-Type Button] [-Index n] [-WaitSeconds 2]` | Name で検索して操作（Invoke・SelectionItem・Toggle・ExpandCollapse のいずれか対応パターンを実行） | ○ |
| `Invoke-ChmonosByText -Text '…'` | テキスト要素の親を辿って操作（見出し・カード） | ○ |
| `Invoke-ChmonosElement $el` | 要素を対応パターンで操作 | ○ |
| `Set-ChmonosText -Like '*から探す' -Value '…'` | 入力欄にテキスト設定 | ○ |
| `Step-ChmonosScroll [-Times n] [-Index i] [-Up]` / `Set-ChmonosScrollPercent -Percent 100`（ui-ops） | リストをスクロール（`-Index` 省略時は最大の縦スクロール可能要素）／メイン領域を割合指定でスクロール | ○ |
| `Wait-ChmonosText -Like` / `Wait-ChmonosElement -Type -Name` / `Wait-ChmonosDialog [-Like]` / `Wait-ChmonosCondition -Until {…}` | 条件成立まで待機（成立即返却。タイムアウト時は `$null`） | ○ |
| `Get-ChmonosDialog [-Like]` / `Get-ChmonosDialogText $dialog` | ダイアログ要素と本文テキスト取得 | ○ |
| `Close-ChmonosDialog -Button 'OK' [-Like '題']` | ダイアログボタンを UIA Invoke で押下して閉じる。戻り値は「閉じた:…」または「閉じられない:…」（Enter 送信はしない） | ○ |
| `Get-ChmonosMenuItem` / `Invoke-ChmonosMenuItem -Like '…' -Expand` | メニュー項目検索／サブメニュー展開 | ○ |

## スクリーンショット撮影（ui-kit）

| 関数 | 用途 | 並列 |
|---|---|---|
| `Save-ChmonosShot -Name x [-Region x,y,w,h] [-Element $window] [-Store]` | PrintWindow で撮影し `%TEMP%\chmonos-shots\x.png` へ保存（背面でも撮影可）。`-Name '担当\x'` でサブフォルダ保存 | ○ |
| `Save-ChmonosShotAround -Element $el -Name x [-Pad 20] [-Width] [-Height]` | 要素周辺のみクロップ撮影（ビューポート外の要素は拒否。事前にスクロールする） | ○ |
| `Measure-ChmonosLaunch -Store x [-IntervalMs 35] [-Frames 170] [-Theme dark] [-Exe] [-Close]`（ui-ops） | 起動直後を連続キャプチャし、白フレーム数・描画完了時間を返す | × |
| `Measure-ChmonosFrames -Action {…} [-Seconds 5]`（ui-ops） | 起動中アプリの操作区間を連続キャプチャ | × |
| `Get-ChmonosFrameSummary`（ui-ops） | 連続フレームから統計値を算出（上記 2 関数が内部使用） | ○ |

## トレースログ（ui-kit）

| 関数 | 用途 | 並列 |
|---|---|---|
| `Get-ChmonosTrace [-Kind 知らせ] [-Like] [-Last 40] [-Saved <名前かパス>] [-Store]` | トレースログ取得（`-Saved` は退避済みログ）。アプリ終了後は指定サンドボックス（未指定なら最新）のログを読む。複数起動中で対象未指定なら読まない。**デフォルトは末尾 40 行のみ**のため、「実行前の行数以降」を差分取得するスクリプトでは `-Last 5000` 等を指定する（40 行超で新行が見えなくなった事例あり・2026-11-13） | ○ |
| `Wait-ChmonosTrace -Like '…' [-Kind]` | トレースログに該当行が出るまで待機 | ○ |
| `Save-ChmonosTrace [-Name round1]` / `Get-ChmonosTraceHistory` | 現在のトレースログを名前付き保存／保存履歴一覧 | ○ |

## 頻出複合操作（ui-ops）

| 関数 | 用途 | 依存 ID・Name |
|---|---|---|
| `Show-ChmonosScreen -Nav '取り込み' [-WaitText]` | ナビで画面遷移し指定テキスト出現まで待機。ダイアログが開いたままなら中断 | ナビボタンの Name |
| `Open-ChmonosItem -Id <ID>` / `-Name <表示名>` `[-KeepFilters]` | 検索欄に `id:<ID>` を入力し、結果カード（行）を押して商品ページを開き収束まで待機。フィルタで隠れている場合はフィルタをクリアして再検索。**検索履歴に 1 件追加される** | `QueryBox`・`ItemCard`・`ItemEdit`・`SearchClearFilters` |
| `Get-ChmonosItemName -Id` / `Get-ChmonosItemCards` | サンドボックスの item から表示名取得／検索結果カード一覧取得 | `ItemCard` |
| `Set-ChmonosTheme -Store x -Theme dark`（light・dark・system） / `Restore-ChmonosTheme -Store x` | サンドボックス設定のテーマを書き換え／復元（**アプリ終了中に実行**） | 設定の `colorTheme` |
| `Add-ChmonosSearchCondition -Kind BrokenZip`（`-Like '*ファイルの場所*'` 可） | 検索の「＋ 条件を追加」からフィルタモジュールを追加。要素 ID は `SearchModule.<種類>.<部品>`。同一種類を複数配置可能な条件（候補積上・ユーザータグ）は 2 個目以降 `SearchModule.<種類>-2.<部品>`（上から連番。追加後の件数変化を待機）。ヘッダ「…」は `SearchModule.<種類>.Menu`、メニュー項目は `.Menu.Exclude`・`.Menu.Collapse`・`.Menu.MoveUp`・`.Menu.MoveDown`・`.Menu.Remove`、除外バッジは `.Excluded`。パネル「…」は `SearchFilterMenu`（項目 `SearchFilterMenu.GroupKinds`） | `SearchAddModule`・`SearchAddModule.<種類>` |
| `Select-ChmonosFolder -Path` | OS のフォルダ選択ダイアログにパスを入力して確定 | ウィンドウクラス `#32770` |
| `Select-ChmonosSaveFile -Path <フルパス>` | OS のファイル保存ダイアログ（バックアップ書き出し等）にフルパスを入力して「保存」押下。既存ファイルがあると拒否（上書き確認回避）。なおバックアップ書き出しでは保存後に「画像も入れる／画像は入れない」ダイアログが出るため `Close-ChmonosDialog -Button '画像も入れる' -Like 'バックアップ*'` で応答する | ウィンドウクラス `#32770`・ファイル名 Edit の ID `1001` |
| `Add-ChmonosImportFolder -Path [-Watch]` / `Clear-ChmonosImportTargets` | 取り込み対象フォルダを追加（監視確認ダイアログに はい／いいえ応答）／対象全解除 | `ImportChooseFolder`・タイトル「監視…」・`ImportFolderRemove` |
| `Start-ChmonosImport [-TimeoutSeconds 600] [-During {…}]` | 「開始」を押下し完了まで待機。戻り値は `Done`・`Seconds`・`Trace`・`Messages`・`Summary`・`Buttons`・`Lines` | `ImportStart`・`ImportProgressCancel`・トレースの `ScanFolders` |
| `Invoke-ChmonosImport -Path a,b [-Watch]` | 上記を一括実行（画面遷移 → 対象全解除 → 追加 → 取り込み → 結果取得） | — |
| `Get-ChmonosImportResult` | 取り込み結果を ID で取得：`Messages`（ID → 文言。読取不可は `ImportUnreadableLine`、オンラインのみは `ImportOnlineOnlyLine`、破損 zip は未特定が `ImportBrokenZipLine`・商品が `ImportBrokenZipOnItemsLine`）・`Summary`（`ImportSummary.<名前>` → 件数。**今回実行分**。折りたたんだ「詳細」は展開してから読む）・`Buttons`（表示中ボタン ID） | `Import*` |
| `Get-ChmonosOpenDialogNote` | ダイアログが開いたままならタイトルとボタン一覧を返す（無ければ `$null`） | — |

いずれも実入力を使わないため並列実行可能。

## 実入力（ui-kit。実行前にユーザへ通知・並列 ×）

| 関数 | 用途 |
|---|---|
| `Get-ChmonosCenter $el` | 要素の中心スクリーン座標を取得。画面外や空矩形なら例外を送出 |
| `Invoke-ChmonosRealClick -X -Y -UserWasTold [-Right]` | 実マウスクリック |
| `Invoke-ChmonosClick -Name/-Like [-Type Button] [-Element $el] [-Right] -UserWasTold` | Name で検索し中心を実クリック |
| `Invoke-ChmonosMenuItem -Like 'Unityへ送る*' -UserWasTold` | メニュー項目を実クリック（ID 付き項目は `Invoke-ChmonosMenuById` を使う） |
| `Select-ChmonosSuggestion -Id SearchModule.Category.Input -Text '3D' [-Pick '3D衣装'] -UserWasTold`（ui-ops） | `SuggestBox` にテキスト入力し候補を実クリックで確定（候補行は UIA では確定不可） |
| `Show-ChmonosFront` | ウィンドウを前面に出す |

## ポップアップ・ホバー撮影（ui-popups。並列 ×・マウス移動ありは事前通知必須）

| 関数 | 用途 | 並列 |
|---|---|---|
| `Set-ChmonosWindowSize -Width w -Height h` | メインウィンドウ外寸を設定（最大化解除）。ViewShot の `--size` はクライアント領域のため、同等表示には高さへタイトルバー分を加算する | ○ |
| `Save-ChmonosScreenArea -Name x [-Margin 40]` | デスクトップ画面からウィンドウ領域をクロップ撮影（ツールチップ・メニューも写る）。アプリが前面でない場合は撮影しない | × |
| `Show-ChmonosHover -Element $el -UserWasTold [-WaitMs 1200]` | 要素上にマウスカーソルを移動して待機（ツールチップ・ホバー色確認）。前面に別ウィンドウがあれば移動しない | × |
| `Clear-ChmonosHover` | マウスカーソルをウィンドウ外へ退避 | × |
| `Open-ChmonosDropDown -Element $el [-Close]` | コンボボックス／プルダウンを UIA で開閉（前面化あり） | × |

## テストフィクスチャファイル生成（fixtures）

配置先は `%LOCALAPPDATA%\Chmonos-fixtures\<セット名>`（リポジトリ外）。ファイル名はダミー（`sample-…`）、中身はシード付き乱数（同一引数で再現可能）。

| 関数 | 生成物 |
|---|---|
| `New-ChmonosFixtureZip -Set s -Name a.zip -SizeMB 300 [-Parts 3]` | 非圧縮性データの zip。全体または単一エントリが 4096 MB 超で Zip64（`-SizeMB 4200` で 22 秒） |
| `New-ChmonosFixtureZip -Set s -Name b.zip -Count 5000` | 小ファイル n 個入り zip。65,536 個以上で Zip64（7 万個で 1.2 秒・39 MB） |
| `New-ChmonosFixtureBrokenZip -Set s -Kind Truncated [-SizeMB 5] [-KeepRatio 0.6]`（`-Kind Garbage` 可） | 途中切断 zip／破損データ zip |
| `New-ChmonosFixtureFolder -Set s -Name loose -Count 20000 [-PerFolder 100] [-Bytes 256]` | 小ファイル n 個を配置したフォルダ |
| `New-ChmonosFixtureUnityPackage -Set s [-Assets 50] [-SizeMB 5] [-InZip]` | ダミー unitypackage（`-InZip` で zip 内包） |
| `Set-ChmonosFixtureZone -Path f -ReferrerUrl u [-HostUrl u]` / `Get-ChmonosFixtureZone` | Zone.Identifier（ダウンロード元情報）の付与／読み取り。**付与すると取り込み時に BOOTH へ通信し得る** |
| `Deny-ChmonosFixtureRead -Path p` / `Restore-ChmonosFixtureRead -Path p` | 読み取り権限の拒否／復元（ファイル・フォルダ両対応） |
| `Remove-ChmonosFixtures -Set s` / `Get-ChmonosFixtures` | セット削除（拒否権限を自動復元後）／配置済みセット一覧 |

ファイル名に `次使う\a.zip` のようにサブフォルダを含められる。権限変更・削除はフィクスチャルート配下のみ許可（外部パスは拒否）。
URL にはダミー ID を使用する（`https://booth.pm/ja/items/1234567`）。実在する商品 ID は使わない。

## サンドボックス管理（ui-kit）

| 関数 | 用途 |
|---|---|
| `New-ChmonosSandbox -From ui -Name x` | 既存保存先を複製（`-From prod` は本番を読み取りのみでコピー） |
| `New-ChmonosSandbox -Name x -Recipe movecheck [-Items n] [-Full]` / `Get-ChmonosRecipes` | レシピからダミーデータのサンドボックスを生成／レシピ一覧（[sandboxes.md](sandboxes.md)） |
| `Backup-ChmonosSandbox -Store x [-Name before] [-Force]` | 丸ごとバックアップ（`%LOCALAPPDATA%\Chmonos-sandbox-backups`）。同名既存時は拒否 |
| `Restore-ChmonosSandbox -Store x [-Name before] [-Done]` | バックアップへ復元し一致検証。`-Done` でバックアップも削除 |
| `Compare-ChmonosSandbox -Store x [-Quick] [-ShowPaths]` | サンドボックスとバックアップを比較（デフォルトは内容比較、`-Quick` はサイズと更新日時）。差分は件数とトップフォルダ単位で出力（**ファイルパスは `-ShowPaths` 指定時のみ**） |
| `Get-ChmonosSandboxBackups` | 保存済みバックアップ一覧 |

バックアップ・復元は対象サンドボックスでアプリが起動していないときのみ実行可能（起動中なら拒否）。

## 本番データの非改変検証（ui-kit）

`Save-ProductionBaseline`（検証前）→ `Test-ProductionUntouched`（検証後）。本番の `settings.json` 更新日時・`items/*.json` 件数・`location.json` を照合する。

---
name: perf-measure
description: Chmonos の UI 応答速度・UI フリーズ（ストール）・メモリ使用量を計測し、変更前後を比較する。「重い」「カクつく」「メモリ」の指摘時や、一覧・サムネイル・読み込み処理を変更したとき、改善効果を実測値で示すときに使う。
---

# パフォーマンスとメモリの計測

このプロジェクトは実測値で判断する。仮説（「画像キャッシュを増やせば軽くなる」等）は計測すると外れることが多い
（UI フリーズの原因は画像ではなくカード生成数だった。U12）。
速度に限らず、仕様判断はすべて数値ベースで行う（「取得の 76% が画像」→ 画像取得オフ設定、「365 日間隔だと 1 ヶ月の再公開を 92% 取り逃す」→ 30 日）。
外部リソース（辞書・API）も実データで検証し、数値で採否を決める（検証コードは `experiments/`）。
計測方法の誤りで外れた事例もある（「英語経路は 8 件中 0 件」→ トークン分割せずに引けば 1 位だった）。

## ベンチマーク環境

- サンドボックスは `stress-realcat`（2,000 件・カテゴリ 5 種類）。起動は `ui-check` スキルの `Start-ChmonosApp -Store stress-realcat`
- 分布が不自然なデータで測らない。本来のボトルネック以外が遅く見える
  （カテゴリ名が 2,000 種類あるデータでは、カテゴリ選択肢の構築だけで起動が約 5.5 秒遅延した。実運用は多くても数十種類）

## 計測ツール

`scripts/perf-kit.ps1`（`ui-check` の `ui-kit.ps1` を読み込んだ後にドットソースする）。不足しているヘルパーは scratchpad ではなくここに追加する。

```powershell
. "D:\work\ClaudeCode\chmonos\.claude\skills\ui-check\scripts\ui-kit.ps1"
. "D:\work\ClaudeCode\chmonos\.claude\skills\perf-measure\scripts\perf-kit.ps1"
```

| 関数 | 用途 |
|---|---|
| `Measure-ChmonosStep -Label x -Action {…} [-QuietMs 1500]` | 単一操作を計測（1 回の呼び出し内）。収束時間・UI フリーズ回数/合計/最長・メモリピーク/収束後 |
| `Measure-ChmonosSearchScroll [-Steps 40] [-IntervalMs 300] [-KeepFilters]` | 検索の一覧のスクロールを計測。既定で `Reset-ChmonosSearch`（検索欄と左の条件を空にし件数を返す）を先に呼び、0 件なら止まる。`trace-nav.ps1` も既定で条件を空にする |
| `Start-ChmonosProbe -Run r1` → `Add-ChmonosProbeMark -Run r1 -Label a` → `Stop-ChmonosProbe -Run r1` | 複数ステップにまたがる長時間計測（別プロセスで監視）。取り込み中や画面周回など |
| `Get-ChmonosProbeSummary -Run r1 [-From a] [-To b]` / `Get-ChmonosProbeStalls -Run r1 [-MinMs 200]` | マーク区間のフリーズ・メモリ集計／長時間フリーズの一覧 |
| `Get-ChmonosProbeConnections -Run r1` | 監視中の外部通信先（BOOTH への通信有無を確認） |
| `Get-ChmonosMem` / `Wait-ChmonosResponsive` | 現在のメモリ取得／UI スレッドが応答するまで待機（フリーズ中に撮影しない） |
| `Compare-ChmonosShots -A a -B b [-Region]` / `Show-ChmonosDiff a b` | 2 枚の画像をピクセル比較／差分がアンチエイリアスの揺れかレイアウトずれかを判別 |
| `Find-ChmonosOne -Name` / `Invoke-ChmonosEl $el` | 計測前に要素を取得し、計測区間では操作のみ実行する |

変更前後の比較は `Start-ChmonosApp -Store stress-realcat -Exe <対象ビルドのexe>` で切り替える。
**他インスタンス（別エージェントの確認用アプリ）が動いていると結果がぶれるため、計測は単独実行時のみ行う**（`Get-ChmonosRunning` で確認）。

### 関数単位のプロファイリング（dotnet-trace）

仮説で複数ビルドを作って切り分ける前に、まずプロファイルを取る（2026-11-07 は仮説ビルド 4 本が外れた後、トレース 1 回で原因特定できた）。

| ツール | 用途 |
|---|---|
| `trace-open.ps1 -Exe <exe> -Store <サンドボックス> -Id <商品> -Other <別商品> -Out <出力先\名前> [-Edit]` | 商品ページ（`-Edit` で編集画面）を 3 回開く間をプロファイルし、`<名前>.speedscope.json` を生成 |
| `trace-nav.ps1 -Store <サンドボックス> -Screens Stats,Avatars,… -Out <出力先\名前>` | 起動中のアプリで検索と各画面を往復する間をプロファイル。切替時刻も出力 |
| `node speedscope-top.mjs <json> [件数] [関数名正規表現]` | UI スレッドの関数別 Inclusive Time。`SPANS=20` で長いスパン一覧（開始・長さ）、`LONG=100` で閾値以上のスパンのみ、`WINDOW=開始-終了` で時刻範囲を絞る |
| `node speedscope-children.mjs <json> <関数名正規表現> [深さ] [開始-終了]` | 指定関数直下の内訳を表示 |
| `first-frame.ps1 -Exe <exe> -Label 名 -Id <商品> -Other <別商品> [-Store サンドボックス] [-Rounds 6]` | 検索カード押下から画面ピクセルが初回変化するまでを連続キャプチャで計測（First Frame 時刻。画面占有のため単独実行のみ） |

- サンプリング間隔は約 10ms（`dotnet-sampled-thread-time`、約 100Hz）。1 トレース内で同じ操作を 3 回程度繰り返してサンプル数を稼ぐ
- **UI Automation クライアントが存在すると、レイアウト更新のたびに `AutomationPeer.UpdateSubtree` が走る**（統計画面を開く 0.31 秒の大半がこれだった）。
  この PC では検証ツールを繋いでいなくても常駐ソフトが UIA クライアントになっており、1 回 55〜138ms 乗っていた（2026-11-07、実入力のみで計測）。
  **通常利用時のコストとして計上し、差し引かない。**ツール自身の影響を除外して測りたい場合は、起動後に UIA を使わず、スクリーンショットから座標を求めて実入力（`Invoke-ChmonosRealClick`）のみで操作する（事前にユーザへ通知）
- 遅延初期化（段階的レンダリング）にしても合計 CPU 時間は減らない（最終的には全要素を生成するため）。効果は `SPANS`（単一ブロックの最大長）で評価する
- **遅延初期化の First Frame はトレースから算出しない。**遅延処理の方が重いスパンになると、それを初回描画と誤認する（2026-11-08）。`first-frame.ps1` で実際の画面変化時刻を計測する

## 計測手順

1. スクロール性能は、検索画面を端から端まで一定ステップ・一定間隔でスクロールして計測する
2. UI フリーズは、スクロール中にウィンドウへ `WM_NULL`（`SendMessageTimeout`）を連続送信し、応答が 33ms（2 フレーム）を超えた回数と合計時間で測る。1 ステップ直後の 1 回チェックでは、後続の遅延処理によるフリーズを取りこぼす
3. メモリは Working Set と Private Bytes のピーク値および収束後の値を記録する
4. 変更前後のビルドは交互に計測する（前→後）。PC のバックグラウンド負荷で数値が変動するため、別日の測定値と比較しない。
   差分がばらつきの 2 倍を超えていれば 1 ラウンドで終了する（ユーザ判断 2026-09-24）。ばらつきは同一ビルド連続計測時の変動幅で、
   2026-09-24 実測ではスクロールのフリーズが 3・3・5 回、検索画面への切替が周回ごとに 1.6→1.8→2.3 秒と変動した。
   フリーズ解消やメモリ数十 MB 以上の削減などはこれに埋もれないため 1 ラウンドで十分。
   差が小さく判断が微妙な場合のみ 2 ラウンド目（前→後）を計測する
5. **Core の処理（全件ロード・検索フィルタ・辞書・取り込みスキャン）は UI 経由で計測しない。**
   Release ビルドの `Core.dll` を参照する小さなベンチマーク用プログラム（scratchpad）でサンドボックスを読み込むだけにし、実行時間とアロケーション
   （`Stopwatch`・`GC.GetTotalAllocatedBytes`・残存メモリ）を直接計測する。UI 経由ではツール側のオーバーヘッドとノイズが混入する
6. 変更前ビルドは `git worktree` または別ディレクトリへのビルド（`-o`）で並べて配置する
7. 同一プロセスで連続計測すると前回操作の残留メモリ（GC 未回収分など）が影響する。メモリのピークと収束値はシナリオごとに再起動して計測する

## 目標値

- メモリ使用量はピーク時でも 300〜400MB（サムネイルキャッシュ上限は 132MB）
- 上限の詳細・調査結果・対策履歴は `docs/research/memory-budget.md`

## 報告形式

表形式で報告する：ビルド（前/後）・ラウンド・フリーズ回数/合計/最長・メモリ（ピーク/収束後）。
差分がラウンド間のばらつき未満の場合は「有意な差は計測できなかった」と明記する。

# Chmonos の仕上げ（harness の wrap-up スキルが参照）

## ビルドとテスト

```powershell
dotnet build 2>&1 | Select-Object -Last 4          # 警告 0・エラー 0 を確認
dotnet test --nologo; if ($LASTEXITCODE) { throw "テスト失敗" }   # 10 テストプロジェクト（Core・App 3分割・Query・Api・Mcp・BoothZipInspector・BoothIdResolver・NullPriceFix）
```

- テスト出力は丸ごと表示しない。件数は `Select-String '合計:|失敗 '`、失敗時のみ `Select-String 'error|失敗|Failed'` で該当行を確認する
- 実行ファイルがロックされてビルドに失敗した場合は、確認用アプリを閉じる（`ui-check` スキルの `Stop-ChmonosApp`）
- 外部通信を行うテストをデフォルトのテストスイートに入れない（BOOTH へ実通信する検証は `experiments/`）
- 並行処理や時刻・タイマーに関わる修正をした場合は、テストを 2 回実行してフレーキーでないことを確認する

## UI を変更した場合はスクリーンショットで確認

`ui-check` スキルを使用。本番データが変更されていないことを検証するところまでが確認完了。終了後は該当画面用のサンドボックスでアプリを起動したままにする。

## 更新するドキュメント

| 変更内容 | 更新対象 |
|---|---|
| 仕様・設計 | `docs/spec/<トピック>.md`（200 行上限。超えそうならトピックを分割して `docs/README.md` の索引に追加） |
| 機能の追加・状態変更 | `docs/features.md` |
| UI フィードバックの修正 | `open.md` から削除し、`done-YYYY-MM.md` へ移動（`feedback-log` スキル） |
| 意思決定の経緯 | `docs/history/` に日付付きで追記（既存内容は書き換えない） |
| ローカル API の仕様（`docs/spec/local-api.md`） | `sdk/README.md` と `sdk/` の各言語の例（呼び方・返す形が変わる時） |

spec の行数は `(Get-Content docs\spec\x.md).Count` で確認する。

## プロジェクト固有チェック

- 友人データ（`-friendtest`・`-eval`・`-friendcheck` など）の商品名・ファイル名・商品ID が、差分・ドキュメント・コミットメッセージ・テストフィクスチャに混入していないか。
  `pwsh -NoProfile -File .claude/check-friend-ids.ps1 -Base origin/master -Head master -Messages 3`（ID 自体は出力せず、件数と箇所のみ出力）。
  そのセッションでサンドボックス画面に表示された固有名が分かっている場合は、`git diff origin/master..master | Select-String` と `git log origin/master..master --format=%B` でも検索する
- ドキュメントに追加した 7 桁以上の数値（商品ID に該当し得るもの）が無いか
- `DLforTest/`・購入済みアセット・取得した BOOTH の説明文や画像が混入していないか（`git diff --name-only` に `.zip`・画像が無いか）
- `docs/history/` の既存ドキュメント（作者メモ `author-memos/` を含む）を書き換えていないか（追記は可）

## push（依頼されたときのみ）

```powershell
$env:GIT_TERMINAL_PROMPT='1'; $env:GCM_INTERACTIVE='auto'; git push origin master
```

この環境のシェルはデフォルトで `GIT_TERMINAL_PROMPT=0`・`GCM_INTERACTIVE=never` のため、上記のように**コマンド実行中のみ**上書きする（そのまま実行すると在席中でも `terminal prompts disabled` で失敗する）。
認証ダイアログが表示されたらユーザに任せる。**資格情報を入力・探索しない。**
ユーザが「席を外す」「寝る」と伝えている場合のみ、ダイアログを出さない設定（`'0'`・`'never'`）にし、失敗したらユーザに依頼する。

## 報告に含める項目

- 本番データが変更されていないこと（アプリを起動して確認した場合）
- 未検証項目の明記（例：実マウス操作・Unity 連携・Unity Hub 未導入環境）

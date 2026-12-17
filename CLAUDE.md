# Chmonos（クモノス）— AI 向け指示

BOOTH.pm で購入した自分のアセットをローカル管理する Windows アプリ（WPF / .NET 10）。公開中（GitHub Releases および BOOTH。配布物のビルド・署名手順は `docs/dev/signing.md`）。
旧名は「BOOTH Asset Manager」（`docs/research/booth-terms.md` §4）。`BoothIdResolver`・`BoothZipInspector` は役割名のため残す。`docs/history/` 内は当時の名称のまま。

トピック別の現行仕様は `docs/spec/`（入口とリポジトリ構成は `docs/README.md`）。作業前に関連トピックの spec を読むこと。
App・Core を編集すると `.claude/rules/` の UI・文言規約やドメイン前提（取り込みラダー・所持の定義など）も自動読み込みされる。
日本語出力ルールは、英語のシステム通知（ツール結果・バックグラウンドタスク完了など）直後の応答や、サブエージェントへの指示・報告にも適用する。英語で書き始めた場合は日本語に書き直す（ユーザ指示）。

## 絶対に破らないこと

### 1. BOOTH への問い合わせは直列（1本ずつ）、1.5秒以上の間隔を空ける

並列化しない。間隔を短縮しない。相手（pixiv）のサービスに負荷をかけないための仕様であり、性能上の妥協ではない。
**`BoothClient` のゲートを通さない通信を書かない。**ゲートは PC 全体で 1 つ（`BoothMachineGate`）。待機処理を差し替えたテスト構成を本番の BOOTH に向けない。
優先順位は `BoothPriority`。

### 2. 購入済みアセットをアップロードしない

`DLforTest/` およびリポジトリ直下の gitignore 対象 zip・画像・`VRChat_Avatar/` は購入済みの実アセット。動作確認にのみ使用し、外部へ送信しない。内容を要約して外へ出すことも避ける。

### 3. 本番データを触らない

本番の保存先は `%LOCALAPPDATA%\Chmonos`。その中の `location.json` はユーザが普段使う保存先を指す（`.claude/guard.json`）。`location.json` は書き換えない。

- 動作確認用の起動は `ui-check` スキルの `Start-ChmonosApp -Store <サンドボックス>` のみ。サンドボックス一覧は `.claude/skills/ui-check/sandboxes.md`
- 確認後は `Test-ProductionUntouched` で本番データが変更されていないことを検証し、報告に記載する
- アプリ一式（`AppServiceContainer`・`MainViewModel`）や `new App()` を使うテスト・ツールは、保存先を環境変数 `CHMONOS_HOME` で指定する（`docs/spec/architecture.md`）

### 4. 友人のデータは第三者のもの

友人のライブラリのコピー（`-friendtest`・`-eval` およびそれらから作成したサンドボックス）は、リポジトリに含めない・外部へ送信しない。
コミットメッセージ・ドキュメント・ログ・テストフィクスチャに商品名・ファイル名・商品ID を書かない（「対応アバター244体の商品」のように件数と傾向のみで記述する）。スクリーンショットもローカルのみ。
サブエージェントがサンドボックスの画面から拾った固有名を、報告より先へ転記しない。

## 設計・実装ルール

詳細は `docs/spec/architecture.md`・`data-model.md`・`data-writing.md`。

- UI からの書き込みと BOOTH への問い合わせは `UiCommand`（`CommandHandler` の switch）に一本化する。新しい操作は `UiCommand` に追加する。読み取りのみなら UI から直接呼んでよい。
  `UiCommand` を通さない例外は、起動時のバックグラウンド処理と取り込み画面の「足りない情報を取得」のみ（ユーザ操作ではないため、入口の「ユーザ操作優先」を適用しない）
- item の書き込みは更新対象（オーナーシップ）を宣言し、ロック内で現在値にパッチ適用する（`SaveLocalAsync`・`ChangeLocalAsync`）。`Local` 全体を丸ごと書き戻さない。`Items.SaveAsync` を直接呼ぶのは、ロック内で新規商品を作成するときのみ。
  UI スレッドから呼ばれ得る保存・削除は非同期で実装する（同期で `StoreWriteGate` を待つとデッドロック／UI フリーズする）
- JSON は人間が読める形式を保つ。算出可能なプロパティは JSON にシリアライズしない（`[JsonIgnore]`。誤って書き出すバグが繰り返し発生している）。欠損した配列（`null`）は空配列として扱う
- 配布済みバージョン（v1.0.0〜）のデータ形式は、スキーマバージョンとマイグレーションで読み込む。それより前の形式には対応しない。不整合データは「どの保存先の、何件が、どう合っていないか」を報告し、修正方針を確認する。本番データは勝手に修正しない
- 推定値を自動確定しない。検出・推定で得られた値は候補として提示し、ユーザが選択したときのみ確定する
- ローカル API のセキュリティ制約（`docs/spec/local-api.md`：`127.0.0.1` バインドのみ・トークン必須・リクエスト／レスポンス本文をログ出力しない・BOOTH へ問い合わせない・書き込みは `UiCommand` 経由）を緩めない

## コーディング規約

- コメントは「なぜ（意図・理由）」を日本語で書く。マジックナンバーには根拠も添える。コードを変更した際、前提が変わった古いコメントは必ず同時に更新または削除する（例は `.claude/rules/code-comments.md`）
- PowerShell スクリプトやテストフィクスチャを書く前に `docs/dev/powershell.md` を読む。フィクスチャ JSON を `ConvertTo-Json` で生成しない（空配列が `null` になる）

## 検証・テスト方針

- `dotnet build`・`dotnet test`（10 テストプロジェクト。App テストは頭文字で 3 分割。出力のフィルタ方法は `.claude/wrap-up.md`）。作業途中は関連テストのみでよい（例：`--filter "FullyQualifiedName~ImportLadder"`）。**コミット前と統合時は全テストを実行する。**
  テストが重くなったときの目安と対処は `docs/dev/app-tests.md`「重くしない」
- 外部通信を行うテストをデフォルトのテストスイートに入れない（BOOTH へ実通信する検証は `experiments/`）。システム時刻や実マシンの状態（Unity 起動状態など）に依存するテストも書かない
- ロジックで検証可能な項目（文言・表示条件・一覧の並び・クリック時の書き込み内容）は自動テスト（`docs/dev/app-tests.md`）で検証し、アプリを起動してスクリーンショットを撮らない。画面確認はレイアウト・配色・折り返し・操作感のみ
- UI の見た目は必ずスクリーンショット画像で確認する（UI Automation は要素の配置を返さない）。手順は `ui-check` スキル。実入力（`mouse_event`）は UIA で操作できない箇所のみとし、実行前にユーザへ通知する
- 最適化や設計判断の前に必ず計測する。推測で切り捨てず、実測値で判断する（手順は `perf-measure` スキル）

## コンテキスト節約（ファイルの読み方）

`Grep` で該当箇所を絞り（見出しは `^#{2,3} `、XAML は `x:Name` やコントロール名、C# はメソッド名）、`Read` の `offset`/`limit` で前後のみ読む。
特に大きいファイル：`docs/feedback/done-*.md`（検索時は索引 `done-index.md` を Grep）、`docs/history/` の `unity-handoff.md`・`ui-revision.md`・`avatars.md`、`docs/features.md`、`Views/` の大規模 XAML、1,200 行超の ViewModel、`AvatarDetector.cs`。

## 作業の進め方

- 設計を変更したら `docs/spec/*.md`（1 ファイル 200 行上限）と `docs/features.md` も更新する（対応表は `.claude/wrap-up.md`）。意思決定の経緯は `docs/history/` に日付付きで追記し、既存の history と `docs/history/author-memos/` は書き換えない
- UI へのフィードバックは `docs/feedback/open.md` に記録するのみ。実装はユーザが番号や件名を指定して依頼したものだけ行う（`feedback-log` スキル）。「洗い出して」「まとめて」も報告で止め、修正するか確認する
- 確認用アプリは作業依頼を受けたら閉じてよい。ただし「メモ:」「報告:」で始まる発言の間と、画面を見て判断してもらう質問の間は開いたままにする
- UI を修正してビルドが通ったら、該当画面用のサンドボックスで起動したままにする。「画面はまだ使わないで」と言われたら、閉じずに別ディレクトリへビルドする
- Unity を実際に動かす検証は、ユーザが「試して」と明示したときのみ行う
- 並列修正を行う場合は `parallel-fix` スキルを使う。サブエージェントからの重大な指摘は、ユーザへ伝える前に自分でコードまたは画像を確認する
- 仕上げは harness の `wrap-up` スキルと `.claude/wrap-up.md`（友人データの漏洩チェック・push 手順を含む）

# API・プラグイン仕様の点検と改善提案（2026-12-01）

> **目的**：v1.3.0（未配布）に向けた API・プラグイン・拡張データ・オンデマンド起動の現行仕様と実装（`Chmonos.Api`）を横断的に確認し、仕様間の矛盾・運用上のボトルネック・契約の一貫性・ドキュメントのずれを整理した報告文書。
> **対象仕様**：`docs/spec/local-api.md`・`local-api-shapes.md`・`local-api-stored.md`・`local-api-internal.md`・`local-api-extensions.md`・`local-api-extensions-api.md`・`local-api-extensions-search.md`・`api-clients.md`・`plugins.md`・`plugins-menu.md`・`plugin-manifest.md`・`plugin-launch.md`・`running-instances.md`・`mcp.md`、`docs/research/extension-limits-2026-11-30.md`。
> **対象コード**：`Chmonos.Api/ApiClientEndpoints.cs`・`ApiClients.cs`・`PluginManifestUpdates.cs`・`PluginEndpoints.cs`・`PluginEvents.cs`・`ApiEndpoints.cs`。
> **扱い**：実装前に各件の「要判断」についてユーザの採否を確認すること（`CLAUDE.md`）。

---

## 一覧（優先度・着手順の目安）

| ID | 件名 | 優先度 | 分類 | v1.3.0 配布前の重要度 |
|---|---|---|---|---|
| P1 | 名前空間を持つソフトの表示名変更が袋小路になる | 高 | 仕様矛盾 | 高（契約・UX） |
| P2 | オンデマンド起動の状態がソフト側から見えない | 高 | 仕様ギャップ | 高（API 応答形） |
| P3 | `request` と `PUT /v1/clients/me/manifest` の JSON 包みの非対称性 | 中 | 契約・DX | 高（配布後は非互換） |
| P4 | `POST /v1/plugin/events/{seq}/result` の `epoch` が任意になっている | 中 | 契約・安全性 | 高（配布後は非互換） |
| P5 | 拡張データの「表 1,000 行」と「16KB（字下げ付き JSON）」の不整合 | 高 | 仕様整合 | 中（上限の確定と同時） |
| P6 | トークン取り消し時の SSE（`/v1/events`）切断と `bye` 時の待機解除 | 中 | リアルタイム通信 | 中 |
| P7 | 拡張データ `batch` 書き込み時の `ChangeFeed` あふれリスク | 中 | 同期・性能 | 中 |
| P8 | 拡張データ `search: true` 実装時の起動・読み込みボトルネック | 中〜高 | 性能・設計 | 中（検索実装前に設計） |
| P9 | 拡張データの対象一覧 API が商品（`/items`）のみ | 中 | 拡張性・DX | 低〜中（互換追加可） |
| P10 | インタプリタ型プラグイン（`pwsh` / `python`）の exe 指紋不一致の案内 | 低 | UX・運用 | 低 |
| D1 | `plugin-manifest.md` 冒頭の実装ステータス記述のずれ | 低 | ドキュメント | 低 |

---

## 詳細

### P1. 名前空間を持つソフトの表示名変更が袋小路になる [高]

* **根拠**：
  * `docs/spec/plugin-manifest.md`（90行目）：`PUT /v1/clients/me/manifest` で `name` が行と違えば `409 nameChanged`（`part: "name"`）。
  * `Chmonos.Api/ApiClientEndpoints.cs`（170〜174行目）：エラー文言に「名前を変えるときは `/v1/clients/request` で許可を求め直してください。」と案内。
  * `Chmonos.Api/ApiClients.cs`（439〜442行目）：`ClaimOf` は、同じ名前空間の現行クライアントが存在し `Name` が一致しない場合、同一 `exePath` / `origin` であっても `NamespaceClaim.Held` を返し、`ApiClientEndpoints.cs`（75〜79行目）で `409 namespaceTaken` になる。
* **問題点**：
  * 名前空間（`extensions`）を持つプラグインが表示名を少し変更（リブランディングや誤字修正）しようとすると、`PUT …/manifest` では `/v1/clients/request` へ誘導され、誘導通りに呼ぶと `409 namespaceTaken` で拒否される。
  * 結果として、ユーザが手動で設定画面から前の許可を取り消さない限り名前を変えられず、案内文とも矛盾している。
* **改善案**：
  * **案 A（おすすめ）**：`PUT /v1/clients/me/manifest` はトークンによる本人確認が済んでいるため、`name` 変更を `409` にせず `PluginManifestChange` の変更点（`NameChanged` / `NameBefore` / `NameAfter`）として扱い、許可窓で「旧名 → 新名」を並べて人が許可できるようにする。
    * 許可時は行の `Name` と、`namespaceOwners`（持ち主の記録）・`schema.json` の `software` 名も同期して更新する。
    * 拒否時は前の名前のまま維持し、既存の拒否回数カウントに乗せる。
  * **案 B**：`name` 不変の仕様を維持し、`409 nameChanged` の案内文を「名前空間を使っている場合は、設定の「つないでいるソフト」で前の許可を取り消してから `/v1/clients/request` で求め直してください」に修正する。
* **影響範囲・テスト観点**：
  * 案 A の場合：`PluginManifestUpdates`・`ApiClientEndpoints`・`ApiClientBook.WriteManifestAsync`・`ApiClientApprovalViewModel` / `ApiClientApprovalDialog.xaml`・`docs/spec/plugin-manifest.md`。
  * テスト：名前変更のみの送り直しで窓が出ること、許可で名前と持ち主記録が更新されること、拒否で変わらないこと、名前変更＋他変更の混在。

---

### P2. オンデマンド起動の状態がソフト側から見えない [高]

* **根拠**：
  * `docs/spec/plugin-launch.md`（25〜30行目）：設定画面から起動だけを外せる（`launchRemoved: true`）。
  * `Chmonos.Api/ApiClientEndpoints.cs`（144〜150行目、187行目、247〜259行目）：`ManifestAnswerOf` の `launch` 引数は `PUT` 時に `unavailable` の場合だけ渡され、`GET /v1/clients/me/manifest` では常に `null` が返る。
* **問題点**：
  * プラグインは自分が「オンデマンド起動が有効」「設定で外されている（`launchRemoved`）」「環境上起動不可（`unavailable`）」「未宣言」のどの状態にあるかを取得できない。
  * 特に `launchRemoved: true` の状態で同じ `launch` を含む manifest を送り直すと `200 approved`（`launch: null`）が返るため、ソフト側は起動有効と誤認する。
* **改善案**：
  * `ClientManifestAnswer.Launch` の値を常時（`GET` / `PUT` 両方で）返す形に統一する：
    * `"enabled"`：起動を許可済み（`row.Launch is not null && !row.LaunchRemoved`）
    * `"removed"`：設定で起動を外されている（`row.Launch is not null && row.LaunchRemoved`）
    * `"unavailable"`：起動を宣言したが、この接続では起動できない（オリジン・exe 不明・UNC）
    * `null`：起動を宣言していない
  * （任意）`GET /v1/clients/me` にも同じ `launch` 状態を含めるか検討する。
* **影響範囲・テスト観点**：
  * `ApiClientEndpoints.ManifestAnswerOf`・`Chmonos.Query` の `ClientManifestAnswer`・`ApiOpenApi`・`docs/spec/plugin-manifest.md`・`docs/spec/plugin-launch.md`。
  * テスト：`GET` / `PUT` の各状態（未宣言・許可済み・`launchRemoved`・`unavailable`）の応答確認と OpenAPI スキーマ確認。

---

### P3. `request` と `PUT /v1/clients/me/manifest` の JSON 包みの非対称性 [中 / v1.3.0 配布前に要確定]

* **根拠**：
  * `docs/spec/plugin-manifest.md`（67行目）：初回 `POST /v1/clients/request` は `{ "manifest": { … } }`。
  * `docs/spec/plugin-manifest.md`（89行目）：2回目以降の `PUT /v1/clients/me/manifest` は `{ "manifest": … }` で包まない `[仮]`。
* **問題点**：
  * プラグイン側で1つの `manifest.json` を読み込んで送る際、初回と2回目でラップの有無が変わるため実装ミスや取り違えが起きやすい。仕様書にも `[仮]` が残ったままになっている。
* **改善案（要判断）**：
  * **案 A**：`PUT /v1/clients/me/manifest` も `{ "manifest": { … } }` で包む形に揃える（将来の拡張パラメータをトップレベルに足しやすい）。
  * **案 B**：`PUT` は直置きのままとし、`POST /v1/clients/request` 側も直置き（`manifestVersion` の有無で旧形式 `{ name, scopes, namespace }` と判別）を受けられるようにする、または直置きに統一する。
  * **案 C**：今のまま確定し、`[仮]` を外して理由を `plugin-manifest.md` に明記する。
* **影響範囲**：`ApiClientEndpoints`・`ApiOpenApi`・`ApiClientManifestUpdateTests`・`docs/spec/plugin-manifest.md`・`manual/40-api.md`・`tools/plugin-sample`。

---

### P4. `POST /v1/plugin/events/{seq}/result` の `epoch` が任意になっている [中 / v1.3.0 配布前に要確定]

* **根拠**：
  * `docs/spec/plugins-menu.md`（88行目）：「`epoch` は書けば今の起動と照らす。通番は起動ごとに1からなので、前の起動の通番が今の別の出来事に当たり得る」。
* **問題点**：
  * 通番の衝突リスクを仕様書自身が認識しているにもかかわらず `epoch` が省略可能になっている。プラグインは `GET /v1/plugin/events` の応答で必ず `epoch` を受け取っているため、必須にしても実装負荷はほぼ増えない。
* **改善案**：
  * v1.3.0 配布前の段階で `epoch` を必須にし、欠落・空文字は `400 invalidRequest`（起動違いは現行どおり `404 eventNotFound`）とする。
* **影響範囲**：`PluginEndpoints`・`PluginMenuTests`・`ApiPluginMenuTests`・`ApiOpenApi`・`docs/spec/plugins-menu.md`・`tools/plugin-sample`。

---

### P5. 拡張データの「表 1,000 行」と「16KB（字下げ付き JSON）」の不整合 [高]

* **根拠**：
  * `docs/spec/local-api-extensions.md`（186〜187行目）：仮の上限「値 16KB・表の行 1,000」。
  * `docs/research/extension-limits-2026-11-30.md`（37行目）：値は字下げ付き JSON で数えるため、16KB に入るのは列1つで約440行、列3つで約190行であり 1,000 行に届かない。
* **問題点**：
  * 仕様書上「表は 1,000 行まで」と読めるが、実際には 200 行前後で `413 extensionTooLarge` に当たる。
* **改善案（要判断）**：
  * **案 A（`CLAUDE.md` の「JSON は人間が読める形式を保つ」を厳守する場合）**：字下げ付き保存を維持し、上限値（16KB を引き上げるか、表の行上限を実態に合わせて引き下げるか）を揃える。
  * **案 B**：拡張データの値ファイルはソフトが読み書きする機械向けファイルと位置づけ、`WriteIndented = false` で保存・計測して実効容量を増やす（`CLAUDE.md` の例外として明記）。
* **影響範囲**：`ExtensionLimits`・`ExtensionRepository`・`docs/spec/local-api-extensions.md`。

---

### P6. トークン取り消し時の SSE 切断と、`POST /v1/plugin/bye` 時の待機解除 [中]

* **根拠**：
  * `docs/spec/api-clients.md`（136行目）：「制限：取り消す前から開いている SSE（`/v1/events`）は流れ続ける。切るかは `[要確認]`。」
  * `Chmonos.Api/PluginEvents.cs`（286〜340行目、435〜443行目）：`Bye(clientId)` は `SaidBye = true` にするが `Wake(subscriber)` を呼ばず、`WaitAsync` のループ終了条件にも `subscriber.SaidBye` が含まれていない。
* **問題点**：
  * トークン取り消し時、`/v1/plugin/events` は即座に待機解除されるのに `/v1/events`（SSE）だけ接続が残り続けるのは一貫性に欠ける。
  * プラグイン終了時に `POST /v1/plugin/bye` を送ってからポーリングタスクの終了を待つ実装だと、サーバ側が `WaitAsync` を起こさないため最大 30 秒ブロックされ得る。
* **改善案**：
  * **SSE 切断**：`ChangeFeed` または SSE ハンドラ側でクライアント ID ごとの `CancellationTokenSource` を管理し、`ApiClientBook.Changed` でクライアントが消えた（取り消された）際に該当 SSE をキャンセル・切断する。
  * **`bye` 時の待機解除**：`PluginEventHub.Bye` 内で `Wake(subscriber)` を呼び、`WaitAsync` の終了条件（311行目）に `|| subscriber.SaidBye` を追加して即座に空応答で返却する。
* **影響範囲・テスト観点**：`ApiEndpoints` / `ApiSync`（SSE 管理）・`PluginEvents.cs`・`docs/spec/api-clients.md`・`docs/spec/plugin-launch.md`。取り消し時の SSE 即時切断テスト、`bye` 送信時に待機中の `GET /v1/plugin/events` が即座に返るテストを追加。

---

### P7. 拡張データ `batch` 書き込み時の `ChangeFeed` あふれリスク [中]

* **根拠**：
  * `docs/spec/local-api-extensions-api.md`（105行目）：`POST /v1/extensions/{ns}/batch`（最大 200 件）で、1件書けるたびに `[ns, 付け先, 鍵]` の変化の知らせを流している。
  * `docs/spec/local-api.md`（130行目）：`/v1/changes` の保持上限は直近 1,000 件。
* **問題点**：
  * プラグインが初回同期や再計算で 200 件の batch を 5〜6 回連続で送るだけで 1,000 件のリングバッファがあふれ、他の連携ソフト・SSE クライアントに不要な `reloaded`（全件再取得）を誘発する。
* **改善案**：
  * `batch` 書き込みでは 1件ごとの `Publish` を抑止し、バッチ完了時に「そのバッチで書かれた対象（`itemIds` の配列など）」を 1 件（または付け先種別ごとの数件）の `extensions` 変化イベントに束ねて `ChangeFeed` に流す。
* **影響範囲**：`ApiExtensionBatchEndpoint`・`ExtensionRepository.ValuesChanged` の扱い・`ChangeFeed`・`docs/spec/local-api-extensions-api.md`。

---

### P8. 拡張データ `search: true` 実装時の起動・読み込みボトルネック [中〜高]

* **根拠**：
  * `docs/research/extension-limits-2026-11-30.md`（21〜27行目）：2万件 × 3ソフト（6万ファイル）の読み込みが OS キャッシュありで **8.7〜9.0秒**。読み込み時間はファイル数に比例する。
* **問題点**：
  * `docs/spec/local-api-extensions-search.md` の実装時に正本ファイルを毎回全件走査すると、再起動直後（OS キャッシュなし）や HDD 環境では起動・API 読み込みが数十秒単位で重くなる恐れがある。
* **改善案**：
  * 正本は現行の「1付け先1ファイル」（壊れにくさ・互換性・`AtomicReplace` の利点）を維持しつつ、`search: true`（および `editable` 未入力判定用 ID 集合）だけを名前空間ごとに1ファイルへ集約した**派生索引ファイル**（例：`extensions/<ns>/search-index.json`）を導入する。
  * 起動時は索引1ファイルを読むだけにし、書き込み・削除・スキーマ変更時に更新、破損やバージョン不一致時は正本から再構築する（`scan-cache.json` と同じ位置づけ）。
* **影響範囲**：`local-api-extensions-search.md` 実装時のアーキテクチャ設計（実装前に `experiments/ExtensionLimitBench` でコールドスタート含め計測して判断）。

---

### P9. 拡張データの対象一覧 API が商品（`/items`）のみ [中]

* **根拠**：
  * `docs/spec/local-api-extensions-api.md`（108〜120行目）：値を書いた対象の一覧取得は `GET /v1/extensions/{ns}/items` のみで、`modifications`・`files`・`shops` には未実装（`[仮]`）。
* **問題点**：
  * ファイル単位（zip/unitypackage の解析結果）や改変単位で拡張データを管理するプラグインが再同期しようとすると、全件を1つずつ GET するしかない。
* **改善案**：
  * `GET /v1/extensions/{ns}/modifications`・`/files`・`/shops` を `/items` と同じファイル名列挙・カーソル方式で追加する（中身を開かないため軽量）。互換追加なので v1.3.0 以降でも対応可。

---

### P10. インタプリタ型プラグインの exe 指紋不一致の案内 [低]

* **根拠**：
  * `docs/spec/plugin-launch.md`（34〜35行目、69行目）：押した時に `exePath` の SHA-256 を検証し、異なれば起動せず「実行ファイルが許可した時と変わっています。一度自分で起動してください。」と表示。
* **問題点**：
  * 公式見本（`tools/plugin-sample`）のような `pwsh.exe` / `python.exe` を使うプラグインでは、PowerShell や Python のランタイム更新（winget / Windows Update 等）のたびにハッシュ不一致が発生し、プラグイン本体を更新していないユーザが戸惑う可能性がある。
* **改善案**：
  * 仕組み自体は安全なため維持しつつ、ヘルプ（`manual/40-api.md`）および帯の案内・吹き出し等で「PowerShell / Python などの更新でも起きる」旨を補足する。

---

### D1. `plugin-manifest.md` 冒頭の実装ステータス記述のずれ [低]

* **根拠**：
  * `docs/spec/plugin-manifest.md`（5行目）：「起動（行の `launch`・起動そのもの）はまだ。」と記載。
  * `docs/spec/plugin-launch.md`（5行目）および `docs/spec/api-clients.md`（178行目）：API・控え・画面で押して起動する箇所および設定の［起動を外す］まで実装済みとして記述されている。
* **改善案**：`plugin-manifest.md` の冒頭ステータスを現行の実装状態に合わせて更新する。

---

## 推奨する着手順

1. **v1.3.0 配布前に確定・修正すべき契約周り**：**P1**（名前変更の袋小路）・**P2**（`launch` 状態の応答）・**P3**（manifest ボディ統一の採否）・**P4**（`result` の `epoch` 必須化）
2. **上限・リアルタイム通信の整備**：**P5**（表上限と 16KB の整合）・**P6**（SSE 切断と `bye` の待機解除）・**P7**（`batch` の `ChangeFeed` 集約）
3. **拡張検索の実装前設計・追加工数**：**P8**（検索用派生索引の設計・計測）・**P9**（他ターゲットの一覧 API）・**P10**・**D1**

---

## まとめ役の確かめと対応（2026-12-01）

コードと仕様で各件を確かめた。事実の誤りは無かった。

| ID | 確かめた事 | 対応（ユーザ判断 2026-12-01） |
|---|---|---|
| P1 | 指摘どおり。送り直しの 409 `nameChanged` の案内どおり request で求め直すと、名前が違うので `ClaimOf` が `Held` を返し 409 `namespaceTaken` | 案A：確認の窓で名前を変えられるようにする（「ユーザーの手間になるので確認窓でできるようにしたほうが良いかも」）。直した（84c7e44f・a9bca508、統合 f350a8a4）。担当が安全側に決めた5つは docs/history/plugin-rename-2026-12-01.md |
| P2 | 指摘どおり。`launch` は unavailable の時だけ返していた | 直した（d47b6526）：`enabled`・`removed`・`unavailable` を返す。`GET /v1/clients/me` には足していない |
| P3 | 指摘どおり（[仮] のまま） | 案A で直した（d2b05f60）：PUT も `{ "manifest": … }` で包む |
| P4 | 指摘どおり。見本の台本と使い手向けの説明は既に epoch を付けていた | 直した（a361e6c4）：epoch が無ければ 400 `invalidRequest` |
| P5 | 2026-12-01 に「このまま」と決め、実際の上限（約190〜440行）も仕様に書き済み | 対応なし |
| P6 | `bye` の方は指摘どおり（`Wake` を呼ばない）。SSE は仕様に [要確認] として既知 | `bye` は直した（6f7339ab）。SSE を切るのは記録のみ |
| P7 | 指摘どおり。値1件ごとに知らせを1件流す | まとめて書いた時は範囲だけを知らせる形にする（「batchの時は範囲だけ返してもよいのでは？」）。直した（be0e6a23・b69195d5、統合 2e832750）。商品以外の付け先は書いた鍵を keys に載せる（ユーザ判断「Bにしましょう」） |
| P8 | 検索の欄は未実装 | 記録のみ（作る時に冷えた状態も測る） |
| P9 | 指摘どおり。後から足しても互換は崩れない | 記録のみ |
| P10 | 指摘どおり（見本は pwsh で動く） | マニュアルに書いた（cee68ee4） |
| D1 | 指摘どおり | 直した（cee68ee4） |

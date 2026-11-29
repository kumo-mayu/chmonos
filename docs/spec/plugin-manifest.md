# 外のソフトの manifest [実装中]

> **要点**：ソフトが名前・名前空間・権限・欄の宣言・メニュー・起動のしかたを1つの JSON（manifest）にまとめて送り、窓1回で許してもらう。
> 初回（とトークンを失くした時）は `POST /v1/clients/request` に `{ "manifest": { … } }`、2回目からはトークン付きの `PUT /v1/clients/me/manifest` で送り直し、同じなら聞かず、増えた所だけ聞き直す。
> 段階：[実装中]（v1.3.0・未配布）。済んだのは **型と検証**・行の `askedScopes` の欄・初回の口（`request` が manifest を受け、許した時に行と宣言を書く）（2026-11-30）。窓の見た目・2回目からの口・起動はまだ。経緯と決めた事の選択肢は [history/plugin-manifest-2026-11-30.md](../history/plugin-manifest-2026-11-30.md)。

## 形

```json
{ "manifestVersion": 1,
  "name": "試着チェッカー",
  "version": "0.4.0",
  "namespace": "outfit-checker",
  "scopes": ["tags", "extensions", "watch.itemOpened"],
  "schema": { "label": "試着チェッカー", "fields": [ { "key": "fitsWell", "label": "よく合う", "type": "bool", "editable": true } ] },
  "menu": { "items": [ { "id": "preview", "label": "衣装をプレビュー", "where": ["item"], "needs": ["itemId", "unityPackages"] } ] },
  "launch": { "args": ["--from-chmonos"] } }
```

| 欄 | 確かめ（今の口の物をそのまま呼ぶ） | 無い・null の時 |
|---|---|---|
| `manifestVersion` | 今は `1` だけ。無い → 400 `manifestVersionRequired`、ほかの値・型 → 400 `unknownManifestVersion` | 400（必須） |
| `name` | `request` の `name`（1〜64字・制御文字なし・`invalidName`） | 400 `invalidName` |
| `version` | 1〜32字・制御文字なし（`invalidVersion`）。窓と設定に出すだけで、比べない（本人の確かめにならない） | 出さない |
| `namespace` | `request` の `namespace`（`invalidNamespace`。`extensions` を求めて無ければ `namespaceRequired`） | 名乗らない |
| `scopes` | `request` の `scopes`（`unknownScope`・`read` は落とす・重なりを除き決まった順） | 読み取りだけ |
| `schema` | `PUT …/schema` の体（`ExtensionSchemas.Check`。`invalidSchema`・`invalidField`・`duplicateField` など同じ code）。`namespace` と `extensions` が要る（無ければ `extensionsRequired`） | 触らない |
| `menu` | `PUT /v1/plugin/menu` の体（`PluginMenus.Parse`。`invalidLabel`・`unknownWhere` など同じ code） | 触らない |
| `launch` | 下の「launch」 | 起動しない |

- [決定] **全部を先に確かめ、1つでも誤りがあれば何も受けない**（`batch` と同じ。半分だけ許すと、ソフトが思う状態と食い違う）。
- [決定] **誤りには欄の名前を付ける**：今の口と同じ `code` に、`part`（`manifestVersion`・`name`・`version`・`namespace`・`scopes`・`schema`・`menu`・`launch`）を添える（`QueryException.Part` → 答えの `part`）。
- [決定] `manifestVersion` は要る：欄を足すのは互換だが、意味を変える時に古い Chmonos が黙って読み違えないため。ソフトの `version` は無くてよい。
- [決定]（2026-11-30。作る担当の案をユーザが採用）新しい code は `manifestVersionRequired`・`unknownManifestVersion`・`invalidManifest`・`invalidVersion`（32字まで）・`extensionsRequired`・`invalidLaunch`。`namespaceRequired` の `part` は `namespace`。
- [決定] 知らない上の段の欄は見ない（欄を足すのは互換の変更）。欄の型が違う（`name` が数など）は 400 `invalidManifest`（`part` はその欄）。schema の中の型違いは `invalidJson`（`part: "schema"`）。

### 確かめる順

[決定]（ユーザ判断 2026-11-30「spec を実装の順に」）最初の誤りを返す。順は次のとおり：

1. `manifestVersion`（知らない版なら残りを見ない：意味が違うかもしれない欄を今の決まりで読まない）
2. 欄の型：`name` → `version`（ここで中身も：`invalidVersion`）→ `namespace` → `scopes`（型違いは `invalidManifest`）
3. `ApiClientEndpoints.CheckRequest`（`request` の口と共用）：名前 → 種類 → 名前空間の形 → `namespaceRequired`
4. `schema` → `menu` → `launch`

たとえば `name` も `version` も空なら `invalidVersion` が返る。順は外への約束としては弱い（ソフトは1つずつ直せばよい）。

- 状態の要る確かめ（止めている `requestBlocked`・画面が無い `approvalUnavailable`・名前空間の持ち主 `namespaceTaken`・欄の型を変えた `fieldTypeChanged`・消している途中 `fieldBeingDeleted`）は検証に入れない。exe・今の控え・今の宣言と錠が要るので、口と書く所で行う（下の「初回の口」）。

## launch

- [決定] `launch: { "args": [文字列…] }`。**exe は書かせない**：起動するのは許した時に接続から引いた `ExePath`。
- `args` は16個まで・1つ 1,024字まで・制御文字なし（`invalidLaunch`）。無い・null・空は引数なしの起動。
- [決定]（2026-11-30）`args` のほかの欄（`exe`・作業フォルダなど）は黙って捨てずに 400 `invalidLaunch`（効いていると思い込ませない）。
- [決定] 商品の ID などを引数へ差し込む仕組みは作らない（押した物は出来事で渡す。引数に人のデータを入れると引数の注入の口になる）。作業フォルダは exe のフォルダ。
- [決定] 起動できない行（exe を引けなかった・ブラウザのページ・UNC）でも `launch` は受け、答えに `"launch": "unavailable"`（全体を断ると、ほかの部分まで使えなくなる）。これは検証の誤りにしない（後の commit）。

## askedScopes

- [決定] 許しの行（`api-clients.json`）に「求められた種類」`askedScopes` を足す。送り直しの manifest と比べるのは許した `scopes` ではなくこちら：人がチェックを外した種類を、起動のたびに聞き直さない。
- 欄を足しただけで形式の版は上げない。null・欄の無い前の行は空として読む（`EmptyForNull` と `ApiClientBook` の読み直しの両方）。知らない種類は捨てる（`scopes` と同じ）。
- 書き出しに入らない（`api-clients.json` ごと `BackupArchive` が外す。行と同じ）。
- [要確認] 欄の無い前の行（空として読む）を比べる時、全部を「増えた」とせず `scopes` へ倒すかは、比べを作る commit で決める。

## 初回の口 `POST /v1/clients/request`（2026-11-30 実装）

- [決定] 初回・トークンを失くした時に `{ "manifest": { … } }` を送る。今の `name`・`scopes`・`namespace` の形も残す。両方書けば 400 `invalidRequest`。
- 受けた時：検証（上）→ 今の宣言に `ExtensionSchemas.Replace` を当てる（`PUT …/schema` と同じ。型を変えた欄は 409 `fieldTypeChanged`、消している途中の欄は 409 `fieldBeingDeleted`。どちらも `part: "schema"` で、窓を出さない）→ 今と同じ確かめ（止めている・画面が無い・名前空間の持ち主）→ 窓の列へ。
- [決定] **トークンの無い求めは、manifest が前に許した物と同じでもいつも窓を出す**（黙って通すと、名前と exe を真似たソフトに窓なしでトークンが渡る）。
- 窓の情報（`ApiClientRequestInfo.Manifest`）に欄・メニュー・起動を載せる。窓の ViewModel は版・欄（表示名と人も直せるか）・メニューの項目（許し直しの窓の行と同じ形）・起動のコマンドライン全体（exe を引けない・ブラウザのページ・UNC なら出さない）を用意する。窓の見た目はまだ（今の窓には出ない）。
- **書く順は行が先・宣言が後**：結果を取った時（`…/request/result`）、`AddAsync` の錠の中で今の照らし直し（同じソフトの行・名前空間の持ち主）に欄の型（`Replace` を今の宣言に当てる）を足し、通れば行を書く。行には人が許した `scopes`・求めた `askedScopes`・manifest の `menu`（窓で人が見たので別に聞き直さない）を書く。合わなければ行も宣言も書かず、トークンも渡さない（404 `requestNotFound`。窓の間に型が合わなくなった・行が変わった）。
- その後に `UiCommand.ChangeExtensionSchema` で `schema.json` を書く（錠の中で `Replace`。変化の知らせ kind `extensions`）。書けなかった時はトークンは渡し、答えに `"schema": "failed"` と `"schemaCode"`（`fieldTypeChanged` など）を添える。ソフトは宣言を送り直す。
- [決定]（2026-11-30。作る担当の案）人が窓で「ソフトの情報の置き場」（`extensions`）を外したら、宣言は書かずに `"schema": "failed"`・`"schemaCode": "scopeNotGranted"`。
- `launch` は窓の情報に載せるだけで、行にはまだ書かない（起動の commit）。
- 誤りの答え（problem+json）に `part` を出す（`ProblemAnswer.Part`。仕様書の `ProblemDetails` にも `part` を足した）。

## 送る口と流れ（まだ）

- [決定] 2回目から：`PUT /v1/clients/me/manifest`（トークン付き）。何も変わらない・減るだけ・欄だけの変更は聞かない。権限・メニュー・`launch`・名前空間が増えた・変わった時だけ窓で聞く。トークンなしの再送を黙って通すと、窓なしでトークンを渡す穴になる。
- [決定] 個々の口（`PUT …/schema`・`PUT /v1/plugin/menu`）は残す。正は「後に書いた方」。
- 比べの表・窓・起動の流れは [history](../history/plugin-manifest-2026-11-30.md) の「送る口と流れ」「窓」「オンデマンド起動」。作る時にここへ移す。

## コード

`Chmonos.Api/PluginManifests.cs`（`PluginManifest`・`PluginManifests.Check`）・`ApiClientEndpoints.CheckRequest`・`Chmonos.Query/QueryException.cs`（`Part`）・`Chmonos.Core/Models/ApiClients.cs`（`ApiClientRecord.AskedScopes`）。
`ApiClientEndpoints`（request の manifest・結果を取った後の `WriteSchemaAsync`）・`ApiClientBook.AddAsync`（欄の型の照らし直し）・`ApiOpenApi.AddProblemPart`・`Chmonos.App/ViewModels/ApiClientApprovalViewModel.cs`（`Version`・`Fields`・`MenuItems`・`LaunchCommandLine`）。
試験 `PluginManifestTests`（正しい形・各欄の誤り・全体を受けない・今の口と同じ誤りの名前）・`ApiClientAskedScopesTests`（読み書き・null を空・書き出しに入らない）・
`ApiClientManifestRequestTests`（許すと行と宣言を書く・置き場を外す・トークンの無い送り直しはいつも窓・両方の形は 400・`part`・409 の2つ・窓の間の型の変化と行の変化・仕様書）・`ApiApprovalManifestTests`（App。窓の節の中身）。

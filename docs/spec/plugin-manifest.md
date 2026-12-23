# 外のソフトの manifest [実装中]

> **要点**：ソフトが名前・名前空間・権限・欄の宣言・メニュー・起動のしかたを1つの JSON（manifest）にまとめて送り、窓1回で許してもらう。
> 初回（とトークンを失くした時）は `POST /v1/clients/request` に `{ "manifest": { … } }`、2回目からはトークン付きの `PUT /v1/clients/me/manifest` で送り直し、同じなら聞かず、増えた所だけ聞き直す。
> 段階：[実装中]（v1.3.0・未配布）。済んだのは **型と検証**・行の `askedScopes` の欄・初回の口（`request` が manifest を受け、許した時に行と宣言を書く）・窓の節（欄・メニュー・起動）・2回目からの口 `PUT /v1/clients/me/manifest`（2026-11-30）・起動（行の `launch`・押した時の起動・設定の［起動を外す］。[plugin-launch.md](plugin-launch.md)）。経緯と決めた事の選択肢は [history/plugin-manifest-2026-11-30.md](../history/plugin-manifest-2026-11-30.md)。

## 形

```json
{ "manifestVersion": 1,
  "name": "試着チェッカー",
  "version": "0.4.0",
  "namespace": "outfit-checker",
  "scopes": ["edit", "watch"],
  "schema": { "label": "試着チェッカー", "fields": [ { "key": "fitsWell", "label": "よく合う", "type": "bool", "editable": true } ] },
  "menu": { "items": [ { "id": "preview", "label": "衣装をプレビュー", "where": ["item"], "needs": ["itemId", "unityPackages"] } ] },
  "launch": { "args": ["--from-chmonos"] } }
```

| 欄 | 確かめ（今の口の物をそのまま呼ぶ） | 無い・null の時 |
|---|---|---|
| `manifestVersion` | 今は `1` だけ。無い → 400 `manifestVersionRequired`、ほかの値・型 → 400 `unknownManifestVersion` | 400（必須） |
| `name` | `request` の `name`（1〜64字・制御文字なし・`invalidName`） | 400 `invalidName` |
| `version` | 1〜32字・制御文字なし（`invalidVersion`）。窓と設定に出すだけで、比べない（本人の確かめにならない）。行の `version` に控え、送り直しで変われば聞かずに書く | 出さない |
| `namespace` | `request` の `namespace`（`invalidNamespace`） | 名乗らない |
| `scopes` | `request` の `scopes`（`unknownScope`・`read` は落とす・重なりを除き決まった順） | 読み取りだけ |
| `schema` | `PUT …/schema` の体（`ExtensionSchemas.Check`。`invalidSchema`・`invalidField`・`duplicateField` など同じ code）。`namespace` が要る（無ければ `namespaceRequired`。`part` は `schema`。2026-12-11 まで `extensionsRequired`） | 触らない |
| `menu` | `PUT /v1/plugin/menu` の体（`PluginMenus.Parse`。`invalidLabel`・`unknownWhere` など同じ code。押した時に聞く `ask` は [plugin-menu-ask.md](plugin-menu-ask.md)） | 触らない |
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

- 状態の要る確かめ（止めている `requestBlocked`・画面が無い `approvalUnavailable`・名前空間の持ち主 `namespaceTaken`・送り直しで変えた名前の重なり `nameTaken`・欄の型を変えた `fieldTypeChanged`・消している途中 `fieldBeingDeleted`）は検証に入れない。exe・今の控え・今の宣言と錠が要るので、口と書く所で行う（下の「初回の口」）。

## launch

- [決定] `launch: { "args": [文字列…] }`。**exe は書かせない**：起動するのは許した時に接続から引いた `ExePath`。
- `args` は16個まで・1つ 1,024字まで・制御文字なし（`invalidLaunch`）。無い・null・空は引数なしの起動。
- [決定]（2026-11-30）`args` のほかの欄（`exe`・作業フォルダなど）は黙って捨てずに 400 `invalidLaunch`（効いていると思い込ませない）。
- [決定] 商品の ID などを引数へ差し込む仕組みは作らない（押した物は出来事で渡す。引数に人のデータを入れると引数の注入の口になる）。作業フォルダは exe のフォルダ。
- [決定] 起動できない行（exe を引けなかった・ブラウザのページ・UNC）でも `launch` は受け、答えに `"launch": "unavailable"`（全体を断ると、ほかの部分まで使えなくなる）。
- [決定] 答え（許しの結果・送り直し・`GET /v1/clients/me/manifest`）の `launch` は、起動を控えた行ならいつも返す：`enabled`（押した時に起動する）・`removed`（人が設定で起動を外した）・`unavailable`（この接続では起動できない）。起動を宣言していない・控えていない行は省く（Gemini の点検 P2・2026-12-01。前は unavailable だけで、外されたソフトが起動が効くと取り違えた）。これは検証の誤りにしない。起動の控え・確かめ・起動待ちは [plugin-launch.md](plugin-launch.md)。

## askedScopes

- [決定] 許しの行（`api-clients.json`）に「求められた種類」`askedScopes` を足す。送り直しの manifest と比べるのは許した `scopes` ではなくこちら：人がチェックを外した種類を、起動のたびに聞き直さない。
- 欄を足しただけで形式の版は上げない。null・欄の無い前の行は空として読む（`EmptyForNull` と `ApiClientBook` の読み直しの両方）。知らない種類は捨てる（`scopes` と同じ）。
- 書き出しに入らない（`api-clients.json` ごと `BackupArchive` が外す。行と同じ）。
- [決定]（ユーザ判断 2026-11-30）比べる元は「求められた種類 ∪ 今許している種類」。欄の無い前の行（空として読む）は `scopes` を求められた種類とみなす事になり、全部を「増えた」としない。設定で後から許した種類も増えた物にしない。
- [決定]（Codex の点検 2026-12-01 の 5）`askedScopes` を控えた行には印 `askedScopesRecorded: true` を付ける（許した時・送り直しを書いた時）。空の `askedScopes` が「何も求めなかった（読むだけ）」か「欄の無い前の行」かを分けるため：前の行と同じに `scopes` を前に求めた種類とみなすと、`scopes: []` で許した後に人が設定で足した種類を、同じ `scopes: []` の送り直しが黙って外す。`askedScopes` を null のまま持つ形は、欠けた配列を空として読む決まりを崩すので取らない。印は既定（false）なら書かず、欄が無ければ false と読むので形式の版は上げない。印が無くても中身のある `askedScopes`（印を足す前に書いた行）は控えた物として扱う。印だけが変わる時も行を書く（前の行は最初の送り直しで印が付く）。

## 初回の口 `POST /v1/clients/request`（2026-11-30 実装）

- [決定] 初回・トークンを失くした時に `{ "manifest": { … } }` を送る。今の `name`・`scopes`・`namespace` の形も残す。両方書けば 400 `invalidRequest`。
- 受けた時：検証（上）→ 今の宣言に `ExtensionSchemas.Replace` を当てる（`PUT …/schema` と同じ。型を変えた欄は 409 `fieldTypeChanged`、消している途中の欄は 409 `fieldBeingDeleted`。どちらも `part: "schema"` で、窓を出さない）→ 今と同じ確かめ（止めている・画面が無い・名前空間の持ち主）→ 窓の列へ。
- [決定] **トークンの無い求めは、manifest が前に許した物と同じでもいつも窓を出す**（黙って通すと、名前と exe を真似たソフトに窓なしでトークンが渡る）。
- 窓の情報（`ApiClientRequestInfo.Manifest`）に欄・メニュー・起動を載せる。窓の ViewModel は版・欄（表示名と人も直せるか）・メニューの項目（許し直しの窓の行と同じ形）・起動のコマンドライン全体（exe を引けない・ブラウザのページ・UNC なら出さない）を用意する。窓の見た目は下の「窓」。
- **書く順は行が先・宣言が後**：結果を取った時（`…/request/result`）、`AddAsync` の錠の中で今の照らし直し（同じソフトの行・名前空間の持ち主）に欄の型（`Replace` を今の宣言に当てる）を足し、通れば行を書く。行には人が許した `scopes`・求めた `askedScopes`・manifest の `menu`（窓で人が見たので別に聞き直さない）・許した起動（`launch`。[plugin-launch.md](plugin-launch.md)「控え」）を書く。合わなければ行も宣言も書かず、トークンも渡さない（404 `requestNotFound`。窓の間に型が合わなくなった・行が変わった）。
- その後に `UiCommand.ChangeExtensionSchema` で `schema.json` を書く（錠の中で `Replace`。変化の知らせ kind `extensions`）。書けなかった時はトークンは渡し、答えに `"schema": "failed"` と `"schemaCode"`（`fieldTypeChanged` など）を添える。ソフトは宣言を送り直す。
- 自分の置き場は許可のチェック無しで許す（2026-12-11）ので、承認すれば宣言を書く（前は窓で `extensions` を外すと `"schemaCode": "scopeNotGranted"`）。
- `launch` は許した時に、接続の exe と指紋と一緒に行へ控える（[plugin-launch.md](plugin-launch.md)「控え」）。
- 誤りの答え（problem+json）に `part` を出す（`ProblemAnswer.Part`。仕様書の `ProblemDetails` にも `part` を足した）。

## 窓（2026-11-30 実装）

- 「APIの利用の許可」の窓は基本と詳細の2層（2026-12-11 ユーザ判断「見出しの下の文章は不要」「許可する変更は案の形でOK」「押した時の起動は詳細として既定折り畳みに逃がして良い」「末尾は縮めてOK」）。基本（いつも見える）：見出し（初回「「{名前}」 {版} のAPI利用許可」・版が無ければ「「{名前}」のAPI利用許可」。送り直しは「…の許可の変更」。バージョンの節は無い）→ 名前の変更の枠（送り直しで名前を変えた時だけ）→ 実行ファイル（ファイル名だけ。exe が無くオリジンがあるブラウザのページはオリジン。どちらも確かめられなければ「確かめられませんでした」を注意の色で）→ 名前空間の知らせの段・起動する exe が変わった枠（警告は畳まず基本に出す。判断を左右するので上の方のまま）→ 許可する変更（変更を求めていなければ「読み取りだけを許可します。」の1行）・知らせる操作 → このソフトが置く情報（1行の要約）→ メニューに追加する項目（項目名と表示する場所だけ）→ 押した時の起動（起動できる時だけ1行）→ 前に許可した・あと1回・「詳細を見る」・「後から設定の「API」で取り消せます。」。節は manifest にその部分が無ければ出さない。
- 詳細（「詳細を見る」。既定は畳む。三角の `TriangleExpander`・Tab で寄せて Space・Enter で開ける）：実行ファイルのフルパス・オリジン（exe がある時）・ソフトの情報の置き場の名前・欄の一覧・メニューの項目ごとの渡す情報（押した時に聞く項目は「押した時に聞く事」も）・起動のコマンドの引数（実行ファイルは身元の欄と同じなので繰り返さない）。入れる物が無ければ出さない（`HasDetails`）。
- 欄：基本は「専用の欄を{n}個（うち{m}個は編集可）」の1行（編集可が0なら括弧なし）。詳細に表示名を1行ずつ並べ、`editable` の欄だけ右に「編集画面で入力できます」。チェックは無い（欄は自分の置き場の中だけで、権限を増やさない）。
- メニュー：「メニューの項目の許可」の窓と同じ部品（`Views/PluginMenuChangeView`・行は `PluginMenuChangeLines`。許しの窓は `withNeeds: false` で場所だけの行にし、渡す情報は詳細の `MenuNeedsLines`）。写さない。初回なので追加する項目だけで、見出しは「メニューに追加する項目」。並びは自分では送らず、窓全体の送りに任せる（`ScrollsOwnList="False"`。入れ子にすると内側の枠がホイールを受け取って止める。ユーザ判断 2026-12-01）。許し直しの窓は並びだけを 340 で送る。
- 起動：起動できる時だけ、基本に「メニューを押した時に、このソフトを起動します。」の1行。コマンドの引数は詳細に1つずつ並べる（`CommandLineToArgvW` と同じ分け方・引用符は見せる形のまま・`Chmonos.App/ViewModels/CommandLineSplitter`。引数の途中では折り返さない。「-Store」の「-」の後で切れて読み違えたため。ユーザ判断 2026-12-01）。`launch` を書いたが起動できない行（exe を引けない・ブラウザのページ・UNC）は、基本にも何も出さない（前の「自分で起動してから使ってください」の文は無くした）。
- 大きさ：幅 520 のまま。ボタンの上までを1つの縦の送りに入れ、ボタンは送りの外に固定（項目32個・欄64個でも押せる）。高さは作業領域の 8 割まで（`DialogFit.Prepare` の `heightShare`）。
- 送り直しの窓（`ApiClientRequestInfo.Change` がある時。2026-11-30 実装）：見出しは「「{名前}」 {版} の許可の変更」。変わった所だけを出す：増えた書き込み・見張りだけをチェックで並べ（前から許している種類は「許可済み：…」の1行。増えた種類が無ければ出さない）、増えた書き込みが無ければ「許可する変更」の節ごと出さない（「読み取りだけを許可します」は嘘になる）。欄の節は出さない（聞かない）。名前空間は変えた時だけ（知らせの段も）。名前は変えた時だけ枠の中の「名前」に「旧 → 新」（見出しは前の名前）。メニューは前の宣言との違い（追加する・変わる・なくなる）。起動は増えた・変わった時だけで、exe が違えば枠に「前に許可した実行ファイル」と「今の実行ファイル」を並べる。「前に許可したソフトです。」は出さない（トークンは置き換わらない）。最後に「ほかは前に許可したままです。」。実行ファイルはいつも出す（どのソフトかを見分ける所）。
- 場面（ViewShot）：`api-client-approval-manifest`（初回）・`-manifest-details`（詳細を開いた）・`-many`／`-many-end`／`-many-details`（項目32個・欄64個・狭い画面の8割の上と下・詳細を開いた下）・`-launch`・`-launch-unavailable`・`-moved`（名前空間の知らせと一緒）・`-update`（送り直し：増えた種類2つ・メニューの足す／変わる／なくなる・起動の exe が変わった）・`-rename`（名前だけ）・`-rename-mixed`（長い名前と権限）。名前空間・読み取りだけ・exe の確かめられない求めと詳細を開いた `api-client-approval-details` は Scenes.Dialogs.cs。

## 送り直しの口 `PUT /v1/clients/me/manifest`（2026-11-30 実装）

- [決定] 2回目から、トークン付きで 初回と同じく `{ "manifest": … }` で包んで送る（[決定] 配る前の 2026-12-01。Gemini の点検 P3：ソフトが同じ manifest を初回と2回目で同じ形で送れ、取り違えない。包みの外は後から足す余地。包まない形は 400 `invalidRequest`）。古い1本のトークンは 403 `clientTokenRequired`。トークンなしの再送を黙って通すと、窓なしでトークンを渡す穴になる（だから初回の口はいつも窓）。
- [決定]（ユーザ判断 2026-12-15）送り直しの接続の exe と、トークンの行の `exePath`（同じソフトかの見分け。起動の exe とは別）が両方分かって違えば、何も書かず窓も出さずに 409 `otherProgram`（「このトークンは別のソフトの物です。…」）。求める時は名前・exe・オリジンで行を分けるのに、送り直しはトークンだけで行を決めるため、同じ名前の別のソフトが控えのファイルから相手のトークンを読んで送ると、相手の登録を書き換えていた（減る所は聞かずに）。exe を引けない（null）・ブラウザのページ（オリジンの行）は今のまま。大小文字は分けない（`ApiClientRecord.IsSame` と同じ）。ソフトを更新して置き場所が変わった時もこれで断り、SDK が求め直して窓で聞く。名前空間を持つソフトは同じ名前で exe が違う求め直し（`Moved`。[local-api-extensions.md](local-api-extensions.md)「名前空間の取り合い」）になり、許すと前の行を置き換え、前のトークンは 401（SDK が控えから捨てる）。名前空間の無いソフトは、窓で前の行の場所と並べて［置き換えて許可］か［別のソフトとして許可］を人が選ぶ（2026-12-16・[api-clients.md](api-clients.md)「同じ名前のソフト」）。置き換えれば前のトークンは 401、別のソフトなら行を分けて「〇〇 2」と番号を振る（前のトークンは控えに残り、つなぐたびに `otherProgram` で飛ばす）。
- 受けた時：検証（上。`name` も初回と同じ決まり）→ exe の見分け（上の `otherProgram`）→ 欄の宣言を今の宣言に当てる（409 `fieldTypeChanged`・`fieldBeingDeleted`、`part: "schema"`。全体を受けず窓も出さない）→ 保存先を運んでいる間なら 503 `storeBusy` → 比べ（下の表）。
- 聞かない時は、`api-clients.json` の錠の中で今のファイルの行と比べ直し、やはり聞かないなら行（`scopes` は今許している物から「前に求めていて今回求めなくなった種類」だけを外す。求めていないのに許している種類〔人が設定で後から許した物〕は残す〔ユーザが手で変えた設定を消さない。ユーザ判断 2026-11-30〕・`askedScopes` は manifest のとおりに書き印を付ける〔「askedScopes」〕・`menu`・`namespace`）を書き、続けて欄の宣言を書く（行が先・宣言が後。同じなら書かず知らせない）。200 `approved`。錠の中で聞く変更が見えたら（索引が古かった・間に人が設定で外した）聞く道へ。
- 聞く時：止めている 403 `requestBlocked`・画面が無い 503 `approvalUnavailable`・名前空間が名前の違うソフト／同じ名前の別の行のもの 409 `namespaceTaken`（送り直しでは別の行を置き換えない [仮]）・名前を変えるなら、新しい名前で止めている 403 `requestBlocked`・新しい名前が同じ exe（オリジン）の別の行と重なる 409 `nameTaken`（`part: "name"`。同じソフトの行が2つになり、次の求め直しが両方を置き換えるため [仮]）・列が溢れた 429。通れば許しの窓の列に入れ（ソフトごとに1つ。窓を出す前なら差し替え）、202 `pending`。許すまでは前の内容のまま全部を保つ。
- 窓の中身は窓を出す直前のファイルの行で作る（索引は見張りが読み直すまで古い）。許したら錠の中で、その行と比べに使う部分（名前・種類・求めた種類・メニュー・名前空間・exe・オリジン・起動）が同じか・名前空間の持ち主・欄の型・新しい名前の重なりを照らし、合えば行を書いて宣言を書く。合わなければ書かない（状態は `denied` [仮]。ソフトは送り直せば今の違いで聞かれる）。拒否・閉じた・聞けなかったは前のまま。拒否の数え方は今と同じ（マウスの［拒否］だけ数え、許すと0に戻す）。
- `GET /v1/clients/me/manifest`：`state`（`approved`・`pending`・`denied`・`approvalUnavailable`〔列で窓を出す番に画面が閉じていた。拒否にしない〕。起動の間だけ覚える）・今の `scopes`（`read` を含む）・`askedScopes`・`namespace`・`menu`・欄を書けなければ `schema: "failed"` と `schemaCode`。

| 変わった所 | 窓 | 扱い |
|---|---|---|
| 何も変わらない | 出さない | 200。行も宣言も書かない（起動のたびに送ってよい） |
| 減るだけ（種類・メニューの項目・`launch` をやめた・`namespace` を外した） | 出さない | 聞かずに書く。外した名前空間は持ち主の記録に取り消した日時 |
| 欄だけ（足した・表示名や並び） | 出さない | 今の `PUT …/schema` と同じ。外した欄は値を残して隠す |
| 型を変えた欄・消している途中の欄 | 出さない | 409。全体を受けない |
| 種類が増えた | 出す | 増えた種類だけをチェックで。外された種類は `askedScopes` に残るので次から聞かない |
| メニューの項目が増えた・変わった | 出す | 追加する・変わる・なくなる |
| `launch` が増えた・`args` が変わった・exe が起動の控えと違う | 出す | 起動の節。起動できない行（オリジン・exe を引けない・UNC）では比べない。行の `exePath` と違えば先に 409 `otherProgram` なので、exe の違いで聞くのは行の `exePath` が null の行（と前に起動の exe だけを許し直した行） |
| `namespace` を変えた・新しく名乗った | 出す | 名前空間の知らせの段（`Left` なら残った情報の件数） |
| `name` を変えた（[決定] ユーザ判断 2026-12-01。前は 409 `nameChanged`） | 出す | 名前の節に「旧 → 新」。見出し・拒否の数え方は前の名前。許すと下の「名前の変更」 |
| 増えると減るが混ざる | 出す | 窓には増えた・変わった所だけ。許せば全部、拒否なら全部前のまま |

- 名前の変更（Gemini の点検 P1：前の 409 は request で求め直させたが、名前空間を持つソフトは名前が違うと `Held` で断られ、人が前の許可を取り消すまで名前を変えられなかった）。トークンで本人と分かるこの口だけで受け、request の口は今のまま（名前が違えば別のソフト。黙って通すと別の台本にトークンが渡る）。経緯と [仮] の理由は [history/plugin-rename-2026-12-01.md](../history/plugin-rename-2026-12-01.md)。許したら：
  - `api-clients.json` の錠の中で行の `name` を変える。今持つ名前空間の `namespaceOwners[].name` は `Track` が行から書き直す。手放した名前空間の記録（`releasedAt` 付き）は変えない（その時の名前の記録で、照らすのは exe とオリジン）。
  - 拒否の記録は書き換えず、前の名前と新しい名前の両方を消す（許した時は0に戻す。新しい名前の記録が残ると、許したばかりの行が止まり得る）。
  - 持っている名前空間の宣言の `software` が前の名前なら新しい名前にする（manifest に schema が無い・置き場を外した行でも。宣言の錠〔`ExtensionRepository.ChangeSchemaAsync`〕は行の錠〔`JsonFileStore.TryUpdateAsync`〕と別の `SemaphoreSlim` で、入れ子にすると固まり得るので、行の後に書く。書けなくても行は戻さずログに残す）。違う名前（引き継いだ前の持ち主の宣言）は変えない。
  - 変えないもの：窓の列・メニュー・出来事の列（行の ID で引く）、待っている request（その時の名前のまま）、ログ。

- 起動の比べは行に控えた起動（引数と exe）と送り直しの接続の exe で行う（[plugin-launch.md](plugin-launch.md)「送り直しの比べ」）。
- [決定] 個々の口（`PUT …/schema`・`PUT /v1/plugin/menu`）は残す。正は「後に書いた方」。manifest を丸ごとは控えない。行を書いた送り直し（聞かずに・許した後とも）は、まだ窓を出していない同じソフトの送り直しと、menu があれば `PUT /v1/plugin/menu` の聞き直しを取り下げる（メニューの口で同じ宣言が来た時と同じ。残すと古い宣言が後で許されて勝つ）。
- 欄の宣言を書く所は何を投げても受け、その求めだけ `schema: "failed"`・`schemaCode: "writeFailed"` で答える（窓の列の中でも呼ぶので、投げると列が止まり後の求めが全部 pending のまま残る）。ログは名前・名前空間・例外の種類だけ。列で待つ間に聞く所が無くなった送り直しも、書けなければ `denied` にする（pending のまま残さない）。
- 起動の流れは [plugin-launch.md](plugin-launch.md)。

## コード

`Chmonos.Api/PluginManifests.cs`（`PluginManifest`・`PluginManifests.Check`）・`ApiClientEndpoints.CheckRequest`・`Chmonos.Query/QueryException.cs`（`Part`）・`Chmonos.Core/Models/ApiClients.cs`（`ApiClientRecord.AskedScopes`）。
`ApiClientEndpoints`（request の manifest・結果を取った後の `WriteSchemaAsync`）・`ApiClientBook.AddAsync`（欄の型の照らし直し）・`ApiOpenApi.AddProblemPart`・`Chmonos.App/ViewModels/ApiClientApprovalViewModel.cs`（`Version`・`Fields`・`MenuLines`・`LaunchCommandLine`・`LaunchText`）・`Views/ApiClientApprovalDialog.xaml`・`Views/PluginMenuChangeView.xaml`（メニューの節の共通の部品）・`Services/DialogFit.cs`（`heightShare`）。
試験 `PluginManifestTests`（正しい形・各欄の誤り・全体を受けない・今の口と同じ誤りの名前）・`ApiClientAskedScopesTests`（読み書き・null を空・控えた印・書き出しに入らない）・
`ApiClientManifestRequestTests`（許すと行と宣言を書く・置き場を外す・トークンの無い送り直しはいつも窓・両方の形は 400・`part`・409 の2つ・窓の間の型の変化と行の変化・仕様書）・`ApiApprovalManifestTests`（App。窓の節の中身・節を出す条件と文言・2つの窓が同じメニューの部品で同じ中身を出す・送り直しの窓は変わった所だけ）。
送り直し：`Chmonos.Api/PluginManifestUpdates.cs`（`PluginManifestChange`・`Compare`・`Apply`・`SameState`）・`ApiClientBook.WriteManifestAsync`（錠の中の比べ直しと持ち主の記録）・`NameTaken`・`LoadRow`・`ApiClientRequests.ApplyQuietlyAsync`・`SubmitManifest`・`AskManifestAsync`・`WriteSchema`・`RenameSchemaSoftware`（`ApiHost` が渡す）・`ApiClientEndpoints`（`ManifestPath`・`WriteManifestSchemaAsync`・`RenameSchemaSoftwareAsync`）・`Chmonos.Query` の `ClientManifestAnswer`。
試験 `ApiClientSameNameTests`（同じ名前で exe が違う求めの窓の中身・置き換え・番号・名前の変更で振り直す・版）・`ApiClientManifestUpdateTests`（表の各行・混ざった変更と拒否・askedScopes と空の古い行・設定で許した種類を残す〔読むだけで許した行も〕・列で待つ間に書けない・宣言を書く所の例外・メニューの聞き直しの取り下げ・窓の間に行が変わる・錠の中の比べ直し・409・行と違う exe の `otherProgram`〔exe が分からない時・大小文字は今まで通り〕・名前の変更〔窓・許す・拒否・混ざる・次は聞かない・止め・重なりと錠の中の見直し・request の口は今のまま・変えた後の新しい名前の求め直しは置き換え・宣言の無い名前空間〕・403／503・仕様書）・`PluginManifestCompareTests`（起動の行・名前空間をやめる・menu の無い manifest）。

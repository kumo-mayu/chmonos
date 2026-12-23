# API（開発者向け）

<!-- nav:top -->
[← 目次へ](README.md)
<!-- /nav:top -->

この章の機能は v1.2.0 から使えます。

ほかのアプリや自作のツールから、Chmonos のデータを HTTP で読めるようにする機能です。プログラムを書く人に向けた機能で、ふだんの整理には使いません。

- はじめは読むだけです。設定で許すとお気に入り・ユーザータグ・属性・メモなどを変えられます（[データを変える](#データを変える)）。BOOTH に問い合わせることはありません。
- 同じ PC の中（`127.0.0.1`）からだけ使えます。
- 答えは JSON です。名前の付け方や意味は変えない約束で、大きく変えるときは URL の `/v1/` を上げます。

## 使う前に

API が返す BOOTH の商品の情報（商品名・説明文・画像など）の権利は、それぞれの作者にあります。自分で使うための機能なので、取り出した情報を他の人に渡したり、公開したりしないでください。購入したファイルの扱いは各ショップの利用規約に従ってください。

## 使えるようにする

1. 設定の「API」を開き、「APIを使う」をオンにします。すぐに待ち受けを始め、「状態」に「ポート 39847 で動いています。」と表示されます。
2. ブラウザで `http://127.0.0.1:39847/v1/health` を開きます。`"status":"ok"` と表示されれば動いています。

API は Chmonos と一緒に動き、Chmonos を閉じると止まります。「APIを使う」をオフにしたときも、すぐに止まります。Chmonos でデータを変えると、API は数秒以内に読み直します。取り込みの間は終わるまで前の答えを返します。

ポートは既定で `39847` です。「待ち受けられませんでした」と表示されたときは、ほかのアプリがそのポートを使っています。設定の「API」の「ポート」を変えるとその場で新しいポートで待ち受けます。

### ウィンドウを表示せずに動かす

ウィンドウを開かずに API を使いたいときは、`Chmonos.exe --headless` で起動します。ショートカットの「リンク先」の末尾に ` --headless` を足しておくと便利です。

- 動いている間はタスクバーの通知領域に Chmonos のアイコンが表示されます。右クリックして「Chmonosを開く」でウィンドウを開き、「終了」で終えます。
- 開いたウィンドウを閉じても Chmonos は通知領域で動き続けます。
- （v1.2.0 から）動いている間に Chmonos をふつうに起動してもウィンドウが開きます。
- 「APIを使う」がオフのままだと API は待ち受けません。
- 先に一度ふつうに起動して、データの保存先を決めておいてください。
- 設定の「API」の「ウィンドウを表示せずに起動したとき、監視フォルダの新しいファイルと前回の続きを取り込む」をオンにすると、起動したときに取り込みを始めます。

## トークンを付けて問い合わせる

API はトークンを付けた問い合わせにだけ答えます。トークンはデータの保存先にある `api.json` の `token` です。保存先は設定の「データ」の「エクスプローラで開く」で開けます。

```powershell
$api = Get-Content "$env:LOCALAPPDATA\Chmonos\api.json" -Raw | ConvertFrom-Json
Invoke-RestMethod "http://127.0.0.1:$($api.port)/v1/items?limit=5" -Headers @{ Authorization = "Bearer $($api.token)" }
```

- `/v1/health`・`/v1/version`・`/v1/openapi.json` はトークンなしで答えます（次のバージョンから、許可を求める `/v1/clients/request`・`/v1/clients/request/result` も）。
- トークンは起動のたびには変わりません。漏れたかもしれないときは、設定の「API」の「トークン」の「作り直す」を押します。今のトークンは使えなくなるので、ツールには `api.json` から読み直させてください。
- `api.json` はバックアップの書き出しには入りません。

### 動いている Chmonos を探す（次のバージョンから）

保存先を変えている人や、Chmonos を2つ以上動かしている人に向けたツールでは、`api.json` の場所を決め打ちせずに探せます。動いている Chmonos は、それぞれ `%LOCALAPPDATA%\Chmonos.Shared\running\` に `<プロセスの番号>.json` を置きます。

```json
{
  "processId": 12345,
  "startedAt": "2026-11-11T09:00:00.12+09:00",
  "storeRoot": "D:\\Chmonos",
  "port": 39847,
  "apiFile": "D:\\Chmonos\\api.json",
  "exePath": "C:\\Tools\\Chmonos\\Chmonos.exe",
  "version": "1.3.0",
  "headless": false
}
```

- トークンはここにはありません。`apiFile` の `api.json` から読みます。
- `port` が `null` のときは API が止まっています（「APIを使う」がオフ・ポートが使われていて待ち受けられなかった）。
- Chmonos を閉じると消えます。Chmonos が落ちたときは残ることがあるので、`processId` のプロセスが動いていて、始まった時刻が `startedAt` と1秒以内かを確認してから使います。残った物は、次に Chmonos を起動したときに片付きます。
- 2つ以上あるときは `storeRoot` で選びます。

```powershell
$running = Get-ChildItem "$env:LOCALAPPDATA\Chmonos.Shared\running\*.json" | ForEach-Object { Get-Content $_ -Raw | ConvertFrom-Json } |
  Where-Object {
    $p = Get-Process -Id $_.processId -ErrorAction SilentlyContinue
    $p -and [math]::Abs(($p.StartTime - ([datetimeoffset]$_.startedAt).LocalDateTime).TotalSeconds) -le 1
  }
$one = $running | Where-Object port | Select-Object -First 1
$api = Get-Content $one.apiFile -Raw | ConvertFrom-Json
Invoke-RestMethod "http://127.0.0.1:$($one.port)/v1/version" -Headers @{ Authorization = "Bearer $($api.token)" }
```

### ソフトごとに許可を求める（次のバージョンから）

ツールが `api.json` を読まずに、自分だけのトークンを受け取る方法です。ツールが許可を求めると、Chmonos の画面に「APIの利用の許可」のウィンドウが開き、使う人が［許可］か［拒否］を選びます。許可したときだけ、そのツールにトークンを1回だけ返します。

1. `POST /v1/clients/request` に、ツールの名前と、変えたいデータの種類を送ります（トークンは要りません）。答えの `requestId` を覚えておきます。
2. `POST /v1/clients/request/result` に `requestId` を送り、結果を受け取ります。`wait` に秒（30まで）を書くと、決まるまでその秒数だけ待ちます。`state` が `pending` の間は送り直します。
3. `state` が `approved` なら `token` がトークンです。この答えは1回だけで、次からは `delivered`（トークンなし）になります。なくしたときは、もう一度許可を求めます。`denied` なら拒否されました。（次のバージョンから）待っている間に Chmonos の画面が閉じられると `approvalUnavailable` になります。画面を開いてから、もう一度求めてください。

（次のバージョンから）`namespace` で名前空間を名乗ると、ウィンドウの「ソフトの情報の置き場」に出ます。次の時は、ウィンドウの中に知らせが出ます。

- 前に許可した同じ名前のツールが、別の場所の実行ファイル（ブラウザのページなら別のオリジン）から求めた：前と今の場所を並べます。入れ直したのなら［許可］を押すと、前の許可と置き換わり、情報はそのまま使えます。前のトークンは使えなくなります。
- 許可を取り消したツールの情報が残る名前空間を、別のツールが名乗った：前のツール（名前・場所・取り消した日）と情報の件数を出します。［許可］を押すと、残っている情報をこのツールが読み書きできます。前のツールが分からない時（別の PC から戻した時など）は「前のソフトを確認できません。」と出ます。

```powershell
$base = "http://127.0.0.1:39847"
$ask = Invoke-RestMethod "$base/v1/clients/request" -Method Post -ContentType "application/json" `
  -Body (@{ name = "My Organizer"; scopes = @("edit") } | ConvertTo-Json)
do {
  $result = Invoke-RestMethod "$base/v1/clients/request/result" -Method Post -ContentType "application/json" `
    -Body (@{ requestId = $ask.requestId; wait = 25 } | ConvertTo-Json)
} while ($result.state -eq "pending")
if ($result.state -eq "approved") {
  Invoke-RestMethod "$base/v1/clients/me" -Headers @{ Authorization = "Bearer $($result.token)" }
}
```

- データを読むのは、許可されたツールならいつでもできます。`scopes` は変えたいデータの種類で、ウィンドウで使う人が外すこともあります。何が許されたかは `GET /v1/clients/me` で分かります。

  | 名前 | 変えられるもの |
  |---|---|
  | `edit` | お気に入り・非表示・「使った」の記録・通知の既読・ユーザータグ・属性・メモ・対応アバター・共通素体・ファイルのバリエーション・保存した検索 |
  | `organize` | 改変、ユーザータグと属性の名前・まとめる・削除・並び |
  | `unity` | Unity へ送る・止める |
  | `open` | Chmonos の画面で表示する・エクスプローラで開く |
  | `watch` | 画面の操作を知る（[画面の操作を知る](#画面の操作を知る次のバージョンから)） |

  `namespace` で名乗った自分の置き場（ソフトの情報）は、許可されたツールならいつでも書けます。`scopes` に入れる物はありません。

- 許可したツールは、設定の「API」の「つないでいるソフト」に並びます。変えられる種類を後から変えたり、許可を取り消したりできます。ソフトが書いた情報の量も出て、「情報を消す」で消せます。許可を取り消しても情報は残るので、残っている間は消すための行が並びます（次のバージョンから）。
- （次のバージョンから）`namespace` を名乗らないツールが、前に許可した同じ名前のツールとは別の場所の実行ファイルから求めると、ウィンドウに前と今の場所が並び、ボタンが［置き換えて許可］［別のソフトとして許可］［拒否］になります。ツールを移動・更新したのなら［置き換えて許可］を押します。前の許可は取り消され、前のトークンは使えなくなります。別のツールなら［別のソフトとして許可］を押すと、「つないでいるソフト」に「My Organizer 2」のように番号を付けて並びます。前のツールが2つ以上ある時は、置き換えるツールを選びます。
- （次のバージョンから）「つないでいるソフト」の行には、manifest の `version` と実行ファイルの場所も出ます。
- （次のバージョンから）ウィンドウで「拒否」を続けて3回押したツールは止めます。止めたツールが許可を求めると、ウィンドウを開かずにすぐ断ります（`403`・`requestBlocked`）。
  止めたツールは設定の「API」の「止めているソフト」に並び、「止めを外す」でまた求められるようになります。一度許可すると、拒否の回数は0に戻ります。数えるのはマウスで「拒否」をクリックしたときだけです。キーボードで押したときや、ウィンドウを閉じただけのときは数えません。
  止めるまでの回数は同じ所で変えられます。0にすると止めません。
- Chmonos のウィンドウを開いていないとき（`--headless` で動かしているとき）は、すぐに断ります（`503`・`approvalUnavailable`）。ウィンドウを開いてから、もう一度求めてください。
- Web ページから求めるときは、そのページのオリジンを「許可するオリジン」に追加しておきます。
- 今までの `api.json` のトークンも、これまでどおり使えます。ただし、ファイルのバリエーション・保存した検索・ユーザータグと属性の整理は、許可を受けたツールだけが変えられます（次のバージョンから）。

#### まとめて送る（manifest）（次のバージョンから）

名前・名前空間・変えたいデータの種類・情報の欄・メニューの項目を1つの JSON にまとめて、`POST /v1/clients/request` に `{ "manifest": { … } }` で送れます。許可されると、Chmonos が欄（`PUT /v1/extensions/{ns}/schema` と同じ物）とメニューの項目（`PUT /v1/plugin/menu` と同じ物）も一緒に書くので、ツールが送り直す必要はありません。

```json
{ "manifest": {
    "manifestVersion": 1, "name": "My Organizer", "version": "0.4.0", "namespace": "my-organizer",
    "scopes": ["edit"],
    "schema": { "label": "My Organizer", "fields": [ { "key": "fitsWell", "label": "よく合う", "type": "bool", "editable": true } ] },
    "menu": { "items": [ { "id": "preview", "label": "プレビュー", "where": ["item"], "needs": ["itemId"] } ] } } }
```

- `manifestVersion` は必須で、今は `1` です。`name`・`scopes`・`namespace` は manifest の中に書きます（外にも書くと `400`）。
- どこか1つでも合わないと、何も受け付けません。答えの `part` に、どの欄が合わないかが入ります（例：`"code": "invalidLabel", "part": "menu"`）。
- 欄の型を前と変えた時は `409`・`fieldTypeChanged`、値ごと消している途中の欄がある時は `409`・`fieldBeingDeleted` で、ウィンドウを開きません。
- 前に許可されたツールが同じ manifest を送り直しても、トークンを持たずに求めるといつもウィンドウが開きます。
- 欄だけ書けなかった時（ウィンドウで「ソフトの情報の置き場」を外された時など）は、トークンは渡し、結果に `"schema": "failed"` と理由の `schemaCode` が入ります。
- 許可のウィンドウには、いつもの内容に加えて、見出しにバージョン、「このソフトが置く情報」（欄の数）、「メニューに追加する項目」（項目名と表示する場所）、「押した時の起動」が並びます。実行ファイルの場所・欄の名前（`editable` の欄には「編集画面で入力できます」）・項目ごとに渡す情報・起動するコマンドの引数（`pwsh.exe` などでは台本の場所まで）は、「詳細を見る」を開くと見えます。実行ファイルを確認できない時やブラウザのページからの時は、「押した時の起動」は出ません。
- 項目や欄が多くても、ウィンドウは画面の高さの8割までで、中を縦にスクロールできます。［許可］と［拒否］はいつも下に見えています。

#### 2回目からは送り直す（次のバージョンから）

許可を受けた後は、受け取ったトークンを付けて `PUT /v1/clients/me/manifest` に 許可を求めた時と同じ `{ "manifest": … }` の形で manifest を送ります。起動のたびに送って構いません。

- 何も変わらない時・減るだけの時（種類を求めなくなった・メニューの項目を消した・`namespace` を外した）・欄だけを変えた時は、ウィンドウを開かずにそのまま効き、`200` と `"state": "approved"` が返ります。
- 種類が増えた・メニューの項目が増えたか変わった・`namespace` を変えた・（次のバージョンから）`launch` を足したか変えた・`name` を変えた時だけ、ウィンドウが開きます。ウィンドウには変わった所だけが並び、「ほかは前に許可したままです。」と出ます。答えは `202` と `"state": "pending"` で、許可されるまでは前の内容のまま全部を使います。結果は `GET /v1/clients/me/manifest` の `state`（`approved`・`pending`・`denied`。（次のバージョンから）画面が閉じていて聞けなかった時は `approvalUnavailable`）で分かります。
- ウィンドウでチェックを外された種類は、同じ manifest を送り直しても聞き直しません。もう一度使いたい時は、設定の「API」の「つないでいるソフト」で許可してもらいます。設定で許可された種類は、manifest に書いていなくても送り直しで外れません（manifest から外した種類だけが外れます）。
- 欄の型を変えた時・値ごと消している途中の欄が残っている時は `409`（`fieldTypeChanged`・`fieldBeingDeleted`）で、ほかの部分も受け付けません。消す時は、先に manifest から欄を外してください。
- `name` を変えた時は、ウィンドウの「名前」に前の名前と新しい名前が並び、許可されると名前が変わります。トークンはそのまま使えます。名前を変える時は、`POST /v1/clients/request` で許可を求め直さず、このように送り直してください（許可を求め直すと別のツールとして扱われ、名前空間が使えません）。
- `PUT /v1/extensions/{ns}/schema` や `PUT /v1/plugin/menu` で個別に変えた後に manifest を送ると、manifest の内容で上書きされます。manifest を使う時は、個別の送り方と混ぜないでください。

#### 押した時に起動してもらう（次のバージョンから）

manifest に `"launch": { "args": ["--from-chmonos"] }` を書いて許可されると、メニューの項目を押した時にツールが動いていなければ、Chmonos がツールを起動します。起動するのは、許可を求めた時に Chmonos が確認した実行ファイルです。`args` には実行ファイルの名前を書きません。

- 許可された時に、Chmonos は実行ファイルの場所と中身（SHA-256 と大きさ）を控えます。中身が変わると、押しても起動しません。ツールを更新した時は、一度ツールを自分で起動して `PUT /v1/clients/me/manifest` を送ってください。同じ場所の実行ファイルから送れば、ウィンドウを開かずに控えが新しくなります。PowerShell（`pwsh.exe`）や Python（`python.exe`）で動かすツールは、ツール自身を変えていなくても、PowerShell や Python を更新すると同じ事が起きます。
- `launch` を足した時・`args` を変えた時・別の場所の実行ファイルから送った時は、ウィンドウが開きます。`launch` を外すと、ウィンドウを開かずに起動しなくなります。
- ブラウザのページから求めた時・実行ファイルを確認できない時・ネットワークの共有（`\\` で始まる場所）にある時は、起動できません。manifest はそのまま受け付け、答えに `"launch": "unavailable"` が入ります。
- 起動を許された後は、答えの `launch` が `"enabled"` になります。Chmonos の設定で起動だけを外されると `"removed"` になり、同じ manifest を送り直しても戻りません（`GET /v1/clients/me/manifest` でも分かります）。
- 起動したツールが最初に `GET /v1/plugin/events` で取りに来た時に、押した項目の出来事が届きます。30秒経っても取りに来ない時は届きません。起動を待っている間にもう一度押しても、2つ目は送りません。
- 起動する前に、そのツールの列に残っていた古い出来事は捨てます（答えの `dropped` に捨てた数が入ります）。前に押した操作が、起動の後に走らないためです。
- ツールが終わる時は、トークンを付けて `POST /v1/plugin/bye` を送ってください。送らないと、終わってから60秒は動いているとみなされ、その間に押しても起動しません。
- 設定の「API」の「つないでいるソフト」で「起動を外す」を押すと、メニューを押してもそのツールを起動しなくなります（次のバージョンから）。ツールが同じ `launch` を送り直しても、ウィンドウは開かず、外したままです。`args` や実行ファイルが変わった時はウィンドウが開き、許可すると、また起動するようになります。
- 起動を許したツールは、動いていなくてもメニューの項目が灰色になりません。項目にマウスを合わせると「押すと（ツールの名前）を起動します。」と出ます。押した後は、ウィンドウの下のバーに「起動しています…」、届くと「送りました。」と出ます。
- Chmonos を管理者として実行している時と、ウィンドウを開かずに動かしている時は、起動しません。
- 同じツールが2つ動かないようにするのは、ツールの側で行ってください。Chmonos は、自分が起動したツールがまだ動いている間は、もう一度起動しません。起動したツールは、Chmonos を閉じても止めません。

## 主な URL

すべての URL と答えの形は仕様書 `/v1/openapi.json`（OpenAPI）にあります。多くの言語でここから問い合わせのコードを作れます。

| URL | 答え |
|---|---|
| `GET /v1/items`・`GET /v1/items/{id}` | 商品の一覧・商品1件 |
| `POST /v1/search` | 式で検索した商品 |
| `POST /v1/search/facets` | 検索の結果の中での、カテゴリ・対応アバターなどの件数。（次のバージョンから）ソフトの情報の欄も数えられます（下の「件数を数える欄」） |
| `GET /v1/search/conditions` | 検索の式に使える条件の種類 |
| `GET /v1/avatars`・`GET /v1/avatar-bases` | アバター・共通素体 |
| （次のバージョンから）`GET /v1/stats` | 統計の画面と同じ数字（使った金額・ディスクの使用量・重複しているファイル・カテゴリやアバターごとの件数など）。非表示の商品を数えないときは `?includeHidden=false`。数字は取り込んだときの記録から出すので、ファイルを調べ直しません |
| `GET /v1/files/lookup?path=…` | ファイルの場所からどの商品の物かを引く（`?hash=` でも引ける） |
| `GET /v1/unitypackages?avatar=…` | 手元の unitypackage（対応アバターで絞れる） |
| `GET /v1/user-tags`・`/v1/attributes`・`/v1/categories`・`/v1/shops` | タグ・属性・カテゴリ・ショップと件数 |
| `GET /v1/modifications`・`/v1/notifications` | 改変・通知 |
| `GET /v1/changes`・`GET /v1/events` | 変わったこと（下の「変わったことを知る」） |
| （v1.2.0 から）`GET /v1/items/{id}/description` | 商品の説明文（短い説明・見出しごとの文・表示用の HTML） |
| （v1.2.0 から）`GET /v1/images/{商品ID}/{名前}?format=png&size=256` | 画像を PNG か JPEG にして、長い辺を縮めて返す（下の「画像の形式と大きさ」） |
| （次のバージョンから）`GET /v1/recent` | 「最近」の記録。商品ごとに、取り込んだ日時（`addedAt`）・Unity へ送った日時（`usedAt`）・商品ページを開いた日時（`viewedAt`）。商品 ID の順で、続きは答えの `nextCursor` を `cursor` に入れて取ります |
| （次のバージョンから）`GET /v1/folders` | 商品として登録したフォルダを、全部の商品から場所の順に。見つからなくなったフォルダは `state` が `missing` です（取り込みのときに見た結果で、問い合わせのたびには確認しません）。続きは `/v1/recent` と同じく `cursor` で取ります |
| （次のバージョンから）`GET /v1/excluded` | 管理から外したファイル（ハッシュ・外したときの場所・日時・どの画面で外したか）。どの画面で外したかは `source` に `resolve`（未特定の画面で1つ）・`resolveArchive`（元の zip ごと）・`resolveBulk`（まとめて）・`folderView`（フォルダビュー）のどれかで入り、ほかは `other`、記録が無いときは `null` です。設定の「除外したファイル」と同じ新しい順です。元に戻すのは Chmonos の画面で行います。続きは `cursor` で取ります |
| （次のバージョンから）`GET /v1/unresolved` | 商品が決まっていないファイル（ハッシュ・場所・大きさ・日時・手掛かりから出た候補の商品 ID・BOOTH に無かった記録）。zip の中のファイル名の一覧は含みません。商品を決めるのは Chmonos の画面で行います。続きは `cursor` で取ります |
| （次のバージョンから）`GET /v1/conversion-pairs` | 「アバターの管理」の「変換」で追加した組（元 → 先・使うツール・メモ）。元と先はアバターの商品 ID（`avatarId`）か共通素体の名前（`baseName`）のどちらかです。追加した順に並びます。組を足す・外すのは Chmonos の画面で行います。続きは `cursor` で取ります |
| （次のバージョンから）`GET /v1/extensions`・`GET /v1/extensions/{ns}` | ソフトが宣言した情報の欄。名前空間・表示名・ソフトの名前・欄が入ります。どの許しでも読めます |
| （次のバージョンから）`PUT /v1/extensions/{ns}/schema` | 自分のソフトの情報の欄を宣言します（丸ごと置き換え）。許しを求める時に `namespace` で名前空間を名乗り、`extensions` を許された時だけ使えます。宣言から外した欄の値は残り、隠れます。外した欄を違う型で宣言し直すと 409 で断ります |
| （次のバージョンから）`/v1/items/{id}/extensions/{ns}`・`/v1/modifications/{id}/extensions/{ns}`・`/v1/files/{ハッシュ}/extensions/{ns}`・`/v1/shops/{鍵}/extensions/{ns}`・`/v1/extensions/{ns}/data` | 商品・改変・ファイル・ショップ・ソフト全体に置いた情報の値です。`GET` はどの許しでも読めます。`PUT`（宣言した欄を丸ごと）・`PATCH`（名指しした欄だけ。`null` で消す）・`DELETE`（全部消す）は名前空間の持ち主だけです。本文は `{ "values": { 欄: 値 } }` です。宣言に無い欄は 400 `unknownField`、型の合わない値は 400 `invalidValue` で断ります。答えの `ETag` を `If-Match` に付けると、読んだ後に変わっていた時は 412 で断ります。宣言から外した欄の値は `PUT` でも残り、持ち主は `?include=hidden` で読めます。商品の ID を付け替えると値も移り、商品や改変を外すと値も消えます |
| （次のバージョンから）`DELETE /v1/extensions/{ns}/fields/{欄}` | 欄を、置いた値ごと消します。持ち主のソフトだけが使えます。消せるのは宣言から外した欄だけで、宣言にまだある欄は 409 `fieldStillDeclared` で断ります。先に宣言から外してください。受け付けると 202 を返し、値は裏で消します。途中でアプリを閉じても、次の起動で続きを消します。消し終えるまでは、その欄への書き込みと宣言し直しを 409 `fieldBeingDeleted` で断ります。消し終えると、違う型でも宣言し直せます。メモ欄は消えません |
| （次のバージョンから）`POST /v1/extensions/{ns}/batch` | 値をまとめて書きます。1回に200件までで、名前空間の持ち主だけが使えます。本文は `{ "entries": [ { "target": "items", "key": "商品ID", "mode": "patch", "values": { 欄: 値 } } ] }` です。`target` は `items`・`modifications`・`files`・`shops`・`global`、`mode` は `patch`（省いた時）か `put` です。先に全部を確認、1件でも誤りがあれば何も書きません。その時は 400 を返し、答えの `errors` に、何件目（0から）が何の誤りかが入ります。1件ずつの `status` と `code` は、1件ずつ書く URL で送った時と同じです。答えの `written` に書けた件、`missing` に書く前に商品が消えて書かなかった件、`failed` に書く前に欄の宣言が変わって書かなかった件が入ります。`If-Match` は使えません |
| （次のバージョンから）`GET /v1/extensions/{ns}/items` | そのソフトが値を置いた商品の ID の一覧です。どの許しでも読めます。ID の順に、1回に100件（`limit` で200件まで）返します。続きは答えの `nextCursor` を `cursor` に付けて読みます。メモ欄だけを置いた商品は入りません。値は `POST /v1/items/batch` の `include=extensions` で読めます。持ち主のソフトは `?include=orphaned` を付けると、商品はもう無いのに値かメモ欄が残った ID を `orphanedIds` に全部受け取れます（ほかのソフトが付けると 403 `notOwner`）。残った値は持ち主だけが `GET` で読み、`DELETE` で1件ずつ消せます。書き込みはできません |
| （次のバージョンから）上の URL の後ろに `/memo` | 持ち主のソフトだけが読み書きできるメモ欄です。本文は `{ "memo": 自由な JSON }` で、`null` で消せます。大きさは 64KB までです |
| （次のバージョンから）`GET /v1/saved-searches` | アプリで保存した検索。名前・フォルダ・要約と、保存した表示順・カードかリストかが入ります。`search` は、そのまま `POST /v1/search` の本文に入れて同じ条件で探せます。`search` の中には値のある欄だけが入ります（ほかの欄と違い、null の欄は書きません）。API の検索で書けない条件（別表記など）は `search` から外し、`unconverted` に書きます。外した分だけ、アプリより多くの商品に当たります。並びはアプリの一覧と同じです。足す・名前を変える・削除するのは「データを変える」の URL で、上書きは Chmonos の画面で行います。続きは `cursor` で取ります |

対応アバター（`compatibleAvatars`）は検索の「対応アバター」と同じ数え方です。まだ確認していない推定の対応も入り、消した対応と説明文のリンクは入りません。

## 検索の式

`POST /v1/search` には、`and`・`or`・`not` で組んだ式を送ります。式の1段にはどれか1つだけを書きます。

```json
{
  "where": {
    "and": [
      { "text": "水着" },
      { "condition": { "kind": "avatar", "avatars": ["1234567"] } },
      { "not": { "condition": { "kind": "price", "min": 3000 } } }
    ]
  },
  "sort": [ { "field": "wishCount", "order": "desc" } ],
  "limit": 50
}
```

- `text` は検索の画面の入力欄と同じ書き方です（`name:`・`OR`・`-` なども使えます）。
- `condition` は検索の画面の絞り込みの条件1つです。種類と書き方は `/v1/search/conditions` にあります。
- `not` は絞り込みの条件の「除く」と同じ動きです。価格や日付では値の分からない商品も外します。
- 非表示の商品と R-18 の商品も返します。返した商品には `isHidden`・`isAdult` が付きます。外したいときは `"includeHidden": false`・`"includeAdult": false` を送ります。
- 続きがあるときは、答えの `nextCursor` を次の問い合わせの `cursor` に入れます。
- （v1.2.0 から）Unity へ送れる unitypackage を持つ商品だけにするときは、`"hasUnityPackage": true` を送ります。`false` なら持たない商品だけです。
- （v1.2.0 から）一覧の1件には並べ替えに使う値（`publishedAt`・`acquiredAt`・`wishCount`・`paid`）と BOOTH の値段（`priceText`）も入ります。`acquiredAt` は並べ替えと同じく、購入の日付のうち最も早い日です（購入の記録が無ければ商品の入手日）。商品の詳細の `acquiredAt` も同じ値で、入手日の欄に入れた値そのものは `acquiredAtEntered` にあります。
- （v1.2.0 から）条件 `unityProject` の場所は、`/` 区切りでも、末尾に区切りがあっても当たります。
- （次のバージョンから）条件 `savedSearch` は、アプリで保存した検索に当たる商品です。`values` に名前を1つ書きます（例：`{"kind": "savedSearch", "values": ["夏の衣装"]}`）。名前は `GET /v1/saved-searches` で調べられます。保存した検索の今の中身で当て、表示順は使いません。元の検索文字列を使わないときは `"useText": false` を送ります。名前が無いときは何にも当たりません。
- （次のバージョンから）条件 `extension` は、ソフトが商品に置いた情報の値で探します。`namespace` に名前空間、`field` に欄を書きます。使えるのは、宣言で `"search": true` を付けた欄です（表の欄は使えません）。数は `min`・`max`（小数も書けます）、真偽は `choice`（`yes`・`no`・`both`）、選択肢と文字の一覧は `values` と `match`（`any`・`all`）で絞ります（例：`{"kind": "extension", "namespace": "outfit-checker", "field": "polygons", "max": 70000}`）。日付は `from`・`to`（`2026-03-01` の形）、`avatarList` は `avatars`（アバターの商品ID）と `bases`（共通素体の名前）、文字と URL は `values` に含む文字を書きます。幾つか書くと、`match` が `any`（既定）ならどれかを、`all` ならすべてを含む商品が当たります。同じ条件を Chmonos の検索画面でも使えます。
- （次のバージョンから）宣言で `group` にまとめた欄は、条件 `extensionGroup` でまとめて絞れます。`namespace` と `group` を書き、`rows` に絞る欄と値を並べます（例：`{"kind": "extensionGroup", "namespace": "license-notes", "group": "利用規約", "rows": [{"field": "streaming", "value": "ok"}, {"field": "commercial", "value": "yes"}]}`）。値は選択肢の値か、真偽の `yes`・`no` です。並べた欄のすべてに当てはまる商品だけが残り、書かない欄では絞りません。`unspecified` を `true` にすると、まとめたどの欄にも値が無い商品も出ます。欄ごとの件数は、`POST /v1/search/facets` の `extension:<名前空間>/<欄>` で数えられます。
  - 条件 `extension` では、値の無い商品は `"unspecified": true` を送ると出ます。値のある商品だけを外すときは `"matched": false` も送ります。両方を `false` にはできません。
  - 条件 `extension` で、宣言に `"ignoreOutliers": true` を付けた数の欄では、桁違いに大きい数の商品は当たりません（検索画面の「外れ値を無視」と同じです）。当てたいときは `"ignoreOutliers": false` を送ります。
  - 欄が無いとき・ソフトの情報をまだ読み終えていないときは、何にも当たりません（`not` で囲んでも当たりません）。

### 件数を数える欄

`POST /v1/search/facets` の `fields` には、`category`・`boothTag`・`shop`・`avatar`・`userTag`・`attribute` を書けます。数えるのは `where` に当たった商品の中です。

（次のバージョンから）ソフトの情報の欄は `extension:名前空間/欄` と書きます（例：`"fields": ["extension:outfit-checker/size"]`）。`fields` を省いたときは数えません。

- 選択肢の欄は値ごと（`name` に表示名）、真偽の欄は `yes`・`no` ごと、文字の一覧の欄は値ごと、`avatarList` の欄はアバターの商品ID ごとに数えます。数・日付・文字・URL の欄は値ごとには数えず、空の配列です。
- どの欄も、値のある商品と無い商品の数が `extensionGroups` に入ります（例：`"extensionGroups": { "extension:outfit-checker/polygons": { "matched": 12, "unspecified": 30 } }`）。
- 宣言に無い欄と、`"search": true` を付けていない欄は 400 `unknownFacet` で断ります。ソフトの情報をまだ読み終えていない欄は 0 件で、答えの `extensionsUnavailable` に並びます（形は下の `include` の節の `extensionsUnavailable` と同じです）。

## 詳しい情報を足す

商品1件の答えは既定では結果だけを返します。次の名前を `?include=` に付けると詳しい情報を足します。

| 名前 | 足す物 |
|---|---|
| `avatarLinks` | 対応アバターをどこから見つけたか、確認したか・消したか |
| `allFiles` | 管理から外したファイルと、上書きで残った古い版 |
| `contents` | zip の中のファイルの一覧 |
| `images` | 画像の全部（既定はサムネイルだけ） |
| `meta` | BOOTH の情報を最後に取った日時 |
| `variationTargets` | （次のバージョンから）バリエーションごとの対応アバターを、自分で決めた物と名前から見つけた物に分けて（`variationTargetSources`） |
| `contentUpdate` | （次のバージョンから）BOOTH で中身の更新を見つけた日時と、その後に新しいファイルを取り込んだか |
| `conversionTargets` | （次のバージョンから）変換ツールのプロファイルのつなぎ先を、外した物も含めて全部 |
| `extensions` | （次のバージョンから）ソフトが商品に置いた情報の値（`{ "名前空間": { 欄: 値 } }`）。宣言した欄だけで、メモ欄と宣言から外した欄は入りません。値が無ければ `{}` です。商品1件と `POST /v1/items/batch` で使えます。一覧と検索でも使えます（下） |

例：`/v1/items/1234567?include=avatarLinks,images`

（次のバージョンから）商品1件には、バリエーションごとの対応アバター（`variationTargets`。自分で決めた物が名前から見つけた物より優先）、変換ツールのプロファイルとしての扱い（`conversion`。`effectiveMode` は商品ページの「今の扱い」と同じ結果で、`profile` か `notProfile`）、更新を通知するか（`notifyOnUpdate`）も入ります。

（次のバージョンから）ファイルの1件には、Chmonos に最初に記録した日時（`registeredAt`）と、ダウンロード元の記録から読んだ BOOTH のダウンロード（`downloadSource` の `downloadableId`・`itemUrl`）も入ります。古いバージョンで記録したファイルの `registeredAt` は `null` です。`downloadSource` が `null` ならまだ読んでいません。中の2つが `null` なら、読んだけれど BOOTH から落とした物と分かりませんでした。フォルダの1件にも `registeredAt` が入ります。

（v1.2.0 から）`POST /v1/items/batch` の `include` は `["avatarLinks", "images"]` のような配列でも送れます。

（次のバージョンから）商品の一覧（`GET /v1/items?include=extensions`）と検索（`POST /v1/search` の本文に `"include": ["extensions"]`）でも、商品ごとに `extensions` を受け取れます。入るのは、宣言で `"search": true` を付けた欄の値だけです。ほかの欄も読みたいときは、商品1件か `POST /v1/items/batch` で読んでください。一覧と検索の `include` で使えるのは `extensions` だけです。

- 値の形は商品1件と同じです。ただし数は書いた形のままとは限りません（`1500.0` は `1500` で返ります）。
- 読み込みが終わっていない欄は入りません。その時は、答えに `extensionsUnavailable` が付き、入らなかった欄が並びます（例：`"extensionsUnavailable": [{ "field": "outfit-checker/polygons", "reason": "loading" }]`）。`reason` が `loading` なら、少し待ってから読み直してください。`failed` は読み込みに失敗した欄で、Chmonos を起動し直すまで入りません。すべての欄を読めている時は `extensionsUnavailable` は付きません。
- 検索の条件に使ったソフトの情報の欄も、読み込みが終わっていなければ、どの商品にも当たらず、同じく `extensionsUnavailable` に並びます。

## 画像の形式と大きさ

（v1.2.0 から）画像はふつう WebP のまま返します。WebP を読めない環境（Unity の `Texture2D.LoadImage` など）では、次を付けます。

- `format`：`png` か `jpeg`。JPEG では透けている所を白で埋めます。
- `size`：長い辺の画素（16〜2048）。元より大きくはしません。`size` だけなら元の形式のまま縮めます。

例：`/v1/images/1234567/abcdef.webp?format=png&size=256`

## 手元に控えた情報を読む（次のバージョンから）

Chmonos が取り込みのときに控えた情報を読めます。どれも読むだけなので、許可を求めたツールなら変更の種類を許していなくても使えます。

| URL | 答え |
|---|---|
| `GET /v1/items/{id}/unitypackage-assets` | 商品の zip の中の unitypackage ごとの中身（GUID と `Assets/…` のパス）。まだ読んでいない unitypackage は `assets` が `null` です |
| `POST /v1/unitypackages/lookup` | GUID（1000件まで）が入っている unitypackage と商品 |
| `POST /v1/files/lookup` | ハッシュ（`hashes`）・場所（`paths`）を合わせて200件まで送り、それぞれがどの商品の物かを返す（`GET /v1/files/lookup` をまとめた物） |
| `POST /v1/files/locations` | ハッシュ（200件まで）から、Chmonos が最後に数えたときの場所を返す。出すのは商品のファイルと、商品が決まっていないファイルだけで、管理から外したファイルは出しません |
| `POST /v1/zip-images/lookup` | 画像の CRC-32（16進8桁）と大きさ（バイト数）を1000件まで送り、同じ画像が入っている zip と商品を返す。Unity に手で置いた画像がどの商品の物かを調べるときに使います |
| `GET /v1/notifications/archive` | 保管した通知のある月（新しい順） |
| `GET /v1/notifications/archive/{月}?name=…` | その月に保管した通知（例 `/v1/notifications/archive/2026-10`）。通知の画面の「保管した通知」と同じ並びで、`name` で商品名を絞れます。続きは答えの `nextCursor` を `cursor` に入れて取ります |
| `GET /v1/unresolved/candidates?hash=…` | 商品が決まっていないファイルを BOOTH で探した結果の控え（探した対象ごとの候補）。`hash` でファイル1つに絞れます。候補は推定なので、商品を決めるのは Chmonos の画面で行います |
| `GET /v1/unity-scans` | 検索の条件「Unityプロジェクト」などで前に調べた、プロジェクトに入っている商品と割合（`?project=` で1つに絞れます）。`vpm` にはプロジェクトに入っている VPM のパッケージが並びます（次のバージョンから。まだ読んでいなければ null）。`vpmHistory` には VPM ごとのバージョンの移り変わりと外したものが、Chmonos が見つけた日時つきで並びます（次のバージョンから）。`savedAt` の時点の結果で、API は調べ直しません |

- 中身を控えるのは zip の中の unitypackage だけです。zip に入っていない unitypackage と、登録したフォルダの中の物は出ません。
- 同じ GUID が複数の商品に入っていれば（同梱のシェーダーなど）、全部を返します。

### Missing になった参照から、入れ直す商品を探す

Unity のプロジェクトのシーンやプレハブが指しているのに、プロジェクトのどこにも無い GUID を集めて、Chmonos に問い合わせる例です。

```powershell
$api = Get-Content "$env:LOCALAPPDATA\Chmonos\api.json" -Raw | ConvertFrom-Json
$headers = @{ Authorization = "Bearer $($api.token)" }
$project = "D:\Unity\MyAvatar"   # Assets フォルダを持つ所

# プロジェクトにある GUID（.meta に書かれた物。パッケージの物も含める）
$known = @{}
foreach ($dir in "Assets", "Packages", "Library\PackageCache") {
    if (-not (Test-Path "$project\$dir")) { continue }
    Get-ChildItem "$project\$dir" -Recurse -Filter *.meta -File |
        Select-String -Pattern '^guid: ([0-9a-f]{32})' |
        ForEach-Object { $known[$_.Matches[0].Groups[1].Value] = $true }
}

# シーン・プレハブ・マテリアルなどが指している GUID のうち、プロジェクトに無い物（Unity の組み込みの 0000… は除く）
$missing = Get-ChildItem "$project\Assets" -Recurse -File -Include *.unity, *.prefab, *.mat, *.asset, *.controller, *.anim |
    Select-String -Pattern 'guid: ([0-9a-f]{32})' -AllMatches |
    ForEach-Object { $_.Matches | ForEach-Object { $_.Groups[1].Value } } |
    Where-Object { -not $known.ContainsKey($_) -and -not $_.StartsWith('00000000000000') } |
    Sort-Object -Unique

if (@($missing).Count -gt 0) {
    $body = @{ guids = @($missing) } | ConvertTo-Json
    $answer = Invoke-RestMethod "http://127.0.0.1:$($api.port)/v1/unitypackages/lookup" -Method Post -Headers $headers -ContentType "application/json; charset=utf-8" -Body ([Text.Encoding]::UTF8.GetBytes($body))
    $answer.found | Sort-Object itemId, entry -Unique | Format-Table itemName, entry, fileState
    "見つからなかった GUID：$(@($answer.missing).Count) 件"
}
```

- 答えの `zipHash` と `entry` は、そのまま `POST /v1/items/{id}/send-to-unity` に渡せます。
- `fileState` が `detached`（管理から外した）や `oldVersion`（上書きで残った古い版）の物も返します。入れ直すときは `present` の物を選んでください。

## 変わったことを知る

- `GET /v1/changes?since=<通番>&epoch=<名前>`：前に見た時点より後に変わったことを返します。通番と名前は `/v1/version` の `sequence`・`epoch` にあります。答えの `reload` が `true` のときは、変わったことを全部は追えていないので、全部を取り直してください。
- `GET /v1/events`：変わったことを Server-Sent Events で流します。つなぎ直すときは、最後に受けた `id` を `Last-Event-ID` で送ると、続きから流れます。
- （次のバージョンから）ソフトの情報の値が変わると、`kind` が `extensions` の知らせが流れます。`parts` は `[名前空間, 付け先, 鍵]` です。`changedBy` は誰が変えたかで、ソフトが書いた時はその名前空間、使う人が Chmonos で直した時は `user`、商品の ID の付け替えやショップの紐付けで値が移った時は `chmonos` です。移った時は、元と先の両方の知らせが流れます。`POST /v1/extensions/{名前空間}/batch` でまとめて書いた時は、付け先の種類ごとに1件で、`parts` は鍵の無い `[名前空間, 付け先]` です。商品の時は、書いた商品の ID が `itemIds` に入ります。改変・ファイル・ショップの時は、書いた鍵が `keys` に入ります。
- （次のバージョンから）取り込みの間は、`/v1/version` の `busy` が `import` になり、`progress` に商品の情報を取れた数（`done`）と取ろうとしている数（`total`）が入ります。フォルダを調べている間と、取る物が無いときは `null` です。

### 画面の操作を知る（次のバージョンから）

使う人が Chmonos で商品ページを開いた・商品を選んだ・取り込みが終わった、をツールが知る方法です。[ソフトごとに許可を求めた](#ソフトごとに許可を求める次のバージョンから)ツールだけが使えます（`api.json` のトークンでは `403`・`clientTokenRequired`）。

1. 許可を求めるときに、`scopes` に `watch` を入れます。下の操作がすべて届きます。ウィンドウの「知らせる操作」で、使う人が外すこともあります。

   | 名前 | 知らせること | 届く中身 |
   |---|---|---|
   | `itemOpened` | 商品ページを開いた | `itemOpened.itemId` |
   | `selectionChanged` | 検索・フォルダ・ショップで選んだ商品が変わった | `selectionChanged` の `screen`（`search`・`folder`・`shop`）・`itemIds`（1000件まで）・`count`（選んだ数）・`truncated`（1000件で切ったか） |
   | `importFinished` | 取り込みが終わった | `importFinished` の `outcome`（`imported`・`failed`・`cancelled`）と件数 |
   | `screenChanged` | 開いている画面か、そこで開いている物が変わった | `screenChanged` の `screen`・`target`・`embedded`（下の「開いている画面に付いていく」） |

2. `PUT /v1/plugin/subscriptions` に `{"kinds": ["itemOpened", "selectionChanged"]}` を送ります。`watch` を許されていないと `403`（`scopeNotGranted`）です。空の配列で止めます。
3. `GET /v1/plugin/events?after=<通番>&wait=30&epoch=<名前>` を繰り返します。届いていればすぐ、無ければ `wait` 秒（30まで）待ってから答えます。答えの `last` を次の `after` に、`epoch` を次の `epoch` にします。
   - `reset` が `true` のときは、Chmonos が起動し直しました。もう一度 2. から送ってください。
   - `dropped` が 0 でないときは、取りに来ない間にあふれて、その数だけ届けられませんでした。

```powershell
$headers = @{ Authorization = "Bearer $token" }
Invoke-RestMethod "$base/v1/plugin/subscriptions" -Method Put -Headers $headers -ContentType "application/json" -Body '{"kinds":["itemOpened"]}'
$after = 0; $epoch = $null
while ($true) {
  $answer = Invoke-RestMethod "$base/v1/plugin/events?after=$after&wait=30&epoch=$epoch" -Headers $headers
  foreach ($event in $answer.events) { "$($event.kind) $($event.itemOpened.itemId)" }
  $after = $answer.last; $epoch = $answer.epoch
}
```

- 選んだ商品は、選び終えてから少し後（0.3秒ほど）にまとめて届きます。
- 設定の「API」の「つないでいるソフト」で「知らせる操作」のチェックを外すと、その場で届かなくなります。

#### 開いている画面に付いていく（次のバージョンから）

Chmonos で開いている商品に合わせて表示を変えるツールのための知らせです。`watch` を許されたツールが使えます。

- `screenChanged` は、画面を移った時と、そこで開いている物が変わった時に届きます。例：`{"screen": "folder", "target": {"type": "item", "id": "1234567"}, "embedded": true}`
  - `screen` は画面の名前です：`search`（検索）・`item`（商品ページ）・`edit`（編集）・`import`（取り込み）・`resolve`（未特定）・`inbox`（通知）・`shops`（ショップの一覧）・`shop`（ショップのページ）・`folder`（フォルダ）・`stats`（統計）・`avatar`（アバター）・`modification`（改変）・`settings`（設定）・`hidden`（非表示・除外。次のバージョンから）・`tagManage`（タグの管理）・`attributeManage`（属性の管理）・`other`（そのほか）。
  - `target` は開いている物です。`type` は `item`（商品）・`shop`（ショップ。`id` は `/v1/shops/{key}` の key）・`modification`（改変）・`avatar`（アバター）で、無ければ `null` です。
  - `embedded` が `true` のときは、フォルダ・アバター・改変などの画面の右側に出ている物です。続けて選んでいる間は届かず、選び終えてから0.3秒ほど後に、最後の物だけが届きます。
  - 同じ画面で同じ物を開き直しただけでは届きません。
- `GET /v1/plugin/current` で、今の画面を同じ形で読めます。ツールを起動した時と、`reset` が `true` の時に読んでください。答えの `last` を次の `after` にすると、読んだ後の変化を取りこぼしません。
  - `selection` には、検索・フォルダ・ショップで選んでいる商品が入ります（検索・フォルダ・ショップ以外では `null`）。

### メニューに項目を足す（次のバージョンから）

ツールが、商品の右クリック・商品ページ・複数選択のバーの「プラグイン」に項目を足し、押されたら商品の情報を受け取る方法です。次のバージョンから、ファイル・unitypackage・改変・アバター・ショップの右クリックにも足せます。[ソフトごとに許可を求めた](#ソフトごとに許可を求める次のバージョンから)ツールだけが使えます。

1. `PUT /v1/plugin/menu` に項目を送ります。丸ごと置き換わり、空の `items` で消えます。

   ```json
   { "items": [
     { "id": "preview", "label": "衣装をプレビュー", "where": ["item", "selection"],
       "when": { "hasUnityPackage": true }, "needs": ["name", "files", "unityPackages"] },
     { "id": "export", "label": "書き出す", "children": [
       { "id": "export-csv", "label": "CSV", "where": ["selection"], "needs": ["name"] } ] }
   ]}
   ```

   - `where`：出す場所。`item`（商品の右クリックと商品ページ）・`selection`（複数選択のバー）。次のバージョンから `file`（ファイルの行）・`unityPackage`（unitypackage の「Unity ▾」）・`modification`（改変の行）・`avatar`（アバターの管理の行）・`shop`（ショップのカード）も使えます（下）。
   - `when`：押せる条件。`hasUnityPackage`・`owned`・`hasAvatar`（`true`・`false`）と `category`（カテゴリの名前）。合わない商品では灰色になります。複数選択では、選んだ商品がすべて合うときだけ押せます。
   - `needs`：押されたときに届ける情報。`itemId`（いつも届きます）・`name`・`shop`・`category`・`files`（ファイルとフォルダ）・`unityPackages`・`avatars`・`tags`。形は `/v1/items/{id}`・`/v1/unitypackages` と同じです。
   - （次のバージョンから）`item`・`selection` 以外の場所では、届ける情報が場所ごとに違います。押した物は、`menu` の中の場所と同じ名前の欄（`file`・`unityPackage`・`modification`・`avatar`・`shop`）に入ります。先頭の物はいつも届きます。
     - `file`：`hash`・`itemId`・`paths`・`state`
     - `unityPackage`：`itemId`・`fileHash`（入っている zip のハッシュ）・`entry`・`roots`
     - `modification`：`modificationId`・`name`・`avatar`・`members`・`unityProject`
     - `avatar`：`avatarId`・`name`・`baseName`
     - `shop`：`shopKey`・`name`・`url`
     `modification`・`shop` に出す項目には `when` を書けません。
   - `children`：下の段（2段まで）。下の段を持つ項目には `where`・`when`・`needs` を書きません。
   - 項目は1段目に16個、下の段も合わせて32個まで。`label` は40字までです。
2. 初めて送ったときと、項目を足した・変えたときは、Chmonos に「メニューの項目の許可」のウィンドウが開き、`202`（`pending`）で答えます。使う人が許可するまでは、前の項目のまま出ます。同じ内容を送り直しただけなら聞かれないので、起動のたびに送ってかまいません。項目を減らすだけのときも聞かれません。今の状態は `GET /v1/plugin/menu` の `state`（`approved`・`pending`・`denied`。（次のバージョンから）画面が閉じていて聞けなかった時は `approvalUnavailable`）で分かります。
3. [画面の操作を知る](#画面の操作を知る次のバージョンから)と同じ `GET /v1/plugin/events` を繰り返します。購読していなくても、押されると `kind` が `menu` の出来事が届きます。`menu.id` が押された項目、`menu.items` が商品の並び（頼んでいない情報は `null`）です。
   ツールが60秒より長く取りに来ていないと、項目は灰色になり「応答していません」と出ます。
4. 終わったら `POST /v1/plugin/events/{seq}/result` に `{"ok": true, "message": "プレビューを開きました", "epoch": "<出来事を取った答えの epoch>"}` を送ります（`epoch` は必ず書きます）。Chmonos の下のバーの「送りました」が「ツールの名前：送った文」に替わります（100字まで。押してから10分以内）。

```powershell
Invoke-RestMethod "$base/v1/plugin/menu" -Method Put -Headers $headers -ContentType "application/json; charset=utf-8" `
  -Body ([Text.Encoding]::UTF8.GetBytes('{"items":[{"id":"show","label":"IDを表示","where":["item"]}]}'))
$after = 0; $epoch = $null
while ($true) {
  $answer = Invoke-RestMethod "$base/v1/plugin/events?after=$after&wait=30&epoch=$epoch" -Headers $headers
  foreach ($event in $answer.events | Where-Object kind -eq "menu") {
    $ids = ($event.menu.items | ForEach-Object itemId) -join ","
    Invoke-RestMethod "$base/v1/plugin/events/$($event.seq)/result" -Method Post -Headers $headers -ContentType "application/json; charset=utf-8" `
      -Body ([Text.Encoding]::UTF8.GetBytes((@{ ok = $true; message = "受け取りました：$ids"; epoch = $answer.epoch } | ConvertTo-Json)))
  }
  $after = $answer.last; $epoch = $answer.epoch
}
```

- ウィンドウで「拒否」を続けて押すと、許可を求めるときと同じく止められ、項目も出なくなります。設定の「API」で許可を取り消したときも消えます。
- 探す・許可を求める（名前・項目・起動のしかたを manifest にまとめて送る）・待つ・結果を返す・終わりを知らせる、を全部つないだ見本の台本が、リポジトリの `tools/plugin-sample/` にあります（商品名をクリップボードへコピーする項目など）。
- （次のバージョンから）Python と C#（exe・Unity のエディタ拡張）でプラグインを作るためのファイルが、リポジトリの `sdk/` にあります。探す・許可を求める・トークンを控える・項目を受けて結果を返す、をまとめた1ファイルのクライアントと、そのまま動く雛形です。お気に入り・タグ・属性・メモを書く、検索して全部を受け取る、Unity へ送って終わるまで待つ、確認の窓に答えるまで待つ、などのよく使う呼び出しは関数になっています。`sdk/README.md` に動かし方を書いています。AI に作ってもらう時は、この1枚を渡してください。
- 許可した項目は、設定の「API」の「つないでいるソフト」で「メニューの項目」を開くと見られます。表示する場所と渡す情報も並びます。許可を待っている間は「…許可を待っています。」と出ます。
- （次のバージョンから）項目に `ask` を書くと、押した時に Chmonos が使う人に聞きます。聞けるのは、その商品の unitypackage・画像・ファイルから1つ（`unityPackage`・`image`・`file`）と、文字（`text`）・数（`number`。`"integer": true` で整数だけ）・選択肢（`choice`）です。OK を押した時だけ、届く `menu` に `answers`（`ask` の `id` ごとの答え）が入ります。キャンセルした時は何も届きません。許可のウィンドウには「押した時に聞く事」として並びます。商品から選ぶ物は、1件を選んだ時だけ押せます。候補が1つしか無い時は聞かずにそれを使います。書き方は `docs/spec/plugin-menu-ask.md` を見てください。
- 「メニューから外す」を押すと、項目だけが消えます。ツールの許可はそのままです。ツールが項目を送り直すと、また許可のウィンドウが開きます。

## 自作の Web ページから使う

ブラウザで開いたページから使うときは、そのページのオリジンを設定の「API」の「許可するオリジン」に追加します（例：`http://localhost:5173`）。追加していないページからの問い合わせは断ります。

- ページは `api.json` を読めないので、トークンはページに手で貼り付けてください。
- トークンは `fetch` の `Authorization` ヘッダで送ります。
- `<img src>` はトークンを送れないので、画像は `fetch` で `/v1/images/{商品ID}/{名前}` を取り、`URL.createObjectURL` で表示します。
- `EventSource` もトークンを送れないので、`/v1/events` は `fetch` で流れを読みます。

## データを変える

（v1.2.0 から）設定の「API」の「ほかのアプリからの変更を許す」をオンにすると、API からデータを変えられます。はじめはオフです。トークンは読むときと同じです。

（次のバージョンから）この設定は「api.jsonのトークンからの変更を許す」になり、`api.json` のトークンにだけ効きます。[ソフトごとに許可を求めた](#ソフトごとに許可を求める次のバージョンから)ツールは、許可された種類だけを変えられます（この設定には左右されません）。

| すること | URL | 送る物 |
|---|---|---|
| お気に入りにする・外す | `PUT /v1/items/{商品ID}/favorite` | `{"value": true}` |
| 非表示にする・戻す | `PUT /v1/items/{商品ID}/hidden` | `{"value": true}` |
| ユーザータグを付け直す | `PUT /v1/items/{商品ID}/user-tags` | `{"tags": [{"top": "衣装", "subs": ["夏"]}]}` |
| ユーザータグを1つ足す・外す | `POST /v1/items/{商品ID}/user-tags`・`…/user-tags/remove` | `{"top": "衣装", "sub": "夏"}` |
| 属性を付ける・外す | `PATCH /v1/items/{商品ID}/attributes` | `{"values": {"かわいさ": 80, "露出": null}}` |
| メモを書く | `PUT /v1/items/{商品ID}/memo` | `{"memo": "…"}` |
| ユーザータグ・属性を一覧に足す | `POST /v1/user-tags`・`POST /v1/attributes` | `{"top": "衣装"}`・`{"name": "かわいさ"}` |
| 「使った」を記録する | `POST /v1/items/{商品ID}/recent` | `{"kind": "used"}` |
| 通知を既読にする・解消する | `PUT /v1/notifications/{ID}/read`・`POST /v1/notifications/read`・`POST /v1/notifications/resolve` | `{"value": true}`・`{"ids": […]}` |
| Unity へ送る | `POST /v1/items/{商品ID}/send-to-unity` | `{"entry": "…", "project": "…"}`（省けるときは `{}`） |
| Chmonos の画面で商品を表示する | `POST /v1/items/{商品ID}/show` | なし |
| エクスプローラで開く | `POST /v1/items/{商品ID}/reveal` | `{"path": "…"}`（場所が1つなら `{}`） |
| 対応アバターを足す・消す | `POST /v1/items/{商品ID}/avatars`・`…/avatars/remove` | `{"avatarId": "…"}` |
| 確認待ちの対応アバターを確認済みにする | `POST /v1/items/{商品ID}/avatars/confirm` | `{"avatarIds": ["…"]}` |
| 共通素体を足す・消す | `POST /v1/items/{商品ID}/avatar-bases`・`…/avatar-bases/remove` | `{"baseName": "…"}` |
| 改変を作る | `POST /v1/modifications` | `{"avatarId": "…", "name": "普段着"}` |
| 改変のメモ・blueprint ID・Unity プロジェクトを書く | `PUT /v1/modifications/{ID}/memo`・`…/blueprint-id`・`…/unity-project` | `{"memo": "…"}`・`{"blueprintId": "avtr_…"}`・`{"path": "…"}` |
| 改変のアバターを変える（次のバージョンから） | `PUT /v1/modifications/{ID}/avatar` | `{"avatarId": "…"}`（blueprint ID も外すときは `"clearBlueprintId": true`） |
| 改変に使った物を足す・外す・戻す | `POST /v1/modifications/{ID}/members`・`…/members/detach`・`…/members/restore` | `{"itemId": "…"}` |
| 改変の名前を変える（次のバージョンから） | `PUT /v1/modifications/{ID}/name` | `{"name": "普段着2"}` |
| 改変を複製する（次のバージョンから） | `POST /v1/modifications/{ID}/duplicate` | `{"name": "普段着2"}`（省くと「〇〇のコピー」） |
| 改変を削除する（次のバージョンから） | `POST /v1/modifications/delete` | `{"ids": ["…", "…"]}` |
| 改変に写真を足す（次のバージョンから） | `POST /v1/modifications/{ID}/images` | 画像のファイルの中身そのもの |
| 改変の写真を外す・動かす（次のバージョンから） | `POST /v1/modifications/{ID}/images/remove`・`…/images/move` | `{"names": ["…"]}`・`{"name": "…", "delta": -1}` |
| 改変に使った物を順に Unity へ送る（v1.2.0 から） | `POST /v1/modifications/{ID}/send-to-unity` | `{"choices": [{"index": 1, "entry": "…"}]}`（選ぶ物が無ければ `{}`） |
| Unity へ送るのを止める（v1.2.0 から） | `POST /v1/unity/sends/{送りのID}/cancel` | なし |
| アバターの名前を変える（次のバージョンから） | `PUT /v1/avatars/{アバターID}/name` | `{"name": "…"}`（空にすると元の名前に戻ります） |
| アバターの別名を足す・外す（次のバージョンから） | `POST /v1/avatars/{アバターID}/aliases`・`…/aliases/remove` | `{"text": "…"}`（2文字から） |
| アバターを持っていることにする・戻す（次のバージョンから） | `PUT /v1/avatars/{アバターID}/owned` | `{"value": true}` |
| アバターのメモを書く（次のバージョンから） | `PUT /v1/avatars/{アバターID}/memo` | `{"memo": "…"}` |
| アバターを共通素体に入れる・外す（次のバージョンから） | `PUT /v1/avatars/{アバターID}/base`・`POST /v1/avatars/{アバターID}/base/remove` | `{"baseName": "…"}` |
| 共通素体を追加する（次のバージョンから） | `POST /v1/avatar-bases` | `{"name": "…"}` |
| 共通素体の名前を変える（次のバージョンから） | `POST /v1/avatar-bases/rename` | `{"name": "今の名前", "newName": "新しい名前"}` |
| 共通素体に画像を付ける（次のバージョンから） | `PUT /v1/avatar-bases/image?name={素体の名前}` | 画像のファイルの中身（20MB まで） |
| ショップのメモを書く（次のバージョンから） | `PUT /v1/shops/{ショップのkey}/memo` | `{"memo": "…"}` |
| ファイルのバリエーションを付ける・外す（次のバージョンから） | `PATCH /v1/items/{商品ID}/file-variations` | `{"variations": {"ファイルのハッシュ": バリエーションID}}`（外すときは `null`） |
| ユーザータグの名前を変える（次のバージョンから） | `PUT /v1/user-tags/name` | `{"top": "衣装", "newName": "服"}`（小分類は `"sub": "夏"` も） |
| ユーザータグをまとめる（次のバージョンから） | `POST /v1/user-tags/merge` | `{"merges": [{"top": "cloth", "into": "衣装"}]}`（小分類は `"sub"` と、同じ大分類の `"into"`） |
| ユーザータグを削除する（次のバージョンから） | `POST /v1/user-tags/delete` | `{"tags": [{"top": "衣装", "sub": "夏"}]}`（`sub` を省くと大分類ごと） |
| 小分類を別の大分類へ移す（次のバージョンから） | `POST /v1/user-tags/move` | `{"top": "衣装", "sub": "夏", "toTop": "季節"}` |
| 大分類を別の大分類の小分類にする（次のバージョンから） | `POST /v1/user-tags/nest` | `{"nests": [{"top": "夏", "into": "季節"}]}` |
| ユーザータグのメモを書く・並べ替える（次のバージョンから） | `PUT /v1/user-tags/memo`・`PUT /v1/user-tags/order` | `{"top": "衣装", "memo": "…"}`・`{"names": ["衣装", "小物"]}` |
| 属性の名前を変える・まとめる・削除する（次のバージョンから） | `PUT /v1/attributes/name`・`POST /v1/attributes/merge`・`POST /v1/attributes/delete` | `{"name": "質感", "newName": "手触り"}`・`{"merges": [{"name": "質感", "into": "手触り"}]}`・`{"names": ["…"]}` |
| 属性のメモ・最初から並べるか・並びを変える（次のバージョンから） | `PUT /v1/attributes/memo`・`…/default`・`…/order` | `{"name": "…", "memo": "…"}`・`{"name": "…", "isDefault": true}`・`{"names": ["…"]}` |
| 保存した検索を足す（次のバージョンから） | `POST /v1/saved-searches` | `{"name": "…", "folder": "…", "view": "list", "search": {"where": …}}` |
| 保存した検索の名前を変える・フォルダへ移す・並びを変える（次のバージョンから） | `PUT /v1/saved-searches/name`・`…/folder`・`…/order` | `{"name": "…", "newName": "…"}`・`{"name": "…", "folder": "…"}`・`{"names": ["…"]}` |
| 保存した検索を削除する（次のバージョンから） | `POST /v1/saved-searches/delete` | `{"names": ["…"]}` |

- 変えた後の商品を答えに返します。続けて GET しても同じ答えです。
- 「使った」の記録・通知の既読と解消・画面で表示する・エクスプローラで開くは、本文の無い `204` で答えます。
- 仕様書（`/v1/openapi.json`）には書き込みの誤りの答えと、Unity へ送った結果の `state` の値も載っています（v1.2.0 から）。
- ユーザータグと属性の名前は一覧にある名前に合わせます。一覧に無い名前は断ります。一覧に足してから付けるときは、URL に `?createMissing=true` を付けます。
- 属性の `null` は「評価していない」に戻します。`0` とは別です。
- Chmonos の編集画面で開いている商品は変えられません（`409`）。編集を終えてから送ってください。
- 取り込みの途中は変えたことを `202` で受け付け、取り込みが終わってから答えに入ります。
- 「Unity へ送る」は、Unity の取り込み画面が出たところで待たずに返ります（`202`）。結果は `GET /v1/unity/last-send` と、変化の知らせ（`unity`）で分かります。送る物が複数あるときは `entry`、Unity を複数開いているときは `project` で選びます。開いているプロジェクトは `GET /v1/unity/editors` で分かります。
- （v1.2.0 から）Unity へ送ると答えに送りの ID（`sendId`）が付きます。結果は `GET /v1/unity/sends/{送りのID}` で分かります。`state` が `sending` の間は送っている途中です。終わると `imported`（取り込んだ）・`alreadyPresent`（もう入っていた）・`cancelled`（Unity で Cancel した）・`stopped`（止めた）・`editorClosed`（Unity が閉じた）・`failed`（送れなかった）のどれかになります。
- （v1.2.0 から）改変に使った物を順に送る前に、`GET /v1/modifications/{ID}/send-plan` で行ごとの送り方を確認できます。`status` が `choose` の行は、`candidates` から送る物を選んで `choices` に書きます。選んだ物はその行に記録されます。
- （v1.2.0 から）送るのを止めても、Unity に出た取り込み画面は残ります。Unity で「Cancel」を押して閉じてください。
- （次のバージョンから）送り先のプロジェクトに VPM で入っている物と同じ GUID のファイルがあると、送らずに `409`（`vpmOverlap`）で答えます。取り込むと VPM のファイルが上書きされるためです。文にどの VPM と何個重なるか・どの場所かが入ります。承知で送るときは、要求に `"allowVpmOverlap": true` を足します（改変から送るときも同じ）。
- 「Chmonos の画面で商品を表示する」はウィンドウを表示せずに動いているときもウィンドウを開きます。データは変えませんが、画面が切り替わるので、「ほかのアプリからの変更を許す」がオンのときだけ使えます（次のバージョンから、ソフトごとの許可では `open`）。
- 対応アバターを消しても商品ページの「消したもの」から戻せます。確認待ちを確認済みにするのは名前を挙げた物だけです。
- 対応アバターをまとめて確認済みにする、といった操作は、Chmonos の画面で行ってください。
- （次のバージョンから）改変の削除と写真を外すのは元に戻せないので、Chmonos の画面に確認のウィンドウが出ます。何件まとめて送っても、ウィンドウは1回です。ウィンドウの答えは待たずに、`202` と確認の ID（`confirmId`）で答えます。結果は `GET /v1/confirms/{確認のID}` で分かります（`?wait=秒` を付けると、30秒まで終わるのを待ってから答えます）。`state` が `pending` の間は答えを待っています。終わると `done`（変えた）・`denied`（［キャンセル］を押された。何も変えていません）・`changedWhileConfirming`（ウィンドウを出している間に対象が消えた。何も変えていません）・`approvalUnavailable`（ウィンドウを出す番に画面が閉じていた）・`failed`（変えられなかった。理由は `code` と `detail`）のどれかになります。結果は終わってから10分覚えていて、頼んだツールにしか見えません。要らなくなったときは、答える前なら `POST /v1/confirms/{確認のID}/cancel` で取り消せます（ウィンドウも閉じます）。［実行］を押された後は取り消せず、最後まで変えます。画面が開いていなければ、受け付けずに `503`（`approvalUnavailable`）で答えます。［信頼して実行］を押したツールには、次から確認せず、すぐ変えて、いつもの答え（`204` など）を返します。設定の「API」の「つないでいるソフト」の［確認を戻す］で、また確認するように戻せます。`api.json` のトークンからの変更は、毎回確認します。
- （次のバージョンから）写真は、画像のファイルの中身をそのまま本文に入れて送ります（20MB まで）。
- （次のバージョンから）ユーザータグと属性の変更には、ソフトごとの許可の `organize` が要ります（`api.json` のトークンでは変えられません）。名前を変えると、付けていた商品と保存した検索も新しい名前になります。
- （次のバージョンから）ユーザータグ・属性をまとめる・削除する・大分類を小分類にするのは元に戻せないので、改変の削除と同じ確認のウィンドウが出ます。ウィンドウには何件の商品に付いているかが並びます。
- （次のバージョンから）今ある名前へ名前を変えようとすると、まとめずに `409`（`userTagNameTaken`・`attributeNameTaken`）で断ります。大文字と小文字だけ違う名前も同じ名前として扱います。まとめるときは `merge` を使います。小分類を移す先に同じ名前の小分類があるときも `409` で断ります。
- （次のバージョンから）属性をまとめると、両方に値がある商品ではどちらかの値が消えます。`"keep": "source"` でまとめる元の値を、省くとまとめる先の値を残します。
- （次のバージョンから）保存した検索の変更には、ソフトごとの許可の `edit` が要ります（`api.json` のトークンでは変えられません）。`search` は `GET /v1/saved-searches` の `search` と同じ形で書きます。アプリの保存した検索で表せない形（同じ範囲の条件を `and` で2つ並べるなど）は、保存すると別の条件になるので `400`（`unsupportedSearch`）で断ります。文に、保存するとなる形が入ります。表示順（`sort`）は送れません。足した保存した検索は、呼び出しても今の表示順のままです。同じ名前が既にあるときは `409`（`savedSearchNameTaken`）で断ります。
- （次のバージョンから）保存した検索の削除は元に戻せないので、改変の削除と同じ確認のウィンドウが出ます。ほかの保存した検索が条件に使っているときは、ウィンドウにその数が並びます。
- （次のバージョンから）共通素体を削除する・画像を外す・2つの素体を1つにまとめる操作も、Chmonos の画面で行います。新しい名前の素体が既にあるときは、名前を変えずに `409` で断ります。
- 許可した Web ページからも変えられます。

## AI から使う（MCP）（次のバージョンから）

Claude Code や Claude Desktop など、MCP に対応した AI のアプリに Chmonos を登録すると、AI が手元の商品を探したり、対応アバターや unitypackage の中身を調べたりできます。登録するのは Chmonos.exe に `--mcp` を付けたコマンドです。

- AI はデータを読むほか、許可した種類の分だけ、アバターの名前・別名・メモ・共通素体、ショップのメモ、ファイルのバリエーション、改変（名前・複製・削除・写真の追加と取り外しと並べ替え）、保存した検索（追加・名前・フォルダ・並び・削除）を変えられます。統計や、最近の商品・登録したフォルダ・除外したファイル・未特定のファイル・変換の組も読めます。BOOTH には問い合わせません。
- 前に許可した AI のアプリで変えるときは、設定の「API」の「つないでいるソフト」で変えられる種類を足してください。
- 改変の削除と写真を外すとき・保存した検索を削除するときは、Chmonos に確認のウィンドウが出ます。AI のアプリは答えを25秒待ちます。間に合わなかったときは、ウィンドウで答えてから、AI に「結果を確認して」と頼んでください。写真を足すときは、AI に画像のファイルの場所を伝えます。
- 先に Chmonos を起動し、設定の「API」で「APIを使う」をオンにしておきます。`--mcp` で起動した Chmonos.exe はウィンドウを開かず、動いている Chmonos に問い合わせます。
- はじめて使うと、Chmonos に「APIの利用の許可」のウィンドウが開きます。［許可］を押すと、次からは聞かれません。ウィンドウの名前には「Claude Code（MCP）」のように AI のアプリの名前が出ます。exe の欄には Chmonos.exe と出ます。
- AI のアプリは［許可］を25秒待ちます。間に合わなかったときは、［許可］を押してから、AI にもう一度頼んでください。
- AI にユーザータグや属性の表記揺れをまとめて直してもらうこともできます。まとめる・削除するときは、Chmonos に確認のウィンドウが1回出ます。
- 許可は、設定の「API」の「つないでいるソフト」で取り消せます。受け取ったトークンは `%LOCALAPPDATA%\Chmonos.Shared\mcp-tokens.json` に置きます。
- 非表示にした商品は AI にも見せません。設定で R-18 を表示しないことにしているときは、R-18 の商品も見せません。
- （次のバージョンから）AI に見せたいときは、設定の「API」の「つないでいるソフト」で、AI のアプリの行の「非表示の商品もAIに見せる」「R-18 の商品もAIに見せる」をオンにします。非表示と R-18 は別々に選べます。オフに戻すと、次に AI が問い合わせたときから、また見せません。AI 側からはオンにできません。
- 未特定のファイルは、見せない商品が候補に入っていれば見せません。除外したファイルは、どの商品の物か分からないので、ファイル名と場所がそのまま AI に渡ります。
- 見せた商品の名前や説明は、AI のアプリを通して、AI のサービスへ送られます。
- AI は保存した検索の条件も読めます。見せない商品やアバターを使っている条件は、AI には「隠した物を指す条件」とだけ伝え、ID も名前も渡しません。その条件を含む保存した検索は、AI が写して新しく保存することはできません（そのまま使って探すことはできます）。ただし、検索の文字や保存した検索の名前に書いた商品の名前は見分けられないので、そのまま AI に渡ります。
- AI に渡した商品の情報の扱いは、[使う前に](#使う前に) と同じです。

### Claude Code に登録する

PowerShell などで次を実行します。`C:\Tools\Chmonos\Chmonos.exe` は、Chmonos.exe を置いた場所に替えてください。

```powershell
claude mcp add --scope user chmonos -- C:\Tools\Chmonos\Chmonos.exe --mcp
```

- `--` より後ろが、Claude Code が起動するコマンドです。
- `--scope user` を付けると、どのプロジェクトでも使えます。付けないと、今のプロジェクトでだけ使えます。
- 登録できたかは、Claude Code で `/mcp` と打つと分かります。

### Claude Desktop に登録する

`%APPDATA%\Claude\claude_desktop_config.json` に次を書き、Claude Desktop を起動し直します。パスの `\` は `\\` と2つ重ねて書きます。

```json
{
  "mcpServers": {
    "chmonos": {
      "command": "C:\\Tools\\Chmonos\\Chmonos.exe",
      "args": ["--mcp"]
    }
  }
}
```

### Chmonos を2つ以上動かしているとき

どのデータを使うかを、`--mcp` の後ろに `--store <データの保存先>` で選びます。

```powershell
claude mcp add --scope user chmonos -- C:\Tools\Chmonos\Chmonos.exe --mcp --store D:\Chmonos
```

Claude Desktop では `"args": ["--mcp", "--store", "D:\\Chmonos"]` と書きます。

## 困ったとき

| 出たこと | すること |
|---|---|
| 「ポート … で待ち受けられませんでした。」 | ほかのアプリがそのポートを使っています。設定の「API」でポートを変えてください。 |
| `--headless` で起動しても何も起きない | 同じデータで Chmonos が既に動いています。通知領域のアイコンを確認してください。 |
| `401`（`unauthorized`） | トークンが違います。`api.json` の `token` を送ってください。作り直した後は新しいトークンに替えてください。 |
| `403`（`writesDisabled`） | 設定の「API」で「ほかのアプリからの変更を許す」（次のバージョンから「api.jsonのトークンからの変更を許す」）をオンにしてください。 |
| `403`（`scopeNotGranted`）（次のバージョンから） | そのツールには、その種類の変更が許されていません。設定の「API」の「つないでいるソフト」でチェックを入れてください。 |
| `403`（`clientTokenRequired`）（次のバージョンから） | 画面の操作を知るには、ソフトごとに許可を求めて受け取ったトークンを使ってください。 |
| `503`（`approvalUnavailable`）（次のバージョンから） | Chmonos のウィンドウを開いてから、もう一度許可を求めてください。 |
| `403`（`requestBlocked`）（次のバージョンから） | 使う人が拒否を続けたので止めています。設定の「API」の「止めているソフト」で止めを外してから、もう一度許可を求めてください。 |
| `409`（`namespaceTaken`）（次のバージョンから） | 名乗った名前空間を、名前の違うほかのソフトが使っています。別の名前空間で求めるか、設定の「API」の「つないでいるソフト」で前のソフトの許可を取り消してから求めてください（取り消した後は、ウィンドウで前のソフトを確認してから許可できます）。 |
| `409`（`nameTaken`）（次のバージョンから） | manifest を送り直して変えようとした名前を、同じ実行ファイルのほかのソフトが使っています。別の名前で送るか、設定の「API」の「つないでいるソフト」でそのソフトの許可を取り消してから送ってください。 |
| `404`（`eventNotFound`）（次のバージョンから） | 結果を返す通番が見つかりません。押されてから10分を過ぎたか、Chmonos が起動し直しました（`epoch` が変わります）。 |
| `409`（`itemBeingEdited`） | Chmonos の編集画面でその商品を開いています。編集を終えてから送ってください。 |
| `503`（`storeBusy`） | データの保存先を移している途中です。少し待ってから送ってください。 |
| `403`（`originNotAllowed`） | そのページのオリジンを設定の「API」の「許可するオリジン」に追加してください。 |
| `503`（`storeFormatTooNew`） | 新しいバージョンの Chmonos で使ったデータです。Chmonos を新しくしてください。 |
| AI が「Chmonos が動いていません」と答える（次のバージョンから） | Chmonos を起動して、設定の「API」で「APIを使う」をオンにしてください。 |
| AI が「Chmonos が 2 つ動いています」と答える（次のバージョンから） | 登録したコマンドに `--store <データの保存先>` を足してください（[Chmonos を2つ以上動かしているとき](#chmonos-を2つ以上動かしているとき)）。 |

誤りの答えは `application/problem+json` で、`code` に決まった名前が入ります。

# 外から使う API：URL と答えの形

> **要点**：[local-api.md](local-api.md) の URL と答えの形。URL はユーザが広めの案から削った（2026-10-12）。答えの中身は Chmonos.Query（HTTP を持たない問い合わせ層）が作り、
> **形の見本は期待する答えの試験（`Chmonos.Query.Tests/Golden/`）**。形を変えたら見本を書き直し（`CHMONOS_UPDATE_GOLDEN=1`）、差分を読んでから入れる。
> 「作った」は答えを作る処理と HTTP の口があること（2026-10-12）。使う人向けの説明は `manual/40-api.md`。

## URL

| URL | 中身 | 状態 |
|---|---|---|
| `GET /v1/health`・`GET /v1/version` | 動いているか・読み終えたか・読めなかった商品の数（ID は入れない。トークンなしで答えるので・点検30）／API のバージョン・保存の形の版・通番・まとめて書いている途中か・注意（トークンなし） | 作った |
| `GET /v1/openapi.json` | 仕様書（OpenAPI。コードから作る。トークンなし） | 作った |
| `POST /v1/clients/request`・`POST /v1/clients/request/result`・`GET /v1/clients/me` | 許しを求める（トークンなし。202 と `requestId`）・結果を取る（トークンなし。`wait` 秒まで待つ。許されたらトークンを1回だけ）・今のトークンの権限。形は [api-clients.md](api-clients.md) | 作った（2026-11-11） |
| `GET /v1/plugin/events?after=&wait=&epoch=`・`PUT /v1/plugin/subscriptions` | ソフトへの出来事（ソフトのトークンだけ。`after` より後を返し、無ければ `wait` 秒〔0〜30〕待つ）・見る画面の操作を選ぶ（`{"kinds": […]}`。許しの窓で許した種類だけ）。形は [plugins.md](plugins.md) | 作った（2026-11-12） |
| `GET /v1/plugin/current` | 今開いている画面と、そこで開いている物・選んだ商品（ソフトのトークンだけ。`watch.screen` を許したソフト。選択は `watch.selectionChanged` も許したときだけ）。形は [plugins.md](plugins.md)「開いた画面に付いていく」 | 作った（2026-11-27） |
| `GET`・`PUT /v1/plugin/menu`・`POST /v1/plugin/events/{seq}/result` | 右クリックなどに足す項目の宣言（ソフトのトークンだけ。足す・変わるときは人に聞き直して 202 `pending`）・押された項目の結果を返す（下のバーの文が替わる）。形は [plugins-menu.md](plugins-menu.md) | 作った（2026-11-12） |
| `GET /v1/changes?since=`・`GET /v1/events` | 変化の一覧と SSE | 作った |
| `GET /v1/failed-items` | 読めなかった商品の ID（手で壊した JSON など） | 作った |
| `GET /v1/display-settings` | 使う人の表示の設定（R-18 を表示しない・非表示の件数・消えた画像・サムネイルにする画像） | 作った |
| `GET /v1/items`・`GET /v1/items/{id}`・`POST /v1/items/batch` | 一覧（要約）・1件（詳細）・ID をまとめて詳細 | 作った（`ItemMapper`） |
| `GET /v1/items/{id}/description` | 説明文（見出しごとの文と表示用の HTML） | 作った（2026-10-14。形は下の「使い手の試作から足した物」） |
| `GET /v1/items/{id}/modifications`・`/notifications` | その商品を使っている改変・その商品の通知 | 作った |
| `POST /v1/search` | 式で検索（下）。答えは一覧（要約）と全体の数と続きの印 | 作った（`SearchEngine`） |
| `GET /v1/search/conditions` | 条件の種類・値の形・選択肢・切り替えの既定 | 作った |
| `POST /v1/search/facets` | 選択肢の件数（下） | 作った |
| `GET /v1/search/explain?q=` | 検索欄の文字列をどう読んだか | 後回し（2026-11-27・[local-api-internal.md](local-api-internal.md)「出す物を決めた」） |
| `GET /v1/saved-searches`・`/search-history` | 保存した検索・履歴（式に変換した物も添える） | 保存した検索は出す・履歴は後回し（2026-11-27）。保存の形から API の条件へ戻す変換が要る |
| `GET /v1/avatars`・`/v1/avatars/{id}` | 登録簿（名前・素体・持っているか・対応する商品の数・絵の場所） | 作った |
| `GET /v1/avatar-bases` | 共通素体（属するアバター・呼び方） | 作った |
| `GET /v1/files/lookup?path=`・`?hash=` | ファイル・フォルダから商品を逆に引く | 作った |
| `POST /v1/files/lookup`・`POST /v1/files/locations` | ハッシュ・場所をまとめて逆に引く・ハッシュから最後に数えた場所を引く。形と出す範囲は [local-api-stored.md](local-api-stored.md) | 作った（2026-11-11） |
| `GET /v1/unitypackages?avatar=` | 手元の `.unitypackage` と、その商品・対応アバター | 作った |
| `GET /v1/items/{id}/unitypackage-assets`・`POST /v1/unitypackages/lookup` | 包みの中身（GUID → パス）・GUID から包みと商品を逆に引く。形は [local-api-stored.md](local-api-stored.md) | 作った（2026-11-11） |
| `POST /v1/zip-images/lookup` | 画像の CRC と大きさから、それが入っている zip と商品を引く。形は [local-api-stored.md](local-api-stored.md) | 作った（2026-11-11） |
| `GET /v1/unity-scans` | Unity プロジェクトを調べた結果の控え（入っている商品と割合・手で置いた画像）。形は [local-api-stored.md](local-api-stored.md) | 作った（2026-11-11） |
| `GET /v1/folders`・`/v1/unresolved`・`/v1/excluded`・`/v1/volumes` | 登録したフォルダ・商品が決まっていないファイル・外したファイル・ドライブ | folders・excluded・unresolved は作った（2026-11-27。形は [local-api-internal.md](local-api-internal.md)「内部の一覧」）。volumes は後回し |
| `GET /v1/unresolved/candidates?hash=` | 未確定の自動検索の控え（対象ごとの候補）。形は [local-api-stored.md](local-api-stored.md) | 作った（2026-11-11） |
| `GET /v1/user-tags`・`/v1/attributes`・`/v1/categories`・`/v1/booth-tags` | 分類と件数（マスタに無いのに付いている物も返す） | 作った |
| `GET /v1/shops`・`/v1/shops/{key}` | ショップ（星・メモ・件数） | 作った |
| `GET /v1/modifications`・`/{id}`・`/v1/unity-projects` | 改変・Unity プロジェクト | 作った |
| `GET /v1/notifications` | 通知（既読・片付けた印つき） | 作った（変化の中身はまだ） |
| `GET /v1/notifications/archive`・`/archive/{month}` | 保管した通知（月ごと・新しい順・商品名で絞る・続きの印）。形は [local-api-stored.md](local-api-stored.md) | 作った（2026-11-11） |
| `GET /v1/recent`・`/v1/stats` | 最近の足跡・統計 | recent は作った（2026-11-27。形は [local-api-internal.md](local-api-internal.md)「内部の一覧」）・stats は後回し |
| `GET /v1/conversion-pairs` | 人が足した変換の組（元→先・ツール・メモ） | 作った（2026-11-27。形は [local-api-internal.md](local-api-internal.md)「内部の一覧」） |
| `GET /v1/saved-searches` | 保存した検索（名前・フォルダ・含める物・要約と、そのまま `POST /v1/search` に渡せる検索の式） | 作った（2026-11-27。形は [local-api-internal.md](local-api-internal.md)「内部の一覧」） |
| `GET /v1/extensions`・`GET /v1/extensions/{ns}` | ソフトが宣言した情報の欄（名前空間・表示名・ソフトの名前・持ち主か・欄。持ち主は `?include=hidden` で外した欄も） | 作った（2026-11-27。[local-api-extensions.md](local-api-extensions.md)） |
| `/v1/{items・modifications・files・shops}/{鍵}/extensions/{ns}`・`/v1/extensions/{ns}/data`（と後ろに `/memo`） | ソフトの情報の値とメモ欄（GET・PUT・PATCH・DELETE。ETag と 412） | 作った（2026-11-27。[local-api-extensions-api.md](local-api-extensions-api.md)） |
| `PUT /v1/extensions/{ns}/schema` | 情報の欄の宣言を丸ごと置き換える（持ち主だけ・書き込み `extensions`。型を変えると 409 `fieldTypeChanged`） | 作った（2026-11-27。同上） |
| `GET /v1/images/{itemId}/{name}`・`/v1/modifications/{id}/images/{name}` | 画像の本体（ブラウザの画面のため） | 作った |
| `GET /v1/stats`・アバターの登録簿・共通素体・ショップのメモ・ファイルのバリエーションの書き込み | 統計（画面と同じ集計・記録の値だけ）と、登録簿などを書く道。表と形は [local-api-registry.md](local-api-registry.md) | 作った（2026-12-04） |

アバター・素体・ショップから商品を引く専用の URL は作らない（検索の式で書く。ユーザ判断 2026-10-12）。

## 出す物を決めた・内部の一覧（2026-11-27）

[local-api-internal.md](local-api-internal.md) へ移した（内部の情報の仕分けの表・作る順・recent・folders・excluded・unresolved・取り込みの進み具合の形）。

## 商品の答え（`ItemDetail`・`ItemSummary`）

見本は `Golden/item-*.json`（既定）・`item-9800001-include.json`（全部を頼んだ答え）・`summaries.jsonl`。決まりだけ書く：

- **既定の答えは結果だけ**（ユーザ判断 2026-10-12「使わない情報は落として、聞かれた時だけ返す」）。どう決まったか・人が何を打ち消したかの帳簿と、長くなる一覧は
  `?include=` で頼まれたときだけ返す。**頼まなかった項目は項目ごと出さない**（頼んで中身が無ければ `[]` か null。「頼んでいない」と「無い」を見分けられる）。
  頼んで返すときは中の区別を潰さない（消した紐付けも状態つきで返す）。知らない名前は誤り（`unknownInclude`）。

  | include | 足す物 |
  |---|---|
  | `avatarLinks` | `avatarLinks`：紐付けの出どころ（`supportSection`・`supportList`・`tag`・`variation`・`h2Link`・`manual`）と状態（`confirmed`・`candidate`・`rejected`）、素体の紐付け、検出した日時 |
  | `allFiles` | 外した（`detached`）・上書きで残った古い版（`oldVersion`。`replaced` 付き）のファイル。既定は `present`・`missing` だけ |
  | `contents` | ファイルごとの zip の中の一覧 |
  | `images` | `images`：画像の全部（既定は `thumbnail` だけ） |
  | `meta` | `meta`：BOOTH の情報を最後に取った日時 |
  | `variationTargets` | `variationTargetSources`：バリエーションの向き先を、人が決めた行（`decided`。外した物 `rejectedAvatars`・`rejectedBases` つき）と検出した行（`detected`。設定に関わらず全部）に分けて保存のまま |
  | `contentUpdate` | `contentUpdate`：BOOTH で見つけた中身の更新の日時 `foundAt` と、その後に新しいファイルを取り込んだか `hasNewerFiles`。見つけていなければ `foundAt` が null（欄は返す。`meta` の `fetchedAt` と同じ形） |
  | `conversionTargets` | `conversionTargets`：変換扱いのつなぎ先の全部の行を保存の順で、状態（`confirmed`・`candidate`・`rejected`）つき。既定の `conversion.targets` は外した物を除く（`avatarLinks` と `compatibleAvatars` と同じ分け方） |
  | `extensions` | `extensions`：外のソフトの情報の値（名前空間 → 欄 → 値。メモ欄と隠した欄は入れない。値が無ければ `{}`）。1件と batch は全部の見える欄（[local-api-extensions-api.md](local-api-extensions-api.md)）。一覧（`GET /v1/items`）と検索（`POST /v1/search`）の要約も、受ける名前はこれだけで、メモリにある欄（`search: true`）の値だけ（[local-api-extensions-search.md](local-api-extensions-search.md)） |

  商品以外：改変（`/v1/modifications`・`/v1/items/{id}/modifications`）の `include=detached` で外した商品を `detached` 付きで返し、
  共通素体の `include=rejected` で人が「素体ではない」とした物を `isRejected` 付きで返す。アバターの「手で持っているにしたか」・バリエーションの BOOTH の中の状態・購入の「BOOTH にまだあるか」は返さない。
  ファイルの逆引き（`files/lookup`）は「このファイルは何か」への答えなので、外した物も状態つきで既定で返す。
- `name` は画面と同じ表示名、`boothName` は BOOTH の名前。`category` は画面と同じ実質の1つで、`categorySource` は `user`・`booth`。
- **対応アバター** `compatibleAvatars` は画面の検索と同じ数え方（人が消した紐付けと説明文のリンクを除き、**人が確認していない推定は数える**。`match` は `direct`・`viaBase`）。
  確認済みだけを対応として返すと、検索の答えと食い違う。一覧の要約の `avatarIds` も同じ物。
- ファイルの `state` は `present`・`missing`（と、頼んだときの `detached`・`oldVersion`）。`unityPackages` が null はまだ調べていない（空は調べて無かった）。中身は送らず場所だけ。
- ファイルの `registeredAt`（最初に記録した日時。v1.3.0 より前の物は null）・`downloadSource`（null はまだ読んでいない・中が両方 null は読んだが分からなかった）、フォルダの `registeredAt` は 2026-11-11 に足した（plan 32）。zip の中の一覧は `include=contents`。
- サムネイルは画面のカードと同じ1枚（設定に従う）。画像の `origin` は `booth`・`user`・`orphaned`、`role` は `booth`・`modified`・`other`。
- 購入の `kind` は `self`・`given`・`received`（保存の JSON の日本語の値ではなく、変えない英字）。

## 検索の式（`POST /v1/search`）

```json
{
  "where": { "and": [ { "text": "夏" }, { "not": { "condition": { "kind": "price", "min": 1000, "max": 2000 } } } ] },
  "includeHidden": true, "includeAdult": true,
  "textOptions": { "targets": ["name", "shop"], "caseSensitive": false },
  "sort": [ { "field": "wishCount", "order": "desc" } ],
  "cursor": null, "limit": 100
}
```

- 式の1段には `and`・`or`・`not`・`text`・`condition` のどれか1つ。深さ32段・葉200・枝も含めた段500まで（葉だけを数えると、空の枝を並べて越えられた・点検30）。
- `text` は検索欄の記法そのまま（前置き・`OR`・`-` も同じ）。**辞書で別表記に広げる処理は v1 では入れない**（画面でも既定は切。索引の控えが無いと保存先へ書くため。後から互換のまま足せる）。
- `textOptions` の中で省いた欄は画面の既定と同じ：`targets` は既定の対象、`caseSensitive`・`widthSensitive` は false、`kanaSensitive` は **true**（2026-11-28 に false から揃えた。`targets` だけ書くと、かなを黙って区別しなくなっていた。ユーザ判断）。
- `not` は葉まで下ろし、条件の葉では**画面の「除く」と同じ判定**（範囲・日付・属性は値の分からない商品も外す）。
- **絞らない値の条件**（「両方」・境の無い範囲）は種類を問わず「すべてに当たる」。`not` を付ければ何にも当たらない。
- 範囲・日付は送らなかった側を制限しない（両方送らなければ絞らない）。
- 並べる欄は `id`・`name`・`publishedAt`・`acquiredAt`・`wishCount`・`paid`・`fetchedAt`。値の無い商品は向きを問わず後ろ、同じ値は ID の順（並びは必ず一意）。
- `cursor` は前の答えの `nextCursor`。最後に返した商品の並べる値と ID を持ち、並べ方を変えて送られたら断る（`invalidCursor`）。中身は約束にしない。

### 条件（`condition`）

種類と値の形の一覧は `GET /v1/search/conditions`（見本 `Golden/search-conditions.json`）。保存の形をそのまま受けず、API の形で受けて変換する（`ConditionKinds.ToState`）。

| 形 | 種類 | 欄 |
|---|---|---|
| choice | saleStatus・adult・owned・gift・freePaid・favorite・hidden・brokenZip・missingFile・notOnBooth | `choice`（先頭が既定）・`options`（補助の切り替えを名前で） |
| list | category・boothTag・shop・unityProject・path | `values`・`match`（`any`・`all`。AND を持たない種類は OR）・`includeFavoriteShops`（shop） |
| avatar | avatar | `avatars`（ID）・`bases`（素体名）・`match`・`viaBase`（既定 true）・`ownedVariationsOnly`（既定 false・持っているバリエーションの分だけ）・`viaConversion`（既定 false・画面の「変換経由を含める」）・`matched`（既定 true）・`unspecified`（既定 false） |
| profile | profile | `sourceAvatars`・`sourceBases`（変換元・逆方向で当てる）・`destinationAvatars`・`destinationBases`（変換先・順方向）・`viaBase`（既定 true）・`includeUnconfirmed`（既定 true・確認待ちも含める）・`showCounterpart`（既定 false・片方だけのとき、組み合わせられるプロファイルも）・`requireBoth`（既定 false・両方送ったとき、両方を持つ商品のみ）。何も送らなければプロファイルの商品すべて。欄の中は OR だけ（2026-11-09） |
| range | wishCount・price | `min`・`max`・`source`（`paid`・`booth`）・`allVariations`・`includeUnknown`（price で false なら min・max が無くても値の無い商品を外す）・`ignoreOutliers`（既定 true） |
| date | publishedAt・acquiredAt | `from`・`to`（`YYYY-MM-DD`）・`scope`（`first`・`all`。入手日） |
| attribute | attribute | `ranges`（`name`・`min`・`max`。省いた側は端まで＝0・100）・`match` |
| userTag | userTag | `tags`（`top`・`subs`・`match`・`noSub`）・`match` |
| modification | modification | `modifications`（`avatar`・`modifications`・`match`）・`match` |
| editStatus | editStatus | `choice`（`unedited`・`edited`・`both`）・`fields`・`match`。`fields` にはほかのソフトの人が直せる欄を `ext:<名前空間>/<欄>` で書ける（2026-12-03。宣言に無い欄は断らず数えない・全部の項目が無い時と読み終える前は `not` でも当たらない。[local-api-extensions-search.md](local-api-extensions-search.md)） |
| updateNotice | updateNotice | `choice`（`updated`・`other`・`both`）・`fields`（種類）・`match` |
| extension | extension | `namespace`・`field`。値は欄の型で読み分ける：数は `min`・`max`（小数可）・`ignoreOutliers`（既定 true。宣言に `ignoreOutliers` がある欄で外れ値の商品を当てない。2026-12-02）、日付は `from`・`to`（`min`・`max` と一緒には書けない）、真偽は `choice`（`yes`・`no`・`both`）、選択肢と文字の一覧は `values`・`match`、`avatarList` は `avatars`（アバターの ID）・`bases`（共通素体の名前）・`match`、文字・URL は `values` に「含む」の字（全角半角・大文字小文字を畳む。幾つも書けて `match` で結ぶ。空の字は読まない。2026-12-05 より前は1つ目だけを読んでいた）。`matched`（既定 true）・`unspecified`（既定 false。両方 false は断る）。欄やソフトが無い・読み終えていない・まだ作っていない型の欄は当たらない（`not` でも。[local-api-extensions-search.md](local-api-extensions-search.md)）。`min`・`max` は小数も受けるので、スキ数・価格の小数は 400 |
| extensionGroup | extensionGroup | `namespace`・`group`（宣言の group の名前）・`rows`（`[{ "field": 欄, "value": 選択肢の値か yes・no }]`。行どうしは AND、書かない欄は指定なし。同じ欄の2行は 400）。`matched`・`unspecified` は部品に1つで、記録の無い商品は group のどの欄にも値が無い商品。無くなった行は絞らず、group ごと無い・読み終えていない時は当たらない（`not` でも）。行ごとの件数は facets の `extension:<名前空間>/<欄>` に、ほかの行を `where` に書いて数える（[local-api-extensions-search.md](local-api-extensions-search.md)「欄をまとめる（group）」） |
| recent | recent | `recent`（`used`・`viewed`・`added`）・`fromDays`・`toDays`・`matched`（既定 true・記録のある商品）・`unspecified`（既定 false・記録の無い商品。画面の「表示するもの」。両方 false は断る） |
| savedSearch | savedSearch | `values`（保存した検索の名前を1つ。名前の一覧は `GET /v1/saved-searches`）・`useText`（既定 true・元の検索文字列も照らす）。今の中身で当て、表示順・表示の形は使わない。別表記は広げない。名前が無い・輪のときは何にも当たらない（`not` では全部が通る。2026-11-27） |

読めない値は既定で読まず、決まった名前の誤りで返す（`unknownCondition`・`invalidChoice`・`invalidOption`・`invalidCondition`）。
編集状況の「取り込みの③待ちは未入力に数えない」は API では分からないので、待っていない物として数える。

## 選択肢の件数（`POST /v1/search/facets`）

`{ "where": …, "fields": ["category", "boothTag", "shop", "avatar", "userTag", "attribute"] }` → `{ "total": 2, "fields": { "category": [ { "value": "3D衣装", "name": null, "count": 1 } ] }, "avatarGroups": { "matched": 0, "unspecified": 2 } }`

- 数えるのは `where` の結果の中。画面は「自分の条件は自分を除いて数える」が、式は木なので「自分」を決められない。数えたい欄の条件を外した式を送ってもらう。
- `avatar` は画面の検索と同じ数え方の対応アバターごと。`avatarGroups` は対応アバターの「対応している」「対応の指定が無い」の数。`userTag` は `大分類` と `大分類/小分類`。`attribute` は評価した商品の数。
- プラグインの情報は `extension:<名前空間>/<欄>`（`search` を付けた欄。`fields` を省いた時は数えない）。選択肢は値ごと（`name` は表示名）、真偽は `yes`・`no` ごと、文字の一覧は値ごと、`avatarList` はアバターの ID ごと（`name` は付けない）、数・日付・文字・URL は値ごとに数えない（`[]`）。どの型も `extensionGroups: { "extension:…": { "matched": 値のある数, "unspecified": 値の無い数 } }`（頼まなければ `null`）。宣言に無い欄・`search` の無い欄は 400 `unknownFacet`、読み終えていない欄は 0 件。
- 読み終えていない拡張の欄（頼んだ `extension:` の欄と、`where` の条件に使った欄）は、答えの `extensionsUnavailable: [{ "field": "名前空間/欄", "reason": "loading" | "failed" }]` に挙げる（ある時だけ。検索・一覧の答えも同じ。2026-12-03・[local-api-extensions-search.md](local-api-extensions-search.md)「メモリに持つ欄」）。

## SSE（`GET /v1/events`）の出来事

| 出来事 | 中身 |
|---|---|
| `changed` | 通番と、変わった物の種類・ID |
| `reloaded` | 全部を読み直した（外の道具も全部を取り直す） |
| `busy` | まとめて書く操作の始まり・終わり（種類つき） |
| `formatTooNew` | 保存の形が新しくなり、答えられなくなった |
| `stopping` | API が止まる |

- 切れたら `Last-Event-ID`（通番）でつなぎ直し、飛んだ分は `/v1/changes` で取る。

## 2026-10-14 に足した物

使い手の試作（自作の Web ページ・Unity のエディタ）が書いた不足から足した。上の表の説明文の行（「まだ」）は、ここで作った。

| URL・欄 | 要求 | 答え |
|---|---|---|
| `GET /v1/items/{id}/description` | なし | `{ id, summary, sections: [{ heading, text }], html }`。誤りは 404 `itemNotFound`・503 `descriptionUnreadable` |
| `GET /v1/images/{itemId}/{name}`・`/v1/modifications/{id}/images/{name}` の `?format=`・`?size=` | `format`：`png`・`jpeg`（`jpg` も同じ）。`size`：長い辺の画素 16〜2048 | 書き直した画像（`image/png`・`image/jpeg`）。誤りは 400 `invalidFormat`・`invalidSize`、422 `imageUnreadable` |
| `ItemSummary`（一覧・検索の要約）の欄 | — | `priceText`・`publishedAt`・`acquiredAt`・`wishCount`・`paid` を足した |
| `POST /v1/search`・`/v1/search/facets` の `hasUnityPackage`（`GET /v1/items` の `?hasUnityPackage=` も） | `true`・`false`。省けば絞らない | 絞った答え（`total`・続きの印も絞った後の数） |
| `POST /v1/items/batch` の `include` | カンマ区切りの文字列に加え、名前の配列 | 今までと同じ。配列の中の null・数は 400 `invalidInclude` |

- **説明文**：`summary` は BOOTH の商品の短い説明（画面の商品ページの説明の最初の欄）、`sections` は見出しごとの素の文（画面の見出しごとの欄と同じ `H2Sections`）、
  `html` は保存先の `items/{id}.h2.html` そのまま（アプリの読み口 `ItemRepository.LoadDescriptionHtmlAsync`）。動く物は保存するときに取り除いてある（`H2SectionExtractor`）ので、別の無害化はしない。
  中の画像・リンクは BOOTH の場所を指すので、ページに表示すると BOOTH へ取りに行く（外の道具の問い合わせで、Chmonos の 1本ずつの門は通らない）。
  写しが説明文を落としているとき（アプリと控えを共有しない）は記録のファイルから読む。説明が無い商品は誤りにせず空で返し、読めないときだけ 503。
  一覧や詳細に入れないのは、長く、写しにも持たない物だから。
- **画像**：省けば今までどおり元のファイル（多くは WebP）。書き直すのは Core の `ImageConversion`（復号の守りは保存のときと同じ `ImageLimits.Safe`・寸法の上限）。
  拡大はしない。`size` だけなら元の形式で縮める。JPEG は透けた所を白で埋める。範囲を 2048 までにしたのは、保存の長辺が 384（改変 768・店のバー 1200）で、それより大きく頼む理由が無いため。
- **要約の並べる欄**：値は並べ替えの鍵と同じ関数（`SortFields`）から出す（`SearchEngineTests` で鍵と突き合わせる）。
  `acquiredAt` は並べ替えの `acquiredAt` と同じ「購入1件の日付のうち最も早い物（購入記録が無ければ商品の入手日）」で、詳細の `acquiredAt` も同じ値（2026-10-14 に揃えた。商品の入手日の欄そのものは詳細の `acquiredAtEntered`）。
  `paid` は自分用に払った額の合計（額を1つも入れていなければ null、無料は 0）。`priceText` は詳細と同じ BOOTH の値段の表示で、並べる欄ではない。
- **hasUnityPackage**：判断は `/v1/unitypackages` とカードの右クリックと同じ（単体の unitypackage・ある zip の中（要約がまだなら中身の一覧から）・見つかっている登録したフォルダの中。`UnityHandoff.HasRecordedPackage`）。
  検索の条件（`condition`）の種類にはしない（条件は画面の絞り込みと同じ物だけ。画面に無い）。非表示・R-18 と同じく、式より先に絞る。
- **中身を見る条件「Unityプロジェクト」は API に無い**（API は保存先の外を調べない）。`unityProject` は改変に紐付けた物で絞る方。画面が前に調べた結果の控えは `GET /v1/unity-scans` で読める（2026-11-11。調べ直さない。[local-api-stored.md](local-api-stored.md)）。
- **条件 `unityProject`**：場所は `UnityProjectPath.Normalize`（前後の空白・区切りを `\` に・`..` を畳む・末尾の区切りを落とす）で揃えて照らす。大文字小文字は区別しない（今までどおり）。改変の画面の比べ（`ModificationService.SamePath`）も同じ揃え方（2026-11-10）。
  改変に結ぶ `PUT /v1/modifications/{id}/unity-project` も同じ関数で揃えてから書く。画面の条件も同じ索引（`ModificationUsage`）を引くので、画面と API は同じ答え。保存した値は書き換えない。

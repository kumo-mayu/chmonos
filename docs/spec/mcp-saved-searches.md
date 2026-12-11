# MCP の道具：保存した検索

> **要点**：2026-12-04 に足した保存した検索の道具。読む `list_saved_searches` と、書き込みの道具5個（ユーザ判断「足した書き込みは全部 MCP の道具にも出す」「進めましょう」）。
> **表示の設定で隠す物を指す条件は、ひとまとまりごと印 `{ "withheld": { reason, kind } }` に替えて渡し、印を送り返されたら断る**（下の「隠した物を指す条件」）。
> 通訳の決まり（許し・上限・表示の設定）は [mcp.md](mcp.md)、API の道は [local-api-saved-searches.md](local-api-saved-searches.md)・読む口の形は [local-api-internal.md](local-api-internal.md)「内部の一覧」。
> **コード**：`Chmonos.Mcp/ChmonosSavedSearchTools.cs`・`Chmonos.Mcp/SavedSearchShaper.cs`。試験 `Chmonos.Mcp.Tests/McpSavedSearchToolTests.cs`。**経緯**：[docs/history/api-organize-writes-2026-12-04.md](../history/api-organize-writes-2026-12-04.md)。

## 道具

書き込みの種類は `edit`（2026-12-11 に許可を5つにまとめた。[api-clients.md](api-clients.md)「許可の種類」）。

| 名前 | API |
|---|---|
| `list_saved_searches` | `GET /v1/saved-searches`（読む。種類は要らない。通訳が全頁を引き、`query`（名前・フォルダ）・`offset`・`limit` で区切る） |
| `add_saved_search` | `POST /v1/saved-searches`（`search` は API の本文の形 `{where, textOptions}` のまま渡す。戻せない式は API の 400 の文を返す） |
| `rename_saved_search` | `PUT /v1/saved-searches/name` |
| `move_saved_search_to_folder` | `PUT /v1/saved-searches/folder`（`folder` を省くとフォルダの外へ） |
| `reorder_saved_searches` | `PUT /v1/saved-searches/order` |
| `delete_saved_searches` | `POST /v1/saved-searches/delete`（確認の窓・`destructiveHint`） |

- 1件の形：`name`・`folder`・`view`・`sort`・`keepSort`・`keepView`・`search`・`unconverted`・`inCycle`、伏せた時だけ `withheldConditions`（伏せた数）。
  API の要約 `summary` と検索文字列 `text` は渡さない（条件の言い直しなので、伏せた条件が漏れる。検索文字列は `search` の `text` の葉にある）。
- 足す・名前の変更・フォルダの答えは、書いた1件を同じ形で返す（書いた後の1件が読めなければ「変えました」の文）。並べ替えの答えは名前・フォルダ・形の並びだけ（一覧は `list_saved_searches` で読む）。
- 保存した検索をそのまま使って探すときは、`search_items` の `where` に条件 `savedSearch`（名前）を渡す（道具の説明に書く。伏せた `where` を AI が組み直さないように）。
- 許しを求める時の種類に `savedSearches`（今は `edit`）が加わった（前に許したトークンは求め直さない）。

## 隠した物を指す条件（2026-12-04）

保存した検索の条件には、非表示にした商品（と、設定で隠す R-18）のアバターの ID が入り得る。ほかの道具は隠す物を答えから落とすが、条件は ID だけを抜くと意味が変わる。
人が通訳に「AIに見せる」を許した分（2026-12-04・[mcp.md](mcp.md)「表示の設定」）は隠す物に入らず、印に替えない。

- **決まり**：照らす単位（API の書き出しの一番上の `and` の1つ。条件1つなら `where` そのもの）のどこかが隠す物を指せば、**その単位を丸ごと** `{ "withheld": { "reason": "displaySettings", "kind": <条件の種類か text> } }` に替える。
  `not`・`or` も単位ごと替え、同じ条件の中の見せてよい ID も残さない。印には種類だけを書き、ID・名前・値は写さない。保存した検索そのものは名前・ほかの条件とともに出す。
- **退けた案**：
  - ID だけ抜く：条件が広がる（`avatars` が空なら何も絞らない）。AI がそれを読んで送り返すと、黙って広い保存ができる。
  - 保存した検索ごと出さない：名前と、隠した物と関係の無い条件まで使えなくなる。名前は書き込みの道具の答えに既に出ている。
  - 印の方は「隠した物を指す条件がある」ことは分かるが、ほかの道具も落とした数（`omittedByDisplaySettings`）を出しているので同じ程度。
- **隠す物を指す**とみなす物：
  - `avatars`・`sourceAvatars`・`destinationAvatars`（対応アバター・プロファイル・ほかのソフトの `avatarList`）に隠す商品の ID がある。
  - `modifications` のアバター（`avatar`。改変の名前はアバターの名前を含むことが多い）が隠す商品。
  - `bases`・`sourceBases`・`destinationBases` の共通素体が、隠す物を含み見せてよい仲間が残らない物（`list_avatar_bases` が行ごと落とす物と同じ。素体の名前は隠したアバターの名前と同じことが多い）。人が「素体ではない」とした素体も含めて引く。
  - 検索文字列の葉に、隠す商品の ID が語として入っている（`id:` の前置きで名指しできる。前後が英数字なら別の語）。
  - 知らない条件の種類・知らない欄・読めない形（fail-closed。後から ID を持つ種類が足されても漏らさない。種類の表は `SavedSearchShaper.KnownKinds`）。
- **見分けない物**［要確認］：検索文字列・条件「フォルダ」の場所・保存した検索の名前に書いた**商品の名前**（ありふれた語と区別できない）。入れ子の条件 `savedSearch` は名前だけで、中を開かない（中は一覧のその1件で伏せる）。
- **送り返し**：`add_saved_search` の `search`・`search_items` の `where` のどこかに `withheld` があれば、API に送る前に断り、`savedSearch` の条件で使うよう文で言う（印は API の式としても 400 だが、印だけ消して送り直すと広がるので理由を言う）。
- 表示の設定と隠す商品の ID は呼び出しのたびに読む（`Visibility.LoadAsync`。集めきれなければ断る）。書き込みの道具は**書く前に**読む（書いた後に断ると、済んだ書き込みを誤りと言い、送り直しが 409 になる）。
- **切り詰め**：答えの共通の切り詰め（入れ子の一覧30件・文字300字）は条件に当てない（切った値を送り返すと、切った値で保存される）。通訳の側で件数を半分ずつ減らし、1件でも 8,000字に収まらなければ、その1件の `search` を `{ "withheld": { "reason": "tooLong" } }` に替える。

## 試験

`McpSavedSearchToolTests`：許しで種類を求める・消すの窓・足すは API へそのまま・戻せない条件と今ある名前・並べ替え。
隠した物：隠したアバターと見せてよいアバターを含む条件は単位ごと印になり、足した答えと一覧で同じ・隠した物を指さない条件は API の形のまま・検索文字列の `id:` と除く（`not`）・印を送り返すと足すも探すも命令を流さず断る・表示の設定で R-18 を隠して読み直すと次の一覧で印になる。
伏せる処理を外すと隠した物の試験が落ちる事を確かめた（2026-12-04）。試験の台は保存した検索の命令だけを保存先に当て（`applySavedSearches`）、見張りの代わりに直に読み直す（実時間を待たない）。
道具の数と印は `McpBridgeTests`。

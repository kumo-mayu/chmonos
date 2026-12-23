# MCP の道具：最近・フォルダ・除外・未特定・変換の組

> **要点**：API の内部の一覧（[local-api-internal.md](local-api-internal.md)「内部の一覧」）を読む道具5個（ユーザ判断 2026-12-23「5 つとも出す」）。読むだけで、変えるのは画面。
> 許し・上限・表示の設定の決まりは [mcp.md](mcp.md)。コードは `Chmonos.Mcp/ChmonosTools.Internal.cs`、試験は `McpInternalListToolTests`。

| 名前 | 中身（API） | 区切り方 |
|---|---|---|
| `list_recent` | `GET /v1/recent` を `kind`（`viewed` 既定・`used`・`added`）の新しい順に並べ直す。その日時の無い商品は出さない | `offset`・`limit` |
| `list_folders` | `GET /v1/folders`（`query`＝商品名・場所、`missing_only`） | `offset`・`limit` |
| `list_excluded_files` | `GET /v1/excluded` | `cursor`・`limit` |
| `list_unresolved_files` | `GET /v1/unresolved` | `cursor`・`limit` |
| `list_conversion_pairs` | `GET /v1/conversion-pairs` | `offset`・`limit` |

- **区切り方が2つある理由**：最近・フォルダ・変換の組は、通訳の側で並べ替える・絞るので全部の頁を引く（200件×100頁まで。超えたら断る）。
  未特定・除外は数万件になり得るので、API の続きの印をそのまま渡し、長すぎれば `limit` を半分にして引き直す（`search_items` と同じ）。

## 表示の設定で隠す物

落とした行の数は、ほかの道具と同じく `omittedByDisplaySettings` に添える。

- 最近・フォルダ：隠す商品の行を落とす。落とした数は `kind`・`query`・`missing_only` で絞り込む**前**の数。絞り込んだ後の数を返すと、隠した商品の名前を AI が数から探れる。
- 未特定：候補（`candidateItemIds`・`samePathItemIds`）か `notOnBooth` に隠す商品の ID があれば**行ごと**落とす。ID だけ消しても、場所のファイル名が商品を言い当てる。
- 変換の組：どちらかの端が、隠すアバターか、見せてよい仲間の残らない共通素体（`list_avatar_bases` が行ごと落とす素体）なら、組ごと落とす。
- 除外：記録に商品の ID が無いので落とせない。場所のファイル名はそのまま渡る。

未特定の `zoneHostUrl`・`zoneReferrerUrl`（ダウンロード元の URL）は渡さない。署名などが付き得て、AI の提供元へ出ていくため。商品の手掛かりは `candidateItemIds` にある。

# MCP の道具：統計・アバターの登録簿・ショップのメモ・バリエーション

> **要点**：2026-12-04 に足した道具（ユーザ判断「足した口は全部 MCP の道具にも出す」）。読む `get_stats` と、書き込みの道具5個。
> 通訳の決まり（許し・上限・表示の設定）は [mcp.md](mcp.md)、API の道は [local-api-registry.md](local-api-registry.md)。コードは `Chmonos.Mcp/ChmonosTools.Registry.cs`。

## 道具

| 名前 | 中身（API） | 種類 |
|---|---|---|
| `get_stats` | 統計（`GET /v1/stats`）。`part`：overview（数だけ。既定）・spending・disk・counts・attributes | 読む |
| `update_avatar` | アバターの `name`・`add_aliases`・`remove_aliases`・`owned`・`memo`（渡した項目だけ。API の道を項目ごとに順に呼ぶ） | `avatars` |
| `set_avatar_base` | アバターを素体に入れる（`action: set`）・外す（`remove`） | `avatars` |
| `edit_avatar_base` | 素体を足す（`add`）・名前を変える（`rename`）・画像を付ける（`set_image`。`image_path` はこの PC のファイル） | `avatars` |
| `set_shop_memo` | ショップのメモ | `tags` |
| `set_file_variations` | ファイルのハッシュ → バリエーション ID（null で外す） | `variations` |

- 書き込みの道具は `readOnlyHint: false`・`destructiveHint: false`（どれも取り返しがつく）・`idempotentHint: false`。読む道具は今までどおり。
- 許しを求めるときに、道具の種類（`avatars`・`tags`・`variations`）を求める。人は窓で外せる。外した種類の道具は API の 403 の文（「Chmonos の設定の…で許してください」）を返す。
  前から許していた通訳は書き込みの種類を持っていないので、書き込みの道具は 403 になる。設定の「つないでいるソフト」で種類を足して使う（許しは広げない。黙って広がらない）。
- **表示の設定で隠す商品には書かない**：アバター・商品の ID が非表示か隠す R-18 なら、API に送る前に「隠している商品なので変えません」で断る（読む道具が答えない物を、ID を知っていても触らせない）。
- `get_stats` は API に `includeHidden=false`・`includeAdult=<表示の設定>` を渡し、隠す商品を集計から外す。そのうえで商品・アバターを名指しする行を表示の設定で落とす（`omittedByDisplaySettings`）。
- `edit_avatar_base` の add・rename の答えから、素体の仲間の ID（`members`）と素体の商品（`itemId`）を落とす（隠したアバターが仲間にいると ID が出る。仲間は `list_avatar_bases` で表示の設定に従って読む）。
- `update_avatar` は途中で断られたら、そこまでに変えた項目を断りの文に添える（1回で全部を変える道は API に無い）。
- `edit_avatar_base` の `set_image` は、拡張子で画像（png・jpg・webp・gif）に絞り、完全なパスと 20MB までを読む前に確かめる。画像として読めるかは Chmonos が確かめる。
- 空文字で名前を戻す・メモを消すため、`name`・`memo` は空文字も値として読む（ほかの道具の文字列の引数は空を「渡していない」に倒す）。
- 出さなかった物：素体を消す・画像を外す・素体を1つにまとめる（API も出していない）。

## 試験

`Chmonos.Mcp.Tests` の `McpRegistryToolTests`（許した種類で API の道へ届く・許されていない種類・隠した商品・おかしな引数・統計の部分と隠した商品）と、
`McpBridgeTests` の道具の数と印・求める種類。

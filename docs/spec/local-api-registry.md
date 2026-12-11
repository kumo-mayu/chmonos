# 統計・アバターの登録簿・ショップのメモ・バリエーションの道

> **要点**：統計を読む道と、アバターの登録簿（名前・別名・持っているか・メモ・共通素体）・共通素体（足す・名前の変更・画像）・ショップのメモ・ファイルとバリエーションの対応を書く道（2026-12-04・ユーザ判断「1-7は全部足しても良い」の 3・5・6・7）。
> 守り・同期・答えの決まりは [local-api.md](local-api.md)、許しの種類は [api-clients.md](api-clients.md)、AI の道具は [mcp-registry.md](mcp-registry.md)。コードは `Chmonos.Api/ApiRegistryEndpoints.cs`・`Chmonos.Query/StatsAnswers.cs`。

## 決めたこと

- [決定] 書き込みは今までどおり `UiCommand` を通す（画面と同じ命令）。書く前の確かめは保存先の今の記録で行い（点検38と同じ）、答えは写しから作る。取り込みの途中は 202。
- [決定] **取り消せない操作は出さない**：素体を消す（`DeleteBase`）・素体の画像を外す（`RemoveBaseImage`。画像のファイルも消える）・名前の変更で別の素体と1つにする（統合）。
  確かめの窓を API から出す仕組みが入った後に足す（別の担当が作っている）。名前の変更は、変えた先の名前の素体が既にあれば（消した素体も）409 `baseNameTaken` で断る。大文字小文字だけの違いは同じ素体なので通す。
  決め手は登録簿の錠の中の確かめ（`UiCommand.RenameBase` の `NoMerge`・`AvatarService.RenameBaseWithoutMergeAsync`）。既にあれば登録簿・画像・商品の記録・保存した検索・変換の組のどれも書き換えずに `CommandResult.BaseNameTaken` を返す。入口の確かめは早く断るためだけ（Codex の点検 2026-12-06・1件目：前は入口だけで確かめ、別の素体2つを同じまだ無い名前へ同時に改名すると、後の方が統合になって画像が消えた）。
  [local-api.md](local-api.md)「出す範囲」の「名前の変更は画面に残す」は、共通素体の名前については 2026-12-04 のユーザ判断で外した（統合しない形に限る）。
- [決定] 推定を確定する道は作らない。アバターの登録・扱いの判定（`RegisterAvatar`・`SetAvatarOverride`）と BOOTH への確かめ直し（`RecheckAvatar`）は出さない。
- [決定] 素体へ入れるのは一覧にある素体だけ（400 `unknownBase`）。命令は無い名前なら素体を作るが、綴りの違いで素体が増えないよう、作るのは `POST /v1/avatar-bases` に分けた。
- [決定] 別名は2字から（画面と同じ。命令は1字を黙って捨てるので、API は 400 `invalidAlias` で断る）。

## 統計（`GET /v1/stats`・読むだけ）

画面の統計と同じ関数（`StatsService.Build`）を写しの商品と登録簿に通す。数え方を2か所に持たない。

- 引数：`includeHidden`・`includeAdult`（既定 true。画面の統計の切り替えと同じ `StatsScope`）。
- 答え（`StatsAnswer`）：`ownedCount`・`knownCount`・`spending`（自分用の支出・ギフト・贈った分・月と年・ショップ・カテゴリ・タグ・価格帯・値上がり／値下がり・販売終了）・
  `disk`（`logicalBytes`・`physicalBytes`・`duplicateBytes`・`reclaimableBytes`・重複の組 `duplicates`・カテゴリごとの容量・重い商品）・
  `counts`（カテゴリ・タグ・小分類・アバターごとの件数・アバターごとの着られる数・スキ数・月ごとのカテゴリ）・`attributes`（分布・相関）・`backlog`（未確定・タグ無し・見つからない・積み・非表示）。
- **返す物は記録の値だけ**：大きさ・ハッシュ・フォルダを測った値はどれも取り込みのときの記録。API の呼び出しでファイルを読み直したり、ハッシュを取り直したり、フォルダを測り直したりしない
  （重複の一覧は記録したハッシュを比べるだけ。`DuplicateFinder` は元から記録だけで数える）。
- 未確定の数は写しに持たない記録なので、`/v1/unresolved` と同じ使い回し（ファイルの大きさと日時が同じ間は読み直さない）で数える。
- 同じ写し・同じ範囲・同じ未確定の数なら作った答えを使い回す（写しは書き込み・取り込みで差し替わるので、古い答えは返らない）。
- 返さない物：画面の期間の絞り込み（年・直近 n ヶ月。画面だけの見方）・お金の入っていない商品の ID の一覧（`unpricedItemCount` の数だけ。ID の一覧は画面の「編集で開く」用）。
- 値が求められない平均・相関（値が全部同じなど）は `null`（JSON は NaN を書けない）。

## 書き込みの道

| 道 | 送る物 | 種類 | 命令 |
|---|---|---|---|
| `PUT /v1/avatars/{id}/name` | `{"name"}`（空か null で自動の名前に戻す） | `avatars` | `SetAvatarName` |
| `POST /v1/avatars/{id}/aliases`・`…/aliases/remove` | `{"text"}`（外すのは今ある別名だけ。404 `aliasNotFound`） | `avatars` | `AddAvatarAlias`・`RemoveAvatarAlias` |
| `PUT /v1/avatars/{id}/owned` | `{"value"}` | `avatars` | `SetAvatarOwned` |
| `PUT /v1/avatars/{id}/memo` | `{"memo"}`（null か空で消す） | `avatars` | `SetAvatarMemo` |
| `PUT /v1/avatars/{id}/base` | `{"baseName"}` | `avatars` | `SetAvatarBase` |
| `POST /v1/avatars/{id}/base/remove` | `{"baseName"}`（今入っている素体だけ。手で決めた所属が無ければ名前から推した所属を見る。404 `notInBase`） | `avatars` | `RemoveAvatarFromBase` |
| `POST /v1/avatar-bases` | `{"name"}`。答えは `outcome`（added・restored・alreadyThere）と素体。足した・戻したら 201、もうあれば 200 | `avatars` | `AddBase` |
| `POST /v1/avatar-bases/rename` | `{"name", "newName"}`。答えは素体と書き換えた商品の数 | `avatars` | `RenameBase` |
| `PUT /v1/avatar-bases/image?name=` | 本文は画像のバイト列（20MB まで・413 `bodyTooLarge`。画像として読めなければ 400 `notImage`）。204 | `avatars` | `SetBaseImage` |
| `PUT /v1/shops/{key}/memo` | `{"memo"}`（星は変えない。無いショップは 404） | `tags` | `ChangeShopNote` |
| `PATCH /v1/items/{id}/file-variations` | `{"variations": {"<ハッシュ>": ID か null}}`（その商品のファイルと種類だけ。400 `unknownFile`・`unknownVariation`） | `variations` | `SetFileVariations` |

- アバターは登録簿でアバターとして扱っている物だけ（400 `unknownAvatar`。対応アバターの道と同じ）。答えはそのアバター（`/v1/avatars/{id}` と同じ形）。
- 素体の名前は URL に入れない（`/` を含む名前が道を分ける）。本文か `?name=` で渡す。
- 素体の名前の変更は、宣言している商品の記録・保存した検索の「base:名前」も書き換えるので、写しの読み直しにそれも入れる。画面へは `avatarBases` で知らせ、画面は改名の後と同じく検索の写しごと読み直す。
- 素体の名前の変更は商品のバッジ（編集画面で開いている商品の 409）を取らない：命令は商品の素体の欄だけを錠の中で今の値に当て（`ChangeLocalAsync`）、
  編集画面の保存はその欄を持たない（`LocalOwners.EditScreen` に `AvatarBases` が無い）ので、後の保存で前の名前に戻らない。画面の改名もバッジを取らない。
- ファイルのバリエーションは商品の記録に書くので、編集画面で開いている商品は 409（ほかの商品の道と同じバッジ）。
- 画面へ知らせる種類：`avatars`（登録簿。候補を作り直し、アバターの管理を開いていれば読み直す）・`avatarBases`・`shops`・`items`。
- 素体の画像の大きさの上限 20MB は、BOOTH から画像を受け取る上限（`BoothClient.MaxImageBytes`）に揃えた。商品の画像と同じ圧縮を通す。

## 後で足す物

- 素体を消す・素体の画像を外す・素体を1つにまとめる（確かめの窓が API に入ってから）。
- 素体の配布商品・並び・衣装の互換を広げるか（`SetBaseItemId`・`SetBaseMemberOrder`・`SetBaseInferClothing`）：今回の依頼に無かったので足していない。

## 試験

`Chmonos.Api.Tests` の `ApiRegistryTests`（本物の `CommandHandler` とアバターの作業。各道の成功・種類の無いトークンの 403・不正な入力）・`ApiStatsTests`（作り物の商品で容量・重複・件数・範囲）・
`ApiNoBoothTests`（流す命令に足した物が BOOTH に触らない）。

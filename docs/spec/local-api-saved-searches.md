# 外から使う API：保存した検索の書き込み

> **要点**：2026-12-04 にユーザ判断「1-7は全部足しても良い」の 2 として足した、保存した検索の足す・名前の変更・フォルダへの出し入れ・並べ替え・消す。種類は `savedSearches`「保存した検索」（api.json のトークンには渡さない）。
> 足す時の条件は読む口 `GET /v1/saved-searches` の `search` と同じ形で、**保存の形に戻すと条件が変わる式は 400 で断る**。同じ名前は 409（画面の「既にあります」と同じ）。消すは改変の削除と同じ確かめの窓を通す（窓・信頼・202 と問い合わせは [local-api-organize.md](local-api-organize.md)）。
> **コード**：`Chmonos.Api/ApiSavedSearchWrites.cs`・条件を戻す `Chmonos.Query/Search/SavedSearchImport.cs`・要求の形 `Chmonos.Query/SavedSearchRequests.cs`・並べ替え `Core/Services/SavedSearches.Reorder`・画面の受け `App/ViewModels/MainViewModel.ApiWrites.cs`。
> 試験 `Chmonos.Api.Tests/ApiSavedSearchWriteTests.cs`・`Chmonos.Query.Tests/SavedSearchApiListTests.cs`（戻す）・`Chmonos.App.Tests/SavedSearchApiWriteTests.cs`（画面）。
> **経緯**：[docs/history/api-organize-writes-2026-12-04.md](../history/api-organize-writes-2026-12-04.md)。

## 道

書き込みは全部 `UiCommand.ChangeSavedSearches`（画面と同じ命令。変え方を関数で渡し、錠の中で今の並びに当てる）。BOOTH へは問い合わせない。

| すること | URL | 送る物 | 答え | 窓 |
|---|---|---|---|---|
| 足す | `POST /v1/saved-searches` | `{"name", "folder"?, "search"?, "view"?}` | 201 と1件（`GET` の1件と同じ形） | なし |
| 名前を変える | `PUT /v1/saved-searches/name` | `{"name", "newName"}` | 200 と1件 | なし |
| フォルダへ出し入れ | `PUT /v1/saved-searches/folder` | `{"name", "folder"}`（null か空でフォルダの外へ） | 200 と1件 | なし |
| 並べ替える | `PUT /v1/saved-searches/order` | `{"names": [...]}` | 200 と一覧の1ページ目 | なし |
| 消す | `POST /v1/saved-searches/delete` | `{"names": [...]}`（200件まで） | 窓なら 202、信頼したソフトは 204 | あり |

- 取り込みの途中は 202 `{busy}`（ほかの書き込みと同じ）。
- 誤りの code：`savedSearchNotFound`（404）・`savedSearchNameTaken`・`savedSearchCycle`（409）・`unsupportedSearch`・`sortNotAccepted`・`invalidView`・`invalidName`・`duplicateIds`・`tooMany`（400）、条件の値の誤りは `POST /v1/search` と同じ code（`unknownCondition`・`invalidChoice`・`unknownTarget` など）。
- 名前・フォルダは前後の空白を落とし、100 文字まで（画面の名前の欄と同じ）。比べ方は画面と同じ（大文字と小文字・前後の空白は同じ名前。`SavedSearches.SameName`）。
- 上書き（今の中身を替える）は道にしない（2026-12-04 の範囲は足す・名前の変更・消す・並べ替え）。消して足し直せば同じになる。

## 足す

- **`search`** は読む口の `search`（＝`POST /v1/search` の `where`・`textOptions`）と同じ形。省くと何も絞らない保存した検索になる。
- **保存の形に戻せる式だけを受ける**（`SavedSearchImport`）。保存の形は「検索文字列1つと条件の並びを AND でつなぐ」だけで木を持たず、書き出し（`SavedSearchExport`）は並びを組み直すので、次の形は戻すと条件が変わる（たいてい広がる）。
  - 範囲・日付の同じ種類（ほかのソフトの情報は同じ欄の範囲）を `and` で並べる・`or` を2つに分ける（保存すると全部が1つの `or` になる）。
  - `or` に違う種類・文字・枝を入れる。`not` の中に条件1つ以外を入れる・除くを持たない種類（選ぶ条件など）に `not` を付ける。`and` の入れ子・`text` が2つ・`text` が先頭でない。
  - 何も絞らない条件（値の無い一覧の条件など。書き出しで落ちる）。`text` の無い `textOptions`。
- **確かめ方**：戻した1件をもう一度書き出し、送った式（条件1つずつを書き出しの書き方に揃えた物。省いた既定は埋める）と JSON で同じでなければ 400 `unsupportedSearch`。文には保存するとなる形を添える。形ごとの見分けを書かずに済み、書き出しの規則が変わっても黙って広がらない。
- 戻した物を読む口で読み直すと、送った条件と同じになる（試験で、読む口の `search` を全部戻して書き出し直し、同じ JSON になる事を確かめる）。省いた既定（`matched` など）は読み直すと書いてある。
- **`sort` は受けない**（null 以外は 400 `sortNotAccepted`。前の担当の調べ：表示順の名前は画面の言い方で、外との約束にしていない）。足した物は表示順を含めない（`keepSort: true`。立てないと読む口は null の表示順を「入手日が新しい順」と言い、呼び出すと人の今の表示順を戻す）。
  読む口の1件をそのまま送り返すと、表示順を含めて保存した物は 400 になる（黙って落とさない）。
- **`view`** は `card`・`list`。省くと含めない（`keepView: true`）。別表記（`searchAlternates`）は API に無いので立てない。
- **同じ名前は 409 `savedSearchNameTaken`**（画面の保存の小窓は「既にあります」で保存させない。それに揃え、別の物として足さない・置き換えない）。先に今の記録で断り（何も書かない・画面へ知らせない）、命令の錠の中でもう一度見る。
  Core の `SavedSearches.Add` は同じ名前を置き換えるので、確かめは命令に渡す関数の中（錠の中）で行う（錠の外で確かめただけだと、確かめた後に同じ名前ができた時に、足すが確かめの無い上書きになる）。
- **輪**：条件 `savedSearch` をたどると自分に戻るなら 409 `savedSearchCycle`（画面の保存と同じ断り。錠の中で今の並びに当てる）。無い名前を指す `savedSearch` は受ける（画面と同じく何にも当たらない）。
- `folder` を書くと、今あるフォルダの綴りに寄せてそのフォルダの最後に置く（画面の「フォルダへ移す」と同じ `MoveToFolder`）。

## 名前の変更・フォルダ・並べ替え

- 名前の変更は今ある名前を指すと 409 `savedSearchNameTaken`（大文字と小文字だけの変更は同じ物の名前の変更として通す）。ほかの保存した検索の条件 `savedSearch` の名前も付いていく（Core の `Rename`）。
- 無い名前は 404。どれも錠の中でもう一度見て、無くなっていれば何も書かずに 404・409。
- 並べ替えは書いた名前を先頭から書いた順に置き、書かなかった物（名前の無い行も）は後ろに今の順で残す（ユーザータグ・属性と同じ）。フォルダは変えない。一覧のフォルダの順は並びに初めて出てきた順なので、並べ替えで変わり得る。無い名前は 404。

## 消す

- 1回の要求に何件でも（200件まで）、窓は1回。窓の行は保存先の今の記録から作る：`「名前」（フォルダ「F」・ほかの保存した検索 n 件が条件に使っている）`（消すとその条件は何にも当たらなくなるので、人が見て決める）。
- 名前は消した後に別の物へ付け直せる（改変の ID と違う）ので、**照らし直しは「名前がある」ではなく「中身が同じ」**を見る（頼まれた時の1件を保存の形の JSON で控え、窓の前・窓の後・信頼したソフトの実行の前に比べる）。違えば、どれも消さずに `changedWhileConfirming`。
- 消すは1つの命令でまとめて行い、照らし直しも同じ錠の中でもう一度行う（照らした後・消す前に、ほかの所から付け直されても消さない）。

## 画面へ知らせる

- 足す・フォルダ・並べ替え・消すは `savedSearches`、名前の変更は `savedSearchesRenamed`（`Ids` に前と後の名前）。
- 画面は保存した検索を読み直す（検索の画面の一覧・メニュー・保存の小窓の「既にあります」・条件「保存した検索」の選べる名前）。読み直さないと、API が足した名前で画面から保存した時に「既にあります」が出ず、黙って置き換わる。
- 名前の変更は、今の条件「保存した検索」も新しい名前へ付いていかせる（画面の名前の変更と同じ）。書いた後の並びに新しい名前があり前の名前が無い時だけ（錠の中で断られた変更は映さない）。
- 開いたままの保存の小窓・名前の変更の窓は、開いた時の名前の並びのまま（窓を閉じるまで読み直さない）。

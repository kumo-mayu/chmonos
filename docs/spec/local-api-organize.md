# 外から使う API：整理の書き込みと、元に戻せない変更の確かめ

> **要点**：2026-12-04 にユーザ判断「1-7は全部足しても良い」で足した書き込みのうち、改変の名前の変更・複製・削除・写真、ユーザータグと属性の整理、保存した検索の書き込み。
> **元に戻せない変更**は、1回の要求に何件でも入れられる形にし、行う前に Chmonos の画面に確かめの窓を1回だけ出す。窓の［信頼して実行］を押したソフトには、次から聞かない。
> **コード**：`Chmonos.Api/ApiConfirms.cs`（確かめ・`/v1/confirms`）・`ApiModificationWrites.cs`（改変）・`Chmonos.Query/OrganizeRequests.cs`（要求の形）、窓 `App/Views/ApiConfirmDialog.xaml`・`ViewModels/ApiConfirmViewModel.cs`、
> 聞く口 `App/Services/ApiClientApprovalPrompt.AskConfirmAsync`。試験 `Chmonos.Api.Tests/ApiModificationWriteTests.cs`。
> **経緯**：[docs/history/api-organize-writes-2026-12-04.md](../history/api-organize-writes-2026-12-04.md)。

## 書き込みの種類（ユーザ判断 2026-12-04）

| 名前 | 画面の名前 | 道 |
|---|---|---|
| `modifications`（今の種類） | 改変 | 下の「改変」 |
| `organize`（新） | タグと属性の整理 | ユーザータグ・属性の名前の変更・まとめる・消す・小分類の移動・大分類の入れ子・メモ・並べ替え・最初から並べる（[local-api-organize-tags.md](local-api-organize-tags.md)） |
| `savedSearches`（新） | 保存した検索 | 足す・名前の変更・フォルダへの出し入れ・並べ替え・消す（[local-api-saved-searches.md](local-api-saved-searches.md)） |

- 整理と保存した検索は今の `tags` に入れず、新しい種類にした：入れると、`tags` を許し済みのソフトの権限が、版を上げただけで黙って広がる。
- 新しい2つは **api.json のトークン（古い1本）には渡さない**（`ApiScopes.LegacyWrites` から外す。`extensions` と同じ）。古い1本は「書き込みを許す」1つで決まるので、入れると同じく黙って広がる。足りなければ 403 `scopeNotGranted`。

## 確かめの窓

- **出す時**：元に戻せない変更（下の表の「窓」）。名前の変更・並べ替え・メモ・複製・写真の追加と並べ替えは出さない（同じ道で戻せる）。
- **順番**：種類の 403 → 本文と対象の確かめ（400・404。どれか1つでも合わなければ、窓を出さずに何もしない）→ 信頼 → 画面があるか（無ければ 503）→ 窓。
- **1回だけ**：まとめて頼まれた物（200件まで）を1つの窓に並べる（100行まで出し、超えた分は「ほか n 件」）。窓の文と行は **API が保存先の今の記録から作る**（ソフトが送った名前は使わない）。
- **窓は許しの窓と同じ1本の列**（`ApiClientRequests` の列）で1つずつ出す。窓を重ねない。列に入っている数は許しの求めと合わせて 8 まで（溢れたら 429）。
- **要求は待たせない**（ユーザ判断 2026-12-04「Bにしましょう」）：窓が要れば 202 と確かめの控えで答え、ソフトは問い合わせ直す（下の「答えの形」）。
  人が答えるまで1本の要求を待たせると道具の時間切れに当たる（許しの求め・Unity へ送るのと同じ理由。[api-clients.md](api-clients.md)「待たせる形にしなかった理由」）。
- **窓を出す番の見直し**：列で待つ間に変わった許しを、控えのファイルの行でもう一度見る。行が無い・種類を外された → 窓を出さず `failed`（`scopeNotGranted`）。信頼した → 窓を出さずに行う。
  続けて対象を照らし直し、列で待つ間に消えた・外れた物があれば窓を出さずに `changedWhileConfirming`（もう無い物を並べた窓を人に見せない。2026-12-04）。
- **答え**：［実行］→ 行う。［信頼して実行］→ 行い、そのソフトの許しの行に `trusted: true` を書く（書けなくても行う）。［キャンセル］・Esc・×・Enter → `denied`（`confirmationDenied`。何も変えない）。
  許しの窓と違い、止めるまでの拒否の回数には数えない（頼まれた変更を断っただけで、ソフトを疑う理由にはならない）。
- **画面が無い時**：送った時に無ければ、受け付けずに 503 `approvalUnavailable`（許しの窓と同じ）。列で待つ間に閉じた時は `approvalUnavailable` の状態で終える。
- **窓の後の照らし直し**：人が答えた後、対象を保存先の今の記録でもう一度確かめる。窓の間に消えた・外れた物があれば、どれも行わずに `changedWhileConfirming`。保存先を運んでいる途中（引越しなど）なら `failed`（`storeBusy`）。
- **行う**：人が許した物は列の流れの中で1つずつ行う（照らし直しと実行の間に、次の確かめの実行が割り込まない）。命令は `ApiWriter.RunManyAsync` で順に流す。
  許した後は取り消しが効かない（途中まで消して止めない）。途中で失敗したら `failed`（`commandFailed`。何件目か）。
- **次の道の作り方**：道は「本文と対象の確かめ（400・404）→ 窓の見出しと行を作る → `ApiEndpoints.ConfirmedAsync` に種類・見出し・行・照らし直し（`ApiConfirmCheck`。窓の前と後、信頼したソフトはその場で行う前に呼ぶ）・行う事（`ApiConfirmedWork`）・その場で行った時の答えを渡す」だけ。どちらも要求を掴まない。列・信頼・問い合わせは共通。

### 答えの形（2026-12-04）

| 時 | 答え |
|---|---|
| 信頼したソフト | その場で行い、道のいつもの答え（削除 204・写真を外す 200 と改変）。取り込みの途中なら 202 `{busy}` |
| 窓が要る | 202・`Location: /v1/confirms/{confirmId}`・本文は確かめの控え `{confirmId, state: "pending", heading, count, createdAt, finishedAt, code, detail, trusted, busy}` |
| 窓を出す前に断る | 403 種類・400・404・503 `approvalUnavailable`・429（今までどおり。何も受け付けない） |

- 同じ 202 の `{busy}` とは、本文の `confirmId` の有無で見分ける。
- `GET /v1/confirms/{confirmId}?wait=秒`（0〜30。終わるまで待つ）：`state` は `pending`（窓を待つ）・`running`（許されて行っている）・`done`・`denied`・`changedWhileConfirming`・`approvalUnavailable`・`failed`。
  `done` 以外で終わった時の `code` は、その場で行った時の誤りと同じ語（`confirmationDenied`・`changedWhileConfirming`・`approvalUnavailable`・`commandFailed`・`storeBusy`・`scopeNotGranted`）。`trusted` は［信頼して実行］か、番が来た時に信頼済みだった。`busy` は行ったが取り込みの途中で写しを差し替えていない。
- `POST /v1/confirms/{confirmId}/cancel`：人が答える前だけ。列から外し、窓を出していれば閉じ、控えはすぐ捨てる（`state: "cancelled"` を返す。送っては取り消す繰り返しで控えが増えない）。
  人が許した後・終わった後は 409 `confirmEnded`。許すのと取り消すのは錠の中で `pending` から動かすので、片方だけが起きる（窓が閉じるのと人が押すのが重なっても行わない）。
- **控えの期限**：終わってから 10 分（許しの結果と同じ `KeepDecided`）。答えを待つ間は捨てない（列に 8 までなので溜まらない）。起動し直すと消える（メモリだけ）。
- **自分の物だけ**：控えに頼んだソフト（許しの行の ID。api.json のトークンは「古い1本」で1つ）を書き、違えば 404 `confirmNotFound`（知らない・期限切れと同じ答えで、在るかを漏らさない）。ID は GUID。
- 種類は問わない（自分の頼んだ物を見る・やめるだけ）。取り消しは書き込みにしない（何も変えない）。
- **Enter は［キャンセル］**（頼んでいないのに出る窓。許しの窓と同じ）。［実行］と［信頼して実行］は赤いボタン（信頼すると次から確かめずに行うので、同じく元に戻せない操作の色。ユーザ判断 2026-12-05）、初めの焦点は［キャンセル］。

### 信頼（まとめ役が決めた細部）

- ソフトごとに、許しの控え（`api-clients.json`）の行の `trusted` に覚える（既定は書かない。形式の版は上げない）。求め直して行が置き換わると消える（新しいトークンのソフトはもう一度選ぶ）。
- **API は信頼を控えのファイルの行から読む**（索引は見張りが読み直すまで古い。設定で外した直後の要求にも窓を出すため。試験は外した後に窓が出る事を見る）。
- api.json のトークンには行が無いので覚えられない。窓に［信頼して実行］を出さず、毎回聞く。
- 設定の「API」の「つないでいるソフト」：信頼したソフトの行に「削除・統合を確認せずに実行します」と［確認を戻す］を出す。押すと `trusted` を下ろす（確かめの窓は出さない。確認が増えるだけで取り返しがつく）。

## 改変（`modifications`）

| すること | URL | 送る物 | 窓 |
|---|---|---|---|
| 名前を変える | `PUT /v1/modifications/{id}/name` | `{"name"}`（同じアバターに同じ名前があれば 409 `modificationNameTaken`） | なし |
| 複製する | `POST /v1/modifications/{id}/duplicate` | `{"name"?, "avatarId"?}`（省くと「〇〇のコピー」・同じアバター。201 と `Location`） | なし |
| 削除する | `POST /v1/modifications/delete` | `{"ids": [...]}`（200件まで。窓なら 202、信頼したソフトは 204） | あり |
| 写真を足す | `POST /v1/modifications/{id}/images` | 本文に画像のバイト（20MB まで・413 `imageTooLarge`。読めなければ 500 `commandFailed`） | なし |
| 写真を外す | `POST /v1/modifications/{id}/images/remove` | `{"names": [...]}`（ファイルも消える） | あり |
| 写真を動かす | `POST /v1/modifications/{id}/images/move` | `{"name", "delta"}` | なし |

- 写真は**本文のバイトで受ける**（ローカルのパスで受けると、ブラウザのページを含むどのソフトにも、使う人のファイルを Chmonos に読ませる口になる）。
  MCP の道具はパスを受けて通訳の中で読む（通訳は使う人の権限で動く手元のプロセスなので、読めるファイルは変わらない）。
- 名前の確かめは改変を作る要求と同じ錠で1つずつ（確かめた後に別の要求が同じ名前にしない）。

## 残り（2026-12-04 時点で未実装）

- 無し（MCP の改変・整理・保存した検索の道具も 2026-12-04 に足した。[mcp.md](mcp.md)「変える道具」「整理の道具」「保存した検索の道具」）。

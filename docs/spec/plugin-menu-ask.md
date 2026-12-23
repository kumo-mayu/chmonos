# 押した時に聞く（メニューの項目の `ask`）[実装中]

> **要点**：ソフトがメニューの項目に `ask`（押した時に聞く物の並び）を書くと、押した時に Chmonos が1枚の窓で人に聞き、OK の時だけ知らせ（`kind: "menu"`）に `answers: { <id>: 値 }` を添える。キャンセルなら何も送らず起動もしない。
> 段階：[実装中]（v1.3.0・未配布。manifest の形式の版は上げない）。済んだのは **型と検証・押せる条件・答えの組み立てと受け渡し（API の側）・押した時の窓（App）・許可の窓の表示**。
> 決めた事（ユーザ判断 2026-12-11）：既存の選ぶ窓・部品を流用する／複数選択の動きは下のとおり／候補が1つなら聞かない／画像は商品に紐付いている画像／v1.3.0 に入れる。項目そのものは [plugins-menu.md](plugins-menu.md)。

## 形

```json
{ "id": "fit", "label": "試着", "where": ["item", "selection"], "needs": ["name"],
  "ask": [
    { "id": "pkg", "type": "unityPackage", "label": "試着する衣装" },
    { "id": "memo", "type": "text", "label": "メモ", "maxLength": 40, "default": "" },
    { "id": "scale", "type": "number", "label": "大きさ", "min": 0.5, "max": 2, "default": 1 },
    { "id": "pose", "type": "choice", "label": "ポーズ", "options": ["立ち", "座り"], "default": "立ち" } ] }
```

| `type` | 聞く物 | 欄（`id`・`type` のほか） | 答えの値 |
|---|---|---|---|
| `unityPackage` | その商品の unitypackage を1つ | `label`（無くてよい） | `where: unityPackage` の欄と同じ形 `{ itemId, fileHash, entry, roots }`（登録したフォルダの中は `fileHash: null`） |
| `image` | その商品に紐付いている画像を1枚 | `label`（無くてよい） | `/v1/items/{id}?include=images` の1行 `{ name, path, origin, role, caption }` |
| `file` | その商品のファイルを1つ | `label`（無くてよい） | `where: file` の欄と同じ形 `{ hash, itemId, paths, state }` |
| `text` | 1行の文字 | `label`・`maxLength`（1〜500。無ければ100）・`default` | 文字列（空も可） |
| `number` | 数 | `label`・`min`・`max`・`integer`・`default` | 数（`integer: true` なら整数だけ。無ければ小数も可） |
| `choice` | 選択肢から1つ | `label`・`options`（1〜20個）・`default` | 選んだ選択肢の文字列 |

- 候補の範囲 [決定]：unitypackage は「Unity ▾」の行・`/v1/unitypackages` と同じ（単体の物・見つかっているファイルの zip の中・見つかっている登録したフォルダの中）。画像は商品ページに並ぶ物と同じ（`ItemImageOrder.Arrange`：BOOTH の画像・手で足した画像、BOOTH から消えた画像の控えは設定 `ShowRemovedBoothImages` の時だけ。並びも同じ）。ファイルは見つかっている物（`state` が `missing` の物は出さない [仮]：選んでもソフトが開けない）。

## 検証（`PUT /v1/plugin/menu`・manifest の `menu`。誤りは 400、manifest では `part: "menu"`）

- `ask` は子を持たない項目だけ（子を持つ項目に書けば `invalidItem`）。無い・null・空の配列は聞かない。8個まで（`invalidAsk`）。
- `id` は項目の `id` と同じ形（英数字と `- _ .` の64字まで）で、項目の中で重ならない（`invalidAsk`）。
- 知らない `type`・その種類に無い欄は `unknownAsk`（黙って捨てると、新しい版の聞き方を古い版が別の聞き方で出す。`when` の知らない条件と同じ考え）。
- `label` は1〜40字・制御文字なし。`text`・`number`・`choice` には要る（`invalidAsk`）。選択肢も同じ決まりで、重ならない。
- `integer` は true・false。true なら `min`・`max`・`default` も整数（`invalidAsk`）。[決定]（作る担当。整数だけを受けたいソフトが丸めずに済む。配る前の v1.3.0 に入れておけば、古い版が知らない欄として断る事も無い）
- `default` は種類に合う物（`text` は `maxLength` まで・制御文字なし、`number` は `min`〜`max`、`choice` は `options` のどれか）。`min` > `max` も `invalidAsk`。
- 商品から選ぶ種類（`unityPackage`・`image`・`file`）は、`where` が `item`・`selection`・`file`・`unityPackage` だけの項目に書ける（改変・ショップ・アバターは持ち主の商品が1つに決まらない。アバターは商品の記録の無い物がある [仮]）。
- 控え（`api-clients.json` の `menu[].ask`）は欄を足しただけ。読み直しは入口と同じ検証を通し、知らない欄は型に読む所で捨てずに残す（`PluginMenuAskRecord.Unknown`）ので、手で書き換えた宣言は出さない。
- 比べ：`ask` だけが変わっても「変わる」項目（許し直しの窓で聞く）。

## 押せる条件（`when` の後に見る。理由の文は `when` と同じく合う物を肯定で言う）

- [決定]（ユーザ判断「複数選択時の動作はそれでOK」）商品から選ぶ物を聞く項目は、商品が1件の時だけ押せる（2件以上は灰色「1件を選んだ時に使えます。」 `OneItemOnly`）。文字・数・選択肢だけの項目は複数選択でも押せ、1回だけ聞く。
- 候補が無ければ押せない：unitypackage「unitypackageがある商品で使えます。」・画像「画像がある商品で使えます。」（`NoImage`）・ファイル「ファイルを持っている商品で使えます。」。

## 聞く段取り（`PluginEventHub.AskPlanFor`）

- [決定]（ユーザ判断「候補が一つの時は聞かなくてOK」）商品から選ぶ物の候補が1つならそれを使う。`choice` の選択肢が1つの時も同じ [仮]。ほかに聞く物が無ければ窓を出さない。`text`・`number` はいつも聞く。
- 答えは人が選んだ候補の鍵と打った文字（`picks`：ask の id → 文字列）だけを App から受け、値は送る時に今の写しから作る（`PluginMenuAsks.Answers`）。数は不変カルチャで読み、有限の数だけ。
- `SendMenuAsync`・`HoldForLaunchAsync` は `ask` のある項目で答えが無い・合わない（窓の間に選んだ物が消えた・範囲の外）なら積まない（`AskChanged`「選んだ項目が見つかりません。もう一度お試しください。」）。
- 錠の中の見直しで、聞いた時と宣言（聞き方を含む）が変わっていたら積まない（`Gone`。窓の間に送り直された聞き方へ、前の答えを送らない）。聞いた時の宣言は `AskPlanFor` の `Asked` で返し、App が答えと一緒に渡す（送る時に取り直した宣言どうしを比べると、窓の間の変わりに気付けない）。
- ソフトが動いていなければ、聞き終えてから起動する（起動待ち `HoldForLaunchAsync` が答えを持つ。起動待ちの30秒は窓を閉じた後から数える）。

## 押した時の窓（App。`Views/PluginAskDialog`・`ViewModels/PluginAskDialogViewModel`）

- `PluginMenuService.PressAsync` の最初で `AskPlanFor` を呼び、聞く物がある時だけ窓を出す。聞いても送れない時（応答していなくて起動も許していない・自分で起動したプロセスが応答していない・起動待ちの途中）は、窓を出さずに今と同じバーの理由を言う（答えた後に断ると答えが無駄になる）。
- OK なら答え（聞かずに決まった物を含める）を今の流れ（送る・起動して起動待ちに持たせる）へ渡す。キャンセル・Esc・× ならバー・列・起動待ちを触らず、起動もしない。窓を開いている間に変わった物は、送る時に API の側が確かめ直す。
- 窓：見出し「{ソフト名}に渡す内容を選んでください。」、聞く物を上から並べ、OK は全部に答えた時だけ押せる。ボタンは送りの外に固定、高さは作業領域の 8 割まで（`DialogFit.Prepare` の `heightShare`）。最初の聞く物にフォーカス。
  - unitypackage・ファイル：一覧から1つ（最初はどれも選ばない：取り違えて送らない）。入っている zip・フォルダの名前は右に小さく（「Unityで選択」の行と同じ置き方）。
  - 画像：縮めた絵（112 幅で読む。元の大きさで持たない）の並びから1枚。名前は絵の下に省略して出し、吹き出しに全体。
  - 文字：1行の欄（`maxLength` まで打てる。制御文字を貼ると OK を押せない）。数：欄の右に範囲、打ち始めてから合わない時だけ欄の下に「{範囲}の数を入力してください。」（`integer` なら「整数」）。選択肢：ドロップダウン（`default` が無ければ選ぶまで OK を押せない）。
- [仮] 既存の窓（`PickPackagesDialog`・`UnityPickDialog`・`Services/ListChoice`）は複数選択・1問だけの窓で、1枚に種類の違う物を並べられないので、窓は新しく作り、行の置き方・`DialogFit`・`Caption` の型を流用した（別の担当が文言を直している XAML は触らない）。
- 試験の時は窓を出さない：`AppServiceContainer.PluginAsker`（`PluginMenuService` の `asker`）に作り物を渡す。
- 場面（ViewShot）：`plugin-ask`（unitypackage・文字・数・選択肢）・`plugin-ask-image`（画像7枚・長い名前）・`plugin-ask-long`（40字の見出し・長い候補・長いソフト名・範囲外の数で OK を押せない）。暗い色は `--theme dark`。

## 許可の窓（`PluginMenuApprovalViewModel.NeedsText`）

- 渡す情報の後ろに「押した時に聞く事：入れる衣装（unitypackage）・画像・メモ」と続ける（答えもソフトへ渡るので、許すかを決める材料に入れる）。商品から選ぶ物は種類を括弧で添え、名前が無ければ種類だけ。
- 同じ行を使う所すべてに出る：manifest の許しの窓の詳細（`MenuNeedsLines`）・メニューの項目の許可の窓・設定の「許したメニューの項目」。`ask` だけを変えた項目も「変わる項目」になる（`PluginMenus.Same` が宣言全体を比べる・`PluginMenuLine.Ask`）。
- 場面（ViewShot）：`api-client-approval-manifest-ask`（詳細を開いた）。

## 知らせ

- `menu` の欄に `answers`（ask の id → 値）。`ask` の無い項目は `"answers": null`（項目を省かない決まり）。
- ログに答えの中身（打った文字・パス）は書かない（件数と場所だけ。今のまま）。

## コード

`Chmonos.Api/PluginMenuAsks.cs`（`Parse`・`ToRecords`・`Check`・`Plan`・`Answers`・`Candidates`）・`PluginMenus.CheckItem`・`PluginEvents.cs`（`AskPlanFor`・`StillDeclared`・`SendMenuAsync`／`HoldForLaunchAsync` の `picks`）・`Chmonos.Query/ServiceAnswers.cs`（`PluginMenuAskRef`・`PluginMenuPressed.Answers`）・`Chmonos.Core/Models/ApiClients.cs`（`PluginMenuAskRecord`）。
試験 `PluginMenuAskTests`（Api）・`ApiPluginAskTests`（App：窓で聞いて送る・キャンセル・候補1つ・聞いてから起動・送れない時は聞かない・窓の入力）・`ApiApprovalManifestTests`（許可の窓の聞く事）。

## 数の根拠（作る担当が決めた [仮]）

| 数 | 値 | 根拠 |
|---|---|---|
| 1項目の聞く数 | 8 | 窓1枚に縦に並べ、画像の候補も並ぶ。ボタンが画面の外に出ない程度 |
| 文字の最長 | 500（既定100） | 1行の入力欄に打つ名前・短いメモの見込み |
| 選択肢 | 20個・1つ40字 | ドロップダウンで探さずに選べる数。字数は項目の名前と同じ |

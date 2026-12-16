# Chmonos のプラグインを作る（SDK）

Chmonos（BOOTH で買ったアセットを手元で管理するアプリ）の**ローカル API** を使って、自分用の小さなソフト（プラグイン）を作るためのファイル一式です。
このページ1枚を AI に渡して「〇〇するプラグインを作って」と頼めば、簡単な物はそのまま動く形を目指しています。細かい形は、動いている Chmonos の `GET /v1/openapi.json` にあります。

> **注意**：API が返す BOOTH の商品の情報（商品名・説明文・画像など）の権利は、それぞれの作者にあります。自分で使うための物なので、他の人に渡したり、公開したりしないでください。購入したファイルの扱いは、各ショップの利用規約に従ってください。

プラグインの口（許可を求める・右クリックの項目・知らせ）は Chmonos の**次のバージョン（v1.3.0）から**使えます。

## 何ができるか

- **読む**：商品（名前・ショップ・ファイル・unitypackage・対応アバター・タグ・属性・メモ）・検索・改変・アバター・ショップ。読むのはいつも許されます
- **書く**（人が許した許可の分だけ）：お気に入り・タグ・属性・メモ・対応アバター・改変・Unity へ送る・画面で開く
- **右クリックに項目を足す**：商品などの右クリックの「プラグイン ▸ {ソフトの名前} ▸ …」に項目を出し、押されたら選んだ商品の情報を受け取る。押した時に人に聞く窓（`ask`）も出せる
- **知らせを受ける**：商品を開いた・選択が変わった・取り込みが終わった・画面が変わった
- できない事：BOOTH への問い合わせ（取り込み・取り直し）・削除や統合の多く・保存先を丸ごと扱う操作。これらは Chmonos の画面で行います

## ファイル

| 場所 | 中身 |
|---|---|
| `python/chmonos.py` | Python のクライアント（1ファイル・標準ライブラリだけ・Python 3.8 以降） |
| `python/show_selected.py` | 雛形：Chmonos で選んでいる商品の名前を出す |
| `python/tag_plugin.py` | 雛形：右クリックに項目を足し、押されたら名前を出す・タグを付ける |
| `csharp/ChmonosClient.cs` | C# のクライアント（1ファイル・外の NuGet なし。.NET の exe と Unity 2022.3 のエディタ拡張の両方で使う） |
| `csharp/console/` | 雛形：C# の exe（`tag_plugin.py` と同じ事をする） |
| `csharp/unity/Editor/ChmonosEditorSample.cs` | 雛形：Unity のメニューから、Chmonos で選んでいる商品を読む・右クリックの項目を受ける（主スレッドへ渡す・組み直しと終わる時に止める） |

クライアントのファイルを自分のフォルダへ写して使います（NuGet・PyPI には出していません）。

## 最初の5分

1. Chmonos を起動し、設定の「API」で「APIを使う」をオンにする（「ポート 39847 で動いています。」と出る）。
2. 言語ごとに動かす：
   - **Python**：`python` フォルダで `py tag_plugin.py`（`chmonos.py` を同じフォルダに置く）
   - **C# の exe**：`csharp/console` で `dotnet run`（.NET SDK が要る。`TargetFramework` は手元の版に合わせて変えてよい）
   - **Unity**：`ChmonosClient.cs` と `ChmonosEditorSample.cs` を、Unity のプロジェクトの `Assets/Editor/` へ写す。メニュー「Tools ▸ Chmonos ▸ 選んだ商品を読む」
3. Chmonos に「APIの利用の許可」の窓が出るので、内容を見て［許可］を押す（初回だけ。Enter は拒否になる）。
4. 雛形2つ（`tag_plugin.py`・C# の exe）は、商品を右クリック →「プラグイン」→ ソフトの名前 → 項目。Chmonos の下の帯にソフトからの返事が出る。
5. 止めるのは Ctrl+C。止めた後に項目を押すと、Chmonos がソフトを起動し直す（`launch` を書いた雛形だけ）。

Chmonos を2つ以上動かしている時は、保存先を選ぶ（Python は `connect(manifest, store=r"D:\...")`、C# は `new ChmonosOptions { Store = @"D:\..." }`）。

## つながり方（クライアントが中でしている事）

1. `%LOCALAPPDATA%\Chmonos.Shared\running\*.json` から動いている Chmonos を探す（ポートと保存先が書いてある）。
2. 名乗り（**manifest**：名前・求める許可・メニューの項目・起動のしかた）を送る。初回は `POST /v1/clients/request` で、人が許すとソフト専用の**トークン**を1回だけ受け取る。
3. トークンは `%LOCALAPPDATA%\ChmonosPlugins\{名前}-{8桁}\tokens.json` に保存先ごとに控え（`{名前}` はファイル名に使えない字と `.` を `_` にした物、`{8桁}` は元の名前の SHA-256 の先頭8桁。Python と C# で同じフォルダ。`token_file`・`TokenFile` で場所を変えられる）、2回目からはそれで `PUT /v1/clients/me/manifest` に送り直す（同じなら窓は出ない。項目や許可を増やした時だけ聞き直される）。控えは `{ "保存先": ["トークン", …] }` で、同じ名前の別のソフトの分も並ぶ。順に試し、別のソフトの物（409 `otherProgram`）は消さずに飛ばし、どれも使えなければ許可を求めて足す。
   置き場所を変えた（仮想環境を作り直した・Unity の版を上げた・更新した）後の求めでは、Chmonos の窓で［置き換えて許可］（前の許可を取り消す）か［別のソフトとして許可］（「名前 2」と番号を付けて並べる）を使う人が選ぶ（次の版から）。
4. 以後の呼び出しは `Authorization: Bearer <トークン>` を付けて `http://127.0.0.1:<ポート>` へ。
5. `run`（C# は `RunAsync`）で待っている間に、Chmonos が閉じた・起動し直した（ポートが変わってもよい）・トークンが取り消された（401）時は、止まらずに 1 から繰り返す。つながらない間は3秒から倍ずつ、30秒まで間を空けて探し直す。トークンが効かなければ許可の窓がもう一度出る。つなぎ直すのは**最初につないだ保存先の Chmonos だけ**で、別の保存先の Chmonos だけが動いていても「（保存先）の Chmonos を待っています」と出して待ち続ける（Chmonos で保存先を引っ越したら、ソフトを起動し直す）。つなぎ直したら `on_reconnect`（C# は `onReconnected`）を呼ぶ。

決まり：

- **名前はソフトごとに変える**。Chmonos は「名前と実行ファイル」でソフトを見分けるので、Python のスクリプトどうし（どれも `python.exe`）・Unity のエディタ拡張どうし（どれも `Unity.exe`）で名前を重ねると、同じソフトとして許可を置き換える。実行ファイルが違えば（Python と Unity など）名前が同じでも見分けられ、それぞれ許可を求める。ソフトを別の場所へ移した時も、許可を求め直す。
- **トークンを表示・ログ・リポジトリに出さない**。クライアントは知らせ（`log`）にトークンを渡さず、誤りの文にも入れない。トークンを書いたファイルを共有しない。要らなくなったら控えのフォルダを消すか、Chmonos の設定の「つないでいるソフト」で取り消す。
- つなぐ先は `127.0.0.1` だけ（クライアントはほかへつながない・プロキシを通さない・転送（3xx）に従わない）。`get`・`post` などの道は `/v1/…` の形だけで、`http://…` や `//…` を渡すと送らずに断る（Python は `ValueError`、C# は `ArgumentException`）。

## 許可（5つ）

manifest の `scopes` に書いた物を、人が窓で選んで許します。読むのは書かなくても許されます。

| 名前 | 許される事 |
|---|---|
| `edit` | お気に入り・非表示・「使った」・通知の既読、商品のタグ・属性・メモ、一覧にタグ・属性を足す、対応アバター・共通素体・ショップのメモ・バリエーション・保存した検索 |
| `organize` | 改変（作る・名前・メモ・使った物・削除など）と、タグ・属性の名前の変更・まとめる・消す |
| `unity` | Unity へ送る（`POST /v1/items/{id}/send-to-unity` など） |
| `open` | Chmonos の画面で開く・エクスプローラで開く |
| `watch` | 開いた商品・選んだ商品・開いている画面の知らせ（`GET /v1/plugin/current`・購読） |

足りない時は 403 `scopeNotGranted`。manifest の `scopes` に足して動かし直すと、増えた分だけ Chmonos が聞き直します。
増やした許可・項目は、人が窓で許すまで使えません（その間は前の内容のまま。403 `scopeNotGranted` になり得る）。つないだ時の答えは `client.manifest_state`（C# は `ManifestState`）の `approved`・`pending`（人が窓で見ている）・`denied` で分かります（今の値は `GET /v1/clients/me/manifest`）。

## よく使う呼び出し

Python の名前。C# は同じ意味の PascalCase＋`Async`（`set_favorite` → `SetFavoriteAsync`）で、引数も同じ順・同じ意味です。答えは辞書（C# は `Dictionary<string, object>`）、一覧はリスト。（ ）は要る許可。待つ関数の `timeout` は秒（C# は `TimeSpan?`）。

| 関数 | 道・中身 |
|---|---|
| `get_item(item_id)`・`get_items(ids, include=None)` | 商品1件・まとめて（`{items, missing}`。200件を超えたら分けて送る） |
| `search_all(where=None, sort=None, max=None, options=None)` | 検索して全部（`POST /v1/search`。`sort` は `[{"field": "name", "order": "asc"}]`、`options` は `{"includeHidden": False}` など） |
| `list_items(sort=None, max=None, has_unity_package=None)` | 商品の一覧を全部（`sort` は `"wishCount:desc,name"`） |
| `fetch_all(path, body=None, max=None, key="items")` | ほかの一覧の道を続きの印で全部（`body` があれば POST） |
| `set_favorite(item_id, value=True)`・`set_hidden(item_id, value=True)`・`set_memo(item_id, memo)` | お気に入り・非表示・メモ（edit） |
| `add_tag(item_id, top, sub=None, create_missing=False)`・`remove_tag(item_id, top, sub=None)` | ユーザータグを1つ付ける・外す（edit） |
| `set_attributes(item_id, values, create_missing=False)` | 属性（`{"かわいさ": 80}`。`None` で外す。edit） |
| `add_avatar(item_id, avatar_id)`・`remove_avatar(item_id, avatar_id)` | 対応アバターを1体足す・消す（edit） |
| `mark_used(item_id)`・`get_description(item_id)` | 「使った」の足跡（edit）・説明文 |
| `show_item(item_id)`・`reveal_item(item_id, path=None)` | Chmonos の画面で開く・エクスプローラで開く（open） |
| `send_to_unity(item_id, entry=None, zip_hash=None, project=None, wait=False)`・`wait_send(send_id)`・`cancel_send(send_id)` | Unity へ送る・終わりまで待つ・止める（unity） |
| `list_user_tags()`・`list_attributes()`・`list_avatars()`・`get_avatar(avatar_id)`・`list_shops()`・`get_shop(key)` | 一覧 |
| `list_modifications()`・`get_modification(modification_id)`・`create_modification(avatar_id, name)`・`add_modification_item(modification_id, item_id)` | 改変（作る・足すは organize） |
| `send_modification_to_unity(modification_id, project=None, choices=None, wait=False)`・`delete_modifications(ids)` | 改変を Unity へ送る（unity）・削除する（organize・確認の窓） |
| `wait_confirm(confirm_id)`・`cancel_confirm(confirm_id)` | 確認の窓の結果を待つ・やめる |
| `get_extension_values(namespace, target, key=None)`・`write_extensions(namespace, entries)` | 自分のソフトの情報の値を読む・まとめて書く（下の「自分の情報」） |
| `get_changes(since=0, epoch=None)`・`get_current()`・`subscribe(*kinds)` | 変化・今選んでいる商品（watch）・知らせの購読（watch） |

```python
import chmonos
client = chmonos.Chmonos.connect(chmonos.Manifest("自分のソフト", scopes=["edit", "watch"]))

item = client.get_item("1234567")
print(item["name"], item["shop"]["name"], [t["top"] for t in item["userTags"]])
client.add_tag("1234567", "衣装", sub="夏")
client.set_favorite("1234567")
client.set_attributes("1234567", {"かわいさ": 80})

for summary in client.search_all({"text": "パーカー"}, max=500):   # 検索欄と同じ書き方。and・or・not・condition も組める
    print(summary["id"], summary["name"])
current = client.get_current()
selected = current["selection"]                    # 今選んでいる商品（watch）。何も選んでいない画面では None（null）
if selected:
    print(selected["itemIds"])
```

- **ページ送り**：一覧の道は1回200件まで。`search_all`・`list_items`・`fetch_all` は `nextCursor` を辿って全部をリストで返す。多い時は `max` で切る。
- **確認の窓**：消す・まとめるなど元に戻せない操作（`delete_modifications` と、`post` で呼ぶタグ・属性の `delete`・`merge` など）は、Chmonos に確認の窓が出て、人が答えるまで関数が待つ。
  許されて終われば `{"state": "done", …}` を返す。［キャンセル］は `ChmonosError`（code `confirmationDenied`）、窓の間に対象が変わった・窓が閉じている・失敗も code 付きの `ChmonosError`。
  `timeout=秒` で待つのをやめると `state` が `pending` の控えが返る（送り直すと窓がもう1つ出るので、`wait_confirm(控え["confirmId"])` で待ち直すか `cancel_confirm` でやめる）。
  `post` で呼んだ道が 202 と `confirmId` を返した時も `wait_confirm` で待てる。窓で［信頼して実行］されたソフトは窓を待たず、すぐ `done` が返る。
- **Unity へ送る**：`send_to_unity(id, wait=True)` は終わるまで待ち、終わりの状態を返す（`state` が `imported`・`alreadyPresent`・`cancelled`・`stopped`・`editorClosed`・`failed`。送れなかった時も例外にせず `problem` に理由）。
  `wait=False` なら `sendId` が返るので、`wait_send(sendId)` で待つか `cancel_send` で止める。

C#（`csharp/console/Program.cs` と同じ書き方。AI に C#・Unity を頼む時は雛形のファイルも一緒に渡す）：

```csharp
var manifest = new ChmonosManifest("自分のソフト");
manifest.Scopes.Add("edit");
manifest.MenuItems.Add(ChmonosManifest.MenuItem("show", "名前を表示", new[] { "item", "selection" }, new[] { "name" }));
using (var client = await ChmonosClient.ConnectAsync(manifest, new ChmonosOptions { Log = Console.WriteLine }))
{
    var item = await client.GetItemAsync("1234567");          // 答えは Dictionary<string, object>
    Console.WriteLine(ChmonosJson.Str(item, "name"));
    await client.RunAsync(async e => e.Items.Count + " 件を受け取りました", stopToken);   // 押された項目ごとに呼ばれる
}
```

表に無い道も `client.get(path)`・`post`・`put`・`patch`・`delete`（C# は `GetAsync` など）で呼べます（答えは JSON を読んだ辞書・リスト）。どんな道があるかは `GET /v1/openapi.json`。

**自分の情報**：manifest に `namespace`（3〜40字の英小文字・数字・ハイフン）を書くと、そのソフトの情報の欄を商品などに付けられる（欄の宣言は `put("/v1/extensions/{ns}/schema", …)`。書けるのは持ち主のソフトだけ）。
`write_extensions(ns, [{"target": "items", "key": "1234567", "values": {"note": "…"}}])` は200件まで。1件でも誤りがあれば何も書かず、`ChmonosError` の `errors` に1件ずつの誤りが入る。
答えの欄は増えることがあります。知らない欄は無視してください。値が無い欄は省かれず `null` です。

**状態とヘッダー**：ETag・`If-Match`（上書きを防ぐ。古ければ 412）・`If-None-Match`（変わっていなければ 304）を使う時は `send_raw`（C# は `SendRawAsync`）。HTTP の状態では誤りにせず、`status`・`header(名前)`・`body` を返します（`Authorization` は渡せない）。

```python
path = "/v1/items/1234567/extensions/my-tool"
read = client.send_raw("GET", path)
written = client.send_raw("PUT", path, {"values": {"note": "…"}}, headers={"If-Match": read.header("ETag")})
if written.status == 412:
    print("ほかで書き換わったので、読み直してから書く")
```

## 右クリックの項目

```python
manifest = chmonos.Manifest("自分のソフト", scopes=["edit"], menu_items=[
    chmonos.Manifest.menu_item("show", "名前を表示", ["item", "selection"], needs=["name"]),
    chmonos.Manifest.menu_item("fit", "試着", ["item"], needs=["unityPackages"], ask=[
        {"id": "pkg", "type": "unityPackage", "label": "試着する衣装"},
        {"id": "memo", "type": "text", "label": "メモ", "maxLength": 40}]),
], launch_args=[os.path.abspath(__file__)])

def on_menu(event):                      # 押されたら呼ばれる。返した文が Chmonos の下の帯に出る
    for item in event.items:              # 1つは itemId と needs で頼んだ欄
        print(item["itemId"], item.get("name"))
    if event.answers:                     # ask の答え（OK を押した時だけ届く）
        print(event.answers["pkg"]["entry"], event.answers["memo"])
    return "{} 件を受け取りました".format(len(event.items))

client.run(on_menu)                      # Ctrl+C まで待ち続け、終わる時に Chmonos へ知らせる。Chmonos を閉じても止まらず、起動し直せばつなぎ直す
```

- `where`（出す場所）：`item`（商品の右クリック・商品ページの「プラグイン ▾」）・`selection`（複数選択の「その他 ▾」）・`file`・`unityPackage`・`modification`・`avatar`・`shop`
- `needs`（受け取る情報。商品なら）：`itemId`（いつも入る）・`name`・`shop`・`category`・`files`・`unityPackages`・`avatars`・`tags`
- `when`（押せる条件）：`{"hasUnityPackage": true}`・`owned`・`hasAvatar`・`category`。`menu_item` の引数には無いので、返した辞書に足す（`item = Manifest.menu_item(...); item["when"] = {"owned": True}`。C# の `MenuItem` も同じで、`ask` も辞書に足す）
- `ask` の `type`：`unityPackage`・`image`・`file`（その商品から1つ。1件を選んだ時だけ押せる）・`text`・`number`・`choice`
- 項目は16個まで（下の段も合わせて32個）・ラベルは40字まで・`id` は英数字と `- _ .`
- ソフトが動いていない（最後に取りに来てから60秒）と項目は灰色。`launch_args` を書くと、押した時に Chmonos がソフトを起動する（Unity では書かない）
- 返す文は100字まで。例外を投げると「失敗しました：…」と出る。返す前に Chmonos が起動し直した時などは、その1件の返事だけ届かずに次を待つ

## 知らせを受ける

```python
def subscribe():
    client.subscribe("itemOpened", "selectionChanged")  # watch の許可が要る

subscribe()
client.run(on_menu, on_other=lambda e: print(e.kind, e.raw[e.kind]), on_reconnect=subscribe)
```

出来事の中身は種類と同じ名前の欄にあります（`itemOpened: {itemId}`・`selectionChanged: {screen, itemIds, count, truncated}`・`importFinished`・`screenChanged`）。
購読は Chmonos のメモリにだけあり、起動し直すと消えます。`run` はつなぎ直した時に `on_reconnect` を呼ぶので、そこで購読を送り直してください（C# は `RunAsync(onMenu, stopToken, onOther, onReconnected: () => client.SubscribeAsync(new[] { "itemOpened" }))`）。起動し直している間の知らせは届きません。今の選択が要るなら `on_reconnect` で `get_current()` も読み直します。
保存されたデータの変化（タグが変わったなど）は `get_changes(since, epoch)` で分かります（次は答えの `sequence` と `epoch` を渡す。`reload` が true なら Chmonos が起動し直したので読み直す）。
知らせは1つのソフトにつき256件まで溜まり、溢れると古い方から捨てられます。`run` は捨てられた数を `on_dropped(数)`（C# は `onDropped`）で知らせます（無ければ知らせ（log）に1行）。`poll_events` を直に使う時は、直前の問い合わせの `client.last_dropped`（捨てられた数）と `client.last_reset`（起動し直した。購読を送り直す。C# は `LastDropped`・`LastReset`）を見ます。取りこぼした・起動し直した後は、`get_current` と `get_changes` で今の状態を取り直してください。

**止める時**：止めた後は新しい処理を始めません（取ってきた残りの知らせにも手を付けない）。C# は始めていた処理の結果を3秒だけ返そうとします。Python は Ctrl+C でその場で抜け、処理中の結果は返しません。確認の窓・Unity への送りは、待つのをやめても本体の側で続きます。
C# の `CloseAsync` は Chmonos に終わりを知らせ（bye）、`Dispose` は通信の口を閉じるだけです（`RunAsync` は抜ける時に `CloseAsync` を呼ぶ）。

## 作る時の注意

- **C# の処理が呼ばれるスレッド**：`RunAsync` の処理（`onMenu`・`onOther`・`onReconnected`・`onDropped`）は画面のスレッドとは限りません。Unity の API に触る所は主スレッドへ渡し、スクリプトの組み直し（`AssemblyReloadEvents.beforeAssemblyReload`）とエディタを閉じる時（`EditorApplication.quitting`）に止めます（例は `csharp/unity/Editor/ChmonosEditorSample.cs`）。WPF は `Dispatcher` へ渡します。
- **長い処理**：処理の間は知らせを取りに行かないので、60秒を超えると Chmonos の項目が「応答していません」になります。自分で起動したソフトでは、その間に押すと2つ目が起動され得ます（Chmonos が起動したソフトは二重に起動しない）。結果を先に返し（「始めました」）、続きは後ろで行ってください。
- **同じソフトを2つ動かさない**：同じトークンで2つ取りに来ると、両方に同じ知らせが届きます。1つだけ動かすのはソフトの役目です（例：控えのフォルダにロックファイルを置き、開けなければ終わる）。
- **知らせと保存データ**：取り込みの終わり（`importFinished`）は、API から読めるデータの更新より先に届く事があります（`get_changes` も見る）。選択の ID は1000件まで（`count` と `truncated` で分かる）。知らせを取った事と処理し終えた事、つなぎ直しが済んだ事とソフトの中の取り直しが済んだ事は別です。

## エラーの読み方

断られると `ChmonosError`（C# は `ChmonosException`）になります。`status`（HTTP）と `code`（機械向けの変わらない名前）と、文（日本語の説明）を持ちます。まとめて書く道の断りは `errors`（C# は `Errors`）に1件ずつの誤り。

| status | よくある code | 意味と直し方 |
|---|---|---|
| 400 | `unknownUserTag`・`unknownAttribute`・`invalidRequest`・`invalidLabel` など | 送った値の誤り。タグ・属性は一覧に無い名前なら `createMissing=true`。manifest の誤りは `part` に欄の名前 |
| 401 | `unauthorized` | トークンが取り消された。`run` の中ならクライアントが許可を求め直す。ほかの所では動かし直せば求め直す |
| 403 | `scopeNotGranted` | 許可が足りない（上の「許可」） |
| 403 | `requestBlocked` | ［拒否］が続いて止められた。Chmonos の設定の「止めているソフト」で外す |
| 404 | `itemNotFound` など | 無い ID |
| 409 | `itemBeingEdited` | 使う人が編集画面で開いている。閉じてからもう一度 |
| 409 | `otherProgram` | manifest を送ったトークンが別の実行ファイルのソフトの物。つなぐ時はクライアントが飛ばして許可を求め直す |
| 409 | `confirmationDenied`・`changedWhileConfirming` | 確認の窓で［キャンセル］された・窓の間に対象が変わった（何も変わっていない） |
| 503 | `approvalUnavailable` | Chmonos の窓が閉じている（通知領域から開いてから、もう一度） |
| 503 | `storeBusy` | 保存先を運んでいる途中。少し待ってから |
| — | `notRunning`・`apiOff`・`manyRunning`・`cursorRepeated` | クライアントが出す誤り：Chmonos が動いていない・API がオフ・2つ以上動いている・ページ送りで前と同じ続きの印が返った |
| 404・401 | `chmonosTooOld` | クライアントが出す誤り：Chmonos が古く（v1.3.0 より前）、ソフトの許可の口が無い。Chmonos を新しくする（下の「版」） |

## 版

- SDK の版は Chmonos の版と同じ番号（Python は `chmonos.SDK_VERSION`、C# は `ChmonosClient.SdkVersion`。今は 1.3.0）。この版の Chmonos 以降で使える。
- API は `/v1` の間、答えの項目が増えるだけで、減らしたり意味を変えたりしない。知らない欄は読み捨てる（クライアントは答えを辞書のまま返す）。
- 古い Chmonos につなぐと `chmonosTooOld` で止まる。

## 詳しくは

- 全部の道と答えの形：`http://127.0.0.1:39847/v1/openapi.json`（トークンなしで読める）
- 使い方の説明（日本語）：Chmonos のマニュアルの「API」の章
- PowerShell の見本：リポジトリの `tools/plugin-sample/`

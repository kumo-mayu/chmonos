# Chmonos のプラグインの見本

外のソフトから Chmonos の右クリックに項目を足す仕組み（[docs/spec/plugin-manifest.md](../../docs/spec/plugin-manifest.md)・[plugin-launch.md](../../docs/spec/plugin-launch.md)・[plugins-menu.md](../../docs/spec/plugins-menu.md)）を、いちばん小さく使った PowerShell 7 の台本です。プラグインを作るときの出発点にしてください。

## 何をする見本か

名前・メニューの項目・起動のしかたを **manifest**（1つの JSON）にまとめて Chmonos に送り、許されたら項目が押されるのを待って、結果を返します。

- **商品名をコピー**：選んだ商品の名前を1行ずつクリップボードへ入れる
- **IDを表示**：商品 ID を台本の窓に出す

## 動かし方

1. Chmonos を起動し、設定の「API」で「APIを使う」をオンにする。
2. `pwsh -File tools/plugin-sample/ChmonosPluginSample.ps1` を動かす（Chmonos を2つ以上動かしているときは `-Store <保存先のフォルダ>`）。
3. Chmonos に「APIの利用の許可」の窓が出るので［許可］を押す。メニューの項目と起動のしかたも、この1回の窓でまとめて許されます。
4. 商品の右クリック・商品ページ・複数選択の帯の「プラグイン ▸ Chmonos の見本」に項目が出る。押すと、Chmonos の下の帯に台本からの返事が出る。「unitypackageを選んで表示」は、押すと Chmonos がどの unitypackage かとメモを聞き、OK の時だけ台本に届く（`ask`。[docs/spec/plugin-menu-ask.md](../../docs/spec/plugin-menu-ask.md)。unitypackage が1つの商品では聞かずにそれを使う）。

## 初回と2回目からの違い

| | 送り先 | 窓 |
|---|---|---|
| 初回（トークンの控えが無い・使えない） | `POST /v1/clients/request` に `{ "manifest": … }` | いつも出る。許されるとトークンを受け取り、`%LOCALAPPDATA%\ChmonosPluginSample\tokens.json` に保存先ごとに控える |
| 2回目から | 控えたトークンで `PUT /v1/clients/me/manifest` に同じ `{ "manifest": … }` | 同じなら出ない（200）。変わった所があれば Chmonos が人に聞く（202） |

台本は起動の度に同じ manifest を送ります。メニューの項目を変えたり権限を増やしたりして動かすと、変わった所だけ聞き直されます。トークンが取り消されていたとき（401）は、初回と同じ求め方に戻ります。控えは `{ "保存先": ["トークン", …] }` で SDK と同じ形です。置き場所の違う pwsh・台本のトークン（409 `otherProgram`）は消さずに飛ばして許可を求め直し、Chmonos の窓で前のソフトと置き換えるか、別のソフトとして許すかを選びます（2026-12-16）。トークンの控えは、要らなくなったらフォルダごと消してください（Chmonos の設定の「つないでいるソフト」で取り消すこともできます）。

## Chmonos から起動される時

manifest の `launch` に、この台本を動かす引数（`-NoProfile -File <この台本の絶対パス>`）を入れています。許すと、項目を押した時に台本が動いていなければ、Chmonos が pwsh でこの台本を起動します。

- 起動されるのは、許した時に Chmonos が接続から引いた pwsh の exe だけです。台本は exe を書きません。
- トークンは引数にも環境変数にも載りません。台本は自分の控え（`tokens.json`）から読むので、普通に動かした時と同じに動きます。
- Chmonos が起動できない場合（ブラウザのページから求めた・exe を引けないなど）は、台本が「自分で動かしてください」と出します。

## 終わる時

Ctrl+C などで止める時、`finally` で `POST /v1/plugin/bye` を送ります。知らせないと、最後に取りに来てから60秒は応答中とみなされ、その間に押された項目は起動されずに積まれます。bye を送れなかったとき（Chmonos が先に閉じたなど）は、60秒たつと項目が灰色になり「応答していません」と出ます。

## 中でしていること

| 段 | API |
|---|---|
| 動いている Chmonos を探す | `%LOCALAPPDATA%\Chmonos.Shared\running\*.json`（[running-instances.md](../../docs/spec/running-instances.md)） |
| 初回：許可を求め、トークンを受け取る | `POST /v1/clients/request`（manifest 付き）→ `POST /v1/clients/request/result` |
| 2回目から：manifest を送り直す | `PUT /v1/clients/me/manifest` |
| 押されるのを待つ | `GET /v1/plugin/events?after=&wait=30&epoch=` を繰り返す |
| 結果を返す | `POST /v1/plugin/events/{seq}/result` |
| 終わりを知らせる | `POST /v1/plugin/bye` |

Chmonos が起動し直した（`reset`）ときは manifest を送り直し、Chmonos が閉じたときは探し直します。個々の口（`PUT /v1/plugin/menu` など）も残っていますが、見本は manifest にまとめる形を見せています。

## 確かめたこと

2026-11-30 に、今の形を写しの保存先の実際のアプリで通しました：初回の許しの窓（メニューと起動の節が出る）→ 許す → 商品ページの「プラグイン ▾」に2つの項目が出る → 押すと結果が下の帯に出る。台本を止めて bye を送った後に項目を押すと、Chmonos が約0.6秒で台本を起動し、待たせた項目が起動した台本に渡った（「商品名をコピー」で確かめた）。アプリを起動し直して台本をもう一度動かすと、控えたトークンで manifest を送り直し、窓を出さずにつながった。

2026-12-01 に、検索のカードとアバターの行の右クリックにも項目が出る事を見た。

まだ確かめていない事：複数選択の帯から押す事、bye を送らずに止めた後の60秒の間の動き、manifest を変えて送り直した時に聞き直す窓。

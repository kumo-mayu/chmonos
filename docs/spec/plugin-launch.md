# オンデマンド起動（外のソフトを押した時に起動する）

外のソフトのメニューの項目を押した時、ソフトが動いていなければ Chmonos が起動する。manifest の `launch`（形と検証は [plugin-manifest.md](plugin-manifest.md)「launch」）を人が窓で許したソフトだけ。決めた経緯は [history](../history/plugin-manifest-2026-11-30.md)「オンデマンド起動」「決めてほしい事」（ユーザ判断 2026-11-30、全部おすすめ）。

済んだのは API と控えの側と、画面で押して起動する所（2026-11-30。下の「画面の側」）。設定で起動だけを外すのは次の commit。

## 守り

- [決定] 起動するのは、許した時に接続から引いた exe（自己申告を使わない）。起動は画面の押しから App が行い、**API の口からは起動させない**。人の押し以外（`itemOpened` などの出来事）では起動しない。
- [決定] 起動の守り：`UseShellExecute = false`（関連付け・動詞・PATH を使わず、控えた絶対パスだけ）・`ArgumentList`（文字列をつながない）・作業フォルダは exe のフォルダ・**トークンを引数にも環境変数にも載せない**・ログは「ソフト「名前」を起動した」だけ（引数とパスは書かない。ユーザー名が入る）。
- 守れる範囲は今と同じ：同じ Windows ユーザーで動く悪意のあるソフトは防げない。防ぐのは事故（違う exe を起動する・ブラウザのページが exe を起動させる・人の知らないうちに起動が増える）。

## 起動できない行

- [決定] ブラウザのページ（オリジンの行）・exe を引けなかった・UNC（`\\` で始まる）など手元のディスクでない場所・exe の指紋を取れなかった。`launch` を書いても全体は受け、答え（`POST …/request/result` の許した時・`PUT /v1/clients/me/manifest`）に `"launch": "unavailable"`。起動は控えない。
- 判定は `PluginLaunches.IsLaunchable`（比べ・控え・答えで同じ物を使う）。
- [仮] ネットワークドライブ（`Z:` などに割り当てた共有）は見分けない（手元の状態に依るため）。

## 控え（`api-clients.json` の行の `launch`）

- [決定] 行に `launch: { exePath, args, exeSha256, exeSize }`（`ApiClientLaunchRecord`）。無い・null は起動を許していない。欄を足しただけで形式の版は上げない。exe の無い起動は読む時に無い物とする。
- [決定]（ユーザ判断 2026-12-01・おすすめ）起動の exe は行の `exePath`（同じソフトかの見分け。拒否の数え方・名前空間の持ち主に使う）と別に持つ。起動の exe を新しい場所へ許し直しても、行の見分けは動かさない。
- 初回：許した時（`…/request/result`）に、接続の exe を読んで SHA-256 と大きさを控える（指紋は錠の外で取る）。

## 起動を外す（設定の「つないでいるソフト」の［起動を外す］）

- [決定]（ユーザ判断 2026-11-30）人が起動だけを外せる。`launch` を null にはせず、行に印 `launchRemoved: true`（`ApiClientRecord.LaunchRemoved`）を付ける：null にすると、次の `PUT …/manifest` を「起動が増えた」と見て毎回窓が出るため。既定値（false）は書き出さない。形式の版は上げない。
- 印がある間：`IsAllowed` は false（メニューは起動しない扱い。応答していなければ今どおり灰色）・`Verify` は `Unavailable`。トークン・書き込みの種類・控えた `launch` は残す。
- 送り直し：同じ形の `launch`（同じ引数・同じ場所の exe）は聞き直さず、印も残す（指紋だけ新しくなる）。引数が違う・exe が違えば今どおり窓で聞き、許されたら印を消して控え直す。拒否なら印も控えも前のまま。`launch` をやめたら控えも印も外す。
- [決定]（ユーザ判断 2026-12-01・おすすめ）書くのは `UiCommand.ChangeApiClients`（専用の命令は足さない）。確認の窓は出さない（外すだけで、ソフトが違う起動を送れば窓で聞く）。ボタンは起動を許していて印が無い行にだけ出し、外した事を行に文字では示さない。外した起動を人が戻す道は作らない（ソフトが違う起動を送った時の窓で許し直す）。

## exe の確かめ

- [決定] 押した時に `PluginEventHub.VerifyLaunch(clientId)`（中身は `PluginLaunches.Verify`）：`Ok`（起動する物 `PluginLaunchTarget`：exe・引数・作業フォルダ）・`Missing`（無い・読めない）・`Changed`（大きさかハッシュが違う）・`Unavailable`（許していない・起動できない行・控えのハッシュが空）。`Ok` 以外は起動しない。exe を読むので画面のスレッドの外で呼ぶ。
- [決定] ソフトを更新した時：トークンを持つソフトが**控えと同じ場所の exe** から `PUT …/manifest` を送り、起動が変わらなければ、控えの指紋を黙って新しくする（その exe は既にトークンを持って動いている）。人には「一度自分で起動してください」と伝える（文は次の commit）。

## 送り直しの比べ（[plugin-manifest.md](plugin-manifest.md) の表の起動の行）

- `ApiClientRequests.CompareNow(row, manifest, exePath)`：控えた起動（引数と exe）と、送られた `launch`・**送り直しの接続の exe**（PUT の時に引く。窓を出す時には接続が無いので列の求めに控える）を比べる。
- 起動を足した・引数を変えた・接続の exe が控えの exe と違う → 窓（起動の節。exe が違えば「前に許可した実行ファイル」）。許せば今の exe と指紋で控え直す。拒否なら前のまま。
- [決定]（ユーザ判断 2026-12-15）接続の exe が行の `exePath` と違えば、比べる前に 409 `otherProgram`（[plugin-manifest.md](plugin-manifest.md)「送り直しの口」）。ソフトを更新して置き場所が変わった時も、SDK が求め直して新しい行として窓で聞く。exe の違いで上の窓が出るのは、行の `exePath` が null の行（許可を求めた接続の exe を引けなかった）と、この決まりの前に起動の exe だけを許し直した行に限る。
- 起動をやめた → 聞かずに外す（減るだけ）。この接続では起動できない（exe を引けない・UNC）→ 比べず控えはそのまま、答えに `unavailable`。

## 閉じた直後の押し（決めてほしい事 14：D＋A）

- [決定] D：ソフトが終わる時に `POST /v1/plugin/bye`（ソフトのトークンだけ。本文なし。204）。受けたら、次に `GET /v1/plugin/events` で取りに来るまで応答していない扱い（待っている問い合わせが残っていても）。残っている待ちは、待ちの終わりを待たずに空で返す（終わるソフトが待ちの終わりを待ってから閉じる作りでも、30秒止めない。2026-12-01）。知らせないと、最後に取りに来てから60秒は応答中とみなし、閉じた直後の押しを起動せずに積む。
- [決定] A：Chmonos が起動したプロセスの終了を見て、終わったら `PluginEventHub.ProcessEnded`（bye と同じ扱い）。落ちた時も拾う。

## 列の古い出来事（決めてほしい事 15：A）

- [決定] 起動する時に `PluginEventHub.DropQueuedForLaunch(clientId)` でそのソフトの列を捨てる（捨てた数を返す。結果を受けられる押しも忘れる）。呼ぶのは起動待ちを持ち、起動すると決まった後（`Start` の直前）で、起動待ちをまだ列へ積んでいない時だけ捨てる（持てなかった・起動しなかった時に列を失わない。持った後に取りに来て積んだ押しを捨てない。review-2026-12-04 の残りの3か所の5）。捨てた分は次に取りに来た時の `dropped` に数える（あふれと同じ式）。
- 列が空で捨てた物がある時、答えの `last` は捨てた所まで（`after` のままだと次も `dropped` が立ち、待つ問い合わせが待たずに返り続ける。あふれにも効く）。

## 起動待ち

- [決定] `PluginEventHub.HoldForLaunchAsync(clientId, menuId, spot)`：押した時点の商品を詰め、列の外の「起動待ち」に1つ持つ。App は起動する**前**に呼ぶ（後だと、すぐ取りに来たソフトに渡し損ねる）。条件・項目・止めているかは確かめ、応答しているか・起動してよいかは見ない（App が先に見る）。
- そのソフトが**新しく** `GET /v1/plugin/events` で取りに来た時に、通番を振って列へ積む（結果の口で受けられる）。起動の前から待っている問い合わせには渡さない。
- [決定] 30秒（`LaunchWait`）を過ぎたら捨て、後から取りに来ても積まない（古い操作を後で走らせない）。時計は差し替えられる（`PluginEventHub` の時計）。
- [決定] 起動待ちの間の2つ目の押しは `PluginMenuBlock.LaunchWaiting` で断る（文「{名前}の起動を待っています。」は次の commit）。
- 答え `PluginLaunchHoldResult`：`Held`・`Name`・`Reason`・`Delivered`（列へ積んだら通番、時間切れ・取り消し・ソフトの取り消しで null）。バーの照らしは今と同じ `(ClientId, Seq)`。
- `CancelLaunch(clientId)`（起動に失敗した・すぐ終わった・App が打ち切った。まだ積んでいなければ true）・`IsLaunchWaiting(clientId)`。

## 画面の側（App の `PluginMenuService.PressAsync`）

- [決定] 応答している時は今のまま送る。応答しておらず `LaunchAllowed`（行の控えを見るだけ。exe は読まない）の時：起動待ち中なら「{名前}の起動を待っています。」→ Chmonos が起動したプロセスが生きていれば起動せず「{名前}が応答していません。」（二重起動。自分で起動していない物は探さない）→ `VerifyLaunch`（画面のスレッドの外）→ `HoldForLaunchAsync` → **起動の直前に `StillLaunchable`（今の行の起動が確かめた物と同じか。exe は読まない）。外された・変わっていれば起動せず `CancelLaunch` して「{名前}が応答していません。」（灰色と同じ扱い）** → `DropQueuedForLaunch` → 起動。
- [決定] 照らし直す中身（`PluginLaunches.Matches`）：exe のパス・引数（順に全部）・指紋（ハッシュと大きさ）。引数は人が許した起動の一部で、指紋は許した exe そのものなので、どれが違っても別物。確かめの間（exe を読む間）に設定で起動を外す・manifest の送り直しで変わると、前の物で起動してしまうため（Codex の点検 2026-12-01）。確かめの待ちは `PluginEventHub.LaunchFingerprintOf` で試験が差し込む。
- [決定] 起動しない時：`PluginEventHub.CanLaunch` が無い・false（App が窓を出す時に差し込む。管理者で動いている・窓が無い時は false。画面の無い起動の間・`--mcp`・試験の既定では起動しない）・止めた・取り消した・人の押し以外。
- [決定]（ユーザ判断 2026-12-01・おすすめ）画面の無い起動から通知領域で窓を開いた後は、押す人がいるので起動する。
- [決定] メニュー：`MenusFor` は、応答していなくても起動してよいソフトを灰色にせず `PluginMenuSoftware.Launches`。項目の吹き出し「押すと{名前}を起動します。」。条件に合わない灰色は今のまま。
- [決定] 待ちの打ち切りは App（hub はタイマーを持たない）：取りに来た・プロセスが終わった・30秒（時計は差し替えられる）の早い方。積んだかは `Delivered` の値で決める。
- バー：「{名前}を起動しています…」→ 積んだら「{名前}に送りました。」（結果で今と同じく差し替え）／「{名前}を起動しましたが、応答がありません。」／「{名前}を起動できませんでした。」／「{名前}は起動しましたが、すぐに終わりました。」／`Missing`「{名前}の実行ファイルが見つかりません。」／`Changed`「{名前}の実行ファイルが許可した時と変わっています。一度自分で起動してください。」。後の押しのバーを、前の起動の続きで上書きしない。
- [決定]（ユーザ判断 2026-12-01・おすすめ）Chmonos が起動したプロセスが生きていて応答していない時も、メニューは「押すと起動します」のままにし、押した時に「応答していません」と出す（見分けて出し分けるには、起動したプロセスの状態を hub へ伝える口が要る）。
- 起動は `IPluginLauncher`（本物は `ProcessPluginLauncher`。`StartInfoOf` が上の「守り」を組む。[決定] CHMONOS_ で始まる環境変数は子へ渡さない（ユーザ判断 2026-12-01・おすすめ））。起動したソフトは閉じる時も止めない。起動したプロセス（`IPluginProcess`）は、終わって控えから外す時に Dispose する（ハンドルを持ち続けない。review-2026-12-04 の残りの3か所の7）。

## コード

`Chmonos.Api/PluginLaunches.cs`（`IsLaunchable`・`FingerprintOf`・`RecordOf`・`Verify`・`PluginLaunchCheck`）・`Chmonos.Core/Models/ApiClients.cs`（`ApiClientLaunchRecord`）・`PluginManifestUpdates`（`Compare` の `approvedExe`・`Apply` の起動）・`ApiClientRequests`（`CompareNow`・`ApplyQuietlyAsync`・`SubmitManifest` の exe）・`PluginEvents.cs`（`Bye`・`DropQueued`・`HoldForLaunchAsync`・`CancelLaunch`・`VerifyLaunch`）・`PluginEndpoints.ByePath`・App の `Services/PluginLauncher.cs`・`PluginMenuService`。
試験 `ApiClientLaunchTests`（控え・unavailable・指紋の黙った更新・違う exe・足す・変える・やめる・押した時の確かめ）・`PluginLaunchHubTests`（bye・古い出来事を捨てる・起動待ちの積む／時間切れ／2つ目／取り消し／前から待つ問い合わせ）・`PluginManifestCompareTests`・`ApiPluginLaunchTests`（App：押して起動・時間切れ・すぐ終わった・起動の失敗・二重・閉じた直後・起動しない時・管理者・起動の作法）。

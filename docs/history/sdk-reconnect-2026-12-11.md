# SDK のつなぎ直しと、雛形をソリューションに入れる事（2026-12-11）

今の動きは [sdk/README.md](../../sdk/README.md)「つながり方」「知らせを受ける」。ここは決めた経緯と、仮に決めた所の理由。

## つなぎ直し [決定]

- きっかけ：`run`／`RunAsync` は、Chmonos が閉じた・途中で 401・events が reset を返した時に例外で終わっていた。README は「起動し直したら購読も送り直して」と書いていたが、知らせる口が無くてできなかった。PowerShell の見本（`tools/plugin-sample/`）は探し直してつなぎ直す作り。
- ユーザ判断：3つの場合は終わらずに札を探し直し、manifest を送り直し（トークンが効かなければ許可を求め直し）、購読し直せるようにする。待つ間隔は短くしすぎない。つなぎ直した事を知らせる口を足す（`on_reconnect`／`onReconnected`）。止めたらすぐ抜ける。結果を返す所の 400・404 はその1件だけ諦める。
- 待つ間隔は3秒から倍ずつ30秒まで（根拠は `ChmonosClient.cs`・`chmonos.py` のコメント）。reset と 401 は Chmonos が動いているので待たずにつなぎ直す。
- 「つながらない」と見なす範囲（ユーザ判断 A）：通信の誤りだけ（C# は `HttpRequestException` と HttpClient の時間切れ、Python は `URLError`・`ConnectionError`・`socket.timeout`）と、クライアントが出す notRunning・apiOff・manyRunning・503。初めは `IOException`／`OSError` 全体を入れていたが、利用者の処理（`onOther`・`onReconnected`）が投げたファイルの誤りまで「つながらない」と取り違えて繰り返すので狭め、利用者の処理の誤りはつなぎ直さずにそのまま外へ出す。

## 仮に決めた事 [案]

- 503・notRunning・apiOff・manyRunning・時間切れは、上限30秒の間隔でずっと待ち続ける。許可を求め直して断られた時と、ほかの status は終わる。
- つなぎ直すたびに3秒からやり直す。つながらなくなった時に、その回で処理していない出来事は捨てる。
- つなぎ直す途中で止めた時は bye を送らない（閉じたポートへの接続は Windows で断られるまで2秒ほどかかる）。

## 雛形をソリューションに入れる [決定]

- ユーザ判断：`sdk/csharp/console/ChmonosConsoleSample.csproj` を `Chmonos.sln` の `sdk` フォルダに入れ、普段のビルドで一緒にビルドする（クライアントを直して雛形が通らなくなったら気づける）。csproj は直さずに警告0・エラー0で通った。

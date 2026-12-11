# 画面の言い回しの見直し一覧（2026-12-11・直していない。ユーザが決めてから直す）

元は [wording-inventory-2026-12-11.md](wording-inventory-2026-12-11.md) §3 の 1・4 とユーザ判断（「確認して決める」「揃えるが見てから決める」）。
数は `node tools/wording.mjs --json` の全件（App・Core の画面に出る文。コード名・コメントは除く）から数えた [実測]。
印：**[決定済み]** は過去のユーザ判断あり（`docs/spec/ui-terms.md`・`ui-terms-avoid.md`）。`done-index.md` には語の使い分けを決めた記録は無い（所持・手元などは機能の項目に出るだけ）。

## 1. 「確かめる」（81件）

意味ごとに 3 つに分けた。**注意**：画面には「確認待ち・確認済み」（人が見て確定する状態。`ui-terms.md:105`）が既にある。機械的に「確認」へ寄せると、アプリの調べ物とこの状態が混ざる。

おすすめ：
- **A（人が確かめる）は「確認してください」に直す。** 一般のアプリの言い方で、混ざる心配がない。
- **B（アプリが調べる）は動詞のまま「確認しています／確認できません」に直す。** 名詞の「確認」は使わない（確認待ちと混ぜない）。迷うなら「調べています」でもよい。
- **C（中身）は今のまま**（[決定済み] 2026-09-24「中身を確かめた」「確かめを省いた」）。

### A. 人が確かめる（42件）

画面を見た人・ファイルや通信を調べる人に「確かめてください」と頼む文。案は「確認してください」。

| ファイル:行 | 今の文 | 案（変える場合の文） |
|---|---|---|
| Chmonos.App/App.xaml.cs:615 | 前のバージョン用のバックアップを作れなかったため、開けませんでした。ディスクの空きを確かめてから、もう一度開いてください。 | 前のバージョン用のバックアップを作れなかったため、開けませんでした。ディスクの空きを確認てから、もう一度開いてください。 |
| Chmonos.App/ViewModels/ChangeItemIdDialogViewModel.Search.cs:172 | BOOTHに問い合わせできませんでした。通信を確かめて、少し待ってからもう一度「自動検索」を押してください。 | BOOTHに問い合わせできませんでした。通信を確認て、少し待ってからもう一度「自動検索」を押してください。 |
| Chmonos.App/ViewModels/EditViewModel.Extensions.cs:281 | プラグインの情報に、保存できない値があります。欄の下を確かめてください。 | プラグインの情報に、保存できない値があります。欄の下を確認てください。 |
| Chmonos.App/ViewModels/ImportViewModel.cs:1054 | 取り込みを始められませんでした。ドロップしたファイルやフォルダが見つかりません。場所を確かめて、もう一度ドロップしてください。 | 取り込みを始められませんでした。ドロップしたファイルやフォルダが見つかりません。場所を確認て、もう一度ドロップしてください。 |
| Chmonos.App/ViewModels/ImportViewModel.cs:1301 | 監視フォルダを読めませんでした。フォルダのある場所を確かめてください。 | 監視フォルダを読めませんでした。フォルダのある場所を確認てください。 |
| Chmonos.App/ViewModels/ImportViewModel.cs:2091 | BOOTHで見つからなかったものが {summary.NotFound} 件あります。下の「未確定を開く」から確かめてください。 | BOOTHで見つからなかったものが {summary.NotFound} 件あります。下の「未確定を開く」から確認てください。 |
| Chmonos.App/ViewModels/ImportViewModel.cs:2167 | 未確定に、壊れていて開けないzipが {files} 件あります。下の「未確定を開く」で確かめて、ダウンロードし直してください。 | 未確定に、壊れていて開けないzipが {files} 件あります。下の「未確定を開く」で確認て、ダウンロードし直してください。 |
| Chmonos.App/ViewModels/ImportViewModel.cs:2183 | 下の「壊れたzipがある商品を検索で開く」で確かめて、ダウンロードし直してください。 | 下の「壊れたzipがある商品を検索で開く」で確認て、ダウンロードし直してください。 |
| Chmonos.App/ViewModels/ImportViewModel.cs:2215 | 読めなかったフォルダが {folders} 件あり、取り込めていません。エクスプローラで開けるかを確かめてから、もう一度取り込んでください。 | 読めなかったフォルダが {folders} 件あり、取り込めていません。エクスプローラで開けるかを確認てから、もう一度取り込んでください。 |
| Chmonos.App/ViewModels/ImportViewModel.cs:2221 | ほかのアプリで開いていないか、エクスプローラで開けるかを確かめてから、もう一度取り込んでください。 | ほかのアプリで開いていないか、エクスプローラで開けるかを確認てから、もう一度取り込んでください。 |
| Chmonos.App/ViewModels/ItemRows.cs:453 | ファイルを確かめられません。権限を確かめてください。 | ファイルを確認できません。権限を確認てください。 |
| Chmonos.App/ViewModels/ItemSelectionActions.cs:324 | 改変のファイルを保存できませんでした。保存先のドライブと空き容量を確かめてください。 | 改変のファイルを保存できませんでした。保存先のドライブと空き容量を確認てください。 |
| Chmonos.App/ViewModels/MainViewModel.Drop.cs:150 | BOOTHから画像を取れませんでした。通信を確かめて、少し待ってからもう一度お試しください。 | BOOTHから画像を取れませんでした。通信を確認て、少し待ってからもう一度お試しください。 |
| Chmonos.App/ViewModels/MainViewModel.PastedItems.cs:236 | 通信を確かめて、少し待ってからもう一度お試しください。 | 通信を確認て、少し待ってからもう一度お試しください。 |
| Chmonos.App/ViewModels/ModificationViewModel.cs:1522 | VRChatに着替えを送りました。着替わらないときは、VRChatでOSCが有効か、このアバターを着られるかを確かめてください。 | VRChatに着替えを送りました。着替わらないときは、VRChatでOSCが有効か、このアバターを着られるかを確認てください。 |
| Chmonos.App/ViewModels/ResolveViewModel.Candidates.cs:179 | BOOTHに問い合わせできませんでした。通信を確かめて、少し待ってからもう一度「{ProposeButtonText}」を押してください。商品IDが分かっていれば、「商品IDで登録」に直接入れられます。 | BOOTHに問い合わせできませんでした。通信を確認て、少し待ってからもう一度「{ProposeButtonText}」を押してください。商品IDが分かっていれば、「商品IDで登録」に直接入れられます。 |
| Chmonos.App/ViewModels/SettingsViewModel.Api.cs:326 | 情報を消せませんでした。保存先のフォルダに書き込めるかを確かめてください。 | 情報を消せませんでした。保存先のフォルダに書き込めるかを確認てください。 |
| Chmonos.App/ViewModels/SettingsViewModel.Api.cs:565 | APIの設定を保存できませんでした。保存先のフォルダに書き込めるかを確かめてください。 | APIの設定を保存できませんでした。保存先のフォルダに書き込めるかを確認てください。 |
| Chmonos.App/ViewModels/SettingsViewModel.Api.cs:645 | APIの設定を保存できませんでした。保存先のフォルダに書き込めるかを確かめてください。 | APIの設定を保存できませんでした。保存先のフォルダに書き込めるかを確認てください。 |
| Chmonos.App/ViewModels/SettingsViewModel.Api.cs:677 | トークンを作り直せませんでした。保存先のフォルダに書き込めるかを確かめてください。 | トークンを作り直せませんでした。保存先のフォルダに書き込めるかを確認てください。 |
| Chmonos.App/ViewModels/SettingsViewModel.cs:2480 | {result.Copied:N0} ファイルを「{picked}」へ移して置き換えました。 ／  ／ 元々あったものは「{result.ParkedAt}」に移動しました。不要なら、中身を確かめてから削除してください。 ／  ／  | {result.Copied:N0} ファイルを「{picked}」へ移して置き換えました。 ／  ／ 元々あったものは「{result.ParkedAt}」に移動しました。不要なら、中身を確認てから削除してください。 ／  ／  |
| Chmonos.App/ViewModels/UnfinishedCopyPrompt.cs:29 | 選んだ場所は、引越しかバックアップから戻す途中で止まったコピーです。 ／  ／ {folder} ／  ／ 中身を確かめてから、フォルダごと削除してください。 | 選んだ場所は、引越しかバックアップから戻す途中で止まったコピーです。 ／  ／ {folder} ／  ／ 中身を確認てから、フォルダごと削除してください。 |
| Chmonos.App/ViewModels/UnfinishedCopyPrompt.cs:54 | このドライブにはごみ箱が無いため、途中のコピーを削除しませんでした。 ／  ／ {folder} ／  ／ 中身を表示します。要らないファイルを確かめてから、手で削除してください。 | このドライブにはごみ箱が無いため、途中のコピーを削除しませんでした。 ／  ／ {folder} ／  ／ 中身を表示します。要らないファイルを確認てから、手で削除してください。 |
| Chmonos.App/Views/ImportView.xaml:365 | 商品が決まらなかったファイルを、1件ずつ確かめて決めます。 | 商品が決まらなかったファイルを、1件ずつ確認て決めます。 |
| Chmonos.App/Views/ItemFilesPanel.xaml:478 | フォルダを読む権限があるか確かめてください。 | フォルダを読む権限があるか確認てください。 |
| Chmonos.App/Views/ModificationView.xaml:897 | 改変の記録は残ります。外す前に、今の紐付け先と付け直し方を表示して確かめます。 | 改変の記録は残ります。外す前に、今の紐付け先と付け直し方を表示して確認ます。 |
| Chmonos.App/Views/ResolveView.xaml:807 | 商品IDかURLを入れるか、BOOTHの商品ページをドロップしてください。下に表示された商品を確かめてから登録します。 | 商品IDかURLを入れるか、BOOTHの商品ページをドロップしてください。下に表示された商品を確認てから登録します。 |
| Chmonos.App/Views/SettingsView.xaml:1336 | 許可したソフトはありません。ソフトが許可を求めると、確かめるウィンドウが開きます。 | 許可したソフトはありません。ソフトが許可を求めると、確認のウィンドウが開きます。（名詞化する案） |
| Chmonos.App/Views/SettingsView.xaml:1580 | 次に求められたとき、また確かめるウィンドウを開きます。 | 次に求められたとき、また確認のウィンドウを開きます。（名詞化する案） |
| Chmonos.Core/Commands/CommandHandler.cs:78 | 保存先に書き込めなかったので、変更していません。保存先の空きと、ほかのアプリで開いていないかを確かめてください。 | 保存先に書き込めなかったので、変更していません。保存先の空きと、ほかのアプリで開いていないかを確認てください。 |
| Chmonos.Core/Commands/CommandHandler.cs:112 | 保存先のフォルダが見つかりません。ドライブがつながっているか、Googleドライブなどの同期のアプリが動いているかを確かめて、もう一度押してください。 | 保存先のフォルダが見つかりません。ドライブがつながっているか、Googleドライブなどの同期のアプリが動いているかを確認て、もう一度押してください。 |
| Chmonos.Core/Commands/CommandHandler.cs:256 | BOOTHから取れませんでした。記録はそのままです。通信を確かめて、少し待ってからもう一度お試しください。 | BOOTHから取れませんでした。記録はそのままです。通信を確認て、少し待ってからもう一度お試しください。 |
| Chmonos.Core/Commands/CommandHandler.cs:435 | BOOTHから画像を取れませんでした。通信を確かめて、少し待ってからもう一度お試しください。 | BOOTHから画像を取れませんでした。通信を確認て、少し待ってからもう一度お試しください。 |
| Chmonos.Core/Commands/CommandHandler.cs:568 | 商品 {register.ItemId} をBOOTHから取れませんでした。通信を確かめて、少し待ってからもう一度お試しください。 | 商品 {register.ItemId} をBOOTHから取れませんでした。通信を確認て、少し待ってからもう一度お試しください。 |
| Chmonos.Core/Commands/CommandHandler.cs:650 | 自分で追加した画像を移せなかったので、商品IDは変えていません。ほかのアプリで画像を開いていないか確かめて、もう一度押してください。 | 自分で追加した画像を移せなかったので、商品IDは変えていません。ほかのアプリで画像を開いていないか確認て、もう一度押してください。 |
| Chmonos.Core/Commands/CommandHandler.cs:1169 | 商品ID {register.ItemId} を取得できませんでした。商品IDを確かめてください。 | 商品ID {register.ItemId} を取得できませんでした。商品IDを確認てください。 |
| Chmonos.Core/Commands/CommandHandler.cs:1723 | BOOTHに問い合わせできませんでした。通信を確かめて、少し待ってからもう一度押してください。 | BOOTHに問い合わせできませんでした。通信を確認て、少し待ってからもう一度押してください。 |
| Chmonos.Core/Services/FailureText.cs:41 | 保存先の記録（JSON）が壊れていて読めません。手で直した記録があれば、書き方を確かめてください。 | 保存先の記録（JSON）が壊れていて読めません。手で直した記録があれば、書き方を確認てください。 |
| Chmonos.Core/Services/FailureText.cs:43 | BOOTHへ届きませんでした。通信を確かめて、少し待ってからもう一度お試しください。 | BOOTHへ届きませんでした。通信を確認て、少し待ってからもう一度お試しください。 |
| Chmonos.Core/Services/FailureText.cs:47 | OneDriveなどのクラウドにあるファイルをダウンロードできませんでした。同期のアプリが動いているか、ネットにつながっているかを確かめてください。 | OneDriveなどのクラウドにあるファイルをダウンロードできませんでした。同期のアプリが動いているか、ネットにつながっているかを確認てください。 |
| Chmonos.Core/Services/ItemService.cs:713 | BOOTHに問い合わせできませんでした{detail}。通信を確かめて、もう一度お試しください。 | BOOTHに問い合わせできませんでした{detail}。通信を確認て、もう一度お試しください。 |
| Chmonos.Core/Services/VrcOsc.cs:71 | VRChatへ送れませんでした。VRChatを起動し、OSCを有効にしているか確かめてください。 | VRChatへ送れませんでした。VRChatを起動し、OSCを有効にしているか確認てください。 |

### B. アプリが調べる（34件）

アプリが自分で調べている最中・調べられなかった文。案は「確認」だが、「確認待ち・確認済み」（人が見て確定する状態）と混ざらないよう、動詞の「確認しています」「確認できません」に限る。

| ファイル:行 | 今の文 | 案（変える場合の文） |
|---|---|---|
| Chmonos.App/App.xaml.cs:514 | 保存先の {StoreFormat.MarkerFileName} が壊れていて、データの形式を確かめられないため、開けませんでした。 ／  ／ 新しいバージョンのChmonosでこのデータを使ったことがなければ、{StoreFormat.MarkerFileName} を削除すると開けます。使ったことがあれば、新しいバージョンで開いてください。 ／  ／ ［はい］保存先をエクスプローラで開きます。 ／ ［いいえ］何もせずに終了します。 | 保存先の {StoreFormat.MarkerFileName} が壊れていて、データの形式を確認できないため、開けませんでした。 ／  ／ 新しいバージョンのChmonosでこのデータを使ったことがなければ、{StoreFormat.MarkerFileName} を削除すると開けます。使ったことがあれば、新しいバージョンで開いてください。 ／  ／ ［はい］保存先をエクスプローラで開きます。 ／ ［いいえ］何もせずに終了します。 |
| Chmonos.App/App.xaml.cs:532 | データの形式を確かめられなかったため、開けませんでした。 ／  ／ 保存先の {StoreFormat.MarkerFileName} が読めません。同期のアプリなどが開いている場合は、少し待ってから開き直してください。 | データの形式を確認できなかったため、開けませんでした。 ／  ／ 保存先の {StoreFormat.MarkerFileName} が読めません。同期のアプリなどが開いている場合は、少し待ってから開き直してください。 |
| Chmonos.App/Services/UnityVpmGuard.cs:33 | 送る前に、VPMとの重なりを確かめています… | 送る前に、VPMとの重なりを確認しています… |
| Chmonos.App/ViewModels/ApiClientApprovalViewModel.cs:91 | 確かめられませんでした | 確認できませんでした |
| Chmonos.App/ViewModels/ApiClientApprovalViewModel.cs:163 | 前に許可したソフトと同じか確かめられません。 | 前に許可したソフトと同じか確認できません。 |
| Chmonos.App/ViewModels/ApiClientApprovalViewModel.cs:179 | 確かめられませんでした | 確認できませんでした |
| Chmonos.App/ViewModels/ApiConfirmViewModel.cs:18 | 確かめられませんでした | 確認できませんでした |
| Chmonos.App/ViewModels/AvatarsViewModel.cs:2029 | 所有しているか確かめています… | 所有しているか確認しています… |
| Chmonos.App/ViewModels/AvatarsViewModel.cs:2372 | {outage}つながってからもう一度押すと、残りを確かめます | {outage}つながってからもう一度押すと、残りを確認ます |
| Chmonos.App/ViewModels/AvatarsViewModel.cs:2373 | {outage}少し待ってからもう一度押すと、残りを確かめます | {outage}少し待ってからもう一度押すと、残りを確認ます |
| Chmonos.App/ViewModels/ChangeItemIdDialogViewModel.cs:180 | BOOTHにつながらず、確かめられませんでした。このまま移すと、商品情報は後で取得します。 | BOOTHにつながらず、確認できませんでした。このまま移すと、商品情報は後で取得します。 |
| Chmonos.App/ViewModels/FirstRunStoreCheck.cs:25 | 選んだ場所のデータの形式を確かめられませんでした。{StoreFormat.MarkerFileName} が読めません。 ／  ／ 別の場所を選んでください。 | 選んだ場所のデータの形式を確認できませんでした。{StoreFormat.MarkerFileName} が読めません。 ／  ／ 別の場所を選んでください。 |
| Chmonos.App/ViewModels/FirstRunStoreCheck.cs:29 | 選んだ場所のデータの形式を確かめられませんでした。{Core.Services.FailureText.Cause(exception)} ／  ／ 別の場所を選ぶか、少し待ってから選び直してください。 | 選んだ場所のデータの形式を確認できませんでした。{Core.Services.FailureText.Cause(exception)} ／  ／ 別の場所を選ぶか、少し待ってから選び直してください。 |
| Chmonos.App/ViewModels/ImportViewModel.cs:790 | 見つかった商品を確かめています | 見つかった商品を確認しています |
| Chmonos.App/ViewModels/ImportViewModel.cs:1929 | 名前を確かめています | 名前を確認しています |
| Chmonos.App/ViewModels/ItemViewModel.ChangeHistory.cs:48 | 保管した通知を確かめています。 | 保管した通知を確認しています。 |
| Chmonos.App/ViewModels/ItemViewModel.Videos.cs:18 | タイトルを確かめています… | タイトルを確認しています… |
| Chmonos.App/ViewModels/PluginMenuApprovalViewModel.cs:51 | 確かめられませんでした | 確認できませんでした |
| Chmonos.App/ViewModels/SettingsViewModel.Api.cs:739 | 実行ファイルは確かめられませんでした | 実行ファイルは確認できませんでした |
| Chmonos.App/ViewModels/SettingsViewModel.Api.cs:929 | 実行ファイルは確かめられませんでした | 実行ファイルは確認できませんでした |
| Chmonos.App/ViewModels/SettingsViewModel.cs:1389 | ショップのバナーを確かめ直す間隔 | ショップのバナーを再確認する間隔（名詞化する案） |
| Chmonos.App/ViewModels/SettingsViewModel.FolderLayouts.cs:212 | 確かめています… | 確認しています… |
| Chmonos.App/ViewModels/StatsViewModel.cs:146 | 展開したフォルダがあるのを確かめて、このzipだけをごみ箱へ移します。フォルダには触りません。 | 展開したフォルダがあるのを確認て、このzipだけをごみ箱へ移します。フォルダには触りません。 |
| Chmonos.App/ViewModels/StatsViewModel.cs:147 | 同じ中身のファイルがほかにあるのを確かめて、この場所をごみ箱へ移します。 | 同じ中身のファイルがほかにあるのを確認て、この場所をごみ箱へ移します。 |
| Chmonos.App/Views/ApiClientApprovalDialog.xaml:106 | 前のソフトを確かめられません。 | 前のソフトを確認できません。 |
| Chmonos.App/Views/ItemFilesPanel.xaml:479 | 確かめられません | 確認できません |
| Chmonos.App/Views/SettingsView.xaml:812 | 新しいバージョンを確かめる | 新しいバージョンを探す（「確認」だと許可の確認待ちと混ざる） |
| Chmonos.App/Views/SettingsView.xaml:830 | ショップのバナーを確かめ直す間隔 | ショップのバナーを再確認する間隔（名詞化する案） |
| Chmonos.App/Views/SettingsView.xaml:832 | ショップのバナーを確かめ直す間隔 | ショップのバナーを再確認する間隔（名詞化する案） |
| Chmonos.Core/Scanning/UnpackedFolderRemover.cs:158 | 読めない商品の記録があり、商品に登録したフォルダか確かめられないので削除しません。通知の画面から直せます。 | 読めない商品の記録があり、商品に登録したフォルダか確認できないので削除しません。通知の画面から直せます。 |
| Chmonos.Core/Services/AvatarService.cs:681 | 見つかった商品を確かめています | 見つかった商品を確認しています |
| Chmonos.Core/Services/DuplicateFileRemover.cs:47 | 読めない商品の記録があり、同じ中身のほかのファイルが在るか確かめられないので削除しません。通知の画面から直せます。 | 読めない商品の記録があり、同じ中身のほかのファイルが在るか確認できないので削除しません。通知の画面から直せます。 |
| Chmonos.Core/Services/DuplicateFileRemover.cs:134 | 読めない商品の記録があり、展開したフォルダが在るか確かめられないので削除しません。通知の画面から直せます。 | 読めない商品の記録があり、展開したフォルダが在るか確認できないので削除しません。通知の画面から直せます。 |
| Chmonos.Core/Services/PendingOperationRunner.cs:693 | 操作は済みましたが、保存先に書き込めませんでした。次に起動したときに、もう一度確かめます。 | 操作は済みましたが、保存先に書き込めませんでした。次に起動したときに、もう一度確認ます。 |

### C. 中身の確認（ファイルの中身を読んで同じか調べる）（5件）

ハッシュ計算の言い換え。ui-terms.md:22 は「中身を確かめた」「確かめを省いた」とユーザ判断済み。

| ファイル:行 | 今の文 | 案（変える場合の文） |
|---|---|---|
| Chmonos.App/ViewModels/ImportViewModel.cs:186 | 中身を確かめています… {report.Hashed} 件（{report.Detail}） | 中身を確認しています… {report.Hashed} 件（{report.Detail}） |
| Chmonos.App/ViewModels/ImportViewModel.cs:244 | 読めなかったファイルが {files} 件あり、その中身は確かめられませんでした | 読めなかったファイルが {files} 件あり、その中身は確認できませんでした |
| Chmonos.App/ViewModels/ItemViewModel.MissingSearch.cs:50 | 中身を確かめています… {report.Hashed} 件 | 中身を確認しています… {report.Hashed} 件 |
| Chmonos.App/Views/ImportView.xaml:419 | 中身を確かめた | 中身を調べた（[決定] 2026-09-24 ユーザ判断（ui-terms.md:22）） |
| Chmonos.App/Views/ImportView.xaml:424 | 確かめを省いた | 中身は調べていない（[決定] 2026-09-24 ユーザ判断（ui-terms.md:22）） |

## 2. 揺れている語

件数は画面に出る文の箇所数。例は 3〜5 件。

### 2.1 持っている／所持／所有（持って 28・持つ 12・持たな 3／所持 32／所有 15）

| 語 | 使われ方（例） |
|---|---|
| 所持（32） | 列・見出し・条件：`ItemListColumnCatalog.cs:102`「所持」、`StatsView.xaml:245`「所持商品」、`StatsView.xaml:452`「アバター別の所持数」、`SearchViewModel.Modules.cs:1147`「未所持も含める」、`ItemCardResources.xaml:597`「未所持」 |
| 所有（15） | アバターの画面と改変の画面だけ：`AvatarsViewModel.cs:343`「アバター 5（所有 3）」、`AvatarsViewModel.cs:2030`「所有していない」、`AvatarsViewModel.cs:2889`「所有を保存できませんでした。」、`ModificationHubRows.cs:462`「所有しているアバター」、`AvatarsView.xaml:1217`「取り込んでいないアバターも、所有として扱えます。」 |
| 持っている・持たない（43） | 文の中：`PluginMenuService.cs:366`「ファイルを持っている商品で使えます。」、`ItemRows.cs:625`「持っていないバリエーション向けです。」、`RegisterPastedItemsDialogViewModel.cs:102`「ファイルを持たない商品として登録します。」、`StartupWork.cs:173`「持っていないアバターの画像」 |

- 寄せる案：**列・見出し・条件は「所持」に揃える**（ドメインの定義「所持＝ローカルのファイルを1つ以上持つ」と検索の `is:owned`・列名が「所持」）。アバターの画面と改変の画面の「所有」15件を「所持」に直す。文の中の「持っている」は自然なので残す。
- 印：「持っていない分は『持っていないバリエーション向け』」（`ui-terms.md:99`）は [決定済み]。「所持」の定義は `domain-facts.md`。「所有」の記録は無い（未決）。

### 2.2 紐付け（紐付 96・うち「紐付け」81。関連付け 1。つなぎ先 13）

| 語 | 使われ方（例） |
|---|---|
| 紐付け（81） | `AvatarsViewModel.cs:2466`「紐付けを外せませんでした。」、`AvatarsViewModel.cs:2472`「配布商品との紐付けを外しました。」、`MainWindow.xaml:961`「ファイルを紐付けた商品の非表示を解除します。」、`ModificationViewModel.cs:654`「紐付けたプロジェクトのフォルダが見つかりません。」 |
| 関連付け（1） | `UnityLaunch.cs:178`「.unitypackageの関連付け」（Windows の用語。別の意味なので変えない） |
| つなぎ先（13） | 変換の画面：`ItemConversionEditor.cs:163`「外したつなぎ先（n）」（アバターへの対応づけ。別の意味） |

- 寄せる案：**今のまま「紐付け」で揃っている**。「関連付け」は別の意味、「つなぎ先」は変換の画面の語なので変えない。一般のアプリでは「関連付け」が多いが、「紐付け」は 81 箇所と記録（`ui-terms.md:33`・`:38`・`ui-terms-avoid.md:28`）があり、直す効果より混乱が大きい。
- 印：[決定済み]（`ui-terms.md:38` 「関連づける→紐付け」・`:33`「紐付けを外す」・avoid「結び付ける→紐付ける」）。

### 2.3 手元（72）

| 使われ方 | 件数の目安 | 例 |
|---|---|---|
| 手元にある／ない（ファイルの有無） | 多い（16+5+3 件の形だけで 24） | `CardMenuState.cs:20`「手元にファイルがありません」、`CardMenuState.cs:22`「手元にzipがありません」、`CardMenuState.cs:28`「手元のファイルが見つかりません」 |
| 手元のファイル・記録（自分のPCにある物） | 多い | `SettingsViewModel.cs:1977`「手元のファイルが無くなる 3 商品は、未所持になります。」、`AvatarsViewModel.cs:2320`「手元の説明文とタグを読んでいます…」、`InboxViewModel.cs:888`「手元のファイルは、そのフォルダを取り込み直すと付け直します。」 |
| 手元だけのショップなど | 数件 | 「手元だけのショップ」（BOOTH に無く、自分の記録にだけある） |

- 寄せる案：**残す**。一般のアプリでも「手元」は通じる。「ファイルがありません」で足りる所（「手元に」を削っても意味が変わらない箇所）は削って短くする。
- 印：[決定済み]（`ui-terms.md:42`「手元のフォルダを開く」・`:78`「手元に入った日」は使わない・`:113`「手元にある方の名前」・`:161`「手元の商品の記録」）。

### 2.4 付け直す／付け替える（付け直す 17・付け替える 20）

| 語 | 使われ方（例） |
|---|---|
| 付け替える（20） | 場所の差し替えだけ：`ModificationHubViewModel.Relocate.cs:133`「場所を付け替える」、`ModificationHubView.xaml:340`「移した先のフォルダを選び、改変と検索の条件を付け替えます。」、`ArchiveSwapFlow.cs:133`「改変の記録 3 件を、zipの中の同じファイルに付け替えました。」、`ChangeItemIdDialog.xaml:188`「IDだけを付け替えます。」 |
| 付け直す（17） | ファイルの再登録：`ImportView.xaml:580`「探すフォルダを選んで紐付け直します。」、`ImportViewModel.cs:230`「3 件を新しい場所に紐付け直しました。」、`ChoiceQuestion.cs:55`「この商品に付け直す」、`InboxViewModel.cs:888`「そのフォルダを取り込み直すと付け直します。」 |

- 寄せる案：**区別を保って寄せる**。①ファイルを探して登録し直す＝「紐付け直す」（`ImportView.xaml:580` などは今のまま）。②場所・IDの差し替え＝「付け替える」（今のまま）。③裸の「付け直す」（`ChoiceQuestion.cs:55` 「この商品に付け直す」・`InboxViewModel.cs:888`）は①②のどちらか分からないので、前者を「この商品に移す」、後者を「紐付け直します」に直す（3〜4件）。
- 印：[決定済み]（`ui-terms.md:40` 「場所を付け替える」ユーザ 2026-11-10。「紐付け直す」は改変1つずつの操作と取り違えるので避ける）。③の2件は決定の外（未決）。

## ユーザ判断（2026-12-11）

ユーザ「言い回しもOKだと思います。私の判断は古いものなので案の形に変えてOKです。」

- 1 の A・B・C も 2 の揺れも、この表の案の形で直す。C（中身の確認。2026-09-24 の決定）も案の形に変える
- 案の文は機械的な置き換えが多いので、直す時に1件ずつ読み直す
- 直すのは、第2段の画面の直しを統合した後に、「帯」「札」「印」→「バー」「バッジ」「マーク」と一緒に行う

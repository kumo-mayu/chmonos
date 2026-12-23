# サンドボックス一覧

いずれも `%LOCALAPPDATA%\Chmonos-sandboxes\<名前>` 配下（2026-10-01 に `%LOCALAPPDATA%\BoothAssetManager-<名前>` から移行）。保存先は環境変数 `CHMONOS_HOME` で指定する。
起動は `Start-ChmonosApp -Store <名前>`（例：`-Store tagcheck`）。

## 画面別のデフォルトサンドボックス

ビルド成功後は、修正画面を確認できるサンドボックスで**起動したままにする**（ユーザ指示 2026-09-18「ビルドしたらとりあえず確認できるデータで起動するようにしてほしい」）。

| 修正した画面 | サンドボックス |
|---|---|
| 通知（種別ごとの並び・件数） | `noticheck` |
| 通知・商品ページの「変わった行」（追加・削除・名前・価格・販売終了） | レシピ `notices` で新規作成（ダミーデータのみ。例：`noticeline`） |
| タグ管理 | `tagcheck` |
| 属性管理 | `attrcheck` |
| BOOTH 構造変化バナー | `structcheck` |
| アバター・一般画面 | `friendcheck` |
| 商品ページ | `ui`（同一ハッシュが複数パスにある行は `filecheck`） |
| 本番に近い少件数での確認 | `ui` |
| 改変・Unity 送信 | `d1check` |
| 取り込み・未確定・ファイル移動・大容量 | レシピから専用サンドボックスを作成（下の「レシピから生成」） |

必要なデータが無い場合はサンドボックスを作成してフィクスチャを投入する（下の「フィクスチャ作成手順」）。
**書き込みを伴う検証は、事前に `Backup-ChmonosSandbox`、終了後に `Restore-ChmonosSandbox -Done`**（サンドボックスの説明と実態の乖離を防ぐ）。

## サンドボックス一覧

件数は 2026-09-30 時点の読み取り集計。**BG取得**が「入」のサンドボックスは起動時に BOOTH へ通信し得るため、他インスタンスと並列起動不可（`Start-ChmonosApp` が拒否）。

| 名前 | 中身 | 用途 | BG取得 |
|---|---|---|---|
| `ui` | 本番コピーに検証用取り込み分を追加（商品 49 件。本番は 15 件）。取り込み元 5・監視 1 | UI 確認全般。書き込み可 | 切 |
| `friendtest` | 友人ライブラリコピー（商品 207 件）＋ダミー改変 12 件。以前ユーザが普段使いしていたデータ（2026-11-06 以降は `D:\storage\chmonos` を使用） | **起動・書き込み禁止**（スクリプトが拒否）。確認は `friendcheck` を使用 | 入 |
| `friendcheck` | `friendtest` の複製（2026-09-14。商品 205 件・改変 12 件） | 友人データでの UI 確認。書き込み可 | 切 |
| `noticheck` | 友人データコピー（205 件）＋ダミー `notifications.json`（48 件、全通知種別網羅） | 通知画面（種別並び・件数。「変わった行」確認はレシピ `notices`） | 切 |
| `structcheck` | 友人データコピー（205 件・通知 87 件）。「構造変化」発火用に直近取得の説明文をセクション無し形式へ改変（14 日以内・5 件以上・80%） | ナビの「形式の変化」バナー | 切 |
| `tagcheck` | 友人データコピー（205 件）＋多カテゴリダミー `userTags.json`（大分類 12） | タグ管理 | 切 |
| `attrcheck` | `tagcheck` コピー（2026-09-19）＋ダミー属性 12 種（未使用 2・メモ付き・初期表示 2）。195 件に値設定、5 件は未定義属性「ふわふわ」参照 | 属性管理 | 切 |
| `stress-realcat` | 2,000 件（カテゴリ 5 種・ショップ 14・画像約 1.6 万枚 237 MB）。**作者購入商品データと画像を連番複製したもの**（名前先頭に `[n]`）。2026-09-24 に現行スキーマ（`userTags`・`purchases`）へ更新済み（贈った記録 266 行） | パフォーマンス・メモリ計測（`perf-measure` スキル） | 切 |
| `realcat20k` | `stress-realcat` を 10 倍に連番複製（2026-10-14・2 万件・290 MB）。**画像無し**。実データに近い説明文の 2 万件 | 2 万件メモリ計測（API 検索用インデックス） | 切 |
| `perf20k` | レシピ `manage -Items 20000` 生成（2026-10-07）。商品 2 万件・画像約 4 万枚・タグ・属性・通知・改変入り（説明・画像は実物より軽量）。生成約 8 分 | 2 万件規模の速度・メモリ計測（結果は `docs/research/memory-budget.md`） | 切 |
| `stress-manage` | `stress-realcat` コピー（2026-09-24）＋ダミー：ユーザータグ（大分類 20×小分類 10）・属性 20・通知 1,000 件（半数未読）・改変 300 件（アバター 40・不在パスプロジェクト 30、2 割未紐付け） | 管理画面（タグ・属性・通知・改変の左ペイン）の速度・メモリ計測 | 切 |
| `eval` | 友人データと対応アバター正解ラベル（`items/` 無し。保存先と別形式） | 検出精度評価（`experiments/AvatarEvalBench`） | — |
| `d1check` | 本番コピー（15 件）＋テスト用改変 4 件（「試験用（unity-import-test）」含む） | 改変画面・Unity 送信（送信先はテスト用プロジェクト。**Unity 実機検証はユーザ指示時のみ**） | 切 |
| `heavycheck` | 本番コピー（15 件）＋未確定に大容量ダミー zip 記録 2 件（1,080 MB・624 MB、**実体 zip は削除済み**）。取り込み元は 230 ファイルのフォルダ 1 つ | 重い unitypackage・フォルダビューの未確定確認。zip 再作成は `New-ChmonosFixtureUnityPackage -InZip -Assets 4000 -SizeMB 1000` | 切 |
| `unitypkg` | 本番コピー（15 件）。取り込み元は空フォルダ 1 つ | 取り込みバックグラウンドでの unitypackage 解析 | 切 |
| `mfcheck` | 空サンドボックスにもちふぃった～プロファイル 5 件（`DLforTest/mfcheck/` のハードリンク）を取り込み（2026-11-06）。画像オフ | v1.3.0「変換」機能検証（`docs/research/mochifitter.md`） | 切 |
| `usedcheck` | `updcheck`（**友人データ**・未読強通知 10 件・改変 12 件）のコピー、BG 取得オフ（2026-11-09）。移行で中身更新記録 8 件生成（うち 2 件は改変で使用中） | 使用中商品の更新通知（商品ページバナー・改変行バッジ・検索種別） | 切 |
| `mfimages` | `mfcheck` コピーで画像保存オン、「足りない情報を取得」で商品画像 18 件・アバター画像 42 体を取得済み（2026-11-09） | 変換画面の商品画像・接続先チップホバー時のアバター画像 | 切 |
| `filecheck` | `ui` コピー（2026-09-19・15 件）。1 商品にダミー 2 箇所目パス（不在ドライブ）、2 商品にダミーハッシュで 2 ファイル目を追加 | 商品ページローカルファイルの複数パス表示／カード右クリックのファイル・unitypackage 選択ダイアログ | 切 |
| `pickcheck` | `ui` コピー（2026-11-13・15 件）。商品 3565798 のローカルファイルをダミー zip 2 本（unitypackage 1 個入り・2 個入り、**実体 zip は削除済みの場合あり**）に差替 | 送信 unitypackage 選択ダイアログ（1 個入り zip は展開表示）。リスト表示（`ItemViewMode.List`）で `ItemListSelect`→`SelectionBar.SendToUnity` から開く（Unity 起動要） | 切 |
| `volcheck` | `ui` コピー（15 件）のパスを D:→X:（不在ドライブ）へ書換、`volumes.json` に X:→D: シリアル紐付け（2026-09-29 スキーマ更新済み） | ドライブ文字リマップ（フォルダビューで D: 配下に表示されれば正常） | 切 |
| `importtest` | 空から初回起動ウィザード経由で小フォルダを取り込み（2026-09-28）。作者購入商品 10 件。取り込み元 3・監視 1 | クリーンに近い状態での取り込み。**初回ウィザード確認は不在フォルダを `-Store <フルパス> -AllowNew` で指定** | 切 |
| `bigcheck` | `importtest` コピー（2026-09-30・商品 10 件）。監視空・BG 取得オフ。2 商品に大容量ダミー zip 記録。未確定 411 件、約 8 万件は `scan-cache.json`（23 MB）に残存。**実体フィクスチャ削除済み** | 大容量検証記録（`docs/research/large-files-2026-09-30.md`）。**未確定数万件が必要ならレシピ `bigcheck -Full` で新規作成** | 切 |
| `noticeline` | レシピ `notices` 生成（2026-10-02・商品 12 件・通知 7 件）。ダミーのみ | 通知・商品ページの「変わった行」。書き込み可（再生成可） | 切 |
| `noticeline2` | レシピ `notices` 再生成（2026-10-03。削除行位置 `follows`・バリエーション名変更行付き）。ダミーのみ | 商品ページバナー（削除行を元位置表示・見出しジャンプ） | 切 |
| `noticeline3` | レシピ `notices` 再生成（2026-10-04。バリエーション別価格差分 `prices` 付き）。ダミーのみ | 商品ページの価格変更行バナー | 切 |
| `notices-all` | レシピ `notices-all` 生成（2026-11-18・商品 32 件・通知 33 件で全 12 種別網羅・アーカイブ 2026-09/10）。ダミーのみ | 通知画面の総点検。「zipで登録し直す」「1つ前の版に戻す」は押下可。**「商品情報を取り直す」「BOOTHから作り直す」は BOOTH 通信するため押さない**。「形式の変化」バナーは 14 日で消える | 切 |
| `search-modules` | 台本 `search-modules` で作った写し（2026-12-04。商品 40 件・作り物のソフト3つの拡張データ・保存した検索3つ）。作り物だけ | 拡張の検索の条件（プラグインの情報・group）をユーザが目で確かめる。手引きは `docs/dev/extension-search-check.md`（件数の表は作り直した時の物と同じはず）。条件を足す・保存した検索を変えるのはよい | 切 |
| `movecheck` | `importtest` コピー（2026-09-30・商品 14 件・未確定 0 件・**実体フォルダ削除済み**） | ファイル移動検証記録（`docs/research/large-files-2026-09-30.md`）。**新規検証はレシピ `movecheck` で作成** | 切 |
| `importcheck` | レシピ `movecheck` 生成（2026-10-02）＋ダミー未確定 5 件。フィクスチャは `Chmonos-fixtures\importcheck` | 取り込み・未確定の検証。書き込み可 | 切 |
| `importcheck2` | レシピ `movecheck` 生成（2026-10-05）＋ダミー zip と展開物グループ 3 組（未確定 12 件）。フィクスチャは `Chmonos-fixtures\resolve-1005` | 未確定グループの検証。書き込み可 | 切 |
| `regcheck` | レシピ `movecheck` 生成（2026-10-06）＋BOOTH 不在 ID（99999901）ダミー zip 2 本（未確定 9 件） | 未確定からの登録検証（登録時は BOOTH 通信あり）。使い切ったら `New-ChmonosSandbox -Name regcheck -Recipe movecheck` で再生成 | 切 |
| `searchcheck` | `attrcheck` コピー（2026-10-06・**友人データ**）＋ダミー購入記録 170 件・メモ 38・お気に入り 20・非表示 12。BG 取得・起動時取り込みオフ。ファイルは友人 PC パスのため全件「見つからない」 | 検索フィルタ条件の総合確認 | 切 |
| `fvtcheck` | ダミーのみ（商品 14 件・ID 9000 万番台・未確定 6 件・2026-10-01 作成）。フィクスチャは `Chmonos-fixtures\fvtcheck` | フォルダビュー検証用 | 切 |
| `verA` | ダミーのみ（商品 12 件・ID 9000 万番台・未確定 5 件・2026-09-30 作成） | バージョン比較検証用 | 切 |
| `daily-ui` | ユーザ普段使い `D:\storage\chmonos` のコピー（2026-11-17・約 40 MB）。監視空・起動時取り込みオフ（BG 取得・プリフェッチ・API はオンのため並列不可）。2026-11-18 に `Add-ChmonosExceptionFixtures`（ダミー商品 14 件・未確定 13 件・控え `before-exceptions`）と `SandboxGen attributes 6 70`（控え `before-attributes`）を追加。**ダミー商品・未確定で「自動検索」「情報を確認」「BOOTHから取り直す」を押すと BOOTH 通信する** | UI レイアウト読み合わせ（plan 17）。ユーザ実データを含むため商品名を文書・commit に書かない | 入 |
| `perf-unowned` | `stress-realcat` コピー（2026-11-18・2,000 件）の全商品 `localFiles`・`localFolders` を空化（全カードに「未所持」バッジ表示） | 未所持バッジ有無によるスクロール負荷比較（`stress-realcat` と対比） | 切 |
| `think-edit` | `tour-dense` コピー（2026-11-27・ダミー 277 件）。未編集・未所持を 15 件に調整。UIA 公開オン | 編集フロー検討用（plan 53）。書き込み可 | 切 |
| `think-modules` | `tour-dense-ui` コピー（2026-11-27・ダミー 277 件）にメモ 10・貰った 6・贈った 4・非表示 4 を追加。UIA 公開オン | 検索モジュール検討用（plan 55・54）。書き込み可 | 切 |
| `think-avatars` | `convpairs` コピー（2026-11-27・**ユーザデータ**・49 件・変換ペアあり）。UIA 公開オン | 対応アバター・プロファイル条件検討用。書き込み可 | 切 |
| `perf-gallery` | `daily-ui` コピー（2026-11-18・**ユーザデータ**）。BG 取得・プリフェッチオフ、UIA 公開オン。未所持商品の複製を画像 3・20・78 枚に切り詰めて 2 件ずつ追加（ID `90200310`〜`90209920`） | ギャラリー枚数別の商品ページ・編集画面オープン負荷計測。ユーザデータのため商品名を文書・commit に書かない | 切 |

その他のディレクトリ：`eval2`（検出評価）・`tester-probe`・`backup-20260909-181217`（2026-09-09 本番スナップショット、旧スキーマ。触らない）・`tester`（友人データ新版 289 件、第三者データ、BG 取得オフ）・`history-backup`（Git 履歴書換前バックアップ。**触らない・削除しない**）。
`stress-realcat` は `Backup-ChmonosSandbox` の `before` バックアップを取得済み。

友人データ由来サンドボックス（`friendtest` `friendcheck` `eval` `eval2` `tester` `tester-probe` `noticheck` `structcheck` `tagcheck` `attrcheck` `searchcheck` `usedcheck` `updcheck` `upd2check` `friend2-backup` `compatcheck` `duecheck` `editperf` `ucattr` `ucfriend`）は第三者データ。
スクリーンショットは外部送信せず、ドキュメント・コミット・ログには件数と傾向のみ記載する（`CLAUDE.md`「友人のデータは第三者のもの」）。

一部サンドボックス内に古い `location.json`（不在パス `Chmonos-sandboxes\first` 参照）が残っているが、**`CHMONOS_HOME` 付き起動では無視される**（`location.json` はデフォルト保存先 `%LOCALAPPDATA%\Chmonos` のもののみ読む仕様。`StoreLocation.Resolve`）。

## レシピから生成

ダミーデータのみで構築できるサンドボックスはレシピから生成する。**壊しても再生成できるため、検証ごとに専用サンドボックスを作ってよい**（並列検証時の競合回避）。

```powershell
New-ChmonosSandbox -Name mycheck -Recipe movecheck      # レシピ一覧は Get-ChmonosRecipes
```

| レシピ | 内容 | 生成時間（実測） |
|---|---|---|
| `small` | ダミー商品 12 件（画像あり・カテゴリ 5・ショップ 3） | 4 秒 |
| `many` | ダミー商品 2,000 件（`-Items` 指定可）。画像約 4,000 枚・27 MB | 12 秒 |
| `manage` | `many`＋ユーザータグ（大 20×小 10）・属性 20・通知 1,000・改変 300 | 300 件で 9 秒 |
| `movecheck` | 商品 10 件＋「BOOTHに無い商品」4 件＋未確定 6 件（グループ 2 組）。取り込み元 2・監視 3。`-Full` で 400 MB 大容量 zip 追加 | 5 秒（`-Full` は 7 秒） |
| `notices` | 商品 12 件（画像あり）＋商品ページ変化通知 7 件（うち差分行あり 5 件）。**通知は `ItemService.RefreshAsync` にモック応答を返して生成**（JSON 手組み禁止。`tools/SandboxGen/ChangeScriptData.cs`） | 3 秒 |
| `notices-all` | 商品 32 件で `notices` 実行後、全通知種別・既読・解消済み・アーカイブ 2 ヶ月分を追加（`tools/SandboxGen/AllNoticesFixtures.cs`）。フィクスチャは `Chmonos-fixtures\notices-all` | 数十秒 |
| `search-modules` | 商品 40 件に、作り物のソフト3つの拡張データ（`extsearch`。`tools/SandboxGen/ExtensionSearchFixtures.cs`）：欄の型の全部（数は対数・外れ値・直線と小数・左端を畳む対数）・検索に出さない欄（`search` なし・表・`editable`）・宣言から外して隠した欄・group 2つ（行を一部だけ埋めた商品も）・値の無い商品と空の値・同じ商品に2つ以上のソフト・改変とショップと全体の値・アバター4体と共通素体1つ・保存した検索3つ。最後に選び方ごとの当たる／当たらない件数の表を出し、0 の側があれば失敗する（手引き `docs/dev/extension-search-check.md` の表はその写し）。件数は変えない | 数秒〜十数秒（未測） |
| `bigcheck` | 商品 10 件（大容量 zip 2 件）＋未確定約 5,000 件（破損 zip 2 含む）。`-Full` で未確定約 8 万件・4.8 GB/2.3 GB zip・7 万ファイル zip・1 GB unitypackage（計 8.2 GB） | 11 秒（`-Full` は約 2.5 分） |

- 生成には `tools/SandboxGen`（アプリ本体と同じ `DataStore`・`CommandHandler`・スキャン処理）を使用する（JSON を手組みしない）。スキーマ変更時も再生成で追従できる。
- **BOOTH への通信は一切行わない**（スタブクライアント注入。呼び出されたら回数を出力）。BG 取得・起動時取り込みはオフ（並列起動可）。
- 商品 ID は 9000 万番台・URL は `example.invalid`。実在しない ID のため、**BG 取得をオンにしたり「商品情報を取り直す」を実行したりしない**（次回取得日は 2099 年設定）。
- フィクスチャファイルは `%LOCALAPPDATA%\Chmonos-fixtures\<サンドボックス名>` に配置される。
  後片付けはサンドボックスフォルダ削除（自作レシピ分は報告に記載して削除可）と `Remove-ChmonosFixtures -Set <サンドボックス名>`。
- `many`・`manage` は `stress-realcat`・`stress-manage` の代替にならない（説明文が短く画像が軽量）。**パフォーマンス・メモリ計測は必ず `stress-realcat` を使う。**

### レシピ化していないサンドボックス（元データが必要）

| サンドボックス | 作成方法 |
|---|---|
| `ui` | `New-ChmonosSandbox -From prod -Name <名前>`（本番を読み取りコピー） |
| `d1check`・`heavycheck`・`unitypkg`・`filecheck`・`volcheck` | `-From ui`（または `-From prod`）で複製し、上表の差分を追加。フィクスチャファイルは `fixtures.ps1` で生成 |
| `stress-realcat` | 作者購入商品データ由来（生成スクリプト非現存）。**書き込み検証前に必ず `Backup-ChmonosSandbox`** |
| `stress-manage` | `-From stress-realcat` で複製し `SandboxGen.exe <保存先> manage` を実行 |
| `importtest` | **アプリ起動必須**：不在フォルダを `Start-ChmonosApp -Store <フルパス> -AllowNew` で開き初回ウィザード完了後 `Invoke-ChmonosImport`（BOOTH 通信あり・単独実行） |
| 友人データ系 | レシピ化不可（第三者データ）。`-From friendcheck` で複製してフィクスチャ追加 |
| `showcase` | BOOTH 公開画像用の架空商品 24 件（`tools/SandboxGen/showcase.json`・CC0 画像は `%LOCALAPPDATA%\Chmonos-fixtures\showcase-images`）。`SandboxGen.exe <保存先> init` → `showcase` コマンド。撮影は `ViewShot shot showcase-* --full --scale 2` |
| `tour-dense` | `ViewShot tour` の多件数用：架空 277 件・ショップ 30・アバター 25・未確定 40・改変 30・通知 150・zip 341 本（38 MB）。`node tools/SandboxGen/tour-dense.mjs > <作業用>\tour-dense.json` → `SandboxGen.exe init` → `showcase`（約 2 分・固定シード） |

## フィクスチャ作成手順

1. サンドボックス作成：レシピ（上表）または `New-ChmonosSandbox -From <元> -Name <新名>`（**事前にフォルダを作成する**。不在フォルダ起動時は「保存先が見つかりません」が出て「はい」で本番を開いてしまう）。
2. フィクスチャはサンドボックス内のみに配置。本番・`friendtest` には絶対に入れない。
3. ダミーファイル生成は `fixtures.ps1`（[tools.md](tools.md)）。
   取り込みは `Invoke-ChmonosImport`（UI 経由）または `SandboxGen.exe <保存先> scan <フォルダ>`（ヘッドレス・BOOTH 通信なし）。
4. JSON を手動作成する際は PowerShell の `ConvertTo-Json` を使わない。**空配列が `null` にシリアライズされ**読み込み失敗する（`userTags.json` で 0 件表示になった事例あり）。テンプレート文字列または既存 JSON のコピーを編集する。
5. 値はアプリのスキーマに合わせる。購入種別は日本語（`自分用`・`貰った`・`贈った`）。`self` と書くと再取得がサイレントに失敗する。
6. 新規サンドボックスやフィクスチャを追加したら本表を更新する。検証で書き換えた場合は `Restore-ChmonosSandbox` で戻すか本表を更新する。

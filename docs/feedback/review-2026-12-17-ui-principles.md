# 部品の使い分けの点検（2026-12-17）

原則「部品の見た目は押すと何が起きるかで決める」（`docs/spec/ui-terms.md`「決めた呼び方」の先頭）を採った後、App 全体をサブエージェント 2 体で点検した（読み取りのみ・XAML と ViewModel から。画面は撮っていない）。
問題点だけを書く。直した物は commit に残す。[検証済み] は親が自分でコードを開いて確かめた物。

## 部品の役割

| # | 重さ | 中身 | 場所 |
|---|---|---|---|
| R1 | 高 | [検証済み] 開閉の読み上げ名が「〜を開く」で、用語表の「折りたたむ／広げる」（「開く」は使わない語）と食い違う。画面により「広げる」「閉じる」も混ざる | `Controls/ExpandToggle.cs` NameFor・`ItemViewModel` の VariationsToggleName・`ModificationViewModel` の紐付け先の一覧 |
| R2 | 中 | 開閉の部品が 6 通り（ExpandToggle の三角・素の ToggleButton・文字の ▸▾・右端の ▾・山形）。検索の条件の札は見出し付きの欄なのに、横の一覧を畳むつまみと同じ山形 | `ItemView` の ItemVariationsToggle・ItemSectionHeader、`PickPackagesDialog` の GroupHeader、`SearchView` の ModuleCollapseToggle |
| R3 | 中 | 「▾」が「開いている欄の印」と「押すとメニューが開く」の 2 つの意味で使われている | `ItemRows` の Marker ほか |
| R4 | 中 | 押すと下に開く物の作りが 4〜5 通り。▾ が無く開く事が見えない物（商品ページの小さい帯の「更新」「変更」、統計の日付）。▾ 付きでも、青い字・札の形・小さいボタンの 3 種に割れている | `ItemView` の ItemCompactUsedUpdate・ItemCompactChanges、`StatsView` の日付、`SearchView` の「保存した検索 ▾」「＋ 条件を追加 ▾」 |
| R5 | 中 | 「その他の操作」が「…」と「その他 ▾」に割れている。属性の「…」には、見せ方の選択（並べる向き・数値かグラフか）が入っている | `AttributeManageView` の AttributeItemsMenu |
| R6 | 低 | 「ほか {n} 件 ▾」は、押すとその場で広がらず、飛び先のメニューを開く。決まりの「ほか {n} 件」（その場で広げる）と動きが違う | `ItemView` の ItemMoreChanges |
| R7 | 中 | 別の場所へ移る部品の見た目が 6 系統以上ある（青＋下線・青だけ・下線無し・乗せると下線・色も下線も無し） | HyperlinkButton・SelectableLink・HubLink・MemberNameLink・TagItemLink・FileNameLink ほか |
| R8 | 中 | [検証済み] その場の操作なのに、リンクと同じ青い字で出している | `SearchView` の「条件をクリア」「＋ 今の検索を保存」「＋ 条件を追加 ▾」「保存した検索 ▾」 |
| R9 | 低 | 改変の一覧のアバター名・プロジェクト名（下線付き）は、画面を移らず右の欄の中身を替える。同じ一覧の改変名は下線が無い。右の欄の中身を替えるのを移動と数えるかが決まっていない | `ModificationHubView` |
| R10 | 中 | [検証済み] 「どれか／すべて」の選び方が、ラジオボタン（未入力の条件）とチェックボックス「すべてを満たす商品のみ」に割れている。チェックボックスは、外した時の意味が書かれていない | `SearchView`・`UneditedModule` |
| R11 | 中 | 絞り込みのオン・オフが、スイッチ（開いているUnity）とチェックボックス（未読のみ・所持しているものだけ ほか）に割れている。スイッチはユーザ判断 | `SearchView` の SearchOpenUnitySwitch ほか |
| R12 | 低 | 使われていないように見えるチェックボックスがある（Collapsed で固定） | `AvatarsView` の ToggleInferCommand |
| R13 | 中 | 横につながったボタンの型が 5 つある（Segment・HubSegment・ArchiveSegment は HubSegment の写し・ItemViewModeSegment・ResolveStatusChip） | `ManageResources`・`ModificationHubView`・`InboxView` ほか |
| R14 | 中 | 期間と日付の選び方が、統計（プルダウン＋カレンダーだけで日付を打てない）と検索（4 つのつながったボタン＋入力欄）で違う | `StatsView`・`SearchView` |
| R15 | 低 | 変換の組の並べ替えの見出しが「並び」で、項目と向きが分かれていない（並べ替えの決まりから外れている） | `AvatarsView` の AvatarsConversionPairSort |
| R16 | 中 | [検証済み] 右クリックでしか届かない操作がある：共通素体の札（隣のアバターの札は左クリックで移れる）・まとまりの選択・変換の向きを入れ替える | `ItemAvatarsPanel` の ItemAvatarBaseChip、`SortDividerBorder`、`ItemConversionPanel` |
| R17 | 低 | 押せる名前の行の型が 7 つあり、乗せた時の地の色・下線・指の形がそれぞれ違う | TagItemLink・HubLink・MemberNameLink・FileNameLink・SectionHeaderButton・RowButton・HistorySlotButton |

## 状態と知らせ方

| # | 重さ | 中身 | 場所 |
|---|---|---|---|
| S1 | 高 | [検証済み] 確かめの窓のボタンが「OK／キャンセル」（40 か所）。Microsoft の指針は、確かめには操作の名前のボタンを使い、OK／キャンセルは使わない。ui-dialogs.md の中でも、「押すと何が起きるか分かる名前」と「MessageBox と同じ語」の 2 つの決まりがぶつかっている | `Services/Notice` の呼び出し（例：改変の削除・ごみ箱へ移す） |
| S2 | 中 | エラーの窓のボタンが「OK」。指針では「閉じる」 | `Notice.Show` の Warning |
| S3 | 中 | 「はい・いいえ」だけの窓は Esc でも × でも閉じられない | `ImportViewModel`・`MainViewModel.Drop` |
| S4 | 中 | 失敗を伝える窓のアイコンが Information（12 件） | `ModificationPicking`・`ItemFileActions` ほか |
| S5 | 低 | 確かめの窓のアイコンの決まり（人が押した確かめは全部 Question）が指針（普通は無し・危ない物は Warning）と違う。実装も 2 か所だけ Warning | `SettingsViewModel.Api`・`MemberNewVersionSend` |
| S6 | 中 | 戻せる操作に確かめの窓を出すかどうかが割れている。除外・ファイルを外す・フォルダの登録を外すは窓を出す。取り込み元・監視を外す・非表示は窓を出さず、［戻す］を出す | `FolderViewModel`・`ResolveViewModel`・`ItemViewModel`・`FilePoolViewModel` |
| S7 | 中 | フォルダの「管理対象から除外する」の窓に、戻せるかの 1 行が無い（未確定の同じ操作には書いてある） | `FolderViewModel` |
| S8 | 低 | 属性の統合は確かめが 2 回あり、統合の窓の既定のボタン（Enter）が「統合する」 | `AttributeManageViewModel`・`MergeAttributeDialog` |
| S9 | 中 | 窓のキャンセルのボタンの高さが窓ごとに違う（27 と 32）。赤いボタンは小さいボタンの型が元なので、窓の確定に使うと低くなる | `LocalItemNameDialog` ほか 6 つの窓・`ResetSettingsDialog`・`ApiConfirmDialog` |
| S10 | 低 | 赤の決まり（外すは戻せるかに関わらず赤）が広すぎて、目印として効いていない（約 70 か所）。そのうえ、赤でない「外す」もある | `ItemCardResources` の「お気に入りから外す」ほか |
| S11 | 高 | [検証済み] 押せないボタンに理由の吹き出しが出ない。押せない時も吹き出しを出す設定がメニューの型にしか無い。例：取り込み開始・すべて既読にする・BOOTHのショップページを開く | `App.xaml` の暗黙の Button・`Themes/Controls.xaml` |
| S12 | 中 | 同じ操作でも、使えない時に「押せなくする」か「出さない」かが画面ごとに割れている（BOOTHで開く・商品ページを開く・既読・商品情報を取り直す） | `ItemView`・`ResolveView`・`ShopView`・`InboxView`・`EditView` ほか |
| S13 | 中 | 押せない理由が吹き出しにしか無く、キーボードでは読めない（押せないボタンにはフォーカスが止まらない） | 検出・自動検索の最中のボタン |
| S14 | 低 | 確定のボタンが押せない理由を出していない窓がある | `UnityPickDialog`・`LocalItemNameDialog` ほか |
| S15 | 高 | [検証済み] 設定の API の欄で、保存の失敗・許可の取り消しの失敗を、見出しの右の灰色の 1 行でしか出さない（普通の設定の失敗は窓で出す）。決まりの文も 2 か所で食い違う | `SettingsViewModel.Api` の Status・`SettingsView` |
| S16 | 中 | 画面の状態の 1 行の置き場が画面ごとに違い（上の帯・見出しの右・下の帯）、決まりの型（AreaNotice）を使っていない。失敗も成功と同じ灰色で出る | `AvatarsView`・`ModificationView`・`ModificationHubView`・`FolderView`・`SettingsView` |
| S17 | 中 | コピーした時に結果を知らせる所と、何も出さない所がある。[検証済み] 編集画面で ID を押してコピーしても、結果の 1 行が出ない（結果の行を置いていない） | `EditView`・`SearchViewModel.CardActions`・`PathLine` |
| S18 | 中 | Unity へ送れた事（成功）を、既定で窓を出して知らせる | `UnitySendNotice` |
| S19 | 低 | 取り消しの［戻す］の置き場が 2 通りある（下の帯と、一覧の見出しの横） | ui-rules.md・ui-empty-and-errors.md |
| S20 | 低 | 名前の無い ✓ のボタンがある。アバターの管理の［BOOTH］だけ「BOOTHで開く」と書いていない | `EditView`・`AvatarsView` |

## 原則に足す案（担当の提案。採るかはユーザ判断）

1. 「▾」は押すと下に開く物だけに付け、開閉の印には使わない。「…」は操作の残りだけに使う（R3〜R6）
2. 1 つを選ぶ部品の決まりを広げる：2〜3 択はつながったボタン、4 つ以上はプルダウン。外した時の意味が反対と読めない物はラジオボタン。スイッチは画面に常駐する、すぐ効く切り替えだけ（R10・R11・R13・R14）
3. 右クリックでしか届かない操作を作らない（R16）
4. 確かめの窓は操作の名前のボタン＋キャンセル、失敗の窓は「閉じる」（S1〜S3）
5. 使えない時の分け方を、右クリックと同じく、ボタンにも当てる。有り得ない時は出さない、今の状態でできない時は押せなくして理由を出す。押せない時も吹き出しを出す事を部品の既定にする（S11〜S14）
6. 知らせの置き場は AreaNotice の型だけで持ち、窓は失敗と、取り消せない操作の確かめだけに使う（S15〜S18）

## まだ見ていない事

- MainWindow（ナビ・下の帯）・検索の書き方の吹き出し・フォルダの右クリック・カード以外の右クリックの中身
- 押せない時の吹き出しが無いボタンの数（約 190 か所）は、命令の名前を数えた上限で、1 つずつは見ていない
- 見た目はどれも XAML から読んだ物で、画面では確かめていない

## 直す時に確かめて、直さなかった事

- S12：4 つの操作を画面ごとに見直すと、どれも案 5 の分け方に合っていた。BOOTHで開くは、商品ページ・編集画面ではローカルだけの商品でも ID を変えれば開けるので押せなくし、未確定の候補（仮の ID）は開くページが有り得ないので出さない。商品ページを開くは、商品の無い通知・アバターは出さず、記録の消えた改変の部品は押せなくする。商品ページの「既読にする」は、既読にした後に押す事が無いので出さないままにした。
- S14：既に理由の文を持っていた 7 つの窓は、文が「〜すると押せます」の形でない物（「チェックが1つもありません。」など）も直していない。窓の中にも同じ文が出ていて、試験が文を決めているため。揃えるなら窓の文・試験・吹き出しを一緒に直す
- S14：改変の名前の窓の「同じ名前がある」は、押せなくする条件に入っていないので吹き出しの対象にしていない
- S17：右クリックのメニューのコピー（検索のカード・パスの行・拡張のリンク・選んだ字）は、成功を知らせず、失敗だけ窓で言うと決めた（ユーザ判断 2026-12-17。Windows の右クリックのコピーは黙る）
- S18：結果の1行は検索の選択の帯だけに置いた（ユーザ判断）。同じ帯を使うフォルダ・ショップと、カードの右クリックで改変・選択に足した結果（`SearchViewModel.Tell`）は窓のまま
- R10（A-4 の後）：ラジオボタン 2 つは 1 つの選択が 2 つに見えるので、「いずれか（OR）｜すべて（AND）」のつながったボタン 1 組にした（ユーザ判断）。何どうしを結ぶかは上の見出しで言う
- R11：画面は変えず、一覧を絞るだけの物はチェックボックス、外の物を見続けて動くモードはスイッチ、と決まりに書いた（ユーザ判断）

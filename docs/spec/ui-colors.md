# 色の表と表示の色（今の決め事）

> **要点**：色は2つの表（`Themes/Light.xaml`・`Themes/Dark.xaml`）に集め、画面は鍵でしか色を指さない。2つの表は同じ鍵を持つ。
> 設定の「表示の色」（明るい／暗い／Windows に合わせる。既定は Windows に合わせる）で、その場で表を差し替える。
>
> **コード**：`App/Themes/Light.xaml`・`Dark.xaml`（色の表）・`Controls.xaml`（標準の部品の見た目）・`App/ViewModels/AppTheme.cs`（切り替え・題のバー）・
> `Core/Models/ColorThemeMode.cs`（設定の値と「Windows に合わせる」の決め方）
>
> **試験**：`Core.Tests/ThemeTableTests.cs`（鍵の揃い・直に書かない・DynamicResource で指す・暗い表のコントラスト）・`ColorThemeTests.cs`・`ColorThemePeekTests.cs`（起動の色）
>
> **経緯**：ユーザ指示 2026-09-29「後から色が簡単に変えられるように、色は一元管理する」

## 決まり

- **画面は色を直に書かない。**`#1c1f26` も `White` も書かず、表の鍵を指す。新しい色が要るときは、両方の表に同じ鍵を足してから使う
  （片方に無いと、その色の間だけ参照が空になって黙って透明になる）。試験が XAML を読んで止める
- **鍵は `DynamicResource` で指す。**`StaticResource` は読み込んだ時の色を持ち続けるので、表を差し替えても変わらない。
  鍵でないもの（スタイル・テンプレート・大きさ）は `StaticResource` のまま
- **C# で色を作らない。**要るときは鍵を指す：`element.SetResourceReference(Property, "鍵")`（リンクの色・境目の色）。
  描くたびに色を引く所（画面内検索の印）は `TryFindResource("鍵")`。変換器で色を作らない（表を差し替えても変換器は古い色を持ち続ける。ナビの選んだ項目はトリガーにした）
- **鍵は役割で名付ける**（`ChipText`・`DangerText`）。値が同じでも役割が違えば別の鍵にする（暗い表で逆向きに寄せることがあるため）
- **白い文字を載せる地は `〜Fill`、面の上の色は無印。**明るい表では同じ値（`Accent` と `AccentFill` は #3767a6）でも、
  暗い表では面の上の青は明るく、白い文字の地は濃いまま残す。白い文字は `OnAccent`、絵の上の白は `OnImage`
- **標準の部品のスタイルは `BasedOn` で既定を継ぐ。**`x:Key` 付きのスタイルを当てると `Controls.xaml` の既定の見た目が外れ、
  Windows の白い型に戻る（`SettingCheck`・`NumberBox`・メニューの項目のスタイル）
- **小窓の地**は `DialogFit.Prepare` が、書いていなければ `Surface` を指す（書かないと Windows の既定の白で出る）

## 鍵（131。ほかに Windows の色の置き換え6つ）

値は表のファイルにある。役割ごとに並べ、各行にコメントで何に使うかを書いてある。

| まとまり | 鍵 |
|---|---|
| 面 | `Bg`（画面の地）・`Surface`（カード・バー・窓）・`SurfaceAlt`（乗せた・押せない・一段下げた箱）・`Border`・`BorderStrong`・`Divider`（カードの中の行の線）・`RowDivider`（通知の商品の行どうしの線。暗い表は `Surface`・`TargetBand` の上で 3:1、明るい表は `Border` と同じ。メモ67）・`BarTrack`（棒と進み具合の空き）・`InputBack` |
| 文字 | `Text`・`TextBody`（説明文・数の列）・`TextMuted`・`TextFaint` |
| 強調（青） | `Accent`（面の上の青：選んだ枠・線・棒）・`Link`（文の中のリンクと文字リンクのボタン。暗い表は Accent より一段明るい #82b6f7。説明文のリンクはコードで組む文書の中なので `SelectableText` が鍵を当てる。Windows の `HotTrack` も同じ値で置き換える）・`AccentText`（青の文字の小さなバッジ）・`AccentSoft`・`AccentBorder`・`AccentSoftText`（AccentSoft の上の文字）・`AccentFill`・`AccentHover`（白い文字の地と、乗せたとき）・`OnAccent`・`AccentOverlay`（絵の上の青のバッジ）・`TargetBand`（通知の画面で指した商品の行の地。左の縦線は `Accent`。メモ51） |
| 状態 | `Good`／`GoodSoft`／`GoodBorder`／`GoodFill`、`Warn`／`WarnSoft`／`WarnBorder`、`Bad`／`BadSoft`／`BadBorder`／`BadFill`、`DangerText`／`DangerBorder`（消す・初期化する操作。戻せるかに関わらず）、`PurchasedText`／`PurchasedSoft`／`PurchasedBorder`（購入のバッジ。灰色。緑・赤は BOOTH で変わった所だけに使う。メモ53）、`Unread`／`UnreadSoft`／`UnreadBorder`／`UnreadFill`（通知の未読。カード・リストのバッジ「更新あり」もこの色で、青の「取り込み中」と丸でも見分ける・2026-10-06）、`AdultText`（カード・リストの名前の頭の「R-18」。ピンク。赤は消す操作の色、紫寄りの `Unread` と見分ける。メモ82）、`NeedsWorkFill`（ナビの未特定・未:n）、`DetachedFill`（カードのバー「取り外し中」。灰色の地。無くなったのではないので赤・橙にしない。2026-11-20）、`Star` |
| バッジ | `ChipBack`・`ChipText`・`ChipBorder`・`ChipRemove` |
| ナビ | `Rail`・`RailActive`・`RailHover`・`RailText`・`RailTextActive`・`RailLabel`・`RailTitle`・`RailSubtitle`・`RailMuted`・`RailIntro`（初回の窓）・`RailButtonDimBorder`・`RailNoticeBack`／`Frame`／`Edge`／`Text` |
| 絵の周り | `ImageBack`（絵の枠の地）・`ThumbBack`（小さな絵の枠）・`PlaceholderGlyph`・`FolderIconFill`・`TileText`（ショップの頭文字のタイル）・`OnImage`・`ImageScrim`・`ImageScrimLight`・`ImageHoverShade`・`ImageDotIdle`／`Active`・`ImagePill`（カードの絵の上の選ぶ印）・`GlyphShadowColor`（色） |
| その他 | `DropZoneBack`／`Border`（取り込みのドロップ先）・`SurfaceFade`（バッジの並びの右端の消えるバー）・`PopupShadowColor`（色）・`FindMatch`／`FindCurrent`（画面内検索の印） |
| 入力欄 | `InputBorder`・`InputBorderHover`・`InputBorderFocus`・`SelectionBack`（選んだ文字の地。40% で重なる）・`Caret` |
| チェック・ラジオ | `CheckBack`・`CheckBackHover`・`CheckBackPressed`・`CheckBorder`・`CheckBorderHover`・`CheckMark` |
| プルダウン | `ComboBack`・`ComboBackHover`・`ComboBorder`・`ComboBorderHover`・`ComboArrow` |
| メニュー | `MenuBack`・`MenuBorder`・`MenuHover`・`MenuHoverBorder`・`MenuText`・`MenuTextDisabled`・`MenuSeparator`・`MenuGlyph`（プルダウンの一覧も同じ地） |
| 吹き出し | `ToolTipBack`・`ToolTipBorder`・`ToolTipText` |
| 一覧の行 | `ListHoverBack`／`Border`・`ListSelectedBack`／`Border`・`ListSelectedInactiveBack`／`Border`（自前の行の見た目を持たない一覧） |
| スクロールバー | `ScrollTrack`・`ScrollThumb`・`ScrollThumbHover`・`ScrollThumbPressed`・`ScrollArrow`・`ScrollArrowHoverBack` |
| スライダー | `SliderTrack`・`SliderTrackBorder`・`SliderThumb`・`SliderThumbBorder`・`SliderThumbHover`・`SliderThumbHoverBorder`・`SliderTick` |
| 表の見出し | `ColumnHeaderBack`・`ColumnHeaderHover`・`ColumnHeaderBorder` |
| カレンダー | `CalendarToday`（「今日」の地。文字は `OnAccent`）。ほかは面・文字・一覧の行の鍵を使う（選んだ日は `ListSelectedBack`／`Border`、乗せたときは `ListHoverBack`、前後の月は `TextFaint`、曜日は `TextMuted`） |
| Windows の色 | `SystemColors` の `Window`・`WindowText`・`Control`・`ControlText`・`GrayText`（自前の見た目を持たない所：スクロールバーの角・フォーカスの点線など）。明るい表の値は Windows の既定と同じ |

### 明るい表を作ったときにまとめた色（見て差の分からない物だけ）

| 前 | 後 | 使っていた所 |
|---|---|---|
| `#eecccc` | `BadBorder`（#eec9c9） | 取り込みのエラーの枠・統計の重複のバッジ |
| `#eef0f2` | `ThumbBack`（#edeff3） | 商品ページの絵のバー |
| `#edeff3`（進み具合の棒の地） | `BarTrack`（#f0f1f4） | 編集・取り込み・未特定の進み具合 |

## 暗い表の決め方

- 文字と地は WCAG の AA（本文 4.5:1・大きい文字と部品 3:1）。試験が主な組を計る（下の表）
- 面は3段で、上の段ほど明るい：`Bg` #15171c → `Surface` #1e2127 → `SurfaceAlt` #272b32。入力欄は一段沈める（`InputBack` #17191e）。ナビは地より沈める（`Rail` #101216）
- 面の上の色は明るく寄せる：`Accent` #6fa5ee（明るい表の #3767a6 のままだと暗い面で 2.9:1）・`Good` #5cc497・`Warn` #e3b36b・`Bad` #f08d8d・`Unread` #b4a2f2（2026-10-06 に赤みのピンク #e694c3 から紫寄りへ。カードのバッジを丸にすると「見つからない」の赤・R-18 のピンクと見分けにくかった。明るい表は #5b44a8）
- 白い文字の地（`〜Fill`）は濃いまま。`AccentHover` は乗せると明るくなるが、白が 4.5:1 を切らない #3f76b0 で止めた
- `TextFaint` は暗い表で AA まで上げた（#949ca9。面で 5.8:1、一覧の選んだ行・乗せた行・バッジの上でも 4.5:1。2026-11-12 に #868e9b から。選んだ行で 3.5:1 だった）。一覧の選んだ行の地 `ListSelectedBack` は #1c3250 に沈め、明るさでなく青みと枠で示す。ナビの見出し `RailLabel` は小さい字なので 4.5:1（#7f8797）
- **明るい表も AA に揃えた**（ユーザ判断 2026-09-29）。今の色を移しただけでは10組（`TextFaint`・`TextMuted`・`Good`・`Star`・`InputBorder`・`ScrollThumb`・ナビの見出し）が届かなかったので、
  色味を保ったまま届く所まで最小限だけ濃く（ナビの上は明るく）した。`TextFaint`（#6a6f78）は `TextMuted` とほぼ同じ濃さになるが、
  使う所（入力欄の中の例・つまみ）は大きさと置き場所で見分けられるので、そのままにした（ユーザ確認済み）
- 絵の上の物は絵が変わらないので同じ値。ショップの頭文字のタイル（名前から決まる淡い色）も同じで、文字 `TileText` も同じ濃さ

| 組 | 比 | | 組 | 比 |
|---|---|---|---|---|
| Text / Surface | 13.2 | | OnAccent / AccentFill | 5.7 |
| TextBody / Surface | 10.1 | | OnAccent / AccentHover | 4.7 |
| TextMuted / Surface | 6.9 | | Good / Surface | 7.5 |
| TextFaint / Surface | 4.9 | | Warn / Surface | 8.4 |
| Accent / Surface | 6.4 | | Bad / Surface | 6.8 |
| Link / Surface | 7.7 | | Link / AddedBand | 6.9 |
| AccentText / AccentSoft | 7.5 | | Unread / Surface | 7.2 |
| MenuText / MenuHover | 8.9 | | InputBorder / InputBack（部品） | 3.4 |
| RailText / Rail | 12.6 | | ScrollThumb / ScrollTrack（部品） | 3.2 |

## 切り替え

- **その場で効く。**App.xaml の最初の合わせた辞書（色の表）を `AppTheme` が差し替え、DynamicResource が全部の色を読み直す。
  重さは、窓を出さずにカード2000枚を作って測った（2026-09-29）：作る時間の差はぶれの中、保持は参照1つあたり約120バイト
  （カード1枚に約60の参照で、2000枚すべてを作っても +14MB。一覧は見えている分しか作らない）。差し替えは2000枚の上で約0.5秒
- **Windows に合わせる**は `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize` の `AppsUseLightTheme` が 0 のときだけ暗い。
  読めなければ明るい。Windows の設定を変えたとき（`UserPreferenceChanged`）も追う
- **窓の題のバー**は Windows が描くので、窓ごとに DWM へ暗いバーを頼む（`DWMWA_USE_IMMERSIVE_DARK_MODE`。20、古い版は19）。
  主の窓は `App.OnStartup`、小窓は `DialogFit.Prepare` で見張る
- 設定は `settings.json` の `colorTheme`（`system`／`light`／`dark`）。書くのは `UiCommand.ChangeSettings`。
- **起動の色**（ユーザ判断 2026-09-30）：窓を1つも出さないうちに、保存先の `settings.json` から `colorTheme` の1欄だけを読んで当てる
  （`Core/Storage/ColorThemePeek`。読むだけで、書かない・フォルダも作らない。`AppTheme.Start`）。サービス一式は保存先のフォルダを作り、
  2つ目の起動かを確かめるので、色のために先には作れない。前はサービス一式ができてから当てていて、その前に出る「既に起動しています」の窓が、
  表示の色を「明るい」にしていても Windows が暗ければ暗く出た。
  - 読めない場面は今までどおり Windows に合わせる：初回の窓（設定がまだ無い）・保存先の確認の窓（保存先が見つからない）・壊れた設定。
  - 保存先の確かめで既定の場所へ切り替えたら、そこの設定で読み直す（`AppTheme.UseStoredMode`）。
  - サービス一式ができたら今までどおり設定から作り直す（`AppTheme.Initialize`。同じ色なら表は入れ替えない）。

## 標準の部品（`Themes/Controls.xaml`）

WPF の既定（Aero2）は色を型の中に直に持つので、色の表の鍵で描き直した。形と大きさは Aero2 に合わせ、明るい表では今までとほぼ同じ。
.NET 9 から入った Fluent（`ThemeMode`）には乗らない（部品の形も余白も全部変わる）。

- 描き直した：吹き出し・右クリックのメニューと項目（上のメニューの見出し・下の段・区切り）・入力欄・チェックボックス・ラジオボタン・
  切り替えボタン（自前の見た目の無いもの）・プルダウンと一覧の行・一覧（ListBox・ListView の地）と行・表の見出し（列の幅のつまみ付き）・
  スクロールバー・スライダー（横）・進み具合の棒の既定・畳める欄（自前の見た目の無いもの）・
  カレンダー（検索の日付の絞り込み。日付・月・年のボタンと見出し。部品の名前と日付の状態は Windows の型と同じに持つ。2026-09-29）
- 部品の中の文字は部品の `Foreground` に従う（`FollowOwnerForeground`）。アプリ全体の TextBlock の既定（色 `Text`）が勝って、
  押せない項目・危ない項目の色が出ていなかった。**テンプレートの中の文字には、外のスタイルの資源が届かない**（アプリ全体の既定を拾う）。
  文字の見た目は、そのテンプレートの中身（`ContentPresenter.Resources`）に置く（カレンダーの日付で、前後の月が薄くならず大きさも膨らんでいた）
- **チェックとラジオの中に TextBlock を直に置いた形は、型の `Style.Resources` にも同じ型を置く**（2026-10-04・メモ27-①）。直に置いた文字の論理の親は部品で、
  型の中の `ContentPresenter.Resources` を通らず、アプリ全体の TextBlock の既定が色を固定して、押せないのに文字が濃いまま見えていた（試験 `DisabledToggleTextTests`）
- **知らせと確認の窓**は自前の窓（`Views/NoticeWindow`。2026-09-29）で、面・文字・印を表の鍵で描く。印は情報・質問が `AccentFill`、警告が `Warn`、エラーが `BadFill`。
  決まりは [ui-dialogs.md](ui-dialogs.md)「知らせの窓」
- **白いまま残る物**：ファイルとフォルダを選ぶ窓（Windows が描く）

## 共通の部品のスタイル（`App.xaml`・`Views/ManageResources.xaml`。2026-11-10 に写しを寄せた）

画面ごとに同じ XAML を写さず、ここから引く。色は上の鍵のまま。

- **状態のバッジ**（所持・未編集・取り込み中・見つからない・未特定など。丸い角の細長い枠）：`BadgeGood`・`BadgeWarn`・`BadgeBad`・`BadgeAccent`（`Border` のスタイル。地・枠・角丸 9・余白 7,1）。
  文字の色は中の `TextBlock` に付ける。外の余白・縦の置き方は置き場ごとに書く。前は余白が 7,0 と 7,1（と 6,0）に割れていたので 7,1 に寄せた
- **入力欄の中の案内文**：`InputPlaceholder`（`TextBlock`。字 12・`TextFaint`・当たり判定なし）。左の余白は重ねる先の `TextBox` の `Padding` に合わせる（Padding 7 → 10、8 → 11）ので含めず、置き場ごとに書く
- **青いボタン**：`PrimaryButton`（土台の `Button` を継ぎ、地・字・太さと、乗せたときの色の口だけ指定する。型は写さない）。乗せたときの地と枠は `Controls/ButtonColors` の `HoverBackground`・`HoverBorderBrush`（土台の既定は地 `SurfaceAlt`・枠はそのボタンの今の枠。青は `AccentHover`）。土台の型を直せば青いボタンにも届く。色だけ違う新しいボタンもこの口を差し替える
- **欄を消す ×**：`ClearFieldButton`（土台の `Button` を継ぐので、乗せた色はアプリの型の色）
- **確認待ちの印**：`UnconfirmedDot`・`ConfirmMarkButton`・`RejectMarkButton`（対応アバターのバッジと変換のつなぎ先のバッジ）
- **押せる字**（2 系統。ユーザ判断 2026-12-17・点検 R7・R17・R9）：別の画面や外へ移る字は `Link` の青・乗せると下線（`HyperlinkButton`・`Hyperlink`・`SelectableLink` の `UnderlinesOnHover`）。一覧の行の名前は普通の字・乗せると `SurfaceAlt` の地（`RowNameButton`・`FileNameLink`・統計の `RowButton`）。絵・札は `BareButton`。字に下線を直に書かない（`LinkLookSourceTests`）
- **畳む三角**：`HubToggle`（`ManageResources.xaml`）。並べ替えの行の型は `ReorderRowTemplate`
- **リストの行の見た目**：`ListRowBase`（`Views/ItemCardResources.xaml`）。余白・高さ・右クリックの結び付け・境目の線・乗せたときの薄い灰だけを持つ。
  右クリックのメニューが開いている間も乗せたときの灰を残す（2026-12-03。エクスプローラと同じ。選択は変えない。`Controls/MenuOpenMark`）。あわせて、行には `Accent` の 2px の枠を重ね、商品のカード（`ItemCardFrame`）は地を同じ灰・枠を `Accent` の 2px にする（ユーザ 2026-12-04「複数選択も考慮。もう少し強めよう」。選んだ行の薄い青が並ぶと灰が負け、カードは地の大半が絵なので、枠で示す）。 選んだカードは、リストの選んだ行と同じ `AccentSoft` の地と `Accent` の 1px の枠（ユーザ 2026-12-04。前はチェックだけで分かりにくかった）。カードの中身は枠の内側の丸い角で切る（`ItemCardBorder`。四角い絵が上の角に掛かっていた）。
  検索・ショップ・フォルダの行（`ItemListRowStyle`）と改変の使用アイテムの行（`MemberListRowStyle`）が `BasedOn` で継ぎ、押したときの動き（`EventSetter`）と選んだ行の薄い青は継ぐ側に置く
  （改変の行は名前と右端のボタンだけが押せる）。乗せたときの色を型の Trigger に置かない（型の Trigger は Style の Trigger に勝ち、継ぐ側の「選んだ」が負ける）
- **改変の画面の左の一覧**（ListView ではなく平らな行）は、右に出している行（プロジェクト・アバター・改変・使用アイテム）の地を、リストの選んだ行と同じ `AccentSoft` にする（2026-12-03。乗せたときの灰しか無く、どの行を右に出しているか分からなかった）
- **カードの行の一覧**：`CardRowsListBoxStyle`（`Themes/Controls.xaml`。`CardRowsListBox` が自分で当てる。余白・縦の流し方・仮想化の有無だけ画面が上書きする）

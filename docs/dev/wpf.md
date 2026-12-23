# WPF と .NET の落とし穴

XAML・画面の部品・一覧を書く前に読む。どれも実際に踏んで、画像で見るまで気付かなかったもの。

## 見た目

- 暗黙の `Button` スタイルは `ContentPresenter` の中央揃え・`BorderThickness="1"`・`Height=32` を持っている。
  枠の太さは上書きしても効かない（左の色の帯のような飾りは中身の側に置く）。高さを中身に合わせたいときは `Height="Auto"` を明示する。
  枠なし・透明のボタン（戻る・札の × など）は `BorderThickness="0"` ではなく `Style="{StaticResource BorderlessButton}"` で書く（枠の色の既定 `BorderStrong` が残り 1px の枠が出る。`BorderlessButtonTests` が見張る）
- 暗黙の `Button` の型を写して色だけ変えない（写すと土台を直しても届かない）。乗せたときの地・枠の色は添付プロパティ `ButtonColors.HoverBackground`・`HoverBorderBrush` を `BasedOn` したスタイルで差し替える（`PrimaryButton`。2026-11-10）
- **字の大きさは段の資源を使う**（ユーザ判断 2026-11-10。`App.xaml` の `FontSize*`）：札 `FontSizeBadge` 10・注記 `FontSizeCaption` 11・小さめの本文 `FontSizeSmall` 12・本文 `FontSizeBody` 13（TextBlock の既定）・見出し `FontSizeHeading` 14・画面の題 `FontSizeTitle` 20。
  新しく書く所と、用事で触った画面から寄せる（直書きが 10〜14 に9段あった。全画面をいっぺんには寄せない）。段に無い 10.5・11.5・12.5 は、触ったときに役目で近い段へ寄せる。決まった型（`SmallButton` の 11.5 など）は型の中で直す
- **画面をまたいで同じ役目の部品は1つの型を使う**（Gemini の画面のレビュー §4・2026-12-12）。カード／リストの切り替えは `ItemViewModeSwitch`（`ItemCardResources.xaml`）を `ContentControl` に載せる。列の見出しの無いリスト（タグ・属性の管理・アバター）は `Tag` に「リスト」の吹き出しを渡す。見出しのお気に入りの星は `FavoriteStar`（名前の段の横・22）と `FavoriteStarCompact`（1行の見出し・17）（`App.xaml`）。カードの星は Tab で止めないので入れない。
  画面の上の見出しの帯（題・件数・説明・操作の1段）は `ScreenHeaderBar`（`Border`・地と下の線・1段で高さ 52）と題の `ScreenHeaderTitle`（16・太字。字の段の外）を使い、中身の左右の余白は 20（下の中身の左端も 20 に揃える）。右の操作が多い帯は `SplitRowPanel` で2段に伸ばし、説明は「…」で切る（`ui-rules.md`「1行に左右を重ねて置くバー」）。高さを決め打ちにする帯（右の知らせが出ても下を動かさない未特定など）は `Height="52"` を足す。商品ページ・ショップ・編集の画面の1行の見出し（`CompactHeaderHeight`）は設定で高さが変わる別の物で、この型を使わない（2026-12-12）。
  開閉の三角の絵は `Controls/ExpandMark`（型は `Themes/Controls.xaml`）。丸付き 22 が欄・束・組の見出し、`IsSmall` の丸無し 6×9 が木の行（フォルダ・「Unityで選択」・改変の木）。開閉・乗せた（見出し全体）は置く側から `IsExpanded`・`IsHot` で渡す。
  押す部品（`Expander`・`ExpandToggle`・木の `Button`）は替えない：設定の検索（`SettingsSearchFilter`）が `Expander` の型で欄を見分け、入れ子の `Expander` の結び付けを外して開くため。見出しの三角と文字は `ExpanderHeaderToggle`（`TriangleExpander`・暗黙の `Expander`・`Expander` を使わない見出しで共用）。
  左の欄や絞り込みを畳むつまみ（`PaneCollapseToggle`・検索の `IconExpand`）は役目が違うので山形のまま
- `DockPanel` の子は既定で `Dock="Left"` に落ちる。`Dock="Bottom"` の子は**書いた順に下から積む**（ナビの帯が「設定」の下に出た。帯は「設定」のボタンより後に書く）
- `ContentControl` に見た目（`ContentTemplate`）を当てる前に中身を渡すと、型の名前を出す文字の部品が作られて見える
- **リストの行の型は `ListRowBase` を `BasedOn` で継ぐ**（`ItemListRowStyle`・`MemberListRowStyle`）。写して増やさない。押す動き（`EventSetter`）は継ぐ側に残す：改変の行は名前と右端のボタンだけが押せるので、行全体の押す動きまで共有しない。
  `ControlTemplate.Triggers` の値は Style の Trigger に勝つ。乗せたときの色を型に置くと、継ぐ側の DataTrigger（選んだ行）で上書きできない
- 同じ要素に同じ属性を2回書くと MC3000 でビルドが落ちる（`Foreground` を Style と要素の両方に書いたとき）
- `TextBlock` の中のリンク（`Hyperlink`）に付けた `ToolTip` は出ない（説明文の `RichTextBox` の中のリンクは出る。2026-10-01 に乗せて確かめた）。**囲む `TextBlock` に付ける**（商品ページの ID の「クリックすると商品IDをコピーします」が、付いていたのに出ていなかった。2026-09-29）
- **型（ControlTemplate）を自前にしても、Windows の既定の見た目（テーマのスタイル）の指定は残る。**`Expander` は透明な 1px の枠（`BorderThickness=1`）を持つので、
  型で `TemplateBinding BorderThickness` を描くと、枠を指定していない画面まで四方に1px ずつ広がる。自前の型のスタイルで 0 を指定する（`TriangleExpander`。2026-09-30）
- **自前の型の `Border` は画素に合わせない。**見出しの高さが画素の途中で終わると、下の 1px の線が2pxにぼけて薄くなる（暗い表では束の間の線がほとんど見えなかった）。
  既定の型は `SnapsToDevicePixels="True"` を付けている。線を描く所だけ付ける（型の既定にすると、ほかの画面の丸や三角の縁の滲みまで変わった。2026-09-30）
- **長いパスの部品（`PathLine`）は横に伸びる置き方で使う**（Grid の * の列・DockPanel の最後）。並べた幅で省くので、中身に合わせて幅が決まる置き方では省いた幅のまま広がらない。パスは `Text` ではなく `Path` に渡す。幅で中身を変える部品は、自分の `ActualWidth` ではなく親がくれた枠（`LayoutInformation.GetLayoutSlot`）で決める。文が枠より長いと WPF は文の幅で置いて、はみ出た分を隠すので、`ActualWidth` は枠より大きい（`PathLine` はこれで1字ずつ縮み、リストの1行で39回配置し直していた。2026-12-02）
- 添付プロパティで並べ方を変える部品（`ColumnsPanel.FullWidth`）は、`ItemsControl` の中では**項目を包む `ContentPresenter` に**付ける（`ItemContainerStyle`）。テンプレートの中の `Border` に付けても効かない

## 窓を出す瞬間

- **窓を出してから WPF が最初の1コマを画面へ出すまで、DWM は本文を白で見せる**（暗い表で起動すると2〜3コマ、約65〜150ms 白かった）。
  窓の `Background` も `HwndSource.CompositionTarget.BackgroundColor` も、WPF が描いてからしか効かない（塗っても撮り比べで白いコマの数は同じだった）。
  主の窓は `DWMWA_CLOAK` で隠して出し、`ContentRendered` の後の次の `CompositionTarget.Rendering` で見せる（`AppTheme.HideUntilFirstFrame`。3巡とも白0コマ、中身が出揃う時刻は同じ）。
  描画の回を数えて早めに見せる（2回目）と、白いコマが1つ残ることがあった。見せるのを優先度の低い仕事に回すと、起動の読み込みに押されて約0.3秒遅れた
- 起動の瞬間は目では追えない。約43msごとに画面を撮り、白に近い画素の割合で数える（`docs/research/large-files-2026-09-30.md` の白い地）

## 窓を出さずに描く（`tools/ViewShot`）

台を作ったときに踏んだ物（2026-09-30）。台の中で吸収してあるが、台を直すとき・場面を書くときに要る。

- **どこにも載せずに Measure／Arrange だけで描くと、部品は「画面に載っていない」まま**で、`Loaded` が来ず `IsVisible` も偽のまま。
  View は `Loaded` で読み込みを始めるので空の画面になる。出さない窓口（親が `HWND_MESSAGE` の `HwndSource`）に載せる（`Stage`）
- **窓は出さない限り中身を並べない。**中身を窓から外して載せ替える。外すと、窓の資源（画面ごとの `DataTemplate`）・名前の表（`ElementName`）・
  `DataContext`・地と文字の色が届かなくなるので、載せた先に持たせる（`SceneContext.Unwrap`）。`RelativeSource AncestorType=Window` と `Window.GetWindow` は届かないまま
- **色の表の差し替えは、窓の外の部品には届かない。**WPF が「資源が変わった」を配るのはアプリの窓だけで、先に作った部品は前の色のまま残った。
  載せた根にも同じ表を合わせ、差し替えのたびに入れ替える（`Stage.SyncColorTable`）
- **表示の倍率は `VisualTreeHelper.SetRootDpi` で根に入れる。**描く画像の細かさ（`RenderTargetBitmap` の dpi）だけを上げると、
  画素に合わせる丸めが実行した PC の拡大率のままになる。入れた後は並べ直しを自分で促す
- **送らないと見えない所は `BringIntoView()`** で届く（入力もフォーカスも要らない）。畳む印の開閉のように View が持つ状態は、部品の値を直に替える
- **`RenderTargetBitmap` の文字はグレースケール**（画面は ClearType）。同じ入力なら画素まで同じ画像になるので、前後の比べは 1画素の差まで見られる
- **`new App()` しただけで、起動の処理（`OnStartup`）は走る。**WPF の `Application` はコンストラクタの中で「`OnStartup` を呼ぶ仕事」を積むので、
  `Run` を呼ばなくても、メッセージを回した時点（`Dispatcher.Run`・`PushFrame`・`Dispatcher.Invoke`）で丸ごと走る。
  台は「`Run` を呼ばなければ走らない」と考えて作られ、走るたびに初回の窓か主の窓が画面に出て、サービス一式がもう1組できていた
  （保存先は台が切り離していたので本番には触れなかった）。保存先を切り離していなかった別の道具では、本番の `location.json` の指す先で起動の処理が走った。
  **`App` の側で、入口が自分の実行ファイルのときだけ起動の処理を進める**（`App.IsLaunchedAsApp`。本当の保存先を使う印 `StoreLocation.AllowsUserStore` も同じ条件）。
  道具は `InitializeComponent` で資源だけ読み、`Dispatcher.Run` を自分で回す。道具を作ったら、走っている間にプロセスが窓を持たないことを1回は見る（`EnumWindows`）
- **台は落ち着くまで待って描くので、途中の姿は写らない。**最初の配置だけの1コマを見るには、載せた直後に画面のスレッドを空けずに描く
  （`SceneContext.PresentFirstFrame` と `Shot.Still`。裏で読む絵は灰色のまま写る）。スクロールバーのように途中だけ違う所は `--crop` で外して比べる
- 保存先は `AppPaths.Default` が最初に決めたら変わらないので、場面ごとにプロセスを分ける。サービス一式を組むと、前回の消し残しとして
  一時展開のフォルダ（`%TEMP%\Chmonos\unpacked`）を消す——開いているアプリの展開先を消さないよう、台は一時フォルダごと別にする（`Isolation`）

## 一覧と速さ

- **仮想化しない `ItemsControl` は、`ItemsSource` を差し替えると部品を全部作り直す**（札244枚で約550ms）。
  `ObservableCollection` を足し引きし、減らすときは隠す（`ChipStrip`）
- **WPF の一覧は、画面外の行（既定で上下1画面）を1回の処理でまとめて作る。**部品の多い項目は1回が重くなる。
  検索のカードは白い枠だけ先に並べ、中身を4枚ずつ作る（`DeferredCardHost`）。WPF の一覧は、上へ流すと一番下の行の入れ物を作り直すことがある（2026-11-10 に足跡で確かめた）。作り直しのたびに後回しにすると、その1コマだけ枠が空に見える。
  外すときの知らせ（`Unloaded`）が先に来て、そのときの DataContext はもう「切れた項目」に変わっているので、外された商品は入れ物の側で覚えておく（2026-11-19）
- **押せる札が多く並ぶ所は、札を自分で描き、乗せたとき・止まったときに中身を作る**（`Controls/AvatarChip`。商品ページの対応アバター。2026-11-08）。
  札1枚に部品が十数個・結び付けが二十ほど付き、対応40体で開くたびに約50ms（札を組む約25ms・読み上げの木の約25ms）乗っていた。
  入れ物は `Border` の派生のまま差し替えない（✓・× の出し入れは祖先の `Border` に乗せているかで決まり、`ArrowGroup` は止まっていた物が隠れると次へ移る）。
  描く大きさは、名前の無い中身を1回作って測った幅＋名前の幅（× は見えない間も場所を取るので、数字で決め打ちしない）。
  名前の色と字の形は暗黙の `TextBlock` の型が直に当てる物（上から受け継ぐ値ではない）に合わせる。違うと明るい色だけで字の色がずれた。
  作った直後の部品は結び付けが効いていない（値は次に画面のスレッドが空いたとき）ので、その場で測ると出し分けが入らない
- **後から作る物は、Background の段に積むだけでは最初の絵の後にならない。**WPF は前のコマを画面に出し終えるまで次の描画を待つので、
  その間に Background の仕事が先に走る（商品ページで、開く6回のうち2回が約0.5秒になった。2026-11-08）。
  描く直前の知らせ（`CompositionTarget.Rendering`）を待ってから積む（`Controls/AfterRender`。`ProgressiveItems`・`DeferredSection` が使う）
- **流せるページの欄は、最初の画面に見えない物を絵の後に作る**（`Controls/DeferredSection`。商品ページの右の列の2つ目以降と動画の欄。2026-11-08。編集の画面の左の対応アバター・ファイル・動画も 2026-11-09）。
  進むときは中身の DataContext を前の商品のまま隠し、配置の終わりに、見える範囲（＋先読み）にあるいちばん上の欄を1つずつ出す。
  配置の終わりの知らせは隠した欄すべてに同時に届くので、欄ごとに測ると全部が高さ0のまま「見える」と出る。1か所で聞いて1つずつ出す。
  検索から開くときは、画面が載り終わる（Loaded）前に商品が替わる（`ItemViewHost`）ので、載っているかで分けない。
  全部が要る処理（戻る・進むで途中へ戻す・画面内検索・変わった所へ流す）は `ProgressiveItems.FeedAllNow` がここも出す
- **見出しでまとめた（グループ化した）一覧は、既定では全行を作る**（仮想化されない）
- **GridView は横の仮想化をしない。**行ごとに全部の列のセルを作り、横にはみ出した列の分も結び付けと配置が走る（商品のリストで全部の38列を出すと、縦に流す固まりが既定の列の2倍余り。2026-11-26）。
  見えない列は `GridViewColumn.CellTemplate` を中身の無い型に替える（`Controls/ItemListColumnsView`）。列の型を替えると、`GridViewRowPresenter` は今ある行のセルにもその場で当て直す（試験で確かめた 2026-11-27）。
  型の無いセルは、行の ViewModel を字（型の名前）で出すので、空の型を必ず当てる。見出しをドラッグした後は、行の中のセルの子の順が列の順と一致しない
- **WPF の絵は一度画面に出すと、描画用の写しをもう1枚持つ。**絵のまま保持すると保持1MBにつき全体で約2.2MBになる。
  保持は画素で持ち、WPF の絵は画面に出す分だけ作る（`ThumbnailLoader`）
- **絵は画面のスレッドで復号しない。**`ThumbnailLoader` の `Peek〜`（カード・一覧・頭の絵・原寸・指定の大きさ）で裏で読み、届いたら知らせ直す。
  同期の `Load〜` を使うのは、なぞって絵を送る所だけ（裏へ回すと送るたびに灰色がちらつく）。
  頭の小さな絵（切り抜いて出す物）は短い辺で縮める（`PeekForIcon`・`PeekForFill`）。長い辺で縮めると横長の絵がぼやける
- 仮想化しない一覧を組み直すときは、丸ごと差し替えずに差分で寄せる（`CollectionSync.Apply`）。
  一度に全部入れ替えるなら `RangeObservableCollection.ReplaceAll`（見出しでまとめた一覧は1件ずつ足すと1件ごとに振り分け直す）
- **折り返すボタンの並びは `Controls/GapWrapPanel` に置き、間は `Gap` で空ける。**`WrapPanel` の中の部品に左や上の Margin を付けると、2段目の頭が字下げして上の段に付く。
- **入れ子の一覧（束の中の行・見出しの中の改変）と `ScrollViewer` の中の `WrapPanel` は、仮想化されない。**平らな1本に並べ直し、
  `VirtualizingStackPanel`（`Recycling`・`ScrollUnit="Pixel"`）に載せる。束の枠・字下げ・縦線は行ごとの余白と線で描き分ける
  （通知・改変の左の一覧・タグと属性の管理。2026-09-24：知らせ1000件で7秒、改変300件で8秒、商品2000件で7秒固まっていた）。
  WrapPanel は前が1段に置いていた数で段に切る（`ManageItemLines`。幅は View が一覧の `ViewportWidth` から枠の分を引いて渡す）。
  仮想化するとスクロールバーのつまみは見積もりになり、流すと少し長さが変わる
- **外の `ScrollViewer`（`CanContentScroll=False`）の中に置いた一覧は、仮想化を付けても効かない**（中の板は高さの制限なしで測られ、全部の行を作る）。
  上の段と一覧を1本で流すショップの中では、300件で開いて落ち着くまで約2.4秒・メモリ約260MB になった（2026-10-03）。
  行の入れ物は全部作り、中身だけを見えている辺りの行で作って、遠い行の中身は捨てる（`Controls/ViewportHold`。継がれる「控え」の印を一覧に付け、見えている行だけ外す。
  カードは `DeferredCardHost` が中身を捨て、リストの行は型を線だけの物に替える——隠すだけでは一度作った列と絵が残る）。行の高さを中身の有無で変えないこと。
  欄の1つだけが多くなり得るなら、その一覧に高さの上限を付けて中で流す方が簡単（取り込み画面の探した結果。高さは外の `ViewportHeight` から欄の頭を引く）。
  **一覧の中の ScrollViewer は端でもホイールを「済んだ」にする**ので、一覧の上で画面を送れなくなる。端に着いた後のホイールだけ外へ渡す（`ForwardWheel.AtEdges`）
- **仮想化しない一覧は、一度並べられた後は隠れて（`Collapsed`）いても、項目が来るたびに全部の行を作る**（一度も並べていなければ作らない。試験で確かめた 2026-10-03）。
  カードで開いたショップで、出ていないリストの行を150作っていた（開いた最初の配置ではまだ隠れていない）。隠れている間に項目が替わったら `ItemsSource` を外し、出たときに付け直す
- テンプレートの中の `ScrollViewer` は UI Automation に部品として出ないので、流す操作が消える。一覧は `Controls/ContentItemsControl` にする（窓口から流す操作を渡す）
- `ContentPresenter` は中身を自分の DataContext にする。`<ContentPresenter Content="{Binding Row}" Margin="{Binding InnerMargin}"/>` の Margin は
  行ではなく中身を見て黙って効かない。余白は外の `Border` に付ける（改変の左の一覧で、行の間が4pxずつ詰まっていた）
- 裏から細かく届く進み具合は、最新だけを間引いて出す（`Services/LatestProgress`。`Progress<T>` は全部を画面のスレッドへ積む）
- 検索の View は1つを持ち回す（`Views/SearchViewHost`）。View に状態を足すときは、離れる（Unloaded）・戻る（Loaded）が何度も来る前提で書く。商品ページの View も同じ（`Views/ItemViewHost`・2026-11-07）
- **DataTemplate で出す画面は、同じ型の ViewModel に替わるとき View を作り直さない**（DataContext だけが替わる）。
  View だけが持つ状態（スクロールの位置・フォーカス・コードに持つ控え）は前の物のまま残る（フォルダビューで商品を選び直すと、流した位置 645px が次の商品に残った。2026-09-30）。
  結び付けで ViewModel から来る物は入れ替わる。入力欄の取り消しの履歴は、結び付けで文字が替わると捨てられる。
  組み込んだ商品ページは、別の商品へ替わったら `DataContextChanged` で先頭へ戻す（`ItemView`。主の窓の商品ページは位置が残るまま）
- **画面の外の行を後から足すなら、見えている分までは最初の配置の中で足す**（`Controls/ProgressiveItems`。商品の説明の見出し。2026-09-30。バリエーションの行も 2026-11-07。ギャラリーの小さな絵も 2026-11-20 で、1つが小さく数の多い一覧なので先読みを `LookAheadOverride` で1段に絞る）。
  - 元の一覧が `INotifyCollectionChanged` なら、足し引きのたびに写しを作り直す（`Normal` の段で1回にまとめる。配置より先なので最初のコマは同じ）。
    聞くのは弱い参照（`CollectionChangedEventManager`）。一覧は VM が持ち、画面より長く生きることがある
  - `LayoutUpdated` の中で1行足すと、描く前にもう一度配置が回り、同じ1コマに入る（1回の配置の呼び出しで回り直せるのは153回まで。超えた分は後へ回る）。
    見えている行まで後へ回すと、行が増えるたびに下の欄が押されて跳ねる。残りをまとめて足すと、止まりが2つに分かれるだけで間は流せない
  - **`LayoutUpdated` は、受け取った誰かが並べ直しを頼むと、残りの相手には配られない。**`ScrollViewer` の流す命令（`ScrollToHome` など）は
    自分の `LayoutUpdated` で実行されるので、こちらが行を足し続ける間は番が回らず、位置は前のまま（今の位置で「見えているか」を測って、8行のはずが32行作った）。
    `ScrollViewer.VerticalOffset` も同じ間は古い値を返す。**位置によらない量で測る**（流す部品の中身の上端からの距離）
  - **仮想化しない一覧を短く始めると、流した位置が手前へ詰められる。**使い回された画面で前の中身の位置を残したいなら、分けずに全部足す
  - **`DataContextChanged` は、中の部品の結び付けが新しい値に替わる前に来る。**画面の側で「次の配置でこうなる」を中の部品へ伝えるなら、ここで印を付ける
  - 全部が在ることを当てにする処理（画面内検索・まとめて読む処理）は、先に足し切って並べ直す（`ProgressiveItems.FeedAllNow`）。足しただけでは行の部品はまだ無い
- **ListBox に自前で作った view（`new ListCollectionView`）を渡すと、選びが view の今の行に合わさる**（`IsSynchronizedWithCurrentItem` が既定の時。既定の view では合わさない）。
  新しい view の今の行は先頭なので、差し替えるたびに一度先頭を選ぶ。渡す前に `MoveCurrentTo(今の選び)` をする（変換の左の一覧。2026-12-05）
- **非同期の形で書いた保存も、画面から呼ぶと画面のスレッドで走る。**錠が空いていれば最初の本当の待ちまで同期で進み、続きも画面のスレッドへ戻る
  （商品を開くたびに、履歴と足跡の読む・ディスクへ書き出す・置き換えるで約15ms）。画面を待たせたくない書き込みは `BackgroundWriteQueue` に頼む
- **UI Automation の相手がいると、配置のたびに木の更新が乗る**（商品ページを開く1回で 50〜90ms）。読み上げでなくても、常駐のソフトが相手になる。
  速さを測るときは、相手がいるかで数字が変わる（`docs/research/item-page-open-2026-09-30.md`）

## ドラッグ中に端で流す（`Controls/DragEdgeScroll`。メモ42 2026-10-05 に調べた）

**一般的な形：入力（DragOver）は点の位置を覚えるだけ、流すのは描画の1コマごとに「前のコマからの経過時間×速さ」。**
入力の来る間隔は描画と揃わず、止めると間が空くので、入力のたびに流すと止まっては跳ぶ（DragOver のときだけ流していた版は、台で DragOver を50msごとにすると、60Hz の約66コマ中48〜50コマが止まり、1コマで最大44px跳んだ）。

- **DragOver の来方**：OLE の `DoDragDrop` が、マウスが動くたびと、止めていても周期で呼ぶ（[IDropTarget::DragOver](https://learn.microsoft.com/en-us/windows/win32/api/oleidl/nf-oleidl-idroptarget-dragover)「called frequently」）。
  止めたときの間隔は文書に無く、この PC では測っていない（本物のドラッグはマウスを掴むので、ユーザが使っている間は起こさない）。OLE 自身の端で流す既定は帯 11px・待ち 50ms・間隔 50ms（`DD_DEFSCROLLINSET`・`DD_DEFSCROLLDELAY`・`DD_DEFSCROLLINTERVAL`）
- **WPF は点の下の部品が替わった回に、DragOver の代わりに DragLeave（前の部品）と DragEnter（次の部品）を出す**（[dotnet/wpf DragDrop.cs](https://github.com/dotnet/wpf/blob/main/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/DragDrop.cs) `OleDragOver`）。
  DragLeave は欄まで上がるので、欄の DragLeave で止めると、流れて行が点の下を通るたびに止まる（台で速さが狙いの約45〜75%に落ちた）。
  窓の外へ出たときの DragLeave は、キーの状態を空・点を (0,0) で渡す（同 `OleDragLeave`）。止めるのは「左のボタンの印があり、点が欄の外」のときだけ（`RowReorder.StillInside`）
- **描画の時計**：[`CompositionTarget.Rendering`](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/graphics-multimedia/how-to-render-on-a-per-frame-interval-using-compositiontarget) は1コマに1回、配置の後・描画の前に来る。ここで位置を変えると、同じコマの描画の前にもう1度配置が回る。
  回数は PC と負荷で変わるので、量は経過時間から出す。中身が変わると1コマに2回来ることがあり、描く予定の時刻（`RenderingEventArgs.RenderingTime`）が同じなら2回目は飛ばす。要らなくなったら外す（付けている間は毎コマ描き直す）
- **`DispatcherTimer` は使わない**：[決めた時刻より前には来ないが、ちょうどには来ない](https://learn.microsoft.com/en-us/dotnet/api/system.windows.threading.dispatchertimer)（ほかの仕事の後に回る）。描画とも揃わない
- **`ScrollToVerticalOffset` は次の配置で効き、それまで `VerticalOffset` は前の値を返す**。配置を挟まずに続けて流すと前の分が消える（台で 10px を4回 → 10px）。1コマに1回だけ流す
- **ピクセル単位で流す**：[`CanContentScroll=True`](https://learn.microsoft.com/en-us/dotnet/api/system.windows.controls.scrollviewer.cancontentscroll) の一覧は既定で行単位（位置が行の番号）で、少しずつ流せない。
  `VirtualizingPanel.ScrollUnit="Pixel"` にする（仮想化は保ったまま）。流す量は画面の画素の整数倍に丸め、端数は次のコマへ持ち越す（文字の滲みがコマごとに揺れない）
- **ほかの作り**：Chromium（[AutoscrollController](https://chromium.googlesource.com/chromium/src/+/main/third_party/blink/renderer/core/page/autoscroll_controller.cc)）はドラッグで端に来てから 0.2秒待ち、描画の1コマごとに流す。
  Android の [AutoScrollHelper](https://android.googlesource.com/platform/frameworks/support/+/refs/heads/androidx-main/core/core/src/main/java/androidx/core/widget/AutoScrollHelper.java) は帯を欄の20%・最速まで0.5秒かけて上げ、1コマごとに「前のコマからの経過時間×速さ」。
  [ItemTouchHelper](https://android.googlesource.com/platform/frameworks/support/+/refs/heads/androidx-main/recyclerview/recyclerview/src/main/java/androidx/recyclerview/widget/ItemTouchHelper.java) は端に留まった時間でも加速する（2秒で頭打ち）。
  よく使われる WPF の部品 [gong-wpf-dragdrop](https://github.com/punker76/gong-wpf-dragdrop) は DragOver のたびに1行（`LineDown`）流すだけで、止めると間が空く——これが前の版と同じ形
- 端に近いほど速い・端の外では最速で頭打ち、はどの作りにもある。このアプリは帯 48px・最速 700px/秒・上げ 0.3秒（Chromium の待ちと Android の上げの間。待つだけの間は「効かない」に見えるので置かない）。
  台で測る：`ViewShot shot drag-edge-scroll-measure`（DragOver を時計で真似て、一覧の位置の移り変わりを 60Hz の格子で拾い直す）。
  上の台の数字（コマ数・px・速さ）は、同じ PC で VRChat が動いていたかもしれない間に取った物で、測り直していない。前後の差の向きは、時間に左右されない2つ
  （配置を挟まない4回が10px・行の替わり目の DragLeave）からも同じ

## UI Automation（読み上げ・自動操作）

付け方の決まりは `docs/spec/ui-input.md`「読み上げの名前」。ここは踏んだ形（2026-09-30。どれも見えない窓に載せて、UI Automation の側から木を書き出して確かめた）。

- **素の `Border`・`TextBlock` は、押す動き（`MouseLeftButtonUp`・`MouseBinding`）と `AutomationProperties.Name` を付けても UI Automation に出ない。**
  名前だけ付いていて探せなかった（商品ページ・編集画面の星）。`Controls/PressableBorder` に替える——見た目は `Border` のままで、型が Button・Invoke を持つ部品として出る（星はその後 2026-12-12 に `FavoriteStar` の型のボタンへ揃えた）。
  文字の ✕ は、大きさを持たない `PressableBorder` で包む（余白・手の形・吹き出しは枠へ移す）。コマンドが今は実行できないときは「押せない」と出る
- **素の `ItemsControl` は行を「データの項目」として出し、名前は行の `ToString()`（行の型の名前）になる。値の等しい行は1つにまとめられ**、
  2つめ以降の中のボタンが見えない（同じ文字列3行で、見えたボタンは1つ。等しい `record` も同じ）。繰り返しの一覧は `Controls/ContentItemsControl`。
  中の `ItemsControl.ItemTemplate`・`AncestorType=ItemsControl` は書き換えなくてよい（継いだ型なので当たる）
- **`ItemsControl` を継いだ部品は、窓口を「返さない」ことができない。**`OnCreateAutomationPeer` で null を返しても、WPF が既定の窓口（行を「データの項目」として出す物）を代わりに作る
  （試験で確かめた。2026-09-30）。木から外したい入れ物（カードの段）は、自前の窓口を持たせて「操作できる部品ではない」にする（`Controls/CardRowItems`）——相手の既定の見方では飛ばされ、中身が親の直下に出る
- **`ListBox` の行の窓口（`ListBoxItem`）は一覧の窓口が作る物で、行の部品の側からは替えられない。**行を木に出したくない一覧は、一覧の窓口ごと替えて、
  今作られている行の中から窓口を持つ部品を自分で集める（`Controls/CardRowsListBox`）。使い回す仮想化では、板の子の並びは画面の順と限らず、待っている行も混ざるので、行の番号（`IndexFromContainer`）で並べて -1 を除く
- **親の無い部品は、`BeginInit`／`EndInit` を呼ばないと既定の型が当たらない**（試験で `ItemsControl` を作って測っても、中身が1つも作られなかった）
- **暗黙の見た目（`<Style TargetType="ListView">`）は、型がぴったり同じ部品にしか当たらない。**継いだ型（`Controls/ItemListView`）は文字の色の指定が外れるので、
  型の側で `SetResourceReference(StyleProperty, typeof(ListView))` と名指しする。窓口（AutomationPeer）を足すために部品を継ぐときは、暗黙の見た目が在るかを `Themes/Controls.xaml` で確かめる
- **`ListView`（GridView）の行は「選ぶ」しか持たない。**行を押して画面を移る一覧は、行の窓口に Invoke を足す（`ItemListView`。`ListViewAutomationPeer.CreateItemAutomationPeer` を上書きし、
  列の見出しと行を作る `GridViewAutomationPeer` は自分で渡す）
- **`ListBox` の行の名前は、付けなければ行の `ToString()`（型の名前）。**`ItemContainerStyle` で `AutomationProperties.Name` を行の名前に結ぶ。
  暗黙の行の見た目が在るので、`BasedOn="{StaticResource {x:Type ListBoxItem}}"` を付ける（付けないと見た目が既定に戻る）
- **`Expander` の見出しの押す所（型の中の `ToggleButton`）は、見出しが文字の並びや札だと名前が無い。**型（`TriangleExpander`・暗黙の `Expander`）が `Expander` の名前を継ぐので、`Expander` に名前を付ける
- **隠している部品（`Collapsed`・`Hidden`）は、UI Automation の既定の見方（操作できる部品だけ）に出ない。フォーカスも受けられない。**乗せたときだけ出すボタンを `Hidden` で隠すと、乗せるまで探せず、Tab でも止まれない。
  キーボードから届かせる物は透明（`Opacity=0`）で隠し、透明な間はマウスを通す（`IsHitTestVisible=False`。見えないボタンを押させない）。`App.xaml` の `RevealOnHoverOrFocusButton`。自前の窓口で「操作できる部品」を常に真にすると、隠した枠まで出る
- **中身が文字のボタン・チェック・メニューの項目は、名前から最初の「_」が消える**（アクセスキーの印として。`AutomationProperties.Name` を付けていても消える。「__」は「_」に戻る）。
  画面の表示は、型の `ContentPresenter` が `RecognizesAccessKey="True"` を持つときだけ消える。**このアプリの型には付けない**（2026-09-30 に全部外した。アクセスキーは使っておらず、人が付けた名前の「_」が統合の窓のラジオなどで消えていた。描く台の場面 `underscore-in-names` で見られる）。
  名前は `Services/AutomationNames` が型に1回で掛けて守る（`AutomationProperties.NameProperty` の決まりをボタンの仲間とメニューの項目で上書きし、先に「_」を重ねる）
- **見出しでまとめた一覧（`GroupStyle`）の束は、開いている間、見出しの中の部品を木に出さない**（束の子は行だけ。畳むと見出しごと出る）。束の窓口（`GroupItemAutomationPeer`）は WPF が作る物で差し替えられない。
  一覧の窓口の側で、開いている束の後ろに見出しの中の部品を並べる（`Controls/GroupedListBox`。見出しの押す所そのものは WPF が束の窓口に結び付けているので、渡すと束が2つ出る）
- **`ToggleButton` は「オン／オフ」しか言わない。**開閉の三角は `Controls/ExpandToggle`（名前を状態から作り、開閉の状態を `IExpandCollapseProvider` でも渡す。値を入れるのは `SetCurrentValue`——結び付けを壊さずに、結び付けた先へも届く）
- **`ItemsControl`（と継いだ `ContentItemsControl`）は、既定で Tab で止まる。**止まっても何も起きず、フォーカスの枠だけが一覧を囲む。`ContentItemsControl` は型の側で止まらないようにしてある
- **メニューの下の段は、開くまで木に無い。**開いた後は窓の外の別の窓に出る。同じ名前の項目は AutomationId で指す
- **アプリを起動せずに確かめる**（道具は `experiments/PeerProbe`）：`HwndSource`（`WS_POPUP` だけ・`WS_VISIBLE` なし・画面の外）に部品を載せ、別のスレッドから `AutomationElement.FromHandle` で木をたどる
  （同じスレッドからは自分の窓を読めない。画面のスレッドは `Dispatcher.PushFrame` で回しておく）。画面の View は `new App().InitializeComponent()` で資源だけ読めば載る（起動の処理は、`App` が「入口が自分の実行ファイルでない」と見て進めない。上の「窓を出さずに描く」）。
- **名前・型・押せるかだけなら、窓口の木を文字で書き出して前後を比べる**：`ViewShot peers <場面>`（2026-09-30）。窓口（AutomationPeer）は部品が自分で作るので、
  台に載せた部品から直にたどれる。相手の側の見方（操作できる部品だけ）とは違うので、画面の外・隠している部品には印が出る。
  素の `ItemsControl` の行は「DataItem（行の型の名前）」、`record` の行は中身（`UserTagAssignment { Top = … }`）がそのまま名前に出ていた
- **畳んだ枠の中の部品にも名前は付く。**一覧の末尾の「足す」枠のように、同じ行の型で隠しているボタンは、名前の結び付けが空の文を返すようにする
  （番号の無い行に「0 枚目の画像を表示」が付いていた）
  結ぶ値は `ExpandoObject` の作り物でよい（型で見た目を選ぶ所だけは本物が要る）。**メニューや窓を開く操作は押さない**（見えない窓からでも、ポップアップは画面に出る）
- **並びを「Tab で1回・中は矢印」にするのに `KeyboardNavigation.TabNavigation="Once"` は使わない**（2026-10-01）。Once は中を丸ごと1つの止まりにするので、
  並びの中で別に止まりたい物（対応アバターの「＋ 追加」とその入力欄・「閉じる」）まで矢印でしか届かなくなる。`Controls/ArrowGroup` は止まり先のうち1つだけを `IsTabStop` にし、
  矢印は自分で受ける（`PreviewKeyDown`）。**窓の `PreviewKeyDown` は一覧より先に来る**ので、窓で矢印に役を持たせている所（商品ページの絵送り）は `ArrowGroup.OwnsArrows` を見て譲る
- **見える分だけ作る一覧（`Recycling`）の止まり先は、部品ではなく行（項目）で覚える。**部品は流すと別の行に使い回される。作られていない行へは `VirtualizingStackPanel.BringIndexIntoViewPublic` で流して作らせる
- **フォーカスのあった行が一覧から消えると、フォーカスは窓そのもの（根）へ落ちる。**次の Tab は画面の先頭から始まる。消えた知らせ（`CollectionChanged`）を受けて、次の行へ止まり直す（`ArrowGroup`）
- **画面の通しの Tab の順は `ViewShot tabs <場面>`**（アプリの組み立てごと載る場面を、フォーカスを受けられる見えない窓に載せて一周する。`--from <ID> --keys Tab,Right,Down,Enter` で順にキーを送る。Tab・ShiftTab もキーの知らせとして送るので、並びの Tab の受け口を通る。ShiftTab の間だけこのスレッドのキーの表の Shift を押した印にする（実際のキーは押さない））。
  ViewShot の舞台はメッセージ専用の窓でフォーカスを取れないので、tabs のときだけ出さないポップアップの窓に載せる
- **キーボードのフォーカスと Tab の順も、起動せずに確かめられる**（`experiments/PeerProbe -- focus`）。見えない窓に `SetFocus` すると、このスレッドの中だけでフォーカスが移り（ほかのアプリの前面の窓は変わらない）、
  `MoveFocus(Next)` が Tab キーと同じ決まりで次へ進む。Enter は `InputManager.ProcessInput` に渡す（実際のキーは押さない）。窓には `WS_EX_NOACTIVATE` を付けない（付けるとフォーカスを受けない）

## コマンド

- `RelayCommand` の `CanExecute` は、作った時点の状態で止まることがある（ナビの帯を押しても何も起きなかった。帯の知らせが届く前に作ったコマンドだった）。
  状態で出し入れする部品は、`CanExecute` ではなく見えるかどうか（`Visibility`）で制御する
- 画面を抜けるときに保存が要る入力は、800ms の遅れで保存し（`Debounced`）、選ぶ物が変わる瞬間は古い対象へ書き切ってから替える（メモの自動保存は `MemoAutoSave` 1つ。書く先は打った時点で決め、欄の入れ替えは `Replace` で包む）
- タグの管理と属性の管理に同じ動きを足すときは、土台 `ViewModels/ManageViewModelBase` に1回だけ書く（2026-11-10・R3。前は2画面に写していて、片方だけ直すと食い違った）。
  画面ごとの違いは抽象の関数で受ける。画面が結ぶ名前が2画面で違う物（`Tops`／`Rows` など）は、土台の物を各画面が別名で出す。
  土台のコンストラクタから読み込みや組み直しを始めない（派生の本体で作る物がまだ無い）。アプリを閉じるまで覚える静的な値は、2画面で混ざらないよう各画面に置く

## XML（辞書）

- JMdict は実体参照を大量に使う。`XmlReaderSettings.MaxCharactersFromEntities` を 0（上限なし）にしないと途中で落ちる
- `ReadElementContentAsString` は終了タグの先まで進む。そのあと `Read()` を呼ぶと1つ飛ばす

## ビルド

- アプリが開いていると実行ファイルが掴まれてビルドが落ちる。確かめ用のアプリを閉じてから（`ui-check` スキルの `Stop-ChmonosApp`）

using Chmonos.App.Controls;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;

namespace ViewShot;

/// <summary>
/// カードを段に切って並べる画面（検索のほか）。段の部品（CardRowsListBox・CardRowItems）を替えたときに、
/// 検索以外の画面の並びが変わっていないことを前後で比べるために足した（2026-09-30）。
/// </summary>
internal static partial class Scenes
{
    private static IEnumerable<Scene> CardLists =>
    [
        new Scene("shops-cards", "ショップ一覧：ショップのカード2枚", async context =>
        {
            var (main, root) = await OpenLibraryAsync(context);
            main.ShowShops();
            var shops = context.Screen<ShopsViewModel>();
            await SceneContext.UntilAsync(() => shops.Rows.Sum(row => row.Cards.Count) == 2, "ショップのカードが並ぶ");
            await context.SettleAsync();
            return new Shot(root);
        }),

        // 幅 130 の狭い欄に字を入れたとき、右端の × が字に重ならず収まるか（§4 で全部の検索欄に × を付けた。2026-12-12）
        new Scene("shops-filter-typed", "ショップ一覧：絞る欄に字を入れた所（右端の ×）", async context =>
        {
            var (main, root) = await OpenLibraryAsync(context);
            main.ShowShops();
            var shops = context.Screen<ShopsViewModel>();
            await SceneContext.UntilAsync(() => shops.Rows.Sum(row => row.Cards.Count) == 2, "ショップのカードが並ぶ");
            shops.FilterText = "作り物のショップの長い名前";
            await context.SettleAsync();
            return new Shot(root);
        }),

        // ショップ画面（そのショップの商品のカード）の場面は作っていない。開くとショップのページを BOOTH へ取りに行く
        // （台は通信を止めてあるので届かないが、失敗が続いて画面が落ち着かず、同じ絵にならない）。一覧の作りは検索と同じ

        new Scene("folder-cards", "フォルダビュー：フォルダを選んだ右の欄（その直下の商品のカード）", async context =>
        {
            var (main, root) = await OpenLibraryAsync(context);
            main.ShowFolders();
            var folders = context.Screen<FolderViewModel>();

            // 畳んだフォルダの中の行は作られない。絞り込むと、当てはまる行まで開いて並ぶ
            folders.Filter = "作り物";
            await SceneContext.UntilAsync(() => folders.Rows.Any(row => row.Entry?.Item is not null), "商品のファイルの行が並ぶ");

            // 商品のファイルのすぐ上の、フォルダの行
            var file = folders.Rows.First(row => row.Entry?.Item is not null);
            folders.Selected = folders.Rows.Take(folders.Rows.IndexOf(file)).Last(row => row.IsFolderLike);
            await SceneContext.UntilAsync(() => Look.View<FolderBrowserView>(root) is { } view && Look.All<ItemCardBorder>(view).Any(), "右にカードが並ぶ");
            await context.SettleAsync();
            return new Shot(root);
        }),

        // 操作の結果の知らせは、押した所の近くへ（2026-10-04）。tag-manage-list（知らせの無い所）と見比べ、下の物が動いていないことを見る
        new Scene("tag-manage-notices", "タグの管理：名前の近く・小分類の見出しの近く・一覧の見出しの近くの知らせを出した所（tag-manage-list と見比べる）", async context =>
        {
            var root = await OpenTagManageAsync(context, cards: false);
            var screen = context.Screen<TagManageViewModel>();
            screen.NameNotice.Show("「衣装」に変更し、6 件の商品を書き換えました。");
            screen.SubNotice.Warn("「冬」を削除できませんでした。もう一度試してください。");
            screen.ListNotice.Show("「作り物」を削除し、3 件の商品から外しました。");
            await context.SettleAsync();
            return new Shot(root);
        }),

        // 小分類を足す口（探す欄と1本）：「すべて開く」が幅1280で切れていた（次の段へ送る）
        new Scene("tag-manage-sub-add-open", "タグの管理：小分類を探す・足す欄の行。「すべて開く」が切れず、入り切らなければ次の段へ送る", async context =>
        {
            var root = await OpenTagManageAsync(context, cards: false);
            await context.SettleAsync();
            return new Shot(root);
        }),

        new Scene("attribute-manage-notices", "属性の管理：名前の近く（最初から並べるの結果も）・一覧の見出しの近くの知らせを出した所（attribute-manage-list と見比べる）", async context =>
        {
            var root = await OpenAttributeManageAsync(context, cards: false);
            var screen = context.Screen<AttributeManageViewModel>();
            screen.NameNotice.Show("「かわいさ」に変更し、6 件の商品を書き換えました。");
            screen.ListNotice.Show("削除し、3 件の商品から評価を外しました。");
            await context.SettleAsync();
            return new Shot(root);
        }),

        // 長い属性名で、右上の「削除」と名前の段・「名前を変更」が重ならないか（UI/UX 改善 2026-12-11 §1-2）。狭い幅は --width で撮る
        new Scene("attribute-manage-long-name", "属性の管理：長い属性名を選んだ所。名前の段は右上の「削除」を避けて折り返す", async context =>
        {
            var root = await OpenAttributeManageAsync(context, cards: false, name: "とても長い属性の名前で右上のボタンと重ならないかを確かめる");
            return new Shot(root);
        }),

        new Scene("attribute-manage-cards", "属性の管理：属性を選び、その商品をカードで並べた所", async context =>
        {
            var root = await OpenAttributeManageAsync(context, cards: true);
            return new Shot(root);
        }),

        new Scene("attribute-manage-list", "属性の管理：属性を選び、その商品をリスト（詰まった行）で並べた所", async context =>
        {
            var root = await OpenAttributeManageAsync(context, cards: false);
            return new Shot(root);
        }),

        // 値を円グラフで見せる（open.md 164）。形の分かれ目の 0・100・半分の前後を並べる
        new Scene("attribute-manage-pie-list", "属性の管理：値をグラフ（小さな円グラフ）で出したリスト。0・25・50・75・90・100 %", async context =>
        {
            var root = await OpenAttributeManageAsync(context, cards: false, PieValue);
            context.Screen<AttributeManageViewModel>().ValuesAsPie = true;
            await context.SettleAsync();
            return new Shot(root);
        }),

        // 縦横と数値／グラフは見出しの「…」の中（ユーザ判断 2026-12-11・§8）。メニューは画面に出さず、項目の印と押せるかだけ確かめる
        new Scene("attribute-manage-pie-cards", "属性の管理：値をグラフで出したカード。見出しの「…」の中の縦横は押せず、グラフに印", async context =>
        {
            var root = await OpenAttributeManageAsync(context, cards: true, PieValue);
            context.Screen<AttributeManageViewModel>().ValuesAsPie = true;
            await context.SettleAsync();

            var button = Look.All<System.Windows.Controls.Button>(root)
                .First(entry => System.Windows.Automation.AutomationProperties.GetAutomationId(entry) == "AttributeItemsMenu");
            var menu = button.ContextMenu ?? throw new InvalidOperationException("「…」にメニューがありません。");
            menu.DataContext = button.DataContext;
            await context.SettleAsync();
            var items = menu.Items.OfType<System.Windows.Controls.MenuItem>().ToList();
            var expected = new[] { ("縦に並べる", false, false), ("横に並べる", false, true), ("値を数値で表示", true, false), ("値をグラフで表示", true, true) };
            if (!items.Select(entry => ((string)entry.Header, entry.IsEnabled, entry.IsChecked)).SequenceEqual(expected))
            {
                throw new InvalidOperationException("「…」の項目の並び・押せるか・印が違います：" + string.Join("／", items.Select(entry => $"{entry.Header} {entry.IsEnabled} {entry.IsChecked}")));
            }

            return new Shot(root);
        }),

        new Scene("tag-manage-cards", "タグの管理：大分類を選び、小分類をすべて開いて、中の商品をカードで並べた所", async context =>
        {
            var root = await OpenTagManageAsync(context, cards: true);
            return new Shot(root);
        }),

        new Scene("tag-manage-list", "タグの管理：大分類を選び、小分類をすべて開いて、中の商品をリスト（詰まった行）で並べた所", async context =>
        {
            var root = await OpenTagManageAsync(context, cards: false);
            return new Shot(root);
        }),

        // 左の欄は検索と追加を1本にした形（2026-10-02）。右に「追加」ボタン。同じ名前なら一覧で強調し、「追加」を押すと欄の下に「既にあります」（2026-10-03）
        new Scene("tag-manage-typed-new", "タグの管理：左の欄に、まだ無い名前（既存の名前の一部）を打った所。欄の右に「追加」", async context =>
        {
            var root = await OpenTagManageAsync(context, cards: false);
            context.Screen<TagManageViewModel>().FilterText = "衣";
            await context.SettleAsync();
            return new Shot(root);
        }),

        // 並べ替えのつかみ（六点）は「手動順」のときだけ出す（2026-10-02）。名前順の絵（tag-manage-typed-new など）と見比べる
        new Scene("tag-manage-manual", "タグの管理：表示順を「手動順」にした所。左の一覧の行に並べ替えのつかみが出る", async context =>
        {
            var root = await OpenTagManageAsync(context, cards: false);
            context.Screen<TagManageViewModel>().Sort = TagSortMode.Manual;
            await context.SettleAsync();
            return new Shot(root);
        }),

        new Scene("tag-manage-typed-existing","タグの管理：左の欄に、今ある大分類の名前を打って「追加」を押した所。欄の下に「既にあります」・一覧で強調", async context =>
        {
            var root = await OpenTagManageAsync(context, cards: false);
            context.Screen<TagManageViewModel>().FilterText = "衣装";
            context.Screen<TagManageViewModel>().AddTopCommand.Execute(null);
            await context.SettleAsync();
            return new Shot(root);
        }),

        // 小分類を足す欄はふつうの欄と「追加」（候補なし。メモ25 C）。同じ名前なら欄の下に「既にあります」
        new Scene("tag-manage-sub-existing", "タグの管理：小分類を探す・足す欄に今ある小分類の名前を打ち「追加」を押した所。欄の下に「既にあります」", async context =>
        {
            var root = await OpenTagManageAsync(context, cards: false);
            var screen = context.Screen<TagManageViewModel>();
            screen.ItemFilter = "冬";
            screen.AddSubCommand.Execute(null);
            await context.SettleAsync();
            return new Shot(root);
        }),

        // 小分類の名前で当たった大分類は、名前の下に「小分類「冬」」が出る。開いた右の小分類は、当たった物が強調される（メモ21-②）
        new Scene("tag-manage-match-reason", "タグの管理：左の欄に小分類の名前を打った所。当たった大分類の名前の下に理由・開いた右の小分類が強調", async context =>
        {
            var root = await OpenTagManageAsync(context, cards: false);
            context.Screen<TagManageViewModel>().FilterText = "冬";
            await context.SettleAsync();
            return new Shot(root);
        }),

        new Scene("attribute-manage-typed-new", "属性の管理：左の欄に、まだ無い名前を打った所。欄の右に「追加」", async context =>
        {
            var root = await OpenAttributeManageAsync(context, cards: false);
            context.Screen<AttributeManageViewModel>().FilterText = "かわい";
            await context.SettleAsync();
            return new Shot(root);
        }),

        new Scene("attribute-manage-typed-existing", "属性の管理：左の欄に、今ある属性の名前を打って「追加」を押した所。欄の下に「既にあります」・一覧で強調", async context =>
        {
            var root = await OpenAttributeManageAsync(context, cards: false);
            context.Screen<AttributeManageViewModel>().FilterText = "かわいさ";
            context.Screen<AttributeManageViewModel>().AddCommand.Execute(null);
            await context.SettleAsync();
            return new Shot(root);
        }),

        // メモ57：商品の名前に当たる語。名前に当たらない属性が、評価した商品の数で残り、何で当たったかが出る
        new Scene("attribute-manage-search-items", "属性の管理：左の欄に商品の名前の語（「衣装」）を打った所。当たった属性の下に「商品 n 件」が出る", async context =>
        {
            var root = await OpenAttributeManageAsync(context, cards: false);
            context.Screen<AttributeManageViewModel>().FilterText = "衣装";
            await context.SettleAsync();
            return new Shot(root);
        }),
    ];

    private static async Task<(MainViewModel Main, System.Windows.FrameworkElement Root)> OpenLibraryAsync(SceneContext context)
    {
        await SeedLibraryAsync(context, count: 8);
        var main = await context.StartAsync();
        var root = context.MainWindow();
        await context.PresentAsync(root);
        await SceneContext.UntilAsync(() => main.Search.TotalCount == 8, "商品を読み終える");
        return (main, root);
    }

    /// <summary>8件のうち6件に属性「かわいさ」を付け（段が2つになる数）、属性の管理でその属性を選ぶ。</summary>
    private static int PieValue(int index) => index switch { 0 => 0, 1 => 100, 2 => 25, 3 => 50, 4 => 75, _ => 90 };

    private static async Task<System.Windows.FrameworkElement> OpenAttributeManageAsync(SceneContext context, bool cards, Func<int, int>? valueAt = null, string name = "かわいさ")
    {
        await SeedLibraryAsync(context, count: 8, change: (index, record) => index >= 6 ? record : record with
        {
            Local = record.Local with { Attributes = new Dictionary<string, int> { [name] = valueAt?.Invoke(index) ?? 40 + (index * 10) } },
        });
        await context.Seed.Attributes.SaveAsync(new AttributeMaster { Attributes = [new AttributeDefinition { Name = name }] });
        var main = await context.StartAsync();
        var root = context.MainWindow();
        await context.PresentAsync(root);
        await SceneContext.UntilAsync(() => main.Search.TotalCount == 8, "商品を読み終える");

        main.ShowAttributeManage();
        var screen = context.Screen<AttributeManageViewModel>();
        await SceneContext.UntilAsync(() => screen.Rows.Count > 0, "属性の一覧が並ぶ");
        screen.Selected = screen.Rows.First(row => row.Name == name);
        (cards ? screen.ShowCardsCommand : screen.ShowListCommand).Execute(null);

        // 商品の欄は畳んで始まる（三角を押したのと同じ）
        screen.IsItemsExpanded = true;
        await SceneContext.UntilAsync(() => screen.Lines.OfType<ManageItemLine>().Sum(line => line.Items.Count) == 6, "その属性の商品が並ぶ");
        await context.SettleAsync();
        return root;
    }

    /// <summary>8件のうち6件にタグ「衣装／冬」を付け（段が2つになる数）、タグの管理でその大分類を選んで小分類を開く。</summary>
    private static async Task<System.Windows.FrameworkElement> OpenTagManageAsync(SceneContext context, bool cards)
    {
        await SeedLibraryAsync(context, count: 8, change: (index, record) => index >= 6 ? record : record with
        {
            Local = record.Local with { UserTags = [new UserTagAssignment { Top = "衣装", Subs = ["冬"] }] },
        });
        await context.Seed.UserTags.SaveAsync(new UserTagMaster { Tops = [new UserTagTop { Name = "衣装", Subs = [new UserTagSub { Name = "冬" }] }] });
        var main = await context.StartAsync();
        var root = context.MainWindow();
        await context.PresentAsync(root);
        await SceneContext.UntilAsync(() => main.Search.TotalCount == 8, "商品を読み終える");

        main.ShowTagManage();
        var screen = context.Screen<TagManageViewModel>();
        await SceneContext.UntilAsync(() => screen.Tops.Count > 0, "大分類の一覧が並ぶ");
        screen.Selected = screen.Tops.First(row => row.Name == "衣装");
        (cards ? screen.ShowCardsCommand : screen.ShowListCommand).Execute(null);
        await SceneContext.UntilAsync(() => screen.HasSubs, "小分類が並ぶ");
        screen.ToggleAllCommand.Execute(null);
        await SceneContext.UntilAsync(() => screen.Lines.OfType<ManageItemLine>().Sum(line => line.Items.Count) == 6, "小分類の中の商品が並ぶ");
        await context.SettleAsync();
        return root;
    }
}

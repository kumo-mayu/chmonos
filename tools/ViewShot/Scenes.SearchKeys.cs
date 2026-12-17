using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Chmonos.App.Views;

namespace ViewShot;

/// <summary>
/// 検索のキーと右クリックの見た目：絞り込みのつまみに止まった印（丸い枠）と、商品のカードの右クリックのメニューの並びと区切り。
/// メニューはポップアップで台では描けないので、項目をメニューから外して、同じ型の下の段の入れ物に並べる（表示順のメニューの場面と同じ）。
/// 項目の名前・区切り・押せない項目のグレーは画面と同じ束縛のまま（押す先の命令だけはメニューの宛先から引けないので結ばれない）
/// </summary>
internal static partial class Scenes
{
    private static IEnumerable<Scene> SearchKeyScenes =>
    [
        new Scene("search-toggle-focus", "検索：絞り込みのつまみ（絞り込みと結果の境）にキーボードで止まった印", async context =>
        {
            await SeedLibraryAsync(context, count: 3);
            await context.StartAsync();
            var root = context.MainWindow();
            await context.PresentAsync(root);

            var toggle = Look.All<Button>(root).First(button => AutomationProperties.GetAutomationId(button) == "SearchToggleFilterPanel");
            FocusPreview.Show(toggle, "PanelToggleFocusVisual", toggle);
            await context.SettleAsync();
            return new Shot(root)
            {
                Focus = () => toggle.Parent as FrameworkElement,
                FocusMargin = 40,
            };
        }),

        // 「条件をクリア」は、上の段と0件の文の頭の両方とも小さいボタン（点検 R8。リンクの青い字にしない）
        new Scene("search-no-match-clear", "検索：当てはまる商品が0件のとき（上の段と0件の文の頭の「条件をクリア」）", async context =>
        {
            await SeedLibraryAsync(context, count: 3);
            var main = await context.StartAsync();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => main.Search.TotalCount == 3, "商品を読み終える");
            main.Search.QueryText = "当てはまらない言葉";
            await SceneContext.UntilAsync(() => main.Search.ShowsEmptyClear, "0件の文が出る");
            await context.SettleAsync();
            return new Shot(root);
        }),

        new Scene("card-menu", "商品のカードの右クリックのメニュー：検索のカード（左：ふだん。更新通知の群は出ない／右：選んでいる最中で未読の更新あり。商品ページを開くが一番上）", async context =>
        {
            await SeedLibraryAsync(context, count: 2);
            var main = await context.StartAsync();
            await SceneContext.UntilAsync(() => main.Search.TotalCount == 2, "商品を読み終える");
            var plain = main.Search.ListItems[0];
            var updated = main.Search.ListItems[1];
            updated.ShowUpdateCommand = new Chmonos.App.ViewModels.RelayCommand(() => { });
            updated.MarkUpdateReadCommand = new Chmonos.App.ViewModels.RelayCommand(() => { });
            updated.HasUpdate = true;
            updated.IsSelectionMode = true;

            // 項目は1つのメニューの子なので、別に組んだ資源のメニューから外して下の段の入れ物へ移す。出し分けは開いたときと同じ道で
            static MenuItem Menu(object card)
            {
                var original = (ContextMenu)new ItemCardResources()["CardMenu"];
                var items = original.Items.Cast<object>().ToList();
                original.Items.Clear();
                var menu = new MenuItem { Header = "右クリック", DataContext = card };
                foreach (var item in items)
                {
                    menu.Items.Add(item);
                }

                ItemCardResources.ApplyCardMenuVisibility(menu, card, hostCanSelect: true);
                return menu;
            }

            var host = new StackPanel { Orientation = Orientation.Horizontal };
            host.Children.Add(Column("ふだん", Detach(Menu(plain))));
            host.Children.Add(Column("選んでいる最中・更新あり", Detach(Menu(updated))));
            var shot = SceneContext.OnSurface(host, 20);
            await context.PresentAsync(shot);
            await context.SettleAsync();
            return new Shot(shot);
        })
        {
            Width = null,
            Height = null,
        },
    ];
}

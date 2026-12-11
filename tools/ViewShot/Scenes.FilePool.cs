using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace ViewShot;

/// <summary>
/// 選んだ商品の間でファイルを割り振るサブ画面（plan 30）。窓は出さずに中身を載せる（サブ画面の窓は既定で 940×640）。
/// 商品・ファイルの名前は作り物（実際のダウンロードの名前は写さない）。
/// </summary>
internal static partial class Scenes
{
    private const string PoolSetId = "9900881";
    private const string PoolPartAId = "9900882";
    private const string PoolPartBId = "9900883";

    private static IEnumerable<Scene> FilePoolScenes =>
    [
        FilePoolScene(
            "file-pool",
            "ファイルの割り振り：付ける先に単品B（何も付いていない）を選び、右の上の段は空の1行。下の段は「2 以下」で組を1つ広げて2つにチェック（中の unitypackage の見出し・1つだけの組は見出し無し）",
            (pool, _) =>
            {
                pool.SelectItem(pool.Items.Single(row => row.Id == PoolPartBId));
                pool.Threshold = 2;
                var group = pool.Groups.Single(group => group.Name == "SampleShop");
                group.IsExpanded = true;
                group.Files[0].IsChecked = true;
                group.Files[1].IsChecked = true;
                return Task.CompletedTask;
            }),

        FilePoolScene(
            "file-pool-set-selected",
            "ファイルの割り振り：セットを付ける先に選び、右の上の段に付いている6個と「外す」。下の段は「2 以上」で絞り、セットに付いていない物は無い・消えた商品の1行",
            async (pool, context) =>
            {
                pool.SelectItem(pool.Items.Single(row => row.Id == PoolSetId));
                pool.Filter = HolderCountFilter.AtLeast;
                pool.Threshold = 2;
                await context.Seed.Items.DeleteAsync("9900884");
                await pool.ReloadAsync();
            }),

        FilePoolScene(
            "file-pool-nothing-shown",
            "ファイルの割り振り：付ける先は上着（上の段に1個）。下の段は絞りで何も出ない（「3 のみ」）",
            (pool, _) =>
            {
                pool.SelectItem(pool.Items.Single(row => row.Id == PoolPartAId));
                pool.Filter = HolderCountFilter.Exactly;
                pool.Threshold = 3;
                return Task.CompletedTask;
            }),

        FilePoolScene(
            "file-pool-filtered",
            "ファイルの割り振り：左を「上着」、右を「sampleshop」で探した姿（右は「4 以下」と重なる・付ける先は隠れても残る）",
            (pool, _) =>
            {
                pool.SelectItem(pool.Items.Single(row => row.Id == PoolPartBId));
                pool.ItemFilterText = "上着";
                pool.Threshold = 4;
                pool.FileFilterText = "sampleshop";
                pool.Groups.Single(group => group.Name == "SampleShop").IsExpanded = true;
                return Task.CompletedTask;
            }),

        FilePoolScene(
            "file-pool-filtered-none",
            "ファイルの割り振り：左右とも探す文字に何も当たらない",
            (pool, _) =>
            {
                pool.ItemFilterText = "当たらない名前";
                pool.FileFilterText = "当たらない名前";
                return Task.CompletedTask;
            }),

        FilePoolScene(
            "file-pool-wide-left",
            "ファイルの割り振り：境目をドラッグして左を広げた比率（3:2）で開き直した姿",
            (pool, _) =>
            {
                FilePoolWindow.LastColumns = (new System.Windows.GridLength(3, System.Windows.GridUnitType.Star),
                    new System.Windows.GridLength(2, System.Windows.GridUnitType.Star));
                pool.SelectItem(pool.Items.Single(row => row.Id == PoolSetId));
                return Task.CompletedTask;
            }),

        FilePoolDragged("file-pool-drag-left-min", "ファイルの割り振り：境目を左いっぱいへドラッグした姿（左の最小）", -2000),
        FilePoolDragged("file-pool-drag-right-min", "ファイルの割り振り：境目を右いっぱいへドラッグした姿（右の最小）", 2000),

        FilePoolAfterChanges,
        FilePoolMany,
    ];

    /// <summary>
    /// 境目をドラッグした後の姿。境目（GridSplitter）にドラッグの始まり・動き・終わりの知らせを直に送る（台では実際のマウスを使わない）。
    /// 動いた後も両列が＊のままで、最小の幅で止まることを撮る前に確かめる
    /// </summary>
    private static Scene FilePoolDragged(string name, string title, double delta) => FilePoolScene(
        name,
        title,
        arrange: (pool, _) =>
        {
            pool.SelectItem(pool.Items.Single(row => row.Id == PoolSetId));
            return Task.CompletedTask;
        },
        afterPresent: async (pool, context, root) =>
        {
            var splitter = Look.All<Chmonos.App.Controls.PaneSplitter>(root).Single();
            var grid = (System.Windows.Controls.Grid)splitter.Parent;
            var before = grid.ColumnDefinitions[0].ActualWidth;
            splitter.RaiseEvent(new System.Windows.Controls.Primitives.DragStartedEventArgs(0, 0)
            {
                RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragStartedEvent,
            });
            splitter.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(delta, 0)
            {
                RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent,
            });
            splitter.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(delta, 0, false)
            {
                RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragCompletedEvent,
            });
            await context.SettleAsync();

            var left = grid.ColumnDefinitions[0];
            var right = grid.ColumnDefinitions[2];
            if (left.ActualWidth == before || !left.Width.IsStar || !right.Width.IsStar
                || left.ActualWidth < left.MinWidth - 0.5 || right.ActualWidth < right.MinWidth - 0.5)
            {
                throw new InvalidOperationException(
                    $"境目が動いていないか、最小を割りました（左 {before:0}→{left.ActualWidth:0}・{left.Width}、右 {right.ActualWidth:0}・{right.Width}）。");
            }

            Console.WriteLine($"MEASURE left={left.ActualWidth:0} right={right.ActualWidth:0}");
        });

    /// <summary>
    /// 選んだ商品が多いとき（40件・絵のある物と無い物が交互）。左の一覧が仮想化されていて、見えない商品の行を作らない（絵を読まない）ことを、撮る前に確かめる
    /// </summary>
    private static Scene FilePoolMany => new(
        "file-pool-many",
        "ファイルの割り振り：選んだ商品40件（絵のある商品と頭文字の商品）。左は見えている行だけを作る",
        async context =>
        {
            var ids = new List<string>();
            for (var i = 0; i < 40; i++)
            {
                var id = (9900900 + i).ToString(System.Globalization.CultureInfo.InvariantCulture);
                ids.Add(id);
                await context.Fake.ItemAsync(id, $"作り物の衣装{i + 1:00}", images: i % 2 == 0 ? 1 : 0);
            }

            var main = await context.StartAsync();
            var pool = new FilePoolViewModel(context.Services, main, ids);
            await pool.ReloadAsync();
            var root = SceneContext.Unwrap(new FilePoolWindow(pool));
            await context.PresentAsync(root);
            await context.SettleAsync();

            var made = Look.All<Chmonos.App.Controls.PressableBorder>(root).Count();
            if (made == 0 || made >= ids.Count)
            {
                throw new InvalidOperationException($"左の一覧が仮想化されていません（作った行 {made}・商品 {ids.Count}）。");
            }

            return new Shot(root);
        })
    {
        Width = 924,
        Height = 600,
    };

    /// <summary>
    /// 窓を載せた後に付ける・外す・ほかの道の書き込みで読み直す（ほかの場面は載せる前に並べ終えるので、表示した後の組み直しを通らない）。
    /// 選ぶ欄が空にならないこと・行と「外す」の結び付けが空でないことを、撮る前に確かめる（外れていたら場面ごと失敗にする）
    /// </summary>
    private static Scene FilePoolAfterChanges => FilePoolScene(
        "file-pool-after-changes",
        "ファイルの割り振り：表示した後に、付ける→外す→ほかの道で書き込み（読み直し）を通した姿（結果の1行・選ぶ欄・結び付けを確かめる）",
        arrange: null,
        afterPresent: async (pool, context, root) =>
        {
            pool.SelectItem(pool.Items.Single(row => row.Id == PoolPartBId));
            pool.Groups.SelectMany(group => group.Files).First(file => file.CanCheck).IsChecked = true;
            await pool.AttachAsync();
            await pool.DetachAsync(pool.Items.Single(row => row.Id == PoolPartAId).Files.FirstOrDefault());
            await context.Seed.Items.ChangeLocalAsync(
                PoolPartAId, local => local with { Memo = "読み直しを起こすための作り物のメモ" }, [LocalField.Memo]);
            await context.SettleAsync();

            var combos = Look.All<System.Windows.Controls.ComboBox>(root).ToList();
            if (combos.Count < 2 || combos.Any(combo => combo.SelectedItem is null))
            {
                throw new InvalidOperationException("付いている商品の数の欄か比べ方の欄が空になりました。");
            }

            pool.SelectItem(pool.Items.Single(row => row.Id == PoolSetId));
            await context.SettleAsync();
            var detach = Look.All<System.Windows.Controls.Button>(root).Where(button => (string?)button.Content == "外す").ToList();
            if (detach.Count == 0 || detach.Any(button => button.Command is null))
            {
                throw new InvalidOperationException("「外す」のボタンに命令が結び付いていません。");
            }

            var rows = Look.All<Chmonos.App.Controls.PressableBorder>(root).ToList();
            if (rows.Count == 0 || rows.Any(row => row.Command is null))
            {
                throw new InvalidOperationException("左の商品の行に命令が結び付いていません。");
            }

            var opens = Look.All<System.Windows.Controls.Button>(root)
                .Where(button => System.Windows.Automation.AutomationProperties.GetAutomationId(button) == "FilePoolOpenItemPage").ToList();
            if (opens.Count == 0 || opens.Any(button => button.Command is null))
            {
                throw new InvalidOperationException("左の行の開くアイコンに命令が結び付いていません。");
            }
        });

    private static Scene FilePoolScene(
        string name,
        string title,
        Func<FilePoolViewModel, SceneContext, Task>? arrange,
        Func<FilePoolViewModel, SceneContext, System.Windows.FrameworkElement, Task>? afterPresent = null)
        => new(name, title, async context =>
        {
            static LocalFileRecord File(string name, params string[] contents) => new()
            {
                Hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name))),
                Paths = [$@"D:\作り物\{name}"],
                SizeBytes = 1_234_567 * (name.Length % 7 + 1),
                Contents = contents,
            };

            var top = File("SampleShop_Top.zip", "SampleShop_Top.unitypackage");
            var skirt = File("SampleShop_Skirt.zip", "Skirt/SampleShop_Skirt.unitypackage", "Skirt/SampleShop_Skirt_Quest.unitypackage");
            var socks = File("SampleShop_Socks_v1.2.zip", "SampleShop_Socks.unitypackage");
            var hair = File("作り物の髪飾り_v1.2.zip", "作り物の髪飾り.unitypackage");
            var boots = File("【作り物】ブーツ.zip", "Boots.unitypackage");
            var manual = File("説明書.pdf");

            await context.Fake.ItemAsync(PoolSetId, "作り物の衣装フルセット", item => item with
            {
                Local = item.Local with { LocalFiles = [top, skirt, socks, hair, boots, manual] },
            });
            await context.Fake.ItemAsync(PoolPartAId, "作り物の上着", item => item with { Local = item.Local with { LocalFiles = [top] } });
            await context.Fake.ItemAsync(PoolPartBId, "作り物のスカート（単品）とても長い名前の商品は端で省く", images: 0);
            await context.Fake.ItemAsync("9900884", "作り物の靴下", item => item with { Local = item.Local with { LocalFiles = [socks] } });

            var main = await context.StartAsync();
            var pool = new FilePoolViewModel(context.Services, main, [PoolSetId, PoolPartAId, PoolPartBId, "9900884"]);
            await pool.ReloadAsync();
            if (arrange is not null)
            {
                await arrange(pool, context);
            }

            var root = SceneContext.Unwrap(new FilePoolWindow(pool));
            await context.PresentAsync(root);
            await context.SettleAsync();
            if (afterPresent is not null)
            {
                await afterPresent(pool, context, root);
            }

            return new Shot(root);
        })
        {
            // 窓の既定の大きさから、枠と題の帯の分を引いた中身の大きさ
            Width = 924,
            Height = 600,
        };
}

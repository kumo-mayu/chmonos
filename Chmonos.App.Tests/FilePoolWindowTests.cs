using System.IO;
using System.Windows;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Commands;
using Chmonos.Core.Images;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Chmonos.App.Tests;

/// <summary>
/// 選んだ商品の間でファイルを割り振るサブ画面（plan 30）。窓は作らず、ViewModel と主の窓のつながりを見る（窓は ViewShot で撮る）。
/// 商品・ファイルの名前と番号は作り物。
/// </summary>
public class FilePoolWindowTests
{
    private const string SetId = "9900801";
    private const string PartAId = "9900802";
    private const string PartBId = "9900803";

    private static readonly LocalFileRecord Top = Make.File(@"D:\files\SampleShop_Top.zip") with
    {
        Contents = ["SampleShop_Top.unitypackage", "readme.txt"],
    };

    private static readonly LocalFileRecord Skirt = Make.File(@"D:\files\SampleShop_Skirt.zip") with
    {
        Contents = ["Skirt/SampleShop_Skirt.unitypackage"],
    };

    private static readonly LocalFileRecord Other = Make.File(@"D:\files\Other.zip");

    /// <summary>セット（3つ持つ）・単品A（上着だけをセットと共有）・単品B（何も無い）。</summary>
    private static async Task<MainViewModel> StartWithSetAsync(TestApp app)
    {
        await app.AddItemAsync(Make.Item(SetId, "作り物のセット").WithFiles(Top, Skirt, Other));
        await app.AddItemAsync(Make.Item(PartAId, "作り物の上着").WithFiles(Top));
        await app.AddItemAsync(Make.Item(PartBId, "作り物のスカート").WithFiles());
        return await app.StartAsync();
    }

    private static async Task<FilePoolViewModel> OpenAsync(TestApp app, MainViewModel main, params string[] ids)
    {
        main.ShowFilePool(ids.Length > 0 ? ids : [SetId, PartAId, PartBId]);
        await app.SettleAsync();
        return main.FilePool!;
    }

    private static IEnumerable<FilePoolFileRow> Shown(FilePoolViewModel pool) => pool.Groups.SelectMany(group => group.Files);

    private static FilePoolItemRow Row(FilePoolViewModel pool, string id) => pool.Items.Single(row => row.Id == id);

    private static async Task<LocalBlock> LocalOfAsync(TestApp app, string id) => (await app.Store.Items.LoadAsync(id))!.Local;

    // ---- 入口 ----

    [Fact]
    public Task 検索で2件以上選ぶと帯から開け_1件では押せない() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var cards = main.Search.ListItems.ToList();

        cards[0].IsSelected = true;
        Assert.False(main.Search.CanOpenFilePool);

        cards[1].IsSelected = true;
        Assert.True(main.Search.CanOpenFilePool);
        main.Search.OpenFilePoolCommand.Execute(null);
        await app.SettleAsync();

        var window = Assert.Single(app.SubWindows);
        Assert.Equal(
            new[] { cards[0].Item.Id, cards[1].Item.Id }.Order(),
            window.Model.Items.Select(row => row.Id).Order());

        // 選択は外さない（割り振りながら一覧も使う）
        Assert.True(main.Search.HasSelection);
    });

    // ---- 溜まり・重複回数・絞り ----

    [Fact]
    public Task 溜まりは選んだ商品の中で重複回数を数え_既定は1以下を表示する() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);

        Assert.Equal("選んだ商品（3）", pool.ItemsHeading);
        Assert.Equal(["ファイル 3 個", "ファイル 1 個", "ファイルなし"], pool.Items.Select(row => row.FileCountText));
        Assert.Equal(1, pool.Threshold);
        Assert.Equal(HolderCountFilter.AtMost, pool.Filter);
        Assert.Equal([0, 1, 2, 3], pool.ThresholdChoices);

        // 上着はセットと単品Aの2件に付いているので、1以下では隠れる
        Assert.Equal(["Other.zip", "SampleShop_Skirt.zip"], Shown(pool).Select(file => file.FileName));
        Assert.Equal("3 個のうち 2 個を表示", pool.PoolCountText);
        Assert.All(Shown(pool), file => Assert.Equal("1 件に付いています", file.HolderText));

        pool.Filter = HolderCountFilter.AtLeast;
        pool.Threshold = 2;
        var top = Assert.Single(Shown(pool));
        Assert.Equal("SampleShop_Top.zip", top.FileName);
        Assert.Equal("2 件に付いています", top.HolderText);
        Assert.Equal("作り物のセット\n作り物の上着", top.HoldersTip);

        pool.Filter = HolderCountFilter.Exactly;
        pool.Threshold = 3;
        Assert.Empty(pool.Groups);
        Assert.Equal("条件に合うファイルはありません。付いている商品の数を変えてください。", pool.EmptyText);
    });

    [Fact]
    public Task 名前の頭が同じファイルは組にして畳み_見出しに中のunitypackageを添える() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        pool.Threshold = 3;

        Assert.Equal(["Other", "SampleShop"], pool.Groups.Select(group => group.Name));
        var single = pool.Groups[0];
        Assert.True(single.IsSingle);

        var group = pool.Groups[1];
        Assert.False(group.IsSingle);
        Assert.False(group.IsExpanded);
        Assert.Equal("SampleShop（2）", group.HeaderText);
        Assert.Equal("unitypackage：SampleShop_Skirt、SampleShop_Top", group.PackagesText);

        // 組のチェックで中を全部選び、1つ外すと中間になる
        group.IsChecked = true;
        Assert.All(group.Files, file => Assert.True(file.IsChecked));
        group.Files[0].IsChecked = false;
        Assert.Null(group.IsChecked);

        // 開いた組とチェックは、絞りを変えて組み直しても残る
        group.IsExpanded = true;
        pool.Threshold = 2;
        pool.Threshold = 3;
        Assert.True(pool.Groups[1].IsExpanded);
        Assert.Equal([false, true], pool.Groups[1].Files.Select(file => file.IsChecked));
    });

    [Fact]
    public Task 組のチェックと選択の解除は_行の数だけ知らせず1回で済み_数は絞りや組み直しの後も合う() => TestApp.Run(async app =>
    {
        const int Count = 40;
        var files = Enumerable.Range(1, Count).Select(i => Make.File($@"D:\files\SampleShop_Part{i:D5}.zip")).ToArray();
        await app.AddItemAsync(Make.Item(SetId, "作り物のセット").WithFiles(files));
        await app.AddItemAsync(Make.Item(PartBId, "作り物の空").WithFiles());
        var main = await app.StartAsync();
        var pool = await OpenAsync(app, main, SetId, PartBId);
        pool.SelectItem(Row(pool, PartBId));
        await app.SettleAsync();

        var group = Assert.Single(pool.Groups);
        var poolNotices = new Dictionary<string, int>();
        pool.PropertyChanged += (_, args) => poolNotices[args.PropertyName!] = poolNotices.GetValueOrDefault(args.PropertyName!) + 1;
        var groupNotices = 0;
        group.PropertyChanged += (_, args) => groupNotices += args.PropertyName == nameof(FilePoolGroupRow.IsChecked) ? 1 : 0;

        group.IsChecked = true;
        Assert.Equal(Count, pool.CheckedCount);
        Assert.Equal($"{Count} 個を付ける", pool.AttachText);
        Assert.True(pool.CanAttach);
        Assert.True(group.IsChecked);
        Assert.Equal(1, poolNotices["CheckedCount"]);
        Assert.Equal(1, poolNotices["AttachText"]);
        Assert.Equal(1, poolNotices["AttachHint"]);
        Assert.Equal(1, poolNotices["CanAttach"]);
        Assert.Equal(1, groupNotices);

        // 1つずつ外すと、数も組の印も今までどおり行ごとに変わる
        group.Files[0].IsChecked = false;
        Assert.Equal(Count - 1, pool.CheckedCount);
        Assert.Null(group.IsChecked);

        // 絞りで隠れて組み直しても、隠れた行の分は数に入らず、戻せば数が合う
        pool.FileFilterText = "Part00002";
        Assert.Equal(1, pool.CheckedCount);
        pool.FileFilterText = string.Empty;
        Assert.Equal(Count - 1, pool.CheckedCount);
        Assert.Null(pool.Groups[0].IsChecked);

        poolNotices.Clear();
        pool.ClearChecksCommand.Execute(null);
        Assert.Equal(0, pool.CheckedCount);
        Assert.Equal("付ける", pool.AttachText);
        Assert.False(pool.CanAttach);
        Assert.False(pool.Groups[0].IsChecked);
        Assert.Equal(1, poolNotices["CheckedCount"]);
        Assert.Equal(1, poolNotices["AttachHint"]);
    });

    [Fact]
    public Task 中のunitypackageが4つ以上なら3つまで書き残りは数で言う()
    {
        Assert.Equal("unitypackage：A、B、C ほか 2 個", FilePoolGroupRow.PackagesTextOf(["A", "B", "C", "D", "E"]));
        Assert.Equal(string.Empty, FilePoolGroupRow.PackagesTextOf([]));
        return Task.CompletedTask;
    }

    // ---- 右の上下2段 ----

    /// <summary>
    /// 右は付ける先について上下2段（ユーザ判断 2026-12-11）：上は付いているファイル（外す）、下はまだ付いていないファイル（付ける）。
    /// 上の段には数の絞りと探す欄を効かせない（既定の「1 以下」が効くと、2つの商品に付いた上着を外せなくなる）
    /// </summary>
    [Fact]
    public Task 右の上の段は付ける先に付いているファイル_下の段はまだ付いていないファイルを出す() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);

        // 付ける先を選ぶ前：上は案内の1行、下は溜まりの全部
        Assert.Empty(pool.HeldFiles);
        Assert.Equal("付いているファイル", pool.HeldHeading);
        Assert.Equal("左の一覧で商品を選ぶと、付いているファイルをここに表示します。", pool.HeldEmptyText);
        Assert.Equal("選んだ商品のファイル", pool.PoolHeading);
        pool.Threshold = 3;
        Assert.Equal(["Other.zip", "SampleShop_Skirt.zip", "SampleShop_Top.zip"], Shown(pool).Select(file => file.FileName).Order());

        // 上着：上に上着の zip、下はそれ以外
        pool.SelectItem(Row(pool, PartAId));
        Assert.Equal(["SampleShop_Top.zip"], pool.HeldFiles.Select(file => file.FileName));
        Assert.Equal(PartAId, Assert.Single(pool.HeldFiles).ItemId);
        Assert.Equal("この商品に付いているファイル（1）", pool.HeldHeading);
        Assert.Equal(string.Empty, pool.HeldEmptyText);
        Assert.Equal("まだ付いていないファイル", pool.PoolHeading);
        Assert.Equal(["Other.zip", "SampleShop_Skirt.zip"], Shown(pool).Select(file => file.FileName).Order());
        Assert.Equal("2 個", pool.PoolCountText);

        // 2つの商品に付いた物も、既定の「1 以下」・探す欄で上から消えない
        pool.Threshold = 1;
        pool.FileFilterText = "other";
        Assert.Equal(["SampleShop_Top.zip"], pool.HeldFiles.Select(file => file.FileName));
        pool.FileFilterText = string.Empty;

        // 何も付いていない商品：上は空の1行、下は全部
        pool.Threshold = 3;
        pool.SelectItem(Row(pool, PartBId));
        Assert.Empty(pool.HeldFiles);
        Assert.Equal("この商品に付いているファイルはありません。", pool.HeldEmptyText);
        Assert.Equal(3, Shown(pool).Count());

        // 全部が付いているセット：下は空の1行
        pool.SelectItem(Row(pool, SetId));
        Assert.Equal(3, pool.HeldFiles.Count);
        Assert.Empty(Shown(pool));
        Assert.Equal("ほかの商品のファイルは、すべてこの商品に付いています。", pool.EmptyText);

        // 読み直しても上の段は付ける先のまま
        await pool.ReloadAsync();
        Assert.Equal(3, pool.HeldFiles.Count);
    });

    /// <summary>
    /// 上の段の「外す」は付ける先の記録だけに外した印を付ける。同じファイルを持つほかの商品（左で前に選んでいた商品も）はそのまま。
    /// 外した物は下の段へ移り、前に付ける先を替える前に入れたチェックは戻さない（入ったままだと、続けて押すと同じ商品へ付け直してしまう）
    /// </summary>
    [Fact]
    public Task 上の段の外すは付ける先からだけ外し_外した物はチェックの無いまま下の段へ移る() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        pool.Threshold = 3;

        // スカートを付ける先にして上着の zip にチェック → 付ける先を上着へ替える（上着の zip は上の段へ）
        pool.SelectItem(Row(pool, PartBId));
        Shown(pool).Single(file => file.FileName == "SampleShop_Top.zip").IsChecked = true;
        pool.SelectItem(Row(pool, PartAId));
        Assert.DoesNotContain(Shown(pool), file => file.FileName == "SampleShop_Top.zip");

        await pool.DetachAsync(pool.HeldFiles.Single(file => file.FileName == "SampleShop_Top.zip"));

        // 保存：上着だけに外した印。セットはそのまま持つ
        Assert.Empty(app.Notices);
        var partA = await LocalOfAsync(app, PartAId);
        Assert.True(partA.LocalFiles.Single(file => file.Hash == Top.Hash).Detached);
        Assert.DoesNotContain(partA.OwnedFiles, file => file.Hash == Top.Hash);
        Assert.Contains((await LocalOfAsync(app, SetId)).OwnedFiles, file => file.Hash == Top.Hash);
        Assert.Empty((await LocalOfAsync(app, PartBId)).LocalFiles);

        // 画面：上から消えて下へ。チェックは入っていない
        Assert.Empty(pool.HeldFiles);
        var moved = Shown(pool).Single(file => file.FileName == "SampleShop_Top.zip");
        Assert.False(moved.IsChecked);
        Assert.Equal(0, pool.CheckedCount);
    });

    /// <summary>
    /// 左の行の開くアイコンと右クリックの「商品ページを開く」（ユーザ判断 2026-12-11：字のボタンをアイコンと右クリックにする）。
    /// 結び付けの名前を書き違えても組み立ては通り、押して何も起きない（ConversionOpenMenuWiringTests と同じ心配）ので、
    /// 行の型の XAML から取り出して道を見て、その命令で商品ページが開き付ける先が替わらないことを見る
    /// </summary>
    [Fact]
    public Task 左の行の開くアイコンと右クリックは_付ける先を替えずに商品ページを開く() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        pool.SelectItem(Row(pool, SetId));

        var window = new Views.FilePoolWindow(pool);
        try
        {
            var list = LogicalDescendants(window).OfType<System.Windows.Controls.ItemsControl>()
                .Single(control => System.Windows.Automation.AutomationProperties.GetAutomationId(control) == "FilePoolItems");
            var row = (DependencyObject)list.ItemTemplate.LoadContent();
            var parts = LogicalDescendants(row).ToList();

            var icon = parts.OfType<System.Windows.Controls.Button>()
                .Single(button => System.Windows.Automation.AutomationProperties.GetAutomationId(button) == "FilePoolOpenItemPage");
            Assert.Equal(nameof(FilePoolItemRow.OpenPageCommand), BindingPath(icon, System.Windows.Controls.Primitives.ButtonBase.CommandProperty));
            Assert.Equal(nameof(FilePoolItemRow.OpenPageName), BindingPath(icon, System.Windows.Automation.AutomationProperties.NameProperty));
            Assert.False(string.IsNullOrEmpty(icon.ToolTip as string));
            // アイコンは行の押せる所（付ける先に選ぶ）の外にある
            Assert.DoesNotContain(icon, LogicalDescendants(parts.OfType<Controls.PressableBorder>().Single()));

            var menu = parts.Prepend(row).OfType<FrameworkElement>().Select(part => part.ContextMenu).Single(found => found is not null)!;
            var open = Assert.Single(menu.Items.OfType<System.Windows.Controls.MenuItem>());
            Assert.Equal("商品ページを開く", open.Header);
            Assert.Equal(nameof(FilePoolItemRow.OpenPageCommand), BindingPath(open, System.Windows.Controls.MenuItem.CommandProperty));
        }
        finally
        {
            window.Close();
        }

        // 行の命令：上着の商品ページが開き、付ける先はセットのまま
        Row(pool, PartAId).OpenPageCommand!.Execute(null);
        await UiThread.Until(() => main.CurrentViewModel is ItemViewModel page && page.Item.Id == PartAId, "商品ページが開く");
        Assert.Equal(SetId, pool.SelectedItem?.Id);
    });

    private static string BindingPath(DependencyObject target, DependencyProperty property)
        => System.Windows.Data.BindingOperations.GetBinding(target, property)?.Path.Path ?? string.Empty;

    /// <summary>論理の木をたどる（型から取り出した中身は、まだ画面の木に載っていない）。</summary>
    private static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in LogicalDescendants(child))
            {
                yield return deeper;
            }
        }
    }

    // ---- メインの画面で開く位置 ----

    private static ItemViewModel Page(MainViewModel main) => Assert.IsType<ItemViewModel>(main.CurrentViewModel);

    [Fact]
    public Task 商品ページを開くで開くページは_商品ごとに最後に離れた位置で開き_初めては先頭から() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);

        // a を初めて開く：先頭から（戻す位置は無い）
        await pool.OpenItemPageAsync(Row(pool, SetId));
        Assert.False(Page(main).ArrivedByHistory);
        Page(main).ScrollReader = () => 800;

        // b を初めて開く：先頭から（a の位置を引き継がない）
        await pool.OpenItemPageAsync(Row(pool, PartAId));
        Assert.Equal(PartAId, Page(main).Item.Id);
        Assert.False(Page(main).ArrivedByHistory);
        Assert.Null(Page(main).TakeRestoreScrollOffset());
        Page(main).ScrollReader = () => 300;

        // a に戻る：a を離れたときの位置
        await pool.OpenItemPageAsync(Row(pool, SetId));
        Assert.Equal(SetId, Page(main).Item.Id);
        Assert.Equal(800, Page(main).TakeRestoreScrollOffset());
        Page(main).ScrollReader = () => 950;

        // b へ：b の位置
        await pool.OpenItemPageAsync(Row(pool, PartAId));
        Assert.Equal(300, Page(main).TakeRestoreScrollOffset());
        Page(main).ScrollReader = () => 320;

        // 今出ている商品を押し直したときは、今の位置のまま
        await pool.OpenItemPageAsync(Row(pool, PartAId));
        Assert.Equal(320, Page(main).TakeRestoreScrollOffset());
        Page(main).ScrollReader = () => 320;

        // 戻るは今までどおり履歴の1件ごとの位置（a を2回目に離れた 950）
        main.GoBack();
        await UiThread.Until(() => main.CurrentViewModel is ItemViewModel page && page.Item.Id == PartAId && page.ArrivedByHistory, "戻るで1つ前が開く");
        await app.SettleAsync();
        Assert.Equal(320, Page(main).TakeRestoreScrollOffset());
        Page(main).ScrollReader = () => 320;
        main.GoBack();
        await UiThread.Until(() => main.CurrentViewModel is ItemViewModel page && page.Item.Id == SetId, "戻るで a が開く");
        await app.SettleAsync();
        Assert.Equal(950, Page(main).TakeRestoreScrollOffset());

        // 検索など、サブ画面の外から進むときは今までどおり先頭から
        Page(main).ScrollReader = () => 400;
        main.ShowItem((await app.Store.Items.LoadAsync(PartAId))!);
        Assert.Null(Page(main).TakeRestoreScrollOffset());

        // サブ画面の外から開いて流した後も、サブ画面から開くと覚えている
        Page(main).ScrollReader = () => 640;
        await pool.OpenItemPageAsync(Row(pool, SetId));
        Assert.Equal(400, Page(main).TakeRestoreScrollOffset());
        await pool.OpenItemPageAsync(Row(pool, PartAId));
        Assert.Equal(640, Page(main).TakeRestoreScrollOffset());
    });

    [Fact]
    public Task 行を押すと付ける先に選ぶだけでメインの画面は動かず_商品ページを開くでは付ける先を替えずに開いて履歴に積む() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        var before = main.CurrentViewModel;
        var couldGoBack = main.CanGoBack;

        // 行を押す（命令の道）：付ける先が替わるだけ。メインの画面も履歴もそのまま
        pool.SelectItemCommand.Execute(Row(pool, SetId));
        await app.SettleAsync();
        Assert.Equal(SetId, pool.SelectedItem?.Id);
        Assert.Same(before, main.CurrentViewModel);
        Assert.Equal(couldGoBack, main.CanGoBack);
        Assert.Equal("作り物のセットを付ける先に選ぶ", Row(pool, SetId).SelectName);

        // 別の商品の「商品ページを開く」：その商品ページが開き、前の画面が履歴に積まれる。付ける先はセットのまま
        pool.OpenItemPageCommand.Execute(Row(pool, PartAId));
        await UiThread.Until(() => main.CurrentViewModel is ItemViewModel page && page.Item.Id == PartAId, "商品ページが開く");
        Assert.Equal(SetId, pool.SelectedItem?.Id);
        Assert.True(main.CanGoBack);
        Assert.Equal("作り物の上着の商品ページを開く", Row(pool, PartAId).OpenPageName);

        // 流して別の商品を開き、戻ってくると流した位置から（商品ごとの位置。サブ画面から開く道を通っている）
        Page(main).ScrollReader = () => 500;
        await pool.OpenItemPageAsync(Row(pool, PartBId));
        Assert.Equal(SetId, pool.SelectedItem?.Id);
        await pool.OpenItemPageAsync(Row(pool, PartAId));
        Assert.Equal(500, Page(main).TakeRestoreScrollOffset());

        // 開いた後に行を押して付ける先を替えても、メインの画面は今の商品ページのまま
        var shown = main.CurrentViewModel;
        pool.SelectItem(Row(pool, PartBId));
        await app.SettleAsync();
        Assert.Equal(PartBId, pool.SelectedItem?.Id);
        Assert.Same(shown, main.CurrentViewModel);

        // 戻るで、開く前の画面へ順に戻れる（人が開いたのと同じ履歴）
        main.GoBack();
        await UiThread.Until(() => main.CurrentViewModel is ItemViewModel page && page.Item.Id == PartBId, "戻るで1つ前の商品ページ");
    });

    // ---- 左の商品の絵 ----

    [Fact]
    public Task 左の商品の絵は読まれるまで決めず_絵の無い商品は頭文字で_読み直しでも決め直さない() => TestApp.Run(async app =>
    {
        // 絵を1枚持つ商品（作り物の 4×4 の絵）
        var item = Make.Item("9900804", "作り物の髪飾り");
        item = item with { Booth = item.Booth with { Images = [new BoothImage { OriginalUrl = "https://sample.invalid/9900804/a.png" }] } };
        var directory = app.Services.Paths.ItemImagesDir(item.Id);
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, ImagePipeline.FileNameFor(item.Booth.Images[0].OriginalUrl));
        using (var image = new Image<Rgba32>(4, 4))
        {
            image.SaveAsWebp(file);
        }

        await app.AddItemAsync(item);
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main, SetId, "9900804");

        var dressed = Row(pool, "9900804").Picture!;
        var bare = Row(pool, SetId).Picture!;
        Assert.Equal("作", dressed.Initial);

        // 画面が行を作って絵を読むまでは、商品の記録を読みに行かない
        Assert.Null(dressed.Path);

        _ = dressed.Image;
        _ = bare.Image;
        await UiThread.Until(() => dressed.Path is not null, "絵の場所が決まる");
        await app.SettleAsync();
        Assert.Equal(file, dressed.Path);
        Assert.Null(bare.Path);
        Assert.Null(bare.Image);

        // 乗せたときの大きめの絵（ほかの一覧の HoverImage と同じ読み方）。絵の無い商品は枠を出さず名前だけ
        Assert.True(dressed.HasHoverImage);
        Assert.False(bare.HasHoverImage);
        Assert.Null(bare.HoverImage);
        _ = dressed.HoverImage;
        await UiThread.Until(() => dressed.HoverImage is not null, "大きめの絵が届く");

        // 読み直しても行と絵は使い回す
        await pool.ReloadAsync();
        Assert.Same(dressed, Row(pool, "9900804").Picture);
    });

    // ---- 探す欄 ----

    [Fact]
    public Task 左の探す欄は商品名で絞り_かなの種類と全角半角を区別せず_右と付ける先は変えない() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        pool.SelectItem(Row(pool, PartBId));
        var poolBefore = Shown(pool).Select(file => file.Hash).ToList();

        // 「スカート」をひらがな・半角カナで打っても当たる
        pool.ItemFilterText = "すかーと";
        Assert.Equal([PartBId], pool.ShownItems.Select(row => row.Id));
        pool.ItemFilterText = "ｽｶｰﾄ";
        Assert.Equal([PartBId], pool.ShownItems.Select(row => row.Id));

        // 語は全部当たる物だけ
        pool.ItemFilterText = "作り物　上着";
        Assert.Equal([PartAId], pool.ShownItems.Select(row => row.Id));
        Assert.False(pool.HasItemsEmptyText);

        // 付ける先が隠れても外さない。見出しの数・n の選択肢・右の溜まりは選んだ商品の全部のまま
        Assert.Equal(PartBId, pool.SelectedItem?.Id);
        Assert.Equal("選んだ商品（3）", pool.ItemsHeading);
        Assert.Equal([0, 1, 2, 3], pool.ThresholdChoices);
        Assert.Equal(poolBefore, Shown(pool).Select(file => file.Hash));

        pool.ItemFilterText = "無い名前";
        Assert.Empty(pool.ShownItems);
        Assert.Equal("当たる商品はありません。探す文字を変えてください。", pool.ItemsEmptyText);

        // 読み直しでも絞りは残る
        await pool.ReloadAsync();
        Assert.Empty(pool.ShownItems);

        pool.ClearItemFilterCommand.Execute(null);
        Assert.Equal([SetId, PartAId, PartBId], pool.ShownItems.Select(row => row.Id));
        Assert.False(pool.HasItemsEmptyText);
    });

    [Fact]
    public Task 右の探す欄はファイル名と組の名前で絞り_付いている商品の数の絞りと重なる() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        pool.Threshold = 3;

        // ファイル名：大文字小文字・全角半角を区別しない。組の中で1つだけ残った組は見出しの無い1行になる
        pool.FileFilterText = "ｓｋｉｒｔ";
        var skirt = Assert.Single(Shown(pool));
        Assert.Equal("SampleShop_Skirt.zip", skirt.FileName);
        Assert.True(Assert.Single(pool.Groups).IsSingle);
        Assert.Equal("3 個のうち 1 個を表示", pool.PoolCountText);

        // 組の名前で当たれば組の全部が残る
        pool.FileFilterText = "sampleshop";
        Assert.Equal(["SampleShop_Skirt.zip", "SampleShop_Top.zip"], Shown(pool).Select(file => file.FileName));
        Assert.Equal("SampleShop", Assert.Single(pool.Groups).Name);

        // 数の絞りと重なる：上着はセットと単品Aの2件に付いているので「1 以下」では隠れる
        pool.Threshold = 1;
        Assert.Equal(["SampleShop_Skirt.zip"], Shown(pool).Select(file => file.FileName));
        Assert.Equal("3 個のうち 1 個を表示", pool.PoolCountText);

        // 文字で全部隠れたときは、変えるのは文字だと言う
        pool.FileFilterText = "無いファイル";
        Assert.Empty(pool.Groups);
        Assert.Equal("当たるファイルはありません。探す文字を変えてください。", pool.EmptyText);

        // 数で全部隠れたときは、今までどおり数を変えるように言う
        pool.Filter = HolderCountFilter.Exactly;
        pool.Threshold = 3;
        Assert.Equal("条件に合うファイルはありません。付いている商品の数を変えてください。", pool.EmptyText);

        pool.ClearFileFilterCommand.Execute(null);
        pool.Filter = HolderCountFilter.AtMost;
        Assert.Equal(3, Shown(pool).Count());
        Assert.Equal("3 個", pool.PoolCountText);
    });

    [Fact]
    public Task 右の探す欄で隠れたチェックは控えに残り_付けるのは見えている行だけ() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        pool.SelectItem(Row(pool, PartBId));

        Shown(pool).Single(file => file.FileName == "Other.zip").IsChecked = true;
        pool.FileFilterText = "skirt";
        Shown(pool).Single(file => file.FileName == "SampleShop_Skirt.zip").IsChecked = true;
        Assert.Equal(1, pool.CheckedCount);

        await pool.AttachAsync();
        Assert.Equal([Skirt.Hash], (await LocalOfAsync(app, PartBId)).OwnedFiles.Select(file => file.Hash));

        // 隠れていたチェックは、文字を消すと戻る
        pool.FileFilterText = string.Empty;
        Assert.True(Shown(pool).Single(file => file.FileName == "Other.zip").IsChecked);
    });

    // ---- 付ける ----

    [Fact]
    public Task 付けると選んだ商品に付き_元の商品からは外さず_主の窓の写しにも映る() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);

        Assert.False(pool.CanAttach);
        Assert.Equal("左の一覧で、付ける先の商品を選んでください。", pool.AttachHint);

        pool.SelectItem(Row(pool, PartBId));
        Assert.Equal("付けるファイルにチェックを入れてください。", pool.AttachHint);

        // 付けた先をメインの画面で見ている（行を押すだけでは開かないので、商品ページを開くで開く）
        await pool.OpenItemPageAsync(Row(pool, PartBId));

        Shown(pool).Single(file => file.FileName == "SampleShop_Skirt.zip").IsChecked = true;
        Assert.True(pool.CanAttach);
        Assert.Equal("1 個を付ける", pool.AttachText);
        Assert.Equal("付ける先：作り物のスカート", pool.AttachHint);

        await pool.AttachAsync();
        await app.SettleAsync();

        Assert.Equal("1 個のファイルを「作り物のスカート」に付けました。", pool.ResultText);
        Assert.Equal([Skirt.Hash], (await LocalOfAsync(app, PartBId)).OwnedFiles.Select(file => file.Hash));
        Assert.Contains((await LocalOfAsync(app, SetId)).OwnedFiles, file => file.Hash == Skirt.Hash);

        // 2件に付いたので、1以下からは消える。付けた先の下に並ぶ
        Assert.DoesNotContain(Shown(pool), file => file.FileName == "SampleShop_Skirt.zip");
        Assert.Equal(["SampleShop_Skirt.zip"], Row(pool, PartBId).Files.Select(file => file.FileName));
        Assert.Equal(0, pool.CheckedCount);

        // 主の窓の検索の写しにも、開いている商品ページにも映る
        await UiThread.Until(
            () => main.Search.FindItem(PartBId)!.Local.OwnedFiles.Any(file => file.Hash == Skirt.Hash),
            "検索の写しに付けたファイルが映る");
        await UiThread.Until(
            () => main.CurrentItemPage is { } page && page.LocalFiles.Any(file => file.Hash == Skirt.Hash),
            "開いている商品ページに付けたファイルが映る");
    });

    [Fact]
    public Task 付ける先がもう持つファイルは下の段に出さず_チェックの数にも入らない() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        pool.Threshold = 3;

        // 付ける先を選ぶ前に入れたチェックは、付ける先が持つ物なら数えない（付ける数に入れると、押しても何も付かない）
        Shown(pool).Single(file => file.FileName == "SampleShop_Top.zip").IsChecked = true;
        pool.SelectItem(Row(pool, PartAId));

        Assert.DoesNotContain(Shown(pool), file => file.FileName == "SampleShop_Top.zip");
        Assert.Equal(0, pool.CheckedCount);
        Assert.False(pool.CanAttach);
    });

    [Fact]
    public Task 除外したファイルは解かずに付けずに_そう言う() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        await app.Store.Excluded.SaveAsync([new ExcludedEntry { Hash = Other.Hash, ExcludedAt = DateTimeOffset.Now }]);
        var pool = await OpenAsync(app, main);

        pool.SelectItem(Row(pool, PartBId));
        Shown(pool).Single(file => file.FileName == "Other.zip").IsChecked = true;
        await pool.AttachAsync();

        Assert.Equal("「Other.zip」は管理対象から除外しているので、付けませんでした。", pool.ResultText);
        Assert.Empty((await LocalOfAsync(app, PartBId)).LocalFiles);
    });



    /// <summary>
    /// 書き込みだけを止める（読むのは通る）。読み直しまで巻き込まないので、失敗の後の画面の読み直しも確かめられる。
    /// </summary>
    private static FileStream BlockWrites(TestApp app, string itemId)
        => new(app.Services.Paths.ItemFile(itemId), FileMode.Open, FileAccess.Read, FileShare.Read);

    /// <summary>
    /// 2件目の保存が失敗しても、1件目の結果を言い・主画面へ伝え・読み直す（件15）。
    /// 1件目を書いた直後（置き場の Written）に付ける先の書き込みを止めると、2件目の命令だけが例外になる。
    /// </summary>
    [Fact]
    public Task 付ける途中で保存が例外になっても_付けた分を言い_主画面へ伝えて読み直す() => TestApp.Run(async app =>
    {
        app.AllowLoggedFailures = true;
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        pool.SelectItem(Row(pool, PartBId));
        var rows = Shown(pool).ToList();
        Assert.Equal(2, rows.Count);
        rows.ForEach(file => file.IsChecked = true);

        FileStream? held = null;
        void BlockAfterFirst(string id) => held ??= id == PartBId ? BlockWrites(app, PartBId) : null;
        app.Store.Items.Written += BlockAfterFirst;
        try
        {
            await pool.AttachAsync();
        }
        finally
        {
            app.Store.Items.Written -= BlockAfterFirst;
            held?.Dispose();
        }

        await app.SettleAsync();
        var saved = (await LocalOfAsync(app, PartBId)).OwnedFiles.Select(file => file.Hash).ToList();
        var done = Assert.Single(rows, file => saved.Contains(file.Hash));
        var failed = Assert.Single(rows, file => !saved.Contains(file.Hash));
        var lines = pool.ResultText.Split('\n');
        Assert.Equal("1 個のファイルを「作り物のスカート」に付けました。", lines[0]);
        Assert.StartsWith($"「{failed.FileName}」を付けられませんでした。", lines[1]);
        Assert.DoesNotContain("Exception", pool.ResultText);

        // 付けた1件は主画面の写しにも映り、画面は読み直されて保存と合っている。付けられなかった方のチェックは残る
        await UiThread.Until(
            () => main.Search.FindItem(PartBId)!.Local.OwnedFiles.Any(file => file.Hash == done.Hash),
            "検索の写しに付けた分が映る");
        Assert.Equal([done.FileName], Row(pool, PartBId).Files.Select(file => file.FileName));
        Assert.True(Shown(pool).Single(file => file.Hash == failed.Hash).IsChecked);
        Assert.True(pool.CanAttach);
    });

    [Fact]
    public Task 付ける最初の1件で保存が例外になっても_失敗を言い_押せないままにならない() => TestApp.Run(async app =>
    {
        app.AllowLoggedFailures = true;
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        pool.SelectItem(Row(pool, PartBId));
        Shown(pool).Single(file => file.FileName == "SampleShop_Skirt.zip").IsChecked = true;

        using (BlockWrites(app, PartBId))
        {
            await pool.AttachAsync();
        }

        Assert.StartsWith("「SampleShop_Skirt.zip」を付けられませんでした。", pool.ResultText);
        Assert.Empty((await LocalOfAsync(app, PartBId)).OwnedFiles);

        // 書き込みが通るようになれば、そのまま付け直せる
        Assert.True(pool.CanAttach);
        await pool.AttachAsync();
        Assert.Equal("1 個のファイルを「作り物のスカート」に付けました。", pool.ResultText);
    });

    [Fact]
    public Task 外す保存が例外になっても_失敗を言い_画面を読み直す() => TestApp.Run(async app =>
    {
        app.AllowLoggedFailures = true;
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        pool.SelectItem(Row(pool, PartAId));
        var top = Assert.Single(Row(pool, PartAId).Files);

        using (BlockWrites(app, PartAId))
        {
            await pool.DetachAsync(top);
        }

        Assert.StartsWith("「SampleShop_Top.zip」を外せませんでした。", pool.ResultText);
        Assert.Single(Row(pool, PartAId).Files);

        await pool.DetachAsync(Assert.Single(Row(pool, PartAId).Files));
        Assert.Equal("「SampleShop_Top.zip」を「作り物の上着」から外しました。", pool.ResultText);
    });

    // ---- 外す ----

    [Fact]
    public Task ほかの商品にも付いていれば聞かずに外し_重複回数が減る() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        pool.SelectItem(Row(pool, PartAId));

        await pool.DetachAsync(Assert.Single(Row(pool, PartAId).Files));

        Assert.Empty(app.Notices);
        Assert.Equal("「SampleShop_Top.zip」を「作り物の上着」から外しました。", pool.ResultText);
        Assert.Empty(Row(pool, PartAId).Files);

        // 商品は消さない。上着はセットだけになったので、1以下に出る
        Assert.NotNull(await app.Store.Items.LoadAsync(PartAId));
        Assert.Contains(Shown(pool), file => file.FileName == "SampleShop_Top.zip");
    });

    /// <summary>
    /// どの商品にも付かなくなるときだけ聞く（未確定に表示される）。外した物は 0 件で溜まりに残り、別の商品へ付け直せる。
    /// 付け直すと未確定から消える。
    /// </summary>
    [Fact]
    public Task 最後の1件から外すときだけ聞き_外した物は0件で残って付け直せる() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        pool.SelectItem(Row(pool, SetId));
        var skirt = Row(pool, SetId).Files.Single(file => file.FileName == "SampleShop_Skirt.zip");

        // 既定の答えはキャンセル：何も変わらない
        await pool.DetachAsync(skirt);
        var asked = Assert.Single(app.Notices);
        Assert.Equal(
            "「SampleShop_Skirt.zip」を「作り物のセット」から外しますか？\nどの商品にも付いていない状態になります。ファイルが手元にあれば未確定に表示されます。この画面でほかの商品に移せます。",
            asked.Text);
        Assert.Contains((await LocalOfAsync(app, SetId)).OwnedFiles, file => file.Hash == Skirt.Hash);

        app.Answer = _ => MessageBoxResult.OK;
        await pool.DetachAsync(skirt);

        var zero = Shown(pool).Single(file => file.FileName == "SampleShop_Skirt.zip");
        Assert.Equal(0, zero.HolderCount);
        Assert.Equal("どの商品にも付いていません", zero.HolderText);

        // 作り物の場所はディスクに無いので未確定には出ない。付け直せることだけを見る
        pool.SelectItem(Row(pool, PartBId));
        Shown(pool).Single(file => file.FileName == "SampleShop_Skirt.zip").IsChecked = true;
        await pool.AttachAsync();

        Assert.Equal([Skirt.Hash], (await LocalOfAsync(app, PartBId)).OwnedFiles.Select(file => file.Hash));
    });

    // ---- ほかの画面の変更を映す・消えた商品 ----

    [Fact]
    public Task 開いている間にほかの画面や取り込みが書き換えると読み直す() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);

        // 商品ページと同じ命令で外す（サブ画面を通らない道）
        await app.Services.Commands.ExecuteAsync(new UiCommand.DetachFile(PartAId, Top.Hash));
        await app.SettleAsync();
        Assert.Equal("ファイルなし", Row(pool, PartAId).FileCountText);

        // 取り込みのように置き場へ直に書く
        var added = Make.File(@"D:\files\SampleShop_Hat.zip");
        await app.Store.Items.ChangeLocalAsync(
            PartBId, local => local with { LocalFiles = [.. local.LocalFiles, added] }, [LocalField.LocalFiles]);
        await app.SettleAsync();
        Assert.Contains(Shown(pool), file => file.FileName == "SampleShop_Hat.zip");
        Assert.Equal("ファイル 1 個", Row(pool, PartBId).FileCountText);
    });

    [Fact]
    public Task 選んだ商品が削除されたら一覧から外し_そう言う() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        pool.SelectItem(Row(pool, PartAId));

        await app.Store.Items.DeleteAsync(PartAId);
        await app.SettleAsync();

        Assert.Equal([SetId, PartBId], pool.Items.Select(row => row.Id));
        Assert.Equal("削除された商品 1 件を一覧から外しました。", pool.RemovedText);
        Assert.Null(pool.SelectedItem);
        Assert.Equal([0, 1, 2], pool.ThresholdChoices);
    });

    // ---- 主の窓 ----

    [Fact]
    public Task 商品ページを開くは主の窓でその商品ページを開き_画面の履歴に積む() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        Assert.True(main.IsSearchActive);
        Assert.False(main.CanGoBack);

        // 行を押すだけでは主の窓は検索のまま
        pool.SelectItem(Row(pool, SetId));
        Assert.True(main.IsSearchActive);
        Assert.False(main.CanGoBack);

        await pool.OpenItemPageAsync(Row(pool, SetId));
        Assert.Equal(SetId, main.CurrentItemPage!.Item.Id);
        Assert.True(main.CanGoBack);

        await pool.OpenItemPageAsync(Row(pool, PartAId));
        Assert.Equal(PartAId, main.CurrentItemPage!.Item.Id);
        Assert.Same(Row(pool, SetId), pool.SelectedItem);

        main.GoBack();
        Assert.Equal(SetId, main.CurrentItemPage!.Item.Id);
        main.GoBack();
        Assert.True(main.IsSearchActive);
    });

    /// <summary>主の窓が閉じる・隠れるとき（App.OnMainWindowClosing が呼ぶ）に閉じる。持ち主任せにしない（隠すだけの窓ではサブ画面が残る）。</summary>
    [Fact]
    public Task 主の窓が閉じるときはサブ画面も閉じ_開いていなければ何もしない() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        main.CloseSubWindows();

        await OpenAsync(app, main);
        var window = Assert.Single(app.SubWindows);

        main.CloseSubWindows();

        Assert.True(window.IsClosed);
        Assert.Null(main.FilePool);
    });

    [Fact]
    public Task 同じ商品を順だけ変えて開き直しても_チェックは残す() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        Shown(pool).First().IsChecked = true;

        main.ShowFilePool([PartBId, SetId, PartAId]);
        await app.SettleAsync();

        Assert.Equal(1, pool.CheckedCount);
        Assert.Equal(1, Assert.Single(app.SubWindows).BroughtToFront);
    });

    [Fact]
    public Task 開くのは1つだけで_2回目は前に出し_違う選び方なら入れ替える() => TestApp.Run(async app =>
    {
        var main = await StartWithSetAsync(app);
        var pool = await OpenAsync(app, main);
        pool.SelectItem(Row(pool, PartBId));

        // 同じ選び方：入れ替えずに前に出すだけ（付ける先を残す）
        main.ShowFilePool([SetId, PartAId, PartBId]);
        await app.SettleAsync();
        var window = Assert.Single(app.SubWindows);
        Assert.Equal(1, window.BroughtToFront);
        Assert.Same(pool, main.FilePool);
        Assert.Equal(PartBId, pool.SelectedItem?.Id);

        // 違う選び方：同じ窓のまま中身を入れ替える
        main.ShowFilePool([SetId, PartAId]);
        await app.SettleAsync();
        Assert.Single(app.SubWindows);
        Assert.Equal(2, window.BroughtToFront);
        Assert.Equal([SetId, PartAId], pool.Items.Select(row => row.Id));
        Assert.Null(pool.SelectedItem);

        // 閉じたら控えを外し、置き場の知らせも聞かない。次はまた新しく開く
        window.Close();
        Assert.Null(main.FilePool);
        await app.Store.Items.DeleteAsync(PartAId);
        await app.SettleAsync();
        Assert.Equal(2, pool.Items.Count);

        main.ShowFilePool([SetId, PartBId]);
        await app.SettleAsync();
        Assert.Equal(2, app.SubWindows.Count);
        Assert.NotSame(pool, main.FilePool);
    });
}

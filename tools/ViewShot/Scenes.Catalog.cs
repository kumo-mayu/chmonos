using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace ViewShot;

/// <summary>
/// 網羅のために足した場面（表は <c>docs/dev/ui-shots.md</c>）。
/// 今までの場面は「直す所を見る」ために足してきたので、直したことの無い部品と状態が抜けていた：
/// 検索の条件の種類の大半・小窓の大半・BOOTHに無い商品などの商品ページ・何も当たらない検索。
/// まとめて撮る口（<c>ViewShot catalog</c>）が全部を撮るので、ここに足した物も、足した後は毎回撮られる。
/// </summary>
internal static partial class Scenes
{
    private static IEnumerable<Scene> CatalogScenes =>
    [
        .. CatalogModules,
        .. CatalogDialogs,
        .. CatalogScreens,
        .. CatalogMoreScreens,
        .. CatalogNotices,
    ];

    // ---- 検索の条件（モジュール）：種類ごとに、足した直後の姿 ----

    /// <summary>
    /// 種類の一覧から作るので、種類を足すと場面も増える（足した種類を撮り忘れない）。
    /// 足した直後の姿は種類ごとに部品の型（選ぶ・一覧・範囲・日付・属性・タグ・最近・編集状況）が違い、
    /// 一覧の型でも候補の出方が種類ごとに違う（ショップ・アバター・改変・パス）ので、全部を1枚ずつ撮る
    /// </summary>
    private static IEnumerable<Scene> CatalogModules =>
        Enum.GetValues<SearchModuleKind>().Where(kind => SearchModuleCatalog.Has(kind) && !OwnScenes.Contains(kind)).SelectMany(kind => (NoSetState.Contains(kind) ? new[] { false } : [false, true]).Select(set => new Scene(
            $"catalog-module-{Kebab(kind.ToString())}{(set ? "-set" : string.Empty)}",
            set
                ? $"検索の条件「{kind}」：値を入れた姿（一覧は候補の先頭2つ・範囲は下と上・日付は始めと終わり・選ぶ物は2つ目）"
                : $"検索の条件「{kind}」：足した直後の姿（作り物の8件。タグ・ユーザータグ・属性・対応アバター・お気に入り・贈り物・無料を散らす）",
            async context =>
            {
                if (kind == SearchModuleKind.SavedSearch)
                {
                    // 保存した検索の条件は、保存した検索の名前ごとの項目から足す（種類の項目は無い）。無いと足せないので2つ作る
                    await context.Seed.SavedSearches.SaveAsync(new SavedSearchList
                    {
                        Entries = [new SearchHistoryEntry { Name = "作り物の保存した検索A", Text = "作り物" }, new SearchHistoryEntry { Name = "作り物の保存した検索B", Text = "語" }],
                    });
                }

                var (search, root) = await StartCatalogFiltersAsync(context);
                var module = AddModule(search, kind);
                if (set)
                {
                    await context.SettleAsync();
                    SetSomeValue(module);
                }

                await context.SettleAsync();
                return FiltersShot(root);
            })));

    /// <summary>
    /// 値を入れた姿を撮らない種類。改変・Unityプロジェクトは作り物の保存先に選べる物が無く、足した直後と同じ絵になる
    /// （値を入れた姿は改変の画面の場面で見る）。編集状況は値を入れた姿の場面が別にある（search-edit-status）。
    /// 保存した検索は足す時に名前を選ぶので、足した直後が値を入れた姿になる
    /// </summary>
    /// <summary>足すのに下ごしらえの要る種類（プラグインの情報は欄の宣言と読み込みが要る）。自分の場面で撮る（search-extension-*）</summary>
    private static readonly HashSet<SearchModuleKind> OwnScenes = [SearchModuleKind.Extension, SearchModuleKind.ExtensionGroup];

    private static readonly HashSet<SearchModuleKind> NoSetState =
        [SearchModuleKind.Modification, SearchModuleKind.UnityProject, SearchModuleKind.UnityProjectContents, SearchModuleKind.Unedited, SearchModuleKind.SavedSearch];

    /// <summary>
    /// 部品の型ごとに、見た目が変わる値を1つ入れる（札が積まれる・範囲が埋まる・件数が変わる）。
    /// 値は人が選ぶのと同じ口で入れる（候補の文字・選ぶ物の2つ目）
    /// </summary>
    private static void SetSomeValue(SearchModule module)
    {
        switch (module)
        {
            case ListModule { Kind: SearchModuleKind.Avatar } avatar:
                // アバターの候補は群に分けた別の一覧で出す（Suggestions は空のまま）ので、鍵（商品ID）で積む
                avatar.AddKey("9900901");
                break;
            case ListModule list:
                foreach (var text in list.Suggestions.Take(2).ToList())
                {
                    list.Add(text);
                }

                break;
            case UserTagModule tags:
                tags.AddTop("衣装");
                break;
            case AttributeModule attributes:
                attributes.AddRow("かわいい", 30, 80);
                break;
            case RangeModule range:
                range.MinText = "40";
                range.MaxText = "200";
                break;
            case DateModule date:
                date.SinceDate = new DateTime(2026, 6, 1);
                date.TillDate = new DateTime(2026, 9, 1);
                break;
            case ChoiceModule choice when choice.Options.Count > 1:
                choice.Selected = choice.Options[1];
                break;
            case RecentModule recent when recent.Options.Count > 1:
                recent.Selected = recent.Options[1];
                break;
            case UpdateNoticeModule updated:
                // 見る種類を1つ切る（要約が「…の更新通知あり」になる）
                updated.Kinds[2].IsOn = false;
                break;
            case UneditedModule unedited:
                unedited.Fields.First().IsOn = true;
                break;
        }
    }

    /// <summary>条件の部品が候補を出せるように、どの種類にも当たる値を散らした8件で検索を開き、既定の条件を外す。</summary>
    private static async Task<(SearchViewModel Search, FrameworkElement Root)> StartCatalogFiltersAsync(SceneContext context)
    {
        await context.Seed.UserTags.SaveAsync(new UserTagMaster
        {
            Tops =
            [
                new UserTagTop { Name = "衣装", Subs = [new UserTagSub { Name = "夏" }, new UserTagSub { Name = "制服" }] },
                new UserTagTop { Name = "髪" },
                new UserTagTop { Name = "改変待ち" },
            ],
        });
        await context.Seed.Attributes.SaveAsync(new AttributeMaster
        {
            Attributes = [new AttributeDefinition { Name = "かわいい" }, new AttributeDefinition { Name = "軽さ" }],
        });

        // 対応アバターの条件の候補は、アバターの一覧に載ったアバターから出る
        await context.Seed.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries =
            [
                new AvatarRegistryEntry { ItemId = "9900901", DisplayName = "作り物アバター甲", BoothName = "作り物アバター甲" },
                new AvatarRegistryEntry { ItemId = "9900902", DisplayName = "作り物アバター乙", BoothName = "作り物アバター乙" },
            ],
        });

        await SeedLibraryAsync(context, count: 8, (index, item) => item with
        {
            Booth = item.Booth with
            {
                Tags = index % 2 == 0 ? ["衣装", "夏"] : ["小物"],
                WishListsCount = index * 40,
                IsAdult = index == 6,
                IsEndOfSale = index == 7,
                Variations = [new BoothVariation { Id = 1, Name = "フルセット", Price = index == 3 ? 0 : 1000 + (index * 250), Type = "downloadable" }],
            },
            Local = item.Local with
            {
                IsFavorite = index % 3 == 0,
                UserTags = index % 2 == 0
                    ? [new UserTagAssignment { Top = "衣装", Subs = ["夏"] }]
                    : [new UserTagAssignment { Top = "髪" }],
                Attributes = index % 2 == 0
                    ? new Dictionary<string, int> { ["かわいい"] = 20 + (index * 10), ["軽さ"] = 70 }
                    : new Dictionary<string, int>(),
                Avatars = index < 4
                    ? [new AvatarLink { AvatarItemId = "9900901", Name = "作り物アバター甲", Source = AvatarLinkSource.SupportSection }]
                    : [],
                Purchases = [new Purchase { VariationId = 1, Price = index == 3 ? 0 : 1000, Kind = index == 1 ? PurchaseKind.Received : default }],
                AcquiredAt = new DateOnly(2026, 9, 1).AddDays(-index * 20),
            },
        });

        var main = await context.StartAsync();
        var root = context.MainWindow();
        await context.PresentAsync(root);
        await SceneContext.UntilAsync(() => main.Search.TotalCount == 8, "商品を読み終える");
        foreach (var module in main.Search.Modules.ToList())
        {
            module.RemoveCommand!.Execute(null);
        }

        return (main.Search, root);
    }

    private static string Kebab(string pascal)
    {
        var text = new StringBuilder();
        foreach (var letter in pascal)
        {
            if (char.IsUpper(letter) && text.Length > 0)
            {
                text.Append('-');
            }

            text.Append(char.ToLowerInvariant(letter));
        }

        return text.ToString();
    }

    // ---- 小窓 ----

    /// <summary>
    /// 小窓は作るときに持ち主を主の窓にする（<c>Owner = Application.Current.MainWindow</c>）。台には主の窓が無く、
    /// 最初に作った窓（＝その小窓）が主の窓になるので「自分を自分の持ち主にする」で落ちていた（属性の統合・小分類の移動が描けなかった理由）。
    /// 出さない窓を先に1つ作って主の窓にしておく。持ち主にできるのは窓口（HWND）を持つ窓だけなので、出さずに窓口だけ作る
    /// </summary>
    private static void PrepareDialogOwner()
    {
        if (Application.Current.MainWindow is { } current && new WindowInteropHelper(current).Handle != IntPtr.Zero)
        {
            return;
        }

        var owner = new Window { ShowInTaskbar = false, WindowStyle = WindowStyle.None, Width = 1, Height = 1 };
        new WindowInteropHelper(owner).EnsureHandle();
        Application.Current.MainWindow = owner;
    }

    private static Scene DialogScene(string name, string title, Func<SceneContext, Task<Window>> build)
        => new(name, title, async context =>
        {
            PrepareDialogOwner();
            var window = await build(context);
            return new Shot(SceneContext.Unwrap(window));
        })
        {
            Width = null,
            Height = null,
        };

    private static string WriteTempPng(byte red, byte green, byte blue)
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"viewshot-local-{Guid.NewGuid():N}.png");
        System.IO.File.WriteAllBytes(path, SolidPng(System.Windows.Media.Color.FromRgb(red, green, blue)));
        return path;
    }

    private static Window NewChoice(string title, string question, string detail, string first, string second, string? third)
    {
        // 窓を出す口（Ask）は ShowDialog まで進むので、作るところだけを呼ぶ
        var constructor = typeof(ChoiceDialog).GetConstructor(
            BindingFlags.NonPublic | BindingFlags.Instance,
            [typeof(string), typeof(string), typeof(string), typeof(string), typeof(string), typeof(string)])
            ?? throw new InvalidOperationException("ChoiceDialog の作り方が変わりました。");
        return (Window)constructor.Invoke([title, question, detail, first, second, third]);
    }

    /// <summary>まとめてタグの窓に渡す作り物の3件（外す側の候補が出るよう、タグと属性を付けておく）。</summary>
    private static IReadOnlyList<ItemRecord> BulkTagItems() =>
    [
        new ItemRecord { Id = "9900101", Local = new LocalBlock { UserTags = [new UserTagAssignment { Top = "衣装", Subs = ["夏"] }], Attributes = new Dictionary<string, int> { ["かわいさ"] = 4 } } },
        new ItemRecord { Id = "9900102", Local = new LocalBlock { UserTags = [new UserTagAssignment { Top = "衣装", Subs = ["夏"] }, new UserTagAssignment { Top = "髪型" }] } },
        new ItemRecord { Id = "9900103", Local = new LocalBlock() },
    ];

    private static Window NewOwnedElsewhere(IReadOnlyList<ArchiveHolder> holders)
    {
        var request = ChoiceQuestion.OwnedElsewhere("ファイルを紐付ける", "作り物_衣装A_v1.2.zip", holders);
        return NewChoice(request.Title, request.Question, request.Detail, request.First, request.Second, request.Third);
    }

    /// <summary>
    /// 送る前に VPM との重なりを言う窓。中身は画面と同じ <see cref="Chmonos.App.Services.UnityVpmGuard.Question"/> から作る。
    /// キャンセルを並べない形（最後の選択肢がやめる側）は、AskTwo・AskThree と同じくキャンセルのボタンを畳む
    /// </summary>
    private static Window NewVpmOverlap(int count, bool many, params VpmOverlap[] overlaps)
    {
        var entry = new UnityPackageEntry(@"D:\files\作り物の衣装.zip", "作り物の衣装_v1.2.unitypackage", 1) { ZipHash = "AAAA" };
        var request = Chmonos.App.Services.UnityVpmGuard.Question(new VpmOverlapPackage(0, entry, overlaps), 1, count, many);
        var dialog = NewChoice(request.Title, request.Question, request.Detail, request.First, request.Second, request.Third);
        ((System.Windows.Controls.Button)dialog.FindName("CancelButton")).Visibility = Visibility.Collapsed;
        return dialog;
    }

    private static readonly VpmPackage SceneShader = new("com.example.toon", "作り物トゥーン", "2.3.3", "com.example.toon", true);

    private static IEnumerable<Scene> CatalogDialogs =>
    [
        DialogScene("catalog-dialog-vpm-overlap", "送る前の VPM との重なりの窓：1件を送る（送る・やめる）", _ => Task.FromResult(NewVpmOverlap(
            1, false, new VpmOverlap(SceneShader, 312, "Packages/com.example.toon")))),

        // 場所は実物と同じくらいの長さ（27字・25字）にして、1行に1つずつ並べた形の折り返しを見る
        DialogScene("catalog-dialog-vpm-overlap-many", "送る前の VPM との重なりの窓：連続で送る（1/3・送る・これを飛ばす・残りすべてを中止）・2つの VPM に重なり、場所を1行ずつ並べる", _ => Task.FromResult(NewVpmOverlap(
            3, true,
            new VpmOverlap(SceneShader with { Folder = "com.example.toon-shader-x" }, 40, "Packages/com.example.toon-shader-x"),
            new VpmOverlap(new VpmPackage("com.example.tool", "作り物の道具", "1.0.0", "com.example.avatar-tool-x", true), 3, "Packages/com.example.avatar-tool-x/Runtime")))),

        DialogScene("catalog-dialog-choice-two", "2択の窓：2つの選択肢とキャンセル・説明の文あり", _ => Task.FromResult(NewChoice(
            "取り込み方を選ぶ",
            "このフォルダの中身をどう取り込みますか？",
            "zip を展開したフォルダが 3 つあります。元の zip も手元にあります。",
            "元の zip だけ取り込む",
            "フォルダも取り込む",
            third: null))),

        DialogScene("catalog-dialog-choice-three", "3択の窓：3つの選択肢とキャンセル（幅の広い形）・説明の文なし", _ => Task.FromResult(NewChoice(
            "どちらを残しますか",
            "同じ中身のファイルが 2 か所にあります。",
            string.Empty,
            "新しい方を残す",
            "古い方を残す",
            "両方とも残す"))),

        // 取り込みの中断の窓（open 119）。長い2つ目のボタンの折り返しを見る。中身は画面と同じ CancelQuestion から作る
        DialogScene("catalog-dialog-import-cancel", "取り込みの中断の窓：中断する・この取り込みで新しく登録した 12 件を削除する", _ =>
        {
            var request = Chmonos.App.ViewModels.ImportViewModel.CancelQuestion(12);
            return Task.FromResult(NewChoice(request.Title, request.Question, request.Detail, request.First, request.Second, request.Third));
        }),

        // ほかの商品が持つファイルを付けるときの窓（「両方に付ける」を足した）。中身は画面と同じ ChoiceQuestion から作る
        DialogScene("catalog-dialog-owned-elsewhere", "ほかの商品が持つファイルの窓：持ち主1件・付け直すと向こうに残らない", _ => Task.FromResult(NewOwnedElsewhere(
            [new ArchiveHolder("9900001", "作り物のセット（衣装3点）", LosesLastFile: true)]))),

        DialogScene("catalog-dialog-owned-elsewhere-many", "ほかの商品が持つファイルの窓：持ち主3件（「すべてに付ける」）", _ => Task.FromResult(NewOwnedElsewhere(
            [
                new ArchiveHolder("9900001", "作り物のセット（衣装3点）", LosesLastFile: false),
                new ArchiveHolder("9900002", "作り物の衣装A", LosesLastFile: true),
                new ArchiveHolder("9900003", "作り物の衣装B", LosesLastFile: false),
            ]))),

        DialogScene("catalog-dialog-rename-tag","分類の名前を変える窓：まだ入力していない（統合先の候補3つ）", _ => Task.FromResult<Window>(
            new RenameTagDialog(new RenameTagDialogViewModel("大分類", "かわいい", 128, ["可愛い", "カワイイ", "きれい"])))),

        DialogScene("catalog-dialog-rename-tag-merge", "分類の名前を変える窓：今ある名前を選んで統合になる所", _ =>
        {
            var model = new RenameTagDialogViewModel("小分類", "ふわふわ", 12, ["もこもこ", "ゆるい"]);
            model.PickCommand.Execute("もこもこ");
            return Task.FromResult<Window>(new RenameTagDialog(model));
        }),

        DialogScene("catalog-dialog-merge-attribute", "属性の統合の窓：両方に値が入った商品があり、どちらを残すかを聞く", _ => Task.FromResult<Window>(
            new MergeAttributeDialog(new MergeAttributeDialogViewModel("かわいい", "可愛い", new AttributeMergePreview { ItemCount = 24, Conflicts = 3 })))),

        DialogScene("catalog-dialog-merge-attribute-plain", "属性の統合の窓：値がぶつからない（聞く欄が出ない）", _ => Task.FromResult<Window>(
            new MergeAttributeDialog(new MergeAttributeDialogViewModel("軽さ", "軽量", new AttributeMergePreview { ItemCount = 5, Conflicts = 0 })))),

        DialogScene("catalog-dialog-bulk-tag-add", "選んだ3件にタグを追加する窓：候補に無い小分類を入れた所（新しく作る）", _ =>
        {
            var master = new UserTagMaster
            {
                Tops =
                [
                    new UserTagTop { Name = "衣装", Subs = [new UserTagSub { Name = "夏" }, new UserTagSub { Name = "冬" }] },
                    new UserTagTop { Name = "髪型" },
                ],
            };
            var model = BulkTagDialogViewModel.ForAdding(master, BulkTagItems());
            model.Type(top: "衣装", sub: "水着");
            return Task.FromResult<Window>(new BulkTagDialog(model));
        }),

        DialogScene("catalog-dialog-bulk-attribute-add", "選んだ3件に属性を追加する窓：候補の属性を選んだ所（値は付けない）", _ =>
        {
            var master = new AttributeMaster
            {
                Attributes = [new AttributeDefinition { Name = "かわいさ" }, new AttributeDefinition { Name = "露出" }],
            };
            var model = BulkTagDialogViewModel.ForAddingAttribute(master, BulkTagItems());
            model.Type(attribute: "かわいさ");
            return Task.FromResult<Window>(new BulkTagDialog(model));
        }),

        DialogScene("catalog-dialog-bulk-tag-remove","選んだ3件からタグ・属性を外す窓：付いているタグを選んだ所", _ =>
        {
            var model = BulkTagDialogViewModel.ForRemoving(BulkTagItems());
            model.Type(removal: "衣装／夏");
            return Task.FromResult<Window>(new BulkTagDialog(model));
        }),

        DialogScene("catalog-dialog-move-sub","小分類の移動の窓：移動先を選んだ所（下見の文と、元の大分類をどうするか）", async context =>
        {
            await context.Seed.UserTags.SaveAsync(new UserTagMaster
            {
                Tops =
                [
                    new UserTagTop { Name = "衣装", Subs = [new UserTagSub { Name = "夏" }] },
                    new UserTagTop { Name = "季節" },
                    new UserTagTop { Name = "髪" },
                ],
            });
            await context.StartAsync();
            var model = new MoveSubDialogViewModel(context.Services.UserTags, "衣装", "夏", ["季節", "髪"]);
            model.PickTargetCommand.Execute("季節");
            await SceneContext.UntilAsync(() => model.HasTarget, "移動先が決まる");
            return new MoveSubDialog(model);
        }),

        DialogScene("catalog-dialog-move-sub-none", "小分類の移動の窓：移動先をまだ選んでいない（押せないボタンと理由の1行）", async context =>
        {
            await context.Seed.UserTags.SaveAsync(new UserTagMaster
            {
                Tops = [new UserTagTop { Name = "衣装", Subs = [new UserTagSub { Name = "夏" }] }, new UserTagTop { Name = "季節" }],
            });
            await context.StartAsync();
            return new MoveSubDialog(new MoveSubDialogViewModel(context.Services.UserTags, "衣装", "夏", ["季節"]));
        }),

        DialogScene("catalog-dialog-saved-search-save", "検索の保存の窓：今の検索を保存（名前の初めの値あり）", _ => Task.FromResult<Window>(
            new SavedSearchNameDialog(new SavedSearchNameDialogViewModel(SavedSearchNameDialogViewModel.Purpose.Save, "夏の衣装", ["お気に入りの髪"], hasText: true)))),

        DialogScene("catalog-dialog-saved-search-overwrite", "検索の上書きの窓：含める物を選ぶ（元の行は表示順を含めずに保存した物）", _ =>
        {
            var model = new SavedSearchNameDialogViewModel(SavedSearchNameDialogViewModel.Purpose.Overwrite, "夏の衣装", [], hasText: true);
            model.StartFrom(new Chmonos.Core.Models.SearchHistoryEntry { Text = "夏", KeepSort = true });
            return Task.FromResult<Window>(new SavedSearchNameDialog(model));
        }),

        DialogScene("catalog-dialog-saved-search-taken", "検索の保存の窓：今ある名前と同じ（欄の下の「既にあります」と押せない保存）", _ => Task.FromResult<Window>(
            new SavedSearchNameDialog(new SavedSearchNameDialogViewModel(SavedSearchNameDialogViewModel.Purpose.Save, "お気に入りの髪", ["お気に入りの髪"])))),

        DialogScene("catalog-dialog-saved-search-rename", "検索の名前を変える窓（戻せることの1行）", _ => Task.FromResult<Window>(
            new SavedSearchNameDialog(new SavedSearchNameDialogViewModel(SavedSearchNameDialogViewModel.Purpose.Rename, "夏の衣装", [])))),

        DialogScene("catalog-dialog-local-item-name", "BOOTHに無い商品を登録する窓（検索の件数の帯から。名前を打った所・画像とファイルは空）", _ => Task.FromResult<Window>(
            new LocalItemNameDialog(new LocalItemNameDialogViewModel { Name = "作り物の手作りアクセサリー" }))),

        // 画像を2枚添えた所（作り物の1色の絵。置き場は一時フォルダ）
        DialogScene("catalog-dialog-local-item-name-images", "BOOTHに無い商品を登録する窓：画像を2枚添えた所", _ =>
        {
            var model = new LocalItemNameDialogViewModel { Name = "作り物の手作りアクセサリー" };
            model.AddLocalImages([WriteTempPng(0x7c, 0xb3, 0xe8), WriteTempPng(0xe8, 0x9c, 0xc4)]);
            return Task.FromResult<Window>(new LocalItemNameDialog(model));
        }),

        // ファイル2件とフォルダ1件を添えた所。行は場所を持つだけでディスクを読まないので、作り物の場所で足りる
        DialogScene("catalog-dialog-local-item-name-files", "BOOTHに無い商品を登録する窓：画像1枚・ファイル2件・フォルダ1件を添えた所", _ =>
        {
            var model = new LocalItemNameDialogViewModel { Name = "作り物の手作りアクセサリー" };
            model.AddLocalImages([WriteTempPng(0x7c, 0xb3, 0xe8)]);
            model.AddLocalFiles([@"C:\作り物\手作りアクセサリー_v1.2.zip", @"C:\作り物\説明書.pdf"], isFolder: false);
            model.AddLocalFiles([@"C:\作り物\展開済み_手作りアクセサリー"], isFolder: true);
            return Task.FromResult<Window>(new LocalItemNameDialog(model));
        }),

        DialogScene("catalog-dialog-local-shop-link", "手元のショップを BOOTH のショップへ紐付ける窓（URL を貼った所）", _ => Task.FromResult<Window>(
            new LocalShopLinkDialog(new LocalShopLinkDialogViewModel("作り物の手元の店") { Url = "https://sampleshop.booth.pm/" }))),

        DialogScene("catalog-dialog-change-item-id","商品IDを変える窓：移し先のIDを打った所（確かめる前。BOOTHへは問い合わせない）", async context =>
        {
            await context.StartAsync();
            var model = new ChangeItemIdDialogViewModel(context.Services, "9900501", "作り物の衣装セット") { IdInput = "9900502" };
            return new ChangeItemIdDialog(model);
        }),

        DialogScene("catalog-dialog-pick-packages", "送る unitypackage を選ぶ窓：2つある商品1件（記録する文あり）", _ =>
        {
            // 選ぶ欄は、在る zip の中を数えて作る（記録の上の中身だけでは作らない）ので、本当に zip を置く
            var item = FileItem("9900401", "作り物の衣装セット", Fake.FileRecord(
                Fake.Zip(@"ライブラリ\pick_packages.zip", "Costume/Costume_Body.unitypackage", "Costume/Costume_Option.unitypackage")));
            var section = PackageChoiceSection.Build(item, Chmonos.Core.Models.FileSort.Default)
                ?? throw new InvalidOperationException("作り物の商品から選ぶ欄が作れませんでした（unitypackage が2つ無い）。");
            var model = new PickPackagesDialogViewModel("Unityへ送る", "Unityの「作り物のプロジェクト」へ送ります。", [section], othersCount: 2, records: true);
            return Task.FromResult<Window>(new PickPackagesDialog(model));
        }),

        DialogScene("catalog-dialog-pick-packages-single-zip", "送る unitypackage を選ぶ窓：1つだけ入った zip は畳まず直に並び、2つ入った zip は見出しで畳める", _ =>
        {
            var item = FileItem("9900404", "作り物の衣装セット", Fake.FileRecord(
                Fake.Zip(@"ライブラリ\pick_single.zip", "Costume_Body.unitypackage")));
            var two = Fake.FileRecord(Fake.Zip(@"ライブラリ\pick_pair.zip", "Hair/Hair_A.unitypackage", "Hair/Hair_B.unitypackage"));
            item = item with { Local = item.Local with { LocalFiles = [.. item.Local.LocalFiles, two] } };
            var section = PackageChoiceSection.Build(item, Chmonos.Core.Models.FileSort.Default)
                ?? throw new InvalidOperationException("作り物の商品から選ぶ欄が作れませんでした。");
            var model = new PickPackagesDialogViewModel("Unityへ送る", "Unityへ送るunitypackageを選んでください。", [section], othersCount: 0, records: false);
            return Task.FromResult<Window>(new PickPackagesDialog(model));
        }),

        DialogScene("catalog-dialog-pick-packages-filtered", "送る unitypackage を選ぶ窓：6つある商品を「body」で探して2つ選んだ所（複数選択の順に聞く形・飛ばすボタンあり）", _ =>
        {
            var item = FileItem("9900402", "作り物の着せ替えセット", Fake.FileRecord(
                Fake.Zip(@"ライブラリ\pick_many.zip",
                    "Body/Body_PC.unitypackage", "Body/Body_Quest.unitypackage", "Shader.unitypackage",
                    "Hair/Hair_A.unitypackage", "Hair/Hair_B.unitypackage", "Accessory.unitypackage")));
            var section = PackageChoiceSection.Build(item, Chmonos.Core.Models.FileSort.Default)
                ?? throw new InvalidOperationException("作り物の商品から選ぶ欄が作れませんでした。");
            var model = new PickPackagesDialogViewModel(
                "Unityへ順に送る（2/3）", "Unityの「作り物のプロジェクト」へ送るunitypackageを選んでください。", [section], othersCount: 0, records: false)
            {
                SkipText = "この商品を飛ばす",
                FilterText = "body",
            };
            model.SelectAllCommand.Execute(null);
            return Task.FromResult<Window>(new PickPackagesDialog(model));
        }),

        DialogScene("catalog-dialog-pick-packages-none", "送る unitypackage を選ぶ窓：まだ何も選んでいない（送るは押せない）", _ =>
        {
            var item = FileItem("9900403", "作り物の小物セット", Fake.FileRecord(
                Fake.Zip(@"ライブラリ\pick_none.zip", "Ribbon.unitypackage", "Ribbon_Quest.unitypackage", "Shader.unitypackage")));
            var section = PackageChoiceSection.Build(item, Chmonos.Core.Models.FileSort.Default)
                ?? throw new InvalidOperationException("作り物の商品から選ぶ欄が作れませんでした。");
            var model = new PickPackagesDialogViewModel("Unityへ送る", "Unityへ送るunitypackageを選んでください。", [section], othersCount: 0, records: false);
            return Task.FromResult<Window>(new PickPackagesDialog(model));
        }),

        // コピーした物の中の商品をまとめて登録する窓（計画 26）。番号と名前は作り物
        DialogScene("catalog-dialog-register-pasted", "まとめて登録の窓：6件のうち2件はライブラリにある（チェックを外して押せない）・1件は外した所", _ =>
        {
            var model = new RegisterPastedItemsDialogViewModel(
            [
                ("9900601", null),
                ("9900602", "作り物のワンピース（ライブラリにある物）"),
                ("9900603", null),
                ("9900604", null),
                ("9900605", "作り物の靴とソックスのセット・とても長い名前の商品は端で省いて吹き出しで全部を見せる"),
                ("9900606", null),
            ]);
            model.Rows[3].IsChecked = false;
            return Task.FromResult<Window>(new RegisterPastedItemsDialog(model));
        }),

        DialogScene("catalog-dialog-register-pasted-all-known", "まとめて登録の窓：見つかった2件がすべてライブラリにある（登録は押せない）", _ =>
            Task.FromResult<Window>(new RegisterPastedItemsDialog(new RegisterPastedItemsDialogViewModel(
            [
                ("9900611", "作り物の上着"),
                ("9900612", "作り物のスカート"),
            ])))),

        // 説明文の右クリック「商品として登録…」から来る1件の窓（計画 29）。メニューそのものは別の窓に出るので撮れない
        DialogScene("catalog-dialog-register-pasted-one", "まとめて登録の窓：説明文の右クリックから1件（見出しは1件の言い方・まとめて選ぶボタンは出さない）", _ =>
            Task.FromResult<Window>(new RegisterPastedItemsDialog(new RegisterPastedItemsDialogViewModel(
            [
                ("9900621", null),
            ])))),
    ];

    // ---- 画面の状態 ----

    private static IEnumerable<Scene> CatalogScreens =>
    [
        new Scene("catalog-search-no-hits", "検索：探す語に何も当たらない（0件の表示）", async context =>
        {
            await SeedLibraryAsync(context, count: 8);
            var main = await context.StartAsync();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => main.Search.TotalCount == 8, "商品を読み終える");
            main.Search.ShowRecentlyAddedFirst();
            main.Search.QueryText = "当たらない語ぞぞぞ";
            await SceneContext.UntilAsync(() => !main.Search.Rows.Any(row => row.Cards.OfType<ItemCardViewModel>().Any()), "カードが消える");
            await context.SettleAsync();
            return new Shot(root);
        }),

        new Scene("catalog-search-one", "検索：1件だけの保存先（カード1枚と件数の表示）", async context =>
        {
            await SeedLibraryAsync(context, count: 1);
            var main = await context.StartAsync();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => main.Search.TotalCount == 1, "商品を読み終える");
            main.Search.ShowRecentlyAddedFirst();
            await SceneContext.UntilAsync(() => main.Search.Rows.Sum(row => row.Cards.OfType<ItemCardViewModel>().Count()) == 1, "カードが並ぶ");
            await context.SettleAsync();
            return new Shot(root);
        }),

        CatalogItemScene("catalog-item-local-only", "商品ページ：BOOTHに無い商品（仮のIDで登録・絵は添えた1枚）", async context =>
            await context.Fake.ItemAsync(LocalItemId.For("0123456789abcdef"), "作り物の手元だけの衣装", record => record with
            {
                Booth = record.Booth with { Url = string.Empty, Tags = [], Shop = null },
                Local = record.Local with { LocalFiles = [Fake.FileRecord(Fake.Zip(@"ライブラリ\local_only.zip"))] },
            })),

        // 検索の件数の帯の「BOOTHに無い商品を登録…」で作った直後の姿。ファイルの欄の「追加…」が見えるか
        CatalogItemScene("catalog-item-local-no-files", "商品ページ：名前だけで作ったBOOTHに無い商品（ファイル・絵が無い）", async context =>
            await context.Fake.ItemAsync(LocalItemId.NewUnique(), "作り物の手作りアクセサリー", record => record with
            {
                Booth = new BoothBlock(),
                Local = new LocalBlock { DisplayName = "作り物の手作りアクセサリー" },
            }, images: 0)),

        CatalogItemScene("catalog-item-no-images", "商品ページ：絵が1枚も無い商品", async context =>
            await context.Fake.ItemAsync("9900511", "絵の無い作り物の衣装", record => record with
            {
                Local = record.Local with { LocalFiles = [Fake.FileRecord(Fake.Zip(@"ライブラリ\no_images.zip"))] },
            }, images: 0)),

        CatalogItemScene("catalog-item-delisted", "商品ページ：BOOTHから消えた商品（取り直しで見つからなかった）", async context =>
            await context.Fake.ItemAsync("9900512", "作り物の消えた衣装", record => record with
            {
                Local = record.Local with
                {
                    IsDelisted = true,
                    ConsecutiveNotFoundCount = 3,
                    LocalFiles = [Fake.FileRecord(Fake.Zip(@"ライブラリ\delisted.zip"))],
                },
            })),

        CatalogItemScene("catalog-item-hidden", "商品ページ：隠した商品（お気に入り・メモあり）", async context =>
            await context.Fake.ItemAsync("9900513", "作り物の隠した衣装", record => record with
            {
                Local = record.Local with
                {
                    IsHidden = true,
                    IsFavorite = true,
                    Memo = "作り物のメモ。改行を含む\n2行目のメモ。",
                    LocalFiles = [Fake.FileRecord(Fake.Zip(@"ライブラリ\hidden.zip"))],
                },
            })),

        CatalogItemScene("catalog-item-not-owned", "商品ページ：手元のファイルが無い商品（持っていない）", async context =>
            await context.Fake.ItemAsync("9900514", "作り物の持っていない衣装", images: 2)),

        new Scene("catalog-nav-badges", "ナビ：未特定・未編集・通知の数の札が全部出た所", async context =>
        {
            await context.Seed.Unresolved.SaveAsync(
            [
                Fake.Unresolved(Fake.Zip(@"ダウンロード\catalog_a.zip", "a.unitypackage"), contents: ["a.unitypackage"]),
                Fake.Unresolved(Fake.Zip(@"ダウンロード\catalog_b.zip", "b.unitypackage"), contents: ["b.unitypackage"]),
            ]);
            await SeedLibraryAsync(context, count: 3);
            await context.Seed.Notifications.SaveAsync(
            [
                new NotificationRecord
                {
                    Id = "c1",
                    Kind = NotificationKind.ItemUpdated,
                    Title = "作り物の更新",
                    Detail = string.Empty,
                    ItemId = "9900301",
                    CreatedAt = new DateTimeOffset(2026, 10, 2, 12, 0, 0, TimeSpan.FromHours(9)),
                },
            ]);
            var main = await context.StartAsync();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => main.Search.TotalCount == 3, "商品を読み終える");
            await context.SettleAsync();
            return new Shot(root) { Focus = () => Look.Named<FrameworkElement>(root, "NavRail"), FocusMargin = 0 };
        }) { Height = 700 },
    ];

    private static IEnumerable<Scene> CatalogMoreScreens =>
    [
        new Scene("catalog-search-first-frame", "検索：最初の配置だけで描いた1コマ（読み込み中。カードが並ぶ前）", context =>
        {
            return FirstFrameAsync(context);

            static async Task<Shot> FirstFrameAsync(SceneContext context)
            {
                await SeedLibraryAsync(context, count: 8);
                await context.StartAsync();
                var root = context.MainWindow();
                return new Shot(root) { Still = context.PresentFirstFrame(root) };
            }
        }),

        new Scene("catalog-edit-empty", "編集：編集する商品が無い保存先", async context =>
        {
            var main = await context.StartAsync();
            main.ShowEditCommand.Execute(null);
            Backdoor.FreezeEditReturn(context.Screen<EditViewModel>());
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await context.SettleAsync();
            return new Shot(root);
        }),

        new Scene("catalog-edit-start", "編集：未編集の商品が3件ある保存先で開いた所", async context =>
        {
            await SeedLibraryAsync(context, count: 3);
            var main = await context.StartAsync();
            main.ShowEditCommand.Execute(null);
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await context.SettleAsync();
            return new Shot(root);
        }),

        // 棒の区切りを選んだ所。5年分の買い物で、月は横に流れる長さ・四半期は目盛りの字がいちばん長い
        StatsUnitScene("catalog-stats-unit-month", "統計：支出の推移を「月」・価格帯を「500円」で区切った所（5年分。棒は横に流れる）", "すべて", stats =>
        {
            stats.ChartUnitMonth = true;
            stats.PriceStep500 = true;
        }),
        StatsUnitScene("catalog-stats-unit-quarter", "統計：支出の推移を「四半期」・価格帯を「1,000円」で区切った所（5年分）", "すべて", stats =>
        {
            stats.ChartUnitQuarter = true;
            stats.PriceStep1000 = true;
        }),
        StatsUnitScene("catalog-stats-unit-cut", "統計：支出の推移を「四半期」にして、端の棒が期間で切れる時の断り", "途中", stats => stats.ChartUnitQuarter = true),

        new Scene("catalog-stats-many", "統計：60件・12店（よく買っているショップの行が多い・内訳の行が多い）", async context =>
        {
            await SeedLibraryAsync(context, count: 60, (index, item) => item with
            {
                Booth = item.Booth with
                {
                    Shop = new BoothShop { Name = $"作り物の店 その{(index % 12) + 1}", Subdomain = $"viewshot-many-{index % 12}" },
                    Variations = [new BoothVariation { Id = 1, Name = "フルセット", Price = 500 + (index * 37 % 4000), Type = "downloadable" }],
                },
                Local = item.Local with
                {
                    Purchases = [new Purchase { VariationId = 1, Price = 500 + (index * 37 % 4000) }],
                    AcquiredAt = new DateOnly(2026, 9, 1).AddDays(-index * 9),
                },
            });
            var main = await context.StartAsync();
            main.ShowStats();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await context.SettleAsync();
            return new Shot(root);
        }),
    ];

    /// <summary>5年分の買い物がある統計で、棒の区切りを選んだ所。撮る日に左右されないよう、期間は全期間か決まった日にする。</summary>
    private static Scene StatsUnitScene(string name, string description, string period, Action<StatsViewModel> choose) => new(name, description, async context =>
    {
        await SeedLibraryAsync(context, count: 60, (index, item) => item with
        {
            Local = item.Local with
            {
                Purchases = [new Purchase { VariationId = 1, Price = 300 + (index * 370 % 12000), PurchasedAt = new DateOnly(2026, 9, 1).AddDays(-index * 31) }],
            },
        });
        var main = await context.StartAsync();
        main.ShowStats();
        var root = context.MainWindow();
        await context.PresentAsync(root);
        var stats = context.Screen<StatsViewModel>();
        await SceneContext.UntilAsync(() => !stats.IsLoading, "統計の集計");
        if (period == "途中")
        {
            stats.Range = StatsViewModel.Ranges.Single(option => option.Kind == StatsRangeKind.Custom);
            stats.CustomFrom = new DateTime(2025, 2, 1);
            stats.CustomTo = new DateTime(2026, 8, 31);
            await SceneContext.UntilAsync(() => stats.PeriodText == "2025年2月〜2026年8月", "選んだ期間の集計");
        }
        else
        {
            stats.Range = StatsViewModel.Ranges.Single(option => option.Kind == StatsRangeKind.All);
        }

        choose(stats);
        await context.SettleAsync();
        return new Shot(root);
    });

    /// <summary>主の窓の知らせの帯（ほかの画面で済んだことを知らせる）。検索の画面の上に出す。</summary>
    private static IEnumerable<Scene> CatalogNotices =>
    [
        CatalogNoticeScene("catalog-notice-hidden", "知らせの帯：商品を隠した（元に戻す）", (main, item) => main.NoteHidden(item)),
        CatalogNoticeScene("catalog-notice-hidden-attached", "知らせの帯：非表示の商品にファイルが付いた（非表示を解除）",
            (main, item) => main.NoteHiddenAttached([new(item.Id, item.DisplayName), new("viewshot-hidden-2", "作り物")])),
        CatalogNoticeScene("catalog-notice-changed-away", "知らせの帯：離れた商品ページの操作が済んだ（開く）",
            (main, item) => main.NoteItemChangedAway(item, $"「{item.DisplayName}」の商品情報を更新しました。")),
        CatalogNoticeScene("catalog-notice-import-not-started", "知らせの帯：取り込みを始められなかった",
            (main, _) => main.NoteImportNotStarted("ほかの長い作業（対応アバターの検出）が終わってから取り込みます。")),
        CatalogNoticeScene("catalog-notice-folder-removed", "知らせの帯：監視をやめた（元に戻す）",
            (main, _) => main.NoteUndoable(@"「D:\作り物\ダウンロード」の監視をやめました。", "元に戻す", () => Task.CompletedTask)),

        new Scene("catalog-notice-draft", "知らせの帯：保存していない入力を持って編集の外へ出た（続きを編集）", async context =>
        {
            await SeedLibraryAsync(context, count: 3);
            var main = await context.StartAsync();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => main.Search.TotalCount == 3, "商品を読み終える");
            await main.ShowEditAsync(["9900301"]);
            await context.SettleAsync();
            ((EditViewModel)main.CurrentViewModel!).Memo = "あとで決める";
            main.ShowSearch();
            await context.SettleAsync();
            return new Shot(root);
        }),

        new Scene("catalog-edit-from-item", "編集：商品ページから入った所（上の帯の右端が「〇〇に戻る」・長い商品名）", async context =>
        {
            // 2件目は長い名前の作り物（SeedLibraryAsync の並び）
            await SeedLibraryAsync(context, count: 2);
            var main = await context.StartAsync();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => main.Search.TotalCount == 2, "商品を読み終える");
            main.ShowItem(main.Search.FindItem("9900302")!);
            await context.SettleAsync();
            main.CurrentItemPage!.EditCommand.Execute(null);
            await context.SettleAsync();
            return new Shot(root);
        }),
    ];

    private static Scene CatalogNoticeScene(string name, string title, Action<MainViewModel, ItemRecord> note)
        => new(name, title, async context =>
        {
            await SeedLibraryAsync(context, count: 3);
            var main = await context.StartAsync();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => main.Search.TotalCount == 3, "商品を読み終える");
            var item = await context.Seed.Items.LoadAsync("9900301")
                ?? throw new InvalidOperationException("作り物の商品が読めません。");
            note(main, item);
            await context.SettleAsync();
            return new Shot(root);
        });

    private static Scene CatalogItemScene(string name, string title, Func<SceneContext, Task<ItemRecord>> seed)
        => new(name, title, async context =>
        {
            var item = await seed(context);
            var main = await context.StartAsync();
            main.ShowItem(item);
            var root = context.MainWindow();
            await context.PresentAsync(root);
            return new Shot(root);
        });
}

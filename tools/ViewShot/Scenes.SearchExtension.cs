using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace ViewShot;

/// <summary>
/// 条件「プラグインの情報」（docs/spec/local-api-extensions-search.md「検索の条件」）。欄の型ごとの節（数・真偽・選択肢と、日付・文字の一覧・avatarList・文字）と、
/// 照らせない時の文（欄が無い）を撮る。メニューの並びと文言は試験（SearchExtensionModuleTests）で見る
/// </summary>
internal static partial class Scenes
{
    private const string ExtensionNs = "fitting";

    private static IEnumerable<Scene> SearchExtensionScenes =>
    [
        new("search-extension-types", "プラグインの情報：数（範囲を入れた）・真偽（はい）・選択肢（1つ積んだ）の3つの条件", async context =>
        {
            var (search, root) = await StartExtensionFiltersAsync(context);
            var number = AddExtension(search, "作り物の試着ツール：ポリゴン数");
            number.MinText = "20000";
            number.MaxText = "70000";
            var flag = AddExtension(search, "作り物の試着ツール：揺れものあり");
            flag.SelectedBool = flag.BoolOptions[0];
            var size = AddExtension(search, "作り物の試着ツール：大きさ");
            size.Choices.Add("大きい");
            await context.SettleAsync();
            return FiltersShot(root);
        }),
        new("search-extension-more-types", "プラグインの情報：日付（始まりを入れた）・文字の一覧（1つ積んだ）・アバター（1人積んだ）・文字（含む字を入れた）の4つの条件", async context =>
        {
            var (search, root) = await StartExtensionFiltersAsync(context);
            var made = AddExtension(search, "作り物の試着ツール：試した日");
            made.Dates.SinceText = "2026-03-01";
            var tags = AddExtension(search, "作り物の試着ツール：気になった所");
            tags.TextValues.Add("袖");
            var fits = AddExtension(search, "作り物の試着ツール：試したアバター");
            // 一覧の2人はアバターと見なされていない（候補に出ない）ので、鍵で積む。照らすのは ID
            fits.Avatars.AddKey(SearchModuleConditions.AvatarKey + "9900901", text: "作り物アバター甲");
            var memo = AddExtension(search, "作り物の試着ツール：メモ");
            memo.ContainsFields[0].Text = "良い";
            await context.SettleAsync();
            return FiltersShot(root);
        }),
        new("search-extension-contains", "プラグインの情報：文字の「含む」の欄が1つの条件（AND／OR は出ない）と、欄を3つにして1つを空のまま AND にした条件", async context =>
        {
            var (search, root) = await StartExtensionFiltersAsync(context);
            var single = AddExtension(search, "作り物の試着ツール：メモ");
            single.ContainsFields[0].Text = "良い";
            var many = AddExtension(search, "作り物の試着ツール：メモ");
            many.ContainsFields[0].Text = "良い";
            many.AddContainsCommand.Execute(null);
            many.AddContainsCommand.Execute(null);
            many.ContainsFields[2].Text = "袖";
            many.ContainsMatchAll = true;
            await context.SettleAsync();
            return FiltersShot(root);
        }),
        new("search-extension-url", "プラグインの情報：検索できるだけの URL の欄の「含む」の欄（候補付きの欄。1つ目は始まりを入れ、2つ目は空）と、文字の欄（候補なし）", async context =>
        {
            var (search, root) = await StartExtensionFiltersAsync(context);
            var page = AddExtension(search, "作り物の試着ツール：結果のページ");
            page.ContainsFields[0].Text = "https://shop.example.com/";
            page.AddContainsCommand.Execute(null);
            var memo = AddExtension(search, "作り物の試着ツール：メモ");
            memo.ContainsFields[0].Text = "良い";
            await context.SettleAsync();
            return FiltersShot(root);
        }),
        new("search-extension-url-suggest", "プラグインの情報：URL の「含む」の欄の候補（索引の値から作った本物の並び。左から：空の欄を押す／「https://shop」と打った）", async context =>
        {
            var (search, _) = await StartExtensionFiltersAsync(context);
            var page = AddExtension(search, "作り物の試着ツール：結果のページ");
            await context.SettleAsync();
            var contains = page.ContainsFields[0];

            // 候補の窓はポップアップ（別の窓）で撮れないので、中身だけを外して並べる。幅は SearchView.xaml の PopupMinWidth と同じ 360
            // （欄の幅は窓の幅 1280 で約 180 で、窓が欄と同じ幅だと URL の中ほどが省かれた）
            const double width = 360;
            var host = new StackPanel { Orientation = Orientation.Horizontal };
            host.Children.Add(SuggestPanel("空の欄を押す", contains.UrlEntries, string.Empty, contains.UrlInfo, contains.UrlHeadings, width: width,
                matcher: contains.UrlMatcher, trimMiddle: true, withIcons: false, keepsOrder: true, maxRowsPerGroup: contains.UrlRowLimits, selectsFirst: false));
            host.Children.Add(SuggestPanel("「https://shop」と打った", contains.UrlEntries, "https://shop", contains.UrlInfo, contains.UrlHeadings, width: width,
                matcher: contains.UrlMatcher, trimMiddle: true, withIcons: false, keepsOrder: true, maxRowsPerGroup: contains.UrlRowLimits, selectsFirst: false));
            return new Shot(SceneContext.OnSurface(host, 20));
        })
        {
            Width = null,
            Height = null,
        },
        new("search-extension-chips-fold", "プラグインの情報：文字の一覧に札を多く積み「ほか n 件」で畳んだ条件と、広げて「折りたたむ」が出た条件（札の下の隙間を見る）", async context =>
        {
            var (search, root) = await StartExtensionFiltersAsync(context);
            var folded = AddExtension(search, "作り物の試着ツール：気になった所");
            var expanded = AddExtension(search, "作り物の試着ツール：気になった所");
            foreach (var word in new[] { "袖", "丈", "襟", "裾が長め", "肩", "胸まわり", "腰", "スカートの丈", "靴", "髪の揺れ" })
            {
                folded.TextValues.AddKey(word, text: word);
                expanded.TextValues.AddKey(word, text: word);
            }

            // 最後の行が埋まり「折りたたむ」が次の行へ回る数
            var full = AddExtension(search, "作り物の試着ツール：気になった所");
            foreach (var word in new[] { "袖", "丈", "襟", "裾が長め", "肩", "胸まわり", "腰", "スカートの丈", "靴", "髪の揺れ", "帽子の大きさ" })
            {
                full.TextValues.AddKey(word, text: word);
            }

            await context.SettleAsync();
            expanded.TextValues.Fold.IsExpanded = true;
            full.TextValues.Fold.IsExpanded = true;
            await context.SettleAsync();
            return FiltersShot(root);
        }),
        new("search-extension-scale","プラグインの情報：対数の目盛り（左の1目盛に 0〜50g を畳む）と「外れ値を無視」の数の条件（下限を入れた）", async context =>
        {
            var (search, root) = await StartExtensionFiltersAsync(context);
            var weight = AddExtension(search, "作り物の試着ツール：重さ");
            weight.MinText = "100";
            await context.SettleAsync();
            return FiltersShot(root);
        }),
        new("search-extension-problem", "プラグインの情報：欄が無くなった条件（保存した時の名前と「この条件の欄はありません」）と、記録の無い商品も出す数の条件", async context =>
        {
            var (search, root) = await StartExtensionFiltersAsync(context);
            var number = AddExtension(search, "作り物の試着ツール：ポリゴン数");
            number.ShowUnspecified = true;
            search.ApplySaved(new SearchHistoryEntry
            {
                Modules =
                [
                    number.Save(),
                    new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = [$"{ExtensionNs}/gone"], Summary = "作り物の試着ツール：テクスチャの枚数：3〜8" },
                ],
            });
            await context.SettleAsync();
            return FiltersShot(root);
        }),
        new("search-extension-group", "プラグインの情報：group にまとめた欄の部品（配信を選んだ・商用は指定なし・欄が無くなった行）と、記録の無い商品も出す", async context =>
        {
            var (search, root) = await StartExtensionFiltersAsync(context);
            search.ApplySaved(new SearchHistoryEntry
            {
                Modules =
                [
                    new SearchModuleState
                    {
                        Kind = nameof(SearchModuleKind.ExtensionGroup), Choice = $"{ExtensionNs}/規約",
                        Fields = [$"{ExtensionNs}/stream", $"{ExtensionNs}/gone"], Items = ["ok", "yes"], ShowUnspecified = true,
                    },
                ],
            });
            await context.SettleAsync();
            return FiltersShot(root);
        }),
        new("search-edit-status-extension", "編集状況：見る項目に人が直せる欄（よく合う）を入れ、宣言から消えた欄（薄く「この欄はありません」）も残した所", async context =>
        {
            var (search, root) = await StartExtensionFiltersAsync(context);
            search.ApplySaved(new SearchHistoryEntry
            {
                Modules =
                [
                    new SearchModuleState
                    {
                        Kind = nameof(SearchModuleKind.Unedited), Choice = "unedited",
                        Fields = ["userTags", $"ext:{ExtensionNs}/goodFit", $"ext:{ExtensionNs}/gone"],
                    },
                ],
            });
            await context.SettleAsync();
            return FiltersShot(root);
        }),
        new("search-edit-status-extension-both", "編集状況：「両方」の間。外の欄ごと薄く、宣言から消えた欄の行は重ねて薄くしない", async context =>
        {
            var (search, root) = await StartExtensionFiltersAsync(context);
            search.ApplySaved(new SearchHistoryEntry
            {
                Modules =
                [
                    new SearchModuleState
                    {
                        Kind = nameof(SearchModuleKind.Unedited), Choice = EditStatusCondition.NeutralKey,
                        Fields = ["userTags", $"ext:{ExtensionNs}/goodFit", $"ext:{ExtensionNs}/gone"],
                    },
                ],
            });
            await context.SettleAsync();
            return FiltersShot(root);
        }),
    ];

    /// <summary>作り物の8件のうち偶数番に値を書き、数・真偽・選択肢・日付・文字の一覧・avatarList・文字の欄を宣言して読み込む。</summary>
    private static async Task<(SearchViewModel Search, FrameworkElement Root)> StartExtensionFiltersAsync(SceneContext context)
    {
        var (search, root) = await StartCatalogFiltersAsync(context);
        var repo = context.Services.Store.Extensions;
        await repo.ChangeSchemaAsync(ExtensionNs, _ => new ExtensionSchemaFile
        {
            Label = "作り物の試着ツール",
            Fields =
            [
                new() { Key = "polygons", Label = "ポリゴン数", Type = ExtensionFieldTypes.Number, Search = true },
                new() { Key = "physbones", Label = "揺れものあり", Type = ExtensionFieldTypes.Bool, Search = true },
                new()
                {
                    Key = "size", Label = "大きさ", Type = ExtensionFieldTypes.Choice, Search = true,
                    Options = [new() { Value = "s", Label = "小さい" }, new() { Value = "l", Label = "大きい" }],
                },
                new() { Key = "tried", Label = "試した日", Type = ExtensionFieldTypes.Date, Search = true },
                new() { Key = "notes", Label = "気になった所", Type = ExtensionFieldTypes.TextList, Search = true },
                new() { Key = "fits", Label = "試したアバター", Type = ExtensionFieldTypes.AvatarList, Search = true },
                new() { Key = "memo", Label = "メモ", Type = ExtensionFieldTypes.Text, Search = true },

                // 検索できるだけの URL の欄（人は直せない）。「含む」の欄に候補が付く（ユーザ判断 2026-12-05 案A）
                new() { Key = "result", Label = "結果のページ", Type = ExtensionFieldTypes.Url, Search = true },

                // group にまとめた欄（選択肢と真偽）
                new()
                {
                    Key = "stream", Label = "配信での利用", Type = ExtensionFieldTypes.Choice, Search = true, Group = "規約",
                    Options = [new() { Value = "ok", Label = "可" }, new() { Value = "ng", Label = "不可" }, new() { Value = "ask", Label = "要相談" }],
                },
                new() { Key = "commercial", Label = "商用利用", Type = ExtensionFieldTypes.Bool, Search = true, Group = "規約" },

                // 目盛りの宣言（価格と同じ畳み＋対数と「外れ値を無視」）を撮る欄
                new()
                {
                    Key = "weight", Label = "重さ", Type = ExtensionFieldTypes.Number, Search = true, Unit = "g",
                    Scale = "log", FoldBelow = 50, IgnoreOutliers = true,
                },

                // 人が直せる欄（search なし）。条件「編集状況」の項目にだけ並ぶ
                new() { Key = "goodFit", Label = "よく合う", Type = ExtensionFieldTypes.Bool, Editable = true },
            ],
        });
        var items = search.CreateModuleContext().Items;
        for (var index = 0; index < items.Count; index += 2)
        {
            // 日付・文字の一覧・アバター（StartCatalogFiltersAsync のアバターの一覧の2人）・文字も散らす
            var values = JsonSerializer.SerializeToElement(new
            {
                polygons = 15000 + (index * 9000),
                physbones = index % 4 == 0,
                size = index < 4 ? "s" : "l",
                tried = $"2026-0{1 + index}-15",
                notes = index < 4 ? new[] { "袖", "丈" } : ["襟"],
                fits = new[] { index < 4 ? "9900901" : "9900902" },
                memo = index % 4 == 0 ? "丈が短め" : "ちょうど良い",
                weight = 30 + (index * 40),
                stream = index < 4 ? "ok" : "ng",
                commercial = index % 4 == 0,
                goodFit = index % 4 == 0,
                result = index == 6 ? "file:///D:/作り物/試着の結果/" : $"https://shop.example.com/ja/items/{1_000_001 + index}",
            })
                .EnumerateObject().ToDictionary(pair => pair.Name, pair => pair.Value.Clone(), StringComparer.Ordinal);
            await repo.ChangeValuesAsync(ExtensionNs, ExtensionTarget.Item(items[index].Id)!, (_, _) => new ExtensionValueFile { Values = values });
        }

        await repo.LoadSearchIndexAsync();
        await SceneContext.UntilAsync(() => search.ModuleMenu.Any(heading => heading.Title == SearchModuleCatalog.OtherSoftware), "ほかのソフトの欄がメニューに並ぶ");
        return (search, root);
    }

    private static ExtensionModule AddExtension(SearchViewModel search, string label)
    {
        var before = search.Modules.ToList();
        // 既定のメニューはソフトの段を挟むので、段の名前を前に付けた「ソフトの名前：欄の名前」で引く
        search.ModuleMenu.Where(heading => heading.Title == SearchModuleCatalog.OtherSoftware)
            .SelectMany(heading => heading.Entries)
            .SelectMany(MenuLines)
            .First(line => line.Label == label).Entry.AddCommand.Execute(null);
        return (ExtensionModule)search.Modules.Except(before).Single();
    }

    private static IEnumerable<(string Label, SearchModuleMenuEntry Entry)> MenuLines(object entry)
    {
        if (entry is SearchModuleMenuSubmenu submenu)
        {
            foreach (var line in submenu.Entries.OfType<SearchModuleMenuEntry>())
            {
                yield return ($"{submenu.Label}：{line.Label}", line);
            }
        }
        else if (entry is SearchModuleMenuEntry one)
        {
            yield return (one.Label, one);
        }
    }
}

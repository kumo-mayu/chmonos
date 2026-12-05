using System.Text.Json;
using System.Windows;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace ViewShot;

/// <summary>
/// 商品ページの「ほかのソフトの情報」（docs/spec/local-api-extensions.md）。2つのソフトの値・group の見出し・表（「ほか n 行」）・
/// アバターの名前の札（登録簿にある物と、無いので ID の物）・URL のドメイン。名前空間・欄・値は作り物
/// </summary>
internal static partial class Scenes
{
    private static IEnumerable<Scene> ItemExtensionScenes =>
    [
        new Scene("item-page-file-extensions", "商品ページ：ローカルファイルの欄。値のあるファイルの行だけに「情報 ▾」の印", async context =>
        {
            var (item, _) = await SeedFileExtensionsAsync(context);
            var root = await OpenItemAsync(context, item);
            await SceneContext.UntilAsync(() => context.Screen<Chmonos.App.ViewModels.ItemViewModel>().LocalFiles.Any(row => row.HasExtensions), "ファイルの行の印を読む");
            await context.SettleAsync();
            return new Shot(root) { Focus = () => Look.All<FrameworkElement>(root).FirstOrDefault(element => element.Name == "ExtensionMark")?.Parent as FrameworkElement, FocusMargin = 300 };
        })
        {
            Height = 2400,
        },
        new Scene("item-page-file-extensions-open", "商品ページ：ファイルの行の「情報 ▾」を押して出る値の窓（中身だけを切り出す）", async context =>
        {
            var (item, _) = await SeedFileExtensionsAsync(context);
            var root = await OpenItemAsync(context, item);
            await SceneContext.UntilAsync(() => context.Screen<Chmonos.App.ViewModels.ItemViewModel>().LocalFiles.Any(row => row.HasExtensions), "ファイルの行の印を読む");
            await context.SettleAsync();
            // 窓は画面に出さず、中身の部品だけを台へ載せて描く（保存した検索の窓と同じやり方）
            var popup = Look.All<System.Windows.Controls.Primitives.Popup>(root).First(candidate => candidate.Name == "ExtensionPopup");
            var panel = (FrameworkElement)popup.Child;
            var data = popup.DataContext;
            popup.Child = null;
            panel.DataContext = data;
            return new Shot(SceneContext.OnSurface(panel));
        }),
        new Scene("item-page-extensions","商品ページ：ほかのソフトの情報（2つのソフト・group・表・アバターの札・URL）", async context =>
        {
            var item = await SeedExtensionsAsync(context, "9900701");
            var root = await OpenItemAsync(context, item);
            await SceneContext.UntilAsync(() => context.Screen<Chmonos.App.ViewModels.ItemViewModel>().HasExtensionSections, "ほかのソフトの情報を読む");
            await context.SettleAsync();
            return new Shot(root) { Focus = () => Look.View<ItemView>(root)?.FindName("ExtensionsAnchor") as FrameworkElement, FocusMargin = 8 };
        })
        {
            Height = 2400,
        },
        new Scene("modification-extensions", "改変の画面：ほかのソフトの情報（一番下。2つのソフト・表・アバターの札）", async context =>
        {
            var selected = await SeedMemberOrderAsync(context);
            // アバターの札は、登録簿にあるアバター（アオイ）と無いアバターの両方を出す
            await SeedExtensionAvatarsAsync(context, new AvatarRegistryEntry { ItemId = "9900201", DisplayName = "ミナト", BoothName = "作り物のアバター「ミナト」" });
            await SeedExtensionValuesAsync(context, ExtensionTarget.Modification(selected)!);
            var main = await context.StartAsync();
            main.ShowModifications(
                ModificationHubLevel.Modification,
                new ModificationHubSelection(ModificationHubSelectionKind.Modification, selected));
            await UntilHubLoadedAsync(main);
            var root = context.MainWindow();
            await context.PresentAsync(root);

            await UntilModificationShownAsync(context, root);
            var detail = (ModificationViewModel)Look.View<ModificationView>(root)!.DataContext;
            await SceneContext.UntilAsync(() => detail.Members.Count == 3 && detail.Extensions.HasSections, "ほかのソフトの情報を読む");
            await context.SettleAsync();
            return new Shot(root);
        })
        {
            Width = 1280,
            Height = 2400,
        },

        new Scene("shop-extensions", "ショップの画面：ほかのソフトの情報（商品の一覧の後の一番下）", async context =>
        {
            var (shop, root) = await OpenShopAsync(context, count: 4, seed: async () =>
            {
                await SeedExtensionAvatarsAsync(context);
                await SeedExtensionValuesAsync(context, ExtensionTarget.Shop(FakeShopSubdomain)!);
            });
            await SceneContext.UntilAsync(() => shop.Extensions.HasSections, "ほかのソフトの情報を読む");
            await context.SettleAsync();
            await ScrollShopAsync(context, shop, root, ShopScrollPlace.Bottom, list: false);
            return new Shot(root);
        })
        {
            Width = 1280,
            Height = 1100,
        },

        new Scene("item-page-extensions-expanded", "商品ページ：ほかのソフトの情報（「ほか n 行」を押して表の全部の行を出した後）", async context =>
        {
            var item = await SeedExtensionsAsync(context, "9900702");
            var root = await OpenItemAsync(context, item);
            var screen = context.Screen<Chmonos.App.ViewModels.ItemViewModel>();
            await SceneContext.UntilAsync(() => screen.HasExtensionSections, "ほかのソフトの情報を読む");
            foreach (var table in screen.ExtensionSections.SelectMany(section => section.Groups).SelectMany(group => group.Rows).Select(row => row.Table))
            {
                table?.ToggleCommand.Execute(null);
            }

            await context.SettleAsync();
            return new Shot(root) { Focus = () => Look.View<ItemView>(root)?.FindName("ExtensionsAnchor") as FrameworkElement, FocusMargin = 8 };
        })
        {
            Height = 2400,
        },
    ];

    private static async Task<ItemRecord> SeedExtensionsAsync(SceneContext context, string id)
    {
        await SeedExtensionAvatarsAsync(context);
        var item = await context.Fake.ItemAsync(id, "作り物の衣装", images: 1);
        await SeedExtensionValuesAsync(context, ExtensionTarget.Item(id)!);
        return item;
    }

    /// <summary>ファイル3つの商品。1つ目だけに値（2つのソフト）を書く。</summary>
    private static async Task<(ItemRecord Item, string Hash)> SeedFileExtensionsAsync(SceneContext context)
    {
        await SeedExtensionAvatarsAsync(context);
        var files = new[] { "outfit_v1.0", "outfit_textures", "outfit_readme" }
            .Select(name => Fake.FileRecord(Fake.Zip($@"ライブラリ\{name}.zip", $"{name}.unitypackage")))
            .ToList();
        var item = await context.Fake.ItemAsync("9900703", "作り物の衣装（ファイルが3つ）", record => record with { Local = record.Local with { LocalFiles = files } });
        await SeedExtensionValuesAsync(context, ExtensionTarget.File(files[0].Hash)!);
        return (item, files[0].Hash);
    }

    private static Task SeedExtensionAvatarsAsync(SceneContext context, params AvatarRegistryEntry[] more)
        => context.Seed.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries = [new AvatarRegistryEntry { ItemId = "9800701", BoothName = "作り物のアバター「アオイ」", DisplayName = "アオイ", Category = "3Dキャラクター" }, .. more],
        });

    /// <summary>2つのソフトの値と宣言を、付け先に書く（商品・改変・ショップで同じ物）。</summary>
    private static async Task SeedExtensionValuesAsync(SceneContext context, ExtensionTarget target)
    {
        var repo = context.Seed.Extensions;

        static ExtensionField F(string key, string label, string type) => new() { Key = key, Label = label, Type = type };
        static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

        await repo.ChangeSchemaAsync("fitting-checker", _ => new ExtensionSchemaFile
        {
            Label = "作り物の試着チェッカー",
            Software = "fitting-checker",
            Fields =
            [
                F("testedOn", "試着したアバター", ExtensionFieldTypes.AvatarList),
                F("polyCount", "ポリゴン数", ExtensionFieldTypes.Number),
                F("size", "大きさ", ExtensionFieldTypes.Number) with { Unit = "MB" },
                F("checkedAt", "調べた日", ExtensionFieldTypes.Date),
                F("page", "結果のページ", ExtensionFieldTypes.Url),
                F("folder", "結果のフォルダ", ExtensionFieldTypes.Url),
                F("results", "試着の結果", ExtensionFieldTypes.Table) with
                {
                    Columns = [F("avatar", "アバター", ExtensionFieldTypes.AvatarList), F("fits", "合う", ExtensionFieldTypes.Bool), F("note", "メモ", ExtensionFieldTypes.Text)],
                },
            ],
            Hidden = [F("old", "古い欄", ExtensionFieldTypes.Text)],
        });
        var rows = string.Join(",", Enumerable.Range(0, 8).Select(i => i == 0
            ? "{\"avatar\":[\"9800701\"],\"fits\":true,\"note\":\"袖が少し長い\"}"
            : $"{{\"avatar\":[\"98007{10 + i}\"],\"fits\":{(i % 3 == 0 ? "false" : "true")}}}"));
        await repo.ChangeValuesAsync("fitting-checker", target, (_, _) => new ExtensionValueFile
        {
            Values = new(StringComparer.Ordinal)
            {
                ["testedOn"] = J("[\"9800701\",\"9800799\"]"),
                ["polyCount"] = J("70000"),
                ["size"] = J("12.5"),
                ["checkedAt"] = J("\"2026-11-27\""),
                // 長い URL（全体を出して折り返す）と手元のフォルダ（file:///）。2026-12-05
                ["page"] = J("\"https://www.example.com/results/9900701/fitting-report/2026-11-27/details?avatar=9800701&view=full\""),
                ["folder"] = J("\"file:///D:/作り物/試着の結果/9900701/\""),
                ["results"] = J($"[{rows}]"),
                ["old"] = J("\"出ない値\""),
            },
        });

        await repo.ChangeSchemaAsync("terms-note", _ => new ExtensionSchemaFile
        {
            Label = "作り物の規約メモ",
            Software = "terms-note",
            Fields =
            [
                F("license", "規約", ExtensionFieldTypes.Choice) with
                {
                    Group = "利用規約",
                    Options = [new ExtensionChoice { Value = "vn3", Label = "VN3ライセンス" }, new ExtensionChoice { Value = "own", Label = "独自の規約" }],
                },
                F("commercial", "商用で使える", ExtensionFieldTypes.Bool) with { Group = "利用規約" },
                F("modify", "改変して配れる", ExtensionFieldTypes.Bool) with { Group = "利用規約" },
                F("summary", "まとめ", ExtensionFieldTypes.Text),
                F("tags", "気になる点", ExtensionFieldTypes.TextList),
            ],
        });
        await repo.ChangeValuesAsync("terms-note", target, (_, _) => new ExtensionValueFile
        {
            Values = new(StringComparer.Ordinal)
            {
                ["license"] = J("\"vn3\""),
                ["commercial"] = J("true"),
                ["modify"] = J("false"),
                ["summary"] = J("\"作り物のまとめの文です。長い文は表示名の右で折り返します。\""),
                ["tags"] = J("[\"クレジット表記\",\"再配布\"]"),
            },
        });
    }
}

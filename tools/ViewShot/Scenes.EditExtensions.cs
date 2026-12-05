using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace ViewShot;

/// <summary>
/// 編集画面の「ほかのソフトの情報」（docs/spec/local-api-extensions.md「画面」）。直せる欄の部品（型ごと）・見るだけの行・
/// 入れられない値の知らせ・ぶつかりの窓。名前空間・欄・値は作り物
/// </summary>
internal static partial class Scenes
{
    private static IEnumerable<Scene> EditExtensionScenes =>
    [
        new Scene("edit-extensions", "編集画面：ほかのソフトの情報（直せる欄を型ごとの部品で・値の無い欄も・見るだけの行・ソフト2つ）", async context =>
        {
            var (edit, root) = await OpenEditExtensionsAsync(context, "9900711");
            return new Shot(root) { Focus = () => Look.View<EditView>(root)?.FindName("ExtensionsAnchor") as FrameworkElement, FocusMargin = 8 };
        })
        {
            Height = 2600,
        },

        new Scene("edit-extensions-refused", "編集画面：ほかのソフトの情報（範囲の外の数と読めない日付で「保存して次へ」を押し、欄の下に出した所）", async context =>
        {
            var (edit, root) = await OpenEditExtensionsAsync(context, "9900712");
            edit.ExtensionInputs.Single(input => input.Key == "score").Text = "12";
            edit.ExtensionInputs.Single(input => input.Key == "triedAt").Text = "そのうち";
            edit.SaveAndNextCommand.Execute(null);
            await SceneContext.UntilAsync(() => edit.ExtensionInputs.Any(input => input.Notice.HasText), "欄の下の知らせ");
            await context.SettleAsync();
            return new Shot(root) { Focus = () => Look.View<EditView>(root)?.FindName("ExtensionsAnchor") as FrameworkElement, FocusMargin = 60 };
        })
        {
            Height = 2600,
        },

        new Scene("edit-extensions-url-suggest", "編集画面：URL の欄の候補（よく使う始まりを件数の順・使ったURLを最近の順。左から：空の欄／始まりを選んだ後）", _ =>
        {
            // 作り物：同じ置き場の商品ページ 5 件と、ほかの置き場・手元のフォルダ。並びは本物の ExtensionUrlSuggestions と Arrange の答え
            var uses = new Dictionary<string, ExtensionUrlUse>(StringComparer.Ordinal);
            string[] urls =
            [
                "https://shop.example.com/ja/items/1000001", "https://shop.example.com/ja/items/1000002", "https://shop.example.com/ja/items/1000003",
                "https://shop.example.com/ja/items/1000004", "https://other.example.net/report/a", "https://other.example.net/report/b",
                "file:///D:/作り物/試着の結果/9900701/", "https://shop.example.com/ja/items/1000005",
            ];
            for (var i = 0; i < urls.Length; i++)
            {
                uses[(9_900_800 + i).ToString()] = new ExtensionUrlUse(urls[i], i);
            }

            var suggestions = ExtensionUrlSuggestions.Build(uses);
            var host = new StackPanel { Orientation = Orientation.Horizontal };
            host.Children.Add(SuggestPanel("空の欄を押す", suggestions.Entries, string.Empty, suggestions.Info, ExtensionUrlSuggestions.Headings,
                width: 360, matcher: suggestions.Match, trimMiddle: true, withIcons: false, keepsOrder: true,
                maxRowsPerGroup: [ExtensionUrlSuggestions.ShownHeads, ExtensionUrlSuggestions.ShownUrls], selectsFirst: false));
            host.Children.Add(SuggestPanel("「https://shop.example.com/」を選んだ後", suggestions.Entries, "https://shop.example.com/", suggestions.Info,
                ExtensionUrlSuggestions.Headings, width: 360, matcher: suggestions.Match, trimMiddle: true, withIcons: false, keepsOrder: true,
                maxRowsPerGroup: [ExtensionUrlSuggestions.ShownHeads, ExtensionUrlSuggestions.ShownUrls], selectsFirst: false));
            return Task.FromResult(new Shot(SceneContext.OnSurface(host, 20)));
        })
        {
            Width = null,
            Height = null,
        },

        DialogScene("edit-extensions-conflict", "窓：ほかのソフトの情報のぶつかり（2つの欄。自分の値で保存・ソフトの値を残す・キャンセル）", _ =>
        {
            var labels = AvatarSuggestionText.Labels([("9800701", "アオイ")], showIds: false);
            var note = new ExtensionFieldInput("fitting-checker", new ExtensionField { Key = "memo", Label = "ひとこと", Type = ExtensionFieldTypes.Text, Editable = true }, null, labels, []);
            var avatars = new ExtensionFieldInput("fitting-checker", new ExtensionField { Key = "testedOn", Label = "試着したアバター", Type = ExtensionFieldTypes.AvatarList, Editable = true }, null, labels, []);
            var request = EditViewModel.ConflictQuestion(
                [
                    new ExtensionEditConflict("fitting-checker", "memo", J("\"袖が長い\""), J("\"袖が少し長い\""), J("\"袖を詰めれば合う\"")),
                    new ExtensionEditConflict("fitting-checker", "testedOn", null, J("[\"9800701\"]"), J("[\"9800701\",\"9800799\"]")),
                ],
                [note, avatars],
                new Dictionary<string, string> { ["fitting-checker"] = "作り物の試着チェッカー" },
                id => id == "9800701" ? "アオイ" : null);
            return Task.FromResult(NewChoice(request.Title, request.Question, request.Detail, request.First, request.Second, request.Third));
        }),
    ];

    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static async Task<(EditViewModel Edit, FrameworkElement Root)> OpenEditExtensionsAsync(SceneContext context, string id)
    {
        await SeedExtensionAvatarsAsync(context);
        var item = await context.Fake.ItemAsync(id, "作り物の衣装（ほかのソフトの情報の確かめ）", images: 1);
        var target = ExtensionTarget.Item(id)!;
        var repo = context.Seed.Extensions;

        static ExtensionField E(string key, string label, string type) => new() { Key = key, Label = label, Type = type, Editable = true };
        static ExtensionField F(string key, string label, string type) => new() { Key = key, Label = label, Type = type };

        await repo.ChangeSchemaAsync("fitting-checker", _ => new ExtensionSchemaFile
        {
            Label = "作り物の試着チェッカー",
            Software = "fitting-checker",
            Fields =
            [
                E("memo", "ひとこと", ExtensionFieldTypes.Text),
                E("score", "合い具合", ExtensionFieldTypes.Number) with { Min = 0, Max = 10, Unit = "点" },
                E("triedAt", "試した日", ExtensionFieldTypes.Date),
                E("ok", "確認済み", ExtensionFieldTypes.Bool) with { Group = "確認" },
                E("state", "状態", ExtensionFieldTypes.Choice) with
                {
                    Group = "確認",
                    Options = [new ExtensionChoice { Value = "fit", Label = "合う" }, new ExtensionChoice { Value = "fix", Label = "直せば合う" }, new ExtensionChoice { Value = "no", Label = "合わない" }],
                },
                E("testedOn", "試着したアバター", ExtensionFieldTypes.AvatarList),
                E("words", "気になる点", ExtensionFieldTypes.TextList),
                E("page", "結果のページ", ExtensionFieldTypes.Url),
                F("polyCount", "ポリゴン数", ExtensionFieldTypes.Number),
            ],
        });
        await repo.ChangeValuesAsync("fitting-checker", target, (_, _) => new ExtensionValueFile
        {
            Values = new(StringComparer.Ordinal)
            {
                ["memo"] = J("\"袖が少し長い\""),
                ["score"] = J("8"),
                ["state"] = J("\"fix\""),
                ["testedOn"] = J("[\"9800701\",\"9800799\"]"),
                ["polyCount"] = J("70000"),
            },
        });

        // 値の無いソフト（直せる欄だけ宣言してある）。編集画面では入れる所として節を出す
        await repo.ChangeSchemaAsync("rating-note", _ => new ExtensionSchemaFile
        {
            Label = "作り物の評価メモ",
            Software = "rating-note",
            Fields = [E("stars", "評価", ExtensionFieldTypes.Number) with { Min = 1, Max = 5 }, F("count", "見た回数", ExtensionFieldTypes.Number)],
        });

        var main = await context.StartAsync();
        await main.ShowEditAsync([item.Id]);
        var edit = context.Screen<EditViewModel>();
        await SceneContext.UntilAsync(() => edit.HasExtensionSections, "ほかのソフトの情報を読む");
        var root = context.MainWindow();
        await context.PresentAsync(root);
        return (edit, root);
    }
}

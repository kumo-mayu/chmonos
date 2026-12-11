using System.IO;
using Chmonos.Api;
using Chmonos.Query;
using Chmonos.App.ViewModels;

namespace ViewShot;

/// <summary>
/// プラグインが足した項目（plan 44 の②・docs/spec/plugins-menu.md）：許し直しの窓・複数選択の帯の「プラグイン ▾」・押した後の下の帯・
/// 商品ページの「プラグイン ▾」。右クリックのメニューそのものは台で描けないので、中身は試験（ApiPluginMenuTests）で見る。名前・ID は作り物
/// </summary>
internal static partial class Scenes
{
    private static IEnumerable<Scene> PluginScenes =>
    [
        new Scene("plugin-menu-approval", "メニューの項目の許可の窓：宣言を変えた（追加1・変わる1・なくなる1）・長い exe のパス・あと1回拒否すると止める", context =>
        {
            var change = new PluginMenuChange(
                [new PluginMenuLine("preview", "衣装をプレビュー", null, ["item", "selection"], ["name", "files", "unityPackages", "avatars"], null)],
                [new PluginMenuLine("csv", "CSV", "書き出す", ["selection"], ["name"], null)],
                [new PluginMenuLine("old", "古い書き出し", null, ["item"], [], null)]);
            var model = new PluginMenuApprovalViewModel(new PluginMenuRequestInfo(
                "作り物のプレビュー",
                @"C:\Users\Example\AppData\Local\Programs\VeryLongFolderNameWithoutAnySpaces\SamplePreview\SamplePreview.exe",
                null, change, IsFirst: false, RefusalsLeft: 1));
            var window = new Chmonos.App.Views.PluginMenuApprovalDialog(model, owner: null);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        // 上限いっぱい（32個）の最初の宣言：並びだけが縦に送られ、窓が画面からはみ出さないか
        new Scene("plugin-menu-approval-many", "メニューの項目の許可の窓：最初の宣言で上限いっぱいの32個（並びだけ送る）", context =>
        {
            var added = Enumerable.Range(1, PluginMenus.MaxItems)
                .Select(index => new PluginMenuLine($"a{index}", $"作り物の操作 {index}", index % 4 == 0 ? "まとめ" : null, ["item"], ["name"], null))
                .ToList();
            var model = new PluginMenuApprovalViewModel(new PluginMenuRequestInfo(
                "作り物の道具", null, "http://localhost:5173", new PluginMenuChange(added, [], []), IsFirst: true));
            var window = new Chmonos.App.Views.PluginMenuApprovalDialog(model, owner: null);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        // 押した時に聞く窓（docs/spec/plugin-menu-ask.md）：選ぶ一覧・文字・数・選択肢を1枚に。暗い色は --theme dark で撮る
        new Scene("plugin-ask", "押した時に聞く窓：unitypackage（zip の名前つき）・文字・数・選択肢", context =>
        {
            var package = new PluginMenuAskRef("pkg", PluginMenuAsks.UnityPackage, null);
            using var size = System.Text.Json.JsonDocument.Parse("1");
            var plan = new PluginAskPlan(
            [
                new PluginAskQuestion(package,
                [
                    new PluginAskCandidate("a", "作り物の上着_本体.unitypackage", "作り物の上着_v1.2.zip", null),
                    new PluginAskCandidate("b", "作り物の上着_追加カラー.unitypackage", "作り物の上着_v1.2.zip", null),
                    new PluginAskCandidate("c", "作り物の上着_素体別.unitypackage", "素体別", null),
                ]),
                new PluginAskQuestion(new PluginMenuAskRef("memo", PluginMenuAsks.Text, "メモ", MaxLength: 40), []),
                new PluginAskQuestion(new PluginMenuAskRef("scale", PluginMenuAsks.Number, "大きさ", Min: 0.5, Max: 2, Default: size.RootElement.Clone()), []),
                new PluginAskQuestion(new PluginMenuAskRef("pose", PluginMenuAsks.Choice, "ポーズ", Options: ["立ち", "座り", "寝そべり"]), []),
            ], new Dictionary<string, string>());
            var model = new PluginAskDialogViewModel("作り物の試着", "衣装を試着", plan);
            var list = (PluginAskListField)model.Fields[0];
            list.Selected = list.Options[1];
            var window = new Chmonos.App.Views.PluginAskDialog(model);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        new Scene("plugin-ask-image", "押した時に聞く窓：商品の画像から1枚（縮めた絵の並び）", context =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "viewshot-plugin-ask");
            Directory.CreateDirectory(directory);
            var candidates = Enumerable.Range(1, 7).Select(index =>
            {
                var name = $"image-{index}.png";
                Fake.Image(directory, name, $"ask{index}", 320, index % 3 == 0 ? 200 : 320);
                return new PluginAskCandidate(name, index == 2 ? "とても長い説明の付いた作り物の画像の名前です" : name, null, Path.Combine(directory, name));
            }).ToList();
            var plan = new PluginAskPlan([new PluginAskQuestion(new PluginMenuAskRef("shot", PluginMenuAsks.Image, "背景にする画像"), candidates)], new Dictionary<string, string>());
            var model = new PluginAskDialogViewModel("作り物の背景合成", "背景に使う", plan);
            ((PluginAskListField)model.Fields[0]).Selected = ((PluginAskListField)model.Fields[0]).Options[2];
            var window = new Chmonos.App.Views.PluginAskDialog(model);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        new Scene("plugin-ask-long", "押した時に聞く窓：長い名前（40字の見出し・長い候補・長いソフト名）と、範囲外の数の注意・OK を押せない", context =>
        {
            var longLabel = new string('長', 30) + "い見出しの作り物の名前です";
            var plan = new PluginAskPlan(
            [
                new PluginAskQuestion(new PluginMenuAskRef("file", PluginMenuAsks.File, longLabel[..40]),
                [
                    new PluginAskCandidate("h1", "VeryLongFileNameWithoutAnySpaces_ForTestingTheTrimmingOfRows_Version2.zip", null, null),
                    new PluginAskCandidate("h2", "作り物の短い名前.zip", null, null),
                ]),
                new PluginAskQuestion(new PluginMenuAskRef("count", PluginMenuAsks.Number, "数", Min: 1, Max: 10, Integer: true), []),
            ], new Dictionary<string, string>());
            var model = new PluginAskDialogViewModel("とても長い名前の作り物のソフトウェアの試験用の名前", "長い項目の名前の作り物の操作", plan);
            ((PluginAskNumberField)model.Fields[1]).Text = "12";
            var window = new Chmonos.App.Views.PluginAskDialog(model);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        new Scene("plugin-selection-bar", "複数選択の帯：「プラグイン ▾」が1つ・下の帯に「送りました」", async context =>
        {
            await SeedLibraryAsync(context, count: 4);
            var main = await context.StartAsync();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => main.Search.TotalCount == 4, "商品を読み終える");
            foreach (var card in main.Search.ListItems.Take(2))
            {
                card.IsSelected = true;
            }

            main.PluginMenus.Preview(hasItemMenus: true, hasSelectionMenus: true, "作り物のプレビューに送りました。");
            await context.SettleAsync();
            return new Shot(root);
        }),

        new Scene("plugin-notice-failed", "下の帯：ソフトがうまくいかなかったと返した（注意の色）", async context =>
        {
            await SeedLibraryAsync(context, count: 2);
            var main = await context.StartAsync();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => main.Search.TotalCount == 2, "商品を読み終える");
            main.PluginMenus.Preview(hasItemMenus: true, hasSelectionMenus: true, "作り物のプレビュー：プレビューを開けませんでした。Unityのバージョンを確かめてください。", failed: true);
            await context.SettleAsync();
            return new Shot(root);
        }),

        new Scene("plugin-item-page", "商品ページの上の帯：「プラグイン ▾」", async context =>
        {
            await SeedLibraryAsync(context, count: 1);
            var main = await context.StartAsync();
            var item = await context.Seed.Items.LoadAsync("9900301") ?? throw new InvalidOperationException("作り物の商品が読めません。");
            main.ShowItem(item);
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await context.SettleAsync();

            // 係を作った時の見直し（画面のスレッドへ渡した物）が済んでから出す
            main.PluginMenus.Preview(hasItemMenus: true, hasSelectionMenus: false);
            await context.SettleAsync();
            return new Shot(root);
        }),
    ];
}

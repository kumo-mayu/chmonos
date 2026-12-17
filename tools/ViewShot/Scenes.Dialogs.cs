using Chmonos.Core.Services;
using System.Windows;
using System.Windows.Controls;

namespace ViewShot;

internal static partial class Scenes
{
    // 小窓は中身の大きさで描く（窓の題の帯と枠は Windows が描くので、この台では出ない）
    private static IEnumerable<Scene> Dialogs =>
    [
        Notice(
            "notice-okcancel-long",
            "確認の窓：OK／キャンセル・長い本文（折り返しと、既定がキャンセルのときのボタン）",
            "統合しますか",
            "「かわいい」を「可愛い」に統合します。「かわいい」が付いている 128 件の商品は、すべて「可愛い」に付け替わります。\n\n"
            + "小分類の「ふわふわ」「もこもこ」「ゆるい」は、同じ名前の小分類があればそこへ、無ければ「可愛い」の下へ移ります。\n\n"
            + "統合すると元に戻せません。",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question,
            MessageBoxResult.Cancel,
            new NoticeLabels("統合する")),

        Notice(
            "notice-yesno-warning",
            "確認の窓：はい／いいえ・警告の印・空白の無い長いパス",
            "保存先が見つかりません",
            "データの保存先が見つかりません。\n\n"
            + @"E:\VeryLongFolderNameWithoutAnySpaces\AnotherVeryLongFolderNameWithoutAnySpaces\Chmonos\data" + "\n\n"
            + "外付けドライブを外している場合は、つないでからもう一度開いてください。\n\n"
            + "「既定の場所で開く」\n%LOCALAPPDATA% で開きます。保存先の設定はそちらに変わります。\n\n"
            + "「終了する」\nつなぎ直してから開き直せます。",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No,
            new NoticeLabels("既定の場所で開く", "終了する", EscapeIsNo: true)),

        Notice(
            "notice-error-short",
            "知らせの窓：OK だけ・エラーの印・短い本文（最小の幅）",
            "Chmonos",
            "送るのを中止しました。",
            MessageBoxButton.OK,
            MessageBoxImage.Error),

        // どこを探すかの窓（見つからない・移動の点検 11-A）。監視フォルダ2つと、この回だけ足した長いパス1つ（1つは外してある）
        new Scene("missing-search-scope-dialog", "見つからないファイルを探す窓：監視フォルダ2つ・今回だけ足した長いパス・1つはチェックを外した", context =>
        {
            var model = new Chmonos.App.ViewModels.MissingSearchScopeViewModel([@"D:\Booth\downloads", @"E:\Assets"]);
            model.AddFolders([@"F:\VeryLongFolderNameWithoutAnySpaces\AnotherVeryLongFolderName\moved-assets"]);
            model.Rows[1].IsChecked = false;
            var window = new Chmonos.App.Views.MissingSearchScopeDialog(model);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        // 設定を既定に戻す確認の窓（既定はチェックがオン）。通知の保管の容量だけ残すチェック付き
        new Scene("reset-settings-dialog", "設定を既定に戻す窓：通知の保管の容量を残すチェック（既定はオン）・既定のボタンはキャンセル", context =>
        {
            var window = new Chmonos.App.Views.ResetSettingsDialog(new Chmonos.App.ViewModels.ResetSettingsDialogViewModel());
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        // ソフトが API の許しを求めてきた窓。長いパス・ブラウザのオリジン・前に許したソフト・変更3つのうち1つを外した
        new Scene("api-client-approval", "APIの利用の許可の窓：長い exe のパス・オリジン・前に許可したソフト・求められた変更3つ（1つ外した）・知らせる操作", context =>
        {
            var model = new Chmonos.App.ViewModels.ApiClientApprovalViewModel(new Chmonos.Api.ApiClientRequestInfo(
                "作り物の整理ツール",
                @"C:\Users\Example\AppData\Local\Programs\VeryLongFolderNameWithoutAnySpaces\SampleOrganizer\SampleOrganizer.exe",
                "http://localhost:5173",
                [Chmonos.Core.Models.ApiScopes.Edit, Chmonos.Core.Models.ApiScopes.Organize, Chmonos.Core.Models.ApiScopes.Unity, .. Chmonos.Core.Models.ApiScopes.Watches],
                Replaces: true));
            model.Scopes[1].IsChecked = false;
            var window = new Chmonos.App.Views.ApiClientApprovalDialog(model, owner: null);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        // 詳細を開いた姿（長い exe のパスとオリジンは詳細に入る）
        new Scene("api-client-approval-details", "APIの利用の許可の窓：長い exe のパス・オリジン（詳細を開いた）", context =>
        {
            var model = new Chmonos.App.ViewModels.ApiClientApprovalViewModel(new Chmonos.Api.ApiClientRequestInfo(
                "作り物の整理ツール",
                @"C:\Users\Example\AppData\Local\Programs\VeryLongFolderNameWithoutAnySpaces\SampleOrganizer\SampleOrganizer.exe",
                "http://localhost:5173",
                [Chmonos.Core.Models.ApiScopes.Edit],
                Replaces: false, Namespace: "sample-organizer"));
            var window = new Chmonos.App.Views.ApiClientApprovalDialog(model, owner: null);
            ((System.Windows.Controls.Expander)window.FindName("Details")).IsExpanded = true;
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        // exe を確かめられず、変更を求めていない（読み取りだけ）。2回拒否されていて、次の拒否で止まる
        new Scene("api-client-approval-readonly", "APIの利用の許可の窓：exe を確かめられなかった・読み取りだけ・あと1回拒否すると止める", context =>
        {
            var model = new Chmonos.App.ViewModels.ApiClientApprovalViewModel(new Chmonos.Api.ApiClientRequestInfo(
                "読むだけの道具", null, null, [], Replaces: false, RefusalsLeft: 1));
            var window = new Chmonos.App.Views.ApiClientApprovalDialog(model, owner: null);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        // 名前が同じで場所の違う前のソフトがある。前と今の場所を並べ、置き換えか別のソフトかを選ぶ
        new Scene("api-client-approval-same-name", "APIの利用の許可の窓：同じ名前で場所の違う前のソフトが1つ", context =>
        {
            var model = new Chmonos.App.ViewModels.ApiClientApprovalViewModel(new Chmonos.Api.ApiClientRequestInfo(
                "作り物の整理ツール",
                @"C:\Users\Example\AppData\Local\Programs\SampleOrganizer\venv-2\Scripts\python.exe",
                null,
                [Chmonos.Core.Models.ApiScopes.Edit],
                Replaces: false,
                SameName: [new("old", "作り物の整理ツール", @"C:\Users\Example\AppData\Local\Programs\SampleOrganizer\venv\Scripts\python.exe")]));
            var window = new Chmonos.App.Views.ApiClientApprovalDialog(model, owner: null);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        // 前のソフトが2つ（前に「別のソフトとして許可」した行がある）。置き換えるソフトを選ぶ
        new Scene("api-client-approval-same-name-many", "APIの利用の許可の窓：同じ名前で場所の違う前のソフトが2つ", context =>
        {
            var model = new Chmonos.App.ViewModels.ApiClientApprovalViewModel(new Chmonos.Api.ApiClientRequestInfo(
                "作り物の整理ツール",
                @"C:\Program Files\Unity\Hub\Editor\2022.3.22f1\Editor\Unity.exe",
                null,
                [Chmonos.Core.Models.ApiScopes.Edit, Chmonos.Core.Models.ApiScopes.Unity],
                Replaces: false,
                SameName:
                [
                    new("first", "作り物の整理ツール", @"C:\Program Files\Unity\Hub\Editor\2022.3.6f1\Editor\Unity.exe"),
                    new("second", "作り物の整理ツール 2", @"C:\Users\Example\AppData\Local\Programs\SampleOrganizer\SampleOrganizer.exe"),
                ]));
            var window = new Chmonos.App.Views.ApiClientApprovalDialog(model, owner: null);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        // 名前空間を名乗った普通の求め（知らせなし。ソフトの情報の置き場の行だけ）
        NamespaceApproval("api-client-approval-namespace", "APIの利用の許可の窓：名前空間を名乗った普通の求め", new Chmonos.Api.ApiClientRequestInfo(
            "作り物の着せ替え確認", @"C:\Users\Example\AppData\Local\Programs\SampleChecker\SampleChecker.exe", null,
            [], Replaces: true, Namespace: "outfit-checker",
            Claim: Chmonos.Api.NamespaceClaimState.Free)),

        // 場合1：同じ名前のソフトが exe の場所を変えて求め直した
        NamespaceApproval("api-client-approval-moved", "APIの利用の許可の窓：同じソフトが実行ファイルの場所を変えて求め直した", new Chmonos.Api.ApiClientRequestInfo(
            "作り物の着せ替え確認", @"D:\Tools\SampleChecker-2.0\SampleChecker.exe", null,
            [], Replaces: false, Namespace: "outfit-checker",
            Claim: new Chmonos.Api.NamespaceClaimState(Chmonos.Api.NamespaceClaim.Moved, new Chmonos.Api.ApiClientRowStamp("row", "extensions"), new Chmonos.Core.Models.ApiNamespaceOwner
            {
                Namespace = "outfit-checker",
                Name = "作り物の着せ替え確認",
                ExePath = @"C:\Users\Example\AppData\Local\Programs\SampleChecker\SampleChecker.exe",
            }))),

        // 場合2：許しを取り消した後に情報が残る名前空間を、前の持ち主と違うソフトが名乗った
        NamespaceApproval("api-client-approval-left", "APIの利用の許可の窓：取り消した前のソフトの情報が残る置き場を、別のソフトが名乗った", new Chmonos.Api.ApiClientRequestInfo(
            "別の作り物", @"C:\Users\Example\AppData\Local\Programs\OtherTool\OtherTool.exe", null,
            [Chmonos.Core.Models.ApiScopes.Edit], Replaces: false, Namespace: "outfit-checker",
            Claim: new Chmonos.Api.NamespaceClaimState(Chmonos.Api.NamespaceClaim.Left, Owner: new Chmonos.Core.Models.ApiNamespaceOwner
            {
                Namespace = "outfit-checker",
                Name = "作り物の着せ替え確認",
                ExePath = @"C:\Users\Example\AppData\Local\Programs\SampleChecker\SampleChecker.exe",
                ReleasedAt = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.FromHours(9)),
            }),
            NamespaceEntries: 128)),

        // 場合2で、前の持ち主の記録が無い（別の PC から戻した）。exe も引けなかった
        NamespaceApproval("api-client-approval-left-unknown", "APIの利用の許可の窓：情報の残る置き場の前のソフトが分からない", new Chmonos.Api.ApiClientRequestInfo(
            "別の作り物", null, null, [], Replaces: false, Namespace: "outfit-checker",
            Claim: new Chmonos.Api.NamespaceClaimState(Chmonos.Api.NamespaceClaim.Left), NamespaceEntries: 3)),

        // 場合1のブラウザのページ：オリジンが変わった
        NamespaceApproval("api-client-approval-moved-browser", "APIの利用の許可の窓：ブラウザのページがオリジンを変えて求め直した", new Chmonos.Api.ApiClientRequestInfo(
            "作り物のページ", @"C:\Program Files\Browser\browser.exe", "http://localhost:5174",
            [], Replaces: false, Namespace: "outfit-page",
            Claim: new Chmonos.Api.NamespaceClaimState(Chmonos.Api.NamespaceClaim.Moved, new Chmonos.Api.ApiClientRowStamp("row", "extensions"), new Chmonos.Core.Models.ApiNamespaceOwner
            {
                Namespace = "outfit-page",
                Name = "作り物のページ",
                ExePath = @"C:\Program Files\Browser\browser.exe",
                Origin = "http://localhost:5173",
            }))),

        new Scene("missing-search-scope-empty", "見つからないファイルを探す窓：監視フォルダが無い（空の文・「探す」が押せない理由）", context =>
        {
            var model = new Chmonos.App.ViewModels.MissingSearchScopeViewModel([]);
            var window = new Chmonos.App.Views.MissingSearchScopeDialog(model);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },
    ];

    private static Scene NamespaceApproval(string name, string title, Chmonos.Api.ApiClientRequestInfo request)
        => new(name, title, context =>
        {
            var window = new Chmonos.App.Views.ApiClientApprovalDialog(new Chmonos.App.ViewModels.ApiClientApprovalViewModel(request), owner: null);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        };

    private static Scene Notice(
        string name, string title, string caption, string text, MessageBoxButton button, MessageBoxImage icon,
        MessageBoxResult defaultResult = MessageBoxResult.None, NoticeLabels? labels = null)
        => new(name, title, context =>
        {
            var window = Backdoor.NewNotice(text, caption, button, icon, defaultResult, labels);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        };

    private static IEnumerable<Scene> Parts =>
    [
        new Scene("calendar", "カレンダー（検索の日付の絞り込み）：月の表示と年の表示", context =>
        {
            // 日付は決め打ち。今日を使うと、日が変わるたびに前後の比べで差が出る
            var day = new DateTime(2026, 9, 17);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var mode in new[] { CalendarMode.Month, CalendarMode.Year })
            {
                row.Children.Add(new Calendar
                {
                    DisplayMode = mode,
                    DisplayDate = day,
                    SelectedDate = day.AddDays(3),
                    Margin = new Thickness(0, 0, 16, 0),
                });
            }

            return Task.FromResult(new Shot(SceneContext.OnSurface(row)));
        })
        {
            Width = null,
            Height = null,
        },

        // 名前の最初の「_」が画面から消えるかを、絵で確かめる場面。
        // 型の ContentPresenter が RecognizesAccessKey="True" を持つ部品は、中身が文字のとき、最初の「_」をアクセスキーの印として食べる。
        // 左に部品の種類、右に同じ文字「tag_name_01」を中身に渡した部品。右の字が「tagname_01」になっていれば消えている。
        // アプリの型からはこの指定を全部外したので、今はどの部品でも消えないのが正しい（同日に直した。型に付け直すとここで分かる）
        new Scene("underscore-in-names", "名前の「_」：中身が文字の部品に「tag_name_01」を渡したとき、どの部品で最初の「_」が消えるか", context =>
        {
            const string Name = "tag_name_01";
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });

            void Row(string kind, FrameworkElement part)
            {
                var index = grid.RowDefinitions.Count;
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var label = new TextBlock { Text = kind, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 12, 6) };
                part.HorizontalAlignment = HorizontalAlignment.Left;
                part.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetRow(label, index);
                Grid.SetRow(part, index);
                Grid.SetColumn(part, 1);
                grid.Children.Add(label);
                grid.Children.Add(part);
            }

            Row("文字（TextBlock）＝見本", new TextBlock { Text = Name });
            Row("ボタン", new Button { Content = Name });
            Row("チェック", new CheckBox { Content = Name });
            Row("ラジオ", new RadioButton { Content = Name });
            Row("切り替えのボタン（ToggleButton）", new System.Windows.Controls.Primitives.ToggleButton { Content = Name });
            Row("畳む欄の見出し（Expander）", new Expander { Header = Name });
            // 三角の畳む欄の見た目は、管理の画面の資源に置いてある
            var manage = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Chmonos;component/Views/ManageResources.xaml"),
            };
            Row("畳む欄の見出し（三角の Expander）", new Expander { Header = Name, Style = (Style)manage["TriangleExpander"] });

            var menu = new Menu { Background = System.Windows.Media.Brushes.Transparent };
            menu.Items.Add(new MenuItem { Header = Name });
            Row("メニューの項目", menu);

            var list = new ListView { Width = 240, Height = 34, BorderThickness = new Thickness(0) };
            var view = new GridView();
            view.Columns.Add(new GridViewColumn { Header = Name, Width = 200 });
            list.View = view;
            Row("リストの列の見出し", list);

            var combo = new ComboBox { Width = 200 };
            combo.Items.Add(Name);
            combo.SelectedIndex = 0;
            Row("選ぶ欄（ComboBox）", combo);

            var box = new ListBox { BorderThickness = new Thickness(0) };
            box.Items.Add(new ListBoxItem { Content = Name });
            Row("一覧の行（ListBoxItem）", box);

            // チェックの中に文字の部品を入れる形（このアプリの大半のチェックはこの形）
            Row("チェック（中に TextBlock）", new CheckBox { Content = new TextBlock { Text = Name } });

            return Task.FromResult(new Shot(SceneContext.OnSurface(grid)));
        })
        {
            Width = null,
            Height = null,
        },

        // 実際の窓（属性の統合・小分類の移動）は Scenes.Catalog.cs で描く（先に出さない主の窓を作っておく。PrepareDialogOwner）。
        // この2つの窓のラジオは、上の「ラジオ」と同じ型に、名前入りの文字を中身として渡している
    ];
}

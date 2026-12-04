using System.Windows.Controls;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;

namespace ViewShot;

internal static partial class Scenes
{
    // 設定の画面は縦に長い。全体を1枚に収める高さにして、直す前と後で「ほかの欄が変わっていないか」を丸ごと比べられるようにする。
    // 高さを中身に合わせる（null）と、除外を全部並べていた頃の画面は 5,000 件で十数万 px になり描けない
    private const double SettingsHeight = 3000;

    private static IEnumerable<Scene> Settings =>
    [
        SettingsExcluded("settings-excluded-none", "設定の全体：管理対象から除外したファイルが 0 件", count: 0, open: false),
        SettingsExcluded("settings-excluded-few", "設定の全体：除外したファイルが 3 件・欄は閉じた形", count: 3, open: false),
        SettingsExcluded("settings-excluded-many", "設定の全体：除外したファイルが 5,000 件・欄は閉じた形", count: 5000, open: false),
        SettingsExcluded("settings-excluded-few-open", "設定の「隠したもの」：除外したファイルが 3 件・欄を開いた形", count: 3, open: true),
        SettingsExcluded("settings-excluded-many-open", "設定の「隠したもの」：除外したファイルが 5,000 件・欄を開いた形（一覧の中だけが流れる）", count: 5000, open: true),
        ResolveExclusionDialog("resolve-exclusion-dialog", "未確定の「除外の解除…」の窓：除外が 5,000 件・2件を選んだ形（一覧の中だけが流れる）", query: null),
        ResolveExclusionDialog("resolve-exclusion-dialog-search", "未確定の「除外の解除…」の窓：探す欄に入れて絞った形", query: "0001"),
        SettingsLongPaths(),
        SettingsSortDividers("settings-sort-dividers-on", "設定の「一覧と検索」：区切りの設定が入", parent: true),
        SettingsSortDividers("settings-sort-dividers-off", "設定の「一覧と検索」：区切りの設定が切", parent: false),
        SettingsStore("settings-store-blocked", "設定の保存先：ほかの長い作業（対応アバターの検出）の間は、場所を変える・書き出し・戻すが押せず、理由の1行が出る", main =>
            main.BeginLongJob("対応アバターを検出しています", "この間、アバターの編集と取り込みの検出は待たされます", new CancellationTokenSource())),
        SettingsStore("settings-backup-exported", "設定の保存先：設定の画面で書き出しが終わった（データの欄のボタンの下に結果・横にエクスプローラで開く）", main =>
        {
            main.BeginStoreJob(StoreJobKind.Export, "バックアップを書き出しています…");
            main.EndStoreJob(new StoreJobOutcome("バックアップに 5,678 ファイル（1.2 GB）を書き出しました。", @"D:\作り物\Chmonos-backup-20261001-1200.zip"));
        }),
        SettingsReset("settings-reset-all", "設定の「データ」：すべての設定を既定に戻すボタン（確かめの窓は「キャンセル」で閉じた。窓の文は結果に出る）", done: false),
        SettingsReset("settings-reset-all-done", "設定：すべての設定を既定に戻した後（値が既定へ戻り、ボタンの下に結果の1行が出る）", done: true),
        SettingsNotes("settings-notes-before", "設定：操作の知らせが出る前（出る場所は前もって空けてある）", shown: false),
        SettingsNotes("settings-notes-after", "設定：知らせが出た後（欄の下・ボタンの下・見出しの横。ほかの物は動かない）", shown: true),
        SettingsApi(),
        SettingsApiMenu(),
        SettingsApiLaunch(),
        SettingsApiAiShow(),
        SettingsApiExtensions(),
        SettingsFolderLayouts(),
        SettingsFileOrder(),
        SettingsUnityNotice("settings-unity-notice-on", "設定の「操作」の Unity：確認を切り、結果をWindowsの通知で知らせる形", notify: true),
        SettingsUnityNotice("settings-unity-notice-off", "設定の「操作」の Unity：結果を知らせない形（知らせ方は押せず薄い・値は残る）", notify: false),
        SettingsHiddenItems("settings-hidden-cards", "設定の「隠したもの」：非表示にした商品を検索と同じカードで出した形（右下に大きさのつまみ）", list: false),
        SettingsHiddenItems("settings-hidden-list", "設定の「隠したもの」：非表示にした商品をリストで出した形", list: true),
        SettingsSection("settings-display-groups", "設定の「表示」：共通（色・大きさ・幅 ─ R-18・消えた画像）と、小見出し「対応アバター」", "表示"),
        SettingsSearch("settings-search-hit", "設定の探す欄：「共通素体」で探して、当たった項目と節だけを開いた形", "共通素体"),
        SettingsSearch("settings-search-none", "設定の探す欄：当たる設定が無いときの1行", "ぜったいにない言葉"),
        SettingsSearch("settings-search-empty", "設定の探す欄：空のまま（探す前の形）", ""),
        SettingsSearchNested(),
        SettingsModification(),
        SettingsSection("settings-about-links","設定の「Chmonos（クモノス）について」：GitHub・マニュアル・辞書の出典のリンク", "Chmonos（クモノス）について"),
        SettingsSection("settings-folders-collapsed", "設定の「取り込みと取得」：取り込み元の履歴は既定で畳み、「フォルダを追加」は見出しのすぐ右", "取り込み元の履歴"),
    ];

    /// <summary>設定の探す欄（U1）。<paramref name="query"/> を打った後の形。空なら探す前の形。</summary>
    private static Scene SettingsSearch(string name, string description, string query)
        => new(name, description, async context =>
        {
            var main = await context.StartAsync();
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading, "設定を読み終わる");
            settings.SearchText = query;
            await context.SettleAsync();
            return new Shot(root);
        });

    /// <summary>設定の節ひとつを撮る。<paramref name="focusText"/> の字を持つ枠が見える所を撮る。</summary>
    private static Scene SettingsSection(string name, string description, string sectionText)
        => new(name, description, async context =>
        {
            var main = await context.StartAsync(settings => settings with { ImportFolders = [@"D:\作り物\取り込み元1", @"D:\作り物\取り込み元2"] });
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading, "設定を読み終わる");
            await context.SettleAsync();

            return new Shot(root) { Focus = () => Look.Ancestor<Border>(Look.Text(root, sectionText)) };
        });

    /// <summary>設定の「隠したもの」：非表示にした商品を検索と同じカード・リストで出す（open.md 172）。</summary>
    private static Scene SettingsHiddenItems(string name, string description, bool list)
        => new(name, description, async context =>
        {
            for (var index = 0; index < 5; index++)
            {
                var number = index;
                await context.Fake.ItemAsync($"98001{number:00}", $"作り物の隠した衣装{number + 1}", record => record with
                {
                    Local = record.Local with { IsHidden = true },
                }, images: 1);
            }

            var main = await context.StartAsync();
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            settings.SectionHiddenOpen = true;
            if (list)
            {
                settings.ShowListCommand.Execute(null);
            }

            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading && settings.HiddenItems.Count == 5, "設定を読み終わる");
            await context.SettleAsync();

            return new Shot(root) { Focus = () => Look.Ancestor<Border>(Look.Text(root, "隠したもの")) };
        });

    /// <summary>設定の「操作」の Unity：確認・結果を知らせる（親）・知らせ方（子の繋がったボタン）。親が切れている間は子が薄い（open.md 167）</summary>
    private static Scene SettingsUnityNotice(string name, string description, bool notify)
        => new(name, description, async context =>
        {
            var main = await context.StartAsync(settings => settings with { NotifyUnitySendResult = notify, UnitySendResultToast = true, ConfirmUnitySend = false });
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading, "設定を読み終わる");
            await context.SettleAsync();

            return new Shot(root) { Focus = () => Look.Ancestor<Border>(Look.Text(root, "Unityへ送った結果を知らせる")) };
        });

    /// <summary>
    /// 設定の「改変」の「使ったものを送る順」（ユーザ判断 2026-11-20）。「操作」の欄の下の方にあり、既定の高さでは枠の外になるので、
    /// 欄の中を送ってその行を見える所へ出してから撮る
    /// </summary>
    private static Scene SettingsModification()
        => new("settings-modification", "設定の「改変」：使ったものを送る順［商品ごと｜記録の順］（既定の商品ごと）", async context =>
        {
            var main = await context.StartAsync();
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading, "設定を読み終わる");
            await context.SettleAsync();
            Look.Text(root, "使ったものを送る順")!.BringIntoView();
            await context.SettleAsync();

            return new Shot(root);
        });

    /// <summary>設定の「商品ページと編集」：ファイルの表示順のプルダウンと向きの繋がったボタン（2026-11-11）。「バージョンを考えた名前順」の降順を選んだ形</summary>
    private static Scene SettingsFileOrder()
        => new("settings-file-order", "設定の「商品ページと編集」：ファイルの表示順と向き（バージョンを考えた名前順の降順を選んだ形）", async context =>
        {
            var main = await context.StartAsync(settings => settings with { FileOrder = Chmonos.Core.Models.FileOrder.NameWithVersion, FileOrderDescending = true });
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading, "設定を読み終わる");
            await context.SettleAsync();

            return new Shot(root) { Focus = () => Look.Ancestor<Border>(Look.Text(root, "商品ページと編集")) };
        });

    /// <summary>
    /// 設定の「API」の節（2026-10-12）を開いた形。許可するオリジンが2つ・追加できなかった知らせ・範囲の外のポートを丸めた知らせ。
    /// API は動いていない（台は API を起動しない）
    /// </summary>
    /// <summary>
    /// 設定の「フォルダの置き方」：2行（当てはまりの数が出た行・オフで同じ段を選んだ行）。作り物の商品3つを置き方どおりの場所に置く
    /// </summary>
    private static Scene SettingsFolderLayouts()
        => new("settings-folder-layouts", "設定の「フォルダの置き方」：当てはまりを数えた行と、オフで効かない段を選んだ行", async context =>
        {
            const string root = @"D:\作り物の置き場";
            foreach (var (id, name, folder) in new[] { ("9900801", "ふわふわ帽子", "【期間限定無料】ふわふわ帽子"), ("9900802", "もこもこ手袋", "もこもこ手袋"), ("9900803", "きらきらブローチ", "まとめ") })
            {
                await context.Seed.Items.SaveAsync(new Chmonos.Core.Models.ItemRecord
                {
                    Id = id,
                    Booth = new Chmonos.Core.Models.BoothBlock
                    {
                        Name = name,
                        Shop = new Chmonos.Core.Models.BoothShop { Name = "作り物工房", Subdomain = "fake-studio", Url = "https://fake-studio.booth.pm/" },
                    },
                    Local = new Chmonos.Core.Models.LocalBlock
                    {
                        LocalFiles = [new Chmonos.Core.Models.LocalFileRecord { Hash = id + "0000", Paths = [$@"{root}\作り物工房\{folder}\{id}.zip"], SizeBytes = 3 }],
                    },
                });
            }

            var main = await context.StartAsync(settings => settings with
            {
                FolderLayouts =
                [
                    Chmonos.Core.Models.FolderLayoutRule.DefaultFor(root),
                    Chmonos.Core.Models.FolderLayoutRule.DefaultFor(@"E:\ダウンロード\BOOTH") with { Enabled = false, ShopNameLevel = 1 },
                ],
            });
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            var root2 = context.MainWindow();
            await context.PresentAsync(root2);
            await SceneContext.UntilAsync(() => !settings.IsLoading && settings.FolderLayouts.All(row => row.Fit is not null), "置き方の当てはまりを数え終わる");
            await context.SettleAsync();

            return new Shot(root2) { Focus = () => Look.Ancestor<StackPanel>(Look.Text(root2, "フォルダの置き方")) };
        });

    private static Scene SettingsApi()
        => new("settings-api", "設定の「API」：開いた形（つないでいるソフト2つ・止めているソフト2つ・許可するオリジン2つ・追加できなかった知らせ・ポートを丸めた知らせ）", async context =>
        {
            Chmonos.Core.Storage.JsonStore.Write(
                context.Seed.Paths.ApiSettingsFile,
                new Chmonos.Core.Models.ApiSettings { AllowedOrigins = ["http://localhost:5173", "https://example.test"] });

            // つないでいるソフト（plan 31）：使ったことのある道具と、ブラウザのページ（exe を確かめられなかった・長いパス）
            Chmonos.Core.Storage.JsonStore.Write(
                context.Seed.Paths.ApiClientsFile,
                new Chmonos.Core.Models.ApiClientList
                {
                    Clients =
                    [
                        new Chmonos.Core.Models.ApiClientRecord
                        {
                            Id = "a1", Name = "作り物の整理ツール", ExePath = @"C:\Tools\SampleOrganizer\SampleOrganizer.exe",
                            Scopes = [Chmonos.Core.Models.ApiScopes.Marks, Chmonos.Core.Models.ApiScopes.Tags],
                            TokenHash = new string('0', 64), GrantedAt = DateTimeOffset.Now.AddDays(-3), LastUsedAt = DateTimeOffset.Now.AddHours(-2),
                        },
                        new Chmonos.Core.Models.ApiClientRecord
                        {
                            Id = "b2", Name = "作り物のWebページ", Origin = "http://localhost:5173",

                            // 知らせる操作だけを許したページ（plan 44）
                            Scopes = [Chmonos.Core.Models.ApiScopes.WatchItemOpened, Chmonos.Core.Models.ApiScopes.WatchSelectionChanged, Chmonos.Core.Models.ApiScopes.WatchScreen],
                            TokenHash = new string('1', 64), GrantedAt = DateTimeOffset.Now.AddDays(-1),
                        },
                    ],

                    // 止めているソフト（2026-11-11）：道具とブラウザのページ。1回だけ拒否した物は一覧に出ない
                    Refusals =
                    [
                        new Chmonos.Core.Models.ApiClientRefusal
                        {
                            Name = "作り物の自動化ツール", ExePath = @"C:\Tools\SampleAutomation\SampleAutomation.exe",
                            Count = 3, LastRefusedAt = DateTimeOffset.Now.AddHours(-5), BlockedAt = DateTimeOffset.Now.AddHours(-5),
                        },
                        new Chmonos.Core.Models.ApiClientRefusal
                        {
                            Name = "作り物の別のページ", Origin = "https://example.test",
                            Count = 3, LastRefusedAt = DateTimeOffset.Now.AddMinutes(-30), BlockedAt = DateTimeOffset.Now.AddMinutes(-30),
                        },
                        new Chmonos.Core.Models.ApiClientRefusal { Name = "1回拒否した作り物", Count = 1, LastRefusedAt = DateTimeOffset.Now },
                    ],
                });
            var main = await context.StartAsync();
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            settings.SectionApiOpen = true;
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading, "設定を読み終わる");

            settings.ApiPort = 80;
            settings.NewApiOrigin = "localhost:5173";
            settings.AddApiOriginCommand.Execute(null);
            await context.SettleAsync();

            return new Shot(root) { Focus = () => Look.Ancestor<Border>(Look.Text(root, "許可するオリジン")) };
        });

    /// <summary>
    /// 設定の「つないでいるソフト」に、許したメニューの項目（plan 44 の②）。1つ目のソフトは項目を開き、聞き直しも待っている。
    /// 2つ目は最初の宣言を待っている（項目はまだ無い）。台は API を動かせないので、待っているかは差し替える
    /// </summary>
    private static Scene SettingsApiMenu()
        => new("settings-api-menu", "設定の「API」：つないでいるソフトの許したメニューの項目（開いた形・下の段・「_」入り・聞き直しを待っている2通り）", async context =>
        {
            Chmonos.Core.Storage.JsonStore.Write(
                context.Seed.Paths.ApiClientsFile,
                new Chmonos.Core.Models.ApiClientList
                {
                    Clients =
                    [
                        new Chmonos.Core.Models.ApiClientRecord
                        {
                            Id = "a1", Name = "作り物の整理ツール", ExePath = @"C:\Tools\SampleOrganizer\SampleOrganizer.exe",
                            Scopes = [Chmonos.Core.Models.ApiScopes.Marks],
                            TokenHash = new string('0', 64), GrantedAt = DateTimeOffset.Now.AddDays(-3), LastUsedAt = DateTimeOffset.Now.AddHours(-2),
                            Menu =
                            [
                                new Chmonos.Core.Models.PluginMenuItemRecord { Id = "preview", Label = "プレビューを開く", Where = ["item"], Needs = ["files", "unityPackages"] },
                                new Chmonos.Core.Models.PluginMenuItemRecord
                                {
                                    Id = "export", Label = "書き出す",
                                    Children =
                                    [
                                        new Chmonos.Core.Models.PluginMenuItemRecord { Id = "csv", Label = "CSV_一覧", Where = ["item", "selection"], Needs = ["name", "shop", "category", "tags"] },
                                        new Chmonos.Core.Models.PluginMenuItemRecord { Id = "json", Label = "JSON", Where = ["selection"] },
                                    ],
                                },
                            ],
                        },
                        new Chmonos.Core.Models.ApiClientRecord
                        {
                            Id = "b2", Name = "作り物のWebページ", Origin = "http://localhost:5173",
                            Scopes = [Chmonos.Core.Models.ApiScopes.WatchItemOpened],
                            TokenHash = new string('1', 64), GrantedAt = DateTimeOffset.Now.AddDays(-1),
                        },
                    ],
                });
            var main = await context.StartAsync();
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            settings.SectionApiOpen = true;
            settings.IsApiMenuPendingForShot = _ => true;
            settings.LoadApiClients();
            settings.ApiClients[0].Menu.IsExpanded = true;
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading, "設定を読み終わる");
            await context.SettleAsync();

            return new Shot(root) { Focus = () => Look.Ancestor<ItemsControl>(Look.Text(root, "作り物の整理ツール")) };
        });

    /// <summary>
    /// 設定の「つないでいるソフト」の「AI に見せる」のチェック（docs/spec/mcp.md「表示の設定」）。MCP の通訳の行（非表示だけ許した）と、
    /// チェックの出ないほかのソフトの行を並べる
    /// </summary>
    private static Scene SettingsApiAiShow()
        => new("settings-api-ai", "設定の「API」：MCP の通訳の「AI に見せる」のチェック（非表示だけ許した通訳・チェックの出ないソフト）", async context =>
        {
            Chmonos.Core.Models.ApiClientRecord Client(string id, string name, string exe) => new()
            {
                Id = id, Name = name, ExePath = exe, Scopes = [Chmonos.Core.Models.ApiScopes.Tags],
                TokenHash = new string('0', 63) + id[^1], GrantedAt = DateTimeOffset.Now.AddDays(-3), LastUsedAt = DateTimeOffset.Now.AddHours(-2),
            };
            Chmonos.Core.Storage.JsonStore.Write(
                context.Seed.Paths.ApiClientsFile,
                new Chmonos.Core.Models.ApiClientList
                {
                    Clients =
                    [
                        Client("a1", "claude-code（MCP）", @"C:\Program Files\Chmonos\Chmonos.exe") with { ShowHiddenToAi = true },
                        Client("b2", "作り物の整理ツール", @"C:\Tools\SampleOrganizer\SampleOrganizer.exe"),
                    ],
                });
            var main = await context.StartAsync();
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            settings.SectionApiOpen = true;
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading, "設定を読み終わる");
            await context.SettleAsync();

            return new Shot(root) { Focus = () => Look.Ancestor<ItemsControl>(Look.Text(root, "claude-code（MCP）")) };
        });

    /// <summary>
    /// 設定の「つないでいるソフト」の［起動を外す］。起動を許したソフト（ボタンが出る）・起動を外した後のソフト・起動を許していないソフト
    /// （ボタンが出ない）の3通りを並べる。exe は作り物のパスで、起動はしない
    /// </summary>
    private static Scene SettingsApiLaunch()
        => new("settings-api-launch", "設定の「API」：つないでいるソフトの［起動を外す］（起動を許した・外した後・許していない3通り）", async context =>
        {
            var launch = new Chmonos.Core.Models.ApiClientLaunchRecord
            {
                ExePath = @"C:\Tools\SampleOrganizer\SampleOrganizer.exe", Args = ["--from-chmonos"], ExeSha256 = new string('a', 64), ExeSize = 1024,
            };
            Chmonos.Core.Models.ApiClientRecord Client(string id, string name) => new()
            {
                Id = id, Name = name, ExePath = @"C:\Tools\SampleOrganizer\SampleOrganizer.exe",
                Scopes = [Chmonos.Core.Models.ApiScopes.Marks],
                TokenHash = new string('0', 63) + id[^1], GrantedAt = DateTimeOffset.Now.AddDays(-3), LastUsedAt = DateTimeOffset.Now.AddHours(-2),
            };
            Chmonos.Core.Storage.JsonStore.Write(
                context.Seed.Paths.ApiClientsFile,
                new Chmonos.Core.Models.ApiClientList
                {
                    Clients =
                    [
                        Client("a1", "作り物の整理ツール（起動を許した）") with { Launch = launch },
                        Client("b2", "作り物の書き出しツール（起動を外した後）") with { Launch = launch, LaunchRemoved = true },
                        Client("c3", "作り物の確認ツール（起動は許していない）"),
                    ],
                });
            var main = await context.StartAsync();
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            settings.SectionApiOpen = true;
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading, "設定を読み終わる");
            await context.SettleAsync();

            return new Shot(root) { Focus = () => Look.Ancestor<ItemsControl>(Look.Text(root, "作り物の整理ツール（起動を許した）")) };
        });

    /// <summary>
    /// 設定の「つないでいるソフト」に、ソフトが書いた情報の量と「情報を消す」。情報のあるソフト・名前空間を名乗らないソフト・
    /// 許可を取り消した後も情報が残るソフト（宣言のソフト名）・宣言の無い名前空間の4通りを並べ、1つ目の「情報を消す」を押す
    /// （確かめの窓は台が「キャンセル」で閉じ、窓の文は結果に出る）
    /// </summary>
    private static Scene SettingsApiExtensions()
        => new("settings-api-extensions", "設定の「API」：つないでいるソフトの情報の量と「情報を消す」（取り消した後に残る行・宣言の無い名前空間つき。窓の文は結果に出る）", async context =>
        {
            Chmonos.Core.Models.ApiClientRecord Client(string id, string name, string? exe, string? ns) => new()
            {
                Id = id, Name = name, ExePath = exe, Namespace = ns,
                Scopes = [Chmonos.Core.Models.ApiScopes.Marks],
                TokenHash = new string('0', 63) + id[^1], GrantedAt = DateTimeOffset.Now.AddDays(-3), LastUsedAt = DateTimeOffset.Now.AddHours(-2),
            };
            Chmonos.Core.Storage.JsonStore.Write(
                context.Seed.Paths.ApiClientsFile,
                new Chmonos.Core.Models.ApiClientList
                {
                    Clients =
                    [
                        Client("a1", "作り物の整理ツール", @"C:\Tools\SampleOrganizer\SampleOrganizer.exe", "sample-organizer"),
                        Client("b2", "作り物の読むだけのツール", @"C:\Tools\SampleReader\SampleReader.exe", null),
                    ],
                });

            // 値は作り物。商品を3つ・メモ欄を1つ・全体を1つ書く。取り消した後のソフト（宣言あり）と、宣言の無い名前空間にも同じ形で書く
            var repository = new Chmonos.Core.Storage.ExtensionRepository(context.Seed.Paths);
            async Task Write(string ns, string? software)
            {
                if (software is not null)
                {
                    await repository.ChangeSchemaAsync(ns, _ => new Chmonos.Core.Models.ExtensionSchemaFile
                    {
                        Label = "作り物の表示名", Software = software,
                        Fields = [new Chmonos.Core.Models.ExtensionField { Key = "note", Label = "ひとこと", Type = Chmonos.Core.Models.ExtensionFieldTypes.Text }],
                    });
                }

                var value = new Chmonos.Core.Models.ExtensionValueFile
                {
                    Values = new(StringComparer.Ordinal) { ["note"] = System.Text.Json.JsonDocument.Parse("\"" + new string('あ', 400) + "\"").RootElement.Clone() },
                };
                foreach (var target in new[] { "9900301", "9900302", "9900303" })
                {
                    await repository.ChangeValuesAsync(ns, Chmonos.Core.Storage.ExtensionTarget.Item(target)!, (_, _) => value);
                }

                await repository.ChangeValuesAsync(ns, Chmonos.Core.Storage.ExtensionTarget.Global, (_, _) => value);
            }

            await Write("sample-organizer", "作り物の整理ツール");
            await Write("revoked-reader", "作り物のむかしのツール");
            await Write("no-schema-left", null);

            var main = await context.StartAsync();
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            settings.SectionApiOpen = true;
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading, "設定を読み終わる");
            await settings.RefreshApiExtensionsAsync();
            await context.SettleAsync();

            // 押した時の確かめの窓の文（台は窓を出さず、結果に書く）
            settings.ApiClients[0].Extension.DeleteCommand.Execute(null);
            await context.SettleAsync();

            return new Shot(root) { Focus = () => Look.Ancestor<StackPanel>(Look.Ancestor<ItemsControl>(Look.Text(root, "作り物の整理ツール"))) };
        });

    /// <summary>
    /// 設定をいくつか既定から変えておき、「すべての設定を既定に戻す」を押す。確かめの窓は台が答える（done なら OK、そうでなければキャンセル）
    /// </summary>
    private static Scene SettingsReset(string name, string title, bool done)
        => new(name, title, async context =>
        {
            var main = await context.StartAsync();
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading, "設定を読み終わる");

            settings.ShowAdult = false;
            settings.RefreshIntervalDays = 30;
            settings.FetchIntervalMs = 9000;
            settings.SaveImages = false;
            settings.AssignShortcut(settings.ShortcutRows[0], "Ctrl+Shift+F9");
            await context.SettleAsync();

            var before = Chmonos.App.ViewModels.ResetSettingsDialogViewModel.Intercept;
            Chmonos.App.ViewModels.ResetSettingsDialogViewModel.Intercept = request =>
            {
                context.Notices.Add($"「設定を既定に戻す」{Chmonos.App.ViewModels.ResetSettingsDialogViewModel.Body}［{Chmonos.App.ViewModels.ResetSettingsDialogViewModel.KeepArchiveCapacityText}：{request.KeepArchiveCapacity}］");
                return done;
            };
            settings.ResetAllSettingsCommand.Execute(null);
            if (done)
            {
                await SceneContext.UntilAsync(() => settings.ResetNote.Length > 0, "既定に戻し終わる");
            }

            Chmonos.App.ViewModels.ResetSettingsDialogViewModel.Intercept = before;
            await context.SettleAsync();
            Console.WriteLine($"  外れ値：表示 {settings.ShowAdult}・取り直す間隔 {settings.RefreshIntervalDays} 日・通信の間隔 {settings.FetchIntervalMs} ms・画像を保存 {settings.SaveImages}・取り込み元 {settings.Folders.Count} 件");

            return new Shot(root) { Focus = () => Look.View<SettingsView>(root), FocusMargin = 0 };
        })
        {
            Height = SettingsHeight,
        };

    /// <summary>
    /// 操作の結果の知らせを、欄・ボタン・見出しの近くへ出す前と後（2026-10-04）。2枚を比べて、下の物が動かないことを見る。
    /// 後の方は、数の欄を範囲の外に打ち、ショートカットを重ね、幅を戻し、除外を1件解除し、書き出しの結果を出す
    /// </summary>
    private static Scene SettingsNotes(string name, string title, bool shown)
        => new(name, title, async context =>
        {
            await SeedExcludedAsync(context, 3);
            var main = await context.StartAsync();
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            settings.IsExcludedExpanded = true;
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading && settings.ExcludedList.CountText == "3 件", "設定を読み終わる");

            if (shown)
            {
                settings.RefreshIntervalDays = 1000;
                settings.NotificationRetentionCount = 1;
                settings.FetchIntervalMs = 1;
                settings.ImageMaxEdgePixels = 99999;
                settings.SearchHistoryCount = 500;
                settings.ResetPaneWidthsCommand.Execute(null);
                settings.AssignShortcut(settings.ShortcutRows[0], "Ctrl+Shift+F9");
                settings.AssignShortcut(settings.ShortcutRows[1], "Ctrl+Shift+F9");
                settings.ExcludedList.Rows[0].LiftCommand.Execute(null);
                main.BeginStoreJob(StoreJobKind.Export, "バックアップを書き出しています…");
                main.EndStoreJob(new StoreJobOutcome("バックアップに 5,678 ファイル（1.2 GB）を書き出しました。", @"D:\作り物\Chmonos-backup-20261001-1200.zip"));
                await SceneContext.UntilAsync(() => settings.ExcludedList.CountText == "2 件", "除外が1件減る");
            }

            await context.SettleAsync();
            return new Shot(root) { Focus = () => Look.View<SettingsView>(root), FocusMargin = 0 };
        })
        {
            Height = SettingsHeight,
        };

    /// <summary>設定の画面を開いてから、主画面に状態を入れ、上の1行と「データの保存先」の欄を描く。</summary>
    private static Scene SettingsStore(string name, string title, Action<MainViewModel> arrange)
        => new(name, title, async context =>
        {
            var main = await context.StartAsync();
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading, "設定を読み終わる");

            arrange(main);
            await context.SettleAsync();

            return new Shot(root) { Focus = () => Look.View<SettingsView>(root), FocusMargin = 0 };
        })
        {
            Height = SettingsHeight,
        };

    /// <summary>
    /// 取り込み元と監視フォルダに、1行に収まらない長いパスと短いパスを並べる（公開前の点検 2026-10-01）。
    /// 長いパスは間が省かれ、最後のフォルダ名が見えること。どれも作り物の場所なので「見つかりません」が付く
    /// </summary>
    private static Scene SettingsLongPaths()
        => new("settings-long-paths", "設定の取り込み元・監視フォルダ：長いパス（間を省いて最後のフォルダ名を残す）と短いパス", async context =>
        {
            string[] folders =
            [
                @"D:\作り物のフォルダ\とても長い名前のフォルダ（入れ子1）\さらに長い名前のフォルダ（入れ子2）\もっと深い所にあるダウンロードの置き場\VRChat用の素材\2026年9月に買った分",
                @"D:\作り物\短い",
            ];
            var main = await context.StartAsync(settings => settings with { ImportFolders = folders, WatchedFolders = folders });
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            settings.IsFoldersExpanded = true;
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading && settings.Folders.Count == 2, "設定を読み終わる");
            await context.SettleAsync();

            return new Shot(root) { Focus = () => Look.Ancestor<Border>(Look.Text(root, "監視フォルダ")) };
        });

    /// <summary>
    /// 並べ替えの区切りのチェック（ユーザ判断 2026-10-01。入手日だけの子の設定は 2026-11-20 に無くした）
    /// </summary>
    private static Scene SettingsSortDividers(string name, string title, bool parent)
        => new(name, title, async context =>
        {
            var main = await context.StartAsync(settings => settings with { ShowSortDividers = parent });
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading, "設定を読み終わる");
            await context.SettleAsync();

            return new Shot(root) { Focus = () => Look.Ancestor<Border>(Look.Text(root, "一覧と検索")) };
        });

    private static Scene SettingsExcluded(string name, string title, int count, bool open)
        => new(name, title, async context =>
        {
            await SeedExcludedAsync(context, count);
            var main = await context.StartAsync();
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();

            // 開閉はアプリを閉じるまで覚える（静的）。場面はプロセスごとに分かれるので、ここで決めれば前の場面を持ち越さない
            settings.IsExcludedExpanded = open;
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading, "設定を読み終わる");
            await SceneContext.UntilAsync(() => settings.ExcludedList.CountText == $"{count} 件", "除外の件数が出る");
            await context.SettleAsync();

            return open
                ? new Shot(root) { Focus = () => Look.Ancestor<Border>(Look.Text(root, "どれも普段の画面には表示されません")) }
                : new Shot(root) { Focus = () => Look.View<SettingsView>(root), FocusMargin = 0 };
        })
        {
            Height = open ? 800 : SettingsHeight,
        };

    /// <summary>設定の探す欄で、畳んだ入れ子の三角（除外したファイル）の中の字に当たる形。探している間だけ三角が開く。</summary>
    private static Scene SettingsSearchNested()
        => new("settings-search-nested", "設定の探す欄：畳んだ入れ子の三角（除外したファイル）の中の字「ファイル名で探す」に当たり、その三角だけが開いた形", async context =>
        {
            await SeedExcludedAsync(context, 3);
            var main = await context.StartAsync();
            main.ShowSettings();
            var settings = context.Screen<SettingsViewModel>();
            settings.IsExcludedExpanded = false;
            var root = context.MainWindow();
            await context.PresentAsync(root);
            await SceneContext.UntilAsync(() => !settings.IsLoading, "設定を読み終わる");
            await SceneContext.UntilAsync(() => settings.ExcludedList.CountText == "3 件", "除外の件数が出る");
            settings.SearchText = "ファイル名で探す";
            await context.SettleAsync();
            return new Shot(root);
        });

    /// <summary>未確定の「除外の解除…」の窓（open.md 132）。中身は設定の欄と同じ部品なので、窓の大きさの中で一覧が伸びるかを見る。</summary>
    private static Scene ResolveExclusionDialog(string name, string title, string? query)
        => DialogScene(name, title, async context =>
        {
            await SeedExcludedAsync(context, 5000);
            await context.StartAsync();
            var list = ExclusionLifting.ForExcluded(context.Services, () => Task.CompletedTask);
            list.SetEntries(ExclusionLifting.Entries(await context.Services.SettingsStore.LoadExcludedAsync()));
            list.IsActive = true;
            if (query is not null)
            {
                list.Query = query;
            }
            else
            {
                list.SetChecked(list.Rows[0].Key, true);
                list.SetChecked(list.Rows[2].Key, true);
            }

            return new ExclusionListDialog(list);
        }) with { Width = 720, Height = 560 };

    /// <summary>
    /// 作り物の除外の記録を書く。新しい物ほど後ろ（除外した順に足される記録と同じ）。
    /// 3件に1件は理由の文を付け、行の2段目が出る物と出ない物を混ぜる。
    /// </summary>
    private static Task SeedExcludedAsync(SceneContext context, int count)
    {
        var start = new DateTimeOffset(2026, 9, 1, 9, 0, 0, TimeSpan.FromHours(9));
        var entries = Enumerable.Range(0, count)
            .Select(index => new ExcludedEntry
            {
                Hash = Fake.Hex($"excluded-{index}"),
                Paths = [$@"D:\作り物の素材\テクスチャ集\texture_{index:00000}.png"],
                ExcludedAt = start.AddMinutes(index),
                Reason = index % 3 == 0 ? "BOOTHの商品ではない" : null,
            })
            .ToList();
        return context.Seed.Excluded.SaveAsync(entries);
    }
}

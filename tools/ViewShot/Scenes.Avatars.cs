using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;

namespace ViewShot;

/// <summary>
/// アバターの管理。リストとカードの切り替え・右の欄・共通素体の一覧。
/// </summary>
internal static partial class Scenes
{
    private const string OwnedAvatarId = "9900301";

    private static IEnumerable<Scene> AvatarScenes =>
    [
        // 「リストにしてもカードが混ざる」の確かめ。カードで並べて流した後にリストへ切り替え、一覧を端から端まで流しながら、
        // 作られた行のどれかにカードが出ていないかを数える。混ざっていたら場面ごと落とす（絵を見なくても分かるように）
        new Scene("avatars-list", "アバターの管理：カードで流した後にリストへ切り替え、端まで流した所（カードが混ざらない）", async context =>
        {
            var (avatars, root) = await OpenAvatarsAsync(context);
            avatars.ShowCardsCommand.Execute(null);
            await context.SettleAsync();
            await ScrollThroughAsync(context, root, avatars, listMode: false);

            // 畳んだ見出しの中の行は画面の木に付いていない。畳んだまま切り替えてから開く
            SetGroupsExpanded(root, false);
            await context.SettleAsync();
            avatars.ShowListCommand.Execute(null);
            await context.SettleAsync();
            SetGroupsExpanded(root, true);
            await context.SettleAsync();
            await ScrollThroughAsync(context, root, avatars, listMode: true);

            // 絞り込みで行を入れ替えてから戻す（行の部品を作り直す・使い回す）
            avatars.Query = "アバター1";
            await context.SettleAsync();
            avatars.Query = string.Empty;
            await context.SettleAsync();
            await ScrollThroughAsync(context, root, avatars, listMode: true);

            // 途中まで流したところで切り替える（上へ戻さずに）。行き来を2回
            for (var round = 0; round < 2; round++)
            {
                avatars.ShowCardsCommand.Execute(null);
                await context.SettleAsync();
                await ScrollThroughAsync(context, root, avatars, listMode: false, stopAtMiddle: true);
                avatars.ShowListCommand.Execute(null);
                await context.SettleAsync();
                await ScrollThroughAsync(context, root, avatars, listMode: true, fromCurrent: true);
            }

            return new Shot(root);
        }),

        new Scene("avatars-cards", "アバターの管理：リストで流した後にカードへ切り替え、端まで流した所（行が混ざらない）", async context =>
        {
            var (avatars, root) = await OpenAvatarsAsync(context);
            avatars.ShowListCommand.Execute(null);
            await context.SettleAsync();
            await ScrollThroughAsync(context, root, avatars, listMode: true);

            avatars.ShowCardsCommand.Execute(null);
            await context.SettleAsync();
            await ScrollThroughAsync(context, root, avatars, listMode: false);
            return new Shot(root);
        }),

        // 持っているアバターと持っていないアバターのカードが、左の一覧で同じ横の位置に並ぶ
        new Scene("avatars-cards-unowned", "アバターの管理：カードで、持っているアバターと持っていないアバター（名前だけ）のカードの横の位置が同じ", async context =>
        {
            var (avatars, root) = await OpenAvatarsAsync(context);
            avatars.ShowCardsCommand.Execute(null);
            avatars.Query = "名前だけ";
            await context.SettleAsync();
            return new Shot(root);
        }),

        // 探す欄の語が名前でなく正式名で当たった行にだけ、何で当たったかの札が出る
        new Scene("avatars-match-note", "アバターの管理：探す欄に「作り物のアバター」と入れた一覧（名前を付けた行だけ、正式名で当たった札が出る）", async context =>
        {
            var (avatars, root) = await OpenAvatarsAsync(context);
            avatars.ShowListCommand.Execute(null);
            avatars.Query = "作り物のアバター";
            await context.SettleAsync();
            return new Shot(root);
        }),

        // 右の欄の ID（押すとコピー）と「BOOTHの名前に戻す」
        new Scene("avatars-detail", "アバターの管理：名前を付けた持っているアバターを選んだ右の欄の「詳細・判定」（見出しの BOOTHの名前に戻す・ID）", async context =>
        {
            var (avatars, root) = await OpenAvatarsAsync(context);
            avatars.ShowListCommand.Execute(null);
            avatars.Selected = avatars.Rows.First(row => row.ItemId == OwnedAvatarId);
            avatars.AvatarTab = AvatarsViewModel.JudgeTab;
            await context.SettleAsync();
            await CheckRowMenuAsync(context, root, avatars);
            return new Shot(root);
        }),

        // 欄の下の知らせ。出る前と出た後を撮って diff し、下の物が動かないことを見る
        new Scene("avatars-notice-off", "アバターの管理：欄の下の知らせが出ていない右の欄の「詳細・判定」（呼び方を開いてある）", context => AvatarNoticeAsync(context, show: false, AvatarsViewModel.JudgeTab)),
        new Scene("avatars-notice-on", "アバターの管理：欄の下の知らせが出た右の欄の「詳細・判定」（見出しの名前・所有、ID・呼び方・扱い）", context => AvatarNoticeAsync(context, show: true, AvatarsViewModel.JudgeTab)),
        new Scene("avatars-notice-on-overview", "アバターの管理：欄の下の知らせが出た右の欄の「概要・改変」（見出しの名前・所有、素体・改変・メモ）", context => AvatarNoticeAsync(context, show: true, AvatarsViewModel.OverviewTab)),
        new Scene("avatars-base-notice-off", "アバターの管理：素体を見ているときの欄の下の知らせが出ていない所", context => AvatarBaseNoticeAsync(context, show: false)),
        new Scene("avatars-base-notice-on", "アバターの管理：素体を見ているときの欄の下の知らせが出た所（追加の欄・名前・商品）", context => AvatarBaseNoticeAsync(context, show: true)),
        new Scene("avatars-status-warn", "アバターの管理：検出が途中で止まった時の文を、注意の色で上の段の下に出した所", async context =>
        {
            var (avatars, root) = await OpenAvatarsAsync(context);
            avatars.StatusNotice.Warn("検出の途中で止まりました。BOOTHにつながりませんでした。　もう一度押すと続きから試します。");
            await context.SettleAsync();
            return new Shot(root);
        }),
        // 「所持の指定を外す」は「外す」なので赤（点検 S10）
        new Scene("avatars-owned-manually", "アバターの管理：取り込んでいないアバターを所持として扱った後の「所持の指定を外す」（赤）", async context =>
        {
            var (avatars, root) = await OpenAvatarsAsync(context);
            avatars.ShowListCommand.Execute(null);
            // 名前が挙がっただけのアバター（取り込んだファイルが無い）
            avatars.Selected = avatars.Rows.First(row => row.ItemId is not (null or OwnedAvatarId or "9900302" or "9900303"));
            avatars.AvatarTab = AvatarsViewModel.OverviewTab;
            await SceneContext.UntilAsync(() => avatars.ShowsOwnedToggle, "所持の切り替えが出る");
            avatars.ToggleOwnedCommand.Execute(null);
            await SceneContext.UntilAsync(() => avatars.OwnedButtonRemoves, "所持の指定が付く");

            await context.SettleAsync();
            return new Shot(root);
        }),

        // 押せないボタンにはフォーカスが止まらないので、理由を吹き出しでなく1行で出す（点検 S13）
        new Scene("avatars-detect-blocked", "アバターの管理：ほかの長い作業の間、検出が押せない理由を上の段の下に出した所", async context =>
        {
            var (avatars, root) = await OpenAvatarsAsync(context);
            context.Main.BeginLongJob("バックアップを書き出しています", "書き出しが終わるまで、保存は待たされます。見ることはできます。", new CancellationTokenSource());
            await context.SettleAsync();
            return new Shot(root);
        }),
        new Scene("avatars-status", "アバターの管理：検出の結果の長い文を、上の段の下に折り返して全部出した所", async context =>
        {
            var (avatars, root) = await OpenAvatarsAsync(context);
            avatars.StatusNotice.Show(
                "40 件を調べ、12 件の対応アバターを更新しました / アバター43体 / 共通素体2グループ / BOOTHへの問い合わせ7回"
                + " / 通信できなかった 3 件は次回もう一度試します / 少し待ってからもう一度押すと、残りを確かめます");
            await context.SettleAsync();
            return new Shot(root);
        }),

        // 共通素体の一覧（足す欄・行の右クリック）と右の欄。既定の素体（名前だけの種）は絵を持たない
        new Scene("avatars-bases", "アバターの管理：共通素体の一覧と、選んだ素体の右の欄", async context =>
        {
            var (avatars, root) = await OpenAvatarsAsync(context);
            avatars.ShowBaseModeCommand.Execute(null);
            avatars.SelectedBase = avatars.Bases.First();
            await context.SettleAsync();

            // 行の右クリック：「削除」だけがあり、その行の削除（右の欄の「削除」と同じ確認の窓）につながる
            var list = Look.All<ListBox>(root).First(box => ReferenceEquals(box.ItemsSource, avatars.ShownBases));
            var container = Look.All<ListBoxItem>(list).First(item => ReferenceEquals(item.DataContext, avatars.Bases[1]));
            var shown = await MenuItemsAsync(context, container);
            if (shown.Count != 1 || (string)shown[0].Header != "削除" || !ReferenceEquals(shown[0].Command, avatars.Bases[1].DeleteCommand))
            {
                throw new InvalidOperationException($"共通素体の行の右クリック：{string.Join("、", shown.Select(item => item.Header))}");
            }

            Console.WriteLine("  共通素体の行の右クリック：削除（その行の削除につながる）");
            return new Shot(root);
        }),

        // 左の一覧を畳んでいる間、左にしか出ない空の文を右に出す（調べの B）。共通素体の見方で探して0件にした所
        new Scene("avatars-collapsed-empty", "アバターの管理：左の一覧を畳んだまま、共通素体を探して0件の文と「絞り込みを消す」を右に出す", async context =>
        {
            var (avatars, root) = await OpenAvatarsAsync(context);
            avatars.ShowBaseModeCommand.Execute(null);
            avatars.BaseQuery = "当たらない語";
            avatars.ListPane.IsCollapsed = true;
            await context.SettleAsync();
            return new Shot(root);
        }),
    ];

    private static async Task<Shot> AvatarNoticeAsync(SceneContext context, bool show, string tab)
    {
        var (avatars, root) = await OpenAvatarsAsync(context);
        avatars.ShowListCommand.Execute(null);
        avatars.Selected = avatars.Rows.First(row => row.ItemId == OwnedAvatarId);
        avatars.AvatarTab = tab;
        avatars.IsAliasesExpanded = true;
        await context.SettleAsync();

        if (show)
        {
            avatars.AvatarNameNote.Warn("名前を入れてから押してください。");
            avatars.IdNote.Show("9900301 をコピーしました。");
            avatars.BaseFieldNote.Warn("共通素体の名前を入れてから押してください。");
            avatars.AliasNote.Warn("呼び方は2文字以上で入れてください。");
            avatars.ModificationNote.Show("改変「普段着」を作りました。");
            avatars.MemoNote.Warn("メモを保存できませんでした。ほかのアプリが記録を開いているか、保存先に書けないようです。");
            avatars.OwnedNote.Warn("所有を保存できませんでした。");
            avatars.JudgementNote.Warn("扱いを保存できませんでした。");
            await context.SettleAsync();
        }

        return new Shot(root);
    }

    private static async Task<Shot> AvatarBaseNoticeAsync(SceneContext context, bool show)
    {
        var (avatars, root) = await OpenAvatarsAsync(context);
        avatars.ShowBaseModeCommand.Execute(null);
        avatars.SelectedBase = avatars.Bases.First();
        avatars.SelectedBase.StartRenameCommand.Execute(null);
        await context.SettleAsync();

        if (show)
        {
            avatars.AddBaseNote.Warn("共通素体「作り物の素体A」は既にあります。");
            avatars.SelectedBase.NameNote.Warn("新しい素体の名前を入れてから押してください。");
            avatars.SelectedBase.ItemIdNote.Warn("商品IDが読み取れませんでした。数字か、BOOTHの商品ページのURLを入れてください。");
            await context.SettleAsync();
        }

        return new Shot(root);
    }

    /// <summary>
    /// 持っているアバター3体（1体は名前を付けてある）・名前が挙がっただけのアバター40体・扱わない物1体・共通素体2つ。
    /// 一覧が窓の高さを何画面ぶんも超え、流すと行が使い回される数にする
    /// </summary>
    private static async Task<(AvatarsViewModel Avatars, FrameworkElement Root)> OpenAvatarsAsync(SceneContext context)
    {
        var entries = new List<AvatarRegistryEntry>();
        foreach (var (id, name, manual) in new[]
                 {
                     (OwnedAvatarId, "作り物のアバター「ミナト」", "ミナト（付けた名前）"),
                     ("9900302", "作り物のアバター「ソラ」", (string?)null),
                     ("9900303", "作り物のアバター「ハル」", null),
                 })
        {
            var item = await context.Fake.ItemAsync(id, name, record => record with
            {
                Booth = record.Booth with { Category = new BoothCategory { Id = 208, Name = "3Dキャラクター", ParentName = "3Dモデル" } },
                Local = record.Local with { LocalFiles = [Fake.FileRecord(Fake.Zip($@"ライブラリ\avatar_{id}.zip", "avatar.unitypackage"))] },
            });
            entries.Add(new AvatarRegistryEntry
            {
                ItemId = item.Id,
                BoothName = name,
                DisplayName = manual,
                Category = "3Dキャラクター",
                BaseName = id == "9900302" ? "作り物の素体A" : null,
            });
        }

        entries.AddRange(Enumerable.Range(1, 40).Select(index => new AvatarRegistryEntry
        {
            ItemId = (9900400 + index).ToString(CultureInfo.InvariantCulture),
            BoothName = $"作り物の名前だけのアバター{index:00}",
            AvatarOverride = true,
            BaseName = index % 7 == 0 ? "作り物の素体A" : null,
        }));
        entries.Add(new AvatarRegistryEntry { ItemId = "9900499", BoothName = "作り物の扱わない物", AvatarOverride = false });

        await context.Seed.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries = entries,
            BaseGroups =
            [
                new AvatarBaseGroup { Name = "作り物の素体A" },
                new AvatarBaseGroup { Name = "作り物の素体B" },
            ],
        });

        var main = await context.StartAsync();
        // 検索が商品を読み終えるのを待たずに開く（起動直後に開くのと同じ）。前は行を作る時点で商品を引けず、
        // 持っているアバターまで名前だけの札になって、回すたびに絵が変わった。
        // 今は検索が読み終えたら行が商品を引き直すので、待たなくても同じ絵になる
        main.ShowAvatarsCommand.Execute(null);
        var root = context.MainWindow();
        await context.PresentAsync(root);
        var avatars = context.Screen<AvatarsViewModel>();
        await SceneContext.UntilAsync(() => !avatars.IsLoading && avatars.Rows.Count == entries.Count, "アバターが並ぶ");
        await SceneContext.UntilAsync(() => !main.Search.IsLoading && main.Search.TotalCount == 3, "商品を読み終える");
        await context.SettleAsync();

        var withoutCard = avatars.Rows.Where(row => row.IsOwned && !row.HasCard).Select(row => row.Name).ToList();
        if (withoutCard.Count > 0)
        {
            throw new InvalidOperationException($"持っているアバターが名前だけの札のまま：{string.Join("、", withoutCard)}");
        }
        return (avatars, root);
    }

    /// <summary>
    /// アバターの一覧を上から下まで流し、作られた行がどれも今の見せ方（リストかカード）だけを出しているかを確かめる。
    /// 流すと行が使い回されるので、使い回した行で見せ方が外れていれば、ここで見つかる
    /// </summary>
    private static readonly TimeSpan StepQuiet = TimeSpan.FromMilliseconds(100);

    private static async Task ScrollThroughAsync(
        SceneContext context, FrameworkElement root, AvatarsViewModel avatars, bool listMode, bool stopAtMiddle = false, bool fromCurrent = false)
    {
        var list = Look.All<ListBox>(root).First(box => ReferenceEquals(box.ItemsSource, avatars.Rows));
        var viewer = Look.All<ScrollViewer>(list).First();
        var wrong = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var offset = fromCurrent ? viewer.VerticalOffset : 0.0; ; offset += Math.Max(40, viewer.ViewportHeight / 2))
        {
            if (stopAtMiddle && offset >= viewer.ScrollableHeight / 2)
            {
                viewer.ScrollToVerticalOffset(offset);
                await context.SettleAsync(StepQuiet);
                break;
            }

            viewer.ScrollToVerticalOffset(offset);

            // 数えるのは行の部品の型で、絵ではない。行は並べ直し（描画の前）で作られるので、絵が出揃うまで待たない
            // （1歩ごとに 0.4 秒待って、この場面だけで 70 秒かかっていた）
            await context.SettleAsync(StepQuiet);

            foreach (var row in Look.All<ListBoxItem>(list).Where(row => row.IsVisible))
            {
                if (row.DataContext is not AvatarRowViewModel avatar)
                {
                    continue;
                }

                seen.Add(avatar.ItemId);
                if (ShowsCard(row) == listMode)
                {
                    wrong.Add(avatar.ItemId);
                }
            }

            if (offset >= viewer.ScrollableHeight)
            {
                break;
            }
        }

        if (!stopAtMiddle)
        {
            viewer.ScrollToVerticalOffset(0);
            await context.SettleAsync();
        }

        if (wrong.Count > 0)
        {
            throw new InvalidOperationException(
                $"{(listMode ? "リスト" : "カード")}で並べた一覧に、もう片方の見せ方の行が {wrong.Count} 件（見た行 {seen.Count} 件）：{string.Join("、", wrong.Order())}");
        }

        Console.WriteLine($"  {(listMode ? "リスト" : "カード")}：見た行 {seen.Count} 件、混ざり 0 件");
    }

    /// <summary>
    /// アバターの行の右クリック：持っているアバターでは「お気に入りに追加」を押すと星が付く。
    /// 名前が挙がっただけのアバター（商品が無い）では、同じ項目を出したまま押せず、吹き出しで理由を言う。どちらも「選ぶ」は押せない（1つだけ選ぶ一覧）
    /// </summary>
    private static async Task CheckRowMenuAsync(SceneContext context, FrameworkElement root, AvatarsViewModel avatars)
    {
        var list = Look.All<ListBox>(root).First(box => ReferenceEquals(box.ItemsSource, avatars.Rows));
        var owned = avatars.Rows.First(row => row.ItemId == OwnedAvatarId);
        var ownedRow = Look.All<ListBoxItem>(list).First(item => ReferenceEquals(item.DataContext, owned));
        var headers = (await MenuItemsAsync(context, ownedRow)).Select(item => item.Header?.ToString() ?? string.Empty).ToList();
        // 右クリックの決まり（ユーザ判断）：画面の作りで有り得ない項目は出さない。アバターの一覧は選ぶ箱を持たないので「選ぶ」は出ない
        if (!headers.Contains("お気に入りに追加") || headers.Contains("選ぶ"))
        {
            throw new InvalidOperationException($"持っているアバターの行の右クリック：{string.Join("、", headers)}");
        }

        // 押すと、カードの星と同じ道で星が付く。もう一度押して戻す（絵を変えない）
        var favorite = (await MenuItemsAsync(context, ownedRow)).First(item => item.Header?.ToString() == "お気に入りに追加");
        favorite.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await SceneContext.UntilAsync(() => owned.Card?.IsFavorite == true, "星が付く");
        var unfavorite = (await MenuItemsAsync(context, ownedRow)).First(item => item.Header?.ToString() == "お気に入りから外す");
        unfavorite.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await SceneContext.UntilAsync(() => owned.Card?.IsFavorite == false, "星が外れる");

        var seen = avatars.Rows.First(row => row.Item is null && !row.IsExcluded);
        list.ScrollIntoView(seen);
        await context.SettleAsync();
        var seenRow = Look.All<ListBoxItem>(list).First(item => ReferenceEquals(item.DataContext, seen));
        var seenHeaders = (await MenuItemsAsync(context, seenRow)).Select(item => item.Header?.ToString() ?? string.Empty).ToList();
        var seenFavorite = (await MenuItemsAsync(context, seenRow)).FirstOrDefault(item => item.Header?.ToString() == "お気に入りに追加");
        if (seenFavorite is not { IsEnabled: false } || seenFavorite.ToolTip as string != "商品の情報がまだありません")
        {
            throw new InvalidOperationException($"名前だけのアバターの行の右クリック：{string.Join("、", seenHeaders)}");
        }

        list.ScrollIntoView(owned);
        await context.SettleAsync();
        Console.WriteLine($"  持っているアバターの行の右クリック：{string.Join("、", headers)}");
        Console.WriteLine($"  名前だけのアバターの行の右クリック：{string.Join("、", seenHeaders)}");
    }

    /// <summary>
    /// 行の右クリックのメニューに、開いたときと同じ宛先（その行）を渡し、見えている項目を返す。
    /// 台ではメニューを開けない（ポップアップは描けない）ので、開いたときに WPF が渡す物を手で渡す
    /// </summary>
    private static async Task<IReadOnlyList<MenuItem>> MenuItemsAsync(SceneContext context, ListBoxItem row)
    {
        var menu = row.ContextMenu ?? throw new InvalidOperationException("行に右クリックのメニューがありません。");
        menu.PlacementTarget = row;
        // 開いたときに本体が宛先を付け直して束縛を引き直す（ItemCardResources の OnCardMenuOpened）のと同じにする
        menu.DataContext = null;
        menu.DataContext = row.DataContext;
        ItemCardResources.ApplyCardMenuVisibility(menu, row.DataContext, hostCanSelect: false);
        await context.SettleAsync();
        return menu.Items.OfType<MenuItem>().Where(item => item.Visibility == Visibility.Visible).ToList();
    }

    private static void SetGroupsExpanded(FrameworkElement root, bool expanded)
    {
        foreach (var expander in Look.All<Expander>(root).Where(expander => expander.DataContext is System.Windows.Data.CollectionViewGroup))
        {
            expander.IsExpanded = expanded;
        }
    }

    /// <summary>行にカード（商品のカードか、名前だけの札）が見えているか。</summary>
    private static bool ShowsCard(ListBoxItem row)
        => Look.All<FrameworkElement>(row).Any(element => element.IsVisible
            && (element.DataContext is ItemCardViewModel
                || element is TextBlock { Text: "この名前の商品は手元にありません" }));
}

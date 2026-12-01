using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 検索画面：並べ替えの区切りの札（ユーザ判断 2026-10-01「7は付けよう。イメージは図書館やビデオショップの分類の為の偽アイテムだ」）。
///
/// まとまりのある順（カテゴリ・ショップ・公開日・入手日）で並べているとき、まとまりの最初の商品の前に札（<see cref="SortDivider"/>）を入れる。
/// 札は画面に出す並び（<see cref="_shown"/>）にだけ混ぜ、件数・選ぶ・まとめて操作は商品だけの並び（<see cref="_matches"/>）のまま。
/// </summary>
public sealed partial class SearchViewModel
{
    /// <summary>画面に出す並び（商品と札）。札を出さない並べ替えでは <see cref="_matches"/> と同じ物。</summary>
    private IReadOnlyList<object> _shown = [];

    /// <summary>
    /// <see cref="_shown"/> を作ったときの <see cref="_matches"/>。列数が変わっただけ（幅・カードの大きさ）なら、札を数え直さない。
    /// 並べ替え・絞り込み・設定の切り替えは、どれも <see cref="_matches"/> を作り直すので、同じ物かで見分けられる
    /// </summary>
    private List<ItemCardViewModel>? _shownFrom;

    /// <summary>札を鍵ごとに使い回す（<see cref="SortDivider"/> の注記）。</summary>
    private Dictionary<string, SortDivider> _dividers = new(StringComparer.Ordinal);

    /// <summary>リストに出す並び（商品と札）。カードの段と同じ並び。</summary>
    public IReadOnlyList<object> DisplayItems
    {
        get
        {
            EnsureShown();
            return _shown;
        }
    }

    /// <summary>
    /// 一覧の余白と札の右クリックの「まとまりごとに区切りを表示」（ユーザ指示 2026-11-06）。設定の「並べ替えたとき、まとまりごとに区切りを表示」と同じ値で、
    /// 読むのも書くのも設定（<see cref="AppSettings.ShowSortDividers"/>）。札を消すために設定の画面まで行かずに済むようにする
    /// </summary>
    public bool ShowSortDividers
    {
        get => _services.Settings.ShowSortDividers;
        set
        {
            if (value != _services.Settings.ShowSortDividers)
            {
                SetShowSortDividersAsync(value).Forget();
            }
        }
    }

    /// <summary>表示順のメニューの印を今の値から作り直す。区切りの印は設定の画面・右クリックでも変わるので、開く前に呼ぶ。</summary>
    public void RefreshSortMenu() => OnPropertyChanged(nameof(SortMenu));

    /// <summary>札の右クリックの項目（札が出ているので押すと消す）。</summary>
    /// <summary>ホイールで一覧を滑らかに流すか（設定。回すたびに画面が読む）。</summary>
    public bool SmoothScrolling => _services.Settings.SmoothScrolling;

    public RelayCommand HideSortDividersCommand => _hideSortDividers ??= new RelayCommand(() => ShowSortDividers = false);

    private RelayCommand? _hideSortDividers;

    /// <summary>
    /// 設定に書いてから一覧を組み直す。書き方は設定の画面と同じ <see cref="Core.Commands.UiCommand.ChangeSettings"/>（錠の中で今の設定に当てる）。
    /// 組み直しは検索の一覧だけでよい（札を出すのは検索だけ）。書けなかったときも、チェックは保存してある値を読み直して合わせる
    /// </summary>
    internal async Task SetShowSortDividersAsync(bool value)
    {
        try
        {
            await _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.ChangeSettings(settings => settings with { ShowSortDividers = value }));
        }
        finally
        {
            OnPropertyChanged(nameof(ShowSortDividers));
            RefreshSortMenu();
            ApplyFilters();
        }
    }

    /// <summary>
    /// 札のまとまりの商品（画面に出す並びで、その札の次から次の札の前まで）。札は鍵ごとに使い回すので、
    /// 札に範囲を持たせず、開くたびに今の並びから引く。並びに無い札（絞り込みで消えた）は空
    /// </summary>
    internal List<ItemCardViewModel> CardsOfDivider(SortDivider divider)
    {
        var shown = DisplayItems;
        var cards = new List<ItemCardViewModel>();
        var found = false;
        foreach (var entry in shown)
        {
            if (!found)
            {
                found = ReferenceEquals(entry, divider);
            }
            else if (entry is ItemCardViewModel card)
            {
                cards.Add(card);
            }
            else
            {
                break;
            }
        }

        return cards;
    }

    /// <summary>まとまりの商品が全部選ばれているか（札の右クリックの項目の言い方を替える。商品が無ければ false）。</summary>
    internal bool IsDividerAllSelected(SortDivider divider)
        => CardsOfDivider(divider) is { Count: > 0 } cards && cards.All(card => card.IsSelected);

    /// <summary>
    /// 札の右クリック「このまとまりをすべて選択」。Ctrl+クリックと同じく今の選択に足す（ほかの選択は外さない）。
    /// 全部選ばれているときは同じ項目が「このまとまりの選択を解除」になり、このまとまりだけを外す（Ctrl+クリックの足し引きに合わせた。
    /// 押せなくして理由を出すより、続けて押すと元に戻る方が分かりやすい）。起点は動かさない（「すべて選択」と同じ）
    /// </summary>
    internal void SelectDivider(SortDivider divider)
    {
        var cards = CardsOfDivider(divider);
        var select = !(cards.Count > 0 && cards.All(card => card.IsSelected));
        ChangeSelectionTogether(() =>
        {
            foreach (var card in cards)
            {
                card.IsSelected = select;
            }
        });
    }

    /// <summary>今出している札（試験・確かめ用）。</summary>
    internal IEnumerable<SortDivider> ShownDividers => DisplayItems.OfType<SortDivider>();

    private void EnsureShown()
    {
        if (ReferenceEquals(_shownFrom, _matches))
        {
            return;
        }

        _shownFrom = _matches;
        var next = WithDividers(_matches);

        // 並びが前と同じなら前の入れ物のまま渡す（メモ2-① 2026-10-02）。何も絞っていない条件を消した・切ったときのように
        // 結果が変わらない絞り直しで、リストに新しい並びを渡すと、行を全部組み直していた（作り物の200件で約90ms）。
        // 札は鍵ごとに使い回しているので、同じ物かは参照で比べられる
        if (!SameSequence(_shown, next))
        {
            _shown = next;
        }
    }

    private static bool SameSequence(IReadOnlyList<object> before, IReadOnlyList<object> after)
    {
        if (before.Count != after.Count)
        {
            return false;
        }

        for (var index = 0; index < before.Count; index++)
        {
            if (!ReferenceEquals(before[index], after[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 札を入れた並び。札を出さない並べ替え・設定で切っているときは、商品の並びをそのまま返す。
    /// まとまりが1つしか無くても札は出す（「全部が同じショップ」と分かるのも札の役目）。
    /// </summary>
    private IReadOnlyList<object> WithDividers(List<ItemCardViewModel> matches)
    {
        if (!_services.Settings.ShowSortDividers || matches.Count == 0 || GroupingOf(_sort.Kind) is not { } grouping)
        {
            _dividers.Clear();
            return matches;
        }

        var groups = ItemGroups.Split(matches, card => grouping.GroupOf(card.Item));
        _shopIcons = null;
        var shown = new List<object>(matches.Count + groups.Count);
        var used = new HashSet<string>(StringComparer.Ordinal);
        var kept = new Dictionary<string, SortDivider>(StringComparer.Ordinal);

        foreach (var group in groups)
        {
            // 並べ替えと切り方が食い違って同じ鍵が2回来たら、2枚目は別の札にする（同じ物が並びに2回入ると、段の組み方が見分けられない）
            var key = used.Add(group.Key) ? group.Key : $"{group.Key}#{group.Start}";
            var cacheKey = $"{grouping.Kind}|{key}";
            var shop = grouping.Kind == ShopKind ? ShopOfGroup(matches[group.Start].Item) : null;
            if (!_dividers.TryGetValue(cacheKey, out var divider) || divider.Label != group.Label || divider.Parent != group.Parent
                || divider.IconPath != shop?.IconPath)
            {
                divider = shop is null
                    ? new SortDivider(key, grouping.Kind, group.Label, group.Parent) { HideDividersCommand = HideSortDividersCommand }
                    : new SortDivider(key, grouping.Kind, group.Label, group.Parent)
                    {
                        HideDividersCommand = HideSortDividersCommand,
                        IconPath = shop.IconPath,
                        Thumbnails = _thumbnails,
                        OpenShopCommand = new RelayCommand(() => _main?.ShowShopAsync(shop.Subdomain).Forget()),
                        OpenInBoothCommand = shop.BoothUrl is { } url ? new RelayCommand(() => Services.Shell.OpenUrl(url)) : null,
                    };
            }

            divider.SelectGroup ??= () => SelectDivider(divider);
            divider.IsGroupAllSelected ??= () => IsDividerAllSelected(divider);
            kept[cacheKey] = divider;
            divider.Count = group.Count;
            shown.Add(divider);
            for (var index = group.Start; index < group.Start + group.Count; index++)
            {
                shown.Add(matches[index]);
            }
        }

        // 今の並びにある札だけを持ち越す（絞り込みで消えたまとまり・前の並べ替えの札を溜めない）
        _dividers = kept;
        return shown;
    }

    /// <summary>
    /// どの並べ替えで札を出すか（spec の「並べ替えの区切り」）。
    /// - カテゴリ・ショップ：頼まれた2つ（同じ値の商品が続く）
    /// - 公開日：年と月。新作の棚のように「いつ頃の物か」で区切る（仮決め 2026-10-01）
    /// - 入手日：公開日と同じ年と月（ユーザ判断 2026-10-01）。ほかの札と同じ1つの設定で出し入れする（ユーザ判断 2026-11-20：既定の並べ替えがカテゴリになり、入手日だけ分ける理由が無くなった）
    /// - 数の項目（価格・払った額・スキ数・容量・属性）は帯の切り方を決めないと区切れない。名前は読みが推定で、頭の字の境が誤る。
    ///   「最近」の足跡は「今日・今週」のように時計で切ることになる。どれも出さない（ユーザ判断 2026-10-01）
    /// </summary>
    private ItemGrouping? GroupingOf(SortKind kind) => kind switch
    {
        SortKind.Category => new ItemGrouping("カテゴリ", item => ItemGroups.CategoryOf(item, _services.Categories)),
        SortKind.Shop => new ItemGrouping(ShopKind, ItemGroups.ShopOf),
        SortKind.PublishedAt => new ItemGrouping("公開日", ItemGroups.PublishedOf),
        SortKind.AcquiredAt => new ItemGrouping("入手日", ItemGroups.AcquiredOf),
        _ => null,
    };

    private const string ShopKind = "ショップ";

    /// <summary>
    /// ショップの札に付けるショップ（メモ2-⑤）。まとまりの最初の商品から取る（同じショップ名でまとめているので、どの商品でも同じ店）。
    /// ショップの分からない商品（「ショップなし」）は null で、札は今までどおり押せない。
    /// アイコンの置き場は札を作り直すときに1回だけ列挙する（店ごとに列挙すると店の数だけ置き場をなめる・<see cref="Core.Storage.ShopIconIndex"/>）。
    /// </summary>
    private DividerShop? ShopOfGroup(ItemRecord item)
    {
        if (item.ShopSubdomain is not { Length: > 0 } subdomain)
        {
            return null;
        }

        _shopIcons ??= _services.Paths.ReadShopIconIndex();

        // 手元だけのショップ（local-）には BOOTH のページが無い。どの URL を使うかは商品ページのショップ名の中クリックと同じ（BoothLinks）。
        // 記録の URL は手で直せる JSON なので、https で BOOTH のホストの物だけ使う
        var url = Core.Booth.BoothLinks.ShopPage(item);
        return new DividerShop(subdomain, _shopIcons.FindIcon(subdomain), url);
    }

    /// <summary>札を作り直す1回の間だけ持つ、アイコンの置き場の表。</summary>
    private Core.Storage.ShopIconIndex? _shopIcons;

    private sealed record DividerShop(string Subdomain, string? IconPath, string? BoothUrl);

    private sealed record ItemGrouping(string Kind, Func<ItemRecord, (string Key, string Label, string? Parent)> GroupOf);
}

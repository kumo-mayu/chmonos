using System.IO;
using Chmonos.App.Services;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

/// <summary>検索画面：絞り込み・広げ・並べ替え・カードの組み立て</summary>
public sealed partial class SearchViewModel
{
    /// <summary>
    /// 「条件をクリア」。文字列を消し、条件の値を何も絞らない形に戻す。**追加した条件そのものは残す**
    /// （どれを使うかは人が選んだ物で、クリアは値を戻すこと）。
    /// </summary>
    private void ClearFilters(bool apply = true)
    {
        _queryText = string.Empty;
        _queryNode = new Core.Services.SearchNode.All();
        ClearWidening();

        foreach (var module in Modules)
        {
            // 除くも外す（足したときの姿に戻す）。残すと、ほかの画面からの入口で入れた値が「除く」で効いてしまう
            module.SetExcludedQuietly(false);
            module.Clear();
        }

        OnPropertyChanged(nameof(QueryText));
        SaveModulesLater();

        if (apply)
        {
            ApplyFilters();
        }
    }

    /// <summary>最後に絞り込んだ日（使う人の時刻で）。日が替わったかを見る。</summary>
    private DateOnly? _filteredOn;

    /// <summary>
    /// 日が替わっていて「最近」の条件があれば、絞り直す。今日・何日の数えは絞り込みの時に決まるので、
    /// 開いたまま日をまたぐと、昨日になった商品が「今日」に残り、帯も前の日のままだった。
    /// 窓が手前に来たときと、検索の画面へ戻ったときに呼ぶ（日をまたぐ時刻に見張りは置かない。見ていない間は古くても困らない）
    /// </summary>
    internal void NoteMaybeNewDay()
    {
        if (_filteredOn is { } day
            && day != DateOnly.FromDateTime(Clock().LocalDateTime)
            && Modules.OfType<RecentModule>().Any())
        {
            ApplyFilters();
        }
    }

    /// <summary>
    /// 「最近」の条件を置いている・閲覧日か送信日で並べているなら、絞り直す。検索の画面へ戻ったときに呼ぶ。
    /// 商品を開く・Unity へ送ると足跡が増えるが、検索はそれを知らないので、前はナビの「検索」で戻っても古い結果と並びのままだった。
    /// 使っていなければ足跡を読まない
    /// </summary>
    /// <returns>絞り直したか。</returns>
    internal bool NoteMaybeRecentChanged()
    {
        if (!NeedsRecent() && _sort.Kind is not (SortKind.RecentlyUsed or SortKind.RecentlyViewed))
        {
            return false;
        }

        ApplyFilters();
        return true;
    }

    /// <summary>絞り込んだ回数（試験が、1回の操作で全件を2回照らしていないかを見る）。</summary>
    internal int FilterRuns { get; private set; }

    private void ApplyFilters()
    {
        FilterRuns++;
        SaveSortIfChanged();
        RefreshCardInfo();

        // 足跡は1回だけ読んで、この絞り込みの間は使い回す。
        // 1商品ごとに読み直すと、件数に比例してファイルを開くことになる
        _recentTimes = NeedsRecent() ? LoadRecentTimes() : null;

        // 改変はファイルを読むので待てない。**読めたらもう一度絞り込む**——
        // 一度きりの読みにしておくと、条件を積んだ直後だけ0件に見える
        if (NeedsModifications())
        {
            EnsureModificationsLoaded();
        }

        // プロジェクトの中を調べるのも待てない。調べ終えたらもう一度絞り込む
        _applyingFilters = true;
        try
        {
            EnsureProjectContents();
        }
        finally
        {
            _applyingFilters = false;
        }

        _matches = FilterMatches();
        _filteredOn = DateOnly.FromDateTime((_moduleContext?.Now ?? Clock()).LocalDateTime);
        RefreshRecentModules();

        // 0件のときにスイッチのせいかを見るのは、全商品をもう1回照らす。読むたびに照らさないよう、ここで1回だけ決める
        _openUnityEmptyHint = OpenUnityEmptyHint();
        NotifyOpenUnitySwitch();

        // 別表記は「別表記でも検索」を入れているときだけ広げる。前は0件のときに自動で広げていたが、
        // 切っているのに広げると切っている意味が無い（ユーザ判断）。0件の所にボタンを出す
        if (_searchAlternates)
        {
            TryWiden();
        }

        RefreshFacetCounts();
        RebuildRows();

        OnPropertyChanged(nameof(ResultSummary));
        OnPropertyChanged(nameof(QueryNotice));
        OnPropertyChanged(nameof(HasQueryNotice));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ShowsWidenOffer));
        OnPropertyChanged(nameof(FilterSummary));
        OnPropertyChanged(nameof(ActiveFilterCount));
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(EmptyHint));
        OnPropertyChanged(nameof(EmptyClearTail));
        OnPropertyChanged(nameof(ShowsEmptyClear));

        // 条件・文字・表示順が変わると、今の検索と同じ保存した検索も変わる
        RefreshSavedCurrent();
    }

    /// <summary>今の条件で全商品を照らし、並べる。照らす材料（改変・足跡・素体の索引）はこの1回で使い回す。</summary>
    private List<ItemCardViewModel> FilterMatches()
    {
        // 非表示は、非表示の条件を足して効かせていなければ隠す（今までどおり・ユーザ判断）
        // 検索欄に is:hidden と書いたときも隠さない（書いたのに0件になるので。ユーザ判断・記法の追加）。
        // R-18 は設定で隠している物なので、is:r18 と書いても出さない
        _allowsHidden = Modules.Any(module => module.Kind == SearchModuleKind.Hidden && module.IsEnabled)
            || Core.Services.SearchQuery.Mentions(_queryNode, Core.Services.SearchField.Is, "hidden");
        _hiddenCount = _allowsHidden ? 0 : _allItems.Count(item => item.Local.IsHidden);
        _moduleContext = CreateModuleContext();
        _searchFacts = CreateSearchFacts();

        // 結果と選択肢の件数の材料を、全商品を1回なめて同時に作る
        _filterPass = SearchFilterPass.Run(_allItems, Modules, item => PassesBase(item) && MatchesQuery(item) && PassesOpenUnity(item), _moduleContext);

        return SortItems(_filterPass.Matches)
            .Select(item => _cards[item.Id])
            .ToList();
    }

    /// <summary>最後の絞り込みの1回。選択肢の件数はこれから数える。</summary>
    private SearchFilterPass? _filterPass;

    /// <summary>広げて探したときに使った別表記。0件でなければ空。</summary>
    private Core.Services.SearchNode? _widenedNode;

    private readonly Dictionary<string, List<Core.Search.BridgeCandidate>> _widenedTerms = [];

    /// <summary>
    /// 打った語の別表記でもう一度探す。
    ///
    /// 索引を組むのに数秒かかることがあるので、**別のスレッドで**動かして
    /// 出来たら結果を差し替える。打っている手は止めない。
    /// </summary>
    private void TryWiden()
    {
        var node = _queryNode;
        if (node is Core.Services.SearchNode.All || !_services.Bridge.IsAvailable)
        {
            ClearWidening();
            return;
        }

        var token = ++_widenToken;
        var options = _bridgeOptions;
        var useCoined = _useCoined;

        Task.Run(() =>
        {
            var used = new Dictionary<string, List<Core.Search.BridgeCandidate>>(StringComparer.Ordinal);
            var widened = options.Any ? _services.Bridge.Widen(node, used, options) : node;

            // 造語変換は語を作らず、商品名の読みで照らすだけ。別表記が1つも作れなくても照らし直す
            if (used.Count == 0 && !useCoined)
            {
                return;
            }

            RunOnUiThread(() =>
            {
                // 待っている間に打ち直されていたら捨てる
                if (token != _widenToken || !_searchAlternates)
                {
                    return;
                }

                _widenedNode = widened;
                _widenedTerms.Clear();
                foreach (var (term, candidates) in used)
                {
                    _widenedTerms[term] = candidates;
                }

                RefreshSearchOptions();
                _matches = FilterMatches();

                if (_matches.Count == 0)
                {
                    // 広げても出なかった。広げた印は出さない（何も変わっていないので）
                    ClearWidening();
                }

                // 広げた結果でも件数の内訳は合っていてほしい
                RefreshFacetCounts();
                RebuildRows();
                OnPropertyChanged(nameof(ResultSummary));
                OnPropertyChanged(nameof(IsEmpty));
                OnPropertyChanged(nameof(ShowsWidenOffer));
                OnPropertyChanged(nameof(WidenedText));
                OnPropertyChanged(nameof(HasWidened));
                OnPropertyChanged(nameof(EmptyHint));
                OnPropertyChanged(nameof(EmptyClearTail));
                OnPropertyChanged(nameof(ShowsEmptyClear));
            });
        }).Forget();
    }

    private int _widenToken;

    private void ClearWidening()
    {
        if (_widenedNode is null && _widenedTerms.Count == 0)
        {
            return;
        }

        _widenedNode = null;
        _widenedTerms.Clear();
        RefreshSearchOptions();
        OnPropertyChanged(nameof(WidenedText));
        OnPropertyChanged(nameof(HasWidened));
    }

    public bool HasWidened => _widenedTerms.Count > 0;

    /// <summary>
    /// 検索欄に書いた記法が効かない理由（無ければ空）。設定で R-18 を隠しているときの is:r18 は、書いても出ない
    /// （設定の方が守り）。黙って0件にすると理由が分からないので、絞り込みの条件と同じく理由を言う（ユーザ判断）
    /// </summary>
    public string QueryNotice
        => !_services.Settings.ShowAdult
           && (Core.Services.SearchQuery.Mentions(_queryNode, Core.Services.SearchField.Is, "r18")
               || Core.Services.SearchQuery.Mentions(_queryNode, Core.Services.SearchField.Is, "r-18"))
            ? "R-18 の商品は、設定で表示しないようにしています。"
            : string.Empty;

    public bool HasQueryNotice => QueryNotice.Length > 0;

    /// <summary>
    /// 何で当たったかを1行で出す。
    /// **辞書は引いた結果を説明できる**のが埋め込みとの分かれ目なので、説明を捨てない。
    /// </summary>
    public string WidenedText
    {
        get
        {
            if (_widenedTerms.Count == 0)
            {
                return string.Empty;
            }

            var parts = _widenedTerms.Select(entry =>
                $"「{entry.Key}」を {string.Join("・", entry.Value.Take(4).Select(c => c.Text))}");

            return string.Join(" / ", parts) + " としても探しました。";
        }
    }

    /// <summary>
    /// 今どの条件で絞っているかを1行で示す。
    /// 「なぜこの結果になったか」が結果の隣で読めるようにするため。
    /// </summary>
    public string FilterSummary => string.Join(" / ", OpenUnityFilterOn ? FilterParts().Prepend("開いているUnity") : FilterParts());

    /// <summary>
    /// 効いている条件の数。畳んだパネルに出す。
    /// 畳むと条件そのものが見えなくなるので、数だけでも残さないと
    /// 「なぜか商品が少ない」の原因を探す場所が無くなる。
    /// スイッチ「開いているUnity」で絞っているときも1つと数える（条件のパネルには並ばないので、数と要約にだけ出る）。
    /// </summary>
    public int ActiveFilterCount => Modules.Count(module => module.IsActive) + (OpenUnityFilterOn ? 1 : 0);

    /// <summary>
    /// 効いている条件を照らす単位（<see cref="SearchFilterPass"/> のまとまり）ごとに文にする。
    /// 和集合でつなぐ同じ種類（範囲・日付）の除かない物は「・」で1つにまとめる（「・」はどれか）——
    /// 「 / 」で並べると、ほかの条件と同じく全部に当てはまる物に読める。除く物はそれぞれ「除く：」で続ける。
    /// </summary>
    private List<string> FilterParts()
        => SearchFilterPass.Units(Modules.Where(module => module.IsActive), CreateModuleContext())
            .SelectMany(unit =>
            {
                var included = unit.Members.Where(module => !module.IsExcluded).Select(module => module.SummaryText).ToList();
                var excluded = unit.Members.Where(module => module.IsExcluded).Select(module => module.SummaryText);
                return (included.Count == 0 ? [] : new[] { string.Join("・", included) }).Concat(excluded);
            })
            .ToList();

    public bool HasActiveFilters => ActiveFilterCount > 0;

    /// <summary>
    /// 0件のときの案内。絞って0件なのか、そもそも空なのかで次にやることが違う。
    /// </summary>
    public string EmptyHint => _allItems.Count == 0
        ? "「取り込み」からフォルダを読み込んでください"
        : _openUnityEmptyHint is { } openUnity
            ? openUnity
        : HasActiveFilters || _queryText.Trim().Length > 0
            ? ClearHintHead + "で全件に戻ります"
            : "「取り込み」からフォルダを読み込んでください";

    private const string ClearHintHead = "「条件をクリア」";

    /// <summary>
    /// 0件の文が「条件をクリア」で始まるとき、その後ろの文（「で全件に戻ります」）。null なら文は普通の1文のまま。
    /// 画面は頭の「条件をクリア」をボタンにして続きを並べる（ユーザ判断）。
    /// 左の欄を畳んでいても押せる（前は欄の中のボタンまで開く必要があった）
    /// </summary>
    public string? EmptyClearTail => EmptyHint.StartsWith(ClearHintHead, StringComparison.Ordinal)
        ? EmptyHint[ClearHintHead.Length..]
        : null;

    public bool ShowsEmptyClear => EmptyClearTail is not null;

    /// <summary>
    /// 絞り込み結果を、現在の列数で行に切り直す。
    ///
    /// **行を全部消して作り直さない。**作り直すと見えている行のカードの見た目が全部作り直され、
    /// 列数が変わるたび（ナビや絞り込みを畳むたび）に画面が 146〜380ms 固まった（実測）。
    /// 並びの合っているカードには触らず、ずれた所だけを抜き差しする。
    /// 列が8から9に増えると、行 k で作り直すのは k+1 枚だけになる（見えている5行なら45枚→15枚）。
    /// カードの ViewModel は使い回している（<c>_cards</c>）ので、同じ商品は同じ物として比べられる。
    /// </summary>
    private void RebuildRows()
    {
        // リストで出しているときは、同じ並び（商品と並べ替えの区切りの札）をそのまま渡す
        OnPropertyChanged(nameof(ListItems));
        OnPropertyChanged(nameof(DisplayItems));
        OnPropertyChanged(nameof(ListViewItems));

        CardRowLayout.Apply(Rows, DisplayItems, _columns, () => new CardRow(), row => row.Cards);
    }

    /// <summary>
    /// 設定と非表示で、条件より先に外す商品。
    /// **前は検索画面だけ外していなかった**（設定「R-18 の商品を表示する」を切っても、非表示にしても検索には出ていた）。
    /// </summary>
    private bool PassesBase(ItemRecord item)
        => (_allowsHidden || !item.Local.IsHidden) && (_services.Settings.ShowAdult || !item.Booth.IsAdult);

    /// <summary>
    /// 選択肢の横に出す件数を数え直す。
    ///
    /// 数えるのは「今の他の条件を適用した後」の件数。全体の件数だと、押してから0件と分かる。
    /// ただし自分の条件は自分を除いて数える。含めて数えると、選んだ瞬間に同じ条件の他の選択肢が全部0件になる。
    /// 相手の商品は絞り込みの1回（<see cref="SearchFilterPass"/>）が作ってある。
    /// </summary>
    private void RefreshFacetCounts()
    {
        var context = _moduleContext ??= CreateModuleContext();
        var pass = _filterPass ??= SearchFilterPass.Run(_allItems, Modules, item => PassesBase(item) && MatchesQuery(item) && PassesOpenUnity(item), context);
        foreach (var module in Modules)
        {
            module.RefreshCounts(pass.OthersFor(module), context);
        }
    }

    private bool MatchesQuery(ItemRecord item)
        => !_haystacks.TryGetValue(item.Id, out var haystack)
            // 読みは広げていて造語変換が入のときだけ見る（_searchOptions.IncludeReadings）。組み立てた「あり得る読み」には
            // 外れも混じるので、普段の検索から当たると「なぜこれが出たのか」が説明できなくなる
            || Core.Services.SearchQuery.Matches(_widenedNode ?? _queryNode, haystack, _searchOptions, _searchFacts ??= CreateSearchFacts());

    /// <summary>
    /// この絞り込みで足跡が要るか。
    ///
    /// 積んでいなければ読まない。関係の無い検索でファイルを開く理由が無い。
    /// 積んでいれば、絞っていない間（「条件をクリア」の後の両方に印）も読む——「記録のある商品（n）」「記録の無い商品（n）」の件数に要る。
    /// 読まないと、記録のある商品が0件・記録の無い商品が全件と数えてしまう。左のチェックを外した間も、件数と帯は出ているので読む
    /// （帯は <see cref="RefreshRecentModules"/> がどのみち足跡を読むので、重さは変わらない）。
    /// </summary>
    private bool NeedsRecent() => Modules.Any(module => module is RecentModule);

    /// <summary>足跡を1回だけ読んで3種類に分ける（前は種類ごとに読み直していた）。</summary>
    private RecentTimes LoadRecentTimes() => _services.Recent.AllTimes();

    /// <summary>改変を読む必要があるか。改変・Unityプロジェクトの条件を足しているか、改変に使った回数で並べているときだけ読む。</summary>
    private bool NeedsModifications()
        => _sort.Kind == SortKind.ModificationCount
            || Modules.Any(module => module.Kind is SearchModuleKind.Modification or SearchModuleKind.UnityProject);

    /// <summary>試験の継ぎ目：裏で改変を読み終えた直後に呼ぶ（読んだスレッドを見る・反映の前に止める）。</summary>
    internal Func<Task>? AfterModificationsRead { get; set; }

    private async Task LoadModificationUsageAsync(int generation)
    {
        ModificationUsage usage;
        try
        {
            // 裏で読む（ユーザ判断）。画面のスレッドで読むと、1回目は 12件でも約150ms、冷えた1000件では約1.9秒
            // 画面が止まった（docs/spec/search-filters.md）。続きが1ファイルごとに画面のスレッドへ戻るので、まとめて裏へ出す
            usage = await Task.Run(async () =>
            {
                var read = ModificationUsage.From((await _services.Modifications.LoadAllAsync()).Modifications);
                if (AfterModificationsRead is { } hook)
                {
                    await hook();
                }

                return read;
            });
        }
        catch (Exception exception)
        {
            // 読めなくても「空」で置く。null のままだと読み直しを繰り返し、「読んでいます」も残り続ける
            if (exception is not (IOException or UnauthorizedAccessException))
            {
                Core.Diagnostics.AppLog.Error("検索の改変を読む", exception);
            }

            usage = ModificationUsage.Empty;
        }

        RunOnUiThread(() =>
        {
            _loadingModifications = false;
            if (generation != _modificationsGeneration)
            {
                // 読んでいる間に改変が変わった。変わる前に読んだ結果で上書きせず、読み直す
                if (NeedsModifications())
                {
                    EnsureModificationsLoaded();
                }
                else
                {
                    ShowModificationsWaiting();
                }

                return;
            }

            _modificationUsage = usage;
            _modificationsStale = false;
            ShowModificationsWaiting();

            foreach (var module in Modules.Where(module => module.Kind is SearchModuleKind.Modification or SearchModuleKind.UnityProject))
            {
                RefreshModuleSource(module);
            }

            ApplyFilters();
        });
    }

    /// <summary>
    /// 改変が変わったので、読み直す。
    ///
    /// 改変は別の画面で増えたり減ったりする。持ち続けると
    /// 「作ったのに絞り込みに出ない」が起きる。
    /// </summary>
    public void NoteModificationsChanged()
    {
        _modificationsStale = true;
        _modificationsGeneration++;
        if (NeedsModifications())
        {
            EnsureModificationsLoaded();
        }
    }

    /// <summary>その並び順が「最近」の足跡を見るものなら、どの種類か。</summary>
    private static Core.Services.RecentKind? RecentKindOf(SortKind kind) => kind switch
    {
        SortKind.RecentlyAdded => Core.Services.RecentKind.Added,
        SortKind.RecentlyUsed => Core.Services.RecentKind.Used,
        SortKind.RecentlyViewed => Core.Services.RecentKind.Viewed,
        _ => null,
    };

    /// <summary>
    /// 表示順を適用する。属性で並べたときは、未評価を昇順・降順どちらでも常に末尾に置く。
    /// 未評価は「値が小さい」のではなく「値が無い」ので、0として混ぜると誤読させる。
    /// </summary>
    private IEnumerable<ItemRecord> SortItems(IEnumerable<ItemRecord> items)
    {
        var sort = _sort;

        // 並べ方の決まり（値が無い商品を向きによらず後ろにまとめる・同じ値の中の2つ目の鍵・名前の読みの順）は
        // Core の ItemOrder にある（試験付き）。ここは選んだ項目を呼び分けるだけ
        var names = _services.NameOrder;
        var descending = sort.Descending;

        if (sort.Kind == SortKind.Attribute && sort.AttributeName is { } attributeName)
        {
            return Core.Services.ItemOrder.ByAttribute(items, attributeName, descending, names);
        }

        if (RecentKindOf(sort.Kind) is { } recentKind)
        {
            return Core.Services.ItemOrder.ByTime(items, _services.Recent.Times(recentKind), descending, names);
        }

        if (sort.Kind == SortKind.Extension)
        {
            var field = Core.Services.ExtensionCondition.ParseReference(sort.ExtensionField) is { } reference
                ? _services.Store.Extensions.SearchIndex.Current.Field(reference.Namespace, reference.Key)
                : null;
            return Core.Services.ItemOrder.ByExtension(items, field, descending, names);
        }

        return sort.Kind switch
        {
            SortKind.Name => Core.Services.ItemOrder.ByName(items, descending, names),
            SortKind.Size => Core.Services.ItemOrder.BySize(items, descending, names),
            SortKind.WishList => Core.Services.ItemOrder.ByWishList(items, descending, names),
            // 改変をまだ読んでいなければ、どれも0回として並べる。読めたら絞り直すので並びも直る（LoadModificationUsageAsync）
            SortKind.ModificationCount => Core.Services.ItemOrder.ByCount(
                items, itemId => _modificationUsage?.UseCounts.GetValueOrDefault(itemId) ?? 0, descending, names),
            SortKind.SelfPaid => Core.Services.ItemOrder.BySelfPaid(items, descending, names),
            SortKind.PublishedAt => Core.Services.ItemOrder.ByPublished(items, descending, names),
            SortKind.BoothPrice => Core.Services.ItemOrder.ByBoothPrice(items, descending, names),
            SortKind.Shop => Core.Services.ItemOrder.ByShop(items, descending, names),
            SortKind.Category => Core.Services.ItemOrder.ByCategory(items, _services.Categories, descending, names),
            _ => Core.Services.ItemOrder.ByAcquired(items, descending, names),
        };
    }

    /// <param name="info">札の決め方。検索の一覧のカード（既定）は並べ替えの属性を先に出し、ほかの画面へ渡すカードは <see cref="_plainCardInfo"/>。</param>
    internal ItemCardViewModel ToCard(ItemRecord item, CardInfoContext? info = null)
        => ToCard(
            item,
            _main?.IsImporting == true
                && _services.Settings.SaveImages
                && item.Booth.Images.Count > 0
                && !_thumbnails.ListFiles(_services.Paths.ItemImagesDir(item.Id)).Any(),
            info);

    /// <summary>
    /// 読み直しで前のカードをそのまま使えるか。記録が同じでも、カードは記録の外の値
    /// （③待ちか・絵が届いたか・設定のサムネイルの役割と札の出し方）も映しているので、それも前と同じときだけ
    /// </summary>
    private bool CardStillFits(ItemCardViewModel card, ItemRecord item, bool imagePending)
        => card.IsAwaitingDetection == (_main?.IsAwaitingDetection(item.Id) == true)
           && card.IsImagePending == imagePending
           && card.ThumbnailRole == _services.Settings.ThumbnailRole;

    /// <param name="imagePending">取り込みの途中で、絵がまだ1枚も無いか。フォルダを見るのは呼び手（読み直しは裏でまとめて見る）。</param>
    private ItemCardViewModel ToCard(ItemRecord item, bool imagePending, CardInfoContext? info = null)
    {
        // 取り込みの③がまだの商品は「未編集」ではなく「取り込み中」と出す
        var awaiting = _main?.IsAwaitingDetection(item.Id) == true;

        return new ItemCardViewModel(
            item,
            _thumbnails,
            _services.Paths.ItemImagesDir(item.Id),
            _services.Settings.ThumbnailRole,
            _services.Settings.ShowRemovedBoothImages)
        {
            Name = item.DisplayName,
            ShopName = item.Booth.Shop?.Name ?? string.Empty,
            SizeText = item.IsOwned ? Core.Models.DisplayText.Size(item.OwnedSizeBytes) : "未取得",
            IsOwned = item.IsOwned,
            NeedsEdit = item.Local.UserTags.Count == 0 && !awaiting,
            IsAwaitingDetection = awaiting,
            // 取り込みの途中で、絵がまだ1枚も無い。灰色の枠だけだと壊れて見える
            // 画像を保存しない設定では絵は来ないので、「取得中」と言うと嘘になる
            IsImagePending = imagePending,
            HasMissingFile = item.HasMissingFile,
            HasAllFilesMissing = item.HasAllFilesMissing,
            IsDetached = _detachedIds.Contains(item.Id),
            InfoContext = info ?? _cardInfo,
        };
    }

    /// <summary>
    /// 検索の一覧のカードの札の決め方（並べ替えに属性を使っているときは、その属性を先に出す）。
    /// カードは使い回すので、カードごとに写さず1つを指させ、変わったら知らせる
    /// </summary>
    private readonly CardInfoContext _cardInfo = new();

    /// <summary>ほかの画面（フォルダの右・アバター・タグと属性の管理など）へ渡すカードの札の決め方。検索の並べ替えは持ち込まない。</summary>
    private readonly CardInfoContext _plainCardInfo = new();

    /// <summary>ほかの画面が自分で作るカード（ショップの中）に渡す札の決め方。</summary>
    internal CardInfoContext PlainCardInfo => _plainCardInfo;

    /// <summary>
    /// 札の決め方を今の設定・属性の並び・並べ替えに合わせる。絞り込みのたびに呼ぶ（並べ替え・読み直し・設定の後はどれも絞り込み直す）。
    /// 前と同じなら何もしない（打つたびに数千枚へ知らせない）
    /// </summary>
    private void RefreshCardInfo()
    {
        var settings = _services.Settings;
        var sortAttribute = _sort.Kind == SortKind.Attribute ? _sort.AttributeName : null;
        _cardInfo.PeekDelayMs = _plainCardInfo.PeekDelayMs = Math.Max(0, settings.GalleryHoverDelayMs);
        // カードの高さ（属性の段の有無）も同じ所で替える。札の作り直しと同じ歩みで替わり、段が畳まれたまま札だけ残る瞬間を作らない
        global::Chmonos.App.Services.CardMetrics.ApplyShowAttributes(settings.ShowCardAttributes);
        _plainCardInfo.Update(CardInfoOptions.Build(settings.CardAttributes, _attributeNames, null, settings.ShowSubTagsInList, settings.ShowCardAttributes));
        if (_cardInfo.Update(CardInfoOptions.Build(settings.CardAttributes, _attributeNames, sortAttribute, settings.ShowSubTagsInList, settings.ShowCardAttributes)))
        {
            foreach (var card in _cards.Values)
            {
                card.NoteInfoChanged();
            }
        }
    }
}

using System.Text.RegularExpressions;
using Chmonos.Core.Booth;

namespace Chmonos.Core.Resolution;

/// <summary>
/// 自動検索の進み具合。<see cref="Total"/> が0なら件数の分からない段階（準備中）。
/// 1件ずつ間隔を空けて取りに行くので、黙って待たせると止まったように見える。
/// </summary>
public sealed record ResolveProgress(string Phase, int Current, int Total)
{
    public bool HasTotal => Total > 0;
}

public sealed class ResolutionCandidate
{
    public required string ItemId { get; init; }

    public string? Name { get; init; }

    public string? ShopName { get; init; }

    public string? ShopSubdomain { get; init; }

    public int Score { get; init; }

    /// <summary>なぜこの候補なのかの根拠。UIでそのまま見せる。</summary>
    public IReadOnlyList<string> Reasons { get; init; } = [];

    /// <summary>
    /// <see cref="Score"/> のうち、フォルダの置き方（<c>docs/spec/folder-layout.md</c>）から足した点。並びにだけ効かせ、<see cref="IsStrong"/> には数えない。
    /// 名前とショップが両方フォルダ名と一致した1位の外れは、ファイルが別の商品のフォルダに入っていた物で、一致の型では見分けられなかった
    /// （置き方に合う60本で外れ1/42、合わない30本で外れ4/4。research §21）
    /// </summary>
    public int LayoutPoints { get; init; }

    /// <summary>
    /// 点数付けで取った商品の JSON から残す、カテゴリ（「親 / 子」）・最安の価格・公開日。
    /// 未確定の候補の行に出し、行の「登録」で下見（<c>PreviewItem</c>）の問い合わせを省くため（ユーザ判断 2026-12-11「自動で取ってくる時にどうせ取得している情報」）。
    /// **新しく問い合わせて足さない**：点数付けで取った応答から写すだけ。前の版の控えには無いので null のことがある（行は名前とショップだけ出す）
    /// </summary>
    public string? CategoryText { get; init; }

    /// <inheritdoc cref="CategoryText"/>
    public int? Price { get; init; }

    /// <inheritdoc cref="CategoryText"/>
    public DateTimeOffset? PublishedAt { get; init; }

    /// <summary>点数付けの後で情報や点を足すとき、ほかの値を落とさずに写す（足した欄を写し忘れると、その候補だけ情報が消える）。</summary>
    internal ResolutionCandidate With(int addedPoints = 0, IEnumerable<string>? addedReasons = null, Services.ItemPreview? info = null) => new()
    {
        ItemId = ItemId,
        Name = Name,
        ShopName = ShopName,
        ShopSubdomain = ShopSubdomain,
        Score = Score + addedPoints,
        LayoutPoints = LayoutPoints + addedPoints,
        Reasons = addedReasons is null ? Reasons : [.. Reasons, .. addedReasons],
        CategoryText = info is null ? CategoryText : info.CategoryText,
        Price = info is null ? Price : info.Price,
        PublishedAt = info is null ? PublishedAt : info.PublishedAt,
    };

    /// <summary>
    /// 自動で確定してよい水準の裏付けがあるか。
    ///
    /// 閾値を7にしているのは実測の結果。5にすると、同じ作者の別商品
    /// （ショップ名は一致するが商品が違う）が「裏付けあり」に紛れ込んだ。
    /// ショップの一致はショップの証拠であって商品の証拠ではないので、
    /// 商品名側の裏付けも重ねて要求する。
    ///
    /// 点数から計算で出せるので、控え（<see cref="CandidateSearchCache"/>）には書かない。
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsStrong => Score - LayoutPoints >= 7;
}

/// <summary>
/// Zone.Identifier とZIP内テキストで決められなかったファイルに、候補を提示する。
///
/// 実測（Brave経由で落とした既存ライブラリ）では、この2つの手掛かりだけでは48本中1本しか解決できなかった。
/// 一方で、ファイル名からBOOTH内検索を引くと正解が1位に出ること、
/// <c>.unitypackage</c> の作者名前空間がショップ名と一致することが分かったので、
/// 「検索で候補を出し、ローカルの手掛かりで検証する」形にしている。
///
/// 発見（検索）は多少雑でよく、精度は検証側で担保する。
/// </summary>
/// <summary>
/// 候補と、**BOOTH に届いたかどうか**（ユーザ判断 2026-09-20・E3）。
/// 届かなかったのを「候補がありません」と同じ文で出すと、次の一手（商品IDを直接入れる）が
/// 誤った前提に立つ——実際は待ってもう一度押せばよい。
/// </summary>
public sealed record ResolutionProposal(IReadOnlyList<ResolutionCandidate> Candidates, bool BoothUnreachable);

public sealed partial class FallbackResolver
{
    private const int MaxCandidates = 3;

    /// <summary>BOOTH の検索の1ページの件数。これだけ埋まっていれば続きのページがある。</summary>
    private const int SearchPageSize = 60;

    /// <summary>
    /// 引き直しでも裏付けが出ず、ファイル名の最初の1語の検索が1ページ（60件）埋まっていたら、その2ページ目も見る。
    /// 「商品名_アバター名」のように検索語の一部だけが商品名にある物は、最初の1語だけで引くと
    /// 同じ語の商品で60件が埋まり、正解が1ページ目に入らない（research §18 で36本）。
    /// 1ファイルにつき検索1本と商品JSON3本まで増える。
    /// </summary>
    public bool SearchSecondPage { get; init; }

    /// <summary>
    /// 検索結果の商品カードに付く属性。
    /// ページには推薦枠やヘッダのリンクも含まれるため、単純に <c>/items/{id}</c> を拾うと
    /// 検索語と無関係な商品が先に並んでしまう（実測で全ての検索語が同じ3件を返した）。
    /// </summary>
    private static readonly Regex ProductIdRegex = new(@"data-product-id=""(\d+)""", RegexOptions.Compiled);

    private static readonly Regex ItemLinkRegex = new(@"/items/(\d+)", RegexOptions.Compiled);
    private static readonly Regex NonAlphanumericRegex = new(@"[^\p{L}\p{N}]", RegexOptions.Compiled);

    private readonly IBoothClient _client;
    private readonly Search.SearchBridge? _bridge;
    private readonly Search.KanjiReadings? _readings;
    private readonly Func<Models.AvatarRegistry>? _avatarRegistry;

    /// <param name="bridge">読みから別表記を作るもの。渡さなければ読みの照合をしないだけ。</param>
    /// <param name="readings">商品名の読みを作るもの。造語の照合に要る。</param>
    /// <param name="avatarRegistry">
    /// 手元の登録簿を読むもの。渡せばファイル名の中のアバターの名前を検索語から外す（<see cref="AvatarTokens"/>）。
    /// 検索のたびに読む（取り込みで登録簿は増える）。
    /// </param>
    public FallbackResolver(
        IBoothClient client,
        Search.SearchBridge? bridge = null,
        Search.KanjiReadings? readings = null,
        Func<Models.AvatarRegistry>? avatarRegistry = null)
    {
        _client = client;
        _bridge = bridge;
        _readings = readings;
        _avatarRegistry = avatarRegistry;
        _shopLists = new ShopItemList(client);
    }

    /// <summary>ショップの商品一覧（置き方の指定でショップが分かったとき）。起動している間だけ覚える。</summary>
    private readonly ShopItemList _shopLists;

    /// <summary>検索結果の商品カード1枚。名前とショップが載っているので、通信せずに並べ直せる。</summary>
    public sealed record SearchCard(string ItemId, string Name, string ShopSubdomain);

    private static readonly Regex CardTagRegex = new(@"<li[^>]*class=""item-card[^""]*""[^>]*>", RegexOptions.Compiled);

    /// <summary>カードの見出しのリンク。商品名が切らずに入っている。</summary>
    private static readonly Regex CardTitleRegex = new(
        @"class=""item-card__title-anchor[^""]*""[^>]*>([^<]*)</a>", RegexOptions.Compiled);

    /// <summary>
    /// 検索結果HTMLから商品カードを表示順に取り出す。
    ///
    /// 名前はカードの見出しから取る。<c>data-product-name</c> は25字前後で「…」に切られていて、
    /// 長い商品名の後ろの語（「〇〇 - Long Na...」の Name）が並べ直しに効いていなかった
    /// （正解の分かる318本で測って見付けた。2026-09-29）。見出しが無ければ属性の名前を使う。
    /// </summary>
    public static IReadOnlyList<SearchCard> ExtractSearchCards(string html)
    {
        var cards = new List<SearchCard>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var tags = CardTagRegex.Matches(html);

        for (var i = 0; i < tags.Count; i++)
        {
            var tag = tags[i];
            var id = Attribute(tag.Value, "data-product-id");
            if (id.Length == 0 || !seen.Add(id))
            {
                continue;
            }

            var end = i + 1 < tags.Count ? tags[i + 1].Index : html.Length;
            var title = CardTitleRegex.Match(html, tag.Index, end - tag.Index);
            var name = title.Success
                ? System.Net.WebUtility.HtmlDecode(title.Groups[1].Value).Trim()
                : string.Empty;

            cards.Add(new SearchCard(
                id,
                name.Length > 0 ? name : Attribute(tag.Value, "data-product-name"),
                Attribute(tag.Value, "data-product-brand")));
        }

        return cards;
    }

    private static string Attribute(string tag, string name)
    {
        var match = Regex.Match(tag, name + @"=""([^""]*)""");
        return match.Success ? System.Net.WebUtility.HtmlDecode(match.Groups[1].Value) : string.Empty;
    }

    /// <summary>
    /// 検索結果の1ページ（最大60件）を、ファイル名との近さで並べ直す。**通信は増えない。**
    ///
    /// 確かめる（商品JSONを取る）のは上位3件だけなので、並びがそのまま当たり外れになる。
    /// BOOTHの並びは人気寄りで、連番のシリーズ物は番号を捨てた検索語だと十数位に沈み、
    /// ファイル名の頭や尻に付いたショップ名（sampleflow_ / _samplecat）も効かない。
    /// 点が同じならBOOTHの並びを保つ。
    /// </summary>
    /// <param name="avatars">
    /// 渡せば、ファイル名の中のアバターの名前は商品名の語として数えず、**同じアバターを名前に出す商品に1点だけ**足す。
    /// 「【A専用】髪のグラデーション」と「【B専用】髪のグラデーション」のように、アバターだけが違う同じ作者の商品が
    /// 並ぶと、商品名の語では決まらない。英字のファイル名と、かなの商品名も同じアバターの名前として結ぶ。
    /// 1点にしたのは、商品名の語（2点）より弱くするため——アバターが同じだけの別商品は多い。
    /// アバターそのものの商品には足さない（衣装のファイルでアバター本体が上に来ないように）。
    /// ファイル名が名前だけのときは逆に本体にだけ足す。
    /// </param>
    /// <param name="varying">兄弟の zip の間で変わる語（<see cref="SiblingTokens.Varying"/>）。商品名の語として数えない。</param>
    public static IReadOnlyList<SearchCard> Rerank(
        IReadOnlyList<SearchCard> cards, string filePath, AvatarTokens? avatars = null, IReadOnlySet<string>? varying = null)
    {
        var tokens = FileNameQuery.ProductTokens(filePath, SiblingTokens.NotProductName(avatars, varying));
        var numbers = FileNameQuery.SeriesNumbers(filePath).Concat(FileNameQuery.SignificantNumbers(filePath)).Distinct().ToList();
        var raw = Path.GetFileNameWithoutExtension(filePath).ToLowerInvariant();

        var fileAvatars = avatars is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : FileNameQuery.Tokens(filePath)
                .SelectMany(avatars.AvatarsNamedBy)
                .Concat(avatars.AvatarsIn(Path.GetFileNameWithoutExtension(filePath)))
                .ToHashSet(StringComparer.Ordinal);

        // ファイル名の語が全部アバターの名前なら、そのファイルはアバター本体（「名前_PSD」「名前_PC」）。
        // このときは向きを逆にして本体の方に足す。同じアバター向けの商品に足すと、本体がその下に沈んだ（2026-09-29）
        var isAvatarItself = avatars is not null && fileAvatars.Count > 0
            && FileNameQuery.Tokens(filePath).All(avatars.IsAvatarName);

        return cards
            .Select((card, position) =>
            {
                var score = tokens.Count(token => FileNameQuery.LooksRelated(card.Name, token)) * 2;

                if (fileAvatars.Count > 0
                    && (isAvatarItself
                        ? fileAvatars.Contains(card.ItemId)
                        : !fileAvatars.Contains(card.ItemId) && avatars!.AvatarsIn(card.Name).Any(fileAvatars.Contains)))
                {
                    score += 1;
                }

                if (numbers.Any(number => ContainsNumberOutsideVersion(card.Name, number)))
                {
                    score += 3;
                }

                if (card.ShopSubdomain.Length >= 3 && raw.Contains(card.ShopSubdomain.ToLowerInvariant(), StringComparison.Ordinal))
                {
                    score += 3;
                }

                return (card, position, score);
            })
            .OrderByDescending(entry => entry.score)
            .ThenBy(entry => entry.position)
            .Select(entry => entry.card)
            .ToList();
    }

    /// <summary>
    /// 裏付けのある候補が出なかったときに引き直す語を、試す順に返す。
    /// <list type="number">
    ///   <item><b>いちばん特徴のある1語</b>。AND 検索は商品名に無い語が1つ混ざるだけで全滅する。
    ///   整えても残る余計な語（アバター名・「Basic」など）を丸ごと外せる</item>
    ///   <item><b>別の表記</b>（<see cref="AlternateQueries"/>）。ローマ字や英単語の商品名</item>
    /// </list>
    /// </summary>
    public static IReadOnlyList<string> RetryQueries(
        string filePath, string query, Search.SearchBridge? bridge, AvatarTokens? avatars = null, IReadOnlySet<string>? varying = null)
    {
        var results = new List<string>();

        // アバターの名前を外す前の語では引き直さない。試すと（正解の分かる318本）候補のどこかに正解は2本増えたが、
        // アバターの名前を持つ別の商品が点を取り、画面の1位の正解が5本減った（2026-09-29）
        var distinctive = FileNameQuery.MostDistinctiveToken(filePath, SiblingTokens.NotProductName(avatars, varying));
        if (distinctive.Length > 0 && !string.Equals(distinctive, query, StringComparison.OrdinalIgnoreCase))
        {
            results.Add(distinctive);
        }

        foreach (var alternate in AlternateQueries.For(filePath, query, bridge))
        {
            if (!string.Equals(alternate, query, StringComparison.OrdinalIgnoreCase)
                && !results.Contains(alternate, StringComparer.OrdinalIgnoreCase))
            {
                results.Add(alternate);
            }
        }

        return results;
    }

    /// <summary>
    /// 数字として含むか。「13」が「113」や「2013」に当たらないように、前後が数字でないことを見る。
    /// 商品名の版番号（「ver2.1.0」）の中の数字にも当てない。検索カードの名前を切らずに読むようにしたら、
    /// 版番号を名前に書く商品がシリーズの番号の3点を取り、正解の上に来た（2026-09-29）。
    /// </summary>
    private static bool ContainsNumberOutsideVersion(string text, string number)
        => Regex.IsMatch(text, $@"(?<![0-9]|[0-9]\.){Regex.Escape(number)}(?![0-9]|\.[0-9])");

    /// <summary>
    /// 検索結果HTMLから商品IDを表示順に取り出す。
    /// 商品カードの <c>data-product-id</c> を優先し、それが無い場合だけリンクから拾う。
    /// </summary>
    public static IReadOnlyList<string> ExtractSearchResultIds(string html)
    {
        var ids = Collect(ProductIdRegex, html);
        return ids.Count > 0 ? ids : Collect(ItemLinkRegex, html);
    }

    private static List<string> Collect(Regex regex, string html)
    {
        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match match in regex.Matches(html))
        {
            var id = match.Groups[1].Value;
            if (seen.Add(id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    /// <param name="listed">
    /// 未確定の一覧にあるファイルの場所。渡せば、同じフォルダの兄弟の zip の間で変わる語（アバター名など）を
    /// 検索語から外す（<see cref="SiblingTokens"/>）。通信は増えない。
    /// </param>
    /// <param name="layout">
    /// 使う人が指定したフォルダの置き方から読んだフォルダ名（<c>docs/spec/folder-layout.md</c>）。渡せば、ショップの商品一覧と照らし、
    /// 商品名のフォルダでも検索する。**ファイル名での検索も必ず回す**（置き方に合わないファイルで、フォルダ名だけに頼ると外す）。
    /// 正解の分かる60本で、画面の1位の正解が 25 → 54 本、置き方に合わない30本でも 9 → 11 本（research §21）
    /// </param>
    public async Task<ResolutionProposal> ProposeAsync(
        string filePath,
        CancellationToken cancellationToken = default,
        IProgress<ResolveProgress>? progress = null,
        IReadOnlyCollection<string>? listed = null,
        FolderLayoutHint? layout = null)
    {
        // 登録簿は取り込みで増えるので、押すたびに読み直す（索引を組むのは数百件で数ミリ秒）
        var avatars = _avatarRegistry is null ? null : AvatarTokens.From(_avatarRegistry(), _readings);
        var varying = listed is null ? null : SiblingTokens.Varying(filePath, listed, avatars is null ? null : avatars.IsAvatarName);
        var query = FileNameQuery.ToSearchQuery(filePath, SiblingTokens.NotProductName(avatars, varying));

        // ファイル名から検索語が作れなくても（「v1.0.zip」など）、置き方のフォルダ名では探す。前は置き方を見る前に打ち切っていた（点検33）
        if (query.Length == 0 && layout?.ItemFolder is null)
        {
            return new ResolutionProposal([], false);
        }

        // **裏で読む。**unitypackage は最後まで展開しないと中身のパスが揃わず、1GB で約3秒かかる（実測）。
        // ここは最初の await より前なので、そのまま呼ぶと呼んだ側（未確定の画面）のスレッドで走り、その間画面が止まる
        var isZip = Path.GetExtension(filePath).Equals(".zip", StringComparison.OrdinalIgnoreCase);
        if (isZip)
        {
            // 大きいzipだとここだけで数秒かかるので、何をしているかは伝える。中を読むのは zip だけなので、ほかの物では言わない
            progress?.Report(new ResolveProgress("zipの中を調べています", 0, 0));
        }

        var hints = isZip
            ? await Task.Run(() => UnityPackageInspector.Inspect(filePath), cancellationToken)
            : new UnityPackageHints();

        // unitypackage 内のテキストに商品URLが直接書かれていれば、検索するまでもない
        var direct = hints.Clues
            .Where(clue => clue.ItemId is not null)
            .Select(clue => clue.ItemId!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var (layoutIds, shopListIds, layoutSearched) = layout is null
            ? ([], new HashSet<string>(StringComparer.Ordinal), false)
            : await LayoutIdsAsync(layout, filePath, avatars, progress, cancellationToken);

        // どれかの検索が BOOTH に届いたか。正常に0件だったのと、届かなかったのを分ける（候補の有無で決めると、
        // フォルダ名の検索が正常に0件のときに「問い合わせできませんでした」と言った。点検34）
        IReadOnlyList<string> searchIds = [];
        var searched = layoutSearched;
        if (query.Length > 0)
        {
            progress?.Report(new ResolveProgress($"BOOTHを検索しています（{query}）", 0, 0));
            (searchIds, var fileSearched) = await SearchIdsAsync(query, filePath, avatars, varying, cancellationToken);
            searched |= fileSearched;
        }

        // 置き方から出した候補は、今までの枠（同梱の URL とファイル名の検索で上位3件）とは別に上位3件まで確かめる
        // （枠を分けないと、片方が3件で埋まって他方が見られない）。置き方を使わないときの問い合わせは今までと同じ
        var orderedIds = layoutIds.Take(MaxCandidates)
            .Concat(direct.Concat(searchIds).Distinct(StringComparer.Ordinal).Take(MaxCandidates))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var candidates = new List<ResolutionCandidate>();
        for (var rank = 0; rank < orderedIds.Count; rank++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var itemId = orderedIds[rank];

            // 1件ずつ間隔を空けて取るので、ここが一番待たされる。件数を出す
            progress?.Report(new ResolveProgress("候補を1件ずつ確認しています", rank, orderedIds.Count));

            // 「検索結果の1位」は**本当の検索の順位**で付ける。orderedIds は同梱の URL を先頭に置くので、
            // その添字を順位にすると、同梱の URL の商品が検索の1位として点をもらっていた（点検 2026-09-23）
            var candidate = await ScoreCandidateAsync(
                itemId, query, filePath, hints, IndexOf(searchIds, itemId), direct, cancellationToken);

            if (candidate is not null)
            {
                candidates.Add(WithLayout(candidate, layout, shopListIds.Contains(itemId)));
            }
        }

        // ── 裏付けのある候補が1件も出なければ、1語だけで、次に別の表記で引き直す ──
        //
        // 整えた検索語でも商品名に無い語が残ると AND 検索が全滅する。
        // ローマ字のファイル名が日本語の商品を指していると、そのままでは当たらない。
        // 実測では Tori → 「鳥」1位、HeartBeat → 「心拍」1位 が別の表記で拾えた。
        //
        // **当たっているときは引き直さない。**1回につきBOOTHへの問い合わせが
        // 1本増えるうえ、出てきた候補ごとに商品JSONも取ることになる。
        // 先の検索で弱い候補が3件出ていても、引き直しの候補は別枠で3件まで確かめる
        // （枠を共有すると、弱い候補で埋まった時点で引き直しが何も足さなくなる）
        // 置き方で名前とショップ（か一覧）が揃った候補があれば、引き直さない。「確度が高い」には数えないが、
        // 引き直しの候補（1語・別表記）はそれより弱く、問い合わせが増えるだけになる
        if (query.Length > 0 && !candidates.Any(candidate => candidate.IsStrong || candidate.LayoutPoints >= 3))
        {
            var seen = orderedIds.ToHashSet(StringComparer.Ordinal);
            var firstWord = FileNameQuery.MostDistinctiveToken(filePath, SiblingTokens.NotProductName(avatars, varying));
            var firstWordFilled = false;

            foreach (var alternate in RetryQueries(filePath, query, _bridge, avatars, varying))
            {
                cancellationToken.ThrowIfCancellationRequested();

                progress?.Report(new ResolveProgress($"別の語で探しています（{alternate}）", 0, 0));

                // 引き直しが届いたことも数える。最初の検索だけ一時的に失敗し、引き直しが正常に0件だったのを
                // 「問い合わせできませんでした」と言っていた（点検35）
                var (alternateIds, alternateSearched) = await SearchIdsAsync(alternate, filePath, avatars, varying, cancellationToken);
                searched |= alternateSearched;
                if (string.Equals(alternate, firstWord, StringComparison.OrdinalIgnoreCase) && alternateIds.Count >= SearchPageSize)
                {
                    firstWordFilled = true;
                }

                await AddRetryCandidatesAsync(alternateIds, 0);

                // 裏付けが出たらそこで止める。念のためもう1語、はしない
                if (candidates.Any(candidate => candidate.IsStrong))
                {
                    break;
                }
            }

            // 候補のどれかが検索語の語を全部名前に持っていれば、AND の検索は当たっている（語が商品名に揃っている）。
            // 2ページ目を見るのは、どの候補も語の一部しか持たないときだけ（正解の分かる472本で、見る本数が172 → 98本）
            if (SearchSecondPage && firstWordFilled
                && !candidates.Any(candidate => candidate.IsStrong || HasAllWords(candidate.Name, query)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new ResolveProgress($"別の語で探しています（{firstWord}・2ページ目）", 0, 0));

                // 順位は1ページ目の続きで数える（2ページ目の先頭に「検索結果の1位」を付けない）
                var (secondPageIds, secondPageSearched) = await SearchIdsAsync(firstWord, filePath, avatars, varying, cancellationToken, page: 2);
                searched |= secondPageSearched;
                await AddRetryCandidatesAsync(secondPageIds, SearchPageSize);
            }

            async Task AddRetryCandidatesAsync(IReadOnlyList<string> alternateIds, int rankOffset)
            {
                var extraIds = alternateIds
                    .Where(id => seen.Add(id))
                    .Take(MaxCandidates)
                    .ToList();

                for (var rank = 0; rank < extraIds.Count; rank++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    progress?.Report(new ResolveProgress("候補を1件ずつ確認しています", rank, extraIds.Count));

                    // 点は**元の検索語**で付ける。引き直した語で付けると、その語で引いた商品は名前にその語を含むのが当たり前なので
                    // 「商品名と一致」が必ず付き、別表記なら「読みで一致」も重なって4点になる。元の検索の正解（「商品名と一致」の2点）を
                    // 上回り、正解の分かる318本で「候補に正解はあるが1位でない」77本のうち約40本がこの形だった（2026-09-29）。
                    // 別表記で引いた正解は、元の語の読み（ReadingMatch）で同じ2点を取る
                    var extra = await ScoreCandidateAsync(
                        extraIds[rank], query, filePath, hints, rankOffset + IndexOf(alternateIds, extraIds[rank]), direct, cancellationToken);

                    if (extra is not null)
                    {
                        candidates.Add(WithLayout(extra, layout, shopListIds.Contains(extraIds[rank])));
                    }
                }
            }
        }

        // 検索そのものが届かなかったときは、候補が0件でも「無い」と言わせない（E3）
        return new ResolutionProposal(
            candidates.OrderByDescending(candidate => candidate.Score).ToList(),
            BoothUnreachable: !searched && direct.Count == 0);
    }

    /// <summary>
    /// 置き方から候補のIDを出す：ショップの商品一覧で商品名のフォルダと同じ名前の商品（ショップが分かるとき）、次に商品名のフォルダでの検索。
    /// 一覧で見つかったIDも返す（点を足すため）。
    /// </summary>
    private async Task<(IReadOnlyList<string> Ids, HashSet<string> ShopListIds, bool Searched)> LayoutIdsAsync(
        FolderLayoutHint layout, string filePath, AvatarTokens? avatars, IProgress<ResolveProgress>? progress, CancellationToken cancellationToken)
    {
        var shopListIds = new HashSet<string>(StringComparer.Ordinal);
        var ids = new List<string>();
        var searched = false;
        if (layout.ItemFolder is null)
        {
            return (ids, shopListIds, searched);
        }

        if (layout.ShopSubdomain is { Length: > 0 } subdomain)
        {
            var list = await _shopLists.GetAsync(
                subdomain,
                page => progress?.Report(new ResolveProgress($"ショップの商品一覧を見ています（{page} ページ目）", 0, 0)),
                cancellationToken);
            searched |= list is not null;
            foreach (var entry in list ?? [])
            {
                if (SaleDecorations.SameName(entry.Name, layout.ItemFolder, layout.ShopFolder) && shopListIds.Add(entry.ItemId))
                {
                    ids.Add(entry.ItemId);
                }
            }
        }

        // フォルダ名をファイル名の代わりに通す（検索語の整え方と並べ直しを、そのまま使う）。飾りは先に落とす
        var folderPath = Path.Combine(Path.GetDirectoryName(filePath) ?? string.Empty,
            SaleDecorations.Strip(layout.ItemFolder, layout.ShopFolder) + ".zip");
        var folderQuery = FileNameQuery.ToSearchQuery(folderPath, SiblingTokens.NotProductName(avatars, null));
        if (folderQuery.Length > 0)
        {
            progress?.Report(new ResolveProgress($"BOOTHを検索しています（{folderQuery}）", 0, 0));
            var (folderIds, folderSearched) = await SearchIdsAsync(folderQuery, folderPath, avatars, null, cancellationToken);
            ids.AddRange(folderIds);
            searched |= folderSearched;
        }

        return (ids.Distinct(StringComparer.Ordinal).ToList(), shopListIds, searched);
    }

    /// <summary>置き方の根拠の点と理由を足す（<see cref="ResolutionCandidate.LayoutPoints"/>）。</summary>
    public static ResolutionCandidate WithLayout(ResolutionCandidate candidate, FolderLayoutHint? layout, bool inShopList)
    {
        if (layout is null)
        {
            return candidate;
        }

        var points = 0;
        var reasons = new List<string>();
        if (SaleDecorations.SameName(candidate.Name, layout.ItemFolder, layout.ShopFolder))
        {
            points += 2;
            reasons.Add("フォルダ名が商品名と一致");
        }

        if (SaleDecorations.SameShop(candidate.ShopName, candidate.ShopSubdomain, layout.ShopFolder))
        {
            points += 1;
            reasons.Add("フォルダ名がショップ名と一致");
        }

        if (inShopList)
        {
            points += 2;
            reasons.Add("ショップの商品一覧に同じ名前があった");
        }

        return points == 0
            ? candidate
            : candidate.With(points, reasons);
    }

    /// <summary>
    /// 検索して、ファイル名との近さで並べ直したIDを返す。カードが読めなければBOOTHの並びのまま。
    /// **届いたかどうかも返す**（E3：届かなかったのを0件と同じに扱っていた）。
    /// </summary>
    private async Task<(IReadOnlyList<string> Ids, bool Searched)> SearchIdsAsync(
        string query, string filePath, AvatarTokens? avatars, IReadOnlySet<string>? varying, CancellationToken cancellationToken, int page = 1)
    {
        var result = page <= 1
            ? await _client.SearchAsync(query, cancellationToken)
            : await _client.SearchAsync(query, page, cancellationToken);
        if (!result.IsSuccess || result.Value is null)
        {
            return ([], false);
        }

        var cards = ExtractSearchCards(result.Value);
        return (cards.Count > 0
            ? Rerank(cards, filePath, avatars, varying).Select(card => card.ItemId).ToList()
            : ExtractSearchResultIds(result.Value), true);
    }

    /// <summary>検索語の2字以上の語が全部、名前に語として入っているか。</summary>
    private static bool HasAllWords(string? name, string query)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => word.Length >= 2).ToList();
        return words.Count > 0 && words.All(word => FileNameQuery.ContainsWord(name, word));
    }

    /// <summary>検索の結果の中の順位（0が1位）。検索に出ていない（同梱の URL だけの）物は -1。</summary>
    private static int IndexOf(IReadOnlyList<string> ids, string itemId)
    {
        for (var index = 0; index < ids.Count; index++)
        {
            if (string.Equals(ids[index], itemId, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>候補1件を取って点数を付ける。取れなければ null。</summary>
    private async Task<ResolutionCandidate?> ScoreCandidateAsync(
        string itemId,
        string query,
        string filePath,
        UnityPackageHints hints,
        int rank,
        List<string> direct,
        CancellationToken cancellationToken)
    {
        var jsonResult = await _client.GetItemJsonAsync(itemId, cancellationToken);
        if (!jsonResult.IsSuccess || jsonResult.Value is null)
        {
            return null;
        }

        // 読めない応答は、取れなかったときと同じく候補から外す
        if (BoothItemMapper.TryMap(jsonResult.Value, DateTimeOffset.Now, itemId: itemId) is not { } booth)
        {
            return null;
        }

        // 商品名はもう取ってあるので、読みの照合に通信は要らない
        var readingMatch = booth.Name is null
            ? null
            : ReadingMatch.Find(query, booth.Name, _bridge, _readings, FileNameQuery.UndividedTokens(filePath));

        // 取った応答から行に出す情報も残す（問い合わせは増えない）
        return Score(
            itemId,
            booth.Name,
            booth.Shop?.Name,
            booth.Shop?.Subdomain,
            query,
            hints,
            rank,
            direct.Contains(itemId),
            FileNameQuery.SignificantNumbers(filePath).Concat(FileNameQuery.SeriesNumbers(filePath)).Distinct().ToList(),
            readingMatch).With(info: Services.ItemService.ToPreview(itemId, booth, isAlreadyOwned: false));
    }

    /// <summary>候補の点数付け。UIで根拠をそのまま見せられるよう、理由も一緒に組み立てる。</summary>
    /// <param name="readingMatch">
    /// ファイル名と商品名が読みで一致した語。<see cref="ReadingMatch.Find"/> の結果。
    /// ラテン文字のファイル名は日本語商品のローマ字表記であることが多く、
    /// 文字の突き合わせだけでは当たらない。
    /// </param>
    public static ResolutionCandidate Score(
        string itemId,
        string? itemName,
        string? shopName,
        string? shopSubdomain,
        string query,
        UnityPackageHints hints,
        int rank,
        bool fromDirectUrl = false,
        IReadOnlyList<string>? significantNumbers = null,
        string? readingMatch = null)
    {
        var score = 0;
        var reasons = new List<string>();

        if (fromDirectUrl)
        {
            // 同梱物に書かれた商品URLは決定的な根拠なので、単独で確定水準に達させる。
            score += 7;
            reasons.Add("同梱テキストに商品URLが直接書かれていた");
        }

        if (MatchesAuthorNamespace(shopSubdomain, shopName, hints))
        {
            score += 3;
            reasons.Add("unitypackageの作者名前空間がショップ名と一致");
        }

        var nameRelated = itemName is not null && FileNameQuery.LooksRelated(itemName, query);
        if (nameRelated)
        {
            score += 2;
            reasons.Add("商品名がファイル名と一致");
        }

        // 商品名の一致と同じ重み。読みで一致するのは、表記が違うだけで
        // 同じものを指していることが多い（tori ↔ 鳥、Sin ↔ 真）
        if (readingMatch is not null && !nameRelated)
        {
            score += 2;
            reasons.Add($"ファイル名が商品名と読みで一致（{readingMatch}）");
        }

        if (itemName is not null && hints.ProductNamespaces.Any(product => FileNameQuery.LooksRelated(itemName, product)))
        {
            score += 2;
            reasons.Add("商品名がunitypackage内のフォルダ名と一致");
        }

        if (itemName is not null && significantNumbers is not null
            && significantNumbers.Any(number => ContainsNumberOutsideVersion(itemName, number)))
        {
            score += 1;
            reasons.Add("ファイル名の番号が商品名と一致");
        }

        if (rank == 0)
        {
            score += 1;
            reasons.Add("検索結果の1位");
        }

        return new ResolutionCandidate
        {
            ItemId = itemId,
            Name = itemName,
            ShopName = shopName,
            ShopSubdomain = shopSubdomain,
            Score = score,
            Reasons = reasons,
        };
    }

    private static bool MatchesAuthorNamespace(string? shopSubdomain, string? shopName, UnityPackageHints hints)
    {
        if (hints.AuthorNamespaces.Count == 0)
        {
            return false;
        }

        foreach (var author in hints.AuthorNamespaces)
        {
            var normalizedAuthor = Normalize(author);
            if (normalizedAuthor.Length < 3)
            {
                continue;
            }

            if (Contains(shopSubdomain, normalizedAuthor) || Contains(shopName, normalizedAuthor))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Contains(string? value, string normalizedAuthor)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var normalized = Normalize(value);
        return normalized.Contains(normalizedAuthor, StringComparison.OrdinalIgnoreCase)
            || normalizedAuthor.Contains(normalized, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>記号や空白の違いを無視して比べられるようにする（SHOP HEILON と shopheilon など）。</summary>
    private static string Normalize(string value) => NonAlphanumericRegex.Replace(value, string.Empty);
}

using Chmonos.Core.Models;

namespace Chmonos.Core.Services;

/// <summary>
/// 「最近」の足跡を、商品IDから引ける形にまとめたもの。
///
/// 絞り込みの1回ぶんで使い回す。1商品ごとにファイルを読み直さないため。
/// </summary>
public sealed record RecentTimes(
    IReadOnlyDictionary<string, DateTimeOffset> Added,
    IReadOnlyDictionary<string, DateTimeOffset> Used,
    IReadOnlyDictionary<string, DateTimeOffset> Viewed)
{
    public static RecentTimes Empty { get; } = new(
        new Dictionary<string, DateTimeOffset>(),
        new Dictionary<string, DateTimeOffset>(),
        new Dictionary<string, DateTimeOffset>());

    public DateTimeOffset? Of(string itemId, RecentKind kind)
    {
        var source = kind switch
        {
            RecentKind.Added => Added,
            RecentKind.Used => Used,
            _ => Viewed,
        };

        return source.TryGetValue(itemId, out var at) ? at : null;
    }
}

/// <summary>
/// 改変から引いた「どの改変・アバター・プロジェクトにどの商品を使ったか」。
///
/// **絞り込みの1回ぶんで使い回す**（<see cref="RecentTimes"/> と同じ理由。1商品ごとに改変のファイルを読み直さないため）。
/// </summary>
public sealed record ModificationUsage(
    IReadOnlyDictionary<string, IReadOnlySet<string>> ItemIdsByAvatar,
    IReadOnlyDictionary<string, IReadOnlySet<string>> ItemIdsByModification,
    IReadOnlyDictionary<string, IReadOnlySet<string>> ItemIdsByProject,
    IReadOnlyList<ModificationRecord> Records)
{
    /// <summary>
    /// 商品ごとの、「使ったもの」に入れている改変の数（並べ替えの「改変に使った回数」。ユーザ判断 2026-10-07）。
    /// 1つの改変に同じ商品が2回入っていても1回と数える（改変ごとの集合から数える）
    /// </summary>
    public IReadOnlyDictionary<string, int> UseCounts { get; } = ItemIdsByModification.Values
        .SelectMany(members => members)
        .GroupBy(itemId => itemId, StringComparer.Ordinal)
        .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

    public static ModificationUsage Empty { get; } = new(
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal),
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal),
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase),
        []);

    public static ModificationUsage From(IEnumerable<ModificationRecord> records)
    {
        var list = records.ToList();
        var byAvatar = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var byProject = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var byModification = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);

        foreach (var record in list)
        {
            // 同じ商品が2回入っていても、絞り込みに要るのは「入っているか」だけ
            var members = record.UsedMembers.Select(member => member.ItemId).ToHashSet(StringComparer.Ordinal);
            byModification[record.Id] = members;
            Collect(byAvatar, record.AvatarItemId, members);

            // 綴りだけ違う同じ場所（区切りの向き・末尾の区切り）を1つにまとめる（照らす側も正規化して引く）
            if (UnityProjectPath.Normalize(record.UnityProject) is { } project)
            {
                Collect(byProject, project, members);
            }
        }

        return new ModificationUsage(
            byAvatar.ToDictionary(pair => pair.Key, pair => (IReadOnlySet<string>)pair.Value, StringComparer.Ordinal),
            byModification,
            byProject.ToDictionary(pair => pair.Key, pair => (IReadOnlySet<string>)pair.Value, StringComparer.OrdinalIgnoreCase),
            list);

        static void Collect(Dictionary<string, HashSet<string>> map, string key, IEnumerable<string> members)
        {
            if (!map.TryGetValue(key, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                map[key] = set;
            }

            set.UnionWith(members);
        }
    }

    public bool Used(string avatarItemId, string itemId)
        => ItemIdsByAvatar.TryGetValue(avatarItemId, out var used) && used.Contains(itemId);

    public bool InModification(string modificationId, string itemId)
        => ItemIdsByModification.TryGetValue(modificationId, out var used) && used.Contains(itemId);

    /// <summary>
    /// <paramref name="projectPath"/> は <c>/</c> 区切りや末尾の区切りでもよい（<see cref="UnityProjectPath.Normalize"/>）。
    /// 綴りがそのまま当たるときは正規化しない（商品ごとに呼ばれるので、正規化の文字の処理を毎回しない）
    /// </summary>
    public bool InProject(string projectPath, string itemId)
        => (ItemIdsByProject.TryGetValue(projectPath, out var used)
                || (UnityProjectPath.Normalize(projectPath) is { } normalized && ItemIdsByProject.TryGetValue(normalized, out used)))
            && used.Contains(itemId);
}

/// <summary>絞り込み1回ぶんの材料。モジュールが商品を照らすときに使う。</summary>
public sealed class SearchModuleContext
{
    private readonly Func<AvatarCompatibilityIndex> _compatibility;
    private AvatarCompatibilityIndex? _index;

    public SearchModuleContext(
        Func<AvatarCompatibilityIndex> compatibility,
        ModificationUsage modifications,
        RecentTimes recent,
        Func<string, string>? pathMap,
        DateTimeOffset now)
    {
        _compatibility = compatibility;
        Modifications = modifications;
        Recent = recent;
        PathMap = pathMap;
        Now = now;
    }

    /// <summary>素体経由の対応の索引。対応アバターで絞るときだけ作る。</summary>
    public AvatarCompatibilityIndex Compatibility => _index ??= _compatibility();

    public ModificationUsage Modifications { get; }

    public RecentTimes Recent { get; }

    /// <summary>外付けのドライブ文字が変わった記録を今の場所に読み替える（フォルダの条件）。</summary>
    public Func<string, string>? PathMap { get; }

    public DateTimeOffset Now { get; }

    /// <summary>
    /// 手元の商品の全部（絞る前）。範囲の外れ値の境・日付の端のように、商品の全体から決まる値を求めるときに使う。
    /// 画面の条件はこれを使わず、自分で求めた値を渡す（帯を描くときに同じ物を求めている）。
    /// </summary>
    public IReadOnlyList<ItemRecord> Items { get; init; } = [];

    /// <summary>
    /// 何も持たない材料（今日は作った時点）。商品の全体を見ずに値の決まる条件（画面が自分で端を求めた日付など）が、絞り込みの外で使う。
    /// </summary>
    public static SearchModuleContext Unused { get; } = new(
        () => AvatarCompatibilityIndex.Build(new AvatarRegistry()),
        ModificationUsage.Empty,
        RecentTimes.Empty,
        null,
        DateTimeOffset.Now);

    /// <summary>お気に入りのショップの鍵（shops.json の星）。ショップの条件の「お気に入りのショップ」に使う。</summary>
    public IReadOnlySet<string> FavoriteShops { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>商品ID → 未読の「商品の更新」の知らせが含む種類（条件「更新通知あり」とカードの札と同じ表）。</summary>
    public Func<string, BoothChangeKind> UnreadUpdateKinds { get; init; } = _ => BoothChangeKind.None;

    /// <summary>
    /// 取り込みの③（検出）をまだ待っている商品か。編集状況の「未入力のみ」に数えない（編集画面に出てこないため）。
    /// アプリの外（API）からは分からないので、既定は待っていない。
    /// </summary>
    public Func<string, bool> IsAwaitingDetection { get; init; } = _ => false;

    /// <summary>
    /// そのプロジェクトの中に、その商品が入っていると分かっているか（プロジェクトの場所・商品ID）。
    /// 調べるのは重く待てないので、画面が裏で調べた結果を渡す。API はプロジェクトの中を調べないので、既定は入っていない。
    /// 3つ目は「名前が同じ画像」でも当てるか。
    /// </summary>
    public Func<string, string, bool, bool> ProjectContains { get; init; } = (_, _, _) => false;

    /// <summary>
    /// 対応アバターの「持っているバリエーションの分だけ」で、検出したバリエーションの向き先も使うか（設定 <see cref="Models.AppSettings.UseDetectedVariationTargets"/>）。
    /// 既定は設定の既定と同じ。
    /// </summary>
    public bool UseDetectedVariationTargets { get; init; } = true;

    /// <summary>変換経由の計算に、確認していないつなぎ先も使うか（設定 <see cref="Models.AppSettings.IncludeUnconfirmedConversion"/>）。既定は設定の既定と同じ</summary>
    public bool IncludeUnconfirmedConversion { get; init; }

    private ConversionIndex? _conversion;

    /// <summary>変換経由の索引（docs/spec/conversion.md）。「変換経由を含める」で絞るときだけ、手元の商品の全部（<see cref="Items"/>）から作る</summary>
    public ConversionIndex Conversion => _conversion ??= ConversionIndex.Build(Compatibility, Items, IncludeUnconfirmedConversion, UseDetectedVariationTargets, ConversionPairs);

    /// <summary>人が足した変換の組（<c>conversion-pairs.json</c>）。変換経由の計算に、プロファイルのつなぎ先と合わせて使う。</summary>
    public IReadOnlyList<ConversionPair> ConversionPairs { get; init; } = [];

    /// <summary>
    /// ほかのソフトの情報のうちメモリに持つ物（<see cref="Storage.ExtensionRepository.SearchIndex"/> のその時の姿）。
    /// 既定は何も読んでいない姿で、拡張の条件はどの商品にも当たらない
    /// </summary>
    public Storage.ExtensionSearchView Extensions { get; init; } = Storage.ExtensionSearchView.Empty;

    // ---- 条件「保存した検索」（2026-11-27） ----

    /// <summary>保存した検索の並び（<c>saved-searches.json</c>）。条件「保存した検索」が名前で引く。</summary>
    public IReadOnlyList<SearchHistoryEntry> SavedSearches { get; init; } = [];

    /// <summary>商品の検索用の文字列（画面は覚えた物、API は写しの物）。null を返した商品は文字では落とさない（画面の検索と同じ）。無ければ文字を照らさない</summary>
    public Func<ItemRecord, SearchHaystack?>? Haystack { get; init; }

    /// <summary>記法（is: など）の答えに使う材料。</summary>
    public SearchFacts? Facts { get; init; }

    /// <summary>
    /// 別表記へ広げる関数。**組めている索引だけを引き、組まない**物を渡す（打つたびの数え直しで数秒止めない）。null なら広げない（API）
    /// </summary>
    public Func<SearchNode, SearchNode>? WidenText { get; init; }

    /// <summary>名前ごとに組んだ保存した検索（この材料＝数え直し1回の中で使い回す）。</summary>
    internal Dictionary<string, SavedSearchMatcher> SavedSearchMatchers { get; } = new(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>輪の中の名前（初めて要ったときに1回だけ求める）。</summary>
    internal IReadOnlySet<string>? SavedSearchCycles { get; set; }
}

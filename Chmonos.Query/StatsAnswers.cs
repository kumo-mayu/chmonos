using System.Runtime.CompilerServices;
using Chmonos.Core.Services;

namespace Chmonos.Query;

// 統計（GET /v1/stats。docs/spec/local-api-registry.md「統計」）の答えの形。画面の統計と同じ集計（StatsService.Build）を、外の道具との約束の名前で写す。
// Core の型をそのまま書き出さないのは、名前を約束として固めるためと、組（ValueTuple）の欄が JSON に出ないため

/// <summary>集計に入れた範囲（画面の統計の切り替えと同じ。既定は全部）。</summary>
public sealed record StatsScopeRef(bool IncludeHidden, bool IncludeAdult);

public sealed record StatsPeriodRef(string Key, string Label, long SpentYen, int ItemCount);

public sealed record StatsSpendRef(string Key, string Label, long SpentYen, int ItemCount, long WishCount);

public sealed record StatsSizeRef(string Key, string Label, long Bytes, int ItemCount);

public sealed record StatsCountRef(string Key, string Label, int ItemCount, int DirectCount, bool IsResidual);

/// <summary>アバターごとの件数。<paramref name="AvatarId"/> は「対応アバター未設定」の行だけ null。</summary>
public sealed record StatsAvatarCountRef(string? AvatarId, string Label, int ItemCount, int DirectCount, bool IsResidual);

public sealed record StatsBucketRef(string Label, int Count);

public sealed record StatsPriceChangeRef(string ItemId, string Name, long PaidYen, long CurrentYen);

public sealed record StatsHeavyItemRef(string ItemId, string Name, long Bytes);

public sealed record StatsMonthlyCategoryRef(string Label, IReadOnlyDictionary<string, int> Counts, int Total);

/// <summary>属性1つの分布。<paramref name="Average"/> は求められなければ null（JSON は NaN を書けない）。</summary>
public sealed record StatsAttributeRef(string Name, int Rated, double? Average, IReadOnlyList<int> Buckets);

/// <summary>属性2つの相関。<paramref name="R"/> は求められなければ null（値が全部同じなど）。</summary>
public sealed record StatsCorrelationRef(string A, string B, int Count, double? R);

public sealed record StatsWearableRef(string AvatarId, string Name, int DirectCount, int ViaBaseCount);

public sealed record StatsBacklogRef(int UnresolvedCount, int NeedsUserTagCount, int MissingFileCount, int UnsortedOwnedCount, int HiddenCount);

/// <summary>重複1か所（どの商品の、どこにあるか）。</summary>
public sealed record StatsDuplicatePlaceRef(string ItemId, string ItemName, string Path);

/// <summary>重複1組。<paramref name="Kind"/> は <c>sameFile</c>（同じ中身が2か所以上）か <c>archiveAndUnpacked</c>（zip と展開したフォルダ）。</summary>
public sealed record StatsDuplicateRef(
    string Kind, string Label, long UnitBytes, long ReclaimableBytes, string? Hash, bool CrossesItems, IReadOnlyList<StatsDuplicatePlaceRef> Places);

/// <summary>
/// 支出（自分用に払った額・月と年・ショップ・カテゴリ・タグごと）。金額の入っていない分は <paramref name="UnpricedItemCount"/>・
/// 日付の分からない分は <paramref name="UndatedSpentYen"/> に分けて返す（黙って 0 や推定で埋めない。画面と同じ）
/// </summary>
public sealed record StatsSpendingRef(
    long SpentYen,
    int GiftedCount,
    int GiftedItemCount,
    long GiftedValueYen,
    int GivenCount,
    long GivenSpentYen,
    int FreeCount,
    int FreeItemCount,
    int UnpricedItemCount,
    long UndatedSpentYen,
    int UndatedCount,
    int FallbackDatedCount,
    int ShopCount,
    int ShopsBoughtOnce,
    int ShopsBoughtMany,
    int EndOfSaleCount,
    int SoldOutCount,
    long EndOfSaleSpentYen,
    int LocalOnlyCount,
    long LocalOnlySpentYen,
    IReadOnlyList<StatsPeriodRef> Months,
    IReadOnlyList<StatsPeriodRef> Years,
    IReadOnlyList<StatsSpendRef> Shops,
    IReadOnlyList<StatsSpendRef> Categories,
    IReadOnlyList<StatsSpendRef> UserTags,
    IReadOnlyList<StatsSpendRef> UserTagSubs,
    IReadOnlyList<StatsBucketRef> PriceBuckets,
    IReadOnlyList<StatsPriceChangeRef> PriceChanges);

/// <summary>
/// ディスクの使用量。どれも記録の値（ファイルの大きさ・フォルダを測った値・ハッシュ）から出す。API の呼び出しでファイルを読み直したり、
/// ハッシュを取り直したりはしない。<paramref name="Duplicates"/> はハッシュを取った（記録にある）ファイルだけを比べる
/// </summary>
public sealed record StatsDiskRef(
    long LogicalBytes,
    long PhysicalBytes,
    long DuplicateBytes,
    long ReclaimableBytes,
    IReadOnlyList<StatsDuplicateRef> Duplicates,
    IReadOnlyList<StatsSizeRef> Categories,
    IReadOnlyList<StatsHeavyItemRef> HeavyItems);

/// <summary>件数の内訳（カテゴリ・タグ・アバター・スキ数・月ごとのカテゴリ）。</summary>
public sealed record StatsCountsRef(
    IReadOnlyList<StatsCountRef> Categories,
    IReadOnlyList<StatsCountRef> UserTags,
    IReadOnlyList<StatsCountRef> UserTagSubs,
    IReadOnlyList<StatsAvatarCountRef> Avatars,
    IReadOnlyList<StatsWearableRef> Wearables,
    IReadOnlyList<StatsBucketRef> WishBuckets,
    IReadOnlyList<StatsMonthlyCategoryRef> MonthlyCategories,
    IReadOnlyList<string> CategoryOrder);

/// <summary>属性の分布と、属性どうしの相関（<paramref name="CorrelationMinimum"/> 件に満たない組は出さない）。</summary>
public sealed record StatsAttributesRef(
    IReadOnlyList<StatsAttributeRef> Distributions, IReadOnlyList<StatsCorrelationRef> Correlations, int CorrelationMinimum);

/// <summary>統計の答え（<c>GET /v1/stats</c>）。数えるのはファイルかフォルダを持つ商品（所持の定義）。積み残しだけは全商品。</summary>
public sealed record StatsAnswer(
    StatsScopeRef Scope,
    int OwnedCount,
    int KnownCount,
    StatsSpendingRef Spending,
    StatsDiskRef Disk,
    StatsCountsRef Counts,
    StatsAttributesRef Attributes,
    StatsBacklogRef Backlog);

/// <summary>
/// 統計を写しから作る。画面の統計と同じ関数（<see cref="StatsService.Build"/>）を通し、数え方を2か所に持たない。
/// 1回の集計は全商品を舐めるので、**同じ写しと同じ範囲なら作った答えを使い回す**（道具が続けて呼んでも数え直さない）。
/// 写しは書き込み・取り込みで差し替わるので、差し替わった後は作り直す（古い答えを返さない）
/// </summary>
public static class StatsAnswers
{
    private static readonly ConditionalWeakTable<QuerySnapshot, Dictionary<(bool, bool, int), StatsAnswer>> Kept = new();

    /// <param name="unresolvedCount">商品が決まっていないファイルの数（写しに持たない記録なので、呼び手が読む）。</param>
    public static StatsAnswer Build(QuerySnapshot snapshot, bool includeHidden, bool includeAdult, int unresolvedCount)
    {
        var cache = Kept.GetOrCreateValue(snapshot);
        var key = (includeHidden, includeAdult, unresolvedCount);
        lock (cache)
        {
            if (cache.TryGetValue(key, out var kept))
            {
                return kept;
            }
        }

        // アバターの欄は検索と同じ設定で、持っていないバリエーションの分を外す（画面の統計と同じ。open.md 106）
        var stats = StatsService.Build(
            snapshot.Items, snapshot.Registry, unresolvedCount, snapshot.Settings.UseDetectedVariationTargets, new StatsScope(includeHidden, includeAdult));
        var answer = From(stats, new StatsScopeRef(includeHidden, includeAdult));
        lock (cache)
        {
            cache[key] = answer;
        }

        return answer;
    }

    /// <summary>集計の結果を答えの形へ写す（試験からも直に呼ぶ）。</summary>
    public static StatsAnswer From(StatsSnapshot stats, StatsScopeRef scope)
    {
        static StatsSpendRef Spend(StatsSpendBar bar) => new(bar.Key, bar.Label, bar.SpentYen, bar.ItemCount, bar.WishCount);
        static StatsCountRef Count(StatsCountBar bar) => new(bar.Key, bar.Label, bar.ItemCount, bar.DirectCount, bar.IsResidual);
        static StatsPeriodRef Period(StatsPeriod period) => new(period.Key, period.Label, period.SpentYen, period.ItemCount);
        static StatsBucketRef Bucket(StatsBucket bucket) => new(bucket.Label, bucket.Count);

        return new StatsAnswer(
            scope,
            stats.OwnedCount,
            stats.KnownCount,
            new StatsSpendingRef(
                stats.SpentYen,
                stats.GiftedCount,
                stats.GiftedItemCount,
                stats.GiftedValueYen,
                stats.GivenCount,
                stats.GivenSpentYen,
                stats.FreeCount,
                stats.FreeItemCount,
                stats.UnpricedItemCount,
                stats.UndatedSpentYen,
                stats.UndatedCount,
                stats.FallbackDatedCount,
                stats.ShopCount,
                stats.ShopsBoughtOnce,
                stats.ShopsBoughtMany,
                stats.EndOfSaleCount,
                stats.SoldOutCount,
                stats.EndOfSaleSpentYen,
                stats.LocalOnlyCount,
                stats.LocalOnlySpentYen,
                [.. stats.Months.Select(Period)],
                [.. stats.Years.Select(Period)],
                [.. stats.Shops.Select(Spend)],
                [.. stats.CategorySpend.Select(Spend)],
                [.. stats.UserTagSpend.Select(Spend)],
                [.. stats.UserTagSubSpend.Select(Spend)],
                [.. stats.PriceBuckets.Select(Bucket)],
                [.. stats.PriceChanges.Select(change => new StatsPriceChangeRef(change.ItemId, change.Name, change.PaidYen, change.CurrentYen))]),
            new StatsDiskRef(
                stats.LogicalBytes,
                stats.PhysicalBytes,
                stats.DuplicateBytes,
                stats.ReclaimableBytes,
                [.. stats.Duplicates.Select(group => new StatsDuplicateRef(
                    group.Kind == DuplicateKind.SameFile ? "sameFile" : "archiveAndUnpacked",
                    group.Label,
                    group.UnitBytes,
                    group.ReclaimableBytes,
                    group.Hash,
                    group.CrossesItems,
                    [.. group.Places.Select(place => new StatsDuplicatePlaceRef(place.ItemId, place.ItemName, place.Path))]))],
                [.. stats.Categories.Select(bar => new StatsSizeRef(bar.Key, bar.Label, bar.Bytes, bar.ItemCount))],
                [.. stats.HeavyItems.Select(item => new StatsHeavyItemRef(item.ItemId, item.Name, item.Bytes))]),
            new StatsCountsRef(
                [.. stats.CategoryCounts.Select(Count)],
                [.. stats.UserTagCounts.Select(Count)],
                [.. stats.UserTagSubCounts.Select(Count)],
                [.. stats.Avatars.Select(bar => new StatsAvatarCountRef(bar.IsResidual ? null : bar.Key, bar.Label, bar.ItemCount, bar.DirectCount, bar.IsResidual))],
                [.. stats.Wearables.Select(wearable => new StatsWearableRef(wearable.AvatarItemId, wearable.Name, wearable.DirectCount, wearable.ViaBaseCount))],
                [.. stats.WishBuckets.Select(Bucket)],
                [.. stats.MonthlyCategories.Select(month => new StatsMonthlyCategoryRef(month.Label, month.Counts, month.Total))],
                stats.CategoryOrder),
            new StatsAttributesRef(
                [.. stats.AttributeDistributions.Select(distribution => new StatsAttributeRef(distribution.Name, distribution.Rated, Finite(distribution.Average), distribution.Buckets))],
                [.. stats.AttributeCorrelations.Select(pair => new StatsCorrelationRef(pair.A, pair.B, pair.Count, Finite(pair.R)))],
                stats.CorrelationMinimum),
            new StatsBacklogRef(
                stats.Backlog.UnresolvedCount, stats.Backlog.NeedsUserTagCount, stats.Backlog.MissingFileCount, stats.UnsortedOwnedCount, stats.HiddenCount));
    }

    private static double? Finite(double value) => double.IsFinite(value) ? value : null;
}

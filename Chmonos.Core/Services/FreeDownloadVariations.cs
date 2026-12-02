using Chmonos.Core.Models;

namespace Chmonos.Core.Services;

/// <summary>
/// 無料のバリエーションをダウンロードしたファイルに、そのバリエーションを付ける（docs/spec/conversion.md「持っているバリエーションの候補」）。
/// BOOTH の <see cref="BoothVariation.DownloadableIds"/> と、手元のファイルのダウンロード元の記録（<see cref="DownloadSource.DownloadableId"/>）が
/// 同じ値なら、そのファイルはそのバリエーションの物と決まる（ユーザ判断 2026-11-06・2026-12-02「合えば自動で付ける」）。
/// 推した値ではなく、BOOTH とブラウザの記録に書いてある同じ ID を読んだ事実なので、候補にせずに付ける。
/// 付けたバリエーションに購入の記録が無ければ、自分用・0円の行も足す（ユーザ判断 2026-12-02「購入の行も足す」。
/// 編集画面は購入の記録のあるバリエーションにだけファイルを付けたままにするので、足さないと開いて保存した時に外れる）。
///
/// **付けるのは、そのファイルの ID の持ち主が決まった・変わった時（初めて入った時を含む）か、ダウンロード元の記録を持つファイルが新しく入った時だけ。**
/// 書くたびに空の所へ付けると、人が「指定しない」に戻したファイルへまた付く（ユーザ手動設定を消さない）。
/// 既に付いているファイルは変えない。同じ ID が2つ以上のバリエーションに出たら付けない（一意に決まらない）。
/// 保存の口（<c>ItemRepository</c>）が、購入の記録の合わせ直しと同じく、錠の中で書く直前に通す。
/// </summary>
public static class FreeDownloadVariations
{
    /// <param name="beforeBooth">書く前の BOOTH の情報（新しく作る商品なら null）。</param>
    /// <param name="beforeLocal">書く前の手元の情報（新しく作る商品なら null）。</param>
    /// <returns>付けた後の手元の情報。付ける物が無ければ <paramref name="local"/> そのもの。</returns>
    public static LocalBlock Apply(BoothBlock? beforeBooth, LocalBlock? beforeLocal, BoothBlock booth, LocalBlock local)
    {
        var owners = OwnersOf(booth);
        if (owners.Count == 0)
        {
            return local;
        }

        // 見るのは、持ち主が新しく決まった・変わった ID のファイルと、新しく入った（または新しくダウンロード元が読めた）ファイルだけ。
        // 表全体が変わったかで決めると、無料の商品に新しい版のファイルが足されて ID が1つ増えただけで、
        // 人が「指定しない」に戻した古い版のファイルにまた付いてしまう
        var before = beforeBooth is null ? [] : OwnersOf(beforeBooth);
        var changedIds = owners
            .Where(pair => !before.TryGetValue(pair.Key, out var old) || !old.Order().SequenceEqual(pair.Value.Order()))
            .Select(pair => pair.Key)
            .ToHashSet();
        var seen = (beforeLocal?.LocalFiles ?? [])
            .Where(file => file.DownloadSource?.DownloadableId is not null)
            .Select(file => (file.Hash.ToUpperInvariant(), file.DownloadSource!.DownloadableId!.Value))
            .ToHashSet();

        var held = local.OwnedFiles.Select(file => file.Hash).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var assigned = new List<long>();
        var files = local.LocalFiles.Select(file =>
        {
            if (file.VariationId is not null
                || !held.Contains(file.Hash)
                || file.DownloadSource?.DownloadableId is not { } downloadableId
                || (!changedIds.Contains(downloadableId) && seen.Contains((file.Hash.ToUpperInvariant(), downloadableId)))
                || !owners.TryGetValue(downloadableId, out var variations)
                || variations is not [var variationId])
            {
                return file;
            }

            assigned.Add(variationId);
            return file with { VariationId = variationId };
        }).ToList();

        if (assigned.Count == 0)
        {
            return local;
        }

        var purchases = local.Purchases.ToList();
        foreach (var variationId in assigned.Distinct())
        {
            if (purchases.Any(purchase => purchase.VariationId == variationId))
            {
                continue;
            }

            purchases.Add(new Purchase
            {
                VariationId = variationId,
                NameSnapshot = booth.Variations.First(variation => variation.Id == variationId).Name,
                Price = 0,
                Kind = PurchaseKind.ForSelf,
            });
        }

        return local with { LocalFiles = files, Purchases = purchases };
    }

    /// <summary>
    /// ダウンロードの ID → それを配っている無料のバリエーション。値段が付いているバリエーションは入れない
    /// （BOOTH は有料に ID を出さないが、足す購入の行は0円なので、無料でない物に付けない守り）。
    /// </summary>
    private static Dictionary<long, List<long>> OwnersOf(BoothBlock booth)
    {
        var owners = new Dictionary<long, List<long>>();
        foreach (var variation in booth.Variations)
        {
            if (variation.Price != 0)
            {
                continue;
            }

            foreach (var id in variation.DownloadableIds ?? [])
            {
                if (!owners.TryGetValue(id, out var list))
                {
                    owners[id] = list = [];
                }

                if (!list.Contains(variation.Id))
                {
                    list.Add(variation.Id);
                }
            }
        }

        return owners;
    }

}

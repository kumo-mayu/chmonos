using Chmonos.Core.Models;

namespace Chmonos.Core.Services;

/// <summary>ショップの星とメモ（<see cref="ShopNoteRecord"/>）の読み書きの決まり。</summary>
public static class ShopNotes
{
    /// <summary>そのショップの記録。無ければ null。</summary>
    public static ShopNoteRecord? Of(IEnumerable<ShopNoteRecord> records, string subdomain)
        => records.FirstOrDefault(record => string.Equals(record.Subdomain, subdomain, StringComparison.OrdinalIgnoreCase));

    /// <summary>お気に入りのショップの鍵（大文字小文字を区別しない）。</summary>
    public static IReadOnlySet<string> FavoriteKeys(IEnumerable<ShopNoteRecord> records)
        => records.Where(record => record.IsFavorite)
            .Select(record => record.Subdomain)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 1店ぶんを変える。無ければ作り、星もメモも無くなったら落とす。
    /// 名前の控えと ID は、書くたびに今の値で上書きする（名前が変わっていれば新しい名前で見分けられる）。
    /// 並びは鍵の順にそろえる（ファイルを見比べたときに、変えた所だけが差になる）。
    /// </summary>
    public static List<ShopNoteRecord> Apply(
        IEnumerable<ShopNoteRecord> records,
        string subdomain,
        string? nameHint,
        string? uuid,
        Func<ShopNoteRecord, ShopNoteRecord> change,
        DateTimeOffset now)
    {
        var others = records
            .Where(record => !string.Equals(record.Subdomain, subdomain, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var current = Of(records, subdomain) ?? new ShopNoteRecord { Subdomain = subdomain };
        var changed = change(current) with
        {
            Subdomain = current.Subdomain,
            NameHint = string.IsNullOrWhiteSpace(nameHint) ? current.NameHint : nameHint,
            Uuid = string.IsNullOrWhiteSpace(uuid) ? current.Uuid : uuid,
            UpdatedAt = now,
        };

        if (!changed.IsEmpty)
        {
            others.Add(changed);
        }

        return others.OrderBy(record => record.Subdomain, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// 手元のショップの鍵から BOOTH のショップの鍵へ、星とメモを移す（ショップの紐付け。ユーザ判断 2026-11-28）。
    /// 星とメモはそれぞれで決め、**移す先に既にあれば移す先を残す**（商品 ID の付け替えと同じ決まり）。
    /// 移さなかったメモは元の鍵に残す（ユーザ判断「A」：人が書いた物なので消さない。商品が無くなった店の記録を消さない決まりとも同じ）。
    /// 星は両方に付いていても失う物が無いので、移した扱いにして元から外す。
    /// 何回当てても同じ結果になる（止まった紐付けの続きでも呼ぶ）。変わる物が無ければ書き換えた日時も変えない
    /// </summary>
    /// <returns>新しい一覧（変わる物が無ければ null）と、移す先を残したので元に残したメモがあるか。</returns>
    public static (List<ShopNoteRecord>? Records, bool MemoKept) Move(
        IReadOnlyList<ShopNoteRecord> records,
        string from,
        string to,
        DateTimeOffset now)
    {
        if (Of(records, from) is not { } source)
        {
            return (null, false);
        }

        var target = Of(records, to);
        var sourceHasMemo = !string.IsNullOrWhiteSpace(source.Memo);
        var memoKept = sourceHasMemo && !string.IsNullOrWhiteSpace(target?.Memo);
        var moveMemo = sourceHasMemo && !memoKept;
        if (!source.IsFavorite && !moveMemo)
        {
            return (null, memoKept);
        }

        var targetBefore = target ?? new ShopNoteRecord { Subdomain = to, NameHint = source.NameHint };
        var targetAfter = targetBefore with
        {
            IsFavorite = targetBefore.IsFavorite || source.IsFavorite,
            Memo = moveMemo ? source.Memo : targetBefore.Memo,
            UpdatedAt = now,
        };
        var sourceAfter = source with { IsFavorite = false, Memo = memoKept ? source.Memo : null, UpdatedAt = now };

        var others = records
            .Where(record => !string.Equals(record.Subdomain, from, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(record.Subdomain, to, StringComparison.OrdinalIgnoreCase))
            .ToList();
        others.Add(targetAfter);
        if (!sourceAfter.IsEmpty)
        {
            others.Add(sourceAfter);
        }

        return (others.OrderBy(record => record.Subdomain, StringComparer.OrdinalIgnoreCase).ToList(), memoKept);
    }
}

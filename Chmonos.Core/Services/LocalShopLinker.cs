using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.Core.Services;

/// <summary>
/// 手元のショップ（<c>local-</c> の鍵）を BOOTH のショップへ紐付ける（ユーザ判断 2026-11-28）。
/// その鍵を持つ商品を全部、貼った URL のサブドメインへ移し、星・メモ（<c>shops.json</c>）と外のソフトの情報
/// （<c>extensions/{ns}/shops/{鍵}</c>）も一緒に移す。**BOOTH へは問い合わせない**（サブドメインは URL から読む）。
///
/// 商品・<c>shops.json</c>・外のソフトの情報を順に書くので、<see cref="PendingOperationRunner"/> のやりかけの記録で囲む。
/// 3つの段は入れ子にしない（錠の順「商品の錠 → 置き場の錠 → 保存先の門」を崩さないため。どれかの変え方の中から次を呼ぶと待ち合い得る）。
/// どの段も2回当てても同じ結果になるので、続きは同じ手順をもう一度当てる。
/// </summary>
public sealed class LocalShopLinker(
    ItemRepository items,
    JsonFileStore<List<ShopNoteRecord>> notes,
    ExtensionRepository? extensions)
{
    /// <summary>BOOTH のショップの URL として読めなかった時の文（貼る欄の下に出す）。</summary>
    public const string UnreadableUrl = "ショップのURLとして読めませんでした。https://〇〇.booth.pm/ の形で貼ってください。";

    /// <summary>元が既に BOOTH のショップの時の文。</summary>
    public const string NotLocal = "このショップは、既にBOOTHのショップに紐付いています。";

    /// <summary>
    /// 移す先の鍵を URL から決める。断るなら理由の文を返す。
    /// <c>local-1234abcd.booth.pm</c> のような URL は読み方の形には合い <c>local-</c> の鍵を返すので、ここで断る
    /// （手元のショップへ移すと、BOOTH のショップに紐付けたことにならず、別の手元のショップに混ざるだけ）。
    /// </summary>
    public static (string? To, string? Problem) Plan(string from, string? url)
    {
        if (!LocalShopKey.IsLocal(from))
        {
            return (null, NotLocal);
        }

        return LocalShopKey.SubdomainFromUrl(url) is { } to && !LocalShopKey.IsLocal(to)
            ? (to, null)
            : (null, UnreadableUrl);
    }

    /// <summary>今その鍵のショップを入れている商品（始める時に記録へ書く。続きはここに載った商品だけを移す）。</summary>
    public async Task<IReadOnlyList<string>> HoldersAsync(string from, CancellationToken cancellationToken)
    {
        var loaded = await items.LoadAllAsync(cancellationToken: cancellationToken);
        return [.. loaded.Items
            .Where(item => Holds(item.Local, from))
            .Select(item => item.Id)
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// 移す。商品 → 星とメモ → 外のソフトの情報の順。
    /// 商品は錠の中で今の鍵を見て、まだ元の鍵の時だけ書く（始めた後に人が別のショップへ直した商品を戻さない）。
    /// 名前は使う人が入れた物を残す（ショップの画面の名前は BOOTH から取れていればそちらが出る。<see cref="ShopService"/>）。
    /// </summary>
    public async Task<LocalShopLinkOutcome> RunAsync(
        string from,
        string to,
        string url,
        IReadOnlyList<string> itemIds,
        CancellationToken cancellationToken)
    {
        var moved = new List<string>();
        foreach (var itemId in itemIds)
        {
            var wrote = await items.ChangeLocalAsync(
                itemId,
                local => Holds(local, from) ? local with { Shop = local.Shop! with { Subdomain = to, Url = url } } : null,
                [LocalField.Shop],
                cancellationToken);
            if (wrote)
            {
                moved.Add(itemId);
            }
        }

        var memoKept = false;
        // 移す物が無ければ書かない（ファイルの日時も変えない。見張りが外へ変化を知らせないように）
        await notes.TryUpdateAsync(
            records =>
            {
                var (changed, kept) = ShopNotes.Move(records ?? [], from, to, DateTimeOffset.Now);
                memoKept = kept;
                return changed;
            },
            cancellationToken);
        var written = notes.Load();

        IReadOnlyList<string> keptNamespaces = [];
        if (extensions is not null && ExtensionTarget.Shop(from) is { } source && ExtensionTarget.Shop(to) is { } target)
        {
            keptNamespaces = await extensions.MoveTargetAsync(source, target, cancellationToken, keepSourceOnConflict: true);
        }

        return new LocalShopLinkOutcome(to, moved, memoKept, keptNamespaces, written);
    }

    private static bool Holds(LocalBlock local, string from)
        => local.Shop is { } shop && string.Equals(shop.Subdomain, from, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// 紐付けの結果。<see cref="MemoKept"/>・<see cref="KeptNamespaces"/> は移す先に既にあったので移さず、元の鍵に残した物（窓で知らせる）。
/// <see cref="Notes"/> は書いた後の <c>shops.json</c>（検索の「お気に入りのショップ」に渡す）。
/// </summary>
public sealed record LocalShopLinkOutcome(
    string To,
    IReadOnlyList<string> MovedItemIds,
    bool MemoKept,
    IReadOnlyList<string> KeptNamespaces,
    IReadOnlyList<ShopNoteRecord> Notes);

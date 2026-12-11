using Chmonos.Core.Scanning;
using Chmonos.Core.Models;

namespace Chmonos.Core.Services;

/// <summary>移し替えで捨てるものの理由。名指しで出すために種類を分ける。</summary>
public enum DroppedReason
{
    /// <summary>バリエーションへの紐付け。移した先のバリエーションIDは別物なので持って行けない。</summary>
    VariationLink,

    /// <summary>この商品の説明文から検出したもの。移さず、新しい商品で検出し直す。</summary>
    Detected,

    /// <summary>取得の状態。新しい商品のものが正しい。</summary>
    FetchState,

    /// <summary>
    /// BOOTHの画像に付けた指定（サムネイルの指名・役割）。BOOTHの画像のファイル名は元URLのハッシュで、
    /// URLに商品IDが入るので、移した先の画像とは名前が合わない。
    /// </summary>
    BoothImageChoice,
}

/// <summary>移せなかったもの1件。**名指しで出す**ためにあり、件数だけにしない。</summary>
public sealed record DroppedThing
{
    public required DroppedReason Reason { get; init; }

    /// <summary>画面にそのまま出す説明。</summary>
    public required string Text { get; init; }
}

/// <summary>
/// 移すと二重計上に見えるかもしれない購入記録。
///
/// **金額が同じものを疑う。**仮IDの商品は「バリエーションを指定しない購入」しか
/// 持てないので、移した先の記録とはバリエーションで突き合わせられない。
/// 残る手掛かりが金額しかない。
/// </summary>
public sealed record DuplicatePurchase
{
    /// <summary>移す側の何番目の記録か。ユーザが「これは移さない」と選ぶための番号。</summary>
    public required int Index { get; init; }

    public required int Price { get; init; }

    public required PurchaseKind Kind { get; init; }

    /// <summary>移した先に既にある、同じ金額の記録の数。</summary>
    public required int MatchingAtTarget { get; init; }
}

/// <summary>
/// IDを変更したら何が起きるかの下見。**書き込む前に全部見せる。**
///
/// 「移せないものを名指しで出す」ためにあり、押したあとで気付く形にしない。
/// </summary>
public sealed record ItemIdChangePlan
{
    public required string FromId { get; init; }

    public required string ToId { get; init; }

    /// <summary>移した先の名前。BOOTHから取れていなければ null。</summary>
    public string? TargetName { get; init; }

    /// <summary>移した先が既に手元にあるか。無ければ新しく作る。</summary>
    public required bool TargetExistsLocally { get; init; }

    /// <summary>移した先がBOOTHにあるか。**見つからなくても・確かめられなくても止めない。**</summary>
    public required ItemIdTargetStatus TargetOnBooth { get; init; }

    public bool TargetFoundOnBooth => TargetOnBooth == ItemIdTargetStatus.Found;

    public required int FileCount { get; init; }

    public required int FolderCount { get; init; }

    public required int PurchaseCount { get; init; }

    /// <summary>移せないもの。名指しで出す。</summary>
    public IReadOnlyList<DroppedThing> Dropped { get; init; } = [];

    /// <summary>二重計上に見えるかもしれない購入記録。ユーザに聞く唯一の点。</summary>
    public IReadOnlyList<DuplicatePurchase> Duplicates { get; init; } = [];

    /// <summary>移せるものが1つも無い（元の商品が空）。</summary>
    public bool IsEmpty => FileCount == 0 && FolderCount == 0 && PurchaseCount == 0;
}

/// <summary>
/// 移し先がBOOTHにあるか。「見つからない」と「確かめられなかった」を分ける。
/// 一緒くたにすると、届かなかっただけのIDを「BOOTHにある」と読んで、窓が「移すときに取得します」と言い切っていた（点検 2026-09-29・19）。
/// </summary>
public enum ItemIdTargetStatus
{
    /// <summary>BOOTHにある（手元にある商品も含む）。</summary>
    Found,

    /// <summary>BOOTHが「無い」と答えた（404）。</summary>
    NotFound,

    /// <summary>届かない・BOOTHの不調で確かめられなかった。</summary>
    Unknown,
}

/// <summary>移し替えの結果。</summary>
public enum ItemIdChangeOutcome
{
    Moved,

    /// <summary>元の商品が手元に無い。</summary>
    SourceMissing,

    /// <summary>同じIDへ移そうとした。</summary>
    SameId,

    /// <summary>移した先を用意できなかった。</summary>
    TargetUnavailable,

    /// <summary>
    /// 自分で足した画像のファイルを移した先へ写せなかった。**何も書かず、元の商品を残す。**
    /// 元の商品を消すと画像のフォルダごと消え、二度と取り返せないため。
    /// </summary>
    ImagesNotMoved,

    /// <summary>やりかけの記録（<c>pending-operations.json</c>）を書けなかった。**何も書かず、始めない。**</summary>
    NotRecorded,

    /// <summary>やりかけの続きで見ると、移す先へまだ何も書いていなかった（元はそのまま残っている）。</summary>
    NotStarted,

    /// <summary>
    /// やりかけの続きで見ると、記録した時から元か移す先が変わっていた（人が触った・同じIDで作り直した）。**何も書かず、元も消さない。**
    /// </summary>
    ChangedSinceStarted,
}

/// <summary>
/// IDの変更をやりかけの記録へ書く指紋（<see cref="OperationFingerprint.Of"/>）。
/// <paramref name="Target"/> と <paramref name="Merged"/> は、移す先へ書く直前（移す先の錠の中）にだけ入れる。
/// </summary>
/// <param name="Source">移す元の <c>local</c>。</param>
/// <param name="Target">移す先の、合わせる前の <c>local</c>。</param>
/// <param name="Merged">移す先へ書く、合わせた後の <c>local</c>。</param>
/// <param name="References">始めた時に元のIDを指していた、商品の JSON の外の参照。始めた時の1回目にだけ入れる（後の書き直しでは null のまま、記録の値を残す）。</param>
public sealed record ItemIdChangeFingerprints(
    string Source,
    string? Target = null,
    string? Merged = null,
    ItemIdReferences? References = null);

/// <summary>
/// IDの変更を始めた時に、元のIDを指していた参照（やりかけの記録の <c>references</c>。外部の点検 2026-10-06・L110）。
///
/// 続きは参照を「古いIDを新しいIDへ」書き換える。今の様子だけで当てると、止まった後に元のIDで登録し直した
/// 持っていないアバターや、その後に作った改変まで移す先へ書き換えてしまう。続きで書き換えるのは、ここに載せた物だけにする。
/// 載せるのは見分けに足りる最小の物（改変ID・商品ID・素体の名前と、登録簿に元のIDの行があったか）。
/// 足跡と知らせは表示のための控えなので載せず、今の様子のまま書き換える。
/// </summary>
public sealed record ItemIdReferences
{
    /// <summary>元のIDをアバターか構成物として使っていた改変の ID。</summary>
    public IReadOnlyList<string> Modifications { get; init; } = [];

    /// <summary>
    /// 登録簿に元のIDの行があったか。続きでは、移す先の行がまだ無いときだけ書き換える——
    /// 移す先の行が既にあるなら、行はもう移っていて、元のIDの行は後から登録し直した物。
    /// </summary>
    public bool RegistryEntry { get; init; }

    /// <summary>元のIDを素体そのものとして指していた素体のグループの名前。</summary>
    public IReadOnlyList<string> BaseGroups { get; init; } = [];

    /// <summary>元のIDを指していた商品の ID（対応アバター・バリエーションの対応・変換のつなぎ先・新しい版の向き先。<see cref="LocalReferences"/> の表）。</summary>
    public IReadOnlyList<string> LinkingItems { get; init; } = [];
}

/// <summary>
/// 商品まるごとを別のIDへ移すときの、移せるもの／移せないものの決まり。
///
/// **「この商品から外す」とは別の操作。**あちらは*ファイル*を動かすもので、
/// こちらは*商品ごと*を動かすもの。同じボタンに畳むと、押した結果が
/// 「メモが残る／残らない」で変わることになる。
///
/// **IDは書き換えない。**新しいIDの商品へ中身を移し、元の商品を消す。
/// 商品IDはファイル名にもフォルダ名にもなっていて、他の商品からも名前で
/// 参照されているので、IDだけ書き換えると参照が全部迷子になる。
/// </summary>
public static class ItemIdChange
{
    /// <summary>
    /// 何が起きるかを先に組み立てる。**ここでは何も書かない。**
    /// </summary>
    public static ItemIdChangePlan Plan(ItemRecord source, ItemRecord? target, string toId, ItemIdTargetStatus onBooth)
    {
        var dropped = new List<DroppedThing>();

        // バリエーションへの紐付け。**見落とすと危険**——移した先で別のバリエーションの
        // ファイルとして表示され、数字が偶然一致すると間違ったまま黙って通る
        var linkedFiles = source.Local.LocalFiles.Count(file => file.VariationId is not null);
        if (linkedFiles > 0)
        {
            dropped.Add(new DroppedThing
            {
                Reason = DroppedReason.VariationLink,
                Text = $"ファイル {linkedFiles} 件の「どのバリエーションか」の指定",
            });
        }

        var linkedPurchases = source.Local.Purchases.Count(purchase => purchase.VariationId is not null);
        if (linkedPurchases > 0)
        {
            dropped.Add(new DroppedThing
            {
                Reason = DroppedReason.VariationLink,
                Text = $"購入記録 {linkedPurchases} 件の「どのバリエーションか」の指定。金額は残ります",
            });
        }

        // バリエーションごとの対応（人が決めた分）。元の商品のバリエーションIDを指すので、購入記録と同じく持って行けない。
        // バリエーションを選ばない購入の行もここで捨てる（移した先の購入と突き合わせられず、どれの対応かを言えない）
        var variationTargets = source.Local.VariationTargets.Count;
        if (variationTargets > 0)
        {
            dropped.Add(new DroppedThing
            {
                Reason = DroppedReason.VariationLink,
                Text = $"バリエーション {variationTargets} 件の対応の指定",
            });
        }

        // 検出したもの。この商品の説明文から取ったので、新しい商品では取り直す（バリエーションの名前から見つけた対応も同じ）
        var avatarCount = source.Local.Avatars.Count + source.Local.AvatarBases.Count + source.Local.DetectedVariationTargets.Count;
        if (avatarCount > 0)
        {
            var manual = source.Local.Avatars.Count(link => link.Source == AvatarLinkSource.Manual);
            var text = $"対応アバターの記録 {avatarCount} 件";
            if (manual > 0)
            {
                text += $"（うち手で指定した {manual} 件も消えます）";
            }

            dropped.Add(new DroppedThing
            {
                Reason = DroppedReason.Detected,
                Text = text + "。移した先で検出し直せます",
            });
        }

        // BOOTHの画像に付けた指定。自分で足した画像の分は画像ごと移るが、
        // BOOTHの画像は移した先で別の名前になるので、指したまま移すと空振りする
        var boothChoices = BoothImageChoices(source.Local);
        if (boothChoices > 0)
        {
            dropped.Add(new DroppedThing
            {
                Reason = DroppedReason.BoothImageChoice,
                Text = $"BOOTHの画像に付けたサムネイルの指定・役割 {boothChoices} 件。自分で追加した画像の分は移ります",
            });
        }

        // 取得の状態。新しい商品のものが正しい。BOOTH で見つけた新しい版の控えも、元の商品の更新履歴から取った物なので同じ
        if (source.Booth.WasEverFetched || source.Local.LastFetchedAt is not null || source.Local.ContentUpdate is not null)
        {
            dropped.Add(new DroppedThing
            {
                Reason = DroppedReason.FetchState,
                Text = source.Local.ContentUpdate is null
                    ? "BOOTHから取得した情報と、最終取得・次回予定・販売終了のマーク"
                    : "BOOTHから取得した情報と、最終取得・次回予定・販売終了・新しい版のマーク",
            });
        }

        return new ItemIdChangePlan
        {
            FromId = source.Id,
            ToId = toId,
            TargetName = target?.DisplayName,
            TargetExistsLocally = target is not null,
            TargetOnBooth = onBooth,
            FileCount = source.Local.LocalFiles.Count,
            FolderCount = source.Local.LocalFolders.Count,
            PurchaseCount = source.Local.Purchases.Count,
            Dropped = dropped,
            Duplicates = FindDuplicates(source, target),
        };
    }

    /// <summary>
    /// 二重計上に見えるかもしれない購入記録を探す。
    ///
    /// **金額が一致するものだけを疑う。**バリエーションでは突き合わせられないので、
    /// 残る手掛かりが金額しかない。種類（自分用・贈った・貰った）が違えば
    /// 別の買い物なので疑わない。金額が未入力のものも突き合わせようがないので疑わない。
    /// </summary>
    private static List<DuplicatePurchase> FindDuplicates(ItemRecord source, ItemRecord? target)
    {
        if (target is null || target.Local.Purchases.Count == 0)
        {
            return [];
        }

        var found = new List<DuplicatePurchase>();

        for (var index = 0; index < source.Local.Purchases.Count; index++)
        {
            var purchase = source.Local.Purchases[index];
            if (purchase.Price is not { } price)
            {
                continue;
            }

            var matching = target.Local.Purchases.Count(
                other => other.Price == price && other.Kind == purchase.Kind);

            if (matching > 0)
            {
                found.Add(new DuplicatePurchase
                {
                    Index = index,
                    Price = price,
                    Kind = purchase.Kind,
                    MatchingAtTarget = matching,
                });
            }
        }

        return found;
    }

    private static int BoothImageChoices(LocalBlock local)
        => (local.ThumbnailImage is { } pinned && !UserImageName.IsUserAdded(pinned) ? 1 : 0)
            + local.ImageRoles.Keys.Count(name => !UserImageName.IsUserAdded(name));

    /// <summary>
    /// 移したあとの <c>Local</c> を組み立てる。
    ///
    /// **移した先が持っている入力は潰さない。**そちらもユーザが入れたものだから。
    /// 持っていない項目だけ、移す側から引き継ぐ。
    /// </summary>
    /// <param name="skipped">移さない購入記録の番号（二重計上と判断したもの）。</param>
    /// <param name="fromId">移す元のID。移す元が自分自身を指していた所（変換のつなぎ先）を移した先へ向け直すのに使う。</param>
    /// <param name="toId">移した先のID。</param>
    public static LocalBlock Merge(LocalBlock source, LocalBlock target, IReadOnlySet<int> skipped, string fromId, string toId)
    {
        var purchases = source.Purchases
            .Where((_, index) => !skipped.Contains(index))

            // バリエーションIDは持って行けない。移した先のIDは別物なので、
            // 指したまま移すと**間違ったまま黙って通る**
            .Select(purchase => purchase with { VariationId = null })
            .Concat(target.Purchases)
            .ToList();

        // 人の操作なので、無い場所は外さない（取り込みの仕事。LocalFileMerger.MergeByHand）
        var merged = LocalFileMerger.MergeByHand(
            target.LocalFiles,
            source.LocalFiles.Select(file => file with { VariationId = null }).ToList());

        // 外した印は、移した先が持っている行なら移した先の答えのまま（2026-10-05・file-lifecycle.md「気になった所」12）。
        // 突き合わせの決まり（両方が外していた時だけ残す）は「未確定から選び直した」ための物で、ここに当てると
        // 移す元の外していない行が勝ち、移した先で「この商品のものではない」と決めたファイルが黙って持ち物に戻っていた。
        // 移す元だけが持つ行は、移す元の印をそのまま運ぶ
        // 手で直した JSON に同じハッシュの行が2つあっても落ちないよう、突き合わせ（後の行が勝つ）と同じく上書きで集める
        var targetDetached = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in target.LocalFiles)
        {
            targetDetached[file.Hash] = file.Detached;
        }

        var files = merged
            .Select(file => targetDetached.TryGetValue(file.Hash, out var detached) && detached != file.Detached
                ? file with { Detached = detached }
                : file)
            .ToList();

        var folders = target.LocalFolders
            .Concat(source.LocalFolders.Where(folder => !target.LocalFolders.Any(existing =>
                string.Equals(existing.Path, folder.Path, StringComparison.OrdinalIgnoreCase))))
            .ToList();

        // 自分で足した画像は、手元のファイルと同じく両方を残す（移した先の分を先に）。
        // 保存名は中身のハッシュなので、同じ名前なら同じ絵——1枚にまとめ、覚え書きは空いている方を埋める
        var images = target.UserImages.ToList();
        foreach (var image in source.UserImages)
        {
            var index = images.FindIndex(existing =>
                string.Equals(existing.FileName, image.FileName, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                images.Add(image);
            }
            else if (images[index].Caption is null && image.Caption is not null)
            {
                images[index] = images[index] with { Caption = image.Caption };
            }
        }

        // 役割は移した先の指定を優先し、自分で足した画像の分だけ引き継ぐ。
        // BOOTHの画像の名前は元URLのハッシュで、URLに商品IDが入るので移した先では合わない（下見で名指しする）
        var roles = new Dictionary<string, ImageRole>(target.ImageRoles, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, role) in source.ImageRoles)
        {
            if (UserImageName.IsUserAdded(name))
            {
                roles.TryAdd(name, role);
            }
        }

        return target with
        {
            DisplayName = target.DisplayName ?? source.DisplayName,
            Shop = target.Shop ?? source.Shop,
            Category = target.Category ?? source.Category,

            UserTags = target.UserTags.Count > 0 ? target.UserTags : source.UserTags,
            // 値と値はまだは1組で選ぶ（混ぜると、片方で値を付けた属性が、もう片方の値はまだに隠れて残る）
            Attributes = KeepTargetAttributes(target) ? target.Attributes : source.Attributes,
            PendingAttributes = KeepTargetAttributes(target) ? target.PendingAttributes : source.PendingAttributes,
            Memo = JoinMemo(target.Memo, source.Memo),
            AcquiredAt = target.AcquiredAt ?? source.AcquiredAt,

            // サムネイルの指名も他の1つだけの欄と同じく移した先が優先。
            // 移す側の指名は、自分で足した画像を指すときだけ持って行ける（画像ごと移るので）
            ThumbnailImage = target.ThumbnailImage
                ?? (UserImageName.IsUserAdded(source.ThumbnailImage) ? source.ThumbnailImage : null),

            // お気に入りは「片方が付けていたら付ける」。付けた印を黙って外さない
            IsFavorite = target.IsFavorite || source.IsFavorite,

            // 知らせるかは「片方が切っていたら切る」。勝手に通知を復活させない
            NotifyOnUpdate = target.NotifyOnUpdate && source.NotifyOnUpdate,

            // 非表示は「片方が隠していたら隠す」。勝手に表に出さない
            IsHidden = target.IsHidden || source.IsHidden,

            Purchases = purchases,
            LocalFiles = files,
            LocalFolders = folders,
            UserImages = images,
            ImageRoles = roles,

            // 変換扱いは合わせる（洗い出し 2026-11-10・D3）。前は黙って捨てていた。
            // バリエーションの対応（VariationTargets）は元の商品のバリエーションIDを指すので持って行かない（下見で名指しする）。
            // 新しい版の控え（ContentUpdate）は移した先の物のまま（元の商品の更新履歴から取った物で、移した先には当たらない）
            Conversion = MergeConversion(source.Conversion, target.Conversion, fromId, toId),
        };
    }

    /// <summary>
    /// 変換扱いを合わせる。扱い（自動・プロファイル・扱わない）は、移した先が決めていればそちら、自動のままなら移す元の物。
    /// つなぎ先は移した先の行を先に、移す元の行のうち同じ行（<see cref="ConversionTarget.SameRow"/>）が無い物を足す。同じ行は <see cref="ConversionTarget.Fold"/> で畳む（選んだ行＞外した行＞推した行、同じ順位なら移した先の行。
    /// 前は移した先の行がいつも勝ち、移した先の推した行が、移す元で人が選んだ行を消していた。Codex の点検 2026-11-13 件1）。
    /// 移す元が自分自身をつなぎ先にしていた行（カテゴリが「3Dキャラクター」の商品の推し方）は、移した先を指すように直す
    /// </summary>
    private static ConversionSetting? MergeConversion(ConversionSetting? source, ConversionSetting? target, string fromId, string toId)
    {
        if (source is null)
        {
            return target;
        }

        var moved = source.Targets
            .Select(row => string.Equals(row.AvatarItemId, fromId, StringComparison.Ordinal) ? row with { AvatarItemId = toId } : row);
        var rows = ConversionTarget.Fold(
            (target?.Targets ?? []).Select(row => (row, Moved: false)).Concat(moved.Select(row => (row, Moved: true))));

        var merged = new ConversionSetting
        {
            Mode = target is { Mode: not ConversionMode.Auto } ? target.Mode : source.Mode,
            Targets = rows,
        };
        return merged.IsDefault ? null : merged;
    }

    /// <summary>移す先に属性が1つでも付いていれば（値はまだも含む）、移す先の付け方を残す。ユーザータグと同じ「先が勝つ」。</summary>
    private static bool KeepTargetAttributes(LocalBlock target)
        => target.Attributes.Count > 0 || target.PendingAttributes is { Count: > 0 };

    /// <summary>
    /// メモは**どちらも捨てない**。片方だけ残すと、書いたことが黙って消える。
    /// </summary>
    private static string? JoinMemo(string? target, string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return target;
        }

        return string.IsNullOrWhiteSpace(target) ? source : $"{target}\n\n{source}";
    }
}

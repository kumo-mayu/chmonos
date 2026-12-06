using Chmonos.Core.Models;

namespace Chmonos.Core.Services;

/// <summary>
/// 登録簿の編集。画面からの操作をここに集める。
///
/// 素体グループは名前で参照されているので、改名はitem側の宣言も一緒に書き換える
/// （userTag・属性の改名と同じ扱い）。
///
/// **登録簿は必ず <see cref="Storage.JsonFileStore{T}.UpdateAsync"/> で書く。**
/// 検出が同じファイルを書くので、読んでから書くまでの間に割り込まれると片方の変更が消える（U15）。
/// </summary>
public sealed partial class AvatarService
{
    /// <summary>
    /// 表示名を手で付ける。付けた名前は自動では上書きしない（ユーザ判断 #54）。
    /// **空にすると自動に戻る**（正式名から計算した名前を出す）。
    /// 名前の欄には自動の名前が入っているので、変えずに「名前を保存」を押すと自動の名前が手で付けた名前として固まり、
    /// 付け方を直しても変わらなくなる。自動の名前と同じなら自動のままにする。
    /// </summary>
    public async Task SetDisplayNameAsync(string itemId, string name, CancellationToken cancellationToken = default)
        => await UpdateEntryAsync(
            itemId,
            entry =>
            {
                var typed = name.Trim();
                var automatic = AvatarNames.ShownName(entry with { DisplayName = null });

                // 自動の名前と同じなら付けていないのと同じ（付け方を直せば一緒に直るよう、書かない）
                return entry with { DisplayName = typed.Length == 0 || typed == automatic ? null : typed };
            },
            cancellationToken);

    /// <summary>メモを書く。</summary>
    public async Task SetMemoAsync(string itemId, string? memo, CancellationToken cancellationToken = default)
        => await UpdateEntryAsync(
            itemId,
            entry => entry with { Memo = string.IsNullOrWhiteSpace(memo) ? null : memo.Trim() },
            cancellationToken);

    /// <summary>
    /// 手動で「所有している」を立てる／外す。
    /// 計算による所有（本体を取り込んでいる）とは和を取るので、ここを外しても消えないことがある。
    /// </summary>
    public async Task SetOwnedManuallyAsync(string itemId, bool owned, CancellationToken cancellationToken = default)
        => await UpdateEntryAsync(itemId, entry => entry with { IsOwnedManually = owned }, cancellationToken);

    /// <summary>
    /// アバターとして扱うかを手で決める。null に戻すと規則の判定に従う。
    /// 販売終了でcategoryを引けないものなど、規則で拾えない例外のために使う。
    /// </summary>
    /// <summary>
    /// 商品を、人がアバターと指定した物（<c>avatarOverride: true</c>）として登録簿に載せる（ユーザ判断 2026-10-07）。
    /// 登録簿は BOOTH のカテゴリが3Dキャラクターの物と、ほかの商品の対応アバターに挙がった物しか載せないので、
    /// 作者がカテゴリを別の物にしたアバターは載らず、扱いを変える場所が無かった。項目は商品の記録から作り、BOOTH には問い合わせない
    /// </summary>
    public async Task RegisterAvatarAsync(string itemId, CancellationToken cancellationToken = default)
    {
        if (await _store.Items.LoadAsync(itemId, cancellationToken) is not { } item)
        {
            return;
        }

        await _store.Avatars.UpdateAsync(
            registry => Sorted(
                registry,
                registry.Entries.Any(entry => entry.ItemId == itemId)
                    ? registry.Entries.Select(entry => entry.ItemId == itemId ? entry with { AvatarOverride = true } : entry)
                    : [.. registry.Entries, new AvatarRegistryEntry
                    {
                        ItemId = itemId,
                        BoothName = item.Booth.Name,

                        // BOOTH の名前が無い商品（BOOTHに無い商品など）は、手で付けた名前を表示名にする（外部の点検 2026-10-07。
                        // 入れないと商品IDだけのアバターになり、名前での照合にも使えなかった）
                        DisplayName = string.IsNullOrWhiteSpace(item.Booth.Name) ? item.Local.DisplayName : null,
                        ShopName = item.Booth.Shop?.Name ?? item.Local.Shop?.Name,
                        // カテゴリは BOOTH で見た値だけ（手で入れたカテゴリを入れると、自動の判定に混ざり、
                        // 「登録を外す」の後もアバターのまま残った。外部の点検 2026-10-07・spec の「手で入れたカテゴリでは載せない」）
                        Category = item.Booth.Category?.Name,
                        CheckedAt = item.Booth.FetchedAt,
                        Aliases = BuildAliasesFromTags(item.Booth),
                        AvatarOverride = true,
                    }],
                registry.BaseGroups),
            cancellationToken);
    }

    public async Task SetAvatarOverrideAsync(
        string itemId,
        bool? value,
        CancellationToken cancellationToken = default)
        => await UpdateEntryAsync(itemId, entry => entry with { AvatarOverride = value }, cancellationToken);

    /// <summary>
    /// このアバターの共通素体を決める。まだ無いグループ名なら作る。
    /// null／空を渡すと所属を外す。
    /// </summary>
    public async Task SetBaseAsync(string itemId, string? baseName, CancellationToken cancellationToken = default)
    {
        var trimmed = string.IsNullOrWhiteSpace(baseName) ? null : baseName.Trim();

        await _store.Avatars.UpdateAsync(
            registry =>
            {
                // 素体を選んだら「素体に入れない」の印は下ろす（人が新しく決め直したので、前の決定は要らない）
                var entries = registry.Entries
                    .Select(entry => entry.ItemId == itemId
                        ? entry with { BaseName = trimmed, NoBase = trimmed is null && entry.NoBase }
                        : entry);

                return Sorted(registry, entries, trimmed is null ? registry.BaseGroups : WithManualBase(registry.BaseGroups, trimmed));
            },
            cancellationToken);
    }

    /// <summary>
    /// アバターをこの素体から外す（メモ46・ユーザ判断 2026-10-05 1-B）。素体の詳細の一覧の右クリックと、アバターの詳細の「素体から外す」が使う。
    /// 手で決めた所属なら <see cref="AvatarRegistryEntry.BaseName"/> を空にし、名前から推した仲間なら
    /// <see cref="AvatarRegistryEntry.NoBase"/> を立てる。手で決めた所属を空にしても名前から同じ素体に推されるときは、
    /// 印も立てる（空にしただけでは一覧に残り、外れたように見えない）。
    /// **錠の中で今の値を見て決める**——画面が読んだ後に所属が変わっていたら、その素体に入っていないので何もしない。
    /// </summary>
    public async Task RemoveFromBaseAsync(string itemId, string baseName, CancellationToken cancellationToken = default)
    {
        bool Same(string? name) => string.Equals(name?.Trim(), baseName.Trim(), StringComparison.CurrentCultureIgnoreCase);

        await _store.Avatars.UpdateAsync(
            registry =>
            {
                var lookup = AvatarBaseKeys.Lookup([.. registry.BaseGroups.Where(group => !group.Rejected)]);
                string? Inferred(AvatarRegistryEntry entry) => IsAvatar(entry) ? AvatarBaseKeys.InferBaseOf(entry, lookup) : null;

                var changed = false;
                var entries = registry.Entries
                    .Select(entry =>
                    {
                        if (entry.ItemId != itemId)
                        {
                            return entry;
                        }

                        if (!string.IsNullOrWhiteSpace(entry.BaseName))
                        {
                            if (!Same(entry.BaseName))
                            {
                                return entry;
                            }

                            var cleared = entry with { BaseName = null };
                            changed = true;
                            return Same(Inferred(cleared)) ? cleared with { NoBase = true } : cleared;
                        }

                        if (!Same(Inferred(entry)))
                        {
                            return entry;
                        }

                        changed = true;
                        return entry with { NoBase = true };
                    })
                    .ToList();

                return changed ? Sorted(registry, entries, registry.BaseGroups) : registry;
            },
            cancellationToken);
    }

    /// <summary>
    /// 共通素体を手で足す（アバターの管理の「共通素体」の一覧の上の欄・ユーザ判断 2026-09-28）。
    /// どのアバターにもまだ結ばない。足した素体は検出の照合にも使われ、検出し直しでは消えない。
    /// </summary>
    public async Task<AvatarBaseAddOutcome> AddBaseAsync(string name, CancellationToken cancellationToken = default)
    {
        var trimmed = NameText.Normalize(name);
        if (trimmed.Length == 0)
        {
            return AvatarBaseAddOutcome.AlreadyThere;
        }

        var outcome = AvatarBaseAddOutcome.Added;

        await _store.Avatars.UpdateAsync(
            registry =>
            {
                var existing = registry.BaseGroups.FirstOrDefault(group =>
                    string.Equals(group.Name, trimmed, StringComparison.CurrentCultureIgnoreCase));

                outcome = existing switch
                {
                    null => AvatarBaseAddOutcome.Added,
                    { Rejected: true } => AvatarBaseAddOutcome.Restored,
                    _ => AvatarBaseAddOutcome.AlreadyThere,
                };

                // 既に一覧にある素体は、書き換えない（手で足した印を後から立てると、検出が作った物と見分けが付かなくなる）
                return outcome == AvatarBaseAddOutcome.AlreadyThere
                    ? registry
                    : Sorted(registry, registry.Entries, WithManualBase(registry.BaseGroups, trimmed));
            },
            cancellationToken);

        return outcome;
    }

    /// <summary>
    /// 名前の素体を「人が決めた物」として一覧に入れる。
    /// 無ければ手で足した印を付けて作る。消した印が付いていれば、印を下ろして手で足した物にする
    /// （人が同じ名前をもう一度選んだので、別名の付け直しと同じく印を下ろす・X1）。
    /// 既にある素体はそのまま（検出が作った物に印を立てない）。
    /// </summary>
    private static List<AvatarBaseGroup> WithManualBase(IEnumerable<AvatarBaseGroup> groups, string name)
    {
        var list = groups
            .Select(group => group.Rejected && string.Equals(group.Name, name, StringComparison.CurrentCultureIgnoreCase)
                ? group with { Rejected = false, IsManual = true }
                : group)
            .ToList();

        if (!list.Any(group => string.Equals(group.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            list.Add(new AvatarBaseGroup { Name = name, IsManual = true });
        }

        return list;
    }

    /// <summary>
    /// 共通素体を足す欄の候補。今ある物から出す：一覧にある素体（選ぶとその素体へ移る）、
    /// 消した素体（選ぶと戻る）、同梱の初期辞書でまだ入っていない素体。
    ///
    /// 商品の対応素体と、アバターの所属の名前は、どちらもグループの名前から来るので登録簿の名前に含まれる
    /// （グループを消すと商品の宣言も消し、改名すると一緒に書き換える）。
    /// 別名は入れない：別名を素体として足すと、同じ素体が2つに割れる。
    /// </summary>
    public static IReadOnlyList<string> BaseNameCandidates(AvatarRegistry registry)
        => registry.BaseGroups.Select(group => group.Name)
            .Concat(registry.Entries.Select(entry => entry.BaseName).OfType<string>())
            .Concat(AvatarBaseSeed.Groups.Select(group => group.Name))
            .Where(name => name.Trim().Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(name => name, StringComparer.CurrentCulture)
            .ToList();

    /// <summary>
    /// 商品ページの「＋ 追加」に混ぜる共通素体の候補（ユーザ判断 2026-09-28）。
    /// 登録簿の素体のうち、削除していない物で、この商品にまだ付いていない物。
    ///
    /// 足す欄（<see cref="BaseNameCandidates"/>）と違い、消した素体と初期辞書の素体は出さない：
    /// 商品の対応素体は検索で素体の兄弟をつなぐためにあり、登録簿に無い素体を付けてもつなぐ先が無い。
    /// 商品から外した（Rejected の）素体は候補に残す——選び直すと戻る（「消したもの」の［戻す］と同じ）。
    /// </summary>
    public static IReadOnlyList<string> ItemBaseCandidates(AvatarRegistry registry, IEnumerable<AvatarBaseLink> links)
    {
        var attached = links
            .Where(link => !link.Rejected)
            .Select(link => link.BaseName)
            .ToHashSet(StringComparer.CurrentCultureIgnoreCase);

        return registry.BaseGroups
            .Where(group => !group.Rejected && group.Name.Trim().Length > 0 && !attached.Contains(group.Name))
            .Select(group => group.Name)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(name => name, StringComparer.CurrentCulture)
            .ToList();
    }

    /// <summary>
    /// 商品の対応素体に、人が選んだ素体を足す。手で足した物は <see cref="AvatarLinkSource.Manual"/>
    /// （検出し直しは Manual 以外を作り直すので、出どころを変えないと次の検出で消える）。
    /// 外した素体を選び直したときは、行を増やさず消した印を下ろす（「消したもの」の［戻す］と同じ形）。
    /// </summary>
    public static IReadOnlyList<AvatarBaseLink> WithManualBaseLink(IReadOnlyList<AvatarBaseLink> links, string baseName)
    {
        if (links.Any(link => string.Equals(link.BaseName, baseName, StringComparison.CurrentCultureIgnoreCase)))
        {
            return links
                .Select(link => string.Equals(link.BaseName, baseName, StringComparison.CurrentCultureIgnoreCase)
                    ? link with { Source = AvatarLinkSource.Manual, Rejected = false, Confirmed = true }
                    : link)
                .ToList();
        }

        return [.. links, new AvatarBaseLink { BaseName = baseName, Source = AvatarLinkSource.Manual, Confirmed = true }];
    }

    /// <summary>
    /// 確認待ちの対応アバター（検出の推定）を、人が確かめた物にする（ユーザ判断 2026-10-06・メモ83）。
    /// 出どころは手入力に付け替える——検出し直しは Manual 以外を作り直すので、出どころを残すと次の検出で確認待ちに戻る
    /// （消す・戻すと同じ作法）。消した行・確認済みの行・名指ししなかった行には触らない。
    /// 変える行が1つも無ければ null（書かない）。
    /// </summary>
    public static IReadOnlyList<AvatarLink>? WithConfirmedAvatars(
        IReadOnlyList<AvatarLink> links,
        IReadOnlyCollection<string> avatarItemIds)
    {
        var wanted = avatarItemIds.ToHashSet(StringComparer.Ordinal);
        var changed = false;
        var result = links
            .Select(link =>
            {
                if (link.Rejected || link.Confirmed || !wanted.Contains(link.AvatarItemId))
                {
                    return link;
                }

                changed = true;
                return link with { Source = AvatarLinkSource.Manual, Confirmed = true };
            })
            .ToList();

        return changed ? result : null;
    }

    /// <summary>
    /// 対応アバターを手で足す（商品ページ・編集画面の「＋ 追加」と、外から使う API。どちらもここを通して作法を揃える）。
    /// 足した物は Manual なので、次の検出でも消えない。一度消した物・確認待ちの物を選び直したときは、行を増やさず
    /// 手入力・確認済みにして消した印を下ろす（在るかは錠の中の今の一覧で見る）
    /// </summary>
    public static IReadOnlyList<AvatarLink> WithManualAvatarLink(IReadOnlyList<AvatarLink> links, string avatarItemId, string name)
        => links.Any(link => link.AvatarItemId == avatarItemId)
            ? links
                .Select(link => link.AvatarItemId == avatarItemId
                    ? link with { Source = AvatarLinkSource.Manual, Rejected = false, Confirmed = true }
                    : link)
                .ToList()
            : [.. links, new AvatarLink { AvatarItemId = avatarItemId, Name = name, Source = AvatarLinkSource.Manual, Confirmed = true }];

    /// <summary>
    /// この対応は違う、と消す。消しただけだと次の検出で復活するので、Manual に付け替えたうえで消した印を立てる
    /// （再検出のマージは Manual の宣言だけを残して他を作り直すので、出どころを変えないと行ごと作り直されて印が消える）。
    /// 検出の適合率は実測で89%。1割は誤りが出るので、消せないと噛み合わない
    /// </summary>
    public static IReadOnlyList<AvatarLink> WithRejectedAvatar(IReadOnlyList<AvatarLink> links, string avatarItemId)
        => links
            .Select(link => link.AvatarItemId == avatarItemId
                ? link with { Source = AvatarLinkSource.Manual, Rejected = true, Confirmed = true }
                : link)
            .ToList();

    /// <summary>対応している共通素体を、この商品から消す（対応アバターと同じ形：行は残して手入力に付け替え、消した印を立てる。X3/X4）。</summary>
    public static IReadOnlyList<AvatarBaseLink> WithRejectedBase(IReadOnlyList<AvatarBaseLink> links, string baseName)
        => links
            .Select(link => string.Equals(link.BaseName, baseName, StringComparison.CurrentCultureIgnoreCase)
                ? link with { Source = AvatarLinkSource.Manual, Rejected = true, Confirmed = true }
                : link)
            .ToList();

    /// <summary>
    /// 説明文の素体の候補を「違う」として消す（ユーザ判断 2026-09-29：対応アバターの消し方と同じ作法）。
    /// 商品に消した印付きの手入力の行を残す——候補は商品に付いている素体（消した物も）を出さないので二度と出ず、
    /// 「消したもの」の欄に並んで戻せる。既に行があれば何もしない（付いている物・消した物を上書きしない）
    /// </summary>
    public static IReadOnlyList<AvatarBaseLink> WithDismissedBaseMention(IReadOnlyList<AvatarBaseLink> links, string baseName)
    {
        if (links.Any(link => string.Equals(link.BaseName, baseName, StringComparison.CurrentCultureIgnoreCase)))
        {
            return links;
        }

        return [.. links, new AvatarBaseLink { BaseName = baseName, Source = AvatarLinkSource.Manual, Confirmed = true, Rejected = true }];
    }

    /// <summary>
    /// このグループの一致から衣装の互換を推し量ってよいかを切り替える。
    /// 同じ素体を名乗っていても衣装が合わない組は false にする。
    /// </summary>
    public async Task SetInferClothingAsync(
        string name,
        bool infer,
        CancellationToken cancellationToken = default)
        => await UpdateGroupAsync(name, group => group with { InferClothing = infer }, cancellationToken);

    /// <summary>
    /// 素体の中のアバターの並びを決める（ユーザ指示 2026-11-04）。空の並びは「並べていない」と同じなので null にする
    /// （空の配列を書き出すと、並べた跡のように読める）。
    /// </summary>
    public async Task SetBaseMemberOrderAsync(
        string name,
        IReadOnlyList<string>? order,
        CancellationToken cancellationToken = default)
        => await UpdateGroupAsync(
            name,
            group => group with { MemberOrder = order is { Count: > 0 } ? order.Distinct(StringComparer.Ordinal).ToList() : null },
            cancellationToken);

    /// <summary>素体グループの配布商品IDを結び付ける。</summary>
    public async Task SetBaseItemIdAsync(
        string name,
        string? itemId,
        CancellationToken cancellationToken = default)
        => await UpdateGroupAsync(
            name,
            group => group with { ItemId = string.IsNullOrWhiteSpace(itemId) ? null : itemId.Trim() },
            cancellationToken);

    /// <summary>
    /// 共通素体に画像を1枚付ける（ユーザ判断 2026-11-20・152 の案A）。前に付けた画像は差し替え、ほかの素体が指していなければファイルも消す。
    ///
    /// ファイルを先に保存してから、錠の中で素体がまだ在るかを見て書く。画像の圧縮は重いので、錠の中で回すと検出などの書き込みを待たせる。
    /// 素体がもう無ければ書かず、保存したファイルを片付ける
    /// </summary>
    public async Task<BaseImageOutcome> SetBaseImageAsync(
        string name,
        byte[] bytes,
        CancellationToken cancellationToken = default)
    {
        if (_images is null)
        {
            return BaseImageOutcome.Unavailable;
        }

        var fileName = await _images.SaveBaseImageAsync(bytes, cancellationToken);
        if (fileName is null)
        {
            return BaseImageOutcome.NotImage;
        }

        var found = false;
        string? previous = null;

        await _store.Avatars.UpdateAsync(
            registry =>
            {
                var group = LiveGroup(registry, name);
                if (group is null)
                {
                    return registry;
                }

                found = true;
                previous = group.Image;

                // 同じ絵を付け直したときは書かない（名前が中身のハッシュなので、同じ名前になる）
                return string.Equals(previous, fileName, StringComparison.OrdinalIgnoreCase)
                    ? registry
                    : WithGroup(registry, group, group with { Image = fileName });
            },
            cancellationToken);

        await ReleaseBaseImagesAsync(found ? [previous] : [fileName], cancellationToken);
        return found ? BaseImageOutcome.Set : BaseImageOutcome.BaseMissing;
    }

    /// <summary>共通素体に付けた画像を外す。表示は素体の商品の1枚目に戻る。ほかの素体が指していなければファイルも消す</summary>
    public async Task<bool> RemoveBaseImageAsync(string name, CancellationToken cancellationToken = default)
    {
        string? removed = null;

        await _store.Avatars.UpdateAsync(
            registry =>
            {
                // 錠の中で今の値を見る。押した後に別の画像へ差し替わっていても、今付いている物を外す
                if (LiveGroup(registry, name) is not { Image: { } image } group)
                {
                    return registry;
                }

                removed = image;
                return WithGroup(registry, group, group with { Image = null });
            },
            cancellationToken);

        await ReleaseBaseImagesAsync([removed], cancellationToken);
        return removed is not null;
    }

    /// <summary>名前の素体のうち、消した印の無い行。画像は一覧に出る素体にだけ付ける</summary>
    private static AvatarBaseGroup? LiveGroup(AvatarRegistry registry, string name)
        => registry.BaseGroups.FirstOrDefault(group =>
            !group.Rejected && string.Equals(group.Name, name, StringComparison.CurrentCultureIgnoreCase));

    private static AvatarRegistry WithGroup(AvatarRegistry registry, AvatarBaseGroup current, AvatarBaseGroup replaced)
        => Sorted(registry, registry.Entries, registry.BaseGroups.Select(group => ReferenceEquals(group, current) ? replaced : group));

    /// <summary>
    /// 使われなくなったかもしれない素体の画像を消す。**書いた後の最新の登録簿で、どの素体（消した印の行も）も指していない物だけ**
    /// （名前が中身のハッシュなので、同じ絵を付けたほかの素体とファイルを分け合っている）。
    /// 消せなくても記録からは外れているので、ファイルが残るだけ
    /// </summary>
    private async Task ReleaseBaseImagesAsync(IEnumerable<string?> fileNames, CancellationToken cancellationToken)
    {
        if (_images is null)
        {
            return;
        }

        var candidates = fileNames
            .Where(AvatarBaseImage.IsValidName)
            .Select(fileName => fileName!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (candidates.Count == 0)
        {
            return;
        }

        var latest = await _store.Avatars.LoadAsync(cancellationToken);
        foreach (var fileName in candidates.Where(fileName => !AvatarBaseImage.IsReferenced(latest, fileName)))
        {
            try
            {
                await _images.DeleteBaseImageAsync(fileName, cancellationToken);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // 記録からはもう外れている。ほかのアプリが開いているなどで消せなくても、操作は済んだことにする
                Diagnostics.AppLog.Warn("共通素体の画像を消す", $"{fileName} を消せませんでした：{exception.Message}");
            }
        }
    }

    /// <summary>
    /// 素体グループを改名する。名前で参照しているので、
    /// レジストリのアバターと、全itemの宣言を一括で書き換える。新しい名前の素体が既にあれば統合する（画面の道。確認は画面が出す）。
    /// </summary>
    /// <returns>書き換えたitem数。</returns>
    public async Task<int> RenameBaseAsync(
        string oldName,
        string newName,
        CancellationToken cancellationToken = default)
        => await RenameBaseCoreAsync(oldName, newName, allowMerge: true, cancellationToken) ?? 0;

    /// <summary>
    /// 統合しない改名（ローカル API の道）。新しい名前の素体が既にあれば（消した印の付いた行も）何も書き換えずに null を返す。
    ///
    /// 統合は取り消せないので API からはさせない決まりだが、前は改名先があるかを登録簿の錠の外で確かめていた。
    /// 別の素体 A・B を同じまだ無い名前へ同時に改名すると両方が確かめを通り、後の方が統合になって画像が消えた
    /// （Codex の点検 2026-12-06・1件目）。確かめを錠の中へ移し、書き換えと同じ時点の登録簿で判断する。
    /// </summary>
    /// <returns>書き換えたitem数。改名先が既にあって止めたら null。</returns>
    public Task<int?> RenameBaseWithoutMergeAsync(
        string oldName,
        string newName,
        CancellationToken cancellationToken = default)
        => RenameBaseCoreAsync(oldName, newName, allowMerge: false, cancellationToken);

    private async Task<int?> RenameBaseCoreAsync(
        string oldName,
        string newName,
        bool allowMerge,
        CancellationToken cancellationToken)
    {
        var trimmed = newName.Trim();
        if (trimmed.Length == 0 || string.Equals(oldName, trimmed, StringComparison.CurrentCulture))
        {
            return 0;
        }

        // 改名・統合で行き場の無くなった画像（統合元の画像を統合先が持たなかった分・片付けた消した行の画像）
        var released = new List<string?>();

        var written = await _store.Avatars.TryUpdateAsync(
            registry =>
            {
                released.Clear();

                // 統合しない道は、改名先が既にあれば何も変えずに止める。消した印の付いた同名の行も「既にある」に数える：
                // 画面の道はその行を片付けて名前を引き継ぐが、API の入口の確かめは前から消した行も断っていたので、錠の中でも同じ答えにする。
                // 大文字小文字だけを変えるのは同じ素体なので通す
                if (!allowMerge && registry.BaseGroups.Any(group =>
                    !AvatarBaseNames.Same(group.Name, oldName) && AvatarBaseNames.Same(group.Name, trimmed)))
                {
                    return null;
                }

                var entries = registry.Entries
                    .Select(entry => string.Equals(entry.BaseName, oldName, StringComparison.CurrentCultureIgnoreCase)
                        ? entry with { BaseName = trimmed }
                        : entry);

                // 同名のグループが既にあれば統合する。
                // **ただし消した印の付いた同名の行は統合先にしない**（ユーザ判断 2026-09-29）：統合すると、改名した素体が
                // 一覧に出ない行へ吸い込まれ、「改名したら消えた」ように見えた。人が今その名前を付け直したのだから、
                // 消した意思より今の操作を優先し、消した行を片付けて名前を引き継がせる（手で付け直したら印を下ろす今の作法と同じ）
                var groups = registry.BaseGroups
                    .Where(group => !string.Equals(group.Name, oldName, StringComparison.CurrentCultureIgnoreCase))
                    .Where(group => !(group.Rejected && string.Equals(group.Name, trimmed, StringComparison.CurrentCultureIgnoreCase)))
                    .ToList();

                var renamed = registry.BaseGroups
                    .FirstOrDefault(group => string.Equals(group.Name, oldName, StringComparison.CurrentCultureIgnoreCase));

                released.AddRange(registry.BaseGroups
                    .Where(group => group.Rejected && string.Equals(group.Name, trimmed, StringComparison.CurrentCultureIgnoreCase))
                    .Select(group => group.Image));

                var targetIndex = groups.FindIndex(group => string.Equals(group.Name, trimmed, StringComparison.CurrentCultureIgnoreCase));

                if (renamed is not null && targetIndex < 0)
                {
                    // ただの改名は、画像も含めて行をそのまま引き継ぐ
                    groups.Add(renamed with { Name = trimmed });
                }
                else if (renamed is not null)
                {
                    var target = groups[targetIndex];

                    // 統合先へ手で足した印を移す。落とすと、人が足した素体が検出の作った物として扱われる
                    if (renamed.IsManual)
                    {
                        target = target with { IsManual = true };
                    }

                    // 画像は統合先に無ければ引き継ぐ（付けた絵が統合で黙って消えないように・ユーザ判断 2026-11-20）。
                    // 両方にあれば統合先の絵を残す（統合先の名前が残るのと揃える。どちらを残すかは判断待ち）。統合元の絵は行き場が無いので片付ける
                    if (target.Image is null)
                    {
                        target = target with { Image = renamed.Image };
                    }
                    else if (!string.Equals(target.Image, renamed.Image, StringComparison.OrdinalIgnoreCase))
                    {
                        released.Add(renamed.Image);
                    }

                    groups[targetIndex] = target;
                }

                return Sorted(registry, entries, groups);
            },
            cancellationToken);

        // 止めたときは画像・商品の記録・変換の組のどれにも触らない
        if (!written)
        {
            return null;
        }

        await ReleaseBaseImagesAsync(released, cancellationToken);
        return await RewriteBaseNameInItemsAsync(oldName, trimmed, cancellationToken);
    }

    /// <summary>
    /// この素体を名指ししている商品の数。消す前の確認に出す。
    ///
    /// <see cref="AvatarBaseSummary.ItemCount"/> は所持している商品しか数えていないのに対し、
    /// 削除は全商品の宣言を書き換えるので、確認に出す数はこちらで数え直す。
    /// 消すのは戻せない操作なので、押す前に規模が見えている必要がある。
    /// </summary>
    public async Task<int> CountItemsUsingBaseAsync(string name, CancellationToken cancellationToken = default)
    {
        var loaded = await _store.Items.LoadAllAsync(cancellationToken: cancellationToken);

        // 改名・削除が書き換える欄（LocalReferences の表）と同じ物で数える。対応の宣言だけで数えると、確認に出す数が書き換える数より少なくなる
        return loaded.Items.Count(item => LocalReferences.Uses(item.Local, LocalReferenceKind.BaseName, LocalReferences.SameBaseName(name)));
    }

    /// <summary>
    /// 素体グループを消す。所属していたアバターは所属無しに戻る。
    ///
    /// **行は残して消した印を立てる**（ユーザ判断 2026-09-21・X1）。
    /// 行ごと消すと、初期辞書が足し直し、検出が作り直すので、次の検出で丸ごと戻っていた。
    /// </summary>
    /// <returns>書き換えたitem数。</returns>
    public async Task<int> DeleteBaseAsync(string name, CancellationToken cancellationToken = default)
    {
        var released = new List<string?>();

        await _store.Avatars.UpdateAsync(
            registry =>
            {
                released.Clear();
                return Sorted(
                    registry,
                    registry.Entries.Select(entry => string.Equals(entry.BaseName, name, StringComparison.CurrentCultureIgnoreCase)
                        ? entry with { BaseName = null }
                        : entry),
                    registry.BaseGroups.Select(group =>
                    {
                        if (!string.Equals(group.Name, name, StringComparison.CurrentCultureIgnoreCase))
                        {
                            return group;
                        }

                        // 画像は外して片付ける（消した行は一覧に出ないので、画像を持っていても見る所が無い）。
                        // 同じ名前で足し直しても画像は戻らない（並びやメモは行に残るので戻る。判断待ち）
                        released.Add(group.Image);
                        return group with { Rejected = true, Image = null };
                    }));
            },
            cancellationToken);

        await ReleaseBaseImagesAsync(released, cancellationToken);
        return await RewriteBaseNameInItemsAsync(name, null, cancellationToken);
    }

    /// <summary>別名を手で足す。照合に効くので、検出が拾えない表記を補える。</summary>
    public async Task AddAliasAsync(string itemId, string text, CancellationToken cancellationToken = default)
    {
        var trimmed = text.Trim();
        if (trimmed.Length < 2)
        {
            return;
        }

        await UpdateEntryAsync(
            itemId,
            entry => entry.Aliases.Any(alias => string.Equals(alias.Text, trimmed, StringComparison.CurrentCultureIgnoreCase))
                // 一度消したものを足し直す場合は、印を下ろすだけ
                ? entry with
                {
                    Aliases = entry.Aliases
                        .Select(alias => string.Equals(alias.Text, trimmed, StringComparison.CurrentCultureIgnoreCase)
                            ? alias with { Rejected = false }
                            : alias)
                        .ToList(),
                }
                : entry with
                {
                    Aliases = [.. entry.Aliases, new AvatarAlias
                    {
                        Text = trimmed,
                        Count = 0,
                        Source = nameof(AvatarLinkSource.Manual),
                    }],
                },
            cancellationToken);
    }

    /// <summary>
    /// 別名を消す。誤って覚えた表記を落とすため。
    ///
    /// **自動で覚えた別名は、行を消さずに「消した」印を付ける。**
    /// タグから毎回作り直されるので、行ごと消すと次の検出で復活してしまう
    /// （対応アバターの <c>Rejected</c> と同じ形）。
    /// 手で足した別名は検出が作らないので、そのまま消してよい。
    /// </summary>
    public async Task RemoveAliasAsync(string itemId, string text, CancellationToken cancellationToken = default)
        => await UpdateEntryAsync(
            itemId,
            entry => entry with
            {
                Aliases = entry.Aliases
                    .Where(alias => !IsManualMatch(alias, text))
                    .Select(alias => string.Equals(alias.Text, text, StringComparison.CurrentCultureIgnoreCase)
                        ? alias with { Rejected = true }
                        : alias)
                    .ToList(),
            },
            cancellationToken);

    /// <summary>手で足したものを消す指示か。検出が作らないので、行ごと消してよい。</summary>
    private static bool IsManualMatch(AvatarAlias alias, string text)
        => string.Equals(alias.Text, text, StringComparison.CurrentCultureIgnoreCase)
            && string.Equals(alias.Source, nameof(AvatarLinkSource.Manual), StringComparison.Ordinal);

    /// <summary>
    /// この項目をもう一度BOOTHに問い合わせる。
    /// 販売終了から復活した場合や、こちらの判定を疑うときの逃げ道。
    /// </summary>
    public async Task<Booth.BoothFetchStatus> RecheckAsync(string itemId, CancellationToken cancellationToken = default)
    {
        // 問い合わせ先が無いのは組み立ての話（画面からは起こらない）。この型はテストでも作るので落とさず、届かなかった扱いにする
        if (_client is null)
        {
            return Booth.BoothFetchStatus.TemporaryFailure;
        }

        var fetched = await _client.GetItemJsonAsync(itemId, cancellationToken);

        // 答えの読み方と項目への重ね方は検出の確かめ直しと同じ（AnsweredFresh・Refreshed。別名・1枚目の URL も書く。Q3）。
        // 何も決められない答え（届かなかった・読めない応答）は「届かなかった」をそのまま返す（E3。画面は「確認できませんでした」と出す）
        if (AnsweredFresh(itemId, fetched) is not { } fresh)
        {
            return Booth.BoothFetchStatus.TemporaryFailure;
        }

        var notFound = fetched.Status == Booth.BoothFetchStatus.NotFound;
        await UpdateEntryAsync(itemId, entry => Refreshed(entry, fresh, notFound), cancellationToken);
        return notFound ? Booth.BoothFetchStatus.NotFound : Booth.BoothFetchStatus.Success;
    }

    private async Task UpdateEntryAsync(
        string itemId,
        Func<AvatarRegistryEntry, AvatarRegistryEntry> update,
        CancellationToken cancellationToken)
        => await _store.Avatars.UpdateAsync(
            registry => registry.Entries.Any(entry => entry.ItemId == itemId)
                ? Sorted(
                    registry,
                    registry.Entries.Select(entry => entry.ItemId == itemId ? update(entry) : entry),
                    registry.BaseGroups)
                : registry,
            cancellationToken);

    private async Task UpdateGroupAsync(
        string name,
        Func<AvatarBaseGroup, AvatarBaseGroup> update,
        CancellationToken cancellationToken)
        => await _store.Avatars.UpdateAsync(
            registry => Sorted(
                registry,
                registry.Entries,
                registry.BaseGroups.Select(group => string.Equals(group.Name, name, StringComparison.CurrentCultureIgnoreCase)
                    ? update(group)
                    : group)),
            cancellationToken);

    /// <summary>保存する形。人が開いて読むファイルなので、並びを毎回そろえる。</summary>
    private static AvatarRegistry Sorted(
        AvatarRegistry registry,
        IEnumerable<AvatarRegistryEntry> entries,
        IEnumerable<AvatarBaseGroup> groups)
        => new()
        {
            DetectedAt = registry.DetectedAt,
            DetectionRevision = registry.DetectionRevision,
            Entries = entries.OrderBy(entry => entry.ItemId, StringComparer.Ordinal).ToList(),
            BaseGroups = groups.OrderBy(group => group.Name, StringComparer.CurrentCulture).ToList(),
        };

    /// <summary>
    /// 全itemの、素体の名前を持つ欄（<see cref="LocalReferences"/> の表）を書き換える。名前で参照しているので改名・削除に追随が要る。
    /// 前は対応の宣言（<c>avatarBases</c>）だけを直していて、バリエーションの対応・変換のつなぎ先・新しい版の向き先が
    /// 消えた名前を指したまま残った（改名すると変換経由が黙って効かなくなる。洗い出し 2026-11-10・D2）。
    /// 1284件の小さなJSONなら実測で1秒もかからない（userTagの改名と同じ判断）。
    /// </summary>
    private async Task<int> RewriteBaseNameInItemsAsync(
        string oldName,
        string? newName,
        CancellationToken cancellationToken)
    {
        // 人が足した変換の組も素体を名前で指す。数えるのは商品の数なので、組の書き換えは数に入れない
        await _store.ConversionPairs.TryUpdateAsync(file => ConversionPairs.RenameBase(file, oldName, newName), cancellationToken);

        var loaded = await _store.Items.LoadAllAsync(cancellationToken: cancellationToken);
        var matches = LocalReferences.SameBaseName(oldName);
        var updated = 0;

        foreach (var item in loaded.Items.Where(item => LocalReferences.Uses(item.Local, LocalReferenceKind.BaseName, matches)))
        {
            // 全件を先に読んでから順に書く。書く頃には写しが古いので、**書き換えを書く直前の値に当てる**
            // （名指しは他の項目を守るだけで、素体の対応そのものは守らない）。持っていなければ書かない。
            // 書き換える欄の持ち主を全部名乗る（名乗らない欄は、錠の中で今の値に重ねるときに書き換えた分が落ちる）
            var written = await _store.Items.ChangeLocalAsync(
                item.Id,
                current => LocalReferences.Rewrite(current, LocalReferenceKind.BaseName, matches, newName),
                LocalReferences.OwnersOf(LocalReferenceKind.BaseName),
                cancellationToken);

            if (written)
            {
                updated++;
            }
        }

        return updated;
    }
}

using Chmonos.Core.Diagnostics;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.Core.Services;

/// <summary>
/// 何か所も順に書く操作（IDの変更・タグや属性の名前の変更）を、やりかけの記録（<c>pending-operations.json</c>）で囲んで走らせ、
/// 次の起動で残っていた記録の続きを済ませる（ユーザ判断 2026-10-06「A」）。
///
/// 一覧・商品・ほかの参照を順に書くので、途中で落ちると一部だけが新しい名前（ID）を指したまま残っていた。
/// IDの変更は元を消した後で落ちると、もう一度押しても元が無いので始められない。
/// **記録を書けなければ始めない**（落ちたときに続きを当てる手掛かりが無くなるため）。
/// 続きは、どの段も2回当てても同じ結果になる作りに頼る（タグ・属性は操作をそのままもう一度、IDの変更は <see cref="IItemService.ResumeItemIdChangeAsync"/>）。
/// 当てる前に、記録した指紋（<see cref="OperationFingerprint"/>）で「記録した時と同じ物か」を見分け、違えば当てずに知らせて記録を消す。
/// 終えた記録は、消す前に終えた印を書く。消せずに残った行は次の起動で当て直さずに消すだけにし、消せなかったことは知らせる。
///
/// 命令の層（<see cref="Commands.CommandHandler"/>）が1つ持つ。
/// </summary>
public sealed class PendingOperationRunner
{
    /// <summary>続きを済ませられなかった知らせの ID の頭。続きが記録の ID。</summary>
    public const string NotificationPrefix = "pending-operation:";

    private readonly JsonFileStore<List<PendingOperation>>? _journal;
    private readonly IItemService _items;
    private readonly IUserTagService? _userTags;
    private readonly IAttributeService? _attributes;
    private readonly ISettingsService? _settings;
    private readonly INotificationService? _notifications;
    private readonly ExtensionRepository? _extensions;
    private readonly LocalShopLinker? _shopLinker;

    /// <summary>
    /// この起動で始めて、まだ走っている記録。続きを当てる所は飛ばす——起動の裏で続きを読む間に人が押した操作は、
    /// 記録だけ見ると前の起動の残りと見分けが付かず、同じ操作を2本並べて走らせてしまう。
    /// </summary>
    private readonly HashSet<string> _running = new(StringComparer.Ordinal);

    /// <param name="journal">やりかけの記録。null なら記録せずに走らせる（保存先を持たない一部の試験の組み立て）。</param>
    public PendingOperationRunner(
        JsonFileStore<List<PendingOperation>>? journal,
        IItemService items,
        IUserTagService? userTags,
        IAttributeService? attributes,
        ISettingsService? settings,
        INotificationService? notifications,
        ExtensionRepository? extensions = null,
        LocalShopLinker? shopLinker = null)
    {
        _journal = journal;
        _items = items;
        _userTags = userTags;
        _attributes = attributes;
        _settings = settings;
        _notifications = notifications;
        _extensions = extensions;
        _shopLinker = shopLinker;
    }

    /// <summary>
    /// 手元のショップを BOOTH のショップへ紐付ける（<see cref="LocalShopLinker"/>）。記録を書けなければ始めずに null。
    /// 移す商品は始める時に集めて記録へ書く（続きはそれだけを移す）
    /// </summary>
    public async Task<LocalShopLinkOutcome?> LinkLocalShopAsync(string from, string to, string url, CancellationToken cancellationToken)
    {
        var linker = ShopLinker();
        var holders = await linker.HoldersAsync(from, cancellationToken);
        var operation = New(PendingOperationKind.LinkLocalShop) with { ShopFrom = from, ShopTo = to, ShopUrl = url, ShopItems = holders };
        return await RecordedAsync(operation, () => linker.RunAsync(from, to, url, holders, cancellationToken), cancellationToken)
            is (true, var outcome)
            ? outcome
            : null;
    }

    private LocalShopLinker ShopLinker()
        => _shopLinker ?? throw new InvalidOperationException("ショップの紐付けが組み立てのときに渡されていません（アプリの不具合）。");

    /// <summary>商品まるごとを別のIDへ移す。記録を書けなければ <see cref="ItemIdChangeOutcome.NotRecorded"/>。</summary>
    public async Task<ItemIdChangeOutcome> ChangeItemIdAsync(
        string fromId,
        string toId,
        IReadOnlySet<int>? skippedPurchases,
        CancellationToken cancellationToken)
    {
        var operation = New(PendingOperationKind.ChangeItemId) with
        {
            FromId = fromId,
            ToId = toId,
            SkippedPurchases = skippedPurchases is { Count: > 0 } ? [.. skippedPurchases.Order()] : null,
        };

        return await RecordedAsync(
            operation,
            () => _items.ChangeItemIdAsync(
                fromId,
                toId,
                skippedPurchases,
                cancellationToken,
                RecordFingerprintsFor(operation, cancellationToken)),
            cancellationToken) is (true, var outcome)
            ? outcome
            : ItemIdChangeOutcome.NotRecorded;
    }

    /// <summary>IDの変更が指紋を記録へ書く所（元を読んだ直後・移す先へ書く直前）。記録を持たない組み立てでは null。</summary>
    private Func<ItemIdChangeFingerprints, Task<bool>>? RecordFingerprintsFor(
        PendingOperation operation,
        CancellationToken cancellationToken)
    {
        if (_journal is null)
        {
            return null;
        }

        return async fingerprints =>
        {
            PendingOperation Stamped(PendingOperation entry) => entry with
            {
                SourceFingerprint = fingerprints.Source,
                TargetFingerprint = fingerprints.Target,
                MergedFingerprint = fingerprints.Merged,

                // 参照は始めた時の1回目にだけ渡る。書き直しでは記録の値を残す
                References = fingerprints.References ?? entry.References,
            };

            try
            {
                // 自分の行を書き直す。無くなっていれば（手で消した）足し直す——指紋の無いまま移す先へ書くと、続きで見分けられない
                await _journal.UpdateAsync(
                    list => list.Any(entry => entry.Id == operation.Id)
                        ? [.. list.Select(entry => entry.Id == operation.Id ? Stamped(entry) : entry)]
                        : [.. list, Stamped(operation)],
                    cancellationToken);
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                AppLog.Error($"やりかけの記録に指紋を書く（{operation.Kind}）", exception);
                return false;
            }
        };
    }

    /// <summary>ユーザータグの名前の変更・統合（保存した検索の条件まで）。記録を書けなければ null。</summary>
    public async Task<UserTagEditResult?> RenameUserTagAsync(
        string top,
        string? sub,
        string newName,
        CancellationToken cancellationToken)
    {
        var operation = New(PendingOperationKind.RenameUserTag) with { Top = top, Sub = sub, NewName = newName };
        if (_journal is not null && _userTags is not null)
        {
            operation = WithFingerprint(operation, await _userTags.FingerprintRenameAsync(top, sub, newName, cancellationToken));
        }

        return await RecordedAsync(operation, () => RunRenameUserTagAsync(top, sub, newName, cancellationToken), cancellationToken)
            is (true, var result)
            ? result
            : null;
    }

    /// <summary>属性の名前の変更・統合（設定のカードの属性・保存した検索の条件まで）。記録を書けなければ null。</summary>
    public async Task<AttributeEditResult?> RenameAttributeAsync(
        string oldName,
        string newName,
        AttributeMergeValue keep,
        CancellationToken cancellationToken)
    {
        var operation = New(PendingOperationKind.RenameAttribute) with { OldName = oldName, NewName = newName, Keep = keep };
        if (_journal is not null && _attributes is not null)
        {
            operation = WithFingerprint(operation, await _attributes.FingerprintRenameAsync(oldName, newName, cancellationToken));
        }

        return await RecordedAsync(operation, () => RunRenameAttributeAsync(oldName, newName, keep, cancellationToken), cancellationToken)
            is (true, var result)
            ? result
            : null;
    }

    /// <summary>
    /// 外のソフトの情報の欄を値ごと消し始める（spec「宣言を変えた時」の「値ごと消す」）。記録を書き、宣言に「消している途中」の印を付けるまでを待ち、
    /// 全部の付け先から値を消す本体は裏で走らせる（数千のファイルを回り得るので、API は 202 で先に答える）。
    /// **記録を書けなければ始めない**（<see cref="ExtensionFieldDeleteStart.NotRecorded"/>）。止まっても次の起動で続きを当てる。
    /// 欄が無ければ記録を書かずに断る（<see cref="ExtensionFieldDeleteStart.Problem"/>）
    /// </summary>
    public async Task<ExtensionFieldDeleteStart> StartDeleteExtensionFieldAsync(string ns, string key, CancellationToken cancellationToken)
    {
        var extensions = Extensions();

        // 無い欄で記録を書かない（書いてから断ると、知らせに出す必要の無い行が残り得る）。決めるのは下の錠の中
        if (ExtensionSchemas.MarkDeleting(extensions.LoadSchema(ns), key, string.Empty).Problem is { } missing)
        {
            return new ExtensionFieldDeleteStart(null, null, missing, NotRecorded: false);
        }

        var operation = New(PendingOperationKind.DeleteExtensionField) with { Namespace = ns, FieldKey = key };
        lock (_running)
        {
            _running.Add(operation.Id);
        }

        var handedOff = false;
        try
        {
            if (_journal is not null)
            {
                try
                {
                    await _journal.UpdateAsync(list => [.. list, operation], cancellationToken);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    AppLog.Error($"やりかけの記録を書く（{operation.Kind}）", exception);
                    return new ExtensionFieldDeleteStart(null, null, null, NotRecorded: true);
                }
            }

            // 印を付けた後は、宣言にも値の書き込みにもこの欄が通らない（宣言し直し・PUT・PATCH は 409 fieldBeingDeleted）
            ExtensionProblem? refused = null;
            await extensions.ChangeSchemaAsync(ns, schema =>
            {
                var (file, problem) = ExtensionSchemas.MarkDeleting(schema, key, operation.Id);
                refused = problem;
                return file;
            }, cancellationToken);

            if (refused is not null)
            {
                // 見た後に宣言から消えていた。何も消していないので、記録は終えて消す
                if (_journal is not null)
                {
                    await FinishAsync(operation, skipped: false, cancellationToken);
                }

                return new ExtensionFieldDeleteStart(null, null, refused, NotRecorded: false);
            }

            // 本体は頼んだ側の取り消しに付き合わせない（API は答えた後に要求の取り消しの印が立つ）。アプリを閉じて止まった分は、次の起動で続ける
            handedOff = true;
            var completion = Task.Run(() => RunDeleteExtensionFieldAsync(operation));
            return new ExtensionFieldDeleteStart(operation.Id, completion, null, NotRecorded: false);
        }
        finally
        {
            if (!handedOff)
            {
                lock (_running)
                {
                    _running.Remove(operation.Id);
                }
            }
        }
    }

    /// <summary>裏で欄の値を消し、終えたら記録を消す。止まったら記録を残して知らせる（次の起動で続ける）。消し終えたら真。</summary>
    private async Task<bool> RunDeleteExtensionFieldAsync(PendingOperation operation)
    {
        try
        {
            await Extensions().RemoveFieldAsync(Required(operation.Namespace), Required(operation.FieldKey), operation.Id);
            if (_journal is not null && !await FinishAsync(operation, skipped: false, CancellationToken.None))
            {
                await NotifyAsync(operation, NotRemovedDetail, CancellationToken.None);
            }

            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error($"ソフトの情報の欄を消す（{operation.Namespace}）", exception);
            await NotifyAsync(operation, FailedDetail, CancellationToken.None);
            return false;
        }
        finally
        {
            lock (_running)
            {
                _running.Remove(operation.Id);
            }
        }
    }

    private ExtensionRepository Extensions()
        => _extensions ?? throw new InvalidOperationException("ソフトの情報の保存先が組み立てのときに渡されていません（アプリの不具合）。");

    /// <summary>
    /// 前の起動で残った記録の続きを、始めた順に済ませる。済んだ記録は消し、前に出した「続けられなかった」知らせは解消済みにする。
    /// **続けられなかった記録は残し**（次の起動でまた試す）、知らせに出す。記録した時から対象が変わっていた物は当てず、知らせて記録を消す。
    /// BOOTHへは問い合わせない。
    /// </summary>
    /// <returns>扱った記録の数（済んだ物と、続けられなかった物）。</returns>
    public Task<int> ResumeAsync(CancellationToken cancellationToken = default) => ResumeAsync(null, cancellationToken);

    /// <inheritdoc cref="ResumeAsync(CancellationToken)"/>
    /// <param name="onlyId">この記録だけを続ける（通知の「今すぐ続ける」）。null なら全部。</param>
    public async Task<int> ResumeAsync(string? onlyId, CancellationToken cancellationToken = default)
    {
        if (_journal is null)
        {
            return 0;
        }

        List<PendingOperation> pending;
        try
        {
            pending = await _journal.LoadAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // 手で壊した記録は読めないまま置く（直し方はこちらで決めない）。読めない間は続きを当てない
            AppLog.Error("やりかけの記録を読む", exception);
            return 0;
        }

        // 通知の「今すぐ続ける」で、記録がもう無い（裏の続きで済んだ・手で消した）なら、続ける物が無いので知らせを片付ける。
        // 残すと押しても何も起きない行が残り続ける
        if (onlyId is not null && _notifications is not null
            && !pending.Any(entry => string.Equals(entry.Id, onlyId, StringComparison.Ordinal)))
        {
            await _notifications.ResolveAsync([NotificationPrefix + onlyId], cancellationToken);
            return 0;
        }

        var handled = 0;
        foreach (var operation in pending
                     .Where(entry => onlyId is null || string.Equals(entry.Id, onlyId, StringComparison.Ordinal))
                     .OrderBy(entry => entry.StartedAt))
        {
            // 当てる間は自分も印を付ける。起動時の続きと通知の「今すぐ続ける」が同じ記録を同時に当てると、
            // ID の付け替えや改名を2回当てる（2回目は指紋が合わず「内容が変わっていた」と知らせてしまう）
            lock (_running)
            {
                if (!_running.Add(operation.Id))
                {
                    continue;
                }
            }

            try
            {
                // 読んだ後に、もう片方の続きが当て終えていれば当て直さない（読んだ写しは古い）。
                // 終えた印だけ付いて消せなかった行は、次の起動の続きが消す
                var fresh = (await _journal.LoadAsync(cancellationToken))
                    .FirstOrDefault(entry => string.Equals(entry.Id, operation.Id, StringComparison.Ordinal));
                if (fresh is null || fresh.FinishedAt != operation.FinishedAt)
                {
                    continue;
                }

                handled++;
                // 終えた印のある行は、前の起動で済んだ（または当てずにやめた）のに消せなかった物。**当て直さずに消すだけ。**
                // 指紋だけでは「済んだ後に同じ物を作り直した」と見分けられず、作り直した参照・名前に当たっていた（L110）
                if (operation.FinishedAt is null && !await ResumeOneAsync(operation, cancellationToken))
                {
                    // 記録した時から変わっていた物には当てない。記録は消す——残すと、起動のたびに同じ物を見て止まるだけで、
                    // 使う人が今の様子のままもう一度操作しても、この行は消えない。消せなくても終えた印で次は当てない
                    AppLog.Warn("やりかけの操作の続き", $"{operation.Kind} は記録した時から対象が変わっていた。当てずに記録を消す");
                    await FinishAsync(operation, skipped: true, cancellationToken);
                    await NotifyAsync(operation, ChangedDetail, cancellationToken);
                    continue;
                }

                if (!await FinishAsync(operation, operation.Skipped, cancellationToken))
                {
                    // 済んだ扱いにしない（知らせを解消済みにしない）。残った行は終えた印で、次の起動では消すだけになる
                    await NotifyAsync(operation, operation.Skipped ? ChangedDetail : NotRemovedDetail, cancellationToken);
                    continue;
                }

                // 当てずにやめた物の知らせ（続きは行いませんでした）は、行を消せても残す——使う人が操作し直すかを決める
                if (_notifications is not null && !operation.Skipped)
                {
                    await _notifications.ResolveAsync([NotificationPrefix + operation.Id], cancellationToken);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                AppLog.Error($"やりかけの操作の続き（{operation.Kind}）", exception);
                await NotifyAsync(operation, FailedDetail, cancellationToken);
            }
            finally
            {
                lock (_running)
                {
                    _running.Remove(operation.Id);
                }
            }
        }

        return handled;
    }

    /// <summary>続きを1件当てる。記録した時から対象が変わっていて当てなかったら偽。</summary>
    private async Task<bool> ResumeOneAsync(PendingOperation operation, CancellationToken cancellationToken)
    {
        switch (operation.Kind)
        {
            case PendingOperationKind.ChangeItemId:
                var recorded = operation.SourceFingerprint is { } source
                    ? new ItemIdChangeFingerprints(source, operation.TargetFingerprint, operation.MergedFingerprint, operation.References)
                    : null;
                var outcome = await _items.ResumeItemIdChangeAsync(
                    Required(operation.FromId),
                    Required(operation.ToId),
                    (operation.SkippedPurchases ?? []).ToHashSet(),
                    recorded,
                    RecordFingerprintsFor(operation, cancellationToken),
                    cancellationToken);

                // 移す先へまだ何も書いていなかった物は、元のまま（押す前と同じ）なので記録を消すだけにする。
                // 自分で足した画像を写せなかった物・指紋を書き直せなかった物は、元も残っているので次の起動でまた試す
                if (outcome is ItemIdChangeOutcome.ImagesNotMoved or ItemIdChangeOutcome.TargetUnavailable or ItemIdChangeOutcome.NotRecorded)
                {
                    throw new IOException($"IDの変更の続きを済ませられませんでした（{outcome}）。");
                }

                if (outcome == ItemIdChangeOutcome.NotStarted)
                {
                    AppLog.Warn("やりかけの操作の続き", $"IDの変更 {operation.FromId} → {operation.ToId} は書き始める前に止まっていた。元のまま記録を消す");
                }

                return outcome != ItemIdChangeOutcome.ChangedSinceStarted;

            case PendingOperationKind.RenameUserTag:
                var top = Required(operation.Top);
                var tagName = Required(operation.NewName);
                if (!OperationFingerprint.AllowsResume(
                    RecordedRename(operation),
                    await UserTags().FingerprintRenameAsync(top, operation.Sub, tagName, cancellationToken)))
                {
                    return false;
                }

                await RunRenameUserTagAsync(top, operation.Sub, tagName, cancellationToken);
                return true;

            case PendingOperationKind.RenameAttribute:
                var oldName = Required(operation.OldName);
                var attributeName = Required(operation.NewName);
                if (!OperationFingerprint.AllowsResume(
                    RecordedRename(operation),
                    await Attributes().FingerprintRenameAsync(oldName, attributeName, cancellationToken)))
                {
                    return false;
                }

                await RunRenameAttributeAsync(oldName, attributeName, operation.Keep ?? AttributeMergeValue.KeepTarget, cancellationToken);
                return true;

            case PendingOperationKind.DeleteExtensionField:
                // 印がこの記録の物でなければ（済んだ後に印を外した・後から消し直した）何もしない。済んだ後に宣言し直して書いた値を消さないため
                if (await Extensions().RemoveFieldAsync(Required(operation.Namespace), Required(operation.FieldKey), operation.Id, cancellationToken) is null)
                {
                    AppLog.Warn("やりかけの操作の続き", $"欄の削除（{operation.Namespace}）は印が無いので、済んでいるか始める前に止まっていた。記録を消す");
                }

                return true;

            case PendingOperationKind.LinkLocalShop:
                // どの段も2回当てても同じ（商品は錠の中でまだ元の鍵の物だけ・星とメモと値は元に残った物だけを移す）。
                // 移さなかった物の窓は押した時の画面にしか出せないので、続きではログに残すだけ
                var linked = await ShopLinker().RunAsync(
                    Required(operation.ShopFrom), Required(operation.ShopTo), Required(operation.ShopUrl), operation.ShopItems ?? [], cancellationToken);
                if (linked.MemoKept || linked.KeptNamespaces.Count > 0)
                {
                    AppLog.Warn("やりかけの操作の続き", $"ショップの紐付けで、移す先に既にあった物を元の鍵に残した（メモ {linked.MemoKept}・名前空間 {linked.KeptNamespaces.Count}）");
                }

                return true;

            default:
                throw new InvalidDataException($"やりかけの記録の種類が読めません（{operation.Kind}）。");
        }
    }

    private static RenameFingerprint RecordedRename(PendingOperation operation)
        => new(Required(operation.MasterFingerprint), MasterHasOldName: false, operation.Holders ?? throw new InvalidDataException("やりかけの記録に要る欄がありません。"));

    private static PendingOperation WithFingerprint(PendingOperation operation, RenameFingerprint fingerprint)
        => operation with { MasterFingerprint = fingerprint.Master, Holders = fingerprint.Holders };

    private IUserTagService UserTags()
        => _userTags ?? throw new InvalidOperationException("ユーザータグの編集が組み立てのときに渡されていません（アプリの不具合）。");

    private IAttributeService Attributes()
        => _attributes ?? throw new InvalidOperationException("属性の編集が組み立てのときに渡されていません（アプリの不具合）。");

    private static string Required(string? value)
        => value ?? throw new InvalidDataException("やりかけの記録に要る欄がありません。");

    private async Task<UserTagEditResult> RunRenameUserTagAsync(
        string top,
        string? sub,
        string newName,
        CancellationToken cancellationToken)
    {
        if (_userTags is null)
        {
            throw new InvalidOperationException("ユーザータグの編集が組み立てのときに渡されていません（アプリの不具合）。");
        }

        var renamed = sub is null
            ? await _userTags.RenameTopAsync(top, newName, cancellationToken)
            : await _userTags.RenameSubAsync(top, sub, newName, cancellationToken);

        // 保存した検索の条件の名前も付いていかせる。統合のときは、残る側の綴り（一覧にある名前）へ寄せる
        var target = newName.Trim();
        if (target.Length > 0)
        {
            var tops = renamed.Master.Tops;
            var topSpelling = sub is null
                ? tops.FirstOrDefault(entry => Same(entry.Name, target))?.Name ?? target
                : target;
            var subSpelling = sub is null
                ? target
                : tops.FirstOrDefault(entry => Same(entry.Name, top))
                    ?.Subs.FirstOrDefault(entry => Same(entry.Name, target))?.Name ?? target;
            await FollowInSavedSearchesAsync(
                entries => sub is null
                    ? SavedSearches.RenameUserTagTop(entries, top, topSpelling)
                    : SavedSearches.RenameUserTagSub(entries, top, sub, subSpelling),
                cancellationToken);
        }

        return renamed;
    }

    private async Task<AttributeEditResult> RunRenameAttributeAsync(
        string oldName,
        string newName,
        AttributeMergeValue keep,
        CancellationToken cancellationToken)
    {
        if (_attributes is null)
        {
            throw new InvalidOperationException("属性の編集が組み立てのときに渡されていません（アプリの不具合）。");
        }

        var renamed = await _attributes.RenameAsync(oldName, newName, keep, cancellationToken);

        // 設定で選んだ属性の名前も付いていかせる（設定の書き込みの錠の中で今の値に当てる）。
        // 統合のときは、残る側の綴り（一覧にある名前）へ寄せる
        var trimmed = newName.Trim();
        if (_settings is not null && trimmed.Length > 0)
        {
            var kept = renamed.Master.Attributes
                .Select(definition => definition.Name)
                .FirstOrDefault(name => Same(name, trimmed)) ?? trimmed;
            await _settings.UpdateAsync(current => current.WithCardAttributeRenamed(oldName, kept), cancellationToken);
            await FollowInSavedSearchesAsync(entries => SavedSearches.RenameAttribute(entries, oldName, kept), cancellationToken);
        }

        return renamed;
    }

    /// <summary>保存した検索の条件の名前も同じ名前へ寄せる（錠の中で今の並びに当てる）。設定の保存先が無い組み立てでは何もしない。</summary>
    private async Task FollowInSavedSearchesAsync(
        Func<IReadOnlyList<SearchHistoryEntry>, IReadOnlyList<SearchHistoryEntry>> rewrite,
        CancellationToken cancellationToken)
    {
        if (_settings is null)
        {
            return;
        }

        await _settings.ChangeSavedSearchesAsync(list => new SavedSearchList { Entries = rewrite(list.Entries) }, cancellationToken);
    }

    private static PendingOperation New(PendingOperationKind kind) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Kind = kind,
        StartedAt = DateTimeOffset.Now,
    };

    /// <summary>
    /// 記録を書いてから走らせ、終わったら記録を消す。**書けなければ走らせない**（偽を返す）。
    /// 走らせた中で例外が出たら記録は残す（次の起動で続ける）。
    /// </summary>
    private async Task<(bool Started, T Result)> RecordedAsync<T>(
        PendingOperation operation,
        Func<Task<T>> run,
        CancellationToken cancellationToken)
    {
        if (_journal is null)
        {
            return (true, await run());
        }

        lock (_running)
        {
            _running.Add(operation.Id);
        }

        try
        {
            try
            {
                await _journal.UpdateAsync(list => [.. list, operation], cancellationToken);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                AppLog.Error($"やりかけの記録を書く（{operation.Kind}）", exception);
                return (false, default!);
            }

            var result = await run();
            if (!await FinishAsync(operation, skipped: false, cancellationToken))
            {
                // 操作は済んでいるので結果はそのまま返す。記録が残ったことは知らせる（済んだ扱いにしない）
                await NotifyAsync(operation, NotRemovedDetail, cancellationToken);
            }

            return (true, result);
        }
        finally
        {
            lock (_running)
            {
                _running.Remove(operation.Id);
            }
        }
    }

    /// <summary>
    /// 終えた記録に終えた印（<see cref="PendingOperation.FinishedAt"/>）を書いてから、行を消す。**消せなければ偽**を返し、呼んだ所が知らせる。
    ///
    /// 印を先に書くのは、消せずに残った行を次の起動で当て直さないため。指紋は「記録した時と同じ物か」しか見られず、
    /// 済んだ後に同じ ID で登録し直した物・同じ名前と付け方で作り直したタグや属性は、記録した時と同じに見えて当たっていた
    /// （外部の点検 2026-10-06・L110）。
    /// **印も書けなかったとき**（保存先に書けない）は、消すのも同じファイルなので多くは残る。残った行は印の無いまま、
    /// 次の起動で指紋と始めた時に記録した参照で見分けて続きを当てる——済んだ物は2回当てても変わらず、
    /// 印を書けない間に作り直された物だけが見分けの届かない所として残る。保存先に書けない間は使う人の操作も書けないので、そこまでは追わない。
    /// </summary>
    private async Task<bool> FinishAsync(PendingOperation operation, bool skipped, CancellationToken cancellationToken)
    {
        if (operation.FinishedAt is null)
        {
            try
            {
                var finishedAt = DateTimeOffset.Now;
                await _journal!.TryUpdateAsync(
                    list => list.Any(entry => entry.Id == operation.Id && entry.FinishedAt is null)
                        ? [.. list.Select(entry => entry.Id == operation.Id ? entry with { FinishedAt = finishedAt, Skipped = skipped } : entry)]
                        : null,
                    cancellationToken);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                // 消すのはこの後でもう一度試す。消せれば印は要らない
                AppLog.Error($"やりかけの記録に終えた印を書く（{operation.Kind}）", exception);
            }
        }

        return await RemoveAsync(operation, cancellationToken);
    }

    /// <summary>
    /// 終えた記録を消す。**消せなければ偽**を返す。
    /// 前は消せなくても済んだ扱いにしていた。記録には ID と名前しか無かったので、後で同じ ID の商品を登録し直す・
    /// 同じ名前のタグや属性を作ると、次の起動で古い操作がそれに当たっていた（外部の点検 2026-10-06・L108）。
    /// 今は終えた印で当て直さないが、残ったことは使う人に見えるようにする。
    /// </summary>
    private async Task<bool> RemoveAsync(PendingOperation operation, CancellationToken cancellationToken)
    {
        try
        {
            await _journal!.TryUpdateAsync(
                list => list.Any(entry => entry.Id == operation.Id)
                    ? [.. list.Where(entry => entry.Id != operation.Id)]
                    : null,
                cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            AppLog.Error($"済んだやりかけの記録を消す（{operation.Kind}）", exception);
            return false;
        }
    }

    /// <summary>続きを当てられなかった（次の起動でまた試す）。</summary>
    public const string FailedDetail = "途中で止まっていた操作を続けられませんでした。次に起動したときに、もう一度続けます。";

    /// <summary>記録した時から対象が変わっていたので当てなかった（記録は消した）。</summary>
    public const string ChangedDetail = "止まった後に内容が変わっていたので、続きは行いませんでした。必要なら、もう一度操作してください。";

    /// <summary>操作は済んだが、記録を消せなかった（次の起動でまた見分ける）。</summary>
    internal const string NotRemovedDetail = "操作は済みましたが、保存先に書き込めませんでした。次に起動したときに、もう一度確かめます。";

    private async Task NotifyAsync(PendingOperation operation, string detail, CancellationToken cancellationToken)
    {
        if (_notifications is null)
        {
            return;
        }

        try
        {
            await _notifications.AddAsync(
                new NotificationRecord
                {
                    Id = NotificationPrefix + operation.Id,
                    Kind = NotificationKind.UnfinishedOperation,
                    ItemId = operation.Kind == PendingOperationKind.ChangeItemId ? operation.FromId : null,
                    Title = TitleOf(operation),
                    Detail = detail,
                    CreatedAt = DateTimeOffset.Now,
                    IsStrong = true,

                    // 当てずにやめた物は記録を消すので、もう一度操作する窓に入れる値を知らせに残す（open 145）
                    Retry = detail == ChangedDetail ? OperationRetry.From(operation) : null,
                },
                cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            AppLog.Error("やりかけの操作の続きの失敗を知らせる", exception);
        }
    }

    /// <summary>知らせの見出し。どの操作かを言う。</summary>
    public static string TitleOf(PendingOperation operation) => operation.Kind switch
    {
        PendingOperationKind.ChangeItemId => $"商品IDの変更（{operation.FromId} → {operation.ToId}）",
        PendingOperationKind.RenameUserTag => operation.Sub is null
            ? $"タグ「{operation.Top}」の名前の変更（→「{operation.NewName}」）"
            : $"タグ「{operation.Top}／{operation.Sub}」の名前の変更（→「{operation.NewName}」）",
        PendingOperationKind.RenameAttribute => $"属性「{operation.OldName}」の名前の変更（→「{operation.NewName}」）",
        PendingOperationKind.DeleteExtensionField => $"ほかのソフトの情報の欄「{operation.FieldKey}」の削除（{operation.Namespace}）",
        PendingOperationKind.LinkLocalShop => $"BOOTHのショップ {operation.ShopTo} への紐付け",
        _ => "途中で止まった操作",
    };

    private static bool Same(string left, string right)
        => string.Equals(left, right, StringComparison.CurrentCultureIgnoreCase);
}

/// <summary>
/// 欄を値ごと消し始めた結果。始めたら <see cref="OperationId"/> と、裏の本体が終わる <see cref="Completion"/>（消し終えたら真。止まったら偽で、記録は残る）。
/// 断ったら <see cref="Problem"/>、記録を書けなかったら <see cref="NotRecorded"/>
/// </summary>
public sealed record ExtensionFieldDeleteStart(string? OperationId, Task<bool>? Completion, ExtensionProblem? Problem, bool NotRecorded);

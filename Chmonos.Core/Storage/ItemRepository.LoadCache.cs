namespace Chmonos.Core.Storage;

/// <summary>
/// 商品の全件読み込みの控え（<see cref="ItemLoadCache"/>）を、メモリの写し（<see cref="_cache"/>）と結ぶ所。
/// 読み戻すのは最初の全件の読みの頭で1回だけ。書き直すのは、写しが変わってから間を置いてまとめて。
/// </summary>
public sealed partial class ItemRepository
{
    /// <summary>
    /// 写しが変わってから控えを書き直すまでの間。拡張の控え（<see cref="ExtensionRepository.SearchCacheRewriteDelay"/>）と同じ 30秒。
    /// 取り込みや起動の後の作業は数百件を続けて書くので、1件ごとに数十MB の控えを書き直さず、落ち着いてから1回で書く。
    /// アプリを閉じる時は書き直さない（閉じるのを待たせない）：控えは照らして使うので、書けなかった分は次の起動で開き直すだけ
    /// </summary>
    internal static readonly TimeSpan LoadCacheRewriteDelay = TimeSpan.FromSeconds(30);

    private readonly object _loadCacheSync = new();
    private readonly SemaphoreSlim _loadCacheWrite = new(1, 1);
    private Task? _loadCacheSeed;
    private bool _loadCacheDirty;
    private bool _loadCacheScheduled;

    /// <summary>
    /// このプロセスで全件の読みが1回終わったか。**終わるまでは控えを書き直さない**：
    /// 起動の直後に数件を書いただけの写しを書くと、2万件の控えを数件の控えで潰し、次の起動がまた全部を開く
    /// </summary>
    private bool _fullReadDone;

    /// <summary>試験だけが差し替える：書き直すまで待つ所（実時間で待たずに、試験が書き直す時を決める）。</summary>
    internal Func<Task> LoadCacheDelay { get; set; } = () => Task.Delay(LoadCacheRewriteDelay);

    /// <summary>試験だけが差し替える：今の時刻（書き直しで、日時の新しすぎる項目を外す境。<see cref="ItemLoadCache.FreshGuard"/>）。</summary>
    internal Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    /// <summary>
    /// 控えを写しへ入れる（このインスタンスで1回だけ。最初の全件の読みの頭で待つ）。
    /// **入れるのは写しに無い物だけ**（<c>TryAdd</c>）：先に書いた・読んだ物は控えより新しい。
    /// 入れた物は今までの写しと同じく、全件の読みが大きさと日時で照らしてから使う（合わなければ開き直して差し替える）。
    /// 1件を読む道（<see cref="LoadAsync"/>）は待たない（控えが無くても読めるので、起動の初めの1件を待たせない）
    /// </summary>
    private Task SeedFromLoadCacheAsync()
    {
        lock (_loadCacheSync)
        {
            return _loadCacheSeed ??= Task.Run(async () =>
            {
                try
                {
                    var entries = await ItemLoadCache.TryReadAsync(_paths.ItemLoadCacheFile, CancellationToken.None);
                    foreach (var entry in entries ?? [])
                    {
                        if (StoreIds.IsItemId(entry.Id))
                        {
                            _cache.TryAdd(entry.Id, new CachedItem(entry.Length, entry.LastWriteUtc, entry.Item));
                        }
                    }
                }
                catch (Exception exception)
                {
                    // 控えは算出物。思わぬ失敗でも全件の読み込みは止めず、全部のファイルを開く
                    Diagnostics.AppLog.Warn("商品の控えを読む", $"控えを使わずに読みます：{exception.Message}");
                }
            });
        }
    }

    /// <summary>写しが変わった（読んだ・書いた・消えた）。全件の読みが済んでいれば、間を置いて控えを書き直す。</summary>
    private void MarkLoadCacheStale()
    {
        lock (_loadCacheSync)
        {
            _loadCacheDirty = true;
        }

        ScheduleLoadCacheRewrite();
    }

    /// <summary>全件の読みが最後まで済んだ（写しが items/ の全部を持った）。それまでの変化があれば書き直しを始める。</summary>
    private void FinishFullRead()
    {
        lock (_loadCacheSync)
        {
            _fullReadDone = true;
        }

        ScheduleLoadCacheRewrite();
    }

    private void ScheduleLoadCacheRewrite()
    {
        lock (_loadCacheSync)
        {
            if (!_loadCacheDirty || !_fullReadDone || _loadCacheScheduled)
            {
                return;
            }

            _loadCacheScheduled = true;
        }

        // 待ちはここで始める（裏のスレッドが動くのを待たずに、最初の変化の時から数える）
        var delay = LoadCacheDelay();
        _ = Task.Run(async () =>
        {
            await delay;
            await RewriteLoadCacheAsync();
        });
    }

    /// <summary>
    /// 今の写しから控えを書き直す（間を置いた後に呼ぶ。試験も）。失敗はログに残すだけ（次の起動で全部読んで作り直す）。
    /// 更新日時が今から <see cref="ItemLoadCache.FreshGuard"/> の内の物は入れない（次の起動で開く。理由は FreshGuard の注）
    /// </summary>
    internal async Task RewriteLoadCacheAsync()
    {
        await _loadCacheWrite.WaitAsync();
        try
        {
            // 写しを撮る前に印を下ろす：撮った後の変化は、もう一度書き直しを始める
            lock (_loadCacheSync)
            {
                _loadCacheDirty = false;
                _loadCacheScheduled = false;
            }

            var limit = UtcNow() - ItemLoadCache.FreshGuard;
            var entries = _cache
                .Where(pair => pair.Value.LastWriteUtc <= limit)
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new ItemLoadCache.Entry(pair.Key, pair.Value.Length, pair.Value.LastWriteUtc, pair.Value.Item))
                .ToList();
            await ItemLoadCache.WriteAsync(_paths, entries);
        }
        catch (Exception exception)
        {
            Diagnostics.AppLog.Warn("商品の控えを書き直す", exception.Message);
        }
        finally
        {
            _loadCacheWrite.Release();
        }
    }
}

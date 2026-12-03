using Chmonos.Core.Models;

namespace Chmonos.Core.Storage;

/// <summary>メモリに持つ欄（<see cref="ExtensionSearchIndex"/>）の読み込みと、書き込みに合わせて直す口。</summary>
public sealed partial class ExtensionRepository
{
    private Task? _searchIndexLoad;

    /// <summary>メモリに持つ欄。読み込みは <see cref="StartSearchIndexLoad"/> か <see cref="LoadSearchIndexAsync"/> で始める。</summary>
    public ExtensionSearchIndex SearchIndex { get; } = new();

    /// <summary>
    /// 起動の読み込みを裏で始める（何回呼んでも1回だけ。起動を止めない：spec local-api-extensions.md「上限」の
    /// 「起動で値を読む所は裏で読む形にする」）。読み終えるまで、拡張の条件はどの商品にも当たらない
    /// </summary>
    public void StartSearchIndexLoad() => _ = LoadSearchIndexAsync();

    /// <summary>起動の読み込みを始め、読み終えるのを待つ（アプリと別に動く API・試験。待っても誰も止めない所だけ）。</summary>
    public Task LoadSearchIndexAsync(CancellationToken cancellationToken = default)
    {
        // 覚えるのは取り消しの無い読み込みそのもの（最初の呼び手が待つのをやめても、読み込みは続け、後の呼び手は待てる）
        Task load;
        lock (SearchIndex)
        {
            load = _searchIndexLoad ??= Task.Run(LoadAllAsync, CancellationToken.None);
        }

        return load.WaitAsync(cancellationToken);
    }

    private async Task LoadAllAsync()
    {
        try
        {
            await LoadAllCoreAsync();
        }
        catch (Exception exception)
        {
            // 起動の読み込みは誰も待たない（StartSearchIndexLoad が捨てる）ので、ここで残さないと、拡張の条件が黙って当たらないままになる。
            // 待つ呼び手（API・試験）には今までどおり投げる
            Diagnostics.AppLog.Error("ソフトの情報を検索用に読む", exception);
            SearchIndex.MarkFailed();
            throw;
        }
    }

    private async Task LoadAllCoreAsync()
    {
        var pending = new List<(string Namespace, IReadOnlyList<(string Key, long Generation)> Fields)>();
        await _gate.WaitAsync();
        try
        {
            // 宣言は錠の中で読んで入れる：ここより後の宣言の変更は、書いた所（ChangeSchemaAsync）が直して読み込む
            SearchIndex.MarkStarted();
            foreach (var (ns, schema) in LoadAllSchemas())
            {
                if (SearchIndex.ApplySchema(ns, schema) is { Count: > 0 } added)
                {
                    pending.Add((ns, added));
                }
            }
        }
        finally
        {
            _gate.Release();
        }

        SearchIndex.MarkSchemasRead();
        foreach (var (ns, fields) in pending)
        {
            await LoadNamespaceAsync(ns, fields);
        }
    }

    /// <summary>
    /// 起動の読み込みの名前空間1つ。控え（<see cref="ExtensionSearchCache"/>）を読み、items フォルダを列挙して、
    /// 大きさと更新日時が控えと同じ物は控えの値を入れ、違う物・控えに無い物だけファイルを開く（<see cref="FillAsync"/> と同じく付け先ごとに錠を取る）。
    /// 控えが無い・壊れている・版や欄が違う時は、全部を開く（今までの読み方と同じ）。控えが原因で読み込みを失敗させない。
    /// 読み終えて控えと食い違いがあれば、読んだ物から控えを作り直す（開いた物は今読んだ値を使うので、もう一度は開かない）
    /// </summary>
    private async Task LoadNamespaceAsync(string ns, IReadOnlyList<(string Key, long Generation)> fields)
    {
        var path = ExtensionSearchCache.PathOf(paths, ns);
        var cacheFields = ExtensionSearchCache.FieldsOf(SearchIndex.Current.Namespaces.GetValueOrDefault(ns)?.Values ?? []);
        Dictionary<string, ExtensionSearchCache.Entry>? fresh = null;
        var rewrite = false;
        try
        {
            // 控えのファイルは錠の外で読む（冷えた起動で約0.2秒。その間の書き込みを待たせない）
            var cache = ExtensionSearchCache.TryRead(path, cacheFields);
            if (AfterSearchCacheRead is { } afterRead)
            {
                await afterRead(ns);
            }

            var reopen = new List<(ExtensionTarget Target, ExtensionSearchCache.Stamp Stamp)>();
            await _gate.WaitAsync();
            try
            {
                // 列挙と控えの値を入れるのは同じ錠の中で行う。錠の外で列挙すると、列挙の後・入れる前に書かれた新しい値を控えの古い値で上書きする。
                // 錠の中ならアプリの書き込みは入れ終えるまで待つので、列挙で見た日時のファイルの中身は控えと同じ（外のプログラムの書き込みは、次の起動の照らしで気付く）
                var stamps = ExtensionSearchCache.Enumerate(Path.Combine(NamespaceDir(ns), ExtensionTarget.Items));
                if (cache is not null && !HoldsSameFields(ns, fields, cacheFields))
                {
                    // 控えを読んだ後に宣言が変わった：変わった欄は宣言を書いた所の読み込みが読む。ここは全部開く（まれなので簡単な側）
                    cache = null;
                }

                fresh = new Dictionary<string, ExtensionSearchCache.Entry>(stamps.Count, StringComparer.Ordinal);
                var cached = new List<(string, IReadOnlyDictionary<string, System.Text.Json.JsonElement>)>(stamps.Count);
                foreach (var (id, stamp) in stamps.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    // 比べるのは「等しいか」で「新しいか」ではない（写しから戻した古い中身は、日時も古い）
                    if (cache is not null && cache.TryGetValue(id, out var entry) && entry.Stamp == stamp)
                    {
                        cached.Add((id, entry.Values));
                        fresh[id] = entry;
                    }
                    else
                    {
                        reopen.Add((ExtensionTarget.Item(id)!, stamp));
                    }
                }

                rewrite = cache is null || reopen.Count > 0 || cache.Count != cached.Count;
                SearchIndex.ApplyCached(ns, fields, cached);
            }
            finally
            {
                _gate.Release();
            }

            foreach (var (target, stamp) in reopen)
            {
                // 控えには、開く前の列挙の日時と組にする。開いた後の日時を使うと、間に書かれた新しい日時と古い中身を組にしてしまう
                // （前の日時と新しい中身の組なら、次の起動で日時が違って開き直すだけで済む）
                if (await ReadIntoIndexAsync(ns, target) is { } file)
                {
                    fresh[target.Key] = new ExtensionSearchCache.Entry(stamp, ExtensionSearchCache.Pick(file, cacheFields));
                }
            }

            await MarkFilledAsync(ns, fields);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            await MarkFillFailedAsync(ns, fields, exception);
            return;
        }

        if (rewrite)
        {
            await WriteSearchCacheAsync(ns, cacheFields, fresh!);
        }
    }

    /// <summary>錠の中で：索引のこの名前空間の欄が、読み込みを始めた時の世代のままで、控えの欄と同じか。</summary>
    private bool HoldsSameFields(string ns, IReadOnlyList<(string Key, long Generation)> fields, IReadOnlyList<ExtensionSearchCache.CacheField> cacheFields)
    {
        if (SearchIndex.Current.Namespaces.GetValueOrDefault(ns) is not { } current || current.Count != fields.Count)
        {
            return false;
        }

        return fields.All(field => current.TryGetValue(field.Key, out var entry) && entry.Generation == field.Generation)
            && ExtensionSearchCache.FieldsOf(current.Values).SequenceEqual(cacheFields);
    }

    /// <summary>
    /// 名前空間の商品の値を読み、新しく持つ欄を埋める。**付け先ごとに錠を取って読む**（<see cref="RemoveFieldAsync"/> と同じ刻み）：
    /// 錠の外で読むと、読んだ後・入れる前に書かれた新しい値を、古い値で上書きする。全部を1回の錠で抱えると、その間の書き込みが待たされる。
    /// 1つの付け先を読む時は、その時に持つ欄を全部入れ直す（書いた所が入れた値と同じ物になるので、何回読んでも同じ）
    /// </summary>
    private async Task FillAsync(string ns, IReadOnlyList<(string Key, long Generation)> fields)
    {
        try
        {
            foreach (var target in ValueTargetsOf(ns, ExtensionTarget.Items, ExtensionTarget.Item))
            {
                await ReadIntoIndexAsync(ns, target);
            }

            await MarkFilledAsync(ns, fields);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            await MarkFillFailedAsync(ns, fields, exception);
        }
    }

    /// <summary>付け先1つを錠の中で読んで索引に入れる。読んだ値を返す（無い・読めない時は null）。</summary>
    private async Task<ExtensionValueFile?> ReadIntoIndexAsync(string ns, ExtensionTarget target)
    {
        await _gate.WaitAsync();
        try
        {
            var file = ReadValuesOrNull(ns, target);
            if (AfterSearchIndexRead is { } hook)
            {
                await hook(target);
            }

            SearchIndex.ApplyValues(ns, target.Key, file);
            return file;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task MarkFilledAsync(string ns, IReadOnlyList<(string Key, long Generation)> fields)
    {
        await _gate.WaitAsync();
        try
        {
            SearchIndex.MarkLoaded(ns, fields);
        }
        finally
        {
            _gate.Release();
        }

        // 錠を放してから知らせる（受け手が数え直しで置き場を読んでも待ち合わない）
        SearchIndex.RaiseLoaded();
    }

    private async Task MarkFillFailedAsync(string ns, IReadOnlyList<(string Key, long Generation)> fields, Exception exception)
    {
        // 読めない名前空間で、ほかのソフトの欄の読み込みまで止めない（この欄は読み終えないままで、条件は当たらない）。
        // 印を付けて知らせないと、画面はこの欄を「読み込んでいます」と言い続ける
        Diagnostics.AppLog.Error($"ソフトの情報を検索用に読む（{ns}）", exception);
        await _gate.WaitAsync();
        try
        {
            SearchIndex.MarkFieldsFailed(ns, fields);
        }
        finally
        {
            _gate.Release();
        }

        SearchIndex.RaiseLoaded();
    }

    /// <summary>試験だけが使う：読み込みが付け先1つを読んだ後・入れる前に（錠の中で）呼ぶ（その間に書き込みを重ねるため）。</summary>
    internal Func<ExtensionTarget, Task>? AfterSearchIndexRead { get; set; }

    /// <summary>試験だけが使う：起動の読み込みが控えのファイルを読んだ後・錠を取る前に呼ぶ（その間に書き込みを重ねるため）。</summary>
    internal Func<string, Task>? AfterSearchCacheRead { get; set; }

    // ---- 控えの書き直し ----

    /// <summary>
    /// 書き込みの後、控えを書き直すまでの間。書くたびには書き直さない（2万件で約1.4MB を読み・列挙し・書くので、
    /// まとめて書く口の 200件ずつが続くと、1件ごとに書き直す訳にいかない）。最初の書き込みから数えて1回だけ待ち、間の書き込みは1回の書き直しにまとめる。
    /// 30秒にしたのは、書き直し1回（温まって約0.2〜0.4秒）が続く書き込みの間でも時間の約1%に収まり、
    /// 書き直す前に落ちても、次の起動で開き直すのは最後の30秒に書いた分だけ（冷えて1件約3ms）で済むため
    /// </summary>
    internal static readonly TimeSpan SearchCacheRewriteDelay = TimeSpan.FromSeconds(30);

    private readonly object _cacheSync = new();
    private readonly Dictionary<string, HashSet<string>> _staleCaches = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _cacheWrite = new(1, 1);
    private bool _cacheRewriteScheduled;

    /// <summary>試験だけが差し替える：書き直すまで待つ所（実時間で待たずに、試験が書き直す時を決める）。</summary>
    internal Func<Task> SearchCacheDelay { get; set; } = () => Task.Delay(SearchCacheRewriteDelay);

    /// <summary>
    /// 名前空間の控えが古くなった（錠の中で、書いた直後に呼ぶ）。間を置いて書き直す。<paramref name="itemId"/> はこのアプリが書いた商品で、
    /// 書き直しでは姿を照らさずに必ず開く（大きさが同じ値を、控えの日時と同じ目の中で書き直すと、姿では気付けない。日時の目が粗い置き場で起き得る）。
    /// アプリを閉じる時は書き直さない（閉じるのを待たせない）：控えは照らして使うので、書き直せなかった分は次の起動で開き直して作り直す
    /// </summary>
    private void MarkSearchCacheStale(string ns, string? itemId = null)
    {
        if (!SearchIndex.Started)
        {
            // 起動の読み込みの前：読み込みが控えを照らして作り直す
            return;
        }

        lock (_cacheSync)
        {
            if (!_staleCaches.TryGetValue(ns, out var written))
            {
                _staleCaches[ns] = written = new HashSet<string>(StringComparer.Ordinal);
            }

            if (itemId is not null)
            {
                written.Add(itemId);
            }

            if (_cacheRewriteScheduled)
            {
                return;
            }

            _cacheRewriteScheduled = true;
        }

        // 待ちはここで始める（裏のスレッドが動くのを待たずに、最初の書き込みの時から数える）
        var delay = SearchCacheDelay();
        _ = Task.Run(async () =>
        {
            await delay;
            await RewriteStaleSearchCachesAsync();
        });
    }

    /// <summary>古くなった控えを今書き直す（間を置いた後に呼ぶ。試験も）。失敗はログに残すだけ（次の起動で作り直す）。</summary>
    internal async Task RewriteStaleSearchCachesAsync()
    {
        var loaded = true;
        try
        {
            // 起動の読み込みが済むまで書き直さない。済む前に書き直すと、控えの無い名前空間で、値のファイルを全部、読み込みと別にもう一度読む
            if (_searchIndexLoad is { } load)
            {
                await load;
            }
        }
        catch (Exception)
        {
            // 読み込みの失敗は読み込みがログに残している。この起動では控えを書かない（次の起動で全部読んで作り直す）
            loaded = false;
        }

        (string Namespace, HashSet<string> Written)[] stale;
        lock (_cacheSync)
        {
            stale = [.. _staleCaches.Select(pair => (pair.Key, pair.Value))];
            _staleCaches.Clear();
            _cacheRewriteScheduled = false;
        }

        if (!loaded)
        {
            return;
        }

        foreach (var (ns, written) in stale.OrderBy(entry => entry.Namespace, StringComparer.Ordinal))
        {
            try
            {
                await RewriteSearchCacheAsync(ns, written);
            }
            catch (Exception exception)
            {
                Diagnostics.AppLog.Warn("ソフトの情報の控えを書き直す", $"{ns}：{exception.Message}");
            }
        }
    }

    /// <summary>
    /// 名前空間1つの控えを、今のファイルから作り直す（錠は取らない：値の書き込みを待たせない）。
    /// 前の控えと大きさ・日時が同じ物は前の値を使い、違う物だけ開く。先に列挙し、その日時を開いた中身と組にする
    /// （間に書かれても「古い日時と新しい中身」になり、次の起動で日時が違って開き直すだけ。逆の組は作らない）。
    /// 宣言の欄が変わった時は前の控えを使えないので全部開く（宣言の変更はまれ）。<paramref name="written"/>（このアプリが書いた商品）は姿が同じでも開く
    /// </summary>
    private async Task RewriteSearchCacheAsync(string ns, IReadOnlySet<string> written)
    {
        await _cacheWrite.WaitAsync();
        try
        {
            if (!Directory.Exists(paths.Root))
            {
                return;
            }

            var fields = ExtensionSearchCache.FieldsOf(LoadSchema(ns));
            if (fields.Count == 0)
            {
                await ExtensionSearchCache.DeleteAsync(paths, ns);
                return;
            }

            var old = ExtensionSearchCache.TryRead(ExtensionSearchCache.PathOf(paths, ns), fields);
            var stamps = ExtensionSearchCache.Enumerate(Path.Combine(NamespaceDir(ns), ExtensionTarget.Items));
            var fresh = new Dictionary<string, ExtensionSearchCache.Entry>(stamps.Count, StringComparer.Ordinal);
            foreach (var (id, stamp) in stamps)
            {
                if (!written.Contains(id) && old is not null && old.TryGetValue(id, out var entry) && entry.Stamp == stamp)
                {
                    fresh[id] = entry;
                }
                else if (TryLoadValues(ns, ExtensionTarget.Item(id)!) is { } file)
                {
                    fresh[id] = new ExtensionSearchCache.Entry(stamp, ExtensionSearchCache.Pick(file, fields));
                }
            }

            await ExtensionSearchCache.WriteAsync(paths, ns, fields, fresh);
        }
        finally
        {
            _cacheWrite.Release();
        }
    }

    /// <summary>起動の読み込みの後に控えを書く。失敗しても読み込みは成功のまま（控えは次の起動で作り直す）。</summary>
    private async Task WriteSearchCacheAsync(string ns, IReadOnlyList<ExtensionSearchCache.CacheField> fields, Dictionary<string, ExtensionSearchCache.Entry> entries)
    {
        await _cacheWrite.WaitAsync();
        try
        {
            await ExtensionSearchCache.WriteAsync(paths, ns, fields, entries);
        }
        catch (Exception exception)
        {
            Diagnostics.AppLog.Warn("ソフトの情報の控えを書く", $"{ns}：{exception.Message}");
        }
        finally
        {
            _cacheWrite.Release();
        }
    }

    /// <summary>控えを作り直す時の読み（読めない・壊れたファイルは控えに入れない：次の起動で開き直し、そこでログに残る）。</summary>
    private ExtensionValueFile? TryLoadValues(string ns, ExtensionTarget target)
    {
        try
        {
            return LoadValues(ns, target);
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private ExtensionValueFile? ReadValuesOrNull(string ns, ExtensionTarget target)
    {
        try
        {
            return LoadValues(ns, target);
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            // 手で壊したファイル1つで、ほかの商品の読み込みを止めない（その商品は値が無い物と数える）
            Diagnostics.AppLog.Error($"ソフトの情報を検索用に読む（{ns}/{target}）", exception);
            return null;
        }
    }

    // ---- 書き込みに合わせて直す（どれも錠の中で、ファイルを書いた直後に呼ぶ） ----

    private void IndexSchema(string ns, ExtensionSchemaFile? schema)
    {
        // 持つ欄が変われば控えの欄も変わる（変わらない宣言の書き込みでも、書き直しは前の控えを使うので軽い）
        MarkSearchCacheStale(ns);
        if (SearchIndex.ApplySchema(ns, schema) is { Count: > 0 } added)
        {
            // 付けた欄の値は裏で読む（錠を持ったまま全部を読まない）。読み終えるまで、その欄の条件は当たらない
            _ = Task.Run(() => FillAsync(ns, added));
        }
    }

    private void IndexValues(string ns, ExtensionTarget target, ExtensionValueFile? file)
    {
        if (target.Kind == ExtensionTarget.Items)
        {
            SearchIndex.ApplyValues(ns, target.Key, file is { Values.Count: > 0 } ? file : null);
            MarkHeldSearchCacheStale(ns, target.Key);
        }
    }

    private void IndexReread(ExtensionTarget target)
    {
        if (target.Kind != ExtensionTarget.Items)
        {
            return;
        }

        foreach (var ns in SearchIndex.Current.Namespaces.Keys)
        {
            SearchIndex.ApplyValues(ns, target.Key, ReadValuesOrNull(ns, target));
            MarkSearchCacheStale(ns, target.Key);
        }
    }

    /// <summary>名前空間の値を全部消した（錠の中で呼ぶ）。</summary>
    private void IndexCleared(string ns)
    {
        SearchIndex.ClearValues(ns);
        MarkHeldSearchCacheStale(ns);
    }

    /// <summary>検索用に持つ欄のある名前空間だけ、控えを古いとする（持たない名前空間の書き込みで書き直しを走らせない）。</summary>
    private void MarkHeldSearchCacheStale(string ns, string? itemId = null)
    {
        if (SearchIndex.Current.Namespaces.ContainsKey(ns))
        {
            MarkSearchCacheStale(ns, itemId);
        }
    }
}

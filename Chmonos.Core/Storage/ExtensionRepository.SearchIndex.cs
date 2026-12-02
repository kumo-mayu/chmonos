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
            await FillAsync(ns, fields);
        }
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
                await _gate.WaitAsync();
                try
                {
                    var file = ReadValuesOrNull(ns, target);
                    if (AfterSearchIndexRead is { } hook)
                    {
                        await hook(target);
                    }

                    SearchIndex.ApplyValues(ns, target.Key, file);
                }
                finally
                {
                    _gate.Release();
                }
            }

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
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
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
    }

    /// <summary>試験だけが使う：読み込みが付け先1つを読んだ後・入れる前に（錠の中で）呼ぶ（その間に書き込みを重ねるため）。</summary>
    internal Func<ExtensionTarget, Task>? AfterSearchIndexRead { get; set; }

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
        }
    }
}

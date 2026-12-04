using System.IO.Enumeration;
using System.Text.Json;
using Chmonos.Core.Models;

namespace Chmonos.Core.Storage;

/// <summary>
/// 検索用に読んだ拡張の値の控え（docs/spec/local-api-extensions-search.md「起動の読み込みの控え」。ユーザ判断 2026-12-03「Aで良いでしょう」）。
/// 名前空間ごとに1ファイル（<see cref="AppPaths.ExtensionSearchCacheDir"/> の <c>&lt;名前空間&gt;.cache</c>）で、中身は
/// 持つ欄の「型・search・editable」と、商品ごとの「値のファイルの大きさ・更新日時・持つ欄の生の値」。
///
/// **照らして使う**：起動では控えを読み、items フォルダを列挙して（開かない。大きさと日時はディレクトリの項目から取れる）、
/// 名前・大きさ・日時が全部同じ物だけ控えの値を使い、違う物・控えに無い物だけファイルを開く。比べるのは「等しいか」で「新しいか」ではない
/// （写しから戻すと日時は古くなる）。外で変わった値・前の終わり方が落ちた後の値にも気付く。
/// 気付けないのは、大きさと日時を揃えたまま中身だけ替えた物だけで、これは受け入れた（同じ判断）。
/// 冷えた起動（再起動の直後）で6万ファイルを開く 188.8秒が、控えありで 0.82秒になった
/// （docs/research/extension-limits-2026-11-30.md「キャッシュの冷えた読み」）。
///
/// 算出物なので、壊れていても・版や欄が違っても捨てて全部読む（検索は壊さない）。人が読む JSON にしない（1件約70B・2万件で約1.4MB を詰めて書く。
/// 中身は値のファイルにあり、手で直す物ではない）。
/// </summary>
internal static class ExtensionSearchCache
{
    public const string FolderName = "extension-search-cache";

    /// <summary>
    /// 控えの形の版。形を変えたら上げる（違う版の控えは捨てて全部読む）。
    /// 2 から始めるのは、試作（experiments/ExtensionLimitBench・同じ置き場）の控えが版 1 だったため
    /// </summary>
    public const int Version = 2;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string PathOf(AppPaths paths, string ns) => Path.Combine(paths.ExtensionSearchCacheDir, ns + ".cache");

    /// <summary>
    /// 控えに書く欄（本物の索引が持つ欄と同じ決まり：<see cref="ExtensionSearchIndex.Holds"/> で、値ごと消している途中の欄は除く）。
    /// 欄の名前の順に並べる（宣言の並べ替えだけで控えを捨てない。並びは値の意味を変えない）
    /// </summary>
    public static List<CacheField> FieldsOf(ExtensionSchemaFile? schema)
    {
        var deleting = (schema?.Deleting ?? []).Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);
        return [.. (schema?.Fields ?? [])
            .Where(field => ExtensionSearchIndex.Holds(field) && !deleting.Contains(field.Key))
            .Select(field => new CacheField(field.Key, field.Type, field.Search == true, field.Editable == true))
            .OrderBy(field => field.Key, StringComparer.Ordinal)];
    }

    /// <summary>索引の名前空間1つが持つ欄を、控えの欄の形で（並びは <see cref="FieldsOf(ExtensionSchemaFile?)"/> と同じ）。</summary>
    public static List<CacheField> FieldsOf(IEnumerable<ExtensionSearchField> fields)
        => [.. fields
            .Select(entry => new CacheField(entry.Field.Key, entry.Field.Type, entry.Field.Search == true, entry.Field.Editable == true))
            .OrderBy(field => field.Key, StringComparer.Ordinal)];

    /// <summary>
    /// items フォルダの値のファイルを列挙する（開かない）。メモ（*.memo.json）と、商品 ID の決まりに合わない名前・大小の違う名前は
    /// <c>ExtensionRepository.ValueTargetsOf</c> と同じく除く（そこが読む物とずらさない）
    /// </summary>
    public static Dictionary<string, Stamp> Enumerate(string itemsFolder)
    {
        var result = new Dictionary<string, Stamp>(StringComparer.Ordinal);
        if (!Directory.Exists(itemsFolder))
        {
            return result;
        }

        var entries = new FileSystemEnumerable<(string Name, Stamp Stamp)>(
            itemsFolder,
            (ref FileSystemEntry entry) => (entry.FileName.ToString(), new Stamp(entry.Length, entry.LastWriteTimeUtc.UtcTicks)),
            new EnumerationOptions { RecurseSubdirectories = false })
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory
                && entry.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                && !entry.FileName.EndsWith(".memo.json", StringComparison.OrdinalIgnoreCase),
        };
        foreach (var (name, stamp) in entries)
        {
            var id = name[..^".json".Length];
            if (name.EndsWith(".json", StringComparison.Ordinal) && ExtensionTarget.Item(id) is { } target && target.Key == id)
            {
                result[id] = stamp;
            }
        }

        return result;
    }

    /// <summary>
    /// 控えを読む。無い・読めない・壊れている・版が違う・欄が <paramref name="fields"/> と違う時は null（呼び手は全部読む）。
    /// 無い時のほかはログに残す（黙って毎回全部読むと、遅い起動の訳が分からない）
    /// </summary>
    public static Dictionary<string, Entry>? TryRead(string path, IReadOnlyList<CacheField> fields)
    {
        CacheFile? file;
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var stream = JsonStore.OpenShared(path);
            file = JsonSerializer.Deserialize<CacheFile>(stream, Options);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Diagnostics.AppLog.Warn("ソフトの情報の控えを読む", $"「{path}」を読めないので、値のファイルを全部読みます：{exception.Message}");
            return null;
        }

        if (file is null || file.Version != Version)
        {
            Diagnostics.AppLog.Warn("ソフトの情報の控えを読む", $"「{path}」は形の版が違うので、値のファイルを全部読みます");
            return null;
        }

        var count = file.Ids?.Count ?? -1;
        if (file.Fields is null || file.Ids is null || file.Lengths?.Count != count || file.Ticks?.Count != count || file.Values?.Count != count)
        {
            Diagnostics.AppLog.Warn("ソフトの情報の控えを読む", $"「{path}」の中身が欠けているので、値のファイルを全部読みます");
            return null;
        }

        if (!file.Fields.SequenceEqual(fields))
        {
            // 宣言の欄（型・search・editable）が変わった：値の意味か持つ欄が変わったので、控えの値は使わない（spec「宣言を変えた時」と同じ比べ方）
            return null;
        }

        var result = new Dictionary<string, Entry>(count, StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            if (file.Ids[i] is { } id)
            {
                result[id] = new Entry(new Stamp(file.Lengths[i], file.Ticks[i]), file.Values[i] ?? []);
            }
        }

        return result;
    }

    /// <summary>
    /// 控えを書く（一時ファイルから据える・保存先を運んでいる間は待つ。<see cref="JsonStore.WriteStreamAsync"/>）。
    /// 保存先そのものが無ければ書かない：保存先を運んだ後に、前の場所を作り直さない
    /// </summary>
    public static async Task WriteAsync(AppPaths paths, string ns, IReadOnlyList<CacheField> fields, IEnumerable<KeyValuePair<string, Entry>> entries)
    {
        // 保存先を運んでいる間は、保存先があるかを見る前に待つ（運んでいる保存先にフォルダを足さない）。
        // ここで数えには入らない：中の WriteStreamAsync が数える（入れ子で数えると、運ぶ側が閉じた後に中で待ち合って固まる）。
        // 控えのフォルダは WriteStreamAsync が数えの中で作る（ここで作ると、待った後・数える前に運び始めた時に運ぶ保存先へ足す）
        await StoreWriteGate.WaitAsync();
        if (!Directory.Exists(paths.Root))
        {
            return;
        }

        var file = new CacheFile { Version = Version, Fields = [.. fields] };
        foreach (var (id, entry) in entries.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            file.Ids.Add(id);
            file.Lengths.Add(entry.Stamp.Length);
            file.Ticks.Add(entry.Stamp.Ticks);
            file.Values.Add(entry.Values);
        }

        await JsonStore.WriteStreamAsync(
            PathOf(paths, ns),
            (stream, _) =>
            {
                // 書き手に直に書く（中の溜めは使い捨て）。SerializeAsync・SerializeToUtf8Bytes は共有の溜め（ArrayPool）を大きく育て、
                // 書いた後もその溜めが残って、6万件の起動で管理ヒープが +14〜22MB 多く残った（2026-12-03 の実測・perf20k-ext）
                using var writer = new Utf8JsonWriter(stream);
                JsonSerializer.Serialize(writer, file, Options);
                writer.Flush();
                return Task.CompletedTask;
            },
            CancellationToken.None);
    }

    /// <summary>控えを消す（持つ欄が無くなった名前空間）。</summary>
    public static async Task DeleteAsync(AppPaths paths, string ns)
    {
        var path = PathOf(paths, ns);
        if (!File.Exists(path))
        {
            return;
        }

        // 消すのも書き込みに数える（運んでいる保存先から、突き合わせの途中で1つ消えないように）
        using var writing = await StoreWriteGate.EnterAsync();
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    /// <summary>値のファイルから、控えに書く欄の生の値だけを抜く（無い欄は書かない）。</summary>
    public static Dictionary<string, JsonElement> Pick(ExtensionValueFile file, IReadOnlyList<CacheField> fields)
    {
        var picked = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            if (file.Values.TryGetValue(field.Key, out var raw))
            {
                picked[field.Key] = raw.Clone();
            }
        }

        return picked;
    }

    internal sealed record CacheField(string Key, string Type, bool Search, bool Editable);

    /// <summary>値のファイルの姿（大きさと更新日時の UTC の目）。</summary>
    internal readonly record struct Stamp(long Length, long Ticks);

    /// <summary>商品1つの控え：読んだ時のファイルの姿と、持つ欄の生の値。</summary>
    internal sealed record Entry(Stamp Stamp, Dictionary<string, JsonElement> Values);

    /// <summary>ファイルの形（列ごと：商品ごとに欄の名前を繰り返さず、2万件で約1.4MB に収める）。</summary>
    internal sealed class CacheFile
    {
        public int Version { get; set; }

        public List<CacheField> Fields { get; set; } = [];

        public List<string> Ids { get; set; } = [];

        public List<long> Lengths { get; set; } = [];

        public List<long> Ticks { get; set; } = [];

        public List<Dictionary<string, JsonElement>> Values { get; set; } = [];
    }
}

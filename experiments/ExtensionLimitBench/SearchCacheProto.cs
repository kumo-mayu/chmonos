// 検索に使う欄の「控え」（キャッシュ）の試作。採否の材料を測るためだけに置いた
// （docs/research/extension-limits-2026-11-30.md「追記（2026-12-03）：控えの試作」）。
// 本体は案 i を Core の ExtensionSearchCache として入れた（2026-12-03）。置き場は同じで、本体の控えは版 2・列の名前が小文字始まり。
// 本体は試作の控え（版 1）を捨てて全部読み、試作の cache* は本体の控えを読めない。両方を同じ台で回す時は、回す前に控えを作り直す。
//
// 形：名前空間ごとに1つの控えのファイル <保存先>/extension-search-cache/<名前空間>.cache（中身は列ごとの JSON）。
//   - 持つ欄は本物の索引と同じ（ExtensionSearchIndex.Holds：表でない・search か editable。宣言の deleting は除く）
//   - 欄ごとの「型・search・editable」を控えに書き、今の宣言と1つでも違えば、その名前空間は控えを使わず全部読む
//     （ApplySchema が値を残すかを決める比べ方と同じ）
//   - 商品ごとに、値のファイルの大きさと更新日時（ディレクトリの列挙で取れる物）と、持つ欄の生の値を書く
// 置き場を extensions の外にするのは、extensions/<名前空間>/ の *.json は Usage・ValueTargets が数えるため。
//
// 照らし方（案 i）：控えを読み、items フォルダを列挙して「名前・大きさ・更新日時」が控えと全部同じ物だけ控えの値を使い、
// 違う物・控えに無い物だけファイルを開く。控えにあって列挙に無い物は値が無い物とする。
// 比べるのは「等しいか」で、「新しいか」ではない（写しから戻すと日時は古くなる事が多い）。
// 控えを作る時の日時は、ファイルを読む「前」の列挙の物を使う：読んだ後の日時を使うと、間に書かれた新しい日時と古い中身を組にしてしまう。
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.IO.Enumeration;
using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

internal static class SearchCacheProto
{
    internal const string FolderName = "extension-search-cache";

    internal sealed class CacheFile
    {
        public int Version { get; set; } = 1;
        public List<CacheField> Fields { get; set; } = [];
        public List<string> Ids { get; set; } = [];
        public List<long> Lengths { get; set; } = [];
        public List<long> Ticks { get; set; } = [];

        // 商品ごとの、持つ欄の生の値（無い欄は書かない）
        public List<Dictionary<string, JsonElement>> Values { get; set; } = [];
    }

    internal sealed record CacheField(string Key, string Type, bool Search, bool Editable);

    internal readonly record struct Stamp(long Length, long Ticks);

    // 読んだ結果：欄ごとの型付きの値と入力済み（本物の ExtensionSearchField の Values・Filled と同じ形）
    internal sealed class Filled
    {
        public Dictionary<string, ImmutableDictionary<string, object>> Values { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, ImmutableHashSet<string>> Inputs { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, Stamp> Stamps { get; set; } = new(StringComparer.Ordinal);
        public int Reopened { get; set; }
        public int FromCache { get; set; }
        public int Missing { get; set; }
        public List<string> ReopenedIds { get; } = [];
    }

    internal static string CachePath(string root, string ns) => Path.Combine(root, FolderName, ns + ".cache");

    internal static List<CacheField> FieldsOf(ExtensionSchemaFile schema)
    {
        var deleting = (schema.Deleting ?? []).Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);
        return [.. schema.Fields
            .Where(field => ExtensionSearchIndex.Holds(field) && !deleting.Contains(field.Key))
            .Select(field => new CacheField(field.Key, field.Type, field.Search == true, field.Editable == true))];
    }

    /// <summary>
    /// items フォルダの値のファイルを列挙する（開かない。大きさと日時はディレクトリの項目から取る）。
    /// メモ（*.memo.json）と、商品 ID の決まりに合わない名前は ValueTargetsOf と同じく除く
    /// </summary>
    internal static Dictionary<string, Stamp> Enumerate(ExtensionRepository repo, string ns)
    {
        var folder = Path.Combine(repo.NamespaceDir(ns), ExtensionTarget.Items);
        var result = new Dictionary<string, Stamp>(StringComparer.Ordinal);
        if (!Directory.Exists(folder))
        {
            return result;
        }

        var entries = new FileSystemEnumerable<(string Name, Stamp Stamp)>(
            folder,
            (ref FileSystemEntry entry) => (entry.FileName.ToString(), new Stamp(entry.Length, entry.LastWriteTimeUtc.UtcTicks)),
            new EnumerationOptions { RecurseSubdirectories = false })
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory
                && entry.FileName.EndsWith(".json", StringComparison.Ordinal)
                && !entry.FileName.EndsWith(".memo.json", StringComparison.Ordinal),
        };
        foreach (var (name, stamp) in entries)
        {
            var id = name[..^".json".Length];
            if (ExtensionTarget.Item(id) is not null)
            {
                result[id] = stamp;
            }
        }

        return result;
    }

    /// <summary>全部のファイルを開いて控えを作る（時間を 列挙・読む・書く に分けて返す）。</summary>
    internal static (CacheFile Cache, long EnumMs, long ReadMs) Build(ExtensionRepository repo, string ns, ExtensionSchemaFile schema)
    {
        var sw = Stopwatch.StartNew();
        var stamps = Enumerate(repo, ns);
        var enumMs = sw.ElapsedMilliseconds;
        sw.Restart();
        var fields = FieldsOf(schema);
        var cache = new CacheFile { Fields = fields };
        foreach (var (id, stamp) in stamps.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var file = repo.LoadValues(ns, ExtensionTarget.Item(id)!);
            cache.Ids.Add(id);
            cache.Lengths.Add(stamp.Length);
            cache.Ticks.Add(stamp.Ticks);
            cache.Values.Add(Pick(file, fields));
        }

        return (cache, enumMs, sw.ElapsedMilliseconds);
    }

    internal static long Write(string root, string ns, CacheFile cache)
    {
        var path = CachePath(root, ns);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(cache));
        File.Move(temporary, path, overwrite: true);
        return new FileInfo(path).Length;
    }

    internal static CacheFile? Read(string root, string ns)
    {
        var path = CachePath(root, ns);
        return File.Exists(path) ? JsonSerializer.Deserialize<CacheFile>(File.ReadAllBytes(path)) : null;
    }

    /// <summary>
    /// 控えから埋める。<paramref name="stamps"/> が null なら照らさずに控えを信じる（案 ii）。
    /// 照らす時は、列挙と控えで名前・大きさ・日時が全部同じ物だけ控えの値を使い、ほかはファイルを開く（案 i）。
    /// 宣言の欄（型・search・editable）が控えと違えば、控えを使わず全部開く
    /// </summary>
    internal static Filled Fill(ExtensionRepository repo, string ns, ExtensionSchemaFile schema, CacheFile? cache, Dictionary<string, Stamp>? stamps)
    {
        var fields = FieldsOf(schema);
        var usable = cache is not null && cache.Fields.SequenceEqual(fields);
        var builders = fields.Where(f => f.Search).ToDictionary(f => f.Key, _ => ImmutableDictionary.CreateBuilder<string, object>(StringComparer.Ordinal), StringComparer.Ordinal);
        var inputs = fields.Where(f => f.Editable).ToDictionary(f => f.Key, _ => ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        var result = new Filled();

        void Put(string id, Dictionary<string, JsonElement>? values)
        {
            if (values is null)
            {
                return;
            }

            foreach (var field in fields)
            {
                if (!values.TryGetValue(field.Key, out var raw))
                {
                    continue;
                }

                if (field.Search && Typed(field.Type, raw) is { } typed)
                {
                    builders[field.Key][id] = typed;
                }

                if (field.Editable && IsInput(raw))
                {
                    inputs[field.Key].Add(id);
                }
            }
        }

        void Reopen(string id)
        {
            result.Reopened++;
            result.ReopenedIds.Add(id);
            Put(id, Pick(repo.LoadValues(ns, ExtensionTarget.Item(id)!), fields));
        }

        if (!usable)
        {
            foreach (var id in (stamps ?? Enumerate(repo, ns)).Keys)
            {
                Reopen(id);
            }
        }
        else if (stamps is null)
        {
            for (var i = 0; i < cache!.Ids.Count; i++)
            {
                result.FromCache++;
                Put(cache.Ids[i], cache.Values[i]);
            }
        }
        else
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < cache!.Ids.Count; i++)
            {
                var id = cache.Ids[i];
                if (!stamps.TryGetValue(id, out var now))
                {
                    // 控えにあって今は無い：値が無い物とする
                    result.Missing++;
                    continue;
                }

                seen.Add(id);
                if (now.Length == cache.Lengths[i] && now.Ticks == cache.Ticks[i])
                {
                    result.FromCache++;
                    Put(id, cache.Values[i]);
                }
                else
                {
                    Reopen(id);
                }
            }

            foreach (var id in stamps.Keys.Where(id => !seen.Contains(id)))
            {
                Reopen(id);
            }
        }

        foreach (var (key, builder) in builders)
        {
            result.Values[key] = builder.ToImmutable();
        }

        foreach (var (key, builder) in inputs)
        {
            result.Inputs[key] = builder.ToImmutable();
        }

        result.Stamps = stamps ?? [];
        return result;
    }

    private static Dictionary<string, JsonElement> Pick(ExtensionValueFile? file, List<CacheField> fields)
    {
        var picked = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (file is null)
        {
            return picked;
        }

        foreach (var field in fields)
        {
            if (file.Values.TryGetValue(field.Key, out var raw))
            {
                picked[field.Key] = raw.Clone();
            }
        }

        return picked;
    }

    // 本物（ExtensionSearchField.Typed・IsInput。internal で呼べない）と同じ決まりの写し
    private static bool IsInput(JsonElement element)
        => element.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            && !(element.ValueKind == JsonValueKind.Array && element.GetArrayLength() == 0);

    private static object? Typed(string type, JsonElement value) => type switch
    {
        ExtensionFieldTypes.Number => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number) ? number : null,
        ExtensionFieldTypes.Bool => value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        },
        ExtensionFieldTypes.Date => value.ValueKind == JsonValueKind.String
            && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : null,
        ExtensionFieldTypes.Text or ExtensionFieldTypes.Url or ExtensionFieldTypes.Choice
            => value.ValueKind == JsonValueKind.String ? value.GetString() : null,
        ExtensionFieldTypes.TextList or ExtensionFieldTypes.AvatarList
            => value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(one => one.ValueKind == JsonValueKind.String)
                ? value.EnumerateArray().Select(one => one.GetString()!).ToArray()
                : null,
        _ => null,
    };

    /// <summary>本物の索引の名前空間1つと、控えから埋めた物を比べ、合わない（商品・欄）の数を返す。</summary>
    internal static int Diff(ImmutableDictionary<string, ExtensionSearchField> real, Filled filled, List<string> notes)
    {
        var bad = 0;
        foreach (var (key, field) in real)
        {
            if (field.Values is { } values)
            {
                var mine = filled.Values.GetValueOrDefault(key) ?? ImmutableDictionary<string, object>.Empty;
                foreach (var id in values.Keys.Union(mine.Keys))
                {
                    var a = values.GetValueOrDefault(id);
                    var b = mine.GetValueOrDefault(id);
                    if (!Same(a, b))
                    {
                        bad++;
                        if (notes.Count < 10)
                        {
                            notes.Add($"{key}/{id}: 本物={a} 控え={b}");
                        }
                    }
                }
            }

            if (field.Filled is { } input)
            {
                var mine = filled.Inputs.GetValueOrDefault(key) ?? [];
                bad += input.SymmetricExcept(mine).Count;
            }
        }

        return bad;
    }

    private static bool Same(object? a, object? b)
        => a is string[] x && b is string[] y ? x.SequenceEqual(y) : Equals(a, b);
}

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Chmonos.Core.Storage;

/// <summary>
/// 保存データの形式の版（ユーザ判断・`docs/spec/data-format.md`）。
///
/// アプリの版ごとに「読める形式の範囲」（<see cref="OldestReadable"/>〜<see cref="Current"/>）と「書く形式」（<see cref="Current"/>）を持つ。
/// 範囲内なら読み、書くときは最新の形式で書く。範囲より新しい形式は書き込まずに止める
/// （古い版は知らない欄を保てず、保存のたびに消してしまうため）。
/// </summary>
public static class StoreFormat
{
    /// <summary>
    /// 書く形式の版。**欄の名前・意味・型を変える、欄を消す、保存する列挙に値を足す、配列を包む**ときに1つ上げ、
    /// <see cref="Migrations"/> に1つ前の版から直す関数を足す。省略できる欄を足すだけなら上げない。
    /// 2 は v1.3.0（ユーザ判断）：知らせに新しい種類（<c>ProfileFilesUnreadable</c>）を足し、商品に
    /// 変換扱い・バリエーションの対応・新しい版の控えを足した。1 のままだと v1.2.0 で開けてしまい、知らせのファイルが丸ごと読めず、
    /// 商品を保存するたびに新しい欄が消える。
    /// 3（ユーザ判断）：商品に「付いているが値はまだ」の属性（<c>local.pendingAttributes</c>）を足した。
    /// 2 のままだと、版 2 だけを知るバージョンが商品を保存するたびに、その欄（人が足した属性）を黙って消す
    /// </summary>
    public const int Current = 3;

    /// <summary>読める最も古い版。上げると、それより古いデータは開かない（移し替えの関数を消すとき）。</summary>
    public const int OldestReadable = 1;

    /// <summary>
    /// 版の欄・印の無いデータの版。v1.0.0 の形で、**いつまでも 1**（読める下限と同じ定数で表していたので、
    /// 下限を 2 に上げると、版の無い v1.0.0 のデータを版 2 と見なして、拒みも移し替えもせずに読み書きしてしまう）
    /// </summary>
    public const int Unversioned = 1;

    /// <summary>ファイルごとの版の欄の名前。オブジェクトの JSON のいちばん外側の最初に書く。</summary>
    public const string VersionProperty = "formatVersion";

    /// <summary>保存先ごとの版を書くファイル（保存先の直下）。</summary>
    public const string MarkerFileName = "format.json";

    /// <summary>形式を上げる前の控えを置くフォルダ（保存先の直下）。</summary>
    public const string BackupsDirName = "format-backups";

    /// <summary>
    /// 1つ前の版から直す関数（鍵は直した後の版）。読むときに古い順に当てる。型ごとに分けたいときは、関数の中で型を見る。
    /// **null は「中身を変えない」**：その段だけなら木に読み直さず、そのまま読む（<see cref="LeavesAsIs"/>）。
    /// 書き直されない古いファイルは読むたびに移し替えを通るので、変えない段で毎回木を作ると、全件を読むたびに遅くなる
    /// </summary>
    private static readonly IReadOnlyDictionary<int, Func<JsonNode, Type, JsonNode>?> Migrations = new Dictionary<int, Func<JsonNode, Type, JsonNode>?>
    {
        // 1 → 2 は中身を変えない。2 で足したのは省略できる欄と列挙の値だけで、版 1 のファイルはそのまま版 2 として読める。
        // 上げたのは古い版（v1.2.0 まで）に開かせないため（保存先の印で止まる）
        [2] = null,

        // 2 → 3 も中身を変えない。足したのは省略できる欄（値はまだの属性）だけで、版 2 の商品はそのまま「値はまだが無い」として読める。
        // 上げたのは、その欄を知らないバージョンに保存先ごと開かせないため
        [3] = null,
    };

    /// <summary>
    /// その版のファイルを、移し替えずにそのまま読めるか（読める範囲で、今の版までの段がどれも中身を変えない）。
    /// 段の関数を表に足し忘れると、ここで <see cref="KeyNotFoundException"/> になり、古い版のファイルが読めないと分かる
    /// </summary>
    internal static bool LeavesAsIs(int from) => LeavesAsIs(from, Migrations);

    /// <summary>
    /// 段の表を渡せる方。今の表は段が全部 null で、中身を変える段の通り道を試験で通せないため、試験から作り物の表を渡す
    /// </summary>
    internal static bool LeavesAsIs(int from, IReadOnlyDictionary<int, Func<JsonNode, Type, JsonNode>?> steps)
        => from >= OldestReadable && Enumerable.Range(from + 1, Math.Max(0, Current - from)).All(version => steps[version] is null);

    /// <summary>
    /// 版の欄を持てる型か。いちばん外側が配列・辞書の物（JSON の配列か、鍵が自由なオブジェクト）は持てないので 1 とみなす。
    /// 辞書に版の欄を足すと、読むときにその欄が辞書の1件として入ってしまう
    /// </summary>
    internal static bool CarriesVersion(Type type)
        => type != typeof(string) && !typeof(System.Collections.IEnumerable).IsAssignableFrom(type);

    /// <summary>書いた JSON（オブジェクト）の最初の欄に、今の版を足す。インデントは書き方（<see cref="JsonStore.Options"/>）に合わせる。</summary>
    internal static byte[] Stamp(byte[] json)
    {
        var open = Array.IndexOf(json, (byte)'{');
        if (open < 0)
        {
            return json;
        }

        var next = open + 1;
        while (next < json.Length && json[next] is (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t')
        {
            next++;
        }

        var newLine = JsonStore.Options.NewLine;
        var isEmpty = next < json.Length && json[next] == (byte)'}';
        var stamp = isEmpty
            ? $"{newLine}  \"{VersionProperty}\": {Current}{newLine}"
            : $"{newLine}  \"{VersionProperty}\": {Current},";
        var stampBytes = Encoding.UTF8.GetBytes(stamp);

        var rest = isEmpty ? next : open + 1;
        var result = new byte[open + 1 + stampBytes.Length + (json.Length - rest)];
        json.AsSpan(0, open + 1).CopyTo(result);
        stampBytes.CopyTo(result.AsSpan(open + 1));
        json.AsSpan(rest).CopyTo(result.AsSpan(open + 1 + stampBytes.Length));
        return result;
    }

    /// <summary>
    /// JSON のいちばん外側の版の欄を読む。欄が無い・オブジェクトでなければ 1（v1.0.0 の形）。
    /// 手で直したファイルでは最初の欄とは限らないので、いちばん外側の欄を全部見る（中には降りない）
    /// </summary>
    public static int VersionOf(ReadOnlySpan<byte> json)
    {
        json = WithoutBom(json);

        // 壊れた JSON は版を決めずに読める下限とし、本読み（Deserialize か、移し替えの前の Parse）に今までどおりの JsonException を出させる。
        // 版の無いデータの版（Unversioned）にしないのは、下限を上げた後に「古すぎる」と取り違えないため。
        // ここで投げると、読み手の型（JsonReaderException）が変わり、壊れた記録の扱いが揃わない
        try
        {
            return ReadVersion(json);
        }
        catch (JsonException)
        {
            return OldestReadable;
        }
    }

    private static int ReadVersion(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            return Unversioned;
        }

        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            if (reader.ValueTextEquals(VersionProperty))
            {
                return reader.Read() && reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var version)
                    ? version
                    : throw new JsonException($"{VersionProperty} が数ではありません。");
            }

            reader.Read();
            reader.Skip();
        }

        return Unversioned;
    }

    /// <summary>
    /// UTF-8 の印（BOM）を除く。メモ帳で直して保存すると付く。ストリームから読むときは読み手が飛ばすが、
    /// バイト列で渡すと JSON の字ではないとして落ちる（版を読むためにバイト列で読むようにして、BOM 付きの記録が読めなくなっていた）
    /// </summary>
    internal static ReadOnlySpan<byte> WithoutBom(ReadOnlySpan<byte> json)
        => json.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? json[3..] : json;

    /// <summary>古い版の JSON を今の版へ直す。読める範囲より古ければ例外。</summary>
    internal static JsonNode Migrate(JsonNode node, int from, Type type, string path) => Migrate(node, from, type, path, Migrations);

    /// <summary>段の表を渡せる方（<see cref="LeavesAsIs(int, IReadOnlyDictionary{int, Func{JsonNode, Type, JsonNode}?})"/> と同じ理由）。</summary>
    internal static JsonNode Migrate(JsonNode node, int from, Type type, string path, IReadOnlyDictionary<int, Func<JsonNode, Type, JsonNode>?> steps)
    {
        if (from < OldestReadable)
        {
            throw new FormatTooOldException(path, from);
        }

        for (var version = from + 1; version <= Current; version++)
        {
            if (steps[version] is { } migrate)
            {
                node = migrate(node, type);
            }
        }

        return node;
    }

    // --- 保存先ごとの版 ---

    /// <summary>保存先の版と、このアプリとの関係。</summary>
    public enum Verdict
    {
        /// <summary>書く版と同じ。そのまま開く。</summary>
        Same,

        /// <summary>書く版より古いが読める。控えを取ってから開く。</summary>
        Older,

        /// <summary>読める範囲より古い。開かない。</summary>
        TooOld,

        /// <summary>書く版より新しい。開かず、新しい版を案内する。</summary>
        TooNew,
    }

    /// <summary>保存先の印（<see cref="MarkerFileName"/>）。版は <see cref="JsonStore"/> が書く版の欄そのもの。</summary>
    public sealed record Marker
    {
        /// <summary>最後に書いたアプリの版（人が読むため。判断には使わない）。</summary>
        public string? WrittenBy { get; init; }
    }

    /// <summary>保存先の版。印が無ければ 1（v1.0.0 が使った保存先か、初めて開く保存先）。印が読めなければ例外。</summary>
    public static int StoreVersion(string root) => ReadMarker(root) ?? Unversioned;

    /// <summary>
    /// 保存先の印の版。印が無ければ null。**在るのに版を決められなければ <see cref="StoreFormatUnreadableException"/>**——
    /// ふつうのファイルは壊れていれば本読みで分かるが、印は版しか持たないので、読めない印を 1 とみなすと、新しいバージョンの保存先を止められない
    /// </summary>
    public static int? ReadMarker(string root)
    {
        var path = Path.Combine(root, MarkerFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        using var stream = JsonStore.OpenShared(path);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return MarkerVersion(buffer.ToArray()) ?? throw new StoreFormatUnreadableException(path);
    }

    /// <summary>印の中身の版。決められなければ null（バックアップの zip の中の印も、展開する前にこれで見る）。</summary>
    internal static int? MarkerVersion(byte[] marker)
    {
        try
        {
            var json = WithoutBom(marker).ToArray();
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(VersionProperty, out var version)
                && version.ValueKind == JsonValueKind.Number
                && version.TryGetInt32(out var value))
            {
                return value;
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    public static Verdict Check(int storeVersion)
        => storeVersion > Current ? Verdict.TooNew
            : storeVersion < OldestReadable ? Verdict.TooOld
            : storeVersion < Current ? Verdict.Older
            : Verdict.Same;

    /// <summary>保存先の印を今の版で書く（印が無かった・古かったとき）。</summary>
    public static void MarkCurrent(string root, string appVersion)
        => JsonStore.Write(Path.Combine(root, MarkerFileName), new Marker { WrittenBy = appVersion });

    /// <summary>
    /// 形式を上げる前の控えを取る。保存先の直下と items・modifications・unitypackages・zipimages・unityscans の JSON と、extensions の下の全部を、
    /// <c>format-backups/v{古い版}-{日時}/</c> の同じ相対の場所へ写す。写した先のフォルダを返す。
    /// 画像・.cache・logs・items/.prev は写さない（画像は形式を持たず、控えの控えは要らない）
    /// </summary>
    public static string Backup(string root, int fromVersion, DateTimeOffset now)
    {
        var target = Path.Combine(root, BackupsDirName, $"v{fromVersion}-{now.LocalDateTime:yyyyMMdd-HHmmss}");
        foreach (var source in BackupSources(root))
        {
            var relative = Path.GetRelativePath(root, source);
            var destination = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(source, destination, overwrite: false);
        }

        return target;
    }

    private static IEnumerable<string> BackupSources(string root)
    {
        foreach (var file in StoreTree.Files(root, "*.json", recurse: false))
        {
            yield return file;
        }

        // unityscans は VPM の履歴を持ち、作り直せない（書き出しにも入れる。ユーザ判断）。
        // 控えから漏れていると、古い版へ戻した時に新しい形のまま残って読めない（点検で見つけ、ユーザ判断「Aでお願いします」）
        foreach (var folder in new[] { "items", "modifications", "unitypackages", "zipimages", AppPaths.UnityScansDirName })
        {
            var directory = Path.Combine(root, folder);
            if (Directory.Exists(directory))
            {
                foreach (var file in StoreTree.Files(directory, "*.json", recurse: false))
                {
                    yield return file;
                }
            }
        }

        // 外のソフトの情報（extensions/<名前空間>/…）は使う人のデータで、名前空間・付け先ごとに入れ子のフォルダを持つので、下まで写す
        // （docs/spec/local-api-extensions.md「置き場」：形式の控えに入れる）
        var extensions = Path.Combine(root, "extensions");
        if (Directory.Exists(extensions))
        {
            foreach (var file in StoreTree.Files(extensions, "*.json", recurse: true))
            {
                yield return file;
            }
        }
    }

    /// <summary>控えのファイル数と大きさ。設定の「データ」の行に出す（画像・商品の情報の行と同じ数え方）。</summary>
    public static (int Files, long Bytes) BackupUsage(string root)
    {
        var directory = Path.Combine(root, BackupsDirName);
        if (!Directory.Exists(directory))
        {
            return (0, 0);
        }

        var files = StoreTree.FilesWithLength(directory).ToList();
        return (files.Count, files.Sum(file => file.Length));
    }

    /// <summary>控えを全部消す（設定の「データ」の［控えを削除…］）。</summary>
    public static void DeleteBackups(string root)
    {
        var directory = Path.Combine(root, BackupsDirName);
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

/// <summary>
/// このアプリより新しい形式のファイル（ユーザ判断）。読まずに止め、上書きしない。
/// 読めないファイルとして扱われるよう、壊れた JSON（<see cref="JsonException"/>）ではなく読み書きの失敗の側に置く
/// </summary>
public sealed class FormatTooNewException(string path, int version)
    : IOException($"「{Path.GetFileName(path)}」は新しい版の Chmonos で書かれています（形式 {version}）。")
{
    public int Version { get; } = version;
}

/// <summary>保存先の印（<c>format.json</c>）が在るのに、版を読めない。</summary>
public sealed class StoreFormatUnreadableException(string path)
    : IOException($"「{Path.GetFileName(path)}」から形式の版を読めません。");

/// <summary>このバージョンで開けない形式のバックアップ。<c>Message</c> は画面に出す文。</summary>
public sealed class BackupFormatException(string message) : IOException(message);

/// <summary>読める範囲より古い形式のファイル。</summary>
public sealed class FormatTooOldException(string path, int version)
    : IOException($"「{Path.GetFileName(path)}」は古い形式（{version}）のため読めません。");

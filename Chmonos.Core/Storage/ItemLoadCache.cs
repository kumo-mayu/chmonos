using System.Text.Json;
using System.Text.Json.Serialization;
using Chmonos.Core.Models;

namespace Chmonos.Core.Storage;

/// <summary>
/// 商品の全件読み込みの控え（<see cref="AppPaths.ItemLoadCacheFile"/>・保存先の直下の <c>items.cache</c>。2026-12-04 の洗い出し「速さ・起動」の1）。
/// 中身は <see cref="ItemRepository"/> がメモリに持つ写しと同じ「商品ごとのファイルの大きさ・更新日時と、読んだ中身」。
///
/// **照らして使う**（拡張の控え <see cref="ExtensionSearchCache"/> と同じ考え）：起動の初めの全件の読みで控えをメモリの写しへ入れ、
/// 後は今までどおり items フォルダを列挙して、大きさと日時が全部同じ物だけ写しを使い、違う物・控えに無い物だけ開く。
/// 比べるのは「等しいか」で「新しいか」ではない（写しから戻すと日時は古くなる）。
/// 冷えた起動（再起動の直後）では2万件を1つずつ開く遅さが 90.1秒あった（1件約4.5ms。拡張の控えは同じ形で 188.8秒→1.14秒）。
///
/// 気付けないのは、大きさと日時を揃えたまま中身だけ替えた・壊れた物だけ（拡張の控えと同じく受け入れた。<see cref="ItemRepository.FindUnreadableAsync"/> の注）。
/// 算出物なので、壊れていても・版が違っても捨てて全部読む（読み込みは壊さない）。
///
/// 形：1行に1つの JSON の値。1行目が頭（控えの版・保存先の形式の版・アプリの版）、2行目から商品1件ずつ。
/// 1件ずつ流して読み書きする（2万件で数十MB あり、1つの配列やバイト列に載せない）。
/// 人が読む JSON にしない（詰めて書く。中身は items/ にあり、手で直す物ではない）。
/// </summary>
internal static class ItemLoadCache
{
    public const string FileName = "items.cache";

    /// <summary>控えの形の版。形を変えたら上げる（違う版の控えは捨てて全部読む）。</summary>
    public const int Version = 1;

    /// <summary>
    /// アプリの版。商品の型（<see cref="ItemRecord"/>）の入った Core のモジュールの MVID。
    /// 中身は読んだ後の形（古い形式は移し替えた後）なので、読み方の変わった別の版の控えを使うと、ファイルから読むのと違う中身になり得る。
    /// 決まった組み方（Deterministic）なので、Core の中身が同じなら同じ値・変われば別の値になる（開発中の組み直しでも、変えた時だけ捨てる）
    /// </summary>
    internal static readonly string AppVersion = typeof(ItemRecord).Assembly.ManifestModule.ModuleVersionId.ToString("N");

    /// <summary>
    /// 書く時、更新日時がこれより新しいファイルの項目は入れない（次の起動で開く）。
    /// 控えを書いた直後に、同じ大きさで、ファイルの日時の目の中に書き直して落ちると、次の起動は日時が同じで古い中身を信じる。
    /// 商品の記録は正本で、古い中身にパッチを当てて書き戻すと新しい編集が消えるので、拡張の控えより狭く塞ぐ。
    /// 2秒は FAT32 の日時の目（NTFS は 100ns の目で、書き込みの間に時計の刻み約16ms 動く）
    /// </summary>
    internal static readonly TimeSpan FreshGuard = TimeSpan.FromSeconds(2);

    /// <summary>
    /// 読み書きの設定。商品のファイルと同じ（<see cref="JsonStore.Options"/>）で、字下げだけ外す。
    /// 同じ設定で書いて読むので、控えから戻した中身は、アプリが書いたファイルを読んだ物と同じになる（ベンチ itemverify で全件を比べた）
    /// </summary>
    private static readonly JsonSerializerOptions Options = new(JsonStore.Options) { WriteIndented = false };

    /// <summary>
    /// 控えを読む。無い・読めない・壊れている・版が違う時は null（呼び手は全部読む）。
    /// 無い時のほかはログに残す（黙って毎回全部読むと、遅い起動の訳が分からない）。
    /// 途中で壊れていたら、そこまでの分も使わない（全部読めた時だけ返す）
    /// </summary>
    public static async Task<List<Entry>?> TryReadAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            await using var stream = JsonStore.OpenShared(path);
            var entries = new List<Entry>();
            var first = true;
            await foreach (var line in JsonSerializer.DeserializeAsyncEnumerable<Line>(stream, topLevelValues: true, Options, cancellationToken))
            {
                if (first)
                {
                    first = false;
                    if (line is null || line.Version != Version || line.Format != StoreFormat.Current || line.App != AppVersion)
                    {
                        Diagnostics.AppLog.Warn("商品の控えを読む", $"「{path}」は版が違うので、商品のファイルを全部読みます");
                        return null;
                    }

                    continue;
                }

                if (line?.Id is not { } id || line.Item is not { } item)
                {
                    Diagnostics.AppLog.Warn("商品の控えを読む", $"「{path}」の中身が欠けているので、商品のファイルを全部読みます");
                    return null;
                }

                entries.Add(new Entry(id, line.Length, new DateTime(line.Ticks, DateTimeKind.Utc), item));
            }

            if (first)
            {
                Diagnostics.AppLog.Warn("商品の控えを読む", $"「{path}」が空なので、商品のファイルを全部読みます");
                return null;
            }

            return entries;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentOutOfRangeException)
        {
            // ArgumentOutOfRangeException：日時の目（Ticks）が DateTime の範囲の外（手で壊した控え）
            Diagnostics.AppLog.Warn("商品の控えを読む", $"「{path}」を読めないので、商品のファイルを全部読みます：{exception.Message}");
            return null;
        }
    }

    /// <summary>
    /// 控えを書く（一時ファイルから据える・保存先を運んでいる間は待つ。<see cref="JsonStore.WriteStreamAsync"/>）。
    /// 保存先そのものが無ければ書かない：保存先を運んだ後に、前の場所を作り直さない（拡張の控えと同じ）
    /// </summary>
    public static async Task WriteAsync(AppPaths paths, IReadOnlyList<Entry> entries)
    {
        // 運んでいる間は、保存先があるかを見る前に待つ。数えには中の WriteStreamAsync が入る（入れ子で数えない。ExtensionSearchCache.WriteAsync と同じ理由）
        await StoreWriteGate.WaitAsync();
        if (!Directory.Exists(paths.Root))
        {
            return;
        }

        await JsonStore.WriteStreamAsync(
            paths.ItemLoadCacheFile,
            (stream, _) =>
            {
                // 1件ずつ書いて流す（1つにまとめると数十MB を溜める）。書き手は使い捨てで、共有の溜め（ArrayPool）を育てない（拡張の控えの実測）。
                // 値を続けて書くので、書き手の確かめ（根の値は1つ）は外す
                using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { SkipValidation = true, Encoder = Options.Encoder });
                WriteLine(writer, stream, new Line { Version = Version, Format = StoreFormat.Current, App = AppVersion });
                foreach (var entry in entries)
                {
                    WriteLine(writer, stream, new Line { Id = entry.Id, Length = entry.Length, Ticks = entry.LastWriteUtc.Ticks, Item = entry.Item });
                }

                return Task.CompletedTask;
            },
            CancellationToken.None);
    }

    private static void WriteLine(Utf8JsonWriter writer, Stream stream, Line line)
    {
        JsonSerializer.Serialize(writer, line, Options);
        writer.Flush();
        stream.WriteByte((byte)'\n');
        writer.Reset(stream);
    }

    /// <summary>商品1件の控え：読んだ（書いた）時のファイルの大きさ・更新日時（UTC）と中身。</summary>
    internal sealed record Entry(string Id, long Length, DateTime LastWriteUtc, ItemRecord Item);

    /// <summary>1行の形。頭の行は版の3つだけ、商品の行は残りだけを持つ（書かない欄は null で省く）。</summary>
    internal sealed class Line
    {
        public int? Version { get; set; }

        public int? Format { get; set; }

        public string? App { get; set; }

        public string? Id { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Length { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Ticks { get; set; }

        public ItemRecord? Item { get; set; }
    }
}

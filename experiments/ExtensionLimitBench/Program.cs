// 拡張データ（ほかのソフトが商品に付ける値）の上限を決めるための計測。アプリを起動せず、Core と Query だけを組んで測る
// （docs/spec/local-api-extensions.md「上限」、.claude/skills/perf-measure の手順 5）。
//
// 置き場所：experiments/ExtensionLimitBench。組み方：
//   dotnet build -c Release experiments/ExtensionLimitBench
//   exe は experiments/ExtensionLimitBench/bin/Release/net10.0/ExtensionLimitBench.exe（以下 bench）
//
// 保存先は必ず %LOCALAPPDATA%\Chmonos-sandboxes の下の、perf20k 以外の写し（作業用。例 perf20k-ext）。それ以外は断る。
// BOOTH へは問い合わせない（通信する部品を組まない）。値は ExtensionValues.Apply ＋ ExtensionRepository.ChangeValuesAsync で書く（API の PUT と同じ確かめ）。
//
//   bench make  <保存先> <名前空間> <1件のバイト数> [欄の数=4] [件数=全部]
//       宣言（数・選択肢・真偽の3欄に search、残りは文字の欄）を置き、商品ごとに1件のファイルがほぼ指定のバイト数になるよう値を書く
//   bench load  <保存先> <off|on> <none|search|all> <名前空間をカンマで|-> <検索の回数> <札>
//       1つの場面を測る（場面ごとにプロセスを起動し直す）。off＝商品の全件読み込みだけ（API オフの起動の芯）、
//       on＝それに QuerySnapshot.LoadAsync（sharesItemCache。ApiHost と同じ）を足す。
//       none/search/all は拡張データの持ち方の模型（まだ作っていないので模型）：none＝読まない、search＝search の欄の値だけを型付きで持つ、
//       all＝読んだ値を丸ごと持つ。検索の回数 > 0 なら、3つの名前空間の search の欄で絞る1回を測る
//   bench index <保存先> <札>
//       本物の読み込み（LoadSearchIndexAsync）の時間と、増えた管理ヒープ。冷えた読みを測るなら、OS の控えを空けた直後（再起動の直後）に1回目を回す
//   bench table <保存先>     表の欄の行の数ごとの、1件の大きさと確かめ（Apply）の時間
//   bench memo  <保存先>      メモ欄 64KB を書く・読む時間
//   bench batch <保存先> <名前空間> <1件のバイト数> <回数>
//       batch 200件を1回書く：確かめ（API の CheckEntry と同じく LoadValues＋Apply）と、書き込み（ChangeValuesAsync の中で Apply）を回数分
//
// 出力は1行の JSON（標準出力）。まとめて回すのは同じフォルダの run.ps1
using System.Diagnostics;
using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Chmonos.Query;

Console.OutputEncoding = System.Text.Encoding.UTF8;

if (args.Length < 2)
{
    Console.Error.WriteLine("使い方は Program.cs の頭");
    return 2;
}

var root = Guard(args[1]);
var store = new DataStore(new AppPaths(root));
switch (args[0])
{
    case "make": await Make(); break;
    case "load": await Load(); break;
    case "table": Table(); break;
    case "memo": await Memo(); break;
    case "batch": await Batch(); break;
    case "index": await Index(); break;
    default: Console.Error.WriteLine("知らない場面: " + args[0]); return 2;
}

return 0;

// perf20k 自身と、サンドボックスの外（本番を含む）には書かない
static string Guard(string path)
{
    var full = Path.GetFullPath(path).TrimEnd('\\', '/');
    var parent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Chmonos-sandboxes");
    if (!string.Equals(Path.GetDirectoryName(full), parent, StringComparison.OrdinalIgnoreCase)
        || string.Equals(Path.GetFileName(full), "perf20k", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException("作業用の写し（Chmonos-sandboxes の下・perf20k 以外）だけを使う: " + full);
    }

    return full;
}

static ExtensionSchemaFile SchemaOf(string ns, int fieldCount)
{
    var fields = new List<ExtensionField>
    {
        new() { Key = "score", Label = "点", Type = ExtensionFieldTypes.Number, Search = true },
        new() { Key = "grade", Label = "段", Type = ExtensionFieldTypes.Choice, Search = true,
                Options = [new() { Value = "a", Label = "A" }, new() { Value = "b", Label = "B" }, new() { Value = "c", Label = "C" }] },
        new() { Key = "ok", Label = "可", Type = ExtensionFieldTypes.Bool, Search = true },
    };
    for (var i = fields.Count; i < fieldCount; i++)
    {
        fields.Add(new() { Key = $"t{i:D2}", Label = $"文{i}", Type = ExtensionFieldTypes.Text });
    }

    return new ExtensionSchemaFile { Label = ns, Software = ns, Fields = fields };
}

// 商品ごとに決まった値（数は 0〜99・段は a/b/c・真偽は半々）。残りの文字の欄で、ファイルがほぼ bytes になるよう埋める
static Dictionary<string, JsonElement> ValuesOf(int index, ExtensionSchemaFile schema, int bytes)
{
    var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
    {
        ["score"] = JsonSerializer.SerializeToElement(index * 37 % 100),
        ["grade"] = JsonSerializer.SerializeToElement(((char)('a' + index % 3)).ToString()),
        ["ok"] = JsonSerializer.SerializeToElement(index % 2 == 0),
    };
    var texts = schema.Fields.Skip(3).ToList();
    foreach (var field in texts)
    {
        values[field.Key] = JsonSerializer.SerializeToElement("");
    }

    var empty = SizeOf(values);
    var per = Math.Max(0, (bytes - empty) / Math.Max(1, texts.Count));
    foreach (var field in texts)
    {
        values[field.Key] = JsonSerializer.SerializeToElement(new string((char)('a' + index % 26), per));
    }

    return values;
}

static int SizeOf(Dictionary<string, JsonElement> values)
    => JsonSerializer.SerializeToUtf8Bytes(new ExtensionValueFile { Values = values }, JsonStore.Options).Length;

async Task<List<string>> ItemIds()
    => [.. (await store.Items.LoadAllAsync()).Items.Select(item => item.Id).OrderBy(id => id, StringComparer.Ordinal)];

async Task Make()
{
    var ns = args[2];
    var bytes = int.Parse(args[3]);
    var fieldCount = args.Length > 4 ? int.Parse(args[4]) : 4;
    var ids = await ItemIds();
    if (args.Length > 5)
    {
        ids = [.. ids.Take(int.Parse(args[5]))];
    }

    var schema = SchemaOf(ns, fieldCount);
    await store.Extensions.ChangeSchemaAsync(ns, _ => schema);
    var sw = Stopwatch.StartNew();
    long fileBytes = 0;
    for (var i = 0; i < ids.Count; i++)
    {
        var input = ValuesOf(i, schema, bytes);
        var written = await store.Extensions.ChangeValuesAsync(ns, ExtensionTarget.Item(ids[i])!, (current, file) =>
        {
            var (values, problem) = ExtensionValues.Apply(current, file, input, replace: true);
            return problem is null ? new ExtensionValueFile { Values = values! } : throw new InvalidOperationException(problem.Message);
        });
        if (i == 0)
        {
            fileBytes = new FileInfo(store.Extensions.ValuePath(ns, ExtensionTarget.Item(ids[i])!)).Length;
        }
    }

    Emit(new() { ["mode"] = "make", ["ns"] = ns, ["count"] = ids.Count, ["fields"] = fieldCount, ["fileBytes"] = fileBytes, ["ms"] = sw.ElapsedMilliseconds });
}

async Task Load()
{
    var api = args[2] == "on";
    var hold = args[3];
    var namespaces = args[4] == "-" ? [] : args[4].Split(',');
    var passes = int.Parse(args[5]);
    var label = args[6];
    var rec = new Dictionary<string, object> { ["mode"] = "load", ["label"] = label, ["api"] = api, ["hold"] = hold, ["ns"] = args[4] };
    var total = Stopwatch.StartNew();

    var sw = Stopwatch.StartNew();
    var alloc0 = GC.GetTotalAllocatedBytes(true);
    var items = (await store.Items.LoadAllAsync()).Items;
    rec["itemsMs"] = sw.ElapsedMilliseconds;
    rec["items"] = items.Count;

    QuerySnapshot? snapshot = null;
    if (api)
    {
        sw.Restart();
        snapshot = await QuerySnapshot.LoadAsync(store, sharesItemCache: true);
        rec["snapshotMs"] = sw.ElapsedMilliseconds;
    }

    rec["baseAllocMB"] = Mb(GC.GetTotalAllocatedBytes(true) - alloc0);

    // 商品 ID は読み込んだ商品の文字を使い回す（ファイル名から作った文字を持ち続けない。作るならそうする筈）
    var idOf = items.ToDictionary(item => item.Id, item => item.Id, StringComparer.Ordinal);
    var held = new List<object>();
    var numbers = new Dictionary<string, Dictionary<string, double>>();
    var choices = new Dictionary<string, Dictionary<string, string>>();
    var bools = new Dictionary<string, Dictionary<string, bool>>();
    var files = 0;
    if (namespaces.Length > 0 && hold != "none")
    {
        sw.Restart();
        var alloc1 = GC.GetTotalAllocatedBytes(true);
        foreach (var ns in namespaces)
        {
            var schema = store.Extensions.LoadSchema(ns)!;
            var search = schema.Fields.Where(field => field.Search == true).ToList();
            var all = new Dictionary<string, ExtensionValueFile>(StringComparer.Ordinal);
            foreach (var field in search)
            {
                switch (field.Type)
                {
                    case ExtensionFieldTypes.Number: numbers[ns + "/" + field.Key] = new(StringComparer.Ordinal); break;
                    case ExtensionFieldTypes.Choice: choices[ns + "/" + field.Key] = new(StringComparer.Ordinal); break;
                    case ExtensionFieldTypes.Bool: bools[ns + "/" + field.Key] = new(StringComparer.Ordinal); break;
                }
            }

            // 選択肢の値は宣言の文字に寄せる（2万件ぶん同じ "a" を持たない）
            var optionText = search.SelectMany(field => field.Options ?? []).Select(option => option.Value).Distinct().ToDictionary(v => v, v => v);
            foreach (var target in store.Extensions.ValueTargets(ns))
            {
                if (target.Kind != ExtensionTarget.Items || !idOf.TryGetValue(target.Key, out var id) || store.Extensions.LoadValues(ns, target) is not { } file)
                {
                    continue;
                }

                files++;
                if (hold == "all")
                {
                    all[id] = file;
                    continue;
                }

                foreach (var field in search)
                {
                    if (!file.Values.TryGetValue(field.Key, out var value))
                    {
                        continue;
                    }

                    var key = ns + "/" + field.Key;
                    switch (field.Type)
                    {
                        case ExtensionFieldTypes.Number when value.ValueKind == JsonValueKind.Number: numbers[key][id] = value.GetDouble(); break;
                        case ExtensionFieldTypes.Choice when value.ValueKind == JsonValueKind.String:
                            var text = value.GetString()!;
                            choices[key][id] = optionText.TryGetValue(text, out var shared) ? shared : text;
                            break;
                        case ExtensionFieldTypes.Bool when value.ValueKind is JsonValueKind.True or JsonValueKind.False: bools[key][id] = value.GetBoolean(); break;
                    }
                }
            }

            held.Add(all);
        }

        rec["extMs"] = sw.ElapsedMilliseconds;
        rec["extAllocMB"] = Mb(GC.GetTotalAllocatedBytes(true) - alloc1);
        rec["files"] = files;
    }

    rec["loadMs"] = total.ElapsedMilliseconds;
    Settle(rec, "");

    if (passes > 0)
    {
        // 3つの名前空間に1つずつ条件（数の範囲・選択肢・真偽）。どれも search の欄なので、持ち方が search の時だけ意味がある
        var ns = namespaces;
        var hits = 0;
        var alloc2 = GC.GetTotalAllocatedBytes(true);
        var times = new List<double>();
        for (var p = 0; p < passes; p++)
        {
            sw.Restart();
            hits = 0;
            foreach (var item in items)
            {
                if (numbers.TryGetValue(ns[0] + "/score", out var s) && s.TryGetValue(item.Id, out var score) && score is >= 20 and <= 80
                    && choices.TryGetValue(ns[Math.Min(1, ns.Length - 1)] + "/grade", out var g) && g.TryGetValue(item.Id, out var grade) && grade == "b"
                    && bools.TryGetValue(ns[^1] + "/ok", out var b) && b.TryGetValue(item.Id, out var ok) && ok)
                {
                    hits++;
                }
            }

            times.Add(sw.Elapsed.TotalMilliseconds);
        }

        rec["searchHits"] = hits;
        rec["searchFirstMs"] = Math.Round(times[0], 2);
        rec["searchMedianMs"] = Math.Round(times.Skip(1).DefaultIfEmpty(times[0]).Order().ElementAt(Math.Max(0, (times.Count - 1) / 2 - 0)), 2);
        rec["searchAllocKBPerPass"] = Math.Round((GC.GetTotalAllocatedBytes(true) - alloc2) / 1024.0 / passes, 1);
        Settle(rec, "after");
    }

    GC.KeepAlive(snapshot);
    GC.KeepAlive(held);
    GC.KeepAlive(numbers);
    GC.KeepAlive(choices);
    GC.KeepAlive(bools);
    Emit(rec);
}

// 本物の読み込み（ExtensionRepository.LoadSearchIndexAsync。アプリの起動が裏で走らせる物）を測る。
// 模型（load の search）と違い、宣言の全部の名前空間の search の欄を、付け先ごとに錠を取って読む
async Task Index()
{
    var label = args[2];
    var rec = new Dictionary<string, object> { ["mode"] = "index", ["label"] = label };
    var sw = Stopwatch.StartNew();
    var items = (await store.Items.LoadAllAsync()).Items;
    rec["itemsMs"] = sw.ElapsedMilliseconds;
    rec["items"] = items.Count;
    Settle(rec, "base");

    var alloc = GC.GetTotalAllocatedBytes(true);
    sw.Restart();
    await store.Extensions.LoadSearchIndexAsync();
    rec["indexMs"] = sw.ElapsedMilliseconds;
    rec["indexAllocMB"] = Mb(GC.GetTotalAllocatedBytes(true) - alloc);
    rec["namespaces"] = store.Extensions.SearchIndex.Current.Namespaces.Count;
    Settle(rec, "");
    GC.KeepAlive(items);
    Emit(rec);
}

// 生きている量：全部を集めて詰めた後の管理ヒープ。作業セット・専用は同じ時点の物（GC が OS へ返した後）
static void Settle(Dictionary<string, object> rec, string prefix)
{
    GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
    GC.WaitForPendingFinalizers();
    GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
    var p = Process.GetCurrentProcess();
    rec[prefix + "heapMB"] = Mb(GC.GetTotalMemory(false));
    rec[prefix + "wsMB"] = Mb(p.WorkingSet64);
    rec[prefix + "privMB"] = Mb(p.PrivateMemorySize64);
    rec[prefix + "peakWsMB"] = Mb(p.PeakWorkingSet64);
}

void Table()
{
    // 列1つ（数）と列3つ（数・短い文字・真偽）の表。書き方は保存と同じ字下げ付き
    var one = new ExtensionField
    {
        Key = "rows", Label = "表", Type = ExtensionFieldTypes.Table,
        Columns = [new() { Key = "n", Label = "数", Type = ExtensionFieldTypes.Number }],
    };
    var three = one with
    {
        Columns = [new() { Key = "n", Label = "数", Type = ExtensionFieldTypes.Number },
                   new() { Key = "s", Label = "名", Type = ExtensionFieldTypes.Text },
                   new() { Key = "b", Label = "可", Type = ExtensionFieldTypes.Bool }],
    };
    foreach (var (name, field) in new[] { ("1列", one), ("3列", three) })
    {
        var schema = new ExtensionSchemaFile { Fields = [field] };
        foreach (var rows in new[] { 100, 200, 400, 500, 1000 })
        {
            var list = Enumerable.Range(0, rows).Select(i => field.Columns!.Count == 1
                ? (object)new { n = i }
                : new { n = i, s = "名前" + i, b = i % 2 == 0 }).ToList();
            var input = new Dictionary<string, JsonElement> { ["rows"] = JsonSerializer.SerializeToElement(list) };
            var bytes = SizeOf(input);
            var (values, problem) = ExtensionValues.Apply(schema, null, input, true);
            var sw = Stopwatch.StartNew();
            const int Rounds = 50;
            for (var r = 0; r < Rounds; r++)
            {
                ExtensionValues.Apply(schema, null, input, true);
            }

            Emit(new()
            {
                ["mode"] = "table", ["columns"] = name, ["rows"] = rows, ["bytes"] = bytes,
                ["accepted"] = problem is null, ["problem"] = problem?.Code ?? "", ["applyMs"] = Math.Round(sw.Elapsed.TotalMilliseconds / Rounds, 3),
            });
        }
    }
}

async Task Memo()
{
    var ids = await ItemIds();
    const string Ns = "memobench";
    await store.Extensions.ChangeSchemaAsync(Ns, _ => SchemaOf(Ns, 4));
    var memo = JsonSerializer.SerializeToElement(new string('m', 64 * 1024 - 32));
    var write = new List<double>();
    var read = new List<double>();
    for (var i = 0; i < 50; i++)
    {
        var target = ExtensionTarget.Item(ids[i])!;
        var sw = Stopwatch.StartNew();
        await store.Extensions.ChangeMemoAsync(Ns, target, _ => new ExtensionMemoFile { Memo = memo });
        write.Add(sw.Elapsed.TotalMilliseconds);
        sw.Restart();
        store.Extensions.LoadMemo(Ns, target);
        read.Add(sw.Elapsed.TotalMilliseconds);
    }

    var size = new FileInfo(store.Extensions.MemoPath(Ns, ExtensionTarget.Item(ids[0])!)).Length;
    Emit(new()
    {
        ["mode"] = "memo", ["fileBytes"] = size, ["writeFirstMs"] = Math.Round(write[0], 2), ["writeMedianMs"] = Median(write.Skip(1)),
        ["readFirstMs"] = Math.Round(read[0], 2), ["readMedianMs"] = Median(read.Skip(1)),
    });
}

async Task Batch()
{
    var ns = args[2];
    var bytes = int.Parse(args[3]);
    var rounds = int.Parse(args[4]);
    var ids = await ItemIds();
    var schema = SchemaOf(ns, 4);
    await store.Extensions.ChangeSchemaAsync(ns, _ => schema);
    for (var r = 0; r < rounds; r++)
    {
        var entries = Enumerable.Range(r * 200, ExtensionLimits.BatchEntries)
            .Select(i => (Target: ExtensionTarget.Item(ids[i % ids.Count])!, Values: ValuesOf(i + r, schema, bytes))).ToList();
        var alloc = GC.GetTotalAllocatedBytes(true);
        var sw = Stopwatch.StartNew();
        // 確かめ（API の CheckEntry：在るか・今の値に重ねて大きさと型）
        foreach (var entry in entries)
        {
            if (!store.Extensions.TargetExists(entry.Target))
            {
                throw new InvalidOperationException("無い商品");
            }

            var (_, problem) = ExtensionValues.Apply(store.Extensions.LoadSchema(ns), store.Extensions.LoadValues(ns, entry.Target), entry.Values, replace: false);
            if (problem is not null)
            {
                throw new InvalidOperationException(problem.Message);
            }
        }

        var checkMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        foreach (var entry in entries)
        {
            await store.Extensions.ChangeValuesAsync(ns, entry.Target, (current, file) =>
            {
                if (!store.Extensions.TargetExists(entry.Target))
                {
                    return null;
                }

                var (values, problem) = ExtensionValues.Apply(current, file, entry.Values, replace: false);
                return problem is null ? new ExtensionValueFile { Values = values! } : null;
            }, changedBy: ns);
        }

        Emit(new()
        {
            ["mode"] = "batch", ["round"] = r, ["bytes"] = bytes, ["entries"] = entries.Count,
            ["checkMs"] = Math.Round(checkMs, 1), ["writeMs"] = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
            ["allocMB"] = Mb(GC.GetTotalAllocatedBytes(true) - alloc),
        });
    }
}

static double Median(IEnumerable<double> values)
{
    var list = values.Order().ToList();
    return list.Count == 0 ? 0 : Math.Round(list[list.Count / 2], 3);
}

static double Mb(long bytes) => Math.Round(bytes / 1048576.0, 1);

static void Emit(Dictionary<string, object> rec) => Console.WriteLine(JsonSerializer.Serialize(rec));

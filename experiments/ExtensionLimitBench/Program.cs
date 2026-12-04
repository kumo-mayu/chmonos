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
// 控え（キャッシュ）の試作（形は SearchCacheProto.cs の頭。控えは <保存先>/extension-search-cache/ に置く）：
//   bench cachemake   <保存先> <札>   全部の値のファイルを開いて控えを作り直す（列挙・読む・書くの時間）
//   bench cacheenum   <保存先> <札>   照らす列挙だけ（開かない）の時間。控えと合わない数 mismatch も出す
//   bench cacheread   <保存先> <札>   控えを信じて埋める（案 ii の起動）。時間とメモリ
//   bench cachecheck  <保存先> <札>   控えを列挙で照らし、違う物だけ開いて埋める（案 i の起動）。時間とメモリ
//   bench cacheverify <保存先>        本物の読み込みと cachecheck の結果が全部の商品・欄で同じか
//   bench cachedemo   <保存先>        softa の6件を外から変えて照らす見本（終わったら中身を戻し、softa の控えを作り直す）
//   温まった状態の比べは同じフォルダの run-cache.ps1
//
// 商品の全件読み込みの控え（Core の ItemLoadCache・<保存先>/items.cache）：
//   bench items      <保存先> <keep|drop> <札>  商品の全件読み込み1回（drop は先に控えを消す＝控えの無い起動）。時間・割り当て・残るヒープ。
//                                               読んだ後に控えを書き直す1回の時間・割り当て・大きさも出す（次の keep の回が使う）
//   bench itemverify <保存先>                   控えから戻した全商品と、ファイルから読んだ全商品を、同じ設定で書き出して比べる（違う件数 diff）
//
// 冷えた状態（再起動の直後）の測り方。OS の控えに載せないため、再起動の後は台のファイルを開く物を先に回さない：
//   再起動の前：dotnet build -c Release experiments/ExtensionLimitBench、bench cachemake <台> pre-reboot（全部開くので必ず前に）、
//              bench cacheenum <台> pre-reboot で mismatch 0 を見る。その後は台を触らない（アプリ・ほかの計測も）
//   再起動の後：ログオンして数分置き（起動直後の裏の処理が静まるまで）、ほかの重い処理を止めて、1つずつこの順に1回ずつ。
//   cacheenum は控えのファイルも読むので、再起動の後には回さない（控えが温まってしまう）：
//     1. bench cachecheck  <台> cold        案 i の冷えた起動。cacheReadMs＝冷えた控えの読み・enumMs＝冷えた列挙・totalMs＝全体。
//                                            reopened と missing が 0 でなければ台が変わっているので、この回は無効
//     2. bench index       <台> cold        冷えた全部の読み（値のファイルは1で開いていないので冷えたまま。比べる元。約3分）
//     3. bench cachecheck  <台> warm-after  温まった後の照らす起動（同じ回の比べ）
//   出力の行は results.jsonl に足す（& bench ... | Add-Content results.jsonl）。1の totalMs を2の indexMs と比べる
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
    case "cachemake": CacheMake(); break;
    case "cacheenum": CacheEnum(); break;
    case "cacheread": CacheFill(check: false); break;
    case "cachecheck": CacheFill(check: true); break;
    case "cacheverify": await CacheVerify(); break;
    case "cachedemo": await CacheDemo(); break;
    case "items": await ItemsLoad(); break;
    case "itemverify": await ItemVerify(); break;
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

// 商品の全件読み込み1回と、控え（ItemLoadCache）を書き直す1回
async Task ItemsLoad()
{
    var mode = args[2];
    var rec = new Dictionary<string, object> { ["mode"] = "items", ["cache"] = mode, ["label"] = args[3] };
    var cacheFile = store.Paths.ItemLoadCacheFile;
    if (mode == "drop" && File.Exists(cacheFile))
    {
        File.Delete(cacheFile);
    }

    rec["cacheKBBefore"] = File.Exists(cacheFile) ? new FileInfo(cacheFile).Length / 1024 : 0;
    Settle(rec, "start");
    var alloc = GC.GetTotalAllocatedBytes(true);
    var sw = Stopwatch.StartNew();
    var items = (await store.Items.LoadAllAsync()).Items;
    rec["itemsMs"] = sw.ElapsedMilliseconds;
    rec["items"] = items.Count;
    rec["itemsAllocMB"] = Mb(GC.GetTotalAllocatedBytes(true) - alloc);
    Settle(rec, "");

    // 30秒待ちの代わりに直に書き直す。「新しすぎる」項目で外れないよう、時計は先へ
    store.Items.UtcNow = () => DateTime.UtcNow.AddMinutes(1);
    alloc = GC.GetTotalAllocatedBytes(true);
    sw.Restart();
    await store.Items.RewriteLoadCacheAsync();
    rec["writeMs"] = sw.ElapsedMilliseconds;
    rec["writeAllocMB"] = Mb(GC.GetTotalAllocatedBytes(true) - alloc);
    rec["cacheKB"] = File.Exists(cacheFile) ? new FileInfo(cacheFile).Length / 1024 : 0;
    Settle(rec, "afterWrite");
    GC.KeepAlive(items);
    Emit(rec);
}

// 控えから戻した中身が、ファイルから読んだ中身と同じか（全商品を同じ設定で書き出して比べる）
async Task ItemVerify()
{
    if (!File.Exists(store.Paths.ItemLoadCacheFile))
    {
        throw new InvalidOperationException("先に bench items <保存先> keep で控えを作る");
    }

    var fromCache = (await store.Items.LoadAllAsync()).Items.ToDictionary(item => item.Id, StringComparer.Ordinal);
    var diff = 0;
    var files = 0;
    foreach (var path in Directory.EnumerateFiles(store.Paths.ItemsDir, "*.json"))
    {
        files++;
        var fromFile = await JsonStore.ReadAsync<ItemRecord>(path);
        var id = Path.GetFileNameWithoutExtension(path);
        if (fromFile is null || !fromCache.TryGetValue(id, out var cached)
            || JsonSerializer.Serialize(fromFile, JsonStore.Options) != JsonSerializer.Serialize(cached, JsonStore.Options))
        {
            diff++;
        }
    }

    Emit(new Dictionary<string, object> { ["mode"] = "itemverify", ["files"] = files, ["cached"] = fromCache.Count, ["diff"] = diff });
}

// ---- 控え（キャッシュ）の試作。形と照らし方は SearchCacheProto.cs の頭 ----

// 全部の名前空間の控えを作り直す（全部のファイルを開く。冷えた読みを測る回では、再起動の前に済ませておく）
void CacheMake()
{
    var rec = new Dictionary<string, object> { ["mode"] = "cachemake", ["label"] = args[2] };
    long enumMs = 0, readMs = 0, writeMs = 0, bytes = 0, files = 0;
    foreach (var (ns, schema) in store.Extensions.LoadAllSchemas())
    {
        var (cache, e, r) = SearchCacheProto.Build(store.Extensions, ns, schema);
        var sw = Stopwatch.StartNew();
        bytes += SearchCacheProto.Write(root, ns, cache);
        writeMs += sw.ElapsedMilliseconds;
        enumMs += e;
        readMs += r;
        files += cache.Ids.Count;
    }

    rec["files"] = files;
    rec["enumMs"] = enumMs;
    rec["readMs"] = readMs;
    rec["writeMs"] = writeMs;
    rec["cacheKB"] = bytes / 1024;
    Emit(rec);
}

// 照らす列挙だけ（開かない）。時間の外で控えと比べ、合わない数を出す（0 でなければ台が変わっている＝冷えた回は無効）
void CacheEnum()
{
    var rec = new Dictionary<string, object> { ["mode"] = "cacheenum", ["label"] = args[2] };
    var schemas = store.Extensions.LoadAllSchemas();
    var sw = Stopwatch.StartNew();
    var all = schemas.Select(pair => (pair.Namespace, Stamps: SearchCacheProto.Enumerate(store.Extensions, pair.Namespace))).ToList();
    rec["enumMs"] = sw.ElapsedMilliseconds;
    rec["files"] = all.Sum(pair => pair.Stamps.Count);
    var mismatch = 0;
    foreach (var (ns, stamps) in all)
    {
        var cache = SearchCacheProto.Read(root, ns);
        var cached = new Dictionary<string, SearchCacheProto.Stamp>(StringComparer.Ordinal);
        for (var i = 0; i < (cache?.Ids.Count ?? 0); i++)
        {
            cached[cache!.Ids[i]] = new(cache.Lengths[i], cache.Ticks[i]);
        }

        mismatch += stamps.Count(pair => !cached.TryGetValue(pair.Key, out var c) || c != pair.Value) + cached.Keys.Count(id => !stamps.ContainsKey(id));
    }

    rec["mismatch"] = mismatch;
    Emit(rec);
}

// 控えから埋める。check=false は照らさずに信じる（案 ii の起動）、true は列挙で照らして違う物だけ開く（案 i の起動）
void CacheFill(bool check)
{
    var rec = new Dictionary<string, object> { ["mode"] = check ? "cachecheck" : "cacheread", ["label"] = args[2] };
    Settle(rec, "base");
    var alloc = GC.GetTotalAllocatedBytes(true);
    var total = Stopwatch.StartNew();
    var sw = Stopwatch.StartNew();
    var schemas = store.Extensions.LoadAllSchemas();
    rec["schemaMs"] = sw.ElapsedMilliseconds;
    long readMs = 0, enumMs = 0, fillMs = 0;
    var held = new List<SearchCacheProto.Filled>();
    foreach (var (ns, schema) in schemas)
    {
        sw.Restart();
        var cache = SearchCacheProto.Read(root, ns);
        readMs += sw.ElapsedMilliseconds;
        sw.Restart();
        var stamps = check ? SearchCacheProto.Enumerate(store.Extensions, ns) : null;
        enumMs += sw.ElapsedMilliseconds;
        sw.Restart();
        held.Add(SearchCacheProto.Fill(store.Extensions, ns, schema, cache, stamps));
        // 解いた控えと日時の控えを放す（最後の名前空間の分がメモリの測りに残らないように）
        cache = null;
        stamps = null;
        fillMs += sw.ElapsedMilliseconds;
    }

    rec["totalMs"] = total.ElapsedMilliseconds;
    rec["cacheReadMs"] = readMs;
    rec["enumMs"] = enumMs;
    rec["fillMs"] = fillMs;
    rec["fromCache"] = held.Sum(f => f.FromCache);
    rec["reopened"] = held.Sum(f => f.Reopened);
    rec["missing"] = held.Sum(f => f.Missing);
    rec["allocMB"] = Mb(GC.GetTotalAllocatedBytes(true) - alloc);
    Settle(rec, "");
    rec["addedHeapMB"] = Math.Round((double)rec["heapMB"] - (double)rec["baseheapMB"], 1);

    // 本物の索引と比べる量：欄の値と入力済みだけを残す（日時の控えなど、試作が持つほかの物を除く）
    var onlyValues = held.Select(f => (f.Values, f.Inputs)).ToList();
    held.Clear();

    // 控えのファイルの読みは大きな配列（LOH）を使う。LOH は既定では詰めないので、空いた所が残る量に見えないよう、この1回だけ詰める
    System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
    Settle(rec, "values");
    rec["valuesHeapMB"] = Math.Round((double)rec["valuesheapMB"] - (double)rec["baseheapMB"], 1);
    GC.KeepAlive(onlyValues);
    Emit(rec);
}

// 正しさ：本物の読み込み（LoadSearchIndexAsync）と、控えを照らして埋めた物が、全部の商品・欄で同じか
async Task CacheVerify()
{
    var rec = new Dictionary<string, object> { ["mode"] = "cacheverify" };
    await store.Extensions.LoadSearchIndexAsync();
    var notes = new List<string>();
    var bad = 0;
    var reopened = 0;
    foreach (var (ns, schema) in store.Extensions.LoadAllSchemas())
    {
        var filled = SearchCacheProto.Fill(store.Extensions, ns, schema, SearchCacheProto.Read(root, ns), SearchCacheProto.Enumerate(store.Extensions, ns));
        reopened += filled.Reopened;
        bad += SearchCacheProto.Diff(store.Extensions.SearchIndex.Current.Namespaces[ns], filled, notes);
    }

    rec["reopened"] = reopened;
    rec["mismatch"] = bad;
    rec["notes"] = notes;
    Emit(rec);
}

// 正しさの見本：控えを作った後に、アプリの外・控えを直さない書き込みでファイルを変え、照らした結果を本物の読みと比べる。
// 終わったら全部のファイルを元の中身に戻し、控えを作り直す（台は元の値に戻るが、戻したファイルの日時は新しくなる）
async Task CacheDemo()
{
    const string Ns = "softa";
    var schema = store.Extensions.LoadSchema(Ns)!;
    var ids = SearchCacheProto.Enumerate(store.Extensions, Ns).Keys.Order(StringComparer.Ordinal).ToList();
    string PathOf(string id) => store.Extensions.ValuePath(Ns, ExtensionTarget.Item(id)!);
    int ScoreOf(string id) => store.Extensions.LoadValues(Ns, ExtensionTarget.Item(id)!)!.Values["score"].GetInt32();

    // 役：A＝控えを直さずに書いた（落ちた時と同じ）・B＝控えの後に増えた・C＝消えた・D＝中身は同じで日時だけ戻した・
    // E＝写しから戻した（控えは新しい値・ファイルは古い中身と古い日時）・F＝穴（大きさも日時も同じで中身だけ違う）
    var a = ids[0]; var b = ids[1]; var c = ids[2]; var d = ids[3]; var e = ids[4];
    var f = ids.Skip(5).First(id => ScoreOf(id) is >= 10 and <= 88);
    var roles = new Dictionary<string, string> { [a] = "A", [b] = "B", [c] = "C", [d] = "D", [e] = "E", [f] = "F" };
    var original = roles.Keys.ToDictionary(id => id, id => (Bytes: File.ReadAllBytes(PathOf(id)), Time: File.GetLastWriteTimeUtc(PathOf(id))));

    async Task SetScore(string id, int score) => await store.Extensions.ChangeValuesAsync(Ns, ExtensionTarget.Item(id)!, (_, file) =>
        file! with { Values = new(file.Values, StringComparer.Ordinal) { ["score"] = JsonSerializer.SerializeToElement(score) } });

    var rec = new Dictionary<string, object> { ["mode"] = "cachedemo" };
    try
    {
        await SetScore(e, 1);      // E の新しい値（控えはこれを持つ）
        File.Delete(PathOf(b));    // B は控えに無い
        var (cache, _, _) = SearchCacheProto.Build(store.Extensions, Ns, schema);
        SearchCacheProto.Write(root, Ns, cache);

        File.WriteAllBytes(PathOf(b), original[b].Bytes);
        await SetScore(a, 2);
        File.Delete(PathOf(c));
        File.SetLastWriteTimeUtc(PathOf(d), original[d].Time.AddHours(-1));
        File.WriteAllBytes(PathOf(e), original[e].Bytes);
        File.SetLastWriteTimeUtc(PathOf(e), original[e].Time);
        var fTime = File.GetLastWriteTimeUtc(PathOf(f));
        var fText = System.Text.Encoding.UTF8.GetString(original[f].Bytes);
        var fScore = ScoreOf(f);
        File.WriteAllText(PathOf(f), fText.Replace($"\"score\": {fScore},", $"\"score\": {fScore + 11},"), new System.Text.UTF8Encoding(false));
        File.SetLastWriteTimeUtc(PathOf(f), fTime);
        rec["fSameLength"] = new FileInfo(PathOf(f)).Length == original[f].Bytes.Length;

        var filled = SearchCacheProto.Fill(store.Extensions, Ns, schema, SearchCacheProto.Read(root, Ns), SearchCacheProto.Enumerate(store.Extensions, Ns));
        rec["reopened"] = filled.ReopenedIds.Select(id => roles.GetValueOrDefault(id, id)).Order().ToList();
        rec["missing"] = filled.Missing;

        // 本物は別の置き場の口で読む（この置き場の口は書き込みに使ったので、読み込みを1回だけにしない）
        var fresh = new DataStore(new AppPaths(root));
        await fresh.Extensions.LoadSearchIndexAsync();
        var notes = new List<string>();
        rec["mismatch"] = SearchCacheProto.Diff(fresh.Extensions.SearchIndex.Current.Namespaces[Ns], filled, notes);
        rec["notes"] = notes.Select(note => roles.Aggregate(note, (text, pair) => text.Replace(pair.Key, pair.Value))).ToList();
    }
    finally
    {
        foreach (var (id, saved) in original)
        {
            File.WriteAllBytes(PathOf(id), saved.Bytes);
        }

        var (cache, _, _) = SearchCacheProto.Build(store.Extensions, Ns, schema);
        SearchCacheProto.Write(root, Ns, cache);
    }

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

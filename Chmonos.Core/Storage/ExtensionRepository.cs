using Chmonos.Core.Models;

namespace Chmonos.Core.Storage;

/// <summary>
/// 外のソフトの情報（拡張データ）の置き場（保存先の <c>extensions/</c>。docs/spec/local-api-extensions.md「置き場」）。
///
/// 形：<c>extensions/&lt;名前空間&gt;/schema.json</c>（宣言）。値は付け先ごとに1ファイル（<see cref="ExtensionValueFile"/>）。
/// 商品の JSON に入れないのは、古い版（v1.0.0）が商品を保存すると知らない欄が消えるため・ソフトの書き込みが編集画面とぶつからないため（spec）。
///
/// **錠は置き場全体で1本。**値の確かめは今の宣言に当てるので、宣言の置き換えと値の書き込みが重なると、
/// 外した直後の欄へ値を書けたり、型を変えた欄に古い型の値が残ったりする。書き込みは小さなファイル1つで数 ms なので、1本で待たせても困らない
/// </summary>
public sealed partial class ExtensionRepository(AppPaths paths)
{
    public const string SchemaFileName = "schema.json";

    private readonly SemaphoreSlim _gate = new(1, 1);

    public string Root => paths.ExtensionsDir;

    /// <summary>
    /// 値が変わった（書いた・消した・付け先に付いて移した）。API が受けて変化の知らせに流す（spec「誰が読めるか」。ユーザ判断 2026-11-29）。
    /// 知らせを置き場から出すのは、画面からの書き込みと移す処理（止まった操作の続きを含む）を1か所で拾うため。
    /// **錠を放した後に呼ぶが、商品の錠の中からは呼ばれ得る**（商品 ID の付け替えは商品の錠の中で移す）。受け手は重い処理をしない
    /// </summary>
    public event Action<ExtensionValueChange>? ValuesChanged;

    /// <summary>名前空間のフォルダ。名前は決まりを通った物だけ受ける（フォルダの名前になるので、外へ出る名前を作らない）。</summary>
    public string NamespaceDir(string ns)
        => ExtensionNamespace.IsValid(ns)
            ? Path.Combine(Root, ns)
            : throw new ArgumentException($"名前空間の形が合いません: {ns}", nameof(ns));

    public string SchemaPath(string ns) => Path.Combine(NamespaceDir(ns), SchemaFileName);

    /// <summary>宣言（まだ無ければ null）。</summary>
    public ExtensionSchemaFile? LoadSchema(string ns)
    {
        var path = SchemaPath(ns);
        return File.Exists(path) ? Normalized(ReadStored<ExtensionSchemaFile>(path, ns, ExtensionFileUnreadableException.SchemaKind)) : null;
    }

    /// <summary>
    /// 保存したファイルを読む。読めない JSON は <see cref="ExtensionFileUnreadableException"/> にして、送られた体の誤りと分ける
    /// （API の受け口が JSON の誤りを全部「送られた JSON が読めません」の 400 にしていたので、保存したファイルが壊れた時に
    /// 送り手が自分の体を疑い、宣言し直しても直らなかった）。JsonException の子なので、今の JSON の誤りの受け方はそのまま効く
    /// </summary>
    private static T? ReadStored<T>(string path, string ns, string kind) where T : class
    {
        try
        {
            return JsonStore.Read<T>(path);
        }
        catch (System.Text.Json.JsonException exception) when (exception is not ExtensionFileUnreadableException)
        {
            throw new ExtensionFileUnreadableException(ns, kind, exception);
        }
    }

    /// <summary>
    /// 宣言のある名前空間を全部（名前の順）。名前の決まりに合わないフォルダ（手で作った物）と、読めない宣言は飛ばす
    /// （1つの壊れた宣言で、ほかのソフトの宣言まで読めなくしない）
    /// </summary>
    public IReadOnlyList<(string Namespace, ExtensionSchemaFile Schema)> LoadAllSchemas()
    {
        if (!Directory.Exists(Root))
        {
            return [];
        }

        var result = new List<(string, ExtensionSchemaFile)>();
        foreach (var directory in Directory.EnumerateDirectories(Root).Order(StringComparer.Ordinal))
        {
            var ns = Path.GetFileName(directory);
            if (!ExtensionNamespace.IsValid(ns))
            {
                continue;
            }

            try
            {
                if (LoadSchema(ns) is { } schema)
                {
                    result.Add((ns, schema));
                }
            }
            catch (Exception exception) when (exception is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
            {
                Diagnostics.AppLog.Error($"ソフトの情報の宣言を読む（{ns}）", exception);
            }
        }

        return result;
    }

    /// <summary>
    /// 錠の中で今の宣言に変え方を当てて書く。変え方が null を返したら書かない。書いた宣言（書かなければ null）を返す
    /// </summary>
    /// <param name="replaceUnreadable">
    /// 今の宣言が読めない時に、無い物として変え方を当てる（宣言の丸ごとの置き換えだけ。ユーザ判断 2026-12-04：
    /// 読めない宣言のままだと宣言し直しても直らない）。欄を消す印の付け外しは今の宣言に当てる物なので、読めなければ止める
    /// </param>
    public async Task<ExtensionSchemaFile?> ChangeSchemaAsync(
        string ns, Func<ExtensionSchemaFile?, ExtensionSchemaFile?> change, CancellationToken cancellationToken = default, bool replaceUnreadable = false)
    {
        ExtensionSchemaFile? written = null;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            ExtensionSchemaFile? current;
            try
            {
                current = LoadSchema(ns);
            }
            catch (ExtensionFileUnreadableException unreadable) when (replaceUnreadable)
            {
                Diagnostics.AppLog.Error($"ソフトの情報の宣言を読む（{ns}。読めないので置き換える）", unreadable);
                current = null;
            }

            if (change(current) is not { } updated)
            {
                return null;
            }

            Directory.CreateDirectory(NamespaceDir(ns));
            await JsonStore.WriteAsync(SchemaPath(ns), updated, cancellationToken);
            IndexSchema(ns, updated);
            written = updated;
            return updated;
        }
        finally
        {
            _gate.Release();

            // search を外した欄・表示名を変えた欄は読み込みが走らず、読み終えた知らせも来ない。画面が古い欄を出し続けないよう、
            // 錠を放してから知らせる（付けた欄は「読み込んでいます」に変わり、読み終えた時にもう1度来る）
            if (written is not null && SearchIndex.Started)
            {
                SearchIndex.RaiseLoaded();
            }
        }
    }

    /// <summary>
    /// 値のファイル（<c>&lt;名前空間&gt;/&lt;付け先&gt;/&lt;鍵&gt;.json</c>、全体は <c>&lt;名前空間&gt;/global.json</c>）。
    /// 鍵は <see cref="ExtensionTarget"/> の決まりを通った物だけなので外へ出ないが、念のため置き場の中かも見る
    /// </summary>
    public string ValuePath(string ns, ExtensionTarget target) => FileOf(ns, target, ".json");

    /// <summary>
    /// メモ欄のファイル（値の横の <c>&lt;鍵&gt;.memo.json</c>）。値と分けるのは、検索の欄を読むたびに大きなメモまで読まないため・
    /// 値とメモの ETag を別にするため（片方を書いても、もう片方の If-Match が外れない）
    /// </summary>
    public string MemoPath(string ns, ExtensionTarget target) => FileOf(ns, target, ".memo.json");

    private string FileOf(string ns, ExtensionTarget target, string suffix)
    {
        var path = target.Kind == ExtensionTarget.GlobalKind
            ? Path.Combine(NamespaceDir(ns), target.Key + suffix)
            : Path.Combine(NamespaceDir(ns), target.Kind, target.Key + suffix);
        StoreIds.EnsureInside(path, Root);
        return path;
    }

    /// <summary>値（無ければ null）。欠けた欄の並び（null）は空として受ける。</summary>
    public ExtensionValueFile? LoadValues(string ns, ExtensionTarget target)
    {
        var path = ValuePath(ns, target);
        return File.Exists(path) && ReadStored<ExtensionValueFile>(path, ns, ExtensionFileUnreadableException.ValuesKind) is { } file
            ? file with { Values = new Dictionary<string, System.Text.Json.JsonElement>(file.Values ?? [], StringComparer.Ordinal) }
            : null;
    }

    /// <summary>メモ欄（無ければ null）。</summary>
    public ExtensionMemoFile? LoadMemo(string ns, ExtensionTarget target)
    {
        var path = MemoPath(ns, target);
        return File.Exists(path) ? ReadStored<ExtensionMemoFile>(path, ns, ExtensionFileUnreadableException.MemoKind) : null;
    }

    /// <summary>
    /// 商品・改変が今も在るか（記録のファイルで見る）。値を書く時に錠の中で呼ぶ：消す側は記録を消してから同じ錠で値を消すので、
    /// どちらが先でも、消えた商品に値が残らない（<see cref="DeleteTargetAsync"/>）。ファイル・ショップ・全体は写しで見るので、ここでは真
    /// </summary>
    public bool TargetExists(ExtensionTarget target) => target.Kind switch
    {
        ExtensionTarget.Items => File.Exists(paths.ItemFile(target.Key)),
        ExtensionTarget.Modifications => File.Exists(paths.ModificationFile(target.Key)),
        _ => true,
    };

    /// <summary>
    /// 錠の中で今の宣言と値に変え方を当てて書く。変え方が null を返したら書かない（null を返す）。
    /// 欄が1つも残らなければファイルを消す（空のファイルを溜めない）。書いた後の値を返す
    /// </summary>
    /// <param name="changedBy">
    /// 書いた側（<see cref="ExtensionWriters"/> か名前空間）。書けたら <see cref="ValuesChanged"/> で知らせる。null なら知らせない
    /// （欄を値ごと消す時の付け先ごとの書き込み：数千件で知らせの控えからあふれるので、宣言の知らせだけにする決まり。
    /// まとめて書く口：同じ理由で、口が付け先の種類ごとに1件にまとめて流す。試験の下ごしらえも）
    /// </param>
    public async Task<ExtensionValueFile?> ChangeValuesAsync(
        string ns,
        ExtensionTarget target,
        Func<ExtensionSchemaFile?, ExtensionValueFile?, ExtensionValueFile?> change,
        CancellationToken cancellationToken = default,
        string? changedBy = null)
    {
        ExtensionValueFile? written;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (change(LoadSchema(ns), LoadValues(ns, target)) is not { } updated)
            {
                return null;
            }

            var path = ValuePath(ns, target);
            if (updated.Values.Count == 0)
            {
                await DeleteFilesAsync([path], cancellationToken);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await JsonStore.WriteAsync(path, updated, cancellationToken);
            }

            IndexValues(ns, target, updated);
            written = updated;
        }
        finally
        {
            _gate.Release();
        }

        // 錠を放してから知らせる（受け手が置き場を読んでも待ち合わない）
        if (changedBy is not null)
        {
            ValuesChanged?.Invoke(new ExtensionValueChange(ns, target, changedBy));
        }

        return written;
    }

    /// <summary>メモ欄を錠の中で変える。<see cref="ExtensionMemoFile.Memo"/> が null ならファイルを消す。変え方が null を返したら書かない。</summary>
    public async Task<ExtensionMemoFile?> ChangeMemoAsync(
        string ns,
        ExtensionTarget target,
        Func<ExtensionMemoFile?, ExtensionMemoFile?> change,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (change(LoadMemo(ns, target)) is not { } updated)
            {
                return null;
            }

            var path = MemoPath(ns, target);
            if (updated.Memo is null or { ValueKind: System.Text.Json.JsonValueKind.Null })
            {
                await DeleteFilesAsync([path], cancellationToken);
                return updated with { Memo = null };
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await JsonStore.WriteAsync(path, updated, cancellationToken);
            return updated;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 付け先が消えた（商品・改変を外した）時に、全部の名前空間からその値とメモを消す（spec「付け先の変化」）。
    /// 呼ぶのは消す側の錠の中で、**保存先の門（<see cref="StoreWriteGate"/>）に数えられていない所から**。門の中から呼ぶと、
    /// この錠を持って門を待つ書き込みと待ち合う（錠の順は「商品・改変の錠 → この錠 → 門」）
    /// </summary>
    public async Task DeleteTargetAsync(ExtensionTarget target, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var files = Namespaces().SelectMany(ns => new[] { ValuePath(ns, target), MemoPath(ns, target) }).Where(File.Exists).ToList();
            try
            {
                await DeleteFilesAsync(files, cancellationToken);
            }
            finally
            {
                // 途中で止まっても、消せた分と残った分のとおりに持つ（残った値はファイルを読み直して入れる）
                IndexReread(target);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 付け先の鍵が変わった（商品 ID の付け替え・統合）時に、名前空間ごとに値とメモを移す（spec「付け先の変化」）。
    /// 移す先に値かメモが1つでもあれば移す先の組を残して元を消し、無ければ元の組を移す（属性の「移す先に1つでも付いていれば移す先の組」と同じ）。
    /// 値とメモを組で扱うのは、メモがソフトの同期の印など値と対の物を持つため（片方だけ移すと食い違う）。
    /// 何回当てても同じ結果になる（止まった付け替えの続きでも呼ぶ）。ただし「移す先に値だけ・元にメモ欄だけ」は、
    /// 値を移した後・メモ欄を移す前に止まった続きと見て、残ったメモ欄を移す（移す先を残す扱いにしない）
    /// </summary>
    /// <param name="keepSourceOnConflict">
    /// 真なら、移す先を残した名前空間の元の組を消さずに残す（ショップの鍵の付け替え。ユーザ判断 2026-11-28「A」：
    /// 手元のショップの鍵は商品が無くなっても人の入力を消さない）。商品 ID の付け替えは偽のまま（元の商品ごと消えるので残しても届かない）
    /// </param>
    /// <returns>移す先を残した（元を移さなかった）名前空間。</returns>
    public async Task<IReadOnlyList<string>> MoveTargetAsync(
        ExtensionTarget from,
        ExtensionTarget to,
        CancellationToken cancellationToken = default,
        bool keepSourceOnConflict = false)
    {
        var kept = new List<string>();
        if (from == to)
        {
            return kept;
        }

        // 値が変わった付け先（知らせる物）。メモ欄だけ動いた物は入れない（メモ欄は知らせに流さない）
        var changed = new List<ExtensionValueChange>();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var moved = new List<string>();
            try
            {
                using (await StoreWriteGate.EnterAsync(cancellationToken))
                {
                    foreach (var ns in Namespaces())
                    {
                        var pairs = new[] { (ValuePath(ns, from), ValuePath(ns, to)), (MemoPath(ns, from), MemoPath(ns, to)) };
                        if (!pairs.Any(pair => File.Exists(pair.Item1)))
                        {
                            continue;
                        }

                        // 値→メモ欄の順に1つずつ移すので、間で止まると「先に値だけ・元にメモ欄だけ」が残る。これを本当の重なりと
                        // 取り違えると、続きで元のメモ欄（同期の印など。戻せない）を消してしまう（Codex の点検 2026-12-01 の 1）。
                        // この形は続きと見て残りを移す。前からこの形だった（元はメモ欄だけ・先は値だけ）時も同じく移るが、
                        // 先にメモ欄が無いので上書きは起きず、失う物が無い。逆の形（先にメモ欄だけ・元に値だけ）は上の順では出来ないので入れない
                        var resumed = File.Exists(pairs[0].Item2) && !File.Exists(pairs[1].Item2)
                            && !File.Exists(pairs[0].Item1) && File.Exists(pairs[1].Item1);
                        if (resumed)
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(pairs[1].Item2)!);
                            File.Move(pairs[1].Item1, pairs[1].Item2);
                            // 止まった回は知らせ（下の Invoke）と消している途中の欄の落としに届いていないので、ここで流す
                            changed.Add(new ExtensionValueChange(ns, from, ExtensionWriters.Chmonos));
                            changed.Add(new ExtensionValueChange(ns, to, ExtensionWriters.Chmonos));
                            moved.Add(ns);
                            continue;
                        }

                        var keepTarget = pairs.Any(pair => File.Exists(pair.Item2));
                        if (keepTarget)
                        {
                            kept.Add(ns);
                            if (keepSourceOnConflict)
                            {
                                continue;
                            }
                        }

                        // 元の値は、移しても移す先を残して消しても無くなる。移す先が変わるのは移した時だけ（ユーザ判断 2026-11-29：元と先の両方を流す）
                        if (File.Exists(pairs[0].Item1))
                        {
                            changed.Add(new ExtensionValueChange(ns, from, ExtensionWriters.Chmonos));
                            if (!keepTarget)
                            {
                                changed.Add(new ExtensionValueChange(ns, to, ExtensionWriters.Chmonos));
                            }
                        }

                        foreach (var (source, destination) in pairs.Where(pair => File.Exists(pair.Item1)))
                        {
                            if (keepTarget)
                            {
                                File.Delete(source);
                            }
                            else
                            {
                                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                                File.Move(source, destination);
                                if (destination == ValuePath(ns, to))
                                {
                                    moved.Add(ns);
                                }
                            }
                        }
                    }
                }

                // 値ごと消している途中の欄は、移した先でも落とす。消す側は始めた時のファイルを順に回るので、まだ回っていない元から
                // 回り終えた鍵へ移った値は、ここで落とさないと残る（門の外で書く：門を持ったまま門を待つと、運ぶ側と待ち合う）
                foreach (var ns in moved)
                {
                    await DropDeletingAsync(ns, to, cancellationToken);
                }
            }
            finally
            {
                // メモリに持つ値も、移した後のファイルのとおりに（元は消え、先は移した値か先に残した値）。
                // 途中で止まっても、移せた分と残った分のとおりに持つ（DeleteTargetAsync と同じ）
                IndexReread(from);
                IndexReread(to);
            }
        }
        finally
        {
            _gate.Release();

            // 途中で止まっても、それまでに移した名前空間は知らせる（ほかのソフトが古い値を持ち続けないように。
            // まだ移していない名前空間が混ざっても、受け手が読み直すだけで害は無い）
            foreach (var change in changed)
            {
                ValuesChanged?.Invoke(change);
            }
        }

        return kept;
    }

    /// <summary>
    /// 値のある付け先を全部（その名前空間の商品・改変・ファイル・ショップと全体）。ファイルの名前は付け先の決まりに通し、
    /// 形の外れた物（手で置いた物）とメモ欄（<c>.memo.json</c>）は拾わない
    /// </summary>
    public IReadOnlyList<ExtensionTarget> ValueTargets(string ns)
    {
        var result = new List<ExtensionTarget>();
        foreach (var (kind, make) in new (string, Func<string, ExtensionTarget?>)[]
                 {
                     (ExtensionTarget.Items, ExtensionTarget.Item),
                     (ExtensionTarget.Modifications, ExtensionTarget.Modification),
                     (ExtensionTarget.Files, ExtensionTarget.File),
                     (ExtensionTarget.Shops, ExtensionTarget.Shop),
                 })
        {
            result.AddRange(ValueTargetsOf(ns, kind, make));
        }

        if (File.Exists(ValuePath(ns, ExtensionTarget.Global)))
        {
            result.Add(ExtensionTarget.Global);
        }

        return result;
    }

    /// <summary>
    /// 値のある商品の ID（<c>GET /v1/extensions/{ns}/items</c>）。ファイルの名前だけで数え、中身は開かない（一覧の1回で何千件も読まない）。
    /// 並びは ID の文字の順（<see cref="StringComparer.Ordinal"/>）。メモ欄だけの商品は入れない
    /// </summary>
    public IReadOnlyList<string> ItemIdsWithValues(string ns)
        => [.. ValueTargetsOf(ns, ExtensionTarget.Items, ExtensionTarget.Item).Select(target => target.Key)];

    /// <summary>
    /// 値かメモ欄のどちらかのファイルがある商品の ID（ID の文字の順）。持ち主に残った値を見せる <c>?include=orphaned</c> だけが使う：
    /// メモ欄だけが残った商品も、持ち主が見つけて消せるように拾う。名前は値の一覧と同じく、形の外れた物を拾わない
    /// </summary>
    public IReadOnlyList<string> ItemIdsWithFiles(string ns)
    {
        var result = new SortedSet<string>(StringComparer.Ordinal);
        var folder = Path.Combine(NamespaceDir(ns), ExtensionTarget.Items);
        if (!Directory.Exists(folder))
        {
            return [];
        }

        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var memo = name.EndsWith(".memo", StringComparison.Ordinal);
            if (ExtensionTarget.Item(memo ? name[..^".memo".Length] : name) is { } target
                && (memo ? MemoPath(ns, target) : ValuePath(ns, target)) == file)
            {
                result.Add(target.Key);
            }
        }

        return [.. result];
    }

    /// <summary>
    /// 値のあるファイルの鍵（ハッシュ・大文字）を、名前空間1つ分まとめて（フォルダの名前を1回なめるだけ）。
    /// 商品ページのファイルの行の印は、行ごとにファイルを読まず、ここで「どのファイルに値があるか」を1回で集めてから出す。
    /// メモ欄だけのファイルは入れない（商品ページでメモ欄は読まない）
    /// </summary>
    public IReadOnlySet<string> FileKeysWithValues(string ns)
        => ValueTargetsOf(ns, ExtensionTarget.Files, ExtensionTarget.File).Select(target => target.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>値かメモ欄のファイルが在るか（写しに無い商品の値を持ち主に読ませる・消させる前の確かめ）。</summary>
    public bool HasFiles(string ns, ExtensionTarget target)
        => File.Exists(ValuePath(ns, target)) || File.Exists(MemoPath(ns, target));

    /// <summary>
    /// 付け先の種類1つの、値のファイルのある付け先（名前の順）。名前は付け先の決まりに通し、形の外れた物（手で置いた物）と
    /// メモ欄（<c>.memo.json</c>。名前が「鍵.memo」になり決まりに合わない）は拾わない
    /// </summary>
    private List<ExtensionTarget> ValueTargetsOf(string ns, string kind, Func<string, ExtensionTarget?> make)
    {
        var result = new List<ExtensionTarget>();
        var folder = Path.Combine(NamespaceDir(ns), kind);
        if (!Directory.Exists(folder))
        {
            return result;
        }

        foreach (var file in Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal))
        {
            // 作る関数は大小をそろえるので、そろえた名前が今のファイルの名前と同じ物だけ受ける（別の付け先の場所を指さない）
            if (make(Path.GetFileNameWithoutExtension(file)) is { } target && ValuePath(ns, target) == file)
            {
                result.Add(target);
            }
        }

        return result;
    }

    /// <summary>
    /// 名前空間の情報の量（設定の「つないでいるソフト」に出す）。件は値かメモ欄のファイルがある付け先の数、大きさはそのファイルの合計
    /// （宣言の <c>schema.json</c> は含めない：消す物ではない）。ファイルの名前と大きさだけを見て中身は開かない。
    /// 錠は取らない：画面に出す目安なので、書き込みの途中でも1件ずれる程度で足りる
    /// </summary>
    public ExtensionUsage Usage(string ns)
    {
        var targets = new HashSet<(string Kind, string Key)>();
        long bytes = 0;
        foreach (var (kind, file) in ValueFiles(ns))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            targets.Add((kind, name.EndsWith(".memo", StringComparison.Ordinal) ? name[..^".memo".Length] : name));
            try
            {
                bytes += new FileInfo(file).Length;
            }
            catch (IOException)
            {
                // 数えている間に消えた：ずれは目安の範囲
            }
        }

        return new ExtensionUsage(targets.Count, bytes);
    }

    /// <summary>名前空間の値とメモ欄のファイル（宣言は含めない）。付け先の種類（全体は global）と、ファイルのパス。</summary>
    private IEnumerable<(string Kind, string File)> ValueFiles(string ns)
    {
        var root = NamespaceDir(ns);
        if (!Directory.Exists(root))
        {
            yield break;
        }

        foreach (var file in Directory.EnumerateFiles(root, "*.json").Where(file => !string.Equals(Path.GetFileName(file), SchemaFileName, StringComparison.Ordinal)))
        {
            yield return (ExtensionTarget.GlobalKind, file);
        }

        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
            {
                yield return (Path.GetFileName(folder), file);
            }
        }
    }

    /// <summary>
    /// 名前空間の値とメモ欄を全部消す（設定の「情報を消す」。宣言は残す：宣言は欄の決まりで値ではなく、ソフトが次に書く時にそのまま使える）。
    /// 値のあった付け先の種類ごとに1件、<see cref="ValuesChanged"/> を <paramref name="changedBy"/> で知らせる（鍵は <see cref="ExtensionValueChange.Keys"/>。
    /// 付け先ごとに流すと数千件で知らせの控えからあふれる。まとめて書く口と同じ形。メモ欄だけの付け先は知らせない：メモ欄は知らせに流さない決まり）。
    /// 錠の中で消し、知らせは錠を放した後。途中で止まっても、もう一度押せば残りを消す。値を消した付け先の数を返す
    /// </summary>
    public async Task<int> DeleteNamespaceValuesAsync(string ns, string changedBy, CancellationToken cancellationToken = default)
    {
        List<ExtensionTarget> changed;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            changed = [.. ValueTargets(ns)];
            await DeleteFilesAsync([.. ValueFiles(ns).Select(entry => entry.File)], cancellationToken);
            IndexCleared(ns);
        }
        finally
        {
            _gate.Release();
        }

        foreach (var group in changed.GroupBy(target => target.Kind, StringComparer.Ordinal))
        {
            ValuesChanged?.Invoke(new ExtensionValueChange(ns, group.First(), changedBy) { Keys = [.. group.Select(target => target.Key)] });
        }

        return changed.Count;
    }

    /// <summary>この名前空間に値かメモ欄が1つでもあるか（宣言だけなら false）。</summary>
    public bool HasValues(string ns) => ValueFiles(ns).Any();

    /// <summary>値かメモ欄が1つでもある名前空間（名前の順）。</summary>
    public IReadOnlyList<string> NamespacesWithValues()
        => [.. Namespaces().Order(StringComparer.Ordinal).Where(ns => ValueFiles(ns).Any())];

    /// <summary>試験だけが使う：消す側が付け先1つを消す直前に呼ぶ（その間に書き込み・付け替えを重ねるため）。</summary>
    internal Func<ExtensionTarget, Task>? BeforeFieldValueRemoved { get; set; }

    /// <summary>
    /// 欄を値ごと消す本体（spec「宣言を変えた時」の「値ごと消す」）。始めた記録 <paramref name="operationId"/> の印が宣言に無ければ何もしない
    /// （済んだ後に宣言し直して書いた値を、消せずに残った記録が消さないため。印が別の記録の物なら、その記録が消す）。
    /// 付け先ごとに錠を取り直す（全部を1回の錠で抱えると、その間ほかの値の書き込みと、商品を外す片付けが待たされる）。
    /// どの付け先も「錠の中の今の宣言に印があれば、その欄だけ外す」なので、何回当てても同じ結果になり、ほかの欄・メモ欄には触らない。
    /// 消し終えたら印を外す。消した付け先を返す
    /// </summary>
    public async Task<IReadOnlyList<ExtensionTarget>?> RemoveFieldAsync(string ns, string key, string operationId, CancellationToken cancellationToken = default)
    {
        if (!(LoadSchema(ns)?.Deleting ?? []).Any(entry => entry.Key == key && entry.OperationId == operationId))
        {
            return null;
        }

        var removed = new List<ExtensionTarget>();
        foreach (var target in ValueTargets(ns))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (BeforeFieldValueRemoved is { } hook)
            {
                await hook(target);
            }

            var changed = false;
            await ChangeValuesAsync(ns, target, (schema, current) =>
            {
                if (!Services.ExtensionSchemas.IsDeleting(schema, key) || current is null || !current.Values.ContainsKey(key))
                {
                    return null;
                }

                changed = true;
                var rest = new Dictionary<string, System.Text.Json.JsonElement>(current.Values, StringComparer.Ordinal);
                rest.Remove(key);
                return current with { Values = rest };
            }, cancellationToken);

            if (changed)
            {
                removed.Add(target);
            }
        }

        await ChangeSchemaAsync(ns, schema => Services.ExtensionSchemas.Unmark(schema, key, operationId), cancellationToken);
        return removed;
    }

    /// <summary>錠の中で、消している途中の欄の値を1つの付け先から落とす（移した直後）。</summary>
    private async Task DropDeletingAsync(string ns, ExtensionTarget target, CancellationToken cancellationToken)
    {
        var deleting = (LoadSchema(ns)?.Deleting ?? []).Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);
        if (deleting.Count == 0 || LoadValues(ns, target) is not { } file || !file.Values.Keys.Any(deleting.Contains))
        {
            return;
        }

        var rest = file.Values.Where(pair => !deleting.Contains(pair.Key)).ToDictionary(StringComparer.Ordinal);
        var path = ValuePath(ns, target);
        if (rest.Count == 0)
        {
            await DeleteFilesAsync([path], cancellationToken);
        }
        else
        {
            await JsonStore.WriteAsync(path, file with { Values = rest }, cancellationToken);
        }
    }

    /// <summary>決まりに合う名前空間のフォルダ（宣言が無くても値が残っていれば拾う）。</summary>
    private IEnumerable<string> Namespaces()
        => Directory.Exists(Root)
            ? Directory.EnumerateDirectories(Root).Select(Path.GetFileName).OfType<string>().Where(ExtensionNamespace.IsValid).ToList()
            : [];

    private static async Task DeleteFilesAsync(IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        if (!files.Any(File.Exists))
        {
            return;
        }

        using var writing = await StoreWriteGate.EnterAsync(cancellationToken);
        foreach (var file in files.Where(File.Exists))
        {
            File.Delete(file);
        }
    }

    /// <summary>手で書いた宣言の欠けた並び（null）を空として受ける。</summary>
    private static ExtensionSchemaFile? Normalized(ExtensionSchemaFile? schema)
        => schema is null
            ? null
            : schema with
            {
                Label = schema.Label ?? string.Empty,
                Software = schema.Software ?? string.Empty,
                Fields = (schema.Fields ?? []).Where(field => field is not null).ToList(),
                Hidden = (schema.Hidden ?? []).Where(field => field is not null).ToList(),

                // 空なら書き出さない（消している途中の欄が無い宣言に、空の並びを残さない）
                Deleting = schema.Deleting?.Where(entry => entry is not null).ToList() is { Count: > 0 } deleting ? deleting : null,
            };
}

/// <summary>
/// 保存したソフトの情報のファイル（宣言・値・メモ欄）が JSON として読めない。送られた体の誤りと分けて答えるための型
/// （API は 500 <c>extensionFileUnreadable</c>。docs/spec/local-api-extensions-api.md「保存したファイルが読めない時」）。
/// 今の JSON の誤りを受ける所（宣言の一覧で飛ばす・欄を消す途中で止まる）がそのまま受けるよう、JsonException の子にする
/// </summary>
public sealed class ExtensionFileUnreadableException(string ns, string kind, Exception inner)
    : System.Text.Json.JsonException($"保存したソフトの情報のファイルが読めません（{ns}・{kind}）。", inner)
{
    public const string SchemaKind = "schema";
    public const string ValuesKind = "values";
    public const string MemoKind = "memo";

    public string Namespace { get; } = ns;

    /// <summary>どのファイルか（<see cref="SchemaKind"/>・<see cref="ValuesKind"/>・<see cref="MemoKind"/>）。</summary>
    public string Kind { get; } = kind;
}

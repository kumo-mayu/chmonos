using System.Text.Json;
using Chmonos.Core.Services;

namespace Chmonos.Core.Storage;

/// <summary><c>unitypackages/&lt;ハッシュ&gt;.json</c> の中身。</summary>
public sealed class UnityPackagePathsFile
{
    /// <summary>
    /// zip の中の場所 → その unitypackage の中身（GUID → Unity 上のパス。<c>Assets/FUKA/…</c> のまま）。
    ///
    /// **GUID を鍵にする。**unitypackage の tar はアセットごとに <c>&lt;GUID&gt;/pathname</c> を持つので、1つの物の中で GUID は重ならない
    /// （パスは壊れた物では重なり得る）。1行が「GUID: パス」になり、千本を超える物でも開いて読める長さに収まる。
    /// GUID は、利用者がプロジェクトの中でフォルダを移した・名前を変えた物を見つけるのに使う（<see cref="UnityProjectGuids"/>）。
    /// </summary>
    public Dictionary<string, Dictionary<string, string>> Packages { get; init; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 変換ツールのプロファイルの <c>avatar_data_{slug}.json</c> から読んだ物（slug → 名前・FBX の場所。docs/spec/conversion.md「データの形」）。
    /// 中身から決まるので古くならない。読んでいない（プロファイルを含まない・まだ読んでいない）なら null で、書き出さない。
    /// 読んで何も無かったときは空（もう一度読まない）。
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, ProfileAvatarData>? Profiles { get; init; }
}

/// <summary>プロファイル1つの <c>avatar_data_{slug}.json</c> の欄のうち、つなぎ先を推すのに使う物。</summary>
public sealed record ProfileAvatarData
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    /// <summary>代表のアバターの FBX の場所（<c>Assets/…/X.fbx</c>）。持っているアバターの unitypackage の中身と照らす（推す手掛かり (b)）。</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? DefaultFbxPath { get; init; }
}

/// <summary>
/// unitypackage の中身の全部のパスと GUID の控え（ユーザ判断。GUID は に足した）。**鍵は zip のハッシュ**なので、控えが古くなることは無い
/// （中身が変われば別のハッシュ＝別の手元のファイル）。消しても、取り込みの裏か、使うときに zip を解き直すだけで壊れない。
///
/// 読めない控え（無い・壊れている）は、使うときに zip を解いて書き直す。控えは作り直せる写しなので、読めなくても壊れない。
/// </summary>
public sealed class UnityPackagePathStore(AppPaths paths)
{
    /// <summary>読める控えがあるか。読めない控えは無いのと同じ（読み直して書き直す）。</summary>
    /// <remarks>
    /// 鍵は商品の記録（手で直せる JSON）に書かれたハッシュからも来る。**ハッシュの形でない鍵では場所を組まない**
    /// （<see cref="StoreIds"/>）：読むは「無い」、書くは何もしない。控えは作り直せる写しなので、書かなくても壊れない
    /// </remarks>
    public bool Has(string hash) => StoreIds.IsPackageHash(hash) && File.Exists(paths.UnityPackageFile(hash)) && Load(hash) is not null;

    /// <summary>
    /// 新しいバージョンの Chmonos が書いた控えか。読めない控えは捨てて書き直すが、新しすぎる控えは
    /// 壊れているのではなく、このバージョンが知らない形なので、書き直すと新しいバージョンが入れた中身を消す。書かず、読み直しもしない
    /// </summary>
    public bool IsTooNew(string hash)
    {
        if (!StoreIds.IsPackageHash(hash))
        {
            return false;
        }

        var path = paths.UnityPackageFile(hash);
        try
        {
            return File.Exists(path) && StoreFormat.VersionOf(File.ReadAllBytes(path)) > StoreFormat.Current;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>控えのファイルの場所（呼び手が更新時刻を見て、読み直すかを決めるため。<see cref="ConversionScan"/> の FBX の索引）。ハッシュの形でなければ投げる。</summary>
    public string PathOf(string hash) => paths.UnityPackageFile(hash);

    /// <summary>読めなければ null（無い・壊れている・新しすぎる）。</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<UnityPackageAsset>>? Load(string hash)
    {
        if (!StoreIds.IsPackageHash(hash))
        {
            return null;
        }

        try
        {
            if (JsonStore.Read<UnityPackagePathsFile>(paths.UnityPackageFile(hash)) is not { } file)
            {
                return null;
            }

            // 手で直した控えの "packages": null は空として受ける（ToDictionary が投げると下の catch に掛からず、読み手まで抜ける）
            return (file.Packages ?? [])
                .ToDictionary(
                    pair => pair.Key,
                    // 手で直した控えの欠けた一覧（null）は空として受ける
                    pair => (IReadOnlyList<UnityPackageAsset>)(pair.Value ?? [])
                        .Where(asset => !string.IsNullOrWhiteSpace(asset.Value))
                        .Select(asset => new UnityPackageAsset(asset.Key, asset.Value))
                        .ToList(),
                    StringComparer.Ordinal);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 1つの zip の分を丸ごと書く（取り込みの裏で読んだとき）。
    ///
    /// **非同期で書く。**取り込みは画面のスレッドの文脈で進むので、ここが同期だと保存先を運んでいる間に
    /// 画面のスレッドが門を待って止まり、門を開ける側も画面のスレッドを待って、互いに待ち合って固まっていた。
    /// </summary>
    public async Task SaveAsync(
        string hash,
        IReadOnlyDictionary<string, IReadOnlyList<UnityPackageAsset>> packages,
        CancellationToken cancellationToken = default)
    {
        if (!StoreIds.IsPackageHash(hash))
        {
            return;
        }

        var gate = LockFor(hash);
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (IsTooNew(hash))
            {
                return;
            }

            await JsonStore.WriteAsync(paths.UnityPackageFile(hash), ToFile(packages, ProfilesOnFile(hash)), cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// プロファイルの欄を読む（<see cref="UnityPackagePathsFile.Profiles"/>）。まだ読んでいなければ null、読んで何も無ければ空。
    /// slug は大文字小文字を区別しない（ファイル名の大文字小文字が揃っていない物がある・docs/research/mochifitter.md）。
    /// </summary>
    public IReadOnlyDictionary<string, ProfileAvatarData>? LoadProfiles(string hash)
        => ProfilesOnFile(hash) is { } profiles
            ? new Dictionary<string, ProfileAvatarData>(profiles, StringComparer.OrdinalIgnoreCase)
            : null;

    /// <summary>プロファイルの欄を書く（中身の一覧はそのまま残す）。控えが無い・読めないときは書かない（中身の一覧を先に作る）。</summary>
    public async Task SaveProfilesAsync(string hash, IReadOnlyDictionary<string, ProfileAvatarData> profiles, CancellationToken cancellationToken = default)
    {
        if (!StoreIds.IsPackageHash(hash))
        {
            return;
        }

        var gate = LockFor(hash);
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (IsTooNew(hash) || Load(hash) is not { } packages)
            {
                return;
            }

            await JsonStore.WriteAsync(paths.UnityPackageFile(hash), ToFile(packages, profiles), cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>控えのファイルに書いてあるプロファイルの欄（読めなければ null）。書き直すときに残すために読む。</summary>
    private Dictionary<string, ProfileAvatarData>? ProfilesOnFile(string hash)
    {
        try
        {
            return JsonStore.Read<UnityPackagePathsFile>(paths.UnityPackageFile(hash))?.Profiles;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 1つだけ足す（取り込みの裏より先に、商品ページなどで読んだとき）。
    /// 同期なのは、呼び手（<see cref="UnityHandoff.ReadAssets"/>）が zip を解く同期の処理で、
    /// 必ず裏のスレッドで呼ばれるため（画面のスレッドでは止まり得る。<see cref="StoreWriteGate.Enter"/>）。
    /// </summary>
    public void Add(string hash, string entry, IReadOnlyList<UnityPackageAsset> assets)
    {
        if (!StoreIds.IsPackageHash(hash))
        {
            return;
        }

        // 取り込みの裏と商品ページが同じ zip を同時に開くので、読み直してから足すまでを1本にする
        var gate = LockFor(hash);
        gate.Wait();
        try
        {
            if (IsTooNew(hash))
            {
                return;
            }

            // 読めない控えは捨てて、今読んだ分から書き直す。ほかの物は使うときに読み直して足す
            var packages = Load(hash)?.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
                ?? new Dictionary<string, IReadOnlyList<UnityPackageAsset>>(StringComparer.Ordinal);
            packages[entry] = assets;
            JsonStore.Write(paths.UnityPackageFile(hash), ToFile(packages, ProfilesOnFile(hash)));
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>書く形にする。プロファイルの欄は書き直しで消さないよう、呼び手が今の値を渡す（中身の一覧を書き直す取り込みの裏・商品ページは欄を知らない）。</summary>
    private static UnityPackagePathsFile ToFile(
        IReadOnlyDictionary<string, IReadOnlyList<UnityPackageAsset>> packages,
        IReadOnlyDictionary<string, ProfileAvatarData>? profiles)
        => new()
        {
            Packages = packages.ToDictionary(
                pair => pair.Key,
                // 同じ GUID は1つの物の中で重ならないが、壊れた物を掴んでも書けるよう先の方を残す
                pair => pair.Value
                    .GroupBy(asset => asset.Guid, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(group => group.Key, group => group.First().Path, StringComparer.OrdinalIgnoreCase),
                StringComparer.Ordinal),
            Profiles = profiles is null ? null : new Dictionary<string, ProfileAvatarData>(profiles, StringComparer.OrdinalIgnoreCase),
        };

    // 丸ごと書く（非同期）と1つ足す（同期）が同じ錠を取るので、どちらからも待てる KeyedGate（中は SemaphoreSlim）にする。
    // 使っている人がいなくなった錠は捨てる（前は読んだ zip のハッシュの数だけ溜まり続けた）
    private static KeyedGate<string>.Handle LockFor(string hash) => s_locks.For(hash);

    private static readonly KeyedGate<string> s_locks
        = new(StringComparer.OrdinalIgnoreCase);
}

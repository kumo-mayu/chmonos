using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Query;

namespace Chmonos.Api;

/// <summary>
/// 送り直しの manifest（<c>PUT /v1/clients/me/manifest</c>）と、行に控えた許しとの違い（docs/spec/plugin-manifest.md「送り直しの比べ」）。
/// 窓を出すのは増えた・変わった所がある時だけで、窓にはここに載る物だけを出す
/// </summary>
/// <param name="AddedScopes">新しく求めた種類（前に求められた種類にも、今許している種類にも無い物。決まった順）。</param>
/// <param name="KeptScopes">前から許していて、今も求める種類（窓の「許可済み」の行。許せばそのまま残る）。</param>
/// <param name="Menu">メニューの宣言の違い（manifest に menu が無ければ null：触らない）。</param>
/// <param name="NamespaceChanged">名前空間を別の物へ変えた・新しく名乗った（名乗るのをやめたのは減るだけなので false）。</param>
/// <param name="LaunchChanged">起動を足した・引数を変えた・起動する exe が控えと違う（起動できない行では比べない）。</param>
/// <param name="ExeBefore">控えた起動の exe（無ければ行の exe。<see cref="ExeChanged"/> の時に前と今を並べる）。</param>
/// <param name="ExeAfter">今の接続の exe。</param>
/// <param name="NameBefore">行の名前（許した時の名前。省けば名前を比べていない）。</param>
/// <param name="NameAfter">manifest の名前（行と違えば窓で「旧 → 新」を出して聞く。ユーザ判断）。</param>
public sealed record PluginManifestChange(
    IReadOnlyList<string> AddedScopes,
    IReadOnlyList<string> KeptScopes,
    PluginMenuChange? Menu,
    bool NamespaceChanged,
    bool LaunchChanged,
    string? ExeBefore,
    string? ExeAfter,
    string? NameBefore = null,
    string? NameAfter = null)
{
    /// <summary>
    /// 名前を変えた。トークンで本人と分かる送り直しの口だけで受ける（名前は人が窓で見て許した物なので、黙って変えず聞く）。
    /// 409 で断って request で求め直させると、名前空間を持つソフトは名前が違うと別のソフトと見られ、求め直せない
    /// </summary>
    public bool NameChanged => NameBefore is not null && NameAfter is not null && !string.Equals(NameBefore, NameAfter, StringComparison.Ordinal);

    public bool ExeChanged => LaunchChanged && ExeAfter is not null && !string.Equals(ExeBefore, ExeAfter, StringComparison.OrdinalIgnoreCase);

    public bool MenuGrows => Menu is { OnlyRemoves: false };

    /// <summary>人に聞くか。減るだけ・欄だけの変更・何も変わらないは聞かない（今の「消えるだけなら聞かない」と同じ考え）。</summary>
    public bool NeedsAsking => AddedScopes.Count > 0 || MenuGrows || NamespaceChanged || LaunchChanged || NameChanged;
}

/// <summary>送り直しの manifest の比べと、行への当て方（錠の中でも外でも同じ物を使う：比べの形がずれると、確かめ直しが外れる）。</summary>
public static class PluginManifestUpdates
{
    /// <summary>
    /// 行と manifest を比べる。比べるのは求められた種類（人が窓で外した種類を、同じ物を求め直されても聞き直さない）に、
    /// 今許している種類（設定で後から許した物）を足した物。許している種類を足すので、<c>askedScopes</c> の無い前の行（空として読む）は
    /// 許した種類を求められた種類とみなす事になる（ユーザ判断。全部を「増えた」とすると、外していない種類まで聞き直す窓が出る）
    /// </summary>
    /// <param name="row">今の行（知っている種類だけに整えた物）。</param>
    /// <param name="menu">今の行のメニュー（<see cref="PluginMenus.FromRecords"/> で整えた物）。</param>
    /// <param name="approvedLaunch">行に控えた起動（無ければ null）。</param>
    /// <param name="exePath">今の接続の exe（引けなければ null）。</param>
    /// <param name="approvedExe">控えた起動の exe（省けば行の exe。起動は行の見分けの exe と別に控える：<see cref="ApiClientLaunchRecord"/>）。</param>
    public static PluginManifestChange Compare(
        ApiClientRecord row, IReadOnlyList<PluginMenuItemRef> menu, PluginManifestLaunch? approvedLaunch, PluginManifest manifest, string? exePath,
        string? approvedExe = null)
    {
        var exeBefore = approvedExe ?? row.ExePath;
        var asked = (row.AskedScopes ?? []).Concat(row.Scopes).ToHashSet(StringComparer.Ordinal);
        var added = manifest.Scopes.Where(scope => !asked.Contains(scope)).ToList();
        var kept = manifest.Scopes.Where(scope => row.Scopes.Contains(scope, StringComparer.Ordinal)).ToList();
        var menuChange = manifest.Menu is { } items && !PluginMenus.Same(menu, items) ? PluginMenus.Diff(menu, items) : null;
        var namespaceChanged = manifest.Namespace is { } ns && !string.Equals(ns, row.Namespace, StringComparison.Ordinal);

        // 起動できない行（ブラウザのページ・exe を引けない・UNC）は起動しないので、起動の違いで人に聞かない（答えに launch: unavailable を添える）
        var launchChanged = PluginLaunches.IsLaunchable(row.Origin, exePath) && manifest.Launch is { } launch
            && (approvedLaunch is null
                || !launch.Args.SequenceEqual(approvedLaunch.Args, StringComparer.Ordinal)
                || !string.Equals(exeBefore, exePath, StringComparison.OrdinalIgnoreCase));
        return new PluginManifestChange(added, kept, menuChange, namespaceChanged, launchChanged, exeBefore, exePath, row.Name, manifest.Name);
    }

    /// <summary>
    /// 行に manifest を当てた物。許す種類は、今許している種類から「前に求めていて今回求めなくなった種類」だけを外し、増えた種類のうち人が選んだ物を足した物。
    /// 求めていないのに許している種類（人が設定で後から許した物）は残す（ユーザが手で変えた設定を消さない。ユーザ判断）。
    /// <c>askedScopes</c> の無い前の行（控えた印も無く空）は、許した種類を前に求めた種類とみなす（比べと同じ）。
    /// 印のある空は「何も求めなかった」なので、外す種類は無い（読むだけで許した後に人が足した種類を、同じ送り直しで消さない）。
    /// 印の無い中身のある行（印を足す前に書いた行）も、控えた物として扱う。
    /// 求めた種類は manifest のとおりに控え、印を立てる（次の比べの元）。menu が無い manifest はメニューに触らない。
    /// 名前空間は manifest のとおり（名乗るのをやめたら外す。持ち主の記録は書く所が取り消した日時を付けて残す）。
    /// 名前も manifest のとおり（違えば人が窓で許した後。聞かずに書く道は、名前が同じ時だけここへ来る）。
    /// 起動は <see cref="LaunchOf"/>
    /// </summary>
    /// <param name="exePath">送り直しの接続の exe（引けなければ null）。</param>
    /// <param name="fingerprint">その exe の指紋（錠の外で取った物。起動を書かない・取れなければ null）。</param>
    public static ApiClientRecord Apply(
        ApiClientRecord row, PluginManifest manifest, PluginManifestChange change, IReadOnlyList<string> chosen,
        string? exePath = null, PluginExeFingerprint? fingerprint = null)
    {
        var askedBefore = row.AskedScopesRecorded || row.AskedScopes.Count > 0 ? row.AskedScopes : row.Scopes;
        var dropped = askedBefore.Where(scope => !manifest.Scopes.Contains(scope, StringComparer.Ordinal)).ToHashSet(StringComparer.Ordinal);
        var granted = row.Scopes.Where(scope => !dropped.Contains(scope))
            .Concat(change.AddedScopes.Where(scope => chosen.Contains(scope, StringComparer.Ordinal))).ToHashSet(StringComparer.Ordinal);
        return row with
        {
            Name = manifest.Name,
            Scopes = ApiScopes.All.Where(granted.Contains).ToList(),
            AskedScopes = manifest.Scopes,
            AskedScopesRecorded = true,
            Menu = manifest.Menu is { } items ? (items.Count == 0 ? null : PluginMenus.ToRecords(items)) : row.Menu,
            Namespace = manifest.Namespace,
            Launch = LaunchOf(row, manifest, change, exePath, fingerprint),
            LaunchRemoved = LaunchRemovedAfter(row, manifest, change),

            // 版は一覧に出すだけなので、変わっても聞かずに書く
            Version = manifest.Version,
        };
    }

    /// <summary>
    /// 送り直しの後の起動。やめた（launch が無い）なら外す（減るだけ）。この接続では起動できない（exe を引けない・UNC）なら今の控えのまま
    /// （確かめられない exe へ替えない）。増えた・変わった（人が窓で許した）なら今の exe と指紋で控え直す。
    /// 変わらない（同じ引数・同じ場所の exe）なら指紋だけを新しくする：トークンを持って動いているソフトが同じ場所から送ったので、
    /// ソフトを更新した後も人に聞かずに起動できるようにする（docs/spec/plugin-launch.md「exe の確かめ」）
    /// </summary>
    private static ApiClientLaunchRecord? LaunchOf(
        ApiClientRecord row, PluginManifest manifest, PluginManifestChange change, string? exePath, PluginExeFingerprint? fingerprint)
    {
        if (manifest.Launch is not { } launch)
        {
            return null;
        }

        if (exePath is null || !PluginLaunches.IsLaunchable(row.Origin, exePath))
        {
            return row.Launch;
        }

        if (change.LaunchChanged)
        {
            return PluginLaunches.RecordOf(exePath, launch.Args, fingerprint);
        }

        return row.Launch is { } kept && fingerprint is not null
            ? kept with { ExeSha256 = fingerprint.Sha256, ExeSize = fingerprint.Size }
            : row.Launch;
    }

    /// <summary>
    /// 送り直しの後の、起動を外した印。起動を足した・変えた（人が窓で許した）・やめたなら消す。
    /// 同じ形の起動が来た時（人に聞かずに書く道）と、この接続では起動できない時（控えは今のまま）は今のまま：外した起動を、送り直しで黙って戻さない
    /// </summary>
    private static bool LaunchRemovedAfter(ApiClientRecord row, PluginManifest manifest, PluginManifestChange change)
        => row.LaunchRemoved && manifest.Launch is not null && !change.LaunchChanged;

    /// <summary>控えた起動の比べ（場所は大文字と小文字を分けない。行の exe と同じ）。</summary>
    private static bool SameLaunch(ApiClientLaunchRecord? a, ApiClientLaunchRecord? b)
        => a is null || b is null
            ? a is null && b is null
            : string.Equals(a.ExePath, b.ExePath, StringComparison.OrdinalIgnoreCase)
                && (a.Args ?? []).SequenceEqual(b.Args ?? [], StringComparer.Ordinal)
                && string.Equals(a.ExeSha256, b.ExeSha256, StringComparison.OrdinalIgnoreCase)
                && a.ExeSize == b.ExeSize;

    /// <summary>比べに使う部分（名前・種類・求めた種類・メニュー・名前空間・exe・オリジン・起動）が同じか。最後に使った日時などは見ない。</summary>
    public static bool SameState(ApiClientRecord a, ApiClientRecord b)
        => string.Equals(a.Name, b.Name, StringComparison.Ordinal)
            && a.Scopes.SequenceEqual(b.Scopes, StringComparer.Ordinal)
            && (a.AskedScopes ?? []).SequenceEqual(b.AskedScopes ?? [], StringComparer.Ordinal)
            && a.AskedScopesRecorded == b.AskedScopesRecorded
            && PluginMenus.Same(PluginMenus.FromRecords(a.Menu), PluginMenus.FromRecords(b.Menu))
            && string.Equals(a.Namespace, b.Namespace, StringComparison.Ordinal)
            && string.Equals(a.ExePath, b.ExePath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.Origin, b.Origin, StringComparison.OrdinalIgnoreCase)
            && SameLaunch(a.Launch, b.Launch)
            && a.LaunchRemoved == b.LaunchRemoved
            && string.Equals(a.Version, b.Version, StringComparison.Ordinal);
}

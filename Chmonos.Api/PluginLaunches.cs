using System.Security.Cryptography;
using Chmonos.Core.Models;

namespace Chmonos.Api;

/// <summary>押した時に起動してよいかの判定（<see cref="PluginLaunches.Verify"/>）。</summary>
public enum PluginLaunchCheck
{
    /// <summary>許した時と同じ exe がある。起動してよい。</summary>
    Ok,

    /// <summary>起動を許していない・起動できない行（ブラウザのページ・exe を引けなかった・UNC）・控えのハッシュが無い。</summary>
    Unavailable,

    /// <summary>exe が無い・読めない。</summary>
    Missing,

    /// <summary>exe が許した時と違う（大きさかハッシュ）。</summary>
    Changed,
}

/// <summary>
/// 起動する物。作業フォルダは exe のフォルダ（docs/spec/plugin-launch.md。台本の場所は引数で渡せる）。
/// <paramref name="Fingerprint"/> は確かめた時の控えの指紋で、起動の直前に今の行と照らし直す物（<see cref="PluginLaunches.Matches"/>）
/// </summary>
public sealed record PluginLaunchTarget(string ExePath, IReadOnlyList<string> Args, string WorkingDirectory, PluginExeFingerprint? Fingerprint = null);

/// <summary>判定と、起動してよい時の起動する物。</summary>
public sealed record PluginLaunchVerdict(PluginLaunchCheck Check, PluginLaunchTarget? Target);

/// <summary>exe の指紋（許した時に控え、押した時に比べる）。</summary>
public sealed record PluginExeFingerprint(string Sha256, long Size);

/// <summary>オンデマンド起動の、行の起動と exe の確かめ（docs/spec/plugin-launch.md）。起動そのものは App が画面の押しから行う（API の口からは起動させない）。</summary>
public static class PluginLaunches
{
    /// <summary>答えの <c>launch</c>：manifest に起動を書いたが、この行では起動できない。</summary>
    public const string Unavailable = "unavailable";

    /// <summary>答えの <c>launch</c>：起動を許していて、押した時に動いていなければ起動する。</summary>
    public const string Enabled = "enabled";

    /// <summary>答えの <c>launch</c>：人が設定で起動だけを外した（同じ manifest の送り直しでは戻らない）。</summary>
    public const string Removed = "removed";

    /// <summary>
    /// 答えの <c>launch</c> を行から決める（Gemini の点検 P2・2026-12-01）。前は unavailable の時しか返さず、
    /// 設定で起動を外されたソフトが同じ manifest を送り直すと 200 で何も無く、起動が効くと取り違えた。
    /// この接続で起動できないと分かっている時（<paramref name="unavailable"/>）はそれを先にする。起動を宣言していない・控えていない行は null
    /// </summary>
    public static string? StateOf(ApiClientRecord? row, bool unavailable = false)
        => unavailable ? Unavailable : row?.Launch is null ? null : row.LaunchRemoved ? Removed : Enabled;

    /// <summary>
    /// 起動できる行か。ブラウザのページ（オリジンの行）は exe を持たず、exe を引けなかった行は起動する物が無い。
    /// UNC（<c>\\</c> で始まる）など手元のディスクでない場所は、置き場の持ち主が中身を替えられ、届かない時に押すたびに待たされるので起動しない
    /// </summary>
    public static bool IsLaunchable(string? origin, string? exePath)
        => origin is null && exePath is not null && Path.IsPathFullyQualified(exePath) && !exePath.StartsWith(@"\\", StringComparison.Ordinal);

    /// <summary>
    /// 行に、押したら起動してよい控えがあるか（exe は読まない。メニューを開くたびに見る安い判定）。
    /// exe を読んで確かめるのは <see cref="Verify"/> で、押した時に画面のスレッドの外で行う。
    /// 人が起動を外した行（<see cref="ApiClientRecord.LaunchRemoved"/>）は、控えが残っていても許していない
    /// </summary>
    public static bool IsAllowed(ApiClientRecord row)
        => !row.LaunchRemoved && row.Launch is { } launch && !string.IsNullOrEmpty(launch.ExeSha256) && IsLaunchable(row.Origin, launch.ExePath);

    /// <summary>exe の指紋を取る（無い・読めなければ null）。数十 MB を読むので、画面のスレッドでは呼ばない。</summary>
    public static PluginExeFingerprint? FingerprintOf(string exePath)
    {
        try
        {
            using var stream = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var size = stream.Length;
            return new PluginExeFingerprint(Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(), size);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>許した起動を控える形にする（指紋が取れなければ null：確かめられない起動は控えない）。</summary>
    public static ApiClientLaunchRecord? RecordOf(string exePath, IReadOnlyList<string> args, PluginExeFingerprint? fingerprint)
        => fingerprint is null ? null : new ApiClientLaunchRecord { ExePath = exePath, Args = args.ToList(), ExeSha256 = fingerprint.Sha256, ExeSize = fingerprint.Size };

    /// <summary>
    /// 押した時に、行の起動が許した時と同じ exe かを確かめる。違えば起動しない（場所の取り違え・更新の途中・入れ替え）。
    /// ソフトを更新した時は、人がソフトを自分で起動すれば送り直しの manifest で控えが新しくなる。exe を読むので画面のスレッドでは呼ばない
    /// </summary>
    public static PluginLaunchVerdict Verify(ApiClientRecord row, Func<string, PluginExeFingerprint?>? fingerprintOf = null)
    {
        if (!IsAllowed(row) || row.Launch is not { } launch)
        {
            return new PluginLaunchVerdict(PluginLaunchCheck.Unavailable, null);
        }

        if ((fingerprintOf ?? FingerprintOf)(launch.ExePath) is not { } now)
        {
            return new PluginLaunchVerdict(PluginLaunchCheck.Missing, null);
        }

        if (now.Size != launch.ExeSize || !string.Equals(now.Sha256, launch.ExeSha256, StringComparison.OrdinalIgnoreCase))
        {
            return new PluginLaunchVerdict(PluginLaunchCheck.Changed, null);
        }

        return new PluginLaunchVerdict(
            PluginLaunchCheck.Ok,
            new PluginLaunchTarget(launch.ExePath, launch.Args, Path.GetDirectoryName(launch.ExePath) ?? string.Empty, new PluginExeFingerprint(launch.ExeSha256, launch.ExeSize)));
    }

    /// <summary>
    /// 確かめた <paramref name="verified"/> が、今の行の起動と同じかを照らす（起動の直前。exe は読まない）。
    /// 確かめている間（exe を読む間）に、設定で起動を外す・manifest の送り直しで exe・引数・指紋が変わると、
    /// 前の物で起動してしまうため（Codex の点検・2026-12-01）。exe・引数・指紋（ハッシュと大きさ）のどれかが違えば別物とする：
    /// 引数は人が許した起動の一部で、指紋は許した exe そのもの。行が無い・許していなければ（<see cref="IsAllowed"/>）合わない
    /// </summary>
    public static bool Matches(ApiClientRecord? row, PluginLaunchTarget verified)
        => row is not null && IsAllowed(row) && row.Launch is { } launch
            && string.Equals(launch.ExePath, verified.ExePath, StringComparison.OrdinalIgnoreCase)
            && launch.Args.SequenceEqual(verified.Args, StringComparer.Ordinal)
            && verified.Fingerprint is { } print
            && launch.ExeSize == print.Size
            && string.Equals(launch.ExeSha256, print.Sha256, StringComparison.OrdinalIgnoreCase);
}

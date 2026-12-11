using Chmonos.Core.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Chmonos.Core.Storage;

/// <summary>
/// トークンを持つファイル（<c>api.json</c>・MCP の控え）を、本人と SYSTEM・Administrators だけが読み書きできる形にする。
///
/// 保存先はユーザーのフォルダの外（<c>D:\storage\...</c>）にも置ける。そこでは Authenticated Users の変更可を引き継ぎ、
/// PC の別の Windows ユーザーがトークンを読めた。継承を切って、ユーザーのフォルダ（<c>%LOCALAPPDATA%</c>）と同じ顔ぶれにする。
/// SYSTEM と Administrators を残すのは、ユーザーのフォルダの既定と同じにするため（バックアップや管理の道具が読めなくならない。
/// 管理者は所有権を取ればどのみち読める）。Windows 以外では何もしない。
/// </summary>
public static class OwnerOnlyFile
{
    /// <summary>
    /// 本人だけの ACL で新しく作って書き込み用に開く。作った時から ACL が付くので、中身を書く前に他人が開く隙が無い。
    /// 同じ名前のファイルがあれば作り直す（一時ファイル用）。
    /// </summary>
    public static FileStream Create(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        }

        return new FileInfo(path).Create(FileMode.Create, FileSystemRights.Write, FileShare.None, 4096, FileOptions.None, Security());
    }

    /// <summary>
    /// 置き換えた後の本体に ACL を付け直す。一時ファイルの ACL は名前の付け替えでは残るが、
    /// <c>File.Replace</c> に戻った時は置き換えられる側の ACL が残る。前の版が書いた（ACL の無い）ファイルもここで直る。
    ///
    /// 付けられなくても投げない（false）。ACL の無いファイルシステム（FAT・exFAT）や、別のユーザーが持ち主のファイルでは付けられず、
    /// そこで書き込みまで落とすと API が始まらなくなる。守りは作る時の ACL が本筋で、これは後始末。
    /// </summary>
    public static bool Restrict(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        try
        {
            new FileInfo(path).SetAccessControl(Security());
            return true;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException or PrivilegeNotHeldException)
        {
            // 画面には出さない（直す手が利用者に無い）。後から「なぜ他人に読めたか」を追えるようにログにだけ残す
            AppLog.Warn("本人だけの権限", $"{Path.GetFileName(path)} に権限を付けられなかった：{exception.GetType().Name}");
            return false;
        }
    }

    /// <summary>付けたい形になっているか（継承を切り、本人・SYSTEM・Administrators の許可だけ）。試験と確かめ用。</summary>
    public static bool IsRestricted(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        var security = new FileInfo(path).GetAccessControl();
        if (!security.AreAccessRulesProtected)
        {
            return false;
        }

        var allowed = AllowedSids().ToHashSet();
        var rules = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToList();
        // ラムダの中だと解析器が上の IsWindows の確かめを辿れず警告になるので、ループで書く
        foreach (var rule in rules)
        {
            if (rule.IsInherited || !allowed.Contains((SecurityIdentifier)rule.IdentityReference))
            {
                return false;
            }
        }
        return rules.Count > 0;
    }

    [SupportedOSPlatform("windows")]
    private static FileSecurity Security()
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in AllowedSids())
        {
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, AccessControlType.Allow));
        }

        return security;
    }

    [SupportedOSPlatform("windows")]
    private static IEnumerable<SecurityIdentifier> AllowedSids()
    {
        using var identity = WindowsIdentity.GetCurrent();
        yield return identity.User!;
        yield return new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        yield return new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
    }
}

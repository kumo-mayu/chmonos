using System.Security.AccessControl;
using System.Security.Principal;
using Chmonos.Core.Storage;
using Xunit;

namespace Chmonos.Core.Tests;

/// <summary>
/// トークンを持つファイルの ACL（OwnerOnlyFile）。この PC の一時フォルダに実際の ACL を作って読む。
/// 保存先をユーザーのフォルダの外（D:\storage など）に置いた時と同じく、Authenticated Users が変更可を引き継ぐフォルダで試す。
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class OwnerOnlyFileTests : IDisposable
{
    private static readonly SecurityIdentifier AuthenticatedUsers = new(WellKnownSidType.AuthenticatedUserSid, null);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-owner-only-tests", Guid.NewGuid().ToString("N"));

    public OwnerOnlyFileTests()
    {
        Directory.CreateDirectory(_root);
        if (OperatingSystem.IsWindows())
        {
            // ユーザーのフォルダの外の既定（ドライブ直下の下の物）と同じく、Authenticated Users の変更可を中の物へ引き継がせる
            var info = new DirectoryInfo(_root);
            var security = info.GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(
                AuthenticatedUsers,
                FileSystemRights.Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            info.SetAccessControl(security);
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private static bool OthersCanRead(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        return new FileInfo(path).GetAccessControl()
            .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Any(rule => rule.IdentityReference.Equals(AuthenticatedUsers) && rule.AccessControlType == AccessControlType.Allow);
    }

    /// <summary>試験の前提：ふつうに書いたファイルは、フォルダの Authenticated Users を引き継いで別のユーザーに読める。</summary>
    [Fact]
    public void ふつうに書いたファイルは_別のユーザーにも読める()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var path = Path.Combine(_root, "plain.json");
        JsonStore.Write(path, new Sample("x"));

        Assert.True(OthersCanRead(path));
        Assert.False(OwnerOnlyFile.IsRestricted(path));
    }

    [Fact]
    public void トークンのファイルは_継承を切って本人たちだけにし_本人は今まで通り読める()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var path = Path.Combine(_root, "api.json");
        JsonStore.WriteOwnerOnly(path, new Sample("secret"));

        Assert.True(OwnerOnlyFile.IsRestricted(path));
        Assert.False(OthersCanRead(path));
        Assert.Equal("secret", JsonStore.Read<Sample>(path)!.Token);

        // 置き換えの一時ファイルを残さない
        Assert.Equal([path], Directory.GetFiles(_root));
    }

    /// <summary>前の版が ACL を付けずに書いた api.json も、書き直した時に本人だけになる。</summary>
    [Fact]
    public void 前に誰でも読める形で書いたファイルも_書き直すと本人だけになる()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var path = Path.Combine(_root, "api.json");
        JsonStore.Write(path, new Sample("old"));
        Assert.True(OthersCanRead(path));

        JsonStore.WriteOwnerOnly(path, new Sample("new"));

        Assert.True(OwnerOnlyFile.IsRestricted(path));
        Assert.False(OthersCanRead(path));
        Assert.Equal("new", JsonStore.Read<Sample>(path)!.Token);
    }

    /// <summary>File.Replace に戻った時のように、置き換えた後の本体に引き継いだ ACL が残っていても付け直せる。</summary>
    [Fact]
    public void 置き換えた後の本体にも付け直せる()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var path = Path.Combine(_root, "mcp-tokens.json");
        File.WriteAllText(path, "{}");
        Assert.True(OthersCanRead(path));

        Assert.True(OwnerOnlyFile.Restrict(path));

        Assert.True(OwnerOnlyFile.IsRestricted(path));
        Assert.Equal("{}", File.ReadAllText(path));
    }

    private sealed record Sample(string Token);
}

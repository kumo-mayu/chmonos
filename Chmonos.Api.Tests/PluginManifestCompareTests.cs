using Chmonos.Core.Models;

namespace Chmonos.Api.Tests;

/// <summary>
/// 送り直しの比べ（<see cref="PluginManifestUpdates.Compare"/>）の表の行のうち、口を通さずに確かめる物：起動（行への控えは起動の commit なので、
/// 口はまだ比べに入れない）・名前空間をやめる・menu／schema が無い manifest。名前・パスは作り物
/// </summary>
public sealed class PluginManifestCompareTests
{
    private const string Exe = @"C:\作り物\道具\Tool.exe";

    private static readonly ApiClientRecord Row = new()
    {
        Id = "row", Name = "作り物の道具", ExePath = Exe, Scopes = [ApiScopes.Tags], AskedScopes = [ApiScopes.Tags], Namespace = "outfit-checker",
    };

    private static PluginManifest ManifestOf(PluginManifestLaunch? launch = null, string? ns = "outfit-checker")
        => new(1, "作り物の道具", null, ns, [ApiScopes.Tags], null, null, launch);

    [Fact]
    public void 起動を足した_引数を変えた_exeが違うなら聞く()
    {
        var launch = new PluginManifestLaunch(["--from-chmonos"]);

        Assert.True(PluginManifestUpdates.Compare(Row, [], null, ManifestOf(launch), Exe).LaunchChanged);
        Assert.True(PluginManifestUpdates.Compare(Row, [], new PluginManifestLaunch(["--old"]), ManifestOf(launch), Exe).LaunchChanged);

        var moved = PluginManifestUpdates.Compare(Row, [], launch, ManifestOf(launch), @"C:\作り物\新しい場所\Tool.exe");
        Assert.True(moved.LaunchChanged);
        Assert.True(moved.ExeChanged);
        Assert.True(moved.NeedsAsking);

        Assert.False(PluginManifestUpdates.Compare(Row, [], launch, ManifestOf(launch), Exe.ToUpperInvariant()).NeedsAsking);
    }

    [Fact]
    public void 起動の_exe_は控えた起動の_exe_と比べる_行の_exe_とは比べない()
    {
        var launch = new PluginManifestLaunch(["--from-chmonos"]);
        const string Moved = @"C:\作り物\新しい場所\Tool.exe";

        // 前に許し直して起動の exe だけが新しい場所にある行：新しい場所からの送り直しは同じ、元の場所（行の exe）からなら違う
        Assert.False(PluginManifestUpdates.Compare(Row, [], launch, ManifestOf(launch), Moved, approvedExe: Moved).NeedsAsking);
        var back = PluginManifestUpdates.Compare(Row, [], launch, ManifestOf(launch), Exe, approvedExe: Moved);
        Assert.True(back.ExeChanged);
        Assert.Equal(Moved, back.ExeBefore);
    }

    [Fact]
    public void 起動を消した_起動できない行は聞かない()
    {
        var launch = new PluginManifestLaunch([]);

        Assert.False(PluginManifestUpdates.Compare(Row, [], launch, ManifestOf(), Exe).NeedsAsking);

        // ブラウザのページ・exe を引けない・UNC は起動しないので、起動の違いで聞かない
        Assert.False(PluginManifestUpdates.Compare(Row with { Origin = "http://localhost:5173" }, [], null, ManifestOf(launch), Exe).NeedsAsking);
        Assert.False(PluginManifestUpdates.Compare(Row, [], null, ManifestOf(launch), null).NeedsAsking);
        Assert.False(PluginManifestUpdates.Compare(Row, [], null, ManifestOf(launch), @"\\作り物\共有\Tool.exe").NeedsAsking);
    }

    [Fact]
    public void 名前空間をやめるのは減るだけ_menuとschemaの無いmanifestは触らない()
    {
        var change = PluginManifestUpdates.Compare(Row, [], null, ManifestOf(ns: null), Exe);
        Assert.False(change.NeedsAsking);
        Assert.Null(change.Menu);

        var menu = new[] { new Chmonos.Query.PluginMenuItemRef("preview", "確認", ["item"], null, [], []) };
        var applied = PluginManifestUpdates.Apply(Row with { Menu = PluginMenus.ToRecords(menu) }, ManifestOf(ns: null), change, []);
        Assert.Null(applied.Namespace);
        Assert.Equal("preview", Assert.Single(applied.Menu!).Id);
    }
}

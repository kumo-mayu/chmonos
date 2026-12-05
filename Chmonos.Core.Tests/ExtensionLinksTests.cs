using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.Core.Tests;

/// <summary>
/// ほかのソフトの情報の URL の型（docs/spec/local-api-extensions-api.md「URL の型」）：受ける形・断る形と、既定のアプリに渡さない拡張子。
/// 値は外のソフトが書くので、断る形が通ると押しただけで手元の物やサーバへ触れる（守りの試験）
/// </summary>
public sealed class ExtensionLinksTests
{
    [Theory]
    [InlineData("https://example.com/a?b=1", ExtensionLinkKind.Web, "https://example.com/a?b=1")]
    [InlineData("  http://example.com/  ", ExtensionLinkKind.Web, "http://example.com/")]
    [InlineData("file:///C:/Tools/a.txt", ExtensionLinkKind.LocalFile, @"C:\Tools\a.txt")]
    [InlineData("file:///D:/作り物/フォルダ/", ExtensionLinkKind.LocalFile, @"D:\作り物\フォルダ\")]
    [InlineData("file:///C:/a%20b/c.png", ExtensionLinkKind.LocalFile, @"C:\a b\c.png")]
    [InlineData("FILE:///C:/x", ExtensionLinkKind.LocalFile, @"C:\x")]
    [InlineData("file:///C:/a/../b/c.txt", ExtensionLinkKind.LocalFile, @"C:\b\c.txt")]
    public void 受ける形と開く先(string text, ExtensionLinkKind kind, string target)
    {
        var link = ExtensionLinks.Parse(text);

        Assert.NotNull(link);
        Assert.Equal(kind, link.Kind);
        Assert.Equal(target, link.Target);
        Assert.Equal(text.Trim(), link.Shown);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("ms-settings:privacy")]
    [InlineData("ftp://example.com/a")]
    [InlineData("data:text/html,x")]
    [InlineData(@"C:\Windows\System32\calc.exe")]
    [InlineData(@"\\server\share\a.txt")]
    [InlineData("file://server/share/a.txt")]
    [InlineData("file:////server/share/a.txt")]
    [InlineData("file://localhost/C:/a.txt")]
    [InlineData("file:///C:/a.txt:hidden.exe")]
    [InlineData("file:///C:/a%22b.txt")]
    [InlineData("a/b.txt")]
    [InlineData("../x")]
    [InlineData("")]
    [InlineData(null)]
    public void 断る形(string? text)
    {
        Assert.Null(ExtensionLinks.Parse(text));
        Assert.False(ExtensionLinks.IsAccepted(text));
    }

    [Theory]
    [InlineData(@"C:\a\run.exe")]
    [InlineData(@"C:\a\RUN.BAT")]
    [InlineData(@"C:\a\x.cmd")]
    [InlineData(@"C:\a\x.ps1")]
    [InlineData(@"C:\a\x.lnk")]
    [InlineData(@"C:\a\x.url")]
    [InlineData(@"C:\a\x.hta")]
    [InlineData(@"C:\a\x.msi")]
    [InlineData(@"C:\a\x.vbs")]
    [InlineData(@"C:\a\x.js")]
    [InlineData(@"C:\a\x.scr")]
    [InlineData(@"C:\a\x.reg")]
    [InlineData(@"C:\a\x.cpl")]
    [InlineData(@"C:\a\x.exe.")]
    [InlineData(@"C:\a\x.exe . ")]
    public void 実行できる物は既定のアプリに渡さない(string path)
        => Assert.True(ExtensionLinks.IsRunnable(path));

    [Theory]
    [InlineData(@"C:\a\x.txt")]
    [InlineData(@"C:\a\x.png")]
    [InlineData(@"C:\a\x.zip")]
    [InlineData(@"C:\a\x.unitypackage")]
    [InlineData(@"C:\a\フォルダ\")]
    [InlineData(@"C:\a\exe")]
    public void 実行できない物は既定のアプリで開ける(string path)
        => Assert.False(ExtensionLinks.IsRunnable(path));

    [Fact]
    public void 書き込みの確かめはfileを受けUNCを断る()
    {
        var schema = new ExtensionSchemaFile { Fields = [new ExtensionField { Key = "page", Type = ExtensionFieldTypes.Url }] };
        static Dictionary<string, JsonElement> Input(string url) => new() { ["page"] = JsonSerializer.SerializeToElement(url) };

        Assert.Null(ExtensionValues.Apply(schema, null, Input("file:///C:/Tools/a.txt"), replace: false).Problem);
        Assert.Equal("invalidValue", ExtensionValues.Apply(schema, null, Input("file://server/share/a.txt"), replace: false).Problem?.Code);
        Assert.Equal("invalidValue", ExtensionValues.Apply(schema, null, Input("javascript:alert(1)"), replace: false).Problem?.Code);
    }
}

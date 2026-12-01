using Chmonos.App.ViewModels;

namespace Chmonos.App.Tests;

/// <summary>
/// 許しの窓の「押した時の起動」を引数ごとに改行するための分け方（<see cref="CommandLineSplitter"/>。CommandLineToArgvW と同じ規則）。
/// 引用符は見せる形のまま残す。名前・パスは作り物
/// </summary>
public sealed class CommandLineSplitterTests
{
    [Theory]
    [InlineData("", new string[0])]
    [InlineData(@"C:\作り物\tool.exe", new[] { @"C:\作り物\tool.exe" })]
    [InlineData(@"C:\作り物\tool.exe --mode menu", new[] { @"C:\作り物\tool.exe", "--mode", "menu" })]
    [InlineData("tool.exe   -Store\t\"C:/a b/c\"", new[] { "tool.exe", "-Store", "\"C:/a b/c\"" })]
    [InlineData("\"C:\\作り物 道具\\tool.exe\" -File \"C:/x y/run.ps1\"", new[] { "\"C:\\作り物 道具\\tool.exe\"", "-File", "\"C:/x y/run.ps1\"" })]
    [InlineData("tool.exe \"\" a", new[] { "tool.exe", "\"\"", "a" })]
    // 引数の途中の引用符・\" は文字の引用符
    [InlineData("tool.exe a\\\"b c", new[] { "tool.exe", "a\\\"b", "c" })]
    // \\ + 引用符は、引用符が開閉する（\\ は1つ分の \ だが、見せる形は元のまま）
    [InlineData("tool.exe \"a b\\\\\" c", new[] { "tool.exe", "\"a b\\\\\"", "c" })]
    // 閉じ忘れは残りを1つにする
    [InlineData("tool.exe -Msg \"a b c", new[] { "tool.exe", "-Msg", "\"a b c" })]
    public void 引数ごとに分け引用符は見せる形のまま残す(string commandLine, string[] expected)
        => Assert.Equal(expected, CommandLineSplitter.Split(commandLine));

    [Theory]
    [InlineData("plain")]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("say \"hi\"")]
    [InlineData("C:\\dir with space\\")]
    [InlineData("a\\\\\"b")]
    public void 引数を見せる形にして分けると元の1つに戻る(string arg)
    {
        var parts = CommandLineSplitter.Split("tool.exe " + CommandLineSplitter.Quote(arg) + " next");

        Assert.Equal(3, parts.Count);
        Assert.Equal("next", parts[2]);
    }
}

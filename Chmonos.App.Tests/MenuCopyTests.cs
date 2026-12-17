using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Chmonos.App.Tests;

/// <summary>
/// 右クリックのメニューの「コピー」は成功を言わず、写せなかった時だけ窓で言う（ui-empty-and-errors.md「コピーの結果」）。
/// 写せない状態（ほかのアプリがクリップボードを掴む）は試験で作れないので、メニューから写す所が失敗を言う口を通るかを見る
/// </summary>
public class MenuCopyTests
{
    [Theory]
    [InlineData("Controls/TextMenu.cs", 2)]
    [InlineData("Controls/PathLine.cs", 1)]
    [InlineData("ViewModels/ExtensionRows.cs", 1)]
    [InlineData("ViewModels/SearchViewModel.CardActions.cs", 2)]
    public void メニューから写す所は_失敗を言う口を通る(string file, int count)
    {
        var source = File.ReadAllText(Path.Combine(AppFolder(), file));

        Assert.Equal(count, Regex.Matches(source, @"ClipboardText\.SetFromMenu\(").Count);
        Assert.DoesNotMatch(@"ClipboardText\.TrySet\(", source);
    }

    [Fact]
    public void 失敗の文は_次にする事を言う()
    {
        Assert.Equal("コピーできませんでした。もう一度試してください。", Services.ClipboardText.MenuFailedText);
    }

    private static string AppFolder([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here))!, "Chmonos.App");
}

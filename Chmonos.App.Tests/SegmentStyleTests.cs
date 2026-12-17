using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Chmonos.App.Tests;

/// <summary>
/// つながったボタンの型は ManageResources.xaml の SegmentFirst〜Last の1つ（ui-input.md「1つを選ぶ部品」・点検 R13）。
/// 前は画面ごとに写した型が4つあり、選んだ方が濃い青の塗り（主なボタンの印）の物と薄い青の物に割れていた
/// </summary>
public class SegmentStyleTests
{
    [Fact]
    public void RadioButtonの型を画面ごとに作らない()
    {
        var keyed = new List<string>();
        foreach (var file in Directory.EnumerateFiles(ViewsFolder(), "*.xaml"))
        {
            foreach (Match match in Regex.Matches(File.ReadAllText(file), @"<Style x:Key=""(\w+)"" TargetType=""RadioButton"""))
            {
                keyed.Add($"{Path.GetFileName(file)}:{match.Groups[1].Value}");
            }
        }

        Assert.Equal(
            ["ManageResources.xaml:SegmentButton", "ManageResources.xaml:SegmentFirst", "ManageResources.xaml:SegmentLast", "ManageResources.xaml:SegmentMiddle"],
            keyed.Where(entry => entry.Contains("Segment", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    private static string ViewsFolder([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here))!, "Chmonos.App", "Views");
}

using System.IO;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Chmonos.App.Tests;

/// <summary>
/// 暗黙の Button の型は枠の太さを 1 に決め打ちし、枠の色の既定は BorderStrong なので、<c>BorderThickness="0"</c> だけ書いても枠が出る
/// （戻るボタン・チップの × に 1px の枠が出ていた。docs/dev/wpf.md）。枠なし・透明は <c>BorderlessButton</c> の型で書く。
/// 画面の元の文（XAML）を読み、型を当てずに BorderThickness="0" だけ書いたボタンが無いことを確かめる
/// </summary>
public class BorderlessButtonTests
{
    [Fact]
    public void 枠を消すボタンは_BorderlessButtonの型で書く()
    {
        var wrong = new List<string>();
        var borderless = 0;
        foreach (var file in Directory.GetFiles(AppFolder(), "*.xaml", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            foreach (var button in XDocument.Load(file, LoadOptions.SetLineInfo).Descendants().Where(e => e.Name.LocalName == "Button"))
            {
                var style = (string?)button.Attribute("Style");
                if (style?.Contains("BorderlessButton") == true)
                {
                    borderless++;
                }

                // 型を当てた物（Style）・自前の見た目（Template）・枠の色を書いた物は、その中で決まる
                if ((string?)button.Attribute("BorderThickness") == "0"
                    && style is null
                    && button.Attribute("Template") is null
                    && button.Attribute("BorderBrush") is null
                    && !button.Elements().Any(e => e.Name.LocalName is "Button.Template" or "Button.Style"))
                {
                    wrong.Add($"{Path.GetFileName(file)}:{((System.Xml.IXmlLineInfo)button).LineNumber}");
                }
            }
        }

        Assert.True(borderless >= 15, $"BorderlessButton を使うボタンが少なすぎます（{borderless}）。調べ方が壊れています。");
        Assert.Empty(wrong);
    }

    private static string AppFolder([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here))!, "Chmonos.App");
}

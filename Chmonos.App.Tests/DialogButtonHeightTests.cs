using System.IO;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Chmonos.App.Tests;

/// <summary>
/// 窓の下に並ぶ確定とキャンセルは、普通のボタンの高さ（32）にそろえる（点検 S9）。
/// 小さいボタンの型（SmallButton と、それを元にする DangerButton）を使うと 27 になり、隣のボタンと段違いになる。
/// 赤い確定は DialogDangerButton を使う。
/// </summary>
public class DialogButtonHeightTests
{
    [Fact]
    public void 窓の確定とキャンセルは_小さいボタンの型を使わない()
    {
        var wrong = new List<string>();
        var checkedCount = 0;
        foreach (var file in Directory.GetFiles(ViewsFolder(), "*Dialog.xaml"))
        {
            foreach (var button in XDocument.Load(file).Descendants().Where(e => e.Name.LocalName == "Button"))
            {
                if ((string?)button.Attribute("IsCancel") != "True" && (string?)button.Attribute("IsDefault") != "True"
                    && !((string?)button.Attribute("Style") ?? "").Contains("DialogDangerButton"))
                {
                    continue;
                }

                checkedCount++;
                var style = (string?)button.Attribute("Style") ?? "";
                if (style.Contains("{StaticResource SmallButton}") || style.Contains("{StaticResource DangerButton}"))
                {
                    wrong.Add($"{Path.GetFileName(file)}: {(string?)button.Attribute("Content")}");
                }
            }
        }

        Assert.True(checkedCount >= 30, $"対象が少なすぎます（{checkedCount}）。調べ方が壊れています。");
        Assert.Empty(wrong);
    }

    private static string ViewsFolder([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here))!, "Chmonos.App", "Views");
}

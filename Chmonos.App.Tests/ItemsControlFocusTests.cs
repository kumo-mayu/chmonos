using System.IO;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Chmonos.App.Tests;

/// <summary>
/// 素の <c>ItemsControl</c> は既定で Tab で止まり、止まっても何も起きずフォーカスの枠だけが一覧を囲む（docs/dev/wpf.md）。
/// 画面の元の文（XAML）を読み、どれも <c>Focusable="False"</c> を持つことを確かめる。
/// 一覧そのものが止まらないだけで、行の中のボタンや入力欄へは Tab が届く（Focusable は子へ継がない）
/// </summary>
public class ItemsControlFocusTests
{
    [Fact]
    public void 素のItemsControlは_Tabで止まらない()
    {
        var wrong = new List<string>();
        var checkedCount = 0;
        foreach (var file in Directory.GetFiles(AppFolder(), "*.xaml", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            foreach (var element in XDocument.Load(file, LoadOptions.SetLineInfo).Descendants().Where(e => e.Name.LocalName == "ItemsControl"))
            {
                checkedCount++;
                if ((string?)element.Attribute("Focusable") != "False")
                {
                    wrong.Add($"{Path.GetFileName(file)}:{((System.Xml.IXmlLineInfo)element).LineNumber}");
                }
            }
        }

        Assert.True(checkedCount >= 20, $"対象が少なすぎます（{checkedCount}）。調べ方が壊れています。");
        Assert.Empty(wrong);
    }

    private static string AppFolder([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here))!, "Chmonos.App");
}

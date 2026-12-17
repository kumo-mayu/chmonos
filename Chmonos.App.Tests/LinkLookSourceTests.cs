using System.IO;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Chmonos.App.Tests;

/// <summary>
/// 押せる字の見た目は 2 系統（点検 R7・R17・R9）。
/// 別の画面や外へ移る字は「青い字・乗せると下線」、一覧の行の名前は「普通の字・乗せると地の色」。
/// 下線を字に直に書くと、乗せる前から下線の出る 3 つ目の見た目に戻る。
/// </summary>
public class LinkLookSourceTests
{
    [Fact]
    public void 字に下線を直に書かない_乗せた時だけ引く()
    {
        var wrong = new List<string>();
        var files = Directory.GetFiles(AppFolder(), "*.xaml", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToList();
        foreach (var file in files)
        {
            foreach (var element in XDocument.Load(file).Descendants())
            {
                if ((string?)element.Attribute("TextDecorations") == "Underline")
                {
                    wrong.Add($"{Path.GetFileName(file)}: {element.Name.LocalName}");
                }
            }
        }

        Assert.True(files.Count >= 50, $"対象が少なすぎます（{files.Count}）。調べ方が壊れています。");
        Assert.Empty(wrong);
    }

    private static string AppFolder([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here))!, "Chmonos.App");
}

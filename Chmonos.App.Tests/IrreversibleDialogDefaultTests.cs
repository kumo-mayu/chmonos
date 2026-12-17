using System.IO;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Chmonos.App.Tests;

/// <summary>
/// 戻せない操作の窓は、Enter（既定のボタン）をキャンセルに倒す（ui-dialogs.md「知らせのアイコン」・点検 S8）。
/// </summary>
public class IrreversibleDialogDefaultTests
{
    [Theory]
    [InlineData("MergeAttributeDialog.xaml")]
    [InlineData("ResetSettingsDialog.xaml")]
    public void 既定のボタンはキャンセル(string view)
    {
        var buttons = XDocument.Load(Path.Combine(ViewsFolder(), view)).Descendants().Where(e => e.Name.LocalName == "Button").ToList();
        var defaults = buttons.Where(b => (string?)b.Attribute("IsDefault") == "True").ToList();
        var button = Assert.Single(defaults);
        Assert.Equal("キャンセル", (string?)button.Attribute("Content"));
    }

    private static string ViewsFolder([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here))!, "Chmonos.App", "Views");
}

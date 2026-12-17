using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Xml.Linq;

namespace Chmonos.App.Tests;

/// <summary>
/// 戻せない操作の窓は、Enter（既定のボタン）をキャンセルに倒し（点検 S8）、知らせの窓のアイコンを Warning にする（点検 S5。ui-dialogs.md「知らせのアイコン」）。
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

    [Theory]
    [InlineData("「夏」を削除します。\n\nこの操作は元に戻せません。", MessageBoxImage.Question, MessageBoxImage.Warning)]
    [InlineData("「夏」を削除します。\n\nどの商品にも付いていません。", MessageBoxImage.Question, MessageBoxImage.Question)]
    [InlineData("同じ名前で作り直しても、評価は戻りません。", MessageBoxImage.Question, MessageBoxImage.Warning)]
    [InlineData("送れませんでした。", MessageBoxImage.Warning, MessageBoxImage.Warning)]
    [InlineData("書き出しました。", MessageBoxImage.Information, MessageBoxImage.Information)]
    public void 取り返しのつかない確かめだけ_アイコンをWarningにする(string text, MessageBoxImage asked, MessageBoxImage shown)
        => Assert.Equal(shown, Chmonos.App.Services.Notice.IconFor(text, asked));

    private static string ViewsFolder([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here))!, "Chmonos.App", "Views");
}

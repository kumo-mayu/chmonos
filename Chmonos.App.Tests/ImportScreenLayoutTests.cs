using System.IO;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Chmonos.App.Tests;

/// <summary>
/// 取り込み画面の出し分け（Gemini レビュー I1〜I3・ユーザ判断 2026-12-11）。
/// 並びは画面の画像で見るので、ここでは「何が何個あるか・どこに入っているか」だけを確かめる。
/// </summary>
public class ImportScreenLayoutTests
{
    /// <summary>
    /// 「中断」は進み具合の欄の1つだけ。前は対象の欄の「開始」の横にもあり、2か所で迷わせた
    /// </summary>
    [Fact]
    public void 中断のボタンは進み具合の欄の1つだけ()
    {
        var cancels = View().Descendants()
            .Where(e => e.Name.LocalName == "Button" && (string?)e.Attribute("Command") == "{Binding CancelCommand}")
            .ToList();

        var cancel = Assert.Single(cancels);
        Assert.Equal("ImportProgressCancel", Id(cancel));
        Assert.DoesNotContain(View().Descendants(), e => Id(e) == "ImportCancel");
    }

    [Fact]
    public void 始めていない対象の帯の開始は残す()
        => Assert.Single(View().Descendants(), e => Id(e) == "ImportStartNotStarted");

    private static XDocument View() => XDocument.Load(Path.Combine(ViewsFolder(), "ImportView.xaml"));

    private static string? Id(XElement element)
        => (string?)element.Attributes().FirstOrDefault(a => a.Name.LocalName == "AutomationProperties.AutomationId");

    private static string ViewsFolder([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here))!, "Chmonos.App", "Views");
}

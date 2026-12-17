using System.IO;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Chmonos.App.Tests;

/// <summary>
/// 消す・初期化する操作は、戻せるかに関わらず赤にそろえる（ユーザ判断 2026-10-05・V4）。
/// 画面の元の文（XAML）を読み、名前に「削除」「消す」「既定に戻す」「ごみ箱」「捨てる」「外す」を含むボタン・右クリックの項目が
/// 赤の型（<c>DangerButton</c>／<c>DangerMenuItem</c>）を使っていることを確かめる。
/// 赤い字の小さな ×（行の端の削除）は、名前の付いたものを <see cref="赤い字の小さな削除ボタン"/> で確かめる。
/// 試験の中では画面の資源が無く View そのものは作れないので、元の文を読む（<c>FilterFieldDelayTests</c> と同じ）。
/// </summary>
public class DeleteIsRedTests
{
    private static readonly string[] DeleteWords = ["削除", "消す", "既定に戻す", "ごみ箱", "捨てる", "元の幅に戻す", "外す", "片付ける"];

    /// <summary>
    /// 「除外」は「外す」を含んで見えるが赤にしない物（下の本文で除く）。消す操作に見えても、入力欄を空にするだけの物（赤にしない）。
    /// API の「止めを外す」は止めを解いて、また許可を聞けるようにする操作で、何も失わない（2026-11-11・docs/spec/api-clients.md）
    /// 設定の「すべて外す」は許可のチェックを一括で外すだけで、ソフトの記録は消えず「すべて許可」で戻せる（2026-11-18・open.md 173）。
    /// </summary>
    private static readonly string[] NotDelete = ["すべて外す", "絞り込みを消す", "条件をクリア", "この条件を外す", "サムネイルの指名を外す", "止めを外す"];

    [Fact]
    public void 削除や初期化の名前のボタンと項目は_赤の型を使う()
    {
        var wrong = new List<string>();
        var checkedCount = 0;
        foreach (var file in Directory.GetFiles(ViewsFolder(), "*.xaml").Append(Path.Combine(ViewsFolder(), "..", "MainWindow.xaml")))
        {
            var document = XDocument.Load(file);
            foreach (var element in document.Descendants().Where(e => e.Name.LocalName is "Button" or "MenuItem"))
            {
                var label = (string?)element.Attribute(element.Name.LocalName == "Button" ? "Content" : "Header") ?? "";
                if (label.Length == 0
                    || NotDelete.Contains(label)
                    || label.Contains("除外")
                    || !DeleteWords.Any(label.Contains))
                {
                    continue;
                }

                checkedCount++;
                // 出し分けのために中に Style を書いた物（ギャラリーの「削除」）は、その BasedOn で見る
                var style = (string?)element.Attribute("Style")
                    ?? (string?)element.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith(".Style"))
                        ?.Elements().FirstOrDefault(e => e.Name.LocalName == "Style")?.Attribute("BasedOn")
                    ?? "";
                var expected = element.Name.LocalName == "Button" ? "DangerButton" : "DangerMenuItem";
                if (!style.Contains(expected))
                {
                    wrong.Add($"{Path.GetFileName(file)}: {element.Name.LocalName}「{label}」");
                }
            }
        }

        Assert.True(checkedCount >= 15, $"対象が少なすぎます（{checkedCount}）。調べ方が壊れています。");
        Assert.Empty(wrong);
    }

    /// <summary>
    /// 押すたびに「付ける／外す」の名前が替わる物は、名前を結び付けているので上の確かめに掛からない。
    /// 「外す」の側だけ赤にする（点検 S10）
    /// </summary>
    [Theory]
    [InlineData("AvatarsView.xaml", "Button", "Content", "{Binding OwnedButtonText}")]
    [InlineData("ShopsView.xaml", "MenuItem", "Header", "{Binding FavoriteTip}")]
    public void 名前が替わる付け外しは_外す側だけ赤(string view, string element, string labelAttribute, string label)
    {
        var document = XDocument.Load(Path.Combine(ViewsFolder(), view));
        var target = Assert.Single(document.Descendants(), e => e.Name.LocalName == element && (string?)e.Attribute(labelAttribute) == label);
        Assert.Contains(target.Descendants(), e => e.Name.LocalName == "DataTrigger"
            && e.Elements().Any(setter => ((string?)setter.Attribute("Value") ?? "").Contains("DangerText")));
    }

    [Theory]
    [InlineData("AvatarsView.xaml", "AvatarAliasRemove")]
    public void 赤い字の小さな削除ボタン(string view, string automationId)
    {
        var document = XDocument.Load(Path.Combine(ViewsFolder(), view));
        var button = Assert.Single(document.Descendants(), e => e.Name.LocalName == "Button"
            && (string?)e.Attributes().FirstOrDefault(a => a.Name.LocalName == "AutomationProperties.AutomationId") == automationId);
        // ボタンの Foreground か、中の文字の Foreground のどちらか。文字を ContentPresenter に任せる型では、
        // ボタンの色がアプリ全体の TextBlock の型に負ける（検索の履歴の ✕ が灰白だった）ので、中の文字に付ける
        var colors = new[] { (string?)button.Attribute("Foreground") }
            .Concat(button.Descendants().Where(e => e.Name.LocalName == "TextBlock").Select(e => (string?)e.Attribute("Foreground")));
        Assert.Contains(colors, color => color is not null && color.Contains("DangerText"));
    }

    private static string ViewsFolder([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here))!, "Chmonos.App", "Views");
}

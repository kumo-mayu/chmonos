using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Xml.Linq;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// 未確定の右の欄の出口のタブと下の固定のバー（2026-12-11・設計 E）。
/// タブは「商品IDで登録」（既定）・「BOOTHに無い商品」・「フォルダのまま登録」（zipの中身・zipが無い展開物のときだけ）。
/// 主のボタンは下のバーに置き、今のタブの物だけを出す。見た目は ViewShot の絵で見る
/// </summary>
public class ResolveExitTabTests
{
    private static UnresolvedFile Unresolved(string path) => new()
    {
        Hash = Make.HashOf(path),
        Paths = [path],
        SizeBytes = 3,
        ModifiedAtUtc = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero),
        FirstSeenAt = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero),
    };

    private static async Task<(MainViewModel Main, ResolveViewModel Resolve)> OpenResolveAsync(TestApp app, params string[] names)
    {
        await app.Store.Unresolved.SaveAsync([.. names.Select(name => Unresolved(app.NewFile(name)))]);
        var main = await app.StartAsync();
        main.ShowResolveCommand.Execute(null);
        await app.SettleAsync();
        return (main, Assert.IsType<ResolveViewModel>(main.CurrentViewModel));
    }

    [Fact]
    public Task 既定は商品IDのタブで_選び直すと商品IDのタブへ戻り_フォルダのタブはzipの中身でないと選べない() => TestApp.Run(async app =>
    {
        var (_, resolve) = await OpenResolveAsync(app, @"a\first.zip", @"b\second.zip");
        resolve.Selected = resolve.Files[0];
        Assert.True(resolve.IsBoothTab);

        resolve.IsLocalTab = true;
        Assert.Equal(ResolveExitTab.Local, resolve.ExitTab);
        Assert.False(resolve.IsBoothTab);

        // 外れた側の false で切り替わらない（RadioButton は選んだ側の true の後に外れた側へ false を書く）
        resolve.IsBoothTab = false;
        Assert.Equal(ResolveExitTab.Local, resolve.ExitTab);

        // 前のファイルで開いたタブのまま次のファイルを登録しない
        resolve.Selected = resolve.Files[1];
        Assert.Equal(ResolveExitTab.Booth, resolve.ExitTab);

        // ただの zip にはフォルダのタブを出さないので、選ぼうとしても既定へ
        Assert.False(resolve.CanChooseSingleFile);
        resolve.IsFolderTab = true;
        Assert.Equal(ResolveExitTab.Booth, resolve.ExitTab);
    });

    [Fact]
    public Task 商品ページを落とすと_別のタブにいても商品IDのタブへ戻って確かめる() => TestApp.Run(async app =>
    {
        app.Booth.HasItem("1000001", "作り物の衣装");
        var (_, resolve) = await OpenResolveAsync(app, @"a\first.zip");
        resolve.Selected = resolve.Files[0];
        var raised = 0;
        resolve.DecisionFocusRequested += () => raised++;

        resolve.IsLocalTab = true;
        Assert.True(resolve.AcceptDroppedItemId("1000001"));
        await app.SettleAsync();

        Assert.True(resolve.IsBoothTab);
        Assert.Equal(1, raised);
        Assert.Equal("作り物の衣装", resolve.PreviewTitle);
    });

    [Fact]
    public Task 登録のキーは_BOOTHに無い商品のタブでは名前で登録する() => TestApp.Run(async app =>
    {
        var (main, resolve) = await OpenResolveAsync(app, @"a\first.zip", @"b\second.zip");
        resolve.Selected = resolve.Files[0];
        app.Answer = _ => MessageBoxResult.OK;

        resolve.IsLocalTab = true;
        resolve.LocalNameInput = "作り物の商品";
        Assert.True(resolve.AssignByShortcut());
        await app.SettleAsync();

        Assert.Single(resolve.Files);
        Assert.Empty(app.Booth.Requests);
        await UiThread.Until(() => main.UnresolvedCount == 1, "ナビの未確定の数が合う");
    });

    [Fact]
    public Task 登録のキーは_商品IDのタブでは今までどおり確かめた商品が無ければ登録しない() => TestApp.Run(async app =>
    {
        var (_, resolve) = await OpenResolveAsync(app, @"a\first.zip");
        resolve.Selected = resolve.Files[0];
        app.Answer = _ => MessageBoxResult.OK;

        resolve.LocalNameInput = "作り物の商品";
        Assert.True(resolve.AssignByShortcut());
        await app.SettleAsync();

        Assert.Single(resolve.Files);
        Assert.Equal("先に商品IDを確認してください。", resolve.StatusText);
    });

    [Fact]
    public void 主のボタンは下のバーにあり_タブで出し分け_進み具合と順番待ちはタブの外にある()
    {
        var xaml = XDocument.Load(ResolveViewPath());
        var bar = Assert.Single(xaml.Descendants(), element => (string?)element.Attribute("AutomationProperties.AutomationId") == "ResolveActionBar");
        Assert.Equal("Bottom", (string?)bar.Attribute("DockPanel.Dock"));

        foreach (var (id, tab) in new[] { ("ResolveAssign", "IsBoothTab"), ("ResolveRegisterLocal", "IsLocalTab"), ("ResolveRegisterFolder", "IsFolderTab") })
        {
            var button = Assert.Single(xaml.Descendants(), element => (string?)element.Attribute("AutomationProperties.AutomationId") == id);
            Assert.Contains(bar, button.Ancestors());
            Assert.Contains(button.Ancestors(), ancestor => ((string?)ancestor.Attribute("Visibility") ?? "").Contains("{Binding " + tab + ","));
        }

        foreach (var flag in new[] { "IsRegisteringInDecision", "IsRegisteringLocal", "IsRegisteringFolder", "IsTargetWaiting" })
        {
            var strip = Assert.Single(xaml.Descendants(), element => ((string?)element.Attribute("Visibility") ?? "").Contains("{Binding " + flag + ","));
            Assert.Contains(bar, strip.Ancestors());
            Assert.DoesNotContain(strip.Ancestors().TakeWhile(ancestor => ancestor != bar),
                ancestor => ((string?)ancestor.Attribute("Visibility") ?? "").Contains("Tab,"));
        }

        // 流す欄より前に書く（DockPanel の最後の子が残りを埋める）
        var dock = bar.Parent!;
        Assert.Equal("ScrollViewer", dock.Elements().Last().Name.LocalName);

        // 候補の欄は畳まない（畳む理由だった下の「その他」はタブへ移った）
        Assert.DoesNotContain(xaml.Descendants(), element => (string?)element.Attribute("AutomationProperties.AutomationId") == "ResolveCandidatesExpander");
    }

    private static string ResolveViewPath([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(here)!, "..", "Chmonos.App", "Views", "ResolveView.xaml");
}

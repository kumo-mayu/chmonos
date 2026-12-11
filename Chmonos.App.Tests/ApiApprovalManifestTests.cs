using System.Text.Json;
using Chmonos.Api;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// 許しの窓の manifest の節（docs/spec/plugin-manifest.md「窓」）：版・欄・メニューの項目・起動のコマンドラインと、節を出す条件・文言。
/// 起動できない行（exe を引けない・ブラウザのページ・UNC）にはコマンドラインを出さない。
/// メニューの項目の節は「メニューの項目の許可」の窓と同じ部品なので、部品にした後も許し直しの窓が同じ中身を出すかも見る。名前・パスは作り物
/// </summary>
public sealed class ApiApprovalManifestTests
{
    private const string Exe = @"C:\作り物\道具\pwsh.exe";

    private static PluginManifest Manifest()
    {
        using var document = JsonDocument.Parse("""
            { "manifestVersion": 1, "name": "作り物の道具", "version": "0.4.0", "namespace": "outfit-checker", "scopes": ["extensions"],
              "schema": { "label": "作り物の欄", "fields": [ { "key": "fitsWell", "label": "よく合う", "type": "bool", "editable": true }, { "key": "note", "label": "メモ", "type": "text" } ] },
              "menu": { "items": [ { "id": "preview", "label": "確認", "where": ["item"], "needs": ["name"] } ] },
              "launch": { "args": ["-File", "C:/作り物/台本 置き場/run.ps1"] } }
            """);
        return PluginManifests.Check(document.RootElement);
    }

    private static ApiClientApprovalViewModel Model(string? exe, string? origin = null, PluginManifest? manifest = null)
        => new(new ApiClientRequestInfo("作り物の道具", exe, origin, [ApiScopes.Extensions], Replaces: false, Namespace: "outfit-checker", Manifest: manifest ?? Manifest()));

    [Fact]
    public void 押した時に聞く項目は詳細の渡す情報の後ろに聞く事を並べる()
    {
        using var document = JsonDocument.Parse("""
            { "manifestVersion": 1, "name": "作り物の道具", "namespace": "outfit-checker", "scopes": ["extensions"],
              "menu": { "items": [
                { "id": "try", "label": "試着", "where": ["item"],
                  "ask": [ { "id": "pkg", "type": "unityPackage", "label": "入れる物" }, { "id": "shot", "type": "image" },
                           { "id": "note", "type": "text", "label": "メモ" }, { "id": "mode", "type": "choice", "label": "形", "options": ["a", "b"] } ] },
                { "id": "plain", "label": "確認", "where": ["item"] } ] } }
            """);
        var model = Model(Exe, manifest: PluginManifests.Check(document.RootElement));

        // 商品から選ぶ物は種類を添える（名前が無ければ種類だけ）。聞かない項目の行は今のまま
        Assert.Equal(
            [
                new PluginMenuApprovalLine("試着", "渡す情報：商品ID　押した時に聞く事：入れる物（unitypackage）・画像・メモ・形"),
                new PluginMenuApprovalLine("確認", "渡す情報：商品ID"),
            ],
            model.MenuNeedsLines);
        Assert.All(model.MenuItems, item => Assert.DoesNotContain("押した時に聞く事", item.Detail, StringComparison.Ordinal));
    }

    [Fact]
    public void 聞く物だけを変えた項目は変わる行に聞く事を出す()
    {
        var before = PluginMenus.Parse(JsonDocument.Parse("""{ "items": [ { "id": "try", "label": "試着", "where": ["item"] } ] }""").RootElement);
        var after = PluginMenus.Parse(JsonDocument.Parse("""{ "items": [ { "id": "try", "label": "試着", "where": ["item"], "ask": [ { "id": "n", "type": "text", "label": "メモ" } ] } ] }""").RootElement);

        var lines = new PluginMenuChangeLines(PluginMenus.Diff(before, after));

        var line = Assert.Single(lines.Changed);
        Assert.Equal("表示する場所：商品の右クリック　渡す情報：商品ID　押した時に聞く事：メモ", line.Detail);
    }

    [Fact]
    public void manifestの版と欄とメニューと起動を用意する()
    {
        var model = Model(Exe);

        Assert.Equal("0.4.0", model.Version);
        Assert.Equal([new ApiClientApprovalField("よく合う", true), new ApiClientApprovalField("メモ", false)], model.Fields);
        var item = Assert.Single(model.MenuItems);
        Assert.Equal("確認", item.Label);
        // 基本は項目名と場所だけ。渡す情報は詳細の行へ
        Assert.DoesNotContain("渡す情報", item.Detail, StringComparison.Ordinal);
        Assert.StartsWith("表示する場所：", item.Detail, StringComparison.Ordinal);
        Assert.Equal([new PluginMenuApprovalLine("確認", "渡す情報：商品ID・名前")], model.MenuNeedsLines);
        Assert.Equal(Exe + " -File \"C:/作り物/台本 置き場/run.ps1\"", model.LaunchCommandLine);

        // 窓は1行目に実行ファイル、2行目から引数を1つずつ（空白を含む引数も1行）
        Assert.Equal(
            [new ApiClientLaunchLine(Exe, false), new ApiClientLaunchLine("-File", true), new ApiClientLaunchLine("\"C:/作り物/台本 置き場/run.ps1\"", true)],
            model.LaunchCommandLines);

        // 読み上げの名前（項目の ToString）は行の字そのもの（前は record の既定の形が読まれた）
        Assert.Equal(["-File", "\"C:/作り物/台本 置き場/run.ps1\""], model.LaunchCommandLines.Skip(1).Select(line => line.ToString()));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(Exe, "http://localhost:5173")]
    [InlineData(@"\\作り物\共有\Tool.exe", null)]
    public void 起動できない行にはコマンドラインを出さない(string? exe, string? origin)
        => Assert.Null(Model(exe, origin).LaunchCommandLine);

    [Fact]
    public void 今の形の求めでは節の中身は空()
    {
        var model = new ApiClientApprovalViewModel(new ApiClientRequestInfo("作り物の道具", Exe, null, [], Replaces: false));

        Assert.Null(model.Version);
        Assert.Empty(model.Fields);
        Assert.Empty(model.MenuItems);
        Assert.Null(model.LaunchCommandLine);

        // 節はどれも出さない（今の窓の見た目のまま）
        Assert.False(model.HasFields);
        Assert.False(model.HasMenu);
        Assert.False(model.HasLaunch);
        Assert.False(model.HasMenuNeeds);
    }

    [Fact]
    public void manifestの節を出し_欄の数と起動のコマンドを言う()
    {
        var model = Model(Exe);

        Assert.True(model.HasFields);
        Assert.Equal("専用の欄を2個（うち1個は編集可）", model.FieldsText);
        Assert.True(model.HasMenu);
        Assert.True(model.HasLaunch);
        Assert.True(model.CanLaunch);
        Assert.Equal("メニューを押した時に、このソフトを起動します。", model.LaunchText);

        // 引数は詳細へ（実行ファイルは身元の欄と同じ物なので繰り返さない）
        Assert.Equal(["-File", "\"C:/作り物/台本 置き場/run.ps1\""], model.LaunchArgLines.Select(line => line.Text));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(Exe, "http://localhost:5173")]
    [InlineData(@"\\作り物\共有\Tool.exe", null)]
    public void 起動を求めたが起動できない行は_節を出して自分で起動するよう言う(string? exe, string? origin)
    {
        var model = Model(exe, origin);

        // 起動できない行は基本に何も出さない（「自分で起動してから」の文は無くした）
        Assert.True(model.HasLaunch);
        Assert.False(model.CanLaunch);
        Assert.Empty(model.LaunchArgLines);
    }

    /// <summary>送り直しの窓：前に tags・extensions を許し、menu は preview の1つ。manifest は見張りを足し、項目を1つ足す。</summary>
    private static ApiClientApprovalViewModel UpdateModel(
        IReadOnlyList<string> scopes, string menu, PluginManifestLaunch? approvedLaunch = null, string? exeAfter = Exe, string name = "作り物の道具")
    {
        using var document = JsonDocument.Parse($$"""
            { "manifestVersion": 1, "name": "{{name}}", "version": "0.5.0", "namespace": "outfit-checker", "scopes": {{JsonSerializer.Serialize(scopes)}},
              "schema": { "label": "作り物の欄", "fields": [ { "key": "fitsWell", "label": "よく合う", "type": "bool" } ] },
              "menu": { "items": {{menu}} }, "launch": { "args": ["--from-chmonos"] } }
            """);
        var manifest = PluginManifests.Check(document.RootElement);
        var before = new[] { new Chmonos.Query.PluginMenuItemRef("preview", "確認", ["item"], null, ["name"], []) };
        var row = new ApiClientRecord
        {
            Id = "row", Name = "作り物の道具", ExePath = Exe, Namespace = "outfit-checker",
            Scopes = [ApiScopes.Tags, ApiScopes.Extensions], AskedScopes = [ApiScopes.Tags, ApiScopes.Extensions], Menu = PluginMenus.ToRecords(before),
        };
        var change = PluginManifestUpdates.Compare(row, before, approvedLaunch ?? manifest.Launch, manifest, exeAfter);
        return new(new ApiClientRequestInfo(row.Name, row.ExePath, null, change.AddedScopes, Replaces: false, Manifest: manifest, Change: change));
    }

    private const string PreviewItem = """{ "id": "preview", "label": "確認", "where": ["item"], "needs": ["name"] }""";

    [Fact]
    public void 送り直しの窓は_増えた所だけを出し_ほかは前のままと言う()
    {
        var model = UpdateModel(
            [ApiScopes.Tags, ApiScopes.Extensions, ApiScopes.WatchItemOpened],
            $$"""[ {{PreviewItem}}, { "id": "open", "label": "開く", "where": ["item"] } ]""");

        Assert.True(model.IsUpdate);
        Assert.Equal("「作り物の道具」 0.5.0 の許可の変更", model.Heading);

        // 増えた見張りだけを選ばせ、前から許している種類は1行に
        Assert.False(model.ShowsWriteSection);
        Assert.Equal([ApiScopes.WatchItemOpened], model.Watches.Select(choice => choice.Scope));
        Assert.True(model.HasKept);
        Assert.Equal("許可済み：タグ・属性・メモ・ソフトの情報の置き場", model.KeptText);

        // 足した項目だけ。欄（聞かない）・置き場（変わらない）・起動（変わらない）は出さない
        Assert.Equal("開く", Assert.Single(model.MenuItems).Label);
        Assert.Empty(model.MenuLines.Changed);
        Assert.False(model.HasFields);
        Assert.False(model.HasNamespace);
        Assert.False(model.HasLaunch);
        Assert.False(model.Replaces);

        // 許すと、増えた種類のうち選んだ物だけを答える
        Assert.Equal([ApiScopes.WatchItemOpened], model.Approve().Scopes);
    }

    [Fact]
    public void 送り直しで増えた書き込みがあれば_変更の節に増えた物だけを出す()
    {
        var model = UpdateModel([ApiScopes.Tags, ApiScopes.Extensions, ApiScopes.Marks], $"[ {PreviewItem} ]");

        Assert.True(model.ShowsWriteSection);
        Assert.Equal([ApiScopes.Marks], model.Scopes.Select(choice => choice.Scope));
        Assert.False(model.HasMenu);
    }

    [Fact]
    public void 送り直しで名前を変えたら_見出しは前の名前のまま_名前の節に前と今を並べる()
    {
        var model = UpdateModel([ApiScopes.Tags, ApiScopes.Extensions], $"[ {PreviewItem} ]", name: "作り物の道具 Pro");

        Assert.Equal("「作り物の道具」 0.5.0 の許可の変更", model.Heading);
        Assert.True(model.HasRename);
        Assert.Equal("作り物の道具 → 作り物の道具 Pro", model.RenameText);

        // 名前だけの変更：ほかの節は出さない
        Assert.False(model.ShowsWriteSection);
        Assert.False(model.HasMenu);
        Assert.False(model.HasLaunch);
        Assert.False(model.HasKept);
    }

    [Fact]
    public void 送り直しで名前が同じなら名前の節を出さない()
        => Assert.False(UpdateModel([ApiScopes.Tags, ApiScopes.Extensions, ApiScopes.Marks], $"[ {PreviewItem} ]").HasRename);

    [Fact]
    public void 送り直しで起動のexeが変わったら_前と今を並べる()
    {
        const string moved = @"C:\作り物\新しい場所\pwsh.exe";
        var model = UpdateModel([ApiScopes.Tags, ApiScopes.Extensions], $"[ {PreviewItem} ]", exeAfter: moved);

        Assert.True(model.HasLaunch);
        Assert.Equal(moved + " --from-chmonos", model.LaunchCommandLine);
        Assert.Equal(Exe, model.LaunchExeBefore);
        Assert.Equal(moved, model.LaunchExeAfter);
        Assert.False(model.HasKept);
    }

    [Fact]
    public Task 送り直しの窓は_ほかは前のままの1行を出し_初回の窓は出さない() => UiThread.Run(async () =>
    {
        foreach (var (model, shown) in new[] { (UpdateModel([ApiScopes.Tags, ApiScopes.Extensions, ApiScopes.Marks], $"[ {PreviewItem} ]"), true), (Model(Exe), false) })
        {
            var window = new ApiClientApprovalDialog(model, owner: null);
            try
            {
                await UiThread.Settle();
                var line = Descendants(window).OfType<System.Windows.Controls.TextBlock>()
                    .Single(block => System.Windows.Automation.AutomationProperties.GetAutomationId(block) == "ApiApproval.Unchanged");
                Assert.Equal("ほかは前に許可したままです。", line.Text);
                Assert.Equal(shown, line.Visibility == System.Windows.Visibility.Visible);
            }
            finally
            {
                window.Close();
            }
        }
    });

    private static IEnumerable<System.Windows.DependencyObject> Descendants(System.Windows.DependencyObject root)
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            yield return child;
            foreach (var grand in Descendants(child))
            {
                yield return grand;
            }
        }
    }

    [Fact]
    public void 欄もメニューも起動も無いmanifestは_その節を出さない()
    {
        using var document = JsonDocument.Parse("""{ "manifestVersion": 1, "name": "作り物の道具", "scopes": ["marks"] }""");
        var model = Model(Exe, manifest: PluginManifests.Check(document.RootElement));

        Assert.Null(model.Version);
        Assert.False(model.HasFields);
        Assert.False(model.HasMenu);
        Assert.False(model.HasLaunch);
    }

    [Fact]
    public void 見出しは名前と版から作り_版が無ければ名前だけにする()
    {
        Assert.Equal("「作り物の道具」 0.4.0 のAPI利用許可", Model(Exe).Heading);
        using var document = JsonDocument.Parse("""{ "manifestVersion": 1, "name": "作り物の道具", "scopes": ["marks"] }""");
        Assert.Equal("「作り物の道具」のAPI利用許可", Model(Exe, manifest: PluginManifests.Check(document.RootElement)).Heading);
    }

    [Fact]
    public void 基本には身元をファイル名だけで出し_フルパスとオリジンは詳細へ()
    {
        var exe = Model(Exe);
        Assert.Equal(("実行ファイル", "pwsh.exe", true), (exe.IdentityLabel, exe.IdentityText, exe.IdentityVerified));
        Assert.True(exe.ShowsExePathDetail);
        Assert.Equal(Exe, exe.ExePathText);
        Assert.False(exe.ShowsOriginDetail);

        // exe もオリジンもある時は、身元は exe で、オリジンは詳細
        var both = Model(Exe, "http://localhost:5173");
        Assert.Equal("pwsh.exe", both.IdentityText);
        Assert.True(both.ShowsOriginDetail);

        // exe が無いブラウザのページは、オリジンが身元
        var browser = Model(null, "http://localhost:5173");
        Assert.Equal(("オリジン", "http://localhost:5173", true), (browser.IdentityLabel, browser.IdentityText, browser.IdentityVerified));
        Assert.False(browser.ShowsExePathDetail);
        Assert.False(browser.ShowsOriginDetail);

        // どちらも確かめられない時は、確かめられない旨を警告の色で基本に出す
        var unknown = Model(null);
        Assert.Equal(("実行ファイル", "確かめられませんでした", false), (unknown.IdentityLabel, unknown.IdentityText, unknown.IdentityVerified));
    }

    [Fact]
    public void 欄の要約は編集可が無ければ括弧を付けず_詳細は入れる物がある時だけ出す()
    {
        using var document = JsonDocument.Parse("""
            { "manifestVersion": 1, "name": "作り物の道具", "namespace": "outfit-checker", "scopes": ["extensions"],
              "schema": { "label": "作り物の欄", "fields": [ { "key": "note", "label": "メモ", "type": "text" } ] } }
            """);
        Assert.Equal("専用の欄を1個", Model(Exe, manifest: PluginManifests.Check(document.RootElement)).FieldsText);

        Assert.True(Model(Exe).HasDetails);
        Assert.False(new ApiClientApprovalViewModel(new ApiClientRequestInfo("作り物の道具", null, null, [], Replaces: false)).HasDetails);
    }

    [Fact]
    public void 読み取りだけの時の1行は_見張りがあれば言わない()
        => Assert.Equal(
            ("読み取りだけを許可します。", "変更は求めていません。"),
            (new ApiClientApprovalViewModel(new ApiClientRequestInfo("作り物の道具", null, null, [], Replaces: false)).NoScopesText,
             new ApiClientApprovalViewModel(new ApiClientRequestInfo("作り物の道具", null, null, [ApiScopes.WatchItemOpened], Replaces: false)).NoScopesText));

    [Fact]
    public Task 許しの窓のメニューの節は共通の部品で_自分では送らず窓全体で送る() => UiThread.Run(async () =>
    {
        var model = Model(Exe);
        var window = new ApiClientApprovalDialog(model, owner: null);
        try
        {
            // 窓を出さずに作ると、部品の DataContext の結び付きは画面のスレッドが空くまで付かない（待たないと、窓の物と同じにならなかった）
            await UiThread.Settle();

            var section = Assert.IsType<PluginMenuChangeView>(window.FindName("MenuChange"));
            Assert.Same(model.MenuLines, section.DataContext);

            // 詳細は既定で畳む（Expander なので Tab で寄せて Space・Enter で開ける）
            var details = Assert.IsType<System.Windows.Controls.Expander>(window.FindName("Details"));
            Assert.False(details.IsExpanded);
            Assert.True(details.Focusable);
            // 内側に送る枠を残すと、送れない時も枠がホイールを受け取り、並びの上で窓全体が送れなくなる
            Assert.False(section.ScrollsOwnList);
            Assert.IsNotType<System.Windows.Controls.ScrollViewer>(section.Content);
            Assert.Equal("メニューに追加する項目", section.AddedHeading);
            Assert.Equal(model.MenuItems, section.AddedList.Items.Cast<PluginMenuApprovalLine>());
            Assert.Empty(section.ChangedList.Items);
            Assert.Empty(section.RemovedList.Items);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task メニューの項目の許可の窓は_共通の部品にした後も足す変わる消えるを同じに出す() => UiThread.Run(async () =>
    {
        var change = new PluginMenuChange(
            [new PluginMenuLine("preview", "プレビュー", null, ["item", "selection"], ["files"], null)],
            [new PluginMenuLine("csv", "CSV", "書き出す", ["selection"], [], null)],
            [new PluginMenuLine("old", "古い項目", null, ["item"], ["name"], null)]);
        var model = new PluginMenuApprovalViewModel(new PluginMenuRequestInfo("作り物の道具", null, null, change, IsFirst: false));
        var window = new PluginMenuApprovalDialog(model, owner: null);
        try
        {
            await UiThread.Settle();

            var section = Assert.IsType<PluginMenuChangeView>(window.FindName("MenuChange"));
            Assert.Same(model.Lines, section.DataContext);
            Assert.True(section.ScrollsOwnList);
            Assert.Equal(340, Assert.IsType<System.Windows.Controls.ScrollViewer>(section.Content).MaxHeight);
            Assert.Equal("追加する項目", section.AddedHeading);
            Assert.Equal(
                [new PluginMenuApprovalLine("プレビュー", "表示する場所：商品の右クリック・複数選択のバー　渡す情報：商品ID・ファイルの場所")],
                section.AddedList.Items.Cast<PluginMenuApprovalLine>());
            Assert.Equal(
                [new PluginMenuApprovalLine("書き出す ▸ CSV", "表示する場所：複数選択のバー　渡す情報：商品ID")],
                section.ChangedList.Items.Cast<PluginMenuApprovalLine>());
            Assert.Equal(
                [new PluginMenuApprovalLine("古い項目", "表示する場所：商品の右クリック")],
                section.RemovedList.Items.Cast<PluginMenuApprovalLine>());
        }
        finally
        {
            window.Close();
        }
    });
}

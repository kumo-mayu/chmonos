using System.Text.Json;
using Chmonos.Api;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// 許しの窓の manifest の節の中身（docs/spec/plugin-manifest.md「窓」。見た目は後の commit）：版・欄・メニューの項目・起動のコマンドライン。
/// 起動できない行（exe を引けない・ブラウザのページ・UNC）にはコマンドラインを出さない。名前・パスは作り物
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
    public void manifestの版と欄とメニューと起動を用意する()
    {
        var model = Model(Exe);

        Assert.Equal("0.4.0", model.Version);
        Assert.Equal([new ApiClientApprovalField("よく合う", true), new ApiClientApprovalField("メモ", false)], model.Fields);
        var item = Assert.Single(model.MenuItems);
        Assert.Equal("確認", item.Label);
        Assert.Contains("渡す情報：", item.Detail, StringComparison.Ordinal);
        Assert.Equal(Exe + " -File \"C:/作り物/台本 置き場/run.ps1\"", model.LaunchCommandLine);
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
    }
}

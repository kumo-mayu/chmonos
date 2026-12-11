using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Chmonos.Api;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace ViewShot;

/// <summary>
/// manifest を受けた「APIの利用の許可」の窓（docs/spec/plugin-manifest.md「窓」）：バージョン・欄・メニューの項目・押した時の起動の節。
/// 窓は出さずに描くので、作業領域の8割の頭打ちは窓の大きさの上限を場面で入れて写す（多い時）。名前・パス・欄は作り物
/// </summary>
internal static partial class Scenes
{
    /// <summary>
    /// 多い時の窓の高さの上限。1366×768・125% の作業領域（高さ約576 DIP。DialogFit の冒頭）の8割。
    /// いちばん狭い画面で、ボタンが送りの外に残って押せるかを見る
    /// </summary>
    private const double SmallScreenMaxHeight = 576 * Chmonos.App.Views.ApiClientApprovalDialog.ManifestHeightShare;

    private const string ManifestExe = @"C:\Users\Example\AppData\Local\Programs\SampleChecker\SampleChecker.exe";

    private const string PwshExe = @"C:\Program Files\PowerShell\7\pwsh.exe";

    private static IEnumerable<Scene> ApiManifestScenes =>
    [
        // 元に戻せない書き込みの確かめの窓（docs/spec/local-api-organize.md）。信頼のボタンありと、api.json のトークン（信頼のボタン無し）
        ConfirmShot("api-confirm-merge-tags", "APIの確かめの窓：ユーザータグを3件統合（信頼して実行あり）", canTrust: true,
            "次の 3 件のユーザータグを統合します。付けていた商品と保存した検索の名前も書き換わり、元に戻せません。",
            ["「衣装／かわいい」→「衣装／可愛い」（商品 12 件）", "「衣装／カワイイ」→「衣装／可愛い」（商品 3 件）", "「作り物の長い大分類の名前を入れて折り返しを見る／小分類」→「作り物の長い大分類の名前を入れて折り返しを見る／別の小分類」（商品 1 件）"]),
        ConfirmShot("api-confirm-delete-legacy", "APIの確かめの窓：改変を1件削除（api.json のトークン・信頼のボタン無し）", canTrust: false,
            "次の 1 件の改変を削除します。元に戻せません。",
            ["作り物の改変（作り物のアバター）"]),
        // 初回の manifest：バージョン・置き場・変更2つ・知らせる操作1つ・欄3つ（1つは人も直せる）・メニューの項目2つ。起動は求めていない
        ManifestApproval("api-client-approval-manifest", "APIの利用の許可の窓：初回の manifest（バージョン・欄3つ・メニューの項目2つ）", ManifestExe, null, """
            { "manifestVersion": 1, "name": "作り物の着せ替え確認", "version": "1.2.0", "namespace": "outfit-checker",
              "scopes": ["extensions", "marks", "watch.itemOpened"],
              "schema": { "label": "着せ替え確認", "fields": [
                { "key": "fitsWell", "label": "よく合う", "type": "bool", "editable": true },
                { "key": "checkedAt", "label": "確かめた日", "type": "date" },
                { "key": "note", "label": "確認のメモ", "type": "text" } ] },
              "menu": { "items": [
                { "id": "preview", "label": "衣装をプレビュー", "where": ["item", "selection"], "needs": ["name", "files", "avatars"] },
                { "id": "export", "label": "書き出す", "children": [ { "id": "csv", "label": "CSV", "where": ["selection"], "needs": ["name"] } ] } ] } }
            """),

        ManifestApproval("api-client-approval-manifest-details", "APIの利用の許可の窓：初回の manifest（詳細を開いた）", ManifestExe, null, """
            { "manifestVersion": 1, "name": "作り物の着せ替え確認", "version": "1.2.0", "namespace": "outfit-checker",
              "scopes": ["extensions", "marks", "watch.itemOpened"],
              "schema": { "label": "着せ替え確認", "fields": [
                { "key": "fitsWell", "label": "よく合う", "type": "bool", "editable": true },
                { "key": "checkedAt", "label": "確かめた日", "type": "date" },
                { "key": "note", "label": "確認のメモ", "type": "text" } ] },
              "menu": { "items": [
                { "id": "preview", "label": "衣装をプレビュー", "where": ["item", "selection"], "needs": ["name", "files", "avatars"] },
                { "id": "export", "label": "書き出す", "children": [ { "id": "csv", "label": "CSV", "where": ["selection"], "needs": ["name"] } ] } ] },
              "launch": { "args": ["-NoProfile", "-File", "C:/Users/Example/Documents/作り物 の 台本/export-tool.ps1"] } }
            """, expandDetails: true),

        // 押した時に聞く項目（docs/spec/plugin-menu-ask.md）：詳細の渡す情報の後ろに「押した時に聞く事」が続き、長くても折り返すか
        ManifestApproval("api-client-approval-manifest-ask", "APIの利用の許可の窓：押した時に聞く項目（詳細を開いた・聞く物4つ）", ManifestExe, null, """
            { "manifestVersion": 1, "name": "作り物の試着", "version": "1.3.0", "namespace": "try-on",
              "scopes": ["extensions"],
              "menu": { "items": [
                { "id": "try", "label": "衣装を試着", "where": ["item"], "needs": ["name"],
                  "ask": [ { "id": "pkg", "type": "unityPackage", "label": "入れる衣装" }, { "id": "shot", "type": "image" },
                           { "id": "scale", "type": "number", "label": "大きさ", "min": 0.5, "max": 2 },
                           { "id": "pose", "type": "choice", "label": "ポーズ", "options": ["立ち", "座り"] } ] },
                { "id": "copy", "label": "名前をコピー", "where": ["item", "selection"], "needs": ["name"] } ] } }
            """, expandDetails: true),

        // 上限いっぱい：項目32個・欄64個・起動あり。いちばん狭い画面の8割で、全体が送られ、ボタンが外に残るか（上の端と下の端）
        ManifestApproval("api-client-approval-manifest-many", "APIの利用の許可の窓：項目32個・欄64個・起動あり（狭い画面の8割・上の端）", PwshExe, null, ManyManifest(), maxHeight: SmallScreenMaxHeight),
        ManifestApproval("api-client-approval-manifest-many-end", "APIの利用の許可の窓：項目32個・欄64個・起動あり（狭い画面の8割・下の端まで送った）", PwshExe, null, ManyManifest(), maxHeight: SmallScreenMaxHeight, scrollToEnd: true),

        ManifestApproval("api-client-approval-manifest-many-details", "APIの利用の許可の窓：項目32個・欄64個・起動あり（詳細を開いた・狭い画面の8割・下の端まで送った）", PwshExe, null, ManyManifest(), maxHeight: SmallScreenMaxHeight, scrollToEnd: true, expandDetails: true),

        // 起動あり：通訳の exe（pwsh）と、空白を含む台本の場所。コマンドライン全体を出す
        ManifestApproval("api-client-approval-manifest-launch", "APIの利用の許可の窓：押した時の起動（pwsh の台本・空白を含む引数）", PwshExe, null, """
            { "manifestVersion": 1, "name": "作り物の書き出し", "version": "0.4.0", "namespace": "sample-export", "scopes": ["extensions"],
              "menu": { "items": [ { "id": "export", "label": "書き出す", "where": ["item"], "needs": ["name", "files"] } ] },
              "launch": { "args": ["-NoProfile", "-File", "C:/Users/Example/Documents/作り物 の 台本/export-tool.ps1", "--mode", "menu"] } }
            """),

        // 起動を求めたが、exe を引けなかった（起動できない行）。コマンドは出さず、動いている間だけ使えると言う
        ManifestApproval("api-client-approval-manifest-launch-unavailable", "APIの利用の許可の窓：起動を求めたが実行ファイルを確かめられなかった", null, null, """
            { "manifestVersion": 1, "name": "作り物の書き出し", "version": "0.4.0", "namespace": "sample-export", "scopes": ["extensions"],
              "menu": { "items": [ { "id": "export", "label": "書き出す", "where": ["item"], "needs": ["name"] } ] },
              "launch": { "args": ["--mode", "menu"] } }
            """),

        // 名前空間の知らせ（場所が変わった）と一緒：狭い画面の8割でも、知らせの段が送らずに見える所に残るか
        new Scene("api-client-approval-manifest-moved", "APIの利用の許可の窓：manifest と名前空間の知らせ（実行ファイルの場所が変わった・狭い画面の8割）", context =>
        {
            var request = new ApiClientRequestInfo(
                "作り物の着せ替え確認", @"D:\Tools\SampleChecker-2.0\SampleChecker.exe", null,
                [ApiScopes.Extensions], Replaces: false, Namespace: "outfit-checker",
                Claim: new NamespaceClaimState(NamespaceClaim.Moved, new ApiClientRowStamp("row", "extensions"), new ApiNamespaceOwner
                {
                    Namespace = "outfit-checker",
                    Name = "作り物の着せ替え確認",
                    ExePath = ManifestExe,
                }),
                Manifest: ParseManifest("""
                    { "manifestVersion": 1, "name": "作り物の着せ替え確認", "version": "2.0.0", "namespace": "outfit-checker", "scopes": ["extensions"],
                      "schema": { "label": "着せ替え確認", "fields": [ { "key": "fitsWell", "label": "よく合う", "type": "bool", "editable": true } ] },
                      "menu": { "items": [ { "id": "preview", "label": "衣装をプレビュー", "where": ["item"], "needs": ["name"] } ] },
                      "launch": { "args": [] } }
                    """));
            return Task.FromResult(ManifestShot(request, maxHeight: SmallScreenMaxHeight, scrollToEnd: false));
        })
        {
            Width = null,
            Height = null,
        },

        // 送り直し（PUT /v1/clients/me/manifest）：増えた種類2つ・メニューの項目が足す・変わる・なくなる・起動する exe が変わった。
        // 変わらない節（欄・置き場）は出さず、「ほかは前に許可したままです。」を添える
        new Scene("api-client-approval-manifest-update", "APIの利用の許可の窓：manifest の送り直し（増えた所だけ・ほかは前のまま）", context =>
        {
            var row = new ApiClientRecord
            {
                Id = "row", Name = "作り物の着せ替え確認", ExePath = ManifestExe, Namespace = "outfit-checker",
                Scopes = [ApiScopes.Extensions, ApiScopes.Marks], AskedScopes = [ApiScopes.Extensions, ApiScopes.Marks],
            };
            var before = ParseManifest("""
                { "manifestVersion": 1, "name": "作り物の着せ替え確認", "namespace": "outfit-checker", "scopes": ["extensions", "marks"],
                  "menu": { "items": [
                    { "id": "preview", "label": "衣装をプレビュー", "where": ["item"], "needs": ["name"] },
                    { "id": "old", "label": "古い操作", "where": ["item"] } ] },
                  "launch": { "args": ["--from-chmonos"] } }
                """);
            var manifest = ParseManifest("""
                { "manifestVersion": 1, "name": "作り物の着せ替え確認", "version": "2.1.0", "namespace": "outfit-checker",
                  "scopes": ["extensions", "marks", "tags", "watch.itemOpened"],
                  "schema": { "label": "着せ替え確認", "fields": [ { "key": "fitsWell", "label": "よく合う", "type": "bool", "editable": true } ] },
                  "menu": { "items": [
                    { "id": "preview", "label": "衣装をプレビュー", "where": ["item", "selection"], "needs": ["name", "files"] },
                    { "id": "compare", "label": "並べて比べる", "where": ["selection"], "needs": ["name"] } ] },
                  "launch": { "args": ["--from-chmonos"] } }
                """);
            const string movedExe = @"D:\Tools\SampleChecker-2.1\SampleChecker.exe";
            var change = PluginManifestUpdates.Compare(row with { Menu = PluginMenus.ToRecords(before.Menu!) }, before.Menu!, before.Launch, manifest, movedExe);
            var request = new ApiClientRequestInfo(
                row.Name, row.ExePath, null, change.AddedScopes, Replaces: false, Manifest: manifest, Change: change);
            return Task.FromResult(ManifestShot(request, maxHeight: null, scrollToEnd: false));
        })
        {
            Width = null,
            Height = null,
        },

        // 送り直しで名前だけを変えた（ユーザ判断 2026-12-01）：節がほぼ無い最小の窓。名前の節と「ほかは前に許可したままです。」の間を見る
        RenamedUpdate("api-client-approval-manifest-rename", "APIの利用の許可の窓：manifest の送り直しで名前だけを変えた", "作り物の着せ替え確認 Pro", []),

        // 名前と権限が一緒に変わった・長い名前の折り返し：1つの窓にまとめて出す
        RenamedUpdate(
            "api-client-approval-manifest-rename-mixed", "APIの利用の許可の窓：名前（長い）と権限を一緒に変えた送り直し",
            "作り物の着せ替え確認ツール（衣装とアバターの組み合わせをまとめて確かめる版）", [ApiScopes.Tags]),
    ];

    private static Scene RenamedUpdate(string name, string title, string newName, IReadOnlyList<string> extra)
        => new(name, title, context =>
        {
            var row = new ApiClientRecord
            {
                Id = "row", Name = "作り物の着せ替え確認", ExePath = ManifestExe, Namespace = "outfit-checker",
                Scopes = [ApiScopes.Extensions], AskedScopes = [ApiScopes.Extensions],
            };
            var scopes = string.Join(", ", new[] { ApiScopes.Extensions }.Concat(extra).Select(scope => $"\"{scope}\""));
            var manifest = ParseManifest($$"""
                { "manifestVersion": 1, "name": "{{newName}}", "version": "2.0.0", "namespace": "outfit-checker", "scopes": [{{scopes}}] }
                """);
            var change = PluginManifestUpdates.Compare(row, [], null, manifest, ManifestExe);
            var request = new ApiClientRequestInfo(row.Name, row.ExePath, null, change.AddedScopes, Replaces: false, Manifest: manifest, Change: change);
            return Task.FromResult(ManifestShot(request, maxHeight: null, scrollToEnd: false));
        })
        {
            Width = null,
            Height = null,
        };

    private static Scene ConfirmShot(string name, string title, bool canTrust, string heading, string[] lines)
        => new(name, title, _ =>
        {
            var request = new ApiConfirmRequestInfo(canTrust ? "claude-code（MCP）" : "api.json のトークン", canTrust ? ManifestExe : null, null, heading, lines, canTrust);
            var window = new Chmonos.App.Views.ApiConfirmDialog(new ApiConfirmViewModel(request), owner: null);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        };

    private static Scene ManifestApproval(string name, string title, string? exe, string? origin, string json, double? maxHeight = null, bool scrollToEnd = false, bool expandDetails = false)
        => new(name, title, context =>
        {
            var manifest = ParseManifest(json);
            var request = new ApiClientRequestInfo(manifest.Name, exe, origin, manifest.Scopes, Replaces: false, Namespace: manifest.Namespace, Manifest: manifest);
            return Task.FromResult(ManifestShot(request, maxHeight, scrollToEnd, expandDetails));
        })
        {
            Width = null,
            Height = null,
        };

    private static Shot ManifestShot(ApiClientRequestInfo request, double? maxHeight, bool scrollToEnd, bool expandDetails = false)
    {
        var window = new Chmonos.App.Views.ApiClientApprovalDialog(new ApiClientApprovalViewModel(request), owner: null);

        // 「詳細を見る」は既定で畳むので、開いた姿は場面で開いて撮る
        ((Expander)window.FindName("Details")).IsExpanded = expandDetails;

        // 窓を出さないので DialogFit の頭打ち（窓ができた所で入れる）が来ない。上限を先に入れて、Unwrap に写させる
        if (maxHeight is { } max)
        {
            window.MaxHeight = max;
        }

        var body = (ScrollViewer)window.FindName("Body");
        var root = SceneContext.Unwrap(window);
        return new Shot(root)
        {
            Arrange = scrollToEnd
                ? () =>
                {
                    root.UpdateLayout();
                    body.ScrollToEnd();
                    root.UpdateLayout();
                    return Task.CompletedTask;
                }
                : null,
        };
    }

    private static PluginManifest ParseManifest(string json)
    {
        using var document = JsonDocument.Parse(json);
        return PluginManifests.Check(document.RootElement);
    }

    /// <summary>
    /// 項目32個（下の段の親も1個に数える。1つ目の段は16個までなので、14個と親2つ・親ごとに下の段8個）・欄64個（3つおきに人も直せる）・起動あり。
    /// </summary>
    private static string ManyManifest()
    {
        static string Leaf(int index) => $$"""{ "id": "a{{index}}", "label": "作り物の操作 {{index}}", "where": ["item"], "needs": ["name"] }""";
        static string Group(string id, string label, int from)
            => $$"""{ "id": "{{id}}", "label": "{{label}}", "children": [{{string.Join(",", Enumerable.Range(from, 8).Select(Leaf))}}] }""";
        var items = string.Join(",", Enumerable.Range(1, 14).Select(Leaf).Append(Group("g1", "まとめA", 15)).Append(Group("g2", "まとめB", 23)));
        var fields = string.Join(",", Enumerable.Range(1, ExtensionLimits.Fields).Select(index =>
            $$"""{ "key": "field{{index}}", "label": "作り物の欄 {{index}}", "type": "text"{{(index % 3 == 0 ? ", \"editable\": true" : string.Empty)}} }"""));
        var json = new StringBuilder();
        json.Append("""{ "manifestVersion": 1, "name": "作り物の大きな道具", "version": "3.10.2", "namespace": "big-tool", "scopes": ["extensions", "marks", "tags"],""");
        json.Append($$""" "schema": { "label": "大きな道具", "fields": [{{fields}}] }, "menu": { "items": [{{items}}] },""");
        json.Append(""" "launch": { "args": ["-NoProfile", "-File", "C:/Users/Example/Documents/big-tool/run.ps1"] } }""");
        return json.ToString();
    }
}

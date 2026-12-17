using System.IO;
using System.Text.Json;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>
/// 「プラグインの情報」の行（docs/spec/local-api-extensions.md「名前空間の決まり・画面・上限」）：型ごとの書き方・group のまとめ・
/// 出さない物（メモ欄・隠した欄・消している途中の欄・宣言の無い名前空間）・値が無ければ節を出さない事。名前空間・欄・値は作り物
/// </summary>
public sealed class ExtensionRowsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-ext-rows-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static ExtensionField Field(string key, string type, string? group = null, string? unit = null)
        => new() { Key = key, Label = key + "の名前", Type = type, Group = group, Unit = unit };

    private static string? Avatars(string id) => id == "4567" ? "作り物のアバター" : null;

    private static ExtensionValueRow? Row(ExtensionField field, string json) => ExtensionRows.Row(field, Json(json), Avatars);

    [Fact]
    public void 型ごとに普通の書き方で出す()
    {
        Assert.Equal("作り物の文", Row(Field("a", ExtensionFieldTypes.Text), "\"作り物の文\"")!.Text);
        Assert.Equal("70,000", Row(Field("a", ExtensionFieldTypes.Number), "70000")!.Text);
        Assert.Equal("1.25 MB", Row(Field("a", ExtensionFieldTypes.Number, unit: "MB"), "1.25")!.Text);
        Assert.Equal("はい", Row(Field("a", ExtensionFieldTypes.Bool), "true")!.Text);
        Assert.Equal("いいえ", Row(Field("a", ExtensionFieldTypes.Bool), "false")!.Text);
        Assert.Equal("2026-11-27", Row(Field("a", ExtensionFieldTypes.Date), "\"2026-11-27\"")!.Text);
        Assert.Equal("赤、青", Row(Field("a", ExtensionFieldTypes.TextList), "[\"赤\",\"青\"]")!.Text);

        var row = Row(Field("a", ExtensionFieldTypes.Text), "\"x\"")!;
        Assert.Equal("aの名前", row.Label);
        Assert.Equal(ExtensionRowKind.Text, row.Kind);
    }

    [Fact]
    public void 選択肢は宣言の表示名で出し_知らない値は値のまま出す()
    {
        var field = Field("a", ExtensionFieldTypes.Choice) with
        {
            Options = [new ExtensionChoice { Value = "ok", Label = "使える" }, new ExtensionChoice { Value = "ng", Label = "" }],
        };

        Assert.Equal("使える", Row(field, "\"ok\"")!.Text);
        Assert.Equal("ng", Row(field, "\"ng\"")!.Text);
        Assert.Equal("gone", Row(field, "\"gone\"")!.Text);
    }

    [Fact]
    public void URLは全体を見せ_httpとhttpsと手元のfileだけ押せる物にする()
    {
        var field = Field("a", ExtensionFieldTypes.Url);
        var link = Row(field, "\"https://www.example.com/path?q=1\"")!;
        Assert.Equal(ExtensionRowKind.Link, link.Kind);
        Assert.Equal("https://www.example.com/path?q=1", link.Text);
        Assert.False(link.IsLocalFile);

        var file = Row(field, "\"file:///C:/Tools/a.txt\"")!;
        Assert.Equal(ExtensionRowKind.Link, file.Kind);
        Assert.Equal("file:///C:/Tools/a.txt", file.Text);
        Assert.True(file.IsLocalFile);
        Assert.True(file.CanOpenWithApp);
        Assert.False(Row(field, "\"file:///C:/Tools/run.exe\"")!.CanOpenWithApp);

        foreach (var refused in new[] { "javascript:alert(1)", "file://server/share/a.txt" })
        {
            var row = Row(field, JsonSerializer.Serialize(refused))!;
            Assert.Equal(ExtensionRowKind.Text, row.Kind);
            Assert.Null(row.Link);
        }
    }

    [Fact]
    public void アバターは名前の札にし_登録簿に無いアバターはIDで出す()
    {
        var row = Row(Field("a", ExtensionFieldTypes.AvatarList), "[\"4567\",\"9999\"]")!;
        Assert.Equal(ExtensionRowKind.Names, row.Kind);
        Assert.Equal(["作り物のアバター", "9999"], row.Names.Select(name => name.Text));
        Assert.Equal([true, false], row.Names.Select(name => name.IsKnown));
    }

    [Fact]
    public void 表は最初の数行と残りの行の数()
    {
        var field = Field("t", ExtensionFieldTypes.Table) with
        {
            Columns = [Field("avatar", ExtensionFieldTypes.AvatarList), Field("fits", ExtensionFieldTypes.Bool), Field("memo", ExtensionFieldTypes.Text)],
        };
        var rows = string.Join(",", Enumerable.Range(0, ExtensionRows.TableRowsShown + 3).Select(i => $"{{\"avatar\":[\"4567\"],\"fits\":{(i % 2 == 0 ? "true" : "false")}}}"));

        var table = Row(field, $"[{rows}]")!.Table!;
        Assert.Equal(["avatarの名前", "fitsの名前", "memoの名前"], table.Headers);
        Assert.Equal(ExtensionRows.TableRowsShown, table.Rows.Count);
        Assert.Equal(["作り物のアバター", "はい", "—"], table.Rows[0]);
        Assert.Equal(3, table.MoreCount);
        Assert.Equal("残り 3 行を表示", table.MoreText);

        var few = Row(field, "[{\"fits\":true}]")!.Table!;
        Assert.False(few.HasMore);
    }

    [Fact]
    public void 残りn行を表示を押すと全部の行が出て_もう一度押すと最初の数行に戻る()
    {
        var field = Field("t", ExtensionFieldTypes.Table) with { Columns = [Field("memo", ExtensionFieldTypes.Text)] };
        var count = ExtensionRows.TableRowsShown + 3;
        var rows = string.Join(",", Enumerable.Range(0, count).Select(i => $"{{\"memo\":\"行{i}\"}}"));
        var table = Row(field, $"[{rows}]")!.Table!;
        var changed = new List<string?>();
        table.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Equal("残り 3 行を表示", table.ToggleText);
        Assert.Equal(ExtensionRows.TableRowsShown, table.RowsRevision);

        table.ToggleCommand.Execute(null);
        Assert.Equal(count, table.Rows.Count);
        Assert.Equal($"行{count - 1}", table.Rows[^1][0]);
        Assert.Equal(count, table.RowsRevision);
        Assert.Equal($"最初の {ExtensionRows.TableRowsShown} 行だけにする", table.ToggleText);
        Assert.Contains(nameof(ExtensionTable.RowsRevision), changed);

        table.ToggleCommand.Execute(null);
        Assert.Equal(ExtensionRows.TableRowsShown, table.Rows.Count);
        Assert.Equal("残り 3 行を表示", table.ToggleText);
    }

    [Fact]
    public void 登録簿にあるアバターの札だけ押せて_押すとそのアバターを開く()
    {
        var field = Field("a", ExtensionFieldTypes.AvatarList);
        var opened = new List<string>();
        var row = ExtensionRows.Row(field, Json("[\"4567\",\"9999\"]"), Avatars, opened.Add)!;

        var known = row.Names[0];
        var unknown = row.Names[1];
        Assert.True(known.CanOpen);
        Assert.False(known.IsPlain);
        Assert.False(unknown.CanOpen);
        Assert.True(unknown.IsPlain);
        Assert.Null(unknown.OpenCommand);

        known.OpenCommand!.Execute(null);
        Assert.Equal(["4567"], opened);

        // 開く先を渡されない読み方（確かめ）では、登録簿にあっても押せない
        Assert.False(Row(field, "[\"4567\"]")!.Names[0].CanOpen);
    }

    [Fact]
    public void 空の値は行にしない()
    {
        Assert.Null(Row(Field("a", ExtensionFieldTypes.Text), "\"  \""));
        Assert.Null(Row(Field("a", ExtensionFieldTypes.TextList), "[]"));
        Assert.Null(Row(Field("a", ExtensionFieldTypes.AvatarList), "[]"));
        Assert.Null(Row(Field("a", ExtensionFieldTypes.Number), "null"));
        Assert.Null(Row(Field("t", ExtensionFieldTypes.Table) with { Columns = [Field("c", ExtensionFieldTypes.Text)] }, "[{}]"));
    }

    [Fact]
    public void 型に合わない値は文字のまま出す()
    {
        Assert.Equal("多い", ExtensionRows.Text(Field("a", ExtensionFieldTypes.Number), Json("\"多い\""), Avatars));
        Assert.Equal("{\"x\":1}", ExtensionRows.Text(Field("a", ExtensionFieldTypes.Bool), Json("{\"x\":1}"), Avatars));
    }

    [Fact]
    public void groupの欄は最初の欄の所に見出しでまとめ_宣言の順に並べる()
    {
        var schema = new ExtensionSchemaFile
        {
            Label = "作り物の道具",
            Fields =
            [
                Field("a", ExtensionFieldTypes.Text),
                Field("g1", ExtensionFieldTypes.Bool, group: "利用規約"),
                Field("b", ExtensionFieldTypes.Text),
                Field("g2", ExtensionFieldTypes.Bool, group: "利用規約"),
                Field("c", ExtensionFieldTypes.Text),
            ],
        };
        var values = new Dictionary<string, JsonElement>
        {
            ["c"] = Json("\"3\""), ["g2"] = Json("false"), ["b"] = Json("\"2\""), ["g1"] = Json("true"), ["a"] = Json("\"1\""),
        };

        var section = Assert.Single(ExtensionRows.Build([("tool-a", schema, values)], Avatars));
        Assert.Equal("作り物の道具", section.Title);
        Assert.Equal([null, "利用規約", null], section.Groups.Select(group => group.Heading));
        Assert.Equal(["aの名前"], section.Groups[0].Rows.Select(row => row.Label));
        Assert.Equal(["g1の名前", "g2の名前"], section.Groups[1].Rows.Select(row => row.Label));
        Assert.Equal(["bの名前", "cの名前"], section.Groups[2].Rows.Select(row => row.Label));
    }

    [Fact]
    public void ソフトの見出しは宣言の表示名_無ければソフトの名前_それも無ければ名前空間()
    {
        var values = new Dictionary<string, JsonElement> { ["a"] = Json("\"1\"") };
        ExtensionSchemaFile Schema(string label, string software) => new() { Label = label, Software = software, Fields = [Field("a", ExtensionFieldTypes.Text)] };

        var sections = ExtensionRows.Build(
            [("tool-a", Schema("表示名", "ソフト"), values), ("tool-b", Schema("", "ソフト"), values), ("tool-c", Schema(" ", ""), values)], Avatars);
        Assert.Equal(["表示名", "ソフト", "tool-c"], sections.Select(section => section.Title));
    }

    [Fact]
    public async Task 宣言の欄だけを出し_メモ欄_隠した欄_消している途中_宣言の無い名前空間は出さない()
    {
        var paths = new AppPaths(_root);
        paths.EnsureCreated();
        var repo = new ExtensionRepository(paths);
        var target = ExtensionTarget.Item("9900801")!;

        await repo.ChangeSchemaAsync("tool-a", _ => new ExtensionSchemaFile
        {
            Label = "作り物の道具",
            Fields = [Field("shown", ExtensionFieldTypes.Text)],
            Hidden = [Field("hidden", ExtensionFieldTypes.Text)],
            Deleting = [new ExtensionFieldDeletion { Key = "deleting", OperationId = "op" }],
        });
        await repo.ChangeValuesAsync("tool-a", target, (_, _) => new ExtensionValueFile
        {
            Values = new(StringComparer.Ordinal) { ["shown"] = Json("\"見える\""), ["hidden"] = Json("\"隠した\""), ["deleting"] = Json("\"消す途中\"") },
        });
        await repo.ChangeMemoAsync("tool-a", target, _ => new ExtensionMemoFile { Memo = Json("{\"secret\":\"メモ\"}") });

        // 宣言の無い名前空間（値のファイルだけがある）
        await repo.ChangeValuesAsync("tool-b", target, (_, _) => new ExtensionValueFile { Values = new(StringComparer.Ordinal) { ["x"] = Json("\"宣言なし\"") } });

        var section = Assert.Single(ExtensionRows.Load(repo, target, Avatars));
        Assert.Equal("tool-a", section.Namespace);
        var row = Assert.Single(Assert.Single(section.Groups).Rows);
        Assert.Equal("見える", row.Text);
    }

    [Fact]
    public async Task 値が無ければ節を作らない()
    {
        var paths = new AppPaths(_root);
        paths.EnsureCreated();
        var repo = new ExtensionRepository(paths);
        var target = ExtensionTarget.Item("9900802")!;

        // 宣言だけのソフトと、隠した欄にだけ値があるソフト
        await repo.ChangeSchemaAsync("tool-a", _ => new ExtensionSchemaFile { Label = "A", Fields = [Field("a", ExtensionFieldTypes.Text)] });
        await repo.ChangeSchemaAsync("tool-b", _ => new ExtensionSchemaFile { Label = "B", Hidden = [Field("h", ExtensionFieldTypes.Text)] });
        await repo.ChangeValuesAsync("tool-b", target, (_, _) => new ExtensionValueFile { Values = new(StringComparer.Ordinal) { ["h"] = Json("\"隠した\"") } });

        Assert.Empty(ExtensionRows.Load(repo, target, Avatars));
    }
}

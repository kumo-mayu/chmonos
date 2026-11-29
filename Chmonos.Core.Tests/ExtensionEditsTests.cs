using System.Text.Json;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.Core.Tests;

/// <summary>
/// 編集画面から人が直せる欄を書く（docs/spec/local-api-extensions.md「画面」）：人の側の確かめ・直した欄だけを書く・開いた時の値と比べたぶつかり。
/// 命令の口は本物の <see cref="CommandHandler"/>。商品・名前空間は作り物
/// </summary>
public sealed class ExtensionEditsTests : IDisposable
{
    private const string Ns = "outfit-checker";
    private const string ItemId = "9600021";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "bam-extedit-" + Guid.NewGuid().ToString("N"));
    private readonly DataStore _store;
    private readonly CommandHandler _handler;
    private readonly ExtensionTarget _target = ExtensionTarget.Item(ItemId)!;

    public ExtensionEditsTests()
    {
        var paths = new AppPaths(_root);
        paths.EnsureCreated();
        _store = new DataStore(paths);
        _handler = new CommandHandler(null!, null!) { Extensions = _store.Extensions };
        _store.Items.SaveAsync(new ItemRecord { Id = ItemId, Booth = new BoothBlock { Name = "作り物の帽子" } }).GetAwaiter().GetResult();
        _store.Extensions.ChangeSchemaAsync(Ns, _ => new ExtensionSchemaFile
        {
            Software = "作り物の道具",
            Fields =
            [
                new ExtensionField { Key = "count", Label = "数", Type = ExtensionFieldTypes.Number, Min = 0, Max = 10, Editable = true },
                new ExtensionField
                {
                    Key = "kind", Label = "規約", Type = ExtensionFieldTypes.Choice, Editable = true,
                    Options = [new ExtensionChoice { Value = "ok", Label = "使える" }, new ExtensionChoice { Value = "ng", Label = "使えない" }],
                },
                new ExtensionField { Key = "note", Label = "メモ", Type = ExtensionFieldTypes.Text, Editable = true },
                new ExtensionField { Key = "fixed", Label = "ソフトだけ", Type = ExtensionFieldTypes.Text },
                new ExtensionField
                {
                    // 宣言の確かめ（API）は表に editable を付けさせないが、手で書き換えたファイルでも直させない
                    Key = "rows", Label = "結果", Type = ExtensionFieldTypes.Table, Editable = true,
                    Columns = [new ExtensionField { Key = "c", Label = "列", Type = ExtensionFieldTypes.Text }],
                },
            ],
        }).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static Dictionary<string, JsonElement> Values(params (string Key, string Json)[] pairs)
        => pairs.ToDictionary(pair => pair.Key, pair => J(pair.Json), StringComparer.Ordinal);

    /// <summary>ソフトが書いた値（開く前・開いた後のどちらにも使う）。</summary>
    private Task SoftwareWritesAsync(params (string Key, string Json)[] pairs)
        => _store.Extensions.ChangeValuesAsync(Ns, _target, (_, _) => new ExtensionValueFile { Values = Values(pairs) });

    private Dictionary<string, JsonElement> Saved() => _store.Extensions.LoadValues(Ns, _target)?.Values ?? [];

    private async Task<ExtensionEditOutcome> SaveAsync(
        Dictionary<string, JsonElement> opened, Dictionary<string, JsonElement> input, ExtensionConflictChoice choice = ExtensionConflictChoice.Ask)
        => Assert.IsType<CommandResult.ExtensionEditsSaved>(
            await _handler.ExecuteAsync(new UiCommand.SaveExtensionEdits(_target, [new ExtensionEdit(Ns, opened, input)], choice))).Outcome;

    [Theory]
    [InlineData("count", "11", "outOfRange")]
    [InlineData("count", "-1", "outOfRange")]
    [InlineData("count", "\"多い\"", "invalidValue")]
    [InlineData("kind", "\"maybe\"", "invalidValue")]
    [InlineData("fixed", "\"直す\"", "notEditable")]
    [InlineData("rows", "[]", "notEditable")]
    [InlineData("nothing", "\"x\"", "fieldGone")]
    public async Task 人の側の確かめに外れる値は断り_何も書かない(string key, string json, string code)
    {
        var outcome = await SaveAsync([], Values(("note", "\"一緒に直した\""), (key, json)));

        var (_, problem) = Assert.Single(outcome.Problems);
        Assert.Equal(code, problem.Code);
        Assert.Empty(outcome.Written);
        Assert.Empty(Saved());
    }

    /// <summary>範囲の端と選択肢の値は受ける。ソフトには目安の min・max も、人には入れさせない（spec）が、端は範囲の中。</summary>
    [Fact]
    public async Task 範囲の端と選択肢は受け_空にした欄は消す()
    {
        await SoftwareWritesAsync(("note", "\"前から\""));

        var outcome = await SaveAsync(Values(("note", "\"前から\"")), Values(("count", "10"), ("kind", "\"ng\""), ("note", "null")));

        Assert.Equal([Ns], outcome.Written);
        Assert.Equal(10, Saved()["count"].GetInt32());
        Assert.Equal("ng", Saved()["kind"].GetString());
        Assert.False(Saved().ContainsKey("note"));
    }

    /// <summary>人が直していない欄は書かない。開いた後にソフトが変えた値（直せない欄も、直せる欄も）を、開いた時の値で戻さない。</summary>
    [Fact]
    public async Task 触っていない欄は書かず_開いた後のソフトの値を残す()
    {
        await SoftwareWritesAsync(("count", "1"), ("note", "\"開いた時\""), ("fixed", "\"開いた時\""));
        var opened = Values(("count", "1"), ("note", "\"開いた時\""), ("fixed", "\"開いた時\""));
        await SoftwareWritesAsync(("count", "1"), ("note", "\"ソフトが変えた\""), ("fixed", "\"ソフトが変えた\""));
        var seen = new List<ExtensionValueChange>();
        _store.Extensions.ValuesChanged += seen.Add;

        var outcome = await SaveAsync(opened, Values(("count", "2"), ("note", "\"開いた時\"")));

        Assert.Empty(outcome.Conflicts);
        Assert.Equal(2, Saved()["count"].GetInt32());
        Assert.Equal("ソフトが変えた", Saved()["note"].GetString());
        Assert.Equal("ソフトが変えた", Saved()["fixed"].GetString());
        Assert.Equal([new ExtensionValueChange(Ns, _target, ExtensionWriters.User)], seen);
    }

    /// <summary>何も直していなければ書かない（ファイルにも触らず、知らせも流さない）。</summary>
    [Fact]
    public async Task 何も直していなければ書かない()
    {
        await SoftwareWritesAsync(("note", "\"前から\""));
        var seen = new List<ExtensionValueChange>();
        _store.Extensions.ValuesChanged += seen.Add;

        var outcome = await SaveAsync(Values(("note", "\"前から\"")), Values(("note", "\"前から\""), ("count", "null")));

        Assert.Empty(outcome.Written);
        Assert.Empty(seen);
    }

    /// <summary>
    /// 開いた後にソフトが同じ欄を変えていたら、聞くまで書かない（ほかの直した欄も書かない）。選んだ後は、自分の値なら上書きし、
    /// ソフトの値ならその欄だけ残してほかを書く。ソフトが人と同じ値にしていた欄はぶつかりにしない
    /// </summary>
    [Fact]
    public async Task ぶつかりは聞くまで書かず_選んだ方を残す()
    {
        await SoftwareWritesAsync(("count", "1"), ("note", "\"開いた時\""));
        var opened = Values(("count", "1"), ("note", "\"開いた時\""));
        await SoftwareWritesAsync(("count", "5"), ("note", "\"ソフトが変えた\""), ("kind", "\"ok\""));
        var input = Values(("count", "3"), ("note", "\"人が直した\""), ("kind", "\"ok\""));

        var asked = await SaveAsync(opened, input);

        var conflict = Assert.Single(asked.Conflicts.Where(one => one.Key == "note"));
        Assert.Equal("開いた時", conflict.Opened!.Value.GetString());
        Assert.Equal("ソフトが変えた", conflict.Current!.Value.GetString());
        Assert.Equal("人が直した", conflict.Mine!.Value.GetString());
        Assert.Equal(["count", "note"], asked.Conflicts.Select(one => one.Key).Order());
        Assert.Empty(asked.Written);
        Assert.Equal(5, Saved()["count"].GetInt32());

        var theirs = await SaveAsync(opened, input, ExtensionConflictChoice.Theirs);
        Assert.Equal([Ns], theirs.Written);
        Assert.Equal(5, Saved()["count"].GetInt32());
        Assert.Equal("ソフトが変えた", Saved()["note"].GetString());

        var mine = await SaveAsync(opened, input, ExtensionConflictChoice.Mine);
        Assert.Equal([Ns], mine.Written);
        Assert.Equal(3, Saved()["count"].GetInt32());
        Assert.Equal("人が直した", Saved()["note"].GetString());
    }

    /// <summary>
    /// 錠の外の確かめの後、錠を待つ間にソフトが書いてぶつかった欄も、錠の中で見つけて書かずに返す
    /// （錠の外だけで比べると、間に入ったソフトの値を人の値で黙って上書きする）
    /// </summary>
    [Fact]
    public async Task 錠を待つ間にソフトが書いたぶつかりも錠の中で返す()
    {
        await SoftwareWritesAsync(("note", "\"開いた時\""));
        var opened = Values(("note", "\"開いた時\""));
        var entered = new TaskCompletionSource();
        var release = new TaskCompletionSource();

        // ソフトの書き込みが錠を持ったまま止まっている間に保存を始める（変え方は錠の中で呼ばれるので、別のスレッドで止める）
        var software = Task.Run(() => _store.Extensions.ChangeValuesAsync(Ns, _target, (_, _) =>
        {
            entered.SetResult();
            release.Task.Wait();
            return new ExtensionValueFile { Values = Values(("note", "\"間に入った\"")) };
        }));
        await entered.Task;

        // 錠の外の確かめは同期で走り、錠を待つ所で戻る。戻った時点で、ソフトがまだ書いていない値で確かめ終えている（時間で待たない）
        var save = ExtensionEdits.SaveAsync(
            _store.Extensions, _target, [new ExtensionEdit(Ns, opened, Values(("note", "\"人が直した\""), ("count", "4")))], ExtensionConflictChoice.Ask);
        Assert.False(save.IsCompleted);
        release.SetResult();
        await software;
        var outcome = await save;

        Assert.Equal("note", Assert.Single(outcome.Conflicts).Key);
        // ぶつからなかった直した欄も、聞くまでは書かない（後で窓を出した時に、半分だけ書けた形にしない）
        Assert.Empty(outcome.Written);
        Assert.Equal("間に入った", Saved()["note"].GetString());
        Assert.False(Saved().ContainsKey("count"));
    }
}

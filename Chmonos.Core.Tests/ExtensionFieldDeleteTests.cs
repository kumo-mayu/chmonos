using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.Core.Tests;

/// <summary>
/// 欄を値ごと消す（<c>DELETE /v1/extensions/{ns}/fields/{key}</c>。docs/spec/local-api-extensions.md「宣言を変えた時」の「値ごと消す」）：
/// 全部の付け先からその欄だけを消す・やりかけの記録で囲む・止まった所から続ける・消している間の書き込みと宣言し直しと付け替え。
/// 名前空間・欄・値は作り物
/// </summary>
public sealed class ExtensionFieldDeleteTests : IDisposable
{
    private const string Ns = "outfit-checker";
    private const string Other = "other-tool";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-ext-delete-tests", Guid.NewGuid().ToString("N"));
    private readonly DataStore _store;

    public ExtensionFieldDeleteTests()
    {
        var paths = new AppPaths(_root);
        paths.EnsureCreated();
        _store = new DataStore(paths);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ExtensionRepository Repo => _store.Extensions;

    private PendingOperationRunner Runner() => new(_store.PendingOperations, null!, null, null, null, null, Repo);

    private static ExtensionField Field(string key, string type = ExtensionFieldTypes.Number) => new() { Key = key, Label = key, Type = type };

    private static JsonElement Number(int value) => JsonSerializer.SerializeToElement(value);

    private async Task DeclareAsync(string ns, params ExtensionField[] fields)
        => await Repo.ChangeSchemaAsync(ns, current => ExtensionSchemas.Replace(current, "作り物", "作り物の道具", fields).File);

    /// <summary>宣言を通さずに値を置く（隠した欄の値も置けるように）。</summary>
    private async Task PutAsync(string ns, ExtensionTarget target, params (string Key, int Value)[] values)
        => await Repo.ChangeValuesAsync(ns, target, (_, current) =>
        {
            var next = new Dictionary<string, JsonElement>(current?.Values ?? [], StringComparer.Ordinal);
            foreach (var (key, value) in values)
            {
                next[key] = Number(value);
            }

            return new ExtensionValueFile { Values = next };
        });

    private static ExtensionTarget Item(string id) => ExtensionTarget.Item(id)!;

    private static readonly ExtensionTarget Shop = ExtensionTarget.Shop("sample-shop")!;
    private static readonly ExtensionTarget FileTarget = ExtensionTarget.File(new string('A', 64))!;
    private static readonly ExtensionTarget Mod = ExtensionTarget.Modification("mod-0123abcd")!;

    private IReadOnlyCollection<string>? KeysOf(string ns, ExtensionTarget target) => Repo.LoadValues(ns, target)?.Values.Keys;

    private async Task<ExtensionFieldDeleteStart> DeleteAndWaitAsync(PendingOperationRunner runner, string key)
    {
        var start = await runner.StartDeleteExtensionFieldAsync(Ns, key, CancellationToken.None);
        if (start.Completion is { } completion)
        {
            await completion;
        }

        return start;
    }

    [Fact]
    public async Task 全部の付け先から名指しの欄だけを消し_ほかの欄とメモとほかのソフトの値は残す()
    {
        await DeclareAsync(Ns, Field("polyCount"), Field("size"));
        // 宣言に残る欄は消せない（2段。ユーザ判断 2026-11-28）。先に宣言から外す
        await DeclareAsync(Ns, Field("size"));
        await DeclareAsync(Other, Field("polyCount"));
        foreach (var target in new[] { Item("9600001"), Mod, FileTarget, Shop, ExtensionTarget.Global })
        {
            await PutAsync(Ns, target, ("polyCount", 1), ("size", 2));
        }

        await PutAsync(Ns, Item("9600002"), ("polyCount", 1));
        await PutAsync(Other, Item("9600001"), ("polyCount", 9));
        await Repo.ChangeMemoAsync(Ns, Item("9600002"), _ => new ExtensionMemoFile { Memo = JsonSerializer.SerializeToElement("印") });

        var start = await DeleteAndWaitAsync(Runner(), "polyCount");

        Assert.True(await start.Completion!);
        foreach (var target in new[] { Item("9600001"), Mod, FileTarget, Shop, ExtensionTarget.Global })
        {
            Assert.Equal(["size"], KeysOf(Ns, target));
        }

        // 欄が1つも無くなった値のファイルは消す（今の DELETE と同じ）。メモ欄には触らない
        Assert.False(File.Exists(Repo.ValuePath(Ns, Item("9600002"))));
        Assert.NotNull(Repo.LoadMemo(Ns, Item("9600002")));
        Assert.Equal(["polyCount"], KeysOf(Other, Item("9600001")));

        // 宣言からも外れ（隠した欄にも残さない）、印も記録も残らない
        var schema = Repo.LoadSchema(Ns)!;
        Assert.Equal(["size"], schema.Fields.Select(field => field.Key));
        Assert.Empty(schema.Hidden);
        Assert.Null(schema.Deleting);
        Assert.Empty(await _store.PendingOperations.LoadAsync());
        Assert.DoesNotContain("deleting", File.ReadAllText(Repo.SchemaPath(Ns)));
    }

    [Fact]
    public async Task 隠した欄も消せ_消し終えたら違う型で宣言し直せる()
    {
        await DeclareAsync(Ns, Field("polyCount"), Field("size"));
        await PutAsync(Ns, Item("9600001"), ("polyCount", 1), ("size", 2));
        await DeclareAsync(Ns, Field("size"));
        Assert.Equal("fieldTypeChanged", ExtensionSchemas.Replace(Repo.LoadSchema(Ns), "作り物", "作り物の道具", [Field("polyCount", ExtensionFieldTypes.Text)]).Problem?.Code);

        await DeleteAndWaitAsync(Runner(), "polyCount");

        Assert.Equal(["size"], KeysOf(Ns, Item("9600001")));
        Assert.Null(ExtensionSchemas.Replace(Repo.LoadSchema(Ns), "作り物", "作り物の道具", [Field("size"), Field("polyCount", ExtensionFieldTypes.Text)]).Problem);
    }

    [Fact]
    public async Task 知らない欄は記録を書かずに_404_で断る()
    {
        await DeclareAsync(Ns, Field("size"));

        var start = await Runner().StartDeleteExtensionFieldAsync(Ns, "polyCount", CancellationToken.None);
        Assert.Equal((404, "fieldNotFound"), (start.Problem!.Status, start.Problem.Code));
        Assert.Equal("extensionNotFound", (await Runner().StartDeleteExtensionFieldAsync(Other, "size", CancellationToken.None)).Problem!.Code);
        Assert.False(File.Exists(_store.PendingOperations.Path));
    }

    /// <summary>
    /// 宣言に残る欄は 409 で断り、記録も宣言も値も変えない（2段。ユーザ判断 2026-11-28：宣言から外すのは戻せるが、DELETE は戻せない。
    /// ソフトの不具合や名前の取り違えで、使っている欄を消さない）
    /// </summary>
    [Fact]
    public async Task 宣言に残る欄は_409_で断り_記録も宣言も値も変えない()
    {
        await DeclareAsync(Ns, Field("polyCount"), Field("size"));
        await PutAsync(Ns, Item("9600001"), ("polyCount", 1), ("size", 2));

        var start = await Runner().StartDeleteExtensionFieldAsync(Ns, "polyCount", CancellationToken.None);

        Assert.Equal((409, "fieldStillDeclared"), (start.Problem!.Status, start.Problem.Code));
        Assert.Null(start.Completion);
        Assert.False(File.Exists(_store.PendingOperations.Path));
        Assert.Equal(["polyCount", "size"], Repo.LoadSchema(Ns)!.Fields.Select(field => field.Key));
        Assert.Null(Repo.LoadSchema(Ns)!.Deleting);
        Assert.Equal(["polyCount", "size"], KeysOf(Ns, Item("9600001"))!.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task 記録を書けなければ始めず_宣言も値も変えない()
    {
        await DeclareAsync(Ns, Field("polyCount"));
        // 宣言に残る欄は消せない（2段。ユーザ判断 2026-11-28）。先に宣言から外す
        await DeclareAsync(Ns);
        await PutAsync(Ns, Item("9600001"), ("polyCount", 1));
        Directory.CreateDirectory(_store.PendingOperations.Path);

        var start = await Runner().StartDeleteExtensionFieldAsync(Ns, "polyCount", CancellationToken.None);

        Assert.True(start.NotRecorded);
        Assert.Null(start.Completion);
        Assert.Equal(["polyCount"], Repo.LoadSchema(Ns)!.Hidden.Select(field => field.Key));
        Assert.Null(Repo.LoadSchema(Ns)!.Deleting);
        Assert.Equal(["polyCount"], KeysOf(Ns, Item("9600001")));
    }

    /// <summary>
    /// 消している間：同じ欄の PUT・PATCH と宣言し直しは 409 fieldBeingDeleted で断り、ほかの欄は書ける。
    /// まだ回っていない付け先へ PUT（丸ごと置き換え）しても、残した欄の値は後で消える
    /// </summary>
    [Fact]
    public async Task 消している間は同じ欄の書き込みと宣言し直しを断り_ほかの欄は書ける()
    {
        await DeclareAsync(Ns, Field("polyCount"), Field("size"));
        // 宣言に残る欄は消せない（2段。ユーザ判断 2026-11-28）。先に宣言から外す
        await DeclareAsync(Ns, Field("size"));
        await PutAsync(Ns, Item("9600001"), ("polyCount", 1));
        await PutAsync(Ns, Item("9600002"), ("polyCount", 1), ("size", 2));

        var checkedOnce = false;
        Repo.BeforeFieldValueRemoved = async target =>
        {
            if (checkedOnce)
            {
                return;
            }

            checkedOnce = true;
            var schema = Repo.LoadSchema(Ns);
            Assert.Equal("fieldBeingDeleted", ExtensionValues.Apply(schema, null, new Dictionary<string, JsonElement> { ["polyCount"] = Number(5) }, replace: false).Problem?.Code);
            Assert.Equal("fieldBeingDeleted", ExtensionValues.Apply(schema, null, new Dictionary<string, JsonElement> { ["polyCount"] = Number(5) }, replace: true).Problem?.Code);
            Assert.Equal("fieldBeingDeleted", ExtensionSchemas.Replace(schema, "作り物", "作り物の道具", [Field("size"), Field("polyCount")]).Problem?.Code);

            // 消している途中の欄は、持ち主の「隠した欄も」の答えにも出さない
            Assert.DoesNotContain("polyCount", ExtensionValues.Visible(schema, Repo.LoadValues(Ns, Item("9600002")), showHidden: true).Keys);

            // ほかの欄は書ける。丸ごと置き換えでも、消している欄の値は残る（後で消える）ので、ほかの欄だけが変わる
            await Repo.ChangeValuesAsync(Ns, Item("9600002"), (current, values)
                => new ExtensionValueFile { Values = ExtensionValues.Apply(current, values, new Dictionary<string, JsonElement> { ["size"] = Number(3) }, replace: true).Values! });

            // 宣言のほかの欄の置き換えでも、印は残る
            await Repo.ChangeSchemaAsync(Ns, current => ExtensionSchemas.Replace(current, "作り物2", "作り物の道具", [Field("size")]).File);
            Assert.NotNull(Repo.LoadSchema(Ns)!.Deleting);
        };

        await DeleteAndWaitAsync(Runner(), "polyCount");

        Assert.True(checkedOnce);
        Assert.False(File.Exists(Repo.ValuePath(Ns, Item("9600001"))));
        Assert.Equal(3, Repo.LoadValues(Ns, Item("9600002"))!.Values["size"].GetInt32());
        Assert.Equal(["size"], KeysOf(Ns, Item("9600002")));
        Assert.Equal("作り物2", Repo.LoadSchema(Ns)!.Label);
        Assert.Null(Repo.LoadSchema(Ns)!.Deleting);

        // 消し終えたら宣言し直して書ける
        Assert.Null(ExtensionSchemas.Replace(Repo.LoadSchema(Ns), "作り物", "作り物の道具", [Field("size"), Field("polyCount")]).Problem);
    }

    /// <summary>
    /// 消している間に商品 ID を付け替え、まだ回っていない元から、回り終えた後の新しい鍵へ値が移っても、移した先で落とす
    /// （消す側は始めた時のファイルを順に回るので、新しい鍵は回らない）
    /// </summary>
    [Fact]
    public async Task 消している間に付け替えで値が回り終えた鍵へ移っても残らない()
    {
        await DeclareAsync(Ns, Field("polyCount"), Field("size"));
        // 宣言に残る欄は消せない（2段。ユーザ判断 2026-11-28）。先に宣言から外す
        await DeclareAsync(Ns, Field("size"));
        await PutAsync(Ns, Item("9600001"), ("polyCount", 1));
        await PutAsync(Ns, Item("9600002"), ("polyCount", 1), ("size", 2));

        Repo.BeforeFieldValueRemoved = async target =>
        {
            if (target == Item("9600002"))
            {
                await Repo.MoveTargetAsync(Item("9600002"), Item("9600000"));
            }
        };

        await DeleteAndWaitAsync(Runner(), "polyCount");

        Assert.Equal(["size"], KeysOf(Ns, Item("9600000")));
        Assert.False(File.Exists(Repo.ValuePath(Ns, Item("9600002"))));
    }

    [Fact]
    public async Task 途中で止まったら記録と印を残し_次の起動の続きで消し終える()
    {
        await DeclareAsync(Ns, Field("polyCount"), Field("size"));
        // 宣言に残る欄は消せない（2段。ユーザ判断 2026-11-28）。先に宣言から外す
        await DeclareAsync(Ns, Field("size"));
        await PutAsync(Ns, Item("9600001"), ("polyCount", 1), ("size", 2));
        await PutAsync(Ns, Item("9600002"), ("polyCount", 1), ("size", 2));

        Repo.BeforeFieldValueRemoved = target => target == Item("9600002") ? throw new IOException("作り物の止まり") : Task.CompletedTask;
        var start = await DeleteAndWaitAsync(Runner(), "polyCount");

        Assert.False(await start.Completion!);
        Assert.Equal(["size"], KeysOf(Ns, Item("9600001")));
        Assert.Contains("polyCount", KeysOf(Ns, Item("9600002"))!);
        Assert.Single(await _store.PendingOperations.LoadAsync());
        Assert.NotNull(Repo.LoadSchema(Ns)!.Deleting);

        Repo.BeforeFieldValueRemoved = null;
        Assert.Equal(1, await Runner().ResumeAsync());

        Assert.Equal(["size"], KeysOf(Ns, Item("9600002")));
        Assert.Null(Repo.LoadSchema(Ns)!.Deleting);
        Assert.Empty(await _store.PendingOperations.LoadAsync());

        // 何回当てても同じ（もう一度続けても、ほかの欄は消えない）
        Assert.Equal(0, await Runner().ResumeAsync());
        Assert.Equal(["size"], KeysOf(Ns, Item("9600002")));
    }

    /// <summary>
    /// 記録だけが残り、印が無い（印を付ける前に止まった・印を外した後に記録を消せなかった）なら、続きは何も消さない。
    /// 済んだ後に宣言し直して書いた値を、古い記録が消さないため
    /// </summary>
    [Fact]
    public async Task 続きは印が無ければ何も消さずに記録を消す()
    {
        await DeclareAsync(Ns, Field("polyCount"));
        await PutAsync(Ns, Item("9600001"), ("polyCount", 1));
        await _store.PendingOperations.UpdateAsync(list =>
        [
            .. list,
            new PendingOperation { Id = "left-over", Kind = PendingOperationKind.DeleteExtensionField, StartedAt = DateTimeOffset.Now, Namespace = Ns, FieldKey = "polyCount" },
        ]);

        Assert.Equal(1, await Runner().ResumeAsync());

        Assert.Equal(["polyCount"], KeysOf(Ns, Item("9600001")));
        Assert.Equal(["polyCount"], Repo.LoadSchema(Ns)!.Fields.Select(field => field.Key));
        Assert.Empty(await _store.PendingOperations.LoadAsync());
    }

    /// <summary>消している途中に同じ欄をもう一度消すと、印は後の記録に付け替わり、前の記録は印を外さずに終える。</summary>
    [Fact]
    public async Task 消している途中にもう一度消すと後の記録が印を持つ()
    {
        await DeclareAsync(Ns, Field("polyCount"));
        // 宣言に残る欄は消せない（2段。ユーザ判断 2026-11-28）。先に宣言から外す
        await DeclareAsync(Ns);
        await PutAsync(Ns, Item("9600001"), ("polyCount", 1));
        await PutAsync(Ns, Item("9600002"), ("polyCount", 1));

        var runner = Runner();
        Task<ExtensionFieldDeleteStart>? second = null;
        Repo.BeforeFieldValueRemoved = target =>
        {
            if (second is null)
            {
                Repo.BeforeFieldValueRemoved = null;
                second = runner.StartDeleteExtensionFieldAsync(Ns, "polyCount", CancellationToken.None);
            }

            return Task.CompletedTask;
        };

        var first = await DeleteAndWaitAsync(runner, "polyCount");
        var later = await second!;
        await later.Completion!;

        Assert.NotEqual(first.OperationId, later.OperationId);
        Assert.Null(KeysOf(Ns, Item("9600001")));
        Assert.Null(KeysOf(Ns, Item("9600002")));
        Assert.Null(Repo.LoadSchema(Ns)!.Deleting);
        Assert.Empty(await _store.PendingOperations.LoadAsync());
    }
}

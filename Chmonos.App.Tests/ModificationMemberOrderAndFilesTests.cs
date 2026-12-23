using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// 改変の詳細の「使用アイテム」の見せる順（メモ26-①）と、手で足すときに使ったファイルを窓で選ぶこと（メモ26-②）。
/// </summary>
public class ModificationMemberOrderAndFilesTests
{
    private const string Avatar = "1000001";
    private const string Shader = "1000002";
    private const string Costume = "1000003";
    private const string Hair = "1000004";

    /// <summary>zip の中に unitypackage を2つ持つ商品（どちらを使ったかは人にしか分からない）。</summary>
    private static ItemRecord TwoPackages(string id, string name)
        => Make.Item(id, name).WithFiles(Make.File($@"D:\files\{id}.zip") with
        {
            Contents = ["Body/Body.unitypackage", "Option/Option.unitypackage", "readme.txt"],
        });

    private static Task<(MainViewModel Main, ModificationViewModel Detail)> OpenAsync(TestApp app, params ItemRecord[] items)
        => OpenAsync(app, items, []);

    /// <param name="items">最初から使用アイテムに入れておく商品。</param>
    /// <param name="others">手元に置くだけの商品（名前で足す候補）。</param>
    private static async Task<(MainViewModel Main, ModificationViewModel Detail)> OpenAsync(TestApp app, ItemRecord[] items, ItemRecord[] others)
    {
        await app.AddItemAsync(Make.Item(Avatar, "作り物のアバター"));
        foreach (var item in items.Concat(others))
        {
            await app.AddItemAsync(item);
        }

        var main = await app.StartAsync();
        var created = Assert.IsType<CommandResult.ModificationCreated>(
            await app.Services.Commands.ExecuteAsync(new UiCommand.CreateModification(Avatar, "夏の改変")));
        foreach (var item in items)
        {
            await app.Services.Commands.ExecuteAsync(new UiCommand.AddModificationMember(
                created.Record.Id, new ModificationMember { ItemId = item.Id }));
        }

        var record = await app.Services.Modifications.LoadAsync(created.Record.Id);
        var detail = new ModificationViewModel(record!, app.Services, main, main.Thumbnails);
        await UiThread.Until(() => detail.Members.Count == items.Length && (others.Length == 0 || detail.ItemSuggestions.Count > 0), "使用アイテムと候補が並ぶ");
        await app.SettleAsync();
        return (main, detail);
    }

    private static ModificationViewModel Reopen(TestApp app, MainViewModel main, ModificationViewModel detail)
        => new(detail.Record, app.Services, main, main.Thumbnails);

    // ---- メモ26-① 見せる順 ----

    [Fact]
    public Task 逆の順にすると_見せる順だけが逆になり_番号と記録の並びは入れた順のまま() => TestApp.Run(async app =>
    {
        var (_, detail) = await OpenAsync(app,
            Make.Item(Shader, "作り物のシェーダー"), Make.Item(Costume, "作り物の衣装"), Make.Item(Hair, "作り物の髪"));

        Assert.True(detail.IsInsertOrder);
        Assert.Equal([Shader, Costume, Hair], detail.Members.Select(row => row.Member.ItemId));

        detail.ShowReverseOrderCommand.Execute(null);
        await app.SettleAsync();

        Assert.True(detail.IsReversed);
        Assert.Equal([Hair, Costume, Shader], detail.Members.Select(row => row.Member.ItemId));
        // 番号は入れた順の番号のまま（上から 3・2・1）
        Assert.Equal(["3", "2", "1"], detail.Members.Select(row => row.OrderText));
        // 記録の並びは変えない
        var stored = await app.Services.Modifications.LoadAsync(detail.Record.Id);
        Assert.Equal([Shader, Costume, Hair], stored!.Members.Select(member => member.ItemId));
        Assert.Equal("逆の順に並べています。Unityへは番号の順に送ります。", detail.MembersOrderText);

        detail.ShowInsertOrderCommand.Execute(null);
        await app.SettleAsync();
        Assert.Equal([Shader, Costume, Hair], detail.Members.Select(row => row.Member.ItemId));
        Assert.Equal("上の商品から順に送ります。依存するものが先に来るように並べ替えられます。", detail.MembersOrderText);
    });

    [Fact]
    public Task 逆の順で見せていても_順にUnityへ送る行は入れた順() => TestApp.Run(async app =>
    {
        var (_, detail) = await OpenAsync(app,
            Make.Item(Shader, "作り物のシェーダー"), Make.Item(Costume, "作り物の衣装"), Make.Item(Hair, "作り物の髪"));

        detail.ShowReverseOrderCommand.Execute(null);
        await app.SettleAsync();

        Assert.Equal([Shader, Costume, Hair], detail.RowsToSendAll().Select(row => row.Member.ItemId));
    });

    /// <summary>画面の「使用アイテムを順にUnityへ送る」と外から使う API は、同じ行を同じ番号で送る（行の決め方は Core の1つを共有する）。</summary>
    [Fact]
    public Task 順にUnityへ送る行は_外から使うAPIの送り方と同じ() => TestApp.Run(async app =>
    {
        var (main, detail) = await OpenAsync(app,
            Make.Item(Shader, "作り物のシェーダー"), Make.Item(Costume, "作り物の衣装"), Make.Item(Hair, "作り物の髪"));
        await app.Services.Commands.ExecuteAsync(new UiCommand.SetModificationMemberDetached(detail.Record.Id, detail.Record.Members[1], true));
        var record = (await app.Services.Modifications.LoadAsync(detail.Record.Id))!;
        var reopened = new ModificationViewModel(record, app.Services, main, main.Thumbnails);
        await UiThread.Until(() => reopened.Members.Count == 3, "使用アイテムが並ぶ");

        var planned = Core.Services.ModificationSendPlan.RowsOf(record, _ => null, byItem: true);
        Assert.Equal([0, 2], reopened.RowsToSendAll().Select(row => row.Index));
        Assert.Equal(reopened.RowsToSendAll().Select(row => row.Index), planned.Select(row => row.Index));
    });

    /// <summary>
    /// 送る順は設定で選ぶ（ユーザ判断 2026-11-20）。商品ごと（既定）は、商品が記録に初めて出る順・同じ商品の中は記録の順。
    /// 記録の順は記録のまま。どちらも外した行は送らず、外から使う API と同じ行を同じ順で送る
    /// </summary>
    [Theory]
    [InlineData(false, new[] { 0, 3, 1 })]
    [InlineData(true, new[] { 0, 1, 3 })]
    public Task 送る順は設定で_商品ごとか記録の順を選べる(bool recordOrder, int[] expected) => TestApp.Run(async app =>
    {
        var (main, detail) = await OpenAsync(app,
            Make.Item(Shader, "作り物のシェーダー"), Make.Item(Costume, "作り物の衣装"), Make.Item(Hair, "作り物の髪"));

        // 同じ商品を離して2回入れた記録（シェーダー・衣装・髪（外す）・シェーダー）
        await app.Services.Commands.ExecuteAsync(new UiCommand.AddModificationMember(
            detail.Record.Id, new ModificationMember { ItemId = Shader, Package = "Second.unitypackage" }));
        var added = (await app.Services.Modifications.LoadAsync(detail.Record.Id))!;
        await app.Services.Commands.ExecuteAsync(new UiCommand.SetModificationMemberDetached(added.Id, added.Members[2], true));
        if (recordOrder)
        {
            await app.ChangeSettingsAsync(settings => settings with { SendModificationInRecordOrder = true });
        }

        var record = (await app.Services.Modifications.LoadAsync(detail.Record.Id))!;
        var reopened = new ModificationViewModel(record, app.Services, main, main.Thumbnails);
        await UiThread.Until(() => reopened.Members.Count == 4, "使用アイテムが並ぶ");

        Assert.Equal(expected, reopened.RowsToSendAll().Select(row => row.Index));
        Assert.Equal(expected, Core.Services.ModificationSendPlan.RowsOf(record, _ => null, byItem: !recordOrder).Select(row => row.Index));
    });

    [Fact]
    public Task 逆の順はアプリを閉じても覚え_次に開いた改変も逆の順で始まる() => TestApp.Run(async app =>
    {
        var (main, detail) = await OpenAsync(app, Make.Item(Shader, "作り物のシェーダー"), Make.Item(Costume, "作り物の衣装"));

        detail.ShowReverseOrderCommand.Execute(null);
        await app.SettleAsync();

        Assert.True(app.Services.UiState.ModificationMembersReversed);
        var again = Reopen(app, main, detail);
        await UiThread.Until(() => again.Members.Count == 2, "使用アイテムが並ぶ");
        await app.SettleAsync();
        Assert.True(again.IsReversed);
        Assert.Equal([Costume, Shader], again.Members.Select(row => row.Member.ItemId));
    });

    [Fact]
    public Task 逆の順で見えている前へ動かすと_記録の上では後ろへ動く() => TestApp.Run(async app =>
    {
        var (_, detail) = await OpenAsync(app,
            Make.Item(Shader, "作り物のシェーダー"), Make.Item(Costume, "作り物の衣装"), Make.Item(Hair, "作り物の髪"));
        detail.ShowReverseOrderCommand.Execute(null);
        await app.SettleAsync();

        // 見えている欄：髪・衣装・シェーダー。いちばん上（髪＝最後に入れた物）は前へ動かせない
        var top = detail.MemberGroups[0];
        Assert.False(top.CanMoveBack);
        Assert.True(top.CanMoveForward);
        Assert.Equal("いちばん前にあります。", top.MoveBackHint);

        // 衣装を見えている前（上）へ → 記録では後ろへ（シェーダー・髪・衣装）
        var costume = detail.MemberGroups.Single(group => group.ItemId == Costume);
        Assert.Equal("この商品を前へ移動します。後に送られます。", costume.MoveBackHint);
        detail.MoveGroupBackCommand.Execute(costume);
        await UiThread.Until(() => detail.MemberGroups[0].ItemId == Costume, "上へ動く");

        var stored = await app.Services.Modifications.LoadAsync(detail.Record.Id);
        Assert.Equal([Shader, Hair, Costume], stored!.Members.Select(member => member.ItemId));
        Assert.Equal([Costume, Hair, Shader], detail.Members.Select(row => row.Member.ItemId));
    });

    /// <summary>「移動 ▾」（feedback 2026-11-18）の項目は命令の可否で灰色になる。端の欄では動けない方だけ押せない</summary>
    [Fact]
    public Task 移動のメニューは_端の欄では動けない方だけ押せない() => TestApp.Run(async app =>
    {
        var (_, detail) = await OpenAsync(app,
            Make.Item(Shader, "作り物のシェーダー"), Make.Item(Costume, "作り物の衣装"), Make.Item(Hair, "作り物の髪"));

        var (first, middle, last) = (detail.MemberGroups[0], detail.MemberGroups[1], detail.MemberGroups[2]);
        Assert.False(detail.MoveGroupBackCommand.CanExecute(first));
        Assert.True(detail.MoveGroupForwardCommand.CanExecute(first));
        Assert.True(detail.MoveGroupBackCommand.CanExecute(middle));
        Assert.True(detail.MoveGroupForwardCommand.CanExecute(middle));
        Assert.True(detail.MoveGroupBackCommand.CanExecute(last));
        Assert.False(detail.MoveGroupForwardCommand.CanExecute(last));
        Assert.False(detail.MoveGroupBackCommand.CanExecute(null));

        // ファイルが1つの欄には、欄の中で動かす「移動 ▾」を出さない（動かせる相手が無い）
        Assert.All(detail.MemberGroups, group => Assert.True(group.ShowsMove));
        Assert.All(detail.Members, row => Assert.False(row.ShowsMove));
    });

    /// <summary>
    /// 1商品1欄（ユーザ判断 2026-11-20）。同じ商品を離して入れた記録でも、画面では1つの欄にまとめ、欄の中は記録の順。
    /// 番号は送る順。記録の形は変えない
    /// </summary>
    [Fact]
    public Task 同じ商品の行は1つの欄にまとめ_番号は商品ごとに送る順() => TestApp.Run(async app =>
    {
        var (main, detail) = await OpenAsync(app, Make.Item(Shader, "作り物のシェーダー"), Make.Item(Costume, "作り物の衣装"));
        var record = await AddSecondShaderAsync(app, detail);
        var reopened = new ModificationViewModel(record, app.Services, main, main.Thumbnails);
        await UiThread.Until(() => reopened.Members.Count == 3, "使用アイテムが並ぶ");

        Assert.Equal([Shader, Costume], reopened.MemberGroups.Select(group => group.ItemId));
        var shader = reopened.MemberGroups[0];
        Assert.Equal([0, 2], shader.Rows.Select(row => row.Index));
        Assert.Equal(["1", "2"], shader.Rows.Select(row => row.OrderText));
        Assert.Equal("3", reopened.MemberGroups[1].Rows.Single().OrderText);

        // ファイルが2つの欄だけ、欄の中で動かす「移動 ▾」を出す
        Assert.All(shader.Rows, row => Assert.True(row.ShowsMove));
        Assert.False(reopened.MemberGroups[1].Rows.Single().ShowsMove);

        // 記録の形は変わらない（シェーダー・衣装・シェーダー）
        var stored = await app.Services.Modifications.LoadAsync(record.Id);
        Assert.Equal([Shader, Costume, Shader], stored!.Members.Select(member => member.ItemId));
    });

    /// <summary>記録の順で送る設定でも欄はまとめるが、番号は記録の順（欄の中で離れ得る）。欄ごとの移動は出さず、行を記録の上で動かす</summary>
    [Fact]
    public Task 記録の順で送るときは_番号が記録の順で_行を記録の上で動かす() => TestApp.Run(async app =>
    {
        var (main, detail) = await OpenAsync(app, Make.Item(Shader, "作り物のシェーダー"), Make.Item(Costume, "作り物の衣装"));
        var record = await AddSecondShaderAsync(app, detail);
        await app.ChangeSettingsAsync(settings => settings with { SendModificationInRecordOrder = true });
        var reopened = new ModificationViewModel(record, app.Services, main, main.Thumbnails);
        await UiThread.Until(() => reopened.Members.Count == 3, "使用アイテムが並ぶ");

        Assert.Equal(["1", "3"], reopened.MemberGroups[0].Rows.Select(row => row.OrderText));
        Assert.Equal("2", reopened.MemberGroups[1].Rows.Single().OrderText);
        Assert.All(reopened.MemberGroups, group => Assert.False(group.ShowsMove));
        Assert.All(reopened.Members, row => Assert.True(row.ShowsMove));
        Assert.Equal("番号の順に送ります。依存するものが先に来るように並べ替えられます。", reopened.MembersOrderText);

        // 衣装の行を前へ → 記録の上で1つ前へ（衣装・シェーダー・シェーダー）
        var costume = reopened.Members.Single(row => row.Member.ItemId == Costume);
        reopened.MoveMemberBackCommand.Execute(costume);
        await UiThread.Until(() => reopened.MemberGroups[0].ItemId == Costume, "衣装の欄が先になる");
        var stored = await app.Services.Modifications.LoadAsync(record.Id);
        Assert.Equal([Costume, Shader, Shader], stored!.Members.Select(member => member.ItemId));
    });

    /// <summary>商品ごとに送るとき、欄の中の「移動 ▾」は同じ商品のファイルの順だけを替える（間のほかの商品の行は動かない）</summary>
    [Fact]
    public Task 欄の中でファイルを動かすと_同じ商品の中の順だけが替わる() => TestApp.Run(async app =>
    {
        var (main, detail) = await OpenAsync(app, Make.Item(Shader, "作り物のシェーダー"), Make.Item(Costume, "作り物の衣装"));
        var record = await AddSecondShaderAsync(app, detail);
        var reopened = new ModificationViewModel(record, app.Services, main, main.Thumbnails);
        await UiThread.Until(() => reopened.Members.Count == 3, "使用アイテムが並ぶ");

        var second = reopened.MemberGroups[0].Rows[1];
        Assert.False(reopened.MoveMemberForwardCommand.CanExecute(second));
        reopened.MoveMemberBackCommand.Execute(second);
        await UiThread.Until(() => reopened.MemberGroups[0].Rows[0].Member.Package == "Second.unitypackage", "欄の中で上へ動く");

        var stored = await app.Services.Modifications.LoadAsync(record.Id);
        Assert.Equal([Shader, Costume, Shader], stored!.Members.Select(member => member.ItemId));
        Assert.Equal("Second.unitypackage", stored.Members[0].Package);
        Assert.Equal([0, 2, 1], reopened.RowsToSendAll().Select(row => row.Index));
    });

    /// <summary>
    /// 欄は外した行も入れて決める。先頭の行を外しても、残りの同じ商品の行は欄の位置（その商品が初めて出た所）で送る。
    /// 外した行を抜いてから並べると、画面の欄の順と送る順が食い違う
    /// </summary>
    [Fact]
    public Task 先頭の行を外しても_送る順は画面の欄の順() => TestApp.Run(async app =>
    {
        var (main, detail) = await OpenAsync(app,
            Make.Item(Shader, "作り物のシェーダー"), Make.Item(Costume, "作り物の衣装"), Make.Item(Hair, "作り物の髪"));
        await app.Services.Commands.ExecuteAsync(new UiCommand.AddModificationMember(
            detail.Record.Id, new ModificationMember { ItemId = Shader, Package = "Second.unitypackage" }));
        var added = (await app.Services.Modifications.LoadAsync(detail.Record.Id))!;
        await app.Services.Commands.ExecuteAsync(new UiCommand.SetModificationMemberDetached(added.Id, added.Members[0], true));

        var record = (await app.Services.Modifications.LoadAsync(detail.Record.Id))!;
        var reopened = new ModificationViewModel(record, app.Services, main, main.Thumbnails);
        await UiThread.Until(() => reopened.Members.Count == 4, "使用アイテムが並ぶ");

        Assert.Equal([Shader, Costume, Hair], reopened.MemberGroups.Select(group => group.ItemId));
        Assert.False(reopened.MemberGroups[0].IsDetached);
        Assert.Equal([3, 1, 2], reopened.RowsToSendAll().Select(row => row.Index));
        Assert.Equal([3, 1, 2], Core.Services.ModificationSendPlan.RowsOf(record, _ => null, byItem: true).Select(row => row.Index));
    });

    /// <summary>送る順の設定を変えたら、次に開いた改変の番号に効く（改変の画面は開くたびに作り直す）</summary>
    [Fact]
    public Task 送る順の設定を変えると_開き直した改変の番号が替わる() => TestApp.Run(async app =>
    {
        var (main, detail) = await OpenAsync(app, Make.Item(Shader, "作り物のシェーダー"), Make.Item(Costume, "作り物の衣装"));
        var record = await AddSecondShaderAsync(app, detail);
        var before = new ModificationViewModel(record, app.Services, main, main.Thumbnails);
        await UiThread.Until(() => before.Members.Count == 3, "使用アイテムが並ぶ");
        Assert.Equal(["1", "2"], before.MemberGroups[0].Rows.Select(row => row.OrderText));

        await app.ChangeSettingsAsync(settings => settings with { SendModificationInRecordOrder = true });
        var after = new ModificationViewModel(record, app.Services, main, main.Thumbnails);
        await UiThread.Until(() => after.Members.Count == 3, "使用アイテムが並ぶ");
        Assert.Equal(["1", "3"], after.MemberGroups[0].Rows.Select(row => row.OrderText));
    });

    /// <summary>シェーダーの2つ目のファイルを最後に足す（記録：シェーダー・衣装・シェーダー）。</summary>
    private static async Task<ModificationRecord> AddSecondShaderAsync(TestApp app, ModificationViewModel detail)
    {
        await app.Services.Commands.ExecuteAsync(new UiCommand.AddModificationMember(
            detail.Record.Id, new ModificationMember { ItemId = Shader, Package = "Second.unitypackage" }));
        return (await app.Services.Modifications.LoadAsync(detail.Record.Id))!;
    }

    /// <summary>使用アイテムの欄の畳み方（feedback 2026-11-18）は、開き直した改変でも続く（アプリを閉じるまで覚える）</summary>
    [Fact]
    public Task 使用アイテムを畳むと_開き直した改変でも畳んだまま() => TestApp.Run(async app =>
    {
        var (main, detail) = await OpenAsync(app, Make.Item(Shader, "作り物のシェーダー"));
        try
        {
            Assert.True(detail.IsMembersExpanded);
            detail.IsMembersExpanded = false;
            detail.IsFoundInProjectExpanded = false;

            var again = Reopen(app, main, detail);
            Assert.False(again.IsMembersExpanded);
            Assert.False(again.IsFoundInProjectExpanded);
            Assert.False(again.HasFoundInProject);
            Assert.Equal("見つかった商品 0 件", again.FoundInProjectTitle);
        }
        finally
        {
            // 覚えるのは1つの値なので、次の試験へ持ち越さない
            detail.IsMembersExpanded = true;
            detail.IsFoundInProjectExpanded = true;
        }
    });

    // ---- メモ26-② 手で足すときに使ったファイルを選ぶ ----

    [Fact]
    public Task 選べるファイルが1つだけなら_窓は最初からそれを選んでおき_そのまま足すと記録に入る() => TestApp.Run(async app =>
    {
        var (_, detail) = await OpenAsync(app, [], [Make.Item(Costume, "作り物の衣装")]);

        detail.AddMemberCommand.Execute("作り物の衣装");
        await UiThread.Until(() => detail.Members.Count == 1, "足される");

        var choice = Assert.Single(Assert.Single(app.FilePicks).Choices);
        Assert.Equal("1000003.zip", choice.Selected.Label);
        var member = (await app.Services.Modifications.LoadAsync(detail.Record.Id))!.Members.Single();
        Assert.Equal(Make.HashOf(@"D:\files\1000003.zip"), member.FileHash);
        Assert.Null(member.Package);
        Assert.Equal("1000003.zip", detail.Members.Single().SourceText);
    });

    [Fact]
    public Task 選べるファイルが2つ以上なら_窓は何も選ばずに始まり_飛ばすと空のまま() => TestApp.Run(async app =>
    {
        var (_, detail) = await OpenAsync(app, [], [TwoPackages(Costume, "作り物の衣装")]);

        detail.AddMemberCommand.Execute("作り物の衣装");
        await UiThread.Until(() => detail.Members.Count == 1, "足される");

        var choice = Assert.Single(Assert.Single(app.FilePicks).Choices);
        Assert.True(choice.Selected.IsNone);
        Assert.Equal(["選ばない", "Body.unitypackage (1000003.zip)", "Option.unitypackage (1000003.zip)"], choice.Options.Select(option => option.Text));
        var member = (await app.Services.Modifications.LoadAsync(detail.Record.Id))!.Members.Single();
        Assert.Null(member.FileHash);
        Assert.Null(member.Package);
        Assert.Equal("使用ファイル未選択", detail.Members.Single().SourceText);
    });

    [Fact]
    public Task 窓で選んだunitypackageは_ハッシュとパッケージに入り_行にその名前を出す() => TestApp.Run(async app =>
    {
        var (_, detail) = await OpenAsync(app, [], [TwoPackages(Costume, "作り物の衣装")]);
        app.PickFiles = model =>
        {
            var choice = model.Choices.Single();
            choice.Selected = choice.Options.Single(option => option.Label == "Option.unitypackage");
            return true;
        };

        detail.AddMemberCommand.Execute("作り物の衣装");
        await UiThread.Until(() => detail.Members.Count == 1, "足される");

        var member = (await app.Services.Modifications.LoadAsync(detail.Record.Id))!.Members.Single();
        Assert.Equal(Make.HashOf(@"D:\files\1000003.zip"), member.FileHash);
        Assert.Equal("Option/Option.unitypackage", member.Package);
        Assert.Equal("Option.unitypackage (1000003.zip)", detail.Members.Single().SourceText);
    });

    [Fact]
    public Task 窓でキャンセルすると_足さない() => TestApp.Run(async app =>
    {
        var (_, detail) = await OpenAsync(app, [], [Make.Item(Costume, "作り物の衣装")]);
        app.PickFiles = _ => false;

        detail.AddMemberCommand.Execute("作り物の衣装");
        await UiThread.Until(() => app.FilePicks.Count == 1, "窓が出る");
        await app.SettleAsync();

        Assert.Empty((await app.Services.Modifications.LoadAsync(detail.Record.Id))!.Members);
        Assert.Equal(string.Empty, detail.AddNotice.Text);
    });

    [Fact]
    public void フォルダと外したファイルは選べず_選べる物が無い商品は欄を作らずに空の行になる()
    {
        // フォルダは中身のハッシュを持たないので、使ったファイルとして記録できない
        var item = Make.Item(Costume, "作り物の衣装").WithFiles(Make.File(@"D:\files\old.zip", detached: true));
        item = item with { Local = item.Local with { LocalFolders = [new LocalFolderRecord { Path = @"D:\files\costume" }] } };

        var files = new MemberFilePickViewModel([item]);

        Assert.False(files.HasChoices);
        var member = Assert.Single(files.MembersFor(Costume, DateTimeOffset.Now));
        Assert.Null(member.FileHash);
        Assert.Null(member.Package);
    }

    [Fact]
    public Task 名前で足す窓で欄を足して2つ選ぶと_選んだ順に2行入る() => TestApp.Run(async app =>
    {
        // ユーザ指示 2026-11-12「二つまでしか選べないのは変」：足す窓でも欄を足せる（依存物と本体を両方入れた商品）
        var (_, detail) = await OpenAsync(app, [], [TwoPackages(Costume, "作り物の衣装")]);
        app.PickFiles = model =>
        {
            var choice = model.Choices.Single();
            choice.Selected = choice.Options.Single(option => option.Label == "Option.unitypackage");
            choice.AddSlot()!.Selected = choice.Options.Single(option => option.Label == "Body.unitypackage");
            return true;
        };

        detail.AddMemberCommand.Execute("作り物の衣装");
        await UiThread.Until(() => detail.Members.Count == 2, "2行足される");

        var members = (await app.Services.Modifications.LoadAsync(detail.Record.Id))!.Members;
        Assert.Equal(["Option/Option.unitypackage", "Body/Body.unitypackage"], members.Select(member => member.Package));
        Assert.Equal("「作り物の衣装」を追加しました。", detail.AddNotice.Text);
    });
    [Fact]
    public Task まとめて足すときは_商品ごとに選んだ物が入り_選べるファイルの無い商品は行を出さない() => TestApp.Run(async app =>
    {
        var one = Make.Item(Shader, "作り物のシェーダー");
        var two = TwoPackages(Costume, "作り物の衣装");
        var none = Make.Item(Hair, "作り物の髪").WithFiles();
        await app.AddItemAsync(Make.Item(Avatar, "作り物のアバター"));
        await app.StartAsync();
        var created = Assert.IsType<CommandResult.ModificationCreated>(
            await app.Services.Commands.ExecuteAsync(new UiCommand.CreateModification(Avatar, "夏の改変")));

        var files = new MemberFilePickViewModel([one, two, none]);
        Assert.True(files.ShowsNames);
        Assert.Equal([Shader, Costume], files.Choices.Select(choice => choice.Item.Id));
        // 1つだけの商品は選んでおき、2つ以上の商品は選ばない
        Assert.False(files.Choices[0].Selected.IsNone);
        Assert.True(files.Choices[1].Selected.IsNone);
        files.Choices[1].Selected = files.Choices[1].Options[1];

        var result = await ItemSelectionActions.AddPickedAsync(app.Services, [created.Record], [one, two, none], files);

        Assert.Equal("「夏の改変」に 3 件を追加しました。", result.Text);
        var members = (await app.Services.Modifications.LoadAsync(created.Record.Id))!.Members;
        Assert.Equal(Make.HashOf($@"D:\files\{Shader}.zip"), members[0].FileHash);
        Assert.Equal("Body/Body.unitypackage", members[1].Package);
        Assert.Null(members[2].FileHash);
    });

    [Fact]
    public Task まとめて足すときに欄を足した商品は選んだ数だけ行が入り_知らせは商品の数で言う() => TestApp.Run(async app =>
    {
        var one = Make.Item(Shader, "作り物のシェーダー");
        var two = TwoPackages(Costume, "作り物の衣装");
        await app.AddItemAsync(Make.Item(Avatar, "作り物のアバター"));
        await app.StartAsync();
        var created = Assert.IsType<CommandResult.ModificationCreated>(
            await app.Services.Commands.ExecuteAsync(new UiCommand.CreateModification(Avatar, "夏の改変")));

        var files = new MemberFilePickViewModel([one, two]);
        Assert.False(files.Choices[0].AllowsMore);
        files.Choices[1].Selected = files.Choices[1].Options[1];
        files.Choices[1].AddSlot()!.Selected = files.Choices[1].Options[2];

        var result = await ItemSelectionActions.AddPickedAsync(app.Services, [created.Record], [one, two], files);

        Assert.Equal("「夏の改変」に 2 件を追加しました。", result.Text);
        var members = (await app.Services.Modifications.LoadAsync(created.Record.Id))!.Members;
        Assert.Equal([Shader, Costume, Costume], members.Select(member => member.ItemId));
        Assert.Equal(["Body/Body.unitypackage", "Option/Option.unitypackage"], members.Skip(1).Select(member => member.Package));
        // 同じ商品の2行も、足した日時で見分けられる（行を中身で指す）
        Assert.NotEqual(members[1].AddedAt, members[2].AddedAt);
    });

    [Fact]
    public Task 改変を選ぶ窓は_選べるファイルがあるときだけ使ったファイルの欄を持ち_前提の文を言い分ける() => TestApp.Run(async app =>
    {
        await app.StartAsync();
        var withFiles = new MemberFilePickViewModel([Make.Item(Costume, "作り物の衣装")]);
        var withoutFiles = new MemberFilePickViewModel([Make.Item(Costume, "作り物の衣装").WithFiles()]);

        Assert.False(withFiles.ShowsNames);
        Assert.True(Build(withFiles).HasFiles);
        Assert.False(Build(withoutFiles).HasFiles);
        Assert.Equal("使ったファイルを選ぶと記録します。選ばなくても追加できます。", ModificationPicking.FilesContextText(withFiles, "送ってください。"));
        Assert.Equal("使ったファイルは記録されません。送ってください。", ModificationPicking.FilesContextText(withoutFiles, "送ってください。"));

        PickModificationDialogViewModel Build(MemberFilePickViewModel files) => ModificationPicking.BuildDialog(
            app.Services, "改変に追加", "見出し", "前提", [], "今ある改変に追加", "追加", "改変がまだありません。", files);
    });
}

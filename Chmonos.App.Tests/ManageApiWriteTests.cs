using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// タグ・属性の管理の画面を開いている間に、外から使う API が整理を書いた時（2026-12-04・docs/spec/local-api-organize-tags.md）。
/// 画面が古い一覧のままだと、欄に古いメモが残り、続けて打つと API の書いた分を古い文で消す。API の書き込みは命令の口で書き、知らせを送って再現する
/// </summary>
public class ManageApiWriteTests
{
    private static async Task<(MainViewModel Main, TagManageViewModel Tags)> OpenTagsAsync(TestApp app)
    {
        var item = Make.Item("1000001", "作り物の衣装");
        await app.AddItemAsync(item with { Local = item.Local with { UserTags = [new UserTagAssignment { Top = "作り物の甲" }] } });
        await app.Store.UserTags.SaveAsync(new UserTagMaster { Tops = [new UserTagTop { Name = "作り物の甲", Memo = "前のメモ" }] });
        var main = await app.StartAsync();
        main.ShowTagManageCommand.Execute(null);
        var tags = Assert.IsType<TagManageViewModel>(main.CurrentViewModel);
        await UiThread.Until(() => tags.TopCount > 0 && tags.MemoDraft == "前のメモ", "タグの管理の読み込みが済み、大分類を選ぶ");
        return (main, tags);
    }

    [Fact]
    public Task タグの管理を開いている間にAPIがメモを書くと_欄が読み直され_続けて打ってもAPIの分が消えない() => TestApp.Run(async app =>
    {
        var (_, tags) = await OpenTagsAsync(app);

        await app.Services.Commands.ExecuteAsync(new UiCommand.SetUserTagMemo("作り物の甲", null, "API のメモ"));
        app.Services.NoteApiWrite(new Chmonos.Api.ApiWrite("userTags", []));
        await UiThread.Until(() => tags.MemoDraft == "API のメモ", "欄が API の書いたメモになる");

        tags.MemoDraft += "・追記";
        await tags.FlushPendingWritesAsync();

        Assert.Equal("API のメモ・追記", app.Store.UserTags.Load().Tops.Single().Memo);
    });

    [Fact]
    public Task タグの管理を開いている間にAPIが名前を変えると_一覧が新しい名前になる() => TestApp.Run(async app =>
    {
        var (_, tags) = await OpenTagsAsync(app);

        await app.Services.Commands.ExecuteAsync(new UiCommand.RenameUserTag("作り物の甲", null, "作り物の乙"));
        app.Services.NoteApiWrite(new Chmonos.Api.ApiWrite("userTagsRewritten", ["1000001"]));

        await UiThread.Until(() => tags.Tops.Select(row => row.Name).SequenceEqual(["作り物の乙"]), "一覧が新しい名前になる");
    });
}

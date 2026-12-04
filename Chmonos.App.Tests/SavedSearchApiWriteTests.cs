using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.App.Tests;

/// <summary>
/// 検索の画面を開いている間に、外から使う API が保存した検索を書いた時（2026-12-04・docs/spec/local-api-saved-searches.md）。
/// 画面の一覧が古いままだと、保存の小窓の「既にあります」が API の足した名前で出ず、画面から同じ名前で保存すると黙って置き換わる。
/// 名前の変更は、今の条件「保存した検索」が前の名前のまま残り、何にも当たらなくなる。API の書き込みは命令の口で書き、知らせを送って再現する
/// </summary>
public class SavedSearchApiWriteTests
{
    private static async Task<SearchViewModel> StartAsync(TestApp app)
    {
        await app.AddItemAsync(Make.Item("1000001", "夏のワンピース"));
        await app.AddItemAsync(Make.Item("1000002", "冬のコート"));
        await app.Store.SavedSearches.SaveAsync(new SavedSearchList { Entries = [new SearchHistoryEntry { Name = "作り物A", Text = "夏" }] });
        return (await app.StartAsync()).Search;
    }

    private static string[] Shown(SearchViewModel search) => search.ListItems.Select(card => card.Item.Id).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public Task APIが足すと_画面の一覧に出る() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);

        await app.Services.Commands.ExecuteAsync(new UiCommand.ChangeSavedSearches(saved => new SavedSearchList
        {
            Entries = SavedSearches.Add(saved.Entries, new SearchHistoryEntry { Name = "作り物B", Text = "冬", KeepSort = true }),
        }));
        app.Services.NoteApiWrite(new Chmonos.Api.ApiWrite("savedSearches", ["作り物B"]));

        await UiThread.Until(() => search.SavedRows.Select(row => row.Name).SequenceEqual(["作り物A", "作り物B"]), "一覧に API の足した物が出る");
    });

    [Fact]
    public Task APIが名前を変えると_今の条件の保存した検索も新しい名前で当たり続ける() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        var before = search.Modules.ToList();
        search.ModuleMenu.Single(heading => heading.Title == "保存した検索").Entries.OfType<SearchModuleMenuEntry>()
            .Single(entry => entry.Label == "作り物A").AddCommand.Execute(null);
        var module = (SavedSearchModule)search.Modules.Except(before).Single();
        await UiThread.Until(() => Shown(search).SequenceEqual(["1000001"]), "条件で絞る");

        await app.Services.Commands.ExecuteAsync(new UiCommand.ChangeSavedSearches(saved => new SavedSearchList
        {
            Entries = SavedSearches.Rename(saved.Entries, "作り物A", "作り物C"),
        }));
        app.Services.NoteApiWrite(new Chmonos.Api.ApiWrite("savedSearchesRenamed", ["作り物A", "作り物C"]));

        await UiThread.Until(() => module.Name == "作り物C", "条件の名前が付いていく");
        Assert.Equal(["1000001"], Shown(search));
        Assert.Equal(["作り物C"], search.SavedRows.Select(row => row.Name));
    });
}

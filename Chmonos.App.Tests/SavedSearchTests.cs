using System.IO;
using System.Windows;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.App.Tests;

/// <summary>
/// 保存した検索（ユーザ判断 2026-10-03・10-05）：保存・呼び出しで置き換わる・上書き・名前の変更・削除・並べ替え・
/// 今の検索と同じ行の印・JSON の読み書き。
/// </summary>
public class SavedSearchTests
{
    private static ItemRecord Categorized(string id, string name, string category)
        => Make.Item(id, name) with { Local = Make.Item(id, name).Local with { Category = category } };

    private static async Task<SearchViewModel> StartAsync(TestApp app)
    {
        await app.AddItemAsync(Categorized("1000001", "夏のワンピース", "衣装"));
        await app.AddItemAsync(Categorized("1000002", "夏の髪", "髪型"));
        await app.AddItemAsync(Categorized("1000003", "冬のコート", "衣装"));
        return (await app.StartAsync()).Search;
    }

    private static string[] Shown(SearchViewModel search) => search.ListItems.Select(card => card.Item.Id).Order(StringComparer.Ordinal).ToArray();

    private static string[] Names(SearchViewModel search) => search.SavedRows.Select(row => row.Name).ToArray();

    private static string[] StoredNames(TestApp app) => app.Store.SavedSearches.Load().Entries.Select(entry => entry.Name ?? "").ToArray();

    private static void UseCategory(SearchViewModel search, string category)
    {
        var module = (ListModule)SearchModules.Add(search, SearchModuleKind.Category);
        module.AddKey(category);
    }

    private static void SortByName(SearchViewModel search)
        => search.SortField = search.SortFields.First(field => field.Kind == SortKind.Name);

    private static SavedSearchRow Row(SearchViewModel search, string name) => search.SavedRows.First(row => row.Name == name);

    [Fact]
    public Task 保存すると_文字と条件と表示順とリストかが名前付きで書かれ_節に行が出る() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.QueryText = "夏";
        UseCategory(search, "衣装");
        SortByName(search);
        search.IsListMode = true;

        await search.SaveCurrentSearchAsync("  夏の衣装  ");

        var stored = Assert.Single(app.Store.SavedSearches.Load().Entries);
        Assert.Equal("夏の衣装", stored.Name);
        Assert.Equal("夏", stored.Text);
        Assert.Equal("Category", Assert.Single(stored.Modules).Kind);
        Assert.Equal(["衣装"], stored.Modules[0].Items);
        Assert.Equal("名前順", stored.Sort);
        Assert.Equal(ResultView.List, stored.View);
        Assert.Equal(["夏の衣装"], Names(search));
        Assert.True(Row(search, "夏の衣装").IsCurrent);
        Assert.Equal("夏の衣装", search.CurrentSavedName);
    });

    [Fact]
    public Task 呼び出すと_条件と文字と表示順とカードかリストかが置き換わる() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.QueryText = "夏";
        UseCategory(search, "衣装");
        SortByName(search);
        search.IsListMode = true;
        await search.SaveCurrentSearchAsync("夏の衣装");

        // 別の検索にしてから呼び出す。今の値の上に重ねず、置き換える
        search.ClearFiltersCommand.Execute(null);
        search.QueryText = "冬";
        search.SortField = search.SortFields.First(field => field.Kind == SortKind.AcquiredAt);
        search.IsListMode = false;
        Assert.Null(search.CurrentSavedName);

        Row(search, "夏の衣装").ApplyCommand.Execute(null);

        Assert.Equal("夏", search.QueryText);
        Assert.Equal(["1000001"], Shown(search));
        Assert.Equal(SortKind.Name, search.SortField.Kind);
        Assert.True(search.IsListMode);
        Assert.Equal("夏の衣装", search.CurrentSavedName);
    });

    [Fact]
    public Task 既定の表示順で保存した物を呼び出すと_今の表示順も既定に戻る() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.QueryText = "夏";
        await search.SaveCurrentSearchAsync("夏");

        SortByName(search);
        Row(search, "夏").ApplyCommand.Execute(null);

        Assert.Equal(SearchViewModel.DefaultSort.Label, search.Sort.Label);
        Assert.False(search.IsListMode);
    });

    /// <summary>
    /// 既定が入手日の新しい順だった間（〜2026-11）は、その順を null で書いた。既定をカテゴリにした後も、
    /// その記録はカテゴリでなく入手日の新しい順で開く（使う人が選んでいた順を消さない）
    /// </summary>
    [Fact]
    public Task 表示順をnullで書いた前の保存した検索は_入手日の新しい順で開く() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        SortByName(search);

        search.ApplySaved(new SearchHistoryEntry { Name = "前の版で保存", Text = "夏", Sort = null });

        Assert.Equal(SortKind.AcquiredAt, search.SortField.Kind);
        Assert.True(search.SortsDescending);
        Assert.Equal("入手日が新しい順", search.Sort.Label);
        Assert.Empty(app.Notices);
    });

    [Fact]
    public Task 入手日の新しい順で保存すると_表示順はnullで書き_呼び出すと入手日の新しい順に戻る() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.QueryText = "夏";
        search.SortField = search.SortFields.First(field => field.Kind == SortKind.AcquiredAt);
        search.SortsDescending = true;
        await search.SaveCurrentSearchAsync("夏");
        Assert.Null(Assert.Single(app.Store.SavedSearches.Load().Entries).Sort);

        SortByName(search);
        Row(search, "夏").ApplyCommand.Execute(null);

        Assert.Equal("入手日が新しい順", search.Sort.Label);
    });

    [Fact]
    public Task 今は無い表示順で保存した物を呼び出すと_既定の順で並べて窓で言い_今は無いタグの値は条件に残す() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);

        search.ApplySaved(new SearchHistoryEntry
        {
            Name = "消えた属性",
            Sort = "消した属性 が高い順",
            Modules = [new SearchModuleState { Kind = "Category", Items = ["消したカテゴリ"] }],
        });

        Assert.Equal(SearchViewModel.DefaultSort.Label, search.Sort.Label);
        var notice = Assert.Single(app.Notices);
        Assert.Contains("消した属性 が高い順", notice.Text);
        Assert.Equal(MessageBoxImage.Warning, notice.Icon);

        // 黙って落とすと保存したときより広い結果が出る。値は条件に見えたまま、0件になる
        Assert.Equal(["消したカテゴリ"], ((ListModule)search.Modules.Single(module => module.Kind == SearchModuleKind.Category)).Chips.Select(chip => chip.Key));
        Assert.Empty(Shown(search));
    });

    [Fact]
    public Task 上書きすると_名前と場所はそのままで中身が今の検索になる_同じ検索のときは押せない() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.QueryText = "夏";
        await search.SaveCurrentSearchAsync("A");
        search.QueryText = "冬";
        await search.SaveCurrentSearchAsync("B");
        Assert.False(Row(search, "B").OverwriteCommand.CanExecute(null));

        search.QueryText = "コート";
        Assert.True(Row(search, "A").OverwriteCommand.CanExecute(null));
        app.AnswerSavedSearch = _ => true;
        await search.OverwriteSavedAsync("A");

        Assert.Equal(["A", "B"], StoredNames(app));
        Assert.Equal("コート", app.Store.SavedSearches.Load().Entries[0].Text);
        Assert.Equal("A", search.CurrentSavedName);
        Assert.Contains("戻せません", app.SavedSearchDialogs.Last().Message);
    });

    [Fact]
    public Task 上書きと削除は_確認でキャンセルすると何も書かない() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.QueryText = "夏";
        await search.SaveCurrentSearchAsync("A");
        search.QueryText = "冬";

        await search.OverwriteSavedAsync("A");
        await search.DeleteSavedAsync("A");

        // 上書きは含める物を選ぶ窓（Enter で押さない）、削除は確かめの知らせ（既定はキャンセル）
        Assert.False(Assert.Single(app.SavedSearchDialogs).CommitIsDefault);
        Assert.Equal(MessageBoxResult.Cancel, Assert.Single(app.Notices).DefaultResult);
        var stored = Assert.Single(app.Store.SavedSearches.Load().Entries);
        Assert.Equal("夏", stored.Text);
    });

    [Fact]
    public Task 名前を変えると_書き換わり_ほかの行と同じ名前には変えない() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.QueryText = "夏";
        await search.SaveCurrentSearchAsync("A");
        search.QueryText = "冬";
        await search.SaveCurrentSearchAsync("B");

        await search.RenameSavedAsync("A", " 夏の物 ");
        await search.RenameSavedAsync("B", "夏の物");

        Assert.Equal(["夏の物", "B"], StoredNames(app));
        Assert.Equal(["夏の物", "B"], Names(search));
    });

    [Fact]
    public Task 削除すると行が消える() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.QueryText = "夏";
        await search.SaveCurrentSearchAsync("A");
        search.QueryText = "冬";
        await search.SaveCurrentSearchAsync("B");
        app.Answer = _ => MessageBoxResult.OK;

        await search.DeleteSavedAsync("A");

        Assert.Equal(["B"], StoredNames(app));
        Assert.Equal(["B"], Names(search));
        Assert.Contains("元に戻せません", app.Notices.Single().Text);
    });

    [Fact]
    public Task 上へ下へで並べ替え_端の行はその向きに動かせない() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        foreach (var name in new[] { "A", "B", "C" })
        {
            search.QueryText = name;
            await search.SaveCurrentSearchAsync(name);
        }

        Assert.False(Row(search, "A").MoveUpCommand.CanExecute(null));
        Assert.False(Row(search, "C").MoveDownCommand.CanExecute(null));

        await search.MoveSavedAsync("C", -1);
        await search.MoveSavedAsync("A", +1);

        Assert.Equal(["C", "A", "B"], StoredNames(app));
        Assert.Equal(["C", "A", "B"], Names(search));
    });

    [Fact]
    public Task 今の検索と同じ行だけに印が付き_カードとリストが違えば同じではない() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.QueryText = "夏";
        await search.SaveCurrentSearchAsync("夏");
        search.QueryText = "冬";
        await search.SaveCurrentSearchAsync("冬");

        Assert.Equal([false, true], search.SavedRows.Select(row => row.IsCurrent));
        Assert.Equal("冬", search.CurrentSavedName);

        search.IsListMode = true;
        Assert.All(search.SavedRows, row => Assert.False(row.IsCurrent));
        Assert.Null(search.CurrentSavedName);

        search.IsListMode = false;
        search.QueryText = "夏";
        Assert.Equal("夏", search.CurrentSavedName);
    });

    [Fact]
    public Task 保存の小窓は_今の条件の要約を名前に入れて始まり_同じ名前は既にありますで止める() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        Assert.Equal(string.Empty, search.SavedNamePrefill());

        search.QueryText = "夏";
        UseCategory(search, "衣装");
        Assert.Equal("夏 / カテゴリ：衣装", search.SavedNamePrefill());

        var dialog = new SavedSearchNameDialogViewModel(SavedSearchNameDialogViewModel.Purpose.Save, search.SavedNamePrefill(), ["夏の衣装"]);
        Assert.Equal("条件と「対象」「オプション」は、いつも保存されます。", dialog.Note);
        Assert.True(dialog.CanCommit);
        dialog.Name = " 夏の衣装 ";
        Assert.True(dialog.IsTaken);
        Assert.False(dialog.CanCommit);
        dialog.Name = "  ";
        Assert.False(dialog.IsTaken);
        Assert.False(dialog.CanCommit);
    });

    [Fact]
    public Task 多いときだけ探す欄を出し_名前か要約に含む行だけを並べる() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        for (var index = 1; index <= SearchViewModel.SavedSearchVisibleRows; index++)
        {
            search.QueryText = $"語{index}";
            await search.SaveCurrentSearchAsync($"検索{index}");
        }

        Assert.False(search.ShowsSavedFilter);

        search.QueryText = "コート";
        await search.SaveCurrentSearchAsync("冬物");
        Assert.True(search.ShowsSavedFilter);

        search.SavedFilter = "こーと";
        Assert.Equal(["冬物"], Names(search));
        search.SavedFilter = "無い語";
        Assert.Empty(search.SavedRows);
        Assert.True(search.ShowsSavedFilterEmpty);
    });

    [Fact]
    public Task 今の検索と同じ物があるとき_ボタンの印が出て_呼び出すと一覧を閉じる合図が出る() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.QueryText = "夏";
        Assert.False(search.ShowsCurrentSaved);
        await search.SaveCurrentSearchAsync("夏");
        Assert.True(search.ShowsCurrentSaved);

        search.QueryText = "冬";
        Assert.False(search.ShowsCurrentSaved);

        var closed = 0;
        search.SavedApplied += () => closed++;
        Row(search, "夏").ApplyCommand.Execute(null);
        Assert.Equal(1, closed);
        Assert.True(search.ShowsCurrentSaved);
    });

    [Fact]
    public Task 上書きの確認の窓は_条件を上書きと言う() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.QueryText = "夏";
        await search.SaveCurrentSearchAsync("A");
        search.QueryText = "冬";
        await search.OverwriteSavedAsync("A");

        var dialog = Assert.Single(app.SavedSearchDialogs);
        Assert.Equal("条件を上書き", dialog.Title);
        Assert.Contains("条件を上書きします", dialog.Message);
        Assert.False(dialog.ShowsName);
        Assert.Empty(app.Notices);
    });

    // ---- 含める物を選ぶ（ユーザ判断 2026-11-27・案1） ----

    [Fact]
    public Task 保存の小窓は_文字を打っている時だけ検索文字列のチェックを出し_表示順と形はいつも出す() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        UseCategory(search, "衣装");
        search.SaveCurrentSearchCommand.Execute(null);
        search.QueryText = "夏";
        search.SaveCurrentSearchCommand.Execute(null);

        Assert.Equal(2, app.SavedSearchDialogs.Count);
        Assert.False(app.SavedSearchDialogs[0].ShowsTextPart);
        Assert.True(app.SavedSearchDialogs[1].ShowsTextPart);
        Assert.All(app.SavedSearchDialogs, dialog =>
        {
            Assert.True(dialog.ShowsParts);
            Assert.True(dialog.IncludeText && dialog.IncludeSort && dialog.IncludeView);
            Assert.DoesNotContain("表示順", dialog.Note);
        });
    });

    [Fact]
    public Task 検索文字列を外して保存すると_文字は空で書かれ_呼び出すと文字を消して条件だけで絞る() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.QueryText = "夏";
        UseCategory(search, "衣装");
        app.AnswerSavedSearch = dialog =>
        {
            dialog.IncludeText = false;
            return true;
        };
        search.SaveCurrentSearchCommand.Execute(null);
        await app.SettleAsync();

        var stored = Assert.Single(app.Store.SavedSearches.Load().Entries);
        Assert.Equal(string.Empty, stored.Text);
        Assert.False(stored.KeepSort);
        Assert.False(search.ShowsCurrentSaved);

        Row(search, stored.Name!).ApplyCommand.Execute(null);
        Assert.Equal(string.Empty, search.QueryText);
        Assert.Equal(["1000001", "1000003"], Shown(search));
    });

    [Fact]
    public Task 表示順と形を外して保存すると_nullと別の印で書かれ_呼び出しても今の順と形のまま_印も付く() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        UseCategory(search, "衣装");
        await search.SaveCurrentSearchAsync("A", entry => SavedSearches.WithParts(entry, text: true, sort: false, view: false));

        var json = await File.ReadAllTextAsync(app.Store.Paths.SavedSearchesFile);
        Assert.Contains("\"keepSort\": true", json);
        Assert.Contains("\"keepView\": true", json);
        var stored = Assert.Single(app.Store.SavedSearches.Load().Entries);
        Assert.Null(stored.Sort);
        Assert.Null(stored.View);

        // 順と形を変えても、呼び出して変わらないので今の検索と同じ（✓ が付いたまま）
        SortByName(search);
        search.IsListMode = true;
        Assert.Equal("A", search.CurrentSavedName);

        Row(search, "A").ApplyCommand.Execute(null);
        Assert.Equal(SortKind.Name, search.SortField!.Kind);
        Assert.True(search.IsListMode);
    });

    [Fact]
    public Task 含めるのが既定なら_新しい欄は書かれない() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.QueryText = "夏";
        await search.SaveCurrentSearchAsync("A");

        var json = await File.ReadAllTextAsync(app.Store.Paths.SavedSearchesFile);
        Assert.DoesNotContain("keepSort", json);
        Assert.DoesNotContain("keepView", json);
    });

    [Fact]
    public Task 上書きの窓は_元の行に合わせて始まり_選んだ物で書く() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        UseCategory(search, "衣装");
        await search.SaveCurrentSearchAsync("文字なし", entry => SavedSearches.WithParts(entry, text: true, sort: false, view: true));
        search.QueryText = "夏";
        await search.SaveCurrentSearchAsync("文字あり");

        search.QueryText = "コート";
        app.AnswerSavedSearch = _ => false;
        await search.OverwriteSavedAsync("文字なし");
        await search.OverwriteSavedAsync("文字あり");
        var (empty, full) = (app.SavedSearchDialogs[0], app.SavedSearchDialogs[1]);
        Assert.True(empty.ShowsTextPart);
        Assert.False(empty.IncludeText);
        Assert.False(empty.IncludeSort);
        Assert.True(empty.IncludeView);
        Assert.True(full.IncludeText && full.IncludeSort && full.IncludeView);

        // 初めの状態のまま上書き：文字は空、表示順は含めないまま
        app.AnswerSavedSearch = _ => true;
        await search.OverwriteSavedAsync("文字なし");
        var stored = app.Store.SavedSearches.Load().Entries[0];
        Assert.Equal("文字なし", stored.Name);
        Assert.Equal(string.Empty, stored.Text);
        Assert.True(stored.KeepSort);
    });

    [Fact]
    public Task 手で直したJSONの欠けた配列とnullの行を読める() => TestApp.Run(async app =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(app.Store.Paths.SavedSearchesFile)!);
        await File.WriteAllTextAsync(app.Store.Paths.SavedSearchesFile, """
            {
              "entries": [
                { "name": "配列なし", "text": "夏", "modules": null, "targets": null, "view": "list" },
                null,
                { "name": "条件だけ", "modules": [ { "kind": "Category", "enabled": true, "items": null } ] }
              ]
            }
            """);

        var search = await StartAsync(app);

        Assert.Equal(["配列なし", "条件だけ"], Names(search));
        Row(search, "配列なし").ApplyCommand.Execute(null);
        Assert.Equal("夏", search.QueryText);
        Assert.True(search.IsListMode);
    });

    [Fact]
    public Task 保存したファイルは_計算で出せる値を書かず_カードかリストかを語で書く() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.QueryText = "夏";
        search.IsListMode = true;
        await search.SaveCurrentSearchAsync("夏");

        var json = await File.ReadAllTextAsync(app.Store.Paths.SavedSearchesFile);
        Assert.Contains("\"view\": \"list\"", json);
        Assert.Contains("\"name\": \"夏\"", json);
        Assert.DoesNotContain("fingerprint", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("isNamed", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"summary\": \"夏\"", json);
    });

    /// <summary>
    /// 編集で新しいカテゴリを入れたら、置いてある条件の候補にも出る（外部の点検 2026-10-07。前は全件を読み直すまで古いままだった）。
    /// </summary>
    [Fact]
    public Task 編集で新しいカテゴリを入れたら_置いてある条件の候補に出る() => TestApp.Run(async app =>
    {
        var item = Make.Item("9901101", "作り物の衣装") with { Local = new LocalBlock { Category = "前のカテゴリ" } };
        await app.AddItemAsync(item);
        var main = await app.StartAsync();
        var search = main.Search;
        var module = (ListModule)SearchModules.Add(search, SearchModuleKind.Category);

        search.NoteItemChanged(item with { Local = item.Local with { Category = "新しいカテゴリ" } });
        await app.SettleAsync();
        module.AddCommand.Execute("新しいカテゴリ");

        Assert.Contains(module.Chips, chip => chip.Text == "新しいカテゴリ");
    });

    // ---- フォルダ（1階層・ユーザ判断 2026-11-27） ----

    private static async Task<SearchViewModel> WithFoldersAsync(TestApp app)
    {
        var search = await StartAsync(app);
        foreach (var name in new[] { "A", "B", "C", "D" })
        {
            search.QueryText = name;
            await search.SaveCurrentSearchAsync(name);
        }

        await search.MoveSavedToFolderAsync("A", "衣装");
        await search.MoveSavedToFolderAsync("C", "衣装");
        await search.MoveSavedToFolderAsync("B", "髪");
        return search;
    }

    [Fact]
    public Task フォルダへ移すと_書かれ_一覧はフォルダの外を先にフォルダの先頭に見出しを出す() => TestApp.Run(async app =>
    {
        var search = await WithFoldersAsync(app);

        Assert.Equal(["D", "A", "C", "B"], Names(search));
        Assert.Equal([null, "衣装", null, "髪"], search.SavedRows.Select(row => row.FolderHeader));
        Assert.Equal(["衣装", "髪"], app.Store.SavedSearches.Load().Entries.Select(entry => entry.Folder).OfType<string>().Distinct());

        // 上へ・下へはフォルダの中の端で止まる
        Assert.False(Row(search, "A").MoveUpCommand.CanExecute(null));
        Assert.True(Row(search, "A").MoveDownCommand.CanExecute(null));
        Assert.False(Row(search, "C").MoveDownCommand.CanExecute(null));
        Assert.False(Row(search, "D").MoveDownCommand.CanExecute(null));
    });

    [Fact]
    public Task フォルダへ移すの行き先は_今あるほかのフォルダと新しいフォルダと_入っている時だけフォルダの外() => TestApp.Run(async app =>
    {
        var search = await WithFoldersAsync(app);

        Assert.Equal(["髪", "新しいフォルダ…", "フォルダの外"], Row(search, "A").FolderTargets.Select(target => target.Header));
        Assert.Equal(["衣装", "髪", "新しいフォルダ…"], Row(search, "D").FolderTargets.Select(target => target.Header));

        Row(search, "D").FolderTargets[1].Command!.Execute(null);
        await app.SettleAsync();
        Assert.Equal("髪", app.Store.SavedSearches.Load().Entries.Single(entry => entry.Name == "D").Folder);
    });

    [Fact]
    public Task フォルダの見出しの上へ下へは_隣のフォルダと中身ごと入れ替え_端のフォルダでは押せない() => TestApp.Run(async app =>
    {
        var search = await WithFoldersAsync(app);
        Assert.Equal(["D", "A", "C", "B"], Names(search));

        // 見出しの付いた行（フォルダの先頭の行）だけが持つ。フォルダの外の行は持たない
        Assert.Null(Row(search, "D").MoveFolderUpCommand);
        Assert.Null(Row(search, "C").MoveFolderUpCommand);
        Assert.False(Row(search, "A").MoveFolderUpCommand!.CanExecute(null));
        Assert.True(Row(search, "A").MoveFolderDownCommand!.CanExecute(null));
        Assert.True(Row(search, "B").MoveFolderUpCommand!.CanExecute(null));
        Assert.False(Row(search, "B").MoveFolderDownCommand!.CanExecute(null));

        Row(search, "A").MoveFolderDownCommand!.Execute(null);
        await UiThread.Until(() => Names(search).SequenceEqual(["D", "B", "A", "C"]), "フォルダが入れ替わる");

        // 中身ごと動き、フォルダの欄は変わらない。端は逆になる
        var stored = app.Store.SavedSearches.Load().Entries.ToDictionary(entry => entry.Name ?? "", entry => entry.Folder);
        Assert.Equal(new Dictionary<string, string?> { ["A"] = "衣装", ["B"] = "髪", ["C"] = "衣装", ["D"] = null }, stored);
        Assert.False(Row(search, "B").MoveFolderUpCommand!.CanExecute(null));
        Assert.True(Row(search, "B").MoveFolderDownCommand!.CanExecute(null));
        Assert.False(Row(search, "A").MoveFolderDownCommand!.CanExecute(null));
    });

    [Fact]
    public Task フォルダの名前の変更と削除は_中身をまとめて動かし_保存した検索は消さない() => TestApp.Run(async app =>
    {
        var search = await WithFoldersAsync(app);

        await search.RenameSavedFolderAsync("衣装", "服");
        Assert.Equal([null, "服", null, "髪"], search.SavedRows.Select(row => row.FolderHeader));

        await search.RemoveSavedFolderAsync("服");
        Assert.Equal(["D", "A", "C", "B"], Names(search));
        Assert.Equal(4, app.Store.SavedSearches.Load().Entries.Count);
        Assert.Equal([null, null, null, "髪"], search.SavedRows.Select(row => row.FolderHeader));
        Assert.Empty(app.Notices);
    });

    [Fact]
    public Task 探す欄はフォルダの名前にも当たり_中身を全部出す() => TestApp.Run(async app =>
    {
        var search = await WithFoldersAsync(app);
        search.QueryText = "E";
        await search.SaveCurrentSearchAsync("E");
        search.QueryText = "F";
        await search.SaveCurrentSearchAsync("F");

        search.SavedFilter = "衣";

        Assert.Equal(["A", "C"], Names(search));
        Assert.Equal("衣装", search.SavedRows[0].FolderHeader);
    });

    [Fact]
    public void フォルダの名前の小窓は_今あるフォルダと同じなら既にあります()
    {
        var model = new SavedSearchNameDialogViewModel(SavedSearchNameDialogViewModel.Purpose.NewFolder, string.Empty, ["衣装"]);
        model.Name = " 衣装 ";

        Assert.Equal("新しいフォルダ", model.Title);
        Assert.Equal("移動", model.CommitText);
        Assert.True(model.IsTaken);
        Assert.False(model.CanCommit);
        Assert.Equal("フォルダの名前を変更", new SavedSearchNameDialogViewModel(SavedSearchNameDialogViewModel.Purpose.RenameFolder, "衣装", []).Title);
    }
}

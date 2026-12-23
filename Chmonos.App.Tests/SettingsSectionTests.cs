using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Tests;

/// <summary>
/// 設定の「保存しました。」を出さない決め事と、カテゴリの記憶（ユーザ判断 2026-12-11：左にカテゴリ、右に1つ）。
/// </summary>
public class SettingsSectionTests
{
    private static async Task<SettingsViewModel> OpenSettingsAsync(TestApp app)
    {
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        await UiThread.Until(() => !settings.IsLoading, "設定を読み終わる");
        return settings;
    }

    [Fact]
    public Task 保存できたときは_何も出さない() => TestApp.Run(async app =>
    {
        var settings = await OpenSettingsAsync(app);

        settings.ShowSubTagsInList = !settings.ShowSubTagsInList;
        await app.SettleAsync();

        Assert.False(settings.HasStatus);
        Assert.Equal(string.Empty, settings.Status);
    });

    [Fact]
    public Task 範囲の外を打ったときは_丸めた旨をその欄の下に出し_保存が終わっても残る_上の段には出さない() => TestApp.Run(async app =>
    {
        var settings = await OpenSettingsAsync(app);

        settings.SearchHistoryCount = 500;
        await app.SettleAsync();

        var note = settings.Notes[nameof(SettingsViewModel.SearchHistoryCount)];
        Assert.Contains("検索の履歴を残す件数に入れられるのは 1〜", note);
        Assert.Contains("にしました。", note);
        Assert.False(settings.HasStatus);

        // ほかの欄には出ない。範囲の中に打ち直したら消える
        Assert.Equal(string.Empty, settings.Notes[nameof(SettingsViewModel.RefreshIntervalDays)]);
        settings.SearchHistoryCount = 5;
        await app.SettleAsync();
        Assert.Equal(string.Empty, settings.Notes[nameof(SettingsViewModel.SearchHistoryCount)]);
    });

    [Fact]
    public Task 同じキーを割り当てると_外した旨を割り当てた行に出し_上の段には出さない() => TestApp.Run(async app =>
    {
        var settings = await OpenSettingsAsync(app);
        var first = settings.ShortcutRows[0];
        var second = settings.ShortcutRows[1];

        settings.AssignShortcut(first, "Ctrl+Shift+F9");
        settings.AssignShortcut(second, "Ctrl+Shift+F9");
        await app.SettleAsync();

        Assert.Equal(string.Empty, first.Gesture);
        Assert.Equal($"同じキーだったので、「{first.Label}」の割り当てを外しました。", second.Note);
        Assert.Equal(string.Empty, first.Note);
        Assert.False(settings.HasStatus);

        // 次の割り当てで前の知らせは消える
        settings.AssignShortcut(second, "Ctrl+Shift+F8");
        Assert.Equal(string.Empty, second.Note);
    });

    [Fact]
    public Task 幅を戻した知らせは_そのボタンの下に出し_上の段には出さない() => TestApp.Run(async app =>
    {
        var settings = await OpenSettingsAsync(app);

        settings.ResetPaneWidthsCommand.Execute(null);

        Assert.Equal("画面の幅をすべて元に戻しました。", settings.PaneWidthNote);
        Assert.False(settings.HasStatus);
        Assert.Equal(string.Empty, settings.DataStatus);
    });

    [Fact]
    public Task カテゴリは1つだけを出し_選んだカテゴリはアプリを閉じるまで覚える() => TestApp.Run(async app =>
    {
        SettingsViewModel.ResetSectionsForTest();
        try
        {
            var settings = await OpenSettingsAsync(app);
            Assert.Equal("appearance", settings.SelectedCategory);
            Assert.Equal(
                ["見た目", "一覧と検索", "商品ページ", "操作", "取り込み", "取得と通信", "データ", "API", "このアプリについて"],
                settings.Categories.Select(row => row.Label));
            Assert.Equal("見た目", settings.SelectedCategoryLabel);

            settings.SelectedCategory = "data";
            Assert.Equal(
                [false, false, false, false, false, false, true, false, false],
                new[] { settings.ShowsAppearance, settings.ShowsLists, settings.ShowsItemPage, settings.ShowsOperation, settings.ShowsImport, settings.ShowsFetch, settings.ShowsData, settings.ShowsApi, settings.ShowsAbout });

            // 無い鍵は無視する
            settings.SelectedCategory = "hidden";
            Assert.Equal("data", settings.SelectedCategory);

            // 画面を移って戻ると作り直される。選んでいたカテゴリのまま
            var reopened = await OpenSettingsAsync(app);
            Assert.Equal("data", reopened.SelectedCategory);
            Assert.True(reopened.ShowsData);

            // アプリを閉じて開き直した形（最初のカテゴリから）
            SettingsViewModel.ResetSectionsForTest();
            Assert.Equal("appearance", (await OpenSettingsAsync(app)).SelectedCategory);
        }
        finally
        {
            SettingsViewModel.ResetSectionsForTest();
        }
    });

    [Fact]
    public Task 探すと当たったカテゴリだけを左に出し_今のカテゴリに無ければ当たった最初へ移り_探し終えると元のカテゴリへ戻る() => TestApp.Run(async app =>
    {
        SettingsViewModel.ResetSectionsForTest();
        try
        {
            var settings = await OpenSettingsAsync(app);
            settings.SelectedCategory = "operation";

            settings.SearchText = "ポート";
            settings.ApplyCategoryHits(new Dictionary<string, int> { ["fetch"] = 1, ["api"] = 2 });
            Assert.Equal("fetch", settings.SelectedCategory);
            Assert.True(settings.ShowsFetch);
            Assert.Equal(["取得と通信", "API"], settings.Categories.Where(row => row.IsShown).Select(row => row.Label));
            Assert.Equal(2, settings.Categories.Single(row => row.Key == "api").Hits);

            // 探している間に選んだカテゴリは覚えない
            settings.SelectedCategory = "api";
            Assert.True(settings.ShowsApi);

            // 今のカテゴリに当たりがあれば移らない
            settings.ApplyCategoryHits(new Dictionary<string, int> { ["fetch"] = 1, ["api"] = 1 });
            Assert.Equal("api", settings.SelectedCategory);

            settings.SearchText = string.Empty;
            settings.ApplyCategoryHits(null);
            Assert.Equal("operation", settings.SelectedCategory);
            Assert.All(settings.Categories, row => Assert.True(row.IsShown));
            Assert.All(settings.Categories, row => Assert.Null(row.Hits));
            Assert.Equal("operation", (await OpenSettingsAsync(app)).SelectedCategory);
        }
        finally
        {
            SettingsViewModel.ResetSectionsForTest();
        }
    });

    [Fact]
    public Task 指して開くと_そのカテゴリを選ぶ() => TestApp.Run(async app =>
    {
        SettingsViewModel.ResetSectionsForTest();
        try
        {
            var main = await app.StartAsync();

            main.ShowSettingsAt("lists");
            Assert.Equal("lists", Assert.IsType<SettingsViewModel>(main.CurrentViewModel).SelectedCategory);

            main.ShowSettingsAt("data"); // 設定を開いたままでも、指したカテゴリへ移る
            Assert.Equal("data", Assert.IsType<SettingsViewModel>(main.CurrentViewModel).SelectedCategory);

            main.ShowHidden();
            main.ShowSettingsAt("import");
            Assert.Equal("import", Assert.IsType<SettingsViewModel>(main.CurrentViewModel).SelectedCategory);

            // 指して開いた先も、左で選んだのと同じく覚える
            main.ShowHidden();
            main.ShowSettings();
            Assert.Equal("import", Assert.IsType<SettingsViewModel>(main.CurrentViewModel).SelectedCategory);
        }
        finally
        {
            SettingsViewModel.ResetSectionsForTest();
        }
    });

    [Fact]
    public Task 書き出しの結果が設定の画面へ渡るときは_データを選んで開く() => TestApp.Run(async app =>
    {
        SettingsViewModel.ResetSectionsForTest();
        try
        {
            var main = await app.StartAsync();
            main.ShowHidden();
            main.BeginStoreJob(StoreJobKind.Export, "書き出しています…");
            main.EndStoreJob("書き出しました。");

            main.ShowSettingsCommand.Execute(null); // 下の帯の「設定を開く」と同じ命令
            var settings = Assert.IsType<SettingsViewModel>(main.CurrentViewModel);
            Assert.Equal("data", settings.SelectedCategory);
            Assert.Equal("書き出しました。", settings.DataStatus);
        }
        finally
        {
            SettingsViewModel.ResetSectionsForTest();
        }
    });
}

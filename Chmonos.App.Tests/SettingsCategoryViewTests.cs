using System.Windows;
using System.Windows.Controls;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;

namespace Chmonos.App.Tests;

/// <summary>
/// 設定の画面の本物の XAML で、カテゴリの枠と探す欄のつながりを見る（ユーザ判断 2026-12-11：左にカテゴリ、右に1つ）。
/// 枠の Tag をカテゴリの鍵として数えるので、XAML の枠と ViewModel のカテゴリがずれていないかもここで確かめる。
/// </summary>
public class SettingsCategoryViewTests
{
    private static List<Border> Cards(SettingsView view)
        => [.. ((StackPanel)view.FindName("SectionsPanel")).Children.OfType<Border>()];

    [Fact]
    public Task カテゴリごとに枠が1つあり_選んだカテゴリの枠だけが出る() => TestApp.Run(async app =>
    {
        SettingsViewModel.ResetSectionsForTest();
        try
        {
            var main = await app.StartAsync();
            var settings = new SettingsViewModel(app.Services, main);
            await UiThread.Until(() => !settings.IsLoading, "設定を読み終わる");
            var view = new SettingsView { DataContext = settings };
            await app.SettleAsync(); // 結び付けは描く前の段で当たる

            var cards = Cards(view);
            Assert.Equal(settings.Categories.Select(row => row.Key), cards.Select(card => card.Tag as string));
            Assert.Equal(["appearance"], cards.Where(card => card.Visibility == Visibility.Visible).Select(card => card.Tag as string));

            settings.SelectedCategory = "api";
            await app.SettleAsync();
            Assert.Equal(["api"], cards.Where(card => card.Visibility == Visibility.Visible).Select(card => card.Tag as string));
        }
        finally
        {
            SettingsViewModel.ResetSectionsForTest();
        }
    });

    [Fact]
    public Task 探す欄に打つと_当たったカテゴリへ移り_空にすると元のカテゴリへ戻る() => TestApp.Run(async app =>
    {
        SettingsViewModel.ResetSectionsForTest();
        try
        {
            var main = await app.StartAsync();
            var settings = new SettingsViewModel(app.Services, main);
            await UiThread.Until(() => !settings.IsLoading, "設定を読み終わる");
            var view = new SettingsView { DataContext = settings };
            await app.SettleAsync(); // 結び付けは描く前の段で当たる

            // 「許可するオリジン」は API の開発者向け（畳んだ三角）の中にだけある
            settings.SearchText = "許可するオリジン";
            Assert.Equal("api", settings.SelectedCategory);
            Assert.Equal(["API"], settings.Categories.Where(row => row.IsShown).Select(row => row.Label));
            Assert.Equal(Visibility.Visible, Cards(view).Single(card => Equals(card.Tag, "api")).Visibility);
            Assert.False(settings.ApiDeveloperOpen); // 探すために開いた分は覚えない

            settings.SearchText = string.Empty;
            await app.SettleAsync();
            Assert.Equal("appearance", settings.SelectedCategory);
            Assert.All(settings.Categories, row => Assert.True(row.IsShown));
            Assert.Equal(["appearance"], Cards(view).Where(card => card.Visibility == Visibility.Visible).Select(card => card.Tag as string));
        }
        finally
        {
            SettingsViewModel.ResetSectionsForTest();
        }
    });
}

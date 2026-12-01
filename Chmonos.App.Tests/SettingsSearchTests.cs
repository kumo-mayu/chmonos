using System.Windows;
using System.Windows.Controls;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;

namespace Chmonos.App.Tests;

/// <summary>設定の探す欄（ユーザ判断 2026-12-01・点検 U1）。当て方・開く節・戻したときの開閉。</summary>
public class SettingsSearchTests
{
    private sealed record Scene(StackPanel Sections, Border Display, Expander DisplayExpander, Border Data, Expander DataExpander,
        CheckBox Adult, TextBlock AdultNote, CheckBox Theme, TextBlock Heading, Border Divider, SettingsSearchFilter Filter);

    private static Scene Build()
    {
        // 役割は Tag に書く（実画面は Style で見分けるが、素の Application には Style が無い）
        static TextBlock Note(string text) => new() { Text = text, Tag = SettingsSearchRole.Note };

        var adult = new CheckBox { Content = "R-18 の商品を表示する", ToolTip = "オフにすると検索の件数から外れます。" };
        var adultNote = Note("統計の金額には含まれたままです。");
        var theme = new CheckBox { Content = "表示の色" };
        var heading = new TextBlock { Text = "対応アバター", Tag = SettingsSearchRole.Heading };
        var divider = new Border { Height = 1, Tag = SettingsSearchRole.Divider };
        var avatar = new CheckBox { Content = "共通素体経由の対応アバターも表示する" };

        var displayPanel = new StackPanel();
        foreach (UIElement child in new UIElement[] { theme, divider, adult, adultNote, heading, avatar })
        {
            displayPanel.Children.Add(child);
        }

        var displayExpander = new Expander { Header = new TextBlock { Text = "表示" }, Content = displayPanel, IsExpanded = false };
        var display = new Border { Child = displayExpander };

        var dataPanel = new StackPanel();
        dataPanel.Children.Add(new CheckBox { Content = "バックアップを自動で作る" });
        var dataExpander = new Expander { Header = new TextBlock { Text = "データ" }, Content = dataPanel, IsExpanded = false };
        var data = new Border { Child = dataExpander };

        var sections = new StackPanel();
        sections.Children.Add(display);
        sections.Children.Add(data);

        var filter = new SettingsSearchFilter(sections, element => element.Tag is SettingsSearchRole role ? role : SettingsSearchRole.Row);
        return new Scene(sections, display, displayExpander, data, dataExpander, adult, adultNote, theme, heading, divider, filter);
    }

    [Fact]
    public Task 項目の字と吹き出しで当たり_当たった項目とその説明と節だけが出て_節は開く() => UiThread.Run(() =>
    {
        var scene = Build();

        var hits = scene.Filter.Apply("r-18");

        Assert.Equal(1, hits);
        Assert.Equal(Visibility.Visible, scene.Adult.Visibility);
        Assert.Equal(Visibility.Visible, scene.AdultNote.Visibility);
        Assert.Equal(Visibility.Collapsed, scene.Theme.Visibility);
        Assert.Equal(Visibility.Collapsed, scene.Heading.Visibility);
        Assert.Equal(Visibility.Collapsed, scene.Divider.Visibility);
        Assert.Equal(Visibility.Visible, scene.Display.Visibility);
        Assert.True(scene.DisplayExpander.IsExpanded);
        Assert.Equal(Visibility.Collapsed, scene.Data.Visibility);
    });

    [Fact]
    public Task 説明の字でも吹き出しの字でも当たる() => UiThread.Run(() =>
    {
        Assert.Equal(1, Build().Filter.Apply("金額"));
        Assert.Equal(1, Build().Filter.Apply("件数から"));
    });

    [Fact]
    public Task 全角半角と大文字小文字とカタカナは区別せず_空白で区切った語は全部を含む物が当たる() => UiThread.Run(() =>
    {
        var scene = Build();

        Assert.Equal(1, scene.Filter.Apply("Ｒ－18"));
        Assert.Equal(1, scene.Filter.Apply("ばっくあっぷ"));
        Assert.Equal(1, scene.Filter.Apply("バックアップ　自動"));
        Assert.Equal(0, scene.Filter.Apply("バックアップ 表示"));
    });

    [Fact]
    public Task 小見出しに当たると_その下の項目を全部出す() => UiThread.Run(() =>
    {
        var scene = Build();

        var hits = scene.Filter.Apply("対応アバター");

        Assert.Equal(1, hits);
        Assert.Equal(Visibility.Visible, scene.Heading.Visibility);
        Assert.Equal(Visibility.Collapsed, scene.Adult.Visibility);
    });

    [Fact]
    public Task 節の見出しに当たると_中を全部出す() => UiThread.Run(() =>
    {
        var scene = Build();

        Assert.True(scene.Filter.Apply("データ") >= 1);
        Assert.Equal(Visibility.Visible, scene.Data.Visibility);
        Assert.True(scene.DataExpander.IsExpanded);
        Assert.Equal(Visibility.Collapsed, scene.Display.Visibility);
    });

    [Fact]
    public Task 当たらなければ0件で全部の節が隠れる() => UiThread.Run(() =>
    {
        var scene = Build();

        Assert.Equal(0, scene.Filter.Apply("存在しない設定"));
        Assert.Equal(Visibility.Collapsed, scene.Display.Visibility);
        Assert.Equal(Visibility.Collapsed, scene.Data.Visibility);
    });

    [Fact]
    public Task 空に戻すと_見え方と節の開閉が元に戻る() => UiThread.Run(() =>
    {
        var scene = Build();
        scene.Adult.Visibility = Visibility.Collapsed; // 元から出ていない物（条件で隠れる説明など）
        scene.DataExpander.IsExpanded = true;

        scene.Filter.Apply("バックアップ");
        Assert.Equal(Visibility.Collapsed, scene.Display.Visibility);
        Assert.True(scene.DisplayExpander.IsExpanded == false);

        scene.Filter.Apply("表示の色");
        Assert.True(scene.DisplayExpander.IsExpanded);

        Assert.Null(scene.Filter.Apply("  "));
        Assert.Equal(Visibility.Visible, scene.Display.Visibility);
        Assert.Equal(Visibility.Visible, scene.Data.Visibility);
        Assert.Equal(Visibility.Visible, scene.Theme.Visibility);
        Assert.Equal(Visibility.Visible, scene.Divider.Visibility);
        Assert.Equal(Visibility.Collapsed, scene.Adult.Visibility);
        Assert.False(scene.DisplayExpander.IsExpanded);
        Assert.True(scene.DataExpander.IsExpanded);
    });

    [Fact]
    public Task 結び付けた節の開閉は_探している間に変えても保存されず_戻すと保存した値に戻る() => TestApp.Run(async app =>
    {
        SettingsViewModel.ResetSectionsForTest();
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        await UiThread.Until(() => !settings.IsLoading, "設定を読み終わる");

        var expander = new Expander { IsExpanded = false };
        System.Windows.Data.BindingOperations.SetBinding(expander, Expander.IsExpandedProperty,
            new System.Windows.Data.Binding(nameof(SettingsViewModel.SectionDisplayOpen)) { Source = settings, Mode = System.Windows.Data.BindingMode.TwoWay });
        settings.SectionDisplayOpen = false;
        var sections = new StackPanel();
        sections.Children.Add(new Border { Child = new Expander { Header = "表示", Content = new StackPanel() } });
        var filter = new SettingsSearchFilter(sections, _ => SettingsSearchRole.Row);

        settings.SearchText = "色";
        Assert.True(settings.IsSearching);
        expander.SetCurrentValue(Expander.IsExpandedProperty, true); // 探すために開く
        settings.SectionDisplayOpen = true; // 探している間の変更は覚えない
        Assert.False(settings.SectionDisplayOpen);

        settings.SearchText = string.Empty;
        filter.Apply(settings.SearchText);
        expander.InvalidateProperty(Expander.IsExpandedProperty);
        Assert.False(expander.IsExpanded);
        Assert.False(settings.SectionDisplayOpen);

        settings.SectionDisplayOpen = true; // 探していなければ今までどおり覚える
        Assert.True(settings.SectionDisplayOpen);
    });

    [Fact]
    public Task 探して0件のときだけ_当てはまる設定が無い旨を出す() => TestApp.Run(async app =>
    {
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);
        await UiThread.Until(() => !settings.IsLoading, "設定を読み終わる");

        Assert.False(settings.ShowsNoSearchMatch);
        settings.SearchText = "あああ";
        settings.SearchMatchCount = 0;
        Assert.True(settings.ShowsNoSearchMatch);
        settings.SearchMatchCount = 2;
        Assert.False(settings.ShowsNoSearchMatch);
        settings.SearchText = " ";
        settings.SearchMatchCount = null;
        Assert.False(settings.ShowsNoSearchMatch);
    });
}

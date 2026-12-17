using System.ComponentModel;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using Chmonos.App.Controls;
using Chmonos.App.Tests.Support;

namespace Chmonos.App.Tests;

/// <summary>検索の条件の AND／OR のつながったボタン1組（チェック1つ、ラジオボタン2つだった所を置き換えた部品）。</summary>
public class MatchModeChoiceTests
{
    [Fact]
    public Task 押した方が条件のANDとORに書き戻り_条件の値が変われば選び直す() => UiThread.Run(() =>
    {
        var source = new Source();
        var choice = new MatchModeChoice { DataContext = source, AnyText = "いずれか", AllText = "すべて", IdKey = "SearchModule.avatar", NamePrefix = "対応アバター：" };
        choice.SetBinding(MatchModeChoice.MatchAllProperty, new Binding(nameof(Source.MatchAll)));
        var pair = (StackPanel)choice.Children[1];
        var any = (RadioButton)pair.Children[0];
        var all = (RadioButton)pair.Children[1];
        var lead = (TextBlock)choice.Children[0];
        Assert.Equal(System.Windows.Visibility.Collapsed, lead.Visibility);

        Assert.True(any.IsChecked);
        Assert.False(all.IsChecked);

        all.IsChecked = true;
        Assert.True(source.MatchAll);
        Assert.False(any.IsChecked);

        source.MatchAll = false;
        Assert.True(any.IsChecked);
        Assert.False(all.IsChecked);

        // 同じ画面に同じ文が並ぶので、読み上げの名前と ID は条件ごとに言い分ける
        Assert.Equal("対応アバター：すべて", AutomationProperties.GetName(all));
        Assert.Equal("SearchModule.avatar.MatchAny", AutomationProperties.GetAutomationId(any));
        Assert.Equal("SearchModule.avatar.MatchAll", AutomationProperties.GetAutomationId(all));

        // 何どうしを結ぶかの見出しは、ボタンの上に出して読み上げの名前にも入れる
        choice.Lead = "大分類どうし";
        Assert.Equal(System.Windows.Visibility.Visible, lead.Visibility);
        Assert.Equal("対応アバター：大分類どうし：すべて", AutomationProperties.GetName(all));
    });

    [Fact]
    public Task 字を渡さなければ_いずれかとすべての短い字になる() => UiThread.Run(() =>
    {
        var choice = new MatchModeChoice();
        var pair = (StackPanel)choice.Children[1];
        Assert.Equal("いずれか（OR）", ((RadioButton)pair.Children[0]).Content);
        Assert.Equal("すべて（AND）", ((RadioButton)pair.Children[1]).Content);
    });

    private sealed class Source : INotifyPropertyChanged
    {
        private bool _matchAll;

        public event PropertyChangedEventHandler? PropertyChanged;

        public bool MatchAll
        {
            get => _matchAll;
            set
            {
                _matchAll = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MatchAll)));
            }
        }
    }
}

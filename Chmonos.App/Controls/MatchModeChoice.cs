using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Chmonos.App.Controls;

/// <summary>
/// 検索の条件の AND／OR。2 つのラジオボタンで、どちらを選んでも何が出るかを文で言い切る
/// （チェック 1 つだと、外した時の意味が画面に書けない。docs/spec/ui-input.md「部品の選び方」）。
///
/// 2 つのボタンはこの枠だけを親に持つので、GroupName を付けなくても組になる（同じ名前を付けると、ほかの条件の枠と 1 組になる）。
/// 押せるか・薄さ・吹き出しは置く側のスタイル（SearchView の MatchModeRadios）が枠ごとに決める。
/// </summary>
public sealed class MatchModeChoice : WrapPanel
{
    public static readonly DependencyProperty MatchAllProperty = DependencyProperty.Register(
        nameof(MatchAll), typeof(bool), typeof(MatchModeChoice),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((MatchModeChoice)d).ShowChoice()));

    public static readonly DependencyProperty AnyTextProperty = DependencyProperty.Register(
        nameof(AnyText), typeof(string), typeof(MatchModeChoice), new FrameworkPropertyMetadata(string.Empty, (d, _) => ((MatchModeChoice)d).ShowTexts()));

    public static readonly DependencyProperty AllTextProperty = DependencyProperty.Register(
        nameof(AllText), typeof(string), typeof(MatchModeChoice), new FrameworkPropertyMetadata(string.Empty, (d, _) => ((MatchModeChoice)d).ShowTexts()));

    /// <summary>UI Automation の ID の頭（「SearchModule.〇〇」）。2 つのボタンは頭に「.MatchAny」「.MatchAll」を付けた ID になる。</summary>
    public static readonly DependencyProperty IdKeyProperty = DependencyProperty.Register(
        nameof(IdKey), typeof(string), typeof(MatchModeChoice), new FrameworkPropertyMetadata(null, (d, _) => ((MatchModeChoice)d).ShowIds()));

    /// <summary>読み上げの名前の頭（「〇〇の」）。同じ画面に同じ文のボタンが並ぶので、どの条件の物かを言い分ける。</summary>
    public static readonly DependencyProperty NamePrefixProperty = DependencyProperty.Register(
        nameof(NamePrefix), typeof(string), typeof(MatchModeChoice), new FrameworkPropertyMetadata(string.Empty, (d, _) => ((MatchModeChoice)d).ShowTexts()));

    /// <summary>読み上げの名前の後ろ（同じ条件の 2 つ目からの「（2つ目）」）。</summary>
    public static readonly DependencyProperty NameSuffixProperty = DependencyProperty.Register(
        nameof(NameSuffix), typeof(string), typeof(MatchModeChoice), new FrameworkPropertyMetadata(string.Empty, (d, _) => ((MatchModeChoice)d).ShowTexts()));

    private readonly RadioButton _any;
    private readonly RadioButton _all;
    private readonly TextBlock _anyText = NewText();
    private readonly TextBlock _allText = NewText();

    public MatchModeChoice()
    {
        _any = new RadioButton { Content = _anyText, Margin = new Thickness(0, 0, 14, 0), IsChecked = true };
        _all = new RadioButton { Content = _allText };
        _any.Checked += (_, _) => SetCurrentValue(MatchAllProperty, false);
        _all.Checked += (_, _) => SetCurrentValue(MatchAllProperty, true);
        Children.Add(_any);
        Children.Add(_all);
    }

    public bool MatchAll
    {
        get => (bool)GetValue(MatchAllProperty);
        set => SetValue(MatchAllProperty, value);
    }

    public string AnyText
    {
        get => (string)GetValue(AnyTextProperty);
        set => SetValue(AnyTextProperty, value);
    }

    public string AllText
    {
        get => (string)GetValue(AllTextProperty);
        set => SetValue(AllTextProperty, value);
    }

    public string? IdKey
    {
        get => (string?)GetValue(IdKeyProperty);
        set => SetValue(IdKeyProperty, value);
    }

    public string NamePrefix
    {
        get => (string)GetValue(NamePrefixProperty);
        set => SetValue(NamePrefixProperty, value);
    }

    public string NameSuffix
    {
        get => (string)GetValue(NameSuffixProperty);
        set => SetValue(NameSuffixProperty, value);
    }

    private static TextBlock NewText()
    {
        var text = new TextBlock { FontSize = 12 };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        return text;
    }

    private void ShowChoice()
    {
        _all.IsChecked = MatchAll;
        _any.IsChecked = !MatchAll;
    }

    private void ShowTexts()
    {
        _anyText.Text = AnyText;
        _allText.Text = AllText;
        AutomationProperties.SetName(_any, NamePrefix + AnyText + NameSuffix);
        AutomationProperties.SetName(_all, NamePrefix + AllText + NameSuffix);
    }

    private void ShowIds()
    {
        AutomationProperties.SetAutomationId(_any, IdKey is null ? string.Empty : IdKey + ".MatchAny");
        AutomationProperties.SetAutomationId(_all, IdKey is null ? string.Empty : IdKey + ".MatchAll");
    }
}

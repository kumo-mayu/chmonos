using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Controls;

/// <summary>
/// 検索の条件の AND／OR。「いずれか（OR）｜すべて（AND）」のつながったボタン 1 組で、両方の選択肢をいつも見せる
/// （チェック 1 つだと外した時の意味が画面に書けず、ラジオボタン 2 つだと 1 つの選択が 2 つに見える。ユーザ判断 2026-12-17。
/// docs/spec/ui-input.md「部品の選び方」）。何どうしを結ぶかを言い分ける所は、上に見出し（Lead）を置く。
///
/// 2 つのボタンは中の枠だけを親に持つので、GroupName を付けなくても組になる（同じ名前を付けると、ほかの条件の枠と 1 組になる）。
/// 押せるか・薄さ・吹き出しは置く側のスタイル（SearchView の MatchModeRadios）が枠ごとに決める。
/// 型（SegmentFirst／SegmentLast）は ManageResources.xaml にあり、置く画面がそれを取り込んでいる事を前提にする。
/// </summary>
public sealed class MatchModeChoice : StackPanel
{
    public static readonly DependencyProperty MatchAllProperty = DependencyProperty.Register(
        nameof(MatchAll), typeof(bool), typeof(MatchModeChoice),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((MatchModeChoice)d).ShowChoice()));

    public static readonly DependencyProperty AnyTextProperty = DependencyProperty.Register(
        nameof(AnyText), typeof(string), typeof(MatchModeChoice), new FrameworkPropertyMetadata(MatchModeText.Any, (d, _) => ((MatchModeChoice)d).ShowTexts()));

    public static readonly DependencyProperty AllTextProperty = DependencyProperty.Register(
        nameof(AllText), typeof(string), typeof(MatchModeChoice), new FrameworkPropertyMetadata(MatchModeText.All, (d, _) => ((MatchModeChoice)d).ShowTexts()));

    /// <summary>ボタンの上の見出し（「大分類どうし」など）。空なら出さない。</summary>
    public static readonly DependencyProperty LeadProperty = DependencyProperty.Register(
        nameof(Lead), typeof(string), typeof(MatchModeChoice), new FrameworkPropertyMetadata(string.Empty, (d, _) => ((MatchModeChoice)d).ShowTexts()));

    /// <summary>UI Automation の ID の頭（「SearchModule.〇〇」）。2 つのボタンは頭に「.MatchAny」「.MatchAll」を付けた ID になる。</summary>
    public static readonly DependencyProperty IdKeyProperty = DependencyProperty.Register(
        nameof(IdKey), typeof(string), typeof(MatchModeChoice), new FrameworkPropertyMetadata(null, (d, _) => ((MatchModeChoice)d).ShowIds()));

    /// <summary>読み上げの名前の頭（「〇〇の」）。同じ画面に同じ字のボタンが並ぶので、どの条件の物かを言い分ける。</summary>
    public static readonly DependencyProperty NamePrefixProperty = DependencyProperty.Register(
        nameof(NamePrefix), typeof(string), typeof(MatchModeChoice), new FrameworkPropertyMetadata(string.Empty, (d, _) => ((MatchModeChoice)d).ShowTexts()));

    /// <summary>読み上げの名前の後ろ（同じ条件の 2 つ目からの「（2つ目）」）。</summary>
    public static readonly DependencyProperty NameSuffixProperty = DependencyProperty.Register(
        nameof(NameSuffix), typeof(string), typeof(MatchModeChoice), new FrameworkPropertyMetadata(string.Empty, (d, _) => ((MatchModeChoice)d).ShowTexts()));

    private readonly TextBlock _lead = new() { FontSize = 11.5, Margin = new Thickness(0, 0, 0, 3), Visibility = Visibility.Collapsed };
    private readonly RadioButton _any;
    private readonly RadioButton _all;

    public MatchModeChoice()
    {
        _lead.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
        _any = new RadioButton { Content = MatchModeText.Any, IsChecked = true };
        _all = new RadioButton { Content = MatchModeText.All };
        _any.SetResourceReference(StyleProperty, "SegmentFirst");
        _all.SetResourceReference(StyleProperty, "SegmentLast");
        _any.Checked += (_, _) => SetCurrentValue(MatchAllProperty, false);
        _all.Checked += (_, _) => SetCurrentValue(MatchAllProperty, true);
        var pair = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        pair.Children.Add(_any);
        pair.Children.Add(_all);
        Children.Add(_lead);
        Children.Add(pair);
        ShowTexts();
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

    public string Lead
    {
        get => (string)GetValue(LeadProperty);
        set => SetValue(LeadProperty, value);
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

    private void ShowChoice()
    {
        _all.IsChecked = MatchAll;
        _any.IsChecked = !MatchAll;
    }

    private void ShowTexts()
    {
        _any.Content = AnyText;
        _all.Content = AllText;
        _lead.Text = Lead;
        _lead.Visibility = string.IsNullOrEmpty(Lead) ? Visibility.Collapsed : Visibility.Visible;
        var head = NamePrefix + (string.IsNullOrEmpty(Lead) ? string.Empty : Lead + "：");
        AutomationProperties.SetName(_any, head + AnyText + NameSuffix);
        AutomationProperties.SetName(_all, head + AllText + NameSuffix);
    }

    private void ShowIds()
    {
        AutomationProperties.SetAutomationId(_any, IdKey is null ? string.Empty : IdKey + ".MatchAny");
        AutomationProperties.SetAutomationId(_all, IdKey is null ? string.Empty : IdKey + ".MatchAll");
    }
}

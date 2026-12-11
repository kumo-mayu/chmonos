using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using Chmonos.Core.Search;
using Chmonos.Core.Services;

namespace Chmonos.App.Views;

/// <summary>設定の節の中の並びの要素の役割（探す欄が「項目」の区切りを知るため）。</summary>
internal enum SettingsSearchRole
{
    /// <summary>1項目の本体（ラベルと操作・チェック・ボタンの行など）。</summary>
    Row,

    /// <summary>直前の項目の説明（Caption・FieldNotice）。前の項目と1つに数える。</summary>
    Note,

    /// <summary>節の中の小見出し（共通・画面の名前・ショートカット）。続く項目のまとまりの先頭。</summary>
    Heading,

    /// <summary>区切りの線。探している間は出さない。</summary>
    Divider,
}

/// <summary>
/// 設定の画面の探す欄（ユーザ判断 2026-12-01・点検 U1）。打つと、当たった項目だけを出し、空に戻すと元に戻す。
/// 節（カテゴリの枠）ごとの当たった数を <see cref="Hits"/> に残す。どのカテゴリを右に出すかは画面が決める（ユーザ判断 2026-12-11：左にカテゴリ、右に1つ）。
/// 当たりの無い節は隠す（今のカテゴリに当たりが無いまま、空の枠が出ないように）。
/// <para>
/// 項目ごとに印を付けず、画面にある字から当てる（設定の項目は100を超え、足すたびに印を付け忘れると探せなくなるため）。
/// 当て先は、項目の見出し・ラベル・説明・吹き出し・読み上げの名前の、画面に書いてある静的な字。入力欄の中身・一覧の行は含めない（利用者のデータで当たると、設定を探しているのに別の物が出る）。
/// </para>
/// <para>
/// 見えなくする・開くのは <c>SetCurrentValue</c> で行い、XAML の値・結び付けは書き換えない（保存してある節の開閉はそのまま。
/// 探している間の開け閉めは <c>SettingsViewModel</c> が覚えない）。戻すときは <c>InvalidateProperty</c> で元の値を引く。
/// </para>
/// </summary>
internal sealed class SettingsSearchFilter
{
    private readonly Panel _sections;
    private readonly Func<FrameworkElement, SettingsSearchRole> _classify;
    private readonly List<(DependencyObject Target, DependencyProperty Property)> _touched = [];
    private readonly List<(Expander Expander, BindingBase? Binding)> _detached = [];

    /// <param name="sections">
    /// 節の枠が縦に並ぶ入れ物。枠は Border で、中は並びの入れ物（見出しは枠の読み上げの名前）か、三角（Expander。見出しは三角の見出し・当たったら開く）。
    /// 見えていない枠（今出していないカテゴリ）も当てる。
    /// </param>
    /// <param name="classify">要素の役割。画面は文字の型（Style）で見分ける。</param>
    public SettingsSearchFilter(Panel sections, Func<FrameworkElement, SettingsSearchRole> classify)
    {
        _sections = sections;
        _classify = classify;
    }

    /// <summary>
    /// 探す語を当てる。空（空白だけを含む）なら元に戻して null。
    /// 語があるときは当たった項目の数（節の見出しに当たった節は、中の項目を全部出して1と数える）。
    /// </summary>
    public int? Apply(string? query)
    {
        Restore();
        Hits.Clear();
        var terms = Terms(query);
        if (terms.Count == 0)
        {
            return null;
        }

        var hits = 0;
        foreach (var card in _sections.Children.OfType<Border>())
        {
            var (header, content, expander) = card.Child switch
            {
                Expander { Content: Panel panel } folded => (folded.Header, panel, folded),
                Panel panel => ((object?)System.Windows.Automation.AutomationProperties.GetName(card), panel, (Expander?)null),
                _ => (null, null, null),
            };
            if (content is null)
            {
                continue;
            }

            var found = ApplyToSection(header, content, terms);
            Hits[card] = found;
            if (found == 0)
            {
                Hide(card);
                continue;
            }

            hits += found;
            if (expander is not null)
            {
                Set(expander, Expander.IsExpandedProperty, true);
            }
        }

        return hits;
    }

    /// <summary>最後に当てた語での、節の枠ごとの当たった数（探していなければ空）。</summary>
    public Dictionary<Border, int> Hits { get; } = [];

    /// <summary>探す前の見た目に戻す。節の開閉は、保存してある値（結び付け）から引き直す。</summary>
    public void Restore()
    {
        foreach (var (target, property) in _touched)
        {
            target.InvalidateProperty(property);
        }

        _touched.Clear();

        // 入れ子の三角は結び付けを外して開けたので、元の結び付けを付け直す（付け直すと保存してある値を引く）
        foreach (var (expander, binding) in _detached)
        {
            if (binding is null)
            {
                expander.IsExpanded = false; // 結び付けが無い物は、開けた時点で畳んでいた
            }
            else
            {
                BindingOperations.SetBinding(expander, Expander.IsExpandedProperty, binding);
            }
        }

        _detached.Clear();
    }

    /// <summary>
    /// 当たった項目の中の畳んだ入れ子の三角を、中の字に当たったものだけ開ける。
    /// 結び付け（保存先は VM や静的な値とまちまち）を一時的に外して開けるので、探している間の開閉は保存されない（節と同じ扱い）。
    /// </summary>
    private void OpenNested(DependencyObject node, IReadOnlyList<string> terms)
    {
        if (node is ItemsControl or TextBox or RichTextBox)
        {
            return;
        }

        if (node is Expander { IsExpanded: false } expander && Matches(terms, TextOf(expander.Content)))
        {
            _detached.Add((expander, BindingOperations.GetBindingBase(expander, Expander.IsExpandedProperty)));
            BindingOperations.ClearBinding(expander, Expander.IsExpandedProperty);
            expander.IsExpanded = true;
        }

        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
        {
            OpenNested(child, terms);
        }
    }

    /// <summary>
    /// 節の中の小さな節の印（三角の Tag に付ける）。中を項目ごとに当て、当たった項目と小見出しだけを出し、当たれば三角を開ける。
    /// 付けない三角は1項目として扱う（中の字に当たれば中を全部出す）。API の「開発者向け」のように、小見出しと項目をいくつも畳んだ物に付ける
    /// </summary>
    public const string SearchInsideTag = "settings-search-inside";

    private int ApplyToSection(object? header, Panel content, IReadOnlyList<string> terms, bool showAll = false)
    {
        var units = BuildUnits(content);
        var headerHit = showAll || Matches(terms, TextOf(header));
        var found = 0;

        // 節（カテゴリ）の名前に当たったら、中を全部出す（「API」で API のカテゴリごと見たいとき）
        foreach (var group in Groups(units))
        {
            var headingHit = group.Heading is { } heading && Matches(terms, heading.Text);
            var anyRow = false;
            foreach (var unit in group.Rows)
            {
                if (unit.Elements[0] is Expander { Tag: SearchInsideTag, Content: Panel inner } inside)
                {
                    var insideFound = ApplyToSection(inside.Header, inner, terms, headerHit || headingHit);
                    if (insideFound > 0)
                    {
                        found += insideFound;
                        anyRow = true;
                        _detached.Add((inside, BindingOperations.GetBindingBase(inside, Expander.IsExpandedProperty)));
                        BindingOperations.ClearBinding(inside, Expander.IsExpandedProperty);
                        inside.IsExpanded = true;
                    }
                    else
                    {
                        HideAll(unit.Elements);
                    }

                    continue;
                }

                var hit = headerHit || headingHit || Matches(terms, unit.Text);
                if (hit)
                {
                    found++;
                    anyRow = true;
                    foreach (var element in unit.Elements)
                    {
                        OpenNested(element, terms);
                    }
                }
                else
                {
                    HideAll(unit.Elements);
                }
            }

            if (group.Heading is { } head && !(anyRow || headingHit))
            {
                HideAll(head.Elements);
            }
        }

        // 区切りの線は、残った物のあいだで意味が変わるので探している間は出さない
        foreach (var unit in units.Where(unit => unit.Role == SettingsSearchRole.Divider))
        {
            HideAll(unit.Elements);
        }

        if (found == 0 && headerHit)
        {
            found = 1;
        }

        return found;
    }

    private List<Unit> BuildUnits(Panel content)
    {
        var units = new List<Unit>();
        foreach (FrameworkElement child in content.Children.OfType<FrameworkElement>())
        {
            // 元から出ていない物（条件で隠れている説明など）は、当ても見せもしない
            if (child.Visibility != Visibility.Visible)
            {
                continue;
            }

            var role = _classify(child);
            if (role == SettingsSearchRole.Note && units.Count > 0 && units[^1].Role == SettingsSearchRole.Row)
            {
                units[^1].Add(child);
                continue;
            }

            units.Add(new Unit(role == SettingsSearchRole.Note ? SettingsSearchRole.Row : role, child));
        }

        return units;
    }

    private static IEnumerable<(Unit? Heading, List<Unit> Rows)> Groups(List<Unit> units)
    {
        Unit? heading = null;
        var rows = new List<Unit>();
        foreach (var unit in units)
        {
            if (unit.Role == SettingsSearchRole.Heading)
            {
                if (heading is not null || rows.Count > 0)
                {
                    yield return (heading, rows);
                }

                heading = unit;
                rows = [];
            }
            else if (unit.Elements[0] is Expander { Tag: SearchInsideTag })
            {
                if (heading is not null || rows.Count > 0)
                {
                    yield return (heading, rows);
                }

                yield return (null, [unit]);
                heading = null;
                rows = [];
            }
            else if (unit.Role == SettingsSearchRole.Row)
            {
                rows.Add(unit);
            }
        }

        if (heading is not null || rows.Count > 0)
        {
            yield return (heading, rows);
        }
    }

    private void HideAll(IEnumerable<FrameworkElement> elements)
    {
        foreach (var element in elements)
        {
            Hide(element);
        }
    }

    private void Hide(UIElement element) => Set(element, UIElement.VisibilityProperty, Visibility.Collapsed);

    private void Set(DependencyObject target, DependencyProperty property, object value)
    {
        target.SetCurrentValue(property, value);
        _touched.Add((target, property));
    }

    /// <summary>
    /// 探す語を1つずつに分ける。空白（全角も）で区切り、全部を含む物が当たり（取り込み元の除外の探す欄と同じ）。
    /// 字は NFKC・大文字小文字・かなの種類を畳んでから比べる（検索の既定と同じ：全角半角・大小は区別せず、カタカナはひらがなに寄せる。<c>docs/spec/search.md</c>）。
    /// </summary>
    internal static IReadOnlyList<string> Terms(string? query)
        => Fold(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    internal static bool Matches(IReadOnlyList<string> terms, string text)
    {
        var folded = Fold(text);
        return terms.All(term => folded.Contains(term, StringComparison.Ordinal));
    }

    private static string Fold(string? text) => Kana.ToHiragana(Nfkc.Fold(text).ToLowerInvariant());

    /// <summary>要素の下の、画面に書いてある静的な字をつなぐ。出ていない要素と、一覧・入力欄の中身は読まない。</summary>
    internal static string TextOf(object? source)
    {
        var parts = new List<string>();
        Collect(source, parts);
        return string.Join(' ', parts);
    }

    private static void Collect(object? source, List<string> parts)
    {
        switch (source)
        {
            case string text:
                parts.Add(text);
                return;
            case UIElement { Visibility: not Visibility.Visible }:
                return;
            case Run run:
                parts.Add(run.Text);
                return;
            case DependencyObject:
                break;
            default:
                return;
        }

        var node = (DependencyObject)source;
        if (node is FrameworkElement element)
        {
            if (element.ToolTip is string tip)
            {
                parts.Add(tip);
            }

            if (System.Windows.Automation.AutomationProperties.GetName(element) is { Length: > 0 } name)
            {
                parts.Add(name);
            }
        }

        switch (node)
        {
            case TextBlock block:
                parts.Add(block.Text);
                // 字は Inlines の Run にも入るが、Text が同じ字を返すのでここで足りる
                return;
            case ItemsControl or TextBox or RichTextBox:
                // 一覧の行・入力欄の中身は利用者のデータ（ショートカットの割り当て・パス・商品名）
                return;
            case HeaderedContentControl headered:
                Collect(headered.Header, parts);
                Collect(headered.Content, parts);
                return;
            case ContentControl { Content: { } content }:
                Collect(content, parts);
                return;
        }

        foreach (var child in LogicalTreeHelper.GetChildren(node))
        {
            Collect(child, parts);
        }
    }

    /// <summary>1項目：本体と、続く説明。</summary>
    private sealed class Unit
    {
        public Unit(SettingsSearchRole role, FrameworkElement first)
        {
            Role = role;
            Elements.Add(first);
        }

        public SettingsSearchRole Role { get; }

        public List<FrameworkElement> Elements { get; } = [];

        public string Text => string.Join(' ', Elements.Select(element => TextOf(element)));

        public void Add(FrameworkElement element) => Elements.Add(element);
    }
}

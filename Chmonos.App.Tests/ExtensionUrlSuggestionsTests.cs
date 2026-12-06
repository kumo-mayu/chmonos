using System.Collections.Immutable;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Chmonos.App.Controls;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Storage;
using Xunit.Abstractions;

namespace Chmonos.App.Tests;

/// <summary>
/// 編集画面の URL の欄の候補（docs/spec/local-api-extensions-api.md「URL の型」の候補。ユーザ判断 2026-12-05 案1）：
/// よく使う始まりを件数の順、その後に URL 全体を最近の順・同じ字は1回・頭を選ぶと欄に残る・Enter で打った字が置き換わらない。URL は作り物
/// </summary>
public sealed class ExtensionUrlSuggestionsTests(ITestOutputHelper output)
{
    private static ExtensionUrlSuggestions Build(params (string ItemId, string Url, long Ticks)[] uses)
        => ExtensionUrlSuggestions.Build(
            uses.ToImmutableDictionary(use => use.ItemId, use => new ExtensionUrlUse(use.Url, use.Ticks), StringComparer.Ordinal));

    private static List<(string Entry, int Group, string Note)> Shown(ExtensionUrlSuggestions suggestions, string text)
        => SuggestBox.Arrange(
                suggestions.Entries, text, 0, suggestions.Info, suggestions.Match, keepsOrder: true,
                maxRowsPerGroup: [ExtensionUrlSuggestions.ShownHeads, ExtensionUrlSuggestions.ShownUrls])
            .Select(row => (row.Entry, row.Group, row.Hit?.Label ?? string.Empty))
            .ToList();

    [Fact]
    public void 頭はドメインとパスの区切りまで()
    {
        Assert.Equal(
            ["https://example.com/", "https://example.com/ja/", "https://example.com/ja/items/"],
            ExtensionUrlSuggestions.HeadsOf("https://example.com/ja/items/1?x=a/b#c/d"));
        Assert.Equal(["file:///D:/", "file:///D:/作り物/"], ExtensionUrlSuggestions.HeadsOf("file:///D:/作り物/a.txt"));
        Assert.Empty(ExtensionUrlSuggestions.HeadsOf("https://example.com/"));
        Assert.Empty(ExtensionUrlSuggestions.HeadsOf("作り物"));
    }

    [Fact]
    public void 区切りの多い長いURLでも_頭は浅い所の決まった数だけ作る()
    {
        // 値の上限 16KB に収まる、/ を数千含む URL（Codex の点検 2026-12-06 の2件目。全部の段を頭にすると長さの二乗の字を作る）
        var url = "https://example.com/" + string.Concat(Enumerable.Repeat("a/", 4000)) + "x";
        var heads = ExtensionUrlSuggestions.HeadsOf(url).ToList();
        Assert.Equal(ExtensionUrlSuggestions.MaxHeadsPerUrl, heads.Count);
        Assert.All(heads, head => Assert.True(head.Length <= ExtensionUrlSuggestions.MaxHeadLength));

        // 区切りが遠い長い URL は、上限より先の頭を作らない
        var far = "https://example.com/" + new string('b', 600) + "/c/d";
        Assert.Equal(["https://example.com/"], ExtensionUrlSuggestions.HeadsOf(far));
    }

    [Fact]
    public void 始まりは件数の多い順_URLは最近の順_同じ字は1回()
    {
        var suggestions = Build(
            ("1", "https://shop.example.com/ja/items/1", 10),
            ("2", "https://shop.example.com/ja/items/2", 30),
            ("3", "https://shop.example.com/ja/items/3", 20),
            ("4", "https://other.example.net/a", 40),
            ("5", "https://other.example.net/b", 5),
            ("6", "https://shop.example.com/ja/items/2", 50),
            ("7", "https://once.example.org/x/y", 1));

        Assert.Equal(
            [
                ("https://shop.example.com/", 0, "4件"),
                ("https://shop.example.com/ja/", 0, "4件"),
                ("https://shop.example.com/ja/items/", 0, "4件"),
                ("https://other.example.net/", 0, "2件"),
                ("https://shop.example.com/ja/items/2", 1, ""),
                ("https://other.example.net/a", 1, ""),
                ("https://shop.example.com/ja/items/3", 1, ""),
                ("https://shop.example.com/ja/items/1", 1, ""),
                ("https://other.example.net/b", 1, ""),
                ("https://once.example.org/x/y", 1, ""),
            ],
            Shown(suggestions, string.Empty));
    }

    [Fact]
    public void 打った字で始まる始まりと_打った字を含むURLだけ()
    {
        var suggestions = Build(
            ("1", "https://shop.example.com/ja/items/1", 10),
            ("2", "https://shop.example.com/ja/items/2", 30),
            ("3", "https://other.example.net/ja/items/9", 20));

        Assert.Equal(
            [
                ("https://shop.example.com/ja/", 0, "2件"),
                ("https://shop.example.com/ja/items/", 0, "2件"),
                ("https://shop.example.com/ja/items/2", 1, ""),
                ("https://shop.example.com/ja/items/1", 1, ""),
            ],
            Shown(suggestions, "https://shop.example.com/"));

        // 途中の字は URL 全体にだけ当たる（始まりは頭から合う物だけ）
        Assert.Equal(["https://other.example.net/ja/items/9"], Shown(suggestions, "items/9").Select(row => row.Entry));
    }

    [Fact]
    public void 開いている商品の値は数えない()
    {
        var uses = new Dictionary<string, ExtensionUrlUse>(StringComparer.Ordinal)
        {
            ["1"] = new("https://shop.example.com/a/1", 1),
            ["2"] = new("https://shop.example.com/a/2", 2),
        };

        var suggestions = ExtensionUrlSuggestions.Build(uses, exceptItemId: "2");

        Assert.Equal(["https://shop.example.com/a/1"], suggestions.Entries);
    }

    [Fact]
    public void 順を保つ指定の無い欄は今まで通り並べ直す()
    {
        var rows = SuggestBox.Arrange(["いぬ", "ねこいぬ", "あいぬ"], "いぬ", 0);

        Assert.Equal(["いぬ", "あいぬ", "ねこいぬ"], rows.Select(row => row.Entry));
    }

    [Fact]
    public void 一万件でも候補を作るのは軽い()
    {
        // 作り物：200 のショップ × 50 商品の URL（頭がそろう形）。時間は報告用に出す。上限は遅い PC と並んで走る試験の分の余裕
        var uses = Enumerable.Range(0, 10_000).ToImmutableDictionary(
            i => (1_000_000 + i).ToString(),
            i => new ExtensionUrlUse($"https://shop{i % 200}.example.com/ja/items/{1_000_000 + i}", i),
            StringComparer.Ordinal);

        var watch = Stopwatch.StartNew();
        var suggestions = ExtensionUrlSuggestions.Build(uses);
        var built = watch.Elapsed;
        watch.Restart();
        var shown = Shown(suggestions, "https://shop1");
        var filtered = watch.Elapsed;

        output.WriteLine($"1万件：作る {built.TotalMilliseconds:F1} ms・候補 {suggestions.Entries.Count:N0} 件・打った字で当てる {filtered.TotalMilliseconds:F1} ms");
        Assert.NotEmpty(shown);
        Assert.True(built < TimeSpan.FromSeconds(2), $"作るのに {built.TotalMilliseconds:F0} ms");
    }

    private static (Window Window, SuggestBox Box, Popup Drop, ListBox Candidates, TextBox Input) Open(ExtensionUrlSuggestions suggestions)
    {
        var box = new SuggestBox
        {
            Source = suggestions.Entries, Matcher = suggestions.Match, InfoSelector = suggestions.Info, KeepsOrder = true,
            SelectsFirst = false, KeepsCommittedText = true, AllowNew = false, Width = 280,
        };
        var window = new Window
        {
            Content = box, Width = 400, Height = 300, ShowActivated = true,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -3000, Top = 0,
        };
        window.Show();
        window.Activate();
        return (window, box, (Popup)box.FindName("DropDown"), (ListBox)box.FindName("Candidates"), (TextBox)box.FindName("Input"));
    }

    private static void Press(TextBox input, Key key)
        => input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(input)!, 0, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });

    [Fact]
    public Task Enterで打った字が候補に置き換わらず_頭を選ぶと欄に残る() => UiThread.Run(async () =>
    {
        var suggestions = Build(("1", "https://shop.example.com/ja/items/1", 1), ("2", "https://shop.example.com/ja/items/2", 2));
        var (window, box, drop, candidates, input) = Open(suggestions);
        try
        {
            box.FocusInput();
            input.Text = "https://shop";
            await UiThread.Settle();
            Assert.True(drop.IsOpen, "打つと候補が出る");
            Assert.Equal(-1, candidates.SelectedIndex);

            Press(input, Key.Enter);
            await UiThread.Settle();
            Assert.Equal("https://shop", box.Text);

            input.Text = "https://shop.";
            await UiThread.Settle();
            Press(input, Key.Down);
            Assert.Equal(0, candidates.SelectedIndex);
            Press(input, Key.Enter);
            await UiThread.Settle();

            Assert.Equal("https://shop.example.com/", box.Text);
            Assert.Equal(box.Text.Length, input.CaretIndex);
        }
        finally
        {
            window.Close();
        }
    });
}

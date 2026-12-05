using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Chmonos.App.Controls;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>
/// 検索の条件「プラグインの情報」の URL の「を含む」の欄の候補（ユーザ判断 2026-12-05 案A：編集画面の URL の欄と同じ並びの候補を、欄ごとに出す）。
/// 検索できるだけの URL の欄でも候補が出る・並び・値を書くと新しくなる・文字の欄には付かない・Enter で打った字が候補に置き換わらない。
/// 名前空間・欄・商品 ID・URL はどれも作り物
/// </summary>
public class SearchExtensionUrlContainsTests
{
    private const string Ns = "fitting";

    private static readonly ExtensionField[] Fields =
    [
        // 写しの「結果のページ」と同じく、search だけの URL の欄（人は直せない）
        new() { Key = "page", Label = "結果のページ", Type = ExtensionFieldTypes.Url, Search = true },
        new() { Key = "memo", Label = "メモ", Type = ExtensionFieldTypes.Text, Search = true },
    ];

    private static async Task SeedAsync(TestApp app)
    {
        for (var index = 1; index <= 4; index++)
        {
            await app.AddItemAsync(Make.Item($"300000{index}", $"作り物の衣装{index}"));
        }

        var repo = app.Services.Store.Extensions;
        await repo.ChangeSchemaAsync(Ns, _ => new ExtensionSchemaFile { Label = "作り物の道具", Software = "作り物のソフト", Fields = Fields });
        await WriteAsync(repo, "3000001", """{"page": "https://shop.example.com/ja/items/1", "memo": "a"}""");
        await WriteAsync(repo, "3000002", """{"page": "https://shop.example.com/ja/items/2", "memo": "b"}""");
        await WriteAsync(repo, "3000003", """{"page": "https://other.example.net/report"}""");
    }

    private static Task WriteAsync(ExtensionRepository repo, string itemId, string json)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
        return repo.ChangeValuesAsync(Ns, ExtensionTarget.Item(itemId)!, (_, _) => new ExtensionValueFile { Values = values });
    }

    private static async Task<SearchViewModel> StartLoadedAsync(TestApp app)
    {
        await SeedAsync(app);
        var search = (await app.StartAsync()).Search;
        await app.Services.Store.Extensions.LoadSearchIndexAsync();
        await UiThread.Until(() => SearchModules.Lines(search, SearchModuleCatalog.OtherSoftware).Count > 0, "ほかのソフトの欄がメニューに並ぶ");
        return search;
    }

    private static ExtensionModule Add(SearchViewModel search, string label)
    {
        var before = search.Modules.ToList();
        SearchModules.Lines(search, SearchModuleCatalog.OtherSoftware).Single(entry => entry.Label == label).Entry.AddCommand.Execute(null);
        return (ExtensionModule)search.Modules.Except(before).Single();
    }

    [Fact]
    public Task 検索できるだけのURLの欄も_欄ごとに編集画面と同じ並びの候補が出て_文字の欄には付かない() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var page = Add(search, "作り物の道具：結果のページ");
        var memo = Add(search, "作り物の道具：メモ");
        await app.SettleAsync();

        var field = page.ContainsFields.Single();
        Assert.True(field.IsUrl);

        // 並びは編集画面と同じ部品の答え（開いている商品が無いので、どの商品の値も数える）
        var expected = ExtensionUrlSuggestions.Build(app.Services.Store.Extensions.SearchIndex.Current.Field(Ns, "page")!.Urls).Entries;
        Assert.Equal(expected, field.UrlEntries);
        Assert.Equal("https://shop.example.com/", field.UrlEntries[0]);
        Assert.Contains("https://shop.example.com/ja/items/", field.UrlEntries);
        Assert.Contains("https://other.example.net/report", field.UrlEntries);
        Assert.Equal(0, field.UrlInfo("https://shop.example.com/")!.Group);

        // 足した欄にも同じ候補が付く（欄ごと）
        page.AddContainsCommand.Execute(null);
        Assert.True(page.ContainsFields[1].IsUrl);
        Assert.Equal(expected, page.ContainsFields[1].UrlEntries);

        Assert.False(memo.ContainsFields.Single().IsUrl);
        Assert.Empty(memo.ContainsFields.Single().UrlEntries);

        // 候補を選んだ字が入っても、条件は「を含む」のまま
        field.Text = "https://shop.example.com/";
        await UiThread.Until(() => search.ResultSummary == "2 件", "選んだ始まりを含む商品");
        Assert.Equal("作り物の道具：結果のページ：「https://shop.example.com/」を含む", page.SummaryText);
    });

    [Fact]
    public Task 値を書くと候補が新しくなり_欄は作り直さない() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var page = Add(search, "作り物の道具：結果のページ");
        await app.SettleAsync();
        var field = page.ContainsFields.Single();
        var before = field.UrlEntries;

        // 人やソフトが書いた時の知らせ（changedBy 付き）で、検索の画面が部品を読み直す
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>("""{"page": "https://new.example.org/x"}""")!;
        await app.Services.Store.Extensions.ChangeValuesAsync(
            Ns, ExtensionTarget.Item("3000004")!, (_, _) => new ExtensionValueFile { Values = values }, changedBy: ExtensionWriters.User);
        await UiThread.Until(() => field.UrlEntries.Contains("https://new.example.org/x"), "書いた URL が候補に出る");
        Assert.Same(field, page.ContainsFields.Single());
        Assert.NotSame(before, field.UrlEntries);

        // 材料が変わらない読み直しでは作り直さない
        var now = field.UrlEntries;
        page.RefreshSource();
        Assert.Same(now, field.UrlEntries);
    });

    [Fact]
    public Task 画面ではURLの欄だけ候補付きの欄になり_Enterで打った字が候補に置き換わらない() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var page = Add(search, "作り物の道具：結果のページ");
        var memo = Add(search, "作り物の道具：メモ");
        var view = new SearchView { DataContext = search, Width = 1280, Height = 800 };
        using var source = new HwndSource(new HwndSourceParameters(nameof(SearchExtensionUrlContainsTests))
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP だけ（出さない窓。SearchTabOrderTests と同じ作り）
            ExtendedWindowStyle = 0x00000080, // WS_EX_TOOLWINDOW
            PositionX = -30000,
            PositionY = -30000,
            Width = 1,
            Height = 1,
        })
        {
            RootVisual = new Canvas { Children = { view } },
        };
        SetFocus(source.Handle);
        Settle(view);
        await app.SettleAsync();
        Settle(view);

        // 同じ ID の部品は1つだけ（型で片方だけ作る）。URL の欄は候補付き、文字の欄は今のまま
        var pageId = page.ContainsFields[0].AutomationId;
        var memoId = memo.ContainsFields[0].AutomationId;
        var box = Assert.IsType<SuggestBox>(Assert.Single(WithId(view, pageId)));
        Assert.IsType<TextBox>(Assert.Single(WithId(view, memoId)));

        // 編集画面の URL の欄と同じ指定
        Assert.True(box.KeepsOrder);
        Assert.False(box.SelectsFirst);
        Assert.True(box.KeepsCommittedText);

        // 欄は狭いので、候補の窓だけ広げる（URL の中ほどが省かれないように。ユーザ判断 2026-12-05）
        Assert.Equal(360, box.PopupMinWidth);

        // 隣に並ぶ文字の欄（TextBox の 26）と高さを揃える（ユーザ判断 2026-12-05）
        Assert.Equal(26, box.InputHeight);
        Assert.False(box.AllowNew);
        Assert.Equal([ExtensionUrlSuggestions.ShownHeads, ExtensionUrlSuggestions.ShownUrls], box.MaxRowsPerGroup);

        var input = (TextBox)box.FindName("Input");
        var drop = (Popup)box.FindName("DropDown");
        var candidates = (ListBox)box.FindName("Candidates");
        try
        {
            box.FocusInput();
            input.Text = "https://shop";
            Settle(view);
            Assert.True(drop.IsOpen, "打つと候補が出る");
            Assert.Equal(-1, candidates.SelectedIndex);

            Press(input, Key.Enter);
            Settle(view);
            Assert.Equal("https://shop", box.Text);
            await UiThread.Until(() => page.ContainsFields[0].Text == "https://shop", "打った字がそのまま条件に入る");
        }
        finally
        {
            Keyboard.ClearFocus();
            drop.IsOpen = false;
        }
    });

    private static List<FrameworkElement> WithId(DependencyObject root, string id)
        => Descendants(root).OfType<FrameworkElement>().Where(element => AutomationProperties.GetAutomationId(element) == id).ToList();

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Descendants(child))
            {
                yield return deeper;
            }
        }
    }

    private static void Press(TextBox input, Key key)
        => input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(input)!, 0, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });

    /// <summary>Loaded・束縛・後回しの配置を済ませる（画面のスレッドの列が空くまで回す）。</summary>
    private static void Settle(FrameworkElement view)
    {
        view.UpdateLayout();
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr window);
}

using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Chmonos.App.Controls;
using Chmonos.App.Tests.Support;

namespace Chmonos.App.Tests;

/// <summary>
/// Ctrl+F（割り当て FindInPage）は、画面の主の検索欄が見えていればそこへ移って字を全部選び、無ければ画面内検索
/// （U6・ユーザ判断 2026-12-01。B2 を変えた）。どの画面に主の欄があるかは XAML の印で決めるので、印の付いた画面の集まりも確かめる。
/// </summary>
public partial class ScreenSearchBoxTests
{
    [Fact]
    public Task 見えている印の欄へ移って字を全部選ぶ() => WithScreen((root, marked, other) =>
    {
        marked.Text = "衣装 -髪";
        Assert.True(ScreenSearchBox.TryFocus(root));
        Assert.True(marked.IsKeyboardFocused);
        Assert.Equal(marked.Text.Length, marked.SelectionLength);
    });

    [Fact]
    public Task Ctrl_F_欄にいない時は欄へ移り_欄にいる時は画面内検索を開く() => WithScreen((root, marked, other) =>
    {
        var opened = 0;
        other.Focus();
        ScreenSearchBox.RouteFind(root, () => opened++);
        Assert.True(marked.IsKeyboardFocused);
        Assert.Equal(0, opened);

        ScreenSearchBox.RouteFind(root, () => opened++);
        Assert.Equal(1, opened);
    });

    [Fact]
    public Task Ctrl_F_部品の中の欄にいる時も画面内検索を開く() => UiThread.Run(() =>
    {
        var inner = new TextBox();
        var wrapper = new UserControl { Content = new StackPanel { Children = { inner } } };
        ScreenSearchBox.SetIsTarget(wrapper, true);
        var screen = new StackPanel { Children = { wrapper } };
        Show(screen, () =>
        {
            var opened = 0;
            ScreenSearchBox.RouteFind(screen, () => opened++);
            Assert.True(inner.IsKeyboardFocused);
            Assert.Equal(0, opened);
            ScreenSearchBox.RouteFind(screen, () => opened++);
            Assert.Equal(1, opened);
        });
    });

    [Fact]
    public Task 印の欄が畳まれている時は_画面内検索に任せる() => WithScreen((root, marked, other) =>
    {
        // 左の一覧や絞り込み欄はユーザが畳める。勝手に開かずに、画面の中を探す方へ落とす
        marked.Visibility = Visibility.Collapsed;
        root.UpdateLayout();
        Assert.False(ScreenSearchBox.TryFocus(root));
        Assert.False(other.IsKeyboardFocused);
    });

    [Fact]
    public Task 印の欄が押せない時も_画面内検索に任せる() => WithScreen((root, marked, other) =>
    {
        marked.IsEnabled = false;
        Assert.False(ScreenSearchBox.TryFocus(root));
    });

    [Fact]
    public Task 印が欄を包む部品に付いていれば_中の欄へ移る() => UiThread.Run(() =>
    {
        // タグ・属性の管理の左の欄（SearchAddBox）は UserControl なので、印は外の部品に付く
        var inner = new TextBox { Text = "かわいい" };
        var wrapper = new UserControl { Content = new StackPanel { Children = { new Button(), inner } } };
        ScreenSearchBox.SetIsTarget(wrapper, true);
        var screen = new StackPanel { Children = { wrapper } };
        Show(screen, () =>
        {
            Assert.True(ScreenSearchBox.TryFocus(screen));
            Assert.True(inner.IsKeyboardFocused);
        });
    });

    [Fact]
    public void 主の検索欄の印は_検索欄のある画面に1つずつ付いている()
    {
        // 見方で欄が入れ替わる画面（アバター：アバターと変換、通知：保管した通知だけ）は見方ごとに1つ。
        // 商品ページ・ショップの中・統計・取り込み・編集などには欄が無く、Ctrl+F は画面内検索のまま
        var expected = new Dictionary<string, int>
        {
            ["SearchView"] = 1,
            ["ShopsView"] = 1,
            ["FolderView"] = 1,
            ["ResolveView"] = 1,
            ["TagManageView"] = 1,
            ["AttributeManageView"] = 1,
            ["ModificationHubView"] = 1,
            ["AvatarsView"] = 2,
            ["SettingsView"] = 1,
            ["InboxView"] = 1,
        };

        var views = Path.Combine(RepoRoot(), "Chmonos.App", "Views");
        var actual = Directory.GetFiles(views, "*.xaml")
            .Select(path => (Name: Path.GetFileNameWithoutExtension(path), Count: Mark().Matches(File.ReadAllText(path)).Count))
            .Where(entry => entry.Count > 0)
            .ToDictionary(entry => entry.Name, entry => entry.Count);

        Assert.Equal(expected.OrderBy(entry => entry.Key), actual.OrderBy(entry => entry.Key));
    }

    [GeneratedRegex(@"controls:ScreenSearchBox\.IsTarget=""True""")]
    private static partial Regex Mark();

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Chmonos.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Chmonos.sln が見つかりません。");
    }

    /// <summary>印の付いた欄と、印の無い欄（保存した検索の絞りなど）を1つずつ置いた画面。</summary>
    private static Task WithScreen(Action<FrameworkElement, TextBox, TextBox> body) => UiThread.Run(() =>
    {
        var other = new TextBox();
        var marked = new TextBox();
        ScreenSearchBox.SetIsTarget(marked, true);
        var root = new StackPanel { Children = { other, marked } };
        Show(root, () => body(root, marked, other));
    });

    private static void Show(FrameworkElement root, Action body)
    {
        using var source = new HwndSource(new HwndSourceParameters("ScreenSearchBoxTests")
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP だけ（出さない）
            ExtendedWindowStyle = 0x00000080, // WS_EX_TOOLWINDOW
            PositionX = -30000,
            PositionY = -30000,
            Width = 200,
            Height = 200,
        })
        {
            RootVisual = root,
        };

        root.UpdateLayout();
        root.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        body();
    }
}

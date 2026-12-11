using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Chmonos.App.Controls;
using Chmonos.App.Tests.Support;

namespace Chmonos.App.Tests;

/// <summary>
/// 検索の書き方の案内（ユーザ判断 2026-12-11・Q1）。検索画面は「?」から開閉する早見表、タグ・属性の管理は今の1行のまま（§4 で寄せるまで）。
/// </summary>
public class SearchSyntaxHintTests
{
    [Fact]
    public Task 既定は1行の案内で_ボタンは出さない() => UiThread.Run(() =>
    {
        var hint = new SearchSyntaxHint();
        Assert.Equal(Visibility.Visible, ((FrameworkElement)hint.FindName("LineHint")).Visibility);
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)hint.FindName("ButtonHint")).Visibility);
    });

    [Fact]
    public Task ボタンの形は_押すと開き_もう一度押すと閉じ_Escでも閉じてボタンへ戻る() => UiThread.Run(() =>
    {
        var hint = new SearchSyntaxHint { IsButton = true, AllFields = true };
        var window = new Window
        {
            Content = hint, Width = 400, Height = 300, ShowActivated = true,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -3000, Top = 0,
        };
        window.Show();
        try
        {
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)hint.FindName("LineHint")).Visibility);
            var button = (ToggleButton)hint.FindName("SheetButton");
            Assert.Equal("SearchSyntaxHelp", AutomationPropertiesId(button));
            Assert.Equal("検索の書き方", System.Windows.Automation.AutomationProperties.GetName(button));
            Assert.True(button.Focusable);

            button.IsChecked = true;
            Assert.True(hint.IsSheetOpen);
            button.IsChecked = false;
            Assert.False(hint.IsSheetOpen);

            button.IsChecked = true;
            var panel = (Border)hint.FindName("SheetPanel");
            panel.Focus();
            panel.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(button)!, 0, Key.Escape)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent,
            });
            Assert.False(hint.IsSheetOpen);
            Assert.False(button.IsChecked);
            Assert.True(button.IsKeyboardFocused);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task 早見表は_検索画面ではすべての前置きを_管理画面では効く物だけを出す() => UiThread.Run(() =>
    {
        var all = new SearchSyntaxSheet { AllFields = true };
        Assert.Equal(Visibility.Visible, ((FrameworkElement)all.FindName("AllFieldsText")).Visibility);
        Assert.Equal(Visibility.Visible, ((FrameworkElement)all.FindName("Examples")).Visibility);
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)all.FindName("ItemFieldsText")).Visibility);
        Assert.Contains("subdomain:", Text(all, "AllFieldsText"));

        var items = new SearchSyntaxSheet { AllFields = false };
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)items.FindName("AllFieldsText")).Visibility);
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)items.FindName("Examples")).Visibility);
        Assert.Equal(Visibility.Visible, ((FrameworkElement)items.FindName("ItemFieldsText")).Visibility);
        Assert.DoesNotContain("subdomain:", Text(items, "ItemFieldsText"));
        Assert.Contains("name: 商品名", Text(items, "ItemFieldsText"));
    });

    private static string AutomationPropertiesId(DependencyObject element)
        => System.Windows.Automation.AutomationProperties.GetAutomationId(element);

    private static string Text(FrameworkElement root, string name)
    {
        var block = (TextBlock)root.FindName(name);
        return new System.Windows.Documents.TextRange(block.ContentStart, block.ContentEnd).Text;
    }
}

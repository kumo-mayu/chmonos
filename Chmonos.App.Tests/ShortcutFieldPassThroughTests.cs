using System.Windows.Input;
using Chmonos.App.Views;

namespace Chmonos.App.Tests;

/// <summary>設定のショートカットの欄で、欄を移るキーは割り当てずに通す（Gemini レビュー件5）。</summary>
public sealed class ShortcutFieldPassThroughTests
{
    [Theory]
    [InlineData(Key.Tab, ModifierKeys.None)]
    [InlineData(Key.Tab, ModifierKeys.Shift)]
    [InlineData(Key.Escape, ModifierKeys.None)]
    public void 欄を移る_やめるキーは割り当てない(Key key, ModifierKeys modifiers)
        => Assert.True(SettingsView.PassesThrough(key, modifiers));

    [Theory]
    [InlineData(Key.Tab, ModifierKeys.Control)]
    [InlineData(Key.F, ModifierKeys.Control)]
    [InlineData(Key.Escape, ModifierKeys.Shift)]
    public void ほかの組み合わせは割り当てる(Key key, ModifierKeys modifiers)
        => Assert.False(SettingsView.PassesThrough(key, modifiers));
}

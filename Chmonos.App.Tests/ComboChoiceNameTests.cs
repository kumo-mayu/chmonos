using Chmonos.App.ViewModels;

namespace Chmonos.App.Tests;

/// <summary>
/// 選択欄の候補の読み上げの名前。WPF は DisplayMemberPath の字を読み上げに使わず、候補の ToString() を名前にするので、
/// 画面の字が正しくても型の名前が読まれる
/// </summary>
public sealed class ComboChoiceNameTests
{
    [Fact]
    public void 候補の名前は_画面に出す字と同じ()
    {
        Assert.Equal("新しい順", new ShopSortOption { Label = "新しい順", Key = _ => 0 }.ToString());
        Assert.Equal("のみ", new FilePoolViewModel.FilterChoice(default, "のみ").ToString());
        Assert.All(SettingsViewModel.LevelOptions, option => Assert.Equal(option.Label, option.ToString()));
        Assert.Equal("選ばない", new ExtensionChoiceItem(null, "選ばない").ToString());
        Assert.Equal("フルセット", new VariationChoice(1, "フルセット").ToString());
        Assert.Equal("a.zip（名前が似ています）", new FileLinkInput { Hash = "h", Name = "a.zip", Note = "名前が似ています" }.ToString());

        var entry = new MemberFileSlotEntry(MemberFileOption.None);
        Assert.Equal(entry.Text, entry.ToString());
        Assert.Contains("選ばない", entry.ToString());
    }
}

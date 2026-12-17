using System.Windows.Controls;
using System.Windows.Media;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;

namespace Chmonos.App.Tests;

/// <summary>
/// 確定ボタンの型（App.xaml の PrimaryCommitButton）が、押せない間に窓の CommitHint を吹き出しへ出すか。
/// 型の Trigger の中の Binding は窓を組んでから解決されるので、文の試験（DialogCommitHintTests）だけでは分からない
/// </summary>
public sealed class DialogCommitTipTests
{
    [Fact]
    public Task 名前を変更の窓は_押せない間_確定ボタンの吹き出しに理由を出す() => UiThread.Run(async () =>
    {
        var model = new RenameTagDialogViewModel("大分類", "服", 3, ["衣装", "小物"]);
        Button? commit = null;
        await DialogInputFocusTests.FocusedAfterOpenAsync(() => new RenameTagDialog(model), window =>
            commit = Buttons(window).Single(button => button.IsDefault));

        Assert.False(commit!.IsEnabled);
        Assert.False(string.IsNullOrEmpty(model.CommitHint));
        Assert.Equal(model.CommitHint, commit.ToolTip);
    });

    private static IEnumerable<Button> Buttons(System.Windows.DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button button)
            {
                yield return button;
            }

            foreach (var inner in Buttons(child))
            {
                yield return inner;
            }
        }
    }
}

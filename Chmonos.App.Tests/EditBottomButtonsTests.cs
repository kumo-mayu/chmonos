using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Chmonos.App.Tests.Support;
using Chmonos.App.Views;

namespace Chmonos.App.Tests;

/// <summary>
/// 編集画面の右の欄の下の固定の段（ユーザ指示 2026-12-05）：「1つ戻る」「スキップ」「保存して次へ」を、
/// スクロールの外に置いていつも見えるようにした。入力欄の上の「前へ」「スキップ」は廃止。
/// 入力欄が縦に伸びても届くことが目的なので、「スクロールの中に入っていない」ことと並び・結ぶ命令を見る
/// </summary>
public class EditBottomButtonsTests
{
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var seen = new HashSet<DependencyObject>();
        var stack = new Stack<DependencyObject>([root]);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (!seen.Add(current))
            {
                continue;
            }

            yield return current;
            foreach (var child in LogicalTreeHelper.GetChildren(current).OfType<DependencyObject>())
            {
                stack.Push(child);
            }
        }
    }

    [Fact]
    public Task 保存して次へは下の段の1つだけで_上の帯には置かない() => UiThread.Run(() =>
    {
        var view = new EditView();
        var saves = Descendants(view).OfType<Button>().Where(button => Equals(button.Content, "保存して次へ")).ToList();
        Assert.Single(saves);
        return Task.CompletedTask;
    });

    [Fact]
    public Task 下の段は_スクロールの外に_戻る_スキップ_保存して次への順で並ぶ() => UiThread.Run(() =>
    {
        var view = new EditView();
        var bar = Descendants(view).OfType<Border>()
            .Single(border => System.Windows.Automation.AutomationProperties.GetAutomationId(border) == "EditBottomButtons");

        // スクロールの中に入っていると、入力欄が長いときに押せなくなる
        for (DependencyObject? parent = LogicalTreeHelper.GetParent(bar); parent is not null; parent = LogicalTreeHelper.GetParent(parent))
        {
            Assert.False(parent is ScrollViewer, "下の段が ScrollViewer の中にある");
        }

        // Descendants はスタックで辿るので逆順に出る。見た目の並び（左から右）に直す
        var buttons = Descendants(bar).OfType<Button>().Reverse().ToList();
        Assert.Equal(["← 1つ戻る", "スキップ", "保存して次へ"], buttons.Select(button => button.Content));
        Assert.Equal(
            ["BackCommand", "SkipCommand", "SaveAndNextCommand"],
            buttons.Select(button => BindingOperations.GetBinding(button, Button.CommandProperty)?.Path.Path));
        Assert.Equal("BackTip", BindingOperations.GetBinding(buttons[0], FrameworkElement.ToolTipProperty)?.Path.Path);
        Assert.Equal("SkipTip", BindingOperations.GetBinding(buttons[1], FrameworkElement.ToolTipProperty)?.Path.Path);
        return Task.CompletedTask;
    });

    [Fact]
    public Task 入力欄の上の_前へ_スキップは無い() => UiThread.Run(() =>
    {
        var view = new EditView();
        var buttons = Descendants(view).OfType<Button>().ToList();

        Assert.DoesNotContain(buttons, button => Equals(button.Content, "← 前へ"));
        // 「スキップ」は下の段の1つだけ（上部バーには置かない）
        Assert.Single(buttons, button => Equals(button.Content, "スキップ"));
        Assert.Single(buttons, button => Equals(button.Content, "← 1つ戻る"));
        return Task.CompletedTask;
    });
}

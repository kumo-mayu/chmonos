using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Chmonos.App.Services;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// カードの「選んだ」印（左上の箱）。改変・管理の画面のカードは帯が無く IsSelectionMode が付かないので、
/// 選んだカードを乗せなくても見分けられるよう、カード自身の IsSelected でも出す（ユーザ指摘 2026-12-01）。
/// </summary>
public class CardSelectionMarkTests
{
    private static ItemCardViewModel NewCard() => new(new ItemRecord { Id = "1000005" }, new ThumbnailLoader(), System.IO.Path.GetTempPath(), ThumbnailRole.Default, showRemovedImages: false)
    {
        Name = "作り物",
    };

    /// <summary>箱から上へたどり、1つでも畳まれていれば見えない（乗せた部品の入れ物と箱の枠の両方を見る）</summary>
    private static bool Shown(ItemCardViewModel card)
    {
        var resources = new Views.ItemCardResources();
        var host = new ContentControl
        {
            // 本物の置き場（カードの DataTemplate の中）では DataContext もカード。入れ物の型の Trigger は DataContext を見る
            DataContext = card,
            Content = card,
            ContentTemplate = (DataTemplate)resources["CardOverlay"],
            Style = (Style)resources["CardOverlayHost"],
            Width = 200,
            Height = 200,
        };
        host.Resources.MergedDictionaries.Add(resources);
        host.Measure(new Size(200, 200));
        host.Arrange(new Rect(0, 0, 200, 200));
        host.UpdateLayout();

        // 作った直後は結び付けが効いていない（docs/dev/wpf.md）。画面のスレッドを1周させてから読む
        host.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        host.UpdateLayout();
        if (host.Visibility != Visibility.Visible)
        {
            return false;
        }

        var box = Find<CheckBox>(host, check => (string?)check.GetValue(AutomationProperties.AutomationIdProperty) == "ItemCardSelect");
        if (box is null)
        {
            return false;
        }

        for (DependencyObject? node = box; node is not null && !ReferenceEquals(node, host); node = VisualTreeHelper.GetParent(node))
        {
            if (node is UIElement { Visibility: not Visibility.Visible })
            {
                return false;
            }
        }

        return true;
    }

    private static T? Find<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T hit && match(hit))
            {
                return hit;
            }

            if (Find(child, match) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }

    [Fact]
    public Task 選んでいないカードは_乗せていなければ箱が出ない() => UiThread.Run(() =>
    {
        Assert.False(Shown(NewCard()));
    });

    [Fact]
    public Task 選んだカードは_乗せていなくても_選択モードでなくても箱が出る() => UiThread.Run(() =>
    {
        var card = NewCard();
        card.IsSelected = true;
        Assert.False(card.IsSelectionMode);
        Assert.True(Shown(card));
    });

    [Fact]
    public Task 選べない画面のカードは_選んだ印があっても箱が出ない() => UiThread.Run(() =>
    {
        var card = NewCard();
        card.CanSelect = false;
        card.IsSelected = true;
        Assert.False(Shown(card));
    });
}

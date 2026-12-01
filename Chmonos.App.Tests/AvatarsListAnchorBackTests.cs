using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Chmonos.App.Controls;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// アバターの管理の左の一覧（アバター・共通素体・変換）を、戻る・進むで来たら離れたときに先頭に見えていた行へ戻す
/// （U4 の残り・ユーザ判断 2026-12-01「Aにしましょう」。通知・タグの管理は <see cref="ListAnchorBackTests"/>）。
/// 前は選んだ行を見える所へ流すだけだったので、選んだ行の近くで試すと今までの作りでも通ってしまう。
/// 必ず行を選んでから、その行が見えなくなるまで流して離れ、戻った時に選んだ行ではなく先頭の行に着くことを見る。
/// アバターと変換は見出しでまとめた一覧（アバターは行で流し、変換は px で流す）、素体は見出しの無い一覧
/// </summary>
public class AvatarsListAnchorBackTests
{
    private const int Count = 60;

    [Fact]
    public Task アバターの見方は_選んだ行から離して流して戻ると_離れたときの先頭の行に戻る() => TestApp.Run(async app =>
    {
        await app.Store.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries = [.. Enumerable.Range(0, Count).Select(i => new AvatarRegistryEntry { ItemId = $"{9700100 + i}", BoothName = $"作り物のアバター{i:D2}", AvatarOverride = true })],
        });
        await app.AddItemAsync(Make.Item("1000001", "作り物の衣装"));
        var main = await app.StartAsync();
        main.ShowAvatars();
        var avatars = Assert.IsType<AvatarsViewModel>(main.CurrentViewModel);
        await UiThread.Until(() => !avatars.IsLoading && avatars.Rows.Count == Count, "アバターの一覧ができる");

        await BackAndForthAsync(app, main, avatars, "AvatarList",
            before => before.Selected = before.Rows[1],
            AvatarsView.AvatarKeysOf, "9700101",
            async back => await UiThread.Until(() => !back.IsLoading && back.Selected?.ItemId == "9700101", "戻った画面が読み終える"),
            ScrollUnit.Pixel);
    });

    [Fact]
    public Task 共通素体の見方は_選んだ行から離して流して戻ると_離れたときの先頭の行に戻る() => TestApp.Run(async app =>
    {
        await app.Store.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries = [new AvatarRegistryEntry { ItemId = "9700100", BoothName = "作り物のアバター", AvatarOverride = true }],
            BaseGroups = [.. Enumerable.Range(0, Count).Select(i => new AvatarBaseGroup { Name = $"作り物の素体{i:D2}", IsManual = true })],
        });
        await app.AddItemAsync(Make.Item("1000001", "作り物の衣装"));
        var main = await app.StartAsync();
        main.ShowAvatars();
        var avatars = Assert.IsType<AvatarsViewModel>(main.CurrentViewModel);
        await UiThread.Until(() => !avatars.IsLoading && avatars.ShownBases.Count == Count, "素体の一覧ができる");
        avatars.ShowBaseModeCommand.Execute(null);

        await BackAndForthAsync(app, main, avatars, "BaseList",
            before => before.SelectedBase = before.ShownBases[1],
            AvatarsView.BaseKeysOf, "作り物の素体01",
            async back => await UiThread.Until(() => !back.IsLoading && back.IsBaseMode && back.SelectedBase?.Name == "作り物の素体01", "戻った画面が読み終える"),
            ScrollUnit.Item);
    });

    [Fact]
    public Task 変換の見方は_選んだ行から離して流して戻ると_離れたときの先頭の行に戻る() => TestApp.Run(async app =>
    {
        foreach (var i in Enumerable.Range(0, Count))
        {
            var item = Make.Item($"{9700300 + i}", $"作り物のプロファイル{i:D2}");
            await app.AddItemAsync(item with
            {
                Local = item.Local with { Conversion = new ConversionSetting { Targets = [new ConversionTarget { AvatarItemId = "9800401", Forward = true, Slug = "fakea" }] } },
            });
        }

        await app.AddItemAsync(Make.Item("1000001", "作り物の衣装"));
        var main = await app.StartAsync();
        main.ShowAvatars();
        var avatars = Assert.IsType<AvatarsViewModel>(main.CurrentViewModel);
        await UiThread.Until(() => !avatars.IsLoading && avatars.IsConversionListLoaded && avatars.HasConversionItems, "変換の一覧ができる");
        avatars.ShowConversionModeCommand.Execute(null);

        await BackAndForthAsync(app, main, avatars, "ConversionListBox",
            before => before.SelectedConversion = before.ConversionItems.Cast<ConversionItemRowViewModel>().First(),
            AvatarsView.ConversionKeysOf, null,
            async back => await UiThread.Until(() => back.IsConversionListLoaded && back.IsConversionMode, "戻った画面が読み終える"),
            ScrollUnit.Pixel);
    });

    /// <summary>
    /// 画面に置いた一覧で、行を選び、その行が見えなくなるまで流してから商品ページへ移って戻る。
    /// 戻った画面（作り直した ViewModel）を同じ View に結び直し（同じ型の画面が続くと View は使い回される）、先頭に見えている行を比べる
    /// </summary>
    private static async Task BackAndForthAsync(
        TestApp app,
        MainViewModel main,
        AvatarsViewModel avatars,
        string listName,
        Action<AvatarsViewModel> select,
        Func<object, IEnumerable<string>> keysOf,
        string? selectedKey,
        Func<AvatarsViewModel, Task> waitBack,
        ScrollUnit unit)
    {
        var view = new AvatarsView();
        var host = new Border { Width = 900, Height = 420, Child = view, DataContext = avatars };
        using var source = new HwndSource(new HwndSourceParameters("AvatarsListAnchorBackTests")
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP だけ（出さない）
            ExtendedWindowStyle = 0x00000080, // WS_EX_TOOLWINDOW
            PositionX = -30000,
            PositionY = -30000,
            Width = 1,
            Height = 1,
        })
        {
            RootVisual = host,
        };

        var list = (ListBox)view.FindName(listName);
        Settle(host);
        select(avatars);
        Settle(host);

        // 選んだ行が見えなくなるまで流す（行で流す一覧は目盛りが行、px で流す一覧は画素）
        var viewer = VisualTreeFinder.FindDescendantBreadthFirst<ScrollViewer>(list)!;
        Assert.True(viewer.CanContentScroll); // 見える行だけ作る（実行時の値）
        Assert.Equal(unit, VirtualizingPanel.GetScrollUnit(list));
        viewer.ScrollToVerticalOffset(unit == ScrollUnit.Item ? 30 : 1800);
        Settle(host);
        var left = avatars.CurrentListPosition.Capture();
        Assert.NotNull(left);
        Assert.False(Shown(list, list.SelectedItem!), "選んだ行がまだ見えている");
        Assert.NotEqual(SelectedKey(list, keysOf), left.Key);

        main.ShowItem((await app.Store.Items.LoadAsync("1000001"))!);
        main.GoBack();
        var back = Assert.IsType<AvatarsViewModel>(main.CurrentViewModel);
        Assert.NotSame(avatars, back);
        // 素体の見方は読み終えてから切り替わるので、今の見方でなく一覧の預かりを見る
        var slot = listName switch
        {
            "BaseList" => back.BaseListPosition,
            "ConversionListBox" => back.ConversionListPosition,
            _ => back.AvatarListPosition,
        };
        Assert.Equal(left, slot.Pending);

        host.DataContext = back;
        await waitBack(back);
        for (var i = 0; i < 4; i++)
        {
            Settle(host);
            await app.SettleAsync();
        }

        var now = ListScrollAnchor.Capture(list, row => keysOf(row).FirstOrDefault());
        Assert.Equal(left.Key, now?.Key);
        Assert.Equal(left.Offset, now!.Offset, 1);

        // 選んだ行は選んだまま（右の詳細はその行）で、一覧はその行の所へ流れていない
        Assert.NotNull(list.SelectedItem);
        if (selectedKey is not null)
        {
            Assert.Equal(selectedKey, SelectedKey(list, keysOf));
        }

        Assert.False(Shown(list, list.SelectedItem), "選んだ行の所へ流れている");

        // 仮想化したまま（全部の行を作らせていない）
        Assert.True(Realized(list) < Count / 2, $"作った行が {Realized(list)} 個");
    }

    private static string? SelectedKey(ListBox list, Func<object, IEnumerable<string>> keysOf)
        => list.SelectedItem is { } selected ? keysOf(selected).FirstOrDefault() : null;

    /// <summary>行が一覧の見える所にあるか。見出しでまとめた一覧は、行の入れ物が見出しの中にあるので子孫から探す。</summary>
    private static bool Shown(ListBox list, object item)
    {
        var viewer = VisualTreeFinder.FindDescendantBreadthFirst<ScrollViewer>(list)!;
        return Containers(list).Any(container => Equals(container.DataContext, item) && container.IsVisible
            && container.TranslatePoint(new Point(0, 0), viewer).Y is var y && y + container.ActualHeight > 0 && y < viewer.ViewportHeight);
    }

    private static IEnumerable<ListBoxItem> Containers(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is ListBoxItem container)
            {
                yield return container;
                continue;
            }

            foreach (var found in Containers(child))
            {
                yield return found;
            }
        }
    }

    private static int Realized(DependencyObject root)
    {
        var count = 0;
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            count += child is ListBoxItem ? 1 : Realized(child);
        }

        return count;
    }

    private static void Settle(FrameworkElement element)
    {
        element.UpdateLayout();
        element.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        element.UpdateLayout();
    }
}

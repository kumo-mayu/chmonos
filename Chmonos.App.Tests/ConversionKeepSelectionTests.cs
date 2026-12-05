using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.App.Tests;

/// <summary>
/// 「変換」の左の一覧は、書いた後・探す欄に打った時に流れ（<see cref="AvatarsViewModel.ConversionList"/>）を作り直す。
/// 作り直しの間に一覧の選びが一度も別の物（先頭の追加した組の節や別の商品）へ移らず、右の欄の商品も選び直さない事を、
/// 画面に置いた本物の ListBox で選びの変化を全部記録して見る（open.md「書いた後に右の欄が一瞬別の商品になる」・ユーザ判断 2026-12-05「直す」）。
/// 名前・ID は作り物
/// </summary>
public class ConversionKeepSelectionTests
{
    private sealed class Probe
    {
        public required AvatarsViewModel Avatars { get; init; }

        public required ListBox List { get; init; }

        public required Border Host { get; init; }

        public required ConversionItemRowViewModel Target { get; init; }

        /// <summary>一覧が選んだ物（ListBox 自身の選びの変化だけ。節の中の並びの ComboBox の分は除く）。</summary>
        public List<object> ListAdded { get; } = [];

        /// <summary>右の欄の商品（SelectedConversion）の知らせのたびの値。</summary>
        public List<string?> Selected { get; } = [];
    }

    private static async Task RunAsync(TestApp app, Func<Probe, Task> body)
    {
        foreach (var i in Enumerable.Range(0, 4))
        {
            var item = Make.Item($"{9700300 + i}", $"作り物のプロファイル{i:D2}");
            await app.AddItemAsync(item with
            {
                Local = item.Local with { Conversion = new ConversionSetting { Targets = [new ConversionTarget { AvatarItemId = "9800401", Forward = true, Slug = "fakea" }] } },
            });
        }

        var main = await app.StartAsync();
        main.ShowAvatars();
        var avatars = Assert.IsType<AvatarsViewModel>(main.CurrentViewModel);
        await UiThread.Until(() => !avatars.IsLoading && avatars.IsConversionListLoaded && avatars.HasConversionItems, "変換の一覧ができる");
        avatars.ShowConversionModeCommand.Execute(null);

        var view = new AvatarsView();
        var host = new Border { Width = 900, Height = 600, Child = view, DataContext = avatars };
        using var source = new HwndSource(new HwndSourceParameters(nameof(ConversionKeepSelectionTests))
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

        var list = (ListBox)view.FindName("ConversionListBox");
        Settle(host);

        // 先頭でない商品を選ぶ（先頭の商品だと、先頭へ飛んでも見分けられない）
        var target = avatars.ConversionItems.Cast<ConversionItemRowViewModel>().ElementAt(2);
        avatars.SelectedConversion = target;
        Settle(host);
        Assert.Same(target, list.SelectedItem);

        var probe = new Probe { Avatars = avatars, List = list, Host = host, Target = target };
        list.SelectionChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, list))
            {
                probe.ListAdded.AddRange(e.AddedItems.Cast<object>());
            }
        };
        avatars.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AvatarsViewModel.SelectedConversion))
            {
                probe.Selected.Add(avatars.SelectedConversion?.ItemId);
            }
        };

        await body(probe);
    }

    [Fact]
    public Task 書いた後に一覧を作り直しても_一覧の選びも右の商品も一度も別の物にならない() => TestApp.Run(app => RunAsync(app, async probe =>
    {
        // 確認済みにすると群が「決めていない」から「決めた」へ移り、行の並びも替わる
        var target = probe.Target;
        Assert.True(await probe.Avatars.ConversionEditor.ChangeAsync(ConversionEdits.Confirm(target.Item.Local.Conversion!.Targets[0])));
        Settle(probe.Host);
        await app.SettleAsync();
        Settle(probe.Host);

        Assert.Equal("決めた", target.Group);
        Assert.All(probe.ListAdded, added => Assert.Same(target, added));
        Assert.All(probe.Selected, id => Assert.Equal(target.ItemId, id));
        AssertListSelects(probe, target);
    }));

    [Fact]
    public Task 探す欄に打って作り直しても_一覧の選びは動かず_右の商品を選び直さない() => TestApp.Run(app => RunAsync(app, async probe =>
    {
        var pairs = probe.Avatars.ConversionPairs;
        foreach (var query in new[] { "作", "作り物", "作り物のプロファイル", string.Empty })
        {
            pairs.Query = query;
            Settle(probe.Host);
        }

        await app.SettleAsync();
        Settle(probe.Host);

        Assert.All(probe.ListAdded, added => Assert.Same(probe.Target, added));

        // 選び直すと右の欄（ConversionEditor.Show）と絵を読み直す。選びが替わらないなら知らせも出ない
        Assert.Empty(probe.Selected);
        AssertListSelects(probe, probe.Target);
    }));

    [Fact]
    public Task 探す欄で選んだ商品が隠れても右は替わらず_語を消すと一覧の選びに戻る() => TestApp.Run(app => RunAsync(app, async probe =>
    {
        var avatars = probe.Avatars;
        avatars.ConversionPairs.Query = "当たらない語";
        Settle(probe.Host);
        await app.SettleAsync();
        Settle(probe.Host);

        // 隠れている間も、一覧は先頭の物や別の商品を選ばない。右は隠れた商品のまま（選びは絞りで外さない）。
        // 一覧の SelectedItem が隠れた商品を返すのは直す前と同じ（画面の側が今の選びを書き戻している）
        Assert.All(probe.ListAdded, added => Assert.Same(probe.Target, added));
        Assert.True(probe.List.SelectedItem is null || ReferenceEquals(probe.List.SelectedItem, probe.Target));
        Assert.Same(probe.Target, avatars.SelectedConversion);
        Assert.True(avatars.ShowsConversionDetail);

        avatars.ConversionPairs.Query = string.Empty;
        Settle(probe.Host);
        await app.SettleAsync();
        Settle(probe.Host);

        Assert.All(probe.ListAdded, added => Assert.Same(probe.Target, added));
        Assert.All(probe.Selected, id => Assert.Equal(probe.Target.ItemId, id));
        AssertListSelects(probe, probe.Target);
    }));

    private static void AssertListSelects(Probe probe, ConversionItemRowViewModel row)
    {
        Assert.Same(row, probe.List.SelectedItem);
        Assert.Equal([row], probe.List.SelectedItems.Cast<object>());
        Assert.Same(row, probe.Avatars.SelectedConversion);
        Assert.Same(row, probe.Avatars.SelectedConversionEntry);
    }

    private static void Settle(FrameworkElement element)
    {
        element.UpdateLayout();
        element.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        element.UpdateLayout();
    }
}

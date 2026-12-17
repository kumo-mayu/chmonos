using System.Windows;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// 未確定の除外のキー（ユーザ判断 2026-12-11 案A）。キーでは確認の窓を出さず、上のバーの「外した n 件を戻す」で取り消せる。
/// ボタンで押したときは今までどおり窓で聞く。
/// </summary>
public class ResolveExcludeKeyTests
{
    private static async Task<ResolveViewModel> OpenResolveAsync(TestApp app, params string[] names)
    {
        await app.Store.Unresolved.SaveAsync([.. names.Select(name =>
        {
            var path = app.NewFile(name, System.Text.Encoding.UTF8.GetBytes(name));
            var info = new System.IO.FileInfo(path);
            return new UnresolvedFile
            {
                Hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.IO.File.ReadAllBytes(path))),
                Paths = [path],
                SizeBytes = info.Length,
                ModifiedAtUtc = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero),
                FirstSeenAt = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero),
            };
        })]);
        var main = await app.StartAsync();
        main.ShowResolveCommand.Execute(null);
        await app.SettleAsync();
        return Assert.IsType<ResolveViewModel>(main.CurrentViewModel);
    }

    [Fact]
    public Task キーでは窓を出さずに除外し_戻すボタンで元に戻る() => TestApp.Run(async app =>
    {
        var resolve = await OpenResolveAsync(app, @"a\first.zip", @"b\second.zip");
        resolve.Selected = resolve.Files.Single(row => row.FileName == "first.zip");
        var asked = 0;
        app.Answer = _ =>
        {
            asked++;
            return MessageBoxResult.Cancel;
        };

        Assert.True(resolve.ExcludeByShortcut());
        await app.SettleAsync();

        Assert.Equal(0, asked);
        Assert.Equal("first.zip", System.IO.Path.GetFileName(Assert.Single(app.Store.Excluded.Load()).Paths[0]));
        Assert.DoesNotContain(resolve.Files, row => row.FileName == "first.zip");
        // 何を外したかと［戻す］は下の帯に出す（点検 S19）
        Assert.Equal("「first.zip」を除外しました。", app.Main.UndoNoticeText);
        Assert.True(resolve.HasUndoExclude);
        Assert.Equal("外した 1 件を戻す", app.Main.UndoButtonText);

        // 押すのは下の帯の［戻す］
        app.Main.UndoCommand.Execute(null);
        await app.SettleAsync();

        Assert.Empty(app.Store.Excluded.Load());
        Assert.Contains(resolve.Files, row => row.FileName == "first.zip");
        Assert.False(resolve.HasUndoExclude);
        Assert.False(app.Main.HasUndoNotice);
    });

    [Fact]
    public Task チェックした物もキーでは窓を出さずにまとめて除外する() => TestApp.Run(async app =>
    {
        var resolve = await OpenResolveAsync(app, @"a\first.zip", @"b\second.zip", @"c\third.zip");
        foreach (var row in resolve.Files.Where(row => row.FileName != "third.zip"))
        {
            row.IsSelected = true;
        }

        var asked = 0;
        app.Answer = _ =>
        {
            asked++;
            return MessageBoxResult.Cancel;
        };

        Assert.True(resolve.ExcludeByShortcut());
        await app.SettleAsync();

        Assert.Equal(0, asked);
        Assert.Equal(2, app.Store.Excluded.Load().Count);
        Assert.Equal("外した 2 件を戻す", resolve.UndoExcludeText);
    });

    [Fact]
    public Task 絞り込みで見えないチェックの行が混ざる時はキーでも窓で聞く() => TestApp.Run(async app =>
    {
        var resolve = await OpenResolveAsync(app, @"a\first.zip", @"b\second.zip");
        resolve.Files.Single(row => row.FileName == "first.zip").IsSelected = true;
        resolve.FilterText = "second";
        await app.SettleAsync();
        resolve.Selected = resolve.Files.Single(row => row.FileName == "second.zip");
        var asked = 0;
        app.Answer = _ =>
        {
            asked++;
            return MessageBoxResult.Cancel;
        };

        Assert.True(resolve.ExcludeByShortcut());
        await app.SettleAsync();

        Assert.Equal(1, asked);
        Assert.Empty(app.Store.Excluded.Load());
        Assert.Equal(2, resolve.Files.Count);
    });

    [Fact]
    public Task ボタンでもキーと同じく窓で聞かずに除外する() => TestApp.Run(async app =>
    {
        var resolve = await OpenResolveAsync(app, @"a\first.zip", @"b\second.zip");
        resolve.Selected = resolve.Files.Single(row => row.FileName == "first.zip");
        var asked = 0;
        app.Answer = _ =>
        {
            asked++;
            return MessageBoxResult.Cancel;
        };

        resolve.ExcludeCommand.Execute(null);
        await app.SettleAsync();

        // 戻せる操作は窓で止めない（点検 S6）
        Assert.Equal(0, asked);
        Assert.Single(app.Store.Excluded.Load());
        Assert.Single(resolve.Files);
    });
}

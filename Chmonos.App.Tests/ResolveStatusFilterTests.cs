using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// 未確定の一覧の状態の絞り込み（すべて／候補あり／非公開／壊れたzip）と、束の見出しのチェック（2026-12-11・設計 B）。
/// </summary>
public class ResolveStatusFilterTests
{
    private static readonly DateTimeOffset Seen = new(2026, 9, 1, 0, 0, 0, TimeSpan.Zero);

    private static UnresolvedFile Unresolved(string path, IReadOnlyList<string>? candidates = null, bool broken = false, string? notOnBooth = null) => new()
    {
        Hash = Make.HashOf(path),
        Paths = [path],
        SizeBytes = 3,
        ModifiedAtUtc = Seen,
        FirstSeenAt = Seen,
        CandidateItemIds = candidates ?? [],
        ArchiveBroken = broken,
        NotOnBooth = notOnBooth is null ? null : new BoothNotFoundNote { ItemId = notOnBooth, CheckedAt = Seen },
    };

    private static async Task<ResolveViewModel> OpenAsync(TestApp app, bool prefetch, params UnresolvedFile[] files)
    {
        if (prefetch)
        {
            await app.ChangeSettingsAsync(settings => settings with { PrefetchCandidateSearch = true });
        }

        await app.Store.Unresolved.SaveAsync([.. files]);
        var main = await app.StartAsync();
        main.ShowResolveCommand.Execute(null);
        await app.SettleAsync();
        var resolve = Assert.IsType<ResolveViewModel>(main.CurrentViewModel);
        Assert.True(resolve.IsLoaded);
        return resolve;
    }

    private static Task<ResolveViewModel> OpenMixedAsync(TestApp app, bool prefetch) => OpenAsync(app, prefetch,
        Unresolved(app.NewFile(@"a\clue.zip"), candidates: ["1000001"]),
        Unresolved(app.NewFile(@"b\broken1.zip"), broken: true),
        Unresolved(app.NewFile(@"c\broken2.zip"), broken: true),
        Unresolved(app.NewFile(@"d\gone.zip"), candidates: ["1000002"], notOnBooth: "1000002"),
        Unresolved(app.NewFile(@"e\plain.zip")));

    private static List<string> Visible(ResolveViewModel resolve)
        => resolve.FilesView.Cast<UnresolvedRow>().Select(row => row.FileName).OrderBy(name => name, StringComparer.Ordinal).ToList();

    [Fact]
    public Task 件数を数え_0件の絞り込みと設定が切の候補ありは出さない() => TestApp.Run(async app =>
    {
        var resolve = await OpenMixedAsync(app, prefetch: false);

        Assert.Equal("すべて 5", resolve.AllFilterText);
        Assert.Equal("壊れたzip 2", resolve.BrokenFilterText);
        Assert.Equal("非公開 1", resolve.NotOnBoothFilterText);
        Assert.True(resolve.ShowsBrokenFilter);
        Assert.True(resolve.ShowsNotOnBoothFilter);

        // 候補はある（手掛かりの1件）が、先回りの設定が切なので出さない（ユーザ判断 §5）
        Assert.Equal(1, resolve.CandidatesFilterCount);
        Assert.False(resolve.ShowsCandidatesFilter);
        Assert.True(resolve.ShowsStatusFilters);
    });

    [Fact]
    public Task 設定が入なら候補ありを出し_非公開の行は候補ありに数えない() => TestApp.Run(async app =>
    {
        var resolve = await OpenMixedAsync(app, prefetch: true);

        Assert.True(resolve.ShowsCandidatesFilter);
        Assert.Equal("候補あり 1", resolve.CandidatesFilterText);

        resolve.IsStatusCandidates = true;
        Assert.Equal(["clue.zip"], Visible(resolve));
        Assert.Equal("clue.zip", resolve.Selected?.FileName);

        // 設定を切ったら「候補あり」は消え、見えない絞り込みが残らないよう「すべて」へ戻る
        await app.ChangeSettingsAsync(settings => settings with { PrefetchCandidateSearch = false });
        await app.SettleAsync();
        Assert.False(resolve.ShowsCandidatesFilter);
        Assert.True(resolve.IsStatusAll);
        Assert.Equal(5, Visible(resolve).Count);
    });

    [Fact]
    public Task どれも0件なら並びごと出さない() => TestApp.Run(async app =>
    {
        var resolve = await OpenAsync(app, prefetch: true, Unresolved(app.NewFile(@"e\plain.zip")));

        Assert.False(resolve.ShowsStatusFilters);
    });

    [Fact]
    public Task 壊れたzipで絞ってすべて選択すると_見えている行だけにチェックが入る() => TestApp.Run(async app =>
    {
        var resolve = await OpenMixedAsync(app, prefetch: false);

        resolve.IsStatusBroken = true;
        Assert.Equal(["broken1.zip", "broken2.zip"], Visible(resolve));

        resolve.SelectAllCommand.Execute(null);
        Assert.Equal(2, resolve.CheckedCount);
        Assert.All(resolve.Files.Where(row => row.IsSelected), row => Assert.True(row.IsBrokenArchive));

        // 文字で探す欄と重ねて効く
        resolve.FilterText = "broken2";
        Assert.Equal(["broken2.zip"], Visible(resolve));
    });

    [Fact]
    public Task 束の見出しのチェックは_全部入れる_一部なら中間_もう一度で全部外す() => TestApp.Run(async app =>
    {
        var resolve = await OpenAsync(app, prefetch: false,
            Unresolved(app.NewFile(@"pack\body.psd")),
            Unresolved(app.NewFile(@"pack\extra.psd")),
            Unresolved(app.NewFile(@"other\shoes.zip")));
        var body = resolve.Files.Single(row => row.FileName == "body.psd");
        var extra = resolve.Files.Single(row => row.FileName == "extra.psd");
        Assert.False(body.GroupCheckState);

        body.IsSelected = true;
        Assert.Null(body.GroupCheckState);
        Assert.Null(extra.GroupCheckState);

        // 一部のときに押すと、全部に入れる
        resolve.ToggleGroupChecksCommand.Execute(body.GroupKey);
        Assert.True(body.IsSelected && extra.IsSelected);
        Assert.True(body.GroupCheckState);
        Assert.False(resolve.Files.Single(row => row.FileName == "shoes.zip").IsSelected);

        // 全部のときに押すと、全部外す
        resolve.ToggleGroupChecksCommand.Execute(body.GroupKey);
        Assert.False(body.IsSelected || extra.IsSelected);
        Assert.False(body.GroupCheckState);
    });
}

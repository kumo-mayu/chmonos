using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Resolution;

namespace Chmonos.App.Tests;

/// <summary>
/// 未確定の画面：候補の行から1回で登録する（2026-12-11・ユーザ判断 F）。
/// 商品名が分かっている候補は、自動検索の控えに残した情報（ショップ・カテゴリ・価格・公開日）を行に出し、「登録」で下見の問い合わせを省いて登録する。
/// IDしか分からない候補は従来どおり「情報を確認」してから。
/// </summary>
public class ResolveCandidateRegisterTests
{
    private static readonly DateTimeOffset Day = new(2026, 11, 1, 9, 0, 0, TimeSpan.FromHours(9));

    private static UnresolvedFile Unresolved(string path, IReadOnlyList<string>? candidates = null, BoothNotFoundNote? notOnBooth = null) => new()
    {
        Hash = Make.HashOf(path),
        Paths = [path],
        SizeBytes = 3,
        ModifiedAtUtc = Day,
        FirstSeenAt = Day,
        CandidateItemIds = candidates ?? [],
        NotOnBooth = notOnBooth,
    };

    private static async Task<(MainViewModel Main, ResolveViewModel Resolve)> OpenAsync(TestApp app, params UnresolvedFile[] files)
    {
        await app.Store.Unresolved.SaveAsync([.. files]);
        var main = await app.StartAsync();
        var resolve = new ResolveViewModel(app.Services, main);
        await UiThread.Until(() => resolve.IsLoaded, "未確定の一覧の読み込みが済む");
        return (main, resolve);
    }

    private static ResolutionProposal Found(params ResolutionCandidate[] candidates) => new(candidates, BoothUnreachable: false);

    private static ResolutionCandidate Cached(string id, string name = "作り物の衣装") => new()
    {
        ItemId = id,
        Name = name,
        ShopName = "作り物の店",
        Score = 9,
        CategoryText = "3Dモデル / 3D衣装",
        Price = 1500,
        PublishedAt = new DateTimeOffset(2026, 3, 4, 0, 0, 0, TimeSpan.FromHours(9)),
    };

    [Fact]
    public Task 控えの候補は_ショップ_カテゴリ_価格_公開日を行に出し_手元にある商品だけライブラリにありと言う() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("200", "持っている衣装"));
        var path = app.NewFile(@"dl\costume.zip");
        await app.Services.CandidateSearches.AddIfMissingAsync(path, [Make.HashOf(path)], Found(Cached("100"), Cached("200", "持っている衣装")), Day);

        var (_, resolve) = await OpenAsync(app, Unresolved(path));

        var fresh = Assert.Single(resolve.Candidates, row => row.ItemId == "100");
        Assert.Equal("作り物の店　3Dモデル / 3D衣装　¥1,500　公開 2026-03-04", fresh.InfoText);
        Assert.False(fresh.IsOwned);
        Assert.True(fresh.CanRegisterDirectly);
        Assert.True(Assert.Single(resolve.Candidates, row => row.ItemId == "200").IsOwned);
        Assert.Equal("登録", resolve.CandidateRegisterText);
        Assert.Empty(app.Booth.Requests);
    });

    [Fact]
    public Task 前の版の控えの候補は_ショップだけ出し_名前が分かるので行から登録できる() => TestApp.Run(async app =>
    {
        var path = app.NewFile(@"dl\costume.zip");
        await app.Services.CandidateSearches.AddIfMissingAsync(
            path, [Make.HashOf(path)], Found(new ResolutionCandidate { ItemId = "100", Name = "作り物の衣装", ShopName = "作り物の店", Score = 9 }), Day);

        var (_, resolve) = await OpenAsync(app, Unresolved(path));

        var row = Assert.Single(resolve.Candidates, candidate => candidate.ItemId == "100");
        Assert.Equal("作り物の店", row.InfoText);
        Assert.True(row.CanRegisterDirectly);
    });

    [Fact]
    public Task 行の登録は下見の問い合わせをせずに_控えの名前で登録の列へ積み_済むと商品になる() => TestApp.Run(async app =>
    {
        app.Booth.HasItem("100", "作り物の衣装");
        var path = app.NewFile(@"dl\costume.zip");
        await app.Services.CandidateSearches.AddIfMissingAsync(path, [Make.HashOf(path)], Found(Cached("100")), Day);
        var (main, resolve) = await OpenAsync(app, Unresolved(path));
        var row = Assert.Single(resolve.Candidates, candidate => candidate.ItemId == "100");

        Assert.True(resolve.RegisterCandidateCommand.CanExecute(row));
        resolve.RegisterCandidateCommand.Execute(row);

        // 押した時点で列に積まれている（下見の「商品情報を取得しています…」を挟まない）
        var job = Assert.IsType<RegistrationJob>(main.Registrations.JobFor(Make.HashOf(path)));
        Assert.Equal("100", job.Record.ItemId);
        Assert.Equal("作り物の衣装", job.Record.ItemName);
        Assert.Equal([Make.HashOf(path)], job.Record.FileHashes);
        Assert.False(resolve.HasPreview);

        await app.SettleAsync();

        Assert.Empty(app.Store.Unresolved.Load());
        var item = await app.Store.Items.LoadAsync("100");
        Assert.Equal("costume.zip", System.IO.Path.GetFileName(Assert.Single(item!.Local.LocalFiles).Paths[0]));
    });

    [Fact]
    public Task 手元にある商品の候補の登録は_BOOTHへ行かずにその場でファイルを足す() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(Make.Item("200", "持っている衣装"));
        var path = app.NewFile(@"dl\costume.zip");
        await app.Services.CandidateSearches.AddIfMissingAsync(path, [Make.HashOf(path)], Found(Cached("200", "持っている衣装")), Day);
        var (main, resolve) = await OpenAsync(app, Unresolved(path));

        resolve.RegisterCandidateCommand.Execute(Assert.Single(resolve.Candidates, candidate => candidate.ItemId == "200"));
        await app.SettleAsync();

        Assert.Null(main.Registrations.JobFor(Make.HashOf(path)));
        Assert.Empty(app.Booth.Requests);
        Assert.Empty(app.Store.Unresolved.Load());
        var item = await app.Store.Items.LoadAsync("200");
        Assert.Contains(item!.Local.LocalFiles, file => file.Paths.Contains(path, StringComparer.OrdinalIgnoreCase));
    });

    [Fact]
    public Task IDしか分からない候補と_BOOTHで無いと言われたIDは_行から登録せず情報を確認させる() => TestApp.Run(async app =>
    {
        var path = app.NewFile(@"dl\costume.zip");
        await app.Services.CandidateSearches.AddIfMissingAsync(path, [Make.HashOf(path)], Found(Cached("300")), Day);

        var (_, resolve) = await OpenAsync(app, Unresolved(path, candidates: ["100"], notOnBooth: new BoothNotFoundNote { ItemId = "300", CheckedAt = Day }));

        var hinted = Assert.Single(resolve.Candidates, row => row.ItemId == "100");
        Assert.Equal("商品ID 100", hinted.Title);
        Assert.False(hinted.CanRegisterDirectly);
        Assert.False(resolve.RegisterCandidateCommand.CanExecute(hinted));
        Assert.False(Assert.Single(resolve.Candidates, row => row.ItemId == "300").CanRegisterDirectly);
    });

    [Fact]
    public Task 対象が2件以上なら_行の登録ボタンに件数を入れる() => TestApp.Run(async app =>
    {
        var first = app.NewFile(@"dl\a.zip");
        var second = app.NewFile(@"dl\b.zip");
        var (_, resolve) = await OpenAsync(app, Unresolved(first), Unresolved(second));

        foreach (var row in resolve.Files)
        {
            row.IsSelected = true;
        }

        Assert.Equal("2 件を登録", resolve.CandidateRegisterText);
    });
}

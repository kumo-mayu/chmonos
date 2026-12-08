using Chmonos.App.Services;
using Chmonos.App.Tests.Support;

namespace Chmonos.App.Tests;

/// <summary>画面を出さない起動の片付けの係（IdleCompactor）を、閉じる途中で触っても例外にしない（Gemini レビュー件2）。</summary>
public sealed class IdleCompactorTests
{
    [Fact]
    public void 破棄した後に合図が来ても例外にしない()
    {
        var compactor = new IdleCompactor();
        compactor.Dispose();

        compactor.Note();
        compactor.NoteAfter(TimeSpan.FromSeconds(1));
        compactor.SetWindowShown(true);
        compactor.SetWindowShown(false);
        compactor.Dispose();
    }

    [Fact]
    public Task 窓を隠したまま片付けの係を外した後に_APIを止めても例外にしない() => TestApp.Run(async app =>
    {
        await app.StartAsync();
        var compactor = IdleCompactor.Watch(app.Services);
        compactor.SetWindowShown(false);
        compactor.Dispose();

        await app.Services.Api.StopAsync();
    });

    [Fact]
    public Task 片付けの係を外すと_APIの知らせを聞かなくなる() => TestApp.Run(async app =>
    {
        await app.StartAsync();
        var before = app.Services.Api.StateChangedListenerCount;
        var compactor = IdleCompactor.Watch(app.Services);
        Assert.Equal(before + 1, app.Services.Api.StateChangedListenerCount);

        compactor.Dispose();

        Assert.Equal(before, app.Services.Api.StateChangedListenerCount);
    });
}

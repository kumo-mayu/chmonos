using Chmonos.Api;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// 許しの窓の名前空間の知らせ（docs/spec/local-api-extensions.md「名前空間の取り合い」）：どの求めでも名前空間を出し、
/// exe の場所が変わった同じソフトには前後を並べ、取り消した後の情報が残る名前空間には前の持ち主と件数を出す。名前・パスは作り物
/// </summary>
public sealed class ApiApprovalNamespaceTests
{
    private const string ExeA = @"C:\作り物\道具\Tool.exe";
    private const string ExeB = @"D:\作り物\道具2\Tool.exe";

    private static ApiClientRequestInfo Request(string? exe, string? origin, NamespaceClaimState? claim, int entries = 0)
        => new("作り物の道具", exe, origin, [ApiScopes.Extensions], Replaces: false, Namespace: "outfit-checker", Claim: claim, NamespaceEntries: entries);

    [Fact]
    public void 普通の求めでも名前空間を出し_知らせは出さない()
    {
        var model = new ApiClientApprovalViewModel(Request(ExeA, null, NamespaceClaimState.Free));

        Assert.Equal(("outfit-checker", true), (model.Namespace, model.HasNamespace));
        Assert.False(model.IsMoved);
        Assert.False(model.IsLeft);
        Assert.False(new ApiClientApprovalViewModel(new ApiClientRequestInfo("作り物の道具", ExeA, null, [], Replaces: false)).HasNamespace);
    }

    [Fact]
    public void exeの場所が変わった同じソフトは_前後のexeを並べる()
    {
        var model = new ApiClientApprovalViewModel(Request(ExeB, null, new NamespaceClaimState(
            NamespaceClaim.Moved, new ApiClientRowStamp("row", "extensions"), new ApiNamespaceOwner { Namespace = "outfit-checker", Name = "作り物の道具", ExePath = ExeA })));

        Assert.True(model.IsMoved);
        Assert.Equal("前に許可した時と実行ファイルの場所が違います。", model.MovedText);
        Assert.Equal(("前の実行ファイル", ExeA, "今の実行ファイル", ExeB), (model.MovedBeforeLabel, model.MovedBefore, model.MovedAfterLabel, model.MovedAfter));
    }

    [Fact]
    public void ブラウザのページはオリジンを並べ_オリジンが同じならexeを並べる()
    {
        var owner = new ApiNamespaceOwner { Namespace = "outfit-checker", Name = "作り物の道具", ExePath = ExeA, Origin = "http://localhost:5173" };
        var moved = new NamespaceClaimState(NamespaceClaim.Moved, new ApiClientRowStamp("row", "extensions"), owner);

        var byOrigin = new ApiClientApprovalViewModel(Request(ExeA, "http://localhost:5174", moved));
        Assert.Equal(("前のオリジン", "http://localhost:5173", "http://localhost:5174"), (byOrigin.MovedBeforeLabel, byOrigin.MovedBefore, byOrigin.MovedAfter));
        Assert.Equal("前に許可した時とオリジンが違います。", byOrigin.MovedText);

        var byExe = new ApiClientApprovalViewModel(Request(ExeB, "http://localhost:5173", moved));
        Assert.Equal(("前の実行ファイル", ExeA, ExeB), (byExe.MovedBeforeLabel, byExe.MovedBefore, byExe.MovedAfter));
    }

    [Fact]
    public void exeが引けなければ_違うとも言わず確かめられないと知らせる()
    {
        var claim = new NamespaceClaimState(
            NamespaceClaim.Moved, new ApiClientRowStamp("row", "extensions"), new ApiNamespaceOwner { Namespace = "outfit-checker", Name = "作り物の道具" });
        var model = new ApiClientApprovalViewModel(Request(null, null, claim));

        Assert.Equal("前に許可したソフトと同じか確かめられません。", model.MovedText);
        Assert.Equal(("確かめられませんでした", "確かめられませんでした"), (model.MovedBefore, model.MovedAfter));

        // 同じ行の置き換えでもあるが、前のトークンの文は知らせの段だけに出す
        Assert.False(new ApiClientApprovalViewModel(Request(null, null, claim) with { Replaces = true }).Replaces);
    }

    [Fact]
    public void 取り消した後の情報が残る名前空間は_前の持ち主と取り消した日と件数を出す()
    {
        // 正午にしておき、試験を走らせる PC の時間帯で日付がずれないように
        var released = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
        var model = new ApiClientApprovalViewModel(Request(ExeB, null, new NamespaceClaimState(
            NamespaceClaim.Left, Owner: new ApiNamespaceOwner { Namespace = "outfit-checker", Name = "前の作り物", ExePath = ExeA, ReleasedAt = released }), entries: 1234));

        Assert.True(model.IsLeft);
        Assert.True(model.HasPreviousOwner);
        Assert.Equal(("前の作り物", ExeA), (model.PreviousName, model.PreviousPlace));
        Assert.Equal($"許可を取り消した日：{released.ToLocalTime():yyyy/MM/dd}", model.PreviousReleasedText);
        Assert.Equal("情報 1,234 件", model.LeftEntriesText);
    }

    [Fact]
    public void 前の持ち主の記録が無ければ_確かめられないと出す()
    {
        var model = new ApiClientApprovalViewModel(Request(ExeB, null, new NamespaceClaimState(NamespaceClaim.Left), entries: 3));

        Assert.True(model.IsLeft);
        Assert.False(model.HasPreviousOwner);
        Assert.False(model.HasPreviousReleased);
        Assert.Equal("情報 3 件", model.LeftEntriesText);
    }

    [Fact]
    public void ブラウザの前の持ち主はオリジンを出す()
    {
        var model = new ApiClientApprovalViewModel(Request(ExeB, null, new NamespaceClaimState(
            NamespaceClaim.Left, Owner: new ApiNamespaceOwner { Namespace = "outfit-checker", Name = "前のページ", ExePath = ExeA, Origin = "http://localhost:5173" })));

        Assert.Equal("http://localhost:5173", model.PreviousPlace);
    }
}

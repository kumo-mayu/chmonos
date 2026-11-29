using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.Core.Tests;

/// <summary>
/// 名前空間の持ち主の記録（api-clients.json の namespaceOwners。docs/spec/local-api-extensions.md「許しを取り消した後の名前空間」）：
/// 許しの行から埋める・取り消しても残す・null を空として読む。名前・パス・名前空間は作り物
/// </summary>
public sealed class ApiNamespaceOwnersTests : IDisposable
{
    private static readonly DateTimeOffset Granted = new(2026, 11, 29, 9, 0, 0, TimeSpan.FromHours(9));
    private static readonly DateTimeOffset Later = Granted.AddHours(1);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-core-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static ApiClientRecord Row(string id, string? ns, string? exe = @"C:\作り物\Tool.exe", string? origin = null) => new()
    {
        Id = id, Name = "作り物の道具" + id, ExePath = exe, Origin = origin, TokenHash = "hash-" + id, Namespace = ns, GrantedAt = Granted,
    };

    [Fact]
    public void 記録の欄が無い控えでも_許しの行の名前空間を持ち主として読む()
    {
        var list = new ApiClientList { Clients = [Row("a", "Outfit-Checker"), Row("b", null)], NamespaceOwners = null! };

        var owner = Assert.Single(ApiNamespaceOwners.Effective(list));

        Assert.Equal(("outfit-checker", "作り物の道具a", @"C:\作り物\Tool.exe", (DateTimeOffset?)null), (owner.Namespace, owner.Name, owner.ExePath, owner.ReleasedAt));
    }

    [Fact]
    public void 行を消すと_記録に取り消した日時を付けて残す()
    {
        var before = new ApiClientList { Clients = [Row("a", "outfit-checker")] };

        var after = ApiNamespaceOwners.Track(before, before with { Clients = [] }, Later);

        var owner = Assert.Single(after.NamespaceOwners);
        Assert.Equal(("outfit-checker", @"C:\作り物\Tool.exe", Granted, (DateTimeOffset?)Later), (owner.Namespace, owner.ExePath, owner.GrantedAt, owner.ReleasedAt));
    }

    [Fact]
    public void 取り消した後に同じ名前空間で許すと_新しい行が持ち主になる()
    {
        var released = ApiNamespaceOwners.Track(new ApiClientList { Clients = [Row("a", "outfit-checker")] }, new ApiClientList(), Later);
        var again = Row("c", "outfit-checker", exe: @"C:\作り物\新しい\Tool.exe") with { GrantedAt = Later.AddHours(1) };

        var after = ApiNamespaceOwners.Track(released, released with { Clients = [again] }, Later.AddHours(1));

        var owner = Assert.Single(after.NamespaceOwners);
        Assert.Equal((@"C:\作り物\新しい\Tool.exe", (DateTimeOffset?)null), (owner.ExePath, owner.ReleasedAt));
    }

    [Fact]
    public void 取り消した日時は2回目の書き込みで動かさない()
    {
        var released = ApiNamespaceOwners.Track(new ApiClientList { Clients = [Row("a", "outfit-checker")] }, new ApiClientList(), Later);

        var after = ApiNamespaceOwners.Track(released, released with { RefusalLimit = 5 }, Later.AddDays(1));

        Assert.Equal(Later, Assert.Single(after.NamespaceOwners).ReleasedAt);
    }

    [Theory]
    [InlineData(@"C:\作り物\Tool.exe", null, true)]
    [InlineData(@"c:\作り物\tool.EXE", null, true)]
    [InlineData(@"C:\作り物\別\Tool.exe", null, false)]
    [InlineData(null, null, false)]
    [InlineData(@"C:\作り物\Tool.exe", "http://localhost:5173", false)]
    public void 同じソフトかはexeで決め_引けなければ同じとみなさない(string? exe, string? origin, bool expected)
    {
        var owner = new ApiNamespaceOwner { Namespace = "outfit-checker", ExePath = @"C:\作り物\Tool.exe" };

        Assert.Equal(expected, owner.IsSameSoftware(exe, origin));
    }

    [Theory]
    [InlineData(@"C:\作り物\Browser.exe", "http://localhost:5173", true)]
    [InlineData(@"C:\作り物\別のBrowser.exe", "http://LOCALHOST:5173", true)]
    [InlineData(@"C:\作り物\Browser.exe", "http://localhost:8080", false)]
    [InlineData(@"C:\作り物\Browser.exe", null, false)]
    public void ブラウザからはオリジンで決める(string? exe, string? origin, bool expected)
    {
        var owner = new ApiNamespaceOwner { Namespace = "outfit-checker", ExePath = @"C:\作り物\Browser.exe", Origin = "http://localhost:5173" };

        Assert.Equal(expected, owner.IsSameSoftware(exe, origin));
    }

    [Fact]
    public async Task 設定の画面の取り消しの命令でも_記録の欄が無い控えの行から埋めて残す()
    {
        var store = new DataStore(new AppPaths(_root));
        Directory.CreateDirectory(_root);

        // 記録の欄を書く前の控え（欄そのものが無い）
        File.WriteAllText(store.Paths.ApiClientsFile, """
            { "version": 1, "clients": [ { "id": "a", "name": "作り物の道具a", "exePath": "C:\\作り物\\Tool.exe", "origin": null,
              "scopes": ["extensions"], "tokenHash": "hash-a", "grantedAt": "2026-11-29T09:00:00+09:00", "namespace": "outfit-checker" } ] }
            """);
        var handler = new CommandHandler(null!, null!) { ApiClients = store.ApiClients };

        await handler.ExecuteAsync(new UiCommand.ChangeApiClients(list => list with { Clients = [] }));

        var owner = Assert.Single(store.ApiClients.Load().NamespaceOwners);
        Assert.Equal(("outfit-checker", "作り物の道具a", @"C:\作り物\Tool.exe"), (owner.Namespace, owner.Name, owner.ExePath));
        Assert.NotNull(owner.ReleasedAt);
    }

    [Fact]
    public async Task 記録がnullの控えも_空として受けて書ける()
    {
        var store = new DataStore(new AppPaths(_root));
        Directory.CreateDirectory(_root);
        File.WriteAllText(store.Paths.ApiClientsFile, """{ "version": 1, "clients": [], "namespaceOwners": null }""");
        var handler = new CommandHandler(null!, null!) { ApiClients = store.ApiClients };

        await handler.ExecuteAsync(new UiCommand.ChangeApiClients(list => list with { RefusalLimit = 5 }));

        Assert.Empty(store.ApiClients.Load().NamespaceOwners);
        Assert.Contains("\"namespaceOwners\": []", File.ReadAllText(store.Paths.ApiClientsFile));
    }
}

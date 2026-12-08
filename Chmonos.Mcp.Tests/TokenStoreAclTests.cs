using Chmonos.Core.Storage;

namespace Chmonos.Mcp.Tests;

/// <summary>トークンの控え（mcp-tokens.json）は、置き場を変えられるので api.json と同じく本人だけが読める ACL で書く。</summary>
public sealed class TokenStoreAclTests : IAsyncLifetime
{
    private readonly McpHarness _harness = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public void 控えは本人だけが読めるACLで書き_同じユーザーは読める()
    {
        var tokens = new TokenStore(_harness.TokenFile);
        tokens.Save("C:/synthetic/library", "synthetic-client", "synthetic-token", DateTimeOffset.UnixEpoch);

        Assert.True(OwnerOnlyFile.IsRestricted(_harness.TokenFile));
        Assert.Equal("synthetic-token", tokens.Get("C:/synthetic/library", "synthetic-client"));

        // 書き直しても付いたまま（一時ファイルからの置き換え）
        tokens.Save("C:/synthetic/library", "synthetic-client", "synthetic-token-2", DateTimeOffset.UnixEpoch);
        Assert.True(OwnerOnlyFile.IsRestricted(_harness.TokenFile));
        Assert.Equal("synthetic-token-2", tokens.Get("C:/synthetic/library", "synthetic-client"));
    }
}

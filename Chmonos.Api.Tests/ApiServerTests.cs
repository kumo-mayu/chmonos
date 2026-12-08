using System.Net;
using System.Net.Sockets;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.Api.Tests;

/// <summary>アプリと同じプロセスで API を始める・止める（ApiServer）。名前・ID は作り物。</summary>
public sealed class ApiServerTests : IDisposable
{
    private readonly AppPaths _paths = new(Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N")));

    public void Dispose()
    {
        try
        {
            if (File.Exists(_paths.ApiFile))
            {
                File.SetAttributes(_paths.ApiFile, FileAttributes.Normal);
            }

            Directory.Delete(_paths.Root, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>
    /// 待ち受けを始めた後に api.json を書けなかったら、待ち受けを止めてポートを放す（点検36：前は誰も持たない待ち受けが残り、
    /// オフにしても止まらず、古いトークンで答え続けた）
    /// </summary>
    [Fact]
    public async Task 記録を書けなければ_待ち受けを止めてポートを放す()
    {
        var store = new DataStore(_paths);
        await store.Items.SaveAsync(new ItemRecord { Id = "9600301", Booth = new BoothBlock { Name = "作り物の靴" } });
        var port = FreePort();
        JsonStore.Write(_paths.ApiSettingsFile, new ApiSettings { Enabled = true, Port = port });

        // 読めるが置き換えられない api.json（書き込みは置き換えで行う）
        JsonStore.Write(_paths.ApiFile, new ApiEndpointRecord { Port = port, Token = "old-token" });
        File.SetAttributes(_paths.ApiFile, FileAttributes.ReadOnly);

        var plugins = new PluginEventHub();
        await Assert.ThrowsAnyAsync<Exception>(() => ApiServer.StartAsync(store, plugins: plugins));

        // 始められなかった API の控えに、ソフトへの列がつながったまま残らない（残ると止まっているのに画面が出来事を作る。plan 44）
        Assert.False(plugins.IsAttached);

        var again = new TcpListener(IPAddress.Loopback, port);
        again.Start();
        again.Stop();
    }

    /// <summary>
    /// api.json はトークンを持つので、本人・SYSTEM・Administrators だけが読める ACL で書く（保存先がユーザーのフォルダの外でも別のユーザーに読ませない）。
    /// 同じユーザーの外の道具は今まで通り読める
    /// </summary>
    [Fact]
    public async Task api_jsonは本人だけが読めるACLで書く()
    {
        ApiServer.RenewToken(_paths);

        Assert.True(OwnerOnlyFile.IsRestricted(_paths.ApiFile));
        Assert.False(string.IsNullOrEmpty(JsonStore.Read<ApiEndpointRecord>(_paths.ApiFile)!.Token));

        // 始めた時の書き直しでも同じ
        var store = new DataStore(_paths);
        JsonStore.Write(_paths.ApiSettingsFile, new ApiSettings { Enabled = true, Port = FreePort() });
        await using (await ApiServer.StartAsync(store))
        {
            Assert.True(OwnerOnlyFile.IsRestricted(_paths.ApiFile));
        }

        // 止まった印を書いた後も
        Assert.True(OwnerOnlyFile.IsRestricted(_paths.ApiFile));
    }
}

using System.IO;
using Chmonos.App.Services;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>前の版が権限を付けずに書いた api.json を、API がオフのままでも起動の時に本人だけの権限へ直す。</summary>
public sealed class ApiRunnerOwnerOnlyTests : IDisposable
{
    private readonly AppPaths _paths = new(Path.Combine(Path.GetTempPath(), "chmonos-apirunner-acl-tests", Guid.NewGuid().ToString("N")));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_paths.Root, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    [Fact]
    public async Task APIがオフでも_前の版の権限の無いapi_jsonを起動の時に直す()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Directory.CreateDirectory(_paths.Root);

        // 前の版と同じく、権限を付けずに書く（フォルダの権限を引き継ぐ）
        JsonStore.Write(_paths.ApiFile, new ApiEndpointRecord { Port = 1, Token = "old-token" });
        JsonStore.Write(_paths.ApiSettingsFile, new ApiSettings { Enabled = false });
        Assert.False(OwnerOnlyFile.IsRestricted(_paths.ApiFile));

        var runner = new ApiRunner(new DataStore(_paths));
        await runner.ApplyAsync();

        Assert.True(OwnerOnlyFile.IsRestricted(_paths.ApiFile));
        Assert.Equal("old-token", JsonStore.Read<ApiEndpointRecord>(_paths.ApiFile)!.Token);
    }
}

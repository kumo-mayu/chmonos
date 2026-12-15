using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// 起動の控え（docs/spec/plugin-launch.md）：許した時に exe の場所と指紋を行へ控える・起動できない行は launch: unavailable・
/// 同じ場所の exe からの送り直しで指紋を黙って新しくする・違う exe や起動の足しは窓・やめたら外す・押した時の確かめ（同じ・違う・無い）。
/// exe は一時ファイルの作り物（起動はしない。プロセスを動かさない）
/// </summary>
public sealed class ApiClientLaunchTests : IAsyncLifetime
{
    private const string LegacyToken = "test-token-launch-0123456789";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private readonly Approvals _approvals = new();
    private readonly Owners _owners = new();
    private WebApplication? _app;
    private ApiState _state = null!;
    private DataStore _store = null!;
    private HttpClient _client = null!;
    private string _exe = null!;

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true });
        _exe = Path.Combine(_root, "道具", "Tool.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(_exe)!);
        await File.WriteAllTextAsync(_exe, "作り物の exe の1版");
        _owners.Exe = _exe;
        var handler = new CommandHandler(null!, null!) { ApiClients = _store.ApiClients, Extensions = _store.Extensions };
        var writes = new ApiWriteHooks((command, token) => handler.ExecuteAsync(command, cancellationToken: token), Approvals: _approvals);
        (_app, _state, _) = await ApiHost.BuildAsync(new ApiHostOptions(
            _root, 0, LegacyToken, [], Clock: () => new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.FromHours(9)), Watch: false, Store: _store, Writes: writes, Owners: _owners));
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{new Uri(_app.Urls.Single()).Port}") };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task 許すと_起動を接続の_exe_と指紋で控え_押した時の確かめが通る()
    {
        var (token, answer) = await GrantAsync(ManifestOf("--serve"));

        Assert.Equal(PluginLaunches.Enabled, answer.GetProperty("launch").GetString());
        var launch = Row().Launch!;
        Assert.Equal(_exe, launch.ExePath);
        Assert.Equal(["--serve"], launch.Args);
        Assert.Equal(PluginLaunches.FingerprintOf(_exe)!.Sha256, launch.ExeSha256);
        Assert.Equal(new FileInfo(_exe).Length, launch.ExeSize);

        var verdict = PluginLaunches.Verify(Row());
        Assert.Equal(PluginLaunchCheck.Ok, verdict.Check);
        Assert.Equal(PluginLaunches.Enabled, (await GetManifestAsync(token)).GetProperty("launch").GetString());
        Assert.Equal(_exe, verdict.Target!.ExePath);
        Assert.Equal(Path.GetDirectoryName(_exe), verdict.Target.WorkingDirectory);
    }

    [Fact]
    public async Task exe_を引けない行は起動を控えず_答えに_unavailable()
    {
        _owners.Exe = null;
        var (_, answer) = await GrantAsync(ManifestOf("--serve"));

        Assert.Equal(PluginLaunches.Unavailable, answer.GetProperty("launch").GetString());
        Assert.Null(Row().Launch);
        Assert.Equal(PluginLaunchCheck.Unavailable, PluginLaunches.Verify(Row()).Check);
    }

    [Fact]
    public async Task 同じ場所の_exe_からの送り直しは_窓を出さずに指紋を新しくする()
    {
        var (token, _) = await GrantAsync(ManifestOf("--serve"));
        await File.WriteAllTextAsync(_exe, "作り物の exe の2版（長さも違う）");

        // 更新した exe は、送り直すまで起動しない
        Assert.Equal(PluginLaunchCheck.Changed, PluginLaunches.Verify(Row()).Check);

        var (status, body) = await PutAsync(token, ManifestOf("--serve"));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("approved", body.GetProperty("state").GetString());
        Assert.Equal(0, _approvals.Pending);
        Assert.Equal(PluginLaunches.FingerprintOf(_exe)!.Sha256, Row().Launch!.ExeSha256);
        Assert.Equal(PluginLaunchCheck.Ok, PluginLaunches.Verify(Row()).Check);
    }

    [Fact]
    public async Task 行の_exe_と違う場所からの送り直しは_otherProgram_で断り_起動の控えも前のまま()
    {
        // ソフトを更新して置き場所が変わった時も、別のソフトと同じく断る（SDK が求め直し、新しい行として窓で聞く。ユーザ判断 2026-12-15）
        var (token, _) = await GrantAsync(ManifestOf("--serve"));
        var before = JsonSerializer.Serialize(Row() with { LastUsedAt = null, LastPolledAt = null });
        var moved = Path.Combine(_root, "新しい場所", "Tool.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        await File.WriteAllTextAsync(moved, "作り物の exe の別の場所");
        _owners.Exe = moved;

        var (status, body) = await PutAsync(token, ManifestOf("--serve"));

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("otherProgram", body.GetProperty("code").GetString());
        Assert.Equal(0, _approvals.Pending);
        Assert.Equal(before, JsonSerializer.Serialize(Row() with { LastUsedAt = null, LastPolledAt = null }));
    }

    [Fact]
    public async Task 行の_exe_が分からない行で_違う場所の_exe_からの送り直しは窓で聞き_許すと起動の_exe_だけを替える()
    {
        // 起動の exe だけが変わる比べは、行の exe で断らない行（exe を引けずに許した行）でだけ起きる
        var (token, _) = await GrantAsync(ManifestOf("--serve"));
        await ForgetRowExeAsync();
        var moved = Path.Combine(_root, "新しい場所", "Tool.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        await File.WriteAllTextAsync(moved, "作り物の exe の別の場所");
        _owners.Exe = moved;

        var (status, _) = await PutAsync(token, ManifestOf("--serve"));
        Assert.Equal(HttpStatusCode.Accepted, status);
        var asked = await _approvals.NextAsync();
        Assert.True(asked.Info.Change!.ExeChanged);
        Assert.Equal(_exe, asked.Info.Change.ExeBefore);
        Assert.Equal(moved, asked.Info.Change.ExeAfter);

        // 許すまでは前の exe のまま
        Assert.Equal(_exe, Row().Launch!.ExePath);
        asked.Answer(new ApiClientDecision(true, []));
        await WaitUntilAsync(() => Row().Launch?.ExePath == moved);

        Assert.Equal(PluginLaunches.FingerprintOf(moved)!.Sha256, Row().Launch!.ExeSha256);

        // 行の exe（同じソフトかの見分け）は動かさない
        Assert.Null(Row().ExePath);
    }

    [Fact]
    public async Task 起動を足した送り直しは窓で聞き_拒否なら控えない()
    {
        var (token, _) = await GrantAsync(ManifestOf(null));
        Assert.Null(Row().Launch);

        var (status, _) = await PutAsync(token, ManifestOf("--serve"));
        Assert.Equal(HttpStatusCode.Accepted, status);
        var asked = await _approvals.NextAsync();
        Assert.True(asked.Info.Change!.LaunchChanged);
        Assert.False(asked.Info.Change.ExeChanged);
        asked.Answer(new ApiClientDecision(false, []));
        await WaitStateAsync(token, "denied");

        Assert.Null(Row().Launch);
    }

    [Fact]
    public async Task 引数を変えた送り直しは窓で聞き_許すと控え直す()
    {
        var (token, _) = await GrantAsync(ManifestOf("--serve"));

        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, ManifestOf("--other"))).Status);
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, []));
        await WaitStateAsync(token, "approved");

        Assert.Equal(["--other"], Row().Launch!.Args);
    }

    [Fact]
    public async Task 起動をやめた送り直しは聞かずに外す()
    {
        var (token, _) = await GrantAsync(ManifestOf("--serve"));

        var (status, _) = await PutAsync(token, ManifestOf(null));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0, _approvals.Pending);
        Assert.Null(Row().Launch);
    }

    [Fact]
    public async Task 送り直しの接続で_exe_を引けなければ_unavailable_を添え_控えは前のまま()
    {
        var (token, _) = await GrantAsync(ManifestOf("--serve"));
        var before = JsonSerializer.Serialize(Row().Launch);
        _owners.Exe = null;

        var (status, body) = await PutAsync(token, ManifestOf("--serve"));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(PluginLaunches.Unavailable, body.GetProperty("launch").GetString());
        Assert.Equal(before, JsonSerializer.Serialize(Row().Launch));
    }

    /// <summary>
    /// 行の exe を分からない（null）にする（許可を求めた接続の exe を引けなかった行と同じ）。起動の exe は残す。
    /// 行の exe と違う接続の送り直しは otherProgram で断るので、起動の exe だけが変わる比べはこの行で確かめる
    /// </summary>
    private async Task ForgetRowExeAsync()
    {
        var handler = new CommandHandler(null!, null!) { ApiClients = _store.ApiClients };
        await handler.ExecuteAsync(new UiCommand.ChangeApiClients(list => list with
        {
            Clients = list.Clients.Select(client => client with { ExePath = null }).ToList(),
        }));
        _state.Clients.Reload();
        Assert.Null(Row().ExePath);
    }

    /// <summary>設定の［起動を外す］と同じ印を、控えへ書いて読み直す（<see cref="UiCommand.ChangeApiClients"/>）。</summary>
    private async Task RemoveLaunchAsync()
    {
        var handler = new CommandHandler(null!, null!) { ApiClients = _store.ApiClients };
        await handler.ExecuteAsync(new UiCommand.ChangeApiClients(list => list with
        {
            Clients = list.Clients.Select(client => client with { LaunchRemoved = true }).ToList(),
        }));
        _state.Clients.Reload();
    }

    [Fact]
    public async Task 起動を外した行は起動しないが_控えは残り_同じ形の送り直しでは窓を出さず印も戻らない()
    {
        var (token, _) = await GrantAsync(ManifestOf("--serve"));
        await RemoveLaunchAsync();

        Assert.True(Row().LaunchRemoved);
        Assert.NotNull(Row().Launch);
        Assert.False(PluginLaunches.IsAllowed(Row()));
        Assert.Equal(PluginLaunchCheck.Unavailable, PluginLaunches.Verify(Row()).Check);

        // ソフトを更新して送り直しても（指紋は新しくなる）聞かず、外したままにする
        await File.WriteAllTextAsync(_exe, "作り物の exe の2版（長さも違う）");
        var (status, body) = await PutAsync(token, ManifestOf("--serve"));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0, _approvals.Pending);
        Assert.True(Row().LaunchRemoved);

        // 外された事をソフトが答えで知れる（前は何も返さず、起動が効くと取り違えた。2026-12-01）
        Assert.Equal(PluginLaunches.Removed, body.GetProperty("launch").GetString());
        Assert.Equal(PluginLaunches.Removed, (await GetManifestAsync(token)).GetProperty("launch").GetString());
        Assert.False(PluginLaunches.IsAllowed(Row()));
        Assert.Equal(PluginLaunches.FingerprintOf(_exe)!.Sha256, Row().Launch!.ExeSha256);
    }

    [Fact]
    public async Task 起動を外した行の_引数を変えた送り直しは窓で聞き_許すと印を消し_拒否なら残す()
    {
        var (token, _) = await GrantAsync(ManifestOf("--serve"));
        await RemoveLaunchAsync();

        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, ManifestOf("--other"))).Status);
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(false, []));
        await WaitStateAsync(token, "denied");
        Assert.True(Row().LaunchRemoved);
        Assert.Equal(["--serve"], Row().Launch!.Args);

        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, ManifestOf("--other"))).Status);
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, []));
        await WaitStateAsync(token, "approved");

        Assert.False(Row().LaunchRemoved);
        Assert.Equal(["--other"], Row().Launch!.Args);
        Assert.True(PluginLaunches.IsAllowed(Row()));
    }

    [Fact]
    public async Task 起動を外した行の_exe_が違う送り直しも窓で聞く()
    {
        var (token, _) = await GrantAsync(ManifestOf("--serve"));
        await RemoveLaunchAsync();
        await ForgetRowExeAsync();
        var moved = Path.Combine(_root, "新しい場所", "Tool.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        await File.WriteAllTextAsync(moved, "作り物の exe の別の場所");
        _owners.Exe = moved;

        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, ManifestOf("--serve"))).Status);
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, []));
        await WaitUntilAsync(() => Row().Launch?.ExePath == moved);

        Assert.False(Row().LaunchRemoved);
    }

    [Fact]
    public async Task 起動をやめた送り直しは印も消す()
    {
        var (token, _) = await GrantAsync(ManifestOf("--serve"));
        await RemoveLaunchAsync();

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(token, ManifestOf(null))).Status);

        Assert.Null(Row().Launch);
        Assert.False(Row().LaunchRemoved);
    }

    [Fact]
    public void 起動を外していない行は_印を書き出さない()
    {
        var row = new ApiClientRecord { Id = "tool", Name = "作り物の道具", Launch = PluginLaunches.RecordOf(_exe, [], PluginLaunches.FingerprintOf(_exe)) };

        Assert.DoesNotContain("aunchRemoved", JsonSerializer.Serialize(new ApiClientList { Clients = [row] }, JsonStore.Options));
        Assert.Contains("\"launchRemoved\": true", JsonSerializer.Serialize(new ApiClientList { Clients = [row with { LaunchRemoved = true }] }, JsonStore.Options));
    }

    [Fact]
    public void 押した時の確かめ_無い_違う_確かめられない行は起動しない()
    {
        var fingerprint = PluginLaunches.FingerprintOf(_exe)!;
        var row = new ApiClientRecord { Id = "tool", Name = "作り物の道具", Launch = PluginLaunches.RecordOf(_exe, [], fingerprint) };

        Assert.Equal(PluginLaunchCheck.Ok, PluginLaunches.Verify(row).Check);
        Assert.Equal(PluginLaunchCheck.Changed, PluginLaunches.Verify(row, _ => fingerprint with { Sha256 = new string('0', 64) }).Check);
        Assert.Equal(PluginLaunchCheck.Changed, PluginLaunches.Verify(row, _ => fingerprint with { Size = fingerprint.Size + 1 }).Check);
        Assert.Equal(PluginLaunchCheck.Unavailable, PluginLaunches.Verify(row with { Launch = row.Launch! with { ExeSha256 = string.Empty } }).Check);
        Assert.Equal(PluginLaunchCheck.Unavailable, PluginLaunches.Verify(row with { Origin = "http://localhost:5173" }).Check);
        Assert.Equal(PluginLaunchCheck.Unavailable, PluginLaunches.Verify(row with { Launch = row.Launch! with { ExePath = @"\\作り物\共有\Tool.exe" } }).Check);
        Assert.Equal(PluginLaunchCheck.Unavailable, PluginLaunches.Verify(row with { Launch = null }).Check);

        File.Delete(_exe);
        Assert.Equal(PluginLaunchCheck.Missing, PluginLaunches.Verify(row).Check);
    }

    private static string ManifestOf(string? arg)
        => $$"""
            { "manifestVersion": 1, "name": "作り物の道具", "version": "0.5.0", "scopes": []
              {{(arg is null ? "" : $$""", "launch": { "args": [{{JsonSerializer.Serialize(arg)}}] }""")}} }
            """;

    private ApiClientRecord Row() => Assert.Single(_store.ApiClients.Load().Clients);

    /// <summary>初回の口で許しを求めて許し、トークンと結果の答えを受け取る。</summary>
    private async Task<(string Token, JsonElement Answer)> GrantAsync(string manifest)
    {
        using var request = await _client.PostAsync("/v1/clients/request",
            new StringContent($$"""{ "manifest": {{manifest}} }""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        var requestId = (await JsonOf(request)).GetProperty("requestId").GetString();
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, []));

        using var result = await _client.PostAsync("/v1/clients/request/result",
            new StringContent(JsonSerializer.Serialize(new { requestId, wait = 5 }), Encoding.UTF8, "application/json"));
        var answer = await JsonOf(result);
        await WaitUntilAsync(() => _state.Clients.All.Count == 1);
        return (answer.GetProperty("token").GetString()!, answer);
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> PutAsync(string token, string manifest)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, "/v1/clients/me/manifest") { Content = new StringContent("{\"manifest\":" + manifest + "}", Encoding.UTF8, "application/json") };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _client.SendAsync(message);
        return (response.StatusCode, await JsonOf(response));
    }

    private async Task<JsonElement> GetManifestAsync(string token)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, "/v1/clients/me/manifest");
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _client.SendAsync(message);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private async Task WaitStateAsync(string token, string state)
    {
        await WaitUntilAsync(() =>
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, "/v1/clients/me/manifest");
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = _client.Send(message);
            using var document = JsonDocument.Parse(response.Content.ReadAsStream());
            return document.RootElement.GetProperty("state").GetString() == state;
        });
    }

    private static async Task WaitUntilAsync(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            await Task.Delay(25);
        }

        Assert.True(done());
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private sealed class Owners : IConnectionOwners
    {
        public volatile string? Exe;

        public string? ExePathOf(int serverPort, int clientPort) => Exe;
    }

    /// <summary>作り物の聞く口：聞かれた物を並べ、試験が答えるまで待つ。</summary>
    private sealed class Approvals : IApiClientApprovals
    {
        private readonly System.Threading.Channels.Channel<Asked> _asked = System.Threading.Channels.Channel.CreateUnbounded<Asked>();

        public bool CanAsk => true;

        public int Pending => _asked.Reader.Count;

        public async Task<ApiClientDecision> AskAsync(ApiClientRequestInfo request, CancellationToken cancellationToken)
        {
            var asked = new Asked(request);
            await _asked.Writer.WriteAsync(asked, cancellationToken);
            return await asked.Decision.Task.WaitAsync(cancellationToken);
        }

        public async Task<Asked> NextAsync() => await _asked.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class Asked(ApiClientRequestInfo info)
    {
        public ApiClientRequestInfo Info { get; } = info;

        public TaskCompletionSource<ApiClientDecision> Decision { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Answer(ApiClientDecision decision) => Decision.SetResult(decision);
    }
}

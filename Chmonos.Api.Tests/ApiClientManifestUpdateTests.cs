using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Chmonos.Api.Tests;

/// <summary>
/// <c>PUT /v1/clients/me/manifest</c>（docs/spec/plugin-manifest.md「送り直しの口」）：比べの表の各行・混ざった変更・拒否で前のまま・
/// askedScopes（外した権限を聞き直さない・欄の無い前の行）・窓の間に行が変わったら書かない・錠の中の比べ直し・消している途中の欄。
/// 行はトークンの無い初回の口で作る（本物の流れのまま）。宣言は本物の <see cref="CommandHandler"/> で書く。名前・パスは作り物
/// </summary>
[Collection(nameof(StoreWriteGateCollection))]
public sealed class ApiClientManifestUpdateTests : IAsyncLifetime
{
    private const string LegacyToken = "test-token-manifest-put-0123456789";
    private const string Ns = "outfit-checker";
    private const string Exe = @"C:\作り物\道具\Tool.exe";

    private const string Fields = """[ { "key": "fitsWell", "label": "よく合う", "type": "bool", "editable": true } ]""";
    private const string Menu = """[ { "id": "preview", "label": "確認", "where": ["item"], "needs": ["name"] } ]""";
    private static readonly string[] AllScopes = [ApiScopes.Edit, ApiScopes.Watch];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
    private readonly Approvals _approvals = new();
    private readonly Owners _owners = new();
    private WebApplication? _app;
    private ApiState _state = null!;
    private DataStore _store = null!;
    private CommandHandler _handler = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _store = new DataStore(new AppPaths(_root));
        JsonStore.Write(_store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true });
        _handler = new CommandHandler(null!, null!) { ApiClients = _store.ApiClients, Extensions = _store.Extensions };
        var writes = new ApiWriteHooks((command, token) => _handler.ExecuteAsync(command, cancellationToken: token), Approvals: _approvals);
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
    public async Task 何も変わらない送り直しは_窓を出さず行も宣言も書かない()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        var before = RowText();
        var schemaTime = File.GetLastWriteTimeUtc(_store.Extensions.SchemaPath(Ns));

        var (status, body) = await PutAsync(token, ManifestOf(AllScopes));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("approved", body.GetProperty("state").GetString());
        Assert.Equal(0, _approvals.Pending);
        Assert.Equal(before, RowText());
        Assert.Equal(schemaTime, File.GetLastWriteTimeUtc(_store.Extensions.SchemaPath(Ns)));
    }

    [Fact]
    public async Task 行と違う_exe_からの送り直しは_otherProgram_で断り_何も書かず窓も出さない()
    {
        // 同じ名前の別のソフトが、控えのファイルから相手のトークンを読んで送った（減るだけの manifest でも書かない）
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        var before = RowText();
        var schemaTime = File.GetLastWriteTimeUtc(_store.Extensions.SchemaPath(Ns));
        _owners.Current = @"C:\作り物\別の道具\Other.exe";

        var (status, body) = await PutAsync(token, ManifestOf([ApiScopes.Edit], menu: "[]"));

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("otherProgram", body.GetProperty("code").GetString());
        Assert.Equal(0, _approvals.Pending);
        Assert.Equal(before, RowText());
        Assert.Equal(schemaTime, File.GetLastWriteTimeUtc(_store.Extensions.SchemaPath(Ns)));
    }

    [Fact]
    public async Task 置き場所が変わって_otherProgram_の後に求め直すと_名前空間を持つソフトは前の行を置き換え_前のトークンは使えなくなる()
    {
        // ソフトを更新して置き場所が変わった（SDK は 409 の後に求め直す）。名前空間の持ち主は同じ名前で exe が違う Moved として窓で聞く
        var old = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        _owners.Current = @"C:\作り物\新しい場所\Tool.exe";
        Assert.Equal(HttpStatusCode.Conflict, (await PutAsync(old, ManifestOf(AllScopes))).Status);

        var fresh = await GrantAsync(ManifestOf(AllScopes), AllScopes);

        var row = Assert.Single(_store.ApiClients.Load().Clients);
        Assert.Equal(@"C:\作り物\新しい場所\Tool.exe", row.ExePath);
        Assert.Equal(Ns, row.Namespace);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(fresh, ManifestOf(AllScopes))).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PutAsync(old, ManifestOf(AllScopes))).Status);
    }

    [Fact]
    public async Task 行と同じ_exe_なら大小文字が違っても今まで通り書く()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        _owners.Current = Exe.ToUpperInvariant();

        var (status, _) = await PutAsync(token, ManifestOf([ApiScopes.Edit], menu: "[]"));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal([ApiScopes.Edit], Assert.Single(_state.Clients.All).Scopes);
    }

    [Fact]
    public async Task 送り直しの接続の_exe_が分からない時は今まで通り書く()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        _owners.Current = null;

        var (status, _) = await PutAsync(token, ManifestOf([ApiScopes.Edit], menu: "[]"));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal([ApiScopes.Edit], Assert.Single(_state.Clients.All).Scopes);
    }

    [Fact]
    public async Task 行の_exe_が分からない時は今まで通り書く()
    {
        // 許可を求めた接続の exe を引けなかった行（行の exePath が null）
        _owners.Current = null;
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        Assert.Null(Assert.Single(_state.Clients.All).ExePath);
        _owners.Current = Exe;

        var (status, _) = await PutAsync(token, ManifestOf([ApiScopes.Edit], menu: "[]"));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal([ApiScopes.Edit], Assert.Single(_state.Clients.All).Scopes);
    }

    [Fact]
    public async Task 包まずに送った_manifest_は_初回と同じ形にするよう断り_何も書かない()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        var before = RowText();

        // 初回の口と同じく { "manifest": … } で包む（2026-12-01 に決めた）。前の形（包まない）は読まずに断る
        using var message = new HttpRequestMessage(HttpMethod.Put, "/v1/clients/me/manifest") { Content = new StringContent(ManifestOf(AllScopes), Encoding.UTF8, "application/json") };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _client.SendAsync(message);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalidRequest", document.RootElement.GetProperty("code").GetString());
        Assert.Equal(before, RowText());
        Assert.Equal(0, _approvals.Pending);
    }

    [Fact]
    public async Task 減るだけは聞かずに書く_権限を求めなくなった_項目が消えた()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);

        var (status, body) = await PutAsync(token, ManifestOf([ApiScopes.Edit], menu: "[]"));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0, _approvals.Pending);
        var row = Assert.Single(_state.Clients.All);
        Assert.Equal([ApiScopes.Edit], row.Scopes);
        Assert.Equal([ApiScopes.Edit], row.AskedScopes);
        Assert.Null(row.Menu);
        Assert.Empty(body.GetProperty("menu").EnumerateArray());
    }

    /// <summary>
    /// 門の前で待たせるとソフトの時間切れになるので、待てば済むと分かる答えを返す（何も変わらない送り直しも門を通る）
    /// </summary>
    [Theory]
    [InlineData("fields")]
    [InlineData("less")]
    [InlineData("same")]
    public async Task 保存先を運んでいる間の送り直しは_待たせずに503で断る(string kind)
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        var changed = kind switch
        {
            "fields" => ManifestOf(AllScopes, fields: """[ { "key": "note", "label": "ひとこと", "type": "text" } ]"""),
            "less" => ManifestOf([ApiScopes.Edit], menu: "[]"),
            _ => ManifestOf(AllScopes),
        };
        var before = RowText();

        using (await StoreWriteGate.HoldAsync())
        {
            using var refused = await SendPutAsync(token, changed).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
            Assert.Equal("5", refused.Headers.GetValues("Retry-After").Single());
            Assert.Equal("storeBusy", (await JsonOf(refused)).GetProperty("code").GetString());
        }

        Assert.Equal(before, RowText());
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(token, changed)).Status);
    }

    [Fact]
    public async Task 欄だけの変更は聞かずに宣言を書く()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        var fields = """[ { "key": "fitsWell", "label": "よく合う", "type": "bool" }, { "key": "note", "label": "ひとこと", "type": "text" } ]""";

        var (status, _) = await PutAsync(token, ManifestOf(AllScopes, fields: fields));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0, _approvals.Pending);
        Assert.Equal(["fitsWell", "note"], _store.Extensions.LoadSchema(Ns)!.Fields.Select(field => field.Key));
    }

    [Fact]
    public async Task 権限が増えたら_増えた種類だけを窓で聞き_許すと足す()
    {
        var token = await GrantAsync(ManifestOf([ApiScopes.Edit]), [ApiScopes.Edit]);

        var (status, body) = await PutAsync(token, ManifestOf(AllScopes));
        Assert.Equal(HttpStatusCode.Accepted, status);
        Assert.Equal("pending", body.GetProperty("state").GetString());
        var asked = await _approvals.NextAsync();

        // 窓には増えた種類だけ。前から許している種類は「許可済み」に回す
        Assert.Equal([ApiScopes.Watch], asked.Info.Scopes);
        Assert.Equal([ApiScopes.Watch], asked.Info.Change!.AddedScopes);
        Assert.Equal([ApiScopes.Edit], asked.Info.Change.KeptScopes);
        Assert.Null(asked.Info.Change.Menu);
        Assert.False(asked.Info.Replaces);
        Assert.Equal("pending", (await GetAsync(token)).GetProperty("state").GetString());

        asked.Answer(new ApiClientDecision(true, [ApiScopes.Watch]));
        var after = await WaitStateAsync(token, "approved");

        Assert.Equal(["read", .. AllScopes], after.GetProperty("scopes").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(AllScopes, Assert.Single(_state.Clients.All).Scopes);
    }

    [Fact]
    public async Task メニューの項目が増えたら窓で聞く()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        var menu = """[ { "id": "preview", "label": "確認", "where": ["item"], "needs": ["name"] }, { "id": "open", "label": "開く", "where": ["item"] } ]""";

        var (status, _) = await PutAsync(token, ManifestOf(AllScopes, menu: menu));

        Assert.Equal(HttpStatusCode.Accepted, status);
        var asked = await _approvals.NextAsync();
        Assert.Empty(asked.Info.Scopes);
        Assert.Equal("open", Assert.Single(asked.Info.Change!.Menu!.Added).Id);
        asked.Answer(new ApiClientDecision(true, []));
        await WaitStateAsync(token, "approved");
        Assert.Equal(2, Assert.Single(_state.Clients.All).Menu!.Count);
    }

    [Fact]
    public async Task 名前空間を変えたら窓で聞き_許すと前の名前空間は取り消した日時付きで残る()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);

        var (status, _) = await PutAsync(token, ManifestOf(AllScopes, ns: "outfit-checker2"));

        Assert.Equal(HttpStatusCode.Accepted, status);
        var asked = await _approvals.NextAsync();
        Assert.True(asked.Info.Change!.NamespaceChanged);
        Assert.Equal("outfit-checker2", asked.Info.Namespace);
        asked.Answer(new ApiClientDecision(true, []));
        await WaitStateAsync(token, "approved");

        Assert.Equal("outfit-checker2", Assert.Single(_state.Clients.All).Namespace);
        var list = _store.ApiClients.Load();
        Assert.NotNull(list.NamespaceOwners.Single(owner => owner.Namespace == Ns).ReleasedAt);
    }

    [Fact]
    public async Task 混ざった変更は_許すまで前の内容のまま_拒否なら前のまま()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        var before = RowText();
        var menu = """[ { "id": "open", "label": "開く", "where": ["item"] } ]""";

        // 見張りを求めなくなった（減る）・項目を入れ替えた（増える・消える）・欄を足した（聞かない）
        var fields = """[ { "key": "fitsWell", "label": "よく合う", "type": "bool" }, { "key": "note", "label": "ひとこと", "type": "text" } ]""";
        var (status, _) = await PutAsync(token, ManifestOf([ApiScopes.Edit], menu: menu, fields: fields));
        Assert.Equal(HttpStatusCode.Accepted, status);
        var asked = await _approvals.NextAsync();

        // 窓に出すのは増えた・変わった所だけ。窓の間は、減る所も欄も書かない
        Assert.Empty(asked.Info.Scopes);
        Assert.Equal("open", Assert.Single(asked.Info.Change!.Menu!.Added).Id);
        Assert.Equal(before, RowText());
        Assert.Single(_store.Extensions.LoadSchema(Ns)!.Fields);

        asked.Answer(ApiClientDecision.Refusal);
        await WaitStateAsync(token, "denied");

        var row = Assert.Single(_state.Clients.All);
        Assert.Equal(AllScopes, row.Scopes);
        Assert.Equal("preview", Assert.Single(row.Menu!).Id);
        Assert.Single(_store.Extensions.LoadSchema(Ns)!.Fields);

        // 拒否は許しの窓と同じく数える
        Assert.Equal(1, Assert.Single(_store.ApiClients.Load().Refusals).Count);
    }

    [Fact]
    public async Task 人が窓で外した権限は_同じ物を求め直されても聞き直さない()
    {
        // 初回の窓で見張りを外した
        var token = await GrantAsync(ManifestOf(AllScopes), [ApiScopes.Edit]);

        var (status, _) = await PutAsync(token, ManifestOf(AllScopes));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0, _approvals.Pending);
        Assert.Equal([ApiScopes.Edit], Assert.Single(_state.Clients.All).Scopes);
    }

    [Fact]
    public async Task 求めた種類の無い前の行は_許した種類を求められた種類とみなす()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);

        // 欄の無い前の行（askedScopes が空で、控えた印も無い）で、許しているのは tags と extensions
        await ChangeRowAsync(row => row with { Scopes = [ApiScopes.Edit], AskedScopes = [], AskedScopesRecorded = false });
        _state.Clients.Reload();

        // 許した種類と同じ物は聞かない
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(token, ManifestOf([ApiScopes.Edit]))).Status);
        Assert.Equal(0, _approvals.Pending);

        // 行は求めた種類を控えたので、もう一度空にしてから、見張りを足して送る：増えたのは見張りだけ
        await ChangeRowAsync(row => row with { AskedScopes = [], AskedScopesRecorded = false });
        _state.Clients.Reload();
        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, ManifestOf(AllScopes))).Status);
        var asked = await _approvals.NextAsync();
        Assert.Equal([ApiScopes.Watch], asked.Info.Scopes);
        asked.Answer(ApiClientDecision.Dismissed);
    }

    [Fact]
    public async Task 窓の間に行が変わったら書かない()
    {
        var token = await GrantAsync(ManifestOf([ApiScopes.Edit]), [ApiScopes.Edit]);
        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, ManifestOf(AllScopes))).Status);
        var asked = await _approvals.NextAsync();

        // 窓を出している間に、人が設定で項目を外した（索引は読み直さない：錠の中の照らし直しが拾う事を確かめる）
        await ChangeRowAsync(row => row with { Menu = null });
        asked.Answer(new ApiClientDecision(true, [ApiScopes.Watch]));
        await WaitStateAsync(token, "denied");

        var row = _store.ApiClients.Load().Clients.Single();
        Assert.Equal([ApiScopes.Edit], row.Scopes);
        Assert.Null(row.Menu);
    }

    [Fact]
    public async Task 聞かずに書く前に_錠の中で今の行と比べ直す()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);

        // 人が設定で項目を外した。索引は古いまま（前の項目がある）なので、索引で比べると「同じ」になり、外した項目を黙って戻す
        await ChangeRowAsync(row => row with { Menu = null });

        var (status, _) = await PutAsync(token, ManifestOf(AllScopes));

        Assert.Equal(HttpStatusCode.Accepted, status);
        var asked = await _approvals.NextAsync();
        Assert.Equal("preview", Assert.Single(asked.Info.Change!.Menu!.Added).Id);
        asked.Answer(ApiClientDecision.Dismissed);
    }

    [Fact]
    public async Task 消している途中の欄が残る送り直しは409()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        await _store.Extensions.ChangeSchemaAsync(Ns, current => current! with { Deleting = [new ExtensionFieldDeletion { Key = "fitsWell", OperationId = "op-1" }] });

        using var response = await SendPutAsync(token, ManifestOf(AllScopes));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await JsonOf(response);
        Assert.Equal("fieldBeingDeleted", problem.GetProperty("code").GetString());
        Assert.Equal("schema", problem.GetProperty("part").GetString());
        Assert.Equal(0, _approvals.Pending);
    }

    [Fact]
    public async Task 型を変えた欄は_ほかが増えていても窓を出さずに409()
    {
        var token = await GrantAsync(ManifestOf([ApiScopes.Edit]), [ApiScopes.Edit]);
        var before = RowText();

        using var response = await SendPutAsync(token, ManifestOf(AllScopes, fields: """[ { "key": "fitsWell", "label": "よく合う", "type": "number" } ]"""));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("fieldTypeChanged", (await JsonOf(response)).GetProperty("code").GetString());
        Assert.Equal(0, _approvals.Pending);
        Assert.Equal(before, RowText());
    }

    [Fact]
    public async Task 名前だけを変えた送り直しは窓で聞き_許すと行と持ち主の記録と宣言の名前が変わり_次は聞かない()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        Assert.Equal("作り物の道具", _store.Extensions.LoadSchema(Ns)!.Software);

        // schema の無い manifest でも宣言の名前は合わせる（宣言は残り、設定に名前で出る）
        var renamed = NoSchema(Renamed(ManifestOf(AllScopes)));
        Assert.DoesNotContain("schema", renamed, StringComparison.Ordinal);
        var (status, body) = await PutAsync(token, renamed);
        Assert.Equal(HttpStatusCode.Accepted, status);
        Assert.Equal("pending", body.GetProperty("state").GetString());
        var asked = await _approvals.NextAsync();

        // 窓の名前と拒否の数え方は許した時の名前。新しい名前は Change に載る
        Assert.Equal("作り物の道具", asked.Info.Name);
        Assert.True(asked.Info.Change!.NameChanged);
        Assert.Equal("作り物の道具", asked.Info.Change.NameBefore);
        Assert.Equal(NewName, asked.Info.Change.NameAfter);
        Assert.Empty(asked.Info.Scopes);
        Assert.Equal("作り物の道具", Assert.Single(_state.Clients.All).Name);

        asked.Answer(new ApiClientDecision(true, []));
        await WaitStateAsync(token, "approved");

        Assert.Equal(NewName, Assert.Single(_state.Clients.All).Name);
        Assert.Equal(NewName, _store.ApiClients.Load().NamespaceOwners.Single(owner => owner.Namespace == Ns).Name);
        Assert.Equal(NewName, _store.Extensions.LoadSchema(Ns)!.Software);

        // 新しい名前で同じ物を送り直しても聞かない（同じトークンのまま使える）
        var (again, againBody) = await PutAsync(token, renamed);
        Assert.Equal(HttpStatusCode.OK, again);
        Assert.Equal("approved", againBody.GetProperty("state").GetString());
        Assert.Equal(0, _approvals.Pending);
    }

    [Fact]
    public async Task 名前の変更を拒否したら前の名前のまま全部を保ち_拒否は前の名前で数える()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        var before = RowText();

        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, Renamed(ManifestOf(AllScopes)))).Status);
        (await _approvals.NextAsync()).Answer(ApiClientDecision.Refusal);
        await WaitStateAsync(token, "denied");

        Assert.Equal(before, RowText());
        Assert.Equal("作り物の道具", _store.Extensions.LoadSchema(Ns)!.Software);
        Assert.Equal("作り物の道具", _store.ApiClients.Load().NamespaceOwners.Single(owner => owner.Namespace == Ns).Name);
        var refusal = Assert.Single(_store.ApiClients.Load().Refusals);
        Assert.Equal(("作り物の道具", 1), (refusal.Name, refusal.Count));
    }

    [Fact]
    public async Task 名前と権限が一緒に変わったら1つの窓で聞き_許すと両方を書く()
    {
        var token = await GrantAsync(ManifestOf([ApiScopes.Edit]), [ApiScopes.Edit]);

        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, Renamed(ManifestOf(AllScopes)))).Status);
        var asked = await _approvals.NextAsync();
        Assert.True(asked.Info.Change!.NameChanged);
        Assert.Equal([ApiScopes.Watch], asked.Info.Scopes);
        asked.Answer(new ApiClientDecision(true, [ApiScopes.Watch]));
        await WaitStateAsync(token, "approved");

        var row = Assert.Single(_state.Clients.All);
        Assert.Equal(NewName, row.Name);
        Assert.Equal(AllScopes.Order(StringComparer.Ordinal), row.Scopes.Order(StringComparer.Ordinal));
        Assert.Equal(0, _approvals.Pending);
    }

    [Fact]
    public async Task 許した後の名前の変更は_前の名前と新しい名前の拒否の記録を両方消す()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        await _handler.ExecuteAsync(new UiCommand.ChangeApiClients(list => list with
        {
            Refusals = [new ApiClientRefusal { Name = "作り物の道具", ExePath = Exe, Count = 1 }, new ApiClientRefusal { Name = NewName, ExePath = Exe, Count = 2 }],
        }));
        _state.Clients.Reload();

        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, Renamed(ManifestOf(AllScopes)))).Status);
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, []));
        await WaitStateAsync(token, "approved");

        Assert.Empty(_store.ApiClients.Load().Refusals);
    }

    [Fact]
    public async Task 新しい名前で止めている_同じ実行ファイルのほかのソフトの名前と重なるなら_窓を出さずに断る()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);

        // 同じ exe（台本の通訳など）で、新しい名前の別のソフトを許してある
        var other = await GrantAsync(ManifestOf([], ns: "other-tool").Replace("作り物の道具", NewName, StringComparison.Ordinal), []);
        Assert.NotEqual(token, other);
        var before = RowText();

        using (var response = await SendPutAsync(token, Renamed(ManifestOf(AllScopes))))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            var problem = await JsonOf(response);
            Assert.Equal("nameTaken", problem.GetProperty("code").GetString());
            Assert.Equal("name", problem.GetProperty("part").GetString());
        }

        await _handler.ExecuteAsync(new UiCommand.ChangeApiClients(list => list with
        {
            Clients = list.Clients.Where(client => client.Name != NewName).ToList(),
            Refusals = [new ApiClientRefusal { Name = NewName, ExePath = Exe, Count = 3, BlockedAt = DateTimeOffset.UnixEpoch }],
        }));
        _state.Clients.Reload();
        using (var response = await SendPutAsync(token, Renamed(ManifestOf(AllScopes))))
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("requestBlocked", (await JsonOf(response)).GetProperty("code").GetString());
        }

        Assert.Equal(0, _approvals.Pending);
        Assert.Equal("作り物の道具", Assert.Single(_state.Clients.All).Name);
    }

    [Fact]
    public async Task 窓の間に新しい名前の別のソフトが許されたら_錠の中で見直して書かない()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);

        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, Renamed(ManifestOf(AllScopes)))).Status);
        var asked = await _approvals.NextAsync();

        // 窓の間に、同じ exe・新しい名前の行が増えた（この行は変わらないので、行の比べ直しでは拾えない）
        await _handler.ExecuteAsync(new UiCommand.ChangeApiClients(list => list with
        {
            Clients = [.. list.Clients, new ApiClientRecord { Id = "other", Name = NewName, ExePath = Exe, TokenHash = new string('a', 64) }],
        }));
        _state.Clients.Reload();
        asked.Answer(new ApiClientDecision(true, []));
        await WaitStateAsync(token, "denied");

        Assert.Equal(["作り物の道具", NewName], _store.ApiClients.Load().Clients.Select(client => client.Name).Order(StringComparer.Ordinal));
        Assert.Equal("作り物の道具", _store.Extensions.LoadSchema(Ns)!.Software);
    }

    [Fact]
    public async Task 送り直しの名前は初回と同じ決まりで確かめる()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);

        using var response = await SendPutAsync(token, ManifestOf(AllScopes).Replace("作り物の道具", "改行\\nを含む名前", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalidName", (await JsonOf(response)).GetProperty("code").GetString());
        Assert.Equal(0, _approvals.Pending);
    }

    [Fact]
    public async Task トークンの無い求めで名前を変えると_今までどおり別のソフトとして名前空間を断る()
    {
        await GrantAsync(ManifestOf(AllScopes), AllScopes);

        using var request = await _client.PostAsync("/v1/clients/request",
            new StringContent($$"""{ "manifest": {{Renamed(ManifestOf(AllScopes))}} }""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Conflict, request.StatusCode);
        Assert.Equal("namespaceTaken", (await JsonOf(request)).GetProperty("code").GetString());
        Assert.Equal("作り物の道具", Assert.Single(_state.Clients.All).Name);
    }

    [Fact]
    public async Task 名前を変えた後は_新しい名前の求めが同じソフトとして前の行を置き換える()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, Renamed(ManifestOf(AllScopes)))).Status);
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, []));
        await WaitStateAsync(token, "approved");
        var renamedId = Assert.Single(_state.Clients.All).Id;

        // トークンを失くして新しい名前で求め直した：名前空間は同じソフトの物なので断らず、前に許可したソフトとして置き換える
        using var request = await _client.PostAsync("/v1/clients/request",
            new StringContent($$"""{ "manifest": {{Renamed(ManifestOf(AllScopes))}} }""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        var asked = await _approvals.NextAsync();
        Assert.True(asked.Info.Replaces);
        Assert.Equal(NamespaceClaim.Free, asked.Info.Claim!.Claim);
        asked.Answer(new ApiClientDecision(true, AllScopes));

        var requestId = (await JsonOf(request)).GetProperty("requestId").GetString();
        using var result = await _client.PostAsync("/v1/clients/request/result",
            new StringContent(JsonSerializer.Serialize(new { requestId, wait = 5 }), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);

        var row = Assert.Single(_state.Clients.All);
        Assert.Equal(NewName, row.Name);
        Assert.NotEqual(renamedId, row.Id);
        Assert.Equal(Ns, row.Namespace);
    }

    [Fact]
    public async Task 宣言の無い名前空間で名前を変えても_行だけを変えて宣言を作らない()
    {
        var token = await GrantAsync(NoSchema(ManifestOf(AllScopes)), AllScopes);
        Assert.Null(_store.Extensions.LoadSchema(Ns));

        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, NoSchema(Renamed(ManifestOf(AllScopes))))).Status);
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, []));
        var body = await WaitStateAsync(token, "approved");

        Assert.Equal(NewName, Assert.Single(_state.Clients.All).Name);
        Assert.Equal(NewName, _store.ApiClients.Load().NamespaceOwners.Single(owner => owner.Namespace == Ns).Name);
        Assert.Null(_store.Extensions.LoadSchema(Ns));
        Assert.False(body.TryGetProperty("schemaCode", out var code) && code.ValueKind != JsonValueKind.Null);
    }

    [Fact]
    public async Task 古い1本のトークンの送り直しは403()
    {
        using var legacy = await SendPutAsync(LegacyToken, ManifestOf(AllScopes));
        Assert.Equal(HttpStatusCode.Forbidden, legacy.StatusCode);
        Assert.Equal("clientTokenRequired", (await JsonOf(legacy)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task 増えた所を聞けない時は_止めているなら403_画面が無ければ503()
    {
        var token = await GrantAsync(ManifestOf([ApiScopes.Edit]), [ApiScopes.Edit]);

        _approvals.CanAskNow = false;
        using (var response = await SendPutAsync(token, ManifestOf(AllScopes)))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("approvalUnavailable", (await JsonOf(response)).GetProperty("code").GetString());
        }

        await _handler.ExecuteAsync(new UiCommand.ChangeApiClients(list => list with
        {
            Refusals = [new ApiClientRefusal { Name = "作り物の道具", ExePath = Exe, Count = 3, BlockedAt = DateTimeOffset.UnixEpoch }],
        }));
        _state.Clients.Reload();
        using (var response = await SendPutAsync(token, ManifestOf(AllScopes)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("requestBlocked", (await JsonOf(response)).GetProperty("code").GetString());
        }

        // 減るだけなら、止めていても聞かずに書ける（人に聞かないので、止めの対象にしない）
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(token, ManifestOf([ApiScopes.Edit], menu: "[]"))).Status);
    }

    [Fact]
    public async Task 設定で後から許した種類は_送り直しで消さず_求めなくなった種類だけを外す()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);

        // 人が設定で、求められていない「お気に入り・非表示」を許した
        await ChangeRowAsync(row => row with { Scopes = [.. row.Scopes, ApiScopes.Organize] });
        _state.Clients.Reload();

        // 見張りを求めなくなった（減るだけ）
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(token, ManifestOf([ApiScopes.Edit]))).Status);

        var row = _store.ApiClients.Load().Clients.Single();
        Assert.Equal(ApiScopes.All.Where(new[] { ApiScopes.Organize, ApiScopes.Edit }.Contains), row.Scopes);
        Assert.Equal([ApiScopes.Edit], row.AskedScopes);
    }

    [Fact]
    public async Task 何も求めずに許した後に設定で許した種類は_同じ空の送り直しで消さない()
    {
        // 読むだけ（scopes: []）で許された。求めた種類は空として控える（欄の無い前の行とは別：Codex の点検 2026-12-01 の 5）
        // 欄の宣言は extensions を求めないと書けないので、欄も名前空間も無い読むだけの manifest にする
        const string readOnly = """{ "manifestVersion": 1, "name": "作り物の道具", "version": "0.4.0", "scopes": [] }""";
        var token = await GrantAsync(readOnly, []);

        // 人が設定で、求められていない「タグ」を許した
        await ChangeRowAsync(row => row with { Scopes = [ApiScopes.Edit] });
        _state.Clients.Reload();

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(token, readOnly)).Status);
        Assert.Equal(0, _approvals.Pending);

        var row = _store.ApiClients.Load().Clients.Single();
        Assert.Equal([ApiScopes.Edit], row.Scopes);
        Assert.Empty(row.AskedScopes);
    }

    [Fact]
    public async Task 求めた種類の無い前の行は_送り直しで求めなくなった種類を外す()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);

        // 欄の無い前の行（askedScopes も、控えた印も無い）。許した種類を前に求めた種類とみなすので、求めなくなった見張りは外す
        await ChangeRowAsync(row => row with { AskedScopes = [], AskedScopesRecorded = false });
        _state.Clients.Reload();

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(token, ManifestOf([ApiScopes.Edit]))).Status);

        var row = _store.ApiClients.Load().Clients.Single();
        Assert.Equal([ApiScopes.Edit], row.Scopes);
        Assert.Equal([ApiScopes.Edit], row.AskedScopes);
        Assert.True(row.AskedScopesRecorded);
    }

    [Fact]
    public async Task 列で待つ間に聞く所が無くなり_書けなかった送り直しは_pendingのまま残さない()
    {
        var token = await GrantAsync(ManifestOf([ApiScopes.Edit]), [ApiScopes.Edit]);

        // 1つ目の窓を出したままにして、2つ目の送り直しを列に並べる
        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, ManifestOf(AllScopes))).Status);
        var first = await _approvals.NextAsync();
        var marks = ManifestOf([ApiScopes.Organize, ApiScopes.Edit]);
        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, marks)).Status);

        // 並んでいる間に、人が設定で「お気に入り・非表示」を許した（2つ目は聞く所が無くなる）。控えは書けなくする
        await ChangeRowAsync(row => row with { Scopes = [.. row.Scopes, ApiScopes.Organize] });
        var file = _store.Paths.ApiClientsFile;
        File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.ReadOnly);
        try
        {
            first.Answer(ApiClientDecision.Dismissed);
            await WaitStateAsync(token, "denied");
        }
        finally
        {
            File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
        }
    }

    [Fact]
    public async Task 列で待つ間に画面を閉じたら_拒否ではなく聞けなかったと返し_数えない()
    {
        var token = await GrantAsync(ManifestOf([ApiScopes.Edit]), [ApiScopes.Edit]);

        // 1つ目の窓を出したままにして、2つ目の送り直しを列に並べる。答える前に画面が閉じた
        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, ManifestOf(AllScopes))).Status);
        var first = await _approvals.NextAsync();
        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, ManifestOf([ApiScopes.Organize, ApiScopes.Edit]))).Status);
        _approvals.CanAskNow = false;
        first.Answer(ApiClientDecision.Dismissed);

        // 人は窓を見ていないので denied にしない（入口の 503 と同じ語）。止めるまでの回数にも数えない
        await WaitStateAsync(token, "approvalUnavailable");
        Assert.Empty(_store.ApiClients.Load().Refusals);
    }

    [Fact]
    public async Task 欄の宣言を書く所が何を投げても_その求めだけ失敗で答え_窓の流れは止まらない()
    {
        var token = await GrantAsync(ManifestOf([ApiScopes.Edit]), [ApiScopes.Edit]);
        _app!.Services.GetRequiredService<ApiClientRequests>().WriteSchema = (_, _, _) => throw new InvalidOperationException("作り物の失敗");

        // 窓で許した後の宣言（列の流れの中）が投げた
        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, ManifestOf(AllScopes))).Status);
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, [ApiScopes.Watch]));
        var answer = await WaitStateAsync(token, "approved");
        Assert.Equal("writeFailed", answer.GetProperty("schemaCode").GetString());

        // 流れは生きていて、次の送り直しも聞ける
        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, ManifestOf([.. AllScopes, ApiScopes.Organize]))).Status);
        (await _approvals.NextAsync()).Answer(ApiClientDecision.Dismissed);
        await WaitStateAsync(token, "denied");

        // 聞かずに書く道（要求の中）も、投げずに失敗で答える
        var (status, body) = await PutAsync(token, ManifestOf(AllScopes, fields: """[ { "key": "note", "label": "メモ", "type": "text" } ]"""));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("writeFailed", body.GetProperty("schemaCode").GetString());
    }

    [Fact]
    public async Task 聞かずに書いた送り直しは_まだ窓を出していないメニューの聞き直しを取り下げる()
    {
        var token = await GrantAsync(ManifestOf(AllScopes), AllScopes);

        // 窓を1つ出したままにして（名前空間の変更）、メニューの口の聞き直しを列に並べる
        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync(token, ManifestOf(AllScopes, ns: "outfit-checker-2"))).Status);
        var first = await _approvals.NextAsync();
        using (var menu = new HttpRequestMessage(HttpMethod.Put, "/v1/plugin/menu")
        {
            Content = new StringContent("""{ "items": [ { "id": "export", "label": "書き出す", "where": ["item"] } ] }""", Encoding.UTF8, "application/json"),
        })
        {
            menu.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var queued = await _client.SendAsync(menu);
            Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);
        }

        // manifest の宣言を聞かずに書く（同じ manifest の送り直し）
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(token, ManifestOf(AllScopes))).Status);

        using var check = new HttpRequestMessage(HttpMethod.Get, "/v1/plugin/menu");
        check.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var state = await _client.SendAsync(check);
        Assert.Equal("approved", (await JsonOf(state)).GetProperty("state").GetString());

        // 1つ目の窓を閉じても、メニューの窓は出ない
        first.Answer(ApiClientDecision.Dismissed);
        await WaitStateAsync(token, "denied");
        await Task.Delay(200);
        Assert.Equal(0, _approvals.Pending);
    }

    [Fact]
    public async Task 仕様書に送り直しの口が載る()
    {
        using var response = await _client.GetAsync("/v1/openapi.json");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var path = document.RootElement.GetProperty("paths").GetProperty("/v1/clients/me/manifest");
        Assert.True(path.TryGetProperty("put", out _));
        Assert.True(path.TryGetProperty("get", out _));
    }

    /// <summary>
    /// 「AI に見せる」の許し（docs/spec/mcp.md「表示の設定」・2026-12-04）は人が設定で書く時だけ付く：
    /// ソフトが求めや manifest の欄に書いても付かず、送り直しでも外れも付きもしない。設定で書いた直後の要求から <c>GET /v1/clients/me</c> に出る
    /// （索引は見張りが読み直すまで古いので、控えのファイルの行から読む。台は見張りを止めている）。求め直して行を置き換えると消える
    /// </summary>
    [Fact]
    public async Task AIに見せる許しは_ソフトの側からは付かず_設定で書いた直後からclients_meに出て_求め直すと消える()
    {
        const string Claim = """ "showHiddenToAi": true, "showAdultToAi": true, "ShowHiddenToAi": true, "ShowAdultToAi": true, """;
        var claiming = "{" + Claim + ManifestOf(AllScopes).TrimStart()[1..];
        var token = await GrantAsync(claiming, AllScopes);

        var row = Assert.Single(_store.ApiClients.Load().Clients);
        Assert.False(row.ShowHiddenToAi);
        Assert.False(row.ShowAdultToAi);
        await AssertShownAsync(token, hidden: false, adult: false);

        // 送り直しの manifest に書いても付かない
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(token, claiming)).Status);
        await AssertShownAsync(token, hidden: false, adult: false);

        // 人が設定で書くと、見張りの読み直しを待たずに次の要求から出る
        await ChangeRowAsync(client => client with { ShowHiddenToAi = true });
        await AssertShownAsync(token, hidden: true, adult: false);
        await ChangeRowAsync(client => client with { ShowAdultToAi = true });
        await AssertShownAsync(token, hidden: true, adult: true);

        // 送り直しは人の許しを外さない
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(token, ManifestOf(AllScopes))).Status);
        await AssertShownAsync(token, hidden: true, adult: true);

        // 外した直後の要求から許していないに戻る
        await ChangeRowAsync(client => client with { ShowHiddenToAi = false });
        await AssertShownAsync(token, hidden: false, adult: true);

        // 求め直して行を置き換えると、新しいトークンのソフトには付いていない
        var again = await GrantAsync(ManifestOf(AllScopes), AllScopes);
        await AssertShownAsync(again, hidden: false, adult: false);
        Assert.False(Assert.Single(_store.ApiClients.Load().Clients).ShowAdultToAi);

        // api.json のトークンはどのソフトか分からないので、いつも許していない
        await AssertShownAsync(LegacyToken, hidden: false, adult: false);
    }

    private async Task AssertShownAsync(string token, bool hidden, bool adult)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, "/v1/clients/me");
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _client.SendAsync(message);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal(hidden, body.GetProperty("showHiddenToAi").GetBoolean());
        Assert.Equal(adult, body.GetProperty("showAdultToAi").GetBoolean());
    }

    private static string ManifestOf(IReadOnlyList<string> scopes, string fields = Fields, string menu = Menu, string ns = Ns)
        => $$"""
            { "manifestVersion": 1, "name": "作り物の道具", "version": "0.4.0", "namespace": "{{ns}}",
              "scopes": {{JsonSerializer.Serialize(scopes)}},
              "schema": { "label": "作り物の欄", "fields": {{fields}} },
              "menu": { "items": {{menu}} } }
            """;

    private const string NewName = "作り物の道具 Pro";

    private static string Renamed(string manifest) => manifest.Replace("\"作り物の道具\"", $"\"{NewName}\"", StringComparison.Ordinal);

    private static string NoSchema(string manifest)
        => manifest.Replace($$"""  "schema": { "label": "作り物の欄", "fields": {{Fields}} },""", string.Empty, StringComparison.Ordinal);

    /// <summary>初回の口で許しを求め、人が <paramref name="chosen"/> を選んで許し、トークンを受け取る。</summary>
    private async Task<string> GrantAsync(string manifest, IReadOnlyList<string> chosen)
    {
        using var request = await _client.PostAsync("/v1/clients/request",
            new StringContent($$"""{ "manifest": {{manifest}} }""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        var requestId = (await JsonOf(request)).GetProperty("requestId").GetString();
        (await _approvals.NextAsync()).Answer(new ApiClientDecision(true, chosen));

        using var result = await _client.PostAsync("/v1/clients/request/result",
            new StringContent(JsonSerializer.Serialize(new { requestId, wait = 5 }), Encoding.UTF8, "application/json"));
        return (await JsonOf(result)).GetProperty("token").GetString()!;
    }

    /// <summary>控えの行（使った日時を除く。使った印は要求のたびに別に書かれるので、送り直しが書いたかを見るには外す）。</summary>
    private string RowText()
        => JsonSerializer.Serialize(_store.ApiClients.Load().Clients.Select(row => row with { LastUsedAt = null, LastPolledAt = null }).ToList(), JsonStore.Options);

    private async Task ChangeRowAsync(Func<ApiClientRecord, ApiClientRecord> change)
        => await _handler.ExecuteAsync(new UiCommand.ChangeApiClients(list => list with { Clients = list.Clients.Select(change).ToList() }));

    private Task<HttpResponseMessage> SendPutAsync(string token, string manifest)
    {
        var message = new HttpRequestMessage(HttpMethod.Put, "/v1/clients/me/manifest") { Content = new StringContent("{\"manifest\":" + manifest + "}", Encoding.UTF8, "application/json") };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return _client.SendAsync(message);
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> PutAsync(string token, string manifest)
    {
        using var response = await SendPutAsync(token, manifest);
        return (response.StatusCode, await JsonOf(response));
    }

    private async Task<JsonElement> GetAsync(string token)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, "/v1/clients/me/manifest");
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _client.SendAsync(message);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonOf(response);
    }

    /// <summary>窓の答えは列の流れが書くので、状態が変わるまで待つ（5秒で諦める）。</summary>
    private async Task<JsonElement> WaitStateAsync(string token, string state)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var body = await GetAsync(token);
            if (body.GetProperty("state").GetString() == state || DateTime.UtcNow > until)
            {
                Assert.Equal(state, body.GetProperty("state").GetString());
                return body;
            }

            await Task.Delay(20);
        }
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private sealed class Owners : IConnectionOwners
    {
        public volatile string? Current = Exe;

        public string? ExePathOf(int serverPort, int clientPort) => Current;
    }

    /// <summary>作り物の聞く口：聞かれた物を並べ、試験が答えるまで待つ。</summary>
    private sealed class Approvals : IApiClientApprovals
    {
        private readonly System.Threading.Channels.Channel<Asked> _asked = System.Threading.Channels.Channel.CreateUnbounded<Asked>();

        public bool CanAskNow { get; set; } = true;

        public bool CanAsk => CanAskNow;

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

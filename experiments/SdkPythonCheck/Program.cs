// sdk/python/chmonos.py の「よく使う物」の関数を、本物の API（一時フォルダの作り物の保存先）に当てて一通り呼ぶ。
//
//   dotnet run --project experiments/SdkPythonCheck            （既定は uv run --no-project --python 3.12 python）
//   dotnet run --project experiments/SdkPythonCheck -- <python を動かすコマンド…>
//
// 保存先・トークンの控えは %TEMP% の下の使い捨てのフォルダだけ（動いている Chmonos の札・%LOCALAPPDATA% の控えには触れない）。
// 許しの窓と確認の窓は作り物で、どちらも許す。Unity は作り物（1回目は sending、2回目から imported）。BOOTH へは問い合わせない。
// 終わりのコードは check.py の終わりのコード（0 なら全部通った）
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Chmonos.Api;
using Chmonos.Core.Booth;
using Chmonos.Core.Commands;
using Chmonos.Core.Images;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Chmonos.Query;

const string AvatarId = "9600510";
const string Ns = "sdk-check";
string[] items = ["9600501", "9600502", "9600503", "9600504", "9600505"];

var root = Path.Combine(Path.GetTempPath(), "chmonos-sdk-python-check", Guid.NewGuid().ToString("N"));
var store = new DataStore(new AppPaths(root));
try
{
    var port = FreePort();
    JsonStore.Write(store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true, Port = port });
    foreach (var id in items)
    {
        await store.Items.SaveAsync(new ItemRecord { Id = id, Booth = new BoothBlock { Name = "作り物の上着" + id[^1] } });
    }

    await store.Items.SaveAsync(new ItemRecord { Id = AvatarId, Booth = new BoothBlock { Name = "作り物のアバター" } });
    await store.Avatars.SaveAsync(new AvatarRegistry { Entries = [new AvatarRegistryEntry { ItemId = AvatarId, BoothName = "作り物のアバター", AvatarOverride = true }] });
    await store.UserTags.SaveAsync(new UserTagMaster { Tops = [new UserTagTop { Name = "作り物" }] });
    await store.Attributes.SaveAsync(new AttributeMaster { Attributes = [new AttributeDefinition { Name = "かわいさ" }] });
    await store.Extensions.ChangeSchemaAsync(Ns, _ => new ExtensionSchemaFile
    {
        Label = "作り物",
        Software = "作り物のSDKの確かめ",
        Fields = [new ExtensionField { Key = "note", Label = "メモ", Type = ExtensionFieldTypes.Text }],
    });

    var settings = new AppSettings { FetchIntervalMs = 0, SaveImages = false };
    var booth = new BoothClient(new HttpClient(new NoNetwork()), settings, (_, _) => Task.CompletedTask);
    var handler = new CommandHandler(
        null!, null!, new EditService(store),
        userTags: new UserTagService(store),
        attributes: new AttributeService(store),
        modifications: new ModificationService(store, new ImagePipeline(booth, store.Paths, settings)))
    {
        Recent = store.Recent,
        Extensions = store.Extensions,
    };
    var hooks = new ApiWriteHooks(
        (command, token) => handler.ExecuteAsync(command, cancellationToken: token, origin: CommandOrigin.Api),
        Unity: new FakeUnity(),
        ShowItem: _ => Task.FromResult(true),
        Approvals: new Approvals());

    await using var server = await ApiServer.StartAsync(store, hooks);
    var script = Path.Combine(AppContext.BaseDirectory, "check.py");
    var sdk = Path.GetFullPath(Path.Combine(FindRepo(), "sdk", "python"));
    var command = args.Length > 0 ? args : ["uv", "run", "--no-project", "--python", "3.12", "python"];
    var start = new ProcessStartInfo(command[0]) { UseShellExecute = false };
    // sdk/python に __pycache__ を残さない（リポジトリの中に置かれる）
    start.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
    foreach (var arg in command.Skip(1).Concat([script, $"http://127.0.0.1:{port}", Path.Combine(root, "tokens.json"), sdk]))
    {
        start.ArgumentList.Add(arg);
    }

    using var python = Process.Start(start)!;
    await python.WaitForExitAsync();
    Console.WriteLine($"check.py の終わりのコード：{python.ExitCode}");
    return python.ExitCode;
}
finally
{
    if (Directory.Exists(root))
    {
        Directory.Delete(root, recursive: true);
    }
}

static int FreePort()
{
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    return port;
}

static string FindRepo()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
    {
        if (File.Exists(Path.Combine(dir.FullName, "sdk", "python", "chmonos.py")))
        {
            return dir.FullName;
        }
    }

    throw new FileNotFoundException("sdk/python/chmonos.py が見つかりません。");
}

/// <summary>作り物の窓：許しの求めは全部の許可で許し、確認の窓も許す。</summary>
internal sealed class Approvals : IApiClientApprovals
{
    public bool CanAsk => true;

    public Task<ApiClientDecision> AskAsync(ApiClientRequestInfo request, CancellationToken cancellationToken)
        => Task.FromResult(new ApiClientDecision(true, [ApiScopes.Edit, ApiScopes.Organize, ApiScopes.Unity, ApiScopes.Open]));

    public Task<ApiConfirmDecision> AskConfirmAsync(ApiConfirmRequestInfo request, CancellationToken cancellationToken)
        => Task.FromResult(new ApiConfirmDecision(true));
}

/// <summary>作り物の Unity：送りは初めの1回だけ sending と答え、2回目からは取り込んだ。止めると stopped。</summary>
internal sealed class FakeUnity : IApiUnity
{
    private readonly Dictionary<string, (UnitySendStatus Status, int Reads)> _sends = [];

    public UnitySendStatus? Last { get; private set; }

    public IReadOnlyList<UnityEditorRef> OpenEditors() => [new UnityEditorRef(1, "作り物", @"C:\作り物\Project")];

    public (UnitySendStatus Started, Task<UnitySendStatus> Finished) Start(ItemRecord item, UnitySendRequest request)
    {
        var status = new UnitySendStatus(
            Guid.NewGuid().ToString("N"), item.Id, null, "作り物", "Assets/作り物.unitypackage", null, @"C:\作り物\Project",
            UnitySendStates.Sending, null, DateTimeOffset.Now, null, []);
        lock (_sends)
        {
            _sends[status.SendId] = (status, 0);
        }

        Last = status;
        return (status, new TaskCompletionSource<UnitySendStatus>().Task);
    }

    public (UnitySendStatus Started, Task<UnitySendStatus> Finished) StartModification(UnityModificationSend send) => throw new NotSupportedException();

    public UnitySendStatus? Find(string sendId)
    {
        lock (_sends)
        {
            if (!_sends.TryGetValue(sendId, out var send))
            {
                return null;
            }

            _sends[sendId] = (send.Status, send.Reads + 1);
            return send.Reads == 0 ? send.Status : send.Status with { State = UnitySendStates.Imported, EndedAt = DateTimeOffset.Now };
        }
    }

    public (UnitySendStatus Current, Task<UnitySendStatus> Finished) Cancel(string sendId)
    {
        UnitySendStatus status;
        lock (_sends)
        {
            status = _sends[sendId].Status;
        }

        return (status, Task.FromResult(status with { State = UnitySendStates.Stopped, EndedAt = DateTimeOffset.Now }));
    }
}

internal sealed class NoNetwork : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => throw new InvalidOperationException("BOOTH へ問い合わせてはいけません。");
}

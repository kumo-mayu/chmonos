using System.Collections.ObjectModel;
using System.IO;
using Chmonos.App.Services;
using Chmonos.Core.Models;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 設定の「API」の節（外から使う API の設定。docs/spec/local-api.md）。
/// 書くのは api-settings.json だけ（<see cref="Core.Commands.UiCommand.ChangeApiSettings"/>）。書いたらすぐ API に当てる（<see cref="ApiRunner.ApplyAsync"/>。
/// ユーザ判断：オンにしたらすぐ動かし、オフですぐ止める。ポートを変えたらその場で待ち受け直す）。
/// ポートなどの考えが要る所は「開発者向け」に畳む（ユーザ判断「少し難しい話だと見てわかるようにした方が良い」）。
/// </summary>
public sealed partial class SettingsViewModel
{
    /// <summary>
    /// 「開発者向け」（ポート・トークン・画面無しの起動・止めているソフト・許可するオリジン）を開いているか。
    /// 既定は畳む（ユーザ判断：一般向けを上に、開発者向けを畳んで下に）。
    /// 設定の画面は開くたびに作り直されるので、アプリを閉じるまで静的な値に持つ。探している間に開けた分は覚えない
    /// </summary>
    public bool ApiDeveloperOpen
    {
        get => s_apiDeveloperOpen;
        set
        {
            if (KeepsSectionState && s_apiDeveloperOpen != value)
            {
                s_apiDeveloperOpen = value;
                OnPropertyChanged();
            }
        }
    }

    private static bool s_apiDeveloperOpen;

    private bool _apiEnabled;

    /// <summary>API を使うか（<see cref="ApiSettings.Enabled"/>。既定はオフ）。</summary>
    public bool ApiEnabled
    {
        get => _apiEnabled;
        set
        {
            if (SetField(ref _apiEnabled, value))
            {
                SaveApiAndApplyAsync(settings => settings with { Enabled = value }).Forget();
            }
        }
    }

    private bool _apiAllowWrites;

    /// <summary>
    /// 外から書き込みを許すか（<see cref="ApiSettings.AllowWrites"/>。既定はオフ）。API は設定のファイルを見て読み直すので、保存するだけでその場で効く
    /// </summary>
    public bool ApiAllowWrites
    {
        get => _apiAllowWrites;
        set
        {
            if (SetField(ref _apiAllowWrites, value))
            {
                SaveApiAsync(settings => settings with { AllowWrites = value }).Forget();
            }
        }
    }

    private int _apiPort = ApiSettings.DefaultPort;

    /// <summary>API が待つポート。1024 より下は Windows の決まったサービスが使う番号なので受けない。</summary>
    public int ApiPort
    {
        get => _apiPort;
        set
        {
            var clamped = Clamped(value, 1024, 65535, "APIのポート", string.Empty, nameof(ApiPort));
            if (SetField(ref _apiPort, clamped))
            {
                SaveApiAndApplyAsync(settings => settings with { Port = clamped }).Forget();
            }
            else if (clamped != value)
            {
                OnPropertyChanged();
            }
        }
    }

    private bool _apiImportOnHeadlessLaunch;

    /// <summary>画面を出さずに起動したとき、監視フォルダの新着と前回の続きを取り込むか（<see cref="ApiSettings.ImportOnHeadlessLaunch"/>）。</summary>
    public bool ApiImportOnHeadlessLaunch
    {
        get => _apiImportOnHeadlessLaunch;
        set
        {
            if (SetField(ref _apiImportOnHeadlessLaunch, value))
            {
                SaveApiAsync(settings => settings with { ImportOnHeadlessLaunch = value }).Forget();
            }
        }
    }

    /// <summary>許可する Web ページ（CORS を許可するオリジン）。</summary>
    public ObservableCollection<ApiOriginRow> ApiOrigins { get; } = [];

    private string _newApiOrigin = string.Empty;

    public string NewApiOrigin
    {
        get => _newApiOrigin;
        set
        {
            if (SetField(ref _newApiOrigin, value ?? string.Empty))
            {
                ApiOriginNotice = string.Empty;
            }
        }
    }

    private string _apiOriginNotice = string.Empty;

    /// <summary>追加できなかった理由（欄の下に出す）。</summary>
    public string ApiOriginNotice
    {
        get => _apiOriginNotice;
        private set => SetField(ref _apiOriginNotice, value);
    }

    private RelayCommand? _addApiOrigin;

    public RelayCommand AddApiOriginCommand => _addApiOrigin ??= new RelayCommand(AddApiOrigin);

    /// <summary>画面を開いたときに読む（読むだけなので UiCommand を通さない）。</summary>
    internal void LoadApiSettings()
    {
        ShowStoredApiSettings();

        // 状態は API の係が知らせる（裏のスレッドから来る）。画面を離れたら外す（OnLeaving）
        _services.Api.StateChanged += OnApiStateChanged;

        LoadApiClients();
        _services.Api.ClientsChanged += OnApiClientsChanged;

        // 情報の量を数える（ファイルを見るので画面のスレッドの外。許したソフトが無くても、残った情報の行が要る）
        RefreshApiExtensionsAsync().Forget();
    }

    /// <summary>保存してある API の設定を欄へ写す（書かない・知らせの購読もしない。保存に失敗した時に戻すのにも使う）。</summary>
    private void ShowStoredApiSettings()
    {
        var settings = _services.Store.ApiSettings.Load();
        _apiEnabled = settings.Enabled;
        _apiAllowWrites = settings.AllowWrites;
        _apiPort = settings.Port;
        _apiImportOnHeadlessLaunch = settings.ImportOnHeadlessLaunch;
        ApiOrigins.Clear();
        foreach (var origin in settings.AllowedOrigins ?? [])
        {
            ApiOrigins.Add(new ApiOriginRow(origin, RemoveApiOrigin));
        }

        OnPropertyChanged(nameof(ApiEnabled));
        OnPropertyChanged(nameof(ApiAllowWrites));
        OnPropertyChanged(nameof(ApiPort));
        OnPropertyChanged(nameof(ApiImportOnHeadlessLaunch));
    }

    /// <summary>許しを求めて許したソフト（plan 31）。設定の「つないでいるソフト」。</summary>
    public ObservableCollection<ApiClientRow> ApiClients { get; } = [];

    public bool HasApiClients => ApiClients.Count > 0;

    /// <summary>
    /// 一覧を読む（読むだけなので UiCommand を通さない）。許した・使った日時を書いたと API が知らせたら読み直す。
    /// 中身が同じなら作り直さない（使った日時の書き込みのたびに並びが作り直されて、チェックの途中の手触りが崩れないように）
    /// </summary>
    internal void LoadApiClients()
    {
        ApiClientList list;
        try
        {
            list = _services.Store.ApiClients.Load();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Core.Diagnostics.AppLog.Error("API の許したソフトの一覧を読む", exception);
            list = new ApiClientList();
        }

        LoadApiBlocked(list);

        // 項目は API の索引と同じ検証を通した物を並べる（手で書き換えた合わない宣言はメニューに出ないので、許した項目としても見せない）
        var rows = (list.Clients ?? [])
            .Where(client => client is not null && !string.IsNullOrEmpty(client.Id))
            .Select(client => (Record: client, Menu: Chmonos.Api.PluginMenus.FromRecords(client.Menu), Pending: (IsApiMenuPendingForShot ?? _services.Api.IsMenuPending)(client.Id)))
            .ToList();
        if (rows.Count == ApiClients.Count && rows.Zip(ApiClients).All(pair => pair.Second.Matches(pair.First.Record, pair.First.Menu, pair.First.Pending)))
        {
            return;
        }

        ApiClients.Clear();
        foreach (var (record, menu, pending) in rows)
        {
            ApiClients.Add(new ApiClientRow(record, ChangeApiClientScope, RevokeApiClient, SetApiClientScopes)
            {
                Menu = new ApiClientMenu(record.Id, menu, pending, _expandedApiMenus, () => RemoveApiClientMenuAsync(record.Id).Forget()),
                Extension = new ApiExtensionInfo(ExtensionNamespace.Normalize(record.Namespace), record.Name, DeleteApiExtensionAsync),
                RemoveLaunchCommand = new RelayCommand(() => RemoveApiClientLaunchAsync(record.Id).Forget()),
                ForgetTrustCommand = new RelayCommand(() => ForgetApiClientTrustAsync(record.Id).Forget()),
                ShowHiddenToAi = new ApiAiShowChoice(record.ShowHiddenToAi, on => SetApiClientAiShowAsync(record.Id, hidden: on, adult: null).Forget()),
                ShowAdultToAi = new ApiAiShowChoice(record.ShowAdultToAi, on => SetApiClientAiShowAsync(record.Id, hidden: null, adult: on).Forget()),
            });
        }

        OnPropertyChanged(nameof(HasApiClients));

        // 行を作り直したので、情報の量は読んだ値で先に埋める（許しを取り消した行は、ここで「残っている情報」の行に移る。数え直すのは開いた時と消した後）
        ApplyApiExtensions(_apiExtensionUsage);
    }

    /// <summary>許可を取り消したソフトの情報の行（情報が残る間だけ。名前・情報の量・「情報を消す」）。</summary>
    public ObservableCollection<ApiExtensionLeftoverRow> ApiExtensionLeftovers { get; } = [];

    private IReadOnlyList<ApiExtensionUsageEntry> _apiExtensionUsage = [];

    /// <summary>
    /// ソフトの情報の量を読み直して行に出す。ファイルを数えるので画面のスレッドの外で行い、出すのは戻ってから。
    /// 読み直すのは、行を作り直した時と消した後だけ（値が書かれるたびには読まない。開き直せば最新になる）
    /// </summary>
    internal async Task RefreshApiExtensionsAsync()
    {
        var repository = _services.Store.Extensions;
        IReadOnlyList<ApiExtensionUsageEntry> entries;
        try
        {
            // 名前空間ごとに受ける：1つの宣言が読めないだけで、ほかのソフトの行まで出なくしない。
            // 宣言が読めなければ名前空間の名前で出す（量は数えられるので、「情報を消す」は使える）
            entries = await Task.Run(() => repository.NamespacesWithValues()
                .Select(ns =>
                {
                    ExtensionSchemaFile? schema = null;
                    try
                    {
                        schema = repository.LoadSchema(ns);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                    {
                        Core.Diagnostics.AppLog.Error($"ソフトの情報の宣言を読む（{ns}）", exception);
                    }

                    var name = !string.IsNullOrWhiteSpace(schema?.Software) ? schema.Software : !string.IsNullOrWhiteSpace(schema?.Label) ? schema.Label : ns;
                    try
                    {
                        return new ApiExtensionUsageEntry(ns, name, repository.Usage(ns));
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        Core.Diagnostics.AppLog.Error($"ソフトの情報の量を数える（{ns}）", exception);
                        return null;
                    }
                })
                .OfType<ApiExtensionUsageEntry>()
                .ToList());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // 数えられなければ、前の値のまま（画面を開けなくする理由にならない）
            Core.Diagnostics.AppLog.Error("ソフトの情報の量を数える", exception);
            return;
        }

        _apiExtensionUsage = entries;
        ApplyApiExtensions(entries);
    }

    /// <summary>
    /// 量を行に当てる。許しの行に持ち主のいる名前空間はその行に、持ち主のいない名前空間（許しを取り消した・宣言の無い）は別の行に出す。
    /// 取り消した後も情報が残る間は行を残す（spec local-api-extensions「画面」）
    /// </summary>
    private void ApplyApiExtensions(IReadOnlyList<ApiExtensionUsageEntry> entries)
    {
        var owned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in ApiClients)
        {
            if (row.Extension.Namespace is { } ns)
            {
                owned.Add(ns);
            }

            row.Extension.Update(row.Extension.Namespace is { } own ? entries.FirstOrDefault(entry => entry.Namespace == own)?.Usage : null);
        }

        var leftovers = entries.Where(entry => !owned.Contains(entry.Namespace)).ToList();
        if (leftovers.Count == ApiExtensionLeftovers.Count
            && leftovers.Zip(ApiExtensionLeftovers).All(pair => pair.Second.Extension.Namespace == pair.First.Namespace
                && pair.Second.Name == pair.First.Name && pair.Second.Extension.Usage == pair.First.Usage))
        {
            return;
        }

        ApiExtensionLeftovers.Clear();
        foreach (var entry in leftovers)
        {
            var extension = new ApiExtensionInfo(entry.Namespace, entry.Name, DeleteApiExtensionAsync);
            extension.Update(entry.Usage);
            ApiExtensionLeftovers.Add(new ApiExtensionLeftoverRow(entry.Name, extension));
        }

        OnPropertyChanged(nameof(HasApiExtensionLeftovers));
    }

    public bool HasApiExtensionLeftovers => ApiExtensionLeftovers.Count > 0;

    /// <summary>「情報を消す」の確かめ（試験で差し替える）。true なら消す。取り返しがつかないので既定はキャンセル。</summary>
    internal Func<ApiExtensionInfo, bool> ConfirmDeleteApiExtension { get; set; } = info => Services.Notice.Show(
        $"「{info.SoftwareName}」が書いた情報（{info.CountText}）をすべて消します。\n\n"
        + "この操作は元に戻せません。",
        "情報を消す",
        System.Windows.MessageBoxButton.OKCancel,
        System.Windows.MessageBoxImage.Warning,
        System.Windows.MessageBoxResult.Cancel, labels: new(Yes: "消す")) == System.Windows.MessageBoxResult.OK;

    private async Task DeleteApiExtensionAsync(ApiExtensionInfo info)
    {
        if (info.Namespace is not { } ns || !ConfirmDeleteApiExtension(info))
        {
            return;
        }

        try
        {
            await _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.DeleteExtensionNamespaceValues(ns));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Core.Diagnostics.AppLog.Error($"ソフトの情報を消す（{ns}）", exception);
            ShowApiFailure("情報を消せませんでした", "情報を消せなかったので、残ったままです。", exception);
        }

        // 途中で止まっても残りの量を出す
        await RefreshApiExtensionsAsync();
    }

    /// <summary>
    /// 項目の一覧を開いているソフト（ID）。行は使った日時を書くたび（10分おき）にも作り直すので、開閉は行の外に持つ
    /// （作り直しで畳まれると、見ている途中に閉じる）。画面を開き直したら畳む（32個まで並ぶので、既定は畳む）
    /// </summary>
    private readonly HashSet<string> _expandedApiMenus = new(StringComparer.Ordinal);

    /// <summary>
    /// 聞き直しを待っているかの差し替え（撮る台。台は通信を塞ぐので API を動かせず、「待っています」の姿を作れない）。null なら動いている API に聞く
    /// </summary>
    internal Func<string, bool>? IsApiMenuPendingForShot { get; set; }

    /// <summary>
    /// 項目だけを外す（宣言を空にする。ソフトのトークン・書き込みの種類は残す）。確かめの窓は出さない：
    /// ソフトが次に宣言を送れば、また許しの窓で聞く（取り返しがつく）。消えるだけの変更なので、ソフトの宣言と同じく聞かずに効かせる
    /// </summary>
    private async Task RemoveApiClientMenuAsync(string clientId)
    {
        _expandedApiMenus.Remove(clientId);

        // 欄ごと書かない（空の配列にしない）。宣言の無いソフトと同じ形にする（ApiClientBook.SetMenuAsync と同じ）
        var saved = await SaveApiClientsAsync(list => list with
        {
            Clients = list.Clients.Select(client => client.Id != clientId ? client : client with { Menu = null }).ToList(),
        });

        // 書いた後の値で出し直す（API が止まっていると、読み直しの知らせが来ない）
        if (saved)
        {
            LoadApiClients();
        }
    }

    /// <summary>
    /// 起動だけを外す（<see cref="ApiClientRecord.LaunchRemoved"/> の印を付ける。控えた起動・トークン・書き込みの種類は残す）。
    /// 確かめの窓は出さない：外すだけの変更で、ソフトが違う起動を送れば窓で聞き直すので取り返しがつく。
    /// 控えを消さずに印にするのは、消すと次の送り直しを「起動が増えた」と見て毎回窓が出るため（ユーザ判断）
    /// </summary>
    internal async Task RemoveApiClientLaunchAsync(string clientId)
    {
        var saved = await SaveApiClientsAsync(list => list with
        {
            Clients = list.Clients.Select(client => client.Id != clientId ? client : client with { LaunchRemoved = true }).ToList(),
        });

        if (saved)
        {
            LoadApiClients();
        }
    }

    /// <summary>
    /// 信頼を外す（<see cref="ApiClientRecord.Trusted"/> を下ろす。次から元に戻せない変更の前に確認の窓を出す）。確かめの窓は出さない：確認が増えるだけで、取り返しがつく。
    /// API は信頼を控えのファイルの行から読むので、書いた直後の要求から窓が出る
    /// </summary>
    internal async Task ForgetApiClientTrustAsync(string clientId)
    {
        var saved = await SaveApiClientsAsync(list => list with
        {
            Clients = list.Clients.Select(client => client.Id != clientId ? client : client with { Trusted = false }).ToList(),
        });

        if (saved)
        {
            LoadApiClients();
        }
    }

    /// <summary>
    /// MCP の通訳に「AI に見せる」を許す・外す（ユーザ判断・docs/spec/mcp.md「表示の設定」）。null の側は変えない。
    /// 確かめの窓は出さない（チェックを戻せば次の呼び出しから伏せる）。通訳は呼び出しのたびに控えのファイルの行から読むので、書いた直後から効く
    /// </summary>
    internal async Task SetApiClientAiShowAsync(string clientId, bool? hidden, bool? adult)
    {
        var saved = await SaveApiClientsAsync(list => list with
        {
            Clients = list.Clients.Select(client => client.Id != clientId
                ? client
                : client with { ShowHiddenToAi = hidden ?? client.ShowHiddenToAi, ShowAdultToAi = adult ?? client.ShowAdultToAi }).ToList(),
        });

        if (saved)
        {
            LoadApiClients();
        }
    }

    private void OnApiClientsChanged() => RunOnUiThread(LoadApiClients);

    /// <summary>拒否が続いて止めているソフト。設定の「止めているソフト」。</summary>
    public ObservableCollection<ApiBlockedRow> ApiBlockedClients { get; } = [];

    public bool HasApiBlockedClients => ApiBlockedClients.Count > 0;

    private int _apiRefusalLimit = ApiClientList.DefaultRefusalLimit;

    /// <summary>
    /// 続けて拒否したら止める回数（0 なら数えず、止めもしない）。上限の10は、それより多く拒否を押す人は止めを使わないのと同じで、
    /// 大きな数を打ち間違えて事実上止まらないのに気付かない、を避けるため
    /// </summary>
    public int ApiRefusalLimit
    {
        get => _apiRefusalLimit;
        set
        {
            var clamped = Clamped(value, 0, 10, "止めるまでの拒否の回数", " 回", nameof(ApiRefusalLimit));
            if (SetField(ref _apiRefusalLimit, clamped))
            {
                SaveRefusalLimitAsync(clamped).Forget();
            }
            else if (clamped != value)
            {
                OnPropertyChanged();
            }
        }
    }

    private async Task SaveRefusalLimitAsync(int limit)
    {
        // 0 は「覚えない」：今の止めと数えた回数も消す（0 は今までと同じに毎回聞く形。止めの記録を残すと、上限を戻したときに人が見ていない止めが生き返る）
        var saved = await SaveApiClientsAsync(list => list with
        {
            RefusalLimit = limit,
            Refusals = limit == 0 ? [] : list.Refusals ?? [],
        });

        // 一覧を書いた後の値で出し直す（API が止まっていると、読み直しの知らせが来ない）
        if (saved)
        {
            LoadApiClients();
        }
    }

    /// <summary>止めているソフトの一覧と上限を、控えから出し直す（同じなら作り直さない）。</summary>
    private void LoadApiBlocked(ApiClientList list)
    {
        if (_apiRefusalLimit != list.RefusalLimit)
        {
            _apiRefusalLimit = Math.Max(0, list.RefusalLimit);
            OnPropertyChanged(nameof(ApiRefusalLimit));
        }

        // 回数が上限に届いていない（1〜2回拒否した）ソフトは出さない：まだ窓は出るので、人が外す物が無い。数だけ控えに覚える
        var blocked = list.RefusalLimit <= 0
            ? []
            : (list.Refusals ?? []).Where(refusal => refusal is not null && refusal.BlockedAt is not null && !string.IsNullOrEmpty(refusal.Name)).ToList();
        if (blocked.Count == ApiBlockedClients.Count && blocked.Zip(ApiBlockedClients).All(pair => pair.Second.Record == pair.First))
        {
            return;
        }

        ApiBlockedClients.Clear();
        foreach (var refusal in blocked)
        {
            ApiBlockedClients.Add(new ApiBlockedRow(refusal, UnblockApiClient));
        }

        OnPropertyChanged(nameof(HasApiBlockedClients));
    }

    /// <summary>止めを外す：回数も0に戻す（記録ごと消す）。次の求めでまた窓が出る。確かめは出さない（取り返しがつく：また拒否すれば止まる）。</summary>
    private void UnblockApiClient(ApiBlockedRow row)
    {
        ApiBlockedClients.Remove(row);
        OnPropertyChanged(nameof(HasApiBlockedClients));
        var record = row.Record;
        SaveApiClientsAsync(list => list with
        {
            Refusals = (list.Refusals ?? []).Where(refusal => refusal is not null && !refusal.IsSame(record.Name, record.ExePath, record.Origin)).ToList(),
        }).Forget();
    }

    /// <summary>種類のチェックを変えたら、そのソフトの権限を書き換え、動いている API にすぐ読み直させる。</summary>
    private void ChangeApiClientScope(ApiClientRow row, ApiScopeChoice choice)
        => SaveApiClientsAsync(list => list with
        {
            Clients = list.Clients.Select(client => client.Id != row.Id
                ? client
                : client with
                {
                    Scopes = choice.IsChecked
                        ? ApiScopes.All.Where(scope => scope == choice.Scope || client.Scopes.Contains(scope)).ToList()
                        : client.Scopes.Where(scope => scope != choice.Scope).ToList(),
                }).ToList(),
        }).Forget();

    /// <summary>
    /// 一組の種類をまとめて許す・外す。1回の書き込みにして読み直しも1回（1つずつ書くと、そのたびに動いている API が読み直す）。
    /// 並べ直しは <see cref="ApiScopes.All"/> の順で、別の組の許しは残す
    /// </summary>
    private void SetApiClientScopes(ApiClientRow row, IReadOnlyList<string> group, bool allow)
        => SaveApiClientsAsync(list => list with
        {
            Clients = list.Clients.Select(client => client.Id != row.Id
                ? client
                : client with
                {
                    Scopes = ApiScopes.All.Where(scope => group.Contains(scope) ? allow : client.Scopes.Contains(scope)).ToList(),
                }).ToList(),
        }).Forget();

    /// <summary>取り消しの確かめ（試験で差し替える）。true なら取り消す。</summary>
    internal Func<ApiClientRow, bool> ConfirmRevokeApiClient { get; set; } = row => Services.Notice.Show(
        $"「{row.Name}」の許可を取り消します。\n\n"
        + "このソフトは、もう一度許可を求めて許可されるまでAPIを使えません。元に戻せません。",
        "許可の取り消し",
        System.Windows.MessageBoxButton.OKCancel,
        System.Windows.MessageBoxImage.Question,
        System.Windows.MessageBoxResult.Cancel, labels: new(Yes: "取り消す")) == System.Windows.MessageBoxResult.OK;

    private void RevokeApiClient(ApiClientRow row)
    {
        if (!ConfirmRevokeApiClient(row))
        {
            return;
        }

        ApiClients.Remove(row);
        OnPropertyChanged(nameof(HasApiClients));

        // 取り消しても値は残るので、情報が残っていれば「残っている情報」の行に移して残す
        ApplyApiExtensions(_apiExtensionUsage);
        SaveApiClientsAsync(list => list with { Clients = list.Clients.Where(client => client.Id != row.Id).ToList() }).Forget();
    }

    internal async Task<bool> SaveApiClientsAsync(Func<ApiClientList, ApiClientList> change)
    {
        try
        {
            await _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.ChangeApiClients(change));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Core.Diagnostics.AppLog.Error("設定画面：つないでいるソフトの保存", exception);

            // 行は先に消す・変える（取り消しなど）ので、保存してある一覧へ戻す。戻さないと、取り消せていないのに消えて見える
            LoadApiClients();
            ShowApiFailure("APIの設定を保存できませんでした", "APIの設定を保存できなかったので、変える前のままです。", exception);
            return false;
        }

        // 取り消し・権限の変更は、見張りの知らせを待たずに効かせる
        _services.Api.ReloadClients();
        return true;
    }

    private void OnApiStateChanged() => RunOnUiThread(() =>
    {
        OnPropertyChanged(nameof(ApiStatusText));

        // 止めると聞いている列も捨てるので、「許可を待っています」を出し直す（中身が同じなら作り直さない）
        LoadApiClients();
    });

    /// <summary>API が動いているか（1行）。始められなかったときは、次にすることを言う。</summary>
    public string ApiStatusText => _services.Api.State switch
    {
        ApiRunState.Running => $"ポート {_services.Api.Port} で動いています。",
        ApiRunState.Starting => "起動しています…",
        ApiRunState.Failed => $"ポート {_services.Api.Port} で待ち受けられませんでした。ほかのアプリが使っているときは、ポートを変えてください。",
        _ => "止まっています。",
    };

    /// <summary>
    /// <c>http://localhost:5173</c> の形（http か https・パスとクエリの無いオリジン）だけを受け、ブラウザが送る形にそろえる。
    /// 読めなければ null。
    /// </summary>
    internal static string? NormalizeOrigin(string text)
        => Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https"
            && uri.AbsolutePath == "/" && uri.Query.Length == 0 && uri.Fragment.Length == 0
            && string.IsNullOrEmpty(uri.UserInfo)
            ? uri.GetLeftPart(UriPartial.Authority)
            : null;

    private void AddApiOrigin()
    {
        if (NormalizeOrigin(_newApiOrigin) is not { } origin)
        {
            ApiOriginNotice = "http://localhost:5173 の形で入力してください。";
            return;
        }

        if (ApiOrigins.Any(row => string.Equals(row.Origin, origin, StringComparison.OrdinalIgnoreCase)))
        {
            ApiOriginNotice = "既にあります。";
            return;
        }

        ApiOrigins.Add(new ApiOriginRow(origin, RemoveApiOrigin));
        NewApiOrigin = string.Empty;
        SaveApiAsync(settings => settings with
        {
            AllowedOrigins = settings.AllowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase)
                ? settings.AllowedOrigins
                : [.. settings.AllowedOrigins, origin],
        }).Forget();
    }

    private void RemoveApiOrigin(ApiOriginRow row)
    {
        ApiOrigins.Remove(row);
        SaveApiAsync(settings => settings with
        {
            AllowedOrigins = settings.AllowedOrigins.Where(origin => !string.Equals(origin, row.Origin, StringComparison.OrdinalIgnoreCase)).ToList(),
        }).Forget();
    }

    internal async Task<bool> SaveApiAsync(Func<ApiSettings, ApiSettings> change)
    {
        try
        {
            await _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.ChangeApiSettings(change));
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Core.Diagnostics.AppLog.Error("設定画面：APIの設定の保存", exception);
            ShowStoredApiSettings();
            ShowApiFailure("APIの設定を保存できませんでした", "APIの設定を保存できなかったので、変える前のままです。", exception);
            return false;
        }
    }

    /// <summary>
    /// API の欄の保存・消す失敗は窓で知らせる（ほかの設定の保存の失敗と同じ）。見出しの右の灰色の1行では、
    /// 許可を取り消したつもりで残っている事に気付けなかった
    /// </summary>
    private static void ShowApiFailure(string title, string lead, Exception exception)
        => Services.Notice.Show(
            lead + "\n\n" + Core.Services.FailureText.Cause(exception),
            title,
            System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Warning);

    private string _apiTokenNotice = string.Empty;

    /// <summary>トークンを作り直した後の1行（外のツールに次にしてもらうこと）。</summary>
    public string ApiTokenNotice
    {
        get => _apiTokenNotice;
        private set => SetField(ref _apiTokenNotice, value);
    }

    private RelayCommand? _renewApiToken;

    /// <summary>
    /// トークンを作り直す（前の Chmonos.Api.exe の --new-token の代わり。ユーザ判断）。
    /// トークンが漏れたかもしれないときに、今のトークンを使えなくする。動いていれば新しいトークンで待ち受け直す
    /// </summary>
    public RelayCommand RenewApiTokenCommand => _renewApiToken ??= new RelayCommand(() => RenewApiTokenAsync().Forget());

    internal async Task RenewApiTokenAsync()
    {
        try
        {
            await _services.Api.RenewTokenAsync();
            ApiTokenNotice = "トークンを作り直しました。ツールには、保存先のapi.jsonから読み直させてください。";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Core.Diagnostics.AppLog.Error("API のトークンを作り直す", exception);
            ApiTokenNotice = "トークンを作り直せませんでした。保存先のフォルダに書き込めるかを確認してください。";
        }
    }

    /// <summary>オン・オフとポートは、保存できたらすぐ API に当てる（許可するオリジンは API が設定のファイルを見て読み直す）。</summary>
    internal async Task SaveApiAndApplyAsync(Func<ApiSettings, ApiSettings> change)
    {
        if (await SaveApiAsync(change))
        {
            await _services.Api.ApplyAsync();
        }
    }

}

/// <summary>
/// つないでいるソフトの1行（名前・exe かオリジン・最後に使った日時・書き込みの種類のチェック・取り消す）。
/// </summary>
public sealed class ApiClientRow
{
    private readonly ApiClientRecord _record;

    public ApiClientRow(ApiClientRecord record, Action<ApiClientRow, ApiScopeChoice> scopeChanged, Action<ApiClientRow> revoke,
        Action<ApiClientRow, IReadOnlyList<string>, bool>? setMany = null)
    {
        _record = record;
        Scopes = ApiScopes.Writes.Select(scope => new ApiScopeChoice(scope, record.Scopes?.Contains(scope) == true, choice => scopeChanged(this, choice))).ToList();
        Watches = ApiScopes.Watches.Select(scope => new ApiScopeChoice(scope, record.Scopes?.Contains(scope) == true, choice => scopeChanged(this, choice))).ToList();
        RevokeCommand = new RelayCommand(() => revoke(this));

        // 変更する操作と知らせる操作は別の組にする（データを変えるかどうかが違うので、片方を許すつもりでもう片方まで動かさない）
        void SetGroup(IReadOnlyList<ApiScopeChoice> group, bool on)
        {
            foreach (var choice in group)
            {
                choice.SetCheckedWithoutSaving(on);
            }

            setMany?.Invoke(this, [.. group.Select(choice => choice.Scope)], on);
        }

        AllowAllScopesCommand = new RelayCommand(() => SetGroup(Scopes, true));
        ClearAllScopesCommand = new RelayCommand(() => SetGroup(Scopes, false));
    }

    public RelayCommand AllowAllScopesCommand { get; }

    public RelayCommand ClearAllScopesCommand { get; }

    public string Id => _record.Id;

    /// <summary>人に見せる名前（同じ名前の別のソフトとして許した行は「〇〇 2」）。</summary>
    public string Name => _record.ShownName;

    /// <summary>実行ファイル（確かめられなかったときはそう書く）。ブラウザのページならオリジンも添える。止めた行の一覧も同じ形。</summary>
    public string WhereText => _record.Origin is { } origin
        ? $"{_record.ExePath ?? "実行ファイルは確かめられませんでした"}\n{origin}"
        : _record.ExePath ?? "実行ファイルは確認できませんでした";

    /// <summary>manifest に書いた版（無ければ null で行を出さない）。同じ名前の行を見分ける手掛かりにする。</summary>
    public string? VersionText => _record.Version is { } version ? $"バージョン {version}" : null;

    public bool HasVersion => VersionText is not null;

    /// <summary>実行ファイルの場所（長ければ間を省いて1行。PathLine）。引けなかった行は null で、下の1行を出す。</summary>
    public string? ExePath => _record.ExePath;

    public bool HasExePath => _record.ExePath is not null;

    public string ExeMissingText => "実行ファイルは確認できませんでした";

    /// <summary>ブラウザのページのオリジン（それ以外は null で行を出さない）。</summary>
    public string? Origin => _record.Origin;

    public bool HasOrigin => _record.Origin is not null;

    public string LastUsedText => _record.LastUsedAt is { } used
        ? $"最後に使った日時：{used.ToLocalTime():yyyy/MM/dd HH:mm}"
        : "まだ使っていません";

    public IReadOnlyList<ApiScopeChoice> Scopes { get; }

    /// <summary>知らせる操作のチェック（plan 44。全部の種類を並べ、許している物にチェック。外すとその場で購読も止まる）。</summary>
    public IReadOnlyList<ApiScopeChoice> Watches { get; }

    public RelayCommand RevokeCommand { get; }

    /// <summary>許した項目と、聞き直しを待っているか（plan 44 の②）。</summary>
    public ApiClientMenu Menu { get; init; } = ApiClientMenu.None;

    /// <summary>起動を許していて、まだ外していない（［起動を外す］を出す）。起動できる控えがある行だけ。</summary>
    public bool CanRemoveLaunch => Chmonos.Api.PluginLaunches.IsAllowed(_record);

    public RelayCommand RemoveLaunchCommand { get; init; } = new(() => { });

    /// <summary>元に戻せない変更を確認せずに行う（確認の窓で［信頼して実行］を押した。docs/spec/local-api-organize.md）。</summary>
    public bool IsTrusted => _record.Trusted;

    public RelayCommand ForgetTrustCommand { get; init; } = new(() => { });

    /// <summary>
    /// MCP の通訳の行か（「AI に見せる」のチェックを出す）。通訳は名前に「（MCP）」を添えて名乗る（docs/spec/mcp.md「許し」）。
    /// ほかのソフトには出さない：API はどのソフトにも非表示・R-18 を返すので、切のチェックが並ぶと守られていると読める。
    /// 名前は名乗りなので、ほかのソフトが同じ名前を名乗るとチェックが出るが、そのソフトは元から全部読めるので漏れは増えない
    /// </summary>
    public bool IsMcp => _record.Name.EndsWith(McpNameSuffix, StringComparison.Ordinal);

    /// <summary>通訳が名前に添える印（Chmonos.Mcp の <c>ChmonosBridge.ClientNameFrom</c> の中の定数と同じ。あちらは関数の中の定数で見えないので写す。切り詰めても印は残る）。</summary>
    internal const string McpNameSuffix = "（MCP）";

    /// <summary>「非表示の商品も AI に見せる」（MCP の通訳だけが読む。既定は切）。</summary>
    public ApiAiShowChoice ShowHiddenToAi { get; init; } = new(false, _ => { });

    /// <summary>「R-18 の商品も AI に見せる」（R-18 を表示しない設定の時に効く。既定は切）。</summary>
    public ApiAiShowChoice ShowAdultToAi { get; init; } = new(false, _ => { });

    /// <summary>このソフトの名前空間に残っている情報の量と「情報を消す」。名前空間を名乗っていない・情報が無ければ出さない。</summary>
    public ApiExtensionInfo Extension { get; init; } = new(null, string.Empty, _ => Task.CompletedTask);

    /// <summary>同じ記録・同じ項目・同じ聞き直しの状態を映しているか（作り直すかを決める）。</summary>
    internal bool Matches(ApiClientRecord record, IReadOnlyList<Chmonos.Query.PluginMenuItemRef> menu, bool pending)
        => Menu.IsPending == pending && Chmonos.Api.PluginMenus.Same(Menu.Items, menu)
            && CanRemoveLaunch == Chmonos.Api.PluginLaunches.IsAllowed(record) && IsTrusted == record.Trusted
            && _record.ShowHiddenToAi == record.ShowHiddenToAi && _record.ShowAdultToAi == record.ShowAdultToAi
            && (_record == record
                || (_record.Id == record.Id && _record.Name == record.Name && _record.NameNumber == record.NameNumber && _record.Version == record.Version && _record.ExePath == record.ExePath && _record.Origin == record.Origin
                    && _record.Namespace == record.Namespace && _record.LastUsedAt == record.LastUsedAt && (_record.Scopes ?? []).SequenceEqual(record.Scopes ?? [])));
}

/// <summary>
/// つないでいるソフトが許された、メニューに足す項目（plan 44 の②・docs/spec/plugins-menu.md）。許し直しの窓と同じ行の形で並べ
/// （名前は下の段なら「親 ▸ 子」・表示する場所・渡す情報）、32個まであるので畳む。聞き直しを待っていれば、そう言う
/// </summary>
public sealed class ApiClientMenu
{
    private readonly string _clientId;
    private readonly ISet<string> _expanded;

    public ApiClientMenu(string clientId, IReadOnlyList<Chmonos.Query.PluginMenuItemRef> items, bool pending, ISet<string> expanded, Action remove)
    {
        _clientId = clientId;
        _expanded = expanded;
        Items = items;
        IsPending = pending;

        // 押せる項目ごとに1行（子を持つ項目は段を開くだけなので行にしない。許し直しの窓の「追加する項目」と同じ数え方）
        Lines = Chmonos.Api.PluginMenus.Diff([], items).Added.Select(line => PluginMenuApprovalViewModel.Line(line, withNeeds: true)).ToList();
        RemoveCommand = new RelayCommand(remove);
    }

    /// <summary>宣言の無いソフト（何も出さない）。</summary>
    public static ApiClientMenu None { get; } = new(string.Empty, [], false, new HashSet<string>(), () => { });

    internal IReadOnlyList<Chmonos.Query.PluginMenuItemRef> Items { get; }

    public IReadOnlyList<PluginMenuApprovalLine> Lines { get; }

    public bool HasItems => Lines.Count > 0;

    public string Title => $"メニューの項目（{Lines.Count}）";

    /// <summary>項目の宣言を人に聞いている（窓を出す前の列にある・窓を出している）。</summary>
    public bool IsPending { get; }

    /// <summary>
    /// 聞き直しを待っている知らせ。前に許した項目があれば、許すまでは今の項目のまま出すことも言う
    /// （一覧が古いのか新しいのかを取り違えないように）
    /// </summary>
    public string PendingText => !IsPending
        ? string.Empty
        : HasItems ? "項目の変更の許可を待っています。許可するまでは今の項目のままです。" : "メニューの項目の許可を待っています。";

    public bool IsVisible => HasItems || IsPending;

    /// <summary>開いているか（行を作り直しても保つ。<see cref="SettingsViewModel"/> の集合に持つ）。</summary>
    public bool IsExpanded
    {
        get => _expanded.Contains(_clientId);
        set
        {
            if (value)
            {
                _expanded.Add(_clientId);
            }
            else
            {
                _expanded.Remove(_clientId);
            }
        }
    }

    /// <summary>項目だけを外す（トークンと書き込みの種類は残す）。</summary>
    public RelayCommand RemoveCommand { get; }
}

/// <summary>名前空間ごとの情報の量（読み直しの結果）。</summary>
internal sealed record ApiExtensionUsageEntry(string Namespace, string Name, Core.Storage.ExtensionUsage Usage);

/// <summary>
/// ソフト1つの情報の量（「情報 n 件・12 KB」）と「情報を消す」。名前空間が無い（名乗っていない）か情報が無ければ出さない。
/// 件は付け先の数（商品・改変・ファイル・ショップ・全体のうち、値かメモ欄のあるもの）
/// </summary>
public sealed class ApiExtensionInfo : ViewModelBase
{
    private Core.Storage.ExtensionUsage _usage = new(0, 0);

    public ApiExtensionInfo(string? ns, string softwareName, Func<ApiExtensionInfo, Task> delete)
    {
        Namespace = ns;
        SoftwareName = softwareName;
        DeleteCommand = new RelayCommand(() => delete(this).Forget());
    }

    public string? Namespace { get; }

    public string SoftwareName { get; }

    internal Core.Storage.ExtensionUsage Usage => _usage;

    /// <summary>「情報 3件・12 KB」。大きさは値とメモ欄のファイルの合計（宣言は含めない）。</summary>
    public string CountText => $"情報 {_usage.Targets:N0} 件・{Core.Models.DisplayText.Size(_usage.Bytes)}";

    public bool HasInfo => Namespace is not null && _usage.Targets > 0;

    public RelayCommand DeleteCommand { get; }

    internal void Update(Core.Storage.ExtensionUsage? usage)
    {
        var next = usage ?? new Core.Storage.ExtensionUsage(0, 0);
        if (next == _usage)
        {
            return;
        }

        _usage = next;
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HasInfo));
    }
}

/// <summary>許可を取り消したソフトの、残っている情報の行。</summary>
public sealed class ApiExtensionLeftoverRow(string name, ApiExtensionInfo extension)
{
    public string Name { get; } = name;

    public ApiExtensionInfo Extension { get; } = extension;
}

/// <summary>止めているソフトの1行（名前・exe かオリジン・止めた日時・止めを外す）。</summary>
public sealed class ApiBlockedRow
{
    public ApiBlockedRow(ApiClientRefusal record, Action<ApiBlockedRow> unblock)
    {
        Record = record;
        UnblockCommand = new RelayCommand(() => unblock(this));
    }

    internal ApiClientRefusal Record { get; }

    public string Name => Record.Name;

    /// <summary>つないでいるソフトの行と同じ書き方。</summary>
    public string WhereText => Record.Origin is { } origin
        ? $"{Record.ExePath ?? "実行ファイルは確かめられませんでした"}\n{origin}"
        : Record.ExePath ?? "実行ファイルは確認できませんでした";

    public string BlockedText => $"止めた日時：{(Record.BlockedAt ?? Record.LastRefusedAt).ToLocalTime():yyyy/MM/dd HH:mm}";

    public RelayCommand UnblockCommand { get; }
}

/// <summary>許可する Web ページの1行。</summary>
public sealed class ApiOriginRow
{
    public ApiOriginRow(string origin, Action<ApiOriginRow> remove)
    {
        Origin = origin;
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public string Origin { get; }

    public RelayCommand RemoveCommand { get; }
}

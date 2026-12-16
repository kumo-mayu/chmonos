using Chmonos.Api;
using Chmonos.Core.Models;

namespace Chmonos.App.ViewModels;

/// <summary>起動のコマンドラインの1行（引数なら字下げして出す）。</summary>
public sealed record ApiClientLaunchLine(string Text, bool IsArgument)
{
    /// <summary>
    /// 一覧の項目の読み上げの名前は項目の ToString から作られる。record の既定の形（「ApiClientLaunchLine { Text = … }」）が
    /// 読まれていたので、行の字そのものにする（2026-12-03 に UI Automation で見た）
    /// </summary>
    public override string ToString() => Text;
}

/// <summary>書き込みか見張りの種類1つのチェック（許しの窓と、設定の「つないでいるソフト」の行）。</summary>
public sealed class ApiScopeChoice : ViewModelBase
{
    private bool _isChecked;

    public ApiScopeChoice(string scope, bool isChecked, Action<ApiScopeChoice>? changed = null)
    {
        Scope = scope;
        _isChecked = isChecked;
        _changed = changed;
    }

    private readonly Action<ApiScopeChoice>? _changed;

    /// <summary>
    /// チェックだけを動かし、変更の通知は出さない。「すべて許可」「すべて外す」が、11個のチェックを1個ずつ書かずに
    /// 1回の書き込みにするため（行は書き込みの後に作り直される）
    /// </summary>
    internal void SetCheckedWithoutSaving(bool value)
    {
        _isChecked = value;
        OnPropertyChanged(nameof(IsChecked));
    }

    /// <summary>種類の名前（<see cref="ApiScopes"/>）。</summary>
    public string Scope { get; }

    public string Label => ApiScopes.Label(Scope);

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (SetField(ref _isChecked, value))
            {
                _changed?.Invoke(this);
            }
        }
    }
}

/// <summary>
/// 設定の「つないでいるソフト」の「AI に見せる」のチェック1つ（docs/spec/mcp.md「表示の設定」）。変えたらその場で書く（行は書いた後に作り直される）。
/// </summary>
public sealed class ApiAiShowChoice(bool isChecked, Action<bool> changed) : ViewModelBase
{
    private bool _isChecked = isChecked;

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (SetField(ref _isChecked, value))
            {
                changed(value);
            }
        }
    }
}

/// <summary>manifest の欄1つ（許しの窓の「このソフトが置く情報」の行）。</summary>
public sealed record ApiClientApprovalField(string Label, bool Editable);

/// <summary>同じ名前の前のソフト1つ（置き換える行を選ぶラジオ。選べるのは1つだけ）。</summary>
public sealed class ApiClientSameNameChoice(string id, string name, string exePath) : ViewModelBase
{
    public string Id { get; } = id;

    public string Name { get; } = name;

    public string ExePath { get; } = exePath;

    private bool _isChecked;

    public bool IsChecked
    {
        get => _isChecked;
        set => SetField(ref _isChecked, value);
    }
}

/// <summary>
/// ソフトが API の許しを求めてきたときの窓（plan 31）。名乗った名前・接続を開いた exe・ブラウザならオリジンを見せ、
/// 求められた書き込みの種類から、人が許す物を選ぶ。読み取りは許せばいつもできる。
/// 名前はソフトが名乗った物で本人の確かめにならないので、そう書く（exe のパスで見分けてもらう）
/// </summary>
public sealed class ApiClientApprovalViewModel : ViewModelBase
{
    public ApiClientApprovalViewModel(ApiClientRequestInfo request)
    {
        // 送り直しの窓は行の番号付きの名前（「〇〇 2」）。初回の求めは名乗った名前
        Name = request.ShownName ?? request.Name;
        ExePathText = request.ExePath ?? "確認できませんでした";
        HasExePath = request.ExePath is not null;
        Origin = request.Origin;

        // 基本に出す身元はファイル名だけ（フルパスは詳細）。exe が無くオリジンがあるブラウザのページは、オリジンが身元
        IdentityLabel = HasExePath || !HasOrigin ? "実行ファイル" : "オリジン";
        IdentityText = request.ExePath is { } path ? FileNameOf(path) : request.Origin ?? Unknown;
        IdentityVerified = HasExePath || HasOrigin;
        Replaces = request.Replaces;
        Scopes = request.Scopes.Where(ApiScopes.IsWrite).Select(scope => new ApiScopeChoice(scope, isChecked: true)).ToList();
        Watches = request.Scopes.Where(ApiScopes.IsWatch).Select(scope => new ApiScopeChoice(scope, isChecked: true)).ToList();
        LastRefusal = request.RefusalsLeft == 1;
        Namespace = request.Namespace;

        // manifest の節（docs/spec/plugin-manifest.md「窓」）
        var manifest = request.Manifest;
        var change = request.Change;
        IsUpdate = change is not null;
        Version = manifest?.Version;

        // 送り直しでは欄の変更を聞かない（欄は自分の置き場の中だけで、権限を増やさない）ので、欄の節は出さない
        Fields = IsUpdate ? [] : manifest?.Schema?.Fields.Select(field => new ApiClientApprovalField(field.Label, field.Editable == true)).ToList() ?? [];

        // メニューの項目は、許し直しの窓と同じ部品・同じ行。初回は前の宣言が無い物として比べるので追加する項目だけ、送り直しは前の宣言との違い
        var menuChange = change is not null ? change.Menu ?? new PluginMenuChange([], [], [])
            : manifest?.Menu is { } menu ? PluginMenus.Diff([], menu) : new PluginMenuChange([], [], []);

        // 基本には項目名と表示する場所だけを出し、渡す情報は詳細へ逃がす（ユーザ判断 2026-12-11）
        MenuLines = new PluginMenuChangeLines(menuChange, withNeeds: false);
        MenuNeedsLines = menuChange.Added.Concat(menuChange.Changed)
            .Select(line => new PluginMenuApprovalLine(PluginMenuApprovalViewModel.LabelOf(line), PluginMenuApprovalViewModel.NeedsText(line))).ToList();

        // 前から許している種類は、チェックを並べずに1行で言う（送り直しの窓は増えた種類だけを選ばせる）
        KeptText = change is { KeptScopes.Count: > 0 } ? $"許可済み：{string.Join("・", change.KeptScopes.Select(ApiScopes.Label))}" : null;

        // 起動するのは接続から引いた exe だけ。exe を引けない・ブラウザのページなら起動できないので出さない（決めた事 13）。
        // 送り直しでは、起動が増えた・変わった時だけ節を出す。exe が変わったなら、起動するのは今の exe
        HasLaunch = change is not null ? change.LaunchChanged : manifest?.Launch is not null;
        var launchExe = change?.ExeAfter ?? request.ExePath;
        LaunchCommandLine = HasLaunch && manifest?.Launch is { } launch && launchExe is { } exe && PluginLaunches.IsLaunchable(request.Origin, exe)
            ? string.Join(" ", new[] { exe }.Concat(launch.Args).Select(CommandLineSplitter.Quote))
            : null;
        LaunchCommandLines = LaunchCommandLine is null
            ? []
            : [.. CommandLineSplitter.Split(LaunchCommandLine).Select((text, index) => new ApiClientLaunchLine(text, index > 0))];
        LaunchExeBefore = change is { ExeChanged: true } ? change.ExeBefore ?? Unknown : null;
        LaunchExeAfter = launchExe ?? Unknown;

        // 送り直しで名前を変えた（ユーザ判断 2026-12-01）。見出しは許した時の名前のまま（人が知っている方）で、節で「旧 → 新」を並べる
        RenameText = change is { NameChanged: true } ? $"{change.NameBefore} → {change.NameAfter}" : null;

        // 名前が同じで場所の違う前のソフト（2026-12-16・docs/spec/api-clients.md「同じ名前のソフト」）。置き換えか別のソフトかを人が選ぶ。
        // 置き換える行の既定は最後に許した行（並びは許した順）。ボタンはどちらも既定にしない（Enter は［拒否］のまま）
        SameNames = [.. (request.SameName ?? []).Select(row => new ApiClientSameNameChoice(row.Id, row.ShownName, row.ExePath ?? Unknown))];
        if (SameNames.Count > 0)
        {
            SameNames[^1].IsChecked = true;
            SameNameText = $"前に許可した「{request.Name}」と同じ名前です。";
        }

        var previous = request.Claim?.Owner;
        switch (request.Claim?.Claim)
        {
            case NamespaceClaim.Moved:
            {
                // 違う方を並べる。ブラウザのページはオリジンを主にし、オリジンが同じで exe だけ違う（ブラウザを入れ直した）なら exe を並べる
                var byOrigin = (previous?.Origin is not null || request.Origin is not null)
                    && !string.Equals(previous?.Origin, request.Origin, StringComparison.OrdinalIgnoreCase);
                var before = byOrigin ? previous?.Origin : previous?.ExePath;
                var after = byOrigin ? request.Origin : request.ExePath;
                IsMoved = true;

                // exe もオリジンも引けない同じ名前の求め直しは、同じ行の置き換えでもある。前のトークンの文は知らせの段にあるので重ねない
                Replaces = false;
                MovedBeforeLabel = byOrigin ? "前のオリジン" : "前の実行ファイル";
                MovedAfterLabel = byOrigin ? "今のオリジン" : "今の実行ファイル";
                MovedBefore = before ?? Unknown;
                MovedAfter = after ?? Unknown;

                // どちらかが引けなければ「違う」とも言えない（同じとみなす手掛かりが無いので、知らせて人が決める）
                MovedText = before is null || after is null
                    ? "前に許可したソフトと同じか確認できません。"
                    : byOrigin ? "前に許可した時とオリジンが違います。" : "前に許可した時と実行ファイルの場所が違います。";
                break;
            }

            case NamespaceClaim.Left:
                IsLeft = true;
                HasPreviousOwner = previous is not null;
                PreviousName = previous?.Name ?? string.Empty;
                PreviousPlace = previous?.Origin ?? previous?.ExePath ?? Unknown;
                PreviousReleasedText = previous?.ReleasedAt is { } released ? $"許可を取り消した日：{released.ToLocalTime():yyyy/MM/dd}" : null;
                LeftEntriesText = $"情報 {request.NamespaceEntries:N0} 件";
                break;
        }
    }

    private const string Unknown = "確認できませんでした";

    /// <summary>名前が同じで場所の違う、前に許したソフト（無ければ空で節もボタンも出さない）。</summary>
    public IReadOnlyList<ApiClientSameNameChoice> SameNames { get; }

    public bool HasSameName => SameNames.Count > 0;

    /// <summary>前の行が2つ以上：置き換える行を選ばせる（1つなら選ぶ物が無いので、前の場所を1行で並べる）。</summary>
    public bool HasManySameNames => SameNames.Count > 1;

    public string SameNameText { get; } = string.Empty;

    /// <summary>前の行が1つの時の、その場所。</summary>
    public string SameNameBefore => SameNames.Count == 1 ? SameNames[0].ExePath : string.Empty;

    /// <summary>［置き換えて許可］を押した（押していなければ別のソフトとして許す）。</summary>
    private bool _replace;

    /// <summary>［置き換えて許可］が押された：選んだ前の行を置き換えて許す。</summary>
    public void ChooseReplace() => _replace = true;

    /// <summary>ソフトが名乗った版（manifest の version。無ければ null）。</summary>
    public string? Version { get; }

    /// <summary>manifest の欄の宣言（表示名と、人も直せるか）。チェックは無い：欄は自分の名前空間の中だけで、権限を増やさない。</summary>
    public IReadOnlyList<ApiClientApprovalField> Fields { get; }

    public bool HasFields => Fields.Count > 0;

    /// <summary>欄の節の1行の要約（一覧は詳細へ。欄は64個まで並ぶので、数が先に分かると長さの見当が付く）。編集可が無ければ括弧は付けない。</summary>
    public string FieldsText
    {
        get
        {
            var editable = Fields.Count(entry => entry.Editable);
            return editable > 0 ? $"専用の欄を{Fields.Count}個（うち{editable}個は編集可）" : $"専用の欄を{Fields.Count}個";
        }
    }

    /// <summary>manifest のメニューの項目（許し直しの窓と同じ部品で出す。初回なので追加する項目だけ）。</summary>
    public PluginMenuChangeLines MenuLines { get; }

    public IReadOnlyList<PluginMenuApprovalLine> MenuItems => MenuLines.Added;

    public bool HasMenu => !MenuLines.IsEmpty;

    /// <summary>manifest が起動を求めた（起動できるかに関わらず節を出す。起動できなければ、そう言う）。</summary>
    public bool HasLaunch { get; }

    /// <summary>押した時に起動するコマンドライン全体（exe と引数。台本の中身は確かめられないので全体を見せる）。起動できない・求めていなければ null。</summary>
    public string? LaunchCommandLine { get; }

    /// <summary>
    /// コマンドラインを引数ごとの行に分けた物（1行目は実行ファイル、2行目からは引数）。窓は1行ずつ並べ、引数の途中では折り返さない
    /// （「-Store」の「-」の後で切れて別の語に読めた。ユーザ判断 2026-12-01）。1つの引数が幅を超えた時だけ、その中で折り返す
    /// </summary>
    public IReadOnlyList<ApiClientLaunchLine> LaunchCommandLines { get; }

    /// <summary>起動できる行（exe を引けない・ブラウザのページ・UNC は起動できないので、基本には何も出さない）。</summary>
    public bool CanLaunch => LaunchCommandLine is not null;

    /// <summary>基本の1行。コマンドの引数は詳細へ。</summary>
    public string LaunchText => "メニューを押した時に、このソフトを起動します。";

    /// <summary>詳細に出す起動の引数（実行ファイルは身元の欄と同じ物なので繰り返さない）。</summary>
    public IReadOnlyList<ApiClientLaunchLine> LaunchArgLines => LaunchCommandLines.Skip(1).ToList();

    public bool HasLaunchArgs => LaunchArgLines.Count > 0;

    /// <summary>メニューの項目ごとの渡す情報（詳細に出す）。</summary>
    public IReadOnlyList<PluginMenuApprovalLine> MenuNeedsLines { get; }

    public bool HasMenuNeeds => MenuNeedsLines.Count > 0;

    /// <summary>基本に出す身元の見出し（実行ファイル。exe が無くオリジンがあれば「オリジン」）。</summary>
    public string IdentityLabel { get; }

    /// <summary>基本に出す身元（実行ファイルはファイル名だけ。確かめられなければその旨）。</summary>
    public string IdentityText { get; }

    /// <summary>身元を確かめられたか（確かめられなければ注意の色で出す）。</summary>
    public bool IdentityVerified { get; }

    /// <summary>詳細にフルパスを出すか（exe を引けた時）。</summary>
    public bool ShowsExePathDetail => HasExePath;

    /// <summary>詳細にオリジンを出すか（exe があってオリジンもある時。exe が無ければ基本に出している）。</summary>
    public bool ShowsOriginDetail => HasExePath && HasOrigin;

    /// <summary>「詳細を見る」に入れる物があるか（無ければ開閉の部品ごと出さない）。</summary>
    public bool HasDetails => ShowsExePathDetail || ShowsOriginDetail || HasNamespace || HasFields || HasMenuNeeds || HasLaunchArgs;

    private static string FileNameOf(string path)
    {
        var name = System.IO.Path.GetFileName(path);
        return string.IsNullOrEmpty(name) ? path : name;
    }

    /// <summary>ソフトが名乗った名前空間（名乗らなければ null で行を出さない）。どの求めでも出す（docs/spec/local-api-extensions.md「名前空間」）。</summary>
    public string? Namespace { get; }

    public bool HasNamespace => Namespace is not null;

    /// <summary>同じ名前のソフトの今の許しがあり、exe かオリジンが違う・引けない（入れ直した見込み）。許すと前の許しと置き換わる。</summary>
    public bool IsMoved { get; }

    public string MovedText { get; } = string.Empty;

    /// <summary>並べる物の見出し（ブラウザのページでオリジンが違えば「オリジン」、ほかは「実行ファイル」）。</summary>
    public string MovedBeforeLabel { get; } = string.Empty;

    public string MovedAfterLabel { get; } = string.Empty;

    public string MovedBefore { get; } = string.Empty;

    public string MovedAfter { get; } = string.Empty;

    /// <summary>許しを取り消した前の持ち主と違うソフトが、情報の残る名前空間を名乗った。許すと残った情報を読み書きできる。</summary>
    public bool IsLeft { get; }

    /// <summary>前の持ち主の記録がある（無ければ「前のソフトを確かめられません。」）。</summary>
    public bool HasPreviousOwner { get; }

    public string PreviousName { get; } = string.Empty;

    /// <summary>前の持ち主のオリジン（ブラウザのページ）か exe。</summary>
    public string PreviousPlace { get; } = string.Empty;

    /// <summary>許しを取り消した日（記録に無ければ null で行を出さない）。</summary>
    public string? PreviousReleasedText { get; }

    public bool HasPreviousReleased => PreviousReleasedText is not null;

    public string LeftEntriesText { get; } = string.Empty;

    public string Name { get; }

    public string Heading => IsUpdate ? $"{Subject}の許可の変更" : $"{Subject}のAPI利用許可";

    /// <summary>見出しの頭（「名前」と、あれば版）。バージョンの節は作らず、見出しに畳む。</summary>
    private string Subject => Version is null ? $"「{Name}」" : $"「{Name}」 {Version} ";

    /// <summary>
    /// 許したソフトが manifest を送り直した（<c>PUT /v1/clients/me/manifest</c>）。窓には変わった所だけを出し、
    /// 変わらない節は出さずに「ほかは前に許可したままです。」と添える（docs/spec/plugin-manifest.md「窓」）
    /// </summary>
    public bool IsUpdate { get; }

    /// <summary>前から許していて今も求める種類（送り直しの窓の1行。無ければ null）。</summary>
    public string? KeptText { get; }

    /// <summary>許可済みの1行は、増えた種類を選ばせる時だけ出す（増えた種類が無い窓で許可済みを並べても、何を決めるかが分からない）。</summary>
    public bool HasKept => KeptText is not null && (HasScopes || HasWatches);

    /// <summary>「許可する変更」の節を出すか。送り直しは増えた書き込みが無ければ出さない（「読み取りだけを許可します」は嘘になる）。</summary>
    public bool ShowsWriteSection => !IsUpdate || HasScopes;

    /// <summary>起動する exe が前に許可した時と違う時の、前の exe（違わなければ null）。</summary>
    public string? LaunchExeBefore { get; }

    public bool HasLaunchExeBefore => LaunchExeBefore is not null;

    /// <summary>起動する今の exe（前と並べる時に使う）。</summary>
    public string LaunchExeAfter { get; }

    /// <summary>送り直しで変えた名前（「旧 → 新」。変えていなければ null で節を出さない）。</summary>
    public string? RenameText { get; }

    public bool HasRename => RenameText is not null;

    public string ExePathText { get; }

    /// <summary>exe が引けたか（引けなければ「確かめられませんでした」を注意の色で出す）。</summary>
    public bool HasExePath { get; }

    /// <summary>ブラウザのページから求めたときのオリジン（それ以外は null で行を出さない）。</summary>
    public string? Origin { get; }

    public bool HasOrigin => Origin is not null;

    /// <summary>前に許した同じソフト。許すと前のトークンは使えなくなる。</summary>
    public bool Replaces { get; }

    /// <summary>求められた書き込みの種類（既定はすべてチェック。外した物は許さない）。</summary>
    public IReadOnlyList<ApiScopeChoice> Scopes { get; }

    public bool HasScopes => Scopes.Count > 0;

    /// <summary>
    /// 求められた見張りの種類（plan 44。既定はすべてチェック）。見張りは書き込みではないが、使う人の操作を外へ出すので、人が選ぶ（ユーザ判断 2026-11-12）。
    /// 書き込みと分けて並べる：「変更」の下に置くと、データを変えない物まで変更に見える
    /// </summary>
    public IReadOnlyList<ApiScopeChoice> Watches { get; }

    public bool HasWatches => Watches.Count > 0;

    /// <summary>変更を求めていないときの1行。見張りを求めているなら「読み取りだけ」とは言わない（見張りも許すので、嘘になる）。</summary>
    public string NoScopesText => HasWatches ? "変更は求めていません。" : "読み取りだけを許可します。";

    /// <summary>
    /// 次に拒否すると止まるか（「あと1回」を出す）。2回以上残っているときは出さない：
    /// 毎回の窓に回数を並べると、許すかを決める文が埋もれる。知らせが要るのは、次の拒否で窓が出なくなる時だけ
    /// </summary>
    public bool LastRefusal { get; }

    /// <summary>許したときの答え（チェックした種類だけ）。</summary>
    public ApiClientDecision Approve() => new(
        true,
        Scopes.Concat(Watches).Where(choice => choice.IsChecked).Select(choice => choice.Scope).ToList(),
        ReplaceId: _replace ? SameNames.FirstOrDefault(row => row.IsChecked)?.Id : null);

    /// <summary>
    /// 止めるまでの回数に数える拒否か。数えるのは、マウス（タッチもマウスの押下として来る）で［拒否］をクリックしたときだけ（ユーザ判断 2026-11-11）。
    /// Enter・Space は数えない：窓が開くと［拒否］にフォーカスがあるので、別の所へ打っている途中のキーが当たっただけで止まり得る。
    /// Esc・×・Alt+F4 は押していない
    /// </summary>
    public bool Refused => _refusal.Refused;

    private readonly RefusalClick _refusal = new();

    /// <summary>［拒否］の上でマウスのボタンを押し下げた。</summary>
    public void NotePointerDown() => _refusal.NotePointerDown();

    /// <summary>窓でキーが押された（Enter・Space で［拒否］が押されるより先に来る）。</summary>
    public void NoteKey() => _refusal.NoteKey();

    /// <summary>［拒否］が押された。マウスのクリックなら回数に数える。ソフトへの答えはどちらも denied。</summary>
    public void Deny() => _refusal.Deny();

    /// <summary>
    /// 窓の結果を答えにする。拒否に数えるのはマウスで［拒否］をクリックしたときだけ（ユーザ判断 2026-11-11）。
    /// 閉じた・Esc は「答えなかった」：止める回数に数えると、後で決めようと閉じただけで止まってしまう
    /// </summary>
    public ApiClientDecision Decide(bool? dialogResult) => _refusal.Decide(dialogResult, Approve);
}

/// <summary>
/// 許しの窓の［拒否］を、止めるまでの回数に数えるかの見分け（許しの窓と、項目の宣言の窓で同じ数え方にする。plan 44 の②）。
/// 数えるのはマウス（タッチもマウスの押下として来る）で［拒否］をクリックしたときだけ（ユーザ判断 2026-11-11）
/// </summary>
public sealed class RefusalClick
{
    /// <summary>今の押下がマウスか（押し下げで立て、キーを押したら下ろす。押したまま外へずらして放し、後で Space を押したときに数えないように）。</summary>
    private bool _pointerPressed;

    public bool Refused { get; private set; }

    public void NotePointerDown() => _pointerPressed = true;

    public void NoteKey() => _pointerPressed = false;

    public void Deny() => Refused = _pointerPressed;

    public ApiClientDecision Decide(bool? dialogResult, Func<ApiClientDecision> approve)
        => dialogResult == true ? approve() : Refused ? ApiClientDecision.Refusal : ApiClientDecision.Dismissed;
}

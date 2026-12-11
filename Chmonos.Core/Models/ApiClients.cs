namespace Chmonos.Core.Models;

/// <summary>
/// 外から使う API に、人が許したソフトの一覧（保存先の <c>api-clients.json</c>。docs/spec/api-clients.md・plan 31）。
/// トークンそのものは持たず、ハッシュだけを控える（ファイルを読まれてもトークンにはならない）。
/// 新しいファイルなので保存先の形式の版は上げない（古い版は知らないファイルを読まず、消しもしない。data-format.md）
/// </summary>
public sealed record ApiClientList
{
    /// <summary>このファイルの形の版（保存先の形式の版とは別。中身を変えるときに上げる）。</summary>
    public int Version { get; init; } = 1;

    public IReadOnlyList<ApiClientRecord> Clients { get; init; } = [];

    /// <summary>既定の、止めるまでの拒否の回数（ユーザの言葉 2026-11-11「デフォルトで3回拒否したら止める形が良いかも」）。</summary>
    public const int DefaultRefusalLimit = 3;

    /// <summary>
    /// 続けて拒否したら止める回数（設定の「API」で変える。0 なら拒否を数えず、止めもしない）。
    /// 許しの控えと同じファイルに置く：止めの記録と同じ錠で読み書きでき、引越し・書き出しの扱いも同じになる（docs/spec/api-clients.md）
    /// </summary>
    public int RefusalLimit { get; init; } = DefaultRefusalLimit;

    /// <summary>人が［拒否］を押したソフトの記録（2026-11-11）。許可したら、そのソフトの行は消す。今ある控えに無い欄なので、読むときは null を空として受ける。</summary>
    public IReadOnlyList<ApiClientRefusal> Refusals { get; init; } = [];

    /// <summary>
    /// 名前空間を名乗って許されたソフトの記録（2026-11-29・docs/spec/local-api-extensions.md「許しを取り消した後の名前空間」）。
    /// 許しの行は取り消すと消えるが、値と宣言は残るので、前の持ち主を覚えておかないと、後から名乗った別のソフトが値を引き継げてしまう。
    /// 宣言（schema.json）ではなくここに置く：exe のパスには Windows のユーザー名が入り、ここは書き出しに入らない（宣言は入る）。
    /// 今ある控えに無い欄なので、読むときは null を空として受け、許しの行にあって記録に無い名前空間は行から埋める（<see cref="ApiNamespaceOwners.Effective"/>）
    /// </summary>
    public IReadOnlyList<ApiNamespaceOwner> NamespaceOwners { get; init; } = [];
}

/// <summary>名前空間の持ち主（今か前）1つ。トークンは無い。</summary>
public sealed record ApiNamespaceOwner
{
    public string Namespace { get; init; } = string.Empty;

    /// <summary>
    /// ソフトが名乗った名前（本人の確かめではない。画面に出すため）。今持っている間は許しの行の名前（送り直しで名前を変えると、それに合わせて書き直る）、
    /// 手放した後は手放した時の名前のまま（同じソフトかは名前でなく exe とオリジンで照らす）
    /// </summary>
    public string Name { get; init; } = string.Empty;

    public string? ExePath { get; init; }

    public string? Origin { get; init; }

    public DateTimeOffset GrantedAt { get; init; }

    /// <summary>許しの行が無くなった日時（取り消した・別の名前空間で求め直した。今も持っていれば null）。</summary>
    public DateTimeOffset? ReleasedAt { get; init; }

    /// <summary>
    /// 同じソフトか。ブラウザのページならオリジン、ほかは exe で決める（名前はソフトが自分で付けるので確かめにならない）。
    /// どちらかが引けなかった（null）なら同じとみなさない：引けない物どうしを同じとすると、どのソフトでも名乗れてしまう
    /// </summary>
    public bool IsSameSoftware(string? exePath, string? origin)
        => Origin is not null || origin is not null
            ? Origin is not null && origin is not null && string.Equals(Origin, origin, StringComparison.OrdinalIgnoreCase)
            : ExePath is not null && exePath is not null && string.Equals(ExePath, exePath, StringComparison.OrdinalIgnoreCase);
}

/// <summary>名前空間の持ち主の記録を、許しの行に合わせて保つ（許す道と設定の画面の道の両方から呼ぶ）。</summary>
public static class ApiNamespaceOwners
{
    /// <summary>
    /// 控えの記録に、許しの行から分かる持ち主を重ねた物（名前空間ごとに1つ・名前空間の順）。今の許しの行がいつも勝つ
    /// （記録の欄が無い前の控え・手で書いた控えでも、今の行を持ち主として扱う）。決まりに合わない名前空間・null の行は捨てる
    /// </summary>
    public static IReadOnlyList<ApiNamespaceOwner> Effective(ApiClientList list)
    {
        var owners = Recorded(list);
        Overlay(owners, list.Clients);
        return Sorted(owners);
    }

    /// <summary>
    /// 書き換えた後の控えに、記録を合わせる：行が名乗る名前空間はその行を持ち主にし、どの行も名乗らなくなった名前空間は
    /// 取り消した日時を付けて残す。変える前の控え（<paramref name="before"/>）の行からも埋めるので、記録の欄が無い控えの行を取り消しても記録が残る。
    /// 記録を直に書き換える操作は無いので、記録は変える前の控えから取る
    /// </summary>
    public static ApiClientList Track(ApiClientList before, ApiClientList after, DateTimeOffset now)
    {
        var owners = Recorded(before);
        Overlay(owners, before.Clients);
        var held = Overlay(owners, after.Clients);
        foreach (var (ns, owner) in owners.ToList())
        {
            if (!held.Contains(ns) && owner.ReleasedAt is null)
            {
                owners[ns] = owner with { ReleasedAt = now };
            }
        }

        return after with { NamespaceOwners = Sorted(owners) };
    }

    private static Dictionary<string, ApiNamespaceOwner> Recorded(ApiClientList list)
    {
        var owners = new Dictionary<string, ApiNamespaceOwner>(StringComparer.Ordinal);
        foreach (var owner in list.NamespaceOwners ?? [])
        {
            if (owner is not null && ExtensionNamespace.Normalize(owner.Namespace) is { } ns)
            {
                owners.TryAdd(ns, owner with { Namespace = ns, Name = owner.Name ?? string.Empty });
            }
        }

        return owners;
    }

    /// <summary>
    /// 行が名乗る名前空間の持ち主を、その行にする（同じ名前空間を2つの行が名乗る手で書いた控えは、後に許した方）。名乗られた名前空間を返す。
    /// 取り消した後の記録に同じ行が戻る事は無い（行の ID と許した日時は求め直すたびに変わる）ので、行がある限り記録を行で上書きする
    /// </summary>
    private static HashSet<string> Overlay(Dictionary<string, ApiNamespaceOwner> owners, IEnumerable<ApiClientRecord?>? clients)
    {
        var held = new HashSet<string>(StringComparer.Ordinal);
        foreach (var client in (clients ?? []).OfType<ApiClientRecord>().OrderBy(client => client.GrantedAt))
        {
            if (ExtensionNamespace.Normalize(client.Namespace) is { } ns)
            {
                held.Add(ns);
                owners[ns] = OwnerOf(client, ns);
            }
        }

        return held;
    }

    private static List<ApiNamespaceOwner> Sorted(Dictionary<string, ApiNamespaceOwner> owners)
        => [.. owners.Values.OrderBy(owner => owner.Namespace, StringComparer.Ordinal)];

    private static ApiNamespaceOwner OwnerOf(ApiClientRecord client, string ns) => new()
    {
        Namespace = ns,
        Name = client.Name ?? string.Empty,
        ExePath = client.ExePath,
        Origin = client.Origin,
        GrantedAt = client.GrantedAt,
    };
}

/// <summary>
/// 続けて拒否したソフト1つ（同じソフトの決め方は許しと同じ：名前・exe・オリジン）。トークンは無いので、名前・場所・回数・日時だけを持つ。
/// </summary>
public sealed record ApiClientRefusal
{
    public string Name { get; init; } = string.Empty;

    public string? ExePath { get; init; }

    public string? Origin { get; init; }

    /// <summary>続けて拒否した回数（許可したら行ごと消すので、0 には戻さない）。</summary>
    public int Count { get; init; }

    public DateTimeOffset LastRefusedAt { get; init; }

    /// <summary>
    /// 止めた日時（回数が上限に届いた時。止めていなければ null）。回数と上限から計算せずに持つ：
    /// 後で上限を上げても、人が見ていないうちに止めが外れて窓が出始めないように。一覧に日時も出す
    /// </summary>
    public DateTimeOffset? BlockedAt { get; init; }

    /// <summary>このソフトか（名前は大文字と小文字も分け、exe とオリジンは分けない。許しの控えと同じ）。</summary>
    public bool IsSame(string name, string? exePath, string? origin)
        => string.Equals(Name, name, StringComparison.Ordinal)
            && string.Equals(ExePath, exePath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Origin, origin, StringComparison.OrdinalIgnoreCase);
}

/// <summary>許したソフト1つ。</summary>
public sealed record ApiClientRecord
{
    /// <summary>ソフトの ID（Chmonos が作る。名乗った名前は重なり得るので、取り消しや変更はこれで指す）。</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>ソフトが名乗った名前（本人の確かめではない。窓にもそう書く）。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>許可を求める接続を開いた exe（確かめられなかったら null）。</summary>
    public string? ExePath { get; init; }

    /// <summary>ブラウザのページから求めたときのオリジン（それ以外は null）。</summary>
    public string? Origin { get; init; }

    /// <summary>
    /// 許した書き込みと見張りの種類（<see cref="ApiScopes"/> の名前）。読むのはいつも許す。
    /// 列挙ではなく文字列で持つ：種類を足すたびに保存先の形式の版を上げずに済むように（知らない名前は読むときに捨てる）
    /// </summary>
    public IReadOnlyList<string> Scopes { get; init; } = [];

    /// <summary>
    /// ソフトが求めた種類（manifest の <c>scopes</c>。docs/spec/plugin-manifest.md「askedScopes」）。許した種類（<see cref="Scopes"/>）とは別に控える：
    /// 送り直しの manifest と比べるのはこちらにし、人がチェックを外した種類を起動のたびに聞き直さないため。
    /// 今ある控えに無い欄なので、読むときは null を空として受ける（形式の版は上げない。書き出しに入らないのは行と同じ）
    /// </summary>
    public IReadOnlyList<string> AskedScopes { get; init; } = [];

    /// <summary>
    /// <see cref="AskedScopes"/> を控えた印（許した時・送り直しを書いた時に立てる）。空の <see cref="AskedScopes"/> が
    /// 「何も求めなかった（読むだけ）」か「欄の無い前の行」かを分ける：前の行は許した種類を求めた種類とみなすが、
    /// 読むだけで許した行にそうすると、人が設定で後から許した種類を、同じ空の送り直しが黙って外す（Codex の点検 2026-12-01 の 5）。
    /// <see cref="AskedScopes"/> を null のまま持たないのは、欠けた配列は空として読む決まりを崩さないため。
    /// 既定値は書き出さない：今ある控えに無い欄なので、形式の版は上げない（<see cref="LaunchRemoved"/> と同じ）
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool AskedScopesRecorded { get; init; }

    /// <summary>トークンの SHA-256（16進の小文字）。トークンは256ビットの乱数なので、塩や遅いハッシュは要らない。</summary>
    public string TokenHash { get; init; } = string.Empty;

    public DateTimeOffset GrantedAt { get; init; }

    /// <summary>最後に使った日時（まだなら null）。書くのは間引く（<c>ApiClientBook</c>）ので、分単位の目安。</summary>
    public DateTimeOffset? LastUsedAt { get; init; }

    /// <summary>
    /// 最後に出来事を取りに来た日時（<c>GET /v1/plugin/events</c>。plan 44。まだなら null）。書くのは使った日時と同じく10分ごとに間引く。
    /// 「応答していない」を決めるのは API がメモリに持つ正確な時刻で、これは次に起動するまでの目安
    /// </summary>
    public DateTimeOffset? LastPolledAt { get; init; }

    /// <summary>
    /// 人が許した、右クリックなどに足す項目の宣言（plan 44 の②・docs/spec/plugins-menu.md。まだ宣言していなければ null）。
    /// 控えに書くのは、ソフトが起動していない間も灰色で出し、宣言が変わったら人に聞き直すため（ユーザ判断 2026-11-12）。
    /// 許しの行に持たせる：取り消すと行ごと消え、求め直して行を置き換えたら宣言も消える（新しいトークンのソフトには、もう一度聞く）
    /// </summary>
    public IReadOnlyList<PluginMenuItemRecord>? Menu { get; init; }

    /// <summary>
    /// 許しを求めた時にソフトが名乗った名前空間（外のソフトの情報の置き場。docs/spec/local-api-extensions.md「名前空間」。名乗らなければ null）。
    /// 行の ID は求め直すと置き換わり、表示名はほかのソフトと重なるので、置き場はこの名前で分ける。書けるのはこの名前空間だけ
    /// </summary>
    public string? Namespace { get; init; }

    /// <summary>
    /// 人が許した起動（manifest の <c>launch</c>。docs/spec/plugin-launch.md。許していない・起動できない行なら null）。
    /// 今ある控えに無い欄なので、無ければ null として読む（形式の版は上げない）
    /// </summary>
    public ApiClientLaunchRecord? Launch { get; init; }

    /// <summary>
    /// 人が設定の［起動を外す］で、起動を外した印（docs/spec/plugin-launch.md「起動を外す」）。<see cref="Launch"/> は残す：
    /// null にすると、次の送り直しの manifest を「起動が増えた」と見て毎回窓が出る（ユーザ判断 2026-11-30）。
    /// 印がある間は、押しても起動しない。同じ形の起動が来ても聞き直さず、引数や exe が変わった時は窓で聞き、許されたら印を消す。
    /// 既定値（外していない）は書き出さない：今ある控えに無い欄なので、形式の版は上げない
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool LaunchRemoved { get; init; }

    /// <summary>
    /// 人が確かめの窓で［信頼して実行］を押した印（消す・まとめるなど元に戻せない書き込みで、次から窓を出さない。
    /// ユーザ判断 2026-12-04・docs/spec/local-api-organize.md「確かめの窓」）。設定の「つないでいるソフト」で外せる。
    /// 行に持たせる：求め直して行を置き換えた（新しいトークンの）ソフトは、もう一度選び直す。
    /// 既定値（信頼していない）は書き出さない：今ある控えに無い欄なので、形式の版は上げない
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Trusted { get; init; }

    /// <summary>
    /// 人が設定で「非表示の商品も AI に見せる」にした印（ユーザ判断 2026-12-04・docs/spec/mcp.md「表示の設定」）。読むのは MCP の通訳だけ
    /// （API はどのソフトにも非表示を印付きで返すので、ほかのソフトには効かない）。書くのは設定の画面（<c>UiCommand.ChangeApiClients</c>）だけで、
    /// 求めや manifest の欄からは付かない：AI の側が自分で隠した物を見られるようにしない。求め直して行を置き換えると、<see cref="Trusted"/> と同じく消える。
    /// 既定値は書き出さない（今ある控えに無い欄なので、形式の版は上げない）
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShowHiddenToAi { get; init; }

    /// <summary>
    /// 人が設定で「R-18 も AI に見せる」にした印（<see cref="ShowHiddenToAi"/> と同じ決まり）。設定で R-18 を表示する時は、印が無くても通訳は R-18 を見せる。
    /// 非表示と分けたのは、非表示は「間違えて登録した」「もう見ない」など人が無い物として扱うことが多く、R-18 とは性質が違うため（ユーザ判断 2026-12-04）
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShowAdultToAi { get; init; }

    /// <summary>このソフトか（名前・exe・オリジンが同じ）。</summary>
    public bool IsSame(string name, string? exePath, string? origin)
        => string.Equals(Name, name, StringComparison.Ordinal)
            && string.Equals(ExePath, exePath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Origin, origin, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// 許した起動1つ。起動するのは <see cref="ExePath"/>（許した時に接続から引いた exe。ソフトの自己申告ではない）で、
/// 押した時に <see cref="ExeSha256"/> と <see cref="ExeSize"/> で許した時と同じ物かを確かめる（場所の取り違え・更新の途中・入れ替えで違う物を起動しない）。
/// 行の <see cref="ApiClientRecord.ExePath"/> とは別に持つ：あちらは同じソフトかの見分け（拒否の数え方・名前空間の持ち主）にも使うので、起動の exe を替えても動かさない
/// </summary>
public sealed record ApiClientLaunchRecord
{
    /// <summary>起動する exe（絶対パス）。</summary>
    public string ExePath { get; init; } = string.Empty;

    /// <summary>引数（manifest の <c>args</c> のまま。商品の ID などは差し込まない）。</summary>
    public IReadOnlyList<string> Args { get; init; } = [];

    /// <summary>許した時の exe の SHA-256（16進の小文字）。空なら確かめられないので起動しない。</summary>
    public string ExeSha256 { get; init; } = string.Empty;

    /// <summary>許した時の exe の大きさ（バイト）。ハッシュを取る前に安く見分けるため。</summary>
    public long ExeSize { get; init; }
}

/// <summary>
/// ソフトが足す項目1つ（<c>PUT /v1/plugin/menu</c> の <c>items</c> の1つと同じ形）。
/// 子を持つ項目は下の段を開くだけで、<see cref="Where"/>・<see cref="When"/>・<see cref="Needs"/> を持たない（入口で断る）
/// </summary>
public sealed record PluginMenuItemRecord
{
    /// <summary>ソフトが付けた項目の ID（押されたらこの ID で知らせる）。</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>画面に出す名前（ソフトが付けた物）。</summary>
    public string Label { get; init; } = string.Empty;

    /// <summary>出す場所（<c>item</c>・<c>selection</c>）。</summary>
    public IReadOnlyList<string> Where { get; init; } = [];

    /// <summary>押せる条件（無ければいつも押せる）。</summary>
    public PluginMenuWhen? When { get; init; }

    /// <summary>押されたときに詰める情報の名前（<c>itemId</c>・<c>name</c>・<c>files</c> など）。</summary>
    public IReadOnlyList<string> Needs { get; init; } = [];

    /// <summary>下の段（2段まで）。</summary>
    public IReadOnlyList<PluginMenuItemRecord> Children { get; init; } = [];

    /// <summary>押した時に人に聞く物（docs/spec/plugin-menu-ask.md）。聞かない項目は書かない（前の控えに無い欄なので、形式の版は上げない）。</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PluginMenuAskRecord>? Ask { get; init; }
}

/// <summary>押した時に聞く物1つ（控えの形。中身の決まりは API の検証 <c>PluginMenus.Parse</c> が持つ）。</summary>
public sealed record PluginMenuAskRecord
{
    public string Id { get; init; } = string.Empty;

    public string Type { get; init; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Label { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxLength { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? Min { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? Max { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public System.Text.Json.JsonElement? Default { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Options { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Integer { get; init; }

    /// <summary>
    /// この版が知らない欄（手で書いた・新しい版が足した物）。捨てると聞き方が黙って変わる。残せば読み直しの検証が断り、その宣言を出さない
    /// （<see cref="PluginMenuWhen.Unknown"/> と同じ考え）
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; init; }
}

/// <summary>項目を押せる条件。書いた物が全部合うときだけ押せる（書いていない物は見ない）。</summary>
public sealed record PluginMenuWhen
{
    /// <summary>送れる unitypackage を持つか（検索の <c>hasUnityPackage</c> と同じ判断）。</summary>
    public bool? HasUnityPackage { get; init; }

    /// <summary>所持しているか（ファイルかフォルダを1つ以上持つ）。</summary>
    public bool? Owned { get; init; }

    /// <summary>対応アバターがあるか（画面の検索と同じ数え方）。</summary>
    public bool? HasAvatar { get; init; }

    /// <summary>カテゴリの名前（画面と同じ実質の1つ）。</summary>
    public string? Category { get; init; }

    /// <summary>
    /// この版が知らない条件（手で書いた・新しい版が足した物）。型に読む所で捨てると条件が消え、無条件に押せる項目になる（許しを広げる）。
    /// 残しておけば、API が宣言を読み直すときの検証（入口と同じ）が知らない条件として断り、その宣言を出さない。書き戻しても消えない
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; init; }
}

/// <summary>
/// 書き込みの種類（ソフトごとに人が選んで許す）。今ある書き込みの道（docs/spec/local-api.md の 3a・3b・3c・段4）を、使う人に分かる粒で分けた。
/// 名前は API と保存のファイルで変えない英字。画面の名前は <see cref="Label"/>。
/// </summary>
public static class ApiScopes
{
    /// <summary>お気に入り・非表示の印。</summary>
    public const string Marks = "marks";

    /// <summary>「使った」の足跡。</summary>
    public const string Recent = "recent";

    /// <summary>通知の既読・解消。</summary>
    public const string Notifications = "notifications";

    /// <summary>タグ・属性・メモ（商品に付ける・一覧に足す）。</summary>
    public const string Tags = "tags";

    /// <summary>対応アバター・共通素体の紐付け。</summary>
    public const string Avatars = "avatars";

    /// <summary>改変（作る・名前・複製・削除・写真・メモ・blueprint ID・Unity プロジェクト・使った物）。</summary>
    public const string Modifications = "modifications";

    /// <summary>Unity へ送る（止めるも）。</summary>
    public const string Unity = "unity";

    /// <summary>Chmonos の画面・エクスプローラで開く（データは変えないが、使う人の画面を動かす）。</summary>
    public const string Open = "open";

    /// <summary>
    /// 外のソフトの情報（拡張データ）を、自分の名前空間に書く（docs/spec/local-api-extensions.md）。
    /// 名前空間の無い api.json のトークンには許さない（読むのは許す）
    /// </summary>
    public const string Extensions = "extensions";

    /// <summary>
    /// 見張り：商品ページを開いた、をソフトへ知らせる（plan 44・docs/spec/plugins.md）。見張りは書き込みではないが、使う人の操作を外へ出すので人が選んで許す
    /// （ユーザ判断 2026-11-12「選ばせましょう」）。名前は <c>watch.</c> と出来事の種類（<c>/v1/plugin/subscriptions</c> の <c>kinds</c>）
    /// </summary>
    public const string WatchItemOpened = WatchPrefix + "itemOpened";

    /// <summary>見張り：検索・フォルダの右側・ショップの複数選択が変わった。</summary>
    public const string WatchSelectionChanged = WatchPrefix + "selectionChanged";

    /// <summary>見張り：取り込みが終わった。</summary>
    public const string WatchImportFinished = WatchPrefix + "importFinished";

    /// <summary>
    /// 見張り：開いている画面と、そこで開いている物（screenChanged・GET /v1/plugin/current。docs/spec/plugins.md「開いた画面に付いていく」）。
    /// 名前は種類（screenChanged）ではなく <c>watch.screen</c>（ユーザ判断 2026-11-27。今の画面を読む口も同じ許しで使う）
    /// </summary>
    public const string WatchScreen = WatchPrefix + "screen";

    /// <summary>
    /// ユーザータグと属性の整理（名前の変更・まとめる・消す・付け替え・メモ・並べ替え。docs/spec/local-api-organize.md）。
    /// <see cref="Tags"/> と分ける：許し済みのソフトの権限が、版を上げただけで黙って広がらないように（ユーザ判断 2026-12-04）
    /// </summary>
    public const string Organize = "organize";

    /// <summary>保存した検索の書き込み（足す・名前の変更・消す・並べ替え。ユーザ判断 2026-12-04 で分けた）。</summary>
    public const string SavedSearches = "savedSearches";

    /// <summary>
    /// ファイルとバリエーションの対応（商品のファイルが、どの種類の物か。2026-12-04）。タグ・属性・メモ（<see cref="Tags"/>）に混ぜないのは、
    /// 許し済みのソフトの権限が黙って広がるのを避けるためと、対応アバターの絞り込み（持っていない種類の分を外す）に効く書き込みだから
    /// </summary>
    public const string Variations = "variations";

    public const string WatchPrefix = "watch.";

    /// <summary>書き込みの種類（画面に並べる順。軽い物から）。</summary>
    public static IReadOnlyList<string> Writes { get; } = [Marks, Recent, Notifications, Tags, Avatars, Modifications, Unity, Open, Extensions, Variations, Organize, SavedSearches];

    /// <summary>api.json のトークン（古い1本）に、書き込みを許した時に渡る種類。名前空間を持たないので、外のソフトの情報は入れない。</summary>
    /// <remarks>
    /// 2026-12-04 から足す新しい種類（<see cref="Variations"/>・<see cref="Organize"/>・<see cref="SavedSearches"/>）も入れない：許しの窓で人が選んだソフトだけに渡す
    /// （まとめ役の判断。古い1本は「書き込みを許す」1つで決まるので、入れると版を上げただけで、人が見ていない書き込みが黙って増える）
    /// </remarks>
    public static IReadOnlyList<string> LegacyWrites { get; } = [.. Writes.Where(scope => scope is not (Extensions or Variations or Organize or SavedSearches))];

    /// <summary>見張りの種類（画面に並べる順）。</summary>
    public static IReadOnlyList<string> Watches { get; } = [WatchItemOpened, WatchSelectionChanged, WatchImportFinished, WatchScreen];

    /// <summary>
    /// 控えに書ける種類の全部（書き込み → 見張りの順）。権限を書き換えるときもこの順で並べ直す
    /// （書き込みだけで並べ直すと、チェックを1つ入れた時に見張りの許しが黙って消える）
    /// </summary>
    public static IReadOnlyList<string> All { get; } = [.. Writes, .. Watches];

    public static bool IsKnown(string scope) => All.Contains(scope, StringComparer.Ordinal);

    public static bool IsWrite(string scope) => Writes.Contains(scope, StringComparer.Ordinal);

    public static bool IsWatch(string scope) => Watches.Contains(scope, StringComparer.Ordinal);

    /// <summary>
    /// 出来事の種類（<c>itemOpened</c> など）を見るのに要る許しの名前。ふつうは <c>watch.</c> と種類だが、<c>screenChanged</c> だけは
    /// <see cref="WatchScreen"/>（今の画面を読む口と1つの許しにしたため）。購読と、許しを外した時に列から除く所の両方がここを通る
    /// </summary>
    public static string WatchOf(string kind) => kind == "screenChanged" ? WatchScreen : WatchPrefix + kind;

    /// <summary>画面に出す名前（窓と設定の一覧）。</summary>
    public static string Label(string scope) => scope switch
    {
        Marks => "お気に入り・非表示",
        Recent => "「使った」の記録",
        Notifications => "通知の既読・解消",
        Tags => "タグ・属性・メモ",
        Avatars => "対応アバター・共通素体",
        Modifications => "改変",
        Unity => "Unityへ送る",
        Open => "画面・エクスプローラで開く",
        Extensions => "ソフトの情報の置き場",
        Variations => "ファイルのバリエーション",
        Organize => "タグと属性の整理",
        SavedSearches => "保存した検索",
        WatchItemOpened => "商品ページを開いたこと",
        WatchSelectionChanged => "選んだ商品",
        WatchImportFinished => "取り込みが終わったこと",
        WatchScreen => "開いている画面",
        _ => scope,
    };
}

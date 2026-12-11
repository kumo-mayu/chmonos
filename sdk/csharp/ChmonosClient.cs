// Chmonos のローカル API を使うソフト（プラグイン）用の1ファイルのクライアント。
// このファイルを自分のプロジェクトへ写して使う（NuGet には出さない）。使い方は sdk/README.md。
//
// 書き方の制約（Unity 2022.3 のエディタ拡張と .NET の exe の両方で同じファイルを通すため）：
// - C# 9 まで・.NET Standard 2.1 にある API だけ（Unity 2022.3 の既定の「Api Compatibility Level」は .NET Standard 2.1。
//   https://docs.unity3d.com/2022.3/Documentation/Manual/dotnetProfileSupport.html ）。
//   record・init・ファイル単位の namespace・生の文字列・コレクション式は Unity のコンパイラで通らないので使わない
// - 通信は HttpClient（.NET Standard 2.1 に入っている）。System.Text.Json は Unity に無く、JsonUtility は
//   辞書・null・入れ子の配列を読めないので、小さな JSON の読み書き（ChmonosJson）をこのファイルに持つ
// - 外の依存は足さない
#nullable disable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace Chmonos.Sdk
{
    /// <summary>
    /// つなぎ方の設定。ふだんは何も書かなくてよい（動いている Chmonos を探してつなぐ）。
    /// </summary>
    public sealed class ChmonosOptions
    {
        /// <summary>Chmonos を2つ以上動かしている時に、使う保存先のフォルダ（running の札の storeRoot と同じ文字列）。</summary>
        public string Store { get; set; }

        /// <summary>探さずに直につなぐ先（例 http://127.0.0.1:39847）。試験用。127.0.0.1 以外は断る。</summary>
        public string BaseUrl { get; set; }

        /// <summary>トークンの控えの場所。既定は %LOCALAPPDATA%\ChmonosPlugins\{名前}\tokens.json。</summary>
        public string TokenFile { get; set; }

        /// <summary>動いている Chmonos の札の置き場。既定は CHMONOS_RUNNING_DIR か %LOCALAPPDATA%\Chmonos.Shared\running。</summary>
        public string RunningDir { get; set; }

        /// <summary>進み具合の知らせ（Console.WriteLine・Debug.Log など）。トークンは決して渡さない。</summary>
        public Action<string> Log { get; set; }
    }

    /// <summary>動いている Chmonos 1つ（%LOCALAPPDATA%\Chmonos.Shared\running\*.json の札。docs/spec/running-instances.md）。</summary>
    public sealed class ChmonosInstance
    {
        public int ProcessId { get; set; }
        public string StoreRoot { get; set; }
        /// <summary>API がオフなら null（設定の「API」で「APIを使う」をオンにしてもらう）。</summary>
        public int? Port { get; set; }
        public string Version { get; set; }
    }

    /// <summary>
    /// 自分のソフトの名乗り（manifest。docs/spec/plugin-manifest.md）。起動のたびに同じ物を送ってよい（同じなら Chmonos は聞かない）。
    /// </summary>
    public sealed class ChmonosManifest
    {
        public ChmonosManifest(string name) { Name = name; }

        /// <summary>Chmonos の許可の窓とメニューに出る名前（1〜64字）。同じ exe（python.exe・Unity.exe など）から使うソフトどうしで重ねない。</summary>
        public string Name { get; set; }
        public string Version { get; set; }
        /// <summary>自分の情報の置き場の名前（使う時だけ。英小文字など）。</summary>
        public string Namespace { get; set; }
        /// <summary>求める許可：edit・organize・unity・open・watch。空なら読むだけ。</summary>
        public List<string> Scopes { get; } = new List<string>();
        /// <summary>右クリックなどに足す項目（MenuItem で作る）。</summary>
        public List<Dictionary<string, object>> MenuItems { get; } = new List<Dictionary<string, object>>();
        /// <summary>項目を押した時、ソフトが動いていなければ Chmonos に起動してもらう引数。null なら起動してもらわない（Unity では null のまま）。</summary>
        public List<string> LaunchArgs { get; set; }

        /// <summary>
        /// メニューの項目を1つ作る。where：item・selection・file・unityPackage・modification・avatar・shop。
        /// needs：押された時に受け取る情報（item なら itemId・name・shop・category・files・unityPackages・avatars・tags）。
        /// 押した時に人に聞く物は、返した辞書に "ask" を足す（docs/spec/plugin-menu-ask.md）。
        /// </summary>
        public static Dictionary<string, object> MenuItem(string id, string label, string[] where, string[] needs = null)
        {
            var item = new Dictionary<string, object> { ["id"] = id, ["label"] = label, ["where"] = where };
            if (needs != null) item["needs"] = needs;
            return item;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            var manifest = new Dictionary<string, object> { ["manifestVersion"] = 1, ["name"] = Name, ["scopes"] = Scopes };
            if (Version != null) manifest["version"] = Version;
            if (Namespace != null) manifest["namespace"] = Namespace;
            if (MenuItems.Count > 0) manifest["menu"] = new Dictionary<string, object> { ["items"] = MenuItems };
            if (LaunchArgs != null) manifest["launch"] = new Dictionary<string, object> { ["args"] = LaunchArgs };
            return manifest;
        }
    }

    /// <summary>Chmonos が断った時の誤り（problem+json。code は変わらない機械向けの名前）。</summary>
    public sealed class ChmonosException : Exception
    {
        public ChmonosException(int status, string code, string message, string part = null) : base(message)
        {
            Status = status;
            Code = code;
            Part = part;
        }

        /// <summary>HTTP の状態（400・401・403・404・409・503 など）。</summary>
        public int Status { get; }
        /// <summary>機械が読む名前（scopeNotGranted・itemNotFound など）。無い時は null。</summary>
        public string Code { get; }
        /// <summary>manifest の誤りなら、どの欄か（name・menu など）。</summary>
        public string Part { get; }
    }

    /// <summary>ソフトへの出来事1つ（GET /v1/plugin/events の events の1つ）。</summary>
    public sealed class ChmonosEvent
    {
        internal ChmonosEvent(Dictionary<string, object> raw, string epoch)
        {
            Raw = raw;
            Epoch = epoch;
        }

        /// <summary>出来事そのもの（JSON を読んだ辞書）。</summary>
        public Dictionary<string, object> Raw { get; }
        internal string Epoch { get; }
        public long Seq { get { return ChmonosJson.Long(Raw, "seq"); } }
        /// <summary>menu（項目が押された）・itemOpened・selectionChanged・importFinished・screenChanged。</summary>
        public string Kind { get { return ChmonosJson.Str(Raw, "kind"); } }
        /// <summary>kind が menu の時の中身（id・where・items・answers など）。ほかは null。</summary>
        public Dictionary<string, object> Menu { get { return ChmonosJson.Obj(Raw, "menu"); } }
        /// <summary>押された項目の id。</summary>
        public string MenuId { get { return ChmonosJson.Str(Menu, "id"); } }
        /// <summary>押された商品の並び（item・selection の時。1つは itemId と needs で頼んだ欄）。</summary>
        public List<Dictionary<string, object>> Items { get { return ChmonosJson.Objs(Menu, "items"); } }
        /// <summary>押した時に聞いた答え（ask の id → 値）。聞いていなければ null。</summary>
        public Dictionary<string, object> Answers { get { return ChmonosJson.Obj(Menu, "answers"); } }
    }

    /// <summary>
    /// Chmonos のローカル API の口。ConnectAsync でつなぐ（初回は Chmonos に許可の窓が出る）。
    /// 呼び出しの詳しい形は GET /v1/openapi.json。
    /// </summary>
    public sealed class ChmonosClient : IDisposable
    {
        // 長く待つ問い合わせ（plugin/events・request/result）は最長30秒なので、それより長く待つ
        private static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(60);
        // 許可の結果は 0〜30 秒まで待てる。道具の時間切れに当たらないよう少し短く
        private const int ApprovalWait = 25;

        // つながらない時に探し直すまでの待ち。初めは3秒：Chmonos を起動し直すと、札とポートが出るまで数秒かかり、
        // それより短く探しても空振りするだけ。倍ずつ延ばして上限30秒：項目は最後に取りに来てから60秒で灰色になるので
        // （plugins.md）、起動し直した Chmonos で押せるようになるまでをその半分に収める。探すのは手元の札と 127.0.0.1 だけ
        private static readonly TimeSpan RetryFirst = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan RetryMax = TimeSpan.FromSeconds(30);

        // つなぎ直す時、Chmonos が別のポートで起動し直していれば差し替える
        private HttpClient _http;
        private readonly ChmonosManifest _manifest;
        private readonly ChmonosOptions _options;
        private string _storeKey;
        private long _after;
        private string _epoch = "";
        private bool _closed;

        private ChmonosClient(HttpClient http, ChmonosManifest manifest, ChmonosOptions options, string storeKey)
        {
            _http = http;
            _manifest = manifest;
            _options = options;
            _storeKey = storeKey;
        }

        /// <summary>つないだ先の保存先（BaseUrl で直につないだ時はその URL）。</summary>
        public string Store { get { return _storeKey; } }

        // 探し直すまでの待ち方。試験が差し替えて、速く決まった動きにする
        internal Func<TimeSpan, CancellationToken, Task> Delay = Task.Delay;

        /// <summary>
        /// Chmonos を探してつなぐ。控えたトークンがあれば manifest を送り直し、無い・使えなければ許可を求める
        /// （Chmonos に窓が出て、人が［許可］を押すまで待つ）。
        /// </summary>
        public static async Task<ChmonosClient> ConnectAsync(ChmonosManifest manifest, ChmonosOptions options = null, CancellationToken cancellationToken = default)
        {
            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Name)) throw new ArgumentException("manifest の名前を書いてください。");
            options = options ?? new ChmonosOptions();

            string baseUrl, storeKey;
            Locate(options, out baseUrl, out storeKey);
            var http = CreateHttp(baseUrl);
            var client = new ChmonosClient(http, manifest, options, storeKey);
            try
            {
                await client.AuthorizeAsync(cancellationToken).ConfigureAwait(false);
                return client;
            }
            catch
            {
                http.Dispose();
                throw;
            }
        }

        private static void Locate(ChmonosOptions options, out string baseUrl, out string storeKey)
        {
            if (options.BaseUrl != null)
            {
                baseUrl = options.BaseUrl.TrimEnd('/');
                storeKey = options.Store ?? baseUrl;
                return;
            }

            var instance = FindRunning(options.Store, options.RunningDir);
            baseUrl = "http://127.0.0.1:" + instance.Port.Value.ToString(CultureInfo.InvariantCulture);
            storeKey = instance.StoreRoot;
        }

        private static HttpClient CreateHttp(string baseUrl)
        {
            // 待つのは 127.0.0.1 だけ（docs/spec/local-api.md「守り」）。ほかへトークンを送らない
            var uri = new Uri(baseUrl);
            if (!uri.IsLoopback || uri.Scheme != "http") throw new ArgumentException("Chmonos の API は http://127.0.0.1:<ポート> だけです。");

            // プロキシの設定があってもトークンを外へ通さない
            return new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = uri, Timeout = HttpTimeout };
        }

        /// <summary>動いている Chmonos を探す（札のうち、プロセスが生きていて始まった時刻が合う物だけ）。</summary>
        public static List<ChmonosInstance> ListRunning(string runningDir = null)
        {
            var dir = runningDir ?? Environment.GetEnvironmentVariable("CHMONOS_RUNNING_DIR")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Chmonos.Shared", "running");
            var list = new List<ChmonosInstance>();
            if (!Directory.Exists(dir)) return list;
            foreach (var file in Directory.GetFiles(dir, "*.json"))
            {
                try
                {
                    var badge = ChmonosJson.Parse(File.ReadAllText(file, Encoding.UTF8)) as Dictionary<string, object>;
                    if (badge == null) continue;
                    var pid = (int)ChmonosJson.Long(badge, "processId");
                    var startedAt = DateTimeOffset.Parse(ChmonosJson.Str(badge, "startedAt"), CultureInfo.InvariantCulture);
                    // 番号は使い回されるので、プロセスの始まりが札と1秒以内の物だけ本人とみなす（running-instances.md「読む側の手引き」）
                    using (var process = Process.GetProcessById(pid))
                    {
                        if (Math.Abs((process.StartTime.ToUniversalTime() - startedAt.UtcDateTime).TotalSeconds) > 1) continue;
                    }

                    object port;
                    badge.TryGetValue("port", out port);
                    list.Add(new ChmonosInstance
                    {
                        ProcessId = pid,
                        StoreRoot = ChmonosJson.Str(badge, "storeRoot"),
                        Port = port == null ? (int?)null : (int)Convert.ToInt64(port, CultureInfo.InvariantCulture),
                        Version = ChmonosJson.Str(badge, "version"),
                    });
                }
                catch (Exception)
                {
                    // 落ちて残った札・読めない札・確かめられないプロセスは飛ばす（消すのは Chmonos に任せる）
                }
            }

            return list;
        }

        private static ChmonosInstance FindRunning(string store, string runningDir)
        {
            var all = ListRunning(runningDir);
            var list = store == null ? all : all.FindAll(i => string.Equals(i.StoreRoot, store, StringComparison.OrdinalIgnoreCase));
            if (list.Count == 0) throw new ChmonosException(0, "notRunning", "Chmonos が見つかりません。Chmonos を起動してください。");
            if (list.Count > 1)
            {
                var roots = string.Join(" / ", list.ConvertAll(i => i.StoreRoot));
                throw new ChmonosException(0, "manyRunning", "Chmonos が " + list.Count + " つ動いています。ChmonosOptions.Store で保存先を選んでください：" + roots);
            }

            if (list[0].Port == null) throw new ChmonosException(0, "apiOff", "Chmonos の API がオフです。設定の「API」で「APIを使う」をオンにしてください。");
            return list[0];
        }

        // ---- トークン ----

        private async Task AuthorizeAsync(CancellationToken cancellationToken)
        {
            var body = new Dictionary<string, object> { ["manifest"] = _manifest.ToJsonObject() };
            var token = ReadToken();
            if (token != null)
            {
                SetToken(token);
                try
                {
                    var sent = await SendAsync(new HttpMethod("PUT"), "/v1/clients/me/manifest", body, cancellationToken).ConfigureAwait(false);
                    var state = ChmonosJson.Str(sent as Dictionary<string, object>, "state");
                    // 202 pending：増えた所を Chmonos が人に聞いている（許すまでは前の内容のまま使える）
                    if (state == "pending") Say("Chmonos の窓で、変わった所を確かめて［許可］を押してください（許すまでは前の内容のままです）。");
                    else if (state == "denied") Say("manifest の変更は許可されませんでした（前の内容のまま使えます）。");
                    return;
                }
                catch (ChmonosException e) when (e.Status == 401 || e.Status == 403)
                {
                    // 取り消された（401）・古い形のトークン（403 clientTokenRequired）：控えを捨てて求め直す
                    Say("控えたトークンが使えません。もう一度許可を求めます。");
                    _http.DefaultRequestHeaders.Authorization = null;
                }
            }

            Say("Chmonos に許可を求めています。Chmonos の窓で［許可］を押してください。");
            var ask = await SendAsync(HttpMethod.Post, "/v1/clients/request", body, cancellationToken).ConfigureAwait(false) as Dictionary<string, object>;
            var requestId = ChmonosJson.Str(ask, "requestId");
            while (true)
            {
                // requestId は URL に入れず本文で送る（履歴とログに残さない。api-clients.md「流れ」）
                var result = await SendAsync(HttpMethod.Post, "/v1/clients/request/result",
                    new Dictionary<string, object> { ["requestId"] = requestId, ["wait"] = ApprovalWait }, cancellationToken).ConfigureAwait(false) as Dictionary<string, object>;
                var state = ChmonosJson.Str(result, "state");
                if (state == "pending") continue;
                if (state != "approved") throw new ChmonosException(403, state, "許可されませんでした（" + state + "）。");
                token = ChmonosJson.Str(result, "token");
                if (ChmonosJson.Str(result, "launch") == "unavailable") Say("この Chmonos からは起動してもらえません。項目を使う時は、このソフトを自分で動かしてください。");
                break;
            }

            SetToken(token);
            WriteToken(token);
        }

        private void SetToken(string token)
        {
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        private string TokenFile
        {
            get
            {
                if (_options.TokenFile != null) return _options.TokenFile;
                var safe = new StringBuilder();
                foreach (var c in _manifest.Name) safe.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChmonosPlugins", safe.ToString(), "tokens.json");
            }
        }

        // トークンは保存先ごとに、自分のユーザーのフォルダ（%LOCALAPPDATA%）の下にだけ控える。
        // 控えないと、起動のたびに許可の窓が出る。画面・ログ・プロジェクトのフォルダには出さない（Unity のプロジェクトに置くと共有や git に混ざる）
        private string ReadToken()
        {
            try
            {
                if (!File.Exists(TokenFile)) return null;
                var tokens = ChmonosJson.Parse(File.ReadAllText(TokenFile, Encoding.UTF8)) as Dictionary<string, object>;
                return ChmonosJson.Str(tokens, _storeKey);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void WriteToken(string token)
        {
            Dictionary<string, object> tokens = null;
            try
            {
                if (File.Exists(TokenFile)) tokens = ChmonosJson.Parse(File.ReadAllText(TokenFile, Encoding.UTF8)) as Dictionary<string, object>;
            }
            catch (Exception)
            {
                // 壊れた控えは作り直す
            }

            tokens = tokens ?? new Dictionary<string, object>();
            tokens[_storeKey] = token;
            Directory.CreateDirectory(Path.GetDirectoryName(TokenFile));
            File.WriteAllText(TokenFile, ChmonosJson.Write(tokens), new UTF8Encoding(false));
        }

        private void Say(string message)
        {
            if (_options.Log != null) _options.Log(message);
        }

        // ---- 呼び出し ----

        /// <summary>GET。答えは JSON を読んだ物（辞書・リスト・文字列・数・真偽・null）。</summary>
        public Task<object> GetAsync(string path, CancellationToken cancellationToken = default)
        {
            return SendAsync(HttpMethod.Get, path, null, cancellationToken);
        }

        public Task<object> PostAsync(string path, object body = null, CancellationToken cancellationToken = default)
        {
            return SendAsync(HttpMethod.Post, path, body, cancellationToken);
        }

        public Task<object> PutAsync(string path, object body, CancellationToken cancellationToken = default)
        {
            return SendAsync(new HttpMethod("PUT"), path, body, cancellationToken);
        }

        public Task<object> PatchAsync(string path, object body, CancellationToken cancellationToken = default)
        {
            return SendAsync(new HttpMethod("PATCH"), path, body, cancellationToken);
        }

        public Task<object> DeleteAsync(string path, CancellationToken cancellationToken = default)
        {
            return SendAsync(new HttpMethod("DELETE"), path, null, cancellationToken);
        }

        /// <summary>
        /// 1回の呼び出し。2xx なら答えを読んで返し（本文が無ければ null）、ほかは ChmonosException。
        /// 誤りの文には Chmonos の title・detail・code だけを入れ、送った本文・トークンは入れない
        /// </summary>
        public async Task<object> SendAsync(HttpMethod method, string path, object body, CancellationToken cancellationToken = default)
        {
            using (var request = new HttpRequestMessage(method, path))
            {
                if (body != null) request.Content = new StringContent(ChmonosJson.Write(body), Encoding.UTF8, "application/json");
                using (var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false))
                {
                    var text = response.Content == null ? "" : await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (response.IsSuccessStatusCode) return text.Length == 0 ? null : ChmonosJson.Parse(text);

                    Dictionary<string, object> problem = null;
                    try { problem = ChmonosJson.Parse(text) as Dictionary<string, object>; } catch (FormatException) { }
                    var status = (int)response.StatusCode;
                    var message = ChmonosJson.Str(problem, "detail") ?? ChmonosJson.Str(problem, "title") ?? response.ReasonPhrase;
                    throw new ChmonosException(status, ChmonosJson.Str(problem, "code"), status + " " + message, ChmonosJson.Str(problem, "part"));
                }
            }
        }

        // ---- よく使う物 ----

        /// <summary>商品1件（GET /v1/items/{id}）。名前は ["name"]。</summary>
        public async Task<Dictionary<string, object>> GetItemAsync(string itemId, CancellationToken cancellationToken = default)
        {
            return await GetAsync("/v1/items/" + Uri.EscapeDataString(itemId), cancellationToken).ConfigureAwait(false) as Dictionary<string, object>;
        }

        /// <summary>
        /// 商品にユーザータグを1つ付ける（POST /v1/items/{id}/user-tags。許可 edit が要る）。
        /// createMissing が true なら、タグの一覧に無い名前も一覧に足してから付ける
        /// </summary>
        public async Task<Dictionary<string, object>> AddTagAsync(string itemId, string top, string sub = null, bool createMissing = false, CancellationToken cancellationToken = default)
        {
            var path = "/v1/items/" + Uri.EscapeDataString(itemId) + "/user-tags" + (createMissing ? "?createMissing=true" : "");
            return await PostAsync(path, new Dictionary<string, object> { ["top"] = top, ["sub"] = sub }, cancellationToken).ConfigureAwait(false) as Dictionary<string, object>;
        }

        /// <summary>今開いている画面と選んだ商品（GET /v1/plugin/current。許可 watch が要る）。選んだ商品の ID は ["selection"]["itemIds"]。</summary>
        public async Task<Dictionary<string, object>> GetCurrentAsync(CancellationToken cancellationToken = default)
        {
            return await GetAsync("/v1/plugin/current", cancellationToken).ConfigureAwait(false) as Dictionary<string, object>;
        }

        /// <summary>画面の操作の知らせを受ける種類を選ぶ（itemOpened・selectionChanged・importFinished・screenChanged。許可 watch が要る）。</summary>
        public Task<object> SubscribeAsync(params string[] kinds)
        {
            return PutAsync("/v1/plugin/subscriptions", new Dictionary<string, object> { ["kinds"] = kinds });
        }

        // ---- 知らせを受ける ----

        /// <summary>
        /// 出来事を取る（最長 wait 秒待つ）。前に取った続きから返す。Chmonos が起動し直していたら manifest を送り直し、
        /// 購読は呼んだ側が送り直す（RunAsync を使えば onReconnected で知らせる）
        /// </summary>
        public async Task<List<ChmonosEvent>> PollEventsAsync(int wait = 30, CancellationToken cancellationToken = default)
        {
            var poll = await PollCoreAsync(wait, cancellationToken).ConfigureAwait(false);
            if (poll.Reset)
            {
                // 通番が数え直された。manifest を送り直す（同じ内容なら聞かれない）
                Say("Chmonos が起動し直しました。つなぎ直します。");
                await AuthorizeAsync(cancellationToken).ConfigureAwait(false);
            }

            return poll.Events;
        }

        private sealed class Poll
        {
            public List<ChmonosEvent> Events = new List<ChmonosEvent>();
            // 前に取った続きがある時に、Chmonos が通番を数え直していたか（初めての問い合わせでは立てない）
            public bool Reset;
        }

        private async Task<Poll> PollCoreAsync(int wait, CancellationToken cancellationToken)
        {
            var path = "/v1/plugin/events?after=" + _after.ToString(CultureInfo.InvariantCulture)
                + "&wait=" + wait.ToString(CultureInfo.InvariantCulture) + "&epoch=" + Uri.EscapeDataString(_epoch);
            var answer = await GetAsync(path, cancellationToken).ConfigureAwait(false) as Dictionary<string, object>;
            var poll = new Poll { Reset = ChmonosJson.Bool(answer, "reset") && _epoch.Length > 0 };
            _after = ChmonosJson.Long(answer, "last");
            _epoch = ChmonosJson.Str(answer, "epoch") ?? "";
            foreach (var e in ChmonosJson.Objs(answer, "events")) poll.Events.Add(new ChmonosEvent(e, _epoch));
            return poll;
        }

        /// <summary>押された項目の結果を返す。Chmonos の下の帯の文が message に替わる（100字まで）。</summary>
        public Task<object> ReplyAsync(ChmonosEvent menuEvent, bool ok, string message, CancellationToken cancellationToken = default)
        {
            return PostAsync("/v1/plugin/events/" + menuEvent.Seq.ToString(CultureInfo.InvariantCulture) + "/result",
                new Dictionary<string, object> { ["ok"] = ok, ["message"] = message, ["epoch"] = menuEvent.Epoch }, cancellationToken);
        }

        /// <summary>
        /// 止めるまで（cancellationToken）出来事を待ち、項目が押されたら onMenu を呼んで、返した文を結果として返す。
        /// onMenu が例外を投げたら「失敗しました」で返す。結果を Chmonos に断られた（400・404。時間が経った・起動し直したなど）時は、
        /// その1件だけ諦めて続ける。ほかの出来事は onOther へ（null なら捨てる）。
        /// Chmonos が閉じた（つながらない）・トークンが使えなくなった（401）・起動し直した（reset）時は、例外で終わらずに
        /// 動いている Chmonos を探し直し、manifest を送り直して（トークンが効かなければ許可を求め直して）から onReconnected を呼ぶ。
        /// 購読は Chmonos のメモリにしか無いので、onReconnected で送り直す。止める（cancellationToken）とすぐ抜けて、bye を送る。
        /// 許可されなかった・manifest の誤りなど、待っても直らない時は ChmonosException で終わる。
        /// onOther・onReconnected が投げた誤りは、つなぎ直さずにそのまま外へ出す
        /// </summary>
        public async Task RunAsync(Func<ChmonosEvent, Task<string>> onMenu, CancellationToken cancellationToken,
            Func<ChmonosEvent, Task> onOther = null, Func<Task> onReconnected = null)
        {
            // つなぎ直す理由。null の間はつながっている
            string trouble = null;
            var waitFirst = false;
            // つなぎ直した直後の1回目の問い合わせ。ここで reset が来ても、つなぎ直しは済んでいるので重ねない
            var fresh = false;
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        if (trouble != null)
                        {
                            await RecoverAsync(trouble, waitFirst, cancellationToken).ConfigureAwait(false);
                            trouble = null;
                            fresh = true;
                            if (onReconnected != null) await CallAsync(onReconnected, cancellationToken).ConfigureAwait(false);
                        }

                        var poll = await PollCoreAsync(30, cancellationToken).ConfigureAwait(false);
                        if (poll.Reset && !fresh)
                        {
                            // 新しい Chmonos の頭から取り直す（epoch は新しい物になっているので、次は reset にならない）
                            _after = 0;
                            trouble = "Chmonos が起動し直しました。つなぎ直します。";
                            waitFirst = false;
                            continue;
                        }

                        fresh = false;
                        foreach (var e in poll.Events)
                        {
                            if (e.Kind != "menu")
                            {
                                if (onOther != null) await CallAsync(() => onOther(e), cancellationToken).ConfigureAwait(false);
                                continue;
                            }

                            await HandleMenuAsync(e, onMenu).ConfigureAwait(false);
                        }
                    }
                    catch (CallbackFailure e)
                    {
                        ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (ChmonosException e) when (e.Status == 401)
                    {
                        // 取り消された。Chmonos は動いているので待たずに求め直す。つなぎ直した直後にまた断られたら、窓を出し続けないよう待つ
                        trouble = "トークンが使えなくなりました。もう一度許可を求めます。";
                        waitFirst = fresh;
                    }
                    catch (Exception e) when (IsUnreachable(e, cancellationToken))
                    {
                        trouble = "Chmonos とつながりません（" + e.Message + "）。";
                        waitFirst = true;
                    }
                }
            }
            finally
            {
                // つながっていない時は bye を送らない（送り先が無い。Windows は閉じたポートへの接続が断られるまで2秒ほどかかり、止めるのが遅れる）
                if (trouble != null) _closed = true;
                await CloseAsync().ConfigureAwait(false);
            }
        }

        private async Task HandleMenuAsync(ChmonosEvent e, Func<ChmonosEvent, Task<string>> onMenu)
        {
            bool ok;
            string message;
            try
            {
                message = await onMenu(e).ConfigureAwait(false) ?? "終わりました";
                ok = true;
            }
            catch (Exception ex)
            {
                ok = false;
                message = "失敗しました：" + ex.Message;
            }

            try
            {
                // 止めた後でも、済ませた処理の結果は返したいので止めの合図を渡さない
                await ReplyAsync(e, ok, message, CancellationToken.None).ConfigureAwait(false);
            }
            catch (ChmonosException ex) when (ex.Status == 400 || ex.Status == 404)
            {
                Say("結果を返せませんでした（" + ex.Message + "）。この1件は諦めて続けます。");
            }
        }

        // 待っても直る見込みのある誤り：通信の誤り（Chmonos が閉じた）・HttpClient の時間切れ（止めの合図とは別に TaskCanceledException で来る）・
        // 起動の途中（札が無い・API がオフ・2つ動いている）・窓が閉じている／保存先を運んでいる（503）。
        // 利用者の処理が投げた誤りはここへ来ない（CallAsync が包んで外へ出す）
        private static bool IsUnreachable(Exception e, CancellationToken cancellationToken)
        {
            if (e is HttpRequestException) return true;
            if (e is TaskCanceledException) return !cancellationToken.IsCancellationRequested;
            var chmonos = e as ChmonosException;
            return chmonos != null && (chmonos.Status == 0 || chmonos.Status == 503);
        }

        // 利用者の処理（onOther・onReconnected）が投げた誤り。つなぎ直さずに、元の誤りのまま外へ出すために包む
        private sealed class CallbackFailure : Exception
        {
            public CallbackFailure(Exception inner) : base(inner.Message, inner) { }
        }

        private static async Task CallAsync(Func<Task> callback, CancellationToken cancellationToken)
        {
            try
            {
                await callback().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                throw new CallbackFailure(e);
            }
        }

        // 動いている Chmonos を探し直して manifest を送り直す（トークンが効かなければ許可を求め直す）。
        // つながるまで待ちを延ばしながら繰り返し、待っても直らない誤りだけを投げる
        private async Task RecoverAsync(string reason, bool waitFirst, CancellationToken cancellationToken)
        {
            Say(reason);
            var wait = RetryFirst;
            var attempt = !waitFirst;
            while (true)
            {
                if (attempt)
                {
                    try
                    {
                        Relocate();
                        await AuthorizeAsync(cancellationToken).ConfigureAwait(false);
                        Say("つなぎ直しました：" + _storeKey);
                        return;
                    }
                    catch (Exception e) when (IsUnreachable(e, cancellationToken))
                    {
                        Say("まだつながりません（" + e.Message + "）。");
                    }
                }

                Say(((int)wait.TotalSeconds).ToString(CultureInfo.InvariantCulture) + "秒後に探し直します。");
                await Delay(wait, cancellationToken).ConfigureAwait(false);
                wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, RetryMax.Ticks));
                attempt = true;
            }
        }

        // 札を読み直して、つなぐ先を今の Chmonos に合わせる（起動し直すとポートが変わる）
        private void Relocate()
        {
            string baseUrl, storeKey;
            Locate(_options, out baseUrl, out storeKey);
            _storeKey = storeKey;
            if (new Uri(baseUrl) == _http.BaseAddress) return;
            var old = _http;
            _http = CreateHttp(baseUrl);
            old.Dispose();
        }

        /// <summary>
        /// 終わる事を Chmonos に知らせる（POST /v1/plugin/bye）。知らせないと、最後に取りに来てから60秒は動いている扱いで、
        /// その間に押された項目は起動されずに積まれる。送れなくても構わない
        /// </summary>
        public async Task CloseAsync()
        {
            if (_closed) return;
            _closed = true;
            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
                {
                    await PostAsync("/v1/plugin/bye", null, cts.Token).ConfigureAwait(false);
                }
            }
            catch (Exception)
            {
                // Chmonos が先に閉じた・API が止まった
            }
        }

        public void Dispose()
        {
            _http.Dispose();
        }
    }

    /// <summary>
    /// 小さな JSON の読み書き。読むと、オブジェクトは Dictionary&lt;string, object&gt;・配列は List&lt;object&gt;・
    /// 整数は long・小数は double・文字列・bool・null になる。書く時は辞書・配列・リスト・文字列・数・bool・null を受ける
    /// </summary>
    public static class ChmonosJson
    {
        public static object Parse(string text)
        {
            var reader = new Reader(text);
            var value = reader.ReadValue();
            reader.SkipSpace();
            if (!reader.AtEnd) throw new FormatException("JSON の後ろに余計な文字があります。");
            return value;
        }

        public static string Write(object value)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value);
            return sb.ToString();
        }

        /// <summary>辞書の文字列の欄（無い・null・辞書が null なら null）。</summary>
        public static string Str(Dictionary<string, object> obj, string key)
        {
            object value;
            return obj != null && obj.TryGetValue(key, out value) ? value as string : null;
        }

        public static long Long(Dictionary<string, object> obj, string key)
        {
            object value;
            return obj != null && obj.TryGetValue(key, out value) && value != null ? Convert.ToInt64(value, CultureInfo.InvariantCulture) : 0;
        }

        public static bool Bool(Dictionary<string, object> obj, string key)
        {
            object value;
            return obj != null && obj.TryGetValue(key, out value) && value is bool b && b;
        }

        public static Dictionary<string, object> Obj(Dictionary<string, object> obj, string key)
        {
            object value;
            return obj != null && obj.TryGetValue(key, out value) ? value as Dictionary<string, object> : null;
        }

        public static List<object> List(Dictionary<string, object> obj, string key)
        {
            object value;
            return obj != null && obj.TryGetValue(key, out value) ? value as List<object> ?? new List<object>() : new List<object>();
        }

        public static List<Dictionary<string, object>> Objs(Dictionary<string, object> obj, string key)
        {
            var list = new List<Dictionary<string, object>>();
            foreach (var value in List(obj, key))
            {
                if (value is Dictionary<string, object> d) list.Add(d);
            }

            return list;
        }

        private static void WriteValue(StringBuilder sb, object value)
        {
            switch (value)
            {
                case null: sb.Append("null"); break;
                case string s: WriteString(sb, s); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case float f: sb.Append(f.ToString("R", CultureInfo.InvariantCulture)); break;
                case double d: sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); break;
                case IFormattable n when value is int || value is long || value is short || value is byte || value is uint || value is ulong || value is decimal:
                    sb.Append(n.ToString(null, CultureInfo.InvariantCulture)); break;
                case IDictionary dict:
                    sb.Append('{');
                    var first = true;
                    foreach (DictionaryEntry entry in dict)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        WriteString(sb, Convert.ToString(entry.Key, CultureInfo.InvariantCulture));
                        sb.Append(':');
                        WriteValue(sb, entry.Value);
                    }

                    sb.Append('}');
                    break;
                case IEnumerable list:
                    sb.Append('[');
                    var firstItem = true;
                    foreach (var item in list)
                    {
                        if (!firstItem) sb.Append(',');
                        firstItem = false;
                        WriteValue(sb, item);
                    }

                    sb.Append(']');
                    break;
                default: throw new ArgumentException("JSON に書けない型です：" + value.GetType().Name);
            }
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }

            sb.Append('"');
        }

        private sealed class Reader
        {
            private readonly string _s;
            private int _i;

            public Reader(string s) { _s = s ?? ""; }

            public bool AtEnd { get { return _i >= _s.Length; } }

            public void SkipSpace()
            {
                while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
            }

            public object ReadValue()
            {
                SkipSpace();
                if (AtEnd) throw new FormatException("JSON が途中で終わっています。");
                var c = _s[_i];
                if (c == '{') return ReadObject();
                if (c == '[') return ReadArray();
                if (c == '"') return ReadString();
                if (Take("true")) return true;
                if (Take("false")) return false;
                if (Take("null")) return null;
                return ReadNumber();
            }

            private bool Take(string word)
            {
                if (string.CompareOrdinal(_s, _i, word, 0, word.Length) != 0) return false;
                _i += word.Length;
                return true;
            }

            private void Expect(char c)
            {
                SkipSpace();
                if (AtEnd || _s[_i] != c) throw new FormatException("JSON の " + _i + " 文字目に '" + c + "' がありません。");
                _i++;
            }

            private Dictionary<string, object> ReadObject()
            {
                var obj = new Dictionary<string, object>();
                Expect('{');
                SkipSpace();
                if (!AtEnd && _s[_i] == '}') { _i++; return obj; }
                while (true)
                {
                    SkipSpace();
                    var key = ReadString();
                    Expect(':');
                    obj[key] = ReadValue();
                    SkipSpace();
                    if (!AtEnd && _s[_i] == ',') { _i++; continue; }
                    Expect('}');
                    return obj;
                }
            }

            private List<object> ReadArray()
            {
                var list = new List<object>();
                Expect('[');
                SkipSpace();
                if (!AtEnd && _s[_i] == ']') { _i++; return list; }
                while (true)
                {
                    list.Add(ReadValue());
                    SkipSpace();
                    if (!AtEnd && _s[_i] == ',') { _i++; continue; }
                    Expect(']');
                    return list;
                }
            }

            private string ReadString()
            {
                Expect('"');
                var sb = new StringBuilder();
                while (true)
                {
                    if (AtEnd) throw new FormatException("JSON の文字列が閉じていません。");
                    var c = _s[_i++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (AtEnd) throw new FormatException("JSON の文字列が閉じていません。");
                    var e = _s[_i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (_i + 4 > _s.Length) throw new FormatException("JSON の \\u が短すぎます。");
                            sb.Append((char)int.Parse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            _i += 4;
                            break;
                        default: throw new FormatException("JSON の知らないエスケープです。");
                    }
                }
            }

            private object ReadNumber()
            {
                var start = _i;
                while (_i < _s.Length && "+-0123456789.eE".IndexOf(_s[_i]) >= 0) _i++;
                var text = _s.Substring(start, _i - start);
                if (text.Length == 0) throw new FormatException("JSON の " + start + " 文字目が読めません。");
                long l;
                if (text.IndexOfAny(new[] { '.', 'e', 'E' }) < 0 && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out l)) return l;
                return double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }
    }
}

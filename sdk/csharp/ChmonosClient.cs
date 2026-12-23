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
        /// <summary>Chmonos を2つ以上動かしている時に、使う保存先のフォルダ（running の札の storeRoot と同じ文字列）。指定しなくても、つなぎ直しは最初につないだ保存先の Chmonos だけを待つ。</summary>
        public string Store { get; set; }

        /// <summary>探さずに直につなぐ先（例 http://127.0.0.1:39847）。試験用。127.0.0.1 以外は断る。</summary>
        public string BaseUrl { get; set; }

        /// <summary>トークンの控えの場所。既定は %LOCALAPPDATA%\ChmonosPlugins\{名前}-{名前の SHA-256 の先頭8桁}\tokens.json（名前の使えない字と「.」は _ にする）。</summary>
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
        public ChmonosException(int status, string code, string message, string part = null, List<Dictionary<string, object>> errors = null) : base(message)
        {
            Status = status;
            Code = code;
            Part = part;
            Errors = errors;
        }

        /// <summary>HTTP の状態（400・401・403・404・409・503 など）。</summary>
        public int Status { get; }
        /// <summary>機械が読む名前（scopeNotGranted・itemNotFound など）。無い時は null。</summary>
        public string Code { get; }
        /// <summary>manifest の誤りなら、どの欄か（name・menu など）。</summary>
        public string Part { get; }
        /// <summary>まとめて書く道（extensions の batch）が断った時の1件ずつの誤り（index・status・code・detail）。無ければ null。</summary>
        public List<Dictionary<string, object>> Errors { get; }
    }

    /// <summary>SendRawAsync の答え（状態・ヘッダー・本文）。</summary>
    public sealed class ChmonosResponse
    {
        internal ChmonosResponse(int status, Dictionary<string, string> headers, object body, string reason)
        {
            Status = status;
            Headers = headers;
            Body = body;
            Reason = reason;
        }

        /// <summary>HTTP の状態（200・304・412 など）。</summary>
        public int Status { get; }
        /// <summary>ヘッダー（名前の大小文字は問わない）。</summary>
        public Dictionary<string, string> Headers { get; }
        /// <summary>本文の JSON を読んだ物（無い・JSON でなければ null）。</summary>
        public object Body { get; }
        internal string Reason { get; }

        /// <summary>ヘッダーの値（名前の大小文字は問わない。無ければ null）。</summary>
        public string Header(string name)
        {
            string value;
            return Headers.TryGetValue(name, out value) ? value : null;
        }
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
        /// <summary>
        /// この SDK の版。Chmonos の版と同じ番号で、この版の Chmonos 以降で使える（/v1 の間は API の項目が増えるだけ。知らない欄は読み捨てる）。
        /// sdk/python/chmonos.py の SDK_VERSION と同じ値（SdkFunctionParityTests が照らす）
        /// </summary>
        public const string SdkVersion = "1.3.0";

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
        // つなぎ直しで待つ保存先。保存先を指定せずに探してつないだ時も、最初につないだ保存先に固定する
        // （別の保存先の Chmonos へ黙って切り替えない。前に許していれば窓も出ずに別の保存先を書いてしまう）。BaseUrl で直につないだ時は null
        private readonly string _pinnedStore;
        private long _after;
        private string _epoch = "";
        private bool _closed;

        private ChmonosClient(HttpClient http, ChmonosManifest manifest, ChmonosOptions options, string storeKey)
        {
            _http = http;
            _manifest = manifest;
            _options = options;
            _storeKey = storeKey;
            _pinnedStore = options.BaseUrl != null ? null : options.Store ?? storeKey;
        }

        /// <summary>つないだ先の保存先（BaseUrl で直につないだ時はその URL）。</summary>
        public string Store { get { return _storeKey; } }

        /// <summary>
        /// 最後に manifest を送った（許しを得た）時の Chmonos の答えの state：approved・pending（増えた所を人が窓で見ている。
        /// 許すまで前の内容のまま）・denied（変更は許されず前のまま）・approvalUnavailable。今の値は GET /v1/clients/me/manifest。
        /// </summary>
        public string ManifestState { get; private set; }

        /// <summary>直前の出来事の問い合わせで、溜まりすぎて捨てられた出来事の数（dropped）。PollEventsAsync を直に使う人向け。</summary>
        public long LastDropped { get; private set; }

        /// <summary>直前の出来事の問い合わせで、Chmonos が起動し直して通番を数え直していたか（購読は Chmonos のメモリにしか無いので送り直す要がある）。</summary>
        public bool LastReset { get; private set; }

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
            Locate(options, options.Store, out baseUrl, out storeKey);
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

        private static void Locate(ChmonosOptions options, string store, out string baseUrl, out string storeKey)
        {
            if (options.BaseUrl != null)
            {
                baseUrl = options.BaseUrl.TrimEnd('/');
                storeKey = options.Store ?? baseUrl;
                return;
            }

            var instance = FindRunning(store, options.RunningDir);
            baseUrl = "http://127.0.0.1:" + instance.Port.Value.ToString(CultureInfo.InvariantCulture);
            storeKey = instance.StoreRoot;
        }

        private static HttpClient CreateHttp(string baseUrl)
        {
            // 待つのは 127.0.0.1 だけ（docs/spec/local-api.md「守り」）。ほかへトークンを送らない
            var uri = new Uri(baseUrl);
            if (!uri.IsLoopback || uri.Scheme != "http") throw new ArgumentException("Chmonos の API は http://127.0.0.1:<ポート> だけです。");

            // プロキシの設定があってもトークンを外へ通さない。転送（3xx）にも従わない（転送先へ DefaultRequestHeaders のトークンが付く）
            return new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { BaseAddress = uri, Timeout = HttpTimeout };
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
            if (list.Count == 0) throw new ChmonosException(0, "notRunning", (store != null ? "保存先 " + store + " の " : "") + "Chmonos が見つかりません。Chmonos を起動してください。");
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
            // 控えのファイルは名前ごとなので、同じ名前の別のソフト（例えば同じ名前の Python と Unity の道具）のトークンも並ぶ。
            // 順に送り、別のソフトの物（409 otherProgram）は飛ばすだけで消さない（消すと相手が次に動いた時に同じ事が起き、互いに窓を出し合う）
            var dead = new List<string>();
            foreach (var saved in ReadTokens())
            {
                SetToken(saved);
                object sent;
                try
                {
                    sent = await SendAsync(new HttpMethod("PUT"), "/v1/clients/me/manifest", body, cancellationToken).ConfigureAwait(false);
                }
                catch (ChmonosException e) when (IsTooOld(e))
                {
                    throw TooOld(e.Status);
                }
                catch (ChmonosException e) when (e.Status == 409 && e.Code == "otherProgram")
                {
                    continue;
                }
                catch (ChmonosException e) when (e.Status == 401 || (e.Status == 403 && e.Code == "clientTokenRequired"))
                {
                    // 取り消された（401）・古い形のトークン（403 clientTokenRequired）：控えから捨てて次を試す。
                    // 有効なトークンにも 403 requestBlocked（止められた）が返るので、ほかの 403 は捨てずに上へ返す
                    dead.Add(saved);
                    continue;
                }

                if (dead.Count > 0) UpdateTokens(dead, null);
                var state = ChmonosJson.Str(sent as Dictionary<string, object>, "state");
                ManifestState = state;
                // 202 pending：増えた所を Chmonos が人に聞いている（許すまでは前の内容のまま使える）
                if (state == "pending") Say("Chmonos の窓で、変わった所を確かめて［許可］を押してください（許すまでは前の内容のままです）。");
                else if (state == "denied") Say("manifest の変更は許可されませんでした（前の内容のまま使えます）。");
                return;
            }

            _http.DefaultRequestHeaders.Authorization = null;
            if (dead.Count > 0)
            {
                // 許されなかった時も、使えないトークンを次に送り直さないよう先に捨てる
                UpdateTokens(dead, null);
                Say("控えたトークンが使えません。もう一度許可を求めます。");
            }

            string token;
            Say("Chmonos に許可を求めています。Chmonos の窓で［許可］を押してください。");
            Dictionary<string, object> ask;
            try
            {
                ask = await SendAsync(HttpMethod.Post, "/v1/clients/request", body, cancellationToken).ConfigureAwait(false) as Dictionary<string, object>;
            }
            catch (ChmonosException e) when (IsTooOld(e) || e.Status == 401)
            {
                // ここではトークンを付けていない（控えが無い・使えずに外した）。v1.2.0 はトークンなしの要求を 401 で断る
                throw TooOld(e.Status);
            }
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
            // 初回の許しは manifest ごと許したので、送り直しの「聞かずに書いた」と同じ approved
            ManifestState = "approved";
            UpdateTokens(null, token);
        }

        // 許しの口が無い古い Chmonos の印の1つ（code の無い 404＝道が無い）。code のある 404 は API の答えなのでそのまま。
        // もう1つの印、トークンなしの POST /v1/clients/request への 401（v1.2.0 は health・version・openapi.json の外を
        // トークンなしで通さない。v1.3.0 からこの口は通る）は、呼ぶ所で見る
        private static bool IsTooOld(ChmonosException e)
        {
            return e.Status == 404 && e.Code == null;
        }

        private static ChmonosException TooOld(int status)
        {
            return new ChmonosException(status, "chmonosTooOld", "この Chmonos はソフトの許可の口がありません。Chmonos v" + SdkVersion + " 以降が要ります。Chmonos を新しくしてください。");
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
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChmonosPlugins", TokenFolderName(_manifest.Name), "tokens.json");
            }
        }

        // _ へ置き換える字：Windows のファイル名に使えない字と「.」（「.」を残すと CON.tool の頭の CON が予約名に当たり、
        // 「.」「..」や末尾の「.」も Windows では別の意味になる）。Path.GetInvalidFileNameChars は OS で違い、Python と同じフォルダにならないので並べて持つ
        private const string InvalidNameChars = "<>:\"/\\|?*.";

        /// <summary>
        /// トークンの控えのフォルダ名：使えない字を _ にした名前＋「-」＋元の名前（UTF-8）の SHA-256 の先頭8桁（16進の小文字）。
        /// 置き換えだけだと a:b と a?b が同じフォルダになり、相手のトークンで manifest を送ると相手の登録を置き換えてしまう。
        /// sdk/python/chmonos.py の _token_folder_name と同じ名前を返す
        /// </summary>
        internal static string TokenFolderName(string name)
        {
            var safe = new StringBuilder();
            foreach (var c in name) safe.Append(c < 0x20 || InvalidNameChars.IndexOf(c) >= 0 ? '_' : c);
            byte[] digest;
            using (var sha = System.Security.Cryptography.SHA256.Create()) digest = sha.ComputeHash(Encoding.UTF8.GetBytes(name));
            safe.Append('-');
            for (var i = 0; i < 4; i++) safe.Append(digest[i].ToString("x2", CultureInfo.InvariantCulture));
            return safe.ToString();
        }

        // トークンは保存先ごとに、自分のユーザーのフォルダ（%LOCALAPPDATA%）の下にだけ控える。
        // 控えないと、起動のたびに許可の窓が出る。画面・ログ・プロジェクトのフォルダには出さない（Unity のプロジェクトに置くと共有や git に混ざる）。
        // 形は { 保存先: [トークン, …] }（同じ名前の別のソフトの分も並ぶ。sdk/python/chmonos.py と同じ形）
        private Dictionary<string, object> ReadTokenFile()
        {
            try
            {
                if (File.Exists(TokenFile)) return ChmonosJson.Parse(File.ReadAllText(TokenFile, Encoding.UTF8)) as Dictionary<string, object> ?? new Dictionary<string, object>();
            }
            catch (Exception)
            {
                // 壊れた控えは無い物として作り直す
            }

            return new Dictionary<string, object>();
        }

        // この保存先のトークン。前の形（保存先ごとに1つの文字列）も読み、合わない値は無い物とする
        private List<string> ReadTokens()
        {
            object value;
            var found = new List<string>();
            if (!ReadTokenFile().TryGetValue(_storeKey, out value)) return found;
            if (value is string single) value = new List<object> { single };
            if (value is List<object> list)
            {
                foreach (var item in list)
                {
                    if (item is string token && token.Length > 0) found.Add(token);
                }
            }

            return found;
        }

        // 書く直前に読み直す（同じ名前の別のソフトが間に足したトークンを消さない）
        private void UpdateTokens(ICollection<string> remove, string add)
        {
            var tokens = ReadTokenFile();
            var here = new List<object>();
            foreach (var token in ReadTokens())
            {
                if ((remove == null || !remove.Contains(token)) && token != add) here.Add(token);
            }

            if (add != null) here.Add(add);
            tokens[_storeKey] = here;
            var path = TokenFile;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            // 同じフォルダの一時ファイルに書いてから置き換える（書きかけで落ちても、ほかの保存先のトークンを失わない）。
            // .NET Standard 2.1 には上書きする File.Move が無いので、有れば File.Replace・無ければ File.Move
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, ChmonosJson.Write(tokens), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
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
        /// 誤りの文には Chmonos の title・detail・code だけを入れ、送った本文・トークンは入れない。
        /// path は / で始まる道だけ（http://… や //… は送らずに ArgumentException）。転送（3xx）には従わず ChmonosException
        /// </summary>
        public async Task<object> SendAsync(HttpMethod method, string path, object body, CancellationToken cancellationToken = default)
        {
            var answer = await SendRawAsync(method, path, body, null, cancellationToken).ConfigureAwait(false);
            if (answer.Status >= 200 && answer.Status < 300) return answer.Body;

            var problem = answer.Body as Dictionary<string, object>;
            var message = ChmonosJson.Str(problem, "detail") ?? ChmonosJson.Str(problem, "title") ?? answer.Reason;
            throw new ChmonosException(answer.Status, ChmonosJson.Str(problem, "code"), answer.Status + " " + message, ChmonosJson.Str(problem, "part"),
                problem != null && problem.ContainsKey("errors") ? ChmonosJson.Objs(problem, "errors") : null);
        }

        /// <summary>
        /// 1回の呼び出しを、状態とヘッダーごと返す（ETag・If-Match・If-None-Match を使う時に）。
        /// HTTP の状態では誤りにしない（304・412・404 なども Status で返す。誤りにするのは SendAsync・GetAsync などの方）。
        /// headers は足すヘッダー（If-Match など）。Authorization は渡せない（トークンはクライアントが付ける。ArgumentException）。
        /// 道の確かめ・トークン・転送に従わない事は SendAsync と同じ
        /// </summary>
        public async Task<ChmonosResponse> SendRawAsync(HttpMethod method, string path, object body = null, IDictionary<string, string> headers = null,
            CancellationToken cancellationToken = default)
        {
            // HttpRequestMessage は絶対 URL・//host… を BaseAddress より優先し、トークンを付けたままそちらへ送る。
            // /\host… も http では \ が / に読み替えられて //host… になり得るので断る
            if (path == null || path.Length == 0 || path[0] != '/' || (path.Length > 1 && (path[1] == '/' || path[1] == '\\')))
                throw new ArgumentException("道は / で始まる Chmonos の中の道だけです（例 /v1/items/1234567）。", nameof(path));
            using (var request = new HttpRequestMessage(method, path))
            {
                if (body != null) request.Content = new StringContent(ChmonosJson.Write(body), Encoding.UTF8, "application/json");
                if (headers != null)
                {
                    foreach (var pair in headers)
                    {
                        if (string.Equals(pair.Key, "Authorization", StringComparison.OrdinalIgnoreCase))
                            throw new ArgumentException("Authorization は渡せません（トークンはクライアントが付けます）。", nameof(headers));
                        if (!request.Headers.TryAddWithoutValidation(pair.Key, pair.Value))
                            throw new ArgumentException("要求のヘッダーに使えない名前です：" + pair.Key, nameof(headers));
                    }
                }

                using (var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false))
                {
                    var text = response.Content == null ? "" : await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    object parsed = null;
                    if (text.Length > 0)
                    {
                        try { parsed = ChmonosJson.Parse(text); } catch (FormatException) { }
                    }

                    var got = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var header in response.Headers) got[header.Key] = string.Join(", ", header.Value);
                    if (response.Content != null)
                    {
                        foreach (var header in response.Content.Headers) got[header.Key] = string.Join(", ", header.Value);
                    }

                    return new ChmonosResponse((int)response.StatusCode, got, parsed, response.ReasonPhrase);
                }
            }
        }

        // ---- よく使う物 ----
        // この区切りの関数は sdk/python/chmonos.py と1対1（Python は snake_case）。summary の「道：」は使う道で、
        // 試験（Chmonos.Api.Tests/SdkFunctionParityTests）が両言語のそろいと openapi にある事を照らす

        // 一覧の1回の件数と、まとめて引く件数の上限（API の決まり：一覧は1回200件まで・items/batch も200件まで）
        private const int PageMax = 200;
        // 確認の窓の結果を1回で待つ秒数。API は30秒まで待てるが、許しの結果と同じく道具の時間切れに当たらないよう少し短く
        private const int ConfirmWait = 25;
        // Unity へ送った結果を読み直す間。送りの状態の道には待つ口が無いので手元で間を空ける。
        // 取り込みは Unity の窓で人が選ぶので数秒〜数分かかり、1秒より細かく見ても早くならない。手元の 127.0.0.1 への GET なので軽い
        private static readonly TimeSpan SendPoll = TimeSpan.FromSeconds(1);

        // 拡張の値を読む道（付け先の種類ごと。global は名前空間全体の値）
        private static readonly Dictionary<string, string> ExtensionValuePaths = new Dictionary<string, string>
        {
            ["items"] = "/v1/items/{key}/extensions/{ns}",
            ["modifications"] = "/v1/modifications/{key}/extensions/{ns}",
            ["files"] = "/v1/files/{key}/extensions/{ns}",
            ["shops"] = "/v1/shops/{key}/extensions/{ns}",
        };

        /// <summary>道のひな形の {…} を、前から順に値で埋める（値は URL 用にエスケープする）。</summary>
        private static string Route(string template, params string[] values)
        {
            var next = 0;
            return System.Text.RegularExpressions.Regex.Replace(template, @"\{[^}]+\}", _ => Uri.EscapeDataString(values[next++] ?? ""));
        }

        private static string Query(string path, string name, string value)
        {
            if (value == null) return path;
            return path + (path.IndexOf('?') >= 0 ? "&" : "?") + name + "=" + Uri.EscapeDataString(value);
        }

        private static string Flag(bool? value)
        {
            return value == null ? null : value.Value ? "true" : "false";
        }

        private static List<Dictionary<string, object>> ObjList(object answer)
        {
            var list = new List<Dictionary<string, object>>();
            if (answer is List<object> values)
            {
                foreach (var value in values)
                {
                    if (value is Dictionary<string, object> d) list.Add(d);
                }
            }

            return list;
        }

        private async Task<Dictionary<string, object>> ObjAsync(Task<object> call)
        {
            return await call.ConfigureAwait(false) as Dictionary<string, object>;
        }

        /// <summary>商品1件。名前は ["name"]。道：GET /v1/items/{id}</summary>
        public Task<Dictionary<string, object>> GetItemAsync(string itemId, CancellationToken cancellationToken = default)
        {
            return ObjAsync(GetAsync(Route("/v1/items/{id}", itemId), cancellationToken));
        }

        /// <summary>
        /// 商品にユーザータグを1つ付ける（edit）。createMissing が true なら、タグの一覧に無い名前も一覧に足してから付ける。
        /// 道：POST /v1/items/{id}/user-tags
        /// </summary>
        public Task<Dictionary<string, object>> AddTagAsync(string itemId, string top, string sub = null, bool createMissing = false, CancellationToken cancellationToken = default)
        {
            var path = Route("/v1/items/{id}/user-tags", itemId) + (createMissing ? "?createMissing=true" : "");
            return ObjAsync(PostAsync(path, new Dictionary<string, object> { ["top"] = top, ["sub"] = sub }, cancellationToken));
        }

        /// <summary>今開いている画面と選んだ商品（watch）。選んだ商品の ID は ["selection"]["itemIds"]。道：GET /v1/plugin/current</summary>
        public Task<Dictionary<string, object>> GetCurrentAsync(CancellationToken cancellationToken = default)
        {
            return ObjAsync(GetAsync("/v1/plugin/current", cancellationToken));
        }

        /// <summary>画面の操作の知らせを受ける種類を選ぶ（itemOpened・selectionChanged・importFinished・screenChanged。watch）。道：PUT /v1/plugin/subscriptions</summary>
        public Task<object> SubscribeAsync(IEnumerable<string> kinds, CancellationToken cancellationToken = default)
        {
            return PutAsync("/v1/plugin/subscriptions", new Dictionary<string, object> { ["kinds"] = new List<string>(kinds) }, cancellationToken);
        }

        // ---- ページ送り ----

        /// <summary>
        /// 続きの印（cursor・nextCursor）を辿って、一覧の道の答えの key の欄を全部つないで返す。
        /// body が null なら GET（cursor・limit を問い合わせに足す）、あれば POST（体に足す）。max で件数の上限を切る。
        /// key は検索・/v1/items・/v1/recent が items、/v1/extensions/{ns}/items が ids
        /// </summary>
        public async Task<List<object>> FetchAllAsync(string path, Dictionary<string, object> body = null, int? max = null, string key = "items",
            int pageSize = PageMax, CancellationToken cancellationToken = default)
        {
            var found = new List<object>();
            string cursor = null;
            while (max == null || found.Count < max.Value)
            {
                var limit = max == null ? pageSize : Math.Min(pageSize, max.Value - found.Count);
                Dictionary<string, object> page;
                if (body == null)
                {
                    var url = Query(Query(path, "limit", limit.ToString(CultureInfo.InvariantCulture)), "cursor", cursor);
                    page = await ObjAsync(GetAsync(url, cancellationToken)).ConfigureAwait(false);
                }
                else
                {
                    var sent = new Dictionary<string, object>(body) { ["cursor"] = cursor, ["limit"] = limit };
                    page = await ObjAsync(PostAsync(path, sent, cancellationToken)).ConfigureAwait(false);
                }

                found.AddRange(ChmonosJson.List(page, key));
                var previous = cursor;
                cursor = ChmonosJson.Str(page, "nextCursor");
                if (string.IsNullOrEmpty(cursor)) break;
                // 同じ印が返り続けると終わらないので止める（本体の誤りか、道の取り違え）
                if (cursor == previous) throw new ChmonosException(0, "cursorRepeated", "続きの印が前と同じで、ページ送りが進みません（道：" + path + "）。");
            }

            if (max != null && found.Count > max.Value) found.RemoveRange(max.Value, found.Count - max.Value);
            return found;
        }

        /// <summary>
        /// 検索して当たった商品（要約）を全部返す。where は検索の式（{"text": "パーカー"} など）、sort は [{"field": "name", "order": "asc"}]。
        /// options は体に足す欄（["includeHidden"] = false など）。道：POST /v1/search
        /// </summary>
        public async Task<List<Dictionary<string, object>>> SearchAllAsync(object where = null, object sort = null, int? max = null,
            Dictionary<string, object> options = null, CancellationToken cancellationToken = default)
        {
            var body = options == null ? new Dictionary<string, object>() : new Dictionary<string, object>(options);
            if (where != null) body["where"] = where;
            if (sort != null) body["sort"] = sort;
            return ObjList(await FetchAllAsync("/v1/search", body, max, cancellationToken: cancellationToken).ConfigureAwait(false));
        }

        /// <summary>商品の一覧（要約）を全部返す。sort は "wishCount:desc,name" の形。道：GET /v1/items</summary>
        public async Task<List<Dictionary<string, object>>> ListItemsAsync(string sort = null, int? max = null, bool? hasUnityPackage = null,
            CancellationToken cancellationToken = default)
        {
            var path = Query(Query("/v1/items", "sort", sort), "hasUnityPackage", Flag(hasUnityPackage));
            return ObjList(await FetchAllAsync(path, null, max, cancellationToken: cancellationToken).ConfigureAwait(false));
        }

        // ---- 商品 ----

        /// <summary>ID をまとめて詳細を引く。{"items": [...], "missing": [見つからない ID]}。200件を超えたら分けて送る。道：POST /v1/items/batch</summary>
        public async Task<Dictionary<string, object>> GetItemsAsync(IEnumerable<string> ids, string include = null, CancellationToken cancellationToken = default)
        {
            var all = new List<string>(ids);
            var items = new List<object>();
            var missing = new List<object>();
            for (var start = 0; start < all.Count; start += PageMax)
            {
                var body = new Dictionary<string, object> { ["ids"] = all.GetRange(start, Math.Min(PageMax, all.Count - start)) };
                if (include != null) body["include"] = include;
                var page = await ObjAsync(PostAsync("/v1/items/batch", body, cancellationToken)).ConfigureAwait(false);
                items.AddRange(ChmonosJson.List(page, "items"));
                missing.AddRange(ChmonosJson.List(page, "missing"));
            }

            return new Dictionary<string, object> { ["items"] = items, ["missing"] = missing };
        }

        /// <summary>お気に入りを付ける・外す（edit）。答えは書いた後の商品。道：PUT /v1/items/{id}/favorite</summary>
        public Task<Dictionary<string, object>> SetFavoriteAsync(string itemId, bool value = true, CancellationToken cancellationToken = default)
        {
            return ObjAsync(PutAsync(Route("/v1/items/{id}/favorite", itemId), new Dictionary<string, object> { ["value"] = value }, cancellationToken));
        }

        /// <summary>非表示にする・戻す（edit）。道：PUT /v1/items/{id}/hidden</summary>
        public Task<Dictionary<string, object>> SetHiddenAsync(string itemId, bool value = true, CancellationToken cancellationToken = default)
        {
            return ObjAsync(PutAsync(Route("/v1/items/{id}/hidden", itemId), new Dictionary<string, object> { ["value"] = value }, cancellationToken));
        }

        /// <summary>メモを書く（null か空で消す。edit）。道：PUT /v1/items/{id}/memo</summary>
        public Task<Dictionary<string, object>> SetMemoAsync(string itemId, string memo, CancellationToken cancellationToken = default)
        {
            return ObjAsync(PutAsync(Route("/v1/items/{id}/memo", itemId), new Dictionary<string, object> { ["memo"] = memo }, cancellationToken));
        }

        /// <summary>ユーザータグを1つ外す（sub を省くと大分類ごと。edit）。道：POST /v1/items/{id}/user-tags/remove</summary>
        public Task<Dictionary<string, object>> RemoveTagAsync(string itemId, string top, string sub = null, CancellationToken cancellationToken = default)
        {
            return ObjAsync(PostAsync(Route("/v1/items/{id}/user-tags/remove", itemId), new Dictionary<string, object> { ["top"] = top, ["sub"] = sub }, cancellationToken));
        }

        /// <summary>属性の値を書く（["かわいさ"] = 80。名指しした物だけ・null で外す。edit）。道：PATCH /v1/items/{id}/attributes</summary>
        public Task<Dictionary<string, object>> SetAttributesAsync(string itemId, IDictionary<string, int?> values, bool createMissing = false,
            CancellationToken cancellationToken = default)
        {
            var path = Route("/v1/items/{id}/attributes", itemId) + (createMissing ? "?createMissing=true" : "");
            return ObjAsync(PatchAsync(path, new Dictionary<string, object> { ["values"] = values }, cancellationToken));
        }

        /// <summary>対応アバターを1つ手で足す（avatarId はアバターの商品 ID。edit）。道：POST /v1/items/{id}/avatars</summary>
        public Task<Dictionary<string, object>> AddAvatarAsync(string itemId, string avatarId, CancellationToken cancellationToken = default)
        {
            return ObjAsync(PostAsync(Route("/v1/items/{id}/avatars", itemId), new Dictionary<string, object> { ["avatarId"] = avatarId }, cancellationToken));
        }

        /// <summary>対応アバターを1つ消す（次の検出でも戻らない印を残す。edit）。道：POST /v1/items/{id}/avatars/remove</summary>
        public Task<Dictionary<string, object>> RemoveAvatarAsync(string itemId, string avatarId, CancellationToken cancellationToken = default)
        {
            return ObjAsync(PostAsync(Route("/v1/items/{id}/avatars/remove", itemId), new Dictionary<string, object> { ["avatarId"] = avatarId }, cancellationToken));
        }

        /// <summary>「使った」の足跡を打つ（edit）。道：POST /v1/items/{id}/recent</summary>
        public Task MarkUsedAsync(string itemId, CancellationToken cancellationToken = default)
        {
            return PostAsync(Route("/v1/items/{id}/recent", itemId), new Dictionary<string, object> { ["kind"] = "used" }, cancellationToken);
        }

        /// <summary>説明文（見出しごとの文と表示用の HTML）。道：GET /v1/items/{id}/description</summary>
        public Task<Dictionary<string, object>> GetDescriptionAsync(string itemId, CancellationToken cancellationToken = default)
        {
            return ObjAsync(GetAsync(Route("/v1/items/{id}/description", itemId), cancellationToken));
        }

        /// <summary>Chmonos の画面でこの商品のページを開く（open）。道：POST /v1/items/{id}/show</summary>
        public Task ShowItemAsync(string itemId, CancellationToken cancellationToken = default)
        {
            return PostAsync(Route("/v1/items/{id}/show", itemId), null, cancellationToken);
        }

        /// <summary>商品のファイルかフォルダをエクスプローラで開く（場所が1つなら path を省ける。open）。道：POST /v1/items/{id}/reveal</summary>
        public Task RevealItemAsync(string itemId, string path = null, CancellationToken cancellationToken = default)
        {
            return PostAsync(Route("/v1/items/{id}/reveal", itemId), new Dictionary<string, object> { ["path"] = path }, cancellationToken);
        }

        // ---- Unity へ送る ----

        /// <summary>
        /// 商品の unitypackage を開いている Unity へ送る（unity）。答えは送りの状態（sendId・state）。
        /// entry・zipHash は unitypackage が1つなら、project は開いている Unity が1つなら省ける。
        /// wait が true なら終わるまで待って終わりの状態を返す（WaitSendAsync と同じ）。道：POST /v1/items/{id}/send-to-unity
        /// </summary>
        public async Task<Dictionary<string, object>> SendToUnityAsync(string itemId, string entry = null, string zipHash = null, string project = null,
            bool allowVpmOverlap = false, bool wait = false, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            var body = new Dictionary<string, object> { ["entry"] = entry, ["zipHash"] = zipHash, ["project"] = project, ["allowVpmOverlap"] = allowVpmOverlap };
            var started = await ObjAsync(PostAsync(Route("/v1/items/{id}/send-to-unity", itemId), body, cancellationToken)).ConfigureAwait(false);
            return wait ? await WaitSendAsync(ChmonosJson.Str(started, "sendId"), timeout, cancellationToken).ConfigureAwait(false) : started;
        }

        /// <summary>
        /// 送りが終わるまで待ち、終わりの状態を返す（state が imported・alreadyPresent・cancelled・stopped・editorClosed・failed）。
        /// 送れなかった時も例外にせず状態で返す（problem に理由）。timeout で待つのをやめた時は、その時の状態（sending など）を返す。
        /// 道：GET /v1/unity/sends/{sendId}
        /// </summary>
        public async Task<Dictionary<string, object>> WaitSendAsync(string sendId, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            var clock = Stopwatch.StartNew();
            while (true)
            {
                var status = await ObjAsync(GetAsync(Route("/v1/unity/sends/{sendId}", sendId), cancellationToken)).ConfigureAwait(false);
                var state = ChmonosJson.Str(status, "state");
                if (state != "queued" && state != "sending") return status;
                if (timeout != null && clock.Elapsed >= timeout.Value) return status;
                await Task.Delay(SendPoll, cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>送りを止める（unity）。止まれば state が stopped。Unity に残った取り込みの窓は閉じない。道：POST /v1/unity/sends/{sendId}/cancel</summary>
        public Task<Dictionary<string, object>> CancelSendAsync(string sendId, CancellationToken cancellationToken = default)
        {
            return ObjAsync(PostAsync(Route("/v1/unity/sends/{sendId}/cancel", sendId), null, cancellationToken));
        }

        // ---- 一覧 ----

        /// <summary>ユーザータグの一覧と件数。道：GET /v1/user-tags</summary>
        public async Task<List<Dictionary<string, object>>> ListUserTagsAsync(CancellationToken cancellationToken = default)
        {
            return ObjList(await GetAsync("/v1/user-tags", cancellationToken).ConfigureAwait(false));
        }

        /// <summary>属性の一覧と評価した数。道：GET /v1/attributes</summary>
        public async Task<List<Dictionary<string, object>>> ListAttributesAsync(CancellationToken cancellationToken = default)
        {
            return ObjList(await GetAsync("/v1/attributes", cancellationToken).ConfigureAwait(false));
        }

        /// <summary>アバターの登録簿。道：GET /v1/avatars</summary>
        public async Task<List<Dictionary<string, object>>> ListAvatarsAsync(CancellationToken cancellationToken = default)
        {
            return ObjList(await GetAsync("/v1/avatars", cancellationToken).ConfigureAwait(false));
        }

        /// <summary>登録簿のアバター1つ。道：GET /v1/avatars/{id}</summary>
        public Task<Dictionary<string, object>> GetAvatarAsync(string avatarId, CancellationToken cancellationToken = default)
        {
            return ObjAsync(GetAsync(Route("/v1/avatars/{id}", avatarId), cancellationToken));
        }

        /// <summary>ショップ（星・メモ・件数）。道：GET /v1/shops</summary>
        public async Task<List<Dictionary<string, object>>> ListShopsAsync(CancellationToken cancellationToken = default)
        {
            return ObjList(await GetAsync("/v1/shops", cancellationToken).ConfigureAwait(false));
        }

        /// <summary>ショップ1つ（key は一覧の key）。道：GET /v1/shops/{key}</summary>
        public Task<Dictionary<string, object>> GetShopAsync(string key, CancellationToken cancellationToken = default)
        {
            return ObjAsync(GetAsync(Route("/v1/shops/{key}", key), cancellationToken));
        }

        /// <summary>改変の一覧。includeDetached で外した使用アイテムも入れる。道：GET /v1/modifications</summary>
        public async Task<List<Dictionary<string, object>>> ListModificationsAsync(bool includeDetached = false, CancellationToken cancellationToken = default)
        {
            return ObjList(await GetAsync(Query("/v1/modifications", "include", includeDetached ? "detached" : null), cancellationToken).ConfigureAwait(false));
        }

        /// <summary>改変1つ。道：GET /v1/modifications/{id}</summary>
        public Task<Dictionary<string, object>> GetModificationAsync(string modificationId, bool includeDetached = false, CancellationToken cancellationToken = default)
        {
            return ObjAsync(GetAsync(Query(Route("/v1/modifications/{id}", modificationId), "include", includeDetached ? "detached" : null), cancellationToken));
        }

        // ---- 改変 ----

        /// <summary>改変を作る（avatarId は登録簿のアバター。同じアバターに同じ名前があれば 409。organize）。道：POST /v1/modifications</summary>
        public Task<Dictionary<string, object>> CreateModificationAsync(string avatarId, string name, CancellationToken cancellationToken = default)
        {
            return ObjAsync(PostAsync("/v1/modifications", new Dictionary<string, object> { ["avatarId"] = avatarId, ["name"] = name }, cancellationToken));
        }

        /// <summary>改変の使用アイテムに商品を足す（どのファイルを使ったかは分かる時だけ書く。organize）。道：POST /v1/modifications/{id}/members</summary>
        public Task<Dictionary<string, object>> AddModificationItemAsync(string modificationId, string itemId, long? variationId = null, string fileHash = null,
            string package = null, CancellationToken cancellationToken = default)
        {
            var body = new Dictionary<string, object> { ["itemId"] = itemId, ["variationId"] = variationId, ["fileHash"] = fileHash, ["package"] = package };
            return ObjAsync(PostAsync(Route("/v1/modifications/{id}/members", modificationId), body, cancellationToken));
        }

        /// <summary>
        /// 改変の使用アイテムを順に Unity へ送る（unity）。choices は選ぶ必要がある行の [{"index", "zipHash", "entry"}]（GET …/send-plan で分かる）。
        /// wait が true なら終わるまで待つ（SendToUnityAsync と同じ）。道：POST /v1/modifications/{id}/send-to-unity
        /// </summary>
        public async Task<Dictionary<string, object>> SendModificationToUnityAsync(string modificationId, string project = null,
            IList<Dictionary<string, object>> choices = null, bool allowVpmOverlap = false, bool wait = false, TimeSpan? timeout = null,
            CancellationToken cancellationToken = default)
        {
            var body = new Dictionary<string, object> { ["project"] = project, ["choices"] = choices, ["allowVpmOverlap"] = allowVpmOverlap };
            var started = await ObjAsync(PostAsync(Route("/v1/modifications/{id}/send-to-unity", modificationId), body, cancellationToken)).ConfigureAwait(false);
            return wait ? await WaitSendAsync(ChmonosJson.Str(started, "sendId"), timeout, cancellationToken).ConfigureAwait(false) : started;
        }

        /// <summary>
        /// 改変を削除する（200件まで。organize）。Chmonos に確認の窓が出て、人が答えるまで待つ（WaitConfirmAsync と同じ）。
        /// 道：POST /v1/modifications/delete
        /// </summary>
        public async Task<Dictionary<string, object>> DeleteModificationsAsync(IEnumerable<string> ids, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            var answer = await PostAsync("/v1/modifications/delete", new Dictionary<string, object> { ["ids"] = new List<string>(ids) }, cancellationToken).ConfigureAwait(false);
            return await ConfirmedAsync(answer, timeout, cancellationToken).ConfigureAwait(false);
        }

        // ---- 確認の窓 ----

        /// <summary>
        /// 確認の窓が要る書き込みの結果を待つ。done なら確かめの控え（confirmId・state "done"・trusted・busy など）を返す。
        /// ［キャンセル］（confirmationDenied）・窓の間に対象が変わった（changedWhileConfirming）・窓が閉じている（approvalUnavailable）・
        /// 失敗（commandFailed など）は ChmonosException（Code は控えの code）。timeout で待つのをやめた時は state が pending か running の控えを返す
        /// （送り直すと窓がもう1つ出るので、続けて待つか CancelConfirmAsync でやめる）。道：GET /v1/confirms/{confirmId}
        /// </summary>
        public async Task<Dictionary<string, object>> WaitConfirmAsync(string confirmId, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            var clock = Stopwatch.StartNew();
            while (true)
            {
                var wait = ConfirmWait;
                // 残りは切り上げる（切り捨てると1秒未満の残りで wait=0 になり、期限まで間を空けずに問い合わせ続ける）
                if (timeout != null) wait = (int)Math.Ceiling(Math.Max(0, Math.Min(ConfirmWait, (timeout.Value - clock.Elapsed).TotalSeconds)));
                var path = Route("/v1/confirms/{confirmId}", confirmId) + "?wait=" + wait.ToString(CultureInfo.InvariantCulture);
                var status = await ObjAsync(GetAsync(path, cancellationToken)).ConfigureAwait(false);
                var state = ChmonosJson.Str(status, "state");
                if (state == "done") return status;
                if (state != "pending" && state != "running")
                {
                    var code = ChmonosJson.Str(status, "code") ?? state;
                    throw new ChmonosException(ConfirmErrorStatus(code), code, ChmonosJson.Str(status, "detail") ?? "行いませんでした（" + state + "）。");
                }

                if (timeout != null && clock.Elapsed >= timeout.Value) return status;
            }
        }

        // 確認の窓が done 以外で終わった時の code を、その場で行った時に返る HTTP の状態へ写す（local-api-organize.md「答えの形」）。
        // 表に無い code（confirmationDenied・changedWhileConfirming）は 409
        private static int ConfirmErrorStatus(string code)
        {
            switch (code)
            {
                case "approvalUnavailable":
                case "storeBusy": return 503;
                case "scopeNotGranted": return 403;
                case "commandFailed": return 500;
                default: return 409;
            }
        }

        /// <summary>確認の窓を待つ書き込みをやめる（人が答える前だけ。許した後は 409 confirmEnded）。道：POST /v1/confirms/{confirmId}/cancel</summary>
        public Task<Dictionary<string, object>> CancelConfirmAsync(string confirmId, CancellationToken cancellationToken = default)
        {
            return ObjAsync(PostAsync(Route("/v1/confirms/{confirmId}/cancel", confirmId), null, cancellationToken));
        }

        // 確認の窓が要る道の答えを、窓を待った後の控えの形にそろえる。信頼したソフトは API がその場で行う（答えは 204・{busy}）
        private async Task<Dictionary<string, object>> ConfirmedAsync(object answer, TimeSpan? timeout, CancellationToken cancellationToken)
        {
            var dict = answer as Dictionary<string, object>;
            var confirmId = ChmonosJson.Str(dict, "confirmId");
            if (!string.IsNullOrEmpty(confirmId)) return await WaitConfirmAsync(confirmId, timeout, cancellationToken).ConfigureAwait(false);
            return new Dictionary<string, object> { ["confirmId"] = null, ["state"] = "done", ["trusted"] = true, ["busy"] = ChmonosJson.Str(dict, "busy") };
        }

        // ---- 拡張の欄（自分のソフトの情報） ----

        /// <summary>
        /// 付け先1つの、名前空間 ns の値（namespace・target・key・values）。
        /// target は items・modifications・files・shops・global（global は key を省く）。道：GET /v1/items/{key}/extensions/{ns}
        /// </summary>
        public Task<Dictionary<string, object>> GetExtensionValuesAsync(string ns, string target, string key = null, CancellationToken cancellationToken = default)
        {
            if (target == "global") return ObjAsync(GetAsync(Route("/v1/extensions/{ns}/data", ns), cancellationToken));
            string template;
            if (target == null || !ExtensionValuePaths.TryGetValue(target, out template))
            {
                throw new ArgumentException("target は items・modifications・files・shops・global のどれかです。");
            }

            return ObjAsync(GetAsync(Route(template, key, ns), cancellationToken));
        }

        /// <summary>
        /// 値をまとめて書く（持ち主だけ・200件まで）。entries は [{"target", "key", "mode": "patch" か "put", "values"}]。
        /// 1件でも誤りがあれば何も書かず ChmonosException（Errors に1件ずつの誤り）。道：POST /v1/extensions/{ns}/batch
        /// </summary>
        public Task<Dictionary<string, object>> WriteExtensionsAsync(string ns, IEnumerable<Dictionary<string, object>> entries, CancellationToken cancellationToken = default)
        {
            var body = new Dictionary<string, object> { ["entries"] = new List<Dictionary<string, object>>(entries) };
            return ObjAsync(PostAsync(Route("/v1/extensions/{ns}/batch", ns), body, cancellationToken));
        }

        /// <summary>
        /// 前に見た通番 since より後の変化（epoch・sequence・reload・changes）。次は答えの sequence と epoch を渡す。
        /// reload が true なら Chmonos が起動し直したので、読み直す。道：GET /v1/changes
        /// </summary>
        public Task<Dictionary<string, object>> GetChangesAsync(long since = 0, string epoch = null, CancellationToken cancellationToken = default)
        {
            return ObjAsync(GetAsync(Query(Query("/v1/changes", "since", since.ToString(CultureInfo.InvariantCulture)), "epoch", epoch), cancellationToken));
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
            LastDropped = ChmonosJson.Long(answer, "dropped");
            LastReset = poll.Reset;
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
        /// 最初につないだ保存先の Chmonos を探し直し（別の保存先の Chmonos にはつながない）、manifest を送り直して（トークンが効かなければ許可を求め直して）から onReconnected を呼ぶ。
        /// 購読は Chmonos のメモリにしか無いので、onReconnected で送り直す。止める（cancellationToken）とすぐ抜けて、bye を送る。
        /// 許可されなかった・manifest の誤りなど、待っても直らない時は ChmonosException で終わる。
        /// 溜まりすぎて捨てられた出来事があれば onDropped(数) を呼ぶ（null なら知らせ（Log）に1行）。
        /// onOther・onReconnected・onDropped が投げた誤りは、つなぎ直さずにそのまま外へ出す
        /// </summary>
        public async Task RunAsync(Func<ChmonosEvent, Task<string>> onMenu, CancellationToken cancellationToken,
            Func<ChmonosEvent, Task> onOther = null, Func<Task> onReconnected = null, Func<long, Task> onDropped = null)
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
                        if (LastDropped > 0)
                        {
                            var dropped = LastDropped;
                            if (onDropped != null) await CallAsync(() => onDropped(dropped), cancellationToken).ConfigureAwait(false);
                            else Say("知らせを " + dropped.ToString(CultureInfo.InvariantCulture) + " 件受け取れませんでした（溜まりすぎて Chmonos が古い方から捨てた）。今の状態は GetCurrentAsync・GetChangesAsync で取り直してください。");
                        }

                        // 手を付けた所までだけ通番を進める。まとめて進めると、途中の結果を返す通信が失敗してつなぎ直した時に、残りの押しが黙って消える。
                        // 手を付けた1件は、処理を二重に走らせないよう取り直さない
                        var last = _after;
                        foreach (var e in poll.Events)
                        {
                            // 止めたら、取ってきた残りの知らせには手を付けない（新しい処理を始めない）
                            if (cancellationToken.IsCancellationRequested) break;
                            _after = e.Seq;
                            if (e.Kind != "menu")
                            {
                                if (onOther != null) await CallAsync(() => onOther(e), cancellationToken).ConfigureAwait(false);
                                continue;
                            }

                            await HandleMenuAsync(e, onMenu, cancellationToken).ConfigureAwait(false);
                        }

                        if (!cancellationToken.IsCancellationRequested) _after = last;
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

        // 止めた後に、始めていた処理の結果を返そうとする長さ。返すのは 127.0.0.1 への小さな POST で普段は一瞬なので、
        // bye（CloseAsync）と同じ3秒で足りる。これを超えて待つと、止めたソフトが HttpClient の時間切れ（60秒）まで終わらない
        private static readonly TimeSpan ReplyAfterStop = TimeSpan.FromSeconds(3);

        private async Task HandleMenuAsync(ChmonosEvent e, Func<ChmonosEvent, Task<string>> onMenu, CancellationToken stopToken)
        {
            bool ok;
            string message;
            try
            {
                // null も空も「終わりました」（Python の run と同じ。空の文では Chmonos の帯に何も出ない）
                message = await onMenu(e).ConfigureAwait(false);
                if (string.IsNullOrEmpty(message)) message = "終わりました";
                ok = true;
            }
            catch (Exception ex)
            {
                ok = false;
                message = "失敗しました：" + ex.Message;
            }

            // 止めた後でも、済ませた処理の結果は返したいので、止めの合図からさらに ReplyAfterStop だけ待つ
            using (var replyStop = new CancellationTokenSource())
            using (stopToken.Register(() => replyStop.CancelAfter(ReplyAfterStop)))
            {
                try
                {
                    await ReplyAsync(e, ok, message, replyStop.Token).ConfigureAwait(false);
                }
                catch (ChmonosException ex) when (ex.Status == 400 || ex.Status == 404)
                {
                    Say("結果を返せませんでした（" + ex.Message + "）。この1件は諦めて続けます。");
                }
                catch (OperationCanceledException) when (replyStop.IsCancellationRequested)
                {
                    Say("止めたので、結果を返すのをやめました。");
                }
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
                        // 別の保存先の Chmonos だけが動いている時も notRunning（つなぎ直しは最初の保存先だけ）
                        if (_pinnedStore != null && (e as ChmonosException)?.Code == "notRunning") Say(_pinnedStore + " の Chmonos を待っています。");
                        else Say("まだつながりません（" + e.Message + "）。");
                    }
                }

                Say(((int)wait.TotalSeconds).ToString(CultureInfo.InvariantCulture) + "秒後に探し直します。");
                await Delay(wait, cancellationToken).ConfigureAwait(false);
                wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, RetryMax.Ticks));
                attempt = true;
            }
        }

        // 札を読み直して、つなぐ先を今の Chmonos に合わせる（起動し直すとポートが変わる）。探すのは最初につないだ保存先だけ
        private void Relocate()
        {
            string baseUrl, storeKey;
            Locate(_options, _pinnedStore, out baseUrl, out storeKey);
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

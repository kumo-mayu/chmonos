using Chmonos.Core.Models;
using Chmonos.Query;

namespace Chmonos.Api;

/// <summary>購読の置き換えの結果（<see cref="PluginEventHub.Subscribe"/>）。</summary>
internal enum PluginSubscribeResult
{
    Ok,

    /// <summary>今の控えにこのソフトが無い（取り消された・求め直して ID が変わった）。</summary>
    Gone,

    /// <summary>今の控えで許していない種類を求めた。</summary>
    NotGranted,
}

/// <summary>画面のスレッドで読んだ今の画面（<see cref="PluginEventHub.ScreenReader"/>）。選択を持たない画面・読まなかった時は <see cref="SelectedItemIds"/> が null。</summary>
public sealed record PluginScreenNow(PluginScreen Screen, IReadOnlyList<string>? SelectedItemIds);

/// <summary>右クリックなどに出すソフト1つ（「プラグイン ▸ {名前} ▸ …」の {名前} の段）。</summary>
public sealed record PluginMenuSoftware(string ClientId, string Name, PluginMenuReason Reason, IReadOnlyList<PluginMenuEntry> Items, bool Launches = false);

/// <summary>出す項目1つ（子を持てば下の段を開くだけ）。</summary>
public sealed record PluginMenuEntry(string Id, string Label, PluginMenuReason Reason, IReadOnlyList<PluginMenuEntry> Children);

/// <summary>押した結果。積めたら <see cref="Seq"/> が出来事の通番、積めなければ <see cref="Reason"/> が理由。</summary>
public sealed record PluginMenuSendResult(bool Sent, long Seq, string Name, PluginMenuReason Reason);

/// <summary>
/// 起動待ちに持った結果（<see cref="PluginEventHub.HoldForLaunchAsync"/>）。持てなければ <see cref="Reason"/> が理由。
/// <see cref="Delivered"/> は、ソフトが取りに来て列へ積んだら出来事の通番（結果の口の照らしに使う）、時間切れ・取り消し・捨てたら null で終わる
/// </summary>
public sealed record PluginLaunchHoldResult(bool Held, string Name, PluginMenuReason Reason, Task<long?> Delivered)
{
    internal static PluginLaunchHoldResult Refused(string name, PluginMenuReason reason) => new(false, name, reason, Task.FromResult<long?>(null));
}

/// <summary>押した時に聞く物の段取りと、押せない理由（押せれば Ok）。</summary>
/// <param name="Asked">聞いた時の宣言。答えと一緒に送る所へ渡し、窓を開いている間に変わっていないかを照らす。</param>
public sealed record PluginAskPlanResult(PluginMenuReason Reason, PluginAskPlan Plan, PluginMenuItemRef? Asked = null);

/// <summary>ソフトが返した結果（帯の文を差し替える）。<see cref="Message"/> は切った後の文。</summary>
public sealed record PluginMenuResult(string ClientId, string Name, long Seq, bool Ok, string Message);

/// <summary>
/// ソフトへの出来事の列（plan 44 の①・docs/spec/plugins.md）。ソフトごとに列を持ち、ソフトが <c>GET /v1/plugin/events</c> で取りに来る（Chmonos から外へつながない）。
/// アプリ（<c>ApiRunner</c>）が1つ持ち、API を止めて始め直しても（ポートの変更・トークンの作り直し）購読と通番を保つ。
/// 通番と起動の名前（<see cref="Epoch"/>）はアプリの起動ごとに新しくなる（<c>/v1/changes</c> と同じ考え）。
/// 誰も購読していなければ <see cref="Watches"/> が false で、画面は出来事を作らない（ふだんの重さを増やさない）
/// </summary>
public sealed class PluginEventHub(Func<DateTimeOffset>? clock = null)
{
    /// <summary>
    /// ソフトごとの列の上限。1件は数百バイト（選択は ID が最大 <see cref="MaxSelectionIds"/> 個で約20KB）なので、選択で埋まっても1ソフト約5MB に収まる。
    /// ソフトは返ってきたらすぐ次を聞くので、ふつうは数件しか溜まらない。256 は、ソフトが数分止まっている間の選択の変化も取りこぼさない程度
    /// </summary>
    internal const int Capacity = 256;

    /// <summary>
    /// 選択の出来事に載せる ID の上限。2万件を全部選ぶと ID だけで約40万字になり、列に256件溜まると百MB を超える。
    /// ソフトが選んだ物に何かをする使い方なら数百件で足りる見込みで、超えたら数（<c>count</c>）と切った印（<c>truncated</c>）で伝える
    /// </summary>
    public const int MaxSelectionIds = 1000;

    /// <summary>待つ上限（秒）。許しの結果を待つのと同じ：道具の HTTP の時間切れ（HttpClient の既定は100秒）より十分短く。</summary>
    internal const int MaxWaitSeconds = 30;

    public const string ItemOpened = "itemOpened";
    public const string SelectionChanged = "selectionChanged";
    public const string ImportFinished = "importFinished";
    public const string ScreenChanged = "screenChanged";

    /// <summary>購読できる種類（並べる順）。許しの名前は <see cref="ApiScopes.WatchOf"/>（<see cref="ApiScopes.Watches"/>）。</summary>
    public static IReadOnlyList<string> Kinds { get; } = [ItemOpened, SelectionChanged, ImportFinished, ScreenChanged];

    /// <summary>
    /// 今の画面を読む（<c>GET /v1/plugin/current</c>）。App が差し込み、画面のスレッドで読んで返す。引数は選択も読むか。
    /// 画面がまだ無い（起動の途中・閉じた後）なら null
    /// </summary>
    public Func<bool, Task<PluginScreenNow?>>? ScreenReader { get; set; }

    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.Now);
    private readonly object _lock = new();
    private readonly Dictionary<string, Subscriber> _subscribers = new(StringComparer.Ordinal);

    /// <summary>誰かが購読している種類（入れ物ごと差し替える。画面のスレッドから錠を取らずに見るため）。</summary>
    private volatile HashSet<string> _watched = new(StringComparer.Ordinal);

    /// <summary>今つないでいる API の許しの控え（止まっている間は null で、出来事を作らせない）。</summary>
    private ApiClientBook? _book;

    /// <summary>起動の名前（通番を数え直したことを見分ける）。</summary>
    public string Epoch { get; } = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();

    private sealed class Subscriber
    {
        public HashSet<string> Kinds { get; } = new(StringComparer.Ordinal);

        public Queue<PluginEvent> Events { get; } = new();

        public long LastSeq { get; set; }

        /// <summary>
        /// あふれで捨てていない、いちばん古い通番（<c>dropped</c> を数える起点）。列の頭から数えないのは、許しを外した種類を列から除くと
        /// 頭が飛び、除いた分まで「あふれで捨てた」に数えてしまうため（外した種類の数をソフトへ漏らさない）
        /// </summary>
        public long FirstKept { get; set; } = 1;

        /// <summary>積んだら終わる（待っている問い合わせを起こす）。画面のスレッドで積むので、続きは別のスレッドで走らせる。</summary>
        public TaskCompletionSource Signal { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public DateTimeOffset? LastPolledAt { get; set; }

        public int Waiting { get; set; }

        /// <summary>取り消された（待っている問い合わせは、出来事が無くてもすぐ返る）。</summary>
        public bool Removed { get; set; }

        /// <summary>項目を押して積んだ出来事（結果を受けられる物。新しい順に <see cref="KeepSends"/> まで）。</summary>
        public LinkedList<(long Seq, DateTimeOffset At)> Sends { get; } = new();

        /// <summary>
        /// ソフトが終わると知らせた（<c>POST /v1/plugin/bye</c>）。次に取りに来るまで応答していない扱い：最後に取りに来てから
        /// <see cref="RespondWindow"/> の間は応答中とみなすので、閉じた直後に押すと起動せずに積み、次の起動で古い操作が走っていた
        /// </summary>
        public bool SaidBye { get; set; }

        /// <summary>起動待ち（列の外に1つだけ持つ押し。最初に取りに来た時に列へ積む）。</summary>
        public LaunchHold? Launch { get; set; }
    }

    /// <summary>起動待ちの押し1つ。<see cref="Delivered"/> は列へ積んだら通番、捨てたら null で終わる。</summary>
    private sealed record LaunchHold(PluginMenuPressed Pressed, DateTimeOffset At, TaskCompletionSource<long?> Delivered);

    /// <summary>今つないでいる API があるか（試験）。</summary>
    internal bool IsAttached => _book is not null;

    /// <summary>この種類を誰かが購読しているか（API が動いていなければ false）。画面はこれを見てから出来事を作る。</summary>
    public bool Watches(string kind) => _book is not null && _watched.Contains(kind);

    /// <summary>商品ページを開いた。</summary>
    public void PublishItemOpened(string itemId)
        => Publish(ItemOpened, (seq, at) => new PluginEvent(seq, Epoch, ItemOpened, at, new PluginItemOpened(itemId), null, null));

    /// <summary>複数選択が変わった（まとめるのは画面の側）。ID は先頭から <see cref="MaxSelectionIds"/> まで載せる。</summary>
    public void PublishSelection(string screen, IReadOnlyList<string> itemIds)
    {
        if (!Watches(SelectionChanged))
        {
            return;
        }

        var selection = SelectionOf(screen, itemIds);
        Publish(SelectionChanged, (seq, at) => new PluginEvent(seq, Epoch, SelectionChanged, at, null, selection, null));
    }

    private static PluginSelection SelectionOf(string screen, IReadOnlyList<string> itemIds)
    {
        var truncated = itemIds.Count > MaxSelectionIds;
        return new PluginSelection(screen, truncated ? itemIds.Take(MaxSelectionIds).ToList() : itemIds.ToList(), itemIds.Count, truncated);
    }

    /// <summary>開いている画面が変わった（同じ画面を流し直さない・右の欄の変化をまとめるのは画面の側）。</summary>
    public void PublishScreen(PluginScreen screen)
        => Publish(ScreenChanged, (seq, at) => new PluginEvent(seq, Epoch, ScreenChanged, at, null, null, null, ScreenChanged: screen));

    /// <summary>
    /// 今の画面（<c>GET /v1/plugin/current</c>）。通番は画面を読む前に取る：読んだ後に取ると、その間に積んだ画面の変化を
    /// ソフトが after で飛ばしてしまう（先に取れば、重なっても同じ画面を2回受けるだけ）
    /// </summary>
    internal async Task<PluginCurrentAnswer?> CurrentAsync(string clientId, bool withSelection)
    {
        long last;
        lock (_lock)
        {
            last = _subscribers.TryGetValue(clientId, out var subscriber) ? subscriber.LastSeq : 0;
        }

        if (ScreenReader is not { } read || await read(withSelection) is not { } now)
        {
            return null;
        }

        var selection = withSelection && now.SelectedItemIds is { } ids ? SelectionOf(now.Screen.Screen, ids) : null;
        return new PluginCurrentAnswer(Epoch, last, now.Screen, selection);
    }

    /// <summary>取り込みが終わった。</summary>
    public void PublishImport(PluginImport import)
        => Publish(ImportFinished, (seq, at) => new PluginEvent(seq, Epoch, ImportFinished, at, null, null, import));

    private void Publish(string kind, Func<long, DateTimeOffset, PluginEvent> create)
    {
        if (!Watches(kind))
        {
            return;
        }

        var at = _clock();
        lock (_lock)
        {
            foreach (var subscriber in _subscribers.Values.Where(subscriber => subscriber.Kinds.Contains(kind)))
            {
                subscriber.LastSeq++;
                subscriber.Events.Enqueue(create(subscriber.LastSeq, at));
                Trim(subscriber);
                Wake(subscriber);
            }
        }
    }

    /// <summary>あふれたら古い方から捨てる（錠の中で呼ぶ）。捨てた数は、取りに来たときに通番の飛びから数える（dropped）。</summary>
    private static void Trim(Subscriber subscriber)
    {
        while (subscriber.Events.Count > Capacity)
        {
            subscriber.FirstKept = subscriber.Events.Dequeue().Seq + 1;
        }
    }

    /// <summary>待っている問い合わせを起こす（錠の中で呼ぶ）。</summary>
    private static void Wake(Subscriber subscriber)
    {
        var signal = subscriber.Signal;
        subscriber.Signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        signal.TrySetResult();
    }

    /// <summary>入口が錠を取る前に呼ぶ（試験が、本文を待つ間の取り消し・許しの変更を差し込むため）。</summary>
    internal Action? BeforeSubscribeForTest { get; set; }

    /// <summary>
    /// 購読を丸ごと置き換え、今の最後の通番を返す。入口の確かめ（要求の初めの控え）に加えて、錠の中で今の控えの許しを照らす：
    /// 入口は本文を待つ間に古い控えを持ったままになり、その間に取り消し・チェックを外した後でも購読できていた（読み直しの知らせは
    /// 同じ錠の中で購読を外すので、錠の中で今の控えを見れば、どちらが先でも外した種類は残らない）。
    /// 取り消されていれば <see cref="PluginSubscribeResult.Gone"/>、外された種類があれば <see cref="PluginSubscribeResult.NotGranted"/> で、購読は変えない
    /// </summary>
    internal (PluginSubscribeResult Result, long Last) Subscribe(string clientId, IReadOnlyCollection<string> kinds)
    {
        BeforeSubscribeForTest?.Invoke();
        lock (_lock)
        {
            if (_book?.ById(clientId) is not { } client)
            {
                return (PluginSubscribeResult.Gone, 0);
            }

            if (kinds.Any(kind => !client.Scopes.Contains(ApiScopes.WatchOf(kind), StringComparer.Ordinal)))
            {
                return (PluginSubscribeResult.NotGranted, 0);
            }

            var subscriber = SubscriberOf(clientId);
            subscriber.Kinds.Clear();
            subscriber.Kinds.UnionWith(kinds);
            RecomputeWatched();
            return (PluginSubscribeResult.Ok, subscriber.LastSeq);
        }
    }

    /// <summary>今購読している種類（並べる順で）。</summary>
    internal IReadOnlyList<string> KindsOf(string clientId)
    {
        lock (_lock)
        {
            return _subscribers.TryGetValue(clientId, out var subscriber) ? Kinds.Where(subscriber.Kinds.Contains).ToList() : [];
        }
    }

    private Subscriber SubscriberOf(string clientId)
    {
        if (!_subscribers.TryGetValue(clientId, out var subscriber))
        {
            subscriber = new Subscriber();
            _subscribers[clientId] = subscriber;
        }

        return subscriber;
    }

    private void RecomputeWatched()
        => _watched = _subscribers.Values.SelectMany(subscriber => subscriber.Kinds).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// <paramref name="after"/> より後の出来事を返す。無ければ <paramref name="wait"/> まで待ち、空で返す。
    /// 起動の名前が違う・<paramref name="after"/> がまだ無い通番なら、頭から返して <c>reset</c> を立てる（起動し直した後の古い after を見分ける）。
    /// 止める（<paramref name="cancellationToken"/>）と、その時点の答えを返す
    /// </summary>
    internal async Task<PluginEventsAnswer> WaitAsync(string clientId, long after, string? epoch, TimeSpan wait, CancellationToken cancellationToken)
    {
        var until = DateTime.UtcNow + wait;
        Subscriber subscriber;
        lock (_lock)
        {
            // 入口でトークンを確かめた後、ここに来るまでに許しを取り消されると、消した控えを作り直して取り消したソフトを
            // 最長30秒待たせ、控えも残していた（試験を並べた負荷で断続的に現れた）。錠の中で行が残っているかを見る。
            // 取り消しの読み直し（OnClientsChanged）も同じ錠を取るので、この後に取り消されれば、そちらが控えを外して起こす
            if (_book is { } book && book.ById(clientId) is null)
            {
                return new PluginEventsAnswer(Epoch, Math.Max(after, 0), false, 0, []);
            }

            subscriber = SubscriberOf(clientId);
            subscriber.LastPolledAt = _clock();
            subscriber.Waiting++;
            subscriber.SaidBye = false;

            // 起動待ちは、ここ（新しく取りに来た入口）でだけ列へ積む。既に待っている問い合わせは起動の前のソフトの物なので、起こして渡さない
            DeliverLaunch(subscriber);
        }

        try
        {
            while (true)
            {
                Task signal;
                TimeSpan remaining;
                lock (_lock)
                {
                    var answer = AnswerOf(subscriber, after, epoch);
                    remaining = until - DateTime.UtcNow;
                    if (answer.Events.Count > 0 || answer.Reset || answer.Dropped > 0 || subscriber.Removed || subscriber.SaidBye || remaining <= TimeSpan.Zero || cancellationToken.IsCancellationRequested)
                    {
                        return answer;
                    }

                    signal = subscriber.Signal.Task;
                }

                try
                {
                    // 錠の中で出した正の残りを渡す（錠の外で計り直すと、負の小さな値が「いつまでも待つ」に読まれ得る）
                    await signal.WaitAsync(remaining, cancellationToken);
                }
                catch (TimeoutException)
                {
                }
                catch (OperationCanceledException)
                {
                }
            }
        }
        finally
        {
            lock (_lock)
            {
                subscriber.Waiting--;
                subscriber.LastPolledAt = _clock();
            }
        }
    }

    private PluginEventsAnswer AnswerOf(Subscriber subscriber, long after, string? epoch)
    {
        var reset = (epoch is not null && epoch != Epoch) || after > subscriber.LastSeq || after < 0;
        var from = reset ? 0 : after;
        var events = subscriber.Events.Where(item => item.Seq > from).ToList();

        // あふれで捨てていないいちばん古い通番より前を求められたら、その間は捨てた物（あふれ・起動の前に捨てた物）
        var dropped = Math.Max(0, subscriber.FirstKept - from - 1);

        // 列が空で捨てた物がある時は、捨てた所までを last にする（from のままだと、次も同じ after で聞いて dropped が立ち、待たずに返り続ける）
        var last = events.Count > 0 ? events[^1].Seq : Math.Max(from, subscriber.FirstKept - 1);
        return new PluginEventsAnswer(Epoch, last, reset, dropped, events);
    }

    /// <summary>最後に取りに来た時刻（メモリの正確な値。②で「応答していない」を決める）と、今待っているか。</summary>
    internal (DateTimeOffset? LastPolledAt, bool Waiting) PollStateOf(string clientId)
    {
        lock (_lock)
        {
            return _subscribers.TryGetValue(clientId, out var subscriber) ? (subscriber.LastPolledAt, subscriber.Waiting > 0) : (null, false);
        }
    }

    /// <summary>
    /// API が始まった：許しの控えを見て、取り消し・許しの変更を購読へ映す。<paramref name="snapshot"/> は API の写し
    /// （項目の条件と、押したときに詰める情報を、ほかの読み取りと同じ写しから作る。まだ読んでいなければ null を返す）
    /// </summary>
    internal void Attach(ApiClientBook book, Func<QuerySnapshot?>? snapshot = null)
    {
        lock (_lock)
        {
            if (_book is { } before)
            {
                before.Changed -= OnClientsChanged;
            }

            _book = book;
            _snapshot = snapshot;
            book.Changed += OnClientsChanged;
        }

        OnClientsChanged();
    }

    private volatile Func<QuerySnapshot?>? _snapshot;

    /// <summary>
    /// 応答していないとみなすまでの時間。ソフトは長く待つ問い合わせ（最長 <see cref="MaxWaitSeconds"/> 秒）を返ってきたらすぐ繰り返すので、
    /// 動いていれば待っている間はいつも「待っている」で、間は数秒も空かない。待ちの最長の2倍あれば、待たずに数秒おきに聞くソフトも、
    /// 返ってから次を聞くまでに少し手間取ったソフトも応答中に入る
    /// </summary>
    public static readonly TimeSpan RespondWindow = TimeSpan.FromSeconds(MaxWaitSeconds * 2);

    /// <summary>結果を受けられる時間。人が押してから、ソフトが重い処理（プレビューを開くなど）を終えて返すまでの見込みより十分長く。</summary>
    internal static readonly TimeSpan KeepSendsFor = TimeSpan.FromMinutes(10);

    /// <summary>結果を受けられる出来事の数（ソフトごと。新しい物から）。人が続けて押す回数の見込みより十分多く。</summary>
    internal const int KeepSends = 32;

    /// <summary>結果の文の上限（字）。帯は1行で、ソフトの名前と合わせても窓の幅に収まる程度。</summary>
    public const int MaxResultLength = 100;

    public const string Menu = "menu";

    /// <summary>ソフトが押した項目の結果を返した（帯の文を差し替える）。API の要求のスレッドから来るので、画面は画面のスレッドへ渡す。</summary>
    public event Action<PluginMenuResult>? MenuResult;

    /// <summary>
    /// ソフトが応答しているか（今待っている、または最後に取りに来てから <see cref="RespondWindow"/> 以内。終わると知らせた後は、次に取りに来るまで応答していない）。
    /// API が止まっていれば、取りに来られないので応答していない
    /// </summary>
    public bool IsResponding(string clientId)
    {
        if (_book is null)
        {
            return false;
        }

        lock (_lock)
        {
            if (!_subscribers.TryGetValue(clientId, out var subscriber) || subscriber.SaidBye)
            {
                return false;
            }

            return subscriber.Waiting > 0 || (subscriber.LastPolledAt is { } last && _clock() - last <= RespondWindow);
        }
    }

    /// <summary>
    /// ソフトが終わると知らせた（<c>POST /v1/plugin/bye</c>）：次に取りに来るまで応答していない扱いにする。
    /// 待っている問い合わせが残っていても応答中にしない（終わるソフトの問い合わせは、閉じる途中で切れるまで残り得る）。残っている待ちは空で返す
    /// </summary>
    internal void Bye(string clientId)
    {
        lock (_lock)
        {
            var subscriber = SubscriberOf(clientId);
            subscriber.SaidBye = true;

            // 残っている待ちを空で返す。終わるソフトが待ちの終わりを待ってから閉じる作りだと、最長30秒閉じられない
            Wake(subscriber);
        }

        MenusChanged?.Invoke();
    }

    /// <summary>起動を待つ時間。.NET・Python のソフトが起動してつなぐまで数秒の見込みで、長く待つ問い合わせの最長と同じ（ユーザ判断）。</summary>
    public static readonly TimeSpan LaunchWait = TimeSpan.FromSeconds(MaxWaitSeconds);

    /// <summary>
    /// そのソフトの列に残る出来事を、起動待ちの有無を見ずに捨てる。捨てた数を返す（App が起動する時は <see cref="DropQueuedForLaunch"/> を使う）。
    /// 応答していないソフトの列は前の操作で、起動し直したソフトが頭から受けると古い操作が走る（ユーザ判断）。
    /// 捨てた分は、ソフトが次に取りに来た時の <c>dropped</c> に数える（あふれと同じ）。結果を受けられる押しも忘れる
    /// </summary>
    public int DropQueued(string clientId) => DropQueued(clientId, onlyWhileHeld: false);

    /// <summary>
    /// 起動の直前（起動待ちを持ち、起動すると決まった後）に、そのソフトの列に残る出来事を捨てる。起動待ちをまだ列へ積んでいない時だけ捨てる
    /// 持つ前に捨てると、持てずに起動しなかった時も列を失う。
    /// 持った後・捨てる前にソフトが取りに来ると、起動待ちの押しが列に積まれているので、それごと捨てないよう同じ錠の中で確かめる
    /// </summary>
    public int DropQueuedForLaunch(string clientId) => DropQueued(clientId, onlyWhileHeld: true);

    private int DropQueued(string clientId, bool onlyWhileHeld)
    {
        lock (_lock)
        {
            if (!_subscribers.TryGetValue(clientId, out var subscriber))
            {
                return 0;
            }

            if (onlyWhileHeld && subscriber.Launch is null)
            {
                return 0;
            }

            var count = subscriber.Events.Count;
            subscriber.Events.Clear();
            subscriber.FirstKept = subscriber.LastSeq + 1;
            subscriber.Sends.Clear();
            return count;
        }
    }

    /// <summary>
    /// 起動待ちに押しを1つ持つ（App が起動する直前に呼ぶ。起動の後だと、すぐ取りに来たソフトに渡し損ねる）。押した時点の商品を詰め、
    /// 列の外に持ち、そのソフトが次に <c>GET /v1/plugin/events</c> で取りに来た時に列へ積む。<see cref="LaunchWait"/> を過ぎたら捨てる（後から来ても積まない）。
    /// 起動待ちの間の2つ目の押しは <see cref="PluginMenuBlock.LaunchWaiting"/> で断る（起動の後にまとめて走ると、人が思った数と違う）。
    /// 起動してよいか（<see cref="VerifyLaunch"/>）と起動そのものは App の仕事で、ここは確かめない。応答しているかも見ない（応答していれば App は <see cref="SendMenuAsync(string, string, PluginMenuSpot)"/> を呼ぶ）
    /// </summary>
    /// <param name="picks">押した時に人が答えた物（ask の id → 鍵・文字。<see cref="AskPlanFor"/> の聞かずに決まった物も含める）。ask の無い項目は null。</param>
    /// <param name="asked">聞いた時の宣言（<see cref="PluginAskPlanResult.Asked"/>）。</param>
    public async Task<PluginLaunchHoldResult> HoldForLaunchAsync(
        string clientId, string menuId, PluginMenuSpot spot, IReadOnlyDictionary<string, string>? picks = null, PluginMenuItemRef? asked = null)
    {
        var where = spot.Where;
        if (_book is not { } book || _snapshot?.Invoke() is not { } snapshot || book.ById(clientId) is not { } client)
        {
            return PluginLaunchHoldResult.Refused(string.Empty, new PluginMenuReason(PluginMenuBlock.NotResponding));
        }

        if (DeclaredItem(book, clientId, menuId, where) is not { } item || AskedOther(asked, item))
        {
            return PluginLaunchHoldResult.Refused(client.ShownName, new PluginMenuReason(PluginMenuBlock.Gone));
        }

        if (IsLaunchWaiting(clientId))
        {
            return PluginLaunchHoldResult.Refused(client.ShownName, new PluginMenuReason(PluginMenuBlock.LaunchWaiting));
        }

        var reason = PluginMenus.CheckItem(item, spot, snapshot);
        if (!reason.IsOk)
        {
            return PluginLaunchHoldResult.Refused(client.ShownName, reason);
        }

        var answers = await Task.Run(() => PluginMenuAsks.Answers(item.Ask, spot, snapshot, picks));
        if (item.Ask is not null && answers is null)
        {
            return PluginLaunchHoldResult.Refused(client.ShownName, new PluginMenuReason(PluginMenuBlock.AskChanged));
        }

        var pressed = await Task.Run(() => PluginMenus.Pressed(item, spot, snapshot, answers));
        AfterPressedForTest?.Invoke();
        var delivered = new TaskCompletionSource<long?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            // 詰める間に取り消された・止めた・宣言から外れた（錠の前の確かめと同じ物を見直す）。聞いた項目は、聞いた時と同じ宣言の時だけ
            if (_book is not { } now || !StillDeclared(now, clientId, menuId, where, item))
            {
                return PluginLaunchHoldResult.Refused(client.ShownName, new PluginMenuReason(PluginMenuBlock.Gone));
            }

            // 詰める間に別の押しが起動待ちを持った
            var subscriber = SubscriberOf(clientId);
            if (subscriber.Launch is { } held && !Expired(held))
            {
                return PluginLaunchHoldResult.Refused(client.ShownName, new PluginMenuReason(PluginMenuBlock.LaunchWaiting));
            }

            subscriber.Launch?.Delivered.TrySetResult(null);
            subscriber.Launch = new LaunchHold(pressed, _clock(), delivered);
        }

        Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{client.Name}」の項目を、起動を待って送る（{where}・{spot.Count}件）");
        return new PluginLaunchHoldResult(true, client.ShownName, PluginMenuReason.Ok, delivered.Task);
    }

    /// <summary>
    /// 押した項目が、今も押せるソフトの宣言に在るか（在ればその項目）。取り消した（行が無い）・止めた・宣言から外れた・その場所に出さないなら null。
    /// 押した時と、詰め終えて錠の中で積む前の両方で見る（詰める間に人が設定で外した・止めた物を積まない）
    /// </summary>
    private static PluginMenuItemRef? DeclaredItem(ApiClientBook book, string clientId, string menuId, string where)
    {
        if (book.ById(clientId) is not { } client || book.IsBlocked(client.Name, client.ExePath, client.Origin))
        {
            return null;
        }

        return PluginMenus.Leaves(book.MenuOf(clientId)).Select(leaf => leaf.Item)
            .FirstOrDefault(leaf => leaf.Id == menuId && leaf.Where.Contains(where, StringComparer.Ordinal));
    }

    /// <summary>
    /// 窓を開いている間に宣言が変わったか。聞く物の id と型が同じまま意味だけ変わると、答えの確かめ（<see cref="PluginMenuAsks.Answers"/>）は通ってしまい、
    /// 前の聞き方への答えが新しい聞き方の答えとして渡る
    /// </summary>
    private static bool AskedOther(PluginMenuItemRef? asked, PluginMenuItemRef now) => asked?.Ask is not null && !PluginMenus.Same([now], [asked]);

    /// <summary>
    /// 錠の中の見直し：まだ宣言に在るか。聞く物のある項目は、詰め始めた時と同じ宣言か（窓の間の変わりは <see cref="AskedOther"/> が先に見る）
    /// </summary>
    private static bool StillDeclared(ApiClientBook book, string clientId, string menuId, string where, PluginMenuItemRef pressed)
        => DeclaredItem(book, clientId, menuId, where) is { } now
            && (pressed.Ask is null && now.Ask is null || PluginMenus.Same([now], [pressed]));

    /// <summary>
    /// 押した時に聞く物（<c>ask</c>）の段取り。押せない（応答・条件・宣言）なら <see cref="PluginAskPlanResult.Reason"/> に理由。
    /// App は押せる時だけ窓を出し、答えを <see cref="SendMenuAsync(string, string, PluginMenuSpot, IReadOnlyDictionary{string, string}?)"/>・
    /// <see cref="HoldForLaunchAsync"/> へ渡す。窓を開いている間に変わった物は、送る時に確かめ直す
    /// </summary>
    public PluginAskPlanResult AskPlanFor(string clientId, string menuId, PluginMenuSpot spot)
    {
        if (_book is not { } book || _snapshot?.Invoke() is not { } snapshot || book.ById(clientId) is null)
        {
            return new PluginAskPlanResult(new PluginMenuReason(PluginMenuBlock.NotResponding), PluginAskPlan.None);
        }

        if (DeclaredItem(book, clientId, menuId, spot.Where) is not { } item)
        {
            return new PluginAskPlanResult(new PluginMenuReason(PluginMenuBlock.Gone), PluginAskPlan.None);
        }

        var reason = PluginMenus.CheckItem(item, spot, snapshot);
        return new PluginAskPlanResult(reason, reason.IsOk ? PluginMenuAsks.Plan(item.Ask, spot, snapshot) : PluginAskPlan.None, item);
    }

    /// <summary>押した物を詰め終えてから錠を取る前に呼ぶ（試験が、詰める間に取り消し・止め・宣言の変更を差し込むため）。</summary>
    internal Action? AfterPressedForTest { get; set; }

    /// <summary>このソフトが起動待ちの押しを持っているか（時間を過ぎた物は持っていない）。</summary>
    public bool IsLaunchWaiting(string clientId)
    {
        lock (_lock)
        {
            return _subscribers.TryGetValue(clientId, out var subscriber) && subscriber.Launch is { } held && !Expired(held);
        }
    }

    /// <summary>
    /// 起動待ちを捨てる（起動に失敗した・取りに来る前にプロセスが終わった・App が待ちを打ち切った）。まだ積んでいなかったら true
    /// （false なら、もう列に積んだか、持っていなかった）
    /// </summary>
    public bool CancelLaunch(string clientId)
    {
        lock (_lock)
        {
            if (!_subscribers.TryGetValue(clientId, out var subscriber) || subscriber.Launch is not { } held)
            {
                return false;
            }

            // 時間を過ぎた物も、まだ積んでいないので true（積んだ物は列へ移した時に Launch から外している）
            subscriber.Launch = null;
            held.Delivered.TrySetResult(null);
            return true;
        }
    }

    /// <summary>
    /// 押した時に、このソフトを起動してよいか（許した起動があり、exe が許した時と同じか）。exe を読むので画面のスレッドでは呼ばない。
    /// 行が無い（取り消された）・API が止まっていれば起動できない
    /// </summary>
    public PluginLaunchVerdict VerifyLaunch(string clientId, Func<string, PluginExeFingerprint?>? fingerprintOf = null)
        => _book?.ById(clientId) is { } row ? PluginLaunches.Verify(row, fingerprintOf ?? LaunchFingerprintOf) : new PluginLaunchVerdict(PluginLaunchCheck.Unavailable, null);

    /// <summary>確かめる時の指紋の取り方（試験が、確かめの間に待ちを差し込む口。無ければ exe を読む）。</summary>
    public Func<string, PluginExeFingerprint?>? LaunchFingerprintOf { get; set; }

    /// <summary>
    /// 起動の直前に、確かめた <paramref name="verified"/> が今の行と同じかを照らす（<see cref="PluginLaunches.Matches"/>）。
    /// 確かめている間に起動を外された・変わった時に false（App は起動せず <see cref="CancelLaunch"/> する）。exe は読まない
    /// </summary>
    public bool StillLaunchable(string clientId, PluginLaunchTarget verified)
        => PluginLaunches.Matches(_book?.ById(clientId), verified);

    /// <summary>
    /// App がソフトを起動できる状況か（管理者で動いていない・窓を出している。docs/spec/plugin-launch.md「起動しない時」）。
    /// App が画面を出す時に差し込む。無ければ起動しない（画面の無い起動・<c>--mcp</c>・試験の既定）
    /// </summary>
    public Func<bool>? CanLaunch { get; set; }

    /// <summary>
    /// 押したら起動してよいソフトか（安い判定：行の起動の控えを見るだけで exe は読まない。メニューを開くたびに呼ぶ）。
    /// 取り消した（行が無い）・止めた・App が起動できない状況なら false
    /// </summary>
    public bool LaunchAllowed(string clientId)
        => _book is { } book && book.ById(clientId) is { } row && !book.IsBlocked(row.Name, row.ExePath, row.Origin) && MayLaunch(row);

    private bool MayLaunch(ApiClientRecord row) => CanLaunch?.Invoke() == true && PluginLaunches.IsAllowed(row);

    /// <summary>
    /// Chmonos が起動したプロセスが終わった：終わると知らせた（bye）時と同じく、次に取りに来るまで応答していない扱いにする
    /// （最後に取りに来てから60秒は応答中とみなすので、知らせないと閉じた直後の押しが積まれて起動しない。決めてほしい事 14 の A）
    /// </summary>
    public void ProcessEnded(string clientId) => Bye(clientId);

    private bool Expired(LaunchHold held) => _clock() - held.At > LaunchWait;

    /// <summary>起動待ちを列へ積む（錠の中で呼ぶ）。時間を過ぎていたら積まずに捨てる（古い操作を後で走らせない）。</summary>
    private void DeliverLaunch(Subscriber subscriber)
    {
        if (subscriber.Launch is not { } held)
        {
            return;
        }

        subscriber.Launch = null;
        if (Expired(held))
        {
            held.Delivered.TrySetResult(null);
            return;
        }

        var seq = ++subscriber.LastSeq;
        var at = _clock();
        subscriber.Events.Enqueue(new PluginEvent(seq, Epoch, Menu, at, null, null, null, held.Pressed));
        Trim(subscriber);
        subscriber.Sends.AddFirst((seq, at));
        while (subscriber.Sends.Count > KeepSends)
        {
            subscriber.Sends.RemoveLast();
        }

        held.Delivered.TrySetResult(seq);
    }

    /// <summary>
    /// <paramref name="where"/> に出す項目を、ソフトごとに押せるかと理由を添えて並べる（許した順）。
    /// 止めた（拒否が続いた）ソフトと、項目の無いソフトは入れない。API が止まっている・写しをまだ読んでいなければ空（「プラグイン」を出さない）
    /// </summary>
    public IReadOnlyList<PluginMenuSoftware> MenusFor(string where, IReadOnlyList<string> itemIds) => MenusFor(PluginMenuSpot.Items(where, itemIds));

    /// <summary><paramref name="spot"/>（右クリックした物）に出す項目。商品の場所は上と同じ。</summary>
    public IReadOnlyList<PluginMenuSoftware> MenusFor(PluginMenuSpot spot)
    {
        if (_book is not { } book || _snapshot?.Invoke() is not { } snapshot)
        {
            return [];
        }

        var result = new List<PluginMenuSoftware>();
        foreach (var client in book.All)
        {
            var menu = book.MenuOf(client.Id);
            if (menu.Count == 0 || book.IsBlocked(client.Name, client.ExePath, client.Origin))
            {
                continue;
            }

            // 起動を許したソフトは、応答していなくても灰色にしない（押すと App が起動する。docs/spec/plugin-launch.md）
            var responding = IsResponding(client.Id);
            var launches = !responding && MayLaunch(client);
            var entries = EntriesOf(menu, spot, snapshot, responding || launches);
            if (entries.Count == 0)
            {
                continue;
            }

            var reason = responding || launches ? FirstReason(entries) : new PluginMenuReason(PluginMenuBlock.NotResponding);
            result.Add(new PluginMenuSoftware(client.Id, client.ShownName, reason, entries, launches));
        }

        return result;
    }

    private static List<PluginMenuEntry> EntriesOf(
        IReadOnlyList<PluginMenuItemRef> items, PluginMenuSpot spot, QuerySnapshot snapshot, bool responding)
    {
        var result = new List<PluginMenuEntry>();
        foreach (var item in items)
        {
            if (item.Children.Count > 0)
            {
                var children = EntriesOf(item.Children, spot, snapshot, responding);
                if (children.Count > 0)
                {
                    result.Add(new PluginMenuEntry(item.Id, item.Label, FirstReason(children), children));
                }

                continue;
            }

            if (!item.Where.Contains(spot.Where, StringComparer.Ordinal))
            {
                continue;
            }

            var reason = responding ? PluginMenus.CheckItem(item, spot, snapshot) : new PluginMenuReason(PluginMenuBlock.NotResponding);
            result.Add(new PluginMenuEntry(item.Id, item.Label, reason, []));
        }

        return result;
    }

    /// <summary>親の理由：子が1つでも押せれば押せる。全部押せなければ、最初の子の理由（右クリックの決まり：子が全部押せない親は押せなくして理由を言う）。</summary>
    private static PluginMenuReason FirstReason(IReadOnlyList<PluginMenuEntry> children)
        => children.Any(child => child.Reason.IsOk) ? PluginMenuReason.Ok : children[0].Reason;

    /// <summary>
    /// 項目が押された：押した時点の商品を needs のとおりに詰め、そのソフトの列に <c>menu</c> の出来事を積む（購読していなくても積む）。
    /// 押せるかは押した瞬間にも確かめ直す（開いた後に切れたソフトへ積むと、後で起動したときに古い操作が走る）
    /// </summary>
    public Task<PluginMenuSendResult> SendMenuAsync(string clientId, string menuId, string where, IReadOnlyList<string> itemIds)
        => SendMenuAsync(clientId, menuId, PluginMenuSpot.Items(where, itemIds));

    /// <summary>項目が押された（右クリックした物 <paramref name="spot"/> を、押した場所の needs のとおりに詰める）。</summary>
    /// <param name="picks">押した時に人が答えた物（<see cref="HoldForLaunchAsync"/> と同じ）。</param>
    /// <param name="asked">聞いた時の宣言（<see cref="PluginAskPlanResult.Asked"/>）。</param>
    public async Task<PluginMenuSendResult> SendMenuAsync(
        string clientId, string menuId, PluginMenuSpot spot, IReadOnlyDictionary<string, string>? picks = null, PluginMenuItemRef? asked = null)
    {
        var where = spot.Where;
        if (_book is not { } book || _snapshot?.Invoke() is not { } snapshot || book.ById(clientId) is not { } client)
        {
            return new PluginMenuSendResult(false, 0, string.Empty, new PluginMenuReason(PluginMenuBlock.NotResponding));
        }

        if (DeclaredItem(book, clientId, menuId, where) is not { } item || AskedOther(asked, item))
        {
            return new PluginMenuSendResult(false, 0, client.ShownName, new PluginMenuReason(PluginMenuBlock.Gone));
        }

        if (!IsResponding(clientId))
        {
            return new PluginMenuSendResult(false, 0, client.ShownName, new PluginMenuReason(PluginMenuBlock.NotResponding));
        }

        var reason = PluginMenus.CheckItem(item, spot, snapshot);
        if (!reason.IsOk)
        {
            return new PluginMenuSendResult(false, 0, client.ShownName, reason);
        }

        // 答えの無い・合わない押しは積まない（ソフトは ask を書いたなら答えが来ると当てにしている）
        var answers = await Task.Run(() => PluginMenuAsks.Answers(item.Ask, spot, snapshot, picks));
        if (item.Ask is not null && answers is null)
        {
            return new PluginMenuSendResult(false, 0, client.ShownName, new PluginMenuReason(PluginMenuBlock.AskChanged));
        }

        // 千件の詳細を作ると数十ms かかり得るので、画面のスレッドの外で詰める
        var pressed = await Task.Run(() => PluginMenus.Pressed(item, spot, snapshot, answers));
        var at = _clock();
        AfterPressedForTest?.Invoke();
        long seq;
        lock (_lock)
        {
            // 詰める間に取り消された・止めた・宣言から外れた（錠の前の確かめと同じ物を見直す）
            if (_book is not { } now || !StillDeclared(now, clientId, menuId, where, item))
            {
                return new PluginMenuSendResult(false, 0, client.ShownName, new PluginMenuReason(PluginMenuBlock.Gone));
            }

            var subscriber = SubscriberOf(clientId);
            seq = ++subscriber.LastSeq;
            subscriber.Events.Enqueue(new PluginEvent(seq, Epoch, Menu, at, null, null, null, pressed));
            Trim(subscriber);

            subscriber.Sends.AddFirst((seq, at));
            while (subscriber.Sends.Count > KeepSends)
            {
                subscriber.Sends.RemoveLast();
            }

            Wake(subscriber);
        }

        // ログには名前と数だけ（商品 ID・パスは書かない。中身をログに残さない決まり）
        Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{client.Name}」の項目を押した（{where}・{spot.Count}件）");
        return new PluginMenuSendResult(true, seq, client.ShownName, PluginMenuReason.Ok);
    }

    /// <summary>
    /// ソフトが押した項目の結果を返した。受けるのは、このソフトの列に積んだ <c>menu</c> の出来事で、時間内の物だけ
    /// （通番は起動ごとに1からなので、前の起動の通番が今の別の出来事に当たり得る。<paramref name="epoch"/> を書けば照らす）
    /// </summary>
    internal PluginResultAnswer AcceptResult(ApiClientRecord client, long seq, string? epoch, bool ok, string? message)
    {
        var text = (message ?? string.Empty).Trim();
        if (text.Length == 0 || text.Any(char.IsControl))
        {
            throw QueryException.Invalid("invalidMessage", "message に、帯に出す文を書いてください（改行などの制御文字は使えません）。");
        }

        // 長すぎる文は切る（断ると、ソフトが結果を伝え損ねる）
        if (text.Length > MaxResultLength)
        {
            text = text[..(MaxResultLength - 1)] + "…";
        }

        lock (_lock)
        {
            var now = _clock();
            var known = (epoch is null || epoch == Epoch)
                && _subscribers.TryGetValue(client.Id, out var subscriber)
                && subscriber.Sends.Any(send => send.Seq == seq && now - send.At <= KeepSendsFor);
            if (!known)
            {
                throw QueryException.NotFound(
                    "eventNotFound", "この通番の、項目が押された出来事はありません。時間が経ったか、Chmonos が起動し直しました。");
            }
        }

        MenuResult?.Invoke(new PluginMenuResult(client.Id, client.ShownName, seq, ok, text));
        return new PluginResultAnswer(seq, ok, text);
    }

    /// <summary>API が止まる：出来事を作らせない（購読と列は残し、始め直したら続ける）。</summary>
    internal void Detach(ApiClientBook book)
    {
        lock (_lock)
        {
            if (ReferenceEquals(_book, book))
            {
                book.Changed -= OnClientsChanged;
                _book = null;
                _snapshot = null;
            }
        }

        MenusChanged?.Invoke();
    }

    /// <summary>
    /// 許しの控えを読み直した：取り消した・求め直して ID が変わったソフトの列を捨て、許しを外した種類の購読を外す
    /// （外した後に流れ続けないように。人が設定でチェックを外したら、その場で止まる）
    /// </summary>
    private void OnClientsChanged()
    {
        lock (_lock)
        {
            if (_book is not { } book)
            {
                return;
            }

            var clients = book.All.ToDictionary(client => client.Id, StringComparer.Ordinal);
            foreach (var (clientId, subscriber) in _subscribers.ToList())
            {
                if (!clients.TryGetValue(clientId, out var client))
                {
                    _subscribers.Remove(clientId);
                    subscriber.Launch?.Delivered.TrySetResult(null);
                    subscriber.Launch = null;
                    subscriber.Removed = true;

                    // 待っている問い合わせは返す（次の問い合わせはトークンが通らない）
                    Wake(subscriber);
                    continue;
                }

                // 外れた種類は、今購読している種類からではなく、見張りの種類すべてから今の権限で決める：購読を止めて（kinds: []）から
                // 権限を外すと、購読中の種類には現れないまま、止める前に積んだ出来事が列に残って取れていた
                var removed = Kinds.Where(kind => !client.Scopes.Contains(ApiScopes.WatchOf(kind))).ToList();
                if (removed.Count == 0)
                {
                    continue;
                }

                subscriber.Kinds.ExceptWith(removed);

                // 外す前に積んで、まだ取りに来ていない分も渡さない（人が外したら、その場で止まる。返す時に絞るだけだと、
                // 許し直した時に古い出来事が戻る）。項目を押した出来事（menu）は見張りの種類に無いので残る
                var kept = subscriber.Events.Where(item => !removed.Contains(item.Kind, StringComparer.Ordinal)).ToList();
                if (kept.Count != subscriber.Events.Count)
                {
                    subscriber.Events.Clear();
                    foreach (var item in kept)
                    {
                        subscriber.Events.Enqueue(item);
                    }
                }
            }

            RecomputeWatched();
        }

        MenusChanged?.Invoke();
    }

    /// <summary>
    /// 出す項目が変わったかもしれない（許しの控えを読み直した・API が始まった・止まった）。画面は「プラグイン」を出すかを見直す。
    /// 裏のスレッドから来る
    /// </summary>
    public event Action? MenusChanged;
}

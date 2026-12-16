using System.Net;
using Chmonos.Core.Booth;
using Chmonos.Core.Models;
using Xunit;

namespace Chmonos.Core.Tests;

public class BoothClientTests
{
    /// <summary>用意した応答を順に返すだけのハンドラ。実際の通信はしない。</summary>
    private sealed class QueuedHandler : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses;

        public QueuedHandler(params HttpResponseMessage[] responses)
        {
            _responses = new Queue<HttpResponseMessage>(responses);
        }

        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult(_responses.Count > 0
                ? _responses.Dequeue()
                : new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            throw new HttpRequestException("接続できません");
        }
    }

    private static HttpResponseMessage Ok(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body) };

    /// <summary>429応答。<paramref name="retryAfter"/> が null ならヘッダを付けない。</summary>
    private static HttpResponseMessage TooManyRequests(TimeSpan? retryAfter = null)
    {
        var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        if (retryAfter is { } wait)
        {
            response.Headers.Add("Retry-After", ((int)wait.TotalSeconds).ToString());
        }

        return response;
    }

    private static BoothClient CreateClient(HttpMessageHandler handler) =>
        new(new HttpClient(handler),
            new AppSettings { FetchIntervalMs = 0 },
            delay: (_, _) => Task.CompletedTask);

    /// <summary>
    /// ブラウザを名乗らず、アプリ名で名乗る（#46）。
    /// ブラウザの顔をした自動の通信は、セキュリティソフトにスクレイパーと見られ得る。
    /// </summary>
    [Fact]
    public void IntroducesItselfByAppNameNotAsBrowser()
    {
        using var http = new HttpClient(new QueuedHandler());
        _ = new BoothClient(http, new AppSettings { FetchIntervalMs = 0 });

        var sent = http.DefaultRequestHeaders.UserAgent.ToString();

        // 版は Directory.Build.props の Version の上2つから作る。手書きに戻して古くなるのを防ぐ
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) dir = dir.Parent;
        var props = File.ReadAllText(Path.Combine(dir!.FullName, "Directory.Build.props"));
        var version = System.Text.RegularExpressions.Regex.Match(props, @"<Version>(\d+)\.(\d+)\.\d+</Version>");
        Assert.True(version.Success);
        Assert.StartsWith($"Chmonos/{version.Groups[1].Value}.{version.Groups[2].Value} ", sent);
        Assert.StartsWith("Chmonos/", sent);
        Assert.DoesNotContain("Mozilla", sent);
    }

    /// <summary>
    /// 自動減速を見るためのクライアント。間隔は0にできない（倍にしても0のままなので）。
    /// 実際には待たせず、<paramref name="waits"/> に指示された待ち時間だけ記録する。
    /// </summary>
    private static BoothClient CreateThrottleClient(
        HttpMessageHandler handler,
        List<TimeSpan> waits,
        AppSettings? settings = null)
        => new(new HttpClient(handler),
            settings ?? new AppSettings { FetchIntervalMs = 1000, FetchIntervalMaxMs = 8000 },
            delay: (duration, _) =>
            {
                waits.Add(duration);
                return Task.CompletedTask;
            });

    /// <summary>
    /// 再試行までの待ちを、ユーザに知らせた内容から読む。
    ///
    /// 待ちは残り時間を刻んで知らせるので、内部の待ち呼び出し1回ぶんを見ても長さが分からない。
    /// 「何秒待つと伝えたか」で確かめる方が、意図にも合っている。
    /// </summary>
    private static List<TimeSpan> RetryWaitsOf(BoothClient client)
    {
        var waits = new List<TimeSpan>();

        client.ActivityChanged += activity =>
        {
            if (activity.Kind == BoothActivityKind.Retrying && activity.Total is { } total && !waits.Contains(total))
            {
                waits.Add(total);
            }
        };

        return waits;
    }

    [Fact]
    public async Task ReturnsBodyOnSuccess()
    {
        var handler = new QueuedHandler(Ok("""{"id":123}"""));

        var result = await Bounded(CreateClient(handler).GetItemJsonAsync("123"));

        Assert.True(result.IsSuccess);
        Assert.Equal("""{"id":123}""", result.Value);
        Assert.Equal(1, handler.RequestCount);
    }

    /// <summary>404は非公開判定のカウント対象なので、再試行せずそのまま返す。</summary>
    [Fact]
    public async Task ReturnsNotFoundWithoutRetrying()
    {
        var handler = new QueuedHandler(new HttpResponseMessage(HttpStatusCode.NotFound));

        var result = await Bounded(CreateClient(handler).GetItemJsonAsync("123"));

        Assert.Equal(BoothFetchStatus.NotFound, result.Status);
        Assert.Equal(1, handler.RequestCount);
    }

    /// <summary>5xxは一時エラー。同一実行内で最大2回まで再試行する（合計3回）。</summary>
    [Fact]
    public async Task RetriesServerErrorsTwiceThenGivesUp()
    {
        var handler = new QueuedHandler(
            new HttpResponseMessage(HttpStatusCode.InternalServerError),
            new HttpResponseMessage(HttpStatusCode.BadGateway),
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        var result = await Bounded(CreateClient(handler).GetItemJsonAsync("123"));

        Assert.Equal(BoothFetchStatus.TemporaryFailure, result.Status);
        Assert.Equal(3, handler.RequestCount);
    }

    [Fact]
    public async Task RecoversWhenRetrySucceeds()
    {
        var handler = new QueuedHandler(
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            Ok("ok"));

        var result = await Bounded(CreateClient(handler).GetItemJsonAsync("123"));

        Assert.True(result.IsSuccess);
        Assert.Equal("ok", result.Value);
        Assert.Equal(2, handler.RequestCount);
    }

    /// <summary>接続失敗も一時エラーとして扱い、非公開判定には数えない。</summary>
    [Fact]
    public async Task TreatsConnectionFailureAsTemporary()
    {
        var handler = new ThrowingHandler();

        var result = await Bounded(CreateClient(handler).GetItemJsonAsync("123"));

        Assert.Equal(BoothFetchStatus.TemporaryFailure, result.Status);
        Assert.Equal(3, handler.RequestCount);
    }

    /// <summary>429は「出し過ぎ」の申告なので、以降のリクエスト間隔そのものを倍にする。</summary>
    [Fact]
    public async Task SlowsDownAfterRateLimit()
    {
        var waits = new List<TimeSpan>();
        var client = CreateThrottleClient(new QueuedHandler(TooManyRequests(), Ok("ok")), waits);

        var result = await Bounded(client.GetItemJsonAsync("123"));

        Assert.True(result.IsSuccess);
        Assert.Equal(3000, client.CurrentIntervalMs);
        Assert.True(client.IsThrottled);
    }

    /// <summary>減速は上限で頭打ちにする。際限なく広がると実質フリーズするため。</summary>
    [Fact]
    public async Task CapsSlowdownAtConfiguredMaximum()
    {
        var waits = new List<TimeSpan>();
        var settings = new AppSettings { FetchIntervalMs = 1000, FetchIntervalMaxMs = 3000 };
        var client = CreateThrottleClient(
            new QueuedHandler(TooManyRequests(), TooManyRequests(), TooManyRequests()),
            waits,
            settings);

        var result = await Bounded(client.GetItemJsonAsync("123"));

        Assert.Equal(BoothFetchStatus.TemporaryFailure, result.Status);
        Assert.True(result.IsRateLimited);
        Assert.Equal(3000, client.CurrentIntervalMs);
    }

    /// <summary>Retry-Afterがこちらの既定より長ければ、素直にそちらに従う。</summary>
    [Fact]
    public async Task HonorsRetryAfterWhenLongerThanDefaultDelay()
    {
        var waits = new List<TimeSpan>();
        var client = CreateThrottleClient(
            new QueuedHandler(TooManyRequests(TimeSpan.FromSeconds(30)), Ok("ok")),
            waits);
        var retries = RetryWaitsOf(client);

        var result = await Bounded(client.GetItemJsonAsync("123"));

        Assert.True(result.IsSuccess);

        // 指示の分はゲートの中で待つ（C15）。指示を受けてから数えるので、伝える残りは30秒をわずかに切る
        Assert.Contains(retries, wait => wait > TimeSpan.FromSeconds(29) && wait <= TimeSpan.FromSeconds(30));
    }

    /// <summary>Retry-Afterが短くても、こちらの再試行間隔より前倒しはしない。</summary>
    [Fact]
    public async Task KeepsOwnDelayWhenRetryAfterIsShorter()
    {
        var waits = new List<TimeSpan>();
        var client = CreateThrottleClient(
            new QueuedHandler(TooManyRequests(TimeSpan.FromSeconds(1)), Ok("ok")),
            waits);
        var retries = RetryWaitsOf(client);

        await Bounded(client.GetItemJsonAsync("123"));

        Assert.Contains(TimeSpan.FromSeconds(2), retries);
        Assert.DoesNotContain(TimeSpan.FromSeconds(1), retries);
    }

    /// <summary>
    /// 指示された待ち時間が長すぎるときは、粘らずに1回で諦める。
    /// 待ち続けても取り込み全体が止まるだけなので、次回の実行に回した方がよい。
    /// </summary>
    [Fact]
    public async Task GivesUpWithoutWaitingWhenRetryAfterIsTooLong()
    {
        var waits = new List<TimeSpan>();
        var handler = new QueuedHandler(TooManyRequests(TimeSpan.FromMinutes(30)), Ok("ok"));
        var client = CreateThrottleClient(handler, waits);

        var result = await Bounded(client.GetItemJsonAsync("123"));

        Assert.Equal(BoothFetchStatus.TemporaryFailure, result.Status);
        Assert.True(result.IsRateLimited);
        Assert.Equal(1, handler.RequestCount);
        Assert.DoesNotContain(TimeSpan.FromMinutes(30), waits);
    }

    /// <summary>
    /// 503もRetry-Afterを付けてくることがあるので従い、**以降の間隔も広げる**。
    /// 待てと言われた直後に元の間隔で叩き直さない（前は 503 では広げていなかった）。
    /// </summary>
    [Fact]
    public async Task HonorsRetryAfterOnServerErrorAndSlowsDown()
    {
        var waits = new List<TimeSpan>();
        var unavailable = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        unavailable.Headers.Add("Retry-After", "20");
        var client = CreateThrottleClient(new QueuedHandler(unavailable, Ok("ok")), waits);
        var retries = RetryWaitsOf(client);

        var result = await Bounded(client.GetItemJsonAsync("123"));

        Assert.True(result.IsSuccess);
        Assert.Contains(retries, wait => wait > TimeSpan.FromSeconds(19) && wait <= TimeSpan.FromSeconds(20));
        Assert.True(client.IsThrottled);
    }

    /// <summary>
    /// 設定画面で間隔を変えたら、起動し直さなくてもその場で効く。
    /// 以前は起動時の値を抱えていて、縮めても広げても次に開くまで変わらなかった。
    /// </summary>
    [Fact]
    public void 設定で間隔を変えるとその場で効く()
    {
        var settings = new AppSettings { FetchIntervalMs = 1500 };
        var client = new BoothClient(new HttpClient(new QueuedHandler()), () => settings);

        settings = settings with { FetchIntervalMs = 3000 };
        Assert.Equal(3000, client.CurrentIntervalMs);
        Assert.False(client.IsThrottled);

        // 縮めたときに元の値が「広げている最中」に見え続けない
        settings = settings with { FetchIntervalMs = 2000 };
        Assert.Equal(2000, client.CurrentIntervalMs);
        Assert.False(client.IsThrottled);
    }

    /// <summary>429で広げている最中に設定を縮めても、相手が求めた分は詰めない。</summary>
    [Fact]
    public async Task 広げている最中に設定を縮めても広げた分は保つ()
    {
        var settings = new AppSettings { FetchIntervalMs = 2000, FetchIntervalMaxMs = 8000 };
        var client = new BoothClient(
            new HttpClient(new QueuedHandler(TooManyRequests(), Ok("ok"))),
            () => settings,
            (_, _) => Task.CompletedTask);

        await Bounded(client.GetItemJsonAsync("123"));
        Assert.Equal(4000, client.CurrentIntervalMs);

        settings = settings with { FetchIntervalMs = 1500 };
        Assert.Equal(4000, client.CurrentIntervalMs);
        Assert.True(client.IsThrottled);
    }

    /// <summary>
    /// 設定が下限（1.5秒）より短くても、**下限より詰めて問い合わせない**。
    /// 守っていたのが設定の入口だけだったので、通信をする側にも床を置いた。
    /// </summary>
    [Fact]
    public void 設定が下限より短くても下限まで空ける()
    {
        var client = new BoothClient(
            new HttpClient(new QueuedHandler(Ok("ok"))),
            () => new AppSettings { FetchIntervalMs = 200 },
            (_, _) => Task.CompletedTask);

        // 定数と比べると、定数ごと縮めても通る。決め事の値（1.5秒）を数字で書く
        Assert.Equal(1500, client.CurrentIntervalMs);
        Assert.False(client.IsThrottled);
    }

    /// <summary>
    /// 下限の値そのもの（1.5秒）を、実際に空ける長さで確かめる（2026-11-28 の点検：下限を 1400 にしても、
    /// 429 の試験の 3000 でたまたま見つかるだけだった）。時計は待ちの分だけ進む物にして、待ちが間隔そのものになるようにする
    /// </summary>
    [Fact]
    public async Task 設定が下限より短くても次の1本は1500ミリ秒を空ける()
    {
        var waits = new List<TimeSpan>();
        var client = SteppedClient(new QueuedHandler(Ok("ok"), Ok("ok")), waits, intervalMs: 200);

        await Bounded(client.GetItemJsonAsync("1"));
        Assert.Empty(waits);
        await Bounded(client.GetItemJsonAsync("2"));

        Assert.Equal(TimeSpan.FromMilliseconds(1500), Sum(waits));
    }

    /// <summary>送った後に中断されると、中の通信は投げて抜ける。そのときも最後の問い合わせの時刻を残す。</summary>
    private sealed class CancelingHandler(CancellationTokenSource source) : HttpMessageHandler
    {
        private int _count;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (++_count > 1)
            {
                return Task.FromResult(Ok("ok"));
            }

            source.Cancel();
            throw new OperationCanceledException(source.Token);
        }
    }

    /// <summary>1本目は想定外の例外で落ち、2本目からは成功を返す。</summary>
    private sealed class FailsOnceUnexpectedlyHandler : HttpMessageHandler
    {
        private int _count;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => ++_count == 1
                ? throw new InvalidOperationException("想定外")
                : Task.FromResult(Ok("ok"));
    }

    private static TimeSpan Sum(IEnumerable<TimeSpan> waits)
        => waits.Aggregate(TimeSpan.Zero, (sum, wait) => sum + wait);

    /// <summary>
    /// 待ちを差し替え、時計も待ちの分だけ進む物にしたクライアント。本物の時計のままだと、1本目から次の間隔を数えるまでに
    /// GC などで過ぎた分だけ待ちが短くなり、待ちの長さを 1500 ちょうどと比べられない（前は 1400 と比べていて、少しの縮みを見逃した）。
    /// BoothClientRedirectAndBodyTests の StepClock と同じ形（2026-10-06）
    /// </summary>
    private static BoothClient SteppedClient(HttpMessageHandler handler, List<TimeSpan> waits, int intervalMs = 1500)
    {
        var clock = new StepClock();
        return new(new HttpClient(handler),
            SettingsSource.Fixed(new AppSettings { FetchIntervalMs = intervalMs }),
            (duration, _) =>
            {
                waits.Add(duration);
                clock.Advance(duration);
                return Task.CompletedTask;
            },
            machineGate: null,
            clock);
    }

    /// <summary>頼まれた待ちの分だけ進む時計。ほかの所では止まっている。</summary>
    private sealed class StepClock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        public void Advance(TimeSpan duration) => Interlocked.Add(ref _ticks, duration.Ticks);
    }

    /// <summary>
    /// 試験の実行ごと止めない。門を返し忘れる形に壊すと、2本目が門の前で待ち続け、試験の実行そのものが中止されて
    /// どこで止まったかも読めなかった（2026-11-28 の点検の M27）。期限で落として、どの試験かを出す。
    /// 15秒は、待ちを差し替えた1本が通常は数ミリ秒で終わる事に対して、並列で重いときも誤って落ちない長さ
    /// </summary>
    private static Task<T> Bounded<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(15));

    /// <summary>
    /// **送った後に中断されても、次の1本は 1.5 秒を空ける**（絶対に破らない決め事1）。
    /// 前は中断で抜けると最後の問い合わせの時刻が古いまま残り、次が間を空けずに出得た。
    /// </summary>
    [Fact]
    public async Task 送った後に中断されても次の1本は間隔を空ける()
    {
        var waits = new List<TimeSpan>();
        using var source = new CancellationTokenSource();
        var client = SteppedClient(new CancelingHandler(source), waits);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Bounded(client.GetItemJsonAsync("1", source.Token)));
        Assert.Empty(waits);

        var result = await Bounded(client.GetItemJsonAsync("2"));

        Assert.True(result.IsSuccess);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), Sum(waits));
    }

    /// <summary>想定外の例外で抜けても同じ。どの道で抜けても、送ったなら時刻を残す。</summary>
    [Fact]
    public async Task 送った後に想定外の例外で抜けても次の1本は間隔を空ける()
    {
        var waits = new List<TimeSpan>();
        var client = SteppedClient(new FailsOnceUnexpectedlyHandler(), waits);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Bounded(client.GetItemJsonAsync("1")));

        var result = await Bounded(client.GetItemJsonAsync("2"));

        Assert.True(result.IsSuccess);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), Sum(waits));
    }

    /// <summary>
    /// **BOOTH に待てと言われたら、他の商品も取りに行かずに待つ**（ユーザ判断 C15）。
    /// 指示が上限（60秒）より長いとその1本は諦めるが、次の問い合わせは上限の分だけ待ってから出る。
    /// 前は指示の待ちがゲートの外にあり、その間に他の問い合わせが進んでいた。
    /// </summary>
    [Fact]
    public async Task 待てと言われたら次の問い合わせもゲートの中で待つ()
    {
        var waits = new List<TimeSpan>();
        var client = CreateThrottleClient(
            new QueuedHandler(TooManyRequests(TimeSpan.FromMinutes(30)), Ok("ok")),
            waits);

        var first = await Bounded(client.GetItemJsonAsync("1"));
        Assert.True(first.IsRateLimited);
        Assert.Empty(waits);

        var second = await Bounded(client.GetItemJsonAsync("2"));

        Assert.True(second.IsSuccess);
        Assert.True(Sum(waits) > TimeSpan.FromSeconds(59), $"待った長さ：{Sum(waits)}");
    }

    /// <summary>待っている間も中断は効く（閉じるときに待ち続けない）。</summary>
    [Fact]
    public async Task 待てと言われて待っている間も中断は効く()
    {
        using var source = new CancellationTokenSource();
        var handler = new QueuedHandler(TooManyRequests(TimeSpan.FromMinutes(30)), Ok("ok"));
        var client = new BoothClient(
            new HttpClient(handler),
            new AppSettings { FetchIntervalMs = 1500 },
            (_, token) =>
            {
                source.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            });

        await Bounded(client.GetItemJsonAsync("1"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Bounded(client.GetItemJsonAsync("2", source.Token)));
        Assert.Equal(1, handler.RequestCount);
    }

    /// <summary>ふつうの5xxでは減速しない。BOOTH側の不調にこちらが付き合う理由はない。</summary>
    [Fact]
    public async Task DoesNotSlowDownOnOrdinaryServerErrors()
    {
        var waits = new List<TimeSpan>();
        var client = CreateThrottleClient(
            new QueuedHandler(new HttpResponseMessage(HttpStatusCode.InternalServerError), Ok("ok")),
            waits);

        await Bounded(client.GetItemJsonAsync("123"));

        Assert.False(client.IsThrottled);
    }

    [Theory]
    [InlineData("5813187", "https://booth.pm/ja/items/5813187.json")]
    public void BuildsItemJsonUrl(string itemId, string expected)
    {
        Assert.Equal(expected, BoothClient.ItemJsonUrl(itemId));
    }

    [Theory]
    [InlineData("5813187", "https://booth.pm/ja/items/5813187")]
    public void BuildsItemPageUrl(string itemId, string expected)
    {
        Assert.Equal(expected, BoothClient.ItemPageUrl(itemId));
    }

    /// <summary>ショップの一覧の URL は1つの入口で組み、サブドメインの形でない物からは組まない（別の所へ行く URL を作らない）。</summary>
    [Theory]
    [InlineData("sample-shop", null, "https://sample-shop.booth.pm/items")]
    [InlineData("Sample-Shop", 2, "https://sample-shop.booth.pm/items?page=2")]
    [InlineData("evil.com/x", null, null)]
    [InlineData("-shop", null, null)]
    [InlineData("sample-shop", 0, null)]
    [InlineData(null, null, null)]
    public void BuildsShopItemsUrl(string? subdomain, int? page, string? expected)
        => Assert.Equal(expected, BoothClient.ShopItemsUrl(subdomain, page));
}

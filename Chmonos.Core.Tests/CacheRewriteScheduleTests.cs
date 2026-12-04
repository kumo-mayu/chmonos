using System.Threading.Channels;
using Chmonos.Core.Storage;
using Xunit;

namespace Chmonos.Core.Tests;

/// <summary>
/// 控えを書き直す時（<see cref="CacheRewriteSchedule"/>）：書き込みが30秒止まったら書く・続いても最長5分で書く・書いた後の書き込みは次の待ちを始める。
/// 実時間で待たない。時計は試験が進め、待ちは試験が終わらせる（待ちを求めた・書いたを1つずつ受け取って進める）。
/// </summary>
public sealed class CacheRewriteScheduleTests
{
    private readonly DateTime _start = new(2026, 12, 4, 0, 0, 0, DateTimeKind.Utc);
    private readonly Channel<(TimeSpan? Wait, TaskCompletionSource? Done)> _events = Channel.CreateUnbounded<(TimeSpan?, TaskCompletionSource?)>();
    private DateTime _now;
    private int _writes;

    private CacheRewriteSchedule Schedule()
    {
        _now = _start;
        return new CacheRewriteSchedule(() =>
        {
            Interlocked.Increment(ref _writes);
            _events.Writer.TryWrite((null, null));
            return Task.CompletedTask;
        })
        {
            UtcNow = () => _now,
            Delay = wait =>
            {
                var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _events.Writer.TryWrite((wait, done));
                return done.Task;
            },
        };
    }

    /// <summary>次の出来事（待ちを求めた・書いた）。止まったまま来なければ落とす（10秒は固まりを見分けるための上限で、時を測ってはいない）。</summary>
    private async Task<(TimeSpan? Wait, TaskCompletionSource? Done)> NextAsync()
        => await _events.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

    [Fact]
    public async Task 書き込みが30秒止まってから書く()
    {
        var schedule = Schedule();
        schedule.Touch();
        var first = await NextAsync();
        Assert.Equal(TimeSpan.FromSeconds(30), first.Wait);

        // 10秒後にまた書いた：最初から30秒では書かず、そこから30秒待つ
        _now = _start.AddSeconds(10);
        schedule.Touch();
        _now = _start.AddSeconds(30);
        first.Done!.SetResult();
        var second = await NextAsync();
        Assert.Equal(TimeSpan.FromSeconds(10), second.Wait);
        Assert.Equal(0, _writes);

        _now = _start.AddSeconds(40);
        second.Done!.SetResult();
        Assert.Null((await NextAsync()).Wait);
        Assert.Equal(1, _writes);
    }

    [Fact]
    public async Task 書き込みが続いても_最初の書き込みから5分で書く()
    {
        var schedule = Schedule();
        schedule.Touch();
        var next = await NextAsync();

        // 20秒ごとに書き続ける（30秒止まる時が来ない）
        while (next.Wait is not null)
        {
            Assert.True(_now < _start.AddMinutes(5), "5分より前に書いた");
            _now = _now.AddSeconds(20);
            schedule.Touch();
            next.Done!.SetResult();
            next = await NextAsync();
        }

        Assert.Equal(1, _writes);
        Assert.Equal(_start.AddMinutes(5), _now);
    }

    [Fact]
    public async Task 書いた後の書き込みは_次の待ちを始める()
    {
        var schedule = Schedule();
        schedule.Touch();
        var first = await NextAsync();
        _now = _start.AddSeconds(30);
        first.Done!.SetResult();
        Assert.Null((await NextAsync()).Wait);

        _now = _start.AddSeconds(100);
        schedule.Touch();
        Assert.Equal(TimeSpan.FromSeconds(30), (await NextAsync()).Wait);
    }
}

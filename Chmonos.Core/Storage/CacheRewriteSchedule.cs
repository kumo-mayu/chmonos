namespace Chmonos.Core.Storage;

/// <summary>
/// 照らす形の控え（商品の <see cref="ItemLoadCache"/>・拡張の <see cref="ExtensionSearchCache"/>）を書き直す時を決める。
/// **書き込みが <see cref="Quiet"/> 止まったら書く。止まらずに続いても、最初の書き込みから <see cref="Longest"/> で書く。**
///
/// 前は「最初の書き込みから30秒」で、BOOTH の取得や取り込みのように書き込みが何時間も続くと、30秒ごとに控え全体を書いていた
/// （商品の控えは2万件で 44.5MB・1回約0.7秒。1時間で約5GB）。控えは照らして使うので、書けなかった分は次の起動で開き直すだけで、
/// 間を延ばす損は小さい（2026-12-04 の洗い出しの直しで、ユーザ「全て直して良い」の下でまとめ役が選んだ）。
/// 5分は、続く書き込みの中で落ちても、次の起動で開き直すのが最後の5分に書いた分だけで済む長さ（冷えて1件約3〜4.5ms）。
/// </summary>
internal sealed class CacheRewriteSchedule(Func<Task> rewrite)
{
    /// <summary>書き込みが止まってから書くまでの間（続けて書く数百件を1回にまとめる）。</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(30);

    /// <summary>書き込みが続いても、最初の書き込みからこれで書く（理由はクラスの注）。</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(5);

    private readonly object _sync = new();
    private bool _scheduled;
    private DateTime _first;
    private DateTime _last;

    /// <summary>試験だけが差し替える：待つ所（実時間で待たずに、試験が時を進める）。</summary>
    public Func<TimeSpan, Task> Delay { get; set; } = Task.Delay;

    /// <summary>試験だけが差し替える：今の時刻。</summary>
    public Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    /// <summary>書いた（控えが古くなった）。まだ待っていなければ待ち始める。</summary>
    public void Touch()
    {
        lock (_sync)
        {
            // 時刻はここで取る（裏のスレッドが動くのを待たずに、書き込みの時から数える）
            _last = UtcNow();
            if (_scheduled)
            {
                return;
            }

            _scheduled = true;
            _first = _last;
        }

        _ = Task.Run(RunAsync);
    }

    private async Task RunAsync()
    {
        while (true)
        {
            TimeSpan wait;
            lock (_sync)
            {
                var due = _last + Quiet < _first + Longest ? _last + Quiet : _first + Longest;
                wait = due - UtcNow();
                if (wait <= TimeSpan.Zero)
                {
                    // 書く前に下ろす：書いている間・書いた後の書き込みは、次の待ちを始める
                    _scheduled = false;
                    break;
                }
            }

            await Delay(wait);
        }

        await rewrite();
    }
}

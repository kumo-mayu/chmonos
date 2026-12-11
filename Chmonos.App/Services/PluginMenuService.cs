using Chmonos.Api;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Services;

/// <summary>
/// プラグインが足した項目（plan 44 の②・docs/spec/plugins-menu.md）を画面に出す係と、押した後の下の帯。
/// 何を出すか・押せるかは列（<see cref="PluginEventHub"/>）が決め、ここは文と帯を持つ。帯は主の窓が1本だけ出す
/// （押した所が右クリックで、知らせる行を持たないため。非表示の帯と同じ置き場）
/// </summary>
public sealed class PluginMenuService : ViewModelBase
{
    private readonly PluginEventHub _hub;
    private readonly Action<Action> _post;
    private readonly IPluginLauncher _launcher;
    private readonly TimeProvider _time;
    private readonly Func<PluginAskDialogViewModel, bool> _asker;

    /// <param name="hub">ソフトへの出来事の列。</param>
    /// <param name="post">画面のスレッドで動かす口（ソフトの結果は API の要求のスレッドから来る）。無ければその場で動かす（試験）。</param>
    /// <param name="launcher">外のソフトを起動する口。無ければ本物（試験は作り物を渡す）。</param>
    /// <param name="time">起動を待つ時間を測る時計。無ければ本物。</param>
    /// <param name="asker">押した時に聞く窓を出す口（OK なら true）。無ければ本物の窓（試験は作り物を渡し、窓を出さない）。</param>
    public PluginMenuService(
        PluginEventHub hub, Action<Action>? post = null, IPluginLauncher? launcher = null, TimeProvider? time = null, Func<PluginAskDialogViewModel, bool>? asker = null)
    {
        _asker = asker ?? Views.PluginAskDialog.Ask;
        _launcher = launcher ?? new ProcessPluginLauncher();
        _time = time ?? TimeProvider.System;
        _hub = hub;
        _post = post ?? (action => action());
        _hub.MenuResult += result => _post(() => ShowResult(result));
        _hub.MenusChanged += Refresh;

        // 作る前に API が始まっていれば、その知らせは過ぎている
        Refresh();
    }

    private bool _hasItemMenus;
    private bool _hasSelectionMenus;

    /// <summary>商品の右クリック・商品ページに出す項目があるか（無ければ「プラグイン」自体を出さない）。</summary>
    public bool HasItemMenus
    {
        get => _hasItemMenus;
        private set => SetField(ref _hasItemMenus, value);
    }

    /// <summary>複数選択の帯に出す項目があるか。</summary>
    public bool HasSelectionMenus
    {
        get => _hasSelectionMenus;
        private set => SetField(ref _hasSelectionMenus, value);
    }

    /// <summary>
    /// 出す項目があるかを見直す（許しの控えを読み直した・API が始まった・止まった）。どこから呼ばれてもよい。
    /// 押せるかは開くたびに決めるので、ここでは有無だけ（商品を渡さずに聞く）
    /// </summary>
    public void Refresh() => _post(() =>
    {
        HasItemMenus = _hub.MenusFor(PluginMenus.WhereItem, []).Count > 0;
        HasSelectionMenus = _hub.MenusFor(PluginMenus.WhereSelection, []).Count > 0;
    });

    /// <summary>開いた時点で、出す項目と押せるか。</summary>
    public IReadOnlyList<PluginMenuSoftware> Build(string where, IReadOnlyList<string> itemIds) => _hub.MenusFor(where, itemIds);

    /// <summary>開いた時点で、右クリックした物に出す項目と押せるか。</summary>
    public IReadOnlyList<PluginMenuSoftware> Build(PluginMenuSpot spot) => _hub.MenusFor(spot);

    /// <summary>押した：ソフトの列に積み、帯で「送りました」か、送れなかった理由を言う。</summary>
    public Task PressAsync(PluginMenuSoftware software, PluginMenuEntry entry, string where, IReadOnlyList<string> itemIds)
        => PressAsync(software, entry, PluginMenuSpot.Items(where, itemIds));

    /// <summary>
    /// 押した（右クリックした物 <paramref name="spot"/> で）。応答していなければ、起動を許したソフトは起動して、取りに来たら渡す
    /// （docs/spec/plugin-launch.md）。起動するのはここ（人の押し）だけで、出来事や API の口からは起動しない
    /// </summary>
    public async Task PressAsync(PluginMenuSoftware software, PluginMenuEntry entry, PluginMenuSpot spot)
    {
        var press = ++_pressCount;
        var clientId = software.ClientId;
        var launched = _launched.TryGetValue(clientId, out var process) ? process : null;

        // Chmonos が起動したプロセスが終わっていれば、最後に取りに来てから60秒の間でも応答していない（閉じた直後の押し）
        if (launched is { HasExited: true })
        {
            _launched.Remove(clientId);
            launched.Dispose();
            _hub.ProcessEnded(clientId);
            launched = null;
        }

        // 聞く物のある項目は、送る・起動する前に聞く（docs/spec/plugin-menu-ask.md）。窓は何分も開き得るので、窓の前に決めた事は当てにせず、
        // 閉じた後に今の流れをそのまま通す（起動待ちの30秒も窓を閉じてから数える）。キャンセルなら帯も列も起動待ちも触らない
        IReadOnlyDictionary<string, string>? picks = null;
        var asked = _hub.AskPlanFor(clientId, entry.Id, spot);
        if (asked.Reason.IsOk && asked.Plan.NeedsWindow)
        {
            // 聞いても送れない時は聞かずに理由を言う（答えた後に「応答していません」と言われると、答えが無駄になる）
            var responding = _hub.IsResponding(clientId);
            if (!responding && (!_hub.LaunchAllowed(clientId) || launched is not null))
            {
                ShowSent(press, clientId, software.Name, false, 0, new PluginMenuReason(PluginMenuBlock.NotResponding));
                return;
            }

            if (!responding && _hub.IsLaunchWaiting(clientId))
            {
                ShowSent(press, clientId, software.Name, false, 0, new PluginMenuReason(PluginMenuBlock.LaunchWaiting));
                return;
            }

            var model = new PluginAskDialogViewModel(software.Name, entry.Label, asked.Plan);
            if (!_asker(model))
            {
                return;
            }

            picks = model.Picks();
        }
        else if (asked.Reason.IsOk && asked.Plan.Picks.Count > 0)
        {
            picks = asked.Plan.Picks;
        }

        if (_hub.IsResponding(clientId) || !_hub.LaunchAllowed(clientId))
        {
            var sent = await _hub.SendMenuAsync(clientId, entry.Id, spot, picks);
            ShowSent(press, clientId, software.Name, sent.Sent, sent.Seq, sent.Reason);
            return;
        }

        if (_hub.IsLaunchWaiting(clientId))
        {
            ShowSent(press, clientId, software.Name, false, 0, new PluginMenuReason(PluginMenuBlock.LaunchWaiting));
            return;
        }

        // 二重起動：自分が起動したプロセスがまだ生きていて応答していない（起動の途中・固まった）。自分で起動していない物は探さない
        if (launched is not null)
        {
            ShowSent(press, clientId, software.Name, false, 0, new PluginMenuReason(PluginMenuBlock.NotResponding));
            return;
        }

        var verdict = await Task.Run(() => _hub.VerifyLaunch(clientId));
        if (press != _pressCount)
        {
            return;
        }

        if (verdict.Target is not { } target)
        {
            _current = null;
            _launching = null;
            switch (verdict.Check)
            {
                case PluginLaunchCheck.Missing:
                    SetNotice($"{software.Name}の実行ファイルが見つかりません。", failed: true);
                    break;
                case PluginLaunchCheck.Changed:
                    SetNotice($"{software.Name}の実行ファイルが許可した時と変わっています。一度自分で起動してください。", failed: true);
                    break;
                default:
                    SetNotice(ReasonText(new PluginMenuReason(PluginMenuBlock.NotResponding), software.Name), failed: true);
                    break;
            }

            return;
        }

        // 起動の前に持つ（後だと、すぐ取りに来たソフトに渡し損ねる）
        var hold = await _hub.HoldForLaunchAsync(clientId, entry.Id, spot, picks);
        if (!hold.Held)
        {
            ShowSent(press, clientId, software.Name, false, 0, hold.Reason);
            return;
        }

        // 確かめてから持つまでの間に、設定で起動を外された・manifest の送り直しで起動が変わった時は、前の exe と引数で起動しない
        if (!_hub.StillLaunchable(clientId, target))
        {
            _hub.CancelLaunch(clientId);
            _current = null;
            _launching = null;
            ShowSent(press, clientId, software.Name, false, 0, new PluginMenuReason(PluginMenuBlock.NotResponding));
            return;
        }

        // 列に残る出来事は前の操作で、起動し直したソフトに頭から渡すと古い操作が走る（決めてほしい事 15 の A）。
        // 捨てるのは起動すると決まった後（持てなかった・起動を外された時に列を失わない。review-2026-12-04 の残りの3か所の5）
        _hub.DropQueuedForLaunch(clientId);

        IPluginProcess started;
        try
        {
            started = _launcher.Start(target);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or System.IO.IOException or UnauthorizedAccessException)
        {
            // 例外の文と引数・パスはログに書かない（ユーザー名が入る）
            _hub.CancelLaunch(clientId);
            Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{software.Name}」を起動できなかった");
            ShowLaunchText(press, $"{software.Name}を起動できませんでした。", failed: true);
            return;
        }

        Core.Diagnostics.AppLog.Note("外から使う API", $"ソフト「{software.Name}」を起動した");
        _launched[clientId] = started;
        WatchExit(clientId, started);
        ShowLaunchText(press, $"{software.Name}を起動しています…", failed: false);
        _current = null;
        _launching = (clientId, hold.Delivered);
        LaunchWatch = WatchLaunchAsync(press, clientId, software.Name, hold.Delivered, started);
    }

    /// <summary>
    /// 起動待ちを見届ける：取りに来て積んだら「送りました」、取りに来る前に終わった・30秒（<see cref="PluginEventHub.LaunchWait"/>）を過ぎたら捨てて言う。
    /// hub は時計のタイマーを持たないので、待ちを打ち切るのはここ。積んだかは <c>Delivered</c> の値で決める（打ち切りと積むのが同時でも取り違えない）
    /// </summary>
    private async Task WatchLaunchAsync(int press, string clientId, string name, Task<long?> delivered, IPluginProcess process)
    {
        using var stop = new CancellationTokenSource();
        var timeout = Task.Delay(PluginEventHub.LaunchWait, _time, stop.Token);
        await Task.WhenAny(delivered, process.Exited, timeout);
        stop.Cancel();
        if (!delivered.IsCompleted)
        {
            _hub.CancelLaunch(clientId);
        }

        var seq = await delivered;
        _post(() =>
        {
            if (_launching is { } launching && launching.ClientId == clientId && launching.Delivered == delivered)
            {
                _launching = null;
            }

            if (press != _pressCount)
            {
                return;
            }

            if (seq is { } number)
            {
                // ソフトの結果が先に届いていれば、その文を残す
                if (_current is { } current && current.ClientId == clientId && current.Seq == number)
                {
                    return;
                }

                _current = (clientId, number);
                SetNotice($"{name}に送りました。", failed: false);
            }
            else if (process.HasExited || process.Exited.IsCompleted)
            {
                SetNotice($"{name}は起動しましたが、すぐに終わりました。", failed: true);
            }
            else
            {
                SetNotice($"{name}を起動しましたが、応答がありません。", failed: true);
            }
        });
    }

    /// <summary>起動したプロセスが終わったら、すぐ応答していない扱いにする（閉じた直後の押しで起動できるように）。</summary>
    private void WatchExit(string clientId, IPluginProcess process)
        => process.Exited.ContinueWith(
            _ => _post(() =>
            {
                if (_launched.TryGetValue(clientId, out var current) && current == process)
                {
                    _launched.Remove(clientId);
                    process.Dispose();
                    _hub.ProcessEnded(clientId);
                }
            }),
            TaskScheduler.Default);

    private void ShowSent(int press, string clientId, string name, bool sent, long seq, PluginMenuReason reason)
    {
        if (press != _pressCount)
        {
            return;
        }

        _launching = null;
        if (sent)
        {
            _current = (clientId, seq);
            SetNotice($"{name}に送りました。", failed: false);
        }
        else
        {
            _current = null;
            SetNotice(ReasonText(reason, name), failed: true);
        }
    }

    private void ShowLaunchText(int press, string text, bool failed)
    {
        if (press == _pressCount)
        {
            _current = null;
            _launching = null;
            SetNotice(text, failed);
        }
    }

    /// <summary>押した数（起動の待ちの続きが、その後の押しで出た帯を上書きしないように、押しごとに番号を振る）。</summary>
    private int _pressCount;

    /// <summary>Chmonos が起動したプロセス（ソフトごと。終わったら外し、外す時に Dispose する）。起動したソフトは閉じる時も止めない。</summary>
    private readonly Dictionary<string, IPluginProcess> _launched = new(StringComparer.Ordinal);

    /// <summary>起動を待っている押し（積まれた通番の結果が、App が帯を「送りました」にする前に届くことがある）。</summary>
    private (string ClientId, Task<long?> Delivered)? _launching;

    /// <summary>最後の起動の見届け（試験が終わりを待つ）。</summary>
    internal Task? LaunchWatch { get; private set; }

    /// <summary>帯が今出している送り（ソフトの結果は、これと同じ通番のときだけ文を差し替える）。</summary>
    private (string ClientId, long Seq)? _current;

    /// <summary>
    /// ソフトが結果を返した。帯が出しているのがその送りのときだけ差し替える（続けて押した後に、前の結果で今の知らせを上書きしない）。
    /// 文の前にソフトの名前を付ける：ソフトが書いた文を、Chmonos の言葉と取り違えないように
    /// </summary>
    internal void ShowResult(PluginMenuResult result)
    {
        if (_current is null && _launching is { } launching && launching.ClientId == result.ClientId
            && launching.Delivered.IsCompletedSuccessfully && launching.Delivered.Result == result.Seq)
        {
            _current = (result.ClientId, result.Seq);
            _launching = null;
        }

        if (_current is not { } current || current.ClientId != result.ClientId || current.Seq != result.Seq)
        {
            return;
        }

        SetNotice($"{result.Name}：{result.Message}", failed: !result.Ok);
    }

    private string _noticeText = string.Empty;
    private bool _noticeFailed;
    private RelayCommand? _dismissNoticeCommand;

    public bool HasNotice => _noticeText.Length > 0;

    public string NoticeText => _noticeText;

    /// <summary>送れなかった・ソフトがうまくいかなかったと返した（注意の色で出す）。</summary>
    public bool NoticeFailed => _noticeFailed;

    public RelayCommand DismissNoticeCommand => _dismissNoticeCommand ??= new RelayCommand(() => SetNotice(string.Empty, false));

    private void SetNotice(string text, bool failed)
    {
        _noticeText = text;
        _noticeFailed = failed;
        OnPropertyChanged(nameof(HasNotice));
        OnPropertyChanged(nameof(NoticeText));
        OnPropertyChanged(nameof(NoticeFailed));
    }

    /// <summary>
    /// 撮る道具（ViewShot）が、API を動かさずに「プラグイン」のボタンと帯を出す。API が始まると <see cref="Refresh"/> で本当の値に戻る
    /// </summary>
    internal void Preview(bool hasItemMenus, bool hasSelectionMenus, string? notice = null, bool failed = false)
    {
        HasItemMenus = hasItemMenus;
        HasSelectionMenus = hasSelectionMenus;
        SetNotice(notice ?? string.Empty, failed);
    }

    /// <summary>起動してよい状況か：管理者で動いていると、起動したソフトも管理者で動き、人が思うより強い権限で外の物が動く（決めてほしい事 12 の A）。窓が無ければ押す人がいない。</summary>
    internal static bool MayLaunch(bool elevated, bool windowShown) => !elevated && windowShown;

    /// <summary>Chmonos が管理者として動いているか。</summary>
    internal static bool IsElevated()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    /// <summary>応答していないが起動を許したソフトの項目の吹き出し。</summary>
    public static string LaunchTip(string name) => $"押すと{name}を起動します。";

    /// <summary>押せない理由の文（吹き出しと、押した後に送れなかったときの帯）。</summary>
    public static string ReasonText(PluginMenuReason reason, string name) => reason.Block switch
    {
        PluginMenuBlock.NotResponding => $"{name}が応答していません。",
        PluginMenuBlock.Gone => "この項目はもうありません。",
        PluginMenuBlock.TooMany => $"一度に送れるのは{PluginMenus.MaxTargets} 件までです。",
        PluginMenuBlock.NotLoaded => "読み込みの途中です。少し待ってからお試しください。",
        PluginMenuBlock.NoUnityPackage => "unitypackageがある商品で使えます。",
        PluginMenuBlock.HasUnityPackage => "unitypackageが無い商品で使えます。",
        PluginMenuBlock.NotOwned => "ファイルを持っている商品で使えます。",
        PluginMenuBlock.Owned => "ファイルを持っていない商品で使えます。",
        PluginMenuBlock.NoAvatar => "対応アバターがある商品で使えます。",
        PluginMenuBlock.HasAvatar => "対応アバターが無い商品で使えます。",
        PluginMenuBlock.OtherCategory => $"カテゴリが「{reason.Category}」の商品で使えます。",
        PluginMenuBlock.LaunchWaiting => $"{name}の起動を待っています。",
        PluginMenuBlock.OneItemOnly => "1件を選んだ時に使えます。",
        PluginMenuBlock.NoImage => "画像がある商品で使えます。",
        PluginMenuBlock.AskChanged => "選んだ項目が見つかりません。もう一度お試しください。",
        _ => string.Empty,
    };
}

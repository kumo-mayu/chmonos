using Chmonos.Core.Services;
using System.Windows;

namespace Chmonos.App.Services;

/// <summary>出すはずだった知らせ・確認の窓の中身（<see cref="Notice.Intercept"/> が受ける）。</summary>
internal sealed record NoticeRequest(
    string Text, string Caption, MessageBoxButton Button, MessageBoxImage Icon, MessageBoxResult DefaultResult)
{
    /// <summary>出すはずだったボタンの名前（左から。試験が操作の名前・「閉じる」を確かめる）。</summary>
    public IReadOnlyList<string> Labels { get; init; } = [];

    /// <summary>Esc と × で閉じられるか。</summary>
    public bool CanDismiss { get; init; }
}

/// <summary>
/// 画面から出す知らせ・確認の窓を通す1か所（<see cref="MessageBox"/> の代わり）。
///
/// **なぜ1か所に集めるか：**出した文言と押されたボタンを足跡に残すため（<see cref="UiTrace"/>・ユーザ指示）。
///
/// **出すのは自前の窓（<see cref="Views.NoticeWindow"/>）。**Windows の MessageBox は Windows が描くので、
/// 暗い表の間も白いまま残っていた（ユーザ指示）。引数と返り値は MessageBox のままにしてあり、
/// ボタンの並び・既定・Esc の答え・持ち主の決め方も MessageBox に合わせる（呼ぶ所はその動きを前に書かれている）。
/// ボタンの名前だけは違う：確かめは <c>labels</c> で操作の名前にし、OK だけの警告・エラーは「閉じる」にする（docs/spec/ui-dialogs.md「ボタン」）。
/// 手前に出したいときは <see cref="FrontNotice"/> を使う
/// </summary>
internal static class Notice
{
    public static MessageBoxResult Show(
        string text,
        string caption = "",
        MessageBoxButton button = MessageBoxButton.OK,
        MessageBoxImage icon = MessageBoxImage.None,
        MessageBoxResult defaultResult = MessageBoxResult.None,
        NoticeLabels? labels = null)
    {
        var answer = Present(owner: null, text, caption, button, icon, defaultResult, labels);
        Trace(caption, text, button, answer);
        return answer;
    }

    /// <summary>持ち主付き（<see cref="FrontNotice"/> から。主の窓の真ん中に出て、後ろに隠れない）。</summary>
    public static MessageBoxResult Show(
        Window owner,
        string text,
        string caption = "",
        MessageBoxButton button = MessageBoxButton.OK,
        MessageBoxImage icon = MessageBoxImage.None,
        MessageBoxResult defaultResult = MessageBoxResult.None,
        NoticeLabels? labels = null)
    {
        var answer = Present(owner, text, caption, button, icon, defaultResult, labels);
        Trace(caption, text, button, answer);
        return answer;
    }

    /// <summary>
    /// 窓を出す代わりに、出すはずだった文を受けて答えを返す口。**アプリでは null のまま**（窓を出す）。
    /// 試験（Chmonos.App.Tests）と、窓を出さずに画面を描く台（tools/ViewShot）が入れる：
    /// 窓を出すと答える人がいないので止まったままになり、隣で使っている画面の上にも出てしまう。
    /// 文言と、答えごとの続きの動きを、窓なしで確かめられる
    /// </summary>
    internal static Func<NoticeRequest, MessageBoxResult>? Intercept { get; set; }

    /// <summary>
    /// 取り返しのつかない確かめだけ、Question を Warning にする（ui-dialogs.md「知らせのアイコン」・点検 S5）。
    /// 戻せない確かめは文に「元に戻せません」を必ず書く決まり（ui-writing.md）なので、その文で見分ける。
    /// 呼ぶ所ごとに指定させると、文だけ直してアイコンが残る食い違いが起きる
    /// </summary>
    internal static MessageBoxImage IconFor(string text, MessageBoxImage icon)
        => icon == MessageBoxImage.Question && IrreversibleWords.Any(text.Contains) ? MessageBoxImage.Warning : icon;

    private static readonly string[] IrreversibleWords = ["戻せません", "戻りません"];

    private static MessageBoxResult Present(
        Window? owner, string text, string caption, MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult,
        NoticeLabels? labels)
    {
        icon = IconFor(text, icon);
        var layout = IsHandled(button) ? LayoutFor(button, icon, defaultResult, labels) : null;
        if (Intercept is { } intercept)
        {
            return intercept(new NoticeRequest(text, caption, button, icon, defaultResult)
            {
                Labels = layout?.Choices.Select(choice => choice.Label).ToList() ?? [],
                CanDismiss = layout?.CanDismiss ?? true,
            });
        }

        var app = Application.Current;
        if (app is null || app.Dispatcher.HasShutdownStarted || layout is null)
        {
            return ShowWindows(owner, text, caption, button, icon, defaultResult, labels);
        }

        // 窓は画面のスレッドでしか作れない（色の表もそのスレッドの物）。MessageBox はどのスレッドからでも出せたので、
        // 外から呼ばれたら画面のスレッドへ渡し、答えが出るまで呼んだスレッドを待たせる（前と同じく、答えを返すまで戻らない）
        if (!app.Dispatcher.CheckAccess())
        {
            return app.Dispatcher.Invoke(() => Present(owner, text, caption, button, icon, defaultResult, labels));
        }

        // 持ち主を渡されなければ、今手前にあるこのアプリの窓（MessageBox が持ち主を省かれたときと同じ決め方）。
        // 無ければ持ち主なしで、画面の中央に出す
        owner ??= ActiveWindow(app);

        // 主の窓がまだ無いとき（保存先の確かめ・既に起動しているとき）に窓を出すと、
        // WPF はその窓を主の窓にし、閉じたところで「最後の窓が閉じた」としてアプリを終える。
        // MessageBox は WPF の窓ではないのでどちらも起きなかった。出している間だけ止め、閉じたら戻す
        var shutdownMode = app.ShutdownMode;
        var mainWindow = app.MainWindow;
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            return Views.NoticeWindow.Ask(owner, text, caption, layout, icon);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.Windows.Markup.XamlParseException)
        {
            // 窓を出せない所（窓が閉じかけている・読み込みの失敗）でも、知らせだけは届ける
            Core.Diagnostics.AppLog.Error("知らせの窓", exception);
            return ShowWindows(owner is { IsLoaded: true } ? owner : null, text, caption, button, icon, defaultResult, labels);
        }
        finally
        {
            if (!ReferenceEquals(app.MainWindow, mainWindow) && app.MainWindow is Views.NoticeWindow)
            {
                app.MainWindow = mainWindow;
            }

            app.ShutdownMode = shutdownMode;
        }
    }

    /// <summary>OK だけの警告・エラーは、できなかった事を言う窓なので「閉じる」（Stop・Hand は Error と同じ値）。</summary>
    private static NoticeLayout LayoutFor(MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult, NoticeLabels? labels)
        => NoticeLayout.For(
            (NoticeButtonSet)button, (NoticeAnswer)defaultResult, labels,
            failure: icon is MessageBoxImage.Warning or MessageBoxImage.Error);

    private static bool IsHandled(MessageBoxButton button) => button is
        MessageBoxButton.OK or MessageBoxButton.OKCancel or MessageBoxButton.YesNo or MessageBoxButton.YesNoCancel;

    /// <summary>このアプリの、今手前にある窓。持ち主にできるのは出ている窓だけ。</summary>
    private static Window? ActiveWindow(Application app)
    {
        foreach (Window window in app.Windows)
        {
            if (window.IsActive && window.IsVisible)
            {
                return window;
            }
        }

        return null;
    }

    /// <summary>
    /// 自前の窓を出せないときの逃げ道（Windows の確認の窓）。Windows の窓はボタンの名前を変えられないので、
    /// 名前を付けた窓は、どのボタンが何をするかを本文の後ろに足す（本文とボタンが食い違ったまま押させない）
    /// </summary>
    private static MessageBoxResult ShowWindows(
        Window? owner, string text, string caption, MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult,
        NoticeLabels? labels)
    {
        if (labels is { } named && (named.Yes is not null || named.No is not null))
        {
            var yesName = button is MessageBoxButton.OK or MessageBoxButton.OKCancel ? "OK" : "はい";
            text += "\n";
            if (named.Yes is { } yes)
            {
                text += $"\n［{yesName}］{yes}";
            }

            if (named.No is { } no)
            {
                text += $"\n［いいえ］{no}";
            }
        }

        return owner is null
            ? MessageBox.Show(text, caption, button, icon, defaultResult)
            : MessageBox.Show(owner, text, caption, button, icon, defaultResult);
    }

    private static void Trace(string caption, string text, MessageBoxButton button, MessageBoxResult answer)
    {
        if (UiTrace.IsOn)
        {
            UiTrace.Write("知らせ", $"「{caption}」{text}｜{button} → {answer}");
        }
    }
}

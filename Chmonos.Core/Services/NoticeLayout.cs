using System.Text;

namespace Chmonos.Core.Services;

/// <summary>
/// 確認の窓のボタンの組。値は WPF の <c>MessageBoxButton</c> と同じ（App は値のまま写す）。
/// Core は WPF を参照しないので、同じ形を持つ。
/// </summary>
public enum NoticeButtonSet
{
    Ok = 0,
    OkCancel = 1,
    YesNoCancel = 3,
    YesNo = 4,
}

/// <summary>確認の窓の答え。値は WPF の <c>MessageBoxResult</c> と同じ。</summary>
public enum NoticeAnswer
{
    None = 0,
    Ok = 1,
    Cancel = 2,
    Yes = 6,
    No = 7,
}

/// <summary>確認の窓の1つのボタン。</summary>
public sealed record NoticeChoice(NoticeAnswer Answer, string Label);

/// <summary>
/// ボタンの名前（docs/spec/ui-dialogs.md「ボタン」：確かめの窓は操作の名前＋キャンセル）。
/// <paramref name="Yes"/> は OK・はいの位置、<paramref name="No"/> はいいえの位置のボタンの名前。答え（<see cref="NoticeAnswer"/>）は変えない。
/// <paramref name="EscapeIsNo"/>：はい・いいえだけの窓で、Esc と × を「いいえ」にする。「いいえ」が何もしない・やめる時だけ付ける
/// （「いいえ」が別の操作を選ぶ窓は、はい・いいえ・キャンセルの組にする）
/// </summary>
public sealed record NoticeLabels(string? Yes = null, string? No = null, bool EscapeIsNo = false);

/// <summary>
/// 確認の窓（<c>Services.Notice</c>）のボタンの並び・既定のボタン・Esc と × の答え。
///
/// **並び・既定・Esc の答えは Windows の MessageBox と同じに決める。**知らせの窓は自前の窓にした（暗い表で白いまま残っていた。ユーザ指示）が、
/// 呼ぶ所は約70か所あり、どれも MessageBox の動きを前に書かれている（「既定をキャンセルに倒して止める」など）。
/// 並びや Esc の答えを変えると、呼ぶ所の前提が黙って崩れる。
/// **ボタンの名前だけは MessageBox と違えてよい**（<see cref="NoticeLabels"/>。確かめは操作の名前、失敗は「閉じる」。ユーザ判断 2026-12-17）
/// </summary>
public sealed record NoticeLayout(IReadOnlyList<NoticeChoice> Choices, NoticeAnswer Default, NoticeAnswer? Dismiss)
{
    /// <summary>Esc と × で閉じられるか。</summary>
    public bool CanDismiss => Dismiss is not null;

    /// <summary>
    /// ボタンの組から並びを決める。既定のボタンは、頼まれた答えが組の中にあればそれ、無ければ左端（MessageBox と同じ）。
    /// </summary>
    /// <param name="failure">できなかった事を言う窓（OK だけの組の時、ボタンを「閉じる」にする）。</param>
    /// <exception cref="ArgumentOutOfRangeException">4つの組のほか（呼ぶ側は MessageBox に任せる）。</exception>
    public static NoticeLayout For(
        NoticeButtonSet set, NoticeAnswer requestedDefault = NoticeAnswer.None, NoticeLabels? labels = null, bool failure = false)
    {
        var ok = new NoticeChoice(NoticeAnswer.Ok, labels?.Yes ?? (failure ? "閉じる" : "OK"));
        var yes = new NoticeChoice(NoticeAnswer.Yes, labels?.Yes ?? "はい");
        var no = new NoticeChoice(NoticeAnswer.No, labels?.No ?? "いいえ");

        // 「はい・いいえ」だけの窓は、頼まれない限り Esc も × も効かない（MessageBox と同じ）。
        // 「いいえ」が別の操作を選ぶ窓がある（展開先のファイルの窓の「いいえ」は、指定のファイルのまま取り込む）ので、
        // 閉じる操作を黙って「いいえ」に読み替えると、やめたつもりで取り込みが進む
        (NoticeChoice[] choices, NoticeAnswer? dismiss) = set switch
        {
            NoticeButtonSet.Ok => (new[] { ok }, NoticeAnswer.Ok),
            NoticeButtonSet.OkCancel => (new[] { ok, Cancel }, NoticeAnswer.Cancel),
            NoticeButtonSet.YesNoCancel => (new[] { yes, no, Cancel }, NoticeAnswer.Cancel),
            NoticeButtonSet.YesNo => (new[] { yes, no }, labels?.EscapeIsNo == true ? NoticeAnswer.No : (NoticeAnswer?)null),
            _ => throw new ArgumentOutOfRangeException(nameof(set), set, "知らせの窓が扱わないボタンの組"),
        };

        var defaultAnswer = choices.Any(choice => choice.Answer == requestedDefault)
            ? requestedDefault
            : choices[0].Answer;
        return new NoticeLayout(choices, defaultAnswer, dismiss);
    }

    /// <summary>
    /// Ctrl+C で写す文。MessageBox が写していた形（題・本文・ボタンを線で区切る）に合わせる
    /// （本文を問い合わせや記録に貼る使い方が、自前の窓にしても同じにできるように）。
    /// </summary>
    public string CopyText(string caption, string text)
    {
        const string Rule = "---------------------------";
        var buttons = new StringBuilder();
        foreach (var choice in Choices)
        {
            buttons.Append(choice.Label).Append("   ");
        }

        return new StringBuilder()
            .Append(Rule).Append("\r\n")
            .Append(caption).Append("\r\n")
            .Append(Rule).Append("\r\n")
            .Append(text.ReplaceLineEndings("\r\n")).Append("\r\n")
            .Append(Rule).Append("\r\n")
            .Append(buttons).Append("\r\n")
            .Append(Rule).Append("\r\n")
            .ToString();
    }

    // やめる側は名前を変えない（docs/spec/ui-dialogs.md「やめる側の名前はキャンセル」）
    private static readonly NoticeChoice Cancel = new(NoticeAnswer.Cancel, "キャンセル");
}

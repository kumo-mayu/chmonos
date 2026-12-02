using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Chmonos.App.Controls;

/// <summary>
/// 長いパスを1行に出す（公開前の点検 2026-10-01）。収まらなければ**間**を「…」にし、頭（ドライブ）と末尾（最後の名前とその1つ上のフォルダ）を残す。
/// 省いたときは吹き出しで全文を出す。
///
/// 前は末尾を「…」で切っていたので、初回の窓で深い場所を選ぶと、選んだ結果いちばん見たい最後のフォルダ名
/// （中に作る「\Chmonos」）が見えず、吹き出しも無かった。パスは末尾がいちばん要る（どこを指しているか）ので、間を省く。
///
/// **横に伸びる置き方で使う**（Grid の * の列・DockPanel の最後・Stretch）。省いた後は文が短くなるので、
/// 中身に合わせて幅が決まる置き方だと、短くなった幅のまま広がらない。
/// </summary>
public sealed class PathLine : TextBlock
{
    internal const string CopyPathText = "パスをコピー";

    public static readonly DependencyProperty PathProperty = DependencyProperty.Register(
        nameof(Path), typeof(string), typeof(PathLine), new PropertyMetadata(string.Empty, (target, _) => ((PathLine)target).Fit()));

    /// <summary>
    /// 頭を「…」で切るか（既定は間を省く）。「どのフォルダの中か」を読ませたい行（結果の欄の新しい場所）は、頭のドライブより
    /// 奥のフォルダ名の方が要るので、奥のフォルダが残るように頭を切る（メモ76）。
    /// </summary>
    public static readonly DependencyProperty TrimHeadProperty = DependencyProperty.Register(
        nameof(TrimHead), typeof(bool), typeof(PathLine), new PropertyMetadata(false, (target, _) => ((PathLine)target).Fit()));

    public PathLine()
    {
        TextWrapping = TextWrapping.NoWrap;

        // 間を省くので字をなぞって写せない。全文を写す道を右クリックに置く（ユーザ判断 2026-11-01）
        var copy = new MenuItem { Header = CopyPathText };
        AutomationProperties.SetAutomationId(copy, "PathLineCopy");
        copy.Click += (_, _) => Services.ClipboardText.TrySet(Path);
        ContextMenu = new ContextMenu { Items = { copy } };
        SizeChanged += (_, args) =>
        {
            if (args.WidthChanged)
            {
                Fit();
            }
        };
    }

    /// <summary>出すパス（全文）。<see cref="TextBlock.Text"/> は直に書かない（省いた文で上書きされる）。</summary>
    public string Path
    {
        get => (string)GetValue(PathProperty);
        set => SetValue(PathProperty, value);
    }

    public bool TrimHead
    {
        get => (bool)GetValue(TrimHeadProperty);
        set => SetValue(TrimHeadProperty, value);
    }

    private void Fit()
    {
        var full = Path ?? string.Empty;

        // 並べる前（幅がまだ無い）は全文を置き、並べた後の幅で省き直す。
        // 幅は親がくれた枠で決める。文が枠より長いと、WPF は文の長さで置いてはみ出た分を隠すので、自分の幅は文の幅になる。
        // それを使うと1回に1字ずつしか縮まず、縮むたびに配置し直して、リストの1行で39回繰り返していた
        // （U5 の計測 2026-12-02：子フォルダ 500 個のフォルダを開くのに 0.28 秒余計にかかった）
        var slot = LayoutInformation.GetLayoutSlot(this).Width - Margin.Left - Margin.Right;
        var room = (slot > 0 ? Math.Min(ActualWidth, slot) : ActualWidth) - Padding.Left - Padding.Right;
        var shown = full;
        if (room > 0)
        {
            var fullWidth = Measure(full);
            if (fullWidth > room)
            {
                // 収まる長さを探す間は候補ごとに幅が要る。候補ごとに文を組んで測ると1行で十数回になり、リストを流すと
                // 新しく出る行ごとに約1.5ミリ秒かかって、流す間の固まりが倍近くに増えた（U5 の計測 2026-12-02）。
                // 字ごとの幅の足し算で見積もり、全文の本当の幅との比で補正する（字の組で詰める字体では足し算の方が大きく出る）。
                // 見積もりが残りの幅に近い候補だけ本当の幅で測る（見積もりだけで決めると、1つ上のフォルダが入るのに落とした。試験で見つけた）
                var scale = fullWidth / Estimate(full);
                var margin = 2 + room * 0.03;
                shown = Choose(full, candidate =>
                {
                    var estimate = Estimate(candidate) * scale;
                    return estimate < room - margin || (estimate <= room + margin && Measure(candidate) <= room);
                });
            }
        }

        Text = shown;
        ToolTip = shown == full ? null : FullPathTip(full);

        // 読み上げ・自動操作には、省いた文ではなく全文を渡す
        AutomationProperties.SetName(this, full);
    }

    /// <summary>
    /// 全文の吹き出しは、欄と同じ字体で出す（ユーザ判断 2026-10-01）。吹き出しの既定の字体は日本語の字体で、
    /// パスの区切りの「\」を「¥」の形で描くので、欄では「\」なのに吹き出しでは「¥」に見えていた。
    /// 吹き出しの型（Themes/Controls.xaml）は中の字に日本語の字体を書式で当てるので、吹き出しに字体を渡しても効かない
    /// （実機で確かめた）。中の字に字体を直に持たせる。色と大きさは型の書式のまま
    /// </summary>
    private TextBlock FullPathTip(string full)
    {
        if (ToolTip is TextBlock tip && tip.Text == full && Equals(tip.FontFamily, FontFamily))
        {
            return tip;
        }

        return new TextBlock { Text = full, FontFamily = FontFamily };
    }

    /// <summary>
    /// 文の幅（DIP）。字の並べ方の端数で、測った幅ちょうどだと最後の字が欠けることがあるので、1 DIP 分を余らせる
    /// </summary>
    private double Measure(string text) => Format(text).WidthIncludingTrailingWhitespace + 1;

    private FormattedText Format(string text) => new(
        text,
        CultureInfo.CurrentUICulture,
        FlowDirection,
        new Typeface(FontFamily, FontStyle, FontWeight, FontStretch),
        FontSize,
        Brushes.Black,
        VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private string Choose(string full, Func<string, bool> fits)
        => TrimHead ? PathEllipsis.FitHead(full, fits) : PathEllipsis.Fit(full, fits);

    /// <summary>
    /// 文の幅の見積もり（DIP。補正の前）。字ごとの幅を1度だけ測って控え、足す。控えは字体・大きさ・倍率ごとで、どの行でも使い回す
    /// （パスに出る字の種類は限られる）。サロゲートの組（絵文字など）は1字ずつ測れないので、文ごと測る
    /// </summary>
    private double Estimate(string text)
    {
        var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        var dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var width = 1.0;
        foreach (var c in text)
        {
            if (char.IsSurrogate(c))
            {
                return Measure(text);
            }

            width += s_charWidths.GetOrAdd(new CharKey(typeface, FontSize, dip, FlowDirection, c),
                key => Format(key.Char.ToString()).WidthIncludingTrailingWhitespace);
        }

        return width;
    }

    private readonly record struct CharKey(Typeface Typeface, double Size, double PixelsPerDip, FlowDirection Direction, char Char);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<CharKey, double> s_charWidths = new();
}

/// <summary>パスの間を省く決まり（幅の測り方は渡す。試験は字の数で測る）。</summary>
internal static class PathEllipsis
{
    public const string Mark = "…";

    /// <summary>
    /// 収まるならそのまま。収まらなければ間を「…」にし、頭（ドライブ）と、最後の名前とその1つ上のフォルダ
    /// （<c>C:\Users\…\作り物A\item3.zip</c>）を残す（ユーザ判断 2026-12-01。統計の同じ中身の2つの置き場は間のフォルダだけ違うので、
    /// 頭と最後の名前だけだと同じ見た目になった）。縮める順は
    /// ①頭を詰めて「上のフォルダ＋最後の名前」を残す（頭はドライブまでは残す）→
    /// ②頭を詰めて最後の名前だけ残す（<c>C:\Us…\item3.zip</c>）→③「…」＋最後の名前→④その名前の後ろだけ。
    /// ①を②より先にするのは、見分けに効くのは頭の途中の字（どれもほぼ共通）より上のフォルダ名だから。
    /// 区切りの無い名前は後ろを省く。
    /// </summary>
    public static string Fit(string path, Func<string, bool> fits)
    {
        if (path.Length == 0 || fits(path))
        {
            return path;
        }

        // 末尾の区切り（「D:\a\」）は名前ではないので、その前の区切りから見る
        var cut = path.TrimEnd('\\', '/').LastIndexOfAny(['\\', '/']);
        if (cut <= 0)
        {
            var kept = Longest(path.Length, count => fits(path[..count] + Mark));
            return path[..kept] + Mark;
        }

        var head = path[..cut];
        var tail = path[cut..];

        // ①：最後の名前の1つ上のフォルダも残す。頭が「ドライブ＋上のフォルダ」だけなら省ける所が無いので②へ
        var parentCut = head.LastIndexOfAny(['\\', '/']);
        var driveEnd = parentCut <= 0 ? -1 : head.IndexOfAny(['\\', '/'], 1);
        if (driveEnd > 0 && driveEnd < parentCut)
        {
            var lead = head[..parentCut];
            var withParent = head[parentCut..] + tail;
            var leadKept = Longest(lead.Length, count => fits(lead[..count] + Mark + withParent));
            if (leadKept >= driveEnd)
            {
                return lead[..leadKept] + Mark + withParent;
            }
        }
        var headKept = Longest(head.Length, count => fits(head[..count] + Mark + tail));
        if (headKept > 0 || fits(Mark + tail))
        {
            return head[..headKept] + Mark + tail;
        }

        var tailKept = Longest(tail.Length, count => fits(Mark + tail[^count..]));
        return Mark + tail[^tailKept..];
    }

    /// <summary>
    /// 収まるならそのまま。収まらなければ頭を「…」で切り、奥のフォルダが残るようにする（<c>…\AnotherVeryLongFolderName</c>）。
    /// 区切りで切るので、奥のフォルダ名を途中で割らない（入る分だけ後ろから足す）。いちばん奥の名前だけでも収まらなければ、
    /// その名前の後ろの字を残す（<c>…ryLongFolderName</c>）。
    /// </summary>
    public static string FitHead(string path, Func<string, bool> fits)
    {
        if (path.Length == 0 || fits(path))
        {
            return path;
        }

        var parts = path.TrimEnd('\\', '/').Split(['\\', '/']);
        var kept = string.Empty;
        for (var take = 1; take < parts.Length; take++)
        {
            var candidate = Mark + "\\" + string.Join('\\', parts[^take..]);
            if (!fits(candidate))
            {
                break;
            }

            kept = candidate;
        }

        if (kept.Length > 0)
        {
            return kept;
        }

        var last = parts[^1];
        var count = Longest(last.Length, n => fits(Mark + last[^n..]));
        return Mark + last[^count..];
    }

    /// <summary>0〜<paramref name="max"/> のうち、収まる最大の数（収まるかは数が減るほど収まりやすい）。1つも収まらなければ 0。</summary>
    private static int Longest(int max, Func<int, bool> fits)
    {
        var low = 0;
        var high = max;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (fits(middle))
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return low;
    }
}

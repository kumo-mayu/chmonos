using Chmonos.App.Controls;

namespace Chmonos.App.Tests;

/// <summary>
/// 長いパスの間を省く決まり（公開前の点検 2026-10-01：初回の窓で、深い場所を選ぶと最後のフォルダ名が切れて見えなかった）。
/// 幅は字の数で測る（画面では字の幅で測る。決まりは同じ）
/// </summary>
public class PathEllipsisTests
{
    private static string Fit(string path, int width) => PathEllipsis.Fit(path, text => text.Length <= width);

    [Fact]
    public void 収まればそのまま()
        => Assert.Equal(@"C:\Users\a\Chmonos", Fit(@"C:\Users\a\Chmonos", 40));

    [Fact]
    public void 収まらなければ_頭と最後の名前と1つ上のフォルダを残して間を省く()
    {
        var shown = Fit(@"D:\とても長いフォルダ\さらに長いフォルダ\素材\Chmonos", 20);

        Assert.Equal(@"D:\とても長い…\素材\Chmonos", shown);
        Assert.Equal(20, shown.Length);
    }

    /// <summary>統計の同じ中身の2つの置き場は間のフォルダだけ違う（2026-12-01）。1つ上のフォルダで見分けが付く</summary>
    [Fact]
    public void 間のフォルダだけ違う2つの置き場は_省いても見分けが付く()
    {
        var a = Fit(@"C:\Users\kumo\Downloads\作り物A\item3.zip", 30);
        var b = Fit(@"C:\Users\kumo\Documents\作り物B\item3.zip", 30);

        Assert.Equal(@"C:\Users\kumo\…\作り物A\item3.zip", a);
        Assert.NotEqual(a, b);
    }

    [Theory]
    [InlineData(26, @"C:\Users\k…\作り物A\item3.zip")]
    [InlineData(21, @"C:\Us…\作り物A\item3.zip")]
    [InlineData(18, @"C:…\作り物A\item3.zip")]
    // 頭がドライブまで残せなければ（17 以下）、1つ上のフォルダは諦めて最後の名前だけ（今までの形）
    [InlineData(17, @"C:\Use…\item3.zip")]
    [InlineData(11, @"…\item3.zip")]
    public void 幅が足りなければ_上のフォルダ_最後の名前だけ_の順に縮める(int width, string expected)
        => Assert.Equal(expected, Fit(@"C:\Users\kumo\Downloads\作り物A\item3.zip", width));

    [Fact]
    public void 上のフォルダを残しても省ける所が無ければ_最後の名前だけにする()
        => Assert.Equal(@"C:\ab…\item3.zip", Fit(@"C:\abcdefghijkl\item3.zip", 16));

    [Fact]
    public void 最後の区切りが末尾にあっても_その前の名前を残す()
        => Assert.EndsWith(@"…\Chmonos\", Fit(@"D:\とても長いフォルダ\さらに長いフォルダ\Chmonos\", 16));

    [Fact]
    public void 頭を1字も残せなければ_最後のフォルダ名だけを残す()
        => Assert.Equal(@"…\Chmonos", Fit(@"D:\とても長いフォルダ\Chmonos", 9));

    [Fact]
    public void 最後のフォルダ名も収まらなければ_その後ろを残す()
        => Assert.Equal("…onos", Fit(@"D:\とても長いフォルダ\Chmonos", 5));

    [Fact]
    public void 区切りの無い名前は後ろを省く()
        => Assert.Equal("とても長…", Fit("とても長い名前のファイル", 5));

    private static string FitHead(string path, int width) => PathEllipsis.FitHead(path, text => text.Length <= width);

    [Fact]
    public void 頭切り_収まればそのまま()
        => Assert.Equal(@"D:\a\b", FitHead(@"D:\a\b", 20));

    [Theory]
    [InlineData(40, @"…\Shop\Assets\AnotherVeryLongFolderName")]
    [InlineData(34, @"…\Assets\AnotherVeryLongFolderName")]
    [InlineData(33, @"…\AnotherVeryLongFolderName")]
    [InlineData(27, @"…\AnotherVeryLongFolderName")]
    public void 頭切り_奥のフォルダが残るよう_区切りの単位で頭を切る(int width, string expected)
        => Assert.Equal(expected, FitHead(@"D:\Work\Shop\Assets\AnotherVeryLongFolderName", width));

    [Fact]
    public void 頭切り_いちばん奥の名前も収まらなければ_その名前の後ろを残す()
        => Assert.Equal("…ryLongFolderName", FitHead(@"D:\Assets\AnotherVeryLongFolderName", 17));

    [Fact]
    public void 頭切り_末尾の区切りがあっても_その前の名前を残す()
        => Assert.Equal(@"…\Assets\Folder", FitHead(@"D:\Work\Assets\Folder\", 15));

    /// <summary>
    /// 省いたときの全文の吹き出しは、欄と同じ字体で出す（2026-10-01：吹き出しの既定の日本語の字体では「\」が「¥」に見えた）。
    /// </summary>
    [Fact]
    public Task 省いたときの吹き出しは_欄と同じ字体で全文を出す() => Support.UiThread.Run(() =>
    {
        const string full = @"C:\Users\作り物\AppData\Local\とても長いフォルダの名前\さらに長いフォルダの名前\Chmonos";
        var line = new PathLine { FontFamily = new System.Windows.Media.FontFamily("Consolas"), Path = full };

        line.Measure(new System.Windows.Size(120, 30));
        line.Arrange(new System.Windows.Rect(0, 0, 120, 30));
        line.UpdateLayout();

        Assert.Contains(PathEllipsis.Mark, line.Text);
        // 吹き出しの型は中の字に日本語の字体を書式で当てるので、吹き出しではなく中の字に字体を直に持たせる
        var tip = Assert.IsType<System.Windows.Controls.TextBlock>(line.ToolTip);
        Assert.Equal(full, tip.Text);
        Assert.Equal(line.FontFamily, tip.FontFamily);
        Assert.Equal(System.Windows.BaseValueSource.Local, System.Windows.DependencyPropertyHelper.GetValueSource(tip, System.Windows.Controls.TextBlock.FontFamilyProperty).BaseValueSource);
    });

    /// <summary>
    /// 全文が枠より長い時、1回で枠に合わせて省く（U5 の計測 2026-12-02：文の幅で置かれた自分の幅で省いていたので、
    /// 1字ずつ縮んで配置し直しを繰り返し、リストの1行で39回測り直していた）
    /// </summary>
    [Fact]
    public Task 枠より長いパスは_1回で枠に合わせて省き_配置し直しを繰り返さない() => Support.UiThread.Run(() =>
    {
        const string full = @"D:\U5計測\ダウンロードしたアセットの置き場\VRChat用のショップごとに分けたフォルダ\ショップ001 の配布物（最新版と旧版）";
        var line = new PathLine { FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 11, Path = full };
        var host = new System.Windows.Controls.Grid { Width = 240, Children = { line } };
        var resized = 0;
        line.SizeChanged += (_, _) => resized++;

        host.Measure(new System.Windows.Size(240, 30));
        host.Arrange(new System.Windows.Rect(0, 0, 240, 30));
        host.UpdateLayout();

        Assert.Contains(PathEllipsis.Mark, line.Text);
        Assert.True(line.ActualWidth <= 240, $"幅 {line.ActualWidth}");
        Assert.True(resized <= 2, $"大きさが {resized} 回変わった");
    });

    /// <summary>
    /// 画面では、候補の幅を字ごとの幅の足し算で見積もって選ぶ（U5 の計測 2026-12-02：候補ごとに文を組んで測ると、
    /// リストを流す間の固まりが倍近くに増えた）。見積もりで選んでも、1つずつ本当の幅で測って選んだ文と同じになる
    /// </summary>
    [Theory]
    [InlineData("Consolas", false)]
    [InlineData("Consolas", true)]
    [InlineData("Yu Gothic UI", false)]
    [InlineData("Yu Gothic UI", true)]
    public Task 字の幅の見積もりで選んでも_本当の幅で選んだ文と同じ(string font, bool trimHead) => Support.UiThread.Run(() =>
    {
        string[] paths =
        [
            @"D:\U5計測\ダウンロードしたアセットの置き場\VRChat用のショップごとに分けたフォルダ\ショップ001 の配布物（最新版と旧版）",
            @"C:\Users\kumo\AppData\Local\Chmonos\Very Long Folder Name With Spaces\item_v1.2.3 (fixed).zip",
            @"E:\素材\衣装\とても長い名前の衣装の配布物フォルダ\unitypackage",
        ];
        var family = new System.Windows.Media.FontFamily(font);

        foreach (var path in paths)
        {
            for (var width = 60; width <= 520; width += 23)
            {
                var line = new PathLine { FontFamily = family, FontSize = 11, TrimHead = trimHead, Path = path };
                line.Measure(new System.Windows.Size(width, 30));
                line.Arrange(new System.Windows.Rect(0, 0, width, 30));
                line.UpdateLayout();

                double room = width;
                bool Fits(string text) => new System.Windows.Media.FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture,
                    line.FlowDirection, new System.Windows.Media.Typeface(family, line.FontStyle, line.FontWeight, line.FontStretch), line.FontSize,
                    System.Windows.Media.Brushes.Black, System.Windows.Media.VisualTreeHelper.GetDpi(line).PixelsPerDip).WidthIncludingTrailingWhitespace + 1 <= room;
                var expected = trimHead ? PathEllipsis.FitHead(path, Fits) : PathEllipsis.Fit(path, Fits);

                Assert.True(expected == line.Text, $"{font} 幅 {width}: 期待「{expected}」 実際「{line.Text}」");
            }
        }
    });
}

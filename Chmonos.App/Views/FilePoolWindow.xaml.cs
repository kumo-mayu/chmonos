using System.Windows;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

/// <summary>
/// ファイルの割り振りのサブ画面（plan 30）。主の窓を塞がない別の窓（docs/spec/ui-subwindows.md）。
///
/// 持ち主は主の窓：主の窓を閉じる・畳むと一緒に閉じる・畳まれ、主の窓の後ろに隠れない。
/// 小窓（<see cref="Services.DialogFit"/>）と違って開いている間に表示の大きさ・色が変わるので、
/// 倍率は資源を指して後から変わっても当て直し、題の帯は色を変えたときにアプリの窓すべてへ当て直される（<see cref="AppTheme"/>）。
/// 位置と大きさはアプリを閉じるまで覚え、ファイル（ui-state.json）には書かない（形を変えない）。
/// </summary>
public partial class FilePoolWindow : Window, ISubWindowHandle
{
    private static Rect? s_lastBounds;

    /// <summary>
    /// 左右の比率（境目のドラッグ）。位置と同じくアプリを閉じるまで覚え、ファイルには書かない。
    /// 画素ではなく ＊ の比で持つ：窓の大きさを戻したときに、比率のまま広がる
    /// </summary>
    internal static (GridLength Left, GridLength Right)? LastColumns { get; set; }

    private static readonly GridLength DefaultLeft = new(2, GridUnitType.Star);
    private static readonly GridLength DefaultRight = new(3, GridUnitType.Star);

    internal FilePoolWindow(FilePoolViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        Owner = Application.Current?.MainWindow is { IsLoaded: true } main ? main : null;
        Root.SetResourceReference(LayoutTransformProperty, AppZoom.TransformResourceKey);
        Width *= Services.DisplayScale.Zoom;
        Height *= Services.DisplayScale.Zoom;
        AppTheme.Watch(this);

        if (s_lastBounds is { } bounds)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = bounds.Left;
            Top = bounds.Top;
            Width = bounds.Width;
            Height = bounds.Height;
        }

        if (LastColumns is { } columns)
        {
            LeftColumn.Width = columns.Left;
            RightColumn.Width = columns.Right;
        }

        Splitter.ResetCommand = new RelayCommand(() =>
        {
            LeftColumn.Width = DefaultLeft;
            RightColumn.Width = DefaultRight;
        });

        // 右の上の段（付いているファイル）は右の欄の高さの 35% まで。セット商品は何十も付いていることがあり、
        // 上限が無いと下の段（付けるファイル）が押し出されて見えなくなる。最小 90 は「外す」の行が2つ見える高さ
        RightPane.SizeChanged += (_, args) => HeldBox.MaxHeight = Math.Max(90, args.NewSize.Height * 0.35);

        // 位置は閉じる直前に採る（Closed の後は RestoreBounds が空になる。主の窓と同じ）
        Closing += (_, _) =>
        {
            s_lastBounds = RestoreBounds.IsEmpty ? null : RestoreBounds;
            LastColumns = (LeftColumn.Width, RightColumn.Width);
        };
        Closed += (_, _) => model.NoteWindowClosed();
    }

    /// <summary>作って出す。主の窓は止めない（Show。ShowDialog にしない）。</summary>
    internal static ISubWindowHandle Open(FilePoolViewModel model)
    {
        var window = new FilePoolWindow(model);
        window.Show();
        return window;
    }

    /// <summary>2回目に開こうとしたとき：畳んでいれば戻して、前に出す。</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}

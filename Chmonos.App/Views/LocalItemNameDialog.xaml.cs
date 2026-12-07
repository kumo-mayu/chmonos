using System.Windows;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

/// <summary>「BOOTHに無い商品」を作るときに名前・画像・ファイルとフォルダを聞く小窓。</summary>
public partial class LocalItemNameDialog : Window
{
    public LocalItemNameDialog(LocalItemNameDialogViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        Owner = Application.Current?.MainWindow;
        Services.DialogFit.Prepare(this);

        // 開いたらすぐ打てるように名前の欄に止める。Enter で決まる
        Loaded += (_, _) => NameBox.Focus();
    }

    // ドロップは窓のどこでも受ける（未確定の登録の欄が、枠の中のどこでも受けるのと揃える）。
    // 画像は画像の欄、ほかのファイルとフォルダはファイルの欄へ振り分ける（ViewModel の AddDroppedPaths。2026-12-07）
    private void OnPreviewDragOver(object sender, DragEventArgs e)
    {
        if (DroppedPaths(e) is not null)
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void OnPreviewDrop(object sender, DragEventArgs e)
    {
        if (DroppedPaths(e) is { } paths && DataContext is LocalItemNameDialogViewModel model)
        {
            e.Handled = true;
            model.AddDroppedPaths(paths);
        }
    }

    // 文字（名前の欄へ落とす文）は受けず、TextBox の既定のドロップに任せる
    private static string[]? DroppedPaths(DragEventArgs e)
        => e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths ? paths : null;

    private void OnCommit(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}

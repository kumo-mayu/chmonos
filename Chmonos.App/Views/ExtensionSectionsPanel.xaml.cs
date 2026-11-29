using System.Windows;
using System.Windows.Controls;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

/// <summary>「ほかのソフトの情報」の節。DataContext は <see cref="ExtensionSection"/> の並び（読むだけ）。</summary>
public partial class ExtensionSectionsPanel : UserControl
{
    public ExtensionSectionsPanel()
    {
        InitializeComponent();
    }

    /// <summary>URL の値はブラウザで開く（アプリの外へ出る）。http・https だけが入る（<see cref="ExtensionRows"/> で確かめた物）。</summary>
    private void OnOpenUrl(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ExtensionValueRow { Url: { } url } })
        {
            Services.Shell.OpenUrl(url);
        }
    }
}

/// <summary>
/// 小さな表を Grid に組む。列の数は宣言ごとに違うので、テンプレートでは書けない（DataGrid は見るだけの数行には重く、
/// 仮想化の無い外の ScrollViewer の中では行の作り直しも効かない。docs/dev/wpf.md「一覧と速さ」）
/// </summary>
public static class ExtensionTableGrid
{
    public static readonly DependencyProperty TableProperty = DependencyProperty.RegisterAttached(
        "Table", typeof(ExtensionTable), typeof(ExtensionTableGrid), new PropertyMetadata(null, OnTableChanged));

    public static ExtensionTable? GetTable(DependencyObject target) => (ExtensionTable?)target.GetValue(TableProperty);

    public static void SetTable(DependencyObject target, ExtensionTable? value) => target.SetValue(TableProperty, value);

    /// <summary>出す行の数（<see cref="ExtensionTable.RowsRevision"/>）。「ほか n 行」を押して行が増減した時に組み直す合図。</summary>
    public static readonly DependencyProperty RevisionProperty = DependencyProperty.RegisterAttached(
        "Revision", typeof(int), typeof(ExtensionTableGrid), new PropertyMetadata(0, OnTableChanged));

    public static int GetRevision(DependencyObject target) => (int)target.GetValue(RevisionProperty);

    public static void SetRevision(DependencyObject target, int value) => target.SetValue(RevisionProperty, value);

    private static void OnTableChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not Grid grid)
        {
            return;
        }

        grid.Children.Clear();
        grid.RowDefinitions.Clear();
        grid.ColumnDefinitions.Clear();
        if (GetTable(grid) is not { } table)
        {
            return;
        }

        // 最後の列だけ残りの幅を取り、長い文はそこで折り返す（全部を中身の幅にすると、狭い列では右が切れる）
        for (var column = 0; column < table.Headers.Count; column++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = column == table.Headers.Count - 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto,
            });
        }

        for (var row = 0; row <= table.Rows.Count; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var cells = row == 0 ? table.Headers : table.Rows[row - 1];
            for (var column = 0; column < cells.Count; column++)
            {
                var text = new TextBlock
                {
                    Text = cells[column],
                    FontSize = 12,
                    // 中身の幅の列が長い文で表を横に押し広げないように。160 は右の列（約 330）に2〜3列が入る幅の目安
                    MaxWidth = 160,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(8, 3, 12, 3),
                };
                if (row == 0)
                {
                    text.SetResourceReference(FrameworkElement.StyleProperty, "Caption");
                }

                var cell = new Border { Child = text };
                if (row > 0)
                {
                    cell.SetResourceReference(Border.BorderBrushProperty, "Divider");
                    cell.BorderThickness = new Thickness(0, 1, 0, 0);
                }

                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, column);
                grid.Children.Add(cell);
            }
        }
    }
}

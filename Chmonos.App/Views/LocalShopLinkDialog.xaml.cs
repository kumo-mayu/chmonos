using System.Windows;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

/// <summary>手元のショップを BOOTH のショップへ紐付けるとき、ショップの URL を聞く小窓。</summary>
public partial class LocalShopLinkDialog : Window
{
    public LocalShopLinkDialog(LocalShopLinkDialogViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        Owner = Application.Current?.MainWindow;
        Services.DialogFit.Prepare(this);

        // 開いたらすぐ貼れるように URL の欄に止める。Enter で決まる
        Loaded += (_, _) => UrlBox.Focus();
    }

    private void OnCommit(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}

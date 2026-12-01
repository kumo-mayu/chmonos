using System.Windows;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

/// <summary>改変のアバターを変える小窓。</summary>
public partial class ModificationAvatarDialog : Window
{
    public ModificationAvatarDialog(ModificationAvatarDialogViewModel model)
    {
        InitializeComponent();
        DataContext = model;

        // 持ち主の決め方は名前の窓と同じ（主の窓がまだ無い描く台 ViewShot では、自分を持ち主にして落ちるので除く）
        Owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive && window != this)
            ?? (Application.Current?.MainWindow is { } main && main != this ? main : null);
        Services.DialogFit.Prepare(this);

        // 開いたらすぐアバターの名前を打てるように
        Loaded += (_, _) => AvatarBox.Focus();
    }

    private void OnCommit(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}

using System.Windows;
using Chmonos.Api;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

/// <summary>外のソフトが頼んだ、元に戻せない変更の確認の窓（持ち主の決め方は <see cref="ApiClientApprovalDialog"/> と同じ）。</summary>
public partial class ApiConfirmDialog : Window
{
    private readonly ApiConfirmViewModel _model;

    public ApiConfirmDialog(ApiConfirmViewModel model, Window? owner)
    {
        InitializeComponent();
        DataContext = _model = model;

        // 主の窓が最小化されていると、持ち主にした窓も一緒に隠れる。そのときは持ち主にせず、タスクバーに出して気付けるようにする
        if (owner is { WindowState: not WindowState.Minimized } && owner != this)
        {
            Owner = owner;
        }
        else
        {
            ShowInTaskbar = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        Services.DialogFit.Prepare(this);

        // 頼んでいないのに出る窓なので、初めは［キャンセル］に置く（Enter の取り違えで消さない）
        Loaded += (_, _) => CancelButton.Focus();
    }

    private void OnRun(object sender, RoutedEventArgs e)
    {
        _model.Decision = new ApiConfirmDecision(true);
        DialogResult = true;
    }

    private void OnTrust(object sender, RoutedEventArgs e)
    {
        _model.Decision = new ApiConfirmDecision(true, Trust: true);
        DialogResult = true;
    }
}

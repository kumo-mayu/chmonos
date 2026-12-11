using System.Windows;
using System.Windows.Input;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

/// <summary>外のソフトのメニューの項目を押した時に聞く窓（<see cref="PluginAskDialogViewModel"/>）。</summary>
public partial class PluginAskDialog : Window
{
    private readonly PluginAskDialogViewModel _model;

    public PluginAskDialog(PluginAskDialogViewModel model)
    {
        InitializeComponent();
        _model = model;
        DataContext = model;

        // 主の窓が無い所（窓を出さずに描く台）では、最初に作った窓＝自分が主の窓になるので、持ち主にしない
        if (Application.Current?.MainWindow is { } main && main != this)
        {
            Owner = main;
        }

        // ボタンの帯は送りの外に置いて常に見せ、聞く物の並びだけを送る。高さは作業領域の 8 割まで（許しの窓と同じ：後ろの窓が見え、何の窓か分かる）
        Services.DialogFit.Prepare(this, scrollsItself: true, heightShare: 0.8);

        // 最初の聞く物から打ち始められるように（打つ欄が1つの窓は欄に置く決まりを、聞く物の並びに広げた）
        Loaded += (_, _) => FieldList.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    /// <summary>聞く。OK なら true（試験は <see cref="Services.PluginMenuService"/> に作り物の聞き手を渡し、窓を出さない）。</summary>
    public static bool Ask(PluginAskDialogViewModel model) => new PluginAskDialog(model).ShowDialog() == true;

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (_model.CanOk)
        {
            DialogResult = true;
        }
    }
}

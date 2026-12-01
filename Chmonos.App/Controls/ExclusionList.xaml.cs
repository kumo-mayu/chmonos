using System.Windows;
using System.Windows.Controls;

namespace Chmonos.App.Controls;

/// <summary>除外の一覧の共通部品（<see cref="ViewModels.ExclusionListViewModel"/> を DataContext に渡す）。</summary>
public partial class ExclusionList : UserControl
{
    /// <summary>一覧の高さの上限。設定の欄では決めた高さ（外の流す枠の中で仮想化を効かせるため）、窓では窓に合わせて伸ばす。</summary>
    public static readonly DependencyProperty ListMaxHeightProperty = DependencyProperty.Register(
        nameof(ListMaxHeight), typeof(double), typeof(ExclusionList), new PropertyMetadata(double.PositiveInfinity));

    /// <summary>読み上げの一覧の名前（「管理対象から除外したファイル」など）。</summary>
    public static readonly DependencyProperty ListNameProperty = DependencyProperty.Register(
        nameof(ListName), typeof(string), typeof(ExclusionList), new PropertyMetadata(string.Empty));

    public ExclusionList()
    {
        InitializeComponent();

        // 行を作るのは見えている間だけ（閉じたら行を捨て、選んだ物は覚えている作り）。VM の開閉の値だけに任せると、
        // 設定を探す間に結び付けを外して見た目だけで開けた三角では行が作られず、空の一覧が出た（2026-12-01）
        IsVisibleChanged += (_, e) =>
        {
            if (DataContext is ViewModels.ExclusionListViewModel list)
            {
                list.IsActive = (bool)e.NewValue;
            }
        };
    }

    public double ListMaxHeight
    {
        get => (double)GetValue(ListMaxHeightProperty);
        set => SetValue(ListMaxHeightProperty, value);
    }

    public string ListName
    {
        get => (string)GetValue(ListNameProperty);
        set => SetValue(ListNameProperty, value);
    }
}

using System.Windows.Controls;
using System.Windows.Input;
using Chmonos.App.Controls;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

public partial class AttributeManageView : UserControl
{
    private readonly RowReorder _reorder;

    public AttributeManageView()
    {
        InitializeComponent();

        ManageRowInput.Hook(this, () => Model?.AttachSizeWatch(), () => Model?.DetachSizeWatch(), row => Model?.OpenBooth(row.Card));

        _reorder = new RowReorder(this, () => Model?.Rows ?? Enumerable.Empty<ReorderableRow>());
        _reorder.Dropped += (moved, target, after) =>
        {
            if (Model is not null && moved is AttributeMasterRow from && target is AttributeMasterRow to)
            {
                Model.MoveAsync(from, to, after).Forget();
            }
        };

        // 戻る・進むで来たら、右の一覧を離れたときの位置へ（U4）。商品ページを右に重ねている間は一覧を Hidden にするので、そこから離れても読む
        _ = new ListAnchorKeeper(this, DetailList,
            context => context is AttributeManageViewModel attributes ? (attributes.ListPosition, attributes.Lines) : null,
            line => KeysOf(line).FirstOrDefault(), KeysOf, evenIfHidden: true);
    }

    /// <summary>右の一覧の行の鍵。商品は1つの属性の中に1回しか出ないので、商品 ID で足りる。</summary>
    private static IEnumerable<string> KeysOf(object line) => line switch
    {
        AttributeManageViewModel => ["head"],
        ManageItemLine items => items.Items.Select(item => "item:" + item.ItemId),
        ManageFoot => ["foot"],
        _ => [],
    };

    private AttributeManageViewModel? Model => DataContext as AttributeManageViewModel;

    /// <summary>
    /// 一覧の見える幅から、商品を並べられる幅までの差（XAML の枠：商品を囲む札の線 1×2・札の中の余白 20×2・
    /// 開いた印の線までの 11・線 1・線から中身までの 19）。前はこの幅の WrapPanel に並べていたので、同じ幅で段に切る
    /// </summary>
    private const double ItemsChrome = 1 * 2 + 20 * 2 + 11 + 1 + 19;

    /// <summary>右の一覧の幅が変わったら、段の数を決め直す（段を仮想化の単位にしているため）。</summary>
    private void OnDetailScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // 中の入力欄（メモ・探す欄）の ScrollViewer からも上がってくるので、一覧そのものの物だけを見る
        if (e.ViewportWidthChange != 0
            && e.OriginalSource is ScrollViewer { TemplatedParent: var owner }
            && ReferenceEquals(owner, sender))
        {
            Model?.SetItemsWidth(e.ViewportWidth - ItemsChrome);
        }
    }

    private void OnRowsPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => RunIfManual(() => _reorder.OnPreviewMouseLeftButtonDown(sender, e));

    private void OnRowsMouseMove(object sender, MouseEventArgs e) => RunIfManual(() => _reorder.OnMouseMove(sender, e));

    /// <summary>「手動順」のときだけ、行をつかんで動かせる（メモ10-⑤ 2026-10-02）。ほかの並べ方ではつかみも出さない。</summary>
    private void RunIfManual(Action grab)
    {
        if (Model?.SortsManually == true)
        {
            grab();
        }
    }

    private void OnRowsDragOver(object sender, System.Windows.DragEventArgs e) => _reorder.OnDragOver(sender, e);

    private void OnRowsDragLeave(object sender, System.Windows.DragEventArgs e) => _reorder.OnDragLeave(sender, e);

    private void OnRowsDrop(object sender, System.Windows.DragEventArgs e) => _reorder.OnDrop(sender, e);

    // 見出しの「…」（並び方と値の見せ方）。ほかの「…」「▾」と同じ開き方（MenuButton）
    private void OnItemsMenuClick(object sender, System.Windows.RoutedEventArgs e) => MenuButton.OpenBelow(sender, e);

    private void OnItemsMenuKeyDown(object sender, KeyEventArgs e) => MenuButton.OpenOnArrowDown(sender, e);

    private void OnItemsMenuOpened(object sender, System.Windows.RoutedEventArgs e) => MenuButton.FocusChecked(sender, e);
}

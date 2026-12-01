using System.Windows.Controls;
using System.Windows.Input;
using Chmonos.App.Controls;
using Chmonos.App.ViewModels;

namespace Chmonos.App.Views;

/// <summary>
/// タグの管理。並べ替えのドラッグだけを持ち、実処理は <see cref="RowReorder"/> に寄せている。
/// </summary>
public partial class TagManageView : UserControl
{
    private readonly RowReorder _reorder;

    public TagManageView()
    {
        InitializeComponent();

        ManageRowInput.Hook(this, () => Model?.AttachSizeWatch(), () => Model?.DetachSizeWatch(), row => Model?.OpenBooth(row.Card));

        _reorder = new RowReorder(this, Rows);
        _reorder.Dropped += (moved, target, after) =>
        {
            if (Model is null)
            {
                return;
            }

            if (moved is TagTopRow movedTop && target is TagTopRow targetTop)
            {
                Model.MoveTopAsync(movedTop, targetTop, after).Forget();
            }
            else if (moved is TagSubRow movedSub && target is TagSubRow targetSub)
            {
                Model.MoveSubAsync(movedSub, targetSub, after).Forget();
            }
        };

        // 戻る・進むで来たら、右の一覧を離れたときの位置へ（U4）。商品ページを右に重ねている間は一覧を Hidden にするので、そこから離れても読む
        _ = new ListAnchorKeeper(this, DetailList,
            context => context is TagManageViewModel tags ? (tags.ListPosition, tags.Lines) : null,
            line => KeysOf(line).FirstOrDefault(), KeysOf, evenIfHidden: true);
    }

    /// <summary>
    /// 右の一覧の行の鍵。同じ商品は幾つもの小分類に出るので、商品の段は「どの小分類の下か」も鍵に入れる
    /// （商品 ID だけだと、戻したときに上の別の小分類の同じ商品に着く）。小分類の名前は大分類の中でだけ重ならないので大分類も入れる
    /// </summary>
    private IEnumerable<string> KeysOf(object line) => line switch
    {
        TagManageViewModel => ["head"],
        TagSubRow sub => [SubKey(sub)],
        TagSubRunLine run => run.Subs.Select(SubKey),
        TagSubFootLine foot => ["foot:" + SubKey(foot.Sub)],
        ManageItemLine items when SubAbove(items) is { } sub => items.Items.Select(item => $"item:{SubKey(sub)}/{item.ItemId}"),
        ManageFoot => ["foot"],
        _ => [],
    };

    private static string SubKey(TagSubRow sub) => $"sub:{sub.Top}/{sub.Name}";

    /// <summary>
    /// 商品の段の上の小分類。段は小分類の見出しのすぐ後に並ぶ（TagManageViewModel.RebuildLines）。
    /// 一覧を遡るので段の数に比例するが、戻す間（人が触るまで）しか呼ばない
    /// </summary>
    private TagSubRow? SubAbove(ManageItemLine line)
    {
        if (Model?.Lines is not { } lines)
        {
            return null;
        }

        for (var i = lines.IndexOf(line); i >= 0; i--)
        {
            if (lines[i] is TagSubRow sub)
            {
                return sub;
            }
        }

        return null;
    }

    private TagManageViewModel? Model => DataContext as TagManageViewModel;

    /// <summary>
    /// 一覧の見える幅から、開いた小分類の中の商品を並べられる幅までの差（XAML の枠：小分類を囲む札の線 1×2・
    /// 小分類の行の余白 20×2・字下げ 23・開いた印の線 1・線から中身までの 16）。前はこの幅の WrapPanel に並べていた
    /// </summary>
    private const double ItemsChrome = 1 * 2 + 20 * 2 + 23 + 1 + 16;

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

    private IEnumerable<ReorderableRow> Rows()
        => Model is null ? [] : Model.Tops.Cast<ReorderableRow>().Concat(Model.Subs);

    private void OnRowsPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => RunIfManual(() => _reorder.OnPreviewMouseLeftButtonDown(sender, e));

    private void OnRowsMouseMove(object sender, MouseEventArgs e) => RunIfManual(() => _reorder.OnMouseMove(sender, e));

    /// <summary>「候補の並べ替え」のときだけ、行をつかんで動かせる（メモ10-⑤ 2026-10-02）。ほかの並べ方ではつかみも出さない。</summary>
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
}

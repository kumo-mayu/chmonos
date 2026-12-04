using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;

namespace Chmonos.App.Controls;

/// <summary>
/// 商品のカードの枠。見た目は Border のままで、読み上げ・自動操作から「押せる1件」として見えるようにする。
///
/// 素の Border は UI Automation に出ないので、キーボードで止まっても何に止まったのか読み上げられず、
/// 自動操作からもカードを掴めなかった（点検 2026-09-23）。「押す」は画面の側（<see cref="Invoked"/>）が
/// マウスで押したときと同じ処理にする
/// </summary>
public sealed class ItemCardBorder : Border
{
    /// <summary>読み上げ・自動操作から「押す」が来た。</summary>
    public event EventHandler? Invoked;

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>
    /// 中身（上の絵）を枠の内側の丸い角で切る。Border は中身を角に合わせて切らないので、四角い絵が上の丸い角の上に描かれ、
    /// 角が欠けて見えた（ユーザ 2026-12-04「上側の丸角が画像の要素で切れていそう」）。ClipToBounds は四角で切るだけなので足りない。
    /// 枠の太さはメニューの印で変わる（MenuOpenMark）ので、並べ直すたびに作り直す
    /// </summary>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var arranged = base.ArrangeOverride(finalSize);
        if (Child is { } child)
        {
            var inset = BorderThickness;
            var width = Math.Max(0, arranged.Width - inset.Left - inset.Right - Padding.Left - Padding.Right);
            var height = Math.Max(0, arranged.Height - inset.Top - inset.Bottom - Padding.Top - Padding.Bottom);
            // 内側の角の丸みは、外の丸みから枠の太さを引いた分（角は4つとも同じ丸みで使っている）
            var radius = Math.Max(0, CornerRadius.TopLeft - Math.Max(inset.Left, inset.Top));
            child.Clip = new RectangleGeometry(new Rect(0, 0, width, height), radius, radius);
        }

        return arranged;
    }

    private sealed class Peer(ItemCardBorder owner) : FrameworkElementAutomationPeer(owner), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

        protected override string GetClassNameCore() => nameof(ItemCardBorder);

        protected override bool IsControlElementCore() => true;

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);

        void IInvokeProvider.Invoke()
        {
            if (!IsEnabled())
            {
                throw new ElementNotEnabledException();
            }

            owner.Invoked?.Invoke(owner, EventArgs.Empty);
        }
    }
}

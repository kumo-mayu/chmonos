using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Chmonos.App.Controls;

/// <summary>
/// 押せないボタン・チェックボックスにも吹き出しを出す（ui-input.md「使えない時の出し方」）。
/// WPF の既定では押せない部品の吹き出しは出ず、押せない理由を書いても読めなかった。
/// 型ごとの見た目（BasedOn の無い型を含む）に1つずつ書くと漏れるので、ButtonBase の型の既定として1回だけ入れる
/// </summary>
public static class DisabledTips
{
    private static bool _registered;

    /// <summary>部品を作る前に1回呼ぶ。</summary>
    public static void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;
        ToolTipService.ShowOnDisabledProperty.OverrideMetadata(typeof(ButtonBase), new FrameworkPropertyMetadata(true));
    }
}

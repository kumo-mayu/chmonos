using System.Globalization;
using System.Windows.Data;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 「全体の幅 − 前の幅 − 後ろの幅」を返す（0 未満は 0）。未確定の上のバーで、名前の部分だけを「…」で切り、
/// 後ろの「の中身 n 件」を残すために、名前の最大幅へ結ぶ。名前が短いときは切れず、後ろが名前の直後に続く
/// （星の列で組むと、後ろが右端へ離れる）。値は（全体・前・後ろ）の ActualWidth。
/// </summary>
public sealed class RemainingWidthConverter : IMultiValueConverter
{
    public static readonly RemainingWidthConverter Instance = new();

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [double total, double before, double after]
            || double.IsNaN(total) || double.IsInfinity(total))
        {
            // 最初の配置の前は幅が決まらない。切らずに置く
            return double.PositiveInfinity;
        }

        return Math.Max(0, total - before - after);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

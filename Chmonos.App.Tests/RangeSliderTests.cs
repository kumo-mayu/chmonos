using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Xml.Linq;
using Chmonos.App.Controls;
using Chmonos.App.Services;
using Chmonos.App.Tests.Support;

namespace Chmonos.App.Tests;

/// <summary>
/// つまみ2つのスライダー（ユーザ判断 2026-12-11・Q3）。つまみはそれぞれ止まり、キーで動き、相手を越えない。
/// 読み上げはスライダーとして名前（下限・上限）と数の文を言う
/// </summary>
public class RangeSliderTests
{
    private static RangeSlider Make(double low = 20, double high = 60)
        => new() { LowerValue = low, UpperValue = high, SmallChange = 1, LargeChange = 10 };

    [Fact]
    public Task つまみは2つともTabで止まる() => UiThread.Run(() =>
    {
        var slider = Make();

        Assert.True(slider.Lower.Focusable && slider.Lower.IsTabStop);
        Assert.True(slider.Upper.Focusable && slider.Upper.IsTabStop);
    });

    [Theory]
    [InlineData(true, Key.Right, 21)]
    [InlineData(true, Key.Left, 19)]
    [InlineData(true, Key.Up, 21)]
    [InlineData(true, Key.Down, 19)]
    [InlineData(true, Key.PageUp, 30)]
    [InlineData(true, Key.PageDown, 10)]
    [InlineData(true, Key.Home, 0)]
    [InlineData(true, Key.End, 60)]
    [InlineData(false, Key.Right, 61)]
    [InlineData(false, Key.PageDown, 50)]
    [InlineData(false, Key.Home, 20)]
    [InlineData(false, Key.End, 100)]
    public Task キーで動き_HomeとEndはそのつまみの動ける端(bool lower, Key key, double expected) => UiThread.Run(() =>
    {
        var slider = Make();

        Assert.True(slider.HandleKey(lower, key));
        Assert.Equal(expected, lower ? slider.LowerValue : slider.UpperValue);
    });

    [Fact]
    public Task 相手のつまみを追い越さない_同じ値までは寄れる() => UiThread.Run(() =>
    {
        var slider = Make(low: 58, high: 60);
        slider.HandleKey(lower: true, Key.PageUp);
        Assert.Equal(60, slider.LowerValue);

        slider.HandleKey(lower: false, Key.PageDown);
        Assert.Equal(60, slider.UpperValue);

        slider.Move(lower: false, 10);
        Assert.Equal(60, slider.UpperValue);
    });

    /// <summary>スキ数（畳まない対数）の左端は、位置の小さな刻みが同じ数に丸まる。キーを続けて押せば数が進む事を、VM に結んだ形で確かめる</summary>
    [Fact]
    public Task スキ数に結んだ下のつまみは_右を押し続けると数が進む() => UiThread.Run(() =>
    {
        var module = new Chmonos.App.ViewModels.RangeModule(Chmonos.Core.Models.SearchModuleKind.WishList, (item, _) => [item.Booth.WishListsCount], string.Empty)
        {
            AllValuesOf = _ => [0, 5000],
        };
        module.RefreshBounds();

        var slider = Make(low: 0, high: 100);
        slider.SetBinding(RangeSlider.LowerValueProperty, new System.Windows.Data.Binding(nameof(module.LowPosition)) { Source = module, Mode = System.Windows.Data.BindingMode.TwoWay });
        slider.SetBinding(RangeSlider.UpperValueProperty, new System.Windows.Data.Binding(nameof(module.HighPosition)) { Source = module, Mode = System.Windows.Data.BindingMode.TwoWay });

        var seen = new List<string>();
        for (var i = 0; i < 10; i++)
        {
            slider.HandleKey(lower: true, Key.Right);
            seen.Add(module.MinText);
        }

        Assert.True(long.Parse(module.MinText) > 0, string.Join(",", seen));
        Assert.True(slider.LowerValue > 0);
        Assert.Equal(seen.Count, seen.Distinct().Count());
    });

    [Fact]
    public Task 値を動かさないキーは受けない() => UiThread.Run(() =>
    {
        Assert.False(Make().HandleKey(lower: true, Key.Tab));
        Assert.False(Make().HandleKey(lower: true, Key.Enter));
    });

    [Fact]
    public Task 読み上げは_スライダーとして名前と数の文を言い_位置で動かせる() => UiThread.Run(() =>
    {
        var slider = Make();
        slider.LowerName = "価格の下限";
        slider.UpperName = "価格の上限";
        slider.LowerAutomationId = "SearchModule.Price.MinSlider";
        slider.LowerValueText = "500円";

        var peer = UIElementAutomationPeer.CreatePeerForElement(slider.Lower);
        Assert.Equal(AutomationControlType.Slider, peer.GetAutomationControlType());
        Assert.Equal("価格の下限", peer.GetName());
        Assert.Equal("SearchModule.Price.MinSlider", peer.GetAutomationId());
        Assert.Equal("500円", ((IValueProvider)peer.GetPattern(PatternInterface.Value)!).Value);
        Assert.Equal("価格の上限", UIElementAutomationPeer.CreatePeerForElement(slider.Upper).GetName());

        ((IRangeValueProvider)peer.GetPattern(PatternInterface.RangeValue)!).SetValue(40);
        Assert.Equal(40, slider.LowerValue);
    });

    [Fact]
    public Task つまみに止まっている間の左右は_画像を送らず値へ渡す() => UiThread.Run(() =>
    {
        Assert.Equal(GalleryArrow.Yield, GalleryArrows.For(Make().Lower));
    });

    [Fact]
    public void 検索の価格と属性と最近とプラグインの数は_つまみ2つの1本で_片側を切るチェックと消すボタンは無い()
    {
        var view = XDocument.Load(Path.Combine(ViewsFolder(), "SearchView.xaml"));
        var sliders = view.Descendants().Where(e => e.Name.LocalName == "RangeSlider").ToList();

        Assert.Equal(4, sliders.Count);
        Assert.Contains(sliders, e => (string?)e.Attribute("LowerAutomationId") == "SearchAttributeMinSlider"
            && (string?)e.Attribute("UpperAutomationId") == "SearchAttributeMaxSlider"
            && (string?)e.Attribute("SmallChange") == "1");

        // 価格・スキ数の型の中（次の型まで）
        var text = File.ReadAllText(Path.Combine(ViewsFolder(), "SearchView.xaml"));
        var range = text.Split("{x:Type vm:RangeModule}")[1].Split("{x:Type vm:DateModule}")[0];
        Assert.DoesNotContain("MinEnabled", range);
        Assert.DoesNotContain("ClearMinCommand", range);
        Assert.Contains("controls:RangeSlider", range);

        // 数の欄の Min・Max を切るチェックと消すボタンは、プラグインの情報の数の欄にも無い（日付の欄は Dates の SinceEnabled を使う）
        Assert.DoesNotContain("MinEnabled", text);
        Assert.DoesNotContain("MaxEnabled", text);
        Assert.DoesNotContain("ClearMaxCommand", text);
    }

    private static string ViewsFolder([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here))!, "Chmonos.App", "Views");
}

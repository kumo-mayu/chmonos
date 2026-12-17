using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Chmonos.App.Controls;
using Chmonos.App.Tests.Support;

namespace Chmonos.App.Tests;

/// <summary>押せないボタン・チェックボックスにも吹き出しが出る（押せない理由を読める）。</summary>
public class DisabledTipsTests
{
    [Fact]
    public Task ボタンの類は_型の既定で押せない時も吹き出しを出す() => UiThread.Run(() =>
    {
        DisabledTips.Register();

        // 見た目の型を持たない部品でも出る（型ごとに書いていた時は、BasedOn の無い型で漏れた）
        Assert.True(ToolTipService.GetShowOnDisabled(new Button()));
        Assert.True(ToolTipService.GetShowOnDisabled(new CheckBox()));
        Assert.True(ToolTipService.GetShowOnDisabled(new ToggleButton()));
        Assert.True(ToolTipService.GetShowOnDisabled(new RadioButton()));
    });
}

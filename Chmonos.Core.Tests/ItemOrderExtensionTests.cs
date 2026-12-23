using System.Collections.Immutable;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Xunit;

namespace Chmonos.Core.Tests;

/// <summary>拡張データの欄での並べ替え。値の無い商品は向きによらず後ろ。</summary>
public sealed class ItemOrderExtensionTests
{
    private static readonly ItemRecord[] Items =
        [.. new[] { "d", "b", "a", "c" }.Select(id => new ItemRecord { Id = id, Booth = new BoothBlock { Name = id }, Local = new LocalBlock() })];

    // a・b・c に順に値を付け、d には付けない
    private static string Order(string type, bool descending, object a, object b, object c, params string[] options)
    {
        var field = new ExtensionSearchField(
            new ExtensionField { Key = "x", Type = type, Search = true, Options = [.. options.Select(value => new ExtensionChoice { Value = value, Label = value })] },
            1,
            true,
            ImmutableDictionary.CreateRange(StringComparer.Ordinal, new KeyValuePair<string, object>[] { new("a", a), new("b", b), new("c", c) }),
            null);
        return string.Concat(ItemOrder.ByExtension(Items, field, descending).Select(item => item.Id));
    }

    [Theory]
    [InlineData(false, "cabd")]
    [InlineData(true, "bacd")]
    public void 数は大きさの順(bool descending, string expected)
        => Assert.Equal(expected, Order(ExtensionFieldTypes.Number, descending, 9d, 10.5d, -1d));

    [Theory]
    [InlineData(false, "cabd")]
    [InlineData(true, "bacd")]
    public void 日付は古さの順(bool descending, string expected)
        => Assert.Equal(expected, Order(ExtensionFieldTypes.Date, descending, new DateOnly(2026, 2, 1), new DateOnly(2026, 11, 1), new DateOnly(2025, 12, 1)));

    [Theory]
    [InlineData(false, "bacd")]
    [InlineData(true, "acbd")]
    public void 真偽は_同じ値の中が名前順(bool descending, string expected)
        => Assert.Equal(expected, Order(ExtensionFieldTypes.Bool, descending, true, false, true));

    /// <summary>字の順（l・m・s）ではなく宣言の順（s・m・l）。</summary>
    [Theory]
    [InlineData(false, "cbad")]
    [InlineData(true, "abcd")]
    public void 選択肢は宣言の順(bool descending, string expected)
        => Assert.Equal(expected, Order(ExtensionFieldTypes.Choice, descending, "l", "m", "s", "s", "m", "l"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 宣言に無い選択肢と空の文字は後ろ(bool descending)
    {
        Assert.Equal("bacd", Order(ExtensionFieldTypes.Choice, descending, "消した選択肢", "s", "これも", "s"));
        Assert.Equal("bacd", Order(ExtensionFieldTypes.Text, descending, " ", "い", ""));
    }

    [Theory]
    [InlineData(false, "cabd")]
    [InlineData(true, "bacd")]
    public void 文字は読みの順(bool descending, string expected)
        => Assert.Equal(expected, Order(ExtensionFieldTypes.Text, descending, "い", "う", "ア"));

    [Fact]
    public void 欄を読み終えていなければ名前順()
        => Assert.Equal("abcd", string.Concat(ItemOrder.ByExtension(Items, null, true).Select(item => item.Id)));

    [Fact]
    public void URLと一覧と表では並べない()
        => Assert.Equal(
            [ExtensionFieldTypes.Text, ExtensionFieldTypes.Number, ExtensionFieldTypes.Bool, ExtensionFieldTypes.Date, ExtensionFieldTypes.Choice],
            ExtensionFieldTypes.All.Where(ItemOrder.IsSortable));
}

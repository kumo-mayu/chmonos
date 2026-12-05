using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.Core.Tests;

/// <summary>
/// 索引が人の直せる URL の欄の値を候補の材料として持つ事（<see cref="ExtensionSearchField.Urls"/>）。検索の印の <c>Values</c> は変えない。
/// 書いた時は URL が変わった時だけ動く（同じ商品のほかの欄を書いただけで「最近使った」にしない）
/// </summary>
public sealed class ExtensionUrlIndexTests
{
    private static ExtensionSearchIndex Index(params ExtensionField[] fields)
    {
        var index = new ExtensionSearchIndex();
        index.MarkStarted();
        index.ApplySchema("tool", new ExtensionSchemaFile { Label = "作り物", Software = "tool", Fields = [.. fields] });
        return index;
    }

    private static ExtensionValueFile Values(string url, string note)
        => new() { Values = new(StringComparer.Ordinal) { ["page"] = JsonSerializer.SerializeToElement(url), ["note"] = JsonSerializer.SerializeToElement(note) } };

    private static readonly ExtensionField Page = new() { Key = "page", Type = ExtensionFieldTypes.Url, Editable = true };
    private static readonly ExtensionField Note = new() { Key = "note", Type = ExtensionFieldTypes.Text, Editable = true };

    [Fact]
    public void 直せるURLの欄だけ値と書いた時を持ち_検索の値の形は変えない()
    {
        var index = Index(Page, Note, new ExtensionField { Key = "shown", Type = ExtensionFieldTypes.Url });

        index.ApplyValues("tool", "1", Values("https://example.com/a", "x"), ticks: 100);

        var page = index.Current.Field("tool", "page")!;
        Assert.Equal(new ExtensionUrlUse("https://example.com/a", 100), page.Urls!["1"]);
        Assert.Null(page.Values);
        Assert.Null(index.Current.Field("tool", "note")!.Urls);
        Assert.Null(index.Current.Field("tool", "shown"));
    }

    [Fact]
    public void 同じURLのままなら書いた時を動かさず_変われば動かし_消せば外す()
    {
        var index = Index(Page, Note);
        index.ApplyValues("tool", "1", Values("https://example.com/a", "x"), ticks: 100);

        index.ApplyValues("tool", "1", Values("https://example.com/a", "y"), ticks: 200);
        Assert.Equal(100, index.Current.Field("tool", "page")!.Urls!["1"].Ticks);

        index.ApplyValues("tool", "1", Values("https://example.com/b", "y"), ticks: 300);
        Assert.Equal(new ExtensionUrlUse("https://example.com/b", 300), index.Current.Field("tool", "page")!.Urls!["1"]);

        index.ApplyValues("tool", "1", null, ticks: 400);
        Assert.Empty(index.Current.Field("tool", "page")!.Urls!);
    }

    [Fact]
    public void 控えから入れる時はファイルの日時を使う()
    {
        var index = Index(Page);
        var generation = index.Current.Field("tool", "page")!.Generation;

        index.ApplyCached("tool", [("page", generation)],
            [("1", new Dictionary<string, JsonElement> { ["page"] = JsonSerializer.SerializeToElement(" https://example.com/c ") }, 42)]);

        Assert.Equal(new ExtensionUrlUse("https://example.com/c", 42), index.Current.Field("tool", "page")!.Urls!["1"]);
    }
}

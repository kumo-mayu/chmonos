using System.Collections.Immutable;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.Query.Tests;

/// <summary>
/// 一覧・検索の <c>include=extensions</c> の値を、メモリの姿から組む所（docs/spec/local-api-extensions-search.md「メモリに持つ欄」）。
/// HTTP の試験は読み込みを待ってから立てるので、読み終えていない欄と、数の字の形はここで確かめる。名前空間・欄・値は作り物
/// </summary>
public sealed class ItemExtensionMemoryTests
{
    private const string ItemId = "9600061";

    private static ExtensionSearchField Field(string key, string type, bool loaded, object? value) => new(
        new ExtensionField { Key = key, Label = key, Type = type, Search = true },
        1,
        loaded,
        value is null ? ImmutableDictionary<string, object>.Empty : ImmutableDictionary<string, object>.Empty.Add(ItemId, value),
        null);

    private static ExtensionSearchView View(params (string Ns, ExtensionSearchField Field)[] fields) => new()
    {
        IsReady = true,
        Namespaces = fields.GroupBy(entry => entry.Ns).ToImmutableDictionary(
            group => group.Key,
            group => group.ToImmutableDictionary(entry => entry.Field.Field.Key, entry => entry.Field, StringComparer.Ordinal),
            StringComparer.Ordinal),
    };

    [Fact]
    public void 読み終えていない欄は入れず_その欄しか無い名前空間は省く()
    {
        var view = View(
            ("outfit-checker", Field("poly", ExtensionFieldTypes.Number, loaded: true, 12.0)),
            ("outfit-checker", Field("fits", ExtensionFieldTypes.Bool, loaded: false, true)),
            ("other-tool", Field("grade", ExtensionFieldTypes.Choice, loaded: false, "a")));

        var answer = ItemExtensionMemory.Read(view, ItemId);

        Assert.Equal(["outfit-checker"], answer.Keys.ToArray());
        Assert.Equal(["poly"], answer["outfit-checker"].Keys.ToArray());
        Assert.Empty(ItemExtensionMemory.Read(ExtensionSearchView.Empty, ItemId));
    }

    [Fact]
    public void editable_だけの欄は値を持たないので入れない()
    {
        var editable = new ExtensionSearchField(
            new ExtensionField { Key = "checked", Label = "見た", Type = ExtensionFieldTypes.Bool, Editable = true },
            1,
            true,
            null,
            ImmutableHashSet.Create(StringComparer.Ordinal, ItemId));

        Assert.Empty(ItemExtensionMemory.Read(View(("outfit-checker", editable)), ItemId));
    }

    [Fact]
    public void 型付きの値を_値のファイルと同じJSONの形へ戻す()
    {
        string Text(object value) => ItemExtensionMemory.ToJson(value)!.Value.GetRawText();

        // 数は double で持つので、1500.0 は短い字の 1500 になる（値としては同じ。spec に書いた例外）
        Assert.Equal("1500", Text(1500.0));
        Assert.Equal("1500.25", Text(1500.25));
        Assert.Equal("false", Text(false));
        Assert.Equal("\"2026-01-05\"", Text(new DateOnly(2026, 1, 5)));
        Assert.Equal("[\"赤\",\"青\"]", Text(new[] { "赤", "青" }));
        Assert.Null(ItemExtensionMemory.ToJson(new object()));
    }
}

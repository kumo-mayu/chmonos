using System.Collections.Immutable;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>
/// 拡張の同じ欄の範囲を2つ置くと、画面の絞り込みもどちらかに当たる商品にする（保存した検索・API と同じ鍵 <see cref="SearchModuleConditions.OrGroupKey"/>）。
/// 前は画面だけ種類で束ねていて、拡張の条件は AND になっていた
/// </summary>
public class SearchExtensionUnionTests
{
    private const string Ns = "fitting";

    private static ItemRecord Item(int index) => Make.Item((2000000 + index).ToString(System.Globalization.CultureInfo.InvariantCulture), "作り物");

    private static readonly List<ItemRecord> Items = [Item(1), Item(2), Item(3), Item(4)];

    // 商品1〜4 のポリゴン数（10・50・120・200）と、真偽（1・3 だけ「はい」）
    private static readonly SearchModuleContext Context = new(
        () => throw new InvalidOperationException("対応アバターの索引は使わない"),
        ModificationUsage.Empty,
        RecentTimes.Empty,
        null,
        new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.FromHours(9)))
    {
        Extensions = new ExtensionSearchView
        {
            IsReady = true,
            Namespaces = ImmutableDictionary.Create<string, ImmutableDictionary<string, ExtensionSearchField>>(StringComparer.Ordinal)
                .Add(Ns, ImmutableDictionary.Create<string, ExtensionSearchField>(StringComparer.Ordinal)
                    .Add("polygons", Field("polygons", ExtensionFieldTypes.Number, [10d, 50d, 120d, 200d]))
                    .Add("ok", Field("ok", ExtensionFieldTypes.Bool, [true, false, true, false]))),
        },
    };

    private static ExtensionSearchField Field(string key, string type, object[] values)
        => new(
            new ExtensionField { Key = key, Label = key, Type = type, Search = true },
            1,
            true,
            Items.Select((item, index) => (item.Id, values[index])).ToImmutableDictionary(pair => pair.Id, pair => pair.Item2, StringComparer.Ordinal),
            null);

    /// <summary>状態から Core の条件を作るだけの部品（画面の部品の形によらず、束ね方だけを確かめる）。</summary>
    private sealed class StateModule(SearchModuleState state) : SearchModule(SearchModuleKind.Extension)
    {
        protected override bool HasCondition => true;

        protected override string SummaryBody => string.Empty;

        protected override ItemCondition BuildCondition() => ExtensionCondition.From(state);

        public override void Clear()
        {
        }

        protected override SearchModuleState Write(SearchModuleState written) => written;

        protected override void Read(SearchModuleState read)
        {
        }
    }

    private static StateModule Range(string min, string max) => new(new SearchModuleState
    {
        Kind = nameof(SearchModuleKind.Extension),
        Fields = [ExtensionCondition.Reference(Ns, "polygons")],
        Min = min,
        Max = max,
        MinEnabled = true,
        MaxEnabled = true,
        ShowMatched = true,
    });

    private static StateModule Yes() => new(new SearchModuleState
    {
        Kind = nameof(SearchModuleKind.Extension),
        Fields = [ExtensionCondition.Reference(Ns, "ok")],
        Choice = ExtensionCondition.YesKey,
        ShowMatched = true,
    });

    private static string[] Shown(IEnumerable<SearchModule> modules)
        => SearchFilterPass.Run(Items, modules, _ => true, Context).Matches.Select(item => item.Id[^1..]).ToArray();

    [Fact]
    public Task 同じ欄の範囲を2つ置くと_どちらかに当たる商品を出す() => UiThread.Run(() =>
    {
        Assert.Equal(["1", "4"], Shown([Range("0", "20"), Range("150", "300")]));
    });

    [Fact]
    public Task 真偽と範囲の間は_今までどおりANDでつなぐ() => UiThread.Run(() =>
    {
        Assert.Equal(["1"], Shown([Range("0", "20"), Range("150", "300"), Yes()]));
    });
}

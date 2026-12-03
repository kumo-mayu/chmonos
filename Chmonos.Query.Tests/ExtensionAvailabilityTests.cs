using System.Collections.Immutable;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Chmonos.Query.Search;

namespace Chmonos.Query.Tests;

/// <summary>
/// 答えの <c>extensionsUnavailable</c>（まだ読めていない拡張の欄。docs/spec/local-api-extensions-search.md「メモリに持つ欄」）を集める所。
/// HTTP の試験は読み込みを待ってから立てるので、読み込み中・失敗の姿は手で組んでここで確かめる。名前空間・欄・保存した検索の名前は作り物
/// </summary>
public sealed class ExtensionAvailabilityTests
{
    private const string Ns = "outfit-checker";

    private static ExtensionSearchField Search(string key, bool loaded, bool failed = false, string type = ExtensionFieldTypes.Number, string? group = null) => new(
        new ExtensionField { Key = key, Label = key, Type = type, Search = true, Group = group },
        1,
        loaded,
        ImmutableDictionary<string, object>.Empty,
        null)
    { IsFailed = failed };

    private static ExtensionSearchField Editable(string key, bool loaded) => new(
        new ExtensionField { Key = key, Label = key, Type = ExtensionFieldTypes.Bool, Editable = true },
        1,
        loaded,
        null,
        ImmutableHashSet<string>.Empty);

    private static ExtensionSearchView View(params ExtensionSearchField[] fields) => new()
    {
        IsReady = true,
        Namespaces = ImmutableDictionary.Create<string, ImmutableDictionary<string, ExtensionSearchField>>(StringComparer.Ordinal)
            .Add(Ns, fields.ToImmutableDictionary(field => field.Field.Key, field => field, StringComparer.Ordinal)),
    };

    private static ExtensionAvailability Of(ExtensionSearchView view, params SearchHistoryEntry[] saved)
        => new(new SearchModuleContext(() => null!, ModificationUsage.Empty, RecentTimes.Empty, null, DateTimeOffset.Now) { Extensions = view, SavedSearches = saved });

    private static string[] Pairs(ExtensionAvailability availability)
        => availability.Result?.Select(entry => $"{entry.Field}={entry.Reason}").ToArray() ?? [];

    [Fact]
    public void include_は値を持つ欄のうち読み終えていない物だけを_読み込み中と失敗に分けて挙げる()
    {
        var availability = Of(View(
            Search("poly", loaded: true),
            Search("fits", loaded: false),
            Search("grade", loaded: false, failed: true),
            Editable("checked", loaded: false)));

        availability.AddHeld();

        // editable だけの欄は include に入れない欄なので、読めていなくても挙げない
        Assert.Equal([$"{Ns}/fits=loading", $"{Ns}/grade=failed"], Pairs(availability));
    }

    [Fact]
    public void 全部読めていれば_一覧ごと無い()
    {
        var availability = Of(View(Search("poly", loaded: true)));
        availability.AddHeld();
        availability.AddValueField(Ns, "poly");
        Assert.Null(availability.Result);
    }

    [Fact]
    public void 起動の読み込み全体が失敗したら_読み終えていない欄は失敗()
    {
        var availability = Of(View(Search("poly", loaded: false)) with { HasFailed = true });
        availability.AddHeld();
        Assert.Equal([$"{Ns}/poly=failed"], Pairs(availability));
    }

    [Fact]
    public void 条件に使った欄だけを挙げ_宣言に無い欄とeditableだけの欄は挙げない()
    {
        var availability = Of(View(Search("poly", loaded: false), Search("fits", loaded: false), Editable("checked", loaded: false)));

        availability.AddCondition(new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = [ExtensionCondition.Reference(Ns, "poly")] });
        availability.AddCondition(new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = [ExtensionCondition.Reference(Ns, "gone")] });
        availability.AddValueField(Ns, "checked");

        // 頼まれていない fits は挙げない
        Assert.Equal([$"{Ns}/poly=loading"], Pairs(availability));
    }

    [Fact]
    public void 宣言を読み終える前は_条件の欄を挙げる()
    {
        var availability = Of(ExtensionSearchView.Empty);
        availability.AddCondition(new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = [ExtensionCondition.Reference(Ns, "poly")] });
        Assert.Equal([$"{Ns}/poly=loading"], Pairs(availability));
    }

    [Fact]
    public void group_は今の宣言のまとまりの欄のうち読み終えていない物を挙げる()
    {
        var availability = Of(View(
            Search("a", loaded: true, type: ExtensionFieldTypes.Bool, group: "fit"),
            Search("b", loaded: false, type: ExtensionFieldTypes.Bool, group: "fit"),
            Search("c", loaded: false, type: ExtensionFieldTypes.Bool, group: "other")));

        availability.AddCondition(new SearchModuleState { Kind = nameof(SearchModuleKind.ExtensionGroup), Choice = ExtensionCondition.Reference(Ns, "fit") });

        Assert.Equal([$"{Ns}/b=loading"], Pairs(availability));
    }

    [Fact]
    public void 編集状況は_人が直せる欄の読み込みを見る()
    {
        var availability = Of(View(Editable("checked", loaded: false), Search("poly", loaded: false)));

        // poly は search だけで人が直せる欄ではない（編集状況の条件は数えない）ので挙げない
        availability.AddCondition(new SearchModuleState
        {
            Kind = nameof(SearchModuleKind.Unedited),
            Fields = [EditFieldsMissing.ExtensionKeyOf(Ns, "checked"), EditFieldsMissing.ExtensionKeyOf(Ns, "poly")],
        });

        Assert.Equal([$"{Ns}/checked=loading"], Pairs(availability));
    }

    [Fact]
    public void 保存した検索は中の有効な条件をたどり_輪でも止まる()
    {
        var inner = new SearchHistoryEntry
        {
            Name = "作り物の検索",
            Modules =
            [
                new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = [ExtensionCondition.Reference(Ns, "poly")] },
                new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = [ExtensionCondition.Reference(Ns, "fits")], Enabled = false },
                new SearchModuleState { Kind = nameof(SearchModuleKind.SavedSearch), Items = ["作り物の検索"] },
            ],
        };
        var availability = Of(View(Search("poly", loaded: false), Search("fits", loaded: false)), inner);

        availability.AddCondition(new SearchModuleState { Kind = nameof(SearchModuleKind.SavedSearch), Items = ["作り物の検索"] });

        Assert.Equal([$"{Ns}/poly=loading"], Pairs(availability));
    }
}

using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.App.Tests;

/// <summary>
/// 数の範囲の「空欄＝制限なし」（ユーザ判断 2026-12-11・Q3）。片側を切るチェックを無くし、欄が空の側は制限しない。
/// 保存した検索・URL の形（<c>MinEnabled</c>／<c>MaxEnabled</c>）は変えず、前の版で保存した境も同じ当たり方で読む。
/// 商品は払った額 500円・3,000円・未設定の3件。価格は画面と同じく「払った額が未設定の商品も表示」を持つ（既定は切。上下とも空欄でも未設定の商品を外す・案B）
/// </summary>
public class SearchRangeNoLimitTests
{
    private static readonly SearchModuleContext Context = new(
        () => throw new InvalidOperationException("対応アバターの索引は使わない"),
        ModificationUsage.Empty,
        RecentTimes.Empty,
        null,
        new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.FromHours(9)));

    private static readonly ItemRecord[] Items =
    [
        Paid("9901201", 500),
        Paid("9901202", 3000),
        Make.Item("9901203", "作り物 未設定"),
    ];

    private static ItemRecord Paid(string id, int price)
    {
        var item = Make.Item(id, "作り物 " + id);
        return item with
        {
            Local = item.Local with
            {
                Purchases = [new Purchase { Kind = PurchaseKind.ForSelf, Price = price, PurchasedAt = new DateOnly(2025, 4, 1) }],
            },
        };
    }

    private static RangeModule Price()
    {
        var module = new RangeModule(
            SearchModuleKind.Price,
            SearchModuleConditions.PriceValues,
            "円",
            [new ChoiceOption(SearchModuleConditions.PaidSource, "払った額"), new ChoiceOption(SearchModuleConditions.BoothSource, "BOOTH価格")])
        {
            AllValuesOf = source => Items.SelectMany(item => SearchModuleConditions.PriceValues(item, source)),
            Floor = 100,
            SupportsOutliers = true,
            NoOutlierSource = SearchModuleConditions.PaidSource,
            SupportsUnpriced = true,
        };
        module.RefreshBounds();
        return module;
    }

    private static string Passing(SearchModule module)
    {
        module.Prepare(Context);
        return string.Join(",", Items.Where(item => module.Passes(item, Context)).Select(item => item.Id[^1..]));
    }

    [Fact]
    public void 足しただけでは上下とも空欄で_つまみは両端_境では絞らず未設定の商品だけを外す()
    {
        var module = Price();

        Assert.Equal((string.Empty, string.Empty), (module.MinText, module.MaxText));
        Assert.Equal((0d, 100d), (module.LowPosition, module.HighPosition));
        Assert.True(module.IsActive);
        Assert.Equal("1,2", Passing(module));

        var state = module.Save();
        Assert.False(state.MinEnabled);
        Assert.False(state.MaxEnabled);
        Assert.False(state.Flag);

        // 「払った額が未設定の商品も表示」を入れると、何も絞らない
        module.IncludeUnpriced = true;
        Assert.False(module.IsActive);
        Assert.Equal("1,2,3", Passing(module));
    }

    [Fact]
    public void 片側だけ字を入れると_その側だけで絞り_空の側は制限しない()
    {
        var module = Price();
        module.MinText = "1000";

        Assert.True(module.IsActive);
        Assert.Equal("2", Passing(module));
        Assert.Equal("価格（払った額） 1,000円以上", module.SummaryText);

        var state = module.Save();
        Assert.True(state.MinEnabled);
        Assert.False(state.MaxEnabled);
    }

    [Fact]
    public void 下限に0と打てば_数の分かる商品だけになる()
    {
        var module = Price();
        module.MinText = "0";

        Assert.Equal("1,2", Passing(module));
    }

    [Fact]
    public void つまみを自分の端へ寄せると_その側は空欄になる()
    {
        var module = Price();
        module.LowPosition = 50;
        module.HighPosition = 80;
        Assert.True(module.HasMin);
        Assert.True(module.HasMax);

        module.LowPosition = 0;
        module.HighPosition = 100;

        Assert.Equal((string.Empty, string.Empty), (module.MinText, module.MaxText));
        Assert.Equal("1,2", Passing(module));
    }

    [Fact]
    public void 上のつまみを左端へ寄せた0以下は_自分の端ではないので数のまま残る()
    {
        var module = Price();
        module.HighPosition = 0;

        Assert.Equal("0", module.MaxText);
        Assert.True(module.IsActive);
    }

    [Fact]
    public void 下限は上限を越えず_片側が空なら止めない()
    {
        var module = Price();
        module.MaxText = "1000";
        module.MinText = "2000";
        module.FinishTyping(min: true);
        Assert.Equal("1000", module.MinText);

        module.MaxText = string.Empty;
        module.MinText = "5000";
        module.FinishTyping(min: true);
        Assert.Equal("5000", module.MinText);
    }

    [Fact]
    public void 打っている途中は上下を合わせず_打ち終えた所で打った側を合わせる()
    {
        // 下限 408 のまま上限に 2000 と打つと、前は「2」の時点で 408 にされ、続けて打つと 408000 になった
        var module = Price();
        module.MinText = "408";
        foreach (var typed in new[] { "2", "20", "200", "2000" })
        {
            module.MaxText = typed;
        }

        module.FinishTyping(min: false);
        Assert.Equal(("408", "2000"), (module.MinText, module.MaxText));

        module.MaxText = "3";
        module.FinishTyping(min: false);
        Assert.Equal(("408", "408"), (module.MinText, module.MaxText));
    }

    [Fact]
    public void つまみで動かしたときは_その場で相手を越えない()
    {
        var module = Price();
        module.MaxText = "1000";
        module.LowPosition = 100;
        Assert.Equal("1000", module.MinText);
    }

    [Fact]
    public void クリアすると_上下とも空欄に戻る()
    {
        var module = Price();
        module.MinText = "100";
        module.MaxText = "900";

        module.IncludeUnpriced = true;

        module.Clear();

        Assert.Equal((string.Empty, string.Empty), (module.MinText, module.MaxText));
        Assert.False(module.IncludeUnpriced);
        Assert.Equal("1,2", Passing(module));
    }

    [Fact]
    public void 読み上げの値は_位置ではなく数で_空欄はなし()
    {
        var module = Price();
        Assert.Equal(("下限なし", "上限なし"), (module.MinValueText, module.MaxValueText));

        module.MinText = "1500";
        Assert.Equal("1,500円", module.MinValueText);
    }

    /// <summary>前の版（片側をチェックで切っていた頃）に保存した境。本体（Core）は今もこの形を Enabled と字から読む。</summary>
    public static TheoryData<bool, string, bool, string, string> OldStates() => new()
    {
        // 切っていた側の字は使っていなかった
        { false, "1000", true, "5000", "1,2" },
        { true, "1000", false, "2000", "2" },
        // 両方切っていた物は、境では絞らない（未設定の商品は「未設定の商品も表示」が切なので外す・案B）
        { false, "100", false, "200", "1,2" },

        // 効いていたのに両方とも空（前の版で「×」を2つ押した物）は、数の分かる商品だけ
        { true, string.Empty, true, string.Empty, "1,2" },

        // 効いていて空の片側は、手元の端（0・右端）と読んでいた
        { true, string.Empty, true, "1000", "1" },
        { true, "1000", true, string.Empty, "2" },

        // 前の版の既定（0〜右端）
        { true, "0", true, "3000", "1,2" },
    };

    [Theory]
    [MemberData(nameof(OldStates))]
    public void 前の版で保存した境は_同じ商品に当たり_本体の読み方とも同じ(bool minEnabled, string min, bool maxEnabled, string max, string expected)
    {
        var state = new SearchModuleState
        {
            Kind = nameof(SearchModuleKind.Price),
            Choice = SearchModuleConditions.PaidSource,
            Min = min,
            Max = max,
            MinEnabled = minEnabled,
            MaxEnabled = maxEnabled,
        };

        var module = Price();
        module.Load(state);
        Assert.Equal(expected, Passing(module));

        // 本体は前の形をそのまま読む（API・書き出しと同じ道）
        var core = SearchModuleConditions.From(state)!;
        core.Prepare(Context);
        Assert.Equal(expected, string.Join(",", Items.Where(item => core.Matches(item, Context)).Select(item => item.Id[^1..])));

        // 読んで書き直した形も、本体で同じ当たり方になる
        var rewritten = SearchModuleConditions.From(module.Save())!;
        rewritten.Prepare(Context);
        Assert.Equal(expected, string.Join(",", Items.Where(item => rewritten.Matches(item, Context)).Select(item => item.Id[^1..])));
    }

    [Theory]
    [InlineData(false, "1,2")]
    [InlineData(true, "1,2,3")]
    public void 上下とも空欄でも_未設定の商品も表示が切なら未設定の商品を外し_本体の読み方とも同じ(bool unpriced, string expected)
    {
        // チェックの文と結果を合わせる（ユーザ判断 2026-12-11・案B。前は空欄の間はチェックが効かず、切でも未設定の商品が出た）
        var module = Price();
        module.IncludeUnpriced = unpriced;
        Assert.Equal(!unpriced, module.IsActive);
        Assert.Equal(expected, Passing(module));

        var core = SearchModuleConditions.From(module.Save())!;
        core.Prepare(Context);
        Assert.Equal(!unpriced, core.IsActive);
        Assert.Equal(expected, string.Join(",", Items.Where(item => core.Matches(item, Context)).Select(item => item.Id[^1..])));
    }
}

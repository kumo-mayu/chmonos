using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// 「変換」の左の流れに、組のまとまりの見出しと組の行を、外の一覧（<see cref="AvatarsViewModel.ConversionList"/>）の行として平らに並べる
/// （ユーザ判断 2026-11-20「組は大きくなる箇所なので b で」。節の中の入れ子の一覧だと組の数だけ行を全部作った）。
/// 左の上のタブ（プロファイル／変換できるアバター。A2）で流れの中身を出し分ける。選び（組か商品のどちらか1つ）・キーの渡り・畳む・並び替え・絞り・商品が無い時の1行。名前・ID は作り物
/// </summary>
public class ConversionListFlowTests
{
    private const string Aoi = "9800401";
    private const string Momo = "9800402";

    private static AvatarRegistryEntry Avatar(string id, string name) => new()
    {
        ItemId = id,
        BoothName = $"作り物のアバター「{name}」",
        DisplayName = name,
        Category = "3Dキャラクター",
    };

    private static ConversionPair Pair(string from, string to) => new() { From = ConversionEnd.Avatar(from), To = ConversionEnd.Avatar(to) };

    /// <summary>組3つ（元アオイ2つ・元モモ1つ）と、プロファイルの商品2つ（決めていない）。</summary>
    private static async Task<AvatarsViewModel> OpenAsync(TestApp app, bool withItems = true)
    {
        await app.Store.Avatars.SaveAsync(new AvatarRegistry { Entries = [Avatar(Aoi, "アオイ"), Avatar(Momo, "モモ")] });
        await app.Store.ConversionPairs.SaveAsync(new ConversionPairFile { Pairs = [Pair(Aoi, Momo), Pair(Momo, Aoi), Pair(Aoi, Aoi + "x")] });
        if (withItems)
        {
            await ConversionItemGroupTests.SaveProfilesAsync(app, "9900871", "作り物のプロファイルあ", null, "fakea");
            await ConversionItemGroupTests.SaveProfilesAsync(app, "9900872", "作り物のプロファイルい", null, "fakeb");
        }

        var main = await app.StartAsync();
        main.ShowAvatarsCommand.Execute(null);
        var avatars = Assert.IsType<AvatarsViewModel>(main.CurrentViewModel);
        await UiThread.Until(() => !avatars.IsLoading && avatars.HasConversionItems == withItems && avatars.Rows.Count > 0, "変換の一覧ができる");
        avatars.ShowConversionModeCommand.Execute(null);
        await UiThread.Until(() => avatars.ConversionPairs.Rows.Count == 3, "組の欄を読む");
        return avatars;
    }

    private static List<object> Flow(AvatarsViewModel avatars) => avatars.ConversionList.Cast<object>().ToList();

    /// <summary>流れのうち、組の見出しと組の行（節の後ろに並ぶ物）。</summary>
    private static List<object> PairPart(AvatarsViewModel avatars)
        => [.. Flow(avatars).Where(entry => entry is ConversionPairGroup or ConversionPairRow)];

    private static IReadOnlyList<ConversionItemRowViewModel> Items(AvatarsViewModel avatars) => [.. Flow(avatars).OfType<ConversionItemRowViewModel>()];

    /// <summary>組の側のタブへ（A2：左の上の切り替え）。</summary>
    private static void ShowPairs(AvatarsViewModel avatars) => avatars.ConversionTab = AvatarsViewModel.PairsTab;

    [Fact]
    public Task 左の切り替えでプロファイルの側は商品の行だけ_組の側は節と組の物だけを1つの一覧に流す() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        var pairs = avatars.ConversionPairs;

        // 決めていない商品があるので、プロファイルの側から始まる（2026-11-09 の群分けのまま）
        Assert.True(avatars.IsProfilesTab);
        Assert.Equal(["プロファイル（2）", "変換できるアバター（3）"], avatars.ConversionTabs.Select(tab => tab.Label));
        Assert.Equal(avatars.ConversionItems.Cast<object>(), Flow(avatars));
        Assert.Empty(PairPart(avatars));
        Assert.DoesNotContain(avatars.PairsSection, Flow(avatars));
        Assert.Equal(["決めていない（2）"],
            avatars.ConversionList.Groups.Cast<System.Windows.Data.CollectionViewGroup>().Select(group => group.Name.ToString()));

        ShowPairs(avatars);
        var flow = Flow(avatars);
        Assert.Same(avatars.PairsSection, flow[0]);
        Assert.Equal(pairs.Entries, flow.Skip(1));
        Assert.Equal(5, pairs.Entries.Count); // 見出し2つと組の行3つ
        Assert.Empty(Items(avatars));
        Assert.Equal(["追加した組"],
            avatars.ConversionList.Groups.Cast<System.Windows.Data.CollectionViewGroup>().Select(group => group.Name.ToString()));
    });

    [Fact]
    public Task タブを替えると右も替わり_組を選ぶと組の側へ_商品を選ぶとプロファイルの側へ移る() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        var pairs = avatars.ConversionPairs;
        Assert.NotNull(avatars.SelectedConversion);

        // 組の側へ：商品の選びを外して最初の組を選ぶ（右に商品が残ると左と食い違う）
        ShowPairs(avatars);
        Assert.Null(avatars.SelectedConversion);
        Assert.Same(pairs.Entries.OfType<ConversionPairRow>().First(), pairs.SelectedRow);
        Assert.True(avatars.ShowsConversionPairDetail);
        Assert.False(avatars.ShowsConversionDetail);

        // プロファイルの側へ：組の選びを外して決めていない商品を選ぶ
        avatars.ConversionTab = AvatarsViewModel.ProfilesTab;
        Assert.Null(pairs.SelectedRow);
        Assert.NotNull(avatars.SelectedConversion);
        Assert.True(avatars.ShowsConversionDetail);

        // 組を選ぶ（右クリックの「開く」など）と、左も組の側へ
        pairs.SelectedRow = pairs.Rows[1];
        Assert.True(avatars.IsPairsTab);
        Assert.Null(avatars.SelectedConversion);

        // 商品を選ぶ（検索から来たなど）と、左もプロファイルの側へ
        avatars.SelectedConversion = avatars.ConversionItems.Cast<ConversionItemRowViewModel>().Last();
        Assert.True(avatars.IsProfilesTab);
        Assert.Null(pairs.SelectedRow);
    });

    [Fact]
    public Task 選んだタブは画面を開き直しても覚え_組を足す欄はボタンで開く() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        ShowPairs(avatars);
        Assert.False(avatars.ShowsPairAddArea);
        avatars.TogglePairAddCommand.Execute(null);
        Assert.True(avatars.ShowsPairAddArea);

        // プロファイルの側では出さない
        avatars.ConversionTab = AvatarsViewModel.ProfilesTab;
        Assert.False(avatars.ShowsPairAddArea);
        ShowPairs(avatars);

        // 別の画面へ行って戻っても（新しい ViewModel）組の側のまま。アプリを閉じるまで覚える
        app.Main.ShowSearchCommand.Execute(null);
        app.Main.ShowAvatarsCommand.Execute(null);
        var again = Assert.IsType<AvatarsViewModel>(app.Main.CurrentViewModel);
        Assert.True(again.IsPairsTab);
    });

    [Fact]
    public Task 組の側では見出しを畳むと中の組の行が一覧から消え_広げると同じ所に戻る() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        ShowPairs(avatars);
        var pairs = avatars.ConversionPairs;
        var aoi = pairs.Groups.Single(group => group.From.AvatarItemId == Aoi);

        aoi.IsExpanded = false;
        Assert.DoesNotContain(PairPart(avatars), entry => entry is ConversionPairRow row && aoi.Rows.Contains(row));
        Assert.Contains(aoi, PairPart(avatars));
        Assert.Equal(pairs.Entries, PairPart(avatars));

        aoi.IsExpanded = true;
        Assert.Equal(5, PairPart(avatars).Count);
        Assert.Equal(pairs.Entries, PairPart(avatars));
    });

    [Fact]
    public Task 並び替えと絞りは_流れの組の所にも同じ順で当たる() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        ShowPairs(avatars);
        var pairs = avatars.ConversionPairs;

        pairs.SelectedSortChoice = ConversionPairSortChoice.All.Single(choice => choice.Sort == ConversionPairSort.NameDescending);
        Assert.Equal("モモ", Assert.IsType<ConversionPairGroup>(PairPart(avatars)[0]).Name);
        Assert.Equal(pairs.Entries, PairPart(avatars));

        pairs.Query = "モモ";
        Assert.Equal(pairs.Entries, PairPart(avatars));
        Assert.Equal(pairs.Entries, Flow(avatars).Skip(1));

        pairs.Query = string.Empty;
        Assert.Equal(pairs.Entries, PairPart(avatars));
        Assert.Equal(5, PairPart(avatars).Count);
    });

    [Fact]
    public Task 組の行を選ぶと右は組_見出しと節は選ばない() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        ShowPairs(avatars);
        var pairs = avatars.ConversionPairs;
        var row = pairs.Rows[0];

        avatars.SelectedConversionEntry = row;
        Assert.Same(row, pairs.SelectedRow);
        Assert.Null(avatars.SelectedConversion);
        Assert.True(avatars.ShowsConversionPairDetail);
        Assert.False(avatars.ShowsConversionDetail);
        Assert.Same(row, avatars.SelectedConversionEntry);

        // 見出し・節を選んでも選びは替わらない
        avatars.SelectedConversionEntry = pairs.Groups[0];
        avatars.SelectedConversionEntry = avatars.PairsSection;
        Assert.Same(row, pairs.SelectedRow);
    });

    [Fact]
    public Task 組を選んだまま語を打っても_一覧が書き戻すnullで右が商品へ替わらない() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        ShowPairs(avatars);
        var pairs = avatars.ConversionPairs;
        var row = pairs.Rows.First(other => other.FromName == "アオイ");
        avatars.SelectedConversionEntry = row;

        // ListBox は選んだ物が消えると null を書き戻す。語を打つと流れを作り直すので、その null を真似る
        pairs.Query = "当たらない語";
        avatars.SelectedConversionEntry = null;
        Assert.Same(row, pairs.SelectedRow);
        Assert.True(avatars.ShowsConversionPairDetail);

        pairs.Query = string.Empty;
        Assert.Same(row, pairs.SelectedRow);
        Assert.Same(row, avatars.SelectedConversionEntry);
    });

    [Fact]
    public Task キーは組の見出しと組の行を渡り_端で止まる() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        ShowPairs(avatars);
        var pairs = avatars.ConversionPairs;

        // 先頭の見出しの上で ↑ は止まる（回り込まない）。見出しから ↓ で組の行を選ぶ
        Assert.Null(avatars.MoveConversionEntry(pairs.Entries[0], -1));
        Assert.Same(pairs.Entries[1], avatars.MoveConversionEntry(pairs.Entries[0], 1));
        Assert.Same(pairs.Entries[1], pairs.SelectedRow);

        // 最後の組の行の下に商品は無い（プロファイルは別のタブ）
        Assert.Null(avatars.MoveConversionEntry(pairs.Entries[^1], 1));
        Assert.True(avatars.IsPairsTab);
    });

    [Fact]
    public Task 商品が1件も見えない時だけ_プロファイルの側に空表示の1行を置く() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        var pairs = avatars.ConversionPairs;
        Assert.DoesNotContain(ConversionListEnd.Instance, Flow(avatars));

        // 組には当たるが商品には当たらない語：商品の行が来る所に1行
        pairs.Query = "モモ";
        await UiThread.Until(() => avatars.ShowsNoMatchingConversionItems, "商品が絞りで0件になる");
        Assert.Equal([ConversionListEnd.Instance], Flow(avatars));

        pairs.Query = string.Empty;
        await UiThread.Until(() => !avatars.ShowsNoMatchingConversionItems, "絞りを消す");
        Assert.DoesNotContain(ConversionListEnd.Instance, Flow(avatars));
    });

    [Fact]
    public Task 決めていない商品が無く組がある時は_組の側から始まり_プロファイルの側は空表示() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app, withItems: false);
        var pairs = avatars.ConversionPairs;

        Assert.True(avatars.IsPairsTab);
        Assert.False(avatars.ShowsNoConversionItems);
        Assert.Equal(pairs.Entries, Flow(avatars).Skip(1));

        avatars.ConversionTab = AvatarsViewModel.ProfilesTab;
        Assert.True(avatars.ShowsNoConversionItems);
        Assert.Equal([ConversionListEnd.Instance], Flow(avatars));
    });

    [Fact]
    public void 組の行は節の中の入れ子の一覧に置かず_外の一覧の行の見た目で出す()
    {
        var xaml = File.ReadAllText(AvatarsViewPath());

        // 入れ子の一覧（Entries に結んだ ListBox）は見える行だけ作るのが効かず、組の数だけ行を全部作った
        Assert.DoesNotContain(@"ItemsSource=""{Binding Entries}""", xaml);
        var list = Regex.Match(xaml, @"<ListBox ItemsSource=""\{Binding ConversionList\}""[^>]*>").Value;
        Assert.Contains(@"SelectedItem=""{Binding SelectedConversionEntry, Mode=TwoWay}""", list);
        Assert.Contains(@"PreviewKeyDown=""ConversionList_PreviewKeyDown""", list);
    }

    private static string AvatarsViewPath([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here))!, "Chmonos.App", "Views", "AvatarsView.xaml");
}

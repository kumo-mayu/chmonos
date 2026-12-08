using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// バリエーションとアバターの結び付き（ユーザ判断 2026-11-06・docs/spec/conversion.md）。
/// アバターごとにバリエーションで売っている衣装：「ミナト用」「ソラ用」「リク用」「セット」。
/// 名簿は「作り物素体」（ミナト・ユウ）・「別の素体」（ソラ・ハル）と、素体の無いリク。
/// </summary>
public class VariationTargetsTests
{
    private const string ItemId = "9900882";

    private static AvatarRegistryEntry Avatar(string id, string name, string? baseName) => new()
    {
        ItemId = id,
        BoothName = $"作り物のアバター「{name}」",
        DisplayName = name,
        Category = "3Dキャラクター",
        BaseName = baseName,
    };

    private static AvatarRegistry Registry() => new()
    {
        Entries =
        [
            Avatar("9800301", "ミナト", "作り物素体"),
            Avatar("9800302", "ユウ", "作り物素体"),
            Avatar("9800311", "ソラ", "別の素体"),
            Avatar("9800312", "ハル", "別の素体"),
            Avatar("9800321", "リク", null),
        ],
        BaseGroups = [new AvatarBaseGroup { Name = "作り物素体" }, new AvatarBaseGroup { Name = "別の素体" }],
    };

    private static AvatarLink Link(string id, string name) => new()
    {
        AvatarItemId = id,
        Name = name,
        Source = AvatarLinkSource.Variation,
        Confirmed = true,
    };

    private static ItemRecord Outfit(Func<LocalBlock, LocalBlock>? change = null)
    {
        var item = Make.Item(ItemId, "作り物の衣装");
        var local = item.Local with
        {
            Avatars = [Link("9800301", "ミナト"), Link("9800311", "ソラ"), Link("9800321", "リク")],
            AvatarsDetectedAt = DateTimeOffset.Now,
            Purchases = [new Purchase { VariationId = 1, NameSnapshot = "ミナト用", Price = 1500 }],
            DetectedVariationTargets =
            [
                new VariationTarget { VariationId = 1, Avatars = ["9800301"] },
                new VariationTarget { VariationId = 2, Avatars = ["9800311"] },
                new VariationTarget { VariationId = 3, Avatars = ["9800321"] },
            ],
        };
        return item with
        {
            Booth = item.Booth with
            {
                Variations =
                [
                    new BoothVariation { Id = 1, Name = "ミナト用", Price = 1500 },
                    new BoothVariation { Id = 2, Name = "ソラ用", Price = 1500 },
                    new BoothVariation { Id = 3, Name = "リク用", Price = 1500 },
                    new BoothVariation { Id = 4, Name = "セット", Price = 3500 },
                ],
            },
            Local = change?.Invoke(local) ?? local,
        };
    }

    private static async Task<ItemViewModel> OpenPageAsync(TestApp app, ItemRecord item, Func<AppSettings, AppSettings>? settings = null)
    {
        await app.Store.Avatars.SaveAsync(Registry());
        if (settings is not null)
        {
            await app.ChangeSettingsAsync(settings);
        }

        await app.AddItemAsync(item);
        var main = await app.StartAsync();
        return new ItemViewModel(item, app.Services, main, main.Thumbnails);
    }

    private static async Task<EditViewModel> OpenEditAsync(TestApp app, ItemRecord item)
        => (await OpenEditWithMainAsync(app, item)).Edit;

    private static async Task<(MainViewModel Main, EditViewModel Edit)> OpenEditWithMainAsync(TestApp app, ItemRecord item)
    {
        await app.Store.Avatars.SaveAsync(Registry());
        await app.AddItemAsync(item);
        await app.ChangeSettingsAsync(settings => settings with { ReturnToSearchWhenEditDone = false });
        var main = await app.StartAsync();
        return (main, await ShowEditAsync(app, main));
    }

    private static async Task<EditViewModel> ShowEditAsync(TestApp app, MainViewModel main)
    {
        main.ShowEditCommand.Execute(null);
        await app.SettleAsync();
        return Assert.IsType<EditViewModel>(main.CurrentViewModel);
    }

    private static string Faded(ItemViewModel page) => string.Join(" ", page.AvatarTiles
        .OfType<AvatarRow>()
        .Where(row => row.IsOtherVariation)
        .Select(row => row.Name)
        .Order(StringComparer.Ordinal));

    [Fact]
    public Task 商品ページでは_持っていないバリエーションの分の札を薄くし_吹き出しで言う() => TestApp.Run(async app =>
    {
        var page = await OpenPageAsync(app, Outfit());

        // ミナト用の向き先はミナト。素体経由と同じに仲間のユウへ広がるので、ユウは薄くしない
        Assert.Equal("ソラ ハル リク", Faded(page));
        Assert.StartsWith("持っていないバリエーション向けです。", page.AvatarTiles.OfType<AvatarRow>().Single(row => row.Name == "リク").SourceTooltip);
        Assert.DoesNotContain("持っていない", page.AvatarTiles.OfType<AvatarRow>().Single(row => row.Name == "ミナト").SourceTooltip);
    });

    [Fact]
    public Task 名前からの対応を使わない設定では_人が決めていない商品は薄くしない() => TestApp.Run(async app =>
    {
        var page = await OpenPageAsync(app, Outfit(), settings => settings with { UseDetectedVariationTargets = false });

        Assert.Equal(string.Empty, Faded(page));
    });

    [Fact]
    public Task 編集の画面では_全部の行に対応の欄を付け_名前から見つけた対応を確認待ちの札で出す() => TestApp.Run(async app =>
    {
        var edit = await OpenEditAsync(app, Outfit(local => local with
        {
            VariationTargets = [new VariationTarget { VariationId = 1, Bases = ["作り物素体"] }],
        }));

        var minato = edit.Variations.Single(row => row.Name == "ミナト用").Targets!;
        Assert.Equal(["作り物素体（共通素体）"], minato.Chips.Select(chip => chip.Text));
        // ミナト用は名前ではミナト。人が素体に決めたので、ミナトは確認待ちの札として残るが効いていない
        Assert.False(Assert.Single(minato.Candidates).IsEffective);

        // 買っていない行にも付けられる。人が決めていなければ、名前から見つけた対応が効いていることを見せる
        var sora = edit.Variations.Single(row => row.Name == "ソラ用").Targets!;
        Assert.False(edit.Variations.Single(row => row.Name == "ソラ用").IsPurchased);
        var candidate = Assert.Single(sora.Candidates);
        Assert.Equal("ソラ", candidate.Text);
        Assert.True(candidate.IsEffective);
        Assert.StartsWith("名前から見つけました（未確認）", candidate.Tooltip);

        // 候補は対応アバター全部・素体・アバター。積んだ物は候補から外れる
        Assert.Equal("対応アバターすべて", minato.Suggestions[0]);
        Assert.DoesNotContain("作り物素体（共通素体）", minato.Suggestions);
        Assert.Contains("別の素体（共通素体）", minato.Suggestions);
        Assert.Contains("ユウ", minato.Suggestions);

        // 「セット」は名前から何も見つからない
        Assert.Empty(edit.Variations.Single(row => row.Name == "セット").Targets!.Candidates);
    });

    /// <summary>open.md「バリエーションの対応アバターを足す欄も、アイコン付きの物にする」：商品の欄と同じ群の見出し・添え書きを付ける。</summary>
    [Fact]
    public Task 対応を足す欄の候補は_すべてを先頭に置き_所持と素体と未所持の見出しで分ける() => TestApp.Run(async app =>
    {
        // ミナトだけ持っている（手で「持っている」にした印。商品を足すと編集の順番が替わるので、この印で持つ側に分ける）
        var registry = Registry();
        await app.AddItemAsync(Outfit());
        await app.Store.Avatars.SaveAsync(new AvatarRegistry
        {
            BaseGroups = registry.BaseGroups,
            Entries = [.. registry.Entries.Select(entry => entry.ItemId == "9800301" ? entry with { IsOwnedManually = true } : entry)],
        });
        await app.ChangeSettingsAsync(settings => settings with { ReturnToSearchWhenEditDone = false });
        var main = await app.StartAsync();
        var edit = await ShowEditAsync(app, main);
        var input = edit.Variations.Single(row => row.Name == "セット").Targets!;

        Assert.NotNull(input.IconSelector);
        var info = input.InfoSelector!;
        Assert.Equal(0, info("対応アバターすべて")!.Group);
        Assert.Equal(1, info("ミナト")!.Group);
        Assert.Equal(2, info("作り物素体（共通素体）")!.Group);
        Assert.Equal(3, info("ソラ")!.Group);
        Assert.Equal(["", "所持アバター", "共通素体", "未所持アバター"], input.GroupHeadings);

        // 欄の候補の並びは、群の番号の順になる（先頭は「すべて」・次に所持）
        var arranged = Controls.SuggestBox.Arrange([.. input.Suggestions], string.Empty, 0, info);
        Assert.Equal("対応アバターすべて", arranged[0].Entry);
        Assert.Equal("ミナト", arranged[1].Entry);
    });

    [Fact]
    public Task 編集の画面で積んだ対応と_確認待ちから確認した対応を_保存で書く() => TestApp.Run(async app =>
    {
        var edit = await OpenEditAsync(app, Outfit());

        edit.Variations.Single(row => row.Name == "セット").Targets!.AddCommand.Execute("対応アバターすべて");
        var sora = edit.Variations.Single(row => row.Name == "ソラ用").Targets!;
        sora.Candidates.Single().ConfirmCommand.Execute(null);
        Assert.Empty(sora.Candidates);
        Assert.Equal(["ソラ"], sora.Chips.Select(chip => chip.Text));
        var riku = edit.Variations.Single(row => row.Name == "リク用").Targets!;
        riku.AddCommand.Execute("リク");
        riku.Chips.Single().RemoveCommand.Execute(null);

        edit.SaveAndNextCommand.Execute(null);
        await app.SettleAsync();

        var saved = (await app.Store.Items.LoadAsync(ItemId))!.Local.VariationTargets;
        // リク用は名前から見つけたリクを足してから外したので、外した記録だけの行になる
        Assert.Equal([2L, 3L, 4L], saved.Select(target => target.VariationId).Order());
        Assert.Equal(["9800321"], saved.Single(target => target.VariationId == 3).RejectedAvatars);
        Assert.Empty(saved.Single(target => target.VariationId == 3).Avatars);
        Assert.Equal(["9800311"], saved.Single(target => target.VariationId == 2).Avatars);
        Assert.True(saved.Single(target => target.VariationId == 4).All);
    });

    /// <summary>
    /// 触らずに保存したら、向き先を書き込みに入れない（変えた項目だけを書く決まり。並びが変わると、開いている間に別の画面が書いた値を古い写しで戻す）。
    /// 確かめは、保存の前に記録の向き先を書き換えておき、保存の後もそのまま残っていること
    /// </summary>
    [Fact]
    public Task 向き先を触らずに保存しても_記録の向き先を書き戻さない() => TestApp.Run(async app =>
    {
        var edit = await OpenEditAsync(app, Outfit(local => local with
        {
            VariationTargets =
            [
                new VariationTarget { VariationId = 1, Bases = ["作り物素体"], Avatars = ["9800321"] },
                new VariationTarget { VariationId = 4, All = true },
            ],
        }));

        var changed = new VariationTarget { VariationId = 2, Avatars = ["9800312"] };
        await app.Store.Items.ChangeLocalAsync(ItemId, local => local with { VariationTargets = [changed] }, LocalOwners.VariationTargets);

        edit.SaveAndNextCommand.Execute(null);
        await app.SettleAsync();

        var saved = (await app.Store.Items.LoadAsync(ItemId))!.Local.VariationTargets;
        Assert.Equal([2L], saved.Select(target => target.VariationId));
    });

    [Fact]
    public Task バリエーションを選ばない購入の行にも_対応を付けて保存できる() => TestApp.Run(async app =>
    {
        var edit = await OpenEditAsync(app, Outfit(local => local with
        {
            Purchases = [new Purchase { VariationId = null, NameSnapshot = null, Price = 1500 }],
        }));

        var unselected = edit.Variations.Single(row => row.VariationId is null);
        Assert.True(unselected.HasTargets);
        Assert.Empty(unselected.Targets!.Candidates);
        unselected.Targets.AddCommand.Execute("ソラ");

        edit.SaveAndNextCommand.Execute(null);
        await app.SettleAsync();

        var saved = Assert.Single((await app.Store.Items.LoadAsync(ItemId))!.Local.VariationTargets);
        Assert.Null(saved.VariationId);
        Assert.Equal(["9800311"], saved.Avatars);
    });

    /// <summary>決めていない印（ユーザ判断 2026-11-07・案A）：買った行だけに、何も無ければ「未選択」、確認待ちだけなら「未確認」</summary>
    [Fact]
    public Task 買った行だけに_決めていない印を出す() => TestApp.Run(async app =>
    {
        var edit = await OpenEditAsync(app, Outfit());
        var minato = edit.Variations.Single(row => row.Name == "ミナト用");
        var set = edit.Variations.Single(row => row.Name == "セット");
        var sora = edit.Variations.Single(row => row.Name == "ソラ用");

        Assert.Equal("未確認", minato.Targets!.StateText);
        Assert.Null(set.Targets!.StateText);
        Assert.Null(sora.Targets!.StateText);

        set.IsPurchased = true;
        Assert.Equal("未選択", set.Targets.StateText);

        minato.Targets.Candidates.Single().ConfirmCommand.Execute(null);
        Assert.Null(minato.Targets.StateText);

        set.Targets.AddCommand.Execute("対応アバターすべて");
        Assert.Null(set.Targets.StateText);
    });

    /// <summary>
    /// 外した候補は覚えて、次に開いてもグレーの札で出す（ユーザ指摘 2026-11-07：確認してから外した候補が、また確認待ちで出ていた）。
    /// 確認してから ✕ で外した物も、確認待ちのまま × で外した物も同じ
    /// </summary>
    [Fact]
    public Task 外した候補は_次に開いてもグレーの札で出し_押すと戻る() => TestApp.Run(async app =>
    {
        var (main, edit) = await OpenEditWithMainAsync(app, Outfit());
        var minato = edit.Variations.Single(row => row.Name == "ミナト用").Targets!;
        minato.Candidates.Single().ConfirmCommand.Execute(null);
        minato.Chips.Single().RemoveCommand.Execute(null);
        edit.Variations.Single(row => row.Name == "ソラ用").Targets!.Candidates.Single().RejectCommand.Execute(null);

        // 外した札だけの行は、何も選んでいない
        var rejected = Assert.Single(minato.Candidates);
        Assert.True(rejected.IsRejected);
        Assert.Equal("未選択", minato.StateText);

        edit.SaveAndNextCommand.Execute(null);
        await app.SettleAsync();

        var saved = (await app.Store.Items.LoadAsync(ItemId))!.Local;
        Assert.Equal(["9800301"], saved.VariationTargets.Single(target => target.VariationId == 1).RejectedAvatars);
        Assert.Equal(["9800311"], saved.VariationTargets.Single(target => target.VariationId == 2).RejectedAvatars);

        // 外した行は人が決めた行なので、名前から見つけた対応で薄くしない（ミナト用を持っているが、向き先が無い＝見分けない）
        var page = new ItemViewModel((await app.Store.Items.LoadAsync(ItemId))!, app.Services, main, main.Thumbnails);
        Assert.DoesNotContain(page.AvatarTiles.OfType<AvatarRow>(), row => row.IsOtherVariation);

        // 開き直しても外したまま。押すと確認済みに戻る
        var reopened = await ShowEditAsync(app, main);
        var again = reopened.Variations.Single(row => row.Name == "ミナト用").Targets!;
        Assert.True(Assert.Single(again.Candidates).IsRejected);
        again.Candidates.Single().ConfirmCommand.Execute(null);
        Assert.Equal(["ミナト"], again.Chips.Select(chip => chip.Text));
        Assert.Empty(again.Candidates);
    });

    /// <summary>
    /// 買っていない行の欄は既定で隠し（部品を組まず、場所も取らない）、印を付けるとその場で見せる（ユーザ判断 2026-11-07）
    /// </summary>
    [Fact]
    public Task 買っていない行の対応の欄は既定で隠し_印を付けるとその場で出す() => TestApp.Run(async app =>
    {
        var edit = await OpenEditAsync(app, Outfit());
        var sora = edit.Variations.Single(row => row.Name == "ソラ用");
        Assert.True(edit.Variations.Single(row => row.Name == "ミナト用").Targets!.ShowsSection);
        Assert.False(sora.Targets!.IsShown);
        Assert.False(sora.Targets.ShowsSection);

        sora.IsPurchased = true;

        // 後回しにせず、押した行の欄はすぐ出る
        Assert.True(sora.Targets.ShowsSection);
    });

    /// <summary>
    /// 全部出す設定でも、開いたときにまとめて組まず、上から少しずつ組み終える（ユーザ指示 2026-11-07）。
    /// 途中の様子（最初の8行だけ）は、待つ道具が後回しの処理も進めてしまうので、ここでは見ない。開く速さは実測で見た
    /// </summary>
    [Fact]
    public Task 設定で_買っていない行にも対応の欄を見せる_多い行も全部組み終える() => TestApp.Run(async app =>
    {
        await app.ChangeSettingsAsync(settings => settings with { ShowVariationTargetsForUnpurchased = true });
        var many = Outfit();
        many = many with
        {
            Booth = many.Booth with
            {
                Variations = [.. Enumerable.Range(1, 30).Select(id => new BoothVariation { Id = id, Name = $"版{id}", Price = 1500 })],
            },
        };

        var edit = await OpenEditAsync(app, many);
        await app.SettleAsync();

        var rows = edit.Variations.Where(row => row.HasTargets).ToList();
        Assert.True(rows.Count > 8);
        Assert.All(rows, row => Assert.True(row.Targets!.ShowsSection));
    });

    [Fact]
    public Task バリエーションが1つの商品には_対応の欄を付けない() => TestApp.Run(async app =>
    {
        var single = Outfit();
        single = single with { Booth = single.Booth with { Variations = [single.Booth.Variations[0]] } };

        var edit = await OpenEditAsync(app, single);

        Assert.All(edit.Variations, row => Assert.False(row.HasTargets));
    });

    /// <summary>
    /// 対応を足す欄の候補の頭の絵に乗せると大きな絵（ユーザ判断 2026-11-20「候補の欄の絵：アバターの管理の外の欄にも」）。
    /// 口を配り忘れると束縛が黙って null になるので、全部の行の欄が持つ事と、絵の無い候補では読みに行かない事を見る
    /// </summary>
    [Fact]
    public Task 編集の画面の対応を足す欄は_大きな絵の口を持ち_絵の無い候補では読まない() => TestApp.Run(async app =>
    {
        var edit = await OpenEditAsync(app, Outfit());

        Assert.All(edit.Variations, row =>
        {
            var input = row.Targets!;
            Assert.NotNull(input.IconSelector);
            Assert.NotNull(input.HoverIconSelector);
            Assert.Null(input.HoverIconSelector!("作り物素体（共通素体）", () => Assert.Fail("絵の無い候補で読みに行った")));
        });
    });

    /// <summary>
    /// 確認待ちの札の × にもキーボードで届く（Gemini レビュー件5）。商品ページの対応アバターと同じ「札 → → で × → Enter」。
    /// 外した後は、同じ位置のグレーの札に止まり直す（× は隠れ、札は作り直される）
    /// </summary>
    [Fact]
    public Task 確認待ちの札の外すボタンは並びの止まり先で_外すと同じ位置の札へ止まり直す() => TestApp.Run(async app =>
    {
        var edit = await OpenEditAsync(app, Outfit());
        var sora = edit.Variations.Single(row => row.Name == "ソラ用").Targets!;
        var presenter = new System.Windows.Controls.ContentPresenter
        {
            Content = sora,
            ContentTemplate = (System.Windows.DataTemplate)new Views.EditView().Resources["VariationTargetsShown"],
        };
        using var source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("VariationTargetsTests")
        {
            WindowStyle = 0,
            ParentWindow = new IntPtr(-3),
            Width = 800,
            Height = 200,
        })
        {
            RootVisual = presenter,
        };
        presenter.UpdateLayout();

        var list = Descendants(presenter).OfType<System.Windows.Controls.ItemsControl>()
            .Single(control => ReferenceEquals(control.ItemsSource, sora.Candidates));
        Controls.ArrowGroup.RefreshNow(list);
        var members = Controls.ArrowGroup.MembersOf(list);
        Assert.Equal(["EditVariationTargetCandidate", "EditVariationTargetReject"],
            members.Select(member => System.Windows.Automation.AutomationProperties.GetAutomationId(member)));

        var reject = (System.Windows.Controls.Button)members[1];
        Assert.True(reject.Focus(), "× にフォーカスを移せない");
        reject.Command.Execute(null);
        await UiThread.Until(
            () => System.Windows.Input.Keyboard.FocusedElement is System.Windows.FrameworkElement { DataContext: VariationTargetCandidate { IsRejected: true } } focused
                && System.Windows.Automation.AutomationProperties.GetAutomationId(focused) == "EditVariationTargetCandidate",
            "外した札へ止まり直す");
    });

    private static IEnumerable<System.Windows.DependencyObject> Descendants(System.Windows.DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }
}

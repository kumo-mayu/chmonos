using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>
/// アバターの管理の「変換」（<c>docs/spec/conversion.md</c>「変換扱いの画面」・ユーザ判断 2026-11-09）。
/// プロファイルの商品4つ：推した（確認待ち）／決めた／扱わない／つなぎ先が無い。名前・ID は作り物。
/// </summary>
public class AvatarsConversionTests
{
    private static readonly ConversionTarget SuggestedA = new() { AvatarItemId = "9800401", Forward = true, Slug = "fakea" };

    private static async Task SaveProfileAsync(TestApp app, string id, string name, string slug, ConversionSetting? conversion)
    {
        var hash = new string(id[^1], 64);
        new UnityPackagePathStore(app.Services.Paths).Add(hash, "Profile.unitypackage",
        [
            new UnityPackageAsset("00000000000000000000000000000001", $"Assets/OutfitRetargetingSystem/Editor/config_template2{slug}.json"),
        ]);
        var item = Make.Item(id, name);
        await app.AddItemAsync(item with
        {
            Local = item.Local with
            {
                LocalFiles =
                [
                    new LocalFileRecord
                    {
                        Hash = hash,
                        Paths = [$@"D:\fake\{id}.zip"],
                        SizeBytes = 1,
                        Contents = ["Profile.unitypackage"],
                        UnityPackages = [new UnityPackageSummary { Entry = "Profile.unitypackage", Roots = ["Assets/OutfitRetargetingSystem"] }],
                    },
                ],
                Conversion = conversion,
            },
        });
    }

    private static async Task<AvatarsViewModel> OpenAsync(TestApp app)
    {
        await app.Store.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries = [new AvatarRegistryEntry { ItemId = "9800401", BoothName = "作り物のアバター「アオイ」", DisplayName = "アオイ", Category = "3Dキャラクター" }],
        });
        await SaveProfileAsync(app, "9900861", "作り物のプロファイルA", "fakea", new ConversionSetting { Targets = [SuggestedA] });
        await SaveProfileAsync(app, "9900862", "作り物のプロファイルB", "fakeb",
            new ConversionSetting { Targets = [new ConversionTarget { AvatarItemId = "9800401", Forward = true, Slug = "fakeb", Confirmed = true }] });
        await SaveProfileAsync(app, "9900863", "作り物のプロファイルC", "fakec", new ConversionSetting { Mode = ConversionMode.NotProfile });
        await SaveProfileAsync(app, "9900864", "作り物のプロファイルD", "faked", conversion: null);

        var main = await app.StartAsync();
        main.ShowAvatarsCommand.Execute(null);
        var avatars = Assert.IsType<AvatarsViewModel>(main.CurrentViewModel);
        await UiThread.Until(() => !avatars.IsLoading && avatars.HasConversionItems, "変換の一覧ができる");
        return avatars;
    }

    private static IReadOnlyList<ConversionItemRowViewModel> Rows(AvatarsViewModel avatars)
        => avatars.ConversionItems.Cast<ConversionItemRowViewModel>().ToList();

    private static ConversionItemRowViewModel Row(AvatarsViewModel avatars, string id)
        => Rows(avatars).Single(row => row.ItemId == id);

    /// <summary>群の見出し（まとめて確認済みにするボタンを持つ）。見えている行の見出しから引く。</summary>
    private static ConversionItemGroupHeader Header(AvatarsViewModel avatars, string group)
        => Rows(avatars).Select(row => row.GroupHeader!).First(header => header.Group == group);

    [Fact]
    public Task 決めていない物を上に群で分け_決めていない数を添える() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);

        // 数は決めていない・途中の商品だけ（ユーザ判断 2026-12-11・A2。前は全部の商品）
        Assert.Equal("変換（2）", avatars.ConversionModeText);
        Assert.Equal(["9900861", "9900864", "9900862", "9900863"], Rows(avatars).Select(row => row.ItemId));
        Assert.Equal(["決めていない", "決めていない", "決めた", "扱わない"], Rows(avatars).Select(row => row.Group));
        Assert.Equal("確認待ち 1", Row(avatars, "9900861").BadgeText);
        Assert.Equal("未設定 1", Row(avatars, "9900864").BadgeText);
        Assert.False(Row(avatars, "9900862").HasBadge);
    });

    [Fact]
    public Task 変換を見ると_決めていない最初の商品を選び_アバターの詳細は出さない() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);

        avatars.ShowConversionModeCommand.Execute(null);

        Assert.True(avatars.IsConversionMode);
        Assert.False(avatars.IsAvatarMode);
        Assert.False(avatars.ShowsAvatarDetail);
        Assert.Equal("9900861", avatars.SelectedConversion!.ItemId);
        Assert.True(avatars.ShowsConversionDetail);
        Assert.True(Assert.Single(avatars.ConversionEditor.Rows).IsUnconfirmed);

        avatars.ShowAvatarModeCommand.Execute(null);
        Assert.False(avatars.IsConversionMode);
        Assert.True(avatars.IsAvatarMode);
    });

    [Fact]
    public Task 確認済みにして次へを押すと_確認済みで保存し_決めた群へ移って_次の決めていない商品へ進む() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        avatars.ShowConversionModeCommand.Execute(null);

        avatars.DecideSuggestedCommand.Execute(null);
        await app.SettleAsync();

        var saved = (await app.Store.Items.LoadAsync("9900861"))!.Local.Conversion!;
        Assert.True(Assert.Single(saved.Targets).Confirmed);
        Assert.Equal("決めた", Row(avatars, "9900861").Group);
        Assert.Equal("9900864", avatars.SelectedConversion!.ItemId);
        // 決めた分だけ最上部の「変換」の数が減る（A2）
        Assert.Equal("変換（1）", avatars.ConversionModeText);

        // 検索の写しにも入る（衣装の商品ページの変換経由に使われる）
        Assert.True(app.Main.Search.FindItem("9900861")!.Local.Conversion!.Targets.Single().Confirmed);
    });

    [Fact]
    public Task プロファイルではないにすると_扱わないで保存して次へ進む() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        avatars.ShowConversionModeCommand.Execute(null);
        avatars.SelectedConversion = Row(avatars, "9900864");

        avatars.MarkNotProfileCommand.Execute(null);
        await app.SettleAsync();

        Assert.Equal(ConversionMode.NotProfile, (await app.Store.Items.LoadAsync("9900864"))!.Local.Conversion!.Mode);
        Assert.Equal("扱わない", Row(avatars, "9900864").Group);
        Assert.Equal("9900861", avatars.SelectedConversion!.ItemId);
    });

    [Fact]
    public Task まとめて決めると_窓でチェックを残した物だけを確認済みにする() => TestApp.Run(async app =>
    {
        // 推したつなぎ先が2つの商品を足す（片方のチェックを外す）
        await SaveProfileAsync(app, "9900865", "作り物のプロファイルE", "fakee", new ConversionSetting
        {
            Targets =
            [
                new ConversionTarget { AvatarItemId = "9800401", Forward = true, Slug = "fakee" },
                new ConversionTarget { AvatarItemId = "9800401", Reverse = true, Slug = "fakee2" },
            ],
        });
        var avatars = await OpenAsync(app);
        avatars.ShowConversionModeCommand.Execute(null);
        Assert.Equal("まとめて確認済みにする（3 件）", Header(avatars, "決めていない").BulkText);

        ConfirmConversionsDialogViewModel? shown = null;
        ConfirmConversionsDialogViewModel.Intercept = model =>
        {
            shown = model;
            model.Sections.Single(section => section.ItemId == "9900865").Rows.Single(row => row.Target.Slug == "fakee2").IsChecked = false;
            return true;
        };
        try
        {
            Header(avatars, "決めていない").BulkConfirmCommand.Execute(null);
            await app.SettleAsync();
        }
        finally
        {
            ConfirmConversionsDialogViewModel.Intercept = null;
        }

        // 窓には扱わない商品を出さず、最初は全部にチェックが付いている
        Assert.Equal(["9900861", "9900865"], shown!.Sections.Select(section => section.ItemId).Order());
        Assert.True((await app.Store.Items.LoadAsync("9900861"))!.Local.Conversion!.Targets.Single().Confirmed);
        var e = (await app.Store.Items.LoadAsync("9900865"))!.Local.Conversion!.Targets;
        Assert.Equal([true, false], e.Select(target => target.Confirmed));
        // 片方だけ確認済みにした商品は「途中」へ移り、残りの1件はその群の見出しのボタンが受け持つ
        Assert.Equal("途中", Row(avatars, "9900865").Group);
        Assert.Equal("まとめて確認済みにする（1 件）", Header(avatars, "途中").BulkText);
        Assert.False(Header(avatars, "決めていない").ShowsBulk);
    });

    /// <summary>
    /// ユーザ判断 2026-11-20・④：ボタンは群「決めていない」「途中」の見出しにあり、その群の見えている行の確認待ちだけを対象にする。
    /// 確認待ちの無い群（決めた）と扱わない群には出さない。絞りの間は見えている行だけを数え、窓にも出す
    /// </summary>
    [Fact]
    public Task まとめて確認済みは群ごとで_その群の見えている行の確認待ちだけを数えて窓に出す() => TestApp.Run(async app =>
    {
        // 決めていない：A（確認待ち1）・E（確認待ち2）。途中：F（確認済み1・確認待ち1）
        await SaveProfileAsync(app, "9900865", "作り物のプロファイルE", "fakee", new ConversionSetting
        {
            Targets =
            [
                new ConversionTarget { AvatarItemId = "9800401", Forward = true, Slug = "fakee" },
                new ConversionTarget { AvatarItemId = "9800401", Reverse = true, Slug = "fakee2" },
            ],
        });
        await SaveProfileAsync(app, "9900866", "作り物のプロファイルF", "fakef", new ConversionSetting
        {
            Targets =
            [
                new ConversionTarget { AvatarItemId = "9800401", Forward = true, Slug = "fakef", Confirmed = true },
                new ConversionTarget { AvatarItemId = "9800401", Reverse = true, Slug = "fakef2" },
            ],
        });
        var avatars = await OpenAsync(app);
        avatars.ShowConversionModeCommand.Execute(null);

        Assert.Equal(3, Header(avatars, "決めていない").BulkCount);
        Assert.Equal(1, Header(avatars, "途中").BulkCount);
        Assert.False(Header(avatars, "決めた").ShowsBulk);
        Assert.False(Header(avatars, "扱わない").ShowsBulk);

        var shown = new List<ConfirmConversionsDialogViewModel>();
        ConfirmConversionsDialogViewModel.Intercept = model =>
        {
            shown.Add(model);
            return false;
        };
        try
        {
            Header(avatars, "途中").BulkConfirmCommand.Execute(null);
            await app.SettleAsync();

            // 絞ると、見えている行だけを数え、窓にも見えている行だけを出す（隠れた E は入れない）
            avatars.ConversionPairs.Query = "作り物のプロファイルA";
            await app.SettleAsync();
            Assert.Equal(1, Header(avatars, "決めていない").BulkCount);
            Header(avatars, "決めていない").BulkConfirmCommand.Execute(null);
            await app.SettleAsync();
        }
        finally
        {
            ConfirmConversionsDialogViewModel.Intercept = null;
        }

        Assert.Equal(["9900866"], shown[0].Sections.Select(section => section.ItemId));
        Assert.Equal(["9900861"], shown[1].Sections.Select(section => section.ItemId));
    });

    [Fact]
    public Task まとめて決める窓でキャンセルすると_何も書かない() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        avatars.ShowConversionModeCommand.Execute(null);

        ConfirmConversionsDialogViewModel.Intercept = _ => false;
        try
        {
            Header(avatars, "決めていない").BulkConfirmCommand.Execute(null);
            await app.SettleAsync();
        }
        finally
        {
            ConfirmConversionsDialogViewModel.Intercept = null;
        }

        Assert.False((await app.Store.Items.LoadAsync("9900861"))!.Local.Conversion!.Targets.Single().Confirmed);
    });

    [Fact]
    public void まとめて決める窓は_チェックが無いと押せず理由を言う()
    {
        var row = new ConfirmConversionsRow { Target = SuggestedA, Text = "fakea（順方向）→ アオイ" };
        var model = new ConfirmConversionsDialogViewModel([new ConfirmConversionsSection { ItemId = "9900861", Name = "作り物", Rows = [row] }]);
        Assert.Equal("確認済みにする（1 件）", model.CommitText);

        row.IsChecked = false;

        Assert.False(model.CanCommit);
        Assert.Equal("チェックが1つもありません。", model.CommitHint);
    }

    [Fact]
    public Task 確認待ちが無い商品では_確認済みにして次へは押せない() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        avatars.ShowConversionModeCommand.Execute(null);
        Assert.True(avatars.DecideSuggestedCommand.CanExecute(null));

        avatars.SelectedConversion = Row(avatars, "9900864");

        Assert.False(avatars.DecideSuggestedCommand.CanExecute(null));
        Assert.True(avatars.LaterCommand.CanExecute(null));
    });

    [Fact]
    public Task 見つけた理由を行の下に出し_見つからなかった行にはその訳を出す() => TestApp.Run(async app =>
    {
        // 商品の対応素体から推したつなぎ先（見回りと同じ推し方で、手掛かりが1つ）
        await SaveProfileAsync(app, "9900866", "作り物のプロファイルF", "fakef", new ConversionSetting
        {
            Targets = [new ConversionTarget { BaseName = "作り物の素体", Forward = true, Slug = "fakef" }],
        });
        var item = (await app.Store.Items.LoadAsync("9900866"))!;
        await app.Store.Items.SaveAsync(item with
        {
            Local = item.Local with { AvatarBases = [new AvatarBaseLink { BaseName = "作り物の素体", Confirmed = true }] },
        });
        var avatars = await OpenAsync(app);
        avatars.ShowConversionModeCommand.Execute(null);

        avatars.SelectedConversion = Row(avatars, "9900866");
        Assert.Equal("見つけた理由：商品の対応素体「作り物の素体」", Assert.Single(avatars.ConversionEditor.Rows).ReasonText);

        // 外すと選ぶ欄に戻り、推せる手掛かりはあるが外した、と言う（見回りが推し直さない訳）
        Assert.Single(avatars.ConversionEditor.Rows).RemoveCommand!.Execute(null);
        await app.SettleAsync();
        Assert.Equal(
            "外したつなぎ先：作り物の素体（共通素体）・見つけた理由：商品の対応素体「作り物の素体」",
            Assert.Single(avatars.ConversionEditor.Rows).ReasonText);

        avatars.SelectedConversion = Row(avatars, "9900864");
        Assert.Equal("つなぎ先は見つかりませんでした：元になる情報がありません", Assert.Single(avatars.ConversionEditor.Rows).ReasonText);
    });

    [Fact]
    public Task 後では_何も書かずに次の決めていない商品へ進む() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        avatars.ShowConversionModeCommand.Execute(null);

        avatars.LaterCommand.Execute(null);
        await app.SettleAsync();

        Assert.Equal("9900864", avatars.SelectedConversion!.ItemId);
        Assert.False((await app.Store.Items.LoadAsync("9900861"))!.Local.Conversion!.Targets.Single().Confirmed);
    });

    [Fact]
    public Task BOOTHで開くは_選んだ商品があるときだけ押せる() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        avatars.SelectedConversion = null;
        Assert.False(avatars.OpenConversionBoothCommand.CanExecute(null));

        avatars.SelectedConversion = Row(avatars, "9900862");

        Assert.True(avatars.OpenConversionBoothCommand.CanExecute(null));
    });

    /// <summary>
    /// ユーザ指示 2026-11-09：変換から商品ページへ行って戻ると、アバターの見方で開き直していた。
    /// 商品ページは右の欄に重ねるようになった（open.md 95 行・2026-11-19）ので、重ねたまま別の画面へ移って戻る形で見る
    /// </summary>
    [Fact]
    public Task 変換から商品ページを開いて別の画面から戻ると_変換の見方で同じ商品を選び_商品ページを重ね直す() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        avatars.ShowConversionModeCommand.Execute(null);
        avatars.SelectedConversion = Row(avatars, "9900862");

        avatars.OpenConversionItemCommand.Execute(null);
        Assert.Equal("9900862", avatars.RightItem.Page?.Item.Id);
        app.Main.ShowStatsCommand.Execute(null);
        await app.SettleAsync();
        Assert.Equal("← アバターの管理に戻る", app.Main.BackButtonText);

        app.Main.GoBack();
        var restored = Assert.IsType<AvatarsViewModel>(app.Main.CurrentViewModel);
        Assert.True(restored.IsConversionMode);
        Assert.False(restored.ShowsAvatarDetail);
        await UiThread.Until(() => restored.SelectedConversion is not null, "変換の一覧ができる");

        Assert.True(restored.IsConversionMode);
        Assert.Equal("9900862", restored.SelectedConversion!.ItemId);
        await UiThread.Until(() => restored.RightItem.IsOpen, "戻ると商品ページを重ね直す");
        Assert.Equal("9900862", restored.RightItem.Page!.Item.Id);
    });

    /// <summary>
    /// 追加した組もプロファイルの商品と同じに右で見る（ユーザ判断 2026-11-20）。右はどちらか1つ。組の元のアバターを押すとアバターへ移り、
    /// 戻ると同じ組を選んだ「変換」へ戻る。戻った後に一覧を作り直しても、決めていない商品へ選びを奪わない
    /// </summary>
    [Fact]
    public Task 組を選ぶと右は組になり_元へ移って戻ると同じ組を選び_商品を選ぶと組の選びが外れる() => TestApp.Run(async app =>
    {
        await app.Store.ConversionPairs.SaveAsync(new ConversionPairFile
        {
            Pairs = [new ConversionPair { From = ConversionEnd.Avatar("9800401"), To = ConversionEnd.Base("作り物の消えた素体") }],
        });
        var avatars = await OpenAsync(app);
        avatars.ShowConversionModeCommand.Execute(null);
        Assert.Equal("9900861", avatars.SelectedConversion!.ItemId);

        var row = Assert.Single(avatars.ConversionPairs.Rows);
        avatars.ConversionPairs.SelectedRow = row;
        Assert.Null(avatars.SelectedConversion);
        Assert.True(avatars.ShowsConversionPairDetail);
        Assert.False(avatars.ShowsConversionDetail);

        // 登録簿に無い共通素体へは移れない
        Assert.False(row.OpenToCommand.CanExecute(null));
        Assert.True(row.OpenFromCommand.CanExecute(null));
        row.OpenFromCommand.Execute(null);
        Assert.False(avatars.IsConversionMode);
        Assert.Equal("9800401", avatars.Selected?.ItemId);

        app.Main.GoBack();
        var restored = Assert.IsType<AvatarsViewModel>(app.Main.CurrentViewModel);
        Assert.True(restored.IsConversionMode);
        await UiThread.Until(() => restored.HasConversionItems, "変換の一覧ができる");
        await app.SettleAsync();
        Assert.Equal("アオイ → 作り物の消えた素体（共通素体）", restored.ConversionPairs.SelectedRow?.Text);
        Assert.Null(restored.SelectedConversion);
        Assert.True(restored.ShowsConversionPairDetail);

        restored.SelectedConversion = Row(restored, "9900862");
        Assert.Null(restored.ConversionPairs.SelectedRow);
        Assert.False(restored.ShowsConversionPairDetail);
        Assert.True(restored.ShowsConversionDetail);
    });

    /// <summary>
    /// 一覧を差し替えると ListBox が選びに null を書き戻す（試験には ListBox が無いので、知らせを受けて同じ事をする）。
    /// 組を選んだまま足す・外す・読み直すと、その書き戻しを受けて決めていない商品を一度選び、右を入れ替えていた
    /// </summary>
    [Fact]
    public Task 組を選んだまま足す_外す_読み直すとき_一覧の差し替えで商品へ選びが移らない() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        await app.Store.ConversionPairs.SaveAsync(new ConversionPairFile
        {
            Pairs = [new ConversionPair { From = ConversionEnd.Avatar("9800401"), To = ConversionEnd.Base("作り物の素体") }],
        });
        avatars.ShowConversionModeCommand.Execute(null);
        var pairs = avatars.ConversionPairs;
        await pairs.ReloadAsync();
        pairs.SelectedRow = Assert.Single(pairs.Rows);

        var movedToItem = false;
        ConversionPairListBox.Mimic(pairs);
        avatars.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AvatarsViewModel.SelectedConversion) && avatars.SelectedConversion is not null)
            {
                movedToItem = true;
            }
        };

        await pairs.ReloadAsync();
        Assert.Equal("アオイ → 作り物の素体（共通素体）", pairs.SelectedRow?.Text);

        await app.Store.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries =
            [
                new AvatarRegistryEntry { ItemId = "9800401", BoothName = "作り物のアバター「アオイ」", DisplayName = "アオイ", Category = "3Dキャラクター" },
                new AvatarRegistryEntry { ItemId = "9800402", BoothName = "作り物のアバター「モモ」", DisplayName = "モモ", Category = "3Dキャラクター" },
            ],
        });
        await pairs.ReloadAsync();
        pairs.FromText = "アオイ";
        pairs.ToText = "モモ";
        await pairs.AddAsync();
        Assert.Equal("アオイ → モモ", pairs.SelectedRow?.Text);

        await pairs.RemoveAsync(pairs.SelectedRow!);
        Assert.Equal("アオイ → 作り物の素体（共通素体）", pairs.SelectedRow?.Text);

        Assert.False(movedToItem);
        Assert.Null(avatars.SelectedConversion);
    });

    [Fact]
    public Task 組を選んで元へ移り_変換へ入り直すと同じ組を選んだまま() => TestApp.Run(async app =>
    {
        await app.Store.ConversionPairs.SaveAsync(new ConversionPairFile
        {
            Pairs = [new ConversionPair { From = ConversionEnd.Avatar("9800401"), To = ConversionEnd.Base("作り物の素体") }],
        });
        var avatars = await OpenAsync(app);
        avatars.ShowConversionModeCommand.Execute(null);
        var row = Assert.Single(avatars.ConversionPairs.Rows);
        avatars.ConversionPairs.SelectedRow = row;

        row.OpenFromCommand.Execute(null);
        Assert.True(avatars.IsAvatarMode);

        avatars.ShowConversionModeCommand.Execute(null);
        await app.SettleAsync();
        Assert.Equal("アオイ → 作り物の素体（共通素体）", avatars.ConversionPairs.SelectedRow?.Text);
        Assert.Null(avatars.SelectedConversion);
        Assert.True(avatars.ShowsConversionPairDetail);
    });

    /// <summary>
    /// 保存に失敗したら次の商品へ進まない（件16）。進むと、失敗の知らせを置いた商品から離れ、
    /// 決めていないのに決めたように見える。書き込みだけを止める（読むのは通る）ので、画面の読み直しも通る。
    /// </summary>
    [Fact]
    public Task 保存に失敗したら_次の商品へ進まず_失敗を言い_直ったらそのまま決められる() => TestApp.Run(async app =>
    {
        app.AllowLoggedFailures = true;
        var avatars = await OpenAsync(app);
        avatars.ShowConversionModeCommand.Execute(null);
        Assert.Equal("9900861", avatars.SelectedConversion!.ItemId);

        using (new System.IO.FileStream(app.Services.Paths.ItemFile("9900861"), System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read))
        {
            avatars.DecideSuggestedCommand.Execute(null);
            await UiThread.Until(() => avatars.ConversionEditor.Notice.HasText, "失敗が欄の下に出る");
        }

        await app.SettleAsync();
        Assert.True(avatars.ConversionEditor.Notice.IsWarning);
        Assert.Equal("9900861", avatars.SelectedConversion!.ItemId);
        Assert.Equal("決めていない", Row(avatars, "9900861").Group);
        Assert.False((await app.Store.Items.LoadAsync("9900861"))!.Local.Conversion!.Targets.Single().Confirmed);

        // 書き込みが通るようになれば、同じ商品でそのまま決められ、次へ進む
        avatars.DecideSuggestedCommand.Execute(null);
        await app.SettleAsync();
        Assert.Equal("決めた", Row(avatars, "9900861").Group);
        Assert.Equal("9900864", avatars.SelectedConversion!.ItemId);
    });

    [Fact]
    public Task プロファイルではないにするの保存に失敗したら_次の商品へ進まない() => TestApp.Run(async app =>
    {
        app.AllowLoggedFailures = true;
        var avatars = await OpenAsync(app);
        avatars.ShowConversionModeCommand.Execute(null);
        avatars.SelectedConversion = Row(avatars, "9900864");

        using (new System.IO.FileStream(app.Services.Paths.ItemFile("9900864"), System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read))
        {
            avatars.MarkNotProfileCommand.Execute(null);
            await UiThread.Until(() => avatars.ConversionEditor.Notice.HasText, "失敗が欄の下に出る");
        }

        await app.SettleAsync();
        Assert.Equal("9900864", avatars.SelectedConversion!.ItemId);
        Assert.Equal("決めていない", Row(avatars, "9900864").Group);
    });

    /// <summary>保存を待つ間に人が別の商品を選んでいたら、書き終えても次へ動かさない（人の選びを尊重する）。</summary>
    [Fact]
    public Task 保存を待つ間に別の商品を選び直したら_書き終えても動かさない() => TestApp.Run(async app =>
    {
        var avatars = await OpenAsync(app);
        avatars.ShowConversionModeCommand.Execute(null);
        Assert.Equal("9900861", avatars.SelectedConversion!.ItemId);
        var other = Row(avatars, "9900862");

        // 書いた直後（置き場の Written）に、人が別の商品を選んだ状態にする。画面の更新は画面のスレッドへ回す
        void Reselect(string id)
        {
            if (id == "9900861")
            {
                // 書き終えの続きより前に必ず選び直す（後から回すと順が入れ替わり、守りが無くても通ってしまう）
                var dispatcher = System.Windows.Application.Current.Dispatcher;
                if (dispatcher.CheckAccess())
                {
                    avatars.SelectedConversion = other;
                }
                else
                {
                    dispatcher.Invoke(() => avatars.SelectedConversion = other);
                }
            }
        }

        app.Store.Items.Written += Reselect;
        try
        {
            avatars.DecideSuggestedCommand.Execute(null);
            await UiThread.Until(() => Row(avatars, "9900861").Group == "決めた", "決めた群へ移る");
            await app.SettleAsync();
        }
        finally
        {
            app.Store.Items.Written -= Reselect;
        }

        Assert.Equal("9900862", avatars.SelectedConversion!.ItemId);
    });

    /// <summary>
    /// 推した理由の FBX の索引は、選ぶたびに全部のアバターの中身の控えを画面のスレッドで読み直していた（2026-11-13 の Codex の点検の件3）。
    /// 一覧を作る裏で1回読み、選び直しでは読まない。
    /// </summary>
    [Fact]
    public Task 選び直しても_アバターの中身の控えを読み直さない() => TestApp.Run(async app =>
    {
        const string avatarHash = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
        new UnityPackagePathStore(app.Services.Paths).Add(avatarHash, "Avatar.unitypackage",
            [new UnityPackageAsset("00000000000000000000000000000009", "Assets/Fake/Aoi/Aoi.fbx")]);
        var avatar = Make.Item("9800401", "作り物のアバター「アオイ」");
        await app.AddItemAsync(avatar with
        {
            Local = avatar.Local with
            {
                LocalFiles =
                [
                    new LocalFileRecord
                    {
                        Hash = avatarHash,
                        Paths = [@"D:\fake\9800401.zip"],
                        SizeBytes = 1,
                        UnityPackages = [new UnityPackageSummary { Entry = "Avatar.unitypackage", Roots = ["Assets/Fake"] }],
                    },
                ],
            },
        });

        // まだ何も選んでいない（変換の見方に切り替える前）うちに、一覧を作る裏で読んである
        var avatars = await OpenAsync(app);
        Assert.Null(avatars.SelectedConversion);
        Assert.True(app.Services.Conversion.FbxLoads >= 1, "一覧を作る裏で先に読む");

        avatars.ShowConversionModeCommand.Execute(null);
        await app.SettleAsync();
        var loads = app.Services.Conversion.FbxLoads;

        avatars.SelectedConversion = Row(avatars, "9900862");
        avatars.SelectedConversion = Row(avatars, "9900864");
        avatars.SelectedConversion = Row(avatars, "9900861");

        Assert.Equal(loads, app.Services.Conversion.FbxLoads);
    });
}

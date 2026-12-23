using System.Windows;
using System.Windows.Controls;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;

namespace ViewShot;

/// <summary>
/// 確かめ：改変の複製。詳細の上の帯の「複製」（削除の左）と、左の一覧の改変の行の右クリック「複製」。
/// 台ではメニューを開けないので、宛先だけ手で渡して項目・命令・吹き出しを調べる。複製の中身・名前の窓は App の試験で見る
/// </summary>
internal static partial class Scenes
{
    private static IEnumerable<Scene> ModificationDuplicateScenes =>
    [
        new Scene("modification-duplicate", "改変の画面：詳細の上の帯に「複製」が削除の左に並ぶ。左の一覧の改変の行の右クリックにも「複製」", async context =>
        {
            await SeedModificationsAsync(context);
            var main = await context.StartAsync();
            main.ShowModifications(ModificationHubLevel.Modification);
            var root = context.MainWindow();
            await context.PresentAsync(root);

            var hub = context.Screen<ModificationHubViewModel>();
            await SceneContext.UntilAsync(() => hub.Lines.OfType<HubModLine>().Any(), "一覧が並ぶ");
            var record = hub.Lines.OfType<HubModLine>().First().Row.Record;
            hub.ShowModificationCommand.Execute(record);
            await SceneContext.UntilAsync(() => hub.Detail is ModificationViewModel, "右に詳細が開く");
            await context.SettleAsync();

            var detail = (ModificationViewModel)hub.Detail!;
            var button = Look.All<Button>(root).FirstOrDefault(entry =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(entry) == "ModificationDuplicate")
                ?? throw new InvalidOperationException("帯の「複製」のボタンがありません。");
            if (!ReferenceEquals(button.Command, detail.DuplicateCommand) || (string?)button.Content != "複製…")
            {
                throw new InvalidOperationException("帯の「複製」の命令が違います。");
            }

            var border = Look.All<Border>(root).FirstOrDefault(entry => entry.ContextMenu is not null && entry.DataContext is HubModificationRow)
                ?? throw new InvalidOperationException("改変の行に右クリックのメニューがありません。");
            var menu = border.ContextMenu!;
            menu.PlacementTarget = border;
            var items = menu.Items.OfType<MenuItem>().ToList();
            if (items.Count != 2 || (string)items[0].Header != "複製…" || !items[0].IsEnabled
                || !ReferenceEquals(items[0].Command, hub.DuplicateModificationCommand))
            {
                throw new InvalidOperationException("行の右クリックの項目が違います。");
            }

            Console.WriteLine("  行の右クリック：複製…（押せる）・削除…／帯のボタン：複製…");
            return new Shot(root);
        })
        {
            Width = 1280,
            Height = 700,
        },

        // 新しい改変の窓：名前を聞くだけ（改変とは何かの説明は出さない）
        new Scene("modification-new-dialog", "新しい改変の窓：名前を聞くだけの形", async context =>
        {
            await context.StartAsync();
            return new Shot(SceneContext.Unwrap(new ModificationNameDialog(new ModificationNameDialogViewModel(
                ModificationNameDialogViewModel.Purpose.Create, "作り物のアバター", string.Empty, []))));
        })
        {
            Width = null,
            Height = null,
        },

        // 複製の窓：名前の欄の下に「複製先のアバター」。既定は複製元のアバターを選んだ形
        new Scene("modification-duplicate-dialog", "改変の複製の窓：名前（元の名前・同じ名前の知らせ）と、複製先のアバター（既定は複製元）", context => DuplicateDialogAsync(context, retype: false))
        {
            Width = null,
            Height = null,
        },

        new Scene("modification-duplicate-dialog-unpicked", "改変の複製の窓：複製先のアバターの欄を打ち直して選んでいない間（案内が出て、複製を押せない）", context => DuplicateDialogAsync(context, retype: true))
        {
            Width = null,
            Height = null,
        },

        // 改変のアバターの変更：詳細の右の列のアバターの欄に「変更…」。右の列が細い（最小 320）幅でも名前と並ぶか
        new Scene("modification-change-avatar", "改変の画面：詳細の右の列のアバターの欄に「変更…」（名前の右）", async context =>
        {
            await SeedModificationsAsync(context);
            var main = await context.StartAsync();
            main.ShowModifications(ModificationHubLevel.Modification);
            var root = context.MainWindow();
            await context.PresentAsync(root);

            var hub = context.Screen<ModificationHubViewModel>();
            await SceneContext.UntilAsync(() => hub.Lines.OfType<HubModLine>().Any(), "一覧が並ぶ");
            hub.ShowModificationCommand.Execute(hub.Lines.OfType<HubModLine>().First().Row.Record);
            await SceneContext.UntilAsync(() => hub.Detail is ModificationViewModel, "右に詳細が開く");
            await context.SettleAsync();

            var detail = (ModificationViewModel)hub.Detail!;
            var button = Look.All<Button>(root).FirstOrDefault(entry =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(entry) == "ModificationChangeAvatar")
                ?? throw new InvalidOperationException("アバターの欄の「変更…」のボタンがありません。");
            if (!ReferenceEquals(button.Command, detail.ReassignAvatarCommand) || !button.IsVisible)
            {
                throw new InvalidOperationException("アバターの欄の「変更…」の命令が違うか、見えていません。");
            }

            return new Shot(root);
        })
        {
            Width = 1280,
            Height = 700,
        },

        new Scene("modification-change-avatar-dialog", "改変のアバターを変える窓：変更先を選び、blueprint ID を残すかを聞く（既定は残す）", context => ChangeAvatarDialogAsync(context, blueprint: true))
        {
            Width = null,
            Height = null,
        },

        new Scene("modification-change-avatar-dialog-plain", "改変のアバターを変える窓：blueprint ID が無い改変（聞かない）・まだ選んでいない", context => ChangeAvatarDialogAsync(context, blueprint: false))
        {
            Width = null,
            Height = null,
        },
    ];

    private static async Task<Shot> ChangeAvatarDialogAsync(SceneContext context, bool blueprint)
    {
        await SeedModificationsAsync(context);
        await context.Fake.ItemAsync("9900203", "作り物のアバター「ソラ」", record => record with
        {
            Booth = record.Booth with { Category = new Chmonos.Core.Models.BoothCategory { Id = 208, Name = "3Dキャラクター", ParentName = "3Dモデル" } },
        });
        await context.Seed.Avatars.UpdateAsync(registry => new Chmonos.Core.Models.AvatarRegistry
        {
            DetectedAt = registry.DetectedAt,
            DetectionRevision = registry.DetectionRevision,
            Entries = [.. registry.Entries, new Chmonos.Core.Models.AvatarRegistryEntry { ItemId = "9900203", DisplayName = "ソラ", AvatarOverride = true }],
        });
        await context.StartAsync();

        var services = context.Services;
        var source = (await services.Modifications.LoadAllAsync()).Modifications.First(record => record.Name == "夏の普段着");
        if (blueprint)
        {
            source = source with { BlueprintId = "avtr_00000000-0000-0000-0000-000000000001" };
        }

        var avatars = AvatarChoices.Build(services, null, await ModificationPicking.LoadOwnedItemsAsync(services), () => new Chmonos.App.Services.ThumbnailLoader(64));
        var model = new ModificationAvatarDialogViewModel(source, avatars);
        if (blueprint)
        {
            model.PickAvatar("ソラ");
        }

        Console.WriteLine($"  変更先：{model.AvatarQuery}（押せる：{model.CanCommit}・blueprint を聞く：{model.HasBlueprint}・元の行が外れる：{model.DropsOwnAvatarRow}）");
        var window = new ModificationAvatarDialog(model);
        return new Shot(SceneContext.Unwrap(window));
    }

    private static async Task<Shot> DuplicateDialogAsync(SceneContext context, bool retype)
    {
        await SeedModificationsAsync(context);
        await context.Fake.ItemAsync("9900203", "作り物のアバター「ソラ」", record => record with
        {
            Booth = record.Booth with { Category = new Chmonos.Core.Models.BoothCategory { Id = 208, Name = "3Dキャラクター", ParentName = "3Dモデル" } },
        });
        await context.Seed.Avatars.UpdateAsync(registry => new Chmonos.Core.Models.AvatarRegistry
        {
            DetectedAt = registry.DetectedAt,
            DetectionRevision = registry.DetectionRevision,
            Entries = [.. registry.Entries, new Chmonos.Core.Models.AvatarRegistryEntry { ItemId = "9900203", DisplayName = "ソラ", AvatarOverride = true }],
        });
        await context.StartAsync();

        var services = context.Services;
        var source = (await services.Modifications.LoadAllAsync()).Modifications.First(record => record.Name == "夏の普段着");
        var avatars = AvatarChoices.Build(services, null, await ModificationPicking.LoadOwnedItemsAsync(services), () => new Chmonos.App.Services.ThumbnailLoader(64));
        var taken = (await services.Modifications.LoadForAvatarAsync(source.AvatarItemId)).Select(record => record.Name).ToList();
        var model = ModificationNameDialogViewModel.ForDuplicate(source, avatars.NameOfId(source.AvatarItemId), avatars, id => id == source.AvatarItemId ? taken : []);
        if (retype)
        {
            model.AvatarQuery = "ソ";
        }

        Console.WriteLine($"  複製先：{model.AvatarQuery}（選んでいる：{model.HasAvatar}・押せる：{model.CanCommit}・同じ名前：{model.IsTaken}）");
        var window = new ModificationNameDialog(model);
        return new Shot(SceneContext.Unwrap(window));
    }
}

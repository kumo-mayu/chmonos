using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.App.Tests;

/// <summary>
/// 改変のアバターの変更（U9・ユーザ判断 2026-12-01「右側ビューのアバターの箇所に変更ボタン」「blueprint IDは聞き、写真はそのままで良い」）。
/// ID・写真・紐付け・控えはそのまま。元のアバターの商品の行と行の「確認した」は外す（複製と同じ）。blueprint ID は窓で聞き、既定は残す。
/// 保存した検索と今の検索の条件「改変」は、前のアバターの下から新しいアバターの下へ移す
/// </summary>
public class ModificationAvatarChangeTests
{
    private const string Avatar = "9900001";
    private const string Other = "9900005";

    private static async Task<(ModificationHubViewModel Hub, ModificationRecord Source, MainViewModel Main)> OpenAsync(TestApp app, string? blueprint = "avtr_00000000-0000-0000-0000-000000000001")
    {
        await app.AddItemAsync(Make.Item(Avatar, "作り物のアバター"));
        await app.AddItemAsync(Make.Item("9900002", "作り物の衣装"));
        await app.AddItemAsync(Make.Item(Other, "作り物の別アバター"));
        await app.Store.Avatars.UpdateAsync(registry => new AvatarRegistry
        {
            DetectedAt = registry.DetectedAt,
            DetectionRevision = registry.DetectionRevision,
            Entries =
            [
                .. registry.Entries,
                new AvatarRegistryEntry { ItemId = Avatar, BoothName = "作り物のアバター", AvatarOverride = true },
                new AvatarRegistryEntry { ItemId = Other, BoothName = "作り物の別アバター", AvatarOverride = true },
            ],
        });
        var main = await app.StartAsync();
        var created = Assert.IsType<CommandResult.ModificationCreated>(
            await app.Services.Commands.ExecuteAsync(new UiCommand.CreateModification(Avatar, "夏の改変")));
        var id = created.Record.Id;
        await app.Services.Commands.ExecuteAsync(new UiCommand.AddModificationMember(id, new ModificationMember { ItemId = Avatar }));
        await app.Services.Commands.ExecuteAsync(new UiCommand.AddModificationMember(id, new ModificationMember { ItemId = "9900002" }));
        // 外した行：元のアバターの商品の行は外した印でも外し、ほかの商品の外した行は残す（同じ改変の中での判断なので持ち越す）
        await app.Services.Commands.ExecuteAsync(new UiCommand.AddModificationMember(id, new ModificationMember { ItemId = "9900002", Detached = true }));
        await app.Services.Commands.ExecuteAsync(new UiCommand.AddModificationMember(id, new ModificationMember { ItemId = Avatar, Detached = true }));
        await app.Services.Commands.ExecuteAsync(new UiCommand.CheckModificationUpdate(id, "9900002"));
        await app.Services.Commands.ExecuteAsync(new UiCommand.SetModificationMemo(id, "靴は最後"));
        await app.Services.Commands.ExecuteAsync(new UiCommand.SetModificationProject(id, @"D:\unity\作り物"));
        if (blueprint is not null)
        {
            await app.Services.Commands.ExecuteAsync(new UiCommand.SetModificationBlueprintId(id, blueprint));
        }

        var hub = new ModificationHubViewModel(app.Services, main, main.Thumbnails, ModificationHubLevel.Modification);
        await UiThread.Until(() => hub.EmptyText != "読み込んでいます…", "改変の画面の読み込みが済む");
        var source = (await app.Services.Modifications.LoadAsync(id))!;
        hub.ShowModificationCommand.Execute(source);
        return (hub, source, main);
    }

    private static void PickOther(TestApp app, bool keepBlueprint = true) => app.ChangeModificationAvatar = model =>
    {
        model.PickAvatar("作り物の別アバター");
        model.KeepBlueprint = keepBlueprint;
        return true;
    };

    [Fact]
    public Task 詳細のボタンで変えると_IDとメモと紐付けとほかの外した行は残し_元のアバターの行と確認した日時を外す() => TestApp.Run(async app =>
    {
        var (hub, source, _) = await OpenAsync(app);
        PickOther(app);
        var detail = Assert.IsType<ModificationViewModel>(hub.Detail);

        detail.ReassignAvatarCommand.Execute(null);
        await UiThread.Until(() => hub.Detail is ModificationViewModel { Record.AvatarItemId: Other }, "変えた改変が右に開き直る");

        var saved = (await app.Services.Modifications.LoadAsync(source.Id))!;
        Assert.Equal(source.Id, saved.Id);
        Assert.Equal(Other, saved.AvatarItemId);
        Assert.Equal("夏の改変", saved.Name);
        Assert.Equal("靴は最後", saved.Memo);
        Assert.Equal(source.UnityProject, saved.UnityProject);
        Assert.Equal([("9900002", false), ("9900002", true)], saved.Members.Select(row => (row.ItemId, row.Detached)));
        var member = saved.Members[0];
        Assert.Equal("9900002", member.ItemId);
        Assert.Null(member.UpdateCheckedAt);

        // 既定は blueprint ID を残す
        Assert.Equal(source.BlueprintId, saved.BlueprintId);

        // 左の一覧も新しいアバターの下へ
        Assert.Empty(await app.Services.Modifications.LoadForAvatarAsync(Avatar));
        Assert.Equal(source.Images, saved.Images);

        // できたことは言わない（右に開き直した改変に出る）
        Assert.DoesNotContain("アバター", hub.Status, StringComparison.Ordinal);
    });

    [Fact]
    public Task 窓では今のアバターを選んでも押せず_blueprint_IDがあるときだけ聞き_外すと答えたら外す() => TestApp.Run(async app =>
    {
        var (hub, source, _) = await OpenAsync(app);
        app.ChangeModificationAvatar = model =>
        {
            Assert.True(model.HasBlueprint);
            Assert.True(model.KeepBlueprint);
            Assert.True(model.DropsOwnAvatarRow);
            Assert.False(model.CanCommit);
            Assert.Equal("変更先のアバターを候補から選ぶと押せます。", model.CommitHint);

            model.PickAvatar("作り物のアバター");
            Assert.True(model.IsSameAvatar);
            Assert.Equal("今のアバターと同じです。別のアバターを選ぶと押せます。", model.CommitHint);
            Assert.False(model.CanCommit);

            model.AvatarQuery = string.Empty;
            model.PickAvatar("作り物の別アバター");
            Assert.True(model.CanCommit);
            Assert.Equal(string.Empty, model.CommitHint);
            model.KeepBlueprint = false;
            Assert.True(model.ClearBlueprint);
            Assert.False(model.IsReversible);
            Assert.EndsWith("外れたものは、戻しても元に戻りません。", model.Note, StringComparison.Ordinal);
            return true;
        };

        await hub.ChangeModificationAvatarAsync(source.Id);

        Assert.Single(app.ModificationAvatarDialogs);
        var saved = (await app.Services.Modifications.LoadAsync(source.Id))!;
        Assert.Equal(Other, saved.AvatarItemId);
        Assert.Null(saved.BlueprintId);
    });

    [Fact]
    public Task blueprint_IDが無い改変では聞かない() => TestApp.Run(async app =>
    {
        var (hub, source, _) = await OpenAsync(app, blueprint: null);
        PickOther(app, keepBlueprint: false);

        await hub.ChangeModificationAvatarAsync(source.Id);

        var asked = Assert.Single(app.ModificationAvatarDialogs);
        Assert.False(asked.HasBlueprint);
        Assert.False(asked.ClearBlueprint);
        Assert.Equal(Other, (await app.Services.Modifications.LoadAsync(source.Id))!.AvatarItemId);
    });

    [Fact]
    public Task 窓でキャンセルしたら何も書かない() => TestApp.Run(async app =>
    {
        var (hub, source, _) = await OpenAsync(app);

        await hub.ChangeModificationAvatarAsync(source.Id);

        Assert.Single(app.ModificationAvatarDialogs);
        Assert.Equal(source, await app.Services.Modifications.LoadAsync(source.Id));
    });

    [Fact]
    public Task 保存した検索と今の検索の条件の_前のアバターの下のこの改変を新しいアバターの下へ移す() => TestApp.Run(async app =>
    {
        var (hub, source, main) = await OpenAsync(app);
        var keep = Assert.IsType<CommandResult.ModificationCreated>(
            await app.Services.Commands.ExecuteAsync(new UiCommand.CreateModification(Avatar, "冬の改変"))).Record;
        SearchHistoryEntry Saved(string name, params ModificationCondition[] conditions) => new()
        {
            Name = name,
            Modules = [new SearchModuleState { Kind = nameof(SearchModuleKind.Modification), Enabled = true, Modifications = conditions }],
        };
        await app.Services.Commands.ExecuteAsync(new UiCommand.ChangeSavedSearches(_ => new SavedSearchList
        {
            Entries =
            [
                Saved("この改変だけ", new ModificationCondition { Avatar = Avatar, Modifications = [source.Id] }),
                Saved("ほかの改変と", new ModificationCondition { Avatar = Avatar, Modifications = [keep.Id, source.Id], MatchAll = true }),
                Saved("関係ない", new ModificationCondition { Avatar = Avatar, Modifications = [keep.Id] }),
            ],
        }));
        var condition = Assert.IsType<ModificationModule>(SearchModules.Add(main.Search, SearchModuleKind.Modification));
        condition.Load(new SearchModuleState
        {
            Kind = nameof(SearchModuleKind.Modification),
            Enabled = true,
            Modifications = [new ModificationCondition { Avatar = Avatar, Modifications = [source.Id] }],
        });
        PickOther(app);

        await hub.ChangeModificationAvatarAsync(source.Id);

        var entries = app.Services.Store.SavedSearches.Load().Entries;
        ModificationCondition[] Of(string name) => [.. entries.Single(entry => entry.Name == name).Modules.Single().Modifications];

        var only = Assert.Single(Of("この改変だけ"));
        Assert.Equal(Other, only.Avatar);
        Assert.Equal([source.Id], only.Modifications);

        // 残りの改変は前のアバターの枠に残し、移した改変は新しいアバターの枠へ
        var mixed = Of("ほかの改変と");
        Assert.Equal(2, mixed.Length);
        Assert.Equal(Avatar, mixed[0].Avatar);
        Assert.Equal([keep.Id], mixed[0].Modifications);
        Assert.Equal(Other, mixed[1].Avatar);
        Assert.Equal([source.Id], mixed[1].Modifications);

        Assert.Equal([keep.Id], Assert.Single(Of("関係ない")).Modifications);

        var row = Assert.Single(condition.Rows);
        Assert.Equal(Other, row.Avatar);
        Assert.Equal([source.Id], row.Chips.Select(chip => chip.Key));
    });

    [Fact]
    public void 新しいアバターの枠が既にあれば_改変を選んでいる枠には足し_どれかの枠には足さない()
    {
        static SearchModuleState Module(params ModificationCondition[] conditions)
            => new() { Kind = nameof(SearchModuleKind.Modification), Modifications = conditions };

        var picked = SavedSearches.MoveModification(
            Module(
                new ModificationCondition { Avatar = Other, Modifications = ["mod-0000b001"] },
                new ModificationCondition { Avatar = Avatar, Modifications = ["mod-0000a001"] }),
            "mod-0000a001", Avatar, Other);
        var merged = Assert.Single(picked.Modifications);
        Assert.Equal(Other, merged.Avatar);
        Assert.Equal(["mod-0000b001", "mod-0000a001"], merged.Modifications);

        var any = SavedSearches.MoveModification(
            Module(
                new ModificationCondition { Avatar = Other },
                new ModificationCondition { Avatar = Avatar, Modifications = ["mod-0000a001"] }),
            "mod-0000a001", Avatar, Other);
        Assert.Empty(Assert.Single(any.Modifications).Modifications);

        // 当たらなければ同じ物を返す（書き換えた数を参照で数える）
        var untouched = Module(new ModificationCondition { Avatar = Avatar, Modifications = ["mod-0000c001"] });
        Assert.Same(untouched, SavedSearches.MoveModification(untouched, "mod-0000a001", Avatar, Other));
    }
}

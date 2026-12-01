using System.Windows.Controls;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;

namespace ViewShot;

/// <summary>
/// 改変の「使ったもの」を逆の順で見せた所（メモ26-①）と、手で足すときに使ったファイルを選ぶ窓（メモ26-②）。
/// </summary>
internal static partial class Scenes
{
    private static IEnumerable<Scene> ModificationMembers =>
    [
        new Scene("modification-members-reversed", "改変の詳細：使ったものを逆の順で見せた所（見出しの右の切り替え・番号は入れた順のまま・説明の文）", async context =>
        {
            var selected = await SeedMemberOrderAsync(context);
            var main = await context.StartAsync();
            main.ShowModifications(
                ModificationHubLevel.Modification,
                new ModificationHubSelection(ModificationHubSelectionKind.Modification, selected));
            await UntilHubLoadedAsync(main);
            var root = context.MainWindow();
            await context.PresentAsync(root);

            await UntilModificationShownAsync(context, root);
            var detail = (ModificationViewModel)Look.View<ModificationView>(root)!.DataContext;
            await SceneContext.UntilAsync(() => detail.Members.Count == 3, "使ったものが並ぶ");
            detail.ShowReverseOrderCommand.Execute(null);
            await context.SettleAsync();

            return new Shot(root);
        })
        {
            Width = 1280,
            Height = 1500,
        },

        new Scene("pick-member-files-dialog", "使ったものを名前で足す窓：zip の中に unitypackage が2つある商品（最初は何も選ばない）", context =>
        {
            var model = new MemberFilePickViewModel([TwoPackageItem("9900401", "作り物の衣装セット")]);
            var window = new PickMemberFilesDialog(model, "使ったものを追加", "「作り物の衣装セット」をこの改変に追加します。");
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        new Scene("modification-member-repick", "改変の詳細：選び直しは「Unity ▾」の中（字の隣のボタンは無い）・操作は「移動 ▾」「Unity ▾」「更新 ▾」「外す」の1行・外した行にも「Unity ▾」（カード）", async context =>
            await RepickDetailShotAsync(context, list: false))
        {
            Width = 1280,
            Height = 1500,
        },

        new Scene("modification-member-repick-list", "改変の詳細：選び直しは「Unity ▾」の中・新しい版の札と「更新 ▾」・外した行にも「Unity ▾」（リスト。操作の列の幅に収まるか）", async context =>
            await RepickDetailShotAsync(context, list: true))
        {
            Width = 1280,
            Height = 1500,
        },

        new Scene("modification-members-grouped", "改変の詳細：1商品1欄（衣装の2つのファイルが1つの欄に並ぶ・番号は送る順・欄と欄の中の「移動 ▾」・外した行）（カード）", async context =>
            await RepickDetailShotAsync(context, list: false, grouped: true))
        {
            Width = 1280,
            Height = 1500,
        },

        new Scene("modification-members-selected-cards", "改変の詳細：カードを2枚選んだ所（乗せなくても選んだ印が見える・選んでいないカードには出ない）", async context =>
            await RepickDetailShotAsync(context, list: false, grouped: true, selectCards: true))
        {
            Width = 1280,
            Height = 1500,
        },

        new Scene("modification-members-grouped-list", "改変の詳細：1商品1欄（1行＝1商品・名前の下にファイルと操作・操作の列は欄の「移動 ▾」）（リスト）", async context =>
            await RepickDetailShotAsync(context, list: true, grouped: true))
        {
            Width = 1280,
            Height = 1500,
        },

        new Scene("repick-member-files-dialog","使ったファイルを選び直す窓：記録した版の zip が手元に無い（一覧の上の1行・今の記録のまま・欄を1つ足して選んだ所）", context =>
        {
            var item = TwoPackageItem("9900401", "作り物の衣装セット");
            var member = new ModificationMember
            {
                ItemId = item.Id,
                FileHash = Fake.FileRecord(@"D:\作り物\costume_full_v1.0.zip").Hash,
                Package = "Costume/Costume_Body.unitypackage",
            };
            var model = MemberFilePickViewModel.ForRepick(member, item.DisplayName, item);
            var choice = model.Choices[0];
            choice.AddSlot()!.Selected = choice.Options.Single(option => option.Label == "Costume_Body.unitypackage");
            var window = new PickMemberFilesDialog(model, MemberFileRepick.Title, $"「{item.DisplayName}」で使ったファイルを選びます。", repick: true);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        // ユーザ指示 2026-11-12「二つまでしか選べないのは変」：欄を選べる物の数まで足した所。それ以上は「＋ ファイルを追加」が押せない
        new Scene("repick-member-files-dialog-full", "使ったファイルを選び直す窓：欄を選べる物の数（3つ）まで足した所（「＋ ファイルを追加」は押せない）", context =>
        {
            var item = FileItem("9900402", "作り物の衣装セット",
                Fake.FileRecord(@"D:\作り物\costume_full_v1.2.zip") with
                {
                    Contents = ["Costume/Costume_Dependency.unitypackage", "Costume/Costume_Body.unitypackage", "Costume/Costume_Option.unitypackage"],
                });
            var member = new ModificationMember
            {
                ItemId = item.Id,
                FileHash = item.Local.LocalFiles[0].Hash,
                Package = "Costume/Costume_Dependency.unitypackage",
            };
            var model = MemberFilePickViewModel.ForRepick(member, item.DisplayName, item);
            var choice = model.Choices[0];
            choice.AddSlot()!.Selected = choice.Options.Single(option => option.Label == "Costume_Body.unitypackage");
            choice.AddSlot()!.Selected = choice.Options.Single(option => option.Label == "Costume_Option.unitypackage");
            var window = new PickMemberFilesDialog(model, MemberFileRepick.Title, $"「{item.DisplayName}」で使ったファイルを選びます。", repick: true);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        new Scene("pick-modification-files-dialog", "改変に追加の窓：選んだ3件をまとめて足す（商品ごとの使ったファイル・1つだけの商品は選んである）", context =>
        {
            var items = new[]
            {
                TwoPackageItem("9900401", "作り物の衣装セット"),
                OnePackageItem("9900402", "作り物のシェーダー"),
                OnePackageItem("9900403", "作り物のとても長い名前の髪型セット：ロングとショートと三つ編みの3種"),
            };
            var files = new MemberFilePickViewModel(items);
            var model = new PickModificationDialogViewModel(
                "改変に追加",
                $"選んだ {items.Length} 件を改変に追加します。",
                ModificationPicking.FilesContextText(files, string.Empty),
                [],
                [],
                _ => null)
            {
                ExistingLabel = "今ある改変に追加",
                CommitLabel = "追加",
                EmptyText = "改変がまだありません。新しく作って、そこに追加できます。",
                Files = files,
            };
            var window = new PickModificationDialog(model);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        // メモ41：今ある改変を探す欄。「作り物」で、プロジェクト名・アバター名に当たった行は何で当たったかが出る
        new Scene("pick-modification-search-dialog", "改変に追加の窓：今ある改変を探す欄（「作り物」で絞った所。アバター・プロジェクトで当たった理由が行に出る）", context =>
        {
            static PickModificationRowViewModel Row(string id, string avatar, string name, string? project, int members) => new()
            {
                Record = new ModificationRecord
                {
                    Id = id,
                    AvatarItemId = "9900001",
                    Name = name,
                    UnityProject = project,
                    Members = [.. Enumerable.Range(0, members).Select(index => new ModificationMember { ItemId = $"99001{index:00}" })],
                },
                AvatarText = avatar,
                ProjectName = Chmonos.Core.Models.DisplayText.FolderName(project),
            };

            var model = new PickModificationDialogViewModel(
                "改変に追加",
                "「作り物の衣装」を改変に追加します。",
                string.Empty,
                [
                    Row("mod-1", "作り物のアバター「ミナト」", "普段着", @"D:\Unity\作り物プロジェクト", 3),
                    Row("mod-2", "作り物のアバター「ミナト」", "制服", null, 0),
                    Row("mod-3", "別のアバター", "作り物の水着", @"D:\Unity\Sandbox", 1),
                    Row("mod-4", "別のアバター", "冬服", @"D:\Unity\作り物プロジェクト", 2),
                ],
                [],
                _ => null)
            {
                ExistingLabel = "今ある改変に追加",
                CommitLabel = "追加",
                EmptyText = "改変がまだありません。",
                FilterText = "作り物",
            };
            var window = new PickModificationDialog(model);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },

        new Scene("pick-modification-multi-dialog", "改変に追加して送るの窓：改変を2つ選んだ所（送り先を揃えるので、紐付けたプロジェクトが違う改変は薄く押せない・選んでいる改変の行）", context =>
        {
            static PickModificationRowViewModel Row(string id, string avatar, string name, string? project, int members) => new()
            {
                Record = new ModificationRecord
                {
                    Id = id,
                    AvatarItemId = "9900001",
                    Name = name,
                    UnityProject = project,
                    Members = [.. Enumerable.Range(0, members).Select(index => new ModificationMember { ItemId = $"99001{index:00}" })],
                },
                AvatarText = avatar,
                ProjectName = Chmonos.Core.Models.DisplayText.FolderName(project),
                ProjectKey = Chmonos.Core.Services.UnityProjectPath.Normalize(project) ?? string.Empty,
            };

            var model = new PickModificationDialogViewModel(
                "改変に追加して送る",
                "「作り物の衣装.unitypackage」を送って、改変に追加します。",
                "送り先：Unityの「作り物の撮影用」。すべての改変から選べます。",
                [
                    Row("mod-1", "作り物のアバター「ミナト」", "普段着", @"D:\Unity\作り物プロジェクト", 3),
                    Row("mod-2", "作り物のアバター「ミナト」", "制服", null, 0),
                    Row("mod-3", "別のアバター", "作り物の水着", @"D:\Unity\Sandbox", 1),
                    Row("mod-4", "別のアバター", "冬服", @"D:\Unity\作り物プロジェクト", 2),
                ],
                [],
                _ => null)
            {
                ExistingLabel = "このプロジェクトの改変に追加",
                CommitLabel = "追加して送る",
                EmptyText = "改変がまだありません。",
                RequireSameProject = true,

                // 行の「複製…」を出す（描くだけなので、押しても何も作らない）
                Duplicator = _ => Task.FromResult<ModificationRecord?>(null),
                RowFactory = record => Row(record.Id, string.Empty, record.Name, record.UnityProject, 0),
            };
            model.PickCommand.Execute(model.Rows[0]);
            model.PickCommand.Execute(model.Rows[3]);
            var window = new PickModificationDialog(model);
            return Task.FromResult(new Shot(SceneContext.Unwrap(window)));
        })
        {
            Width = null,
            Height = null,
        },
    ];

    private static ItemRecord TwoPackageItem(string id, string name) => FileItem(id, name,
        Fake.FileRecord(@"D:\作り物\costume_full_v1.2.zip") with { Contents = ["Costume/Costume_Body.unitypackage", "Costume/Costume_Option.unitypackage"] });

    private static ItemRecord OnePackageItem(string id, string name) => FileItem(id, name,
        Fake.FileRecord($@"D:\作り物\{id}.zip") with { Contents = [$"{id}.unitypackage"] });

    private static ItemRecord FileItem(string id, string name, LocalFileRecord file) => new()
    {
        Id = id,
        Booth = new BoothBlock { Name = name },
        Local = new LocalBlock { LocalFiles = [file] },
    };

    /// <summary>
    /// 選び直しの入口（ユーザ指示 2026-11-11）。衣装は古い版の zip を記録していて、新しい版の zip が手元に来ている（新しい版の札と「更新 ▾」が出る）
    /// </summary>
    /// <param name="grouped">衣装の2つ目のファイル（新しい版）の行を最後に足す。1商品1欄で、離れた同じ商品の行が1つの欄にまとまるかを見る（ユーザ判断 2026-11-20）。</param>
    private static async Task<Shot> RepickDetailShotAsync(SceneContext context, bool list, bool grouped = false, bool selectCards = false)
    {
        var avatar = await context.Fake.ItemAsync("9900201", "作り物のアバター「ミナト」", record => record with
        {
            Local = record.Local with { LocalFiles = [Fake.FileRecord(Fake.Zip(@"ライブラリ\minato_v1.0.zip", "minato.unitypackage"))] },
        });
        var shader = await context.Fake.ItemAsync("9900211", "作り物のシェーダー", record => record with
        {
            Local = record.Local with { LocalFiles = [Fake.FileRecord(Fake.Zip(@"ライブラリ\shader_v2.zip", "shader.unitypackage"))] },
        });
        var oldZip = Fake.FileRecord(Fake.Zip(@"ライブラリ\costume_full_v1.2.zip", "costume.unitypackage"));
        var newZip = Fake.FileRecord(Fake.Zip(@"ライブラリ\costume_full_v1.3.zip", "costume.unitypackage"));
        var costume = await context.Fake.ItemAsync("9900212", "作り物の衣装セット", record => record with
        {
            Local = record.Local with
            {
                LocalFiles = [oldZip, newZip],
                ContentUpdate = new ContentUpdate { FoundAt = DateTimeOffset.Now.AddDays(-1), FilesBefore = [oldZip.Hash] },
            },
        });

        // 外した行も選び直せるので「Unity ▾」を出す。「戻す」「削除」と並んで操作の段・列に収まるかを見る
        var hair = await context.Fake.ItemAsync("9900213", "作り物の髪型", record => record with
        {
            Local = record.Local with { LocalFiles = [Fake.FileRecord(Fake.Zip(@"ライブラリ\hair_v1.zip", "hair.unitypackage"))] },
        });
        await context.Seed.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries = [new AvatarRegistryEntry { ItemId = avatar.Id, DisplayName = "ミナト", BoothName = avatar.Booth.Name }],
        });

        var created = new DateTimeOffset(2026, 9, 20, 21, 0, 0, TimeSpan.FromHours(9));
        var id = ModificationId.For(avatar.Id, "夏の普段着", created);
        await context.Seed.Modifications.SaveAsync(new ModificationRecord
        {
            Id = id,
            AvatarItemId = avatar.Id,
            Name = "夏の普段着",
            CreatedAt = created,
            UpdatedAt = created,
            Members =
            [
                new ModificationMember { ItemId = shader.Id, AddedAt = created },
                new ModificationMember { ItemId = costume.Id, FileHash = oldZip.Hash, Package = "costume.unitypackage", AddedAt = created },
                new ModificationMember { ItemId = hair.Id, AddedAt = created.AddMinutes(1), Detached = true },
                .. grouped
                    ? [new ModificationMember { ItemId = costume.Id, FileHash = newZip.Hash, Package = "costume.unitypackage", AddedAt = created.AddMinutes(2) }]
                    : Array.Empty<ModificationMember>(),
            ],
        });

        var main = await context.StartAsync();
        main.ShowModifications(
            ModificationHubLevel.Modification,
            new ModificationHubSelection(ModificationHubSelectionKind.Modification, id));
        await UntilHubLoadedAsync(main);
        var root = context.MainWindow();
        await context.PresentAsync(root);

        await UntilModificationShownAsync(context, root);
        var detail = (ModificationViewModel)Look.View<ModificationView>(root)!.DataContext;
        var count = grouped ? 4 : 3;
        await SceneContext.UntilAsync(() => detail.Members.Count == count, "使ったものが並ぶ");
        if (list)
        {
            detail.ShowListCommand.Execute(null);
        }

        // 選んだカードの印（乗せなくても見えるか）。先頭の2枚を選び、3枚目は選ばない
        if (selectCards)
        {
            foreach (var group in detail.MemberGroups.Take(2))
            {
                group.Card!.IsSelected = true;
            }
        }

        await context.SettleAsync();

        // 外した行（3つ目）の「Unity ▾」を写すため、カードは下の端まで、リストは操作の列（右の端）まで送る
        var view = Look.View<ModificationView>(root)!;
        if (list)
        {
            Look.All<ScrollViewer>(Look.Named<ListView>(view, "MemberList")!).First().ScrollToRightEnd();
        }
        else
        {
            Look.Named<ScrollViewer>(view, "Body")!.ScrollToEnd();
        }

        await context.SettleAsync();
        return new Shot(root);
    }

    /// <summary>使ったもの3件（入れた順：シェーダー → 衣装 → 髪）の改変。衣装だけ使ったファイルを記録してある。</summary>
    private static async Task<string> SeedMemberOrderAsync(SceneContext context)
    {
        var avatar = await context.Fake.ItemAsync("9900201", "作り物のアバター「ミナト」", record => record with
        {
            Local = record.Local with { LocalFiles = [Fake.FileRecord(Fake.Zip(@"ライブラリ\minato_v1.0.zip", "minato.unitypackage"))] },
        });
        var shader = await context.Fake.ItemAsync("9900211", "作り物のシェーダー", record => record with
        {
            Local = record.Local with { LocalFiles = [Fake.FileRecord(Fake.Zip(@"ライブラリ\shader_v2.zip", "shader.unitypackage"))] },
        });
        var costume = await context.Fake.ItemAsync("9900212", "作り物の衣装セット", record => record with
        {
            Local = record.Local with { LocalFiles = [Fake.FileRecord(Fake.Zip(@"ライブラリ\costume_full_v1.2.zip", "costume.unitypackage"))] },
        });
        var hair = await context.Fake.ItemAsync("9900213", "作り物の髪型", record => record with
        {
            Local = record.Local with { LocalFiles = [Fake.FileRecord(Fake.Zip(@"ライブラリ\hair_v1.zip", "hair.unitypackage"))] },
        });
        await context.Seed.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries = [new AvatarRegistryEntry { ItemId = avatar.Id, DisplayName = "ミナト", BoothName = avatar.Booth.Name }],
        });

        var created = new DateTimeOffset(2026, 9, 20, 21, 0, 0, TimeSpan.FromHours(9));
        var id = ModificationId.For(avatar.Id, "夏の普段着", created);
        await context.Seed.Modifications.SaveAsync(new ModificationRecord
        {
            Id = id,
            AvatarItemId = avatar.Id,
            Name = "夏の普段着",
            CreatedAt = created,
            UpdatedAt = created,
            Members =
            [
                new ModificationMember { ItemId = shader.Id, AddedAt = created },
                new ModificationMember
                {
                    ItemId = costume.Id,
                    FileHash = costume.Local.LocalFiles[0].Hash,
                    Package = "costume.unitypackage",
                    AddedAt = created,
                },
                new ModificationMember { ItemId = hair.Id, AddedAt = created },
            ],
        });
        return id;
    }
}

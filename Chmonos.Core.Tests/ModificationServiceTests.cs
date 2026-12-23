using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.Core.Tests;

public sealed class ModificationServiceTests : IDisposable
{
    private readonly string _root;
    private readonly DataStore _store;
    private readonly ModificationService _service;

    public ModificationServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "bam-modsvc-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(_root);
        paths.EnsureCreated();
        _store = new DataStore(paths);
        _service = new ModificationService(_store);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private Task SaveAvatarAsync(params string[] itemIds)
        => _store.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries = itemIds.Select(id => new AvatarRegistryEntry { ItemId = id }).ToList(),
        });

    private Task SaveItemAsync(string id, string name, string? category = null)
        => _store.Items.SaveAsync(new ItemRecord
        {
            Id = id,
            Booth = new BoothBlock
            {
                Name = name,
                FetchedAt = DateTimeOffset.Now,
                Category = category is null ? null : new BoothCategory { Id = 1, Name = category },
            },
            Local = new LocalBlock(),
        });

    [Fact]
    public async Task 作ると読み戻せる()
    {
        await SaveAvatarAsync("7841391");

        var created = await _service.CreateAsync("7841391", "普段着");

        Assert.NotNull(created);
        Assert.Equal("普段着", created.Name);
        Assert.Equal("7841391", created.AvatarItemId);
        Assert.Empty(created.Members);

        var mine = await _service.LoadForAvatarAsync("7841391");
        Assert.Equal("普段着", Assert.Single(mine).Name);
    }

    [Fact]
    public async Task 名前の前後の空白は落とす()
    {
        await SaveAvatarAsync("7841391");

        var created = await _service.CreateAsync("7841391", "  普段着  ");

        Assert.Equal("普段着", created!.Name);
    }

    [Fact]
    public async Task 名前が空なら作らない()
    {
        await SaveAvatarAsync("7841391");

        Assert.Null(await _service.CreateAsync("7841391", "   "));
        Assert.Empty((await _service.LoadAllAsync()).Modifications);
    }

    [Fact]
    public async Task 同じ名前でも作れる()
    {
        // 「普段着」を作り直したいとき、古い方を消す前に新しい方を作れないと困る
        await SaveAvatarAsync("7841391");

        var first = await _service.CreateAsync("7841391", "普段着");
        var second = await _service.CreateAsync("7841391", "普段着");

        Assert.NotEqual(first!.Id, second!.Id);
        Assert.Equal(2, (await _service.LoadForAvatarAsync("7841391")).Count);
    }

    [Fact]
    public async Task 同じ名前があることを先に知らせられる()
    {
        await SaveAvatarAsync("7841391");
        await _service.CreateAsync("7841391", "普段着");

        Assert.True(await _service.HasSameNameAsync("7841391", "普段着"));

        // 前後の空白は落として比べる（作るときも落とすので、揃えないと擦り抜ける）
        Assert.True(await _service.HasSameNameAsync("7841391", "  普段着  "));

        Assert.False(await _service.HasSameNameAsync("7841391", "制服"));

        // 読みは別物として扱う。同じかどうかは人にしか分からない
        Assert.False(await _service.HasSameNameAsync("7841391", "ふだんぎ"));

        // 別のアバターの改変は数えない
        Assert.False(await _service.HasSameNameAsync("4897493", "普段着"));
    }

    [Fact]
    public async Task 別のアバターの改変は混ざらない()
    {
        await SaveAvatarAsync("7841391", "4897493");
        await _service.CreateAsync("7841391", "普段着");
        await _service.CreateAsync("4897493", "制服");

        Assert.Equal("普段着", Assert.Single(await _service.LoadForAvatarAsync("7841391")).Name);
        Assert.Equal("制服", Assert.Single(await _service.LoadForAvatarAsync("4897493")).Name);
    }

    [Fact]
    public async Task 登録簿に無いアバターはその場で足す()
    {
        // 「登録簿に入るまで改変が作れない」を避ける
        await SaveAvatarAsync();
        await SaveItemAsync("7841391", "【オリジナル3Dモデル】Wendy", "3Dキャラクター");

        await _service.CreateAsync("7841391", "普段着");

        var entry = Assert.Single(_store.Avatars.Load().Entries);
        Assert.Equal("7841391", entry.ItemId);
        Assert.Equal("【オリジナル3Dモデル】Wendy", entry.BoothName);
        Assert.Equal("3Dキャラクター", entry.Category);

        // 判定は検出の仕事。人が改変を作った事実だけを書く
        Assert.Null(entry.AvatarOverride);
    }

    [Fact]
    public async Task 商品が手元に無くても登録簿に足せる()
    {
        await SaveAvatarAsync();

        await _service.CreateAsync("9999999", "試作");

        var entry = Assert.Single(_store.Avatars.Load().Entries);
        Assert.Equal("9999999", entry.ItemId);
        Assert.Null(entry.BoothName);
    }

    [Fact]
    public async Task 既に登録簿にあるアバターは触らない()
    {
        await _store.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries = [new AvatarRegistryEntry { ItemId = "7841391", DisplayName = "ウェンディ" }],
        });

        await _service.CreateAsync("7841391", "普段着");

        var entry = Assert.Single(_store.Avatars.Load().Entries);
        Assert.Equal("ウェンディ", entry.DisplayName);
    }

    [Fact]
    public async Task 消せる()
    {
        await SaveAvatarAsync("7841391");
        var created = await _service.CreateAsync("7841391", "普段着");

        Assert.True(await _service.DeleteAsync(created!.Id));
        Assert.Empty(await _service.LoadForAvatarAsync("7841391"));
    }

    [Fact]
    public async Task 無い改変を消そうとしたら偽を返す()
        => Assert.False(await _service.DeleteAsync("mod-00000000"));

    // ---- 名前・メモ・プロジェクト ----

    private async Task<string> NewAsync(string name = "普段着", string avatar = "7841391")
    {
        await SaveAvatarAsync(avatar);
        return (await _service.CreateAsync(avatar, name))!.Id;
    }

    [Fact]
    public async Task 名前を変えられる()
    {
        var id = await NewAsync("テスト");

        Assert.True(await _service.RenameAsync(id, "  普段着  "));
        Assert.Equal("普段着", (await _service.LoadAsync(id))!.Name);
    }

    [Fact]
    public async Task 空の名前には変えない()
    {
        var id = await NewAsync("普段着");

        Assert.False(await _service.RenameAsync(id, "   "));
        Assert.Equal("普段着", (await _service.LoadAsync(id))!.Name);
    }

    [Fact]
    public async Task メモを書ける_空白だけならnullに戻す()
    {
        var id = await NewAsync();

        await _service.SetMemoAsync(id, "  袖の貫通を直した  ");
        Assert.Equal("袖の貫通を直した", (await _service.LoadAsync(id))!.Memo);

        await _service.SetMemoAsync(id, "   ");
        Assert.Null((await _service.LoadAsync(id))!.Memo);
    }

    [Fact]
    public async Task プロジェクトを紐付けて外せる()
    {
        var id = await NewAsync();

        await _service.SetProjectAsync(id, @"D:\work\vrchat\VRChatProjects\kip01");
        var loaded = await _service.LoadAsync(id);
        Assert.True(loaded!.HasUnityProject);

        await _service.SetProjectAsync(id, null);
        Assert.False((await _service.LoadAsync(id))!.HasUnityProject);
    }

    [Fact]
    public async Task 触ると更新日時が動く()
    {
        var id = await NewAsync();

        // 更新日時を1日前へずらしてから触る。作ってすぐ触ると、時計の刻み（Windows では約15ms）の内に収まって
        // 同じ時刻になることがあり、待つ長さで揺れていた
        var created = (await _store.Modifications.LoadAsync(id))!;
        var before = created.UpdatedAt.AddDays(-1);
        await _store.Modifications.SaveAsync(created with { UpdatedAt = before });

        await _service.SetMemoAsync(id, "何か");

        Assert.True((await _service.LoadAsync(id))!.UpdatedAt > before);
    }

    // ---- 構成物 ----

    private static ModificationMember Member(string itemId, string? hash = null)
        => new() { ItemId = itemId, FileHash = hash };

    /// <summary>
    /// 今その位置に並んでいる行。**操作は位置ではなく行そのもので指す**（J5）ので、
    /// 試験からも保存されている行を渡す（足した日時はサービスが入れるため、作った値とは別物）。
    /// </summary>
    private async Task<ModificationMember> MemberAtAsync(string id, int index)
    {
        var members = (await _service.LoadAsync(id))!.Members;
        return index >= 0 && index < members.Count
            ? members[index]

            // 範囲外を指したときの試験用。どの行とも一致しない身元を返す
            : new ModificationMember { ItemId = "無い行", AddedAt = DateTimeOffset.MinValue };
    }

    [Fact]
    public async Task 足すと末尾に付く()
    {
        // 並びが導入の順なので、後から来たものは後ろ
        var id = await NewAsync();

        await _service.AddMemberAsync(id, Member("1"));
        await _service.AddMemberAsync(id, Member("2"));

        var loaded = await _service.LoadAsync(id);
        Assert.Equal(["1", "2"], loaded!.Members.Select(member => member.ItemId));
    }

    [Fact]
    public async Task いくつかまとめて足すと_並べた順に末尾へ付き_行を見分けられる()
    {
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("1"));

        Assert.True(await _service.AddMembersAsync(id, [Member("2", "aa"), Member("2", "aa")]));

        var members = (await _service.LoadAsync(id))!.Members;
        Assert.Equal(["1", "2", "2"], members.Select(member => member.ItemId));

        // 同じ物を2つ足しても、外すときに別の行として指せる（行の身元は足した日時まで見る）
        Assert.NotEqual(members[1].AddedAt, members[2].AddedAt);
    }

    [Fact]
    public async Task 無い改変にまとめて足そうとすると_何も書かず失敗を返す()
    {
        Assert.False(await _service.AddMembersAsync("無い改変", [Member("1"), Member("2")]));
    }

    [Fact]
    public async Task 足した時刻はサービスが入れる()
    {
        var id = await NewAsync();

        await _service.AddMemberAsync(id, Member("1"));

        Assert.NotEqual(default, (await _service.LoadAsync(id))!.Members[0].AddedAt);
    }

    [Fact]
    public async Task 同じ商品を2回足せる()
    {
        // 別のバージョンを重ねることがある
        var id = await NewAsync();

        await _service.AddMemberAsync(id, Member("1", "AAA"));
        await _service.AddMemberAsync(id, Member("1", "BBB"));

        Assert.Equal(2, (await _service.LoadAsync(id))!.Members.Count);
    }

    [Fact]
    public async Task 位置で外せる()
    {
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("1"));
        await _service.AddMemberAsync(id, Member("2"));
        await _service.AddMemberAsync(id, Member("3"));

        await _service.RemoveMemberAsync(id, await MemberAtAsync(id, 1));

        Assert.Equal(["1", "3"], (await _service.LoadAsync(id))!.Members.Select(member => member.ItemId));
    }

    [Fact]
    public async Task 外しても行と記録と位置は残り戻せる()
    {
        // 商品の手元のファイルと同じく戻せるようにする（ユーザ指示 2026-09-19）。前は外すと使ったファイルの記録ごと消えた
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("1"));
        await _service.AddMemberAsync(id, Member("2", hash: "ZIP2") with { Package = "a/b.unitypackage" });
        await _service.AddMemberAsync(id, Member("3"));

        await _service.SetMemberDetachedAsync(id, await MemberAtAsync(id, 1), detached: true);
        var detached = (await _service.LoadAsync(id))!;

        Assert.Equal(["1", "2", "3"], detached.Members.Select(member => member.ItemId));
        Assert.True(detached.Members[1].Detached);
        Assert.Equal("ZIP2", detached.Members[1].FileHash);
        Assert.Equal("a/b.unitypackage", detached.Members[1].Package);
        Assert.Equal(["1", "3"], detached.UsedMembers.Select(member => member.ItemId));

        await _service.SetMemberDetachedAsync(id, await MemberAtAsync(id, 1), detached: false);
        var restored = (await _service.LoadAsync(id))!;

        Assert.False(restored.Members[1].Detached);
        Assert.Equal(["1", "2", "3"], restored.UsedMembers.Select(member => member.ItemId));
    }

    [Fact]
    public async Task 外した商品はこの商品を使った改変に数えない()
    {
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("5901276"));
        await _service.SetMemberDetachedAsync(id, await MemberAtAsync(id, 0), detached: true);

        Assert.Empty(await _service.LoadUsingItemAsync("5901276"));
    }

    [Fact]
    public async Task blueprintIDを持てて空で外せる()
    {
        var id = await NewAsync();

        await _service.SetBlueprintIdAsync(id, "  avtr_0123abcd-4567-89ab-cdef-0123456789ab ");
        Assert.Equal("avtr_0123abcd-4567-89ab-cdef-0123456789ab", (await _service.LoadAsync(id))!.BlueprintId);

        await _service.SetBlueprintIdAsync(id, " ");
        Assert.Null((await _service.LoadAsync(id))!.BlueprintId);
    }

    [Fact]
    public async Task 手で足した行を選んだファイルの行に置き換える()
    {
        // Unityへ送るときに選んだ物を記録する（ユーザ判断 2026-09-13）。2つ選べばその位置に2行並び、前後の並びは変えない
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("前"));
        await _service.AddMemberAsync(id, Member("クラゲ"));
        await _service.AddMemberAsync(id, Member("後"));
        var addedAt = (await _service.LoadAsync(id))!.Members[1].AddedAt;

        var replaced = await _service.ReplaceMemberAsync(id, await MemberAtAsync(id, 1),
        [
            new ModificationMember { ItemId = "クラゲ", FileHash = "AAA", Package = "Bracelet.v1.01/Bracelet.v1.01.unitypackage" },
            new ModificationMember { ItemId = "クラゲ", FileHash = "BBB", Package = "fullset.v1.06/fullset.v1.06.unitypackage" },
        ]);

        var members = (await _service.LoadAsync(id))!.Members;
        Assert.True(replaced);
        Assert.Equal(["前", "クラゲ", "クラゲ", "後"], members.Select(member => member.ItemId));
        Assert.Equal(["AAA", "BBB"], members.Skip(1).Take(2).Select(member => member.FileHash));
        Assert.All(members.Skip(1).Take(2), member => Assert.Equal(addedAt, member.AddedAt));
    }

    [Fact]
    public async Task ファイルの記録がある行は置き換えない()
    {
        // 選んでいる間に別の送り方で記録された行を、古い選択で上書きしない
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("クラゲ", "AAA"));

        var replaced = await _service.ReplaceMemberAsync(id, await MemberAtAsync(id, 0), [Member("クラゲ", "BBB")]);

        Assert.False(replaced);
        Assert.Equal("AAA", Assert.Single((await _service.LoadAsync(id))!.Members).FileHash);
    }

    [Fact]
    public async Task 選んだ後に外された行は置き換えず_外したままにする()
    {
        // 送る物を選んでいる間に人が外した行を、選んだ物で置き換えると、外した印の無い行になって戻った（点検40）
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("クラゲ"));
        var chosen = await MemberAtAsync(id, 0);
        await _service.SetMemberDetachedAsync(id, chosen, detached: true);

        var replaced = await _service.ReplaceMemberAsync(id, chosen, [Member("クラゲ", "AAA")]);

        Assert.False(replaced);
        var member = Assert.Single((await _service.LoadAsync(id))!.Members);
        Assert.True(member.Detached);
        Assert.Null(member.FileHash);
    }

    [Fact]
    public async Task 別の商品の行は置き換えない()
    {
        // 選んでいる間に並びが変わると、同じ位置に別の商品が来ている
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("本体"));

        var replaced = await _service.ReplaceMemberAsync(id, await MemberAtAsync(id, 0), [Member("クラゲ", "AAA")]);

        Assert.False(replaced);
        Assert.Null(Assert.Single((await _service.LoadAsync(id))!.Members).FileHash);
    }

    [Fact]
    public async Task 置き換えで範囲外の位置を指しても壊さない()
    {
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("1"));

        Assert.False(await _service.ReplaceMemberAsync(id, await MemberAtAsync(id, 3), [Member("1", "AAA")]));
        Assert.False(await _service.ReplaceMemberAsync(id, await MemberAtAsync(id, -1), [Member("1", "AAA")]));
        Assert.Null(Assert.Single((await _service.LoadAsync(id))!.Members).FileHash);
    }

    // ---- 使ったファイルの選び直し（ユーザ指示 2026-11-11：版を人が変えられない） ----

    [Fact]
    public async Task 選び直すとファイルの欄だけが替わり_ほかの欄と並びは残る()
    {
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("前"));
        await _service.AddMemberAsync(id, new ModificationMember { ItemId = "クラゲ", FileHash = "OLD", Package = "Old/old.unitypackage", VariationId = 1 });
        await _service.AddMemberAsync(id, Member("後"));
        await _service.CheckUpdateAsync(id, "クラゲ", DateTimeOffset.Now);
        await _service.SetMemberDetachedAsync(id, await MemberAtAsync(id, 1), detached: true);
        var before = await MemberAtAsync(id, 1);

        var result = await _service.ChangeMemberFilesAsync(id, before, [new ModificationMemberFile("NEW", "New/new.unitypackage", 2)]);

        var members = (await _service.LoadAsync(id))!.Members;
        Assert.Equal(MemberFilesChange.Changed, result);
        Assert.Equal(["前", "クラゲ", "後"], members.Select(member => member.ItemId));
        var changed = members[1];
        Assert.Equal(("NEW", "New/new.unitypackage", (long?)2), (changed.FileHash, changed.Package, changed.VariationId));
        Assert.Equal(before.AddedAt, changed.AddedAt);
        Assert.True(changed.Detached);
        Assert.Equal(before.UpdateCheckedAt, changed.UpdateCheckedAt);
        Assert.NotNull(changed.UpdateCheckedAt);
    }

    [Fact]
    public async Task 選ばないで選び直すと記録が空に戻る()
    {
        var id = await NewAsync();
        await _service.AddMemberAsync(id, new ModificationMember { ItemId = "クラゲ", FileHash = "OLD", Package = "Old/old.unitypackage", VariationId = 1 });

        var result = await _service.ChangeMemberFilesAsync(id, await MemberAtAsync(id, 0), []);

        var member = Assert.Single((await _service.LoadAsync(id))!.Members);
        Assert.Equal(MemberFilesChange.Changed, result);
        Assert.False(member.HasFile);
        Assert.Null(member.VariationId);
    }

    [Fact]
    public async Task 選び直しで2つ選ぶとその行の場所に2行並ぶ()
    {
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("前"));
        await _service.AddMemberAsync(id, Member("クラゲ", "OLD"));
        await _service.AddMemberAsync(id, Member("後"));
        var before = await MemberAtAsync(id, 1);

        var result = await _service.ChangeMemberFilesAsync(id, before,
        [
            new ModificationMemberFile("NEW", "New/dependency.unitypackage", null),
            new ModificationMemberFile("NEW", "New/main.unitypackage", null),
        ]);

        var members = (await _service.LoadAsync(id))!.Members;
        Assert.Equal(MemberFilesChange.Changed, result);
        Assert.Equal(["前", "クラゲ", "クラゲ", "後"], members.Select(member => member.ItemId));
        Assert.Equal(["New/dependency.unitypackage", "New/main.unitypackage"], members.Skip(1).Take(2).Select(member => member.Package));
        Assert.All(members.Skip(1).Take(2), member => Assert.Equal(before.AddedAt, member.AddedAt));
    }

    [Fact]
    public async Task 選び直しで選ぶ数に上限は無く_渡した順にその行の場所へ並ぶ()
    {
        // ユーザ指示 2026-11-12「二つまでしか選べないのは変」。画面の欄は選べる物の数まで足せるので、記録の側は数を限らない
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("前"));
        await _service.AddMemberAsync(id, Member("クラゲ", "OLD"));
        await _service.AddMemberAsync(id, Member("後"));
        var before = await MemberAtAsync(id, 1);

        var packages = new[] { "New/a.unitypackage", "New/b.unitypackage", "New/c.unitypackage", "Other/d.unitypackage" };
        var result = await _service.ChangeMemberFilesAsync(id, before,
            packages.Select(package => new ModificationMemberFile(package.StartsWith("New/", StringComparison.Ordinal) ? "NEW" : "OTHER", package, null)).ToList());

        var members = (await _service.LoadAsync(id))!.Members;
        Assert.Equal(MemberFilesChange.Changed, result);
        Assert.Equal(["前", "クラゲ", "クラゲ", "クラゲ", "クラゲ", "後"], members.Select(member => member.ItemId));
        Assert.Equal(packages, members.Skip(1).Take(4).Select(member => member.Package));
    }

    [Fact]
    public async Task ほかで消された行には選び直しを書かない()
    {
        // 窓を開いている間に別の画面で削除された行を、選んだ物で生き返らせない
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("クラゲ", "OLD"));
        var chosen = await MemberAtAsync(id, 0);
        await _service.RemoveMemberAsync(id, chosen);

        var result = await _service.ChangeMemberFilesAsync(id, chosen, [new ModificationMemberFile("NEW", null, null)]);

        Assert.Equal(MemberFilesChange.RowMissing, result);
        Assert.Empty((await _service.LoadAsync(id))!.Members);
    }

    [Fact]
    public async Task 分けた2行の片方をもう片方と同じにすると書かない()
    {
        // 同じ商品・同じ足した日時・同じファイルの行が2つになると、行を中身で指す外す・並べ替えが別の行に当たる
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("クラゲ", "OLD"));
        await _service.ChangeMemberFilesAsync(id, await MemberAtAsync(id, 0),
        [
            new ModificationMemberFile("NEW", "a.unitypackage", null),
            new ModificationMemberFile("NEW", "b.unitypackage", null),
        ]);

        var result = await _service.ChangeMemberFilesAsync(id, await MemberAtAsync(id, 1), [new ModificationMemberFile("NEW", "a.unitypackage", null)]);

        Assert.Equal(MemberFilesChange.Collides, result);
        Assert.Equal(["a.unitypackage", "b.unitypackage"], (await _service.LoadAsync(id))!.Members.Select(member => member.Package));
    }

    [Fact]
    public async Task 範囲外の位置を指しても壊さない()
    {
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("1"));

        await _service.RemoveMemberAsync(id, await MemberAtAsync(id, 5));
        await _service.RemoveMemberAsync(id, await MemberAtAsync(id, -1));

        Assert.Single((await _service.LoadAsync(id))!.Members);
    }

    [Fact]
    public async Task 並べ替えられる()
    {
        // 依存物を後から思い出したときに直せないと困る
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("本体"));
        await _service.AddMemberAsync(id, Member("依存"));

        await _service.MoveMemberAsync(id, await MemberAtAsync(id, 1), -1);

        Assert.Equal(["依存", "本体"], (await _service.LoadAsync(id))!.Members.Select(member => member.ItemId));
    }

    [Fact]
    public async Task 端では動かない()
    {
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("1"));
        await _service.AddMemberAsync(id, Member("2"));

        await _service.MoveMemberAsync(id, await MemberAtAsync(id, 0), -1);
        await _service.MoveMemberAsync(id, await MemberAtAsync(id, 1), 1);

        Assert.Equal(["1", "2"], (await _service.LoadAsync(id))!.Members.Select(member => member.ItemId));
    }

    /// <summary>
    /// 商品の欄ごと動かす（ユーザ判断 2026-11-20：1商品1欄）。動かす商品の行だけを行き先の欄の前へ固め、
    /// ほかの商品の行の並び（記録の順で送る人が手で挟んだ物）は崩さない
    /// </summary>
    [Fact]
    public async Task 商品の欄ごと動かすと_その商品の行だけが固まって動く()
    {
        var id = await NewAsync();
        foreach (var member in new[] { Member("A", "a1"), Member("B", "b1"), Member("A", "a2"), Member("C", "c1"), Member("B", "b2") })
        {
            await _service.AddMemberAsync(id, member);
        }

        // 欄の順は A・B・C。C を前へ → C は B の最初の行の前へ。A と B が交互に挟まった所はそのまま
        await _service.MoveItemAsync(id, "C", -1);
        Assert.Equal(
            ["a1", "c1", "b1", "a2", "b2"],
            (await _service.LoadAsync(id))!.Members.Select(member => member.FileHash));

        // A を後ろへ → 欄の順は C・A・B。A の2行は C の後ろ・B の最初の行の前へ固まる
        await _service.MoveItemAsync(id, "A", 1);
        Assert.Equal(
            ["c1", "a1", "a2", "b1", "b2"],
            (await _service.LoadAsync(id))!.Members.Select(member => member.FileHash));

        // 端では動かない
        await _service.MoveItemAsync(id, "C", -1);
        await _service.MoveItemAsync(id, "B", 1);
        Assert.Equal(
            ["c1", "a1", "a2", "b1", "b2"],
            (await _service.LoadAsync(id))!.Members.Select(member => member.FileHash));
    }

    /// <summary>欄の中のファイルの順は、同じ商品の行どうしで場所を入れ替える。間にあるほかの商品の行は動かない（欄の順が変わらない）</summary>
    [Fact]
    public async Task 欄の中でファイルを動かしても_ほかの商品の行は動かない()
    {
        var id = await NewAsync();
        foreach (var member in new[] { Member("A", "a1"), Member("B", "b1"), Member("A", "a2") })
        {
            await _service.AddMemberAsync(id, member);
        }

        await _service.MoveMemberInItemAsync(id, await MemberAtAsync(id, 2), -1);
        Assert.Equal(["a2", "b1", "a1"], (await _service.LoadAsync(id))!.Members.Select(member => member.FileHash));

        // 同じ商品の中の端では動かない（B は1行だけ）
        await _service.MoveMemberInItemAsync(id, await MemberAtAsync(id, 0), -1);
        await _service.MoveMemberInItemAsync(id, await MemberAtAsync(id, 1), 1);
        Assert.Equal(["a2", "b1", "a1"], (await _service.LoadAsync(id))!.Members.Select(member => member.FileHash));
    }

    /// <summary>
    /// **並びが変わっても、指した行に当たる**（ユーザ判断 2026-09-21・J5）。
    /// 画面は読み込んだ時点の位置を送るので、位置で指していると別の行を外していた。
    /// </summary>
    [Fact]
    public async Task 並びが変わっても指した行に当たる()
    {
        var id = await NewAsync();
        await _service.AddMemberAsync(id, Member("1"));
        await _service.AddMemberAsync(id, Member("2"));
        await _service.AddMemberAsync(id, Member("3"));

        // 画面が「2」の行を掴む
        var target = await MemberAtAsync(id, 1);

        // その間に別の道で並びが変わった（先頭を後ろへ）
        await _service.MoveMemberAsync(id, await MemberAtAsync(id, 0), 2);
        Assert.Equal(["2", "3", "1"], (await _service.LoadAsync(id))!.Members.Select(member => member.ItemId));

        await _service.RemoveMemberAsync(id, target);

        // 位置で指していれば「3」が消えていた
        Assert.Equal(["3", "1"], (await _service.LoadAsync(id))!.Members.Select(member => member.ItemId));
    }

    // ---- 逆引き ----

    [Fact]
    public async Task その商品を使っている改変を引ける()
    {
        await SaveAvatarAsync("7841391", "4897493");
        var a = (await _service.CreateAsync("7841391", "普段着"))!.Id;
        var b = (await _service.CreateAsync("4897493", "制服"))!.Id;
        await _service.AddMemberAsync(a, Member("5901276"));
        await _service.AddMemberAsync(b, Member("9999999"));

        var using5901276 = await _service.LoadUsingItemAsync("5901276");

        Assert.Equal("普段着", Assert.Single(using5901276).Name);
        Assert.Empty(await _service.LoadUsingItemAsync("0000000"));
    }

    [Fact]
    public async Task そのプロジェクトに紐づく改変を引ける()
    {
        var a = await NewAsync("普段着");
        var b = (await _service.CreateAsync("7841391", "制服"))!.Id;
        await _service.SetProjectAsync(a, @"D:\proj\kip01");
        await _service.SetProjectAsync(b, @"D:\proj\other");

        // **1つのプロジェクトに複数の改変が紐づく**ので、複数返る形にしてある
        Assert.Single(await _service.LoadForProjectAsync(@"D:\proj\kip01"));
        Assert.Empty(await _service.LoadForProjectAsync(@"D:\proj\居ない"));
    }

    [Fact]
    public async Task プロジェクトの大文字小文字と末尾の区切りを区別しない()
    {
        // 素の比較だと同じプロジェクトを別物と見て取り逃す
        var id = await NewAsync();
        await _service.SetProjectAsync(id, @"D:\proj\kip01");

        Assert.Single(await _service.LoadForProjectAsync(@"d:\PROJ\KIP01\"));
    }

    [Fact]
    public async Task プロジェクトが空なら何も返さない()
        => Assert.Empty(await _service.LoadForProjectAsync("   "));

    // ---- 複製（メモ44） ----

    [Fact]
    public async Task 複製はアバター_使用アイテム_メモ_プロジェクトを写し_外した行_blueprint_写真は写さない()
    {
        var id = await NewAsync("普段着", "9900001");
        var source = (await _service.LoadAsync(id))!;
        var members = new[]
        {
            new ModificationMember { ItemId = "9900002", FileHash = "AAA", Package = "a.unitypackage" },
            new ModificationMember { ItemId = "9900003", FileHash = "BBB", Detached = true },
            new ModificationMember { ItemId = "9900004", FileHash = "CCC" },
        };
        await _store.Modifications.SaveAsync(source with
        {
            Memo = "靴は最後",
            UnityProject = @"D:\proj\kip01",
            BlueprintId = "avtr_00000000-0000-0000-0000-000000000000",
            Images = [new ModificationImage { FileName = "user-aaaa.webp" }],
            Members = members,
        });

        var copy = await _service.DuplicateAsync(id);

        Assert.NotNull(copy);
        Assert.NotEqual(id, copy!.Id);
        var saved = (await _service.LoadAsync(copy.Id))!;
        Assert.Equal("普段着のコピー", saved.Name);
        Assert.Equal("9900001", saved.AvatarItemId);
        Assert.Equal("靴は最後", saved.Memo);
        Assert.Equal(@"D:\proj\kip01", saved.UnityProject);
        // 外した行は持ち越さない。残りは順・ファイル・unitypackage のまま
        Assert.Equal(["9900002", "9900004"], saved.Members.Select(member => member.ItemId));
        Assert.Equal("a.unitypackage", saved.Members[0].Package);
        Assert.Equal("AAA", saved.Members[0].FileHash);
        Assert.Null(saved.BlueprintId);
        Assert.Empty(saved.Images);

        // 元は変わらない
        var original = (await _service.LoadAsync(id))!;
        Assert.Equal(3, original.Members.Count);
        Assert.Equal("avtr_00000000-0000-0000-0000-000000000000", original.BlueprintId);
        Assert.Single(original.Images);
    }

    [Fact]
    public async Task 複製の作った日と更新日は今になる()
    {
        var id = await NewAsync();
        var source = (await _service.LoadAsync(id))!;
        await _store.Modifications.SaveAsync(source with
        {
            CreatedAt = DateTimeOffset.Now.AddYears(-1),
            UpdatedAt = DateTimeOffset.Now.AddYears(-1),
        });
        var before = DateTimeOffset.Now.AddSeconds(-1);

        var copy = (await _service.DuplicateAsync(id))!;

        Assert.True(copy.CreatedAt >= before);
        Assert.Equal(copy.CreatedAt, copy.UpdatedAt);
    }

    [Fact]
    public async Task 複製の名前を渡せばその名前で作り_同じ名前でも作る()
    {
        var id = await NewAsync();
        var source = (await _service.LoadAsync(id))!;

        var named = (await _service.DuplicateAsync(id, "  冬の改変 "))!;
        Assert.Equal("冬の改変", named.Name);

        // 窓の初めの値は元の名前なので、そのまま確定すると同じ名前になる。同じ名前は許す（作るときと同じ）
        var same = (await _service.DuplicateAsync(id, source.Name))!;
        Assert.Equal(source.Name, same.Name);
        Assert.NotEqual(id, same.Id);

        // 空なら Core が「〇〇のコピー」を決める
        Assert.StartsWith($"{source.Name}のコピー", (await _service.DuplicateAsync(id, " "))!.Name, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 元が無ければ複製しない()
        => Assert.Null(await _service.DuplicateAsync("mod-00000000"));

    [Fact]
    public void 複製の名前は同じ名前があれば番号を付ける()
    {
        Assert.Equal("普段着のコピー", ModificationService.DuplicateName("普段着", ["普段着"]));
        Assert.Equal("普段着のコピー 2", ModificationService.DuplicateName("普段着", ["普段着", "普段着のコピー"]));
        Assert.Equal("普段着のコピー 3", ModificationService.DuplicateName("普段着", ["普段着のコピー", "普段着のコピー 2"]));
        // 空き番号があれば、そこを使う
        Assert.Equal("普段着のコピー 2", ModificationService.DuplicateName("普段着", ["普段着のコピー", "普段着のコピー 3"]));
        Assert.Equal("制服のコピー", ModificationService.DuplicateName("  制服 ", ["普段着のコピー"]));
        // コピーを複製しても「のコピーのコピー」と伸ばさない
        Assert.Equal("普段着のコピー 2", ModificationService.DuplicateName("普段着のコピー", ["普段着", "普段着のコピー"]));
        Assert.Equal("普段着のコピー 3", ModificationService.DuplicateName("普段着のコピー 2", ["普段着", "普段着のコピー", "普段着のコピー 2"]));
        Assert.Equal("のコピーのコピー", ModificationService.DuplicateName("のコピー", []));
    }

    [Fact]
    public async Task 同じアバターで2回複製すると別の名前になる()
    {
        var id = await NewAsync("普段着", "9900001");

        var first = (await _service.DuplicateAsync(id))!;
        var second = (await _service.DuplicateAsync(id))!;

        Assert.Equal("普段着のコピー", first.Name);
        Assert.Equal("普段着のコピー 2", second.Name);
    }

    // ---- 別のアバターへ複製（U9・2026-12-01） ----

    [Fact]
    public async Task 別のアバターへ複製すると_写す範囲は普通の複製と同じで_元のアバターの行と確認した日時だけ外す()
    {
        var id = await NewAsync("ギミック入り", "9900001");
        var source = (await _service.LoadAsync(id))!;
        var checkedAt = DateTimeOffset.Now.AddDays(-3);
        var snapshots = new ModificationVpmSnapshot?[] { new() { At = DateTimeOffset.Now.AddDays(-5), Packages = [new ModificationVpmPackage("com.example.gimmick", null, "1.0.0")] } };
        await _store.Modifications.SaveAsync(source with
        {
            Memo = "ギミックだけ",
            UnityProject = @"D:\proj\base",
            BlueprintId = "avtr_00000000-0000-0000-0000-000000000000",
            Images = [new ModificationImage { FileName = "user-aaaa.webp" }],
            VpmSnapshots = snapshots,
            Members =
            [
                new ModificationMember { ItemId = "9900001", FileHash = "BODY" },
                new ModificationMember { ItemId = "9900002", FileHash = "AAA", Package = "a.unitypackage", VariationId = 12, UpdateCheckedAt = checkedAt },
                new ModificationMember { ItemId = "9900003", FileHash = "BBB", Detached = true },
                new ModificationMember { ItemId = "9900004", FileHash = "CCC" },
            ],
        });

        var copy = (await _service.DuplicateAsync(id, "ベースから", "9900009"))!;

        var saved = (await _service.LoadAsync(copy.Id))!;
        Assert.Equal("9900009", saved.AvatarItemId);
        Assert.Equal("ベースから", saved.Name);
        Assert.Equal("ギミックだけ", saved.Memo);
        Assert.Equal(@"D:\proj\base", saved.UnityProject);
        Assert.Equal("1.0.0", Assert.Single(Assert.Single(saved.RecordedVpm).Items).Version);
        // 元のアバターそのものの行と外した行は写さない。残りは順・ファイル・unitypackage・版のまま、「確認した」だけ外す
        Assert.Equal(["9900002", "9900004"], saved.Members.Select(member => member.ItemId));
        Assert.Equal("AAA", saved.Members[0].FileHash);
        Assert.Equal("a.unitypackage", saved.Members[0].Package);
        Assert.Equal(12, saved.Members[0].VariationId);
        Assert.All(saved.Members, member => Assert.Null(member.UpdateCheckedAt));
        Assert.Null(saved.BlueprintId);
        Assert.Empty(saved.Images);

        // 登録簿に無かった複製先は、作るときと同じくその場で足す
        Assert.Contains(_store.Avatars.Load().Entries, entry => entry.ItemId == "9900009");

        // 元は変わらない
        var original = (await _service.LoadAsync(id))!;
        Assert.Equal("9900001", original.AvatarItemId);
        Assert.Equal(4, original.Members.Count);
        Assert.Equal(checkedAt, original.Members[1].UpdateCheckedAt);
    }

    [Fact]
    public async Task 同じアバターを渡したときは普通の複製と同じで_確認した日時もアバターの行も写す()
    {
        var id = await NewAsync("普段着", "9900001");
        var source = (await _service.LoadAsync(id))!;
        var checkedAt = DateTimeOffset.Now.AddDays(-3);
        await _store.Modifications.SaveAsync(source with
        {
            Members =
            [
                new ModificationMember { ItemId = "9900001", FileHash = "BODY" },
                new ModificationMember { ItemId = "9900002", FileHash = "AAA", UpdateCheckedAt = checkedAt },
            ],
        });

        var copy = (await _service.DuplicateAsync(id, avatarItemId: "9900001"))!;

        Assert.Equal("9900001", copy.AvatarItemId);
        Assert.Equal(["9900001", "9900002"], copy.Members.Select(member => member.ItemId));
        Assert.Equal(checkedAt, copy.Members[1].UpdateCheckedAt);
    }

    [Fact]
    public async Task 別のアバターへ名前を渡さずに複製すると_番号は複製先の名前と比べて振る()
    {
        var id = await NewAsync("普段着", "9900001");
        await SaveAvatarAsync("9900001", "9900009");
        await _service.CreateAsync("9900009", "普段着のコピー");

        var copy = (await _service.DuplicateAsync(id, avatarItemId: "9900009"))!;

        // 元のアバターには「普段着のコピー」が無いが、複製先にあるので 2 になる
        Assert.Equal("普段着のコピー 2", copy.Name);
        Assert.Equal("9900009", copy.AvatarItemId);
    }
}

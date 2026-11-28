using System.Runtime.CompilerServices;
using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.Query.Tests;

/// <summary>
/// 答えの JSON を、期待する答え（<c>Golden/*.json</c>）と比べる（2026-10-12・答えの形は外の道具との約束なので、知らないうちに変えない）。
/// 形を変えたときは、環境変数 <c>CHMONOS_UPDATE_GOLDEN=1</c> で走らせて書き直し、差分を読んでから入れる。
/// 保存先の場所は試験ごとに違うので、答えの中の場所は <c>&lt;store&gt;</c> に置き換えて比べる。
/// </summary>
public sealed class ItemAnswerGoldenTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "chmonos-query-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private static DateTimeOffset Jst(int year, int month, int day) => new(year, month, day, 12, 0, 0, TimeSpan.FromHours(9));

    /// <summary>作り物の保存先（名前・ID・場所は作り物。友人のデータの物を書かない）。</summary>
    private async Task<QuerySnapshot> StoreAsync()
    {
        var store = new DataStore(new AppPaths(_root));

        // 衣装：対応アバターの紐付け（確認済み・推定・消した・説明文のリンク）、購入、属性、タグ、ファイル（ある・見つからない・外した・古い版）
        await store.Items.SaveAsync(new ItemRecord
        {
            Id = "9800001",
            Booth = new BoothBlock
            {
                Name = "作り物の衣装",
                Url = "https://shop-a.booth.pm/items/9800001",
                Shop = new BoothShop { Name = "作り物のショップ", Subdomain = "shop-a", Url = "https://shop-a.booth.pm/" },
                Category = new BoothCategory { Id = 208, Name = "3D衣装", ParentName = "3Dモデル" },
                Tags = ["夏", "水着"],
                PriceText = "¥ 1,500",
                WishListsCount = 321,
                PublishedAt = Jst(2025, 3, 1),
                FetchedAt = Jst(2026, 10, 1),
                Images = [new BoothImage { OriginalUrl = "https://example.invalid/a.png", Caption = "表紙" }],
                Variations =
                [
                    new BoothVariation { Id = 11, Name = "通常版", Price = 1500, Status = "on_sale", Type = "digital" },
                    new BoothVariation { Id = 12, Name = "支援版", Price = 3000, Status = "on_sale", Type = "digital" },
                ],
                Embeds = ["https://www.youtube.com/embed/AAAAAAAAAAA"],
            },
            Local = new LocalBlock
            {
                Purchases = [new Purchase { VariationId = 11, Kind = PurchaseKind.ForSelf, Price = 1500, PurchasedAt = new DateOnly(2025, 4, 1) }],
                Attributes = new Dictionary<string, int> { ["かわいい"] = 4 },
                UserTags = [new UserTagAssignment { Top = "衣装", Subs = ["夏"] }],
                Memo = "作り物のメモ",
                Avatars =
                [
                    new AvatarLink { AvatarItemId = "7000001", Source = AvatarLinkSource.SupportSection, Confirmed = true },
                    new AvatarLink { AvatarItemId = "7000002", Source = AvatarLinkSource.Tag },
                    new AvatarLink { AvatarItemId = "7000003", Source = AvatarLinkSource.Manual, Rejected = true },
                    new AvatarLink { AvatarItemId = "7000004", Source = AvatarLinkSource.H2Link },
                ],
                AvatarsDetectedAt = Jst(2026, 10, 2),
                LocalFiles =
                [
                    new LocalFileRecord
                    {
                        Hash = new string('A', 64), Paths = [@"D:\assets\costume.zip"], SizeBytes = 1000, VariationId = 11,
                        Contents = ["costume/costume.unitypackage", "costume/readme.txt"],
                        UnityPackages = [new UnityPackageSummary { Entry = "costume/costume.unitypackage", Roots = ["Assets/Costume"] }],
                        RegisteredAt = Jst(2026, 8, 15),
                        DownloadSource = new DownloadSource { DownloadableId = 5550001, ItemUrl = "https://shop-a.booth.pm/items/9800001" },
                    },
                    new LocalFileRecord { Hash = new string('B', 64), Paths = [], SizeBytes = 10, MissingSince = Jst(2026, 9, 1), DownloadSource = new DownloadSource() },
                    new LocalFileRecord { Hash = new string('C', 64), Paths = [@"D:\assets\extra.zip"], SizeBytes = 20, Detached = true },
                    new LocalFileRecord
                    {
                        Hash = new string('D', 64), Paths = [], SizeBytes = 900,
                        Replaced = new ReplacedVersion(@"D:\assets\costume.zip", Jst(2026, 8, 1)),
                    },
                ],
                IsFavorite = true,
                NotifyOnUpdate = false,

                // バリエーションの向き先：11 は検出だけ、12 は人が決めた行が検出の行に勝つ
                VariationTargets = [new VariationTarget { VariationId = 12, Avatars = ["7000002"], RejectedBases = ["作り物の素体"] }],
                DetectedVariationTargets =
                [
                    new VariationTarget { VariationId = 11, Avatars = ["7000001"] },
                    new VariationTarget { VariationId = 12, Bases = ["作り物の素体"] },
                ],

                // 変換扱い：人が決めた・推して確認待ち・人が外した、の3つの状態
                Conversion = new ConversionSetting
                {
                    Mode = ConversionMode.Profile,
                    Targets =
                    [
                        new ConversionTarget { AvatarItemId = "7000001", Forward = true, Slug = "sample", Confirmed = true },
                        new ConversionTarget { BaseName = "作り物の素体", Reverse = true, Slug = "sample2" },
                        new ConversionTarget { AvatarItemId = "7000002", Forward = true, Confirmed = true, Rejected = true },
                    ],
                },

                // 見つけた時は A だけを持っていた。B はその後に入った物（新しいファイルを取り込んだ）
                ContentUpdate = new ContentUpdate { FoundAt = Jst(2026, 9, 10), FilesBefore = [new string('A', 64)] },
            },
        });

        // アバター（登録簿にある・持っている）
        await store.Items.SaveAsync(new ItemRecord
        {
            Id = "7000001",
            Booth = new BoothBlock { Name = "作り物のアバター", Shop = new BoothShop { Name = "作り物のショップ", Subdomain = "shop-a" } },
            Local = new LocalBlock
            {
                LocalFolders = [new LocalFolderRecord { Path = @"D:\avatars\a", FileCount = 3, TotalBytes = 300, UnityPackages = ["a.unitypackage"], RegisteredAt = Jst(2026, 7, 1) }],
            },
        });

        // BOOTHに無い商品・自分で作ったショップと自分で入れたカテゴリ・ファイルを持たない
        await store.Items.SaveAsync(new ItemRecord
        {
            Id = LocalItemId.For("0123456789abcdef"),
            Local = new LocalBlock
            {
                DisplayName = "作り物の自作素材",
                Shop = new LocalShop { Name = "自分", Subdomain = LocalShopKey.Prefix + "0001" },
                Category = "テクスチャ",
                IsHidden = true,
            },
        });

        await store.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries =
            [
                new AvatarRegistryEntry { ItemId = "7000001", BoothName = "作り物のアバター", Category = "3Dキャラクター" },
                new AvatarRegistryEntry { ItemId = "7000002", BoothName = "作り物のアバターB", Category = "3Dキャラクター" },
            ],
            BaseGroups =
            [
                new AvatarBaseGroup { Name = "作り物の素体", ItemId = "7000001" },
                new AvatarBaseGroup { Name = "消した素体", Rejected = true },
            ],
        });

        // 画像（BOOTH の1枚と、消えた画像の控え）
        var images = Path.Combine(_root, "images", "9800001");
        Directory.CreateDirectory(images);
        await File.WriteAllBytesAsync(Path.Combine(images, Chmonos.Core.Images.ImagePipeline.FileNameFor("https://example.invalid/a.png")), [0]);
        await File.WriteAllBytesAsync(Path.Combine(images, "0000000000.webp"), [0]);

        await store.UserTags.SaveAsync(new UserTagMaster
        {
            Tops = [new UserTagTop { Name = "衣装", Memo = "着せる物", Subs = [new UserTagSub { Name = "夏" }, new UserTagSub { Name = "冬" }] }],
        });
        await store.Attributes.SaveAsync(new AttributeMaster { Attributes = [new AttributeDefinition { Name = "かわいい", IsDefault = true }] });
        await store.ShopNotes.SaveAsync([new ShopNoteRecord { Subdomain = "shop-a", IsFavorite = true, Memo = "作り物のショップのメモ", UpdatedAt = Jst(2026, 10, 1) }]);
        await store.Modifications.SaveAsync(new ModificationRecord
        {
            Id = "mod-0001",
            AvatarItemId = "7000001",
            Name = "作り物の改変",
            CreatedAt = Jst(2026, 9, 1),
            UpdatedAt = Jst(2026, 9, 2),
            UnityProject = @"D:\unity\project-a",
            Members =
            [
                new ModificationMember { ItemId = "9800001", VariationId = 11, AddedAt = Jst(2026, 9, 1) },
                new ModificationMember { ItemId = "7000001", AddedAt = Jst(2026, 9, 1), Detached = true },
            ],

            // 記録した時の VPM（2026-11-12）。表示名・版の読めない物は API でも null で返す
            VpmSnapshots =
            [
                new ModificationVpmSnapshot
                {
                    At = Jst(2026, 9, 1),
                    Packages = [new ModificationVpmPackage("com.example.shader", "作り物トゥーン", "2.3.2"), new ModificationVpmPackage("com.example.tool", null, null)],
                },
            ],
        });

        await store.VideoTitles.SaveAsync([new VideoTitleRecord { VideoId = "AAAAAAAAAAA", Title = "作り物の紹介動画", FetchedAt = Jst(2026, 10, 1) }]);
        return await QuerySnapshot.LoadAsync(store);
    }

    [Fact]
    public async Task 商品1件の答え()
    {
        var snapshot = await StoreAsync();
        foreach (var id in new[] { "9800001", "7000001", LocalItemId.For("0123456789abcdef") })
        {
            var json = QueryJson.Serialize(ItemMapper.Detail(snapshot.ItemsById[id], snapshot), indented: true);
            AssertGolden($"item-{id}.json", json);
        }

        // 頼まれたときだけ返す物を全部頼んだ答え（帳簿・外したファイル・zip の中・画像の全部・記録の古さ・出どころ別の向き先・中身の更新の控え・つなぎ先の帳簿・外のソフトの情報。見本の保存先にソフトの値は無いので空）
        var full = Includes.ParseItem("avatarLinks,allFiles,contents,images,meta,variationTargets,contentUpdate,conversionTargets,extensions");
        AssertGolden("item-9800001-include.json", QueryJson.Serialize(ItemMapper.Detail(snapshot.ItemsById["9800001"], snapshot, full), indented: true));
    }

    [Fact]
    public void includeの知らない名前は誤りで返す()
    {
        Assert.Equal(ItemIncludes.AvatarLinks | ItemIncludes.Meta, Includes.ParseItem(" avatarLinks , meta "));
        Assert.Equal(ItemIncludes.None, Includes.ParseItem(null));
        Assert.Equal("unknownInclude", Assert.Throws<QueryException>(() => Includes.ParseItem("avatars")).Code);
        Assert.True(Includes.ParseFlag("detached", "detached"));
        Assert.Equal("unknownInclude", Assert.Throws<QueryException>(() => Includes.ParseFlag("rejected", "detached")).Code);
    }

    [Fact]
    public async Task 消した素体と外した改変の商品は_頼まれたときだけ印つきで返す()
    {
        var snapshot = await StoreAsync();

        Assert.Equal(["作り物の素体"], Catalogs.AvatarBases(snapshot).Select(group => group.Name));
        Assert.Null(Catalogs.AvatarBases(snapshot).Single().IsRejected);
        Assert.Equal([("作り物の素体", (bool?)false), ("消した素体", true)], Catalogs.AvatarBases(snapshot, includeRejected: true).Select(group => (group.Name, group.IsRejected)));

        Assert.Equal(["9800001"], Catalogs.Modifications(snapshot).Single().Members.Select(member => member.ItemId));
        Assert.Null(Catalogs.Modifications(snapshot).Single().Members.Single().Detached);
        Assert.Equal([("9800001", (bool?)false), ("7000001", true)],
            Catalogs.Modifications(snapshot, includeDetached: true).Single().Members.Select(member => (member.ItemId, member.Detached)));

        // 外した商品としてだけ載っている改変は、その商品の改変として既定では返さない
        Assert.Empty(Catalogs.ModificationsUsing(snapshot, "7000001"));
        Assert.Single(Catalogs.ModificationsUsing(snapshot, "7000001", includeDetached: true));
    }

    [Fact]
    public async Task 一覧の1行の答え()
    {
        var snapshot = await StoreAsync();
        var json = string.Join(
            Environment.NewLine,
            snapshot.Items.Select(item => QueryJson.Serialize(ItemMapper.Summary(item, snapshot))));
        AssertGolden("summaries.jsonl", json);
    }

    [Fact]
    public async Task 商品以外の答え()
    {
        var snapshot = await StoreAsync();
        AssertGolden("avatars.json", JsonSerializer.Serialize(Catalogs.Avatars(snapshot), Indented.IReadOnlyListAvatarEntryRef));
        AssertGolden("shops.json", JsonSerializer.Serialize(Catalogs.Shops(snapshot), Indented.IReadOnlyListShopEntryRef));
        AssertGolden("user-tags.json", JsonSerializer.Serialize(Catalogs.UserTags(snapshot), Indented.IReadOnlyListUserTagTopRef));
        AssertGolden("attributes.json", JsonSerializer.Serialize(Catalogs.Attributes(snapshot), Indented.IReadOnlyListAttributeEntryRef));
        AssertGolden("categories.json", JsonSerializer.Serialize(Catalogs.Categories(snapshot), Indented.IReadOnlyListCategoryEntryRef));
        AssertGolden("booth-tags.json", JsonSerializer.Serialize(Catalogs.BoothTags(snapshot), Indented.IReadOnlyListCountRef));
        AssertGolden("unitypackages.json", JsonSerializer.Serialize(Catalogs.UnityPackages(snapshot, null), Indented.IReadOnlyListUnityPackageEntryRef));
        AssertGolden("modifications.json", JsonSerializer.Serialize(Catalogs.Modifications(snapshot), Indented.IReadOnlyListModificationRef));
        AssertGolden("unity-projects.json", JsonSerializer.Serialize(Catalogs.UnityProjects(snapshot), Indented.IReadOnlyListUnityProjectRef));
        AssertGolden("search-conditions.json", JsonSerializer.Serialize(Catalogs.ConditionKinds(), Indented.IReadOnlyListConditionKindRef));
    }

    [Fact]
    public async Task ファイルの場所とハッシュから商品を引く()
    {
        var snapshot = await StoreAsync();

        // 区切りと大文字・小文字を問わない。外したファイルも状態つきで返す
        Assert.Equal([("9800001", "file", "present")], Catalogs.LookupFiles(snapshot, "d:/ASSETS/costume.zip", null).Select(owner => (owner.ItemId, owner.Kind, owner.State)));
        Assert.Equal([("9800001", "file", "detached")], Catalogs.LookupFiles(snapshot, @"D:\assets\extra.zip", null).Select(owner => (owner.ItemId, owner.Kind, owner.State)));

        // 登録したフォルダの中の場所は、そのフォルダの商品
        Assert.Equal([("7000001", "folder")], Catalogs.LookupFiles(snapshot, @"D:\avatars\a\sub\a.unitypackage", null).Select(owner => (owner.ItemId, owner.Kind)));
        Assert.Empty(Catalogs.LookupFiles(snapshot, @"D:\avatars\ab\x.zip", null));

        Assert.Equal(["9800001"], Catalogs.LookupFiles(snapshot, null, new string('b', 64)).Select(owner => owner.ItemId));
        Assert.Equal("invalidLookup", Assert.Throws<QueryException>(() => Catalogs.LookupFiles(snapshot, null, null)).Code);
    }

    [Fact]
    public async Task unitypackageはアバターで絞れる()
    {
        var snapshot = await StoreAsync();

        Assert.Equal(["9800001"], Catalogs.UnityPackages(snapshot, "7000002").Select(package => package.ItemId));
        Assert.Empty(Catalogs.UnityPackages(snapshot, "7000004"));
    }

    private static QueryJsonContext Indented { get; } = new(new JsonSerializerOptions(QueryJson.Options) { WriteIndented = true });

    private void AssertGolden(string name, string actual, [CallerFilePath] string source = "")
    {
        // 場所は JSON の中で \\ に書かれるので、同じ書き方にしてから置き換える
        var escapedRoot = JsonSerializer.Serialize(_root)[1..^1];
        actual = actual.Replace(escapedRoot, "<store>").Replace("\r\n", "\n");

        var file = Path.Combine(Path.GetDirectoryName(source)!, "Golden", name);
        // 書き直す設定のときは止めずに全部書く（1つ書くたびに止めると、1回の試験で最初の見本しか進まない）。差分は git で読む
        if (Environment.GetEnvironmentVariable("CHMONOS_UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, actual + "\n");
            return;
        }

        if (!File.Exists(file))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, actual + "\n");
            Assert.Fail($"期待する答えを書いた（{name}）。中身を読んでから、もう一度走らせる。");
        }

        Assert.Equal(File.ReadAllText(file).Replace("\r\n", "\n").TrimEnd('\n'), actual);
    }
}

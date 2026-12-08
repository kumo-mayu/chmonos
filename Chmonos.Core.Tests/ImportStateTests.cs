using System.Net;
using Chmonos.Core.Booth;
using Chmonos.Core.Images;
using Chmonos.Core.Models;
using Chmonos.Core.Scanning;
using Chmonos.Core.Storage;
using Xunit;

namespace Chmonos.Core.Tests;

/// <summary>
/// 中断した取り込みの記録。
///
/// **中断は黙って起きる。**閉じた時に何件残っていたかをユーザは覚えていないので、
/// 次に開いたときに思い出せる材料を置く。
/// </summary>
public class ImportStateTests : IDisposable
{
    private readonly string _root;
    private readonly AppPaths _paths;
    private readonly DataStore _store;
    private readonly ImportPipeline _pipeline;

    /// <summary>この本数を超えたら中断する。①の途中で閉じた状況を作る。</summary>
    private int _failAfter = int.MaxValue;

    /// <summary>①で読めない応答を返す商品。BOOTH が不調な状況を作る（#10）。</summary>
    private readonly HashSet<string> _broken = [];

    /// <summary>①で 404 を返す商品。BOOTH から消えた商品の代わり。</summary>
    private readonly HashSet<string> _gone = [];

    public ImportStateTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "bam-state-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);

        _paths = new AppPaths(Path.Combine(_root, "library"));
        _paths.EnsureCreated();
        _store = new DataStore(_paths);

        var settings = new AppSettings { FetchIntervalMs = 0 };
        var client = new BoothClient(new HttpClient(new Handler(this)), settings, TestWait.None);

        _pipeline = new ImportPipeline(_store, client, new ImagePipeline(client, _paths, settings), settings);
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

        GC.SuppressFinalize(this);
    }

    private sealed class Handler(ImportStateTests owner) : HttpMessageHandler
    {
        private int _seen;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _seen) > owner._failAfter)
            {
                throw new OperationCanceledException("ここで閉じた");
            }

            var url = request.RequestUri!.ToString();

            if (url.EndsWith(".json", StringComparison.Ordinal))
            {
                var id = url.Split('/')[^1].Replace(".json", string.Empty, StringComparison.Ordinal);

                if (owner._gone.Contains(id))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                }

                // BOOTH の不調の代わり：200 でも読めない応答（5xx は間隔を空けて2回試すので、試験が遅くなる）
                if (owner._broken.Contains(id))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("<html>メンテナンス中</html>"),
                    });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($$"""
                        { "id": {{id}}, "name": "商品 {{id}}",
                          "url": "https://booth.pm/ja/items/{{id}}",
                          "images": [], "variations": [] }
                        """),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html><body></body></html>"),
            });
        }
    }

    private string CreateSource(params string[] itemIds)
    {
        var folder = Path.Combine(_root, "source");
        Directory.CreateDirectory(folder);

        foreach (var itemId in itemIds)
        {
            var path = Path.Combine(folder, $"item_{itemId}.zip");
            File.WriteAllText(path, itemId);
            File.WriteAllText(
                path + ":Zone.Identifier",
                $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://booth.pm/ja/items/{itemId}\r\n");
        }

        return folder;
    }

    /// <summary>
    /// 中断した取り込みが新しく作った商品だけを記録する（open 119）。既にある商品にファイルを足した分は入れない——
    /// 中断の窓の「新しく登録した n 件を削除する」がこれで消す相手を決めるので、入れると前からある商品を消す。
    /// </summary>
    [Fact]
    public async Task RecordsOnlyTheItemsThisImportCreated()
    {
        await _store.Items.SaveAsync(new ItemRecord { Id = "111", Booth = new BoothBlock(), Local = new LocalBlock { Memo = "前から" } });

        // 2商品目まで通し、3商品目で閉じる
        _failAfter = 2;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _pipeline.RunAsync([CreateSource("111", "222", "333")]));

        var created = _store.ImportState.Load().CreatedItems!;
        Assert.Contains("222", created);
        Assert.DoesNotContain("111", created);
    }

    /// <summary>
    /// 中断して消すと、記録した商品の JSON・控え・説明・画像を消し、人が手を入れた商品と記録に無い商品は残す。
    /// ディスクの購入ファイルには触らない。消した商品は記録から外し、残した商品は記録に残す
    /// </summary>
    [Fact]
    public async Task RemovesOnlyUntouchedCreatedItemsAndKeepsTheFiles()
    {
        var source = CreateSource("222", "333", "444");
        _failAfter = 3;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _pipeline.RunAsync([source]));
        Assert.Equal(["222", "333", "444"], _store.ImportState.Load().CreatedItems);

        // 取り込みの間に人がメモを入れた・名前を入れた
        await _store.Items.ChangeLocalAsync("333", local => local with { Memo = "人が書いた" }, [LocalField.Memo]);

        // 記録に無い商品（前からある）
        await _store.Items.SaveAsync(new ItemRecord { Id = "555", Booth = new BoothBlock(), Local = new LocalBlock() });

        // 説明と画像の置き場（その商品のために取った物）
        var images = Path.Combine(_paths.ImagesDir, "222");
        Directory.CreateDirectory(images);
        File.WriteAllBytes(Path.Combine(images, "1.jpg"), [1, 2, 3]);
        await _store.Items.SaveAsync((await _store.Items.LoadAsync("222"))!);
        Assert.True(File.Exists(Path.Combine(_paths.ItemsDir, ".prev", "222.json")));

        var removed = await new Chmonos.Core.Services.ImportedItemRemoval(_store).RemoveAsync();

        Assert.Equal(new Chmonos.Core.Services.ImportedItemsRemoved(Deleted: 2, Kept: 1, ReturnedFiles: 2), removed);
        Assert.Null(await _store.Items.LoadAsync("222"));
        Assert.Null(await _store.Items.LoadAsync("444"));
        Assert.Equal("人が書いた", (await _store.Items.LoadAsync("333"))!.Local.Memo);
        Assert.NotNull(await _store.Items.LoadAsync("555"));
        Assert.False(Directory.Exists(images));
        Assert.False(File.Exists(Path.Combine(_paths.ItemsDir, ".prev", "222.json")));
        Assert.All(Directory.GetFiles(source, "*.zip"), path => Assert.True(File.Exists(path)));
        Assert.Equal(3, Directory.GetFiles(source, "*.zip").Length);
        Assert.Equal(["333"], _store.ImportState.Load().CreatedItems);

        // 消した商品のファイルは未確定に戻る（open 119・ユーザ判断 2026-11-20）。残した商品のファイルは戻さない
        Assert.Equal(
            ["item_222.zip", "item_444.zip"],
            _store.Unresolved.Load().SelectMany(file => file.Paths).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        // ダウンロード元もファイルを外した時と同じく読む（未確定の束ね方に使う）
        Assert.All(_store.Unresolved.Load(), file => Assert.StartsWith("https://booth.pm/ja/items/", file.ZoneHostUrl));
    }

    /// <summary>
    /// 消した商品のファイルを未確定に戻すとき、ほかの商品がまだ持つ中身・実体の無いファイルは戻さず、
    /// 既に未確定にある中身は2行にしない（open 119・ファイルを外した時と同じ決まり）
    /// </summary>
    [Fact]
    public async Task ReturnsOnlyFreeLivingFilesOfDeletedItemsToUnresolved()
    {
        var source = CreateSource("222", "333", "444");
        _failAfter = 3;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _pipeline.RunAsync([source]));

        var hash222 = (await _store.Items.LoadAsync("222"))!.Local.OwnedFiles.Single().Hash;
        var hash333 = (await _store.Items.LoadAsync("333"))!.Local.OwnedFiles.Single().Hash;
        var file444 = (await _store.Items.LoadAsync("444"))!.Local.OwnedFiles.Single();

        // 222 の中身は前からある商品も持っている（両方に付けた）
        await _store.Items.SaveAsync(new ItemRecord
        {
            Id = "555",
            Booth = new BoothBlock(),
            Local = new LocalBlock { LocalFiles = [new LocalFileRecord { Paths = [@"X:\elsewhere.zip"], Hash = hash222, SizeBytes = 3 }] },
        });

        // 333 のファイルはもう消えている
        File.Delete(Path.Combine(source, "item_333.zip"));

        // 444 の中身は既に未確定にある
        await _store.Unresolved.UpdateAsync(current =>
        {
            current.Add(new UnresolvedFile
            {
                Hash = file444.Hash,
                Paths = file444.Paths,
                SizeBytes = file444.SizeBytes,
                ModifiedAtUtc = DateTimeOffset.UnixEpoch,
                FirstSeenAt = DateTimeOffset.UnixEpoch,
            });
            return current;
        });

        var removed = await new Chmonos.Core.Services.ImportedItemRemoval(_store).RemoveAsync();

        Assert.Equal(new Chmonos.Core.Services.ImportedItemsRemoved(Deleted: 3, Kept: 0, ReturnedFiles: 0), removed);
        var unresolved = Assert.Single(_store.Unresolved.Load());
        Assert.Equal(file444.Hash, unresolved.Hash);
        Assert.Equal(DateTimeOffset.UnixEpoch, unresolved.FirstSeenAt);
        Assert.DoesNotContain(_store.Unresolved.Load(), file => file.Hash == hash333);
    }

    /// <summary>
    /// 取り込みと見回りが自分で書く値（ファイル・検出した対応アバター・推した変換扱い）は人の手と見ない。
    /// 見ると取り込んだ商品が全部「残した」になり、何も消えない。人が足した・違うと言った・決めた値は人の手。
    /// フォルダの登録は取り込みが作らないので人の手（消すと未確定にも戻せず、どこにも出なくなる。open.md 119・ユーザ判断 2026-11-20）
    /// </summary>
    [Fact]
    public void AutomaticValuesAreNotHumanInput()
    {
        var automatic = new LocalBlock
        {
            LocalFiles = [new LocalFileRecord { Paths = ["a.zip"], Hash = "h", SizeBytes = 1 }],
            Avatars = [new AvatarLink { AvatarItemId = "1", Source = AvatarLinkSource.SupportSection, Confirmed = true }],
            AvatarBases = [new AvatarBaseLink { BaseName = "素体", Source = AvatarLinkSource.Tag, Confirmed = true }],
            Conversion = new ConversionSetting { Targets = [new ConversionTarget { AvatarItemId = "1", Slug = "s" }] },
        };

        Assert.False(Chmonos.Core.Services.ImportedItemRemoval.HasHumanInput(automatic));
        Assert.True(Chmonos.Core.Services.ImportedItemRemoval.HasHumanInput(
            automatic with { Avatars = [new AvatarLink { AvatarItemId = "2", Source = AvatarLinkSource.Manual, Confirmed = true }] }));
        Assert.True(Chmonos.Core.Services.ImportedItemRemoval.HasHumanInput(
            automatic with { Avatars = [new AvatarLink { AvatarItemId = "1", Source = AvatarLinkSource.SupportSection, Rejected = true }] }));
        Assert.True(Chmonos.Core.Services.ImportedItemRemoval.HasHumanInput(
            automatic with { Conversion = new ConversionSetting { Mode = ConversionMode.NotProfile } }));
        Assert.True(Chmonos.Core.Services.ImportedItemRemoval.HasHumanInput(
            automatic with { Conversion = new ConversionSetting { Targets = [new ConversionTarget { AvatarItemId = "1", Confirmed = true }] } }));
        Assert.True(Chmonos.Core.Services.ImportedItemRemoval.HasHumanInput(automatic with { NotifyOnUpdate = false }));
        Assert.True(Chmonos.Core.Services.ImportedItemRemoval.HasHumanInput(automatic with { LocalFolders = [new LocalFolderRecord { Path = "dir" }] }));
    }

    /// <summary>最後まで終われば記録は残さない。残すと次の起動で「中断した」と嘘をつく。</summary>
    [Fact]
    public async Task LeavesNoTraceWhenTheImportFinished()
    {
        await _pipeline.RunAsync([CreateSource("111", "222")]);

        Assert.False(_store.ImportState.Load().HasProgress);
    }

    /// <summary>
    /// **①の途中で閉じたら、どこまで進んだかが残る。**
    /// 「IDは分かったがまだ取得していない商品」の一覧はメモリにしか無いので、
    /// 件数だけでも残しておかないと中断したこと自体が伝わらない。
    /// </summary>
    [Fact]
    public async Task RemembersHowFarItGotWhenInterrupted()
    {
        // 1商品目のJSONだけ通し、2商品目で閉じる
        _failAfter = 1;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _pipeline.RunAsync([CreateSource("111", "222", "333")]));

        var state = _store.ImportState.Load();

        Assert.True(state.HasProgress);
        Assert.Equal(1, state.Done);
        Assert.Equal(3, state.Total);
        Assert.Equal("前回は 1 / 3 件まで進んで中断しました", state.Text);
    }

    /// <summary>0件で中断しても伝えることが無い。</summary>
    [Fact]
    public void SaysNothingWhenThereIsNoProgressToReport()
    {
        Assert.False(new ImportState().HasProgress);
        Assert.False(new ImportState { Done = 0, Total = 0 }.HasProgress);
    }

    /// <summary>
    /// ①が全部終わった後で閉じた場合は出さない。
    ///
    /// この記録が warn しているのは「まだ取得していない商品が残っている」ことで、
    /// ②以降で閉じても失われたものは無い（説明文も画像も次の起動で続きから取る）。
    /// 「2 / 2 件まで進んで中断しました」は、何も起きていないことを知らせているだけになる。
    /// </summary>
    [Fact]
    public void SaysNothingWhenEveryItemWasAlreadyFetched()
    {
        Assert.False(new ImportState { Done = 2, Total = 2 }.HasProgress);
        Assert.True(new ImportState { Done = 1, Total = 2 }.HasProgress);
    }

    /// <summary>
    /// ①で BOOTH に無かった（404）・取れなかった商品も済んだ数に入れる（Gemini レビュー C9）。
    /// 入れないと、①を終えて②で閉じた時に Done &lt; Total が残り、起動時に「中断しました」と誤って出ていた。
    /// </summary>
    [Fact]
    public async Task ClosingAfterStepOneWithItemsBoothCouldNotServeIsNotAnInterruption()
    {
        _gone.Add("111");
        _broken.Add("222");

        // ①の3本（404・読めない応答・取れた）を通し、②の1本目で閉じる
        _failAfter = 3;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _pipeline.RunAsync([CreateSource("111", "222", "333")]));

        var state = _store.ImportState.Load();
        Assert.Equal(3, state.Total);
        Assert.Equal(3, state.Done);
        Assert.False(state.WasInterrupted);
        Assert.Equal(
            "前回の取り込みで 1 件はBOOTHの不調で取れませんでした。少し待ってから「続きから進む」で取り直せます",
            state.Text);
    }

    /// <summary>
    /// 導ける値は書き出さない。数と文が食い違ったときに
    /// どちらが正しいか分からなくなる（<c>isOwnSpending</c> と同じ理由）。
    /// </summary>
    [Fact]
    public async Task WritesOnlyTheThreeThingsItActuallyHolds()
    {
        _failAfter = 1;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _pipeline.RunAsync([CreateSource("111", "222")]));

        var json = await File.ReadAllTextAsync(_paths.ImportStateFile);

        Assert.Contains("\"done\"", json, StringComparison.Ordinal);
        Assert.Contains("\"total\"", json, StringComparison.Ordinal);
        Assert.Contains("\"stoppedAt\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("hasProgress", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"text\"", json, StringComparison.Ordinal);
    }

    /// <summary>次に走らせて最後まで行けば、記録は消える。</summary>
    [Fact]
    public async Task ClearsTheTraceOnTheNextCompleteRun()
    {
        _failAfter = 1;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _pipeline.RunAsync([CreateSource("111", "222")]));

        Assert.True(_store.ImportState.Load().HasProgress);

        _failAfter = int.MaxValue;
        await _pipeline.RunAsync([CreateSource("111", "222")]);

        Assert.False(_store.ImportState.Load().HasProgress);
    }

    // ── BOOTH の不調で①が取れなかった商品（ユーザ判断 2026-09-23・#10「続きから」に残して取り直す）──

    private string CreateSourceIn(string name, string itemId)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"item_{itemId}.zip");
        File.WriteAllText(path, itemId);
        File.WriteAllText(
            path + ":Zone.Identifier",
            $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://booth.pm/ja/items/{itemId}\r\n");
        return folder;
    }

    /// <summary>
    /// 最後まで走っても、取れなかった商品とそのファイルは記録に残る。
    /// 前は数えるだけで、ファイルは商品にも未確定にも入らず黙って消えたように見えた。
    /// </summary>
    [Fact]
    public async Task KeepsItemsBoothFailedToServeAfterTheRunFinishes()
    {
        _broken.Add("222");
        var source = CreateSource("111", "222");

        var summary = await _pipeline.RunAsync([source]);

        Assert.Equal(1, summary.TemporaryFailures);
        var state = _store.ImportState.Load();
        Assert.True(state.HasProgress);
        Assert.False(state.WasInterrupted);
        var unfetched = Assert.Single(state.UnfetchedItems);
        Assert.Equal("222", unfetched.ItemId);
        Assert.Equal([Path.Combine(source, "item_222.zip")], unfetched.PathList);
        Assert.Equal(
            "前回の取り込みで 1 件はBOOTHの不調で取れませんでした。少し待ってから「続きから進む」で取り直せます",
            state.Text);

        // 「続きから進む」は、最後まで走った回なら取れなかったファイルだけを積む（全部を走査し直さない）
        Assert.Equal([Path.Combine(source, "item_222.zip")], state.ResumeTargets);
    }

    [Fact]
    public async Task ResumingFetchesTheFailedItemAndClearsTheRecord()
    {
        _broken.Add("222");
        await _pipeline.RunAsync([CreateSource("111", "222")]);

        _broken.Clear();
        await _pipeline.RunAsync(_store.ImportState.Load().ResumeTargets);

        Assert.NotNull(await _store.Items.LoadAsync("222"));
        Assert.False(_store.ImportState.Load().HasProgress);
    }

    /// <summary>別のフォルダを取り込んだだけで消すと、取り直す手が無くなる。</summary>
    [Fact]
    public async Task AnotherImportCarriesTheFailedItemsOver()
    {
        _broken.Add("222");
        await _pipeline.RunAsync([CreateSource("111", "222")]);

        await _pipeline.RunAsync([CreateSourceIn("other", "333")]);

        Assert.Equal("222", Assert.Single(_store.ImportState.Load().UnfetchedItems).ItemId);
    }

    /// <summary>ハッシュは控えに載っているが、取り直すまでは監視から「新しいファイル」に見える。</summary>
    [Fact]
    public async Task WatchCountsFailedFilesAsNewUntilFetched()
    {
        _broken.Add("222");
        var source = CreateSource("111", "222");
        await _pipeline.RunAsync([source]);

        var watch = await new FolderWatch(_store).FindNewAsync([source]);

        Assert.Equal([Path.Combine(source, "item_222.zip")], watch.NewFiles);
    }

    [Fact]
    public void InterruptedTextMentionsFailuresToo()
    {
        var state = new ImportState
        {
            Done = 1,
            Total = 3,
            Unfetched = [new UnfetchedItem { ItemId = "222", Paths = [@"D:\a.zip"] }],
        };

        Assert.Equal("前回は 1 / 3 件まで進んで中断しました（うち 1 件はBOOTHの不調で取れませんでした）", state.Text);
    }

    [Fact]
    public async Task WritesFailedItemsButNotWhatCanBeDerived()
    {
        _broken.Add("222");
        await _pipeline.RunAsync([CreateSource("111", "222")]);

        var json = await File.ReadAllTextAsync(_paths.ImportStateFile);

        Assert.Contains("\"unfetched\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("resumeTargets", json, StringComparison.Ordinal);
        Assert.DoesNotContain("wasInterrupted", json, StringComparison.Ordinal);
        Assert.DoesNotContain("pathList", json, StringComparison.Ordinal);
        Assert.DoesNotContain("unfetchedItems", json, StringComparison.Ordinal);
        Assert.DoesNotContain("scanning", json, StringComparison.Ordinal);
    }

    /// <summary>決まった段の知らせが来たところで取り消す（閉じる・中止を押すのと同じ）。時計に左右されない。</summary>
    private sealed class CancelAt(ImportPhase phase, CancellationTokenSource cancel) : IProgress<ImportProgress>
    {
        public void Report(ImportProgress value)
        {
            if (value.Phase == phase)
            {
                cancel.Cancel();
            }
        }
    }

    /// <summary>
    /// **走査・ID の特定の途中で閉じても、続きの対象が残る**（大容量の確かめ #2・2026-09-30）。
    /// 前は①で1件取れるまで何も書かなかったので、対象が空のまま残り、帯も起動時の続きも出なかった。
    /// </summary>
    [Theory]
    [InlineData(ImportPhase.Scanning)]
    [InlineData(ImportPhase.Resolving)]
    public async Task RemembersTheTargetsWhenClosedWhileScanning(ImportPhase phase)
    {
        var source = CreateSource("111", "222");
        using var cancel = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _pipeline.RunAsync([source], new CancelAt(phase, cancel), cancel.Token));

        var state = _store.ImportState.Load();
        Assert.True(state.HasProgress);
        Assert.Equal([source], state.ResumeTargets);
        Assert.Equal("前回の取り込みは途中で中断しました", state.Text);

        // 起動時の続きも同じ対象を積む
        Assert.Equal([source], LaunchImportTargets.Collect([], state));

        // 続きから進めて最後まで走れば、記録は消える
        await _pipeline.RunAsync(state.ResumeTargets);
        Assert.False(_store.ImportState.Load().HasProgress);
        Assert.Equal(2, Directory.GetFiles(_paths.ItemsDir, "*.json").Length);
    }

    /// <summary>
    /// 走査が済んだ後（②の途中）で閉じたら、走査の途中とは言わない。
    /// ①が全部済んでいれば失われた物は無いので、帯を出さない決まり（上の試験）のまま。
    /// </summary>
    [Fact]
    public async Task ForgetsTheScanOnceTheFetchBegins()
    {
        using var cancel = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _pipeline.RunAsync([CreateSource("111")], new CancelAt(ImportPhase.FetchingHtml, cancel), cancel.Token));

        var state = _store.ImportState.Load();
        Assert.False(state.Scanning);
        Assert.False(state.HasProgress);
    }

    /// <summary>
    /// 取る物が1件も無い周回（全部取得済み）でも、①に入るところで走査の途中を外す。
    /// 外さないと、その後の段で閉じた回に「途中で中断しました」と嘘をつく。
    /// </summary>
    [Fact]
    public async Task ForgetsTheScanEvenWhenNothingIsNew()
    {
        var source = CreateSource("111");
        await _pipeline.RunAsync([source]);

        // 説明のファイルを消すと、取得済みの商品が②へ戻る（①は通らない）。その②で閉じる
        File.Delete(_paths.ItemHtmlFile("111"));
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _pipeline.RunAsync([source], new CancelAt(ImportPhase.FetchingHtml, cancel), cancel.Token));

        var state = _store.ImportState.Load();
        Assert.False(state.Scanning);
        Assert.False(state.HasProgress);
    }
}

using System.IO.Compression;
using Chmonos.Core.Storage;

namespace Chmonos.Core.Tests;

/// <summary>バックアップの書き出しと戻し（#61）。戻すのは別の空の場所へ。</summary>
public sealed class BackupArchiveTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bam-backup-" + Guid.NewGuid().ToString("N")[..8]);

    private string Store => Path.Combine(_dir, "store");

    public BackupArchiveTests()
    {
        Directory.CreateDirectory(Path.Combine(Store, "items"));
        Directory.CreateDirectory(Path.Combine(Store, "images", "111"));
        File.WriteAllText(Path.Combine(Store, "settings.json"), "{}");
        File.WriteAllText(Path.Combine(Store, "items", "111.json"), "{\"id\":\"111\"}");
        File.WriteAllText(Path.Combine(Store, "images", "111", "a.webp"), "画像");
        File.WriteAllText(Path.Combine(Store, "items", "111.json.tmp"), "書きかけ");
        File.WriteAllText(Path.Combine(Store, "search-bridge.cache"), "索引");
        File.WriteAllText(Path.Combine(Store, "location.json"), "{}");

        // 外から使う API のトークン。書き出しを人に渡すとトークンまで渡るので入れない
        File.WriteAllText(Path.Combine(Store, "api.json"), "{\"token\":\"作り物\"}");

        // 許したソフトの一覧。許しはその PC の exe へ出した物で、別の PC へ戻すと人が見ていない許しが生き返る（plan 31）。
        // 名前空間の前の持ち主の記録も同じファイルに置く：exe のパスに Windows のユーザー名が入るので、書き出しに入れない（2026-11-29）
        File.WriteAllText(Path.Combine(Store, AppPaths.ApiClientsFileName),
            "{\"clients\":[],\"namespaceOwners\":[{\"namespace\":\"outfit-checker\",\"name\":\"作り物の道具\",\"exePath\":\"C:\\\\Users\\\\作り物\\\\Tool.exe\"}]}");

        // プロジェクトを調べた結果の控え。VPM の履歴は作り直せないので入れる（2026-11-12）
        Directory.CreateDirectory(Path.Combine(Store, AppPaths.UnityScansDirName));
        File.WriteAllText(Path.Combine(Store, AppPaths.UnityScansDirName, "0123456789ABCDEF.json"), "{}");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static List<string> EntriesOf(string zip)
    {
        using var archive = ZipFile.OpenRead(zip);
        return archive.Entries.Select(entry => entry.FullName).OrderBy(name => name, StringComparer.Ordinal).ToList();
    }

    [Fact]
    public void 計算し直せる物と戻すと害になる物は入れない()
    {
        var zip = Path.Combine(_dir, "backup.zip");

        var result = BackupArchive.Export(Store, zip, includeImages: true);

        Assert.Equal(["backup-info.json", "images/111/a.webp", "items/111.json", "settings.json", "unityscans/0123456789ABCDEF.json"], EntriesOf(zip));
        Assert.Equal(4, result.Files);
    }

    /// <summary>
    /// 途中で中止したら、書きかけの zip も .tmp も残さず、保存先にも手を付けない（公開前の点検 2026-10-01）。
    /// 1ファイル書いた所で止める（進み具合の知らせはその場で呼ばれる。Progress&lt;T&gt; と違って画面へ回さない）
    /// </summary>
    [Fact]
    public void 途中で中止すると_書きかけを残さず_保存先も変えない()
    {
        var zip = Path.Combine(_dir, "out", "stopped.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        var before = Directory.EnumerateFiles(Store, "*", SearchOption.AllDirectories)
            .ToDictionary(path => path, File.ReadAllText);
        using var stop = new CancellationTokenSource();

        Assert.ThrowsAny<OperationCanceledException>(() => BackupArchive.Export(
            Store, zip, includeImages: true, new StopAfterFirst(stop), stop.Token));

        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(zip)!));
        var after = Directory.EnumerateFiles(Store, "*", SearchOption.AllDirectories)
            .ToDictionary(path => path, File.ReadAllText);
        Assert.Equal(before, after);
    }

    /// <summary>
    /// 書いている間は保存先に途中の記録があり、書き終えたら消える（2026-10-07 ユーザ判断「次回片付ける」）。
    /// 途中でアプリが止まったとき、次の起動で書き出し先に残った .tmp を見つけるための記録
    /// </summary>
    [Fact]
    public void 書いている間だけ_途中の記録が保存先にある()
    {
        var zip = Path.Combine(_dir, "out", "with-record.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        var record = Path.Combine(Store, BackupWritingRecord.FileName);
        var seenWhileWriting = false;

        BackupArchive.Export(Store, zip, includeImages: true, new Watch(() => seenWhileWriting |= File.Exists(record)));

        Assert.True(seenWhileWriting);
        Assert.False(File.Exists(record));
        Assert.True(File.Exists(zip));
        Assert.DoesNotContain(BackupWritingRecord.FileName, EntriesOf(zip));
    }

    /// <summary>前の書き出しが途中で止まって記録が残っていたら、起動の片付けで書きかけを消し、記録も外す。</summary>
    [Fact]
    public void 途中で止まった書き出しの書きかけは_次の片付けで消える()
    {
        var temporary = Path.Combine(_dir, "out", "crashed.zip.tmp");
        Directory.CreateDirectory(Path.GetDirectoryName(temporary)!);
        File.WriteAllText(temporary, "書きかけ");
        BackupWritingRecord.Begin(Store, temporary);

        Assert.True(BackupWritingRecord.CleanUp(Store));

        Assert.False(File.Exists(temporary));
        Assert.False(File.Exists(Path.Combine(Store, BackupWritingRecord.FileName)));
    }

    /// <summary>片付ける所を渡されたら、自分では消さずにそこへ任せる（アプリはごみ箱へ送る。点検29・ユーザ判断 2026-11-20）</summary>
    [Fact]
    public void 片付ける所を渡されたら_書きかけはそこへ任せる()
    {
        var temporary = Path.Combine(_dir, "out", "crashed.zip.tmp");
        var bin = Path.Combine(_dir, "bin");
        Directory.CreateDirectory(Path.GetDirectoryName(temporary)!);
        Directory.CreateDirectory(bin);
        File.WriteAllText(temporary, "書きかけ");
        BackupWritingRecord.Begin(Store, temporary);

        Assert.True(BackupWritingRecord.CleanUp(Store, path => File.Move(path, Path.Combine(bin, Path.GetFileName(path)))));

        Assert.Equal("書きかけ", File.ReadAllText(Path.Combine(bin, "crashed.zip.tmp")));
        Assert.False(File.Exists(Path.Combine(Store, BackupWritingRecord.FileName)));
    }

    /// <summary>
    /// ごみ箱へ送れない（ごみ箱の無いドライブ・入りきらず完全に消すのを断った）なら、書きかけは消さずに残し、記録は外す。
    /// 次の起動でも送れないので、残すと起動のたびに試し、入りきらない大きさでは毎回 Windows が聞いてくる
    /// </summary>
    [Fact]
    public void ごみ箱へ送れなければ_書きかけは残して記録を外す()
    {
        var temporary = Path.Combine(_dir, "out", "usb.zip.tmp");
        Directory.CreateDirectory(Path.GetDirectoryName(temporary)!);
        File.WriteAllText(temporary, "書きかけ");
        BackupWritingRecord.Begin(Store, temporary);

        Assert.False(BackupWritingRecord.CleanUp(Store, _ => throw new Scanning.NotRecyclableException("ごみ箱を使えないドライブ")));

        Assert.True(File.Exists(temporary));
        Assert.False(File.Exists(Path.Combine(Store, BackupWritingRecord.FileName)));
    }

    /// <summary>
    /// 書きかけを消せなかった（ほかのアプリが開いている）ときは、記録を残して次の起動でまた試す（点検23）。
    /// 外すと、バックアップ1つ分の .tmp が手掛かりなしで残り続けた
    /// </summary>
    [Fact]
    public void 書きかけを消せなかったら記録を残し_次に消せたら外す()
    {
        var temporary = Path.Combine(_dir, "out", "locked.zip.tmp");
        Directory.CreateDirectory(Path.GetDirectoryName(temporary)!);
        File.WriteAllText(temporary, "書きかけ");
        BackupWritingRecord.Begin(Store, temporary);
        var record = Path.Combine(Store, BackupWritingRecord.FileName);

        using (new FileStream(temporary, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(BackupWritingRecord.CleanUp(Store));
            Assert.True(File.Exists(record));
        }

        Assert.True(BackupWritingRecord.CleanUp(Store));
        Assert.False(File.Exists(temporary));
        Assert.False(File.Exists(record));
    }

    /// <summary>書き出し先のフォルダが見えない（外付けを外している）ときは、書きかけが無いとは言えないので記録を残す。</summary>
    [Fact]
    public void 書き出し先のフォルダが見えなければ記録を残す()
    {
        BackupWritingRecord.Begin(Store, Path.Combine(_dir, "外した外付け", "gone.zip.tmp"));

        Assert.False(BackupWritingRecord.CleanUp(Store));

        Assert.True(File.Exists(Path.Combine(Store, BackupWritingRecord.FileName)));
    }

    /// <summary>フォルダは見えていて書きかけが無いなら、もう片付いているので記録を外す。</summary>
    [Fact]
    public void フォルダがあって書きかけが無ければ記録を外す()
    {
        var folder = Path.Combine(_dir, "out");
        Directory.CreateDirectory(folder);
        BackupWritingRecord.Begin(Store, Path.Combine(folder, "already.zip.tmp"));

        Assert.False(BackupWritingRecord.CleanUp(Store));

        Assert.False(File.Exists(Path.Combine(Store, BackupWritingRecord.FileName)));
    }

    /// <summary>記録は手で直せるので、名前が .zip.tmp で終わらない場所を書かれても消さない（記録だけ外す）。</summary>
    [Fact]
    public void 途中の記録に別の場所が書かれていても_消すのは書きかけの名前の物だけ()
    {
        var sentinel = Path.Combine(_dir, "out", "大事な物.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(sentinel)!);
        File.WriteAllText(sentinel, "消さない");
        BackupWritingRecord.Begin(Store, sentinel);

        Assert.False(BackupWritingRecord.CleanUp(Store));

        Assert.True(File.Exists(sentinel));
        Assert.False(File.Exists(Path.Combine(Store, BackupWritingRecord.FileName)));
    }

    private sealed class Watch(Action onReport) : IProgress<BackupProgress>
    {
        public void Report(BackupProgress value) => onReport();
    }

    private sealed class StopAfterFirst(CancellationTokenSource stop) : IProgress<BackupProgress>
    {
        public void Report(BackupProgress value) => stop.Cancel();
    }

    [Fact]
    public void 画像は選んだときだけ入れる()
    {
        var zip = Path.Combine(_dir, "no-images.zip");

        BackupArchive.Export(Store, zip, includeImages: false);

        Assert.DoesNotContain("images/111/a.webp", EntriesOf(zip));
    }

    /// <summary>
    /// 画像を入れないときも、自分で足した画像と改変の写真は入れる（ユーザ判断 2026-10-07）。
    /// BOOTH の画像は戻した後に取り直せるが、この2つは BOOTH に無いので、落とすと戻した後に消える
    /// </summary>
    [Fact]
    public void 画像を入れないときも_自分で足した画像と改変の写真は入れる()
    {
        Directory.CreateDirectory(Path.Combine(Store, "images", "_mods", "mod-0123abcd"));
        File.WriteAllText(Path.Combine(Store, "images", "111", "user-3f9c1b7e.webp"), "自分で足した画像");
        File.WriteAllText(Path.Combine(Store, "images", "_mods", "mod-0123abcd", "user-0a1b2c3d.webp"), "改変の写真");
        var zip = Path.Combine(_dir, "no-booth-images.zip");

        BackupArchive.Export(Store, zip, includeImages: false);

        var entries = EntriesOf(zip);
        Assert.Contains("images/111/user-3f9c1b7e.webp", entries);
        Assert.Contains("images/_mods/mod-0123abcd/user-0a1b2c3d.webp", entries);
        Assert.DoesNotContain("images/111/a.webp", entries);
    }

    /// <summary>
    /// 共通素体に付けた画像（<c>images/_bases</c>・ユーザ判断 2026-11-20）も、画像を入れない書き出しに入り、戻すと同じ場所に戻る。
    /// BOOTH に無い絵なので、落とすと戻した後に消える。名前が <c>user-</c> で始まることで入る
    /// </summary>
    [Fact]
    public void 画像を入れないときも_共通素体の画像は入り_戻すと同じ場所に戻る()
    {
        var paths = new AppPaths(Store);
        Directory.CreateDirectory(paths.BaseImagesDir);
        File.WriteAllText(Path.Combine(paths.BaseImagesDir, "user-0a1b2c3d.webp"), "素体の画像");
        var zip = Path.Combine(_dir, "no-booth-images-bases.zip");

        BackupArchive.Export(Store, zip, includeImages: false);

        Assert.Contains("images/_bases/user-0a1b2c3d.webp", EntriesOf(zip));

        var destination = Path.Combine(_dir, "restored-bases");
        BackupArchive.Restore(zip, destination);
        Assert.Equal("素体の画像", File.ReadAllText(Path.Combine(new AppPaths(destination).BaseImagesDir, "user-0a1b2c3d.webp")));
    }

    [Fact]
    public void 保存先の中に書き出しても自分自身は入れない()
    {
        var zip = Path.Combine(Store, "inside.zip");

        BackupArchive.Export(Store, zip, includeImages: false);

        Assert.DoesNotContain(EntriesOf(zip), name => name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void 空の場所へ戻すと中身がそろう()
    {
        var zip = Path.Combine(_dir, "backup.zip");
        BackupArchive.Export(Store, zip, includeImages: true);
        var destination = Path.Combine(_dir, "restored");

        var files = BackupArchive.Restore(zip, destination);

        Assert.Equal(4, files);
        Assert.Equal("{\"id\":\"111\"}", File.ReadAllText(Path.Combine(destination, "items", "111.json")));
        Assert.True(File.Exists(Path.Combine(destination, AppPaths.UnityScansDirName, "0123456789ABCDEF.json")));
        Assert.True(StoreLocation.LooksLikeStore(destination));
        Assert.False(File.Exists(Path.Combine(destination, BackupArchive.InfoFileName)));
    }

    [Fact]
    public void 空でない場所には戻さない()
    {
        var zip = Path.Combine(_dir, "backup.zip");
        BackupArchive.Export(Store, zip, includeImages: false);

        // 今の保存先に重ねると混ざる
        Assert.Throws<IOException>(() => BackupArchive.Restore(zip, Store));
    }

    /// <summary>
    /// 名前のぶつからない物だけが入った場所へも戻さない（2026-11-28 の点検：上の試験は同じ名前のファイルに当たる別の例外でも通り、
    /// 空かの確かめを外しても落ちなかった）。戻すと関係の無い物と混ざる。断ったら何も書かない
    /// </summary>
    [Fact]
    public void 関係の無い物だけがある場所にも戻さず_何も書かない()
    {
        var zip = Path.Combine(_dir, "backup.zip");
        BackupArchive.Export(Store, zip, includeImages: false);
        var destination = Path.Combine(_dir, "other");
        Directory.CreateDirectory(destination);
        File.WriteAllText(Path.Combine(destination, "memo.txt"), "関係の無い物");

        Assert.Throws<IOException>(() => BackupArchive.Restore(zip, destination));

        Assert.Equal(["memo.txt"], Directory.EnumerateFileSystemEntries(destination).Select(entry => Path.GetFileName(entry)!).ToArray());
    }

    /// <summary>
    /// よけた壊れた記録（items/_broken）は書き出しに入れ、戻すと同じ場所に戻る。そこにしか無い入力があるため（BackupArchive.IsLeftOut のコメント・data-model.md）。
    /// 2026-11-28 の点検で、書き出しから外しても落ちる試験が無かった
    /// </summary>
    [Fact]
    public void よけた壊れた記録は書き出しに入り_戻すと同じ場所に戻る()
    {
        Directory.CreateDirectory(Path.Combine(Store, "items", "_broken"));
        File.WriteAllText(Path.Combine(Store, "items", "_broken", "111-20261128-120000.json"), "{ 壊れた");
        var zip = Path.Combine(_dir, "backup.zip");

        BackupArchive.Export(Store, zip, includeImages: false);

        Assert.Contains("items/_broken/111-20261128-120000.json", EntriesOf(zip));
        var destination = Path.Combine(_dir, "restored");
        BackupArchive.Restore(zip, destination);
        Assert.Equal("{ 壊れた", File.ReadAllText(Path.Combine(destination, "items", "_broken", "111-20261128-120000.json")));
    }

    /// <summary>
    /// 戻すが途中で止まったら、展開した物を消す（2026-10-01）。残すと展開先が空でなくなり、
    /// 同じ場所へ戻し直すと断られた（作り物の2GBで、半分で止めると 44,014 ファイルが残った）。
    /// </summary>
    [Fact]
    public void 戻すが途中で止まると_展開した物を消し_同じ場所へ戻し直せる()
    {
        var zip = Path.Combine(_dir, "backup.zip");
        BackupArchive.Export(Store, zip, includeImages: true);
        var destination = Path.Combine(_dir, "restored");
        using var stop = new CancellationTokenSource();

        Assert.ThrowsAny<OperationCanceledException>(() => BackupArchive.Restore(zip, destination, new StopAfterFirst(stop), stop.Token));

        // 作った展開先ごと消える
        Assert.False(Directory.Exists(destination));
        Assert.Equal(4, BackupArchive.Restore(zip, destination));
    }

    /// <summary>選んだ空のフォルダは消さずに、空に戻す（人が作って選んだフォルダなので）。</summary>
    [Fact]
    public void 選んだ空のフォルダへ戻すのが途中で止まると_フォルダは残して空に戻す()
    {
        var zip = Path.Combine(_dir, "backup.zip");
        BackupArchive.Export(Store, zip, includeImages: true);
        var destination = Path.Combine(_dir, "chosen");
        Directory.CreateDirectory(destination);
        using var stop = new CancellationTokenSource();

        Assert.ThrowsAny<OperationCanceledException>(() => BackupArchive.Restore(zip, destination, new StopAfterFirst(stop), stop.Token));

        Assert.True(Directory.Exists(destination));
        Assert.True(StoreLocation.IsEmpty(destination));
    }

    [Fact]
    public void このアプリのバックアップでないzipは戻さない()
    {
        var zip = Path.Combine(_dir, "other.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(archive.CreateEntry("readme.txt").Open());
            writer.Write("別物");
        }

        Assert.False(BackupArchive.LooksLikeBackup(zip));
        Assert.Throws<InvalidDataException>(() => BackupArchive.Restore(zip, Path.Combine(_dir, "x")));
    }

    /// <summary>zip を作る（中の名前と中身）。手を入れた zip・別の道具で作った zip を戻す試験に使う。</summary>
    private string MakeZip(string name, params (string Entry, string Text)[] entries)
    {
        var zip = Path.Combine(_dir, name);
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        foreach (var (entry, text) in entries)
        {
            using var writer = new StreamWriter(archive.CreateEntry(entry).Open());
            writer.Write(text);
        }

        return zip;
    }

    /// <summary>
    /// 書き出しで入れない物（書き出しの途中の記録・写しかけの印）は、zip に入っていても戻さない（外部の点検 2026-10-07）。
    /// 書き出しの途中の記録が戻ると、次の起動の片付けが、記録の指す保存先の外のファイルを消しに行った
    /// </summary>
    [Fact]
    public void 書き出しの途中の記録と写しかけの印は戻さない()
    {
        var victim = Path.Combine(_dir, "使う人の.zip.tmp");
        File.WriteAllText(victim, "大事");
        var zip = MakeZip("crafted.zip",
            ("settings.json", "{}"),
            (BackupWritingRecord.FileName, $"{{\"temporaryFile\": {System.Text.Json.JsonSerializer.Serialize(victim)}}}"),
            (UnfinishedCopy.MarkerName, "{}"));
        var destination = Path.Combine(_dir, "restored");

        BackupArchive.Restore(zip, destination);
        BackupWritingRecord.CleanUp(destination);

        Assert.False(File.Exists(Path.Combine(destination, BackupWritingRecord.FileName)));
        Assert.False(UnfinishedCopy.IsAt(destination));
        Assert.True(File.Exists(victim));
    }

    /// <summary>戻すと危ない名前（代替データストリーム・予約名・末尾の点）が入っていれば、何も書かずに断る。</summary>
    [Theory]
    [InlineData("items/111.json:hidden")]
    [InlineData("images/CON.txt")]
    [InlineData("items/x.json.")]
    public void 戻すと危ない名前が入っていれば_何も書かずに断る(string bad)
    {
        var zip = MakeZip("odd.zip", ("settings.json", "{}"), (bad, "x"));
        var destination = Path.Combine(_dir, "restored");

        Assert.Throws<InvalidDataException>(() => BackupArchive.Restore(zip, destination));

        Assert.False(Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination, "*", SearchOption.AllDirectories).Any());
    }

    /// <summary>
    /// 最後のファイルを書いている間に押された中止でも、場所を記録しない（外部の点検 2026-10-07）。
    /// 前は中止をファイルの頭でしか見ず、最後の1つの後は見ないまま場所を記録して開き直していた
    /// </summary>
    [Fact]
    public void 最後のファイルの後に中止されたら_場所を記録しない()
    {
        // 最後の項目が本物のファイルの zip（頭の確かめで止まる項目が後に無い）
        var zip = MakeZip("last-is-file.zip", ("settings.json", "{}"), ("items/111.json", "{}"));
        var destination = Path.Combine(_dir, "restored");
        using var cancel = new CancellationTokenSource();
        var committed = false;

        Assert.ThrowsAny<OperationCanceledException>(() => BackupArchive.Restore(
            zip,
            destination,
            new SyncProgress<BackupProgress>(report =>
            {
                if (report.Done == 2)
                {
                    cancel.Cancel();
                }
            }),
            cancel.Token,
            commit: () => committed = true));

        Assert.False(committed);
    }

    /// <summary>最後のファイルを書いている間に押された中止でも、前の zip を置き換えない。</summary>
    [Fact]
    public void 最後のファイルの後に中止されたら_前の書き出しを残す()
    {
        var zip = Path.Combine(_dir, "backup.zip");
        BackupArchive.Export(Store, zip, includeImages: true);
        var before = File.ReadAllBytes(zip);
        var total = 0;
        BackupArchive.Export(Store, Path.Combine(_dir, "count.zip"), includeImages: true, new SyncProgress<BackupProgress>(_ => total++));
        using var cancel = new CancellationTokenSource();
        var seen = 0;

        Assert.ThrowsAny<OperationCanceledException>(() => BackupArchive.Export(
            Store,
            zip,
            includeImages: true,
            new SyncProgress<BackupProgress>(_ =>
            {
                if (++seen == total)
                {
                    cancel.Cancel();
                }
            }),
            cancel.Token));

        Assert.Equal(before, File.ReadAllBytes(zip));
        Assert.Empty(Directory.EnumerateFiles(_dir, "*.tmp"));
    }

    /// <summary>開けない形式の物は、展開する前に断る。印の名前は大文字小文字を分けない（展開すると同じファイルになる）。</summary>
    [Theory]
    [InlineData("format.json", "{ \"formatVersion\": 9999 }", "新しいバージョンのChmonosで作ったバックアップです。")]
    [InlineData("Format.JSON", "{ \"formatVersion\": 9999 }", "新しいバージョンのChmonosで作ったバックアップです。")]
    [InlineData("format.json", "壊れた印", "バックアップの形式を確認できませんでした。")]
    public void 開けない形式のバックアップは_何も書かずに断る(string name, string marker, string message)
    {
        var zip = MakeZip("format.zip", ("settings.json", "{}"), (name, marker));
        var destination = Path.Combine(_dir, "restored");
        var committed = false;

        var refused = Assert.Throws<BackupFormatException>(() => BackupArchive.Restore(zip, destination, commit: () => committed = true));

        Assert.StartsWith(message, refused.Message, StringComparison.Ordinal);
        Assert.False(committed);
        Assert.False(Directory.Exists(destination));
    }

    [Fact]
    public void 今の版と前の版のバックアップは戻せる()
    {
        foreach (var version in new[] { 1, StoreFormat.Current })
        {
            var zip = MakeZip($"v{version}.zip", ("settings.json", "{}"), ("format.json", $"{{\"formatVersion\":{version}}}"));
            var destination = Path.Combine(_dir, $"restored-{version}");

            BackupArchive.Restore(zip, destination);

            Assert.True(File.Exists(Path.Combine(destination, "settings.json")));
        }
    }

    /// <summary>
    /// 書き出しの一時ファイルと同じ名前の物が既にあれば、上書きも削除もしない（外部の点検 2026-10-07）。
    /// 前は上書きして作り、失敗したら消していた
    /// </summary>
    [Fact]
    public void 一時ファイルと同じ名前の物があっても_上書きも削除もしない()
    {
        var zip = Path.Combine(_dir, "backup.zip");
        File.WriteAllText(zip + ".tmp", "使う人の物");

        BackupArchive.Export(Store, zip, includeImages: true);

        Assert.Equal("使う人の物", File.ReadAllText(zip + ".tmp"));
        Assert.True(File.Exists(zip));
        Assert.Empty(Directory.EnumerateFiles(_dir, "backup.zip.*.tmp"));
    }

    /// <summary>書きかけの記録が書き出しの一時ファイルの形でない名前を指していれば、消さない。</summary>
    [Fact]
    public void 書きかけの片付けは_書き出しの一時ファイルの形の名前しか消さない()
    {
        var other = Path.Combine(_dir, "使う人の.tmp");
        File.WriteAllText(other, "大事");
        File.WriteAllText(Path.Combine(Store, BackupWritingRecord.FileName),
            $"{{\"temporaryFile\": {System.Text.Json.JsonSerializer.Serialize(other)}}}");

        BackupWritingRecord.CleanUp(Store);

        Assert.True(File.Exists(other));
        Assert.True(BackupWritingRecord.IsWritingName("backup.zip.tmp"));
        Assert.True(BackupWritingRecord.IsWritingName("backup.zip.1a2b3c4d.tmp"));
        Assert.False(BackupWritingRecord.IsWritingName("backup.tmp"));
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}

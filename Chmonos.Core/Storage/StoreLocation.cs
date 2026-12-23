using System.Text.Json;

namespace Chmonos.Core.Storage;

/// <summary>
/// どこに保存するかを覚えておくファイル（<c>location.json</c>）の中身。
/// </summary>
public sealed record StoreLocationFile
{
    /// <summary>保存先の絶対パス。</summary>
    public required string Root { get; init; }
}

/// <summary>保存先がどこから来たか。見つからなかったときの出し方を変えるために持つ。</summary>
public enum StoreRootSource
{
    /// <summary>既定（<c>%LOCALAPPDATA%\Chmonos</c>）。</summary>
    Default,

    /// <summary>設定画面で選ばれた場所（<c>location.json</c>）。</summary>
    Configured,

    /// <summary>環境変数で差し替えられた場所。</summary>
    Environment,
}

public sealed record StoreRoot(string Path, StoreRootSource Source);

/// <summary>
/// 保存先の場所そのものを覚えておく仕組み。
///
/// この1件だけは保存先の中に置けない（場所を知るために場所を読む必要が出る）ので、
/// 既定の場所に置く。データをDドライブへ移しても
/// <c>%LOCALAPPDATA%\Chmonos\</c> はこのファイルのためだけに残る。
///
/// レジストリを使わないのは「アプリを介さず開いて読める」方針に合わせるため。
/// </summary>
public static class StoreLocation
{
    /// <summary>既定の保存先。<c>location.json</c> もここに置く。</summary>
    // に BoothAssetManager から改名（公式の BOOTH Library Manager と取り違えられないよう・docs/research/booth-terms.md）。
    // v1.0.0 より前の名前なので、古い名前のフォルダは読み替えない。持っている人は手でフォルダ名を変える
    //
    // 環境変数 CHMONOS_DEFAULT_HOME があれば、そこを既定の場所として扱う（location.json もそこに置く）。
    // 引越しの最後の「location.json を書き換えて開き直す」は、置き場が本番に固定だと試験で通せなかった。
    // CHMONOS_HOME では足りない：あれは location.json を読まずに保存先を決める逃げ道で、場所を変える操作も塞ぐ。
    // 既定の保存先ごと差し替えるのは、location.json が無い・読めないときに落ちる先も本番にしないため
    public static string DefaultRoot => DefaultRootOverride ?? System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Chmonos");

    public static string LocationFile => System.IO.Path.Combine(DefaultRoot, "location.json");

    /// <summary>既定の場所を差し替えている（試験・確かめの道具）ときの場所。差し替えていなければ null。</summary>
    private static string? DefaultRootOverride
        => Environment.GetEnvironmentVariable(AppPaths.DefaultRootVariable) is { } value && !string.IsNullOrWhiteSpace(value)
            ? System.IO.Path.GetFullPath(value.Trim())
            : null;

    /// <summary>既定の場所を環境変数で差し替えているか（試験・確かめの道具の起動。窓の題に写しの名前を出すのに使う）。</summary>
    public static bool IsDefaultRootOverridden => DefaultRootOverride is not null;

    /// <summary>
    /// 利用者の本当の保存先（<c>location.json</c> の指す先・既定の場所）を使ってよいプロセスか。
    /// **立てるのはアプリ本体だけ**（<c>App</c> が、入口が自分の実行ファイルのときに、起動の最初に立てる）。既定は使わせない。
    ///
    /// 試験や確かめの道具はアプリの一式（<c>AppServiceContainer</c>・<c>MainViewModel</c>）をそのまま組むので、
    /// 環境変数を入れ忘れる・入れる順番を誤ると、本当の保存先を開いて、起動時の取り込みと BOOTH への取り直しまで走らせてしまう。
    /// に実際に起きた：道具の作りかけの版が友人のデータの写し（本番の location.json が指していた）を開き、
    /// 商品19件を BOOTH から取り直した。気を付けるのではなく、指定が無ければ止まるようにする
    /// </summary>
    public static bool AllowsUserStore { get; set; }

    /// <summary>
    /// 保存先を決める。優先順位は 環境変数 &gt; <c>location.json</c> &gt; 既定。
    /// 環境変数が無いのに <see cref="AllowsUserStore"/> も立っていなければ、例外で止める。
    ///
    /// 環境変数を一番上にしているのは、動作確認のときに本物へ触らないための逃げ道だから。
    /// 設定より弱いと、その逃げ道が塞がれてしまう。
    /// </summary>
    public static StoreRoot Resolve()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable(AppPaths.RootVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            return new StoreRoot(System.IO.Path.GetFullPath(fromEnvironment.Trim()), StoreRootSource.Environment);
        }

        // 既定の場所を差し替えていれば、location.json もその落ち先も本番ではないので、印が無くても進めてよい
        if (!AllowsUserStore && DefaultRootOverride is null)
        {
            throw new InvalidOperationException(
                "保存先が指定されていません。アプリ本体以外（試験・確かめの道具）は、環境変数 "
                + AppPaths.RootVariable + " で保存先を指定してから使ってください。"
                + "指定が無いと、利用者の本当の保存先（location.json の指す先）を開いてしまいます。");
        }

        if (Read() is { } configured)
        {
            return new StoreRoot(configured, StoreRootSource.Configured);
        }

        return new StoreRoot(DefaultRoot, StoreRootSource.Default);
    }

    /// <summary>設定された保存先。無ければ null（＝既定を使う）。</summary>
    public static string? Read()
    {
        try
        {
            if (!File.Exists(LocationFile))
            {
                return null;
            }

            var parsed = JsonSerializer.Deserialize<StoreLocationFile>(
                File.ReadAllText(LocationFile), JsonStore.Options);

            return string.IsNullOrWhiteSpace(parsed?.Root)
                ? null
                : System.IO.Path.GetFullPath(parsed.Root.Trim());
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            // 読めなければ既定に落とす。ここで止めると、手で壊したときに起動できなくなる
            return null;
        }
    }

    /// <summary>保存先を覚える。既定と同じ場所なら覚えずに消す（余計なファイルを残さない）。</summary>
    public static void Save(string root)
    {
        EnsureMayWriteLocationFile();
        var full = System.IO.Path.GetFullPath(root);

        if (string.Equals(full.TrimEnd(System.IO.Path.DirectorySeparatorChar),
                DefaultRoot.TrimEnd(System.IO.Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
        {
            // Clear と違い、消せなければ投げる。古い場所を指したまま引越しが元を消すと、次の起動が無くなった場所を開こうとする
            if (File.Exists(LocationFile))
            {
                File.Delete(LocationFile);
            }

            return;
        }

        Directory.CreateDirectory(DefaultRoot);
        // 運び終えて門を閉じたままの所で書くので、門を通さない（JsonStore.WriteOutsideStore）
        JsonStore.WriteOutsideStore(LocationFile, new StoreLocationFile { Root = full });
    }

    public static void Clear()
    {
        EnsureMayWriteLocationFile();
        try
        {
            if (File.Exists(LocationFile))
            {
                File.Delete(LocationFile);
            }
        }
        catch (IOException)
        {
            // 消せなくても動作は変わらない（次に Save で上書きされる）
        }
    }

    /// <summary>
    /// 本番の <c>location.json</c> を書いてよいかを、書く前に確かめる。だめなら例外で止める。
    ///
    /// 書いてよいのは、既定の場所を差し替えている（書く先が本番ではない）か、
    /// アプリ本体（<see cref="AllowsUserStore"/>）が <c>CHMONOS_HOME</c> なしで動いているときだけ。
    /// 引越しと戻すは、成功すると Core の命令の中で <c>location.json</c> を書く。試験がその命令を通すと、
    /// 気を付けていなければ本番の指す先（ユーザが普段使う写し）を書き換えてしまう。読む側の守り（<see cref="Resolve"/>）と同じく、
    /// 気を付けるのではなく止まるようにする。<c>CHMONOS_HOME</c> で動く写しは <c>location.json</c> を読まないので、書いても害しか無い
    /// </summary>
    private static void EnsureMayWriteLocationFile()
    {
        if (!MayWriteLocationFile(
                AllowsUserStore,
                defaultRootOverridden: DefaultRootOverride is not null,
                rootFromEnvironment: !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(AppPaths.RootVariable))))
        {
            throw new InvalidOperationException(
                "本番の location.json は、アプリ本体が " + AppPaths.RootVariable + " なしで動いているときだけ書けます。"
                + "試験・確かめの道具は、環境変数 " + AppPaths.DefaultRootVariable + " で置き場を差し替えてください。");
        }
    }

    /// <summary>
    /// 書いてよいかの決まりだけを切り出したもの。試験はここを見る
    /// （決まりを外して確かめるとき、Save を通すと本番の location.json を書いてしまうため）。
    /// </summary>
    internal static bool MayWriteLocationFile(bool allowsUserStore, bool defaultRootOverridden, bool rootFromEnvironment)
        => defaultRootOverridden || (allowsUserStore && !rootFromEnvironment);

    /// <summary>
    /// そこに既にライブラリがあるか。
    /// 商品が1件も無くても、こちらの管理ファイルがあれば「使われている場所」と見る。
    /// </summary>
    public static bool LooksLikeStore(string root)
    {
        if (!Directory.Exists(root))
        {
            return false;
        }

        // 引越し・戻すの途中で止まった写しかけは、管理ファイルがあっても商品の大半が欠けている。
        // ライブラリと見ると「選んだ場所のデータを使う」で欠けたライブラリへ切り替わった
        if (UnfinishedCopy.IsAt(root))
        {
            return false;
        }

        var paths = new AppPaths(root);

        return Directory.Exists(paths.ItemsDir)
            || File.Exists(paths.SettingsFile)
            || File.Exists(paths.UserTagsFile);
    }

    /// <summary>保存先を選んだときに、その中に作るフォルダの名前。</summary>
    public const string FolderName = "Chmonos";

    /// <summary>
    /// 選んだ場所から、実際に使う保存先を決める。
    ///
    /// **選んだ場所そのものではなく、その中の「Chmonos」を使う。**そのまま使うと、
    /// ドキュメントやドライブの直下を選んだとき、そこに十数個のフォルダとJSONが散らばる。
    /// 友人は「選んだフォルダの中に1階層作ってくれる」と思って選んでいた。
    /// 既にライブラリがある場所と、名前が既に「Chmonos」の場所は、そのまま使う。
    /// </summary>
    public static string RootFor(string picked)
    {
        var trimmed = System.IO.Path.TrimEndingDirectorySeparator(picked);

        // 写しかけの場所もそのまま返す。置き換えの写しかけは名前が「Chmonos」とは限らず、中に作る先を返すと写しかけに気付けない
        return LooksLikeStore(trimmed)
            || UnfinishedCopy.IsAt(trimmed)
            || string.Equals(System.IO.Path.GetFileName(trimmed), FolderName, StringComparison.OrdinalIgnoreCase)
                ? trimmed
                : System.IO.Path.Combine(trimmed, FolderName);
    }

    /// <summary>
    /// そのフォルダが空か（引越しの提案を出すかの判断に使う）。
    /// 既定の場所の <c>location.json</c> は数えない。数えると、既定の場所から引っ越した後、そこへ二度と戻せない
    /// </summary>
    public static bool IsEmpty(string root)
        => !Directory.Exists(root) || !Directory.EnumerateFileSystemEntries(root).Any(entry => !IsLocationFile(entry));

    /// <summary>
    /// 既定の場所に置く、今の保存先を指すファイルか。その場所のライブラリの一部ではない。
    /// 名前だけでは決めない（ほかの場所に在る同じ名前の物は、使う人の物かもしれない）
    /// </summary>
    internal static bool IsLocationFile(string path)
        => string.Equals(System.IO.Path.GetFileName(path), System.IO.Path.GetFileName(LocationFile), StringComparison.OrdinalIgnoreCase)
            && System.IO.Path.GetDirectoryName(path) is { } folder
            && FolderIdentity.IsSame(folder, DefaultRoot);
}

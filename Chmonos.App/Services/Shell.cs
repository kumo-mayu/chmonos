using System.Diagnostics;
using System.IO;
using Chmonos.Core.Services;

namespace Chmonos.App.Services;

/// <summary>
/// 外部のアプリへ渡す操作をここに集める。
///
/// 同じ try/catch が7画面に散っていたのでまとめた。
/// 開けなくてもアプリは動き続けるべきなので、失敗は握り潰す
/// （ブラウザが無い・関連付けが壊れている、はこちらで直せない）。
/// </summary>
public static class Shell
{
    /// <summary>
    /// URLを既定のブラウザで開く。**http と https の URL だけを開く**（2026-10-06 外部の点検・L106）。
    ///
    /// 開き方は OS の関連付けに任せる（UseShellExecute）ので、渡した文字列が実行ファイルの場所・<c>file:</c>・
    /// 独自の形（<c>ms-settings:</c> など）なら、それがそのまま起動される。URL は手で直せる JSON や説明文からも来るので、
    /// ここ1か所で形を見て、ほかは断る。渡すのは解釈し直した形（<see cref="Uri.AbsoluteUri"/>）で、元の文字列ではない。
    /// </summary>
    /// <returns>開くよう渡したか（形が合わなければ false）。</returns>
    public static bool OpenUrl(string? url)
    {
        if (ToWebUrl(url) is not { } web)
        {
            return false;
        }

        TryStart(new ProcessStartInfo { FileName = web, UseShellExecute = true });
        return true;
    }

    /// <summary>ブラウザへ渡してよい URL なら、解釈し直した形。http/https で、ホストのある絶対 URL だけ。</summary>
    internal static string? ToWebUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.IsUnc
            || uri.Host.Length == 0)
        {
            return null;
        }

        return uri.AbsoluteUri;
    }

    /// <summary>
    /// アプリと一緒に配った文書（ライセンスなど）を、メモ帳で開く（外部の点検 2026-10-07）。
    /// 開くのはアプリの置き場所にある、こちらで決めた名前のファイルだけ。拡張子の無い LICENSE もあるので、
    /// 関連付けに任せずメモ帳を名指しする。無ければ false
    /// </summary>
    public static bool OpenBundledText(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, Path.GetFileName(fileName));
        if (!File.Exists(path))
        {
            return false;
        }

        var startInfo = new ProcessStartInfo { FileName = "notepad.exe", UseShellExecute = false };
        startInfo.ArgumentList.Add(path);
        TryStart(startInfo);
        return true;
    }

    /// <summary>
    /// 外のアプリを起こす所の差し替え（試験だけが使う）。試験が本物のブラウザを開かずに、何が渡されたかを見るため。
    /// 流れごとに持つので、並んで走るほかの試験の起動は拾わない
    /// </summary>
    internal static readonly AsyncLocal<Action<ProcessStartInfo>?> StartOverride = new();

    /// <summary>
    /// エクスプローラで開く（ユーザ指示 2026-09-14）。
    /// <list type="bullet">
    /// <item>フォルダは**そのフォルダ自体**を開く（中が見える状態）。A/B/C/D で B を開いたら C が見える。
    /// 前は親を開いてフォルダを選んでいたので、開いたつもりの中身が見えなかった</item>
    /// <item>zip は**中が見える状態**で開く。アーカイブでも、利用者の感覚ではフォルダなので</item>
    /// <item>それ以外のファイルは、含んでいるフォルダを開いてそのファイルを選ぶ</item>
    /// <item>消えている場合は親フォルダを開く（何も起きないよりは辿れる）</item>
    /// </list>
    /// 在るかは画面のスレッドの外で見る（技術的負債 4-2：外付けやネットワークだと確かめるだけで数秒かかる）。
    /// </summary>
    public static void Reveal(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            Task.Run(() => RevealCore(path)).Forget();
        }
    }

    /// <summary>
    /// <see cref="Reveal"/> と同じ開き方で、開く先があったかを返す。
    /// 外付けを外すと、記録の場所も親フォルダも無く黙って何も起きない。押した人に「見つかりません」を言うための版
    /// </summary>
    public static Task<bool> TryRevealAsync(string? path)
        => string.IsNullOrWhiteSpace(path) ? Task.FromResult(false) : Task.Run(() => RevealCore(path));

    /// <summary>
    /// ファイルを含んでいるフォルダを開き、そのファイルを選んだ状態にする。zip でも中には入らない
    /// （<see cref="TryRevealAsync"/> は zip の中を見せる。書き出したバックアップの zip は「どこにできたか」を見せたいので、こちら）。
    /// ファイルが消えていれば親フォルダを開く。どちらも無ければ false。
    /// </summary>
    public static Task<bool> TrySelectAsync(string? path)
        => string.IsNullOrWhiteSpace(path) ? Task.FromResult(false) : Task.Run(() => SelectCore(path));

    private static bool SelectCore(string path)
    {
        // フォルダも選んだ状態で開く（統計の「空けられる場所」に、zip を展開したフォルダの行がある）
        if (File.Exists(path) || Directory.Exists(path))
        {
            OpenInExplorer($"/select,\"{path}\"");
            return true;
        }

        var directory = Path.GetDirectoryName(path);
        if (Directory.Exists(directory))
        {
            OpenInExplorer($"\"{directory}\"");
            return true;
        }

        return false;
    }

    /// <summary>
    /// <see cref="TryRevealAsync"/> と同じ開き方で、その場所が在るときだけ開く（親フォルダへ代わりに開かない）。
    /// 外から使う API は「無い」を答えで伝えるので、近くを開いて「開けた」にしない（点検39：在るかを確かめた後に消えると親を開いた）
    /// </summary>
    public static Task<bool> TryRevealExactAsync(string? path)
        => string.IsNullOrWhiteSpace(path) ? Task.FromResult(false) : Task.Run(() => (File.Exists(path) || Directory.Exists(path)) && RevealCore(path, allowParent: false));

    private static bool RevealCore(string path) => RevealCore(path, allowParent: true);

    private static bool RevealCore(string path, bool allowParent)
    {
        if (Directory.Exists(path))
        {
            OpenInExplorer($"\"{path}\"");
            return true;
        }

        if (File.Exists(path))
        {
            // zip は explorer に場所として渡すと、関連付け（7-Zip など）に関係なく中を開く
            OpenInExplorer(path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? $"\"{path}\"" : $"/select,\"{path}\"");
            return true;
        }

        var directory = Path.GetDirectoryName(path);
        if (allowParent && Directory.Exists(directory))
        {
            OpenInExplorer($"\"{directory}\"");
            return true;
        }

        return false;
    }

    /// <summary>
    /// ほかのソフトの情報の URL の値を押した時（docs/spec/local-api-extensions-api.md「URL の型」）。http・https はブラウザ、
    /// <c>file:///</c> はフォルダを開くだけ（<see cref="RevealLocalLinkAsync"/>）。値は外のソフトが書くので、押しただけで手元の物を起動させない。
    /// 開く直前に書かれた字から判定し直す（画面に出した後にファイルが書き換わっても、古い判定で開かない）
    /// </summary>
    /// <returns>開くよう渡したか。</returns>
    public static Task<bool> OpenExtensionLinkAsync(string? shown)
        => ExtensionLinks.Parse(shown) switch
        {
            { Kind: ExtensionLinkKind.Web } web => Task.FromResult(OpenUrl(web.Target)),
            { Kind: ExtensionLinkKind.LocalFile } local => RevealLocalLinkAsync(local.Shown),
            _ => Task.FromResult(false),
        };

    /// <summary>
    /// <c>file:///</c> の先を、エクスプローラで見せる（右クリックの「フォルダを開く」も同じ）。フォルダはそのフォルダを開き、ファイルは
    /// 含むフォルダを開いて選んだ状態にする（zip も中へ入らない。<see cref="Reveal"/> は zip を explorer に場所として渡すが、
    /// 外のソフトが書いた値ではファイルを explorer に直に渡す形を作らない）。無ければ親フォルダ、それも無ければ false。
    /// 在るかは画面のスレッドの外で見る（外付けやネットワークだと数秒かかる）
    /// </summary>
    public static Task<bool> RevealLocalLinkAsync(string? shown)
        => ExtensionLinks.Parse(shown) is { Kind: ExtensionLinkKind.LocalFile } link
            ? Task.Run(() => RevealLocalCore(link.Target))
            : Task.FromResult(false);

    /// <summary>
    /// 右クリックの「既定のアプリで開く」。実行できる物（<see cref="ExtensionLinks.IsRunnable"/>）は開かず、含むフォルダを見せる
    /// （メニューに出さないだけでは、メニューを組んだ後に値が変わった時に守れないので、ここでも当てる）。フォルダはフォルダを開く
    /// </summary>
    public static Task<bool> OpenLocalLinkWithAppAsync(string? shown)
    {
        if (ExtensionLinks.Parse(shown) is not { Kind: ExtensionLinkKind.LocalFile } link)
        {
            return Task.FromResult(false);
        }

        var path = link.Target;
        return Task.Run(() =>
        {
            if (Directory.Exists(path) || ExtensionLinks.IsRunnable(path) || !File.Exists(path))
            {
                return RevealLocalCore(path);
            }

            return TryStart(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        });
    }

    private static bool RevealLocalCore(string path)
    {
        if (Directory.Exists(path))
        {
            OpenInExplorer(QuotedFolder(path));
            return true;
        }

        if (File.Exists(path))
        {
            OpenInExplorer($"/select,\"{path}\"");
            return true;
        }

        var directory = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path));
        if (Directory.Exists(directory))
        {
            OpenInExplorer(QuotedFolder(directory));
            return true;
        }

        return false;
    }

    /// <summary>
    /// フォルダを explorer の引数にする。末尾の「\」を閉じの「"」の前に残すと、引数の読み方で「\"」が字の「"」になるので落とす。
    /// ドライブの根（C:\）は落とせず空白も無いので囲まない
    /// </summary>
    private static string QuotedFolder(string path)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(path);
        return trimmed.EndsWith('\\') ? trimmed : $"\"{trimmed}\"";
    }

    private static void OpenInExplorer(string arguments)
        => TryStart(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = true });

    /// <summary>
    /// このアプリをもう1つ起こす（設定の「今すぐ再起動」と、保存先を運んだ後の開き直し）。起こせたかを返す。
    /// 起こせなかったときの知らせは呼び手が出す（閉じるかどうかは場面で違う）
    /// </summary>
    public static bool StartSelf()
        => Environment.ProcessPath is { } exe && TryStart(new ProcessStartInfo(exe) { UseShellExecute = true });

    private static bool TryStart(ProcessStartInfo startInfo)
    {
        if (StartOverride.Value is { } replaced)
        {
            replaced(startInfo);
            return true;
        }

        try
        {
            Process.Start(startInfo);
            return true;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // 開けなくてもアプリは動き続ける
            return false;
        }
    }
}

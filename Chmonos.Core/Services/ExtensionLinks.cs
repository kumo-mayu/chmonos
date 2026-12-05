using System.IO;

namespace Chmonos.Core.Services;

/// <summary>URL の型の値の種類（<see cref="ExtensionLinks.Parse"/>）。</summary>
public enum ExtensionLinkKind
{
    /// <summary>http・https。ブラウザで開く。</summary>
    Web,

    /// <summary>手元のドライブの <c>file:///</c>。押した時はフォルダを開くだけ（ファイルを起動しない）。</summary>
    LocalFile,
}

/// <summary>
/// URL の型の値1つ。<see cref="Target"/> は開く先（Web は解釈し直した URL、LocalFile はドライブから始まるパス）、
/// <see cref="Shown"/> は画面に出す字（書かれたままの全体。ユーザ判断 2026-12-05「最初からフルで表示」）
/// </summary>
public sealed record ExtensionLink(ExtensionLinkKind Kind, string Target, string Shown);

/// <summary>
/// URL の型の値を、受けるか・どう開くかを1か所で決める（docs/spec/local-api-extensions-api.md「URL の型」）。
/// 書き込みの確かめ（<see cref="ExtensionValues"/>）・画面の行・押した時の開き方が同じ物を使う。ファイルは手で書き換えられるので、
/// 書く時に確かめた物でも、押せる物にする前と開く直前にもう一度当てる。
/// 値は外のソフトが書く。押しただけで手元の物を起動させないのが守りの要（ユーザ判断 2026-12-05：実行できる物は開かず、含むフォルダを開く）
/// </summary>
public static class ExtensionLinks
{
    /// <summary>
    /// 既定のアプリに渡さない拡張子（押すと何かが動く物）。
    /// Microsoft の一次資料の和：Outlook on the web が既定で止める添付の一覧
    /// （https://learn.microsoft.com/troubleshoot/exchange/outlook-on-the-web-issues/cannot-open-attachments）、
    /// Teams の weaponizable file protection の既定の一覧（msix・appx・dll・sys など。
    /// https://learn.microsoft.com/microsoftteams/weaponizable-file-protection-teams）、
    /// 既定の PATHEXT（.COM;.EXE;.BAT;.CMD;.VBS;.VBE;.JS;.JSE;.WSF;.WSH;.MSC）。
    /// 文書も混じる（mdb・pst など）が、押した時はどれもフォルダを開くので、外れるのは右クリックの「既定のアプリで開く」だけ。
    /// 止め過ぎの害は小さく、漏れの害は大きいので広く取る
    /// </summary>
    private static readonly HashSet<string> Runnable = new(StringComparer.OrdinalIgnoreCase)
    {
        "ade", "adp", "apk", "app", "appx", "appxbundle", "appcontent-ms", "appinstaller", "application", "appref-ms", "asp", "aspx", "asx",
        "bas", "bat", "bgi", "cab", "cdxml", "cer", "chm", "cmd", "cnt", "com", "cpl", "crt", "csh", "der", "diagcab", "dll", "drv",
        "exe", "fxp", "gadget", "grp", "hlp", "hpj", "hta", "htc", "img", "inf", "ins", "iso", "isp", "its", "jar", "jnlp", "js", "jse", "ksh",
        "library-ms", "lnk", "mad", "maf", "mag", "mam", "maq", "mar", "mas", "mat", "mau", "mav", "maw", "mcf", "mda", "mdb", "mde", "mdt",
        "mdw", "mdz", "mht", "mhtml", "msc", "msh", "msh1", "msh1xml", "msh2", "msh2xml", "mshxml", "msi", "msix", "msixbundle", "msp", "mst",
        "msu", "ocx", "ops", "osd", "pcd", "pif", "pl", "plg", "prf", "prg", "printerexport", "ps1", "ps1xml", "ps2", "ps2xml", "psc1", "psc2",
        "psd1", "psdm1", "psm1", "pssc", "pst", "py", "pyc", "pyo", "pyw", "pyz", "pyzw", "reg", "scf", "scr", "search-ms", "sct",
        "settingcontent-ms", "shb", "shs", "sys", "theme", "tmp", "udl", "url", "vb", "vbe", "vbp", "vbs", "vhd", "vhdx", "vsmacros", "vsw",
        "webpnp", "website", "ws", "wsb", "wsc", "wsf", "wsh", "xbap", "xll", "xnk",
    };

    /// <summary>
    /// 受ける値なら種類と開く先。受けない物は null：http・https・file 以外（javascript: など）、ホストの無い http、
    /// UNC（<c>file://server/share</c>。在るかを見るだけでそのサーバへ認証が飛ぶ）、<c>file:</c> で始まらないパス（<c>C:\</c>・<c>\\server</c> は
    /// .NET が file として通すが、URL として書かれた物だけを受ける）、ドライブから始まらない・パスに使えない字を含む物。
    /// <c>..</c> は解釈し直した形（<see cref="Uri.LocalPath"/>）で扱う（閉じ込める根が無いので、断る理由が無い）
    /// </summary>
    public static ExtensionLink? Parse(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed) || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        {
            return uri.IsUnc || uri.Host.Length == 0 ? null : new ExtensionLink(ExtensionLinkKind.Web, uri.AbsoluteUri, trimmed);
        }

        if (uri.Scheme != Uri.UriSchemeFile
            || !trimmed.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            || uri.IsUnc
            || uri.Host.Length > 0)
        {
            return null;
        }

        var path = uri.LocalPath;
        return IsDrivePath(path) ? new ExtensionLink(ExtensionLinkKind.LocalFile, path, trimmed) : null;
    }

    /// <summary>受ける値か（書き込みの確かめ）。</summary>
    public static bool IsAccepted(string? text) => Parse(text) is not null;

    /// <summary>
    /// 押すと何かが動く拡張子か（既定のアプリに渡さない）。Windows は末尾の点と空白を落として開くので（<c>a.exe.</c> は a.exe）、落としてから見る
    /// </summary>
    public static bool IsRunnable(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('.', ' ', '\\', '/'));
        var extension = Path.GetExtension(name.TrimEnd('.', ' '));
        return extension.Length > 1 && Runnable.Contains(extension[1..]);
    }

    /// <summary>
    /// ドライブから始まる、パスに使える字だけの物か。<c>"</c> は explorer に渡す時の囲みを破る。<c>:</c> がドライブの後にあれば
    /// 別のデータの流れ（<c>a.txt:x.exe</c>）なので断る。<c>\\?\</c> などの装置のパスはドライブから始まらないので断る
    /// </summary>
    private static bool IsDrivePath(string path)
        => path.Length >= 3
            && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\'
            && path.IndexOf(':', 2) < 0
            && path.IndexOfAny(['"', '*', '?', '<', '>', '|']) < 0
            && !path.Any(char.IsControl);
}

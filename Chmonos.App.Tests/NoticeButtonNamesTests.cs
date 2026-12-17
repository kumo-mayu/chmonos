using System.IO;
using System.Runtime.CompilerServices;

namespace Chmonos.App.Tests;

/// <summary>
/// 確かめの窓のボタンは操作の名前＋キャンセル（docs/spec/ui-dialogs.md「ボタン」・ユーザ判断 2026-12-17）。
/// 名前を付けずに OK／キャンセルの窓を足すと、また「OK」で確かめる窓に戻るので、呼ぶ所を全部見る
/// </summary>
public class NoticeButtonNamesTests
{
    [Fact]
    public void OKとキャンセルの窓は_どれもOKの位置に操作の名前を付ける()
    {
        var unnamed = new List<string>();
        foreach (var file in Directory.EnumerateFiles(AppFolder(), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                || Path.GetFileName(file) == "Notice.cs")
            {
                continue;
            }

            var code = File.ReadAllText(file);
            for (var at = code.IndexOf("MessageBoxButton.OKCancel", StringComparison.Ordinal); at >= 0;
                 at = code.IndexOf("MessageBoxButton.OKCancel", at + 1, StringComparison.Ordinal))
            {
                // 呼び出しの残り（その文の終わりまで）に名前の引数があるか
                var end = code.IndexOf(';', at);
                if (!code[at..end].Contains("labels:", StringComparison.Ordinal))
                {
                    var line = code[..at].Count(ch => ch == '\n') + 1;
                    unnamed.Add($"{Path.GetFileName(file)}:{line}");
                }
            }
        }

        Assert.Empty(unnamed);
    }

    private static string AppFolder([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here))!, "Chmonos.App");
}

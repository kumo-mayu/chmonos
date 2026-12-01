using System.Text;

namespace Chmonos.App.ViewModels;

/// <summary>
/// コマンドライン全体を、引数ごとの「見せる形のままの文字列」に分ける（許しの窓の「押した時の起動」で1引数ずつ改行して出す。
/// docs/spec/plugin-manifest.md「窓」）。分け方は Windows の <c>CommandLineToArgvW</c> と同じ：空白（空白・タブ）で切り、
/// 引用符の中の空白では切らず、<c>\"</c> は文字の引用符（直前の <c>\</c> が奇数個）、偶数個なら引用符の開閉。
/// 1つ目（実行ファイル）だけは <c>\</c> を特別に扱わず、引用符の開閉だけで読む（パスの区切りの <c>\</c> のため）。
/// 戻す文字列は引用符も <c>\</c> もそのまま残す（ユーザが読むのは実際に渡る文字列なので、外して見せると別物になる）。
/// 引用の閉じ忘れは、残りを1つの引数にする（<c>CommandLineToArgvW</c> も行末まで1つにする）。
/// </summary>
public static class CommandLineSplitter
{
    public static IReadOnlyList<string> Split(string commandLine)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var inQuote = false;
        var first = true;
        var i = 0;
        while (i < commandLine.Length)
        {
            var c = commandLine[i];
            if (!inQuote && (c == ' ' || c == '\t'))
            {
                if (current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                    first = false;
                }

                i++;
                continue;
            }

            if (c == '\\' && !first)
            {
                var start = i;
                while (i < commandLine.Length && commandLine[i] == '\\')
                {
                    i++;
                }

                var count = i - start;
                current.Append('\\', count);
                if (i < commandLine.Length && commandLine[i] == '"')
                {
                    // 奇数個なら最後の \ が引用符を文字にする（開閉しない）。偶数個なら引用符が開閉する
                    current.Append('"');
                    if (count % 2 == 0)
                    {
                        inQuote = !inQuote;
                    }

                    i++;
                }

                continue;
            }

            if (c == '"')
            {
                inQuote = !inQuote;
            }

            current.Append(c);
            i++;
        }

        if (current.Length > 0)
        {
            result.Add(current.ToString());
        }

        return result;
    }

    /// <summary>
    /// 1つの引数を、<see cref="Split"/> で元の1つに戻る形にする（空・空白・引用符を含む物は引用符で囲み、引用符の前の <c>\</c> を倍にして <c>\"</c> にする）。
    /// 引数は ArgumentList で切れ目を保って渡すので、これは見せるためだけの形。
    /// </summary>
    public static string Quote(string arg)
    {
        if (arg.Length > 0 && !arg.Any(ch => char.IsWhiteSpace(ch) || ch == '"'))
        {
            return arg;
        }

        var sb = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var ch in arg)
        {
            if (ch == '\\')
            {
                backslashes++;
                continue;
            }

            if (ch == '"')
            {
                sb.Append('\\', backslashes * 2 + 1).Append('"');
            }
            else
            {
                sb.Append('\\', backslashes).Append(ch);
            }

            backslashes = 0;
        }

        // 閉じの引用符の直前の \ は倍にする（閉じを文字にしないため）
        sb.Append('\\', backslashes * 2).Append('"');
        return sb.ToString();
    }
}

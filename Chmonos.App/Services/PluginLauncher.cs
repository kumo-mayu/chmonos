using System.Diagnostics;
using Chmonos.Api;

namespace Chmonos.App.Services;

/// <summary>
/// 外のソフトを起動する口（オンデマンド起動。docs/spec/plugin-launch.md）。試験は作り物に差し替え、実際のプロセスを起動しない
/// </summary>
public interface IPluginLauncher
{
    /// <summary>起動する。起動できなければ例外（帯で「起動できませんでした」と言う）。</summary>
    IPluginProcess Start(PluginLaunchTarget target);
}

/// <summary>
/// Chmonos が起動したプロセス。終わったかを見る（閉じた直後の押し・二重起動・すぐ終わった）。Chmonos は止めない。
/// 控え（PluginMenuService の起動した物の一覧）から外す時に Dispose する（プロセスのハンドルを持ち続けない）。Dispose の後は終わった扱い
/// </summary>
public interface IPluginProcess : IDisposable
{
    bool HasExited { get; }

    /// <summary>プロセスが終わったら完了する。</summary>
    Task Exited { get; }
}

/// <summary>本物の起動。</summary>
public sealed class ProcessPluginLauncher : IPluginLauncher
{
    public IPluginProcess Start(PluginLaunchTarget target)
    {
        var process = Process.Start(StartInfoOf(target)) ?? throw new InvalidOperationException("プロセスを起動できませんでした。");
        return new Running(process);
    }

    /// <summary>
    /// 起動の作法（UnityLaunch と同じ）：シェルを通さない（関連付け・動詞・PATH を使わず、控えた絶対パスだけ）・
    /// 引数は ArgumentList で1つずつ（文字列をつなぐと、引数の中の空白や引用符で別の引数に化ける）・作業フォルダは exe のフォルダ。
    /// 子は Chmonos の環境変数を受け継ぐので、CHMONOS_ で始まる物は外す（保存先の場所などを外のソフトへ渡さない。トークンは載せない）
    /// </summary>
    internal static ProcessStartInfo StartInfoOf(PluginLaunchTarget target)
    {
        var info = new ProcessStartInfo(target.ExePath)
        {
            UseShellExecute = false,
            WorkingDirectory = target.WorkingDirectory,
        };
        foreach (var argument in target.Args)
        {
            info.ArgumentList.Add(argument);
        }

        foreach (var name in info.Environment.Keys.Where(name => name.StartsWith("CHMONOS_", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        return info;
    }

    private sealed class Running : IPluginProcess
    {
        private readonly Process _process;
        private bool _disposed;

        public Running(Process process)
        {
            _process = process;
            Exited = process.WaitForExitAsync();
        }

        public bool HasExited
        {
            get
            {
                // 外すのは終わった後だけ。Dispose の後に Process へ聞くと例外になるので、例外に頼らず終わった扱いと言う
                if (_disposed)
                {
                    return true;
                }

                try
                {
                    return _process.HasExited;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            }
        }

        public Task Exited { get; }

        public void Dispose()
        {
            _disposed = true;
            _process.Dispose();
        }
    }
}

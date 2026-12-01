using Chmonos.Core.Storage;

namespace Chmonos.App.Services;

/// <summary>
/// 主の窓の題。環境変数で保存先を差し替えて起動した時（確かめ用の写し）だけ、保存先のフォルダ名を添える。
/// 写しを幾つも並べて開くと、どれも「Chmonos」でタスクバーでも窓でも見分けられなかった（ユーザ判断 2026-12-01）。
/// 利用者の普段の起動（location.json の指す先・既定の場所）では環境変数を使わないので、題は変わらない。
/// </summary>
public static class WindowTitle
{
    public const string AppName = "Chmonos";

    /// <param name="root">開いた保存先。</param>
    /// <param name="defaultRootOverridden">
    /// 既定の場所を <c>CHMONOS_DEFAULT_HOME</c> で差し替えたか。この時は location.json もその下の物を読むので、
    /// 保存先の出どころが「設定した場所」でも写しとして扱う（データの移動を実機で確かめる時の起動）。
    /// </param>
    public static string For(StoreRoot root, bool defaultRootOverridden)
    {
        if (root.Source != StoreRootSource.Environment && !defaultRootOverridden)
        {
            return AppName;
        }

        // ドライブの根（「D:\」）ではフォルダ名が取れないので、パスをそのまま出す
        var name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(root.Path));
        return $"{AppName} [{(string.IsNullOrEmpty(name) ? root.Path : name)}]";
    }

    /// <summary>今のプロセスの保存先から題を決める。</summary>
    public static string ForCurrentProcess()
        => For(StoreLocation.Resolve(), StoreLocation.IsDefaultRootOverridden);
}

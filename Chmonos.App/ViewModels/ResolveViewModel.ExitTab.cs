namespace Chmonos.App.ViewModels;

/// <summary>未確定の右の欄の出口のタブ（2026-12-11・設計 E）。</summary>
public enum ResolveExitTab
{
    /// <summary>商品IDで登録（入力・下見・候補）。既定</summary>
    Booth,

    /// <summary>BOOTHに無い商品として登録する</summary>
    Local,

    /// <summary>zipの代わりにフォルダを登録する。<see cref="ResolveViewModel.CanChooseSingleFile"/> のときだけ</summary>
    Folder,
}

/// <summary>
/// 出口のタブ（2026-12-11・設計 E）。前は「その他」の欄が「BOOTHに無い商品」と「フォルダのまま登録」の入力を常に開いていて、
/// 大半のファイルでは使わない枠が右の下半分を占め、登録のボタンも流さないと見えなかった。
/// 主のボタンは下の固定のバーに置き、タブで出し分ける。
/// </summary>
public sealed partial class ResolveViewModel
{
    private ResolveExitTab _exitTab = ResolveExitTab.Booth;

    public ResolveExitTab ExitTab
    {
        get => _exitTab;
        set
        {
            // フォルダのタブは出していない時には選べない（隠れたタブに止まると、どのタブも選んでいない見た目になる）
            if (value == ResolveExitTab.Folder && !CanChooseSingleFile)
            {
                value = ResolveExitTab.Booth;
            }

            if (SetField(ref _exitTab, value))
            {
                OnPropertyChanged(nameof(IsBoothTab));
                OnPropertyChanged(nameof(IsLocalTab));
                OnPropertyChanged(nameof(IsFolderTab));
            }
        }
    }

    // RadioButton の IsChecked に結ぶ。外れた側の false は無視する（選んだ側の true だけで切り替える）
    public bool IsBoothTab
    {
        get => _exitTab == ResolveExitTab.Booth;
        set { if (value) { ExitTab = ResolveExitTab.Booth; } }
    }

    public bool IsLocalTab
    {
        get => _exitTab == ResolveExitTab.Local;
        set { if (value) { ExitTab = ResolveExitTab.Local; } }
    }

    public bool IsFolderTab
    {
        get => _exitTab == ResolveExitTab.Folder;
        set { if (value) { ExitTab = ResolveExitTab.Folder; } }
    }

    /// <summary>
    /// 選ぶ物が替わったら既定のタブへ戻す。名前の下書きも選び直しで捨てている（<see cref="ResetLocalNameDraft"/>）ので、
    /// 前のファイルで開いた「BOOTHに無い商品」のまま次のファイルを登録しないようにする
    /// </summary>
    private void ResetExitTab() => ExitTab = ResolveExitTab.Booth;

    /// <summary>対象が替わってフォルダのタブを出さなくなったら、既定のタブへ戻す。</summary>
    private void KeepExitTabAvailable()
    {
        if (_exitTab == ResolveExitTab.Folder && !CanChooseSingleFile)
        {
            ExitTab = ResolveExitTab.Booth;
        }
    }

    /// <summary>
    /// 登録のキー（既定 Ctrl+Enter）を今のタブの主のボタンに効かせる。商品IDのタブは <see cref="AssignByShortcut"/> の守りのまま。
    /// ほかの2つはボタンと同じ命令（どちらも窓で聞いてから登録する）
    /// </summary>
    private bool RegisterByShortcutOnOtherTab()
    {
        switch (_exitTab)
        {
            case ResolveExitTab.Local:
                if (RegisterLocalCommand.CanExecute(null))
                {
                    RegisterLocalCommand.Execute(null);
                }

                return true;
            case ResolveExitTab.Folder:
                var key = Selected?.GroupKey;
                if (RegisterFolderOfCommand.CanExecute(key))
                {
                    RegisterFolderOfCommand.Execute(key);
                }

                return true;
            default:
                return false;
        }
    }
}

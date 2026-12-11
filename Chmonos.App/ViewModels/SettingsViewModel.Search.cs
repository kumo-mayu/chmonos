namespace Chmonos.App.ViewModels;

/// <summary>
/// 設定の画面の探す欄（ユーザ判断 2026-12-01・点検 U1）。当て方と見せ方は <c>Views/SettingsSearchFilter</c>。
/// ここは、探している間の開閉（API の「開発者向け」）とカテゴリの移りを、保存してある値に混ぜないことを持つ。
/// </summary>
public sealed partial class SettingsViewModel
{
    private string _searchText = string.Empty;
    private int? _searchMatchCount;

    /// <summary>探す欄の字（結び付けで 200ms 待ってから入る）。</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetField(ref _searchText, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(IsSearching));
                OnPropertyChanged(nameof(ShowsNoSearchMatch));
            }
        }
    }

    /// <summary>探している間か（空白だけは探していない）。</summary>
    public bool IsSearching => !string.IsNullOrWhiteSpace(_searchText);

    /// <summary>
    /// 当たった項目の数。画面が当てた後に入れる（探していなければ null）。
    /// 項目は画面の字から数えるので、数えるのは画面の側。
    /// </summary>
    public int? SearchMatchCount
    {
        get => _searchMatchCount;
        set
        {
            if (SetField(ref _searchMatchCount, value))
            {
                OnPropertyChanged(nameof(ShowsNoSearchMatch));
            }
        }
    }

    /// <summary>探して0件のとき、その旨の文を出す。</summary>
    public bool ShowsNoSearchMatch => IsSearching && _searchMatchCount == 0;

    /// <summary>
    /// 探している間は開閉を保存しない。探すために開いた状態が探し終わった後に残ると、
    /// 利用者が畳んでいた「開発者向け」が開いたままになる。画面は戻すとき、保存した値から開閉を引き直す。
    /// </summary>
    private bool KeepsSectionState => !IsSearching;
}

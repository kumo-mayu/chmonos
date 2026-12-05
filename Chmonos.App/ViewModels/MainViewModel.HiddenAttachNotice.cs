using Chmonos.Core.Scanning;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 主画面：非表示の商品にファイルが付いた知らせと、その場での解除（ユーザ判断 2026-12-04「案の形を採用します」・2026-12-05）。
///
/// 前は取り込み・未確定からの登録が非表示を見ないので、ファイルが付いても黙って非表示のままだった。
/// 付けた所で人に聞くが、非表示は設定の「非表示にした商品」から戻せる＝取り返しがつくので、窓では聞かない
/// （ui-dialogs.md「何回聞くか」）。右クリックで非表示にした直後の帯（<see cref="HasHiddenNotice"/>）と同じ形で、［非表示を解除］を出す。
/// **自動では外さない**：隠した理由は人しか知らないので、押したときだけ外す（推定を自動で確定しないのと同じ）。
///
/// 出すのは取り込みで新しいファイルが付いたときと、未確定から既にある商品へ登録したとき。
/// 商品ページで紐付けたときは出さない（そのページに非表示のチェックが見えている）。
/// R-18 を表示しない設定で隠れているだけの商品は、非表示ではないので出さない（解除しても出てこない）。
///
/// 文に商品名は出さない（行の案「非表示の商品に付けました」のまま）。隠した商品の名前を、頼まれずに画面の下へ出さないため。
/// 続けて付いた分は束ね、件数で言う（1件ごとに差し替えると、押したかった分が押す前に消える）。
/// 解除は束ねた全部に効く。押すか閉じると次からまた数え直す。
/// </summary>
public sealed partial class MainViewModel
{
    private readonly List<string> _hiddenAttached = [];
    private RelayCommand? _unhideAttached;
    private RelayCommand? _dismissHiddenAttached;

    public bool HasHiddenAttachNotice => _hiddenAttached.Count > 0;

    public string HiddenAttachNoticeText => HiddenAttachText(_hiddenAttached.Count);

    /// <summary>帯の文。件数だけで決まる（上の説明：名前は出さない）。</summary>
    internal static string HiddenAttachText(int count) => count switch
    {
        <= 0 => string.Empty,
        1 => "非表示の商品にファイルを紐付けました。",
        _ => $"非表示の商品 {count} 件にファイルを紐付けました。",
    };

    public RelayCommand UnhideAttachedCommand => _unhideAttached ??= new RelayCommand(() => UnhideAttachedAsync().Forget());

    public RelayCommand DismissHiddenAttachCommand => _dismissHiddenAttached ??= new RelayCommand(() => SetHiddenAttached(clear: true));

    /// <summary>取り込みで、非表示の商品に新しいファイルが付いた（<see cref="ImportSummary.HiddenItemsAttached"/>）。</summary>
    internal void NoteHiddenAttached(IEnumerable<HiddenItemAttached> items)
    {
        foreach (var item in items)
        {
            if (!_hiddenAttached.Contains(item.ItemId))
            {
                _hiddenAttached.Add(item.ItemId);
            }
        }

        SetHiddenAttached(clear: false);
    }

    internal async Task UnhideAttachedAsync()
    {
        var ids = _hiddenAttached.ToList();
        SetHiddenAttached(clear: true);

        // 帯を出した後に別の道で解除していても、解除の命令は非表示でない商品に何も書かない
        foreach (var id in ids)
        {
            await _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.UnhideItem(id));
        }

        // 右クリックで非表示にした直後の帯と同じ：検索は読み直せば戻る
        Search.ReloadAsync().Forget();
    }

    private void SetHiddenAttached(bool clear)
    {
        if (clear)
        {
            _hiddenAttached.Clear();
        }

        OnPropertyChanged(nameof(HasHiddenAttachNotice));
        OnPropertyChanged(nameof(HiddenAttachNoticeText));
    }
}

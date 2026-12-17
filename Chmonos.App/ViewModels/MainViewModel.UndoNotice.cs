namespace Chmonos.App.ViewModels;

/// <summary>
/// 押した行が消える操作（取り込み元・監視を外す・未確定の除外など）を、確かめずに行った直後の知らせと［戻す］（ユーザ判断）。
/// 置き場は下の帯の1本だけにそろえる（点検 S19）。画面ごとに一覧の見出しの横へ出すと、戻す道の場所が画面で変わる。
/// 新しく外したら前の知らせは置き換え、画面を移ったら消す（移った後に戻すと、開き直した画面の一覧は読み直されず、戻ったのに一覧に出ない）
/// </summary>
public sealed partial class MainViewModel
{
    private Func<Task>? _undo;
    private object? _undoToken;
    private string _undoNoticeText = string.Empty;
    private string _undoButtonText = string.Empty;
    private RelayCommand? _undoCommand;
    private RelayCommand? _dismissUndoCommand;

    public bool HasUndoNotice => _undo is not null;

    public string UndoNoticeText => _undoNoticeText;

    /// <summary>戻すボタンの名前。何を戻すかを書く（ui-terms.md：裸の「元に戻す」は使わない）。</summary>
    public string UndoButtonText => _undoButtonText;

    public RelayCommand UndoCommand =>
        _undoCommand ??= new RelayCommand(() => UndoAsync().Forget());

    public RelayCommand DismissUndoCommand =>
        _dismissUndoCommand ??= new RelayCommand(() => SetUndo(null, null, string.Empty, string.Empty));

    /// <summary>
    /// 外せたあとに呼ぶ。<paramref name="undo"/> は外した物を戻す処理（外した画面が開いていれば行も戻す）。
    /// 返す印は <see cref="ForgetUndo"/> に渡す（外した側が、戻す道を閉じたいときに自分の知らせだけを消す）
    /// </summary>
    internal object NoteUndoable(string text, string undoText, Func<Task> undo)
    {
        var token = new object();
        SetUndo(undo, token, text, undoText);
        return token;
    }

    /// <summary>その印の知らせがまだ出ていれば消す（あとから別の物を外して置き換わっていれば何もしない）。</summary>
    internal void ForgetUndo(object? token)
    {
        if (token is not null && ReferenceEquals(_undoToken, token))
        {
            SetUndo(null, null, string.Empty, string.Empty);
        }
    }

    private async Task UndoAsync()
    {
        var undo = _undo;
        SetUndo(null, null, string.Empty, string.Empty);
        if (undo is not null)
        {
            await undo();
        }
    }

    private void SetUndo(Func<Task>? undo, object? token, string text, string undoText)
    {
        _undo = undo;
        _undoToken = token;
        _undoNoticeText = text;
        _undoButtonText = undoText;
        OnPropertyChanged(nameof(HasUndoNotice));
        OnPropertyChanged(nameof(UndoNoticeText));
        OnPropertyChanged(nameof(UndoButtonText));
    }
}

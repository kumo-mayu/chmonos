using Chmonos.Core.Models;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 改変のアバターを変える小窓（ユーザ判断「右側ビューのアバターの箇所に変更ボタンを付けても良いかも」
/// 「blueprint IDは聞き、写真はそのままで良い」）。アバターの欄は複製の窓と同じ候補（<see cref="AvatarChoices"/>）。
///
/// blueprint ID がある改変だけ、残すかを聞く。**既定は残す**：外すと入れていた ID は窓を閉じた後に戻せない（打ち直すしかない）が、
/// 残した ID は欄から1回で消せる。間違えたアバターで作った改変を直すとき（アップロードしたのは変更先のアバター）は、ID は正しいまま
/// （`ui-dialogs.md`「取り返しがつくか」・ユーザ手動の値を黙って消さない）
/// </summary>
public sealed class ModificationAvatarDialogViewModel : ViewModelBase
{
    private readonly string _currentAvatarItemId;
    private string? _avatarItemId;
    private string _avatarName = string.Empty;
    private string _avatarQuery = string.Empty;
    private bool _keepBlueprint = true;

    public ModificationAvatarDialogViewModel(ModificationRecord record, AvatarChoices avatars)
    {
        _currentAvatarItemId = record.AvatarItemId;
        Avatars = avatars;
        ModificationName = record.Name;
        CurrentAvatarName = avatars.NameOfId(record.AvatarItemId);
        HasBlueprint = !string.IsNullOrWhiteSpace(record.BlueprintId);
        DropsOwnAvatarRow = record.Members.Any(member => string.Equals(member.ItemId, record.AvatarItemId, StringComparison.Ordinal));
        PickAvatarCommand = new RelayCommand(parameter => PickAvatar(parameter as string));
    }

    public string Title => "アバターを変更";

    public string ModificationName { get; }

    public string CurrentAvatarName { get; }

    public string ContextText => $"「{ModificationName}」のアバター：{CurrentAvatarName}";

    /// <summary>
    /// 何が残り、取り返しがつくか（`ui-dialogs.md`「取り返しがつくか」）。今のアバターの商品の行があれば外れる事を言う。
    /// 行も blueprint ID も外さないときだけ、アバターが替わるだけなので同じ手順で戻せる。外した物は戻しても元に戻らない
    /// </summary>
    public string Note
    {
        get
        {
            var kept = DropsOwnAvatarRow
                ? $"写真・メモ・紐付けたプロジェクトはそのままで、使用アイテムから{CurrentAvatarName}が外れます。"
                : "写真・使用アイテム・メモ・紐付けたプロジェクトはそのままです。";
            var undo = !DropsOwnAvatarRow && !ClearBlueprint
                ? "同じ手順で戻せます。"
                : DropsOwnAvatarRow ? "外れたものは、戻しても元に戻りません。" : "外したblueprint IDは元に戻せません。";
            return kept + undo;
        }
    }

    /// <summary>変えた後、同じ手順で元に戻せるか（Note と同じ判定。試験が見る）。</summary>
    public bool IsReversible => !DropsOwnAvatarRow && !ClearBlueprint;

    /// <summary>使用アイテムに今のアバターの商品そのものの行があるか（変えると外れる。複製と同じ）。</summary>
    public bool DropsOwnAvatarRow { get; }

    public AvatarChoices Avatars { get; }

    public IReadOnlyList<string> AvatarNames => Avatars.Names;

    public IReadOnlyList<string> AvatarGroupHeadings => AvatarSuggestionText.Headings;

    /// <summary>欄に渡す案内。引けない名前は、先頭から持っている件数までを所持、残りを未所持の群にする（複製の窓と同じ）。</summary>
    public Func<string, Controls.SuggestInfo?> AvatarSuggestInfoSelector => name =>
        Avatars.Info(name)
        ?? new Controls.SuggestInfo(
            AvatarNames.ToList().FindIndex(entry => string.Equals(entry, name, StringComparison.CurrentCultureIgnoreCase)) is >= 0 and var index && index < Avatars.OwnedCount
                ? AvatarSuggestionText.OwnedGroup
                : AvatarSuggestionText.OtherGroup,
            []);

    public Func<string, System.Windows.Media.ImageSource?> AvatarIconSelector => name => Avatars.Icon(name);

    public Func<string, Action, System.Windows.Media.ImageSource?> AvatarHoverIconSelector => (name, onLoaded) => Avatars.Hover(name, onLoaded);

    public RelayCommand PickAvatarCommand { get; }

    /// <summary>選んだ変更先。選んでいない・打ち直した間は null。</summary>
    public string? AvatarItemId => _avatarItemId;

    public bool HasAvatar => _avatarItemId is not null;

    /// <summary>選んだのが今のアバターか（変える物が無いので押せない）。</summary>
    public bool IsSameAvatar => _avatarItemId is { } id && string.Equals(id, _currentAvatarItemId, StringComparison.Ordinal);

    public bool CanCommit => HasAvatar && !IsSameAvatar;

    /// <summary>押せないときの理由（確定ボタンの吹き出し）。押せるときは空。</summary>
    public string CommitHint => CanCommit
        ? string.Empty
        : IsSameAvatar ? "今のアバターと同じです。別のアバターを選ぶと押せます。" : "変更先のアバターを候補から選ぶと押せます。";

    /// <summary>欄の下の一言。選んでいない間は選び方、今と同じアバターならそのこと。</summary>
    public string AvatarHint => IsSameAvatar ? "今のアバターと同じです。" : "候補から選んでください";

    public bool ShowsAvatarHint => !HasAvatar || IsSameAvatar;

    /// <summary>
    /// 欄の文字。選んだ名前は欄にそのまま出す（複製の窓と同じ）。選んだ後に打ち直したら選びを外す（欄と中身を食い違わせない）
    /// </summary>
    public string AvatarQuery
    {
        get => _avatarQuery;
        set
        {
            if (!SetField(ref _avatarQuery, value ?? string.Empty))
            {
                return;
            }

            if (_avatarItemId is not null && _avatarQuery.Trim() != _avatarName)
            {
                SetAvatar(null, string.Empty);
            }
        }
    }

    /// <summary>blueprint ID が入っている改変か。入っていなければ聞かない。</summary>
    public bool HasBlueprint { get; }

    /// <summary>blueprint ID を残すか（既定は残す。理由は型の説明）。</summary>
    public bool KeepBlueprint
    {
        get => _keepBlueprint;
        set
        {
            if (SetField(ref _keepBlueprint, value))
            {
                OnPropertyChanged(nameof(ClearBlueprint));
                OnPropertyChanged(nameof(IsReversible));
                OnPropertyChanged(nameof(Note));
            }
        }
    }

    /// <summary>命令に渡す「blueprint ID を外す」。ID が無い改変では外す物が無い。</summary>
    public bool ClearBlueprint => HasBlueprint && !_keepBlueprint;

    /// <summary>候補で選んだ名前をアバターとして選ぶ（試験も同じ口を使う）。</summary>
    public void PickAvatar(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || Avatars.Resolve(trimmed) is not { } itemId)
        {
            return;
        }

        SetAvatar(itemId, trimmed);
        AvatarQuery = trimmed;
    }

    private void SetAvatar(string? itemId, string name)
    {
        _avatarItemId = itemId;
        _avatarName = name;
        foreach (var property in new[] { nameof(AvatarItemId), nameof(HasAvatar), nameof(IsSameAvatar), nameof(CanCommit), nameof(CommitHint), nameof(AvatarHint), nameof(ShowsAvatarHint) })
        {
            OnPropertyChanged(property);
        }
    }

    /// <summary>試験の差し替え口。窓を出すと答える人がいないので止まる（<see cref="Services.Notice.Intercept"/> と同じ）</summary>
    internal static Func<ModificationAvatarDialogViewModel, bool>? Intercept { get; set; }

    /// <summary>窓を出して聞く。確定したら true（変更先は <see cref="AvatarItemId"/>、外すかは <see cref="ClearBlueprint"/>）。</summary>
    public static bool Ask(ModificationAvatarDialogViewModel model)
        => Intercept is { } intercept
            ? intercept(model)
            : new Views.ModificationAvatarDialog(model).ShowDialog() == true;
}

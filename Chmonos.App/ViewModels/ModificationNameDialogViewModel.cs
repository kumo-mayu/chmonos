using Chmonos.Core.Models;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 改変を作る・複製するときに名前を聞く小窓（ユーザ判断「上に『新しい改変』のボタンだけを置き、名前はウィンドウで聞く。
/// 複製もウィンドウで、複製元の名前を入れて開く」）。
/// 改変は同じアバターに同じ名前を許すので、同じ名前でも押せるままにし、欄の下で知らせるだけにする。
/// 複製では複製先のアバターも選べる（ユーザ判断「複製の時に聞く画面にアバターの選択を付ける」。既定は複製元のアバター）
/// </summary>
public sealed class ModificationNameDialogViewModel : ViewModelBase
{
    /// <summary>名前の長さの上限。左の一覧の行は1行で切るので、これより長い名前は読み切れない（アバターの管理の欄と同じ 60）</summary>
    public const int MaxNameLength = 60;

    private readonly Func<string, IReadOnlyList<string>> _takenOf;
    private readonly string _sourceAvatarItemId;
    private readonly string _sourceName;
    private string _name;
    private string? _avatarItemId;
    private string _avatarName;
    private string _avatarQuery;

    public ModificationNameDialogViewModel(Purpose purpose, string avatarName, string initialName, IReadOnlyList<string> takenNames)
        : this(purpose, string.Empty, avatarName, initialName, _ => takenNames, null)
    {
    }

    private ModificationNameDialogViewModel(
        Purpose purpose, string avatarItemId, string avatarName, string initialName, Func<string, IReadOnlyList<string>> takenOf, AvatarChoices? avatars)
    {
        For = purpose;
        AvatarName = avatarName;
        _name = initialName;
        _sourceName = initialName;
        _takenOf = takenOf;
        _sourceAvatarItemId = avatarItemId;
        _avatarItemId = avatarItemId;
        _avatarName = avatarName;
        _avatarQuery = avatarName;
        Avatars = avatars;
        PickAvatarCommand = new RelayCommand(parameter => PickAvatar(parameter as string));
    }

    /// <summary>
    /// 複製の窓。名前の欄には元の名前を入れ、複製先のアバターは元のアバターを選んだ形で開く。
    /// 既定の選びは商品IDで持つ（候補は名前が重なる物を1つにまとめて名前で引くので、名前から引き直すと別のアバターに当たることがある）
    /// </summary>
    /// <param name="takenOf">アバターの商品ID → そのアバターの改変の名前。同じ名前の知らせを、選んでいる複製先と比べるため。</param>
    public static ModificationNameDialogViewModel ForDuplicate(
        ModificationRecord source, string sourceAvatarName, AvatarChoices avatars, Func<string, IReadOnlyList<string>> takenOf)
        => new(Purpose.Duplicate, source.AvatarItemId, sourceAvatarName, source.Name, takenOf, avatars);

    public enum Purpose
    {
        Create,
        Duplicate,
    }

    public Purpose For { get; }

    /// <summary>作る改変のアバター（作る）・複製元のアバター（複製）。</summary>
    public string AvatarName { get; }

    public string Title => For == Purpose.Create ? "新しい改変" : "改変を複製";

    public string CommitText => For == Purpose.Create ? "作る" : "複製";

    /// <summary>どのアバターの改変か（作る）・どの改変から作るか（複製。名前の欄は書き換えるので、元の名前はここに残す）。</summary>
    public string AvatarText => For == Purpose.Create
        ? $"{AvatarName}の改変"
        : $"複製元：{AvatarName}の「{_sourceName}」";

    /// <summary>何がコピーされるか（複製だけ）。作る時は名前を聞くだけなので、改変とは何かの説明は出さない（ユーザ判断。ボタンの吹き出しにある）。</summary>
    public string Note => For == Purpose.Create
        ? string.Empty
        : "使用アイテム・紐付けたプロジェクト・メモをコピーします。写真はコピーしません。";

    public string Name
    {
        get => _name;
        set
        {
            if (SetField(ref _name, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(IsTaken));
                OnPropertyChanged(nameof(CanCommit));
                OnPropertyChanged(nameof(CommitHint));
            }
        }
    }

    /// <summary>
    /// 選んでいるアバターに同じ名前の改変があるか。比べ方は Core の <c>HasSameNameAsync</c> と同じ（前後の空白を除き、大文字小文字を区別しない）。
    /// アバターを選んでいない間は比べる先が無いので言わない
    /// </summary>
    public bool IsTaken => _name.Trim() is { Length: > 0 } trimmed
        && _avatarItemId is { } avatarId
        && _takenOf(avatarId).Any(other => string.Equals(other, trimmed, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>押せるか。複製先のアバターの欄を打ち直して選んでいない間は、どのアバターへ作るか決まらないので押せない。</summary>
    public bool CanCommit => _name.Trim().Length > 0 && HasAvatar;

    /// <summary>押せないときの理由（確定ボタンの吹き出し）。名前を先に言い、次に複製先のアバター。押せるときは空。</summary>
    public string CommitHint => CanCommit
        ? string.Empty
        : _name.Trim().Length == 0 ? "改変の名前を入れると押せます。" : "複製先のアバターを候補から選ぶと押せます。";

    /// <summary>複製先のアバターの候補。複製の窓だけが持つ（作る窓はアバターを押した所から開くので選ばせない）。</summary>
    public AvatarChoices? Avatars { get; }

    public bool CanPickAvatar => Avatars is not null;

    public IReadOnlyList<string> AvatarNames => Avatars?.Names ?? [];

    public IReadOnlyList<string> AvatarGroupHeadings => AvatarSuggestionText.Headings;

    /// <summary>欄に渡す案内。引けない名前は、先頭から持っている件数までを所持、残りを未所持の群にする（改変を選ぶ窓と同じ）。</summary>
    public Func<string, Controls.SuggestInfo?> AvatarSuggestInfoSelector => name =>
        Avatars?.Info(name)
        ?? new Controls.SuggestInfo(
            AvatarNames.ToList().FindIndex(entry => string.Equals(entry, name, StringComparison.CurrentCultureIgnoreCase)) is >= 0 and var index && index < (Avatars?.OwnedCount ?? 0)
                ? AvatarSuggestionText.OwnedGroup
                : AvatarSuggestionText.OtherGroup,
            []);

    public Func<string, System.Windows.Media.ImageSource?> AvatarIconSelector => name => Avatars?.Icon(name);

    public Func<string, Action, System.Windows.Media.ImageSource?> AvatarHoverIconSelector => (name, onLoaded) => Avatars?.Hover(name, onLoaded);

    public RelayCommand PickAvatarCommand { get; }

    /// <summary>選んでいる複製先のアバター。欄を打ち直して選び直していない間は null。</summary>
    public string? AvatarItemId => _avatarItemId;

    public bool HasAvatar => _avatarItemId is not null;

    /// <summary>
    /// 命令に渡す複製先。元と同じアバターなら null（普通の複製と同じ命令にして、前と同じ書き込みにする）
    /// </summary>
    public string? ChangedAvatarItemId => _avatarItemId is { } id && !string.Equals(id, _sourceAvatarItemId, StringComparison.Ordinal) ? id : null;

    /// <summary>
    /// アバターの欄の文字。選んだ名前は欄にそのまま出す（改変を選ぶ窓と同じ。ユーザ指摘）。
    /// 選んだ後に打ち直したら選びを外す（欄と中身を食い違わせない）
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

    /// <summary>選んでいない間だけ、欄の下で何をすればよいかを言う（改変を選ぶ窓と同じ文）。</summary>
    public string AvatarHint => "候補から選んでください";

    private void PickAvatar(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || Avatars?.Resolve(trimmed) is not { } itemId)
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
        OnPropertyChanged(nameof(AvatarItemId));
        OnPropertyChanged(nameof(HasAvatar));
        OnPropertyChanged(nameof(ChangedAvatarItemId));
        OnPropertyChanged(nameof(IsTaken));
        OnPropertyChanged(nameof(CanCommit));
        OnPropertyChanged(nameof(CommitHint));
    }

    /// <summary>
    /// 試験の差し替え口。窓を出すと答える人がいないので止まる（<see cref="Services.Notice.Intercept"/> と同じ）
    /// </summary>
    internal static Func<ModificationNameDialogViewModel, bool>? Intercept { get; set; }

    /// <summary>窓を出して聞く。確定したら true（名前は <see cref="Name"/>、複製先は <see cref="ChangedAvatarItemId"/>）。</summary>
    public static bool Ask(ModificationNameDialogViewModel model)
        => Intercept is { } intercept
            ? intercept(model)
            : new Views.ModificationNameDialog(model).ShowDialog() == true;
}

namespace Chmonos.App.ViewModels;

/// <summary>
/// 条件「ほかのソフトの情報」の文字・URL の「含む」の欄1つ（<see cref="ExtensionModule.ContainsFields"/>）。
/// 字の正本は部品の Items で、この欄は見せるためだけに置く（空の欄は Items に入らないので、欄の並びは Items とは別に持つ）。
/// 打った字は部品へ知らせ、部品が空でない字を全部 Items へ写す
/// </summary>
public sealed class ExtensionContainsField : ViewModelBase
{
    private readonly Action<ExtensionContainsField> _edited;
    private string _text;
    private bool _canRemove;
    private string _automationId = string.Empty;
    private string _spokenName = string.Empty;

    public ExtensionContainsField(string text, Action<ExtensionContainsField> edited, Action<ExtensionContainsField> remove)
    {
        _text = text;
        _edited = edited;
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public string Text
    {
        get => _text;
        set
        {
            if (SetField(ref _text, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(ShowsRemove));
                _edited(this);
            }
        }
    }

    /// <summary>×を出すか。欄が2つ以上なら欄を消す、1つだけなら字のある時に字を消す（最後の欄は消さない）。</summary>
    public bool ShowsRemove => _canRemove || _text.Length > 0;

    /// <summary>×の吹き出し。1つだけの時は欄を残して字を消す。</summary>
    public string RemoveHint => _canRemove ? "この欄を消す" : "文字を消す";

    public RelayCommand RemoveCommand { get; }

    public string AutomationId => _automationId;

    /// <summary>読み上げの名前（「メモに含む文字」。2つ目からは番号を付ける）。</summary>
    public string SpokenName => _spokenName;

    /// <summary>並びが変わった時に部品が入れ直す（欄の数で×の意味が変わり、ID と読み上げは並びの番号で決まる）。</summary>
    internal void SetPlace(bool canRemove, string automationId, string spokenName)
    {
        _canRemove = canRemove;
        _automationId = automationId;
        _spokenName = spokenName;
        OnPropertyChanged(nameof(ShowsRemove));
        OnPropertyChanged(nameof(RemoveHint));
        OnPropertyChanged(nameof(AutomationId));
        OnPropertyChanged(nameof(SpokenName));
    }
}

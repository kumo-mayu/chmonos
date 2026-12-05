using Chmonos.App.Controls;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 条件「プラグインの情報」の文字・URL の「含む」の欄1つ（<see cref="ExtensionModule.ContainsFields"/>）。URL の欄は候補付き（<see cref="IsUrl"/>）。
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

    private ExtensionUrlSuggestions? _urlSuggestions;

    public ExtensionContainsField(
        string text, Action<ExtensionContainsField> edited, Action<ExtensionContainsField> remove, ExtensionUrlSuggestions? urlSuggestions = null)
    {
        _text = text;
        _edited = edited;
        _urlSuggestions = urlSuggestions;
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    // ---- URL の欄の候補（編集画面の URL の欄と同じ並び・当て方。ユーザ判断 2026-12-05 案A） ----

    /// <summary>候補付きの欄か（欄の型が URL の時だけ。文字の欄は候補を付けない）。</summary>
    public bool IsUrl => _urlSuggestions is not null;

    /// <summary>候補の欄に渡す並び（始まりを件数の順、その後に URL を最近の順）。</summary>
    public IReadOnlyList<string> UrlEntries => _urlSuggestions?.Entries ?? [];

    // 当て方と群は呼ばれた時の候補を読む（並びだけ新しくして、当て方が前の候補の頭を見ると、見出しと群がずれる）
    public Func<string, SuggestInfo?> UrlInfo => entry => _urlSuggestions?.Info(entry);

    public Func<string, string, SuggestMatch?> UrlMatcher => (entry, text) => _urlSuggestions?.Match(entry, text);

    public IReadOnlyList<int> UrlRowLimits { get; } = [ExtensionUrlSuggestions.ShownHeads, ExtensionUrlSuggestions.ShownUrls];

    public IReadOnlyList<string> UrlHeadings => ExtensionUrlSuggestions.Headings;

    /// <summary>候補を入れ替える（値が書かれた・欄の型が変わった。null は文字の欄）。欄は作り直さない（打っている欄のフォーカスを外さない）。</summary>
    internal void SetUrlSuggestions(ExtensionUrlSuggestions? suggestions)
    {
        if (ReferenceEquals(_urlSuggestions, suggestions))
        {
            return;
        }

        var wasUrl = IsUrl;
        _urlSuggestions = suggestions;
        OnPropertyChanged(nameof(UrlEntries));
        if (wasUrl != IsUrl)
        {
            OnPropertyChanged(nameof(IsUrl));
        }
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

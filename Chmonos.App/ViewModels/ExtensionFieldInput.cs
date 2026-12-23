using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Chmonos.App.Controls;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

/// <summary>入力の部品の種類（XAML の出し分け）。型から決める（docs/spec/local-api-extensions.md「画面」）。</summary>
public enum ExtensionInputKind
{
    /// <summary>1行の欄（文字・数・日付・URL・文字の一覧）。</summary>
    Text,
    Bool,
    Choice,
    Avatars,
}

/// <summary>選択肢の欄の1行。<see cref="Value"/> が null の行は「選ばない」（値を空にする）。</summary>
public sealed record ExtensionChoiceItem(string? Value, string Label)
{
    /// <summary>読み上げと自動操作から見える名前。既定だと型名や中身の書き出しになる</summary>
    public override string ToString() => Label;
}

/// <summary>avatarList の欄に積んだアバターの札1枚。</summary>
public sealed class ExtensionAvatarChip
{
    public required string Text { get; init; }

    public required string ItemId { get; init; }

    public required RelayCommand RemoveCommand { get; init; }
}

/// <summary>
/// 編集画面で人が直せる欄（宣言の <c>editable: true</c>）1つの入力（docs/spec/local-api-extensions.md「画面」）。
/// **触っていない欄は、開いた時の値をそのまま返す**（<see cref="Read"/>）。字に直して組み直すと、宣言から消えた選択肢の値や
/// 登録簿に無いアバターの ID が「直した」扱いになり、触っていないのに保存が止まるか、値が書き換わるため
/// </summary>
public sealed class ExtensionFieldInput : ViewModelBase
{
    private static readonly JsonElement Null = JsonSerializer.SerializeToElement<object?>(null);

    private readonly AvatarLabels _avatars;
    private string _text;
    private bool _isChecked;
    private ExtensionChoiceItem? _selectedChoice;
    private bool _isChanged;

    public ExtensionFieldInput(
        string ns, ExtensionField field, JsonElement? opened, AvatarLabels avatars, IReadOnlyList<string> avatarSuggestions,
        ExtensionUrlSuggestions? urlSuggestions = null)
    {
        UrlSuggestions = field.Type == ExtensionFieldTypes.Url ? urlSuggestions ?? ExtensionUrlSuggestions.Empty : null;
        Namespace = ns;
        Field = field;
        Opened = opened is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } value ? value : null;
        _avatars = avatars;
        Kind = field.Type switch
        {
            ExtensionFieldTypes.Bool => ExtensionInputKind.Bool,
            ExtensionFieldTypes.Choice => ExtensionInputKind.Choice,
            ExtensionFieldTypes.AvatarList => ExtensionInputKind.Avatars,
            _ => ExtensionInputKind.Text,
        };

        _text = OpenedText();
        _isChecked = Opened is { ValueKind: JsonValueKind.True };
        Choices = BuildChoices();
        _selectedChoice = Opened is { ValueKind: JsonValueKind.String } chosen
            ? Choices.FirstOrDefault(choice => choice.Value == chosen.GetString())
            : Choices[0];

        if (Kind == ExtensionInputKind.Avatars)
        {
            foreach (var id in Opened is { ValueKind: JsonValueKind.Array } list
                ? list.EnumerateArray().Where(one => one.ValueKind == JsonValueKind.String).Select(one => one.GetString()!)
                : [])
            {
                Push(id);
            }

            foreach (var suggestion in avatarSuggestions)
            {
                Suggestions.Add(suggestion);
            }
        }

        AddCommand = new RelayCommand(parameter => AddAvatar(parameter as string));
    }

    public string Namespace { get; }

    public ExtensionField Field { get; }

    public string Key => Field.Key;

    /// <summary>欄の見出し（宣言の表示名。無ければ key）。</summary>
    public string Label => string.IsNullOrWhiteSpace(Field.Label) ? Field.Key : Field.Label.Trim();

    /// <summary>開いた時の値。値の無い欄は null。</summary>
    public JsonElement? Opened { get; private set; }

    public ExtensionInputKind Kind { get; }

    /// <summary>候補の付かない1行の欄（URL は候補付きの欄。<see cref="IsUrl"/>）。</summary>
    public bool IsTextBox => Kind == ExtensionInputKind.Text && UrlSuggestions is null;

    /// <summary>URL の欄（同じソフトの同じ欄の値から候補を出す。<see cref="ExtensionUrlSuggestions"/>）。</summary>
    public bool IsUrl => UrlSuggestions is not null;

    /// <summary>URL の欄の候補（URL の欄でなければ null）。</summary>
    public ExtensionUrlSuggestions? UrlSuggestions { get; }

    /// <summary>候補の欄に渡す並び・群・当て方（XAML から束ねる）。</summary>
    public IReadOnlyList<string> UrlEntries => UrlSuggestions?.Entries ?? [];

    public Func<string, SuggestInfo?> UrlInfo => entry => UrlSuggestions?.Info(entry);

    public Func<string, string, SuggestMatch?> UrlMatcher => (entry, text) => UrlSuggestions?.Match(entry, text);

    public IReadOnlyList<int> UrlRowLimits { get; } = [ExtensionUrlSuggestions.ShownHeads, ExtensionUrlSuggestions.ShownUrls];

    public IReadOnlyList<string> UrlHeadings => ExtensionUrlSuggestions.Headings;

    public bool IsBool => Kind == ExtensionInputKind.Bool;

    public bool IsChoice => Kind == ExtensionInputKind.Choice;

    public bool IsAvatars => Kind == ExtensionInputKind.Avatars;

    public string Unit => Field.Unit?.Trim() ?? string.Empty;

    public bool HasUnit => Unit.Length > 0;

    /// <summary>1行の欄の幅。数と日付は短い字なので狭くし、単位を欄のすぐ右に置く。ほかは文や URL が入るので広く（商品名の欄の半分ほど）</summary>
    public double InputWidth => Field.Type is ExtensionFieldTypes.Number or ExtensionFieldTypes.Date ? 160 : 360;

    /// <summary>空の欄の中の薄い字。何を入れる欄かが型で決まる物だけ（文字・URL は見出しで足りる）。</summary>
    public string Placeholder => Field.Type switch
    {
        ExtensionFieldTypes.Date => "2026-9-1 のように入れます",
        ExtensionFieldTypes.TextList => "「、」で区切って入れます",
        ExtensionFieldTypes.Number when RangeText() is { } range => range,
        _ => string.Empty,
    };

    /// <summary>欄の下の知らせ（入れられない値・ソフトが欄を変えた）。</summary>
    public AreaNotice Notice { get; } = new();

    /// <summary>人が触ったか。触っていない欄は開いた時の値のまま（<see cref="Read"/>）。</summary>
    public bool IsChanged => _isChanged;

    public string Text
    {
        get => _text;
        set
        {
            if (SetField(ref _text, value))
            {
                Touch();
            }
        }
    }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (SetField(ref _isChecked, value))
            {
                Touch();
            }
        }
    }

    public IReadOnlyList<ExtensionChoiceItem> Choices { get; }

    public ExtensionChoiceItem? SelectedChoice
    {
        get => _selectedChoice;
        set
        {
            // 「選ばない」も null でない行なので、null は人の操作ではない（一覧を組み直す時に部品が書き戻す）。触った印を付けない
            if (value is not null && SetField(ref _selectedChoice, value))
            {
                Touch();
            }
        }
    }

    public ObservableCollection<ExtensionAvatarChip> Chips { get; } = [];

    public ObservableCollection<string> Suggestions { get; } = [];

    public RelayCommand AddCommand { get; }

    /// <summary>
    /// 保存する値。触っていなければ開いた時の値（無ければ null）。読めない字（数・日付）は値の代わりに欄の下に出す文を返す：
    /// 入手日のように空のまま保存すると、空はソフトの値を消す事になるので、ここは止める
    /// </summary>
    internal (JsonElement Value, string? Problem) Read()
    {
        if (!_isChanged)
        {
            return (Opened ?? Null, null);
        }

        switch (Kind)
        {
            case ExtensionInputKind.Bool:
                return (JsonSerializer.SerializeToElement(_isChecked), null);
            case ExtensionInputKind.Choice:
                return (_selectedChoice?.Value is { } chosen ? JsonSerializer.SerializeToElement(chosen) : Null, null);
            case ExtensionInputKind.Avatars:
                return (Chips.Count == 0 ? Null : JsonSerializer.SerializeToElement(Chips.Select(chip => chip.ItemId).ToList()), null);
        }

        var text = _text.Trim();
        if (text.Length == 0)
        {
            return (Null, null);
        }

        switch (Field.Type)
        {
            case ExtensionFieldTypes.Number:
                // 全角の数字・カンマも受ける（日本語の入力のまま打たれる）
                var normalized = text.Normalize(NormalizationForm.FormKC);
                return double.TryParse(normalized, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var number)
                    && double.IsFinite(number)
                        ? (JsonSerializer.SerializeToElement(number), null)
                        : (Null, $"「{Label}」は数で入れてください。");
            case ExtensionFieldTypes.Date:
                // 入手日と同じ読み方（2026-9-1・2026/9/1・2026年9月1日）。書く形は宣言どおり yyyy-MM-dd
                return DateText.Parse(text, isEnd: false, DateOnly.FromDateTime(DateTime.Today)) is { } date
                    ? (JsonSerializer.SerializeToElement(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), null)
                    : (Null, $"「{Label}」は 2026-9-1 のような日付で入れてください。");
            case ExtensionFieldTypes.TextList:
                var items = text.Split(['、', ',', '，', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                return (items.Length == 0 ? Null : JsonSerializer.SerializeToElement(items), null);
            default:
                return (JsonSerializer.SerializeToElement(text), null);
        }
    }

    /// <summary>書きかけに控える入力の今の状態。部品に出ている字・印・選択・札を、そのまま持つ（読めない字も控える）。</summary>
    internal ExtensionInputState Snapshot() => new(
        Namespace, Key, Opened, _text, _isChecked, _selectedChoice?.Value, Chips.Select(chip => chip.ItemId).ToList());

    /// <summary>
    /// 書きかけから入力を戻す。開いた時の値も書きかけを作った時の物に戻す（今開き直した値で比べると、
    /// 間にソフトが変えた事がぶつかりに出なくなる）。選択肢が宣言から消えていて戻せなければ false（戻さない）
    /// </summary>
    internal bool Restore(ExtensionInputState state)
    {
        ExtensionChoiceItem? choice = null;
        if (Kind == ExtensionInputKind.Choice && state.ChoiceValue is not null
            && (choice = Choices.FirstOrDefault(one => one.Value == state.ChoiceValue)) is null)
        {
            return false;
        }

        Opened = state.Opened;
        _text = state.Text;
        _isChecked = state.IsChecked;
        if (Kind == ExtensionInputKind.Choice)
        {
            _selectedChoice = choice ?? Choices[0];
        }

        if (Kind == ExtensionInputKind.Avatars)
        {
            Chips.Clear();
            foreach (var id in state.ChipIds)
            {
                Push(id);
            }
        }

        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(IsChecked));
        OnPropertyChanged(nameof(SelectedChoice));
        Touch();
        return true;
    }

    /// <summary>Core の確かめ（<see cref="ExtensionValues.CheckUserInput"/>）で断られた理由を、欄の下に出す文にする。</summary>
    internal string ProblemText(ExtensionProblem problem) => problem.Code switch
    {
        // 外した欄が隠した欄にも無いと、Core は見出しを知らず key で言う。開いた時の見出しで言い直す
        "fieldGone" => $"「{Label}」は、ソフトが欄を外したので保存できません。",
        _ => problem.Message,
    };

    private void Touch()
    {
        _isChanged = true;
        Notice.Clear();
    }

    private void AddAvatar(string? text)
    {
        if (text is not { Length: > 0 } || _avatars.IdOf(text) is not { } id || Chips.Any(chip => chip.ItemId == id))
        {
            return;
        }

        Push(id);
        Touch();
    }

    private void Push(string id)
    {
        ExtensionAvatarChip? chip = null;
        chip = new ExtensionAvatarChip
        {
            // 登録簿に無いアバターは ID のまま出す（商品ページの札と同じ）
            Text = _avatars.TextOf(id) ?? id,
            ItemId = id,
            RemoveCommand = new RelayCommand(() =>
            {
                if (chip is not null && Chips.Remove(chip))
                {
                    Touch();
                }
            }),
        };
        Chips.Add(chip);
    }

    private List<ExtensionChoiceItem> BuildChoices()
    {
        if (Kind != ExtensionInputKind.Choice)
        {
            return [new ExtensionChoiceItem(null, string.Empty)];
        }

        var list = new List<ExtensionChoiceItem> { new(null, "選ばない") };
        list.AddRange((Field.Options ?? []).Select(option => new ExtensionChoiceItem(
            option.Value, string.IsNullOrWhiteSpace(option.Label) ? option.Value : option.Label.Trim())));

        // 宣言から消えた選択肢の値も、今の値として出す（触らなければそのまま残る）
        if (Opened is { ValueKind: JsonValueKind.String } value && list.All(choice => choice.Value != value.GetString()))
        {
            list.Add(new ExtensionChoiceItem(value.GetString(), value.GetString()!));
        }

        return list;
    }

    private string OpenedText()
    {
        if (Opened is not { } value || Kind != ExtensionInputKind.Text)
        {
            return string.Empty;
        }

        return Field.Type switch
        {
            ExtensionFieldTypes.Number when value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
                => number.ToString("0.###############", CultureInfo.CurrentCulture),
            ExtensionFieldTypes.TextList when value.ValueKind == JsonValueKind.Array
                => string.Join("、", value.EnumerateArray().Select(one => one.ValueKind == JsonValueKind.String ? one.GetString() : one.GetRawText())),
            _ => value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText(),
        };
    }

    private string? RangeText() => (Field.Min, Field.Max) switch
    {
        ({ } min, { } max) => $"{min.ToString(CultureInfo.CurrentCulture)}〜{max.ToString(CultureInfo.CurrentCulture)}",
        ({ } min, null) => $"{min.ToString(CultureInfo.CurrentCulture)} 以上",
        (null, { } max) => $"{max.ToString(CultureInfo.CurrentCulture)} 以下",
        _ => null,
    };
}

using System.Globalization;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.App.ViewModels;

/// <summary>欄を照らせるか（<see cref="ExtensionModule.Status"/>）。</summary>
public enum ExtensionFieldStatus
{
    Ready,

    /// <summary>起動の裏の読み込みの途中・<c>search</c> を付けた直後。</summary>
    Loading,

    /// <summary>起動の読み込みが失敗した（起動し直すまで読まない）。</summary>
    Failed,

    /// <summary>欄やソフトが無い（宣言から外した・消した）・検索に使えない型になった。</summary>
    Missing,
}

/// <summary>
/// 条件「ほかのソフトの情報」の欄1つ（docs/spec/local-api-extensions-search.md「検索の条件」）。照らす中身は Core の <see cref="ExtensionCondition"/>（API と同じ）。
///
/// **部品は1つで、中に型ごとの節（数・真偽・選択肢）を持つ**。保存した状態は欄の名前（<c>名前空間/欄</c>）しか持たず、
/// 読み込み前や欄が無くなった時は型が分からないため、型ごとに部品を分けると、開いた時にどの部品を作るか決められない。
/// 型が分からない間も、読んだ値（下限・上限・選んだ物・積んだ値）はそのまま書き戻す（API で保存した条件を開いて保存し直しても壊さない）。
///
/// 数の節は double（小数も持つ）で、見た目は範囲（<see cref="RangeModule"/>）と同じ形。目盛りは直線だけ（対数などは次の段）。
/// 選択肢の節は候補から積む部品（<see cref="ListModule"/>）を中に持ち、その見た目を使う。
/// 「記録のある商品」「記録の無い商品」はどの型にも出す（条件「最近」と同じ。両方は外せない）
/// </summary>
public sealed class ExtensionModule : SearchModule
{
    /// <summary>真偽の「両方」。保存の形は Core と同じ（<see cref="SearchModuleConditions.BothKey"/>）。</summary>
    private static readonly string BothKey = SearchModuleConditions.BothKey;

    /// <summary>スライダの目盛りの数（範囲と同じ 0〜100）。</summary>
    private const double SliderSpan = 100;

    /// <summary>分布の帯の棒の数（範囲の帯と同じ。目盛の10刻みと噛み合う）。</summary>
    private const int HistogramBuckets = 40;

    private readonly Func<ExtensionSearchView> _view;
    private string _reference = string.Empty;
    private string? _minText;
    private string? _maxText;
    private bool _minEnabled = true;
    private bool _maxEnabled = true;
    private bool _showMatched = true;
    private bool _showUnspecified;
    private int _matchedCount = -1;
    private int _unspecifiedCount = -1;
    private ChoiceOption _selected;
    private bool _loading;
    private ExtensionSearchField? _field;
    private ExtensionFieldStatus _status = ExtensionFieldStatus.Loading;
    private string? _softwareLabel;

    // 欄が分からない間に出す名前の元。開いた状態の要約（保存した時の1行）と、この部品で最後に分かった名前
    private string? _savedSummary;
    private string? _lastLabel;
    private string? _lastDescription;
    private (double Low, double High)? _bounds;
    private IReadOnlyList<HistogramBar>? _histogram;
    private RelayCommand? _clearMin;
    private RelayCommand? _clearMax;

    public ExtensionModule(Func<ExtensionSearchView> view)
        : base(SearchModuleKind.Extension)
    {
        _view = view;
        BoolOptions =
        [
            new ChoiceOption(ExtensionCondition.YesKey, "はい"),
            new ChoiceOption(ExtensionCondition.NoKey, "いいえ"),
            new ChoiceOption(BothKey, "両方"),
        ];
        _selected = BoolOptions[2];

        // 選択肢の節。候補は欄の宣言の選択肢から（RefreshSource）。照らすのは外の条件なので、中の照らし方は件数にだけ使う
        Choices = new ListModule(
            SearchModuleKind.Extension,
            allowsAnd: true,
            "選択肢を入力",
            "選べる値はありません",
            (item, context, key, _) => ValueOf(item) is string value && value == key);
        Choices.Changed += () =>
        {
            if (!_loading)
            {
                OnPropertyChanged(nameof(SummaryText));
                NotifyChanged();
            }
        };
        RefreshSource();
    }

    /// <summary>状態に書く欄（<c>名前空間/欄</c>）。</summary>
    public string Reference => _reference;

    public ExtensionFieldStatus Status => _status;

    /// <summary>照らせない時の文（欄に出す）。照らせる時は null。</summary>
    public string? ProblemText => _status switch
    {
        ExtensionFieldStatus.Loading => "ほかのソフトの情報を読み込んでいます",
        ExtensionFieldStatus.Failed => "ほかのソフトの情報を読み込めませんでした。アプリを再起動すると読み込みます",
        ExtensionFieldStatus.Missing => "この条件の欄はありません",
        _ => null,
    };

    public bool HasProblem => _status != ExtensionFieldStatus.Ready;

    public bool IsNumber => _status == ExtensionFieldStatus.Ready && FieldType == ExtensionFieldTypes.Number;

    public bool IsBool => _status == ExtensionFieldStatus.Ready && FieldType == ExtensionFieldTypes.Bool;

    public bool IsChoice => _status == ExtensionFieldStatus.Ready && FieldType == ExtensionFieldTypes.Choice;

    /// <summary>「表示するもの」は照らせる時だけ出す（照らせない欄は何も当たらないので、切り替えても変わらない）。</summary>
    public bool ShowsRecordToggles => _status == ExtensionFieldStatus.Ready;

    /// <summary>
    /// 見出しは「ソフトの名前：欄の名前」（メニューと同じ）。欄やソフトが無い時は名前が分からないので、条件の種類の名前にする
    /// </summary>
    public override string Label => _field is { } known && _softwareLabel is { } software
        ? $"{software}：{FieldLabel(known.Field)}"
        : base.Label;

    /// <summary>
    /// 本体の1行目（保存した検索の部品の <c>Description</c> と同じ形）。見出しは「ソフトの名前：欄の名前」で、狭い幅ではソフトの名前の後ろで切れて欄の名前が読めない。
    /// 見出しはメニューと同じ字のままにし、ここで折り返して全部を読ませる
    /// </summary>
    public string Description => _field is { } known
        ? _softwareLabel is { } software ? $"{software}の「{FieldLabel(known.Field)}」" : $"「{FieldLabel(known.Field)}」"
        : _lastDescription ?? SavedName ?? _reference;

    /// <summary>
    /// 欄が分からない間（読み込み中・失敗・欄が無い）に、どの欄の条件だったかを言う1行。保存した時の要約は「ソフト：欄：中身」で、
    /// 区切りも名前の中も「：」なので欄の名前だけは切り出せない。頭の「除く：」だけ外して1行ごと出す。欄の分からないまま保存した要約（頭が条件の種類の名前）は使わない
    /// </summary>
    private string? SavedName
    {
        get
        {
            var text = _savedSummary?.Trim();
            if (text is { Length: > 0 } && text.StartsWith("除く：", StringComparison.Ordinal))
            {
                text = text["除く：".Length..].Trim();
            }

            return string.IsNullOrEmpty(text) || text.StartsWith(base.Label, StringComparison.Ordinal) ? null : text;
        }
    }

    /// <summary>欄が分からなくなった後も、要約の頭はこの部品で最後に分かった名前にする（保存し直しで名前を落とさない）。</summary>
    protected override string SummaryHead => _field is null && _lastLabel is { } last ? last : Label;

    public bool HasDescription => Description.Length > 0;

    public override string Hint => _field?.Field.Type switch
    {
        ExtensionFieldTypes.Number => "ほかのソフトが記録した数で絞ります。",
        ExtensionFieldTypes.Bool => "ほかのソフトが記録した「はい・いいえ」で絞ります。",
        ExtensionFieldTypes.Choice => "ほかのソフトが記録した選択肢で絞ります。",
        _ => base.Hint,
    };

    public override bool SupportsExclude => true;

    // ---- 数の節 ----

    public string? MinText
    {
        get => _minText;
        set => SetText(ref _minText, value, nameof(MinText), nameof(HasMin), nameof(LowPosition));
    }

    public string? MaxText
    {
        get => _maxText;
        set => SetText(ref _maxText, value, nameof(MaxText), nameof(HasMax), nameof(HighPosition));
    }

    public bool HasMin => !string.IsNullOrEmpty(_minText);

    public bool HasMax => !string.IsNullOrEmpty(_maxText);

    public bool MinEnabled
    {
        get => _minEnabled;
        set
        {
            if (SetField(ref _minEnabled, value))
            {
                OnPropertyChanged(nameof(SummaryText));
                NotifyChanged();
            }
        }
    }

    public bool MaxEnabled
    {
        get => _maxEnabled;
        set
        {
            if (SetField(ref _maxEnabled, value))
            {
                OnPropertyChanged(nameof(SummaryText));
                NotifyChanged();
            }
        }
    }

    public RelayCommand ClearMinCommand => _clearMin ??= new(() => MinText = null);

    public RelayCommand ClearMaxCommand => _clearMax ??= new(() => MaxText = null);

    /// <summary>スライダの端（宣言の min・max、無ければ記録のある値の最小・最大）。値が無ければ 0〜0。</summary>
    public string MinimumLabel => Format(Bounds.Low);

    public string MaximumLabel => Format(Bounds.High);

    public string Unit => _field?.Field.Unit ?? string.Empty;

    public string MinHint => "この数以上の商品を表示します。";

    public string MaxHint => "この数以下の商品を表示します。";

    /// <summary>下のスライダの位置（0〜100。端から端を直線で配る）。空の下限は左端。</summary>
    public double LowPosition
    {
        get => ExtensionCondition.ParseDouble(_minText) is { } min ? PositionOf(min) : 0;
        set => MinText = Format(ValueAt(value));
    }

    public double HighPosition
    {
        get => ExtensionCondition.ParseDouble(_maxText) is { } max ? PositionOf(max) : SliderSpan;
        set => MaxText = Format(ValueAt(value));
    }

    /// <summary>
    /// 分布の帯（範囲の条件の帯と同じ描き方）。記録のある商品がどこに集まっているかが見えると、範囲を決められる。
    /// つまみと同じ直線の配り方で数えるので、帯の位置とつまみの位置が合う。端の外の値（宣言の min・max の外）は数えない
    /// </summary>
    public IReadOnlyList<HistogramBar> Histogram => _histogram ??= BuildHistogram();

    public bool HasHistogram => Histogram.Count > 0;

    // ---- 真偽の節 ----

    public IReadOnlyList<ChoiceOption> BoolOptions { get; }

    public ChoiceOption SelectedBool
    {
        get => _selected;
        set
        {
            if (value is not null && SetField(ref _selected, value))
            {
                OnPropertyChanged(nameof(SummaryText));
                NotifyChanged();
            }
        }
    }

    // ---- 選択肢の節 ----

    /// <summary>候補から積む部品（見た目は候補から積む条件と同じ）。</summary>
    public ListModule Choices { get; }

    // ---- 表示するもの ----

    /// <summary>記録のある商品（値の条件に当たる物）を出すか。最後の1つは外せない。</summary>
    public bool ShowMatched
    {
        get => _showMatched;
        set => SetShown(ref _showMatched, value, _showUnspecified, nameof(ShowMatched));
    }

    /// <summary>記録の無い商品（その欄に値が無い商品）を出すか。</summary>
    public bool ShowUnspecified
    {
        get => _showUnspecified;
        set => SetShown(ref _showUnspecified, value, _showMatched, nameof(ShowUnspecified));
    }

    public string RecordedLabel => _matchedCount < 0 ? "記録のある商品" : $"記録のある商品（{_matchedCount}）";

    public string UnrecordedLabel => _unspecifiedCount < 0 ? "記録の無い商品" : $"記録の無い商品（{_unspecifiedCount}）";

    /// <summary>
    /// 欄の今の姿を読み直す（起動の読み込みを読み終えた・宣言が変わった）。見出し・節の出し分け・候補を知らせ直す。
    /// 欄の状態は索引の姿から直に読む（作った条件は値を変えるたびに捨てるので、そちらから読むと古い事がある）
    /// </summary>
    public void RefreshSource()
    {
        var view = _view();
        var parsed = ExtensionCondition.ParseReference(_reference);
        var field = parsed is { } reference ? view.Field(reference.Namespace, reference.Key) : null;
        _softwareLabel = parsed is { } named && view.Labels.TryGetValue(named.Namespace, out var label) ? label : null;
        var searchable = field is { Values: not null, Field.Search: true }
            && field.Field.Type is ExtensionFieldTypes.Number or ExtensionFieldTypes.Bool or ExtensionFieldTypes.Choice;
        _status = field is null
            // 宣言を全部読めていれば、無い欄は無い（宣言の後に値の読み込みが失敗しても、宣言に無い欄まで「読み込めませんでした」と言わない）
            ? view.IsReady ? ExtensionFieldStatus.Missing : view.HasFailed ? ExtensionFieldStatus.Failed : ExtensionFieldStatus.Loading
            : !searchable ? ExtensionFieldStatus.Missing
            : field.IsLoaded ? ExtensionFieldStatus.Ready
            // 名前空間1つだけの失敗（field.IsFailed）は、起動の読み込み全体が終わっても読み終えないので、同じ文を出す
            : view.HasFailed || field.IsFailed ? ExtensionFieldStatus.Failed
            : ExtensionFieldStatus.Loading;
        _field = searchable ? field : null;
        _bounds = null;
        _histogram = null;
        if (_field is not null)
        {
            _lastLabel = _softwareLabel is null ? null : Label;
            _lastDescription = Description;
        }

        _loading = true;
        try
        {
            Choices.SetSuggestions((_field?.Field.Options ?? []).Select(option => (OptionText(option), option.Value)));
        }
        finally
        {
            _loading = false;
        }

        Unprepare();
        foreach (var name in new[]
        {
            nameof(Status), nameof(ProblemText), nameof(HasProblem), nameof(IsNumber), nameof(IsBool), nameof(IsChoice),
            nameof(ShowsRecordToggles), nameof(Label), nameof(Description), nameof(HasDescription), nameof(Hint), nameof(SpokenLabel), nameof(Unit),
            nameof(MinimumLabel), nameof(MaximumLabel), nameof(LowPosition), nameof(HighPosition), nameof(Histogram), nameof(HasHistogram),
            nameof(IsActive), nameof(SummaryText), nameof(CollapsedSummary),
        })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>照らせない欄は何も当たらない条件として効かせる（Core の <see cref="ExtensionCondition.IsActive"/> と同じ。黙って全部を通すと、欄が無くなった事に気付けない）。</summary>
    protected override bool HasCondition => _status != ExtensionFieldStatus.Ready || !(_showMatched && _showUnspecified && !FiltersValue);

    protected override ItemCondition BuildCondition() => ExtensionCondition.From(Write(new SearchModuleState { Kind = nameof(SearchModuleKind.Extension) }));

    protected override string SummaryBody
    {
        get
        {
            if (!_showMatched)
            {
                return "記録の無い商品だけ";
            }

            var value = ValueText;
            return _showUnspecified ? $"{value}（記録の無い商品も含める）".TrimStart() : value;
        }
    }

    /// <summary>何も絞らない姿（両方を出し、値でも絞らない）にする（条件「最近」の「条件をクリア」と同じ）。欄は人が選んだ物なので消さない</summary>
    public override void Clear()
    {
        _minText = null;
        _maxText = null;
        _minEnabled = true;
        _maxEnabled = true;
        _selected = BoolOptions[2];
        _showMatched = true;
        _showUnspecified = true;
        _loading = true;
        try
        {
            Choices.Load(new SearchModuleState { Kind = nameof(SearchModuleKind.Extension) });
        }
        finally
        {
            _loading = false;
        }

        foreach (var name in new[]
        {
            nameof(MinText), nameof(MaxText), nameof(HasMin), nameof(HasMax), nameof(MinEnabled), nameof(MaxEnabled),
            nameof(LowPosition), nameof(HighPosition), nameof(SelectedBool), nameof(ShowMatched), nameof(ShowUnspecified),
            nameof(SummaryText),
        })
        {
            OnPropertyChanged(name);
        }

        Unprepare();
    }

    public override void RefreshCounts(IReadOnlyList<ItemRecord> items, SearchModuleContext context)
    {
        if (_field is not { } field || _status != ExtensionFieldStatus.Ready)
        {
            _matchedCount = -1;
            _unspecifiedCount = -1;
        }
        else
        {
            var condition = (ExtensionCondition)ConditionFor(context);
            _matchedCount = items.Count(item => field.TryGetValue(item.Id, out var value) && condition.ValueMatches(field.Field.Type, value));
            _unspecifiedCount = items.Count(item => !field.TryGetValue(item.Id, out _));
            if (IsChoice)
            {
                Choices.RefreshCounts(items, context);
            }
            else if (IsBool)
            {
                foreach (var option in BoolOptions)
                {
                    option.Count = items.Count(item => field.TryGetValue(item.Id, out var value) && value is bool flag
                        && (option.Key == BothKey || flag == (option.Key == ExtensionCondition.YesKey)));
                }
            }
        }

        OnPropertyChanged(nameof(RecordedLabel));
        OnPropertyChanged(nameof(UnrecordedLabel));
    }

    protected override void OnOrdinalChanged() => Choices.Ordinal = Ordinal;

    /// <summary>型が分からない間も、読んだ値は全部そのまま書く（保存し直しで API の条件を壊さない）。</summary>
    protected override SearchModuleState Write(SearchModuleState state)
        => state with
        {
            Fields = _reference.Length == 0 ? [] : [_reference],
            Min = _minText,
            Max = _maxText,
            MinEnabled = _minEnabled,
            MaxEnabled = _maxEnabled,
            Choice = _selected.Key,
            Items = Choices.Chips.Select(chip => chip.Key).ToList(),
            MatchAll = Choices.MatchAll,
            ShowMatched = _showMatched,
            ShowUnspecified = _showUnspecified,

            // 欄が分からない間は、開いた時の要約をそのまま書き戻す（欄の名前を知らないまま要約を作ると、保存し直しで名前が消える）
            Summary = _field is null && _lastLabel is null && SavedName is not null ? _savedSummary : state.Summary,
        };

    /// <summary>全部を入れ直す（履歴は同じ種類の n 番目へ当てるので、別の欄の状態が載ることがある）。</summary>
    protected override void Read(SearchModuleState state)
    {
        _reference = state.Fields.FirstOrDefault()?.Trim() ?? string.Empty;

        // 履歴は同じ種類の n 番目へ当てるので、前の欄の名前を残さない
        _savedSummary = state.Summary;
        _lastLabel = null;
        _lastDescription = null;
        _minText = state.Min;
        _maxText = state.Max;
        _minEnabled = state.MinEnabled;
        _maxEnabled = state.MaxEnabled;
        _selected = BoolOptions.FirstOrDefault(option => option.Key == state.Choice) ?? BoolOptions[2];

        // 両方切った状態は作らない（Core の読み方と同じく、記録のある商品を出す側に戻す）
        _showUnspecified = state.ShowUnspecified;
        _showMatched = state.ShowMatched || !_showUnspecified;
        _loading = true;
        try
        {
            Choices.Load(new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Items = state.Items, MatchAll = state.MatchAll });
        }
        finally
        {
            _loading = false;
        }

        foreach (var name in new[]
        {
            nameof(Reference), nameof(MinText), nameof(MaxText), nameof(HasMin), nameof(HasMax), nameof(MinEnabled), nameof(MaxEnabled),
            nameof(SelectedBool), nameof(ShowMatched), nameof(ShowUnspecified),
        })
        {
            OnPropertyChanged(name);
        }

        RefreshSource();
    }

    private string FieldType => _field?.Field.Type ?? string.Empty;

    private bool FiltersValue => FieldType switch
    {
        ExtensionFieldTypes.Number => (_minEnabled && ExtensionCondition.ParseDouble(_minText) is not null)
            || (_maxEnabled && ExtensionCondition.ParseDouble(_maxText) is not null),
        ExtensionFieldTypes.Bool => _selected.Key != BothKey,
        ExtensionFieldTypes.Choice => Choices.Chips.Count > 0,
        _ => false,
    };

    private string ValueText => FieldType switch
    {
        ExtensionFieldTypes.Number => RangeText,
        ExtensionFieldTypes.Bool => _selected.Key == BothKey ? string.Empty : _selected.Label,
        ExtensionFieldTypes.Choice => JoinValues(Choices.Chips.Select(chip => chip.Text), Choices.MatchAll),
        _ => string.Empty,
    };

    private string RangeText
    {
        get
        {
            var min = _minEnabled ? ExtensionCondition.ParseDouble(_minText) : null;
            var max = _maxEnabled ? ExtensionCondition.ParseDouble(_maxText) : null;
            return (min, max) switch
            {
                (null, null) => string.Empty,
                ({ } low, null) => $"{Format(low)}{Unit}以上",
                (null, { } high) => $"{Format(high)}{Unit}以下",
                ({ } low, { } high) => $"{Format(low)}〜{Format(high)}{Unit}",
            };
        }
    }

    private (double Low, double High) Bounds
    {
        get
        {
            if (_bounds is { } known)
            {
                return known;
            }

            var numbers = _field?.Values?.Values.OfType<double>().ToList() ?? [];
            var low = _field?.Field.Min ?? (numbers.Count > 0 ? numbers.Min() : 0);
            var high = _field?.Field.Max ?? (numbers.Count > 0 ? numbers.Max() : 0);
            _bounds = (low, Math.Max(low, high));
            return _bounds.Value;
        }
    }

    private IReadOnlyList<HistogramBar> BuildHistogram()
    {
        if (!IsNumber || _field?.Values is not { } values)
        {
            return [];
        }

        var (low, high) = Bounds;
        var counts = new int[HistogramBuckets];
        foreach (var value in values.Values.OfType<double>().Where(value => value >= low && value <= high))
        {
            counts[Math.Clamp((int)(PositionOf(value) / SliderSpan * HistogramBuckets), 0, HistogramBuckets - 1)]++;
        }

        return RangeModule.Bars(counts);
    }

    private double PositionOf(double value)
    {
        var (low, high) = Bounds;
        return high <= low ? 0 : Math.Clamp((value - low) / (high - low) * SliderSpan, 0, SliderSpan);
    }

    private double ValueAt(double position)
    {
        var (low, high) = Bounds;
        var value = low + ((high - low) * Math.Clamp(position, 0, SliderSpan) / SliderSpan);

        // 宣言に刻み（step）があれば合わせる。無ければ有効数字3桁に丸める（スライダの位置から出た 12.3456… をそのまま欄に出さない）
        return _field?.Field.Step is > 0 and var step
            ? Math.Round(value / step) * step
            : value == 0 ? 0 : Math.Round(value, Math.Max(0, 2 - (int)Math.Floor(Math.Log10(Math.Abs(value)))));
    }

    // スライダから欄へ入れた字はそのまま状態に入る。カンマを畳んで読むので、小数点がカンマの言語の字（12,5）にしない
    private static string Format(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string FieldLabel(ExtensionField field) => field.Label.Trim().Length > 0 ? field.Label.Trim() : field.Key;

    private static string OptionText(ExtensionChoice option) => option.Label.Trim().Length > 0 ? option.Label.Trim() : option.Value;

    private object? ValueOf(ItemRecord item) => _field is { } field && field.TryGetValue(item.Id, out var value) ? value : null;

    private void SetText(ref string? target, string? value, string name, string has, string position)
    {
        var trimmed = string.IsNullOrWhiteSpace(value) ? null : value;
        if (target == trimmed)
        {
            return;
        }

        target = trimmed;
        OnPropertyChanged(name);
        OnPropertyChanged(has);
        OnPropertyChanged(position);
        OnPropertyChanged(nameof(SummaryText));
        NotifyChangedSoon();
    }

    private void SetShown(ref bool target, bool value, bool other, string name)
    {
        // 最後の1つは外せない（両方外すと何も出ない。条件「最近」・対応アバターと同じ）。チェックの見た目を戻すために知らせ直す
        if (!value && !other)
        {
            OnPropertyChanged(name);
            return;
        }

        if (target == value)
        {
            return;
        }

        target = value;
        OnPropertyChanged(name);
        OnPropertyChanged(nameof(SummaryText));
        NotifyChanged();
    }
}

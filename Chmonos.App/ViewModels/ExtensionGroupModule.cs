using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 条件「ほかのソフトの情報」で、宣言の <c>group</c> にまとめた欄の1行（docs/spec/local-api-extensions-search.md「欄をまとめる（group）」）。
/// 選択肢の欄は「指定なし・各選択肢」、真偽の欄は「指定なし・はい・いいえ」を選ぶ。欄が無くなった行は選べず「この欄はありません」と出す
/// </summary>
public sealed class ExtensionGroupRow : ViewModelBase
{
    /// <summary>「指定なし」の鍵。状態には書かない（行を書かない）。</summary>
    public const string NoneKey = "";

    private readonly Action<ExtensionGroupRow> _changed;
    private ChoiceOption _selected;

    public ExtensionGroupRow(string key, string label, IReadOnlyList<ChoiceOption> options, bool isMissing, Action<ExtensionGroupRow> changed)
    {
        Key = key;
        Label = label;
        Options = options;
        IsMissing = isMissing;
        _changed = changed;
        _selected = options[0];
    }

    /// <summary>欄の鍵（名前空間を除いた名前）。</summary>
    public string Key { get; }

    public string Label { get; }

    /// <summary>先頭は「指定なし」。</summary>
    public IReadOnlyList<ChoiceOption> Options { get; }

    public bool IsMissing { get; }

    public bool IsAvailable => !IsMissing;

    public string MissingText => "この欄はありません";

    /// <summary>選んだ値。ComboBox は ItemsSource を替える時に null を書き戻すので、null は無視する。</summary>
    public ChoiceOption Selected
    {
        get => _selected;
        set
        {
            if (value is not null && SetField(ref _selected, value))
            {
                _changed(this);
            }
        }
    }

    /// <summary>知らせを出さずに選び直す（読み戻し・クリア）。</summary>
    internal void SelectQuietly(string key)
    {
        var option = Options.FirstOrDefault(candidate => candidate.Key == key) ?? Options[0];
        if (!ReferenceEquals(option, _selected))
        {
            _selected = option;
            OnPropertyChanged(nameof(Selected));
        }
    }
}

/// <summary>
/// 条件「ほかのソフトの情報」で、宣言の <c>group</c> にまとめた欄を1つで絞る部品（docs/spec/local-api-extensions-search.md「欄をまとめる（group）」）。
/// 照らすのは Core の <see cref="ExtensionGroupCondition"/>（保存した検索・API と同じ判定）。
///
/// **正本は読んだままの行の対**（<see cref="_rows"/>）。画面の行からは書かない：読み込み中・失敗・group が無い間は行が無く、
/// 行から書くと保存し直しで条件が消える。欄が無くなった行と、宣言から消えた選択肢の値も、そのまま書き戻す
/// </summary>
public sealed class ExtensionGroupModule : SearchModule
{
    private readonly Func<ExtensionSearchView> _view;
    private string _reference = string.Empty;
    private List<(string Reference, string Value)> _rows = [];
    private bool _showMatched = true;
    private bool _showUnspecified;
    private readonly ExtensionRecordChoice _records = new();
    private int _matchedCount = -1;
    private int _unspecifiedCount = -1;
    private ExtensionFieldStatus _status = ExtensionFieldStatus.Loading;
    private string? _softwareLabel;
    private IReadOnlyList<ExtensionSearchField> _members = [];
    private IReadOnlyList<ExtensionGroupRow> _rowViews = [];
    private string _rowShape = string.Empty;
    private bool _loading;

    public ExtensionGroupModule(Func<ExtensionSearchView> view)
        : base(SearchModuleKind.ExtensionGroup)
    {
        _view = view;
        RefreshSource();
    }

    /// <summary>状態に書くまとまり（<c>名前空間/group</c>）。</summary>
    public string Reference => _reference;

    public ExtensionFieldStatus Status => _status;

    /// <summary>1欄1行。照らせない間（読み込み中・失敗・group が無い）は空。</summary>
    public IReadOnlyList<ExtensionGroupRow> Rows => _rowViews;

    public string? ProblemText => _status switch
    {
        ExtensionFieldStatus.Loading => "ほかのソフトの情報を読み込んでいます",
        ExtensionFieldStatus.Failed => "ほかのソフトの情報を読み込めませんでした。アプリを再起動すると読み込みます",
        ExtensionFieldStatus.Missing => "この条件の欄はありません",
        _ => null,
    };

    public bool HasProblem => _status != ExtensionFieldStatus.Ready;

    /// <summary>「表示するもの」は照らせる時だけ出す（照らせない間は何も当たらないので、切り替えても変わらない）。</summary>
    public bool ShowsRecordToggles => _status == ExtensionFieldStatus.Ready;

    private string? Namespace => ExtensionCondition.ParseReference(_reference)?.Namespace;

    private string GroupName => ExtensionCondition.ParseReference(_reference)?.Key ?? _reference;

    /// <summary>見出しは「ソフトの名前：まとまりの名前」（メニューと同じ）。まとまりの名前は状態にあるので、ソフトが分からない時も出せる。</summary>
    public override string Label => GroupName.Length == 0 ? base.Label : $"{_softwareLabel ?? base.Label}：{GroupName}";

    /// <summary>本体の1行目（単独の欄の部品と同じく、狭い幅で見出しが切れても名前を読めるように折り返して出す）。</summary>
    public string Description => GroupName.Length == 0 ? string.Empty
        : _softwareLabel is { } software ? $"{software}の「{GroupName}」" : $"「{GroupName}」";

    public bool HasDescription => Description.Length > 0;

    public override string Hint => "ほかのソフトが記録した値をまとめて絞ります。";

    public override bool SupportsExclude => true;

    /// <summary>記録のある商品（どれかの欄に値があり、選んだ行に全部当たる物）を出すか。最後の1つは外せない。</summary>
    public bool ShowMatched
    {
        get => _showMatched;
        set => SetShown(ref _showMatched, value, _showUnspecified, nameof(ShowMatched));
    }

    /// <summary>記録の無い商品（まとまりのどの欄にも値が無い商品）を出すか。</summary>
    public bool ShowUnspecified
    {
        get => _showUnspecified;
        set => SetShown(ref _showUnspecified, value, _showMatched, nameof(ShowUnspecified));
    }

    /// <summary>「表示するもの」の三択（記録のある商品のみ・記録の無い商品のみ・両方。件数付き）。</summary>
    public IReadOnlyList<ChoiceOption> RecordOptions => _records.Options;

    /// <summary>選んだ「表示するもの」。正本は2つの真偽（状態の形のまま）。ComboBox は ItemsSource を替える時に null を書き戻すので、null は無視する。</summary>
    public ChoiceOption SelectedRecord
    {
        get => _records.OptionOf(_showMatched, _showUnspecified);
        set
        {
            if (value is null)
            {
                return;
            }

            var (matched, unspecified) = ExtensionRecordChoice.FlagsOf(value);
            if (matched == _showMatched && unspecified == _showUnspecified)
            {
                return;
            }

            _showMatched = matched;
            _showUnspecified = unspecified;
            OnPropertyChanged(nameof(ShowMatched));
            OnPropertyChanged(nameof(ShowUnspecified));
            OnPropertyChanged(nameof(SelectedRecord));
            OnPropertyChanged(nameof(SummaryText));
            NotifyChanged();
        }
    }

    /// <summary>
    /// まとまりの今の姿を読み直す（起動の読み込みを読み終えた・宣言や値が変わった）。値の書き込みのたびにも来るので、
    /// 行は欄の並び・選択肢が変わった時だけ作り直す（毎回作ると ComboBox が選んだ値を null で書き戻す）
    /// </summary>
    public void RefreshSource()
    {
        var view = _view();
        var ns = Namespace;
        _softwareLabel = ns is not null && view.Labels.TryGetValue(ns, out var label) ? label : null;

        // 判定（ExtensionGroupCondition.Prepare）と同じく、宣言を読み終えてから欄を見る
        _members = view.IsReady && ns is not null ? ExtensionGroupCondition.Members(view, ns, GroupName) : [];
        _status = _members.Count == 0
            ? view.IsReady ? ExtensionFieldStatus.Missing : view.HasFailed ? ExtensionFieldStatus.Failed : ExtensionFieldStatus.Loading
            : _members.All(entry => entry.IsLoaded && entry.Values is not null) ? ExtensionFieldStatus.Ready
            : view.HasFailed || _members.Any(entry => entry.IsFailed) ? ExtensionFieldStatus.Failed
            : ExtensionFieldStatus.Loading;
        RebuildRows();

        Unprepare();
        foreach (var name in new[]
        {
            nameof(Status), nameof(ProblemText), nameof(HasProblem), nameof(ShowsRecordToggles), nameof(Label), nameof(Description),
            nameof(HasDescription), nameof(SpokenLabel), nameof(IsActive), nameof(SummaryText), nameof(CollapsedSummary),
        })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>照らせない間は何も当たらない条件として効かせる（Core の <see cref="ExtensionGroupCondition.IsActive"/> と同じ式）。</summary>
    protected override bool HasCondition => _status != ExtensionFieldStatus.Ready || !(_showMatched && _showUnspecified && ActiveRows.Count == 0);

    protected override ItemCondition BuildCondition()
        => ExtensionGroupCondition.From(Write(new SearchModuleState { Kind = nameof(SearchModuleKind.ExtensionGroup) }));

    protected override string SummaryBody
    {
        get
        {
            if (!_showMatched)
            {
                return "記録の無い商品だけ";
            }

            // 欄の名前と値の間に「：」を置くと、見出しとの区切りと見分けられないので、値は鉤括弧で囲む
            var value = string.Join("・", ActiveRows.Select(row => $"{RowLabel(row.Field.Field)}「{OptionLabel(row.Field.Field, row.Value)}」"));
            return _showUnspecified ? $"{value}（記録の無い商品も含める）".TrimStart() : value;
        }
    }

    /// <summary>何も絞らない姿（両方を出し、どの行も指定なし）にする。まとまりは人が選んだ物なので消さない。</summary>
    public override void Clear()
    {
        _rows = [];
        _showMatched = true;
        _showUnspecified = true;
        SelectRowsQuietly();
        foreach (var name in new[] { nameof(ShowMatched), nameof(ShowUnspecified), nameof(SelectedRecord), nameof(SummaryText) })
        {
            OnPropertyChanged(name);
        }

        Unprepare();
    }

    /// <summary>
    /// 行ごとの件数は、ほかの条件（<paramref name="items"/>）と、この部品のほかの行のもとで数える（SearchFilterPass のまとまりの数え方と同じ。
    /// その行だけを選び直した時に出る件数）。「指定なし」は、ほかの行のもとで記録のある商品の数
    /// </summary>
    public override void RefreshCounts(IReadOnlyList<ItemRecord> items, SearchModuleContext context)
    {
        if (_status != ExtensionFieldStatus.Ready)
        {
            _matchedCount = -1;
            _unspecifiedCount = -1;
            foreach (var option in _rowViews.SelectMany(row => row.Options))
            {
                option.Count = -1;
            }
        }
        else
        {
            var active = ActiveRows;
            var recorded = items.Where(item => _members.Any(entry => entry.TryGetValue(item.Id, out _))).ToList();
            _matchedCount = recorded.Count(item => active.All(row => ExtensionGroupCondition.RowMatches(row.Field, row.Value, item.Id)));
            _unspecifiedCount = items.Count - recorded.Count;
            foreach (var row in _rowViews.Where(row => !row.IsMissing))
            {
                var field = _members.First(entry => entry.Field.Key == row.Key);
                var others = active.Where(other => other.Field.Field.Key != row.Key).ToList();
                var pool = recorded.Where(item => others.All(other => ExtensionGroupCondition.RowMatches(other.Field, other.Value, item.Id))).ToList();
                foreach (var option in row.Options)
                {
                    option.Count = option.Key == ExtensionGroupRow.NoneKey
                        ? pool.Count
                        : pool.Count(item => ExtensionGroupCondition.RowMatches(field, option.Key, item.Id));
                }
            }
        }

        _records.SetCounts(_matchedCount, _unspecifiedCount);
    }

    /// <summary>読んだ行はそのまま全部書く（無くなった欄の行も、保存し直しで落とさない）。ほかの欄は既定のまま（API の道と指紋を揃える）。</summary>
    protected override SearchModuleState Write(SearchModuleState state)
        => state with
        {
            Choice = _reference.Length == 0 ? null : _reference,
            Fields = _rows.Select(row => row.Reference).ToList(),
            Items = _rows.Select(row => row.Value).ToList(),
            ShowMatched = _showMatched,
            ShowUnspecified = _showUnspecified,
        };

    /// <summary>全部を入れ直す（履歴は同じ種類の n 番目へ当てるので、別のまとまりの状態が載ることがある）。</summary>
    protected override void Read(SearchModuleState state)
    {
        _reference = state.Choice?.Trim() ?? string.Empty;
        var rows = new List<(string, string)>();
        for (var i = 0; i < state.Fields.Count && i < state.Items.Count; i++)
        {
            var reference = state.Fields[i]?.Trim() ?? string.Empty;
            if (reference.Length > 0 && !string.IsNullOrEmpty(state.Items[i]) && rows.All(row => row.Item1 != reference))
            {
                rows.Add((reference, state.Items[i]));
            }
        }

        _rows = rows;

        // 両方切った状態は作らない（Core の読み方と同じく、記録のある商品を出す側に戻す）
        _showUnspecified = state.ShowUnspecified;
        _showMatched = state.ShowMatched || !_showUnspecified;
        _rowShape = string.Empty;
        OnPropertyChanged(nameof(Reference));
        OnPropertyChanged(nameof(ShowMatched));
        OnPropertyChanged(nameof(ShowUnspecified));
        OnPropertyChanged(nameof(SelectedRecord));
        RefreshSource();
    }

    /// <summary>値を選んだ行のうち、今の宣言で照らせる物（無くなった行は絞らない）。</summary>
    private List<(ExtensionSearchField Field, string Value)> ActiveRows
        => _rows.Select(row => (Field: FieldOf(row.Reference), row.Value))
            .Where(row => row.Field is not null)
            .Select(row => (row.Field!, row.Value))
            .ToList();

    private ExtensionSearchField? FieldOf(string reference)
        => ExtensionCondition.ParseReference(reference) is var (ns, key) && ns == Namespace
            ? _members.FirstOrDefault(entry => entry.Field.Key == key)
            : null;

    private void RebuildRows()
    {
        if (_status != ExtensionFieldStatus.Ready)
        {
            SetRows([], string.Empty);
            return;
        }

        // 行の形（欄の並び・型・選択肢・無くなった行・宣言に無い値）が変わった時だけ作り直す
        var missing = _rows.Where(row => FieldOf(row.Reference) is null).Select(row => row.Reference).ToList();
        var stray = _rows.Select(row => (Field: FieldOf(row.Reference), row.Value))
            .Where(row => row.Field is { Field.Type: ExtensionFieldTypes.Choice } && !(row.Field.Field.Options ?? []).Any(option => option.Value == row.Value))
            .Select(row => $"{row.Field!.Field.Key}={row.Value}");
        var shape = string.Join("\u001e", _members.Select(entry => $"{entry.Field.Key}:{entry.Field.Type}:{RowLabel(entry.Field)}:"
                + string.Join("\u001c", (entry.Field.Options ?? []).Select(option => $"{option.Value}={OptionText(option)}")))
            .Concat(missing.Select(reference => "!" + reference)).Concat(stray.Select(text => "?" + text)));
        if (shape != _rowShape)
        {
            var rows = _members.Select(entry => new ExtensionGroupRow(entry.Field.Key, RowLabel(entry.Field), OptionsOf(entry.Field), isMissing: false, OnRowChanged))
                .Concat(missing.Select(reference => new ExtensionGroupRow(
                    ExtensionCondition.ParseReference(reference)?.Key ?? reference,
                    ExtensionCondition.ParseReference(reference)?.Key ?? reference,
                    [new ChoiceOption(ExtensionGroupRow.NoneKey, "指定なし")],
                    isMissing: true,
                    OnRowChanged)))
                .ToList();
            SetRows(rows, shape);
        }

        SelectRowsQuietly();
    }

    private void SetRows(IReadOnlyList<ExtensionGroupRow> rows, string shape)
    {
        if (shape == _rowShape && rows.Count == _rowViews.Count)
        {
            return;
        }

        _rowShape = shape;
        _rowViews = rows;
        OnPropertyChanged(nameof(Rows));
    }

    /// <summary>行の選択を正本（<see cref="_rows"/>）に合わせる。知らせだけ出し、絞り直しは呼ばない。</summary>
    private void SelectRowsQuietly()
    {
        _loading = true;
        try
        {
            foreach (var row in _rowViews.Where(row => !row.IsMissing))
            {
                var reference = ExtensionCondition.Reference(Namespace ?? string.Empty, row.Key);
                row.SelectQuietly(_rows.FirstOrDefault(pair => pair.Reference == reference).Value ?? ExtensionGroupRow.NoneKey);
            }
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>行で選び直した：正本の対を書き換える（指定なしは行を書かない）。並びは宣言の順（指紋は並べ替えるので、並びは見やすさだけ）。</summary>
    private void OnRowChanged(ExtensionGroupRow row)
    {
        if (_loading || row.IsMissing || Namespace is not { } ns)
        {
            return;
        }

        var reference = ExtensionCondition.Reference(ns, row.Key);
        var rows = _rows.Where(pair => pair.Reference != reference).ToList();
        if (row.Selected.Key != ExtensionGroupRow.NoneKey)
        {
            rows.Add((reference, row.Selected.Key));
        }

        var order = _members.Select(entry => ExtensionCondition.Reference(ns, entry.Field.Key)).ToList();
        _rows = rows.OrderBy(pair => order.IndexOf(pair.Reference) is var index and >= 0 ? index : int.MaxValue).ToList();
        OnPropertyChanged(nameof(SummaryText));
        NotifyChanged();
    }

    private void SetShown(ref bool target, bool value, bool other, string name)
    {
        // 最後の1つは外せない（両方外すと何も出ない。単独の欄の部品と同じ）。チェックの見た目を戻すために知らせ直す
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
        OnPropertyChanged(nameof(SelectedRecord));
        OnPropertyChanged(nameof(SummaryText));
        NotifyChanged();
    }

    /// <summary>行の選択肢。選択肢の欄は宣言の選択肢、真偽の欄ははい・いいえ。宣言から消えた値を選んでいれば、その値も残す（書き戻すため）。</summary>
    private IReadOnlyList<ChoiceOption> OptionsOf(ExtensionField field)
    {
        var options = new List<ChoiceOption> { new(ExtensionGroupRow.NoneKey, "指定なし") };
        if (field.Type == ExtensionFieldTypes.Bool)
        {
            options.Add(new ChoiceOption(ExtensionCondition.YesKey, "はい"));
            options.Add(new ChoiceOption(ExtensionCondition.NoKey, "いいえ"));
            return options;
        }

        options.AddRange((field.Options ?? []).Select(option => new ChoiceOption(option.Value, OptionText(option))));
        var reference = ExtensionCondition.Reference(Namespace ?? string.Empty, field.Key);
        if (_rows.FirstOrDefault(row => row.Reference == reference).Value is { } held && options.All(option => option.Key != held))
        {
            options.Add(new ChoiceOption(held, held));
        }

        return options;
    }

    private static string OptionLabel(ExtensionField field, string value) => field.Type == ExtensionFieldTypes.Bool
        ? value == ExtensionCondition.YesKey ? "はい" : value == ExtensionCondition.NoKey ? "いいえ" : value
        : (field.Options ?? []).FirstOrDefault(option => option.Value == value) is { } option ? OptionText(option) : value;

    private static string RowLabel(ExtensionField field) => field.Label.Trim().Length > 0 ? field.Label.Trim() : field.Key;

    private static string OptionText(ExtensionChoice option) => option.Label.Trim().Length > 0 ? option.Label.Trim() : option.Value;
}

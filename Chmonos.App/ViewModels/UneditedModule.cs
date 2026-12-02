using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 編集状況（ユーザ判断 2026-10-01。前の名前は「未編集」で、ユーザータグが0件かだけを見ていた）。
/// 三項「未入力のみ／入力済みのみ／両方」に、どの項目を見るか（<see cref="EditField"/>）のトグルと、2つ以上のときの「すべて」を足した形。
/// 対応アバターの確認も項目の1つ（ユーザ判断 2026-10-06。前は別の条件）：未入力のみ＝確認待ちあり、入力済みのみ＝確認待ちなし。
///
/// 既定は「ユーザータグのどれかが未入力」＝前の「未編集」と同じ意味（札・ナビの「未編集」もユーザータグが0件のまま）。
/// 取り込みの③（対応アバターの検出）を待っている商品は「未入力のみ」から外す（カードに「取り込み中」と出る商品で、編集画面の順番にも出ない・D22）。
/// 三項なので「除く」は持たない（「入力済みのみ」が反対を選ぶ）。
///
/// ほかのソフトの人が直せる欄（<c>editable</c>）も項目に並べる（docs/spec/local-api-extensions-search.md「条件「編集状況」に、人が直せる欄を足す」）。
/// **ほかのソフトの欄の正本は読んだままの名前**（<see cref="_extensions"/>）：宣言から消えた・読み込み中の欄も書き戻し、項目は薄く「この欄はありません」と出す
/// （項目から書くと、読み込み前の保存し直しで条件から欄が消える。group の部品と同じ考え）。
/// </summary>
public sealed class UneditedModule : SearchModule
{
    private const string MissingKey = EditStatusCondition.MissingKey;
    private const string FilledKey = EditStatusCondition.FilledKey;
    private const string NeutralKey = EditStatusCondition.NeutralKey;

    private readonly Func<ItemRecord, bool> _isAwaiting;
    private readonly Func<ExtensionSearchView> _view;
    private readonly IReadOnlyList<EditFieldToggle> _builtIns;
    private ChoiceOption _selected;
    private bool _matchAll;
    private List<EditField> _fields = [.. EditFieldsMissing.Default];

    // ほかのソフトの欄の項目（ext:名前空間/欄）。入れた順
    private List<string> _extensions = [];
    private IReadOnlyList<EditFieldToggle> _toggles = [];
    private string? _toggleShape;

    /// <summary>番号が替わったら、項目のトグルの ID も振り直す。</summary>
    protected override void OnOrdinalChanged()
    {
        foreach (var toggle in Fields)
        {
            toggle.RaiseAutomationId();
        }
    }

    /// <param name="isAwaiting">取り込みの③を待っているか。</param>
    /// <param name="view">ほかのソフトの情報のうちメモリに持つ物（項目に並べる editable の欄）。省くと組み込みの項目だけ。</param>
    public UneditedModule(Func<ItemRecord, bool> isAwaiting, Func<ExtensionSearchView>? view = null)
        : base(SearchModuleKind.Unedited)
    {
        _isAwaiting = isAwaiting;
        _view = view ?? (() => ExtensionSearchView.Empty);
        Options =
        [
            new ChoiceOption(MissingKey, "未入力のみ"),
            new ChoiceOption(FilledKey, "入力済みのみ"),
            new ChoiceOption(NeutralKey, "両方"),
        ];
        _selected = Options[0];
        _builtIns = EditFieldsMissing.All.Select(field => new EditFieldToggle(this, field)).ToList();
        RefreshSource();
    }

    /// <summary>
    /// 項目を並べ直す（作った時・ほかのソフトの宣言や読み込みが変わった時）。組み込みの項目の後ろに、editable の欄をソフトの名前の順・宣言の順で並べ、
    /// 入れているのに並ばない欄（宣言から消えた・読み込み中）を最後に足す。ソフトが入れる欄（editable の無い欄）は人の入れ忘れではないので並べない
    /// </summary>
    public void RefreshSource()
    {
        var view = _view();
        var shown = new List<EditFieldToggle>(_builtIns);
        var listed = new HashSet<string>(StringComparer.Ordinal);
        var software = view.Namespaces
            .Select(pair => (Namespace: pair.Key, Label: view.Labels.GetValueOrDefault(pair.Key) ?? pair.Key, Fields: pair.Value.Values))
            .OrderBy(entry => entry.Label, StringComparer.CurrentCulture);
        foreach (var (ns, label, fields) in software)
        {
            foreach (var field in fields.Where(field => field.Filled is not null).OrderBy(field => field.Order))
            {
                var name = EditFieldsMissing.ExtensionKeyOf(ns, field.Field.Key);
                listed.Add(name);
                shown.Add(new EditFieldToggle(this, name, $"{label}：{FieldLabel(field.Field)}", isMissing: false));
            }
        }

        // 宣言を読み終える前（起動の裏の読み込み）は、無い欄と読んでいない欄の区別が付かないので「ありません」と言わない
        var known = view.IsReady || view.HasFailed;
        foreach (var name in _extensions.Where(name => !listed.Contains(name)))
        {
            var reference = EditFieldsMissing.ParseExtensionKey(name);
            var label = reference is { } parsed ? $"{view.Labels.GetValueOrDefault(parsed.Namespace) ?? parsed.Namespace}：{parsed.Key}" : name;
            shown.Add(new EditFieldToggle(this, name, label, isMissing: known));
        }

        // 値を1つ書くたびにも呼ばれる。並びが同じなら作り直さない（作り直すと項目の数が一度消え、押したチェックのフォーカスも外れる）
        var shape = string.Join('\n', shown.Skip(_builtIns.Count).Select(toggle => $"{toggle.ExtensionKey}\t{toggle.Label}\t{toggle.IsMissing}"));
        Unprepare();
        if (shape == _toggleShape)
        {
            return;
        }

        _toggleShape = shape;
        _toggles = shown;
        OnPropertyChanged(nameof(Fields));
        OnPropertyChanged(nameof(CollapsedSummary));
    }

    private static string FieldLabel(ExtensionField field) => field.Label.Trim().Length > 0 ? field.Label.Trim() : field.Key;

    public IReadOnlyList<ChoiceOption> Options { get; }

    public ChoiceOption Selected
    {
        get => _selected;
        set
        {
            if (value is not null && SetField(ref _selected, value))
            {
                OnPropertyChanged(nameof(MatchAllLabel));
                OnPropertyChanged(nameof(MatchAnyLabel));
                OnPropertyChanged(nameof(CanChooseMatchMode));
                OnPropertyChanged(nameof(MatchModeDimmed));
                OnPropertyChanged(nameof(MatchModeTip));
                OnPropertyChanged(nameof(CanEditFields));
                OnPropertyChanged(nameof(MatchModeDimmed));
                NotifyChanged();
            }
        }
    }

    public string SelectedKey => _selected.Key;

    /// <summary>
    /// 項目のチェックとつなぎ方を押せるか。「両方」は何も絞らないので、項目を変えても結果が変わらない（メモ2-④ 2026-10-02）。
    /// 押せなくするだけで値は残す（未入力のみ・入力済みのみに戻すと、そのまま効く）。
    /// </summary>
    public bool CanEditFields => _selected.Key != NeutralKey;

    /// <summary>見る項目のトグル（画面の並び。ほかのソフトの欄は <see cref="RefreshSource"/> で並べ直す）。</summary>
    public IReadOnlyList<EditFieldToggle> Fields => _toggles;

    /// <summary>入れている組み込みの項目（画面の並び）。</summary>
    public IReadOnlyList<EditField> SelectedFields => _fields;

    /// <summary>入れているほかのソフトの欄（<c>ext:名前空間/欄</c>・入れた順）。</summary>
    public IReadOnlyList<string> SelectedExtensions => _extensions;

    // 入れている項目の数（宣言から消えた欄も数える：書き戻す正本の数で、最後の1つを外させない）
    private int SelectedCount => _fields.Count + _extensions.Count;

    /// <summary>
    /// 「すべて」で結ぶか。既定はどれか（片付けの一覧として、まだ埋めていない所がある商品を出す・D20）。
    /// 「入力済みのみ」は「未入力のみ」の反対なので、同じ値が「どれかが入力済み」を表す。
    /// </summary>
    public bool MatchAll
    {
        get => _matchAll;
        set
        {
            if (!CanEditFields)
            {
                // 押せない間に来た値は受けず、画面の印を今の値に戻す
                OnPropertyChanged(nameof(MatchAll));
                OnPropertyChanged(nameof(MatchAny));
                return;
            }

            if (SetField(ref _matchAll, value))
            {
                OnPropertyChanged(nameof(MatchAny));
                NotifyChanged();
            }
        }
    }

    /// <summary>
    /// つなぎ方の2つの選択肢のうち「すべて」で結ばない方（<see cref="MatchAll"/> が偽）。ラジオボタンの片方が結ぶ。
    /// 前は1つのチェックで、未入力のみでは絞る向き・入力済みのみでは広げる向きと、同じ印の意味が入れ替わって分かりにくかった
    /// （ユーザ判断 2026-10-01：案A）。今は両方の選択肢を、選んだときに何が出るかの文で並べる
    /// </summary>
    public bool MatchAny
    {
        get => !_matchAll;
        set
        {
            // 片方を選ぶと、もう片方のラジオボタンが偽を書きに来る。偽は「もう片方が選ばれた」だけなので受けない
            if (value)
            {
                MatchAll = false;
            }
        }
    }

    /// <summary>
    /// 2つ以上入れているときだけ押せる（1つなら結果が変わらない）。1つの間も隠さずに薄くする（ユーザ判断 2026-10-06：出たり消えたりすると下の欄が縦に揺れる）。
    /// 「両方」の間も出したまま押せなくする（<see cref="CanEditFields"/>）。
    /// </summary>
    public bool CanChooseMatchMode => SelectedCount > 1;

    /// <summary>つなぎ方だけを薄くするか。「両方」で外の欄ごと薄いときは重ねて薄くしない。</summary>
    public bool MatchModeDimmed => CanEditFields && !CanChooseMatchMode;

    /// <summary>押せないときだけ理由を言う（押せるときは選択肢の文で足りる）。</summary>
    public string? MatchModeTip => CanChooseMatchMode ? null : MatchModeText.NeedsTwoOn("見る項目");

    /// <summary>「すべて」で結ばない方の文。未入力のみ＝どれかが未入力、入力済みのみ＝その反対なので、すべて入力済み。</summary>
    public string MatchAnyLabel => _selected.Key == FilledKey ? "すべて入力済み" : "どれかが未入力";

    /// <summary>「すべて」で結ぶ方の文。未入力のみ＝すべてが未入力、入力済みのみ＝その反対なので、どれかが入力済み。</summary>
    public string MatchAllLabel => _selected.Key == FilledKey ? "どれかが入力済み" : "すべてが未入力";

    protected override bool HasCondition => _selected.Key != NeutralKey;

    protected override ItemCondition BuildCondition()
        => new EditStatusCondition(_selected.Key, _fields.ToList(), _matchAll, (item, _) => _isAwaiting(item), _extensions.ToList());

    protected override string SummaryBody
    {
        get
        {
            var names = string.Join("・", _toggles.Where(toggle => toggle.IsOn).Select(toggle => toggle.Label));
            var many = SelectedCount > 1;
            return _selected.Key switch
            {
                MissingKey when !many => $"{names}が未入力",
                MissingKey => _matchAll ? $"{names}がすべて未入力" : $"{names}のどれかが未入力",
                FilledKey when !many => $"{names}が入力済み",
                FilledKey => _matchAll ? $"{names}のどれかが入力済み" : $"{names}がすべて入力済み",
                _ => _selected.Label,
            };
        }
    }

    /// <summary>足したときの姿に戻す（両方・ユーザータグだけ・どれか）。</summary>
    public override void Clear()
    {
        _selected = Options.First(option => option.Key == NeutralKey);
        _matchAll = false;
        SetFields(EditFieldsMissing.Default, []);
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(MatchAll));
        OnPropertyChanged(nameof(MatchAllLabel));
        OnPropertyChanged(nameof(MatchAnyLabel));
        OnPropertyChanged(nameof(CanEditFields));
        OnPropertyChanged(nameof(MatchModeDimmed));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(CollapsedSummary));
    }

    /// <summary>選ぶ（他の画面から条件を渡すとき）。通知だけ出し、絞り直しは呼ぶ側。</summary>
    public void Select(string key)
    {
        _selected = Options.FirstOrDefault(option => option.Key == key) ?? _selected;
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(MatchAllLabel));
        OnPropertyChanged(nameof(MatchAnyLabel));
        OnPropertyChanged(nameof(CanChooseMatchMode));
        OnPropertyChanged(nameof(MatchModeDimmed));
        OnPropertyChanged(nameof(MatchModeTip));
        OnPropertyChanged(nameof(CanEditFields));
        OnPropertyChanged(nameof(MatchModeDimmed));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(CollapsedSummary));
    }

    /// <summary>
    /// 選択肢と項目の横の件数。項目の件数は、他の条件のもとでその項目が未入力の商品の数（取り込みの③待ちは数えない。「未入力のみ」と揃える）。
    /// </summary>
    public override void RefreshCounts(IReadOnlyList<ItemRecord> items, SearchModuleContext context)
    {
        var condition = (EditStatusCondition)ConditionFor(context);
        foreach (var option in Options)
        {
            option.Count = items.Count(item => condition.MatchesKey(item, context, option.Key));
        }

        foreach (var toggle in Fields)
        {
            if (toggle.Field is { } field)
            {
                toggle.Count = items.Count(item => !_isAwaiting(item) && EditFieldsMissing.IsMissing(item, field));
                continue;
            }

            // ほかのソフトの欄は、読み終えるまで数を出さない（数えると全部が未入力に見える）。無くなった欄も数えない
            var reference = EditFieldsMissing.ParseExtensionKey(toggle.ExtensionKey);
            var held = reference is { } parsed ? context.Extensions.Field(parsed.Namespace, parsed.Key) : null;
            toggle.Count = held is { IsLoaded: true, Filled: not null } && !toggle.IsMissing
                ? items.Count(item => !_isAwaiting(item) && !held.IsFilled(item.Id))
                : -1;
        }
    }

    protected override SearchModuleState Write(SearchModuleState state)
        => state with { Choice = _selected.Key, Fields = [.. _fields.Select(EditFieldsMissing.KeyOf), .. _extensions], MatchAll = _matchAll };

    protected override void Read(SearchModuleState state)
    {
        _selected = Options.FirstOrDefault(option => option.Key == state.Choice) ?? Options[0];
        _matchAll = state.MatchAll;
        var (fields, extensions) = EditFieldsMissing.ParseAll(state.Fields);
        SetFields(fields, extensions);
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(MatchAll));
        OnPropertyChanged(nameof(MatchAllLabel));
        OnPropertyChanged(nameof(MatchAnyLabel));
        OnPropertyChanged(nameof(CanEditFields));
        OnPropertyChanged(nameof(MatchModeDimmed));
    }

    /// <summary>
    /// 項目のトグルを入れ・切る。**最後の1つは外させない**（全部切ると何も選ばない条件になる。対応アバターの2つのチェックと同じ・D21）。
    /// 外せなかった印は、画面に戻すために通知だけ出す。
    /// </summary>
    internal void Toggle(EditFieldToggle toggle, bool on)
    {
        // 「両方」の間は押せない（CanEditFields）。画面は押せなくしているので、ここへ来るのは読み上げ・自動操作から
        if (on == IsSelected(toggle) || (!on && SelectedCount == 1) || !CanEditFields)
        {
            toggle.RaiseIsOn();
            return;
        }

        if (toggle.Field is { } field)
        {
            SetFields(on ? [.. _fields, field] : _fields.Where(entry => entry != field).ToList(), _extensions);
        }
        else
        {
            var name = toggle.ExtensionKey!;
            SetFields(_fields, on ? [.. _extensions, name] : _extensions.Where(entry => entry != name).ToList());
        }

        NotifyChanged();
    }

    internal bool IsSelected(EditFieldToggle toggle)
        => toggle.Field is { } field ? _fields.Contains(field) : _extensions.Contains(toggle.ExtensionKey!, StringComparer.Ordinal);

    private void SetFields(IEnumerable<EditField> fields, IEnumerable<string> extensions)
    {
        var wanted = fields.ToHashSet();
        _fields = EditFieldsMissing.All.Where(wanted.Contains).ToList();
        _extensions = extensions.Distinct(StringComparer.Ordinal).ToList();

        // 並ばない欄（宣言から消えた・読み込み中）は入れている間だけ項目に出すので、入れた物が変わったら並べ直す（並びが同じなら作り直さない）。
        // 無くなった欄の項目を外すと、その項目は消える（もう選び直せない欄なので残さない）
        RefreshSource();

        foreach (var toggle in Fields)
        {
            toggle.RaiseIsOn();
        }

        OnPropertyChanged(nameof(SelectedFields));
        OnPropertyChanged(nameof(CanChooseMatchMode));
        OnPropertyChanged(nameof(MatchModeDimmed));
        OnPropertyChanged(nameof(MatchModeTip));
    }
}

/// <summary>
/// 編集状況の条件の、項目1つのトグル。件数は他の条件のもとでその項目が未入力の商品の数。
/// 組み込みの項目（<see cref="Field"/>）か、ほかのソフトの人が直せる欄（<see cref="ExtensionKey"/>）のどちらか
/// </summary>
public sealed class EditFieldToggle : ViewModelBase
{
    private readonly UneditedModule _owner;
    private int _count = -1;

    public EditFieldToggle(UneditedModule owner, EditField field)
    {
        _owner = owner;
        Field = field;
        Label = LabelOf(field);
    }

    /// <param name="extensionKey"><c>ext:名前空間/欄</c>。</param>
    /// <param name="label">「ソフトの名前：欄の名前」（メニューの欄と同じ形）。</param>
    /// <param name="isMissing">宣言から消えた・editable でなくなった欄（数えず、薄くして「この欄はありません」と出す）。</param>
    public EditFieldToggle(UneditedModule owner, string extensionKey, string label, bool isMissing)
    {
        _owner = owner;
        ExtensionKey = extensionKey;
        Label = label;
        IsMissing = isMissing;
    }

    /// <summary>組み込みの項目（ほかのソフトの欄は null）。</summary>
    public EditField? Field { get; }

    /// <summary>ほかのソフトの欄（<c>ext:名前空間/欄</c>。組み込みの項目は null）。</summary>
    public string? ExtensionKey { get; }

    public bool IsMissing { get; }

    public string MissingText => "この欄はありません";

    public string Label { get; }

    /// <summary>編集画面の欄の名前に揃える。</summary>
    public static string LabelOf(EditField field) => field switch
    {
        EditField.UserTags => "ユーザータグ",
        EditField.Attributes => "属性",
        EditField.Purchases => "購入したバリエーション",

        // 編集画面の購入したバリエーションの行の中の欄「対応」。「対応」だけでは対応アバターと読めるので、どの欄の物かを頭に付ける
        EditField.VariationTargets => "バリエーションの対応",
        EditField.AcquiredAt => "入手日",

        // 前の条件の名前（「対応アバターの確認」）と、商品ページの「確認待ち」の作業の名前に揃える
        EditField.AvatarConfirmation => "対応アバターの確認",
        _ => "メモ",
    };

    public bool IsOn
    {
        get => _owner.IsSelected(this);
        set => _owner.Toggle(this, value);
    }

    public int Count
    {
        get => _count;
        set
        {
            if (SetField(ref _count, value))
            {
                OnPropertyChanged(nameof(Display));
            }
        }
    }

    public string Display => _count < 0 ? Label : $"{Label}（{_count}）";

    /// <summary>UI Automation の ID。編集状況は複数置けるので、条件の番号を入れる（2つ目から `Unedited-2`。メモ83）。</summary>
    public string AutomationId => Field is { } builtIn ? $"SearchModule.{_owner.IdKey}.Field.{builtIn}" : $"SearchModule.{_owner.IdKey}.Field.{ExtensionKey}";

    internal void RaiseIsOn() => OnPropertyChanged(nameof(IsOn));

    internal void RaiseAutomationId() => OnPropertyChanged(nameof(AutomationId));
}

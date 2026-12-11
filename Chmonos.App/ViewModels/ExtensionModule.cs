using System.Collections.ObjectModel;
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
/// 条件「プラグインの情報」の欄1つ（docs/spec/local-api-extensions-search.md「検索の条件」）。照らす中身は Core の <see cref="ExtensionCondition"/>（API と同じ）。
///
/// **部品は1つで、中に型ごとの節（数・日付・真偽・選択肢・文字の一覧・avatarList・文字と URL）を持つ**。保存した状態は欄の名前（<c>名前空間/欄</c>）しか持たず、
/// 読み込み前や欄が無くなった時は型が分からないため、型ごとに部品を分けると、開いた時にどの部品を作るか決められない。
/// 型が分からない間も、読んだ値（下限・上限・選んだ物・積んだ値）はそのまま書き戻す（API で保存した条件を開いて保存し直しても壊さない）。
///
/// **値の正本はこの部品が持つ**（下限・上限とその Enabled・積んだ値・AND）。中の部品（日付・候補から積む部品）は見せるためだけに置き、
/// 中へ入れるのは読んだ時・クリアした時・欄の姿が変わった時だけ、こちらへ写すのは人が触った時だけにする（型の分からない間に中の部品の既定で値が変わらない）。
///
/// 数の節は double（小数も持つ）で、見た目は範囲（<see cref="RangeModule"/>）と同じ形。目盛りは宣言の scale・foldBelow・ignoreOutliers で、今の検索のスライダの配り方（属性の直線・スキ数の対数・価格の畳みと外れ値）を使う。
/// 日付の節は日付の部品（<see cref="DateModule"/>。端の既定は入れない）を中に持ち、その見た目を使う。
/// 選択肢・文字の一覧・avatarList の節は候補から積む部品（<see cref="ListModule"/>）を型ごとに中に持つ（avatarList の札だけ絵を出すので分ける）。
/// 文字と URL は「含む」の欄を縦に並べ（［欄を追加］で足す。状態の Items に空でない字を全部）、2つ以上の時は AND／OR を選ぶ（2026-12-05）。
/// 「表示するもの」（記録のある商品のみ・記録の無い商品のみ・両方の三択。<see cref="ExtensionRecordChoice"/>）はどの型にも出す（中の部品の群は使わない）
/// </summary>
public sealed class ExtensionModule : SearchModule
{
    /// <summary>真偽の「両方」。保存の形は Core と同じ（<see cref="SearchModuleConditions.BothKey"/>）。</summary>
    private static readonly string BothKey = SearchModuleConditions.BothKey;

    /// <summary>スライダの目盛りの数（範囲と同じ 0〜100）。</summary>
    private const double SliderSpan = 100;

    /// <summary>分布の帯の棒の数（範囲の帯と同じ。目盛の10刻みと噛み合う）。</summary>
    private const int HistogramBuckets = 40;

    /// <summary>宣言の対数の目盛り（<see cref="ExtensionField.Scale"/>）。</summary>
    private const string ScaleLog = "log";

    /// <summary>foldBelow までを畳む左端の幅（%）。価格と同じく目盛の1刻み（10%）に合わせ、切れ目を目盛の上に置く。</summary>
    private const double FoldBand = 10;

    private readonly Func<ExtensionSearchView> _view;
    private string _reference = string.Empty;
    private string? _minText;
    private string? _maxText;
    private bool _minEnabled = true;
    private bool _maxEnabled = true;
    private bool _showMatched = true;
    private bool _showUnspecified;
    private readonly ExtensionRecordChoice _records = new();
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

    // 目盛りの配り方と外れ値（端と一緒に Bounds で決める）。「外れ値を無視」は価格と同じく既定で入
    private bool _logScale;
    private bool _integral;
    private double? _outlierFence;
    private bool _ignoreOutliers = true;
    private RelayCommand? _addContains;

    // 積んだ値と AND（選択肢・文字の一覧・avatarList の札、文字・URL の「含む」の字）。中の部品ではなくここが正本
    private List<string> _items = [];
    private bool _matchAll;

    // URL の欄の「含む」の欄の候補と、作った時の材料（索引の Urls は値が変わらなければ同じ物なので、同じなら作り直さない。
    // RefreshSource は値を書くたびに全部の部品へ来る）
    private ExtensionUrlSuggestions? _urlSuggestions;
    private IReadOnlyDictionary<string, ExtensionUrlUse>? _urlSource;

    // avatarList の件数を数える時の、札ごとの当たるアバター（照らす度に共通素体の仲間を引かない。対応の索引が替われば作り直す）
    private AvatarCompatibilityIndex? _targetsIndex;
    private readonly Dictionary<string, IReadOnlySet<string>> _targets = new(StringComparer.Ordinal);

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

        // 文字の一覧の節。候補は記録のある値から（RefreshSource）。比べ方は Core と同じ字のまま
        TextValues = new ListModule(
            SearchModuleKind.Extension,
            allowsAnd: true,
            "値を入力",
            "選べる値はありません",
            (item, context, key, _) => ValueOf(item) is string[] texts && texts.Any(text => ExtensionCondition.SameText(text, key)));

        // avatarList の節。候補と札は対応アバターと同じ（候補は検索の画面が入れる）。共通素体の札は仲間のどれかが一覧にあれば当たる
        Avatars = new ListModule(
            SearchModuleKind.Extension,
            allowsAnd: true,
            "名前、ID、素体で絞り込む",
            "アバターがまだ見つかっていません。アバターの管理から検出できます。",
            (item, context, key, _) => ValueOf(item) is string[] avatars && avatars.Any(TargetsOf(key, context).Contains));

        foreach (var list in new[] { Choices, TextValues, Avatars })
        {
            list.Changed += () => OnListChanged(list);
        }

        // 日付の節。端の既定は入れない（Min・Max は数の欄と共用の正本なので、開いただけで書き換えない）。
        // 照らすのは外の条件なので、中の照らし方は使わない
        Dates = new DateModule(SearchModuleKind.Extension, (item, predicate) => ValueOf(item) is DateOnly date && predicate(date))
        {
            FillsDefaults = false,
        };
        Dates.PropertyChanged += OnDatesChanged;

        // 足した時は空の欄1つ（RefreshSource は字が食い違う時だけ作り直すので、空同士では作らない）
        LoadContainsFields();
        RefreshSource();
    }

    /// <summary>状態に書く欄（<c>名前空間/欄</c>）。</summary>
    public string Reference => _reference;

    public ExtensionFieldStatus Status => _status;

    /// <summary>照らせない時の文（欄に出す）。照らせる時は null。</summary>
    public string? ProblemText => _status switch
    {
        ExtensionFieldStatus.Loading => "プラグインの情報を読み込んでいます",
        ExtensionFieldStatus.Failed => "プラグインの情報を読み込めませんでした。アプリを再起動すると読み込みます",
        ExtensionFieldStatus.Missing => "この条件の欄はありません",
        _ => null,
    };

    public bool HasProblem => _status != ExtensionFieldStatus.Ready;

    public bool IsNumber => _status == ExtensionFieldStatus.Ready && FieldType == ExtensionFieldTypes.Number;

    public bool IsBool => _status == ExtensionFieldStatus.Ready && FieldType == ExtensionFieldTypes.Bool;

    public bool IsChoice => _status == ExtensionFieldStatus.Ready && FieldType == ExtensionFieldTypes.Choice;

    public bool IsDate => _status == ExtensionFieldStatus.Ready && FieldType == ExtensionFieldTypes.Date;

    public bool IsTextList => _status == ExtensionFieldStatus.Ready && FieldType == ExtensionFieldTypes.TextList;

    public bool IsAvatarList => _status == ExtensionFieldStatus.Ready && FieldType == ExtensionFieldTypes.AvatarList;

    /// <summary>文字と URL（どちらも「含む」の欄）。</summary>
    public bool IsText => _status == ExtensionFieldStatus.Ready && FieldType is ExtensionFieldTypes.Text or ExtensionFieldTypes.Url;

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
        ExtensionFieldTypes.Number => "プラグインが記録した数で絞ります。",
        ExtensionFieldTypes.Bool => "プラグインが記録した「はい・いいえ」で絞ります。",
        ExtensionFieldTypes.Choice => "プラグインが記録した選択肢で絞ります。",
        ExtensionFieldTypes.Date => "プラグインが記録した日付で絞ります。",
        ExtensionFieldTypes.TextList => "プラグインが記録した値で絞ります。",
        ExtensionFieldTypes.AvatarList => "プラグインが記録したアバターで絞ります。",
        ExtensionFieldTypes.Text => "プラグインが記録した文字で絞ります。",
        ExtensionFieldTypes.Url => "プラグインが記録したURLで絞ります。",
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

    /// <summary>欄に字があるか（空欄の側は制限しない・価格と同じ。空のときは欄に薄く「なし」を出す）。</summary>
    public bool HasMin => !string.IsNullOrEmpty(_minText);

    public bool HasMax => !string.IsNullOrEmpty(_maxText);

    /// <summary>読み上げで、つまみの値として言う文（位置の 0〜100 ではなく数）。</summary>
    public string MinValueText => _minEnabled && ExtensionCondition.ParseDouble(_minText) is { } min ? Format(min) + Unit : "下限なし";

    public string MaxValueText => _maxEnabled && ExtensionCondition.ParseDouble(_maxText) is { } max ? Format(max) + Unit : "上限なし";

    /// <summary>
    /// 数の欄は**空欄＝制限なし**で、片側を切るチェックは無い（ユーザ判断 2026-12-11・Q3。価格・スキ数と同じ）。
    /// 前の版は片側をチェックで切れたので、切った側に字の残った状態がある。その字は本体（<see cref="ExtensionCondition"/>）も使っていないので、
    /// 数の欄と分かった時に消して効く側にそろえる（当たり方は変わらない。指紋も切った側・字の無い側を入れないので変わらない）。
    /// 型が分かるまでは触らない（日付の欄は「始まり」「終わり」のチェックを今も持ち、同じ Min・Max を使う）
    /// </summary>
    private void NormalizeNumberBounds()
    {
        if (!_minEnabled)
        {
            _minText = null;
            _minEnabled = true;
        }

        if (!_maxEnabled)
        {
            _maxText = null;
            _maxEnabled = true;
        }
    }

    /// <summary>スライダの端（宣言の min・max、無ければ記録のある値の最小・最大）。値が無ければ 0〜0。</summary>
    public string MinimumLabel => Format(Bounds.Low);

    public string MaximumLabel => Format(Bounds.High);

    public string Unit => _field?.Field.Unit ?? string.Empty;

    public string MinHint => "この数以上の商品を表示します。" + ScaleHint;

    public string MaxHint => "この数以下の商品を表示します。" + ScaleHint;

    /// <summary>スライダーの吹き出し（目盛りの配り方。直線なら出さない）。</summary>
    public string? SliderHint => ScaleHint.Length == 0 ? null : ScaleHint.Trim();

    /// <summary>目盛りの配り方の説明（畳んでいる事・対数である事を、触る前に分かるように。価格・スキ数と同じ言い方）。直線なら何も足さない。</summary>
    private string ScaleHint => !IsNumber || !LogScale ? string.Empty
        : Fold is { } fold ? $" 左の1目盛が {Format(Bounds.Low)}〜{Format(fold)}{Unit}、その先は対数です。"
        : " 目盛は対数です。";

    /// <summary>「外れ値を無視」を出すか（宣言の ignoreOutliers）。</summary>
    public bool SupportsOutliers => IsNumber && _field?.Field.IgnoreOutliers == true;

    /// <summary>外れ値が端を動かすか。宣言に max があれば右端はそれで決まるので、押せなくする（値は残す）。</summary>
    public bool OutliersApply => SupportsOutliers && _field?.Field.Max is null;

    /// <summary>
    /// 桁違いに大きい値を、目盛りの幅・分布の帯と、絞り込みの結果から外すか（価格と同じ境：95%の位置の5倍以上。
    /// スライダに出ない商品が結果に出る食い違いを無くす・ユーザ判断 2026-12-02）。照らすのは Core の <see cref="ExtensionCondition"/>（API・保存した検索と同じ判定）
    /// </summary>
    public bool IgnoreOutliers
    {
        get => _ignoreOutliers;
        set
        {
            if (!SetField(ref _ignoreOutliers, value))
            {
                return;
            }

            _bounds = null;
            _histogram = null;
            foreach (var name in new[] { nameof(MinimumLabel), nameof(MaximumLabel), nameof(LowPosition), nameof(HighPosition), nameof(Histogram), nameof(HasHistogram), nameof(MinHint), nameof(MaxHint) })
            {
                OnPropertyChanged(name);
            }

            // 外れ値の商品が結果に出入りするので、判定を作り直して絞り直す
            Unprepare();
            NotifyChanged();
        }
    }

    /// <summary>外れ値の説明（価格と同じ形。境が出せない時は括弧を付けない）。</summary>
    public string OutlierLabel => OutlierFence is { } fence ? $"外れ値（{fence.ToString("#,0.###", CultureInfo.CurrentCulture)}{Unit}以上）を無視" : "外れ値を無視";

    // 配り方と外れ値の境は端と一緒に決まるので、読む前に端を決めておく
    private bool LogScale => Bounds.Low <= Bounds.High && _logScale;

    private double? OutlierFence => Bounds.Low <= Bounds.High ? _outlierFence : null;

    /// <summary>
    /// 下のつまみの位置（0〜100。宣言の目盛りで配る：<see cref="PositionOf"/>）。空の下限は左端。
    /// **左端へ寄せたら空欄（下限なし）にする**（価格と同じ・Q3）。上のつまみも右端へ寄せたら空欄
    /// </summary>
    public double LowPosition
    {
        get => ExtensionCondition.ParseDouble(_minText) is { } min ? PositionOf(min) : 0;
        set => MinText = value <= 0 ? null : Format(ValueAt(value));
    }

    public double HighPosition
    {
        get => ExtensionCondition.ParseDouble(_maxText) is { } max ? PositionOf(max) : SliderSpan;
        set => MaxText = value >= SliderSpan ? null : Format(ValueAt(value));
    }

    /// <summary>
    /// 分布の帯（範囲の条件の帯と同じ描き方）。記録のある商品がどこに集まっているかが見えると、範囲を決められる。
    /// つまみと同じ配り方（直線・対数・畳み）で数えるので、帯の位置とつまみの位置が合う。端の外の値（宣言の min・max の外・無視している外れ値）は数えない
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

    // ---- 日付の節 ----

    /// <summary>日付の部品（見た目は公開日などの日付の条件と同じ。端の既定は入れない）。</summary>
    public DateModule Dates { get; }

    // ---- 文字の一覧・avatarList の節 ----

    public ListModule TextValues { get; }

    /// <summary>avatarList の札（鍵は対応アバターと同じ <c>avatar:</c>・<c>base:</c>）。候補は検索の画面が入れる。</summary>
    public ListModule Avatars { get; }

    // ---- 文字・URL の節 ----

    /// <summary>
    /// 「含む」の欄の並び（ユーザ判断 2026-12-05：チップにせず欄を足す）。正本は Items（空でない字を全部）で、ここは見せるだけ。
    /// 作り直すのは読んだ時・クリアした時・型が変わって字が食い違った時だけ（<see cref="RefreshSource"/> は値を書くたびに来るので、
    /// そこで毎回作り直すと、足したばかりの空の欄が消え、打っている欄のフォーカスも外れる）
    /// </summary>
    public ObservableCollection<ExtensionContainsField> ContainsFields { get; } = [];

    /// <summary>空の欄を1つ下に足す。空の欄は Items に入らないので、結果は変わらない。</summary>
    public RelayCommand AddContainsCommand => _addContains ??= new(() =>
    {
        ContainsFields.Add(NewContainsField(string.Empty));
        PlaceContainsFields();
    });

    /// <summary>AND／OR は欄が2つ以上の時だけ出す（1つでは結果が変わらない。縦にずれるのはユーザが許した・2026-12-05）。</summary>
    public bool ShowsContainsMatch => ContainsFields.Count > 1;

    /// <summary>「含む」の字を全部含む商品だけか（状態の MatchAll。候補から積む部品の AND と同じ正本）。</summary>
    public bool ContainsMatchAll
    {
        get => _matchAll;
        set
        {
            if (_matchAll == value)
            {
                return;
            }

            _matchAll = value;
            OnPropertyChanged(nameof(ContainsMatchAll));
            OnPropertyChanged(nameof(SummaryText));
            NotifyChanged();
        }
    }

    public string ContainsHint => "この文字を含む値の商品を表示します。";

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
    /// 欄の今の姿を読み直す（起動の読み込みを読み終えた・宣言が変わった）。見出し・節の出し分け・候補を知らせ直す。
    /// 欄の状態は索引の姿から直に読む（作った条件は値を変えるたびに捨てるので、そちらから読むと古い事がある）
    /// </summary>
    public void RefreshSource()
    {
        var view = _view();
        var parsed = ExtensionCondition.ParseReference(_reference);
        var field = parsed is { } reference ? view.Field(reference.Namespace, reference.Key) : null;
        _softwareLabel = parsed is { } named && view.Labels.TryGetValue(named.Namespace, out var label) ? label : null;
        var searchable = field is { Values: not null, Field.Search: true } && ExtensionCondition.IsSearchable(field.Field.Type);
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
        if (FieldType == ExtensionFieldTypes.Number)
        {
            NormalizeNumberBounds();
        }
        if (_field is not null)
        {
            _lastLabel = _softwareLabel is null ? null : Label;
            _lastDescription = Description;
        }

        _loading = true;
        try
        {
            Choices.SetSuggestions((_field?.Field.Options ?? []).Select(option => (OptionText(option), option.Value)));

            // 文字の一覧の候補は記録のある値（宣言に選択肢が無い）。比べ方は字のままなので、字のまま重ねない
            TextValues.SetSuggestions(FieldType == ExtensionFieldTypes.TextList && _field?.Values is { } values
                ? values.Values.OfType<string[]>().SelectMany(texts => texts)
                    .Where(text => text.Trim().Length > 0)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.CurrentCulture)
                    .Select(text => (text, text))
                : []);

            // 欄の型が変わった時に、前の型で触った部品の札が残らないよう、正本から入れ直す
            foreach (var list in new[] { Choices, TextValues, Avatars })
            {
                if (!list.Chips.Select(chip => chip.Key).SequenceEqual(_items, StringComparer.Ordinal) || list.MatchAll != _matchAll)
                {
                    LoadList(list);
                }
            }

            // URL の欄の「含む」の欄の候補（編集画面の URL の欄と同じ並び。開いている商品は無いので、どの商品の値も数える）。
            // 欄ごとに同じ候補を渡し、欄は作り直さない
            RefreshUrlSuggestions();

            // 「含む」の欄も、前の型で積んだ札などと字が食い違う時だけ入れ直す（空の欄は比べない。足したばかりの空の欄を残す）
            if (!NonBlank(ContainsFields.Select(field => field.Text)).SequenceEqual(NonBlank(_items), StringComparer.Ordinal))
            {
                LoadContainsFields();
            }

            if (Dates.SinceText != (_minText ?? string.Empty) || Dates.TillText != (_maxText ?? string.Empty)
                || Dates.SinceEnabled != _minEnabled || Dates.TillEnabled != _maxEnabled)
            {
                LoadDates();
            }
        }
        finally
        {
            _loading = false;
        }

        // 読み上げの名前は欄の名前から作るので、欄が分かった時にも入れ直す
        PlaceContainsFields();
        Unprepare();
        foreach (var name in new[]
        {
            nameof(Status), nameof(ProblemText), nameof(HasProblem), nameof(IsNumber), nameof(IsBool), nameof(IsChoice),
            nameof(IsDate), nameof(IsTextList), nameof(IsAvatarList), nameof(IsText),
            nameof(ShowsRecordToggles), nameof(Label), nameof(Description), nameof(HasDescription), nameof(Hint), nameof(SpokenLabel), nameof(Unit),
            nameof(MinimumLabel), nameof(MaximumLabel), nameof(LowPosition), nameof(HighPosition), nameof(Histogram), nameof(HasHistogram),
            nameof(SupportsOutliers), nameof(OutliersApply), nameof(OutlierLabel), nameof(MinHint), nameof(MaxHint), nameof(SliderHint),
            nameof(MinText), nameof(MaxText), nameof(HasMin), nameof(HasMax), nameof(MinValueText), nameof(MaxValueText),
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
        _items = [];
        _matchAll = false;
        _ignoreOutliers = true;
        _bounds = null;
        _histogram = null;
        LoadParts();

        foreach (var name in new[]
        {
            nameof(MinText), nameof(MaxText), nameof(HasMin), nameof(HasMax), nameof(MinValueText), nameof(MaxValueText),
            nameof(LowPosition), nameof(HighPosition), nameof(SelectedBool), nameof(ShowMatched), nameof(ShowUnspecified), nameof(SelectedRecord),
            nameof(ContainsMatchAll), nameof(SummaryText), nameof(IgnoreOutliers), nameof(MinimumLabel), nameof(MaximumLabel),
            nameof(Histogram), nameof(HasHistogram), nameof(OutlierLabel),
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
            if (ActiveList is { } list)
            {
                list.RefreshCounts(items, context);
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

        _records.SetCounts(_matchedCount, _unspecifiedCount);
    }

    protected override void OnOrdinalChanged()
    {
        Choices.Ordinal = Ordinal;
        TextValues.Ordinal = Ordinal;
        Avatars.Ordinal = Ordinal;
        Dates.Ordinal = Ordinal;
        PlaceContainsFields();
    }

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
            Items = _items.ToList(),
            MatchAll = _matchAll,
            IgnoreOutliers = _ignoreOutliers,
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
        _items = state.Items.ToList();
        _matchAll = state.MatchAll;
        _ignoreOutliers = state.IgnoreOutliers;
        LoadParts();

        foreach (var name in new[]
        {
            nameof(Reference), nameof(MinText), nameof(MaxText), nameof(HasMin), nameof(HasMax), nameof(MinValueText), nameof(MaxValueText),
            nameof(SelectedBool), nameof(ShowMatched), nameof(ShowUnspecified), nameof(SelectedRecord), nameof(ContainsMatchAll),
            nameof(IgnoreOutliers),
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
        ExtensionFieldTypes.Choice or ExtensionFieldTypes.TextList or ExtensionFieldTypes.AvatarList => _items.Count > 0,

        // 日付と含むは Core（ExtensionCondition.Prepare）と同じ読み方：読めない境・畳むと空の字は絞らない
        ExtensionFieldTypes.Date => Dates.Since is not null || Dates.Till is not null,
        ExtensionFieldTypes.Text or ExtensionFieldTypes.Url => Needles.Count > 0,
        _ => false,
    };

    private string ValueText => FieldType switch
    {
        ExtensionFieldTypes.Number => RangeText,
        ExtensionFieldTypes.Bool => _selected.Key == BothKey ? string.Empty : _selected.Label,
        ExtensionFieldTypes.Date => string.Join(" ", new[]
        {
            Dates.Since is { } since ? $"{since:yyyy-MM-dd}から" : null,
            Dates.Till is { } till ? $"{till:yyyy-MM-dd}まで" : null,
        }.OfType<string>()),
        ExtensionFieldTypes.Text or ExtensionFieldTypes.Url => ContainsSummary,
        _ when ActiveList is { } list => JoinValues(list.Chips.Select(chip => chip.Text), _matchAll),
        _ => string.Empty,
    };

    /// <summary>
    /// 照らす「含む」の字（打った字の前後の空白を除く）。Core（<see cref="ExtensionCondition.Prepare"/>）と同じく、畳むと空の字は除く
    /// （全角の空白だけの字などで、画面の「絞っている」と Core の結果を食い違わせない）
    /// </summary>
    private List<string> Needles => _items.Select(text => text.Trim()).Where(text => SearchQuery.Normalize(text).Length > 0).ToList();

    /// <summary>「「a」・「b」を含む」。AND で2つ以上なら「「a」・「b」のすべてを含む」（候補から積む部品の「a・b のすべて」と同じ言い方）。</summary>
    private string ContainsSummary
    {
        get
        {
            var needles = Needles;
            var joined = string.Join("・", needles.Select(text => $"「{text}」"));
            return needles.Count == 0 ? string.Empty
                : _matchAll && needles.Count > 1 ? $"{joined}のすべてを含む"
                : $"{joined}を含む";
        }
    }

    /// <summary>今の型で見せている候補から積む部品（選択肢・文字の一覧・avatarList）。ほかの型は null。</summary>
    private ListModule? ActiveList => FieldType switch
    {
        ExtensionFieldTypes.Choice => Choices,
        ExtensionFieldTypes.TextList => TextValues,
        ExtensionFieldTypes.AvatarList => Avatars,
        _ => null,
    };

    /// <summary>正本の値を中の部品へ入れる（読んだ時・クリアした時）。中の部品の知らせはこちらへ写さない。</summary>
    private void LoadParts()
    {
        _loading = true;
        try
        {
            foreach (var list in new[] { Choices, TextValues, Avatars })
            {
                LoadList(list);
            }

            LoadDates();
            LoadContainsFields();
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>正本の字から「含む」の欄を作り直す（空でない字ごとに1つ。字が無ければ空の欄1つ）。</summary>
    private void LoadContainsFields()
    {
        ContainsFields.Clear();
        foreach (var text in NonBlank(_items).DefaultIfEmpty(string.Empty))
        {
            ContainsFields.Add(NewContainsField(text));
        }

        PlaceContainsFields();
    }

    private ExtensionContainsField NewContainsField(string text) => new(text, _ => OnContainsEdited(), RemoveContainsField, _urlSuggestions);

    /// <summary>URL の欄なら索引の値から候補を作り（材料が前と同じなら作らない）、今ある「含む」の欄へ渡す。文字の欄は候補なし。</summary>
    private void RefreshUrlSuggestions()
    {
        if (FieldType != ExtensionFieldTypes.Url)
        {
            _urlSuggestions = null;
            _urlSource = null;
        }
        else if (_urlSuggestions is null || !ReferenceEquals(_urlSource, _field?.Urls))
        {
            _urlSource = _field?.Urls;
            _urlSuggestions = ExtensionUrlSuggestions.Build(_urlSource);
        }

        foreach (var field in ContainsFields)
        {
            field.SetUrlSuggestions(_urlSuggestions);
        }
    }

    /// <summary>欄の数で×の意味が変わり、ID と読み上げは並びの番号で決まるので、並びが変わるたびに入れ直す。</summary>
    private void PlaceContainsFields()
    {
        for (var index = 0; index < ContainsFields.Count; index++)
        {
            // 1つ目の ID は前の1欄の時と同じにする（撮影の台や手順書が前の ID を指していても外れない）
            ContainsFields[index].SetPlace(
                ContainsFields.Count > 1,
                index == 0 ? $"SearchModule.{IdKey}.Contains" : $"SearchModule.{IdKey}.Contains-{index + 1}",
                index == 0 ? $"{SpokenLabel}に含む文字" : $"{SpokenLabel}に含む{index + 1}つ目の文字");
        }

        OnPropertyChanged(nameof(ShowsContainsMatch));
    }

    /// <summary>欄が2つ以上なら欄ごと消し、1つだけなら字を消す（最後の欄は残す）。</summary>
    private void RemoveContainsField(ExtensionContainsField field)
    {
        if (ContainsFields.Count > 1)
        {
            ContainsFields.Remove(field);
            PlaceContainsFields();
            OnContainsEdited();
        }
        else
        {
            field.Text = string.Empty;
        }
    }

    /// <summary>人が字を打った・欄を消した。空でない字を全部、並びの順に正本へ写す。</summary>
    private void OnContainsEdited()
    {
        if (_loading)
        {
            return;
        }

        var next = NonBlank(ContainsFields.Select(field => field.Text)).ToList();
        if (next.SequenceEqual(_items, StringComparer.Ordinal))
        {
            return;
        }

        _items = next;
        OnPropertyChanged(nameof(SummaryText));
        NotifyChangedSoon();
    }

    /// <summary>空白だけの字を除く（前の1欄の時と同じく、打った字は空白を残したまま持つ。畳み方は Core が決める）。</summary>
    private static IEnumerable<string> NonBlank(IEnumerable<string> texts) => texts.Where(text => !string.IsNullOrWhiteSpace(text));

    private void LoadDates()
        => Dates.Load(new SearchModuleState
        {
            Kind = nameof(SearchModuleKind.Extension),
            Min = _minText,
            Max = _maxText,
            MinEnabled = _minEnabled,
            MaxEnabled = _maxEnabled,
        });

    private void LoadList(ListModule list)
        => list.Load(new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Items = _items, MatchAll = _matchAll });

    /// <summary>人が札を積んだ・外した・AND を切り替えた。触った部品から正本へ写す。</summary>
    private void OnListChanged(ListModule list)
    {
        if (_loading)
        {
            return;
        }

        _items = list.Chips.Select(chip => chip.Key).ToList();
        _matchAll = list.MatchAll;
        OnPropertyChanged(nameof(SummaryText));
        NotifyChanged();
    }

    /// <summary>
    /// 人が日付を打った・切り替えた。字は遅れて来る Changed ではなく、変わった時に写す（打った直後に保存しても古い字を書かない）。
    /// 空欄は数の欄と同じく null で持つ
    /// </summary>
    private void OnDatesChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (_loading)
        {
            return;
        }

        switch (args.PropertyName)
        {
            case nameof(DateModule.SinceText):
                _minText = string.IsNullOrWhiteSpace(Dates.SinceText) ? null : Dates.SinceText;
                break;
            case nameof(DateModule.TillText):
                _maxText = string.IsNullOrWhiteSpace(Dates.TillText) ? null : Dates.TillText;
                break;
            case nameof(DateModule.SinceEnabled):
                _minEnabled = Dates.SinceEnabled;
                break;
            case nameof(DateModule.TillEnabled):
                _maxEnabled = Dates.TillEnabled;
                break;
            default:
                return;
        }

        OnPropertyChanged(nameof(SummaryText));
        NotifyChangedSoon();
    }

    /// <summary>avatarList の札1つで当たるアバター（Core と同じ <see cref="ExtensionCondition.AvatarTargets"/>）。</summary>
    private IReadOnlySet<string> TargetsOf(string key, SearchModuleContext context)
    {
        if (!ReferenceEquals(_targetsIndex, context.Compatibility))
        {
            _targetsIndex = context.Compatibility;
            _targets.Clear();
        }

        if (!_targets.TryGetValue(key, out var targets))
        {
            targets = ExtensionCondition.AvatarTargets(key, context.Compatibility);
            _targets[key] = targets;
        }

        return targets;
    }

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

    /// <summary>
    /// スライダの端（左・右）。宣言の min・max が先で、無ければ記録のある値の最小・最大（対数の目盛りの左は 0。スキ数と同じ）。
    /// 「外れ値を無視」が効いている時は、右端を外れ値の手前の一番大きい値にする（価格と同じ）。端と一緒に、目盛りの配り方と外れ値の境も決める
    /// </summary>
    private (double Low, double High) Bounds
    {
        get
        {
            if (_bounds is { } known)
            {
                return known;
            }

            var numbers = _field?.Values?.Values.OfType<double>().Where(double.IsFinite).ToList() ?? [];
            var declared = _field?.Field;

            // 宣言は min が負の log を断るが、min を書かずに負の値を書いたソフトもあり得る。対数に配れないので直線に戻す
            _logScale = declared?.Scale == ScaleLog && numbers.All(value => value >= 0);
            _integral = numbers.All(value => value == Math.Floor(value));
            // 境は Core の判定と同じ関数で求める（ラベルの「Ng以上」と、結果から外す境をずらさない）
            _outlierFence = OutliersApply && _field is { } held ? ExtensionCondition.OutlierFenceOf(held) : null;
            var kept = _ignoreOutliers && _outlierFence is { } cut ? numbers.Where(value => value < cut).ToList() : numbers;

            var low = declared?.Min ?? (_logScale ? 0 : kept.Count > 0 ? kept.Min() : 0);
            var high = declared?.Max ?? (kept.Count > 0 ? kept.Max() : 0);
            _bounds = (low, Math.Max(low, high));
            return _bounds.Value;
        }
    }

    /// <summary>log＋foldBelow で、左端の1目盛に畳む上の値（右端がそれより上の時だけ。価格の <c>RangeModule.Floor</c> と同じ）。</summary>
    private double? Fold
    {
        get
        {
            var (low, high) = Bounds;
            return _logScale && _field?.Field.FoldBelow is { } fold && fold > low && high > fold ? fold : null;
        }
    }

    private IReadOnlyList<HistogramBar> BuildHistogram()
    {
        if (!IsNumber || _field?.Values is not { } values)
        {
            return [];
        }

        // つまみと同じ配り方（直線・対数・畳み）で数える。端の外の値（宣言の min・max の外・無視している外れ値）は数えない
        var (low, high) = Bounds;
        var counts = new int[HistogramBuckets];
        foreach (var value in values.Values.OfType<double>().Where(value => value >= low && value <= high))
        {
            counts[Math.Clamp((int)(PositionOf(value) / SliderSpan * HistogramBuckets), 0, HistogramBuckets - 1)]++;
        }

        return RangeModule.Bars(counts);
    }

    /// <summary>
    /// 数をつまみの位置（0〜100）にする。配り方は今の検索のスライダと同じで、新しい物は作らない（local-api-extensions-search.md「検索の条件」）：
    /// 直線は属性、対数は「端からの差に 1 を足した対数」（スキ数。0 も置ける）、畳みは左の1目盛に直線で畳んで上を対数（価格）
    /// </summary>
    private double PositionOf(double value)
    {
        var (low, high) = Bounds;
        if (high <= low)
        {
            return 0;
        }

        if (!_logScale)
        {
            return Math.Clamp((value - low) / (high - low) * SliderSpan, 0, SliderSpan);
        }

        if (Fold is { } fold)
        {
            if (value <= fold)
            {
                return Math.Clamp((value - low) / (fold - low) * FoldBand, 0, FoldBand);
            }

            var ratio = Math.Log(value / fold) / Math.Log(high / fold);
            return Math.Clamp(FoldBand + (ratio * (SliderSpan - FoldBand)), FoldBand, SliderSpan);
        }

        var offset = Math.Clamp(value - low, 0, high - low);
        return Math.Clamp(SliderSpan * Math.Log(1 + offset) / Math.Log(1 + (high - low)), 0, SliderSpan);
    }

    /// <summary>つまみの位置を数にする（<see cref="PositionOf"/> の逆）。</summary>
    private double ValueAt(double position)
    {
        var (low, high) = Bounds;
        var at = Math.Clamp(position, 0, SliderSpan);
        var value = !_logScale ? low + ((high - low) * at / SliderSpan)
            : Fold is { } fold
                ? at <= FoldBand
                    ? low + ((fold - low) * at / FoldBand)
                    : Math.Exp(Math.Log(fold) + ((at - FoldBand) / (SliderSpan - FoldBand) * (Math.Log(high) - Math.Log(fold))))
                : low + Math.Exp(at / SliderSpan * Math.Log(1 + (high - low))) - 1;
        value = Math.Clamp(value, low, high);

        // 宣言に刻み（step）があれば合わせる。無ければ有効数字3桁に丸め（スライダの位置から出た 12.3456… をそのまま欄に出さない）、
        // 記録のある値が全部整数の欄は整数にする（spec の「既定は整数なら1」）
        if (_field?.Field.Step is > 0 and var step)
        {
            return Math.Round(value / step) * step;
        }

        var rounded = value == 0 ? 0 : Math.Round(value, Math.Clamp(2 - (int)Math.Floor(Math.Log10(Math.Abs(value))), 0, 15));
        return _integral ? Math.Round(rounded) : rounded;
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
        OnPropertyChanged(nameof(MinValueText));
        OnPropertyChanged(nameof(MaxValueText));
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
        OnPropertyChanged(nameof(SelectedRecord));
        OnPropertyChanged(nameof(SummaryText));
        NotifyChanged();
    }
}

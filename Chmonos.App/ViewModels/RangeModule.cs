using System.Globalization;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 数の範囲（ユーザ案「上下指定・数値・単品」）。つまみ2つの1本のスライダーと数の欄。
/// **空欄の側は制限しない**（ユーザ判断 2026-12-11・Q3）。両方空なら条件になっていない。
/// </summary>
public sealed class RangeModule : SearchModule
{
    private readonly Func<ItemRecord, string?, IReadOnlyList<long>> _values;
    /// <summary>分布の帯の高さ（px）。棒の高さをここに収める。</summary>
    public const double HistogramHeight = 22;

    /// <summary>分布の帯の棒の数。多くしても細くて読めないので、目盛（10刻み）と噛み合う数にする。</summary>
    private const int HistogramBuckets = 40;

    private string _minText = string.Empty;
    private string _maxText = string.Empty;
    private bool _ignoreOutliers = true;
    private bool _matchAll;
    private long? _outlierFence;
    private int _outlierCount;
    private ChoiceOption? _source;
    private double _sliderMaximum = 100;

    /// <param name="values">商品と元（価格の「購入額／BOOTHの価格」）→ 照らす数（どれか1つでも範囲に入れば当たり）。</param>
    /// <param name="sources">数の元の選択肢。先頭が既定。</param>
    public RangeModule(
        SearchModuleKind kind,
        Func<ItemRecord, string?, IReadOnlyList<long>> values,
        string unit,
        IReadOnlyList<ChoiceOption>? sources = null)
        : base(kind)
    {
        _values = values;
        Unit = unit;
        Sources = sources ?? [];
        _source = Sources.FirstOrDefault();
    }

    public string Unit { get; }

    public IReadOnlyList<ChoiceOption> Sources { get; }

    public bool HasSources => Sources.Count > 0;

    public ChoiceOption? Source
    {
        get => _source;
        set
        {
            if (value is not null && SetField(ref _source, value))
            {
                // 元を変えたら数の意味が変わる（購入額と BOOTH の価格）。足したときと同じ、上下とも空（制限なし）に戻す
                SetBoth(string.Empty, string.Empty);
                OnPropertyChanged(nameof(UnpricedLabel));
                RefreshBounds();
                NotifyChanged();
            }
        }
    }

    /// <summary>元ごとの、手元の商品の数の全部。両端・分布の帯をここから出す。検索側が入れる。</summary>
    public Func<string?, IEnumerable<long>>? AllValuesOf { get; set; }

    /// <summary>
    /// スライダの左端。**いつでも0**（ユーザ指示 2026-09-16）。
    /// 手元の商品によって左端が動く方が分かりにくい（同じ位置が日によって違う数を指す）。
    /// </summary>
    public const double SliderMinimum = 0;

    /// <summary>
    /// 数が詰まっていない帯の上端（価格＝100円。BOOTH の有料販売は100円から）。
    ///
    /// 0 を含めた対数だと、この帯が目盛の大半を取ってしまう（価格・上限500円で 0〜100円が約74%・実測）。
    /// **飛ばさず、左端の1目盛ぶんに畳む**：0〜ここは直線、ここから上限は対数（切れ目でつながるので、どの数も指せる）。
    /// 0（無料）も 50円 も選べるままにする——ユーザ指示「0から100連続的に指定できるようにしたいが、この問題は解決したい」。
    /// 小さい数にも意味がある条件（スキ数）は 0 のままにする（<see cref="Floor"/> を入れない）。
    /// </summary>
    public int Floor { get; init; }

    /// <summary>0〜<see cref="Floor"/> に割り当てる左端の幅（%）。目盛の刻み（10%）に合わせて、切れ目が目盛の上に来るようにする。</summary>
    private const double FloorBand = 10;

    private bool UsesFloor => Floor > 0 && SliderMaximum > Floor;

    public double SliderMaximum
    {
        get => _sliderMaximum;
        private set => SetField(ref _sliderMaximum, value);
    }

    /// <summary>
    /// 分布の帯（ユーザ判断 2026-09-16・案5）。商品がどこに集まっているかが見えると、範囲を決められる。
    /// スライダと同じ対数の配り方で数えるので、帯の位置とつまみの位置が合う。
    /// </summary>
    public IReadOnlyList<HistogramBar> Histogram { get; private set; } = [];

    public bool HasHistogram => Histogram.Count > 0;

    /// <summary>「外れ値を無視」を出すか（価格だけ）。</summary>
    public bool SupportsOutliers { get; init; }

    /// <summary>
    /// 桁違いに高い数を、目盛の幅と照合の両方から外すか（既定は外す・ユーザ判断 2026-09-16）。
    ///
    /// 支援用の種類（0円・150円の商品に 99,999円の種類がある）や、販売を止めるためのあり得ない高値は、値段ではなく目印。
    /// **外すのは数だけで、商品は外さない**——その商品は他の種類の価格で照らす。止め値の種類しか無い商品は「価格が分からない」扱いになる。
    /// 境は <see cref="Outliers"/>（95%の位置の5倍以上）。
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

            // 右端に置いていた上限・新しい右端を越える上限は、空（制限なし）にする。つまみを右端へ寄せたときと同じ扱い
            var oldEnd = (long)SliderMaximum;
            RefreshBounds();

            var end = (long)SliderMaximum;
            if (ParseAmount(_maxText) is { } max && (max >= oldEnd || max > end))
            {
                _maxText = string.Empty;
                OnPropertyChanged(nameof(MaxText));
                OnPropertyChanged(nameof(HasMax));
                OnPropertyChanged(nameof(MaxValueText));
            }

            if (ParseAmount(_minText) > end)
            {
                _minText = end.ToString(CultureInfo.InvariantCulture);
                OnPropertyChanged(nameof(MinText));
                OnPropertyChanged(nameof(MinValueText));
            }

            OnPropertyChanged(nameof(LowPosition));
            OnPropertyChanged(nameof(HighPosition));
            NotifyChanged();
        }
    }

    /// <summary>
    /// 外れ値の説明。境の値だけを言い、外れ値の有無に関わらず常に出す（メモ33-②：数や有無で言い方が変わるのが分かりにくい）。
    /// 境が出せないとき（価格の付いた商品が無い・払った額）は括弧を付けない
    /// </summary>
    public string OutlierLabel => _outlierFence is { } fence
        ? $"外れ値（{fence.ToString("N0", CultureInfo.CurrentCulture)}{Unit}以上）を無視"
        : "外れ値を無視";

    /// <summary>「すべての価格が範囲内の商品のみ」を出すか（価格だけ。スキ数は1商品に1つなので、どれかと全部が同じ）。</summary>
    public bool SupportsMatchAll { get; init; }

    /// <summary>
    /// 照らす数が**全部**範囲に入る商品だけにするか（ユーザ判断 2026-10-06・メモ82-6。既定は切＝どれか1つが入れば当たり）。
    ///
    /// 無料版と支援版のある商品は、どれかで見ると「500円以下」にも「3,000円以上」にも出る。「この幅に全部の種類が収まる商品」を探す手が無かった。
    /// 除くときの意味は他の条件と同じ「除かないときに当たる物、以外」（＝範囲の外の数を1つでも持つ商品）。数の分からない商品は除くときも外す。
    /// 外れ値を無視しているときは、外した数は見ない（支援用の 99,999円の種類があっても、残りが全部範囲に入れば当たる）。
    /// </summary>
    public bool MatchAll
    {
        get => _matchAll;
        set
        {
            if (SetField(ref _matchAll, value))
            {
                NotifyChanged();
            }
        }
    }

    /// <summary>「購入価格が未設定の商品も表示」を出すか（価格だけ。スキ数は BOOTH の商品なら必ずある）。</summary>
    public bool SupportsUnpriced { get; init; }

    /// <summary>元ごとの、値の無い商品も足すチェックの文。検索側が入れる。</summary>
    public Func<string?, string>? UnpricedLabelOf { get; init; }

    /// <summary>
    /// 値の無い商品も足すチェックの文。元で出し分ける（ユーザ判断 2026-10-06：BOOTHの価格の間に「購入価格が未設定」と出ると、
    /// 何が未設定の商品を足すのかが元と食い違う）。
    /// </summary>
    public string UnpricedLabel => UnpricedLabelOf?.Invoke(_source?.Key) ?? string.Empty;

    /// <summary>
    /// 照らす数が1つも無い商品も通すか（ユーザ判断 2026-10-06。既定は切＝前と同じく、数の分からない商品は範囲に入らない）。
    /// 「設定されていない」は**元の数が1つも無い**こと：払った額なら値段を入れていない、BOOTH の価格ならバリエーションが無い。
    /// 外れ値を外した結果1つも残らない商品（止め値の種類しか無い）は、価格は設定されているので含めない。
    /// **除くときも通す**（文の「も表示」のとおり、除いて出る物に足す。除くときは数の分からない商品を外すのが既定なので、ここで戻せる）。
    /// 有料・無料の同じ名前のチェックとは同期しない（ユーザ判断 2026-10-06。条件ごとに別々に持つ）。
    /// </summary>
    public bool IncludeUnpriced
    {
        get => _includeUnpriced;
        set
        {
            if (SetField(ref _includeUnpriced, value))
            {
                NotifyChanged();
            }
        }
    }

    private bool _includeUnpriced;

    private bool IncludesUnpricedNow => SupportsUnpriced && _includeUnpriced;

    /// <summary>外れ値を外す数の元を、外れ値の無い物（価格の払った額）にしているキー。その元では外れ値を探さない。</summary>
    public string? NoOutlierSource { get; init; }

    /// <summary>
    /// 今の元で「外れ値を無視」が効くか。払った額は自分で入れた数で、外れ値は無いので効かない（押せなくして薄くする。ユーザ判断 2026-10-03・メモ16-③）。
    /// <see cref="IgnoreOutliers"/> の値は残す
    /// </summary>
    public bool OutliersApply => SupportsOutliers && (NoOutlierSource is null || _source?.Key != NoOutlierSource);

    private bool IgnoresOutliersNow => SupportsOutliers && _ignoreOutliers && _outlierFence is not null;

    public string MinText
    {
        get => _minText;
        set
        {
            if (SetField(ref _minText, value ?? string.Empty))
            {
                // 打っている途中は越えたままにする（上限が 408 のとき下限に 2000 と打つと、2 で止められて 2000 にならない）。
                // 合わせるのは欄を離れた時か Enter（FinishTyping）と、つまみを動かした時
                OnMinChanged();

                // ドラッグ中はここが1秒に数十回来る。数はすぐ出し、絞り直しは止まってから
                NotifyChangedSoon();
            }
        }
    }

    public string MaxText
    {
        get => _maxText;
        set
        {
            if (SetField(ref _maxText, value ?? string.Empty))
            {
                OnMaxChanged();
                NotifyChangedSoon();
            }
        }
    }

    private void OnMinChanged()
    {
        OnPropertyChanged(nameof(LowPosition));
        OnPropertyChanged(nameof(HasMin));
        OnPropertyChanged(nameof(MinValueText));
    }

    private void OnMaxChanged()
    {
        OnPropertyChanged(nameof(HighPosition));
        OnPropertyChanged(nameof(HasMax));
        OnPropertyChanged(nameof(MaxValueText));
    }

    /// <summary>上下の欄をまとめて入れ替える（足したとき・元を変えたとき・クリア）。絞り直しは呼ぶ側で。</summary>
    private void SetBoth(string min, string max)
    {
        _minText = min;
        _maxText = max;
        OnPropertyChanged(nameof(MinText));
        OnPropertyChanged(nameof(MaxText));
        OnMinChanged();
        OnMaxChanged();
    }

    /// <summary>
    /// 上下が入れ替わっていたら、**いま触った側**を相手に合わせる（ユーザ判断 2026-09-16：小さい方を下限と読むのではなく、越えられないようにする）。
    ///
    /// 片側が空（制限なし）なら止める相手がいないので合わせない。同じ数は許す（ちょうどその数を指せる）。
    /// 名前の付いた欄（下限・上限）なので、小さい方を下限と読み替えると欄の名前と働きが食い違う。つまみも越えられない作り（<c>Controls/RangeSlider</c>）。
    /// </summary>
    private bool FixCrossing(bool moveMin)
    {
        if (ParseAmount(_minText) is not { } min || ParseAmount(_maxText) is not { } max || min <= max)
        {
            return false;
        }

        if (moveMin)
        {
            _minText = max.ToString(CultureInfo.InvariantCulture);
            OnPropertyChanged(nameof(MinText));
            OnMinChanged();
        }
        else
        {
            _maxText = min.ToString(CultureInfo.InvariantCulture);
            OnPropertyChanged(nameof(MaxText));
            OnMaxChanged();
        }

        return true;
    }

    /// <summary>欄を打ち終えた（欄を離れた・Enter）。打った側が相手を越えていたら、打った側を相手に合わせる。</summary>
    public void FinishTyping(bool min)
    {
        if (FixCrossing(moveMin: min))
        {
            NotifyChangedSoon();
        }
    }

    /// <summary>欄に字があるか。空欄の側は制限しない（字が無いときに欄へ「なし」を薄く出す）。</summary>
    public bool HasMin => HasText(_minText);

    public bool HasMax => HasText(_maxText);

    /// <summary>
    /// 欄に字があれば、その側は効いている（保存する <c>MinEnabled</c>／<c>MaxEnabled</c> もこれ）。
    /// 数に読めない字でも効いている扱いにする——本体の読み方（<c>SearchModuleConditions</c>：Enabled なら効く・数が読めなければ境なし）と同じにして、
    /// 画面と API・書き出しで当たり方を揃える
    /// </summary>
    private static bool HasText(string text) => !string.IsNullOrWhiteSpace(text);

    /// <summary>スライダの両端がいくつなのか（目盛だけでは数が読めないので、端の数を添える）。</summary>
    public string MinimumLabel => "0" + Unit;

    /// <summary>目盛の配り方の説明（左端の1目盛に 0〜Floor を畳んでいることを、触る前に分かるように）。</summary>
    public string ScaleHint => UsesFloor
        ? $"左の1目盛が 0〜{Floor}{Unit}、その先は対数です。"
        : "目盛は対数です。";

    public string MaximumLabel => ((long)SliderMaximum).ToString("N0", CultureInfo.CurrentCulture) + Unit;

    /// <summary>読み上げで、つまみの値として言う文（位置の 0〜100 ではなく数）。</summary>
    public string MinValueText => Min is { } min ? min.ToString("N0", CultureInfo.CurrentCulture) + Unit : "下限なし";

    public string MaxValueText => Max is { } max ? max.ToString("N0", CultureInfo.CurrentCulture) + Unit : "上限なし";

    /// <summary>効いている下限。欄が空（または数に読めない）なら null（制限しない）。</summary>
    public long? Min => HasMin ? ParseAmount(_minText) : null;

    /// <summary>効いている上限。欄が空なら null。</summary>
    public long? Max => HasMax ? ParseAmount(_maxText) : null;

    /// <summary>
    /// 下のつまみの位置（0〜100）。空欄は左端に置く。
    /// **左端へ寄せたら空欄（下限なし）にする**（ユーザ判断 2026-12-11・Q3「空欄＝制限なし」。左端に見えるのは空欄と同じ所なので、端は「制限なし」と読む）。
    /// 0 ちょうどを下限にしたいときは欄に 0 と打つ（数の分からない商品を外す）。
    ///
    /// スライダは位置で持ち、数には割り戻す。スライダの右端を数に結ぶと、
    /// 右端が決まる前に値が既定の右端（10）へ丸められ、それが上限として書き戻されうる。
    /// </summary>
    public double LowPosition
    {
        get => ToPosition(ParseAmount(_minText) ?? (long)SliderMinimum);
        set
        {
            MinText = value <= 0 ? string.Empty : ToNumber(value).ToString(CultureInfo.InvariantCulture);
            FixCrossing(moveMin: true);
        }
    }

    /// <summary>
    /// 上のつまみの位置（0〜100）。空欄は右端。**右端へ寄せたら空欄（上限なし）にする**。
    /// 上のつまみを左端（0）へ寄せた「0以下」は、自分の端ではないので数のまま残す。
    /// </summary>
    public double HighPosition
    {
        get => ToPosition(ParseAmount(_maxText) ?? (long)SliderMaximum);
        set
        {
            MaxText = value >= 100 ? string.Empty : ToNumber(value).ToString(CultureInfo.InvariantCulture);
            FixCrossing(moveMin: false);
        }
    }

    private double Span => Math.Max(1, SliderMaximum - SliderMinimum);

    /// <summary>
    /// つまみの位置を数にする。**対数で配る**（ユーザ判断 2026-09-16・案1）。
    ///
    /// 等間隔だと、1件だけ高い商品があるだけで実際に使う範囲が潰れる
    /// （5万円の商品が1つあると、1目盛が500円になって2千円付近を指せない）。
    /// 価格もスキ数も安い側・少ない側に集まっているので、そこを広く使う。
    /// 0 を含められるよう、端からの差に 1 を足した対数で測る。
    /// </summary>
    private long ToNumber(double position)
    {
        var at = Math.Clamp(position, 0, 100);

        if (UsesFloor)
        {
            // 左端の1目盛は 0〜Floor を直線で（0も50円も指せる）。そこから先は Floor〜上限の対数
            if (at <= FloorBand)
            {
                return (long)Math.Round(at / FloorBand * Floor);
            }

            var ratio = (at - FloorBand) / (100 - FloorBand);
            var scaled = Math.Exp(Math.Log(Floor) + (ratio * (Math.Log(SliderMaximum) - Math.Log(Floor))));
            return (long)Math.Round(Math.Clamp(scaled, Floor, SliderMaximum));
        }

        var value = SliderMinimum + Math.Exp(at / 100.0 * Math.Log(1 + Span)) - 1;
        return (long)Math.Round(Math.Clamp(value, SliderMinimum, SliderMaximum));
    }

    private double ToPosition(long value)
    {
        if (UsesFloor)
        {
            if (value <= 0)
            {
                return 0;
            }

            if (value <= Floor)
            {
                return value / (double)Floor * FloorBand;
            }

            var ratio = Math.Log((double)value / Floor) / Math.Log(SliderMaximum / (double)Floor);
            return Math.Clamp(FloorBand + (ratio * (100 - FloorBand)), FloorBand, 100);
        }

        var offset = Math.Clamp(value - SliderMinimum, 0, Span);
        return Math.Clamp(100 * Math.Log(1 + offset) / Math.Log(1 + Span), 0, 100);
    }

    /// <summary>
    /// 両端と分布の帯を手元の商品から取り直す。欄の字は触らない。
    /// 足したときは上下とも空（制限なし）で、つまみは両端に出る（ユーザ判断 2026-12-11・Q3。前は「0」と右端の数を入れて、足した時点で絞っていた）。
    /// </summary>
    public void RefreshBounds()
    {
        // 右端（つまみの位置を数に直す時の端）と外れ値の境が変わりうる
        Unprepare();
        var all = (AllValuesOf?.Invoke(_source?.Key) ?? []).ToList();

        // 外れ値の境は、外す前の数の全部から決める（元を変えれば取り直す）
        _outlierFence = OutliersApply ? Outliers.UpperFence(all) : null;
        OnPropertyChanged(nameof(OutliersApply));
        _outlierCount = _outlierFence is { } fence ? all.Count(value => value >= fence) : 0;
        var values = IgnoresOutliersNow ? all.Where(value => value < _outlierFence!.Value).ToList() : all;
        OnPropertyChanged(nameof(OutlierLabel));

        // 左端はいつでも0。右端は手元の一番大きい数（1件も無ければ仮に100）
        SliderMaximum = values.Count == 0 ? 100 : Math.Max(1, values.Max());
        RefreshHistogram(values);

        OnPropertyChanged(nameof(MinValueText));
        OnPropertyChanged(nameof(MaxValueText));
        OnPropertyChanged(nameof(ScaleHint));
        OnPropertyChanged(nameof(LowPosition));
        OnPropertyChanged(nameof(HighPosition));
        OnPropertyChanged(nameof(MinimumLabel));
        OnPropertyChanged(nameof(MaximumLabel));
        OnPropertyChanged(nameof(CollapsedSummary));
    }

    /// <summary>
    /// 棒ごとの数（左から）を帯の高さにする。属性のスライダの帯（<see cref="AttributeFilter"/>）も同じ描き方にそろえる。
    /// 1件しかない所も見えるように最低の高さを持たせ、0件の所は出さない。1件も無ければ帯を出さない
    /// </summary>
    internal static IReadOnlyList<HistogramBar> Bars(int[] counts)
    {
        var peak = counts.Length == 0 ? 0 : counts.Max();
        return peak == 0
            ? []
            : counts.Select(count => new HistogramBar(count == 0 ? 0 : Math.Max(2, count * HistogramHeight / peak))).ToList();
    }

    private void RefreshHistogram(IReadOnlyList<long> values)
    {
        var counts = new int[HistogramBuckets];
        foreach (var value in values)
        {
            var index = Math.Clamp((int)(ToPosition(value) / 100 * HistogramBuckets), 0, HistogramBuckets - 1);
            counts[index]++;
        }

        Histogram = Bars(counts);
        OnPropertyChanged(nameof(Histogram));
        OnPropertyChanged(nameof(HasHistogram));
    }

    /// <summary>
    /// どちらかの欄に字があれば条件になっている（空欄の側は制限しない・ユーザ判断 2026-12-11・Q3）。
    /// スキ数のように「未設定の商品も表示」を持たない条件は、足しただけ（上下とも空）では絞らない。
    ///
    /// 「未設定の商品も表示」を持つ価格は、上下とも空でもチェックを外していれば未設定の商品を外す（同日・案B）。
    /// 空欄の間だけチェックが効かないと、チェックの文と結果が食い違って見えるため。本体の読み方（<c>SearchModuleConditions.From</c>）と同じ
    /// </summary>
    protected override bool HasCondition => HasMin || HasMax || (SupportsUnpriced && !_includeUnpriced);

    public override bool SupportsExclude => true;

    /// <summary>
    /// 欄の字を数に読むのは判定を作るときの1回だけ（案c）。前は商品ごとに全角を畳んで読み直していた。
    /// 外れ値の境は帯を描くときに求めた物を渡す（同じ境で照らす）。
    /// </summary>
    protected override ItemCondition BuildCondition()
    {
        var source = _source?.Key;
        var fence = IgnoresOutliersNow ? _outlierFence : null;
        return new RangeCondition(
            item => _values(item, source),
            HasCondition,
            Min,
            Max,
            SupportsMatchAll && _matchAll,
            IncludesUnpricedNow,
            fence is null ? null : _ => fence);
    }

    public override string ExcludedHint => "当てはまる商品と、数の分からない商品を除いています。押すと除くのをやめます。";

    protected override string SummaryHead => $"{Label}{(HasSources ? $"（{_source?.Label}）" : string.Empty)}";

    protected override string SummaryJoiner => " ";

    protected override string SummaryBody
    {
        get
        {
            var parts = new[]
            {
                Min is { } min ? $"{min.ToString("N0", CultureInfo.CurrentCulture)}{Unit}以上" : null,
                Max is { } max ? $"{max.ToString("N0", CultureInfo.CurrentCulture)}{Unit}以下" : null,
            }.OfType<string>().ToList();

            var outliers = IgnoresOutliersNow && _outlierCount > 0 ? "（外れ値を除く）" : string.Empty;
            var all = SupportsMatchAll && _matchAll ? "（すべての価格が範囲内）" : string.Empty;
            var unpriced = IncludesUnpricedNow ? "・" + UnpricedLabel : string.Empty;
            return string.Join(" ", parts) + outliers + all + unpriced;
        }
    }

    /// <summary>足したときの姿に戻す（上下とも空＝制限なし）。</summary>
    public override void Clear()
    {
        _ignoreOutliers = true;
        _matchAll = false;
        _includeUnpriced = false;
        SetBoth(string.Empty, string.Empty);
        OnPropertyChanged(nameof(IgnoreOutliers));
        OnPropertyChanged(nameof(MatchAll));
        OnPropertyChanged(nameof(IncludeUnpriced));
        RefreshBounds();
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(CollapsedSummary));
    }

    /// <summary>
    /// 保存した検索・URL の形は変えない（<c>MinEnabled</c>／<c>MaxEnabled</c> を残す）。効いているかは「欄に字があるか」で書く。
    /// 本体（<c>SearchModuleConditions</c>）・API・書き出しは今まで通り Enabled と字から読み、同じ当たり方になる
    /// </summary>
    protected override SearchModuleState Write(SearchModuleState state)
        => state with
        {
            Min = _minText,
            Max = _maxText,
            MinEnabled = HasMin,
            MaxEnabled = HasMax,
            IgnoreOutliers = _ignoreOutliers,
            MatchAll = SupportsMatchAll && _matchAll,

            // 補助の切り替えの欄（三択と同じ欄）を使う。価格の条件の形は増えない
            Flag = IncludesUnpricedNow,
            Choice = _source?.Key,
        };

    protected override void Read(SearchModuleState state)
    {
        (_minText, _maxText) = ReadBounds(state);
        _ignoreOutliers = state.IgnoreOutliers;
        _matchAll = SupportsMatchAll && state.MatchAll;
        _includeUnpriced = SupportsUnpriced && state.Flag;
        OnPropertyChanged(nameof(IgnoreOutliers));
        OnPropertyChanged(nameof(MatchAll));
        OnPropertyChanged(nameof(IncludeUnpriced));

        _source = Sources.FirstOrDefault(option => option.Key == state.Choice) ?? Sources.FirstOrDefault();
        OnPropertyChanged(nameof(MinText));
        OnPropertyChanged(nameof(MaxText));
        OnMinChanged();
        OnMaxChanged();
        OnPropertyChanged(nameof(Source));
        OnPropertyChanged(nameof(UnpricedLabel));
        RefreshBounds();
    }

    /// <summary>
    /// 前の版（チェックで片側を切っていた頃）に保存した境を、空欄＝制限なしの欄へ読み替える。
    ///
    /// - 切っていた側（Enabled が偽）は、字が残っていても空欄にする（前の版はその字で絞っていない）。
    /// - 効いていたのに両方とも空の状態（前の版で「×」を2つ押したもの）は、前の版も本体も「効いている・境なし」＝数の分かる商品だけと読む。
    ///   そのまま空欄にすると条件が消え、画面と API・書き出しで当たり方が割れるので、下限を 0 にする（数はどれも 0 以上なので同じ当たり方）。
    /// - 効いていて空の片側（もう片側には字がある）は空欄のまま。前の版は手元の端（0・右端）と読んだが、数はどれもその内側なので同じ当たり方
    /// </summary>
    internal static (string Min, string Max) ReadBounds(SearchModuleState state)
    {
        var min = state.MinEnabled ? state.Min ?? string.Empty : string.Empty;
        var max = state.MaxEnabled ? state.Max ?? string.Empty : string.Empty;
        if ((state.MinEnabled || state.MaxEnabled) && !HasText(min) && !HasText(max))
        {
            min = "0";
        }

        return (min, max);
    }
}

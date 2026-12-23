using System.Collections.ObjectModel;
using System.Windows;
using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

/// <summary>月別グラフの棒1本。高さは決め打ちの描画領域に対する実寸で持つ。</summary>
public sealed class SpendBarViewModel
{
    /// <summary>グラフの描画領域の高さ。ここを基準に棒の高さを決める。</summary>
    public const double ChartHeight = 140;

    /// <summary>軸に出す短い名前（月は「09」、年は「2025」）。</summary>
    public required string Label { get; init; }

    /// <summary>月の下に添える年。左端と1月にだけ入れ、ほかは空（年が変わる所だけで読めるので）。</summary>
    public string YearLabel { get; init; } = string.Empty;

    /// <summary>吹き出しに出す、年まで入った名前（「2025年9月」）。</summary>
    public required string FullLabel { get; init; }

    public required long SpentYen { get; init; }

    public required int ItemCount { get; init; }

    public required double BarHeight { get; init; }

    /// <summary>山と、いちばん新しい区切りにだけ金額を出す。全部に出すと読めなくなる。</summary>
    public string ValueLabel { get; init; } = string.Empty;

    public bool IsPeak { get; init; }

    public string Tooltip => $"{FullLabel}：¥{SpentYen:N0}／{ItemCount} 件";
}

/// <summary>横棒1本。棒の長さはGridの星取りで表すので、長さをそのまま持つ。</summary>
public sealed class StatsRowViewModel : ViewModelBase
{
    public required string Label { get; init; }

    /// <summary>右端に出す値（金額・容量・件数）。</summary>
    public required string ValueText { get; init; }

    /// <summary>値の後ろに小さく添える補足。無ければ空。</summary>
    public string SubText { get; init; } = string.Empty;

    /// <summary>いちばん大きい行を1としたときの比。</summary>
    public required double Ratio { get; init; }

    public GridLength BarLength => new(Math.Max(Ratio, 0), GridUnitType.Star);

    public GridLength RestLength => new(Math.Max(1 - Ratio, 0), GridUnitType.Star);

    /// <summary>名前の横に添える小さい印（アバターの行の「持っている」）。無ければ空</summary>
    public string Badge { get; init; } = string.Empty;

    /// <summary>集計の外側を示す行（「未設定」など）。控えめに出す。</summary>
    public bool IsResidual { get; init; }

    public RelayCommand? OpenCommand { get; init; }

    public bool CanOpen => OpenCommand is not null;

    /// <summary>右クリック「アバターの管理で開く」（アバターの行だけ。押すと検索へ行く <see cref="OpenCommand"/> とは別の行き先）。</summary>
    public RelayCommand? OpenInManagerCommand { get; init; }

    public string Tooltip { get; init; } = string.Empty;
}

/// <summary>積み残しの1行。</summary>
/// <summary>
/// 重複1組。**どれとどれか**と**消せばいくら空くか**を出す。
/// </summary>
public sealed class DuplicateRowViewModel(
    DuplicateGroup group, Func<string, Task>? reveal = null, Func<DuplicateGroup, DuplicatePlace, Task>? remove = null)
{
    public string Label { get; } = group.Label;

    // zip と展開したフォルダの組は、ReclaimableBytes が既に zip の大きさ（移せるのが zip だけ。ユーザ判断）
    public string ReclaimText { get; } = Core.Models.DisplayText.Size(group.ReclaimableBytes) + " 空きます";

    /// <summary>
    /// 何が起きているかの一言。消し方が違うので種類を言い分ける。
    /// </summary>
    public string KindText { get; } = group.Kind switch
    {
        DuplicateKind.ArchiveAndUnpacked => "zipと展開したフォルダの両方があります。空く量はzipの分です。zipだけをごみ箱へ移せます",
        _ when group.CrossesItems => $"{group.Places.Count} 箇所にあり、別の商品にも紐付いています",
        _ => $"{group.Places.Count} 箇所に同じ中身があります",
    };

    /// <summary>置いてある場所。**消す前に見えている必要がある。**</summary>
    public IReadOnlyList<DuplicatePlaceViewModel> Places { get; } =
        group.Places.Select(place => new DuplicatePlaceViewModel(
            place.Path, reveal,
            // ごみ箱へ送れるのは、同じ中身のファイルの組と、zip と展開したフォルダの組の zip だけ。展開したフォルダは、展開先の削除（取り込み画面）が
            // 商品に登録したフォルダを止める決まりなので、ここには付けない
            remove: remove is not null
                && ((group.Kind == DuplicateKind.SameFile && group.Hash is not null)
                    || (group.Kind == DuplicateKind.ArchiveAndUnpacked && ReferenceEquals(place, group.Places[0])))
                ? () => remove(group, place)
                : null,
            isArchiveOfUnpacked: group.Kind == DuplicateKind.ArchiveAndUnpacked)).ToList();

    /// <summary>どの商品に紐付いているか。商品をまたぐときだけ意味がある。</summary>
    public string ItemsText { get; } = string.Join(
        "・",
        group.Places.Select(place => place.ItemName).Distinct());
}

/// <summary>
/// 重複ファイルの整理の1行（置き場所1つ）。押すと、その場所をエクスプローラで選んで開く。
/// 消す前に場所を見に行けるようにするため。ごみ箱へ送る操作は別（ここには持たない）
/// </summary>
public sealed class DuplicatePlaceViewModel
{
    public DuplicatePlaceViewModel(
        string path, Func<string, Task>? reveal, bool? isAvailable = null, Func<Task>? remove = null, bool? hasRecycleBin = null,
        bool isArchiveOfUnpacked = false)
    {
        Path = path;
        IsAvailable = isAvailable ?? DriveIsConnected(path);
        OpenCommand = new RelayCommand(() => reveal?.Invoke(path).Forget());
        IsArchiveOfUnpacked = isArchiveOfUnpacked;
        HasRemove = remove is not null;
        _hasRecycleBin = hasRecycleBin ?? (HasRemove && Services.RecycleBin.HasRecycleBin(path));
        RemoveCommand = new RelayCommand(() => remove?.Invoke().Forget());
    }

    private readonly bool _hasRecycleBin;

    /// <summary>zip と展開したフォルダの組の zip の行（送るのは zip だけ）。</summary>
    public bool IsArchiveOfUnpacked { get; }

    /// <summary>「ごみ箱へ移す…」を出すか（同じ中身のファイルの組だけ）。</summary>
    public bool HasRemove { get; }

    /// <summary>ドライブがつながっていて、ごみ箱を使えるときだけ押せる（ネットワーク・取り外せるドライブでは消すと完全に消えるため）。</summary>
    public bool CanRemove => HasRemove && IsAvailable && _hasRecycleBin;

    public string RemoveTooltip => !IsAvailable
        ? "ドライブがつながっていません。つなぐと移せます。"
        : !_hasRecycleBin
            ? "ごみ箱の無いドライブなので移せません。"
            : IsArchiveOfUnpacked
                ? "展開したフォルダがあるのを確認して、このzipだけをごみ箱へ移します。フォルダには触りません。"
                : "同じ中身のファイルがほかにあるのを確認して、この場所をごみ箱へ移します。";

    public RelayCommand RemoveCommand { get; }

    public string Path { get; }

    /// <summary>外したドライブの上の場所は押せない（押しても親も無く開けない）。</summary>
    public bool IsAvailable { get; }

    public string Tooltip => IsAvailable
        ? "エクスプローラで、この場所を選んで開きます。"
        : "ドライブがつながっていません。つなぐと開けます。";

    public RelayCommand OpenCommand { get; }

    /// <summary>
    /// ドライブ文字の場所だけ、ドライブのルートが在るかを見る（外すとルートごと無い。ここは画面のスレッドで、
    /// 表示のたびに行数分呼ぶので軽い物だけ）。ネットワークの場所（\\...）は見ずに押せる扱いにする：
    /// 切れた共有を見に行くと待たされるので、開けない時は押した後に窓で知らせる（<see cref="ExplorerReveal"/>）
    /// </summary>
    private static bool DriveIsConnected(string path)
    {
        var root = System.IO.Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return true;
        }

        return System.IO.Directory.Exists(root);
    }
}

public sealed class BacklogRowViewModel
{
    public required string Label { get; init; }

    public required int Count { get; init; }

    public required RelayCommand OpenCommand { get; init; }

    /// <summary>注意を促す度合い。色分けにだけ使う。</summary>
    public required string Severity { get; init; }
}

/// <summary>
/// 統計の欄を開いているか。画面は <c>Panels[shops]</c> のように欄の鍵で結ぶ。
/// 覚えるのは起動の間ずっと居る <see cref="Services.StatsPanels"/>。ここは画面との橋渡しだけ
/// </summary>
public sealed class StatsPanelsViewModel(Services.StatsPanels memory)
{
    public bool this[string key]
    {
        get => memory.IsOpen(key);
        set => memory.SetOpen(key, value);
    }
}

/// <summary>統計の上のタブの1つ。</summary>
public sealed class StatsTabRow
{
    public required string Key { get; init; }

    public required string Label { get; init; }

    /// <summary>読み上げ・自動操作の ID（表示の字ではなく英字の鍵で引く。設定のカテゴリと同じ）。</summary>
    public string AutomationId => $"StatsTab.{Key}";
}

/// <summary>期間の選び方の種類（ユーザ判断）。</summary>
public enum StatsRangeKind
{
    LastMonths,
    ThisMonth,
    LastMonth,
    ThisYear,
    LastYear,

    /// <summary>年を選ぶ（右に年の欄が出る）。</summary>
    PickYear,

    /// <summary>開始と終了の日をカレンダーで選ぶ。</summary>
    Custom,

    /// <summary>絞らない。日付の分からない商品も入る。</summary>
    All,
}

/// <summary>集計期間の選び方。</summary>
public sealed class StatsRangeOption
{
    public required string Label { get; init; }

    public required StatsRangeKind Kind { get; init; }

    /// <summary>「直近 n ヶ月」の n。</summary>
    public int Months { get; init; }

    /// <summary>読み上げと自動操作から見える名前。既定だと型名になる</summary>
    public override string ToString() => Label;
}

/// <summary>
/// 統計画面。
///
/// 集計そのものは <see cref="StatsService"/> が持ち、ここは見せ方だけを決める。
/// 数え方の但し書き（推定で埋めた日付・金額の記録が無いもの）は畳まずに本文へ出す。
/// 集計結果を信じてよいかは、欠けの量が分からないと判断できないため。
/// </summary>
public sealed class StatsViewModel : ViewModelBase, ILeavingScreen
{
    private readonly AppServiceContainer _services;
    private readonly MainViewModel _main;

    /// <summary>
    /// 離れたら読み込みを取り消す。この画面は開くたびに作り直すので、離れた後の集計は誰も見ない。
    /// 全商品を読んで数えるので件数に比例して重く、離れた後も走り切って次の画面の読み込みとディスクを取り合っていた。読むだけなので止めてよい
    /// </summary>
    private readonly CancellationTokenSource _leaving = new();

    private StatsSnapshot? _snapshot;
    private StatsRangeOption _range;
    private bool _isLoading = true;

    /// <param name="today">「今月」「直近 n ヶ月」の基準の日。試験で日付を決めるときだけ渡す（既定は今日）</param>
    public StatsViewModel(AppServiceContainer services, MainViewModel main, DateOnly? today = null)
    {
        _services = services;
        _main = main;
        _range = Ranges[0];
        _today = today ?? DateOnly.FromDateTime(DateTime.Today);
        _selectedYear = _today.Year;
        _includeHidden = services.Settings.StatsIncludeHidden;
        _includeAdult = services.Settings.StatsIncludeAdult;

        // 「開始と終了を選ぶ」を選んだ時に、何も選ばないうちから読める期間にしておく（今月の初めから今日まで）
        _customFrom = new DateTime(_today.Year, _today.Month, 1);
        _customTo = _today.ToDateTime(TimeOnly.MinValue);
        _customFromInput = DateInputOf(_customFrom);
        _customToInput = DateInputOf(_customTo);
        Panels = new StatsPanelsViewModel(services.StatsPanels);

        LoadAsync().Forget();
    }

    // ---- 集計に含める範囲（ユーザ判断）。値は設定に残し、切り替えると集計し直す ----

    private bool _includeHidden;
    private bool _includeAdult;

    private StatsScope Scope => new(_includeHidden, _includeAdult);

    /// <summary>非表示の商品を数に含めるか。既定は含める（前と同じ）</summary>
    public bool IncludeHidden
    {
        get => _includeHidden;
        set
        {
            if (SetField(ref _includeHidden, value))
            {
                ScopeChanged().Forget();
            }
        }
    }

    /// <summary>R-18の商品を数に含めるか。検索の「R-18を表示」の設定とは別の値</summary>
    public bool IncludeAdult
    {
        get => _includeAdult;
        set
        {
            if (SetField(ref _includeAdult, value))
            {
                ScopeChanged().Forget();
            }
        }
    }

    /// <summary>
    /// 切り替えたら、読み込み済みの全商品から集計し直す（ディスクは読み直さない）。設定へは錠の中で当てる。
    /// 読み込みの途中で切り替えられたら、読み込みが済んでから今の範囲で集計し直す
    /// </summary>
    internal async Task ScopeChanged()
    {
        var hidden = _includeHidden;
        var adult = _includeAdult;
        if (_source is { } source)
        {
            IsLoading = true;
            LoadAsync(source).Forget();
        }
        else
        {
            RefreshCommand.Execute(null);
        }

        await _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.ChangeSettings(settings => settings with
        {
            StatsIncludeHidden = hidden,
            StatsIncludeAdult = adult,
        }));
    }

    /// <summary>欄を開いているか（次の起動まで覚える）。</summary>
    public StatsPanelsViewModel Panels { get; }

    // ---- タブ（UI/UX 改善 §6：1枚の縦長の画面と、期間の効く欄・効かない欄が混ざっていたのを3つに分けた） ----

    private static readonly (string Key, string Label)[] s_tabs =
    [
        ("spending", "支出・所持"),
        ("storage", "容量・整理"),
        ("tags", "タグ・属性"),
    ];

    private IReadOnlyList<StatsTabRow>? _tabRows;

    public IReadOnlyList<StatsTabRow> Tabs => _tabRows ??= [.. s_tabs.Select(tab => new StatsTabRow { Key = tab.Key, Label = tab.Label })];

    /// <summary>選んでいるタブの鍵。アプリを閉じるまで覚える（<see cref="Services.StatsPanels.Tab"/>）。</summary>
    public string SelectedTab
    {
        get => s_tabs.Any(tab => tab.Key == _services.StatsPanels.Tab) ? _services.StatsPanels.Tab : s_tabs[0].Key;
        set
        {
            if (value is null || s_tabs.All(tab => tab.Key != value) || value == SelectedTab)
            {
                return;
            }

            _services.StatsPanels.Tab = value;
            foreach (var name in new[] { nameof(SelectedTab), nameof(ShowsSpending), nameof(ShowsStorage), nameof(ShowsTags), nameof(ShowsPeriodControls) })
            {
                OnPropertyChanged(name);
            }
        }
    }

    public bool ShowsSpending => SelectedTab == "spending";

    public bool ShowsStorage => SelectedTab == "storage";

    public bool ShowsTags => SelectedTab == "tags";

    /// <summary>
    /// 期間の欄を出すか。「容量・整理」は全部を数える欄だけなので出さない（選んでも何も変わらない欄を出さない）。
    /// 「タグ・属性」はユーザータグが期間で変わるので出す
    /// </summary>
    public bool ShowsPeriodControls => !ShowsStorage;

    public void OnLeaving() => _leaving.Cancel();

    /// <summary>
    /// 期間の選び方（ユーザ判断）。既定は直近12ヶ月。
    /// 「全期間」は前の「全期間・年別」：棒の並べ方は期間の長さで決めるので「年別」は付けない
    /// </summary>
    public static IReadOnlyList<StatsRangeOption> Ranges { get; } =
    [
        new StatsRangeOption { Label = "直近 12 ヶ月", Kind = StatsRangeKind.LastMonths, Months = 12 },
        new StatsRangeOption { Label = "直近 24 ヶ月", Kind = StatsRangeKind.LastMonths, Months = 24 },
        new StatsRangeOption { Label = "今月", Kind = StatsRangeKind.ThisMonth },
        new StatsRangeOption { Label = "先月", Kind = StatsRangeKind.LastMonth },
        new StatsRangeOption { Label = "今年", Kind = StatsRangeKind.ThisYear },
        new StatsRangeOption { Label = "去年", Kind = StatsRangeKind.LastYear },
        new StatsRangeOption { Label = "年を選ぶ", Kind = StatsRangeKind.PickYear },
        new StatsRangeOption { Label = "開始と終了を選ぶ", Kind = StatsRangeKind.Custom },
        new StatsRangeOption { Label = "全期間", Kind = StatsRangeKind.All },
    ];

    public StatsRangeOption Range
    {
        get => _range;
        set
        {
            if (SetField(ref _range, value))
            {
                OnPropertyChanged(nameof(IsPickYear));
                OnPropertyChanged(nameof(IsCustom));
                RecomputePeriod();
            }
        }
    }

    // ---- 期間 ----

    private readonly DateOnly _today;
    private StatsSource? _source;

    /// <summary>選んだ期間の集計。全期間なら <see cref="_snapshot"/> と同じ物</summary>
    private StatsSnapshot? _period;

    private StatsNarrowed? _narrowed;
    private DateOnly? _latestDate;
    private int _periodVersion;

    /// <summary>期間で変わる欄の元。期間の集計がまだなら全期間</summary>
    private StatsSnapshot? Period => _period ?? _snapshot;

    public bool IsAllTime => _range.Kind == StatsRangeKind.All;

    public bool IsPickYear => _range.Kind == StatsRangeKind.PickYear;

    public bool IsCustom => _range.Kind == StatsRangeKind.Custom;

    /// <summary>「年を選ぶ」の候補。日付の分かる購入のある年と今年（新しい順）</summary>
    public IReadOnlyList<int> Years { get; private set; } = [];

    private int _selectedYear;

    public int SelectedYear
    {
        get => _selectedYear;
        set
        {
            if (SetField(ref _selectedYear, value) && IsPickYear)
            {
                RecomputePeriod();
            }
        }
    }

    private DateTime? _customFrom;
    private DateTime? _customTo;

    /// <summary>「開始と終了を選ぶ」の開始の日（カレンダーで選んだ日・欄に打って読めた日）。空なら始まりを切らない</summary>
    public DateTime? CustomFrom
    {
        get => _customFrom;
        set
        {
            _customFromInput = DateInputOf(value);
            OnPropertyChanged(nameof(CustomFromInput));
            SetCustomFrom(value);
        }
    }

    /// <summary>「開始と終了を選ぶ」の終了の日。空なら終わりを切らない</summary>
    public DateTime? CustomTo
    {
        get => _customTo;
        set
        {
            _customToInput = DateInputOf(value);
            OnPropertyChanged(nameof(CustomToInput));
            SetCustomTo(value);
        }
    }

    private string _customFromInput = string.Empty;
    private string _customToInput = string.Empty;

    /// <summary>
    /// 開始の日の欄に打った文字（検索の日付の条件と同じ「打てる欄＋カレンダーのボタン」。点検 R14）。
    /// 読めた時だけ期間を変え、読めない間は前の期間のまま、欄を赤くして読める形を吹き出しで言う
    /// </summary>
    public string CustomFromInput
    {
        get => _customFromInput;
        set
        {
            if (SetField(ref _customFromInput, value ?? string.Empty))
            {
                RaiseCustomInputState();
                if (ReadInput(_customFromInput, isEnd: false, out var date))
                {
                    SetCustomFrom(date);
                }
            }
        }
    }

    /// <summary>終了の日の欄に打った文字（<see cref="CustomFromInput"/> と同じ読み方。月だけなら月末に寄せる）。</summary>
    public string CustomToInput
    {
        get => _customToInput;
        set
        {
            if (SetField(ref _customToInput, value ?? string.Empty))
            {
                RaiseCustomInputState();
                if (ReadInput(_customToInput, isEnd: true, out var date))
                {
                    SetCustomTo(date);
                }
            }
        }
    }

    public bool IsCustomFromUnreadable => !ReadInput(_customFromInput, isEnd: false, out _);

    public bool IsCustomToUnreadable => !ReadInput(_customToInput, isEnd: true, out _);

    public string CustomFromHint => IsCustomFromUnreadable ? DateModule.UnreadableNote : DateModule.InputHint;

    public string CustomToHint => IsCustomToUnreadable ? DateModule.UnreadableNote : DateModule.InputHint;

    /// <summary>空は「切らない」として読める。読めない文字なら false</summary>
    private bool ReadInput(string text, bool isEnd, out DateTime? date)
    {
        date = null;
        if (text.Trim().Length == 0)
        {
            return true;
        }

        if (DateText.Parse(text, isEnd, _today) is not { } parsed)
        {
            return false;
        }

        date = parsed.ToDateTime(TimeOnly.MinValue);
        return true;
    }

    private static string DateInputOf(DateTime? date) => date is { } value ? $"{value:yyyy/MM/dd}" : string.Empty;

    private void RaiseCustomInputState()
    {
        OnPropertyChanged(nameof(IsCustomFromUnreadable));
        OnPropertyChanged(nameof(IsCustomToUnreadable));
        OnPropertyChanged(nameof(CustomFromHint));
        OnPropertyChanged(nameof(CustomToHint));
    }

    private void SetCustomFrom(DateTime? value)
    {
        RaiseCustomInputState();
        if (SetField(ref _customFrom, value, nameof(CustomFrom)) && IsCustom)
        {
            RecomputePeriod();
        }
    }

    private void SetCustomTo(DateTime? value)
    {
        RaiseCustomInputState();
        if (SetField(ref _customTo, value, nameof(CustomTo)) && IsCustom)
        {
            RecomputePeriod();
        }
    }

    /// <summary>
    /// 選んだ期間。全期間なら null（絞らない）。片方だけ選んだ「開始と終了」は、選んでいない端を開けておく
    /// </summary>
    public StatsDateRange? SelectedRange => _range.Kind switch
    {
        StatsRangeKind.LastMonths => StatsPeriods.LastMonths(_today, _range.Months, _latestDate),
        StatsRangeKind.ThisMonth => StatsPeriods.ThisMonth(_today),
        StatsRangeKind.LastMonth => StatsPeriods.LastMonth(_today),
        StatsRangeKind.ThisYear => StatsPeriods.Year(_today.Year),
        StatsRangeKind.LastYear => StatsPeriods.Year(_today.Year - 1),
        StatsRangeKind.PickYear => StatsPeriods.Year(_selectedYear),
        StatsRangeKind.Custom => StatsPeriods.Between(
            _customFrom is { } from ? DateOnly.FromDateTime(from) : DateOnly.MinValue,
            _customTo is { } to ? DateOnly.FromDateTime(to) : DateOnly.MaxValue),
        _ => null,
    };

    /// <summary>期間で変わる欄の見出しの横に出す、その欄が見ている期間（ユーザ判断：どの期間を見ているか分かるように）</summary>
    public string PeriodText => SelectedRange is { } range ? StatsPeriods.Label(range) : "全期間";

    /// <summary>
    /// 期間に入らなかった、日付の分からない商品の数。期間で変わる欄の全部に効くので、グラフの下ではなく期間の欄のそばに出す
    /// </summary>
    public string PeriodNote => IsAllTime || _narrowed is not { UndatedOwnedCount: > 0 } narrowed
        ? string.Empty
        : $"日付の分からない {narrowed.UndatedOwnedCount:N0} 件は、期間で変わる欄に入っていません。";

    public bool HasPeriodNote => PeriodNote.Length > 0;

    // タイルの2行目：期間の値（ユーザ判断：所持・支出・ショップ数は合計と期間の両方を常に出す）

    public string PeriodOwnedText => $"{PeriodText} {Period?.OwnedCount ?? 0:N0}";

    public string PeriodSpentText => $"{PeriodText} ¥{Period?.SpentYen ?? 0:N0}";

    public string PeriodGivenText => $"{PeriodText} ¥{Period?.GivenSpentYen ?? 0:N0}";

    public string PeriodGiftedText => $"{PeriodText} ¥{Period?.GiftedValueYen ?? 0:N0}";

    public string PeriodShopCountText => $"{PeriodText} {Period?.ShopCount ?? 0:N0}";

    public bool ShowsPeriodTiles => !IsAllTime;

    /// <summary>
    /// 期間を替えたら、期間で変わる欄だけを集計し直す。全商品は読み直さない（読み込みの時の控えを絞る）。
    /// 集計は裏で走らせ、続けて替えたら古い結果は捨てる
    /// </summary>
    private void RecomputePeriod()
    {
        // 読み込みの途中で替えられたら、数だけ進めて終わる（読み込みが済んだ所で版の違いを見て集計し直す）
        var version = ++_periodVersion;
        if (_source is not { } source)
        {
            return;
        }

        var range = SelectedRange;
        var useDetected = _services.Settings.UseDetectedVariationTargets;
        var scope = Scope;
        var token = _leaving.Token;
        Task.Run(() =>
        {
            if (range is not { } selected)
            {
                return ((StatsSnapshot?)null, (StatsNarrowed?)null);
            }

            var narrowed = StatsPeriods.Narrow(source.Dated, selected);
            return (StatsPeriods.Build(narrowed, source.Registry, source.UnresolvedCount, useDetected, scope), narrowed);
        }, token).ContinueWith(task =>
        {
            if (task.IsCompletedSuccessfully)
            {
                RunOnUiThread(() =>
                {
                    if (token.IsCancellationRequested || version != _periodVersion)
                    {
                        return;
                    }

                    (_period, _narrowed) = task.Result;
                    _period ??= _snapshot;
                    RebuildPeriodPanels();
                });
            }
        }, TaskScheduler.Default);
    }

    /// <summary>期間で変わる欄を組み直す</summary>
    private void RebuildPeriodPanels()
    {
        RebuildChart();
        RebuildShops();
        if (Period is not null)
        {
            RebuildPriceBuckets();
            Fill(CategorySpend, Period.CategorySpend.Select(b => (b.Label, b.SpentYen, $"¥{b.SpentYen:N0}")));
            RebuildUserTags();
            Fill(CategoryCounts, Period.CategoryCounts.Select(b => (b.Label, (long)b.ItemCount, $"{b.ItemCount} 件")));
        }

        foreach (var name in new[]
        {
            nameof(IsAllTime), nameof(PeriodText), nameof(PeriodNote), nameof(HasPeriodNote),
            nameof(PeriodOwnedText), nameof(PeriodSpentText), nameof(PeriodGivenText), nameof(PeriodGiftedText), nameof(PeriodShopCountText),
            nameof(ShowsPeriodTiles), nameof(UnpricedNote), nameof(HasUnpricedNote), nameof(GiftText), nameof(FreeText),
        })
        {
            OnPropertyChanged(name);
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetField(ref _isLoading, value))
            {
                OnPropertyChanged(nameof(HasData));
            }
        }
    }

    public bool HasData => !IsLoading && _snapshot is not null && _snapshot.OwnedCount > 0;

    /// <summary>1件も所持していないとき。集計するものが無いので誘導だけ出す。</summary>
    public bool IsEmpty => !IsLoading && (_snapshot is null || _snapshot.OwnedCount == 0);

    public ObservableCollection<SpendBarViewModel> Chart { get; } = [];

    public ObservableCollection<StatsRowViewModel> Avatars { get; } = [];

    public ObservableCollection<StatsRowViewModel> Shops { get; } = [];

    public ObservableCollection<StatsRowViewModel> Categories { get; } = [];

    public ObservableCollection<BacklogRowViewModel> Backlog { get; } = [];

    // ── 選んで足した項目 ──

    public ObservableCollection<StatsRowViewModel> PriceBuckets { get; } = [];

    public ObservableCollection<StatsRowViewModel> WishBuckets { get; } = [];

    public ObservableCollection<StatsRowViewModel> CategorySpend { get; } = [];

    public ObservableCollection<StatsRowViewModel> UserTagSpend { get; } = [];

    public ObservableCollection<StatsRowViewModel> CategoryCounts { get; } = [];

    public ObservableCollection<StatsRowViewModel> UserTagCounts { get; } = [];

    /// <summary>ユーザータグの欄に先に出す件数。小分類は大分類より数が多く、全部並べると縦に伸びるため（ユーザ判断）。</summary>
    internal const int UserTagCollapsedRows = 10;

    private bool _userTagsBySub;
    private bool _showAllUserTags;

    /// <summary>true なら小分類で数える（「大分類 / 小分類」の形）。</summary>
    public bool UserTagsBySub
    {
        get => _userTagsBySub;
        set
        {
            if (SetField(ref _userTagsBySub, value) && Period is not null)
            {
                OnPropertyChanged(nameof(UserTagsByTop));
                _showAllUserTags = false;
                RebuildUserTags();
            }
        }
    }

    public bool UserTagsByTop
    {
        get => !_userTagsBySub;
        set
        {
            if (value)
            {
                UserTagsBySub = false;
            }
        }
    }

    /// <summary>畳んでいる行があるか／広げているか。</summary>
    public bool HasMoreUserTags { get; private set; }

    /// <summary>ユーザータグの欄の下のボタンの文言（「残り n 件を表示」⇄「上位 10 件だけにする」）。</summary>
    public string UserTagsFoldText { get; private set; } = string.Empty;

    public RelayCommand ToggleUserTagsCommand => _toggleUserTags ??= new RelayCommand(() => ShowAllUserTags = !ShowAllUserTags);

    private RelayCommand? _toggleUserTags;

    /// <summary>
    /// 一覧の続きを出すボタンの文言。押した時に起きる事を書き、押すと同じ所で文言が入れ替わる（docs/spec/ui-terms.md）。
    /// 統計の欄は多い順に並ぶので、畳む側は「上位」と書く
    /// </summary>
    internal static string FoldText(bool showsAll, int rest, int shown)
        => showsAll ? $"上位 {shown} 件だけにする" : $"残り {Math.Max(0, rest):N0} 件を表示";

    public bool ShowAllUserTags
    {
        get => _showAllUserTags;
        set
        {
            if (SetField(ref _showAllUserTags, value) && Period is not null)
            {
                RebuildUserTags();
            }
        }
    }

    private void RebuildUserTags()
    {
        var period = Period!;
        var limit = _showAllUserTags ? int.MaxValue : UserTagCollapsedRows;
        var spend = _userTagsBySub ? period.UserTagSubSpend : period.UserTagSpend;
        var counts = _userTagsBySub ? period.UserTagSubCounts : period.UserTagCounts;

        Fill(UserTagSpend, spend.Take(limit).Select(b => (b.Label, b.SpentYen, $"¥{b.SpentYen:N0}")));
        // 「未設定」の行は最後に残す（畳んでも、付けていない商品の数は見える）
        var shown = counts.Where(b => !b.IsResidual).Take(limit).Concat(counts.Where(b => b.IsResidual));
        Fill(UserTagCounts, shown.Select(b => (b.Label, (long)b.ItemCount, $"{b.ItemCount} 件")));

        var rest = Math.Max(spend.Count, counts.Count(b => !b.IsResidual)) - UserTagCollapsedRows;
        UserTagsFoldText = FoldText(_showAllUserTags, rest, UserTagCollapsedRows);
        OnPropertyChanged(nameof(UserTagsFoldText));
        var hasMore = rest > 0;
        if (hasMore != HasMoreUserTags)
        {
            HasMoreUserTags = hasMore;
            OnPropertyChanged(nameof(HasMoreUserTags));
        }
    }


    public ObservableCollection<StatsRowViewModel> HeavyItems { get; } = [];

    public ObservableCollection<AttributeDistributionRowViewModel> AttributeDistributions { get; } = [];

    // ---- 見出しのタイル ----

    public string OwnedText => $"{_snapshot?.OwnedCount ?? 0:N0}";

    /// <summary>情報だけ持っていて所持していないものは集計に入らないので、その差を書いておく。</summary>
    public string OwnedSubText
    {
        get
        {
            if (_snapshot is null)
            {
                return string.Empty;
            }

            var unowned = _snapshot.KnownCount - _snapshot.OwnedCount;
            return unowned <= 0 ? string.Empty : $"ほかに情報だけ {unowned:N0} 件";
        }
    }

    public string SpentText => $"¥{_snapshot?.SpentYen ?? 0:N0}";

    /// <summary>
    /// 贈答があるときだけ「自分用の」と断る。
    /// 贈答が無い人に毎回この断りを見せても、何と区別しているのか分からない。
    /// </summary>
    public string SpentLabel => HasGiven ? "自分用の累計支出" : "累計支出";

    public string SpentSubText
    {
        get
        {
            if (_snapshot is null)
            {
                return string.Empty;
            }

            var parts = new List<string>();

            // 「ギフト」だけだと貰ったのか贈ったのか読めない。貰い物は自分が払っていない側
            if (_snapshot.GiftedCount > 0)
            {
                parts.Add($"貰った {_snapshot.GiftedCount} 件");
            }

            if (_snapshot.FreeCount > 0)
            {
                parts.Add($"無料 {_snapshot.FreeCount} 件");
            }

            return parts.Count == 0 ? string.Empty : $"{string.Join(" / ", parts)}は別枠";
        }
    }

    /// <summary>
    /// 贈答に使った額。
    ///
    /// 累計支出と分けるのは、統計の集計対象を「ファイルを持つitem」と決めてあるため。
    /// 贈った商品は手元にファイルが来ないので、そこから外れる。混ぜると集計対象の定義が壊れる。
    /// </summary>
    public string GivenText => $"¥{_snapshot?.GivenSpentYen ?? 0:N0}";

    /// <summary>件数ではなく回数。同じ商品を3人に贈れば3回。</summary>
    public string GivenSubText => $"贈った {_snapshot?.GivenCount ?? 0} 回";

    public bool HasGiven => _snapshot is { GivenCount: > 0 };

    /// <summary>
    /// ギフトで貰った額（定価の合計）。自分が払った額ではないので累計支出には混ぜず、別のタイルにする
    /// （貰った行の <c>Price</c> は定価）。
    /// </summary>
    public string GiftedText => $"¥{_snapshot?.GiftedValueYen ?? 0:N0}";

    public string GiftedSubText => $"貰った {_snapshot?.GiftedItemCount ?? 0} 件・定価の合計";

    public bool HasGifted => _snapshot is { GiftedItemCount: > 0 };

    /// <summary>贈答が無ければタイルは4枚。贈った・貰ったは、あるものだけ1枚ずつ足す（無い枠を空けておく意味がない）。</summary>
    public int TileColumns => 4 + (HasGiven ? 1 : 0) + (HasGifted ? 1 : 0);

    /// <summary>金額に入っていない分。総額を額面どおり受け取られないように必ず出す。</summary>
    public string UnpricedNote => Period is not { UnpricedItemCount: > 0 } period
        ? string.Empty
        : IsAllTime
            ? $"金額の記録が無い商品が {period.UnpricedItemCount:N0} 件あります。その分は総額に入っていません。"
            : $"この期間に、金額の記録が無い商品が {period.UnpricedItemCount:N0} 件あります。その分は期間の支出に入っていません。";

    public bool HasUnpricedNote => UnpricedNote.Length > 0;

    public string SizeText => Core.Models.DisplayText.Size(_snapshot?.PhysicalBytes ?? 0);

    public string SizeSubText => _snapshot is null || _snapshot.DuplicateBytes <= 0
        ? string.Empty
        : $"うち重複コピー {Core.Models.DisplayText.Size(_snapshot.DuplicateBytes)}";

    public string ShopCountText => $"{_snapshot?.ShopCount ?? 0:N0}";

    // ---- 重複ファイルの整理 ----

    /// <summary>
    /// 重複の一覧。空く量の大きい順。
    ///
    /// **合計だけでは触る場所が分からない**ので、組ごとに出す。
    /// </summary>
    /// <remarks>
    /// 集計1回につき1度だけ作る。読まれるたびに作り直すと、<see cref="HasDuplicates"/>・見出し・一覧の結び付けが
    /// それぞれ読むので、1回の表示で3回以上作り、一覧は毎回別の行（＝部品の作り直し）になる
    /// </remarks>
    public IReadOnlyList<DuplicateRowViewModel> Duplicates
    {
        get
        {
            if (!ReferenceEquals(_duplicatesOf, _snapshot))
            {
                _duplicatesOf = _snapshot;
                _duplicates = _snapshot?.Duplicates.Select(group => new DuplicateRowViewModel(group, _services.RevealInFolder, RemovePlaceAsync)).ToList() ?? [];
            }

            return _duplicates;
        }
    }

    private object? _duplicatesOf;
    private IReadOnlyList<DuplicateRowViewModel> _duplicates = [];

    public bool HasDuplicates => Duplicates.Count > 0;

    /// <summary>
    /// 重複の見出し。
    ///
    /// **無いことも言う。**黙って消すと、調べた結果ゼロだったのか
    /// 機能が無いのか分からない（メモが出ていないという指摘と同じ落とし穴）。
    /// </summary>
    public string DuplicateSummary => _snapshot is null
        ? string.Empty
        : HasDuplicates
            ? $"1つずつ残して他を消すと {Core.Models.DisplayText.Size(_snapshot.ReclaimableBytes)} 空きます"
            : "同じ中身を二重に持っているものはありません";

    // ---- 月別グラフの但し書き ----

    /// <summary>推定で埋めた日付がどれだけ混ざっているか。グラフの読み方が変わるので隠さない。</summary>
    public string ChartNote
    {
        get
        {
            if (_snapshot is null || Period is not { } period)
            {
                return string.Empty;
            }

            var parts = new List<string>();

            if (period.FallbackDatedCount > 0)
            {
                parts.Add($"{period.FallbackDatedCount:N0} 件は入手日が未入力で、ファイルの日付で代えています");
            }

            // 期間を選んでいる間は、日付の分からない商品は期間の欄のそば（PeriodNote）で断る。グラフだけの話ではないので
            if (IsAllTime && _snapshot.UndatedCount > 0)
            {
                parts.Add($"日付の分からない {_snapshot.UndatedCount:N0} 件（¥{_snapshot.UndatedSpentYen:N0}）は含めていません");
            }

            // 棒の区切りを選んだ時だけ断る。自動の年は、期間を長く取った時の今までどおりの見え方
            if (_services.StatsPanels.ChartUnit != StatsChartUnit.Auto && _snapshot.Months.Count > 0)
            {
                var range = ChartRange(_snapshot, SelectedRange, _today);
                var unit = StatsPeriods.Resolve(_services.StatsPanels.ChartUnit, range);
                if (unit != _services.StatsPanels.ChartUnit)
                {
                    parts.Add($"期間が長いので、{(unit == StatsChartUnit.Quarter ? "四半期" : "年")}ごとに並べています");
                }

                // 全期間の端は最初に買った月と今月で閉じただけで、外に数えていない購入は無い
                if (SelectedRange is not null && StatsPeriods.CutsBars(range, unit))
                {
                    parts.Add("端の棒は、選んだ期間に入る分だけの額です");
                }
            }

            return string.Join("。", parts);
        }
    }

    // ---- 棒の区切り ----

    public bool ChartUnitAuto
    {
        get => _services.StatsPanels.ChartUnit == StatsChartUnit.Auto;
        set => SetChartUnit(value, StatsChartUnit.Auto);
    }

    public bool ChartUnitMonth
    {
        get => _services.StatsPanels.ChartUnit == StatsChartUnit.Month;
        set => SetChartUnit(value, StatsChartUnit.Month);
    }

    public bool ChartUnitQuarter
    {
        get => _services.StatsPanels.ChartUnit == StatsChartUnit.Quarter;
        set => SetChartUnit(value, StatsChartUnit.Quarter);
    }

    public bool ChartUnitYear
    {
        get => _services.StatsPanels.ChartUnit == StatsChartUnit.Year;
        set => SetChartUnit(value, StatsChartUnit.Year);
    }

    private void SetChartUnit(bool chosen, StatsChartUnit unit)
    {
        // 選ばれた側だけを見る（つながったボタンは外れた側にも false が来る）
        if (!chosen || _services.StatsPanels.ChartUnit == unit)
        {
            return;
        }

        _services.StatsPanels.ChartUnit = unit;
        RebuildChart();
        OnPropertyChanged(nameof(ChartUnitAuto));
        OnPropertyChanged(nameof(ChartUnitMonth));
        OnPropertyChanged(nameof(ChartUnitQuarter));
        OnPropertyChanged(nameof(ChartUnitYear));
    }

    /// <summary>目盛りの字が隣と重ならない最小の幅。月は「09」、四半期は「10-12」が入る。月は、右端の棒の金額（¥34.2k）が枠の外で切れない幅まで取る</summary>
    private const double MonthBarMinWidth = 30;

    private const double WideBarMinWidth = 40;

    /// <summary>棒の並びの最小の幅。窓がこれより狭ければ横に流す</summary>
    public double ChartMinWidth { get; private set; }

    public bool PriceStepStandard
    {
        get => _services.StatsPanels.PriceStep == 0;
        set => SetPriceStep(value, 0);
    }

    public bool PriceStep500
    {
        get => _services.StatsPanels.PriceStep == 500;
        set => SetPriceStep(value, 500);
    }

    public bool PriceStep1000
    {
        get => _services.StatsPanels.PriceStep == 1000;
        set => SetPriceStep(value, 1000);
    }

    public bool HasPriceBuckets => PriceBuckets.Count > 0;

    private void SetPriceStep(bool chosen, int step)
    {
        if (!chosen || _services.StatsPanels.PriceStep == step)
        {
            return;
        }

        _services.StatsPanels.PriceStep = step;
        RebuildPriceBuckets();
        OnPropertyChanged(nameof(PriceStepStandard));
        OnPropertyChanged(nameof(PriceStep500));
        OnPropertyChanged(nameof(PriceStep1000));
    }

    private void RebuildPriceBuckets()
    {
        if (Period is not { } period)
        {
            return;
        }

        var step = _services.StatsPanels.PriceStep;
        var buckets = step == 0 ? period.PriceBuckets : StatsExtras.PriceBucketsBy(period.ItemPrices, step);
        Fill(PriceBuckets, buckets.Select(b => (b.Label, (long)b.Count, $"{b.Count} 件")));
        OnPropertyChanged(nameof(HasPriceBuckets));
    }

    public bool HasChartNote => ChartNote.Length > 0;

    public bool HasChart => Chart.Count > 0;

    public string AxisTopText { get; private set; } = string.Empty;

    public string AxisMidText { get; private set; } = string.Empty;

    /// <summary>アバターの紐付けがまだ無いとき。数字ではなく次にやることを出す。</summary>
    public bool HasAvatars => Avatars.Count > 0;

    /// <summary>行が無い時の文。持っているアバターだけの時は、見つからない理由が違う</summary>
    public string AvatarsEmptyText => _ownedAvatarsOnly
        ? "持っているアバターがまだ分かっていません。アバターの管理から検出できます。"
        : "対応アバターがまだ1件も紐付いていません。商品ページか編集画面で対応アバターを入れると、ここに集計が表示されます。";

    public bool HasBacklog => Backlog.Count > 0;

    /// <summary>
    /// 今の集計を取り消して、全商品から読み直す（上の帯の ↺。ユーザ案）。
    /// 集計は画面を作った時に1回だけなので、取り込みや編集の後に見るには別の画面へ行って戻るしか無かった。
    /// 期間・開いている欄はそのまま
    /// </summary>
    public RelayCommand RefreshCommand => _refreshCommand ??= new RelayCommand(() =>
    {
        IsLoading = true;
        LoadAsync().Forget();
    });

    private RelayCommand? _refreshCommand;

    /// <summary>読み込み中の取り消し。読み直しで前の読み込みを止める（画面を離れた時の <see cref="_leaving"/> とつなぐ）。</summary>
    private CancellationTokenSource? _loadCts;

    private async Task LoadAsync(StatsSource? reuse = null)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_leaving.Token);
        Interlocked.Exchange(ref _loadCts, cts)?.Cancel();

        // 読めなかったときも「読み込み中」を下ろす。成功した道でしか下ろしていなかったので、
        // 壊れた商品が1件あるだけで画面が空のまま戻らなかった（失敗そのものはログに残る）
        try
        {
            await LoadCoreAsync(cts.Token, reuse);
        }
        finally
        {
            // 読み直しで取り消された読み込みは下ろさない（新しい読み込みの「集計しています…」を消してしまう）
            if (ReferenceEquals(_loadCts, cts))
            {
                RunOnUiThread(() => IsLoading = false);
            }
        }
    }

    private async Task LoadCoreAsync(CancellationToken token, StatsSource? reuse = null)
    {
        // アバターの欄は検索と同じ設定で、持っていないバリエーションの分を外す
        var useDetected = _services.Settings.UseDetectedVariationTargets;
        var scope = Scope;
        // 全商品は1回だけ読み、期間を替えるたびには読み直さない。期間の集計も読み込みと同じ裏で済ませる
        var range = SelectedRange;
        var option = _range;
        var version = _periodVersion;
        var (source, snapshot, period, narrowed, latest) = await Task.Run(async () =>
        {
            var source = reuse ?? await _services.Stats.LoadSourceAsync(token);
            var snapshot = StatsService.Build(source.Items, source.Registry, source.UnresolvedCount, useDetected, scope);
            var latest = source.Dated.SelectMany(item => item.Purchases.Select(row => row.Date).Append(item.ItemDate)).Max();

            // 直近 n ヶ月の右端は先の日付の購入まで伸ばすので、最後の日付が分かってから期間を決め直す
            var selected = range is null ? null : (StatsDateRange?)(option.Kind == StatsRangeKind.LastMonths
                ? StatsPeriods.LastMonths(_today, option.Months, latest)
                : range);
            if (selected is not { } chosen)
            {
                return (source, snapshot, snapshot, (StatsNarrowed?)null, latest);
            }

            var narrowed = StatsPeriods.Narrow(source.Dated, chosen);
            return (source, snapshot, StatsPeriods.Build(narrowed, source.Registry, source.UnresolvedCount, useDetected, scope), narrowed, latest);
        }, token);

        RunOnUiThread(() =>
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            _source = source;
            _snapshot = snapshot;
            _period = period;
            _narrowed = narrowed;
            _latestDate = latest;
            Years = snapshot.Years.Select(year => int.Parse(year.Key, System.Globalization.CultureInfo.InvariantCulture))
                .Append(_today.Year).Distinct().OrderByDescending(year => year).ToList();
            OnPropertyChanged(nameof(Years));
            IsLoading = false;

            RebuildPanels();
            RebuildPeriodPanels();

            // 読み込みの間に期間を替えられていたら、今の期間で集計し直す（読み込みは始めた時の期間で数えている）
            if (version != _periodVersion)
            {
                RecomputePeriod();
            }

            foreach (var name in new[]
            {
                nameof(OwnedText), nameof(OwnedSubText), nameof(SpentText), nameof(SpentSubText),
                nameof(SpentLabel), nameof(GivenText), nameof(GivenSubText), nameof(HasGiven),
                nameof(GiftedText), nameof(GiftedSubText), nameof(HasGifted),
                nameof(TileColumns),
                nameof(UnpricedNote), nameof(HasUnpricedNote), nameof(SizeText), nameof(SizeSubText),
                nameof(Duplicates), nameof(HasDuplicates), nameof(DuplicateSummary),
                nameof(ShopCountText), nameof(HasData), nameof(IsEmpty),
            })
            {
                OnPropertyChanged(name);
            }
        });
    }

    /// <summary>
    /// 月別（または年別）の棒を作り直す。
    /// 期間で切っても軸の目盛りは切った後の山に合わせる（見えていない月に合わせると棒が潰れる）。
    /// </summary>
    private void RebuildChart()
    {
        Chart.Clear();

        if (_snapshot is null || Period is not { } period0)
        {
            return;
        }

        // 日付の分かる購入が1件も無ければ、0円の目盛りだけ並べても読む物が無いので、今までどおりグラフごと出さない
        List<(StatsPeriod Period, string Year, string Full)> source = [];
        if (_snapshot.Months.Count > 0)
        {
            var range = ChartRange(_snapshot, SelectedRange, _today);
            var unit = StatsPeriods.Resolve(_services.StatsPanels.ChartUnit, range);
            source = ChartBars(period0, range, unit);

            // 自動は今までどおり窓の幅に詰める（24本までと決めてある）
            ChartMinWidth = ChartUnitAuto ? 0 : source.Count * (unit == StatsChartUnit.Month ? MonthBarMinWidth : WideBarMinWidth);
        }

        var peak = source.Count == 0 ? 0 : source.Max(bar => bar.Period.SpentYen);
        var scale = RoundUpAxis(peak);

        AxisTopText = $"¥{Core.Models.DisplayText.ShortYen(scale, ShortYenInKanji)}";
        AxisMidText = $"¥{Core.Models.DisplayText.ShortYen(scale / 2, ShortYenInKanji)}";

        for (var index = 0; index < source.Count; index++)
        {
            var (period, year, full) = source[index];
            var isPeak = peak > 0 && period.SpentYen == peak;
            var isLast = index == source.Count - 1;

            Chart.Add(new SpendBarViewModel
            {
                Label = period.Label,
                YearLabel = year,
                FullLabel = full,
                SpentYen = period.SpentYen,
                ItemCount = period.ItemCount,
                BarHeight = scale == 0 ? 0 : period.SpentYen / (double)scale * SpendBarViewModel.ChartHeight,
                ValueLabel = (isPeak || isLast) && period.SpentYen > 0 ? $"¥{Core.Models.DisplayText.ShortYen(period.SpentYen, ShortYenInKanji)}" : string.Empty,
                IsPeak = isPeak,
            });
        }

        OnPropertyChanged(nameof(ChartMinWidth));
        OnPropertyChanged(nameof(HasChart));
        OnPropertyChanged(nameof(ChartNote));
        OnPropertyChanged(nameof(HasChartNote));
        OnPropertyChanged(nameof(AxisTopText));
        OnPropertyChanged(nameof(AxisMidText));
    }

    /// <summary>
    /// グラフに並べる範囲。選んだ期間のうち開いた端（全期間・片方だけ選んだ「開始と終了」）は、
    /// 最初に買った月と、今月（先の日付の購入があればその月）で閉じる。開いたままだと西暦1年から棒を並べてしまう
    /// </summary>
    internal static StatsDateRange ChartRange(StatsSnapshot all, StatsDateRange? selected, DateOnly today)
    {
        var first = ParseMonth(all.Months[0].Key);
        var lastMonth = ParseMonth(all.Months[^1].Key);
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var end = (lastMonth > thisMonth ? lastMonth : thisMonth).AddMonths(1).AddDays(-1);

        var from = selected?.From ?? DateOnly.MinValue;
        var to = selected?.To ?? DateOnly.MaxValue;
        return new StatsDateRange(from == DateOnly.MinValue ? first : from, to == DateOnly.MaxValue ? end : to);
    }

    private static DateOnly ParseMonth(string key)
        => new(int.Parse(key[..4], System.Globalization.CultureInfo.InvariantCulture), int.Parse(key[5..], System.Globalization.CultureInfo.InvariantCulture), 1);

    /// <summary>
    /// 期間の月・四半期・年を、買っていない所も0円として並べる。
    ///
    /// 集計は「最初に買った月から最後に買った月まで」しか持たないので、そこから切るだけだと、
    /// 12ヶ月を選んでいても買った月が1つなら棒が1本だけ浮き、どの時期なのかも読めない。
    /// 期間の目盛りは常に全部出す。棒の値は期間で絞った集計から取るので、年の途中で切った期間でも外の月は混ざらない。
    ///
    /// 軸の月は「09」だけでは年が分からないので、左端と1月（四半期は1〜3月）の下に年を添える。全部に年を付けると、
    /// 24ヶ月のとき狭い窓で目盛りの文字が重なる
    /// </summary>
    internal static List<(StatsPeriod Period, string Year, string Full)> ChartBars(
        StatsSnapshot period, StatsDateRange range, StatsChartUnit unit)
    {
        var result = new List<(StatsPeriod, string, string)>();
        if (unit == StatsChartUnit.Quarter)
        {
            var byQuarter = period.Quarters.ToDictionary(quarter => quarter.Key, StringComparer.Ordinal);
            for (var cursor = StatsPeriods.QuarterStart(range.From); cursor <= range.To; cursor = cursor.AddMonths(3))
            {
                var key = StatsPeriods.QuarterKey(cursor);
                var bar = byQuarter.TryGetValue(key, out var found)
                    ? found
                    : new StatsPeriod { Key = key, Label = StatsPeriods.QuarterLabel(key), SpentYen = 0, ItemCount = 0 };
                var year = result.Count == 0 || cursor.Month == 1 ? $"{cursor.Year}" : string.Empty;
                result.Add((bar, year, $"{cursor.Year}年{cursor.Month}〜{cursor.Month + 2}月"));
            }

            return result;
        }

        if (unit == StatsChartUnit.Month)
        {
            var byKey = period.Months.ToDictionary(month => month.Key, StringComparer.Ordinal);
            for (var cursor = new DateOnly(range.From.Year, range.From.Month, 1); cursor <= range.To; cursor = cursor.AddMonths(1))
            {
                var key = $"{cursor.Year:D4}-{cursor.Month:D2}";
                var bar = byKey.TryGetValue(key, out var found)
                    ? found
                    : new StatsPeriod { Key = key, Label = $"{cursor.Month:D2}", SpentYen = 0, ItemCount = 0 };
                var year = result.Count == 0 || cursor.Month == 1 ? $"{cursor.Year}" : string.Empty;
                result.Add((bar, year, $"{cursor.Year}年{cursor.Month}月"));
            }

            return result;
        }

        var byYear = period.Years.ToDictionary(year => year.Key, StringComparer.Ordinal);
        for (var year = range.From.Year; year <= range.To.Year; year++)
        {
            var key = $"{year:D4}";
            var bar = byYear.TryGetValue(key, out var found)
                ? found
                : new StatsPeriod { Key = key, Label = key, SpentYen = 0, ItemCount = 0 };
            result.Add((bar, string.Empty, $"{year}年"));
        }

        return result;
    }

    private void RebuildPanels()
    {
        if (_snapshot is null)
        {
            return;
        }

        RebuildAvatars();
        RebuildShops();

        Categories.Clear();
        var categoryMax = _snapshot.Categories.Count == 0 ? 0 : _snapshot.Categories.Max(bar => bar.Bytes);
        foreach (var bar in _snapshot.Categories.Take(8))
        {
            var category = bar.Key;
            Categories.Add(new StatsRowViewModel
            {
                Label = bar.Label,
                ValueText = Core.Models.DisplayText.Size(bar.Bytes),
                SubText = $"{bar.ItemCount} 件",
                Ratio = categoryMax == 0 ? 0 : bar.Bytes / (double)categoryMax,
                OpenCommand = new RelayCommand(() => ShowCategory(category)),
                Tooltip = "このカテゴリの商品を検索画面で開きます。",
            });
        }

        RebuildBacklog();
        RebuildExtras();

        OnPropertyChanged(nameof(HasAvatars));
        OnPropertyChanged(nameof(HasBacklog));
    }

    /// <summary>
    /// 持っているアバターだけを出すか（ユーザ判断）。前の「所有アバターに着られるもの」の欄をこの欄に合わせた。
    /// 画面を出ると戻る（既定は全アバター）。「対応アバター未設定」の行は、全アバターの時だけ出す
    /// </summary>
    public bool OwnedAvatarsOnly
    {
        get => _ownedAvatarsOnly;
        set
        {
            if (SetField(ref _ownedAvatarsOnly, value))
            {
                _showAllAvatars = false;
                OnPropertyChanged(nameof(ShowAllAvatars));
                RebuildAvatars();
                OnPropertyChanged(nameof(HasAvatars));
                OnPropertyChanged(nameof(AvatarsEmptyText));
            }
        }
    }

    private bool _ownedAvatarsOnly;

    /// <summary>
    /// アバター別の所持数に先に出す行数。登録簿の全アバター（数百）の行を仮想化なしで作ると、統計を開くたびに約1.4秒固まった
    /// （2,000件・登録簿 812件）。上位だけなら行を作る時間は行数に比例して減る
    /// </summary>
    internal const int AvatarCollapsedRows = 20;

    /// <summary>畳んでいる行があるか。</summary>
    public bool HasMoreAvatars { get; private set; }

    /// <summary>アバター別の所持数の下のボタンの文言。</summary>
    public string AvatarsFoldText { get; private set; } = string.Empty;

    public RelayCommand ToggleAvatarsCommand => _toggleAvatars ??= new RelayCommand(() => ShowAllAvatars = !ShowAllAvatars);

    private RelayCommand? _toggleAvatars;

    public bool ShowAllAvatars
    {
        get => _showAllAvatars;
        set
        {
            if (SetField(ref _showAllAvatars, value))
            {
                RebuildAvatars();
            }
        }
    }

    private bool _showAllAvatars;

    /// <summary>
    /// アバター別の所持数の行を組む。数は「直接 + 素体経由」で、持っているアバターには印を付ける。
    /// 持っているのに対応する商品が0のアバターも出す（前の「着られるもの」の欄がそうだった）。
    /// 行を押すと、そのアバターに対応する商品の検索へ（素体経由も含める。数に素体経由を含めているのと合わせる）
    /// </summary>
    internal void RebuildAvatars()
    {
        Avatars.Clear();
        if (_snapshot is null)
        {
            return;
        }

        // アバターの管理に並ぶ物（アバターの判定か「アバターとして扱わない」にした物。AvatarService.LoadAsync の絞りと同じ）だけ移れる
        var inManager = _services.CachedAvatars.Load().Entries
            .Where(entry => Core.Services.AvatarService.IsAvatar(entry) || entry.AvatarOverride == false)
            .Select(entry => entry.ItemId)
            .ToHashSet(StringComparer.Ordinal);
        var rows = AvatarRows(
            _snapshot, _ownedAvatarsOnly, ShowAvatar, ShowUnspecifiedAvatar, id => _main.ShowAvatarAt(id, null), inManager.Contains);
        var limit = _showAllAvatars ? int.MaxValue : AvatarCollapsedRows;
        // 「未設定」の行は最後に残す（畳んでも、指定の無い商品の数は見える）
        foreach (var row in rows.Where(row => !row.IsResidual).Take(limit).Concat(rows.Where(row => row.IsResidual)))
        {
            Avatars.Add(row);
        }

        var rest = rows.Count(row => !row.IsResidual) - AvatarCollapsedRows;
        AvatarsFoldText = FoldText(_showAllAvatars, rest, AvatarCollapsedRows);
        OnPropertyChanged(nameof(AvatarsFoldText));
        var hasMore = rest > 0;
        if (hasMore != HasMoreAvatars)
        {
            HasMoreAvatars = hasMore;
            OnPropertyChanged(nameof(HasMoreAvatars));
        }
    }

    /// <summary>行の組み立て（画面から切り離してあるので試験から直に呼べる）。</summary>
    internal static List<StatsRowViewModel> AvatarRows(
        StatsSnapshot snapshot, bool ownedOnly, Action<string, string> showAvatar, Action showUnspecified,
        Action<string>? openInManager = null, Func<string, bool>? canOpenInManager = null)
    {
        var result = new List<StatsRowViewModel>();
        var owned = snapshot.Wearables.ToDictionary(w => w.AvatarItemId, StringComparer.Ordinal);
        var rows = new List<(string Key, string Label, int Total, int Direct, bool IsOwned)>();
        foreach (var bar in snapshot.Avatars.Where(bar => !bar.IsResidual))
        {
            var isOwned = owned.ContainsKey(bar.Key);
            if (!ownedOnly || isOwned)
            {
                rows.Add((bar.Key, bar.Label, bar.ItemCount, bar.DirectCount, isOwned));
            }
        }

        var shown = rows.Select(row => row.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var wearable in snapshot.Wearables.Where(w => !shown.Contains(w.AvatarItemId)))
        {
            rows.Add((wearable.AvatarItemId, wearable.Name, wearable.Total, wearable.DirectCount, true));
        }

        rows = rows.OrderByDescending(row => row.Total).ThenBy(row => row.Label, StringComparer.CurrentCulture).ToList();

        // 未設定は商品の数（アバターの数ではない）なので、棒の長さの基準には入れない
        var residual = snapshot.Avatars.FirstOrDefault(bar => bar.IsResidual);
        var max = rows.Count == 0 ? 0 : rows.Max(row => row.Total);
        foreach (var row in rows)
        {
            var key = row.Key;
            var name = row.Label;
            var via = row.Total - row.Direct;
            result.Add(new StatsRowViewModel
            {
                Label = row.Label,
                ValueText = via > 0 ? $"{row.Direct:N0} + 素体経由 {via:N0}" : $"{row.Total:N0}",
                Ratio = max == 0 ? 0 : row.Total / (double)max,
                Badge = row.IsOwned ? "持っている" : string.Empty,
                OpenCommand = new RelayCommand(() => showAvatar(key, name)),
                OpenInManagerCommand = openInManager is null
                    ? null
                    : new RelayCommand(() => openInManager(key), () => canOpenInManager?.Invoke(key) ?? true),
                Tooltip = row.IsOwned ? "持っているアバターです。対応する商品を検索画面で開きます。" : "このアバターに対応する商品を検索画面で開きます。",
            });
        }

        if (residual is not null && !ownedOnly && rows.Count > 0)
        {
            result.Add(new StatsRowViewModel
            {
                Label = residual.Label,
                ValueText = $"{residual.ItemCount:N0}",
                Ratio = max == 0 ? 0 : Math.Min(1, residual.ItemCount / (double)max),
                IsResidual = true,
                OpenCommand = new RelayCommand(showUnspecified),
                Tooltip = "対応アバターの指定が無い商品を検索画面で開きます。",
            });
        }

        return result;
    }

    /// <summary>
    /// 同じ中身のファイルの1か所を、確かめの窓を出してからごみ箱へ送る（ユーザ判断：設定の画面の削除と同じ確かめ方。既定はやめる）。
    /// 送る直前に Core が、同じ中身のほかのファイルが今も在るかを確かめ直す（この一覧は集計した時の写し）。
    /// 送れたら記録の場所を見回り、集計を読み直す
    /// </summary>
    internal async Task RemovePlaceAsync(DuplicateGroup group, DuplicatePlace place)
    {
        // zip と展開したフォルダの組は、zip だけを送る（展開したフォルダには触らない。ユーザ判断）
        var isArchive = group.Kind == DuplicateKind.ArchiveAndUnpacked;
        if (!isArchive && group.Hash is null)
        {
            return;
        }

        var hash = group.Hash ?? string.Empty;
        var others = group.Places.Where(other => !string.Equals(other.Path, place.Path, StringComparison.OrdinalIgnoreCase)).ToList();
        var text = isArchive
            ? $"このzipをごみ箱へ移します。\n\n{place.Path}\n（{Core.Models.DisplayText.Size(group.ArchiveBytes)}）\n\n展開したフォルダはそのまま残ります。ごみ箱を空にするまでは元に戻せます。"
            : $"このファイルをごみ箱へ移します。\n\n{place.Path}\n（{Core.Models.DisplayText.Size(group.UnitBytes)}）\n\n"
                + $"同じ中身のファイルは、ほかの {others.Count} 箇所に残ります。ごみ箱を空にするまでは元に戻せます。";

        // 商品をまたぐ組で、この商品に同じ中身の場所がほかに無いときは、移すとその商品のファイルが見つからなくなる
        if (!isArchive && group.CrossesItems && group.Places.Count(other => other.ItemId == place.ItemId) == 1)
        {
            text += $"\n\n商品「{place.ItemName}」にはほかの場所が無いので、移すとこの商品のファイルが見つからなくなります。";
        }

        var answer = Services.Notice.Show(
            text, "ごみ箱へ移す", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel, labels: new(Yes: "ごみ箱へ移す"));
        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        Core.Commands.UiCommand command = isArchive
            ? new Core.Commands.UiCommand.RemoveArchiveOfUnpacked(place.ItemId, place.Path)
            : new Core.Commands.UiCommand.RemoveDuplicatePlace(hash, place.Path);
        var result = await _services.Commands.ExecuteAsync(command);
        if (result is Core.Commands.CommandResult.DuplicatePlaceRemoved { Result: { } removal })
        {
            if (!removal.Removed)
            {
                Services.Notice.Show(removal.Reason ?? "移せませんでした。", "ごみ箱へ移す", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else if (removal.ChangedItemIds is { Count: > 0 } changed)
            {
                await _main.NoteSweptItemsAsync(changed);
            }
        }
        else if (result is Core.Commands.CommandResult.Failed failed)
        {
            Services.Notice.Show(failed.Message, "ごみ箱へ移す", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        // 送れなかった時も読み直す（確かめ直しで、集計の写しが古かったと分かったかもしれない）
        RefreshCommand.Execute(null);
    }

    private void ShowAvatar(string avatarItemId, string name)
    {
        _main.Search.ShowOnlyAvatar(avatarItemId, name, includeViaBase: true);
        _main.ShowSearch();
    }

    private void ShowUnspecifiedAvatar()
    {
        _main.Search.ShowOnlyUnspecifiedAvatar();
        _main.ShowSearch();
    }

    /// <summary>選んで足した項目を組み立てる。</summary>
    private void RebuildExtras()
    {
        if (_snapshot is null)
        {
            return;
        }

        RebuildPriceBuckets();
        Fill(WishBuckets, _snapshot.WishBuckets.Select(b => (b.Label, (long)b.Count, $"{b.Count} 件")));
        Fill(CategorySpend, Period!.CategorySpend.Select(b => (b.Label, b.SpentYen, $"¥{b.SpentYen:N0}")));
        RebuildUserTags();
        Fill(CategoryCounts, Period!.CategoryCounts.Select(b => (b.Label, (long)b.ItemCount, $"{b.ItemCount} 件")));
        Fill(HeavyItems, _snapshot.HeavyItems.Select(b => (b.Name, b.Bytes, Core.Models.DisplayText.Size(b.Bytes))));

        RebuildAttributeDistributions();

        foreach (var name in new[]
        {
            nameof(HasAttributeDistributions), nameof(GiftText), nameof(FreeText),
            nameof(RepeatText), nameof(EndOfSaleText), nameof(UnsortedText), nameof(HiddenText),
            nameof(HasLocalOnly), nameof(LocalOnlyText),
            nameof(UserTagSpendNote),
        })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>棒の長さは最大値を1とした比で持つ。</summary>
    private static void Fill(
        ObservableCollection<StatsRowViewModel> into,
        IEnumerable<(string Label, long Value, string Text)> rows)
    {
        var list = rows.ToList();
        var peak = list.Count == 0 ? 0 : list.Max(row => row.Value);

        into.Clear();
        foreach (var row in list)
        {
            into.Add(new StatsRowViewModel
            {
                Label = row.Label,
                ValueText = row.Text,
                Ratio = peak == 0 ? 0 : row.Value / (double)peak,
            });
        }
    }

    /// <summary>
    /// ショップの欄に出す上位の数。支出順・商品数順で共通の数（多い方の10にそろえてある）。
    /// 全部は出さない：ショップの数だけ縦に伸び、全部を見るならナビの「ショップ」がある
    /// </summary>
    public const int ShopRows = 10;

    public bool ShopOrderSpent
    {
        get => _services.StatsPanels.ShopOrder == StatsShopOrder.Spent;
        set => SetShopOrder(value, StatsShopOrder.Spent);
    }

    public bool ShopOrderCount
    {
        get => _services.StatsPanels.ShopOrder == StatsShopOrder.Count;
        set => SetShopOrder(value, StatsShopOrder.Count);
    }

    public bool ShopOrderWish
    {
        get => _services.StatsPanels.ShopOrder == StatsShopOrder.Wish;
        set => SetShopOrder(value, StatsShopOrder.Wish);
    }

    private void SetShopOrder(bool chosen, StatsShopOrder order)
    {
        if (!chosen || _services.StatsPanels.ShopOrder == order)
        {
            return;
        }

        _services.StatsPanels.ShopOrder = order;
        RebuildShops();
        OnPropertyChanged(nameof(ShopOrderSpent));
        OnPropertyChanged(nameof(ShopOrderCount));
        OnPropertyChanged(nameof(ShopOrderWish));
    }

    /// <summary>
    /// ショップの欄。選んだ物の順に上位 <see cref="ShopRows"/> 件。右端は選んだ値、その後ろにほかの1つを小さく添える。
    /// 行はどれもショップの画面へ
    /// </summary>
    private void RebuildShops()
    {
        Shops.Clear();
        if (Period is null)
        {
            return;
        }

        var order = _services.StatsPanels.ShopOrder;
        long ValueOf(StatsSpendBar bar) => order switch
        {
            StatsShopOrder.Count => bar.ItemCount,
            StatsShopOrder.Wish => bar.WishCount,
            _ => bar.SpentYen,
        };

        var rows = StatsExtras.SortShops(Period!.Shops, order).Take(ShopRows).ToList();
        var max = rows.Count == 0 ? 0 : rows.Max(ValueOf);
        foreach (var bar in rows)
        {
            var subdomain = bar.Key;
            Shops.Add(new StatsRowViewModel
            {
                Label = bar.Label,
                ValueText = order switch
                {
                    StatsShopOrder.Count => $"{bar.ItemCount:N0} 件",
                    StatsShopOrder.Wish => $"スキ {bar.WishCount:N0}",
                    _ => $"¥{bar.SpentYen:N0}",
                },
                SubText = order == StatsShopOrder.Spent ? $"{bar.ItemCount} 件" : $"¥{bar.SpentYen:N0}",
                Ratio = max == 0 ? 0 : ValueOf(bar) / (double)max,
                OpenCommand = new RelayCommand(() => _main.ShowShopAsync(subdomain).Forget()),
                Tooltip = "このショップの画面を開きます。",
            });
        }
    }

    /// <summary>
    /// 属性の分布の区切りの幅（5・10・20）。全部の属性に同じ幅を当てる。
    /// アプリを閉じるまで覚える（統計は開くたびに作り直すので、起動の間ずっと居る <see cref="Services.StatsPanels"/> に持つ）
    /// </summary>
    private int AttributeBarWidthCore
    {
        get => _services.StatsPanels.AttributeBarWidth;
        set => _services.StatsPanels.AttributeBarWidth = value;
    }

    public bool AttributeWidth5
    {
        get => AttributeBarWidthCore == 5;
        set => SetAttributeBarWidth(value, 5);
    }

    public bool AttributeWidth10
    {
        get => AttributeBarWidthCore == 10;
        set => SetAttributeBarWidth(value, 10);
    }

    public bool AttributeWidth20
    {
        get => AttributeBarWidthCore == 20;
        set => SetAttributeBarWidth(value, 20);
    }

    public int AttributeBarWidth => AttributeBarWidthCore;

    private void SetAttributeBarWidth(bool chosen, int width)
    {
        // 選ばれた側だけを見る（つながったボタンは外れた側にも false が来る）
        if (!chosen || AttributeBarWidthCore == width)
        {
            return;
        }

        AttributeBarWidthCore = width;
        RebuildAttributeDistributions();
        OnPropertyChanged(nameof(AttributeWidth5));
        OnPropertyChanged(nameof(AttributeWidth10));
        OnPropertyChanged(nameof(AttributeWidth20));
        OnPropertyChanged(nameof(AttributeBarWidth));
    }

    private void RebuildAttributeDistributions()
    {
        AttributeDistributions.Clear();
        foreach (var distribution in _snapshot?.AttributeDistributions ?? [])
        {
            AttributeDistributions.Add(new AttributeDistributionRowViewModel(distribution, AttributeBarWidthCore));
        }
    }

    public bool HasAttributeDistributions => AttributeDistributions.Count > 0;

    public string GiftText => Period is not { } period
        ? string.Empty
        : $"{period.GiftedItemCount} 件・定価で ¥{period.GiftedValueYen:N0}";

    public string FreeText => Period is not { } period
        ? string.Empty
        : $"{period.FreeItemCount} 件" + (period.OwnedCount == 0
            ? string.Empty
            : $"・所持の {period.FreeItemCount * 100.0 / period.OwnedCount:0.#}%");

    public string RepeatText => _snapshot is null
        ? string.Empty
        : $"1点だけ {_snapshot.ShopsBoughtOnce} 店 / 2点以上 {_snapshot.ShopsBoughtMany} 店";

    public string EndOfSaleText => _snapshot is null
        ? string.Empty
        : $"販売終了 {_snapshot.EndOfSaleCount} 件（¥{_snapshot.EndOfSaleSpentYen:N0}）／売り切れ {_snapshot.SoldOutCount} 件";

    /// <summary>
    /// BOOTHに無い商品として登録したもの。0件なら行ごと出さない。
    ///
    /// 販売終了と別の行にするのは金額の意味が違うため——
    /// あちらはBOOTHの価格を観測できていた商品で、こちらは自分で入れた額しかない。
    /// </summary>
    public bool HasLocalOnly => _snapshot is { LocalOnlyCount: > 0 };

    public string LocalOnlyText => _snapshot is null
        ? string.Empty
        : $"{_snapshot.LocalOnlyCount} 件・自分で入れた額 ¥{_snapshot.LocalOnlySpentYen:N0}";

    public string UnsortedText => _snapshot is null ? string.Empty : $"{_snapshot.UnsortedOwnedCount} 件";

    public string HiddenText => _snapshot is null ? string.Empty : $"{_snapshot.HiddenCount} 件";

    /// <summary>userTagは複数選べるので合計が支出と一致しない。そう書いておく。</summary>
    public string UserTagSpendNote => "ユーザータグは1つの商品に複数付くので、合計は累計支出と一致しません。";

    /// <summary>
    /// 積み残し。0件のものは行ごと出さない。
    /// 「片付いていること」を並べても手は動かせず、残っているものが埋もれるだけになる。
    /// </summary>
    private void RebuildBacklog()
    {
        Backlog.Clear();

        if (_snapshot is null)
        {
            return;
        }

        if (_snapshot.Backlog.UnresolvedCount > 0)
        {
            Backlog.Add(new BacklogRowViewModel
            {
                Label = "商品が未特定",
                Count = _snapshot.Backlog.UnresolvedCount,
                Severity = "Warn",
                OpenCommand = new RelayCommand(_main.ShowResolve),
            });
        }

        if (_snapshot.Backlog.NeedsUserTagCount > 0)
        {
            Backlog.Add(new BacklogRowViewModel
            {
                Label = "ユーザータグが未設定",
                Count = _snapshot.Backlog.NeedsUserTagCount,
                Severity = "Plain",
                OpenCommand = new RelayCommand(() => _main.ShowEditAsync().Forget()),
            });
        }

        if (_snapshot.Backlog.MissingFileCount > 0)
        {
            Backlog.Add(new BacklogRowViewModel
            {
                Label = "ファイルが見つからない",
                Count = _snapshot.Backlog.MissingFileCount,
                Severity = "Bad",
                OpenCommand = new RelayCommand(ShowMissing),
            });
        }

        // 金額の記録が無い商品を、編集の画面の順に積んで開く（検索の選択の帯の「まとめて編集する」と同じ口）。
        // 「容量・整理」のタブは全期間で数えるので、期間に関係なく全部。
        // 数えている物は、無料・貰った物だけの商品も含む（0円と未入力は編集画面の空欄が 0 で記録されるため見分けられない）
        if (_snapshot.UnpricedItemIds is { Count: > 0 } unpriced)
        {
            Backlog.Add(new BacklogRowViewModel
            {
                Label = "金額が未設定",
                Count = unpriced.Count,
                Severity = "Plain",
                OpenCommand = new RelayCommand(() => _main.ShowEditAsync(unpriced).Forget()),
            });
        }
    }

    private void ShowCategory(string category)
    {
        _main.Search.ShowOnlyCategory(category);
        _main.ShowSearch();
    }

    /// <summary>
    /// 見つからないファイルは、検索の条件「見つからないファイル」で開く（ユーザ判断）。検索の画面なら、何が入ったかを見てから編集へ送れる
    /// </summary>
    private void ShowMissing()
    {
        _main.Search.ShowOnlyMissingFile();
        _main.ShowSearch();
    }

    /// <summary>
    /// 軸の上端。半端な最大値をそのまま上端にすると目盛りが読めないので、
    /// 上の桁で切り上げた区切りのいい値に合わせる。
    ///
    /// 必ず山より1段上に取る。ちょうど一致させると山の棒が枠いっぱいになり、
    /// 上に余地が無いのか切れているのかが見分けられなくなる。
    /// </summary>
    private static long RoundUpAxis(long peak)
    {
        if (peak <= 0)
        {
            return 0;
        }

        var magnitude = (long)Math.Pow(10, Math.Floor(Math.Log10(peak)));
        var step = magnitude / 2 == 0 ? magnitude : magnitude / 2;

        return ((long)Math.Floor(peak / (double)step) + 1) * step;
    }

    /// <summary>金額の短い表記を千・万・億にするか（設定。表記は <see cref="Core.Models.DisplayText.ShortYen"/>）。</summary>
    private bool ShortYenInKanji => _services.Settings.ShortYenInKanji;

}

/// <summary>属性の分布の棒1本。</summary>
public sealed class AttributeBarViewModel
{
    /// <summary>描画領域（<see cref="AttributeDistributionRowViewModel.ChartHeight"/>）に対する実寸。</summary>
    public required double Height { get; init; }

    /// <summary>棒の下に出す値。値ごとに1本のときだけ入れる（区切りのときは下の「0」「100」で読む）。</summary>
    public string ValueLabel { get; init; } = string.Empty;

    public required string Tooltip { get; init; }
}

/// <summary>属性1軸の分布1行。分け方（幅）は統計の画面で選ぶ。</summary>
public sealed class AttributeDistributionRowViewModel
{
    public AttributeDistributionRowViewModel(StatsAttributeDistribution distribution, int width)
    {
        Name = distribution.Name;
        SummaryText = $"{distribution.Rated} 件を評価済み・平均 {distribution.Average:0.#}%";

        var bars = StatsExtras.AttributeBars(distribution, width);
        IsByValue = bars.All(bar => bar.From == bar.To);
        var peak = bars.Count == 0 ? 0 : bars.Max(bar => bar.Count);
        Bars = bars
            .Select(bar => new AttributeBarViewModel
            {
                Height = peak == 0 ? 0 : bar.Count / (double)peak * ChartHeight,
                ValueLabel = IsByValue ? $"{bar.From}" : string.Empty,
                Tooltip = bar.From == bar.To ? $"{bar.From}%：{bar.Count} 件" : $"{bar.From}〜{bar.To}%：{bar.Count} 件",
            })
            .ToList();
        Counts = bars.Select(bar => bar.Count).ToList();
    }

    public string Name { get; }

    public string SummaryText { get; }

    public IReadOnlyList<AttributeBarViewModel> Bars { get; }

    public IReadOnlyList<int> Counts { get; }

    /// <summary>付いた値ごとに1本か。下の「0」「100」の字は区切りのときだけ出す（値ごとのときは棒の下に値が出る）。</summary>
    public bool IsByValue { get; }

    /// <summary>グラフの高さ。属性ごとの小さな札に並べるので低めで足りる。</summary>
    public const double ChartHeight = 56;
}

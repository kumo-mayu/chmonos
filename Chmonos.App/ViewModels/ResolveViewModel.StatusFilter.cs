namespace Chmonos.App.ViewModels;

/// <summary>未確定の一覧の状態の絞り込み。</summary>
public enum ResolveStatusFilter
{
    All,
    Candidates,
    NotOnBooth,
    Broken,
}

/// <summary>
/// 未確定画面：一覧を状態で絞る（2026-12-11・設計 B「候補ありから一気に片付ける・壊れたzipをまとめて除外する」）と、束の見出しのチェック。
///
/// 状態の絞り込みは文字で探す欄と重ねて効き、<see cref="MatchesFilter"/> に入れる——「すべて選択」と見出しのチェックは見えている行だけに効くので、
/// 絞り込みが別の道だと、隠れた行までチェックが入って外れてしまう。
/// **「候補あり」は先回りの自動検索の設定が入のときだけ出す**（ユーザ判断 §5「設定と連動して表示するかどうか決めましょうか」）。
/// 0件の絞り込みは出さない。選んでいる絞り込みが0件になったら（壊れたzipを全部除外した直後など）「すべて」へ戻す。
/// 件数は上の帯の「未確定 n 件」と同じく登録の単位で数える（zipやフォルダでまとまるファイルは1件）
/// </summary>
public sealed partial class ResolveViewModel
{
    private ResolveStatusFilter _statusFilter;

    public ResolveStatusFilter StatusFilter
    {
        get => _statusFilter;
        set
        {
            if (!SetField(ref _statusFilter, value))
            {
                return;
            }

            ApplyListFilter();
            RaiseStatusFilterProperties();
        }
    }

    // 切り替えのボタン（RadioButton）に結ぶ
    public bool IsStatusAll { get => StatusFilter == ResolveStatusFilter.All; set { if (value) { StatusFilter = ResolveStatusFilter.All; } } }

    public bool IsStatusCandidates { get => StatusFilter == ResolveStatusFilter.Candidates; set { if (value) { StatusFilter = ResolveStatusFilter.Candidates; } } }

    public bool IsStatusNotOnBooth { get => StatusFilter == ResolveStatusFilter.NotOnBooth; set { if (value) { StatusFilter = ResolveStatusFilter.NotOnBooth; } } }

    public bool IsStatusBroken { get => StatusFilter == ResolveStatusFilter.Broken; set { if (value) { StatusFilter = ResolveStatusFilter.Broken; } } }

    private int UnitsWhere(Func<UnresolvedRow, bool> condition)
        => Core.Scanning.UnresolvedUnits.Count(Files.Where(condition).Select(row => row.UnitKey));

    public int AllFilterCount => UnitsWhere(_ => true);

    public int CandidatesFilterCount => UnitsWhere(HasFoundCandidates);

    public int NotOnBoothFilterCount => UnitsWhere(row => row.IsNotOnBooth);

    public int BrokenFilterCount => UnitsWhere(row => row.IsBrokenArchive);

    public string AllFilterText => $"すべて {AllFilterCount}";

    public string CandidatesFilterText => $"候補あり {CandidatesFilterCount}";

    public string NotOnBoothFilterText => $"非公開 {NotOnBoothFilterCount}";

    public string BrokenFilterText => $"壊れたzip {BrokenFilterCount}";

    public bool ShowsCandidatesFilter => _services.Settings.PrefetchCandidateSearch && CandidatesFilterCount > 0;

    public bool ShowsNotOnBoothFilter => NotOnBoothFilterCount > 0;

    public bool ShowsBrokenFilter => BrokenFilterCount > 0;

    /// <summary>どれか1つでも出すときだけ、切り替えの並びを出す（「すべて」だけ並べても選べる物が無い）。</summary>
    public bool ShowsStatusFilters => ShowsCandidatesFilter || ShowsNotOnBoothFilter || ShowsBrokenFilter;

    private bool MatchesStatus(UnresolvedRow row) => StatusFilter switch
    {
        ResolveStatusFilter.Candidates => HasFoundCandidates(row),
        ResolveStatusFilter.NotOnBooth => row.IsNotOnBooth,
        ResolveStatusFilter.Broken => row.IsBrokenArchive,
        _ => true,
    };

    /// <summary>
    /// 控え（先回り・再検索の結果）に候補が1件以上ある対象の場所。行ごとに控えのファイルを読み直さないよう、まとめて1回読んで持つ。
    /// 一覧を読んだとき・控えが書かれたとき・押した検索が終わったとき・設定が変わったときに読み直す
    /// </summary>
    private IReadOnlySet<string> _targetsWithCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 候補のある行：取り込みの手掛かり・同じ場所にあった商品（<see cref="UnresolvedRow.HasCandidates"/>）か、自動検索で1件以上見つかった物。
    /// 非公開の行は入れない（一覧の札「候補 n 件」と同じ。読み取れたIDが非公開で、候補から登録できない）
    /// </summary>
    private bool HasFoundCandidates(UnresolvedRow row)
        => !row.IsNotOnBooth
            && (row.HasCandidates
                || (SearchTargetFor(row) is { } target
                    && (_targetsWithCandidates.Contains(target) || RememberedSearches.Find(target)?.Candidates.Count > 0)));

    /// <summary>控えを読み直して、件数と出し分けを直す。選んでいる絞り込みが消えたら（設定を切った・0件になった）「すべて」へ戻す。</summary>
    private void RefreshStatusFilters()
    {
        _targetsWithCandidates = _services.CandidateSearches.TargetsWithCandidates();
        RecountStatusFilters();
    }

    /// <summary>控えは読み直さずに数え直す（行が減っただけのとき）。</summary>
    private void RecountStatusFilters()
    {
        var gone = StatusFilter switch
        {
            ResolveStatusFilter.Candidates => !ShowsCandidatesFilter,
            ResolveStatusFilter.NotOnBooth => !ShowsNotOnBoothFilter,
            ResolveStatusFilter.Broken => !ShowsBrokenFilter,
            _ => false,
        };
        if (gone)
        {
            StatusFilter = ResolveStatusFilter.All;
            return;
        }

        // 「候補あり」は検索の結果で行が増える。選び直しはしない（行を外している最中にも通るので、選びは外す側に任せる）
        if (StatusFilter == ResolveStatusFilter.Candidates)
        {
            FilesView.Refresh();
            RefreshGroupChecks();
        }

        RaiseStatusFilterProperties();
    }

    private void RaiseStatusFilterProperties()
    {
        foreach (var name in new[]
        {
            nameof(IsStatusAll), nameof(IsStatusCandidates), nameof(IsStatusNotOnBooth), nameof(IsStatusBroken),
            nameof(AllFilterCount), nameof(CandidatesFilterCount), nameof(NotOnBoothFilterCount), nameof(BrokenFilterCount),
            nameof(AllFilterText), nameof(CandidatesFilterText), nameof(NotOnBoothFilterText), nameof(BrokenFilterText),
            nameof(ShowsCandidatesFilter), nameof(ShowsNotOnBoothFilter), nameof(ShowsBrokenFilter), nameof(ShowsStatusFilters),
        })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>
    /// 文字・状態の絞り込みを一覧に当て直す。選んでいた行が隠れると右側（まとめて操作する枠を含む）が消えて何もできなくなるので、
    /// 見えている先頭の行を選ぶ（画面で確かめて見つけた 2026-09-17）
    /// </summary>
    private void ApplyListFilter()
    {
        FilesView.Refresh();
        OnPropertyChanged(nameof(TargetToolTip));
        RefreshGroupChecks();
        if (Selected is null || !MatchesFilter(Selected))
        {
            Selected = FilesView.Cast<UnresolvedRow>().FirstOrDefault();
        }
    }

    // ---- 束の見出しのチェック（2026-12-11・設計 B：見出しのボタンを撤去し、チェック1つで束の見えている行を入れる・外す） ----

    /// <summary>見出しのチェック。束（<see cref="UnresolvedRow.GroupKey"/>）の見えている行が全部入っていれば外し、そうでなければ全部に入れる。</summary>
    public RelayCommand ToggleGroupChecksCommand { get; private set; } = null!;

    private void ToggleGroupChecks(object? parameter)
    {
        if (parameter is not string key)
        {
            return;
        }

        var rows = Files.Where(row => MatchesFilter(row) && string.Equals(row.GroupKey, key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (rows.Count == 0)
        {
            return;
        }

        var check = !rows.All(row => row.IsSelected);
        ChangeChecksTogether(() =>
        {
            foreach (var row in rows)
            {
                row.IsSelected = check;
            }
        });

        // 入れたときは、右にその束の話（展開元のzipが無いときの片付け方など）を出すため、束のファイルを1つ選ぶ（前の「このフォルダを選択」と同じ。ユーザ指示 2026-09-17）
        if (check)
        {
            FocusFolder(key);
        }
    }

    /// <summary>見出しのチェックの印を、束の中の見えている行のチェックに合わせる（全部＝入・一部＝中間・無し＝切）。</summary>
    private void RefreshGroupChecks()
    {
        var states = new Dictionary<string, (int Visible, int Checked)>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Files)
        {
            if (!MatchesFilter(row))
            {
                continue;
            }

            states.TryGetValue(row.GroupKey, out var counts);
            states[row.GroupKey] = (counts.Visible + 1, counts.Checked + (row.IsSelected ? 1 : 0));
        }

        foreach (var row in Files)
        {
            row.GroupCheckState = states.TryGetValue(row.GroupKey, out var counts) && counts.Checked > 0
                ? counts.Checked == counts.Visible ? true : null
                : false;
        }
    }

    // 印は、チェックが変わったとき（OnCheckedChanged。行を外したときも通る）と一覧を読み直したときに直す。
    // 一覧の足し引きの知らせごとに直すと、まとめて外す時に行の数の2乗になる
    private void InitializeStatusFilter()
        => ToggleGroupChecksCommand = new RelayCommand(ToggleGroupChecks, parameter => parameter is string);
}

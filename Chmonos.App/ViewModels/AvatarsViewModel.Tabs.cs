namespace Chmonos.App.ViewModels;

/// <summary>
/// アバターの管理の画面の中のタブ（ユーザ判断 2026-12-11・A2）。作法は設定の画面のカテゴリ一覧・統計の画面のタブと同じ：
/// 横並びの ListBox で、選んだタブはアプリを閉じるまで覚える（画面を開き直しても同じタブ。起動し直すと既定へ戻る）。
/// </summary>
public sealed partial class AvatarsViewModel
{
    // ---- 変換の左の切り替え（プロファイル／変換の組） ----

    public const string ProfilesTab = "profiles";
    public const string PairsTab = "pairs";

    /// <summary>覚えている変換の左のタブ。null は人がまだ選んでいない（既定は <see cref="DefaultConversionTab"/>）。</summary>
    private static string? s_conversionTab;

    /// <summary>アバターの右の欄のタブ。</summary>
    private static string s_avatarTab = OverviewTab;

    public const string OverviewTab = "overview";
    public const string JudgeTab = "judge";

    /// <summary>試験のプロセスの中で、前の試験が選んだタブを持ち越さない。</summary>
    internal static void ForgetTabsForTest()
    {
        s_conversionTab = null;
        s_avatarTab = OverviewTab;
    }

    private IReadOnlyList<AvatarsTabRow>? _conversionTabs;

    public IReadOnlyList<AvatarsTabRow> ConversionTabs => _conversionTabs ??=
    [
        new AvatarsTabRow(ProfilesTab, "AvatarsConversionTab", () => $"プロファイル（{_conversionItems.Count}）"),
        new AvatarsTabRow(PairsTab, "AvatarsConversionTab", () => ConversionPairsTabText),
    ];

    /// <summary>
    /// 決めていない商品が無く、追加した組がある時だけ組の側から始める（A2 の Gemini 案「確認待ち0件なら変換ペアを既定表示」）。
    /// 片付ける物がある時はプロファイルの側（2026-11-09 の群分けのまま）
    /// </summary>
    private string DefaultConversionTab()
        => !_conversionItems.Any(row => row.NeedsDecision) && _conversionPairCount > 0 ? PairsTab : ProfilesTab;

    /// <summary>
    /// 人が選んでいない時の既定を、変換に入った時に1回だけ決めて留める。数で毎回決めると、組の数を読み終えた所で
    /// 流れを作り直さないまま側が替わり、商品の流れに組の行が混ざった（ViewShot で見た）
    /// </summary>
    private string? _settledDefaultTab;

    public string ConversionTab
    {
        get => s_conversionTab ?? _settledDefaultTab ?? ProfilesTab;
        set
        {
            if (value is not (ProfilesTab or PairsTab) || value == s_conversionTab)
            {
                return;
            }

            var changed = value != ConversionTab;
            s_conversionTab = value;
            if (changed)
            {
                ApplyConversionTab();
            }
        }
    }

    /// <summary>変換に入る時：人が選んでいなければ既定をここで決め、流れをその側で作り直す。</summary>
    private void SettleConversionTab()
    {
        // 商品と組の数を読み終える前に決めると、組しか無い時も「プロファイル」に留まった（試験が時々落ちた）。
        // 読み終えた所（変換の一覧の読み込みの最後）でもう一度呼ぶ
        if (s_conversionTab is not null || _settledDefaultTab is not null || !IsConversionListLoaded)
        {
            return;
        }

        _settledDefaultTab = DefaultConversionTab();
        if (_settledDefaultTab != ProfilesTab)
        {
            ApplyConversionTab();
        }
    }

    public bool IsProfilesTab => ConversionTab == ProfilesTab;

    public bool IsPairsTab => ConversionTab == PairsTab;

    /// <summary>
    /// タブを替えた後の流れと選び。流れ（1つの ListBox）の中身を選んだ側の物だけにし、右の欄もその側の物にする
    /// （商品を選んだまま組の側へ移ると、右に商品が残って左と食い違う）
    /// </summary>
    /// <summary>組の側へ移った時に組がまだ並んでいなかった。並んだ所で1回だけ最初の組を選ぶ。</summary>
    private bool _pickFirstPairWhenListed;

    private void ApplyConversionTab()
    {
        if (IsPairsTab)
        {
            if (SelectedConversion is not null)
            {
                _clearingConversion = true;
                try
                {
                    SelectedConversion = null;
                }
                finally
                {
                    _clearingConversion = false;
                }
            }

            if (_conversionPairs is { SelectedRow: null } pairs)
            {
                pairs.SelectedRow = pairs.Entries.OfType<ConversionPairRow>().FirstOrDefault();
            }

            // 組の欄をまだ読み終えていない時は、並んだ所で1回だけ最初の組を選ぶ（右の欄を空にしない）。
            // 毎回選ぶと、畳む・絞るで選びの無い時に勝手に選び直してしまう
            _pickFirstPairWhenListed = _conversionPairs?.SelectedRow is null;
        }
        else
        {
            if (_conversionPairs is { SelectedRow: not null } pairs)
            {
                pairs.SelectedRow = null;
            }

            if (IsConversionMode)
            {
                SelectedConversion ??= FirstUndecided();
            }
        }

        ArrangeConversionItems();
        foreach (var name in new[]
                 {
                     nameof(ConversionTab), nameof(IsProfilesTab), nameof(IsPairsTab), nameof(ShowsNoConversionItems),
                     nameof(ShowsNoMatchingConversionItems), nameof(ShowsPairAddArea), nameof(ShowsConversionPairDetail),
                 })
        {
            OnPropertyChanged(name);
        }
    }

    private void RefreshConversionTabLabels()
    {
        foreach (var tab in _conversionTabs ?? [])
        {
            tab.Refresh();
        }
    }

    // ---- 「＋ 組を追加」 ----

    private bool _isPairAddOpen;

    /// <summary>
    /// 組を足す欄を開いているか。一覧の中に埋め込まず、組の側の上の「＋ 組を追加」で開く（ユーザ判断 2026-12-11・A2）。
    /// 足した後も続けて足せるよう開いたまま。閉じるのは同じボタン
    /// </summary>
    public bool IsPairAddOpen
    {
        get => _isPairAddOpen;
        set
        {
            if (SetField(ref _isPairAddOpen, value))
            {
                OnPropertyChanged(nameof(ShowsPairAddArea));
            }
        }
    }

    public bool ShowsPairAddArea => IsConversionMode && IsPairsTab && IsPairAddOpen;

    public RelayCommand TogglePairAddCommand => _togglePairAddCommand ??= new RelayCommand(() => IsPairAddOpen = !IsPairAddOpen);

    private RelayCommand? _togglePairAddCommand;

    // ---- アバターの右の欄のタブ（概要・改変／詳細・判定） ----

    private IReadOnlyList<AvatarsTabRow>? _avatarTabs;

    public IReadOnlyList<AvatarsTabRow> AvatarTabs => _avatarTabs ??=
    [
        new AvatarsTabRow(OverviewTab, "AvatarDetailTab", () => "概要・改変"),
        new AvatarsTabRow(JudgeTab, "AvatarDetailTab", () => "詳細・判定"),
    ];

    public string AvatarTab
    {
        get => s_avatarTab;
        set
        {
            if (value is not (OverviewTab or JudgeTab) || value == s_avatarTab)
            {
                return;
            }

            s_avatarTab = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowsAvatarOverview));
            OnPropertyChanged(nameof(ShowsAvatarJudge));
        }
    }

    /// <summary>普段使う側：共通素体・メモ・このアバターの改変。</summary>
    public bool ShowsAvatarOverview => s_avatarTab == OverviewTab;

    /// <summary>辞書の手入れの側：判定の根拠（ID・カテゴリ・検出の経路）・呼び方・変換の組・アバターかどうか。</summary>
    public bool ShowsAvatarJudge => s_avatarTab == JudgeTab;
}

/// <summary>アバターの管理の画面の中のタブの1つ。字は数を含むので、数が替わったら <see cref="Refresh"/> で読み直させる。</summary>
public sealed class AvatarsTabRow(string key, string automationPrefix, Func<string> label) : ViewModelBase
{
    public string Key { get; } = key;

    public string Label => label();

    /// <summary>読み上げ・自動操作の ID（表示の字ではなく英字の鍵で引く。設定のカテゴリ・統計のタブと同じ）。</summary>
    public string AutomationId { get; } = $"{automationPrefix}.{key}";

    public void Refresh() => OnPropertyChanged(nameof(Label));
}

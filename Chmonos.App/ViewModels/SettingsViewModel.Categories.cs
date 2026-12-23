namespace Chmonos.App.ViewModels;

/// <summary>設定の左の一覧の1行（カテゴリ）。探している間は当たった数を持つ（0 のカテゴリは隠す）。</summary>
public sealed class SettingsCategoryRow : ViewModelBase
{
    private int? _hits;

    public required string Key { get; init; }

    public required string Label { get; init; }

    /// <summary>読み上げ・自動操作の ID（Settings.Category.表示 ではなく英字の鍵で引く）。</summary>
    public string AutomationId => $"Settings.Category.{Key}";

    /// <summary>探している間の当たった数（探していなければ null）。</summary>
    public int? Hits
    {
        get => _hits;
        set
        {
            if (SetField(ref _hits, value))
            {
                OnPropertyChanged(nameof(IsShown));
            }
        }
    }

    /// <summary>探している間は、当たった物のあるカテゴリだけを出す。</summary>
    public bool IsShown => _hits is null or > 0;
}

/// <summary>
/// 設定の画面のカテゴリ（ユーザ判断：左に縦のカテゴリ一覧、右に選んだ1つだけ。Windows の設定と同じ形）。
/// 節の開閉は持たず、選んだカテゴリをアプリを閉じるまで覚える。
/// </summary>
public sealed partial class SettingsViewModel
{
    // 並びは前の節の順のまま（効く場所ごと）。「取り込みと取得」は2つに分けた（1つで画面2枚分あり、取り込みと通信は探す所が違う）
    private static readonly (string Key, string Label)[] s_categories =
    [
        ("appearance", "見た目"),
        ("lists", "一覧と検索"),
        ("itemPage", "商品ページ"),
        ("operation", "操作"),
        ("import", "取り込み"),
        ("fetch", "取得と通信"),
        ("data", "データ"),
        ("api", "API"),
        ("about", "このアプリについて"),
    ];

    public const string DefaultCategory = "appearance";

    /// <summary>選んでいたカテゴリ。設定の画面は開くたびに作り直されるので、アプリを閉じるまでここに持つ（ファイルには書かない）。</summary>
    private static string s_category = DefaultCategory;

    /// <summary>探している間に移ったカテゴリ。探し終えたら捨て、覚えていたカテゴリへ戻す（探すために移った先を覚えない）。</summary>
    private string? _searchCategory;

    private IReadOnlyList<SettingsCategoryRow>? _categoryRows;

    public IReadOnlyList<SettingsCategoryRow> Categories => _categoryRows ??=
        [.. s_categories.Select(category => new SettingsCategoryRow { Key = category.Key, Label = category.Label })];

    /// <summary>右に出しているカテゴリの鍵。</summary>
    public string SelectedCategory
    {
        get => _searchCategory ?? s_category;
        set
        {
            if (value is null || s_categories.All(category => category.Key != value) || value == SelectedCategory)
            {
                return;
            }

            if (IsSearching)
            {
                _searchCategory = value;
            }
            else
            {
                s_category = value;
            }

            RaiseCategory();
        }
    }

    /// <summary>
    /// 探した結果を左の一覧に当てる（数えるのは画面の側。<c>Views/SettingsSearchFilter</c>）。null なら探していない。
    /// 今のカテゴリに当たりが無ければ、当たった最初のカテゴリへ移る（探している間だけ。覚えていたカテゴリは変えない）。
    /// </summary>
    public void ApplyCategoryHits(IReadOnlyDictionary<string, int>? hits)
    {
        foreach (var row in Categories)
        {
            row.Hits = hits is null ? null : hits.GetValueOrDefault(row.Key);
        }

        if (hits is null)
        {
            if (_searchCategory is not null)
            {
                _searchCategory = null;
                RaiseCategory();
            }

            return;
        }

        if (hits.GetValueOrDefault(SelectedCategory) == 0
            && Categories.FirstOrDefault(row => row.Hits > 0) is { } first)
        {
            _searchCategory = first.Key;
            RaiseCategory();
        }
    }

    private void RaiseCategory()
    {
        OnPropertyChanged(nameof(SelectedCategory));
        OnPropertyChanged(nameof(SelectedCategoryLabel));
        foreach (var name in new[] { nameof(ShowsAppearance), nameof(ShowsLists), nameof(ShowsItemPage), nameof(ShowsOperation), nameof(ShowsImport), nameof(ShowsFetch), nameof(ShowsData), nameof(ShowsApi), nameof(ShowsAbout) })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>右の上に出すカテゴリの名前。</summary>
    public string SelectedCategoryLabel => s_categories.First(category => category.Key == SelectedCategory).Label;

    public bool ShowsAppearance => SelectedCategory == "appearance";

    public bool ShowsLists => SelectedCategory == "lists";

    public bool ShowsItemPage => SelectedCategory == "itemPage";

    public bool ShowsOperation => SelectedCategory == "operation";

    public bool ShowsImport => SelectedCategory == "import";

    public bool ShowsFetch => SelectedCategory == "fetch";

    public bool ShowsData => SelectedCategory == "data";

    public bool ShowsApi => SelectedCategory == "api";

    public bool ShowsAbout => SelectedCategory == "about";

    /// <summary>次に開く設定の画面で出すカテゴリを決める（ほかの画面から指して開くとき）。無い鍵は無視する。</summary>
    public static void Remember(string category)
    {
        if (s_categories.Any(known => known.Key == category))
        {
            s_category = category;
        }
    }

    /// <summary>試験用。アプリを閉じて開き直した状態（最初のカテゴリ・開発者向けは畳む）に戻す。</summary>
    internal static void ResetSectionsForTest()
    {
        s_category = DefaultCategory;
        s_apiDeveloperOpen = false;
    }
}

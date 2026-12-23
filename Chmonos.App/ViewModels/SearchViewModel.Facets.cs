using System.Collections.ObjectModel;

namespace Chmonos.App.ViewModels;

/// <summary>検索画面：結果の行・表示順・マスタからの組み直し</summary>
public sealed partial class SearchViewModel
{
    /// <summary>
    /// 結果を行単位で持つ。行を仮想化の単位にすることで、画面に出ている行のカードだけが実体化する。
    /// WPFには仮想化する WrapPanel が無いので、列数をこちら側で決めて行に切っている。
    /// </summary>
    public ObservableCollection<CardRow> Rows { get; } = [];

    /// <summary>表示順に使う項目。属性が増えるとその軸も増える（向きは別に持つ）。</summary>
    public ObservableCollection<SortField> SortFields { get; } = [];

    /// <summary>押せない「属性 ▸」の吹き出し。</summary>
    internal const string NoAttributesHint = "属性の管理で属性を追加すると選べます。";

    /// <summary>
    /// 表示順のボタンが開くメニュー（ユーザ判断：「属性」の中に大量の属性が入っている形）。
    /// 名前・ショップ・カテゴリ・スキ数／BOOTH価格・払った額／公開日〜取り込み日／容量／属性 ▸（子に属性の管理の並びで全部）。
    /// プルダウンは子の一覧を持てないので、メニューにした。今の項目が替わるたびに作り直す（印を付け直すため。<see cref="SortField"/> の知らせに続けて知らせる）
    /// </summary>
    public IReadOnlyList<SortMenuEntry> SortMenu => BuildSortMenu();

    private List<SortMenuEntry> BuildSortMenu()
    {
        var entries = new List<SortMenuEntry>();
        string? group = null;
        foreach (var field in SortFields.Where(field => field.Kind is not (SortKind.Attribute or SortKind.Extension)))
        {
            if (group is not null && field.Group != group)
            {
                entries.Add(SortMenuEntry.Separator());
            }

            group = field.Group;
            entries.Add(SortMenuLeaf(field, $"SearchSortField.{field.Kind}"));
        }

        var attributes = SortFields
            .Where(field => field.Kind == SortKind.Attribute)
            .Select(field => SortMenuLeaf(field, $"SearchSortField.Attribute.{field.AttributeName}"))
            .ToList();
        entries.Add(SortMenuEntry.Separator());
        entries.Add(new SortMenuEntry
        {
            Label = "属性",
            IsParent = true,
            Children = attributes,
            IsChecked = attributes.Any(attribute => attribute.IsChecked),
            // 属性が無いと子が空で、開いても何も選べない。消さずに押せなくして、作る所を言う（ui-input.md「右クリックのメニュー」と同じ）
            IsEnabled = attributes.Count > 0,
            DisabledHint = attributes.Count > 0 ? null : NoAttributesHint,
            AutomationId = "SearchSortField.Attributes",
        });
        if (ExtensionSortMenu() is { } extensions)
        {
            entries.Add(extensions);
        }

        // 一番下：区切りの札の入・切（ユーザ判断）。並べ方の選びではないので線で分け、設定の値を印に出す
        entries.Add(SortMenuEntry.Separator());
        entries.Add(new SortMenuEntry
        {
            Label = Controls.SortDividerBorder.SortDividerMenuHeader,
            IsChecked = ShowSortDividers,
            AutomationId = "SearchSortField.ShowDividers",
            ChooseCommand = new RelayCommand(() => SetShowSortDividersAsync(!ShowSortDividers).Forget()),
        });
        return entries;
    }

    private SortMenuEntry SortMenuLeaf(SortField field, string automationId) => new()
    {
        Label = field.Label,
        IsChecked = ReferenceEquals(field, _sortField),
        AutomationId = automationId,
        ChooseCommand = new RelayCommand(() => SortField = field),
    };

    /// <summary>
    /// 既定の表示順の項目（ユーザ指示：カテゴリ・BOOTHの並び。前は入手日が新しい順）。
    /// 引き継ぐ表示順が無いとき（初めて・壊れた控え）と、選べない表示順を戻す先に使う。定義は <see cref="BuildFacets"/> のカテゴリと揃える
    /// </summary>
    public static SortField DefaultSortField => new()
    {
        Label = "カテゴリ",
        Kind = SortKind.Category,
        DescendingLabel = "逆順",
        AscendingLabel = "BOOTHの並び",
        DefaultDescending = false,
        FullLabel = descending => descending ? "カテゴリがBOOTHの逆順" : "カテゴリがBOOTHの並び順",
    };

    public static SortOption DefaultSort => new()
    {
        Label = "カテゴリがBOOTHの並び順",
        Kind = SortKind.Category,
        Descending = false,
    };

    /// <summary>
    /// 検索の記録（履歴・保存した検索）で表示順を null と書く順。**画面の既定（<see cref="DefaultSort"/>）とは分けて、入手日が新しい順に留める。**
    /// 既定がこの順だった間（〜2026-11）に書いた記録は、入手日が新しい順を null で持つ。null の意味を既定に従わせると、
    /// 入手日で並べて保存した検索がカテゴリの順で開く（使う人が選んだ順が消える）。形式の版を上げずに済むよう、null の意味の方を据え置く
    /// </summary>
    internal const string RecordedNullSortLabel = "入手日が新しい順";

    /// <summary>
    /// 表示順。絞り込みとは別に持つ。
    /// 「どれを見せるか」と「どの順で見せるか」は別の判断なので、指定する場所も分けている。
    /// </summary>
    public SortOption Sort
    {
        get => _sort;
        set
        {
            if (value is not null && SetField(ref _sort, value))
            {
                ApplyFilters();
            }
        }
    }

    /// <summary>最後に書いた（または起動で読んだ）表示順。同じなら書かない（絞り込みのたびに書かない）。</summary>
    private Core.Models.SearchSortState? _savedSort;

    /// <summary>
    /// 前回の表示順を戻す（ユーザ指示。前は起動のたびに入手日が新しい順へ戻った）。
    /// 項目の一覧はまだ組んでいないので、項目と向きだけ置く。組んだとき（<see cref="BuildFacets"/>）に同じ意味の項目へ繋ぎ直し、
    /// 消した属性・知らない項目なら既定（<see cref="DefaultSort"/>）に戻る
    /// </summary>
    private void RestoreSort(Core.Models.SearchSortState? saved)
    {
        _savedSort = saved;
        if (saved is null || !Enum.TryParse<SortKind>(saved.Kind, out var kind) || (kind == SortKind.Attribute && saved.AttributeName is null)
            || (kind == SortKind.Extension && Core.Services.ExtensionCondition.ParseReference(saved.ExtensionField) is null))
        {
            return;
        }

        _sort = new SortOption { Label = string.Empty, Kind = kind, AttributeName = saved.AttributeName, ExtensionField = saved.ExtensionField, Descending = saved.Descending };
    }

    /// <summary>表示順が前に書いた物と違えば書く。表示順を変える道は複数（ボタン・履歴・取り込みの結果から開く）あるので、絞り込みの入口で見る。</summary>
    private void SaveSortIfChanged()
    {
        var now = new Core.Models.SearchSortState { Kind = _sort.Kind.ToString(), AttributeName = _sort.AttributeName, ExtensionField = _sort.ExtensionField, Descending = _sort.Descending };

        // 書いた物が無ければ、比べる先は画面の既定。Core の SearchSortState の既定（入手日・新しい順）と比べると、
        // 起動しただけでカテゴリの順を書き、人が選んだ入手日の新しい順は書かずに次の起動でカテゴリへ戻る
        var baseline = _savedSort ?? new Core.Models.SearchSortState { Kind = DefaultSort.Kind.ToString(), Descending = DefaultSort.Descending };
        if (now == baseline)
        {
            return;
        }

        _savedSort = now;
        _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.ChangeUiState(state => state with { SearchSort = now })).Forget();
    }

    /// <summary>
    /// 並べ替えに使う項目（ユーザ指示）。項目を変えると、その項目の既定の向きに戻す
    /// ——「名前」を選んだのに「新しい順」のままだと、何順なのか読めない
    /// </summary>
    public SortField SortField
    {
        get => _sortField;
        set
        {
            if (value is null || ReferenceEquals(value, _sortField))
            {
                return;
            }

            SetSort(value, value.DefaultDescending);
            ApplyFilters();
        }
    }

    /// <summary>
    /// 項目と向きを一緒に替えて、表示順の部品へまとめて知らせる。値を2つとも替えてから知らせる：
    /// 先に知らせると、向きのボタンが前の項目の向きを読んだまま残る
    /// </summary>
    private void SetSort(SortField field, bool descending)
    {
        _sortField = field;
        _sort = field.ToOption(descending);
        NoteSortChanged();
    }

    /// <summary>表示順の欄と向きのボタンが読む物を、漏れなく知らせる。</summary>
    private void NoteSortChanged()
    {
        OnPropertyChanged(nameof(Sort));
        OnPropertyChanged(nameof(SortField));
        OnPropertyChanged(nameof(AscendingLabel));
        OnPropertyChanged(nameof(DescendingLabel));
        OnPropertyChanged(nameof(SortsDescending));
        OnPropertyChanged(nameof(SortsAscending));
    }

    /// <summary>向きのボタンの言い方。項目で変わる（日付は「新しい順／古い順」、数は「多い順／少ない順」）。</summary>
    public string DescendingLabel => _sortField.DescendingLabel;

    public string AscendingLabel => _sortField.AscendingLabel;

    /// <summary>向き。2つしかないので、繋がったボタンで出す（`docs/spec/ui-rules.md` の並べ替えの決め事）。</summary>
    public bool SortsDescending
    {
        get => _sort.Descending;
        set
        {
            if (value && !_sort.Descending)
            {
                Sort = _sortField.ToOption(descending: true);
                OnPropertyChanged();
                OnPropertyChanged(nameof(SortsAscending));
            }
        }
    }

    public bool SortsAscending
    {
        get => !_sort.Descending;
        set
        {
            if (value && _sort.Descending)
            {
                Sort = _sortField.ToOption(descending: false);
                OnPropertyChanged();
                OnPropertyChanged(nameof(SortsDescending));
            }
        }
    }

    /// <summary>
    /// マスタと全商品から、条件の候補と表示順の候補を組み直す。
    /// 条件の値は鍵（名前・ID）で持っているので、組み直しても消えない（編集画面でタグを足して戻ってきても条件が残る）。
    /// </summary>
    private void BuildFacets()
    {
        _attributeNames = _services.Store.Attributes.Load().Attributes
            .Select(definition => definition.Name)
            .ToList();

        // BOOTHタグはマスタを持たない（商品に付いているものが全て）。
        // 候補は名前順に出す。付いている数の順にしないのは、上位が汎用語で
        // 埋まって絞り込みの役に立たないため（実データで138種の80%が1商品のみ）
        _boothTagNames = _allItems
            .SelectMany(item => item.Booth.Tags)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(name => name, StringComparer.CurrentCulture)
            .ToList();

        // 並べ替えは「項目」と「向き」に分ける（ユーザ指示）。
        // 言い方は項目ごとに変える（日付は新しい／古い、数は多い／少ない、額は高い／安い、名前とショップは昇順／降順）。
        // **意味の近い項目を隣に置く**：買ったとき・BOOTH の値（日付と額）→ 名前で並ぶもの → 手元の量 → 「最近」の足跡 → 属性。
        // 後ろに足していくと、「払った額」と「BOOTHの価格」のような比べたい物が離れる。
        // FullLabel は検索の履歴に残る言い方なので、前からある項目の言い方は変えない
        SortFields.Clear();
        SortFields.Add(new SortField
        {
            Label = "入手日",
            Kind = SortKind.AcquiredAt,
            DescendingLabel = "新しい順",
            AscendingLabel = "古い順",
            FullLabel = descending => descending ? "入手日が新しい順" : "入手日が古い順",
        });

        // 自分用の額の合計。価格の絞り込みの既定（自分が払った額）と同じ数え方で、贈った・貰ったは含めない
        SortFields.Add(new SortField
        {
            Label = "払った額",
            Kind = SortKind.SelfPaid,
            DescendingLabel = "高い順",
            AscendingLabel = "安い順",
            FullLabel = descending => descending ? "払った額が高い順" : "払った額が安い順",
        });
        SortFields.Add(new SortField
        {
            Label = "公開日",
            Kind = SortKind.PublishedAt,
            DescendingLabel = "新しい順",
            AscendingLabel = "古い順",
            FullLabel = descending => descending ? "公開日が新しい順" : "公開日が古い順",
        });

        // 絞り込みの「BOOTHの価格」と同じ呼び方にする（「今の価格」だと、自分が払った額と取り違えやすい）
        SortFields.Add(new SortField
        {
            Label = "BOOTH価格",
            Kind = SortKind.BoothPrice,
            DescendingLabel = "高い順",
            AscendingLabel = "安い順",
            FullLabel = descending => descending ? "BOOTH価格が高い順" : "BOOTH価格が安い順",
        });
        SortFields.Add(new SortField
        {
            Label = "改変に使った回数",
            Kind = SortKind.ModificationCount,
            DescendingLabel = "多い順",
            AscendingLabel = "少ない順",
            FullLabel = descending => descending ? "改変に使った回数が多い順" : "改変に使った回数が少ない順",
        });
        SortFields.Add(new SortField
        {
            Label = "スキ数",
            Kind = SortKind.WishList,
            DescendingLabel = "多い順",
            AscendingLabel = "少ない順",
            FullLabel = descending => descending ? "スキ数が多い順" : "スキ数が少ない順",
        });
        SortFields.Add(new SortField
        {
            Label = "名前",
            Kind = SortKind.Name,
            DescendingLabel = "降順",
            AscendingLabel = "昇順",
            DefaultDescending = false,
            FullLabel = descending => descending ? "名前の逆順" : "名前順",
        });
        SortFields.Add(new SortField
        {
            Label = "ショップ",
            Kind = SortKind.Shop,
            DescendingLabel = "降順",
            AscendingLabel = "昇順",
            DefaultDescending = false,
            FullLabel = descending => descending ? "ショップの逆順" : "ショップ順",
        });

        // 向きは「何の順か」を名乗る（昇順 でも 新しい／古い でもない。BOOTH のカテゴリの一覧と同じ並び）
        SortFields.Add(new SortField
        {
            Label = "カテゴリ",
            Kind = SortKind.Category,
            DescendingLabel = "逆順",
            AscendingLabel = "BOOTHの並び",
            DefaultDescending = false,
            FullLabel = descending => descending ? "カテゴリがBOOTHの逆順" : "カテゴリがBOOTHの並び順",
        });
        SortFields.Add(new SortField
        {
            Label = "容量",
            Kind = SortKind.Size,
            DescendingLabel = "大きい順",
            AscendingLabel = "小さい順",
            FullLabel = descending => descending ? "容量が大きい順" : "容量が小さい順",
        });

        // 「最近」の3種。足跡が無い商品は後ろにまとめる（0扱いにすると
        // 「まだ無い」が「一番古い」に化ける）。
        // 名前は「最近」の条件の記録の種類と同じ言い方（ユーザ判断。前の「使った日」「見た日」は、条件の「Unityへ送った」「商品ページを開いた」と
        // 同じ物だと読めなかった）。言い方を変えたので、前の言い方で残った検索の履歴・保存した検索の表示順は既定の順で開く
        foreach (var (kind, sortKind) in new[]
        {
            (Core.Services.RecentKind.Used, SortKind.RecentlyUsed),
            (Core.Services.RecentKind.Viewed, SortKind.RecentlyViewed),
            (Core.Services.RecentKind.Added, SortKind.RecentlyAdded),
        })
        {
            var label = RecentModule.DateLabel(kind);
            SortFields.Add(new SortField
            {
                Label = label,
                Kind = sortKind,
                DescendingLabel = "新しい順",
                AscendingLabel = "古い順",
                FullLabel = descending => descending ? $"{label}が新しい順" : $"{label}が古い順",
            });
        }

        foreach (var name in _attributeNames)
        {
            SortFields.Add(new SortField
            {
                Label = name,
                Kind = SortKind.Attribute,
                AttributeName = name,
                DescendingLabel = "高い順",
                AscendingLabel = "低い順",
                FullLabel = descending => descending ? $"{name} が高い順" : $"{name} が低い順",
            });
        }

        foreach (var field in ExtensionSortFields())
        {
            SortFields.Add(field);
        }

        // 足した順ではなく、決めた並びに並べ直す（まとまりごとに区切り線を引くので、同じまとまりを隣に置く）。
        // 属性どうしは属性の管理の並びのまま（並べ直しは安定な並べ替え）
        var ordered = SortFields.OrderBy(field => SortField.OrderOf(field.Kind)).ToList();
        SortFields.Clear();
        foreach (var field in ordered)
        {
            SortFields.Add(field);
        }

        // 組み直しで参照が変わるので、同じ意味の項目に繋ぎ直す。見つからなければ既定（カテゴリ）——並べ直したので先頭は名前になった。
        // 既定に戻すときは向きも既定にする（消した属性の「高い順」を引き継ぐと「BOOTHの逆順」になる）
        RelinkSort();

        // 素体の所属はアバターの管理で変わる。索引は次の絞り込みで作り直す
        _compatibility = null;
        _avatarRegistry = null;
        _moduleSourcesReady = true;
        RefreshModuleSources();

        // 登録簿を読み直す（読み込みの後・マスタの変更の後）。管理画面の検索欄も同じ事実を借りているので、絞り直してもらう
        _main?.NoteSearchFactsChanged();
    }

    /// <summary>
    /// マスタだけが変わったときに、絞り込みの選択肢を作り直す。
    ///
    /// 並べ替えや追加は商品に触らないので、全件の読み直しまでは要らない。
    /// これを呼ばないと、タグの管理で並べ替えても検索画面が古い並びのままになる。
    /// </summary>
    public void RefreshFacets()
    {
        BuildFacets();
        ApplyFilters();
    }
}

using System.Collections.ObjectModel;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.App.ViewModels;

/// <summary>検索画面：絞り込みのモジュール（ユーザ案 2026-09-15・`docs/history/search-redesign.md`）</summary>
public sealed partial class SearchViewModel
{
    private readonly Dictionary<SearchModuleKind, SearchModuleMenuEntry> _moduleMenuEntries = [];

    /// <summary>候補の元（全商品・マスタ）を読み終えたか。読む前に候補を入れると、戻した値（属性など）が「候補に無い」として外れる。</summary>
    private bool _moduleSourcesReady;

    /// <summary>非表示の商品を出すか。絞り込み1回ぶんの間だけ持つ。</summary>
    private bool _allowsHidden;

    private int _hiddenCount;
    private int _moduleSaveToken;
    private bool _loadingModifications;

    /// <summary>改変が変わった回数。読み始めに控え、読み終えたときに違えば、変わる前に読んだ結果なので捨てて読み直す。</summary>
    private int _modificationsGeneration;

    /// <summary>
    /// 改変が変わり、持っている控えが古い。読み直す間も古い控えで照らす（null に戻すと、裏で読む間だけ改変の条件が0件・
    /// 「改変に使った回数」の並びが崩れる。前の版は読み直しが同期で終わり、この間が無かった）
    /// </summary>
    private bool _modificationsStale;

    private SearchModuleContext? _moduleContext;

    /// <summary>追加してある条件。並びは追加した順。</summary>
    public ObservableCollection<SearchModule> Modules { get; } = [];

    /// <summary>「条件を追加」のメニュー。見出しの下に条件が並ぶ（同じ条件が2つの見出しに出ることがある）。</summary>
    public IReadOnlyList<SearchModuleMenuHeading> ModuleMenu { get; private set; } = [];

    /// <summary>種類で決まる見出し（起動時に1回作る）。保存した検索の見出しは、保存した検索が変わるたびに足し直す。</summary>
    private IReadOnlyList<SearchModuleMenuHeading> _baseModuleMenu = [];

    public bool HasModules => Modules.Count > 0;

    /// <summary>
    /// 前回の条件を戻す。**値まで戻す**（ユーザ判断 2026-09-16 Q10）。
    /// 一度も保存していなければ最低限の条件（所持・ユーザタグ・対応アバター）で始める（Q9）。
    /// </summary>
    private void InitializeModules(IReadOnlyList<SearchModuleState>? saved)
    {
        foreach (var info in SearchModuleCatalog.All)
        {
            // メニューから足したときだけ、足した条件へ画面を送って止まる（人が足した物をすぐ触れるように）
            // （?. で呼ぶと、聞き手がいないときに引数の AddModule ごと飛ばされるので、足してから知らせる）
            _moduleMenuEntries[info.Kind] = new SearchModuleMenuEntry(info, kind =>
            {
                // 候補は足すたびに読み直す（プロジェクトの開け閉めは、この画面の外で変わる）
                if (kind == SearchModuleKind.UnityProjectContents)
                {
                    ForgetUnityProjects();
                }

                var added = AddModule(kind);
                ModuleAdded?.Invoke(added);
                if (added is ListModule { Kind: SearchModuleKind.UnityProjectContents })
                {
                    // 開いているプロジェクトのボタンを並べるために見直す。チェックはスイッチの写しなので、足しただけでは入れない
                    // （ユーザ判断 2026-11-25・案A。前は既定で入れていたが、それだとスイッチまで勝手にオンになる）
                    RefreshOpenProjectsAsync().Forget();
                }
            });
        }

        // 見出しの中は意味のまとまりの順に並べ、まとまりの間に区切り線を入れる（ユーザ判断 2026-09-16・案1）
        _baseModuleMenu = SearchModuleCatalog.Menu
            .Select(layout => new SearchModuleMenuHeading(
                layout.Title,
                layout.Groups
                    .SelectMany((group, index) => (index == 0 ? [] : new object[] { new SearchModuleMenuSeparator() })
                        .Concat(group.Select(kind => (object)_moduleMenuEntries[kind])))
                    .ToList()))
            .ToList();
        RebuildModuleMenu();

        if (saved is null)
        {
            foreach (var kind in SearchModuleCatalog.Defaults)
            {
                AddModule(kind, apply: false);
            }

            // 既定で出しておく条件は、足しただけでは絞らない形で始める。選ぶ形の条件は、人が足したときの既定が
            // 先頭（お気に入りなら「お気に入りのみ」）なので、そのままだと初めて開いた検索が0件になっていた
            // （2026-09-30。既定に「お気に入り」を入れた 2026-09-29 から。窓を出さずに描く台の場面で見つかった）
            foreach (var module in Modules.OfType<ChoiceModule>())
            {
                module.Clear();
            }
        }
        else
        {
            foreach (var state in saved)
            {
                // 読めない種類（名前を変えた・無くした）は黙って飛ばす。v1.0.0 より前に変えた名前の読み替えは作らない（配った版の種類の名前は変えていない）。
                // 1つまでの種類が2つ書かれていたら、2つ目は飛ばす（手で直した JSON。報告は要らない画面の状態）。
                // 並びは保存した並びのまま（設定の「同じ種類のすぐ下」は、人が新しく足すときの決まり）
                if (Enum.TryParse<SearchModuleKind>(state.Kind, out var kind) && SearchModuleCatalog.Has(kind)
                    && (SearchModuleCatalog.Of(kind).AllowsMany || Modules.All(module => module.Kind != kind)))
                {
                    AddModule(kind, state, apply: false, atEnd: true);
                }
            }
        }

        RefreshModuleMenu();
    }

    /// <summary>メニューから条件を足した。画面がその条件へ送り、入力欄に止まる。</summary>
    public event Action<SearchModule>? ModuleAdded;

    /// <summary>
    /// 条件を足す。1つまでの種類が既にあれば、それを返す（足さない）。
    /// 位置は既定で一番下、設定「追加する条件を同じ種類の条件のすぐ下に置く」なら同じ種類のそば（<see cref="SearchModuleOrder.InsertIndex"/>）。
    /// 設定は足すたびに今の値を読む（変えたら次に足すときから効く。今ある並びは動かさない）。
    /// </summary>
    /// <param name="atEnd">保存した並びを戻すとき。設定によらず一番下に積む。</param>
    private SearchModule AddModule(SearchModuleKind kind, SearchModuleState? state = null, bool apply = true, bool atEnd = false)
    {
        if (!SearchModuleCatalog.Of(kind).AllowsMany && Modules.FirstOrDefault(module => module.Kind == kind) is { } existing)
        {
            return existing;
        }

        var module = CreateModule(kind);
        if (state is not null)
        {
            module.Load(state);
        }

        module.Changed += OnModuleChanged;

        // 畳んだ・開いたは結果を変えないので、絞り直さずに状態だけ書く
        module.ViewChanged += SaveModulesLater;
        module.RemoveCommand = new RelayCommand(() => RemoveModule(module));
        module.GroupKindsCommand = GroupModulesCommand;
        module.MoveUpCommand = new RelayCommand(() => MoveModuleBy(module, -1), () => Modules.IndexOf(module) > 0);
        module.MoveDownCommand = new RelayCommand(
            () => MoveModuleBy(module, +1),
            () => Modules.IndexOf(module) is var index && index >= 0 && index < Modules.Count - 1);
        var index = atEnd
            ? Modules.Count
            : SearchModuleOrder.InsertIndex(Modules.Select(entry => entry.Kind).ToList(), kind, _services.Settings.PlaceNewConditionNearSameKind);
        Modules.Insert(index, module);
        RenumberModules();
        RefreshModuleSource(module);
        RefreshModuleMenu();

        if (apply)
        {
            SaveModulesLater();
            ApplyFilters();
        }

        return module;
    }

    /// <summary>
    /// 条件の順番を入れ替える（ドラッグ・ユーザ指示 2026-09-16）。よく触る条件を上に置けるようにするため。
    /// 結果は変わらないので絞り直さない。順番は状態に残る。
    /// </summary>
    public void MoveModule(SearchModule moved, SearchModule target, bool after)
    {
        var from = Modules.IndexOf(moved);
        var to = Modules.IndexOf(target);
        if (from < 0 || to < 0 || ReferenceEquals(moved, target))
        {
            return;
        }

        // 抜いた分だけ落とし先がずれる（自分より後ろへ動かすとき）
        var destination = after ? to + 1 : to;
        if (destination > from)
        {
            destination--;
        }

        if (destination != from)
        {
            Modules.Move(from, destination);
            AfterReorder();
        }
    }

    /// <summary>
    /// 条件のメニューの「上へ移動」「下へ移動」（D9）。キーボードからも並べ替えられるようにする（前はドラッグだけ）。
    /// 動かした条件は枠が作り直されるので、その条件の「…」に止まり直してもらう。
    /// </summary>
    public void MoveModuleBy(SearchModule module, int delta)
    {
        var from = Modules.IndexOf(module);
        var to = from + delta;
        if (from < 0 || to < 0 || to >= Modules.Count)
        {
            return;
        }

        Modules.Move(from, to);
        AfterReorder();
        ModuleFocusRequested?.Invoke(module);
    }

    /// <summary>並びを変えた後。結果は変わらないので絞り直さない（要約の並びだけ変わる）。並びは状態に残す。</summary>
    private void AfterReorder()
    {
        RenumberModules();
        SaveModulesLater();
        OnPropertyChanged(nameof(FilterSummary));
    }

    /// <summary>
    /// 画面に「この条件の『…』へ止まり直して」と頼む。並べ替え・外すで枠が作り直されると、キーボードの止まり先が消えるため
    /// （`ui-input.md`「止まっていた行が消えたら」）。外したときは次の条件、最後なら前の条件。条件が無くなれば null。
    /// </summary>
    public event Action<SearchModule?>? ModuleFocusRequested;

    private void RemoveModule(SearchModule module)
    {
        var index = Modules.IndexOf(module);
        module.Changed -= OnModuleChanged;
        module.ViewChanged -= SaveModulesLater;
        Modules.Remove(module);
        RenumberModules();
        RefreshModuleMenu();
        SaveModulesLater();
        ApplyFilters();

        if (index >= 0)
        {
            ModuleFocusRequested?.Invoke(Modules.Count == 0 ? null : Modules[Math.Min(index, Modules.Count - 1)]);
        }
    }

    /// <summary>
    /// 同じ種類の何番目かを振り直す（読み上げの名前と ID の番号・D7）。並びの位置から毎回求める。
    /// 上へ／下へ移動が押せるかも並びで変わるので、ここで知らせる。
    /// </summary>
    private void RenumberModules()
    {
        var seen = new Dictionary<SearchModuleKind, int>();
        foreach (var module in Modules)
        {
            seen[module.Kind] = seen.GetValueOrDefault(module.Kind) + 1;
            module.Ordinal = seen[module.Kind];
        }

        RelayCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// 他の画面から条件を渡すとき：その種類の**いちばん上**の条件に入れる。無ければ足し、切ってあれば入れる。絞り直しは呼ぶ側がまとめて1回。
    /// 入口は値を戻してから来るので、同じ種類の2つ目以降も空になっていて、絞るのは入れた1つだけ（D5）。
    /// 2つ目以降の空の条件は残す（人が足した物を勝手に消さない。クリアと同じ考え方）。
    /// </summary>
    private T EnsureModule<T>(SearchModuleKind kind)
        where T : SearchModule
    {
        var module = Modules.FirstOrDefault(entry => entry.Kind == kind) ?? AddModule(kind, apply: false);
        module.SetEnabledQuietly(true);
        return (T)module;
    }

    private void OnModuleChanged()
    {
        SaveModulesLater();
        ApplyFilters();
    }

    /// <summary>
    /// 「条件を追加」の見出しを作り直す：種類の見出しの後に「保存した検索」（ユーザ判断 2026-11-27）。
    /// 一覧と同じ並び（フォルダの外 → フォルダごと）で、フォルダの間に区切り線を引く。保存した検索はフォルダを段にせず、名前の頭に付けて分かるようにする。
    /// 設定の画面がプラグインの並べ方を変えた時にも呼ぶ（メニューは先に作って持つため）
    /// </summary>
    internal void RebuildModuleMenu()
    {
        var entries = new List<object>();
        string? folder = null;
        foreach (var entry in SavedSearches.Grouped(_saved).Where(entry => entry.IsNamed))
        {
            var name = entry.Name!;
            var entryFolder = SavedSearches.FolderOf(entry);
            if (entries.Count > 0 && !SavedSearches.SameFolder(folder, entryFolder))
            {
                entries.Add(new SearchModuleMenuSeparator());
            }

            folder = entryFolder;
            entries.Add(new SearchModuleMenuEntry(
                entryFolder is null ? name : $"{entryFolder} ／ {name}",
                "この保存した検索に当てはまる商品で絞ります。",
                () => AddSavedSearchModule(name)));
        }

        if (entries.Count == 0)
        {
            entries.Add(new SearchModuleMenuEntry("保存した検索はありません", "検索を保存すると、ここから条件に使えます。", null));
        }

        ModuleMenu = [.. _baseModuleMenu, .. ExtensionMenu(), new SearchModuleMenuHeading(SearchModuleCatalog.SavedSearch, entries)];
        OnPropertyChanged(nameof(ModuleMenu));
    }

    /// <summary>
    /// 見出し「プラグイン」：ソフトごと（ソフトの名前の順）に、検索に使える欄（search を付けた欄のうち、ExtensionCondition.IsSearchable の型）を宣言の順に並べる。
    /// 既定はソフトの名前の段を1つ挟み、その下に欄の名前だけを並べる（右クリックの「プラグイン ▸ ソフト ▸ …」と同じ形。ユーザ判断 2026-12-05）。
    /// 設定 <see cref="AppSettings.FlatPluginConditionMenu"/> を入れると前の形：段を挟まず「ソフトの名前：欄の名前」で並べ、ソフトの間に区切り線を引く。
    /// 使える欄が1つも無ければ見出しごと出さない（ソフトをつないでいない人のメニューを長くしない）
    /// </summary>
    private IEnumerable<SearchModuleMenuHeading> ExtensionMenu()
    {
        var view = _services.Store.Extensions.SearchIndex.Current;
        var flat = _services.Settings.FlatPluginConditionMenu;
        var entries = new List<object>();
        var groups = view.Namespaces
            .Select(pair => (Namespace: pair.Key, Software: view.Labels.GetValueOrDefault(pair.Key) ?? pair.Key, Fields: pair.Value.Values
                .Where(field => field is { Values: not null, Field.Search: true } && ExtensionCondition.IsSearchable(field.Field.Type))
                .OrderBy(field => field.Order)
                .Select(field => (field.Field.Key, Label: field.Field.Label.Trim().Length > 0 ? field.Field.Label.Trim() : field.Field.Key, Group: GroupOf(field.Field)))
                .ToList()))
            .Where(group => group.Fields.Count > 0)
            .OrderBy(group => group.Software, StringComparer.CurrentCulture);
        foreach (var group in groups)
        {
            if (flat && entries.Count > 0)
            {
                entries.Add(new SearchModuleMenuSeparator());
            }

            // 段を挟む時は、欄の名前の前のソフトの名前を外す（段の名前で分かる）
            var prefix = flat ? $"{group.Software}：" : string.Empty;
            List<object> lines = flat ? entries : [];

            // group にまとめた欄は、まとまりの最初の欄の位置に1つだけ並べ、単独の欄の並びからは外す（spec「欄をまとめる（group）」）
            var groupsShown = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in group.Fields)
            {
                if (field.Group is { } groupName)
                {
                    if (groupsShown.Add(groupName))
                    {
                        var groupReference = ExtensionCondition.Reference(group.Namespace, groupName);
                        lines.Add(new SearchModuleMenuEntry(
                            prefix + groupName,
                            "このソフトが記録した値をまとめて絞ります。",
                            () => AddExtensionGroupModule(groupReference),
                            SearchModuleKind.ExtensionGroup));
                    }

                    continue;
                }

                var reference = ExtensionCondition.Reference(group.Namespace, field.Key);
                lines.Add(new SearchModuleMenuEntry(
                    prefix + field.Label,
                    "このソフトが記録した値で絞ります。",
                    () => AddExtensionModule(reference),
                    SearchModuleKind.Extension));
            }

            if (!flat)
            {
                entries.Add(new SearchModuleMenuSubmenu(group.Software, lines));
            }
        }

        return entries.Count == 0 ? [] : [new SearchModuleMenuHeading(SearchModuleCatalog.OtherSoftware, entries)];
    }

    private void AddExtensionModule(string reference)
    {
        var added = AddModule(SearchModuleKind.Extension, new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = [reference] });
        ModuleAdded?.Invoke(added);
    }

    /// <summary>
    /// 欄が group の行になるなら、そのまとまりの名前（前後の空白を除く）。判定は Core の <see cref="ExtensionGroupCondition.BelongsTo"/> と同じ式にし、
    /// メニューで単独から外した欄が必ず部品の行に出るようにする
    /// </summary>
    private static string? GroupOf(ExtensionField field)
        => field.Group?.Trim() is { Length: > 0 } name && ExtensionGroupCondition.BelongsTo(field, name) ? name : null;

    private void AddExtensionGroupModule(string reference)
    {
        var added = AddModule(SearchModuleKind.ExtensionGroup, new SearchModuleState { Kind = nameof(SearchModuleKind.ExtensionGroup), Choice = reference });
        ModuleAdded?.Invoke(added);
    }

    // 画面のスレッドへ回した数え直しの印（1：部品と結果・2：メニューも）。何度来ても1回にまとめる
    private int _extensionRefreshQueued;

    /// <summary>
    /// ほかのソフトの欄の姿が変わった（読み終えた・宣言を書き換えた。裏のスレッドで来る。宣言の後と名前空間ごとに何度も来る）。
    /// メニューは宣言だけで決まるので、ここでだけ作り直す
    /// </summary>
    private void OnExtensionsLoaded() => QueueExtensionRefresh(2);

    /// <summary>
    /// 値が書かれた（裏のスレッドや商品の錠の中からも来る。置き場は読まずに回すだけ）。範囲の端・件数・結果が変わり得るので、部品と結果を数え直す
    /// </summary>
    private void OnExtensionValuesChanged(ExtensionValueChange change) => QueueExtensionRefresh(1);

    /// <summary>画面のスレッドへ1回にまとめて回す（読み込み中は当たらなかった・値が変わったので、使っていれば結果が変わる）。</summary>
    private void QueueExtensionRefresh(int level)
    {
        int queued;
        do
        {
            queued = Volatile.Read(ref _extensionRefreshQueued);
            if (queued >= level)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref _extensionRefreshQueued, level, queued) != queued);

        if (queued != 0)
        {
            // 既に回してある（印を上げたので、回した先がメニューも作り直す）
            return;
        }

        _dispatcher.InvokeAsync(() => RefreshExtensionModules(Interlocked.Exchange(ref _extensionRefreshQueued, 0) >= 2));
    }

    internal void RefreshExtensionModules(bool menu = true)
    {
        if (menu)
        {
            RebuildModuleMenu();
        }

        var used = false;
        foreach (var module in Modules.OfType<ExtensionModule>())
        {
            module.RefreshSource();
            used |= module.IsEnabled;
        }

        foreach (var module in Modules.OfType<ExtensionGroupModule>())
        {
            module.RefreshSource();
            used |= module.IsEnabled;
        }

        // 編集状況の項目に並ぶ editable の欄も、宣言と読み込みで変わる。欄を入れていなくても、新しく並んだ項目の数を出すために数え直す
        foreach (var module in Modules.OfType<UneditedModule>())
        {
            module.RefreshSource();
            used |= module.IsEnabled;
        }

        if (used)
        {
            ApplyFilters();
        }
    }

    private void AddSavedSearchModule(string name)
    {
        var added = AddModule(SearchModuleKind.SavedSearch, new SearchModuleState { Kind = nameof(SearchModuleKind.SavedSearch), Items = [name] });
        ModuleAdded?.Invoke(added);
    }

    /// <summary>保存した検索が変わった：メニューを作り直し、条件の欄の出し分けを知らせ直し、使っていれば絞り直す（中身で当てるので結果が変わる）</summary>
    private void RefreshSavedSearchModules()
    {
        RebuildModuleMenu();
        var used = false;
        foreach (var module in Modules.OfType<SavedSearchModule>())
        {
            module.RefreshSource();
            used |= module.IsActive;
        }

        if (used)
        {
            ApplyFilters();
        }
    }

    private void RefreshModuleMenu()
    {
        foreach (var (kind, entry) in _moduleMenuEntries)
        {
            entry.IsAvailable = SearchModuleCatalog.Of(kind).AllowsMany || Modules.All(module => module.Kind != kind);
        }

        OnPropertyChanged(nameof(HasModules));
    }

    private RelayCommand? _groupModules;

    /// <summary>
    /// パネルの見出しのメニューの「同じ種類の条件を隣に並べる」（ユーザ判断 2026-10-01・案の §5）。
    /// 押したときに1回だけ並べ替える（常にまとまった形を保つのではない）。結果を変えないので絞り直さない。並びは覚える。戻す手段は付けない。
    /// 分かれている種類が無いときは押せない。
    /// </summary>
    public RelayCommand GroupModulesCommand => _groupModules ??= new RelayCommand(GroupModules, () => !ModulesGrouped);

    /// <summary>同じ種類の条件がもう隣に並んでいるか（並べても変わらない）。</summary>
    public bool ModulesGrouped => SearchModuleOrder.IsGrouped(Modules.Select(module => module.Kind).ToList());

    private void GroupModules()
    {
        var order = SearchModuleOrder.GroupByKind(Modules.Select(module => module.Kind).ToList());
        var wanted = order.Select(index => Modules[index]).ToList();

        // 作り直さず、動かすだけで合わせる（枠を作り直すと、入力の途中の値やフォーカスが消える）
        for (var target = 0; target < wanted.Count; target++)
        {
            var current = Modules.IndexOf(wanted[target]);
            if (current != target)
            {
                Modules.Move(current, target);
            }
        }

        AfterReorder();
    }

    /// <summary>
    /// 条件を画面の状態に書く。打つたびに書かず、止まってから1回（スライダを動かす間に何十回も書かない）。
    /// 要約は書かない（計算で出せる値）。
    /// </summary>
    private void SaveModulesLater()
    {
        var token = ++_moduleSaveToken;
        Task.Delay(500).ContinueWith(
            _ => RunOnUiThread(() =>
            {
                // 後から変わった（そちらが書く）か、閉じる前の書き切りがもう書いた
                if (token != _moduleSaveToken || token == _moduleSavedToken)
                {
                    return;
                }

                SaveModulesNowAsync().Forget();
            }),
            TaskScheduler.Default);
    }

    /// <summary>今の条件を書いた所までの印。<see cref="_moduleSaveToken"/> と違えば、まだ書いていない変更がある。</summary>
    private int _moduleSavedToken;

    private Task SaveModulesNowAsync()
    {
        _moduleSavedToken = _moduleSaveToken;
        var states = Modules.Select(module => module.Save() with { Summary = null }).ToList();
        return _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.ChangeUiState(
            state => state with { SearchModules = states }));
    }

    /// <summary>
    /// 待っている条件の保存を今書く。閉じる前に主画面が呼ぶ（2026-09-30。条件を変えて0.5秒以内に閉じると、
    /// 遅らせた保存が走る前にアプリが終わり、その変更だけが次の起動に残らなかった）。画面のスレッドで呼ぶ
    /// </summary>
    public Task FlushModulesAsync()
        => _moduleSavedToken == _moduleSaveToken ? Task.CompletedTask : SaveModulesNowAsync();

    private AvatarRegistry AvatarRegistryForSearch() => _avatarRegistry ??= _services.Store.Avatars.Load();

    /// <summary>
    /// 検索欄の記法（<c>avatar:</c>・<c>has:update</c>）が見る事実。素体の索引は絞り込みの条件と同じ物を使う。
    /// タグの管理・属性の管理の検索欄も、これを借りて同じ答えにする（登録簿と未読の表は検索画面が読み直しのたびに保っている）
    /// </summary>
    internal SearchFacts CreateSearchFacts() => new(
        () => _compatibility ??= AvatarCompatibilityIndex.Build(AvatarRegistryForSearch()),
        AvatarRegistryForSearch,
        HasUnreadUpdate);

    /// <summary>絞り込み1回ぶんの材料。</summary>
    internal SearchModuleContext CreateModuleContext() => new(
        () => _compatibility ??= AvatarCompatibilityIndex.Build(AvatarRegistryForSearch()),
        _modificationUsage ?? ModificationUsage.Empty,
        _recentTimes ?? RecentTimes.Empty,
        _services.Volumes.Current,
        Clock())
    {
        Items = _allItems,
        FavoriteShops = _favoriteShops,
        UnreadUpdateKinds = UnreadUpdateKinds,
        IsAwaitingDetection = itemId => _main?.IsAwaitingDetection(itemId) == true,
        ProjectContains = ProjectContains,
        UseDetectedVariationTargets = _services.Settings.UseDetectedVariationTargets,
        IncludeUnconfirmedConversion = _services.Settings.IncludeUnconfirmedConversion,
        // 変わっていなければ読み直さない（共有の写し）ので、条件を組むたびに読んでよい
        ConversionPairs = _services.Store.ConversionPairs.Load().Pairs,
        Extensions = _services.Store.Extensions.SearchIndex.Current,

        // 条件「保存した検索」：一覧に読んだ並びと、今の検索と同じ文字の照らし方（検索用の文字列・記法の材料・組めている索引だけの別表記）
        SavedSearches = _saved,
        Haystack = item => _haystacks.TryGetValue(item.Id, out var haystack) ? haystack : null,
        Facts = _searchFacts ??= CreateSearchFacts(),
        WidenText = _services.Bridge.IsAvailable && _bridgeOptions.Any
            ? node => _services.Bridge.WidenLoaded(node, _bridgeOptions)
            : null,
    };

    /// <summary>種類ごとの照らし方（Core の一覧表。API と同じ物）を、選ぶ条件の形で渡す。選ぶ条件の照らし方は材料を使わない。</summary>
    private static Func<ItemRecord, string, bool, bool> ChoiceMatches(SearchModuleKind kind)
    {
        var matches = SearchModuleConditions.ChoiceOf(kind)!.Matches;
        return (item, key, flag) => matches(item, SearchModuleContext.Unused, key, flag);
    }

    /// <summary>
    /// 条件「プロファイル」の欄1つ（変換元・変換先）。候補・札は対応アバターと同じ部品で、照らすのは持ち主（<see cref="ProfileModule"/>）。
    /// この部品の照らし方は使わない（向きを持たないため）
    /// </summary>
    private ListModule ProfileSide(string placeholder) => new(SearchModuleKind.Profile, allowsAnd: false, placeholder,
        "アバターがまだ見つかっていません。アバターの管理から検出できます。", (_, _, _, _) => false)
    {
        IconSelector = AvatarIconSelector,
        ChipIconSelector = AvatarChipIconSelector,
        HoverIconSelector = AvatarHoverIconSelector,
        InfoSelector = text => _avatarSuggestInfo.GetValueOrDefault(text),
        GroupHeadings = AvatarSuggestionText.Headings,
        OpenOf = AvatarChipOpen,
    };

    /// <summary>avatarList の節の札と候補に、対応アバターと同じ絵と群を付ける。</summary>
    private ExtensionModule ExtensionModuleWithAvatars(ExtensionModule module)
    {
        module.Avatars.IconSelector = AvatarIconSelector;
        module.Avatars.ChipIconSelector = AvatarChipIconSelector;
        module.Avatars.HoverIconSelector = AvatarHoverIconSelector;
        module.Avatars.InfoSelector = text => _avatarSuggestInfo.GetValueOrDefault(text);
        module.Avatars.GroupHeadings = AvatarSuggestionText.Headings;
        return module;
    }

    private static Func<ItemRecord, SearchModuleContext, string, bool, bool> ListMatches(SearchModuleKind kind)
        => SearchModuleConditions.ListOf(kind)!.Matches;

    /// <summary>候補・スライダの右端・使えない理由を入れ直す（読み込み・マスタの変更のあと）。</summary>
    private void RefreshModuleSources()
    {
        foreach (var module in Modules.ToList())
        {
            RefreshModuleSource(module);
        }
    }

    private void RefreshModuleSource(SearchModule module)
    {
        // R-18 は設定を優先する（ユーザ判断 Q11）。設定で隠しているときに「R-18のみ」を選べても0件になるだけなので、理由を書いて使わない
        module.DisabledReason = module.Kind == SearchModuleKind.Adult && !_services.Settings.ShowAdult
            ? "設定でR-18 の商品を隠しているため使えません。設定の「R-18 の商品を表示する」をオンにしてください。"
            : null;

        if (!_moduleSourcesReady)
        {
            return;
        }

        switch (module)
        {
            case ListModule list:
                list.SetSuggestions(CandidatesFor(list.Kind));
                if (list.Kind == SearchModuleKind.UnityProject)
                {
                    ShowModificationsWaiting();
                }

                break;
            case ProfileModule profile:
                profile.Source.SetSuggestions(CandidatesFor(SearchModuleKind.Profile));
                profile.Destination.SetSuggestions(CandidatesFor(SearchModuleKind.Profile));
                break;
            case AttributeModule attribute:
                attribute.SetNames(_attributeNames);
                attribute.RefreshHistograms();
                break;
            case ModificationModule modification:
                SetModificationSources(modification);
                break;
            case UserTagModule userTag:
                userTag.SetMasters(_services.Store.UserTags.Load().Tops
                    .Select(top => (top.Name, (IReadOnlyList<string>)top.Subs.Select(sub => sub.Name).ToList())));
                break;
            case RangeModule range:
                range.RefreshBounds();
                break;
            case DateModule date:
                date.RefreshBounds();
                break;
            case ExtensionModule extension:
                // avatarList の節の候補は対応アバターと同じ（ほかの節の候補は欄の宣言と値から部品が作る）
                extension.Avatars.SetSuggestions(AvatarCandidates());
                break;
            case RecentModule recent:
                recent.SetRecords(_services.Recent.AllTimes(), _allItems, Clock());
                recent.IsSortedByThis = IsSortedBy(recent.SelectedKind);
                break;
        }
    }

    /// <summary>
    /// 今の時刻。「最近」の日数（帯と照合）はこれで数える。試験は日をまたいでも同じ答えになるよう差し替える
    /// （時計に左右される試験を書かない決め事・`docs/dev/app-tests.md`）。
    /// </summary>
    internal Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.Now;

    /// <summary>
    /// 「最近」の帯と「新しい順に並べる」の押せるかを、今の足跡と表示順に合わせる。絞り直しのたびに呼ぶ
    /// （商品ページを開くと足跡が増え、表示順は欄からも変わる）。足跡が前と同じ入れ物で同じ日なら、帯は数え直さない。
    /// </summary>
    private void RefreshRecentModules()
    {
        foreach (var recent in Modules.OfType<RecentModule>())
        {
            recent.SetRecords(_recentTimes ?? _services.Recent.AllTimes(), _allItems, _moduleContext?.Now ?? Clock());
            recent.IsSortedByThis = IsSortedBy(recent.SelectedKind);
        }
    }

    private bool IsSortedBy(Core.Services.RecentKind kind) => _sort.Descending && RecentKindOf(_sort.Kind) == kind;

    /// <summary>
    /// 「最近」の条件の「新しい順に並べる」（ユーザ判断 2026-10-06）。表示順をその記録の項目・新しい順にする。絞り込みはそのまま
    /// （取り込みの結果から来る <see cref="ShowRecentlyAddedFirst"/> は値を戻すが、こちらは絞った上での順を見たい）。
    /// </summary>
    internal void SortByRecent(Core.Services.RecentKind kind)
    {
        var kindOfSort = kind switch
        {
            Core.Services.RecentKind.Added => SortKind.RecentlyAdded,
            Core.Services.RecentKind.Viewed => SortKind.RecentlyViewed,
            _ => SortKind.RecentlyUsed,
        };

        if (SortFields.FirstOrDefault(field => field.Kind == kindOfSort) is not { } field)
        {
            return;
        }

        _sortField = field;
        OnPropertyChanged(nameof(SortField));
        OnPropertyChanged(nameof(AscendingLabel));
        OnPropertyChanged(nameof(DescendingLabel));
        Sort = field.ToOption(descending: true);
        OnPropertyChanged(nameof(SortsDescending));
        OnPropertyChanged(nameof(SortsAscending));
    }

    private IEnumerable<(string Text, string Key)> CandidatesFor(SearchModuleKind kind) => kind switch
    {
        // カテゴリは親（「3Dモデル」など）でも選べる。子だけだと1商品に1つなので AND が意味を持たない
        SearchModuleKind.Category => _allItems
            .SelectMany(item => new[] { item.CategoryName, item.Booth.Category?.ParentName })
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .Distinct(StringComparer.CurrentCulture)
            .OrderBy(name => name, StringComparer.CurrentCulture)
            .Select(name => (name, name)),
        SearchModuleKind.BoothTag => _boothTagNames.Select(name => (name, name)),
        SearchModuleKind.Shop => ShopCandidates(),
        SearchModuleKind.Avatar or SearchModuleKind.Profile => AvatarCandidates(),
        SearchModuleKind.UnityProject => UnityProjectCandidates(),
        SearchModuleKind.UnityProjectContents => UnityProjectContentsCandidates(),
        SearchModuleKind.Path => FolderTree.AllFolders(_allItems, _services.Volumes.Current).Select(path => (path, path)),
        _ => [],
    };

    /// <summary>
    /// ショップは名前が変わりうるので鍵はサブドメイン。候補の文字にも入れておく（同じ名前のショップを見分ける）。
    /// お気に入りのショップ（ショップ画面の星）を先に、区切り線の後にそれ以外（ユーザ判断 2026-10-06・メモ82）。
    /// 区切りは候補の欄の群で引く（見出しは出さない。星の付いた物が先に並ぶのは見れば分かる）
    /// </summary>
    private IEnumerable<(string Text, string Key)> ShopCandidates()
    {
        _shopSuggestInfo.Clear();
        var shops = _allItems
            .Where(item => item.ShopSubdomain is not null)
            .GroupBy(item => item.ShopSubdomain!, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Name: group.Select(item => item.ShopName).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? group.Key, group.Key))
            .OrderBy(pair => _favoriteShops.Contains(pair.Key) ? 0 : 1)
            .ThenBy(pair => pair.Name, StringComparer.CurrentCulture)
            .ToList();

        foreach (var (name, key) in shops)
        {
            var text = $"{name}（{key}）";
            _shopSuggestInfo[text] = new Controls.SuggestInfo(_favoriteShops.Contains(key) ? 0 : 1, []);
            yield return (text, key);
        }
    }

    private readonly Dictionary<string, Controls.SuggestInfo> _shopSuggestInfo = new(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>ショップの条件の「お気に入りも出す」チェックの文。</summary>
    internal const string FavoriteShopsIncludeLabel = "お気に入りのショップはすべて表示";

    /// <summary>
    /// 対応アバターの候補。並びは 持っているアバター → 共通素体 → 持っていないアバター（ユーザ判断 Q1）。
    /// 共通素体は独立の条件にせず、ここに混ぜる（素体に属するアバターなら、衣装は素体の名前で探すことが多い）。
    /// </summary>
    private IEnumerable<(string Text, string Key)> AvatarCandidates()
    {
        _avatarSuggestInfo.Clear();
        _baseNamesBySuggestion.Clear();
        _avatarIdsBySuggestion.Clear();
        var registry = _services.Store.Avatars.Load();
        var names = AvatarNames.Map(registry.Entries);
        var owned = OwnedItemIds();

        var avatars = registry.Entries
            .Where(AvatarService.IsAvatar)
            .Select(entry => (Entry: entry, Name: names.TryGetValue(entry.ItemId, out var name) ? name : entry.ItemId))
            .OrderBy(pair => pair.Name, StringComparer.CurrentCulture)
            .ToList();

        // 字は設定しだいで名前だけ（既定）か「名前（ID）」。重なりは所持・未所持を合わせた全体で見る（欄の候補は1本の表）
        var labels = AvatarSuggestionText.Labels(avatars.Select(pair => (pair.Entry.ItemId, pair.Name)), _services.Settings.ShowAvatarItemIds);

        bool IsOwned(AvatarRegistryEntry entry) => entry.IsOwnedManually || owned.Contains(entry.ItemId);

        // 群と呼び方は候補の文字から引く（欄の候補は文字の並びで渡るため）。呼び方・商品IDでも当たる照らし方は InfoOf の手掛かり
        (string Text, string Key) AvatarRow(AvatarRegistryEntry entry, string name, int group)
        {
            var text = labels.TextOf(entry.ItemId) ?? name;
            _avatarIdsBySuggestion[text] = entry.ItemId;
            _avatarSuggestInfo[text] = AvatarSuggestionText.InfoOf(entry, name, group);
            return (text, AvatarKey + entry.ItemId);
        }

        // 共通素体ごとにまとめる設定（ユーザ指示 2026-11-04・既定はオン）では、群の中で同じ素体の仲間を隣にし、素体の中は人が並べた順にする。
        // まとまりは名前の順で最初の仲間の位置に置く（素体の無いアバターの名前の並びを崩さない）
        IEnumerable<(AvatarRegistryEntry Entry, string Name)> Clustered(IEnumerable<(AvatarRegistryEntry Entry, string Name)> group)
        {
            var list = group.ToList();
            if (!_services.Settings.GroupAvatarsByBase)
            {
                return list;
            }

            var index = AvatarCompatibilityIndex.For(registry);
            var orders = registry.BaseGroups
                .Where(baseGroup => !baseGroup.Rejected)
                .GroupBy(baseGroup => baseGroup.Name, AvatarBaseNames.Comparer)
                .ToDictionary(baseGroup => baseGroup.Key, baseGroup => baseGroup.First().MemberOrder, AvatarBaseNames.Comparer);
            var placed = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            var result = new List<(AvatarRegistryEntry Entry, string Name)>(list.Count);
            foreach (var pair in list)
            {
                if (index.BaseNameOf(pair.Entry.ItemId) is not { } baseName)
                {
                    result.Add(pair);
                    continue;
                }

                if (!placed.Add(baseName))
                {
                    continue;
                }

                result.AddRange(AvatarBaseOrder.Arrange(
                    orders.GetValueOrDefault(baseName),
                    list.Where(other => AvatarBaseNames.Same(index.BaseNameOf(other.Entry.ItemId), baseName)),
                    other => other.Entry.ItemId,
                    other => IsOwned(other.Entry),
                    other => other.Name));
            }

            return result;
        }

        foreach (var (entry, name) in Clustered(avatars.Where(pair => IsOwned(pair.Entry))))
        {
            yield return AvatarRow(entry, name, AvatarSuggestionText.OwnedGroup);
        }

        // 削除した素体（印の付いたグループ）は候補に出さない。一覧にも照合にも出さない約束で、
        // アバターの記録に同じ名前が残っていても出さない（点検 2026-09-28：削除した素体が候補に出ていた）
        var deleted = registry.BaseGroups.Where(group => group.Rejected)
            .Select(group => group.Name)
            .ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        foreach (var baseName in registry.BaseGroups.Where(group => !group.Rejected).Select(group => group.Name)
            // アバターでない記録（「アバターとして扱わない」にした物）に残った素体名は拾わない
            .Concat(registry.Entries.Where(AvatarService.IsAvatar).Select(entry => entry.BaseName))
            .Where(name => !string.IsNullOrWhiteSpace(name) && !deleted.Contains(name!))
            .Select(name => name!)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(name => name, StringComparer.CurrentCulture))
        {
            var text = $"{baseName}（共通素体）";
            _avatarSuggestInfo[text] = new Controls.SuggestInfo(AvatarSuggestionText.BaseGroup, []);
            _baseNamesBySuggestion[text] = baseName;
            yield return (text, BaseKey + baseName);
        }

        foreach (var (entry, name) in Clustered(avatars.Where(pair => !IsOwned(pair.Entry))))
        {
            yield return AvatarRow(entry, name, AvatarSuggestionText.OtherGroup);
        }
    }

    private readonly Dictionary<string, Controls.SuggestInfo> _avatarSuggestInfo = new(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>候補に出した共通素体の行から素体の名前を引く表（絵を引くため。末尾の「（共通素体）」を切って読まない）。</summary>
    private readonly Dictionary<string, string> _baseNamesBySuggestion = new(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>
    /// 候補・札に出したアバターの字から商品IDを引く表（絵を引くため）。字にIDが無いこと（既定）があるので、字から読み戻さずにここで引く。
    /// 表に無い字（古い「名前（ID）」の札）は形から読む（<see cref="AvatarSuggestionText.IdOf"/>）
    /// </summary>
    private readonly Dictionary<string, string> _avatarIdsBySuggestion = new(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>
    /// 条件「改変」に改変の一覧を入れる（2段の形・ユーザ判断 2026-10-06）。アバターの名前は登録簿の名前、呼び方・正式名でも当たる
    /// （前の候補と同じ <see cref="AvatarSearch"/> の語）。改変を読む前は何もしない（読み終えたらまた呼ばれる）
    /// </summary>
    private void SetModificationSources(ModificationModule module)
    {
        EnsureModificationsLoaded();
        if (_modificationUsage is not { } usage)
        {
            return;
        }

        var entries = _services.Store.Avatars.Load().Entries;
        var names = AvatarNames.Map(entries);
        var entryById = entries.GroupBy(entry => entry.ItemId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        string AvatarName(string id) => names.TryGetValue(id, out var name) ? name : id;

        module.SetSources(
            usage.Records,
            AvatarName,
            id => entryById.TryGetValue(id, out var entry)
                ? AvatarSearch.Hints(entry, AvatarName(id)).Select(hint => hint.Text).ToList()
                : []);
    }

    /// <summary>改変の絵（改変の写真の1枚目 → アバターの絵。改変の一覧・改変を選ぶ窓と同じ決め方）。</summary>
    private System.Windows.Media.ImageSource? ModificationIconOf(ModificationRecord record)
        => ModificationIconPath(record) is { } path ? _thumbnails.LoadForTile(path) : null;

    /// <summary>改変の候補の絵に乗せた時の大きな絵（ユーザ判断 2026-11-20）。乗せた時に初めて読む</summary>
    private System.Windows.Media.ImageSource? ModificationHoverIconOf(ModificationRecord record, Action onLoaded)
        => ModificationIconPath(record) is { } path ? _thumbnails.PeekForCard(path, onLoaded) : null;

    private string? ModificationIconPath(ModificationRecord record)
        => Core.Services.ModificationIcon.PathOf(_services.Paths, record, FindItem(record.AvatarItemId), _services.Settings.ShowRemovedBoothImages);

    /// <summary>アバターの絵（持っていれば商品の1枚目、持っていなければ控えの1枚。対応アバターの候補と同じ）。</summary>
    private System.Windows.Media.ImageSource? AvatarIconOf(string avatarItemId)
        => AvatarIconPath(avatarItemId) is { } path ? _thumbnails.LoadForTile(path) : null;

    /// <summary>アバターの候補の絵に乗せた時の大きな絵（ユーザ判断 2026-11-20）。乗せた時に初めて読む</summary>
    private System.Windows.Media.ImageSource? AvatarHoverIconOf(string avatarItemId, Action onLoaded)
        => AvatarIconPath(avatarItemId) is { } path ? _thumbnails.PeekForCard(path, onLoaded) : null;

    private string? AvatarIconPath(string avatarItemId)
        => Core.Services.AvatarImageSync.IconPath(_services.Paths, avatarItemId, FindItem(avatarItemId), _services.Settings.ShowRemovedBoothImages);

    private IEnumerable<(string Text, string Key)> UnityProjectCandidates()
    {
        EnsureModificationsLoaded();
        return (_modificationUsage ?? ModificationUsage.Empty).Records
            .Where(record => record.HasUnityProject)
            .Select(record => record.UnityProject!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path, StringComparer.CurrentCulture)
            .Select(path => ($"{Core.Models.DisplayText.FolderName(path)}（{path}）", path));
    }

    private const string AvatarKey = SearchModuleConditions.AvatarKey;
    private const string BaseKey = SearchModuleConditions.BaseKey;

    /// <summary>
    /// 対応アバター・プロファイルの札の右クリックの「開く」（ユーザ判断 2026-11-25）。アバターの札はアバターの管理でそのアバターを、
    /// 共通素体の札は共通素体の見方でその素体を選んで開く。移る前の検索は主画面が履歴に積むので、戻る（Alt+←）で今の条件へ戻る。
    /// 押せるかは押す時の登録簿で決める（保存した条件に、消したアバター・素体の鍵が残りうる）
    /// </summary>
    private RelayCommand? AvatarChipOpen(string key)
    {
        if (key.StartsWith(AvatarKey, StringComparison.Ordinal))
        {
            var id = key[AvatarKey.Length..];
            return new RelayCommand(
                () =>
                {
                    if (OpenableAvatar(id))
                    {
                        _main!.ShowAvatarAt(id, null);
                    }
                },
                () => OpenableAvatar(id));
        }

        if (key.StartsWith(BaseKey, StringComparison.Ordinal))
        {
            var name = key[BaseKey.Length..];
            return new RelayCommand(
                () =>
                {
                    // 共通素体の見方は名前の完全一致で選ぶので、登録簿の書き方で渡す（札の鍵は大文字・小文字が違いうる）
                    if (OpenableBase(name) is { } stored)
                    {
                        _main!.ShowAvatarAt(null, stored);
                    }
                },
                () => OpenableBase(name) is not null);
        }

        return null;
    }

    /// <summary>
    /// アバターの管理の一覧にあるアバターか。一覧は「アバター」と「アバターとして扱わない」にした記録で（<c>AvatarService.LoadAsync</c> の絞り方）、
    /// 変換の画面の組の端（<c>CanOpenConversionEnd</c>）と同じく扱わない行も開ける。1件も無い記録・消えた記録は開けない（ユーザ判断 2026-11-25）
    /// </summary>
    internal bool OpenableAvatar(string id)
        => _main is not null
            && _services.Store.Avatars.Load().Entries.Any(entry => entry.ItemId == id && (AvatarService.IsAvatar(entry) || entry.AvatarOverride == false));

    /// <summary>
    /// ショップの札の右クリックの「ショップを開く」（ユーザ判断 2026-11-25）。商品のカードの右クリックと同じ <c>ShowShopAsync</c> で、ショップの中へ移る。
    /// 今の商品に1つも出てこない鍵（保存した条件に残った消えたショップ）は、移っても何も開かないので押せなくする。
    /// お気に入りの「★ …」は札ではない（<see cref="ListModule.IncludeText"/>）ので、ここには来ない
    /// </summary>
    private RelayCommand? ShopChipOpen(string key)
        => new(
            () =>
            {
                if (OpenableShop(key))
                {
                    _main!.ShowShopAsync(key).Forget();
                }
            },
            () => OpenableShop(key));

    private bool OpenableShop(string key)
        => _main is not null && _allItems.Any(item => string.Equals(item.ShopSubdomain, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 共通素体の見方にある素体の、登録簿の書き方。素体の見方に並ぶのは消していないグループだけで、
    /// アバターの記録の素体名だけにある名前（候補には出る）は並ばないので開けない
    /// </summary>
    private string? OpenableBase(string name)
        => _main is null
            ? null
            : _services.Store.Avatars.Load().BaseGroups.FirstOrDefault(group => !group.Rejected && AvatarBaseNames.Same(group.Name, name))?.Name;

    private SearchModule CreateModule(SearchModuleKind kind) => kind switch
    {
        // カテゴリと BOOTHタグは OR だけ（ユーザ判断 2026-10-06・メモ82・メモ84「AND できる必要が無い」）。
        // 「A と B の両方」が要るときは、同じ種類の条件をもう1つ置けば AND になる（条件どうしは AND）
        SearchModuleKind.Category => new ListModule(kind, allowsAnd: false, "カテゴリで絞り込む",
            "カテゴリがまだありません。商品を取り込むと付いてきます。",
            ListMatches(kind)),

        SearchModuleKind.BoothTag => new ListModule(kind, allowsAnd: false, "BOOTHタグで絞り込む",
            "BOOTHタグがまだありません。商品を取り込むと付いてきます。",
            ListMatches(kind)),

        // 1商品に1つなので「すべて（AND）」は意味が無い
        // お気に入りのショップ（ショップ画面の星）は、別の条件にせずここに持つ（ユーザ指示 2026-09-16）。
        // 文は「選んだショップに加えて、お気に入りをすべて出す」と読めるように（メモ82：「お気に入りのショップの商品」は、お気に入りだけに絞るように読めた）。
        // 候補はお気に入りのショップを先に、区切り線の後にそれ以外（メモ82）
        SearchModuleKind.Shop => new ListModule(kind, allowsAnd: false, "ショップ名で絞り込む",
            "ショップの分かる商品がまだありません。",
            ListMatches(kind),
            includeLabel: FavoriteShopsIncludeLabel,
            includeMatches: SearchModuleConditions.ListOf(kind)!.IncludeMatches)
        {
            InfoSelector = text => _shopSuggestInfo.GetValueOrDefault(text),
            OpenOf = ShopChipOpen,
            OpenText = "ショップを開く",
            OpenDisabledTip = "商品にあるショップだけ開けます",
        },

        SearchModuleKind.WishList => new RangeModule(kind, SearchModuleConditions.RangeOf(kind)!.Values, string.Empty)
        {
            AllValuesOf = source => _allItems.SelectMany(item => SearchModuleConditions.RangeOf(kind)!.Values(item, source)),
        },

        SearchModuleKind.Price => new RangeModule(kind, SearchModuleConditions.PriceValues, "円",
            [new ChoiceOption(PaidSource, "払った額"), new ChoiceOption(BoothSource, "BOOTH価格")])
        {
            AllValuesOf = source => _allItems.SelectMany(item => SearchModuleConditions.PriceValues(item, source)),

            // BOOTH の有料販売は100円から。1〜99円はあり得ないので、目盛を取らせない（ユーザ指摘 2026-09-16）
            Floor = 100,

            // 支援用のバリエーションや、販売を止めるためのあり得ない高値を外せるようにする（ユーザ判断 2026-09-16）
            SupportsOutliers = true,

            // 払った額は自分で入れた数なので外れ値は無い（ユーザ判断 2026-10-03・メモ16-③）
            NoOutlierSource = PaidSource,

            // 種類ごとの価格が全部範囲に入る商品だけを探せるようにする（ユーザ判断 2026-10-06・メモ82-6）
            SupportsMatchAll = true,

            // 価格の分からない商品も足せるようにする（ユーザ判断 2026-10-06。既定は切・有料・無料のチェックとは同期しない）
            SupportsUnpriced = true,
            UnpricedLabelOf = source => source == BoothSource ? BoothUnpricedLabel : UnpricedLabel,
        },

        // ユーザ判断 2026-10-06（メモ84・案1）：使う人には非公開も削除も同じなので、販売終了と1つにまとめ、前の切り替え
        // 「非公開・削除された商品も表示する」は外した。仮IDの商品（BOOTHに無い商品）は「両方」のときだけ出す
        SearchModuleKind.EndOfSale => new ChoiceModule(kind,
            [new("ended", "販売終了・非公開"), new("selling", "公開中"), new("both", "両方")],
            "both", ChoiceMatches(kind)),

        SearchModuleKind.PublishedAt => new DateModule(kind, SearchModuleConditions.DateOf(kind)!.Any)
        {
            AllDatesOf = firstOnly => _allItems.SelectMany(item => SearchModuleConditions.DateOf(kind)!.AllDates(item, firstOnly)),
        },

        SearchModuleKind.Adult => new ChoiceModule(kind,
            [new("adult", "R-18のみ"), new("general", "R-18以外のみ"), new("both", "両方")],
            "both", ChoiceMatches(kind)),

        // 「ファイルがすべて見つからない商品は未所持とする」（ユーザ判断 2026-10-06・案A。既定は切＝所持の定義のまま。
        // 文は 2026-10-06 に短くした後、何が見つからないのかが読めないので「ファイルが」を入れた・ユーザ判断 2026-11-20）：
        // 記録のファイル・フォルダが全部見つからない商品は手元に何も無いので、使う人には未所持と同じ。入れると「所持のみ」から外し「未所持のみ」に入れる。
        // 見つからないファイルの条件の「未所持も含める」は別の問い（見つからない商品の中で分ける）なので、そのまま残す
        SearchModuleKind.Owned => new ChoiceModule(kind,
            [new("owned", "所持のみ"), new("unowned", "未所持のみ"), new("both", "両方")],
            "both", ChoiceMatches(kind),
            new ChoiceFlag("ファイルがすべて見つからない商品は未所持とする", Default: false, "ファイルがすべて見つからない商品は未所持", "allMissingIsUnowned",
                new HashSet<string>(StringComparer.Ordinal) { "owned", "unowned" })),

        // 壊れた zip は商品ページの札でしか分からず、取り込みの結果の文は数しか言わない。どの商品かをまとめて出せるようにする
        // （ユーザ判断 2026-09-30）。照合は記録だけ（ItemRecord.HasBrokenArchive）
        SearchModuleKind.BrokenZip => new ChoiceModule(kind,
            [new(BrokenZipKey, "壊れたzipがある"), new("none", "壊れたzipは無い"), new("both", "両方")],
            "both", ChoiceMatches(kind)),

        // 記録の上では持っているが置き場が無いファイル（ユーザ判断 2026-10-04）。カードの印と同じ式（ItemRecord.HasMissingFile）
        // 「未所持も含める」（ユーザ判断 2026-10-06・メモ83・判断7。既定は含める＝前と同じ）：記録のファイル・フォルダが**全部**見つからない商品は、
        // 手元には何も無い＝実際には未所持。切ると、一部だけ見つからない商品に絞れる（カードの札「一部見つからない」と同じ分け方・HasAllFilesMissing）
        SearchModuleKind.MissingFile => new ChoiceModule(kind,
            [new(MissingFileKey, "見つからないファイルがある"), new("none", "見つからないファイルは無い"), new("both", "両方")],
            "both", ChoiceMatches(kind),
            new ChoiceFlag("未所持も含める", Default: true, "ファイルがすべて見つからない商品を除く", "includeUnowned",
                new HashSet<string>(StringComparer.Ordinal) { MissingFileKey })),

        // 仮のIDで登録した商品（BOOTHに無い商品・ローカル登録。ユーザ指示 2026-10-04 メモ31）。カードの「BOOTHで開く」を出さない判定と同じ式（ItemRecord.IsLocalOnly）
        SearchModuleKind.NotOnBooth => new ChoiceModule(kind,
            [new(NotOnBoothKey, "仮のIDで登録した商品"), new("booth", "商品IDで登録した商品"), new("both", "両方")],
            "both", ChoiceMatches(kind)),

        // 要確認に未読の更新がある商品（ユーザ指示 2026-10-02）。カードの札「更新あり」と同じ表（SearchViewModel.Updates）を見る。
        // 既読にすると外れる（表が変わったら絞り直す）。変わった所の種類で絞れる（ユーザ判断 2026-10-06・更新のモジュールの判断）
        SearchModuleKind.Updated => new UpdateNoticeModule(UnreadUpdateKinds),

        // 純三項：「何も絞らない」選択肢を持たない。切るときは条件の切り替えで。
        // 3つで全部の購入記録を覆うので「両方」は持たない（全部選ぶのは外すのと同じ。メモ83）。貰って自分でも買った物は両方に出る。
        // 購入記録は編集画面で入れたときだけできるので、記録の無い商品がいちばん多い。どの選択肢でも
        // 「購入記録の無い商品も含める」で足せる（ユーザ判断 2026-10-06・判断1：既定は切・どの項目でも出す）
        SearchModuleKind.Gift => new ChoiceModule(kind,
            [new("given", "ギフトした"), new("received", "ギフトされた"), new("bought", "購入した")],
            null, ChoiceMatches(kind),
            new ChoiceFlag("購入記録の無い商品も含める", Default: false, "購入記録の無い商品も含める", "includeUnrecorded")),

        // BOOTH のバリエーションの価格だけで分ける（ユーザ判断 2026-10-06・判断2）。使う人が知りたいのは「全部無料で使えるか・支援版があるか」。
        // 前は払った額を優先し、無料と有料の両方がある商品が両方に出ていた。
        // 絞らない選択肢を最後に持つ（ユーザ判断 2026-10-06：真ん中の「無料版と有料版がある」が両方に読めたので、絞らない物は別に最後に置く）。
        // 名前は「すべて」（ユーザ判断 2026-10-06。前は「両方」。選択肢が3つあり、両方では数が合わない）。
        // 価格の無い商品は既定でどれにも入らず、「非公開商品も含む」で足せる（ユーザ判断 2026-10-06「そもそも未設定がないのですね。
        // そうであれば非公開商品も含むという項目にすべきです」）。BOOTH の価格が無いのは、BOOTH の情報を一度も取れていない商品＝IDのまま登録した非公開の商品だけ
        // （一度取れた後に非公開になった商品は、最後に取れた価格で分かれる）。仮IDの商品（BOOTHに無い商品）は BOOTH の物ではなく有料・無料も無いので入れない
        // （販売終了の条件が仮IDの商品を「すべて」のときだけ出すのと同じ）。
        // 既定は切：「すべて無料」に価格の分からない商品が混ざると、無料で使えると読めてしまう（ギフトの「購入記録の無い商品も含める」と同じ形）
        SearchModuleKind.FreePaid => new ChoiceModule(kind,
            [new(AllFreeKey, "すべて無料"), new(FreeAndPaidKey, "無料版と有料版がある"), new(PaidOnlyKey, "有料のみ"), new("both", "すべて")],
            "both", ChoiceMatches(kind),
            new ChoiceFlag(PrivateItemsLabel, Default: false, PrivateItemsLabel, "includePrivate",
                new HashSet<string>(StringComparer.Ordinal) { AllFreeKey, FreeAndPaidKey, PaidOnlyKey })),

        // 大分類 → 小分類の2段（ユーザ指示 2026-09-28）。照合は Core の UserTagCondition
        SearchModuleKind.UserTag => new UserTagModule(),

        // 行ごとの分布の帯（メモ82）。照合（AttributeFilter.Matches）と同じ引き方で値を集める
        SearchModuleKind.Attribute => new AttributeModule { AllValuesOf = name => RatedValues(_allItems, name) },

        // 素体経由は推定なので含めるかを選べるようにする。既定で含めるのは「対応が確認できていないものを既定で隠さない」方針（メモ82 で確かめた）
        SearchModuleKind.Avatar => new ListModule(kind, allowsAnd: true, "名前、ID、素体で絞り込む",
            "アバターがまだ見つかっていません。アバターの管理から検出できます。", ListMatches(kind),
            ListModule.ViaBaseLabel, flagDefault: SearchModuleConditions.ListOf(kind)!.FlagDefault,
            isUnspecified: SearchModuleConditions.ListOf(kind)!.IsUnspecified)
        {
            IconSelector = AvatarIconSelector,
            ChipIconSelector = AvatarChipIconSelector,
            HoverIconSelector = AvatarHoverIconSelector,
            InfoSelector = text => _avatarSuggestInfo.GetValueOrDefault(text),
            GroupHeadings = AvatarSuggestionText.Headings,
            OpenOf = AvatarChipOpen,
            FlagHint = "同じ共通素体を通して対応する商品も含めます。",
        },

        // 変換ツールのプロファイル（ユーザ判断 2026-11-09・案B）。「変換元」（逆方向）と「変換先」（順方向）の2つの欄。
        // 欄の候補は対応アバターと同じ（アバターと共通素体）。何も選ばないときはプロファイルの商品すべて
        SearchModuleKind.SavedSearch => new SavedSearchModule(() => _saved),

        // ほかのソフトの欄（docs/spec/local-api-extensions-search.md）。欄の姿は照らすたびに置き場の索引から読む
        SearchModuleKind.Extension => ExtensionModuleWithAvatars(new ExtensionModule(() => _services.Store.Extensions.SearchIndex.Current)),

        // group にまとめた欄（spec「欄をまとめる（group）」）。単独の欄と同じく、姿は照らすたびに置き場の索引から読む
        SearchModuleKind.ExtensionGroup => new ExtensionGroupModule(() => _services.Store.Extensions.SearchIndex.Current),

        SearchModuleKind.Profile => new ProfileModule(ProfileSide("変換元のアバターか共通素体"), ProfileSide("変換先のアバターか共通素体")),

        SearchModuleKind.Favorite => new ChoiceModule(kind,
            [new("favorite", "お気に入りのみ"), new("other", "お気に入り以外のみ"), new("both", "両方")],
            "both", ChoiceMatches(kind)),

        // 既定は最初の購入（並べ替え・区切りの札と同じ代表の日付）だけで見る。「すべての購入」にすると、購入記録ごとの日付のどれか1つが範囲に入れば当たる
        // （メモ45・2-A。2025年3月に別の種類を買い足した商品が「2025年3月」で出る。ユーザ判断 2026-10-06・判断8）。
        // ファイルの日付では代えない（並べ替えと同じく手で入れた値だけ）
        SearchModuleKind.AcquiredAt => new DateModule(kind, SearchModuleConditions.DateOf(kind)!.Any, SearchModuleConditions.DateOf(kind)!.First!)
        {
            AllDatesOf = firstOnly => _allItems.SelectMany(item => SearchModuleConditions.DateOf(kind)!.AllDates(item, firstOnly)),
        },

        SearchModuleKind.Hidden => new ChoiceModule(kind,
            [new("hidden", "非表示のみ"), new("visible", "表示している商品のみ"), new("both", "両方")],
            "both", ChoiceMatches(kind)),

        // 編集状況（前の「未編集」・ユーザ判断 2026-10-01）。既定はユーザータグが0件（前の決め Q6 と同じ）。
        // 取り込みの③がまだの商品は「未入力のみ」に数えない（編集画面に出てこないため・U8・U10）
        SearchModuleKind.Unedited => new UneditedModule(item => _main?.IsAwaitingDetection(item.Id) == true, () => _services.Store.Extensions.SearchIndex.Current),

        // アバター → 改変の2段（ユーザ判断 2026-10-06。ユーザータグと同じ形）
        SearchModuleKind.Modification => new ModificationModule(AvatarIconOf, ModificationIconOf, AvatarHoverIconOf, ModificationHoverIconOf,
            record => _main?.ShowModification(record))
        {
            OpenAvatar = id => _main?.ShowAvatarAt(id, null),
            CanOpenAvatar = OpenableAvatar,
        },

        // 改変を通してそのプロジェクトに紐付いた商品（ユーザ判断 Q7）。プロジェクトの中身は見ない（開くたびに照らすと重い）
        SearchModuleKind.UnityProject => new ListModule(kind, allowsAnd: true, "プロジェクトの名前で絞り込む",
            "Unityプロジェクトを紐付けた改変がまだありません。",
            ListMatches(kind))
        {
            TrimsMiddle = true,
        },

        // プロジェクトの中に入っている商品（ユーザ判断 2026-11-01）。調べるのは重いので裏で行い、結果はアプリを閉じるまで覚える
        SearchModuleKind.UnityProjectContents => new ListModule(kind, allowsAnd: true, "プロジェクトの名前で絞り込む",
            "Unityプロジェクトが見つかりません。プロジェクトを一度開くと表示されます。",
            ListMatches(kind),
            flagLabel: SameNameFlagLabel)
        {
            TrimsMiddle = true,
            FlagHint = SameNameFlagHint,
            OpenUnitySwitch = new OpenUnitySwitchLink(() => OpenUnityOnly, on => OpenUnityOnly = on, () => CanUseOpenUnity, () => OpenUnityDisabledReason),
            ReloadCommand = new RelayCommand(ReloadProjectContents),
            ChipTextOf = Core.Models.DisplayText.FolderName,
        },

        // 選んだフォルダの子孫を全部含む。含まないと、通過点を選んだとき0件になる。
        // フォルダは比べる形に1回だけ畳み（matchKey）、照らすときは畳んだ形を受ける
        SearchModuleKind.Path => new ListModule(kind, allowsAnd: true, "フォルダの名前で絞り込む",
            "手元にファイルのある商品がまだありません。",
            ListMatches(kind),
            matchKey: SearchModuleConditions.ListOf(kind)!.MatchKey)
        {
            TrimsMiddle = true,
        },

        SearchModuleKind.Recent => new RecentModule { SortRequested = SortByRecent },

        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>
    /// その属性を評価した商品の値（属性の条件の分布の帯）。照合（<see cref="AttributeFilter.Matches"/>）と同じ引き方。
    /// 数を箱に入れずに数える（数千件で1回 240KB を割り当てていた。行を足すたび・読み込みのたびに走る）
    /// </summary>
    private static IEnumerable<int> RatedValues(IEnumerable<ItemRecord> items, string name)
    {
        foreach (var item in items)
        {
            if (item.Local.Attributes.TryGetValue(name, out var value))
            {
                yield return value;
            }
        }
    }

    /// <summary>条件「壊れたzip」の「ある」の鍵。取り込みの結果から入る口（<see cref="ShowOnlyBrokenZip"/>）と同じ物を指す。</summary>
    private const string BrokenZipKey = SearchModuleConditions.BrokenZipKey;

    /// <summary>条件「見つからないファイル」の「ある」の鍵。</summary>
    private const string MissingFileKey = SearchModuleConditions.MissingFileKey;

    /// <summary>条件「登録のしかた」（前の名前は「BOOTHに無い商品」）の「仮のIDで登録した商品」の鍵。</summary>
    private const string NotOnBoothKey = SearchModuleConditions.NotOnBoothKey;

    private const string PaidSource = SearchModuleConditions.PaidSource;
    private const string BoothSource = SearchModuleConditions.BoothSource;

    /// <summary>
    /// お気に入りのショップの鍵（shops.json の星）。読み込みのときと、ショップ画面で星を変えたときに入れ直す。
    /// 1商品ごとにファイルを読まないよう、ここに持つ。
    /// </summary>
    private IReadOnlySet<string> _favoriteShops = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 人が足す変換の組を変えたことを知る。条件を組むたびに組を読むので、絞り直すだけでよい
    /// （対応アバターの条件の「変換経由を含める」の結果が変わりうる）
    /// </summary>
    public void NoteConversionPairsChanged() => ApplyFilters();

    /// <summary>ショップ画面で星やメモを変えたことを知る。ショップの条件を足していれば絞り直す（件数も変わる）。</summary>
    public void NoteShopNotesChanged(IReadOnlyList<ShopNoteRecord> notes)
    {
        _favoriteShops = ShopNotes.FavoriteKeys(notes);
        if (Modules.Any(module => module.Kind == SearchModuleKind.Shop))
        {
            // 候補の並び（お気に入りが先）も変わる
            foreach (var module in Modules.Where(module => module.Kind == SearchModuleKind.Shop).ToList())
            {
                RefreshModuleSource(module);
            }

            ApplyFilters();
        }
    }

    /// <summary>
    /// 価格の条件の、値の無い商品も足す切り替えの文（ユーザ判断 2026-10-06）。有料・無料の「非公開商品も含む」とは同期しない。
    /// 元で出し分ける（ユーザ判断 2026-10-06）：払った額の間は値段を入れていない商品、BOOTHの価格の間はバリエーションの無い商品を足すので
    /// </summary>
    public const string UnpricedLabel = "払った額が未設定の商品も表示";

    /// <summary>価格の条件を「BOOTH価格」にした間の、同じ切り替えの文。</summary>
    public const string BoothUnpricedLabel = "BOOTH価格が未設定の商品も表示";

    /// <summary>有料・無料の、BOOTH の価格が無い商品も足す切り替えの文（ユーザ判断 2026-10-06）。</summary>
    public const string PrivateItemsLabel = "非公開商品も含む";

    private const string AllFreeKey = SearchModuleConditions.AllFreeKey;
    private const string FreeAndPaidKey = SearchModuleConditions.FreeAndPaidKey;
    private const string PaidOnlyKey = SearchModuleConditions.PaidOnlyKey;

    /// <summary>有料・無料（照らし方は Core の <see cref="SearchModuleConditions.FreePaidMatches"/>）。</summary>
    internal static bool FreePaidMatches(ItemRecord item, string key) => SearchModuleConditions.FreePaidMatches(item, key);

    /// <summary>公開状況（照らし方は Core の <see cref="SearchModuleConditions.EndOfSaleMatches"/>）。</summary>
    internal static bool EndOfSaleMatches(ItemRecord item, string key) => SearchModuleConditions.EndOfSaleMatches(item, key);

    /// <summary>改変を読む（候補と「改変」「Unityプロジェクト」の条件に要る）。読めたら候補を入れ直し、絞り直す。</summary>
    private void EnsureModificationsLoaded()
    {
        if ((_modificationUsage is null || _modificationsStale) && !_loadingModifications)
        {
            _loadingModifications = true;
            ModificationLoadsStarted++;
            ShowModificationsWaiting();
            LoadModificationUsageAsync(_modificationsGeneration).Forget();
        }
    }

    /// <summary>改変を読み始めた回数（試験が、読込中に条件を足し直しても二重に読まないかを見る）。</summary>
    internal int ModificationLoadsStarted { get; private set; }

    /// <summary>改変プロジェクトの条件で、候補が空の間に出す文。読む前の空を「紐付けた改変がまだありません」と言わない。</summary>
    internal const string ModificationsWaitingText = "改変を読んでいます…";

    /// <summary>
    /// 改変プロジェクトの条件の空の文を、読込中なら「読んでいます」に替える。読み始め・読み終わり・読込中に条件を足したときに呼ぶ
    /// （起動時に復元した条件は候補を入れる前に作られるので、読み始めの側からも当てる）
    /// </summary>
    private void ShowModificationsWaiting()
    {
        foreach (var module in Modules.OfType<ListModule>().Where(module => module.Kind == SearchModuleKind.UnityProject))
        {
            module.WaitingText = _loadingModifications && _modificationUsage is null ? ModificationsWaitingText : null;
        }
    }

    /// <summary>
    /// 「対応アバター」の候補の頭に出す絵（U18）。候補の行の字から表でIDを引き、
    /// 持っていれば商品の1枚目、持っていなければ控えの1枚。候補は見えた行だけで読む。
    /// 共通素体の行は素体の絵（<see cref="AvatarBaseIcons"/>。登録簿にグループの無い素体名は頭の字）
    /// </summary>
    public Func<string, System.Windows.Media.ImageSource?> AvatarIconSelector => entry => AvatarSuggestionIcon(entry, _thumbnails.LoadForTile);

    /// <summary>
    /// その候補の頭の絵に乗せた時の大きな絵（ユーザ判断 2026-11-20「候補の欄の絵：アバターの管理の外の欄にも」）。
    /// 乗せた時に初めて読む。場所の決め方は頭の絵と同じ1つ
    /// </summary>
    public Func<string, Action, System.Windows.Media.ImageSource?> AvatarHoverIconSelector => (entry, onLoaded) =>
        AvatarSuggestionIcon(entry, path => _thumbnails.PeekForCard(path, onLoaded));

    /// <summary>
    /// 積んだ札の頭の絵（ユーザ判断 2026-11-27「アバターのチップにはアイコンを表示する」）。札の鍵（`avatar:` + 商品ID・`base:` + 素体名）から引く。
    /// 札の字は設定で商品IDを出さない形（名前だけ）になるので、字から商品IDを読み戻すと引けない事がある。
    /// 場所の決め方は候補の頭の絵と同じ（持っていれば商品の1枚目・素体は素体の絵）
    /// </summary>
    public Func<string, System.Windows.Media.ImageSource?> AvatarChipIconSelector => key =>
        key.StartsWith(AvatarKey, StringComparison.Ordinal)
            ? Core.Services.AvatarImageSync.IconPath(_services.Paths, key[AvatarKey.Length..], FindItem(key[AvatarKey.Length..]), _services.Settings.ShowRemovedBoothImages) is { } path
                ? _thumbnails.LoadForTile(path)
                : null
            : key.StartsWith(BaseKey, StringComparison.Ordinal)
                ? AvatarBaseIcons.Load(_services, key[BaseKey.Length..], FindItem, _thumbnails.LoadForTile)
                : null;

    private System.Windows.Media.Imaging.BitmapSource? AvatarSuggestionIcon(string entry, Func<string, System.Windows.Media.Imaging.BitmapSource?> load)
        => _baseNamesBySuggestion.TryGetValue(entry, out var baseName)
            ? AvatarBaseIcons.Load(_services, baseName, FindItem, load)
            : (_avatarIdsBySuggestion.GetValueOrDefault(entry) ?? _shownOnlyAvatarIds.GetValueOrDefault(entry) ?? AvatarSuggestionText.IdOf(entry)) is { } id
        && Core.Services.AvatarImageSync.IconPath(_services.Paths, id, FindItem(id), _services.Settings.ShowRemovedBoothImages) is { } path
            ? load(path)
            : null;
}

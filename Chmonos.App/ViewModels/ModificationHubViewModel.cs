using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using Chmonos.App.Services;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 改変の画面。左で「Unityプロジェクト」「アバター」「改変」の見方を切り替えて探し、右に押したもののビューを出す。
/// </summary>
public sealed partial class ModificationHubViewModel : ViewModelBase, IPendingWrites, ILeavingScreen
{
    /// <summary>最後に使った見方。ナビから開き直したときに同じ見方で始める（アプリを閉じるまで）。</summary>
    private static ModificationHubLevel s_lastLevel = ModificationHubLevel.Project;

    private static readonly CompareInfo Compare = CultureInfo.CurrentCulture.CompareInfo;

    /// <summary>探すときは大文字小文字・かなの種類・全角半角を区別しない（「くうた」で「クウタ」に当てる）。</summary>
    private const CompareOptions Loose =
        CompareOptions.IgnoreCase | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth;

    private readonly AppServiceContainer _services;
    private PaneColumn? _listPane;

    /// <summary>左の一覧の列。ドラッグで幅を変えられる（ユーザ判断）。</summary>
    public PaneColumn ListPane => _listPane ??= new PaneColumn(_services.PaneWidths, "modifications.list", remembersCollapse: true);
    private readonly MainViewModel _main;
    private readonly ThumbnailLoader _thumbnails;

    private ModificationHubLevel _level;
    private string _query = string.Empty;
    private object? _detail;
    private bool _isLoading = true;
    private ModificationHubSelection? _pendingSelection;
    private bool _isRefreshing;
    private UnityTools _tools = UnityTools.Unknown;

    private IReadOnlyList<ModificationRecord> _records = [];

    /// <summary>
    /// 記録を読み始めた順の番号（<see cref="_recordsReadStarted"/>）と、一覧に使っている読みの番号。
    /// 窓が手前に戻った時の読み直しは Hub・VCC の一覧を待つので遅く、削除の確認の窓を閉じた時にも走る。
    /// 削除の後の読み直しが先に終わり、削除の前に読み始めた遅い方が後から古い記録で上書きして、消した改変が左に残った。
    /// 後から読み始めた物を勝たせる
    /// </summary>
    private int _recordsReadStarted;
    private int _recordsReadApplied;

    private bool TryApplyRecords(int ticket, IReadOnlyList<ModificationRecord> records)
    {
        if (ticket < _recordsReadApplied)
        {
            return false;
        }

        _recordsReadApplied = ticket;
        _records = records;
        return true;
    }

    private IReadOnlyList<UnityProjectCandidate> _projects = [];
    private Dictionary<string, AvatarSummary> _avatars = new(StringComparer.Ordinal);
    private Dictionary<string, ItemRecord> _items = new(StringComparer.Ordinal);

    /// <summary>使用アイテムの商品ごとの1枚目の場所。読み込みのときに裏で引く（<see cref="ModificationRowBuilder.ThumbnailPathsOf"/>）。</summary>
    private Dictionary<string, string?> _thumbnailPaths = new(StringComparer.Ordinal);

    public ModificationHubViewModel(
        AppServiceContainer services,
        MainViewModel main,
        ThumbnailLoader thumbnails,
        ModificationHubLevel? level = null,
        ModificationHubSelection? selection = null)
    {
        _services = services;
        _main = main;
        _thumbnails = thumbnails;
        _level = level ?? s_lastLevel;
        _pendingSelection = selection;

        // 左の幅は、左の「使用アイテム」から開く商品ページと同じ鍵で覚える（同じ右の欄の中の商品ページ）
        RightItem = new RightPaneItemPage(main, this, item => new ItemViewModel(item, _services, _main, _thumbnails)
        {
            IsEmbedded = true,
            EmbeddedPaneKey = "modifications.item.left",
        });
        RightItem.Changed += () => OnPropertyChanged(nameof(DetailWidthWanted));

        OpenVccCommand = new RelayCommand(OpenVcc);
        OpenAlcomCommand = new RelayCommand(OpenAlcom);
        OpenProjectCommand = new RelayCommand(parameter => OpenProjectAsync(PathOf(parameter)).Forget());
        OpenProjectFolderCommand = new RelayCommand(parameter => ExplorerReveal.RevealAsync(PathOf(parameter)).Forget());
        ShowProjectCommand = new RelayCommand(parameter => ShowProject(PathOf(parameter)));
        ShowModificationCommand = new RelayCommand(parameter =>
        {
            if (RecordOf(parameter) is { } record)
            {
                ShowModification(record);
            }
        });
        DuplicateModificationCommand = new RelayCommand(
            parameter =>
            {
                if (RecordOf(parameter) is { } record)
                {
                    DuplicateModificationAsync(record.Id).Forget();
                }
            },
            _ => !_duplicating);
        DeleteModificationCommand = new RelayCommand(parameter =>
        {
            if (RecordOf(parameter) is { } record)
            {
                DeleteModificationAsync(record.Id).Forget();
            }
        });
        ShowAvatarCommand = new RelayCommand(parameter =>
        {
            if (AvatarIdOf(parameter) is { } id)
            {
                ShowAvatar(id);
            }
        });
        ShowMemberCommand = new RelayCommand(
            parameter => ShowMember(parameter as HubMemberRow),
            parameter => parameter is HubMemberRow);
        SelectInUnityCommand = new RelayCommand(
            parameter => SelectInUnityAsync(parameter as HubMemberRow ?? (parameter as HubItemDetail)?.Row).Forget(),
            parameter => parameter is HubMemberRow or HubItemDetail);
        OpenAvatarManageCommand = new RelayCommand(parameter =>
        {
            if (AvatarIdOf(parameter) is { } id)
            {
                _main.ShowAvatar(id);
            }
        });
        CreateModificationCommand = new RelayCommand(
            parameter =>
            {
                if (AvatarIdOf(parameter) is { } id)
                {
                    CreateModificationAsync(id).Forget();
                }
            },
            _ => !_creatingModification);
        OpenItemPageCommand = new RelayCommand(parameter => OpenItemPageAsync(parameter as string).Forget());

        LoadAsync().Forget();
    }

    // ---- 見方 ----

    public ModificationHubLevel Level
    {
        get => _level;
        private set
        {
            if (SetField(ref _level, value))
            {
                s_lastLevel = value;
                OnPropertyChanged(nameof(IsProjectLevel));
                OnPropertyChanged(nameof(IsAvatarLevel));
                OnPropertyChanged(nameof(IsModificationLevel));
                OnPropertyChanged(nameof(QueryPlaceholder));
                Rebuild();
            }
        }
    }

    public bool IsProjectLevel
    {
        get => Level == ModificationHubLevel.Project;
        set
        {
            if (value)
            {
                Level = ModificationHubLevel.Project;
            }
        }
    }

    public bool IsAvatarLevel
    {
        get => Level == ModificationHubLevel.Avatar;
        set
        {
            if (value)
            {
                Level = ModificationHubLevel.Avatar;
            }
        }
    }

    public bool IsModificationLevel
    {
        get => Level == ModificationHubLevel.Modification;
        set
        {
            if (value)
            {
                Level = ModificationHubLevel.Modification;
            }
        }
    }

    // ---- 探す ----

    public string Query
    {
        get => _query;
        set
        {
            if (SetField(ref _query, value))
                Rebuild();
        }
    }

    private bool _onlyBehind;

    /// <summary>
    /// 「新しい版が出たものだけ」（ユーザ指示）：使用アイテムに新しい版が出た改変だけを並べる（見出しは、その改変を含む物だけ）。
    /// 覚えない（開き直すと全部に戻る。探すときだけ使う絞り込み）。
    /// </summary>
    public bool OnlyBehind
    {
        get => _onlyBehind;
        set
        {
            if (SetField(ref _onlyBehind, value))
            {
                Rebuild();
            }
        }
    }

    /// <summary>使用アイテムに新しい版が出た改変の数。0 ならチェックを出さない。</summary>
    public int BehindModificationCount => _behindRecords.Count;

    public bool HasBehindModifications => BehindModificationCount > 0 || OnlyBehind;

    public string OnlyBehindText => $"新しい版が出たものだけ（{BehindModificationCount}）";

    /// <summary>使用アイテム（外した行を除く）のどれかに、使ったファイルより新しい版が出ているか（<see cref="UsedUpdates.IsMemberBehind"/>）。</summary>
    private bool IsBehind(ModificationRecord record) => _behindRecords.Contains(record);

    /// <summary>
    /// 新しい版が出た改変。<see cref="Rebuild"/> の初めに1回だけ数える。件数の表示や絞り込みのたびに全改変を数え直すと、
    /// 改変300件で画面を開くだけで約0.2秒かかっていた
    /// </summary>
    private HashSet<ModificationRecord> _behindRecords = new(ReferenceEqualityComparer.Instance);

    private void RefreshBehind()
    {
        var registry = _services.Store.Avatars.Load();
        _behindRecords = _records
            .Where(record => record.Members.Any(member => _items.TryGetValue(member.ItemId, out var item)
                && UsedUpdates.IsMemberBehind(item, member, record.AvatarItemId, registry)))
            .ToHashSet<ModificationRecord>(ReferenceEqualityComparer.Instance);
    }

    public string QueryPlaceholder => Level switch
    {
        ModificationHubLevel.Project => "プロジェクト名・改変名・メモから探す",
        ModificationHubLevel.Avatar => "アバター名・改変名・メモから探す",
        _ => "改変名・アバター名・プロジェクト名・メモから探す",
    };

    /// <summary>左の一覧。見方によって、見出しがプロジェクト・アバター・改変になる。</summary>
    public ObservableCollection<object> Groups { get; } = [];

    /// <summary>
    /// 画面に並べる平らな行（見出し・改変・使用アイテムを1本に並べて仮想化する。<see cref="HubLineBuilder"/>）。
    /// 入れ子のまま並べていた頃は、改変300件で見方を切り替えると約8秒固まった
    /// </summary>
    public RangeObservableCollection<object> Lines { get; } = [];

    private readonly HubLineBuilder _lineBuilder = new();

    public bool IsEmpty => Groups.Count == 0;

    /// <summary>空のときに次にやることを書く。</summary>
    public string EmptyText => _loadFailure ?? (_isLoading
        ? "読み込んでいます…"
        : OnlyBehind
            ? "新しい版が出たものを使っている改変はありません。チェックを外すと全部に戻ります。"
        : Query.Trim().Length > 0
            ? $"「{Query.Trim()}」に当てはまるものはありません。"
            : Level switch
            {
                ModificationHubLevel.Project => UnityToolsText.ProjectsEmpty(Tools, _services.Settings.ProjectManager),
                ModificationHubLevel.Avatar =>
                    "持っているアバターがまだありません。アバターの管理で検出するか、アバターの商品を取り込むと出ます。",
                _ => "改変はまだありません。「アバター」の見方で、アバターの行の「改変を作る」から作れます。",
            });

    // ---- 右側 ----

    /// <summary>右に組み込んだ物（改変の画面・商品ページ）の待っている保存も拾う。</summary>
    public Task FlushPendingWritesAsync()
        => Task.WhenAll(
            (Detail as IPendingWrites)?.FlushPendingWritesAsync() ?? Task.CompletedTask,
            RightItem.Page?.FlushPendingWritesAsync() ?? Task.CompletedTask);

    /// <summary>
    /// 右の欄の中から開いた商品ページ（右に重ねる）。改変の使用アイテム・アバター・手元に無い使用アイテムの
    /// 「商品ページを開く」から。左の「使用アイテム」の行から開く商品ページ（<see cref="HubItemDetail"/>）とは別で、こちらは一覧へ戻れる
    /// </summary>
    public RightPaneItemPage RightItem { get; }

    /// <summary>右の欄の中で商品ページを開く。左の選びと右の中身は残す。</summary>
    internal void OpenItemInRightPane(ItemRecord item) => RightItem.Open(item);

    /// <summary>
    /// 離れたら読み込み（開いたとき・窓が手前に戻ったとき）を取り消す。
    /// この画面は開くたびに作り直すので、離れた後の一覧は誰も見ない。書き込み（右の改変の入力）は上の保存で先に書き切る
    /// </summary>
    private readonly CancellationTokenSource _leaving = new();

    public void OnLeaving()
    {
        _leaving.Cancel();

        // 右に組み込んだ改変の画面・使用アイテムの商品ページと、右に重ねた商品ページは主画面からは見えないので、自分が伝える
        LeaveDetail(Detail);
        RightItem.OnOwnerLeaving();
    }

    /// <summary>
    /// 右に組み込んだ物の後始末（改変の画面の「プロジェクトから探す」などの読み込みの取り消し、商品ページの見張りの購読を外す）。
    /// 組み込んだ物は主画面の今の画面にならないので、伝えないと前の読み込みが走り続け、商品ページは使っている商品の見張りを聞き続ける
    /// （埋め込みのページは見えていなくても自分では外さない）
    /// </summary>
    private static void LeaveDetail(object? detail)
    {
        var leaving = detail is HubItemDetail item ? item.Page : detail as ILeavingScreen;
        if (leaving is null)
        {
            return;
        }

        // 待っている書き込み（名前・メモの入力など）は今書く。右に重ねた商品ページを閉じる時と同じ
        (leaving as IPendingWrites)?.FlushPendingWritesAsync().Forget();
        leaving.OnLeaving();
    }

    /// <summary>右側に出しているもの。プロジェクト・アバター・改変・使用アイテムのどれか。</summary>
    public object? Detail
    {
        get => _detail;
        private set
        {
            var leaving = _detail;
            if (SetField(ref _detail, value))
            {
                LeaveDetail(leaving);

                // 左で別の物を選んだら、右に重ねた商品ページは役目を終える（戻る先の中身が替わった）
                RightItem.Close();
                OnPropertyChanged(nameof(HasDetail));
                OnPropertyChanged(nameof(DetailWidthWanted));
                RelayCommand.RaiseCanExecuteChanged();
                ApplyNotice();
                ApplyShown();
            }
        }
    }

    /// <summary>
    /// 右に出している行に薄い青を付ける（乗せたときの灰しか無く、どの行を右に出しているか分からなかった。
    /// 検索のリストの選んだ行（ListRowBase を継ぐ行の AccentSoft）と同じ色）。畳んだ中の行にも付けておき、開いたときに付いているようにする
    /// </summary>
    private void ApplyShown()
    {
        var selection = Selection;
        bool Shown(ModificationHubSelectionKind kind, string? key)
            => selection is { } s && s.Kind == kind && key is not null && (kind == ModificationHubSelectionKind.Project
                ? ModificationService.SamePath(s.Key, key)
                : string.Equals(s.Key, key, StringComparison.Ordinal));

        void Rows(IEnumerable<HubModificationRow> rows)
        {
            foreach (var row in rows)
            {
                row.IsShown = Shown(ModificationHubSelectionKind.Modification, row.Record.Id);
                foreach (var member in row.Members)
                {
                    member.IsShown = selection is { Kind: ModificationHubSelectionKind.Member } s
                        && s.Key == member.Record.Id && s.Index == member.Index;
                }
            }
        }

        foreach (var group in Groups)
        {
            switch (group)
            {
                case HubProjectGroup project:
                    project.IsShown = Shown(ModificationHubSelectionKind.Project, project.Path);
                    Rows(project.Modifications);
                    break;
                case HubAvatarGroup avatar:
                    avatar.IsShown = Shown(ModificationHubSelectionKind.Avatar, avatar.AvatarItemId);
                    Rows(avatar.Modifications);
                    break;
                case HubModificationRow row:
                    Rows([row]);
                    break;
            }
        }
    }

    public bool HasDetail => Detail is not null;

    // ---- 押した所の下の知らせ ----

    /// <summary>VCC・ALCOM のボタンの下の知らせ。</summary>
    public AreaNotice ToolNotice { get; } = new();

    private (string Key, string Text, bool Warning)? _notice;

    /// <summary>
    /// 操作の結果を、押したボタンや行（<paramref name="key"/> が同じ行と詳細）のすぐ下に出す。
    /// 一度に出すのは1つ。一覧を作り直しても、右の詳細を開き直しても、同じ行へ出し直す（<see cref="ApplyNotice"/>）
    /// </summary>
    private void ShowNotice(string key, string text, bool warning = false)
    {
        _notice = (key, text, warning);
        ApplyNotice();
    }

    private void ApplyNotice()
    {
        foreach (var target in NoticeTargets())
        {
            if (_notice is { } notice && notice.Key == target.NoticeKey)
            {
                target.Notice.Set(notice.Text, notice.Warning);
            }
            else if (target.Notice.HasText)
            {
                target.Notice.Set(string.Empty, false);
            }
        }
    }

    private IEnumerable<IHubNoticeTarget> NoticeTargets()
    {
        foreach (var line in Lines)
        {
            switch (line)
            {
                case HubProjectLine project:
                    yield return project.Group;
                    break;
                case HubMemberLine member:
                    yield return member.Row;
                    break;
            }
        }

        if (Detail is IHubNoticeTarget detail)
        {
            yield return detail;
        }
    }

    /// <summary>
    /// 右に出す物が横に送らずに済む幅。改変の詳細は左の最小＋右の最小＋余白（720）を要り、右の欄の最小（360）のままだと
    /// 幅 1280 の窓でも一覧を縮めず、詳細が横に送られて右の列が切れていた。
    /// 一覧はこの幅を残すまで縮む（それでも足りない窓では、詳細が自分で横に送る）。ほかの物は右の欄の最小で足りる
    /// </summary>
    public double DetailWidthWanted => RightItem.Page is { } overlay ? WidthWanted(overlay.BodyMinWidth) : Detail switch
    {
        ModificationViewModel modification => WidthWanted(modification.BodyMinWidth),

        // 組み込んだ商品ページも同じ形（左の最小＋右の最小＋余白）。幅 1280 で横に送られていた
        HubItemDetail { Page: { } page } => WidthWanted(page.BodyMinWidth),
        _ => 0,
    };

    /// <summary>詳細の本文の下限に、常に出している縦のスクロールバーの幅を足す（バーの分だけ本文の入れ物が狭くなるため）。</summary>
    internal static double WidthWanted(double bodyMinWidth) => bodyMinWidth + System.Windows.SystemParameters.VerticalScrollBarWidth;

    /// <summary>右側に出しているものを、開き直せる形で。</summary>
    public ModificationHubSelection? Selection => (Detail switch
    {
        HubProjectDetail project => new ModificationHubSelection(ModificationHubSelectionKind.Project, project.Path),
        HubAvatarDetail avatar => new ModificationHubSelection(ModificationHubSelectionKind.Avatar, avatar.AvatarItemId),
        ModificationViewModel modification => new ModificationHubSelection(ModificationHubSelectionKind.Modification, modification.Record.Id),
        HubItemDetail item => new ModificationHubSelection(ModificationHubSelectionKind.Member, item.Row.Record.Id, item.Row.Index),
        _ => null,
    }) is { } selection ? selection with { RightItemId = RightItem.Page?.Item.Id } : null;

    /// <summary>画面の状態の1行。失敗は注意の色で出す（知らせの型は AreaNotice の1つ。docs/spec/ui-empty-and-errors.md）。</summary>
    public AreaNotice StatusNotice { get; } = new();

    public string Status => StatusNotice.Text;

    public bool HasStatus => StatusNotice.HasText;

    // ---- Unity Hub・VCC・ALCOM ----

    /// <summary>
    /// どちらも無いときの吹き出し。VCC だけを勧めると、ALCOM を使う人に遠回りをさせる
    /// （ALCOM は VCC と同じ一覧を書くので、どちらを入れてもここに並ぶ。alcom.md §2-2）
    /// </summary>
    private const string ProjectManagerMissingText = "VCCかALCOMを入れると、ここから開けます。";

    /// <summary>
    /// Unity Hub・VCC・ALCOM が手元にあるか。窓が手前に戻るたびに調べ直す。
    /// 同じ値でもボタンは知らせ直す——両方あるときにどちらを出すかは設定で変わり、設定の画面から戻ってきたときに合わせたい
    /// </summary>
    public UnityTools Tools
    {
        get => _tools;
        private set
        {
            _tools = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowVccButton));
            OnPropertyChanged(nameof(CanOpenVcc));
            OnPropertyChanged(nameof(VccHint));
            OnPropertyChanged(nameof(ShowAlcomButton));
            OnPropertyChanged(nameof(EmptyText));
        }
    }

    /// <summary>出すのは「VCCを開く」「ALCOMを開く」のどちらか1つ。両方あるときは設定の方（ユーザ指示）。</summary>
    private ProjectManagerButtons Buttons => Tools.Buttons(_services.Settings.ProjectManager);

    public bool ShowVccButton => Buttons.ShowVcc;

    /// <summary>VCC が見つからなければ「VCCを開く」は押せない状態で出す（押してから見つからないと言わない・ユーザ判断）。</summary>
    public bool CanOpenVcc => Buttons.CanOpenVcc;

    public string VccHint => Tools.HasVcc
        ? "VRChat Creator Companionを起動するか、手前に表示します。"
        : ProjectManagerMissingText;

    public bool ShowAlcomButton => Buttons.ShowAlcom;

    public string AlcomHint => "ALCOMを起動するか、手前に表示します。";

    // ---- 操作 ----

    public RelayCommand OpenVccCommand { get; }

    public RelayCommand OpenAlcomCommand { get; }

    public RelayCommand OpenProjectCommand { get; }

    public RelayCommand OpenProjectFolderCommand { get; }

    public RelayCommand ShowProjectCommand { get; }

    public RelayCommand ShowModificationCommand { get; }

    /// <summary>左の一覧の改変の行の右クリック「複製」。引数は行か改変</summary>
    public RelayCommand DuplicateModificationCommand { get; }

    /// <summary>左の改変の行の右クリックの「削除…」。右の帯の「削除」と同じ確認と道</summary>
    public RelayCommand DeleteModificationCommand { get; }

    public RelayCommand ShowAvatarCommand { get; }

    public RelayCommand ShowMemberCommand { get; }

    /// <summary>
    /// 使用アイテム1件を Unity で示す。入っていればプロジェクトタブの検索欄に入り先のフォルダ名を入れ、
    /// 入っていなければ取り込むか聞く（ユーザ仕様）。
    /// </summary>
    public RelayCommand SelectInUnityCommand { get; }

    public RelayCommand OpenAvatarManageCommand { get; }

    /// <summary>アバターの見出しの「改変を作る…」と、右のアバターの「新しい改変…」。右にそのアバターを出し、名前を窓で聞いて作る。引数はアバターの ID。</summary>
    public RelayCommand CreateModificationCommand { get; }

    public RelayCommand OpenItemPageCommand { get; }

    /// <summary>窓が手前に戻ったとき。記録・アバター・プロジェクト（開いているかの印も）・Hub と VCC の有無を読み直す。</summary>
    public void NoteWindowActivated() => RefreshAllAsync().Forget();

    // ---- 読み込み ----

    private async Task LoadAsync()
    {
        try
        {
            await LoadCoreAsync(_leaving.Token);
        }
        catch (OperationCanceledException) when (_leaving.IsCancellationRequested)
        {
            // 画面を離れた（取り消した読み込みを失敗としてログに残さない）
        }
        catch (Exception exception)
        {
            // 読み込み中を下ろさないと「読み込んでいます…」のまま戻らなかった（統計・アバターの画面と同じ直し）。
            // 一覧は空なので、空の表示の代わりに失敗を出す（「改変はまだありません」と言うと、無くしたように見える）
            Core.Diagnostics.AppLog.Error("改変の一覧の読み込み", exception);
            _loadFailure = $"改変の一覧を読み込めませんでした。{Core.Services.FailureText.Cause(exception)}";
            _isLoading = false;
            OnPropertyChanged(nameof(EmptyText));
        }
    }

    /// <summary>読み込みに失敗したときの文。空の表示の代わりに出す。</summary>
    private string? _loadFailure;

    private async Task LoadCoreAsync(CancellationToken token)
    {
        _isLoading = true;
        OnPropertyChanged(nameof(EmptyText));

        var ticket = ++_recordsReadStarted;
        var modifications = _services.Modifications.LoadAllAsync(token);
        var avatars = Task.Run(() => _services.Avatars.LoadAsync(token), token);
        var projects = Task.Run(() => _services.DiscoverUnityProjects(), token);
        var tools = Task.Run(() => _services.DetectUnityTools(), token);
        await Task.WhenAll(modifications, avatars, projects, tools);
        token.ThrowIfCancellationRequested();
        Tools = tools.Result;

        // 商品は検索画面が持っている写しから引く（全商品の JSON を読み直さない。ショップ一覧と同じ扱い）
        var snapshot = _main.Search.SnapshotItems();
        if (snapshot.Count == 0)
        {
            snapshot = (await _services.Store.Items.LoadAllAsync(cancellationToken: token)).Items;
        }

        _items = snapshot
            .GroupBy(item => item.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        _avatars = avatars.Result
            .GroupBy(summary => summary.Entry.ItemId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        TryApplyRecords(ticket, modifications.Result.Modifications);
        _projects = await WithLinkedProjectsAsync(projects.Result);

        // 使用アイテムの行の絵の場所は、行を組む前に裏でまとめて引く（行を組むのは画面のスレッドで、検索の1文字ごとにも組み直す）
        var used = _records
            .SelectMany(record => record.Members)
            .Select(member => _items.GetValueOrDefault(member.ItemId))
            .OfType<ItemRecord>()
            .DistinctBy(item => item.Id)
            .ToList();
        _thumbnailPaths = await Task.Run(() => ModificationRowBuilder.ThumbnailPathsOf(_services, _thumbnails, used), token);

        if (modifications.Result.FailedIds.Count > 0)
        {
            StatusNotice.Warn($"読めなかった改変の記録が {modifications.Result.FailedIds.Count} 件あります"
                + "。保存先のmodificationsフォルダのJSONが壊れている可能性があります。");
        }

        _isLoading = false;
        Rebuild();

        if (_pendingSelection is { } selection)
        {
            _pendingSelection = null;
            Restore(selection);
        }
    }

    /// <summary>
    /// Hub と VCC の一覧に、改変から紐付けたのに一覧に無いプロジェクトを足す。
    /// **一覧に無くても出す。**紐付けた改変がそのプロジェクトの下から消えると、無くしたように見える
    /// </summary>
    private async Task<IReadOnlyList<UnityProjectCandidate>> WithLinkedProjectsAsync(IReadOnlyList<UnityProjectCandidate> found)
    {
        var missing = _records
            .Select(record => record.UnityProject)
            .OfType<string>()
            .Where(path => !found.Any(candidate => ModificationService.SamePath(candidate.Path, path)))

            // 同じ場所の綴りの違い（末尾の区切り・/ と \）を1つにする。生の文字列で除くと、同じプロジェクトが2行並んだ
            // 。比べ方は改変の側の SamePath と同じ
            .DistinctBy(path => UnityProjectPath.Normalize(path), StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (missing.Count == 0)
        {
            return found;
        }

        var extra = await Task.Run(() => missing.Select(path => UnityProjects.Describe(path, UnityProjectSource.None)).ToList());
        return [.. found, .. extra];
    }

    private async Task RefreshRecordsAsync()
    {
        var ticket = ++_recordsReadStarted;
        var loaded = await _services.Modifications.LoadAllAsync();
        if (!TryApplyRecords(ticket, loaded.Modifications))
        {
            return;
        }

        _projects = await WithLinkedProjectsAsync(_projects.Where(candidate => candidate.Source != UnityProjectSource.None).ToList());
        Rebuild();
    }

    /// <summary>
    /// 窓が手前に戻ったときに、記録・アバター・プロジェクト・Hub と VCC の有無を読み直す。
    ///
    /// **「読み直す」のボタンの代わり**（ユーザ判断）。ボタンでしか拾えなかったのは、アプリの外で改変の JSON や
    /// アバターの登録簿が書き換わったときだけで、それを直しに行けば窓は必ず一度離れる。Unity Hub や VCC でプロジェクトを
    /// 作ったり、Hub や VCC を入れたりして戻ってきたときも、ここで拾う。
    /// 右に出しているものは作り直さない（改変の入力中や、新しい改変の名前の入力中を消さない）。プロジェクトだけは「開いている」の印を出し直す
    /// </summary>
    private async Task RefreshAllAsync()
    {
        if (_isLoading || _isRefreshing)
        {
            return;
        }

        // 最初の読み込みが失敗していれば、商品の写しも無いので、差分ではなく最初から読み直す
        if (_loadFailure is not null)
        {
            _loadFailure = null;
            await LoadAsync();
            return;
        }

        _isRefreshing = true;
        var token = _leaving.Token;
        try
        {
            var ticket = ++_recordsReadStarted;
            var modifications = _services.Modifications.LoadAllAsync(token);
            var avatars = Task.Run(() => _services.Avatars.LoadAsync(token), token);
            var projects = Task.Run(() => _services.DiscoverUnityProjects(), token);
            var tools = Task.Run(() => _services.DetectUnityTools(), token);
            await Task.WhenAll(modifications, avatars, projects, tools);
            token.ThrowIfCancellationRequested();

            // 遅れて終わった時は、記録だけ後の読みのままにする（アバター・プロジェクト・ツールは使う）
            TryApplyRecords(ticket, modifications.Result.Modifications);
            _avatars = avatars.Result
                .GroupBy(summary => summary.Entry.ItemId, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            _projects = await WithLinkedProjectsAsync(projects.Result);
            Tools = tools.Result;
            Rebuild();

            if (Detail is HubProjectDetail project)
            {
                ShowProject(project.Path);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // 画面を離れた
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    // ---- 右側に出す ----

    private void Restore(ModificationHubSelection selection)
    {
        switch (selection.Kind)
        {
            case ModificationHubSelectionKind.Project:
                ShowProject(selection.Key);
                break;
            case ModificationHubSelectionKind.Avatar:
                ShowAvatar(selection.Key);
                break;
            case ModificationHubSelectionKind.Modification:
                // 外で消されていたら、黙って空にせず理由を出す（空表示には次にやることを書く）
                if (FindRecord(selection.Key) is { } record)
                {
                    ShowModification(record);
                }
                else
                {
                    StatusNotice.Warn("開いていた改変は、もうありません。左の一覧から選び直してください。");
                }

                break;
            case ModificationHubSelectionKind.Member:
                if (FindRecord(selection.Key) is { } owner && selection.Index < owner.Members.Count)
                {
                    ShowMember(MemberRow(owner, owner.Members[selection.Index], selection.Index));
                }
                else
                {
                    StatusNotice.Warn("開いていた「使用アイテム」は、もうありません。左の一覧から選び直してください。");
                }

                break;
        }

        // 右の中から商品ページを重ねていたなら重ね直す（「← 一覧に戻る」で同じ右の中身へ戻れるように）。商品が消えていれば重ねない
        if (selection.RightItemId is { } rightItemId && Detail is not null)
        {
            OpenItemPageAsync(rightItemId).Forget();
        }
    }

    private ModificationRecord? FindRecord(string id)
        => _records.FirstOrDefault(record => string.Equals(record.Id, id, StringComparison.Ordinal));

    private void ShowProject(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var candidate = _projects.FirstOrDefault(entry => ModificationService.SamePath(entry.Path, path))
            ?? UnityProjects.Describe(path, UnityProjectSource.None);

        // 控えは見つかった商品と VPM の分だけの小さなファイル。検索の条件と同じく画面のスレッドで読む（開いた時に空を見せない）
        var saved = _services.UnityScans.Load(UnityProjectPath.Normalize(candidate.Path) ?? candidate.Path);
        Detail = new HubProjectDetail
        {
            Candidate = candidate,
            SourceValue = UnityToolsText.SourceValue(candidate.Source, Tools, _services.Settings.ProjectManager),
            Vpm = saved?.Vpm,
            VpmHistory = saved?.VpmHistory,
            Modifications = RecordsOf(candidate.Path).Select(record => ModRow(record, ModificationHubLevel.Project, false)).ToList(),
        };
    }

    private void ShowModification(ModificationRecord record)
    {
        var modification = new ModificationViewModel(record, _services, _main, _thumbnails) { IsEmbedded = true, OpenItemInPane = OpenItemInRightPane };
        modification.DuplicateRequested += id => DuplicateModificationAsync(id).Forget();
        modification.ReassignAvatarRequested += id => ChangeModificationAvatarAsync(id).Forget();

        // 開いた直後の読み込みでも Changed が来る。そのときは一覧を組み直さない（開くたびに一覧が動かないように）
        var first = true;
        modification.Changed += () =>
        {
            if (first)
            {
                first = false;
                return;
            }

            RefreshRecordsAsync().Forget();
        };
        modification.Deleted += () =>
        {
            Detail = null;
            StatusNotice.Show($"改変「{modification.Record.Name}」を消しました。");
            RefreshRecordsAsync().Forget();
        };

        Detail = modification;
    }

    private void ShowAvatar(string id)
    {
        _avatars.TryGetValue(id, out var summary);
        Detail = new HubAvatarDetail
        {
            AvatarItemId = id,
            Name = AvatarNameOf(id),
            BoothName = summary?.Entry.BoothName ?? string.Empty,
            IsOwned = summary?.IsOwned == true,
            BaseText = summary?.Entry.BaseName is { Length: > 0 } baseName ? $"共通素体：{baseName}" : string.Empty,
            HasItem = _items.ContainsKey(id),
            IconPath = AvatarIconPath(id),
            Thumbnails = _thumbnails,
            Modifications = _records
                .Where(record => string.Equals(record.AvatarItemId, id, StringComparison.Ordinal))
                .OrderByDescending(record => record.UpdatedAt)
                .Select(record => ModRow(record, ModificationHubLevel.Avatar, false))
                .ToList(),
        };
    }

    private void ShowMember(HubMemberRow? row)
    {
        if (row is null)
        {
            return;
        }

        _items.TryGetValue(row.ItemId, out var item);

        // 手元にある商品は、ほかの画面と同じ商品ページを組み込む（ユーザ指示）。
        // 取り直した・ファイルを外したなど、商品ページが自分を作り直すときは右側だけ作り直す（主画面ごと差し替えない）
        //
        // **右がまだこのページで、この画面がまだ出ているときだけ差し替える**（フォルダビューと同じ）。
        // 取り直しは BOOTH の順番を待つので、待つ間に別の行を選べる・別の画面へ移れる。
        // 外れていたら下の帯で知らせる（手元の控えは、次にこの行を選んだときのために見えていなくても直す）
        var page = item is null ? null : new ItemViewModel(item, _services, _main, _thumbnails)
        {
            IsEmbedded = true,
            EmbeddedPaneKey = "modifications.item.left",
        };

        if (page is not null)
        {
            page.IsShownByOwner = () => ReferenceEquals(_main.CurrentViewModel, this)
                && Detail is HubItemDetail { Page: var shown } && ReferenceEquals(shown, page);
            page.Replaced = updated =>
            {
                var wasShown = page.IsShownByOwner();
                if (updated is not null)
                {
                    _items[updated.Id] = updated;
                }

                if (wasShown)
                {
                    ShowMember(row);
                }
            };
        }

        var detail = new HubItemDetail
        {
            Row = row,
            Item = item,
            Page = page,
            VariationText = ModificationViewModel.VariationLabel(row.Member, item),
            ThumbnailPath = row.ThumbnailPath,
            Thumbnails = _thumbnails,
            UsedIn = _records
                .Where(record => record.UsedMembers.Any(member => string.Equals(member.ItemId, row.ItemId, StringComparison.Ordinal)))
                .OrderByDescending(record => record.UpdatedAt)
                .Select(record => ModRow(record, ModificationHubLevel.Modification, false))
                .ToList(),
        };

        Detail = detail;
        FillDestinationAsync(detail, item).Forget();
    }

    /// <summary>Unity のどこに入るか。unitypackage を解くのは重い（大きな物は1件0.2秒ほど）ので裏で読む。</summary>
    private async Task FillDestinationAsync(HubItemDetail detail, ItemRecord? item)
    {
        // 在るかを見るのも zip の中の一覧も画面のスレッドの外で
        var places = item is null ? [] : await Task.Run(() => Core.Services.ModificationSendPlan.PlacesFor(item, detail.Row.Member));
        if (places.Count == 0)
        {
            detail.DestinationText = "Unityに入れられるファイル（zipの中のunitypackage）が手元にありません。";
            return;
        }

        var roots = await Task.Run(() => UnityHandoff.DestinationRoots(places, new UnityPackageReads()));
        detail.DestinationText = roots.Count == 0 ? "Unityのどこに入るかを読めませんでした。" : UnityHandoff.DescribeDestinations(roots);
    }

    // ---- 作る・開く ----

    private bool _creatingModification;

    /// <summary>
    /// 名前を窓で聞いて改変を作り、右に開く（ユーザ判断）。
    /// アバターの見出しの「改変を作る…」と、右のアバターの「新しい改変…」の、どちらからもここへ来る
    /// </summary>
    public async Task CreateModificationAsync(string avatarItemId)
    {
        if (_creatingModification)
        {
            return;
        }

        // **作っている間は押せない**。保存を待つ間に2回目が入ると、
        // 同じアバター・同じ名前の改変が2つできた。印は窓を出す前（最初の待ちより前）に立てる
        _creatingModification = true;
        RelayCommand.RaiseCanExecuteChanged();
        try
        {
            await CreateModificationCoreAsync(avatarItemId);
        }
        finally
        {
            _creatingModification = false;
            RelayCommand.RaiseCanExecuteChanged();
        }
    }

    private async Task CreateModificationCoreAsync(string avatarItemId)
    {
        // どのアバターの改変かが右に見えている所で聞く（見出しから来たときは右がまだ別の物のことがある）
        if (Detail is not HubAvatarDetail { AvatarItemId: var shown } || shown != avatarItemId)
        {
            ShowAvatar(avatarItemId);
        }

        var model = new ModificationNameDialogViewModel(
            ModificationNameDialogViewModel.Purpose.Create, AvatarNameOf(avatarItemId), string.Empty, await TakenNamesAsync(avatarItemId));
        if (!ModificationNameDialogViewModel.Ask(model))
        {
            return;
        }

        var result = await _services.Commands.ExecuteAsync(new UiCommand.CreateModification(avatarItemId, model.Name.Trim()));
        if (result is CommandResult.Failed failed)
        {
            ShowNotice($"avatar:{avatarItemId}", failed.Message, warning: true);
            return;
        }

        // 作れたことは言わない：右に作った改変がそのまま開き、左の一覧にも並ぶので、見れば分かる
        await RefreshRecordsAsync();

        // 作った直後は使用アイテムもプロジェクトも空なので、そのまま右に開いて続きを入れてもらう
        if (result is CommandResult.ModificationCreated created)
        {
            ShowModification(created.Record);
        }
    }

    /// <summary>
    /// 窓の「同じ名前の改変が既にあります。」に使う、そのアバターの改変の名前。
    /// 左の一覧の控えは裏で読み直す途中のことがあるので、今の記録から読む
    /// </summary>
    private async Task<IReadOnlyList<string>> TakenNamesAsync(string avatarItemId)
        => [.. (await _services.Modifications.LoadForAvatarAsync(avatarItemId)).Select(record => record.Name)];

    /// <summary>
    /// 名前を窓で聞いて複製し、できた改変を右に開く。窓には元の名前を入れて全部選んだ状態で開く（ユーザ判断）。
    /// 行の右クリックと詳細の帯のボタンの、どちらからもここへ来る
    /// </summary>
    public async Task DuplicateModificationAsync(string id)
    {
        // **複製している間は次の複製を受けない**（「改変を作る」と同じ）。
        // 保存を待つ間に2回目が入ると、同じ元から複製が2つできた。
        // 一覧の右クリックも詳細のボタンもここへ来るので、印はここ1か所で、窓を出す前に立てる
        if (_duplicating)
        {
            return;
        }

        _duplicating = true;
        RelayCommand.RaiseCanExecuteChanged();
        try
        {
            await DuplicateModificationCoreAsync(id);
        }
        finally
        {
            _duplicating = false;
            RelayCommand.RaiseCanExecuteChanged();
        }
    }

    private bool _duplicating;

    private async Task DuplicateModificationCoreAsync(string id)
    {
        // 窓に入れる名前は今の記録から（行が持つ記録は一覧を組んだ時の物で、名前を変えた後のことがある）
        if (await _services.Modifications.LoadAsync(id) is not { } source)
        {
            StatusNotice.Warn("対象の改変が見つかりませんでした。");
            await RefreshRecordsAsync();
            return;
        }

        // 窓（複製先のアバターを選ぶ欄つき）と命令は、改変を選ぶ窓の「複製…」と同じ道
        var result = await ModificationPicking.AskAndDuplicateAsync(_services, source);
        if (result is null)
        {
            return;
        }

        if (result is CommandResult.Failed failed)
        {
            StatusNotice.Warn(failed.Message);
            return;
        }

        await RefreshRecordsAsync();
        if (result is CommandResult.ModificationCreated created)
        {
            ShowModification(created.Record);
        }
    }

    private bool _changingAvatar;

    /// <summary>
    /// 詳細の帯のアバターの欄の「変更…」（ユーザ判断）。窓で変更先のアバターと blueprint ID を外すかを聞き、
    /// 変えたら左の一覧・検索画面の条件・保存した検索を合わせて、変えた改変を開き直す。
    /// 窓を出す前に待っている名前・blueprint ID を書く：後から書かれると、窓で外した blueprint ID を打ち途中の値で書き戻す。
    /// 窓に渡す記録は書いた後の今の値から読む（blueprint ID が有るかで聞くかを決めるため）
    /// </summary>
    public async Task ChangeModificationAvatarAsync(string id)
    {
        // 押し直しで2本走らせない（2本目は窓を開いた時の古いアバターから変えることになる）
        if (_changingAvatar)
        {
            return;
        }

        _changingAvatar = true;
        try
        {
            if (Detail is ModificationViewModel open && open.Record.Id == id)
            {
                await open.FlushPendingWritesAsync();
            }

            if (await _services.Modifications.LoadAsync(id) is not { } record)
            {
                StatusNotice.Warn("対象の改変が見つかりませんでした。");
                await RefreshRecordsAsync();
                return;
            }

            ThumbnailLoader? loader = null;
            var avatars = AvatarChoices.Build(
                _services, null, await ModificationPicking.LoadOwnedItemsAsync(_services),
                () => loader ??= new ThumbnailLoader(_services.Settings.ThumbnailCacheBudgetMb));
            var model = new ModificationAvatarDialogViewModel(record, avatars);
            if (!ModificationAvatarDialogViewModel.Ask(model) || model.AvatarItemId is not { } target)
            {
                return;
            }

            var result = await _services.Commands.ExecuteAsync(new UiCommand.ChangeModificationAvatar(id, target, model.ClearBlueprint));
            if (result is not CommandResult.ModificationAvatarChanged { Result: var changed })
            {
                StatusNotice.Warn((result as CommandResult.Failed)?.Message ?? "アバターを変更できませんでした。");
                return;
            }

            // 札は改変の一覧を読み直すと前のアバターの下から外れるので、読み直しを頼む前に書き換える
            _main.Search.MoveModification(id, changed.From, changed.Record.AvatarItemId);
            _main.Search.NoteModificationsChanged();
            if (changed.SavedSearches > 0)
            {
                _main.Search.RestoreSavedSearches();
            }

            // 使っている商品の見張りは改変の記録から数える。アバターの商品の行を外したので数え直す
            _main.UsedItems.RequestAsync().Forget();

            await RefreshRecordsAsync();
            ShowModification(changed.Record);

            // できたことは言わない（右に開き直した改変のアバターの欄に出る。作るときと同じ・spec「操作の結果の知らせの置き場」）。
            // 保存した検索だけ書けなかったときは、改変は変わっていることと一緒に言う
            if (changed.SavedSearchesFailed)
            {
                StatusNotice.Warn(SavedSearchesNotMovedText);
            }
        }
        finally
        {
            _changingAvatar = false;
        }
    }

    internal const string SavedSearchesNotMovedText = "アバターは変更しました。保存した検索は書き込めず、前のアバターのままです。";

    public async Task DeleteModificationAsync(string id)
    {
        // 行が持つ記録は一覧を組んだ時の物なので、確認に書く写真の枚数は今の記録から数える
        if (await _services.Modifications.LoadAsync(id) is not { } record)
        {
            StatusNotice.Warn("対象の改変が見つかりませんでした。");
            await RefreshRecordsAsync();
            return;
        }

        if (!ModificationViewModel.ConfirmDelete(record))
        {
            return;
        }

        var result = await _services.Commands.ExecuteAsync(new UiCommand.DeleteModification(id));
        if (result is CommandResult.Failed failed)
        {
            StatusNotice.Warn(failed.Message);
            return;
        }

        // 消した改変を右に開いていれば閉じる（開いたままだと、消えた改変に書き込める）
        if (Detail is ModificationViewModel open && open.Record.Id == id)
        {
            Detail = null;
        }

        StatusNotice.Show($"改変「{record.Name}」を消しました。");
        await RefreshRecordsAsync();
    }

    private async Task OpenItemPageAsync(string? itemId)
    {
        if (itemId is null)
        {
            return;
        }

        if ((_items.GetValueOrDefault(itemId) ?? await _services.Store.Items.LoadAsync(itemId)) is { } item)
        {
            // 右の欄の中で開く（左の選びと右の中身を残す）
            RightItem.Open(item);
        }
    }

    // ---- ボタンの引数を読む ----

    private static string? PathOf(object? parameter) => parameter switch
    {
        string path => path,
        HubProjectGroup group => group.Path,
        HubProjectDetail detail => detail.Path,
        HubModificationRow row => row.ProjectPath,
        _ => null,
    };

    private static ModificationRecord? RecordOf(object? parameter) => parameter switch
    {
        HubModificationRow row => row.Record,
        HubMemberRow member => member.Record,
        HubItemDetail detail => detail.Row.Record,
        ModificationRecord record => record,
        _ => null,
    };

    private static string? AvatarIdOf(object? parameter) => parameter switch
    {
        string id => id,
        HubAvatarGroup group => group.AvatarItemId,
        HubAvatarDetail detail => detail.AvatarItemId,
        HubModificationRow row => row.AvatarItemId,
        _ => null,
    };
}

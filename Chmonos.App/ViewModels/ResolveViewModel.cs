using System.Collections.ObjectModel;
using System.IO;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Resolution;
using Chmonos.Core.Scanning;
using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 未確定画面。BoothIDが決まらなかったファイルに、IDを与えるか管理対象から除外する。
///
/// ID確定だけをまとめて先に片付ける形にしている（設計メモの Resolve → Edit）。
/// 1件ごとにID確定とメタデータ入力を交互にやらないのは、
/// 調べる作業と主観で決める作業とで頭の使い方が違うため。
/// 確定したものはこの画面で溜めておき、最後にまとめて編集へ送る。
/// </summary>
public sealed partial class ResolveViewModel : ViewModelBase, ISelectionScreen, ILeavingScreen
{
    private readonly AppServiceContainer _services;
    private readonly MainViewModel _main;

    /// <summary>
    /// 離れたら一覧の読み直しを取り消す（既知 P8）。この画面は開くたびに作り直すので、離れた後の一覧は誰も見ない。
    /// **候補の検索は止めない**——人が押した長い作業で、どの画面からでも止められるようにしてある（C2）。
    /// 未確定の突き合わせ（書き込み）も止めない
    /// </summary>
    private readonly CancellationTokenSource _leaving = new();

    public void OnLeaving()
    {
        _leaving.Cancel();
        ReflectSettledInSearch();

        // 主画面はアプリと同じ寿命、この画面は開くたびに作り直す。外さないと捨てた画面が知らせを受け続ける
        _main.PropertyChanged -= OnMainChanged;
        UnsubscribeQueue();
    }

    private void OnMainChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainViewModel.LongJobBlockedNote))
        {
            OnPropertyChanged(nameof(ProposeHint));
        }
    }

    /// <summary>
    /// 「自動検索」の吹き出し。長い作業が走っていて押せない間は、その理由に差し替える（黙って押せなくしない）。
    /// ほかのファイルの自動検索が走っているときは、そう言う（メモ60：検索は1本ずつで、ほかの行の検索を妨げる）。
    /// </summary>
    public string ProposeHint => _main.ResolveSearch.IsRunning && !_main.ResolveSearch.IsSearching(SearchTargetPath)
        ? OtherSearchHint
        : _main.IsLongJobRunning
            ? _main.LongJobBlockedNote
            : HasCachedSearch
                ? "BOOTHで検索し直し、候補を新しい結果に置き換えます。"
                : "このファイル名でBOOTHを検索し、下の「候補」に表示します。";

    /// <summary>ユーザの例「ほかの商品の検索を進めています。」を ui-wording で整えた（行はまだ商品ではないのでファイルと言う）。</summary>
    internal const string OtherSearchHint = "ほかのファイルの候補を検索中です。終わるか、下のバーで中止してからお試しください。";

    /// <summary>
    /// 候補の欄の「設定」のリンクの後ろに続ける文（ユーザのメモ 2026-11-18：裏で先に自動検索しておく設定があることが画面から分からなかった）。
    /// 設定の項目の名前をそのまま出し、設定の画面で探せるようにする
    /// </summary>
    public const string PrefetchSettingNote = "の「未確定の候補を先に検索しておく」を入れると、自動検索を裏で先に済ませておけます。";

    /// <summary>
    /// 先に検索しておく設定が切のときだけ、候補の欄に案内を出す。入にした人には言うことが無い（ボタンが「再検索」になって分かる）
    /// </summary>
    public bool ShowsPrefetchSettingNote => !_services.Settings.PrefetchCandidateSearch;

    /// <summary>案内の「設定」のリンク。設定の画面へ移る（取り込み画面の監視の欄と同じ）。</summary>
    public RelayCommand ShowSettingsCommand => _main.ShowSettingsCommand;

    /// <summary>設定の画面を経ずに変わることもあるので（外から使う API の書き込みなど）、書いたときに出し分けを直す。合図は書いたスレッドから来る</summary>
    private void OnSettingsChanged(Core.Models.AppSettings settings)
        => RunOnUiThread(() =>
        {
            OnPropertyChanged(nameof(ShowsPrefetchSettingNote));
            // 「候補あり」の絞り込みは先回りの設定と連動して出し入れする（切ったら「すべて」へ戻る）
            RecountStatusFilters();
        });

    /// <summary>
    /// 登録の後で1件だけ読んで検索の写しに足せなかった商品（読み直しの途中に足した分が上書きされたなど）の保険。
    /// 画面を離れるとき・編集へ送るときに、写しに無い商品があるときだけ1回読み直す（ユーザ判断 2026-09-28）。
    /// 編集へ送ると溜めたIDは空になるので、離れる時点では見えない。送る前にここを通す
    /// </summary>
    private void ReflectSettledInSearch()
    {
        if (_settledItemIds.Any(id => _main.Search.FindItem(id) is null))
        {
            _main.ReloadLibraryAsync().Forget();
        }
    }

    /// <summary>
    /// 確定・登録した商品を溜め、その商品だけを読んで検索の写しに足す（既にあれば差し替える）。
    ///
    /// 前は画面を離れるまで検索に出なかった（ユーザ判断 2026-09-29）。全件の読み直しは2000件で数秒かかり、
    /// 確定のたびに重ねると固まるので1件だけ読む。写しの件数が変わるのでナビの「商品 n 件」も合う。
    /// 一覧から外す（<see cref="AfterSettled"/>）より前に呼ぶ：フォルダビューに組み込んだときは残りの数が減ったのを見て、
    /// 検索の写しから木を組み直すので、その前に写しへ入っている必要がある
    /// </summary>
    private Task NoteSettledAsync(string itemId) => _main.NoteResolveSettledAsync(itemId);

    /// <summary>「取り込み中に n 件増えました」の1行を出すために見る。</summary>
    public MainViewModel Main => _main;
    /// <summary>登録して、まだ編集へ送っていない商品のID。画面を離れても残るよう主画面が持つ。</summary>
    private List<string> _settledItemIds => _main.ResolveSettledItemIds;

    private UnresolvedRow? _selected;
    private string _itemIdInput = string.Empty;
    private string _localNameInput = string.Empty;
    private ItemPreview? _preview;
    private string _statusText = string.Empty;
    private bool _isBusy;

    /// <param name="scope">
    /// 扱う未確定を絞る。フォルダビューの右側に組み込むとき、選んだファイル（またはフォルダの下）だけにする（ユーザ判断 2026-09-13）。
    /// </param>
    public ResolveViewModel(AppServiceContainer services, MainViewModel main, Func<UnresolvedFile, bool>? scope = null)
    {
        _services = services;
        _main = main;
        _scope = scope;

        FilesView = System.Windows.Data.CollectionViewSource.GetDefaultView(Files);
        Files.CollectionChanged += (_, _) => RefreshOriginZipListed();
        FilesView.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(
            nameof(UnresolvedRow.GroupKey), null, StringComparison.OrdinalIgnoreCase));
        FilesView.Filter = row => row is UnresolvedRow file && MatchesFilter(file);
        ClearFilterCommand = new RelayCommand(() => FilterText = string.Empty);

        // 走っている最中に止めるのは「書き込む操作」だけにする。
        // 候補を出す・候補を確認する・ブラウザで開くは読み取りだけなので、
        // 確定を待っている間も次のファイルを調べられる
        // （確定処理は開始時に対象を控えるので、途中でプレビューが変わっても安全）
        // ほかの長い作業（検出・書き出し・移動・別のファイルの検索）が走っている間は押せない。帯は1本しか持てず、
        // 重ねると後から始めた方が帯と「中止」の宛先を奪い、先に終わった方が帯ごと消していた（ユーザ判断 2026-10-01）
        ProposeCommand = new RelayCommand(() => ProposeAsync().Forget(), () => HasSelection && !_main.IsLongJobRunning);
        _main.PropertyChanged += OnMainChanged;
        SubscribeQueue();
        // 取得中は押せないようにする。他のボタンには入っていて、ここだけ抜けていた
        PreviewCommand = new RelayCommand(() => PreviewAsync(ItemIdInput).Forget(), () => CanPreview && !IsBusy);
        UseCandidateCommand = new RelayCommand(parameter => UseCandidateAsync(parameter).Forget(), parameter => parameter is CandidateRow);
        RegisterCandidateCommand = new RelayCommand(
            parameter => RegisterCandidateAsync(parameter).Forget(),
            parameter => parameter is CandidateRow { CanRegisterDirectly: true } && (HasChecked || (HasSelection && !IsBlockedByListedZip)) && !IsBusy && !IsTargetQueued);
        // どれも今の対象に効く（ResolveViewModel.Target.cs）。チェックした物は、元のzipが未確定にある中身が混ざっていれば押したときに理由を言って止める。
        // 登録の列にいる物は押せない（2回積まない・登録の途中で外さない。ほかの行は押せる。メモ60）
        // BOOTHで見つからなかったIDのまま登録する形のときも、同じボタンで登録する（名前が要る。ResolveViewModel.Unpublished.cs）
        AssignCommand = new RelayCommand(() => AssignAsync().Forget(),
            () => (HasPreview || (IsUnpublishedForm && !string.IsNullOrWhiteSpace(LocalNameInput))) && (HasChecked || (HasSelection && !IsBlockedByListedZip)) && !IsBusy && !IsTargetQueued);
        ExcludeCommand = new RelayCommand(() => ExcludeAsync().Forget(), () => (HasSelection || HasChecked) && !IsBusy && !IsTargetQueued);
        // 行の右クリックは、右クリックした行（束）に効く。チェックした物に効かせると、右クリックした行とは別の物が外れる
        ExcludeRowCommand = new RelayCommand(() => ExcludeAsync(useChecked: false).Forget(),
            () => HasSelection && !IsBusy && !ActiveRows.Any(row => Queue.JobFor(row.File.Hash) is not null));
        UseLocalNameCommand = new RelayCommand(
            parameter => { if (parameter is string name) { LocalNameInput = name; } },
            parameter => parameter is string);
        RegisterLocalCommand = new RelayCommand(
            () => RegisterLocalAsync().Forget(),
            () => (HasChecked || (HasSelection && !IsBlockedByListedZip)) && !IsBusy && !IsTargetQueued && !string.IsNullOrWhiteSpace(LocalNameInput));
        SendSettledToEditCommand = new RelayCommand(SendSettledToEdit, () => _settledItemIds.Count > 0);
        OpenLastSettledCommand = new RelayCommand(() => OpenLastSettledAsync().Forget(), () => _settledItemIds.Count > 0);
        OpenBoothCommand = new RelayCommand(OpenBoothSearch, () => HasSelection);

        InitializeStatusFilter();
        ActivateGroupCommand = new RelayCommand(ActivateGroup, parameter => parameter is string);
        // 取り込みで未確定が増えたときに読み直す。画面ごと作り直すのが一番確実
        ReloadCommand = new RelayCommand(_main.ShowResolve);
        SelectAllCommand = new RelayCommand(SelectAll);
        RegisterFolderOfCommand = new RelayCommand(parameter => RegisterFolderOfAsync(parameter).Forget(), parameter => parameter is string && HasPreview && !IsBusy);
        UseOriginZipCommand = new RelayCommand(UseOriginZip, () => CanUseOriginZip);
        UndoExcludeCommand = new RelayCommand(() => UndoExcludeAsync().Forget(), () => HasUndoExclude && !IsBusy);
        OpenExclusionsCommand = new RelayCommand(() => OpenExclusionsAsync().Forget(), () => HasExcluded && !IsBusy);
        RevealCommand = new RelayCommand(RevealSelected, () => HasSelection);
        CopyFileNameCommand = new RelayCommand(CopyFileName, () => HasSelection);
        OpenImportCommand = new RelayCommand(_main.ShowImport);
        ClearChecksCommand = new RelayCommand(ClearChecks);

        ReloadAsync().Forget();
    }

    /// <summary>束の見出しの文字を押したとき。束を対象にする（右の帯が「zipの中身 n 件」などになる）。</summary>
    public RelayCommand ActivateGroupCommand { get; }

    /// <summary>「取り込み中に n 件増えました」を押したときの読み直し。</summary>
    public RelayCommand ReloadCommand { get; }

    public RelayCommand SelectAllCommand { get; }

    public RelayCommand RegisterFolderOfCommand { get; }

    public RelayCommand UseOriginZipCommand { get; }

    /// <summary>外した直後だけ出す「外した n 件を戻す」。元の記録のまま戻す（open.md 132）。</summary>
    public RelayCommand UndoExcludeCommand { get; }

    /// <summary>「除外の解除…」（open.md 132）。</summary>
    public RelayCommand OpenExclusionsCommand { get; }

    public RelayCommand RevealCommand { get; }

    public RelayCommand CopyFileNameCommand { get; }

    public RelayCommand OpenImportCommand { get; }

    // ---- 左の一覧を探す（ユーザ指示 2026-09-17：件数が多く、どこを見ればよいか分からなかった） ----

    private static readonly System.Globalization.CompareInfo Compare = System.Globalization.CultureInfo.CurrentCulture.CompareInfo;

    /// <summary>探すときは大文字小文字・かなの種類・全角半角を区別しない（ほかの画面と同じ）。</summary>
    private const System.Globalization.CompareOptions Loose = System.Globalization.CompareOptions.IgnoreCase
        | System.Globalization.CompareOptions.IgnoreKanaType | System.Globalization.CompareOptions.IgnoreWidth;

    private string _filterText = string.Empty;

    /// <summary>一覧を探す語。空白で区切った語がすべて、ファイル名・フォルダ・展開元のzipの名前のどれかに入っている行だけを出す。</summary>
    public string FilterText
    {
        get => _filterText;
        set
        {
            if (SetField(ref _filterText, value))
            {
                OnPropertyChanged(nameof(HasFilterText));
                ApplyListFilter();
            }
        }
    }

    public bool HasFilterText => FilterText.Length > 0;

    public RelayCommand ClearFilterCommand { get; }

    /// <summary>文字で探す語と、状態の絞り込み（<see cref="StatusFilter"/>）の両方に合う行か。</summary>
    private bool MatchesFilter(UnresolvedRow row)
    {
        if (!MatchesStatus(row))
        {
            return false;
        }

        var words = FilterText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.All(word =>
            Compare.IndexOf(row.FileName, word, Loose) >= 0
            || Compare.IndexOf(row.DirectoryText, word, Loose) >= 0
            || (row.Origin is { } origin && Compare.IndexOf(origin.ArchiveName, word, Loose) >= 0));
    }

    public RelayCommand ClearChecksCommand { get; }

    /// <param name="keepSelection">
    /// 選んでいる行が外す物に入っていなければ、その行を選んだままにする。1件の登録の間に別の行を選び直していたときに使う
    /// （終わった時に一覧の先頭へ飛ぶと、見ていた行が消えたように見える。外部の点検20）
    /// </param>
    private void RemoveRows(IReadOnlyList<UnresolvedRow> rows, bool keepSelection = false)
    {
        var viewing = keepSelection && Selected is { } selected && !rows.Contains(selected) ? selected : null;
        ForgetExcluded();
        foreach (var row in rows)
        {
            row.SelectionChanged -= OnCheckedChanged;
            Files.Remove(row);
        }

        // 片付いた物の検索の結果は、もう選ばれないので忘れる（開いている間に膨らみ続けないように）
        ForgetSearches(rows.Select(row => row.File.Hash));

        OnPropertyChanged(nameof(RemainingCount));
        OnPropertyChanged(nameof(RemainingText));
        OnPropertyChanged(nameof(RemainingToolTip));
        OnPropertyChanged(nameof(SettledCount));
        OnPropertyChanged(nameof(HasSettled));
        OnPropertyChanged(nameof(SettledText));
        RecountStatusFilters();
        OnCheckedChanged();

        // 片付けた直後にナビの件数も減らす。次に画面を開き直すまで古い数字が残ると、
        // 作業が進んでいないように見える
        _main.RefreshBadges();

        if (viewing is not null && Files.Contains(viewing))
        {
            // 見ている行と入力欄はそのまま。欄へ焦点を送り直すと、打っている途中の入力を邪魔する
            Selected = viewing;
            return;
        }

        Selected = Files.FirstOrDefault();
        RequestItemIdFocus(ItemIdFocusReason.Settled);
    }

    /// <summary>
    /// 登録が終わったときに、まだその行を見ているか。行は読み直しで作り直されるので、ハッシュで比べる（列の登録と同じ）
    /// </summary>
    private bool IsStillViewing(UnresolvedRow row)
        => Selected is { } selected && string.Equals(selected.File.Hash, row.File.Hash, StringComparison.OrdinalIgnoreCase);

    public RangeObservableCollection<UnresolvedRow> Files { get; } = [];

    /// <summary>フォルダごとに束ねた表示用のビュー。一覧の見出しがそのまま操作の単位になる。</summary>
    public System.ComponentModel.ICollectionView FilesView { get; }

    public ObservableCollection<CandidateRow> Candidates { get; } = [];

    public RelayCommand ProposeCommand { get; }

    public RelayCommand PreviewCommand { get; }

    public RelayCommand UseCandidateCommand { get; }

    /// <summary>候補の行の「登録」。商品名が分かっている候補だけ（<see cref="CandidateRow.Direct"/>）。</summary>
    public RelayCommand RegisterCandidateCommand { get; }

    public RelayCommand AssignCommand { get; }

    public RelayCommand ExcludeCommand { get; }

    /// <summary>一覧の行の右クリックの「管理対象から除外する」。チェックに関わらず、その行（束）に効く。</summary>
    public RelayCommand ExcludeRowCommand { get; }

    public RelayCommand RegisterLocalCommand { get; }

    /// <summary>
    /// 名前の候補。**自動では入れず、押したら入る。**（Q6）
    ///
    /// 登録簿の名前は他商品の記述から拾った推定を含むので、自動で入れると
    /// それが観測なのか推定なのかが後から分からなくなる。
    /// 押して入れば「自分が決めた」記録になり、
    /// 「推定には出典と要確認を添える」という方針とも揃う。
    /// </summary>
    public ObservableCollection<string> LocalNameSuggestions { get; } = [];

    public bool HasLocalNameSuggestions => LocalNameSuggestions.Count > 0;

    public RelayCommand UseLocalNameCommand { get; }

    public RelayCommand SendSettledToEditCommand { get; }

    /// <summary>
    /// 最後に登録した商品を開く（動線の点検 D3）。以前は編集へ送るしかなく、正しく結び付いたかを
    /// 商品ページでその場で確かめられなかった
    /// </summary>
    public RelayCommand OpenLastSettledCommand { get; }

    public RelayCommand OpenBoothCommand { get; }

    public UnresolvedRow? Selected
    {
        get => _selected;
        set
        {
            if (SetField(ref _selected, value))
            {
                OnSelectionChanged();
            }
        }
    }

    public bool HasSelection => Selected is not null;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetField(ref _isBusy, value))
            {
                RelayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    public bool HasStatus => StatusText.Length > 0;

    public string ItemIdInput
    {
        get => _itemIdInput;
        set
        {
            if (SetField(ref _itemIdInput, value))
            {
                OnPropertyChanged(nameof(CanPreview));

                // 下に出ている商品と違うIDに書き換えたら、その商品の確かめは引っ込める（外部の点検 2026-10-07）。
                // 残すと、欄は別のIDなのに「このIDで登録」が下の商品へ登録した。同じ商品のURLを貼っただけなら残す
                if (Preview is { } shown && ParseItemIdInput(value) != shown.Id)
                {
                    Preview = null;
                }

                // 見つからなかったIDから書き換えたら、そのIDのまま登録する形は引っ込める（書き換えたIDはまだ確かめていない）
                RaiseUnpublishedForm();
            }
        }
    }

    /// <summary>
    /// BOOTHに無い商品として登録するときの名前。
    /// 選び直すたびにファイル名から下書きを入れる（そのままでも通るように）。
    /// </summary>
    public string LocalNameInput
    {
        get => _localNameInput;
        set
        {
            if (SetField(ref _localNameInput, value))
            {
                RelayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// 登録したときに付く仮ID。押す前に見せる（何が起きるかを隠さない）。
    /// 選んでいるときは選んだ1件目から決まる（登録の命令は先頭のファイルで仮IDを決め、対象は一覧の順に1件目から並ぶ）
    /// </summary>
    public string LocalIdPreview
        => (Files.FirstOrDefault(row => row.IsSelected) ?? Selected) is { } row
            ? LocalItemId.For(row.File.Hash)
            : string.Empty;

    public bool CanPreview => ItemIdInput.Trim().Length > 0;

    public ItemPreview? Preview
    {
        get => _preview;
        private set
        {
            if (SetField(ref _preview, value))
            {
                OnPropertyChanged(nameof(HasPreview));
                OnPropertyChanged(nameof(ShowsOverturnedImages));
                OnPropertyChanged(nameof(PreviewTitle));
                OnPropertyChanged(nameof(PreviewDetail));
                OnPropertyChanged(nameof(PreviewOwnedNote));
                OnPropertyChanged(nameof(IsPreviewOwned));
                OnPropertyChanged(nameof(AssignOutcomeText));
                OnPropertyChanged(nameof(HasAssignOutcome));
                OnPropertyChanged(nameof(CanRegisterFolder));
                OnPropertyChanged(nameof(RegisterFolderText));
                OnPropertyChanged(nameof(RegisterFolderToolTip));
                OnPropertyChanged(nameof(FolderBarText));
                OnPropertyChanged(nameof(RegisterTargetSummary));
                OnPropertyChanged(nameof(RegisterTargetFolder));
                RelayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasPreview => Preview is not null;

    public string PreviewTitle => Preview?.Name ?? string.Empty;

    public string PreviewDetail => Preview is null
        ? string.Empty
        : string.Join("　", new[]
        {
            Preview.ShopName,
            Preview.CategoryText,
            Preview.Price is { } price ? $"¥{price:N0}" : null,
            Preview.PublishedAt is { } published ? $"公開 {published:yyyy-MM-dd}" : null,
        }.Where(part => !string.IsNullOrEmpty(part)));

    public bool IsPreviewOwned => Preview?.IsAlreadyOwned == true;

    /// <summary>
    /// 商品の状態。文ではなくチップにして、商品の情報の一部として見せる。
    /// 説明を読んでいる途中に文で出すと、状態の断り書き（＝だから何かができない）に読める。
    /// </summary>
    public string PreviewOwnedNote => "ライブラリにあり";

    /// <summary>
    /// 押したら何が起きるか。ボタンのすぐ上に、既にあるかどうかに関わらず必ず出す。
    /// 「追加されるのかされないのか」を文から読み取らせないための行。
    /// </summary>
    public string AssignOutcomeText => Preview is null
        ? IsUnpublishedForm ? $"登録すると：BOOTHで非公開の商品として新しく作って、{OutcomeSubject}を紐付けます" : string.Empty
        : IsPreviewOwned
            ? $"登録すると：{OutcomeSubject}が、既にある商品に加わります"
            : $"登録すると：この商品を新しく作って、{OutcomeSubject}を紐付けます";

    /// <summary>束や選んだ物のときは件数まで言う。1件のつもりで押して全件が動くことが無いように。対象は帯にも出ているが、押す直前のここでも言う</summary>
    private string OutcomeSubject => HasChecked
        ? $"選択した {CheckedCount} 件"
        : ActiveGroup is null ? "このファイル" : GroupSubject;

    /// <summary>束を言う言い方。zipの中身かフォルダのファイルかで分ける。</summary>
    private string GroupSubject => GroupSubjectParts is var (before, name, after) ? before + name + after : string.Empty;

    /// <summary>
    /// 束の言い方を「前・名前・後」に分けた物。上のバーは名前の所だけを「…」で切り、「の中身 n 件」を残すのに使う。
    /// 束でなければ null。
    /// </summary>
    private (string Before, string Name, string After)? GroupSubjectParts => ActiveGroup is null
        ? null
        : ActiveRows.FirstOrDefault()?.HasOrigin == true
            ? ("元zip「", ActiveGroup, $"」の中身 {ActiveRows.Count} 件")
            : ("フォルダ「", Path.GetFileName(ActiveGroup), $"」のファイル {ActiveRows.Count} 件");

    public bool HasAssignOutcome => Preview is not null || IsUnpublishedForm;

    public int RemainingCount => Files.Count;

    private readonly Func<UnresolvedFile, bool>? _scope;

    /// <summary>
    /// フォルダビューの右側に組み込んだとき（ユーザ判断 2026-09-13：未確定の画面の右側をそのまま組み込む）。
    /// 上の帯と左の一覧を隠し、絞った分（<c>scope</c>）だけを扱う。
    /// </summary>
    public bool IsEmbedded { get; init; }

    public bool ShowsChrome => !IsEmbedded;

    private PaneColumn? _listPane;

    /// <summary>左の一覧の列。単独の画面ではドラッグで幅を変えられる（ユーザ判断 2026-09-14）。組み込んだときは一覧を出さない（幅0）。</summary>
    public PaneColumn ListPane => _listPane ??= new PaneColumn(_services.PaneWidths, "resolve.list", remembersCollapse: true)
    {
        Fixed = IsEmbedded ? new System.Windows.GridLength(0) : null,
    };

    /// <summary>
    /// 見出しの件数は登録する回数（zipの中身・展開したフォルダは1件）で数える（ユーザ指示 2026-09-29）。
    /// ナビの札も同じ数え方（<see cref="MainViewModel"/> の件数の読み直し）。ファイルの数は吹き出しに出す
    /// </summary>
    public string RemainingText => $"未確定 {UnresolvedUnits.Count(Files.Select(row => row.UnitKey))} 件";

    public string RemainingToolTip => $"ファイルは {Files.Count} 件です。zipやフォルダでまとまるファイルは1件と数えます。";

    public int SettledCount => _settledItemIds.Count;

    public bool HasSettled => _settledItemIds.Count > 0;

    public string SettledText => $"登録して、まだ編集へ送っていない商品 {_settledItemIds.Count} 件";

    // --- 選択中ファイルの手掛かり ---

    public IReadOnlyList<string> SelectedPaths => Selected?.File.Paths ?? [];

    public IReadOnlyList<string> SelectedContents => Selected?.File.Contents ?? [];

    public bool HasContents => SelectedContents.Count > 0;

    public string ContentsSummary => $"zipの中身 {SelectedContents.Count} 件";

    /// <summary>
    /// 「ファイル情報」の zip の中身を開いているか（2026-12-11・ユーザ判断 D：既定は畳む）。
    /// 仕分けの大半は中身を見ずに決まり、開いたままだと出口のタブが下へ押される。
    /// 開いたら次のファイルでも開いたままにしたいので、アプリを閉じるまで static で覚える（設定には書かない）
    /// </summary>
    private static bool s_contentsExpanded;

    public bool IsContentsExpanded
    {
        get => s_contentsExpanded;
        set
        {
            if (s_contentsExpanded != value)
            {
                s_contentsExpanded = value;
                OnPropertyChanged();
            }
        }
    }

    public string? ZoneText => Selected?.File.ZoneHostUrl;

    public bool HasZone => !string.IsNullOrEmpty(ZoneText);

    /// <summary>記録にあった元zipのパス。今もそこにあるとは限らない（消した・別のPCで展開した）。</summary>
    public string? SelectedOriginText => Selected?.Origin is { } origin
        && !string.Equals(origin.ArchivePath, Selected.File.Paths.FirstOrDefault(), StringComparison.OrdinalIgnoreCase)
            ? origin.ArchivePath
            : null;

    public bool HasSelectedOrigin => SelectedOriginText is not null;

    /// <summary>
    /// 選んだファイルが展開した中身で、元のzipが今もディスクにあるか。あれば「元zipで登録」を出す（ユーザ指示 2026-09-17）。
    /// zipで登録するのが一番きれい——配布された単位と一致し、展開したフォルダは自動で対象から外れる。
    /// zipがあるかは一覧を読むときにzipごとに1回だけ見てある（<see cref="UnresolvedRow.HasOriginZip"/>）。
    /// </summary>
    public bool CanUseOriginZip => Selected?.HasOriginZip == true;

    /// <summary>
    /// 元のzipの行を選ぶ。そこから普通に商品IDを決めて登録できる。
    /// zipが未確定の一覧に無いとき（既に商品に結び付いている・取り込んでいない）は、選ぶ先が無いので理由と次の一手を言う。
    /// </summary>
    private void UseOriginZip()
    {
        if (Selected?.Origin is not { } origin)
        {
            return;
        }

        var zipRow = Files.FirstOrDefault(row =>
            string.Equals(row.File.Paths.FirstOrDefault(), origin.ArchivePath, StringComparison.OrdinalIgnoreCase));
        if (zipRow is not null)
        {
            Selected = zipRow;
            return;
        }

        // 押した帯の中で答える（前は「商品IDで登録」の欄へ画面を送っていた。押した所から離れた所へ飛ぶ作りはやめた。メモ22）
        OriginZipNote = OriginZipUnlistedText(origin.ArchiveName);
    }

    private bool _isLoaded;
    private bool _loadFailed;

    /// <summary>
    /// 一覧を一度でも読み終えたか。読み終えるまでは一覧が0件なので、「未確定のファイルはありません」と
    /// 区別するために要る（E1：読み込み中・探して0件・1つも無いを言い分ける）。
    /// </summary>
    public bool IsLoaded
    {
        get => _isLoaded;
        private set => SetField(ref _isLoaded, value);
    }

    /// <summary>一覧を読めなかった。空の表示は出さず、上の1行で理由を言う。</summary>
    public bool LoadFailed
    {
        get => _loadFailed;
        private set => SetField(ref _loadFailed, value);
    }

    /// <summary>
    /// 開くたびに、既にitem側が持っているファイルを未確定から均してから読み直す。
    /// 確定の途中で落ちると両方に残るため。
    /// </summary>
    public async Task ReloadAsync()
    {
        var healed = 0;
        string? failure = null;
        var token = _leaving.Token;

        try
        {
            // 均すのは書き込みなので、離れても取り消さない（途中で止めると両方に残ったままになる）
            healed = await _services.Commands.ExecuteAsync(new UiCommand.ReconcileUnresolved())
                is CommandResult.Counted counted ? counted.Count : 0;

            // 元のzipが登録済みの中身を出さないために、商品が持っているファイルの場所を読む
            await LoadOwnedPathsAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception) when (exception is IOException or System.Text.Json.JsonException)
        {
            // 均せなくても一覧は出す。黙って空にする方がずっと悪い
            Core.Diagnostics.AppLog.Error("未確定の画面：突き合わせ", exception);
            failure = "未確定の一覧の照合に失敗しました。確定済みのものが一覧に残っていることがあります。"
                + Core.Services.FailureText.Cause(exception) + "　画面を開き直すともう一度試します。";
        }

        // 行は裏で組む（ディスクを見る所を画面のスレッドに乗せない）。差し替えは下で画面のスレッドに戻してから
        ReloadedRows? reloaded = null;
        Exception? loadError = null;
        try
        {
            reloaded = await BuildReloadAsync();
        }
        catch (Exception exception) when (exception is IOException or System.Text.Json.JsonException)
        {
            loadError = exception;
        }

        // 読み込みはUIスレッド以外で終わることがあるので、必ず戻してから触る
        RunOnUiThread(() =>
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            if (reloaded is not null)
            {
                ApplyReload(reloaded);
            }
            else if (loadError is not null)
            {
                // 読めなかったのを「未確定のファイルはありません」と見せない（E4：失敗を黙って捨てない）。
                // 前はここで落ちると読み込み中の0件のまま残り、無いように見えた
                Core.Diagnostics.AppLog.Error("未確定の画面：一覧の読み込み", loadError);
                failure = "未確定の一覧を読めませんでした。" + Core.Services.FailureText.Cause(loadError)
                    + "　少し待ってから画面を開き直してください。";
                LoadFailed = true;
            }

            IsLoaded = true;

            if (failure is not null)
            {
                StatusText = failure;
            }
            else if (healed > 0)
            {
                StatusText = $"既に登録済みだった {healed} 件を一覧から外しました。";
            }

            OnPropertyChanged(nameof(HasStatus));
        });
    }

    private readonly Dictionary<string, ArchiveContentJudgement> _judgements =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, bool> _originExists = new(StringComparer.OrdinalIgnoreCase);

    private static bool OriginExists(string archivePath, Dictionary<string, bool> cache)
    {
        if (!cache.TryGetValue(archivePath, out var exists))
        {
            exists = File.Exists(archivePath);
            cache[archivePath] = exists;
        }

        return exists;
    }

    /// <summary>裏で組んだ一覧。画面のスレッドでは <see cref="ApplyReload"/> で1回で差し替えるだけにする。</summary>
    internal sealed record ReloadedRows(
        List<UnresolvedRow> Rows,
        int HiddenByRegisteredZip,
        Dictionary<string, ArchiveContentJudgement> Judgements,
        Dictionary<string, bool> OriginExists);

    /// <summary>
    /// 一覧を読み直す。**ディスクを見る所は全部裏で行い、一覧は1回で差し替える**（2026-09-24）。
    /// 前は画面のスレッドで、未確定の記録を同期で読み、フォルダごとに中を列挙し（展開物の見分け）、zip ごとに在るかを見て、
    /// 一覧を空にしてから1件ずつ足していた（束でまとめた一覧は1件ごとに振り分け直す）。取り込み元が外付けだと1回に数秒止まり得た
    /// </summary>
    private async Task ReloadRowsAsync() => ApplyReload(await BuildReloadAsync());

    /// <summary>行を裏で組む。画面の状態（商品が持っているファイル・取り込み元・範囲）は、ここで写してから渡す。</summary>
    private Task<ReloadedRows> BuildReloadAsync()
    {
        var scope = _scope;
        var owned = new HashSet<string>(_ownedPaths, StringComparer.OrdinalIgnoreCase);
        var importFolders = _services.Settings.ImportFolders.ToList();
        return Task.Run(() => BuildReload(scope, owned, importFolders));
    }

    private void ApplyReload(ReloadedRows reloaded)
    {
        // 「除外の解除…」を出すかは除外の件数で決める。一覧を読むたびに合わせる（ほかの画面・取り込みで除外が増減する）
        RefreshExcludedCountAsync().Forget();
        ForgetExcluded();

        // 見分けと zip の有無の控えは、この後の操作（元zipで登録した後に中身を外すなど）でも使う
        _judgements.Clear();
        foreach (var (key, value) in reloaded.Judgements)
        {
            _judgements[key] = value;
        }

        _originExists.Clear();
        foreach (var (key, value) in reloaded.OriginExists)
        {
            _originExists[key] = value;
        }

        foreach (var row in reloaded.Rows)
        {
            row.SelectionChanged += OnCheckedChanged;
        }

        // 読み直して消えたファイルの検索の結果を忘れる（元zipで登録して中身が隠れた・別の画面で片付いたなど）。
        // 絞った一覧（フォルダビューの右側）は一部しか持たないので、見えない物まで消えたと扱わず、この画面で消えた物だけにする
        var remaining = reloaded.Rows.Select(row => row.File.Hash).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (_scope is null)
        {
            KeepSearchesOf(remaining);
        }
        else
        {
            ForgetSearches(Files.Select(row => row.File.Hash).Where(hash => !remaining.Contains(hash)));
        }

        Files.ReplaceAll(reloaded.Rows);
        RefreshStatusFilters();
        RefreshGroupChecks();

        HiddenByRegisteredZipCount = reloaded.HiddenByRegisteredZip;
        OnPropertyChanged(nameof(HasHiddenByRegisteredZip));
        OnPropertyChanged(nameof(HiddenByRegisteredZipText));
        OnPropertyChanged(nameof(ShowsInlineHidden));

        Selected = Files.FirstOrDefault();
        OnPropertyChanged(nameof(RemainingCount));
        OnPropertyChanged(nameof(RemainingText));
        OnPropertyChanged(nameof(RemainingToolTip));

        // 作り直した行に、列と検索の様子を入れ直す（画面を離れて戻っても、待っている行・登録中の行が分かるように）
        RefreshQueueState();
    }

    private ReloadedRows BuildReload(Func<UnresolvedFile, bool>? scope, IReadOnlySet<string> owned, IReadOnlyList<string> importFolders)
        => BuildRows(_services.Store.Unresolved.Load().Where(file => scope?.Invoke(file) ?? true).ToList(), owned, importFolders);

    /// <summary>
    /// 未確定の記録から一覧の行を組む。ディスクを見るので裏のスレッドで呼ぶ。
    /// ナビの札の件数（<see cref="MainViewModel"/>）も、画面と同じ単位で数えるためにこれで組む。
    /// </summary>
    /// <param name="owned">商品が持っているファイルの場所（元のzipが登録済みの中身は出さない）。</param>
    /// <param name="importFolders">取り込み元（展開物の根をここより広げない）。</param>
    internal static ReloadedRows BuildRows(List<UnresolvedFile> unresolved, IReadOnlySet<string> owned, IReadOnlyList<string> importFolders)
    {
        var judgements = new Dictionary<string, ArchiveContentJudgement>(StringComparer.OrdinalIgnoreCase);
        var originExists = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<UnresolvedRow>();

        // フォルダの列挙は、この1回の組み立ての間だけ覚える（またいで持つと、中身が変わったのに古い見分けを返す）
        var contentPass = new ArchiveContentDetector.Pass();

        // 元zipの分かるものを先に、zip名の順で並べる（一覧の束はこの並びで出る）。
        // 分からないものは従来どおりフォルダごとにまとめる。1つのアーカイブを展開した中身が
        // 固まって見えるので、まとめて外す判断がしやすい
        var withOrigin = unresolved
            .Select(file => (File: file, Origin: UnresolvedOrigin.For(file)))
            .OrderBy(entry => entry.Origin is null)
            .ThenBy(entry => entry.Origin?.ArchiveName
                ?? (entry.File.Paths.Count > 0 ? Path.GetDirectoryName(entry.File.Paths[0]) : string.Empty),
                StringComparer.OrdinalIgnoreCase)
            // zip自身を、そのzipを展開した中身の束より先に置く（束はこの並びの順に出る）
            .ThenBy(entry => entry.Origin is { } origin && entry.File.Paths.Count > 0
                && string.Equals(origin.ArchivePath, entry.File.Paths[0], StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenByDescending(entry => entry.File.SizeBytes)
            .ToList();

        // 展開物の根が別の物まで巻き込んでいないかを見るための場所（zipの中身・zip自身・商品が持っているファイル）
        var rootContext = new UnpackRootContext(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            withOrigin
                .Where(entry => entry.Origin is not null && entry.File.Paths.Count > 0)
                .Select(entry => entry.File.Paths[0])
                .Concat(owned)
                .ToList(),
            importFolders);

        var hiddenByRegisteredZip = 0;
        foreach (var (file, origin) in withOrigin)
        {
            var path = file.Paths.Count > 0 ? file.Paths[0] : string.Empty;

            // 元のzipが登録済みで今もあるなら、中身は出さない（同じ配布物の写し。zipを消せば戻ってくる）
            if (IsCoveredByRegisteredZip(file, origin, owned, originExists))
            {
                hiddenByRegisteredZip++;
                continue;
            }

            // 展開物の中身かどうかを見ておく。フォルダ単位で同じ結果になるので、
            // 1件ごとにディスクを叩き直さないようキャッシュする
            var judgement = path.Length > 0 ? JudgeCached(path, judgements, contentPass) : ArchiveContentJudgement.NotContent;

            // 元のzipが今もあるか（zipごとに1回だけ見る）。あれば「zipが無い展開物」ではない——
            // フォルダの目印（.unitypackage・.url）だけで決めると、zipが残っていても「zipが無い」と出た（画面で確かめて見つけた 2026-09-17）
            var originRemains = origin is not null && OriginExists(origin.ArchivePath, originExists);

            var row = new UnresolvedRow
            {
                File = file,
                FileName = path.Length > 0 ? Path.GetFileName(path) : file.Hash[..12],
                DirectoryText = path.Length > 0 ? Path.GetDirectoryName(path) ?? string.Empty : string.Empty,
                SizeText = Core.Models.DisplayText.Size(file.SizeBytes),
                IsArchiveContent = judgement.IsContent && !originRemains,
                HasOriginZip = originRemains && !string.Equals(origin!.ArchivePath, path, StringComparison.OrdinalIgnoreCase),
                ContentReason = judgement.Reason,
                ProductFolder = judgement.ProductFolder,
                UnpackRoot = judgement.IsContent && !originRemains && path.Length > 0
                    ? UnpackRootFor(path, judgement.ProductFolder, rootContext)
                    : null,
                Origin = origin,
            };

            rows.Add(row);
        }

        return new ReloadedRows(rows, hiddenByRegisteredZip, judgements, originExists);
    }

    private void OnSelectionChanged()
    {
        // 選んだ行が検索で隠れていれば検索を消す（「元zipで登録」などで隠れた行へ移ったとき、左で何を選んでいるか分からなかった）
        if (Selected is not null && !MatchesFilter(Selected))
        {
            _filterText = string.Empty;
            OnPropertyChanged(nameof(FilterText));
            OnPropertyChanged(nameof(HasFilterText));
            FilesView.Refresh();
        }

        ResetExitTab();

        // 前の行の束はいったん外す。下の ApplyZipUnit が、選んだ行の zip やフォルダの単位で束を立て直す
        ActiveGroup = null;

        // 取り込みが BOOTH に聞いて「無い」と答えられた行は、初めからそのIDを欄に入れ、そのIDのまま登録する形を出す
        // （ユーザ判断 2026-10-06。前は「情報を確認」でもう一度聞くまで出せなかった）。BOOTHへは聞かない（答えは残してある）
        var notOnBooth = Selected?.NotOnBoothItemId;
        ItemIdInput = notOnBooth ?? string.Empty;
        Preview = null;
        NotOnBoothItemId = notOnBooth;
        _overturnedItemId = null;
        OnPropertyChanged(nameof(ShowsOverturnedImages));
        StatusText = string.Empty;
        OriginZipNote = string.Empty;
        LocalStatusText = string.Empty;
        FolderStatusText = string.Empty;
        CopyNote = string.Empty;
        ClearLocalImages();

        // 名前は下書きを入れておく。そのままでも通る形にしておかないと、
        // 「登録できる」と言いながら毎回入力を強いることになる（決まりは LocalNameDraft）
        ResetLocalNameDraft();

        Candidates.Clear();
        LocalNameSuggestions.Clear();
        AddSamePathCandidates();
        var shown = Candidates.Select(row => row.ItemId).ToHashSet(StringComparer.Ordinal);
        foreach (var id in Selected?.File.CandidateItemIds ?? [])
        {
            // 同じ商品を2行出さない（同じ場所にあった商品の行の方が、名前と理由が分かる）
            if (!shown.Add(id))
            {
                continue;
            }

            Candidates.Add(WithBooth(new CandidateRow
            {
                ItemId = id,
                Title = $"商品ID {id}",
                Source = "取り込み時に読み取った情報",
            }));
        }

        AddRegistryCandidates();

        // 前に探した物なら、その結果と「候補を N 件見つけました」を戻す。探し直しはしない（BOOTHへの問い合わせを増やさない）
        ShowRememberedSearch();

        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(RegisterTargetFolder));
        OnPropertyChanged(nameof(RegisterTargetName));
        OnPropertyChanged(nameof(SearchTargetPath));
        OnPropertyChanged(nameof(SearchTargetText));
        OnPropertyChanged(nameof(RegisterFolderText));
        OnPropertyChanged(nameof(RegisterTargetSummary));
        OnPropertyChanged(nameof(CanRegisterFolder));
        OnPropertyChanged(nameof(SelectedPaths));
        RefreshSelectedPresenceAsync().Forget();
        OnPropertyChanged(nameof(SelectedContents));
        OnPropertyChanged(nameof(HasContents));
        OnPropertyChanged(nameof(ContentsSummary));
        OnPropertyChanged(nameof(ZoneText));
        OnPropertyChanged(nameof(HasZone));
        OnPropertyChanged(nameof(SelectedOriginText));
        OnPropertyChanged(nameof(HasSelectedOrigin));
        OnPropertyChanged(nameof(CanUseOriginZip));

        // 「このファイルだけ」は束ごとに覚え、同じ束の中で選び直しても保つ。別の束や束でない行へ移ったら切る
        // （ユーザ判断 2026-11-18：前は選び直すたびに束へ戻り、同じzipの中身を1件ずつ別の商品にするたびに押し直していた）
        _singleFileOnly = KeepsSingleFile(Selected);
        if (!_singleFileOnly)
        {
            _singleFileGroupKey = null;
        }

        OnPropertyChanged(nameof(SingleFileOnly));
        ApplyZipUnit();
        OnPropertyChanged(nameof(HasStatus));
        OnPropertyChanged(nameof(LocalIdPreview));
        OnPropertyChanged(nameof(HasLocalNameSuggestions));
        RaiseQueueProperties();
        RaiseSearchProperties();
        RelayCommand.RaiseCanExecuteChanged();
    }

    /// <summary>確定する前に中身を見る。設計メモの「候補を入れた時点で1件取得して確認」。</summary>
    private async Task PreviewAsync(string itemId)
    {
        // 数字でもBOOTHの商品URLでも受ける。ブラウザから来るのは普通URLの方
        // 手元の商品のIDはそのまま通す。「BOOTHに無い商品」の仮のIDは数字でもURLでもないので、
        // 通さないと「同じ場所にあった商品」の候補を選んでも「読み取れませんでした」になる（確かめは手元から読む。BOOTHへは行かない）
        var trimmed = ParseItemIdInput(itemId);
        if (trimmed is null)
        {
            StatusText = itemId.Trim().Length == 0
                ? string.Empty
                : "商品IDが読み取れませんでした。数字か、BOOTHの商品ページのURLを入れてください。";
            OnPropertyChanged(nameof(HasStatus));
            return;
        }

        // URLを貼られた場合は、読み取ったIDに置き換えて何を見ているか分かるようにする
        if (trimmed != itemId.Trim())
        {
            ItemIdInput = trimmed;
        }

        // 下に出ている商品と同じIDなら問い合わせ直さない。欄で Enter を重ねて押しても、BOOTH への問い合わせが増えないように
        if (Preview?.Id == trimmed)
        {
            return;
        }

        // 取得の間も左の一覧は選び直せる。選び直した後に届いた結果を入れると、
        // 別のファイルに対して「確定」が押せてしまう。始めた時点の選択と違えば捨てる
        var startedWith = Selected;

        IsBusy = true;

        // BOOTHで非公開と分かっている同じIDを聞き直す間は、名前と画像の枠を消さずに答えを待つ（ユーザ 2026-11-18：
        // 候補の「これで確認」で背の高い枠が一度消えてまた出るので、下の候補の欄が上がって下がり、画面が縦に揺れた）。
        // 答えが来たら下で決め直す。別のIDなら今までどおりすぐ消す（欄の文字と違う枠を残さない）
        if (NotOnBoothItemId != trimmed)
        {
            NotOnBoothItemId = null;
        }

        StatusText = "商品情報を取得しています…";
        try
        {
            var result = await _services.Commands.ExecuteAsync(new UiCommand.PreviewItem(trimmed));

            // 問い合わせの間に選び直した・欄を書き換えた後に届いた結果は捨てる（欄と下の商品を食い違わせない）
            if (!ReferenceEquals(Selected, startedWith) || ParseItemIdInput(ItemIdInput) != trimmed)
            {
                return;
            }

            if (result is CommandResult.PreviewLoaded loaded)
            {
                Preview = loaded.Preview;
                NotOnBoothItemId = null;
                StatusText = string.Empty;

                // 取り込みのときは「無い」と答えられたIDが、聞き直すと公開されていた（ユーザ判断 2026-10-06）。
                // ふつうの「このIDで登録」に戻し、添えてあった画像は登録と一緒に自分で足した画像として入れる（人が選んだ画像を捨てない）。
                // 記録の印は Core が外した。手元から読んだ（ライブラリにあり）ときは BOOTH に聞いていないので、印は変わらない
                if (!loaded.Preview.IsAlreadyOwned && startedWith?.NotOnBoothItemId == loaded.Preview.Id)
                {
                    startedWith.NoteNowOnBooth();
                    _overturnedItemId = loaded.Preview.Id;
                    StatusText = OverturnedStatusText();
                    OnPropertyChanged(nameof(ShowsOverturnedImages));
                }
            }
            else if (result is CommandResult.PreviewNotOnBooth notOnBooth)
            {
                // BOOTHが「無い」と答えたときだけ、このIDのまま登録する道を出す（一時的に届かないときは出さない）
                Preview = null;
                NotOnBoothItemId = notOnBooth.ItemId;

                // このファイルから読み取れたIDなら、欄の下の枠が「非公開です」と言う（同じことを2か所で言わない）。
                // 人が打ったIDは打ち間違いもあり得るので、「IDが違うか、非公開です」を残す
                StatusText = IsNotOnBoothIdFromFile ? string.Empty : notOnBooth.Message;
            }
            else if (result is CommandResult.Failed failed)
            {
                // 届かなかったときは今の答えが無いので、そのIDのまま登録する形は引っ込める（前と同じ）
                Preview = null;
                NotOnBoothItemId = null;
                StatusText = failed.Message;
            }
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasStatus));
        }
    }

    /// <summary>
    /// 「このIDで登録」。今の対象（選んだ物・束・1件）を、確かめた商品のファイルにする。
    /// 1件ずつの登録を順に掛ける（2件目以降は既にある商品へ加わるだけで、BOOTHへは行かない）。
    /// 選んだ物は1件のつもりで押していないかを窓で聞く（1件と束は、帯と「登録すると：」の行で件数を見て押す。キーで1件ずつ片付ける流れを止めない）
    /// </summary>
    private async Task AssignAsync()
    {
        if (Preview is null && IsUnpublishedForm)
        {
            await AssignUnpublishedAsync();
            return;
        }

        if (Preview is null)
        {
            return;
        }

        await AssignPreviewAsync(Preview);
    }

    /// <summary>
    /// 確かめた商品（下見、または候補の行が控えから組んだ物）に今の対象を登録する。「このIDで登録」と候補の行の「登録」で同じ道を通す
    /// （止める条件・持っている商品はその場で・チェックした物は窓で聞く、を分けて書くとずれる）
    /// </summary>
    private async Task AssignPreviewAsync(ItemPreview preview)
    {
        if (Selected is null && !HasChecked)
        {
            return;
        }

        var fromChecked = HasChecked;
        var (targets, blocked) = RegisterTargets();
        if (blocked is not null)
        {
            StatusText = blocked;
            OnPropertyChanged(nameof(HasStatus));
            return;
        }

        if (targets.Count == 0)
        {
            return;
        }

        var itemId = preview.Id;
        if (fromChecked)
        {
            var answer = Services.Notice.Show(
                $"{TargetSubject(targets, fromChecked)} を「{preview.Name}」（ID {itemId}）のファイルとして登録します。\n\n"
                + "同じ商品のファイルであることを確認してください。",
                "このIDで登録",
                System.Windows.MessageBoxButton.OKCancel,
                System.Windows.MessageBoxImage.Question,
                System.Windows.MessageBoxResult.Cancel);

            if (answer != System.Windows.MessageBoxResult.OK)
            {
                return;
            }
        }

        // 手元に無い商品は BOOTH から取るので、列に積んで1件ずつ流す（メモ60）。画面は止めず、ほかの行はそのまま扱える。
        // 持っている商品へ足すだけなら問い合わせが無く数十msで終わるので、今までどおりその場で済ませる
        if (!preview.IsAlreadyOwned)
        {
            // 非公開と思って添えた画像は、聞き直して公開されていたIDの登録にだけ持っていく（ほかのIDの登録には「BOOTHに無い商品」の欄の画像を混ぜない）
            var images = itemId == _overturnedItemId ? LocalImages.Select(image => image.Path).ToList() : [];
            EnqueueRegistration(targets, preview, fromChecked, images);
            return;
        }

        IsBusy = true;
        StartRegistering(RegisteringArea.Decision, targets.Count);
        try
        {
            var settled = new List<UnresolvedRow>();
            string? failure = null;
            var done = 0;
            foreach (var row in targets)
            {
                var result = await _services.Commands.ExecuteAsync(new UiCommand.AssignItemId(row.File.Hash, itemId, RequestsLeftProgress));
                StepRegistering(++done);
                if (result is CommandResult.Failed failed)
                {
                    failure ??= failed.Message;
                    continue;
                }

                settled.Add(row);
            }

            if (settled.Count == 0)
            {
                StatusText = failure ?? string.Empty;
                OnPropertyChanged(nameof(HasStatus));
                return;
            }

            // 確定したものはここで溜めて、最後にまとめて編集へ送る
            await NoteSettledAsync(itemId);

            // 次の行へ送るのは、終わったときにまだその行を見ていたときだけ。登録は数分かかり、
            // その間に別の行を選んでいると、AfterSettled は選んでいる（登録していない）行を外してしまう
            if (!fromChecked && targets.Count == 1 && ReferenceEquals(Selected, targets[0]))
            {
                AfterSettled();
            }
            else
            {
                // 行ごと消えるので、結果は一覧の見出しの近くに出す（押した欄は次の行の物に変わる）
                RemoveRows(settled);
                ListNoticeText = settled.Count == targets.Count
                    ? $"{settled.Count} 件を登録しました。"
                    : $"{settled.Count} / {targets.Count} 件を登録しました。残りは失敗しました。{failure}";
                HideCoveredContents(settled);
            }
        }
        finally
        {
            EndRegistering();
            IsBusy = false;
        }
    }

    /// <summary>
    /// 未確定の第三の出口。**BOOTHに無い商品として登録する。**
    ///
    /// 確定（BOOTHから取れる）でも除外（BOOTH商品ではない）でもないものが実在する——
    /// 非公開・削除済みになった商品を買っていた場合。
    /// 未確定に置き続けると二度と復活しないものが永久に溜まり、
    /// 除外に入れると統計からも検索からも消える。
    ///
    /// **更新が走らないことは、押す前に言う。**半年後に
    /// 「なぜこの商品だけ情報が増えないのか」にならないよう、商品ページにも常設で出す。
    /// </summary>
    private async Task RegisterLocalAsync()
    {
        if ((Selected is null && !HasChecked) || string.IsNullOrWhiteSpace(LocalNameInput))
        {
            return;
        }

        // 今の対象を、同じ仮の商品にする（選んだzipの中身はzipの単位まで広げる。1zip＝1商品）
        var fromChecked = HasChecked;
        var (found, blocked) = RegisterTargets();
        if (blocked is not null)
        {
            LocalStatusText = blocked;
            return;
        }

        // 仮IDは先頭のファイルから決まる。押す前に見せたID（LocalIdPreview：選んだ1件目か、今選んでいる行）と合わせる
        var lead = fromChecked ? found.FirstOrDefault() : Selected;
        var targets = lead is null ? found.ToList() : [lead, .. found.Where(row => !ReferenceEquals(row, lead))];
        if (targets.Count == 0)
        {
            return;
        }

        var name = LocalNameInput.Trim();
        var what = fromChecked
            ? $"選択した {targets.Count} 件"
            : targets.Count == 1 ? targets[0].FileName : GroupSubject;

        // 添えた画像は押した時点の分。登録の後は選び直しで消えるので、先に控える
        var images = LocalImages.ToList();
        var answer = Services.Notice.Show(
            $"{what} を「{name}」として登録します。\n\n"
            + $"仮のID（{LocalIdPreview}）を付けます。BOOTHから情報を取得しないので、名前も画像も自動では増えません。\n\n"
            + (images.Count > 0 ? $"選んだ画像 {images.Count} 枚を追加します。\n\n" : string.Empty)
            + "あとで商品IDが分かったら、編集画面の「IDを変える」で移せます。",
            "BOOTHに無い商品として登録する",
            System.Windows.MessageBoxButton.OKCancel,
            System.Windows.MessageBoxImage.Question,
            System.Windows.MessageBoxResult.Cancel);

        if (answer != System.Windows.MessageBoxResult.OK)
        {
            return;
        }

        IsBusy = true;

        // 1回の命令で全部を登録するので、進み具合の件数は出さない（途中の数が無い）
        StartRegistering(RegisteringArea.Local, 1);
        try
        {
            // 全部を1回の命令で渡す。前は1件目で商品を作り、残りを1件ずつ確定の命令で足していたので、
            // 途中で失敗すると半分だけ登録された商品が残り、件数ぶん未確定の記録を読み書きしていた
            var result = await _services.Commands.ExecuteAsync(
                new UiCommand.RegisterLocalItem([.. targets.Select(row => row.File.Hash)], name));
            StepRegistering(1);

            if (result is CommandResult.Failed failed)
            {
                LocalStatusText = failed.Message;
                return;
            }

            // 商品ができてから画像を入れる。入らなかった分があっても登録は取り消さない（商品ページの「＋」で足し直せる）
            var imagesFailed = result is CommandResult.ItemSaved withImages && images.Count > 0
                ? await AddLocalImagesToAsync(withImages.ItemId, images)
                : 0;
            var imagesNote = imagesFailed > 0
                ? $"画像 {imagesFailed} 枚を追加できませんでした。商品ページの「＋」から追加してください。"
                : string.Empty;

            // 確定と同じ扱いで溜める。まとめて編集へ送れば、支払額もそのまま入れられる。
            // 検索の写しへ足すのは画像を入れた後（カードに入れた画像を出す）
            if (result is CommandResult.ItemSaved saved)
            {
                await NoteSettledAsync(saved.ItemId);
            }

            // 選んでいる行1件だけなら、1件ずつ片付けるときと同じく次の行へ移る（AfterSettled は選んでいる行を外す）。
            // 移るのは終わったときにまだその行を見ていたときだけ。画像を入れる間に別の行を選んでいると、
            // AfterSettled はその（登録していない）行を外してしまう（外部の点検20・ユーザ判断 2026-11-20）
            if (!fromChecked && targets.Count == 1 && IsStillViewing(targets[0]))
            {
                AfterSettled();

                // 登録した行はもう無いので、一覧の見出しの近くに出す
                if (imagesNote.Length > 0)
                {
                    ListNoticeText = imagesNote;
                }

                return;
            }

            // 対象は全部一覧から外す。命令は未確定に残っている物を全部登録し、未確定に無かった物（同じ中身が先に片付いた）は
            // もう記録に無いので、行を残しても登録も除外もできない
            RemoveRows(targets, keepSelection: !fromChecked && targets.Count == 1);
            ListNoticeText = $"{targets.Count} 件を登録しました。" + imagesNote;
            HideCoveredContents(targets);
        }
        finally
        {
            EndRegistering();
            IsBusy = false;
        }
    }

    /// <summary>
    /// 今の対象を管理対象から除外する。選んだ物は、名前を並べて聞き、選んだ物だけを外す（zipの単位へ広げない。ResolveViewModel.Target.cs）。
    /// キーで除外したときは窓で聞かない（ユーザ判断 2026-12-11 案A）。続けて片付ける流れを止めず、上のバーの「外した n 件を戻す」で取り消せる。
    /// ボタンで押したときは今までどおり窓で聞く。
    /// </summary>
    private async Task ExcludeAsync(bool useChecked = true)
    {
        if (useChecked && HasChecked)
        {
            // キーは窓を出さないが、絞り込みで見えなくなったチェックの行が混ざる時は聞く。
            // フォーカスのある行ではなく見えない行が外れるので、黙って進めると何が外れたか分からない
            var checkedRows = CheckedRows;
            var hidden = checkedRows.Any(row => !MatchesFilter(row));
            await ExcludeRowsAsync(checkedRows, "管理対象から除外する", confirm: !_excludingByKey || hidden);
            return;
        }

        var targets = ActiveRows;
        if (targets.Count == 0)
        {
            return;
        }

        var what = targets.Count == 1 ? targets[0].FileName : GroupSubject;
        var askedByKey = _excludingByKey;
        var answer = askedByKey ? System.Windows.MessageBoxResult.OK : Services.Notice.Show(
            $"{what} を管理対象から除外します。\n\n"
            + "ファイル自体は消しません。この画面の「除外の解除…」からも戻せます。",
            "管理対象から除外する",
            System.Windows.MessageBoxButton.OKCancel,
            System.Windows.MessageBoxImage.Question,
            System.Windows.MessageBoxResult.Cancel);

        if (answer != System.Windows.MessageBoxResult.OK)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var reason = targets.Count == 1 ? ExcludeSources.ResolveText : ExcludeSources.ResolveArchiveText;
            var excluded = await _services.Commands.ExecuteAsync(new UiCommand.ExcludeFiles([.. targets.Select(row => row.File)], reason));

            RefreshExcludedCountAsync().Forget();
            // 1件なら次の行へ移る。ただし移るのは、終わったときにまだその行を見ていたときだけ。除外の間に別の行を選んでいると、
            // AfterSettled はその（除外していない）行を外してしまう（登録の道と同じ。外部の点検20・ユーザ指示 2026-11-20）
            if (targets.Count == 1 && IsStillViewing(targets[0]))
            {
                AfterSettled(registered: false);
            }
            else if (targets.Count == 1)
            {
                RemoveRows(targets, keepSelection: true);
                ListNoticeText = "1 件を管理対象から除外しました。";
            }
            else
            {
                RemoveRows(targets);
                ListNoticeText = $"{targets.Count} 件を管理対象から除外しました。";
            }

            // 一覧から外した後に控える（外す側の ForgetExcluded に消されないように）
            RememberExcluded(targets, excluded);
            if (askedByKey)
            {
                // 窓で聞いていないので、何を外したかをバーで言う（隣に「外した n 件を戻す」が出る）
                ListNoticeText = targets.Count == 1 ? $"「{what}」を除外しました。" : $"{targets.Count} 件を管理対象から除外しました。";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>1件片付いたら一覧から外し、次の1件へ自動で移る。</summary>
    /// <param name="registered">商品に登録したか（管理対象から除外したときは false）。登録したら、そのzipの中身も一覧から外す。</param>
    private void AfterSettled(bool registered = true)
    {
        ForgetExcluded();
        // 次に選ぶのは、検索で見えている行の中の次（隠れている行を選ぶと、左で何を選んでいるか分からない）
        var visible = FilesView.Cast<UnresolvedRow>().ToList();
        var index = Selected is null ? -1 : visible.IndexOf(Selected);
        // 外す前に控えた行を使う。選んでいる行を一覧から外すと、一覧の側が選択を空にして Selected が null になる
        // （最後の1件を登録したときに落ち、見出しの件数と0件の表示が古いまま残っていた。2026-09-29 に画面で確かめて見つけた）
        var settledRow = Selected;
        if (settledRow is not null)
        {
            Files.Remove(settledRow);
            visible.Remove(settledRow);
            ForgetSearches([settledRow.File.Hash]);
        }

        OnPropertyChanged(nameof(RemainingCount));
        OnPropertyChanged(nameof(RemainingText));
        OnPropertyChanged(nameof(RemainingToolTip));
        OnPropertyChanged(nameof(SettledCount));
        OnPropertyChanged(nameof(HasSettled));
        OnPropertyChanged(nameof(SettledText));

        _main.RefreshBadges();

        Selected = visible.Count == 0
            ? Files.FirstOrDefault()
            : visible[Math.Min(index < 0 ? 0 : index, visible.Count - 1)];

        RelayCommand.RaiseCanExecuteChanged();

        if (registered)
        {
            HideCoveredContents(settledRow is null ? [] : [settledRow]);
        }

        RequestItemIdFocus(ItemIdFocusReason.Settled);
    }

    /// <summary>確定したものを対象に編集の画面へ移る。ID確定と入力を分ける設計の受け渡し口。</summary>
    private void SendSettledToEdit()
    {
        if (_settledItemIds.Count == 0)
        {
            return;
        }

        // 編集を「終える」で抜ければ読み直されるが、ナビで別の画面へ移ると読み直されず、登録した商品が検索に出なかった
        ReflectSettledInSearch();

        var ids = _settledItemIds.ToList();
        _settledItemIds.Clear();
        _main.ShowEditAsync(ids).Forget();
    }

    private async Task OpenLastSettledAsync()
    {
        if (_settledItemIds.Count > 0 && await _services.Store.Items.LoadAsync(_settledItemIds[^1]) is { } item)
        {
            _main.ShowItem(item);
        }
    }

    /// <summary>自分で探したいときのために、ファイル名でBOOTH検索を開く。</summary>
    private void OpenBoothSearch()
    {
        if (SearchTargetPath is not { } target)
        {
            return;
        }

        // 自動検索と同じ対象で引く。片方だけファイル名、片方だけフォルダ名では読めない
        var query = FileNameQuery.ToSearchQuery(target);
        var url = Core.Booth.BoothClient.SearchUrl(query.Length > 0 ? query : Path.GetFileName(target));

        // 開けなくても作業は続けられる（失敗は Shell が握る）
        Services.Shell.OpenUrl(url);
    }

}

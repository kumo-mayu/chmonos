using Chmonos.Core.Storage;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

/// <summary>サムネイルに出す画像の役割の選択肢。</summary>
public sealed class ThumbnailRoleOption
{
    public required ThumbnailRole Value { get; init; }

    public string Label => ImageRoles.Label(Value);

    /// <summary>読み上げと自動操作から見える名前。既定だと型名になる</summary>
    public override string ToString() => Label;
}

/// <summary>1行の見出しの大きさの選択肢の1行（<see cref="SettingsViewModel.CompactHeaderOptions"/>）。</summary>
public sealed class CompactHeaderOption
{
    public required int Percent { get; init; }

    public string Label => CompactHeaderSize.Label(Percent);

    /// <summary>読み上げと自動操作から見える名前。既定だと型名になる</summary>
    public override string ToString() => Label;
}

/// <summary>「手元のファイル」の表示順の選択肢（<see cref="SettingsViewModel.FileOrders"/>）。</summary>
public sealed class FileOrderOption
{
    public required FileOrder Value { get; init; }

    public required string Label { get; init; }

    /// <summary>読み上げと自動操作から見える名前。既定だと型名になる</summary>
    public override string ToString() => Label;
}

/// <summary>改変の画面から開くアプリの選択肢。見つからない方は選べない。</summary>
public sealed class ProjectManagerOption : ViewModelBase
{
    private bool _isAvailable;

    public required ProjectManagerChoice Value { get; init; }

    public required string Label { get; init; }

    public bool IsAvailable
    {
        get => _isAvailable;
        set => SetField(ref _isAvailable, value);
    }

    /// <summary>読み上げと自動操作から見える名前。既定だと型名になる</summary>
    public override string ToString() => Label;
}

/// <summary>
/// 欄ごとの知らせ。欄の数だけプロパティを並べずに済むよう、欄の名前で引く（XAML は <c>Notes[欄の名前]</c> で束ねる）。
/// 空は「知らせなし」（欄の下の1行は前もって場所を取ってあるので、出入りで下の物は動かない）。
/// </summary>
public sealed class FieldNotes : INotifyPropertyChanged
{
    private readonly Dictionary<string, string> _texts = [];

    /// <summary>今、知らせを持っている欄の名前（まとめて消すとき）。</summary>
    public IReadOnlyList<string> Fields => [.. _texts.Keys];

    public event PropertyChangedEventHandler? PropertyChanged;

    public string this[string field]
    {
        get => _texts.TryGetValue(field, out var text) ? text : string.Empty;
        set
        {
            if (this[field] == value)
            {
                return;
            }

            _texts[field] = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        }
    }
}

/// <summary>取り込み元フォルダの1行。</summary>
/// <summary>ショートカット1件の割り当て（#43）。</summary>
public sealed class ShortcutRow : ViewModelBase
{
    public required Chmonos.App.Services.ShortcutAction Action { get; init; }

    public required string Label { get; init; }

    /// <summary>設定に書く形（"Ctrl+Enter"）。空は割り当てなし。</summary>
    public string Gesture { get; private set; } = string.Empty;

    /// <summary>欄に見せる形（"Ctrl + →"）。</summary>
    public string DisplayText => Chmonos.App.Services.Shortcuts.Display(Gesture);

    public RelayCommand? ResetCommand { get; set; }

    /// <summary>同じキーの別の行から割り当てを外したことを、この行の横に出す。</summary>
    public string Note
    {
        get => _note;
        set => SetField(ref _note, value);
    }

    private string _note = string.Empty;

    public void SetGesture(string gesture)
    {
        Gesture = gesture;
        OnPropertyChanged(nameof(Gesture));
        OnPropertyChanged(nameof(DisplayText));
    }
}

public sealed class ImportFolderRow
{
    public required string Path { get; init; }

    public required bool Exists { get; init; }

    /// <summary>ドライブ（パスの根）がつながっているか。つながっていてフォルダが無いなら、名前を変えたか移した。</summary>
    public bool DriveConnected { get; init; }

    /// <summary>
    /// 取り込み元として登録したフォルダが、今その場所に無い。
    /// 外付けを外している場合もあるので、消せとは言わない。
    /// ドライブは在ってフォルダだけが無いなら、つないでも戻らないので「見つかりません」と分けて言う
    /// （見つからない・移動の点検 9・2026-10-05。前はどちらも「今つながっていません」だった）。
    /// </summary>
    public string StatusText => Exists ? string.Empty : DriveConnected ? "見つかりません" : "今つながっていません";

    public RelayCommand? RemoveCommand { get; set; }
}

/// <summary>非表示にした商品／管理対象から除外したファイルの1行。</summary>
public sealed class RestorableRow
{
    public required string Key { get; init; }

    public required string Label { get; init; }

    public string SubText { get; init; } = string.Empty;

    public RelayCommand? RestoreCommand { get; set; }

    /// <summary>その商品のページを開く（非表示にした商品だけ。動線の点検 D9：戻す前に中身を確かめられるように）。</summary>
    public RelayCommand? OpenCommand { get; set; }

    public bool CanOpen => OpenCommand is not null;
}

/// <summary>
/// 設定。
///
/// 変更は settings.json に即保存する。ただし通信間隔や画像の解像度のように
/// 起動時にサービスへ渡している値は、次の起動から効く。どれがそうなのかは
/// 画面に書いておく（黙って効かないのがいちばん困る）。
/// </summary>
public sealed partial class SettingsViewModel : ViewModelBase, ILeavingScreen
{
    private readonly AppServiceContainer _services;
    private readonly MainViewModel _main;
    private bool _isLoading = true;
    private bool _suppressSave;
    private string _status = string.Empty;
    private string _dataStatus = string.Empty;
    private StorageUsage? _usage;

    /// <summary>離れたら保存容量の計測をやめる（大きな保存先では数十秒かかり、離れた後の値は誰も見ない）。</summary>
    private readonly CancellationTokenSource _leaving = new();

    public SettingsViewModel(AppServiceContainer services, MainViewModel main)
    {
        _services = services;
        _main = main;

        // 取り込みが始まる／終わると「場所を変える」の可否と理由が変わる。
        // ボタンの enabled は RelayCommand の一括通知で戻るが、理由の文は自分で書き換える。
        //
        // **離れるときに外す**（`OnLeaving`）。主画面はアプリと同じ寿命、この画面は開くたびに作り直しなので、
        // 外さないと捨てたはずの設定画面が生き残り、取り込みのたびに開いた回数ぶん同じ知らせが走る
        _main.PropertyChanged += OnMainChanged;

        // 書き出し・戻す・移動は主画面が持つ（画面を移って戻っても、進み具合と押せない状態を失わない。公開前の点検 2026-10-01）。
        // 走っていればその1行を、離れている間に終わっていればその知らせを、この画面の1行に出す
        _main.StoreJobEnded += OnStoreJobEnded;
        if (_main.StoreJob != StoreJobKind.None)
        {
            _dataStatus = _main.StoreJobText;
        }
        else
        {
            var notice = _main.TakeStoreJobNotice();
            _dataStatus = notice.Text;
            _exportedZip = notice.ExportedZip;
        }

        // 取り込み元の数は、読み込み・追加・外す・外したのを戻すのどれでも変わる。1か所で見出しの数を合わせる
        Folders.CollectionChanged += (_, _) => OnPropertyChanged(nameof(FoldersCountText));

        AddFolderCommand = new RelayCommand(AddFolder);
        OpenRootCommand = new RelayCommand(() => OpenRootAsync().Forget());
        ChangeRootCommand = new RelayCommand(() => ChangeRootAsync().Forget(), () => CanChangeRoot);
        RestartCommand = new RelayCommand(Restart);
        // 門は1つなので、移動とも重ねない（重ねた方は門の前で待つだけで、押した顔をして進まない）。
        // ほかの長い作業（対応アバターの検出・候補の検索）とも重ねない。帯は1本しか持てない（ユーザ判断 2026-10-01）
        ExportBackupCommand = new RelayCommand(
            () => ExportBackupAsync().Forget(),
            () => _main.StoreJob == StoreJobKind.None && !_main.IsLongJobRunning);
        RevealExportedZipCommand = new RelayCommand(() => _main.RevealExportedZip(_exportedZip), () => HasExportedZip);
        RestoreBackupCommand = new RelayCommand(() => RestoreBackupAsync().Forget(), () => _main.StoreJob == StoreJobKind.None && CanChangeRoot);
        ClearSearchHistoryCommand = new RelayCommand(ClearSearchHistory);

        var settings = services.Settings;
        _suppressSave = true;
        ApplyFields(settings);

        foreach (var action in Enum.GetValues<Services.ShortcutAction>())
        {
            ShortcutRows.Add(CreateShortcutRow(
                action, Services.Shortcuts.GestureOf(settings.Shortcuts ?? new ShortcutSettings(), action)));
        }

        _suppressSave = false;

        LoadCardAttributes(settings);
        LoadApiSettings();
        LoadFolderLayouts(settings);
        LoadAsync().Forget();
        DetectProjectManagersAsync().Forget();
    }

    private void OnMainChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainViewModel.IsImporting))
        {
            OnPropertyChanged(nameof(CanChangeRoot));
            OnPropertyChanged(nameof(RootLockedNote));
        }
        else if (args.PropertyName == nameof(MainViewModel.StoreJob))
        {
            OnPropertyChanged(nameof(IsBackingUp));
            OnPropertyChanged(nameof(IsMovingStore));
            OnPropertyChanged(nameof(CanChangeRoot));
            OnPropertyChanged(nameof(RootLockedNote));
        }
        else if (args.PropertyName == nameof(MainViewModel.StoreJobText) && _main.StoreJob != StoreJobKind.None)
        {
            DataStatus = _main.StoreJobText;
        }
        else if (args.PropertyName == nameof(MainViewModel.LongJobBlockedNote))
        {
            OnPropertyChanged(nameof(CanChangeRoot));
            OnPropertyChanged(nameof(RootLockedNote));
        }
    }

    private void OnStoreJobEnded(StoreJobOutcome result)
    {
        DataStatus = result.Text;
        SetExportedZip(result.ExportedZip);
    }

    /// <summary>離れたら主画面の知らせを外す（外さないと、開いた回数ぶん生き残って同じ知らせが走る）。</summary>
    public void OnLeaving()
    {
        _leaving.Cancel();
        _main.PropertyChanged -= OnMainChanged;
        _main.StoreJobEnded -= OnStoreJobEnded;
        _services.Api.StateChanged -= OnApiStateChanged;
        _services.Api.ClientsChanged -= OnApiClientsChanged;
    }

    public RelayCommand AddFolderCommand { get; }

    public RelayCommand OpenRootCommand { get; }

    /// <summary>保存先を選び直す。Cドライブ以外に置きたいときの入口。</summary>
    public RelayCommand ChangeRootCommand { get; }

    public RelayCommand RestartCommand { get; }

    public ObservableCollection<ImportFolderRow> Folders { get; } = [];

    /// <summary>
    /// 取り込み元の履歴を開いているか（ユーザ判断 2026-09-28：取り込むたびに増えて膨大になるので畳めるようにする）。
    /// 設定画面は開くたびに作り直されるので、アプリを閉じるまでここに持つ（商品ページのバリエーションの欄と同じ）
    /// </summary>
    public bool IsFoldersExpanded
    {
        // 取り込み画面の同じ一覧と1つの値を使う（ユーザ判断 2026-11-18：開閉を共有し、既定は閉じる。
        // 2026-09-28 の「既定は開いた形」を改めた）
        get => ImportFolderHistoryFold.IsExpanded;
        set
        {
            if (ImportFolderHistoryFold.IsExpanded != value)
            {
                ImportFolderHistoryFold.IsExpanded = value;
                OnPropertyChanged(nameof(IsFoldersExpanded));
            }
        }
    }

    // 節の開け閉め（ユーザ判断 2026-10-02：案A）。既定は全部開き、設定の画面は開くたびに作り直されるので、
    // アプリを閉じるまでここに持つ（ファイルには書かない。取り込み元の履歴と同じ）。
    // 節ごとに名前を付けて持つ（節は画面の側で独立に畳むため）
    private static readonly Dictionary<string, bool> s_sectionOpen = [];

    private static bool SectionOpen(string key) => !s_sectionOpen.TryGetValue(key, out var open) || open;

    private void SetSectionOpen(string key, bool value, string property)
    {
        if (KeepsSectionState && SectionOpen(key) != value)
        {
            s_sectionOpen[key] = value;
            OnPropertyChanged(property);
        }
    }

    /// <summary>試験用。アプリを閉じて開き直した状態（全部開く）に戻す。</summary>
    internal static void ResetSectionsForTest() => s_sectionOpen.Clear();

    public bool SectionDisplayOpen
    {
        get => SectionOpen(nameof(SectionDisplayOpen));
        set => SetSectionOpen(nameof(SectionDisplayOpen), value, nameof(SectionDisplayOpen));
    }

    public bool SectionOperationOpen
    {
        get => SectionOpen(nameof(SectionOperationOpen));
        set => SetSectionOpen(nameof(SectionOperationOpen), value, nameof(SectionOperationOpen));
    }

    public bool SectionImportFetchOpen
    {
        get => SectionOpen(nameof(SectionImportFetchOpen));
        set => SetSectionOpen(nameof(SectionImportFetchOpen), value, nameof(SectionImportFetchOpen));
    }

    public bool SectionHiddenOpen
    {
        get => SectionOpen(nameof(SectionHiddenOpen));
        set => SetSectionOpen(nameof(SectionHiddenOpen), value, nameof(SectionHiddenOpen));
    }

    public bool SectionDataOpen
    {
        get => SectionOpen(nameof(SectionDataOpen));
        set => SetSectionOpen(nameof(SectionDataOpen), value, nameof(SectionDataOpen));
    }

    public bool SectionAboutOpen
    {
        get => SectionOpen(nameof(SectionAboutOpen));
        set => SetSectionOpen(nameof(SectionAboutOpen), value, nameof(SectionAboutOpen));
    }

    /// <summary>「このアプリについて」の版。不具合を知らせてもらうときに、どの版かを読んでもらう</summary>
    public string VersionText => VersionTextFor(Chmonos.App.Services.AppVersion.Text);

    internal static string VersionTextFor(string version) => $"バージョン {version}";

    /// <summary>見出しの右に出す数。畳んでいても何件あるかは分かるように。</summary>
    public string FoldersCountText => $"{Folders.Count} 件";

    private bool _startImportOnDrop;

    /// <summary>落としたらそのまま取り込みを始める（#38）。</summary>
    public bool StartImportOnDrop
    {
        get => _startImportOnDrop;
        set { if (SetField(ref _startImportOnDrop, value)) { Save(); } }
    }

    private bool _startImportOnLaunch;

    /// <summary>起動時に監視フォルダの新着と前回の取り込みの続きを取り込む（#38・続きはユーザ判断 2026-09-29）。次に起動したときから効く。</summary>
    public bool StartImportOnLaunch
    {
        get => _startImportOnLaunch;
        set { if (SetField(ref _startImportOnLaunch, value)) { Save(); } }
    }

    private bool _watchFoldersWhileOpen;

    /// <summary>
    /// 開いている間も監視フォルダを見張る（plan 49・ユーザ判断 2026-11-13）。保存したらその場で効く（主画面が設定の変化を聞いて張る・止める）。
    /// 子の「そのまま取り込む」は親が入のときだけ押せる（値は残す）
    /// </summary>
    public bool WatchFoldersWhileOpen
    {
        get => _watchFoldersWhileOpen;
        set { if (SetField(ref _watchFoldersWhileOpen, value)) { Save(); } }
    }

    private bool _autoImportWatchedFiles;

    /// <summary>開いている間に見つけた新しいファイルを、帯で知らせずにそのまま取り込む（同じユーザ判断。既定は切）。</summary>
    public bool AutoImportWatchedFiles
    {
        get => _autoImportWatchedFiles;
        set { if (SetField(ref _autoImportWatchedFiles, value)) { Save(); } }
    }

    /// <summary>ショートカットの割り当て（#43）。1操作1行。</summary>
    public ObservableCollection<ShortcutRow> ShortcutRows { get; } = [];

    private ShortcutRow CreateShortcutRow(Services.ShortcutAction action, string gesture)
    {
        var row = new ShortcutRow { Action = action, Label = Services.Shortcuts.ActionLabel(action) };
        row.SetGesture(gesture);
        row.ResetCommand = new RelayCommand(() =>
            AssignShortcut(row, Services.Shortcuts.GestureOf(new ShortcutSettings(), action)));
        return row;
    }

    /// <summary>
    /// 割り当てる。**同じキーが別の操作に付いていたら、そちらを外して知らせる。**
    /// 黙って2つに同じキーを残すと、押したときにどちらが動くか分からない。
    /// </summary>
    public void AssignShortcut(ShortcutRow row, string gesture)
    {
        // 前の知らせは今の操作と関係が無いので、どの行のも消す
        foreach (var entry in ShortcutRows)
        {
            entry.Note = string.Empty;
        }

        if (gesture.Length > 0)
        {
            // 知らせは、いま割り当てた行の横に出す（外された行は離れた所にあり、目が向いていない）
            var removed = new List<string>();
            foreach (var other in ShortcutRows.Where(entry => !ReferenceEquals(entry, row)
                         && string.Equals(entry.Gesture, gesture, StringComparison.OrdinalIgnoreCase)))
            {
                other.SetGesture(string.Empty);
                removed.Add($"「{other.Label}」");
            }

            if (removed.Count > 0)
            {
                row.Note = $"同じキーだったので、{string.Join("", removed)}の割り当てを外しました。";
            }
        }

        row.SetGesture(gesture);
        Save();
    }

    private ShortcutSettings BuildShortcuts()
        => ShortcutRows.Aggregate(new ShortcutSettings(), (settings, row) => Services.Shortcuts.With(settings, row.Action, row.Gesture));

    /// <summary>
    /// 監視フォルダ。取り込み元（履歴）とは意味が違うので別に並べる。
    /// あちらは「ここから取り込んだことがある」、こちらは「ここを見ておいて」。
    /// </summary>
    public ObservableCollection<ImportFolderRow> Watched { get; } = [];

    public bool HasWatched => Watched.Count > 0;

    private RelayCommand? _addWatchedFolder;

    /// <summary>
    /// 監視フォルダの欄の「フォルダを追加…」（open.md・ユーザ判断 2026-11-20）。取り込み画面の同じボタンと同じ命令
    /// （<see cref="ImportViewModel.AddWatchedFoldersAsync"/>）で、取り込まずに監視フォルダへ足すだけ。
    /// </summary>
    public RelayCommand AddWatchedFolderCommand => _addWatchedFolder ??= new RelayCommand(() =>
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "監視するフォルダを選択",
            Multiselect = true,
        };

        if (dialog.ShowDialog() == true)
        {
            AddWatchedFoldersAsync(dialog.FolderNames).Forget();
        }
    });

    private string _watchAddText = string.Empty;

    /// <summary>足した結果（取り込み画面の監視の欄と同じ文）。何も足していなければ空。</summary>
    public string WatchAddText
    {
        get => _watchAddText;
        private set
        {
            if (SetField(ref _watchAddText, value))
            {
                OnPropertyChanged(nameof(HasWatchAddText));
            }
        }
    }

    public bool HasWatchAddText => _watchAddText.Length > 0;

    internal async Task AddWatchedFoldersAsync(IReadOnlyList<string> folders)
    {
        await _main.Import.AddWatchedFoldersAsync(folders);

        // 足したのは取り込み画面の側の一覧と設定。こちらの行は保存してある設定に合わせ直す（行は使い回し、新しい行だけ作る）
        SyncFolderRows(_services.Settings);
        WatchAddText = _main.Import.WatchImportText;
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetField(ref _isLoading, value);
    }

    /// <summary>
    /// 保存できなかったことだけを出す上の段の知らせ（どの欄の保存かは決まらないので、ここに残す。
    /// notice-placement-2026-10-03.md）。ほかの操作の結果は、押した欄・ボタンの下に出す。
    /// </summary>
    public string Status
    {
        get => _status;
        private set
        {
            if (SetField(ref _status, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    public bool HasStatus => Status.Length > 0;

    /// <summary>
    /// データの欄のボタン（書き出す・戻す・場所を変える・エクスプローラで開く）の下の1行。
    /// 途中経過と結果、別の作業中で押せなかったこと、フォルダを開けなかったことをここへ出す。
    /// </summary>
    public string DataStatus
    {
        get => _dataStatus;
        private set
        {
            if (SetField(ref _dataStatus, value))
            {
                // 1行が別の知らせに替わったら「エクスプローラで開く」も引っ込める（今の文と関係の無い口を残さない）
                SetExportedZip(null);
            }
        }
    }

    /// <summary>「すべて元の幅に戻す」の下の知らせ。</summary>
    public string PaneWidthNote
    {
        get => _paneWidthNote;
        private set => SetField(ref _paneWidthNote, value);
    }

    private string _paneWidthNote = string.Empty;

    /// <summary>数の欄の範囲を丸めた知らせ（欄の名前で引く。欄のすぐ下に出す）。</summary>
    public FieldNotes Notes { get; } = new();

    // 押した所ごと消える操作の結果は、その一覧の見出しの近くに出す（決まった事2）
    public string HiddenNote
    {
        get => _hiddenNote;
        private set => SetField(ref _hiddenNote, value);
    }

    private string _hiddenNote = string.Empty;

    private string? _exportedZip;

    /// <summary>
    /// 1行の知らせの横に「エクスプローラで開く」を出すか（書き出しに成功した知らせを出している間だけ）。
    /// 設定の画面にいない間に終わったときの帯と同じ口を持たせる：どこで知らせを見ても、次にすることへ同じ1押しで行ける
    /// </summary>
    public bool HasExportedZip => _exportedZip is not null;

    /// <summary>書き出した zip を選んだ状態でエクスプローラを開く（帯の「エクスプローラで開く」と同じ）。</summary>
    public RelayCommand RevealExportedZipCommand { get; }

    private void SetExportedZip(string? zip)
    {
        if (_exportedZip == zip)
        {
            return;
        }

        _exportedZip = zip;
        OnPropertyChanged(nameof(HasExportedZip));
        RelayCommand.RaiseCanExecuteChanged();
    }

    // ---- 表示 ----

    private bool _showSubTagsInList;
    public bool ShowSubTagsInList
    {
        get => _showSubTagsInList;
        set { if (SetField(ref _showSubTagsInList, value)) { Save(_main.ReloadLibraryAsync); } }
    }

    private bool _showCardAttributes;

    /// <summary>
    /// カードに属性の札の段を出すか。切るとカードの縦幅も縮む。保存の後に一覧を組み直す（組み直しがカードの高さと札を一緒に替える）
    /// </summary>
    public bool ShowCardAttributes
    {
        get => _showCardAttributes;
        set
        {
            if (SetField(ref _showCardAttributes, value))
            {
                OnPropertyChanged(nameof(CardAttributesEnabled));
                Save(_main.ReloadLibraryAsync);
            }
        }
    }

    /// <summary>「カードに表示する属性」の欄を押せるか。出さないときは選んでも見えないので押せなくする（選んだ属性は残る）。</summary>
    public bool CardAttributesEnabled => _showCardAttributes;

    // どちらも今出ている一覧と件数を変えるので、保存したら組み直す（小分類タグ・サムネイルの役割と同じ）。
    // 組み直していなかったので、次に別の条件で検索し直すまで変わらず、
    // 「効くときと効かないときがある」ように見えていた
    private bool _showAdult;
    public bool ShowAdult
    {
        get => _showAdult;
        set { if (SetField(ref _showAdult, value)) { Save(_main.ReloadLibraryAsync); } }
    }

    private bool _showRemovedBoothImages;

    /// <summary>BOOTH から消えた画像も見せるか（既定は見せない・ユーザ判断 2026-10-07）。カードの絵も変わり得るので一覧を読み直す</summary>
    public bool ShowRemovedBoothImages
    {
        get => _showRemovedBoothImages;
        set { if (SetField(ref _showRemovedBoothImages, value)) { Save(_main.ReloadLibraryAsync); } }
    }

    private bool _showAvatarsViaBase;

    /// <summary>対応アバターに共通素体経由の札も並べるか（既定はオン）。商品ページは開き直したときに読むので、知らせは要らない</summary>
    public bool ShowAvatarsViaBase
    {
        get => _showAvatarsViaBase;
        set { if (SetField(ref _showAvatarsViaBase, value)) { Save(); } }
    }

    private bool _showAvatarsViaConversion;

    /// <summary>対応アバターに変換経由の札も並べるか（既定はオン・docs/spec/conversion.md）。商品ページは開き直したときに読むので、知らせは要らない</summary>
    public bool ShowAvatarsViaConversion
    {
        get => _showAvatarsViaConversion;
        set { if (SetField(ref _showAvatarsViaConversion, value)) { Save(); } }
    }

    private bool _includeUnconfirmedConversion;

    /// <summary>変換経由の計算に、確認していないプロファイルのつなぎ先も使うか（既定はオフ）。検索の「変換経由を含める」にも効くので、一覧を読み直す</summary>
    public bool IncludeUnconfirmedConversion
    {
        get => _includeUnconfirmedConversion;
        set { if (SetField(ref _includeUnconfirmedConversion, value)) { Save(_main.ReloadLibraryAsync); } }
    }

    private bool _useDetectedVariationTargets;

    /// <summary>持っていないバリエーションの分を、バリエーションの名前からも見分けるか（既定はオン・ユーザ判断 2026-11-07）。検索の絞り込みにも効くので、一覧を読み直す</summary>
    public bool UseDetectedVariationTargets
    {
        get => _useDetectedVariationTargets;
        set { if (SetField(ref _useDetectedVariationTargets, value)) { Save(_main.ReloadLibraryAsync); } }
    }

    private bool _showVariationTargetsForUnpurchased;

    /// <summary>編集の画面で、買っていないバリエーションにも対応の欄を見せるか（既定はオフ）。編集の画面は開くたびに読むので、知らせは要らない</summary>
    public bool ShowVariationTargetsForUnpurchased
    {
        get => _showVariationTargetsForUnpurchased;
        set { if (SetField(ref _showVariationTargetsForUnpurchased, value)) { Save(); } }
    }

    private bool _exposeScreenToAutomation;

    /// <summary>読み上げソフト・自動操作に画面の中身を伝えるか（既定はオン・ユーザ判断 2026-11-08）。効くのはアプリを開き直してから（MainWindow.ExposesContent）</summary>
    public bool ExposeScreenToAutomation
    {
        get => _exposeScreenToAutomation;
        set
        {
            if (SetField(ref _exposeScreenToAutomation, value))
            {
                OnPropertyChanged(nameof(AutomationNeedsRestart));
                OnPropertyChanged(nameof(AutomationRestartNote));
                Save();
            }
        }
    }

    /// <summary>切り替えた値が、今動いている窓の値と違う（再起動するまで効かない）。押した後に何も変わらないように見えないよう、再起動の案内を出す</summary>
    public bool AutomationNeedsRestart => _exposeScreenToAutomation != MainWindow.ExposesContent;

    /// <summary>再起動の案内。切るときは、切った後に起きること（読み上げソフトで読めない）も言う。空なら出さない</summary>
    public string AutomationRestartNote => !AutomationNeedsRestart ? string.Empty
        : _exposeScreenToAutomation ? "アプリを再起動すると反映されます。"
        : "アプリを再起動すると反映されます。オフの間は、読み上げソフトで画面を読めません。";

    private bool _groupAvatarsByBase;

    /// <summary>対応アバターを共通素体ごとにまとめるか（既定はオン）。検索の候補にも効くので、候補を作り直す</summary>
    public bool GroupAvatarsByBase
    {
        get => _groupAvatarsByBase;
        set { if (SetField(ref _groupAvatarsByBase, value)) { Save(_main.ReloadLibraryAsync); } }
    }

    private bool _showAvatarItemIds;

    /// <summary>アバターの候補と札に商品IDを添えるか（既定はオフ・ユーザ判断 2026-11-27）。検索の候補と札の字が変わるので、候補を作り直す</summary>
    public bool ShowAvatarItemIds
    {
        get => _showAvatarItemIds;
        set { if (SetField(ref _showAvatarItemIds, value)) { Save(_main.ReloadLibraryAsync); } }
    }

    private bool _showHiddenCountInSearch;
    public bool ShowHiddenCountInSearch
    {
        get => _showHiddenCountInSearch;
        set { if (SetField(ref _showHiddenCountInSearch, value)) { Save(_main.ReloadLibraryAsync); } }
    }

    private bool _smoothScrolling;

    /// <summary>検索の一覧のホイールの滑らかな流れ。回すたびに今の値を読むので、知らせは要らない。</summary>
    public bool SmoothScrolling
    {
        get => _smoothScrolling;
        set { if (SetField(ref _smoothScrolling, value)) { Save(); } }
    }

    private bool _flatPluginConditionMenu;

    /// <summary>
    /// 条件を追加のプラグインの欄を、ソフトごとの段に分けず1段に並べるか。検索はメニューを先に作って持つので、保存した後に作り直させる
    /// （画面は1つずつなので、検索へ戻った時には新しい形になっている）
    /// </summary>
    public bool FlatPluginConditionMenu
    {
        get => _flatPluginConditionMenu;
        set
        {
            if (SetField(ref _flatPluginConditionMenu, value))
            {
                Save(() =>
                {
                    _main.Search.RebuildModuleMenu();
                    return Task.CompletedTask;
                });
            }
        }
    }

    private bool _placeNewConditionNearSameKind;

    /// <summary>検索で追加する条件を、同じ種類の条件のすぐ下に置くか。検索は足すたびに今の値を読むので、知らせは要らない。</summary>
    public bool PlaceNewConditionNearSameKind
    {
        get => _placeNewConditionNearSameKind;
        set { if (SetField(ref _placeNewConditionNearSameKind, value)) { Save(); } }
    }

    private bool _showSortDividers;

    /// <summary>検索の並べ替えの区切りの札。今出ている一覧が変わるので、保存したら組み直す（R-18 の表示と同じ）。</summary>
    public bool ShowSortDividers
    {
        get => _showSortDividers;
        set { if (SetField(ref _showSortDividers, value)) { Save(_main.ReloadLibraryAsync); } }
    }

    private bool _shortYenInKanji;
    private int _compactHeaderPercent;

    public static IReadOnlyList<CompactHeaderOption> CompactHeaderOptions { get; } =
        CompactHeaderSize.Steps.Select(step => new CompactHeaderOption { Percent = step }).ToList();

    /// <summary>
    /// 流した時に上へ重ねる1行の見出しの大きさ（ユーザ判断 2026-11-20）。変えるとすぐ当てる
    /// （ショップ・商品ページ・編集の画面は設定の画面を開いている間は裏に無く、開き直すときに新しい大きさで出る）
    /// </summary>
    public int CompactHeaderPercent
    {
        get => _compactHeaderPercent;
        set
        {
            var normalized = CompactHeaderSize.Normalize(value);
            if (SetField(ref _compactHeaderPercent, normalized))
            {
                Controls.CompactHeader.Apply(normalized);
                Save();
            }
        }
    }

    /// <summary>統計の金額の短い表記（千・万・億／k・M・B）。統計の画面は開くたびに設定を読むので、読み直しは要らない。</summary>
    public bool ShortYenInKanji
    {
        get => _shortYenInKanji;
        set { if (SetField(ref _shortYenInKanji, value)) { Save(); } }
    }

    private ThumbnailRole _thumbnailRole;

    /// <summary>
    /// サムネイルに出す画像の役割。
    ///
    /// 変えたら一覧を組み直す。カードは組むときに役割を受け取るので、
    /// 組み直さないと前の絵が残る。
    /// </summary>
    public ThumbnailRole ThumbnailRole
    {
        get => _thumbnailRole;
        set
        {
            if (SetField(ref _thumbnailRole, value))
            {
                OnPropertyChanged(nameof(SelectedThumbnailRole));
                Save(_main.ReloadLibraryAsync);
            }
        }
    }

    public static IReadOnlyList<ThumbnailRoleOption> ThumbnailRoles { get; } =
    [
        new ThumbnailRoleOption { Value = Core.Models.ThumbnailRole.Default },
        new ThumbnailRoleOption { Value = Core.Models.ThumbnailRole.Booth },
        new ThumbnailRoleOption { Value = Core.Models.ThumbnailRole.Modified },
        new ThumbnailRoleOption { Value = Core.Models.ThumbnailRole.Other },
    ];

    public ThumbnailRoleOption SelectedThumbnailRole
    {
        get => ThumbnailRoles.First(option => option.Value == ThumbnailRole);
        set { if (value is not null) { ThumbnailRole = value.Value; } }
    }

    private ProjectManagerChoice _projectManager;
    private Services.UnityTools? _projectManagerTools;

    /// <summary>
    /// VCC と ALCOM の両方があるとき、改変の画面から開く方（ユーザ指示 2026-09-29）。
    /// 選べるのは見つかった方だけ。見つからない方を選んでいても（後で消した）、改変の画面は見つかった方を開く
    /// </summary>
    public ProjectManagerChoice ProjectManager
    {
        get => _projectManager;
        set
        {
            if (SetField(ref _projectManager, value))
            {
                OnPropertyChanged(nameof(ProjectManagerNote));
                OnPropertyChanged(nameof(ProjectManagerShown));
                Save();
            }
        }
    }

    /// <summary>
    /// 欄に出す選択肢。**選んでいた方が見つからないときは「vcc:// に合わせる」を出す**（公開前の点検 2026-10-01・ユーザ判断）。
    /// </summary>
    /// <remarks>
    /// VCC を選んだまま VCC を消すと、欄は押せない「VCC」を選んだ形のまま、下の説明は「ALCOMを開きます」と食い違っていた。
    /// 改変の画面は見つかった方に倒す（<see cref="Chmonos.Core.Services.ProjectManagerApps.Buttons"/>）ので、欄もその形で見せる。
    /// **保存した設定は書き換えない**——入れ直して戻ってきたら、選んでいた方に戻る。
    /// 見せている値と同じ値が欄から返ってきたとき（見せ方を変えたことへの欄の応え）は、選び直しではないので保存しない
    /// </remarks>
    public ProjectManagerChoice ProjectManagerShown
    {
        get => ProjectManagers.FirstOrDefault(option => option.Value == _projectManager) is { IsAvailable: false }
            && _projectManagerTools is not null
                ? ProjectManagerChoice.VccLink
                : _projectManager;
        set
        {
            if (value != ProjectManagerShown)
            {
                ProjectManager = value;
            }
        }
    }

    /// <summary>選択肢。VCC・ALCOM は見つかるまで選べない（調べ終わるのは画面を開いた直後）。</summary>
    public IReadOnlyList<ProjectManagerOption> ProjectManagers { get; } =
    [
        new ProjectManagerOption { Value = ProjectManagerChoice.VccLink, Label = "vcc:// に合わせる", IsAvailable = true },
        new ProjectManagerOption { Value = ProjectManagerChoice.Vcc, Label = "VCC" },
        new ProjectManagerOption { Value = ProjectManagerChoice.Alcom, Label = "ALCOM" },
    ];

    /// <summary>今、改変の画面でどちらを開くか。調べ終わるまでは空。</summary>
    public string ProjectManagerNote => _projectManagerTools switch
    {
        null => string.Empty,
        { HasVcc: true, HasAlcom: true } tools => ProjectManager == ProjectManagerChoice.VccLink
            ? $"改変の画面から開くアプリです。vcc:// に合わせると、今は{(tools.LinkOpensAlcom ? "ALCOM" : "VCC")}を開きます。"
            : "改変の画面から開くアプリです。",
        { HasVcc: true } => "VCCだけ見つかったので、改変の画面ではVCCを開きます。",
        { HasAlcom: true } => "ALCOMだけ見つかったので、改変の画面ではALCOMを開きます。",
        _ => "VCCかALCOMを入れると、改変の画面から開けます。",
    };

    /// <summary>レジストリとファイルを見るので裏で調べる（改変の画面と同じ <see cref="Services.UnityTools.Detect"/>）。</summary>
    private async Task DetectProjectManagersAsync()
    {
        var tools = await Task.Run(() => _services.DetectUnityTools());
        _projectManagerTools = tools;
        ProjectManagers[1].IsAvailable = tools.HasVcc;
        ProjectManagers[2].IsAvailable = tools.HasAlcom;
        OnPropertyChanged(nameof(ProjectManagerNote));
        OnPropertyChanged(nameof(ProjectManagerShown));
    }

    private FileOrder _fileOrder;

    /// <summary>
    /// 商品ページと編集画面の「手元のファイル」の表示順（ユーザ指示 2026-11-11）。
    /// 商品ページは開くたびに作り直すので、保存の後に開いた画面から効く（設定の画面を開いている間、商品ページは無い）
    /// </summary>
    public FileOrder FileOrder
    {
        get => _fileOrder;
        set
        {
            if (SetField(ref _fileOrder, value))
            {
                // 並べる物を変えたら、その物の既定の向きに戻す（ui-rules.md「並べ替えの出し方」。名前を選んだのに「大きい順」の向きのまま、にしない）
                _fileOrderDescending = FileSort.DefaultDescending(value);
                OnPropertyChanged(nameof(SelectedFileOrder));
                NoteFileOrderDirection();
                Save();
            }
        }
    }

    private bool _fileOrderDescending;

    /// <summary>並べる物の向き（ユーザ判断 2026-11-11）。繋がったボタンの左（新しい順・降順・大きい順）。</summary>
    public bool FileOrderDescending
    {
        get => _fileOrderDescending;
        set
        {
            if (SetField(ref _fileOrderDescending, value))
            {
                OnPropertyChanged(nameof(FileOrderAscending));
                Save();
            }
        }
    }

    /// <summary>繋がったボタンの右。外れる側の知らせ（false）では何もしない（左の側が書く）。</summary>
    public bool FileOrderAscending
    {
        get => !_fileOrderDescending;
        set { if (value) { FileOrderDescending = false; } }
    }

    // 向きの言い方は並べる物ごとに変える（ui-rules.md「並べ替えの出し方」：日付は新しい順／古い順、容量は大きい順／小さい順、名前は昇順／降順）
    public string FileOrderDescendingLabel => FileOrder switch
    {
        Core.Models.FileOrder.Added => "新しい順",
        Core.Models.FileOrder.Size => "大きい順",
        _ => "降順",
    };

    public string FileOrderAscendingLabel => FileOrder switch
    {
        Core.Models.FileOrder.Added => "古い順",
        Core.Models.FileOrder.Size => "小さい順",
        _ => "昇順",
    };

    private void NoteFileOrderDirection()
    {
        OnPropertyChanged(nameof(FileOrderDescending));
        OnPropertyChanged(nameof(FileOrderAscending));
        OnPropertyChanged(nameof(FileOrderDescendingLabel));
        OnPropertyChanged(nameof(FileOrderAscendingLabel));
    }

    public static IReadOnlyList<FileOrderOption> FileOrders { get; } =
    [
        new FileOrderOption { Value = Core.Models.FileOrder.Added, Label = "追加した順" },
        new FileOrderOption { Value = Core.Models.FileOrder.Name, Label = "名前順" },
        new FileOrderOption { Value = Core.Models.FileOrder.NameWithVersion, Label = "バージョンを考えた名前順" },
        new FileOrderOption { Value = Core.Models.FileOrder.Size, Label = "大きさ順" },
    ];

    public FileOrderOption SelectedFileOrder
    {
        // 手で書いた知らない値は既定の行に見せる（保存は選び直したときだけ）
        get => FileOrders.FirstOrDefault(option => option.Value == FileOrder) ?? FileOrders[0];
        set { if (value is not null) { FileOrder = value.Value; } }
    }

    private bool _gallerySwitchOnHover;
    public bool GallerySwitchOnHover
    {
        get => _gallerySwitchOnHover;
        set { if (SetField(ref _gallerySwitchOnHover, value)) { Save(); } }
    }

    private bool _returnToSearchWhenEditDone;
    public bool ReturnToSearchWhenEditDone
    {
        get => _returnToSearchWhenEditDone;
        set { if (SetField(ref _returnToSearchWhenEditDone, value)) { Save(); } }
    }

    private bool _showEditQueueStrip;

    /// <summary>編集画面の上に、続く商品を小さな絵で並べるか（ユーザ指示）。</summary>
    public bool ShowEditQueueStrip
    {
        get => _showEditQueueStrip;
        set { if (SetField(ref _showEditQueueStrip, value)) { Save(); } }
    }

    // ---- 更新 ----

    private bool _resumeFetchInBackground;

    /// <summary>
    /// 使っていない間もBOOTHから取り続けるか。前の取り込みで残った画像を次の起動で取り直す。
    /// 通信の様子は常設の1行に出るので、勝手に何かしていると見えるものには止める手段が要る。
    /// </summary>
    public bool ResumeFetchInBackground
    {
        get => _resumeFetchInBackground;
        set { if (SetField(ref _resumeFetchInBackground, value)) { Save(); } }
    }

    private bool _prefetchCandidateSearch;

    /// <summary>
    /// 未確定の自動検索を、通信の門が空いているときに先回りして進めるか（既定はオフ・ユーザ判断 2026-11-10）。
    /// 入れるとその場で始め、切るとその場で止める（裏の作業の係が設定の書き込みを受ける。<see cref="Services.StartupWork"/>）。
    /// </summary>
    public bool PrefetchCandidateSearch
    {
        get => _prefetchCandidateSearch;
        set { if (SetField(ref _prefetchCandidateSearch, value)) { Save(); } }
    }

    private bool _checkForUpdates;

    /// <summary>新しい版を確かめるか（1日1回まで GitHub に問い合わせる）。</summary>
    public bool CheckForUpdates
    {
        get => _checkForUpdates;
        set { if (SetField(ref _checkForUpdates, value)) { Save(); } }
    }

    private bool _saveImages;

    /// <summary>
    /// 画像を取って置くか。切ると梯子の④⑤⑥が落ち、一覧とギャラリーが文字だけになる。
    /// 検索・絞り込み・統計は商品JSONだけで成立するので、機能は何も失われない。
    ///
    /// **取るか取らないかは、保存した直後の取得から効く**（サービスは今の設定を毎回読む。SettingsSource）。
    /// ただし今ある商品の画像を裏で少しずつ取りに行くのは起動時に始まるので、
    /// 入れた場合のその分だけは次に開いたときからになる。黙っていると「入れたのに取りに行かない」に見える。
    /// </summary>
    public bool SaveImages
    {
        get => _saveImages;
        set
        {
            if (!SetField(ref _saveImages, value))
            {
                return;
            }

            Save();

            if (_suppressSave)
            {
                return;
            }

            Services.Notice.Show(
                value
                    ? "これから取る商品から、画像も取ります。\n\n"
                        + "今ある商品の画像は、次に開いたときから、使っていない間に少しずつ取得します。"
                    : "これから取る商品は、画像を取りません。\n\n"
                        + "保存する容量が小さくなり、取り込みも速くなります。一覧とギャラリーは文字だけになります。\n"
                        + "検索・絞り込み・統計はこれまで通り使えます。\n"
                        + "既にある画像は消しません。",
                value ? "画像を取るようにしました" : "画像を取らないようにしました",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
        }
    }

    private bool _notifyOnUpdateByDefault;
    public bool NotifyOnUpdateByDefault
    {
        get => _notifyOnUpdateByDefault;
        set { if (SetField(ref _notifyOnUpdateByDefault, value)) { Save(); } }
    }

    /// <summary>
    /// 範囲の外を打たれたら、**丸めたことを言う**（ユーザ判断 2026-09-20・I11）。
    /// 前は黙って丸めていて、500 と打っても 365 で保存され、何も言われなかった。
    /// </summary>
    private int Clamped(int value, int min, int max, string what, string unit, string field)
    {
        var clamped = Math.Clamp(value, min, max);

        // 範囲の中の値を打ち直したら、前の知らせは消す（欄のすぐ下に残ったままだと、今の値のことに読める）
        Notes[field] = clamped != value
            ? $"{what}に入れられるのは {min}〜{max}{unit}です。{clamped}{unit}にしました。"
            : string.Empty;

        return clamped;
    }

    private int _refreshIntervalDays;
    public int RefreshIntervalDays
    {
        get => _refreshIntervalDays;
        set
        {
            var clamped = Clamped(value, 1, 365, "商品情報を取り直す間隔", " 日", nameof(RefreshIntervalDays));
            if (SetField(ref _refreshIntervalDays, clamped)) { Save(); }
            else if (clamped != value) { OnPropertyChanged(); }
        }
    }

    private bool _notifyUnitySendResult;

    /// <summary>
    /// Unity へ送った結果を知らせるか（親。ユーザ判断 2026-11-19・open.md 167）。切っても知らせ方の値は残す。
    /// 前は1つのチェックが「確認しない」と「Windowsの通知」を一緒に決めていた
    /// </summary>
    public bool NotifyUnitySendResult
    {
        get => _notifyUnitySendResult;
        set { if (SetField(ref _notifyUnitySendResult, value)) { Save(); } }
    }

    private bool _unitySendResultToast;

    /// <summary>知らせ方の繋がったボタンの右（Windowsの通知）。</summary>
    public bool UnitySendResultToast
    {
        get => _unitySendResultToast;
        set
        {
            if (SetField(ref _unitySendResultToast, value))
            {
                OnPropertyChanged(nameof(UnitySendResultWindow));
                Save();
            }
        }
    }

    /// <summary>繋がったボタンの左（ウィンドウ）。外れる側の知らせ（false）では何もしない（右の側が書く）。</summary>
    public bool UnitySendResultWindow
    {
        get => !_unitySendResultToast;
        set { if (value) { UnitySendResultToast = false; } }
    }

    private bool _confirmUnitySend;

    /// <summary>Unity へ送る前に「送ります」の確認を出すか（ユーザ判断 2026-11-19：結果の知らせ方と別のチェックに分ける）。</summary>
    public bool ConfirmUnitySend
    {
        get => _confirmUnitySend;
        set { if (SetField(ref _confirmUnitySend, value)) { Save(); } }
    }

    private bool _selectAfterUnitySend;

    /// <summary>1件だけ Unity へ送った時、入った物を Unity で選ぶか（ユーザ判断 2026-11-25。既定は切）。</summary>
    public bool SelectAfterUnitySend
    {
        get => _selectAfterUnitySend;
        set { if (SetField(ref _selectAfterUnitySend, value)) { Save(); } }
    }

    private bool _sendModificationInRecordOrder;

    /// <summary>
    /// 改変の使ったものを送る順の繋がったボタンの右（記録の順）。左は商品ごと（既定。ユーザ判断 2026-11-20）。
    /// 外れる側の知らせ（false）では何もしない（左の側が書く）
    /// </summary>
    public bool SendModificationInRecordOrder
    {
        get => _sendModificationInRecordOrder;
        set
        {
            if (SetField(ref _sendModificationInRecordOrder, value))
            {
                OnPropertyChanged(nameof(SendModificationByItem));
                Save();
            }
        }
    }

    /// <summary>繋がったボタンの左（商品ごと）。</summary>
    public bool SendModificationByItem
    {
        get => !_sendModificationInRecordOrder;
        set { if (value) { SendModificationInRecordOrder = false; } }
    }

    private int _oscPort;

    /// <summary>着替えで VRChat の OSC へ送るポート。ポートとして使える 1〜65535 に丸める。</summary>
    public int OscPort
    {
        get => _oscPort;
        set
        {
            var clamped = Clamped(value, 1, 65535, "OSCの送信先のポート", string.Empty, nameof(OscPort));
            if (SetField(ref _oscPort, clamped)) { Save(); }
            else if (clamped != value) { OnPropertyChanged(); }
        }
    }

    private int _notificationRetentionCount;
    public int NotificationRetentionCount
    {
        get => _notificationRetentionCount;
        set
        {
            var clamped = Clamped(value, 20, 5000, "通知に残す件数", " 件", nameof(NotificationRetentionCount));
            if (SetField(ref _notificationRetentionCount, clamped)) { Save(); }
            else if (clamped != value) { OnPropertyChanged(); }
        }
    }

    private int _notificationArchiveMegabytes;

    /// <summary>
    /// 通知の保管に使う容量（MB。ユーザ判断 2026-11-10：上限なし・0 なら保管しない）。
    /// **負の数は 0 に丸めない**：0 は「閉じるときに保管庫を全部消す」なので、打ち間違いで保管庫が消える。前の値のままにして欄の下で言う。
    /// 値を変えても、消すのは閉じるときだけ（小さくしてから戻せば何も消えない）。
    /// </summary>
    public int NotificationArchiveMegabytes
    {
        get => _notificationArchiveMegabytes;
        set
        {
            if (value < 0)
            {
                Notes[nameof(NotificationArchiveMegabytes)] = NotificationArchiveNegativeNote;
                OnPropertyChanged();
                return;
            }

            Notes[nameof(NotificationArchiveMegabytes)] = string.Empty;
            if (SetField(ref _notificationArchiveMegabytes, value)) { Save(); }
        }
    }

    internal const string NotificationArchiveNegativeNote = "通知の保管に使う容量には、0 以上の数を入れてください。";

    private (int Months, long Bytes)? _notificationArchive;
    private bool _notificationArchiveLoaded;

    /// <summary>今の保管庫の大きさ。件数は全部を解かないと数えられないので、月の数を出す。</summary>
    public string NotificationArchiveUsageText => NotificationArchiveText(_notificationArchiveLoaded, _notificationArchive);

    internal static string NotificationArchiveText(bool loaded, (int Months, long Bytes)? usage)
        => !loaded
            ? "…"
            : usage switch
            {
                null => "読めませんでした",
                { Months: 0 } => "保管している通知はありません",
                var (months, bytes) => $"保管中：{Core.Models.DisplayText.Size(bytes)} / {months:N0} か月分",
            };

    private async Task LoadNotificationArchiveAsync()
    {
        (int Months, long Bytes)? usage;
        try
        {
            usage = await Task.Run(() => _services.Store.NotificationArchive.Usage());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Core.Diagnostics.AppLog.Error("通知の保管庫の大きさを数える", exception);
            usage = null;
        }

        RunOnUiThread(() =>
        {
            _notificationArchive = usage;
            _notificationArchiveLoaded = true;
            OnPropertyChanged(nameof(NotificationArchiveUsageText));
        });
    }

    private int _searchHistoryCount;

    /// <summary>
    /// 検索の履歴を残す件数。
    ///
    /// 横に並ぶスロットなので、増やすほど端まで送る手間が増える。
    /// 上限は <see cref="Core.Services.SearchHistory.MaxLimit"/>——
    /// それ以上並べても選べない。
    /// </summary>
    public int SearchHistoryCount
    {
        get => _searchHistoryCount;
        set
        {
            var clamped = Clamped(value, 1, Core.Services.SearchHistory.MaxLimit, "検索の履歴を残す件数", " 件", nameof(SearchHistoryCount));
            if (SetField(ref _searchHistoryCount, clamped)) { Save(); }
            else if (clamped != value) { OnPropertyChanged(); }
        }
    }

    /// <summary>
    /// 履歴を全部消す。
    ///
    /// **取り返しがつかないので聞く。**条件そのものは消えないと書いておく——
    /// 「検索がリセットされる」と読まれると押せない。
    /// </summary>
    public RelayCommand ClearSearchHistoryCommand { get; }

    private void ClearSearchHistory()
    {
        var answer = Services.Notice.Show(
            "検索の履歴をすべて消します。\n\n"
            + "名前を付けたものも一緒に消えます。元には戻せません。\n"
            + "いまの検索の条件は変わりません。",
            "検索の履歴を削除",
            System.Windows.MessageBoxButton.OKCancel,
            System.Windows.MessageBoxImage.Question,
            System.Windows.MessageBoxResult.Cancel);

        if (answer != System.Windows.MessageBoxResult.OK)
        {
            return;
        }

        ClearSearchHistoryAsync().Forget();
    }

    /// <summary>
    /// 検索の履歴を全部消す。**書き終えてから検索画面の履歴を読み直す。**
    /// 前は書くのを待たずに読み直していて、消したはずの履歴が検索画面に残って見えることがあった。
    /// </summary>
    private async Task ClearSearchHistoryAsync()
    {
        // 検索画面が履歴を書く列と同じ列を通す。直に書くと、商品を開いた直後の「足す」がまだ列にいるとき、
        // 消した後にそれが書かれて、消したはずの1件が戻る
        var commands = _services.Commands;
        await _services.BackgroundWrites.RunAsync(() => commands.ExecuteAsync(
            new Core.Commands.UiCommand.ChangeSearchHistory(_ => new Core.Services.SearchHistoryList())));
        _main.Search.RestoreHistory();
    }

    private int _shopBannerRecheckDays;
    public int ShopBannerRecheckDays
    {
        get => _shopBannerRecheckDays;
        set
        {
            var clamped = Clamped(value, 1, 365, "ショップのバナーを再確認する間隔", " 日", nameof(ShopBannerRecheckDays));
            if (SetField(ref _shopBannerRecheckDays, clamped)) { Save(); }
            else if (clamped != value) { OnPropertyChanged(); }
        }
    }

    private int _avatarDetectRecheckDays;
    public int AvatarDetectRecheckDays
    {
        get => _avatarDetectRecheckDays;
        set
        {
            var clamped = Clamped(value, 1, 365, "対応アバターを検出し直す間隔", " 日", nameof(AvatarDetectRecheckDays));
            if (SetField(ref _avatarDetectRecheckDays, clamped)) { Save(); }
            else if (clamped != value) { OnPropertyChanged(); }
        }
    }

    // ---- 取得と画像（次の起動から効く） ----

    private int _fetchIntervalMs;
    public int FetchIntervalMs
    {
        get => _fetchIntervalMs;
        // 下限は約束の1.5秒（AppSettings.MinFetchIntervalMs）。短く打っても1500に戻す
        set
        {
            var clamped = Clamped(value, AppSettings.MinFetchIntervalMs, 10000, "BOOTHへ問い合わせる間隔", " ミリ秒", nameof(FetchIntervalMs));
            if (SetField(ref _fetchIntervalMs, clamped))
            {
                Save();
            }
            else if (clamped != value)
            {
                // 同じ値に戻っただけだと欄に打った数字が残るので、戻したことを欄に映す
                OnPropertyChanged();
            }
        }
    }

    private int _imageMaxEdgePixels;
    public int ImageMaxEdgePixels
    {
        get => _imageMaxEdgePixels;
        set
        {
            var clamped = Clamped(value, 128, 2048, "画像の長辺", " px", nameof(ImageMaxEdgePixels));
            if (SetField(ref _imageMaxEdgePixels, clamped)) { Save(); }
            else if (clamped != value) { OnPropertyChanged(); }
        }
    }

    private int _imageQuality;
    public int ImageQuality
    {
        get => _imageQuality;
        set
        {
            var clamped = Clamped(value, 40, 100, "画像の品質", string.Empty, nameof(ImageQuality));
            if (SetField(ref _imageQuality, clamped)) { Save(); }
            else if (clamped != value) { OnPropertyChanged(); }
        }
    }

    private int _modificationImageMaxEdgePixels;

    /// <summary>
    /// 改変に貼る写真の長辺。**商品画像より大きめが既定**（768）。
    ///
    /// 商品画像は一覧に並ぶサムネイルだが、改変の写真は見て
    /// 「何を使ったか」を思い出すもの。実測で768pxは1枚14KB。
    /// </summary>
    public int ModificationImageMaxEdgePixels
    {
        get => _modificationImageMaxEdgePixels;
        set
        {
            var clamped = Clamped(value, 128, 4096, "改変の写真の長辺", " px", nameof(ModificationImageMaxEdgePixels));
            if (SetField(ref _modificationImageMaxEdgePixels, clamped))
            {
                Save();
            }
        }
    }

    private bool _saveModificationImagesAtOriginalSize;

    /// <summary>改変の写真を原寸で保存するか。既定は切（4Kのスクショで1枚200KB前後に伸びる）。</summary>
    public bool SaveModificationImagesAtOriginalSize
    {
        get => _saveModificationImagesAtOriginalSize;
        set
        {
            if (SetField(ref _saveModificationImagesAtOriginalSize, value))
            {
                OnPropertyChanged(nameof(ModificationSizeEnabled));
                Save();
            }
        }
    }

    /// <summary>原寸で保存するときは長辺の指定が効かない。触れないようにして黙って無視しない。</summary>
    public bool ModificationSizeEnabled => !SaveModificationImagesAtOriginalSize;

    // ---- 保存先 ----

    public string RootPath => _usage?.Root ?? _services.Paths.Root;

    public string ImageUsageText => UsageText(_usage is not null, _usage?.ImageBytes, _usage?.ImageCount);

    public string ItemUsageText => UsageText(_usage is not null, _usage?.ItemBytes, _usage?.ItemCount);

    private (int Files, long Bytes)? _formatBackups;
    private bool _formatBackupsLoaded;

    /// <summary>形式を上げる前の控え（ユーザ判断 2026-10-08）。他の行と同じく、容量とファイル数を最初から出す。</summary>
    public string FormatBackupUsageText
        => _formatBackupsLoaded && _formatBackups is { Files: 0 } ? "バックアップはありません" : UsageText(_formatBackupsLoaded, _formatBackups?.Bytes, _formatBackups?.Files);

    public bool HasFormatBackups => _formatBackups is { Files: > 0 };

    private RelayCommand? _deleteFormatBackups;
    private bool _deletingFormatBackups;

    public RelayCommand DeleteFormatBackupsCommand => _deleteFormatBackups ??= new RelayCommand(
        () => DeleteFormatBackupsAsync().Forget(),
        () => HasFormatBackups && !_deletingFormatBackups);

    private async Task LoadFormatBackupsAsync()
    {
        (int Files, long Bytes)? usage;
        try
        {
            usage = await Task.Run(() => Core.Storage.StoreFormat.BackupUsage(_services.Paths.Root));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Core.Diagnostics.AppLog.Error("控えの容量を数える", exception);
            usage = null;
        }

        RunOnUiThread(() =>
        {
            _formatBackups = usage;
            _formatBackupsLoaded = true;
            OnPropertyChanged(nameof(FormatBackupUsageText));
            OnPropertyChanged(nameof(HasFormatBackups));
            RelayCommand.RaiseCanExecuteChanged();
        });
    }

    private async Task DeleteFormatBackupsAsync()
    {
        if (_formatBackups is not { Files: > 0 } usage)
        {
            return;
        }

        var answer = Services.Notice.Show(
            $"前のバージョン用のバックアップ {usage.Files:N0} ファイル（{Core.Models.DisplayText.Size(usage.Bytes)}）を削除します。\n\n"
            + "削除したバックアップは元に戻せません。前のバージョンのChmonosに戻すときに使うものです。",
            "バックアップを削除",
            System.Windows.MessageBoxButton.OKCancel,
            System.Windows.MessageBoxImage.Question,
            System.Windows.MessageBoxResult.Cancel);
        if (answer != System.Windows.MessageBoxResult.OK)
        {
            return;
        }

        _deletingFormatBackups = true;
        RelayCommand.RaiseCanExecuteChanged();
        try
        {
            if (await _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.DeleteFormatBackups()) is Core.Commands.CommandResult.Failed failed)
            {
                Services.Notice.Show(failed.Message, "バックアップを削除", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }
        finally
        {
            _deletingFormatBackups = false;
            await LoadFormatBackupsAsync();
        }
    }

    /// <summary>読めなかった項目は 0 と書かない（空と見分けが付かない。外部の点検 2026-10-06）。</summary>
    internal static string UsageText(bool loaded, long? bytes, int? count)
        => !loaded
            ? "…"
            : bytes is { } size && count is { } files
                ? $"{Core.Models.DisplayText.Size(size)} / {files:N0} ファイル"
                : "読めませんでした";

    public bool HasHidden => HiddenItems.Count > 0;

    public string HiddenText => $"{HiddenItems.Count} 件";

    private async Task OpenHiddenAsync(string itemId)
    {
        if (await _services.Store.Items.LoadAsync(itemId) is { } item)
        {
            _main.ShowItem(item);
        }
    }

    private async Task LoadAsync()
    {
        // 読めなかったときも「読み込み中」を下ろす（成功した道でしか下ろしていなかった）
        try
        {
            await LoadCoreAsync();
        }
        catch (OperationCanceledException) when (_leaving.IsCancellationRequested)
        {
            // 画面を離れた。読み込みの続きは誰も見ない
        }
        finally
        {
            RunOnUiThread(() => IsLoading = false);
        }
    }

    private async Task LoadCoreAsync()
    {
        var usage = await _services.SettingsStore.LoadUsageAsync(_leaving.Token);
        await LoadFormatBackupsAsync();
        await LoadNotificationArchiveAsync();
        var hidden = await _services.SettingsStore.LoadHiddenAsync();
        var excluded = await _services.SettingsStore.LoadExcludedAsync();
        var detached = await _services.SettingsStore.LoadDetachedAsync();

        // 在るかは画面のスレッドの外で見る（技術的負債 4-2）。取り込み元・監視は外付けやネットワークにもある
        var folderPaths = _services.Settings.ImportFolders.Concat(_services.Settings.WatchedFolders)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // ドライブの根は1回だけ・打ち切り付きで見る（見回りと同じ部品。落ちた共有で設定を開くのを待たせない）
        var probe = new Core.Services.FilePresenceProbe();
        var presence = await Task.Run(() => folderPaths.ToDictionary(
            path => path, path => probe.OfFolder(path), StringComparer.OrdinalIgnoreCase));

        RunOnUiThread(() =>
        {
            _usage = usage;

            Folders.Clear();
            foreach (var path in _services.Settings.ImportFolders)
            {
                var captured = path;
                Folders.Add(new ImportFolderRow
                {
                    Path = path,
                    Exists = presence.GetValueOrDefault(path) == Core.Services.FilePresence.Present,
                    DriveConnected = presence.GetValueOrDefault(path) != Core.Services.FilePresence.OnDetachedDrive,
                    RemoveCommand = new RelayCommand(() => RemoveFolderAsync(captured).Forget()),
                });
            }

            Watched.Clear();
            foreach (var path in _services.Settings.WatchedFolders)
            {
                var captured = path;
                Watched.Add(new ImportFolderRow
                {
                    Path = path,
                    Exists = presence.GetValueOrDefault(path) == Core.Services.FilePresence.Present,
                    DriveConnected = presence.GetValueOrDefault(path) != Core.Services.FilePresence.OnDetachedDrive,
                    RemoveCommand = new RelayCommand(() => RemoveWatchedAsync(captured).Forget()),
                });
            }

            OnPropertyChanged(nameof(HasWatched));

            HiddenItems.Clear();
            foreach (var item in hidden)
            {
                HiddenItems.Add(MakeHiddenRow(item.ItemId, item.Name));
            }

            ExcludedList.SetEntries(ExcludedEntries(excluded));
            DetachedList.SetEntries(DetachedEntries(detached));

            IsLoading = false;

            foreach (var name in new[]
            {
                nameof(RootPath), nameof(ImageUsageText), nameof(ItemUsageText),
                nameof(HasHidden), nameof(HiddenText),
            })
            {
                OnPropertyChanged(name);
            }
        });
    }

    /// <summary>
    /// 監視をやめる。取り込んだ記録には触らない。
    /// **この画面の一覧の写しで書かない。**外すのはこの1件だけ（画面を開いた後に取り込み画面やフォルダビューが足した監視を消さない）。
    /// </summary>
    private async Task RemoveWatchedAsync(string path)
    {
        var row = Watched.FirstOrDefault(entry =>
            string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return;
        }

        // 保存できなければ「やめました」は言わない（保存の失敗は窓で知らせてある。外部の点検 2026-10-07）
        Watched.Remove(row);
        OnPropertyChanged(nameof(HasWatched));
        if (!await ChangeFolderListAsync(settings => Core.Services.FolderListChange.SetWatched(settings, path, watch: false)))
        {
            return;
        }

        _main.NoteFolderRemoved($"「{path}」の監視をやめました。", "監視を再開", async () =>
        {
            if (Watched.All(entry => !string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                Watched.Add(row);
                OnPropertyChanged(nameof(HasWatched));
            }

            await ChangeFolderListAsync(settings => Core.Services.FolderListChange.SetWatched(settings, path, watch: true));
        });
    }

    private readonly SemaphoreSlim _folderListGate = new(1, 1);

    /// <summary>
    /// 取り込み元・監視の1件の変更を保存する。**変更は1本ずつ順に通し、保存できなければ、保存してある設定から行を合わせ直す**
    /// （外部の点検 2026-10-07）。その場で行を出し入れして戻すと、保存の途中で足す・外すが重なったとき、
    /// 保存していない行が残ったり二重になったりした。行は押した所で先に動かす（押した手応えのため）
    /// </summary>
    /// <returns>保存できたか。</returns>
    private async Task<bool> ChangeFolderListAsync(Func<AppSettings, AppSettings> change)
    {
        // 待っている変更の数。行は押した所で先に動かすので、途中の変更が失敗した時に保存してある設定で合わせ直すと、
        // 後に待っている変更の行まで戻ってしまう（外部の点検 2026-10-07）。合わせ直すのは、最後の変更が済んで、
        // どこかで失敗していた時だけ（そのときの保存してある設定は、成功した変更を全部含む）
        _pendingFolderChanges++;
        var saved = false;
        await _folderListGate.WaitAsync();
        try
        {
            saved = await SaveAsync(change);
            _folderChangeFailed |= !saved;
            return saved;
        }
        finally
        {
            _folderListGate.Release();
            if (--_pendingFolderChanges == 0 && _folderChangeFailed)
            {
                _folderChangeFailed = false;
                SyncFolderRows(_services.Settings);
            }
        }
    }

    private int _pendingFolderChanges;
    private bool _folderChangeFailed;

    /// <summary>取り込み元・監視の行を、保存してある設定の並びに合わせる。今ある行は使い回し、無い行だけ作る（在るかは見直さない）。</summary>
    private void SyncFolderRows(AppSettings settings)
    {
        static List<ImportFolderRow> Arrange(IEnumerable<ImportFolderRow> rows, IReadOnlyList<string> paths, Func<string, ImportFolderRow> create)
        {
            var byPath = rows.GroupBy(row => row.Path, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            return paths.Select(path => byPath.TryGetValue(path, out var row) ? row : create(path)).ToList();
        }

        var folders = Arrange(Folders, settings.ImportFolders, path => new ImportFolderRow
        {
            Path = path,
            Exists = true,
            RemoveCommand = new RelayCommand(() => RemoveFolderAsync(path).Forget()),
        });
        var watched = Arrange(Watched, settings.WatchedFolders, path => new ImportFolderRow
        {
            Path = path,
            Exists = true,
            RemoveCommand = new RelayCommand(() => RemoveWatchedAsync(path).Forget()),
        });

        Folders.Clear();
        folders.ForEach(Folders.Add);
        Watched.Clear();
        watched.ForEach(Watched.Add);
        OnPropertyChanged(nameof(HasWatched));
    }

    /// <summary>
    /// 変更のたびに保存する。設定画面に「保存」ボタンを置かないのは、
    /// 押し忘れたまま閉じて設定が消える方が困るため。
    /// </summary>
    /// <param name="then">保存が済んでから行うこと。一覧の組み直しは新しい設定を読むので、保存より先に走ると前の値で組んでしまう。</param>
    /// <remarks>
    /// **取り込み元と監視はここで書かない**（足す・外すを押した所で1件ずつ書く）。
    /// 前は保存のたびに画面の取り込み元の一覧で丸ごと書いていたので、画面を開いた後に取り込みで足された取り込み元が、
    /// 別の項目（表示の切り替えなど）を変えただけで消えていた（技術的負債 1-1 の再発）。
    /// </remarks>
    private void Save(Func<Task>? then = null)
    {
        if (_suppressSave)
        {
            return;
        }

        // 右クリックの「既定に戻す」の最中は、その1項目だけを書く（SettingsViewModel.Defaults.cs）
        if (_saveOnly is { } only)
        {
            ThenAsync(SaveAsync(only), then).Forget();
            return;
        }

        // 画面が持つ項目だけを、ディスクの今の設定に当てる。画面を開いた後に別の所が書いた項目（画面の状態・監視など）を消さない。
        // 組み合わせは画面のスレッドでここで写しておく（当てるのは錠の中で、別のスレッドのことがある）
        var shortcuts = BuildShortcuts();
        ThenAsync(SaveAsync(current => current with
        {
            ShowSubTagsInList = ShowSubTagsInList,
            ShowCardAttributes = ShowCardAttributes,
            ShowAdult = ShowAdult,
            ShowRemovedBoothImages = ShowRemovedBoothImages,
            ShowAvatarsViaBase = ShowAvatarsViaBase,
            GroupAvatarsByBase = GroupAvatarsByBase,
            ShowAvatarItemIds = ShowAvatarItemIds,
            ShowAvatarsViaConversion = ShowAvatarsViaConversion,
            IncludeUnconfirmedConversion = IncludeUnconfirmedConversion,
            ExposeScreenToAutomation = ExposeScreenToAutomation,
            UseDetectedVariationTargets = UseDetectedVariationTargets,
            ShowVariationTargetsForUnpurchased = ShowVariationTargetsForUnpurchased,
            ShowHiddenCountInSearch = ShowHiddenCountInSearch,
            PlaceNewConditionNearSameKind = PlaceNewConditionNearSameKind,
            FlatPluginConditionMenu = FlatPluginConditionMenu,
            SmoothScrolling = SmoothScrolling,
            ShowSortDividers = ShowSortDividers,
            ShortYenInKanji = ShortYenInKanji,
            CompactHeaderPercent = CompactHeaderPercent,
            ThumbnailRole = ThumbnailRole,
            GallerySwitchOnHover = GallerySwitchOnHover,
            FileOrder = FileOrder,
            FileOrderDescending = FileOrderDescending,
            ReturnToSearchWhenEditDone = ReturnToSearchWhenEditDone,
            ShowEditQueueStrip = ShowEditQueueStrip,
            NotifyOnUpdateByDefault = NotifyOnUpdateByDefault,
            ResumeFetchInBackground = ResumeFetchInBackground,
            PrefetchCandidateSearch = PrefetchCandidateSearch,
            CheckForUpdates = CheckForUpdates,
            SaveImages = SaveImages,
            RefreshIntervalDays = RefreshIntervalDays,
            OscPort = OscPort,
            // 古い欄（QuietUnitySend）は書かない。前の版に戻したときに、前の動きのまま残る
            NotifyUnitySendResult = NotifyUnitySendResult,
            UnitySendResultToast = UnitySendResultToast,
            ConfirmUnitySend = ConfirmUnitySend,
            SelectAfterUnitySend = SelectAfterUnitySend,
            SendModificationInRecordOrder = SendModificationInRecordOrder,
            NotificationRetentionCount = NotificationRetentionCount,
            NotificationArchiveMegabytes = NotificationArchiveMegabytes,
            SearchHistoryCount = SearchHistoryCount,
            ShopBannerRecheckDays = ShopBannerRecheckDays,
            AvatarDetectRecheckDays = AvatarDetectRecheckDays,
            FetchIntervalMs = FetchIntervalMs,
            ImageMaxEdgePixels = ImageMaxEdgePixels,
            ImageQuality = ImageQuality,
            ModificationImageMaxEdgePixels = ModificationImageMaxEdgePixels,
            SaveModificationImagesAtOriginalSize = SaveModificationImagesAtOriginalSize,
            Shortcuts = shortcuts,
            StartImportOnDrop = StartImportOnDrop,
            StartImportOnLaunch = StartImportOnLaunch,
            WatchFoldersWhileOpen = WatchFoldersWhileOpen,
            AutoImportWatchedFiles = AutoImportWatchedFiles,
            ProjectManager = ProjectManager,
        }), then).Forget();
    }

    private static async Task ThenAsync(Task saving, Func<Task>? then)
    {
        await saving;
        if (then is not null)
        {
            await then();
        }
    }

    /// <returns>保存できたか。続けて何かする呼び手（既定に戻す）は、できなかったら続けない。</returns>
    private async Task<bool> SaveAsync(Func<AppSettings, AppSettings> change)
    {
        try
        {
            await _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.ChangeSettings(change));

            // 保存できたことは言わない（ユーザ判断 2026-10-02：変えるたびに出ても、保存されるのは当然で意味が無い）。
            // 出すのは、範囲の外を打たれて丸めたこと（I11。その欄の下）と、保存に失敗したこと（下）だけ。
            // 前の失敗の知らせは、保存し直せたので消える
            Status = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // 原因はこちらでは分からないので、断定も指示もしない。
            // 見当だけ添えて、判断はユーザに残す
            //
            // **窓で知らせる**（ユーザ判断 2026-10-07。USB メモリを抜く実機の確かめで）。下の帯だけだと見落とし、
            // 変えたつもりの設定が保存されていないことに気付かない。欄は変える前の値に戻っているので、そう言う
            Core.Diagnostics.AppLog.Error("設定画面：設定の保存", exception);
            Status = string.Empty;

            // 欄は変えた値のままなので、保存してある値へ写し直す（窓の「変える前のまま」と画面を食い違わせない）。
            // ショートカットの行とカードに出す属性も戻す。戻さないと、次に別の設定を保存したときに、
            // 失敗した変更まで一緒に書かれる（ショートカットは保存のたびに行から組み直す。外部の点検 2026-10-07）
            ShowStoredSettings(_services.Settings);
            Services.Notice.Show(
                "設定を保存できなかったので、変える前のままです。\n\n"
                + Core.Services.FailureText.Cause(exception) + "\n\n"
                + "もう一度変えると保存し直します。",
                "設定を保存できませんでした",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            return false;
        }
    }

    /// <summary>保存してある設定を、この画面の欄・ショートカットの行・カードに出す属性へ写す（書かない）。</summary>
    private void ShowStoredSettings(AppSettings settings)
    {
        _suppressSave = true;
        try
        {
            ApplyFields(settings);
            foreach (var row in ShortcutRows)
            {
                row.Note = string.Empty;
                row.SetGesture(Services.Shortcuts.GestureOf(settings.Shortcuts ?? new ShortcutSettings(), row.Action));
            }

            LoadCardAttributes(settings);
            LoadFolderLayouts(settings);
        }
        finally
        {
            _suppressSave = false;
        }

        OnPropertyChanged(string.Empty);
    }

    private bool _forgettingMissing;
    private string _forgetMissingNote = string.Empty;

    /// <summary>見つからない記録をまとめて消した結果の1行（ボタンの下）。</summary>
    public string ForgetMissingNote
    {
        get => _forgetMissingNote;
        private set => SetField(ref _forgetMissingNote, value);
    }

    private RelayCommand? _forgetMissing;

    /// <summary>
    /// 見つからないファイル・フォルダの記録を、全部の商品からまとめて消す（ユーザ判断 2026-10-07）。
    /// 大量に見つからなくなると、1件ずつ判断して外すのは我慢を強いるので、件数を見せる確かめ1回で片付ける。
    /// 監視フォルダとは関係の無い、ライブラリ全体の片付けなので、設定のデータの節に置く
    /// </summary>
    public RelayCommand ForgetMissingFilesCommand => _forgetMissing ??= new RelayCommand(
        () => ForgetMissingFilesAsync().Forget(),
        () => !_forgettingMissing);

    private async Task ForgetMissingFilesAsync()
    {
        _forgettingMissing = true;
        ForgetMissingNote = string.Empty;
        RelayCommand.RaiseCanExecuteChanged();
        try
        {
            var planned = await _services.MissingRecords.PlanAsync();
            var plan = planned.Counts;
            if (plan.Files + plan.Folders == 0)
            {
                ForgetMissingNote = NothingMissingNote;
                return;
            }

            var answer = Services.Notice.Show(
                $"{plan.Items:N0} 商品の、見つからないファイル {plan.Files:N0} 件・フォルダ {plan.Folders:N0} 件の記録を削除します。\n\n"
                + (plan.Unowned > 0 ? $"手元のファイルが無くなる {plan.Unowned:N0} 商品は、未所持になります。" : string.Empty)
                + "ファイルが戻れば、取り込みでまた紐付きます。\n\n"
                + "削除した記録は元に戻せません。",
                "見つからないファイルの記録を削除",
                System.Windows.MessageBoxButton.OKCancel,
                System.Windows.MessageBoxImage.Question,
                System.Windows.MessageBoxResult.Cancel);
            if (answer != System.Windows.MessageBoxResult.OK)
            {
                return;
            }

            // 消すのは確かめた範囲だけ（窓を出している間に見回りが日時を付けた物は消さない。外部の点検 2026-10-07）
            var result = await _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.ForgetMissingFiles(planned));
            ForgetMissingNote = result switch
            {
                Core.Commands.CommandResult.MissingRecordsForgotten { Result: var done } =>
                    $"{done.Items:N0} 商品から、見つからないファイル {done.Files:N0} 件・フォルダ {done.Folders:N0} 件の記録を削除しました。"
                    + (done.Failed > 0 ? $"{done.Failed:N0} 商品は書き込めず、残っています。" : string.Empty),
                Core.Commands.CommandResult.Failed failed => failed.Message,
                _ => string.Empty,
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // 途中で止まっても、消せた分は消えている。そう言い、一覧も読み直す（前は何も出ず、一覧も古いままだった）
            Core.Diagnostics.AppLog.Error("見つからない記録をまとめて消す", exception);
            ForgetMissingNote = "途中で止まりました。" + Core.Services.FailureText.Cause(exception);
        }
        finally
        {
            _forgettingMissing = false;
            RelayCommand.RaiseCanExecuteChanged();
        }

        if (ForgetMissingNote.Length > 0 && ForgetMissingNote != NothingMissingNote)
        {
            await _main.ReloadLibraryAsync();
        }
    }

    private const string NothingMissingNote = "見つからないファイルはありません。";

    private void AddFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "取り込み元にするフォルダを選んでください",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (Folders.Any(row => string.Equals(row.Path, dialog.FolderName, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var path = dialog.FolderName;

        // 畳んだまま足すと、足した行が見えず何も起きなかったように見える
        IsFoldersExpanded = true;
        var row = new ImportFolderRow
        {
            Path = path,
            Exists = true,
            RemoveCommand = new RelayCommand(() => RemoveFolderAsync(path).Forget()),
        };
        Folders.Add(row);

        // 足すのはこの1件だけ（Save の注を参照）。保存できなければ行は保存してある設定に合わせ直る
        ChangeFolderListAsync(settings => Core.Services.FolderListChange.AddImportFolders(settings, [path])).Forget();
    }

    private async Task RemoveFolderAsync(string path)
    {
        var row = Folders.FirstOrDefault(entry =>
            string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase));

        if (row is null)
        {
            return;
        }

        // 保存できなければ「外しました」は言わない（保存の失敗は窓で知らせてある。外部の点検 2026-10-07）
        Folders.Remove(row);
        if (!await ChangeFolderListAsync(settings => Core.Services.FolderListChange.RemoveImportFolder(settings, path)))
        {
            return;
        }

        // 戻すと設定の並びでは末尾に足されるので、画面の行も末尾に戻す（次に開いたときと同じ並び）。
        // 外した後に同じフォルダを足し直していたら、二重にしない
        _main.NoteFolderRemoved($"「{path}」を取り込み元から外しました。", "取り込み元に戻す", async () =>
        {
            if (Folders.All(entry => !string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                Folders.Add(row);
            }

            await ChangeFolderListAsync(settings => Core.Services.FolderListChange.AddImportFolders(settings, [path]));
        });
    }

    private RelayCommand? _resetPaneWidthsCommand;

    /// <summary>ドラッグで変えた画面の幅を全部戻す（ユーザ判断 2026-09-14）。1か所だけなら境目のダブルクリックで戻せる。</summary>
    /// <summary>
    /// 同梱した第三者のライブラリの許諾文を開く（外部の点検 2026-10-07。MIT は配る物に添えることを求め、
    /// 添えた文書へアプリから辿れるようにする）。見つからなければ、ボタンの下にそう言う
    /// </summary>
    public RelayCommand OpenThirdPartyNoticesCommand => _openThirdPartyNoticesCommand ??= new RelayCommand(() =>
        LicenseNoteText = Services.Shell.OpenBundledText("THIRD-PARTY-NOTICES.txt")
            ? string.Empty
            : "ライセンスの文書が見つかりませんでした。アプリを入れ直してください。");

    private RelayCommand? _openThirdPartyNoticesCommand;

    /// <summary>
    /// 開発中の組み立て（Debug）は、印の無い版を指すと開けないので master にする
    /// </summary>
    internal static bool IsReleasedBuild =>
#if DEBUG
        false;
#else
        true;
#endif

    internal static string ManualUrl(string? file = null)
        => Core.Services.UpdateCheck.ManualPage(Services.AppVersion.Text, IsReleasedBuild, file);

    public RelayCommand OpenRepositoryCommand => _openRepositoryCommand ??= new RelayCommand(
        () => Services.Shell.OpenUrl(Core.Services.UpdateCheck.RepositoryPage));

    private RelayCommand? _openRepositoryCommand;

    public RelayCommand OpenManualCommand => _openManualCommand ??= new RelayCommand(
        () => Services.Shell.OpenUrl(ManualUrl()));

    private RelayCommand? _openManualCommand;

    public RelayCommand OpenApiManualCommand => _openApiManualCommand ??= new RelayCommand(
        () => Services.Shell.OpenUrl(ManualUrl("40-api.md")));

    private RelayCommand? _openApiManualCommand;

    /// <summary>辞書の出典（CC BY-SA 4.0 の表示に添える許諾の URL）。字と同じ物を開く。</summary>
    public const string DictionaryLicenseUrl = "https://www.edrdg.org/edrdg/licence.html";

    public RelayCommand OpenDictionaryLicenseCommand => _openDictionaryLicenseCommand ??= new RelayCommand(
        () => Services.Shell.OpenUrl(DictionaryLicenseUrl));

    private RelayCommand? _openDictionaryLicenseCommand;

    private string _licenseNoteText = string.Empty;

    public string LicenseNoteText
    {
        get => _licenseNoteText;
        private set => SetField(ref _licenseNoteText, value);
    }

    public RelayCommand ResetPaneWidthsCommand => _resetPaneWidthsCommand ??= new RelayCommand(() =>
    {
        _services.PaneWidths.ResetAll();
        PaneWidthNote = "画面の幅をすべて元に戻しました。";
    });

    private async Task UnhideAsync(string itemId)
    {
        await _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.UnhideItem(itemId));
        HiddenNote = "非表示を解除しました。検索に戻ります。";
        await LoadAsync();
        _main.Search.ReloadAsync().Forget();
    }

    /// <summary>
    /// 保存先を選び直す。
    ///
    /// 実行中に差し替えるには全サービスと全画面を作り直す必要があるので、再起動で効かせる。
    /// 引越しをするかは必ず聞く。「見る場所を変える」と「物を移す」は別の操作で、
    /// 数GBの移動を黙って始めてよいものではない。
    /// </summary>
    /// <summary>
    /// 環境変数で保存先を差し替えている間は、設定から変えても意味がない
    /// （次の起動でも環境変数が勝つ）。押せる顔をして効かないより、押せなくして理由を出す。
    /// </summary>
    public bool CanChangeRoot
        => Core.Storage.StoreLocation.Resolve().Source != Core.Storage.StoreRootSource.Environment
            && !_main.IsImporting
            // 書き出し・戻しと重ねない（E8）。どちらも保存先の場所を書くので、後に押した方が勝って案内と食い違っていた
            && !IsBackingUp
            && !IsMovingStore
            // ほかの長い作業とも重ねない（帯は1本。移動は帯を使う。ユーザ判断 2026-10-01）。「戻す」もこれを見る
            && !_main.IsLongJobRunning;

    /// <summary>
    /// 押せない理由。**押せる顔をして効かないより、押せなくして理由を出す。**
    /// 取り込み中を塞ぐのは、運んでいる間の書き込みが元の場所へ行ってしまうため。
    /// </summary>
    public string RootLockedNote
    {
        get
        {
            // ほかの長い作業（検出・候補の検索）で、場所を変える・書き出し・戻すがまとめて押せない間。
            // 3つのボタンごとに吹き出しを付けるより、この1行で言う方が読まれる（ui-empty-and-errors「まとまりごと押せなくなるとき」）。
            // 走り終われば消える一時の理由なので、ずっと続く理由（環境変数）より先に出す（環境変数のときも書き出しは普段押せる）
            if (_main.IsLongJobRunning && _main.StoreJob == StoreJobKind.None)
            {
                return _main.LongJobBlockedNote;
            }

            if (Core.Storage.StoreLocation.Resolve().Source == Core.Storage.StoreRootSource.Environment)
            {
                return $"環境変数{Core.Storage.AppPaths.RootVariable}で保存先が指定されているため、ここからは変えられません。";
            }

            if (_main.IsImporting)
            {
                return "取り込みが走っている間は場所を変えられません。終わるか、中断してから変えてください。";
            }

            if (IsMovingStore)
            {
                return "保存先を移動しています。終わるまでお待ちください。";
            }

            return IsBackingUp
                ? "バックアップの書き出し・戻しが終わってから変えてください。"
                : string.Empty;
        }
    }

    /// <summary>
    /// 運ぶのは裏で（ユーザ判断 2026-09-20・E8）。**画面のスレッドで回していたので、数GBならその間ずっと無反応だった。**
    /// `UiCommand` を通すのは、運んでいる間の書き込みを止めるため（`StoreWriteGate`）。
    /// 進み具合は「n/N」で出す。止めている間も読む操作（画面を見る・検索する）はできる。
    /// </summary>
    /// <summary>
    /// 途中のコピーは引越しの側で消す（2026-10-01）。消しきれなかったときだけ、どこに残ったかを添える。
    /// 残った物は、次に同じ場所を選ぶと既にあるライブラリに見えるので、知らせずに置けない
    /// </summary>
    internal static string LeftoverNote(Core.Storage.StoreMoveResult result)
        => result.LeftoverAt is null
            ? string.Empty
            : $"\n\n移動先「{result.LeftoverAt}」に、途中までコピーしたファイルが残っています。不要なら削除してください。";

    /// <summary>
    /// 移し終えた後、元の場所に残った物を添える。中身の無いフォルダだけなら、そう言う（ユーザ判断 2026-11-20）。
    /// OneDrive の中から引っ越すと、同期のアプリが掴んだ空のフォルダが残り、「ファイルが残っています」で移しそこねたと読めた
    /// </summary>
    internal static string LeftInSourceNote(Core.Storage.StoreMoveResult result, string source)
        => result.SourceRemoved
            ? string.Empty
            : result.OnlyEmptyFoldersLeft
                ? $"元の場所「{source}」に空のフォルダが残りました。不要なら手で削除してください。\n\n"
                : $"元の場所「{source}」に消せなかったファイルが残っています。\n\n";

    private async Task<Core.Storage.StoreMoveResult> MoveStoreAsync(string source, string destination, bool replace)
    {
        // **どの画面からでも止められるようにする**（ユーザ判断 2026-09-21・C3）。
        // 運んでいる間は書き込みの門を持つので、止める手立てが無いと全部の保存が無期限に待たされる。
        // 途中で止めても元には手を付けていないので、保存先を古いままにすれば何も失われない
        using var stop = new CancellationTokenSource();
        var job = _main.BeginLongJob("保存先を移動しています", "移動が終わるまで、保存は待たされます。見ることはできます。", stop,
            "移動をやめます。保存先は今のままです。");
        if (job is null)
        {
            // 押せなくしてあるが、場所を選ぶ窓を出している間に別の作業が始まり得る。何も運んでいない
            return new Core.Storage.StoreMoveResult
            {
                Succeeded = false,
                Copied = 0,
                Bytes = 0,
                Error = _main.LongJobBlockedNote,
            };
        }

        _main.BeginStoreJob(StoreJobKind.Move, replace ? "置き換えています…" : "引っ越しています…");

        // 外から使う API は同じプロセスで元の保存先を見張っている。そのまま運ぶと、元のフォルダを消す段の邪魔をし、
        // 運んでいる最中の半端な保存先を読み直し、閉じるときに元の場所へ api.json を書く。運ぶ前に止める（2026-10-13）。
        // 運べたら開き直すので新しい保存先で設定どおりに始まる。運べなかったら設定どおりに戻す
        await _services.Api.SuspendAsync();
        var moved = false;
        try
        {
            var progress = new Progress<Core.Storage.StoreMoveProgress>(report =>
            {
                var text = (replace ? "置き換えています… " : "引っ越しています… ")
                    + $"{report.Copied:N0}/{report.Total:N0}";
                _main.ReportStoreJob(text);
                _main.ReportLongJob(text, report.Copied, report.Total);
            });

            var result = await _services.Commands.ExecuteAsync(
                new Core.Commands.UiCommand.MoveStore(source, destination, replace, progress),
                cancellationToken: stop.Token);

            var outcome = result is Core.Commands.CommandResult.StoreMoved storeMoved
                ? storeMoved.Result
                : new Core.Storage.StoreMoveResult
                {
                    Succeeded = false,
                    Copied = 0,
                    Bytes = 0,
                    Error = (result as Core.Commands.CommandResult.Failed)?.Message ?? "移動できませんでした。",
                };
            moved = outcome.Succeeded;
            return outcome;
        }
        finally
        {
            if (!moved)
            {
                _services.Api.ResumeAsync().Forget();
            }

            job.Dispose();

            // 結果は呼び手が窓で返す（失敗の窓・開き直しの窓）ので、1行の知らせは出さない
            _main.EndStoreJob(string.Empty);
        }
    }

    /// <summary>運んでいる最中か。二重に押させない・バックアップと重ねさせない。画面を開き直しても続く（主画面が持つ）。</summary>
    public bool IsMovingStore => _main.StoreJob == StoreJobKind.Move;

    private async Task ChangeRootAsync()
    {
        if (!CanChangeRoot)
        {
            return;
        }

        if (PickFolder() is { } chosen)
        {
            await ChangeRootToAsync(chosen);
        }
    }

    /// <summary>
    /// 選んだフォルダへ保存先を変える（フォルダを選んだ後の本体）。試験はここから呼ぶ
    /// （試験は環境変数で保存先を決めるので、「場所を変える」自体は押せない）。
    /// </summary>
    internal async Task ChangeRootToAsync(string chosen)
    {
        // 初回画面と同じ規則：選んだ場所の中に「Chmonos」を作って使う（ライブラリがある場所ならそのまま）
        var picked = StoreLocation.RootFor(chosen);
        // 同じ場所かは実体で見る（ジャンクションなどの別名も同じ場所。外部の点検 2026-10-06）
        if (Core.Storage.FolderIdentity.IsSame(picked, _services.Paths.Root))
        {
            return;
        }

        // 前の引越し・戻すの途中で止まった写しかけは、ライブラリとして比べさせない（実機の確かめ 2026-10-07）。
        // 片付けたら、空になった（または置き換える前の物が戻った）場所として続ける
        if (Core.Storage.UnfinishedCopy.IsAt(picked) && !await UnfinishedCopyPrompt.ResolveAsync(picked))
        {
            return;
        }

        var source = _services.Paths.Root;

        // 選んだ先に既にライブラリがあるなら、どちらを残すかを選んでもらう。
        // 向こうが古い作りかけということもあるので、勝手にどちらかへ寄せない
        if (StoreLocation.LooksLikeStore(picked))
        {
            // 数えるだけでも全ファイルを舐めるので、画面のスレッドで回さない（E8）
            var here = await Task.Run(() => Core.Storage.StoreMover.Summarize(source));
            var there = await Task.Run(() => Core.Storage.StoreMover.Summarize(picked));

            // 「はい／いいえ」は本文と対応を覚えないと押せない。ボタンに何が起きるかを名乗らせる（ユーザ判断）
            var answer = ChoiceQuestion.Ask(new ChoiceRequest(
                "どちらのライブラリを残しますか",
                "選んだ場所には既にライブラリがあります。どちらを残しますか？",
                $"【今の保存先】{source}\n{Describe(here)}\n\n"
                + $"【選んだ場所】{picked}\n{Describe(there)}\n\n"
                + "「今のデータで置き換える」\n選んだ場所にあるものは消さず、「_置き換え前-（日時）」へ移動してから入れ替えます。\n\n"
                + "「選んだ場所のデータを使う」\n今のデータは元の場所に残ります。混ぜることはしません。",
                "今のデータで置き換える",
                "選んだ場所のデータを使う"));

            if (answer == Views.ChoiceDialogResult.Cancel)
            {
                return;
            }

            if (answer == Views.ChoiceDialogResult.Second)
            {
                if (!TryRememberRoot(picked))
                {
                    return;
                }

                PendingRoot = picked;
                RootNotice = $"次の起動から「{picked}」を使います。今のデータは「{source}」に残っています。";
                RaiseRootChanged();
                return;
            }

            await RelocateAsync(source, picked, replace: true);
            return;
        }

        if (!StoreLocation.IsEmpty(picked))
        {
            Services.Notice.Show(
                $"選んだ場所には別のファイルが入っています。\n\n{picked}\n\n"
                + "空のフォルダか、このアプリのデータが入っている場所を選んでください。",
                "この場所は使えません",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            return;
        }

        var (files, bytes) = await Task.Run(() => Core.Storage.StoreMover.Measure(source));

        var move = ChoiceQuestion.Ask(new ChoiceRequest(
            "データを引っ越しますか",
            "今のデータを新しい場所へ引っ越しますか？",
            $"変更前：{source}\n変更後：{picked}\n"
            + $"今のデータ：{files:N0} ファイル / {Core.Models.DisplayText.Size(bytes)}\n\n"
            + "「引っ越す」\nコピーしてから元を消します。途中で失敗した場合は元のままにします。\n\n"
            + "「場所だけ変える」\n次の起動は、新しい場所の空の状態から始まります。今のデータは元の場所に残ります。",
            "引っ越す",
            "場所だけ変える"));

        if (move == Views.ChoiceDialogResult.Cancel)
        {
            return;
        }

        if (move == Views.ChoiceDialogResult.First)
        {
            await RelocateAsync(source, picked, replace: false);
            return;
        }

        if (!TryRememberRoot(picked))
        {
            return;
        }

        RootNotice = $"次の起動から「{picked}」を使います。今のデータは「{source}」に残っています。";
        PendingRoot = picked;
        RaiseRootChanged();
    }

    /// <summary>
    /// 運ぶ（引越し・置き換え）。窓で聞き終えた後の本体。試験は失敗する道だけをここから呼ぶ（成功すると開き直すので）。
    ///
    /// **多重起動の錠（元の保存先の <c>app.lock</c>）は放さない**（外部の点検 2026-10-06）。
    /// 前は「握ったままだと元のフォルダを畳みきれない」として運ぶ前に放していたが、錠は根元にあり、
    /// 元を消すときに根元は畳まない（中のファイルとサブフォルダだけ消す）ので、握ったままで畳める。
    /// 放していた間は2つ目のアプリが元の保存先を開けて書け、その入力は最後に元を消すときに消えていた
    /// （書き込みの門 <c>StoreWriteGate</c> はプロセスの中しか止めない）。放さないので、取り直しの失敗も起きない。
    /// 錠は開き直しまで持ち、プロセスが閉じると OS が放して消す。開き直した方は新しい保存先の錠を取るので、ぶつからない
    /// </summary>
    internal async Task RelocateAsync(string source, string picked, bool replace)
    {
        // 保存先の中にアセット（取り込み元・監視フォルダ・商品のファイルなど）があると、引越しで一緒に運んで元から消し、
        // 商品とファイルのつながりも切れる（点検29）。アセットは今ある場所のまま使う作りなので、重なっていれば断る
        var overlap = await Core.Storage.StoreAssetOverlap.FindAsync(_services.Store, _services.Settings);
        if (overlap is not null)
        {
            Services.Notice.Show(
                $"保存先の中に、取り込み元や商品のファイルがあるため、{(replace ? "置き換え" : "引越し")}できません。\n\n{overlap}\n\n"
                + "これらを保存先の外へ移してから、もう一度お試しください。",
                replace ? "置き換えできません" : "引越しできません",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            return;
        }

        if (!await PrepareToRelocateAsync())
        {
            return;
        }

        var result = await MoveStoreAsync(source, picked, replace);

        if (!result.Succeeded)
        {
            Services.Notice.Show(
                $"{(replace ? "置き換えられませんでした" : "引越しできませんでした")}。\n\n{result.Error}\n\n"
                + "保存先は元のままです。データは失われていません。"
                + LeftoverNote(result)
                + (result.ParkedAt is null
                    ? string.Empty
                    : $"\n\n選んだ場所のデータは「{result.ParkedAt}」に移動したままです。"),
                replace ? "置き換えに失敗しました" : "引越しに失敗しました",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
            return;
        }

        // 場所の書き換えは運ぶ命令が元を消す前に済ませている（書けなければ上の失敗で返る）
        var leftInSource = LeftInSourceNote(result, source);
        RestartIntoNewRoot(
            replace
                ? $"{result.Copied:N0} ファイルを「{picked}」へ移して置き換えました。\n\n"
                  + $"元々あったものは「{result.ParkedAt}」に移動しました。不要なら、中身を確認してから削除してください。\n\n"
                  + leftInSource
                  + "新しい場所で開き直します。"
                : $"{result.Copied:N0} ファイルを「{picked}」へ移しました。\n\n"
                  + leftInSource
                  + "新しい場所で開き直します。",
            replace ? "置き換えました" : "引っ越しました");
    }

    /// <summary>
    /// ライブラリ2つを見比べてもらうための1行。
    /// 件数だけでは「どちらが新しいか」は分からないので、最終更新も出す。
    /// </summary>
    private static string Describe(Core.Storage.StoreSummary summary)
        => summary.Files == 0
            ? "　（空）"
            : $"　{summary.Files:N0} ファイル / {Core.Models.DisplayText.Size(summary.Bytes)}"
                + (summary.LastWrite is { } at ? $"　最終更新 {at:yyyy-MM-dd HH:mm}" : string.Empty);

    // ---- バックアップと復元（#61） ----

    public RelayCommand ExportBackupCommand { get; }

    public RelayCommand RestoreBackupCommand { get; }

    /// <summary>書き出し・戻しの最中か。二重に押させない。画面を開き直しても続く（主画面が持つ）。</summary>
    public bool IsBackingUp => _main.StoreJob is StoreJobKind.Export or StoreJobKind.Restore;

    /// <summary>
    /// 保存先を1つの zip に書き出す。画像を含めるかは押したときに聞く——
    /// 画像は保存先の大半を占めるが、BOOTHから取り直せるので、無くても困らないことが多い。
    /// </summary>
    private async Task ExportBackupAsync()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "バックアップの書き出し先",
            FileName = $"Chmonos-backup-{DateTime.Now:yyyyMMdd-HHmm}.zip",
            Filter = "zipファイル|*.zip",
            DefaultExt = ".zip",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var withImages = Views.ChoiceDialog.Ask(
            "バックアップを書き出す",
            _usage is { ImageBytes: not null, ImageCount: not null } ? $"画像（{ImageUsageText}）も含めますか？" : "画像も含めますか？",
            "「画像も入れる」\n戻したときに取り直さずに済みますが、zipが大きくなります。\n\n"
            + "「画像は入れない」\nBOOTHの画像は、戻した後に少しずつ取り直します。自分で足した画像と改変の写真は入ります。",
            "画像も入れる",
            "画像は入れない");

        if (withImages == Views.ChoiceDialogResult.Cancel)
        {
            return;
        }

        await ExportBackupToAsync(dialog.FileName, withImages == Views.ChoiceDialogResult.First);
    }

    /// <summary>
    /// 選んだ場所へ書き出す（窓で聞き終えた後の本体。試験はここから呼ぶ）。
    ///
    /// **書き出しの間は保存が止まる**（束として食い違わないように書き込みの門を持つ。E8）。
    /// 前は帯も中止の口も無く、書き出し中に星を押すと、見た目はすぐ付くのに保存は終わるまで約65秒待たされた（公開前の点検 2026-10-01）。
    /// 保存先の移動と同じ帯を出し、どの画面からでも止められるようにする。止めても保存先には手を付けておらず、書きかけの zip も残さない
    /// </summary>
    internal async Task ExportBackupToAsync(string zipPath, bool withImages)
    {
        if (_main.StoreJob != StoreJobKind.None)
        {
            return;
        }

        // 保存先の窓と画像を含めるかの窓を出している間に、別の長い作業が始まり得る（帯は1本。始めない）
        using var stop = new CancellationTokenSource();
        var job = _main.BeginLongJob("バックアップを書き出しています", "書き出しが終わるまで、保存は待たされます。見ることはできます。", stop,
            "書き出しをやめます。zipは作りません。");
        if (job is null)
        {
            DataStatus = _main.LongJobBlockedNote;
            return;
        }

        _main.BeginStoreJob(StoreJobKind.Export, "バックアップを書き出しています…");

        var outcome = StoreJobOutcome.None;
        try
        {
            // 何件中何件目かを出す（E8）。前は「書き出しています…」だけで、進んでいるのか止まっているのか読めなかった
            var progress = new Progress<Core.Storage.BackupProgress>(report =>
            {
                var text = $"バックアップを書き出しています… {report.Done:N0}/{report.Total:N0}";
                _main.ReportStoreJob(text);
                _main.ReportLongJob(text, report.Done, report.Total);
            });

            var result = await _services.Commands.ExecuteAsync(
                new Core.Commands.UiCommand.ExportBackup(_services.Paths.Root, zipPath, withImages, progress),
                cancellationToken: stop.Token);

            // 成功したときだけ zip の場所を持たせる（知らせに「エクスプローラで開く」が出る）。失敗・中止では zip が無い
            outcome = result switch
            {
                Core.Commands.CommandResult.BackupExported { Result: var exported } => new StoreJobOutcome(
                    $"バックアップに {exported.Files:N0} ファイル（{Core.Models.DisplayText.Size(exported.Bytes)}）を書き出しました。"
                    + (exported.SkippedLocked > 0 ? $" 開けなかった {exported.SkippedLocked} ファイルは入れていません。" : string.Empty),
                    zipPath),
                Core.Commands.CommandResult.Failed failed => new StoreJobOutcome(failed.Message),
                _ => StoreJobOutcome.None,
            };
        }
        catch (OperationCanceledException)
        {
            outcome = new StoreJobOutcome("バックアップの書き出しを中止しました。zipは作っていません。");
        }
        finally
        {
            job.Dispose();
            _main.EndStoreJob(outcome);
        }
    }

    /// <summary>
    /// バックアップを**別の空の場所**へ展開し、次の起動からそこを使う（ユーザ判断）。
    /// 今の保存先に重ねない——混ざると、どちらが正しいか分からなくなる。
    /// 今のデータは元の場所に残るので、戻したのが間違いでも「場所を変える」で戻れる。
    /// </summary>
    private async Task RestoreBackupAsync()
    {
        // 戻し終えると開き直すので、選ばせる前に書きかけを片付けてもらう（ユーザ判断 2026-09-23）
        if (!await PrepareToRelocateAsync())
        {
            return;
        }

        var open = new Microsoft.Win32.OpenFileDialog
        {
            Title = "戻すバックアップを選ぶ",
            Filter = "zipファイル|*.zip",
        };

        if (open.ShowDialog() != true)
        {
            return;
        }

        if (!Core.Storage.BackupArchive.LooksLikeBackup(open.FileName))
        {
            Services.Notice.Show(
                "選んだzipには、このアプリの商品も設定も入っていません。\n\n"
                + "設定画面の「バックアップを書き出す」で作ったzipを選んでください。",
                "バックアップから戻す",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            return;
        }

        var chosen = PickFolder();
        var destination = chosen is null ? null : StoreLocation.RootFor(chosen);
        if (destination is null)
        {
            return;
        }

        await RestoreBackupIntoAsync(open.FileName, destination);
    }

    /// <summary>zip と戻す先を選んだ後の本体。試験はここから呼ぶ（「戻す」自体は環境変数で保存先を決めた試験では押せない）。</summary>
    internal async Task RestoreBackupIntoAsync(string zipPath, string destination)
    {
        // 前の引越し・戻すの途中で止まった写しかけは、空でない場所として断るだけにしない。何の写しかけかを言い、片付けられるようにする
        if (Core.Storage.UnfinishedCopy.IsAt(destination) && !await UnfinishedCopyPrompt.ResolveAsync(destination))
        {
            return;
        }

        if (!StoreLocation.IsEmpty(destination))
        {
            Services.Notice.Show(
                $"戻す先には既にファイルがあります。\n\n{destination}\n\n"
                + "別の空のフォルダを選んでください。",
                "この場所には戻せません",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            return;
        }

        await RestoreBackupToAsync(zipPath, destination);
    }

    /// <summary>
    /// 選んだ zip を選んだ空の場所へ戻す（窓で聞き終えた後の本体）。試験は失敗する道だけをここから呼ぶ
    /// （戻せると保存先の場所を書き換えて開き直すので、試験からは成功させない）。
    ///
    /// **戻す間も保存は止まる**（書き込みの門を持ち、戻し終えたら開き直すまで放さない）。前は帯が無く、
    /// 設定の画面の1行にしか進み具合が出なかった（ユーザ判断 2026-10-01）。書き出しと同じ帯を出し、「中止」も付ける
    /// （ユーザ判断 2026-10-02）。止めた・失敗したときは Core が戻す先へ展開した物を消すので、戻す先は空に戻り、
    /// 保存先の場所は書き換えず、書き込みの門も開く（門を閉じたまま返すのは成功のときだけ）
    /// </summary>
    internal async Task RestoreBackupToAsync(string zipPath, string destination)
    {
        using var stop = new CancellationTokenSource();
        var job = _main.BeginLongJob("バックアップから戻しています", "戻し終えるまで、保存は待たされます。終わったら開き直します。", stop,
            "戻すのをやめます。保存先は今のままです。");
        if (job is null)
        {
            // 押せなくしてあるが、zip と場所を選ぶ窓を出している間に別の作業が始まり得る
            DataStatus = _main.LongJobBlockedNote;
            return;
        }

        // 状態は主画面に持たせる（画面を移って戻っても、進み具合と押せない状態を失わない。公開前の点検 2026-10-01）
        _main.BeginStoreJob(StoreJobKind.Restore, "バックアップから戻しています…");
        var outcome = string.Empty;
        try
        {
            var progress = new Progress<Core.Storage.BackupProgress>(report =>
            {
                var text = $"バックアップから戻しています… {report.Done:N0}/{report.Total:N0}";
                _main.ReportStoreJob(text);
                _main.ReportLongJob(text, report.Done, report.Total);
            });

            var result = await _services.Commands.ExecuteAsync(
                new Core.Commands.UiCommand.RestoreBackup(zipPath, destination, progress),
                cancellationToken: stop.Token);

            if (result is Core.Commands.CommandResult.Failed failed)
            {
                outcome = failed.Message;
                return;
            }

            // 場所の書き換えは戻す命令の中で済ませている（書けなければ展開した物ごと取り消して上の失敗で返る）
            var files = (result as Core.Commands.CommandResult.BackupRestored)?.Files ?? 0;
            job.Dispose();
            _main.EndStoreJob(string.Empty);
            RestartIntoNewRoot(
                $"バックアップの {files:N0} ファイルを「{destination}」に戻しました。\n\n"
                + $"今までのデータは「{_services.Paths.Root}」に残っています。\n\n"
                + "戻した場所で開き直します。",
                "バックアップから戻しました");
        }
        catch (OperationCanceledException)
        {
            outcome = "バックアップから戻すのを中止しました。戻す先は空のままです。";
        }
        finally
        {
            job.Dispose();

            // 戻せたときは上で閉じてある（開き直しの窓が返事）。失敗・例外のときだけここで閉じる
            if (_main.StoreJob == StoreJobKind.Restore)
            {
                _main.EndStoreJob(outcome);
            }
        }
    }

    /// <summary>再起動して初めて効くので、そこまで案内する。</summary>
    public string? PendingRoot { get; private set; }

    public bool HasPendingRoot => PendingRoot is not null;

    public string RootNotice { get; private set; } = string.Empty;

    /// <summary>
    /// 次の起動で開く場所を覚える（運ばずに場所だけ変えるとき）。書けなければ窓で知らせて false。
    /// 前は投げっぱなしで、書けない場所だと何も言わずに止まり、「次の起動から使います」とも出なかった（2026-10-06）。
    /// 何も書けていないので、保存先は今のまま
    /// </summary>
    internal bool TryRememberRoot(string root)
    {
        try
        {
            StoreLocation.Save(root);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Core.Diagnostics.AppLog.Error("保存先の場所を覚える", exception);
            Services.Notice.Show(
                $"新しい保存先の場所を記録できませんでした。\n\n{Core.Services.FailureText.Cause(exception)}\n\n保存先は今のままです。",
                "保存先を変えられませんでした",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
            return false;
        }
    }

    private void RaiseRootChanged()
    {
        OnPropertyChanged(nameof(PendingRoot));
        OnPropertyChanged(nameof(HasPendingRoot));
        OnPropertyChanged(nameof(RootNotice));
    }

    private static string? PickFolder(string title = "データの保存先を選ぶ")
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = title,
            Multiselect = false,
        };

        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    /// <summary>
    /// 開き直して、次の保存先で動かす（保存先の「今すぐ再起動」と、運び終えた後の開き直しの1か所）。
    /// 開き直せなくても閉じる：選んだ保存先は次の起動から効くので、閉じて手で開いてもらえば足りる。
    /// 運んだ後は古い場所で続けると書いた物が消える。前は「今すぐ再起動」だけ、開き直せないと黙って何もしなかった
    /// </summary>
    private static void Relaunch(string title)
    {
        if (!Services.Shell.StartSelf())
        {
            Services.Notice.Show(
                "自動で開き直せませんでした。アプリを閉じます。もう一度開いてください。",
                title,
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
        }

        System.Windows.Application.Current.Shutdown();
    }

    private void Restart() => Relaunch("今すぐ再起動");

    /// <summary>
    /// 保存先を運ぶ前の片付け。運び終えると開き直すので（ユーザ判断 2026-09-23）、
    /// **保存していない編集の入力は開き直しで消える**——黙って捨てず、先に保存してもらう。
    /// 0.8秒待ちの自動保存（メモ）は、門が開いた後に古い保存先へ書かれないよう、運ぶ前に書き出す。
    /// </summary>
    private async Task<bool> PrepareToRelocateAsync()
    {
        if (_main.Drafts.HasAny)
        {
            Services.Notice.Show(
                $"編集途中の商品（{_main.Drafts.Count} 件）に、保存していない入力があります。\n\n"
                + "移動が終わるとアプリを開き直すので、その入力は消えてしまいます。"
                + "編集画面で保存してから、もう一度選んでください。",
                "先に編集を保存してください",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            return false;
        }

        await _main.FlushPendingWritesAsync();
        return true;
    }

    /// <summary>
    /// 運び終えたら、その場で新しい保存先で開き直す（ユーザ判断 2026-09-23）。
    ///
    /// 前は開き直しを任せていたので、それまでの保存は**古い保存先**へ行き、次の起動で新しい場所を読むと消えていた
    /// （引越しなら、消したはずの元のフォルダを作り直してもいた）。
    /// 書き込みの門は、運ぶ命令が済んだときに**閉じたまま**返してくる（<c>StoreHold.KeepClosedUntilRestart</c>）。
    /// 知らせを読んでいる間に裏の作業が古い場所へ書かないようにするためで、待たされた書き込みはプロセスと一緒に終わる。
    /// 前はここで閉じ直していたが、命令が一度開けた隙間に待っていた書き込みが古い保存先へ流れていた。
    /// **ここで門を取り直さない**（閉じたままの門は開かないので、永久に待つ）。
    /// </summary>
    private void RestartIntoNewRoot(string message, string title)
    {
        _main.BeginRelocationRestart();

        Services.Notice.Show(
            message,
            title,
            System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Information);

        Relaunch(title);
    }

    /// <summary>
    /// 保存先をエクスプローラで開く。開き方はアプリで1つ（<see cref="Services.Shell"/>・ui-rules.md）。
    /// 保存先が無いときに親を開くと別の場所を保存先と見誤るので、在るときだけ開く
    /// </summary>
    private async Task OpenRootAsync()
    {
        if (!await Services.Shell.TryRevealExactAsync(RootPath))
        {
            DataStatus = "フォルダを開けませんでした。";
        }
    }

}

using System.Collections.ObjectModel;
using System.IO;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Resolution;
using Chmonos.Core.Scanning;
using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

/// <summary>未確定画面：チェックした物（選んだ物）。選んでいる間は、今の対象がチェックした全部になる（ResolveViewModel.Target.cs）</summary>
public sealed partial class ResolveViewModel
{
    public int CheckedCount => Files.Count(row => row.IsSelected);

    public bool HasChecked => CheckedCount > 0;

    private List<UnresolvedRow> CheckedRows => Files.Where(row => row.IsSelected).ToList();

    private bool _batchingChecks;

    /// <summary>
    /// まとめて選ぶ・外す間は1行ごとに知らせず、最後に1回だけ知らせる（外部の点検 2026-10-07。検索などと同じ）。
    /// 1行ごとに知らせると、そのたびに名前の下書きのために全行をたどり、選んだ一覧も作り直すので、
    /// 2万行を全部選ぶと約4億回になり、その間ずっと画面が止まっていた
    /// </summary>
    private void ChangeChecksTogether(Action change)
    {
        _batchingChecks = true;
        try
        {
            change();
        }
        finally
        {
            _batchingChecks = false;
            OnCheckedChanged();
        }
    }

    private void OnCheckedChanged()
    {
        if (_batchingChecks)
        {
            return;
        }

        OnPropertyChanged(nameof(CheckedCount));
        OnPropertyChanged(nameof(HasChecked));
        RefreshGroupChecks();
        OnPropertyChanged(nameof(LocalIdPreview));
        OnPropertyChanged(nameof(AssignOutcomeText));

        // 名前は人が書き換えていなければ、選んだ物に合わせて下書きし直す（書いた名前は消さない）
        if (LocalNameInput == _localNameDraft)
        {
            ResetLocalNameDraft();
        }

        RaiseTargetChanged();
        RelayCommand.RaiseCanExecuteChanged();
    }

    /// <summary>押した人が下書きから書き換えたかを見分けるため、最後に入れた下書きを覚えておく。</summary>
    private string _localNameDraft = string.Empty;

    private void ResetLocalNameDraft()
    {
        _localNameDraft = LocalNameDraft();
        LocalNameInput = _localNameDraft;
    }

    /// <summary>
    /// 名前の下書き。1件のときは元zipが分かればその名前、無ければファイル名（中の1ファイルの名前 cloth.psd などより商品名に近い）。
    /// 選んでいるときは1件目に同じ決まりを当てる。ただし zip が無いフォルダの束だけを選んでいれば、そのフォルダの名前
    /// （展開したフォルダの名前が商品名で、中のファイルの名前は texture.png などになりやすい）
    /// </summary>
    private string LocalNameDraft()
    {
        var checkedRows = Files.Where(row => row.IsSelected).ToList();
        if (checkedRows.Count == 0)
        {
            return Selected is null ? string.Empty : NameDraftOf(Selected);
        }

        var first = checkedRows[0];
        if (first.IsArchiveContent
            && checkedRows.All(row => string.Equals(row.GroupKey, first.GroupKey, StringComparison.OrdinalIgnoreCase)))
        {
            return Chmonos.Core.Resolution.FileNameQuery.ToNameDraft(Path.GetFileName(first.GroupKey));
        }

        return NameDraftOf(first);
    }

    private static string NameDraftOf(UnresolvedRow row)
        => Chmonos.Core.Resolution.FileNameQuery.ToNameDraft(row.Origin?.ArchiveName ?? row.FileName);

    private string? _activeGroup;

    /// <summary>
    /// まとめて扱っている元zipの束。null なら選んだ1件だけを扱う。
    /// 確定・「管理対象から除外する」がこの束の全件に効く。元zipが単位の基本で、
    /// 1件ずつ扱いたいときは束を開いて行を選ぶ（行を選ぶと束は外れる）。
    /// </summary>
    public string? ActiveGroup
    {
        get => _activeGroup;
        private set
        {
            if (SetField(ref _activeGroup, value))
            {
                OnPropertyChanged(nameof(HasActiveGroup));
                OnPropertyChanged(nameof(AssignOutcomeText));
                RaiseTargetChanged();
                RelayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasActiveGroup => ActiveGroup is not null;

    /// <summary>選んでいないときの対象。束を立てていればその全件、でなければ選んだ1件。</summary>
    private IReadOnlyList<UnresolvedRow> ActiveRows => ActiveGroup is { } key
        ? Files.Where(row => string.Equals(row.GroupKey, key, StringComparison.OrdinalIgnoreCase)).ToList()
        : Selected is null ? [] : [Selected];

    private void SelectGroup(object? parameter)
    {
        if (parameter is not string key)
        {
            return;
        }

        var first = Files.FirstOrDefault(row =>
            row.HasOrigin && string.Equals(row.GroupKey, key, StringComparison.OrdinalIgnoreCase));
        if (first is null)
        {
            return;
        }

        // 行を選ぶと束は外れるので、先に代表の行を選んでから束を立てる。
        // 代表の行は手掛かりの表示と検索の対象に使う（検索は元zipの名前で引くので、どの行でも同じ）。
        // 「このファイルだけ」は同じ束の中で保つので、束を選んだときは下ろしてから選ぶ（選んでいる行が代表と同じでも下ろす）
        DropSingleFile();
        Selected = first;
        ActiveGroup = key;
        ApplyZipUnit();
    }

    /// <summary>
    /// 束の見出し（三角の右の文字の所）を押したとき：束を対象にする（2026-12-11・設計 B）。
    /// zipの中身の束は束を立て、フォルダの束は見えている先頭の行を選ぶ（どちらも右の帯が「zipの中身 n 件」「フォルダの n 件」になる）。
    /// 前（ユーザ判断 2026-11-18）は、元のzipが一覧にあればzipの行へ選び替えていた。「元zipで登録」は右の帯に1本化したので、ここでは選び替えない。
    /// 束を開くのは画面の側
    /// </summary>
    /// <param name="parameter">束の鍵（<see cref="UnresolvedRow.GroupKey"/>）。</param>
    private void ActivateGroup(object? parameter)
    {
        if (parameter is not string key
            || Files.FirstOrDefault(row => MatchesFilter(row) && string.Equals(row.GroupKey, key, StringComparison.OrdinalIgnoreCase)) is not { } first)
        {
            return;
        }

        if (first.HasOrigin)
        {
            SelectGroup(key);
            return;
        }

        DropSingleFile();
        Selected = first;
    }

    /// <summary>見えている行だけを選ぶ。探して絞っているときに、見えない行までまとめて外したり確定したりしないため。</summary>
    private void SelectAll() => ChangeChecksTogether(() =>
    {
        foreach (var row in Files.Where(MatchesFilter))
        {
            row.IsSelected = true;
        }
    });

    private void ClearChecks() => ChangeChecksTogether(() =>
    {
        foreach (var row in Files.Where(row => row.IsSelected).ToList())
        {
            row.IsSelected = false;
        }
    });

    /// <summary>決めた行をまとめて管理対象から除外する。外す前に件数と名前を見せて聞く。外したら true。</summary>
    /// <param name="lead">確認の窓の頭に置く、なぜ外すのかの一文（無ければ出さない）。</param>
    private async Task<bool> ExcludeRowsAsync(List<UnresolvedRow> targets, string title, string? lead = null, bool confirm = true)
    {
        if (targets.Count == 0)
        {
            return false;
        }

        var sample = string.Join("\n", targets.Take(8).Select(row => $"・{row.FileName}"));
        if (targets.Count > 8)
        {
            sample += $"\n…ほか {targets.Count - 8} 件";
        }

        var answer = !confirm ? System.Windows.MessageBoxResult.OK : Services.Notice.Show(
            (lead is null ? string.Empty : lead + "\n\n")
            + $"{targets.Count} 件を管理対象から除外します。\n\n{sample}\n\n"
            + "ファイル自体は消しません。この画面の「除外の解除…」からも戻せます。",
            title,
            System.Windows.MessageBoxButton.OKCancel,
            System.Windows.MessageBoxImage.Question,
            System.Windows.MessageBoxResult.Cancel);

        if (answer != System.Windows.MessageBoxResult.OK)
        {
            return false;
        }

        IsBusy = true;
        try
        {
            var excluded = await _services.Commands.ExecuteAsync(
                new UiCommand.ExcludeFiles([.. targets.Select(row => row.File)], ExcludeSources.ResolveBulkText));

            RemoveRows(targets);
            RememberExcluded(targets, excluded);
            RefreshExcludedCountAsync().Forget();
            ListNoticeText = $"{targets.Count} 件を管理対象から除外しました。";
            return true;
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasStatus));
        }
    }

    // ---- Esc で選択を解除（ユーザ指示 2026-09-20・M6。解除はボタンだけで、位置も画面ごとに違った） ----

    bool ISelectionScreen.HasSelection => HasChecked;

    void ISelectionScreen.ClearSelection() => ClearChecks();
}

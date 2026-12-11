using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using Chmonos.App.Services;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

/// <summary>改変の画面：左の一覧を組む（技術的負債 4-1：画面のクラスを関心ごとのファイルに分けた。中身は変えていない）</summary>
public sealed partial class ModificationHubViewModel
{
    // ---- 左の一覧を組む ----

    private void Rebuild()
    {
        Groups.Clear();

        if (!_isLoading)
        {
            var query = Query.Trim();
            switch (Level)
            {
                case ModificationHubLevel.Project:
                    BuildProjects(query);
                    break;
                case ModificationHubLevel.Avatar:
                    BuildAvatars(query);
                    break;
                default:
                    BuildModifications(query);
                    break;
            }
        }

        // 画面に並べるのは平らな行（ModificationHubLines）。行を作り直したので、前の行は捨てて丸ごと入れ替える
        _lineBuilder.Reset();
        foreach (var expandable in Expandables())
        {
            expandable.PropertyChanged += OnExpandedChanged;
        }

        Lines.ReplaceAll(_lineBuilder.Build(Groups));
        RelayCommand.RaiseCanExecuteChanged();
        ApplyNotice();
        ApplyShown();

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(HasBehindModifications));
        OnPropertyChanged(nameof(OnlyBehindText));
    }

    /// <summary>「新しい版が出たものだけ」の間は、新しい版が出た改変だけに絞る。</summary>
    private IReadOnlyList<ModificationRecord> Behind(IReadOnlyList<ModificationRecord> records)
        => OnlyBehind ? records.Where(IsBehind).ToList() : records;

    /// <summary>まとめて開け閉めしている間。1行ごとに平らな行を組み直さず、終わってから1回だけ組む。</summary>
    private bool _expandingAll;

    /// <summary>
    /// 「閉じる」（旧「すべて畳む」。ユーザ指示 2026-11-03・言い方は 2026-12-11）：見出しも改変の中身も閉じる。開いたときは見出しが全部開いていて、
    /// 改変が多いと目当ての見出しを探すのに流す量が多かった。
    /// </summary>
    public RelayCommand CollapseAllCommand => _collapseAllCommand ??= new RelayCommand(() => SetAllExpanded(Expandables().ToList(), false));

    /// <summary>
    /// 「広げる」（旧「すべて広げる」）：押すたびに1段ずつ広げる（ユーザ指示 2026-11-03）。畳んでいる中で一番浅い段を全部広げるので、
    /// 1回目は見出し（改変の見方では改変）、2回目で改変の中身（使ったもの）まで広がる。
    /// 1回で全部広げると一覧が使ったものの数だけ伸びて見出しを追えないが、見出しだけで止めると中身まで見る手段が1つずつ押すしかなかった。
    /// 全部広がっていれば押せない
    /// </summary>
    public RelayCommand ExpandAllCommand => _expandAllCommand ??= new RelayCommand(
        () =>
        {
            if (NextLevelToExpand() is { } targets)
            {
                SetAllExpanded(targets, true);
            }
        },
        () => NextLevelToExpand() is not null);

    /// <summary>押せないときの理由（吹き出し）。</summary>
    public string ExpandAllDisabledReason => "広げる所はもうありません。";

    /// <summary>
    /// 畳んでいる中で一番浅い段の行。上の段が畳んであれば、その中の段は見えていないので、上の段だけを広げる。
    /// 中身の無い行（畳む印の無い行）は数えない。無ければ null
    /// </summary>
    private IReadOnlyList<HubExpandable>? NextLevelToExpand()
    {
        var top = Groups.OfType<HubExpandable>().Where(row => row.HasGlyph).ToList();
        var closedTop = top.Where(row => !row.IsExpanded).ToList();
        if (closedTop.Count > 0)
        {
            return closedTop;
        }

        var closedInner = top
            .SelectMany(row => row switch
            {
                HubProjectGroup project => project.Modifications,
                HubAvatarGroup avatar => avatar.Modifications,
                _ => [],
            })
            .Where(row => row.HasGlyph && !row.IsExpanded)
            .Cast<HubExpandable>()
            .ToList();
        return closedInner.Count > 0 ? closedInner : null;
    }

    private RelayCommand? _collapseAllCommand;
    private RelayCommand? _expandAllCommand;

    private void SetAllExpanded(IReadOnlyList<HubExpandable> targets, bool expanded)
    {
        _expandingAll = true;
        try
        {
            foreach (var target in targets)
            {
                target.IsExpanded = expanded;
            }
        }
        finally
        {
            _expandingAll = false;
        }

        CollectionSync.Apply(Lines, _lineBuilder.Build(Groups));
        RelayCommand.RaiseCanExecuteChanged();
        ApplyNotice();
    }

    /// <summary>開く・畳むで、平らな行を出し入れする（見えている行の部品は使い回す）。</summary>
    private void OnExpandedChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HubExpandable.IsExpanded) && !_expandingAll)
        {
            CollectionSync.Apply(Lines, _lineBuilder.Build(Groups));

            // 「広げる」を押せるかが変わる（1つずつ押して全部広げたとき）
            RelayCommand.RaiseCanExecuteChanged();
            ApplyNotice();
        }
    }

    /// <summary>左の一覧の、開け閉めできる行（見出しと改変）。</summary>
    private IEnumerable<HubExpandable> Expandables()
    {
        foreach (var entry in Groups)
        {
            switch (entry)
            {
                case HubProjectGroup project:
                    yield return project;
                    foreach (var mod in project.Modifications)
                    {
                        yield return mod;
                    }

                    break;
                case HubAvatarGroup avatar:
                    yield return avatar;
                    foreach (var mod in avatar.Modifications)
                    {
                        yield return mod;
                    }

                    break;
                case HubModificationRow mod:
                    yield return mod;
                    break;
            }
        }
    }

    /// <summary>
    /// プロジェクトの見方。**改変の無いプロジェクトも出す**（この見方はランチャーも兼ねる）。
    /// 並びは Hub・VCC の一覧と同じ（開いているもの、次に新しく触ったもの）。
    /// </summary>
    private void BuildProjects(string query)
    {
        foreach (var candidate in _projects)
        {
            var records = Behind(RecordsOf(candidate.Path));
            var nameHit = query.Length == 0 || Hit(candidate.Name, query);
            var shown = nameHit ? records : records.Where(record => RecordHit(record, query)).ToList();
            if ((!nameHit || OnlyBehind) && shown.Count == 0)
            {
                continue;
            }

            Groups.Add(new HubProjectGroup($"project:{candidate.Path}", openByDefault: true, forceOpen: query.Length > 0)
            {
                Candidate = candidate,
                Modifications = shown.Select(record => ModRow(record, ModificationHubLevel.Project, query.Length > 0)).ToList(),
            });
        }

        // 紐付けていない改変も、この見方から辿れるようにする（見方を変えないと見つからない改変を作らない）
        var unlinked = _records
            .Where(record => !record.HasUnityProject && (query.Length == 0 || RecordHit(record, query)) && (!OnlyBehind || IsBehind(record)))
            .OrderByDescending(record => record.UpdatedAt)
            .ToList();
        if (unlinked.Count > 0)
        {
            Groups.Add(new HubProjectGroup("project:(none)", openByDefault: true, forceOpen: query.Length > 0)
            {
                Modifications = unlinked.Select(record => ModRow(record, ModificationHubLevel.Project, query.Length > 0)).ToList(),
            });
        }
    }

    /// <summary>
    /// アバターの見方。出すのは**所有しているアバターと、改変のあるアバター**。
    /// 対応表記で見かけただけのアバターまで出すと、改変を探す一覧が数百行になる（それはアバターの管理の役）。
    /// </summary>
    private void BuildAvatars(string query)
    {
        var byAvatar = _records
            .GroupBy(record => record.AvatarItemId, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<ModificationRecord>)group.OrderByDescending(record => record.UpdatedAt).ToList(),
                StringComparer.Ordinal);

        var ids = _avatars.Values
            .Where(summary => summary.IsOwned && summary.Entry.AvatarOverride != false)
            .Select(summary => summary.Entry.ItemId)
            .Concat(byAvatar.Keys)
            .Distinct(StringComparer.Ordinal)
            .Select(id => (Id: id, Records: byAvatar.GetValueOrDefault(id) ?? []))
            // 改変のあるアバターを先に、最近触った改変のあるものから
            .OrderByDescending(entry => entry.Records.Count > 0)
            .ThenByDescending(entry => entry.Records.FirstOrDefault()?.UpdatedAt ?? DateTimeOffset.MinValue)
            .ThenBy(entry => AvatarNameOf(entry.Id), StringComparer.CurrentCulture);

        foreach (var (id, all) in ids)
        {
            var records = Behind(all);
            var nameHit = query.Length == 0 || AvatarHit(id, query);
            var shown = nameHit ? records : records.Where(record => RecordHit(record, query)).ToList();
            if ((!nameHit || OnlyBehind) && shown.Count == 0)
            {
                continue;
            }

            Groups.Add(new HubAvatarGroup($"avatar:{id}", openByDefault: true, forceOpen: query.Length > 0)
            {
                AvatarItemId = id,
                Title = AvatarNameOf(id),
                IsOwned = _avatars.TryGetValue(id, out var summary) && summary.IsOwned,
                IconPath = AvatarIconPath(id),
                Thumbnails = _thumbnails,
                Modifications = shown.Select(record => ModRow(record, ModificationHubLevel.Avatar, query.Length > 0)).ToList(),
            });
        }
    }

    /// <summary>改変の見方。新しく触ったものから。改変そのものが見出しなので、使ったものを開いて出す。</summary>
    private void BuildModifications(string query)
    {
        foreach (var record in Behind(_records).OrderByDescending(record => record.UpdatedAt))
        {
            if (query.Length > 0
                && !RecordHit(record, query)
                && !Hit(AvatarNameOf(record.AvatarItemId), query)
                && !Hit(Core.Models.DisplayText.FolderName(record.UnityProject), query))
            {
                continue;
            }

            Groups.Add(ModRow(record, ModificationHubLevel.Modification, forceOpen: false));
        }
    }

    /// <summary>
    /// 改変の行。プロジェクト・アバターの見方の中では畳んで出す（見出しの下が長くなりすぎないように）。
    /// 改変の見方では改変そのものが見出しなので開いて出す。
    /// </summary>
    private ModificationRowBuilder Rows => new(_services, _thumbnails, _items, _thumbnailPaths);

    private HubModificationRow ModRow(ModificationRecord record, ModificationHubLevel level, bool forceOpen)
        => Rows.Build(record, $"mod:{level}:{record.Id}", openByDefault: level == ModificationHubLevel.Modification,
            AvatarNameOf(record.AvatarItemId), showsAvatar: level != ModificationHubLevel.Avatar, showsProject: level != ModificationHubLevel.Project);

    private HubMemberRow MemberRow(ModificationRecord record, ModificationMember member, int index)
        => Rows.Member(record, member, index);

    private IReadOnlyList<ModificationRecord> RecordsOf(string projectPath) => _records
        .Where(record => ModificationService.SamePath(record.UnityProject, projectPath))
        .OrderByDescending(record => record.UpdatedAt)
        .ToList();

    /// <summary>改変そのものを引ける語。名前とメモ（ユーザ指示 2026-11-18：メモも探す）。</summary>
    private static bool RecordHit(ModificationRecord record, string query)
        => Hit(record.Name, query) || Hit(record.Memo, query);

    private static bool Hit(string? text, string query)
        => !string.IsNullOrEmpty(text) && Compare.IndexOf(text, query, Loose) >= 0;

    /// <summary>
    /// アバターを引ける語。表示名・BOOTHの正式名・別名・商品ID（アバターの管理と同じ）。
    /// 別名は人が消していない物だけ（ユーザ判断 2026-11-18：消した呼び方は探す欄でも使わない。`AvatarAliasList.LiveTexts`）
    /// </summary>
    private bool AvatarHit(string id, string query)
    {
        if (Hit(AvatarNameOf(id), query) || id.Contains(query, StringComparison.Ordinal))
        {
            return true;
        }

        return _avatars.TryGetValue(id, out var summary)
            && (Hit(summary.Entry.BoothName, query) || summary.Entry.Aliases.LiveTexts().Any(alias => Hit(alias, query)));
    }

    private string AvatarNameOf(string id)
    {
        if (_avatars.TryGetValue(id, out var summary))
        {
            if (!string.IsNullOrWhiteSpace(summary.Name))
            {
                return summary.Name;
            }

            return summary.Entry.DisplayName ?? summary.Entry.BoothName ?? id;
        }

        return _items.TryGetValue(id, out var item) ? item.DisplayName : id;
    }

    private string? AvatarIconPath(string id) => Rows.AvatarIconPath(id);
}

using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 検索の表示順のうち、拡張データ（ほかのソフトが記録した欄）で並べる項目（ユーザ指示）。
/// 出すのは <c>search</c> を付けた欄だけ（ほかの欄の値はメモリに無い）。欄は起動の裏で読むので、読み終えた時・宣言が変わった時に組み直す
/// </summary>
public sealed partial class SearchViewModel
{
    /// <summary>ソフトの名前の順・欄は宣言の順（「＋ 条件を追加」の「プラグイン」と同じ並び）。</summary>
    private List<SortField> ExtensionSortFields()
    {
        var view = _services.Store.Extensions.SearchIndex.Current;
        return view.Namespaces
            .Select(pair => (Namespace: pair.Key, Software: view.Labels.GetValueOrDefault(pair.Key) ?? pair.Key, Fields: pair.Value.Values))
            .OrderBy(group => group.Software, StringComparer.CurrentCulture)
            .SelectMany(group => group.Fields
                .Where(field => field is { Values: not null, Field.Search: true } && ItemOrder.IsSortable(field.Field.Type))
                .OrderBy(field => field.Order)
                .Select(field => ExtensionSortField(group.Namespace, group.Software, field.Field)))
            .ToList();
    }

    private static SortField ExtensionSortField(string ns, string software, ExtensionField field)
    {
        var label = field.Label.Trim() is { Length: > 0 } text ? text : field.Key;

        // 履歴と保存した検索はこの言い方から順を戻すので、ソフトの名前も入れて別のソフトの同じ名前の欄と分ける
        var full = $"{software}：{label}";
        var (descending, ascending, joint) = field.Type switch
        {
            ExtensionFieldTypes.Date => ("新しい順", "古い順", "が"),
            ExtensionFieldTypes.Choice => ("逆順", "選択肢の順", "が"),
            ExtensionFieldTypes.Bool => ("「はい」が先", "「いいえ」が先", "は"),
            ExtensionFieldTypes.Text => ("降順", "昇順", "の"),
            _ => ("大きい順", "小さい順", "が"),
        };
        return new SortField
        {
            Label = label,
            Kind = SortKind.Extension,
            ExtensionField = ExtensionCondition.Reference(ns, field.Key),
            Software = software,
            DescendingLabel = descending,
            AscendingLabel = ascending,
            DefaultDescending = field.Type is not (ExtensionFieldTypes.Choice or ExtensionFieldTypes.Text),
            FullLabel = isDescending => $"{full} {joint}{(isDescending ? descending : ascending)}",
        };
    }

    /// <summary>「プラグイン ▸ ソフト ▸ 欄」。並べられる欄が無ければ出さない（ソフトをつないでいない人のメニューを長くしない）。</summary>
    private SortMenuEntry? ExtensionSortMenu()
    {
        var softwares = SortFields
            .Where(field => field.Kind == SortKind.Extension)
            .GroupBy(field => ExtensionCondition.ParseReference(field.ExtensionField)!.Value.Namespace)
            .Select(group =>
            {
                var children = group.Select(field => SortMenuLeaf(field, $"SearchSortField.Extension.{field.ExtensionField}")).ToList();
                return new SortMenuEntry
                {
                    Label = group.First().Software!,
                    Children = children,
                    IsChecked = children.Any(child => child.IsChecked),
                    AutomationId = $"SearchSortField.Extension.{group.Key}",
                };
            })
            .ToList();
        return softwares.Count == 0 ? null : new SortMenuEntry
        {
            Label = SearchModuleCatalog.OtherSoftware,
            IsParent = true,
            Children = softwares,
            IsChecked = softwares.Any(software => software.IsChecked),
            AutomationId = "SearchSortField.Extensions",
        };
    }

    /// <summary>欄の姿が変わった時に、拡張データの項目だけを組み直す。</summary>
    private void RefreshExtensionSortFields()
    {
        // 項目をまだ組んでいない（読み込みの前）なら、組む時に今の欄を読む
        if (SortFields.Count == 0)
        {
            return;
        }

        for (var index = SortFields.Count - 1; index >= 0; index--)
        {
            if (SortFields[index].Kind == SortKind.Extension)
            {
                SortFields.RemoveAt(index);
            }
        }

        foreach (var field in ExtensionSortFields())
        {
            SortFields.Add(field);
        }

        if (_sort.Kind == SortKind.Extension)
        {
            RelinkSort();
        }
        else
        {
            RefreshSortMenu();
        }
    }

    /// <summary>
    /// 今の順を、組み直した項目へ繋ぎ直す。無くなっていれば既定へ戻す（向きも。消した属性の「高い順」を引き継ぐと「BOOTHの逆順」になる）。
    /// **拡張データの宣言を読み終える前は、欄が無いのか未だ読んでいないのか分からない**ので戻さない（戻すと、覚えていた順を起動のたびに既定で上書きする）
    /// </summary>
    private void RelinkSort()
    {
        if (SortFields.FirstOrDefault(field => field.IsSameAs(_sort)) is { } same)
        {
            SetSort(same, _sort.Descending);
        }
        else if (_sort is { Kind: SortKind.Extension, ExtensionField: { } reference } && !_services.Store.Extensions.SearchIndex.Current.IsReady)
        {
            SetSort(
                new SortField
                {
                    Label = SearchModuleCatalog.OtherSoftware,
                    Kind = SortKind.Extension,
                    ExtensionField = reference,
                    DescendingLabel = "降順",
                    AscendingLabel = "昇順",
                    FullLabel = _ => SearchModuleCatalog.OtherSoftware,
                },
                _sort.Descending);
        }
        else
        {
            SetSort(SortFields.First(field => field.Kind == DefaultSort.Kind), DefaultSort.Descending);
        }
    }
}

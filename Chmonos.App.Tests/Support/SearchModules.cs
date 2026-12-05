using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests.Support;

/// <summary>
/// 検索の条件を足す手助け。多くの試験のクラスが使うので Support に置く
/// （試験は頭文字で3つのプロジェクトに分けて走らせる。試験のクラスに置くと、別のプロジェクトのクラスから見えない。Chmonos.App.Tests.csproj）。
/// </summary>
internal static class SearchModules
{
    /// <summary>「＋ 条件を追加」から足す（人が押すのと同じ口）。</summary>
    public static SearchModule Add(SearchViewModel search, SearchModuleKind kind)
    {
        var before = search.Modules.ToList();
        search.ModuleMenu.SelectMany(heading => Lines(heading.Entries, null)).Select(line => line.Entry)
            .First(entry => entry.Kind == kind).AddCommand.Execute(null);
        return search.Modules.Except(before).Single();
    }

    /// <summary>
    /// 見出しの下の押せる行を、段を辿って並びの順に返す。もう1段開く行（プラグインのソフト）の下の行は「ソフトの名前：欄の名前」と、
    /// 平らに並べた時のメニューの字と同じ名前にする（どちらの並べ方でも同じ名前で引けるように）
    /// </summary>
    public static List<(string Label, SearchModuleMenuEntry Entry)> Lines(SearchViewModel search, string heading)
        => search.ModuleMenu.Where(one => one.Title == heading).SelectMany(one => Lines(one.Entries, null)).ToList();

    private static IEnumerable<(string Label, SearchModuleMenuEntry Entry)> Lines(IEnumerable<object> entries, string? prefix)
    {
        foreach (var entry in entries)
        {
            switch (entry)
            {
                case SearchModuleMenuEntry line:
                    yield return (prefix is null ? line.Label : $"{prefix}：{line.Label}", line);
                    break;
                case SearchModuleMenuSubmenu submenu:
                    foreach (var inner in Lines(submenu.Entries, submenu.Label))
                    {
                        yield return inner;
                    }

                    break;
            }
        }
    }
}

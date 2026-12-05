using Chmonos.Core.Models;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 「条件を追加」の見出しの中の、もう1段開く行（見出し「プラグイン」の下のソフト1つ。docs/spec/local-api-extensions-search.md「検索の条件」）。
/// 押して足す行（<see cref="SearchModuleMenuEntry"/>）とは型を分ける：足す行は押せない時に灰色になり（Command が実行できない MenuItem は
/// 下の段も開かない）、試験の手助けは種類で足す行を探すので、ここが拾われると何も足さない。
/// <paramref name="Entries"/> は欄とまとまりの <see cref="SearchModuleMenuEntry"/> が宣言の順に並ぶ。
/// </summary>
public sealed record SearchModuleMenuSubmenu(string Label, IReadOnlyList<object> Entries)
{
    /// <summary>メニューの項目の ID（下の欄の行と同じ「SearchAddModule.Extension」。ソフトの名前は読み上げの名前で分かる）。</summary>
    public SearchModuleKind Kind => SearchModuleKind.Extension;

    /// <summary>吹き出しは出さない（下の段がすぐ開き、欄の行の吹き出しが同じ事を言う）。</summary>
    public string? Hint => null;

    /// <summary>押して足す物は無い（下の段を開くだけ）。</summary>
    public System.Windows.Input.ICommand? AddCommand => null;

    /// <summary>区切り線ではない（同じ一覧の項目と束縛の名前を揃える）。</summary>
    public bool IsSeparator => false;
}

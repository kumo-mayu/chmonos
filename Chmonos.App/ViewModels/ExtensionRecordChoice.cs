using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 「表示するもの」の三択（記録のある商品のみ・記録の無い商品のみ・両方）。条件「プラグインの情報」（単独の欄・group）で始め、
/// 対応アバター（`ListModule`）と最近（`RecentModule`）も同じ三択にそろえた（ユーザ判断 2026-12-11・Q4。前はどちらもチェック2つ）。選択肢の名前は条件ごとに渡す。
///
/// 前はチェック2つ（記録のある商品・記録の無い商品）で、最後の1つを外せない作りだった。ユーザ指摘（2026-12-05「ここは"ある/ない/両方"で選べるべき」）で、
/// お気に入りの条件と同じプルダウンの三択にした。チェック2つの組のうち両方外した物は作らないので、残る3つの組がそのまま三択に当たる。
/// 状態の形（<c>ShowMatched</c>・<c>ShowUnspecified</c>）は変えないので、前の保存した検索・API の <c>matched</c>・<c>unspecified</c> はそのまま読める
/// </summary>
public sealed class ExtensionRecordChoice
{
    /// <summary>記録のある商品のみ。鍵は画面の中だけで使い、状態には2つの真偽で書く。</summary>
    public const string MatchedKey = "matched";

    public const string UnspecifiedKey = "unspecified";

    public ExtensionRecordChoice(string matchedLabel = "記録のある商品のみ", string unspecifiedLabel = "記録の無い商品のみ")
    {
        // 先頭が足した時の既定（記録のある商品のみ）。「両方」は全部の条件で最後に置く（ChoiceModule と同じ）
        Options =
        [
            new ChoiceOption(MatchedKey, matchedLabel),
            new ChoiceOption(UnspecifiedKey, unspecifiedLabel),
            new ChoiceOption(SearchModuleConditions.BothKey, "両方"),
        ];
    }

    public IReadOnlyList<ChoiceOption> Options { get; }

    /// <summary>2つの真偽に当たる選択肢。両方外した組は作らないが、来たら記録のある商品のみとして見せる（読む側と同じ戻し方）。</summary>
    public ChoiceOption OptionOf(bool showMatched, bool showUnspecified)
        => showMatched && showUnspecified ? Options[2] : showUnspecified ? Options[1] : Options[0];

    /// <summary>選択肢を2つの真偽にする。</summary>
    public static (bool ShowMatched, bool ShowUnspecified) FlagsOf(ChoiceOption option) => option.Key switch
    {
        MatchedKey => (true, false),
        UnspecifiedKey => (false, true),
        _ => (true, true),
    };

    /// <summary>件数を入れる（数えられない間は -1 で件数を出さない）。「両方」は2つの和。</summary>
    public void SetCounts(int matched, int unspecified)
    {
        Options[0].Count = matched;
        Options[1].Count = unspecified;
        Options[2].Count = matched < 0 || unspecified < 0 ? -1 : matched + unspecified;
    }
}

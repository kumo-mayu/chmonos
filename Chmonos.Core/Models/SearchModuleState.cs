using System.Text;
using System.Text.Json.Serialization;

namespace Chmonos.Core.Models;

/// <summary>
/// 検索の絞り込みのモジュール1つの状態（ユーザ案 2026-09-15・`docs/history/search-redesign.md`）。
///
/// 画面の状態（<c>ui-state.json</c>）と検索の履歴の両方に同じ形で書く。**値まで覚える**（ユーザ判断 2026-09-16。
/// 前は種類だけ覚えて値は覚えなかった）。種類ごとに使う欄だけを埋め、使わない欄は既定のままにする。
/// </summary>
public sealed record SearchModuleState
{
    private const char Separator = (char)0x1F;

    /// <summary>モジュールの種類（画面の SearchModuleKind の名前）。</summary>
    public required string Kind { get; init; }

    /// <summary>追加したまま効かせているか（ユーザ案：トグルで追加状態を保ったまま無効化できる）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>積んだ値（リストの形の条件）。</summary>
    public IReadOnlyList<string> Items { get; init; } = [];

    /// <summary>積んだ値を全部満たす（AND）か。false はいずれか（OR）。価格では「全ての価格が範囲内の商品のみ」。</summary>
    public bool MatchAll { get; init; }

    /// <summary>三択などで選んだもの・価格の元・最近の種類・入手日のどの購入で見るか（first／all）。</summary>
    public string? Choice { get; init; }

    /// <summary>
    /// 最近の帯の範囲（<c>week</c>・<c>month</c>・<c>year</c>・<c>all</c>。ユーザ判断 2026-10-06）。見え方だけで結果を変えないので、指紋に入れない。
    /// 最近の日数は <see cref="Min"/>（何日前から）と <see cref="Max"/>（何日前まで。空はそれより前もすべて）。
    /// </summary>
    public string? Period { get; init; }

    /// <summary>下限（数値か日付の文字）。空は制限しない（数の範囲は Enabled のまま空なら「境なし・数の分かる物だけ」）。</summary>
    public string? Min { get; init; }

    /// <summary>上限（数値か日付の文字）。空は制限しない。</summary>
    public string? Max { get; init; }

    /// <summary>
    /// 下限・上限をそれぞれ効かせるか（既定は両方 効かせる）。
    ///
    /// 数の範囲（価格・スキ数）の画面は、今は「欄に字があるか」をここへ書く（空欄＝制限なし・ユーザ判断 2026-12-11・Q3）。
    /// 前の版は片側を切るチェックの値をそのまま書いていたので、切った側の字が残っている状態もある（画面は <c>RangeModule.ReadBounds</c> で読み替える）。
    /// 本体・API・書き出しは今もここと字から読む。形を変えないのは、保存した検索・URL を前の版と同じ条件で読むため
    /// </summary>
    public bool MinEnabled { get; init; } = true;

    public bool MaxEnabled { get; init; } = true;

    /// <summary>
    /// 数の範囲（価格）で、桁違いに高い数を目盛と照合から外すか（既定は外す・ユーザ判断 2026-09-16）。
    /// 境は <see cref="Services.Outliers"/>。
    /// </summary>
    public bool IgnoreOutliers { get; init; } = true;

    /// <summary>補助の切り替え（販売終了の「非公開も表示する」・対応アバターの「素体経由を含める」）。</summary>
    public bool Flag { get; init; }

    /// <summary>
    /// 三択の条件の補助の切り替えを、名前で持つ（所持の「ファイルがすべて見つからない商品は未所持とする」など。2026-10-06）。
    /// 使い回しの <see cref="Flag"/> に書くと、前の版が切り替えの無い条件にも書いていた true が、
    /// 後から足した切り替えを入れた状態として読まれた（友人のデータで所持の条件が意味を変えた）。名前で分ければ、知らない名前は読まれない。
    /// 欠けた（null）ときは空として受ける。
    /// </summary>
    public IReadOnlyDictionary<string, bool>? Toggles { get; init; }

    /// <summary>
    /// 対応アバターの「出すもの」：選んだアバターに**対応している商品**を出すか（既定は出す）。
    ///
    /// 商品を「対応が書いてある」と「対応の指定が無い」の2つのかたまりに分け、どちらを出すかを選ぶ
    /// （ユーザ判断 2026-09-16・案C。BOOTH には対応アバターを書かずに「どのアバターでも使える」商品があり、
    /// 「含める」も「指定なしだけ見る」も要る）。両方を切ることはできない。
    ///
    /// 最近も同じ欄を使う（ユーザ判断 2026-11-10・案X）：この欄は**記録のある商品**（日数が範囲に入る物）を出すか。
    /// 欄を分けずに借りるのは、既定（出す）が前の版の「記録のある商品だけ」とそのまま同じ意味になり、古い状態を読み替えずに済むため。
    /// </summary>
    public bool ShowMatched { get; init; } = true;

    /// <summary>対応アバターの「出すもの」：対応の**指定が無い商品**を出すか（既定は出さない）。最近では**記録の無い商品**を出すか。</summary>
    public bool ShowUnspecified { get; init; }

    /// <summary>
    /// ショップの条件で、**お気に入りのショップを全部選んだのと同じに**扱うか（ユーザ指示 2026-09-16。
    /// 別の条件にせず、ショップの条件の中に持つ）。
    /// </summary>
    public bool IncludeFavorites { get; init; }

    /// <summary>
    /// 配った版（v1.0.0〜）が書いた、条件「Unityプロジェクト」の「今開いているプロジェクト」。**今は読まず、書かない**。
    /// 2026-11-25（ユーザ判断・案A）にチェックを検索欄の右のスイッチの写しにし、値は ui-state の <c>searchOpenUnityOnly</c> だけが持つ。
    /// 欄を残すのは、前の版の保存した条件・履歴を読んでも形が合うように。戻しても、スイッチは動かさない
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(
        Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IncludeOpenProject { get; init; }

    /// <summary>属性の幅（属性だけ）。</summary>
    public IReadOnlyList<AttributeRange> Ranges { get; init; } = [];

    /// <summary>
    /// ユーザータグの大分類ごとの条件（ユーザータグだけ・2026-09-28）。大分類どうしの結び方は <see cref="MatchAll"/>。
    /// 前は <see cref="Items"/> に「大分類」「大分類›小分類」の鍵を積んでいた。その形の状態は読まない（v1.0.0 より前の形なので読み替えを作らない）。
    /// </summary>
    public IReadOnlyList<UserTagCondition> UserTags { get; init; } = [];

    /// <summary>
    /// 改変のアバターごとの条件（改変だけ・ユーザ判断 2026-10-06）。アバターどうしの結び方は <see cref="MatchAll"/>。
    /// 前は <see cref="Items"/> に「avatar:…」「mod:…」の鍵を積んでいた。その形の状態は読まない（v1.0.0 より前の形なので読み替えを作らない）。
    /// </summary>
    public IReadOnlyList<ModificationCondition> Modifications { get; init; } = [];

    /// <summary>
    /// 当てはまる商品を**除く**か（ユーザ判断 2026-10-01・`docs/research/search-modules-2026-10-01.md`）。
    /// 除くを持たない種類（三項・編集状況）では読まない。前の版で書いた状態はこの欄を持たないので、除かない姿で読まれる。
    /// </summary>
    public bool Exclude { get; init; }

    /// <summary>
    /// 編集状況の条件で見る項目（<c>userTags</c>・<c>attributes</c>・<c>purchases</c>・<c>acquiredAt</c>・<c>memo</c>）。
    /// 空なら既定（ユーザータグ）。知らない名前は読まない。
    /// </summary>
    public IReadOnlyList<string> Fields { get; init; } = [];

    /// <summary>
    /// 条件「保存した検索」で、元の検索文字列を照らさないか（チェック「検索文字列も使う」を外した・ユーザ判断 2026-11-27 案2）。
    /// 既定（使う）は書かない——使う側を false で持つと、どの条件の状態にも欄が書かれる。v1.2.0 は知らない欄を無視して読み、書き戻すと落とす（文字も使う形に戻る）
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IgnoreText { get; init; }

    /// <summary>一覧に出す1行（検索の履歴の要約に使う・見るだけ）。</summary>
    public string? Summary { get; init; }

    /// <summary>
    /// 畳んでいるか（ユーザ指示 2026-09-16）。条件が増えるとパネルが縦に伸びるので、畳んだ姿も覚える。
    /// 指紋には含めない——見た目の話で、結果は変わらない。
    /// </summary>
    public bool Collapsed { get; init; }

    /// <summary>同じ条件かを見るための指紋。要約は含めない（同じ条件なら言い方が違っても同じ）。</summary>
    [JsonIgnore]
    public string Fingerprint
    {
        get
        {
            var text = new StringBuilder();
            text.Append(Kind).Append(Separator);
            text.Append(Enabled ? '1' : '0').Append(MatchAll ? '1' : '0').Append(Flag ? '1' : '0');
            var (min, minEnabled, max, maxEnabled) = FingerprintBounds;
            text.Append(minEnabled ? '1' : '0').Append(maxEnabled ? '1' : '0');
            text.Append(ShowMatched ? '1' : '0').Append(ShowUnspecified ? '1' : '0');
            text.Append(IgnoreOutliers ? '1' : '0').Append(IncludeFavorites ? '1' : '0');

            // 既定（文字も使う）のときは何も足さない：前に書いた指紋（履歴の重なりの判定）を変えない
            if (IgnoreText)
            {
                text.Append('T');
            }

            text.Append(string.Join((char)0x1E, (Toggles ?? new Dictionary<string, bool>()).OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={(pair.Value ? 1 : 0)}"))).Append(Separator);

            // 除くかどうかで結果が逆になるので、指紋に入れる（同じ値の「含む」と「除く」を履歴の1件にまとめない）
            text.Append(Exclude ? '1' : '0').Append(Separator);
            text.Append(string.Join((char)0x1E, FingerprintItems)).Append(Separator);
            text.Append(FingerprintChoice).Append(Separator).Append(min).Append(Separator).Append(max).Append(Separator);
            text.Append(string.Join(
                (char)0x1E,
                Ranges.OrderBy(range => range.Name, StringComparer.Ordinal).Select(range => $"{range.Name}:{range.Min}-{range.Max}")));
            text.Append(Separator);

            // 足した順は結果を変えないので、大分類も小分類も並べ替えてから比べる
            text.Append(string.Join(
                (char)0x1E,
                UserTags.OrderBy(tag => tag.Top, StringComparer.Ordinal).Select(tag =>
                    $"{tag.Top}:{(tag.MatchAll ? '1' : '0')}{(tag.NoSub ? '1' : '0')}:"
                    + string.Join((char)0x1C, tag.Subs.OrderBy(sub => sub, StringComparer.Ordinal)))));
            text.Append(Separator);

            // 項目は選んだ順が結果を変えないので、並べ替えてから比べる
            text.Append(string.Join((char)0x1E, FingerprintFields));
            text.Append(Separator);

            // 改変もユーザータグと同じく、足した順を並べ替えてから比べる
            text.Append(string.Join(
                (char)0x1E,
                Modifications.OrderBy(group => group.Avatar, StringComparer.Ordinal).Select(group =>
                    $"{group.Avatar}:{(group.MatchAll ? '1' : '0')}:"
                    + string.Join((char)0x1C, group.Modifications.OrderBy(id => id, StringComparer.Ordinal)))));
            return text.ToString();
        }
    }

    /// <summary>
    /// 指紋に入れる選んだ物。条件「プラグインの情報」は yes・no 以外を「両方」と読む（<c>ExtensionCondition.From</c>）が、
    /// API の道（<c>ConditionRequest</c>・保存した検索の書き出し）は「両方」を null で書き、画面の部品は "both" で書き戻す。
    /// そのままだと、API で保存した条件を画面で開いて保存し直しただけで指紋が変わり、履歴に同じ条件が2件並ぶ。
    /// ほかの種類は今の指紋（前に書いた履歴の重なりの判定）を変えないよう、そのまま入れる
    /// </summary>
    /// <summary>
    /// 指紋に入れる積んだ値。条件「プラグインの情報」の group の部品は、Fields と Items が行ごとの対（<c>ExtensionGroupCondition</c>）なので、
    /// 値を選んだ行だけを <c>欄=値</c> にして並べ替える（別々に並べ替えると「a=はい・b=いいえ」と「a=いいえ・b=はい」が同じ指紋になる。
    /// 値の空の行は「指定なし」で、書かない行と同じに読む）。ほかの種類は今の指紋を変えないよう、そのまま並べ替える
    /// </summary>
    private IEnumerable<string> FingerprintItems
        => Kind == nameof(SearchModuleKind.ExtensionGroup)
            ? Fields.Zip(Items).Where(pair => !string.IsNullOrEmpty(pair.Second)).Select(pair => $"{pair.First}={pair.Second}").Order(StringComparer.Ordinal)
            : Items.OrderBy(item => item, StringComparer.Ordinal);

    /// <summary>指紋に入れる項目。group の部品は行を <see cref="FingerprintItems"/> に入れたので、ここには入れない。</summary>
    private IEnumerable<string> FingerprintFields
        => Kind == nameof(SearchModuleKind.ExtensionGroup) ? [] : Fields.OrderBy(name => name, StringComparer.Ordinal);

    private string? FingerprintChoice
        => Kind == nameof(SearchModuleKind.Extension) && Choice is not ("yes" or "no") ? "both" : Choice;

    /// <summary>
    /// 指紋に入れる境。条件「プラグインの情報」は、字の無い側や切った側を制限しないと読む（<c>ExtensionCondition.From</c>）が、
    /// 画面の部品は字の無い側も Enabled を true で書き、API の道（<c>ConditionRequest</c>）は境を書いた側だけ true で書く。
    /// そのままだと、画面で足した条件と API で作った同じ条件の指紋が違い、履歴に同じ条件が2件並ぶ。効いている境（Enabled で字のある側）だけを入れる。
    /// ほかの種類は、空の境が手元の端を指すなど字の無い時も意味があり、前に書いた指紋も変えないよう、そのまま入れる
    /// </summary>
    private (string? Min, bool MinEnabled, string? Max, bool MaxEnabled) FingerprintBounds
    {
        get
        {
            if (Kind != nameof(SearchModuleKind.Extension))
            {
                return (Min, MinEnabled, Max, MaxEnabled);
            }

            var low = MinEnabled && !string.IsNullOrWhiteSpace(Min);
            var high = MaxEnabled && !string.IsNullOrWhiteSpace(Max);
            return (low ? Min : null, low, high ? Max : null, high);
        }
    }
}

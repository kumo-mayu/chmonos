namespace Chmonos.Core.Models;

/// <summary>
/// 検索の絞り込みのモジュール（ユーザ案 2026-09-15・`docs/history/search-redesign.md`）。
/// 名前は ui-state.json と検索の履歴に書くので、変えると古い状態が読めなくなる（読めなかった物は黙って飛ばす）。
/// </summary>
public enum SearchModuleKind
{
    Category,
    BoothTag,
    Shop,
    WishList,
    Price,
    EndOfSale,
    PublishedAt,
    Adult,
    Owned,
    Gift,
    FreePaid,
    UserTag,
    Attribute,
    Avatar,
    Favorite,
    AcquiredAt,
    Hidden,
    Unedited,

    // 「対応アバターの確認」（AvatarUnconfirmed・2026-09-18）は、編集状況の項目の1つにした（ユーザ判断 2026-10-06）。
    // 種類ごと消したので、前に保存した状態のその条件は読めずに飛ばされる（v1.0.0 より前の形なので救済はしない）
    Modification,
    UnityProject,
    Path,
    Recent,

    /// <summary>壊れていて開けない zip を持つか（ユーザ判断 2026-09-30）。</summary>
    BrokenZip,

    /// <summary>記録の上では持っているが、置き場がどこにも無いファイルがあるか（ユーザ判断 2026-10-04。カードの印「見つかりません」と同じ数え方）。</summary>
    MissingFile,

    /// <summary>仮のIDで登録した「BOOTHに無い商品」か（ユーザ指示 2026-10-04 メモ31。判定は <see cref="ItemRecord.IsLocalOnly"/> と同じ）。</summary>
    NotOnBooth,

    /// <summary>要確認に未読の「商品の更新」の知らせがあるか（ユーザ指示 2026-10-02。カードの札「更新あり」と同じ数え方）。画面の名前は「更新通知あり」（2026-10-06）。</summary>
    Updated,

    /// <summary>
    /// 選んだ Unity プロジェクトの中に実際に入っているか（画面の名前は「Unityプロジェクト」。ユーザ判断 2026-11-01）。
    /// <see cref="UnityProject"/> は「紐付けた改変に記録した商品」で、中を見ない。保存した条件の意味を変えないよう、種類を分ける
    /// </summary>
    UnityProjectContents,

    /// <summary>
    /// 変換ツールのプロファイルの商品を、つなぎ先のアバター・共通素体で絞る（画面の名前は「プロファイル」。ユーザ判断 2026-11-09）。
    /// アバターを選ばないときは、プロファイルの商品すべて（扱わないにした物は除く）。docs/spec/conversion.md「検索」
    /// </summary>
    Profile,

    /// <summary>
    /// 保存した検索に当たる商品（ユーザ判断 2026-11-27・docs/spec/search-saved.md「条件にする・フォルダ」）。名前は <see cref="SearchModuleState.Items"/> の1つ目。
    /// v1.2.0 は知らない種類を読み飛ばす（落ちない・書き戻しても文字のまま残る）ので、形式の版は上げない
    /// </summary>
    SavedSearch,

    /// <summary>
    /// ほかのソフトの情報の欄1つ（docs/spec/local-api-extensions-search.md「検索の条件」・2026-12-02）。欄は <see cref="SearchModuleState.Fields"/> の1つ目に <c>名前空間/欄</c>。
    /// 欄の名前を新しい欄に置かないのは、v1.2.0 が知らない欄を書き戻す時に落とすため（今ある欄なら残る）。
    /// v1.2.0 は知らない種類の状態を読み飛ばす（画面の状態・履歴は Enum.TryParse で外れる）ので、形式の版は上げない。
    /// </summary>
    Extension,

    /// <summary>
    /// ほかのソフトの情報で、宣言の <c>group</c> にまとめた欄を1つの部品で絞る（docs/spec/local-api-extensions-search.md「欄をまとめる（group）」）。
    /// 持ち方は <c>ExtensionGroupCondition</c>（Choice に <c>名前空間/group</c>、Fields と Items に行の対）。どれも v1.2.0 にある欄で、
    /// v1.2.0 は知らない種類の状態を読み飛ばす（<see cref="Extension"/> と同じ。タグ v1.2.0 の Enum.TryParse で確かめた）ので、形式の版は上げない
    /// </summary>
    ExtensionGroup,
}

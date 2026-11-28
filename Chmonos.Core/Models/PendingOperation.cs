using Chmonos.Core.Services;

namespace Chmonos.Core.Models;

/// <summary>やりかけの記録に書く操作の種類。</summary>
public enum PendingOperationKind
{
    /// <summary>商品まるごとを別のIDへ移す（<c>fromId</c>・<c>toId</c>・<c>skippedPurchases</c>）。</summary>
    ChangeItemId,

    /// <summary>ユーザータグの名前の変更・統合（<c>top</c>・<c>sub</c>・<c>newName</c>。<c>sub</c> が無ければ大分類）。</summary>
    RenameUserTag,

    /// <summary>属性の名前の変更・統合（<c>oldName</c>・<c>newName</c>・<c>keep</c>）。</summary>
    RenameAttribute,

    /// <summary>外のソフトの情報の欄を値ごと消す（<c>namespace</c>・<c>fieldKey</c>。docs/spec/local-api-extensions.md「宣言を変えた時」）。</summary>
    DeleteExtensionField,

    /// <summary>手元のショップを BOOTH のショップへ紐付ける（<c>shopFrom</c>・<c>shopTo</c>・<c>shopUrl</c>・<c>shopItems</c>。<see cref="Services.LocalShopLinker"/>）。</summary>
    LinkLocalShop,
}

/// <summary>
/// 始めたが、まだ終わっていない操作1件（<c>pending-operations.json</c> の1行。ユーザ判断 2026-10-06「A」）。
///
/// IDの変更・タグや属性の名前の変更は、一覧・商品・ほかの参照を順に何か所も書く。途中で落ちると、
/// 一部だけが新しい名前（ID）を指したまま残り、もう一度押しても元が無いので始められなかった。
/// 始める前にここへ書き、全部が終わったら消す。次の起動で残っていれば、指紋で「記録した時と同じ物か」を見分けてから続きを済ませる
/// （どの段も、2回当てても同じ結果になる作り）。
///
/// 欄は種類ごとに使う物だけを書く（使わない欄は書かない）。IDの変更・名前の変更は画面から同時に2つ走り得るので、ファイルは一覧。
/// </summary>
public sealed record PendingOperation
{
    /// <summary>この記録の見分け（終わったときに自分の行だけを消すため）。</summary>
    public string Id { get; init; } = string.Empty;

    public PendingOperationKind Kind { get; init; }

    /// <summary>始めた日時。続きは古い順に当てる。</summary>
    public DateTimeOffset StartedAt { get; init; }

    /// <summary>IDの変更：移す元の商品ID。</summary>
    public string? FromId { get; init; }

    /// <summary>IDの変更：移す先の商品ID。</summary>
    public string? ToId { get; init; }

    /// <summary>IDの変更：移さない購入記録の番号（移す元の並びで数える。二重計上と人が判断した物）。</summary>
    public IReadOnlyList<int>? SkippedPurchases { get; init; }

    /// <summary>タグ：大分類の名前（大分類の変更なら元の名前、小分類の変更ならその親）。</summary>
    public string? Top { get; init; }

    /// <summary>タグ：小分類の元の名前。大分類の変更なら書かない。</summary>
    public string? Sub { get; init; }

    /// <summary>属性：元の名前。</summary>
    public string? OldName { get; init; }

    /// <summary>タグ・属性：新しい名前。既にあれば統合になる。</summary>
    public string? NewName { get; init; }

    /// <summary>属性の統合：両方に値が入っていた商品でどちらを残すか。</summary>
    public AttributeMergeValue? Keep { get; init; }

    /// <summary>ソフトの情報の欄の削除：名前空間。</summary>
    public string? Namespace { get; init; }

    /// <summary>ソフトの情報の欄の削除：欄の名前。</summary>
    public string? FieldKey { get; init; }

    /// <summary>ショップの紐付け：元の手元のショップの鍵（<c>local-</c>）。</summary>
    public string? ShopFrom { get; init; }

    /// <summary>ショップの紐付け：移す先のサブドメイン。</summary>
    public string? ShopTo { get; init; }

    /// <summary>ショップの紐付け：貼られた URL（商品の <c>local.shop.url</c> に書く）。</summary>
    public string? ShopUrl { get; init; }

    /// <summary>
    /// ショップの紐付け：始めた時に元の鍵を入れていた商品。続きはここに載った商品だけを移す
    /// （止まった後に同じ名前で作った手元のショップの商品は、同じ鍵になるが、頼まれた操作の外なので動かさない）。
    /// </summary>
    public IReadOnlyList<string>? ShopItems { get; init; }

    // ---- 指紋（Services/OperationFingerprint。続きで「記録した時と同じ物か」を見分ける） ----
    // ID と名前だけでは、操作の前からあった同じ値の購入を「合わせ済み」と取り違え、消せずに残った記録が
    // 同じ ID・名前で作り直した物に当たっていた（外部の点検 2026-10-06・L108）

    /// <summary>
    /// IDの変更：移す元の <c>local</c> の指紋。始めたとき（元を読んだ直後）に書き、移す先へ書く直前に、その時の元で書き直す。
    /// 無ければ、まだ何も書いていない。
    /// </summary>
    public string? SourceFingerprint { get; init; }

    /// <summary>IDの変更：移す先へ書く直前の、移す先の <c>local</c> の指紋（まだ合わせていない姿）。</summary>
    public string? TargetFingerprint { get; init; }

    /// <summary>
    /// IDの変更：移す先へ書く中身（合わせた後の姿）の指紋。移す先へ書く直前に書く。
    /// 無ければ、移す先へはまだ何も書いていない。
    /// </summary>
    public string? MergedFingerprint { get; init; }

    /// <summary>IDの変更：始めた時に元のIDを指していた参照。続きはこれに載った物だけを書き換える。</summary>
    public ItemIdReferences? References { get; init; }

    /// <summary>
    /// 操作を終えた日時（済んだ・続きを当てずにやめた）。**書いてあれば、もう何も書き換えない**（外部の点検 2026-10-06・L110）。
    /// 終えた行は消すが、消せずに残ることがある。指紋だけでは「済んだ後に同じ物を作り直した」と見分けられず、
    /// 次の起動で作り直した物に当たっていた。消す前にここを書き、次の起動では当て直さずに消すだけにする。
    /// </summary>
    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>
    /// 終えたのが、記録した時から対象が変わっていて続きを当てずにやめた物か。そのとき出した「続きは行いませんでした」の知らせは、
    /// 行を消せたときも解消済みにしない。**立っていないときは書き出さない。**
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(
        Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Skipped { get; init; }

    /// <summary>タグ・属性：始める前の一覧（タグの一覧・属性の一覧）の丸ごとの指紋。</summary>
    public string? MasterFingerprint { get; init; }

    /// <summary>タグ・属性：始める前に古い名前を持っていた商品と、その付け方（タグなら付けたタグの並び、属性なら属性の値）の指紋。</summary>
    public IReadOnlyDictionary<string, string>? Holders { get; init; }
}

/// <summary>
/// 「止まった後に内容が変わっていたので、続きは行いませんでした」の知らせに添える、もう一度操作するための値
/// （ユーザ判断 2026-11-19・open 145：前の値を入れて、その操作の窓を開くだけ。自動では当てない）。
/// やりかけの記録はその時に消すので、値は知らせに持たせる。題の文から読み戻すと、名前に「／」「→」「」」が入ったときに戻せない。
/// 指紋や参照は持たない（窓は今の中身で最初から行う）。欠けた欄は書き出さない。
/// </summary>
public sealed record OperationRetry
{
    public PendingOperationKind Kind { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? FromId { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ToId { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Top { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Sub { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? OldName { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? NewName { get; init; }

    public static OperationRetry From(PendingOperation operation) => new()
    {
        Kind = operation.Kind,
        FromId = operation.FromId,
        ToId = operation.ToId,
        Top = operation.Top,
        Sub = operation.Sub,
        OldName = operation.OldName,
        NewName = operation.NewName,
    };
}

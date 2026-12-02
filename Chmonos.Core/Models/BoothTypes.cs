namespace Chmonos.Core.Models;

/// <summary>商品JSONの category。親カテゴリを持つ2階層構造。</summary>
public sealed class BoothCategory
{
    public required int Id { get; init; }

    public required string Name { get; init; }

    /// <summary>親カテゴリ名（例：「3Dモデル」）。親を持たない場合は null。</summary>
    public string? ParentName { get; init; }
}

public sealed class BoothShop
{
    public string? Uuid { get; init; }

    public required string Name { get; init; }

    /// <summary>ショップのサブドメイン。ショップ単位の集計キーに使う。</summary>
    public required string Subdomain { get; init; }

    public string? Url { get; init; }

    public string? ThumbnailUrl { get; init; }
}

public sealed class BoothImage
{
    /// <summary>元画像のURL。ローカルの保存名（ハッシュ8桁）はこのURLから導出する。</summary>
    public required string OriginalUrl { get; init; }

    public string? Caption { get; init; }
}

/// <summary>
/// 商品のバリエーション。単一バリエーションの商品では <see cref="Name"/> が null になる。
/// </summary>
public sealed class BoothVariation
{
    public required long Id { get; init; }

    public string? Name { get; init; }

    /// <summary>価格（数値）。商品トップの price と違いこちらは計算に使える。</summary>
    public int Price { get; init; }

    /// <summary>BOOTHのステータス文字列（例：addable_to_cart）。</summary>
    public string? Status { get; init; }

    /// <summary>digital / physical などの種別。</summary>
    public string? Type { get; init; }

    /// <summary>
    /// 無料で配っているファイルのダウンロードの ID（BOOTH の <c>downloadable</c> の <c>url</c> の <c>downloadables/{ID}</c>）。
    /// 有料のバリエーションは BOOTH が出さないので空。手元のファイルのダウンロード元の記録と同じ値で、持っているバリエーションを決める
    /// （<c>Services/FreeDownloadVariations</c>・docs/spec/conversion.md）。この欄を足す前に取った商品は null（空として読む。形式の版は上げない）
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<long>? DownloadableIds { get; init; }
}

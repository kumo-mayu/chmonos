using System.Windows.Media;
using Chmonos.App.Services;
using Chmonos.Core.Models;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 改変の持ち主にするアバターを選ぶ欄（<see cref="Controls.SuggestBox"/>）に渡す候補一式。
/// 改変を選ぶ窓の「新しい改変を作って、そこに追加」と、複製の窓の「複製先のアバター」（U9・2026-12-01）が同じ物を使う
/// （候補の並び・群・呼び方・絵を片方だけ直して食い違わないように、ここ1か所で組む）。
/// </summary>
public sealed class AvatarChoices
{
    private readonly IReadOnlyDictionary<string, string> _names;
    private readonly IReadOnlyList<AvatarRegistryEntry> _avatarEntries;
    private readonly IReadOnlyDictionary<string, Controls.SuggestInfo> _infos;
    private readonly Func<string, string?> _iconPathOf;
    private readonly Func<ThumbnailLoader> _loader;

    private AvatarChoices(
        IReadOnlyDictionary<string, string> names,
        IReadOnlyList<AvatarRegistryEntry> avatarEntries,
        IReadOnlyList<string> candidateNames,
        int ownedCount,
        IReadOnlyDictionary<string, Controls.SuggestInfo> infos,
        Func<string, string?> iconPathOf,
        Func<ThumbnailLoader> loader)
    {
        _names = names;
        _avatarEntries = avatarEntries;
        Names = candidateNames;
        OwnedCount = ownedCount;
        _infos = infos;
        _iconPathOf = iconPathOf;
        _loader = loader;
    }

    /// <summary>候補の名前。持っているアバターが先（<see cref="OwnedCount"/> 件）、その下にほかのアバター。</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>候補の先頭から数えて、持っているアバターの件数。</summary>
    public int OwnedCount { get; }

    /// <summary>候補の名前から群と呼び方を引く（メモ58）。</summary>
    public Controls.SuggestInfo? Info(string name) => _infos.GetValueOrDefault(name);

    /// <summary>候補の頭に出す絵。</summary>
    public ImageSource? Icon(string name) => _iconPathOf(name) is { } path ? _loader().LoadForTile(path) : null;

    /// <summary>
    /// 乗せた時の大きな絵（ユーザ判断 2026-11-20「候補の欄の絵：アバターの管理の外の欄にも」）。場所は頭の絵と同じ決め方で、読むのは吹き出しが開いた時
    /// </summary>
    public ImageSource? Hover(string name, Action onLoaded) => _iconPathOf(name) is { } path ? _loader().PeekForCard(path, onLoaded) : null;

    /// <summary>候補の名前から商品IDを引く。候補に無ければ null。</summary>
    public string? Resolve(string text) => _avatarEntries.FirstOrDefault(entry =>
        string.Equals(_names[entry.ItemId], text, StringComparison.CurrentCultureIgnoreCase))?.ItemId;

    /// <summary>商品IDからアバターの名前を引く。登録簿に無ければ商品IDのまま。</summary>
    public string NameOfId(string itemId) => _names.GetValueOrDefault(itemId) ?? itemId;

    /// <summary>登録簿から組む。</summary>
    /// <param name="ownedItemIds">持っている商品のID。null なら <paramref name="ownedItems"/> から取る。</param>
    /// <param name="ownedItems">持っている商品（絵が商品の1枚目を使うため）。</param>
    /// <param name="loader">絵の読み込み器。窓を開いている間だけ要るので、呼ぶ側が窓ごとに、要るときに作る。</param>
    public static AvatarChoices Build(
        AppServiceContainer services,
        IReadOnlySet<string>? ownedItemIds,
        IReadOnlyDictionary<string, ItemRecord>? ownedItems,
        Func<ThumbnailLoader> loader)
    {
        ownedItemIds ??= ownedItems?.Keys.ToHashSet(StringComparer.Ordinal);
        var registry = services.Store.Avatars.Load();
        var names = Core.Services.AvatarNames.Map(registry.Entries);

        string NameOf(AvatarRegistryEntry entry) => names[entry.ItemId];

        // 候補はアバターだけ。重なる名前にショップ名を付ける Map は、アバターでない物も含む全件で
        // 作ったまま（アバターの管理画面・商品ページと同じ名前を出すため）
        var avatarEntries = registry.Entries.Where(Core.Services.AvatarService.IsAvatar).ToList();

        // 持っているアバターを先に、その下にほかのアバター（メモ32-②。検索の対応アバターの候補と同じ分け方）。
        // 名前が重なる物は1つにまとめるので、持っている方に1つでも入れば先に出す
        bool IsOwned(AvatarRegistryEntry entry) => entry.IsOwnedManually || (ownedItemIds?.Contains(entry.ItemId) ?? false);
        List<string> NamesOf(IEnumerable<AvatarRegistryEntry> entries) => entries
            .Select(NameOf)
            .Where(text => text.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(text => text, StringComparer.CurrentCulture)
            .ToList();
        var ownedNames = NamesOf(avatarEntries.Where(IsOwned));
        var otherNames = NamesOf(avatarEntries.Where(entry => !IsOwned(entry)))
            .Where(text => !ownedNames.Contains(text, StringComparer.CurrentCultureIgnoreCase))
            .ToList();

        // 呼び方でも当たる案内（メモ58）。名前が重なって1つにまとめた物は、呼び方も合わせる
        var infos = new Dictionary<string, Controls.SuggestInfo>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var entry in avatarEntries.OrderByDescending(IsOwned))
        {
            var name = NameOf(entry);
            var more = AvatarSuggestionText.InfoOf(entry, name, IsOwned(entry) ? AvatarSuggestionText.OwnedGroup : AvatarSuggestionText.OtherGroup);
            infos[name] = infos.TryGetValue(name, out var found)
                ? found with { Hints = found.Hints.Concat(more.Hints).DistinctBy(hint => hint.Text).ToList() }
                : more;
        }

        // 候補の名前から絵を引く。重なる名前は1つにまとめてあるので、持っている方（商品の1枚目がある方）を先に当てる
        var iconIds = new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var entry in avatarEntries.OrderByDescending(IsOwned))
        {
            iconIds.TryAdd(NameOf(entry), entry.ItemId);
        }

        string? IconPathOf(string name)
            => iconIds.TryGetValue(name, out var id)
                ? Core.Services.AvatarImageSync.IconPath(services.Paths, id, ownedItems?.GetValueOrDefault(id), services.Settings.ShowRemovedBoothImages)
                : null;

        return new AvatarChoices(names, avatarEntries, [.. ownedNames, .. otherNames], ownedNames.Count, infos, IconPathOf, loader);
    }
}

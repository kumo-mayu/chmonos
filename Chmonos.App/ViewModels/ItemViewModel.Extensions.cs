using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 「ほかのソフトの情報」の節（外のソフトが API で書いた値。docs/spec/local-api-extensions.md「名前空間の決まり・画面・上限」）。
/// 読むだけなので UiCommand を通さずに置き場を直に読む。開いている間にソフトが書いた値には追従しない（開き直せば出る）
/// </summary>
public sealed partial class ItemViewModel
{
    private IReadOnlyList<ExtensionSection> _extensionSections = [];

    public IReadOnlyList<ExtensionSection> ExtensionSections
    {
        get => _extensionSections;
        private set
        {
            if (SetField(ref _extensionSections, value))
            {
                OnPropertyChanged(nameof(HasExtensionSections));
            }
        }
    }

    /// <summary>値が1つも無ければ節ごと出さない（spec。どのソフトともつないでいない人には要らない節なので）。</summary>
    public bool HasExtensionSections => ExtensionSections.Count > 0;

    private async Task LoadExtensionsAsync()
    {
        var itemId = Item.Id;
        if (ExtensionTarget.Item(itemId) is not { } target)
        {
            return;
        }

        // ファイルをソフトの数だけ読むので、画面のスレッドでは読まない
        var sections = await Task.Run(() =>
        {
            var registry = _services.CachedAvatars.Load();
            var names = registry.Entries
                .GroupBy(entry => entry.ItemId, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => AvatarNames.ShownName(group.First()), StringComparer.Ordinal);
            return ExtensionRows.Load(_services.Store.Extensions, target, id => names.GetValueOrDefault(id),
                avatarId => _main.OpenAvatarPageAsync(avatarId).Forget());
        });

        RunOnUiThread(() =>
        {
            // 読む間に別の商品へ替わっていたら入れない（ID を変えた時など）
            if (Item.Id == itemId)
            {
                ExtensionSections = sections;
            }
        });
    }
}

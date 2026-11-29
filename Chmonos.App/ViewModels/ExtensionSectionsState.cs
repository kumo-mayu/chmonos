using Chmonos.Core.Storage;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 改変の画面・ショップの画面が持つ「ほかのソフトの情報」の節の状態（docs/spec/local-api-extensions.md「名前空間の決まり・画面・上限」）。
/// 商品ページの <c>LoadExtensionsAsync</c> と同じ形：ファイルを読むので画面のスレッドでは読まず、読む間に対象が替わったら入れない。
/// 開いている間に書かれた値には追従しない（開き直せば出る）
/// </summary>
public sealed class ExtensionSectionsState : ViewModelBase
{
    private IReadOnlyList<ExtensionSection> _sections = [];

    public IReadOnlyList<ExtensionSection> Sections
    {
        get => _sections;
        private set
        {
            if (SetField(ref _sections, value))
            {
                OnPropertyChanged(nameof(HasSections));
            }
        }
    }

    /// <summary>値が1つも無ければ節ごと出さない（どのソフトともつないでいない人には要らない節なので）。</summary>
    public bool HasSections => Sections.Count > 0;

    /// <summary>
    /// 付け先の節を読んで入れる。<paramref name="currentTarget"/> は読み終えた時の今の対象（読む間に替わっていたら入れない）。
    /// 付け先が作れない鍵（形の合わない ID）なら何も出さない
    /// </summary>
    public async Task LoadAsync(
        AppServiceContainer services, MainViewModel main, ExtensionTarget? target, Func<ExtensionTarget?> currentTarget)
    {
        if (target is null)
        {
            return;
        }

        var sections = await Task.Run(() =>
        {
            var registry = services.CachedAvatars.Load();
            var names = registry.Entries
                .GroupBy(entry => entry.ItemId, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => Core.Services.AvatarNames.ShownName(group.First()), StringComparer.Ordinal);
            return ExtensionRows.Load(
                services.Store.Extensions, target, id => names.GetValueOrDefault(id), avatarId => main.OpenAvatarPageAsync(avatarId).Forget());
        });

        RunOnUiThread(() =>
        {
            if (currentTarget() == target)
            {
                Sections = sections;
            }
        });
    }
}

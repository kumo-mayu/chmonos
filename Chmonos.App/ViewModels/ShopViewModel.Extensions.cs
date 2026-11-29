using Chmonos.Core.Storage;

namespace Chmonos.App.ViewModels;

/// <summary>ショップの画面の「ほかのソフトの情報」の節（読むだけ。docs/spec/local-api-extensions.md「名前空間の決まり・画面・上限」）。</summary>
public sealed partial class ShopViewModel
{
    public ExtensionSectionsState Extensions { get; } = new();

    private void LoadExtensions()
        => Extensions.LoadAsync(_services, _main, ExtensionTarget.Shop(Shop.Subdomain), () => ExtensionTarget.Shop(Shop.Subdomain)).Forget();
}

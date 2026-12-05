using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ViewShot;

/// <summary>
/// 「＋ 条件を追加」のメニュー（ユーザ判断 2026-10-06・open.md の「条件を追加の並びの監修」）。
/// メニューはポップアップで台では描けないので、本物の MenuItem の型が作った中身（見出しの一覧と、見出しごとの下の段）を
/// ポップアップから外して横に並べる。項目の名前・群の間の区切り線・グレーは、画面と同じ型と束縛のまま。
/// </summary>
internal static partial class Scenes
{
    private static IEnumerable<Scene> AddMenuScenes =>
    [
        new Scene("search-add-menu", "検索の「＋ 条件を追加」のメニュー：左が見出しの一覧、右へ見出しごとの下の段（群の間に区切り線）", async context =>
        {
            var (_, root) = await StartCatalogFiltersAsync(context);
            var top = Look.All<MenuItem>(root).First(item => AutomationProperties.GetAutomationId(item) == "SearchAddModule");

            var host = new StackPanel { Orientation = Orientation.Horizontal };
            host.Children.Add(Column("条件を追加", Detach(top)));
            var shot = SceneContext.OnSurface(host, 20);
            await context.PresentAsync(shot);

            for (var index = 0; index < top.Items.Count; index++)
            {
                if (top.ItemContainerGenerator.ContainerFromIndex(index) is not MenuItem heading)
                {
                    throw new InvalidOperationException("見出しの項目が作られていません。");
                }

                host.Children.Add(Column((string)heading.Header, Detach(heading)));
            }

            await context.SettleAsync();
            return new Shot(shot);
        })
        {
            Width = null,
            Height = null,
        },
        new Scene("search-add-menu-plugins", "「＋ 条件を追加」の見出し「プラグイン」：既定はソフトの名前の段を挟み、その下に欄の名前（左から見出しの一覧・プラグイン・ソフトの段）", async context =>
            await PluginMenuShotAsync(context, flat: false))
        {
            Width = null,
            Height = null,
        },
        new Scene("search-add-menu-plugins-flat", "「＋ 条件を追加」の見出し「プラグイン」：設定で平らにした時（「ソフトの名前：欄の名前」で1段）", async context =>
            await PluginMenuShotAsync(context, flat: true))
        {
            Width = null,
            Height = null,
        },
    ];

    /// <summary>見出しの一覧・見出し「プラグイン」・（段を挟む時は）最初のソフトの段を、ポップアップから外して横に並べる。</summary>
    private static async Task<Shot> PluginMenuShotAsync(SceneContext context, bool flat)
    {
        var (search, root) = await StartExtensionFiltersAsync(context);
        if (flat)
        {
            // 設定の画面で切り替えた時と同じく、保存してからメニューを作り直す
            await context.Services.Commands.ExecuteAsync(new Chmonos.Core.Commands.UiCommand.ChangeSettings(settings => settings with { FlatPluginConditionMenu = true }));
            search.RebuildModuleMenu();
            await context.SettleAsync();
        }

        var top = Look.All<MenuItem>(root).First(item => AutomationProperties.GetAutomationId(item) == "SearchAddModule");
        var host = new StackPanel { Orientation = Orientation.Horizontal };
        host.Children.Add(Column("条件を追加", Detach(top)));
        var shot = SceneContext.OnSurface(host, 20);
        await context.PresentAsync(shot);

        var plugins = Enumerable.Range(0, top.Items.Count)
            .Select(index => top.ItemContainerGenerator.ContainerFromIndex(index) as MenuItem)
            .FirstOrDefault(item => item?.Header as string == Chmonos.App.ViewModels.SearchModuleCatalog.OtherSoftware)
            ?? throw new InvalidOperationException("見出し「プラグイン」の項目が作られていません。");
        host.Children.Add(Column((string)plugins.Header, Detach(plugins)));
        await context.SettleAsync();

        if (!flat)
        {
            if (plugins.ItemContainerGenerator.ContainerFromIndex(0) is not MenuItem software)
            {
                throw new InvalidOperationException("ソフトの段の項目が作られていません。");
            }

            host.Children.Add(Column(software.Header as string ?? "ソフト", Detach(software)));
            await context.SettleAsync();
        }

        return new Shot(shot);
    }

    /// <summary>MenuItem の型の中のポップアップから、下の段の入れ物（枠・中の一覧）を外す。</summary>
    private static UIElement Detach(MenuItem item)
    {
        item.ApplyTemplate();
        var popup = item.Template.FindName("PART_Popup", item) as Popup
            ?? throw new InvalidOperationException($"「{item.Header}」の型にポップアップがありません。");
        var child = popup.Child ?? throw new InvalidOperationException($"「{item.Header}」のポップアップが空です。");
        popup.Child = null;
        return child;
    }

    private static FrameworkElement Column(string title, UIElement menu)
    {
        var column = new StackPanel { Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        var caption = new TextBlock { Text = title, Margin = new Thickness(2, 0, 0, 6), FontSize = 11 };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
        column.Children.Add(caption);
        column.Children.Add(menu);
        return column;
    }
}

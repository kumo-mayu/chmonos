using System.Collections.Specialized;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;

namespace Chmonos.App.Tests;

/// <summary>
/// 編集画面の「バリエーションごと」の欄で、付けたファイルを ✕ で外すとき（点検 2026-10-01）。
/// 欄の行（買ったバリエーション）を作り直すと、行の部品ごと作り直されて、キーボードで外した後に隣の ✕ へ止まり直せず、フォーカスが窓へ落ちた。
/// 並ぶ行が変わらないなら作り直さないことと、外したファイルが行から消えることを確かめる
/// </summary>
public class EditFileLinkTests
{
    private static ItemRecord TwoVariations()
    {
        var item = Make.Item("1000001", "作り物の衣装");
        return item with
        {
            Booth = item.Booth! with
            {
                Variations =
                [
                    new BoothVariation { Id = 1, Name = "本体", Price = 1500, Type = "downloadable" },
                    new BoothVariation { Id = 2, Name = "テクスチャ", Price = 500, Type = "downloadable" },
                ],
            },
            Local = item.Local with
            {
                Purchases =
                [
                    new Purchase { VariationId = 1, NameSnapshot = "本体", Price = 1500 },
                    new Purchase { VariationId = 2, NameSnapshot = "テクスチャ", Price = 500 },
                ],
                LocalFiles =
                [
                    Make.File(@"D:\files\body.zip") with { VariationId = 1 },
                    Make.File(@"D:\files\body_extra.zip") with { VariationId = 1 },
                    Make.File(@"D:\files\texture.zip") with { VariationId = 2 },
                ],
            },
        };
    }

    [Fact]
    public Task 付けたファイルを外しても_買ったバリエーションの行は作り直さない() => TestApp.Run(async app =>
    {
        await app.AddItemAsync(TwoVariations());
        await app.ChangeSettingsAsync(settings => settings with { ReturnToSearchWhenEditDone = false });
        var main = await app.StartAsync();
        main.ShowEditCommand.Execute(null);
        await app.SettleAsync();
        var edit = Assert.IsType<EditViewModel>(main.CurrentViewModel);

        var body = edit.PurchasedVariationRows.Single(row => row.Name == "本体");
        Assert.Equal(2, body.LinkedFiles.Count);
        var resets = 0;
        ((INotifyCollectionChanged)edit.PurchasedVariationRows).CollectionChanged += (_, _) => resets++;

        body.LinkedFiles.Single(file => file.Name == "body.zip").UnlinkCommand!.Execute(null);
        await app.SettleAsync();

        Assert.Equal(0, resets);
        Assert.Same(body, edit.PurchasedVariationRows.Single(row => row.Name == "本体"));
        Assert.Equal("body_extra.zip", Assert.Single(body.LinkedFiles).Name);
    });

    /// <summary>
    /// 無料のバリエーションのダウンロード元から自動で付けた物（Core の FreeDownloadVariations。2026-12-02）は、
    /// 編集画面で別の欄を直して保存しても外れない。編集画面は購入の記録のあるバリエーションにだけファイルを付けたままにするので、
    /// 付ける時に0円の購入の行も足している。足さなければここで外れる
    /// </summary>
    [Fact]
    public Task 無料のダウンロード元から付けた物は_編集画面で別の欄を保存しても外れない() => TestApp.Run(async app =>
    {
        var item = Make.Item("1000001", "作り物の無料素材");
        await app.AddItemAsync(item with
        {
            Booth = item.Booth! with
            {
                Variations =
                [
                    new BoothVariation { Id = 101, Name = "Aちゃん用", Price = 0 },
                    new BoothVariation { Id = 102, Name = "Bちゃん用", Price = 0 },
                ],
            },
            Local = item.Local with
            {
                LocalFiles = [Make.File("D:/files/free_a.zip") with { DownloadSource = new DownloadSource { DownloadableId = 5001 } }],
            },
        });

        // ふつうの取り直しで、無料のバリエーションのダウンロードの ID が入る
        await app.Store.Items.ChangeBoothAsync("1000001", booth => booth with
        {
            Variations =
            [
                new BoothVariation { Id = 101, Name = "Aちゃん用", Price = 0, DownloadableIds = [5001] },
                new BoothVariation { Id = 102, Name = "Bちゃん用", Price = 0, DownloadableIds = [5002] },
            ],
        });
        Assert.Equal(101, Assert.Single((await app.Store.Items.LoadAsync("1000001"))!.Local.LocalFiles).VariationId);

        await app.ChangeSettingsAsync(settings => settings with { ReturnToSearchWhenEditDone = false });
        var main = await app.StartAsync();
        main.ShowEditCommand.Execute(null);
        await app.SettleAsync();
        var edit = Assert.IsType<EditViewModel>(main.CurrentViewModel);
        Assert.Equal("free_a.zip", Assert.Single(edit.PurchasedVariationRows.Single(row => row.Name == "Aちゃん用").LinkedFiles).Name);

        edit.Memo = "作り物のメモ";
        edit.SaveAndNextCommand.Execute(null);
        await app.SettleAsync();

        var stored = (await app.Store.Items.LoadAsync("1000001"))!.Local;
        Assert.Equal("作り物のメモ", stored.Memo);
        Assert.Equal(101, Assert.Single(stored.LocalFiles).VariationId);
        Assert.Equal(101, Assert.Single(stored.Purchases).VariationId);
    });
}

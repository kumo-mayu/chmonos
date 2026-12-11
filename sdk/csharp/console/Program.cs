// Chmonos のプラグインの雛形（C# の exe）。
// 商品の右クリックに「プラグイン ▸ 見本（C#） ▸ …」の項目を2つ足し、押されたら動く：
//   - 名前を表示：選んだ商品の名前をこの窓に出す
//   - タグ「見本」を付ける：選んだ商品にユーザータグ「見本」を付ける（一覧に無ければ足す。許可 edit を使う）
// 動かし方は sdk/README.md。初回は Chmonos に許可の窓が出るので［許可］を押す。Ctrl+C で止める。
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Chmonos.Sdk;

internal static class Program
{
    private static async Task<int> Main()
    {
        Console.OutputEncoding = Encoding.UTF8;

        var manifest = new ChmonosManifest("見本（C#）") { Version = "0.1.0" };
        // 書き込みに使う許可。読むだけなら書かない
        manifest.Scopes.Add("edit");
        manifest.MenuItems.Add(ChmonosManifest.MenuItem("show-names", "名前を表示", new[] { "item", "selection" }, new[] { "name" }));
        manifest.MenuItems.Add(ChmonosManifest.MenuItem("add-tag", "タグ「見本」を付ける", new[] { "item", "selection" }));
        // 項目を押した時にこの exe が動いていなければ、Chmonos に起動してもらう（引数なし）
        manifest.LaunchArgs = new List<string>();

        using (var stop = new CancellationTokenSource())
        {
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
            ChmonosClient chmonos;
            try
            {
                chmonos = await ChmonosClient.ConnectAsync(manifest, new ChmonosOptions { Log = Console.WriteLine }, stop.Token);
            }
            catch (ChmonosException e)
            {
                Console.WriteLine(e.Message);
                return 1;
            }

            using (chmonos)
            {
                Console.WriteLine("つながりました：" + chmonos.Store + "。商品を右クリックして「プラグイン」から選んでください。Ctrl+C で止めます。");
                await chmonos.RunAsync(e => OnMenuAsync(chmonos, e), stop.Token);
            }
        }

        return 0;
    }

    // 押された項目ごとの処理。返した文が Chmonos の下の帯に出る。例外を投げると「失敗しました：…」と出る
    private static async Task<string> OnMenuAsync(ChmonosClient chmonos, ChmonosEvent e)
    {
        switch (e.MenuId)
        {
            case "show-names":
                foreach (var item in e.Items) Console.WriteLine("名前：" + ChmonosJson.Str(item, "name"));
                return e.Items.Count + " 件の名前をツールの窓に出しました";

            case "add-tag":
                foreach (var item in e.Items) await chmonos.AddTagAsync(ChmonosJson.Str(item, "itemId"), "見本", createMissing: true);
                return e.Items.Count + " 件にタグ「見本」を付けました";

            default:
                return "知らない項目です：" + e.MenuId;
        }
    }
}

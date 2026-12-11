// Chmonos のプラグインの雛形（Unity 2022.3 のエディタ拡張）。
// 置き方：このファイルと ../../ChmonosClient.cs を、Unity のプロジェクトの Assets/Editor/ の下へ写す（どちらも Editor フォルダの中に置く。
// ビルドしたゲームに入れないため）。外のパッケージは要らない。
// 使い方：メニュー「Tools ▸ Chmonos ▸ 選んだ商品を読む」。Chmonos で選んでいる商品（無ければ開いている商品）の名前をコンソールに出す。
// 初回は Chmonos に許可の窓が出る（実行ファイルは Unity.exe と出る）ので［許可］を押す。
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Chmonos.Sdk;
using UnityEditor;
using UnityEngine;

public static class ChmonosEditorSample
{
    private static ChmonosClient _client;

    [MenuItem("Tools/Chmonos/選んだ商品を読む")]
    private static async void ReadSelection()
    {
        // async void はエディタのメニューから呼ぶ入口だけで使う（待つ間もエディタは固まらない。例外はここで受けて出す）
        try
        {
            var chmonos = await ConnectAsync();
            // 今の画面と選んだ商品（許可 watch が要る）
            var current = await chmonos.GetCurrentAsync();
            var ids = new List<string>();
            foreach (var id in ChmonosJson.List(ChmonosJson.Obj(current, "selection"), "itemIds")) ids.Add((string)id);
            if (ids.Count == 0)
            {
                var target = ChmonosJson.Obj(ChmonosJson.Obj(current, "screen"), "target");
                if (ChmonosJson.Str(target, "type") == "item") ids.Add(ChmonosJson.Str(target, "id"));
            }

            if (ids.Count == 0)
            {
                Debug.Log("Chmonos で商品が選ばれていません。検索で商品を選ぶか、商品ページを開いてください。");
                return;
            }

            foreach (var id in ids)
            {
                var item = await chmonos.GetItemAsync(id);
                Debug.Log("Chmonos の商品：" + ChmonosJson.Str(item, "name") + "（" + id + "）");
            }
        }
        catch (ChmonosException e)
        {
            Debug.LogWarning("Chmonos：" + e.Message);
            // 許可が取り消された時などは、次にメニューを押した時につなぎ直す
            DropClient();
        }
        catch (Exception e)
        {
            Debug.LogWarning("Chmonos とつながりませんでした：" + e.Message);
            DropClient();
        }
    }

    private static async System.Threading.Tasks.Task<ChmonosClient> ConnectAsync()
    {
        if (_client != null) return _client;
        // 名前は Chmonos の窓に出る。同じ Unity.exe から使うほかのエディタ拡張と名前を重ねない
        var manifest = new ChmonosManifest("見本（Unity）") { Version = "0.1.0" };
        manifest.Scopes.Add("watch");
        // launch は書かない（Chmonos が起動するのは Unity.exe になるため）
        _client = await ChmonosClient.ConnectAsync(manifest, new ChmonosOptions { Log = Debug.Log });
        return _client;
    }

    private static void DropClient()
    {
        if (_client != null) _client.Dispose();
        _client = null;
    }
}
#endif

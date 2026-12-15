// Chmonos のプラグインの雛形（Unity 2022.3 のエディタ拡張）。
// 置き方：このファイルと ../../ChmonosClient.cs を、Unity のプロジェクトの Assets/Editor/ の下へ写す（どちらも Editor フォルダの中に置く。
// ビルドしたゲームに入れないため）。外のパッケージは要らない。
// 使い方：
// - メニュー「Tools ▸ Chmonos ▸ 選んだ商品を読む」：Chmonos で選んでいる商品（無ければ開いている商品）の名前をコンソールに出す。
// - メニュー「Tools ▸ Chmonos ▸ 右クリックの受け取りを始める」：Chmonos の商品の右クリックに「Unity のコンソールに出す」が出る。
// 初回は Chmonos に許可の窓が出る（実行ファイルは Unity.exe と出る）ので［許可］を押す。
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Chmonos.Sdk;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class ChmonosEditorSample
{
    private static ChmonosClient _client;
    private static CancellationTokenSource _stop;
    // エディタの主スレッド。RunAsync の処理（onMenu・onReconnected など）は主スレッドとは限らないので、
    // Unity の API（Selection・AssetDatabase・Debug 以外の多く）に触る所はここへ渡す
    private static readonly SynchronizationContext Main;

    static ChmonosEditorSample()
    {
        // [InitializeOnLoad] の静的コンストラクタはエディタの主スレッドで呼ばれる
        Main = SynchronizationContext.Current;
        // スクリプトの組み直し（Domain Reload）・エディタを閉じる時に止める。止めないと、古いドメインの受け取りが残り、
        // Chmonos からは応答していないソフトに見える（bye を送れない）
        AssemblyReloadEvents.beforeAssemblyReload += Stop;
        EditorApplication.quitting += Stop;
    }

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

    [MenuItem("Tools/Chmonos/右クリックの受け取りを始める")]
    private static async void StartReceiving()
    {
        if (_stop != null) return;
        _stop = new CancellationTokenSource();
        try
        {
            var chmonos = await ConnectAsync();
            await chmonos.RunAsync(async e =>
            {
                // ここは主スレッドとは限らない。Unity の API に触る所は主スレッドで行い、終わるのを待つ
                var names = await OnMainThread(() =>
                {
                    var list = new List<string>();
                    foreach (var item in e.Items) list.Add(ChmonosJson.Str(item, "name"));
                    Debug.Log("Chmonos から：" + string.Join("、", list));
                    return list.Count;
                });
                // 長い処理は先に結果を返し（「始めました」）、続きは後ろで行う（処理の間は知らせを取りに行かない）
                return names + " 件をコンソールに出しました";
            }, _stop.Token);
        }
        catch (Exception e)
        {
            Debug.LogWarning("Chmonos の受け取りを止めました：" + e.Message);
            DropClient();
        }
        finally
        {
            _stop = null;
        }
    }

    [MenuItem("Tools/Chmonos/右クリックの受け取りを止める")]
    private static void Stop()
    {
        if (_stop != null) _stop.Cancel();
    }

    // 主スレッドで work を行い、その結果を待つ
    private static Task<T> OnMainThread<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Main.Post(_ =>
        {
            try { done.SetResult(work()); }
            catch (Exception e) { done.SetException(e); }
        }, null);
        return done.Task;
    }

    private static async Task<ChmonosClient> ConnectAsync()
    {
        if (_client != null) return _client;
        // 名前は Chmonos の窓に出る。同じ Unity.exe から使うほかのエディタ拡張と名前を重ねない
        var manifest = new ChmonosManifest("見本（Unity）") { Version = "0.1.0" };
        manifest.Scopes.Add("watch");
        manifest.MenuItems.Add(ChmonosManifest.MenuItem("log", "Unity のコンソールに出す", new[] { "item", "selection" }, new[] { "name" }));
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

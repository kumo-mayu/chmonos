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
    // つなぐ処理は Task 1本にまとめる。許可を待つ間にメニューをもう一度押されても、2本つながない
    private static Task<ChmonosClient> _connecting;
    private static CancellationTokenSource _stop;
    private static Task _running;
    // Domain Reload を遅らせない上限。bye は 127.0.0.1 への小さな POST で普段は一瞬（SDK の CloseAsync の上限は3秒）なので、
    // 間に合わなくても reload を優先する
    private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(1);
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
            if (_stop == null) DropClient();
        }
        catch (Exception e)
        {
            Debug.LogWarning("Chmonos とつながりませんでした：" + e.Message);
            if (_stop == null) DropClient();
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
            _running = chmonos.RunAsync(async e =>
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
            await _running;
        }
        catch (Exception e)
        {
            Debug.LogWarning("Chmonos の受け取りを止めました：" + e.Message);
        }
        finally
        {
            _stop = null;
            DropClient();
            _running = null;
        }
    }

    [MenuItem("Tools/Chmonos/右クリックの受け取りを止める")]
    private static void Stop()
    {
        if (_stop == null) return;
        _stop.Cancel();
        // RunAsync は止まる時に bye を送る。Domain Reload・終了で bye を送り終える前に消えないよう、短く待つ
        try { if (_running != null) _running.Wait(StopWait); }
        catch (Exception) { }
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

    private static Task<ChmonosClient> ConnectAsync()
    {
        if (_connecting == null) _connecting = CreateClientAsync();
        return _connecting;
    }

    private static async Task<ChmonosClient> CreateClientAsync()
    {
        // 名前は Chmonos の窓に出る。同じ Unity.exe から使うほかのエディタ拡張と名前を重ねない
        var manifest = new ChmonosManifest("見本（Unity）") { Version = "0.1.0" };
        manifest.Scopes.Add("watch");
        manifest.MenuItems.Add(ChmonosManifest.MenuItem("log", "Unity のコンソールに出す", new[] { "item", "selection" }, new[] { "name" }));
        // launch は書かない（Chmonos が起動するのは Unity.exe になるため）
        return await ChmonosClient.ConnectAsync(manifest, new ChmonosOptions { Log = Debug.Log });
    }

    // 読む操作の失敗では、受け取り中は呼ばない（同じ client を RunAsync が使っており、Dispose すると受け取りまで止まる）。
    // 受け取りが終わる時（StartReceiving の finally）と、受け取っていない時の失敗でだけ捨て、次の押下でつなぎ直す
    private static void DropClient()
    {
        var connecting = _connecting;
        _connecting = null;
        if (connecting != null && connecting.Status == TaskStatus.RanToCompletion) connecting.Result.Dispose();
    }
}
#endif

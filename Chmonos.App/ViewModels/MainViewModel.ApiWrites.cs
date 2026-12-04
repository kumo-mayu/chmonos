namespace Chmonos.App.ViewModels;

/// <summary>主画面：外から使う API が書いた物を画面へ映す（docs/history/headless-core-2026-10-13.md 段3）。</summary>
public sealed partial class MainViewModel
{
    /// <summary>
    /// API の書き込みを受ける役を差し込む（作るときに1回。主画面はアプリの間1つ）。
    /// 知らせは API の要求のスレッドから来るので、画面のスレッドへ渡す
    /// </summary>
    private void ListenToApiWrites()
    {
        _services.ApiWritten += write => RunOnUiThread(() => NoteApiWrite(write));
    }

    private void NoteApiWrite(Chmonos.Api.ApiWrite write)
    {
        // 種類ごとに、映している物を作り直す。前は商品の差し替えと件数だけで、「最近」の絞り込みと並び・タグや属性の候補・
        // 開いている商品ページが古いままだった（点検37）
        switch (write.Kind)
        {
            case "items":
                // 見回りの後と同じ：数件ならその商品だけ差し替え、多ければ全件を読み直す。件数も数え直す
                NoteSweptItemsAsync(write.Ids).Forget();
                NoteOpenItemChangedOutsideAsync(write.Ids).Forget();
                break;
            case "recent":
                Search.NoteMaybeRecentChanged();
                RefreshCounts();
                break;
            case "modifications":
                // アバターを変えた時は、画面の「変更…」の後と同じ始末をする（ModificationHubViewModel.ChangeModificationAvatarAsync）。
                // 今の検索の札は、改変の一覧を読み直すと前のアバターの下から外れるので、読み直しより先に移す
                if (write.AvatarMove is { } move)
                {
                    Search.MoveModification(move.Id, move.From, move.To);
                    Search.NoteModificationsChanged();
                    if (move.SavedSearches > 0)
                    {
                        Search.RestoreSavedSearches();
                    }

                    // 使っている商品の見張りは改変の記録から数える。アバターの商品の行を外したので数え直す
                    UsedItems.RequestAsync().Forget();
                }

                // 改変の画面は、窓が手前に戻ったときと同じく全部を読み直す（記録・アバター・プロジェクト）
                (CurrentViewModel as ModificationHubViewModel)?.NoteWindowActivated();

                // 開いている改変の詳細（単独の画面でも、改変の画面の右に組み込んだ物でも）。一覧の読み直しは右側を作り直さない（点検38）
                if (CurrentModification is { } detail && write.Ids.Contains(detail.Record.Id))
                {
                    detail.NoteChangedOutsideAsync().Forget();
                }

                RefreshCounts();
                break;
            case "userTags" or "attributes":
                Search.RefreshFacets();
                RefreshCounts();
                break;
            case "avatars":
                // アバターの登録簿（名前・別名・持っているか・メモ・素体・素体の画像）。画面で書いた後と同じく候補を作り直し、開いていれば読み直す
                RefreshMasters();
                (CurrentViewModel as AvatarsViewModel)?.NoteChangedOutsideAsync().Forget();
                RefreshCounts();
                break;
            case "shops":
                // ショップのメモ。開いているショップの画面は欄を読み直す（読み直さないと、続けて打った時に API の分を古い文で消す）
                (CurrentViewModel as ShopViewModel)?.NoteChangedOutsideAsync().Forget();
                RefreshCounts();
                break;
            case "avatarBases":
                // 素体の名前の変更は商品の宣言も書き換えるので、画面の改名の後と同じく検索の写しごと読み直す（AvatarsViewModel.NoteItemsRewrittenAsync）
                RefreshMasters();
                ReloadLibraryAsync().Forget();
                (CurrentViewModel as AvatarsViewModel)?.NoteChangedOutsideAsync().Forget();
                Search.RestoreSavedSearches();
                break;
            default:
                RefreshCounts();
                break;
        }
    }

    /// <summary>開いている商品ページ（フォルダビュー・改変の画面に組み込んだ物も）の商品が外で書き換わったら、読み直して映す。</summary>
    private async Task NoteOpenItemChangedOutsideAsync(IReadOnlyList<string> ids)
    {
        if ((CurrentItemPage ?? (CurrentViewModel as IEmbeddedItemPageHost)?.EmbeddedItemPage) is not { } page
            || !ids.Contains(page.Item.Id))
        {
            return;
        }

        // 読んでいる間にページがメモを書き終えると、読んだ記録はその保存より古い。そのまま渡すと、ページは
        // 「打った分は書き終えた」と見て古い記録で開き直し、メモ欄が空になる（打ち足して保存すると前のメモが消える。
        // 2026-12-03 に試験を調べる中で見つけた。ユーザ判断「A」）。読む前と後でメモを書いた回数が変われば読み直す。
        // 回数の上限は、打ち続けて毎回追い越される時に回り続けないため。3回目は追い越されても渡す
        // （数ミリ秒の読みの間に3回続けて保存が終わる事は、自動保存の待ち 0.8 秒からして起きない）
        const int Attempts = 3;
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            var saves = page.MemoSaves;
            if (await _services.Store.Items.LoadAsync(page.Item.Id) is not { } updated)
            {
                return;
            }

            if (AfterOpenItemReadForTest is { } hook)
            {
                await hook();
            }

            if (page.MemoSaves == saves || attempt == Attempts)
            {
                page.NoteChangedOutside(updated);
                return;
            }
        }
    }

    /// <summary>試験だけが使う：外の変更で開いている商品を読んだ後、ページへ渡す前に呼ぶ（その間にメモの保存を終わらせるため）。</summary>
    internal Func<Task>? AfterOpenItemReadForTest { get; set; }
}

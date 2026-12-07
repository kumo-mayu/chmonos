using Chmonos.App.Services;
using Chmonos.Core.Commands;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 主画面：「BOOTHに無い商品」を未確定のファイルを通さずに作る（2026-11-20 のメモ「ファイルの無いlocalItemが作成できない気がする」）。
/// 前は未確定のファイルを選び「BOOTHに無い商品として登録する」を押す道しか無く、ファイルが無いと作れなかった。
/// 入口は検索の件数の帯。窓で名前・画像・ファイルとフォルダ（2026-12-07）を聞き、作ったらその商品ページを開いて、選んだ物を付ける
/// </summary>
public sealed partial class MainViewModel
{
    private RelayCommand? _createLocalItemCommand;
    private bool _isCreatingLocalItem;

    public RelayCommand CreateLocalItemCommand
        => _createLocalItemCommand ??= new RelayCommand(() => CreateLocalItemAsync().Forget(), () => !_isCreatingLocalItem);

    /// <summary>名前を窓で聞いて作り、検索の写しへ1件足して、その商品ページを開く。窓を閉じたら何もしない。</summary>
    internal async Task CreateLocalItemAsync()
    {
        var model = new LocalItemNameDialogViewModel();
        if (!LocalItemNameDialogViewModel.Ask(model))
        {
            return;
        }

        _isCreatingLocalItem = true;
        RelayCommand.RaiseCanExecuteChanged();
        try
        {
            CommandResult result;
            try
            {
                result = await _services.Commands.ExecuteAsync(new UiCommand.CreateLocalItem(model.Name.Trim()));
            }
            catch (Exception exception)
            {
                // 押した操作の結果が出ないまま黙るのを避ける（書き込めなかった等。落とした URL の登録と同じ扱い）
                Core.Diagnostics.AppLog.Error("BOOTHに無い商品の登録", exception);
                Notice.Show(Core.Services.FailureText.Cause(exception), "登録できませんでした", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                return;
            }

            if (result is CommandResult.Failed failure)
            {
                Notice.Show(failure.Message, "登録できませんでした", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                return;
            }

            // 商品ができてから画像を入れる（未確定の登録と同じ順）。入らなかった分があっても登録は取り消さない
            var imagesFailed = result is CommandResult.ItemSaved withImages && model.LocalImages.Count > 0
                ? await LocalImageImport.AddAsync(_services.Commands, withImages.ItemId, model.LocalImages.Select(image => image.Path))
                : 0;

            // 自分が押して、作った物を見に行く操作なので、その場で商品ページへ移る（落とした URL の登録と違い、待ち時間が無い）。
            // 全件を読み直さず、検索の写しへ1件だけ足す（未確定の登録・落とした URL と同じ足し方）。画像を入れた後に読むのは、カードに画像を出すため
            // 付けられなかった物は黙って落とさない。商品ページを開けなかった時は、付けずに全部を数える
            var filesFailed = model.FilePaths.Count;
            IReadOnlyList<string> folderFailures = [.. model.FolderPaths.Select(_ => "商品ページを開けませんでした。")];
            if (result is CommandResult.ItemSaved saved && await _services.Store.Items.LoadAsync(saved.ItemId) is { } added)
            {
                Search.NoteItemSaved(added);
                RefreshCounts();
                ShowItem(added);

                // ファイルとフォルダは商品ページを開いてから、商品ページと同じ道で付ける（2026-12-07）。
                // 除外・ほかの商品が持つ時の問い、未確定にある物の片付け、読んでいる間の表示をそのまま使う。
                // フォルダを先にする：問いが無く、ファイルの問いで「その商品を開く」を選ぶとページを移るため
                if (CurrentItemPage is { } page && page.Item.Id == added.Id)
                {
                    folderFailures = await page.RegisterFoldersAsync(model.FolderPaths);
                    filesFailed = (await page.AttachFilesReportAsync(model.FilePaths)).Failed;
                }
            }

            var failedParts = new List<string>();
            if (imagesFailed > 0)
            {
                failedParts.Add($"画像 {imagesFailed} 枚を追加できませんでした。商品ページの「＋」から追加してください。");
            }

            // フォルダの理由はここで言う（商品ページの欄の文は、続けて付けるファイルの知らせで上書きされる）
            if (folderFailures.Count > 0)
            {
                failedParts.Add($"フォルダ {folderFailures.Count} 件を追加できませんでした。{folderFailures[0]}");
            }

            if (filesFailed > 0)
            {
                failedParts.Add($"ファイル {filesFailed} 件を追加できませんでした。理由は商品ページのファイルの欄に表示しています。");
            }

            if (failedParts.Count > 0)
            {
                Notice.Show(string.Join("\n", failedParts), "BOOTHに無い商品を登録",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            }
        }
        finally
        {
            _isCreatingLocalItem = false;
            RelayCommand.RaiseCanExecuteChanged();
        }
    }
}

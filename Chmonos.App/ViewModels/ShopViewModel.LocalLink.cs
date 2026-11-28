using Chmonos.App.Services;
using Chmonos.Core.Commands;

namespace Chmonos.App.ViewModels;

/// <summary>
/// ショップの画面：手元のショップ（<c>local-</c> の鍵）を BOOTH のショップへ紐付ける入口（ユーザ判断 2026-11-28）。
/// 裏は <see cref="UiCommand.LinkLocalShop"/>。BOOTH のショップでは出さない。
/// </summary>
public sealed partial class ShopViewModel
{
    private RelayCommand? _linkToBoothCommand;
    private bool _isLinking;
    private string _linkError = string.Empty;

    /// <summary>手元だけのショップか（紐付けのボタンを出す）。</summary>
    public bool IsLocalShop => Core.Models.LocalShopKey.IsLocal(Shop.Subdomain);

    public RelayCommand LinkToBoothCommand
        => _linkToBoothCommand ??= new RelayCommand(() => LinkToBoothAsync().Forget(), () => IsLocalShop && !_isLinking);

    /// <summary>紐付けられなかった理由（ボタンの下に1行で出す）。</summary>
    public string LinkError
    {
        get => _linkError;
        private set
        {
            if (SetField(ref _linkError, value))
            {
                OnPropertyChanged(nameof(HasLinkError));
            }
        }
    }

    public bool HasLinkError => _linkError.Length > 0;

    /// <summary>URL を窓で聞き、その鍵の商品を全部移して、移す先のショップを開く。窓を閉じたら何もしない。</summary>
    internal async Task LinkToBoothAsync()
    {
        if (!IsLocalShop || _isLinking)
        {
            return;
        }

        // 押し直したら前の失敗の1行は消す（窓をやめても残さない）
        LinkError = string.Empty;
        var model = new LocalShopLinkDialogViewModel(Name);
        if (!LocalShopLinkDialogViewModel.Ask(model))
        {
            return;
        }

        _isLinking = true;
        RelayCommand.RaiseCanExecuteChanged();
        try
        {
            // 待っているメモを先に書き切る。後から書かれると、移した後の元の鍵へメモが書き戻ってしまう
            await FlushPendingWritesAsync();

            CommandResult result;
            try
            {
                result = await _services.Commands.ExecuteAsync(new UiCommand.LinkLocalShop(Shop.Subdomain, model.Url.Trim()));
            }
            catch (Exception exception)
            {
                Core.Diagnostics.AppLog.Error("手元のショップの紐付け", exception);
                LinkError = Core.Services.FailureText.Cause(exception);
                return;
            }

            if (result is CommandResult.Failed failure)
            {
                LinkError = failure.Message;
                return;
            }

            if (result is not CommandResult.LocalShopLinked linked)
            {
                return;
            }

            var outcome = linked.Outcome;

            // 検索の写しを先に直す。移す先の画面は、その写しから数えて作られる
            var moved = new List<Core.Models.ItemRecord>();
            foreach (var id in outcome.MovedItemIds)
            {
                if (await _services.Store.Items.LoadAsync(id) is { } item)
                {
                    moved.Add(item);
                }
            }

            _main.Search.NoteItemsChanged(moved, keepSelection: true);
            _main.Search.NoteShopNotesChanged(outcome.Notes);
            await _main.ShowShopAsync(outcome.To);

            if (outcome.MemoKept || outcome.KeptNamespaces.Count > 0)
            {
                Notice.Show(KeptNoticeText(outcome), "BOOTHのショップに紐付けました",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            }
        }
        finally
        {
            _isLinking = false;
            RelayCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>移す先に既にあったので、元の手元のショップに残した物を知らせる文（名前空間の名前は出さない）。</summary>
    internal static string KeptNoticeText(Core.Services.LocalShopLinkOutcome outcome)
    {
        var lines = new List<string>();
        if (outcome.MemoKept)
        {
            lines.Add("移す先のショップに既にメモがあったので、元の手元のショップのメモは移さず、そのまま残しました。");
        }

        if (outcome.KeptNamespaces.Count > 0)
        {
            lines.Add("移す先のショップに既にあったので、ほかのソフトの情報の一部は移さず、元の手元のショップに残しました。");
        }

        return string.Join("\n\n", lines);
    }
}

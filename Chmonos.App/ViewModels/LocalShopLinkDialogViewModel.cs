namespace Chmonos.App.ViewModels;

/// <summary>
/// 手元のショップを BOOTH のショップへ紐付けるとき、ショップの URL を聞く小窓（ユーザ判断）。
/// 読めない URL はここでは断らない（読む規則は <see cref="Core.Services.LocalShopLinker.Plan"/> の1か所だけに置き、
/// 断った文はボタンの下の1行に出す）。空のままは押せない
/// </summary>
public sealed class LocalShopLinkDialogViewModel(string shopName) : ViewModelBase
{
    private string _url = string.Empty;

    /// <summary>窓の本文の1行目（どのショップの商品を移すか）。</summary>
    public string Message => $"「{shopName}」の商品をすべて、貼ったURLのBOOTHのショップへ移します。";

    /// <summary>移す物と、元へ戻せるか（押す前に言う。ui-dialogs.md「取り返しがつくか」）。</summary>
    public string Detail => "ショップの星・メモ・プラグインの情報も一緒に移します。まとめて元の手元のショップへ戻す操作はありません。";

    public string Url
    {
        get => _url;
        set
        {
            if (SetField(ref _url, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(CanCommit));
                OnPropertyChanged(nameof(CommitHint));
            }
        }
    }

    public bool CanCommit => _url.Trim().Length > 0;

    /// <summary>押せないときの理由（確定ボタンの吹き出し）。押せるときは空。</summary>
    public string CommitHint => CanCommit ? string.Empty : "ショップのURLを入れると押せます。";

    /// <summary>試験の差し替え口。窓を出すと答える人がいないので止まる（<see cref="LocalItemNameDialogViewModel.Intercept"/> と同じ）</summary>
    internal static Func<LocalShopLinkDialogViewModel, bool>? Intercept { get; set; }

    /// <summary>窓を出して聞く。確定したら true（URL は <see cref="Url"/>）。</summary>
    public static bool Ask(LocalShopLinkDialogViewModel model)
        => Intercept is { } intercept
            ? intercept(model)
            : new Views.LocalShopLinkDialog(model).ShowDialog() == true;
}

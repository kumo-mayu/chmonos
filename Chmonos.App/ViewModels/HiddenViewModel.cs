using System.Collections.ObjectModel;
using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 「隠したもの」の画面（ナビの「管理」。ユーザ判断 2026-12-11：設定から外して独立した画面にする。Gemini の画面のレビュー S2）。
/// 非表示にした商品・管理対象から除外したファイル・商品から外したファイルを並べ、ここから元に戻す。
/// 書く命令は前の設定の節と同じ（非表示の解除は <see cref="Core.Commands.UiCommand.UnhideItem"/>、除外と外したファイルは除外の一覧の共通部品）。
/// <para>
/// 非表示にした商品は、検索と同じカード・リストで出す（ユーザ判断 2026-11-18・案A）。カードの右クリックの宛先（<see cref="IItemCardHost"/>）はこの画面。
/// 書く命令は検索画面と同じ物を借り、「非表示にする」の所だけ「非表示を解除」に替える。
/// </para>
/// </summary>
public sealed class HiddenViewModel : ViewModelBase, IItemCardHost, ILeavingScreen
{
    private readonly AppServiceContainer _services;
    private readonly MainViewModel _main;
    private readonly CancellationTokenSource _leaving = new();
    private bool _isLoading = true;
    private string _hiddenNote = string.Empty;

    public HiddenViewModel(AppServiceContainer services, MainViewModel main)
    {
        _services = services;
        _main = main;
        LoadAsync().Forget();
    }

    public void OnLeaving() => _leaving.Cancel();

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetField(ref _isLoading, value);
    }

    /// <summary>非表示にした商品の行（カードとリストの両方の元。カードは見せるときに初めて作る）。</summary>
    public ObservableCollection<TagItemRow> HiddenItems { get; } = [];

    public bool HasHidden => HiddenItems.Count > 0;

    public string HiddenText => $"{HiddenItems.Count} 件";

    // 押した所ごと消える操作の結果は、その一覧の見出しの近くに出す（決まった事2）
    public string HiddenNote
    {
        get => _hiddenNote;
        private set => SetField(ref _hiddenNote, value);
    }

    private ManageItemView? _hiddenItemView;

    /// <summary>
    /// カードかリストか。画面の名前で覚える（タグの管理・属性の管理と同じ作り）。既定はカード：検索と同じ見え方で、何を隠したかが絵で分かる。
    /// **名前は設定の節だった頃の "settings-hidden" のまま**（変えると、利用者が選んでいたカード・リストと大きさが既定へ戻る）
    /// </summary>
    private ManageItemView HiddenItemView => _hiddenItemView ??= new ManageItemView(_services, "settings-hidden", () =>
    {
        OnPropertyChanged(nameof(IsCardMode));
        OnPropertyChanged(nameof(IsListMode));
    });

    // 一覧の右下の大きさのスライダー（ItemSizeBar）と切り替え（ItemViewModeSwitch）がこの名前で引く
    public bool IsCardMode => HiddenItemView.IsCardMode;

    public bool IsListMode => HiddenItemView.IsListMode;

    private RelayCommand? _showCards;
    private RelayCommand? _showList;

    public RelayCommand ShowCardsCommand => _showCards ??= new RelayCommand(() => HiddenItemView.Set(false));

    public RelayCommand ShowListCommand => _showList ??= new RelayCommand(() => HiddenItemView.Set(true));

    // ---- 除外したファイルと商品から外したファイル（open.md 171・ユーザ判断 2026-11-19） ----
    // どちらも除外の一覧の共通部品（ExclusionListViewModel）で、三角で畳み、既定は閉じ、見出しに件数を出す。
    // 開くまで行を作らない（除外は上限なく溜まる。5,000 件で設定を開くたびに 7 秒余り止まった。large-files-2026-09-30.md）

    private ExclusionListViewModel? _excludedList;
    private ExclusionListViewModel? _detachedList;

    /// <summary>管理対象から除外したファイル。解除すると、その場で未確定に戻す（ナビの件数も合わせる）。</summary>
    public ExclusionListViewModel ExcludedList => _excludedList ??= MakeExcludedList();

    /// <summary>
    /// 商品ページで「この商品から外す」を押したファイル。
    /// 外した記録が見えないと、なぜその商品へ紐付かないのかを探す場所が無くなる。
    /// </summary>
    public ExclusionListViewModel DetachedList => _detachedList ??= MakeDetachedList();

    private ExclusionListViewModel MakeDetachedList()
    {
        // 開閉の値を入れるのは作る時だけ。読み直すたびに入れると、探して見た目だけで開けた一覧（行を作る印は部品が立てる）が、
        // 1件戻した後の読み直しで畳んだ時の値へ戻り、残りの行が消えた（Codex 点検 2026-12-01 の 8）
        var list = ExclusionLifting.ForDetached(_services, LoadAsync);
        list.IsActive = s_detachedExpanded;
        return list;
    }

    private ExclusionListViewModel MakeExcludedList()
    {
        var list = ExclusionLifting.ForExcluded(_services, async () =>
        {
            await LoadAsync();

            // 未確定に戻したので、ナビの件数も合わせる
            _main.RefreshBadges();
        });
        list.IsActive = s_excludedExpanded;
        return list;
    }

    /// <summary>
    /// 欄を開いているか。既定は閉じる（開くまで行を作らない）。
    /// ほかの畳む欄と同じく、アプリを閉じるまで覚える（`docs/spec/ui-rules.md`。画面は開くたびに作り直される）。
    /// </summary>
    public bool IsExcludedExpanded
    {
        get => s_excludedExpanded;
        set
        {
            if (s_excludedExpanded != value)
            {
                s_excludedExpanded = value;
                ExcludedList.IsActive = value;
                OnPropertyChanged();
            }
        }
    }

    private static bool s_excludedExpanded;

    public bool IsDetachedExpanded
    {
        get => s_detachedExpanded;
        set
        {
            if (s_detachedExpanded != value)
            {
                s_detachedExpanded = value;
                DetachedList.IsActive = value;
                OnPropertyChanged();
            }
        }
    }

    private static bool s_detachedExpanded;

    // ---- 読み込み ----

    private async Task LoadAsync()
    {
        // 読めなかったときも「読み込み中」を下ろす
        try
        {
            var hidden = await _services.SettingsStore.LoadHiddenAsync();
            var excluded = await _services.SettingsStore.LoadExcludedAsync();
            var detached = await _services.SettingsStore.LoadDetachedAsync();
            _leaving.Token.ThrowIfCancellationRequested();

            RunOnUiThread(() =>
            {
                HiddenItems.Clear();
                foreach (var item in hidden)
                {
                    HiddenItems.Add(MakeHiddenRow(item.ItemId, item.Name));
                }

                ExcludedList.SetEntries(ExclusionLifting.Entries(excluded));
                DetachedList.SetEntries(ExclusionLifting.Entries(detached));
                OnPropertyChanged(nameof(HasHidden));
                OnPropertyChanged(nameof(HiddenText));
            });
        }
        catch (OperationCanceledException) when (_leaving.IsCancellationRequested)
        {
            // 画面を離れた。読み込みの続きは誰も見ない
        }
        finally
        {
            RunOnUiThread(() => IsLoading = false);
        }
    }

    /// <summary>
    /// 検索の写しにある商品なら絵と店の名前を付けて行にする。写しに無ければ（検索をまだ読んでいない）名前だけの行。
    /// 画面のスレッドで呼ぶ（検索の写しを読むため）
    /// </summary>
    private TagItemRow MakeHiddenRow(string itemId, string name)
    {
        var item = _main.Search.FindItem(itemId);
        var thumbnail = item is null
            ? null
            : new ModificationRowBuilder(_services, _main.Thumbnails, new Dictionary<string, Core.Models.ItemRecord>()).ItemThumbnailPath(item);
        return new TagItemRow
        {
            ItemId = itemId,
            Name = name,
            ShopName = item?.Booth.Shop?.Name ?? string.Empty,
            ThumbnailPath = thumbnail,
            Thumbnails = _main.Thumbnails,
            CardFactory = () => _main.Search.CardFor(itemId),
            OpenCommand = new RelayCommand(() =>
            {
                OpeningItem?.Invoke();
                OpenHiddenAsync(itemId).Forget();
            }),
        };
    }

    private async Task OpenHiddenAsync(string itemId)
    {
        if (await _services.Store.Items.LoadAsync(itemId) is { } item)
        {
            _main.ShowItem(item);
        }
    }

    private async Task UnhideAsync(string itemId)
    {
        await _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.UnhideItem(itemId));
        HiddenNote = "非表示を解除しました。検索に戻ります。";
        await LoadAsync();
        _main.Search.ReloadAsync().Forget();
    }

    // ---- カードの操作（検索画面と同じ・IItemCardHost） ----

    /// <summary>
    /// 商品ページへ移る直前。戻ったときに流した位置を戻すため、画面へ今の位置を覚えさせる（open.md 50）。
    /// この画面は開くたびに作り直されるので、位置はアプリを閉じるまで持つ静的な値に置く
    /// </summary>
    public event Action? OpeningItem;

    /// <summary>戻ったときに戻す流した位置。1回戻したら捨てる（ナビから開き直したときは先頭から）。</summary>
    internal static double? PendingScrollOffset { get; set; }

    public void OpenItem(ItemCardViewModel card)
    {
        OpeningItem?.Invoke();
        _main.ShowItem(card.Item);
    }

    public void OpenBooth(ItemCardViewModel? card) => _main.Search.OpenBooth(card);

    public Task ToggleFavoriteAsync(ItemCardViewModel card) => _main.Search.ToggleFavoriteAsync(card);

    public CardMenuCommands MenuCommands => _menuCommands ??= CardMenuCommands.BorrowedFrom(_main.Search) with
    {
        HideItemCommand = new RelayCommand(parameter =>
        {
            if (parameter is ItemCardViewModel card)
            {
                UnhideAsync(card.Item.Id).Forget();
            }
        }),
        HideItemHeader = "非表示を解除",
    };

    private CardMenuCommands? _menuCommands;
}

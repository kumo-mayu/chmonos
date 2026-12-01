using System.Collections.ObjectModel;
using System.IO;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;

namespace Chmonos.App.ViewModels;

/// <summary>要確認1件。既読は消さずに残すので、状態も持つ。</summary>
public sealed class NotificationRow : ViewModelBase
{
    private bool _isRead;

    public required NotificationRecord Record { get; init; }

    public required string KindText { get; init; }

    public string Title => Record.Title;

    public string Detail => Record.Detail;

    public string? ItemId => Record.ItemId;

    public bool HasItem => !string.IsNullOrEmpty(Record.ItemId);

    /// <summary>
    /// 保管した通知の行か（ユーザ案 2026-11-10：読むだけ）。既読の丸と行のボタンを出さず、読んだ行の薄さも掛けない
    /// （保管した物は全部が既読か解消済みなので、薄くしても何も見分けられない）。
    /// 束に分けずに新しい順に並べるので、何が起きた知らせかを日時の前に種類（<see cref="KindText"/>）で言う
    /// </summary>
    public bool IsArchived { get; init; }

    /// <summary>
    /// 行の頭の商品の絵（ユーザ指示 2026-10-06「通知画面にもアイコンが必要だろう」）。商品を指さない知らせは null で、絵の列ごと出さない
    /// （束は種類ごとなので、同じ束の中で頭がずれることはない。種類の絵を置いても束の見出しと同じことを言うだけ）。
    /// </summary>
    public ResultThumbnail? Picture { get; init; }

    /// <summary>
    /// 変わったところ1つ。**前の値も出す**（ユーザ指示 2026-09-18：価格・文言・バリエーション数は
    /// 「変化」なので、後の値だけでは何が起きたか分からない）。前が無いもの（足された見出しなど）は後だけ
    /// </summary>
    /// <remarks>
    /// 説明文の見出しの変更は、変わった行（<see cref="Lines"/>）を持つときはその行を出し、頭の抜き出し（<see cref="Text"/>）は出さない（メモ13-②）。
    /// 抜き出しは前後とも頭の70字なので、見出しの後ろの方が変わると「同じ → 同じ」に見えていた
    /// </remarks>
    public sealed record DiffRow(string Field, string Text)
    {
        public IReadOnlyList<ChangedLineRow> Lines { get; init; } = [];

        /// <summary>札に入り切らなかった行の数（「ほか n 行」）。無ければ空。</summary>
        public string MoreText { get; init; } = string.Empty;
    }

    /// <summary>
    /// 行の中身。**どの種別も同じ札で出す**（ユーザ指示 2026-09-18：商品ページの変更だけが札で、
    /// ほかの束は薄い1行だった）。変化を持つ知らせは変わったところを1つずつ、
    /// 持たない知らせは「見出し：中身」を1枚の札にする
    /// </summary>
    /// <remarks>
    /// 一度作ったら控える。記録は作った後に変わらない（init のみ）のに、読まれるたびに作り直していて、
    /// 札の数を見る <see cref="HasCards"/> と一覧の結び付けで1行につき2回以上組み立てていた
    /// </remarks>
    public IReadOnlyList<DiffRow> Cards => _cards ??= BuildCards();

    private IReadOnlyList<DiffRow>? _cards;

    private IReadOnlyList<DiffRow> BuildCards()
    {
        if (Record.Diffs.Count > 0)
        {
            return Record.Diffs.Select(ToCard).ToList();
        }

        if (Detail.Length == 0)
        {
            return [];
        }

        // 「消えたバリエーション：支援版（旧）」のように、見出しと中身に分けて書いてある
        var separator = Detail.IndexOf('：');
        return separator > 0
            ? [new DiffRow(Detail[..separator], Detail[(separator + 1)..])]
            : [new DiffRow(string.Empty, Detail)];
    }

    private static DiffRow ToCard(NotificationDiff diff)
    {
        var lines = ChangedLines.From(diff);
        if (lines.HasAny)
        {
            var (rows, more) = lines.ForCard();
            return new DiffRow(diff.Field, string.Empty) { Lines = rows, MoreText = more };
        }

        // 価格はバリエーションごとの値段があれば、商品ページの行と同じ「名前 ¥前 → ¥今」を1行ずつ（メモ27-⑤）。
        // 商品の価格の文字は一番安い値段だけで、高い方だけが変わると「¥ 500~ → ¥ 500~」になる
        if (diff.Prices is { Count: > 0 } prices)
        {
            return new DiffRow(diff.Field, string.Join("\n", prices.Select(Core.Services.BoothChanges.PriceChangeText)));
        }

        return new DiffRow(
            diff.Field,
            diff.Before is { Length: > 0 } before
                ? $"{before} → {diff.After ?? "（無し）"}"
                : diff.After ?? string.Empty);
    }

    public bool HasCards => Cards.Count > 0;

    /// <summary>更新履歴の変化など、注目度の高いもの。見落とすと困る側。</summary>
    public bool IsStrong => Record.IsStrong;

    /// <summary>知らせた状況がもう無いもの。用は済んでいるが、何が起きていたかは残す。</summary>
    public bool IsResolved => Record.IsResolved;

    /// <summary>
    /// この通知を片付けるための操作（ユーザ指示 2026-09-18）。
    /// 「確認した」では何も直らないので、種類ごとに直しに行ける道を1つ足す
    /// </summary>
    public string ActionText { get; init; } = string.Empty;

    /// <summary>押す前に、何がどうなるかを言う（取り返しが付くかも書く）。</summary>
    public string ActionTip { get; init; } = string.Empty;

    /// <summary>
    /// 行のボタン（zipで登録し直す・商品情報を取り直す）の途中経過と失敗。押した行の近くに出す（2026-10-03 のユーザの方針）。
    /// 終わると一覧を読み直して行を作り直すので、入れ物は知らせのID単位で持ち主（<see cref="InboxViewModel"/>）が渡す
    /// </summary>
    public AreaNotice ActionNotice { get; init; } = new();

    public bool HasAction => ActionText.Length > 0;

    /// <summary>
    /// 行のボタンを、乗せなくても出すか（ユーザ判断 2026-11-19・open 144：「zipで登録し直す」はいつも見せる）。
    /// 前は行に乗せた時だけ出したので、zip を入手したと読んでも、登録し直せることに気付けなかった
    /// </summary>
    public bool ShowsActionAlways => HasAction && Record.Kind == NotificationKind.ArchiveFoundForFolder;

    /// <summary>乗せた時の並びに出すか（いつも出す物は、そちらに二重に並べない）。</summary>
    public bool ShowsActionOnHover => HasAction && !ShowsActionAlways;

    public RelayCommand? ActionCommand { get; set; }

    /// <summary>
    /// 手で直す物（食い違ったJSON・読めない商品の記録）の場所。押すとエクスプローラで開く（ユーザ指示 2026-11-18）。
    /// 直し方は人が決める（こちらから書き換えない）ので、直す道の代わりにファイルへの道を足す。無ければ空
    /// </summary>
    public string RevealPath { get; init; } = string.Empty;

    public bool HasReveal => RevealPath.Length > 0;

    public RelayCommand? RevealCommand { get; set; }

    /// <summary>
    /// 受信箱なので、いつ起きたかは「どれくらい前か」で読む（ユーザ指示 2026-09-18）。重ねた知らせは最後に変わった日時で言う。
    /// 正確な日時はツールチップ（<see cref="CreatedTip"/>）に置く
    /// </summary>
    public string CreatedText
    {
        get
        {
            var span = DateTimeOffset.Now - Record.LastChangedAt;
            return span switch
            {
                { TotalMinutes: < 1 } => "たった今",
                { TotalHours: < 1 } => $"{(int)span.TotalMinutes}分前",
                { TotalDays: < 1 } => $"{(int)span.TotalHours}時間前",
                { TotalDays: < 7 } => $"{(int)span.TotalDays}日前",
                _ => Record.LastChangedAt.ToString("yyyy-MM-dd"),
            };
        }
    }

    /// <summary>未読のうちに変化を重ねた知らせは、最初と最後の日時を並べる（何日にわたって変わったかが読めるように）。</summary>
    public string CreatedTip => Record.UpdatedAt is { } updated
        ? $"{Record.CreatedAt:yyyy-MM-dd HH:mm} 〜 {updated:yyyy-MM-dd HH:mm}"
        : Record.CreatedAt.ToString("yyyy-MM-dd HH:mm");

    public bool IsRead
    {
        get => _isRead;
        set
        {
            if (SetField(ref _isRead, value))
            {
                OnPropertyChanged(nameof(ReadButtonText));
                OnPropertyChanged(nameof(ReadButtonName));
                ReadChanged?.Invoke(this);
            }
        }
    }

    /// <summary>
    /// 商品を指して通知の画面を開いたとき、その商品の行か（地の色と左の縦線で強調する）。
    /// 画面にいる間ずっと立てておく（ユーザ決定 2026-10-05：数秒で消すと、目を離した人がまた探すことになる）
    /// </summary>
    public bool IsTarget
    {
        get => _isTarget;
        set => SetField(ref _isTarget, value);
    }

    private bool _isTarget;

    public string ReadButtonText => IsRead ? "未読に戻す" : "既読にする";

    /// <summary>
    /// 既読の丸の、読み上げ・自動操作の名前。丸は行ごとに並ぶので、どの行の物かを入れる。
    /// 今押すと起きることを言う（丸は切り替えのボタンで、読み上げは状態を「オン・オフ」としか言わない）。
    /// 語は画面の「すべて既読にする」「未読のみ」に合わせる
    /// </summary>
    public string ReadButtonName => ReadNameFor(Title, IsRead);

    internal static string ReadNameFor(string title, bool isRead) => isRead ? $"{title}を未読に戻す" : $"{title}を既読にする";

    public event Action<NotificationRow>? ReadChanged;

    public RelayCommand? OpenItemCommand { get; set; }
}

/// <summary>種別ごとの束。何が起きた話なのかで分けて読む。</summary>
public sealed class NotificationGroup : ViewModelBase
{
    /// <summary>種別ごとに畳んだかを覚える。読み直しや「未読のみ」の切り替えで束を作り直すので、行の側には置けない。</summary>
    private static readonly Dictionary<NotificationKind, bool> Collapsed = [];

    public required NotificationKind Kind { get; init; }

    /// <summary>
    /// 束を畳めるようにする（ユーザ指示 2026-09-18）。種類が8つあり、1種類が何十件にもなるので、
    /// 開いたままだと他の種類が画面の外に出る
    /// </summary>
    public bool IsExpanded
    {
        get => !Collapsed.GetValueOrDefault(Kind);
        set
        {
            if (IsExpanded == value)
            {
                return;
            }

            Collapsed[Kind] = !value;
            OnPropertyChanged();
        }
    }

    public required string KindText { get; init; }

    public required string Description { get; init; }

    /// <summary>束の行。組み直しでは差分だけを出し入れする（<see cref="CollectionSync"/>）。</summary>
    public ObservableCollection<NotificationRow> Rows { get; } = [];

    public int UnreadCount => Rows.Count(row => !row.IsRead && !row.IsResolved);

    /// <summary>
    /// 束の件数は、行に出る札と同じ色・同じ言葉で出す（ユーザ指示 2026-09-18）。
    /// 「4 件（未読 4）」の一続きの小さな文字では、何件あって何を先に読むのかが掴めなかった
    /// </summary>
    public string TotalText => $"{Rows.Count} 件";

    public bool HasUnread => UnreadCount > 0;

    public string UnreadText => $"未読 {UnreadCount}";

    /// <summary>まだ読んでいない重要（行の「重要」の札の数）。</summary>
    public int StrongCount => Rows.Count(row => row.IsStrong && !row.IsRead);

    public bool HasStrong => StrongCount > 0;

    /// <summary>この束にある、指した商品の行の数（出ている行だけで数える。「未読のみ」で出ない行を数えると、開いても何も無い）。</summary>
    public int TargetCount => Rows.Count(row => row.IsTarget);

    /// <summary>
    /// 束の見出しの「この商品 n」を出すか。「商品ページの変更」の束は、見出しを画面の上に合わせて自動で送る先なので印は要らない。
    /// 畳んでいても見えるようにして、ほかの束にも同じ商品の通知があることを知らせる
    /// </summary>
    public bool HasTarget => TargetCount > 0 && Kind != NotificationKind.ItemUpdated;

    public string TargetText => $"この商品 {TargetCount}";

    public string TargetToolTip => $"開いた商品の通知が、この種類に {TargetCount} 件あります。";

    public string StrongText => $"重要 {StrongCount}";

    public int ResolvedCount => Rows.Count(row => row.IsResolved);

    public bool HasResolved => ResolvedCount > 0;

    public string ResolvedText => $"解消済み {ResolvedCount}";

    /// <summary>この束だけをまとめて既読にする（ユーザ判断 2026-09-18：束ごとにあれば十分）。</summary>
    public RelayCommand? MarkGroupReadCommand { get; set; }

    /// <summary>
    /// 既読にしても行は消さない方針なので、束の側の件数は自分で数え直す必要がある。
    /// ここが黙って古いままだと「未読 1」と出たまま未読が無い、という嘘になる。
    /// </summary>
    public void RefreshCount()
    {
        foreach (var name in new[]
        {
            nameof(UnreadCount), nameof(HasUnread), nameof(UnreadText),
            nameof(StrongCount), nameof(HasStrong), nameof(StrongText),
            nameof(ResolvedCount), nameof(HasResolved), nameof(ResolvedText),
            nameof(TargetCount), nameof(HasTarget), nameof(TargetText), nameof(TargetToolTip),

            // 束は組み直しで使い回すので、行の数も変わり得る
            nameof(TotalText),
        })
        {
            OnPropertyChanged(name);
        }
    }
}

/// <summary>
/// 要確認の平らな一覧の1行（仮想化の単位）。
///
/// 束の中に行を入れ子にした一覧は、見えていない行まで全部作る（知らせ1000件で開くのに約7秒固まった。2026-09-24）。
/// 束の見出しと行を1本に並べて仮想化し、束の枠（角丸・左右の線・束の間の余白）は行ごとに描き分ける。
/// <see cref="IsLast"/> は束の最後の行か（畳んだ束では見出し）で、そこだけ枠の下を閉じる。
/// </summary>
public abstract class InboxLine : ViewModelBase
{
    private bool _isLast;

    public bool IsLast
    {
        get => _isLast;
        set => SetField(ref _isLast, value);
    }
}

/// <summary>束の見出しの行。見た目の結び先は束そのもの。</summary>
public sealed class InboxHeadLine(NotificationGroup group) : InboxLine
{
    public NotificationGroup Group { get; } = group;
}

/// <summary>知らせ1件の行。見た目の結び先は知らせの行そのもの。</summary>
public sealed class InboxRowLine(NotificationRow row) : InboxLine
{
    public NotificationRow Row { get; } = row;
}

/// <summary>
/// 要確認画面。「今すぐ困らないが知っておきたいこと」の受信箱。
///
/// 未確定や編集が「残っている作業量」なのに対し、こちらは「新しく起きたこと」。
/// 確認しても消さずに既読にするのは、見たことと無かったことを分けるため。
/// </summary>
public sealed class InboxViewModel : ViewModelBase
{
    private readonly AppServiceContainer _services;
    private readonly MainViewModel _main;

    /// <summary>「取り込み中に n 件増えました」の1行を出すために見る。</summary>
    public MainViewModel Main => _main;

    private List<NotificationRow> _all = [];
    private bool _unreadOnly;
    private string _statusText = string.Empty;

    /// <summary>開いたら送る先の商品。送ったら忘れる（読み直すたびに同じ所へ戻されないように）。</summary>
    private string? _focusItemId;

    /// <summary>
    /// 指して開いた商品。送る（<see cref="_focusItemId"/>）のと違い、画面にいる間は持ち続ける
    /// （読み直し・「未読のみ」の切り替えで行が作り直されても、強調と束の中の並びが外れないように）。
    /// 画面を離れれば画面ごと作り直されるので消える
    /// </summary>
    private readonly string? _targetItemId;

    private InboxLine? _focusLine;

    /// <summary>
    /// 画面がそこまで送る行。一覧は仮想化していて、行の部品は見えている分しか無いので、
    /// 送るのは一覧を持つ画面（View）が行う。送ったら View が null に戻す
    /// </summary>
    public InboxLine? FocusLine
    {
        get => _focusLine;
        set => SetField(ref _focusLine, value);
    }

    /// <param name="archive">保管した通知の見方で開く（戻る・進むで開き直すとき）。見方・月・選んでいた商品と種類・「商品名で絞る」の中身を持つ。</param>
    public InboxViewModel(AppServiceContainer services, MainViewModel main, string? focusItemId = null, ArchiveOpening? archive = null)
    {
        _services = services;
        _main = main;
        _focusItemId = focusItemId;
        _targetItemId = string.IsNullOrEmpty(focusItemId) ? null : focusItemId;

        _unreadOnly = services.UiState.InboxUnreadOnly;

        MarkAllReadCommand = new RelayCommand(() => MarkAllReadAsync().Forget(), () => UnreadCount > 0);
        RefreshCommand = new RelayCommand(() => ReloadAsync().Forget());
        // 見方の切り替えは画面の履歴に積む（ユーザ案 2026-11-10「戻るで今の通知へ」）。Alt+←・マウスの戻るで今の通知へ戻れるように、
        // 同じ画面の中で差し替えずに、見方を決めた通知の画面を開き直す
        ShowArchiveCommand = new RelayCommand(main.ShowInboxArchive);
        LeaveArchiveCommand = new RelayCommand(main.ShowInbox);

        if (archive is { } open)
        {
            // 保管した通知の見方では今の通知を並べないので、読み込みと検出は走らせない（今の通知へ戻るときに開き直す）
            Archive = new InboxArchiveViewModel(_services, CreateArchivedRow, open);
            return;
        }

        ReloadAsync().Forget();
    }

    /// <summary>
    /// 保管した通知の見方（ユーザ案 2026-11-10）。null なら今の通知。ナビは「通知」のままで、見た目は同じ画面の中の切り替え。
    /// 見方を変えるときは通知の画面を開き直して履歴に積む（<see cref="MainViewModel.ShowInboxArchive"/>）
    /// </summary>
    public InboxArchiveViewModel? Archive { get; }

    public bool IsArchiveMode => Archive is not null;

    /// <summary>上の段の「保管した通知」。</summary>
    public RelayCommand ShowArchiveCommand { get; }

    /// <summary>保管した通知の見方の「← 通知に戻る」。</summary>
    public RelayCommand LeaveArchiveCommand { get; }

    public ObservableCollection<NotificationGroup> Groups { get; } = [];

    /// <summary>
    /// 画面に並べる平らな一覧（先頭は状況の1行を出すこの画面そのもの、続いて束の見出しと行）。
    /// 束と行の出し入れのたびに差分で寄せる（<see cref="CollectionSync"/>）。仮想化しているので、
    /// 作られるのは見えている行だけ
    /// </summary>
    public ObservableCollection<object> Lines { get; } = [];

    /// <summary>戻る・進むで来たときに当てる一覧の位置（U4・ユーザ判断 2026-12-01）。読み出しと当てるのは View（<c>ListAnchorKeeper</c>）。</summary>
    public ListPositionSlot ListPosition { get; } = new();

    private readonly Dictionary<NotificationGroup, InboxHeadLine> _headLines = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<NotificationRow, InboxRowLine> _rowLines = new(ReferenceEqualityComparer.Instance);

    public RelayCommand MarkAllReadCommand { get; }

    public RelayCommand RefreshCommand { get; }

    public int TotalCount => _all.Count;

    /// <summary>ナビのバッジと数え方を揃える（解消済みは一覧に出ないので数えない）。</summary>
    public int UnreadCount => _all.Count(row => !row.IsRead && !row.IsResolved);

    public string HeaderText => UnreadCount > 0
        ? $"未読 {UnreadCount} 件 / 全 {TotalCount} 件"
        : $"全 {TotalCount} 件・未読なし";

    /// <summary>
    /// 上の帯の一言。既読にしても消えないのは、全件が「通知に残す件数」を超えるまで（超えると既読・解消済みの古い方から保管庫へ移す。
    /// 未読は移さない。<c>NotificationService.PruneAsync</c>）。件数は設定の値を出す
    /// </summary>
    public string RetentionText => $"既読の通知は、{_services.Settings.NotificationRetentionCount} 件を超えると古い方から「保管した通知」へ移ります";

    public bool IsEmpty => Groups.Count == 0;

    public string EmptyText => _all.Count == 0
        ? "通知はありません"
        : "未読はありません";

    /// <summary>既定は未読のみ。溜まった既読に埋もれると「新しく起きたこと」が読めない。</summary>
    public bool UnreadOnly
    {
        get => _unreadOnly;
        set
        {
            if (SetField(ref _unreadOnly, value))
            {
                Rebuild();

                // 開き直すたびに既定へ戻るのが面倒だったので覚える（ユーザ判断 2026-09-18）
                var unreadOnly = value;
                _main.SaveUiStateAsync(state => state with { InboxUnreadOnly = unreadOnly }).Forget();
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set
        {
            if (SetField(ref _statusText, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    public bool HasStatus => StatusText.Length > 0;

    /// <summary>
    /// 行のボタンが成功した結果（行が片付くので、行の近くには出せない）。一覧の見出しのすぐ下の1行。
    /// 画面を開いたときの検出の結果（<see cref="StatusText"/>）とは別の入れ物：あちらは今の置き場に残す
    /// </summary>
    public AreaNotice ListNotice { get; } = new();

    /// <summary>行の知らせの入れ物。一覧を読み直すと行は作り直されるので、知らせのID単位で持ち越す。</summary>
    private readonly Dictionary<string, AreaNotice> _rowNotices = [];

    private AreaNotice RowNoticeFor(string id)
    {
        if (!_rowNotices.TryGetValue(id, out var notice))
        {
            notice = new AreaNotice();
            _rowNotices[id] = notice;
        }

        return notice;
    }

    /// <summary>
    /// 開くたびに、マスタに無い分類を参照しているitemを探し直してから読む。
    /// マスタのJSONは手で書き換えられるので、その食い違いはここでしか気付けない。
    /// </summary>
    public async Task ReloadAsync()
    {
        var detected = 0;
        try
        {
            // 見つけた物は知らせとして書くので、書き込みの道（保存先を運ぶ間の門）を通す
            if (await _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.DetectOrphanReferences())
                is Core.Commands.CommandResult.Counted counted)
            {
                detected = counted.Count;
            }
        }
        catch (Exception exception) when (exception is IOException or System.Text.Json.JsonException)
        {
            // 検出に失敗しても、既にある通知は読めるようにする
        }

        try
        {
            // 読めない商品の記録も開くたびに見直す（起動の後に壊れた物も出し、直った物を解消済みにする）。
            // 展開先の削除が読めない記録で止まったとき「通知の画面から直せます」と案内しているので、開けば必ず並ぶようにする
            await _services.Commands.ExecuteAsync(new Core.Commands.UiCommand.DetectUnreadableItems());
        }
        catch (IOException)
        {
            // 見直せなくても、既にある通知は読めるようにする
        }

        // 知らせのファイル（上限2000件で約1MB）は裏で読む。前は画面のスレッドで同期で読んでいた。
        // 開き直しが重なったら、最後に頼んだ読みだけを当てる（先に頼んだ古い一覧で上書きしない）
        var turn = ++_loadTurn;
        var (records, restorable) = await Task.Run(() =>
        {
            var loaded = _services.Notifications.Load();

            // 読めない商品の行のボタン（控えに戻すか、BOOTH から作り直すか）は、控えが使えるかで決まる。控えを読むので裏で見る
            var withCopy = loaded
                .Where(record => record.Kind == NotificationKind.UnreadableItem && !record.IsResolved)
                .Select(record => UnreadableItemId(record))
                .Where(_services.Store.Items.HasUsableCopy)
                .ToHashSet(StringComparer.Ordinal);
            return (loaded, withCopy);
        });

        RunOnUiThread(() =>
        {
            if (turn != _loadTurn)
            {
                return;
            }

            _restorable = restorable;
            Load(records);
            FocusRequestedItem();

            // 検出で通知が増えることがあるので、ナビの件数も数え直す
            _main.RefreshBadges();

            if (detected > 0)
            {
                StatusText = $"一覧に無いユーザータグを参照している商品を {detected} 件見つけました。";
            }
        });
    }

    /// <summary>知らせの読み込みの番号。画面のスレッドだけが触る。</summary>
    private int _loadTurn;

    /// <summary>読めない商品の記録のうち、戻せる控えがある商品ID（読み込むたびに見直す）。</summary>
    private HashSet<string> _restorable = new(StringComparer.Ordinal);

    /// <summary>読めない商品の記録の知らせの ID から商品IDを取る（<c>unreadable-item:{商品ID}</c>）。</summary>
    internal static string UnreadableItemId(NotificationRecord record)
        => record.Id.StartsWith(Core.Services.NotificationService.UnreadableItemPrefix, StringComparison.Ordinal)
            ? record.Id[Core.Services.NotificationService.UnreadableItemPrefix.Length..]
            : record.Id;

    private void Load(IReadOnlyList<NotificationRecord> records)
    {
        foreach (var row in _all)
        {
            row.ReadChanged -= OnRowReadChanged;
        }

        _all = records
            .OrderByDescending(record => record.LastChangedAt)
            .Select(CreateRow)
            .ToList();

        Rebuild();
    }

    /// <summary>
    /// 頼まれた商品の「商品ページの変更」の束を開き、その見出しを画面の上へ送らせる。
    /// 指した商品の行は束の先頭に寄せてある（<see cref="Rebuild"/>）ので、見出しを上に合わせれば見出しと行が一緒に見える。
    /// 行そのものを送ると行は画面の端に来て、周りが見えなかった
    /// </summary>
    private void FocusRequestedItem()
    {
        if (_focusItemId is not { } itemId)
        {
            return;
        }

        _focusItemId = null;
        var group = Groups.FirstOrDefault(candidate => candidate.Kind == NotificationKind.ItemUpdated);
        if (group is null || !group.Rows.Any(row => row.ItemId == itemId))
        {
            // 「商品ページの変更」の束に無いなら、「この商品 n」の印が付いた最初の束へ送る
            // （印だけ見えて、送られた先には何も無い、という食い違いを作らない。ユーザ判断 2026-10-05）
            group = Groups.FirstOrDefault(candidate => candidate.HasTarget);
            if (group is null)
            {
                return;
            }
        }

        group.IsExpanded = true;
        if (_headLines.TryGetValue(group, out var head))
        {
            FocusLine = head;
        }
    }

    private NotificationRow CreateRow(NotificationRecord record)
    {
        var row = new NotificationRow
        {
            Record = record,
            KindText = KindLabel(record.Kind),
            IsRead = record.IsRead,
            ActionText = ActionLabel(record, _restorable),
            ActionTip = ActionTip(record, _restorable),
            ActionNotice = RowNoticeFor(record.Id),
            Picture = PictureOf(record),
            RevealPath = RevealTarget(record, _services.Store.Paths.Root),
        };

        row.ReadChanged += OnRowReadChanged;
        row.OpenItemCommand = new RelayCommand(() => OpenItemAsync(row.ItemId).Forget(), () => row.HasItem);
        row.ActionCommand = new RelayCommand(() => ActAsync(row).Forget(), () => row.HasAction);
        row.RevealCommand = new RelayCommand(() => RevealAsync(row).Forget(), () => row.HasReveal);

        return row;
    }

    /// <summary>
    /// 手で直す必要がある物の場所（保存先の中）。食い違ったJSONは知らせの本文の最初に挙げたファイル（複数あっても1つ。
    /// 同じ保存先のフォルダなので、開いた先で並びのファイルも見える）、読めない商品の記録はその商品のJSON。
    /// 解消済みの行・ほかの種類は空（開く先が無い）。控え（items/.prev）とよけた先（items/_broken）は同じ items の中
    /// </summary>
    internal static string RevealTarget(NotificationRecord record, string storePath)
    {
        if (record.IsResolved)
        {
            return string.Empty;
        }

        if (record.Kind == NotificationKind.UnreadableItem)
        {
            return Path.Combine(storePath, "items", $"{UnreadableItemId(record)}.json");
        }

        if (record.Kind == NotificationKind.HandEditMismatch)
        {
            // 本文の行は「・{ファイル}：{食い違い}」（HandEditCheck を書き出す NotificationService）
            var first = record.Detail.Split('\n').FirstOrDefault(line => line.StartsWith('・'));
            var colon = first?.IndexOf('：') ?? -1;
            if (first is not null && colon > 1)
            {
                // 「items/」のようなフォルダはそのまま開く。末尾の区切りは落とす（付いたままだと、開く先の照らし合わせで別の物に見える）
                return Path.Combine(storePath, first[1..colon].TrimEnd('/').Replace('/', Path.DirectorySeparatorChar));
            }

            return storePath;
        }

        return string.Empty;
    }

    private static async Task RevealAsync(NotificationRow row)
    {
        // 開く先（ファイル・フォルダ）が無ければ親を、親も無ければ false（Shell.TryRevealAsync）
        if (!await Chmonos.App.Services.Shell.TryRevealAsync(row.RevealPath))
        {
            row.ActionNotice.Warn("開く場所が見つかりませんでした。");
        }
    }

    /// <summary>
    /// 保管した通知の行。今の通知と同じ形（題・札・絵・日時）で、読むだけ：既読の切り替えと行のボタンは付けない（ユーザ案 2026-11-10）。
    /// 商品ページを開くのは読む操作なので残す（戻ると保管した通知の同じ月に戻る）
    /// </summary>
    private NotificationRow CreateArchivedRow(NotificationRecord record)
    {
        var row = new NotificationRow
        {
            Record = record,
            KindText = KindLabel(record.Kind),
            IsRead = record.IsRead,
            IsArchived = true,
            Picture = PictureOf(record),
        };

        row.OpenItemCommand = new RelayCommand(() => OpenArchivedItemAsync(row.ItemId).Forget(), () => row.HasItem);
        return row;
    }

    /// <summary>保管した通知から商品を開く。商品が無いときは言うだけで、保管した通知は書き換えない（今の通知と違い、解消済みにする先が無い）。</summary>
    private async Task OpenArchivedItemAsync(string? itemId)
    {
        if (itemId is null)
        {
            return;
        }

        if (await _services.Store.Items.LoadAsync(itemId) is { } item)
        {
            _main.ShowItem(item);
            return;
        }

        Archive?.Notice.Warn("この商品は見つかりませんでした。商品IDを変えたか、管理対象から除外した可能性があります。");
    }

    /// <summary>
    /// 行の頭の商品の絵。作り方は取り込みの探した結果の行と同じ（見えた行だけが記録を読み、絵は枠の大きさに縮めて読む）。
    /// 読めない記録の知らせは商品を指す（<see cref="NotificationRecord.ItemId"/> は持たない）ので、絵は控えから決める。
    /// 題が `{商品ID}.json` のとき（控えが無い・読めない）は名前が分からないので、頭文字の代わりに「?」
    /// </summary>
    private ResultThumbnail? PictureOf(NotificationRecord record)
    {
        if (record.Kind == NotificationKind.UnreadableItem)
        {
            var itemId = UnreadableItemId(record);
            var name = string.Equals(record.Title, $"{itemId}.json", StringComparison.Ordinal) ? null : record.Title;
            return ResultThumbnail.ForItem(_services, _main.Thumbnails, itemId, name, fromCopy: true);
        }

        return string.IsNullOrEmpty(record.ItemId)
            ? null
            : ResultThumbnail.ForItem(_services, _main.Thumbnails, record.ItemId, record.Title);
    }

    /// <summary>種類ごとの「ここを直す」。直す道が無い種類（商品ページの変更など）は空。</summary>
    internal static string ActionLabel(NotificationRecord record, IReadOnlySet<string> restorable) => record.Kind switch
    {
        NotificationKind.UnreadableItem => UnreadableAction(record, restorable) switch
        {
            UnreadableFix.RestoreCopy => "1つ前の版に戻す",
            UnreadableFix.Rebuild => "BOOTHから作り直す",
            _ => string.Empty,
        },
        NotificationKind.OrphanTag => "タグの管理を開く",
        // 「展開フォルダの登録を外す」では押すまで何が起きるか想像が付かなかった（ユーザ指摘 2026-09-18）。
        // 押した後どうなるか（zipの方でこの商品を数える）を名乗る
        NotificationKind.ArchiveFoundForFolder => "zipで登録し直す",
        NotificationKind.ItemBackOnBooth or NotificationKind.OrphanVariationLink
            or NotificationKind.VariationBackOnBooth => "商品情報を取り直す",
        NotificationKind.UnfinishedOperation => UnfinishedAction(record) switch
        {
            UnfinishedFix.Resume => "今すぐ続ける",
            UnfinishedFix.Retry => "もう一度操作する",
            _ => string.Empty,
        },
        _ => string.Empty,
    };

    /// <summary>途中で止まった操作の行で出す直し方（open 145）。</summary>
    internal enum UnfinishedFix
    {
        None,

        /// <summary>記録が残っていて、続きを今済ませられる（「次に起動したときに、もう一度続けます」の行）。</summary>
        Resume,

        /// <summary>内容が変わって当てずにやめた。前の値を入れてその操作の窓を開く（自動では当てない）。</summary>
        Retry,
    }

    /// <summary>
    /// 途中で止まった操作の行のボタン（ユーザ判断 2026-11-19・open 145）。「保存先に書き込めませんでした」の行は、
    /// 操作は済んでいて次の起動で確かめるだけなので出さない。値を持たない古い知らせにも「もう一度操作する」は出さない
    /// （題の文から名前を読み戻すと、名前に区切りの文字が入ったときに違う物を入れてしまう）
    /// </summary>
    internal static UnfinishedFix UnfinishedAction(NotificationRecord record)
    {
        if (record.Kind != NotificationKind.UnfinishedOperation || record.IsResolved)
        {
            return UnfinishedFix.None;
        }

        if (record.Retry is not null)
        {
            return UnfinishedFix.Retry;
        }

        return record.Detail == Core.Services.PendingOperationRunner.FailedDetail ? UnfinishedFix.Resume : UnfinishedFix.None;
    }

    internal static string ActionTip(NotificationRecord record, IReadOnlySet<string> restorable) => record.Kind switch
    {
        NotificationKind.UnreadableItem => UnreadableAction(record, restorable) switch
        {
            UnreadableFix.RestoreCopy => "壊れたファイルはitems\\_brokenフォルダに残します。",
            UnreadableFix.Rebuild => "BOOTHに問い合わせます。タグやメモは戻りません。",
            _ => string.Empty,
        },
        NotificationKind.OrphanTag => "タグの管理を開きます。消えたユーザータグを作り直すか、商品から外せます。",
        NotificationKind.ArchiveFoundForFolder =>
            "展開したフォルダの代わりにzipで数えます。ファイルは削除しません。",
        NotificationKind.ItemBackOnBooth or NotificationKind.OrphanVariationLink
            or NotificationKind.VariationBackOnBooth =>
            "BOOTHから商品情報を取り直します。"
            + "\n商品のファイルはダウンロードしません。",
        NotificationKind.UnfinishedOperation => UnfinishedAction(record) switch
        {
            UnfinishedFix.Resume => "止まった所から、この操作の続きを今行います。",
            UnfinishedFix.Retry => "前と同じ内容を入れて、操作の画面を開きます。",
            _ => string.Empty,
        },
        _ => string.Empty,
    };

    /// <summary>読めない商品の記録の行で出す直し方。</summary>
    internal enum UnreadableFix
    {
        None,
        RestoreCopy,
        Rebuild,
    }

    /// <summary>
    /// 読めない商品の記録の行のボタン（ユーザ判断 2026-10-05）。控えが使えれば控えに戻す（タグ・メモまで戻る）。
    /// 使えなければ BOOTH から作り直す。BOOTH に無い商品（仮ID）は作り直す元が無いので出さない。解消済みの行にも出さない
    /// </summary>
    internal static UnreadableFix UnreadableAction(NotificationRecord record, IReadOnlySet<string> restorable)
    {
        if (record.IsResolved)
        {
            return UnreadableFix.None;
        }

        var itemId = UnreadableItemId(record);
        if (restorable.Contains(itemId))
        {
            return UnreadableFix.RestoreCopy;
        }

        return LocalItemId.IsLocal(itemId) ? UnreadableFix.None : UnreadableFix.Rebuild;
    }

    /// <summary>確認の窓の文（1行目に何が起きるか、続けて取り返し）。</summary>
    internal static string UnreadableConfirmText(string itemId, UnreadableFix fix) => fix == UnreadableFix.RestoreCopy
        ? $"{itemId}.jsonを、アプリが最後に保存した版に戻します。\n"
            + "壊れたファイルはitems\\_brokenフォルダに残します。"
        : $"商品 {itemId} の情報をBOOTHから取り直して、記録を作り直します。\n"
            + "タグ・メモ・購入記録などは戻りません。手元のファイルは、そのフォルダを取り込み直すと付け直します。\n"
            + "壊れたファイルはitems\\_brokenフォルダに残します。";

    /// <summary>直し終えた知らせ（行は解消済みになって片付くので、一覧の見出しの近くへ出す）。</summary>
    internal static string UnreadableDoneText(string itemId, UnreadableFix fix) => fix == UnreadableFix.RestoreCopy
        ? $"{itemId}.jsonを1つ前の版に戻しました。壊れたファイルはitems\\_brokenフォルダに残してあります。"
        : $"商品 {itemId} をBOOTHから作り直しました。手元のファイルは、そのフォルダを取り込み直すと付け直します。";

    private async Task FixUnreadableAsync(NotificationRow row)
    {
        var fix = UnreadableAction(row.Record, _restorable);
        if (fix == UnreadableFix.None || _isRefreshing)
        {
            return;
        }

        var itemId = UnreadableItemId(row.Record);
        var caption = fix == UnreadableFix.RestoreCopy ? "1つ前の版に戻す" : "BOOTHから作り直す";
        if (Services.Notice.Show(
                UnreadableConfirmText(itemId, fix),
                caption,
                System.Windows.MessageBoxButton.OKCancel,
                System.Windows.MessageBoxImage.Question,
                System.Windows.MessageBoxResult.Cancel) != System.Windows.MessageBoxResult.OK)
        {
            return;
        }

        // 作り直しは BOOTH へ2回以上問い合わせるので数秒かかる。待つ間の2度押しで同じ商品を2回作らせない
        _isRefreshing = true;
        row.ActionNotice.Show(fix == UnreadableFix.RestoreCopy ? "1つ前の版に戻しています…" : "BOOTHから作り直しています…");
        try
        {
            var result = await _services.Commands.ExecuteAsync(fix == UnreadableFix.RestoreCopy
                ? new UiCommand.RestoreItemCopy(itemId)
                : new UiCommand.RebuildItemFromBooth(itemId));

            if (result is CommandResult.Failed failed)
            {
                row.ActionNotice.Warn(failed.Message);
            }
            else
            {
                row.ActionNotice.Clear();
                ListNotice.Show(UnreadableDoneText(itemId, fix));

                // 読めなかった商品は検索の写しに居ないので、1件の差し替えではなく読み直して並べる
                _main.ReloadLibraryAsync().Forget();
            }

            await ReloadAsync();
        }
        catch (Exception exception)
        {
            Core.Diagnostics.AppLog.Error("通知からの読めない商品の記録の直し", exception);
            row.ActionNotice.Warn($"直せませんでした。{Core.Services.FailureText.Cause(exception)}");
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    /// <summary>途中で止まった操作の行のボタン（open 145）。</summary>
    private async Task FixUnfinishedAsync(NotificationRow row)
    {
        switch (UnfinishedAction(row.Record))
        {
            case UnfinishedFix.Resume:
                await ResumeUnfinishedAsync(row);
                return;

            case UnfinishedFix.Retry:
                await RetryUnfinishedAsync(row, row.Record.Retry!);
                return;
        }
    }

    /// <summary>
    /// 押した行の記録だけ、続きを今行う。続きは BOOTH へ問い合わせず、何件もの商品を書き換えることがあるので、
    /// 待つ間の2度押しで同じ記録を2本走らせない（続きの側も、この起動で走っている記録は飛ばす）
    /// </summary>
    private async Task ResumeUnfinishedAsync(NotificationRow row)
    {
        if (_isRefreshing)
        {
            return;
        }

        var operationId = row.Record.Id[Core.Services.PendingOperationRunner.NotificationPrefix.Length..];
        _isRefreshing = true;
        row.ActionNotice.Show("続きを行っています…");
        try
        {
            var result = await _services.Commands.ExecuteAsync(new UiCommand.ResumePendingOperations(operationId));
            if (result is CommandResult.Failed failed)
            {
                row.ActionNotice.Warn(failed.Message);
            }
            else
            {
                var after = (await Task.Run(_services.Notifications.Load))
                    .FirstOrDefault(record => record.Id == row.Record.Id);
                var text = ResumeOutcomeText(result is CommandResult.Counted { Count: 0 }, after);
                if (text is null)
                {
                    row.ActionNotice.Warn("続けられませんでした。次に起動したときに、もう一度続けます。");
                }
                else
                {
                    row.ActionNotice.Clear();
                    ListNotice.Show(text);
                }

                // 続きは何件もの商品のタグ・属性・IDを書き換える。検索の写しを1件ずつ差し替えず、読み直す
                _main.ReloadLibraryAsync().Forget();
            }

            await ReloadAsync();
        }
        catch (Exception exception)
        {
            Core.Diagnostics.AppLog.Error("通知からの止まった操作の続き", exception);
            row.ActionNotice.Warn($"続けられませんでした。{Core.Services.FailureText.Cause(exception)}");
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    /// <summary>「今すぐ続ける」の後に一覧の見出しの近くへ出す文。続けられずに行が残ったら null（行の近くに出す）。</summary>
    internal static string? ResumeOutcomeText(bool nothingLeft, NotificationRecord? after)
    {
        if (nothingLeft)
        {
            // 記録がもう無ければ、続ける側が知らせを解消済みにしている。解消されずに残るのは、起動時の続きが今その記録を当てている間
            return after is { IsResolved: false, Retry: null }
                ? "今、続きを進めています。少し待ってから見てください。"
                : "続きはもう済んでいました。";
        }

        return after switch
        {
            null or { IsResolved: true } => "止まっていた操作の続きを済ませました。",
            { Retry: not null } => "止まった後に内容が変わっていたので、続きは行いませんでした。",
            _ => null,
        };
    }

    /// <summary>
    /// 前と同じ値を入れて、その操作の窓を開く（ユーザ判断 2026-11-19：自動では当てない）。窓は今の中身で最初から行うので、
    /// 統合の確かめや移す内容の下見もふつうに押したときと同じに出る。相手がもう無ければ窓を開かずに言う
    /// </summary>
    private async Task RetryUnfinishedAsync(NotificationRow row, OperationRetry retry)
    {
        switch (retry.Kind)
        {
            case PendingOperationKind.ChangeItemId when retry.FromId is { } fromId:
            {
                var item = await _services.Store.Items.LoadAsync(fromId);
                if (item is null)
                {
                    row.ActionNotice.Warn("元の商品がもう無いので、操作し直せません。");
                    return;
                }

                // 商品ページの「IDを変える」と同じく、取り込みの検出を待つ間は開かない（検出の書き込みと取り合う・U8）
                if (_main.IsAwaitingDetection(fromId))
                {
                    row.ActionNotice.Warn("取り込みの途中なので、終わってから押してください。");
                    return;
                }

                _main.ShowItem(item);
                if (_main.CurrentViewModel is ItemViewModel page)
                {
                    await page.ChangeIdAsync(prefillToId: retry.ToId);
                }

                return;
            }

            case PendingOperationKind.RenameUserTag when retry.Top is { } top && retry.NewName is { } newName:
            {
                _main.ShowTagManage();
                if (_main.CurrentViewModel is TagManageViewModel tags
                    && !(retry.Sub is { } sub
                        ? await tags.RetryRenameSubAsync(top, sub, newName)
                        : await tags.RetryRenameAsync(top, newName)))
                {
                    tags.ListNotice.Warn($"「{retry.Sub ?? top}」がもう無いので、名前を変更し直せません。");
                }

                return;
            }

            case PendingOperationKind.RenameAttribute when retry.OldName is { } oldName && retry.NewName is { } newName:
            {
                _main.ShowAttributeManage();
                if (_main.CurrentViewModel is AttributeManageViewModel attributes
                    && !await attributes.RetryRenameAsync(oldName, newName))
                {
                    attributes.ListNotice.Warn($"「{oldName}」がもう無いので、名前を変更し直せません。");
                }

                return;
            }
        }
    }

    private async Task ActAsync(NotificationRow row)
    {
        switch (row.Record.Kind)
        {
            case NotificationKind.UnreadableItem:
                await FixUnreadableAsync(row);
                return;

            case NotificationKind.OrphanTag:
                _main.ShowTagManage();
                return;

            case NotificationKind.UnfinishedOperation:
                await FixUnfinishedAsync(row);
                return;

            case NotificationKind.ArchiveFoundForFolder:
                // 通知のIDに、外したいフォルダの場所が入っている（archive-found:{パス}）
                if (row.ItemId is { } itemId && row.Record.Id.Split(':', 2) is [_, { Length: > 0 } path] && !_isRefreshing)
                {
                    // zipを付けるところまでやる（ユーザ判断 2026-09-18）。大きいzipはハッシュに数秒かかるので、
                    // 待つ間の2度押しで同じzipを2回読ませない（「商品情報を取り直す」と同じ守り・40b3863）
                    _isRefreshing = true;
                    row.ActionNotice.Show("zipを読んで登録しています…");
                    try
                    {
                        await SwapFolderForArchiveAsync(itemId, path, row.ActionNotice);
                    }
                    catch (Exception exception)
                    {
                        // 受けないと「zipを読んで登録しています…」のまま残り、止まったように見えた
                        Core.Diagnostics.AppLog.Error("通知からのzipでの登録しなおし", exception);
                        row.ActionNotice.Warn($"登録し直せませんでした。{Core.Services.FailureText.Cause(exception)}");
                    }
                    finally
                    {
                        _isRefreshing = false;
                    }
                }

                return;

            case NotificationKind.ItemBackOnBooth:
            case NotificationKind.OrphanVariationLink:
            case NotificationKind.VariationBackOnBooth:
                if (row.ItemId is { } target && !_isRefreshing)
                {
                    // 取り直しは1.5秒の間隔を空けて並ぶので数秒かかる。待つ間の2度押しで同じ商品を2回取りに行かせない
                    _isRefreshing = true;
                    row.ActionNotice.Show("商品情報を取り直しています…");
                    try
                    {
                        var result = await _services.Commands.ExecuteAsync(new UiCommand.RefreshItem(target));

                        // 前は結果を見ずに「取り直しました」と出していたので、商品ページが消えていても成功に見えた。
                        // 失敗は行が残るので行の近くへ、成功は行が片付くので一覧の見出しの近くへ
                        if (result is CommandResult.Failed failed)
                        {
                            row.ActionNotice.Warn(failed.Message);
                        }
                        else
                        {
                            row.ActionNotice.Clear();
                            ListNotice.Show("BOOTHの商品ページから情報を取り直しました。");
                        }

                        await NoteItemChangedAsync(target);
                        await ReloadAsync();
                    }
                    catch (Exception exception)
                    {
                        // 受けないと「取り直しています…」のまま残り、止まったように見えた
                        Core.Diagnostics.AppLog.Error("通知からの商品情報の取り直し", exception);
                        row.ActionNotice.Warn($"取り直せませんでした。{Core.Services.FailureText.Cause(exception)}");
                    }
                    finally
                    {
                        _isRefreshing = false;
                    }
                }

                return;
        }
    }

    /// <summary>
    /// 書き換えた商品を読み直して検索へ渡す。検索の一覧は読み込んだ写しを持っているので、知らせないと
    /// 全件の読み直しまでカードと所持・容量の絞り込みが古いままだった（点検 2026-09-29）。全件は読み直さない（2000件で数秒かかる）
    /// </summary>
    private async Task NoteItemChangedAsync(string itemId)
    {
        if (await _services.Store.Items.LoadAsync(itemId) is { } item)
        {
            _main.Search.NoteItemChanged(item);
        }
    }

    /// <summary>流れ（命令・窓・結果の文）は商品ページの黄色の枠と共有する（<see cref="ArchiveSwapFlow"/>）。ここでは結果の置き場所だけを決める。</summary>
    private async Task SwapFolderForArchiveAsync(string itemId, string path, AreaNotice rowNotice)
    {
        var result = await ArchiveSwapFlow.RunAsync(_services.Commands, itemId, path);
        if (result.OpenItemId is { } open)
        {
            rowNotice.Clear();
            await OpenItemAsync(open);
            return;
        }

        // 登録できたら行が片付くので、結果は一覧の見出しの近くへ。できなかったときは行が残るので、押した行の近くへ
        if (result.Done)
        {
            rowNotice.Clear();
            ListNotice.Show(result.Text);
        }
        else if (result.Text.Length > 0)
        {
            rowNotice.Warn(result.Text);
        }
        else
        {
            // 窓でやめた。何も書いていないので読み直さない
            rowNotice.Clear();
            return;
        }

        await NoteItemChangedAsync(itemId);

        // 付け直した相手の商品も外した印が付いたので、検索の写しに知らせる（容量・所持の絞り込みが古いまま残らないように）
        foreach (var holder in result.TakenFrom)
        {
            await NoteItemChangedAsync(holder.ItemId);
        }

        ArchiveSwapFlow.NoteRelinked(_main, result);
        await ReloadAsync();
    }

    /// <summary>「商品情報を取り直す」か「zipで登録し直す」が走っているか。どちらも数秒かかるので、終わるまで次を受けない</summary>
    private bool _isRefreshing;

    /// <summary>
    /// 行に「既読」の印を付けるが、**行からの知らせは受け取らない**（ユーザ判断 2026-09-21・P16）。
    ///
    /// まとめて既読は保存を1回で済ませてあるので、行ごとの知らせで1件ずつ書き直させない。
    /// 「外して・立てて・付け直す」を2か所に書いていたので、作法をここ1つに寄せた。
    /// </summary>
    private void MarkReadWithoutEcho(NotificationRow row)
    {
        row.ReadChanged -= OnRowReadChanged;
        row.IsRead = true;
        row.ReadChanged += OnRowReadChanged;
    }

    private void OnRowReadChanged(NotificationRow row)
    {
        // **保存を待ってから数え直す。**待たずに数えると、ナビのバッジだけ1つ古い数が残った
        // （ユーザ指摘 2026-09-18：バッジ12・画面11）
        SaveReadAsync(row).Forget();

        OnPropertyChanged(nameof(UnreadCount));
        OnPropertyChanged(nameof(HeaderText));
        RelayCommand.RaiseCanExecuteChanged();

        // 未読のみ表示のときは、読んだものがその場で消えると気持ちよくないので、
        // 一覧の組み直しはしない（次に開いたときに整理される）。
        // 代わりに、束の見出しの件数だけ数え直す。
        foreach (var group in Groups)
        {
            group.RefreshCount();
        }
    }

    private async Task SaveReadAsync(NotificationRow row)
    {
        await _services.Commands.ExecuteAsync(new UiCommand.SetNotificationRead(row.Record.Id, row.IsRead));
        _main.RefreshBadges();
    }

    /// <summary>束の中の未読だけを既読にする。全部既読にするより、読んだ範囲を素直に言える</summary>
    private async Task MarkGroupReadAsync(NotificationGroup group)
    {
        var ids = group.Rows.Where(row => !row.IsRead).Select(row => row.Record.Id).ToList();
        if (ids.Count == 0)
        {
            return;
        }

        await _services.Commands.ExecuteAsync(new UiCommand.MarkNotificationsRead(ids));

        foreach (var row in group.Rows.Where(row => !row.IsRead))
        {
            MarkReadWithoutEcho(row);
        }

        group.RefreshCount();
        OnPropertyChanged(nameof(UnreadCount));
        OnPropertyChanged(nameof(HeaderText));
        _main.RefreshBadges();
        RelayCommand.RaiseCanExecuteChanged();
    }

    private async Task MarkAllReadAsync()
    {
        await _services.Commands.ExecuteAsync(new UiCommand.MarkAllNotificationsRead());

        foreach (var row in _all.Where(row => !row.IsRead))
        {
            MarkReadWithoutEcho(row);
        }

        OnPropertyChanged(nameof(UnreadCount));
        OnPropertyChanged(nameof(HeaderText));
        _main.RefreshBadges();
        Rebuild();
    }

    private async Task OpenItemAsync(string? itemId)
    {
        if (itemId is null)
        {
            return;
        }

        var record = await _services.Store.Items.LoadAsync(itemId);
        if (record is not null)
        {
            _main.ShowItem(record);
            return;
        }

        // 商品IDを付け替えたり商品を消しても通知は書き換えないので、宛先が無いことがある。
        // 黙って何も起きないと壊れたように見えるので言う（ユーザ判断 2026-09-18）。
        // 宛先が無い通知は、もう手当てのしようがないので解消済みにする
        // 宛先の無い知らせは解消済みにして一覧から消えるので、行の近くではなく一覧の見出しの近くへ
        ListNotice.Warn("この商品は見つかりませんでした。商品IDを変えたか、管理対象から除外した可能性があります。この通知は解消済みにしました。");

        // 知らせのファイルは画面のスレッドで読まない
        var ids = await Task.Run(() => _services.Notifications.Load()
            .Where(notification => notification.ItemId == itemId && !notification.IsResolved)
            .Select(notification => notification.Id)
            .ToList());

        await _services.Commands.ExecuteAsync(new UiCommand.ResolveNotifications(ids));
        await ReloadAsync();
    }

    private void Rebuild()
    {
        // 解消済みは用が済んでいるので、未読のみの表示には出さない
        var rows = _unreadOnly
            ? _all.Where(row => !row.IsRead && !row.IsResolved).ToList()
            : _all;

        // 束と行は差分だけを出し入れする。この一覧は仮想化していない（束の枠が行をまたいで1枚の札になっている）ので、
        // 丸ごと作り直すと「未読のみ」を切り替えるたび・まとめて既読にするたびに全部の行の部品を作り直していた
        var target = new List<NotificationGroup>();
        foreach (var group in rows
            // アプリ全体の話（取得できる情報の形式の変化）は、商品1件ごとの話と並べない。
            // ナビの「設定」の上の帯で知らせる（ユーザ判断 2026-09-18）
            .Where(row => row.Record.Kind is not (NotificationKind.PageStructureChanged or NotificationKind.ProfileFilesUnreadable))
            .GroupBy(row => row.Record.Kind)
            // 重要が混ざっている種類を先に、その次は新しい知らせがある種類から（ユーザ判断 2026-09-18）。
            // 種類の宣言順では、何から読めばよいかが伝わらなかった
            .OrderByDescending(group => group.Any(row => row.IsStrong && !row.IsRead))
            .ThenByDescending(group => group.Max(row => row.Record.LastChangedAt))
            .ThenBy(group => group.Key))
        {
            var built = Groups.FirstOrDefault(existing => existing.Kind == group.Key);
            if (built is null)
            {
                var created = new NotificationGroup
                {
                    Kind = group.Key,
                    KindText = KindLabel(group.Key),
                    Description = KindDescription(group.Key),
                };

                created.MarkGroupReadCommand = new RelayCommand(
                    () => MarkGroupReadAsync(created).Forget(),
                    () => created.UnreadCount > 0);

                // 畳む・開くで、平らな一覧の行を出し入れする
                created.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(NotificationGroup.IsExpanded))
                    {
                        RebuildLines();
                    }
                };
                built = created;
            }

            // 指した商品の行を束の先頭に寄せる（未読を先、あとは今の新しい順のまま）。
            // どの束でも先頭にしておけば、束を開いたときにその商品の行がいちばん上に来る
            foreach (var row in group)
            {
                row.IsTarget = _targetItemId is not null && row.ItemId == _targetItemId;
            }

            var ordered = _targetItemId is null
                ? group.ToList()
                : group.OrderBy(row => row.IsTarget ? (row.IsRead ? 1 : 0) : 2).ToList();
            CollectionSync.Apply(built.Rows, ordered);
            built.RefreshCount();
            target.Add(built);
        }

        CollectionSync.Apply(Groups, target);
        RebuildLines();

        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(UnreadCount));
        OnPropertyChanged(nameof(HeaderText));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
        RelayCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// 束の並びと開き具合から、平らな一覧を組み直す。行の器は使い回すので、同じ束・同じ知らせには同じ行を渡す
    /// （差し替えると、見えている行の部品が作り直される）。
    /// </summary>
    private void RebuildLines()
    {
        var target = new List<object> { this };
        var usedHeads = new HashSet<NotificationGroup>(ReferenceEqualityComparer.Instance);
        var usedRows = new HashSet<NotificationRow>(ReferenceEqualityComparer.Instance);

        foreach (var group in Groups)
        {
            if (!_headLines.TryGetValue(group, out var head))
            {
                head = new InboxHeadLine(group);
                _headLines[group] = head;
            }

            usedHeads.Add(group);
            target.Add(head);
            InboxLine last = head;

            if (group.IsExpanded)
            {
                foreach (var row in group.Rows)
                {
                    if (!_rowLines.TryGetValue(row, out var line))
                    {
                        line = new InboxRowLine(row);
                        _rowLines[row] = line;
                    }

                    usedRows.Add(row);
                    line.IsLast = false;
                    target.Add(line);
                    last = line;
                }
            }

            head.IsLast = ReferenceEquals(last, head);
            last.IsLast = true;
        }

        // 消えた束・知らせの行は持ち続けない（読み直しのたびに溜まる）
        foreach (var gone in _headLines.Keys.Where(group => !usedHeads.Contains(group)).ToList())
        {
            _headLines.Remove(gone);
        }

        foreach (var gone in _rowLines.Keys.Where(row => !usedRows.Contains(row)).ToList())
        {
            _rowLines.Remove(gone);
        }

        CollectionSync.Apply(Lines, target);
    }

    internal static string KindLabel(NotificationKind kind) => kind switch
    {
        // 見出しはユーザ指定（2026-09-18）。何が起きたかを名詞で言い切る
        NotificationKind.ItemUpdated => "商品ページの変更",
        NotificationKind.OrphanTag => "タグの参照切れ",
        NotificationKind.OrphanVariationLink => "消えたバリエーション",
        NotificationKind.VariationBackOnBooth => "復活したバリエーション",
        NotificationKind.PageStructureChanged => "取得できる情報の形式の変化",
        NotificationKind.ProfileFilesUnreadable => "変換ツールのプロファイルの読み取り",
        NotificationKind.ArchiveFoundForFolder => "zipを入手した",
        NotificationKind.ItemBackOnBooth => "非公開商品の復活",
        NotificationKind.UnpackedFilesImported => "展開先のファイルを取り込んだ",
        NotificationKind.HandEditMismatch => "手で直したJSONの食い違い",
        NotificationKind.UnreadableItem => "読めない商品の記録",
        NotificationKind.UnfinishedOperation => "途中で止まった操作",
        _ => "その他",
    };

    private static string KindDescription(NotificationKind kind) => kind switch
    {
        NotificationKind.ItemUpdated => "取得し直したときに内容が変わっていたものです。",
        NotificationKind.OrphanTag => "タグの管理・属性の管理から消えたか名前が変わったものを、商品がまだ参照しています。",
        NotificationKind.OrphanVariationLink => "手元のファイルや購入の記録が指すバリエーションが、BOOTH側から消えました。",
        NotificationKind.VariationBackOnBooth => "消えていたバリエーションが、BOOTHにまた出てきました。",
        NotificationKind.ProfileFilesUnreadable => "変換ツールのプロファイルを読み取れなくなったかもしれません。",
        NotificationKind.PageStructureChanged => "BOOTHの情報の形式が変わったかもしれません。対応アバターの検出と検索に使える情報が減ります。",
        NotificationKind.ArchiveFoundForFolder => "展開したフォルダとzipの両方を登録しています。片方の登録を外すまで、同じ中身を二重に数えます。",
        NotificationKind.ItemBackOnBooth => "非公開と見なしていた商品が、BOOTHでまた見えるようになりました。",
        NotificationKind.UnpackedFilesImported => "自動で始めた取り込みで、zipを展開したフォルダの中のファイルを取り込みました。元のzipの方で持ち直せます。",
        NotificationKind.HandEditMismatch => "手で直したJSONに、同じ名前の重複や、ファイル名と商品IDの食い違いがあります。JSONを開いて直してください。",
        NotificationKind.UnreadableItem => "itemsフォルダの商品の記録が壊れていて読めません。読めない間、その商品は検索に表示されません。",
        NotificationKind.UnfinishedOperation => "IDや名前の変更で、途中で止まったり、記録を残せなかったりした操作です。",
        _ => string.Empty,
    };
}

using System.Collections.ObjectModel;
using System.IO;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Resolution;
using Chmonos.Core.Scanning;
using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

// ResolveViewModel の画面に並べる行と小さな入れ物（技術的負債 4-1：画面のクラスのファイルから分けた。中身は変えていない）

/// <summary>未確定ファイル1件。一覧に並べる分の情報だけを持つ。</summary>
public sealed class UnresolvedRow : ViewModelBase
{
    private bool _isSelected;

    public required UnresolvedFile File { get; init; }

    /// <summary>一括操作の対象。一覧の選択（＝今見ているもの）とは別に持つ。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetField(ref _isSelected, value))
            {
                SelectionChanged?.Invoke();
            }
        }
    }

    public event Action? SelectionChanged;

    private string _queueBadge = string.Empty;
    private string _queueFailure = string.Empty;
    private bool _isSearching;

    /// <summary>登録の列での様子の札（「登録待ち 2番目」「登録中」「登録に失敗」）。列にいなければ空（メモ60）。</summary>
    public string QueueBadge => _queueBadge;

    public bool HasQueueBadge => _queueBadge.Length > 0;

    /// <summary>登録できなかった理由（札「登録に失敗」の吹き出し）。失敗していなければ空。</summary>
    public string QueueFailure => _queueFailure;

    public bool IsQueueFailed => _queueFailure.Length > 0;

    private string _registeringTip = string.Empty;

    /// <summary>
    /// 札に乗せたときの吹き出し。失敗した行は理由、待っている・走っている行は、どの商品として登録するか（ユーザ判断 2026-10-05）。
    /// 札だけでは何の商品として登録されるのか分からず、登録を押した後に取り違えに気づけなかった
    /// </summary>
    public string QueueTip => _queueFailure.Length > 0 ? _queueFailure : _registeringTip;

    public bool HasQueueTip => QueueTip.Length > 0;

    /// <summary>自動検索が今この行の分を探しているか（札「検索中」）。</summary>
    public bool IsSearching => _isSearching;

    /// <summary>列と検索の様子を入れる。画面が列の知らせを受けるたびに全部の行へ入れ直す（行は読み直しで作り直される）。</summary>
    internal void SetQueueState(string badge, string failure, bool isSearching, string registeringTip = "")
    {
        if (_registeringTip != registeringTip)
        {
            _registeringTip = registeringTip;
            OnPropertyChanged(nameof(QueueTip));
            OnPropertyChanged(nameof(HasQueueTip));
        }

        if (_queueBadge != badge)
        {
            _queueBadge = badge;
            OnPropertyChanged(nameof(QueueBadge));
            OnPropertyChanged(nameof(HasQueueBadge));
        }

        if (_queueFailure != failure)
        {
            _queueFailure = failure;
            OnPropertyChanged(nameof(QueueFailure));
            OnPropertyChanged(nameof(IsQueueFailed));
            OnPropertyChanged(nameof(QueueTip));
            OnPropertyChanged(nameof(HasQueueTip));
        }

        if (_isSearching != isSearching)
        {
            _isSearching = isSearching;
            OnPropertyChanged(nameof(IsSearching));
        }
    }

    public required string FileName { get; init; }

    public required string SizeText { get; init; }

    public required string DirectoryText { get; init; }

    /// <summary>
    /// 配布物を展開した中身で、元のzipが手元に無いとみなせるか（「展開元のzipファイルが無いフォルダ」）。
    /// 元のzipが残っていれば false——zipで登録すればよく、フォルダで片付ける話ではない。
    /// </summary>
    public bool IsArchiveContent { get; init; }

    /// <summary>そう判断した理由。押し付けにならないよう根拠を見せる。</summary>
    public string? ContentReason { get; init; }

    /// <summary>展開物の根とみなしたフォルダ（目印の見つかった一番外側）。</summary>
    public string? ProductFolder { get; init; }

    /// <summary>
    /// zipが無い展開物の根。左の束・まとめて扱う単位・フォルダのまま登録する先を、このフォルダ1つに揃える
    /// （ユーザ判断 2026-09-17 案A：束はファイルが直接入っているフォルダ、登録先は目印から遡ったフォルダで食い違い、1つの展開物がサブフォルダごとに割れていた）。
    /// zipが無い展開物でなければ null。
    /// </summary>
    public string? UnpackRoot { get; init; }

    /// <summary>
    /// 展開元のzip。エクスプローラーの「すべて展開」が中のファイルに残した記録から分かる
    /// （zipを消した後でも、展開先を別のドライブへ移した後でも残る）。分からなければ null。
    /// </summary>
    public ArchiveOrigin? Origin { get; init; }

    public bool HasOrigin => Origin is not null;

    /// <summary>展開した中身で、元のzipが今もディスクにあるか（zip自身の行は false）。あれば「元zipで登録」を出す。</summary>
    public bool HasOriginZip { get; init; }

    private bool _isOriginZipListed;

    /// <summary>
    /// 元のzipの行が今の未確定の一覧にあるか。画面の側が一覧の増減のたびに引き直す（行は一覧を知らない）。
    /// 一覧に無いと「元zipで登録」を押しても選ぶ先が無い。
    /// </summary>
    public bool IsOriginZipListed
    {
        get => _isOriginZipListed;
        set
        {
            if (SetField(ref _isOriginZipListed, value))
            {
                OnPropertyChanged(nameof(CanTreatAsOriginZip));
            }
        }
    }

    /// <summary>左の一覧の「元zipで登録」を出すか。元のzipがディスクにあり、かつ未確定の一覧にもある。</summary>
    public bool CanTreatAsOriginZip => HasOriginZip && _isOriginZipListed;

    /// <summary>zipを展開した中身（zip自身ではない）か。束にならず1行で出るときに「展開元」を添える。</summary>
    public bool IsExpandedContent => HasOrigin && !IsOriginArchive;

    /// <summary>
    /// 一覧で束ねる単位。元zipが分かれば元zip、分からなければフォルダ。
    /// zipは配布された単位そのもので、中身はたいてい1商品。フォルダは展開の仕方次第で
    /// 1つのzipが何か所にも割れる（友人のデータで元zip 12 本のうち 6 本が複数のフォルダに割れていた）
    /// </summary>
    public string GroupKey => IsOriginArchive
        ? "zip|" + File.Paths[0]
        : Origin?.ArchiveName ?? UnpackRoot ?? DirectoryText;

    /// <summary>
    /// このファイルが元のzipそのものか。**zip自身は束に入れない**——元zipの束の中にそのzipが入っていると、
    /// 束が何をまとめているのか分かりにくかった（ユーザ指摘 2026-09-17）。zip自身は1件の束（畳まずに1行で出る）にし、
    /// 並びでその直後に「そのzipを展開した中身」の束を置く。
    /// 鍵の頭の「zip|」はパスに入らない文字で、中身の束の鍵（zipの名前）やフォルダの鍵とぶつからない。
    /// </summary>
    public bool IsOriginArchive => Origin is { } origin
        && File.Paths.Count > 0
        && string.Equals(origin.ArchivePath, File.Paths[0], StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 登録の単位の鍵。未確定の件数はこれで数える（ユーザ指示 2026-09-29：登録する回数を想像できるように）。
    /// まとめて扱う単位（<see cref="ResolveViewModel"/> の ZipUnit）と同じく、zipの中身はzipの名前、zipが無い展開物は束の鍵、ほかは1件ずつ。
    /// </summary>
    public string UnitKey => UnresolvedUnits.KeyOf(File.Hash, Origin, IsArchiveContent ? UnpackRoot ?? DirectoryText : null);

    /// <summary>元zipの束は畳んでおく。基本はzip単位で扱い、1件ずつ見たいときだけ開く。</summary>
    public bool StartsExpanded => Origin is null;

    /// <summary>
    /// 取り込み時に拾えた候補の数。0件（手掛かりなし）と複数件（曖昧）がある。
    /// 同じ場所にあった商品（<see cref="UnresolvedFile.SamePathItemIds"/>）も取り込みが見つけた候補なので数える。
    /// 数えないと、上書きした物の行に札が出ず、候補があることに一覧で気付けない
    /// </summary>
    public int CandidateCount
        => File.CandidateItemIds.Concat(File.SamePathItemIds).Distinct(StringComparer.Ordinal).Count();

    public bool HasCandidates => CandidateCount > 0;

    /// <summary>
    /// 一覧の札。取り込んだときに手掛かりから見つかった商品IDの数で、右の「自動検索」の候補は数えない。
    /// 0件も同じ形で出す（前は「手掛かりなし」「候補 n 件（曖昧）」と言い方が分かれていて、何の数か読めなかった・ユーザ指示 2026-09-17）。
    /// ファイル名と同じ行に置くので短くし、何の数かは吹き出しで言う（ユーザ判断 2026-11-18。前は「自動候補:n 件」）
    /// </summary>
    public string CandidateText => $"候補 {CandidateCount} 件";

    /// <summary>札「候補 n 件」の吹き出し。</summary>
    public string CandidateTip => $"取り込んだ時に見つかった商品 {CandidateCount} 件";

    /// <summary>
    /// 札「自動候補」を出すか。BOOTHで非公開と分かっている行は、代わりに札「BOOTHで非公開」を出す
    /// （候補の数は読み取れたIDの1件で、それが非公開。2つ並べると、候補があるのにどうして登録できないのかが読めない）。
    /// </summary>
    public bool ShowsCandidateCount => HasCandidates && !IsNotOnBooth;

    private bool _boothAnswerOverturned;

    /// <summary>
    /// 取り込みが BOOTH に聞いて「無い」と答えられた商品ID（<see cref="UnresolvedFile.NotOnBooth"/>）。
    /// 「情報を確認」で聞き直して公開されていたら、画面の行も記録と同じく外す（記録は Core が外す。行は読み直すまで古い写しを持つ）。
    /// </summary>
    public string? NotOnBoothItemId => _boothAnswerOverturned ? null : File.NotOnBooth?.ItemId;

    /// <summary>一覧の札「BOOTHで非公開」。</summary>
    public bool IsNotOnBooth => NotOnBoothItemId is not null;

    /// <summary>聞き直して公開されていた。札を「BOOTHで非公開」から戻す。</summary>
    internal void NoteNowOnBooth()
    {
        if (_boothAnswerOverturned || File.NotOnBooth is null)
        {
            return;
        }

        _boothAnswerOverturned = true;
        OnPropertyChanged(nameof(NotOnBoothItemId));
        OnPropertyChanged(nameof(IsNotOnBooth));
        OnPropertyChanged(nameof(ShowsCandidateCount));
    }

    /// <summary>
    /// 取り込みで zip として開けなかった物（札「壊れたzip」）。中身の一覧が空なだけでは、途中で切れたダウンロードだと気付けなかった。
    /// 取り込みが記録に書いた事実をそのまま見せる——画面を開くたびに開き直すと、未確定の zip の数だけディスクを読む
    /// </summary>
    public bool IsBrokenArchive => File.ArchiveBroken;

    private bool? _groupCheckState = false;

    /// <summary>
    /// 束の見出しのチェックの印（全部＝入・一部＝中間・無し＝切）。見出しは束（CollectionViewGroup）に結ぶので、束の全行に同じ値を持たせて先頭の行から読む。
    /// 数えるのは一覧に見えている行だけ（画面が <c>RefreshGroupChecks</c> で入れる）
    /// </summary>
    public bool? GroupCheckState
    {
        get => _groupCheckState;
        internal set
        {
            if (_groupCheckState != value)
            {
                _groupCheckState = value;
                OnPropertyChanged();
            }
        }
    }
}

/// <summary>提示する候補1件。どこから来た候補なのかを添える。</summary>
public sealed class CandidateRow
{
    public required string ItemId { get; init; }

    public required string Title { get; init; }

    public string? Detail { get; init; }

    /// <summary>この候補の出どころ（取り込み時の手掛かり／検索）。</summary>
    public required string Source { get; init; }

    public bool IsStrong { get; init; }

    /// <summary>
    /// この候補の商品ページをブラウザで開く。
    /// 候補を出している以上、それが目当てのものか確かめる手段が要る。
    /// </summary>
    public RelayCommand? OpenBoothCommand { get; set; }

    /// <summary>BOOTH に商品ページがあるか。「BOOTHに無い商品」（仮のID）が候補に出るのは、同じ場所にあった商品のときだけ。</summary>
    public bool HasBoothPage => !LocalItemId.IsLocal(ItemId);

    /// <summary>ショップ名・カテゴリ・価格・公開日。自動検索の控えと手元の記録から分かる分だけ（問い合わせない）。</summary>
    public string? InfoText { get; init; }

    public bool HasInfo => !string.IsNullOrEmpty(InfoText);

    /// <summary>手元のライブラリに既にある商品か。登録は BOOTH へ行かず、その商品にファイルを足すだけになる。</summary>
    public bool IsOwned { get; init; }

    /// <summary>
    /// 行の「登録」で使う、控えから組んだ下見。**商品名が分かっている候補だけ**持つ（2026-12-11・ユーザ判断 F）。
    /// IDしか分からない候補・BOOTHから一度も取れていない候補・「無い」と言われたIDは null にして、従来どおり「情報を確認」で何の商品か見てから登録させる
    /// （見ずに結ぶ事故と、非公開の名前・画像の欄を飛ばす事を防ぐ）
    /// </summary>
    public Chmonos.Core.Services.ItemPreview? Direct { get; init; }

    public bool CanRegisterDirectly => Direct is not null;
}

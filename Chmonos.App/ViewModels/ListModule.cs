using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using Chmonos.Core.Models;
using Chmonos.Core.Services;

namespace Chmonos.App.ViewModels;

/// <summary>積んだ値1つ（チップ）。件数は「他の条件のもとで、この値に当てはまる件数」。</summary>
public sealed class ListChip : ViewModelBase
{
    private int _count = -1;
    private string _text;

    public ListChip(string key, string text)
    {
        Key = key;
        _text = text;
    }

    public string Key { get; }

    /// <summary>照らすときの鍵（条件が畳んだ形を覚える。<see cref="ListModule"/> の matchKey）。</summary>
    internal string? MatchKey { get; set; }

    public string Text
    {
        get => _text;
        set
        {
            if (SetField(ref _text, value))
            {
                OnPropertyChanged(nameof(ToolTipText));
                OnPropertyChanged(nameof(DisplayText));
                OnPropertyChanged(nameof(Initial));

                // 字から絵を引く札は、字が変わったら引き直す。状態を戻す時は候補より先に札ができ、
                // 字は後で候補の字に揃うので、前の字で引いた絵（多くは無し）を覚えたままだと頭文字のまま残る
                if (IconFromText && _iconRead)
                {
                    _iconRead = false;
                    _icon = null;
                    OnPropertyChanged(nameof(Icon));
                }
            }
        }
    }

    /// <summary>絵を札の字から引くか（鍵から引く札は字が変わっても絵は同じなので、引き直さない）。</summary>
    internal bool IconFromText { get; set; }

    public int Count
    {
        get => _count;
        set
        {
            if (SetField(ref _count, value))
            {
                OnPropertyChanged(nameof(CountText));
            }
        }
    }

    public string CountText => _count < 0 ? string.Empty : _count.ToString(CultureInfo.InvariantCulture);

    public RelayCommand? RemoveCommand { get; set; }

    /// <summary>
    /// 札の右クリックの「開く」（ユーザ判断 2026-11-25「まとめて作りましょう」）。札の指す物の画面へ移る（対応アバター・プロファイルの札はアバターの管理、
    /// 改変の札は改変の画面）。札の型は1つを共用するので、移る先の無い種類（ユーザータグ・ショップなど）は null にして右クリックを出さない
    /// </summary>
    public RelayCommand? OpenCommand { get; internal set; }

    public bool HasOpen => OpenCommand is not null;

    /// <summary>右クリックの項目の名前。今ある右クリックの言い方に揃える（札がアバターを指すなら「開く」、改変なら「改変を開く」）。</summary>
    public string OpenText { get; internal set; } = "開く";

    /// <summary>押せない時の吹き出し（消えたアバター・素体の一覧に無い名前など）。</summary>
    public string OpenDisabledTip { get; internal set; } = "アバターの管理にあるものだけ開けます";

    private bool _isConflict;

    /// <summary>ほかのチップと矛盾していて、必ず0件になる（ユーザータグの AND の中の「小分類なし」）。チップを警告の色にする。</summary>
    public bool IsConflict
    {
        get => _isConflict;
        set
        {
            if (SetField(ref _isConflict, value))
            {
                OnPropertyChanged(nameof(ToolTipText));
            }
        }
    }

    /// <summary>乗せたときの文。矛盾しているときは、0件になることを言う（色だけでは何が起きているか分からない）。</summary>
    public string ToolTipText => _isConflict ? $"{_text}：ANDでは、ほかの小分類と同時に満たす商品はありません。" : FullText ?? _text;

    /// <summary>札は短い名前で、吹き出しに全文を出すときの全文（プロジェクトの場所）。</summary>
    internal string? FullText { get; init; }

    /// <summary>
    /// 吹き出しに添える絵（対応アバターのサムネイル。ユーザ判断 2026-10-06・メモ82）。乗せたときに初めて読む——
    /// 吹き出しの中身は開くまで結ばれないので、チップを積んだだけでは絵を読まない。
    /// </summary>
    internal Func<ImageSource?>? IconSource { get; set; }

    private ImageSource? _icon;
    private bool _iconRead;

    public ImageSource? Icon
    {
        get
        {
            if (!_iconRead && IconSource is { } source)
            {
                _iconRead = true;
                _icon = source();
            }

            return _icon;
        }
    }

    public bool HasIconSource => IconSource is not null;

    /// <summary>
    /// 札の頭に小さな絵を出すか（改変・対応アバター・プロファイルの欄の札。絵が無ければ頭文字）。
    /// アバターの札は前は吹き出しにだけ絵を出していた（ユーザ判断 2026-10-06）が、2026-11-27 に「アバターのチップにはアイコンを表示する」（ユーザ判断）。
    /// 絵は見えている札だけが読む（<see cref="Controls.ChipWrapPanel.IsPlacedProperty"/>）
    /// </summary>
    public bool ShowsIcon { get; internal set; }

    /// <summary>絵の無い札の頭文字（候補の欄・改変の一覧と同じ出し方）。</summary>
    public string Initial => Core.Services.AvatarText.InitialOf(_text);

    /// <summary>長い文の間を省くか（パスの札。<see cref="ListModule.TrimsMiddle"/>）。</summary>
    public bool TrimsMiddle
    {
        get => _trimsMiddle;
        internal set
        {
            _trimsMiddle = value;
            OnPropertyChanged(nameof(DisplayText));
        }
    }

    private bool _trimsMiddle;

    /// <summary>
    /// 札に出す文。パスの札は**字数で**間を「…」にし、頭（ドライブ）と最後のフォルダ名を残す。
    /// 札は中身の幅で決まる置き方なので、幅で省く部品（PathLine）は縮んだまま戻らない（`docs/dev/wpf.md`）。字数で決めて、残りは末尾の「…」に任せる
    /// </summary>
    public string DisplayText => _trimsMiddle ? MiddleTrim(_text, MiddleTrimLength) : _text;

    /// <summary>札の幅（200px）に11ptの全角の字が入る数の目安（26字では最後のフォルダ名がまた末尾で切れた。撮って確かめた）。</summary>
    private const int MiddleTrimLength = 18;

    internal static string MiddleTrim(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        // 最後の区切り（\ か /）の後ろを残す。長すぎれば後ろの方だけ
        var cut = text.TrimEnd('\\', '/').LastIndexOfAny(['\\', '/']);
        var tail = cut >= 0 ? text[(cut + 1)..] : text[^(max / 2)..];
        if (tail.Length > max - 4)
        {
            tail = tail[^(max - 4)..];
        }

        var head = text[..Math.Max(1, max - tail.Length - 1)];
        return $"{head}…{tail}";
    }
}

/// <summary>
/// 候補から選んで積む条件（ユーザ案「list」）。全部を満たす（AND）か、いずれか（OR）かを切り替えられる。
/// 候補は必ず出す（ユーザ案「候補を出せるものに関しては必ず候補を出す」）。
/// </summary>
public sealed class ListModule : SearchModule
{
    private readonly Func<ItemRecord, SearchModuleContext, string, bool, bool> _matches;
    private readonly Func<ItemRecord, SearchModuleContext, bool>? _isUnspecified;
    private readonly List<(string Text, string Key)> _entries = [];
    private readonly Dictionary<string, string> _keyOfText = new(StringComparer.CurrentCultureIgnoreCase);
    private readonly Dictionary<string, string> _textOfKey = new(StringComparer.Ordinal);
    private readonly bool _flagDefault;
    private bool _matchAll;
    private bool _flag;
    private bool _showMatched = true;
    private bool _showUnspecified;
    private int _matchedCount = -1;
    private int _unspecifiedCount = -1;

    // 「表示するもの」の三択（ユーザ判断 2026-12-11・Q4）。正本は2つの真偽のまま（保存した検索・状態の形を変えない）
    private readonly ExtensionRecordChoice _shown = new("対応している商品のみ", "対応の指定が無い商品のみ");
    private readonly Func<ItemRecord, SearchModuleContext, bool, bool>? _includeMatches;
    private readonly string? _includeLabel;
    private bool _includeOn;
    private int _includeCount = -1;
    private RelayCommand? _add;
    private ChipFold? _fold;

    /// <param name="allowsAnd">AND を選べるか（ショップは1商品に1つなので OR だけ）。</param>
    /// <param name="matches">商品・材料・積んだ値の鍵・補助の切り替え → 当てはまるか。</param>
    /// <param name="isUnspecified">
    /// 商品が「指定が無い」かたまりに入るか（対応アバターだけ）。渡すと「出すもの」の2つのチェックが出る。
    /// </param>
    /// <param name="includeLabel">選んだ値に加えて当てるかたまりの名前（ショップの「お気に入りのショップの商品」）。</param>
    /// <param name="includeMatches">そのかたまりに入る商品か。チェックを入れると、選んだ値のどれかと同じ扱いで当てる（OR）。</param>
    public ListModule(
        SearchModuleKind kind,
        bool allowsAnd,
        string placeholder,
        string emptyText,
        Func<ItemRecord, SearchModuleContext, string, bool, bool> matches,
        string? flagLabel = null,
        bool flagDefault = false,
        Func<ItemRecord, SearchModuleContext, bool>? isUnspecified = null,
        string? includeLabel = null,
        Func<ItemRecord, SearchModuleContext, bool, bool>? includeMatches = null,
        Func<string, string>? matchKey = null)
        : base(kind)
    {
        _matchKey = matchKey;
        _includeLabel = includeLabel;
        _includeMatches = includeMatches;
        AllowsAnd = allowsAnd;
        Placeholder = placeholder;
        _emptyText = emptyText;
        _matches = matches;
        FlagLabel = flagLabel;
        _flagDefault = flagDefault;
        _flag = flagDefault;
        _isUnspecified = isUnspecified;
        PropertyChanged += OnOwnPropertyChanged;
    }

    public ObservableCollection<string> Suggestions { get; } = [];

    public bool HasSuggestions => Suggestions.Count > 0 || Chips.Count > 0 || _entries.Count > 0;

    public ObservableCollection<ListChip> Chips { get; } = [];

    /// <summary>札の並びを畳む状態（変換元・変換先の札もこの型の札なので同じ物を使う）。対応アバターだけ1行で畳む（<see cref="ChipFold.MaxLines"/>）。</summary>
    public ChipFold Fold => _fold ??= new ChipFold(Chips) { MaxLines = Kind == SearchModuleKind.Avatar ? 1 : 2 };

    public bool AllowsAnd { get; }

    /// <summary>全部を満たす（AND）か。切っていればいずれか（OR）。</summary>
    public bool MatchAll
    {
        get => _matchAll;
        set
        {
            if (SetField(ref _matchAll, value))
            {
                NotifyChanged();
            }
        }
    }

    /// <summary>
    /// 2つ以上積んだときだけ AND／OR を押せる（1つなら結果が変わらない）。出すかは <see cref="AllowsAnd"/> だけで決め、
    /// 1つの間も隠さずに薄くする（ユーザ判断 2026-10-06：出たり消えたりすると下の欄が縦に揺れる）。
    /// </summary>
    public bool CanChooseMatchMode => AllowsAnd && Chips.Count > 1;

    /// <summary>AND／OR だけを薄くするか。「指定が無い商品だけ」で外の欄ごと薄いときは重ねて薄くしない。</summary>
    public bool MatchModeDimmed => ShowMatched && !CanChooseMatchMode;

    public string MatchModeTip => CanChooseMatchMode ? MatchModeText.AllHint : MatchModeText.NeedsTwo;

    public string Placeholder { get; }

    /// <summary>
    /// 入力欄の読み上げの名前。2つ目からは番号を入れる（「カテゴリ（2つ目）で絞り込む」・D7）。
    /// 案内の文が条件名で始まらない物（対応アバター・改変など）は、後ろに番号を付ける。
    /// </summary>
    public string InputName => Ordinal <= 1
        ? Placeholder
        : Placeholder.StartsWith(Label, StringComparison.Ordinal)
            ? SpokenLabel + Placeholder[Label.Length..]
            : Placeholder + NameSuffix;

    protected override void OnOrdinalChanged() => OnPropertyChanged(nameof(InputName));

    private readonly string _emptyText;
    private string? _waitingText;

    /// <summary>候補が無いときの文。候補をまだ読んでいる間は <see cref="WaitingText"/> に替える（読む前の空を「無い」と言わない）。</summary>
    public string EmptyText => _waitingText ?? _emptyText;

    /// <summary>候補を読んでいる間の文（改変プロジェクトの「改変を読んでいます…」）。null なら読み終わっている。</summary>
    public string? WaitingText
    {
        get => _waitingText;
        internal set
        {
            if (SetField(ref _waitingText, value))
            {
                OnPropertyChanged(nameof(EmptyText));
            }
        }
    }

    /// <summary>補助の切り替え（対応アバターの「素体経由を含める」）。</summary>
    public string? FlagLabel { get; }

    /// <summary>補助の切り替えの吹き出し。文だけでは何を足すのか読めない時に言う（Unityプロジェクトの「名前が同じファイルも含める」）。</summary>
    public string? FlagHint { get; init; }

    /// <remarks>
    /// プロジェクトの条件はいつも出す（ユーザ指示 2026-11-01：札やチェックしだいで出たり消えたりすると、下の欄が縦に揺れる）。
    /// 対応アバターは今までどおり、選んでから出す
    /// </remarks>
    public bool HasFlag => FlagLabel is not null && (IsOpenProjectInclude || Chips.Count > 0);

    /// <summary>「今開いているプロジェクト」のチェックを出すか（条件「Unityプロジェクト」だけ）。</summary>
    public bool IsOpenProjectInclude => Kind == SearchModuleKind.UnityProjectContents;

    public bool IsFavoriteShopInclude => HasInclude && !IsOpenProjectInclude;

    /// <summary>
    /// 「今開いているプロジェクト」が写す、検索欄の右のスイッチ「開いているUnity」（ユーザ判断 2026-11-25・案A）。
    /// **値はスイッチだけが持ち、ここは読み書きを渡すだけ**：条件の中にも値を持つと、2つを揃える往復で
    /// 絞り込みと ui-state の書き込みが2回走る。前はチェックが「札 OR 開いている全部」を足すかたまりで、
    /// スイッチ（開いている物と AND）と同じ値にすると札・「除く」が効かなくなったので、かたまりの働きはやめた
    /// </summary>
    public OpenUnitySwitchLink? OpenUnitySwitch { get; init; }

    /// <summary>チェック「今開いているプロジェクト」。スイッチの値をそのまま見せ、押すとスイッチを切り替える。</summary>
    public bool OpenProjectOn
    {
        get => OpenUnitySwitch?.Get() ?? false;
        set
        {
            // 条件の保存も絞り込みもスイッチの側で行う（ここで NotifyChanged を呼ぶと2回目が走る）
            if (OpenUnitySwitch is { } link && link.Get() != value)
            {
                link.Set(value);
            }
        }
    }

    /// <summary>スイッチと同じく、Unity が開いていなければ押せない。</summary>
    public bool CanUseOpenProject => OpenUnitySwitch?.CanUse() ?? false;

    /// <summary>押せないときの理由（スイッチと同じ文）。</summary>
    public string OpenProjectDisabledReason => OpenUnitySwitch?.DisabledReason() ?? string.Empty;

    /// <summary>スイッチの値か押せるかが変わった（検索の画面が呼ぶ）。</summary>
    internal void NotifyOpenUnitySwitch()
    {
        OnPropertyChanged(nameof(OpenProjectOn));
        OnPropertyChanged(nameof(CanUseOpenProject));
        OnPropertyChanged(nameof(OpenProjectDisabledReason));
    }

    public bool Flag
    {
        get => _flag;
        set
        {
            if (SetField(ref _flag, value))
            {
                NotifyChanged();
            }
        }
    }

    private bool _ownedVariationsOnly;

    /// <summary>
    /// 対応アバターの「持っているバリエーションの分だけ」（ユーザ判断 2026-11-06・既定は切）。アバターごとにバリエーションで売っている衣装で、
    /// 持っていない分のアバターでは当てない。使い回しの Flag は「素体経由を含める」が持つので、名前で持つ（<see cref="SearchModuleConditions.OwnedVariationsToggle"/>）
    /// </summary>
    public bool HasOwnedVariations => Kind == SearchModuleKind.Avatar && Chips.Count > 0;

    public bool OwnedVariationsOnly
    {
        get => _ownedVariationsOnly;
        set
        {
            if (SetField(ref _ownedVariationsOnly, value))
            {
                NotifyChanged();
            }
        }
    }

    private bool _viaConversion;

    /// <summary>
    /// 対応アバターの「変換経由を含める」（docs/spec/conversion.md「検索」・既定は切・ユーザ判断 2026-11-06）。
    /// 持っているプロファイルで変換できる見込みの商品も当てる。名前で持つ（<see cref="SearchModuleConditions.ViaConversionToggle"/>）
    /// </summary>
    public bool ViaConversion
    {
        get => _viaConversion;
        set
        {
            if (SetField(ref _viaConversion, value))
            {
                NotifyChanged();
            }
        }
    }

    /// <summary>照らす決まり。切り替えは、保存した状態から作る条件（<see cref="SearchModuleConditions.From"/>）と同じに重ねる</summary>
    private Func<ItemRecord, SearchModuleContext, string, bool, bool> EffectiveMatches => Kind == SearchModuleKind.Avatar
        ? SearchModuleConditions.AvatarMatches(_matches, _viaConversion, _ownedVariationsOnly)
        : _matches;

    /// <summary>
    /// 「出すもの」の2つのチェックを出すか（対応アバターだけ）。
    ///
    /// 商品を「対応が書いてある」と「対応の指定が無い」の2つのかたまりに分け、どちらを出すかを選ぶ
    /// （ユーザ判断 2026-09-16・案C）。BOOTH には対応アバターを書かずに「どのアバターでも使える」商品があり、
    /// 「含める」も「指定が無いものだけ見る」も要る。3つの意味がそのまま印の付け方になり、言い換えが要らない。
    /// </summary>
    public bool HasGroups => _isUnspecified is not null;

    /// <summary>対応アバターの「範囲」の段の中の名前（ユーザ判断 2026-11-27。前は「素体経由の対応も含める」「変換で使える物も含める」）。</summary>
    public const string ViaBaseLabel = "素体経由を含める";

    public const string ViaConversionLabel = "変換経由を含める";

    /// <summary>
    /// 対応アバターの選択肢を3つに分けて出すか（ユーザ判断 2026-11-27）。いつも開いている段＝AND／OR と「持っているバリエーションの分だけ」、
    /// 畳める「範囲」＝素体経由・変換経由、畳める「表示するもの」＝今の分類。使い回しの Flag をほかの条件（Unityプロジェクトの中身）が持つので、
    /// 対応アバターの間だけ Flag を「範囲」の中に移す
    /// </summary>
    public bool IsAvatar => Kind == SearchModuleKind.Avatar;

    /// <summary>Flag をいつも開いている所に出すか（対応アバター以外。対応アバターは「範囲」の中）。</summary>
    public bool ShowsPlainFlag => HasFlag && !IsAvatar;

    /// <summary>「範囲」の段を出すか。中の2つはアバターを選んで初めて効くので、選ぶまで段ごと出さない（前の2つのチェックと同じ）。</summary>
    public bool HasRange => IsAvatar && Chips.Count > 0;

    private bool _isRangeExpanded;

    /// <summary>
    /// 「範囲」を開いているか。初めは畳み、見出しに今の値を書く（ユーザ判断 2026-11-27）。
    /// 開け閉めは画面の中の畳み方と同じくアプリを閉じるまで覚え（`docs/spec/ui-rules.md`）、保存した検索と状態には書かない（見せ方で、条件ではない）
    /// </summary>
    public bool IsRangeExpanded
    {
        get => _isRangeExpanded;
        set => SetField(ref _isRangeExpanded, value);
    }

    /// <summary>畳んだ「範囲」の見出し。畳んだままでも、どこまで当てているかが読めるように今の値を書く。</summary>
    public string RangeHeader => "範囲：" + (_flag, _viaConversion) switch
    {
        (true, true) => "素体経由・変換経由",
        (true, false) => "素体経由",
        (false, true) => "変換経由",
        _ => "直接の対応のみ",
    };

    /// <summary>
    /// 「表示するもの」の三択（対応している商品のみ・対応の指定が無い商品のみ・両方。件数付き）。
    /// 前はチェック2つを畳んで見出しに今の値を書いていた（2026-11-27）が、プルダウン1つなら畳まなくても今の値が読める
    /// </summary>
    public IReadOnlyList<ChoiceOption> RecordOptions => _shown.Options;

    /// <summary>選んだ「表示するもの」。ComboBox は ItemsSource を替える時に null を書き戻すので、null は無視する。</summary>
    public ChoiceOption SelectedRecord
    {
        get => _shown.OptionOf(_showMatched, _showUnspecified);
        set
        {
            if (value is null)
            {
                return;
            }

            var (matched, unspecified) = ExtensionRecordChoice.FlagsOf(value);
            if (matched == _showMatched && unspecified == _showUnspecified)
            {
                return;
            }

            _showMatched = matched;
            _showUnspecified = unspecified;
            OnPropertyChanged(nameof(ShowMatched));
            OnPropertyChanged(nameof(MatchModeDimmed));
            OnPropertyChanged(nameof(ShowUnspecified));
            NotifyChanged();
        }
    }

    /// <summary>
    /// 見出しの今の値を、値の変わる道（押した・他の画面から渡した・クリア・状態を戻した）のどれでも出し直す。
    /// どの道も値の名前で知らせるので、ここで受けて見出しの知らせに替える（道ごとに足すと、足し忘れた道で見出しが古いまま残る）
    /// </summary>
    private void OnOwnPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Flag) or nameof(ViaConversion):
                OnPropertyChanged(nameof(RangeHeader));
                break;
            case nameof(ShowMatched) or nameof(ShowUnspecified):
                OnPropertyChanged(nameof(SelectedRecord));
                break;
            case nameof(HasFlag):
                OnPropertyChanged(nameof(ShowsPlainFlag));
                OnPropertyChanged(nameof(HasRange));
                break;
        }
    }

    /// <summary>選んだアバターに対応している商品を出すか。切ると、アバターの欄は意味を持たない（薄くする）。</summary>
    public bool ShowMatched
    {
        get => _showMatched;
        set => SetGroup(ref _showMatched, value, other: _showUnspecified);
    }

    /// <summary>対応の指定が無い商品（どのアバターにも使える扱い）を出すか。</summary>
    public bool ShowUnspecified
    {
        get => _showUnspecified;
        set => SetGroup(ref _showUnspecified, value, other: _showMatched);
    }

    /// <summary>
    /// 選んだ値に加えて当てるかたまりのチェックを出すか（ショップの「お気に入りのショップの商品」）。
    /// **別の条件にせず、ショップの条件の中に持つ**（ユーザ指示 2026-09-16）。ショップの条件は「選んだどれか」なので、
    /// 入れるとお気に入りのショップを全部選んだのと同じに働く（選んだショップと合わせてどれか。選んでいなければお気に入りだけ）。
    /// </summary>
    public bool HasInclude => _includeMatches is not null;

    public bool IncludeOn
    {
        get => _includeOn;
        set
        {
            if (SetField(ref _includeOn, value))
            {
                OnPropertyChanged(nameof(HasFlag));
                NotifyChanged();
            }
        }
    }

    public string IncludeText => _includeCount < 0 ? _includeLabel ?? string.Empty : $"{_includeLabel}（{_includeCount}）";

    public string MatchedLabel => _matchedCount < 0 ? "対応している商品" : $"対応している商品（{_matchedCount}）";

    public string UnspecifiedLabel => _unspecifiedCount < 0 ? "対応の指定が無い商品" : $"対応の指定が無い商品（{_unspecifiedCount}）";

    /// <summary>
    /// **最後の1つは外させない。**両方を切ると何も出ない（数の範囲の「越えられない」と同じ考え方）。
    /// 切ろうとした印は、画面に戻すために通知だけ出す。
    /// </summary>
    private void SetGroup(ref bool field, bool value, bool other)
    {
        if (field == value)
        {
            return;
        }

        if (value || other)
        {
            field = value;
        }

        OnPropertyChanged(nameof(ShowMatched));
        OnPropertyChanged(nameof(MatchModeDimmed));
        OnPropertyChanged(nameof(ShowUnspecified));
        if (field == value)
        {
            NotifyChanged();
        }
    }

    /// <summary>候補の頭に出す絵（対応アバター）。</summary>
    public Func<string, ImageSource?>? IconSelector { get; set; }

    /// <summary>積んだ札の頭と吹き出しの絵を、札の鍵から引く口（対応アバター・プロファイルの欄。無ければ <see cref="IconSelector"/> で字から引く）。</summary>
    public Func<string, ImageSource?>? ChipIconSelector { get; set; }

    /// <summary>
    /// 候補の頭の絵に乗せた時の大きな絵（ユーザ判断 2026-11-20「候補の欄の絵：アバターの管理の外の欄にも」。<see cref="Controls.SuggestBox.HoverIconSelector"/>）。
    /// 絵を出す欄（対応アバター・プロファイル）だけが持つ
    /// </summary>
    public Func<string, Action, ImageSource?>? HoverIconSelector { get; set; }

    /// <summary>
    /// 候補と札の長い文を、間を「…」にして末尾を残すか（ファイルの場所・Unityプロジェクト。メモ83・メモ84：長いパスが切れて見えなかった）。
    /// パスは末尾の名前がいちばん要るので、ほかの画面の長いパスと同じ省き方にする（`Controls/PathLine`）。省いたら吹き出しで全文
    /// </summary>
    public bool TrimsMiddle { get; init; }

    /// <summary>候補の語から、群と名前以外で当たる語を引く（対応アバター。メモ48・メモ58）。</summary>
    public Func<string, Controls.SuggestInfo?>? InfoSelector { get; set; }

    /// <summary>群の見出し。無ければ見出しは出ない。</summary>
    public IReadOnlyList<string>? GroupHeadings { get; set; }

    public RelayCommand AddCommand => _add ??= new RelayCommand(parameter => Add(parameter as string));

    private string _statusText = string.Empty;

    /// <summary>札の下に出す状況（プロジェクトの中を調べている間の進み具合・調べられなかった理由）。空なら出さない。</summary>
    public string StatusText
    {
        get => _statusText;
        internal set
        {
            if (SetField(ref _statusText, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    public bool HasStatus => _statusText.Length > 0;

    /// <summary>札の結果を取り直すボタン（プロジェクトの中を調べる条件だけ）。調べた結果はアプリを閉じるまで覚えるので、入れ直した後に押す。</summary>
    public RelayCommand? ReloadCommand { get; init; }

    /// <summary>
    /// 札の文を候補の文と別にする（鍵 → 札の文。プロジェクトの条件）。候補は同じ名前を見分けるために場所まで出すが、
    /// 札と要約に場所まで出すと長く、間を省くと名前が読めなくなった（2026-11-01 に撮って確かめた）。全文は吹き出しに出す。
    /// </summary>
    public Func<string, string>? ChipTextOf { get; init; }

    public bool HasReload => ReloadCommand is not null;

    /// <summary>
    /// 札の鍵 → 札の右クリックの「開く」（<see cref="ListChip.OpenCommand"/>）。移る先のある種類（対応アバター・プロファイルの変換元／変換先）だけが持つ。
    /// 鍵ごとに null を返せば、その札には出さない
    /// </summary>
    public Func<string, RelayCommand?>? OpenOf { get; init; }

    /// <summary>札の右クリックの項目の名前（ショップなら「ショップを開く」。カードの右クリックの言い方に揃える）。</summary>
    public string OpenText { get; init; } = "開く";

    /// <summary>札が押せない時の吹き出し。</summary>
    public string OpenDisabledTip { get; init; } = "アバターの管理にあるものだけ開けます";

    /// <summary>今開いているプロジェクトのうち、まだ札に入っていない物（押すと札に入る。ユーザ指示 2026-11-01）。</summary>
    public ObservableCollection<OpenProjectRow> OpenProjectRows { get; } = [];

    public bool HasOpenProjectRows => OpenProjectRows.Count > 0;

    /// <summary>並びが変わったときだけ作り直す（絞り込みのたびに呼ばれ、作り直すと押している最中のボタンが消える）。</summary>
    internal void SetOpenProjects(IReadOnlyList<string> keys)
    {
        if (keys.SequenceEqual(OpenProjectRows.Select(row => row.Key), StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        OpenProjectRows.Clear();
        foreach (var key in keys)
        {
            OpenProjectRows.Add(new OpenProjectRow(key, ChipTextOf?.Invoke(key) ?? key, new RelayCommand(() => PickOpenProject(key))));
        }

        OnPropertyChanged(nameof(HasOpenProjectRows));
    }

    /// <summary>
    /// 押したプロジェクトを札にする。チェック（スイッチの写し）は触らない：今は開いている物と AND なので、
    /// 入ったままでも押した札で絞られる（2026-11-25 までは「札 OR 開いている全部」で、切らないと絞られなかった）
    /// </summary>
    private void PickOpenProject(string key)
    {
        AddKeyByHand(key);
    }

    /// <summary>候補を入れ替える。積んだ値の見せ方も新しい候補に合わせる（名前が変わっていても鍵で繋ぐ）。</summary>
    public void SetSuggestions(IEnumerable<(string Text, string Key)> entries)
    {
        _entries.Clear();
        _keyOfText.Clear();
        _textOfKey.Clear();

        foreach (var (text, key) in entries)
        {
            if (_keyOfText.TryAdd(text, key))
            {
                _entries.Add((text, key));
                _textOfKey.TryAdd(key, text);
            }
        }

        foreach (var chip in Chips)
        {
            if (ChipTextOf is null && _textOfKey.TryGetValue(chip.Key, out var text))
            {
                chip.Text = text;
            }
        }

        RefreshSuggestions();
    }

    public void Add(string? text)
    {
        if (text is null || !_keyOfText.TryGetValue(text.Trim(), out var key))
        {
            return;
        }

        AddKeyByHand(key);
    }

    /// <summary>人が足した（候補・開いているプロジェクトのボタン）。足した札が畳んだ中に隠れるなら広げる。</summary>
    private void AddKeyByHand(string key)
    {
        var before = Chips.Count;
        AddKey(key);
        if (Chips.Count > before)
        {
            Fold.RevealAdded();
        }
    }

    /// <summary>通知だけ出して補助の切り替えを変える（他の画面から条件を渡すとき。絞り直しは呼ぶ側）。</summary>
    public void SetFlagQuietly(bool value)
    {
        _flag = value;
        OnPropertyChanged(nameof(Flag));
    }

    /// <summary>鍵で積む（他の画面から条件を渡すとき・状態を戻すとき）。</summary>
    /// <param name="text">候補にまだ無いときの見せ方（候補を読む前に渡されたとき）。候補が入ると候補の文字に揃う。</param>
    public void AddKey(string key, bool notify = true, string? text = null)
    {
        if (Chips.Any(chip => chip.Key == key))
        {
            return;
        }

        var chip = ChipTextOf is { } chipText
            ? new ListChip(key, chipText(key)) { FullText = key }
            : new ListChip(key, _textOfKey.TryGetValue(key, out var known) ? known : text ?? key);
        chip.TrimsMiddle = TrimsMiddle && ChipTextOf is null;
        if (ChipIconSelector is { } keyIcon)
        {
            // 候補の頭に出す絵と同じ物を、チップの頭と吹き出しにも添える（対応アバター・プロファイルの欄。メモ82・ユーザ判断 2026-11-27）。
            // 鍵から引く：札の字は設定で商品IDを出さない形になり、字から商品IDを読み戻せない事がある。共通素体の札は素体の絵になる
            chip.IconSource = () => keyIcon(key);
            chip.ShowsIcon = true;
        }
        else if (IconSelector is { } icon)
        {
            // 鍵から引く口が無い時は候補の文字から引く（読む時点の文字で引く）
            chip.IconSource = () => icon(chip.Text);
            chip.IconFromText = true;
            chip.ShowsIcon = true;
        }

        chip.RemoveCommand = new RelayCommand(() =>
        {
            Chips.Remove(chip);
            RefreshSuggestions();
            NotifyChanged();
        });
        chip.OpenCommand = OpenOf?.Invoke(key);
        chip.OpenText = OpenText;
        chip.OpenDisabledTip = OpenDisabledTip;

        Chips.Add(chip);
        RefreshSuggestions();
        if (notify)
        {
            NotifyChanged();
        }
    }

    /// <summary>
    /// 何か絞っているか。
    /// 「指定が無い商品だけ」はアバターを選んでいなくても絞る。それ以外は、アバターを選んで初めて絞る
    /// （足した直後に、何も選んでいないのに「指定が無い商品」が消えるのを避ける）。
    /// </summary>
    protected override bool HasCondition
        => Chips.Count > 0 || (HasGroups && !_showMatched && _showUnspecified) || (HasInclude && _includeOn);

    protected override ItemCondition BuildCondition()
        => new ListCondition(
            Chips.Select(chip => chip.Key).ToList(),
            _matchAll && AllowsAnd,
            _flag,
            EffectiveMatches,
            _isUnspecified,
            _showMatched,
            _showUnspecified,
            _includeMatches,
            HasInclude && _includeOn,
            _matchKey);

    /// <summary>
    /// 照らすときに <c>matches</c> へ渡す鍵。畳む決まり（<c>matchKey</c>）があれば、チップごとに1回だけ畳んで覚える（案c）。
    /// 鍵はチップを作ったときから変わらないので、覚えた物が古くなることはない。
    /// </summary>
    private string MatchKey(ListChip chip) => chip.MatchKey ??= _matchKey?.Invoke(chip.Key) ?? chip.Key;

    private readonly Func<string, string>? _matchKey;


    public override bool SupportsExclude => true;

    protected override string SummaryBody
    {
        get
        {
            if (HasGroups && !_showMatched)
            {
                return "対応の指定が無い商品だけ";
            }

            var values = Chips.Select(chip => chip.Text)
                .Concat(HasInclude && _includeOn ? [_includeLabel!] : Array.Empty<string>());
            return JoinValues(values, _matchAll && AllowsAnd)
                + (HasFlag && _flag != _flagDefault ? $"（{FlagSummary}）" : string.Empty)
                + (HasGroups && _showUnspecified ? "（対応の指定が無い商品も含める）" : string.Empty)
                + (HasOwnedVariations && _viaConversion ? $"（{ViaConversionLabel}）" : string.Empty)
                + (HasOwnedVariations && _ownedVariationsOnly ? "（持っているバリエーションの分だけ）" : string.Empty);
        }
    }

    /// <summary>
    /// 既定と違う時の Flag の言い方。対応アバターの既定は入なので、外した時に出る。「素体経由を含めるを除く」と読めないよう、
    /// プロファイルの要約と同じ「素体経由を除く」にする
    /// </summary>
    private string FlagSummary => IsAvatar && !_flag ? "素体経由を除く" : _flag ? FlagLabel! : FlagLabel + "を除く";

    public override void Clear()
    {
        Chips.Clear();
        Fold.Reset();
        _matchAll = false;
        _flag = _flagDefault;
        _showMatched = true;
        _ownedVariationsOnly = false;
        OnPropertyChanged(nameof(OwnedVariationsOnly));
        _viaConversion = false;
        OnPropertyChanged(nameof(ViaConversion));
        _showUnspecified = false;
        _includeOn = false;
        OnPropertyChanged(nameof(MatchAll));
        OnPropertyChanged(nameof(Flag));
        OnPropertyChanged(nameof(ShowMatched));
        OnPropertyChanged(nameof(MatchModeDimmed));
        OnPropertyChanged(nameof(ShowUnspecified));
        OnPropertyChanged(nameof(IncludeOn));
        RefreshSuggestions();
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(CollapsedSummary));
    }

    public override void RefreshCounts(IReadOnlyList<ItemRecord> items, SearchModuleContext context)
    {
        foreach (var chip in Chips)
        {
            chip.Count = items.Count(item => (_isUnspecified is null || !_isUnspecified(item, context))
                && EffectiveMatches(item, context, MatchKey(chip), _flag));
        }

        if (_includeMatches is not null)
        {
            _includeCount = items.Count(item => _includeMatches(item, context, _flag));
            OnPropertyChanged(nameof(IncludeText));
        }

        if (_isUnspecified is null)
        {
            return;
        }

        // 各かたまりが「他の条件を当てたうえで」何件か。どちらに印を付けるかの判断に使う
        _unspecifiedCount = items.Count(item => _isUnspecified(item, context));
        var condition = (ListCondition)ConditionFor(context);
        _matchedCount = items.Count(item => !_isUnspecified(item, context) && condition.MatchesKeys(item, context));
        OnPropertyChanged(nameof(MatchedLabel));
        OnPropertyChanged(nameof(UnspecifiedLabel));
        _shown.SetCounts(_matchedCount, _unspecifiedCount);
    }

    protected override SearchModuleState Write(SearchModuleState state)
        => state with
        {
            Items = Chips.Select(chip => chip.Key).ToList(),
            MatchAll = AllowsAnd && _matchAll,
            Flag = _flag,
            ShowMatched = _showMatched,
            ShowUnspecified = _showUnspecified,
            IncludeFavorites = HasInclude && _includeOn,

            // 配った版が書いた「今開いているプロジェクト」は読まないので、戻した値も書き戻さない（OpenUnitySwitch）
            IncludeOpenProject = false,
            Toggles = Kind == SearchModuleKind.Avatar
                ? new Dictionary<string, bool>
                {
                    [SearchModuleConditions.OwnedVariationsToggle] = _ownedVariationsOnly,
                    [SearchModuleConditions.ViaConversionToggle] = _viaConversion,
                }
                : state.Toggles,
        };

    protected override void Read(SearchModuleState state)
    {
        Chips.Clear();
        foreach (var key in state.Items)
        {
            AddKey(key, notify: false);
        }

        // AND を持たない種類（ショップ・カテゴリ・BOOTHタグ）に書かれた AND は読まない（照らすときも見ないが、書き戻すと残り続ける）
        _matchAll = AllowsAnd && state.MatchAll;
        _flag = FlagLabel is null ? _flagDefault : state.Flag;
        _ownedVariationsOnly = Kind == SearchModuleKind.Avatar
            && state.Toggles is { } toggles && toggles.TryGetValue(SearchModuleConditions.OwnedVariationsToggle, out var ownedOnly) && ownedOnly;
        OnPropertyChanged(nameof(OwnedVariationsOnly));
        _viaConversion = Kind == SearchModuleKind.Avatar
            && state.Toggles is { } conversionToggles && conversionToggles.TryGetValue(SearchModuleConditions.ViaConversionToggle, out var viaConversion) && viaConversion;
        OnPropertyChanged(nameof(ViaConversion));

        // 両方切った状態は作らない（手で書き換えた状態でも、対応している商品を出す側に戻す）
        _showUnspecified = HasGroups && state.ShowUnspecified;
        _showMatched = !HasGroups || state.ShowMatched || !_showUnspecified;
        // 条件「Unityプロジェクト」の IncludeOpenProject（配った版が書いた物）は読まない。値はスイッチだけが持ち、
        // 保存した条件・履歴を戻してもスイッチは動かさない（ユーザ判断 2026-11-25・案A）
        _includeOn = HasInclude && state.IncludeFavorites;
        OnPropertyChanged(nameof(IncludeOn));
        OnPropertyChanged(nameof(HasFlag));
        OnPropertyChanged(nameof(MatchAll));
        OnPropertyChanged(nameof(Flag));
        OnPropertyChanged(nameof(ShowMatched));
        OnPropertyChanged(nameof(MatchModeDimmed));
        OnPropertyChanged(nameof(ShowUnspecified));
    }

    /// <summary>候補から、積んだ物を除いて並べ直す（件数に比例して縦に伸びないよう、候補付きの欄から1件ずつ積む）。</summary>
    private void RefreshSuggestions()
    {
        var chosen = Chips.Select(chip => chip.Key).ToHashSet(StringComparer.Ordinal);
        Suggestions.Clear();
        foreach (var (text, key) in _entries)
        {
            if (!chosen.Contains(key))
            {
                Suggestions.Add(text);
            }
        }

        OnPropertyChanged(nameof(HasSuggestions));
        OnPropertyChanged(nameof(CanChooseMatchMode));
        OnPropertyChanged(nameof(MatchModeDimmed));
        OnPropertyChanged(nameof(MatchModeTip));
        OnPropertyChanged(nameof(HasFlag));
        OnPropertyChanged(nameof(HasOwnedVariations));
    }
}

/// <summary>開いているプロジェクトの行。押すと条件の札に入る。</summary>
/// <param name="Key">プロジェクトの場所（吹き出しに出す）。</param>
/// <param name="Name">プロジェクトの名前。</param>
public sealed record OpenProjectRow(string Key, string Name, RelayCommand AddCommand);

/// <summary>検索欄の右のスイッチ「開いているUnity」への口（値・押せるか・押せない理由を持つのは検索の画面）。</summary>
public sealed record OpenUnitySwitchLink(Func<bool> Get, Action<bool> Set, Func<bool> CanUse, Func<string> DisabledReason);

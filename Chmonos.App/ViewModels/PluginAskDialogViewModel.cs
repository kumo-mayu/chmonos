using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using Chmonos.Api;
using Chmonos.Query;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 外のソフトのメニューの項目を押した時に聞く窓（docs/spec/plugin-menu-ask.md）。聞く物を上から並べ、全部に答えた時だけ OK を押せる。
/// 返すのは選んだ候補の鍵と打った文字だけ（値は API の側が送る時に今の写しから作る）
/// </summary>
public sealed class PluginAskDialogViewModel : ViewModelBase
{
    private readonly IReadOnlyDictionary<string, string> _decided;

    public PluginAskDialogViewModel(string softwareName, string itemLabel, PluginAskPlan plan)
    {
        SoftwareName = softwareName;
        Title = $"{softwareName}：{itemLabel}";
        Heading = $"{softwareName}に渡す内容を選んでください。";
        _decided = plan.Picks;
        Fields = new ObservableCollection<PluginAskField>(plan.Questions.Select(PluginAskField.For));
        foreach (var entry in Fields)
        {
            entry.Changed += () =>
            {
                OnPropertyChanged(nameof(CanOk));
                OnPropertyChanged(nameof(CommitHint));
            };
        }
    }

    public string SoftwareName { get; }

    public string Title { get; }

    public string Heading { get; }

    public ObservableCollection<PluginAskField> Fields { get; }

    /// <summary>全部に答えたか（選ぶ物は選んだ・数は範囲の中）。</summary>
    public bool CanOk => Fields.All(entry => entry.IsAnswered);

    /// <summary>押せないときの理由（確定ボタンの吹き出し）。押せるときは空。</summary>
    public string CommitHint => CanOk ? string.Empty : "すべての項目に答えると押せます。";

    /// <summary>API へ渡す答え（聞かずに決まった物も含める）。OK の時だけ呼ぶ。</summary>
    public IReadOnlyDictionary<string, string> Picks()
    {
        var result = new Dictionary<string, string>(_decided, StringComparer.Ordinal);
        foreach (var entry in Fields)
        {
            result[entry.Id] = entry.Pick!;
        }

        return result;
    }
}

/// <summary>聞く物1つ（種類ごとに窓の部品が替わる）。</summary>
public abstract class PluginAskField : ViewModelBase
{
    protected PluginAskField(PluginMenuAskRef ask, string label)
    {
        Ask = ask;
        Label = label;
    }

    public PluginMenuAskRef Ask { get; }

    public string Id => Ask.Id;

    public string Label { get; }

    /// <summary>今の答え（無ければ null：OK を押せない）。</summary>
    public abstract string? Pick { get; }

    public bool IsAnswered => Pick is not null;

    public event Action? Changed;

    protected void Raise()
    {
        OnPropertyChanged(nameof(Pick));
        OnPropertyChanged(nameof(IsAnswered));
        Changed?.Invoke();
    }

    /// <summary>種類の名前（ソフトが label を書かなかった時の見出し）。</summary>
    public static string TypeLabel(string type) => type switch
    {
        PluginMenuAsks.UnityPackage => "unitypackage",
        PluginMenuAsks.Image => "画像",
        _ => "ファイル",
    };

    public static PluginAskField For(PluginAskQuestion question) => question.Ask.Type switch
    {
        PluginMenuAsks.Text => new PluginAskTextField(question.Ask),
        PluginMenuAsks.Number => new PluginAskNumberField(question.Ask),
        PluginMenuAsks.Choice => new PluginAskChoiceField(question.Ask),
        PluginMenuAsks.Image => new PluginAskImageField(question),
        _ => new PluginAskListField(question),
    };

    protected static string? DefaultText(PluginMenuAskRef ask)
        => ask.Default is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;
}

/// <summary>商品の物から選ぶ候補1つ（unitypackage・ファイル・画像）。</summary>
public sealed class PluginAskOption(PluginAskCandidate candidate)
{
    private BitmapSource? _thumbnail;
    private bool _triedThumbnail;

    public string Key => candidate.Key;

    public string Label => candidate.Label;

    /// <summary>右に小さく添える物（入っている zip・フォルダの名前）。</summary>
    public string? Detail => candidate.Detail;

    public bool HasDetail => !string.IsNullOrEmpty(candidate.Detail);

    /// <summary>
    /// 画像の候補の縮めた絵。112 幅で読み、元の大きさで持たない（商品の画像は数 MB あり、候補が数十枚になる。docs/dev/wpf.md「画像のメモリ」）。
    /// 読めない絵は空のまま（名前で選べる）
    /// </summary>
    public BitmapSource? Thumbnail
    {
        get
        {
            if (!_triedThumbnail && candidate.ImagePath is { } path)
            {
                _triedThumbnail = true;
                try
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.UriSource = new Uri(path);
                    image.DecodePixelWidth = 112;
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    image.EndInit();
                    image.Freeze();
                    _thumbnail = image;
                }
                catch (Exception exception) when (exception is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                {
                    _thumbnail = null;
                }
            }

            return _thumbnail;
        }
    }
}

/// <summary>unitypackage・ファイルを一覧から1つ選ぶ。最初はどれも選ばない（取り違えて送らない）。</summary>
public class PluginAskListField : PluginAskField
{
    private PluginAskOption? _selected;

    public PluginAskListField(PluginAskQuestion question)
        : base(question.Ask, question.Ask.Label ?? TypeLabel(question.Ask.Type))
        => Options = question.Candidates.Select(candidate => new PluginAskOption(candidate)).ToList();

    public IReadOnlyList<PluginAskOption> Options { get; }

    public PluginAskOption? Selected
    {
        get => _selected;
        set
        {
            if (SetField(ref _selected, value))
            {
                Raise();
            }
        }
    }

    public override string? Pick => _selected?.Key;
}

/// <summary>画像を縮めた絵の並びから1枚選ぶ。</summary>
public sealed class PluginAskImageField(PluginAskQuestion question) : PluginAskListField(question);

/// <summary>1行の文字。空も答え（ソフトが決める）。打てる字数は maxLength まで。</summary>
public sealed class PluginAskTextField : PluginAskField
{
    private string _text;

    public PluginAskTextField(PluginMenuAskRef ask)
        : base(ask, ask.Label ?? string.Empty)
        => _text = DefaultText(ask) ?? string.Empty;

    public int MaxLength => Ask.MaxLength ?? PluginMenuAsks.DefaultTextLength;

    public string Text
    {
        get => _text;
        set
        {
            if (SetField(ref _text, value ?? string.Empty))
            {
                Raise();
            }
        }
    }

    // 貼り付けた改行などは入れられない（API の側と同じ確かめ）
    public override string? Pick => PluginMenuAsks.TextAnswerOk(_text, Ask) ? _text : null;
}

/// <summary>数。範囲の外・読めない時は欄の下に言い、OK を押せない。</summary>
public sealed class PluginAskNumberField : PluginAskField
{
    private string _text;

    public PluginAskNumberField(PluginMenuAskRef ask)
        : base(ask, ask.Label ?? string.Empty)
        => _text = ask.Default is { ValueKind: JsonValueKind.Number } number ? number.GetDouble().ToString(CultureInfo.InvariantCulture) : string.Empty;

    public string Text
    {
        get => _text;
        set
        {
            if (SetField(ref _text, value ?? string.Empty))
            {
                Raise();
                OnPropertyChanged(nameof(ErrorText));
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    /// <summary>入れられる範囲（欄の右に出す。範囲が無ければ空）。</summary>
    public string RangeText => (Ask.Min, Ask.Max) switch
    {
        ({ } low, { } high) => $"{Format(low)}〜{Format(high)}",
        ({ } low, null) => $"{Format(low)}以上",
        (null, { } high) => $"{Format(high)}以下",
        _ => string.Empty,
    };

    public override string? Pick
        => PluginMenuAsks.TryReadNumber(_text, out var value) && PluginMenuAsks.NumberOk(value, Ask.Min, Ask.Max, Ask.Integer == true)
            ? value.ToString(CultureInfo.InvariantCulture)
            : null;

    /// <summary>打ち始めてから合わない時だけ言う（開いた直後の空の欄で叱らない）。</summary>
    public string ErrorText => _text.Length == 0 || Pick is not null
        ? string.Empty
        : Ask.Integer == true ? (RangeText.Length > 0 ? $"{RangeText}の整数を入力してください。" : "整数を入力してください。")
        : RangeText.Length > 0 ? $"{RangeText}の数を入力してください。" : "数を入力してください。";

    public bool HasError => ErrorText.Length > 0;

    private static string Format(double value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>選択肢から1つ。default が無ければ選ぶまで OK を押せない。</summary>
public sealed class PluginAskChoiceField : PluginAskField
{
    private string? _selected;

    public PluginAskChoiceField(PluginMenuAskRef ask)
        : base(ask, ask.Label ?? string.Empty)
        => _selected = DefaultText(ask);

    public IReadOnlyList<string> Options => Ask.Options ?? [];

    public string? Selected
    {
        get => _selected;
        set
        {
            if (SetField(ref _selected, value))
            {
                Raise();
            }
        }
    }

    public override string? Pick => _selected is { } chosen && Options.Contains(chosen, StringComparer.Ordinal) ? chosen : null;
}

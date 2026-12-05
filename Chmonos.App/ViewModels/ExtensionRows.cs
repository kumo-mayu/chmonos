using System.Globalization;
using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 「ほかのソフトの情報」の節（docs/spec/local-api-extensions.md「名前空間の決まり・画面・上限」）。ソフト（名前空間）1つ分。
/// 商品ページのほか、改変の画面・ショップの画面・編集画面でも同じ形で使う（付け先は <see cref="ExtensionTarget"/> で受ける）
/// </summary>
public sealed class ExtensionSection : ViewModelBase
{
    private bool _isOpen = true;

    public required string Namespace { get; init; }

    /// <summary>ソフトの見出し（宣言の表示名。無ければソフトの名前、それも無ければ名前空間）。</summary>
    public required string Title { get; init; }

    public required IReadOnlyList<ExtensionGroupBlock> Groups { get; init; }

    /// <summary>折りたたみ。開いた状態で始める（見るために開いた画面なので、畳んで始めると中身があるのに見えない）。</summary>
    public bool IsOpen
    {
        get => _isOpen;
        set => SetField(ref _isOpen, value);
    }
}

/// <summary>同じ <c>group</c> の欄のまとまり（group の無い欄は見出しの無いまとまり）。</summary>
public sealed class ExtensionGroupBlock
{
    public string? Heading { get; init; }

    public bool HasHeading => !string.IsNullOrEmpty(Heading);

    public required IReadOnlyList<ExtensionValueRow> Rows { get; init; }
}

/// <summary>出し方（XAML の出し分け）。</summary>
public enum ExtensionRowKind
{
    Text,
    Names,
    Link,
    Table,

    /// <summary>人が直せる欄の入力（編集画面だけ）。</summary>
    Input,
}

/// <summary>欄1つの行（表示名と値）。</summary>
public sealed class ExtensionValueRow
{
    public required string Label { get; init; }

    public required ExtensionRowKind Kind { get; init; }

    /// <summary>文字で出す値（<see cref="ExtensionRowKind.Text"/>）。URL では書かれたままの全体（ユーザ判断 2026-12-05：前はドメインだけ）。</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>押して開く値（<see cref="ExtensionRowKind.Link"/>。http・https・手元の file:///）。開く先は押した時に字から判定し直す（<see cref="Services.Shell.OpenExtensionLinkAsync"/>）。</summary>
    public ExtensionLink? Link { get; init; }

    /// <summary>吹き出しに出す全体（Link の書かれたままの字）。</summary>
    public string? Url => Link?.Shown;

    /// <summary>手元のファイル・フォルダ（右クリックで「フォルダを開く」「既定のアプリで開く」を出す）。</summary>
    public bool IsLocalFile => Link?.Kind == ExtensionLinkKind.LocalFile;

    /// <summary>
    /// 右クリックに「既定のアプリで開く」を出すか。実行できる物には出さない（ユーザ判断 2026-12-05）。拡張子の字だけで決め、
    /// ディスクは見ない（行を組むのは画面を開く時で、外付けやネットワークだと待たされる）
    /// </summary>
    public bool CanOpenWithApp => Link is { Kind: ExtensionLinkKind.LocalFile } link && !ExtensionLinks.IsRunnable(link.Target);

    public RelayCommand OpenCommand => new(() => Services.Shell.OpenExtensionLinkAsync(Link?.Shown).Forget());

    public RelayCommand OpenFolderCommand => new(() => Services.Shell.RevealLocalLinkAsync(Link?.Shown).Forget());

    public RelayCommand OpenWithAppCommand => new(() => Services.Shell.OpenLocalLinkWithAppAsync(Link?.Shown).Forget());

    public RelayCommand CopyLinkCommand => new(() => { if (Link is { } link) { Services.ClipboardText.TrySet(link.Shown); } });

    public IReadOnlyList<ExtensionNameTag> Names { get; init; } = [];

    public ExtensionTable? Table { get; init; }

    /// <summary>直せる欄の入力（<see cref="ExtensionRowKind.Input"/>。編集画面だけ）。</summary>
    public ExtensionFieldInput? Input { get; init; }

    public bool IsInput => Kind == ExtensionRowKind.Input;

    public bool IsText => Kind == ExtensionRowKind.Text;

    public bool IsNames => Kind == ExtensionRowKind.Names;

    public bool IsLink => Kind == ExtensionRowKind.Link;

    public bool IsTable => Kind == ExtensionRowKind.Table;
}

/// <summary>
/// 名前の札1つ（<c>avatarList</c>）。登録簿に無いアバターは ID のまま出し、押せない（ユーザ判断 2026-11-29：
/// 押せるのは登録簿にあるアバターだけで、押すとほかの画面の対応アバターの札と同じくそのアバターを開く）
/// </summary>
public sealed class ExtensionNameTag
{
    public required string Text { get; init; }

    public required string ItemId { get; init; }

    public required bool IsKnown { get; init; }

    /// <summary>押した時にそのアバターを開く命令。登録簿に無い札・開く先を渡されなかった時は null（押せない札）。</summary>
    public RelayCommand? OpenCommand { get; init; }

    public bool CanOpen => OpenCommand is not null;

    /// <summary>XAML の出し分け用（押せない札）。</summary>
    public bool IsPlain => OpenCommand is null;

    public string Tip => !IsKnown ? "アバターの管理にありません。" : CanOpen ? $"{Text}を開く" : $"商品ID {ItemId}";
}

/// <summary>
/// 小さな表。初めは最初の数行だけ出し、「ほか n 行」を押すと全部の行を出す（ユーザ判断 2026-11-29）。
/// 開いた後は「畳む」で最初の数行に戻せる（商品ページのバリエーションなどの畳み方と同じ。覚えない）
/// </summary>
public sealed class ExtensionTable : ViewModelBase
{
    private bool _isExpanded;

    public ExtensionTable()
    {
        ToggleCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
    }

    public required IReadOnlyList<string> Headers { get; init; }

    /// <summary>値にある全部の行（上限は書く時に 1,000 行で止めてある）。</summary>
    public required IReadOnlyList<IReadOnlyList<string>> AllRows { get; init; }

    /// <summary>今出す行（畳んでいる間は最初の <see cref="ExtensionRows.TableRowsShown"/> 行）。</summary>
    public IReadOnlyList<IReadOnlyList<string>> Rows
        => _isExpanded ? AllRows : AllRows.Take(ExtensionRows.TableRowsShown).ToList();

    /// <summary>畳んだ時に隠れる行の数。</summary>
    public int MoreCount => Math.Max(0, AllRows.Count - ExtensionRows.TableRowsShown);

    public bool HasMore => MoreCount > 0;

    public string MoreText => $"ほか {MoreCount:N0} 行";

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetField(ref _isExpanded, value))
            {
                OnPropertyChanged(nameof(Rows));
                OnPropertyChanged(nameof(RowsRevision));
                OnPropertyChanged(nameof(ToggleText));
                OnPropertyChanged(nameof(ToggleTip));
            }
        }
    }

    /// <summary>出す行の数。画面の Grid が組み直す合図（Rows は読む度に別の物になるので、数で見る）。</summary>
    public int RowsRevision => Rows.Count;

    public string ToggleText => _isExpanded ? "畳む" : MoreText;

    public string ToggleTip => _isExpanded ? $"最初の {ExtensionRows.TableRowsShown} 行だけにします。" : "残りの行も出します。";

    public RelayCommand ToggleCommand { get; }
}

/// <summary>直せる欄の入力を作る口（編集画面だけが渡す）。値の無い欄は opened が null。</summary>
public delegate ExtensionFieldInput ExtensionInputFactory(string ns, ExtensionField field, JsonElement? opened);

/// <summary>
/// 外のソフトが書いた値を、画面の行にする（読むだけ。編集画面では直せる欄を入力の部品にする）。読む係（<see cref="Load"/>）と、行にする純粋な関数（<see cref="Build"/>）に分ける。
/// 型ごとの書き方をここ1か所に置き、どの画面も同じ書き方で出す
/// </summary>
public static class ExtensionRows
{
    /// <summary>
    /// 表で最初に見せる行の数。5 は [仮]：試着の結果のような「アバターごと」の表で、よく使う数体が入り、節が画面の高さを取りすぎない数。
    /// 全部の行は「ほか n 行」を押すと出る（ユーザ判断 2026-11-29）
    /// </summary>
    public const int TableRowsShown = 5;

    private static readonly CultureInfo Japanese = CultureInfo.GetCultureInfo("ja-JP");

    /// <summary>
    /// 付け先1つの節を読む。宣言の無い名前空間の値は読まない（宣言を回すので出てこない）。隠した欄・隠した列・消している途中の欄は
    /// <see cref="ExtensionValues.Visible"/> と <see cref="Build"/> で落とす。メモ欄は読まない（持ち主のソフトだけの物）。
    /// ファイルを読むので画面のスレッドで呼ばない
    /// </summary>
    public static IReadOnlyList<ExtensionSection> Load(
        ExtensionRepository repository, ExtensionTarget target, Func<string, string?> avatarName, Action<string>? openAvatar = null,
        ExtensionInputFactory? input = null)
    {
        var sources = new List<(string, ExtensionSchemaFile, IReadOnlyDictionary<string, JsonElement>)>();
        foreach (var (ns, schema) in repository.LoadAllSchemas())
        {
            try
            {
                if (repository.LoadValues(ns, target) is { } file)
                {
                    sources.Add((ns, schema, ExtensionValues.Visible(schema, file, showHidden: false)));
                }
                else if (input is not null && schema.Fields.Any(IsEditable))
                {
                    // 編集画面では、値がまだ無いソフトでも直せる欄があれば節を出す（人が初めて入れる所なので）
                    sources.Add((ns, schema, new Dictionary<string, JsonElement>(StringComparer.Ordinal)));
                }
            }
            catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException or JsonException)
            {
                // 1つのソフトの壊れたファイルで、ほかのソフトの節まで出なくしない
            }
        }

        return Build(sources, avatarName, openAvatar, input);
    }

    /// <summary>
    /// ファイルの行の印と、押した時に出す値（商品ページのローカルファイルの欄）。行ごとにファイルを読まず、名前空間ごとに
    /// 「どのファイルに値があるか」を1回で集め（<see cref="ExtensionRepository.FileKeysWithValues"/>）、値のあるファイルだけを読む。
    /// 返すのは、出す値が1つでもあるファイルだけ（鍵は大文字のハッシュ）。ファイルを読むので画面のスレッドで呼ばない
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<ExtensionSection>> LoadForFiles(
        ExtensionRepository repository, IEnumerable<string> hashes, Func<string, string?> avatarName, Action<string>? openAvatar = null)
    {
        var wanted = hashes.Select(hash => ExtensionTarget.File(hash)?.Key).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var sourcesByHash = new Dictionary<string, List<(string, ExtensionSchemaFile, IReadOnlyDictionary<string, JsonElement>)>>(StringComparer.Ordinal);
        if (wanted.Count == 0)
        {
            return new Dictionary<string, IReadOnlyList<ExtensionSection>>();
        }

        foreach (var (ns, schema) in repository.LoadAllSchemas())
        {
            try
            {
                foreach (var key in repository.FileKeysWithValues(ns).Where(wanted.Contains))
                {
                    if (ExtensionTarget.File(key) is { } target && repository.LoadValues(ns, target) is { } file)
                    {
                        if (!sourcesByHash.TryGetValue(key, out var list))
                        {
                            sourcesByHash[key] = list = [];
                        }

                        list.Add((ns, schema, ExtensionValues.Visible(schema, file, showHidden: false)));
                    }
                }
            }
            catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException or JsonException)
            {
                // 1つのソフトの壊れたファイルで、ほかのソフトの印まで出なくしない
            }
        }

        var result = new Dictionary<string, IReadOnlyList<ExtensionSection>>(StringComparer.Ordinal);
        foreach (var (key, sources) in sourcesByHash)
        {
            if (Build(sources, avatarName, openAvatar) is { Count: > 0 } sections)
            {
                result[key] = sections;
            }
        }

        return result;
    }

    /// <summary>
    /// 編集画面で入力の部品にする欄か（宣言の <c>editable: true</c>。表は部品が大きいので直せない。docs/spec/local-api-extensions.md「画面」）。
    /// 消している途中の欄は <see cref="Build"/> の側で落とす
    /// </summary>
    public static bool IsEditable(ExtensionField field)
        => field.Editable == true && field.Type != ExtensionFieldTypes.Table && ExtensionFieldTypes.All.Contains(field.Type);

    /// <summary>
    /// ソフトごとの宣言と見える値から節を作る。並びは宣言の欄の順。group の欄は、その group の最初の欄の所にまとめて置く。
    /// 値の無い（空の）欄は行にせず、行が1つも無いソフトは節を作らない
    /// </summary>
    public static IReadOnlyList<ExtensionSection> Build(
        IEnumerable<(string Namespace, ExtensionSchemaFile Schema, IReadOnlyDictionary<string, JsonElement> Values)> sources,
        Func<string, string?> avatarName,
        Action<string>? openAvatar = null,
        ExtensionInputFactory? input = null)
    {
        var sections = new List<ExtensionSection>();
        foreach (var (ns, schema, values) in sources)
        {
            var groups = new List<(string? Heading, List<ExtensionValueRow> Rows)>();
            foreach (var field in schema.Fields)
            {
                if (ExtensionSchemas.IsDeleting(schema, field.Key))
                {
                    continue;
                }

                ExtensionValueRow? row;
                if (input is not null && IsEditable(field))
                {
                    // 直せる欄は値が無くても部品で出す（入れる所が無いと、人が初めて入れられない）
                    row = new ExtensionValueRow
                    {
                        Label = FirstText(field.Label) ?? field.Key,
                        Kind = ExtensionRowKind.Input,
                        Input = input(ns, field, values.TryGetValue(field.Key, out var opened) ? opened : null),
                    };
                }
                else if (!values.TryGetValue(field.Key, out var value) || (row = Row(field, value, avatarName, openAvatar)) is null)
                {
                    continue;
                }

                var heading = string.IsNullOrWhiteSpace(field.Group) ? null : field.Group.Trim();
                var index = heading is null ? -1 : groups.FindIndex(group => group.Heading == heading);
                if (index >= 0)
                {
                    groups[index].Rows.Add(row);
                }
                else if (heading is null && groups.Count > 0 && groups[^1].Heading is null)
                {
                    // 見出しの無い欄は、続いている間は1つのまとまりにする（group の間に挟まった欄は、そこで切る）
                    groups[^1].Rows.Add(row);
                }
                else
                {
                    groups.Add((heading, [row]));
                }
            }

            if (groups.Count == 0)
            {
                continue;
            }

            sections.Add(new ExtensionSection
            {
                Namespace = ns,
                Title = FirstText(schema.Label, schema.Software) ?? ns,
                Groups = groups.Select(group => new ExtensionGroupBlock { Heading = group.Heading, Rows = group.Rows }).ToList(),
            });
        }

        return sections;
    }

    /// <summary>欄1つの行。値が空（null・空の文字・空の並び・空の表）なら null。</summary>
    public static ExtensionValueRow? Row(ExtensionField field, JsonElement value, Func<string, string?> avatarName, Action<string>? openAvatar = null)
    {
        if (IsEmpty(value))
        {
            return null;
        }

        var label = FirstText(field.Label) ?? field.Key;
        switch (field.Type)
        {
            case ExtensionFieldTypes.AvatarList when value.ValueKind == JsonValueKind.Array:
                var names = value.EnumerateArray()
                    .Where(one => one.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(one.GetString()))
                    .Select(one => NameTag(one.GetString()!, avatarName, openAvatar))
                    .ToList();
                return names.Count == 0 ? null : new ExtensionValueRow { Label = label, Kind = ExtensionRowKind.Names, Names = names };

            case ExtensionFieldTypes.Url when LinkOf(value) is { } link:
                return new ExtensionValueRow { Label = label, Kind = ExtensionRowKind.Link, Text = link.Shown, Link = link };

            case ExtensionFieldTypes.Table when value.ValueKind == JsonValueKind.Array:
                return Table(field, value, avatarName) is { } table
                    ? new ExtensionValueRow { Label = label, Kind = ExtensionRowKind.Table, Table = table }
                    : null;

            default:
                return new ExtensionValueRow { Label = label, Kind = ExtensionRowKind.Text, Text = Text(field, value, avatarName) };
        }
    }

    /// <summary>
    /// 値を1行の文字にする（表のセルも同じ）。型に合わない値（手で書き換えたファイル）は例外にせず、JSON の文字のまま出す
    /// （黙って消すと、値があるのに出ない理由が分からない）
    /// </summary>
    public static string Text(ExtensionField field, JsonElement value, Func<string, string?> avatarName)
    {
        if (IsEmpty(value))
        {
            return "—";
        }

        switch (field.Type)
        {
            case ExtensionFieldTypes.Number when value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number):
                // 桁区切りを付け、小数は3桁まで（ポリゴン数・容量のような数で、それより細かい桁は読まれない）
                var text = number.ToString("#,0.###", Japanese);
                return string.IsNullOrWhiteSpace(field.Unit) ? text : $"{text} {field.Unit.Trim()}";

            case ExtensionFieldTypes.Bool when value.ValueKind is JsonValueKind.True or JsonValueKind.False:
                return value.GetBoolean() ? "はい" : "いいえ";

            case ExtensionFieldTypes.Choice when value.ValueKind == JsonValueKind.String:
                // 宣言から消えた選択肢の値は、値の文字のまま出す（ソフトが選択肢を減らしても、値は残っている）
                var chosen = value.GetString()!;
                return (field.Options ?? []).FirstOrDefault(option => option.Value == chosen) is { } option && FirstText(option.Label) is { } shown
                    ? shown
                    : chosen;


            case ExtensionFieldTypes.TextList when value.ValueKind == JsonValueKind.Array:
                return string.Join("、", value.EnumerateArray().Select(one => one.ValueKind == JsonValueKind.String ? one.GetString() : one.GetRawText()));

            case ExtensionFieldTypes.AvatarList when value.ValueKind == JsonValueKind.Array:
                return string.Join("、", value.EnumerateArray().Select(one => one.ValueKind == JsonValueKind.String
                    ? NameTag(one.GetString()!, avatarName).Text
                    : one.GetRawText()));

            case ExtensionFieldTypes.Table when value.ValueKind == JsonValueKind.Array:
                return $"{value.GetArrayLength():N0} 行";

            default:
                // 文字・日付（yyyy-MM-dd のまま。入手日と同じ書き方）と、型に合わない値
                return value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
        }
    }

    private static ExtensionTable? Table(ExtensionField field, JsonElement value, Func<string, string?> avatarName)
    {
        var columns = field.Columns ?? [];
        var rows = value.EnumerateArray().Where(row => row.ValueKind == JsonValueKind.Object && row.EnumerateObject().Any(cell => !IsEmpty(cell.Value))).ToList();
        if (columns.Count == 0 || rows.Count == 0)
        {
            return null;
        }

        return new ExtensionTable
        {
            Headers = columns.Select(column => FirstText(column.Label) ?? column.Key).ToList(),
            AllRows = rows
                .Select(row => (IReadOnlyList<string>)columns
                    .Select(column => row.TryGetProperty(column.Key, out var cell) ? Text(column, cell, avatarName) : "—")
                    .ToList())
                .ToList(),
        };
    }

    private static ExtensionNameTag NameTag(string itemId, Func<string, string?> avatarName, Action<string>? openAvatar = null)
        => avatarName(itemId) is { Length: > 0 } name
            ? new ExtensionNameTag
            {
                Text = name,
                ItemId = itemId,
                IsKnown = true,
                OpenCommand = openAvatar is null ? null : new RelayCommand(() => openAvatar(itemId)),
            }
            : new ExtensionNameTag { Text = itemId, ItemId = itemId, IsKnown = false };

    /// <summary>
    /// 押せる値（書く時にも確かめているが、ファイルは手で書き換えられるので、押せる物にする前にもう一度見る。
    /// javascript: や UNC は押させず、文字のまま出す）
    /// </summary>
    private static ExtensionLink? LinkOf(JsonElement value)
        => value.ValueKind == JsonValueKind.String ? ExtensionLinks.Parse(value.GetString()) : null;

    private static bool IsEmpty(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => true,
        JsonValueKind.String => string.IsNullOrWhiteSpace(value.GetString()),
        JsonValueKind.Array => value.GetArrayLength() == 0,
        _ => false,
    };

    private static string? FirstText(params string?[] texts)
        => texts.FirstOrDefault(text => !string.IsNullOrWhiteSpace(text))?.Trim();
}

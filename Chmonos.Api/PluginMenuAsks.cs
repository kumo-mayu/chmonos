using System.Globalization;
using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Query;

namespace Chmonos.Api;

/// <summary>
/// 押した時に Chmonos が人に聞く物（メニューの項目の <c>ask</c>。docs/spec/plugin-menu-ask.md）：検証・控えの形・押せる条件・聞く物の候補・答えの組み立て。
/// 答えは人が選んだ物の鍵（<see cref="PluginAskCandidate.Key"/>・打った文字）だけを App から受け、値はここで今の写しから作る
/// （読み取りの API と同じ写し方を通し、窓を開いている間に消えた物を送らない）
/// </summary>
public static class PluginMenuAsks
{
    public const string UnityPackage = "unityPackage";
    public const string Image = "image";
    public const string File = "file";
    public const string Text = "text";
    public const string Number = "number";
    public const string Choice = "choice";

    /// <summary>知っている種類（並びは窓の説明と仕様書の順）。</summary>
    public static IReadOnlyList<string> Types { get; } = [UnityPackage, Image, File, Text, Number, Choice];

    /// <summary>その商品の物から選ぶ種類（商品が1つに決まる時だけ押せる）。</summary>
    public static bool PerItem(string type) => type is UnityPackage or Image or File;

    /// <summary>商品ごとに選ぶ種類を置ける場所。改変・ショップ・アバターは持ち主の商品が1つに決まらない（アバターは商品の無い物がある）。</summary>
    private static readonly IReadOnlyList<string> PerItemWheres = [PluginMenus.WhereItem, PluginMenus.WhereSelection, PluginMenus.WhereFile, PluginMenus.WhereUnityPackage];

    /// <summary>1つの項目で聞く数。窓1枚に縦に並べ、画像の候補も並ぶので、ボタンが画面の外に出ない程度。</summary>
    public const int MaxAsks = 8;

    /// <summary>文字の欄の最長（maxLength の上限）。1行の入力欄に打つ名前・短いメモの見込み。</summary>
    public const int MaxTextLength = 500;

    /// <summary>maxLength を書かなかった時の最長。</summary>
    public const int DefaultTextLength = 100;

    /// <summary>選択肢の数。窓のドロップダウンで探さずに選べる程度。</summary>
    public const int MaxOptions = 20;

    /// <summary>
    /// 項目の <c>ask</c> を読む（無い・空なら null）。合わなければ 400：黙って捨てると、ソフトが答えを当てにしたまま答えの無い知らせが届く。
    /// 知らない種類・欄も断る（新しい版の聞き方を古い版が別の聞き方で出さない。when の知らない条件と同じ考え）
    /// </summary>
    internal static IReadOnlyList<PluginMenuAskRef>? Parse(JsonElement element, string itemId, IReadOnlyList<string> where)
    {
        if (!element.TryGetProperty("ask", out var asks) || asks.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (asks.ValueKind != JsonValueKind.Array)
        {
            throw Invalid(itemId, "ask は、聞く物の配列にしてください。");
        }

        if (asks.GetArrayLength() == 0)
        {
            return null;
        }

        if (asks.GetArrayLength() > MaxAsks)
        {
            throw Invalid(itemId, $"ask は{MaxAsks}個までです。");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<PluginMenuAskRef>();
        foreach (var ask in asks.EnumerateArray())
        {
            if (ask.ValueKind != JsonValueKind.Object)
            {
                throw Invalid(itemId, "ask の1つ1つは、id と type を持つオブジェクトにしてください。");
            }

            var id = ask.TryGetProperty("id", out var idValue) && idValue.ValueKind == JsonValueKind.String ? idValue.GetString()!.Trim() : string.Empty;
            if (id.Length == 0 || id.Length > PluginMenus.MaxIdLength || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            {
                throw Invalid(itemId, $"ask の id は英数字と - _ . の{PluginMenus.MaxIdLength}字までで書いてください。");
            }

            if (!ids.Add(id))
            {
                throw Invalid(itemId, $"ask の id「{id}」が2つあります。");
            }

            var type = ask.TryGetProperty("type", out var typeValue) && typeValue.ValueKind == JsonValueKind.String ? typeValue.GetString() : null;
            if (type is null || !Types.Contains(type))
            {
                throw QueryException.Invalid("unknownAsk", $"項目「{itemId}」の ask「{id}」の type に知らない種類があります。使えるのは {string.Join("・", Types)} です。");
            }

            result.Add(ParseOne(ask, itemId, id, type, where));
        }

        return result;
    }

    private static PluginMenuAskRef ParseOne(JsonElement ask, string itemId, string id, string type, IReadOnlyList<string> where)
    {
        string[] allowed = type switch
        {
            Text => ["id", "type", "label", "maxLength", "default"],
            Number => ["id", "type", "label", "min", "max", "integer", "default"],
            Choice => ["id", "type", "label", "options", "default"],
            _ => ["id", "type", "label"],
        };
        foreach (var property in ask.EnumerateObject())
        {
            if (!allowed.Contains(property.Name, StringComparer.Ordinal))
            {
                throw QueryException.Invalid("unknownAsk", $"項目「{itemId}」の ask「{id}」（{type}）に知らない欄 {property.Name} があります。使えるのは {string.Join("・", allowed)} です。");
            }
        }

        if (PerItem(type) && where.Any(place => !PerItemWheres.Contains(place)))
        {
            throw Invalid(itemId, $"ask の {type} は、商品が1つに決まる場所（{string.Join("・", PerItemWheres)}）だけの項目に書けます。");
        }

        // 窓に出す名前なので、項目の名前と同じ決まり。商品から選ぶ種類は無くてよい（窓が種類の名前を出す）
        var label = ask.TryGetProperty("label", out var labelValue) && labelValue.ValueKind == JsonValueKind.String ? labelValue.GetString()!.Trim() : null;
        if (labelValue.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.String)
            || (label is null && !PerItem(type))
            || (label is not null && (label.Length == 0 || label.Length > PluginMenus.MaxLabelLength || label.Any(char.IsControl))))
        {
            throw Invalid(itemId, $"ask「{id}」の label を{PluginMenus.MaxLabelLength}字までで書いてください（改行などの制御文字は使えません）。");
        }

        switch (type)
        {
            case Text:
            {
                int? maxLength = null;
                if (ask.TryGetProperty("maxLength", out var max) && max.ValueKind != JsonValueKind.Null)
                {
                    if (!max.TryGetInt32(out var length) || length < 1 || length > MaxTextLength)
                    {
                        throw Invalid(itemId, $"ask「{id}」の maxLength は 1〜{MaxTextLength} の整数にしてください。");
                    }

                    maxLength = length;
                }

                var text = DefaultOf(ask);
                if (text is { } value && (value.ValueKind != JsonValueKind.String || !TextOk(value.GetString()!, maxLength ?? DefaultTextLength)))
                {
                    throw Invalid(itemId, $"ask「{id}」の default は、maxLength までの制御文字の無い文字列にしてください。");
                }

                return new PluginMenuAskRef(id, type, label, MaxLength: maxLength, Default: text);
            }

            case Number:
            {
                bool? integer = null;
                if (ask.TryGetProperty("integer", out var flag) && flag.ValueKind != JsonValueKind.Null)
                {
                    integer = flag.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        _ => throw Invalid(itemId, $"ask「{id}」の integer は true か false にしてください。"),
                    };
                }

                var min = NumberOf(ask, "min", itemId, id);
                var max = NumberOf(ask, "max", itemId, id);
                if (integer == true && (min is { } m && m != Math.Floor(m) || max is { } x && x != Math.Floor(x)))
                {
                    throw Invalid(itemId, $"ask「{id}」の min・max は、integer の時は整数にしてください。");
                }
                if (min is { } low && max is { } high && low > high)
                {
                    throw Invalid(itemId, $"ask「{id}」の min は max 以下にしてください。");
                }

                var number = DefaultOf(ask);
                if (number is { } value && (value.ValueKind != JsonValueKind.Number || !NumberOk(value.GetDouble(), min, max, integer == true)))
                {
                    throw Invalid(itemId, $"ask「{id}」の default は、min〜max の数にしてください。");
                }

                return new PluginMenuAskRef(id, type, label, Min: min, Max: max, Default: number, Integer: integer);
            }

            case Choice:
            {
                if (!ask.TryGetProperty("options", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() is 0 or > MaxOptions)
                {
                    throw Invalid(itemId, $"ask「{id}」の options に、選択肢を1〜{MaxOptions}個の文字列で書いてください。");
                }

                var options = new List<string>();
                foreach (var option in list.EnumerateArray())
                {
                    var text = option.ValueKind == JsonValueKind.String ? option.GetString()!.Trim() : string.Empty;
                    if (text.Length == 0 || text.Length > PluginMenus.MaxLabelLength || text.Any(char.IsControl) || options.Contains(text, StringComparer.Ordinal))
                    {
                        throw Invalid(itemId, $"ask「{id}」の options は、{PluginMenus.MaxLabelLength}字までの重ならない文字列にしてください（改行などの制御文字は使えません）。");
                    }

                    options.Add(text);
                }

                var chosen = DefaultOf(ask);
                if (chosen is { } value && (value.ValueKind != JsonValueKind.String || !options.Contains(value.GetString()!, StringComparer.Ordinal)))
                {
                    throw Invalid(itemId, $"ask「{id}」の default は、options のどれかにしてください。");
                }

                return new PluginMenuAskRef(id, type, label, Default: chosen, Options: options);
            }

            default:
                return new PluginMenuAskRef(id, type, label);
        }
    }

    private static QueryException Invalid(string itemId, string message) => QueryException.Invalid("invalidAsk", $"項目「{itemId}」の{message}");

    private static JsonElement? DefaultOf(JsonElement ask)
        => ask.TryGetProperty("default", out var value) && value.ValueKind != JsonValueKind.Null ? value.Clone() : null;

    private static double? NumberOf(JsonElement ask, string name, string itemId, string id)
    {
        if (!ask.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Number || !double.IsFinite(value.GetDouble()))
        {
            throw Invalid(itemId, $"ask「{id}」の {name} は数にしてください。");
        }

        return value.GetDouble();
    }

    private static bool TextOk(string text, int maxLength) => text.Length <= maxLength && !text.Any(char.IsControl);

    /// <summary>数の答えに入れられるか（有限・範囲の中・integer なら整数）。窓の入力の確かめも同じ物を使う。</summary>
    public static bool NumberOk(double value, double? min, double? max, bool integer)
        => double.IsFinite(value) && (min is not { } low || value >= low) && (max is not { } high || value <= high) && (!integer || value == Math.Floor(value));

    /// <summary>窓に打った数を読む（不変カルチャ。全角の数字や桁の区切りは受けない）。</summary>
    public static bool TryReadNumber(string text, out double value)
        => double.TryParse(text.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

    /// <summary>文字の答えに入れられるか（窓の確かめも同じ物）。</summary>
    public static bool TextAnswerOk(string text, PluginMenuAskRef ask) => TextOk(text, ask.MaxLength ?? DefaultTextLength);

    /// <summary>控えに書く形へ（無ければ null：欄ごと書かない）。</summary>
    internal static IReadOnlyList<PluginMenuAskRecord>? ToRecords(IReadOnlyList<PluginMenuAskRef>? asks)
        => asks?.Select(ask => new PluginMenuAskRecord
        {
            Id = ask.Id,
            Type = ask.Type,
            Label = ask.Label,
            MaxLength = ask.MaxLength,
            Min = ask.Min,
            Max = ask.Max,
            Default = ask.Default,
            Options = ask.Options,
            Integer = ask.Integer,
        }).ToList();

    /// <summary>
    /// 聞く物から決まる押せる条件（when の後に見る）。商品から選ぶ物は商品が1件の時だけ（選択で1回聞くと、どの商品の物か食い違う）、
    /// 候補が無ければ押せない（窓を開いても選べない）。押せない理由の文は when と同じく合う商品を肯定で言う
    /// </summary>
    public static PluginMenuReason Check(IReadOnlyList<PluginMenuAskRef>? asks, PluginMenuSpot spot, QuerySnapshot snapshot)
    {
        if (asks is null || !asks.Any(ask => PerItem(ask.Type)))
        {
            return PluginMenuReason.Ok;
        }

        if (spot.ItemIds.Count > 1)
        {
            return new PluginMenuReason(PluginMenuBlock.OneItemOnly);
        }

        if (spot.ItemIds.Count == 0 || !snapshot.ItemsById.TryGetValue(spot.ItemIds[0], out var item))
        {
            return new PluginMenuReason(PluginMenuBlock.NotLoaded);
        }

        foreach (var ask in asks.Where(ask => PerItem(ask.Type)))
        {
            if (Candidates(ask.Type, item, snapshot).Count == 0)
            {
                return new PluginMenuReason(ask.Type switch
                {
                    UnityPackage => PluginMenuBlock.NoUnityPackage,
                    Image => PluginMenuBlock.NoImage,
                    _ => PluginMenuBlock.NotOwned,
                });
            }
        }

        return PluginMenuReason.Ok;
    }

    /// <summary>
    /// 窓で聞く物と、聞かずに決まる物（候補が1つの商品の物・選択肢が1つの choice）。窓を出すのは <see cref="PluginAskPlan.Questions"/> が1つ以上の時だけ。
    /// 押せるか（<see cref="Check"/>）を通った後に呼ぶ
    /// </summary>
    public static PluginAskPlan Plan(IReadOnlyList<PluginMenuAskRef>? asks, PluginMenuSpot spot, QuerySnapshot snapshot)
    {
        if (asks is null)
        {
            return PluginAskPlan.None;
        }

        var item = spot.ItemIds.Count == 1 ? snapshot.ItemsById.GetValueOrDefault(spot.ItemIds[0]) : null;
        var questions = new List<PluginAskQuestion>();
        var picks = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var ask in asks)
        {
            IReadOnlyList<PluginAskCandidate> candidates = PerItem(ask.Type)
                ? item is null ? [] : Candidates(ask.Type, item, snapshot)
                : ask.Options?.Select(option => new PluginAskCandidate(option, option, null, null)).ToList() ?? [];
            if ((PerItem(ask.Type) || ask.Type == Choice) && candidates.Count == 1)
            {
                picks[ask.Id] = candidates[0].Key;
                continue;
            }

            questions.Add(new PluginAskQuestion(ask, candidates));
        }

        return new PluginAskPlan(questions, picks);
    }

    /// <summary>
    /// 人の答え（ask の id → 選んだ候補の鍵・打った文字）を知らせの値にする。今の写しで候補を引き直し、どれか1つでも合わなければ null
    /// （窓を開いている間にファイルや画像が消えた・入れられない値が来た。合う物だけを送らない）
    /// </summary>
    public static IReadOnlyDictionary<string, JsonElement>? Answers(
        IReadOnlyList<PluginMenuAskRef>? asks, PluginMenuSpot spot, QuerySnapshot snapshot, IReadOnlyDictionary<string, string>? picks)
    {
        if (asks is null)
        {
            return null;
        }

        var item = spot.ItemIds.Count == 1 ? snapshot.ItemsById.GetValueOrDefault(spot.ItemIds[0]) : null;
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var ask in asks)
        {
            if (picks is null || !picks.TryGetValue(ask.Id, out var pick))
            {
                return null;
            }

            JsonElement? value = ask.Type switch
            {
                Text => TextOk(pick, ask.MaxLength ?? DefaultTextLength) ? JsonSerializer.SerializeToElement(pick, QueryJson.Context.String) : null,
                Number => TryReadNumber(pick, out var number) && NumberOk(number, ask.Min, ask.Max, ask.Integer == true)
                    ? JsonSerializer.SerializeToElement(number, QueryJson.Context.Double)
                    : null,
                Choice => ask.Options?.Contains(pick, StringComparer.Ordinal) == true ? JsonSerializer.SerializeToElement(pick, QueryJson.Context.String) : null,
                _ => item is null ? null : Candidates(ask.Type, item, snapshot).FirstOrDefault(candidate => candidate.Key == pick)?.Value,
            };
            if (value is not { } element)
            {
                return null;
            }

            result[ask.Id] = element;
        }

        return result;
    }

    /// <summary>
    /// 商品から選ぶ物の候補。unitypackage は「Unity ▾」の行と同じ物（単体・zip の中・見つかっている登録したフォルダの中。読み取りの <c>/v1/unitypackages</c> と同じ範囲）で、
    /// 値は <c>where: unityPackage</c> の欄と同じ形。画像は商品ページに並ぶ物（<c>/v1/items/{id}?include=images</c> と同じ並び・範囲）。ファイルは見つかっている物
    /// </summary>
    internal static IReadOnlyList<PluginAskCandidate> Candidates(string type, ItemRecord item, QuerySnapshot snapshot)
    {
        switch (type)
        {
            case UnityPackage:
            {
                var result = new List<PluginAskCandidate>();
                foreach (var file in item.Local.OwnedFiles.Where(file => !file.IsRecordedMissing))
                {
                    var container = Path.GetFileName(file.Paths.FirstOrDefault() ?? string.Empty);
                    if (UnityHandoff.IsStandalonePackage(file))
                    {
                        result.Add(Package(item.Id, file.Hash, container, [], $"f:{file.Hash}:{container}", null));
                        continue;
                    }

                    foreach (var package in UnityHandoff.RecordedPackagesIn(file))
                    {
                        result.Add(Package(item.Id, file.Hash, package.Entry, package.Roots, $"f:{file.Hash}:{package.Entry}", container));
                    }
                }

                foreach (var folder in item.Local.LocalFolders.Where(folder => folder.MissingSince is null))
                {
                    foreach (var entry in folder.UnityPackages ?? [])
                    {
                        result.Add(Package(item.Id, null, entry, [], $"d:{folder.Path}:{entry}", Path.GetFileName(folder.Path.TrimEnd('\\', '/'))));
                    }
                }

                return result;
            }

            case Image:
                return (ItemMapper.Detail(item, snapshot, ItemIncludes.Images).Images ?? [])
                    .Select(image => new PluginAskCandidate(image.Name, image.Caption ?? image.Name, null, image.Path, JsonSerializer.SerializeToElement(image, QueryJson.Context.ImageRef)))
                    .ToList();

            case File:
                return ItemMapper.Detail(item, snapshot).Files
                    .Where(file => file.State != "missing")
                    .Select(file => new PluginAskCandidate(
                        file.Hash,
                        Path.GetFileName(file.Paths.FirstOrDefault() ?? file.Hash),
                        null,
                        null,
                        JsonSerializer.SerializeToElement(new PluginMenuFile(file.Hash, item.Id, file.Paths, file.State), QueryJson.Context.PluginMenuFile)))
                    .ToList();

            default:
                return [];
        }
    }

    private static PluginAskCandidate Package(string itemId, string? fileHash, string entry, IReadOnlyList<string> roots, string key, string? container)
        => new(
            key,
            Path.GetFileName(entry.Replace('\\', '/').TrimEnd('/')) is { Length: > 0 } name ? name : entry,
            container,
            null,
            JsonSerializer.SerializeToElement(new PluginMenuUnityPackage(itemId, fileHash, entry, roots), QueryJson.Context.PluginMenuUnityPackage));
}

/// <summary>
/// 聞く物の候補1つ。<see cref="Key"/> は App が答えとして返す鍵、<see cref="Label"/> は窓に出す名前、<see cref="Detail"/> は添える小さな文（入っている zip など）、
/// <see cref="ImagePath"/> は画像の候補の場所（縮めて出す）。<see cref="Value"/> は知らせに入れる値（choice は null：鍵がそのまま値）
/// </summary>
public sealed record PluginAskCandidate(string Key, string Label, string? Detail, string? ImagePath, JsonElement? Value = null);

/// <summary>窓で聞く物1つと、選ぶ種類なら候補。</summary>
public sealed record PluginAskQuestion(PluginMenuAskRef Ask, IReadOnlyList<PluginAskCandidate> Candidates);

/// <summary>押した時に聞く物の段取り：窓で聞く物と、聞かずに決まった物（id → 鍵）。</summary>
public sealed record PluginAskPlan(IReadOnlyList<PluginAskQuestion> Questions, IReadOnlyDictionary<string, string> Picks)
{
    public static PluginAskPlan None { get; } = new([], new Dictionary<string, string>());

    /// <summary>窓を出すか。</summary>
    public bool NeedsWindow => Questions.Count > 0;
}

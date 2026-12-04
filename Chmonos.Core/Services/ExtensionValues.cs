using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chmonos.Core.Models;

namespace Chmonos.Core.Services;

/// <summary>
/// 外のソフトの情報の値を、今の宣言に当てて確かめ・合わせる（docs/spec/local-api-extensions.md「中身の形」「URL と答えの形」）。
/// どれも錠の中で今の宣言と値に当てる関数として使う（<c>UiCommand.ChangeExtensionValues</c>）。宣言を錠の外で読むと、
/// 外した直後の欄へ書けたり、型を変えた欄に古い型の値が入ったりする
/// </summary>
public static class ExtensionValues
{
    /// <summary>
    /// 値を合わせる。<paramref name="replace"/> が真なら PUT（今の宣言の欄を丸ごと置き換える）、偽なら PATCH（名指しした欄だけ。null で消す）。
    /// **PUT でも宣言から外した欄の値は残す**（spec「宣言を変えた時」：値は残して隠す。消すのは欄を消す操作と DELETE だけ）。
    /// 大きさは隠した値も含めた書いた後の物で見る（外すだけで上限を超えて溜められないように）
    /// </summary>
    public static (Dictionary<string, JsonElement>? Values, ExtensionProblem? Problem) Apply(
        ExtensionSchemaFile? schema,
        ExtensionValueFile? current,
        IReadOnlyDictionary<string, JsonElement> input,
        bool replace)
    {
        var fields = (schema?.Fields ?? []).ToDictionary(field => field.Key, StringComparer.Ordinal);
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (key, value) in current?.Values ?? [])
        {
            if (!replace || !fields.ContainsKey(key))
            {
                result[key] = value;
            }
        }

        foreach (var (key, value) in input)
        {
            // 消している途中の欄は「宣言に無い」より先に言う（消し終えれば宣言し直して書ける事が分かるように）
            if (ExtensionSchemas.IsDeleting(schema, key))
            {
                return (null, ExtensionSchemas.BeingDeleted(key));
            }

            if (!fields.TryGetValue(key, out var field))
            {
                return (null, new ExtensionProblem(400, "unknownField", $"欄「{key}」は宣言にありません（先に PUT …/schema で宣言してください）。"));
            }

            if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                result.Remove(key);
                continue;
            }

            if (Check(field, value) is { } problem)
            {
                return (null, problem);
            }

            result[key] = value.Clone();
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(new ExtensionValueFile { Values = result }, Storage.JsonStore.Options).Length;
        return bytes > ExtensionLimits.ValueBytes
            ? (null, TooLarge($"値が大きすぎます（{bytes:N0} バイト。上限は宣言から外した欄の値も含めて {ExtensionLimits.ValueBytes:N0} バイト）。"))
            : (result, null);
    }

    /// <summary>
    /// 答えに出す値。宣言から外した欄と表から外した列は、<paramref name="showHidden"/>（持ち主が頼んだ時）でなければ入れない
    /// （ほかのソフトの答えに出さない。spec「宣言を変えた時」）
    /// </summary>
    public static IReadOnlyDictionary<string, JsonElement> Visible(ExtensionSchemaFile? schema, ExtensionValueFile? file, bool showHidden)
    {
        var values = file?.Values ?? [];
        if (showHidden)
        {
            // 値ごと消している途中の欄は、持ち主にも見せない（消すと頼んだ物が、消し終えるまでの間だけ出るのを避ける）
            var shown = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var (key, value) in values)
            {
                if (!ExtensionSchemas.IsDeleting(schema, key))
                {
                    shown[key] = value;
                }
            }

            return shown;
        }

        var result = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var field in schema?.Fields ?? [])
        {
            if (values.TryGetValue(field.Key, out var value))
            {
                result[field.Key] = field.Type == ExtensionFieldTypes.Table ? VisibleRows(field, value) : value;
            }
        }

        return result;
    }

    /// <summary>
    /// 値の ETag。保存した値の全部（隠した欄も）から作るので、答えに隠した欄を入れたかどうかで変わらない
    /// （If-Match はどちらの答えの印でも同じ物に当たる）。並びは欄の名前の順にそろえる
    /// </summary>
    public static string TagOf(ExtensionValueFile? file)
        => Tag(JsonSerializer.SerializeToUtf8Bytes(new SortedDictionary<string, JsonElement>(file?.Values ?? [], StringComparer.Ordinal)));

    /// <summary>
    /// メモ欄の ETag（値とは別。片方を書いても、もう片方の If-Match が外れない）。
    /// 値と同じく書き直した形から作る：送られた字（<c>GetRawText</c>）はそのままの空白を持つが、保存したファイルは字下げした字なので、
    /// 字から作ると PUT の答えの印と読み直した印が食い違い、答えの印で If-Match すると毎回 412 になる
    /// </summary>
    public static string TagOf(ExtensionMemoFile? file)
        => Tag(file?.Memo is { ValueKind: not JsonValueKind.Null } memo ? JsonSerializer.SerializeToUtf8Bytes(memo) : Encoding.UTF8.GetBytes("null"));

    /// <summary>
    /// If-Match が今の印に当たるか（強い比べ方。RFC 9110 §13.1.1：書き込みの前提には弱い印を使わない）。<c>*</c> は値が無くても当てる
    /// （「在れば」の意味だが、付け先は在るので、値の有無で断ると最初の書き込みができない）
    /// </summary>
    public static bool Matches(string? ifMatch, string tag)
        => string.IsNullOrWhiteSpace(ifMatch)
            || ifMatch.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(one => one == "*" || one == tag);

    /// <summary>
    /// 人が編集画面で入れた値を確かめる（spec「画面」の人が直せる欄）。ソフトの書き込み（<see cref="Check"/>）より厳しく、
    /// 宣言に <c>editable</c> がある欄だけ・表でない欄だけを受け、数は <c>min</c>・<c>max</c> を外れたら断る（ソフトには目安だが、人には入れさせない決まり）。
    /// 選択肢は <see cref="Check"/> が宣言の値だけを受ける。null（空にする）は型を見ずに受ける。メモ欄は欄ではないので、ここへは来ない。
    /// 画面も入れる時に同じ物を当てるが、開いている間に宣言が変わり得るので、保存の錠の中でも今の宣言に当て直す
    /// </summary>
    public static ExtensionProblem? CheckUserInput(ExtensionSchemaFile? schema, string key, JsonElement value)
    {
        // 文は編集画面の欄の下に出る（人が読む）。見出しは宣言の表示名で言い、無ければ key（外した欄は隠した欄の表示名から引く）
        var field = (schema?.Fields ?? []).FirstOrDefault(one => string.Equals(one.Key, key, StringComparison.Ordinal));
        if (field is null || ExtensionSchemas.IsDeleting(schema, key))
        {
            var gone = field ?? (schema?.Hidden ?? []).FirstOrDefault(one => string.Equals(one.Key, key, StringComparison.Ordinal));
            return new ExtensionProblem(409, "fieldGone", $"「{ShownLabel(gone, key)}」は、ソフトが欄を外したので保存できません。");
        }

        var label = ShownLabel(field, key);
        if (field.Editable != true || field.Type == ExtensionFieldTypes.Table)
        {
            return new ExtensionProblem(409, "notEditable", $"「{label}」は、ソフトが直せない欄に変えたので保存できません。");
        }

        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        if (Check(field, value) is not null)
        {
            // API の答えの文（型の名前を言う）は外のソフトの作り手向けなので、人には型ごとの言い方で返す。code は同じ
            return new ExtensionProblem(400, "invalidValue", field.Type switch
            {
                ExtensionFieldTypes.Choice => $"「{label}」は、一覧から選んでください。",
                ExtensionFieldTypes.Number => $"「{label}」は数で入れてください。",
                ExtensionFieldTypes.Date => $"「{label}」は 2026-9-1 のような日付で入れてください。",
                ExtensionFieldTypes.Url => $"「{label}」は、http://かhttps://で始まるURLを入れてください。",
                ExtensionFieldTypes.AvatarList => $"「{label}」に、商品IDの分からないアバターがあります。",
                _ => $"「{label}」に入れられない値です。",
            });
        }

        if (field.Type == ExtensionFieldTypes.Number && value.GetDouble() is var number
            && ((field.Min is { } min && number < min) || (field.Max is { } max && number > max)))
        {
            return new ExtensionProblem(400, "outOfRange", $"「{label}」は{RangeText(field)}の数を入れてください。");
        }

        return null;
    }

    private static string ShownLabel(ExtensionField? field, string key)
        => string.IsNullOrWhiteSpace(field?.Label) ? key : field.Label.Trim();

    private static string RangeText(ExtensionField field) => (field.Min, field.Max) switch
    {
        ({ } min, { } max) => $" {min.ToString(CultureInfo.CurrentCulture)}〜{max.ToString(CultureInfo.CurrentCulture)} ",
        ({ } min, null) => $" {min.ToString(CultureInfo.CurrentCulture)} 以上",
        (null, { } max) => $" {max.ToString(CultureInfo.CurrentCulture)} 以下",
        _ => string.Empty,
    };

    public static ExtensionProblem TooLarge(string message) => new(413, "extensionTooLarge", message);

    public static ExtensionProblem PreconditionFailed()
        => new(412, "preconditionFailed", "値は読んだ後に変わっています。読み直してから、もう一度送ってください。");

    private static string Tag(byte[] bytes) => $"\"{Convert.ToHexString(SHA256.HashData(bytes), 0, 16).ToLowerInvariant()}\"";

    private static JsonElement VisibleRows(ExtensionField field, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return value;
        }

        var columns = (field.Columns ?? []).Select(column => column.Key).ToHashSet(StringComparer.Ordinal);
        var rows = value.EnumerateArray()
            .Select(row => row.ValueKind == JsonValueKind.Object
                ? row.EnumerateObject().Where(cell => columns.Contains(cell.Name)).ToDictionary(cell => cell.Name, cell => cell.Value, StringComparer.Ordinal)
                : null)
            .Where(row => row is not null)
            .ToList();
        return JsonSerializer.SerializeToElement(rows);
    }

    /// <summary>欄（表の列も）の型に値が合うか。合わなければ 400 invalidValue。数の min・max は目安なので断らない（spec）。</summary>
    private static ExtensionProblem? Check(ExtensionField field, JsonElement value)
    {
        var ok = field.Type switch
        {
            ExtensionFieldTypes.Text => value.ValueKind == JsonValueKind.String,
            ExtensionFieldTypes.Number => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number),
            ExtensionFieldTypes.Bool => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            ExtensionFieldTypes.Date => value.ValueKind == JsonValueKind.String
                && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            ExtensionFieldTypes.Url => value.ValueKind == JsonValueKind.String && IsWebUrl(value.GetString()),
            ExtensionFieldTypes.Choice => value.ValueKind == JsonValueKind.String
                && (field.Options ?? []).Any(option => string.Equals(option.Value, value.GetString(), StringComparison.Ordinal)),
            ExtensionFieldTypes.TextList => value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(one => one.ValueKind == JsonValueKind.String),
            ExtensionFieldTypes.AvatarList => value.ValueKind == JsonValueKind.Array
                && value.EnumerateArray().All(one => one.ValueKind == JsonValueKind.String && Storage.StoreIds.IsItemId(one.GetString())),
            ExtensionFieldTypes.Table => value.ValueKind == JsonValueKind.Array,
            _ => false,
        };

        if (!ok)
        {
            return Invalid(field);
        }

        return field.Type == ExtensionFieldTypes.Table ? CheckRows(field, value) : null;
    }

    private static ExtensionProblem? CheckRows(ExtensionField field, JsonElement rows)
    {
        if (rows.GetArrayLength() > ExtensionLimits.TableRows)
        {
            return TooLarge($"表「{field.Key}」の行が多すぎます（上限 {ExtensionLimits.TableRows:N0} 行）。");
        }

        var columns = (field.Columns ?? []).ToDictionary(column => column.Key, StringComparer.Ordinal);
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                return Invalid(field);
            }

            foreach (var cell in row.EnumerateObject())
            {
                if (!columns.TryGetValue(cell.Name, out var column))
                {
                    return new ExtensionProblem(400, "unknownField", $"表「{field.Key}」の列「{cell.Name}」は宣言にありません。");
                }

                if (cell.Value.ValueKind != JsonValueKind.Null && Check(column, cell.Value) is { } problem)
                {
                    return problem;
                }
            }
        }

        return null;
    }

    /// <summary>http・https だけ受ける（spec「URL の型」：file: や javascript: を画面で開かせない）。</summary>
    private static bool IsWebUrl(string? text)
        => Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static ExtensionProblem Invalid(ExtensionField field)
        => new(400, "invalidValue", $"欄「{field.Key}」の値が型（{field.Type}）に合いません。");
}

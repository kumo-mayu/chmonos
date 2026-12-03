using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.Query;

/// <summary>
/// 商品の答えの <c>include=extensions</c>（docs/spec/local-api-extensions-api.md）。値は写しに無いので、置き場のファイルから読む。
/// 宣言は作った時に1度だけ読む（batch の200件で200回宣言を読み直さない）。1つの要求の間だけ使う
/// </summary>
public sealed class ItemExtensionReader(AppPaths paths)
{
    private readonly ExtensionRepository _repository = new(paths);
    private IReadOnlyList<(string Namespace, ExtensionSchemaFile Schema)>? _schemas;

    /// <summary>
    /// 名前空間 → 見える欄 → 値。隠した欄は持ち主にも出さない（持ち主が隠した欄を読む道は値の URL の <c>include=hidden</c>）。
    /// メモ欄は読まない（持ち主しか読めない）。見える値の無い名前空間は省く（宣言しただけのソフトの名前で答えを埋めない）
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>> Read(string itemId)
    {
        var result = new SortedDictionary<string, IReadOnlyDictionary<string, JsonElement>>(StringComparer.Ordinal);
        if (ExtensionTarget.Item(itemId) is not { } target)
        {
            return result;
        }

        foreach (var (ns, schema) in _schemas ??= _repository.LoadAllSchemas())
        {
            ExtensionValueFile? file;
            try
            {
                file = _repository.LoadValues(ns, target);
            }
            catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
            {
                // 1つのソフトの壊れた値で、商品の答えごと返せなくしない（宣言の一覧を読む所と同じ扱い）。中身はログに書かない
                Chmonos.Core.Diagnostics.AppLog.Error($"ソフトの情報の値を読む（{ns}）", exception);
                continue;
            }

            var values = ExtensionValues.Visible(schema, file, showHidden: false);
            if (values.Count > 0)
            {
                result[ns] = values;
            }
        }

        return result;
    }
}

/// <summary>
/// 一覧・検索の答えの <c>include=extensions</c>（docs/spec/local-api-extensions-search.md「メモリに持つ欄」）。
/// 200件の答えのために200個のファイルを読まないよう、置き場がメモリに持つ欄（<c>search: true</c> の欄）の値だけを、その時の姿から組む。
/// 全部の欄は1件の GET か batch で読む（<see cref="ItemExtensionReader"/>）
/// </summary>
public static class ItemExtensionMemory
{
    /// <summary>
    /// 名前空間 → 欄 → 値（1件の GET と同じ形）。入れるのは値を持つ欄（<c>search</c>）のうち読み終えた物だけ。
    /// 読み終えていない欄は件数（facets）と同じく省き（どの商品にも当てない扱いにそろえる）、名前は答えの <c>extensionsUnavailable</c> に書く（<see cref="Search.ExtensionAvailability"/>）。
    /// editable だけの欄・表・隠した欄はメモリに無いので入らない。
    /// 見える値の無い名前空間は省き、どこにも無ければ空（1件と同じ）
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>> Read(ExtensionSearchView view, string itemId)
    {
        var result = new SortedDictionary<string, IReadOnlyDictionary<string, JsonElement>>(StringComparer.Ordinal);
        foreach (var (ns, fields) in view.Namespaces)
        {
            SortedDictionary<string, JsonElement>? values = null;
            foreach (var (key, field) in fields)
            {
                if (field is { IsLoaded: true, Values: not null } && field.TryGetValue(itemId, out var value) && ToJson(value) is { } json)
                {
                    (values ??= new(StringComparer.Ordinal))[key] = json;
                }
            }

            if (values is not null)
            {
                result[ns] = values;
            }
        }

        return result;
    }

    /// <summary>
    /// 型付きで持つ値を、値のファイルと同じ JSON の形へ戻す。数は double で持つので、書いた字の形（<c>1500.0</c>・<c>1e3</c>）は戻らず
    /// 同じ値の短い字になる（2^53 を超える整数は丸まった値）。ソース生成の直列化に object を渡せないので、書き手で1つずつ書く
    /// </summary>
    internal static JsonElement? ToJson(object value)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        // 字は値のファイルと同じく逃がさずに書く（逃がした字のまま答えに出ると、1件の GET と見た目が変わる）
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            switch (value)
            {
                case double number:
                    writer.WriteNumberValue(number);
                    break;
                case bool flag:
                    writer.WriteBooleanValue(flag);
                    break;
                case DateOnly date:
                    writer.WriteStringValue(date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                    break;
                case string text:
                    writer.WriteStringValue(text);
                    break;
                case string[] list:
                    writer.WriteStartArray();
                    foreach (var one in list)
                    {
                        writer.WriteStringValue(one);
                    }

                    writer.WriteEndArray();
                    break;
                default:
                    // 持つ型は Typed の物だけ。知らない型を推測で書かない
                    return null;
            }
        }

        using var document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }
}

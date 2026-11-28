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

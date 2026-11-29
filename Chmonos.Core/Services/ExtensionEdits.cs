using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.Core.Services;

/// <summary>
/// ぶつかった時（開いた後にソフトが同じ欄を変えた）にどちらを残すか。窓ではまとめて1つ選ぶ（ユーザ判断 2026-11-29）。
/// </summary>
public enum ExtensionConflictChoice
{
    /// <summary>まだ聞いていない。ぶつかりがあれば何も書かずに返す（画面が窓を出して聞き直す）。</summary>
    Ask,

    /// <summary>人が入れた値で上書きする。</summary>
    Mine,

    /// <summary>ぶつかった欄はソフトの今の値を残し、ほかの直した欄だけ書く。</summary>
    Theirs,
}

/// <summary>
/// 名前空間1つ分の、編集画面の入力。
/// </summary>
/// <param name="Opened">開いた時の値（欄 → 値。値の無い欄は入れない）。直したかとぶつかったかは、これと比べて決める。</param>
/// <param name="Input">保存する時の入力（画面が持つ直せる欄だけ。空にした欄は JSON の null）。開いた時と同じ欄は書かない。</param>
public sealed record ExtensionEdit(string Namespace, IReadOnlyDictionary<string, JsonElement> Opened, IReadOnlyDictionary<string, JsonElement> Input);

/// <summary>ぶつかった欄1つ。値が無い時は null（窓に「空」と出す）。</summary>
public sealed record ExtensionEditConflict(string Namespace, string Key, JsonElement? Opened, JsonElement? Current, JsonElement? Mine);

/// <summary>保存の結果。<see cref="Problems"/> があれば、最初の確かめで断ったので何も書いていない。</summary>
/// <param name="Written">書いた名前空間。</param>
/// <param name="Conflicts">ぶつかって書かなかった欄（<see cref="ExtensionConflictChoice.Ask"/> の時だけ）。</param>
public sealed record ExtensionEditOutcome(
    IReadOnlyList<string> Written,
    IReadOnlyList<ExtensionEditConflict> Conflicts,
    IReadOnlyList<(string Namespace, ExtensionProblem Problem)> Problems);

/// <summary>
/// 編集画面の「保存」で、人が直せる欄（<c>editable</c>）の値を書く（docs/spec/local-api-extensions.md「画面」）。
///
/// 開いている間もソフトの書き込みは止めないので、保存の時に開いた時の値と比べる：
/// - 書くのは人が直した欄だけ（開いた時と入力が違う欄）。直していない欄は、開いた後にソフトが変えた値をそのまま残す
/// - ぶつかりは、直した欄のうち今の値が開いた時と違い、かつ入力とも違う欄（同じ値に変わっていれば、どちらを残しても同じなので聞かない）
///
/// 確かめとぶつかりは2回当てる。1回目は錠の外で全部の名前空間を見て、断る物かぶつかりが1つでもあれば何も書かない
/// （名前空間ごとにファイルが分かれ、錠も1つずつ取るので、2つ目で断ると1つ目だけ書けた形になるのを避ける）。
/// 2回目は名前空間ごとに錠の中で今の宣言と値に当てる。間にソフトが書いて新しくぶつかった名前空間は書かずに返す
/// </summary>
public static class ExtensionEdits
{
    public static async Task<ExtensionEditOutcome> SaveAsync(
        ExtensionRepository repository,
        ExtensionTarget target,
        IReadOnlyList<ExtensionEdit> edits,
        ExtensionConflictChoice choice,
        CancellationToken cancellationToken = default)
    {
        var conflicts = new List<ExtensionEditConflict>();
        var problems = new List<(string, ExtensionProblem)>();
        foreach (var edit in edits)
        {
            var (_, found, problem) = Plan(repository.LoadSchema(edit.Namespace), repository.LoadValues(edit.Namespace, target), edit, choice);
            conflicts.AddRange(found);
            if (problem is not null)
            {
                problems.Add((edit.Namespace, problem));
            }
        }

        if (!repository.TargetExists(target))
        {
            problems.Add((string.Empty, new ExtensionProblem(404, "targetNotFound", "商品が見つからないので、ほかのソフトの情報は保存できませんでした。")));
        }

        if (problems.Count > 0 || (choice == ExtensionConflictChoice.Ask && conflicts.Count > 0))
        {
            return new ExtensionEditOutcome([], problems.Count > 0 ? [] : conflicts, problems);
        }

        var written = new List<string>();
        conflicts.Clear();
        foreach (var edit in edits)
        {
            List<ExtensionEditConflict> late = [];
            ExtensionProblem? refused = null;
            var file = await repository.ChangeValuesAsync(edit.Namespace, target, (schema, current) =>
            {
                // 1回目の後に商品を外した物は書かない（外した後の値を残さない。API の書き込みと同じ）
                if (!repository.TargetExists(target))
                {
                    refused = new ExtensionProblem(404, "targetNotFound", "商品が見つからないので、ほかのソフトの情報は保存できませんでした。");
                    return null;
                }

                var (values, found, problem) = Plan(schema, current, edit, choice);
                late = found;
                refused = problem;
                return values is null || (choice == ExtensionConflictChoice.Ask && found.Count > 0) ? null : new ExtensionValueFile { Values = values };
            }, cancellationToken, changedBy: ExtensionWriters.User);

            conflicts.AddRange(late);
            if (refused is not null)
            {
                problems.Add((edit.Namespace, refused));
            }
            else if (file is not null)
            {
                written.Add(edit.Namespace);
            }
        }

        return new ExtensionEditOutcome(written, choice == ExtensionConflictChoice.Ask ? conflicts : [], problems);
    }

    /// <summary>
    /// 今の宣言と値に、名前空間1つの入力を当てる（純粋な関数。錠の中でも外でも同じ物を当てる）。
    /// 書く物が無ければ値は null（ファイルに触らない・知らせも流さない）。断る物があれば値は null で理由を返す
    /// </summary>
    public static (Dictionary<string, JsonElement>? Values, List<ExtensionEditConflict> Conflicts, ExtensionProblem? Problem) Plan(
        ExtensionSchemaFile? schema, ExtensionValueFile? current, ExtensionEdit edit, ExtensionConflictChoice choice)
    {
        var conflicts = new List<ExtensionEditConflict>();
        var patch = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (key, input) in edit.Input)
        {
            var opened = ValueOf(edit.Opened, key);
            var mine = Present(input);
            if (Same(opened, mine))
            {
                continue;
            }

            if (ExtensionValues.CheckUserInput(schema, key, input) is { } problem)
            {
                return (null, conflicts, problem);
            }

            var now = current is null ? null : ValueOf(current.Values, key);
            if (!Same(now, opened) && !Same(now, mine))
            {
                conflicts.Add(new ExtensionEditConflict(edit.Namespace, key, opened, now, mine));
                if (choice != ExtensionConflictChoice.Mine)
                {
                    continue;
                }
            }

            patch[key] = mine ?? JsonSerializer.SerializeToElement<object?>(null);
        }

        if (patch.Count == 0)
        {
            return (null, conflicts, null);
        }

        // 型・消している途中・大きさは、ソフトの PATCH と同じ物に当てる（隠した欄の値も残す）
        var (values, applied) = ExtensionValues.Apply(schema, current, patch, replace: false);
        return (values, conflicts, applied);
    }

    private static JsonElement? ValueOf(IReadOnlyDictionary<string, JsonElement> values, string key)
        => values.TryGetValue(key, out var value) ? Present(value) : null;

    private static JsonElement? Present(JsonElement value)
        => value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? null : value;

    private static bool Same(JsonElement? left, JsonElement? right)
        => (left, right) switch
        {
            (null, null) => true,
            ({ } a, { } b) => JsonElement.DeepEquals(a, b),
            _ => false,
        };
}

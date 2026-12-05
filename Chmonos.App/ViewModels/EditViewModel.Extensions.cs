using System.Text.Json;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 編集画面の「ほかのソフトの情報」（docs/spec/local-api-extensions.md「画面」）。外のソフトが <c>editable: true</c> を付けた欄だけ人が直せ、
/// ほかの欄は商品ページと同じく見るだけ。値は「保存して次へ」でほかの欄と一緒に <see cref="UiCommand.SaveExtensionEdits"/> で書く。
/// 開いている間もソフトの書き込みは止めないので、保存の時に開いた時の値と比べ、ソフトが変えた欄はどちらを残すかを窓で聞く
/// </summary>
public sealed partial class EditViewModel
{
    private IReadOnlyList<ExtensionSection> _extensionSections = [];

    /// <summary>節を読み終えた商品。読む間にスキップされた時、入力が空なのを「触っていない」と取り違えないため。</summary>
    private string? _extensionsLoadedFor;

    /// <summary>読むたびに増やす。前の商品の分の読み込みが、次の商品の節に入らないように。</summary>
    private int _extensionGeneration;

    /// <summary>窓に値を出す時の、アバターの名前の引き方（節を読んだ時の登録簿）。</summary>
    private Func<string, string?> _extensionAvatarName = _ => null;

    public IReadOnlyList<ExtensionSection> ExtensionSections
    {
        get => _extensionSections;
        private set
        {
            if (SetField(ref _extensionSections, value))
            {
                OnPropertyChanged(nameof(HasExtensionSections));
            }
        }
    }

    /// <summary>直せる欄も見る値も無ければ節ごと出さない（どのソフトともつないでいない人には要らない節なので）。</summary>
    public bool HasExtensionSections => ExtensionSections.Count > 0;

    internal IEnumerable<ExtensionFieldInput> ExtensionInputs => ExtensionSections
        .SelectMany(section => section.Groups)
        .SelectMany(group => group.Rows)
        .Select(row => row.Input)
        .OfType<ExtensionFieldInput>();

    /// <summary>今の商品の節を読み直す。前の商品の節はすぐ消す（読む間に前の商品の入力を見せない）。</summary>
    private void LoadExtensionInputs(string? itemId, IReadOnlyList<ExtensionInputState>? restore = null)
    {
        var generation = ++_extensionGeneration;
        _extensionsLoadedFor = null;
        ExtensionSections = [];
        if (itemId is null || ExtensionTarget.Item(itemId) is not { } target)
        {
            return;
        }

        LoadExtensionInputsAsync(itemId, target, generation, restore ?? []).Forget();
    }

    private async Task LoadExtensionInputsAsync(string itemId, ExtensionTarget target, int generation, IReadOnlyList<ExtensionInputState> restore)
    {
        // ファイルをソフトの数だけ読むので、画面のスレッドでは読まない（商品ページの節と同じ）
        var (sections, avatarName) = await Task.Run(() =>
        {
            var registry = _services.CachedAvatars.Load();
            var names = registry.Entries
                .GroupBy(entry => entry.ItemId, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => AvatarNames.ShownName(group.First()), StringComparer.Ordinal);
            var labels = AvatarSuggestionText.Labels(names.Select(pair => (pair.Key, pair.Value)), showIds: false);
            var suggestions = names.Keys.Select(id => labels.TextOf(id)).OfType<string>().Order(StringComparer.CurrentCulture).ToList();
            Func<string, string?> nameOf = id => names.GetValueOrDefault(id);

            // URL の欄の候補は、索引が持つ同じ欄の値から作る（ファイルは開かない。読み込み前の欄は候補なし）
            var index = _services.Store.Extensions.SearchIndex.Current;
            var loaded = ExtensionRows.Load(
                _services.Store.Extensions, target, nameOf, openAvatar: null,
                input: (ns, field, opened) => new ExtensionFieldInput(
                    ns, field, opened, labels, suggestions,
                    field.Type == ExtensionFieldTypes.Url ? ExtensionUrlSuggestions.Build(index.Field(ns, field.Key)?.Urls, itemId) : null));
            return (loaded, nameOf);
        });

        RunOnUiThread(() =>
        {
            if (generation == _extensionGeneration && _item?.Id == itemId)
            {
                _extensionAvatarName = avatarName;
                ExtensionSections = sections;

                // 書きかけの入力を戻す。欄が宣言から消えた・editable が外れた分は、入力の置き場が無いので戻せない
                foreach (var state in restore)
                {
                    ExtensionInputs.FirstOrDefault(input => input.Namespace == state.Namespace && input.Key == state.Key)?.Restore(state);
                }

                _extensionsLoadedFor = itemId;
            }
        });
    }

    /// <summary>保存の段取り（商品を書いた後に <see cref="WriteExtensionEditsAsync"/> へ渡す）。</summary>
    private sealed record ExtensionSavePlan(ExtensionTarget Target, IReadOnlyList<ExtensionEdit> Edits, ExtensionConflictChoice Choice);

    /// <summary>
    /// 商品を書く前に、直した欄を確かめる。入れられない値があれば欄の下に出し、ぶつかりがあれば窓で聞く。
    /// どちらかで止めたら Go が false（商品も書かない：片方だけ保存した形にしない）。直した欄が無ければ Plan は null
    /// </summary>
    private async Task<(bool Go, ExtensionSavePlan? Plan)> PrepareExtensionEditsAsync(string itemId)
    {
        var inputs = ExtensionInputs.ToList();
        foreach (var input in inputs)
        {
            input.Notice.Clear();
        }

        var changed = inputs.Where(input => input.IsChanged).ToList();
        if (changed.Count == 0 || ExtensionTarget.Item(itemId) is not { } target)
        {
            return (true, null);
        }

        var read = new List<(ExtensionFieldInput Input, JsonElement Value)>();
        foreach (var input in changed)
        {
            var (value, problem) = input.Read();
            if (problem is not null)
            {
                input.Notice.Warn(problem);
            }
            else
            {
                read.Add((input, value));
            }
        }

        var edits = ExtensionEditsOf(read);
        var repository = _services.Store.Extensions;

        // 宣言と今の値を読み、錠の外で全部を当てる（Core も同じ物を当て直すが、欄の下に出すには欄ごとに知りたい）。
        // 読めない字の欄があっても、ほかの欄の確かめは続ける（直す所を1回で全部見せる）
        var (refused, conflicts, planProblem) = await Task.Run(() =>
        {
            var refused = new List<(ExtensionFieldInput, ExtensionProblem)>();
            var conflicts = new List<ExtensionEditConflict>();
            ExtensionProblem? planProblem = null;
            foreach (var edit in edits)
            {
                var schema = repository.LoadSchema(edit.Namespace);
                foreach (var (input, value) in read.Where(one => one.Input.Namespace == edit.Namespace))
                {
                    if (!SameValue(input.Opened, value) && ExtensionValues.CheckUserInput(schema, input.Key, value) is { } problem)
                    {
                        refused.Add((input, problem));
                    }
                }

                var (_, found, refusal) = ExtensionEdits.Plan(schema, repository.LoadValues(edit.Namespace, target), edit, ExtensionConflictChoice.Ask);
                conflicts.AddRange(found);
                planProblem ??= refusal;
            }

            return (refused, conflicts, planProblem);
        });

        if (refused.Count > 0 || read.Count < changed.Count)
        {
            foreach (var (input, problem) in refused)
            {
                input.Notice.Warn(input.ProblemText(problem));
            }

            return (false, StopForInput());
        }

        // 欄ごとの確かめを通っても、型・大きさ（宣言から外した欄の値も含めた上限）は書く時の Apply で断られ得る。商品を書く前に止める
        if (planProblem is not null)
        {
            StatusIsProblem = true;
            StatusText = ProblemLine(planProblem);
            return (false, null);
        }

        var choice = ExtensionConflictChoice.Ask;
        if (conflicts.Count > 0)
        {
            if (AskExtensionConflicts(conflicts) is not { } chosen)
            {
                return (false, null);
            }

            choice = chosen;
        }

        return (true, new ExtensionSavePlan(target, edits, choice));
    }

    /// <summary>
    /// 商品を書いた後に、ほかのソフトの情報を書く。錠を待つ間にソフトが新しく変えた欄は、その欄だけでもう一度聞いて呼び直す。
    /// 書けなかったら false（次へ進まない。商品はもう保存してある）
    /// </summary>
    private async Task<bool> WriteExtensionEditsAsync(ExtensionSavePlan plan)
    {
        var choice = plan.Choice;

        // 2回目は Mine か Theirs で呼ぶので、ぶつかりは返らない（Ask の時だけ返す）。念のため回数で止める
        for (var round = 0; round < 2; round++)
        {
            var result = await _services.Commands.ExecuteAsync(new UiCommand.SaveExtensionEdits(plan.Target, plan.Edits, choice));
            if (result is CommandResult.Failed failed)
            {
                StatusIsProblem = true;
                StatusText = failed.Message;
                return false;
            }

            if (result is not CommandResult.ExtensionEditsSaved { Outcome: var outcome })
            {
                return false;
            }

            if (outcome.Problems.Count > 0)
            {
                await ShowExtensionProblemsAsync(outcome.Problems);
                return false;
            }

            if (outcome.Conflicts.Count == 0)
            {
                return true;
            }

            if (AskExtensionConflicts(outcome.Conflicts) is not { } chosen)
            {
                StatusIsProblem = true;
                StatusText = "商品は保存しました。ほかのソフトの情報は保存していません。";
                return false;
            }

            choice = chosen;
        }

        return true;
    }

    /// <summary>
    /// Core が錠の中で断った理由を、欄の下に出す。理由に欄の名前が無いので、その時の宣言にもう一度当てて欄を探す。
    /// 欄に当たらない理由（商品が無い・大きすぎる）は保存の行に出す
    /// </summary>
    private async Task ShowExtensionProblemsAsync(IReadOnlyList<(string Namespace, ExtensionProblem Problem)> problems)
    {
        var inputs = ExtensionInputs.Where(input => input.IsChanged).ToList();
        var repository = _services.Store.Extensions;
        var found = await Task.Run(() => inputs
            .Select(input => (input, problem: input.Read() is { Problem: null } read && !SameValue(input.Opened, read.Value)
                ? ExtensionValues.CheckUserInput(repository.LoadSchema(input.Namespace), input.Key, read.Value)
                : null))
            .Where(one => one.problem is not null)
            .ToList());

        foreach (var (input, problem) in found)
        {
            input.Notice.Warn(input.ProblemText(problem!));
        }

        StatusIsProblem = true;
        StatusText = found.Count > 0
            ? "商品は保存しました。ほかのソフトの情報に、保存できない値があります。"
            : $"商品は保存しました。{ProblemLine(problems[0].Problem)}";
    }

    /// <summary>欄に当たらない理由を保存の行に出す文。大きすぎる時の Core の文は API 向け（バイト数・宣言の言葉）なので、人には言い直す。</summary>
    private static string ProblemLine(ExtensionProblem problem) => problem.Code == "extensionTooLarge"
        ? "ほかのソフトの情報が大きすぎるので、保存できません。入れた文を短くしてください。"
        : problem.Message;

    private ExtensionSavePlan? StopForInput()
    {
        StatusIsProblem = true;
        StatusText = "ほかのソフトの情報に、保存できない値があります。欄の下を確かめてください。";
        return null;
    }

    private static List<ExtensionEdit> ExtensionEditsOf(IEnumerable<(ExtensionFieldInput Input, JsonElement Value)> read)
        => read
            .GroupBy(one => one.Input.Namespace, StringComparer.Ordinal)
            .Select(group => new ExtensionEdit(
                group.Key,
                group.Where(one => one.Input.Opened is not null)
                    .ToDictionary(one => one.Input.Key, one => one.Input.Opened!.Value, StringComparer.Ordinal),
                group.ToDictionary(one => one.Input.Key, one => one.Value, StringComparer.Ordinal)))
            .ToList();

    /// <summary>ぶつかりを窓で聞く。やめたら null。</summary>
    private ExtensionConflictChoice? AskExtensionConflicts(IReadOnlyList<ExtensionEditConflict> conflicts)
    {
        var inputs = ExtensionInputs.ToList();
        var titles = ExtensionSections.ToDictionary(section => section.Namespace, section => section.Title, StringComparer.Ordinal);
        var answer = ChoiceQuestion.Ask(ConflictQuestion(conflicts, inputs, titles, _extensionAvatarName));
        return answer switch
        {
            Views.ChoiceDialogResult.First => ExtensionConflictChoice.Mine,
            Views.ChoiceDialogResult.Second => ExtensionConflictChoice.Theirs,
            _ => null,
        };
    }

    /// <summary>
    /// 窓に並べるぶつかりの数の上限。窓は縦に送れないので、1欄3行で 5 欄までなら 1080 の高さに収まる。残りは数で言う
    /// </summary>
    internal const int ConflictsShown = 5;

    /// <summary>ぶつかりの窓の中身（ユーザ判断 2026-11-29：まとめて1つ選ぶ。欄の見出し・ソフトの今の値・あなたの値を並べる）。</summary>
    internal static ChoiceRequest ConflictQuestion(
        IReadOnlyList<ExtensionEditConflict> conflicts,
        IReadOnlyList<ExtensionFieldInput> inputs,
        IReadOnlyDictionary<string, string> titles,
        Func<string, string?> avatarName)
    {
        string Value(ExtensionFieldInput? input, JsonElement? value)
            => value is not { } present ? "空" : input is null ? present.GetRawText() : ExtensionRows.Text(input.Field, present, avatarName);

        var lines = conflicts.Take(ConflictsShown).Select(conflict =>
        {
            var input = inputs.FirstOrDefault(one => one.Namespace == conflict.Namespace && one.Key == conflict.Key);
            var software = titles.GetValueOrDefault(conflict.Namespace) ?? conflict.Namespace;
            return $"{software}の「{input?.Label ?? conflict.Key}」\n"
                + $"ソフトの値：{Value(input, conflict.Current)}\n"
                + $"あなたの値：{Value(input, conflict.Mine)}";
        });
        var more = conflicts.Count > ConflictsShown ? $"\n\nほか {conflicts.Count - ConflictsShown} 欄" : string.Empty;

        return new ChoiceRequest(
            "ほかのソフトの情報",
            "開いている間に、ソフトが値を変えました。",
            string.Join("\n\n", lines) + more
                + "\n\n「自分の値で保存」\nソフトの値を、あなたの値で上書きします。上書きしたソフトの値は戻せません。"
                + "\n\n「ソフトの値を残す」\nソフトが変えた欄はソフトの値のままにし、ほかに直した欄は保存します。",
            "自分の値で保存",
            "ソフトの値を残す");
    }

    private static bool SameValue(JsonElement? opened, JsonElement value)
    {
        var present = value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? (JsonElement?)null : value;
        return (opened, present) switch
        {
            (null, null) => true,
            ({ } a, { } b) => JsonElement.DeepEquals(a, b),
            _ => false,
        };
    }
}

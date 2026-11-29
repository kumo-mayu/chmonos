using System.Text.Json;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>
/// 編集画面の「ほかのソフトの情報」（docs/spec/local-api-extensions.md「画面」）：ソフトが editable を付けた欄だけ人が直せ、
/// 「保存して次へ」で直した欄だけを書く。開いた後にソフトが同じ欄を変えたら窓で聞く。名前空間・欄・値は作り物
/// </summary>
public class EditExtensionsTests
{
    private const string Ns = "tool-a";

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static readonly ExtensionTarget Target = ExtensionTarget.Item("1000001")!;

    private static Task DeclareAsync(TestApp app) => app.Store.Extensions.ChangeSchemaAsync(Ns, _ => new ExtensionSchemaFile
    {
        Label = "作り物の道具",
        Fields =
        [
            new ExtensionField { Key = "note", Label = "ひとこと", Type = ExtensionFieldTypes.Text, Editable = true },
            new ExtensionField { Key = "score", Label = "点", Type = ExtensionFieldTypes.Number, Editable = true, Min = 0, Max = 5 },
            new ExtensionField { Key = "fixed", Label = "決まった値", Type = ExtensionFieldTypes.Text },
        ],
    });

    private static Task SetAsync(TestApp app, string json) => app.Store.Extensions.ChangeValuesAsync(
        Ns, Target, (_, _) => new ExtensionValueFile { Values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)! });

    private static JsonElement? ValueOf(TestApp app, string key)
        => app.Store.Extensions.LoadValues(Ns, Target) is { } file && file.Values.TryGetValue(key, out var value) ? value : null;

    private static async Task<EditViewModel> OpenAsync(TestApp app)
    {
        await app.AddItemAsync(Make.Item("1000001", "作り物の衣装"));
        await app.AddItemAsync(Make.Item("1000002", "作り物の髪型"));
        await app.ChangeSettingsAsync(settings => settings with { ReturnToSearchWhenEditDone = false });
        var main = await app.StartAsync();
        main.ShowEditCommand.Execute(null);
        await app.SettleAsync();
        var edit = Assert.IsType<EditViewModel>(main.CurrentViewModel);
        await UiThread.Until(() => edit.HasExtensionSections, "ほかのソフトの情報を読む");
        return edit;
    }

    private static ExtensionFieldInput Input(EditViewModel edit, string key) => edit.ExtensionInputs.Single(input => input.Key == key);

    private static async Task SaveAsync(TestApp app, EditViewModel edit, Func<ChoiceRequest, ChoiceDialogResult>? answer = null)
    {
        ChoiceQuestion.Intercept = answer ?? (_ => throw new InvalidOperationException("ぶつかりの窓は出ないはず"));
        try
        {
            edit.SaveAndNextCommand.Execute(null);
            await app.SettleAsync();
        }
        finally
        {
            ChoiceQuestion.Intercept = null;
        }
    }

    [Fact]
    public Task 値の無い直せる欄も入力の部品で出し_値の無い見るだけの欄は出さない() => TestApp.Run(async app =>
    {
        await DeclareAsync(app);
        var edit = await OpenAsync(app);

        var section = Assert.Single(edit.ExtensionSections);
        Assert.Equal("作り物の道具", section.Title);
        var rows = Assert.Single(section.Groups).Rows;
        Assert.Equal(["ひとこと", "点"], rows.Select(row => row.Label));
        Assert.All(rows, row => Assert.True(row.IsInput));
        Assert.Null(Input(edit, "note").Opened);
        Assert.Equal("0〜5", Input(edit, "score").Placeholder);
    });

    [Fact]
    public Task 保存すると直した欄だけを書き_開いた後にソフトが変えたほかの欄は残す() => TestApp.Run(async app =>
    {
        await DeclareAsync(app);
        await SetAsync(app, """{"note":"前の字","score":3,"fixed":"ソフトの値"}""");
        var edit = await OpenAsync(app);
        Assert.Equal("前の字", Input(edit, "note").Text);
        Assert.Equal("3", Input(edit, "score").Text);

        // 開いた後に、ソフトが直していない欄（点）を変える。人が直した欄とはぶつからないので聞かない
        await SetAsync(app, """{"note":"前の字","score":4,"fixed":"ソフトの値"}""");
        Input(edit, "note").Text = "人の字";
        await SaveAsync(app, edit);

        Assert.Equal("人の字", ValueOf(app, "note")?.GetString());
        Assert.Equal(4, ValueOf(app, "score")?.GetDouble());
        Assert.Equal("ソフトの値", ValueOf(app, "fixed")?.GetString());
        Assert.Equal("1000002", edit.CurrentItemId);
    });

    [Fact]
    public Task 空にした欄は値を消す() => TestApp.Run(async app =>
    {
        await DeclareAsync(app);
        await SetAsync(app, """{"note":"前の字","score":3}""");
        var edit = await OpenAsync(app);

        Input(edit, "note").Text = "  ";
        await SaveAsync(app, edit);

        Assert.Null(ValueOf(app, "note"));
        Assert.Equal(3, ValueOf(app, "score")?.GetDouble());
    });

    [Theory]
    [InlineData(ChoiceDialogResult.First, "人の字")]
    [InlineData(ChoiceDialogResult.Second, "ソフトの字")]
    public Task ソフトが同じ欄を変えていたら窓で聞き_選んだ方を残す(ChoiceDialogResult answer, string kept) => TestApp.Run(async app =>
    {
        await DeclareAsync(app);
        await SetAsync(app, """{"note":"前の字","score":1}""");
        var edit = await OpenAsync(app);

        await SetAsync(app, """{"note":"ソフトの字","score":1}""");
        Input(edit, "note").Text = "人の字";
        Input(edit, "score").Text = "2";
        ChoiceRequest? asked = null;
        await SaveAsync(app, edit, request =>
        {
            asked = request;
            return answer;
        });

        Assert.NotNull(asked);
        Assert.Equal("自分の値で保存", asked!.First);
        Assert.Equal("ソフトの値を残す", asked.Second);
        Assert.Contains("作り物の道具の「ひとこと」\nソフトの値：ソフトの字\nあなたの値：人の字", asked.Detail);
        Assert.DoesNotContain("「点」", asked.Detail);
        Assert.Equal(kept, ValueOf(app, "note")?.GetString());

        // ぶつからなかった欄は、どちらを選んでも書く
        Assert.Equal(2, ValueOf(app, "score")?.GetDouble());
        Assert.Equal("1000002", edit.CurrentItemId);
    });

    [Fact]
    public Task ぶつかりの窓でやめると_商品もソフトの情報も書かずに留まる() => TestApp.Run(async app =>
    {
        await DeclareAsync(app);
        await SetAsync(app, """{"note":"前の字"}""");
        var edit = await OpenAsync(app);

        await SetAsync(app, """{"note":"ソフトの字"}""");
        Input(edit, "note").Text = "人の字";
        edit.Memo = "作り物のメモ";
        await SaveAsync(app, edit, _ => ChoiceDialogResult.Cancel);

        Assert.Equal("ソフトの字", ValueOf(app, "note")?.GetString());
        Assert.Equal(string.Empty, (await app.Store.Items.LoadAsync("1000001"))!.Local.Memo ?? string.Empty);
        Assert.Equal("1000001", edit.CurrentItemId);
    });

    [Theory]
    [InlineData("7", "「点」は 0〜5 の数を入れてください。")]
    [InlineData("三", "「点」は数で入れてください。")]
    public Task 入れられない値は欄の下に出して保存を止める(string typed, string notice) => TestApp.Run(async app =>
    {
        await DeclareAsync(app);
        await SetAsync(app, """{"score":3}""");
        var edit = await OpenAsync(app);

        Input(edit, "score").Text = typed;
        edit.Memo = "作り物のメモ";
        await SaveAsync(app, edit);

        Assert.Equal(notice, Input(edit, "score").Notice.Text);
        Assert.True(Input(edit, "score").Notice.IsWarning);
        Assert.True(edit.StatusIsProblem);
        Assert.Equal(3, ValueOf(app, "score")?.GetDouble());
        Assert.Equal(string.Empty, (await app.Store.Items.LoadAsync("1000001"))!.Local.Memo ?? string.Empty);
        Assert.Equal("1000001", edit.CurrentItemId);

        // 打ち直すと知らせは消える
        Input(edit, "score").Text = "5";
        Assert.False(Input(edit, "score").Notice.HasText);
    });

    [Fact]
    public Task 大きすぎる値は_商品を書く前に止めて保存の行に出す() => TestApp.Run(async app =>
    {
        await DeclareAsync(app);
        var edit = await OpenAsync(app);

        Input(edit, "note").Text = new string('あ', ExtensionLimits.ValueBytes);
        edit.Memo = "作り物のメモ";
        await SaveAsync(app, edit);

        Assert.Equal("ほかのソフトの情報が大きすぎるので、保存できません。入れた文を短くしてください。", edit.StatusText);
        Assert.Null(ValueOf(app, "note"));
        Assert.Equal(string.Empty, (await app.Store.Items.LoadAsync("1000001"))!.Local.Memo ?? string.Empty);
        Assert.Equal("1000001", edit.CurrentItemId);
    });

    [Fact]
    public Task 触っていない欄は_宣言から消えた選択肢の値でも書き換えない() => TestApp.Run(async app =>
    {
        await app.Store.Extensions.ChangeSchemaAsync(Ns, _ => new ExtensionSchemaFile
        {
            Label = "作り物の道具",
            Fields =
            [
                new ExtensionField { Key = "note", Label = "ひとこと", Type = ExtensionFieldTypes.Text, Editable = true },
                new ExtensionField
                {
                    Key = "state", Label = "状態", Type = ExtensionFieldTypes.Choice, Editable = true,
                    Options = [new ExtensionChoice { Value = "ok", Label = "良い" }],
                },
            ],
        });
        await SetAsync(app, """{"state":"old"}""");
        var edit = await OpenAsync(app);
        Assert.Equal("old", Input(edit, "state").SelectedChoice?.Label);

        Input(edit, "note").Text = "人の字";
        await SaveAsync(app, edit);

        Assert.Equal("old", ValueOf(app, "state")?.GetString());
        Assert.Equal("人の字", ValueOf(app, "note")?.GetString());
    });

    private static async Task MoveAsync(EditViewModel edit, RelayCommand command, string toId)
    {
        command.Execute(null);
        await UiThread.Until(() => edit.CurrentItemId == toId && edit.HasExtensionSections, $"{toId} へ移る");
    }

    [Fact]
    public Task スキップして戻ると_ほかのソフトの情報の入力も戻る() => TestApp.Run(async app =>
    {
        await DeclareAsync(app);
        await SetAsync(app, """{"note":"前の字","score":3}""");
        var edit = await OpenAsync(app);
        Input(edit, "note").Text = "人の字";

        await MoveAsync(edit, edit.SkipCommand, "1000002");
        Assert.True(edit.Drafts.Contains("1000001"));
        await MoveAsync(edit, edit.BackCommand, "1000001");
        await UiThread.Until(() => Input(edit, "note").IsChanged, "入力を戻す");

        Assert.Equal("人の字", Input(edit, "note").Text);
        Assert.False(Input(edit, "score").IsChanged);
    });

    [Fact]
    public Task 戻した後に保存すると_書きかけを作った時の値を基準にぶつかりが出る() => TestApp.Run(async app =>
    {
        await DeclareAsync(app);
        await SetAsync(app, """{"note":"前の字","score":3}""");
        var edit = await OpenAsync(app);
        Input(edit, "note").Text = "人の字";
        await MoveAsync(edit, edit.SkipCommand, "1000002");

        // 間にソフトが変える。開き直した時の値（ソフトの字）を基準にすると、ぶつかりに気づけない
        await SetAsync(app, """{"note":"ソフトの字","score":3}""");
        await MoveAsync(edit, edit.BackCommand, "1000001");
        await UiThread.Until(() => Input(edit, "note").IsChanged, "入力を戻す");
        Assert.Equal("前の字", Input(edit, "note").Opened?.GetString());

        ChoiceRequest? asked = null;
        await SaveAsync(app, edit, request =>
        {
            asked = request;
            return ChoiceDialogResult.Second;
        });

        Assert.NotNull(asked);
        Assert.Contains("ソフトの値：ソフトの字\nあなたの値：人の字", asked!.Detail);
        Assert.Equal("ソフトの字", ValueOf(app, "note")?.GetString());
    });

    [Fact]
    public Task ほかのソフトの情報を触っていなければ_書きかけにならない() => TestApp.Run(async app =>
    {
        await DeclareAsync(app);
        await SetAsync(app, """{"note":"前の字","score":3}""");
        var edit = await OpenAsync(app);

        await MoveAsync(edit, edit.SkipCommand, "1000002");

        Assert.False(edit.Drafts.Contains("1000001"));
    });
}

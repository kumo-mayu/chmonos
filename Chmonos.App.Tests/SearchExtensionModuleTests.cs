using System.Collections.Immutable;
using System.Text.Json;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>
/// 条件「プラグインの情報」（docs/spec/local-api-extensions-search.md「検索の条件」）：メニューの並び・欄の型ごとの絞り込み・
/// 照らせない時の文・読み終えた時の数え直し・保存と読み戻し
/// </summary>
public class SearchExtensionModuleTests
{
    private const string Ns = "fitting";

    private static readonly ExtensionField[] Fields =
    [
        new() { Key = "polygons", Label = "ポリゴン数", Type = ExtensionFieldTypes.Number, Search = true, Unit = "枚" },
        new() { Key = "ok", Label = "試着できた", Type = ExtensionFieldTypes.Bool, Search = true },
        new()
        {
            Key = "size", Label = "大きさ", Type = ExtensionFieldTypes.Choice, Search = true,
            Options = [new() { Value = "s", Label = "小" }, new() { Value = "l", Label = "大" }],
        },

        new() { Key = "made", Label = "作った日", Type = ExtensionFieldTypes.Date, Search = true },
        new() { Key = "tags", Label = "札", Type = ExtensionFieldTypes.TextList, Search = true },
        new() { Key = "fits", Label = "試したアバター", Type = ExtensionFieldTypes.AvatarList, Search = true },
        new() { Key = "memo", Label = "メモ", Type = ExtensionFieldTypes.Text, Search = true },
        new() { Key = "page", Label = "ページ", Type = ExtensionFieldTypes.Url, Search = true },

        // メニューに出さない欄：検索に使えない型（表）・search を付けていない欄（editable だけでもメモリには持つ）
        new()
        {
            Key = "rows", Label = "結果", Type = ExtensionFieldTypes.Table, Search = true,
            Columns = [new() { Key = "c", Label = "列", Type = ExtensionFieldTypes.Text }],
        },
        new() { Key = "count", Label = "回数", Type = ExtensionFieldTypes.Number, Editable = true },
    ];

    // 作り物のアバター。アオイとモモは「作り物素体」に入り、ユキはどの素体にも入っていない
    private const string Aoi = "9800701";
    private const string Momo = "9800702";
    private const string Yuki = "9800703";

    private static AvatarRegistryEntry Avatar(string id, string name, string? baseName = null) => new()
    {
        ItemId = id,
        BoothName = $"作り物のアバター「{name}」",
        DisplayName = name,
        Category = "3Dキャラクター",
        AvatarOverride = true,
        BaseName = baseName,
    };

    /// <summary>作り物の8件のうち 1〜3 に値を書く（4 以降は記録の無い商品）。</summary>
    private static async Task SeedAsync(TestApp app)
    {
        for (var index = 1; index <= 5; index++)
        {
            await app.AddItemAsync(Make.Item($"300000{index}", $"作り物の衣装{index}"));
        }

        await app.Store.Avatars.SaveAsync(new AvatarRegistry
        {
            Entries = [Avatar(Aoi, "アオイ", "作り物素体"), Avatar(Momo, "モモ", "作り物素体"), Avatar(Yuki, "ユキ")],
            BaseGroups = [new AvatarBaseGroup { Name = "作り物素体" }],
        });
        var repo = app.Services.Store.Extensions;
        await repo.ChangeSchemaAsync(Ns, _ => new ExtensionSchemaFile { Label = "作り物の道具", Software = "作り物のソフト", Fields = Fields });
        await WriteAsync(repo, "3000001", """{"polygons": 1000, "ok": true, "size": "s", "made": "2026-01-10", "tags": ["夏", "水着"], "fits": ["9800701"], "memo": "Sample note", "page": "https://example.com/a"}""");
        await WriteAsync(repo, "3000002", """{"polygons": 2500.5, "ok": false, "size": "l", "made": "2026-03-05", "tags": ["冬"], "fits": ["9800702"], "memo": "ほかのメモ", "page": "https://example.com/b"}""");
        await WriteAsync(repo, "3000003", """{"polygons": 9000, "ok": true, "size": "l", "made": "2026-06-20", "tags": ["夏"], "fits": ["9800703"]}""");
    }

    private static Task WriteAsync(ExtensionRepository repo, string itemId, string json)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
        return repo.ChangeValuesAsync(Ns, ExtensionTarget.Item(itemId)!, (_, _) => new ExtensionValueFile { Values = values });
    }

    private static async Task<SearchViewModel> StartLoadedAsync(TestApp app)
    {
        await SeedAsync(app);
        var search = (await app.StartAsync()).Search;
        await app.Services.Store.Extensions.LoadSearchIndexAsync();
        await UiThread.Until(() => ExtensionEntries(search).Count > 0, "ほかのソフトの欄がメニューに並ぶ");
        return search;
    }

    /// <summary>見出し「プラグイン」の下の押せる行（ソフトの段の下は「ソフトの名前：欄の名前」で引く。Support の SearchModules.Lines）。</summary>
    private static List<(string Label, SearchModuleMenuEntry Entry)> ExtensionEntries(SearchViewModel search)
        => SearchModules.Lines(search, SearchModuleCatalog.OtherSoftware);

    /// <summary>状態を検索の履歴と同じ道で開く（保存した検索を開くのと同じ入口）。</summary>
    private static ExtensionModule Open(SearchViewModel search, SearchModuleState state)
    {
        search.ApplySaved(new SearchHistoryEntry { Modules = [state] });
        return search.Modules.OfType<ExtensionModule>().Single();
    }

    private static ExtensionModule Add(SearchViewModel search, string label)
    {
        var before = search.Modules.ToList();
        ExtensionEntries(search).Single(entry => entry.Label == label).Entry.AddCommand.Execute(null);
        return (ExtensionModule)search.Modules.Except(before).Single();
    }

    [Fact]
    public Task メニューに_検索に使える欄だけが_ソフトの名前と欄の名前で宣言の順に並ぶ() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);

        Assert.Equal(
            new[]
            {
                "作り物の道具：ポリゴン数", "作り物の道具：試着できた", "作り物の道具：大きさ", "作り物の道具：作った日", "作り物の道具：札",
                "作り物の道具：試したアバター", "作り物の道具：メモ", "作り物の道具：ページ",
            },
            ExtensionEntries(search).Select(entry => entry.Label));

        // 見出しは保存した検索の前（種類の見出しの後）
        var titles = search.ModuleMenu.Select(heading => heading.Title).ToList();
        Assert.Equal(titles.IndexOf(SearchModuleCatalog.SavedSearch) - 1, titles.IndexOf(SearchModuleCatalog.OtherSoftware));
    });

    [Fact]
    public Task 既定のメニューは_プラグインの下にソフトの名前の段を挟み_欄の名前だけを並べる() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);

        var heading = search.ModuleMenu.Single(one => one.Title == SearchModuleCatalog.OtherSoftware);
        Assert.Equal("プラグイン", heading.Title);
        var software = Assert.IsType<SearchModuleMenuSubmenu>(Assert.Single(heading.Entries));
        Assert.Equal("作り物の道具", software.Label);
        Assert.Equal(
            new[] { "ポリゴン数", "試着できた", "大きさ", "作った日", "札", "試したアバター", "メモ", "ページ" },
            software.Entries.OfType<SearchModuleMenuEntry>().Select(entry => entry.Label));

        // ソフトの段は押して足す行ではない（灰色にならず、下の段が開く）。部品の見出しは前と同じ「ソフトの名前：欄の名前」
        Assert.Null(software.AddCommand);
        var module = Add(search, "作り物の道具：ポリゴン数");
        Assert.Equal("作り物の道具：ポリゴン数", module.Label);
    });

    [Fact]
    public Task 平らに並べる設定では_前と同じく_ソフトの名前と欄の名前で1段に並ぶ() => TestApp.Run(async app =>
    {
        await app.ChangeSettingsAsync(settings => settings with { FlatPluginConditionMenu = true });
        var search = await StartLoadedAsync(app);

        var heading = search.ModuleMenu.Single(one => one.Title == SearchModuleCatalog.OtherSoftware);
        Assert.All(heading.Entries, entry => Assert.IsType<SearchModuleMenuEntry>(entry));
        Assert.Equal("作り物の道具：ポリゴン数", ((SearchModuleMenuEntry)heading.Entries[0]).Label);
    });

    [Fact]
    public Task 設定の画面で切り替えると_保存して_起動し直さずにメニューの形が変わる() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var settings = new SettingsViewModel(app.Services, app.Main);
        await UiThread.Until(() => !settings.IsLoading, "設定を読み終わる");
        Assert.False(settings.FlatPluginConditionMenu);

        settings.FlatPluginConditionMenu = true;
        await UiThread.Until(
            () => search.ModuleMenu.Single(one => one.Title == SearchModuleCatalog.OtherSoftware).Entries.All(entry => entry is SearchModuleMenuEntry),
            "平らに作り直す");
        Assert.True(app.Services.Settings.FlatPluginConditionMenu);
        Assert.Contains("\"flatPluginConditionMenu\": true", System.IO.File.ReadAllText(app.Services.Paths.SettingsFile));

        settings.FlatPluginConditionMenu = false;
        await UiThread.Until(
            () => search.ModuleMenu.Single(one => one.Title == SearchModuleCatalog.OtherSoftware).Entries.Single() is SearchModuleMenuSubmenu,
            "段を挟んで作り直す");
        Assert.False(app.Services.Settings.FlatPluginConditionMenu);
    });

    [Fact]
    public Task すべての設定を既定に戻すと_メニューもソフトの段を挟む形に作り直す() => TestApp.Run(async app =>
    {
        await app.ChangeSettingsAsync(settings => settings with { FlatPluginConditionMenu = true });
        var search = await StartLoadedAsync(app);
        Assert.All(search.ModuleMenu.Single(one => one.Title == SearchModuleCatalog.OtherSoftware).Entries, entry => Assert.IsType<SearchModuleMenuEntry>(entry));
        var settings = new SettingsViewModel(app.Services, app.Main);
        await UiThread.Until(() => !settings.IsLoading, "設定を読み終わる");
        app.AnswerResetSettings = _ => true;

        settings.ResetAllSettingsCommand.Execute(null);
        await UiThread.Until(() => settings.ResetNote.Length > 0, "既定に戻し終わる");
        await app.SettleAsync();

        Assert.False(app.Services.Settings.FlatPluginConditionMenu);
        Assert.IsType<SearchModuleMenuSubmenu>(search.ModuleMenu.Single(one => one.Title == SearchModuleCatalog.OtherSoftware).Entries.Single());
    });

    [Fact]
    public void 前の設定ファイルには並べ方の欄が無く_段を挟む既定で読む()
    {
        Assert.False(JsonSerializer.Deserialize<AppSettings>("""{ "cardWidth": 228 }""", JsonStore.Options)!.FlatPluginConditionMenu);
        Assert.True(JsonSerializer.Deserialize<AppSettings>("""{ "flatPluginConditionMenu": true }""", JsonStore.Options)!.FlatPluginConditionMenu);
    }

    [Fact]
    public Task 使える欄が無ければ_見出しごと出さない() => TestApp.Run(async app =>
    {
        var search = (await app.StartAsync()).Search;
        await app.Services.Store.Extensions.LoadSearchIndexAsync();
        await app.SettleAsync();

        Assert.DoesNotContain(search.ModuleMenu, heading => heading.Title == SearchModuleCatalog.OtherSoftware);
    });

    [Fact]
    public Task 数の欄は_足しただけで記録のある商品に絞り_範囲と記録の無い商品を切り替えられる() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var module = Add(search, "作り物の道具：ポリゴン数");
        await app.SettleAsync();

        Assert.True(module.IsNumber);
        Assert.Equal("作り物の道具：ポリゴン数", module.Label);
        Assert.Equal("作り物の道具の「ポリゴン数」", module.Description);
        Assert.Equal("3 件", search.ResultSummary);

        // 分布の帯：記録のある3件（1000・2500.5・9000）を端（1000〜9000）から端まで直線で配る
        Assert.Equal(40, module.Histogram.Count);
        Assert.Equal(3, module.Histogram.Count(bar => bar.Height > 0));
        Assert.True(module.Histogram[0].Height > 0);
        Assert.True(module.Histogram[^1].Height > 0);

        module.MinText = "2000";
        module.MaxText = "5000";
        await UiThread.Until(() => search.ResultSummary == "1 件", "範囲で絞る");
        Assert.Equal("作り物の道具：ポリゴン数：2000〜5000枚", module.SummaryText);
        // 表示するものは、お気に入りと同じ三択（ユーザ指摘 2026-12-05）。足した時は先頭の「記録のある商品のみ」。「両方」の数は2つの和
        Assert.Equal(["記録のある商品のみ（1）", "記録の無い商品のみ（2）", "両方（3）"], module.RecordOptions.Select(option => option.Display));
        Assert.Same(module.RecordOptions[0], module.SelectedRecord);

        module.SelectedRecord = module.RecordOptions[2];
        await UiThread.Until(() => search.ResultSummary == "3 件", "両方");
        Assert.True(module.ShowMatched);
        Assert.True(module.ShowUnspecified);
        Assert.Equal("作り物の道具：ポリゴン数：2000〜5000枚（記録の無い商品も含める）", module.SummaryText);

        module.SelectedRecord = module.RecordOptions[1];
        await UiThread.Until(() => search.ResultSummary == "2 件", "記録の無い商品のみ");
        Assert.False(module.ShowMatched);
        Assert.True(module.ShowUnspecified);
        Assert.Equal("作り物の道具：ポリゴン数：記録の無い商品だけ", module.SummaryText);

        module.SelectedRecord = module.RecordOptions[0];
        await UiThread.Until(() => search.ResultSummary == "1 件", "記録のある商品のみ");
        Assert.Equal((true, false), (module.ShowMatched, module.ShowUnspecified));

        // 前の形（チェック2つ）の真偽の書き方からも、同じ選択肢に当たる（状態の形は変えていない）
        module.ShowUnspecified = true;
        Assert.Same(module.RecordOptions[2], module.SelectedRecord);
        module.ShowMatched = false;
        Assert.Same(module.RecordOptions[1], module.SelectedRecord);

        // 最後の1つは外せない（真偽の口でも、両方外した組は作らない）
        module.ShowUnspecified = false;
        Assert.True(module.ShowUnspecified);
        Assert.Equal("作り物の道具：ポリゴン数：記録の無い商品だけ", module.SummaryText);
    });

    [Fact]
    public Task 真偽と選択肢の欄は_選んだ値で絞る() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var flag = Add(search, "作り物の道具：試着できた");
        Assert.True(flag.IsBool);
        flag.SelectedBool = flag.BoolOptions.Single(option => option.Key == ExtensionCondition.YesKey);
        await UiThread.Until(() => search.ResultSummary == "2 件", "はいで絞る");

        var size = Add(search, "作り物の道具：大きさ");
        Assert.True(size.IsChoice);
        size.Choices.Add("大");
        await UiThread.Until(() => search.ResultSummary == "1 件", "大で絞る");
        Assert.Equal("作り物の道具：大きさ：大", size.SummaryText);
    });

    [Fact]
    public Task 日付の欄は_始まりと終わりで絞り_足しただけでは境を入れない() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var module = Add(search, "作り物の道具：作った日");
        await app.SettleAsync();

        // 公開日の条件と違い、手元の端を欄に入れない（Min・Max は数の欄と共用の値なので、足しただけで書き換えない）
        Assert.True(module.IsDate);
        Assert.Equal("プラグインが記録した日付で絞ります。", module.Hint);
        Assert.Equal((string.Empty, string.Empty, true, true), (module.Dates.SinceText, module.Dates.TillText, module.Dates.SinceEnabled, module.Dates.TillEnabled));
        var added = module.Save();
        Assert.Equal(((string?)null, (string?)null, true, true), (added.Min, added.Max, added.MinEnabled, added.MaxEnabled));
        Assert.Equal("3 件", search.ResultSummary);

        module.Dates.SinceText = "2026-02-01";
        await UiThread.Until(() => search.ResultSummary == "2 件", "始まりで絞る");
        module.Dates.TillText = "2026年4月30日";
        await UiThread.Until(() => search.ResultSummary == "1 件", "終わりでも絞る");
        Assert.Equal("作り物の道具：作った日：2026-02-01から 2026-04-30まで", module.SummaryText);
        Assert.Equal(("2026-02-01", "2026年4月30日"), (module.Save().Min, module.Save().Max));

        // 終わりを切ると、打った字は残したまま効かない
        module.Dates.TillEnabled = false;
        await UiThread.Until(() => search.ResultSummary == "2 件", "終わりを切る");
        Assert.False(module.Save().MaxEnabled);
        Assert.Equal("2026年4月30日", module.Save().Max);

        // クリアは空欄（制限しない）に戻す
        module.Clear();
        Assert.Equal((string.Empty, string.Empty, true, true), (module.Dates.SinceText, module.Dates.TillText, module.Dates.SinceEnabled, module.Dates.TillEnabled));
        Assert.Equal(((string?)null, (string?)null), (module.Save().Min, module.Save().Max));
    });

    [Fact]
    public Task 文字の一覧は_記録のある値から積んで絞る() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var module = Add(search, "作り物の道具：札");
        await app.SettleAsync();

        Assert.True(module.IsTextList);
        Assert.Equal(new[] { "夏", "水着", "冬" }.Order(StringComparer.CurrentCulture), module.TextValues.Suggestions);
        module.TextValues.Add("夏");
        await UiThread.Until(() => search.ResultSummary == "2 件", "夏で絞る");
        Assert.Equal("作り物の道具：札：夏", module.SummaryText);
        Assert.Equal(["夏"], module.Save().Items);

        // AND は1つの商品の一覧に全部ある物だけ
        module.TextValues.Add("水着");
        module.TextValues.MatchAll = true;
        await UiThread.Until(() => search.ResultSummary == "1 件", "夏と水着の両方");
        Assert.True(module.Save().MatchAll);
    });

    [Fact]
    public Task avatarListは_アバターの札はそのIDで_共通素体の札は仲間のどれかで当たる() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var module = Add(search, "作り物の道具：試したアバター");
        await app.SettleAsync();

        Assert.True(module.IsAvatarList);
        Assert.Contains("ユキ", module.Avatars.Suggestions);
        Assert.Contains("作り物素体（共通素体）", module.Avatars.Suggestions);

        module.Avatars.Add("作り物素体（共通素体）");
        await UiThread.Until(() => search.ResultSummary == "2 件", "素体の仲間（アオイ・モモ）で絞る");
        Assert.Equal([SearchModuleConditions.BaseKey + "作り物素体"], module.Save().Items);

        module.Avatars.Add("ユキ");
        await UiThread.Until(() => search.ResultSummary == "3 件", "ユキも足す（OR）");
        Assert.Equal("作り物の道具：試したアバター：作り物素体（共通素体）・ユキ", module.SummaryText);
    });

    [Fact]
    public Task 文字とURLは_含む字で大文字小文字を気にせず絞る() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var memo = Add(search, "作り物の道具：メモ");
        await app.SettleAsync();
        Assert.True(memo.IsText);
        Assert.Equal("2 件", search.ResultSummary);

        memo.ContainsFields[0].Text = "SAMPLE";
        await UiThread.Until(() => search.ResultSummary == "1 件", "含む字で絞る");
        Assert.Equal("作り物の道具：メモ：「SAMPLE」を含む", memo.SummaryText);
        Assert.Equal(["SAMPLE"], memo.Save().Items);

        // 空白だけは絞らない（記録のある商品だけに戻る）
        memo.ContainsFields[0].Text = " ";
        await UiThread.Until(() => search.ResultSummary == "2 件", "空にすると記録のある商品");
        Assert.Empty(memo.Save().Items);

        var page = Add(search, "作り物の道具：ページ");
        Assert.True(page.IsText);
        Assert.Equal("プラグインが記録したURLで絞ります。", page.Hint);
        page.ContainsFields[0].Text = "/b";
        await UiThread.Until(() => search.ResultSummary == "1 件", "URLで絞る");
    });

    [Fact]
    public Task 文字の含むは欄を足して幾つも打て_ANDとORを選べる() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var memo = Add(search, "作り物の道具：メモ");
        await app.SettleAsync();
        Assert.Single(memo.ContainsFields);
        Assert.False(memo.ShowsContainsMatch);
        Assert.False(memo.ContainsFields[0].ShowsRemove);

        // 空の欄を足しても結果は変わらず、値を書くたびに来る読み直しでも消えない（打っている欄も作り直さない）
        var first = memo.ContainsFields[0];
        memo.AddContainsCommand.Execute(null);
        Assert.Equal(2, memo.ContainsFields.Count);
        Assert.True(memo.ShowsContainsMatch);
        first.Text = "sample";
        memo.ContainsFields[1].Text = "ほか";
        await UiThread.Until(() => search.ResultSummary == "2 件", "どれかを含む（OR）");
        memo.RefreshSource();
        Assert.Same(first, memo.ContainsFields[0]);
        Assert.Equal("作り物の道具：メモ：「sample」・「ほか」を含む", memo.SummaryText);

        memo.ContainsMatchAll = true;
        memo.ContainsFields[1].Text = "NOTE";
        await UiThread.Until(() => search.ResultSummary == "1 件", "すべてを含む（AND）");
        Assert.Equal("作り物の道具：メモ：「sample」・「NOTE」のすべてを含む", memo.SummaryText);

        // 空の欄は状態に入らず、読み直しでも残る
        memo.AddContainsCommand.Execute(null);
        memo.RefreshSource();
        Assert.Equal(3, memo.ContainsFields.Count);
        var saved = memo.Save();
        Assert.Equal(["sample", "NOTE"], saved.Items);
        Assert.True(saved.MatchAll);
        Assert.Equal(["SearchModule.Extension.Contains", "SearchModule.Extension.Contains-2", "SearchModule.Extension.Contains-3"], memo.ContainsFields.Select(field => field.AutomationId));

        // 欄が2つ以上なら×で欄ごと消す。1つになると×は字を消すだけで、AND／OR は隠れる
        memo.ContainsFields[1].RemoveCommand.Execute(null);
        await UiThread.Until(() => search.ResultSummary == "1 件" && memo.Save().Items.SequenceEqual(["sample"]), "2つ目を消す");
        memo.ContainsFields[1].RemoveCommand.Execute(null);
        Assert.Single(memo.ContainsFields);
        Assert.False(memo.ShowsContainsMatch);
        Assert.Equal("文字を消す", memo.ContainsFields[0].RemoveHint);
        memo.ContainsFields[0].RemoveCommand.Execute(null);
        Assert.Single(memo.ContainsFields);
        await UiThread.Until(() => search.ResultSummary == "2 件", "字を消すと記録のある商品");
        Assert.Empty(memo.Save().Items);
    });

    [Fact]
    public Task 前の1欄の保存した状態と_空の字のある状態を開くと_空でない字ごとに欄を作る() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var blank = Add(search, "作り物の道具：メモ").Save();

        var memo = Open(search, blank with { Items = ["Sample"] });
        Assert.Equal(["Sample"], memo.ContainsFields.Select(field => field.Text));
        await UiThread.Until(() => search.ResultSummary == "1 件", "前の1件の状態");

        memo = Open(search, blank with { Items = ["", "Sample", " ", "ほか"], MatchAll = false });
        Assert.Equal(["Sample", "ほか"], memo.ContainsFields.Select(field => field.Text));
        Assert.True(memo.ShowsContainsMatch);
        await UiThread.Until(() => search.ResultSummary == "2 件", "空の字は除いて OR");

        // クリアすると空の欄1つに戻る
        memo.Clear();
        Assert.Equal([string.Empty], memo.ContainsFields.Select(field => field.Text));
    });

    [Fact]
    public Task 同じ欄の範囲を2つ置くと_どちらかに当たる商品を出す() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var low = Add(search, "作り物の道具：ポリゴン数");
        low.MaxText = "1500";
        var high = Add(search, "作り物の道具：ポリゴン数");
        high.MinText = "5000";
        await UiThread.Until(() => search.ResultSummary == "2 件", "和集合で2件");
    });

    [Fact]
    public Task 足した後に読み終えると_文が消えて数え直す() => TestApp.Run(async app =>
    {
        await SeedAsync(app);
        var search = (await app.StartAsync()).Search;
        var module = Open(search, new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = [ExtensionCondition.Reference(Ns, "polygons")] });
        await app.SettleAsync();

        // 読み込む前は、欄が無いとは言えないので「読み込んでいます」。どれにも当たらない
        Assert.Equal(ExtensionFieldStatus.Loading, module.Status);
        Assert.Equal("プラグインの情報を読み込んでいます", module.ProblemText);
        Assert.Equal("0 件", search.ResultSummary);

        await app.Services.Store.Extensions.LoadSearchIndexAsync();
        await UiThread.Until(() => search.ResultSummary == "3 件", "読み終えて数え直す");
        Assert.False(module.HasProblem);
        Assert.Equal("作り物の道具：ポリゴン数", module.Label);
    });

    [Fact]
    public Task 値を書くと_件数と結果を数え直す() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var module = Add(search, "作り物の道具：ポリゴン数");
        module.MinText = "2000";
        await UiThread.Until(() => search.ResultSummary == "2 件", "下限で絞る");

        // 人が商品の画面で書いた時と同じ口（知らせを流す）。記録の無かった商品が当たるようになる
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>("""{"polygons": 3000}""")!;
        await app.Services.Store.Extensions.ChangeValuesAsync(
            Ns, ExtensionTarget.Item("3000004")!, (_, _) => new ExtensionValueFile { Values = values }, changedBy: ExtensionWriters.User);
        await UiThread.Until(() => search.ResultSummary == "3 件", "書いた値で数え直す");
        Assert.Equal("記録の無い商品のみ（1）", module.RecordOptions[1].Display);
    });

    [Fact]
    public Task 宣言でsearchを外すと_メニューから消え_条件は欄が無いと出す() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var module = Add(search, "作り物の道具：ポリゴン数");
        await UiThread.Until(() => search.ResultSummary == "3 件", "足して絞る");

        // 外した欄は読み込みが走らないので、宣言を書いた知らせで数え直す
        await app.Services.Store.Extensions.ChangeSchemaAsync(Ns, schema => schema! with
        {
            Fields = [.. schema!.Fields.Select(field => field.Key == "polygons" ? field with { Search = false } : field)],
        });
        await UiThread.Until(() => module.Status == ExtensionFieldStatus.Missing, "欄が無くなる");
        Assert.DoesNotContain(ExtensionEntries(search), entry => entry.Label == "作り物の道具：ポリゴン数");
        await UiThread.Until(() => search.ResultSummary == "0 件", "当たらない条件として絞り直す");
    });

    [Fact]
    public Task 欄が無い条件は_この条件の欄はありませんと出して当たらない() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var module = Open(search, new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = [ExtensionCondition.Reference("gone", "polygons")] });
        await app.SettleAsync();

        Assert.Equal("この条件の欄はありません", module.ProblemText);
        Assert.Equal(SearchModuleCatalog.OtherSoftware, module.Label);

        // 保存した時の名前が無ければ、欄の鍵を出す
        Assert.Equal("gone/polygons", module.Description);
        Assert.True(module.IsActive);
        Assert.Equal("0 件", search.ResultSummary);
    });

    [Fact]
    public Task 全角やカンマ入りの数も_畳んで範囲に読む() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var module = Add(search, "作り物の道具：ポリゴン数");
        module.MinText = "２，０００";
        await UiThread.Until(() => search.ResultSummary == "2 件", "畳んだ下限で絞る");
        Assert.Equal("作り物の道具：ポリゴン数：2000枚以上", module.SummaryText);
    });

    [Fact]
    public Task 宣言を読んだ後に値の読み込みが失敗すると_読めなかった欄だけ読み込めませんでしたと出す() => TestApp.Run(async app =>
    {
        await SeedAsync(app);
        var search = (await app.StartAsync()).Search;
        var failing = Open(search, new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = [ExtensionCondition.Reference(Ns, "polygons")] });

        // 宣言を読み終えた後（IsReady）、値を読む途中で落とす（IO 以外の例外は名前空間ごとの握りを抜け、起動の読み込みごと失敗する）
        // 落とした事はログに残る（残すのが正しい）ので、ログの失敗は見ない
        app.AllowLoggedFailures = true;
        var repo = app.Services.Store.Extensions;
        repo.AfterSearchIndexRead = _ => throw new InvalidOperationException("試験で落とす");
        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.LoadSearchIndexAsync());
        await UiThread.Until(() => failing.Status == ExtensionFieldStatus.Failed, "読み終えていない欄は失敗と出す");
        Assert.Equal("プラグインの情報を読み込めませんでした。アプリを再起動すると読み込みます", failing.ProblemText);

        // 宣言に無い欄は、宣言を読めているので「欄はありません」
        search.ApplySaved(new SearchHistoryEntry { Modules = [new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = [ExtensionCondition.Reference("gone", "polygons")] }] });
        var gone = search.Modules.OfType<ExtensionModule>().Single();
        Assert.Equal(ExtensionFieldStatus.Missing, gone.Status);
    });

    [Fact]
    public Task 名前空間1つの値の読み込みがIOで失敗すると_起動の読み込みは終わり_その欄は読み込めませんでしたと出す() => TestApp.Run(async app =>
    {
        await SeedAsync(app);
        var search = (await app.StartAsync()).Search;
        var failing = Open(search, new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = [ExtensionCondition.Reference(Ns, "polygons")] });

        // IO の失敗は名前空間ごとの握り（FillAsync の catch）で止まり、起動の読み込み全体は成功で終わる（HasFailed は付かない）。
        // 前は欄に失敗の印が付かず、知らせも流れないので「読み込んでいます」のまま残った
        app.AllowLoggedFailures = true;
        var repo = app.Services.Store.Extensions;
        repo.AfterSearchIndexRead = _ => throw new System.IO.IOException("試験で落とす");
        await repo.LoadSearchIndexAsync();
        Assert.False(repo.SearchIndex.Current.HasFailed);
        Assert.True(repo.SearchIndex.Current.Field(Ns, "polygons")!.IsFailed);
        await UiThread.Until(() => failing.Status == ExtensionFieldStatus.Failed, "読めなかった欄は失敗と出す");
        Assert.Equal("プラグインの情報を読み込めませんでした。アプリを再起動すると読み込みます", failing.ProblemText);
    });

    [Fact]
    public Task 欄が無い条件は_保存した時の名前を本体に出し_保存し直しても名前を残す() => UiThread.Run(() =>
    {
        var module = new ExtensionModule(() => ExtensionSearchView.Empty with { IsReady = true });
        module.Load(new SearchModuleState
        {
            Kind = nameof(SearchModuleKind.Extension),
            Fields = ["gone/polygons"],
            Exclude = true,
            Summary = "除く：作り物の道具：ポリゴン数 2000枚以上",
        });

        Assert.Equal(ExtensionFieldStatus.Missing, module.Status);
        Assert.Equal("作り物の道具：ポリゴン数 2000枚以上", module.Description);
        Assert.Equal("除く：作り物の道具：ポリゴン数 2000枚以上", module.Save().Summary);
    });

    [Fact]
    public Task 使っている間に欄が無くなっても_最後に分かった名前を出す() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var module = Add(search, "作り物の道具：ポリゴン数");
        module.MinText = "2000";
        await app.Services.Store.Extensions.ChangeSchemaAsync(Ns, schema => schema! with
        {
            Fields = [.. schema!.Fields.Where(field => field.Key != "polygons")],
        });
        await UiThread.Until(() => module.Status == ExtensionFieldStatus.Missing, "欄が無くなる");

        Assert.Equal("作り物の道具の「ポリゴン数」", module.Description);
        Assert.StartsWith("作り物の道具：ポリゴン数", module.Save().Summary);
    });

    [Fact]
    public Task 読み込みが失敗した時は_欄が無い時と別の文を出す() => UiThread.Run(() =>
    {
        var module = new ExtensionModule(() => ExtensionSearchView.Empty with { HasFailed = true });
        module.Load(new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = ["fitting/polygons"] });

        Assert.Equal(ExtensionFieldStatus.Failed, module.Status);
        Assert.Equal("プラグインの情報を読み込めませんでした。アプリを再起動すると読み込みます", module.ProblemText);
        Assert.False(module.ShowsRecordToggles);
    });

    [Theory]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 1)]
    [InlineData(true, true, 2)]
    [InlineData(false, false, 0)] // 両方外した組は作らない。記録のある商品のみに戻す（Core の読み方と同じ）
    public Task チェック2つの形で保存した表示するものは_三択の同じ物に読み替え_書き戻しても形を変えない(bool matched, bool unspecified, int expected) => UiThread.Run(() =>
    {
        // 表示するものはチェック2つから三択にした（ユーザ指摘 2026-12-05）。状態の形（ShowMatched・ShowUnspecified）は前のまま
        var module = new ExtensionModule(() => ExtensionSearchView.Empty with { IsReady = true });
        var group = new ExtensionGroupModule(() => ExtensionSearchView.Empty with { IsReady = true });
        module.Load(new SearchModuleState { Kind = nameof(SearchModuleKind.Extension), Fields = ["fitting/size"], ShowMatched = matched, ShowUnspecified = unspecified });
        group.Load(new SearchModuleState { Kind = nameof(SearchModuleKind.ExtensionGroup), Choice = "fitting/規約", ShowMatched = matched, ShowUnspecified = unspecified });

        Assert.Same(module.RecordOptions[expected], module.SelectedRecord);
        Assert.Same(group.RecordOptions[expected], group.SelectedRecord);
        var flags = (matched || !unspecified, unspecified);
        Assert.Equal(flags, (module.Save().ShowMatched, module.Save().ShowUnspecified));
        Assert.Equal(flags, (group.Save().ShowMatched, group.Save().ShowUnspecified));
    });

    [Fact]
    public Task APIで保存した拡張の条件は_欄が分からなくても保存し直しで変わらない() => UiThread.Run(() =>
    {
        // API の写し（ConditionRequest）が書く形：欄・小数の範囲・真偽・選択肢・AND・記録の無い商品。型の分からない間も全部を持ち直す
        var written = new SearchModuleState
        {
            Kind = nameof(SearchModuleKind.Extension),
            Fields = ["fitting/size"],
            Min = "1.5",
            Max = "2.25",
            MinEnabled = true,
            MaxEnabled = false,
            Choice = ExtensionCondition.NoKey,
            Items = ["s", "l"],
            MatchAll = true,
            ShowMatched = false,
            ShowUnspecified = true,
            Exclude = true,
        };
        var module = new ExtensionModule(() => ExtensionSearchView.Empty with { IsReady = true });
        module.Load(written);
        var saved = module.Save();

        Assert.Equal(ExtensionFieldStatus.Missing, module.Status);
        Assert.Equal(written.Fields, saved.Fields);
        Assert.Equal((written.Min, written.Max, written.MinEnabled, written.MaxEnabled), (saved.Min, saved.Max, saved.MinEnabled, saved.MaxEnabled));
        Assert.Equal((written.Choice, written.MatchAll, written.ShowMatched, written.ShowUnspecified, written.Exclude),
            (saved.Choice, saved.MatchAll, saved.ShowMatched, saved.ShowUnspecified, saved.Exclude));
        Assert.Equal(written.Items, saved.Items);

        // 読み戻した条件は Core の条件と同じ物を作る（保存した検索・API の結果と食い違わない）
        Assert.Equal(written.Fingerprint, saved.Fingerprint);
    });

    [Fact]
    public Task APIの道で作った条件を画面で開いて保存し直しても_指紋は変わらない() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);

        // API の道（ConditionRequest）は choice を省くと null で書き、画面の部品は「両方」を both で書き戻す。意味は同じなので指紋も同じにする
        foreach (var request in new[]
        {
            new Chmonos.Query.Search.ConditionRequest { Kind = "extension", Namespace = Ns, Field = "polygons", Min = 1500.5, Unspecified = true },
            new Chmonos.Query.Search.ConditionRequest { Kind = "extension", Namespace = Ns, Field = "ok" },
            new Chmonos.Query.Search.ConditionRequest { Kind = "extension", Namespace = Ns, Field = "size", Values = ["s"] },

            // 日付・文字・文字の一覧の節も、開いただけでは境や積んだ値を変えない
            new Chmonos.Query.Search.ConditionRequest { Kind = "extension", Namespace = Ns, Field = "made", From = new DateOnly(2026, 2, 1) },
            new Chmonos.Query.Search.ConditionRequest { Kind = "extension", Namespace = Ns, Field = "memo", Values = ["Sample"] },
            new Chmonos.Query.Search.ConditionRequest { Kind = "extension", Namespace = Ns, Field = "tags", Values = ["夏", "冬"], Match = "all" },

            // 「含む」の字を幾つか（空の字も）。画面は空の字を欄にしないが、触らなければ書いた字のまま書き戻す
            new Chmonos.Query.Search.ConditionRequest { Kind = "extension", Namespace = Ns, Field = "memo", Values = ["", "Sample", " ", "note"], Match = "all" },
        })
        {
            var written = Chmonos.Query.Search.ConditionKinds.ToState(request);
            Assert.Null(written.Choice);
            var module = Open(search, written);
            Assert.Equal(ExtensionFieldStatus.Ready, module.Status);

            var saved = module.Save();
            Assert.Equal(SearchModuleConditions.BothKey, saved.Choice);
            Assert.Equal(written.Fingerprint, saved.Fingerprint);
        }

        // yes・no は区別したまま（null と both だけを同じに読む）
        var yes = Chmonos.Query.Search.ConditionKinds.ToState(new() { Kind = "extension", Namespace = Ns, Field = "ok", Choice = ExtensionCondition.YesKey });
        Assert.NotEqual(yes.Fingerprint, (yes with { Choice = null }).Fingerprint);
        Assert.Equal(yes.Fingerprint, Open(search, yes).Save().Fingerprint);
    });

    [Fact]
    public Task 画面で足した条件と_APIの道で作った同じ意味の条件は_指紋が同じ() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);

        // 画面は値の無い側の境も Enabled を true で書き、API の道は境を書いた側だけ true で書く。どちらも効くのは字のある側だけなので同じ条件
        var number = Add(search, "作り物の道具：ポリゴン数");
        number.MinText = "2000";
        var flag = Add(search, "作り物の道具：試着できた");
        var date = Add(search, "作り物の道具：作った日");
        date.Dates.SinceText = "2026-02-01";
        var memo = Add(search, "作り物の道具：メモ");
        memo.ContainsFields[0].Text = "Sample";
        var tags = Add(search, "作り物の道具：札");
        tags.TextValues.Add("夏");
        await app.SettleAsync();

        var pairs = new (ExtensionModule Module, Chmonos.Query.Search.ConditionRequest Request)[]
        {
            (number, new() { Kind = "extension", Namespace = Ns, Field = "polygons", Min = 2000 }),
            (flag, new() { Kind = "extension", Namespace = Ns, Field = "ok" }),
            (date, new() { Kind = "extension", Namespace = Ns, Field = "made", From = new DateOnly(2026, 2, 1) }),
            (memo, new() { Kind = "extension", Namespace = Ns, Field = "memo", Values = ["Sample"] }),
            (tags, new() { Kind = "extension", Namespace = Ns, Field = "tags", Values = ["夏"] }),
        };
        var saved = pairs.Select(pair => (Screen: pair.Module.Save(), Api: Chmonos.Query.Search.ConditionKinds.ToState(pair.Request))).ToList();
        foreach (var (screen, api) in saved)
        {
            Assert.True(screen.MinEnabled && screen.MaxEnabled);
            Assert.Equal(api.Fingerprint, screen.Fingerprint);
        }

        // 効いている境は区別したまま（字のある側を切ると別の条件）
        var bounded = Chmonos.Query.Search.ConditionKinds.ToState(new() { Kind = "extension", Namespace = Ns, Field = "polygons", Min = 2000 });
        Assert.NotEqual(bounded.Fingerprint, (bounded with { MinEnabled = false }).Fingerprint);
        Assert.NotEqual(bounded.Fingerprint, (bounded with { Min = "3000" }).Fingerprint);
    });

    [Fact]
    public Task 保存した検索に入れて読み戻すと_同じ欄と値の条件になる() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var module = Add(search, "作り物の道具：ポリゴン数");
        module.MinText = "2000";
        await UiThread.Until(() => search.ResultSummary == "2 件", "下限で絞る");
        await search.SaveCurrentSearchAsync("作り物の保存");

        search.ClearFiltersCommand.Execute(null);
        await app.SettleAsync();
        search.ApplySaved(app.Services.Store.SavedSearches.Load().Entries.Single(entry => entry.Name == "作り物の保存"));
        await UiThread.Until(() => search.ResultSummary == "2 件", "保存した検索を開く");

        var restored = search.Modules.OfType<ExtensionModule>().Single();
        Assert.Equal(ExtensionCondition.Reference(Ns, "polygons"), restored.Reference);
        Assert.Equal("2000", restored.MinText);
    });

    [Fact]
    public Task 数の欄で前の版に切った側は_開くと空欄の制限なしに読み替え_当たり方と指紋は変わらない() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);

        // 前の版は片側をチェックで切れた。切った下限の字（5000）は効いていなかったので、3000以下の2件（1000・2500.5）が当たる
        var old = Chmonos.Query.Search.ConditionKinds.ToState(new() { Kind = "extension", Namespace = Ns, Field = "polygons", Max = 3000 })
            with { Min = "5000", MinEnabled = false, MaxEnabled = true };
        var module = Open(search, old);
        await UiThread.Until(() => search.ResultSummary == "2 件", "切った下限は効かない");

        Assert.Equal(((string?)null, "3000", false, true), (module.MinText, module.MaxText, module.HasMin, module.HasMax));
        Assert.Equal(0, module.LowPosition);
        Assert.Equal("作り物の道具：ポリゴン数：3000枚以下", module.SummaryText);
        var saved = module.Save();
        Assert.Equal(((string?)null, true, true), (saved.Min, saved.MinEnabled, saved.MaxEnabled));
        Assert.Equal(old.Fingerprint, saved.Fingerprint);

        // 上限を切った状態も同じ（字の残った上限は空欄に）
        var oldHigh = old with { Min = "2000", MinEnabled = true, Max = "1500", MaxEnabled = false };
        var high = Open(search, oldHigh);
        await UiThread.Until(() => search.ResultSummary == "2 件", "2000以上の2件");
        Assert.Equal(("2000", (string?)null), (high.MinText, high.MaxText));
        Assert.Equal(oldHigh.Fingerprint, high.Save().Fingerprint);
    });

    [Fact]
    public Task 数の欄のつまみを自分の端へ寄せると_その側は空欄の制限なしになる() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);
        var module = Add(search, "作り物の道具：ポリゴン数");
        await app.SettleAsync();

        module.MinText = "2000";
        module.MaxText = "5000";
        await UiThread.Until(() => search.ResultSummary == "1 件", "範囲で絞る");
        Assert.Equal(("2000枚", "5000枚"), (module.MinValueText, module.MaxValueText));

        module.LowPosition = 0;
        module.HighPosition = 100;
        await UiThread.Until(() => search.ResultSummary == "3 件", "端へ寄せると制限なし");
        Assert.Equal(((string?)null, (string?)null), (module.MinText, module.MaxText));
        Assert.Equal(("下限なし", "上限なし"), (module.MinValueText, module.MaxValueText));
        Assert.Equal(((string?)null, (string?)null, true, true), (module.Save().Min, module.Save().Max, module.Save().MinEnabled, module.Save().MaxEnabled));
    });

    [Fact]
    public Task 日付の欄で切った終わりは_読み替えずに字とチェックを残す() => TestApp.Run(async app =>
    {
        var search = await StartLoadedAsync(app);

        // 日付の欄は「始まり」「終わり」のチェックを今も持つ（同じ Min・Max を使うが、数の欄の読み替えを当てない）
        var state = Chmonos.Query.Search.ConditionKinds.ToState(new() { Kind = "extension", Namespace = Ns, Field = "made", From = new DateOnly(2026, 2, 1) })
            with { Max = "2026-04-30", MaxEnabled = false };
        var module = Open(search, state);
        await UiThread.Until(() => search.ResultSummary == "2 件", "終わりは効かない");
        Assert.Equal(("2026-04-30", false), (module.Dates.TillText, module.Dates.TillEnabled));
        Assert.Equal(("2026-04-30", false), (module.Save().Max, module.Save().MaxEnabled));
    });
}

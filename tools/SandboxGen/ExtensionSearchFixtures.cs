using System.Text.Json;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;

/// <summary>
/// ほかのソフトの情報（拡張データ）の検索の条件（Extension・ExtensionGroup）を、人が目で確かめるための写し（台本 search-modules。手順 `extsearch`）。
///
/// なぜ要るか：拡張の条件は、欄の型（数・日付・真偽・選択肢・文字の一覧・avatarList・文字・URL）ごとに部品が変わり、
/// 「記録のある／無い商品」・外れ値・隠した欄・group の行の組み方で当たり方が変わる。実際のソフトはまだ無いので、
/// 作り物のソフト3つの宣言と値を、ソフトが API で書くのと同じ道（ExtensionSchemas.Check・Replace と ExtensionValues.Apply を
/// UiCommand で錠の中に当てる）で書き、試す選び方ごとに当たる／当たらない商品が両方ある事を、アプリと同じ照合で数えて出す。
///
/// 値は商品の番号（1 始まり。items が作る「作り物の商品 NNN」）から決める（乱数を使わない）。手引き docs/dev/extension-search-check.md の表は、
/// この手順の出す表を写した物なので、ここを変えたら写し直す。
/// 前提：items で 40 件を足した後に流す（商品 1・7・13・19 がアバターの分類）。2回目は断る（宣言が既にある）
/// </summary>
internal static class ExtensionSearchFixtures
{
    public const int ItemCount = 40;

    private const string FitCheck = "sample-fitcheck";
    private const string License = "sample-license";
    private const string Shelf = "sample-shelf";

    /// <summary>共通素体の名前（avatarList の「素体」の札を試す）。商品 7 と 13 を入れる。</summary>
    private const string BaseName = "作り物の素体";

    /// <summary>保存した検索を入れるフォルダ（ほかの保存した検索と混ぜない）。</summary>
    private const string SavedFolder = "拡張の確かめ";

    private static string Id(int n) => (90000000 + n).ToString();

    public static async Task<int> RunAsync(DataStore store, AppPaths paths, Func<UiCommand, Task<CommandResult>> run, string[] args)
    {
        if (store.Items.EnumerateItemIds().Count < ItemCount)
        {
            Console.Error.WriteLine($"商品が {ItemCount} 件より少ない（先に items {ItemCount}）");
            return 2;
        }

        if (store.Extensions.LoadSchema(FitCheck) is not null)
        {
            Console.Error.WriteLine("もう拡張の宣言がある（作り直すなら、写しを消してから）");
            return 2;
        }

        await PrepareAvatarsAsync(store, run);
        await DeclareAsync(run);
        await WriteValuesAsync(store, run);
        await HideFieldAsync(run);
        await SaveSearchesAsync(run);
        return await CheckAsync(store, paths);
    }

    // ---- アバター（avatarList の札の材料） ----

    private static async Task PrepareAvatarsAsync(DataStore store, Func<UiCommand, Task<CommandResult>> run)
    {
        foreach (var n in new[] { 1, 7, 13, 19 })
        {
            await run(new UiCommand.RegisterAvatar(Id(n)));
        }

        await run(new UiCommand.SetAvatarBase(Id(7), BaseName));
        await run(new UiCommand.SetAvatarBase(Id(13), BaseName));
    }

    // ---- 宣言 ----

    private static ExtensionField Field(string key, string label, string type) => new() { Key = key, Label = label, Type = type };

    private static IReadOnlyList<ExtensionChoice> Options(params (string Value, string Label)[] options)
        => options.Select(option => new ExtensionChoice { Value = option.Value, Label = option.Label }).ToList();

    /// <summary>作り物の試着チェッカー：欄の型を全部と、検索に出さない欄（search なし・表・人が直す欄）・後で隠す欄。</summary>
    private static List<ExtensionField> FitCheckFields(bool withOldScore)
    {
        var fields = new List<ExtensionField>
        {
            Field("polygons", "ポリゴン数", ExtensionFieldTypes.Number) with { Unit = "ポリゴン", Min = 0, Scale = "log", IgnoreOutliers = true, Search = true },
            Field("score", "合い具合", ExtensionFieldTypes.Number) with { Unit = "点", Min = 0, Max = 100, Step = 0.5, Search = true },
            Field("checkedAt", "調べた日", ExtensionFieldTypes.Date) with { Search = true },
            Field("fits", "よく合う", ExtensionFieldTypes.Bool) with { Search = true },
            Field("rank", "評価", ExtensionFieldTypes.Choice) with { Options = Options(("s", "S"), ("a", "A"), ("b", "B"), ("c", "C")), Search = true },
            Field("fitAvatars", "合ったアバター", ExtensionFieldTypes.AvatarList) with { Search = true },
            Field("note", "所見", ExtensionFieldTypes.Text) with { Search = true },
            Field("reportUrl", "結果のページ", ExtensionFieldTypes.Url) with { Search = true },
            Field("tags", "気付いた事", ExtensionFieldTypes.TextList) with { Search = true },
            // 検索に出さない欄（メニューに並ばない・条件にしても当たらない事を見る）
            Field("internalId", "管理番号", ExtensionFieldTypes.Text),
            Field("results", "アバターごとの結果", ExtensionFieldTypes.Table) with
            {
                Columns = [Field("avatar", "アバター", ExtensionFieldTypes.Text), Field("ok", "合う", ExtensionFieldTypes.Bool)],
            },
            Field("manualOk", "人が見て良い", ExtensionFieldTypes.Bool) with { Editable = true },
        };
        if (withOldScore)
        {
            fields.Add(Field("oldScore", "前の版の点", ExtensionFieldTypes.Number) with { Search = true });
        }

        return fields;
    }

    /// <summary>作り物の利用規約メモ：group 2つ（選択肢と真偽の混ぜ）と、group に入れない選択肢。</summary>
    private static List<ExtensionField> LicenseFields() =>
    [
        Field("commercial", "商用利用", ExtensionFieldTypes.Choice) with { Options = Options(("ok", "可"), ("ng", "不可"), ("ask", "要相談")), Search = true, Group = "利用規約" },
        Field("modify", "改変", ExtensionFieldTypes.Choice) with { Options = Options(("ok", "可"), ("ng", "不可")), Search = true, Group = "利用規約" },
        Field("streaming", "配信で使える", ExtensionFieldTypes.Bool) with { Search = true, Group = "利用規約" },
        Field("redistribute", "再配布できる", ExtensionFieldTypes.Bool) with { Search = true, Group = "利用規約" },
        Field("creditRequired", "表記が要る", ExtensionFieldTypes.Bool) with { Search = true, Group = "クレジット" },
        Field("creditStyle", "表記のしかた", ExtensionFieldTypes.Choice) with { Options = Options(("name", "名前"), ("url", "URL")), Search = true, Group = "クレジット" },
        Field("version", "規約の版", ExtensionFieldTypes.Choice) with { Options = Options(("v1", "第1版"), ("v2", "第2版")), Search = true },
    ];

    /// <summary>作り物の整理棚：対数＋左端を畳む数・真偽・選択肢。商品以外（改変・ショップ・全体）にも値を置く。</summary>
    private static List<ExtensionField> ShelfFields() =>
    [
        Field("shelf", "置き場", ExtensionFieldTypes.Choice) with { Options = Options(("box", "箱"), ("desk", "机"), ("archive", "倉庫")), Search = true },
        Field("pinned", "ピン留め", ExtensionFieldTypes.Bool) with { Search = true },
        Field("priority", "優先度", ExtensionFieldTypes.Number) with { Min = 0, Scale = "log", FoldBelow = 10, Step = 1, Search = true },
    ];

    private static async Task DeclareAsync(Func<UiCommand, Task<CommandResult>> run)
    {
        await DeclareAsync(run, FitCheck, "作り物の試着チェッカー", FitCheckFields(withOldScore: true));
        await DeclareAsync(run, License, "作り物の利用規約メモ", LicenseFields());
        await DeclareAsync(run, Shelf, "作り物の整理棚", ShelfFields());
    }

    /// <summary>宣言の PUT と同じ確かめ（Check で形を見て、錠の中で Replace）。断られたら投げる。</summary>
    private static async Task DeclareAsync(Func<UiCommand, Task<CommandResult>> run, string ns, string label, IReadOnlyList<ExtensionField> fields)
    {
        var (checkedFields, checkedLabel, invalid) = ExtensionSchemas.Check(label, fields);
        if (invalid is not null)
        {
            throw new InvalidOperationException($"宣言が断られた（{ns}）: {invalid.Message}");
        }

        ExtensionProblem? refused = null;
        await run(new UiCommand.ChangeExtensionSchema(ns, current =>
        {
            var (file, problem) = ExtensionSchemas.Replace(current, checkedLabel, label, checkedFields!);
            refused = problem;
            return file;
        }));
        if (refused is not null)
        {
            throw new InvalidOperationException($"宣言が断られた（{ns}）: {refused.Message}");
        }
    }

    /// <summary>「前の版の点」を宣言から外す（値は残して隠す。ソフトが欄を宣言し直さなかった時と同じ）。</summary>
    private static Task HideFieldAsync(Func<UiCommand, Task<CommandResult>> run)
        => DeclareAsync(run, FitCheck, "作り物の試着チェッカー", FitCheckFields(withOldScore: false));

    // ---- 値 ----

    private static JsonElement J(object value) => JsonSerializer.SerializeToElement(value);

    /// <summary>試着チェッカーの値。商品 1〜30 に置き、31〜40 は値の無い商品。欄ごとに値の無い商品・空の値・端の値を混ぜる。</summary>
    private static Dictionary<string, JsonElement> FitCheckValues(int n)
    {
        var values = new Dictionary<string, JsonElement>
        {
            // 0 は「値が無い」と別（5）。30 は1件だけ桁違い（外れ値を無視で外れる）
            ["polygons"] = J(n switch { 5 => 0, 30 => 2_000_000, _ => n * 2000 }),
            // 端の 0（1）と 100（2）、小数（3）
            ["score"] = J(n switch { 1 => 0.0, 2 => 100.0, 3 => 50.5, _ => (n * 13) % 100 }),
            ["rank"] = J((n % 3) switch { 0 => "s", 1 => "a", _ => "b" }),
            ["internalId"] = J($"FC-{n:D3}"),
            ["oldScore"] = J(n),
        };

        // 日付は 1〜25 だけ（26〜30 は試着チェッカーの値はあるが、この欄は無い）。2026-01-01 から10日おき
        if (n <= 25)
        {
            values["checkedAt"] = J(new DateOnly(2026, 1, 1).AddDays((n - 1) * 10).ToString("yyyy-MM-dd"));
            values["fits"] = J(n % 2 == 1);
        }

        var avatars = n switch
        {
            >= 2 and <= 12 => new[] { Id(1) },
            >= 14 and <= 18 => [Id(7), Id(13)],
            >= 20 and <= 22 => [Id(19)],
            23 => [],
            24 => [Id(1), Id(19)],
            _ => null,
        };
        if (avatars is not null)
        {
            values["fitAvatars"] = J(avatars);
        }

        // 全角の大文字（1〜3）と半角（4〜6）は同じ「mesh」で当たる。11 は空の字
        var note = n switch
        {
            <= 3 => "ＭＥＳＨ調整済み",
            <= 6 => "mesh 調整済み",
            <= 10 => "揺れもの要調整",
            11 => string.Empty,
            _ => null,
        };
        if (note is not null)
        {
            values["note"] = J(note);
        }

        if (n <= 9)
        {
            values["reportUrl"] = J(n == 9 ? "HTTPS://EXAMPLE.INVALID/REPORT/UPPER" : $"https://example.invalid/report/{n}");
        }

        // 1〜15 は気付いた事の組み合わせ、16 は空の並び
        string[]? tags = n switch
        {
            <= 5 => ["揺れもの"],
            <= 10 => ["揺れもの", "軽量"],
            <= 15 => ["表情"],
            16 => [],
            _ => null,
        };
        if (tags is not null)
        {
            values["tags"] = J(tags);
        }

        if (n <= 3)
        {
            values["results"] = J(new object[] { new { avatar = "作り物のアバター", ok = n != 2 } });
        }

        if (n <= 5)
        {
            values["manualOk"] = J(n != 4);
        }

        return values;
    }

    /// <summary>利用規約メモの値。商品 11〜35（1〜10 は試着チェッカーだけ・31〜35 は規約だけ・36〜40 はどちらも無い）。行を一部だけ埋めた商品も混ぜる。</summary>
    private static Dictionary<string, JsonElement> LicenseValues(int n)
    {
        var values = new Dictionary<string, JsonElement>
        {
            ["commercial"] = J((n % 3) switch { 0 => "ok", 1 => "ng", _ => "ask" }),
            ["version"] = J(n % 2 == 0 ? "v2" : "v1"),
        };

        // 改変は 30〜35 に無い（行の一部だけ埋まった商品）
        if (n < 30)
        {
            values["modify"] = J(n % 2 == 0 ? "ok" : "ng");
        }

        if (n <= 25)
        {
            values["streaming"] = J(n % 4 != 0);
        }

        if (n <= 21)
        {
            values["redistribute"] = J(n == 21);
        }

        if (n <= 20)
        {
            values["creditRequired"] = J(n % 2 == 0);
        }

        if (n <= 15)
        {
            values["creditStyle"] = J(n % 2 == 0 ? "url" : "name");
        }

        return values;
    }

    /// <summary>整理棚の値。4 の倍数の商品（10件）。優先度は畳む左端（10 まで）と対数の上を両方使う。</summary>
    private static Dictionary<string, JsonElement> ShelfValues(int n) => new()
    {
        ["shelf"] = J((n / 4 % 3) switch { 0 => "box", 1 => "desk", _ => "archive" }),
        ["pinned"] = J(n % 8 == 0),
        ["priority"] = J((n / 4) switch { 1 => 1, 2 => 5, 3 => 10, 4 => 50, 5 => 200, 6 => 1000, 7 => 3, 8 => 8, 9 => 500, _ => 20 }),
    };

    private static async Task WriteValuesAsync(DataStore store, Func<UiCommand, Task<CommandResult>> run)
    {
        for (var n = 1; n <= ItemCount; n++)
        {
            var target = ExtensionTarget.Item(Id(n))!;
            if (n <= 30)
            {
                await WriteAsync(run, FitCheck, target, FitCheckValues(n));
            }

            if (n is >= 11 and <= 35)
            {
                await WriteAsync(run, License, target, LicenseValues(n));
            }

            if (n % 4 == 0)
            {
                await WriteAsync(run, Shelf, target, ShelfValues(n));
            }
        }

        // 商品以外の付け先（検索は商品の値だけを照らす。改変の画面・ショップの画面に出るかを見る）
        var created = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.FromHours(9));
        var modId = ModificationId.For(Id(1), "作り物の改変（拡張の値つき）", created);
        await store.Modifications.SaveAsync(new ModificationRecord
        {
            Id = modId, AvatarItemId = Id(1), Name = "作り物の改変（拡張の値つき）", CreatedAt = created, UpdatedAt = created,
            Members = [new ModificationMember { ItemId = Id(2), AddedAt = created }],
        });
        await WriteAsync(run, Shelf, ExtensionTarget.Modification(modId)!, new() { ["shelf"] = J("desk"), ["pinned"] = J(true), ["priority"] = J(7) });
        await WriteAsync(run, Shelf, ExtensionTarget.Shop("chmonos-sample-kou")!, new() { ["shelf"] = J("archive"), ["priority"] = J(2) });
        await WriteAsync(run, Shelf, ExtensionTarget.Global, new() { ["shelf"] = J("box") });
    }

    /// <summary>値の PUT と同じ確かめ（錠の中で今の宣言に Apply）。断られたら投げる。</summary>
    private static async Task WriteAsync(Func<UiCommand, Task<CommandResult>> run, string ns, ExtensionTarget target, Dictionary<string, JsonElement> input)
    {
        ExtensionProblem? refused = null;
        await run(new UiCommand.ChangeExtensionValues(ns, target, (schema, current) =>
        {
            var (values, problem) = ExtensionValues.Apply(schema, current, input, replace: true);
            refused = problem;
            return values is null ? null : new ExtensionValueFile { Values = values };
        }, ns));
        if (refused is not null)
        {
            throw new InvalidOperationException($"値が断られた（{ns} {target}）: {refused.Message}");
        }
    }

    // ---- 保存した検索 ----

    private static SearchModuleState Ext(string ns, string key) => new() { Kind = nameof(SearchModuleKind.Extension), Fields = [ExtensionCondition.Reference(ns, key)] };

    private static SearchModuleState Group(string ns, string group, params (string Key, string Value)[] rows) => new()
    {
        Kind = nameof(SearchModuleKind.ExtensionGroup),
        Choice = ExtensionCondition.Reference(ns, group),
        Fields = rows.Select(row => ExtensionCondition.Reference(ns, row.Key)).ToList(),
        Items = rows.Select(row => row.Value).ToList(),
    };

    private static readonly (string Name, SearchModuleState[] Modules)[] Saved =
    [
        ("試着：よく合う・80点以上", [Ext(FitCheck, "fits") with { Choice = ExtensionCondition.YesKey }, Ext(FitCheck, "score") with { Min = "80", Max = null }]),
        ("規約：商用可・配信可", [Group(License, "利用規約", ("commercial", "ok"), ("streaming", ExtensionCondition.YesKey))]),
        ("隠した欄の条件（欄はありません）", [Ext(FitCheck, "oldScore") with { Min = "10", Max = null }]),
    ];

    private static Task SaveSearchesAsync(Func<UiCommand, Task<CommandResult>> run)
        => run(new UiCommand.ChangeSavedSearches(list =>
        {
            var entries = list.Entries;
            foreach (var (name, modules) in Saved)
            {
                entries = SavedSearches.Add(entries, new SearchHistoryEntry { Name = name, Folder = SavedFolder, Modules = modules });
            }

            return new SavedSearchList { Entries = entries };
        }));

    // ---- 当たり方の確かめ ----

    /// <summary>試す選び方1つ。<paramref name="Expect"/> は 0 になるはずの側（null はどちらも 0 でない）。</summary>
    private sealed record Case(string Field, string How, SearchModuleState[] States, bool Exclude = false, string? Expect = null);

    private static Case[] Cases()
    {
        var polygons = Ext(FitCheck, "polygons");
        var score = Ext(FitCheck, "score");
        var date = Ext(FitCheck, "checkedAt");
        var fits = Ext(FitCheck, "fits");
        var rank = Ext(FitCheck, "rank");
        var avatars = Ext(FitCheck, "fitAvatars");
        var note = Ext(FitCheck, "note");
        var url = Ext(FitCheck, "reportUrl");
        var tags = Ext(FitCheck, "tags");
        var unspecifiedOnly = (SearchModuleState state) => state with { ShowMatched = false, ShowUnspecified = true };
        return
        [
            new("試着：ポリゴン数（数・対数・外れ値）", "足したまま（記録のある商品・外れ値を無視）", [polygons]),
            new("試着：ポリゴン数（数・対数・外れ値）", "外れ値を無視を切る", [polygons with { IgnoreOutliers = false }]),
            new("試着：ポリゴン数（数・対数・外れ値）", "10000〜30000", [polygons with { Min = "10000", Max = "30000" }]),
            new("試着：ポリゴン数（数・対数・外れ値）", "0〜0（0 と値の無い商品を見分ける）", [polygons with { Min = "0", Max = "0" }]),
            new("試着：ポリゴン数（数・対数・外れ値）", "全角で「１０，０００」〜", [polygons with { Min = "１０，０００", Max = null }]),
            new("試着：ポリゴン数（数・対数・外れ値）", "記録の無い商品だけ", [unspecifiedOnly(polygons)]),
            new("試着：ポリゴン数（数・対数・外れ値）", "記録のある・無いの両方（絞らない）", [polygons with { ShowUnspecified = true, IgnoreOutliers = false }], Expect: "miss"),
            new("試着：ポリゴン数（数・対数・外れ値）", "除く 10000〜30000", [polygons with { Min = "10000", Max = "30000" }], Exclude: true),
            new("試着：合い具合（数・直線・小数）", "0〜100（両端）", [score with { Min = "0", Max = "100" }]),
            new("試着：合い具合（数・直線・小数）", "50.5〜50.5", [score with { Min = "50.5", Max = "50.5" }]),
            new("試着：合い具合（数・直線・小数）", "80〜", [score with { Min = "80", Max = null }]),
            new("試着：合い具合（数・直線・小数）", "0〜20 と 90〜100 の2つ（同じ欄は和集合）", [score with { Min = "0", Max = "20" }, score with { Min = "90", Max = "100" }]),
            new("試着：調べた日（日付）", "2026-03-01〜2026-05-31", [date with { Min = "2026-03-01", Max = "2026-05-31" }]),
            new("試着：調べた日（日付）", "2026-08-01〜（終わりは空欄）", [date with { Min = "2026-08-01", Max = null }]),
            new("試着：調べた日（日付）", "記録の無い商品だけ", [unspecifiedOnly(date)]),
            new("試着：よく合う（真偽）", "はい", [fits with { Choice = ExtensionCondition.YesKey }]),
            new("試着：よく合う（真偽）", "いいえ", [fits with { Choice = ExtensionCondition.NoKey }]),
            new("試着：よく合う（真偽）", "両方（記録のある商品）", [fits]),
            new("試着：よく合う（真偽）", "はい＋記録の無い商品も", [fits with { Choice = ExtensionCondition.YesKey, ShowUnspecified = true }]),
            new("試着：評価（選択肢）", "S", [rank with { Items = ["s"] }]),
            new("試着：評価（選択肢）", "S か A（OR）", [rank with { Items = ["s", "a"] }]),
            new("試着：評価（選択肢）", "S と A（AND。1商品に1値なので0件）", [rank with { Items = ["s", "a"], MatchAll = true }], Expect: "hit"),
            new("試着：評価（選択肢）", "C（記録の無い選択肢）", [rank with { Items = ["c"] }], Expect: "hit"),
            new("試着：評価（選択肢）", "除く S", [rank with { Items = ["s"] }], Exclude: true),
            new("試着：合ったアバター（avatarList）", "作り物の商品 001", [avatars with { Items = ["avatar:" + Id(1)] }]),
            new("試着：合ったアバター（avatarList）", $"素体「{BaseName}」", [avatars with { Items = ["base:" + BaseName] }]),
            new("試着：合ったアバター（avatarList）", "001 と 019（AND）", [avatars with { Items = ["avatar:" + Id(1), "avatar:" + Id(19)], MatchAll = true }]),
            new("試着：合ったアバター（avatarList）", "001 か 019（OR）", [avatars with { Items = ["avatar:" + Id(1), "avatar:" + Id(19)] }]),
            new("試着：合ったアバター（avatarList）", "記録のある商品（空の並びの 023 も入る）", [avatars]),
            new("試着：所見（文字）", "含む「mesh」（全角大文字も当たる）", [note with { Items = ["mesh"] }]),
            new("試着：所見（文字）", "含む「揺れ」", [note with { Items = ["揺れ"] }]),
            new("試着：所見（文字）", "記録のある商品（空の字の 011 も入る）", [note]),
            new("試着：結果のページ（URL）", "含む「report/」（大文字の 009 も当たる）", [url with { Items = ["report/"] }]),
            new("試着：結果のページ（URL）", "含む「upper」", [url with { Items = ["upper"] }]),
            new("試着：気付いた事（文字の一覧）", "揺れもの", [tags with { Items = ["揺れもの"] }]),
            new("試着：気付いた事（文字の一覧）", "揺れもの と 軽量（AND）", [tags with { Items = ["揺れもの", "軽量"], MatchAll = true }]),
            new("試着：気付いた事（文字の一覧）", "記録のある商品（空の並びの 016 も入る）", [tags]),
            new("試着：管理番号（search なし）", "条件にしても当たらない", [Ext(FitCheck, "internalId") with { Items = ["FC"] }], Expect: "hit"),
            new("試着：アバターごとの結果（表）", "条件にしても当たらない", [Ext(FitCheck, "results")], Expect: "hit"),
            new("試着：前の版の点（隠した欄）", "保存した条件は当たらない", [Ext(FitCheck, "oldScore") with { Min = "10", Max = null }], Expect: "hit"),
            new("規約：利用規約（group）", "どの行も指定なし（記録のある商品）", [Group(License, "利用規約")]),
            new("規約：利用規約（group）", "商用利用＝可", [Group(License, "利用規約", ("commercial", "ok"))]),
            new("規約：利用規約（group）", "商用利用＝可・配信で使える＝はい", [Group(License, "利用規約", ("commercial", "ok"), ("streaming", ExtensionCondition.YesKey))]),
            new("規約：利用規約（group）", "改変＝可（030〜035 は改変の値が無い）", [Group(License, "利用規約", ("modify", "ok"))]),
            new("規約：利用規約（group）", "再配布できる＝いいえ", [Group(License, "利用規約", ("redistribute", ExtensionCondition.NoKey))]),
            new("規約：利用規約（group）", "記録の無い商品だけ", [unspecifiedOnly(Group(License, "利用規約"))]),
            new("規約：利用規約（group）", "除く 商用利用＝可", [Group(License, "利用規約", ("commercial", "ok"))], Exclude: true),
            new("規約：クレジット（group）", "表記が要る＝はい", [Group(License, "クレジット", ("creditRequired", ExtensionCondition.YesKey))]),
            new("規約：クレジット（group）", "表記のしかた＝URL", [Group(License, "クレジット", ("creditStyle", "url"))]),
            new("規約：規約の版（group の外の選択肢）", "第2版", [Ext(License, "version") with { Items = ["v2"] }]),
            new("整理棚：優先度（数・左端を畳む対数）", "1〜10", [Ext(Shelf, "priority") with { Min = "1", Max = "10" }]),
            new("整理棚：優先度（数・左端を畳む対数）", "100〜", [Ext(Shelf, "priority") with { Min = "100", Max = null }]),
            new("整理棚：置き場（選択肢）", "倉庫", [Ext(Shelf, "shelf") with { Items = ["archive"] }]),
            new("整理棚：ピン留め（真偽）", "はい", [Ext(Shelf, "pinned") with { Choice = ExtensionCondition.YesKey }]),
            new("2つのソフトを重ねる", "試着：よく合う＝いいえ かつ 整理棚：ピン留め＝はい",
                [fits with { Choice = ExtensionCondition.NoKey }, Ext(Shelf, "pinned") with { Choice = ExtensionCondition.YesKey }]),
            new("2つのソフトを重ねる", "試着：評価＝S かつ 規約：商用利用＝可",
                [rank with { Items = ["s"] }, Group(License, "利用規約", ("commercial", "ok"))]),
            new("保存した検索", "「試着：よく合う・80点以上」", [new SearchModuleState { Kind = nameof(SearchModuleKind.SavedSearch), Items = [Saved[0].Name] }]),
            new("保存した検索", "「規約：商用可・配信可」", [new SearchModuleState { Kind = nameof(SearchModuleKind.SavedSearch), Items = [Saved[1].Name] }]),
            new("保存した検索", "「隠した欄の条件（欄はありません）」", [new SearchModuleState { Kind = nameof(SearchModuleKind.SavedSearch), Items = [Saved[2].Name] }], Expect: "hit"),
        ];
    }

    /// <summary>
    /// 試す選び方ごとに、当たる／当たらない件数をアプリと同じ照合で数え、手引きに写す表を出す。
    /// 拡張の値は**書いた物とは別に、新しい置き場で読み直す**（アプリが起動で読むのと同じ物を照らす）。
    /// 0 になるはずでない側が 0 なら 1 を返す
    /// </summary>
    private static async Task<int> CheckAsync(DataStore store, AppPaths paths)
    {
        var fresh = new ExtensionRepository(paths);
        await fresh.LoadSearchIndexAsync();
        var view = fresh.SearchIndex.Current;
        var items = store.Items.EnumerateItemIds().Select(id => store.Items.LoadAsync(id).GetAwaiter().GetResult()!).OrderBy(item => item.Id, StringComparer.Ordinal).ToList();
        var registry = store.Avatars.Load();
        var saved = store.SavedSearches.Load().Entries;

        // 外れ値の境を出す（ポリゴン数の 2,000,000 だけが外れる事を、表と合わせて見る）
        if (view.Field(FitCheck, "polygons") is { } polygonField)
        {
            Console.WriteLine($"ポリゴン数の外れ値の境: {ExtensionCondition.OutlierFenceOf(polygonField)}");
        }

        Console.WriteLine();
        Console.WriteLine("| 欄 | 選び方 | 当たる | 当たらない | 当たる商品（番号） |");
        Console.WriteLine("|---|---|---:|---:|---|");
        var failures = 0;
        foreach (var check in Cases())
        {
            var context = new SearchModuleContext(() => AvatarCompatibilityIndex.Build(registry), ModificationUsage.Empty, RecentTimes.Empty, null, DateTimeOffset.Now)
            {
                Items = items,
                Extensions = view,
                SavedSearches = saved,
            };

            var conditions = check.States.Select(state => SearchModuleConditions.Build(state, context)
                ?? throw new InvalidOperationException($"条件を作れない: {check.Field} {check.How}")).ToList();

            // 同じ欄の範囲どうしは和集合（画面と同じ束ね方。ここでは同じ欄を2つ置くのは合い具合だけ）、ほかは AND
            var sameRange = check.States.Length > 1 && check.States.Select(state => state.Fields.FirstOrDefault()).Distinct().Count() == 1;
            var hits = items.Where(item => sameRange
                ? conditions.Any(condition => condition.Matches(item, context))
                : conditions.All(condition => check.Exclude ? condition.MatchesExcluded(item, context) : condition.Matches(item, context))).ToList();
            var numbers = hits.Select(item => int.Parse(item.Id) - 90000000).ToList();
            var misses = items.Count - hits.Count;
            var ok = check.Expect switch
            {
                "hit" => hits.Count == 0 && misses > 0,
                "miss" => misses == 0 && hits.Count > 0,
                _ => hits.Count > 0 && misses > 0,
            };
            if (!ok)
            {
                failures++;
            }

            var mark = check.Expect is null ? string.Empty : "（0 で正しい）";
            Console.WriteLine($"| {check.Field} | {check.How} | {hits.Count}{(check.Expect == "hit" ? mark : "")} | {misses}{(check.Expect == "miss" ? mark : "")} | {Ranges(numbers)} |{(ok ? "" : " !! 0 の側がある")}");
        }

        Console.WriteLine();
        Console.WriteLine(failures == 0 ? "確かめ: どの選び方も、当たる・当たらないの両方がある（0 で正しい物を除く）" : $"!! 0 の側がある選び方: {failures} 件");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>番号の並びを「001〜004・007」の形にする（手引きの表が長くならないように）。</summary>
    private static string Ranges(IReadOnlyList<int> numbers)
    {
        if (numbers.Count == 0)
        {
            return "—";
        }

        var parts = new List<string>();
        var start = numbers[0];
        var previous = start;
        foreach (var n in numbers.Skip(1).Append(int.MaxValue))
        {
            if (n == previous + 1)
            {
                previous = n;
                continue;
            }

            parts.Add(start == previous ? $"{start:D3}" : $"{start:D3}〜{previous:D3}");
            start = previous = n;
        }

        return string.Join("・", parts);
    }
}

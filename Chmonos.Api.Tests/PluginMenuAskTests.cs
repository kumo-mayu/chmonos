using System.Net;
using System.Text.Json;
using Chmonos.Api.Tests.Robustness;
using Chmonos.Core.Models;
using Chmonos.Query;

namespace Chmonos.Api.Tests;

/// <summary>
/// 押した時に聞く物（メニューの項目の ask。docs/spec/plugin-menu-ask.md）：欄ごとの検証・控えの読み直し・押せる条件（1件だけ・候補が無い）・
/// 候補1つは聞かない・答えの形・答えが無い／合わない押しは積まない・起動待ちに答えが載る・窓の間に聞き方が変わったら積まない。名前・ID は作り物
/// </summary>
public sealed class PluginMenuAskTests : LocalApiFixture
{
    private const string TwoPackages = "9600411";
    private const string OnePackage = "9600412";
    private const string NoFiles = "9600413";
    private static readonly string HashA = new('A', 64);
    private static readonly string HashB = new('B', 64);
    private static readonly string HashC = new('C', 64);

    protected override async Task SeedAsync()
    {
        await Store.Items.SaveAsync(new ItemRecord
        {
            Id = TwoPackages,
            Booth = new BoothBlock { Name = "作り物の上着" },
            Local = new LocalBlock
            {
                LocalFiles =
                [
                    new LocalFileRecord { Hash = HashA, Paths = [@"D:\作り物\coat-a.unitypackage"], SizeBytes = 10 },
                    new LocalFileRecord { Hash = HashB, Paths = [@"D:\作り物\coat-b.unitypackage"], SizeBytes = 10 },
                ],
            },
        });
        await Store.Items.SaveAsync(new ItemRecord
        {
            Id = OnePackage,
            Booth = new BoothBlock { Name = "作り物の帽子" },
            Local = new LocalBlock { LocalFiles = [new LocalFileRecord { Hash = HashC, Paths = [@"D:\作り物\hat.unitypackage"], SizeBytes = 10 }] },
        });
        await Store.Items.SaveAsync(new ItemRecord { Id = NoFiles, Booth = new BoothBlock { Name = "作り物の靴" } });
    }

    private static IReadOnlyList<PluginMenuItemRef> ParseMenu(string json)
    {
        using var document = JsonDocument.Parse(json);
        return PluginMenus.Parse(document.RootElement);
    }

    private static string Menu(string ask, string where = "\"item\",\"selection\"")
        => $$"""{"items":[{"id":"fit","label":"試着","where":[{{where}}],"ask":[{{ask}}]}]}""";

    [Theory]
    [InlineData("""{"id":"x","type":"color","label":"色"}""", "unknownAsk")]
    [InlineData("""{"id":"x","type":"text","label":"名前","placeholder":"a"}""", "unknownAsk")]
    [InlineData("""{"id":"x","type":"unityPackage","options":["a"]}""", "unknownAsk")]
    [InlineData("""{"id":"x","type":"text"}""", "invalidAsk")]
    [InlineData("""{"id":"x y","type":"text","label":"名前"}""", "invalidAsk")]
    [InlineData("""{"id":"x","type":"text","label":"改行\nあり"}""", "invalidAsk")]
    [InlineData("""{"id":"x","type":"text","label":"12345678901234567890123456789012345678901"}""", "invalidAsk")]
    [InlineData("""{"id":"x","type":"text","label":"名前","maxLength":0}""", "invalidAsk")]
    [InlineData("""{"id":"x","type":"text","label":"名前","maxLength":3,"default":"abcd"}""", "invalidAsk")]
    [InlineData("""{"id":"x","type":"number","label":"数","min":5,"max":1}""", "invalidAsk")]
    [InlineData("""{"id":"x","type":"number","label":"数","min":0,"max":10,"default":11}""", "invalidAsk")]
    [InlineData("""{"id":"x","type":"number","label":"数","min":"0"}""", "invalidAsk")]
    [InlineData("""{"id":"x","type":"number","label":"数","integer":true,"max":2.5}""", "invalidAsk")]
    [InlineData("""{"id":"x","type":"number","label":"数","integer":true,"default":1.5}""", "invalidAsk")]
    [InlineData("""{"id":"x","type":"number","label":"数","integer":"yes"}""", "invalidAsk")]
    [InlineData("""{"id":"x","type":"choice","label":"形","options":[]}""", "invalidAsk")]
    [InlineData("""{"id":"x","type":"choice","label":"形","options":["a","a"]}""", "invalidAsk")]
    [InlineData("""{"id":"x","type":"choice","label":"形","options":["a","b"],"default":"c"}""", "invalidAsk")]
    [InlineData("""{"id":"x","type":"text","label":"A"},{"id":"x","type":"text","label":"B"}""", "invalidAsk")]
    public void 合わない聞き方は欄ごとの名前で断る(string ask, string code)
    {
        var error = Assert.Throws<QueryException>(() => ParseMenu(Menu(ask)));
        Assert.Equal(code, error.Code);
    }

    [Fact]
    public void 商品の決まらない場所と_子を持つ項目と_多すぎる聞き方は断る()
    {
        Assert.Equal("invalidAsk", Assert.Throws<QueryException>(() => ParseMenu(Menu("""{"id":"p","type":"unityPackage"}""", "\"item\",\"shop\""))).Code);
        Assert.Equal("invalidAsk", Assert.Throws<QueryException>(() => ParseMenu(Menu("""{"id":"p","type":"image"}""", "\"avatar\""))).Code);
        Assert.Equal("invalidItem", Assert.Throws<QueryException>(() => ParseMenu(
            """{"items":[{"id":"a","label":"A","ask":[{"id":"x","type":"text","label":"名前"}],"children":[{"id":"b","label":"B","where":["item"]}]}]}""")).Code);
        var many = string.Join(",", Enumerable.Range(0, PluginMenuAsks.MaxAsks + 1).Select(i => $$"""{"id":"t{{i}}","type":"text","label":"名前"}"""));
        Assert.Equal("invalidAsk", Assert.Throws<QueryException>(() => ParseMenu(Menu(many))).Code);

        // 文字・数・選択肢は商品の決まらない場所にも書ける
        Assert.Single(ParseMenu(Menu("""{"id":"n","type":"number","label":"数"}""", "\"shop\"")));
    }

    [Fact]
    public void 控えへ書いて読み直しても同じ聞き方で_知らない欄が控えにあれば出さない()
    {
        var parsed = ParseMenu(Menu("""{"id":"p","type":"unityPackage"},{"id":"n","type":"number","label":"数","min":1,"max":3,"default":2},{"id":"c","type":"choice","label":"形","options":["a","b"],"default":"b"}"""));

        var again = PluginMenus.FromRecords(PluginMenus.ToRecords(parsed));
        Assert.True(PluginMenus.Same(parsed, again));
        Assert.Equal(3, again[0].Ask!.Count);

        using var color = JsonDocument.Parse("\"red\"");
        var records = PluginMenus.ToRecords(parsed);
        var tampered = records.Select(record => record with
        {
            Ask = [record.Ask![0] with { Unknown = new Dictionary<string, JsonElement> { ["color"] = color.RootElement.Clone() } }],
        }).ToList();
        Assert.Empty(PluginMenus.FromRecords(tampered));
    }

    [Fact]
    public void 聞き方だけが変わっても_変わる項目に入れる()
    {
        var before = ParseMenu(Menu("""{"id":"n","type":"text","label":"名前"}"""));
        var after = ParseMenu(Menu("""{"id":"n","type":"text","label":"別の名前"}"""));

        var change = PluginMenus.Diff(before, after);

        Assert.False(change.OnlyRemoves);
        Assert.Single(change.Changed);
    }

    private async Task UseMenuAsync(params PluginMenuAskRecord[] asks)
    {
        var record = Record("a", TokenA) with
        {
            Menu = [new PluginMenuItemRecord { Id = "fit", Label = "試着", Where = ["item", "selection"], Needs = ["name"], Ask = asks }],
        };
        await ReplaceClients(record, Record("b", TokenB));
    }

    private static PluginMenuAskRecord PackageAsk => new() { Id = "pkg", Type = PluginMenuAsks.UnityPackage };

    private static PluginMenuAskRecord TextAsk => new() { Id = "memo", Type = PluginMenuAsks.Text, Label = "メモ", MaxLength = 5 };

    private static PluginMenuSpot ItemSpot(params string[] ids) => PluginMenuSpot.Items(ids.Length > 1 ? PluginMenus.WhereSelection : PluginMenus.WhereItem, ids);

    private async Task<JsonElement> EventsAsync()
        => (await GetJson("/v1/plugin/events?after=0&wait=0")).GetProperty("events");

    [Fact]
    public async Task 商品から選ぶ物は1件の時だけ押せて_候補が無ければ押せない()
    {
        await UseMenuAsync(PackageAsk);
        await GetJson("/v1/plugin/events?after=0&wait=0");

        Assert.Equal(PluginMenuBlock.OneItemOnly, Hub.AskPlanFor("a", "fit", ItemSpot(TwoPackages, OnePackage)).Reason.Block);
        Assert.Equal(PluginMenuBlock.NoUnityPackage, Hub.AskPlanFor("a", "fit", ItemSpot(NoFiles)).Reason.Block);
        var entry = Hub.MenusFor(ItemSpot(TwoPackages, OnePackage)).Single(software => software.ClientId == "a").Items.Single();
        Assert.Equal(PluginMenuBlock.OneItemOnly, entry.Reason.Block);

        // 文字・数・選択肢だけなら、複数選択でも1回聞いて押せる
        await UseMenuAsync(TextAsk);
        var plan = Hub.AskPlanFor("a", "fit", ItemSpot(TwoPackages, OnePackage));
        Assert.True(plan.Reason.IsOk);
        Assert.Single(plan.Plan.Questions);
    }

    [Fact]
    public async Task 候補が1つなら聞かず_ほかに聞く物が無ければ窓を出さない()
    {
        await UseMenuAsync(PackageAsk, new PluginMenuAskRecord { Id = "shape", Type = PluginMenuAsks.Choice, Label = "形", Options = ["ふつう"] });

        var one = Hub.AskPlanFor("a", "fit", ItemSpot(OnePackage)).Plan;
        Assert.False(one.NeedsWindow);
        Assert.Equal(["pkg", "shape"], one.Picks.Keys.Order());

        var two = Hub.AskPlanFor("a", "fit", ItemSpot(TwoPackages)).Plan;
        var question = Assert.Single(two.Questions);
        Assert.Equal(2, question.Candidates.Count);
        Assert.Equal(["coat-a.unitypackage", "coat-b.unitypackage"], question.Candidates.Select(candidate => candidate.Label).Order());
    }

    [Fact]
    public async Task 答えは知らせのanswersに_unitypackageは押した時と同じ形で入る()
    {
        await UseMenuAsync(PackageAsk, TextAsk, new PluginMenuAskRecord { Id = "size", Type = PluginMenuAsks.Number, Label = "大きさ", Min = 0, Max = 10 });
        await GetJson("/v1/plugin/events?after=0&wait=0");
        var key = Hub.AskPlanFor("a", "fit", ItemSpot(TwoPackages)).Plan.Questions[0].Candidates.Single(candidate => candidate.Label == "coat-b.unitypackage").Key;

        var sent = await Hub.SendMenuAsync("a", "fit", ItemSpot(TwoPackages), new Dictionary<string, string> { ["pkg"] = key, ["memo"] = "短い", ["size"] = "2.5" });

        Assert.True(sent.Sent);
        var answers = (await EventsAsync())[0].GetProperty("menu").GetProperty("answers");
        Assert.Equal(TwoPackages, answers.GetProperty("pkg").GetProperty("itemId").GetString());
        Assert.Equal(HashB, answers.GetProperty("pkg").GetProperty("fileHash").GetString());
        Assert.Equal("coat-b.unitypackage", answers.GetProperty("pkg").GetProperty("entry").GetString());
        Assert.Equal("短い", answers.GetProperty("memo").GetString());
        Assert.Equal(2.5, answers.GetProperty("size").GetDouble());
    }

    [Fact]
    public async Task 聞く物の無い項目の知らせには_answersがnullで付く()
    {
        await GetJson("/v1/plugin/events?after=0&wait=0");
        Assert.True((await Hub.SendMenuAsync("a", "preview", PluginMenuSpot.Items(PluginMenus.WhereItem, ["9600901"]))).Sent);

        Assert.Equal(JsonValueKind.Null, (await EventsAsync())[0].GetProperty("menu").GetProperty("answers").ValueKind);
    }

    [Theory]
    [InlineData(null, "短い")]
    [InlineData("pkg-missing", "短い")]
    [InlineData("ok", "長すぎる文字")]
    [InlineData("ok", "改行\nあり")]
    [InlineData("ok", "短い", "1.5")]
    [InlineData("ok", "短い", "12")]
    [InlineData("ok", "短い", "1,000")]
    public async Task 答えが無い_合わない押しは積まない(string? package, string memo, string count = "3")
    {
        await UseMenuAsync(PackageAsk, TextAsk, new PluginMenuAskRecord { Id = "count", Type = PluginMenuAsks.Number, Label = "数", Min = 0, Max = 10, Integer = true });
        await GetJson("/v1/plugin/events?after=0&wait=0");
        var key = Hub.AskPlanFor("a", "fit", ItemSpot(TwoPackages)).Plan.Questions[0].Candidates[0].Key;
        var picks = new Dictionary<string, string> { ["memo"] = memo, ["count"] = count };
        if (package is not null)
        {
            picks["pkg"] = package == "ok" ? key : package;
        }

        var sent = await Hub.SendMenuAsync("a", "fit", ItemSpot(TwoPackages), picks);

        Assert.False(sent.Sent);
        Assert.Equal(PluginMenuBlock.AskChanged, sent.Reason.Block);
        Assert.Equal(0, (await EventsAsync()).GetArrayLength());
    }

    [Fact]
    public async Task 起動待ちの押しにも答えが載る()
    {
        await UseMenuAsync(TextAsk);

        var held = await Hub.HoldForLaunchAsync("a", "fit", ItemSpot(OnePackage), new Dictionary<string, string> { ["memo"] = "起動後" });
        Assert.True(held.Held);

        var events = await EventsAsync();
        Assert.Equal("起動後", events[0].GetProperty("menu").GetProperty("answers").GetProperty("memo").GetString());
        Assert.NotNull(await held.Delivered);
    }

    [Fact]
    public async Task 窓の間に聞き方が変わったら_前の答えを積まない()
    {
        await UseMenuAsync(TextAsk);
        await GetJson("/v1/plugin/events?after=0&wait=0");
        Hub.AfterPressedForTest = () => UseMenuAsync(TextAsk with { Label = "別のメモ" }).GetAwaiter().GetResult();

        var sent = await Hub.SendMenuAsync("a", "fit", ItemSpot(OnePackage), new Dictionary<string, string> { ["memo"] = "前" });

        Assert.False(sent.Sent);
        Assert.Equal(PluginMenuBlock.Gone, sent.Reason.Block);
        Assert.Equal(0, (await EventsAsync()).GetArrayLength());
    }

    [Fact]
    public async Task 窓を開いている間に聞き方が変わったら_idと型が同じでも_送らず起動待ちにも持たない()
    {
        await UseMenuAsync(TextAsk);
        await GetJson("/v1/plugin/events?after=0&wait=0");
        var asked = Hub.AskPlanFor("a", "fit", ItemSpot(OnePackage)).Asked;
        var picks = new Dictionary<string, string> { ["memo"] = "前" };

        await UseMenuAsync(TextAsk with { Label = "別のメモ" });
        var sent = await Hub.SendMenuAsync("a", "fit", ItemSpot(OnePackage), picks, asked);
        Assert.False(sent.Sent);
        Assert.Equal(PluginMenuBlock.Gone, sent.Reason.Block);
        Assert.False((await Hub.HoldForLaunchAsync("a", "fit", ItemSpot(OnePackage), picks, asked)).Held);

        // 聞いた時の宣言に戻れば送れる
        await UseMenuAsync(TextAsk);
        Assert.True((await Hub.SendMenuAsync("a", "fit", ItemSpot(OnePackage), picks, asked)).Sent);
    }

    [Fact]
    public async Task 起動待ちを持つ間に聞き方が変わったら_持たない()
    {
        await UseMenuAsync(TextAsk);
        Hub.AfterPressedForTest = () => UseMenuAsync(TextAsk with { MaxLength = 3 }).GetAwaiter().GetResult();

        var held = await Hub.HoldForLaunchAsync("a", "fit", ItemSpot(OnePackage), new Dictionary<string, string> { ["memo"] = "前" });

        Assert.False(held.Held);
        Assert.False(Hub.IsLaunchWaiting("a"));
    }
}

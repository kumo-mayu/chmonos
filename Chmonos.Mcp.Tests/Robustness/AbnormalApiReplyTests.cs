using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Chmonos.Mcp.Tests.Robustness;

/// <summary>
/// API が変な答えを返す・答えを保留するときの通訳（2026-11-13 の Codex の attack の試験から）。
/// 相手は試験専用の 127.0.0.1 に立てた作り物で、札・トークン・保存先は台の一時フォルダだけ
/// </summary>
public sealed class AbnormalApiReplyTests
{
    private static async Task<WebApplication> StartAsync(McpHarness h, Func<HttpContext, Task> reply)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.Run(context => reply(context));
        await app.StartAsync();
        var store = Path.Combine(h.Root, "library");
        Directory.CreateDirectory(store);
        h.Announce(store, new Uri(app.Urls.Single()).Port, 42001);
        new TokenStore(h.TokenFile).Save(store, ChmonosBridge.ClientNameFrom(null, McpHarness.ClientName), "synthetic-token", DateTimeOffset.UnixEpoch);
        return app;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 隠すIDの取得が不完全なら_一覧の秘密を返さない(bool moreThanHundredPages)
    {
        await using var h = new McpHarness();
        var page = 0;
        await using var app = await StartAsync(h, async context =>
        {
            var path = context.Request.Path.Value;
            object answer = path switch
            {
                "/v1/display-settings" => new { showAdult = false },
                // 20001件目の隠した商品まで正しく続きがある応答。100頁で黙って打ち切ってはいけない。
                "/v1/search" when moreThanHundredPages => ++page <= 100
                    ? new { items = Enumerable.Range((page - 1) * 200, 200).Select(i => new { id = "hidden-" + i }).ToArray(), nextCursor = "page-" + page }
                    : (object)new { items = new[] { new { id = "hidden-synthetic" } }, nextCursor = (string?)null },
                // items が欠けた答え
                "/v1/search" => new { total = 1, nextCursor = (string?)null },
                "/v1/notifications" => new[] { new { itemId = "hidden-synthetic", message = "SECRET_SYNTHETIC" } },
                _ => new { },
            };
            await context.Response.WriteAsJsonAsync(answer);
        });
        var client = await h.ConnectAsync(h.Options());
        var result = await McpHarness.CallAsync(client, "list_notifications");
        Assert.True(result.IsError, result.Text);
        Assert.Contains("集めきれなかった", result.Text);
        Assert.DoesNotContain("SECRET_SYNTHETIC", result.Text);
        Assert.DoesNotContain("hidden-synthetic", result.Text);
    }

    /// <summary>
    /// 「AI に見せる」の許し（<c>GET /v1/clients/me</c>）は true と読めた時だけ効く（docs/spec/mcp.md「表示の設定」・2026-12-04）。
    /// 欄が無い・型が違う・API が断った時は許していないとして伏せる。<c>granted</c> は試験が伏せる道を通っているかの対照
    /// </summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("string")]
    [InlineData("number")]
    [InlineData("error")]
    [InlineData("granted")]
    public async Task AIに見せる許しが読めなければ_非表示を伏せる(string mode)
    {
        await using var h = new McpHarness();
        await using var app = await StartAsync(h, async context =>
        {
            switch (context.Request.Path.Value)
            {
                case "/v1/clients/me" when mode == "error":
                    context.Response.StatusCode = 500;
                    context.Response.ContentType = "application/problem+json";
                    await context.Response.WriteAsync("""{ "status": 500, "detail": "作り物の誤り" }""");
                    return;
                case "/v1/clients/me":
                    object me = mode switch
                    {
                        "string" => new { kind = "client", showHiddenToAi = "true" },
                        "number" => new { kind = "client", showHiddenToAi = 1 },
                        "granted" => new { kind = "client", showHiddenToAi = true },
                        _ => new { kind = "client" },
                    };
                    await context.Response.WriteAsJsonAsync(me);
                    return;
                case "/v1/display-settings":
                    await context.Response.WriteAsJsonAsync(new { showAdult = true });
                    return;
                case "/v1/search":
                    await context.Response.WriteAsJsonAsync(new { items = new[] { new { id = "hidden-synthetic" } }, nextCursor = (string?)null });
                    return;
                case "/v1/notifications":
                    await context.Response.WriteAsJsonAsync(new[] { new { itemId = "hidden-synthetic", message = "SECRET_SYNTHETIC" } });
                    return;
                default:
                    await context.Response.WriteAsJsonAsync(new { id = "hidden-synthetic", name = "SECRET_SYNTHETIC", isHidden = true, isAdult = false });
                    return;
            }
        });
        var client = await h.ConnectAsync(h.Options());

        var list = await McpHarness.CallAsync(client, "list_notifications");
        var item = await McpHarness.CallAsync(client, "get_item", new { id = "hidden-synthetic" });

        Assert.False(list.IsError, list.Text);
        Assert.Equal(mode == "granted", list.Text.Contains("SECRET_SYNTHETIC"));
        Assert.Equal(mode != "granted", item.IsError);
        Assert.Equal(mode == "granted", item.Text.Contains("SECRET_SYNTHETIC"));
    }

    [Theory]
    [InlineData("truncated")]
    [InlineData("wrong-type")]
    [InlineData("disconnect")]
    public async Task APIの壊れた応答と切断は道具の誤りになり_次は回復する(string mode)
    {
        await using var h = new McpHarness();
        var broken = true;
        await using var app = await StartAsync(h, async context =>
        {
            if (context.Request.Path == "/v1/display-settings")
            {
                if (broken && mode == "disconnect") { context.Abort(); return; }
                if (broken && mode == "truncated") { await context.Response.WriteAsync("{\"showAdult\":"); return; }
                await context.Response.WriteAsJsonAsync(new { showAdult = broken ? (object)"wrong" : true });
                return;
            }

            if (context.Request.Path == "/v1/search")
            {
                await context.Response.WriteAsJsonAsync(new { items = Array.Empty<object>(), total = 0, nextCursor = (string?)null });
                return;
            }

            await context.Response.WriteAsJsonAsync(new { id = "synthetic", name = "safe", isHidden = false, isAdult = false });
        });
        var client = await h.ConnectAsync(h.Options());
        Assert.True((await McpHarness.CallAsync(client, "get_item", new { id = "synthetic" })).IsError);
        broken = false;
        Assert.False((await McpHarness.CallAsync(client, "get_item", new { id = "synthetic" })).IsError);
        Assert.False((await McpHarness.CallAsync(client, "chmonos_status")).IsError);
    }

    [Fact]
    public async Task 制御文字の多い説明文も_JSONにした後で8000字以内に収める()
    {
        // 制御文字は JSON で \uXXXX の6字になるので、本文6,000字が JSON では3万字を超える。区切り目の両側に絵文字を置き、組の途中で切らないことも見る
        var summary = new string('\u0001', 6000) + string.Concat(Enumerable.Repeat("🐾", 3000)) + "終わり";
        await using var h = new McpHarness();
        await using var app = await StartAsync(h, async context =>
        {
            object answer = context.Request.Path.Value switch
            {
                "/v1/display-settings" => new { showAdult = true },
                "/v1/items/synthetic/description" => new { summary, sections = Array.Empty<object>() },
                _ => new { id = "synthetic", name = "safe", isHidden = false, isAdult = false },
            };
            await context.Response.WriteAsJsonAsync(answer);
        });
        var client = await h.ConnectAsync(h.Options());

        var whole = new StringBuilder();
        int? offset = 0;
        for (var round = 0; offset is not null; round++)
        {
            Assert.True(round < 100, "続きが終わらない");
            var result = await McpHarness.CallAsync(client, "get_item_description", new { id = "synthetic", max_chars = 6000, offset });
            Assert.False(result.IsError, result.Text);
            Assert.True(result.Text.Length <= AnswerShaper.MaxAnswerChars, $"JSON の答えは {result.Text.Length} 字（上限8000字）");
            var answer = JsonNode.Parse(result.Text)!;
            var text = answer["text"]!.GetValue<string>();
            Assert.Equal(offset, answer["offset"]!.GetValue<int>());
            var next = answer["nextOffset"]?.GetValue<int>();
            Assert.Equal(next ?? answer["totalChars"]!.GetValue<int>(), offset + text.Length);
            Assert.True(text.Length > 0);
            Assert.False(char.IsHighSurrogate(text[^1]), "絵文字の組の途中で切った");
            whole.Append(text);
            offset = next;
        }

        Assert.Equal(summary, whole.ToString());
    }

    [Fact]
    public void 横に広いAPIの答えも_秘密を落として8000字以内に収める()
    {
        var node = new JsonObject { ["blueprintId"] = "SECRET_BLUEPRINT_SYNTHETIC" };
        for (var i = 0; i < 1000; i++)
        {
            node["field" + i] = new string('x', 100);
        }

        var text = AnswerShaper.Fit(node);
        Assert.DoesNotContain("SECRET_BLUEPRINT_SYNTHETIC", text);
        Assert.NotNull(JsonNode.Parse(text));
        Assert.True(text.Length <= AnswerShaper.MaxAnswerChars, $"JSON の答えは {text.Length} 字（上限8000字）");
    }

    [Fact]
    public async Task 小さい商品なら検索のlimit50を1回で返し_続きの印を辿って全件を取れる()
    {
        // 本物の API の要約は1件約200字で、31件で約7,000字と上限に近い（McpBridgeTests の試験）。要約の欄が増えても
        // 30件を超えて返す道を確かめられるよう、ID だけの商品を返す作り物でも見る
        var all = Enumerable.Range(0, 120).Select(i => "s" + i).ToList();
        await using var h = new McpHarness();
        await using var app = await StartAsync(h, async context =>
        {
            if (context.Request.Path == "/v1/display-settings")
            {
                await context.Response.WriteAsJsonAsync(new { showAdult = true });
                return;
            }

            var body = (await JsonNode.ParseAsync(context.Request.Body))!;
            if (body["includeHidden"]?.GetValue<bool>() == true)
            {
                await context.Response.WriteAsJsonAsync(new { items = Array.Empty<object>(), total = 0, nextCursor = (string?)null });
                return;
            }

            var start = body["cursor"]?.GetValue<string>() is { } cursor ? int.Parse(cursor) : 0;
            var limit = body["limit"]!.GetValue<int>();
            var end = Math.Min(all.Count, start + limit);
            await context.Response.WriteAsJsonAsync(new
            {
                items = all.Skip(start).Take(end - start).Select(id => new { id }).ToArray(),
                total = all.Count,
                nextCursor = end < all.Count ? end.ToString() : null,
            });
        });
        var client = await h.ConnectAsync(h.Options());

        var seen = new List<string>();
        string? next = null;
        for (var round = 0; round == 0 || next is not null; round++)
        {
            Assert.True(round < 10, "続きが終わらない");
            var result = await McpHarness.CallAsync(client, "search_items", new { limit = AnswerShaper.SearchMaxLimit, cursor = next });
            Assert.False(result.IsError, result.Text);
            var page = JsonNode.Parse(result.Text)!;
            var items = page["items"]!.AsArray();
            Assert.All(items, item => Assert.IsType<JsonObject>(item));
            Assert.Equal(items.Count, page["returned"]!.GetValue<int>());
            Assert.Equal(Math.Min(AnswerShaper.SearchMaxLimit, all.Count - seen.Count), items.Count);
            seen.AddRange(items.Select(item => item!["id"]!.GetValue<string>()));
            next = page["nextCursor"]?.GetValue<string>();
        }

        Assert.Equal(all, seen);
    }

    [Fact]
    public async Task APIの断りの文が長くても_誤りの答えは8000字以内に収める()
    {
        await using var h = new McpHarness();
        await using var app = await StartAsync(h, async context =>
        {
            context.Response.StatusCode = 400;
            await context.Response.WriteAsJsonAsync(new { code = "synthetic", detail = new string('長', 20000) });
        });
        var client = await h.ConnectAsync(h.Options());
        var result = await McpHarness.CallAsync(client, "get_search_conditions");
        Assert.True(result.IsError);
        Assert.Contains("断りました", result.Text);
        Assert.True(result.Text.Length <= AnswerShaper.MaxAnswerChars, $"誤りの答えは {result.Text.Length} 字（上限8000字）");
    }

    [Fact]
    public void 一覧の1件だけを縮めても_続きの印は切らず_封筒ごと8000字以内に収める()
    {
        var cursor = new string('c', 500);
        var item = new JsonObject();
        for (var i = 0; i < 300; i++)
        {
            item["field" + i] = new string('y', 25);
        }

        var answer = new JsonObject { ["total"] = 3, ["returned"] = 1, ["nextCursor"] = cursor, ["items"] = new JsonArray(item) };
        var text = AnswerShaper.FitSingle(answer);
        Assert.True(text.Length <= AnswerShaper.MaxAnswerChars, $"JSON の答えは {text.Length} 字（上限8000字）");
        Assert.Equal(cursor, JsonNode.Parse(text)!["nextCursor"]!.GetValue<string>());
    }

    [Fact]
    public async Task APIが応答を保留していても_呼び出しを中断して次へ進める()
    {
        await using var h = new McpHarness();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hold = true;
        await using var app = await StartAsync(h, async context =>
        {
            if (hold)
            {
                entered.TrySetResult();
                var aborted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using var registration = context.RequestAborted.Register(() => aborted.TrySetCanceled(context.RequestAborted));
                await aborted.Task;
            }

            if (context.Request.Path == "/v1/search")
            {
                await context.Response.WriteAsJsonAsync(new { items = Array.Empty<object>(), total = 0, nextCursor = (string?)null });
                return;
            }

            await context.Response.WriteAsJsonAsync(new { id = "synthetic", isHidden = false, isAdult = false, showAdult = true });
        });
        var client = await h.ConnectAsync(h.Options());
        using var cancel = new CancellationTokenSource();
        var call = client.CallToolAsync("get_item", new Dictionary<string, object?> { ["id"] = "synthetic" }, cancellationToken: cancel.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await call);
        hold = false;
        Assert.False((await McpHarness.CallAsync(client, "get_item", new { id = "synthetic" })).IsError);
    }
}

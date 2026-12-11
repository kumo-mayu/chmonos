using System.Net;
using System.Text.Json;
using Chmonos.Core.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Chmonos.Api.Tests.Robustness;

/// <summary>
/// トークンの比べと、書き込みの口ごとのスコープの割り当て（2026-11-28 の点検で、壊しても落ちなかった所。docs/feedback/review-2026-11-28.md）。
/// トークン・ID は作り物
/// </summary>
public sealed class TokenAndScopeTests : LocalApiFixture
{
    /// <summary>
    /// 本物から少しだけ外した値。違うトークンの試験が "wrong-token" だけだと、前方一致・後ろの付け足し・大文字小文字を
    /// 無視する比べに変えても通ってしまう。古い1本（固定の長さで比べる）とソフトごと（ハッシュで引く）の両方に当てる
    /// </summary>
    public static TheoryData<string, string> NearMisses()
    {
        var data = new TheoryData<string, string>();
        foreach (var token in new[] { LegacyToken, TokenA })
        {
            data.Add(token, "Bearer " + token[..8]);
            data.Add(token, "Bearer " + token[..^1]);
            data.Add(token, "Bearer " + token + "x");
            data.Add(token, "Bearer " + token + token);
            data.Add(token, "bearer " + token);
            data.Add(token, "BEARER " + token);
            data.Add(token, "Bearer  " + token);
            data.Add(token, "Bearer\t" + token);
            data.Add(token, "Bearer " + token.ToUpperInvariant());
            data.Add(token, "Bearer " + token[..10] + " " + token[10..]);
            // 値の前後の空白は入れない：HTTP の決まり（RFC 9110 の OWS）で、本体に届く前に Kestrel が削り、本物と同じ値になる（実測 2026-11-28）。
            // 空白の確かめは、間の空白（2つ・タブ・トークンの途中）で行う
            data.Add(token, token);
            data.Add(token, "Bearer");
            data.Add(token, "Basic " + token);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(NearMisses))]
    public async Task 本物に近いだけのトークンは断る(string real, string authorization)
    {
        // 空回りしないよう、同じ口が本物のトークンでは答える事も見る
        using (var good = new HttpRequestMessage(HttpMethod.Get, "/v1/items"))
        {
            good.Headers.TryAddWithoutValidation("Authorization", "Bearer " + real);
            using var answer = await Client.SendAsync(good);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/items");
        Assert.True(request.Headers.TryAddWithoutValidation("Authorization", authorization));
        using var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("unauthorized", JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());
    }

    /// <summary>
    /// 書き込みの口ごとに要るスコープ（docs/spec/local-api.md の書き込みの種類）。本体の割り当てとは別に手で書いた表で、
    /// 割り当てを取り違える（Unity の口を edit の許しで通すなど）と、下の試験が落ちる。拡張データの口（道に /extensions/ を含む物）は許可を問わない（自分の置き場）
    /// </summary>
    private static readonly Dictionary<string, string> ScopeOf = new(StringComparer.Ordinal)
    {
        ["PUT /v1/items/{id}/favorite"] = ApiScopes.Edit,
        ["PUT /v1/items/{id}/hidden"] = ApiScopes.Edit,
        ["POST /v1/items/{id}/recent"] = ApiScopes.Edit,
        ["PUT /v1/items/{id}/user-tags"] = ApiScopes.Edit,
        ["POST /v1/items/{id}/user-tags"] = ApiScopes.Edit,
        ["POST /v1/items/{id}/user-tags/remove"] = ApiScopes.Edit,
        ["PATCH /v1/items/{id}/attributes"] = ApiScopes.Edit,
        ["PUT /v1/items/{id}/memo"] = ApiScopes.Edit,
        ["POST /v1/user-tags"] = ApiScopes.Edit,
        ["POST /v1/attributes"] = ApiScopes.Edit,
        ["POST /v1/items/{id}/show"] = ApiScopes.Open,
        ["POST /v1/items/{id}/reveal"] = ApiScopes.Open,
        ["PUT /v1/notifications/{id}/read"] = ApiScopes.Edit,
        ["POST /v1/notifications/read"] = ApiScopes.Edit,
        ["POST /v1/notifications/resolve"] = ApiScopes.Edit,
        ["POST /v1/items/{id}/avatars"] = ApiScopes.Edit,
        ["POST /v1/items/{id}/avatars/remove"] = ApiScopes.Edit,
        ["POST /v1/items/{id}/avatars/confirm"] = ApiScopes.Edit,
        ["POST /v1/items/{id}/avatar-bases"] = ApiScopes.Edit,
        ["POST /v1/items/{id}/avatar-bases/remove"] = ApiScopes.Edit,
        ["POST /v1/modifications"] = ApiScopes.Organize,
        ["PUT /v1/modifications/{id}/memo"] = ApiScopes.Organize,
        ["PUT /v1/modifications/{id}/blueprint-id"] = ApiScopes.Organize,
        ["PUT /v1/modifications/{id}/unity-project"] = ApiScopes.Organize,
        ["PUT /v1/modifications/{id}/avatar"] = ApiScopes.Organize,
        ["POST /v1/modifications/{id}/members"] = ApiScopes.Organize,
        ["POST /v1/modifications/{id}/members/detach"] = ApiScopes.Organize,
        ["POST /v1/modifications/{id}/members/restore"] = ApiScopes.Organize,
        ["PUT /v1/modifications/{id}/name"] = ApiScopes.Organize,
        ["POST /v1/modifications/{id}/duplicate"] = ApiScopes.Organize,
        ["POST /v1/modifications/delete"] = ApiScopes.Organize,
        ["POST /v1/modifications/{id}/images"] = ApiScopes.Organize,
        ["POST /v1/modifications/{id}/images/remove"] = ApiScopes.Organize,
        ["POST /v1/modifications/{id}/images/move"] = ApiScopes.Organize,
        ["PUT /v1/user-tags/name"] = ApiScopes.Organize,
        ["POST /v1/user-tags/merge"] = ApiScopes.Organize,
        ["POST /v1/user-tags/delete"] = ApiScopes.Organize,
        ["POST /v1/user-tags/move"] = ApiScopes.Organize,
        ["POST /v1/user-tags/nest"] = ApiScopes.Organize,
        ["PUT /v1/user-tags/memo"] = ApiScopes.Organize,
        ["PUT /v1/user-tags/order"] = ApiScopes.Organize,
        ["PUT /v1/attributes/name"] = ApiScopes.Organize,
        ["POST /v1/attributes/merge"] = ApiScopes.Organize,
        ["POST /v1/attributes/delete"] = ApiScopes.Organize,
        ["PUT /v1/attributes/memo"] = ApiScopes.Organize,
        ["PUT /v1/attributes/default"] = ApiScopes.Organize,
        ["PUT /v1/attributes/order"] = ApiScopes.Organize,

        // 2026-12-04：保存した検索（docs/spec/local-api-saved-searches.md）
        ["POST /v1/saved-searches"] = ApiScopes.Edit,
        ["PUT /v1/saved-searches/name"] = ApiScopes.Edit,
        ["PUT /v1/saved-searches/folder"] = ApiScopes.Edit,
        ["PUT /v1/saved-searches/order"] = ApiScopes.Edit,
        ["POST /v1/saved-searches/delete"] = ApiScopes.Edit,
        ["POST /v1/items/{id}/send-to-unity"] = ApiScopes.Unity,
        ["POST /v1/modifications/{id}/send-to-unity"] = ApiScopes.Unity,
        ["POST /v1/unity/sends/{sendId}/cancel"] = ApiScopes.Unity,

        // 2026-12-04：アバターの登録簿・共通素体・ショップのメモ・ファイルのバリエーション（docs/spec/local-api-registry.md）
        ["PUT /v1/avatars/{id}/name"] = ApiScopes.Edit,
        ["POST /v1/avatars/{id}/aliases"] = ApiScopes.Edit,
        ["POST /v1/avatars/{id}/aliases/remove"] = ApiScopes.Edit,
        ["PUT /v1/avatars/{id}/owned"] = ApiScopes.Edit,
        ["PUT /v1/avatars/{id}/memo"] = ApiScopes.Edit,
        ["PUT /v1/avatars/{id}/base"] = ApiScopes.Edit,
        ["POST /v1/avatars/{id}/base/remove"] = ApiScopes.Edit,
        ["POST /v1/avatar-bases"] = ApiScopes.Edit,
        ["POST /v1/avatar-bases/rename"] = ApiScopes.Edit,
        ["PUT /v1/avatar-bases/image"] = ApiScopes.Edit,
        ["PUT /v1/shops/{key}/memo"] = ApiScopes.Edit,
        ["PATCH /v1/items/{id}/file-variations"] = ApiScopes.Edit,
    };

    /// <summary>
    /// GET 以外でも書き込みのスコープを求めない口（読むだけの問い合わせ・許しを求める口・プラグインの口）。
    /// プラグインの口は見張りのスコープとメニューの許しで守る（EventAuthorizationTests・PluginMenuTests）
    /// </summary>
    private static readonly HashSet<string> NoWriteScope = new(StringComparer.Ordinal)
    {
        "POST /v1/items/batch", "POST /v1/search", "POST /v1/search/facets",
        "POST /v1/unitypackages/lookup", "POST /v1/files/lookup", "POST /v1/files/locations", "POST /v1/zip-images/lookup",
        "POST " + ApiClientEndpoints.RequestPath, "POST " + ApiClientEndpoints.ResultPath,
        "PUT " + PluginEndpoints.SubscriptionsPath, "PUT " + PluginEndpoints.MenuPath, "POST " + PluginEndpoints.ResultPath, "POST " + PluginEndpoints.ByePath,

        // manifest の送り直しは許しそのものを変える口で、増えた所は窓で人に聞く（メニューの宣言の口と同じく、書き込みの種類で守らない）
        "PUT " + ApiClientEndpoints.ManifestPath,

        // 確かめの取り消しは自分の頼んだ物をやめるだけで、何も書かない（持ち主でなければ 404。ApiModificationWriteTests）
        "POST /v1/confirms/{confirmId}/cancel",
    };

    /// <summary>Guard より前に本文を読む口・本文を確かめる口に渡す、形だけ合った本文</summary>
    private static string BodyOf(string route) => route switch
    {
        "POST /v1/items/{id}/avatars/confirm" => """{"avatarIds":["7000001"]}""",
        "POST /v1/items/{id}/recent" => """{"kind":"used"}""",
        "POST /v1/items/{id}/user-tags/remove" or "POST /v1/user-tags" => """{"top":"作り物"}""",
        "POST /v1/attributes" => """{"name":"作り物"}""",
        "POST /v1/notifications/read" or "POST /v1/notifications/resolve" => """{"ids":["n1"]}""",
        _ => "{}",
    };

    private IReadOnlyList<(string Key, string Method, string Pattern)> Routes()
    {
        var routes = new List<(string, string, string)>();
        foreach (var endpoint in Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var pattern = endpoint.RoutePattern.RawText ?? string.Empty;
            foreach (var method in endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [])
            {
                routes.Add((method + " " + pattern, method, pattern));
            }
        }

        return routes;
    }

    private static string Fill(string pattern) => pattern
        .Replace("{id}", "9600901").Replace("{key}", "9600901").Replace("{ns}", "tool-a").Replace("{sendId}", "send-1");

    private static string? ExpectedScope(string key) => ScopeOf.GetValueOrDefault(key);

    private static bool IsOwnPlace(string key) => key.Contains("/extensions/", StringComparison.Ordinal);

    [Fact]
    public void 書き込みの口は全部_スコープの表かスコープの要らない口の一覧に載っている()
    {
        // 新しい書き込みの口を足したら、ここに要るスコープを書く（書かずに足すと割り当ての確かめから漏れる）
        var writes = Routes().Where(route => route.Method != HttpMethods.Get).Select(route => route.Key).Distinct().ToList();
        var unlisted = writes.Where(key => ExpectedScope(key) is null && !IsOwnPlace(key) && !NoWriteScope.Contains(key)).ToList();
        Assert.True(unlisted.Count == 0, string.Join(Environment.NewLine, unlisted));

        // 表の側の消し忘れ（道を変えたのに表が古いまま）も拾う
        var stale = ScopeOf.Keys.Concat(NoWriteScope).Where(key => !writes.Contains(key)).ToList();
        Assert.True(stale.Count == 0, string.Join(Environment.NewLine, stale));
        Assert.Contains(writes, key => key.Contains("/extensions/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 書き込みの口は_その口のスコープだけを外したソフトを断り_そのスコープだけのソフトは断らない()
    {
        var rows = Routes().Where(route => route.Method != HttpMethods.Get && ExpectedScope(route.Key) is not null).ToList();
        var wrong = new List<string>();
        foreach (var scope in ApiScopes.Writes)
        {
            var minusToken = "minus-" + scope + "-0123456789";
            var onlyToken = "only-" + scope + "-0123456789";
            await ReplaceClients(
                Record("minus", minusToken) with { Scopes = [.. ApiScopes.All.Where(granted => granted != scope)] },
                Record("only", onlyToken) with { Scopes = [scope] });

            foreach (var (key, method, pattern) in rows.Where(row => ExpectedScope(row.Key) == scope))
            {
                var (minusStatus, minusCode) = await SendAsync(method, pattern, BodyOf(key), minusToken);
                if (minusStatus != HttpStatusCode.Forbidden || minusCode != "scopeNotGranted")
                {
                    wrong.Add($"{key}：{scope} を外しても {(int)minusStatus} {minusCode}");
                }

                var (onlyStatus, onlyCode) = await SendAsync(method, pattern, BodyOf(key), onlyToken);
                if (onlyCode == "scopeNotGranted")
                {
                    wrong.Add($"{key}：{scope} だけでは {(int)onlyStatus} {onlyCode}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    [Fact]
    public async Task 自分の置き場の口は_許可を1つも持たないソフトでも_許可では断らない()
    {
        // 自分の置き場は許可のチェック無しで許す（ユーザ判断 2026-12-11）。名乗った名前空間（{ns} = tool-a）の持ち主なら通る
        const string token = "own-place-0123456789";
        await ReplaceClients(Record("own", token) with { Scopes = [], Namespace = "tool-a" });
        var wrong = new List<string>();
        foreach (var (key, method, pattern) in Routes().Where(route => route.Method != HttpMethods.Get && IsOwnPlace(route.Key)))
        {
            var (status, code) = await SendAsync(method, pattern, BodyOf(key), token);
            if (code is "scopeNotGranted" or "notOwner")
            {
                wrong.Add($"{key}：{(int)status} {code}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    [Fact]
    public async Task 自分の置き場の口は_ほかの名前空間と_名前空間の無いソフトを断る()
    {
        const string other = "other-ns-0123456789";
        const string none = "no-ns-0123456789";
        await ReplaceClients(Record("other", other) with { Namespace = "tool-b", Scopes = [.. ApiScopes.All] }, Record("none", none) with { Scopes = [.. ApiScopes.All] });
        var wrong = new List<string>();
        foreach (var (key, method, pattern) in Routes().Where(route => route.Method != HttpMethods.Get && IsOwnPlace(route.Key) && route.Pattern.Contains("{ns}", StringComparison.Ordinal)))
        {
            foreach (var token in new[] { other, none })
            {
                var (status, code) = await SendAsync(method, pattern, BodyOf(key), token);
                if (status != HttpStatusCode.Forbidden)
                {
                    wrong.Add($"{key}：{token} で {(int)status} {code}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    [Fact]
    public async Task まとめる前の名前が残った控えを読んでも落ちず_古い名前は許しに数えない()
    {
        // 許可を5つにまとめる前の開発用の写し（読み替えはしない。知らない名前は読む時に捨てる）
        const string token = "old-names-0123456789";
        await ReplaceClients(Record("old", token) with { Scopes = ["marks", "tags", "modifications", "extensions", "watch.itemOpened", ApiScopes.Edit], AskedScopes = ["marks", "savedSearches"] });

        var me = await GetJson("/v1/clients/me", token);
        Assert.Equal(["read", ApiScopes.Edit], me.GetProperty("scopes").EnumerateArray().Select(scope => scope.GetString()));
        var (favorite, favoriteCode) = await SendAsync(HttpMethods.Put, "/v1/items/{id}/favorite", "{}", token);
        Assert.NotEqual("scopeNotGranted", favoriteCode);
        var (modification, modificationCode) = await SendAsync(HttpMethods.Post, "/v1/modifications", "{}", token);
        Assert.Equal((HttpStatusCode.Forbidden, "scopeNotGranted"), (modification, modificationCode));
        Assert.NotEqual(HttpStatusCode.InternalServerError, favorite);
    }

    private async Task<(HttpStatusCode Status, string? Code)> SendAsync(string method, string pattern, string body, string token)
    {
        using var request = Request(new HttpMethod(method), Fill(pattern), body, token);
        using var response = await Client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        string? code = null;
        if (response.Content.Headers.ContentType?.MediaType == "application/problem+json")
        {
            code = JsonDocument.Parse(text).RootElement.GetProperty("code").GetString();
        }

        return (response.StatusCode, code);
    }
}

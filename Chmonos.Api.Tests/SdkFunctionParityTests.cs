using System.Text.Json;
using System.Text.RegularExpressions;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;
using Microsoft.AspNetCore.Builder;

namespace Chmonos.Api.Tests;

/// <summary>
/// SDK の2つのクライアント（sdk/python/chmonos.py・sdk/csharp/ChmonosClient.cs）の「よく使う物」の区切りを読み、
/// 関数が1対1でそろっている事（snake_case ↔ PascalCase＋Async）・同じ関数が同じ道を書いている事・その道が API の openapi にある事を照らす。
/// 道は説明の「道：METHOD /v1/…」から読む（AI が README と説明を見て書くので、説明の道がずれると誤った呼び方を教える）
/// </summary>
public sealed partial class SdkFunctionParityTests
{
    [Fact]
    public void 両言語の関数がそろい_同じ道を書いている()
    {
        var python = PythonFunctions();
        var csharp = CsharpFunctions();

        Assert.True(python.Count >= 25, $"Python の関数が {python.Count} 個しかありません（区切りの読み方が合っていないかもしれません）。");
        Assert.Equal(
            python.Keys.Select(PascalAsync).Order(StringComparer.Ordinal),
            csharp.Keys.Order(StringComparer.Ordinal));
        foreach (var (name, routes) in python)
        {
            Assert.True(csharp[PascalAsync(name)].SequenceEqual(routes), $"{name} と {PascalAsync(name)} の道が違います。");
        }
    }

    // 両言語で名前をそろえた読むだけの値（Python は self.名前 =、C# は public の読み取り）
    [Theory]
    [InlineData("manifest_state", "ManifestState")]
    [InlineData("last_dropped", "LastDropped")]
    [InlineData("last_reset", "LastReset")]
    public void 両言語の状態の値がそろう(string python, string csharp)
    {
        Assert.Contains("self." + python + " = ", File.ReadAllText(SdkFile("python", "chmonos.py")));
        Assert.NotNull(typeof(Chmonos.Sdk.ChmonosClient).GetProperty(csharp));
    }

    [Fact]
    public void 両言語のSDKの版が同じ()
    {
        var match = PythonVersion().Match(File.ReadAllText(SdkFile("python", "chmonos.py")));
        Assert.True(match.Success, "chmonos.py に SDK_VERSION がありません。");
        Assert.Equal(Chmonos.Sdk.ChmonosClient.SdkVersion, match.Groups[1].Value);
    }

    [Fact]
    public async Task 関数が書いた道はopenapiにあり_道の文字列はファイルの中にある()
    {
        var root = Path.Combine(Path.GetTempPath(), "chmonos-api-tests", Guid.NewGuid().ToString("N"));
        var store = new DataStore(new AppPaths(root));
        JsonStore.Write(store.Paths.ApiSettingsFile, new ApiSettings { Enabled = true });
        var (app, _, _) = await ApiHost.BuildAsync(new ApiHostOptions(root, 0, "test-token-sdk-parity-0123456789", [], Watch: false, Store: store));
        try
        {
            await app.StartAsync();
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            using var document = JsonDocument.Parse(await http.GetStringAsync("/v1/openapi.json"));
            var paths = document.RootElement.GetProperty("paths");

            var pythonText = File.ReadAllText(SdkFile("python", "chmonos.py"));
            var csharpText = File.ReadAllText(SdkFile("csharp", "ChmonosClient.cs"));
            var routes = PythonFunctions().Values.SelectMany(list => list).Distinct().ToList();
            Assert.NotEmpty(routes);
            foreach (var route in routes)
            {
                var (method, path) = (route.Split(' ')[0], route.Split(' ')[1]);
                Assert.True(paths.TryGetProperty(path, out var operations) && operations.TryGetProperty(method.ToLowerInvariant(), out _), $"{route} は openapi にありません。");
                Assert.Contains("\"" + path + "\"", pythonText);
                Assert.Contains("\"" + path + "\"", csharpText);
            }
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            Directory.Delete(root, recursive: true);
        }
    }

    // 関数の名前 → 説明に書いた道（書いた順）。区切りは「よく使う物」から「知らせを受ける」まで。_ で始まる物は内側の補助なので数えない
    private static Dictionary<string, List<string>> PythonFunctions()
    {
        var region = Region(File.ReadAllText(SdkFile("python", "chmonos.py")), "# ---- よく使う物 ----", "# ---- 知らせを受ける ----");
        var found = new Dictionary<string, List<string>>();
        var defs = PythonDef().Matches(region);
        for (var i = 0; i < defs.Count; i++)
        {
            var name = defs[i].Groups[1].Value;
            if (name.StartsWith('_'))
            {
                continue;
            }

            var end = i + 1 < defs.Count ? defs[i + 1].Index : region.Length;
            found.Add(name, Routes(region[defs[i].Index..end]));
        }

        return found;
    }

    private static Dictionary<string, List<string>> CsharpFunctions()
    {
        var region = Region(File.ReadAllText(SdkFile("csharp", "ChmonosClient.cs")), "// ---- よく使う物 ----", "// ---- 知らせを受ける ----");
        var found = new Dictionary<string, List<string>>();
        var methods = CsharpMethod().Matches(region);
        var start = 0;
        foreach (Match method in methods)
        {
            // 説明は宣言の前にあるので、前の宣言から今の宣言までを1つの関数の分として読む
            found.Add(method.Groups[1].Value, Routes(region[start..method.Index]));
            start = method.Index + method.Length;
        }

        return found;
    }

    private static List<string> Routes(string text) => RouteMark().Matches(text).Select(match => match.Groups[1].Value).ToList();

    private static string Region(string text, string from, string to)
    {
        var start = text.IndexOf(from, StringComparison.Ordinal);
        var end = text.IndexOf(to, start + 1, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, $"区切り {from} が見つかりません。");
        return text[start..end];
    }

    private static string PascalAsync(string snake)
        => string.Concat(snake.Split('_').Select(part => char.ToUpperInvariant(part[0]) + part[1..])) + "Async";

    private static string SdkFile(string language, string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "sdk", language, name);
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new FileNotFoundException("sdk のファイルが見つかりません。", name);
    }

    [GeneratedRegex(@"^SDK_VERSION = ""([^""]+)""", RegexOptions.Multiline)]
    private static partial Regex PythonVersion();

    [GeneratedRegex(@"^    def (\w+)\(", RegexOptions.Multiline)]
    private static partial Regex PythonDef();

    [GeneratedRegex(@"^        public [^(=\r\n]* (\w+)\(", RegexOptions.Multiline)]
    private static partial Regex CsharpMethod();

    [GeneratedRegex(@"道：((?:GET|POST|PUT|PATCH|DELETE) /v1/[A-Za-z0-9_{}\-/.]+)")]
    private static partial Regex RouteMark();
}

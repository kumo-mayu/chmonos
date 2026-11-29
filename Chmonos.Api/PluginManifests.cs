using System.Text.Json;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Query;

namespace Chmonos.Api;

/// <summary>
/// ソフトが名前・名前空間・権限・欄の宣言・メニュー・起動のしかたを1つにまとめて送る物（docs/spec/plugin-manifest.md）を確かめた結果。
/// 書いていない部分は null（触らない・起動しない）。exe は持たない：起動するのは許した時に接続から引いた exe で、ソフトの自己申告は受けない
/// </summary>
public sealed record PluginManifest(
    int ManifestVersion,
    string Name,
    string? Version,
    string? Namespace,
    IReadOnlyList<string> Scopes,
    PluginManifestSchema? Schema,
    IReadOnlyList<PluginMenuItemRef>? Menu,
    PluginManifestLaunch? Launch);

/// <summary>欄の宣言（<c>PUT /v1/extensions/{ns}/schema</c> の体を確かめた物。型を変えたかは、書く時に錠の中で今の宣言に当てる）。</summary>
public sealed record PluginManifestSchema(string Label, IReadOnlyList<ExtensionField> Fields);

/// <summary>押した時に起動する時の引数（決めた順のまま渡す）。</summary>
public sealed record PluginManifestLaunch(IReadOnlyList<string> Args);

/// <summary>
/// manifest の検証。どの部分も今の口の確かめをそのまま呼ぶ（写して二重にしない。誤りの code も今の口と同じになる）。
/// 全部を先に確かめ、1つでも誤りがあれば何も返さない（半分だけ受けると、ソフトが思う状態と食い違う。<c>batch</c> と同じ考え）。
/// 誤りには <see cref="QueryException.Part"/> に欄の名前を付ける
/// </summary>
public static class PluginManifests
{
    /// <summary>この版が受ける manifest の版。意味を変える時に上げ、古い Chmonos が黙って読み違えないようにする。</summary>
    public const int CurrentVersion = 1;

    /// <summary>ソフトの版の上限（字）。窓と設定に出すだけの物で、「1.2.3-beta.4」のような版は十数字に収まる。</summary>
    public const int MaxVersionLength = 32;

    /// <summary>
    /// 起動の引数の数の上限。台本の場所と幾つかの切り替えが入れば足りる。窓にコマンドライン全体を出すので、
    /// 多すぎると人が読み切れない
    /// </summary>
    public const int MaxLaunchArgs = 16;

    /// <summary>引数1つの上限（字）。台本の絶対パス（Windows の長いパスでも数百字）が入る長さ。</summary>
    public const int MaxLaunchArgLength = 1024;

    public const string PartManifestVersion = "manifestVersion";
    public const string PartName = "name";
    public const string PartVersion = "version";
    public const string PartNamespace = "namespace";
    public const string PartScopes = "scopes";
    public const string PartSchema = "schema";
    public const string PartMenu = "menu";
    public const string PartLaunch = "launch";

    /// <summary>
    /// manifest を確かめる。順は manifestVersion（知らない版なら残りを見ない：意味が違うかもしれない欄を今の決まりで読まない）→
    /// name → version → namespace → scopes → schema → menu → launch。最初の誤りを 400（など今の口と同じ状態）で返す。
    /// 知らない上の段の欄は見ない（欄を足すのは互換の変更。意味を変える時は manifestVersion を上げる）
    /// </summary>
    public static PluginManifest Check(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw Invalid(null, "invalidManifest", "manifest は JSON のオブジェクトにしてください。");
        }

        var manifestVersion = VersionOf(root);

        // name・scopes・namespace は request の口と同じ関数で確かめる。どの欄の誤りかは code から決める
        var name = Optional(root, "name", PartName, JsonValueKind.String)?.GetString();
        var version = CheckVersion(root);
        var rawNamespace = Optional(root, "namespace", PartNamespace, JsonValueKind.String)?.GetString();
        var rawScopes = ScopesOf(root);
        string checkedName;
        IReadOnlyList<string> scopes;
        string? ns;
        try
        {
            (checkedName, scopes, ns) = ApiClientEndpoints.CheckRequest(name, rawScopes, rawNamespace);
        }
        catch (QueryException exception)
        {
            throw With(exception, exception.Code switch
            {
                "invalidName" => PartName,
                // extensions を求めて名前空間が無い：足りないのは名前空間の方
                "invalidNamespace" or "namespaceRequired" => PartNamespace,
                _ => PartScopes,
            });
        }

        var schema = SchemaOf(root, ns, scopes);
        var menu = MenuOf(root);
        var launch = LaunchOf(root);
        return new PluginManifest(manifestVersion, checkedName, version, ns, scopes, schema, menu, launch);
    }

    private static int VersionOf(JsonElement root)
    {
        if (!root.TryGetProperty("manifestVersion", out var value) || value.ValueKind == JsonValueKind.Null)
        {
            throw Invalid(PartManifestVersion, "manifestVersionRequired", $"manifestVersion に manifest の版（今は {CurrentVersion}）を書いてください。");
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number) || number != CurrentVersion)
        {
            throw Invalid(PartManifestVersion, "unknownManifestVersion", $"この Chmonos が読める manifest の版は {CurrentVersion} です。Chmonos を新しくするか、版 {CurrentVersion} の形で送ってください。");
        }

        return number;
    }

    private static string? CheckVersion(JsonElement root)
    {
        if (Optional(root, "version", PartVersion, JsonValueKind.String) is not { } value)
        {
            return null;
        }

        // 窓と設定に出すので、名前と同じく制御文字を断る（比べない。本人の確かめにはならない）
        var version = value.GetString()!.Trim();
        if (version.Length == 0 || version.Length > MaxVersionLength || version.Any(char.IsControl))
        {
            throw Invalid(PartVersion, "invalidVersion", $"version は{MaxVersionLength}字までで書いてください（改行などの制御文字は使えません）。");
        }

        return version;
    }

    /// <summary>scopes の並び。文字列でない物は request の口と同じく「知らない種類」にする（request は型で読むので JSON の誤りになるが、どの欄かを言える方を選ぶ）。</summary>
    private static List<string>? ScopesOf(JsonElement root)
    {
        if (Optional(root, "scopes", PartScopes, JsonValueKind.Array) is not { } array)
        {
            return null;
        }

        var scopes = new List<string>();
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.String)
            {
                throw Invalid(PartScopes, "unknownScope", $"scopes に知らない種類があります。使えるのは read と {string.Join("・", ApiScopes.All)} です。");
            }

            scopes.Add(element.GetString()!);
        }

        return scopes;
    }

    private static PluginManifestSchema? SchemaOf(JsonElement root, string? ns, IReadOnlyList<string> scopes)
    {
        if (Optional(root, "schema", PartSchema, JsonValueKind.Object) is not { } element)
        {
            return null;
        }

        // 欄は自分の名前空間に書く物なので、書く許し（extensions）を求めていないなら宣言できない。
        // extensions には名前空間が要る（CheckRequest が確かめる）ので、これで名前空間も揃う
        if (ns is null || !scopes.Contains(ApiScopes.Extensions))
        {
            throw Invalid(PartSchema, "extensionsRequired", "schema を書くときは、namespace に名前空間を書き、scopes に extensions を入れてください。");
        }

        ExtensionSchemaRequest body;
        try
        {
            body = element.Deserialize(QueryJson.Context.ExtensionSchemaRequest)!;
        }
        catch (JsonException)
        {
            throw Invalid(PartSchema, "invalidJson", "schema の JSON が読めません。");
        }

        var (fields, label, problem) = ExtensionSchemas.Check(body.Label, body.Fields);
        return problem is not null
            ? throw new QueryException(problem.Status, problem.Code, problem.Message) { Part = PartSchema }
            : new PluginManifestSchema(label, fields!);
    }

    private static IReadOnlyList<PluginMenuItemRef>? MenuOf(JsonElement root)
    {
        if (!root.TryGetProperty("menu", out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        // 形の誤り（オブジェクトでない・items が無い）も Parse が今の口と同じ code で断る
        try
        {
            return PluginMenus.Parse(element);
        }
        catch (QueryException exception)
        {
            throw With(exception, PartMenu);
        }
    }

    private static PluginManifestLaunch? LaunchOf(JsonElement root)
    {
        if (Optional(root, "launch", PartLaunch, JsonValueKind.Object) is not { } element)
        {
            return null;
        }

        // 起動に効く欄は args だけ。exe・作業フォルダなどを書いても黙って捨てない（効いていると思い込ませない）。
        // exe は自己申告を受けない：起動するのは許した時に接続から引いた exe（docs/spec/plugin-manifest.md「launch」）
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name != "args")
            {
                throw Invalid(PartLaunch, "invalidLaunch",
                    $"launch に書けるのは args だけです（「{property.Name}」は使えません。起動する実行ファイルは、許可を求めた時に接続したソフトから Chmonos が決めます）。");
            }
        }

        var args = new List<string>();
        if (element.TryGetProperty("args", out var array) && array.ValueKind != JsonValueKind.Null)
        {
            if (array.ValueKind != JsonValueKind.Array)
            {
                throw Invalid(PartLaunch, "invalidLaunch", "launch の args は文字列の配列にしてください。");
            }

            if (array.GetArrayLength() > MaxLaunchArgs)
            {
                throw Invalid(PartLaunch, "invalidLaunch", $"launch の args は{MaxLaunchArgs}個までです。");
            }

            foreach (var arg in array.EnumerateArray())
            {
                // 改行などが入ると、窓に出すコマンドラインが実際に渡す物と違って見える
                if (arg.ValueKind != JsonValueKind.String || arg.GetString() is not { } text || text.Length > MaxLaunchArgLength || text.Any(char.IsControl))
                {
                    throw Invalid(PartLaunch, "invalidLaunch", $"launch の args は、1つ{MaxLaunchArgLength}字までの文字列にしてください（改行などの制御文字は使えません）。");
                }

                args.Add(text);
            }
        }

        return new PluginManifestLaunch(args);
    }

    /// <summary>書いてあればその値（null は書いていないのと同じ）。型が違えば、その欄の誤り。</summary>
    private static JsonElement? Optional(JsonElement root, string name, string part, JsonValueKind kind)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == kind
            ? value
            : throw Invalid(part, "invalidManifest", $"manifest の {name} の型が合いません。");
    }

    private static QueryException Invalid(string? part, string code, string message) => new(400, code, message) { Part = part };

    private static QueryException With(QueryException exception, string part) => new(exception.Status, exception.Code, exception.Message) { Part = part };
}

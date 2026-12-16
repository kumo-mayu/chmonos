using System.Text.Json;
using System.Text.Json.Nodes;

namespace Chmonos.Mcp;

/// <summary>道具を1つ動かすときに渡す物。</summary>
internal sealed record ToolCall(ChmonosBridge Bridge, ToolArgs Args, CancellationToken CancellationToken);

/// <summary>
/// 道具の定義。<see cref="WriteScope"/> は書き込みの道具が要る API の書き込みの種類（docs/spec/api-clients.md。読むだけの道具は null）。
/// 種類を書けば、許しを求めるときにその種類も求める（<see cref="ChmonosBridge.Scopes"/>）。<see cref="Destructive"/> は元に戻せない変更（MCP の destructiveHint）
/// </summary>
internal sealed record Tool(
    string Name, string Title, string Description, string InputSchema, string? WriteScope, Func<ToolCall, Task<string>> Run, bool Destructive = false)
{
    public JsonElement Schema => JsonDocument.Parse(InputSchema).RootElement.Clone();

    /// <summary>API の答えを読み、失敗なら AI に渡す文で投げる（道具の答えの isError になる）。</summary>
    public static async Task<JsonNode?> CallAsync(Task<ApiAnswer> call)
    {
        var answer = await call;
        return answer.Failed ? throw new ToolProblemException(answer.Problem!) : answer.Body;
    }

    /// <summary>
    /// AI が渡したパスが、ネットワークやデバイスの道（<c>\\</c>・<c>//</c> で始まる。UNC・<c>\\?\UNC\</c>・<c>\\.\</c>）か。
    /// ファイルに触る前に断る：有るかを見るだけでも別の PC へ繋ぎに行き、Windows の資格情報を渡してしまう
    /// </summary>
    public static bool IsNetworkOrDevicePath(string path)
        => path.Length >= 2 && path[0] is '\\' or '/' && path[1] is '\\' or '/';
}

/// <summary>道具が答えられない理由（Chmonos が動いていない・許されていない・API が断った）。AI に渡す文を持つ。</summary>
internal sealed class ToolProblemException(string message) : Exception(message);

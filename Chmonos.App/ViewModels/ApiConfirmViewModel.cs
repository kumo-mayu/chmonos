using Chmonos.Api;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 外のソフトが頼んだ、元に戻せない変更（消す・まとめるなど）の確認の窓（ユーザ判断 2026-12-04・docs/spec/local-api-organize.md「確かめの窓」）。
/// まとめて頼まれた物を1つの窓に並べ、1回だけ聞く。［信頼して実行］を押すと、そのソフトには次から聞かない（設定の「API」で戻せる）
/// </summary>
public sealed class ApiConfirmViewModel
{
    /// <summary>窓に並べる行の上限（1回に頼める 200 件のうち、見て分かる量。超えた分は「ほか n 件」にまとめる）。</summary>
    internal const int MaxLines = 100;

    public ApiConfirmViewModel(ApiConfirmRequestInfo request)
    {
        Name = request.Name;
        Message = request.Heading;
        ExePathText = request.ExePath ?? "確かめられませんでした";
        HasExePath = request.ExePath is not null;
        Origin = request.Origin;
        CanTrust = request.CanTrust;
        Lines = request.Lines.Take(MaxLines).ToList();
        MoreText = request.Lines.Count > MaxLines ? $"ほか {request.Lines.Count - MaxLines} 件" : null;
    }

    public string Name { get; }

    public string Heading => $"「{Name}」が変更を求めています";

    /// <summary>何をするか（API が保存先の今の記録から作った文）。</summary>
    public string Message { get; }

    public string ExePathText { get; }

    public bool HasExePath { get; }

    public string? Origin { get; }

    public bool HasOrigin => Origin is not null;

    /// <summary>［信頼して実行］を出すか（api.json のトークンには出さない）。</summary>
    public bool CanTrust { get; }

    public IReadOnlyList<string> Lines { get; }

    public string? MoreText { get; }

    public bool HasMore => MoreText is not null;

    /// <summary>押したボタン（窓が決める。何も押さずに閉じたら行わない）。</summary>
    public ApiConfirmDecision Decision { get; set; } = ApiConfirmDecision.Dismissed;
}

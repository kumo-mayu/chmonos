using Chmonos.Api;
using Chmonos.Query;

namespace Chmonos.App.ViewModels;

/// <summary>許しを聞く項目1行（足す・変わる・消えるの節に並べる）。</summary>
/// <param name="Label">項目の名前（下の段なら「親 ▸ 子」）。</param>
/// <param name="Detail">出す場所と、押したときに渡す情報（消える項目は出す場所だけ）。</param>
public sealed record PluginMenuApprovalLine(string Label, string Detail);

/// <summary>
/// 項目の宣言の変化を、足す・変わる・消えるの行にした物。許し直しの窓と manifest を受けた許しの窓が、同じ節の部品
/// （<c>Views/PluginMenuChangeView</c>）で出すので、行の作り方もここ1つにする（2つの窓で同じ項目の言い方が分かれないように）
/// </summary>
public sealed class PluginMenuChangeLines
{
    /// <param name="change">項目の宣言の変化。</param>
    /// <param name="withNeeds">false なら足す・変わる行も場所だけにする（許しの窓は渡す情報を詳細へ逃がす）。</param>
    public PluginMenuChangeLines(PluginMenuChange change, bool withNeeds = true)
    {
        Added = change.Added.Select(line => PluginMenuApprovalViewModel.Line(line, withNeeds)).ToList();
        Changed = change.Changed.Select(line => PluginMenuApprovalViewModel.Line(line, withNeeds)).ToList();
        Removed = change.Removed.Select(line => PluginMenuApprovalViewModel.Line(line, withNeeds: false)).ToList();
    }

    public IReadOnlyList<PluginMenuApprovalLine> Added { get; }

    public IReadOnlyList<PluginMenuApprovalLine> Changed { get; }

    public IReadOnlyList<PluginMenuApprovalLine> Removed { get; }

    public bool HasAdded => Added.Count > 0;

    public bool HasChanged => Changed.Count > 0;

    public bool HasRemoved => Removed.Count > 0;

    public bool IsEmpty => !HasAdded && !HasChanged && !HasRemoved;
}

/// <summary>
/// 許したソフトが項目の宣言を変えたときの窓（plan 44 の②・docs/spec/plugins-menu.md）。足す・変わる・消える項目を並べて人に聞く
/// （ユーザ判断 2026-11-12「変っていたら再認証が必要でしょう」）。許すまでは前の宣言のまま出す。
/// ［拒否］の数え方は許しの窓と同じ（<see cref="RefusalClick"/>）
/// </summary>
public sealed class PluginMenuApprovalViewModel
{
    public PluginMenuApprovalViewModel(PluginMenuRequestInfo request)
    {
        Name = request.Name;
        IsFirst = request.IsFirst;
        ExePathText = request.ExePath ?? "確かめられませんでした";
        HasExePath = request.ExePath is not null;
        Origin = request.Origin;
        Lines = new PluginMenuChangeLines(request.Change);
        LastRefusal = request.RefusalsLeft == 1;
    }

    public string Name { get; }

    /// <summary>前に許した項目が無い（見出しを「追加しようとしています」にし、「前の項目のまま」は言わない）。</summary>
    public bool IsFirst { get; }

    public bool IsChange => !IsFirst;

    public string Heading => IsFirst ? $"「{Name}」がメニューに項目を追加しようとしています" : $"「{Name}」がメニューの項目を変えようとしています";

    public string ExePathText { get; }

    public bool HasExePath { get; }

    public string? Origin { get; }

    public bool HasOrigin => Origin is not null;

    /// <summary>足す・変わる・消える項目（窓の節は、manifest を受けた許しの窓と同じ部品で出す）。</summary>
    public PluginMenuChangeLines Lines { get; }

    public IReadOnlyList<PluginMenuApprovalLine> Added => Lines.Added;

    public IReadOnlyList<PluginMenuApprovalLine> Changed => Lines.Changed;

    public IReadOnlyList<PluginMenuApprovalLine> Removed => Lines.Removed;

    /// <summary>次の拒否で止まるか（許しの窓と同じく、そのときだけ言う）。</summary>
    public bool LastRefusal { get; }

    internal static PluginMenuApprovalLine Line(PluginMenuLine line, bool withNeeds)
    {
        var label = line.Parent is { } parent ? $"{parent} ▸ {line.Label}" : line.Label;
        var where = "表示する場所：" + string.Join("・", line.Where.Select(WhereLabel));
        if (!withNeeds)
        {
            return new PluginMenuApprovalLine(label, where);
        }

        // 渡す情報は人が許すかを決める物なので、何も詰めない項目でも、場所ごとにいつも渡す鍵（商品ID など）は言う
        return new PluginMenuApprovalLine(label, $"{where}　{NeedsText(line)}");
    }

    /// <summary>
    /// 項目が渡す情報の1行（「渡す情報：商品ID・名前」）。押した時に聞く項目は「押した時に聞く事：…」を続ける
    /// （人が答えた物もソフトへ渡るので、許すかを決める材料に入れる。docs/spec/plugin-menu-ask.md）
    /// </summary>
    internal static string NeedsText(PluginMenuLine line)
    {
        var needs = line.Where.Select(PluginMenus.KeyOf).Concat(line.Needs).Distinct(StringComparer.Ordinal).Select(NeedLabel);
        var text = $"渡す情報：{string.Join("・", needs)}";
        return line.Ask is { Count: > 0 } asks ? $"{text}　押した時に聞く事：{string.Join("・", asks.Select(AskLabel))}" : text;
    }

    /// <summary>聞く物1つの名前：ソフトが付けた名前、商品から選ぶ物は種類も添える（名前だけでは何を選ばせるか分からない）。</summary>
    internal static string AskLabel(PluginMenuAskRef ask) => PluginMenuAsks.PerItem(ask.Type)
        ? ask.Label is { } label ? $"{label}（{PluginAskField.TypeLabel(ask.Type)}）" : PluginAskField.TypeLabel(ask.Type)
        : ask.Label ?? ask.Id;

    /// <summary>項目の表示名（下の段なら「親 ▸ 子」）。</summary>
    internal static string LabelOf(PluginMenuLine line) => line.Parent is { } parent ? $"{parent} ▸ {line.Label}" : line.Label;

    /// <summary>出す場所の画面の名前。</summary>
    internal static string WhereLabel(string where) => where switch
    {
        PluginMenus.WhereItem => "商品の右クリック",
        PluginMenus.WhereSelection => "複数選択のバー",
        PluginMenus.WhereFile => "ファイルの右クリック",
        PluginMenus.WhereUnityPackage => "unitypackageのメニュー",
        PluginMenus.WhereModification => "改変の右クリック",
        PluginMenus.WhereAvatar => "アバターの右クリック",
        PluginMenus.WhereShop => "ショップの右クリック",
        _ => where,
    };

    /// <summary>渡す情報の画面の名前。</summary>
    internal static string NeedLabel(string need) => need switch
    {
        "itemId" => "商品ID",
        "name" => "名前",
        "shop" => "ショップ",
        "category" => "カテゴリ",
        "files" => "ファイルの場所",
        "unityPackages" => "unitypackage",
        "avatars" => "対応アバター",
        "tags" => "タグ",
        "hash" => "ファイルのハッシュ",
        "paths" => "ファイルの場所",
        "state" => "ファイルの状態",
        "fileHash" => "zipのハッシュ",
        "entry" => "unitypackageの名前",
        "roots" => "入る先",
        "modificationId" => "改変ID",
        "avatar" => "アバター",
        "members" => "使ったもの",
        "unityProject" => "Unityプロジェクト",
        "avatarId" => "アバターID",
        "baseName" => "共通素体",
        "shopKey" => "ショップID",
        "url" => "URL",
        _ => need,
    };

    private readonly RefusalClick _refusal = new();

    public void NotePointerDown() => _refusal.NotePointerDown();

    public void NoteKey() => _refusal.NoteKey();

    public void Deny() => _refusal.Deny();

    /// <summary>窓の結果を答えにする（許しの窓と同じ分け方。許すときは種類を持たない）。</summary>
    public ApiClientDecision Decide(bool? dialogResult) => _refusal.Decide(dialogResult, () => new ApiClientDecision(true, []));
}

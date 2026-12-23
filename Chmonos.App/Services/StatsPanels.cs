using Chmonos.Core.Commands;
using Chmonos.Core.Services;

namespace Chmonos.App.Services;

/// <summary>
/// 統計の各欄を開いているか（ui-state.json の <c>statsPanelsOpen</c>。ユーザ判断）。
///
/// 左の一覧のつまみ（<see cref="PaneWidths.IsCollapsed"/>）と同じく次の起動まで覚える。
/// 「人が決めた開き方」を鍵ごとに持ち、決めていない欄は開く（ui-state.json の値の形を変えないため、既定で畳む欄が無くなっても鍵ごとのまま）。
/// 統計の画面は開くたびに作り直すが、ここは起動の間ずっと居るので手元に持つ（書き込みは裏で済むので、ファイルから読み直すと古い値を読み得る）
/// </summary>
public sealed class StatsPanels(SettingsService settings, CommandHandler commands)
{
    private readonly object _gate = new();
    private Dictionary<string, bool>? _open;

    /// <summary>
    /// 属性の分布の区切りの幅。アプリを閉じるまで覚える（ファイルには書かない。頼まれたのは選べることまで）。
    /// 既定は前の決め打ちと同じ 20（5区切り）
    /// </summary>
    public int AttributeBarWidth { get; set; } = 20;

    /// <summary>支出の推移の棒の区切り。区切りの幅と同じく、アプリを閉じるまで覚える。既定は期間の長さで決める</summary>
    public StatsChartUnit ChartUnit { get; set; } = StatsChartUnit.Auto;

    /// <summary>価格帯の区切りの幅（円）。0 は標準の区切り。区切りの幅と同じく、アプリを閉じるまで覚える</summary>
    public int PriceStep { get; set; }

    /// <summary>ショップの欄で並べる物。区切りの幅と同じく、アプリを閉じるまで覚える。既定は前の「よく買っているショップ」と同じ金額</summary>
    public StatsShopOrder ShopOrder { get; set; } = StatsShopOrder.Spent;

    /// <summary>
    /// 選んでいるタブ。設定の画面のカテゴリと同じく、アプリを閉じるまで覚える（ファイルには書かない）。
    /// 設定の画面は static に持つが、ここは起動の間ずっと居る入れ物なので、試験のアプリごとに分かれる
    /// </summary>
    public string Tab { get; set; } = "spending";

    /// <summary>人が決めていない欄は開く。</summary>
    private const bool DefaultOpen = true;

    public bool IsOpen(string key)
    {
        lock (_gate)
        {
            return Open().TryGetValue(key, out var open) ? open : DefaultOpen;
        }
    }

    public void SetOpen(string key, bool open)
    {
        lock (_gate)
        {
            if (Open().TryGetValue(key, out var current) ? current == open : DefaultOpen == open)
            {
                return;
            }

            Open()[key] = open;
        }

        // 書くときは今のファイルの値に当てる（手元の控えを丸ごと書くと、間にほかから書いた分を潰す）
        commands.ExecuteAsync(new UiCommand.ChangeUiState(state =>
        {
            var next = new Dictionary<string, bool>(state.StatsPanelsOpen ?? new Dictionary<string, bool>(), StringComparer.Ordinal)
            {
                [key] = open,
            };
            return state with { StatsPanelsOpen = next };
        })).Forget();
    }

    private Dictionary<string, bool> Open()
        => _open ??= new Dictionary<string, bool>(
            settings.UiState.StatsPanelsOpen ?? new Dictionary<string, bool>(), StringComparer.Ordinal);
}

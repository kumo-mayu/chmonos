using Chmonos.Api;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.App.Views;
using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

/// <summary>
/// 同じ名前で場所の違う前のソフトがある時の許しの窓（docs/spec/api-clients.md「同じ名前のソフト」）：知らせの文言・前と今の場所・
/// ［置き換えて許可］［別のソフトとして許可］［拒否］と押した時の答え・前のソフトが2つ以上の時の選び方、設定の行の番号付きの名前・版・場所。名前・パスは作り物
/// </summary>
public sealed class ApiApprovalSameNameTests
{
    private const string Name = "作り物の道具";
    private const string ExeOld = @"C:\作り物\前の場所\Tool.exe";
    private const string ExeOld2 = @"C:\作り物\二つ目\Tool.exe";
    private const string ExeNew = @"C:\作り物\新しい場所\Tool.exe";

    private static ApiClientApprovalViewModel Model(params ApiClientSameName[] same)
        => new(new ApiClientRequestInfo(Name, ExeNew, null, [ApiScopes.Edit], Replaces: false, SameName: same));

    [Fact]
    public void 前のソフトが1つなら_知らせと前と今の場所を出し_置き換えはその行を指す()
    {
        var model = Model(new ApiClientSameName("old", Name, ExeOld));

        Assert.True(model.HasSameName);
        Assert.False(model.HasManySameNames);
        Assert.Equal("前に許可した「作り物の道具」と同じ名前です。", model.SameNameText);
        Assert.Equal((ExeOld, ExeNew), (model.SameNameBefore, model.ExePathText));

        model.ChooseReplace();
        var replaced = model.Decide(true);
        Assert.True(replaced.Approved);
        Assert.Equal("old", replaced.ReplaceId);
        Assert.Equal([ApiScopes.Edit], replaced.Scopes);
    }

    [Fact]
    public void 別のソフトとして許可は置き換えを指さず_閉じた時と拒否は許さない()
    {
        var separate = Model(new ApiClientSameName("old", Name, ExeOld)).Decide(true);
        Assert.True(separate.Approved);
        Assert.Null(separate.ReplaceId);

        Assert.Equal(ApiClientDecision.Dismissed, Model(new ApiClientSameName("old", Name, ExeOld)).Decide(null));
    }

    [Fact]
    public void 前のソフトが2つ以上なら_最後に許可したソフトを既定にして_選んだ行を置き換える()
    {
        var model = Model(new ApiClientSameName("first", Name, ExeOld), new ApiClientSameName("second", $"{Name} 2", ExeOld2));

        Assert.True(model.HasManySameNames);
        Assert.Equal([false, true], model.SameNames.Select(row => row.IsChecked));
        Assert.Equal([Name, $"{Name} 2"], model.SameNames.Select(row => row.Name));

        model.SameNames[1].IsChecked = false;
        model.SameNames[0].IsChecked = true;
        model.ChooseReplace();
        Assert.Equal("first", model.Decide(true).ReplaceId);
    }

    [Fact]
    public void 同じ名前の前のソフトが無ければ知らせを出さない()
    {
        var model = Model();

        Assert.False(model.HasSameName);
        model.ChooseReplace();
        Assert.Null(model.Decide(true).ReplaceId);
    }

    [Fact]
    public Task 窓のボタンは_同じ名前の時は置き換えと別のソフトと拒否で_普段は許可と拒否_Enter_はどちらも拒否() => UiThread.Run(async () =>
    {
        foreach (var (model, same) in new[] { (Model(new ApiClientSameName("old", Name, ExeOld)), true), (Model(), false) })
        {
            var window = new ApiClientApprovalDialog(model, owner: null);
            try
            {
                await UiThread.Settle();
                var buttons = Descendants(window).OfType<System.Windows.Controls.Button>()
                    .Where(button => button.Visibility == System.Windows.Visibility.Visible)
                    .Select(button => (System.Windows.Automation.AutomationProperties.GetAutomationId(button), (string)button.Content, button.IsDefault))
                    .ToList();
                Assert.Equal(
                    same
                        ? [("ApiApproval.Replace", "置き換えて許可", false), ("ApiApproval.Separate", "別のソフトとして許可", false), ("ApiApproval.Deny", "拒否", true)]
                        : [("ApiApproval.Approve", "許可", false), ("ApiApproval.Deny", "拒否", true)],
                    buttons);
                var notice = Descendants(window).OfType<System.Windows.Controls.Border>()
                    .Single(border => System.Windows.Automation.AutomationProperties.GetAutomationId(border) == "ApiApproval.SameNameNotice");
                Assert.Equal(same, notice.Visibility == System.Windows.Visibility.Visible);
            }
            finally
            {
                window.Close();
            }
        }
    });

    [Fact]
    public Task 設定の行は番号付きの名前と版と実行ファイルの場所を出す() => TestApp.Run(async app =>
    {
        JsonStore.Write(app.Services.Paths.ApiClientsFile, new ApiClientList
        {
            Clients =
            [
                Client("a1", ExeOld, number: null, version: "0.4.0"),
                Client("b2", ExeNew, number: 2, version: null),
            ],
        });
        var main = await app.StartAsync();
        var settings = new SettingsViewModel(app.Services, main);

        var rows = settings.ApiClients.ToList();
        Assert.Equal([Name, $"{Name} 2"], rows.Select(row => row.Name).Order());
        var first = rows.Single(row => row.Id == "a1");
        Assert.Equal(("バージョン 0.4.0", true, ExeOld), (first.VersionText, first.HasVersion, first.ExePath));
        var second = rows.Single(row => row.Id == "b2");
        Assert.False(second.HasVersion);
        Assert.Equal(ExeNew, second.ExePath);
    });

    private static ApiClientRecord Client(string id, string exe, int? number, string? version) => new()
    {
        Id = id,
        Name = Name,
        ExePath = exe,
        NameNumber = number,
        Version = version,
        TokenHash = new string('0', 63) + id[^1],
        GrantedAt = new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.FromHours(9)),
    };

    private static IEnumerable<System.Windows.DependencyObject> Descendants(System.Windows.DependencyObject root)
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            yield return child;
            foreach (var grand in Descendants(child))
            {
                yield return grand;
            }
        }
    }
}

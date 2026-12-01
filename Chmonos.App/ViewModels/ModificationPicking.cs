using System.Windows.Media;
using Chmonos.App.Services;
using Chmonos.Core.Models;

namespace Chmonos.App.ViewModels;

/// <summary>
/// 「どの改変に足すか」を選ばせる画面の組み立てと、その答えを改変に落とすところ。
///
/// 商品ページ（1件を足す・Unityへ送って足す）と検索画面（選んだ物をまとめて足す #44）の両方が使う。
/// 片方だけ直して選び方が食い違わないよう、ここ1か所に置く。
/// </summary>
public static class ModificationPicking
{
    /// <summary>持っている商品のID（ファイルかフォルダを1つ以上持つ。所持の定義）。アバターの候補を「持っている」で分けるのに使う。</summary>
    public static async Task<IReadOnlySet<string>> LoadOwnedItemIdsAsync(AppServiceContainer services)
        => (await LoadOwnedItemsAsync(services)).Keys.ToHashSet(StringComparer.Ordinal);

    /// <summary>持っている商品（上と同じ定義）をIDで引けるように。アバターの候補の頭の絵が、持っていれば商品の1枚目を使うため。</summary>
    public static async Task<IReadOnlyDictionary<string, ItemRecord>> LoadOwnedItemsAsync(AppServiceContainer services)
        => (await services.Store.Items.LoadAllAsync()).Items
            .Where(item => item.IsOwned)
            .ToDictionary(item => item.Id, StringComparer.Ordinal);

    /// <summary>ダイアログの中身を組む。呼ぶ場面ごとに文言だけ変える。</summary>
    public static PickModificationDialogViewModel BuildDialog(
        AppServiceContainer services,
        string title,
        string headingText,
        string contextText,
        IReadOnlyList<ModificationRecord> records,
        string existingLabel,
        string commitLabel,
        string emptyText,
        MemberFilePickViewModel? files = null,
        IReadOnlySet<string>? ownedItemIds = null,
        IReadOnlyDictionary<string, ItemRecord>? ownedItems = null,
        bool requireSameProject = false)
    {
        // 持っている商品の一覧（絵のため）を渡されれば、持っているかの判定もそこから取る
        ownedItemIds ??= ownedItems?.Keys.ToHashSet(StringComparer.Ordinal);

        // 絵は窓を開いている間だけ要る小さな物なので、窓専用の読み込み器を、絵が最初に要るときに作る
        ThumbnailLoader? loader = null;
        ThumbnailLoader Loader() => loader ??= new ThumbnailLoader(services.Settings.ThumbnailCacheBudgetMb);

        var avatars = AvatarChoices.Build(services, ownedItemIds, ownedItems, Loader);

        PickModificationRowViewModel RowOf(ModificationRecord record) => new()
        {
            // 今ある改変の行の絵（メモ58）：改変の写真の1枚目 → そのアバターの絵 → 無ければ頭文字（既定の絵）。
            // 読むのは行が見えたとき（絵の無い行は読み込み器も作らない）
            IconPath = Core.Services.ModificationIcon.PathOf(services.Paths, record, ownedItems?.GetValueOrDefault(record.AvatarItemId), services.Settings.ShowRemovedBoothImages),
            Thumbnails = Loader,
            Record = record,
            AvatarText = avatars.NameOfId(record.AvatarItemId),
            ProjectName = Core.Models.DisplayText.FolderName(record.UnityProject),
            ProjectKey = Core.Services.UnityProjectPath.Normalize(record.UnityProject) ?? string.Empty,
        };

        var rows = records.Select(RowOf).ToList();

        return new PickModificationDialogViewModel(
            title,
            headingText,
            contextText,
            rows,
            avatars.Names,
            avatars.Resolve)
        {
            ExistingLabel = existingLabel,
            RequireSameProject = requireSameProject,
            CommitLabel = commitLabel,
            EmptyText = emptyText,
            Files = files is { HasChoices: true } ? files : null,
            OwnedAvatarCount = avatars.OwnedCount,
            AvatarIconSelector = avatars.Icon,
            AvatarHoverIconSelector = avatars.Hover,
            AvatarInfoSelector = avatars.Info,
            RowFactory = RowOf,
            Duplicator = record => DuplicateAsync(services, record, title, avatars),
        };
    }

    /// <summary>
    /// 改変の「複製…」の名前の窓を出して複製する。改変の画面（行の右クリック・詳細の帯）と改変を選ぶ窓の行の「複製…」の両方が使う
    /// （窓と命令を1か所にして、片方だけ複製先のアバターを選べる、のような食い違いを作らない）。
    /// 窓には元の名前を入れて全部選んで開き（ユーザ判断 2026-11-18）、複製先のアバターは複製元を選んだ形で開く（U9・2026-12-01）。
    /// 返すのは命令の答え。窓でやめたときと元が無いときは null（元が無いことは <paramref name="source"/> を渡す前に呼ぶ側が確かめる）
    /// </summary>
    /// <param name="avatars">アバターの候補。改変を選ぶ窓は自分の分を渡す（同じ読み込み器で絵を読む）。null ならここで作る。</param>
    public static async Task<Core.Commands.CommandResult?> AskAndDuplicateAsync(AppServiceContainer services, ModificationRecord source, AvatarChoices? avatars = null)
    {
        if (avatars is null)
        {
            ThumbnailLoader? loader = null;
            avatars = AvatarChoices.Build(services, null, await LoadOwnedItemsAsync(services), () => loader ??= new ThumbnailLoader(services.Settings.ThumbnailCacheBudgetMb));
        }

        // 同じ名前の知らせは、選んでいる複製先のアバターの改変と比べる
        var taken = (await services.Modifications.LoadAllAsync()).Modifications
            .GroupBy(record => record.AvatarItemId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<string>)group.Select(record => record.Name).ToList(), StringComparer.Ordinal);
        var model = ModificationNameDialogViewModel.ForDuplicate(
            source, avatars.NameOfId(source.AvatarItemId), avatars, avatarId => taken.GetValueOrDefault(avatarId) ?? []);
        if (!ModificationNameDialogViewModel.Ask(model))
        {
            return null;
        }

        return await services.Commands.ExecuteAsync(
            new Core.Commands.UiCommand.DuplicateModification(source.Id, model.Name.Trim(), model.ChangedAvatarItemId));
    }

    /// <summary>
    /// 窓の行の「複製」の中身。改変の画面の複製と同じ窓・同じ命令（<see cref="AskAndDuplicateAsync"/>）で作る。
    /// やめた・作れなかったときは null（作れなかった理由は窓で言う）
    /// </summary>
    public static async Task<ModificationRecord?> DuplicateAsync(AppServiceContainer services, ModificationRecord record, string title, AvatarChoices? avatars = null)
    {
        // 窓に入れる名前は今の記録から（窓を開いた後に改変の画面で名前を変えたことがある）
        var source = await services.Modifications.LoadAsync(record.Id);
        string? problem = null;
        if (source is null)
        {
            problem = "対象の改変が見つかりませんでした。";
        }
        else
        {
            var result = await AskAndDuplicateAsync(services, source, avatars);
            if (result is null)
            {
                return null;
            }

            if (result is Core.Commands.CommandResult.ModificationCreated created)
            {
                return created.Record;
            }

            problem = (result as Core.Commands.CommandResult.Failed)?.Message ?? "改変を複製できませんでした。";
        }

        Services.Notice.Show(problem, title, System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
        return null;
    }

    /// <summary>
    /// 手で足すときの窓の前提の1行。選べるファイルがあれば選べることを、無ければ記録されないことと記録の仕方を言う。
    /// </summary>
    /// <param name="howToRecord">選べるファイルが無いときの、記録の仕方（呼ぶ場所で道が違う）。</param>
    public static string FilesContextText(MemberFilePickViewModel files, string howToRecord)
        => files.HasChoices
            ? "使ったファイルを選ぶと記録します。選ばなくても追加できます。"
            : "使ったファイルは記録されません。" + howToRecord;

    /// <summary>
    /// 改変の名前を、知らせの文に入れる形にする。3つまでは並べ、それより多ければ「ほか n 件」にする（知らせが長くならないように）。
    /// </summary>
    public static string NamesText(IReadOnlyList<ModificationRecord> records)
        => records.Count <= 3
            ? string.Concat(records.Select(record => $"「{record.Name}」"))
            : string.Concat(records.Take(2).Select(record => $"「{record.Name}」")) + $"ほか {records.Count - 2} 件";

    /// <summary>
    /// 選ばれた改変を返す（今ある改変はいくつでも。ユーザ指示 2026-11-03）。「新しく作る」なら作ってから1つだけ返す。
    /// 作れなかったときは理由を出して null を返す。
    /// </summary>
    /// <param name="project">作った改変にその場で紐付けるプロジェクト。送る先が決まっているときだけ渡す。</param>
    public static async Task<IReadOnlyList<ModificationRecord>?> ResolvePickedAsync(
        AppServiceContainer services,
        PickModificationDialogViewModel model,
        string title,
        string? project)
    {
        if (!model.MakingNew)
        {
            return model.PickedRecords is { Count: > 0 } picked ? picked : null;
        }

        ModificationRecord? record = null;
        {
            if (model.NewAvatarItemId is not { } avatarItemId)
            {
                return null;
            }

            if (await services.Commands.ExecuteAsync(
                    new Core.Commands.UiCommand.CreateModification(avatarItemId, model.NewName.Trim()))
                is Core.Commands.CommandResult.ModificationCreated created)
            {
                record = created.Record;

                // 作ったばかりの改変には紐付け先が無い。**いま送るプロジェクトで確定している**
                // ので、ここで付けておく（後から手で選ばせる意味が無い）
                if (project is not null)
                {
                    await services.Commands.ExecuteAsync(
                        new Core.Commands.UiCommand.SetModificationProject(record.Id, project));
                }
            }
        }

        if (record is null)
        {
            Services.Notice.Show(
                "改変を作れませんでした。名前を変えて、もう一度試してください。",
                title,
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            return null;
        }

        return [record];
    }
}

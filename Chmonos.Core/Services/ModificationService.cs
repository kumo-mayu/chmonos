using Chmonos.Core.Models;
using Chmonos.Core.Storage;

namespace Chmonos.Core.Services;

public interface IModificationService
{
    /// <summary>そのアバターの改変。新しく作った順。</summary>
    Task<IReadOnlyList<ModificationRecord>> LoadForAvatarAsync(
        string avatarItemId,
        CancellationToken cancellationToken = default);

    Task<ModificationLoadResult> LoadAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 改変を作る。アバターが登録簿に無ければその場で足す。
    /// 名前が空なら作らない（null を返す）。
    /// </summary>
    Task<ModificationRecord?> CreateAsync(
        string avatarItemId,
        string name,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 複製を作って返す。元が無ければ null。<paramref name="name"/> が空なら名前は <c>DuplicateName</c> で決める。
    /// <paramref name="avatarItemId"/> が空なら複製元と同じアバターの改変にする。
    /// </summary>
    Task<ModificationRecord?> DuplicateAsync(string id, string? name = null, string? avatarItemId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// 今ある改変のアバターを変える（U9）。ID・写真は変えない。元のアバターの商品の行と、行の「確認した」を外す（複製と同じ）。
    /// <paramref name="clearBlueprint"/> なら blueprint ID も外す。改変が無ければ null
    /// </summary>
    Task<ModificationAvatarChange?> ChangeAvatarAsync(string id, string avatarItemId, bool clearBlueprint, CancellationToken cancellationToken = default);

    /// <summary>消す。**貼った画像も一緒に消える。**聞くのは呼ぶ側。</summary>
    Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>同じアバターに同じ名前の改変が既にあるか。作る前に知らせるために見る。</summary>
    Task<bool> HasSameNameAsync(
        string avatarItemId,
        string name,
        CancellationToken cancellationToken = default);

    Task<ModificationRecord?> LoadAsync(string id, CancellationToken cancellationToken = default);

    Task<bool> RenameAsync(string id, string name, CancellationToken cancellationToken = default);

    Task<bool> SetMemoAsync(string id, string? memo, CancellationToken cancellationToken = default);

    /// <summary>使ったものの更新の促しに、この改変で「確認した」を押す。その商品の行（外した行を除く）に日時を書く。</summary>
    Task<bool> CheckUpdateAsync(string id, string itemId, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>VRChat の blueprint ID（<c>avtr_…</c>）。空なら外す。</summary>
    Task<bool> SetBlueprintIdAsync(string id, string? blueprintId, CancellationToken cancellationToken = default);

    /// <summary>Unityプロジェクトを紐付ける。null で外す。</summary>
    Task<bool> SetProjectAsync(string id, string? path, CancellationToken cancellationToken = default);

    /// <summary>
    /// プロジェクトの場所を付け替える（移した・名前を変えた）。**錠の中で、今の紐付け先がまだ <paramref name="from"/> のときだけ**
    /// <paramref name="to"/> に書く。返すのは書き換えたか（改変が無い・別の先に紐付け直されていた、は false）
    /// </summary>
    Task<bool> RelocateProjectAsync(string id, string from, string to, CancellationToken cancellationToken = default);

    // ---- 構成物 ----

    /// <summary>
    /// 使ったものを足す。**末尾に付く**（並びが導入の順）。
    /// 同じ商品を2回足せる——別のバージョンを重ねることがある。
    /// </summary>
    Task<bool> AddMemberAsync(
        string id,
        ModificationMember member,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 使ったものをいくつか、1回の保存で足す（並べた順に末尾へ）。1行ずつ足すと、途中で保存に失敗したとき一部だけ残り、
    /// やり直すと先の分が2重になった（Codex の点検 2026-11-03）。全部入るか、どれも入らないか
    /// </summary>
    Task<bool> AddMembersAsync(
        string id,
        IReadOnlyList<ModificationMember> members,
        CancellationToken cancellationToken = default);

    /// <summary>完全に消す。**指すのは位置ではなく行そのもの**（J5）。</summary>
    Task<bool> RemoveMemberAsync(string id, ModificationMember member, CancellationToken cancellationToken = default);

    /// <summary>外す・戻す。行と記録は残し、印だけを付け外しする（完全に消すのは <see cref="RemoveMemberAsync"/>）。</summary>
    Task<bool> SetMemberDetachedAsync(string id, ModificationMember member, bool detached, CancellationToken cancellationToken = default);

    /// <summary>位置を動かす。依存物を後から思い出したときに直せるようにする。</summary>
    Task<bool> MoveMemberAsync(
        string id,
        ModificationMember member,
        int delta,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 商品の欄ごと動かす（送る順が商品ごとのとき。ユーザ判断 2026-11-20「まとめた欄を動かすと中のファイルも一緒に動く」）。
    /// 欄の順は商品が記録に初めて出る順（<see cref="ModificationSendPlan.InSendOrder{T}"/>）。<paramref name="delta"/> は欄の数で数える
    /// </summary>
    Task<bool> MoveItemAsync(string id, string itemId, int delta, CancellationToken cancellationToken = default);

    /// <summary>同じ商品の行の中で動かす（欄の中のファイルの順。ほかの商品の行の位置は変えない）。</summary>
    Task<bool> MoveMemberInItemAsync(string id, ModificationMember member, int delta, CancellationToken cancellationToken = default);

    /// <summary>
    /// 手で足した行（どのファイルか分からない行）を、Unityへ送るときに選んだファイルの行に置き換える。
    /// 2つ選べば、その位置に2行並ぶ（同じ商品を別のファイルの行で持つ形）。
    /// **その行がまだファイルの記録の無い同じ商品のときだけ書く**——選んでいる間に並びが変わっていたら、別の行を書き換えてしまう。
    /// </summary>
    Task<bool> ReplaceMemberAsync(
        string id,
        ModificationMember member,
        IReadOnlyList<ModificationMember> members,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 記録した使ったファイルを、人が選び直す（ユーザ指示 2026-11-11：版を人が変えられない）。
    /// 0件なら記録を空に戻し、2件以上ならその行の場所に並べる。<see cref="ReplaceMemberAsync"/> と違い、記録のある行・外した行も書き換える
    /// （選び直すのが目的。外した印は保つ）。替えるのはファイルの欄（ハッシュ・unitypackage・種類）だけ。
    /// </summary>
    Task<MemberFilesChange> ChangeMemberFilesAsync(
        string id,
        ModificationMember member,
        IReadOnlyList<ModificationMemberFile> files,
        CancellationToken cancellationToken = default);

    // ---- 画像 ----

    /// <summary>画像を足す。商品と同じ圧縮を通す。読めなければ null。</summary>
    Task<string?> AddImageAsync(string id, byte[] bytes, CancellationToken cancellationToken = default);

    Task<bool> RemoveImageAsync(string id, string fileName, CancellationToken cancellationToken = default);

    Task<bool> MoveImageAsync(
        string id,
        string fileName,
        int delta,
        CancellationToken cancellationToken = default);

    /// <summary>その商品を使っている改変。商品ページに出すために引く。</summary>
    Task<IReadOnlyList<ModificationRecord>> LoadUsingItemAsync(
        string itemId,
        CancellationToken cancellationToken = default);

    /// <summary>そのプロジェクトに紐づく改変。Unityへ送るときに引く。</summary>
    Task<IReadOnlyList<ModificationRecord>> LoadForProjectAsync(
        string projectPath,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 改変の記録を作る・消す・読む。
///
/// 決めた理由は <c>docs/history/modifications.md</c>。要点だけ：
/// **アバター1体＋名前で1つ**（1体に複数持てる）、**同じ名前も許す**
/// （「普段着」を作り直したいとき、古い方を消す前に新しい方を作れないと困る）。
/// </summary>
public sealed class ModificationService : IModificationService
{
    private readonly DataStore _store;
    private readonly Images.ImagePipeline? _images;

    public ModificationService(DataStore store, Images.ImagePipeline? images = null)
    {
        _store = store;
        _images = images;
    }

    public async Task<IReadOnlyList<ModificationRecord>> LoadForAvatarAsync(
        string avatarItemId,
        CancellationToken cancellationToken = default)
    {
        var all = await _store.Modifications.LoadAllAsync(cancellationToken);
        return all.Modifications
            .Where(record => string.Equals(record.AvatarItemId, avatarItemId, StringComparison.Ordinal))
            .ToList();
    }

    public Task<ModificationLoadResult> LoadAllAsync(CancellationToken cancellationToken = default)
        => _store.Modifications.LoadAllAsync(cancellationToken);

    public async Task<ModificationRecord?> CreateAsync(
        string avatarItemId,
        string name,
        CancellationToken cancellationToken = default)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0 || string.IsNullOrWhiteSpace(avatarItemId))
        {
            return null;
        }

        // **登録簿に無ければその場で足す。**
        // 「登録簿に入るまで改変が作れない」を避ける——改変を作る操作が登録簿を育てる
        await EnsureInRegistryAsync(avatarItemId, cancellationToken);

        var now = DateTimeOffset.Now;
        var record = new ModificationRecord
        {
            Id = ModificationId.For(avatarItemId, trimmed, now),
            AvatarItemId = avatarItemId,
            Name = trimmed,
            CreatedAt = now,
            UpdatedAt = now,
        };

        await _store.Modifications.SaveAsync(record, cancellationToken);
        return record;
    }

    /// <summary>
    /// 改変を複製する（メモ44・ユーザ決定 2026-10-05）。
    /// 写す：アバター・使ったもの（順・ファイル・unitypackage・種類）・メモ・Unityプロジェクトとの紐付け。
    /// 写さない：外した行（元の改変での判断なので、持ち越すと意味が薄れる）・blueprint ID
    /// （写すと2つの改変から同じアップロードへ着替えることになる）・写真（組み合わせた結果の姿なので、新しい改変には合わない）。
    /// <paramref name="avatarItemId"/> で別のアバターの改変にできる（U9・ユーザ判断 2026-12-01「複製範囲は、普通の複製と同じ」）。
    /// そのときだけ、元のアバターに結び付いた2つを使ったものから外す（<see cref="MembersForOtherAvatar"/>）。
    /// 元が無ければ null。
    /// </summary>
    public async Task<ModificationRecord?> DuplicateAsync(string id, string? name = null, string? avatarItemId = null, CancellationToken cancellationToken = default)
    {
        var source = await _store.Modifications.LoadAsync(id, cancellationToken);
        if (source is null)
        {
            return null;
        }

        var target = avatarItemId?.Trim() is { Length: > 0 } picked ? picked : source.AvatarItemId;
        var moved = !string.Equals(target, source.AvatarItemId, StringComparison.Ordinal);
        if (moved)
        {
            // 作るときと同じく、登録簿に無いアバターはその場で足す（外から使う道は登録簿に無いIDも渡せる）
            await EnsureInRegistryAsync(target, cancellationToken);
        }

        // 人が窓で付けた名前はそのまま使う（同じ名前でも許す。作るときと同じ）。番号は複製先のアバターの名前と比べて振る
        if (name?.Trim() is not { Length: > 0 } given)
        {
            var existing = await LoadForAvatarAsync(target, cancellationToken);
            given = DuplicateName(source.Name, existing.Select(record => record.Name));
        }

        name = given;

        var now = DateTimeOffset.Now;
        var members = source.Members.Where(member => !member.Detached).ToList();
        var record = new ModificationRecord
        {
            Id = ModificationId.For(target, name, now),
            AvatarItemId = target,
            Name = name,
            CreatedAt = now,
            UpdatedAt = now,

            // 別のアバターへ写すときも紐付けは写す（普通の複製と同じ範囲）。1つのプロジェクトに何体も置く作り方があり、
            // 外すと黙って手掛かりが消える。違うプロジェクトなら紐付け直すのは1回の操作で済む
            UnityProject = source.UnityProject,
            Memo = source.Memo,
            Members = moved ? MembersForOtherAvatar(members, source.AvatarItemId) : members,

            // 写した使ったものを記録した時の姿なので、一緒に写す（写さないと、複製の側では同じ行の当時の版が分からなくなる）。
            // 控えはプロジェクトの姿でアバターに依らないので、紐付けと一緒に別のアバターへも写す
            VpmSnapshots = source.VpmSnapshots,
        };

        await _store.Modifications.SaveAsync(record, cancellationToken);
        return record;
    }

    /// <summary>
    /// 今ある改変のアバターを変える（U9・ユーザ判断 2026-12-01「右側ビューのアバターの箇所に変更ボタン」「写真はそのままで良い」）。
    /// ・ID（<c>mod-…</c>）と写真の置き場（<c>images/_mods/&lt;id&gt;</c>）は変えない。ID を作り直すと写真のフォルダ・保存した検索・外のソフトの値が全部迷子になる。
    /// ・使ったものは、別のアバターへの複製と同じく元のアバターに結び付いた2つを外す（<see cref="MembersForOtherAvatar"/>）。
    ///   外した行は残す（複製と違い、同じ改変の中での判断なので持ち越してよい）。
    /// ・blueprint ID は、外すかを窓で聞いた答え（<paramref name="clearBlueprint"/>）に従う。前のアバターでアップロードした物なので、
    ///   残すと「VRChatで着替える」は前のアバターへ着替える（ユーザ判断 同日「blueprint IDは聞き」）。
    /// ・Unity プロジェクトの紐付けと VPM の控えは残す（プロジェクトの姿でアバターに依らない。複製と同じ）。
    /// どのアバターから変えたかは錠の中の今の値で決める（保存した検索の書き換えに使う）。同じアバターなら書かない
    /// </summary>
    public async Task<ModificationAvatarChange?> ChangeAvatarAsync(string id, string avatarItemId, bool clearBlueprint, CancellationToken cancellationToken = default)
    {
        var target = avatarItemId?.Trim() ?? string.Empty;
        if (target.Length == 0)
        {
            return null;
        }

        if (await _store.Modifications.LoadAsync(id, cancellationToken) is not { } current)
        {
            return null;
        }

        if (string.Equals(current.AvatarItemId, target, StringComparison.Ordinal))
        {
            return new ModificationAvatarChange(current, current.AvatarItemId);
        }

        // 作る・複製と同じく、登録簿に無いアバターはその場で足す（外から使う道は登録簿に無いIDも渡せる）
        await EnsureInRegistryAsync(target, cancellationToken);

        string? from = null;
        ModificationRecord? written = null;
        var found = await _store.Modifications.UpdateAsync(
            id,
            record =>
            {
                from = record.AvatarItemId;
                if (string.Equals(record.AvatarItemId, target, StringComparison.Ordinal))
                {
                    written = record;
                    return record;
                }

                written = record with
                {
                    AvatarItemId = target,
                    Members = MembersForOtherAvatar(record.Members, record.AvatarItemId),
                    BlueprintId = clearBlueprint ? null : record.BlueprintId,
                    UpdatedAt = DateTimeOffset.Now,
                };
                return written;
            },
            cancellationToken);

        return found && written is not null && from is not null ? new ModificationAvatarChange(written, from) : null;
    }

    /// <summary>
    /// 別のアバターへ複製するとき・改変のアバターを変えるとき（<see cref="ChangeAvatarAsync"/>）の使ったもの。元のアバターに結び付いた2つを外す。
    /// ・元のアバターの商品そのものの行：元の体を入れた記録で、複製先の改変では別の体を入れたことになる（改変に足す候補でもアバター自身は出さない）。
    /// ・行の「確認した」（<see cref="ModificationMember.UpdateCheckedAt"/>）：更新の促しは改変のアバターに当たる物だけ出すので、
    ///   元のアバターで押した日時を持ち越すと、元には当たらず複製先に当たる更新を、見ないまま黙らせてしまう。
    /// 使ったファイル（zip・unitypackage・版）は写す。元のアバター向けの版を選んでいても、複製先向けの物を推定で埋めない（推定値を自動で確定しない）
    /// </summary>
    internal static IReadOnlyList<ModificationMember> MembersForOtherAvatar(IEnumerable<ModificationMember> members, string sourceAvatarItemId)
        => [.. members
            .Where(member => !string.Equals(member.ItemId, sourceAvatarItemId, StringComparison.Ordinal))
            .Select(member => member with { UpdateCheckedAt = null })];

    /// <summary>
    /// 複製の名前。「〇〇のコピー」、同じアバターに同じ名前があれば「〇〇のコピー 2」「〇〇のコピー 3」…。
    /// 同じ名前は許しているが、複製の直後に同じ名前が並ぶと見分けが付かない。比べ方は <see cref="HasSameNameAsync"/> と同じ
    /// 「〇〇のコピー」「〇〇のコピー 2」を複製したときは、末尾のコピーの印を外してから番号を振る（「のコピーのコピー」と伸びない）
    /// </summary>
    internal static string DuplicateName(string sourceName, IEnumerable<string> existingNames)
    {
        var taken = existingNames.ToList();
        var baseName = $"{StripCopySuffix(sourceName.Trim())}のコピー";
        var candidate = baseName;
        for (var number = 2; taken.Any(name => string.Equals(name, candidate, StringComparison.CurrentCultureIgnoreCase)); number++)
        {
            candidate = $"{baseName} {number}";
        }

        return candidate;
    }

    private static string StripCopySuffix(string name)
    {
        var match = System.Text.RegularExpressions.Regex.Match(name, @"のコピー( \d+)?$");
        // 名前が「のコピー」だけのときは外すと空になるので、そのまま使う
        return match.Success && match.Index > 0 ? name[..match.Index].TrimEnd() : name;
    }

    public async Task<bool> DeleteAsync(string id,CancellationToken cancellationToken = default)
    {
        if (!_store.Modifications.Exists(id))
        {
            return false;
        }

        await _store.Modifications.DeleteAsync(id, cancellationToken);
        return true;
    }

    public async Task<bool> HasSameNameAsync(
        string avatarItemId,
        string name,
        CancellationToken cancellationToken = default)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        var mine = await LoadForAvatarAsync(avatarItemId, cancellationToken);
        return mine.Any(record =>
            string.Equals(record.Name, trimmed, StringComparison.CurrentCultureIgnoreCase));
    }

    public Task<ModificationRecord?> LoadAsync(string id, CancellationToken cancellationToken = default)
        => _store.Modifications.LoadAsync(id, cancellationToken);

    public Task<bool> RenameAsync(string id, string name, CancellationToken cancellationToken = default)
    {
        var trimmed = (name ?? string.Empty).Trim();
        return trimmed.Length == 0
            ? Task.FromResult(false)
            : UpdateAsync(id, record => record with { Name = trimmed }, cancellationToken);
    }

    public Task<bool> CheckUpdateAsync(string id, string itemId, DateTimeOffset now, CancellationToken cancellationToken = default)
        => UpdateAsync(
            id,
            record => record with
            {
                Members = record.Members
                    .Select(member => member.ItemId == itemId && !member.Detached ? member with { UpdateCheckedAt = now } : member)
                    .ToList(),
            },
            cancellationToken);

    public Task<bool> SetMemoAsync(string id, string? memo, CancellationToken cancellationToken = default)
        => UpdateAsync(
            id,
            record => record with { Memo = string.IsNullOrWhiteSpace(memo) ? null : memo.Trim() },
            cancellationToken);

    public Task<bool> SetBlueprintIdAsync(string id, string? blueprintId, CancellationToken cancellationToken = default)
        => UpdateAsync(
            id,
            record => record with { BlueprintId = string.IsNullOrWhiteSpace(blueprintId) ? null : blueprintId.Trim() },
            cancellationToken);

    public Task<bool> SetProjectAsync(string id, string? path, CancellationToken cancellationToken = default)
        => UpdateAsync(
            id,
            record => record with { UnityProject = string.IsNullOrWhiteSpace(path) ? null : path.Trim() },
            cancellationToken);

    public async Task<bool> RelocateProjectAsync(string id, string from, string to, CancellationToken cancellationToken = default)
    {
        // 画面が読んだ写しで決めずに、錠の中の今の値で見る。付け替えを押すまでの間に、別の画面で紐付け直されていることがある
        var changed = false;
        var found = await _store.Modifications.UpdateAsync(
            id,
            record =>
            {
                if (!SamePath(record.UnityProject, from))
                {
                    return record;
                }

                changed = true;
                return record with { UnityProject = to, UpdatedAt = DateTimeOffset.Now };
            },
            cancellationToken);
        return found && changed;
    }

    // ---- 構成物 ----

    public Task<bool> AddMemberAsync(
        string id,
        ModificationMember member,
        CancellationToken cancellationToken = default)
        => UpdateRecordingVpmAsync(
            id,
            // **末尾に付ける。**並びが導入の順なので、後から来たものは後ろ
            record => record with { Members = [.. record.Members, member with { AddedAt = DateTimeOffset.Now }] },
            cancellationToken);

    public Task<bool> AddMembersAsync(
        string id,
        IReadOnlyList<ModificationMember> members,
        CancellationToken cancellationToken = default)
    {
        // 行の身元に足した日時を使う（IsSame）ので、同じ瞬間に足した行どうしもずらして見分けられるようにする
        var now = DateTimeOffset.Now;
        return UpdateRecordingVpmAsync(
            id,
            record => record with { Members = [.. record.Members, .. members.Select((member, index) => member with { AddedAt = now.AddTicks(index) })] },
            cancellationToken);
    }

    /// <summary>
    /// 行の身元（ユーザ判断 2026-09-21・J5）。**位置では指さない**——
    /// 画面は読み込んだ時点の位置を送るので、その間に並び替え・外す・足すが入ると別の行に当たる。
    /// 同じ商品を2回足せるので、商品IDだけでも足りない。足した日時と使ったファイルまで見て1行に決める。
    /// </summary>
    private static bool IsSame(ModificationMember a, ModificationMember b)
        => string.Equals(a.ItemId, b.ItemId, StringComparison.Ordinal)
            && a.AddedAt == b.AddedAt
            && a.VariationId == b.VariationId
            && string.Equals(a.FileHash, b.FileHash, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.Package, b.Package, StringComparison.Ordinal);

    public Task<bool> RemoveMemberAsync(string id, ModificationMember member, CancellationToken cancellationToken = default)
        => UpdateAsync(
            id,
            record =>
            {
                var index = record.Members.ToList().FindIndex(entry => IsSame(entry, member));
                if (index < 0)
                {
                    return record;
                }

                var members = record.Members.ToList();
                members.RemoveAt(index);
                return record with { Members = members };
            },
            cancellationToken);

    /// <summary>
    /// 外す・戻す（ユーザ指示 2026-09-19）。行も記録（どのファイル・どの unitypackage）も残し、印だけを付け外しする。
    /// 並びの位置も変えない（戻したときに導入の順が崩れない）
    /// </summary>
    public Task<bool> SetMemberDetachedAsync(string id, ModificationMember member, bool detached, CancellationToken cancellationToken = default)
        => UpdateAsync(
            id,
            record =>
            {
                var members = record.Members.ToList();
                var index = members.FindIndex(entry => IsSame(entry, member));
                if (index < 0 || members[index].Detached == detached)
                {
                    return record;
                }

                members[index] = members[index] with { Detached = detached };
                return record with { Members = members };
            },
            cancellationToken);

    public Task<bool> MoveMemberAsync(
        string id,
        ModificationMember member,
        int delta,
        CancellationToken cancellationToken = default)
        => UpdateAsync(
            id,
            record =>
            {
                var members = record.Members.ToList();
                var index = members.FindIndex(entry => IsSame(entry, member));
                var to = index + delta;
                if (index < 0 || to < 0 || to >= members.Count)
                {
                    return record;
                }

                var moved = members[index];
                members.RemoveAt(index);
                members.Insert(to, moved);
                return record with { Members = members };
            },
            cancellationToken);

    public Task<bool> MoveItemAsync(string id, string itemId, int delta, CancellationToken cancellationToken = default)
        => UpdateAsync(
            id,
            record =>
            {
                var order = record.Members.Select(member => member.ItemId).Distinct(StringComparer.Ordinal).ToList();
                var at = order.IndexOf(itemId);
                var to = at + delta;
                if (at < 0 || delta == 0 || to < 0 || to >= order.Count)
                {
                    return record;
                }

                // 動かす商品の行だけを抜き、行き先の欄の最初の行の直前（無ければ末尾）へ固めて入れる。
                // 記録の全部を商品ごとに並べ直すと、ほかの商品の間に手で挟んだ並び（記録の順で送る人の物）まで消える
                var moving = record.Members.Where(member => string.Equals(member.ItemId, itemId, StringComparison.Ordinal)).ToList();
                var rest = record.Members.Where(member => !string.Equals(member.ItemId, itemId, StringComparison.Ordinal)).ToList();
                order.RemoveAt(at);
                var insertAt = to < order.Count
                    ? rest.FindIndex(member => string.Equals(member.ItemId, order[to], StringComparison.Ordinal))
                    : rest.Count;
                rest.InsertRange(insertAt, moving);
                return record with { Members = rest };
            },
            cancellationToken);

    public Task<bool> MoveMemberInItemAsync(string id, ModificationMember member, int delta, CancellationToken cancellationToken = default)
        => UpdateAsync(
            id,
            record =>
            {
                var members = record.Members.ToList();
                var index = members.FindIndex(entry => IsSame(entry, member));
                if (index < 0)
                {
                    return record;
                }

                // 同じ商品の行の位置だけを見て、相手の行と場所を入れ替える。抜いて差すと、間にあるほかの商品の行が前後にずれ、
                // 欄の順（商品が記録に初めて出る順）が変わり得る
                var same = Enumerable.Range(0, members.Count)
                    .Where(position => string.Equals(members[position].ItemId, member.ItemId, StringComparison.Ordinal))
                    .ToList();
                var at = same.IndexOf(index);
                var to = at + delta;
                if (delta == 0 || to < 0 || to >= same.Count)
                {
                    return record;
                }

                (members[index], members[same[to]]) = (members[same[to]], members[index]);
                return record with { Members = members };
            },
            cancellationToken);

    public async Task<bool> ReplaceMemberAsync(
        string id,
        ModificationMember member,
        IReadOnlyList<ModificationMember> members,
        CancellationToken cancellationToken = default)
    {
        if (members.Count == 0)
        {
            return false;
        }

        var replaced = false;
        var saved = await UpdateRecordingVpmAsync(
            id,
            record =>
            {
                var index = record.Members.ToList().FindIndex(entry => IsSame(entry, member));
                if (index < 0)
                {
                    return record;
                }

                var current = record.Members[index];

                // 決めた後に外された行は置き換えない。置き換えると外した印の無い行になり、外した物が戻った（点検40：外す操作と送る準備が重なったとき）
                if (current.HasFile || current.Detached
                    || members.Any(member => !string.Equals(member.ItemId, current.ItemId, StringComparison.Ordinal)))
                {
                    return record;
                }

                // 足した日時は元の行のまま（いつから使っていたかは変わらない）。並びが導入の順なので、同じ位置に入れる
                var list = record.Members.ToList();
                list.RemoveAt(index);
                list.InsertRange(index, members.Select(member => member with { AddedAt = current.AddedAt }));
                replaced = true;
                return record with { Members = list };
            },
            cancellationToken);

        return saved && replaced;
    }

    public async Task<MemberFilesChange> ChangeMemberFilesAsync(
        string id,
        ModificationMember member,
        IReadOnlyList<ModificationMemberFile> files,
        CancellationToken cancellationToken = default)
    {
        var outcome = MemberFilesChange.RowMissing;
        var saved = await UpdateRecordingVpmAsync(
            id,
            record =>
            {
                // 錠の中で今の値に当てる。画面が読んだ後にほかで消された・選び直された行は、見つからないので書かない
                var index = record.Members.ToList().FindIndex(entry => IsSame(entry, member));
                if (index < 0)
                {
                    outcome = MemberFilesChange.RowMissing;
                    return record;
                }

                var current = record.Members[index];

                // ファイル以外の欄（足した日時・外した印・確認した日時）は元の行から写す。同じ物を2回選んでも1行にまとめる
                var chosen = files
                    .Distinct()
                    .Select(file => current with { FileHash = file.FileHash, Package = file.Package, VariationId = file.VariationId })
                    .ToList();
                if (chosen.Count == 0)
                {
                    chosen.Add(current with { FileHash = null, Package = null, VariationId = null });
                }

                var others = record.Members.Where((_, position) => position != index).ToList();
                if (chosen.Any(row => others.Any(other => IsSame(other, row))))
                {
                    outcome = MemberFilesChange.Collides;
                    return record;
                }

                var list = record.Members.ToList();
                list.RemoveAt(index);
                list.InsertRange(index, chosen);
                outcome = MemberFilesChange.Changed;
                return record with { Members = list };
            },
            cancellationToken);

        return saved ? outcome : MemberFilesChange.ModificationMissing;
    }

    // ---- 画像 ----

    public async Task<string?> AddImageAsync(
        string id,
        byte[] bytes,
        CancellationToken cancellationToken = default)
    {
        if (_images is null || !_store.Modifications.Exists(id))
        {
            return null;
        }

        var fileName = await _images.SaveModificationImageAsync(id, bytes, cancellationToken);
        if (fileName is null)
        {
            return null;
        }

        await UpdateAsync(
            id,
            record => record.Images.Any(image =>
                    string.Equals(image.FileName, fileName, StringComparison.OrdinalIgnoreCase))

                // 同じ絵を2回落としても1枚にまとまる（名前が中身のハッシュ）。記録も増やさない
                ? record
                : record with
                {
                    Images = [.. record.Images, new ModificationImage
                    {
                        FileName = fileName,
                        AddedAt = DateTimeOffset.Now,
                    }],
                },
            cancellationToken);

        return fileName;
    }

    public async Task<bool> RemoveImageAsync(
        string id,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        // **記録に無いファイル名を渡されたら消さない**（ユーザ判断 2026-09-21・X7）。
        // 「対象が無い」と「変えなかった」を区別しない作りが消す操作にも効いていて、
        // 記録に無い名前でも「消した」と答えてディスクのファイルを消していた
        var name = Path.GetFileName(fileName);
        var held = false;

        var removed = await _store.Modifications.UpdateAsync(
            id,
            record =>
            {
                held = record.Images.Any(image => string.Equals(image.FileName, name, StringComparison.OrdinalIgnoreCase));
                return held
                    ? record with
                    {
                        Images = [.. record.Images
                            .Where(image => !string.Equals(image.FileName, name, StringComparison.OrdinalIgnoreCase))],
                        UpdatedAt = DateTimeOffset.Now,
                    }
                    : record;
            },
            cancellationToken);

        if (removed && held)
        {
            if (_images is not null)
            {
                await _images.DeleteModificationImageAsync(id, name, cancellationToken);
            }
        }

        return removed && held;
    }

    public Task<bool> MoveImageAsync(
        string id,
        string fileName,
        int delta,
        CancellationToken cancellationToken = default)
        => UpdateAsync(
            id,
            record =>
            {
                var images = record.Images.ToList();
                var index = images.FindIndex(image =>
                    string.Equals(image.FileName, Path.GetFileName(fileName), StringComparison.OrdinalIgnoreCase));

                var to = index + delta;
                if (index < 0 || to < 0 || to >= images.Count)
                {
                    return record;
                }

                var moved = images[index];
                images.RemoveAt(index);
                images.Insert(to, moved);
                return record with { Images = images };
            },
            cancellationToken);

    // ---- 逆引き ----

    public async Task<IReadOnlyList<ModificationRecord>> LoadUsingItemAsync(
        string itemId,
        CancellationToken cancellationToken = default)
    {
        var all = await _store.Modifications.LoadAllAsync(cancellationToken);
        return all.Modifications
            .Where(record => record.UsedMembers.Any(member =>
                string.Equals(member.ItemId, itemId, StringComparison.Ordinal)))
            .ToList();
    }

    public async Task<IReadOnlyList<ModificationRecord>> LoadForProjectAsync(
        string projectPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(projectPath))
        {
            return [];
        }

        var all = await _store.Modifications.LoadAllAsync(cancellationToken);
        return all.Modifications
            .Where(record => record.UnityProject is { } path && SamePath(path, projectPath))
            .ToList();
    }

    /// <summary>
    /// 同じプロジェクトを指しているか。
    ///
    /// Windowsのパスは大文字小文字を区別せず、末尾の区切りも揺れる。Unity の <c>Application.dataPath</c> は <c>/</c> 区切りで返す。
    /// 素の文字列比較だと、同じプロジェクトを別物と見て取り逃す。綴りの揃え方は検索の条件・API と同じ <see cref="UnityProjectPath.Normalize"/>
    /// （前は末尾の区切りだけを落としていて、<c>/</c> と <c>\</c> の違いで検索とずれた）。空は何とも同じでない。
    /// </summary>
    public static bool SamePath(string? a, string? b)
        => UnityProjectPath.Normalize(a) is { } left && UnityProjectPath.Normalize(b) is { } right
        && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 1件を読んで、書き換えて、書き戻す。
    ///
    /// **<c>UpdatedAt</c> は必ず動かす。**触った跡が残らないと、
    /// あとで「最近いじった改変」が分からない。
    ///
    /// 書き換えが何もしなかった場合（範囲外の位置を指した等）も true を返す。
    /// 「対象が無い」と「動かせなかった」を呼ぶ側で区別する必要が無い。
    /// </summary>
    private Task<bool> UpdateAsync(
        string id,
        Func<ModificationRecord, ModificationRecord> update,
        CancellationToken cancellationToken)
        => _store.Modifications.UpdateAsync(
            id,
            record => update(record) with { UpdatedAt = DateTimeOffset.Now },
            cancellationToken);

    /// <summary>
    /// 使ったものを記録する書き込み（足す・送る時の記録・選び直す）。使ったものが変わったら、紐付けたプロジェクトの VPM をその改変に控える
    /// （ユーザ判断 2026-11-12。<c>docs/spec/unity-vpm.md</c>「改変に控える」）。
    ///
    /// VPM は**錠の外で先に読む**：外れたドライブのプロジェクトを読む間、同じ改変のほかの書き込みを待たせないため。
    /// 錠の中では、紐付け先が読んだ場所のままのときだけ控える（読んでいる間に紐付け直されたら、別のプロジェクトの姿になる）。
    /// 履歴（<see cref="VpmHistories"/>）から引かずにその場で読むのは、履歴の日時が「Chmonos が次に調べて気付いた時」で、
    /// 版を入れ替えてから次に調べるまでの間に記録すると前の版を返すから。
    /// </summary>
    private async Task<bool> UpdateRecordingVpmAsync(
        string id,
        Func<ModificationRecord, ModificationRecord> update,
        CancellationToken cancellationToken)
    {
        var (project, packages) = await ReadVpmAsync(id, cancellationToken);
        return await UpdateAsync(
            id,
            record =>
            {
                var updated = update(record);
                if (packages is null || !SamePath(record.UnityProject, project) || updated.Members.SequenceEqual(record.Members))
                {
                    return updated;
                }

                return WithVpm(updated, packages, DateTimeOffset.Now);
            },
            cancellationToken);
    }

    /// <summary>
    /// 写しを末尾に足す。最後の写しと同じ中身なら足さない（同じ姿が記録の数だけ並ぶと、変わった所が読めない）。
    /// 前の写しと比べるのは最後の1つだけ：A→B→A と戻したのも、戻した事として残す。
    /// </summary>
    internal static ModificationRecord WithVpm(ModificationRecord record, IReadOnlyList<ModificationVpmPackage> packages, DateTimeOffset at)
    {
        var snapshots = record.RecordedVpm;
        if (snapshots.Count > 0 && snapshots[^1].SameContent(packages))
        {
            return record;
        }

        return record with { VpmSnapshots = [.. snapshots, new ModificationVpmSnapshot { At = at, Packages = [.. packages] }] };
    }

    /// <summary>
    /// 改変の紐付け先と、その今の VPM。紐付けていなければ両方 null。
    /// その場で読めなければ（ドライブが外れた・VCC が書いている最中）調べた控えの <c>vpm</c>、それも無ければ控えない（null）。
    /// 読めた分だけで控えないのは、欠けた姿を「その時の VPM」と残すと、後で比べた時に外した物と取り違えるから。
    /// </summary>
    private async Task<(string? Project, IReadOnlyList<ModificationVpmPackage>? Packages)> ReadVpmAsync(string id, CancellationToken cancellationToken)
    {
        if (await _store.Modifications.LoadAsync(id, cancellationToken) is not { UnityProject: { Length: > 0 } project })
        {
            return (null, null);
        }

        var packages = await Task.Run(
            // 控えは揃えた綴りの場所で書かれる（見張り・検索の条件）ので、紐付けの綴り（「/」区切り・末尾の区切り）のままでは引けない
            () => VpmPackages.TryRead(project) ?? new UnityScanStore(_store.Paths).Load(UnityProjectPath.Normalize(project) ?? project)?.Vpm,
            cancellationToken);
        return (project, packages?
            .Select(package => new ModificationVpmPackage(package.Name, package.DisplayName, package.Version))
            .OrderBy(package => package.Name, StringComparer.OrdinalIgnoreCase)
            .ToList());
    }

    /// <summary>
    /// アバターを登録簿に入れる。既にあれば何もしない。
    ///
    /// **判定の結果は書かない。**ここで入れるのは「人が改変を作った」という事実で、
    /// 検出が決める <c>AvatarOverride</c> や <c>Category</c> には触らない。
    /// 名前は商品から引ければ入れる（引けなければ検出か手入力で後から埋まる）。
    /// </summary>
    private async Task EnsureInRegistryAsync(string avatarItemId, CancellationToken cancellationToken)
    {
        if (_store.Avatars.Load().Entries.Any(entry =>
                string.Equals(entry.ItemId, avatarItemId, StringComparison.Ordinal)))
        {
            return;
        }

        var item = await _store.Items.LoadAsync(avatarItemId, cancellationToken);

        // 検出や名前の保存と同じファイルを書くので、錠を掛けて最新に足す（U15）
        await _store.Avatars.UpdateAsync(
            registry => registry.Entries.Any(entry =>
                    string.Equals(entry.ItemId, avatarItemId, StringComparison.Ordinal))
                ? registry
                : new AvatarRegistry
                {
                    DetectedAt = registry.DetectedAt,
                    DetectionRevision = registry.DetectionRevision,
                    Entries = registry.Entries
                        .Append(new AvatarRegistryEntry
                        {
                            ItemId = avatarItemId,
                            BoothName = item?.Booth.Name,
                            Category = item?.Booth.Category?.Name,
                        })
                        .OrderBy(entry => entry.ItemId, StringComparer.Ordinal)
                        .ToList(),
                    BaseGroups = registry.BaseGroups,
                },
            cancellationToken);
    }
}

using Chmonos.Core.Models;

namespace Chmonos.Core.Services;

/// <summary>
/// 改変のアバターを変えた結果（<see cref="IModificationService.ChangeAvatarAsync"/>）。
/// <c>From</c> は錠の中で読んだ変える前のアバター。保存した検索の「前のアバターの下の改変」を移すのに使う
/// （画面が持つ写しのアバターで決めると、開いた後に別の所で変えられていたときに取り違える）。
/// <c>From</c> が <see cref="ModificationRecord.AvatarItemId"/> と同じなら、何も書いていない
/// </summary>
public sealed record ModificationAvatarChange(ModificationRecord Record, string From)
{
    public bool Changed => !string.Equals(From, Record.AvatarItemId, StringComparison.Ordinal);
}

/// <summary>改変のアバターの変更で、保存した検索まで含めてどこまで書けたか（<see cref="Commands.CommandResult.ModificationAvatarChanged"/>）。</summary>
public sealed record ModificationAvatarChangeResult
{
    public required ModificationRecord Record { get; init; }

    /// <summary>変える前のアバター。</summary>
    public required string From { get; init; }

    /// <summary>条件を書き換えた保存した検索の数。</summary>
    public required int SavedSearches { get; init; }

    /// <summary>保存した検索を書けなかったか（改変は書けている。書けた分は戻さない）。</summary>
    public required bool SavedSearchesFailed { get; init; }
}

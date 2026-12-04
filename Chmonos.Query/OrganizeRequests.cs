namespace Chmonos.Query;

// 2026-12-04 に足した書き込みの要求（改変の名前・複製・削除・写真、タグと属性の整理、保存した検索。docs/spec/local-api-organize.md）

/// <summary>書き込みの要求：改変を複製する。名前を省くと「〇〇のコピー」、アバターを省くと複製元と同じアバター。</summary>
public sealed record ModificationDuplicateRequest(string? Name, string? AvatarId);

/// <summary>書き込みの要求：改変の写真を外す（ファイル名を1つ以上。外した写真は消え、元に戻せない）。</summary>
public sealed record ModificationImagesRemoveRequest(IReadOnlyList<string> Names);

/// <summary>書き込みの要求：改変の写真を動かす（<paramref name="Delta"/> は前へ負・後ろへ正の数）。</summary>
public sealed record ModificationImageMoveRequest(string Name, int Delta);

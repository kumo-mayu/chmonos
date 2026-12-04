using System.Text.Json;
using Chmonos.Query.Search;

namespace Chmonos.Query;

// 保存した検索の書き込みの要求（2026-12-04。docs/spec/local-api-saved-searches.md）

/// <summary>書き込みの要求：保存した検索を足す（末尾。同じ名前があれば 409）。</summary>
/// <param name="Name">名前（前後の空白は落とす。大文字と小文字は同じ名前）。</param>
/// <param name="Folder">入れるフォルダ（省く・空ならフォルダの外）。</param>
/// <param name="Search">検索の中身。<c>GET /v1/saved-searches</c> の <c>search</c> と同じ形（保存の形に戻せない式は 400）。省くと何も絞らない。</param>
/// <param name="View">呼び出した時の形（<c>card</c>・<c>list</c>）。省くと含めない（呼び出しても今の形のまま）。</param>
/// <param name="Sort">
/// 受けない（null 以外は 400）。表示順の名前は画面の言い方で、外との約束にしていない。読む口の1件をそのまま送り返した時に、黙って落とさず断るために置く。
/// 足した物は表示順を含めない（呼び出しても今の表示順のまま）
/// </param>
public sealed record SavedSearchAddRequest(string? Name, string? Folder, SavedSearchQuery? Search, string? View, JsonElement? Sort);

/// <summary>書き込みの要求：保存した検索の名前を変える（ほかの保存した検索の条件の中の名前も付いていく。今ある名前を指すと 409）。</summary>
public sealed record SavedSearchRenameRequest(string? Name, string? NewName);

/// <summary>書き込みの要求：保存した検索をフォルダへ移す（<paramref name="Folder"/> が null か空ならフォルダの外へ）。</summary>
public sealed record SavedSearchFolderRequest(string? Name, string? Folder);

/// <summary>書き込みの要求：名前の並び（並べ替え・消す）。</summary>
public sealed record SavedSearchNamesRequest(IReadOnlyList<string>? Names);

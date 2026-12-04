using Chmonos.Query;

namespace Chmonos.Api;

/// <summary>
/// 今まで API が出していなかった内部の情報を読む道（2026-11-27 に出すと決めた物。docs/spec/local-api-internal.md「出す物を決めた」）。
/// どれも読むだけで、読む許しはどのトークンにもある。答えは写しから組み、写しは1回の問い合わせで1回だけ取る。
/// </summary>
internal static partial class ApiEndpoints
{
    private static void MapInternal(WebApplication app)
    {
        var json = QueryJson.Context;

        app.MapGet("/v1/recent", (ApiState state, string? cursor, int? limit) =>
            ApiHost.Json(RecentList.Page(state.Snapshot, cursor, limit), json.RecentPage))
            .Answers<RecentPage>("「最近」の足跡（商品ごとの取り込んだ・使った・開いた日時。商品 ID の順・cursor で続き）");

        app.MapGet("/v1/folders", (ApiState state, string? cursor, int? limit) =>
            ApiHost.Json(FolderList.Page(state.Snapshot, cursor, limit), json.FolderPage))
            .Answers<FolderPage>("商品として登録したフォルダ（全部の商品から。場所の順・state は取り込みが見た present／missing・cursor で続き）");

        app.MapGet("/v1/excluded", (ApiState state, string? cursor, int? limit) =>
            ApiHost.Json(ExcludedList.Page(state.Snapshot, cursor, limit), json.ExcludedPage))
            .Answers<ExcludedPage>("管理から外したファイル（ハッシュ・場所の全部・日時・理由。外した日時の新しい順・cursor で続き。戻すのは画面で）");

        app.MapGet("/v1/unresolved", (ApiState state, string? cursor, int? limit) =>
            ApiHost.Json(state.UnresolvedList.Page(state.Snapshot, cursor, limit), json.UnresolvedPage))
            .Answers<UnresolvedPage>("商品が決まっていないファイル（場所・大きさ・推定の候補 ID・BOOTH に無かった記録。場所の順・cursor で続き。自動検索の控えは /v1/unresolved/candidates?hash=。決めるのは画面で）");

        app.MapGet("/v1/conversion-pairs", (ApiState state, string? cursor, int? limit) =>
            ApiHost.Json(ConversionPairList.Page(state.Snapshot, cursor, limit), json.ConversionPairPage))
            .Answers<ConversionPairPage>("人が足した変換の組（元→先の1方向。端はアバターの avatarId か共通素体の baseName。ツールの名前・メモつき。足した順・cursor で続き。足す・外すのは画面で）");

        app.MapGet("/v1/saved-searches", (ApiState state, string? cursor, int? limit) =>
            ApiHost.Json(SavedSearchApiList.Page(state.Snapshot, cursor, limit, state.Clock()), json.SavedSearchPage))
            .Answers<SavedSearchPage>("保存した検索（名前・フォルダ・要約・含める物。search は POST /v1/search の本文にそのまま入れられる式。書けなかった条件は unconverted。人が決めた並び・cursor で続き。足す・名前の変更・フォルダ・並べ替え・消すは同じ道の下〔種類 savedSearches〕。上書きは画面で）");
    }
}

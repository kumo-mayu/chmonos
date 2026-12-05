using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Chmonos.Core.Models;

namespace Chmonos.Core.Storage;

/// <summary>
/// 外のソフトの情報のうち、メモリに持つ物（docs/spec/local-api-extensions-search.md「メモリに持つ欄」）。
/// 宣言で <c>search: true</c> を付けた欄は、商品に付けた値を型付きで持つ（検索の条件と件数に使う）。
/// <c>editable</c> の欄は、値そのものは持たず「値がある商品」の集まりだけを持つ（条件「編集状況」の材料・spec「編集状況」）。
/// 持つのは今の宣言の欄だけ（宣言から外して隠した欄・値ごと消している途中の欄は無い物と数える）。メモ欄と表は持たない。
///
/// 直すのは置き場（<see cref="ExtensionRepository"/>）の錠の中だけで、書いたファイルと同じ順に直る。
/// 読む側（画面の数え直し・API）は錠を取らず、<see cref="Current"/> を1回取って使う：中は変えない作りなので、
/// 数え直し1回の途中で値が半分だけ新しくなる事が無い。
/// </summary>
public sealed class ExtensionSearchIndex
{
    private readonly object _sync = new();

    // 欄を入れ直すたびに増やす。読み込みの終わりに「始めた時と同じ欄か」を見る（付け外しを続けた時、古い読み込みで読み終えた事にしない）
    private long _generation;

    private volatile ExtensionSearchView _current = ExtensionSearchView.Empty;

    /// <summary>今の中身（変えない作り）。</summary>
    public ExtensionSearchView Current => _current;

    /// <summary>読み込みを始めたか（始める前の書き込みは、読み込みが拾うので覚えない）。</summary>
    internal bool Started { get; private set; }

    /// <summary>
    /// 欄の姿が変わった（起動の読み込み・<c>search</c> を付けた時の読み込みを読み終えた・宣言を書き換えた）。受け手は数え直す。重い処理をしない。
    /// 値1つの書き込みでは流さない（<see cref="ExtensionRepository.ValuesChanged"/> が知らせる）
    /// </summary>
    public event Action? Loaded;

    /// <summary>メモリに持つ欄か。表は検索も人の入力も持たない（宣言で断っている）が、念のため外す。</summary>
    public static bool Holds(ExtensionField field)
        => field.Type != ExtensionFieldTypes.Table && (field.Search == true || field.Editable == true);

    internal void MarkStarted()
    {
        lock (_sync)
        {
            Started = true;
        }
    }

    /// <summary>
    /// 宣言が変わった（錠の中で呼ぶ）。前と同じ欄（型・search・editable が同じ）は値を残し、新しく持つ欄は空で入れて返す
    /// （呼び手が読み込む）。持たなくなった欄は捨てる。
    /// </summary>
    internal IReadOnlyList<(string Key, long Generation)> ApplySchema(string ns, ExtensionSchemaFile? schema)
    {
        lock (_sync)
        {
            if (!Started)
            {
                return [];
            }

            var view = _current;
            var old = view.Namespaces.GetValueOrDefault(ns);
            var deleting = (schema?.Deleting ?? []).Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);
            var fields = ImmutableDictionary.CreateBuilder<string, ExtensionSearchField>(StringComparer.Ordinal);
            var added = new List<(string, long)>();
            var order = 0;
            foreach (var field in schema?.Fields ?? [])
            {
                // 宣言の順（画面のメニューの並び）。前と同じ欄も毎回入れ直す（並べ替え・途中への追加で崩れないように。世代は順番に使えない）
                order++;
                if (!Holds(field) || deleting.Contains(field.Key))
                {
                    continue;
                }

                if (old is not null && old.TryGetValue(field.Key, out var existing)
                    && existing.Field.Type == field.Type && existing.Field.Search == field.Search && existing.Field.Editable == field.Editable)
                {
                    // 表示名・選択肢・目盛りだけの変更は値の意味を変えない（spec「宣言を変えた時」）ので読み直さない
                    fields[field.Key] = existing with { Field = field, Order = order };
                    continue;
                }

                var entry = ExtensionSearchField.Create(field, ++_generation) with { Order = order };
                fields[field.Key] = entry;
                added.Add((field.Key, entry.Generation));
            }

            Publish(view, ns, fields.ToImmutable());

            // 画面の「条件を追加」に「ソフトの名前：欄の名前」と出す。宣言の表示名（商品ページの節の見出しと同じ）、無ければソフトの名前
            var label = schema is null ? null : schema.Label.Trim().Length > 0 ? schema.Label.Trim() : schema.Software.Trim();
            _current = _current with
            {
                Labels = string.IsNullOrEmpty(label) || !_current.Namespaces.ContainsKey(ns) ? _current.Labels.Remove(ns) : _current.Labels.SetItem(ns, label),
            };
            return added;
        }
    }

    /// <summary>
    /// 商品1つの値が変わった（錠の中で呼ぶ）。<paramref name="file"/> が null なら値が無い。
    /// <paramref name="ticks"/> は値のファイルを書いた時（UTC の Ticks）で、URL の候補の「最近使った順」に使う。読み込みは列挙した日時、書き込みは今
    /// </summary>
    internal void ApplyValues(string ns, string itemId, ExtensionValueFile? file, long? ticks = null)
    {
        var when = ticks ?? DateTime.UtcNow.Ticks;
        lock (_sync)
        {
            var view = _current;
            if (view.Namespaces.GetValueOrDefault(ns) is not { Count: > 0 } fields)
            {
                return;
            }

            var updated = fields;
            foreach (var (key, entry) in fields)
            {
                JsonElement? value = file is not null && file.Values.TryGetValue(key, out var raw) ? raw : null;
                var next = entry.With(itemId, value, when);
                if (!ReferenceEquals(next, entry))
                {
                    updated = updated.SetItem(key, next);
                }
            }

            if (!ReferenceEquals(updated, fields))
            {
                Publish(view, ns, updated);
            }
        }
    }

    /// <summary>
    /// 起動の読み込みで、控え（<see cref="ExtensionSearchCache"/>）の値をまとめて入れる（錠の中で呼ぶ）。
    /// 1件ずつ <see cref="ApplyValues"/> で入れると、2万件×欄の数だけ変えない辞書を作り直すので、欄ごとに組み立ててから1回で差し替える。
    /// 入れるのは <paramref name="fields"/> の世代のままの欄だけ（間に宣言が変わって入れ直された欄は、その欄の読み込みが読む）
    /// </summary>
    internal void ApplyCached(string ns, IReadOnlyList<(string Key, long Generation)> fields, IReadOnlyList<(string ItemId, IReadOnlyDictionary<string, JsonElement> Values, long Ticks)> items)
    {
        lock (_sync)
        {
            var view = _current;
            if (view.Namespaces.GetValueOrDefault(ns) is not { Count: > 0 } current)
            {
                return;
            }

            var updated = current;
            foreach (var (key, generation) in fields)
            {
                if (!current.TryGetValue(key, out var entry) || entry.Generation != generation)
                {
                    continue;
                }

                var values = entry.Values?.ToBuilder();
                var filled = entry.Filled?.ToBuilder();
                var urls = entry.Urls?.ToBuilder();
                foreach (var (itemId, raw, ticks) in items)
                {
                    if (urls is not null)
                    {
                        if (raw.TryGetValue(key, out var url) && ExtensionSearchField.UrlUseOf(url, ticks) is { } use)
                        {
                            urls[itemId] = use;
                        }
                        else
                        {
                            urls.Remove(itemId);
                        }
                    }

                    JsonElement? value = raw.TryGetValue(key, out var found) ? found : null;
                    if (values is not null)
                    {
                        if (value is { } element && ExtensionSearchField.Typed(entry.Field.Type, element) is { } typed)
                        {
                            values[itemId] = typed;
                        }
                        else
                        {
                            values.Remove(itemId);
                        }
                    }

                    if (filled is not null)
                    {
                        if (ExtensionSearchField.IsInput(value))
                        {
                            filled.Add(itemId);
                        }
                        else
                        {
                            filled.Remove(itemId);
                        }
                    }
                }

                updated = updated.SetItem(key, entry with { Values = values?.ToImmutable(), Filled = filled?.ToImmutable(), Urls = urls?.ToImmutable() });
            }

            Publish(view, ns, updated);
        }
    }

    /// <summary>商品が無くなった（全部の名前空間から外す。錠の中で呼ぶ）。</summary>
    internal void RemoveItem(string itemId)
    {
        foreach (var ns in _current.Namespaces.Keys)
        {
            ApplyValues(ns, itemId, null);
        }
    }

    /// <summary>名前空間の値を全部消した（宣言は残る。錠の中で呼ぶ）。</summary>
    internal void ClearValues(string ns)
    {
        lock (_sync)
        {
            var view = _current;
            if (view.Namespaces.GetValueOrDefault(ns) is not { Count: > 0 } fields)
            {
                return;
            }

            Publish(view, ns, fields.ToImmutableDictionary(pair => pair.Key, pair => pair.Value.Cleared(), StringComparer.Ordinal));
        }
    }

    /// <summary>
    /// 読み込みを終えた欄に印を付ける（錠の中で呼ぶ）。途中で入れ直された欄（世代が違う）は、その欄の読み込みが付ける。
    /// 知らせ（<see cref="Loaded"/>）は流さない：呼び手が置き場の錠を放してから <see cref="RaiseLoaded"/> で流す（受け手が置き場を読んでも待ち合わない。ValuesChanged と同じ）
    /// </summary>
    internal void MarkLoaded(string ns, IReadOnlyList<(string Key, long Generation)> loaded)
    {
        lock (_sync)
        {
            var view = _current;
            if (view.Namespaces.GetValueOrDefault(ns) is not { } fields)
            {
                return;
            }

            var updated = fields;
            foreach (var (key, generation) in loaded)
            {
                if (fields.TryGetValue(key, out var entry) && entry.Generation == generation && !entry.IsLoaded)
                {
                    updated = updated.SetItem(key, entry with { IsLoaded = true });
                }
            }

            Publish(view, ns, updated);
        }
    }

    /// <summary>
    /// 名前空間の値の読み込みが途中で失敗した欄に印を付ける（錠の中で呼ぶ）。起動の読み込み全体は続くので <see cref="ExtensionSearchView.HasFailed"/> は付かず、
    /// 印が無いと、その欄の条件は「読み込み中」のままになる。途中で入れ直された欄（世代が違う）は、その欄の読み込みに任せる
    /// </summary>
    internal void MarkFieldsFailed(string ns, IReadOnlyList<(string Key, long Generation)> failed)
    {
        lock (_sync)
        {
            var view = _current;
            if (view.Namespaces.GetValueOrDefault(ns) is not { } fields)
            {
                return;
            }

            var updated = fields;
            foreach (var (key, generation) in failed)
            {
                if (fields.TryGetValue(key, out var entry) && entry.Generation == generation && !entry.IsLoaded)
                {
                    updated = updated.SetItem(key, entry with { IsFailed = true });
                }
            }

            Publish(view, ns, updated);
        }
    }

    /// <summary>欄の姿が変わった事を知らせる（置き場の錠の外で呼ぶ）。</summary>
    internal void RaiseLoaded() => Loaded?.Invoke();

    /// <summary>起動の読み込みで、宣言を全部入れ終えた（これより後に無い欄は「欄が無い」）。</summary>
    internal void MarkSchemasRead()
    {
        lock (_sync)
        {
            _current = _current with { IsReady = true };
        }

        Loaded?.Invoke();
    }

    /// <summary>
    /// 起動の読み込みが途中で失敗した。読み終えていない欄は読み直さない（起動し直せば読む）ので、画面が「読み込み中」と言い続けないよう印を付けて知らせる
    /// </summary>
    internal void MarkFailed()
    {
        lock (_sync)
        {
            _current = _current with { HasFailed = true };
        }

        Loaded?.Invoke();
    }

    private void Publish(ExtensionSearchView view, string ns, ImmutableDictionary<string, ExtensionSearchField> fields)
        => _current = view with
        {
            Namespaces = fields.Count == 0 ? view.Namespaces.Remove(ns) : view.Namespaces.SetItem(ns, fields),
        };
}

/// <summary>
/// メモリに持つ物の、ある時点の姿（変えない）。条件はこれを材料（<c>SearchModuleContext.Extensions</c>）から受けて照らす。
/// </summary>
public sealed record ExtensionSearchView
{
    /// <summary>まだ何も読んでいない姿（どの欄も読み終えていない）。</summary>
    public static ExtensionSearchView Empty { get; } = new();

    /// <summary>宣言を全部読み終えたか。前は、宣言に無い欄と、まだ読んでいない欄の区別が付かない。</summary>
    public bool IsReady { get; init; }

    /// <summary>起動の読み込みが失敗したか（読み終えていない欄は、起動し直すまで読み終えない）。</summary>
    public bool HasFailed { get; init; }

    /// <summary>名前空間 → 画面に出すソフトの名前（宣言の表示名、無ければソフトの名前）。持つ欄の無い名前空間は持たない。</summary>
    public ImmutableDictionary<string, string> Labels { get; init; } = ImmutableDictionary.Create<string, string>(StringComparer.Ordinal);

    /// <summary>名前空間 → 欄の名前 → 持つ物。</summary>
    public ImmutableDictionary<string, ImmutableDictionary<string, ExtensionSearchField>> Namespaces { get; init; }
        = ImmutableDictionary.Create<string, ImmutableDictionary<string, ExtensionSearchField>>(StringComparer.Ordinal);

    /// <summary>欄（メモリに持たない欄・無い欄は null）。</summary>
    public ExtensionSearchField? Field(string ns, string key)
        => Namespaces.TryGetValue(ns, out var fields) && fields.TryGetValue(key, out var field) ? field : null;
}

/// <summary>
/// メモリに持つ欄1つ。<see cref="Values"/> は <c>search</c> の欄だけ（商品 ID → 型付きの値：数は double・真偽は bool・日付は DateOnly・
/// 文字と URL と選択肢は string・文字の一覧と avatarList は string の配列）。<see cref="Filled"/> は <c>editable</c> の欄だけ。
/// </summary>
/// <param name="IsLoaded">値を読み終えたか。読み終えるまでは、どの商品の値も分からない（無いとは言えない）。</param>
public sealed record ExtensionSearchField(
    ExtensionField Field,
    long Generation,
    bool IsLoaded,
    ImmutableDictionary<string, object>? Values,
    ImmutableHashSet<string>? Filled)
{
    /// <summary>宣言の中の順（1から）。画面のメニューを宣言の順に並べる（ソフトが並べた順が、そのソフトの画面の順と同じになる）。</summary>
    public int Order { get; init; }

    /// <summary>
    /// 値の読み込みが途中で失敗し、読み終えないままの欄か（起動し直すか、<c>search</c> を付け直すまで読まない）。
    /// 起動の読み込み全体の失敗（<see cref="ExtensionSearchView.HasFailed"/>）と違い、名前空間1つの失敗だけを表す
    /// </summary>
    public bool IsFailed { get; init; }

    /// <summary>
    /// URL の欄の値（商品 ID → URL と書いた時）。編集画面の欄と、検索の条件の「を含む」の欄の候補の材料
    /// （docs/spec/local-api-extensions-api.md「URL の型」の候補）。<see cref="Values"/> と別に持つ：
    /// <see cref="Values"/> が null でない事は「検索できる欄」の印に使われている（条件の部品）ので、形を変えない
    /// </summary>
    public ImmutableDictionary<string, ExtensionUrlUse>? Urls { get; init; }

    /// <summary>
    /// URL の候補を持つ欄か（人が直せるか検索できる URL の欄。検索できるだけの欄も、検索の条件の「を含む」の欄に候補を出す。ユーザ判断 2026-12-05 案A）。
    /// 起動の読み込みの控えは <see cref="ExtensionSearchIndex.Holds"/> の欄の生の値を全部書き、候補はそこから組み直すので、控えの版は上げずに済む
    /// </summary>
    public static bool HoldsUrls(ExtensionField field)
        => field.Type == ExtensionFieldTypes.Url && (field.Editable == true || field.Search == true);

    internal static ExtensionSearchField Create(ExtensionField field, long generation) => new(
        field,
        generation,
        false,
        field.Search == true ? ImmutableDictionary.Create<string, object>(StringComparer.Ordinal) : null,
        field.Editable == true ? ImmutableHashSet.Create<string>(StringComparer.Ordinal) : null)
    {
        Urls = HoldsUrls(field) ? ImmutableDictionary.Create<string, ExtensionUrlUse>(StringComparer.Ordinal) : null,
    };

    /// <summary>URL の候補にする値（空でない文字だけ。前後の空白は落とす）。</summary>
    internal static ExtensionUrlUse? UrlUseOf(JsonElement value, long ticks)
        => value.ValueKind == JsonValueKind.String && value.GetString()?.Trim() is { Length: > 0 } url ? new ExtensionUrlUse(url, ticks) : null;

    /// <summary>その商品の値（無い・持たない欄は false）。</summary>
    public bool TryGetValue(string itemId, out object value)
    {
        if (Values is not null && Values.TryGetValue(itemId, out var found))
        {
            value = found;
            return true;
        }

        value = null!;
        return false;
    }

    /// <summary>
    /// 人が入れたか（<c>editable</c> の欄だけ）。未入力は「値が無い・空の一覧」で、真偽の「いいえ」と数の 0 は入力済み（spec「編集状況」）。
    /// </summary>
    public bool IsFilled(string itemId) => Filled?.Contains(itemId) == true;

    internal ExtensionSearchField With(string itemId, JsonElement? raw, long ticks)
    {
        var typed = raw is { } element ? Typed(Field.Type, element) : null;
        var values = Values is null ? null : typed is null ? Values.Remove(itemId) : Values.SetItem(itemId, typed);
        var filled = Filled is null ? null : IsInput(raw) ? Filled.Add(itemId) : Filled.Remove(itemId);
        var urls = Urls;
        if (urls is not null)
        {
            // 同じ URL のままなら書いた時を動かさない（同じ商品のほかの欄を書いただけで「最近使った」にしない）
            var use = raw is { } url ? UrlUseOf(url, ticks) : null;
            urls = use is null ? urls.Remove(itemId)
                : urls.TryGetValue(itemId, out var old) && old.Url == use.Value.Url ? urls
                : urls.SetItem(itemId, use.Value);
        }

        return ReferenceEquals(values, Values) && ReferenceEquals(filled, Filled) && ReferenceEquals(urls, Urls)
            ? this
            : this with { Values = values, Filled = filled, Urls = urls };
    }

    internal ExtensionSearchField Cleared() => this with { Values = Values?.Clear(), Filled = Filled?.Clear(), Urls = Urls?.Clear() };

    internal static bool IsInput(JsonElement? raw)
        => raw is { } element
            && element.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            && !(element.ValueKind == JsonValueKind.Array && element.GetArrayLength() == 0);

    /// <summary>型どおりの値（書く口で確かめているが、手で直したファイルの合わない値は無い物と数える）。</summary>
    internal static object? Typed(string type, JsonElement value) => type switch
    {
        ExtensionFieldTypes.Number => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number) ? number : null,
        ExtensionFieldTypes.Bool => value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        },
        ExtensionFieldTypes.Date => value.ValueKind == JsonValueKind.String
            && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : null,
        ExtensionFieldTypes.Text or ExtensionFieldTypes.Url or ExtensionFieldTypes.Choice
            => value.ValueKind == JsonValueKind.String ? value.GetString() : null,
        ExtensionFieldTypes.TextList or ExtensionFieldTypes.AvatarList
            => value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(one => one.ValueKind == JsonValueKind.String)
                ? value.EnumerateArray().Select(one => one.GetString()!).ToArray()
                : null,
        _ => null,
    };
}

/// <summary>URL の欄の値1つと、それを書いた時（UTC の Ticks。値のファイルの更新日時）。</summary>
public readonly record struct ExtensionUrlUse(string Url, long Ticks);

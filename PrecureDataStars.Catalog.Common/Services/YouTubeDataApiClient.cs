using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace PrecureDataStars.Catalog.Common.Services;

/// <summary>
/// YouTube Data API v3 の薄いクライアント。配信音源（アートトラック）の取り込み・発売後の探索と、
/// 放送後のリンクの取り込み（EpisodeLinkSync の予告探し）に必要な読み取り操作だけを扱う。
/// <list type="bullet">
///   <item><see cref="GetPlaylistItemsAsync"/>：アルバムのプレイリストを全件展開する（50 件 1 ユニット）。</item>
///   <item><see cref="GetPlaylistHeadAsync"/>：プレイリストの先頭の 1 ページだけを読む（1 回 1 ユニット）。
///     チャンネルのアップロードの再生リスト（<c>UU...</c>）は新しい順に並ぶので、新着を見るのに使う。</item>
///   <item><see cref="GetVideoDetailsAsync"/>：動画の埋め込み可否・地域制限・再生時間・題・概要欄・公開時刻を取得する（50 件 1 ユニット）。
///     時間切れの要求は間を置いて 2 回まで問い合わせ直す。定期の再確認は
///     <see cref="GetVideoDetailsAllowingTimeoutAsync"/> で、それでも取れなかった分を例外にせず受け取る。</item>
///   <item><see cref="SearchVideoIdsAsync"/>：動画を検索する（1 ページ 100 ユニット）。発売後のアートトラックを探す
///     ArtTrackDetect だけが使う。</item>
/// </list>
/// <para>
/// 自動生成のアルバムプレイリスト（<c>OLAK5uy_...</c>）は Data API の検索対象に含まれず、トピックのチャンネル
/// （「Release - Topic」）のアップロードの再生リストも取れないため、プレイリスト ID は人がプレイリストページの
/// URL を貼って与える。発売後の探索は、プレイリストの代わりにアートトラックの動画そのものを
/// <c>search.list</c>（<c>type=video</c>）で探す（1 回 100 ユニットと高いので、呼ぶ回数は呼び出し側が上限で抑える）。
/// </para>
/// <para>
/// 日次クォータは既定 10,000 ユニット。本クライアントが使う 2 操作はいずれも 50 件 1 ユニットなので、
/// 全商品（400 点弱）を取り込んでも消費は十数ユニットに収まる。
/// 同じキーを使う EpisodeLinkSync の日曜の見張りは <see cref="GetPlaylistHeadAsync"/> を 5 秒おきに 3 時間呼ぶので
/// 2,160 ユニットほど使うが、合わせても既定のクォータに収まる。
/// </para>
/// </summary>
public sealed class YouTubeDataApiClient : IDisposable
{
    private const string BaseUrl = "https://www.googleapis.com/youtube/v3/";
    /// <summary>playlistItems / videos とも 1 リクエストの上限は 50 件。</summary>
    private const int PageSize = 50;
    /// <summary>
    /// <see cref="GetVideoDetailsAsync"/> で同時に送る要求の数。1 要求の往復待ちが大半なので、50 件ずつの要求を
    /// この本数まで同時に送る。消費するユニット数は送り方によらず要求の数（50 件ごとに 1）のまま。
    /// </summary>
    private const int VideoDetailsConcurrency = 8;

    /// <summary>
    /// <see cref="GetVideoDetailsAsync"/> の 1 要求が時間切れ（<see cref="HttpClient.Timeout"/>）になったときに、
    /// 問い合わせ直す前に置く間。要素の数が問い合わせ直す回数（2 回）。数百件のうち 1 要求だけが一時的に詰まることがあるため。
    /// </summary>
    private static readonly TimeSpan[] TimeoutRetryDelays = { TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15) };

    private readonly HttpClient _http;
    private readonly string _apiKey;

    /// <summary><see cref="YouTubeDataApiClient"/> の新しいインスタンスを生成する。</summary>
    /// <param name="apiKey">Google Cloud で発行した API キー（YouTube Data API v3 を有効化したもの）。</param>
    public YouTubeDataApiClient(string apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new ArgumentException("YouTube Data API のキーが設定されていません。", nameof(apiKey));

        _apiKey = apiKey;
        // 宛先の住所を 1 つずつ試し、IPv6 の経路が通っていなくても IPv4 へ移る（FallbackHttp）。
        _http = PrecureDataStars.Data.Net.FallbackHttp.CreateClient(TimeSpan.FromSeconds(30));
    }

    /// <summary>プレイリストの収録動画を並び順のまま全件取得する。 ページングは内部で処理し、position 昇順に整列して返す。 複数枚組のアルバムは YouTube 側で 1 本のプレイリストに平坦化されているため、 返る並びがそのままディスク 1 枚目から順の通し並びになる。</summary>
    /// <param name="playlistId">プレイリスト ID（<c>OLAK5uy_...</c>）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task<IReadOnlyList<YouTubePlaylistVideo>> GetPlaylistItemsAsync(
        string playlistId, CancellationToken ct = default)
    {
        var results = new List<YouTubePlaylistVideo>();
        string? pageToken = null;

        do
        {
            string url = $"{BaseUrl}playlistItems?part=snippet&maxResults={PageSize}"
                       + $"&playlistId={Uri.EscapeDataString(playlistId)}&key={Uri.EscapeDataString(_apiKey)}"
                       + (pageToken is null ? "" : $"&pageToken={Uri.EscapeDataString(pageToken)}");

            using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
            var root = doc.RootElement;
            AddPlaylistItems(root, results);

            pageToken = root.TryGetProperty("nextPageToken", out var np) ? np.GetString() : null;
        }
        while (!string.IsNullOrEmpty(pageToken));

        // position は API 側で歯抜けになることがないが、ページ跨ぎの順序を保証するため明示的に整列する。
        return results.OrderBy(v => v.Position).ToList();
    }

    /// <summary>プレイリストの先頭の 1 ページだけ（最大 <paramref name="maxResults"/> 件）を position 昇順で取得する。
    /// ページはめくらないので、消費は 1 回 1 ユニット。チャンネルのアップロードの再生リスト（<c>UU...</c>）は
    /// 新しい順に並ぶので、新着の数本を見るのに使う。</summary>
    /// <param name="playlistId">プレイリスト ID。</param>
    /// <param name="maxResults">読む件数（1〜50）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task<IReadOnlyList<YouTubePlaylistVideo>> GetPlaylistHeadAsync(
        string playlistId, int maxResults, CancellationToken ct = default)
    {
        int size = Math.Clamp(maxResults, 1, PageSize);
        string url = $"{BaseUrl}playlistItems?part=snippet&maxResults={size}"
                   + $"&playlistId={Uri.EscapeDataString(playlistId)}&key={Uri.EscapeDataString(_apiKey)}";

        using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
        var results = new List<YouTubePlaylistVideo>();
        AddPlaylistItems(doc.RootElement, results);
        return results.OrderBy(v => v.Position).ToList();
    }

    /// <summary>playlistItems の応答の 1 ページ分の <c>items</c> を <paramref name="results"/> に足す。動画 ID の無い項目は飛ばす。</summary>
    private static void AddPlaylistItems(JsonElement root, List<YouTubePlaylistVideo> results)
    {
        if (!root.TryGetProperty("items", out var items)) return;
        foreach (var item in items.EnumerateArray())
        {
            if (!item.TryGetProperty("snippet", out var sn)) continue;

            string videoId = sn.TryGetProperty("resourceId", out var res)
                && res.TryGetProperty("videoId", out var vid) ? (vid.GetString() ?? "") : "";
            if (videoId.Length == 0) continue;

            results.Add(new YouTubePlaylistVideo
            {
                Position = sn.TryGetProperty("position", out var pos) ? pos.GetInt32() : results.Count,
                VideoId = videoId,
                Title = sn.TryGetProperty("title", out var ti) ? (ti.GetString() ?? "") : ""
            });
        }
    }

    /// <summary>動画の埋め込み可否（<c>status.embeddable</c>）と再生時間（<c>contentDetails.duration</c>）を まとめて取得する。埋め込み可否は権利者が外部サイトでの再生を許可していない音源を掲載しない判定に、 再生時間はトラックとの対応付けに使う。地域制限は日本で再生できない音源を見分けるのに使う。 応答に含まれない動画 ID（削除・非公開など）は戻り値に現れない。</summary>
    /// <param name="videoIds">対象の動画 ID。50 件ずつに分割し、<see cref="VideoDetailsConcurrency"/> 本まで同時に問い合わせる。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task<IReadOnlyDictionary<string, YouTubeVideoDetail>> GetVideoDetailsAsync(
        IEnumerable<string> videoIds, CancellationToken ct = default)
        => (await GetVideoDetailsCoreAsync(videoIds, tolerateTimeout: false, ct).ConfigureAwait(false)).Details;

    /// <summary>
    /// <see cref="GetVideoDetailsAsync"/> と同じ問い合わせをし、問い合わせ直しても時間切れのままだった要求の動画 ID を、
    /// 例外にせず「確かめられなかった動画」として返す。定期の再確認が、一時的な詰まりで全体を止めないために使う。
    /// 確かめられなかった動画は <see cref="YouTubeVideoDetailsResult.Details"/> に現れないので、呼び出し側は
    /// 応答に無かった（削除・非公開の）動画と取り違えないよう <see cref="YouTubeVideoDetailsResult.UncheckedIds"/> で見分ける。
    /// </summary>
    /// <param name="videoIds">対象の動画 ID。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public Task<YouTubeVideoDetailsResult> GetVideoDetailsAllowingTimeoutAsync(
        IEnumerable<string> videoIds, CancellationToken ct = default)
        => GetVideoDetailsCoreAsync(videoIds, tolerateTimeout: true, ct);

    /// <summary>
    /// 50 件ずつに分けて <see cref="VideoDetailsConcurrency"/> 本まで同時に問い合わせ、結果を 1 つの表にまとめる。
    /// 時間切れの要求は <see cref="TimeoutRetryDelays"/> の間を置いて問い合わせ直し、それでも時間切れなら、
    /// <paramref name="tolerateTimeout"/> が true のときはその要求の動画 ID を確かめられなかった動画に回し、false のときは例外を投げる。
    /// </summary>
    private async Task<YouTubeVideoDetailsResult> GetVideoDetailsCoreAsync(
        IEnumerable<string> videoIds, bool tolerateTimeout, CancellationToken ct)
    {
        var distinct = videoIds.Where(id => !string.IsNullOrEmpty(id)).Distinct(StringComparer.Ordinal).ToList();
        var chunks = distinct.Chunk(PageSize).ToList();
        var partials = new IReadOnlyList<KeyValuePair<string, YouTubeVideoDetail>>?[chunks.Count];

        await Parallel.ForEachAsync(
            Enumerable.Range(0, chunks.Count),
            new ParallelOptions { MaxDegreeOfParallelism = VideoDetailsConcurrency, CancellationToken = ct },
            async (i, token) => partials[i] = await GetVideoDetailsChunkWithRetryAsync(chunks[i], tolerateTimeout, token).ConfigureAwait(false))
            .ConfigureAwait(false);

        // 要求ごとの結果を、分割した順に 1 つの表へまとめる（同じ ID は後の要求の値で上書き。distinct 済みなので重ならない）。
        var map = new Dictionary<string, YouTubeVideoDetail>(StringComparer.Ordinal);
        var uncheckedIds = new List<string>();
        for (int i = 0; i < chunks.Count; i++)
        {
            if (partials[i] is not { } part)
            {
                uncheckedIds.AddRange(chunks[i]);
                continue;
            }
            foreach (var (id, detail) in part) map[id] = detail;
        }
        return new YouTubeVideoDetailsResult(map, uncheckedIds);
    }

    /// <summary>
    /// 1 要求ぶんを問い合わせる。時間切れなら <see cref="TimeoutRetryDelays"/> の間を置いて問い合わせ直し、
    /// それでも時間切れなら、<paramref name="tolerateTimeout"/> が true のときは null を返し、false のときは例外をそのまま投げる。
    /// 呼び出し側の取り消し（<paramref name="ct"/>）による中断は問い合わせ直さない。
    /// </summary>
    private async Task<IReadOnlyList<KeyValuePair<string, YouTubeVideoDetail>>?> GetVideoDetailsChunkWithRetryAsync(
        string[] chunk, bool tolerateTimeout, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return await GetVideoDetailsChunkAsync(chunk, ct).ConfigureAwait(false);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                // HttpClient.Timeout による打ち切りは TaskCanceledException で届く（呼び出し側の取り消しとは ct で見分ける）。
                if (attempt >= TimeoutRetryDelays.Length)
                {
                    if (tolerateTimeout) return null;
                    throw;
                }
                await Task.Delay(TimeoutRetryDelays[attempt], ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary><see cref="GetVideoDetailsAsync"/> の 1 要求ぶん（50 件まで）を問い合わせ、応答に含まれた動画の詳細を返す。</summary>
    private async Task<IReadOnlyList<KeyValuePair<string, YouTubeVideoDetail>>> GetVideoDetailsChunkAsync(
        IEnumerable<string> chunk, CancellationToken ct)
    {
        var found = new List<KeyValuePair<string, YouTubeVideoDetail>>();
        // part を増やしても videos.list の消費は 1 要求 1 ユニットのまま。snippet は題・概要欄・公開時刻のために読む。
        string url = $"{BaseUrl}videos?part=status,contentDetails,snippet&id={Uri.EscapeDataString(string.Join(",", chunk))}"
                   + $"&key={Uri.EscapeDataString(_apiKey)}";

        using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("items", out var items)) return found;

        foreach (var item in items.EnumerateArray())
        {
            string id = item.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
            if (id.Length == 0) continue;

            bool embeddable = item.TryGetProperty("status", out var st)
                && st.TryGetProperty("embeddable", out var em)
                && em.ValueKind == JsonValueKind.True;

            // 処理が終わっていない・却下された動画は、応答には現れても再生できない。
            bool processed = !(item.TryGetProperty("status", out var st2)
                && st2.TryGetProperty("uploadStatus", out var us)
                && !string.Equals(us.GetString(), "processed", StringComparison.Ordinal));

            int? seconds = null;
            bool blockedInJapan = false;
            if (item.TryGetProperty("contentDetails", out var cd))
            {
                if (cd.TryGetProperty("duration", out var du))
                    seconds = ParseIso8601Seconds(du.GetString());
                if (cd.TryGetProperty("regionRestriction", out var rr))
                    blockedInJapan = IsBlockedIn(rr, RegionJapan);
            }

            string title = "", description = "";
            DateTimeOffset? publishedAt = null;
            if (item.TryGetProperty("snippet", out var sn))
            {
                if (sn.TryGetProperty("title", out var ti)) title = ti.GetString() ?? "";
                if (sn.TryGetProperty("description", out var de)) description = de.GetString() ?? "";
                if (sn.TryGetProperty("publishedAt", out var pa)
                    && DateTimeOffset.TryParse(pa.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal, out var p))
                    publishedAt = p;
            }

            found.Add(new(id, new YouTubeVideoDetail
            {
                Embeddable = embeddable,
                DurationSeconds = seconds,
                BlockedInJapan = blockedInJapan,
                Processed = processed,
                Title = title,
                Description = description,
                PublishedAt = publishedAt
            }));
        }

        return found;
    }

    /// <summary>動画を検索し、見つかった動画 ID を検索の順に返す（<c>search.list</c>、<c>type=video</c>、地域は日本）。
    /// 1 ページ（最大 50 件）ごとに <see cref="SearchPageUnits"/> ユニット使う。<paramref name="maxPages"/> ページ読むか、
    /// 続きが無くなったら止める。読んだページ数も返すので、呼び出し側は使ったユニットを数えられる。</summary>
    /// <param name="query">検索語。</param>
    /// <param name="maxResultsPerPage">1 ページの件数（1〜50）。</param>
    /// <param name="maxPages">読むページ数の上限（1 以上）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task<YouTubeSearchResult> SearchVideoIdsAsync(
        string query, int maxResultsPerPage, int maxPages, CancellationToken ct = default)
    {
        int size = Math.Clamp(maxResultsPerPage, 1, PageSize);
        var ids = new List<string>();
        string? pageToken = null;
        int pagesRead = 0;
        for (int page = 0; page < Math.Max(1, maxPages); page++)
        {
            pagesRead++;
            string url = $"{BaseUrl}search?part=id&type=video&regionCode={RegionJapan}&maxResults={size}"
                       + $"&q={Uri.EscapeDataString(query)}&key={Uri.EscapeDataString(_apiKey)}"
                       + (pageToken is null ? "" : $"&pageToken={Uri.EscapeDataString(pageToken)}");

            using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (root.TryGetProperty("items", out var items))
            {
                foreach (var item in items.EnumerateArray())
                {
                    if (item.TryGetProperty("id", out var idEl)
                        && idEl.TryGetProperty("videoId", out var vid)
                        && vid.GetString() is { Length: > 0 } v)
                        ids.Add(v);
                }
            }
            pageToken = root.TryGetProperty("nextPageToken", out var np) ? np.GetString() : null;
            if (string.IsNullOrEmpty(pageToken)) break;
        }
        return new YouTubeSearchResult(ids.Distinct(StringComparer.Ordinal).ToList(), pagesRead);
    }

    /// <summary><see cref="SearchVideoIdsAsync"/> の 1 ページが使うユニット数。</summary>
    public const int SearchPageUnits = 100;

    /// <summary>サイトの閲覧者がいる地域（ISO 3166-1 alpha-2）。地域制限はこの地域で再生できるかだけを見る。</summary>
    private const string RegionJapan = "JP";

    /// <summary><c>contentDetails.regionRestriction</c> が指定地域での再生を止めているか。 <c>allowed</c>（許可リスト）があればそこに無い地域が、<c>blocked</c>（拒否リスト）があればそこに載る地域が 再生できない。どちらも無ければ制限なし。</summary>
    internal static bool IsBlockedIn(JsonElement regionRestriction, string region)
    {
        if (regionRestriction.TryGetProperty("allowed", out var allowed) && allowed.ValueKind == JsonValueKind.Array)
            return !allowed.EnumerateArray().Any(e => string.Equals(e.GetString(), region, StringComparison.OrdinalIgnoreCase));
        if (regionRestriction.TryGetProperty("blocked", out var blocked) && blocked.ValueKind == JsonValueKind.Array)
            return blocked.EnumerateArray().Any(e => string.Equals(e.GetString(), region, StringComparison.OrdinalIgnoreCase));
        return false;
    }

    /// <summary>ISO 8601 の期間表記（<c>PT4M13S</c> 形式）を秒に直す。 アートトラックは時間単位に達しないが、念のため時・分・秒の 3 単位を読む。 解釈できない値は null を返し、対応付けでは尺を使わない扱いにする。</summary>
    internal static int? ParseIso8601Seconds(string? duration)
    {
        if (string.IsNullOrEmpty(duration)) return null;

        var m = Regex.Match(duration, @"^P(?:\d+D)?T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?$");
        if (!m.Success) return null;

        int h = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : 0;
        int mi = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
        int s = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
        int total = h * 3600 + mi * 60 + s;
        return total > 0 ? total : null;
    }

    /// <summary>API を叩いて JSON を返す。エラー応答は本文のメッセージを添えて例外にする。</summary>
    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        using var res = await _http.GetAsync(url, ct).ConfigureAwait(false);
        string body = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        if (!res.IsSuccessStatusCode)
        {
            // API のエラー本文は { "error": { "code": ..., "message": ... } } 形式。
            // クォータ超過（403 quotaExceeded）が最も起こりやすいため、原文をそのまま見せる。
            string detail = body;
            try
            {
                using var errDoc = JsonDocument.Parse(body);
                if (errDoc.RootElement.TryGetProperty("error", out var err)
                    && err.TryGetProperty("message", out var msg))
                {
                    detail = msg.GetString() ?? body;
                }
            }
            catch (JsonException) { /* 解析できなければ本文をそのまま使う */ }

            throw new YouTubeDataApiException(res.StatusCode, detail);
        }

        return JsonDocument.Parse(body);
    }

    /// <summary>内部の <see cref="HttpClient"/> を破棄する。</summary>
    public void Dispose() => _http.Dispose();
}

/// <summary>プレイリスト内の動画 1 件。</summary>
public sealed class YouTubePlaylistVideo
{
    /// <summary>プレイリスト内の 0 始まり位置。</summary>
    public int Position { get; set; }
    public string VideoId { get; set; } = "";
    public string Title { get; set; } = "";
}

/// <summary><see cref="YouTubeDataApiClient.SearchVideoIdsAsync"/> の結果。</summary>
/// <param name="VideoIds">見つかった動画 ID（検索の順、重なりなし）。</param>
/// <param name="PagesRead">読んだページ数（1 ページ <see cref="YouTubeDataApiClient.SearchPageUnits"/> ユニット）。</param>
public sealed record YouTubeSearchResult(IReadOnlyList<string> VideoIds, int PagesRead);

/// <summary>
/// <see cref="YouTubeDataApiClient.GetVideoDetailsAllowingTimeoutAsync"/> の結果。
/// <see cref="Details"/> は応答に含まれた動画の詳細、<see cref="UncheckedIds"/> は問い合わせ直しても時間切れで
/// 確かめられなかった動画 ID（応答に無かった動画とは別。消えたかどうかは分からない）。
/// </summary>
public sealed record YouTubeVideoDetailsResult(
    IReadOnlyDictionary<string, YouTubeVideoDetail> Details, IReadOnlyList<string> UncheckedIds);

/// <summary>動画 1 件の付随情報（埋め込み可否・再生時間・地域制限・題・概要欄・公開時刻）。</summary>
public sealed class YouTubeVideoDetail
{
    /// <summary>動画の題（<c>snippet.title</c>）。</summary>
    public string Title { get; set; } = "";

    /// <summary>概要欄（<c>snippet.description</c>）。アートトラックは「Provided to YouTube by …」で始まり、
    /// 曲名・歌唱・アルバム名・℗・Released on を空行で区切って並べる。</summary>
    public string Description { get; set; } = "";

    /// <summary>動画が公開された時刻（<c>snippet.publishedAt</c>）。アートトラックでは配信が始まった時刻として使う。</summary>
    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>外部サイトでの埋め込み再生が許可されているか。</summary>
    public bool Embeddable { get; set; }

    /// <summary>再生時間（秒）。取得できなければ null。</summary>
    public int? DurationSeconds { get; set; }

    /// <summary>地域制限で日本では再生できないか。</summary>
    public bool BlockedInJapan { get; set; }

    /// <summary>アップロードの処理が済んでいるか（<c>status.uploadStatus = processed</c>）。 却下・処理中などの動画は応答に現れても再生できない。</summary>
    public bool Processed { get; set; } = true;
}

/// <summary>YouTube Data API がエラー応答を返したことを表す例外。</summary>
public sealed class YouTubeDataApiException : Exception
{
    /// <summary>HTTP ステータスコード。403 はクォータ超過・キーの権限不足が多い。</summary>
    public HttpStatusCode StatusCode { get; }

    /// <summary><see cref="YouTubeDataApiException"/> の新しいインスタンスを生成する。</summary>
    public YouTubeDataApiException(HttpStatusCode statusCode, string message)
        : base($"YouTube Data API エラー ({(int)statusCode}): {message}")
    {
        StatusCode = statusCode;
    }
}

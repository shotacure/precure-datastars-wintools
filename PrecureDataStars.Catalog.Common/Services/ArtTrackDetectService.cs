using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using PrecureDataStars.Data.Models;
using PrecureDataStars.Data.Repositories;

namespace PrecureDataStars.Catalog.Common.Services;

/// <summary>
/// 発売後の盤の配信音源（YouTube アートトラック）を YouTube Data API で探し、全トラックがそろって合った盤だけ
/// DB に書くサービス（ArtTrackDetect の中身）。
/// <para>
/// アートトラックは発売のおよそ 1 か月後に、トピックのチャンネル（「Release - Topic」など）へ自動で上がる。
/// アルバムのプレイリスト（<c>OLAK5uy_...</c>）は Data API の検索に出ないので、動画そのものを
/// <c>search.list</c>（<c>type=video</c>）で探す。まず盤の名前で探し、そこで見つからなかった曲だけを曲名で探し直す。
/// 検索は 1 回 100 ユニットと高いので、1 回の実行で使うユニットに上限を設け、超えそうになったら残りの盤は次の実行に回す。
/// </para>
/// <para>
/// アートトラックの概要欄は「Provided to YouTube by …」で始まり、空行で区切って
/// 「曲名 · 歌唱」「アルバム名」「℗ …」「Released on: 発売日」と並ぶ。照らすのは次の 4 つで、DB の全トラック
/// （データトラックと、トラックの中の小さな区切り〔sub_order &gt; 0〕は除く）がこの 4 つでそろって合い、
/// その盤の名前のアートトラックが余っていないときだけ書く（<c>MATCHED</c>）。
/// </para>
/// <list type="number">
///   <item>アルバム名＝盤の名前（字の幅・大小・空白・『』「」・【】と [] の違いはそろえて照らす）</item>
///   <item>題＝トラックの表示の題（<see cref="ArtTrackImportService.TitlesEquivalent"/>。版の名前〔(TVサイズ) など〕も含めて）</item>
///   <item>長さ：CD のトラックの長さとの差が 2 秒以内</item>
///   <item>Released on＝盤の発売日</item>
/// </list>
/// <para>
/// 1 曲でも合わない・余るときは書かずに、取り込み状態を <c>AMBIGUOUS</c> にする（人が商品の画面で確かめる目印）。
/// 盤の名前のアートトラックが 1 本も見つからないときは、探した時刻だけを書いて <see cref="IntervalDays"/> 日後に探し直す。
/// 発売から <see cref="EndDays"/> 日を過ぎても見つからなかった盤は <c>NOT_FOUND</c> にする。
/// 会員限定かどうかは Data API では分からないので、書く再生可否は地域制限で日本で再生できないときだけ
/// <see cref="ArtTrackPlayability.Unplayable"/>、ほかは未確認（null）とする（一括取り込みで前の判断が無いときと同じ）。
/// </para>
/// </summary>
public sealed class ArtTrackDetectService
{
    /// <summary>発売から何日たったら探し始めるか（アートトラックは発売の約 1 か月後に上がる）。</summary>
    public const int StartDays = 21;

    /// <summary>発売から何日まで探すか。これを過ぎても見つからなかった盤は <c>NOT_FOUND</c> にする。</summary>
    public const int EndDays = 90;

    /// <summary>見つからなかった盤を探し直すまでにあける日数。</summary>
    public const int IntervalDays = 3;

    /// <summary>1 回の実行で使うユニットの既定の上限。日次の割り当て 10,000 ユニットは同じ鍵の EpisodeLinkSync
    /// （日曜の見張りで 2,000 ユニットあまり）・ArtTrackRefresh（本番デプロイのたびに 100 ユニット弱）と分け合う。
    /// 盤 1 点はおよそ、見つからなければ 300、シングルで 300〜500、サウンドトラックで 2,000 前後使う。</summary>
    public const int DefaultUnitBudget = 3000;

    /// <summary>盤の名前で探すときに読むページ数（1 ページ 50 件・100 ユニット）。</summary>
    private const int AlbumSearchPages = 2;

    /// <summary>曲名で探し直すときの件数（1 ページだけ読む）。search.list は件数によらず 1 回 100 ユニットなので上限の 50 件を取る
    /// （同じ曲の別の盤〔先行配信など〕や歌ってみたが上に並び、目当ての盤の動画が 10 件目より下になることがある）。</summary>
    private const int TitleSearchResults = 50;

    /// <summary>長さの差がこの秒数までなら同じ音源とみなす（<see cref="ArtTrackImportService"/> と同じ幅）。</summary>
    private const int DurationToleranceSeconds = 2;

    private readonly YouTubeDataApiClient _api;
    private readonly TracksRepository _tracksRepo;
    private readonly ProductsRepository _productsRepo;

    /// <summary><see cref="ArtTrackDetectService"/> の新しいインスタンスを生成する。</summary>
    public ArtTrackDetectService(YouTubeDataApiClient api, TracksRepository tracksRepo, ProductsRepository productsRepo)
    {
        _api = api;
        _tracksRepo = tracksRepo;
        _productsRepo = productsRepo;
    }

    /// <summary>探しの対象の盤をすべて探し、結果を返す。</summary>
    /// <param name="today">今日の日付（発売からの日数を数える基準）。</param>
    /// <param name="dryRun">true なら DB へは書かない（探した時刻・取り込み状態も書かない）。</param>
    /// <param name="unitBudget">この実行で使うユニットの上限。</param>
    /// <param name="onlyProduct">指定したときは、この代表品番の盤だけを、発売からの日数と探した時刻を問わずに探す。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task<ArtTrackDetectResult> DetectAsync(
        DateTime today, bool dryRun, int unitBudget, string? onlyProduct = null, CancellationToken ct = default)
    {
        var result = new ArtTrackDetectResult { UnitBudget = unitBudget };
        var now = DateTime.Now;

        IReadOnlyList<ArtTrackDetectCandidate> candidates;
        if (onlyProduct is { Length: > 0 })
        {
            var p = await _productsRepo.GetByCatalogNoAsync(onlyProduct, ct).ConfigureAwait(false)
                ?? throw new ArgumentException($"商品 {onlyProduct} が見つかりません。", nameof(onlyProduct));
            candidates = new[] { new ArtTrackDetectCandidate { ProductCatalogNo = p.ProductCatalogNo, Title = p.Title, ReleaseDate = p.ReleaseDate } };
        }
        else
        {
            candidates = await _productsRepo.GetArtTrackDetectCandidatesAsync(today, StartDays, EndDays, IntervalDays, ct).ConfigureAwait(false);
        }

        foreach (var c in candidates)
        {
            var outcome = await DetectOneAsync(c, result, ct).ConfigureAwait(false);
            result.Outcomes.Add(outcome);
            if (outcome.Kind == ArtTrackDetectKind.BudgetStopped) break;
            if (dryRun) continue;

            switch (outcome.Kind)
            {
                case ArtTrackDetectKind.Matched:
                    await _tracksRepo.UpdateArtTrackAssignmentsAsync(outcome.Assignments, now, ct).ConfigureAwait(false);
                    await _productsRepo.UpdateArtTrackSearchAsync(c.ProductCatalogNo, now, "MATCHED", ct).ConfigureAwait(false);
                    break;
                case ArtTrackDetectKind.Ambiguous:
                    await _productsRepo.UpdateArtTrackSearchAsync(c.ProductCatalogNo, now, "AMBIGUOUS", ct).ConfigureAwait(false);
                    break;
                default:
                    await _productsRepo.UpdateArtTrackSearchAsync(c.ProductCatalogNo, now, null, ct).ConfigureAwait(false);
                    break;
            }
        }

        if (onlyProduct is not { Length: > 0 })
        {
            foreach (var e in await _productsRepo.GetArtTrackDetectExpiredAsync(today, EndDays, ct).ConfigureAwait(false))
            {
                result.Outcomes.Add(new ArtTrackDetectOutcome(e) { Kind = ArtTrackDetectKind.Expired });
                if (!dryRun) await _productsRepo.UpdateArtTrackSearchAsync(e.ProductCatalogNo, now, "NOT_FOUND", ct).ConfigureAwait(false);
            }
        }

        result.Written = !dryRun;
        return result;
    }

    /// <summary>盤 1 点を探して照らす（DB には書かない）。</summary>
    private async Task<ArtTrackDetectOutcome> DetectOneAsync(ArtTrackDetectCandidate c, ArtTrackDetectResult result, CancellationToken ct)
    {
        var outcome = new ArtTrackDetectOutcome(c);
        var rows = await _tracksRepo.GetArtTrackMatchRowsAsync(c.ProductCatalogNo, ct).ConfigureAwait(false);
        var targets = rows.Where(r => r.SubOrder == 0 && !r.IsDataTrack).ToList();
        if (targets.Count == 0)
        {
            outcome.Kind = ArtTrackDetectKind.NoTracks;
            return outcome;
        }

        string albumKey = NormalizeAlbum(c.Title);
        var pool = new Dictionary<string, YouTubeVideoDetail>(StringComparer.Ordinal);

        // 1) 盤の名前で探す。
        if (!await SearchIntoPoolAsync(c.Title, 50, AlbumSearchPages, pool, result, ct).ConfigureAwait(false))
        {
            outcome.Kind = ArtTrackDetectKind.BudgetStopped;
            return outcome;
        }

        // 2) 盤の名前で 1 本も出なければ、1 曲目の題で 1 度だけ探す（盤の名前の検索に出ないことがあるため）。
        if (!AlbumVideos(pool, albumKey).Any())
        {
            if (!await SearchIntoPoolAsync($"{targets[0].DisplayTitle} {c.Title}", TitleSearchResults, 1, pool, result, ct).ConfigureAwait(false))
            {
                outcome.Kind = ArtTrackDetectKind.BudgetStopped;
                return outcome;
            }
            if (!AlbumVideos(pool, albumKey).Any())
            {
                outcome.Kind = ArtTrackDetectKind.NotYet;
                return outcome;
            }
        }

        // 3) まだ相手の見つからない曲だけ、曲名で探し直す（同じ題の曲は 1 度だけ）。
        var searchedTitles = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in targets)
        {
            if (FindCandidates(t, AlbumVideos(pool, albumKey), c.ReleaseDate).Any()) continue;
            if (!searchedTitles.Add(t.DisplayTitle)) continue;
            if (!await SearchIntoPoolAsync($"{t.DisplayTitle} {c.Title}", TitleSearchResults, 1, pool, result, ct).ConfigureAwait(false))
            {
                outcome.Kind = ArtTrackDetectKind.BudgetStopped;
                return outcome;
            }
        }

        // 4) 照らす。同じ動画を 2 つのトラックに使わないよう、使った動画は外していく。
        var album = AlbumVideos(pool, albumKey).ToList();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in targets)
        {
            var hit = FindCandidates(t, album.Where(v => !used.Contains(v.Id)), c.ReleaseDate).FirstOrDefault();
            if (hit is null)
            {
                outcome.Problems.Add($"Tr.{t.TrackNo}（{t.CatalogNo}）「{t.DisplayTitle}」{FormatLength(t.LengthSeconds)}：合うアートトラックがありません"
                    + NearMiss(t, album, c.ReleaseDate));
                continue;
            }
            used.Add(hit.Id);
            outcome.Assignments.Add(new ArtTrackAssignment
            {
                CatalogNo = t.CatalogNo,
                TrackNo = t.TrackNo,
                SubOrder = t.SubOrder,
                YoutubeArtTrackId = hit.Id,
                YoutubeEmbeddable = ArtTrackImportService.IsEmbeddable(hit.Detail),
                YoutubePlayability = hit.Detail.BlockedInJapan ? ArtTrackPlayability.Unplayable : null,
                YoutubePublishedAt = hit.Detail.PublishedAt?.ToOffset(TimeSpan.FromHours(9)).DateTime
            });
            if (t.SongId is int songId) outcome.SongIds.Add(songId);
        }
        foreach (var v in album.Where(v => !used.Contains(v.Id)))
            outcome.Problems.Add($"DB に相手の無いアートトラック：{v.Id}「{v.Detail.Title}」{FormatLength(v.Detail.DurationSeconds)}");

        outcome.FoundAlbumVideos = album.Count;
        outcome.SampleVideoId = album.FirstOrDefault()?.Id;
        outcome.Kind = outcome.Problems.Count == 0 ? ArtTrackDetectKind.Matched : ArtTrackDetectKind.Ambiguous;
        if (outcome.Kind == ArtTrackDetectKind.Ambiguous)
        {
            // 書かないので、割り当てと曲は持たない（知らせの中身は Problems）。
            outcome.Assignments.Clear();
            outcome.SongIds.Clear();
        }
        return outcome;
    }

    /// <summary>検索して、見つかった動画の詳細を <paramref name="pool"/> に足す。上限を超えるなら検索せずに false を返す。</summary>
    private async Task<bool> SearchIntoPoolAsync(
        string query, int maxResults, int maxPages, Dictionary<string, YouTubeVideoDetail> pool,
        ArtTrackDetectResult result, CancellationToken ct)
    {
        if (result.UnitsUsed + maxPages * YouTubeDataApiClient.SearchPageUnits > result.UnitBudget) return false;

        var found = await _api.SearchVideoIdsAsync(query, maxResults, maxPages, ct).ConfigureAwait(false);
        result.UnitsUsed += found.PagesRead * YouTubeDataApiClient.SearchPageUnits;
        result.SearchCount += found.PagesRead;

        var newIds = found.VideoIds.Where(id => !pool.ContainsKey(id)).ToList();
        if (newIds.Count == 0) return true;
        var details = await _api.GetVideoDetailsAsync(newIds, ct).ConfigureAwait(false);
        result.UnitsUsed += (newIds.Count + 49) / 50;
        foreach (var (id, d) in details) pool[id] = d;
        return true;
    }

    /// <summary>pool のうち、アートトラックで、概要欄のアルバム名が盤の名前と合うもの。</summary>
    private static IEnumerable<AlbumVideo> AlbumVideos(Dictionary<string, YouTubeVideoDetail> pool, string albumKey)
        => pool
            .Select(kv => (kv.Key, kv.Value, Info: ParseArtTrack(kv.Value.Description)))
            .Where(x => x.Info is not null && NormalizeAlbum(x.Info.Value.Album) == albumKey)
            .Select(x => new AlbumVideo(x.Key, x.Value, x.Info!.Value.ReleasedOn));

    /// <summary>トラック 1 行に合う、題・長さ・Released on のそろったアートトラック。</summary>
    private static IEnumerable<AlbumVideo> FindCandidates(ArtTrackMatchRow t, IEnumerable<AlbumVideo> album, DateTime releaseDate)
        => album.Where(v => ArtTrackImportService.TitlesEquivalent(t.DisplayTitle, v.Detail.Title)
                         && t.LengthSeconds is int a && v.Detail.DurationSeconds is int b
                         && Math.Abs(a - b) <= DurationToleranceSeconds
                         && v.ReleasedOn == releaseDate.Date);

    /// <summary>合わなかったトラックについて、題だけ合う動画があれば、何が違ったかを短く添える（知らせを読む人のため）。</summary>
    private static string NearMiss(ArtTrackMatchRow t, IEnumerable<AlbumVideo> album, DateTime releaseDate)
    {
        var same = album.FirstOrDefault(v => ArtTrackImportService.TitlesEquivalent(t.DisplayTitle, v.Detail.Title));
        if (same is null) return "";
        var diff = new List<string>();
        if (!(t.LengthSeconds is int a && same.Detail.DurationSeconds is int b && Math.Abs(a - b) <= DurationToleranceSeconds))
            diff.Add($"長さ {FormatLength(same.Detail.DurationSeconds)}");
        if (same.ReleasedOn != releaseDate.Date)
            diff.Add($"Released on {same.ReleasedOn:yyyy-MM-dd}");
        return $"（題の合う {same.Id} は {string.Join("・", diff)}）";
    }

    private static string FormatLength(int? seconds) => seconds is int s ? $"{s / 60}:{s % 60:00}" : "長さ不明";

    /// <summary>アートトラックの概要欄から、アルバム名と Released on を読む。アートトラックでなければ null。</summary>
    internal static (string Album, DateTime? ReleasedOn)? ParseArtTrack(string description)
    {
        if (string.IsNullOrEmpty(description)) return null;
        string d = description.Replace("\r\n", "\n");
        if (!d.StartsWith("Provided to YouTube by", StringComparison.Ordinal)) return null;

        var blocks = d.Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (blocks.Length < 3) return null;
        var m = Regex.Match(d, @"Released on:\s*(\d{4}-\d{2}-\d{2})");
        DateTime? released = m.Success
            && DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var r)
            ? r : null;
        return (blocks[2], released);
    }

    /// <summary>アルバム名と盤の名前を照らすための正規化。字の幅・大小をそろえ、空白・『』「」を外し、【】を [] に寄せる。</summary>
    internal static string NormalizeAlbum(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        string n = s.Normalize(NormalizationForm.FormKC).ToLower(CultureInfo.InvariantCulture)
            .Replace('【', '[').Replace('】', ']').Replace('〜', '~');
        return Regex.Replace(n, @"[\s『』「」]", "");
    }

    /// <summary>盤の名前の合ったアートトラック 1 本。</summary>
    private sealed record AlbumVideo(string Id, YouTubeVideoDetail Detail, DateTime? ReleasedOn);
}

/// <summary>盤 1 点の探しの結果の種類。</summary>
public enum ArtTrackDetectKind
{
    /// <summary>全トラックがそろって合った。DB に書く（<c>MATCHED</c>）。</summary>
    Matched,
    /// <summary>盤の名前のアートトラックはあるが、合わない・余るものがある。書かずに <c>AMBIGUOUS</c> にする。</summary>
    Ambiguous,
    /// <summary>盤の名前のアートトラックがまだ 1 本も無い。探した時刻だけを書く。</summary>
    NotYet,
    /// <summary>照らすトラックが DB に無い（映像だけの盤など）。探した時刻だけを書く。</summary>
    NoTracks,
    /// <summary>発売から <see cref="ArtTrackDetectService.EndDays"/> 日を過ぎても見つからなかった。<c>NOT_FOUND</c> にする。</summary>
    Expired,
    /// <summary>ユニットの上限に届いたので、この盤から後は次の実行に回した。何も書かない。</summary>
    BudgetStopped
}

/// <summary>盤 1 点の探しの結果。</summary>
public sealed class ArtTrackDetectOutcome
{
    /// <summary>探しの対象の盤から生成する。</summary>
    public ArtTrackDetectOutcome(ArtTrackDetectCandidate c)
    {
        ProductCatalogNo = c.ProductCatalogNo;
        Title = c.Title;
        ReleaseDate = c.ReleaseDate;
    }

    public string ProductCatalogNo { get; }
    public string Title { get; }
    public DateTime ReleaseDate { get; }
    public ArtTrackDetectKind Kind { get; set; }

    /// <summary>見つかった、盤の名前の合うアートトラックの本数。</summary>
    public int FoundAlbumVideos { get; set; }

    /// <summary>見つかった、盤の名前の合うアートトラックの 1 本（無ければ null）。<see cref="ArtTrackDetectKind.Ambiguous"/> の知らせに添え、
    /// 人がそこからアルバムのプレイリストを開いて商品の画面で取り込めるようにする。</summary>
    public string? SampleVideoId { get; set; }

    /// <summary>書く割り当て（<see cref="ArtTrackDetectKind.Matched"/> のときだけ）。</summary>
    public List<ArtTrackAssignment> Assignments { get; } = new();

    /// <summary>割り当てで変わる曲のページの曲 ID（<see cref="ArtTrackDetectKind.Matched"/> のときだけ。重なりなし）。</summary>
    public SortedSet<int> SongIds { get; } = new();

    /// <summary>合わなかったトラック・余ったアートトラック（<see cref="ArtTrackDetectKind.Ambiguous"/> の中身）。</summary>
    public List<string> Problems { get; } = new();
}

/// <summary>探しの実行全体の結果。</summary>
public sealed class ArtTrackDetectResult
{
    /// <summary>盤ごとの結果（探した順。期限切れの盤は後ろ）。</summary>
    public List<ArtTrackDetectOutcome> Outcomes { get; } = new();

    /// <summary>この実行のユニットの上限。</summary>
    public int UnitBudget { get; set; }

    /// <summary>使ったユニット（検索 1 ページ 100、動画の詳細 50 件ごとに 1）。</summary>
    public int UnitsUsed { get; set; }

    /// <summary>検索したページ数。</summary>
    public int SearchCount { get; set; }

    /// <summary>DB へ書いたか。</summary>
    public bool Written { get; set; }
}

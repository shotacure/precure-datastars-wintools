using Dapper;
using PrecureDataStars.Data.Db;

namespace PrecureDataStars.Data.Repositories;

/// <summary>
/// サブタイトル文字統計の集計クエリ群。
/// SiteBuilder の <c>/stats/subtitles/</c> 配下のページ群が使う読み取り専用の集計クエリを提供する。
/// 各メソッドは生 SQL を <see cref="Dapper"/> 経由で実行し、画面表示用の素朴な DTO を返す。
/// クエリは <c>episodes.title_char_stats</c>（JSON 列）に保存されている文字種別カウンタを集計するため、
/// MySQL 8 の JSON 関数（JSON_TABLE / JSON_KEYS / JSON_EXTRACT）と Unicode プロパティ正規表現
/// （<c>\p{Han}</c>）を活用する。MySQL 8.0+ 専用。
/// TOP N 仕様（改訂）：limit パラメータは「Wimbledon 順位の上限」として
/// 解釈する。すなわち <c>WHERE `Rank` &lt;= @limit</c> でフィルタするので、limit=100 のとき
/// 同点 99 位が 3 件あれば 3 件すべて、同点 100 位が 5 件あれば 5 件すべてが返り、
/// 結果件数は limit を超えうる（同点最終位の取りこぼしを防ぐ）。
/// </summary>
public sealed class SubtitleStatsRepository : RepositoryBase
{
    /// <summary>どの集計も TV の話だけを数える、共通の絞り込み（各 SQL の episodes e の WHERE 句の頭）。</summary>
    private const string TvEpisodesWhere = "WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV')";

    /// <summary>集計から除く話の条件（<see cref="TvEpisodesWhere"/> の後ろに足す。除く話が無ければ空）。</summary>
    private readonly string _excludedEpisodesSql;

    /// <param name="factory">接続ファクトリ。</param>
    /// <param name="excludedEpisodeIds">集計から除く話（SiteBuilder がビルドの時点でまだ出さない話）。null か空なら除かない。</param>
    public SubtitleStatsRepository(IConnectionFactory factory, IReadOnlyCollection<int>? excludedEpisodeIds = null) : base(factory)
    {
        _excludedEpisodesSql = excludedEpisodeIds is { Count: > 0 } ids
            ? $" AND e.episode_id NOT IN ({string.Join(",", ids.OrderBy(i => i))})"
            : "";
    }

    /// <summary>
    /// 集計の SQL を、TV の話の絞り込み（<see cref="TvEpisodesWhere"/>）に除く話の条件を足してから流す。
    /// このクラスの集計はすべてここを通すので、絞り込みの無い SQL は誤りとして止める。
    /// </summary>
    private Task<IReadOnlyList<T>> QueryTvEpisodesAsync<T>(string sql, object? param = null, CancellationToken ct = default)
    {
        if (!sql.Contains(TvEpisodesWhere, StringComparison.Ordinal))
            throw new InvalidOperationException("サブタイトル統計の SQL に TV の話の絞り込みがありません。");
        return QueryListAsync<T>(sql.Replace(TvEpisodesWhere, TvEpisodesWhere + _excludedEpisodesSql, StringComparison.Ordinal), param, ct);
    }

    /// <summary>文字ランキング（全文字種、出現回数の降順）TOP <paramref name="limit"/>。 同点同順（Wimbledon ランキング）。 出典 SQL：「使用文字一覧_出現数順.sql」</summary>
    public async Task<IReadOnlyList<CharRankingRow>> GetCharRankingAllAsync(int limit, CancellationToken ct = default)
    {
        // per_episode_chars は title_char_stats の chars キー（文字 → 出現回数の辞書）を JSON_TABLE で
        // フラット化したサブクエリ。ORDER BY のタイブレーカに最初の出現エピソード ID を使い、
        // 同点なら早く出現した文字を優先する（DENSE_RANK ではなく RANK にして「同点で順位が飛ぶ」運用）。
        const string sql = """
            WITH per_episode_chars AS (
              SELECT
                e.episode_id,
                k.ch                                            AS `char`,
                CONVERT(k.ch USING utf8mb4) COLLATE utf8mb4_bin AS char_bin,
                CAST(
                  JSON_UNQUOTE(
                    JSON_EXTRACT(
                      e.title_char_stats,
                      CONCAT('$.chars."', REPLACE(k.ch, '"', '\\"'), '"')
                    )
                  ) AS UNSIGNED
                ) AS cnt
              FROM episodes AS e
              JOIN JSON_TABLE(
                     JSON_KEYS(e.title_char_stats, '$.chars'),
                     '$[*]' COLUMNS (ch VARCHAR(191) PATH '$')
                   ) AS k
              WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV')
            ),
            grouped AS (
              SELECT
                MIN(`char` COLLATE utf8mb4_bin) AS `Char`,
                SUM(cnt)                        AS TotalCount,
                MIN(episode_id)                 AS FirstEpisodeId
              FROM per_episode_chars
              GROUP BY char_bin
            ),
            ranked AS (
              SELECT
                RANK() OVER (ORDER BY TotalCount DESC) AS `Rank`,
                `Char`, TotalCount, FirstEpisodeId
              FROM grouped
            )
            SELECT `Rank`, `Char`, TotalCount, FirstEpisodeId
            FROM ranked
            WHERE `Rank` <= @limit
            ORDER BY `Rank` ASC, FirstEpisodeId ASC, `Char` ASC;
            """;

        return await QueryTvEpisodesAsync<CharRankingRow>(sql, new { limit }, ct).ConfigureAwait(false);
    }

    /// <summary>漢字限定ランキング（漢字＋繰り返し記号「々」）TOP <paramref name="limit"/>。同点同順。 出典 SQL：「歴代サブタイトル漢字ランキング.sql」</summary>
    public async Task<IReadOnlyList<CharRankingRow>> GetCharRankingKanjiAsync(int limit, CancellationToken ct = default)
    {
        const string sql = """
            WITH per_char AS (
              SELECT
                jt.ch AS ch,
                CAST(
                  JSON_EXTRACT(
                    e.title_char_stats,
                    CONCAT('$.chars."', REPLACE(jt.ch, '"', '\\"'), '"')
                  ) AS UNSIGNED
                ) AS cnt,
                e.episode_id
              FROM episodes e
              JOIN JSON_TABLE(
                     JSON_KEYS(e.title_char_stats, '$.chars'),
                     '$[*]' COLUMNS (ch VARCHAR(64) PATH '$')
                   ) jt
              WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV') AND jt.ch REGEXP '\\p{Han}|[々]'
            ),
            grouped AS (
              SELECT ch AS `Char`, SUM(cnt) AS TotalCount, MIN(episode_id) AS FirstEpisodeId
              FROM per_char
              GROUP BY ch
            ),
            ranked AS (
              SELECT
                RANK() OVER (ORDER BY TotalCount DESC) AS `Rank`,
                `Char`, TotalCount, FirstEpisodeId
              FROM grouped
            )
            SELECT `Rank`, `Char`, TotalCount, FirstEpisodeId
            FROM ranked
            WHERE `Rank` <= @limit
            ORDER BY `Rank` ASC, FirstEpisodeId ASC, `Char` ASC;
            """;

        return await QueryTvEpisodesAsync<CharRankingRow>(sql, new { limit }, ct).ConfigureAwait(false);
    }

    /// <summary>サブタイトル文字数ランキング（空白除く）。<paramref name="ascending"/> = true で短い順、false で長い順。TOP <paramref name="limit"/>。同点同順。 出典 SQL：「歴代サブタイトル文字数多い順/少ない順ランキング.sql」</summary>
    public async Task<IReadOnlyList<EpisodeStatRow>> GetTitleLengthRankingAsync(bool ascending, int limit, CancellationToken ct = default)
    {
        // ORDER BY 方向を文字列補間で切り替え（パラメータでは ORDER BY 方向を切り替えられないため）。
        // ascending は呼び出し側でしか制御できない bool なので SQL インジェクションリスクなし。
        string direction = ascending ? "ASC" : "DESC";
        string sql = $"""
            WITH lengths AS (
              SELECT
                e.episode_id   AS EpisodeId,
                s.title        AS SeriesTitle,
                s.slug         AS SeriesSlug,
                e.series_ep_no AS SeriesEpNo,
                COALESCE(e.title_text, '') AS TitleText,
                CHAR_LENGTH(REPLACE(REPLACE(e.title_text, ' ', ''), '　', '')) AS Value
              FROM episodes e
              LEFT JOIN series s ON s.series_id = e.series_id
              -- サブタイトル未確定（title_text NULL）の話はランキング母集団から除外する
              WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV') AND e.title_text IS NOT NULL
            ),
            ranked AS (
              SELECT
                RANK() OVER (ORDER BY Value {direction}) AS `Rank`,
                EpisodeId, SeriesTitle, SeriesSlug, SeriesEpNo, TitleText, Value
              FROM lengths
            )
            SELECT `Rank`, EpisodeId, SeriesTitle, SeriesSlug, SeriesEpNo, TitleText, Value
            FROM ranked
            WHERE `Rank` <= @limit
            ORDER BY `Rank` ASC, EpisodeId ASC;
            """;

        return await QueryTvEpisodesAsync<EpisodeStatRow>(sql, new { limit }, ct).ConfigureAwait(false);
    }

    /// <summary>サブタイトル漢字率ランキング（降順、TOP <paramref name="limit"/>）。同点同順。 漢字率＝（漢字＋々の文字数）÷（空白除く全文字数）。総文字数 0 のエピソードは除外。 出典 SQL：「歴代サブタイトル漢字率.sql」</summary>
    public async Task<IReadOnlyList<EpisodeRatioRow>> GetKanjiRatioRankingAsync(int limit, CancellationToken ct = default)
    {
        const string sql = """
            WITH base AS (
              SELECT
                e.episode_id   AS EpisodeId,
                s.title        AS SeriesTitle,
                s.slug         AS SeriesSlug,
                e.series_ep_no AS SeriesEpNo,
                COALESCE(e.title_text, '') AS TitleText,
                CHAR_LENGTH(REGEXP_REPLACE(COALESCE(e.title_text, ''),'[^\\p{Han}々]','')) AS KanjiCount,
                CHAR_LENGTH(REPLACE(REPLACE(COALESCE(e.title_text, ''), ' ', ''), '　', ''))  AS TotalCount
              FROM episodes e
              LEFT JOIN series s ON s.series_id = e.series_id
              WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV')
            ),
            valid AS (
              SELECT EpisodeId, SeriesTitle, SeriesSlug, SeriesEpNo, TitleText,
                     KanjiCount, TotalCount,
                     KanjiCount / TotalCount AS Ratio
              FROM base
              WHERE TotalCount > 0
            ),
            ranked AS (
              SELECT
                RANK() OVER (ORDER BY Ratio DESC) AS `Rank`,
                EpisodeId, SeriesTitle, SeriesSlug, SeriesEpNo, TitleText,
                KanjiCount, TotalCount, Ratio
              FROM valid
            )
            SELECT `Rank`, EpisodeId, SeriesTitle, SeriesSlug, SeriesEpNo, TitleText,
                   KanjiCount, TotalCount, Ratio
            FROM ranked
            WHERE `Rank` <= @limit
            ORDER BY `Rank` ASC, EpisodeId ASC;
            """;

        return await QueryTvEpisodesAsync<EpisodeRatioRow>(sql, new { limit }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// シリーズ別の文字種別比率（漢字 / ひらがな / カタカナ / 英字 / 数字 / 記号）。 出典 SQL：「歴代シリーズ・サブタイトル漢字率.sql」
    /// 記号は title_char_stats.categories の句読点・記号・絵文字・その他の合計。総文字数は全カテゴリの合計（空白を除いた全文字）で、
    /// シリーズ単位の漢字率ランキング（<see cref="GetKanjiRateSeriesAsync"/>）の分母と一致する。長音「ー」はカタカナに数える。
    /// </summary>
    public async Task<IReadOnlyList<SeriesCharTypeRow>> GetCharTypeBreakdownBySeriesAsync(CancellationToken ct = default)
    {
        const string sql = """
            WITH cats AS (
              SELECT
                s.series_id AS SeriesId,
                s.title     AS SeriesTitle,
                s.slug      AS SeriesSlug,
                jt.k        AS Cat,
                CAST(JSON_EXTRACT(e.title_char_stats, CONCAT('$.categories."', jt.k, '"')) AS UNSIGNED) AS Cnt
              FROM episodes e
              JOIN series   s ON s.series_id = e.series_id
              JOIN JSON_TABLE(JSON_KEYS(e.title_char_stats, '$.categories'),
                              '$[*]' COLUMNS (k VARCHAR(20) PATH '$')) AS jt
              WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV')
                AND jt.k IN ('Kanji','Hiragana','Katakana','Latin','Digits','Punct','Symbols','Emoji','Other')
            )
            SELECT
              SeriesId, SeriesTitle, SeriesSlug,
              SUM(IF(Cat='Kanji',    Cnt, 0)) AS Kanji,
              SUM(IF(Cat='Hiragana', Cnt, 0)) AS Hiragana,
              SUM(IF(Cat='Katakana', Cnt, 0)) AS Katakana,
              SUM(IF(Cat='Latin',    Cnt, 0)) AS Latin,
              SUM(IF(Cat='Digits',   Cnt, 0)) AS Digits,
              SUM(IF(Cat IN ('Punct','Symbols','Emoji','Other'), Cnt, 0)) AS Symbols,
              SUM(Cnt) AS TotalCount
            FROM cats
            GROUP BY SeriesId, SeriesTitle, SeriesSlug
            ORDER BY SeriesId;
            """;

        return await QueryTvEpisodesAsync<SeriesCharTypeRow>(sql, ct: ct).ConfigureAwait(false);
    }

    /// <summary>
    /// シリーズ × 記号の出現回数セルを取得する。
    /// 各エピソードの <c>title_char_stats.chars</c> JSON を <c>JSON_TABLE</c> で展開し、
    /// 「漢字 (Han / 々)・ひらがな・カタカナ（長音「ー」を含む）・英字・数字・空白でない文字」を記号と判定して
    /// シリーズ × 文字単位の合計を取る。「、」「。」「「」「」」などの句読点も自動的に含まれる。
    /// 戻り値はフラットなセル行群（1 行 = 1 シリーズ内の 1 記号のカウント）。
    /// 列順序のソースは別途 <see cref="GetSymbolsByFirstAppearAsync"/> から取得する。
    /// ピボット組み立て（記号配列と各シリーズ行のセル配列に再編）は呼び出し側で行う。
    /// 「！」は半角 <c>!</c> として <c>title_char_stats</c> に記録されている前提
    /// （Episodes エディタの正規化方針による）。同様に「？」は半角 <c>?</c>、「（）」は半角 <c>()</c>。
    /// </summary>
    public async Task<IReadOnlyList<SeriesSymbolCell>> GetSeriesSymbolCellsAsync(CancellationToken ct = default)
    {
        // 記号判定の REGEXP は GetSymbolsByFirstAppearAsync と完全に揃える（同じ「記号」定義であることを担保）。
        // char_bin（utf8mb4_bin 照合順序の同一文字保証用）でグルーピングし、SeriesId × Char の合計を取る。
        const string sql = """
            SELECT
              s.series_id  AS SeriesId,
              s.title      AS SeriesTitle,
              s.slug       AS SeriesSlug,
              jt.ch        AS `Char`,
              SUM(
                CAST(
                  JSON_EXTRACT(
                    e.title_char_stats,
                    CONCAT('$.chars."', REPLACE(jt.ch, '"', '\\"'), '"')
                  ) AS UNSIGNED
                )
              ) AS Cnt
            FROM episodes e
            JOIN series   s ON s.series_id = e.series_id
            JOIN JSON_TABLE(
                   JSON_KEYS(e.title_char_stats, '$.chars'),
                   '$[*]' COLUMNS (ch VARCHAR(64) PATH '$')
                 ) jt
            WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV')
              -- 記号判定：漢字でもひらがなでもカタカナでも英字でも数字でも空白でもない（句読点・絵文字等を含む）。
              -- 長音「ー」は Unicode ではカタカナでなくひらがな・カタカナ共通の文字なので、明示してカタカナ側に入れる
              -- （記号率・文字種別の集計に使う title_char_stats.categories もカタカナに数えている）
              AND jt.ch NOT REGEXP '\\p{Han}|[々]|\\p{Hiragana}|\\p{Katakana}|[ー]|[A-Za-z]|[0-9]|[ 　]'
            GROUP BY s.series_id, s.title, s.slug, CONVERT(jt.ch USING utf8mb4) COLLATE utf8mb4_bin, jt.ch
            ORDER BY s.series_id;
            """;

        return await QueryTvEpisodesAsync<SeriesSymbolCell>(sql, ct: ct).ConfigureAwait(false);
    }

    /// <summary>
    /// シリーズ × 文字の出現回数セルを、全部の文字について取得する（<see cref="GetSeriesSymbolCellsAsync"/> の、記号に絞らない版）。
    /// 使用文字のランキングで、字ごとに「どの作品で何回使われたか」を出すのに使う。
    /// 戻り値はフラットなセル行群（1 行 = 1 シリーズ内の 1 文字のカウント）。
    /// </summary>
    public async Task<IReadOnlyList<SeriesSymbolCell>> GetSeriesCharCellsAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT
              s.series_id  AS SeriesId,
              s.title      AS SeriesTitle,
              s.slug       AS SeriesSlug,
              jt.ch        AS `Char`,
              SUM(
                CAST(
                  JSON_EXTRACT(
                    e.title_char_stats,
                    CONCAT('$.chars."', REPLACE(jt.ch, '"', '\\"'), '"')
                  ) AS UNSIGNED
                )
              ) AS Cnt
            FROM episodes e
            JOIN series   s ON s.series_id = e.series_id
            JOIN JSON_TABLE(
                   JSON_KEYS(e.title_char_stats, '$.chars'),
                   '$[*]' COLUMNS (ch VARCHAR(64) PATH '$')
                 ) jt
            WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV')
            GROUP BY s.series_id, s.title, s.slug, CONVERT(jt.ch USING utf8mb4) COLLATE utf8mb4_bin, jt.ch
            ORDER BY s.series_id;
            """;

        return await QueryTvEpisodesAsync<SeriesSymbolCell>(sql, ct: ct).ConfigureAwait(false);
    }

    /// <summary>シリーズ別の文字 TOP5 ランキング（DENSE_RANK で「同点同順、次は連番」、各シリーズ TOP5）。 出典 SQL：「歴代シリーズ使用文字ランキング.sql」</summary>
    public async Task<IReadOnlyList<SeriesCharRankRow>> GetTopCharsBySeriesAsync(int topN, CancellationToken ct = default)
    {
        const string sql = """
            WITH per_char AS (
              SELECT
                s.series_id AS SeriesId,
                s.title     AS SeriesTitle,
                s.slug      AS SeriesSlug,
                jt.ch       AS `Char`,
                CAST(
                  JSON_EXTRACT(e.title_char_stats,
                               CONCAT('$.chars."', REPLACE(jt.ch, '"', '\\"'), '"'))
                  AS UNSIGNED
                ) AS Cnt
              FROM episodes e
              JOIN series   s ON s.series_id = e.series_id
              JOIN JSON_TABLE(JSON_KEYS(e.title_char_stats, '$.chars'),
                              '$[*]' COLUMNS (ch VARCHAR(64) PATH '$')) jt
              WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV')
            ),
            ranked AS (
              SELECT
                SeriesId, SeriesTitle, SeriesSlug, `Char`,
                SUM(Cnt) AS Total,
                DENSE_RANK() OVER (PARTITION BY SeriesId ORDER BY SUM(Cnt) DESC) AS `Rank`
              FROM per_char
              GROUP BY SeriesId, SeriesTitle, SeriesSlug, `Char`
            )
            SELECT SeriesId, SeriesTitle, SeriesSlug, `Char`, Total, `Rank`
            FROM ranked
            WHERE `Rank` <= @topN
            ORDER BY SeriesId ASC, `Rank` ASC, `Char` ASC;
            """;

        return await QueryTvEpisodesAsync<SeriesCharRankRow>(sql, new { topN }, ct).ConfigureAwait(false);
    }

    /// <summary>シリーズ別の漢字 TOP5 ランキング（漢字＋繰り返し記号「々」限定。DENSE_RANK で「同点同順、次は連番」、各シリーズ TOP5）。 文字版 <see cref="GetTopCharsBySeriesAsync"/> に既存 <see cref="GetCharRankingKanjiAsync"/> と同一の漢字フィルタを足しただけのもの。</summary>
    public async Task<IReadOnlyList<SeriesCharRankRow>> GetTopKanjiBySeriesAsync(int topN, CancellationToken ct = default)
    {
        const string sql = """
            WITH per_char AS (
              SELECT
                s.series_id AS SeriesId,
                s.title     AS SeriesTitle,
                s.slug      AS SeriesSlug,
                jt.ch       AS `Char`,
                CAST(
                  JSON_EXTRACT(e.title_char_stats,
                               CONCAT('$.chars."', REPLACE(jt.ch, '"', '\\"'), '"'))
                  AS UNSIGNED
                ) AS Cnt
              FROM episodes e
              JOIN series   s ON s.series_id = e.series_id
              JOIN JSON_TABLE(JSON_KEYS(e.title_char_stats, '$.chars'),
                              '$[*]' COLUMNS (ch VARCHAR(64) PATH '$')) jt
              WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV') AND jt.ch REGEXP '\\p{Han}|[々]'
            ),
            ranked AS (
              SELECT
                SeriesId, SeriesTitle, SeriesSlug, `Char`,
                SUM(Cnt) AS Total,
                DENSE_RANK() OVER (PARTITION BY SeriesId ORDER BY SUM(Cnt) DESC) AS `Rank`
              FROM per_char
              GROUP BY SeriesId, SeriesTitle, SeriesSlug, `Char`
            )
            SELECT SeriesId, SeriesTitle, SeriesSlug, `Char`, Total, `Rank`
            FROM ranked
            WHERE `Rank` <= @topN
            ORDER BY SeriesId ASC, `Rank` ASC, `Char` ASC;
            """;

        return await QueryTvEpisodesAsync<SeriesCharRankRow>(sql, new { topN }, ct).ConfigureAwait(false);
    }

    // DTO 群（テンプレに渡す前に Generator 側で Url など解決した派生 DTO に変換する想定）

    /// <summary>文字単位ランキング 1 行。</summary>
    public sealed class CharRankingRow
    {
        public int Rank { get; set; }
        public string Char { get; set; } = "";
        public long TotalCount { get; set; }
        /// <summary>その文字が初めて登場したエピソードの ID（同点時のタイブレーク表示用）。</summary>
        public int FirstEpisodeId { get; set; }
    }

    /// <summary>エピソード単位の整数値ランキング 1 行（文字数・尺など）。</summary>
    public sealed class EpisodeStatRow
    {
        public int Rank { get; set; }
        public int EpisodeId { get; set; }
        public string SeriesTitle { get; set; } = "";
        public string SeriesSlug { get; set; } = "";
        public int SeriesEpNo { get; set; }
        public string TitleText { get; set; } = "";
        public long Value { get; set; }
    }

    /// <summary>エピソード単位の比率値ランキング 1 行（漢字率など）。</summary>
    public sealed class EpisodeRatioRow
    {
        public int Rank { get; set; }
        public int EpisodeId { get; set; }
        public string SeriesTitle { get; set; } = "";
        public string SeriesSlug { get; set; } = "";
        public int SeriesEpNo { get; set; }
        public string TitleText { get; set; } = "";
        public long KanjiCount { get; set; }
        public long TotalCount { get; set; }
        public double Ratio { get; set; }
    }

    /// <summary>シリーズ別文字種別カウント 1 行。</summary>
    public sealed class SeriesCharTypeRow
    {
        public int SeriesId { get; set; }
        public string SeriesTitle { get; set; } = "";
        public string SeriesSlug { get; set; } = "";
        public long Kanji { get; set; }
        public long Hiragana { get; set; }
        public long Katakana { get; set; }
        public long Latin { get; set; }
        public long Digits { get; set; }
        /// <summary>記号（句読点・記号・絵文字・その他）の文字数。</summary>
        public long Symbols { get; set; }
        /// <summary>空白を除いた全文字数（全カテゴリの合計）。</summary>
        public long TotalCount { get; set; }
    }

    /// <summary>シリーズ × 記号 のセル 1 件。</summary>
    public sealed class SeriesSymbolCell
    {
        public int SeriesId { get; set; }
        public string SeriesTitle { get; set; } = "";
        public string SeriesSlug { get; set; } = "";
        /// <summary>記号 1 文字（句読点・絵文字なども含む）。</summary>
        public string Char { get; set; } = "";
        /// <summary>当該シリーズ内での当該記号の合計出現回数。</summary>
        public long Cnt { get; set; }
    }

    /// <summary>シリーズ別文字 TOP-N ランキング 1 行。</summary>
    public sealed class SeriesCharRankRow
    {
        public int SeriesId { get; set; }
        public string SeriesTitle { get; set; } = "";
        public string SeriesSlug { get; set; } = "";
        public string Char { get; set; } = "";
        public long Total { get; set; }
        public int Rank { get; set; }
    }

    // Q-1 サブタイトル統計の 17 ページ化に対応する追加クエリ群。
    // 1 ページ 1 ランキング厳守の方針に合わせて、asc/desc を別メソッドに分離せず単一の
    // bool パラメータで切り替えられるものは流用、新たに必要になったシリーズ単位集計や
    // 記号率・記号初出現順は新メソッドとして追加する。
    // シリーズ単位の集計は TV のみ対象（series.kind_code = 'TV'）。スピンオフ・映画は除外。

    /// <summary>サブタイトル文字数ランキング（既存 <see cref="GetTitleLengthRankingAsync"/>）の薄いラッパ： 多い順（降順）専用エイリアス。Generator から呼び出すときの可読性向上のため。</summary>
    public Task<IReadOnlyList<EpisodeStatRow>> GetTitleLengthDescAsync(int limit, CancellationToken ct = default)
        => GetTitleLengthRankingAsync(ascending: false, limit, ct);

    /// <summary>サブタイトル文字数ランキング（少ない順）。</summary>
    public Task<IReadOnlyList<EpisodeStatRow>> GetTitleLengthAscAsync(int limit, CancellationToken ct = default)
        => GetTitleLengthRankingAsync(ascending: true, limit, ct);

    /// <summary>シリーズ単位 平均文字数ランキング（TV のみ対象）。 平均文字数 = シリーズ内エピソードの空白除く文字数の単純平均。 同点同順（Wimbledon 形式）。</summary>
    /// <param name="ascending">true で少ない順、false で多い順。</param>
    public async Task<IReadOnlyList<SeriesAverageRow>> GetSeriesAverageLengthAsync(bool ascending, int limit, CancellationToken ct = default)
    {
        // ORDER BY 方向を文字列補間で切替（パラメータ化不可）。bool なので SQL インジェクションリスクなし。
        string direction = ascending ? "ASC" : "DESC";
        string sql = $"""
            WITH per_episode AS (
              SELECT
                e.series_id,
                CHAR_LENGTH(REPLACE(REPLACE(COALESCE(e.title_text, ''), ' ', ''), '　', '')) AS Len
              FROM episodes e
              JOIN series s ON s.series_id = e.series_id
              WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV')
                AND s.kind_code = 'TV'
                -- サブタイトル未確定（title_text NULL）の話は集計の母集団から除外する
                AND e.title_text IS NOT NULL
            ),
            per_series AS (
              SELECT
                s.series_id   AS SeriesId,
                s.title       AS SeriesTitle,
                s.slug        AS SeriesSlug,
                AVG(p.Len)    AS Average,
                COUNT(*)      AS EpisodeCount
              FROM per_episode p
              JOIN series s ON s.series_id = p.series_id
              GROUP BY s.series_id, s.title, s.slug
            ),
            ranked AS (
              SELECT
                RANK() OVER (ORDER BY Average {direction}) AS `Rank`,
                SeriesId, SeriesTitle, SeriesSlug, Average, EpisodeCount
              FROM per_series
            )
            SELECT `Rank`, SeriesId, SeriesTitle, SeriesSlug, Average, EpisodeCount
            FROM ranked
            WHERE `Rank` <= @limit
            ORDER BY `Rank` ASC, SeriesId ASC;
            """;

        return await QueryTvEpisodesAsync<SeriesAverageRow>(sql, new { limit }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// TV シリーズの各話のサブタイトルの文字数（空白を除く）を、話ごとに 1 行で返す。
    /// 母集団は <see cref="GetSeriesAverageLengthAsync"/> と同じ（サブタイトル未確定の話は除く）。
    /// 作品ごとの分布（最小値・四分位数・中央値・最大値・最頻値）は、呼び出し側がこの行から求める。
    /// </summary>
    public async Task<IReadOnlyList<SeriesTitleLengthRow>> GetTitleLengthsBySeriesAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT
              e.series_id AS SeriesId,
              CHAR_LENGTH(REPLACE(REPLACE(COALESCE(e.title_text, ''), ' ', ''), '　', '')) AS Len
            FROM episodes e
            WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV')
              -- サブタイトル未確定（title_text NULL）の話は集計の母集団から除外する
              AND e.title_text IS NOT NULL
            ORDER BY e.series_id, e.episode_id;
            """;

        return await QueryTvEpisodesAsync<SeriesTitleLengthRow>(sql, ct: ct).ConfigureAwait(false);
    }

    /// <summary>
    /// TV シリーズの各話のサブタイトルの文字数・漢字の数・記号の数を、話ごとに 1 行で返す。
    /// 数え方は順位のページの集計と同じ式：文字数は空白を除いた字数（<see cref="GetTitleLengthRankingAsync"/>）、
    /// 漢字は漢字と「々」（<see cref="GetKanjiRateEpisodeAsync"/>）、記号は文字種別カウンタの
    /// 記号・句読点・絵文字・その他の合計（<see cref="GetSymbolRateEpisodeAsync"/>）。
    /// サブタイトル未確定の話と、空白を除くと 0 字の話は返さない。
    /// 各話のページの順位・偏差値・分布は、呼び出し側がこの行から求める。
    /// </summary>
    public async Task<IReadOnlyList<EpisodeTitleMetricsRow>> GetTitleMetricsByEpisodeAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT EpisodeId, SeriesId, Len, KanjiCount, SymbolCount
            FROM (
              SELECT
                e.episode_id AS EpisodeId,
                e.series_id  AS SeriesId,
                CHAR_LENGTH(REPLACE(REPLACE(e.title_text, ' ', ''), '　', '')) AS Len,
                CHAR_LENGTH(REGEXP_REPLACE(e.title_text,'[^\\p{Han}々]','')) AS KanjiCount,
                (
                  COALESCE(CAST(JSON_EXTRACT(e.title_char_stats, '$.categories.Symbols') AS UNSIGNED), 0)
                + COALESCE(CAST(JSON_EXTRACT(e.title_char_stats, '$.categories.Punct')   AS UNSIGNED), 0)
                + COALESCE(CAST(JSON_EXTRACT(e.title_char_stats, '$.categories.Emoji')   AS UNSIGNED), 0)
                + COALESCE(CAST(JSON_EXTRACT(e.title_char_stats, '$.categories.Other')   AS UNSIGNED), 0)
                ) AS SymbolCount
              FROM episodes e
              WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV')
                AND e.title_text IS NOT NULL
            ) t
            WHERE Len > 0
            ORDER BY EpisodeId;
            """;

        return await QueryTvEpisodesAsync<EpisodeTitleMetricsRow>(sql, ct: ct).ConfigureAwait(false);
    }

    /// <summary>サブタイトル漢字率ランキング（既存 GetKanjiRatioRankingAsync）の昇降切替版。</summary>
    /// <param name="ascending">true で低い順、false で高い順。</param>
    public async Task<IReadOnlyList<EpisodeRatioRow>> GetKanjiRateEpisodeAsync(bool ascending, int limit, CancellationToken ct = default)
    {
        string direction = ascending ? "ASC" : "DESC";
        string sql = $$"""
            WITH base AS (
              SELECT
                e.episode_id   AS EpisodeId,
                s.title        AS SeriesTitle,
                s.slug         AS SeriesSlug,
                e.series_ep_no AS SeriesEpNo,
                COALESCE(e.title_text, '') AS TitleText,
                CHAR_LENGTH(REGEXP_REPLACE(COALESCE(e.title_text, ''),'[^\\p{Han}々]','')) AS KanjiCount,
                CHAR_LENGTH(REPLACE(REPLACE(COALESCE(e.title_text, ''), ' ', ''), '　', ''))  AS TotalCount
              FROM episodes e
              LEFT JOIN series s ON s.series_id = e.series_id
              WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV')
            ),
            valid AS (
              SELECT EpisodeId, SeriesTitle, SeriesSlug, SeriesEpNo, TitleText,
                     KanjiCount, TotalCount,
                     KanjiCount / TotalCount AS Ratio
              FROM base
              WHERE TotalCount > 0
            ),
            ranked AS (
              SELECT
                RANK() OVER (ORDER BY Ratio {{direction}}) AS `Rank`,
                EpisodeId, SeriesTitle, SeriesSlug, SeriesEpNo, TitleText, KanjiCount, TotalCount, Ratio
              FROM valid
            )
            SELECT `Rank`, EpisodeId, SeriesTitle, SeriesSlug, SeriesEpNo, TitleText, KanjiCount, TotalCount, Ratio
            FROM ranked
            WHERE `Rank` <= @limit
            ORDER BY `Rank` ASC, EpisodeId ASC;
            """;

        return await QueryTvEpisodesAsync<EpisodeRatioRow>(sql, new { limit }, ct).ConfigureAwait(false);
    }

    /// <summary>シリーズ単位 漢字率ランキング（TV のみ対象）。 シリーズ漢字率＝シリーズ内エピソードの (漢字＋々) 合計 ÷ 空白除く全文字 合計。総文字数 0 のシリーズは除外。 同点同順。</summary>
    /// <param name="ascending">true で低い順、false で高い順。</param>
    public async Task<IReadOnlyList<SeriesRatioRow>> GetKanjiRateSeriesAsync(bool ascending, int limit, CancellationToken ct = default)
    {
        string direction = ascending ? "ASC" : "DESC";
        string sql = $$"""
            WITH per_episode AS (
              SELECT
                e.series_id,
                CHAR_LENGTH(REGEXP_REPLACE(COALESCE(e.title_text, ''),'[^\\p{Han}々]','')) AS KanjiCount,
                CHAR_LENGTH(REPLACE(REPLACE(COALESCE(e.title_text, ''), ' ', ''), '　', ''))  AS TotalCount
              FROM episodes e
              JOIN series s ON s.series_id = e.series_id
              WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV')
                AND s.kind_code = 'TV'
                -- サブタイトル未確定（title_text NULL）の話は集計の母集団から除外する
                AND e.title_text IS NOT NULL
            ),
            per_series AS (
              SELECT
                s.series_id        AS SeriesId,
                s.title            AS SeriesTitle,
                s.slug             AS SeriesSlug,
                SUM(p.KanjiCount)  AS KanjiCount,
                SUM(p.TotalCount)  AS TotalCount
              FROM per_episode p
              JOIN series s ON s.series_id = p.series_id
              GROUP BY s.series_id, s.title, s.slug
              HAVING SUM(p.TotalCount) > 0
            ),
            ranked AS (
              SELECT
                RANK() OVER (ORDER BY (KanjiCount / TotalCount) {{direction}}) AS `Rank`,
                SeriesId, SeriesTitle, SeriesSlug, KanjiCount, TotalCount,
                (KanjiCount / TotalCount) AS Ratio
              FROM per_series
            )
            SELECT `Rank`, SeriesId, SeriesTitle, SeriesSlug, KanjiCount, TotalCount, Ratio
            FROM ranked
            WHERE `Rank` <= @limit
            ORDER BY `Rank` ASC, SeriesId ASC;
            """;

        return await QueryTvEpisodesAsync<SeriesRatioRow>(sql, new { limit }, ct).ConfigureAwait(false);
    }

    /// <summary>エピソード単位 記号率ランキング。</summary>
    /// <param name="ascending">true で低い順、false で高い順。</param>
    public async Task<IReadOnlyList<EpisodeRatioRow>> GetSymbolRateEpisodeAsync(bool ascending, int limit, CancellationToken ct = default)
    {
        string direction = ascending ? "ASC" : "DESC";
        // 「記号」の集計対象は categories.Symbols / Punct / Emoji / Other の 4 カテゴリ。
        string sql = $"""
            WITH base AS (
              SELECT
                e.episode_id   AS EpisodeId,
                s.title        AS SeriesTitle,
                s.slug         AS SeriesSlug,
                e.series_ep_no AS SeriesEpNo,
                COALESCE(e.title_text, '') AS TitleText,
                (
                  COALESCE(CAST(JSON_EXTRACT(e.title_char_stats, '$.categories.Symbols') AS UNSIGNED), 0)
                + COALESCE(CAST(JSON_EXTRACT(e.title_char_stats, '$.categories.Punct')   AS UNSIGNED), 0)
                + COALESCE(CAST(JSON_EXTRACT(e.title_char_stats, '$.categories.Emoji')   AS UNSIGNED), 0)
                + COALESCE(CAST(JSON_EXTRACT(e.title_char_stats, '$.categories.Other')   AS UNSIGNED), 0)
                ) AS SymbolCount,
                CHAR_LENGTH(REPLACE(REPLACE(COALESCE(e.title_text, ''), ' ', ''), '　', ''))  AS TotalCount
              FROM episodes e
              LEFT JOIN series s ON s.series_id = e.series_id
              WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV')
            ),
            valid AS (
              SELECT EpisodeId, SeriesTitle, SeriesSlug, SeriesEpNo, TitleText,
                     SymbolCount AS KanjiCount,  -- DTO 互換: KanjiCount フィールドに記号件数を流用
                     TotalCount,
                     SymbolCount / TotalCount AS Ratio
              FROM base
              WHERE TotalCount > 0
            ),
            ranked AS (
              SELECT
                RANK() OVER (ORDER BY Ratio {direction}) AS `Rank`,
                EpisodeId, SeriesTitle, SeriesSlug, SeriesEpNo, TitleText, KanjiCount, TotalCount, Ratio
              FROM valid
            )
            SELECT `Rank`, EpisodeId, SeriesTitle, SeriesSlug, SeriesEpNo, TitleText, KanjiCount, TotalCount, Ratio
            FROM ranked
            WHERE `Rank` <= @limit
            ORDER BY `Rank` ASC, EpisodeId ASC;
            """;

        return await QueryTvEpisodesAsync<EpisodeRatioRow>(sql, new { limit }, ct).ConfigureAwait(false);
    }

    /// <summary>シリーズ単位 記号率ランキング（テレビシリーズのみ対象）。</summary>
    /// <param name="ascending">true で低い順、false で高い順。</param>
    public async Task<IReadOnlyList<SeriesRatioRow>> GetSymbolRateSeriesAsync(bool ascending, int limit, CancellationToken ct = default)
    {
        string direction = ascending ? "ASC" : "DESC";
        string sql = $"""
            WITH per_episode AS (
              SELECT
                e.series_id,
                (
                  COALESCE(CAST(JSON_EXTRACT(e.title_char_stats, '$.categories.Symbols') AS UNSIGNED), 0)
                + COALESCE(CAST(JSON_EXTRACT(e.title_char_stats, '$.categories.Punct')   AS UNSIGNED), 0)
                + COALESCE(CAST(JSON_EXTRACT(e.title_char_stats, '$.categories.Emoji')   AS UNSIGNED), 0)
                + COALESCE(CAST(JSON_EXTRACT(e.title_char_stats, '$.categories.Other')   AS UNSIGNED), 0)
                ) AS SymbolCount,
                CHAR_LENGTH(REPLACE(REPLACE(COALESCE(e.title_text, ''), ' ', ''), '　', '')) AS TotalCount
              FROM episodes e
              JOIN series s ON s.series_id = e.series_id
              WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV')
                AND s.kind_code = 'TV'
                -- サブタイトル未確定（title_text NULL）の話は集計の母集団から除外する
                AND e.title_text IS NOT NULL
            ),
            per_series AS (
              SELECT
                s.series_id         AS SeriesId,
                s.title             AS SeriesTitle,
                s.slug              AS SeriesSlug,
                SUM(p.SymbolCount)  AS KanjiCount,  -- DTO 互換: SeriesRatioRow.KanjiCount に記号合計を流用
                SUM(p.TotalCount)   AS TotalCount
              FROM per_episode p
              JOIN series s ON s.series_id = p.series_id
              GROUP BY s.series_id, s.title, s.slug
              HAVING SUM(p.TotalCount) > 0
            ),
            ranked AS (
              SELECT
                RANK() OVER (ORDER BY (KanjiCount / TotalCount) {direction}) AS `Rank`,
                SeriesId, SeriesTitle, SeriesSlug, KanjiCount, TotalCount,
                (KanjiCount / TotalCount) AS Ratio
              FROM per_series
            )
            SELECT `Rank`, SeriesId, SeriesTitle, SeriesSlug, KanjiCount, TotalCount, Ratio
            FROM ranked
            WHERE `Rank` <= @limit
            ORDER BY `Rank` ASC, SeriesId ASC;
            """;

        return await QueryTvEpisodesAsync<SeriesRatioRow>(sql, new { limit }, ct).ConfigureAwait(false);
    }

    /// <summary>記号出現回数（全件、初使用が早い順）。 「初使用」＝各記号文字が初めて使われたエピソードの放送日。同放送日のときは episode_id 昇順。 漢字限定や TOP 100 ランキングとは違い、TOP N の切捨てはせず全記号を並べる。 戻り値には初使用エピソードのシリーズタイトル・話数・サブタイトル・放送日を含めて、 テンプレ側で「初使用」グループ列の各セルに表示できるようにする。</summary>
    public async Task<IReadOnlyList<SymbolFirstAppearRow>> GetSymbolsByFirstAppearAsync(CancellationToken ct = default)
    {
        // 段階：(1) 文字 × エピソードの行を作る → (2) 文字単位に集計 + 初使用 episode_id を求める →
        // (3) 初使用 episode_id でエピソードと series を JOIN し、表示用の付帯情報を合流。
        const string sql = """
            WITH per_episode_chars AS (
              SELECT
                e.episode_id,
                e.on_air_date,
                jt.ch                                            AS `char`,
                CONVERT(jt.ch USING utf8mb4) COLLATE utf8mb4_bin AS char_bin,
                CAST(
                  JSON_EXTRACT(
                    e.title_char_stats,
                    CONCAT('$.chars."', REPLACE(jt.ch, '"', '\\"'), '"')
                  ) AS UNSIGNED
                ) AS cnt
              FROM episodes e
              JOIN JSON_TABLE(
                     JSON_KEYS(e.title_char_stats, '$.chars'),
                     '$[*]' COLUMNS (ch VARCHAR(64) PATH '$')
                   ) jt
              WHERE e.is_deleted = 0 AND e.series_id IN (SELECT series_id FROM series WHERE kind_code = 'TV')
                -- 記号判定：漢字でもひらがなでもカタカナでも英字でも数字でも空白でもない。
                -- 長音「ー」は Unicode ではカタカナでないので、明示してカタカナ側に入れる
                AND jt.ch NOT REGEXP '\\p{Han}|[々]|\\p{Hiragana}|\\p{Katakana}|[ー]|[A-Za-z]|[0-9]|[ 　]'
            ),
            grouped AS (
              SELECT
                MIN(`char` COLLATE utf8mb4_bin) AS `Char`,
                char_bin,
                SUM(cnt)                       AS TotalCount,
                MIN(on_air_date)               AS FirstBroadcastDate,
                MIN(episode_id)                AS FirstEpisodeId
              FROM per_episode_chars
              GROUP BY char_bin
            )
            SELECT
              g.`Char`                  AS `Char`,
              g.TotalCount              AS TotalCount,
              g.FirstBroadcastDate      AS FirstBroadcastDate,
              g.FirstEpisodeId          AS FirstEpisodeId,
              s.title                   AS FirstSeriesTitle,
              s.slug                    AS FirstSeriesSlug,
              e.series_ep_no            AS FirstSeriesEpNo,
              COALESCE(e.title_text, '') AS FirstTitleText
            FROM grouped g
            JOIN episodes e ON e.episode_id = g.FirstEpisodeId
            JOIN series   s ON s.series_id  = e.series_id
            ORDER BY g.FirstBroadcastDate ASC, g.FirstEpisodeId ASC, g.`Char` ASC;
            """;

        return await QueryTvEpisodesAsync<SymbolFirstAppearRow>(sql, ct: ct).ConfigureAwait(false);
    }

    // 追加 DTO

    /// <summary>シリーズ単位の数値平均ランキング 1 行（平均文字数など）。</summary>
    public sealed class SeriesAverageRow
    {
        public int Rank { get; set; }
        public int SeriesId { get; set; }
        public string SeriesTitle { get; set; } = "";
        public string SeriesSlug { get; set; } = "";
        /// <summary>平均値（小数）。</summary>
        public double Average { get; set; }
        /// <summary>サンプル件数（シリーズ内のエピソード数）。表示参考用。</summary>
        public int EpisodeCount { get; set; }
    }

    /// <summary>1 話ぶんのサブタイトルの文字数（作品ごとの分布を求める材料）。</summary>
    public sealed class SeriesTitleLengthRow
    {
        public int SeriesId { get; set; }
        /// <summary>空白を除いた文字数。</summary>
        public int Len { get; set; }
    }

    /// <summary>1 話ぶんのサブタイトルの文字数・漢字の数・記号の数（各話のページの順位・偏差値を求める材料）。</summary>
    public sealed class EpisodeTitleMetricsRow
    {
        public int EpisodeId { get; set; }
        public int SeriesId { get; set; }
        /// <summary>空白を除いた文字数（1 以上）。</summary>
        public int Len { get; set; }
        /// <summary>漢字と「々」の数。</summary>
        public int KanjiCount { get; set; }
        /// <summary>記号・句読点・絵文字・その他の字の数。</summary>
        public int SymbolCount { get; set; }
    }

    /// <summary>シリーズ単位の比率ランキング 1 行（漢字率・記号率など）。</summary>
    public sealed class SeriesRatioRow
    {
        public int Rank { get; set; }
        public int SeriesId { get; set; }
        public string SeriesTitle { get; set; } = "";
        public string SeriesSlug { get; set; } = "";
        /// <summary>分子（漢字合計、記号合計など）。集計対象に応じて意味が変わる。</summary>
        public long KanjiCount { get; set; }
        /// <summary>分母（空白除く全文字合計）。</summary>
        public long TotalCount { get; set; }
        /// <summary>比率（0.0〜1.0）。</summary>
        public double Ratio { get; set; }
    }

    /// <summary>記号の初出現エピソード情報を含む 1 行。 「初使用」グループ列の各セル（シリーズ / 話数 / サブタイトル / 放送日）への展開に利用する。</summary>
    public sealed class SymbolFirstAppearRow
    {
        public string Char { get; set; } = "";
        public long TotalCount { get; set; }
        /// <summary>その記号が初めて登場したエピソードの放送日。</summary>
        public DateOnly? FirstBroadcastDate { get; set; }
        public int FirstEpisodeId { get; set; }
        /// <summary>初使用エピソードが属するシリーズの表示用タイトル。</summary>
        public string FirstSeriesTitle { get; set; } = "";
        /// <summary>初使用エピソードが属するシリーズのスラッグ（URL 構築用）。</summary>
        public string FirstSeriesSlug { get; set; } = "";
        /// <summary>初使用エピソードのシリーズ内話数。</summary>
        public int FirstSeriesEpNo { get; set; }
        /// <summary>初使用エピソードのサブタイトル本文。</summary>
        public string FirstTitleText { get; set; } = "";
    }
}

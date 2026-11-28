using Dapper;
using MySqlConnector;
using PrecureDataStars.Data.Db;
using PrecureDataStars.Data.Models;

namespace PrecureDataStars.Data.Repositories;

/// <summary>
/// tracks テーブル（物理トラック）の CRUD リポジトリ。
/// 複合主キーは <c>(catalog_no, track_no, sub_order)</c>。通常のトラックは <c>sub_order=0</c> の 1 行で
/// 表し、1 トラックに複数の曲が入っているケース（メドレー、ボーナストラックの複数曲構成、BGM 前後半分割等）
/// では同じ <c>track_no</c> の下に <c>sub_order=1, 2, ...</c> を追加して複数行で表現する。
/// 物理情報（start_lba, length_frames, isrc 等）は <c>sub_order=0</c> の親行にだけ持つ。
/// 子行では NULL/0 でなければトリガーで拒否される。
/// BGM 参照は 2 列の複合外部キー <c>(bgm_series_id, bgm_m_no_detail)</c> で bgm_cues を指す。
/// SONG は <c>song_recording_id</c>（int）で song_recordings を指す。
/// </summary>
public sealed class TracksRepository : RepositoryBase
{
    /// <summary><see cref="TracksRepository"/> の新しいインスタンスを生成する。</summary>
    public TracksRepository(IConnectionFactory factory) : base(factory) { }

    // 共通 SELECT 列
    private const string SelectColumns = """
          catalog_no               AS CatalogNo,
          track_no                 AS TrackNo,
          sub_order                AS SubOrder,
          content_kind_code        AS ContentKindCode,
          song_recording_id        AS SongRecordingId,
          song_size_variant_code   AS SongSizeVariantCode,
          song_part_variant_code   AS SongPartVariantCode,
          bgm_series_id            AS BgmSeriesId,
          bgm_m_no_detail          AS BgmMNoDetail,
          track_title_override     AS TrackTitleOverride,
          start_lba                AS StartLba,
          length_frames            AS LengthFrames,
          sub_start_frames         AS SubStartFrames,
          sub_length_frames        AS SubLengthFrames,
          isrc                     AS Isrc,
          is_data_track            AS IsDataTrack,
          has_pre_emphasis         AS HasPreEmphasis,
          is_copy_permitted        AS IsCopyPermitted,
          cd_text_title            AS CdTextTitle,
          cd_text_performer        AS CdTextPerformer,
          notes                    AS Notes,
          youtube_art_track_id     AS YoutubeArtTrackId,
          youtube_embeddable       AS YoutubeEmbeddable,
          youtube_playability      AS YoutubePlayability,
          youtube_checked_at       AS YoutubeCheckedAt,
          digital_isrc             AS DigitalIsrc,
          digital_isrc_checked_at  AS DigitalIsrcCheckedAt,
          created_at               AS CreatedAt,
          updated_at               AS UpdatedAt,
          created_by               AS CreatedBy,
          updated_by               AS UpdatedBy
        """;

    /// <summary>指定ディスクの全トラック行を取得する（track_no, sub_order 昇順）。 sub_order > 0 の子行も含めて全部返す。親行だけが必要な場合は呼び出し側で sub_order=0 を絞る。</summary>
    public async Task<IReadOnlyList<Track>> GetByCatalogNoAsync(string catalogNo, CancellationToken ct = default)
    {
        string sql = $"""
            SELECT {SelectColumns}
            FROM tracks
            WHERE catalog_no = @catalogNo
            ORDER BY track_no, sub_order;
            """;

        return await QueryListAsync<Track>(sql, new { catalogNo }, ct).ConfigureAwait(false);
    }

    /// <summary>tracks テーブルの全行を取得する（catalog_no, track_no, sub_order 昇順）。 SiteBuilder の SongsGenerator 起動時に「ディスクごとに <see cref="GetByCatalogNoAsync"/> を 順次呼ぶ」N+1 パターンを排除するため、1 度の SQL で全件メモリに載せて、呼び出し側で catalog_no 単位にグルーピングする用途で使う。</summary>
    public async Task<IReadOnlyList<Track>> GetAllAsync(CancellationToken ct = default)
    {
        string sql = $"""
            SELECT {SelectColumns}
            FROM tracks
            ORDER BY catalog_no, track_no, sub_order;
            """;

        return await QueryListAsync<Track>(sql, ct: ct).ConfigureAwait(false);
    }

    /// <summary>指定ディスクのトラックを一括置換する（既存を全削除してから一括 INSERT）。 トランザクション内で実行され、途中失敗時は全体がロールバックされる。 CDAnalyzer の新規登録パスで使用する。既存ディスクの同期では <see cref="UpsertPhysicalInfoForDiscAsync"/> を使うこと （Catalog で磨いた情報を保全するため）。</summary>
    /// <summary>tracks の INSERT 列リスト（21 列）+ VALUES 句。
    /// 配信音源系（<c>youtube_art_track_id</c> / <c>youtube_embeddable</c> / <c>youtube_checked_at</c>）は
    /// 対象外で、<see cref="UpdateArtTrackAssignmentsAsync"/> 専用に分離してある。
    /// <see cref="ReplaceAllForDiscAsync"/> / <see cref="UpsertAsync"/> /
    /// <see cref="UpsertPhysicalInfoAsync"/> / <see cref="UpsertPhysicalInfoForDiscAsync"/> の
    /// 4 経路で共有する。単独 INSERT は末尾に「;」を、UPSERT は ON DUPLICATE KEY UPDATE 句を続ける。</summary>
    private const string InsertAllColumnsSql = """
        INSERT INTO tracks
          (catalog_no, track_no, sub_order, content_kind_code,
           song_recording_id,
           song_size_variant_code, song_part_variant_code,
           bgm_series_id, bgm_m_no_detail,
           track_title_override,
           start_lba, length_frames, sub_start_frames, sub_length_frames, isrc,
           is_data_track, has_pre_emphasis, is_copy_permitted,
           cd_text_title, cd_text_performer, notes,
           created_by, updated_by)
        VALUES
          (@CatalogNo, @TrackNo, @SubOrder, @ContentKindCode,
           @SongRecordingId,
           @SongSizeVariantCode, @SongPartVariantCode,
           @BgmSeriesId, @BgmMNoDetail,
           @TrackTitleOverride,
           @StartLba, @LengthFrames, @SubStartFrames, @SubLengthFrames, @Isrc,
           @IsDataTrack, @HasPreEmphasis, @IsCopyPermitted,
           @CdTextTitle, @CdTextPerformer, @Notes,
           @CreatedBy, @UpdatedBy)
        """;

    /// <summary>物理情報（LBA・尺・ISRC・CD-Text 等）のみを更新対象とする ON DUPLICATE 句。
    /// CDAnalyzer / BDAnalyzer 同期専用の 2 経路（<see cref="UpsertPhysicalInfoAsync"/> /
    /// <see cref="UpsertPhysicalInfoForDiscAsync"/>）で共有する。
    /// 内容種別・歌/劇伴紐付け・タイトル表記・備考（Catalog で磨いた情報）は触らない。</summary>
    private const string PhysicalInfoOnDuplicateSql = """
        ON DUPLICATE KEY UPDATE
          start_lba            = VALUES(start_lba),
          length_frames        = VALUES(length_frames),
          isrc                 = VALUES(isrc),
          is_data_track        = VALUES(is_data_track),
          has_pre_emphasis     = VALUES(has_pre_emphasis),
          is_copy_permitted    = VALUES(is_copy_permitted),
          cd_text_title        = VALUES(cd_text_title),
          cd_text_performer    = VALUES(cd_text_performer),
          updated_by           = VALUES(updated_by);
        """;

    public async Task ReplaceAllForDiscAsync(string catalogNo, IEnumerable<Track> tracks, CancellationToken ct = default)
    {
        const string deleteSql = "DELETE FROM tracks WHERE catalog_no = @catalogNo;";
        const string insertSql = InsertAllColumnsSql + ";";

        await using var conn = await Factory.CreateOpenedAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        try
        {
            await conn.ExecuteAsync(new CommandDefinition(deleteSql, new { catalogNo }, transaction: tx, cancellationToken: ct));
            var prepared = tracks.Select(t =>
            {
                t.CatalogNo = catalogNo;
                return t;
            }).ToList();
            if (prepared.Count > 0)
            {
                await conn.ExecuteAsync(new CommandDefinition(insertSql, prepared, transaction: tx, cancellationToken: ct));
            }
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(ct).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>1 トラック行単位の UPSERT（手動編集用）。キーは (catalog_no, track_no, sub_order)。</summary>
    public async Task UpsertAsync(Track track, CancellationToken ct = default)
    {
        const string sql = InsertAllColumnsSql + "\n" + """
            ON DUPLICATE KEY UPDATE
              content_kind_code      = VALUES(content_kind_code),
              song_recording_id      = VALUES(song_recording_id),
              song_size_variant_code = VALUES(song_size_variant_code),
              song_part_variant_code = VALUES(song_part_variant_code),
              bgm_series_id          = VALUES(bgm_series_id),
              bgm_m_no_detail        = VALUES(bgm_m_no_detail),
              track_title_override   = VALUES(track_title_override),
              start_lba              = VALUES(start_lba),
              length_frames          = VALUES(length_frames),
              sub_start_frames       = VALUES(sub_start_frames),
              sub_length_frames      = VALUES(sub_length_frames),
              isrc                   = VALUES(isrc),
              is_data_track          = VALUES(is_data_track),
              has_pre_emphasis       = VALUES(has_pre_emphasis),
              is_copy_permitted      = VALUES(is_copy_permitted),
              cd_text_title          = VALUES(cd_text_title),
              cd_text_performer      = VALUES(cd_text_performer),
              notes                  = VALUES(notes),
              updated_by             = VALUES(updated_by);
            """;

        await ExecuteAsync(sql, track, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// トラックの物理情報のみを UPSERT する（CDAnalyzer / BDAnalyzer 同期専用）。
    /// このメソッドはディスクから直接読み取れる物理情報（LBA・尺・ISRC・CD-Text 等）
    /// のみを更新対象とし、以下の列は一切触らない:
    /// <list type="bullet">
    ///   <item><c>content_kind_code</c>: トラック内容種別（SONG/BGM/DRAMA 等）</item>
    ///   <item><c>song_recording_id</c>: 歌紐付け</item>
    ///   <item><c>song_size_variant_code</c> / <c>song_part_variant_code</c>: 歌のサイズ・パート種別</item>
    ///   <item><c>bgm_series_id</c> / <c>bgm_m_no_detail</c>: 劇伴紐付け</item>
    ///   <item><c>track_title_override</c>: 収録盤固有タイトル表記（Catalog で磨いた情報）</item>
    ///   <item><c>notes</c>: 備考</item>
    /// </list>
    /// 既存行が無い場合は INSERT する（<c>content_kind_code='OTHER'</c>・紐付け系列は NULL として新規作成）。
    /// 物理情報は親行 (sub_order=0) だけが持つので、CDAnalyzer が提供する Track の SubOrder は常に 0 で呼び出す。
    /// </summary>
    public async Task UpsertPhysicalInfoAsync(Track track, CancellationToken ct = default)
    {
        const string sql = InsertAllColumnsSql + "\n" + PhysicalInfoOnDuplicateSql;

        await ExecuteAsync(sql, track, ct).ConfigureAwait(false);
    }

    /// <summary>指定ディスクの複数トラックの物理情報をまとめて UPSERT する（CDAnalyzer / BDAnalyzer 同期専用）。 既存の tracks 行は <b>削除しない</b>（<see cref="ReplaceAllForDiscAsync"/> との決定的な違い）。 ディスクから読めた各トラックについて物理情報のみを UPSERT する。</summary>
    public async Task UpsertPhysicalInfoForDiscAsync(string catalogNo, IEnumerable<Track> tracks, CancellationToken ct = default)
    {
        await using var conn = await Factory.CreateOpenedAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        try
        {
            const string sql = InsertAllColumnsSql + "\n" + PhysicalInfoOnDuplicateSql;

            // catalog_no / sub_order を強制的に揃えてから UPSERT
            // （物理情報は親行 sub_order=0 だけが保持するため、CDAnalyzer からの呼び出しは常に sub_order=0）
            var prepared = tracks.Select(t =>
            {
                t.CatalogNo = catalogNo;
                t.SubOrder = 0;
                return t;
            });

            foreach (var t in prepared)
            {
                await conn.ExecuteAsync(new CommandDefinition(sql, t, transaction: tx, cancellationToken: ct));
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(ct).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>1 トラック行を削除する（複合 PK 指定）。</summary>
    public async Task DeleteAsync(string catalogNo, byte trackNo, byte subOrder, CancellationToken ct = default)
    {
        const string sql = "DELETE FROM tracks WHERE catalog_no = @CatalogNo AND track_no = @TrackNo AND sub_order = @SubOrder;";
        await ExecuteAsync(sql, new { CatalogNo = catalogNo, TrackNo = trackNo, SubOrder = subOrder }, ct).ConfigureAwait(false);
    }

    /// <summary>指定 track_no に属する全 sub_order 行をまとめて削除する。親行 (sub_order=0) を削除する場合に子行も同時に消したい場面向け。</summary>
    public async Task DeleteAllSubOrdersAsync(string catalogNo, byte trackNo, CancellationToken ct = default)
    {
        const string sql = "DELETE FROM tracks WHERE catalog_no = @CatalogNo AND track_no = @TrackNo;";
        await ExecuteAsync(sql, new { CatalogNo = catalogNo, TrackNo = trackNo }, ct).ConfigureAwait(false);
    }

    /// <summary>閲覧用トラック一覧を取得する。指定ディスク (catalog_no) に属する全トラック行（sub_order 含む全て）を、 内容種別名（翻訳値）・表示タイトル・アーティスト・作詞/作曲/編曲・尺付きで返す。</summary>
    /// <para>タイトル解決順（収録盤固有の表記を最優先）：</para>
    /// <list type="number">
    ///   <item>SONG →（track_title_override があればそれ、無ければ variant_label、無ければ songs.title）にサイズ/パートの注釈を付加</item>
    ///   <item>BGM  → 主タイトル（track_title_override → cd_text_title → menu_title → m_no_detail の優先順）。
    ///     M 番号注釈 <c>(m_no_detail [menu_title])</c> は DiscBrowserForm 側（C#）で付与する</item>
    ///   <item>それ以外 → t.track_title_override があればそれ、無ければ t.cd_text_title</item>
    /// </list>
    /// <para>SONG で variant_label を単独表示する理由: variant_label には派生後の完全タイトル
    /// （例: "DANZEN! ふたりはプリキュア Ver. MaxHeart"）が入る前提のため、親曲名と併記すると
    /// "DANZEN! ふたりはプリキュア (DANZEN! ふたりはプリキュア Ver. MaxHeart)" のような冗長表記になる。
    /// variant_label が非空ならそれ単独で表示し、NULL のときだけ親曲名にフォールバックする。</para>
    /// <para>アーティスト解決順：SONG は歌唱者→CD-Text、BGM は NULL 固定、その他は CD-Text。</para>
    /// <para>作詞・作曲・編曲：
    /// <list type="bullet">
    ///   <item>SONG: songs.lyricist_name / composer_name / arranger_name</item>
    ///   <item>BGM:  作詞は NULL、作曲は bgm_cues.composer_name、編曲は bgm_cues.arranger_name</item>
    ///   <item>それ以外: 全て NULL</item>
    /// </list></para>
    /// <para>BGM メドレー集約用の raw フィールド：<c>BgmMNoDetail</c> / <c>BgmMenuTitle</c> は
    /// bgm_cues の値をそのまま返す。DiscBrowserForm 側で sub_order 複数行を 1 行に集約する際、
    /// これらを "+ 区切り" で連結した注釈として再構築する。SONG / その他の行では NULL。</para>
    /// <para>尺は CD-DA フレーム (length_frames, 1/75 秒単位) を優先（親行のみ保有、子行は NULL）。</para>
    public async Task<IReadOnlyList<TrackBrowserRow>> GetBrowserListByCatalogNoAsync(string catalogNo, CancellationToken ct = default)
    {
        // //   bgm_cues.is_temp_m_no = 1 の行は「仮 M 番号」であり、m_no_detail は内部管理用の
        //   ダミー値（"_temp_034108" 等）になっている。閲覧画面ではそのまま出さず、表示用に
        //   NULL で打ち消して「(Mナンバー不明)」扱いへ寄せる。ここで NULL 化しておけば、
        //   既存の COALESCE 優先順位（track_title_override → cd_text_title → menu_title → m_no_detail）
        //   と C# 側の注釈生成（BuildBgmAnnotationFragment）が自然に「仮番号を使わない」分岐に
        //   落ちるため、閲覧側の挙動と整合する。
        //
        //   menu_title は是非とも表示したいので個別に NULL 判定せず、m_no_detail のみを条件で打ち消す。
        //   作詞/作曲/編曲/尺など他列は従来通り出す（中身の情報は有用なため）。
        const string sql = """
            SELECT
              t.catalog_no            AS CatalogNo,
              t.track_no              AS TrackNo,
              t.sub_order             AS SubOrder,
              t.content_kind_code     AS ContentKindCode,
              tck.name_ja             AS ContentKindName,
              -- タイトルは「ベース部分」のみを SQL で組み立てる。
              -- BGM の M 番号注釈 "(m_no_detail [menu_title])" および sub_order 複数行の集約は、
              -- DiscBrowserForm 側（C#）で BgmMNoDetail / BgmMenuTitle の raw 値を元に再構築する。
              -- 理由: 同一 track_no で sub_order=0/1/2... と複数行がある劇伴トラック（メドレー）を
              -- 1 行に集約したいが、SQL 側で集約とベース文字列を同時に扱うと LEFT JOIN が
              -- 多重になって可読性・性能の両面で劣化するため。
              CASE t.content_kind_code
                WHEN 'SONG' THEN
                  COALESCE(
                    t.track_title_override,
                    CONCAT(
                      -- variant_label が非空ならそれを表示（親曲名とは併記しない）。NULL/空なら親曲名で代替。
                      CASE WHEN sr.variant_label IS NOT NULL AND sr.variant_label <> ''
                           THEN sr.variant_label
                           ELSE sg.title
                      END,
                      CASE WHEN ssv.name_ja IS NOT NULL THEN CONCAT(' [', ssv.name_ja, ']') ELSE '' END,
                      CASE WHEN spv.name_ja IS NOT NULL AND spv.variant_code <> 'VOCAL'
                           THEN CONCAT(' [', spv.name_ja, ']') ELSE '' END
                    ),
                    t.cd_text_title
                  )
                WHEN 'BGM' THEN
                  -- 劇伴のベースタイトル（M 番号注釈は C# 側で付与する）。
                  -- 主タイトル優先順: track_title_override → cd_text_title → menu_title → m_no_detail。
                  -- 仮 M 番号（is_temp_m_no=1）の行では m_no_detail をフォールバック候補から外す。
                  COALESCE(
                    t.track_title_override,
                    t.cd_text_title,
                    bc.menu_title,
                    CASE WHEN bc.is_temp_m_no = 1 THEN NULL ELSE bc.m_no_detail END,
                    ''
                  )
                ELSE
                  -- DRAMA / RADIO / LIVE / TIE_UP / OTHER: override → CD-Text。
                  COALESCE(t.track_title_override, t.cd_text_title)
              END                     AS DisplayTitle,
              -- BGM メドレー集約・単独行注釈のため、bgm_cues の raw 値を別列として流す。
              -- SONG / その他の行では NULL。
              -- is_temp_m_no=1 の行では BgmMNoDetail を NULL にして閲覧 UI の注釈から
              -- 仮番号が漏れないようにする。
              CASE WHEN bc.is_temp_m_no = 1 THEN NULL ELSE bc.m_no_detail END AS BgmMNoDetail,
              bc.menu_title           AS BgmMenuTitle,
              -- BGM はアーティスト列を空欄にする（作曲/編曲は別カラムへ分離したため冗長）。
              CASE t.content_kind_code
                WHEN 'SONG' THEN COALESCE(sr.singer_name, t.cd_text_performer)
                WHEN 'BGM'  THEN NULL
                ELSE t.cd_text_performer
              END                     AS Artist,
              -- 作詞・作曲・編曲の分離カラム。
              -- SONG は songs 側（編曲単位で行が分かれるため arranger_name は songs に存在）、
              -- BGM は bgm_cues 側。劇伴に作詞は無いので NULL 固定。
              CASE t.content_kind_code
                WHEN 'SONG' THEN sg.lyricist_name
                ELSE NULL
              END                     AS Lyricist,
              CASE t.content_kind_code
                WHEN 'SONG' THEN sg.composer_name
                WHEN 'BGM'  THEN bc.composer_name
                ELSE NULL
              END                     AS Composer,
              CASE t.content_kind_code
                WHEN 'SONG' THEN sg.arranger_name
                WHEN 'BGM'  THEN bc.arranger_name
                ELSE NULL
              END                     AS Arranger,
              t.length_frames         AS LengthFrames,
              CASE t.content_kind_code
                WHEN 'BGM'  THEN bc.length_seconds
                ELSE NULL
              END                     AS LengthSecondsFallback,
              t.isrc                  AS Isrc,
              t.notes                 AS Notes
            FROM tracks t
            LEFT JOIN track_content_kinds tck ON tck.kind_code = t.content_kind_code
            LEFT JOIN song_recordings sr      ON sr.song_recording_id = t.song_recording_id
            LEFT JOIN songs sg                ON sg.song_id = sr.song_id
            LEFT JOIN song_size_variants ssv  ON ssv.variant_code = t.song_size_variant_code
            LEFT JOIN song_part_variants spv  ON spv.variant_code = t.song_part_variant_code
            LEFT JOIN bgm_cues bc             ON  bc.series_id   = t.bgm_series_id
                                              AND bc.m_no_detail = t.bgm_m_no_detail
            WHERE t.catalog_no = @catalogNo
            ORDER BY t.track_no, t.sub_order;
            """;

        return await QueryListAsync<TrackBrowserRow>(sql, new { catalogNo }, ct).ConfigureAwait(false);
    }

    /// <summary>指定の song_recording_id を参照しているトラック（＝どのディスクのどのトラックに収録されているか）を取得する。 歌マスタ画面で収録情報パネルに表示するためのクエリ。</summary>
    public async Task<IReadOnlyList<SongRecordingTrackRef>> GetTracksBySongRecordingAsync(int songRecordingId, CancellationToken ct = default)
    {
        const string sql = """
            SELECT
              t.catalog_no        AS CatalogNo,
              t.track_no          AS TrackNo,
              t.sub_order         AS SubOrder,
              d.title             AS DiscTitle,
              p.title             AS ProductTitle,
              p.release_date      AS ReleaseDate,
              t.song_size_variant_code AS SongSizeVariantCode,
              ssv.name_ja              AS SongSizeVariantName,
              t.song_part_variant_code AS SongPartVariantCode,
              spv.name_ja              AS SongPartVariantName,
              t.track_title_override   AS TrackTitleOverride
            FROM tracks t
            JOIN discs d ON d.catalog_no = t.catalog_no
            LEFT JOIN products p ON p.product_catalog_no = d.product_catalog_no
            LEFT JOIN song_size_variants ssv ON ssv.variant_code = t.song_size_variant_code
            LEFT JOIN song_part_variants spv ON spv.variant_code = t.song_part_variant_code
            WHERE t.song_recording_id = @songRecordingId
            ORDER BY p.release_date, t.catalog_no, t.track_no, t.sub_order;
            """;

        return await QueryListAsync<SongRecordingTrackRef>(sql, new { songRecordingId }, ct).ConfigureAwait(false);
    }

    /// <summary>指定の bgm_cue (series_id, m_no_detail) を参照しているトラック一覧を取得する。 劇伴マスタ画面で収録情報パネルに表示するためのクエリ。</summary>
    public async Task<IReadOnlyList<BgmCueTrackRef>> GetTracksByBgmCueAsync(
        int seriesId, string mNoDetail, CancellationToken ct = default)
    {
        const string sql = """
            SELECT
              t.catalog_no        AS CatalogNo,
              t.track_no          AS TrackNo,
              t.sub_order         AS SubOrder,
              d.title             AS DiscTitle,
              p.title             AS ProductTitle,
              p.release_date      AS ReleaseDate,
              t.track_title_override AS TrackTitleOverride
            FROM tracks t
            JOIN discs d ON d.catalog_no = t.catalog_no
            LEFT JOIN products p ON p.product_catalog_no = d.product_catalog_no
            WHERE t.bgm_series_id  = @seriesId
              AND t.bgm_m_no_detail = @mNoDetail
            ORDER BY p.release_date, t.catalog_no, t.track_no, t.sub_order;
            """;

        return await QueryListAsync<BgmCueTrackRef>(sql, new { seriesId, mNoDetail }, ct).ConfigureAwait(false);
    }

    /// <summary>商品 1 点に属する全ディスクのトラックを、配信音源の照合に使う表示タイトル付きで 通し順に取得する。 並びは「ディスク番号 → ディスク品番 → トラック番号 → サブ順」で、複数枚組を 1 本の プレイリストへ平坦化した YouTube 側の並びと対応する。 表示タイトルは収録タイトル（無ければ曲名）＋録音のバリアント表記＋TV サイズ注記を連結したもので、 YouTube 側のトラックタイトルと文字単位で一致する形に揃えてある。</summary>
    /// <param name="productCatalogNo">対象商品の代表品番。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task<IReadOnlyList<ArtTrackMatchRow>> GetArtTrackMatchRowsAsync(
        string productCatalogNo, CancellationToken ct = default)
    {
        const string sql = """
            SELECT t.catalog_no   AS CatalogNo,
                   t.track_no     AS TrackNo,
                   t.sub_order    AS SubOrder,
                   CONCAT(
                     COALESCE(t.track_title_override, s.title, ''),
                     CASE WHEN sr.variant_label IS NULL OR sr.variant_label = ''
                          THEN '' ELSE CONCAT(' ', sr.variant_label) END,
                     CASE WHEN t.song_size_variant_code = 'TV'
                          THEN '(TVサイズ)' ELSE '' END,
                     -- カラオケ等のパート違いは、配信側もタイトル末尾に括弧書きで種別を付けている
                     -- （例「… Light Up！(オリジナル・カラオケ)」）。歌入り（VOCAL）は既定状態で
                     -- 付かないので除外する。
                     CASE WHEN pv.name_ja IS NULL
                            OR t.song_part_variant_code IN ('VOCAL', '_ANY')
                          THEN '' ELSE CONCAT('(', pv.name_ja, ')') END
                   )              AS DisplayTitle,
                   t.youtube_art_track_id AS CurrentArtTrackId,
                   t.youtube_playability  AS CurrentPlayability,
                   s.song_id              AS SongId,
                   t.is_data_track        AS IsDataTrack,
                   -- CD は 75 frames = 1 秒。配信側の再生時間と突き合わせる比較キーにする。
                   CASE WHEN t.length_frames IS NULL OR t.length_frames = 0
                        THEN NULL ELSE ROUND(t.length_frames / 75) END AS LengthSeconds
              FROM tracks t
              JOIN discs d ON d.catalog_no = t.catalog_no
              LEFT JOIN song_recordings sr ON sr.song_recording_id = t.song_recording_id
              LEFT JOIN songs s ON s.song_id = sr.song_id
              LEFT JOIN song_part_variants pv ON pv.variant_code = t.song_part_variant_code
             WHERE d.product_catalog_no = @productCatalogNo
             ORDER BY COALESCE(d.disc_no_in_set, 0), d.catalog_no, t.track_no, t.sub_order;
            """;

        return await QueryListAsync<ArtTrackMatchRow>(sql, new { productCatalogNo }, ct).ConfigureAwait(false);
    }

    /// <summary>配信音源（YouTube アートトラック）の動画 ID・埋め込み可否・再生可否・公開時刻を一括更新する。 取り込み（Catalog）・発売後の探索（ArtTrackDetect）・定期の再確認（ArtTrackRefresh）が書き戻す経路。 トラックの他項目には一切触れないため、Catalog で磨いた内容種別・タイトル表記・物理情報と競合しない。 <paramref name="assignments"/> は (catalog_no, track_no, sub_order) で既存行を指す前提で、 該当行が無ければその要素は単に 0 件更新となる（新規行は作らない）。</summary>
    /// <param name="assignments">更新対象の割り当て。</param>
    /// <param name="checkedAt">埋め込み可否の確認時刻。全要素に同じ値を入れる。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task UpdateArtTrackAssignmentsAsync(
        IEnumerable<ArtTrackAssignment> assignments,
        DateTime checkedAt,
        CancellationToken ct = default)
    {
        const string sql = """
            UPDATE tracks SET
              youtube_art_track_id = @YoutubeArtTrackId,
              youtube_embeddable   = @YoutubeEmbeddable,
              youtube_playability  = @YoutubePlayability,
              youtube_published_at = @YoutubePublishedAt,
              youtube_checked_at   = @CheckedAt
            WHERE catalog_no = @CatalogNo
              AND track_no   = @TrackNo
              AND sub_order  = @SubOrder;
            """;

        var rows = assignments
            .Select(a => new
            {
                a.CatalogNo,
                a.TrackNo,
                a.SubOrder,
                a.YoutubeArtTrackId,
                a.YoutubeEmbeddable,
                a.YoutubePlayability,
                a.YoutubePublishedAt,
                CheckedAt = checkedAt
            })
            .ToList();
        if (rows.Count == 0) return;

        // 全商品の再確認では数千行を 1 行ずつ UPDATE するので、1 行ごとにコミットせず 1 つのトランザクションでまとめて確定する。
        await using var conn = await Factory.CreateOpenedAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        try
        {
            await conn.ExecuteAsync(new CommandDefinition(sql, rows, transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(ct).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>動画 ID が割り当て済みの全トラックを、定期の再確認の対象として取得する。 論理削除した商品のトラックも含める（API から取ったデータを保存している以上、確かめ直す対象になるため）。</summary>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task<IReadOnlyList<ArtTrackRefreshRow>> GetArtTrackRefreshRowsAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT t.catalog_no           AS CatalogNo,
                   t.track_no             AS TrackNo,
                   t.sub_order            AS SubOrder,
                   d.product_catalog_no   AS ProductCatalogNo,
                   t.youtube_art_track_id AS YoutubeArtTrackId,
                   t.youtube_embeddable   AS YoutubeEmbeddable,
                   t.youtube_playability  AS YoutubePlayability
              FROM tracks t
              JOIN discs d ON d.catalog_no = t.catalog_no
             WHERE t.youtube_art_track_id IS NOT NULL
               AND t.youtube_art_track_id <> ''
             ORDER BY d.product_catalog_no, t.catalog_no, t.track_no, t.sub_order;
            """;

        return await QueryListAsync<ArtTrackRefreshRow>(sql, ct: ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 配信版の ISRC の照合に使う、CD のトラックを取得する。論理削除していない商品の、媒体が CD のディスクの
    /// <c>sub_order=0</c> の親行だけで、データトラックは除く（配信のアルバムには入らないため）。
    /// 並びは「商品 → ディスク番号 → ディスク品番 → トラック番号」で、配信のアルバムの「何枚目・何曲目」と対応する。
    /// </summary>
    /// <param name="productCatalogNo">対象商品の代表品番。null なら全商品。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task<IReadOnlyList<DigitalIsrcMatchRow>> GetDigitalIsrcMatchRowsAsync(
        string? productCatalogNo = null, CancellationToken ct = default)
    {
        const string sql = """
            SELECT d.product_catalog_no AS ProductCatalogNo,
                   p.title              AS ProductTitle,
                   p.deezer_album_id    AS DeezerAlbumId,
                   t.catalog_no         AS CatalogNo,
                   d.disc_no_in_set     AS DiscNoInSet,
                   t.track_no           AS TrackNo,
                   t.isrc               AS Isrc,
                   t.digital_isrc       AS DigitalIsrc
              FROM tracks t
              JOIN discs d    ON d.catalog_no = t.catalog_no
              JOIN products p ON p.product_catalog_no = d.product_catalog_no
             WHERE p.is_deleted = 0
               AND d.is_deleted = 0
               AND d.media_format = 'CD'
               AND t.sub_order = 0
               AND t.is_data_track = 0
               AND (@productCatalogNo IS NULL OR d.product_catalog_no = @productCatalogNo)
             ORDER BY d.product_catalog_no, COALESCE(d.disc_no_in_set, 0), d.catalog_no, t.track_no;
            """;

        return await QueryListAsync<DigitalIsrcMatchRow>(sql, new { productCatalogNo }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 配信版の ISRC と確認時刻を書き込む。DeezerIsrcSync が商品 1 点分をまとめて書き戻す経路で、
    /// トラックの他項目には触れない。<paramref name="assignments"/> は (catalog_no, track_no) で
    /// <c>sub_order=0</c> の既存行を指す前提で、該当行が無ければその要素は 0 件更新になる。
    /// </summary>
    /// <param name="assignments">書き込む値。</param>
    /// <param name="checkedAt">確認時刻。全要素に同じ値を入れる。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task UpdateDigitalIsrcsAsync(
        IEnumerable<DigitalIsrcAssignment> assignments,
        DateTime checkedAt,
        CancellationToken ct = default)
    {
        const string sql = """
            UPDATE tracks SET
              digital_isrc            = @DigitalIsrc,
              digital_isrc_checked_at = @CheckedAt
            WHERE catalog_no = @CatalogNo
              AND track_no   = @TrackNo
              AND sub_order  = 0;
            """;

        var rows = assignments
            .Select(a => new { a.CatalogNo, a.TrackNo, a.DigitalIsrc, CheckedAt = checkedAt })
            .ToList();
        if (rows.Count == 0) return;

        await ExecuteAsync(sql, rows, ct).ConfigureAwait(false);
    }
}

/// <summary>配信版の ISRC の照合に使う CD のトラック 1 行（<c>sub_order=0</c> の親行）。</summary>
public sealed class DigitalIsrcMatchRow
{
    public string ProductCatalogNo { get; set; } = "";
    public string ProductTitle { get; set; } = "";

    /// <summary>前回照らした Deezer の album id（<c>products.deezer_album_id</c>）。未照合は NULL。</summary>
    public long? DeezerAlbumId { get; set; }

    public string CatalogNo { get; set; } = "";
    public uint? DiscNoInSet { get; set; }
    public byte TrackNo { get; set; }

    /// <summary>CD の ISRC。</summary>
    public string? Isrc { get; set; }

    /// <summary>今入っている配信版の ISRC。差分の表示に使う。</summary>
    public string? DigitalIsrc { get; set; }
}

/// <summary>1 トラックに書き込む配信版の ISRC。</summary>
public sealed class DigitalIsrcAssignment
{
    public string CatalogNo { get; set; } = "";
    public byte TrackNo { get; set; }
    public string DigitalIsrc { get; set; } = "";
}

/// <summary>定期の再確認の対象となるトラック 1 行。</summary>
public sealed class ArtTrackRefreshRow
{
    public string CatalogNo { get; set; } = "";
    public byte TrackNo { get; set; }
    public byte SubOrder { get; set; }

    /// <summary>トラックが属する商品の代表品番。動画が消えていたときに商品を要確認へ戻すのに使う。</summary>
    public string ProductCatalogNo { get; set; } = "";

    public string YoutubeArtTrackId { get; set; } = "";
    public bool? YoutubeEmbeddable { get; set; }
    public string? YoutubePlayability { get; set; }
}

/// <summary>配信音源の照合に使うトラック 1 行。商品内の全ディスクを通し順に平坦化した並びで返る。</summary>
public sealed class ArtTrackMatchRow
{
    public string CatalogNo { get; set; } = "";
    public byte TrackNo { get; set; }
    public byte SubOrder { get; set; }

    /// <summary>YouTube 側のトラックタイトルと突き合わせる表示タイトル。</summary>
    public string DisplayTitle { get; set; } = "";

    /// <summary>既に割り当て済みの動画 ID（未割り当ては NULL）。再取り込み時の差分表示に使う。</summary>
    public string? CurrentArtTrackId { get; set; }

    /// <summary>今の再生可否（<c>tracks.youtube_playability</c>）。再取り込みで、人が決めた 会員限定かどうかを引き継ぐのに使う。</summary>
    public string? CurrentPlayability { get; set; }

    /// <summary>収録している歌の曲 ID（<c>songs.song_id</c>）。歌でないトラック（劇伴・ドラマなど）は NULL。
    /// 発売後の探索で動画を割り当てたとき、変わった曲のページを検索エンジンへの送信の順番待ちに足すのに使う。</summary>
    public int? SongId { get; set; }

    /// <summary>データトラック（CD-EXTRA など）か。配信のアルバムには入らないので、発売後の探索の照合から外す。</summary>
    public bool IsDataTrack { get; set; }

    /// <summary>トラックの再生時間（秒）。<c>length_frames</c> 未取得なら NULL。
    /// タイトルの表記が揺れても尺が合えば同じ曲とみなせるので、対応付けの手がかりに使う。</summary>
    public int? LengthSeconds { get; set; }
}

/// <summary>1 トラックに対するアートトラック割り当て（配信音源の取り込みによる書き戻し単位）。</summary>
public sealed class ArtTrackAssignment
{
    public string CatalogNo { get; set; } = "";
    public byte TrackNo { get; set; }
    public byte SubOrder { get; set; }

    /// <summary>対応する動画 ID。特定できなかった場合は null（既存値をクリアする意味になる）。</summary>
    public string? YoutubeArtTrackId { get; set; }

    /// <summary>埋め込み可否。未確認は null。</summary>
    public bool? YoutubeEmbeddable { get; set; }

    /// <summary>再生可否（OK / PREMIUM_ONLY / UNPLAYABLE）。未確認は null。
    /// 埋め込み可でも Premium 会員限定のことがあるため、<see cref="YoutubeEmbeddable"/> とは別軸で持つ。</summary>
    public string? YoutubePlayability { get; set; }

    /// <summary>動画が YouTube に公開された時刻（日本時間、<c>tracks.youtube_published_at</c>）。配信が始まった日として使う。
    /// 動画 ID が無い、または API から取れなかったときは null。</summary>
    public DateTime? YoutubePublishedAt { get; set; }
}

/// <summary>DiscBrowserForm 用のトラック行 DTO。TracksRepository が必要テーブルを LEFT JOIN して 翻訳済み表示値（種別名・タイトル・アーティスト・作詞/作曲/編曲・尺）を返却する。</summary>
public sealed class TrackBrowserRow
{
    /// <summary>所属ディスク品番。</summary>
    public string CatalogNo { get; set; } = "";
    /// <summary>トラック番号（1 始まり）。</summary>
    public byte TrackNo { get; set; }
    /// <summary>トラック内順序（通常は 0、メドレー等で 1, 2, ...）。</summary>
    public byte SubOrder { get; set; }
    /// <summary>内容種別コード (SONG/BGM/DRAMA/RADIO/LIVE/TIE_UP/OTHER)。</summary>
    public string? ContentKindCode { get; set; }
    /// <summary>内容種別の日本語表示名（翻訳値）。</summary>
    public string? ContentKindName { get; set; }
    /// <summary>表示タイトル（歌・劇伴・上書き・CD-Text のいずれかから解決済み）。</summary>
    public string? DisplayTitle { get; set; }
    /// <summary>アーティスト／演奏者。BGM は NULL 固定（作曲/編曲は別プロパティに分離）。</summary>
    public string? Artist { get; set; }
    /// <summary>作詞者名。SONG のみ <c>songs.lyricist_name</c> から引く。BGM / その他は NULL。</summary>
    public string? Lyricist { get; set; }
    /// <summary>作曲者名。SONG は <c>songs.composer_name</c>、BGM は <c>bgm_cues.composer_name</c>。 その他は NULL。</summary>
    public string? Composer { get; set; }
    /// <summary>編曲者名。SONG は <c>songs.arranger_name</c>（songs が編曲単位で別行のため songs 側に持つ）、 BGM は <c>bgm_cues.arranger_name</c>。その他は NULL。</summary>
    public string? Arranger { get; set; }
    /// <summary>尺（CD-DA フレーム単位。1/75 秒）。sub_order&gt;0 では NULL。</summary>
    public uint? LengthFrames { get; set; }
    /// <summary>尺のフォールバック（秒）。BGM で cue 側に秒数だけ入っている時に使う。</summary>
    public ushort? LengthSecondsFallback { get; set; }
    /// <summary>ISRC。</summary>
    public string? Isrc { get; set; }
    /// <summary>備考。</summary>
    public string? Notes { get; set; }

    /// <summary>BGM メドレー集約用の raw 値：bgm_cues.m_no_detail。</summary>
    public string? BgmMNoDetail { get; set; }

    /// <summary>BGM メドレー集約用の raw 値：bgm_cues.menu_title。 SONG / DRAMA / RADIO / LIVE / TIE_UP / OTHER では NULL。</summary>
    public string? BgmMenuTitle { get; set; }

    /// <summary>
    /// グリッド表示用のトラック番号文字列。
    /// DB 由来ではなく DiscBrowserForm の集約ロジックで埋める。
    /// <list type="bullet">
    ///   <item>sub_order = 0: <c>"{TrackNo}"</c>（例: "24"）</item>
    ///   <item>sub_order &gt;= 1 (BGM 以外 / 集約されなかった行): <c>"{TrackNo}-{SubOrder+1}"</c>（例: "24-2", "24-3"）</item>
    ///   <item>BGM で同一 track_no に複数 sub_order がある場合は、集約後の 1 行 (sub_order=0 ベース) に対して "{TrackNo}" のみ</item>
    /// </list>
    /// </summary>
    public string? TrackNoDisplay { get; set; }
}

/// <summary>歌マスタ画面で「この録音がどのディスクに収録されているか」を表示するための 1 行。</summary>
public sealed class SongRecordingTrackRef
{
    public string CatalogNo { get; set; } = "";
    public byte TrackNo { get; set; }
    public byte SubOrder { get; set; }
    public string? DiscTitle { get; set; }
    public string? ProductTitle { get; set; }
    public DateOnly? ReleaseDate { get; set; }
    public string? SongSizeVariantCode { get; set; }
    public string? SongSizeVariantName { get; set; }
    public string? SongPartVariantCode { get; set; }
    public string? SongPartVariantName { get; set; }
    public string? TrackTitleOverride { get; set; }
}

/// <summary>劇伴マスタ画面で「この cue がどのディスクに収録されているか」を表示するための 1 行。</summary>
public sealed class BgmCueTrackRef
{
    public string CatalogNo { get; set; } = "";
    public byte TrackNo { get; set; }
    public byte SubOrder { get; set; }
    public string? DiscTitle { get; set; }
    public string? ProductTitle { get; set; }
    public DateOnly? ReleaseDate { get; set; }
    public string? TrackTitleOverride { get; set; }
}

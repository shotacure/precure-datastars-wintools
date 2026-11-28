using Dapper;
using MySqlConnector;
using PrecureDataStars.Data.Db;
using PrecureDataStars.Data.Models;

namespace PrecureDataStars.Data.Repositories;

/// <summary>
/// products テーブル（商品）の CRUD リポジトリ。
/// 商品（販売単位）の一覧取得・検索・追加・更新・論理削除を提供する。
/// 主キーは代表品番（product_catalog_no）。1 枚物は唯一のディスクの品番、
/// 複数枚組は 1 枚目のディスクの品番を採用する。
/// is_deleted=1 の行は既定で除外される。
/// 商品はシリーズ所属を持たない（series_id は <see cref="DiscsRepository"/> 側）。
/// シリーズ別の商品絞り込みが必要な場合は、ディスク側でシリーズ一致する商品代表品番の集合を
/// 集めて二段階でクエリする運用に変更する。
/// <see cref="GetAllAsync"/> の既定並び順を「発売日昇順・同日内は代表品番昇順」に
/// 変更した（データ入力時に時系列で埋めていきやすいため）。従来の降順並びが必要な照合系処理
/// （DiscMatchDialog など）向けに、旧順序の <see cref="GetAllDescAsync"/> を別途残している。
/// 商品の発売元（label）／販売元（distributor）は <c>label_product_company_id</c> /
/// <c>distributor_product_company_id</c> による <c>product_companies</c> への
/// 社名マスタ FK で表現する。
/// Amazon ASIN は <c>amazon_asin_cd</c>（物理パッケージ向け）と
/// <c>amazon_asin_digital</c>（デジタル音源向け）の 2 列で持つ。
/// </summary>
public sealed class ProductsRepository : RepositoryBase
{
    /// <summary><see cref="ProductsRepository"/> の新しいインスタンスを生成する。</summary>
    /// <param name="factory">DB 接続ファクトリ。</param>
    public ProductsRepository(IConnectionFactory factory) : base(factory) { }

    // SELECT 列は SQL 側で一致させる。Title_* 等の null に注意。
    // series_id は discs 側に持つため、本 SELECT には含めない。
    // 商品の発売元・販売元は label_product_company_id / distributor_product_company_id の
    // 社名マスタ FK 列で表現する。
    // Amazon ASIN は物理（_cd）／デジタル（_digital）の 2 列。
    private const string SelectColumns = """
          product_catalog_no             AS ProductCatalogNo,
          title                          AS Title,
          title_short                    AS TitleShort,
          title_en                       AS TitleEn,
          product_kind_code              AS ProductKindCode,
          music_credits_checked          AS MusicCreditsChecked,
          release_date                   AS ReleaseDate,
          price_ex_tax                   AS PriceExTax,
          price_inc_tax                  AS PriceIncTax,
          disc_count                     AS DiscCount,
          label_product_company_id       AS LabelProductCompanyId,
          distributor_product_company_id AS DistributorProductCompanyId,
          amazon_asin_cd                 AS AmazonAsinCd,
          amazon_asin_digital            AS AmazonAsinDigital,
          cover_image_url_cd             AS CoverImageUrlCd,
          cover_image_url_digital        AS CoverImageUrlDigital,
          cover_image_source             AS CoverImageSource,
          cover_image_show_both          AS CoverImageShowBoth,
          cover_image_fetched_at         AS CoverImageFetchedAt,
          amazon_ean                     AS AmazonEan,
          notes                          AS Notes,
          official_url                   AS OfficialUrl,
          youtube_art_track_playlist_id  AS YoutubeArtTrackPlaylistId,
          youtube_art_track_status       AS YoutubeArtTrackStatus,
          youtube_art_track_checked_at   AS YoutubeArtTrackCheckedAt,
          deezer_album_id                AS DeezerAlbumId,
          created_at                     AS CreatedAt,
          updated_at                     AS UpdatedAt,
          created_by                     AS CreatedBy,
          updated_by                     AS UpdatedBy,
          is_deleted                     AS IsDeleted
        """;

    /// <summary>全商品を取得する（発売日昇順、同一日内は代表品番昇順）。 既定の並び順を「時系列昇順（古い順）」に統一。 商品・ディスク管理フォームで過去から順に入力していく運用に合わせたもの。</summary>
    /// <param name="includeDeleted">true の場合、論理削除済みも含める。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task<IReadOnlyList<Product>> GetAllAsync(bool includeDeleted = false, CancellationToken ct = default)
    {
        string sql = $"""
            SELECT {SelectColumns}
            FROM products
            {(includeDeleted ? "" : "WHERE is_deleted = 0")}
            ORDER BY release_date ASC, product_catalog_no ASC;
            """;

        return await QueryListAsync<Product>(sql, ct: ct).ConfigureAwait(false);
    }

    /// <summary>全商品を発売日降順（新しい順）で取得する。 新着優先で一覧したい照合系 UI（DiscMatchDialog の既存候補補助など）向け。</summary>
    public async Task<IReadOnlyList<Product>> GetAllDescAsync(bool includeDeleted = false, CancellationToken ct = default)
    {
        string sql = $"""
            SELECT {SelectColumns}
            FROM products
            {(includeDeleted ? "" : "WHERE is_deleted = 0")}
            ORDER BY release_date DESC, product_catalog_no ASC;
            """;

        return await QueryListAsync<Product>(sql, ct: ct).ConfigureAwait(false);
    }

    /// <summary>代表品番で 1 件取得する。</summary>
    public async Task<Product?> GetByCatalogNoAsync(string productCatalogNo, CancellationToken ct = default)
    {
        string sql = $"""
            SELECT {SelectColumns}
            FROM products
            WHERE product_catalog_no = @productCatalogNo
            LIMIT 1;
            """;

        return await QuerySingleOrDefaultAsync<Product>(sql, new { productCatalogNo }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// キーワード部分一致で商品を検索する（DiscMatchDialog の手動検索や、AttachToProductDialog の商品選択から利用）。
    /// 検索対象列: <c>title</c> / <c>title_short</c> / <c>title_en</c> / <c>product_catalog_no</c>。
    /// 検索対象に <c>product_catalog_no</c> の LIKE を含む。"09013" → "MJSS-09013" のように
    /// 品番末尾の数値だけで既存商品を引き当てるケースに対応する。完全一致を先頭に出したい場合は
    /// 呼び出し側で <see cref="GetByCatalogNoAsync"/> の結果を優先表示する形を採る。
    /// 並びは発売日降順（新着が先頭に来る方が照合の体感が良い）。
    /// </summary>
    public async Task<IReadOnlyList<Product>> SearchByTitleAsync(string keyword, CancellationToken ct = default)
    {
        string sql = $"""
            SELECT {SelectColumns}
            FROM products
            WHERE is_deleted = 0
              AND (title LIKE @kw
                OR title_short LIKE @kw
                OR title_en LIKE @kw
                OR product_catalog_no LIKE @kw)
            ORDER BY release_date DESC, product_catalog_no
            LIMIT 200;
            """;

        var param = new { kw = $"%{keyword}%" };
        return await QueryListAsync<Product>(sql, param, ct).ConfigureAwait(false);
    }

    /// <summary>商品を新規作成する。product_catalog_no（代表品番）は呼び出し側で設定しておく必要がある。</summary>
    public async Task InsertAsync(Product product, CancellationToken ct = default)
    {
        // ASIN 2 列（物理／デジタル）をまとめて挿入する。
        const string sql = """
            INSERT INTO products
              (product_catalog_no,
               title, title_short, title_en, product_kind_code, release_date,
               price_ex_tax, price_inc_tax, disc_count,
               label_product_company_id, distributor_product_company_id,
               amazon_asin_cd, amazon_asin_digital,
               notes, official_url, created_by, updated_by)
            VALUES
              (@ProductCatalogNo,
               @Title, @TitleShort, @TitleEn, @ProductKindCode, @ReleaseDate,
               @PriceExTax, @PriceIncTax, @DiscCount,
               @LabelProductCompanyId, @DistributorProductCompanyId,
               @AmazonAsinCd, @AmazonAsinDigital,
               @Notes, @OfficialUrl, @CreatedBy, @UpdatedBy);
            """;

        await ExecuteAsync(sql, product, ct).ConfigureAwait(false);
    }

    /// <summary>商品情報を更新する（product_catalog_no で UPDATE）。</summary>
    public async Task UpdateAsync(Product product, CancellationToken ct = default)
    {
        // ASIN は物理（_cd）／デジタル（_digital）の 2 列を独立に更新する。
        const string sql = """
            UPDATE products SET
              title                          = @Title,
              title_short                    = @TitleShort,
              title_en                       = @TitleEn,
              product_kind_code              = @ProductKindCode,
              release_date                   = @ReleaseDate,
              price_ex_tax                   = @PriceExTax,
              price_inc_tax                  = @PriceIncTax,
              disc_count                     = @DiscCount,
              label_product_company_id       = @LabelProductCompanyId,
              distributor_product_company_id = @DistributorProductCompanyId,
              amazon_asin_cd                 = @AmazonAsinCd,
              amazon_asin_digital            = @AmazonAsinDigital,
              -- cover_image_* は本汎用更新では触らない（商品編集フォームの保存で
              -- 取得済み画像 URL を誤って消さないため）。更新は UpdateCoverImageAsync 専用。
              -- youtube_art_track_* も本汎用更新では触らない（プレイリスト ID と取り込み状態は
              -- UpdateArtTrackPlaylistAsync 専用。商品編集フォームの保存で sweeper の成果を
              -- 巻き戻さないため、cover_image_* と同じ扱いに揃える）。
              notes                          = @Notes,
              official_url                   = @OfficialUrl,
              updated_by                     = @UpdatedBy,
              is_deleted                     = @IsDeleted
            WHERE product_catalog_no = @ProductCatalogNo;
            """;

        await ExecuteAsync(sql, product, ct).ConfigureAwait(false);
    }

    /// <summary>ジャケット画像のキャッシュ情報（CD/デジタル両 URL・採用ソース・取得日時）を更新する。 画像取得タスク（Catalog 側の手動操作や AmazonSync バッチ）から呼ぶ専用メソッド。 CD・デジタル両系統の画像 URL を両列に保存し、表示に使う方を <paramref name="coverImageSource"/> で指定する。 商品の他項目には一切触れないため、編集フォームの保存と競合しない。 各 URL は該当 ASIN が無い／取得できなければ null。採用ソースの取り得る値は <c>amazon_cd</c> / <c>amazon_digital</c> / null（未選択）。</summary>
    /// <param name="productCatalogNo">対象商品の代表品番。</param>
    /// <param name="coverImageUrlCd">CD ASIN から取得した画像 URL（無ければ null）。</param>
    /// <param name="coverImageUrlDigital">デジタル ASIN から取得した画像 URL（無ければ null）。</param>
    /// <param name="coverImageSource">表示に採用するソース（<c>amazon_cd</c> / <c>amazon_digital</c> / null）。</param>
    /// <param name="fetchedAt">取得日時。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task UpdateCoverImagesAsync(
        string productCatalogNo,
        string? coverImageUrlCd,
        string? coverImageUrlDigital,
        string? coverImageSource,
        DateTime fetchedAt,
        CancellationToken ct = default)
    {
        const string sql = """
            UPDATE products SET
              cover_image_url_cd      = @CoverImageUrlCd,
              cover_image_url_digital = @CoverImageUrlDigital,
              cover_image_source      = @CoverImageSource,
              cover_image_fetched_at  = @FetchedAt
            WHERE product_catalog_no = @ProductCatalogNo;
            """;

        await ExecuteAsync(sql, new
        {
            ProductCatalogNo = productCatalogNo,
            CoverImageUrlCd = coverImageUrlCd,
            CoverImageUrlDigital = coverImageUrlDigital,
            CoverImageSource = coverImageSource,
            FetchedAt = fetchedAt
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Amazon の CD の ASIN から取った EAN（JAN）を更新する。AmazonSync がジャケット画像の取り直しと同じ巡回で呼ぶ専用メソッド
    /// （画像と同じく毎日入れ替える）。取れなかったときは null で空にする。商品の他項目には触れない。
    /// </summary>
    /// <param name="productCatalogNo">対象商品の代表品番。</param>
    /// <param name="amazonEan">EAN（13 桁。無ければ null）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task UpdateAmazonEanAsync(string productCatalogNo, string? amazonEan, CancellationToken ct = default)
    {
        const string sql = """
            UPDATE products SET amazon_ean = @AmazonEan
            WHERE product_catalog_no = @ProductCatalogNo;
            """;

        await ExecuteAsync(sql, new { ProductCatalogNo = productCatalogNo, AmazonEan = amazonEan }, ct).ConfigureAwait(false);
    }

    /// <summary>表示に採用するジャケット画像ソース（代表）と「詳細で両方表示するか」だけを更新する。 Catalog の商品エディタで CD / デジタルを明示選択したときに呼ぶ。 既に両 URL は保存済みの前提で、採用フラグのみ切り替える（URL・取得日時は触らない）。</summary>
    /// <param name="productCatalogNo">対象商品の代表品番。</param>
    /// <param name="coverImageSource">採用ソース（代表。<c>amazon_cd</c> / <c>amazon_digital</c> / null）。</param>
    /// <param name="coverImageShowBoth">商品詳細で CD・デジタル両方を並べて表示するか。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task UpdateCoverImageSelectionAsync(
        string productCatalogNo,
        string? coverImageSource,
        bool coverImageShowBoth,
        CancellationToken ct = default)
    {
        const string sql = """
            UPDATE products SET
              cover_image_source    = @CoverImageSource,
              cover_image_show_both = @CoverImageShowBoth
            WHERE product_catalog_no = @ProductCatalogNo;
            """;

        await ExecuteAsync(sql, new
        {
            ProductCatalogNo = productCatalogNo,
            CoverImageSource = coverImageSource,
            CoverImageShowBoth = coverImageShowBoth
        }, ct).ConfigureAwait(false);
    }

    /// <summary>配信音源（YouTube アートトラック）のプレイリスト ID と取り込み状態を更新する。 Catalog の商品エディタでプレイリスト ID を手入力したときと、YouTubeMusicSync の自動探索の 両方から呼ぶ専用メソッド。商品の他項目には触れないため、編集フォームの保存と競合しない。 <paramref name="status"/> は <c>MATCHED</c> / <c>AMBIGUOUS</c> / <c>NOT_FOUND</c> / <c>MANUAL</c> のいずれか。 候補が見つからなかった場合は <paramref name="playlistId"/> に null を渡し、状態だけを <c>NOT_FOUND</c> で 記録する（次回の探索対象から外して再開できるようにするため）。</summary>
    /// <param name="productCatalogNo">対象商品の代表品番。</param>
    /// <param name="playlistId">プレイリスト ID（<c>OLAK5uy_...</c>）。特定できなければ null。</param>
    /// <param name="status">取り込み状態。</param>
    /// <param name="checkedAt">取り込み・照合の実行時刻。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task UpdateArtTrackPlaylistAsync(
        string productCatalogNo,
        string? playlistId,
        string? status,
        DateTime checkedAt,
        CancellationToken ct = default)
    {
        const string sql = """
            UPDATE products SET
              youtube_art_track_playlist_id = @PlaylistId,
              youtube_art_track_status      = @Status,
              youtube_art_track_checked_at  = @CheckedAt
            WHERE product_catalog_no = @ProductCatalogNo;
            """;

        await ExecuteAsync(sql, new
        {
            ProductCatalogNo = productCatalogNo,
            PlaylistId = playlistId,
            Status = status,
            CheckedAt = checkedAt
        }, ct).ConfigureAwait(false);
    }

    /// <summary>配信版の ISRC を照らした Deezer の album id を書き込む。DeezerIsrcSync の書き戻し経路で、商品の他項目には触れない。</summary>
    /// <param name="productCatalogNo">対象商品の代表品番。</param>
    /// <param name="deezerAlbumId">Deezer の album id。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task UpdateDeezerAlbumIdAsync(
        string productCatalogNo, long deezerAlbumId, CancellationToken ct = default)
    {
        const string sql = """
            UPDATE products SET deezer_album_id = @DeezerAlbumId
            WHERE product_catalog_no = @ProductCatalogNo;
            """;

        await ExecuteAsync(sql, new { ProductCatalogNo = productCatalogNo, DeezerAlbumId = deezerAlbumId }, ct).ConfigureAwait(false);
    }

    /// <summary>配信音源の取り込み状態だけを <c>AMBIGUOUS</c>（あとで人が確認する目印）にする。 定期の再確認で、割り当て済みの動画が消えていた・再生できなくなっていた商品に付ける。 プレイリスト ID と取り込み時刻には触れない。</summary>
    /// <param name="productCatalogNos">対象商品の代表品番。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task MarkArtTrackAmbiguousAsync(
        IEnumerable<string> productCatalogNos, CancellationToken ct = default)
    {
        const string sql = """
            UPDATE products SET youtube_art_track_status = 'AMBIGUOUS'
            WHERE product_catalog_no = @ProductCatalogNo;
            """;

        var rows = productCatalogNos.Distinct(StringComparer.Ordinal)
            .Select(no => new { ProductCatalogNo = no })
            .ToList();
        if (rows.Count == 0) return;

        await ExecuteAsync(sql, rows, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 発売後の探し（ArtTrackDetect）の対象から外す盤の条件（<c>products</c> を <c>p</c> と呼ぶ SQL の WHERE に足す）。
    /// 配信のプレイリストと動画 ID は配信されている版 1 つにだけ入れる決まりなので、CD 以外のディスク（DVD・Blu-ray）を含む盤
    /// （CD+DVD 盤など）と、題に「限定」を含む盤（限定盤）は探さない。配信の版は、同じ中身の通常盤の側で結び付く。
    /// ライブの会場などで配る特典の盤（商品の種別がライブ特典スペシャルCD〔<c>LIVE_NOVELTY</c>〕）、ラジオの盤（種別 <c>RADIO</c>。
    /// Web ラジオの CD・Blu-ray などの特典のラジオ CD）、題に「特典」を含む盤（特典ドラマCD など）は配信されないので探さない。
    /// ライブアルバム（<c>LIVE_ALBUM</c>）・CDえほん（<c>CD_BOOK</c>）・ボーカルベストBOX（<c>VOCAL_BEST_BOX</c>）・コレクション（<c>COLLECTION</c>）の盤も、
    /// 配信の版が 1 盤も見つかっていない種別なので探さない。
    /// </summary>
    private const string ArtTrackDetectEditionFilter = """
               AND p.product_kind_code NOT IN ('LIVE_NOVELTY', 'RADIO', 'LIVE_ALBUM', 'CD_BOOK', 'VOCAL_BEST_BOX', 'COLLECTION')
               AND p.title NOT LIKE '%特典%'
               AND p.title NOT LIKE '%限定%'
               AND NOT EXISTS (SELECT 1 FROM discs d
                                WHERE d.product_catalog_no = p.product_catalog_no
                                  AND d.media_format <> 'CD')
        """;

    /// <summary>発売後のアートトラックを探しに行く盤を選ぶ（ArtTrackDetect）。
    /// 論理削除していない、取り込み状態が空（未処理）の盤のうち、CD+DVD 盤・限定盤・配信されない種別や特典の盤（<see cref="ArtTrackDetectEditionFilter"/>）を除き、発売日が
    /// <paramref name="today"/> の <paramref name="fromDays"/> 日前から <paramref name="toDays"/> 日前までで、
    /// 最後に探してから <paramref name="intervalDays"/> 日以上たったもの（探したことが無いものを含む）。発売日の古い順。</summary>
    /// <param name="today">今日の日付。</param>
    /// <param name="fromDays">発売から何日たったら探し始めるか。</param>
    /// <param name="toDays">発売から何日まで探すか。</param>
    /// <param name="intervalDays">探す間をあける日数。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task<IReadOnlyList<ArtTrackDetectCandidate>> GetArtTrackDetectCandidatesAsync(
        DateTime today, int fromDays, int toDays, int intervalDays, CancellationToken ct = default)
    {
        const string sql = """
            SELECT p.product_catalog_no            AS ProductCatalogNo,
                   p.title                         AS Title,
                   p.release_date                  AS ReleaseDate,
                   p.youtube_art_track_searched_at AS SearchedAt
              FROM products p
             WHERE p.is_deleted = 0
               AND p.youtube_art_track_status IS NULL
               AND p.release_date BETWEEN DATE_SUB(@Today, INTERVAL @ToDays DAY) AND DATE_SUB(@Today, INTERVAL @FromDays DAY)
               AND (p.youtube_art_track_searched_at IS NULL
                    OR p.youtube_art_track_searched_at <= DATE_SUB(@Today, INTERVAL @IntervalDays DAY))
            """ + ArtTrackDetectEditionFilter + """
             ORDER BY p.release_date, p.product_catalog_no;
            """;

        return await QueryListAsync<ArtTrackDetectCandidate>(sql,
            new { Today = today.Date, FromDays = fromDays, ToDays = toDays, IntervalDays = intervalDays }, ct).ConfigureAwait(false);
    }

    /// <summary>発売後の探しの期間を過ぎても見つからなかった盤を選ぶ（ArtTrackDetect が <c>NOT_FOUND</c> にする）。
    /// 取り込み状態が空のまま、1 度でも探したことがあり、発売日が <paramref name="toDays"/> 日より前のもの。
    /// 探したことの無い古い盤（探しを始める前からある盤）と、CD+DVD 盤・限定盤・配信されない種別や特典の盤（<see cref="ArtTrackDetectEditionFilter"/>）は対象にしない。</summary>
    /// <param name="today">今日の日付。</param>
    /// <param name="toDays">発売から何日まで探すか。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task<IReadOnlyList<ArtTrackDetectCandidate>> GetArtTrackDetectExpiredAsync(
        DateTime today, int toDays, CancellationToken ct = default)
    {
        const string sql = """
            SELECT p.product_catalog_no            AS ProductCatalogNo,
                   p.title                         AS Title,
                   p.release_date                  AS ReleaseDate,
                   p.youtube_art_track_searched_at AS SearchedAt
              FROM products p
             WHERE p.is_deleted = 0
               AND p.youtube_art_track_status IS NULL
               AND p.youtube_art_track_searched_at IS NOT NULL
               AND p.release_date < DATE_SUB(@Today, INTERVAL @ToDays DAY)
            """ + ArtTrackDetectEditionFilter + """
             ORDER BY p.release_date, p.product_catalog_no;
            """;

        return await QueryListAsync<ArtTrackDetectCandidate>(sql, new { Today = today.Date, ToDays = toDays }, ct).ConfigureAwait(false);
    }

    /// <summary>アートトラックを最後に探しに行った時刻（<c>youtube_art_track_searched_at</c>）と、
    /// 必要なら取り込み状態・照合の時刻を書く（ArtTrackDetect の書き戻し経路）。
    /// <paramref name="status"/> が null のときは状態と照合の時刻に触れず、探した時刻だけを書く（まだ見つからなかった盤）。
    /// プレイリスト ID には触れない（探しはプレイリストを使わないため）。</summary>
    /// <param name="productCatalogNo">対象商品の代表品番。</param>
    /// <param name="searchedAt">探しに行った時刻。</param>
    /// <param name="status">書く取り込み状態（<c>MATCHED</c> / <c>AMBIGUOUS</c> / <c>NOT_FOUND</c>）。null なら書かない。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task UpdateArtTrackSearchAsync(
        string productCatalogNo, DateTime searchedAt, string? status, CancellationToken ct = default)
    {
        const string sql = """
            UPDATE products SET
              youtube_art_track_searched_at = @SearchedAt,
              youtube_art_track_status      = COALESCE(@Status, youtube_art_track_status),
              youtube_art_track_checked_at  = CASE WHEN @Status IS NULL THEN youtube_art_track_checked_at ELSE @SearchedAt END
            WHERE product_catalog_no = @ProductCatalogNo;
            """;

        await ExecuteAsync(sql, new { ProductCatalogNo = productCatalogNo, SearchedAt = searchedAt, Status = status }, ct).ConfigureAwait(false);
    }

    /// <summary>論理削除（is_deleted=1）。</summary>
    public async Task SoftDeleteAsync(string productCatalogNo, string? updatedBy, CancellationToken ct = default)
    {
        const string sql = "UPDATE products SET is_deleted = 1, updated_by = @UpdatedBy WHERE product_catalog_no = @ProductCatalogNo;";
        await ExecuteAsync(sql, new { ProductCatalogNo = productCatalogNo, UpdatedBy = updatedBy }, ct).ConfigureAwait(false);
    }
}

/// <summary>発売後のアートトラックを探しに行く盤 1 点（ArtTrackDetect）。</summary>
public sealed class ArtTrackDetectCandidate
{
    /// <summary>代表品番。</summary>
    public string ProductCatalogNo { get; set; } = "";

    /// <summary>盤の名前（<c>products.title</c>）。アートトラックの概要欄のアルバム名と照らす。</summary>
    public string Title { get; set; } = "";

    /// <summary>発売日。アートトラックの概要欄の「Released on」と照らす。</summary>
    public DateTime ReleaseDate { get; set; }

    /// <summary>最後に探しに行った時刻。探したことが無ければ null。</summary>
    public DateTime? SearchedAt { get; set; }
}

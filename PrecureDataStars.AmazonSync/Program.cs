using System;
using System.Collections.Generic;
using System.Configuration;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PrecureDataStars.AmazonPaApi;
using PrecureDataStars.Data.Db;
using PrecureDataStars.Data.Models;
using PrecureDataStars.Data.Repositories;

namespace PrecureDataStars.AmazonSync;

/// <summary>
/// products / books テーブルから ASIN を持つ行を抽出し、Creators API GetItems を叩いて
/// ジャケット・表紙画像 URL（m.media-amazon.com 系）を <c>cover_image_*</c> に書き戻すバッチ。
/// 取得元コードは音楽商品が <c>amazon_cd</c> / <c>amazon_digital</c>、書籍が
/// <c>amazon_print</c> / <c>amazon_kindle</c>。代表の既定優先は音楽がデジタル、書籍が紙。
/// 書籍については取り込み（<c>--import-book</c>）と紙版合流（<c>--attach-print</c>）も担う。
/// <para>
/// CLI 引数：
/// <list type="bullet">
///   <item><c>--all</c>: 鮮度に関わらず全件強制再取得</item>
///   <item><c>--upgrade-cd-to-digital</c>: cover_image_source='amazon_cd'（CD 由来）かつデジタル ASIN を持つ商品に限り、デジタル由来へ差し替える</item>
///   <item><c>--asin B0XXXXXXXX</c>: 単一 ASIN だけテスト取得（DB 更新なし・診断表示のみ）</item>
///   <item><c>--search "キーワード"</c>: キーワード検索のテスト（DB 更新なし・診断表示のみ）</item>
///   <item><c>--index Books</c>: <c>--search</c> の検索カテゴリ（Music / DigitalMusic / Books / KindleStore、既定 Books）</item>
///   <item><c>--extended</c>: 拡張リソース（著者ロール・ISBN・ページ数・判型・カテゴリ）を要求する。書籍系の検索では既定で有効</item>
///   <item><c>--raw</c>: 生レスポンス JSON もダンプする</item>
///   <item><c>--import-book --print-asin X [--kindle-asin Y] [--series 3,7] [--genres MOOK,SETTING_BOOK]</c>:
///         ASIN から書籍を books 系テーブルへ登録する（<c>--dry-run</c> で内容確認のみ）</item>
///   <item><c>--attach-print --book-id N --print-asin X</c>: 登録済み書籍へ紙版の ASIN・ISBN・
///         ページ数・価格・書影を合流させる（電子だけで登録した書籍に紙版を足す用途）</item>
///   <item><c>--target products|books|all</c>: 巡回対象（既定 products。books は書籍の表紙のみ、all は両方）</item>
///   <item><c>--shop-check</c>: 販売中の商品の枠の候補（series_shop_items の行と、作品に結び付く音楽商品）が Amazon で
///         売られているかを確かめて書き戻す。<c>--all</c> を付けると全部、付けなければ手で入れた行と発売から 1 年以内の音楽商品だけ</item>
///   <item><c>--offers</c>: <c>--asin</c> のテスト取得で、販売の状態（在庫・新品か中古か・売り手）を見るリソースを要求する</item>
///   <item><c>--dry-run</c>: DB 更新せず取得結果だけ表示</item>
///   <item>引数なし: 鮮度切れ（未取得 or 20 時間以上前）のみ取得</item>
/// </list>
/// </para>
/// 巡回では ASIN を 10 件ずつまとめて GetItems で引き、Creators API のレート制限（1 TPS）を順守するため、
/// 各リクエストの間に 1100 ms の sleep を入れる。
/// Amazon アソシエイトの Creators API 使用要件は、画像のリンクを最長 24 時間までしか保存させないので、
/// 本番デプロイ（scripts/deploy.ps1）が毎回これを流し、毎日の定時デプロイで全件が 24 時間以内に取り直される。
/// Amazon が答えたうえで画像が無かった側（ASIN が無効になった・画像が載っていない）は保存していた URL を空にし、
/// 通信・応答の失敗があった商品・書籍は書き換えずに次の巡回で取り直す。
/// </summary>
public static class Program
{
    /// <summary>
    /// 鮮度判定の閾値（時間）。これより古い／未取得を再取得対象とする。
    /// 画像のリンクの保存は最長 24 時間なので、毎日 1 回の巡回で前日の取得分が必ず対象に入るよう、24 時間より短くしてある。
    /// </summary>
    private const int StaleHours = 20;

    /// <summary>Creators API レート制限（1 TPS）順守のためのリクエスト間隔ミリ秒。</summary>
    private const int RateLimitDelayMs = 1100;

    /// <summary>GetItems 1 回に載せられる ASIN の上限。</summary>
    private const int GetItemsBatchSize = 10;

    public static async Task<int> Main(string[] args)
    {
        try
        {
            // CLI 引数のパース
            bool all = args.Any(a => a.Equals("--all", StringComparison.OrdinalIgnoreCase));
            bool dryRun = args.Any(a => a.Equals("--dry-run", StringComparison.OrdinalIgnoreCase));
            // 既存の cover_image_source='amazon_cd'（CD 由来）の画像を、デジタル ASIN があるものに限って
            // デジタル由来へ差し替えるモード。CD（特に廃盤）は素人写真リスクがあるため、
            // 事業者アップが確実なデジタル画像へ「格上げ」する用途。
            bool upgradeCdToDigital = args.Any(a => a.Equals("--upgrade-cd-to-digital", StringComparison.OrdinalIgnoreCase));
            string? singleAsin = ReadOptionValue(args, "--asin");
            string? searchKeywords = ReadOptionValue(args, "--search");
            string searchIndexName = ReadOptionValue(args, "--index") ?? "Books";
            // 拡張リソース（著者ロール・ISBN・ページ数・判型・カテゴリ）を要求するか。
            // 書籍系の検索・取得は既定で拡張、音楽系は従来どおり最小集合。
            bool extended = args.Any(a => a.Equals("--extended", StringComparison.OrdinalIgnoreCase));
            bool raw = args.Any(a => a.Equals("--raw", StringComparison.OrdinalIgnoreCase));
            // 書籍取り込みモードのパラメータ。--import-book と併せて使う。
            bool importBook = args.Any(a => a.Equals("--import-book", StringComparison.OrdinalIgnoreCase));
            // 既存書籍への紙版合流モード（--attach-print --book-id N --print-asin X）。
            bool attachPrint = args.Any(a => a.Equals("--attach-print", StringComparison.OrdinalIgnoreCase));
            string? bookIdArg = ReadOptionValue(args, "--book-id");
            string? printAsin = ReadOptionValue(args, "--print-asin");
            string? kindleAsin = ReadOptionValue(args, "--kindle-asin");
            string? seriesIdsArg = ReadOptionValue(args, "--series");
            string? genreCodesArg = ReadOptionValue(args, "--genres");

            // Creators API クライアント（App.config のキーから）
            var paApi = PaApiClientFactory.TryCreateFromAppConfig();
            if (paApi == null)
            {
                Console.Error.WriteLine("ERROR: App.config に PaApi.CredentialId / PaApi.CredentialSecret / PaApi.CredentialVersion / PaApi.PartnerTag が設定されていません。");
                return 2;
            }

            // 単一 ASIN モード（接続不要のテスト用途）
            if (!string.IsNullOrWhiteSpace(singleAsin))
            {
                // --offers は販売の状態（在庫・新品か中古か・売り手）を見るリソースで取る。
                bool offers = args.Any(a => a.Equals("--offers", StringComparison.OrdinalIgnoreCase));
                Console.WriteLine($"単一 ASIN テスト取得: {singleAsin}{(offers ? "（販売の状態）" : extended ? "（拡張リソース）" : "")}");
                var item = await paApi.GetItemAsync(singleAsin!, CancellationToken.None,
                    offers ? PaResourceSet.Offers : extended ? PaResourceSet.Extended : PaResourceSet.Standard);
                if (item == null)
                {
                    Console.WriteLine("該当商品なし、または応答が空でした。");
                    // GetItems のレスポンス構造（topkey "itemResults" → items[]）が想定と違うと
                    // パースで弾かれて item==null になる。生 JSON を吐いて実際のキー構造を確認する。
                    if (!string.IsNullOrEmpty(paApi.LastRawResponseJson))
                    {
                        Console.WriteLine();
                        Console.WriteLine("--- 生レスポンス JSON（診断用ダンプ） ---");
                        Console.WriteLine(paApi.LastRawResponseJson);
                    }
                    else
                    {
                        Console.WriteLine("(LastRawResponseJson も空 = HTTP 自体が失敗、または応答本文なし)");
                    }
                    return 0;
                }
                DumpItem(item);
                // 画像 URL が空のとき、API レスポンス側の構造（images.primary.* が来ているかどうか）を
                // 切り分けたいケースが頻発するため、診断用に生 JSON を末尾に丸ごと吐く。
                // --raw 指定時は無条件で吐く。
                if ((raw || (string.IsNullOrEmpty(item.LargeImageUrl) && string.IsNullOrEmpty(item.MediumImageUrl)))
                    && !string.IsNullOrEmpty(paApi.LastRawResponseJson))
                {
                    Console.WriteLine();
                    Console.WriteLine("--- 生レスポンス JSON（診断用ダンプ） ---");
                    Console.WriteLine(paApi.LastRawResponseJson);
                }
                return 0;
            }

            // キーワード検索モード（DB 更新なし・診断表示のみ）。
            // SearchIndex ごとに Amazon がどの属性を返すかを実地確認するための入り口で、
            // 書籍対応では Books / KindleStore の応答内容をここで検証する。
            if (!string.IsNullOrWhiteSpace(searchKeywords))
            {
                if (!TryParseSearchIndex(searchIndexName, out var searchIndex))
                {
                    Console.Error.WriteLine($"ERROR: --index の値が不正です: {searchIndexName}（Music / DigitalMusic / Books / KindleStore）");
                    return 2;
                }

                // 書籍系はロール付き著者・ISBN・ページ数まで見たいので既定で拡張リソースを要求する。
                bool useExtended = extended
                    || searchIndex == PaSearchIndex.Books
                    || searchIndex == PaSearchIndex.KindleStore;

                Console.WriteLine($"検索テスト: keywords=\"{searchKeywords}\" index={searchIndex} resources={(useExtended ? "Extended" : "Standard")}");
                var items = await paApi.SearchItemsAsync(searchKeywords!, searchIndex, itemCount: 10, CancellationToken.None,
                    useExtended ? PaResourceSet.Extended : PaResourceSet.Standard);
                Console.WriteLine($"取得件数: {items.Count}");
                int searchDumpNo = 0;
                foreach (var it in items)
                {
                    Console.WriteLine();
                    Console.WriteLine($"[{++searchDumpNo}]");
                    DumpItem(it);
                }
                if (raw && !string.IsNullOrEmpty(paApi.LastRawResponseJson))
                {
                    Console.WriteLine();
                    Console.WriteLine("--- 生レスポンス JSON（診断用ダンプ） ---");
                    Console.WriteLine(paApi.LastRawResponseJson);
                }
                return 0;
            }

            // 通常モード：DB 経由でバッチ取得
            string connStr = ConfigurationManager.ConnectionStrings[DbConfig.DefaultConnectionStringName]?.ConnectionString ?? "";
            if (string.IsNullOrWhiteSpace(connStr))
            {
                Console.Error.WriteLine("ERROR: App.config に DatastarsMySql 接続文字列が設定されていません。");
                return 2;
            }

            var factory = MySqlConnectionFactory.FromConnectionString(connStr);

            // 書籍取り込みモード。ASIN から書誌情報・表紙・クレジットを組み立てて books へ登録する。
            // --dry-run では組み立て内容を表示するだけで DB には触れない。
            if (importBook)
            {
                return await RunImportBookAsync(paApi, factory, printAsin, kindleAsin, seriesIdsArg, genreCodesArg, dryRun);
            }

            // 既存書籍への紙版合流モード。Kindle 版だけで登録済みの書籍に紙版の ASIN 等を足す。
            if (attachPrint)
            {
                if (!int.TryParse(bookIdArg, out int targetBookId) || string.IsNullOrWhiteSpace(printAsin))
                {
                    Console.Error.WriteLine("ERROR: --attach-print には --book-id と --print-asin が必要です。");
                    return 2;
                }
                var service = new BookImportService(
                    paApi,
                    new BooksRepository(factory),
                    new BookMastersRepository(factory),
                    new ProductCompaniesRepository(factory),
                    new PersonAliasesRepository(factory));
                var changes = await service.AttachPrintAsync(targetBookId, printAsin!, Environment.UserName, dryRun, CancellationToken.None);
                Console.WriteLine($"book_id={targetBookId} へ紙版 {printAsin} を合流{(dryRun ? "（dry-run）" : "")}");
                foreach (var c in changes) Console.WriteLine($"  - {c}");
                return 0;
            }
            // 販売中の商品の点検モード。枠の候補（手で入れた行と音楽商品）が Amazon で売られているかを確かめて書き戻す。
            // --all を付けると全部、付けなければ手で入れた行と発売から 1 年以内の音楽商品だけを確かめる。
            if (args.Any(a => a.Equals("--shop-check", StringComparison.OrdinalIgnoreCase)))
            {
                return await RunShopCheckAsync(paApi, factory, dryRun, all);
            }

            // 巡回対象の切り替え。既定は従来どおり音楽商品のみ。
            string target =(ReadOptionValue(args, "--target") ?? "products").ToLowerInvariant();
            if (target is not ("products" or "books" or "all"))
            {
                Console.Error.WriteLine($"ERROR: --target の値が不正です: {target}（products / books / all）");
                return 2;
            }

            // 書籍だけを回すモードでは音楽商品側の処理を丸ごと飛ばす。
            if (target == "books")
            {
                return await RunBookCoverRefreshAsync(paApi, factory, all, dryRun);
            }

            var repo = new ProductsRepository(factory);
            var all_products = await repo.GetAllAsync();

            // 対象抽出。
            var threshold = DateTime.Now.AddHours(-StaleHours);
            List<Product> targets;
            string modeLabel;
            if (upgradeCdToDigital)
            {
                // CD 由来カバーかつデジタル ASIN を持つものだけ。デジタル画像へ差し替える。
                targets = all_products
                    .Where(p => string.Equals(p.CoverImageSource, "amazon_cd", StringComparison.Ordinal)
                             && !string.IsNullOrWhiteSpace(p.AmazonAsinDigital))
                    .ToList();
                modeLabel = "CD 由来 → デジタル差し替え";
            }
            else
            {
                // ASIN を 1 つでも持っていて、（全件モード or 未取得 or 鮮度切れ）の商品。
                // 「未取得」は CD/デジタルを別々に判定する：ASIN がある側の cover 列が空なら対象とする。
                // これにより「片方だけ取れている中途半端な状態」（例：デジタルだけ入って CD 列が空）も
                // 自動的に再取得対象になり、両列が揃う（CoverImageUrl 計算プロパティ任せだと
                // 片方でも非空なら未取得扱いにならずスキップされてしまう問題への対処）。
                targets = all_products
                    .Where(p =>
                    {
                        bool hasCdAsin = !string.IsNullOrWhiteSpace(p.AmazonAsinCd);
                        bool hasDigitalAsin = !string.IsNullOrWhiteSpace(p.AmazonAsinDigital);
                        if (!hasCdAsin && !hasDigitalAsin) return false;
                        bool missingCover =
                            (hasCdAsin && string.IsNullOrWhiteSpace(p.CoverImageUrlCd))
                            || (hasDigitalAsin && string.IsNullOrWhiteSpace(p.CoverImageUrlDigital));
                        return all
                            || missingCover
                            || p.CoverImageFetchedAt is null
                            || p.CoverImageFetchedAt < threshold;
                    })
                    .ToList();
                modeLabel = all ? "全件強制" : $"未取得・鮮度切れ {StaleHours} 時間以上";
            }

            Console.WriteLine($"対象商品: {targets.Count} 件 ({modeLabel})");
            if (dryRun) Console.WriteLine("(dry-run モード：DB 更新は行いません)");

            // 対象の全 ASIN（デジタル・CD）を先に 10 件ずつまとめて引いておき、商品ごとの判定はその結果の表で行う。
            var (productUrls, productEans, productFailed) = await FetchImageUrlsAsync(paApi,
                targets.SelectMany(p => new[] { p.AmazonAsinDigital, p.AmazonAsinCd }));

            int ok = 0, miss = 0;
            int idx = 0;
            foreach (var prod in targets)
            {
                idx++;
                Console.Write($"[{idx}/{targets.Count}] {prod.ProductCatalogNo,-20} ... ");

                // CD・デジタル両系統を取得して両列に保存する（CD とデジタルでジャケットが
                // 異なる場合があるため、片方を採用しても両方を保持して後から切り替えられるようにする）。
                // 片方でも通信・応答の失敗があった商品は書き換えずに次の巡回へ回す（取得日時も古いまま残る）。
                // Amazon が答えたうえで画像が無かった側（ASIN が無効になった・画像が載っていない）は URL を空にする。
                string? digitalUrl = null;
                string? cdUrl = null;
                bool requestFailed = false;

                if (!string.IsNullOrWhiteSpace(prod.AmazonAsinDigital))
                {
                    if (productFailed.Contains(prod.AmazonAsinDigital!.Trim())) requestFailed = true;
                    else digitalUrl = productUrls.GetValueOrDefault(prod.AmazonAsinDigital!.Trim());
                }
                if (!string.IsNullOrWhiteSpace(prod.AmazonAsinCd))
                {
                    if (productFailed.Contains(prod.AmazonAsinCd!.Trim())) requestFailed = true;
                    else cdUrl = productUrls.GetValueOrDefault(prod.AmazonAsinCd!.Trim());
                }

                if (requestFailed)
                {
                    miss++;
                    Console.WriteLine("取得失敗（今の画像を残し、次の巡回で取り直す）");
                    continue;
                }

                // CD の ASIN の EAN（JAN）。画像と同じく、取り直しのたびに入れ替える（取れなければ空にする）。
                // Amazon から取った値なので、構造化データの gtin13 には盤の mcn が無いときだけ使う。
                string? ean = string.IsNullOrWhiteSpace(prod.AmazonAsinCd)
                    ? null
                    : productEans.GetValueOrDefault(prod.AmazonAsinCd!.Trim());
                if (!dryRun && !string.Equals(ean, prod.AmazonEan, StringComparison.Ordinal))
                {
                    await repo.UpdateAmazonEanAsync(prod.ProductCatalogNo, ean);
                }

                if (digitalUrl != null || cdUrl != null)
                {
                    // 採用ソース決定：upgrade モードはデジタルへ格上げ、それ以外は既存の明示選択を尊重しつつ
                    // 未選択／選択先が空ならデジタル→CD の既定優先（DecideCoverSource 参照）。
                    string? source = DecideCoverSource(prod.CoverImageSource, cdUrl, digitalUrl, upgradeCdToDigital);
                    if (!dryRun)
                    {
                        await repo.UpdateCoverImagesAsync(prod.ProductCatalogNo, cdUrl, digitalUrl, source, DateTime.Now);
                    }
                    ok++;
                    Console.WriteLine($"OK (CD={(cdUrl != null ? "有" : "無")} / デジタル={(digitalUrl != null ? "有" : "無")} / 採用={source ?? "なし"})");
                }
                else
                {
                    miss++;
                    bool hadCover = !string.IsNullOrWhiteSpace(prod.CoverImageUrlCd) || !string.IsNullOrWhiteSpace(prod.CoverImageUrlDigital);
                    if (hadCover && !dryRun)
                    {
                        await repo.UpdateCoverImagesAsync(prod.ProductCatalogNo, null, null, null, DateTime.Now);
                    }
                    Console.WriteLine(hadCover ? "該当画像なし（保存していた画像 URL を消した）" : "該当画像なし");
                }
            }

            Console.WriteLine();
            Console.WriteLine($"完了: 取得成功 {ok} 件 / 失敗・該当なし {miss} 件");

            // --target all では音楽商品の巡回に続けて書籍も回す。
            if (target == "all")
            {
                Console.WriteLine();
                return await RunBookCoverRefreshAsync(paApi, factory, all, dryRun);
            }
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FATAL: " + ex);
            return 1;
        }
    }

    /// <summary>
    /// 表示に採用するジャケット画像ソースを決める。
    /// <list type="bullet">
    ///   <item><paramref name="upgrade"/>（--upgrade-cd-to-digital）が true：デジタルがあれば <c>amazon_digital</c> へ格上げ、無ければ CD。</item>
    ///   <item>既存の明示選択（<paramref name="existing"/> が <c>amazon_cd</c> / <c>amazon_digital</c>）があり、その URL が取れていれば尊重する。</item>
    ///   <item>それ以外（未選択、または選択先の URL が空）はデジタル → CD の既定優先。</item>
    ///   <item>両方とも URL が無ければ null（未選択）。</item>
    /// </list>
    /// 既定優先がデジタルのため、「人が CD へ切り替えた」選択だけが実質的に尊重される
    /// （digital 選択は既定と一致するので区別不要）。
    /// </summary>
    private static string? DecideCoverSource(string? existing, string? cdUrl, string? digitalUrl, bool upgrade)
    {
        bool hasCd = !string.IsNullOrEmpty(cdUrl);
        bool hasDigital = !string.IsNullOrEmpty(digitalUrl);
        if (!hasCd && !hasDigital) return null;
        if (upgrade) return hasDigital ? "amazon_digital" : "amazon_cd";
        if (existing == "amazon_digital" && hasDigital) return "amazon_digital";
        if (existing == "amazon_cd" && hasCd) return "amazon_cd";
        return hasDigital ? "amazon_digital" : "amazon_cd";
    }

    /// <summary>
    /// 書籍の表紙画像を巡回取得する。判定規則は音楽商品と同じで、
    /// 「ASIN を 1 つ以上持ち、かつ（全件モード or ASIN のある側の書影列が空 or 鮮度切れ）」を対象にする。
    /// <para>
    /// 採用ソースは Kindle 優先（電子は事業者アップの正規画像が確実で、紙は絶版書で出品者の
    /// 撮影画像が混ざりうるため）。ただし人が紙を明示選択していて、その URL が取れている場合は
    /// その選択を尊重する。
    /// </para>
    /// </summary>
    private static async Task<int> RunBookCoverRefreshAsync(
        PaApiClient paApi, MySqlConnectionFactory factory, bool all, bool dryRun)
    {
        var booksRepo = new BooksRepository(factory);
        var books = await booksRepo.GetAllAsync();
        var threshold = DateTime.Now.AddHours(-StaleHours);

        var targets = books
            .Where(b =>
            {
                bool hasPrintAsin = !string.IsNullOrWhiteSpace(b.AmazonAsinPrint);
                bool hasKindleAsin = !string.IsNullOrWhiteSpace(b.AmazonAsinKindle);
                if (!hasPrintAsin && !hasKindleAsin) return false;
                bool missingCover =
                    (hasPrintAsin && string.IsNullOrWhiteSpace(b.CoverImageUrlPrint))
                    || (hasKindleAsin && string.IsNullOrWhiteSpace(b.CoverImageUrlKindle));
                return all
                    || missingCover
                    || b.CoverImageFetchedAt is null
                    || b.CoverImageFetchedAt < threshold;
            })
            .ToList();

        Console.WriteLine($"対象書籍: {targets.Count} 件 ({(all ? "全件強制" : $"未取得・鮮度切れ {StaleHours} 時間以上")})");
        if (dryRun) Console.WriteLine("(dry-run モード：DB 更新は行いません)");

        // 音楽商品と同じく、対象の全 ASIN（紙・Kindle）を先に 10 件ずつまとめて引いておく。
        var (bookUrls, _, bookFailed) = await FetchImageUrlsAsync(paApi,
            targets.SelectMany(b => new[] { b.AmazonAsinPrint, b.AmazonAsinKindle }));

        int ok = 0, miss = 0, idx = 0;
        foreach (var book in targets)
        {
            idx++;
            Console.Write($"[{idx}/{targets.Count}] book_id={book.BookId,-5} ... ");

            // 失敗の扱いは音楽商品と同じ：通信・応答の失敗があれば書き換えず、答えたうえで画像が無かった側は空にする。
            string? printUrl = null;
            string? kindleUrl = null;
            bool requestFailed = false;

            if (!string.IsNullOrWhiteSpace(book.AmazonAsinPrint))
            {
                if (bookFailed.Contains(book.AmazonAsinPrint!.Trim())) requestFailed = true;
                else printUrl = bookUrls.GetValueOrDefault(book.AmazonAsinPrint!.Trim());
            }
            if (!string.IsNullOrWhiteSpace(book.AmazonAsinKindle))
            {
                if (bookFailed.Contains(book.AmazonAsinKindle!.Trim())) requestFailed = true;
                else kindleUrl = bookUrls.GetValueOrDefault(book.AmazonAsinKindle!.Trim());
            }

            if (requestFailed)
            {
                miss++;
                Console.WriteLine("取得失敗（今の画像を残し、次の巡回で取り直す）");
            }
            else if (printUrl != null || kindleUrl != null)
            {
                string? source = DecideBookCoverSource(book.CoverImageSource, printUrl, kindleUrl);
                if (!dryRun)
                {
                    await booksRepo.UpdateCoverImagesAsync(book.BookId, printUrl, kindleUrl, source, DateTime.Now);
                }
                ok++;
                Console.WriteLine($"OK (紙={(printUrl != null ? "有" : "無")} / Kindle={(kindleUrl != null ? "有" : "無")} / 採用={source ?? "なし"})");
            }
            else
            {
                miss++;
                bool hadCover = !string.IsNullOrWhiteSpace(book.CoverImageUrlPrint) || !string.IsNullOrWhiteSpace(book.CoverImageUrlKindle);
                if (hadCover && !dryRun)
                {
                    await booksRepo.UpdateCoverImagesAsync(book.BookId, null, null, null, DateTime.Now);
                }
                Console.WriteLine(hadCover ? "該当画像なし（保存していた画像 URL を消した）" : "該当画像なし");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"書籍完了: 取得成功 {ok} 件 / 失敗・該当なし {miss} 件");
        return 0;
    }

    /// <summary>
    /// ASIN を重複を除いて 10 件ずつまとめて GetItems で引き、ASIN → 大きい画像の URL の表、ASIN → EAN（JAN）の表と、
    /// 通信・応答に失敗した ASIN の集合を返す。応答に載らなかった ASIN と画像の無い ASIN は表にも失敗にも入らない
    /// （Amazon が答えたうえで画像が無かった扱い）。まとめた要求が失敗したときはその分を 1 件ずつ引き直し、
    /// それでも失敗した ASIN だけを失敗に入れる（無効な ASIN が 1 つ混ざっただけで、同じ組のほかの ASIN まで
    /// 取り直せなくなるのを避ける）。各リクエストの後に <see cref="RateLimitDelayMs"/> 待つ。
    /// 問い合わせ直しても時間切れ（<see cref="PaApiTimeoutException"/>）になったら、Amazon に届かないものとして
    /// そこで引くのをやめ、まだ答えの無い ASIN を全部失敗に入れる（呼び出し側は、その分の今の値を残して次の巡回で取り直す）。
    /// </summary>
    private static async Task<(Dictionary<string, string> Urls, Dictionary<string, string> Eans, HashSet<string> Failed)> FetchImageUrlsAsync(
        PaApiClient paApi, IEnumerable<string?> asins)
    {
        var distinct = asins
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .Select(a => a!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var urls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var eans = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var chunks = distinct.Chunk(GetItemsBatchSize).ToList();
        Console.WriteLine($"ASIN {distinct.Count} 件を {GetItemsBatchSize} 件ずつ {chunks.Count} 回で引きます。");
        for (int ci = 0; ci < chunks.Count; ci++)
        {
            var chunk = chunks[ci];
            try
            {
                var items = await paApi.GetItemsAsync(chunk, CancellationToken.None);
                foreach (var item in items)
                {
                    if (item.Asin.Length > 0 && item.LargeImageUrl is { Length: > 0 } u) urls[item.Asin] = u;
                    if (item.Asin.Length > 0 && item.Ean is { Length: > 0 } e) eans[item.Asin] = e.Trim();
                }
                await Task.Delay(RateLimitDelayMs);
            }
            catch (PaApiTimeoutException ex)
            {
                MarkRemainingFailed(chunks, ci, 0, failed, ex);
                break;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  ! まとめた取得に失敗（{string.Join(", ", chunk)}）: {ex.Message}。1 件ずつ引き直します。");
                await Task.Delay(RateLimitDelayMs);
                bool timedOut = false;
                for (int ai = 0; ai < chunk.Length; ai++)
                {
                    var asin = chunk[ai];
                    try
                    {
                        var item = await paApi.GetItemAsync(asin, CancellationToken.None);
                        if (item?.LargeImageUrl is { Length: > 0 } u) urls[asin] = u;
                        if (item?.Ean is { Length: > 0 } e) eans[asin] = e.Trim();
                    }
                    catch (PaApiTimeoutException ex1)
                    {
                        MarkRemainingFailed(chunks, ci, ai, failed, ex1);
                        timedOut = true;
                        break;
                    }
                    catch (Exception ex1)
                    {
                        failed.Add(asin);
                        Console.WriteLine($"  ! {asin} 取得失敗: {ex1.Message}");
                    }
                    await Task.Delay(RateLimitDelayMs);
                }
                if (timedOut) break;
            }
        }
        Console.WriteLine();
        return (urls, eans, failed);
    }

    /// <summary>
    /// 時間切れで引くのをやめるときに、<paramref name="chunks"/> の <paramref name="chunkIndex"/> 番目の組の
    /// <paramref name="asinIndex"/> 番目から後ろの ASIN を全部 <paramref name="failed"/> に入れ、警告を出す。
    /// </summary>
    private static void MarkRemainingFailed(
        IReadOnlyList<string[]> chunks, int chunkIndex, int asinIndex, HashSet<string> failed, PaApiTimeoutException ex)
    {
        int before = failed.Count;
        for (int ci = chunkIndex; ci < chunks.Count; ci++)
            foreach (var asin in chunks[ci].Skip(ci == chunkIndex ? asinIndex : 0))
                failed.Add(asin);
        Console.WriteLine($"  ! 警告: Amazon への問い合わせが時間切れでした（{ex.Message}）。"
            + $"残りの ASIN {failed.Count - before} 件は引かずに、今の画像を残して次の巡回で取り直します。");
    }

    /// <summary>
    /// 書籍の表紙で採用するソースを決める。既定は Kindle 優先で、人が紙を明示選択していて
    /// その URL が取れているときだけその選択を尊重する。両方とも URL が無ければ null。
    /// </summary>
    private static string? DecideBookCoverSource(string? existing, string? printUrl, string? kindleUrl)
    {
        bool hasPrint = !string.IsNullOrEmpty(printUrl);
        bool hasKindle = !string.IsNullOrEmpty(kindleUrl);
        if (!hasPrint && !hasKindle) return null;
        if (existing == "amazon_print" && hasPrint) return "amazon_print";
        return hasKindle ? "amazon_kindle" : "amazon_print";
    }

    /// <summary>
    /// 書籍取り込みモードの本体。ASIN から取り込み内容を組み立てて表示し、
    /// <paramref name="dryRun"/> でなければ books 系テーブルへ登録する。
    /// シリーズ・ジャンルは Amazon から確定できないので、CLI 引数で明示的に受け取る
    /// （未指定ならシリーズ紐付けなし＝オールスターズ扱い、ジャンルなしで登録される）。
    /// </summary>
    private static async Task<int> RunImportBookAsync(
        PaApiClient paApi,
        MySqlConnectionFactory factory,
        string? printAsin,
        string? kindleAsin,
        string? seriesIdsArg,
        string? genreCodesArg,
        bool dryRun)
    {
        var booksRepo = new BooksRepository(factory);
        var service = new BookImportService(
            paApi,
            booksRepo,
            new BookMastersRepository(factory),
            new ProductCompaniesRepository(factory),
            new PersonAliasesRepository(factory));

        var plan = await service.BuildPlanAsync(printAsin, kindleAsin, CancellationToken.None);

        foreach (var e in plan.Errors) Console.Error.WriteLine($"ERROR: {e}");
        if (plan.Errors.Count > 0 || plan.Book == null) return 2;

        var book = plan.Book;
        Console.WriteLine("── 取り込み内容 ──");
        Console.WriteLine($"  書名        : {book.Title}");
        Console.WriteLine($"  発売日      : {book.ReleaseDate:yyyy-MM-dd}");
        if (book.ReleaseDateKindle.HasValue)
            Console.WriteLine($"  Kindle 配信 : {book.ReleaseDateKindle:yyyy-MM-dd}");
        Console.WriteLine($"  出版社 ID   : {(book.PublisherProductCompanyId?.ToString() ?? "(未設定)")}");
        Console.WriteLine($"  ISBN13      : {book.Isbn13 ?? "(なし)"}");
        Console.WriteLine($"  ページ数    : {(book.PageCount?.ToString() ?? "(不明)")}");
        Console.WriteLine($"  装丁        : {book.BindingText ?? "(不明)"}");
        Console.WriteLine($"  版          : 紙={book.HasPrint} / Kindle={book.HasKindle}");
        Console.WriteLine($"  ASIN        : 紙={book.AmazonAsinPrint ?? "-"} / Kindle={book.AmazonAsinKindle ?? "-"}");
        Console.WriteLine($"  表紙        : {book.CoverImageUrl ?? "(なし)"}");

        if (plan.Credits.Count > 0)
        {
            Console.WriteLine("  クレジット  :");
            foreach (var c in plan.Credits)
            {
                string who = c.PersonAliasId.HasValue ? $"alias#{c.PersonAliasId}" : $"\"{c.CreditText}\"（マスタ未紐付け）";
                Console.WriteLine($"    - {c.RoleCode}: {who}");
            }
        }
        if (plan.BrowseNodes.Count > 0)
            Console.WriteLine($"  Amazon 分類 : {string.Join(" / ", plan.BrowseNodes.Take(6))}");

        foreach (var w in plan.Warnings) Console.WriteLine($"  [警告] {w}");

        if (plan.ExistingBookId.HasValue)
        {
            Console.Error.WriteLine($"ERROR: 同じ ISBN / ASIN の書籍が既に登録されています（book_id={plan.ExistingBookId}）。取り込みを中止しました。");
            return 2;
        }

        var seriesIds = ParseIntList(seriesIdsArg);
        var genreCodes = ParseCodeList(genreCodesArg);
        Console.WriteLine($"  シリーズ    : {(seriesIds.Count > 0 ? string.Join(", ", seriesIds) : "(なし＝オールスターズ扱い)")}");
        Console.WriteLine($"  ジャンル    : {(genreCodes.Count > 0 ? string.Join(", ", genreCodes) : "(なし)")}");

        if (dryRun)
        {
            Console.WriteLine("--dry-run のため DB へは書き込みませんでした。");
            return 0;
        }

        int bookId = await service.SaveAsync(plan, seriesIds, genreCodes, Environment.UserName, CancellationToken.None);
        Console.WriteLine($"登録しました: book_id={bookId}");
        return 0;
    }

    /// <summary>カンマ区切りの整数リストを解析する。null / 空なら空リスト。</summary>
    /// <summary>発売からこの日数以内（発売前を含む）の音楽商品は、<c>--all</c> を付けない点検でも確かめる。</summary>
    private const int ShopCheckRecentDays = 365;

    /// <summary>
    /// 販売中の商品の枠の候補が Amazon で売られているかを確かめ、結果を書き戻す。
    /// 候補は、手で入れた行（series_shop_items の出す設定の行）と、作品に結び付く音楽商品（CD の ASIN があるもの）。
    /// <paramref name="all"/> が false のときは、手で入れた行と、発売から <see cref="ShopCheckRecentDays"/> 日以内
    /// （発売前を含む）の音楽商品だけを確かめる（定時の点検）。true のときは全部を確かめる（本番デプロイの前）。
    /// 売られていると見なすのは、新品を Amazon.co.jp 本体が売っていて、在庫あり（残りわずかを含む）か予約受付中で、カートに入る出品があるとき
    /// （<see cref="PaListing.IsSoldNewByAmazon"/>）。Amazon が答えたうえで商品や出品が無かった ASIN は、売られていないとする。
    /// 通信・応答の失敗は例外のまま上げ、何も書き換えない（前の状態のまま、次の点検で確かめ直す）。
    /// ただし、問い合わせ直しても時間切れ（<see cref="PaApiTimeoutException"/>）だったときは、警告を出して何も書き換えずに
    /// 0 で終える（本番デプロイの前の点検が、Amazon に届かないだけで本番の反映まで止めないように）。
    /// </summary>
    private static async Task<int> RunShopCheckAsync(PaApiClient paApi, IConnectionFactory factory, bool dryRun, bool all)
    {
        var repo = new SeriesShopItemsRepository(factory);
        var rows = await repo.GetEnabledAsync();
        var products = await repo.GetProductCandidatesAsync();

        // 手で入れた行の ASIN（画像もここで取り直す）と、音楽商品の ASIN。同じ ASIN が両方にあれば両方へ書く。
        var manualTitleByAsin = rows
            .GroupBy(r => r.Asin, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Title, StringComparer.Ordinal);
        var recentFrom = DateTime.Today.AddDays(-ShopCheckRecentDays);
        var productsByAsin = products
            .Where(c => all || c.ReleaseDate >= recentFrom)
            .GroupBy(c => c.Asin, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var asins = manualTitleByAsin.Keys.Concat(productsByAsin.Keys).Distinct(StringComparer.Ordinal).ToList();
        Console.WriteLine($"販売中の商品の点検: {asins.Count} 件（手で入れた行 {manualTitleByAsin.Count}・音楽商品 {productsByAsin.Count}"
            + $"{(all ? "" : $"〔発売から {ShopCheckRecentDays} 日以内〕")}）{(dryRun ? "（dry-run）" : "")}");
        if (asins.Count == 0) return 0;

        // 全部の ASIN の答えがそろってから書き戻す（途中で通信に失敗したら、何も書き換えない）。
        var itemsByAsin = new Dictionary<string, PaItem>(StringComparer.Ordinal);
        try
        {
            for (int i = 0; i < asins.Count; i += GetItemsBatchSize)
            {
                if (i > 0) await Task.Delay(RateLimitDelayMs);
                var batch = asins.Skip(i).Take(GetItemsBatchSize).ToList();
                foreach (var item in await paApi.GetItemsAsync(batch, CancellationToken.None, PaResourceSet.Offers))
                    itemsByAsin[item.Asin] = item;
            }
        }
        catch (PaApiTimeoutException ex)
        {
            Console.WriteLine($"警告: Amazon への問い合わせが時間切れでした（{ex.Message}）。"
                + "何も書き換えずに、前の点検の結果のまま終えます（次の点検で確かめ直します）。");
            return 0;
        }

        var now = DateTime.Now;
        int changed = 0, buyableCount = 0;
        // Amazon.co.jp 本体の新品だが、在庫の種別で外した商品の数（種別ごと）。条件を見直す手がかりに出す。
        var excludedByType = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var asin in asins)
        {
            itemsByAsin.TryGetValue(asin, out var item);
            var listing = item?.Listings.FirstOrDefault(l => l.IsSoldNewByAmazon);
            bool buyable = listing != null;
            if (buyable) buyableCount++;
            var fromAmazon = item?.Listings.FirstOrDefault(l => l.IsNewFromAmazon);
            if (!buyable && fromAmazon != null)
            {
                string type = fromAmazon.AvailabilityType ?? "(種別なし)";
                excludedByType[type] = excludedByType.GetValueOrDefault(type) + 1;
            }
            // 売られていないときは、カートに入る出品（無ければ先頭の出品）の種別を記録に残す。
            string? availabilityType = (listing
                ?? item?.Listings.FirstOrDefault(l => l.IsBuyBoxWinner)
                ?? item?.Listings.FirstOrDefault())?.AvailabilityType;

            bool isManual = manualTitleByAsin.TryGetValue(asin, out var manualTitle);
            productsByAsin.TryGetValue(asin, out var product);
            bool? before = isManual ? rows.First(r => r.Asin == asin).IsBuyable : product!.IsBuyable;
            bool stateChanged = before != buyable;
            if (stateChanged) changed++;
            // 記録に出すのは、状態が変わった商品だけ（全部を確かめる回は数百件になる）。
            if (stateChanged)
                Console.WriteLine($"  {asin}  {(buyable ? "売られている" : "売られていない")}"
                    + $"（{availabilityType ?? (item == null ? "商品なし" : "出品なし")}）  ← 変わった  {manualTitle ?? product!.Title}");

            if (dryRun) continue;
            // 枠の画像は 52px で出すので、Amazon が返す小さい画像（medium。160px）を残す（無ければ large）。
            // 画像の画素は表示の幅の 3 倍までを目安にする（SiteBuilder/CLAUDE.md「画像の画素の大きさ」）。
            var shopImageUrl = item?.MediumImageUrl ?? item?.LargeImageUrl;
            if (isManual)
                await repo.UpdateCheckResultAsync(asin, buyable, availabilityType, shopImageUrl, now);
            if (product != null)
                await repo.UpsertProductStateAsync(asin, buyable, availabilityType, shopImageUrl, now);
        }
        if (excludedByType.Count > 0)
            Console.WriteLine("  Amazon.co.jp 本体の新品だが、在庫の種別で外した商品: "
                + string.Join("・", excludedByType.Select(kv => $"{kv.Key} {kv.Value} 件")));
        Console.WriteLine($"点検を終えました（売られている {buyableCount} 件・状態が変わった商品 {changed} 件）。");
        return 0;
    }

    private static List<int> ParseIntList(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new List<int>();
        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, out int v) ? v : (int?)null)
            .Where(v => v.HasValue)
            .Select(v => v!.Value)
            .ToList();
    }

    /// <summary>カンマ区切りのコードリストを解析する。null / 空なら空リスト。</summary>
    private static List<string> ParseCodeList(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new List<string>();
        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.ToUpperInvariant())
            .ToList();
    }

    /// <summary>
    /// <c>--option value</c> 形式の引数から値を 1 つ読む。指定が無ければ null。
    /// 最後の要素がオプション名だけで値を伴わない場合も null（範囲外参照を避ける）。
    /// </summary>
    private static string? ReadOptionValue(string[] args, string optionName)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(optionName, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }

    /// <summary><c>--index</c> の文字列を <see cref="PaSearchIndex"/> に解決する。大文字小文字は無視。</summary>
    private static bool TryParseSearchIndex(string name, out PaSearchIndex index)
        => Enum.TryParse(name, ignoreCase: true, out index) && Enum.IsDefined(typeof(PaSearchIndex), index);

    /// <summary>
    /// 診断表示用に <see cref="PaItem"/> の全項目をコンソールへ並べる。
    /// 拡張リソースでのみ埋まる書籍向け属性（寄与者・ISBN・ページ数・判型・カテゴリ）は、
    /// 値があるときだけ行を出して Standard 取得時の出力が膨らまないようにする。
    /// </summary>
    private static void DumpItem(PaItem item)
    {
        Console.WriteLine($"  ASIN          : {item.Asin}");
        Console.WriteLine($"  Title         : {item.Title}");
        Console.WriteLine($"  ByLine        : {item.ByLine}");
        Console.WriteLine($"  PriceDisplay  : {item.PriceDisplay}");
        Console.WriteLine($"  ReleaseDate   : {item.ReleaseDate}");
        Console.WriteLine($"  LargeImageUrl : {item.LargeImageUrl}");
        Console.WriteLine($"  MediumImageUrl: {item.MediumImageUrl}");
        if (item.Contributors.Count > 0)
            Console.WriteLine($"  Contributors  : {string.Join(" / ", item.Contributors)}");
        if (!string.IsNullOrEmpty(item.Manufacturer)) Console.WriteLine($"  Manufacturer  : {item.Manufacturer}");
        if (!string.IsNullOrEmpty(item.Brand)) Console.WriteLine($"  Brand         : {item.Brand}");
        if (!string.IsNullOrEmpty(item.PublicationDate)) Console.WriteLine($"  PublicationDt : {item.PublicationDate}");
        if (item.PagesCount.HasValue) Console.WriteLine($"  PagesCount    : {item.PagesCount}");
        if (!string.IsNullOrEmpty(item.Edition)) Console.WriteLine($"  Edition       : {item.Edition}");
        if (!string.IsNullOrEmpty(item.Binding)) Console.WriteLine($"  Binding       : {item.Binding}");
        if (!string.IsNullOrEmpty(item.ProductGroup)) Console.WriteLine($"  ProductGroup  : {item.ProductGroup}");
        if (!string.IsNullOrEmpty(item.Isbn)) Console.WriteLine($"  ISBN          : {item.Isbn}");
        if (!string.IsNullOrEmpty(item.Ean)) Console.WriteLine($"  EAN           : {item.Ean}");
        if (item.BrowseNodes.Count > 0)
            Console.WriteLine($"  BrowseNodes   : {string.Join(" / ", item.BrowseNodes)}");
    }
}

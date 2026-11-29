using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using PrecureDataStars.SiteBuilder.Configuration;
using PrecureDataStars.SiteBuilder.Pipeline;
using PrecureDataStars.SiteBuilder.Utilities;

namespace PrecureDataStars.SiteBuilder.Rendering;

/// <summary>2 段階レンダリング（コンテンツテンプレ → レイアウト）の共通フロー。</summary>
public sealed class PageRenderer
{
    private readonly ScribanRenderer _renderer;
    private readonly BuildConfig _config;
    private readonly BuildSummary _summary;

    /// <summary>
    /// 進捗バー連携先。null のときは進捗通知は行わず、従来どおりサマリのみを更新する。
    /// 各 <c>RenderAndWrite</c> 系メソッドでページを 1 件書き出すたびに
    /// <see cref="ProgressReporter.PageWritten"/> を呼び、二段プログレスバー（セクション内 + 全体）の
    /// セクション内カウンタを進める。
    /// </summary>
    private readonly ProgressReporter? _reporter;

    /// <summary>本ビルドで出力した URL パス一式（先頭スラッシュ付き、末尾スラッシュ付き）。 SeoGenerator が sitemap.xml を構築する際に参照する。書き込み順を保つため List で保持し、 重複防止のため <see cref="HashSet{T}"/> で同時管理する（同一 URL を 2 回 RenderAndWrite した場合は 後者で上書き = 重複を排除する）。</summary>
    private readonly List<WrittenPage> _writtenPages = new();
    private readonly HashSet<string> _writtenPathSet = new(StringComparer.Ordinal);

    /// <summary>フッタの著作権表記用「年」文字列のキャッシュ。 ビルド起動時に <see cref="BuildConfig.PublishedYear"/> と現在年から 1 度だけ組み立てて、 全ページの <see cref="LayoutModel.CopyrightYears"/> に同じ値を流し込む。</summary>
    private readonly string _copyrightYears;

    /// <summary>JSON-LD 出力用の共通シリアライザオプション。 日本語をそのまま出して容量を抑えつつ、HTML 埋め込み時の <c>&lt;</c> 等を エスケープ漏れさせないために <see cref="JavaScriptEncoder"/> を使う。</summary>
    private static readonly JsonSerializerOptions JsonLdSerializerOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>SNS シェアボタンに既定で乗せるハッシュタグ列。 X / Twitter のシェア URL クエリ <c>hashtags=</c> はカンマ区切りで複数指定できる仕様のため、 その形式に合わせて保持する。</summary>
    private const string DefaultShareHashtags = "プリキュア,プリキュアデータベース";

    /// <summary>
    /// OGP カード画像のラスタライザ。null なら個別カードを生成せず、既定 OGP 画像へのフォールバックだけが働く。
    /// </summary>
    private readonly OgCardRenderer? _ogCardRenderer;

    /// <summary>
    /// ブランド書体に無い文字が出たカードの記録（文字と最初に出たページの組）。
    /// 並列レンダリングフェーズから積まれるため <see cref="_ogCardGlyphLock"/> で保護し、
    /// ビルド終了後にパイプラインがまとめて警告として出す。
    /// </summary>
    private readonly Dictionary<string, string> _ogCardGlyphWarnings = new(StringComparer.Ordinal);
    private readonly object _ogCardGlyphLock = new();

    /// <summary>出力ディレクトリへの書き出しの窓口（変わらないファイルは書かず、今回の出力に属するファイルを記録する）。</summary>
    private readonly OutputWriter _output;

    /// <summary>
    /// 書体がこの PC で引けず、描かなかったカードの記録（書体名 → 前回の画像を残した枚数・カードなしにした枚数・最初に出たページ）。
    /// 並列レンダリングフェーズから積まれるため <see cref="_ogCardGlyphLock"/> で保護し、ビルド終了後にパイプラインが警告として出す。
    /// </summary>
    private readonly Dictionary<string, (int Kept, int None, string SamplePath)> _ogCardMissingFonts = new(StringComparer.Ordinal);

    /// <summary>OGP カード画像の作り置き（鍵 → 画素のハッシュ → PNG の 2 段）。レンダラが無ければ null。</summary>
    private readonly OgCardStore? _ogCardStore;

    private int _ogCardsRendered;
    private int _ogCardsFromCache;

    /// <summary>
    /// 描きかけの OGP カード（作り置きの鍵 → 描く仕事）。同じ鍵のカードは 1 度だけ描き、描き上がった画像を各ページの出力へ写す。
    /// 描く仕事は <see cref="_ogCardDrawGate"/> の数までスレッドプールで同時に進み、ページの生成はその描き上がりを待たずに先へ進む。
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<OgCardDrawn>>> _ogCardJobs = new(StringComparer.Ordinal);
    /// <summary>描いたカードを各ページの出力へ置く仕事。<see cref="WaitForOgCardsAsync"/> で全部の完了を待つ。</summary>
    private readonly System.Collections.Concurrent.ConcurrentBag<Task> _ogCardPlacements = new();
    /// <summary>カードを同時に描く数（論理コア数）。カードの描画は CPU だけを使う。</summary>
    private readonly SemaphoreSlim _ogCardDrawGate = new(Environment.ProcessorCount);

    /// <summary>描き上がったカードの画像ファイルと、それが作り置きか（false なら書体が無く既定の書体で描いた、作り置きに入れない一時ファイル）。</summary>
    private sealed record OgCardDrawn(string File, bool Cached);

    /// <summary>
    /// 区画ごとの CSS を作る仕組み。ページが読む CSS の URL を決め、描き上がった HTML の語を集める。
    /// null のとき（区画を使わない呼び出し方）は、全ページが全部入りの site.css を読む。
    /// </summary>
    private readonly CssBundler? _cssBundler;

    public PageRenderer(ScribanRenderer renderer, BuildConfig config, BuildSummary summary, OutputWriter output, ProgressReporter? reporter = null, OgCardRenderer? ogCardRenderer = null, CssBundler? cssBundler = null)
    {
        _cssBundler = cssBundler;
        _renderer = renderer;
        _config = config;
        _summary = summary;
        _output = output;
        _reporter = reporter;
        _ogCardRenderer = ogCardRenderer;
        _ogCardStore = ogCardRenderer is null ? null : new OgCardStore(config.OgCardCacheDirectory, config.RefreshOgCards);
        _copyrightYears = BuildCopyrightYearsString(config.PublishedYear, DateTime.Now.Year);
    }

    /// <summary>
    /// OGP カードを描いた枚数、作り置きで済ませた枚数、新しく書いた PNG の枚数（描いたが、同じ画素の PNG がすでにあった分は含まない）。
    /// ビルド後のサマリ用。
    /// </summary>
    public (int Rendered, int FromCache, int PngsWritten) OgCardCounts => (_ogCardsRendered, _ogCardsFromCache, _ogCardStore?.PngsWritten ?? 0);

    /// <summary>
    /// OGP カードの作り置きの索引を書く。全カードの描き上がり（<see cref="WaitForOgCardsAsync"/>）の後に呼ぶ。
    /// <paramref name="prune"/>（全体ビルド）なら、決まった日数使われなかった行と、どの行からも指されない画像を消す。
    /// 戻り値は落とした行の数と消した画像の数。
    /// </summary>
    public (int Entries, int Images) FinishOgCardStore(bool prune) => _ogCardStore?.Finish(prune) ?? (0, 0);

    /// <summary>
    /// 書体がこの PC で引けず、描かなかったカード（書体名 → 前回の画像を残した枚数・カードなしにした枚数・最初に出たページ）。
    /// ビルド後の警告出力用。
    /// </summary>
    public IReadOnlyDictionary<string, (int Kept, int None, string SamplePath)> OgCardMissingFonts
    {
        get { lock (_ogCardGlyphLock) return new Dictionary<string, (int, int, string)>(_ogCardMissingFonts, StringComparer.Ordinal); }
    }

    /// <summary>ブランド書体で描けなかった文字 → 最初に検出したページ URL。ビルド後の警告出力用。</summary>
    public IReadOnlyDictionary<string, string> OgCardGlyphWarnings
    {
        get { lock (_ogCardGlyphLock) return new Dictionary<string, string>(_ogCardGlyphWarnings, StringComparer.Ordinal); }
    }

    /// <summary>
    /// Generator がカードを指定しなかったページ向けの既定 OGP カードを組み立てる。
    /// ページ名を見出しに、パンくず経路をその上に、カード用のリード文（無ければ meta description）を本文に充てる
    /// （索引・統計・規約ページなど、詳細ページのような構造化データを持たない面が対象）。
    /// ページ名を持たないページ（ホーム相当）は Generator 側で明示的に組む前提のため何も返さない。
    /// </summary>
    private static OgCardSpec? BuildFallbackOgCard(LayoutModel layoutMeta)
    {
        if (string.IsNullOrWhiteSpace(layoutMeta.PageTitle)) return null;

        // 前置きにはパンくずの経路をそのまま載せる。所属セクション名を 1 つだけ出しても
        // 「なぜその語がそこにあるのか」が読み手に伝わらないため、階層として示す。
        // 末尾は自分自身（＝見出しと同じ）なので落とす。
        string trail = string.Join(" › ", layoutMeta.Breadcrumbs
            .Take(Math.Max(0, layoutMeta.Breadcrumbs.Count - 1))
            .Select(b => b.Label)
            .Where(l => !string.IsNullOrWhiteSpace(l)));

        return new OgCardSpec(trail, layoutMeta.PageTitle,
            Subtitle: string.IsNullOrWhiteSpace(layoutMeta.OgLead) ? layoutMeta.MetaDescription : layoutMeta.OgLead);
    }

    /// <summary>
    /// ページ専用の OGP カード画像を出力へ置き、その絶対 URL を返す。
    /// 出力パスは canonical パスを畳んだもの（<c>/people/高橋任治/</c> → <c>/og/people/高橋任治.png</c>、
    /// ルートは <c>/og/home.png</c>）。
    /// 画像は作り置き（<see cref="OgCardStore"/>。鍵 <see cref="OgCardRenderer.CacheKey"/> から描いた画素のハッシュを引き、
    /// その名前の PNG を使う）から写し、同じ鍵の作り置きが無いとき（と <c>--refresh-og</c> のとき）だけ
    /// 描いて作り置きに足す。描くのに要る書体がこの PC で引けないカードは描かず（既定の書体に差し替えて描かない）、
    /// 出力に前回の画像があればそれを残し、無ければカードなし（空文字を返す。ページは既定の OGP 画像になる）にする。
    /// 作り置きのあるカードはその場で写し、描くカードは描く仕事に回して URL だけを先に返す（描き上がると出力へ写す）。
    /// 出力にカードがそろうのは <see cref="WaitForOgCardsAsync"/> の後。
    /// 出力先はページごとに異なり、作り置きへは一時ファイルに描いてから置き換えるので、並列フェーズから呼んで安全。
    /// BaseUrl 未設定時は絶対 URL を組めないため何もせず空文字を返す。
    /// </summary>
    private string RenderOgCard(OgCardSpec spec, string canonicalPath)
    {
        if (_ogCardRenderer is null || _ogCardStore is null || string.IsNullOrEmpty(_config.BaseUrl) || !spec.IsRenderable) return "";

        var relativePath = OgCardRelativePath(canonicalPath);
        // 名前ベースの canonical（パーセントエンコード済み）はデコードしたファイル名で書き出し、URL はエンコード形のまま返す。
        var outputFile = Path.Combine(_config.OutputDirectory,
            PathUtil.DecodePath(relativePath).Replace('/', Path.DirectorySeparatorChar));

        var key = _ogCardRenderer.CacheKey(spec);
        // 同じ鍵のカードを描いている途中なら、描き上がりを待って写す。
        var cacheFile = _ogCardJobs.ContainsKey(key) ? null : _ogCardStore.TryGet(key);
        if (cacheFile is null)
        {
            // 描くのに要る書体が引けなければ描かない。前回の画像を今回の出力として残す（掃除で消されないよう記録する）。
            var missingFonts = _ogCardJobs.ContainsKey(key) ? Array.Empty<string>() : _ogCardRenderer.MissingTypefaces(spec);
            if (missingFonts.Count > 0)
            {
                bool kept = File.Exists(outputFile);
                if (kept) _output.Register(outputFile);
                lock (_ogCardGlyphLock)
                {
                    foreach (var font in missingFonts)
                    {
                        var cur = _ogCardMissingFonts.TryGetValue(font, out var c) ? c : (Kept: 0, None: 0, SamplePath: canonicalPath);
                        _ogCardMissingFonts[font] = (cur.Kept + (kept ? 1 : 0), cur.None + (kept ? 0 : 1), cur.SamplePath);
                    }
                }
                return kept ? $"{_config.BaseUrl}/{relativePath}" : "";
            }

            var renderer = _ogCardRenderer;
            var store = _ogCardStore;
            var job = _ogCardJobs.GetOrAdd(key, _ => new Lazy<Task<OgCardDrawn>>(
                () => Task.Run(() => DrawOgCardAsync(renderer, store, spec, key, canonicalPath))));
            _ogCardPlacements.Add(PlaceOgCardAsync(job.Value, outputFile));
        }
        else
        {
            Interlocked.Increment(ref _ogCardsFromCache);
            _output.CopyFrom(cacheFile, outputFile);
        }
        return $"{_config.BaseUrl}/{relativePath}";
    }

    /// <summary>
    /// カードを 1 枚、画素まで描いて作り置きに入れる（同じ画素の PNG がすでにあれば、PNG は書かない）。
    /// 指定の書体が無く既定の書体で描いたカードは作り置きに入れず、一時ファイルに書いて返す
    /// （書体を入れた次のビルドで描き直されるように。一時ファイルは <see cref="WaitForOgCardsAsync"/> が写し終えた後に消す）。
    /// </summary>
    private async Task<OgCardDrawn> DrawOgCardAsync(OgCardRenderer renderer, OgCardStore store, OgCardSpec spec, string key, string canonicalPath)
    {
        await _ogCardDrawGate.WaitAsync().ConfigureAwait(false);
        try
        {
            using var drawn = renderer.Draw(spec);
            Interlocked.Increment(ref _ogCardsRendered);
            if (drawn.Warning is { } missing)
            {
                lock (_ogCardGlyphLock) _ogCardGlyphWarnings.TryAdd(missing, canonicalPath);
            }
            if (OgCardRenderer.IsTypefaceWarning(drawn.Warning))
            {
                Directory.CreateDirectory(_config.OgCardCacheDirectory);
                var tempFile = Path.Combine(_config.OgCardCacheDirectory, $"{key}.{Guid.NewGuid():N}.tmp");
                drawn.SavePng(tempFile);
                return new OgCardDrawn(tempFile, Cached: false);
            }
            return new OgCardDrawn(store.Put(key, drawn), Cached: true);
        }
        finally
        {
            _ogCardDrawGate.Release();
        }
    }

    /// <summary>描き上がったカードを、そのページの出力へ写す。</summary>
    private async Task PlaceOgCardAsync(Task<OgCardDrawn> job, string outputFile)
    {
        var drawn = await job.ConfigureAwait(false);
        _output.CopyFrom(drawn.File, outputFile);
    }

    /// <summary>
    /// 描く仕事に回した OGP カードがすべて描き上がり、各ページの出力へ写し終わるのを待つ。全ページの生成の後、
    /// 出力を走査・掃除する前に呼ぶ。描く途中の失敗はここで例外として上がる。
    /// </summary>
    public async Task WaitForOgCardsAsync()
    {
        await Task.WhenAll(_ogCardPlacements).ConfigureAwait(false);
        foreach (var job in _ogCardJobs.Values)
        {
            var drawn = await job.Value.ConfigureAwait(false);
            if (!drawn.Cached) File.Delete(drawn.File);
        }
    }

    /// <summary>
    /// エピソードのサブタイトルを本編テロップの体裁の透過 PNG にして出力へ置き、ページに置く画像の情報を返す。
    /// 画像は作り置き（<see cref="BuildConfig.SubtitleTelopCacheDirectory"/> の <c>{鍵}.png</c>）から写し、
    /// 同じ鍵の作り置きが無いとき（と <c>--refresh-telop</c> のとき）だけ描いて作り置きに足す。
    /// 画像は <see cref="OgCardRenderer.TelopPixelRatio"/> 倍の画素で描くので、表示の幅・高さはその分だけ割って返す。
    /// レンダラが無いとき・ピンポイントビルドの対象外のページ・描く字が無いときは null（ページ側は HTML のサブタイトルを出す）。
    /// 出力先はページごとに異なり、作り置きへは一時ファイルに描いてから置き換えるので、並列フェーズから呼んで安全。
    /// 出力にすでに同じ画像（作り置きと大きさ・更新時刻が同じ）があれば写さない。
    /// </summary>
    /// <param name="request">その話のテロップ画像の材料。</param>
    public SubtitleTelopImage? RenderSubtitleTelop(SubtitleTelopRequest request)
    {
        if (_ogCardRenderer is null || !ShouldWrite(request.UrlPath)) return null;

        var cacheFile = Path.Combine(_config.SubtitleTelopCacheDirectory, request.CacheKey() + ".png");
        if (_config.RefreshSubtitleTelops || !File.Exists(cacheFile))
        {
            Directory.CreateDirectory(_config.SubtitleTelopCacheDirectory);
            var tempFile = $"{cacheFile}.{Guid.NewGuid():N}.tmp";
            var drawn = request.Scene is { } scene ? _ogCardRenderer.RenderFontScene(scene, tempFile)
                : request.Specimen is { } sp ? _ogCardRenderer.RenderFontSpecimen(request.FontFamily, sp.TopRight, sp.BottomLeft, tempFile)
                : _ogCardRenderer.RenderSubtitleTelop(request.RubyHtml, request.FontFamily, request.Profile, tempFile);
            if (drawn is null) return null;
            File.Move(tempFile, cacheFile, overwrite: true);
        }

        var outputFile = Path.Combine(_config.OutputDirectory, request.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        _output.CopyFrom(cacheFile, outputFile);

        // 寸法と版の印は作り置きから読む（出力へ写さなかったときも中身は同じ）。
        var bytes = File.ReadAllBytes(cacheFile);
        var (width, height) = ReadPngSize(bytes);
        // 画像のファイル名は話ごとに固定なので、作り直してもブラウザが古い画像を使い続けないよう、
        // CSS・JS（AssetUrl）と同じく中身のハッシュの先頭 10 桁を版の印として URL に付ける。
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
        return new SubtitleTelopImage(
            $"/{request.RelativePath}?v={hash[..10]}",
            width / OgCardRenderer.TelopPixelRatio,
            height / OgCardRenderer.TelopPixelRatio);
    }

    /// <summary>PNG の IHDR から画像の幅と高さ（画素）を読む。</summary>
    private static (int Width, int Height) ReadPngSize(byte[] png)
    {
        if (png.Length < 24) throw new InvalidDataException("PNG の IHDR が読めません。");
        int ReadInt32(int offset) => (png[offset] << 24) | (png[offset + 1] << 16) | (png[offset + 2] << 8) | png[offset + 3];
        return (ReadInt32(16), ReadInt32(20));
    }

    /// <summary>canonical パスからカード画像の出力パスを導く（<c>/</c> は <c>og/home.png</c>）。</summary>
    private static string OgCardRelativePath(string canonicalPath)
    {
        var slug = canonicalPath.Trim('/');
        if (slug.Length == 0) slug = "home";
        return $"og/{slug}.png";
    }

    /// <summary>本ビルドで出力した HTML ページ一覧（書き込み順）。SeoGenerator が sitemap.xml を構築する際に参照。</summary>
    public IReadOnlyList<WrittenPage> WrittenPages => _writtenPages;

    /// <summary>
    /// ピンポイントビルド（<c>--page</c>）のフィルタ判定。<see cref="BuildConfig.PageFilter"/> が空なら常に true。
    /// 非空のときは、URL／canonical パスにフィルタ文字列を含むページだけ true を返し、それ以外は
    /// 各書き出しメソッドの先頭で早期 return させてレンダリング・書き出し・記録をまるごとスキップする。
    /// 単発（<see cref="RenderAndWrite"/>）・並列（<see cref="RenderAndWriteFile"/>）の双方に効く。
    /// </summary>
    private bool ShouldWrite(string urlPath)
        => _config.MatchesPageFilter(urlPath);

    /// <summary>
    /// <paramref name="urlPath"/> のページを今回のビルドで書くか（ピンポイントビルドの対象か。全体ビルドでは常に true）。
    /// 詳細ページを 1 件ずつ作る Generator は、モデルを組み立てる前にこれを見て、書かないページは組み立てごと飛ばす
    /// （書き出しの直前で捨てると、1 ページだけのビルドでも全ページぶんの集計が走る）。
    /// 飛ばしてよいのは、そのページを作る処理がほかのページの材料を残さないものに限る。
    /// </summary>
    public bool IsTarget(string urlPath) => ShouldWrite(urlPath);

    /// <summary>コンテンツテンプレを <paramref name="contentModel"/> で 1 度レンダリング → レイアウトに包んでファイル保存する。</summary>
    /// <param name="urlPath">サイト内 URL パス（先頭スラッシュ付き、末尾スラッシュ付き）。</param>
    /// <param name="section">サマリ用セクションラベル（"home" / "series" / "episodes" 等）。</param>
    /// <param name="contentTemplate">コンテンツテンプレ名（例 "home.sbn"）。</param>
    /// <param name="contentModel">コンテンツテンプレに渡すモデル。</param>
    /// <param name="layoutMeta">パンくず・タイトル等の共通メタ。Content は本メソッドが上書きする。</param>
    public void RenderAndWrite(
        string urlPath,
        string section,
        string contentTemplate,
        object contentModel,
        LayoutModel layoutMeta)
    {
        if (!ShouldWrite(urlPath)) return;
        var pageHtml = RenderToHtml(urlPath, contentTemplate, contentModel, layoutMeta);
        WriteRendered(urlPath, section, pageHtml);
    }

    /// <summary>
    /// 通常ページ 1 件分の最終 HTML（レイアウト適用済み）を組み立てて文字列で返す。
    /// <see cref="RenderAndWrite"/> の前半（レンダリング）だけを切り出したメソッドで、
    /// ファイル書き出し・サマリ更新・sitemap 記録などの共有状態には一切触れない。
    /// 触れるのは引数の <paramref name="layoutMeta"/>（ページ私有のインスタンス前提）と
    /// スレッドセーフな <see cref="ScribanRenderer"/> のみのため、ページレンダリングの
    /// 並列実行フェーズから複数スレッドで同時に呼び出せる。
    /// 並列化するジェネレータは本メソッドで HTML を並列生成したのち、
    /// <see cref="WriteRendered"/> を元のページ順で逐次呼び出して書き出す
    /// （sitemap.xml の URL 並び＝記録順の決定論を保つため）。
    /// </summary>
    public string RenderToHtml(
        string urlPath,
        string contentTemplate,
        object contentModel,
        LayoutModel layoutMeta)
    {
        // コンテンツ部分を先にレンダリング → そのまま HTML 文字列として layout の Content に詰める。
        var contentHtml = _renderer.Render(contentTemplate, contentModel);

        // 共通項（SiteName / BaseUrl / OGP / GA4 / 著作権年 / パンくず JSON-LD）を
        // config から補完する。CanonicalPath が未指定なら本ページの urlPath を充てる。
        ApplyCommonLayoutDefaults(layoutMeta, urlPath);

        // SNS シェア機能。BaseUrl が空ならシェア対象 URL が組み立てられないため、
        // ShareUrl は空文字のままにして _layout.sbn 側で _share-buttons.sbn 表示を抑制する運用。
        // 本処理は通常ページ専用で、特例ページ（404 等）では意図的に空のままにするため
        // 共通ヘルパには含めず、このメソッド側にのみ置く。
        // SuppressShareButtons 指定ページ（運営情報系）はシェア対象外として ShareUrl を組み立てない。
        if (string.IsNullOrEmpty(layoutMeta.ShareUrl) && !string.IsNullOrEmpty(layoutMeta.BaseUrl) && !layoutMeta.SuppressShareButtons)
            layoutMeta.ShareUrl = layoutMeta.BaseUrl + layoutMeta.CanonicalPath;
        if (string.IsNullOrEmpty(layoutMeta.ShareText))
            layoutMeta.ShareText = BuildShareText(layoutMeta.PageTitle, layoutMeta.SiteBrandLabel);
        if (!string.IsNullOrEmpty(layoutMeta.RevealedPageTitle) && string.IsNullOrEmpty(layoutMeta.RevealedShareText))
            layoutMeta.RevealedShareText = BuildShareText(layoutMeta.RevealedPageTitle, layoutMeta.SiteBrandLabel);
        if (string.IsNullOrEmpty(layoutMeta.ShareHashtags))
            layoutMeta.ShareHashtags = DefaultShareHashtags;

        // 作品詳細・各話の詳細の「この作品の Blu-ray・CD」の枠の置き場は、本文から取り出してシェアボタン・引用ボックスの下に出す
        // （_layout.sbn の ShopBoxHtml）。トップページの枠（class に home-section が付く）は本文に残す。
        var shopBoxMatch = ShopBoxPlaceholderRegex.Match(contentHtml);
        if (shopBoxMatch.Success)
        {
            layoutMeta.ShopBoxHtml = shopBoxMatch.Value;
            contentHtml = contentHtml.Remove(shopBoxMatch.Index, shopBoxMatch.Length);
        }

        // Amazon 由来要素の有無をコンテンツ HTML から自動検出し、フッタ注記の出し分けに使う。
        // アフィリエイト参加表明はアソシエイトタグ付き URL（?tag= / &tag=）を含むページだけが対象
        // （免責事項のように本文で Amazon に言及しただけのページでは発火させない）。
        layoutMeta.HasAmazonAffiliateLinks = AmazonAffiliateLinkRegex.IsMatch(contentHtml);
        layoutMeta.HasAmazonImages = contentHtml.Contains("media-amazon.com", StringComparison.Ordinal);
        // 販売中の商品の枠の置き場。枠の中身（Amazon のリンクと画像）は JS が後から描くので、置き場の有無で見る。
        layoutMeta.HasShopBox = !string.IsNullOrEmpty(layoutMeta.ShopBoxHtml)
            || contentHtml.Contains("data-shop-series=", StringComparison.Ordinal);
        // YouTube 公式動画の埋め込み（エピソード詳細の次回予告等）があるページにも同様の権利注記を出す。
        layoutMeta.HasYoutubeEmbeds = contentHtml.Contains("youtube.com/embed/", StringComparison.Ordinal);
        // 読み込む Web フォントは本文に出る要素から決める。
        ApplyWebFonts(layoutMeta, contentHtml, isNotFoundPage: false);
        // 読む CSS（区画ごとの CSS か全部入りの site.css）と、要るページだけで読む JS を決める。
        ApplyAssetPlan(layoutMeta, contentTemplate, contentHtml);

        layoutMeta.Content = contentHtml;

        var pageHtml = _renderer.Render("_layout.sbn", layoutMeta);
        // 描き上がったページ（レイアウト込み）に出る語を、区画の CSS を作る材料として集める。
        _cssBundler?.Collect(contentTemplate, urlPath, pageHtml);
        return pageHtml;
    }

    /// <summary>
    /// ページが読む CSS の URL（<see cref="CssBundler.CssUrlFor"/>）と、要るページだけで読む JS の印（<see cref="ScriptPlan"/>）を決めて詰める。
    /// レイアウトを描く前に呼ぶ。本文（<paramref name="contentHtml"/>）はレイアウトに包む前のもの。
    /// </summary>
    private void ApplyAssetPlan(LayoutModel layoutMeta, string contentTemplate, string contentHtml)
    {
        layoutMeta.CssUrl = _cssBundler?.CssUrlFor(contentTemplate) ?? AssetUrl.Versioned("/assets/site.css");
        ScriptPlan.Apply(layoutMeta, contentHtml, _config.ScriptPlanEnabled);
    }

    /// <summary>
    /// ページで読む Web フォントの CSS の URL を <see cref="WebFontPlan"/> で決めて詰める。
    /// サイト名（ブランド書体で出す字）を使うので、<see cref="ApplyCommonLayoutDefaults"/> の後に呼ぶ。
    /// </summary>
    private static void ApplyWebFonts(LayoutModel layoutMeta, string contentHtml, bool isNotFoundPage)
    {
        layoutMeta.WebFontCssUrls = WebFontPlan.CommonCssUrls(contentHtml, layoutMeta, isNotFoundPage);
        layoutMeta.WebFontDesktopCssUrl = WebFontPlan.DesktopCssUrl(contentHtml);
    }

    /// <summary>アソシエイトタグ付き Amazon リンクの検出用正規表現（href 値内の ?tag= / &amp;tag= を要求）。</summary>
    private static readonly System.Text.RegularExpressions.Regex AmazonAffiliateLinkRegex =
        new(@"amazon\.co\.jp/[^""']*[?&]tag=", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>作品詳細・各話の詳細の販売中の商品の枠の置き場（class が shop-box だけのもの。トップページの home-section 付きは対象外）。</summary>
    private static readonly System.Text.RegularExpressions.Regex ShopBoxPlaceholderRegex =
        new(@"[ 	]*<aside class=""shop-box""[^>]*></aside>[ 	]*?
?", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// レンダリング済みの最終 HTML をファイルへ書き出し（中身が前回と同じなら書かない）、サマリ・進捗・sitemap 記録を更新する。
    /// <see cref="RenderAndWrite"/> の後半（書き出し）だけを切り出したメソッド。
    /// <see cref="_writtenPages"/> 等の共有状態を更新するため、並列実行フェーズからは呼ばず、
    /// 必ず元のページ順での逐次実行コンテキストから呼ぶこと（sitemap.xml の並びが
    /// ビルドごとに揺れない決定論を担保する）。
    /// </summary>
    public void WriteRendered(string urlPath, string section, string pageHtml)
    {
        if (!ShouldWrite(urlPath)) return;
        _output.WriteText(PathUtil.ToOutputFilePath(_config.OutputDirectory, urlPath), pageHtml);
        RememberStableHash(urlPath, pageHtml);

        RecordWritten(urlPath, section);
    }

    /// <summary>
    /// ページ（URL パス）→ 中身の変化を判定する印（今の版と前の版。<see cref="StableContentHash"/>）。サイトマップの更新日を決めるのに使う。
    /// 書くときに手元の HTML から取るので、出力のファイルを読み返さない。並列の描画から書くので並行辞書。
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Current, string Legacy)> _stableHashes = new(StringComparer.Ordinal);

    /// <summary>
    /// 書き出すページの中身の印を控える。サイトマップを作る全体ビルドだけで取る（一部だけのビルドでは使わない）。
    /// </summary>
    private void RememberStableHash(string urlPath, string pageHtml)
    {
        if (!string.IsNullOrEmpty(_config.PageFilter)) return;
        _stableHashes[urlPath] = (StableContentHash.FromHtml(pageHtml), StableContentHash.LegacyFromHtml(pageHtml));
    }

    /// <summary>書くときに控えたページの中身の印（今の版と前の版）。控えていないページは null。</summary>
    public (string Current, string Legacy)? StableHashOf(string urlPath)
        => _stableHashes.TryGetValue(urlPath, out var hashes) ? hashes : null;

    /// <summary>
    /// ページ（URL パス）→ サイトマップの更新日として、そのまま使う日時（ISO 8601・UTC）。原稿が更新日を自分で持つページ
    /// （コラム。前置きの updated、無ければ date）だけが入れる。入っているページは、中身の印の変化で更新日を決めない。
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _declaredLastmods = new(StringComparer.Ordinal);

    /// <summary>ページのサイトマップの更新日を、原稿の持つ日時で決める（<see cref="DeclaredLastmodOf"/>）。</summary>
    public void DeclareLastmod(string urlPath, DateTimeOffset at)
        => _declaredLastmods[urlPath] = at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>原稿の持つ日時で決めたサイトマップの更新日。決めていないページは null（中身の印の変化で決める）。</summary>
    public string? DeclaredLastmodOf(string urlPath)
        => _declaredLastmods.TryGetValue(urlPath, out var iso) ? iso : null;

    /// <summary>
    /// ページに添えるファイル（コラムの図など）を、ページと同じディレクトリへ写す。<paramref name="pageUrlPath"/> はページの URL
    /// （<c>/articles/x/</c>）、<paramref name="relativePath"/> はページからの相対パス。大きさと更新時刻が同じなら写さない。
    /// ピンポイントビルドでそのページが対象外なら写さない。
    /// </summary>
    public void CopyPageAsset(string pageUrlPath, string sourcePath, string relativePath)
    {
        if (!ShouldWrite(pageUrlPath)) return;
        var pageDir = Path.GetDirectoryName(PathUtil.ToOutputFilePath(_config.OutputDirectory, pageUrlPath)) ?? _config.OutputDirectory;
        _output.CopyFrom(sourcePath, Path.Combine(pageDir, relativePath));
    }

    /// <summary>
    /// 通常ページ 1 件分をレンダリングしてファイルへ書き出す（中身が前回と同じなら書かない）ところまでを行い、
    /// サマリ・進捗・sitemap 記録は行わない。書き出し先パスはページごとに互いに異なるため、本メソッドは
    /// ページレンダリングの並列実行フェーズから複数スレッドで同時に呼び出せる
    /// （ファイル作成はウイルススキャン等で 1 件あたりの待ちが意外と大きく、並列化の効果が出る）。
    /// 呼び出し側は全ページ完了後に <see cref="RecordWritten"/> を元のページ順で逐次呼び出して
    /// 記録を確定させること。
    /// </summary>
    public void RenderAndWriteFile(
        string urlPath,
        string contentTemplate,
        object contentModel,
        LayoutModel layoutMeta)
    {
        if (!ShouldWrite(urlPath)) return;
        var pageHtml = RenderToHtml(urlPath, contentTemplate, contentModel, layoutMeta);
        _output.WriteText(PathUtil.ToOutputFilePath(_config.OutputDirectory, urlPath), pageHtml);
        RememberStableHash(urlPath, pageHtml);
    }

    /// <summary>
    /// 書き出し済みページ 1 件分のサマリ・進捗・sitemap 記録を更新する。
    /// <see cref="_writtenPages"/> 等の共有状態を更新するため、並列実行フェーズからは呼ばず、
    /// 必ず元のページ順での逐次実行コンテキストから呼ぶこと。
    /// </summary>
    public void RecordWritten(string urlPath, string section)
    {
        if (!ShouldWrite(urlPath)) return;
        _summary.IncrementPage(section);
        _reporter?.PageWritten();

        // sitemap.xml 生成用に URL を記録（重複は無視）。
        if (_writtenPathSet.Add(urlPath))
        {
            _writtenPages.Add(new WrittenPage
            {
                UrlPath = urlPath,
                Section = section
            });
        }
    }

    /// <summary>
    /// 出力ファイル名を直接指定してページを書き出す。
    /// 末尾スラッシュ URL 規約から外れる例外ページ（<c>/404.html</c> 等）のために設けた特別ルート。
    /// 通常ページと違い、本メソッドで書き出したページは <see cref="WrittenPages"/> に記録されず、
    /// したがって <c>sitemap.xml</c> にも掲載されない（404 は SERP インデックス対象外であるべきため）。
    /// レイアウトメタの自動補完（SiteName / BaseUrl / OgType / シェアテキスト等）は通常ページと同等に行う。
    /// </summary>
    /// <param name="outputFileName">
    /// 出力ファイル名（拡張子含む、スラッシュ無し）。例: <c>"404.html"</c>。
    /// 出力ルート直下に書き出す。サブディレクトリへの配置は本オーバーロードでは未サポート。
    /// </param>
    /// <param name="canonicalPath">
    /// 当該ページの URL パス（<c>"/404.html"</c> など）。canonical / og:url の生成と
    /// シェアボタン用 URL の組み立てに使う。書き出し先パスとは独立。
    /// </param>
    /// <param name="section">サマリ用セクションラベル。</param>
    /// <param name="contentTemplate">コンテンツテンプレ名。</param>
    /// <param name="contentModel">コンテンツテンプレに渡すモデル。</param>
    /// <param name="layoutMeta">レイアウト共通メタ。</param>
    public void RenderAndWriteToOutputFile(
        string outputFileName,
        string canonicalPath,
        string section,
        string contentTemplate,
        object contentModel,
        LayoutModel layoutMeta)
    {
        if (!ShouldWrite(canonicalPath)) return;
        var contentHtml = _renderer.Render(contentTemplate, contentModel);

        // 通常 RenderAndWrite と同じレイアウトメタ補完処理を共通ヘルパで実施する。
        // CanonicalPath は書き出し先ファイル名とは独立に、引数の canonicalPath を充てる。
        ApplyCommonLayoutDefaults(layoutMeta, canonicalPath);
        // 404 ページは「シェアして広めたい性格のページ」ではないが、_layout.sbn が _share-buttons.sbn を
        // 無条件 include するため、ShareUrl を空文字のままにしてパーシャル側で出力ごとスキップさせる
        // 仕様にあわせる（ShareText / ShareHashtags も既定で空文字のままにしておく）。
        // ※ シェアボタンを出したい特例ページがあれば、呼び出し側で ShareUrl 等を明示すること。
        // BreadcrumbList JSON-LD は共通ヘルパ内で通常通り組み立てる（パンくず未指定なら出力されない）。
        // このルートで書き出すのは 404 ページなので、見出しの飾りの書体（Kaisei Decol）を読む。
        ApplyWebFonts(layoutMeta, contentHtml, isNotFoundPage: true);
        ApplyAssetPlan(layoutMeta, contentTemplate, contentHtml);

        layoutMeta.Content = contentHtml;

        var pageHtml = _renderer.Render("_layout.sbn", layoutMeta);
        _cssBundler?.Collect(contentTemplate, canonicalPath, pageHtml);

        _output.WriteText(Path.Combine(_config.OutputDirectory, outputFileName), pageHtml);

        _summary.IncrementPage(section);
        _reporter?.PageWritten();
        // 注意：sitemap.xml に載せないため _writtenPages への登録は行わない。
    }

    /// <summary>
    /// レイアウト共通メタの自動補完。<see cref="RenderAndWrite"/> と
    /// <see cref="RenderAndWriteToOutputFile"/> の双方から呼ぶ共通処理。
    /// 補完対象は SiteName / BaseUrl / CanonicalPath / OgType / OgImage /
    /// Ga4MeasurementId / GoogleSiteVerification /
    /// CopyrightYears と、パンくず由来の BreadcrumbList JSON-LD。いずれも
    /// 呼び出し側で未指定（空）のプロパティだけを config 値や算出値で埋める
    /// （明示設定があればそれを優先）。
    /// SNS シェア系（ShareUrl / ShareText / ShareHashtags）は呼び出し側ごとに
    /// 扱いが異なる（特例ページではあえて空のままにする）ため、本メソッドには
    /// 含めず各呼び出し側に委ねる。BreadcrumbList JSON-LD の入力（Breadcrumbs /
    /// BaseUrl）はシェア系処理の影響を受けないため、シェア系より先に組み立てても
    /// 出力は同一となる。
    /// </summary>
    /// <param name="layoutMeta">補完対象のレイアウトメタ。空のプロパティのみ埋める。</param>
    /// <param name="canonicalPath">
    /// canonical / og:url に用いる当該ページの URL パス。
    /// 書き出し先ファイルパスとは独立（特例ページでは別指定になり得る）。
    /// </param>
    private void ApplyCommonLayoutDefaults(LayoutModel layoutMeta, string canonicalPath)
    {
        // SiteName / SiteNameJa / SiteBrandLabel / BaseUrl / CanonicalPath は
        // 呼び出し側未指定でも config から補える。
        if (string.IsNullOrEmpty(layoutMeta.SiteName))
            layoutMeta.SiteName = _config.SiteName;
        if (string.IsNullOrEmpty(layoutMeta.SiteNameJa))
            layoutMeta.SiteNameJa = _config.SiteNameJa;
        if (string.IsNullOrEmpty(layoutMeta.SiteBrandLabel))
            layoutMeta.SiteBrandLabel = _config.SiteBrandLabel;
        if (string.IsNullOrEmpty(layoutMeta.BaseUrl))
            layoutMeta.BaseUrl = _config.BaseUrl;
        if (string.IsNullOrEmpty(layoutMeta.CanonicalPath))
            layoutMeta.CanonicalPath = canonicalPath;
        // OGP の og:type が呼び出し側未指定なら "website" を既定に。
        if (string.IsNullOrEmpty(layoutMeta.OgType))
            layoutMeta.OgType = "website";
        // og:image はページ専用カード → 明示指定 → サイト共通の既定画像、の優先順で決める。
        // 専用カードを持つページはここでラスタライズまで済ませ、その絶対 URL を og:image に充てる
        // （出力先がページごとに異なるため並列レンダリングフェーズから呼んでも競合しない）。
        // Generator がカードを指定していないページ（索引・統計・規約など）にも、ページ名と
        // 説明文から組んだ既定カードを充てて、全ページが画像付きでシェアされる状態にする。
        // いずれかが入れば Twitter カードは summary_large_image になる。
        layoutMeta.OgCard ??= BuildFallbackOgCard(layoutMeta);
        if (string.IsNullOrEmpty(layoutMeta.OgImage) && layoutMeta.OgCard is not null)
            layoutMeta.OgImage = RenderOgCard(layoutMeta.OgCard, layoutMeta.CanonicalPath);
        if (string.IsNullOrEmpty(layoutMeta.OgImage) && !string.IsNullOrEmpty(_config.DefaultOgImage))
            layoutMeta.OgImage = _config.DefaultOgImage;
        // 寸法を出せるのは寸法が判っている自前カードだけ。DefaultOgImage は任意の画像を指しうるので
        // 実寸を知らないまま 1200×630 と名乗らせない（消費側が誤った領域を確保してしまう）。
        if (layoutMeta.OgImage.StartsWith($"{_config.BaseUrl}/og/", StringComparison.Ordinal))
        {
            layoutMeta.OgImageWidth = OgCardRenderer.CardWidth;
            layoutMeta.OgImageHeight = OgCardRenderer.CardHeight;
        }
        // 画像に OGP カードを入れる JSON-LD（コラムの Article など）は、og:image が決まったここで image を足して文字列にする。
        // 寸法の判っている自前カードは ImageObject に幅と高さを添え、それ以外は URL だけを入れる。
        if (layoutMeta.JsonLdWithOgImage is { } jsonLdNode && string.IsNullOrEmpty(layoutMeta.JsonLd))
        {
            if (!string.IsNullOrEmpty(layoutMeta.OgImage))
            {
                jsonLdNode["image"] = layoutMeta.OgImageWidth > 0
                    ? new Dictionary<string, object?>
                    {
                        ["@type"] = "ImageObject",
                        ["url"] = layoutMeta.OgImage,
                        ["width"] = layoutMeta.OgImageWidth,
                        ["height"] = layoutMeta.OgImageHeight,
                    }
                    : layoutMeta.OgImage;
            }
            layoutMeta.JsonLd = JsonLdBuilder.Serialize(jsonLdNode);
        }
        // GA4 / Search Console は config から自動補完（layoutMeta 側では指定不要）。
        if (string.IsNullOrEmpty(layoutMeta.Ga4MeasurementId))
            layoutMeta.Ga4MeasurementId = _config.Ga4MeasurementId;
        if (string.IsNullOrEmpty(layoutMeta.GoogleSiteVerification))
            layoutMeta.GoogleSiteVerification = _config.GoogleSiteVerification;
        // 著作権表記年。コンストラクタで算出済みの値を毎ページ同じ内容で詰める。
        // Generator から個別指定する想定は無いが、もし明示設定があればそちらを優先する。
        if (string.IsNullOrEmpty(layoutMeta.CopyrightYears))
            layoutMeta.CopyrightYears = _copyrightYears;

        // パンくず由来の BreadcrumbList 構造化データを自動生成。
        if (string.IsNullOrEmpty(layoutMeta.BreadcrumbJsonLd))
            layoutMeta.BreadcrumbJsonLd = BuildBreadcrumbJsonLd(layoutMeta.Breadcrumbs, layoutMeta.BaseUrl);

        // グローバルナビの項目列。現在ページの URL パスから「いまどのセクションに居るか」を解決して
        // IsActive を立てる（ヘッダナビ・モバイルオーバーレイの双方で現在地ハイライトに使う）。
        if (layoutMeta.NavItems.Count == 0)
            layoutMeta.NavItems = BuildNavItems(canonicalPath);
    }

    /// <summary>
    /// グローバルナビの定義（ラベル・URL・前に区切りを入れるか）。ヘッダ・モバイルオーバーレイ共通。
    /// ラベルはナビ用の短い呼び名（キャラクター → キャラ、書籍 → 本）。データベースの項目のあとに区切りを入れてコラムを置く。
    /// </summary>
    private static readonly (string Label, string Url, bool SeparatedBefore)[] GlobalNavDefinition =
    {
        ("シリーズ", "/series/", false),
        ("プリキュア", "/precures/", false),
        ("キャラ", "/characters/", false),
        ("音楽", "/music/", false),
        ("本", "/books/", false),
        ("クリエイター", "/creators/", false),
        ("統計", "/stats/", false),
        ("フォント", "/fonts/", false),
        ("このサイトについて", "/about/", false),
        ("コラム", "/articles/", true),
    };

    /// <summary>
    /// 本番モードのときだけグローバルナビから外す URL の集合（本番ではまだ作らないセクション用）。いまは無い。
    /// テストモードでは全項目を出す。
    /// </summary>
    private static readonly HashSet<string> ProductionHiddenNavUrls = new(StringComparer.Ordinal);

    /// <summary>
    /// 現在ページの URL パスからグローバルナビ項目列を組み立て、所属セクションの項目に IsActive を立てる。
    /// 所属の解決はナビに出ていない URL も配下として扱う：楽曲・商品・劇伴は「音楽」、
    /// 人物・企業は「クリエイター」、エピソード詳細はシリーズ配下なので「シリーズ」。
    /// どのセクションにも属さないページ（ホーム・運営情報など）は全項目非アクティブ。
    /// </summary>
    private IReadOnlyList<NavItem> BuildNavItems(string urlPath)
    {
        string activeUrl = "";
        if (urlPath.StartsWith("/series/", StringComparison.Ordinal)) activeUrl = "/series/";
        else if (urlPath.StartsWith("/precures/", StringComparison.Ordinal)) activeUrl = "/precures/";
        else if (urlPath.StartsWith("/characters/", StringComparison.Ordinal)) activeUrl = "/characters/";
        else if (urlPath.StartsWith("/music/", StringComparison.Ordinal)
              || urlPath.StartsWith("/songs/", StringComparison.Ordinal)
              || urlPath.StartsWith("/products/", StringComparison.Ordinal)
              || urlPath.StartsWith("/bgms/", StringComparison.Ordinal)) activeUrl = "/music/";
        else if (urlPath.StartsWith("/books/", StringComparison.Ordinal)) activeUrl = "/books/";
        else if (urlPath.StartsWith("/creators/", StringComparison.Ordinal)
              || urlPath.StartsWith("/people/", StringComparison.Ordinal)
              || urlPath.StartsWith("/companies/", StringComparison.Ordinal)) activeUrl = "/creators/";
        else if (urlPath.StartsWith("/stats/", StringComparison.Ordinal)) activeUrl = "/stats/";
        else if (urlPath.StartsWith("/fonts/", StringComparison.Ordinal)) activeUrl = "/fonts/";
        else if (urlPath.StartsWith("/articles/", StringComparison.Ordinal)) activeUrl = "/articles/";
        else if (urlPath.StartsWith("/about/", StringComparison.Ordinal)) activeUrl = "/about/";

        var items = new List<NavItem>(GlobalNavDefinition.Length);
        foreach (var (label, url, separatedBefore) in GlobalNavDefinition)
        {
            // 本番モードでは暫定非表示セクションをナビから外す（テストでは全部出す）。
            if (_config.IsProductionMode && ProductionHiddenNavUrls.Contains(url))
                continue;
            items.Add(new NavItem { Label = label, Url = url, IsActive = url == activeUrl, IsSeparatedBefore = separatedBefore });
        }
        return items;
    }

    /// <summary>
    /// フッタ著作権表記用の「年」文字列を組み立てる。
    /// <list type="bullet">
    ///   <item>公開年と現在年が同じ → <c>"2026"</c> のような単年表記。</item>
    ///   <item>現在年が公開年より後 → <c>"2026-2027"</c> のような期間表記。</item>
    ///   <item>現在年が公開年より前（極端なシステム時刻ずれ）→ 公開年のみで安全側に倒す。</item>
    /// </list>
    /// </summary>
    private static string BuildCopyrightYearsString(int publishedYear, int currentYear)
    {
        if (currentYear <= publishedYear)
        {
            return publishedYear.ToString("D4");
        }
        return $"{publishedYear:D4}-{currentYear:D4}";
    }

    /// <summary>SNS シェア用の本文テキストを組み立てる。 「ページタイトル | サイト名」を 1 行目に置き、サイト URL は別途 シェア URL クエリ <c>url=</c> として渡るため本文には含めない（重複を避ける）。 PageTitle が空のときはサイト名のみを返す。</summary>
    private static string BuildShareText(string pageTitle, string siteBrandLabel)
    {
        if (string.IsNullOrEmpty(pageTitle))
            return siteBrandLabel;
        return $"{pageTitle} | {siteBrandLabel}";
    }

    /// <summary>
    /// パンくず配列から Schema.org の <c>BreadcrumbList</c> 構造化データを JSON 文字列で組み立てる。
    /// <list type="bullet">
    ///   <item>パンくずが 0 件のときは空文字を返す（出力しない）。</item>
    ///   <item><see cref="BreadcrumbItem.Url"/> が空（自分自身）の項目は、絶対 URL に
    ///     <paramref name="baseUrl"/> + <see cref="LayoutModel.CanonicalPath"/> を埋める形ではなく、
    ///     <c>item</c> を省略する（パンくず最終項目は URL 不要）。それ以外は <paramref name="baseUrl"/> と
    ///     結合して絶対 URL 化する。<paramref name="baseUrl"/> が空のときは相対パスのまま渡す。</item>
    /// </list>
    /// </summary>
    private static string BuildBreadcrumbJsonLd(IReadOnlyList<BreadcrumbItem> crumbs, string baseUrl)
    {
        if (crumbs is null || crumbs.Count == 0) return "";

        var list = new List<BreadcrumbListItemJson>(crumbs.Count);
        for (int i = 0; i < crumbs.Count; i++)
        {
            var c = crumbs[i];
            string? itemUrl = null;
            if (!string.IsNullOrEmpty(c.Url))
            {
                itemUrl = string.IsNullOrEmpty(baseUrl) ? c.Url : baseUrl + c.Url;
            }
            list.Add(new BreadcrumbListItemJson
            {
                Type = "ListItem",
                Position = i + 1,
                Name = c.Label,
                Item = itemUrl
            });
        }

        var payload = new BreadcrumbListJson
        {
            Context = "https://schema.org",
            Type = "BreadcrumbList",
            ItemListElement = list
        };
        return JsonSerializer.Serialize(payload, JsonLdSerializerOptions);
    }

    /// <summary>BreadcrumbList JSON-LD のルート要素。</summary>
    private sealed class BreadcrumbListJson
    {
        [JsonPropertyName("@context")] public string Context { get; set; } = "";
        [JsonPropertyName("@type")] public string Type { get; set; } = "";
        [JsonPropertyName("itemListElement")] public List<BreadcrumbListItemJson> ItemListElement { get; set; } = new();
    }

    /// <summary>BreadcrumbList の 1 項目。<see cref="Item"/> は null のときシリアライズ対象から外れる。</summary>
    private sealed class BreadcrumbListItemJson
    {
        [JsonPropertyName("@type")] public string Type { get; set; } = "";
        [JsonPropertyName("position")] public int Position { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("item")] public string? Item { get; set; }
    }
}

/// <summary>ビルドで出力した 1 ページの記録（sitemap.xml 生成用）。</summary>
public sealed class WrittenPage
{
    /// <summary>サイト内 URL パス（先頭スラッシュ付き、末尾スラッシュ付き）。</summary>
    public string UrlPath { get; set; } = "";

    /// <summary>BuildSummary のセクション名（"home" / "series" / "stats" 等）。
    /// sitemap.xml の priority 設定に使う。</summary>
    public string Section { get; set; } = "";
}

/// <summary>ページに置くサブタイトルのテロップ画像。<see cref="Src"/> はサイトルートからのパス（版の印 <c>?v=</c> 付き）、幅・高さは CSS ピクセル。</summary>
public sealed record SubtitleTelopImage(string Src, int Width, int Height);

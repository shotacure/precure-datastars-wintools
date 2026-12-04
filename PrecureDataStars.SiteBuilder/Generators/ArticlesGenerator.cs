using System.Globalization;
using Markdig;
using PrecureDataStars.SiteBuilder.Pipeline;
using PrecureDataStars.SiteBuilder.Rendering;

namespace PrecureDataStars.SiteBuilder.Generators;

/// <summary>
/// <c>content/articles/*.md</c>（Markdown ＋ front-matter）からコラムを生成するジェネレータ。
/// DB に依存せず、ビルド出力へコピーされた Markdown を読み、<c>/articles/{slug}/</c> と
/// 一覧 <c>/articles/</c> を出力する。本文は Markdig で HTML 化し、既存レイアウト
/// （ヘッダ／フッタ／ナビ／シェア）に流し込む。記事は運営情報ページと違い
/// シェア対象なので <see cref="LayoutModel.SuppressShareButtons"/> は立てない。
/// <para>
/// 本番モードでは、下書き（front-matter の <c>draft: true</c>）と、公開日時（<c>date</c>）がビルド時点より
/// 後の原稿を出さない。公開日時を迎えた後の本番ビルドで初めて出る（水曜・土曜 8:30 の定時ビルドがこれを拾う）。
/// テストモードでは、原稿を書いている途中に読めるよう、下書きも公開前の原稿も出す。
/// </para>
/// <para>
/// 原稿と同じ名前のフォルダ（<c>articles/{原稿のファイル名}/</c>）に置いた図などの素材は、出すコラムについてだけ
/// 記事のページと同じ場所（<c>/articles/{slug}/</c>）へ写す。原稿からは相対パス（<c>![説明](size-chart.svg)</c>）で参照する。
/// 名前が「.」で始まるファイル・フォルダと、記事のページそのものと同名の <c>index.html</c> は写さない。
/// </para>
/// </summary>
public sealed class ArticlesGenerator
{
    private readonly BuildContext _ctx;
    private readonly PageRenderer _page;

    /// <summary>一覧のカードに題名を並べる、新しい記事の本数。</summary>
    private const int LatestArticlesOnCard = 4;

    /// <summary>記事のカードの要約を組む書体（precure.news の記事のカードの要約と同じ）。</summary>
    private const string SummaryFontFamily = "FOT-筑紫新聞明朝 Pr6N L";

    /// <summary>記事のカードの要約の平体の率（precure.news の記事のカードの要約と同じ 80%）。</summary>
    private const float SummaryVerticalScale = 0.8f;

    // Markdig パイプライン。テーブル・自動リンク等の一般的な拡張を有効化する
    // （入力は内製の信頼ソースのため、サニタイズは行わない＝既存テンプレと同じ前提）。
    // 強調の拡張は打ち消し線（~~文字~~）だけにする。曲名・盤名は「~光の章~」のように半角の ~ で副題を挟むので、
    // 単独の ~ を下付き文字にしない。先に登録した拡張が優先され、UseAdvancedExtensions の既定（下付き・上付きなど全部）は入らない。
    private static readonly MarkdownPipeline MarkdownPipeline =
        new MarkdownPipelineBuilder()
            .UseEmphasisExtras(Markdig.Extensions.EmphasisExtras.EmphasisExtraOptions.Strikethrough)
            .UseAdvancedExtensions()
            .Build();

    public ArticlesGenerator(BuildContext ctx, PageRenderer page)
    {
        _ctx = ctx;
        _page = page;
    }

    public void Generate()
    {
        _ctx.Logger.Section("Generating articles");
        var articles = LoadArticles();

        // 各記事詳細。
        for (int i = 0; i < articles.Count; i++)
        {
            var a = articles[i];
            var (mainHtml, footnotesHtml) = SplitFootnotes(a.BodyHtml);
            var content = new ArticleContentModel
            {
                Title = a.Title,
                // 記事メタは読み込み元で欠けている可能性があるため、表示側の非 null 前提に合わせて丸める。
                DateLabel = a.DateLabel ?? "",
                DateIso = a.DateIso,
                UpdatedLabel = a.UpdatedLabel,
                UpdatedIso = a.UpdatedIso,
                Tags = a.Tags ?? Array.Empty<string>(),
                BodyHtml = mainHtml,
                FootnotesHtml = footnotesHtml,
                // ほかのコラムは公開日時の新しい順に、この記事を除いて上から並べる。
                MoreArticles = articles.Where(x => !ReferenceEquals(x, a)).Take(MoreArticlesMax).Select(ToMoreLink).ToList(),
                HasTweet = a.BodyHtml.Contains("twitter-tweet", StringComparison.Ordinal),
                HasPhoto = a.BodyHtml.Contains(PhotoFigureOpen, StringComparison.Ordinal),
                // 並びは新しい順なので、1 つ後ろが古い記事（前の記事）、1 つ前が新しい記事（次の記事）。
                Prev = i + 1 < articles.Count ? ToLink(articles[i + 1]) : null,
                Next = i > 0 ? ToLink(articles[i - 1]) : null,
            };
            var layout = new LayoutModel
            {
                PageTitle = a.Title,
                MetaDescription = a.Description,
                // 記事は本文の量を数で語れないので、種別と日付・タグで識別できるようにする。
                // 見出しの下に前置き（description）を文章として流し込み、入り切らなければ最後の行を「…」で切る。
                // タグは要約に高さを回すため「音楽・データ」のように 1 行にまとめて下に置く。
                // 要約は precure.news の記事のカードと同じ書体・平体で組む。
                OgCard = new OgCardSpec(Kicker: "コラム", Title: a.Title)
                {
                    KickerRight = a.DateLabel ?? "",
                    InlineFacts = string.IsNullOrWhiteSpace(a.Description)
                        ? Array.Empty<OgCardFactLine>()
                        : new[] { new OgCardFactLine("", a.Description.Trim()) },
                    InlineFactsFontFamily = SummaryFontFamily,
                    InlineFactsVerticalScale = SummaryVerticalScale,
                    InlineFactsProse = true,
                    Facts = a.Tags is { Count: > 0 } tags
                        ? new[] { new OgCardFactLine("", string.Join("・", tags.Take(3))) }
                        : Array.Empty<OgCardFactLine>()
                },
                Breadcrumbs = new[]
                {
                    new BreadcrumbItem { Label = "ホーム", Url = "/" },
                    new BreadcrumbItem { Label = "コラム", Url = "/articles/" },
                    new BreadcrumbItem { Label = a.Title, Url = "" },
                },
                // 記事であることを示す構造化データ。画像（OGP カード）は PageRenderer が描いた後に足す。
                JsonLdWithOgImage = BuildArticleJsonLd(a),
            };
            // サイトマップの更新日は、原稿の前置きの日時で決める：最終更新日（updated）があればその日の 8:30、無ければ公開日時（date）。
            // 一覧の並びに使う日時（LastActiveAt。日本時間）と同じ。ほかのコラムを出しても、このコラムの更新日は進まない。
            // 日時の無い原稿は決めない（中身の印の変化で決まる）。
            if (a.LastActiveAt != DateTime.MinValue)
                _page.DeclareLastmod($"/articles/{a.Slug}/", new DateTimeOffset(DateTime.SpecifyKind(a.LastActiveAt, DateTimeKind.Local)));
            _page.RenderAndWrite($"/articles/{a.Slug}/", "articles", "article-detail.sbn", content, layout);
            CopyAssets(a);
        }

        // 一覧ページ。日付（date）の無い原稿を一番上にまとめ、その中は slug の昇順に並べる
        // （テストビルドで、日付を決めていない書きかけの原稿がすぐ目に入るように）。
        // 日付のある原稿は、公開日時と最終更新日のうち新しいほう（Article.LastActiveAt）の降順に並べ、
        // 公開後に書き直した記事を上へ上げる。同じ日時は公開日時の降順、それも同じなら slug の昇順。
        // 記事のページの前後の記事は、上の公開順のまま（書き直すたびに前後が入れ替わらないように）。
        var floated = articles.ToList();
        floated.Sort((a, b) =>
        {
            bool aUndated = a.Date == DateTime.MinValue;
            bool bUndated = b.Date == DateTime.MinValue;
            if (aUndated != bUndated) return aUndated ? -1 : 1;
            if (aUndated) return string.CompareOrdinal(a.Slug, b.Slug);
            int cmp = b.LastActiveAt.CompareTo(a.LastActiveAt);
            if (cmp == 0) cmp = b.Date.CompareTo(a.Date);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.Slug, b.Slug);
        });
        var indexModel = new ArticlesIndexModel
        {
            Articles = floated.Select(a => new ArticleSummary
            {
                Title = a.Title,
                Description = a.Description,
                Url = $"/articles/{a.Slug}/",
                DateLabel = a.DateLabel,
                DateIso = a.DateIso,
                UpdatedLabel = a.UpdatedLabel,
                UpdatedIso = a.UpdatedIso,
                Tags = a.Tags,
                // 未公開の印はテストビルドだけ。本番では、日付の無い原稿も公開済みとして並ぶので印を付けない。
                UnpublishedLabel = _ctx.Config.IsProductionMode ? "" : UnpublishedLabelOf(a, DateTimeOffset.Now),
            }).ToList(),
        };
        var indexLayout = new LayoutModel
        {
            PageTitle = "コラム",
            // 記事の本数ではなく、新しい記事の題名を日付つきで 1 行ずつ並べる（何が読めるかがシェア先で分かるように）。
            // 並びは一覧と同じで、書き直した記事の日付は最終更新日にする（上から新しい順に読めるように）。
            OgCard = new OgCardSpec(Kicker: "", Title: "コラム")
            {
                Facts = floated.Take(LatestArticlesOnCard)
                    .Select(a => new OgCardFactLine(a.UpdatedLabel != "" ? a.UpdatedLabel : a.DateLabel ?? "", a.Title))
                    .ToList()
            },
            MetaDescription =
                // ページの冒頭文（articles-index.sbn の .articles-lead）と同じ文。
                "precure.tvを運営する祥太による、歴代プリキュアを多種多様なアプローチで読み解いていくコラムです。毎週水曜・土曜の朝 8:30 に更新します。",
            Breadcrumbs = new[]
            {
                new BreadcrumbItem { Label = "ホーム", Url = "/" },
                new BreadcrumbItem { Label = "コラム", Url = "" },
            },
        };
        _page.RenderAndWrite("/articles/", "articles", "articles-index.sbn", indexModel, indexLayout);

        _ctx.Logger.Success($"/articles/（{articles.Count} 記事）");
    }

    /// <summary>
    /// 原稿と同じ名前のフォルダの中身（図などの素材）を、記事のページと同じ場所へ写す。フォルダが無ければ何もしない。
    /// </summary>
    private void CopyAssets(Article a)
    {
        if (!Directory.Exists(a.AssetDir)) return;
        var pageUrl = $"/articles/{a.Slug}/";
        int copied = 0;
        foreach (var file in Directory.EnumerateFiles(a.AssetDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(a.AssetDir, file);
            var parts = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (parts.Any(p => p.StartsWith('.'))) continue;
            if (string.Equals(rel, "index.html", StringComparison.OrdinalIgnoreCase))
            {
                _ctx.Logger.Warn($"コラムの素材に index.html があります（記事のページと重なるので写しません）: {a.Slug}");
                continue;
            }
            _page.CopyPageAsset(pageUrl, file, rel);
            copied++;
        }
        if (copied > 0) _ctx.Logger.Info($"コラム {a.Slug} の素材 {copied} 件を写しました。");
    }

    /// <summary>
    /// コラムの詳細ページの Schema.org Article（JSON-LD のノード）を組み立てる。
    /// 書き手はサイトの運営者（祥太。about のページと X）、発行元はトップの構造化データの Organization（<c>/#organization</c>）。
    /// 公開日時は front-matter の date（時刻と時差つき）、更新日時は updated があればその日、無ければ公開日時。
    /// 画像（image）は OGP カードで、<see cref="LayoutModel.JsonLdWithOgImage"/> として渡し、PageRenderer が足す。
    /// サイトの URL（BaseUrl）が無いビルドでは、URL を持つ項目を出さない。
    /// </summary>
    private Dictionary<string, object?> BuildArticleJsonLd(Article a)
    {
        string baseUrl = _ctx.Config.BaseUrl;
        string siteName = string.IsNullOrEmpty(_ctx.Config.SiteNameJa) ? _ctx.Config.SiteName : _ctx.Config.SiteNameJa;
        var node = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "Article",
            ["headline"] = a.Title,
            ["description"] = string.IsNullOrWhiteSpace(a.Description) ? null : a.Description.Trim(),
            ["inLanguage"] = "ja",
        };
        if (a.PublishAt != DateTimeOffset.MinValue)
        {
            string published = a.PublishAt.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
            node["datePublished"] = published;
            // 更新日は日付だけで持つので、公開と同じ 8:30（日本時間）の日時にして、公開日時と同じ形で出す。
            node["dateModified"] = a.UpdatedIso != ""
                ? $"{a.UpdatedIso}T{UpdatedTimeOfDay:hh\\:mm\\:ss}+09:00"
                : published;
        }
        var author = new Dictionary<string, object?>
        {
            ["@type"] = "Person",
            ["name"] = "祥太",
            ["sameAs"] = new[] { HomeGenerator.OperatorXUrl },
        };
        var publisher = new Dictionary<string, object?>
        {
            ["@type"] = "Organization",
            ["name"] = siteName,
        };
        if (!string.IsNullOrEmpty(baseUrl))
        {
            string pageUrl = $"{baseUrl}/articles/{a.Slug}/";
            node["url"] = pageUrl;
            node["mainEntityOfPage"] = new Dictionary<string, object?> { ["@type"] = "WebPage", ["@id"] = pageUrl };
            author["url"] = baseUrl + "/about/";
            publisher["@id"] = baseUrl + "/#organization";
            publisher["url"] = baseUrl + "/";
        }
        node["author"] = author;
        node["publisher"] = publisher;
        return node;
    }

    /// <summary>最終更新日（updated。日付だけ）の時刻。コラムの公開と同じ朝 8:30（日本時間）とみなす。</summary>
    private static readonly TimeSpan UpdatedTimeOfDay = new(8, 30, 0);

    /// <summary>前後の記事カードに出す 1 件分を作る。</summary>
    private static ArticleLink ToLink(Article a) => new() { Title = a.Title, Url = $"/articles/{a.Slug}/" };

    /// <summary>本文の後の「ほかのコラム」に並べる記事の数。</summary>
    private const int MoreArticlesMax = 3;

    /// <summary>「ほかのコラム」に出す 1 件分を作る（題名と公開日）。</summary>
    private static ArticleLink ToMoreLink(Article a) => new()
    {
        Title = a.Title,
        Url = $"/articles/{a.Slug}/",
        DateLabel = a.DateLabel ?? "",
        DateIso = a.DateIso,
    };

    /// <summary>Markdig が本文の末尾に出す脚注のかたまりの開きタグ。</summary>
    private const string FootnotesOpen = "<div class=\"footnotes\">";

    /// <summary>
    /// HTML 化した本文を、本文と脚注のかたまり（<c>div.footnotes</c>）に分ける。
    /// 「ほかのコラム」の案内を、長い脚注の下ではなく本文のすぐ後に置くため。脚注が無ければ後ろは空。
    /// </summary>
    private static (string Main, string Footnotes) SplitFootnotes(string bodyHtml)
    {
        int at = bodyHtml.LastIndexOf(FootnotesOpen, StringComparison.Ordinal);
        return at < 0 ? (bodyHtml, "") : (bodyHtml[..at], bodyHtml[at..]);
    }

    /// <summary>原稿を読み込み、本番では下書きと公開日時前の原稿を外して、公開日時の新しい順に並べて返す。</summary>
    private List<Article> LoadArticles()
    {
        // 原稿の置き場は App.config の ArticlesContentDir（コードと分離した外部ディレクトリ）。
        var dir = _ctx.Config.ArticlesContentDir;

        var articles = new List<Article>();
        if (string.IsNullOrEmpty(dir))
        {
            _ctx.Logger.Warn("ArticlesContentDir が未設定のため、コラムは 0 件として継続します。");
        }
        else if (!Directory.Exists(dir))
        {
            _ctx.Logger.Warn($"記事ディレクトリが見つかりません: {dir}（記事 0 件として継続）");
        }
        else
        {
            // 公開日時の判定はビルド開始時点の 1 回の現在時刻で行い、ページごとに判定がずれないようにする。
            var now = DateTimeOffset.Now;
            int held = 0;
            foreach (var path in Directory.EnumerateFiles(dir, "*.md", SearchOption.TopDirectoryOnly))
            {
                var article = ParseArticle(path);
                if (article is null) continue;

                // 本番では下書きと公開日時前の原稿を出さない（テストでは出す）。
                if (_ctx.Config.IsProductionMode && (article.IsDraft || article.PublishAt > now))
                {
                    held++;
                    continue;
                }
                articles.Add(article);
            }
            if (held > 0)
                _ctx.Logger.Info($"下書き・公開日時前のコラム {held} 本は本番に出しません。");
        }

        // 公開日時（date に書いた時刻まで）の降順、同じ日時は記事の URL の名前（slug）の昇順で並べる。
        articles.Sort((a, b) =>
        {
            int cmp = b.Date.CompareTo(a.Date);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.Slug, b.Slug);
        });
        return articles;
    }

    /// <summary>front-matter をパースし、本文を Markdig で HTML 化して <see cref="Article"/> を返す。
    /// タイトル欠落時は警告して null（スキップ）。</summary>
    private Article? ParseArticle(string path)
    {
        // 改行を LF に正規化してから front-matter（先頭 "---" 〜 次の "---"）を切り出す。
        var raw = File.ReadAllText(path).Replace("\r\n", "\n");
        var slug = Path.GetFileNameWithoutExtension(path);

        var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string body = raw;

        if (raw.StartsWith("---\n", StringComparison.Ordinal))
        {
            int end = raw.IndexOf("\n---", 4, StringComparison.Ordinal);
            if (end >= 0)
            {
                var frontMatter = raw.Substring(4, end - 4);
                // 本文は閉じ "---" の行末（次の改行）以降。
                int bodyStart = raw.IndexOf('\n', end + 1);
                body = bodyStart >= 0 ? raw.Substring(bodyStart + 1) : "";

                foreach (var line in frontMatter.Split('\n'))
                {
                    int colon = line.IndexOf(':');
                    if (colon <= 0) continue;
                    var key = line.Substring(0, colon).Trim();
                    var value = line.Substring(colon + 1).Trim();
                    if (key.Length > 0) meta[key] = value;
                }
            }
        }

        var title = meta.GetValueOrDefault("title", "").Trim();
        if (string.IsNullOrEmpty(title))
        {
            _ctx.Logger.Warn($"記事に title がありません（スキップ）: {Path.GetFileName(path)}");
            return null;
        }
        var description = meta.GetValueOrDefault("description", "").Trim();

        // slug は front-matter 指定があれば優先、無ければファイル名。
        var fmSlug = meta.GetValueOrDefault("slug", "").Trim();
        if (!string.IsNullOrEmpty(fmSlug)) slug = fmSlug;

        // 公開日時。"2026-10-17T08:30:00+09:00" のように時刻・時差つきで書く（日付だけならその日の 0:00）。
        // 時差を省いたときはビルドする PC の時刻（日本時間）として読む。表示の日付も日本時間にそろえる。
        // 未指定／不正は最小値（並びは末尾・公開日時の判定では公開済み扱い）＆ラベル空。
        DateTimeOffset publishAt = DateTimeOffset.MinValue;
        DateTime date = DateTime.MinValue;
        string dateLabel = "";
        string dateIso = "";
        var rawDate = meta.GetValueOrDefault("date", "").Trim();
        if (DateTimeOffset.TryParse(rawDate, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed))
        {
            publishAt = parsed;
            date = parsed.LocalDateTime;
            dateLabel = $"{date.Year}年{date.Month}月{date.Day}日";
            dateIso = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        else if (!string.IsNullOrEmpty(rawDate))
        {
            _ctx.Logger.Warn($"コラムの date を読めません（{rawDate}）: {Path.GetFileName(path)}");
        }

        // 最終更新日。公開後に書き直した記事だけが "updated: 2026-11-08" のように日付だけで持つ。
        // 公開日（date の日付）より後の日付のときだけ表示する。不正なら警告してラベル空。
        // 更新はコラムの公開と同じ朝 8:30（日本時間）に出すものとして、時刻はその日の 8:30 とみなす（UpdatedTimeOfDay）。
        // 一覧の並びに使う日時（lastActiveAt）は、表示する最終更新日があればその日の 8:30、無ければ公開日時。
        string updatedLabel = "";
        string updatedIso = "";
        DateTime lastActiveAt = date;
        var rawUpdated = meta.GetValueOrDefault("updated", "").Trim();
        if (DateTime.TryParseExact(rawUpdated, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var updated))
        {
            if (updated.Date > date.Date)
            {
                updatedLabel = $"{updated.Year}年{updated.Month}月{updated.Day}日";
                updatedIso = updated.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                lastActiveAt = updated.Date + UpdatedTimeOfDay;
            }
        }
        else if (!string.IsNullOrEmpty(rawUpdated))
        {
            _ctx.Logger.Warn($"コラムの updated を読めません（{rawUpdated}）: {Path.GetFileName(path)}");
        }

        // 下書き。"draft: true" のときだけ下書き扱い（本番に出さない）。
        var isDraft = string.Equals(meta.GetValueOrDefault("draft", "").Trim(), "true", StringComparison.OrdinalIgnoreCase);

        // タグ（カンマ区切り）。
        var tags = meta.GetValueOrDefault("tags", "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var bodyHtml = OpenLinksInNewTab(WrapPhotos(FormatFootnoteRefs(Markdown.ToHtml(SeparateAdjacentFootnoteRefs(body), MarkdownPipeline))));

        // 素材のフォルダは原稿のファイル名に合わせる（front-matter で slug を変えても、置き場は原稿の隣のまま）。
        var assetDir = Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path));

        return new Article(slug, title, description, date, dateLabel, dateIso, updatedLabel, updatedIso, lastActiveAt, tags, bodyHtml, isDraft, publishAt, assetDir);
    }

    /// <summary>
    /// 続けて並んだ脚注の参照（<c>[^a][^b]</c>）の間に空の HTML コメントを挟む。Markdig は、既に使った脚注の参照の直後に
    /// 別の参照が続くと、前の参照を黙って落とす。挟んだコメントは <see cref="FormatFootnoteRefs"/> で取り除く。
    /// </summary>
    private static string SeparateAdjacentFootnoteRefs(string markdown)
        => AdjacentFootnoteRefRegex.Replace(markdown, "$1" + FootnoteRefSeparator);

    /// <summary>
    /// 本文の脚注の参照を「[1]」の形にする。Markdig の <c>&lt;a class="footnote-ref"&gt;&lt;sup&gt;1&lt;/sup&gt;&lt;/a&gt;</c> を
    /// <c>&lt;sup class="fn-ref"&gt;[&lt;a class="footnote-ref"&gt;1&lt;/a&gt;]&lt;/sup&gt;</c> にし、リンクは括弧の中の番号だけにする。
    /// 脚注の側の番号の括弧は CSS（<c>.article-body .footnotes</c>）で付ける。
    /// </summary>
    private static string FormatFootnoteRefs(string html)
        => FootnoteRefRegex.Replace(html.Replace(FootnoteRefSeparator, ""), "<sup class=\"fn-ref\">[<a$1>$2</a>]</sup>");

    /// <summary>
    /// 本文の写真を、枠つきで小さめに置く形（<c>figure.photo</c>）にする。原稿で 1 行に単独で書いた
    /// <c>![説明](写真.jpg "キャプション"){.photo}</c> を Markdig は <c>&lt;p&gt;&lt;img class="photo" …&gt;&lt;/p&gt;</c> にするので、それを
    /// <c>&lt;figure class="photo"&gt;&lt;a class="photo-link" href="写真"&gt;&lt;img …&gt;&lt;/a&gt;&lt;figcaption&gt;キャプション&lt;/figcaption&gt;&lt;/figure&gt;</c> に組み替える。
    /// キャプション（画像の title）は省ける。<c>{.photo}</c> の無い画像（図など）には手を入れない。
    /// class 名と組みは precure.news の写真と同じで、見た目は site.css の <c>figure.photo</c>、クリックでの拡大は photo-modal.js が受け持つ。
    /// </summary>
    private static string WrapPhotos(string html)
        => PhotoParagraphRegex.Replace(html, m =>
        {
            var attrs = m.Groups[1].Value;
            // class が photo だけの画像を写真として扱う（Markdig は {.photo} を class="photo" で出す）。
            if (ImgAttr(attrs, "class") != "photo") return m.Value;
            var src = ImgAttr(attrs, "src");
            if (src == "") return m.Value;
            // 値は Markdig が HTML の属性として逃がし済みなので、そのまま属性と本文に置ける。
            var alt = ImgAttr(attrs, "alt");
            var caption = ImgAttr(attrs, "title");
            var figcaption = caption != "" ? $"<figcaption>{caption}</figcaption>" : "";
            return $"{PhotoFigureOpen}><a class=\"photo-link\" href=\"{src}\"><img src=\"{src}\" alt=\"{alt}\" loading=\"lazy\" decoding=\"async\"></a>{figcaption}</figure>";
        });

    /// <summary>
    /// 本文のリンクを別のタブで開くようにする。外のサイトへのリンク（<c>http://</c>・<c>https://</c>）にも、サイトの中へのリンク
    /// （<c>/</c> で始まるもの）にも、<c>target="_blank" rel="noopener"</c> を足す。原稿（Markdown のリンクと、表などに書いた生の HTML の
    /// リンク）は書き換えず、組んだ後の HTML に付ける。次のリンクには手を入れない：
    /// 脚注の参照と戻り（<c>#</c> で始まるページの中の移動）、写真の拡大のリンク（<c>photo-link</c>。photo-modal.js が受け持つ）、
    /// 原稿で <c>target</c> を書いてあるリンク。
    /// </summary>
    private static string OpenLinksInNewTab(string html)
        => AnchorOpenTagRegex.Replace(html, m =>
        {
            var attrs = m.Groups[1].Value;
            if (AnchorTargetRegex.IsMatch(attrs) || attrs.Contains("class=\"photo-link\"", StringComparison.Ordinal)) return m.Value;
            var href = ImgAttr(attrs, "href");
            bool external = href.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || href.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            if (!external && !href.StartsWith('/')) return m.Value;
            // 原稿で rel を書いてあるリンクは、rel をそのままにして target だけ足す。
            var added = AnchorRelRegex.IsMatch(attrs) ? " target=\"_blank\"" : " target=\"_blank\" rel=\"noopener\"";
            return $"<a{attrs}{added}>";
        });

    /// <summary>a 要素の開きタグ（属性つき）。</summary>
    private static readonly System.Text.RegularExpressions.Regex AnchorOpenTagRegex =
        new(@"<a(\s[^>]*?)\s*>", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex AnchorTargetRegex =
        new(@"(?:^|\s)target=", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex AnchorRelRegex =
        new(@"(?:^|\s)rel=", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>img 要素の属性の並びから、名前の合う属性の値（逃がし済みのまま）を取り出す。無ければ空。</summary>
    private static string ImgAttr(string attrs, string name)
    {
        var m = System.Text.RegularExpressions.Regex.Match(attrs, $@"(?:^|\s){name}=""([^""]*)""");
        return m.Success ? m.Groups[1].Value : "";
    }

    /// <summary>写真の figure の開きタグの頭。本文に写真があるかの判定（<see cref="ArticleContentModel.HasPhoto"/>）にも使う。</summary>
    private const string PhotoFigureOpen = "<figure class=\"photo\"";
    private static readonly System.Text.RegularExpressions.Regex PhotoParagraphRegex =
        new(@"<p><img\s([^>]*?)\s*/?></p>", System.Text.RegularExpressions.RegexOptions.Compiled);

    private const string FootnoteRefSeparator = "<!---->";
    private static readonly System.Text.RegularExpressions.Regex AdjacentFootnoteRefRegex =
        new(@"(\[\^[^\]\s]+\])(?=\[\^)", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex FootnoteRefRegex =
        new(@"<a( [^>]*class=""footnote-ref""[^>]*)><sup>([^<]*)</sup></a>", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>原稿 1 本。<paramref name="IsDraft"/> と <paramref name="PublishAt"/> は本番に出すかどうかの判定に使う。
    /// <paramref name="DateIso"/> は time 要素の datetime 属性に入れる "yyyy-MM-dd"（日付が無ければ空）。
    /// <paramref name="UpdatedLabel"/>・<paramref name="UpdatedIso"/> は最終更新日（公開日より後に書き直したときだけ。無ければ空）。
    /// <paramref name="LastActiveAt"/> は一覧の並びに使う日時（最終更新日があればその日の 0:00、無ければ公開日時）。
    /// <paramref name="AssetDir"/> は図などの素材を置くフォルダ（原稿と同じ名前。無くてもよい）。</summary>
    private sealed record Article(
        string Slug, string Title, string Description,
        DateTime Date, string DateLabel, string DateIso, string UpdatedLabel, string UpdatedIso, DateTime LastActiveAt,
        IReadOnlyList<string> Tags, string BodyHtml,
        bool IsDraft, DateTimeOffset PublishAt, string AssetDir);

    // ── テンプレに渡すモデル ──

    /// <summary>記事詳細テンプレ（article-detail.sbn）に渡すモデル。</summary>
    private sealed class ArticleContentModel
    {
        public string Title { get; set; } = "";
        public string DateLabel { get; set; } = "";
        /// <summary>time 要素の datetime 属性（"yyyy-MM-dd"、日付が無ければ空）。</summary>
        public string DateIso { get; set; } = "";
        /// <summary>最終更新日の表示（「2026年11月8日」）。公開後に書き直していなければ空。</summary>
        public string UpdatedLabel { get; set; } = "";
        /// <summary>最終更新日の time 要素の datetime 属性（"yyyy-MM-dd"、無ければ空）。</summary>
        public string UpdatedIso { get; set; } = "";
        public IReadOnlyList<string> Tags { get; set; } = Array.Empty<string>();
        /// <summary>Markdig で HTML 化済みの本文（脚注のかたまりを除く）。テンプレ側でそのまま（raw）出力する。</summary>
        public string BodyHtml { get; set; } = "";
        /// <summary>本文の末尾の脚注のかたまり（<c>div.footnotes</c>）。脚注の無い記事では空。</summary>
        public string FootnotesHtml { get; set; } = "";
        /// <summary>本文のすぐ後に並べる、ほかのコラム（公開日時の新しい順）。ほかに記事が無ければ空。</summary>
        public IReadOnlyList<ArticleLink> MoreArticles { get; set; } = Array.Empty<ArticleLink>();
        /// <summary>本文に X の埋め込み（blockquote.twitter-tweet）があるか。あれば X の読み込みスクリプトを置く。</summary>
        public bool HasTweet { get; set; }
        /// <summary>本文に写真（figure.photo）があるか。あれば、クリックで拡大する photo-modal.js を置く。</summary>
        public bool HasPhoto { get; set; }
        /// <summary>1 つ古い記事（「← 前の記事」）。最も古い記事では null。</summary>
        public ArticleLink? Prev { get; set; }
        /// <summary>1 つ新しい記事（「次の記事 →」）。最新の記事では null。</summary>
        public ArticleLink? Next { get; set; }
    }

    /// <summary>前後の記事カードと「ほかのコラム」の 1 件分。</summary>
    private sealed class ArticleLink
    {
        public string Title { get; set; } = "";
        public string Url { get; set; } = "";
        /// <summary>公開日の表示（「ほかのコラム」だけで使う。前後の記事カードでは空）。</summary>
        public string DateLabel { get; set; } = "";
        /// <summary>公開日の time 要素の datetime 属性（"yyyy-MM-dd"、無ければ空）。</summary>
        public string DateIso { get; set; } = "";
    }

    /// <summary>
    /// まだ公開されていない原稿に付ける一覧の印の文言。公開済みなら空。
    /// 下書き・公開日時前の原稿が一覧に並ぶのはテストビルドだけなので、本番の一覧には出ない。
    /// </summary>
    private static string UnpublishedLabelOf(Article a, DateTimeOffset now)
    {
        if (a.IsDraft) return "未公開（下書き）";
        if (a.PublishAt == DateTimeOffset.MinValue) return "未公開（日付なし）";
        if (a.PublishAt > now)
        {
            var d = a.PublishAt.LocalDateTime;
            return $"未公開（{d.Month}月{d.Day}日 {d:H:mm} 公開）";
        }
        return "";
    }

    /// <summary>一覧テンプレ（articles-index.sbn）に渡すモデル。</summary>
    private sealed class ArticlesIndexModel
    {
        public IReadOnlyList<ArticleSummary> Articles { get; set; } = Array.Empty<ArticleSummary>();
    }

    /// <summary>一覧の 1 件分。</summary>
    private sealed class ArticleSummary
    {
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string Url { get; set; } = "";
        public string DateLabel { get; set; } = "";
        /// <summary>time 要素の datetime 属性（"yyyy-MM-dd"、日付が無ければ空）。</summary>
        public string DateIso { get; set; } = "";
        /// <summary>最終更新日の表示（「2026年11月8日」）。公開後に書き直していなければ空。</summary>
        public string UpdatedLabel { get; set; } = "";
        /// <summary>最終更新日の time 要素の datetime 属性（"yyyy-MM-dd"、無ければ空）。</summary>
        public string UpdatedIso { get; set; } = "";
        public IReadOnlyList<string> Tags { get; set; } = Array.Empty<string>();
        /// <summary>未公開の原稿に付ける印の文言（テストビルドの一覧だけ。公開済みなら空）。</summary>
        public string UnpublishedLabel { get; set; } = "";
    }
}

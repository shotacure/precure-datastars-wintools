using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PrecureDataStars.Data.Models;
using PrecureDataStars.SiteBuilder.Utilities;
using SkiaSharp;

namespace PrecureDataStars.SiteBuilder.Rendering;

/// <summary>
/// OGP カード画像（1200×630 PNG）をビルド時にラスタライズするレンダラ。
/// SNS へリンクを貼ったときに表示される大カード（<c>twitter:card = summary_large_image</c>）の実体。
///
/// <para>
/// 意匠はサイト本体の視覚システムをそのまま持ち込む。サイトは見出しの下へ引いた太いピンクの罫
/// （<c>h1 { border-bottom: 3px solid --accent-pink }</c>）で紙面を締め、数は「大きいピンクの数字＋
/// 小さい単位」で見せ、ブランド書体 Kiwi Maru はヘッダ・フッタのワードマークにだけ使う——という
/// 規律で出来ている。カードもこれに従う：
/// </para>
/// <list type="bullet">
///   <item><description>地はホームのヒーローと同じ淡ピンク→クリームのグラデーション。
///     カードはページ本文ではなく「ページの顔」なので、通常ページの白地ではなくヒーローの地を採る。</description></item>
///   <item><description>見出しは本文書体（Noto Sans JP）の Bold。下に太いピンクの罫を引いて締める。</description></item>
///   <item><description>数は大きいピンクの数字と小さい単位の組。枠線で囲んだピルにはしない。</description></item>
///   <item><description>Kiwi Maru はカード下部のサイト名にのみ使う（＝ワードマーク運用）。</description></item>
/// </list>
///
/// <para>
/// 組み方は入力に応じて 2 通り。<see cref="OgCardSpec.IsDense"/> が false なら
/// 「パンくず → 見出し → 説明文」の標準レイアウト、true なら識別子・数・帯グラフ・事実行を積む
/// 高密度レイアウトになる。高密度側はエピソードのように「このサイトにしか無い情報」を
/// カード 1 枚で見せるためのもので、尺構成の帯グラフはサイト本体のフォーマット表と同じ配色・同じ比率で描く。
/// </para>
/// <para>
/// 書体はブラウザ側と同じ Noto Sans JP / Kiwi Maru を使うが、ラスタライズには実ファイルが要るため
/// <c>Fonts/</c> に同梱した TTF を読む（Google Fonts の CDN はビルド時には使えない）。
/// </para>
/// <para>
/// スレッド安全性：<see cref="SKTypeface"/> は読み取り専用に共有してよいのでインスタンス生成時に
/// 1 度だけ読み込み、描画のたびに使い回す。<see cref="SKFont"/> / <see cref="SKPaint"/> /
/// <see cref="SKSurface"/> はスレッド安全ではないため <see cref="Render"/> の呼び出しごとに作って捨てる。
/// これにより PageRenderer の並列レンダリングフェーズからそのまま呼べる。
/// </para>
/// </summary>
public sealed partial class OgCardRenderer : IDisposable
{
    // ──────── カードの寸法 ────────

    /// <summary>OGP 推奨サイズ。X / Facebook / LINE が大カードとして扱う 1.91:1 の実寸。</summary>
    public const int CardWidth = 1200;
    public const int CardHeight = 630;

    /// <summary>
    /// カードの描き方の版。作り置きの鍵（<see cref="CacheKey"/>）に入れる。描画コードの変更は
    /// <see cref="OgRenderSourceStamp"/>（ビルド時に描画コード一式から求めるハッシュ）が自動で鍵に反映するので、
    /// 普段は上げなくてよい。コード以外の理由（同梱書体の差し替えなど）で全カードを描き直したいときに 1 上げる。
    /// </summary>
    public const int CardRenderVersion = 1;

    /// <summary>左端の色帯の幅。種別ごとの色（<see cref="OgCardSpec.BandColorHex"/>）で塗る。</summary>
    private const float BandWidth = 20f;

    /// <summary>左の内側余白（色帯の外側）と右の内側余白。縮小表示でも文字が欠けない程度に取りつつ、面積を使い切る。</summary>
    private const float PaddingLeft = BandWidth + 48f;
    private const float PaddingRight = 48f;

    /// <summary>
    /// X はカード画像の左下に、リンク先のドメイン名などを重ねて表示する。そこに文字を置くと読めなくなるので、
    /// 左下のこの範囲（幅 × 高さ）には何も描かない。サイト名と注記は右下に寄せる。
    /// </summary>
    private const float CaptionSafeWidth = 340f;
    private const float CaptionSafeHeight = 80f;

    /// <summary>本文が使える下端。これより下は右下のサイト名・注記と、左下の空けておく範囲。</summary>
    private const float FooterLineY = CardHeight - CaptionSafeHeight - 20f;

    /// <summary>右下のサイト名のベースラインと、その上に添える注記（基準点など）のベースライン。</summary>
    private const float FooterTextBaseline = CardHeight - 40f;
    private const float FooterNoteBaseline = CardHeight - 76f;

    // ──────── 配色（サイトの CSS 変数と対応させる） ────────

    /// <summary>
    /// 地色（<see cref="OgCardTheme.Background"/>）。既定はサイトの <c>.hero.hero-gradient</c>（180deg 淡ピンク→クリーム）と同値。
    /// カードはページ本文ではなく「ページの顔」なので、通常ページの白地ではなくヒーローの地を使う。
    /// 色の位置は <see cref="BackgroundStops"/> の 3 点。
    /// </summary>
    private readonly SKColor[] BackgroundColors;
    private static readonly float[] BackgroundStops = { 0f, 0.45f, 1f };
    /// <summary>アクセント（<see cref="OgCardTheme.Accent"/>。既定は --accent-pink）。見出し下の罫と数字に使う。</summary>
    private readonly SKColor AccentPink;
    /// <summary>本文色（--fg）。</summary>
    private static readonly SKColor Foreground = SKColor.Parse("#1a1a1a");
    /// <summary>ヒーロー見出しの色（<see cref="OgCardTheme.HeroTitle"/>。既定はサイトの <c>.hero.hero-gradient h1</c>）。</summary>
    private readonly SKColor HeroTitleColor;
    /// <summary>ヒーローのタグラインの色（<see cref="OgCardTheme.HeroLead"/>。既定はサイトの <c>.hero.hero-gradient .lead</c>）。</summary>
    private readonly SKColor HeroLeadColor;
    /// <summary>補助色（--muted）。</summary>
    private static readonly SKColor Muted = SKColor.Parse("#666666");
    /// <summary>罫線（<see cref="OgCardTheme.Hairline"/>）。フッタの区切りと帯グラフの外枠に使う。地に馴染む薄色。</summary>
    private readonly SKColor Hairline;
    /// <summary>帯グラフ区画の仕切り。隣り合う淡色を分離する。</summary>
    private static readonly SKColor BarDivider = SKColor.Parse("#ffffff");
    /// <summary>ハッチ（CM 枠）の斜線色。</summary>
    private static readonly SKColor HatchLine = SKColor.Parse("#c9c9d2");
    /// <summary>帯グラフ区画内のラベル色。</summary>
    private static readonly SKColor BarLabel = SKColor.Parse("#33333a");
    /// <summary>色指定が解決できなかった区画のフォールバック色（サイトの fmt-p-misc 相当）。</summary>
    private static readonly SKColor BarFallback = SKColor.Parse("#d7d7de");

    // ──────── 組版パラメータ ────────

    // 字の大きさは組み方によらず同じ大きさから始める（空きがあっても大きくしない。カードごとに字の大きさが
    // まちまちにならないように）。候補の先頭が標準の大きさで、入り切らないときだけ、長体（見出し）のあとで小さい候補へ下げる。

    /// <summary>見出しのサイズ候補（標準・高密度・疎・プロフィールの組みで共通）。先頭が標準の大きさ。</summary>
    private static readonly float[] TitleSizeCandidates = { 64f, 58f, 52f, 46f };

    /// <summary>高密度レイアウトの見出しサイズ候補（標準と同じ）。</summary>
    private static readonly float[] DenseTitleSizeCandidates = TitleSizeCandidates;

    /// <summary>疎なカード（作品・映画・歌など）の見出しサイズ候補（標準と同じ）。</summary>
    private static readonly float[] SparseTitleSizeCandidates = TitleSizeCandidates;

    /// <summary>ヒーロー調（ホーム）の見出し（ワードマーク）のサイズ候補。ホームだけはワードマークそのものなので大きく組む。</summary>
    private static readonly float[] HeroTitleSizeCandidates = { 76f, 66f, 58f, 50f };

    /// <summary>疎なカードの事実行の拡大率の候補。等倍が標準で、入り切らないときだけ下げる。</summary>
    private static readonly float[] SparseFactScaleCandidates = { 1f, 0.9f, 0.8f, 0.7f, 0.6f };

    /// <summary>文章として組む流し込み（<see cref="OgCardSpec.InlineFactsProse"/>）が最低限ほしい行数。</summary>
    private const int ProseMinLines = 3;

    /// <summary>文章として組む流し込み（<see cref="OgCardSpec.InlineFactsProse"/>）の拡大率の上限。</summary>
    private const float ProseMaxFactScale = 1f;

    /// <summary>見出しの最大行数（標準 / 高密度）。これを超える分は末尾を省略記号で切り詰める。</summary>
    private const int TitleMaxLines = 2;
    private const int DenseTitleMaxLines = 2;

    /// <summary>そのカードの見出しの最大行数（<see cref="OgCardSpec.TitleMaxLines"/>。0 なら <see cref="DenseTitleMaxLines"/>）。</summary>
    private static int TitleMaxLinesFor(OgCardSpec spec) => spec.TitleMaxLines > 0 ? spec.TitleMaxLines : DenseTitleMaxLines;

    /// <summary><see cref="OgCardSpec.EpisodeTitleRubyHtml"/> の字の大きさ（1 行に収まらなければ長体・コンデンス版で詰める）。</summary>
    private const float EpisodeTitleFontSize = 52f;

    /// <summary>
    /// <see cref="OgCardSpec.EpisodeTitleRubyHtml"/> を、エピソードのカードの見出しと同じ組み方（本編テロップの書体・ルビ・作品の書体の表の装飾）で
    /// 左寄せに描き、下端 Y を返す。<see cref="OgCardSpec.EpisodeTitleRubyProfile"/> があれば <see cref="DrawDecoratedTitle"/> で 1 行に描き、
    /// 無ければ白い字に黒フチと影で、改行は空きとして扱い、まず 1 行に収まるよう詰める（詰め切れなければ 2 行）。空なら <paramref name="y"/> を返す。
    /// </summary>
    private float DrawEpisodeTitle(SKCanvas canvas, SKPaint paint, OgCardSpec spec, float y, float contentWidth)
    {
        if (string.IsNullOrWhiteSpace(spec.EpisodeTitleRubyHtml)) return y;
        // 組み方があれば、エピソードのカードの見出しと同じ描き方（作品の書体の表の装飾。無ければ白い字に黒フチと影）で 1 行に描く
        if (spec.EpisodeTitleRubyProfile is { } profile)
            return DrawDecoratedTitle(canvas, spec.EpisodeTitleRubyHtml, spec.EpisodeTitleFontFamily, profile, y + 14f, contentWidth, EpisodeTitleFontSize);
        var units = ParseRubyUnits(spec.EpisodeTitleRubyHtml);
        while (units.Count > 0 && units[0].IsGap) units.RemoveAt(0);
        while (units.Count > 0 && units[^1].IsGap) units.RemoveAt(units.Count - 1);
        if (units.Count == 0) return y;

        var typeface = ResolveTypeface(spec.EpisodeTitleFontFamily, _boldTypeface, out _);
        SKTypeface fittedTypeface;
        float scaleX;
        using (var baseFont = new SKFont(typeface, EpisodeTitleFontSize))
        using (var rubyFont = new SKFont(_bodyTypeface, EpisodeTitleFontSize * RubySizeRatio))
        {
            CondenseToFit(baseFont, () =>
            {
                rubyFont.ScaleX = baseFont.ScaleX;
                return WrapRubyUnits(units, baseFont, rubyFont, paint, contentWidth, 2).Count <= 1;
            });
            fittedTypeface = baseFont.Typeface ?? typeface;
            scaleX = baseFont.ScaleX;
        }
        // DrawRubyTitle は振り仮名の高さを上に空けて組むので、振り仮名の無い話はその分だけ上へ寄せる（補助行との間が空きすぎないように）。
        bool hasRuby = units.Any(u => u.Ruby.Length > 0);
        float rubyLead = EpisodeTitleFontSize * RubySizeRatio * RubyLeadingRatio;
        float top = y + 6f - (hasRuby ? 0f : rubyLead);
        return DrawRubyTitle(canvas, paint, units, PaddingLeft, top, contentWidth, new[] { EpisodeTitleFontSize }, 2, fittedTypeface, scaleX,
            telop: true, rubyProfile: spec.EpisodeTitleRubyProfile);
    }

    /// <summary>前置きの字の大きさ（<see cref="OgCardSpec.KickerFontSize"/>。0 なら 31px）。</summary>
    private static float KickerFontSizeFor(OgCardSpec spec) => spec.KickerFontSize > 0f ? spec.KickerFontSize : 31f;

    /// <summary>流し込みの事実行の値の書体（<see cref="OgCardSpec.InlineFactsFontFamily"/>。空・見つからなければ本文の書体）。</summary>
    private SKTypeface InlineFactsTypeface(OgCardSpec spec) => ResolveTypeface(spec.InlineFactsFontFamily, _bodyTypeface, out _);

    /// <summary>流し込みの事実行の値の平体の率（<see cref="OgCardSpec.InlineFactsVerticalScale"/>。0 なら 1）。</summary>
    private static float InlineFactsVerticalScaleFor(OgCardSpec spec) => spec.InlineFactsVerticalScale > 0f ? spec.InlineFactsVerticalScale : 1f;

    /// <summary>行送り倍率（日本語の詰まりを避けるための基準）。</summary>
    private const float TitleLineHeightRatio = 1.28f;

    /// <summary>
    /// 見出し下のピンク罫。サイトの <c>h1</c> は 3px だが、あちらは本文 16px 基準・幅 960px の紙面。
    /// カードは 1200×630 を縮小表示されるので、同じ比率感が出るよう太めに引く。
    /// </summary>
    private const float TitleRuleHeight = 5f;
    private const float TitleRuleGap = 18f;

    /// <summary>本文ブロックがフッタ罫線に食い込まないよう確保する最小の間隔。</summary>
    private const float FooterClearance = 24f;

    /// <summary>帯グラフの高さ、区画の最小幅、区画内ラベルを出す最小幅。</summary>
    private const float BarHeight = 44f;
    private const float BarMinSegmentWidth = 5f;
    private const float BarLabelMinWidth = 62f;

    /// <summary>
    /// 見出しが 2 行に伸びて余白が痩せたときに帯グラフを縮められる下限。
    /// これを割り込む場合は尺の凡例を落として帯そのものを優先する。
    /// </summary>
    private const float BarMinHeight = 32f;

    /// <summary>帯グラフの下に置く尺凡例が占める高さ。</summary>
    private const float BarCaptionHeight = 30f;

    /// <summary>識別子（第N話など）の文字サイズ。</summary>
    private const float HeadlineFontSize = 42f;

    /// <summary>
    /// 数の組（大きい数字＋小さい単位＋小さいラベル）の各サイズ。
    /// サイトの <c>.music-category-stats</c> と同じ「数を主役にして単位を添える」語彙に揃える。
    /// </summary>
    private const float StatValueFontSize = 48f;
    private const float StatUnitFontSize = 26f;
    private const float StatLabelFontSize = 24f;
    private const float StatGap = 38f;

    /// <summary>1 つの札の中で、数と単位の組が 2 つ以上続くときの組の間（「24作 1109話」の「作」と「1109」の間）。</summary>
    private const float StatPairGap = 12f;

    /// <summary>数の組が 1 行に収まらないときの行送り。</summary>
    private const float StatLineHeight = 64f;

    /// <summary>数のほかに見せるものが無いカードの数の字の拡大率（ほかのカードと同じ等倍）。</summary>
    private const float StatsOnlyScale = 1f;

    /// <summary>ヒーロー調（ホーム）の数の拡大率。意味ごとに分けた 3 行が下端に収まる範囲で大きく組む。</summary>
    private const float HeroStatsScale = 1.35f;

    /// <summary>ファクト行の文字サイズ・行送り・最大行数。超過分は末尾から捨てる。</summary>
    private const float FactFontSize = 27f;
    private const float FactLineHeight = 38f;
    private const int FactMaxLines = 3;

    /// <summary>1 行 1 項目で積むファクトの続き行を、値の左端からさらに落とす量。</summary>
    private const float StackedContinuationIndent = 26f;

    /// <summary>
    /// 標準レイアウトの説明文の文字サイズと行送り。
    /// フッタまでの余白に何行入るかを実測して折り返すため、行送りは固定値で持つ。
    /// </summary>
    private const float DescriptionFontSize = 34f;

    /// <summary>数だけのカード（索引・統計）に添えるリード文の字の大きさ（候補の先頭が標準）。</summary>
    private const float NumbersOnlyLeadFontSize = 34f;
    private static readonly float[] NumbersOnlyLeadSizeCandidates = { 34f, 30f, 28f };
    private const float DescriptionLineHeight = 52f;

    /// <summary>
    /// ラベル＋値を 1 行に流すファクトの項目間隔と最大行数。
    /// 役職と担当者の対を 4 組ほど横に並べるため、対の内側（ラベル→値）より
    /// 対と対のあいだを明確に広く取らないと 1 本の長い文字列に見えてしまう。
    /// </summary>
    private const float InlineFactGap = 44f;
    private const int InlineFactMaxLines = 2;

    /// <summary>
    /// 行頭に置いてはいけない文字（行頭禁則）。折り返し位置がこれらに当たった場合、
    /// 1 文字ぶん前の行へ送り込んで自然な組版にする。
    /// </summary>
    private const string LineStartForbidden = "。、．，）」』】〕〉》”’!?！？：；・ー…‥ぁぃぅぇぉっゃゅょゎァィゥェォッャュョヮヵヶ";

    /// <summary>
    /// 数の表記を「数字」と「単位」に割るための判定。先頭が数字（桁区切りのカンマ可）で始まり、
    /// そのあとに数字が現れないものだけを分割する。<c>28:45</c>（尺）や <c>MJCD-23079</c>（品番）は
    /// 数の大小を語る値ではないため分割せず、そのまま 1 語として扱う。
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex CountValueRegex =
        new(@"^([0-9][0-9,]*)([^0-9]*)$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// 数と単位の組が空白をはさんで 2 つ以上続く値（トップの「24作 1109話」）。組ごとに、数を大きく・単位を小さく描く。
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex CountPairsValueRegex =
        new(@"^([0-9][0-9,]*[^0-9\s]+)(\s+[0-9][0-9,]*[^0-9\s]+)+$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>札の値を、描く組（数と単位）に分ける。数で始まらない値（品番・尺など）は 1 語のまま。</summary>
    private static List<(string Number, string Unit)> SplitCountValue(string value)
    {
        if (CountPairsValueRegex.IsMatch(value))
            return value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => CountValueRegex.Match(part))
                .Select(m => (m.Groups[1].Value, m.Groups[2].Value))
                .ToList();
        var match = CountValueRegex.Match(value);
        return new List<(string, string)> { match.Success ? (match.Groups[1].Value, match.Groups[2].Value) : (value, "") };
    }

    /// <summary>注意書き系のページの本文の書体（石井ゴシックなど）。機械的な斜体で組む。無ければ本文の書体。</summary>
    private readonly SKTypeface _noticeTypeface;

    /// <summary>機械的な斜体の傾き（<see cref="SKFont.SkewX"/>。負で右に倒れる）。設定の角度（度）から正接で求める。</summary>
    private readonly float _obliqueSkew;

    /// <summary>ブランド書体（Kiwi Maru）。カード下部のワードマークにのみ使う。</summary>
    private readonly SKTypeface _brandTypeface;
    /// <summary>本文書体（Noto Sans JP Regular）。</summary>
    private readonly SKTypeface _bodyTypeface;
    /// <summary>見出し書体（Noto Sans JP Bold）。サイトの h1・h2 と同じ太さ。設定で商用書体に差し替えられる。</summary>
    private readonly SKTypeface _boldTypeface;
    /// <summary>左上の前置き（所属の作品名・種別）の書体。既定は見出しと同じ。</summary>
    private readonly SKTypeface _emphasisTypeface;
    /// <summary>事実行の頭のラベル（役職名など）の書体。既定は前置きと同じ。</summary>
    private readonly SKTypeface _labelTypeface;
    /// <summary>大きいピンクの数字の書体（既定は見出しと同じ）。</summary>
    private readonly SKTypeface _numberTypeface;
    /// <summary>右上の透かしの書体（既定は見出しと同じ）。</summary>
    private readonly SKTypeface _watermarkTypeface;
    /// <summary>書体ごとの組版器（HarfBuzz）。キーは SKTypeface のネイティブハンドル。</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr, OgTextShaper> _shapers = new();
    /// <summary>書体名（<see cref="OgCardSpec.TitleFontFamily"/>）→ インストール済み書体。見つからなければ null を控える。</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SKTypeface?> _familyTypefaces = new(StringComparer.Ordinal);
    private readonly object _familyLock = new();
    /// <summary>読み込んだ書体のうち Dispose すべきもの（同じ書体を複数の用途で共有するため重複を持たない）。</summary>
    private readonly List<SKTypeface> _ownedTypefaces = new();

    /// <summary>
    /// 書体（ハンドル）→ そのコンデンス版を広い順に並べたもの。見出しが 1 行に収まらないとき、長体の代わりに差し替える。
    /// 今は見出し書体（<see cref="_boldTypeface"/>）にだけ持たせる。
    /// </summary>
    private readonly Dictionary<IntPtr, IReadOnlyList<SKTypeface>> _condensedByHandle = new();

    /// <summary>ワードマークにブランド書体で描けない文字があった場合の記録（重複報告の抑止）。</summary>
    private readonly HashSet<string> _missingGlyphReported = new();
    private readonly object _missingGlyphLock = new();

    /// <summary>カード下部に固定で出すサイト名。</summary>
    private readonly string _brandLabel;

    /// <summary>配色（<see cref="OgCardTheme"/>）。作り置きの鍵にも含める。</summary>
    private readonly OgCardTheme _theme;

    /// <summary>
    /// 設定で指定された書体の印（ファイル名と斜体の角度）。作り置きの鍵に入れる。書体はファイルの中身ではなく
    /// 名前で見るので、同じ名前のファイルを差し替えても描き直さない（描き直したいときは <c>--refresh-og</c>）。
    /// </summary>
    private readonly string _fontIdentity;

    /// <summary>本文書体に適用するウェイト（サイトの本文と同じ Regular）。</summary>
    private const int BodyFontWeight = 400;

    /// <summary>見出し書体に適用するウェイト（サイトの h1・h2 と同じ Bold）。</summary>
    private const int HeadingFontWeight = 700;

    /// <summary>配色の 1 色（<c>"#rrggbb"</c>）を読む。欠けているか読めなければ、項目名を添えて止める。</summary>
    private static SKColor ParseThemeColor(string? value, string name)
        => SKColor.TryParse(value ?? "", out var c)
            ? c
            : throw new ArgumentException($"配色の {name} の色を読めませんでした: \"{value}\"", "theme");

    /// <summary>
    /// 書体を読み込んでレンダラを構築する。設定（<paramref name="fonts"/>）で指定された書体はそのファイルを、
    /// 空のものは同梱フォントを使う。
    /// </summary>
    /// <param name="brandLabel">カード下部に出すサイト名（可視ブランド表記）。</param>
    /// <param name="fonts">見出し・本文・数字・透かしの書体ファイル。</param>
    /// <param name="theme">配色。null なら precure.tv の配色（<see cref="OgCardTheme.Default"/>）。</param>
    /// <exception cref="FileNotFoundException">フォントが見つからない場合。</exception>
    /// <exception cref="ArgumentException">配色の色が欠けているか読めない場合、地色が 3 色でない場合。</exception>
    public OgCardRenderer(string brandLabel, OgCardFontPaths fonts, OgCardTheme? theme = null)
    {
        _brandLabel = brandLabel;
        _theme = theme ?? OgCardTheme.Default;
        if (_theme.Background is null || _theme.Background.Count != BackgroundStops.Length)
            throw new ArgumentException($"配色の地色（background）は {BackgroundStops.Length} 色で指定してください。", nameof(theme));
        BackgroundColors = _theme.Background.Select(c => ParseThemeColor(c, "background")).ToArray();
        AccentPink = ParseThemeColor(_theme.Accent, "accent");
        HeroTitleColor = ParseThemeColor(_theme.HeroTitle, "heroTitle");
        HeroLeadColor = ParseThemeColor(_theme.HeroLead, "heroLead");
        Hairline = ParseThemeColor(_theme.Hairline, "hairline");
        _headingFontFile = Path.GetFileName(fonts.Title);
        _fontIdentity = string.Join('|',
            Path.GetFileName(fonts.Title), Path.GetFileName(fonts.Body), Path.GetFileName(fonts.Emphasis),
            Path.GetFileName(fonts.Number), Path.GetFileName(fonts.Watermark), Path.GetFileName(fonts.Notice),
            string.Join(';', fonts.TitleCondensedPaths.Select(Path.GetFileName)),
            fonts.ObliqueDegrees.ToString(CultureInfo.InvariantCulture),
            Path.GetFileName(fonts.Latin), Path.GetFileName(fonts.Fallback), Path.GetFileName(fonts.Emoji),
            Path.GetFileName(fonts.Label),
            Path.GetFileName(fonts.ChineseFallback), Path.GetFileName(fonts.ChineseBodyFallback));

        var fontDir = Path.Combine(AppContext.BaseDirectory, "Fonts");
        _brandTypeface = Own(LoadTypeface(Path.Combine(fontDir, "KiwiMaru-Medium.ttf")));
        // Noto Sans JP は可変フォントで、wght 軸の既定値が最小の 100（Thin）になっている。
        // 素直に読み込むと本文が Thin で焼かれ、サイト本文とは別書体に見えるほど細くなるため、
        // ウェイトを明示して本文用（400）と見出し用（700）の 2 つを作る。
        var notoPath = Path.Combine(fontDir, "NotoSansJP.ttf");
        _bodyTypeface = Own(fonts.Body.Length > 0 ? LoadTypeface(fonts.Body) : LoadTypeface(notoPath, BodyFontWeight));
        _boldTypeface = Own(fonts.Title.Length > 0 ? LoadTypeface(fonts.Title) : LoadTypeface(notoPath, HeadingFontWeight));
        _emphasisTypeface = fonts.Emphasis.Length > 0 ? Own(LoadTypeface(fonts.Emphasis)) : _boldTypeface;
        _labelTypeface = fonts.Label.Length > 0 ? Own(LoadTypeface(fonts.Label)) : _emphasisTypeface;
        _numberTypeface = fonts.Number.Length > 0 ? Own(LoadTypeface(fonts.Number)) : _boldTypeface;
        _watermarkTypeface = fonts.Watermark.Length > 0 ? Own(LoadTypeface(fonts.Watermark)) : _boldTypeface;
        _noticeTypeface = fonts.Notice.Length > 0 ? Own(LoadTypeface(fonts.Notice)) : _bodyTypeface;
        _obliqueSkew = -(float)Math.Tan(fonts.ObliqueDegrees * Math.PI / 180.0);

        // 見出し書体のコンデンス版。字幅の比は実測して広い順に並べる（設定の順序に頼らない）。
        var condensed = new List<(float Ratio, SKTypeface Typeface)>();
        foreach (var path in fonts.TitleCondensedPaths)
        {
            var typeface = Own(LoadTypeface(path));
            condensed.Add((MeasureWidthRatio(typeface, _boldTypeface), typeface));
        }
        if (condensed.Count > 0)
            _condensedByHandle[_boldTypeface.Handle] = condensed.OrderByDescending(c => c.Ratio).Select(c => c.Typeface).ToList();

        // ここまでに読んだのがカードの地の文の書体（見出し・本文・前置き・ラベル・数字・透かし・注意書き・コンデンス版）。
        var cardTypefaces = _ownedTypefaces.ToList();
        var latinTypeface = fonts.Latin.Length > 0 ? Own(LoadTypeface(fonts.Latin)) : null;
        var fallbackTypeface = fonts.Fallback.Length > 0 ? Own(LoadTypeface(fonts.Fallback)) : null;
        var emojiTypeface = fonts.Emoji.Length > 0 ? Own(LoadTypeface(fonts.Emoji)) : null;
        var chineseTypeface = fonts.ChineseFallback.Length > 0 ? Own(LoadTypeface(fonts.ChineseFallback)) : null;
        var chineseBodyTypeface = fonts.ChineseBodyFallback.Length > 0 ? Own(LoadTypeface(fonts.ChineseBodyFallback)) : null;

        foreach (var typeface in _ownedTypefaces)
            _shapers[typeface.Handle] = new OgTextShaper(typeface);

        // 見出し・前置きの書体は、欧文の部分を欧文の書体で、字形の無い字を補いの書体で組む。
        // 本文・数字・注意書き・ラベル・透かしの書体は、見出しと別の書体を指定したときは英数字までその書体の字で組む
        // （本文・数字・ラベルは UD新ゴ のような字の揃った書体、注意書きは初代のエンドクレジットを模した石井ゴシックの斜体、
        // 透かしはそれ自体の書体）。ラベルと透かしは、楽器の役職名の頭の 🎸 などの絵文字だけを絵文字の書体で組む。
        // 作品ごとの書体（サブタイトルのテロップなど）とワードマークは、その書体だけで組む。
        var latinShaper = latinTypeface is null ? null : _shapers[latinTypeface.Handle];
        var fallbackShaper = fallbackTypeface is null ? null : _shapers[fallbackTypeface.Handle];
        var emojiShaper = emojiTypeface is null ? null : _shapers[emojiTypeface.Handle];
        // 字形の無い字の補いは、近い太さの Pr6N の書体、その次に簡体字の書体の順に探す（中国のスタッフの名前の「玮」「陈」など）。
        var fallbackShapers = new[] { fallbackShaper, chineseTypeface is null ? null : _shapers[chineseTypeface.Handle] }
            .OfType<OgTextShaper>().ToList();
        var chineseBodyShaper = chineseBodyTypeface is null ? null : _shapers[chineseBodyTypeface.Handle];
        if (latinShaper is not null || fallbackShapers.Count > 0 || emojiShaper is not null || chineseBodyShaper is not null)
        {
            var headingFiles = new[] { fonts.Title, fonts.Emphasis };
            bool OwnFile(string path) => path.Length > 0 && !headingFiles.Contains(path);
            var keepOwn = new List<SKTypeface>();
            if (OwnFile(fonts.Body)) keepOwn.Add(_bodyTypeface);
            if (OwnFile(fonts.Number)) keepOwn.Add(_numberTypeface);
            if (OwnFile(fonts.Notice)) keepOwn.Add(_noticeTypeface);
            var emojiOnly = new List<SKTypeface>();
            if (OwnFile(fonts.Label)) emojiOnly.Add(_labelTypeface);
            if (OwnFile(fonts.Watermark)) emojiOnly.Add(_watermarkTypeface);
            foreach (var typeface in cardTypefaces.Where(t => t != _brandTypeface && !keepOwn.Contains(t)))
            {
                if (emojiOnly.Contains(typeface)) _shapers[typeface.Handle].UseSubstitutes(null, null, emojiShaper);
                else _shapers[typeface.Handle].UseSubstitutes(latinShaper, fallbackShapers, emojiShaper);
            }
            // 本文・数字・注意書きを見出しと別の書体で組むときは、その書体の字のまま組み、字形の無い簡体字だけを補う。
            if (chineseBodyShaper is not null)
                foreach (var typeface in keepOwn.Distinct())
                    _shapers[typeface.Handle].UseSubstitutes(null, new[] { chineseBodyShaper }, null);
        }
        // ワードマークはサイトのヘッダと同じ見た目にする。Kiwi Maru はかなを全角のまま組む書体なので、
        // 字面詰めはかけず、ブラウザと同じく OpenType 機能（欧文の kern）だけを効かせる。
        _shapers[_brandTypeface.Handle] = new OgTextShaper(_brandTypeface, opticalTightening: false);
    }

    /// <summary>読み込んだ書体を Dispose 対象として控える。</summary>
    private SKTypeface Own(SKTypeface typeface)
    {
        _ownedTypefaces.Add(typeface);
        return typeface;
    }

    /// <summary>基準の書体に対する字幅の比（かな・漢字・欧文を含む見本の幅で測る）。コンデンス版の並べ替えに使う。</summary>
    private static float MeasureWidthRatio(SKTypeface typeface, SKTypeface baseTypeface)
    {
        const string probe = "あいう漢字ABC";
        using var font = new SKFont(typeface, 100f);
        using var baseFont = new SKFont(baseTypeface, 100f);
        float baseWidth = baseFont.MeasureText(probe);
        return baseWidth > 0f ? font.MeasureText(probe) / baseWidth : 1f;
    }

    // ──────── 文字の計測と描画（HarfBuzz で字詰めを効かせる） ────────

    /// <summary>フォントの書体に対応する組版器。SKFont.Typeface は同じネイティブ書体を指すラッパを返すので、ハンドルで引く。</summary>
    private OgTextShaper ShaperFor(SKFont font)
    {
        var typeface = font.Typeface ?? throw new InvalidOperationException("書体の無いフォントです。");
        return _shapers.TryGetValue(typeface.Handle, out var shaper)
            ? shaper
            : throw new InvalidOperationException("レンダラが読み込んでいない書体で描こうとしました。");
    }

    /// <summary>字詰めを効かせた文字列の幅。</summary>
    private float Measure(SKFont font, string text) => ShaperFor(font).Measure(text, font);

    private float Measure(SKFont font, ReadOnlySpan<char> text) => Measure(font, text.ToString());

    /// <summary>字詰めを効かせて文字列を描く。引数の並びは SkiaSharp の DrawText と同じ。</summary>
    private void DrawText(SKCanvas canvas, string text, float x, float baseline, SKTextAlign align, SKFont font, SKPaint paint)
        => ShaperFor(font).Draw(canvas, text, x, baseline, align, font, paint);

    /// <summary>
    /// 字詰めを効かせて、白フチ付きで文字列を描く。フチは細め（字の大きさの <see cref="OutlineWidthRatio"/>）で角は丸める。
    /// </summary>
    private void DrawTextOutlined(SKCanvas canvas, string text, float x, float baseline, SKTextAlign align, SKFont font, SKPaint paint)
    {
        using var outline = new SKPaint
        {
            IsAntialias = true,
            Color = SKColors.White,
            Style = SKPaintStyle.Stroke,
            // 線は輪郭を中心に引かれるので、見せたいフチの太さの 2 倍にする。
            StrokeWidth = font.Size * OutlineWidthRatio * 2f,
            StrokeJoin = SKStrokeJoin.Round,
            StrokeCap = SKStrokeCap.Round
        };
        ShaperFor(font).Draw(canvas, text, x, baseline, align, font, paint, outline);
    }

    /// <summary>白フチの見える太さ（字の大きさに対する比）。細めにして字形を崩さない。</summary>
    private const float OutlineWidthRatio = 0.045f;

    /// <summary>
    /// サブタイトルテロップの体裁で文字列を描く。白い字に黒いフチ（字の大きさの <see cref="TelopOutlineRatio"/>）を付け、
    /// フチごと右下へ <see cref="TelopShadowRatio"/> ずらした黒い影を敷く（本編のサブタイトルテロップの比率に合わせた値）。
    /// 角は丸める。
    /// </summary>
    private void DrawTextTelop(SKCanvas canvas, string text, float x, float baseline, SKTextAlign align, SKFont font)
    {
        var shaper = ShaperFor(font);
        float d = font.Size * TelopShadowRatio;
        using var stroke = new SKPaint
        {
            IsAntialias = true,
            Color = SKColors.Black,
            Style = SKPaintStyle.Stroke,
            // 線は輪郭を中心に引かれるので、見せたいフチの太さの 2 倍にする。
            StrokeWidth = font.Size * TelopOutlineRatio * 2f,
            StrokeJoin = SKStrokeJoin.Round,
            StrokeCap = SKStrokeCap.Round
        };
        using var black = new SKPaint { IsAntialias = true, Color = SKColors.Black };
        using var white = new SKPaint { IsAntialias = true, Color = SKColors.White };
        // 影（フチの外形ごと右下へずらした黒）→ フチ → 白い字の順に重ねる。
        shaper.Draw(canvas, text, x + d, baseline + d, align, font, black, stroke);
        shaper.Draw(canvas, text, x, baseline, align, font, white, stroke);
    }

    /// <summary>テロップの黒フチの見える太さと、影のずれ（いずれも字の大きさに対する比）。</summary>
    private const float TelopOutlineRatio = 0.048f;
    private const float TelopShadowRatio = 0.037f;

    /// <summary>
    /// フォントファイルを読み込む。<paramref name="weight"/> を指定した場合は可変フォントの
    /// <c>wght</c> 軸をその値に固定したインスタンスを取り出す（可変でなければそのまま返る）。
    /// </summary>
    private static SKTypeface LoadTypeface(string path, int? weight = null)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"OGP カード描画用のフォントが見つかりません: {path}", path);

        var typeface = SKTypeface.FromFile(path)
            ?? throw new InvalidOperationException($"フォントの読み込みに失敗しました: {path}");

        if (weight is not int w) return typeface;

        var args = new SKFontArguments
        {
            VariationDesignPosition = new[]
            {
                new SKFontVariationPositionCoordinate
                {
                    // 'wght' を 4 バイトタグとして詰める。
                    Axis = ('w' << 24) | ('g' << 16) | ('h' << 8) | 't',
                    Value = w
                }
            }
        };
        var instance = typeface.Clone(args);
        if (instance is null) return typeface;

        typeface.Dispose();
        return instance;
    }

    /// <summary>
    /// カードを 1 枚描画して PNG ファイルへ書き出す。出力先の親ディレクトリは自動生成する。
    /// 同一入力からは常に同一バイト列が出るため、デプロイ時の MD5 差分比較で
    /// 内容が変わっていないカードは再アップロードされない。
    /// </summary>
    /// <param name="spec">カードに載せる内容。</param>
    /// <param name="outputFilePath">書き出し先の絶対パス（拡張子 .png）。</param>
    /// <returns>ワードマークにブランド書体で描けない文字があればその文字列、無ければ null。</returns>
    public string? Render(OgCardSpec spec, string outputFilePath)
    {
        using var drawn = Draw(spec);
        drawn.SavePng(outputFilePath);
        return drawn.Warning;
    }

    /// <summary>
    /// カードを画素まで描く（PNG にはしない）。作り置き（<see cref="Pipeline.OgCardStore"/>）は、描いた画素のハッシュが
    /// 前と同じなら PNG を書き直さない。戻り値は使い終えたら Dispose する。
    /// </summary>
    /// <param name="spec">カードに載せる内容。</param>
    public OgCardDrawing Draw(OgCardSpec spec)
    {
        var surface = SKSurface.Create(new SKImageInfo(CardWidth, CardHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        DrawBackground(canvas);
        DrawBand(canvas, spec);
        float watermarkBottom = DrawWatermark(canvas, spec);
        var titleTypeface = ResolveTypeface(spec.TitleFontFamily, _boldTypeface, out string? fontWarning);
        // タグラインの書体は描くときに同じ辞書から引く。見つからないときの警告だけここで拾う。
        ResolveTypeface(spec.StatementFontFamily, _watermarkTypeface, out string? statementWarning);
        fontWarning ??= statementWarning;
        ResolveTypeface(spec.InlineFactsFontFamily, _bodyTypeface, out string? inlineFactsWarning);
        fontWarning ??= inlineFactsWarning;
        ResolveTypeface(spec.EpisodeTitleFontFamily, _boldTypeface, out string? episodeTitleWarning);
        fontWarning ??= episodeTitleWarning;
        if (spec.Specimen is not null)
        {
            ResolveTypeface(spec.Specimen.FontFamily, _boldTypeface, out string? specimenWarning);
            fontWarning ??= specimenWarning;
        }

        using var paint = new SKPaint { IsAntialias = true };
        float contentWidth = CardWidth - PaddingLeft - PaddingRight;

        if (spec.Specimen is not null)
        {
            DrawSpecimenBody(canvas, paint, spec, spec.Specimen, contentWidth);
        }
        else if (spec.IsProfile)
        {
            DrawProfileBody(canvas, paint, spec, contentWidth, watermarkBottom);
        }
        else if (spec.IsDense)
        {
            // ヒーロー調のカードは見出しそのものがワードマークなので、フッタに同じ名前を重ねない。
            // フッタが無い分だけ下に空きができるので、一度測ってから中身をカードの上下中央へ据える
            // （上詰めのままだと下半分がまるごと空いてしまう）。
            // フッタを持たないヒーロー調でも、下端は他のカードと同じ高さで止める（左下は X がドメイン名を重ねる場所）。
            // 数だけのカード（索引・統計）も要素が少ないので、同じく上下中央に据える。
            float floor = FooterLineY - FooterClearance;
            float offset = 0f;
            if (spec.HeroVoice || spec.IsNumbersOnly)
            {
                using var recorder = new SKPictureRecorder();
                var probe = recorder.BeginRecording(SKRect.Create(CardWidth, CardHeight));
                float bottom = DrawDenseBody(probe, paint, spec, contentWidth, watermarkBottom, titleTypeface);
                recorder.EndRecording().Dispose();
                offset = Math.Max(0f, (floor - bottom) / 2f);
            }

            canvas.Save();
            canvas.Translate(0f, offset);
            DrawDenseBody(canvas, paint, spec, contentWidth, watermarkBottom, titleTypeface);
            canvas.Restore();
        }
        else
        {
            DrawStandardBody(canvas, paint, spec, contentWidth);
        }

        if (!spec.HeroVoice) DrawFooter(canvas, paint, spec, contentWidth);

        return new OgCardDrawing(surface, surface.Snapshot(), fontWarning ?? FindMissingBrandGlyphs(_brandLabel));
    }

    /// <summary>
    /// カードの作り置きの鍵（16 進 32 桁）。描画コードの印（<see cref="OgRenderSourceStamp"/>。描き方のコードを変えると変わる）・
    /// 描き方の版（<see cref="CardRenderVersion"/>）・サイト名・設定の書体の印（<see cref="_fontIdentity"/>）・カードの材料一式
    /// （<paramref name="spec"/> を JSON にしたもの。載せる文字・色・年表・使う書体名まで含む）のどれかが変われば変わるので、
    /// 同じ鍵の画像があれば描き直さずに使ってよい。
    /// </summary>
    public string CacheKey(OgCardSpec spec)
    {
        var material = string.Join('\n',
            OgRenderSourceStamp.Value,
            CardRenderVersion.ToString(CultureInfo.InvariantCulture),
            _brandLabel,
            _fontIdentity,
            ReferenceEquals(_theme, OgCardTheme.Default) ? JsonSerializer.Serialize(spec) : JsonSerializer.Serialize(spec) + "\n" + JsonSerializer.Serialize(_theme));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material)))[..32].ToLowerInvariant();
    }

    /// <summary>
    /// <see cref="Render"/> の戻り値が「指定の書体がこの PC に無く、既定の書体で描いた」警告かどうか
    /// （ワードマークにブランド書体で描けない文字があった、という情報とは区別する）。
    /// パイプラインは警告として報告し、<see cref="PageRenderer"/> はそのカードを作り置きに入れない。
    /// </summary>
    public static bool IsTypefaceWarning(string? message)
        => message is not null && message.StartsWith("書体「", StringComparison.Ordinal);

    // ════════════════════════════════ 標準レイアウト ════════════════════════════════

    /// <summary>
    /// 「パンくず → 見出し → 説明文」の標準の組み方。索引・統計・規約など、
    /// 構造化された事実を持たないページ向け。説明文はフッタまでの余白に入る行数を実測して折り返す
    /// （1 行に切り詰めるとカード面積の大半が空いたまま文章だけ途切れるため）。
    /// </summary>
    private void DrawStandardBody(SKCanvas canvas, SKPaint paint, OgCardSpec spec, float contentWidth)
    {
        // 見出しは、2 行に折っても説明文が切れずに入るなら折り、切れるなら長体で 1 行に詰める（下が空くカードを詰めた 1 行にしない）。
        using (var recorder = new SKPictureRecorder())
        {
            var probe = recorder.BeginRecording(SKRect.Create(CardWidth, CardHeight));
            DrawStandardBodyAt(probe, paint, spec, contentWidth, wrapTitle: true, out bool truncated);
            recorder.EndRecording().Dispose();
            if (!truncated)
            {
                DrawStandardBodyAt(canvas, paint, spec, contentWidth, wrapTitle: true, out _);
                return;
            }
        }
        DrawStandardBodyAt(canvas, paint, spec, contentWidth, wrapTitle: false, out _);
    }

    /// <summary>
    /// 標準の組みを描く。<paramref name="wrapTitle"/> は見出しを 2 行に折ることを先に試すか（<see cref="FitTitleCondensed"/>）。
    /// <paramref name="truncated"/> は説明文がフッタまでの余白に入り切らず末尾を落としたとき true。
    /// </summary>
    private void DrawStandardBodyAt(SKCanvas canvas, SKPaint paint, OgCardSpec spec, float contentWidth, bool wrapTitle, out bool truncated)
    {
        truncated = false;
        float y = 96f;

        // ── パンくず経路 ──
        if (!string.IsNullOrWhiteSpace(spec.Kicker))
        {
            using var kickerFont = new SKFont(_bodyTypeface, 26f);
            paint.Color = Muted;
            DrawText(canvas, Ellipsize(spec.Kicker, kickerFont, paint, contentWidth), PaddingLeft, y, SKTextAlign.Left, kickerFont, paint);
            y += 62f;
        }

        // ── 見出し＋ピンク罫 ──
        using var titleFont = new SKFont(_boldTypeface, TitleSizeCandidates[^1]);
        var titleLines = FitTitleCondensed(spec.Title, titleFont, paint, contentWidth, TitleSizeCandidates, TitleMaxLines, wrapTitle);

        paint.Color = Foreground;
        foreach (var line in titleLines)
        {
            y += titleFont.Size;
            DrawTextOutlined(canvas, line, PaddingLeft, y, SKTextAlign.Left, titleFont, paint);
            y += titleFont.Size * (TitleLineHeightRatio - 1f);
        }
        y = DrawTitleRule(canvas, paint, y, contentWidth);

        // ── 説明文（フッタ罫線までの余白に収まる行数だけ折り返す） ──
        // 注意書き系のページの本文なので、注意書きの書体（石井ゴシックなど）を機械的な斜体で組む。
        // 斜体は右へ張り出すぶん（字の高さ × 傾き）だけ行幅を控える。
        if (!string.IsNullOrWhiteSpace(spec.Subtitle))
        {
            using var descFont = new SKFont(_noticeTypeface, DescriptionFontSize) { SkewX = _obliqueSkew };
            paint.Color = Foreground;
            float descWidth = contentWidth - DescriptionFontSize * Math.Abs(_obliqueSkew);

            y += 20f;
            float available = (FooterLineY - FooterClearance) - y;
            int maxLines = Math.Max(0, (int)(available / DescriptionLineHeight));
            if (maxLines == 0) truncated = true;
            if (maxLines > 0)
            {
                var lines = WrapText(spec.Subtitle, descFont, paint, descWidth, maxLines + 1, prose: true);
                if (lines.Count > maxLines)
                {
                    truncated = true;
                    lines = lines.Take(maxLines).ToList();
                    lines[^1] = Ellipsize(lines[^1] + "…", descFont, paint, descWidth);
                }
                foreach (var line in lines)
                {
                    y += DescriptionFontSize;
                    DrawText(canvas, line, PaddingLeft, y, SKTextAlign.Left, descFont, paint);
                    y += DescriptionLineHeight - DescriptionFontSize;
                }
            }
        }

    }

    // ════════════════════════════════ 装飾つきのサブタイトル ════════════════════════════════

    /// <summary>カードの見出しで、外へ広く広がる光とみなす層のぼかし（字の大きさに対する比）。これ以上の層は広がりを半分にする。</summary>
    private const float CardSpreadingBlur = 0.03f;

    /// <summary>
    /// カードの見出しの黒フチの太さの上限（字の大きさに対する比）。『ふたりはプリキュアSplash☆Star』のサブタイトルの太さ。
    /// 初代・Max Heart のフチ（0.11 前後）は 80px の字では白い字を細らせて読みにくいので、カードだけこの太さで頭打ちにする
    /// （各話ページのテロップ画像と書体の見本は放送どおりの太さのまま）。
    /// </summary>
    private const float CardMaxOutlineWidth = 0.068f;

    /// <summary>カードのエピソードのサブタイトルの字の大きさ（固定。どの回も仮想ボディの高さをそろえ、長い題は長体で収める）。</summary>
    private const float DecoratedTitleSize = 80f;

    /// <summary>
    /// エピソードのサブタイトルを、各話のテロップ画像と同じ描き方（作品の書体・装飾・振り仮名の組み方、倍で重ねて縮める。装飾が無ければ白い字に黒フチと影）で、
    /// 決まった字の大きさ（<paramref name="size"/>）の 1 行に描き、左端を本文の左端にそろえて置く。放送の改行はせず、
    /// 行と行のあいだは字の大きさの 4 分の 1 空ける。装飾の太さ・ずれ・ぼかしは字の大きさに対する比なので、字の大きさに合わせて変わる。
    /// 外へ広く広がる光（光彩と、ぼかしの大きいフチ・影）は広がりを半分にし、黒フチは <see cref="CardMaxOutlineWidth"/> で頭打ちにする。行ごとに色の組を持つグラデーション（<c>lineColors</c>）は、
    /// 放送の行ごとに描き分けて、その行の色の組をかける。全体が本文の幅を超えるときは横に縮めて収める。見出しの下端 Y を返す。
    /// </summary>
    /// <param name="html">ルビ付きのサブタイトル（放送の改行は <c>&lt;br&gt;</c>）。</param>
    /// <param name="fontFamily">本編テロップの書体名。</param>
    /// <param name="size">字の大きさ（エピソードのカードは <see cref="DecoratedTitleSize"/>、感想記事のカードは <see cref="EpisodeTitleFontSize"/>）。</param>
    private float DrawDecoratedTitle(SKCanvas canvas, string html, string fontFamily, SubtitleTelopProfile profile, float y, float contentWidth, float size)
    {
        var lines = System.Text.RegularExpressions.Regex.Split(html, @"<br\s*/?>", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            .Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        if (lines.Count == 0) return y;
        static TelopDecoration Narrow(TelopDecoration d) => d with
        {
            Glow = d.Glow is null ? null : d.Glow with { Width = d.Glow.Width * 0.5f, Blur = d.Glow.Blur * 0.5f },
            Layers = d.Layers.Select(l =>
            {
                if (l.Blur >= CardSpreadingBlur && l.Kind != TelopDecorationLayer.KindBevel)
                    l = l with { Blur = l.Blur * 0.5f, Width = l.Width * 0.5f, Spread = l.Spread * 0.5f, SpreadX = l.SpreadX * 0.5f };
                // 太い黒フチは読みやすさのため、Splash☆Star の太さ（CardMaxOutlineWidth）で頭打ちにする（カードだけ）。
                if (l.Kind == TelopDecorationLayer.KindOutline && l.Width > CardMaxOutlineWidth)
                    l = l with { Width = CardMaxOutlineWidth };
                return l;
            }).ToList(),
            Ruby = d.Ruby is null ? null : Narrow(d.Ruby)
        };
        // 行ごとの色の組を、放送の i 行目の組だけにする
        static TelopGradient? LineGradient(TelopGradient? g, int i) =>
            g?.LineColors is { Count: > 1 } lc ? g with { LineColors = new[] { lc[i % lc.Count] } } : g;
        static TelopDecoration ForLine(TelopDecoration d, int i) => d with
        {
            FillGradient = LineGradient(d.FillGradient, i),
            Layers = d.Layers.Select(l => l with { Gradient = LineGradient(l.Gradient, i) }).ToList(),
            Ruby = d.Ruby is null ? null : ForLine(d.Ruby, i)
        };
        static bool HasLineColors(TelopDecoration d) =>
            d.FillGradient?.LineColors is { Count: > 1 } || d.Layers.Any(l => l.Gradient?.LineColors is { Count: > 1 })
            || d.Ruby is not null && HasLineColors(d.Ruby);
        var cardProfile = profile with
        {
            LineScales = null, LineOffsets = null, RubyRaiseOffsets = null, LineMaxWidth = null, LineMaxEm = null,
            Decoration = Narrow(profile.Decoration)
        };
        // 行ごとの色の組が無ければ、行を空白でつないで 1 つに描く
        var pieces = HasLineColors(cardProfile.Decoration) && lines.Count > 1
            ? lines.Select((l, i) => (Html: l, Profile: cardProfile with { Decoration = ForLine(cardProfile.Decoration, i) })).ToList()
            : new List<(string Html, SubtitleTelopProfile Profile)> { (string.Join(" ", lines), cardProfile) };
        float gap = size * 0.25f;

        List<TelopImage> Draw(float k)
        {
            var list = new List<TelopImage>();
            foreach (var (h, p) in pieces)
            {
                var img = DrawTelopImageCached(h, fontFamily, k < 1f ? p with { LineScales = new[] { k } } : p, size);
                if (img is not null) list.Add(img);
            }
            return list;
        }
        var drawn = Draw(1f);
        if (drawn.Count == 0) return y;
        float total = drawn.Sum(d => d.LineWidth) + gap * (drawn.Count - 1);
        float scale = 1f;
        if (total > contentWidth)
        {
            scale = contentWidth / total;
            foreach (var d in drawn) d.Image.Dispose();
            drawn = Draw(scale);
            if (drawn.Count == 0) return y;
        }
        bool hasRuby = html.Contains("<rt>", StringComparison.OrdinalIgnoreCase);
        float baseline = y + size * 0.88f + (hasRuby ? size * profile.RubySizeRatio * 1.3f : 0f);
        float x = PaddingLeft;
        var sampling = new SKSamplingOptions(SKFilterMode.Linear);
        foreach (var d in drawn)
        {
            using (var image = d.Image)
                canvas.DrawImage(image, x - d.Left, baseline - d.Baseline, sampling, null);
            x += d.LineWidth + gap * scale;
        }
        return baseline + size * 0.2f;
    }

    // ════════════════════════════════ 書体見本のレイアウト ════════════════════════════════

    /// <summary>
    /// 書体のページのカード：書体見本を装飾なしで、仮想ボディどうしが接するように（字間・行間ゼロ）左右いっぱいに並べてフッタの上に据え、
    /// その上の残りに見出し（書体名と、その右に小さくメーカー名）とピンク罫を置く。
    /// 見本は左に大きな 2 字、右にその 4 分の 1 の大きさの字を 1 行 8 字で上から並べるので、幅は大きな字 4 つぶん、高さは大きな字 1 つぶん。
    /// </summary>
    private void DrawSpecimenBody(SKCanvas canvas, SKPaint paint, OgCardSpec spec, OgCardSpecimen specimen, float contentWidth)
    {
        const int rowChars = 8;
        float floor = FooterLineY - FooterClearance;
        float big = contentWidth / (2f + rowChars / 4f);
        float specimenTop = floor - big;

        // 見出し：罫の下端が見本の上 24px に来るよう、下から積み上げて置く。書体名とメーカー名が 1 行に収まらなければ、
        // 書体名を長体の書体（無ければ横に縮めた字）に切り替える
        float ruleTop = specimenTop - 24f - TitleRuleHeight;
        using var titleFont = new SKFont(_boldTypeface, TitleSizeCandidates[0]);
        using var asideFont = new SKFont(_bodyTypeface, 40f);
        float asideWidth = string.IsNullOrWhiteSpace(spec.Subtitle) ? 0f : Measure(asideFont, spec.Subtitle) + 24f;
        CondenseToFit(titleFont, () => Measure(titleFont, spec.Title) + asideWidth <= contentWidth);
        float baseline = ruleTop - TitleRuleGap - titleFont.Size * (TitleLineHeightRatio - 1f);
        paint.Color = Foreground;
        string title = Ellipsize(spec.Title, titleFont, paint, contentWidth - asideWidth);
        DrawTextOutlined(canvas, title, PaddingLeft, baseline, SKTextAlign.Left, titleFont, paint);
        if (asideWidth > 0f)
        {
            paint.Color = Muted;
            DrawText(canvas, spec.Subtitle, PaddingLeft + Measure(titleFont, title) + 24f, baseline, SKTextAlign.Left, asideFont, paint);
        }
        DrawTitleRule(canvas, paint, ruleTop - TitleRuleGap, contentWidth);

        var typeface = ResolveTypeface(specimen.FontFamily, _boldTypeface, out _);
        paint.Color = Foreground;
        // 字を、仮想ボディ（幅は字の大きさの正方形、ベースラインは上端から 0.88）の左上を (x, y) に合わせて、横は字送りを中央に置く
        void DrawInBody(string ch, float x, float y0, float size)
        {
            using var font = new SKFont(typeface, size);
            float w = font.MeasureText(ch);
            canvas.DrawText(ch, x + (size - w) / 2f, y0 + size * 0.88f, SKTextAlign.Left, font, paint);
        }
        var bigChars = specimen.Big.EnumerateRunes().Select(r => r.ToString()).Take(2).ToList();
        for (int i = 0; i < bigChars.Count; i++) DrawInBody(bigChars[i], PaddingLeft + big * i, specimenTop, big);
        float cell = big / 4f, x0 = PaddingLeft + big * 2f;
        for (int row = 0; row < Math.Min(4, specimen.Rows.Count); row++)
        {
            int k = 0;
            foreach (var rune in specimen.Rows[row].EnumerateRunes())
            {
                if (k >= rowChars) break;
                DrawInBody(rune.ToString(), x0 + cell * k, specimenTop + cell * row, cell);
                k++;
            }
        }
    }

    // ════════════════════════════════ 高密度レイアウト ════════════════════════════════

    /// <summary>
    /// 識別子・数・帯グラフ・事実行を積む高密度の組み方。
    /// 上端からは「所属 → 識別子 → 見出し＋ピンク罫 → 数」を順に降ろし、事実行はフッタ罫線の直上から
    /// 上へ積む。帯グラフは残った余白へ入れるため、見出しが 1 行でも 2 行でも全体の重心が崩れない。
    /// </summary>
    /// <returns>描いた中身の下端 Y。上下中央に据え直すときの高さ計算に使う。</returns>
    /// <summary>高密度の組みで試す（数の拡大率, 流し込みの事実行の拡大率）の組。等倍が標準で、入り切らないときだけ事実行を小さくする。</summary>
    private static readonly (float Stat, float Fact)[] DenseScaleCandidates =
    {
        (1f, 1f), (1f, 0.9f), (1f, 0.8f)
    };

    private float DrawDenseBody(SKCanvas canvas, SKPaint paint, OgCardSpec spec, float contentWidth, float watermarkBottom, SKTypeface titleTypeface)
    {
        // 数も帯も持たないカード（エピソードなど）は見出しと事実行だけなので、見出しを大きく組み、
        // 右上の透かしに重ならない高さから始める。
        // ヒーロー調（ホーム）は数を持たなくても疎の組みには回さない（前置き・見出し・特徴の言葉の順で組む）。
        bool sparse = !spec.HeroVoice && !spec.KeepDenseLayout && spec.Badges.Count == 0 && spec.Bar.Count == 0;
        if (sparse) return DrawSparseBody(canvas, paint, spec, contentWidth, watermarkBottom, titleTypeface);

        // ヒーロー調と帯グラフを持つカードは決まった大きさで描く（ヒーロー調は数の大きさを固定の率で決め、帯は余白を自分で使う）。
        // それ以外（商品・書籍・人物など）は等倍で描き、下端に収まらないか事実行が切れるときだけ事実行を小さくする
        // （空きがあっても大きくしない）。
        if (spec.HeroVoice || spec.Bar.Count > 0)
            return DrawDenseBodyAt(canvas, paint, spec, contentWidth, watermarkBottom, titleTypeface, 1f, 1f, out _);

        // 見出しは、等倍のまま 2 行に折ってもフッタの線より上に収まり事実行も切れないなら折る（下が空くカードを詰めた 1 行にしない）。
        // 入らなければ見出しを長体で 1 行に詰め、それでも入らないときだけ事実行を小さくする。
        float floor = FooterLineY - FooterClearance;
        var attempts = new[] { (Wrap: true, Scale: DenseScaleCandidates[0]) }
            .Concat(DenseScaleCandidates.Select(s => (Wrap: false, Scale: s)));
        foreach (var (wrap, (statScale, factScale)) in attempts)
        {
            using var recorder = new SKPictureRecorder();
            var probe = recorder.BeginRecording(SKRect.Create(CardWidth, CardHeight));
            float bottom = DrawDenseBodyAt(probe, paint, spec, contentWidth, watermarkBottom, titleTypeface, statScale, factScale, out bool truncated, wrap);
            recorder.EndRecording().Dispose();
            // 2 行に折る組みは、フッタの上の余白に少し入る程度（フッタの線まで）なら入ったとみなす。
            if (bottom > (wrap ? FooterLineY : floor) || truncated) continue;
            return DrawDenseBodyAt(canvas, paint, spec, contentWidth, watermarkBottom, titleTypeface, statScale, factScale, out _, wrap);
        }
        return DrawDenseBodyAt(canvas, paint, spec, contentWidth, watermarkBottom, titleTypeface, 1f, 1f, out _);
    }

    /// <summary>
    /// 高密度の組みを、指定の拡大率で描く。<paramref name="statScaleHint"/> は数の拡大率
    /// （数だけのカードとヒーロー調は固定の率を使うので無視する）、<paramref name="factScale"/> は流し込みの事実行の拡大率。
    /// <paramref name="truncated"/> は事実行が高さに入り切らず末尾を落としたとき true。
    /// <paramref name="wrapTitle"/> は振り仮名の無い見出しを 2 行に折ることを先に試すか（<see cref="FitTitleCondensed"/>）。
    /// </summary>
    private float DrawDenseBodyAt(
        SKCanvas canvas, SKPaint paint, OgCardSpec spec, float contentWidth, float watermarkBottom, SKTypeface titleTypeface,
        float statScaleHint, float factScale, out bool truncated, bool wrapTitle = false)
    {
        truncated = false;
        // ── 最上段（左：所属シリーズ・種別 ／ 右：放送日時などの補助） ──
        const float kickerBaseline = 72f;
        bool hasKicker = !string.IsNullOrWhiteSpace(spec.Kicker) || !string.IsNullOrWhiteSpace(spec.KickerRight);
        if (hasKicker)
        {
            // 左（所属シリーズ）はカードの主語なので太字で大きく、右（放送日）は補助なので小さく薄く。
            // ヒーロー調（ホーム）の前置きは肩書き（「プリキュアデータベース」）なので、ヘッダと同じくブランド書体の濃ピンクで添える。
            using var kickerFont = new SKFont(spec.HeroVoice ? _brandTypeface : _emphasisTypeface, KickerFontSizeFor(spec));
            using var kickerRightFont = new SKFont(_bodyTypeface, 25f);
            float rightWidth = 0f;
            if (!string.IsNullOrWhiteSpace(spec.KickerRight))
            {
                paint.Color = Muted;
                rightWidth = Measure(kickerRightFont, spec.KickerRight);
                DrawText(canvas, spec.KickerRight, CardWidth - PaddingRight, kickerBaseline, SKTextAlign.Right, kickerRightFont, paint);
            }
            if (!string.IsNullOrWhiteSpace(spec.Kicker))
            {
                paint.Color = spec.HeroVoice ? HeroLeadColor : Foreground;
                float room = contentWidth - (rightWidth > 0f ? rightWidth + 24f : 0f);
                DrawText(canvas, Ellipsize(spec.Kicker, kickerFont, paint, room), PaddingLeft, kickerBaseline, SKTextAlign.Left, kickerFont, paint);
            }
        }

        // 前置きを持たないカードはその行ぶんの空きを残さず、見出しを最上段へ繰り上げる
        // （空の 1 行を空けたままにすると、見出しが宙に浮いて見える）。
        float y = hasKicker ? kickerBaseline : kickerBaseline - 34f;
        // 右上の透かしがあれば、見出しはその下から始める（透かしと見出しを重ねない）。
        if (watermarkBottom > 0f) y = Math.Max(y, watermarkBottom - 36f);

        // ── 識別子（第N話） ──
        if (!string.IsNullOrWhiteSpace(spec.Headline))
        {
            using var headlineFont = new SKFont(_boldTypeface, HeadlineFontSize);
            y += 54f;
            paint.Color = Muted;
            DrawText(canvas, Ellipsize(spec.Headline, headlineFont, paint, contentWidth), PaddingLeft, y, SKTextAlign.Left, headlineFont, paint);
        }

        // ── 見出し＋ピンク罫 ──
        // ルビ付き HTML があれば振り仮名つきで組む（サイト本体のサブタイトル表示と同じ読みを添える）。
        // ヒーロー調は前置き・見出し・タグラインを 1 つの塊に見せるため、前置きとの間を詰める。
        y += spec.HeroVoice ? 8f : 22f;
        var rubyUnits = string.IsNullOrWhiteSpace(spec.TitleRubyHtml)
            ? new List<RubyUnit>()
            : ParseRubyUnits(spec.TitleRubyHtml);

        // ヒーロー調の見出しはワードマークそのものなので、標準の組みと同じ大きさまで許す。
        var titleSizes = spec.HeroVoice ? HeroTitleSizeCandidates : DenseTitleSizeCandidates;
        if (rubyUnits.Count > 0)
        {
            y = DrawRubyTitle(canvas, paint, rubyUnits, PaddingLeft, y, contentWidth, titleSizes, TitleMaxLinesFor(spec), titleTypeface);
        }
        else
        {
            using var titleFont = new SKFont(spec.HeroVoice ? _brandTypeface : titleTypeface, titleSizes[^1]);
            var titleLines = FitTitleCondensed(spec.Title, titleFont, paint, contentWidth, titleSizes, TitleMaxLinesFor(spec), wrapTitle,
                spec.TitleOverflowMaxLines, spec.TitleBreakAtSpaces);
            paint.Color = spec.HeroVoice ? HeroTitleColor : Foreground;
            foreach (var line in titleLines)
            {
                y += titleFont.Size;
                DrawTextOutlined(canvas, line, PaddingLeft, y, SKTextAlign.Left, titleFont, paint);
                y += titleFont.Size * (TitleLineHeightRatio - 1f);
            }
        }

        // ── 特徴の言葉（ヒーロー調。見出しのすぐ下、罫の上に小さく添える） ──
        if (!string.IsNullOrWhiteSpace(spec.Statement))
            y = DrawStatement(canvas, paint, spec.Statement, ResolveTypeface(spec.StatementFontFamily, _watermarkTypeface, out _), y, contentWidth);

        y = DrawTitleRule(canvas, paint, y, contentWidth);

        // ── タグライン（罫のすぐ下） ──
        // サイトのヒーローが h1 → 罫 → lead の順で組んでいるのに合わせる。
        // 数だけのカードの説明文（リード文）は数の下に置くので、ここでは描かない。
        if (!string.IsNullOrWhiteSpace(spec.Subtitle) && !spec.IsNumbersOnly)
        {
            using var leadFont = new SKFont(spec.HeroVoice ? _brandTypeface : _bodyTypeface, 26f);
            paint.Color = spec.HeroVoice ? HeroLeadColor : Muted;
            // ヒーロー調は要素数が少なくフッタも持たないぶん、行間を広く取って落ち着かせる。
            y += (spec.HeroVoice ? 34f : 20f) + leadFont.Size;
            DrawText(canvas, Ellipsize(spec.Subtitle, leadFont, paint, contentWidth), PaddingLeft, y, SKTextAlign.Left, leadFont, paint);
        }

        // ── 数（大きいピンクの数字＋小さい単位） ──
        // 数の字の大きさはどのカードも等倍（空きがあっても大きくしない）。
        bool badgesOnly = spec.Facts.Count == 0 && spec.InlineFacts.Count == 0 && spec.Bar.Count == 0;
        // ヒーロー調（ホーム）は数そのものが名刺なので、ほかのカードより大きく組む。
        float statScale = spec.HeroVoice ? HeroStatsScale : badgesOnly ? StatsOnlyScale : statScaleHint;
        if (spec.Badges.Count > 0)
            y = DrawStats(canvas, paint, spec.Badges, PaddingLeft, y + (spec.HeroVoice ? 30f : 16f), contentWidth, statScale);

        // ── リード文（数だけのカード。数の下の空きに、ページの説明文を注意書きの書体の斜体で 3 行まで） ──
        if (spec.IsNumbersOnly && !string.IsNullOrWhiteSpace(spec.Subtitle))
        {
            // 字の大きさは、3 行までで下端（右下の注記の上）に収まる最大のものを候補から選ぶ。
            using var leadFont = new SKFont(_noticeTypeface, NumbersOnlyLeadFontSize) { SkewX = _obliqueSkew };
            paint.Color = Foreground;
            float leadFloor = FooterLineY - FooterClearance;
            var lines = new List<string>();
            float room = contentWidth;
            foreach (float size in NumbersOnlyLeadSizeCandidates)
            {
                leadFont.Size = size;
                room = contentWidth - size * Math.Abs(_obliqueSkew);
                lines = WrapText(spec.Subtitle, leadFont, paint, room, 4, prose: true);
                float bottom = y + 28f + lines.Count * size * 1.35f - size * 0.35f;
                if (lines.Count <= 3 && bottom <= leadFloor) break;
            }
            if (lines.Count > 3)
            {
                lines = lines.Take(3).ToList();
                lines[^1] = Ellipsize(lines[^1] + "…", leadFont, paint, room);
            }
            y += 28f;
            foreach (var line in lines)
            {
                y += leadFont.Size;
                DrawText(canvas, line, PaddingLeft, y, SKTextAlign.Left, leadFont, paint);
                y += leadFont.Size * 0.35f;
            }
            y -= leadFont.Size * 0.35f;
        }

        // 基準点などの注記（MetaLeft）は右下のサイト名の上に置く（DrawFooter）。

        // ── 事実行 ──
        // 帯グラフを持つカードは、帯を置く余白を空けるためフッタ罫線の直上へ下寄せする。
        // 帯を持たないカードで下寄せすると上の要素とのあいだが大きく空いて間延びするため、
        // その場合は直前の要素の下へ続けて置く。
        bool hasBar = spec.Bar.Count > 0;
        float factLineHeight = FactLineHeight * factScale;
        float factsAnchor = hasBar ? FooterLineY - FooterClearance : y + 46f * factScale;
        // 帯が無いカードはフッタまでの空き高さから入る行数を決める。行数を固定にすると、
        // 項目が多いカード（シリーズの主要スタッフなど）で余白があるのに末尾が落ちてしまう。
        int factsMaxLines = hasBar
            ? InlineFactMaxLines
            : Math.Max(1, (int)(((FooterLineY - FooterClearance) - factsAnchor) / factLineHeight) + 1);
        if (hasBar) factsMaxLines = Math.Min(factsMaxLines, FactMaxLines);

        // 2 種のファクトは排他ではない。楽曲カードのように「作り手を 1 行へ流し込み、その下に
        // 版と歌い手を 1 行 1 項目で積む」構成があるため、両方あるときは上から順に置く。
        float factsTop = factsAnchor;
        float flowY = factsAnchor;
        float contentBottom = y;
        if (spec.InlineFacts.Count > 0)
        {
            var r = DrawInlineFacts(canvas, paint, spec.InlineFacts, PaddingLeft, flowY, contentWidth, anchorToTop: !hasBar, maxLines: factsMaxLines, scale: factScale,
                valueTypeface: InlineFactsTypeface(spec), verticalScale: InlineFactsVerticalScaleFor(spec), prose: spec.InlineFactsProse);
            truncated |= r.Truncated;
            factsTop = r.Top;
            flowY = r.Bottom + factLineHeight + 8f;
            contentBottom = r.Bottom;
        }
        if (spec.Facts.Count > 0)
        {
            // 併記のときは必ず下段なので、上から積む（帯を持つカードで両方を使う想定は無い）。
            bool stackTop = !hasBar || spec.InlineFacts.Count > 0;
            // 行数枠は開始位置から数え直す。上段（InlineFacts）が使った高さを差し引かないと、
            // 併記のカードで下段がフッタ線を越えてサイト名に重なる。
            float stackedAnchor = stackTop ? flowY : factsAnchor;
            int stackedMaxLines = hasBar
                ? factsMaxLines
                : Math.Max(1, (int)(((FooterLineY - FooterClearance) - stackedAnchor) / FactLineHeight) + 1);
            var r = DrawStackedFacts(canvas, paint, spec.Facts, PaddingLeft, stackedAnchor, anchorToTop: stackTop, maxLines: stackedMaxLines);
            truncated |= r.Truncated;
            if (spec.InlineFacts.Count == 0) factsTop = r.Top;
            contentBottom = Math.Max(contentBottom, r.Bottom);
        }

        // ── 帯グラフ（数と事実行のあいだの余白へ） ──
        if (spec.Bar.Count > 0)
        {
            float gapTop = y + 16f;
            float gapBottom = factsTop - 16f;
            float available = gapBottom - gapTop;

            // 見出しが 2 行に伸びると余白が痩せるため、帯の高さと凡例の有無を余白に合わせて畳む。
            // 事実行と重ならないことを最優先し、足りなければ凡例 → 帯の高さの順に譲る。
            bool hasCaption = !string.IsNullOrWhiteSpace(spec.BarCaption) || !string.IsNullOrWhiteSpace(spec.BarTotalLabel);
            if (hasCaption && available < BarMinHeight + BarCaptionHeight) hasCaption = false;
            float captionHeight = hasCaption ? BarCaptionHeight : 0f;
            float barHeight = Math.Clamp(available - captionHeight, BarMinHeight, BarHeight);
            float blockHeight = barHeight + captionHeight;

            float barTop = gapTop + Math.Max(0f, (available - blockHeight) / 3f);
            DrawFormatBar(canvas, paint, spec, PaddingLeft, barTop, contentWidth, barHeight, hasCaption);
        }

        return contentBottom;
    }

    /// <summary>
    /// 数も帯も持たない疎なカード（エピソード・楽曲など）の組み方。
    /// 「前置き → 見出し＋ピンク罫 → 補助行（放送日など）→ 流し込みの事実行 → 1 行 1 項目の事実行」を
    /// 上から置く。見出しを主役にして大きく組むぶん、下端（右下の注記の上）に収まらないことがあるので、
    /// 見出しの大きさと事実行の拡大率を候補の大きい順に試し、全部が収まる最初の組み合わせで描く。
    /// どれでも収まらなければ最小の組み合わせで描き、溢れた分は末尾から落ちる。
    /// 右上に透かしがあれば、その下から始める（透かしは薄いが、見出しが重なると読みにくい）。
    /// </summary>
    private float DrawSparseBody(SKCanvas canvas, SKPaint paint, OgCardSpec spec, float contentWidth, float watermarkBottom, SKTypeface titleTypeface)
    {
        const float kickerBaseline = 72f;
        bool hasKicker = !string.IsNullOrWhiteSpace(spec.Kicker) || !string.IsNullOrWhiteSpace(spec.KickerRight);
        if (hasKicker)
        {
            using var kickerFont = new SKFont(_emphasisTypeface, KickerFontSizeFor(spec));
            using var kickerRightFont = new SKFont(_bodyTypeface, 25f);
            float rightWidth = 0f;
            if (!string.IsNullOrWhiteSpace(spec.KickerRight))
            {
                paint.Color = Muted;
                rightWidth = Measure(kickerRightFont, spec.KickerRight);
                DrawText(canvas, spec.KickerRight, CardWidth - PaddingRight, kickerBaseline, SKTextAlign.Right, kickerRightFont, paint);
            }
            if (!string.IsNullOrWhiteSpace(spec.Kicker))
            {
                paint.Color = Foreground;
                float room = contentWidth - (rightWidth > 0f ? rightWidth + 24f : 0f);
                DrawText(canvas, Ellipsize(spec.Kicker, kickerFont, paint, room), PaddingLeft, kickerBaseline, SKTextAlign.Left, kickerFont, paint);
            }
        }

        float startY = hasKicker ? kickerBaseline : kickerBaseline - 34f;
        if (watermarkBottom > 0f) startY = Math.Max(startY, watermarkBottom - 36f);
        float floor = FooterLineY - FooterClearance;

        var rubyUnits = string.IsNullOrWhiteSpace(spec.TitleRubyHtml)
            ? new List<RubyUnit>()
            : ParseRubyUnits(spec.TitleRubyHtml);

        // 空きがあるときだけ載せる事実行は、標準の大きさ（見出しも事実行も先頭の候補）のまま下端に収まる分だけを、
        // 流し込みの下に別の段として足す。入らない分は捨てる（入れるために字を小さくしない）。
        if (spec.SupplementalFacts is { Count: > 0 } supplements)
        {
            var fitted = spec with { SupplementalFacts = null };
            for (int take = supplements.Count; take > 0; take--)
            {
                var candidate = spec with { SupplementalFacts = supplements.Take(take).ToList() };
                using var recorder = new SKPictureRecorder();
                var probe = recorder.BeginRecording(SKRect.Create(CardWidth, CardHeight));
                float bottom = DrawSparseContent(probe, paint, candidate, contentWidth, startY, SparseTitleSizeCandidates[0], SparseFactScaleCandidates[0], rubyUnits, titleTypeface, out bool truncated);
                recorder.EndRecording().Dispose();
                if (bottom <= floor && !truncated) { fitted = candidate; break; }
            }
            spec = fitted;
        }

        // 見出しの大きさと事実行の拡大率の組を、大きい順に試す。見出しの段 i に対して事実行は i+1 段目までを先に試し
        // （見出しだけ巨大で事実行が小さい組を避ける）、それで入らなければ見出しの段ごとに事実行を無制限に下げる
        // （長い曲名で見出しが小さくなっても、歌い手の字まで道連れに小さくしない）。事実行は切らずに全部載せる。
        // 1 行 1 項目の事実行だけを持つカード（作品の主要スタッフ）は、項目が多く行数で高さを使うので、事実行の拡大率を
        // 先に保ち、見出しのほうから小さくする（見出しだけ大きく、役職と人名が細かくなる組みを避ける）。
        bool stackedOnly = spec.Facts.Count > 0 && spec.InlineFacts.Count == 0;
        IEnumerable<(float TitleSize, float FactScale)> Candidates()
        {
            var t = SparseTitleSizeCandidates;
            var f = SparseFactScaleCandidates;
            if (stackedOnly)
            {
                foreach (var fs in f.Where(x => x <= 1.15f))
                    foreach (var ts in t) yield return (ts, fs);
                yield break;
            }
            for (int i = 0; i < t.Length; i++)
                for (int j = 0; j <= Math.Min(i + 1, f.Length - 1); j++) yield return (t[i], f[j]);
            for (int i = 0; i < t.Length; i++)
                for (int j = 0; j < f.Length; j++) yield return (t[i], f[j]);
        }
        // 文章（記事の要約）の最低行数は、まず守れる組みを探し、どの組みでも守れない（見出しが長い）ときだけ外して探し直す
        // （外さないと最小の組みに落ち、要約の字まで最小になる）。
        var passes = spec.InlineFactsProse ? new[] { true, false } : new[] { true };
        foreach (bool enforceProseMin in passes)
        foreach (var (titleSize, factScale) in Candidates())
        {
            using var recorder = new SKPictureRecorder();
            var probe = recorder.BeginRecording(SKRect.Create(CardWidth, CardHeight));
            float bottom = DrawSparseContent(probe, paint, spec, contentWidth, startY, titleSize, factScale, rubyUnits, titleTypeface, out bool truncated, enforceProseMin);
            recorder.EndRecording().Dispose();
            if (bottom > floor || truncated) continue;

            // 余った高さの半分だけ下げて、上下の空きを揃える。事実行（スタッフなど）があるカードは下端の注記に
            // 寄り過ぎないよう下げ幅に上限を置き、見出しと日付だけのカード（クレジット未収録の話など）は中央まで寄せる。
            bool hasFacts = spec.InlineFacts.Count > 0 || spec.Facts.Count > 0;
            float offset = Math.Min(hasFacts ? 48f : 160f, Math.Max(0f, (floor - bottom) / 2f));
            canvas.Save();
            canvas.Translate(0f, offset);
            float drawn = DrawSparseContent(canvas, paint, spec, contentWidth, startY, titleSize, factScale, rubyUnits, titleTypeface, out _, enforceProseMin);
            canvas.Restore();
            return drawn + offset;
        }
        return DrawSparseContent(canvas, paint, spec, contentWidth, startY, SparseTitleSizeCandidates[^1], SparseFactScaleCandidates[^1], rubyUnits, titleTypeface, out _);
    }

    /// <summary>
    /// 疎なカードの中身を、指定した見出しサイズと事実行の拡大率で描き、下端 Y を返す。
    /// <paramref name="truncated"/> は見出しか事実行が規定行数に収まらず末尾を落としたとき true。
    /// <paramref name="enforceProseMin"/> が true なら、文章の流し込みに最低の行数（<see cref="ProseMinLines"/>）が入らない組みも true にする。
    /// </summary>
    private float DrawSparseContent(
        SKCanvas canvas, SKPaint paint, OgCardSpec spec, float contentWidth, float y,
        float titleSize, float factScale, List<RubyUnit> rubyUnits, SKTypeface titleTypeface, out bool truncated, bool enforceProseMin = true)
    {
        truncated = false;
        float floor = FooterLineY - FooterClearance;
        var sizes = new[] { titleSize };

        y += 22f;
        if (spec.TitleTelopStyle && spec.TitleRubyProfile is { } telopProfile)
        {
            // エピソードのサブタイトル：テロップ画像と同じ描き方（作品の装飾が無ければ白い字に黒フチと影）で、
            // 決まった字の大きさの 1 行に描いて置く（どの回も仮想ボディの高さをそろえ、長い題は長体で収める）
            string html = string.IsNullOrWhiteSpace(spec.TitleRubyHtml) ? System.Net.WebUtility.HtmlEncode(spec.Title) : spec.TitleRubyHtml;
            y = DrawDecoratedTitle(canvas, html, spec.TitleFontFamily, telopProfile, y, contentWidth, DecoratedTitleSize);
        }
        else if (rubyUnits.Count > 0)
        {
            // 詰めた結果の書体（コンデンス版に差し替わることがある）と長体の率を、描画側へ渡す。
            SKTypeface fittedTypeface = titleTypeface;
            float scaleX = 1f;
            using (var baseFont = new SKFont(titleTypeface, titleSize))
            using (var rubyFont = new SKFont(_bodyTypeface, titleSize * RubySizeRatio))
            {
                // 振り仮名も地の文と同じ率で詰める（振り仮名だけ等幅のままだと、振り仮名のほうが広い字で地の文に空きができる）。
                CondenseToFit(baseFont, () =>
                {
                    rubyFont.ScaleX = baseFont.ScaleX;
                    return WrapRubyUnits(rubyUnits, baseFont, rubyFont, paint, contentWidth, 2).Count <= 1;
                });
                fittedTypeface = baseFont.Typeface ?? titleTypeface;
                scaleX = baseFont.ScaleX;
                rubyFont.ScaleX = scaleX;
                if (WrapRubyUnits(rubyUnits, baseFont, rubyFont, paint, contentWidth, TitleMaxLinesFor(spec) + 1).Count > TitleMaxLinesFor(spec))
                    truncated = true;
            }
            y = DrawRubyTitle(canvas, paint, rubyUnits, PaddingLeft, y, contentWidth, sizes, TitleMaxLinesFor(spec), fittedTypeface, scaleX, spec.TitleTelopStyle,
                spec.TitleTelopStyle ? spec.TitleRubyProfile : null);
        }
        else
        {
            using var titleFont = new SKFont(titleTypeface, titleSize);
            CondenseToFit(titleFont, () => WrapText(spec.Title, titleFont, paint, contentWidth, 2).Count <= 1);
            if (WrapText(spec.Title, titleFont, paint, contentWidth, TitleMaxLinesFor(spec) + 1).Count > TitleMaxLinesFor(spec))
                truncated = true;
            var titleLines = FitTitle(spec.Title, titleFont, paint, contentWidth, sizes, TitleMaxLinesFor(spec));
            paint.Color = Foreground;
            foreach (var line in titleLines)
            {
                y += titleFont.Size;
                if (spec.TitleTelopStyle) DrawTextTelop(canvas, line, PaddingLeft, y, SKTextAlign.Left, titleFont);
                else DrawTextOutlined(canvas, line, PaddingLeft, y, SKTextAlign.Left, titleFont, paint);
                y += titleFont.Size * (TitleLineHeightRatio - 1f);
            }
        }
        y = DrawTitleRule(canvas, paint, y, contentWidth);

        bool hasEpisodeTitle = !string.IsNullOrWhiteSpace(spec.EpisodeTitleRubyHtml);
        if (!string.IsNullOrWhiteSpace(spec.Subtitle))
        {
            // 補助行（放送日など）は事実行と同じ拡大率で、本文色より薄く。
            // サブタイトルの上に置く補助行（作品名と話数）は、サブタイトルの見出しなので等倍より小さくしない。
            float leadScale = hasEpisodeTitle ? Math.Max(1f, factScale) : factScale;
            using var leadFont = new SKFont(_bodyTypeface, 26f * leadScale);
            paint.Color = Muted;
            y += (hasEpisodeTitle ? 14f : 22f) + leadFont.Size;
            DrawText(canvas, Ellipsize(spec.Subtitle, leadFont, paint, contentWidth), PaddingLeft, y, SKTextAlign.Left, leadFont, paint);
        }

        // エピソードのサブタイトル（感想記事）。補助行（作品名と話数）の下に、エピソードのカードと同じ組み方で置く。
        y = DrawEpisodeTitle(canvas, paint, spec, y, contentWidth);

        float bottom = y;
        if (spec.InlineFacts.Count > 0)
        {
            // 文章は大きく組むと 1〜2 行しか入らず中身が伝わらないので、拡大率に上限を置いて行数を確保する。
            float inlineScale = spec.InlineFactsProse ? Math.Min(factScale, ProseMaxFactScale) : factScale;
            float lineHeight = FactLineHeight * inlineScale;
            float first = y + (hasEpisodeTitle ? 16f : 30f) * inlineScale + FactFontSize * inlineScale;
            // 文章（記事の要約）は「…」で切れるので、下に続く 1 行 1 項目の事実行のぶんの高さを先に空けておく
            // （空けないと要約が下端まで埋まり、事実行がはみ出してどの大きさでも収まらない扱いになる）。
            float reserve = spec.InlineFactsProse && spec.Facts.Count > 0
                ? lineHeight * 0.4f + 30f + FactFontSize + (spec.Facts.Count - 1) * FactLineHeight
                : 0f;
            int maxLines = Math.Max(1, (int)((floor - reserve - first) / lineHeight) + 1);
            // 文章は行数が少ないと中身が伝わらない。最低の行数が入らない組みは「収まらない」扱いにして、見出しのほうを小さくさせる。
            if (enforceProseMin && spec.InlineFactsProse && maxLines < ProseMinLines) truncated = true;
            // 行数は高さに入るだけ（歌い手が多いキャラクターソングも、字を小さくしてでも全員載せる）。
            var r = DrawInlineFacts(canvas, paint, spec.InlineFacts, PaddingLeft, first, contentWidth, anchorToTop: true, maxLines: maxLines, scale: inlineScale,
                valueTypeface: InlineFactsTypeface(spec), verticalScale: InlineFactsVerticalScaleFor(spec), prose: spec.InlineFactsProse);
            truncated |= r.Truncated;
            bottom = r.Bottom;
            y = r.Bottom + lineHeight * 0.4f;

            // 空きがあるときだけ載せる事実行（歌の演奏・エンジニアなど）。表のクレジットと区別できるよう、
            // 半行ぶん空けて別の段として流し込む。収まる分だけに絞ってある（DrawSparseBody）ので、切れたら「収まらない」扱い。
            if (spec.SupplementalFacts is { Count: > 0 } supplementalFacts)
            {
                float supplementFirst = y + lineHeight * 0.6f + FactFontSize * inlineScale;
                int supplementLines = Math.Max(1, (int)((floor - supplementFirst) / lineHeight) + 1);
                var s = DrawInlineFacts(canvas, paint, supplementalFacts, PaddingLeft, supplementFirst, contentWidth, anchorToTop: true, maxLines: supplementLines, scale: inlineScale,
                    valueTypeface: InlineFactsTypeface(spec), verticalScale: InlineFactsVerticalScaleFor(spec));
                truncated |= s.Truncated;
                bottom = s.Bottom;
                y = s.Bottom + lineHeight * 0.4f;
            }
        }
        if (spec.Facts.Count > 0)
        {
            // 1 行 1 項目の事実行（作品の主要スタッフなど）も、流し込みと同じ拡大率で組む。項目は落とさず、
            // 入り切らなければ「収まらない」扱いにして、見出しと事実行を小さい組みへ回す（下から役職が欠けないように）。
            // 流し込みの下に続くとき（記事のタグ）は等倍のまま。
            float stackScale = spec.InlineFacts.Count > 0 ? 1f : Math.Min(factScale, 1.15f);
            float first = y + 30f * stackScale + FactFontSize * stackScale;
            int maxLines = Math.Max(1, (int)((floor - first) / (FactLineHeight * stackScale)) + 1);
            var r = DrawStackedFacts(canvas, paint, spec.Facts, PaddingLeft, first, anchorToTop: true, maxLines: maxLines, scale: stackScale);
            truncated |= r.Truncated;
            bottom = Math.Max(bottom, r.Bottom);
        }
        return bottom;
    }

    /// <summary>
    /// 長体の下限と刻み（コンデンス版を持たない書体に使う）。見出しを折り返さずに済むなら、折り返すより先に
    /// 下限まで横幅を詰める。刻みを細かくして、必要な分だけ詰める（1 文字や記号 1 つだけが次の行へ落ちる組にしない）。
    /// </summary>
    private const float CondenseMin = 0.5f;
    private const float CondenseStep = 0.02f;

    /// <summary>
    /// 見出しが 1 行に収まるように <paramref name="font"/> を詰める。等幅で収まればそのまま true。
    /// 収まらなければ、書体にコンデンス版（<see cref="_condensedByHandle"/>）があれば広い順に書体を差し替えて試し、
    /// 無い書体は長体（<see cref="CondenseMin"/> まで刻みで）を試す。どれでも収まらなければ元の書体・等幅に戻して
    /// false を返す（呼び出し側が折り返しや級数の縮小に回す）。
    /// 収まるかどうかは <paramref name="fitsOnOneLine"/>（出力に使う折り返しそのもの）で判定するので、
    /// 幅の見積もりと実際の折り返しがずれて改行が出ることはない。判定はこのフォントで測ること。
    /// </summary>
    private bool CondenseToFit(SKFont font, Func<bool> fitsOnOneLine)
    {
        var baseTypeface = font.Typeface ?? throw new InvalidOperationException("書体の無いフォントです。");
        font.ScaleX = 1f;
        if (fitsOnOneLine()) return true;

        if (_condensedByHandle.TryGetValue(baseTypeface.Handle, out var variants))
        {
            foreach (var variant in variants)
            {
                font.Typeface = variant;
                if (fitsOnOneLine()) return true;
            }
            font.Typeface = baseTypeface;
            return false;
        }

        for (float scaleX = 1f - CondenseStep; scaleX >= CondenseMin - 0.0001f; scaleX -= CondenseStep)
        {
            font.ScaleX = scaleX;
            if (fitsOnOneLine()) return true;
        }
        font.ScaleX = 1f;
        return false;
    }

    /// <summary>
    /// 見出しの下に太いピンクの罫を引き、その下端 Y を返す。
    /// サイトの <c>h1</c> と同じ「1 本の罫でタイトル行を締める」規律をカードにも通す。
    /// </summary>
    private float DrawTitleRule(SKCanvas canvas, SKPaint paint, float titleBottom, float contentWidth)
    {
        float ruleTop = titleBottom + TitleRuleGap;
        paint.Color = AccentPink;
        canvas.DrawRect(SKRect.Create(PaddingLeft, ruleTop, contentWidth, TitleRuleHeight), paint);
        return ruleTop + TitleRuleHeight;
    }

    /// <summary>タグラインの字の大きさと、見出しの下端からの空き。見出しより一回り小さく組み、見出しに寄せて置く。</summary>
    private const float StatementFontSize = 48f;
    private const float StatementTopGap = 12f;

    /// <summary>
    /// ヒーロー調のカードの言葉（タグライン）を見出しのすぐ下に 1 行で描き、その下端 Y を返す。
    /// 指定の書体を立てたまま、見出し（濃ピンクのサイト名）と区別できるよう本文色で組む。幅に収まらなければ末尾を省略記号で切り詰める。
    /// </summary>
    private float DrawStatement(SKCanvas canvas, SKPaint paint, string statement, SKTypeface typeface, float y, float contentWidth)
    {
        string line = statement.Replace('\n', ' ').Trim();
        if (line.Length == 0) return y;

        using var font = new SKFont(typeface, StatementFontSize);
        paint.Color = Foreground;
        y += StatementTopGap + font.Size;
        DrawTextOutlined(canvas, Ellipsize(line, font, paint, contentWidth), PaddingLeft, y, SKTextAlign.Left, font, paint);
        return y;
    }

    /// <summary>
    /// 数の組を横に並べて描き、その下端 Y を返す。
    /// サイトの <c>.music-category-stats</c> と同じ語彙で、数字を大きくピンクの太字に、
    /// 単位とラベルを小さく添えて、視線が数へ行くようにする。
    /// 品番や尺のように「数の大小を語らない値」は分割せず 1 語として置く。
    /// </summary>
    private float DrawStats(SKCanvas canvas, SKPaint paint, IReadOnlyList<OgCardBadge> badges, float x, float top, float maxWidth, float scale = 1f)
    {
        using var labelFont = new SKFont(_bodyTypeface, StatLabelFontSize * scale);
        using var valueFont = new SKFont(_numberTypeface, StatValueFontSize * scale);
        using var unitFont = new SKFont(_bodyTypeface, StatUnitFontSize * scale);

        float baseline = top + StatValueFontSize * scale;
        float cursor = x;

        foreach (var badge in badges)
        {
            // 収まらない場合は次の行へ送る（ホームのように数を 8 個並べるカードがあるため）。
            // 値は数と単位の組に分ける（ふつうは 1 組。「24作 1109話」のように 2 組以上なら、組の間を少し空けて続ける）。
            var pairs = SplitCountValue(badge.Value);

            // 収まらない組は落とす（幅を測ってから描く）。
            float width = 0f;
            if (!string.IsNullOrWhiteSpace(badge.Label)) width += Measure(labelFont, badge.Label) + 10f;
            for (int i = 0; i < pairs.Count; i++)
            {
                if (i > 0) width += StatPairGap * scale;
                width += Measure(valueFont, pairs[i].Number);
                if (pairs[i].Unit.Length > 0) width += Measure(unitFont, pairs[i].Unit) + 3f;
            }
            if (badge.Fraction.Length > 0) width += Measure(unitFont, badge.Fraction);
            if (badge.Tail.Length > 0) width += Measure(labelFont, badge.Tail);

            // 意味のまとまりでの改行が指定されていれば、幅が余っていても行を起こす。
            if (badge.NewLine && cursor > x)
            {
                cursor = x;
                baseline += StatLineHeight * scale;
            }
            if (cursor + width > x + maxWidth)
            {
                if (cursor <= x) break;
                cursor = x;
                baseline += StatLineHeight * scale;
            }

            if (!string.IsNullOrWhiteSpace(badge.Label))
            {
                paint.Color = Muted;
                DrawText(canvas, badge.Label, cursor, baseline, SKTextAlign.Left, labelFont, paint);
                cursor += Measure(labelFont, badge.Label) + 10f;
            }

            for (int i = 0; i < pairs.Count; i++)
            {
                if (i > 0) cursor += StatPairGap * scale;
                paint.Color = AccentPink;
                DrawText(canvas, pairs[i].Number, cursor, baseline, SKTextAlign.Left, valueFont, paint);
                cursor += Measure(valueFont, pairs[i].Number);

                if (pairs[i].Unit.Length > 0)
                {
                    paint.Color = Muted;
                    cursor += 3f;
                    DrawText(canvas, pairs[i].Unit, cursor, baseline, SKTextAlign.Left, unitFont, paint);
                    cursor += Measure(unitFont, pairs[i].Unit);
                }
            }

            // 端数は数の一部なので色は数と同じまま、大きさだけ落として続ける。
            if (badge.Fraction.Length > 0)
            {
                paint.Color = AccentPink;
                DrawText(canvas, badge.Fraction, cursor, baseline, SKTextAlign.Left, unitFont, paint);
                cursor += Measure(unitFont, badge.Fraction);
            }

            // 閉じ括弧などの添え字はラベルと同じ体裁で置く。
            if (badge.Tail.Length > 0)
            {
                paint.Color = Muted;
                DrawText(canvas, badge.Tail, cursor, baseline, SKTextAlign.Left, labelFont, paint);
                cursor += Measure(labelFont, badge.Tail);
            }

            cursor += StatGap * scale;
        }

        return baseline + 8f;
    }

    /// <summary>描画の最小単位。行に流し込んだあと、行ごとに左から順に描く。</summary>
    /// <summary>流し込みの 1 断片。<paramref name="IsNote"/> はクレジットに無い補足（<see cref="OgCardNote"/>）で、小さい字で描く。</summary>
    private sealed record FactPiece(string Text, SKColor Color, bool IsLabel, float TrailingGap, bool IsNote = false);

    /// <summary>流し込みの補足の字の大きさ（値の字に対する比）。</summary>
    private const float InlineFactNoteScale = 0.72f;

    /// <summary>流し込みの補足の前に空ける間（拡大率 1 のとき）。</summary>
    private const float InlineFactNoteGap = 6f;

    /// <summary>
    /// ラベルと値の組を流し込んで描き、ブロックの上端・下端の Y と、収まり切らず末尾を落としたかを返す。
    /// ラベルを役職色・値を本文色に分けることで、羅列ではなく「役職 → 担当者」の対応として読ませる。
    ///
    /// <para>
    /// 折り返しは語の境目で行う。値は「、」「／」の直後で語に割り、ラベルと最初の語は同じ行に置く
    /// （ラベルだけが行末に残らないように）。1 語が行幅を超えるときだけ文字単位で折る。
    /// 氏名の中（姓と名のあいだの空白）では折らないので、1 人の名前が 2 行に割れて別人に見えることがない。
    /// 1 行に入らず中で折った項目の後ろには、ほかの項目を同じ行に続けず、次の項目は次の行の頭から始める
    /// （折った項目の 2 行目に別の役職が並ぶと、どこまでがどの役職の担当者か読めなくなるため）。
    /// </para>
    /// </summary>
    /// <param name="anchor">
    /// <paramref name="anchorToTop"/> が true なら 1 行目のベースライン、false なら最終行のベースライン。
    /// </param>
    /// <param name="anchorToTop">true で上から下へ、false で下から上へ積む。</param>
    /// <param name="maxLines">描画に使える行数。</param>
    /// <param name="scale">文字と行送りの拡大率（疎なカードで大きく組むため）。</param>
    private (float Top, float Bottom, bool Truncated) DrawInlineFacts(SKCanvas canvas, SKPaint paint, IReadOnlyList<OgCardFactLine> facts, float x, float anchor, float maxWidth, bool anchorToTop = false, int maxLines = InlineFactMaxLines, float scale = 1f, SKTypeface? valueTypeface = null, float verticalScale = 1f, bool prose = false)
    {
        using var labelFont = new SKFont(_labelTypeface, (FactFontSize - 4f) * scale);
        // 平体は、字の大きさを率だけ下げて横方向を同じ率で広げる（字幅はそのまま、高さだけ縮む）。
        using var valueFont = new SKFont(valueTypeface ?? _bodyTypeface, FactFontSize * scale * verticalScale) { ScaleX = 1f / verticalScale };
        // クレジットに無い補足（「（藤本 記子）」）は、値より小さい字で間を空けて描く。
        using var noteFont = new SKFont(valueTypeface ?? _bodyTypeface, FactFontSize * scale * verticalScale * InlineFactNoteScale) { ScaleX = 1f / verticalScale };
        float noteGap = InlineFactNoteGap * scale;
        float lineHeight = FactLineHeight * scale;
        float gap = InlineFactGap * scale;
        float RunWidth((string Text, bool IsNote) run) => run.IsNote ? noteGap + Measure(noteFont, run.Text) : Measure(valueFont, run.Text);

        var lines = new List<List<FactPiece>> { new() };
        // 行ごとの字下げ（1 行に入らない長い項目の 2 行目以降は、役職名の下まで戻さず値の始まりにそろえる）。
        var indents = new List<float> { 0f };
        float used = 0f;
        bool truncated = false;
        int limit = Math.Max(1, maxLines);
        // 直前の項目が 1 行に入らず中で折った項目なら、次の項目は次の行の頭から始める。
        bool previousWrapped = false;

        bool NewLine(float indent = 0f)
        {
            if (lines.Count >= limit) return false;
            lines.Add(new List<FactPiece>());
            indents.Add(indent);
            used = indent;
            return true;
        }

        foreach (var fact in facts)
        {
            // 項目の頭（ラベル）。
            var labelPieces = new List<FactPiece>();
            float labelWidth = 0f;
            if (fact.LabelParts.Count > 0)
            {
                foreach (var part in fact.LabelParts)
                {
                    var color = SKColor.TryParse(part.ColorHex, out var c) ? c : Muted;
                    labelPieces.Add(new FactPiece(part.Text, color, true, 0f));
                    labelWidth += Measure(labelFont, part.Text);
                }
                labelWidth += 8f;
            }
            else if (!string.IsNullOrWhiteSpace(fact.Label))
            {
                var color = SKColor.TryParse(fact.LabelColorHex, out var c) ? c : Muted;
                labelPieces.Add(new FactPiece(fact.Label, color, true, 0f));
                labelWidth = Measure(labelFont, fact.Label) + 8f;
            }

            // 項目（役職と担当者）は行をまたがない。1 行に入る項目はひとかたまりとして扱い、
            // 行末に入らなければ項目ごと次の行へ送る。1 行に入らないほど長い項目だけ、区切りで中を折る。
            // 値は本文と補足（クレジットに無い括弧）の断片に分けて測り、補足は割らずに 1 語として扱う。
            var runs = OgCardNote.Split(fact.Text);
            float valueWidth = runs.Sum(RunWidth);
            bool atomic = labelWidth + valueWidth <= maxWidth;
            // 文章は語に割らず、1 字ずつ折る（下の「1 語が行幅を超える」と同じ折り方）。
            var tokens = new List<(string Text, bool IsNote)>();
            foreach (var run in runs)
            {
                if (run.IsNote || atomic || prose) tokens.Add(run);
                else tokens.AddRange(SplitFactTokens(run.Text).Select(t => (t, false)));
            }
            // 1 行に入る項目は補足まで含めてひとかたまりなので、項目全体の幅で次の行へ送るかを決める。
            float firstTokenWidth = atomic ? valueWidth : (tokens.Count > 0 ? RunWidth(tokens[0]) : 0f);

            // 1 行に入らない長い項目（文章を除く）は行頭から始め、項目の中で折るときは値の始まり（ラベルの幅）へ字下げする。
            // 直前の項目を中で折ったときと、行の頭から始める印（StartsNewLine）のある項目も、次の行の頭から始める。
            float hang = atomic || prose ? 0f : labelWidth;
            if ((!atomic && !prose || previousWrapped || fact.StartsNewLine) && used > 0f)
            {
                if (!NewLine()) { truncated = true; break; }
            }
            // ラベルと最初の語（ひとかたまりの項目なら全体）が今の行に載らなければ、項目ごと次の行へ。
            else if (used > 0f && used + gap + labelWidth + firstTokenWidth > maxWidth)
            {
                if (!NewLine()) { truncated = true; break; }
            }
            if (used > 0f)
            {
                used += gap;
                lines[^1][^1] = lines[^1][^1] with { TrailingGap = gap };
            }
            for (int i = 0; i < labelPieces.Count; i++)
            {
                bool last = i == labelPieces.Count - 1;
                lines[^1].Add(labelPieces[i] with { TrailingGap = last ? 8f : 0f });
            }
            used += labelWidth;

            bool stop = false;
            foreach (var (rawToken, isNote) in tokens)
            {
                string token = rawToken;
                if (isNote)
                {
                    // 補足は行頭でなければ間を空けて小さい字で続ける。1 行に入らない長い項目のときだけ、入らなければ次の行の頭へ。
                    float noteWidth = Measure(noteFont, token);
                    if (!atomic && used > 0f && used + noteGap + noteWidth > maxWidth)
                    {
                        if (!NewLine(hang)) { truncated = true; stop = true; break; }
                    }
                    if (used > 0f && lines[^1].Count > 0)
                    {
                        lines[^1][^1] = lines[^1][^1] with { TrailingGap = lines[^1][^1].TrailingGap + noteGap };
                        used += noteGap;
                    }
                    lines[^1].Add(new FactPiece(token, Muted, false, 0f, IsNote: true));
                    used += noteWidth;
                    continue;
                }
                float width = Measure(valueFont, token);
                if (used > 0f && used + width > maxWidth && width <= maxWidth - hang)
                {
                    if (!NewLine(hang)) { truncated = true; stop = true; break; }
                    // 区切りの直後に続く空白（「, 」の空白など）は行頭に残さない。
                    token = token.TrimStart(' ');
                    width = Measure(valueFont, token);
                }
                if (width > maxWidth - hang || (prose && used + width > maxWidth))
                {
                    // 区切りの無い 1 語が行幅を超える（か、文章）。文字単位で折るしかない。
                    string remaining = token;
                    while (remaining.Length > 0)
                    {
                        string chunk = TakeFittingPrefix(remaining, valueFont, paint, maxWidth - used, prose);
                        if (chunk.Length == 0)
                        {
                            if (NewLine(hang)) continue;
                            if (prose)
                            {
                                // 文章は最後の行の末尾を「…」に替えて切る（字を小さくして詰め込むより読める）。
                                EllipsizeLastLine(lines[^1], labelFont, valueFont, noteFont, paint, maxWidth);
                                stop = true;
                                break;
                            }
                            truncated = true; stop = true; break;
                        }
                        lines[^1].Add(new FactPiece(chunk, Foreground, false, 0f));
                        used += Measure(valueFont, chunk);
                        remaining = remaining[chunk.Length..];
                        if (remaining.Length == 0) break;
                        // 残りがあるなら、ここが折る位置。行に残った幅へ続きを詰めず（禁則で手前へ戻した字が元の行に戻ってしまう）、必ず次の行へ送る。
                        // 文章は、折った位置に続く空白を次の行の頭に残さない。
                        if (prose) remaining = remaining.TrimStart(' ');
                        if (NewLine(hang)) continue;
                        if (prose) EllipsizeLastLine(lines[^1], labelFont, valueFont, noteFont, paint, maxWidth);
                        else truncated = true;
                        stop = true;
                        break;
                    }
                    if (stop) break;
                    continue;
                }
                lines[^1].Add(new FactPiece(token, Foreground, false, 0f));
                used += width;
            }
            if (stop) break;
            previousWrapped = !atomic && !prose;
        }

        var (top, bottom) = FinishInlineFacts(canvas, paint, lines, indents, labelFont, valueFont, noteFont, x, anchor, anchorToTop, lineHeight);
        return (top, bottom, truncated);
    }

    /// <summary>文章の流し込みで、最後の行の末尾を「…」に替える（「…」が入るまで末尾の字を落とす）。</summary>
    private void EllipsizeLastLine(List<FactPiece> line, SKFont labelFont, SKFont valueFont, SKFont noteFont, SKPaint paint, float maxWidth)
    {
        int last = line.FindLastIndex(p => !p.IsLabel && !p.IsNote);
        if (last < 0) return;
        float others = 0f;
        for (int i = 0; i < line.Count; i++)
            if (i != last) others += Measure(line[i].IsLabel ? labelFont : line[i].IsNote ? noteFont : valueFont, line[i].Text) + line[i].TrailingGap;
        string text = line[last].Text.TrimEnd('…', ' ');
        while (text.Length > 0 && others + Measure(valueFont, text + "…") > maxWidth) text = text[..^1];
        line[last] = line[last] with { Text = text + "…" };
    }

    /// <summary>値を折り返しの単位（語）に割る。「、」「／」の直後で切り、区切り文字は前の語に付ける。</summary>
    private static List<string> SplitFactTokens(string text)
    {
        var tokens = new List<string>();
        if (string.IsNullOrEmpty(text)) return tokens;
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (!IsFactBreakPoint(text, i)) continue;
            tokens.Add(text[start..(i + 1)]);
            start = i + 1;
        }
        if (start < text.Length) tokens.Add(text[start..]);
        return tokens;
    }

    /// <summary>
    /// 指定幅に収まる最長の先頭部分を返す。切れ目が行頭禁則文字に当たる場合は、次の行の頭が禁則でなくなるまで手前で切る。
    /// 1 文字も入らない場合は空文字（呼び出し側が改行する合図）。
    /// </summary>
    /// <param name="prose">
    /// 文章として折るか。true なら説明文・リード文（<see cref="WrapText"/> の文章の折り方）と同じ位置で切る
    /// （行頭禁則の字の前・開き括弧の後ろ・欧文の単語の途中・数と単位の間を避ける）。
    /// </param>
    private string TakeFittingPrefix(string text, SKFont font, SKPaint paint, float maxWidth, bool prose = false)
    {
        if (maxWidth <= 0f) return "";
        if (Measure(font, text) <= maxWidth) return text;

        int take = 0;
        for (int i = 1; i <= text.Length; i++)
        {
            if (Measure(font, text[..i]) > maxWidth) break;
            take = i;
        }
        if (take == 0) return "";

        if (take >= text.Length) return text;

        if (prose)
        {
            // 溢れた字の前から順に遡り、折ってよい最初の位置で切る。行の 4 割より前にしか無ければ、溢れた字の前で切る。
            int at = LastProseBreak(text[..(take + 1)]);
            return text[..(at < (take + 1) * 0.4f ? take : at)];
        }

        // 次の行の頭が禁則文字にならないよう戻す。「！』」のように禁則の文字が続くときは、禁則でなくなるまで繰り返す。
        while (take > 1 && LineStartForbidden.Contains(text[take])) take--;
        return text[..take];
    }

    /// <summary>流し込み済みの行を描き、ブロック上端の Y を返す。</summary>
    private (float Top, float Bottom) FinishInlineFacts(
        SKCanvas canvas, SKPaint paint, List<List<FactPiece>> lines, List<float> indents,
        SKFont labelFont, SKFont valueFont, SKFont noteFont, float x, float anchor, bool anchorToTop, float lineHeight)
    {
        if (lines.Count > 0 && lines[^1].Count == 0) { lines.RemoveAt(lines.Count - 1); indents.RemoveAt(indents.Count - 1); }
        if (lines.Count == 0) return (anchor, anchor);

        float firstBaseline = anchorToTop ? anchor : anchor - (lines.Count - 1) * lineHeight;
        for (int i = 0; i < lines.Count; i++)
        {
            float baseline = firstBaseline + i * lineHeight;
            float cursor = x + indents[i];
            foreach (var piece in lines[i])
            {
                var font = piece.IsLabel ? labelFont : piece.IsNote ? noteFont : valueFont;
                paint.Color = piece.Color;
                DrawText(canvas, piece.Text, cursor, baseline, SKTextAlign.Left, font, paint);
                cursor += Measure(font, piece.Text) + piece.TrailingGap;
            }
        }
        return (firstBaseline - valueFont.Size, firstBaseline + (lines.Count - 1) * lineHeight);
    }

    /// <summary>
    /// 1 行 1 項目で積むファクト行を描き、ブロック上端の Y を返す。
    /// <see cref=OgCardFactLine.SubText/> を持つ項目は 2 行を使い、続きは値の左端へ字下げして揃える。
    /// </summary>
    /// <param name="anchor">
    /// <paramref name="anchorToTop"/> が true なら 1 行目のベースライン、false なら最終行のベースライン。
    /// </param>
    /// <param name="anchorToTop">true で上から下へ、false で下から上へ積む。</param>
    /// <param name="maxLines">描画に使える行数（項目数ではなく行数）。</param>
    /// <param name="scale">字の大きさと行送りの拡大率（疎の組みで、全項目が入るまで下げる）。</param>
    private (float Top, float Bottom, bool Truncated) DrawStackedFacts(SKCanvas canvas, SKPaint paint, IReadOnlyList<OgCardFactLine> facts, float x, float anchor, bool anchorToTop = false, int maxLines = FactMaxLines, float scale = 1f)
    {
        using var labelFont = new SKFont(_labelTypeface, (FactFontSize - 3f) * scale);
        // 数で始まるラベル（記念日カレンダーの「2005年」など）は役職名ではなく数なので、ラベルの書体ではなく数字の書体で組む。
        using var numericLabelFont = new SKFont(_numberTypeface, (FactFontSize - 3f) * scale);
        using var valueFont = new SKFont(_bodyTypeface, FactFontSize * scale);
        using var subFont = new SKFont(_bodyTypeface, (FactFontSize - 3f) * scale);
        float lineHeight = FactLineHeight * scale;
        static bool IsNumericLabel(string label) => label.Length > 0 && char.IsDigit(label[0]);
        SKFont LabelFontFor(string label) => IsNumericLabel(label) ? numericLabelFont : labelFont;

        // 続き行の字下げ量は最も広いラベルに合わせる。値の左端が縦に揃うので、
        // 2 段に割れた項目も 1 つのまとまりとして読める。
        float widestLabel = facts
            .Where(f => !string.IsNullOrWhiteSpace(f.Label))
            .Select(f => Measure(LabelFontFor(f.Label), f.Label))
            .DefaultIfEmpty(0f)
            .Max();
        // 項目の並び（Items）を持つ組みは、見出しが役職名で長さがまちまちになる。長い役職名 1 つに値の幅を取られないよう、
        // 見出しの幅に上限を置き、超える見出しは長体で（足りなければ末尾を省いて）上限に収める。
        float labelCap = facts.Any(f => f.Items is not null) ? FactItemsLabelMaxWidth * scale : float.MaxValue;
        float indent = Math.Min(widestLabel, labelCap) + 14f;
        // 続き行はさらに一段深く落とす。値の左端に揃えるだけだと「同じ項目の続き」に見えず、
        // 別の項目が始まったように読めてしまう。
        float continuationIndent = indent + StackedContinuationIndent;

        // 先に描画行を組む（1 項目が値の折り返しと続き行で複数行を使うので、上限は行単位で数える）。
        // 行は「字下げ量・ラベル（先頭行のみ）・本文・従属級数か」の 4 点で表す。
        var rendered = new List<(float Indent, OgCardFactLine? Head, string Text, bool IsSub)>();
        int limit = Math.Max(1, maxLines);
        bool truncated = false;
        foreach (var fact in facts)
        {
            // 値はラベルの右に流し、入りきらない分は値の左端へ揃えて折り返す。
            // 折り返しは項目の区切り（読点・スラッシュ・空白）でのみ起こすので、氏名や社名が途中で割れない。
            var valueLines = fact.Items is null
                ? WrapFactValue(OgCardNote.Strip(fact.Text), valueFont, paint, CardWidth - PaddingRight - (x + indent))
                : FitFactItems(fact, valueFont, paint, CardWidth - PaddingRight - (x + indent),
                    Math.Min(limit, facts.Count == 1 ? FactItemsMaxLinesAlone : FactItemsMaxLines));
            var subLines = string.IsNullOrWhiteSpace(fact.SubText)
                ? new List<string>()
                : WrapFactValue(fact.SubText, subFont, paint, CardWidth - PaddingRight - (x + continuationIndent));

            // 項目は途中で切らない。丸ごと入らないなら、その項目からは載せない。
            if (rendered.Count + valueLines.Count + subLines.Count > limit) { truncated = true; break; }

            for (int i = 0; i < valueLines.Count; i++)
                rendered.Add((0f, i == 0 ? fact : null, valueLines[i], false));
            foreach (var line in subLines)
                rendered.Add((continuationIndent, null, line, true));
        }
        if (rendered.Count == 0) return (anchor, anchor, truncated);

        float firstBaseline = anchorToTop ? anchor : anchor - (rendered.Count - 1) * lineHeight;
        for (int i = 0; i < rendered.Count; i++)
        {
            float baseline = firstBaseline + i * lineHeight;
            var (lineIndent, head, text, isSub) = rendered[i];
            float cursor = x + lineIndent;

            if (isSub)
            {
                paint.Color = Muted;
                DrawText(canvas, text, cursor, baseline, SKTextAlign.Left, subFont, paint);
                continue;
            }

            if (head is not null && !string.IsNullOrWhiteSpace(head.Label))
            {
                paint.Color = SKColor.TryParse(head.LabelColorHex, out var labelColor) ? labelColor : Muted;
                var headFont = LabelFontFor(head.Label);
                string headText = head.Label;
                float headWidth = Measure(headFont, headText);
                if (headWidth > labelCap)
                {
                    headFont.ScaleX = Math.Max(FactItemsLabelCondenseMin, labelCap / headWidth);
                    headText = Ellipsize(headText, headFont, paint, labelCap);
                }
                DrawText(canvas, headText, cursor, baseline, SKTextAlign.Left, headFont, paint);
                headFont.ScaleX = 1f;
            }
            // ラベルの有無に関わらず値の左端は揃える。折り返した続き行も同じ位置から始まるので、
            // 1 項目が何行に伸びても「どこからどこまでが 1 項目か」が縦の揃いで読める。
            paint.Color = Foreground;
            DrawText(canvas, text, x + indent, baseline, SKTextAlign.Left, valueFont, paint);
        }
        return (firstBaseline - valueFont.Size, firstBaseline + (rendered.Count - 1) * lineHeight, truncated);
    }

    /// <summary>
    /// 事実行の値を、与えられた幅に収まる行へ割る。
    /// 割り位置は項目の区切り（読点・中黒・スラッシュ）の直後のみ。
    /// 空白は割り位置に含めない——日本語の氏名は姓名のあいだを空白で区切るため、
    /// そこで折ると 1 人の名前が 2 行に割れて別人に見える。
    /// 区切りが無い長大な 1 語だけは例外的に文字単位で折る（それ以外に収める手段が無いため）。
    /// </summary>
    private List<string> WrapFactValue(string text, SKFont font, SKPaint paint, float maxWidth)
    {
        var lines = new List<string>();
        if (string.IsNullOrEmpty(text)) return lines;

        int start = 0;
        while (start < text.Length)
        {
            if (Measure(font, text.AsSpan(start)) <= maxWidth)
            {
                lines.Add(text[start..]);
                break;
            }

            // 収まる範囲でいちばん後ろの区切り位置を探す。
            int lastBreak = -1;
            for (int i = start; i < text.Length; i++)
            {
                if (Measure(font, text.AsSpan(start, i - start + 1)) > maxWidth) break;
                if (IsFactBreakPoint(text, i)) lastBreak = i;
            }

            if (lastBreak >= start)
            {
                lines.Add(text[start..(lastBreak + 1)]);
                start = lastBreak + 1;
                // 区切りの直後に続く空白は行頭に残さない。
                while (start < text.Length && text[start] == ' ') start++;
                continue;
            }

            // 区切りが無い（＝1 語が幅を超えている）。文字単位で折るしかない。
            // 次の行の頭が行頭禁則の字（閉じ括弧・感嘆符・小書きの仮名など）になるときは、その前の字ごと次の行へ送る。
            int fit = start;
            while (fit < text.Length && Measure(font, text.AsSpan(start, fit - start + 1)) <= maxWidth) fit++;
            if (fit == start) fit = start + 1;
            while (fit < text.Length && fit - start > 1 && LineStartForbidden.Contains(text[fit])) fit--;
            lines.Add(text[start..fit]);
            start = fit;
        }
        return lines;
    }

    /// <summary>項目の並び（<see cref="OgCardFactLine.Items"/>）を持つ事実行 1 項目が使える行数。</summary>
    private const int FactItemsMaxLines = 2;

    /// <summary>事実行がその 1 項目だけのときに使える行数（ほかの項目と場所を分け合わないので、多めに並べる）。</summary>
    private const int FactItemsMaxLinesAlone = 4;

    /// <summary>項目の並びを持つ組みでの見出しの幅の上限（等倍のとき）。</summary>
    private const float FactItemsLabelMaxWidth = 270f;

    /// <summary>上限を超える見出しを収めるときの長体の下限（横幅の率）。これでも収まらなければ末尾を省く。</summary>
    private const float FactItemsLabelCondenseMin = 0.6f;

    /// <summary>
    /// 項目の並び（<see cref="OgCardFactLine.Items"/>）を、<paramref name="maxLines"/> 行に入るだけ先頭から並べて行に割る。
    /// 入りきらない項目があるとき（と、渡された時点で続きがあるとき）は末尾に「ほか」と添える。
    /// 行は項目の切れ目でだけ折る（作品名や曲名の中の読点・中黒では折らない）。1 項目だけで 1 行を超えるときに限り、その項目の中で折る。
    /// 1 項目だけでも行数を超えるときは、その 1 項目を行数の上限で切る。
    /// </summary>
    private List<string> FitFactItems(OgCardFactLine fact, SKFont font, SKPaint paint, float maxWidth, int maxLines)
    {
        var items = fact.Items!;
        string separator = fact.ItemsSeparator ?? "";
        for (int count = items.Count; count >= 1; count--)
        {
            bool more = fact.ItemsHaveMore || count < items.Count;
            var lines = new List<string>();
            string current = "";
            for (int i = 0; i < count; i++)
            {
                // 区切りは前の項目の後ろに付けて送り、「ほか」は最後の項目と同じ行に置く。
                string piece = items[i] + (i < count - 1 ? separator : more ? " ほか" : "");
                if (Measure(font, current + piece) <= maxWidth)
                {
                    current += piece;
                    continue;
                }
                if (current.Length > 0) lines.Add(current);
                var wrapped = WrapFactValue(piece, font, paint, maxWidth);
                lines.AddRange(wrapped.Take(wrapped.Count - 1));
                current = wrapped.Count > 0 ? wrapped[^1] : "";
            }
            if (current.Length > 0) lines.Add(current);
            if (lines.Count <= maxLines) return lines;
            if (count == 1) return lines.Take(maxLines).ToList();
        }
        return new List<string>();
    }

    /// <summary>事実行を折ってよい文字（この文字の直後で改行する）。項目そのものの区切りだけを許す。</summary>
    private static bool IsFactBreakPoint(string text, int i)
    {
        char c = text[i];
        // 半角コンマは、数字に挟まれた千桁の区切り（「1,728円」）では折らない。
        if (c == ',') return !(i + 1 < text.Length && char.IsDigit(text[i + 1]) && i > 0 && char.IsDigit(text[i - 1]));
        return c is '、' or '，' or '・' or '／' or '/';
    }

    /// <summary>
    /// 尺構成の帯グラフを描く。区画幅は秒数の比で決まるが、極端に短いパート（提供クレジット 15 秒など）が
    /// 消えないよう最小幅を保証し、その分を余裕のある区画から比例配分で差し引く。
    /// </summary>
    /// <param name="barHeight">帯の高さ。余白に応じて呼び出し側が縮める。</param>
    /// <param name="withCaption">尺の凡例と総尺を帯の下に描くか。余白が足りない場合は false で呼ばれる。</param>
    private void DrawFormatBar(SKCanvas canvas, SKPaint paint, OgCardSpec spec, float x, float top, float width, float barHeight, bool withCaption)
    {
        var widths = ComputeSegmentWidths(spec.Bar, width);

        using var segmentFont = new SKFont(_bodyTypeface, 19f);
        float cursor = x;
        for (int i = 0; i < spec.Bar.Count; i++)
        {
            var segment = spec.Bar[i];
            float segWidth = widths[i];
            var rect = SKRect.Create(cursor, top, segWidth, barHeight);

            paint.Color = SKColor.TryParse(segment.ColorHex, out var color) ? color : BarFallback;
            canvas.DrawRect(rect, paint);

            if (segment.Hatched) DrawHatch(canvas, paint, rect);

            // 区画の仕切り。淡色どうしが隣接しても切れ目が見えるように白い細線を入れる。
            if (i > 0)
            {
                paint.Color = BarDivider;
                canvas.DrawRect(SKRect.Create(cursor, top, 1.5f, barHeight), paint);
            }

            // ラベルは収まる幅の区画にだけ入れる（サイト本体の帯グラフと同じ判断）。
            if (segWidth >= BarLabelMinWidth && !string.IsNullOrWhiteSpace(segment.Label)
                && Measure(segmentFont, segment.Label) <= segWidth - 12f)
            {
                paint.Color = BarLabel;
                DrawText(canvas, segment.Label, cursor + segWidth / 2f, top + barHeight / 2f + 7f, SKTextAlign.Center, segmentFont, paint);
            }

            cursor += segWidth;
        }

        // 外枠。
        paint.Color = Hairline;
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = 1.5f;
        canvas.DrawRect(SKRect.Create(x, top, width, barHeight), paint);
        paint.Style = SKPaintStyle.Fill;

        // 帯の下段：左に尺の凡例、右に総尺。幅の狭い区画のラベルはここで補う。
        if (withCaption && (!string.IsNullOrWhiteSpace(spec.BarCaption) || !string.IsNullOrWhiteSpace(spec.BarTotalLabel)))
        {
            using var captionFont = new SKFont(_bodyTypeface, 21f);
            float baseline = top + barHeight + 26f;
            float totalWidth = 0f;
            paint.Color = Muted;
            if (!string.IsNullOrWhiteSpace(spec.BarTotalLabel))
            {
                totalWidth = Measure(captionFont, spec.BarTotalLabel);
                DrawText(canvas, spec.BarTotalLabel, x + width, baseline, SKTextAlign.Right, captionFont, paint);
            }
            if (!string.IsNullOrWhiteSpace(spec.BarCaption))
            {
                float room = width - (totalWidth > 0f ? totalWidth + 24f : 0f);
                DrawText(canvas, Ellipsize(spec.BarCaption, captionFont, paint, room), x, baseline, SKTextAlign.Left, captionFont, paint);
            }
        }
    }

    /// <summary>
    /// 帯グラフ各区画のピクセル幅を求める。まず秒数比で割り付け、最小幅に満たない区画を最小幅へ引き上げ、
    /// 増えたぶんを余裕のある区画から比例配分で回収して総幅を合わせる。
    /// </summary>
    private static float[] ComputeSegmentWidths(IReadOnlyList<OgCardBarSegment> segments, float totalWidth)
    {
        var widths = new float[segments.Count];
        int totalSeconds = segments.Sum(s => Math.Max(s.Seconds, 1));

        for (int i = 0; i < segments.Count; i++)
            widths[i] = totalWidth * Math.Max(segments[i].Seconds, 1) / totalSeconds;

        float deficit = 0f;
        float surplusPool = 0f;
        for (int i = 0; i < widths.Length; i++)
        {
            if (widths[i] < BarMinSegmentWidth)
            {
                deficit += BarMinSegmentWidth - widths[i];
                widths[i] = BarMinSegmentWidth;
            }
            else
            {
                surplusPool += widths[i] - BarMinSegmentWidth;
            }
        }
        if (deficit > 0f && surplusPool > 0f)
        {
            for (int i = 0; i < widths.Length; i++)
            {
                if (widths[i] <= BarMinSegmentWidth) continue;
                widths[i] -= deficit * (widths[i] - BarMinSegmentWidth) / surplusPool;
            }
        }
        return widths;
    }

    /// <summary>CM 枠を表す斜線ハッチを区画内に引く。</summary>
    private static void DrawHatch(SKCanvas canvas, SKPaint paint, SKRect rect)
    {
        canvas.Save();
        canvas.ClipRect(rect);
        paint.Color = HatchLine;
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = 2f;
        for (float offset = -rect.Height; offset < rect.Width + rect.Height; offset += 10f)
            canvas.DrawLine(rect.Left + offset, rect.Bottom, rect.Left + offset + rect.Height, rect.Top, paint);
        paint.Style = SKPaintStyle.Fill;
        canvas.Restore();
    }

    // ════════════════════════════════ 共通パーツ ════════════════════════════════

    /// <summary>
    /// フッタ（罫線 + サイト名 + 右メタ）。組み方によらず同じ位置に出す。
    /// サイト名だけはブランド書体（Kiwi Maru）で描く——サイトがヘッダ・フッタのワードマークにのみ
    /// この書体を使っている運用に合わせ、カードでも「ここだけ」に限定する。
    /// </summary>
    private void DrawFooter(SKCanvas canvas, SKPaint paint, OgCardSpec spec, float contentWidth)
    {
        // 左下は X が重ねるぶんを空けるので、右下に寄せる。幅はその空きを除いた分まで。
        float room = CardWidth - PaddingRight - (BandWidth + CaptionSafeWidth) - 16f;

        using (var brandFont = new SKFont(_brandTypeface, 26f))
        {
            paint.Color = Foreground;
            DrawText(canvas, Ellipsize(_brandLabel, brandFont, paint, room), CardWidth - PaddingRight, FooterTextBaseline, SKTextAlign.Right, brandFont, paint);
        }

        // 注記は基準点（MetaLeft）を優先し、無ければ右メタ。
        string note = !string.IsNullOrWhiteSpace(spec.MetaLeft) ? spec.MetaLeft : spec.MetaRight;
        if (!string.IsNullOrWhiteSpace(note))
        {
            using var metaFont = new SKFont(_bodyTypeface, 22f);
            paint.Color = Muted;
            DrawText(canvas, Ellipsize(note, metaFont, paint, room), CardWidth - PaddingRight, FooterNoteBaseline, SKTextAlign.Right, metaFont, paint);
        }
    }

    // ════════════════════════════════ 色帯・透かし ════════════════════════════════

    /// <summary>透かしの文字サイズの上限と下限、上端の位置。</summary>
    private const float WatermarkMaxSize = 128f;
    /// <summary>プロフィール組み（人物・キャラクター）の透かしの上限。見出しを透かしの下に置くぶん小さく。</summary>
    private const float WatermarkProfileMaxSize = 96f;
    private const float WatermarkMinSize = 44f;
    private const float WatermarkTop = 14f;

    /// <summary>種別の色（<see cref="OgCardSpec.BandColorHex"/>）。指定が無いか読めなければアクセントのピンク。</summary>
    private SKColor BandColor(OgCardSpec spec)
        => SKColor.TryParse(spec.BandColorHex, out var c) ? c : AccentPink;

    /// <summary>
    /// 色帯・透かしのグラデーション（<see cref="OgCardSpec.BandGradient"/>）を、<paramref name="from"/> から <paramref name="to"/> へ塗るシェーダーにする。
    /// 不透明度は全色 <paramref name="alpha"/>。グラデーションが無いか読めなければ null（1 色で塗る）。
    /// </summary>
    private static SKShader? BandGradientShader(OgCardSpec spec, SKPoint from, SKPoint to, byte alpha = 0xff)
    {
        if (!PrecureDataStars.Data.Text.KeyColorGradient.TryParse(spec.BandGradient, out var stops)) return null;
        return SKShader.CreateLinearGradient(
            from, to,
            stops.Select(st => new SKColor(st.R, st.G, st.B, alpha)).ToArray(),
            stops.Select(st => st.Position).ToArray(),
            SKShaderTileMode.Clamp);
    }

    /// <summary>左端の色帯。カードの種別を色で見分けるための帯で、全カードに描く。グラデーションのプリキュアは上から下へ塗る。</summary>
    private void DrawBand(SKCanvas canvas, OgCardSpec spec)
    {
        using var shader = BandGradientShader(spec, new SKPoint(0f, 0f), new SKPoint(0f, CardHeight));
        using var paint = new SKPaint { Color = BandColor(spec), Shader = shader };
        canvas.DrawRect(SKRect.Create(0f, 0f, BandWidth, CardHeight), paint);
    }

    /// <summary>
    /// 右上の透かし。種別の色を薄く（不透明度 2 割弱）敷いた大きな文字で、縮小表示でも「何のカードか」が形で伝わるようにする。
    /// 本文より先に描くので、本文の文字は透かしの上に乗る。
    /// 主の文字（<see cref="OgCardSpec.Watermark"/>）は右端に揃え、幅に収まる最大のサイズにする。
    /// 収まらない長い文字列（作品名など）は、作品名の切れ目で 2〜3 行に折る。
    /// 脇の文字（<see cref="OgCardSpec.WatermarkAside"/>）は主の左に一回り小さく置き、上端を主に揃えて同じ要領で折る。
    /// </summary>
    /// <returns>透かしが占める下端の Y（透かしが無ければ 0）。本文を透かしの下から始めるために使う。</returns>
    private float DrawWatermark(SKCanvas canvas, OgCardSpec spec)
    {
        if (string.IsNullOrWhiteSpace(spec.Watermark)) return 0f;

        using var paint = new SKPaint { IsAntialias = true, Color = BandColor(spec).WithAlpha(0x58) };
        float contentWidth = CardWidth - PaddingLeft - PaddingRight;
        bool hasAside = !string.IsNullOrWhiteSpace(spec.WatermarkAside);
        float mainMaxWidth = contentWidth * (hasAside ? 0.42f : 0.66f);

        // 見出しが透かしのすぐ下に来る組み（プロフィール・ヒーロー調・数を持つ高密度）は、透かしを一回り小さくする。
        // 疎な組み（エピソード・歌）だけ、見出しの横に大きく置く。
        bool compact = spec.IsProfile || spec.HeroVoice || spec.Badges.Count > 0 || spec.Bar.Count > 0;
        using var mainFont = new SKFont(_watermarkTypeface, compact ? WatermarkProfileMaxSize : WatermarkMaxSize);
        var mainLines = FitWatermark(spec.Watermark, mainFont, paint, mainMaxWidth, maxLines: hasAside ? 1 : 3);
        float mainWidth = mainLines.Max(l => Measure(mainFont, l));
        float lineHeight = mainFont.Size * 1.08f;
        float baseline = WatermarkTop + mainFont.Size * 0.92f;
        float right = CardWidth - PaddingRight;
        // グラデーションのプリキュアは、主の文字の左端から右端へ同じ薄さで塗る。
        using var gradientShader = BandGradientShader(spec, new SKPoint(right - mainWidth, 0f), new SKPoint(right, 0f), 0x58);
        if (gradientShader is not null) paint.Shader = gradientShader;
        foreach (var line in mainLines)
        {
            DrawText(canvas, line, right, baseline, SKTextAlign.Right, mainFont, paint);
            baseline += lineHeight;
        }
        float bottom = baseline - lineHeight + mainFont.Size * 0.2f;

        if (!hasAside) return bottom;

        // 脇の文字。主の左に、主の 36%（下限 28px）の大きさで、残り幅へ折る。
        using var asideFont = new SKFont(_watermarkTypeface, Math.Max(28f, mainFont.Size * 0.36f));
        float asideRight = right - mainWidth - 28f;
        // 左上の前置き（種別など）と重ならないよう、前置きの幅ぶんは脇の幅から除く。
        float asideLeft = PaddingLeft;
        if (!string.IsNullOrWhiteSpace(spec.Kicker))
        {
            using var kickerFont = new SKFont(spec.HeroVoice ? _brandTypeface : _emphasisTypeface, KickerFontSizeFor(spec));
            asideLeft += Measure(kickerFont, spec.Kicker) + 24f;
        }
        float asideMaxWidth = Math.Max(120f, asideRight - asideLeft);
        var asideLines = FitWatermark(spec.WatermarkAside, asideFont, paint, asideMaxWidth, maxLines: 3);
        float asideBaseline = WatermarkTop + asideFont.Size * 0.95f;
        foreach (var line in asideLines)
        {
            DrawText(canvas, line, asideRight, asideBaseline, SKTextAlign.Right, asideFont, paint);
            asideBaseline += asideFont.Size * 1.2f;
        }
        return Math.Max(bottom, asideBaseline - asideFont.Size * 1.2f + asideFont.Size * 0.2f);
    }

    /// <summary>
    /// 透かしの文字列を、幅に収まる最大のサイズで組む。まず 1 行で収まるサイズを上限から探し、
    /// 下限まで下げても収まらなければ、下限のサイズのまま長体（<see cref="CondenseMin"/> まで）で 1 行に詰め、
    /// それでも収まらなければ作品名の切れ目から折る（規定行数を超える分は末尾を省く）。
    /// <paramref name="font"/> のサイズと横方向の拡大率は採用した値に書き換わる。
    /// </summary>
    private List<string> FitWatermark(string text, SKFont font, SKPaint paint, float maxWidth, int maxLines)
    {
        float max = font.Size;
        font.ScaleX = 1f;
        for (float size = max; size >= WatermarkMinSize; size -= 4f)
        {
            font.Size = size;
            if (Measure(font, text) <= maxWidth) return new List<string> { text };
        }
        font.Size = WatermarkMinSize;
        if (CondenseToFit(font, () => Measure(font, text) <= maxWidth)) return new List<string> { text };
        var lines = WrapAtNaturalBreaks(text, font, paint, maxWidth, maxLines + 1);
        if (lines.Count > maxLines)
        {
            lines = lines.Take(maxLines).ToList();
            lines[^1] = Ellipsize(lines[^1] + "…", font, paint, maxWidth);
        }
        return lines;
    }

    /// <summary>折ってよい切れ目：この文字の直後で折る（閉じ括弧・記号・空白）。</summary>
    private const string BreakAfter = "』」）!！?？ 　・:：";

    /// <summary>折ってよい切れ目：この文字の直前で折る（開き括弧）。</summary>
    private const string BreakBefore = "『「（";

    /// <summary>
    /// 作品名のような固有名詞を、意味の切れ目（括弧・記号・空白）で折る。切れ目が無くて幅を超える語は文字単位で折る。
    /// 「映画 ふたりはプリキュアMax Heart 2 雪空のともだち」なら「映画 ／ ふたりはプリキュアMax Heart 2 ／ 雪空のともだち」のように割れる。
    /// </summary>
    private List<string> WrapAtNaturalBreaks(string text, SKFont font, SKPaint paint, float maxWidth, int maxLines)
    {
        var lines = new List<string>();
        int start = 0;
        while (start < text.Length && lines.Count < maxLines)
        {
            if (Measure(font, text.AsSpan(start)) <= maxWidth)
            {
                lines.Add(text[start..].Trim());
                break;
            }
            int lastBreak = -1;
            int fit = start;
            for (int i = start; i < text.Length; i++)
            {
                if (Measure(font, text.AsSpan(start, i - start + 1)) > maxWidth) break;
                fit = i + 1;
                if (i + 1 >= text.Length || i + 1 <= start) continue;
                char cur = text[i], nxt = text[i + 1];
                if (LineStartForbidden.Contains(nxt)) continue;
                if (BreakAfter.Contains(cur) || BreakBefore.Contains(nxt)) lastBreak = i + 1;
                else if (IsLatin(cur) != IsLatin(nxt) && cur != ' ' && nxt != ' ') lastBreak = i + 1;
            }
            // 欧文の単語の途中では折らない：文字単位で折るしかないときも、欧文の連なりの手前まで戻す。
            int cut = lastBreak > start ? lastBreak : Math.Max(start + 1, fit);
            if (lastBreak <= start && cut < text.Length && IsLatin(text[cut]) && IsLatin(text[cut - 1]))
            {
                int back = cut;
                while (back > start + 1 && IsLatin(text[back - 1])) back--;
                if (back > start) cut = back;
            }
            lines.Add(text[start..cut].Trim());
            start = cut;
            while (start < text.Length && (text[start] == ' ' || text[start] == '\u3000')) start++;
        }
        return lines.Where(l => l.Length > 0).ToList();
    }

    // ════════════════════════════════ プロフィール（人物・キャラクター） ════════════════════════════════

    /// <summary>年表の帯の高さと、年のラベルに使う高さ。</summary>
    private const float TimelineBarHeight = 26f;
    private const float TimelineLabelHeight = 26f;

    /// <summary>
    /// 人物・キャラクターの組み方。上から「所属（任意）→ 見出し＋ピンク罫 → 大きい数 → 役職と話数 → 関わった期間の年表」を置き、
    /// 下端に初参加などの事実行（<see cref="OgCardSpec.FootFacts"/>）を据える。
    /// 年表は残った余白いっぱいに広げるので、見出しが 1 行でも 2 行でも下半分が空かない。
    /// </summary>
    private void DrawProfileBody(SKCanvas canvas, SKPaint paint, OgCardSpec spec, float contentWidth, float watermarkBottom)
    {
        // 見出しは透かしに重ねない（大きな名前と大きな透かしが重なると読みにくい）。透かしの下から始める。
        float y = watermarkBottom > 0f ? Math.Max(40f, watermarkBottom - 6f) : 40f;

        if (!string.IsNullOrWhiteSpace(spec.Kicker))
        {
            using var kickerFont = new SKFont(_emphasisTypeface, 30f);
            paint.Color = Muted;
            y += 30f;
            DrawText(canvas, Ellipsize(spec.Kicker, kickerFont, paint, contentWidth * 0.6f), PaddingLeft, y, SKTextAlign.Left, kickerFont, paint);
            y += 8f;
        }

        using (var titleFont = new SKFont(_boldTypeface, TitleSizeCandidates[0]))
        {
            // 見出しは 1 行に収めたい（下に年表を置く高さを残すため）。大きい順に、長体（下限まで）で
            // 1 行に収まるサイズを探し、どのサイズでも収まらなければ最小サイズで 2 行に折る。
            List<string> titleLines = new();
            foreach (float size in TitleSizeCandidates)
            {
                titleFont.Size = size;
                if (CondenseToFit(titleFont, () => WrapText(spec.Title, titleFont, paint, contentWidth, 2).Count <= 1))
                {
                    titleLines = new List<string> { spec.Title };
                    break;
                }
            }
            if (titleLines.Count == 0)
            {
                titleFont.Size = TitleSizeCandidates[^1];
                titleLines = FitTitle(spec.Title, titleFont, paint, contentWidth, new[] { TitleSizeCandidates[^1] }, TitleMaxLines);
            }
            paint.Color = Foreground;
            foreach (var line in titleLines)
            {
                y += titleFont.Size;
                DrawTextOutlined(canvas, line, PaddingLeft, y, SKTextAlign.Left, titleFont, paint);
                y += titleFont.Size * (TitleLineHeightRatio - 1f);
            }
        }
        y = DrawTitleRule(canvas, paint, y - 6f, contentWidth);

        float statScale = spec.StatScale > 0f ? spec.StatScale : 1f;
        if (spec.Badges.Count > 0)
            y = DrawStats(canvas, paint, spec.Badges, PaddingLeft, y + 10f, contentWidth, statScale);

        if (spec.InlineFacts.Count > 0)
        {
            var r = DrawInlineFacts(canvas, paint, spec.InlineFacts, PaddingLeft, y + 14f + FactFontSize, contentWidth, anchorToTop: true, maxLines: 2);
            y = r.Bottom + 4f;
        }

        // 下端の事実行（初参加など）は下から積む。年表や 1 行 1 項目の事実行はその上の余白へ。
        float floor = FooterLineY - 10f;
        float footTop = floor;
        if (spec.FootFacts.Count > 0)
        {
            var r = DrawStackedFacts(canvas, paint, spec.FootFacts, PaddingLeft, floor, anchorToTop: false, maxLines: 2);
            footTop = r.Top - 18f;
        }

        // 1 行 1 項目の事実行（キャラクターの登場作品など）。年表を持たないカードが、残った高さに入る行数だけ積む。
        if (spec.Facts.Count > 0)
        {
            float first = y + 26f + FactFontSize;
            int maxLines = Math.Max(1, (int)((footTop - first) / FactLineHeight) + 1);
            var r = DrawStackedFacts(canvas, paint, spec.Facts, PaddingLeft, first, anchorToTop: true, maxLines: maxLines);
            y = r.Bottom + 8f;
        }

        if (spec.Timeline.Count > 0)
        {
            float top = y + 18f;
            float height = footTop - top;
            if (height >= TimelineBarHeight + TimelineLabelHeight)
                DrawTimeline(canvas, paint, spec, PaddingLeft, top, contentWidth, height);
        }
    }

    /// <summary>
    /// 関わった期間の年表。横軸は <see cref="OgCardSpec.TimelineStart"/> から <see cref="OgCardSpec.TimelineEnd"/>、
    /// 年ごとの目盛りと、5 年おき（と両端）の年のラベルを引き、区間（<see cref="OgCardSpec.Timeline"/>）を
    /// 役職の色で塗った丸い帯で描く。始まりと終わりが同じ区間（映画）は小さな点にする。
    /// 役職詳細の線表（RoleTimelineBuilder）を 1 本に圧縮したもので、「いつからいつまで関わったか」を形で見せる。
    /// </summary>
    private void DrawTimeline(SKCanvas canvas, SKPaint paint, OgCardSpec spec, float x, float top, float width, float height)
    {
        var start = spec.TimelineStart;
        var end = spec.TimelineEnd <= start ? start.AddYears(1) : spec.TimelineEnd;
        float days = end.DayNumber - start.DayNumber;
        float X(DateOnly d) => x + width * Math.Clamp((d.DayNumber - start.DayNumber) / days, 0f, 1f);

        // 帯は使える高さの中で上下中央に。ラベルは帯の下。
        float barHeight = Math.Min(TimelineBarHeight * 1.4f, Math.Max(TimelineBarHeight, height - TimelineLabelHeight - 12f));
        float barTop = top + (height - TimelineLabelHeight - barHeight) / 2f;
        float labelBaseline = barTop + barHeight + TimelineLabelHeight - 2f;

        // 地の帯（種別の色をごく薄く）。
        paint.Color = BandColor(spec).WithAlpha(0x1a);
        canvas.DrawRoundRect(SKRect.Create(x, barTop, width, barHeight), 6f, 6f, paint);

        // 年の目盛りとラベル。ラベルは 5 年おきと両端で、端のラベルに近すぎるものは省く。
        using var tickFont = new SKFont(_bodyTypeface, 20f);
        float startLabelX = X(start);
        float endLabelX = X(end);
        for (int year = start.Year; year <= end.Year; year++)
        {
            var d = new DateOnly(year, 1, 1);
            if (d < start) d = start;
            float tx = X(d);
            paint.Color = Hairline;
            canvas.DrawRect(SKRect.Create(tx - 0.75f, barTop - 3f, 1.5f, barHeight + 6f), paint);

            bool isEdge = year == start.Year || year == end.Year;
            bool isRound = year % 5 == 0;
            if (!isEdge && !isRound) continue;
            if (!isEdge && (Math.Abs(tx - startLabelX) < 56f || Math.Abs(tx - endLabelX) < 56f)) continue;
            float lx = year == end.Year ? endLabelX : tx;
            paint.Color = Muted;
            DrawText(canvas, year.ToString(), lx, labelBaseline, year == end.Year ? SKTextAlign.Right : (year == start.Year ? SKTextAlign.Left : SKTextAlign.Center), tickFont, paint);
        }

        // 区間。
        foreach (var seg in spec.Timeline)
        {
            float sx = X(seg.Start);
            float ex = X(seg.End);
            paint.Color = SKColor.TryParse(seg.ColorHex, out var c) ? c : BandColor(spec);
            if (ex - sx < 10f)
            {
                // 点（映画など）。帯の中央に小さな丸。
                canvas.DrawCircle(sx, barTop + barHeight / 2f, Math.Min(7f, barHeight / 2f - 2f), paint);
                continue;
            }
            canvas.DrawRoundRect(SKRect.Create(sx, barTop, ex - sx, barHeight), 5f, 5f, paint);
        }
    }

    // ════════════════════════════════ ルビ付き見出し ════════════════════════════════

    /// <summary>
    /// ルビ組の 1 単位。<paramref name="Ruby"/> が空なら振り仮名を持たない素の文字。
    /// 折り返しは単位の境目でのみ起こすので、ルビ付きの文字が読みと切り離されることはない。
    /// </summary>
    private sealed record RubyUnit(string Base, string Ruby)
    {
        /// <summary>語の区切り（元の空白・改行）。字は描かず、<see cref="RubyGapRatio"/> ぶんの空きだけを取る。</summary>
        public static readonly RubyUnit Gap = new(" ", "");

        public bool IsGap => ReferenceEquals(this, Gap);
    }

    /// <summary>ルビ付き見出しの語の区切り（元の空白・改行）に取る空きの幅（字の大きさに対する比）。気持ち開ける程度。</summary>
    private const float RubyGapRatio = 0.3f;

    /// <summary>ルビ単位が行に占める幅。区切りは字の大きさの <see cref="RubyGapRatio"/>、それ以外は地の文の幅。</summary>
    private float RubyUnitWidth(SKFont baseFont, RubyUnit unit) =>
        unit.IsGap ? baseFont.Size * RubyGapRatio * baseFont.ScaleX : Measure(baseFont, unit.Base);

    /// <summary>
    /// <c>&lt;ruby&gt;漢&lt;rt&gt;かん&lt;/rt&gt;&lt;/ruby&gt;</c> 形式の HTML を組版単位へ分解する。
    /// 対象はサイトが出力するこの 1 形式だけなので、汎用 HTML パーサは持たずに正規表現で読む。
    /// ルビの無い地の文は 1 文字ずつの単位に割り、どこでも折り返せるようにする。
    /// </summary>
    private static List<RubyUnit> ParseRubyUnits(string html)
    {
        var units = new List<RubyUnit>();
        int pos = 0;

        // 改行（<br>）と空白は、サブタイトルの区切りなので「空き」の単位として残す（消すと前後の語がつながって読めてしまう）。
        // 続く空白・改行は 1 つの空きにまとめる。
        void AddPlain(string text)
        {
            string withBreaks = System.Text.RegularExpressions.Regex.Replace(text, @"<br\s*/?>", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            foreach (var ch in System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(withBreaks, "<[^>]+>", "")))
            {
                if (char.IsWhiteSpace(ch))
                {
                    if (units.Count > 0 && !units[^1].IsGap) units.Add(RubyUnit.Gap);
                    continue;
                }
                units.Add(new RubyUnit(ch.ToString(), ""));
            }
        }

        foreach (System.Text.RegularExpressions.Match m in RubyTagRegex.Matches(html))
        {
            if (m.Index > pos) AddPlain(html[pos..m.Index]);
            units.Add(new RubyUnit(
                System.Net.WebUtility.HtmlDecode(m.Groups[1].Value),
                System.Net.WebUtility.HtmlDecode(m.Groups[2].Value)));
            pos = m.Index + m.Length;
        }
        if (pos < html.Length) AddPlain(html[pos..]);

        return units;
    }

    /// <summary><c>&lt;ruby&gt;…&lt;rt&gt;…&lt;/rt&gt;&lt;/ruby&gt;</c> を拾う正規表現。</summary>
    private static readonly System.Text.RegularExpressions.Regex RubyTagRegex =
        new(@"<ruby>(.*?)<rt>(.*?)</rt></ruby>",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.Singleline);

    /// <summary>ルビの文字サイズ比と、ルビが占める縦の余白比（いずれも見出しサイズに対する割合）。</summary>
    private const float RubySizeRatio = 0.38f;
    private const float RubyLeadingRatio = 1.15f;

    /// <summary>
    /// ルビ付き見出しを組んで描き、見出しブロックの下端 Y を返す。
    /// 単位ごとに「地の文の幅」と「振り仮名の幅」の広いほうを占有幅として確保し、
    /// 双方をその中央へ置く（振り仮名が地の文より長い漢字でも重ならない）。
    /// <paramref name="rubyProfile"/> があれば、振り仮名はサブタイトルテロップと同じ組み方・体裁で描く（行の高さは変えない）。
    /// </summary>
    private float DrawRubyTitle(
        SKCanvas canvas, SKPaint paint, IReadOnlyList<RubyUnit> units,
        float x, float topY, float maxWidth, float[] sizeCandidates, int maxLines, SKTypeface? typeface = null, float scaleX = 1f,
        bool telop = false, SubtitleTelopProfile? rubyProfile = null)
    {
        using var baseFont = new SKFont(typeface ?? _boldTypeface, sizeCandidates[^1]) { ScaleX = scaleX };
        // 振り仮名は本文の書体で、地の文と同じ率で詰める（占有幅の計算を地の文と揃えるため）。
        using var rubyFont = new SKFont(_bodyTypeface, sizeCandidates[^1] * RubySizeRatio) { ScaleX = scaleX };

        List<List<RubyUnit>> lines = new();
        foreach (var size in sizeCandidates)
        {
            baseFont.Size = size;
            rubyFont.Size = size * RubySizeRatio;
            lines = WrapRubyUnits(units, baseFont, rubyFont, paint, maxWidth, maxLines + 1);
            if (lines.Count <= maxLines) break;
        }
        if (lines.Count > maxLines) lines = lines.Take(maxLines).ToList();

        float rubyLead = rubyFont.Size * RubyLeadingRatio;
        float lineHeight = baseFont.Size * TitleLineHeightRatio + rubyLead;
        float y = topY + rubyLead;

        // テロップの組み方の振り仮名：書体は作品の指定（無ければ親字と同じ）、字間・置き方はテロップと同じ。
        SKFont? telopRubyFont = null;
        TelopRubyLayout? telopLayout = null;
        TelopSpacing? telopSpacing = null;
        if (rubyProfile is not null)
        {
            var baseTypeface = baseFont.Typeface ?? _boldTypeface;
            var rubyTypeface = rubyProfile.RubyFontFamily.Length > 0 ? ResolveTypeface(rubyProfile.RubyFontFamily, baseTypeface, out _) : baseTypeface;
            telopRubyFont = new SKFont(rubyTypeface, baseFont.Size * rubyProfile.RubySizeRatio);
            telopLayout = new TelopRubyLayout(rubyProfile.RubySizeRatio, rubyProfile.RubyRaiseRatio,
                (float)Math.Tan(rubyProfile.RubyObliqueDegrees * Math.PI / 180.0),
                rubyProfile.RubyOverhangRatio ?? rubyProfile.RubySizeRatio, rubyProfile.RubyOverhangLineStart, rubyProfile.RubyOverhangLineEnd,
                rubyProfile.RubyGrouping);
            telopSpacing = new TelopSpacing(rubyProfile.Solid, 0f, rubyProfile.RubyLetterSpacingEm);
        }
        using var telopRubyFontScope = telopRubyFont;

        foreach (var line in lines)
        {
            y += baseFont.Size;
            float cursor = x;
            var telopPlaced = new List<(string Ruby, SKFont Font, float X, float Slot, bool AfterGap, float InkLeft, float InkRight)>();
            bool afterGap = false;
            foreach (var unit in line)
            {
                // 占有幅は地の文の幅。振り仮名のほうが広ければ、振り仮名を地の文の幅まで横に圧縮して載せる
                // （振り仮名に引きずられて地の文の字間が空かないようにする）。
                float slot = Measure(baseFont, unit.Base);

                if (telopLayout is not null)
                {
                    // 振り仮名と層をそろえて重ねるため、親字は行の終わりでまとめて描く。
                }
                else if (telop)
                {
                    DrawTextTelop(canvas, unit.Base, cursor, y, SKTextAlign.Left, baseFont);
                }
                else
                {
                    paint.Color = Foreground;
                    DrawTextOutlined(canvas, unit.Base, cursor, y, SKTextAlign.Left, baseFont, paint);
                }

                if (telopLayout is not null)
                {
                    if (unit.IsGap) afterGap = true;
                    else
                    {
                        var ink = ShaperFor(baseFont).InkExtent(unit.Base, baseFont);
                        telopPlaced.Add((unit.Ruby, baseFont, cursor, slot, afterGap, cursor + ink.Left, cursor + ink.Right));
                        afterGap = false;
                    }
                }
                else if (unit.Ruby.Length > 0)
                {
                    float rubyScale = rubyFont.ScaleX;
                    float rubyWidth = Measure(rubyFont, unit.Ruby);
                    if (rubyWidth > slot && rubyWidth > 0f)
                    {
                        rubyFont.ScaleX = rubyScale * slot / rubyWidth;
                        rubyWidth = slot;
                    }
                    float rubyX = cursor + (slot - rubyWidth) / 2f;
                    // 振り仮名は細かいのでフチを付けない（テロップ体裁でも同じ）。テロップ体裁では、親字の黒フチに
                    // かからないよう少しだけ上げる。
                    float rubyBaseline = y - baseFont.Size * (telop ? 1.04f : 0.98f);
                    paint.Color = Muted;
                    DrawText(canvas, unit.Ruby, rubyX, rubyBaseline, SKTextAlign.Left, rubyFont, paint);
                    rubyFont.ScaleX = rubyScale;
                }
                cursor += slot;
            }
            if (telopLayout is not null && telopRubyFont is not null && telopSpacing is not null)
            {
                // 親字と振り仮名をひとまとまりとして、影 → フチ → 白い字の順に重ねる（振り仮名のフチが親字の白い字にかぶらない）。
                var rubies = PlaceTelopRubies(telopPlaced, telopRubyFont, baseFont.Size, scaleX, telopLayout, telopSpacing);
                var shaper = ShaperFor(baseFont);
                float d = baseFont.Size * TelopShadowRatio;
                using var stroke = new SKPaint
                {
                    IsAntialias = true,
                    Color = SKColors.Black,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = baseFont.Size * TelopOutlineRatio * 2f,
                    StrokeJoin = SKStrokeJoin.Round,
                    StrokeCap = SKStrokeCap.Round
                };
                using var black = new SKPaint { IsAntialias = true, Color = SKColors.Black };
                using var white = new SKPaint { IsAntialias = true, Color = SKColors.White };
                var bases = line.Where(u => !u.IsGap).Zip(telopPlaced.Select(p => p.X)).ToList();
                // 振り仮名の層は既定の体裁（影 → フチ → 字）で重ねる。
                var telopStyle = TelopStyle.From(TelopDecoration.Default);
                foreach (var (unit, ux) in bases) shaper.Draw(canvas, unit.Base, ux + d, y + d, SKTextAlign.Left, baseFont, black, stroke);
                DrawTelopRubyPass(canvas, rubies, y, telopRubyFont, telopLayout, telopSpacing, telopStyle, telopStyle.Layers.First(l => l.IsShadow));
                foreach (var (unit, ux) in bases) shaper.Draw(canvas, unit.Base, ux, y, SKTextAlign.Left, baseFont, stroke);
                DrawTelopRubyPass(canvas, rubies, y, telopRubyFont, telopLayout, telopSpacing, telopStyle, telopStyle.Layers.First(l => !l.IsShadow));
                foreach (var (unit, ux) in bases) shaper.Draw(canvas, unit.Base, ux, y, SKTextAlign.Left, baseFont, white);
                DrawTelopRubyPass(canvas, rubies, y, telopRubyFont, telopLayout, telopSpacing, telopStyle, null);
            }
            y += lineHeight - baseFont.Size;
        }

        return y - (lineHeight - baseFont.Size) + baseFont.Size * (TitleLineHeightRatio - 1f);
    }

    /// <summary>ルビ単位を行へ詰める。折り返し位置が行頭禁則に当たる場合は 1 単位前へ送る。</summary>
    private List<List<RubyUnit>> WrapRubyUnits(
        IReadOnlyList<RubyUnit> units, SKFont baseFont, SKFont rubyFont, SKPaint paint, float maxWidth, int maxLines)
    {
        var lines = new List<List<RubyUnit>> { new() };
        float used = 0f;

        foreach (var unit in units)
        {
            // 占有幅は地の文の幅。振り仮名が広くても地の文の幅へ圧縮して載せるので、行の長さには影響しない。
            float slot = Measure(baseFont, unit.Base);

            if (lines[^1].Count > 0 && used + slot > maxWidth)
            {
                if (lines.Count >= maxLines) return lines;

                // 送り出す単位が行頭禁則なら、直前の単位も一緒に次行へ回す。
                var carry = new List<RubyUnit>();
                if (unit.Ruby.Length == 0 && LineStartForbidden.Contains(unit.Base[0]) && lines[^1].Count > 1)
                {
                    carry.Add(lines[^1][^1]);
                    lines[^1].RemoveAt(lines[^1].Count - 1);
                }
                lines.Add(carry);
                used = carry.Sum(u => Measure(baseFont, u.Base));
            }

            lines[^1].Add(unit);
            used += slot;
        }

        if (lines[^1].Count == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    /// <summary>背景の縦グラデーションを敷く。</summary>
    private void DrawBackground(SKCanvas canvas)
    {
        using var shader = SKShader.CreateLinearGradient(
            new SKPoint(0, 0),
            new SKPoint(0, CardHeight),
            BackgroundColors,
            BackgroundStops,
            SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader };
        canvas.DrawRect(SKRect.Create(0, 0, CardWidth, CardHeight), paint);
    }

    /// <summary>
    /// 見出しが規定行数に収まる最大の文字サイズを候補から選び、その組版結果（行配列）を返す。
    /// <paramref name="font"/> の <see cref="SKFont.Size"/> は採用したサイズに書き換わる。
    /// どの候補でも収まらない場合は、<paramref name="overflowMaxLines"/> が規定行数より多ければ、最小サイズのままその行数まで折る
    /// （規定行数に収まる見出しの組みは変えず、収まらない見出しだけを、規定行数で試した最後の大きさのまま行を増やして全部出す。
    /// 大きな字に戻すと見出しが高くなり、下の事実行が入りきらなくなる）。
    /// それでも収まらなければ最小サイズで切り詰め、末尾へ省略記号を付ける。
    /// </summary>
    private List<string> FitTitle(string title, SKFont font, SKPaint paint, float maxWidth, float[] sizeCandidates, int maxLines, int overflowMaxLines = 0,
        bool breakAtSpaces = false)
    {
        List<string> Wrap(int lineLimit) => breakAtSpaces
            ? WrapTitleAtSpaces(title, font, paint, maxWidth)
            : WrapText(title, font, paint, maxWidth, lineLimit);
        var lines = new List<string>();
        foreach (var size in sizeCandidates)
        {
            font.Size = size;
            lines = Wrap(maxLines + 1);
            if (lines.Count <= maxLines) return lines;
        }
        if (overflowMaxLines > maxLines)
        {
            maxLines = overflowMaxLines;
            font.Size = sizeCandidates[^1];
            lines = Wrap(maxLines + 1);
            if (lines.Count <= maxLines) return lines;
        }
        lines = lines.Take(maxLines).ToList();
        if (lines.Count > 0) lines[^1] = Ellipsize(lines[^1] + "…", font, paint, maxWidth);
        return lines;
    }

    /// <summary>
    /// 見出しを組む。<paramref name="wrapFirst"/> なら、まず等幅のまま 2 行に折ることを、候補の大きい文字サイズから順に試す
    /// （<see cref="WrapTitleTwoLines"/>。よい切れ目が無ければ折らない）。折らないときは候補の最大の文字サイズで 1 行に詰め（<see cref="CondenseToFit"/>）、
    /// 詰めても 1 行に収まらなければ等幅に戻して <see cref="FitTitle"/> で文字サイズを下げ、規定行数に折り返す
    /// （規定行数にどの大きさでも収まらなければ、<paramref name="overflowMaxLines"/> の行数まで折る）。
    /// <paramref name="font"/> の文字サイズ・書体・長体の率は採用した組みのものに書き換わる。
    /// </summary>
    private List<string> FitTitleCondensed(string title, SKFont font, SKPaint paint, float maxWidth, float[] sizeCandidates, int maxLines, bool wrapFirst = false,
        int overflowMaxLines = 0, bool breakAtSpaces = false)
    {
        font.ScaleX = 1f;
        if (wrapFirst && maxLines >= 2)
        {
            foreach (var size in sizeCandidates)
            {
                font.Size = size;
                if (breakAtSpaces)
                {
                    // 空白で折る見出しは、空白で区切ったかたまりを積んで規定行数に入るかを見る。
                    var byWords = WrapTitleAtSpaces(title, font, paint, maxWidth);
                    if (byWords.Count <= maxLines) return byWords;
                }
                else if (WrapTitleTwoLines(title, font, maxWidth) is { } wrapped) return wrapped;
            }
        }
        font.Size = sizeCandidates[0];
        if (CondenseToFit(font, () => WrapText(title, font, paint, maxWidth, 2).Count <= 1))
            return WrapText(title, font, paint, maxWidth, 1);
        return FitTitle(title, font, paint, maxWidth, sizeCandidates, maxLines, overflowMaxLines, breakAtSpaces);
    }

    /// <summary>
    /// 見出しを空白（半角・全角）で区切ったかたまりに分け、1 行に入るだけ順に積んで折る（<see cref="OgCardSpec.TitleBreakAtSpaces"/>）。
    /// 1 かたまりだけで 1 行に入らないときに限り、そのかたまりを <see cref="WrapText"/> で中で折る。行数は打ち切らずに返す。
    /// </summary>
    private List<string> WrapTitleAtSpaces(string title, SKFont font, SKPaint paint, float maxWidth)
    {
        var lines = new List<string>();
        string current = "";
        foreach (var word in title.Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string joined = current.Length == 0 ? word : current + " " + word;
            if (Measure(font, joined) <= maxWidth) { current = joined; continue; }
            if (current.Length > 0) lines.Add(current);
            current = "";
            if (Measure(font, word) <= maxWidth) { current = word; continue; }
            // 1 かたまりが 1 行に入らない：その中で折り、最後の行は次のかたまりを続けて積めるよう残す。
            var parts = WrapText(word, font, paint, maxWidth, int.MaxValue);
            for (int i = 0; i < parts.Count - 1; i++) lines.Add(parts[i]);
            current = parts.Count > 0 ? parts[^1] : "";
        }
        if (current.Length > 0) lines.Add(current);
        return lines;
    }

    /// <summary>2 行に折った見出しの 2 行目に求める最低の幅（本文の幅に対する比）。これより短い 2 行目（「100」「スト」だけ）にはしない。</summary>
    private const float MinSecondTitleLineRatio = 0.2f;

    /// <summary>
    /// 見出しを、いまの字の大きさのまま 2 行に折る。1 行に収まればその 1 行を返す。
    /// 切れ目は <see cref="IsPreferredBreak"/> の位置（空白・記号の後ろ、文字種の境目、カタカナ語の切れ目）のうち、
    /// 数とそれに続く字の間（<see cref="IsTitleBreakAvoided"/>）を除いたもので、
    /// 両方の行が幅に収まり、2 行目が <see cref="MinSecondTitleLineRatio"/> 以上の幅になる位置のうち、1 行目がいちばん長くなる所で折る。
    /// そういう位置が無ければ（語の途中でしか折れない・2 行目が短くなる）null を返す。
    /// </summary>
    private List<string>? WrapTitleTwoLines(string title, SKFont font, float maxWidth)
    {
        if (title.Contains('\n')) return null;
        if (Measure(font, title) <= maxWidth) return new List<string> { title };
        for (int k = title.Length - 1; k >= 1; k--)
        {
            if (!IsPreferredBreak(title, k) || IsTitleBreakAvoided(title, k)) continue;
            string first = title[..k].TrimEnd(), second = title[k..].TrimStart();
            if (first.Length == 0 || second.Length == 0) continue;
            float secondWidth = Measure(font, second);
            if (secondWidth > maxWidth) break;
            if (Measure(font, first) > maxWidth || secondWidth < maxWidth * MinSecondTitleLineRatio) continue;
            return new List<string> { first, second };
        }
        return null;
    }

    /// <summary>
    /// 日本語テキストを指定幅で折り返す。単語区切りが無いため 1 文字ずつ積んで幅を測り、
    /// 溢れた時点で改行する。改行位置が行頭禁則文字に当たる場合は 1 文字前へ送る。
    /// </summary>
    /// <param name="maxLines">この行数に達したら以降は積まずに打ち切る（呼び出し側が超過を検知できるよう +1 を渡す運用）。</param>
    /// <param name="prose">
    /// 文章（説明文・リード文）として折るか。true なら和文はどの字の間でも折って行を幅いっぱいまで詰め、
    /// 欧文の単語の途中・数と単位の間・禁則の位置だけを避ける。false（見出し）はカタカナ語や記号の切れ目を優先して折る。
    /// </param>
    private List<string> WrapText(string text, SKFont font, SKPaint paint, float maxWidth, int maxLines, bool prose = false)
    {
        var lines = new List<string>();
        var current = new System.Text.StringBuilder();

        foreach (var ch in text)
        {
            // 明示的な改行はそのまま行の区切りとして扱う。
            if (ch == '\n')
            {
                lines.Add(current.ToString());
                current.Clear();
                if (lines.Count >= maxLines) return lines;
                continue;
            }

            current.Append(ch);
            if (Measure(font, current.ToString()) <= maxWidth) continue;

            if (prose)
            {
                // 溢れた字の前から順に遡り、折ってよい最初の位置で折る。行の 4 割より前にしか無ければ、溢れた字の前で折る。
                string all = current.ToString();
                int at = LastProseBreak(all);
                if (at < all.Length * 0.4f) at = all.Length - 1;
                lines.Add(all[..at].TrimEnd());
                current.Clear();
                current.Append(all[at..].TrimStart());
                if (lines.Count >= maxLines) return lines;
                continue;
            }

            // 溢れた。行の中に「空白や記号の直後」「文字種の境目（和文と欧文、カタカナ語の切れ目）」があれば
            // そこで折る（欧文の単語やカタカナ語を途中で割らない）。行頭近くにしか無いときは文字単位で折る。
            string line = current.ToString(0, current.Length - 1);
            int preferred = LastPreferredBreak(line);
            string carry;
            if (preferred > 0 && preferred >= line.Length * 0.4f)
            {
                carry = line[preferred..] + current[^1];
                line = line[..preferred];
            }
            else
            {
                // 送り出す文字が行頭禁則なら、さらに 1 文字ぶん現在行から引き上げて次行へ回す。
                // 「！』」のように禁則の文字が続くときは、次行の頭が禁則でなくなるまで繰り返す。
                var overflow = current[^1];
                carry = overflow.ToString();
                while (LineStartForbidden.Contains(carry[0]) && line.Length > 1)
                {
                    carry = line[^1] + carry;
                    line = line[..^1];
                }
            }

            lines.Add(line.TrimEnd());
            current.Clear();
            current.Append(carry.TrimStart());
            if (lines.Count >= maxLines) return lines;
        }

        if (current.Length > 0) lines.Add(current.ToString());
        return lines;
    }

    /// <summary>
    /// 行の中で折るのに向いた最後の位置（その位置の直前で折る）。無ければ -1。
    /// 空白・記号の直後、開き括弧の直前、和文と欧文の境目、カタカナ語（カタカナと長音の連なり）の切れ目を候補にする。
    /// </summary>
    private static int LastPreferredBreak(string line)
    {
        for (int k = line.Length - 1; k >= 1; k--)
        {
            if (IsPreferredBreak(line, k)) return k;
        }
        return -1;
    }

    /// <summary>
    /// 見出しを 2 行に折るとき（<see cref="WrapTitleTwoLines"/>）に避ける位置か。数とその前後の字の間（「アルバム2」「4つ」。空白をはさめば折れる）、
    /// 副題の頭の波ダッシュ（空白か行頭のあとの「~」「～」「〜」）の直後、副題の終わりの波ダッシュ（空白でない字のあとの波ダッシュ）の前、
    /// 区切りの斜線（「/」「／」）の前（2 行目を斜線から始めない）。
    /// </summary>
    private static bool IsTitleBreakAvoided(string text, int k)
    {
        char prev = text[k - 1];
        char next = text[k];
        if (char.IsDigit(next) && !char.IsWhiteSpace(prev)) return true;
        if (char.IsDigit(prev) && !char.IsWhiteSpace(next)) return true;
        if (TitleWaveDashes.Contains(next) && !char.IsWhiteSpace(prev)) return true;
        string rest = text[k..].TrimStart();
        if (rest.Length > 0 && (rest[0] == '/' || rest[0] == '／')) return true;
        return TitleWaveDashes.Contains(prev) && (k < 2 || char.IsWhiteSpace(text[k - 2]));
    }

    /// <summary>副題を囲む波ダッシュ（半角のチルダ・全角のチルダ・波ダッシュ）。</summary>
    private const string TitleWaveDashes = "~～〜";

    /// <summary>位置 <paramref name="k"/> の直前（<c>text[k - 1]</c> と <c>text[k]</c> の間）が、見出しを折るのに向いた位置か（<see cref="LastPreferredBreak"/> の候補）。</summary>
    private static bool IsPreferredBreak(string text, int k)
    {
        char prev = text[k - 1];
        char next = text[k];
        if (LineStartForbidden.Contains(next)) return false;
        if (BreakAfter.Contains(prev) || BreakBefore.Contains(next)) return true;
        bool prevLatin = IsLatin(prev), nextLatin = IsLatin(next);
        if (prevLatin != nextLatin && prev != ' ' && next != ' ') return true;
        bool prevKana = IsKatakana(prev), nextKana = IsKatakana(next);
        return prevKana != nextKana && !prevLatin && !nextLatin;
    }

    /// <summary>
    /// 文章として折るとき、溢れた字（末尾の字）より前で折ってよい最後の位置（その位置の直前で折る）。無ければ -1。
    /// 和文はどの字の間でも折れる。避けるのは、行頭禁則の字の前・開き括弧の後ろ・欧文の単語の途中・
    /// 数と単位の間（「366 日」「4 本」。数のあとに空白を挟んでも同じ）。
    /// </summary>
    private static int LastProseBreak(string text)
    {
        for (int k = text.Length - 1; k >= 1; k--)
        {
            char prev = text[k - 1];
            char next = text[k];
            if (LineStartForbidden.Contains(next) || BreakBefore.Contains(prev)) continue;
            // 欧文の単語（「precure-datastars」のようにハイフンでつないだものも 1 語）の途中。
            if ((IsLatin(prev) || prev == '-') && (IsLatin(next) || next == '-')) continue;
            if (!char.IsDigit(next) && (char.IsDigit(prev) || (prev == ' ' && k >= 2 && char.IsDigit(text[k - 2])))) continue;
            return k;
        }
        return -1;
    }

    private static bool IsLatin(char c) => c < 0x3000 && (char.IsLetterOrDigit(c) || c == '!' || c == '?' || c == '\'' || c == '.');

    private static bool IsKatakana(char c) => (c >= '\u30a0' && c <= '\u30ff') || c == 'ー';

    /// <summary>1 行に収まらないテキストを末尾省略記号付きで切り詰める。</summary>
    private string Ellipsize(string text, SKFont font, SKPaint paint, float maxWidth)
    {
        if (Measure(font, text) <= maxWidth) return text;

        var trimmed = text;
        while (trimmed.Length > 1 && Measure(font, trimmed + "…") > maxWidth)
            trimmed = trimmed[..^1];
        return trimmed + "…";
    }

    /// <summary>
    /// ワードマークにブランド書体で描けない文字が無いか検査する。見出し類は本文書体（Noto Sans JP）で
    /// 描くようになったため、収録範囲が狭いブランド書体を使うのはカード下部のサイト名だけになった。
    /// サイト名は設定値なので、変更時に豆腐が出ないよう検査は残す。同じ文字の重複報告は抑止する。
    /// </summary>
    private string? FindMissingBrandGlyphs(string text)
    {
        if (string.IsNullOrEmpty(text)) return null;

        // SKFont はスレッド安全ではないため判定のたびに使い捨てる（描画と同じ流儀）。
        using var probeFont = new SKFont(_brandTypeface, 10f);
        if (probeFont.ContainsGlyphs(text)) return null;

        var missing = new string(text.Where(c => !char.IsSurrogate(c) && !probeFont.ContainsGlyph(c)).Distinct().ToArray());
        if (missing.Length == 0) return null;

        lock (_missingGlyphLock)
        {
            if (!_missingGlyphReported.Add(missing)) return null;
        }
        return $"ブランド書体に無い文字「{missing}」を含む見出しは本文書体で描画しました";
    }

    public void Dispose()
    {
        foreach (var shaper in _shapers.Values) shaper.Dispose();
        foreach (var shaper in _telopShapers.Values.Where(l => l.IsValueCreated)) shaper.Value.Dispose();
        foreach (var typeface in _ownedTypefaces) typeface.Dispose();
    }
}

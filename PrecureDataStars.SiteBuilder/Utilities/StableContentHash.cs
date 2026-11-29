using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PrecureDataStars.SiteBuilder.Utilities;

/// <summary>
/// 「このページは中身が変わったか」を判定するための印（MD5 の 16 進）を求める。サイトマップの更新日（<see cref="SitemapLastmodManifest"/>）と、
/// IndexNow へ送るページの選び方がこの印に従う。印を取るときだけ、中身の変化ではない部分を伏せる（表示は変わらない）。
/// <list type="bullet">
///   <item><description>ほかのデータで毎週変わる部分：<c>&lt;!--volatile--&gt;</c> 〜 <c>&lt;!--/volatile--&gt;</c> の囲み
///     （エピソード詳細の歴代記録のバッジ・スタッフの通算回数・パート尺の順位・サブタイトルの文字の初出など）。</description></item>
///   <item><description>見た目と速さの直しで変わる部分：head の CSS・JS・書体の読み込み（<c>&lt;link rel="stylesheet"&gt;</c>・<c>&lt;script src&gt;</c>・
///     Google Fonts の URL）、版の印 <c>?v=…</c>、画像の写しの選び方と読み込みの指定（<c>srcset</c>・<c>sizes</c>・<c>loading</c>・
///     <c>fetchpriority</c>・<c>decoding</c>）、自前の画像のファイル名（<c>/assets/</c>・<c>/subtitles/</c>・<c>/font-samples/</c> の <c>src</c>）。
///     CSS の区画分けや画像の写しのように、データが変わらない直しで全ページの更新日が進むと、検索エンジンが更新日を信じなくなるため。</description></item>
///   <item><description>表現の形式：タグの組み方・class・style・ページ内の CSS と動きのスクリプト・コメント・空白の並び
///     （改行の種類・字下げ・空行）。更新日は情報が変わったときだけ進める。印を取るのは、本文の字、情報を運ぶ属性の値
///     （リンク先・meta の中身・画像の代わりの文など）、構造化データだけ。項目を足したときは字が増えるので進む。
///     head の link は、正規の URL（canonical）と別の形の同じページ（alternate）だけを情報に数える（アイコンなどは数えない）。</description></item>
///   <item><description>並びのページが増えるたびに変わる案内：<c>&lt;!--sibling-nav--&gt;</c> 〜 <c>&lt;!--/sibling-nav--&gt;</c> の囲み
///     （コラムの「ほかのコラム」と「前後の記事」）。新しいコラムを出しただけで、全コラムが変わったページにならないようにする。
///     コラムのサイトマップの更新日そのものは、原稿の前置きの日時で決める（<c>PageRenderer.DeclareLastmod</c>）。</description></item>
/// </list>
/// 印はページを書くときに手元の HTML から取る（<see cref="FromHtml"/>）。判定のしかたを変えたら <see cref="Version"/> を上げる
/// （控えの版が違う初回は、前の版のしかたの印 <see cref="LegacyFromHtml"/> で前回と比べ、印だけを今の版に取り直す）。
/// </summary>
public static class StableContentHash
{
    /// <summary>判定のしかたの版。伏せる部分を変えたら 1 つ上げる（サイトマップの控えに残し、版の違う初回は前の版の印で比べる）。</summary>
    public const int Version = 5;

    /// <summary>毎週変わる部分の囲みの始まり。</summary>
    public const string OpenMarker = "<!--volatile-->";

    /// <summary>毎週変わる部分の囲みの終わり。</summary>
    public const string CloseMarker = "<!--/volatile-->";

    private static readonly Regex VolatileRegex = new(
        Regex.Escape(OpenMarker) + ".*?" + Regex.Escape(CloseMarker), RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>
    /// 並びのページ（ほかのコラムなど）が増えるたびに中身が変わる案内の囲みの始まり（版 5 から伏せる）。
    /// コラムの「ほかのコラム」と「前後の記事」。新しいコラムを出しただけで、全コラムが「変わったページ」になるのを防ぐ。
    /// </summary>
    public const string SiblingNavOpenMarker = "<!--sibling-nav-->";

    /// <summary>並びのページが増えるたびに中身が変わる案内の囲みの終わり。</summary>
    public const string SiblingNavCloseMarker = "<!--/sibling-nav-->";

    private static readonly Regex SiblingNavRegex = new(
        Regex.Escape(SiblingNavOpenMarker) + ".*?" + Regex.Escape(SiblingNavCloseMarker), RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>
    /// 見た目と速さの直しで変わる部分（版 2 から伏せる）。上から順に当てる。
    /// </summary>
    private static readonly (Regex Pattern, string Replacement)[] PresentationMasks =
    {
        // CSS・書体の読み込み（区画の CSS の指し先、書体の CSS の URL）と、外のスクリプトの読み込み。
        (new Regex(@"<link\b[^>]*\brel=""(?:stylesheet|preconnect|preload|modulepreload)""[^>]*>", RegexOptions.Compiled), "<link>"),
        (new Regex(@"<script\b[^>]*\bsrc=""[^""]*""[^>]*>\s*</script>", RegexOptions.Compiled), "<script></script>"),
        // レイアウトのスクリプトが足す書体の CSS（Google Fonts の URL。ページの字で中身が変わる）。
        (new Regex(@"https://fonts\.googleapis\.com/[^'""\s<]*", RegexOptions.Compiled), "FONT"),
        // 画像の写しの選び方と読み込みの指定。
        (new Regex(@"\s(?:srcset|sizes|loading|fetchpriority|decoding)=""[^""]*""", RegexOptions.Compiled), ""),
        // 自前の画像のファイル名（写しの名前・版の印が変わっても、中身の変化ではない）。
        (new Regex(@"\bsrc=""/(?:assets|subtitles|font-samples)/[^""]*""", RegexOptions.Compiled), "src=\"\""),
        // 残った版の印（CSS・JS・画像の ?v=）。
        (new Regex(@"\?v=[0-9a-f]{6,}", RegexOptions.Compiled), ""),
    };

    // ── 表現の形式（版 3 から伏せる）──
    // 更新日は情報が変わったときだけ進める。印を取るのは、本文の字と、情報を運ぶ属性の値（リンク先・説明文・代わりの文など）、
    // 構造化データだけにして、タグの組み方・class・style・ページ内の CSS と動きのスクリプト・コメント・空白の並びは伏せる。

    /// <summary>ページ内の CSS。</summary>
    private static readonly Regex StyleBlockRegex = new(
        @"<style\b[^>]*>.*?</style>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>ページ内のスクリプトのうち、データ（JSON-LD などの <c>type="…json"</c>）でないもの。</summary>
    private static readonly Regex CodeScriptRegex = new(
        @"<script\b(?![^>]*\btype=""[^""]*json[^""]*"")[^>]*>.*?</script>",
        RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>HTML のコメント（毎週変わる部分の囲みの印を含む。囲みの中を伏せた後に外す）。</summary>
    private static readonly Regex CommentRegex = new(@"<!--.*?-->", RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>タグ 1 つ。</summary>
    private static readonly Regex TagRegex = new(@"<[^<>]+>", RegexOptions.Compiled);

    /// <summary>タグの中の、情報を運ぶ属性（リンク先・meta の名前と中身・画像の代わりの文・注釈・日時・外の画像や動画の指し先・読み上げの文）。</summary>
    private static readonly Regex InfoAttributeRegex = new(
        @"(?<=\s)(?:href|content|alt|title|datetime|src|name|property|hreflang|aria-label)=""[^""]*""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// 情報を運ぶ head の link（版 4 から、これだけを情報に数える）：正規の URL（canonical）と、別の形の同じページ（alternate）。
    /// アイコン・マニフェストなどのほかの link は、指し先が変わってもページの情報は変わらない。
    /// </summary>
    private static readonly Regex InfoLinkRelRegex = new(
        @"\brel=""(?:canonical|alternate)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>空白の並び（改行の種類・字下げ・空行）。</summary>
    private static readonly Regex WhitespaceRunRegex = new(@"\s+", RegexOptions.Compiled);

    /// <summary>囲みを持つページの URL（いまはエピソード詳細 <c>/series/{作品}/{話数}/</c> だけ）。ほかのページはファイルを読まずに済ませる。</summary>
    private static readonly Regex MarkedPageUrlRegex = new(@"^/series/[^/]+/\d+/$", RegexOptions.Compiled);

    /// <summary>その URL のページが囲みを持ちうるか。</summary>
    public static bool MayHaveMarkers(string urlPath) => MarkedPageUrlRegex.IsMatch(urlPath);

    /// <summary>
    /// 書き出すページの HTML から、今の版の印（毎週変わる部分、見た目と速さの直しで変わる部分、表現の形式を伏せて残った情報の MD5。
    /// 大文字の 16 進）を求める。
    /// </summary>
    public static string FromHtml(string html)
        => Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(InformationOf(html, maskSiblingNav: true))));

    /// <summary>
    /// ページの HTML から、情報だけを取り出す：本文の字、情報を運ぶ属性の値、構造化データ。
    /// 項目が増えた・字が変わった・リンク先が変わった、は違いとして残り、改行や字下げ・class・タグの組み方の違いは残らない。
    /// </summary>
    /// <param name="maskSiblingNav">
    /// 並びのページが増えるたびに変わる案内（sibling-nav の囲み）を伏せるか。false なら伏せない（版 4 のしかた）。
    /// </param>
    private static string InformationOf(string html, bool maskSiblingNav)
    {
        var s = MaskPresentation(MaskVolatile(html));
        if (maskSiblingNav && s.Contains(SiblingNavOpenMarker, StringComparison.Ordinal))
            s = SiblingNavRegex.Replace(s, " ");
        s = StyleBlockRegex.Replace(s, " ");
        s = CodeScriptRegex.Replace(s, " ");
        s = CommentRegex.Replace(s, " ");
        // タグは、情報を運ぶ属性だけを残して外す（属性が無ければ空白 1 つ）。
        s = TagRegex.Replace(s, m =>
        {
            if (m.Value.StartsWith("<link", StringComparison.OrdinalIgnoreCase) && !InfoLinkRelRegex.IsMatch(m.Value))
                return " ";
            var attrs = InfoAttributeRegex.Matches(m.Value);
            if (attrs.Count == 0) return " ";
            var sb = new StringBuilder(" ");
            foreach (Match a in attrs) sb.Append(a.Value).Append(' ');
            return sb.ToString();
        });
        return WhitespaceRunRegex.Replace(s, " ").Trim();
    }

    /// <summary>
    /// 前の版（版 4）のしかたの印：今の版と同じ情報の取り出し方で、並びのページが増えるたびに変わる案内（sibling-nav の囲み）を
    /// 伏せないもの（大文字の 16 進）。控えの版が違う初回に、前回の印と比べるのに使う。
    /// </summary>
    public static string LegacyFromHtml(string html)
        => Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(InformationOf(html, maskSiblingNav: false))));

    /// <summary>見た目と速さの直しで変わる部分を伏せる。</summary>
    private static string MaskPresentation(string html)
    {
        foreach (var (pattern, replacement) in PresentationMasks)
            html = pattern.Replace(html, replacement);
        return html;
    }

    /// <summary>毎週変わる部分の囲みの中を伏せる（囲みが無ければそのまま）。</summary>
    private static string MaskVolatile(string html)
        => html.Contains(OpenMarker, StringComparison.Ordinal)
            ? VolatileRegex.Replace(html, OpenMarker + CloseMarker)
            : html;

    /// <summary>
    /// 出力ファイルを読んで、今の版の印を求める（書くときに印を取っていないページの予備）。読めないときは空文字（呼び出し側で「変わった」扱い）。
    /// </summary>
    public static string FromFile(string filePath)
    {
        try
        {
            return FromHtml(File.ReadAllText(filePath, Encoding.UTF8));
        }
        catch
        {
            return "";
        }
    }

    /// <summary>
    /// 出力ファイルを読んで、前の版のしかたの印を求める（書くときに印を取っていないページの予備）。読めないときは空文字。
    /// </summary>
    public static string LegacyFromFile(string filePath)
    {
        try
        {
            return LegacyFromHtml(File.ReadAllText(filePath, Encoding.UTF8));
        }
        catch
        {
            return "";
        }
    }
}

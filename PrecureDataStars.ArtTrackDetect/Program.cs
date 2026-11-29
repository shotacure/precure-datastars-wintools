using System.Configuration;
using System.Globalization;
using PrecureDataStars.Catalog.Common.Services;
using PrecureDataStars.Data.Db;
using PrecureDataStars.Data.Repositories;

namespace PrecureDataStars.ArtTrackDetect;

/// <summary>
/// 発売後の配信音源（YouTube アートトラック）を探すツールのエントリポイント。
/// <para>
/// 発売から <see cref="ArtTrackDetectService.StartDays"/>〜<see cref="ArtTrackDetectService.EndDays"/> 日の、取り込み状態が空の盤を
/// YouTube Data API で探し、全トラックがそろって合った盤だけ DB に書く（中身は <see cref="ArtTrackDetectService"/>）。
/// サイトに出るのは次の本番デプロイ。タスクスケジューラから <c>scripts/scheduled-art-track-detect.ps1</c> 経由で毎日動かす。
/// </para>
/// </summary>
/// <remarks>
/// 使い方:
/// <code>
///   ArtTrackDetect [--dry-run] [--budget &lt;ユニット&gt;] [--product &lt;代表品番&gt;] [--today &lt;yyyy-MM-dd&gt;]
/// </code>
/// <c>--dry-run</c> は DB へ書かずに結果だけを表示する。<c>--budget</c> は使うユニットの上限（既定
/// <see cref="ArtTrackDetectService.DefaultUnitBudget"/>）。<c>--product</c> は 1 点だけを、発売からの日数と探した時刻を問わずに探す（試し用）。
/// <c>--today</c> は発売からの日数を数える基準の日（試し用。既定は今日）。
/// <para>
/// 標準出力の行の頭の印：<c>[queue] </c> は検索エンジンへの送信の順番待ちに足す URL（書いた盤と曲のページ）、
/// <c>[notice] </c> は人に知らせること（AMBIGUOUS にした盤・NOT_FOUND にした盤・上限で止めたこと）。
/// 印は呼び出し側のスクリプトが拾う。
/// </para>
/// 終了コード: 0 = 正常 / 1 = 実行時エラー / 2 = 引数・設定の誤り。
/// </remarks>
internal static class Program
{
    /// <summary>サイトの URL の頭。順番待ちに足す URL を作るのに使う。</summary>
    private const string SiteOrigin = "https://precure.tv";

    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        bool dryRun = false;
        int budget = ArtTrackDetectService.DefaultUnitBudget;
        string? product = null;
        DateTime today = DateTime.Today;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--dry-run": dryRun = true; break;
                case "--budget" when i + 1 < args.Length && int.TryParse(args[i + 1], out var b) && b > 0:
                    budget = b; i++; break;
                case "--product" when i + 1 < args.Length:
                    product = args[++i]; break;
                case "--today" when i + 1 < args.Length
                    && DateTime.TryParseExact(args[i + 1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d):
                    today = d; i++; break;
                default:
                    Console.Error.WriteLine($"ERROR: 不明な引数です: {args[i]}");
                    Console.Error.WriteLine("使い方: ArtTrackDetect [--dry-run] [--budget <ユニット>] [--product <代表品番>] [--today <yyyy-MM-dd>]");
                    return 2;
            }
        }

        var cs = ConfigurationManager.ConnectionStrings[DbConfig.DefaultConnectionStringName]?.ConnectionString;
        if (string.IsNullOrWhiteSpace(cs))
        {
            Console.Error.WriteLine("ERROR: App.config に DatastarsMySql 接続文字列が設定されていません。");
            return 2;
        }
        // App.config.sample のプレースホルダをそのままコピーした状態も未設定として扱う。
        string? apiKey = ConfigurationManager.AppSettings["YouTube.ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey) || apiKey == "YOUR_YOUTUBE_DATA_API_KEY")
        {
            Console.Error.WriteLine("ERROR: App.config に YouTube.ApiKey が設定されていません。");
            return 2;
        }

        try
        {
            var factory = MySqlConnectionFactory.FromConnectionString(cs);
            using var api = new YouTubeDataApiClient(apiKey);
            var service = new ArtTrackDetectService(api, new TracksRepository(factory), new ProductsRepository(factory));

            Console.WriteLine($"配信音源の探し{(dryRun ? "（書き込まない）" : "")}：基準の日 {today:yyyy-MM-dd}、ユニットの上限 {budget}");
            var result = await service.DetectAsync(today, dryRun, budget, product);
            Report(result);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }

    /// <summary>結果を表示する。書いた盤は順番待ちの URL を、知らせることは [notice] の行を出す。</summary>
    private static void Report(ArtTrackDetectResult result)
    {
        if (result.Outcomes.Count == 0) Console.WriteLine("  探す盤はありませんでした。");

        foreach (var o in result.Outcomes)
        {
            string head = $"{o.Title}（{o.ProductCatalogNo}、{o.ReleaseDate:yyyy-MM-dd} 発売）";
            switch (o.Kind)
            {
                case ArtTrackDetectKind.Matched:
                    Console.WriteLine($"  結び付けた：{head} {o.Assignments.Count} 曲");
                    if (result.Written)
                    {
                        Console.WriteLine($"[queue] {SiteOrigin}/products/{Uri.EscapeDataString(o.ProductCatalogNo)}/");
                        foreach (int songId in o.SongIds) Console.WriteLine($"[queue] {SiteOrigin}/songs/{songId}/");
                    }
                    break;
                case ArtTrackDetectKind.Ambiguous:
                    Console.WriteLine($"  合わないものがある（AMBIGUOUS）：{head} 見つかったアートトラック {o.FoundAlbumVideos} 本");
                    foreach (var p in o.Problems) Console.WriteLine($"    - {p}");
                    Console.WriteLine($"[notice] {head}：アートトラックは見つかったが合わないものがあるので、書かずに AMBIGUOUS に{(result.Written ? "した" : "する")}（{o.Problems.Count} 件）。"
                        + (o.SampleVideoId is { } v ? $"見つかった 1 本 https://www.youtube.com/watch?v={v} からアルバムの再生リストを開き、商品の画面で取り込む" : ""));
                    break;
                case ArtTrackDetectKind.NotYet:
                    Console.WriteLine($"  まだ無い：{head}");
                    break;
                case ArtTrackDetectKind.NoTracks:
                    Console.WriteLine($"  照らすトラックが無い：{head}");
                    break;
                case ArtTrackDetectKind.Expired:
                    Console.WriteLine($"  発売から {ArtTrackDetectService.EndDays} 日を過ぎても無い（NOT_FOUND）：{head}");
                    Console.WriteLine($"[notice] {head}：発売から {ArtTrackDetectService.EndDays} 日を過ぎてもアートトラックが見つからないので NOT_FOUND に{(result.Written ? "した" : "する")}");
                    break;
                case ArtTrackDetectKind.BudgetStopped:
                    Console.WriteLine($"  ユニットの上限に届いたので、ここから後は次の実行に回す：{head}");
                    Console.WriteLine($"[notice] ユニットの上限（{result.UnitBudget}）に届いたので、{head} から後は次の実行に回した");
                    break;
            }
        }

        Console.WriteLine($"  使ったユニット：{result.UnitsUsed}（検索 {result.SearchCount} 回）");
        // 書き込みを許した実行でも、探す盤が 0 なら DB には何も書いていないので、書いたようには出さない。
        Console.WriteLine(!result.Written ? "  DB へは書き込んでいません。"
            : result.Outcomes.Count == 0 ? "  DB へ書くものはありませんでした。"
            : "  DB へ書き込みました。");
    }
}

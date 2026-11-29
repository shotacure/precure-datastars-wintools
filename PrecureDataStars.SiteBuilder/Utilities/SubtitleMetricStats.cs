using System.Globalization;
using PrecureDataStars.Data.Repositories;

namespace PrecureDataStars.SiteBuilder.Utilities;

/// <summary>各話のページの「サブタイトル分析」に出す、指標 1 つぶんのカード（文字数・漢字率・記号率）。</summary>
public sealed class SubtitleMetricCard
{
    /// <summary>指標の名前（「文字数」「漢字率」「記号率」）。</summary>
    public string Name { get; init; } = "";
    /// <summary>カードの印・ゲージの印・分布の棒の色の CSS クラス（submetric-*）。</summary>
    public string Css { get; init; } = "";
    /// <summary>この話の値（「14 文字」「21.4%」）。</summary>
    public string ValueLabel { get; init; } = "";
    /// <summary>値の内訳（「漢字 3 / 全 14 字」。文字数は空）。</summary>
    public string DetailLabel { get; init; } = "";
    /// <summary>その作品の中での順位と偏差値。</summary>
    public SubtitleMetricScope Series { get; init; } = new();
    /// <summary>歴代（本線の TV シリーズ全体）での順位と偏差値。</summary>
    public SubtitleMetricScope Global { get; init; } = new();
}

/// <summary>指標 1 つの、集計の範囲 1 つぶん（作品の中・歴代）の順位と偏差値。</summary>
public sealed class SubtitleMetricScope
{
    /// <summary>順位（値の大きい順。同じ値は同じ順位で、次の順位は同じ値の数だけ繰り下がる）。</summary>
    public int Rank { get; init; }
    /// <summary>範囲の中の話数。</summary>
    public int Total { get; init; }
    /// <summary>同じ順位の話数の書き添え（「同率 3 話」。この話だけなら空）。</summary>
    public string TieLabel { get; init; } = "";
    /// <summary>偏差値（小数 2 桁）。範囲の中の値が全部同じで求められないときは「—」。</summary>
    public string Hensachi { get; init; } = "—";
    /// <summary>偏差値が求められたか（false ならゲージに印を出さない）。</summary>
    public bool HasHensachi { get; init; }
    /// <summary>ゲージ（25〜75）の上の印の位置（左から %）。style 属性用。</summary>
    public string GaugePct { get; init; } = "50";
    /// <summary>ゲージ背景の分布（棒の高さ % × <see cref="HensachiGauge.BinCount"/> 本）。</summary>
    public IReadOnlyList<int> Hist { get; init; } = Array.Empty<int>();
}

/// <summary>
/// 各話のサブタイトルの文字数・漢字率・記号率について、作品の中と歴代での順位・偏差値・分布を、
/// 全話ぶんまとめて求める。母集団と数え方は歴代サブタイトル統計のページと同じ
/// （<see cref="SubtitleStatsRepository.GetTitleMetricsByEpisodeAsync"/> の行＝本線の TV シリーズの、サブタイトルのある話）。
/// 偏差値の式とゲージはパート尺統計と同じ（<see cref="HensachiGauge"/>）。
/// </summary>
public static class SubtitleMetricStats
{
    /// <summary>指標の定義（名前・色・値・表記）。カードはこの順に並べる。</summary>
    private sealed record Metric(
        string Name,
        string Css,
        Func<SubtitleStatsRepository.EpisodeTitleMetricsRow, double> Value,
        Func<SubtitleStatsRepository.EpisodeTitleMetricsRow, string> ValueLabel,
        Func<SubtitleStatsRepository.EpisodeTitleMetricsRow, string> DetailLabel);

    private static readonly Metric[] Metrics =
    {
        new("文字数", "submetric-len",
            r => r.Len,
            r => $"{r.Len} 文字",
            _ => ""),
        new("漢字率", "submetric-kanji",
            r => (double)r.KanjiCount / r.Len,
            r => PercentLabel(r.KanjiCount, r.Len),
            r => $"漢字 {r.KanjiCount} / 全 {r.Len} 字"),
        new("記号率", "submetric-symbol",
            r => (double)r.SymbolCount / r.Len,
            r => PercentLabel(r.SymbolCount, r.Len),
            r => $"記号 {r.SymbolCount} / 全 {r.Len} 字"),
    };

    /// <summary>率の表記（百分率、小数 1 桁。順位のページと同じ）。</summary>
    private static string PercentLabel(int numerator, int total)
        => (100.0 * numerator / total).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    /// <summary>話の ID → カードの並び（文字数・漢字率・記号率の順）。行に無い話は辞書に入らない。</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<SubtitleMetricCard>> Build(
        IReadOnlyList<SubtitleStatsRepository.EpisodeTitleMetricsRow> rows)
    {
        var bySeries = rows.GroupBy(r => r.SeriesId).ToDictionary(g => g.Key, g => g.ToList());

        // 指標ごとに、歴代の範囲と作品ごとの範囲の集計（平均・標準偏差・分布・値ごとの順位）を先に作る。
        var globalScopes = Metrics.Select(m => new ScopeStats(rows, m.Value)).ToArray();
        var seriesScopes = Metrics
            .Select(m => bySeries.ToDictionary(kv => kv.Key, kv => new ScopeStats(kv.Value, m.Value)))
            .ToArray();

        var result = new Dictionary<int, IReadOnlyList<SubtitleMetricCard>>(rows.Count);
        foreach (var row in rows)
        {
            var cards = new List<SubtitleMetricCard>(Metrics.Length);
            for (int i = 0; i < Metrics.Length; i++)
            {
                var m = Metrics[i];
                double value = m.Value(row);
                cards.Add(new SubtitleMetricCard
                {
                    Name = m.Name,
                    Css = m.Css,
                    ValueLabel = m.ValueLabel(row),
                    DetailLabel = m.DetailLabel(row),
                    Series = seriesScopes[i][row.SeriesId].ScopeOf(value),
                    Global = globalScopes[i].ScopeOf(value)
                });
            }
            result[row.EpisodeId] = cards;
        }
        return result;
    }

    /// <summary>集計の範囲 1 つぶん（歴代、または 1 作品）の、指標 1 つの集計。</summary>
    private sealed class ScopeStats
    {
        private readonly int _total;
        private readonly double _mean;
        private readonly double _std;
        private readonly int[] _hist;
        /// <summary>値 → (順位, 同じ値の話数)。</summary>
        private readonly Dictionary<double, (int Rank, int Count)> _rankByValue = new();

        public ScopeStats(
            IReadOnlyList<SubtitleStatsRepository.EpisodeTitleMetricsRow> rows,
            Func<SubtitleStatsRepository.EpisodeTitleMetricsRow, double> value)
        {
            var values = rows.Select(value).ToList();
            _total = values.Count;
            (_mean, _std) = HensachiGauge.MeanStd(values);
            _hist = HensachiGauge.Bins(values);

            // 値の大きい順に、同じ値をまとめて順位を振る（同じ値は同じ順位、次は同じ値の数だけ繰り下がる）。
            int rank = 1;
            foreach (var g in values.GroupBy(v => v).OrderByDescending(g => g.Key))
            {
                int count = g.Count();
                _rankByValue[g.Key] = (rank, count);
                rank += count;
            }
        }

        public SubtitleMetricScope ScopeOf(double value)
        {
            var (rank, count) = _rankByValue[value];
            bool hasHensachi = _std > 0;
            double hensachi = hasHensachi ? 50.0 + 10.0 * (value - _mean) / _std : 50.0;
            return new SubtitleMetricScope
            {
                Rank = rank,
                Total = _total,
                TieLabel = count > 1 ? $"同率 {count} 話" : "",
                Hensachi = hasHensachi ? hensachi.ToString("0.00", CultureInfo.InvariantCulture) : "—",
                HasHensachi = hasHensachi,
                GaugePct = HensachiGauge.Percent(hensachi),
                Hist = _hist
            };
        }
    }
}

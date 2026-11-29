using System.Globalization;

namespace PrecureDataStars.SiteBuilder.Utilities;

/// <summary>
/// 各話のページの偏差値ゲージ（パート尺統計・サブタイトル分析）の共通の計算。
/// ゲージは偏差値 25〜75 を全幅に割り当て、背景に同じ範囲の母集団の分布（棒）を敷く。
/// 偏差値は 50 + 10 × (値 − 平均) ÷ 標準偏差（標準偏差は母集団のもの）。
/// </summary>
public static class HensachiGauge
{
    /// <summary>ゲージ背景の分布の棒の数。棒の幅は (75 − 25) ÷ 25 = 偏差値 2.0 きざみ。</summary>
    public const int BinCount = 25;

    /// <summary>値の並びの平均と標準偏差（母集団）。空なら (0, 0)。</summary>
    public static (double Mean, double Std) MeanStd(IReadOnlyList<double> values)
    {
        int n = values.Count;
        if (n == 0) return (0, 0);
        double mean = values.Average();
        double std = Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / n);
        return (mean, std);
    }

    /// <summary>
    /// 値の並びを偏差値 25〜75 の棒に割り、いちばん多い棒 = 100 にそろえた高さ % の配列を返す。
    /// 範囲外の偏差値は端の棒に入れる（印を端に寄せるのと同じ扱い）。
    /// 1 件以上ある棒は最低 6% の高さにして、少ないが在ることが見えるようにする。
    /// 標準偏差が 0（全部が同じ値）なら中央の棒に積む。
    /// </summary>
    public static int[] Bins(IReadOnlyList<double> values)
    {
        var counts = new int[BinCount];
        if (values.Count == 0) return counts;

        var (mean, std) = MeanStd(values);
        foreach (var v in values)
        {
            double hensachi = std == 0 ? 50.0 : 50.0 + 10.0 * (v - mean) / std;
            int bin = (int)Math.Floor((hensachi - 25.0) / 50.0 * BinCount);
            counts[Math.Clamp(bin, 0, BinCount - 1)]++;
        }

        int max = counts.Max();
        return counts
            .Select(c => c == 0 ? 0 : Math.Max(6, (int)Math.Round(c * 100.0 / max)))
            .ToArray();
    }

    /// <summary>偏差値を 25〜75 のゲージ上の位置（左から 0〜100%）にする。範囲外は端に寄せる。style 属性用。</summary>
    public static string Percent(double hensachi)
    {
        var pct = Math.Clamp((hensachi - 25.0) / 50.0 * 100.0, 0.0, 100.0);
        return pct.ToString("0.#", CultureInfo.InvariantCulture);
    }
}

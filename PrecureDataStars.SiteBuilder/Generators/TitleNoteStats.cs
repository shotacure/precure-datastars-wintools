namespace PrecureDataStars.SiteBuilder.Generators;

/// <summary>
/// 人物詳細の題の括弧（<c>PersonsGenerator.BuildPersonTitleNote</c>）が、決め方の何番で決まったかの人数を数える。
/// ビルドの最後に 1 行で出して、括弧の付き方の内訳を確かめるのに使う。
/// </summary>
internal static class TitleNoteStats
{
    private static readonly int[] Counts = new int[8];
    /// <summary>1 人ぶんを数える（並列の描画から呼ばれる）。</summary>
    public static void Record(int rule)
    {
        if (rule is >= 1 and <= 7) System.Threading.Interlocked.Increment(ref Counts[rule]);
    }

    /// <summary>内訳の 1 行（「題の括弧: 主な役職 120 / 歌 30 / …」）。</summary>
    public static string Summary()
        => $"題の括弧: 主な役職 {Counts[1]} / 歌 {Counts[2]} / 声の役 {Counts[3]} / ほかの役職 {Counts[4]} / 音楽だけ {Counts[5]} / ぷちきゅあだけ {Counts[6]} / 括弧なし {Counts[7]}";
}

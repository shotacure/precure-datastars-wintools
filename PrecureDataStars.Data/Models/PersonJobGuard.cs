namespace PrecureDataStars.Data.Models;

/// <summary>
/// 名義の人物（主人物）の見分けの括弧（<c>persons.disambiguation</c>）と、これまでの仕事の区分ごとの行の数。
/// 一括入力で、名前だけで既存の名義に当たったときに、同じ名前の別の人へ取り違えてつながないかを照らすのに使う
/// （<c>PersonAliasesRepository.GetPersonJobGuardByAliasAsync</c>）。
/// 区分は 3 つ：声（声の出演・キャラの声として歌った行）／スタッフ（声と音楽の筋でないクレジットの役職）／
/// 音楽（音楽の筋のクレジットの役職・盤のクレジット・作詞作曲編曲・劇伴のクレジット・本人の名義の歌）。
/// </summary>
/// <param name="PersonId">主人物の person_id。</param>
/// <param name="Disambiguation">見分けの括弧。無ければ null。</param>
/// <param name="VoiceCount">声の行の数。</param>
/// <param name="StaffCount">スタッフの行の数。</param>
/// <param name="MusicCount">音楽の行の数。</param>
public sealed record PersonJobGuard(int PersonId, string? Disambiguation, int VoiceCount, int StaffCount, int MusicCount)
{
    /// <summary>これまでに何かの仕事の行があるか（無ければ区分の照らし合わせをしない）。</summary>
    public bool HasAnyJob => VoiceCount + StaffCount + MusicCount > 0;
}

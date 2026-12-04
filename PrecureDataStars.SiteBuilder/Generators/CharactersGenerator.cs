using PrecureDataStars.Data.Db;
using PrecureDataStars.Data.Models;
using PrecureDataStars.Data.Repositories;
using PrecureDataStars.SiteBuilder.Pipeline;
using PrecureDataStars.SiteBuilder.Rendering;
using PrecureDataStars.SiteBuilder.Utilities;

namespace PrecureDataStars.SiteBuilder.Generators;

/// <summary>キャラクター索引（/characters/）と詳細（/characters/{character_id}/）の生成。</summary>
public sealed class CharactersGenerator
{
    private readonly BuildContext _ctx;
    private readonly PageRenderer _page;
    private readonly CreditInvolvementIndex _index;

    /// <summary>character_alias_id → (song_id, role_code)。キャラが CHARACTER_WITH_CV で歌った録音を、当該キャラの
    /// 担当として集約した「楽曲」セクション用索引。<c>GenerateAsync</c> で 1 度だけ詰めて使い回す。</summary>
    private IReadOnlyDictionary<int, IReadOnlyList<(int SongId, string RoleCode)>>? _charSongRolesByAlias;

    /// <summary>character_alias_id → (song_id → そのキャラが歌った録音)。出典シリーズ・版（VariantLabel）を録音から
    /// 正確に解決するための索引。同一曲を複数録音で歌っている場合は出典が最も早い録音を採る。</summary>
    private IReadOnlyDictionary<int, IReadOnlyDictionary<int, SongRecording>>? _charSungRecordingByAlias;

    /// <summary>年表の歌の日付（盤の発売日）を引く。</summary>
    private readonly DiscsRepository _discsRepo;
    private readonly ProductsRepository _productsRepo;
    /// <summary>キャラクター詳細の年表の組み立て（詳細ページを作る前に 1 度だけ作る）。</summary>
    private CreditTimelineBuilder? _timelineBuilder;

    /// <summary>person_alias_id → person_id（声優名を人物詳細へリンクするための逆引き。共有名義は並び先頭の人物にリンクする）。
    /// <c>GenerateAsync</c> の冒頭で 1 度だけ詰め、声の出演履歴とゲストキャラクターページで使い回す。
    /// 人物に紐付かない名義（ユニット名義など）はキーを持たず、リンクなしの文字で出す。</summary>
    private Dictionary<int, int> _personIdByAlias = new();
    /// <summary>人物が 1 人だけの名義（共同名義を除く）。声優の名義に今の名乗りを小さく添えるか（<see cref="AliasNote"/>）の判定に使う。</summary>
    private HashSet<int> _singlePersonAliasIds = new();

    private readonly CharactersRepository _charactersRepo;
    private readonly CharacterAliasesRepository _characterAliasesRepo;
    private readonly CharacterFamilyRelationsRepository _familyRepo;
    private readonly CharacterRelationKindsRepository _relationKindsRepo;
    private readonly CharacterKindsRepository _characterKindsRepo;
    private readonly PersonAliasesRepository _personAliasesRepo;
    // プリキュア固有プロフィール（4 区分名義 / 学校 / 学年・組 / 家業 / 専属声優）を
    // キャラクター詳細ページ内に統合表示するための追加リポジトリ。
    // 旧来は PrecuresGenerator が同情報を `/precures/{id}/` に出していたが、PRECURE 種別の
    // キャラクター詳細ページが 100% 上位互換となるよう、本ジェネレータからも引く。
    private readonly PrecuresRepository _precuresRepo;
    private readonly PersonsRepository _personsRepo;
    /// <summary>プロフィールの出典（よみ・誕生日・学校などに付ける脚注）。</summary>
    private readonly EntitySourcesRepository _sourcesRepo;
    /// <summary>character_id → 脚注の並びと本文の番号。<c>GenerateAsync</c> の冒頭で 1 度だけ詰める。</summary>
    private IReadOnlyDictionary<int, EntitySourceFootnotes> _sourcesByCharacter = new Dictionary<int, EntitySourceFootnotes>();

    public CharactersGenerator(
        BuildContext ctx,
        PageRenderer page,
        IConnectionFactory factory,
        CreditInvolvementIndex index)
    {
        _ctx = ctx;
        _page = page;
        _index = index;

        _charactersRepo = new CharactersRepository(factory);
        _characterAliasesRepo = new CharacterAliasesRepository(factory);
        _familyRepo = new CharacterFamilyRelationsRepository(factory);
        _relationKindsRepo = new CharacterRelationKindsRepository(factory);
        _characterKindsRepo = new CharacterKindsRepository(factory);
        _personAliasesRepo = new PersonAliasesRepository(factory);
        _precuresRepo = new PrecuresRepository(factory);
        _personsRepo = new PersonsRepository(factory);
        _sourcesRepo = new EntitySourcesRepository(factory);
        _discsRepo = new DiscsRepository(factory);
        _productsRepo = new ProductsRepository(factory);
    }

    public async Task GenerateAsync(CancellationToken ct = default)
    {
        _ctx.Logger.Section("Generating characters");

        _personIdByAlias = new Dictionary<int, int>();
        var personCountByAlias = new Dictionary<int, int>();
        foreach (var (personId, personAliasIds) in _ctx.AliasIdsByPerson)
            foreach (var aid in personAliasIds)
            {
                _personIdByAlias.TryAdd(aid, personId);
                personCountByAlias[aid] = personCountByAlias.GetValueOrDefault(aid) + 1;
            }
        _singlePersonAliasIds = personCountByAlias.Where(kv => kv.Value == 1).Select(kv => kv.Key).ToHashSet();

        var allCharacters = (await _charactersRepo.GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false)).ToList();
        var allAliases = (await _characterAliasesRepo.GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false)).ToList();
        var allKinds = (await _characterKindsRepo.GetAllAsync(ct).ConfigureAwait(false)).ToList();
        var allRelationKinds = (await _relationKindsRepo.GetAllAsync(ct).ConfigureAwait(false)).ToList();
        var allPersonAliases = (await _personAliasesRepo.GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false)).ToList();
        // プリキュア固有プロフィールを詰めるため、precures と persons を 1 度だけロード。
        // precures は trigger により 4 名義 FK が同一 character_id を指す業務ルールを満たすので、
        // transform_alias_id から character_id を逆引きして「キャラ → 紐付く precure」辞書を組む。
        var allPrecures = (await _precuresRepo.GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false)).ToList();
        var allPersons = (await _personsRepo.GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false)).ToList();
        // 出典は全件を読み、キャラクターごとの脚注と本文の番号にしておく（詳細ページの組み立ての前に 1 度だけ）。
        _sourcesByCharacter = EntitySourceFootnotes.ByCharacter(await _sourcesRepo.GetAllAsync(ct).ConfigureAwait(false));

        var charactersById = allCharacters.ToDictionary(c => c.CharacterId);
        var aliasesByCharacter = allAliases.GroupBy(a => a.CharacterId).ToDictionary(g => g.Key, g => g.ToList());
        var aliasById = allAliases.ToDictionary(a => a.AliasId);
        var kindMap = allKinds.ToDictionary(k => k.CharacterKindCode, k => k, StringComparer.Ordinal);
        var relationKindMap = allRelationKinds.ToDictionary(r => r.RelationCode, r => r, StringComparer.Ordinal);
        var personAliasById = allPersonAliases.ToDictionary(a => a.AliasId);
        var personsById = allPersons.ToDictionary(p => p.PersonId);
        // character_id → Precure の辞書（transform_alias_id 由来の character_id でキーリング）。
        // 同一キャラに複数 precure が紐付くことは仕様上ないが、念のため最小 PrecureId を優先採用する。
        var precureByCharacter = new Dictionary<int, Precure>();
        foreach (var pr in allPrecures.OrderBy(p => p.PrecureId))
        {
            if (!aliasById.TryGetValue(pr.TransformAliasId, out var ta)) continue;
            if (!precureByCharacter.ContainsKey(ta.CharacterId))
            {
                precureByCharacter[ta.CharacterId] = pr;
            }
        }

        // 「楽曲」セクション用：character_alias → 歌った曲 / 録音 の索引を 1 度だけ前計算。
        // song_recording_singers の CHARACTER_WITH_CV（主名義 character_alias_id ＋ スラッシュ相方
        // slash_character_alias_id）から、キャラが歌った曲（role_code）と、出典・版の解決に使う「歌った録音」を集約する。
        // ユニット名義の CHARACTER メンバーも ExpandSingerParticipants 経由で同じく集約する。
        if (_charSongRolesByAlias is null)
        {
            var rolesBucket = new Dictionary<int, List<(int SongId, string RoleCode)>>();
            var sungRecBucket = new Dictionary<int, Dictionary<int, SongRecording>>();
            void AddCharRole(int caId, int songId, string roleCode)
            {
                if (!rolesBucket.TryGetValue(caId, out var list)) { list = new List<(int, string)>(); rolesBucket[caId] = list; }
                list.Add((songId, roleCode));
            }
            void AddCharRec(int caId, SongRecording rec)
            {
                if (!sungRecBucket.TryGetValue(caId, out var bySong)) { bySong = new Dictionary<int, SongRecording>(); sungRecBucket[caId] = bySong; }
                if (!bySong.TryGetValue(rec.SongId, out var existing)
                    || _ctx.RecordingSeriesStart(rec) < _ctx.RecordingSeriesStart(existing))
                    bySong[rec.SongId] = rec;
            }
            foreach (var (recId, singers) in _ctx.SingersByRecording)
            {
                if (!_ctx.SongRecordingById.TryGetValue(recId, out var rec)) continue;
                foreach (var s in singers)
                {
                    // ユニット名義（PERSON 行）で歌唱された録音も、CHARACTER メンバーのキャラへ展開して拾う。
                    // 2 人目の声優がいる行では同じキャラが声優ごとに参加者として返るので、キャラは行ごとに 1 回だけ積む。
                    foreach (var caId in _ctx.ExpandSingerParticipants(s).Select(p => p.CharacterAliasId).OfType<int>().Distinct())
                    {
                        AddCharRole(caId, rec.SongId, s.RoleCode);
                        AddCharRec(caId, rec);
                    }
                }
            }
            _charSongRolesByAlias = rolesBucket.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<(int SongId, string RoleCode)>)kv.Value);
            _charSungRecordingByAlias = sungRecBucket.ToDictionary(kv => kv.Key, kv => (IReadOnlyDictionary<int, SongRecording>)kv.Value);
        }

        // 年表の組み立て（キャラの名義で歌った歌は、キャラの名義ごとの索引から引く）。
        _timelineBuilder ??= new CreditTimelineBuilder(
            _ctx,
            await MusicTimelineDates.LoadAsync(_ctx, _discsRepo, _productsRepo, ct).ConfigureAwait(false),
            _charSongRolesByAlias,
            _charSungRecordingByAlias);

        // 索引ページ。
        GenerateIndex(allCharacters, aliasesByCharacter, kindMap);

        // 詳細ページ。単発キャラは個別ページを作らず、シリーズごとのゲストキャラクターページにまとめる。
        int detailCount = 0;
        foreach (var c in allCharacters)
        {
            if (_ctx.EntityUrls.IsGuestCharacter(c.CharacterId)) continue;
            // ピンポイントビルドで書かないページは、組み立てごと飛ばす（件数には数える）。
            if (!_page.IsTarget(PathUtil.CharacterUrl(c.CharacterId))) { detailCount++; continue; }
            await GenerateDetailAsync(c, aliasesByCharacter, aliasById, charactersById,
                kindMap, relationKindMap, personAliasById,
                precureByCharacter, personsById, ct).ConfigureAwait(false);
            detailCount++;
        }

        // ゲストキャラクターページ（/characters/guests/{series_slug}/）。
        int guestPageCount = GenerateGuestPages(charactersById, aliasesByCharacter, kindMap, personAliasById);

        _ctx.Logger.Success($"characters: 索引 1 + 詳細 {detailCount} + ゲスト {guestPageCount} ページ");
    }

    /// <summary><c>/characters/</c>（キャラクター索引）。所属シリーズ（最早登場シリーズ）で大セクションに分け、シリーズ内は種別（character_kind）サブセクション → クレジット順で並べる。所属未確定（クレジット皆無）は末尾「その他」。
    /// 最終話バトンタッチと映画タイアップのキャラクター（<see cref="CharacterHomeResolver"/>）は、本来の作品（次の TV シリーズ・映画）を
    /// 所属シリーズにし、顔を出した TV シリーズの大セクションにも、末尾の小見出し「最終話バトンタッチ」「映画タイアップ」で並べる。</summary>
    private void GenerateIndex(
        IReadOnlyList<Character> characters,
        IReadOnlyDictionary<int, List<CharacterAlias>> aliasesByCharacter,
        IReadOnlyDictionary<string, CharacterKind> kindMap)
    {
        // 各キャラの登場量を TV 系（話）と映画系（本）で分けて集計する。
        // 名義（alias）跨ぎの重複は (SeriesId, EpisodeNo) / SeriesId 単位で排除する。
        // TV 系（series_kinds.credit_attach_to='EPISODE'）：登場話数を加算。
        // 映画系（'SERIES'：MOVIE / MOVIE_SHORT / SPRING / EVENT）：当該シリーズに関与が 1 件以上で 1 本。
        // 大人向けスピンオフ（OTONA）：登場話数を TV と分けて加算（🌙）。
        (int Episode, int Movie, int OtonaEpisode) CountAppearances(int characterId)
            => aliasesByCharacter.TryGetValue(characterId, out var aliases)
                ? CharacterAppearanceCounter.Count(_ctx, _index, aliases.Select(a => a.AliasId))
                : (0, 0, 0);

        // クレジットに 1 件でも登場するか（リンクの下線シグナル分け用）。
        bool HasAnyInvolvement(int characterId) =>
            aliasesByCharacter.TryGetValue(characterId, out var aliases)
            && aliases.Any(a => _index.VoiceCastByCharacterAlias.ContainsKey(a.AliasId));

        // 各キャラの「最も早くクレジットされた位置」と、その所属（＝最早登場）シリーズ ID を求める。
        // 大セクションはこの所属シリーズで束ね、シリーズ内の並びはクレジット順に統一する。
        // CreditSeq は CreditInvolvementIndex がクレジット階層の表示順
        // （credit_kind → credit_id → card_seq → … → entry_seq）で採番した 0 始まりの出現連番。
        // クレジットが一切無いキャラは SeriesId=0（末尾「その他」セクション送り）。
        // onlySeriesId を渡すと、その作品の中での最も早い位置を返す（最終話バトンタッチ・映画タイアップのキャラを本来の作品の中で並べるときに使う）。
        (long Start, int EpNo, int Seq, int SeriesId) FirstCreditKey(int characterId, int? onlySeriesId = null)
        {
            long bestStart = long.MaxValue;
            int bestEpNo = int.MaxValue;
            int bestSeq = int.MaxValue;
            int bestSeriesId = 0;
            if (!aliasesByCharacter.TryGetValue(characterId, out var aliases))
                return (bestStart, bestEpNo, bestSeq, bestSeriesId);

            foreach (var a in aliases)
            {
                if (!_index.VoiceCastByCharacterAlias.TryGetValue(a.AliasId, out var invs)) continue;
                foreach (var inv in invs)
                {
                    if (onlySeriesId is int only && inv.SeriesId != only) continue;
                    long start = _ctx.SeriesStartDate(inv.SeriesId).DayNumber;
                    int epNo = inv.EpisodeId is int eid
                        ? (_ctx.LookupEpisode(inv.SeriesId, eid)?.SeriesEpNo ?? int.MaxValue)
                        : 0; // シリーズスコープは最早扱い
                    int seq = inv.CreditSeq;
                    // 放送開始日 → series_id（同じ日の映画と併映の短編は本編が先）→ 話数 → クレジットの位置。
                    int curSeriesId = bestSeriesId == 0 ? int.MaxValue : bestSeriesId;
                    if (start < bestStart
                        || (start == bestStart && inv.SeriesId < curSeriesId)
                        || (start == bestStart && inv.SeriesId == curSeriesId && epNo < bestEpNo)
                        || (start == bestStart && inv.SeriesId == curSeriesId && epNo == bestEpNo && seq < bestSeq))
                    {
                        bestStart = start;
                        bestEpNo = epNo;
                        bestSeq = seq;
                        bestSeriesId = inv.SeriesId;
                    }
                }
            }
            return (bestStart, bestEpNo, bestSeq, bestSeriesId);
        }

        // 最終話バトンタッチ（前の TV シリーズの最終話にだけ顔を出した、次の TV シリーズのキャラ）か、
        // 映画タイアップ（映画の公開の前に TV シリーズへ 1 話だけ顔を出した、映画のキャラ）かどうか。
        CharacterHome? BatonOf(int characterId) =>
            aliasesByCharacter.TryGetValue(characterId, out var aliases)
                ? CharacterHomeResolver.Resolve(_ctx, aliases
                    .Where(a => _index.VoiceCastByCharacterAlias.ContainsKey(a.AliasId))
                    .SelectMany(a => _index.VoiceCastByCharacterAlias[a.AliasId]))
                : null;

        // 各キャラを 1 度だけ集計してワーキングエントリ化（重い lookup の二度引きを避ける）。
        // Key は所属シリーズとその中での並びのキー。最終話バトンタッチ・映画タイアップのキャラは本来の作品を所属にし、並びも本来の作品の中での位置にする。
        // FromKey はそのキャラの、顔を出した TV シリーズでの位置（小見出し「最終話バトンタッチ」「映画タイアップ」の並びに使う）。
        var entries = characters
            .Select(c =>
            {
                var (ep, mv, ot) = CountAppearances(c.CharacterId);
                var baton = BatonOf(c.CharacterId);
                var firstKey = FirstCreditKey(c.CharacterId);
                var key = baton is null ? firstKey : FirstCreditKey(c.CharacterId, baton.HomeSeriesId);
                return (Ch: c, Key: key, Baton: baton, FromKey: firstKey, Ep: ep, Mv: mv, Ot: ot, Has: HasAnyInvolvement(c.CharacterId), Unaired: false);
            })
            .ToList();

        // 本編未登場のキャラ（声の出演のクレジットが 1 つも無い）は、家族関係でつながるキャラの所属シリーズ
        // （複数あれば放送・公開の始まりがいちばん早いもの）の欄の末尾に、小見出し「本編未登場」で並べる。
        // つながるキャラの所属シリーズも決まらないキャラだけが、末尾の「その他（未登場）」に残る。
        var seriesByCharacter = entries
            .Where(e => e.Key.SeriesId != 0 && _ctx.SeriesById.ContainsKey(e.Key.SeriesId))
            .ToDictionary(e => e.Ch.CharacterId, e => e.Key.SeriesId);
        int RelativeSeriesId(int characterId) =>
            (_ctx.FamilyRelationsByCharacter.TryGetValue(characterId, out var relations)
                ? relations
                : Array.Empty<CharacterFamilyRelation>())
            .Select(r => seriesByCharacter.TryGetValue(r.RelatedCharacterId, out var sid) ? sid : 0)
            .Where(sid => sid != 0)
            .OrderBy(sid => _ctx.SeriesStartDate(sid))
            .ThenBy(sid => sid)
            .FirstOrDefault();
        entries = entries
            .Select(e => e.Key.SeriesId == 0 && RelativeSeriesId(e.Ch.CharacterId) is int home and not 0
                ? (e.Ch, Key: (Start: long.MaxValue, EpNo: int.MaxValue, Seq: int.MaxValue, SeriesId: home),
                   e.Baton, e.FromKey, e.Ep, e.Mv, e.Ot, e.Has, Unaired: true)
                : e)
            .ToList();

        // 顔を出した TV シリーズ → そこへ並べるキャラの行（クレジット順）。個別ページを持つキャラだけを並べる
        // （個別ページを持たないキャラは、本来の作品の「その他のキャラクター」のページにまとまっている）。
        // 最終話バトンタッチと映画タイアップで別々に持つ。
        Dictionary<int, IReadOnlyList<CharacterIndexRow>> RowsByFromSeries(CharacterHomeKind kind) => entries
            .Where(e => e.Baton is not null && e.Baton.Kind == kind && !_ctx.EntityUrls.IsGuestCharacter(e.Ch.CharacterId))
            .GroupBy(e => e.Baton!.FromSeriesId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<CharacterIndexRow>)g
                    .OrderBy(x => x.FromKey.Seq)
                    .ThenBy(x => x.Ch.CharacterId)
                    .Select(x => new CharacterIndexRow
                    {
                        CharacterId = x.Ch.CharacterId,
                        Name = x.Ch.Name,
                        NameKana = x.Ch.NameKana ?? "",
                        EpisodeCount = x.Ep,
                        MovieCount = x.Mv,
                        OtonaEpisodeCount = x.Ot,
                        HasInvolvement = x.Has
                    })
                    .ToList());
        var batonRowsByFromSeries = RowsByFromSeries(CharacterHomeKind.FinalEpisodeBaton);
        var tieInRowsByFromSeries = RowsByFromSeries(CharacterHomeKind.MovieTieIn);

        byte KindOrder(string kindCode) =>
            kindMap.TryGetValue(kindCode, out var k) ? (k.DisplayOrder ?? byte.MaxValue) : byte.MaxValue;
        string KindLabel(string kindCode) =>
            kindMap.TryGetValue(kindCode, out var k) ? k.NameJa : kindCode;

        // 大セクション = 所属シリーズ（最早登場シリーズ）。放送開始日昇順、所属未確定は末尾「その他」。
        // シリーズ内は種別サブセクション（kind マスタ display_order 順）→ クレジット順で並べる。
        var sections = entries
            .GroupBy(e => e.Key.SeriesId)
            .Select(g =>
            {
                int seriesId = g.Key;
                bool isOther = seriesId == 0 || !_ctx.SeriesById.ContainsKey(seriesId);
                var series = isOther ? null : _ctx.SeriesById[seriesId];

                // 単発キャラは種別サブセクションに並べず、末尾のゲストキャラクターページへのリンク 1 行にまとめる
                // （単発キャラの置き場の作品は所属シリーズと同じ決め方なので、ここで数えれば足りる）。
                int guestCount = g.Count(e => _ctx.EntityUrls.IsGuestCharacter(e.Ch.CharacterId));

                // 「その他」にまとめると行が増えない作品（種別ごとの欄に並べたときに増える行が「その他」のブロック以下）は、
                // まとめずに種別ごとの欄へ名前だけを並べる。個別ページは持たないので、リンクは付けない。
                bool expandGuests = guestCount > 0 && !isOther && ShouldExpandGuests(
                    g.Where(e => !e.Unaired && !_ctx.EntityUrls.IsGuestCharacter(e.Ch.CharacterId)).Select(e => e.Ch.CharacterKind),
                    g.Where(e => _ctx.EntityUrls.IsGuestCharacter(e.Ch.CharacterId)).Select(e => e.Ch.CharacterKind));

                var kindGroups = g
                    .Where(e => !e.Unaired && (expandGuests || !_ctx.EntityUrls.IsGuestCharacter(e.Ch.CharacterId)))
                    .GroupBy(e => e.Ch.CharacterKind)
                    .OrderBy(kg => KindOrder(kg.Key))
                    .ThenBy(kg => kg.Key, StringComparer.Ordinal)
                    .Select(kg => new CharacterKindSubsection
                    {
                        KindLabel = KindLabel(kg.Key),
                        Members = kg
                            // クレジット順（最早 → 同話数内はクレジット出現位置順）。
                            // 完全同点・クレジット皆無時は character_id（表示順）で安定化する。
                            .OrderBy(x => x.Key.Start)
                            .ThenBy(x => x.Key.EpNo)
                            .ThenBy(x => x.Key.Seq)
                            .ThenBy(x => x.Ch.CharacterId)
                            .Select(x => new CharacterIndexRow
                            {
                                CharacterId = x.Ch.CharacterId,
                                Name = x.Ch.Name,
                                NameKana = x.Ch.NameKana ?? "",
                                EpisodeCount = x.Ep,
                                MovieCount = x.Mv,
                                OtonaEpisodeCount = x.Ot,
                                HasInvolvement = x.Has,
                                NoLink = _ctx.EntityUrls.IsGuestCharacter(x.Ch.CharacterId)
                            })
                            .ToList()
                    })
                    .ToList();

                return new
                {
                    IsOther = isOther,
                    SeriesStart = isOther ? long.MaxValue : _ctx.SeriesStartDate(seriesId).DayNumber,
                    SeriesId = seriesId,
                    Section = new CharacterSeriesSection
                    {
                        SeriesTitle = isOther ? "その他（未登場）" : series!.Title,
                        SeriesSlug = isOther ? "" : series!.Slug,
                        SeriesStartYearLabel = isOther ? "" : series!.StartDate.Year.ToString(),
                        MemberCount = g.Count(),
                        KindGroups = kindGroups,
                        GuestCount = guestCount,
                        GuestPageUrl = guestCount > 0 && !isOther && !expandGuests ? PathUtil.GuestCharactersUrl(series!.Slug) : "",
                        BatonMembers = batonRowsByFromSeries.TryGetValue(seriesId, out var batonRows)
                            ? batonRows
                            : Array.Empty<CharacterIndexRow>(),
                        TieInMembers = tieInRowsByFromSeries.TryGetValue(seriesId, out var tieInRows)
                            ? tieInRows
                            : Array.Empty<CharacterIndexRow>(),
                        UnairedMembers = g.Where(e => e.Unaired)
                            .OrderBy(x => x.Ch.CharacterId)
                            .Select(x => new CharacterIndexRow
                            {
                                CharacterId = x.Ch.CharacterId,
                                Name = x.Ch.Name,
                                NameKana = x.Ch.NameKana ?? "",
                                EpisodeCount = x.Ep,
                                MovieCount = x.Mv,
                                OtonaEpisodeCount = x.Ot,
                                HasInvolvement = x.Has
                            })
                            .ToList()
                    }
                };
            })
            .OrderBy(s => s.IsOther ? 1 : 0)
            .ThenBy(s => s.SeriesStart)
            .ThenBy(s => s.SeriesId)
            .Select(s => s.Section)
            .ToList();

        // 登場回数順タブ：個別ページを持つキャラ（単発のゲストは除く）のうち登場のあるものを 1 リストに、
        // 登場話数・登場本数・大人向けスピンオフの登場話数の合計が多い順に並べる。同数は初登場の早い順（クレジット順）。
        var countRows = entries
            .Where(e => !_ctx.EntityUrls.IsGuestCharacter(e.Ch.CharacterId) && (e.Ep + e.Mv + e.Ot) > 0)
            .OrderByDescending(e => e.Ep + e.Mv + e.Ot)
            .ThenBy(e => e.Key.Start)
            .ThenBy(e => e.Key.SeriesId)
            .ThenBy(e => e.Key.EpNo)
            .ThenBy(e => e.Key.Seq)
            .ThenBy(e => e.Ch.CharacterId)
            .Select(e => new CharacterIndexRow
            {
                CharacterId = e.Ch.CharacterId,
                Name = e.Ch.Name,
                NameKana = e.Ch.NameKana ?? "",
                EpisodeCount = e.Ep,
                MovieCount = e.Mv,
                OtonaEpisodeCount = e.Ot,
                HasInvolvement = e.Has
            })
            .ToList();

        var content = new CharactersIndexModel
        {
            Sections = sections,
            CountRows = countRows,
            TotalCount = characters.Count,
        };
        var layout = new LayoutModel
        {
            // 題（<title>・og:title）は、検索で打たれる言葉（「プリキュア キャラクター 一覧」）をそのまま入れた形。
            // ページの見出し・パンくず・カードの見出しは「歴代キャラクター」のまま。
            PageTitle = "歴代プリキュアキャラクター一覧",
            // 本文リード行と同じ母数をカードにも置く。
            OgCard = new OgCardSpec(Kicker: "", Title: "歴代キャラクター")
            {
                // カードのリード文（どんなページか。数の代わり、または数の下に添える）。
                // ページの冒頭文（characters-index.sbn の .lead）と同じ文。数だけはページ側で添える。
                Subtitle = "プリキュア・妖精たち・敵・とりまく人々、歴代のキャラクター",
                Badges = new[]
                {
                    new OgCardBadge("キャラクター", $"{characters.Count}人"),
                    new OgCardBadge("作品", $"{sections.Count}作")
                }
            },
            // 説明文は、頭で何の一覧かを言い、続けてページの冒頭文（characters-index.sbn の .lead）と同じ顔ぶれと数を言う。
            MetaDescription = $"歴代プリキュアシリーズのキャラクター一覧。プリキュア・妖精たち・敵・とりまく人々 {characters.Count} 名",
            // 一覧の構造化データ（ItemList）：一覧の並び（作品ごとの節の順）に、個別のページを持つキャラと「その他のキャラクター」のページ。
            JsonLd = ItemListJsonLd.Build(_ctx.Config.BaseUrl, "歴代キャラクター", IndexItemListItems(sections)),
            Breadcrumbs = new[]
            {
                new BreadcrumbItem { Label = "ホーム", Url = "/" },
                new BreadcrumbItem { Label = "歴代キャラクター", Url = "" }
            }
        };
        _page.RenderAndWrite("/characters/", "characters", "characters-index.sbn", content, layout);
    }

    /// <summary><c>/characters/{character_id}/</c>（キャラクター詳細）。</summary>
    private async Task GenerateDetailAsync(
        Character character,
        IReadOnlyDictionary<int, List<CharacterAlias>> aliasesByCharacter,
        IReadOnlyDictionary<int, CharacterAlias> aliasById,
        IReadOnlyDictionary<int, Character> charactersById,
        IReadOnlyDictionary<string, CharacterKind> kindMap,
        IReadOnlyDictionary<string, CharacterRelationKind> relationKindMap,
        IReadOnlyDictionary<int, PersonAlias> personAliasById,
        IReadOnlyDictionary<int, Precure> precureByCharacter,
        IReadOnlyDictionary<int, Person> personsById,
        CancellationToken ct)
    {
        // DB アクセスはすべて事前展開された BuildContext 由来の辞書 lookup に置き換わったため
        // 本メソッド本体に await は残らないが、async シグネチャは将来の DB アクセス追加余地として温存する。
        await Task.CompletedTask;

        var aliases = aliasesByCharacter.TryGetValue(character.CharacterId, out var lst)
            ? lst
            : new List<CharacterAlias>();

        // 名義一覧。alias_id 昇順（時系列情報は持たない仕様）。
        var aliasRows = aliases
            .OrderBy(a => a.AliasId)
            .Select(a => new CharacterAliasRow
            {
                Name = a.Name,
                NameKana = a.NameKana ?? "",
                NameEn = a.NameEn ?? "",
            })
            .ToList();

        // 家族関係は BuildContext.FamilyRelationsByCharacter で全件辞書化済み。
        // per-character の GetByCharacterAsync を発火せず辞書参照で取得する。
        var fams = _ctx.FamilyRelationsByCharacter.TryGetValue(character.CharacterId, out var familyList)
            ? familyList
            : (IReadOnlyList<CharacterFamilyRelation>)Array.Empty<CharacterFamilyRelation>();
        // 並びは相手のキャラがクレジットに初めて載った順（放送日 → その回のクレジット内の位置）。
        // クレジットに一度も載っていない家族は後ろに回し、続柄の表示順（父・母・兄…）→ 手動の表示順で並べる。
        var familyRows = fams
            .Where(f => charactersById.ContainsKey(f.RelatedCharacterId))
            .OrderBy(f => FirstCreditKey(f.RelatedCharacterId, aliasesByCharacter))
            .ThenBy(f => relationKindMap.TryGetValue(f.RelationCode, out var rk) ? rk.DisplayOrder ?? byte.MaxValue : byte.MaxValue)
            .ThenBy(f => f.DisplayOrder ?? byte.MaxValue)
            .Select(f => new FamilyRelationRow
            {
                RelationLabel = relationKindMap.TryGetValue(f.RelationCode, out var rk) ? rk.NameJa : f.RelationCode,
                RelatedCharacterId = f.RelatedCharacterId,
                RelatedCharacterName = charactersById[f.RelatedCharacterId].Name,
            })
            .ToList();

        // 声の出演履歴：当該キャラの全 alias_id の Involvement を合算。
        var aliasIds = aliases.Select(a => a.AliasId).ToList();
        var voiceRows = BuildVoiceCastRows(aliasIds, aliases.ToDictionary(a => a.AliasId), personAliasById);

        string kindLabel = kindMap.TryGetValue(character.CharacterKind, out var kk) ? kk.NameJa : character.CharacterKind;

        // 誕生日表記（誕生日のあるキャラはすべて表示。生年 PUBLIC なら年付き、それ以外は月日のみ）。
        string birthday = FormatBirthday(character);

        // PRECURE 種別かつ precures に紐付くキャラのみ、プリキュア固有プロフィール（4 区分名義 /
        // 学校 / 学年・組 / 家業 / 専属声優）を追加で詰める。それ以外は null（テンプレ側で非表示）。
        PrecureProfileView? precureProfile = null;
        string keyColor = "";
        string? keyColorGradient = null;
        if (string.Equals(character.CharacterKind, "PRECURE", StringComparison.Ordinal)
            && precureByCharacter.TryGetValue(character.CharacterId, out var precure))
        {
            precureProfile = BuildPrecureProfile(precure, aliasById, personsById);
            keyColor = precure.KeyColor ?? "";
            keyColorGradient = precure.KeyColorGradient;
        }

        // 初登場：声の出演のクレジット（歌唱は含めない）のいちばん早い話。収録範囲外なら null。基本情報と OGP カードで使う。
        var firstAppearance = FirstAppearanceResolver.Resolve(_ctx,
            aliasIds.Where(_index.VoiceCastByCharacterAlias.ContainsKey)
                    .SelectMany(id => _index.VoiceCastByCharacterAlias[id]));

        // 年表：声の出演を演じた声優ごとと、キャラの名義で歌った歌の役職ごとの線表（参加のある期間だけ）。
        var creditTimeline = _timelineBuilder!.BuildForCharacter(aliasIds,
            aliasIds.Where(_index.VoiceCastByCharacterAlias.ContainsKey)
                    .SelectMany(id => _index.VoiceCastByCharacterAlias[id])
                    .ToList());

        var content = new CharacterDetailModel
        {
            CreditTimeline = creditTimeline,
            Timeline = creditTimeline?.Timeline,
            Character = new CharacterView
            {
                CharacterId = character.CharacterId,
                Name = character.Name,
                NameKana = character.NameKana ?? "",
                NameEn = character.NameEn ?? "",
                KindLabel = kindLabel,
                Birthday = birthday,
                FirstAppearanceHtml = firstAppearance?.ToHtml() ?? "",
                OfficialUrl = character.OfficialUrl ?? ""
            },
            Aliases = aliasRows,
            FamilyRelations = familyRows,
            VoiceCastRows = voiceRows,
            // このキャラが CHARACTER_WITH_CV で歌った楽曲（録音単位で出典・版を正確に解決）。
            SongCards = BuildCharacterSongCards(aliasIds),
            // このキャラが劇伴で声を出した曲（bgm_cue_singers。スキャットなど）。
            BgmCards = BuildCharacterBgmCards(aliasIds),
            PrecureProfile = precureProfile,
            Sources = _sourcesByCharacter.TryGetValue(character.CharacterId, out var sources)
                ? sources
                : EntitySourceFootnotes.Empty,
        };

        // MetaDescription を実データから動的構築する。
        var metaDescription = BuildCharacterMetaDescription(character.Name, kindLabel, voiceRows,
            voiceRows.Count > 0 ? "" : BuildFamilyFragment(familyRows, aliasesByCharacter, personAliasById),
            AppearanceFragment(CharacterAppearanceCounter.Count(_ctx, _index, aliasIds)));

        // キャラクター詳細の構造化データは Schema.org の Person 型で代用する。
        string baseUrl = _ctx.Config.BaseUrl;
        string characterUrl = PathUtil.CharacterUrl(character.CharacterId);
        var alternateNames = aliasRows
            .Select(a => a.Name)
            .Where(n => !string.IsNullOrEmpty(n) && !string.Equals(n, character.Name, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var jsonLdDict = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "Person",
            ["name"] = character.Name,
            ["description"] = metaDescription
        };
        if (alternateNames.Count > 0) jsonLdDict["alternateName"] = alternateNames;
        if (!string.IsNullOrEmpty(character.NameEn)) jsonLdDict["givenName"] = character.NameEn;
        if (!string.IsNullOrEmpty(baseUrl)) jsonLdDict["url"] = baseUrl + characterUrl;
        var jsonLd = JsonLdBuilder.Serialize(jsonLdDict);

        var layout = new LayoutModel
        {
            // 敵は「ザケンナー」のように作品をまたいで探される名前が多いので、括弧の頭に初めて出た作品名を入れる。
            PageTitle = BuildCharacterPageTitle(character.Name, voiceRows,
                string.Equals(character.CharacterKind, "VILLAIN", StringComparison.Ordinal) ? firstAppearance?.Series.Title : null),
            MetaDescription = metaDescription,
            Breadcrumbs = new[]
            {
                new BreadcrumbItem { Label = "ホーム", Url = "/" },
                new BreadcrumbItem { Label = "歴代キャラクター", Url = "/characters/" },
                new BreadcrumbItem { Label = character.Name, Url = "" }
            },
            OgType = "profile",
            JsonLd = jsonLd,
            OgCard = BuildOgCard(character, content, firstAppearance,
                CharacterHomeResolver.Resolve(_ctx,
                    aliasIds.Where(_index.VoiceCastByCharacterAlias.ContainsKey)
                            .SelectMany(id => _index.VoiceCastByCharacterAlias[id])),
                keyColor, keyColorGradient)
        };
        _page.RenderAndWrite(PathUtil.CharacterUrl(character.CharacterId), "characters", "characters-detail.sbn", content, layout);
    }

    /// <summary>
    /// <c>/characters/guests/{series_slug}/</c>（ゲストキャラクター）をシリーズごとに書き出す。
    /// 単発キャラ（<see cref="EntityUrlRegistry.IsGuestCharacter"/>）を登場話ごとに見出しで束ね、
    /// 見出しには <c>id="ep{話数}"</c> を付けてキャラへのリンク（<see cref="PathUtil.CharacterUrl"/>）の着地点にする。
    /// 話内の並びはクレジット順（最早のクレジット出現位置。同じ位置は character_id の順）。声優は人物詳細へリンクする。
    /// </summary>
    /// <returns>書き出したページ数。</returns>
    private int GenerateGuestPages(
        IReadOnlyDictionary<int, Character> charactersById,
        IReadOnlyDictionary<int, List<CharacterAlias>> aliasesByCharacter,
        IReadOnlyDictionary<string, CharacterKind> kindMap,
        IReadOnlyDictionary<int, PersonAlias> personAliasById)
    {
        int pages = 0;
        foreach (var (seriesId, characterIds) in _ctx.EntityUrls.GuestCharacterIdsBySeries)
        {
            if (!_ctx.SeriesById.TryGetValue(seriesId, out var series)) continue;

            var rows = new List<(GuestPlacement Placement, int CreditSeq, int CharacterId, GuestCharacterRow Row)>();
            foreach (var characterId in characterIds)
            {
                if (!charactersById.TryGetValue(characterId, out var ch)) continue;
                var placement = _ctx.EntityUrls.GetGuestPlacement(characterId)!;

                var invs = (aliasesByCharacter.TryGetValue(characterId, out var aliases) ? aliases : new List<CharacterAlias>())
                    .Where(a => _index.VoiceCastByCharacterAlias.ContainsKey(a.AliasId))
                    .SelectMany(a => _index.VoiceCastByCharacterAlias[a.AliasId])
                    .OrderBy(i => i.CreditSeq)
                    .ToList();

                var actorLinks = new List<string>();
                var seenActor = new HashSet<string>(StringComparer.Ordinal);
                foreach (var inv in invs)
                {
                    if (inv.PersonAliasId is not int paid || !personAliasById.TryGetValue(paid, out var pa)) continue;
                    string nm = pa.DisplayTextOverride ?? pa.Name;
                    if (string.IsNullOrEmpty(nm) || !seenActor.Add(nm)) continue;
                    actorLinks.Add(PersonLinkWithNoteHtml(paid, nm));
                }

                rows.Add((placement, invs.Count > 0 ? invs[0].CreditSeq : int.MaxValue, characterId, new GuestCharacterRow
                {
                    Name = ch.Name,
                    KindCode = ch.CharacterKind,
                    KindLabel = kindMap.TryGetValue(ch.CharacterKind, out var k) ? k.NameJa : ch.CharacterKind,
                    VoiceActorsHtml = string.Join("、", actorLinks)
                }));
            }
            if (rows.Count == 0) continue;

            var groups = rows
                .GroupBy(r => r.Placement.SeriesEpNo)
                .OrderBy(g => g.Key ?? 0)
                .Select(g => new GuestEpisodeGroup
                {
                    Anchor = EntityUrlRegistry.GuestEpisodeAnchor(g.Key),
                    Label = g.Key is int n ? $"第{n}話" : "登場キャラクター",
                    EpisodeUrl = g.Key is int n2 ? PathUtil.EpisodeUrl(series.Slug, n2) : "",
                    Characters = g
                        .OrderBy(r => r.CreditSeq)
                        .ThenBy(r => r.CharacterId)
                        .Select(r => r.Row)
                        .ToList()
                })
                .ToList();

            var content = new GuestCharactersModel
            {
                SeriesTitle = series.Title,
                SeriesUrl = PathUtil.SeriesUrl(series.Slug),
                SeriesStartYearLabel = series.StartDate.Year.ToString(),
                GuestCount = rows.Count,
                Groups = groups,
            };
            string title = $"『{series.Title}』のその他のキャラクター";
            var layout = new LayoutModel
            {
                PageTitle = title,
                MetaDescription = $"『{series.Title}』のその他のキャラクター {rows.Count} 名",
                OgCard = new OgCardSpec(Kicker: series.Title, Title: "その他のキャラクター")
                {
                    Badges = new[] { new OgCardBadge("キャラクター", $"{rows.Count}人") }
                },
                Breadcrumbs = new[]
                {
                    new BreadcrumbItem { Label = "ホーム", Url = "/" },
                    new BreadcrumbItem { Label = "歴代キャラクター", Url = "/characters/" },
                    new BreadcrumbItem { Label = title, Url = "" }
                }
            };
            _page.RenderAndWrite(PathUtil.GuestCharactersUrl(series.Slug), "characters",
                "characters-guests.sbn", content, layout);
            pages++;
        }
        return pages;
    }

    /// <summary>
    /// キャラクター詳細ページの OGP カードを組み立てる。
    /// 「所属作品 → 名前 → 出演規模のバッジ → 基準点 → 声優」の順で、
    /// 名前だけでは伝わらない「どの作品の誰か」がカード内で完結するようにする。
    /// </summary>
    /// <summary>
    /// キャラクター詳細ページの OGP カードを組み立てる（プロフィール組み）。
    /// 「名前 → 声優 → 登場した作品と話の範囲 → 初登場」の順。登場した話数・本数は出さない（クレジットの入力が進むたびに変わり、数だけでは何をしたキャラクターかが伝わらないため）。
    /// 色帯はプリキュアならイメージカラー（見える濃さに寄せる。グラデーションのプリキュアは色帯と透かしをそのグラデーションで）、
    /// それ以外はキャラクターの藤色。透かしは出身作品の作品名。
    /// </summary>
    private OgCardSpec BuildOgCard(
        Character character,
        CharacterDetailModel content,
        FirstAppearance? firstAppearance,
        CharacterHome? baton,
        string keyColor,
        string? keyColorGradient)
    {
        var voiceActors = content.VoiceCastRows
            .SelectMany(v => v.VoiceActorNames.Split('、', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        // 学校は作品を観れば分かる設定で、カードの限られた面積を割く価値が薄いので出さない。
        var facts = new List<OgCardFactLine>();
        if (voiceActors.Length > 0) facts.Add(new OgCardFactLine("CV", string.Join("、", voiceActors)));
        if (content.PrecureProfile is { } profile && !string.IsNullOrWhiteSpace(profile.FamilyBusiness))
            facts.Add(new OgCardFactLine("家業", profile.FamilyBusiness));

        string bandColor = string.IsNullOrEmpty(keyColor) ? OgCardColors.Character : OgCardColors.ForKeyColor(keyColor);

        // 透かしは出身作品（初登場の作品。収録範囲外で初登場が決まらないときは声の出演履歴の最初の作品）。
        // 最終話バトンタッチ・映画タイアップのキャラは、本来の作品（次の TV シリーズ・映画）。
        string originTitle = (baton is not null && _ctx.SeriesById.TryGetValue(baton.HomeSeriesId, out var homeSeries) ? homeSeries.Title : null)
            ?? firstAppearance?.Series.Title
            ?? content.VoiceCastRows.Select(v => v.SeriesTitle).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))
            ?? "";

        // 登場した作品を 1 項目にまとめて並べる。並びは出番の多い作品から（演じた話の多い作品 → 同じなら声の出演履歴の順）で、
        // 入りきらない作品は描画の側が後ろから落として「ほか」と添える。出番が少ない作品（3 話以下）には話も添える。
        var workItems = content.VoiceCastRows
            .Where(v => !string.IsNullOrWhiteSpace(v.SeriesTitle))
            .GroupBy(v => v.SeriesTitle, StringComparer.Ordinal)
            .OrderByDescending(g => Math.Max(1, g.Sum(v => v.EpisodeCount)))
            .Select(g =>
            {
                int episodes = g.Sum(v => v.EpisodeCount);
                bool showRange = g.Count() == 1 && episodes is >= 1 and <= 3 && !string.IsNullOrWhiteSpace(g.First().RangeLabel);
                return $"『{g.Key}』" + (showRange ? " " + g.First().RangeLabel : "");
            })
            .ToList();
        var works = workItems.Count == 0
            ? Array.Empty<OgCardFactLine>()
            : new[]
            {
                new OgCardFactLine("登場", "")
                {
                    Items = workItems.Take(OgCareerCardParts.GroupItemsMax).ToList(),
                    ItemsHaveMore = workItems.Count > OgCareerCardParts.GroupItemsMax
                }
            };

        // 作品名は透かしで見せるので、前置きの行は置かない。
        return new OgCardSpec(Kicker: "", Title: character.Name)
        {
            InlineFacts = facts,
            Facts = works,
            BandColorHex = bandColor,
            BandGradient = OgCardColors.ForKeyColorGradient(keyColorGradient),
            Watermark = originTitle,
            FootFacts = firstAppearance is null
                ? Array.Empty<OgCardFactLine>()
                : new[] { new OgCardFactLine("初登場", firstAppearance.ToPlainText()) }
        };
    }

    /// <summary>
    /// キャラクター詳細ページの PageTitle（<c>&lt;title&gt;</c>・og:title・シェア文の見出し）を組み立てる。
    /// 検索で「キャラ名＋声優名」の組み合わせに当たるよう、「{キャラ名}(CV:{声優1}、{声優2})」の形にする。
    /// 声優は <see cref="VoiceCastRow.VoiceActorNames"/>（連名連結）を「、」で割って出現順に重複排除し、最大 2 名。
    /// 3 名以上なら末尾に「ほか」を添える。声優が 1 人もいなければキャラ名のみ。
    /// <paramref name="seriesTitle"/>（敵の初登場の作品名）があれば括弧の頭に入れる：「ザケンナー(ふたりはプリキュア・CV:上別府 仁資、滝 知史)」、
    /// 声優がいなければ「ザケンナー(ふたりはプリキュア)」。
    /// </summary>
    private static string BuildCharacterPageTitle(string characterName, IReadOnlyList<VoiceCastRow> voiceRows, string? seriesTitle = null)
    {
        var voiceActors = voiceRows
            .SelectMany(v => string.IsNullOrEmpty(v.VoiceActorNames)
                ? Array.Empty<string>()
                : v.VoiceActorNames.Split('、', StringSplitOptions.RemoveEmptyEntries))
            .Select(n => n.Trim())
            .Where(n => !string.IsNullOrEmpty(n))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        string series = string.IsNullOrWhiteSpace(seriesTitle) ? "" : seriesTitle!.Trim();
        if (voiceActors.Count == 0) return series.Length > 0 ? $"{characterName}({series})" : characterName;

        string cv = string.Join("、", voiceActors.Take(2));
        if (voiceActors.Count > 2) cv += "ほか";
        return series.Length > 0 ? $"{characterName}({series}・CV:{cv})" : $"{characterName}(CV:{cv})";
    }

    /// <summary>
    /// キャラクター詳細の meta description。「種別（2004年『作品』、2005年『作品』ほか）。声：△△。TV 計 6 話・映画 計 2 本に登場」（名前はページ名に出ているので入れない）。
    /// 声の出演のクレジットが無いキャラクターは、作品も声も言えないので、<paramref name="familyFragment"/>（家族関係）を種別の後ろに添える。
    /// </summary>
    private static string BuildCharacterMetaDescription(
        string characterName,
        string kindLabel,
        IReadOnlyList<VoiceCastRow> voiceRows,
        string familyFragment,
        string appearanceFragment)
    {
        const int targetMaxChars = 150;

        // 登場作品（重複を除いて出た順に 2 作品まで）。
        var works = voiceRows
            .Where(v => !string.IsNullOrEmpty(v.SeriesTitle))
            .GroupBy(v => v.SeriesTitle, StringComparer.Ordinal)
            .Select(x => x.First().SeriesStartYearLabel.Length > 0 ? $"{x.First().SeriesStartYearLabel}年『{x.Key}』" : $"『{x.Key}』")
            .ToList();
        var sb = new System.Text.StringBuilder();
        sb.Append(string.IsNullOrWhiteSpace(kindLabel) ? "キャラクター" : kindLabel);
        if (works.Count > 0)
            sb.Append('（').Append(string.Join("、", works.Take(2))).Append(works.Count > 2 ? "ほか" : "").Append('）');

        // 声の出演（最大 2 名）。VoiceActorNames は「、」連結のフリーテキストなので分割する。
        var voices = voiceRows
            .SelectMany(v => string.IsNullOrEmpty(v.VoiceActorNames)
                ? Array.Empty<string>()
                : v.VoiceActorNames.Split('、', StringSplitOptions.RemoveEmptyEntries))
            .Select(n => n.Trim())
            .Where(n => !string.IsNullOrEmpty(n))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (voices.Count > 0)
        {
            string fragment = "。声：" + string.Join("、", voices.Take(2)) + (voices.Count > 2 ? "ほか" : "");
            if (sb.Length + fragment.Length <= targetMaxChars) sb.Append(fragment);
        }
        if (familyFragment.Length > 0 && sb.Length + 1 + familyFragment.Length <= targetMaxChars)
            sb.Append('。').Append(familyFragment);
        if (appearanceFragment.Length > 0 && sb.Length + 1 + appearanceFragment.Length <= targetMaxChars)
            sb.Append('。').Append(appearanceFragment);
        return sb.Length > 0 ? sb.ToString() : characterName;
    }

    /// <summary>
    /// meta description の末尾に添える登場の数（「TV 計 6 話・映画 計 2 本・オトナ 計 3 話に登場」。「計」は、作品の第 N 話と読まれないため）。
    /// 数え方はキャラクター一覧の件数の札と同じ（<see cref="CharacterAppearanceCounter"/>：本線の TV の話・映画の本数・オトナシリーズの話）。
    /// 0 の種類は書かない。どれも 0 なら空文字。
    /// </summary>
    private static string AppearanceFragment((int Episode, int Movie, int OtonaEpisode) count)
    {
        var parts = new List<string>();
        if (count.Episode > 0) parts.Add($"TV 計 {count.Episode} 話");
        if (count.Movie > 0) parts.Add($"映画 計 {count.Movie} 本");
        if (count.OtonaEpisode > 0) parts.Add($"オトナ 計 {count.OtonaEpisode} 話");
        return parts.Count == 0 ? "" : string.Join("・", parts) + "に登場";
    }

    /// <summary>
    /// 声の出演のクレジットが無いキャラクターの説明文に添える家族関係。「姉：花咲つぼみ / キュアブロッサム（2010年『作品』）、祖母：花咲薫子」の形で、
    /// 家族関係の欄の並びの上から 2 人まで。1 人目には、その家族が声の出演で最初に登場した作品を添える（どの作品の家族かが分かるように）。
    /// </summary>
    private string BuildFamilyFragment(
        IReadOnlyList<FamilyRelationRow> familyRows,
        IReadOnlyDictionary<int, List<CharacterAlias>> aliasesByCharacter,
        IReadOnlyDictionary<int, PersonAlias> personAliasById)
    {
        if (familyRows.Count == 0) return "";
        var parts = new List<string>();
        foreach (var f in familyRows.Take(2))
        {
            string part = $"{f.RelationLabel}：{f.RelatedCharacterName}";
            if (parts.Count == 0 && aliasesByCharacter.TryGetValue(f.RelatedCharacterId, out var relAliases))
            {
                var first = BuildVoiceCastRows(relAliases.Select(a => a.AliasId).ToList(), relAliases.ToDictionary(a => a.AliasId), personAliasById)
                    .FirstOrDefault(v => !string.IsNullOrEmpty(v.SeriesTitle));
                if (first is not null)
                    part += first.SeriesStartYearLabel.Length > 0 ? $"（{first.SeriesStartYearLabel}年『{first.SeriesTitle}』）" : $"（『{first.SeriesTitle}』）";
            }
            parts.Add(part);
        }
        return string.Join("、", parts) + (familyRows.Count > 2 ? "ほか" : "");
    }

    /// <summary>
    /// 誕生日表記を組み立てる。 BirthYearVisibility=PUBLIC かつ BirthYear ありなら「YYYY年M月D日」、
    /// 非公開もしくは未設定なら年抜きの「M月D日」。BirthMonth / BirthDay の片方でも未設定なら
    /// 空文字を返す（誕生日行を出さない）。フィクションキャラは生年を持たないことが多いので
    /// 大半は「M月D日」になる。
    /// </summary>
    private static string FormatBirthday(Character c)
    {
        if (c.BirthMonth is not byte m || c.BirthDay is not byte d) return "";
        if (c.BirthYear is ushort y
            && string.Equals(c.BirthYearVisibility, "PUBLIC", StringComparison.Ordinal))
        {
            return $"{y}年{m}月{d}日";
        }
        return $"{m}月{d}日";
    }

    /// <summary>
    /// PRECURE 種別キャラの精細プロフィール（4 区分名義 / 学校 / 学年・組 / 家業 / 専属声優）を
    /// 詰めた DTO を作る。precures テーブルは trigger により 4 名義 FK が同一 character_id を
    /// 指す業務ルールを持つので、4 alias_id をそれぞれ aliasById で解決して並べる。
    /// 専属声優は precures.voice_actor_person_id（Person ID）→ persons.full_name で解決。
    /// </summary>
    private static PrecureProfileView BuildPrecureProfile(
        Precure precure,
        IReadOnlyDictionary<int, CharacterAlias> aliasById,
        IReadOnlyDictionary<int, Person> personsById)
    {
        var aliasEntries = new List<PrecureAliasEntry>();
        AppendPrecureAlias(aliasEntries, "変身前", precure.PreTransformAliasId, aliasById);
        AppendPrecureAlias(aliasEntries, "変身後", precure.TransformAliasId, aliasById);
        if (precure.Transform2AliasId is int t2)
            AppendPrecureAlias(aliasEntries, "変身後 2", t2, aliasById);
        if (precure.AltFormAliasId is int alt)
            AppendPrecureAlias(aliasEntries, "別形態", alt, aliasById);

        string voiceActorName = "";
        int? voiceActorPersonId = precure.VoiceActorPersonId;
        if (voiceActorPersonId is int vid && personsById.TryGetValue(vid, out var vp))
        {
            voiceActorName = vp.FullName;
        }

        return new PrecureProfileView
        {
            PrecureId = precure.PrecureId,
            AliasEntries = aliasEntries,
            VoiceActorName = voiceActorName,
            VoiceActorPersonId = voiceActorPersonId,
            School = precure.School ?? "",
            SchoolClass = precure.SchoolClass ?? "",
            FamilyBusiness = precure.FamilyBusiness ?? ""
        };
    }

    private static void AppendPrecureAlias(
        List<PrecureAliasEntry> sink,
        string label,
        int aliasId,
        IReadOnlyDictionary<int, CharacterAlias> aliasById)
    {
        if (aliasById.TryGetValue(aliasId, out var a))
        {
            sink.Add(new PrecureAliasEntry
            {
                Label = label,
                Name = a.Name,
                NameKana = a.NameKana ?? ""
            });
        }
    }

    /// <summary>キャラが CHARACTER_WITH_CV で歌った楽曲を 1 曲 = 1 カードに集約する。
    /// 出典シリーズ・タイトルは「キャラが歌った録音」から解決する（録音ごとに出典・版が異なり得るため）。
    /// 並びは「歌った録音の recording_id 昇順（カタログ登場順）→ song_id」。
    /// 共通中間処理（song_id 単位の集約 → 歌った録音・出典・種別・役職バッジの解決）は
    /// <see cref="SongCardBuilder"/>（PersonsGenerator と共用）に集約し、本メソッドは
    /// キャラ詳細用 DTO への射影と最終ソートだけを行う。</summary>
    private IReadOnlyList<CharacterSongCard> BuildCharacterSongCards(IReadOnlyList<int> aliasIds)
    {
        if (aliasIds.Count == 0 || _charSongRolesByAlias is null) return Array.Empty<CharacterSongCard>();

        // 共通中間処理。キャラ詳細は「歌った録音」だけが出典ソース（作詞作曲編曲のような曲単位の
        // 仕事を持たない）なので、出典フォールバック用の代表録音索引は渡さない。
        var cores = SongCardBuilder.BuildCores(
            _ctx, aliasIds, _charSongRolesByAlias, _charSungRecordingByAlias, null, _ctx.RoleByCode);
        if (cores.Count == 0) return Array.Empty<CharacterSongCard>();

        // 共通中間表現からキャラ詳細用 DTO へ射影（役職バッジは役職詳細・歌唱ページへの URL 付きの SongRoleBadge）。
        // ソート：歌った録音の recording_id 昇順（カタログ登場順）→ song_id。人物詳細の楽曲と同じ流儀。
        var cards = new List<CharacterSongCard>(cores.Count);
        foreach (var core in cores.OrderBy(c => c.SortRecordingId).ThenBy(c => c.SongId))
        {
            cards.Add(new CharacterSongCard
            {
                SongUrl = core.SongUrl,
                Title = core.Title,
                SeriesTitle = core.SeriesTitle,
                SeriesUrl = core.SeriesUrl,
                SeriesStartYearLabel = core.SeriesStartYearLabel,
                SeriesStartDateRaw = core.SeriesStartDateRaw,
                SortRecordingId = core.SortRecordingId,
                MusicClassLabel = core.MusicClassLabel,
                BadgeClassSuffix = core.BadgeClassSuffix,
                Roles = core.Roles
                    .Select(b => new SongRoleBadge { Code = b.Code, Label = b.Label, Url = PathUtil.SongCardRoleBadgeUrl(b.Code), DisplayOrder = b.DisplayOrder })
                    .ToList()
            });
        }

        return cards;
    }

    /// <summary>
    /// キャラが劇伴の歌い手（bgm_cue_singers。スキャットなど）として参加した劇伴を 1 曲 = 1 カードに集約する。
    /// 歌唱者行は参加者へ展開して照らすので、ユニット名義の CHARACTER メンバーとしての参加も拾う。
    /// カードは劇伴のページのその曲へリンクし、題はメニュー、出典はその劇伴のシリーズ（＋M 番号）。
    /// 並びは「シリーズ開始日昇順 → M 番号昇順」。
    /// </summary>
    private IReadOnlyList<CharacterBgmCard> BuildCharacterBgmCards(IReadOnlyList<int> aliasIds)
    {
        if (aliasIds.Count == 0) return Array.Empty<CharacterBgmCard>();
        var aliasSet = aliasIds.ToHashSet();
        var cards = new List<(DateOnly Start, CharacterBgmCard Card)>();
        foreach (var ((seriesId, mNo), singers) in _ctx.BgmCueSingersByCue)
        {
            var roleCodes = singers
                .Where(s => _ctx.ExpandSingerParticipants(s).Any(p => p.CharacterAliasId is int ca && aliasSet.Contains(ca)))
                .Select(s => s.RoleCode)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (roleCodes.Count == 0 || !_ctx.SeriesById.TryGetValue(seriesId, out var series)) continue;
            var cue = _ctx.BgmCuesBySeries.TryGetValue(seriesId, out var cues)
                ? cues.FirstOrDefault(c => string.Equals(c.MNoDetail, mNo, StringComparison.Ordinal))
                : null;
            cards.Add((series.StartDate, new CharacterBgmCard
            {
                Url = PathUtil.BgmCueAnchorUrl(series.Slug, mNo),
                Title = string.IsNullOrEmpty(cue?.MenuTitle) ? mNo : cue!.MenuTitle!,
                MNoDetail = cue is { IsTempMNo: true } ? "" : mNo,
                SeriesTitle = series.Title,
                SeriesStartYearLabel = _ctx.StartYearLabel(seriesId),
                Roles = roleCodes
                    .Select(code => new SongRoleBadge
                    {
                        Code = code,
                        Label = _ctx.RoleByCode.TryGetValue(code, out var role) && !string.IsNullOrEmpty(role.NameJa) ? role.NameJa : code,
                        Url = PathUtil.MusicRoleBadgeUrl(code),
                        DisplayOrder = _ctx.RoleByCode.TryGetValue(code, out var r2) ? r2.DisplayOrder ?? 0 : 0
                    })
                    .OrderBy(b => b.DisplayOrder)
                    .ToList()
            }));
        }
        return cards
            .OrderBy(x => x.Start)
            .ThenBy(x => x.Card.MNoDetail, StringComparer.Ordinal)
            .Select(x => x.Card)
            .ToList();
    }

    private List<VoiceCastRow> BuildVoiceCastRows(
        IReadOnlyList<int> aliasIds,
        IReadOnlyDictionary<int, CharacterAlias> aliasById,
        IReadOnlyDictionary<int, PersonAlias> personAliasById)
    {
        var all = aliasIds
            .Where(_index.VoiceCastByCharacterAlias.ContainsKey)
            .SelectMany(id => _index.VoiceCastByCharacterAlias[id])
            .ToList();
        if (all.Count == 0) return new List<VoiceCastRow>();

        var rows = new List<VoiceCastRow>();
        foreach (var bySeries in all.GroupBy(i => i.SeriesId).OrderBy(g => _ctx.SeriesStartDate(g.Key)))
        {
            if (!_ctx.SeriesById.TryGetValue(bySeries.Key, out var series)) continue;

            // 作品に付くクレジット（映画のクレジットと、TV の作品の話が出る前の公式の発表）の行には範囲の札を付けない
            // （InvolvementRowBuilder と同じ。TV の作品は、そのキャラに話のクレジットが入ると索引の側で実績の行に切り替わる）。

            // シリーズ内全話数（全話判定用）
            var allSeriesEpNos = _ctx.EpisodesBySeries.TryGetValue(bySeries.Key, out var allEps)
                ? allEps.Select(e => e.SeriesEpNo).ToList()
                : new List<int>();

            // エピソード単位とシリーズ全体スコープを分けて処理
            bool hasSeriesScope = false;

            // エピソード単位は話ごとに声優名（表示名と人物詳細へのリンク HTML）とキャラ名義を集める。
            // 声優が途中で交代したキャラは、後で「同じ声優の組み合わせで演じた話」ごとに行を分ける。
            var episodeActs = new SortedDictionary<int, (List<string> Names, List<string> Links, HashSet<string> Seen, List<string> Aliases, HashSet<string> SeenAlias)>();
            var seriesScopeActorNames = new List<string>();
            var seriesScopeActorLinks = new List<string>();
            var seenScopeActor = new HashSet<string>(StringComparer.Ordinal);
            var seriesScopeAliasNames = new List<string>();
            var seenScopeAlias = new HashSet<string>(StringComparer.Ordinal);

            foreach (var inv in bySeries)
            {
                bool isSeriesScope = !inv.EpisodeId.HasValue;
                (List<string> Names, List<string> Links, HashSet<string> Seen, List<string> Aliases, HashSet<string> SeenAlias)? act = null;
                if (isSeriesScope)
                {
                    hasSeriesScope = true;
                }
                else
                {
                    var ep = _ctx.LookupEpisode(bySeries.Key, inv.EpisodeId!.Value);
                    if (ep is null) continue;
                    if (!episodeActs.TryGetValue(ep.SeriesEpNo, out var a))
                    {
                        a = (new List<string>(), new List<string>(), new HashSet<string>(StringComparer.Ordinal),
                             new List<string>(), new HashSet<string>(StringComparer.Ordinal));
                        episodeActs[ep.SeriesEpNo] = a;
                    }
                    act = a;
                }

                if (inv.PersonAliasId is int paid && personAliasById.TryGetValue(paid, out var pa))
                {
                    string nm = pa.DisplayTextOverride ?? pa.Name;
                    if (!string.IsNullOrEmpty(nm))
                    {
                        if (act is { } e)
                        {
                            if (e.Seen.Add(nm)) { e.Names.Add(nm); e.Links.Add(PersonLinkWithNoteHtml(paid, nm)); }
                        }
                        else if (seenScopeActor.Add(nm)) { seriesScopeActorNames.Add(nm); seriesScopeActorLinks.Add(PersonLinkWithNoteHtml(paid, nm)); }
                    }
                }
                if (inv.CharacterAliasId is int caid && aliasById.TryGetValue(caid, out var ca))
                {
                    if (act is { } e) { if (e.SeenAlias.Add(ca.Name)) e.Aliases.Add(ca.Name); }
                    else              { if (seenScopeAlias.Add(ca.Name)) seriesScopeAliasNames.Add(ca.Name); }
                }
            }

            // シリーズ全体スコープ行（あれば先）
            if (hasSeriesScope)
            {
                rows.Add(new VoiceCastRow
                {
                    SeriesSlug = series.Slug,
                    SeriesTitle = series.Title,
                    SeriesStartYearLabel = series.StartDate.Year.ToString(),
                    RangeLabel = "",
                    IsAllEpisodes = false,
                    AliasNames = string.Join("、", seriesScopeAliasNames),
                    VoiceActorNames = string.Join("、", seriesScopeActorNames),
                    VoiceActorsHtml = string.Join("、", seriesScopeActorLinks)
                });
            }

            // エピソード単位は「同じ声優（連名なら同じ組み合わせ）で演じた話」ごとに 1 行。
            // 声優が途中で交代したキャラは、交代前後が別の行になり、それぞれの担当話数の範囲が分かる。
            // 行はその声優で最初に演じた話の順に並べる。1 行だけでシリーズの全話にわたるときは「(全話)」。
            var actorGroups = episodeActs
                .GroupBy(kv => string.Join("\u001F", kv.Value.Names))
                .Select(g => (
                    EpNos: g.Select(kv => kv.Key).ToList(),
                    First: g.First().Value))
                .OrderBy(g => g.EpNos.Min())
                .ToList();
            foreach (var g in actorGroups)
            {
                var epNos = new HashSet<int>(g.EpNos);
                bool isAll = actorGroups.Count == 1
                    && allSeriesEpNos.Count > 0
                    && epNos.SetEquals(allSeriesEpNos);
                string rangeLabel = isAll
                    ? string.Empty
                    : EpisodeRangeCompressor.Compress(epNos);

                // 名義はこのグループの話で使われたものを登場順に集める。
                var groupAliases = new List<string>();
                var seenGroupAlias = new HashSet<string>(StringComparer.Ordinal);
                foreach (var epNo in g.EpNos.OrderBy(n => n))
                {
                    foreach (var nm in episodeActs[epNo].Aliases)
                        if (seenGroupAlias.Add(nm)) groupAliases.Add(nm);
                }

                rows.Add(new VoiceCastRow
                {
                    SeriesSlug = series.Slug,
                    SeriesTitle = series.Title,
                    SeriesStartYearLabel = series.StartDate.Year.ToString(),
                    RangeLabel = rangeLabel,
                    IsAllEpisodes = isAll,
                    EpisodeCount = epNos.Count,
                    AliasNames = string.Join("、", groupAliases),
                    VoiceActorNames = string.Join("、", g.First.Names),
                    VoiceActorsHtml = string.Join("、", g.First.Links)
                });
            }

            // 作品の最後の行に、この作品で演じた話の一覧（声優の組をまたいで話の順に全部）を持たせる。
            // テンプレートは作品の行の後ろに開閉の一覧「登場した回」として出す。
            if (episodeActs.Count > 0 && rows.Count > 0)
                rows[^1].SeriesEpisodes = BuildEpisodeItems(series, episodeActs.Keys);
        }
        return rows;
    }

    /// <summary>
    /// 声の出演履歴の「登場した回」の 1 行ずつ（話数・サブタイトル・放送日・各話のページへのリンク）。
    /// サブタイトルはエピソード一覧と同じ部品で組む（解禁前の回はぼかし、未確定の回はアニメ雑誌の掲載状態の案内）。
    /// 放送日はエピソード一覧と同じ放送日（深夜の回は前の日）の「2004.2.1」の形。
    /// </summary>
    private List<CharacterEpisodeItem> BuildEpisodeItems(Series series, IEnumerable<int> seriesEpNos)
    {
        var byNo = _ctx.EpisodesBySeries.TryGetValue(series.SeriesId, out var eps)
            ? eps.GroupBy(e => e.SeriesEpNo).ToDictionary(g => g.Key, g => g.First())
            : new Dictionary<int, Episode>();
        var items = new List<CharacterEpisodeItem>();
        foreach (var no in seriesEpNos.OrderBy(n => n))
        {
            if (!byNo.TryGetValue(no, out var ep)) continue;
            var revealAt = SubtitleGuardRenderer.RevealAtFor(ep.EpisodeId, _ctx.SubtitleRevealAtByEpisodeId);
            string title = SubtitleGuardRenderer.BuildEpisodeRowTitleHtml(null, ep.TitleText, revealAt, ep.MagazineSubtitleStatus);
            items.Add(new CharacterEpisodeItem
            {
                Url = PathUtil.EpisodeUrl(series.Slug, no),
                EpNo = no,
                // 題があるときは「第N話「題」」、未確定の案内（括弧書き）のときは「第N話 （…）」。
                TitleHtml = string.IsNullOrEmpty(ep.TitleText) ? " " + title : "「" + title + "」",
                Date = JpDateFormat.BroadcastDotDate(ep.OnAirAt)
            });
        }
        return items;
    }

    /// <summary>
    /// キャラがクレジットに初めて載った位置の並べ替えキー（放送日時 → その回のクレジット内の位置）。
    /// キャラの全名義の関与から最も早いものを採る。映画など話を持たないクレジットはシリーズの開始日を日時にする。
    /// クレジットに一度も載っていないキャラは最大値（並べると末尾）。
    /// </summary>
    private (DateTime At, int CreditSeq) FirstCreditKey(
        int characterId, IReadOnlyDictionary<int, List<CharacterAlias>> aliasesByCharacter)
    {
        var first = (At: DateTime.MaxValue, CreditSeq: int.MaxValue);
        if (!aliasesByCharacter.TryGetValue(characterId, out var aliases)) return first;
        foreach (var alias in aliases)
        {
            if (!_index.VoiceCastByCharacterAlias.TryGetValue(alias.AliasId, out var invs)) continue;
            foreach (var inv in invs)
            {
                DateTime at = inv.EpisodeId is int eid && _ctx.LookupEpisode(inv.SeriesId, eid) is { } ep
                    ? ep.OnAirAt
                    : _ctx.SeriesStartDate(inv.SeriesId).ToDateTime(TimeOnly.MinValue);
                var key = (at, inv.CreditSeq);
                if (key.CompareTo(first) < 0) first = key;
            }
        }
        return first;
    }

    /// <summary>
    /// 声優名を人物詳細へのリンク HTML にする。名義が人物に紐付かない（ユニット名義など）ときは
    /// エスケープ済みの文字だけを返す（リンクできないものに下線を出さない）。
    /// </summary>
    private string PersonLinkHtml(int personAliasId, string displayName)
        => _personIdByAlias.TryGetValue(personAliasId, out var pid)
            ? $"<a href=\"{PathUtil.PersonUrl(pid)}\">{HtmlUtil.Escape(displayName)}</a>"
            : HtmlUtil.Escape(displayName);

    /// <summary>
    /// <see cref="PersonLinkHtml"/> に、クレジットの名義が今の名乗り（表示名義）と違うときだけ今の名乗りを小さく添えたもの
    /// （要約の欄の決まり。<see cref="AliasNote"/>。共同名義と、空白・中黒だけの違いには添えない）。声の出演履歴と「その他のキャラクター」の声優に使う。
    /// </summary>
    private string PersonLinkWithNoteHtml(int personAliasId, string displayName)
    {
        string html = PersonLinkHtml(personAliasId, displayName);
        if (!_singlePersonAliasIds.Contains(personAliasId) || !_personIdByAlias.TryGetValue(personAliasId, out var pid)) return html;
        string? current = _ctx.EntityUrls.PersonDisplayName(pid);
        return AliasNote.Differs(displayName, current) ? html + AliasNote.Html(current!) : html;
    }

    /// <summary>
    /// キャラクター一覧の ItemList の項目。一覧の並び（作品ごとの節 → 種別ごとの欄 → その他のキャラクター → 最終話バトンタッチ・映画タイアップ → 放送前）で、
    /// 個別のページを持つキャラ（キャラクターのページ）と「その他のキャラクター」のページを入れる。
    /// 個別のページを持たないキャラ（その他のキャラクターのページの中の行）は入れない。同じキャラが 2 つの節に出ても 1 つにする（<see cref="ItemListJsonLd"/>）。
    /// </summary>
    private IEnumerable<(string Url, string Name)> IndexItemListItems(IEnumerable<CharacterSeriesSection> sections)
    {
        foreach (var s in sections)
        {
            IEnumerable<CharacterIndexRow> Linked(IEnumerable<CharacterIndexRow> rows)
                => rows.Where(r => !r.NoLink && !_ctx.EntityUrls.IsGuestCharacter(r.CharacterId));
            foreach (var kg in s.KindGroups)
                foreach (var r in Linked(kg.Members)) yield return (PathUtil.CharacterUrl(r.CharacterId), r.Name);
            if (s.GuestPageUrl != "") yield return (s.GuestPageUrl, $"『{s.SeriesTitle}』のその他のキャラクター");
            foreach (var r in Linked(s.BatonMembers.Concat(s.TieInMembers).Concat(s.UnairedMembers)))
                yield return (PathUtil.CharacterUrl(r.CharacterId), r.Name);
        }
    }

    /// <summary>キャラクター一覧の 1 行に並ぶキャラの数（画面の幅によって変わるので、広い画面の列数に合わせている）。</summary>
    private const int IndexGridColumns = 3;

    /// <summary>「その他」の小見出し 1 行と、「その他のキャラクター」の 1 行を合わせた、一覧での行数。</summary>
    private const int CollectedBlockRows = 2;

    /// <summary>
    /// 作品の「その他」（個別ページを持たないキャラ）を、まとめずに種別ごとの欄へ並べるか。
    /// 並べたときに増える一覧の行数（すでにある種別は列に足した分の行、新しい種別は小見出しと行）が、
    /// 「その他」のブロックの行数（<see cref="CollectedBlockRows"/>）以下なら並べる（まとめるほうが行を取る）。
    /// </summary>
    private static bool ShouldExpandGuests(IEnumerable<string> ownKinds, IEnumerable<string> guestKinds)
    {
        static int Rows(int count) => (count + IndexGridColumns - 1) / IndexGridColumns;
        var own = ownKinds.GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
        int added = 0;
        foreach (var g in guestKinds.GroupBy(k => k))
        {
            int m = own.TryGetValue(g.Key, out var n) ? n : 0;
            added += m == 0 ? 1 + Rows(g.Count()) : Rows(m + g.Count()) - Rows(m);
        }
        return added <= CollectedBlockRows;
    }

    // ─── テンプレ用 DTO 群 ───

    private sealed class CharactersIndexModel
    {
        /// <summary>大セクション = 所属シリーズ（最早登場シリーズ）。放送開始日昇順、末尾に「その他（未登場）」。</summary>
        public IReadOnlyList<CharacterSeriesSection> Sections { get; set; } = Array.Empty<CharacterSeriesSection>();
        /// <summary>登場回数順タブの行（個別ページを持つキャラ、登場話数と登場本数の合計が多い順）。</summary>
        public IReadOnlyList<CharacterIndexRow> CountRows { get; set; } = Array.Empty<CharacterIndexRow>();
        public int TotalCount { get; set; }
    }

    /// <summary>シリーズ単位の大セクション。配下に種別サブセクションをぶら下げる。</summary>
    private sealed class CharacterSeriesSection
    {
        public string SeriesTitle { get; set; } = "";
        /// <summary>シリーズ詳細リンク用 slug（「その他」セクションは空）。</summary>
        public string SeriesSlug { get; set; } = "";
        /// <summary>放送開始年の西暦 4 桁（セクションナビの年バッジ用。「その他」は空）。</summary>
        public string SeriesStartYearLabel { get; set; } = "";
        /// <summary>当該シリーズに属するキャラ総数（種別横断、セクションナビの件数用）。</summary>
        public int MemberCount { get; set; }
        public IReadOnlyList<CharacterKindSubsection> KindGroups { get; set; } = Array.Empty<CharacterKindSubsection>();
        /// <summary>当該シリーズの単発キャラ数（種別サブセクションには並べず、ゲストキャラクターページへのリンクで示す）。</summary>
        public int GuestCount { get; set; }
        /// <summary>当該シリーズのゲストキャラクターページ URL（単発キャラが居なければ空）。</summary>
        public string GuestPageUrl { get; set; } = "";
        /// <summary>当該シリーズの最終話にだけ顔を出した、次の TV シリーズのキャラ（小見出し「最終話バトンタッチ」に並べる。
        /// 所属は次のシリーズなので <see cref="MemberCount"/> には数えない。居なければ空）。</summary>
        public IReadOnlyList<CharacterIndexRow> BatonMembers { get; set; } = Array.Empty<CharacterIndexRow>();
        /// <summary>映画の公開の前に当該シリーズへ 1 話だけ顔を出した、映画のキャラ（小見出し「映画タイアップ」に並べる。
        /// 所属は映画なので <see cref="MemberCount"/> には数えない。居なければ空）。</summary>
        public IReadOnlyList<CharacterIndexRow> TieInMembers { get; set; } = Array.Empty<CharacterIndexRow>();
        /// <summary>本編に登場しない（声の出演のクレジットが無い）が、家族関係でこのシリーズのキャラとつながるキャラ
        /// （小見出し「本編未登場」。欄の末尾に並べる。<see cref="MemberCount"/> には数える）。</summary>
        public IReadOnlyList<CharacterIndexRow> UnairedMembers { get; set; } = Array.Empty<CharacterIndexRow>();
    }

    /// <summary>ゲストキャラクターページ（1 シリーズ分）の表示モデル。</summary>
    private sealed class GuestCharactersModel
    {
        public string SeriesTitle { get; set; } = "";
        public string SeriesUrl { get; set; } = "";
        public string SeriesStartYearLabel { get; set; } = "";
        public int GuestCount { get; set; }
        /// <summary>登場話ごとのグループ（話数昇順。映画系はグループ 1 つ）。</summary>
        public IReadOnlyList<GuestEpisodeGroup> Groups { get; set; } = Array.Empty<GuestEpisodeGroup>();
    }

    /// <summary>ゲストキャラクターページ内の登場話 1 つ分。</summary>
    private sealed class GuestEpisodeGroup
    {
        /// <summary>見出しのアンカー ID（<c>ep{話数}</c>。映画系は空で id を付けない）。キャラへのリンクはここを指す。</summary>
        public string Anchor { get; set; } = "";
        /// <summary>見出しラベル（「第N話」。映画系は「登場キャラクター」）。サブタイトルは解禁制御の対象なので出さない。</summary>
        public string Label { get; set; } = "";
        /// <summary>エピソード詳細への URL（映画系は空）。</summary>
        public string EpisodeUrl { get; set; } = "";
        public IReadOnlyList<GuestCharacterRow> Characters { get; set; } = Array.Empty<GuestCharacterRow>();
    }

    /// <summary>ゲストキャラクター 1 体分の行。</summary>
    private sealed class GuestCharacterRow
    {
        public string Name { get; set; } = "";
        /// <summary>種別コード（character_kinds.kind_code）。種別バッジの色分け（data-kind）に使う。</summary>
        public string KindCode { get; set; } = "";
        public string KindLabel { get; set; } = "";
        /// <summary>演じた声優のリンク済み HTML（「、」連結、テンプレ側でエスケープしない）。未登録なら空。</summary>
        public string VoiceActorsHtml { get; set; } = "";
    }

    /// <summary>シリーズ大セクション内の種別サブセクション。</summary>
    private sealed class CharacterKindSubsection
    {
        public string KindLabel { get; set; } = "";
        public IReadOnlyList<CharacterIndexRow> Members { get; set; } = Array.Empty<CharacterIndexRow>();
    }

    private sealed class CharacterIndexRow
    {
        public int CharacterId { get; set; }
        public string Name { get; set; } = "";
        public string NameKana { get; set; } = "";
        /// <summary>個別ページを持たず、「その他」を展開して名前だけを並べる行か（リンクを付けない）。</summary>
        public bool NoLink { get; set; }
        /// <summary>TV 系シリーズ（credit_attach_to='EPISODE'）での登場話数合計（全作品横断）。</summary>
        public int EpisodeCount { get; set; }
        /// <summary>映画系シリーズ（credit_attach_to='SERIES'）での登場本数（1 シリーズ = 1 本、全作品横断）。</summary>
        public int MovieCount { get; set; }
        /// <summary>大人向けスピンオフ（種別 OTONA）での登場話数合計（🌙 ピル）。</summary>
        public int OtonaEpisodeCount { get; set; }
        /// <summary>"登場 N 話・M 本・オトナ K 話" などの動詞つき単位表記。すべてゼロなら空文字。
        /// 「登場」を冠して、エピソードの話数（#N・第N話）と数量の「N 話」を読み分けられるようにする。</summary>
        public string CountLabel
        {
            get
            {
                var parts = new List<string>(3);
                if (EpisodeCount > 0) parts.Add($"{EpisodeCount} 話");
                if (MovieCount > 0) parts.Add($"{MovieCount} 本");
                if (OtonaEpisodeCount > 0) parts.Add($"オトナ {OtonaEpisodeCount} 話");
                return parts.Count == 0 ? "" : $"登場 {string.Join("・", parts)}";
            }
        }
        /// <summary>登場数バッジ（📺話・🎥本・🌙話のピル）の前に冠する動詞。キャラクター索引では常に「登場」。</summary>
        public string CountVerb => "登場";
        public bool HasInvolvement { get; set; }
    }

    private sealed class CharacterDetailModel
    {
        /// <summary>年表（基本情報の下の開閉の枠）。描ける参加が無ければ null（枠を出さない）。</summary>
        public CreditTimelineView? CreditTimeline { get; set; }
        /// <summary>年表の線表（<see cref="CreditTimeline"/> の中身。共通の部品 _role-timeline.sbn が Timeline の名で読む）。</summary>
        public RoleTimelineModel? Timeline { get; set; }
        public CharacterView Character { get; set; } = new();
        public IReadOnlyList<CharacterAliasRow> Aliases { get; set; } = Array.Empty<CharacterAliasRow>();
        public IReadOnlyList<FamilyRelationRow> FamilyRelations { get; set; } = Array.Empty<FamilyRelationRow>();
        public IReadOnlyList<VoiceCastRow> VoiceCastRows { get; set; } = Array.Empty<VoiceCastRow>();
        /// <summary>このキャラが CHARACTER_WITH_CV で歌った楽曲（1 曲 = 1 カード、出典・版は歌った録音から解決）。 0 件のときはテンプレ側でセクションごと非表示。</summary>
        public IReadOnlyList<CharacterSongCard> SongCards { get; set; } = Array.Empty<CharacterSongCard>();
        /// <summary>このキャラが歌い手（スキャットなど）として参加した劇伴（1 曲 = 1 カード）。歌の楽曲と同じ「歌」のセクションに続けて出す。</summary>
        public IReadOnlyList<CharacterBgmCard> BgmCards { get; set; } = Array.Empty<CharacterBgmCard>();
        /// <summary>PRECURE 種別かつ precures レコードに紐付くキャラのみ詰まる。 それ以外は null（テンプレ側でプリキュア情報セクションごと非表示）。</summary>
        public PrecureProfileView? PrecureProfile { get; set; }
        /// <summary>プロフィールの出典（ページの一番下の脚注と、よみ・誕生日・学校・学年・組・家業に付ける番号）。部分テンプレ <c>_entity-sources.sbn</c> が読む。</summary>
        public EntitySourceFootnotes Sources { get; set; } = EntitySourceFootnotes.Empty;
    }

    /// <summary>キャラが歌った楽曲カード 1 件（人物詳細の <c>person-song-card</c> マークアップを共用）。</summary>
    private sealed class CharacterSongCard
    {
        public string SongUrl { get; set; } = "";
        public string Title { get; set; } = "";
        public string SeriesTitle { get; set; } = "";
        public string SeriesUrl { get; set; } = "";
        public string SeriesStartYearLabel { get; set; } = "";
        /// <summary>並べ替え用のシリーズ開始日（テンプレ未使用）。出典不明は null。</summary>
        public DateOnly? SeriesStartDateRaw { get; set; }
        /// <summary>並び替え用：歌った録音の recording_id（テンプレでは未参照）。</summary>
        public int SortRecordingId { get; set; }
        /// <summary>楽曲種別ラベル（OP / ED / イメージソング 等。歌った録音の music_class_code 由来。未設定なら空文字）。</summary>
        public string MusicClassLabel { get; set; } = "";
        /// <summary>楽曲種別バッジ用クラス末尾（"op" / "movie-ed" 等。CSS の .songs-badge-{ここ} / .cat-{ここ} に対応。未設定なら空文字）。</summary>
        public string BadgeClassSuffix { get; set; } = "";
        public IReadOnlyList<SongRoleBadge> Roles { get; set; } = Array.Empty<SongRoleBadge>();
    }

    /// <summary>キャラが歌い手として参加した劇伴のカード。リンク先は劇伴のページのその曲。</summary>
    private sealed class CharacterBgmCard
    {
        public string Url { get; set; } = "";
        /// <summary>劇伴のメニュー（無ければ M 番号）。</summary>
        public string Title { get; set; } = "";
        /// <summary>M 番号（仮 M 番号の曲では空文字）。</summary>
        public string MNoDetail { get; set; } = "";
        public string SeriesTitle { get; set; } = "";
        public string SeriesStartYearLabel { get; set; } = "";
        public IReadOnlyList<SongRoleBadge> Roles { get; set; } = Array.Empty<SongRoleBadge>();
    }

    /// <summary>楽曲カードの役職バッジ（歌 / コーラス）。表示は role_code とラベルのみ（display_order は並べ替え用）。</summary>
    private sealed class SongRoleBadge
    {
        public string Code { get; set; } = "";
        public string Label { get; set; } = "";
        /// <summary>役職の札のリンク先（役職詳細・歌唱ページ。役職の詳細ページが無ければ空文字で、札は文字だけ）。</summary>
        public string Url { get; set; } = "";
        public int DisplayOrder { get; set; }
    }

    private sealed class CharacterView
    {
        public int CharacterId { get; set; }
        public string Name { get; set; } = "";
        public string NameKana { get; set; } = "";
        public string NameEn { get; set; } = "";
        public string KindLabel { get; set; } = "";
        /// <summary>誕生日表記（「YYYY年M月D日」または「M月D日」、未設定時は空文字）。生年は BirthYearVisibility=PUBLIC のときだけ年付き表記。</summary>
        public string Birthday { get; set; } = "";
        /// <summary>初登場の話（リンク付き HTML、<see cref="FirstAppearanceResolver"/>）。収録範囲外・該当なしは空文字。</summary>
        public string FirstAppearanceHtml { get; set; } = "";
        /// <summary>キャラクター公式ページ URL。詳細ページ末尾「外部リンク」セクションに出す。 Wikipedia は内部値として保持はするがサイト UI からはリンクしない方針なので、 ここでは敢えて出していない。</summary>
        public string OfficialUrl { get; set; } = "";
    }

    /// <summary>PRECURE 種別キャラの精細プロフィール DTO。precures テーブル固有列（4 区分名義 / 学校 / 学年・組 / 家業 / 専属声優）をまとめて持つ。</summary>
    private sealed class PrecureProfileView
    {
        public int PrecureId { get; set; }
        public IReadOnlyList<PrecureAliasEntry> AliasEntries { get; set; } = Array.Empty<PrecureAliasEntry>();
        public string VoiceActorName { get; set; } = "";
        public int? VoiceActorPersonId { get; set; }
        public string School { get; set; } = "";
        public string SchoolClass { get; set; } = "";
        public string FamilyBusiness { get; set; } = "";
    }

    private sealed class PrecureAliasEntry
    {
        public string Label { get; set; } = "";
        public string Name { get; set; } = "";
        public string NameKana { get; set; } = "";
    }

    private sealed class CharacterAliasRow
    {
        public string Name { get; set; } = "";
        public string NameKana { get; set; } = "";
        public string NameEn { get; set; } = "";
    }

    private sealed class FamilyRelationRow
    {
        public string RelationLabel { get; set; } = "";
        public int RelatedCharacterId { get; set; }
        public string RelatedCharacterName { get; set; } = "";
    }

    /// <summary>キャラ詳細の声優出演 1 行（シリーズ単位 + 話数圧縮）。</summary>
    private sealed class VoiceCastRow
    {
        public string SeriesSlug { get; set; } = "";
        public string SeriesTitle { get; set; } = "";
        /// <summary>シリーズ開始年の西暦 4 桁文字列（例: "2004"）。 声の出演履歴リストでシリーズ名の隣に薄色括弧で添える表現に使う。</summary>
        public string SeriesStartYearLabel { get; set; } = "";
        /// <summary>話数圧縮表記。例：「#1〜4, 8」。全話のときは空文字（テンプレ側で「(全話)」マークを別表示）。 作品に付くクレジット（映画・TV の作品の話が出る前の発表）の行は空（範囲の札を付けない）。括弧は含めない（テンプレ側が "({{ RangeLabel }})" と括弧で包む）。</summary>
        public string RangeLabel { get; set; } = "";
        /// <summary>シリーズ内の全話を担当しているフラグ。テンプレで「(全話)」マークを出すかの判定。</summary>
        public bool IsAllEpisodes { get; set; }
        /// <summary>この行で演じた話の数（シリーズ全体・映画の行は 0）。OGP カードで登場した作品を出番の多い順に並べるのに使う（数そのものは出さない）。</summary>
        public int EpisodeCount { get; set; }
        /// <summary>シリーズ内で使用されたキャラ名義（連名は「、」連結）。</summary>
        public string AliasNames { get; set; } = "";
        /// <summary>シリーズ内で当該キャラを演じた声優名（連名は「、」連結）。</summary>
        public string VoiceActorNames { get; set; } = "";
        /// <summary><see cref="VoiceActorNames"/> と同じ並びで、各声優名を人物詳細へのリンクにした HTML 断片（「、」連結）。
        /// 人物に紐付かない名義はリンクなしの文字。エスケープ済みなのでテンプレ側で html.escape をかけない。</summary>
        public string VoiceActorsHtml { get; set; } = "";
        /// <summary>作品の最後の行だけに持たせる、この作品で演じた話の一覧（話の順）。それ以外の行と映画・シリーズ全体の行は空。</summary>
        public List<CharacterEpisodeItem> SeriesEpisodes { get; set; } = new();
    }

    /// <summary>声の出演履歴の「登場した回」の 1 行。</summary>
    private sealed class CharacterEpisodeItem
    {
        /// <summary>各話のページの URL。</summary>
        public string Url { get; set; } = "";
        /// <summary>作品の中の話数。</summary>
        public int EpNo { get; set; }
        /// <summary>話数の後ろに続ける題の HTML（「「題」」か、未確定の案内。解禁前はぼかしの枠つき。エスケープ済み）。</summary>
        public string TitleHtml { get; set; } = "";
        /// <summary>放送日（「2004.2.1」の形）。</summary>
        public string Date { get; set; } = "";
    }
}
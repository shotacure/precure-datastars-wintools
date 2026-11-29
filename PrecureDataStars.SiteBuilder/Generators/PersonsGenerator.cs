using PrecureDataStars.Data.Db;
using PrecureDataStars.Data.Models;
using PrecureDataStars.Data.Repositories;
using PrecureDataStars.SiteBuilder.Pipeline;
using PrecureDataStars.SiteBuilder.Rendering;
using PrecureDataStars.SiteBuilder.Utilities;

namespace PrecureDataStars.SiteBuilder.Generators;

/// <summary>人物詳細（/people/{名前}/）の生成。</summary>
public sealed class PersonsGenerator
{
    private readonly BuildContext _ctx;
    private readonly PageRenderer _page;

    private readonly PersonsRepository _personsRepo;
    private readonly PersonAliasesRepository _aliasesRepo;
    private readonly PersonAliasPersonsRepository _aliasPersonsRepo;
    private readonly CharacterAliasesRepository _characterAliasesRepo;
    private readonly RolesRepository _rolesRepo;
    /// <summary>屋号 alias_id → 屋号名 解決用。 クレジット履歴行に所属屋号併記を出すときに、Involvement に詰めた AffiliationCompanyAliasId から屋号名を引くために使う。</summary>
    private readonly CompanyAliasesRepository _companyAliasesRepo;
    /// <summary>
    /// 主題歌種別マスタ（song_music_classes）を読むためのリポジトリ。
    /// クレジット履歴で主題歌系の役職に「オープニング主題歌」「エンディング主題歌」「挿入歌」の
    /// プレフィックスを付与する際、コード値（OP / ED / INSERT）から日本語表示名を引くために使う。
    /// episode_theme_songs.theme_kind は形式上 ENUM だが、コード値が song_music_classes.class_code と
    /// 一致する運用なので、マスタの name_ja をそのまま流用する。
    /// </summary>
    private readonly SongMusicClassesRepository _songMusicClassesRepo;

    /// <summary>人物の代表作（プリキュアを除く）（person_notable_works）を読むためのリポジトリ。</summary>
    private readonly PersonNotableWorksRepository _notableWorksRepo;
    /// <summary>人物のプロフィールの出典（entity_sources）を読むためのリポジトリ。</summary>
    private readonly EntitySourcesRepository _sourcesRepo;
    private readonly PersonPositionsRepository _positionsRepo;
    /// <summary>役職履歴の見出しに添える会社名を引く（並列レンダリングの前に 1 度だけ）。</summary>
    private readonly CompaniesRepository _companiesRepo;
    /// <summary>年表の歌・劇伴・盤の日付（盤の発売日）を引く（並列レンダリングの前に 1 度だけ）。</summary>
    private readonly DiscsRepository _discsRepo;
    private readonly ProductsRepository _productsRepo;

    /// <summary>人物詳細の年表の組み立て（並列レンダリングの前に 1 度だけ作る）。</summary>
    private CreditTimelineBuilder? _timelineBuilder;

    private readonly CreditInvolvementIndex _index;

    /// <summary>曲（著作物）の作家の行で、その曲を使っている劇伴の曲の表記とリンク先を引く。</summary>
    private readonly BgmCueRefResolver _bgmCueRefs;

    /// <summary>役職系譜の代表コード。カードの年表を出すかどうか（サイトの年表に載る人か）の判定に使う。</summary>
    private readonly RoleSuccessorResolver _roleSuccessorResolver;

    /// <summary>person_id → 当該人物に紐付く全 alias_id のリスト（person_alias_persons の逆引き）。 1 度ロードしたら使い回す。</summary>
    private IReadOnlyDictionary<int, IReadOnlyList<int>>? _aliasesByPerson;

    /// <summary>
    /// 人物のメンバーの名義 alias_id → その名義がメンバーに入っているユニットの名義 alias_id 群（person_alias_members の逆引き）。
    /// ユニットの名義でクレジットされた本編クレジット（「和牛 (水田 信二・川西賢志郎)」の声の出演など）を、メンバーの人物詳細にも載せるために使う。
    /// </summary>
    private IReadOnlyDictionary<int, IReadOnlyList<int>>? _unitAliasIdsByMemberAlias;

    /// <summary>役職コード → Role モデル。役職の表示名解決と display_order の取得に使う。</summary>
    private IReadOnlyDictionary<string, Role>? _roleMap;

    /// <summary>character_alias_id → CharacterAlias。声優関与のときキャラ名表示に使う。</summary>
    private readonly Dictionary<int, CharacterAlias?> _characterAliasCache = new();

    /// <summary>company_alias_id → 屋号名 のキャッシュ。 クレジット履歴の所属屋号併記で同じ alias を何度も解決するため。 値が <c>null</c> のときは「未登録」を意味する（負の結果もキャッシュ）。</summary>
    private readonly Dictionary<int, string?> _companyAliasNameCache = new();

    /// <summary>主題歌種別コード（OP / ED / INSERT 等）→ SongMusicClass モデル のマップ。 クレジット履歴で「オープニング主題歌 作曲」のようなラベルを組み立てるための辞書。 <c>GenerateAsync</c> で 1 度だけロードして使い回す。</summary>
    private IReadOnlyDictionary<string, SongMusicClass>? _songMusicClassMap;

    /// <summary>person_alias_id → (song_id, role_code) の前計算索引。「楽曲」セクションで人物が担当した曲一覧を一発引きするために、 song_credits と song_recording_singers の両ソースを 1 度だけスキャンして alias_id 別にバケットしておく。 <c>GenerateAsync</c> で 1 度だけ詰めて使い回す。</summary>
    private IReadOnlyDictionary<int, IReadOnlyList<(int SongId, string RoleCode)>>? _songRolesByAlias;

    /// <summary>song_id → 当該曲のすべての song_recordings（song_recording_id 昇順）。「楽曲」セクションのカード表記で出典シリーズと音楽種別を引き当てる際の代表 recording 解決に使う。</summary>
    private IReadOnlyDictionary<int, IReadOnlyList<SongRecording>>? _recordingsBySong;

    /// <summary>person_alias_id → (song_id → その人が歌った録音)。歌唱（song_recording_singers）は録音単位で
    /// 出典シリーズ・版（VariantLabel）を持つため、「楽曲」カードの出典・タイトルを “実際に歌った録音” から
    /// 正確に解決するための索引。同一曲を複数録音で歌っている場合は出典が最も早い録音を採る。
    /// 作詞・作曲・編曲（曲単位の仕事）だけの曲は本索引に乗らず、従来どおり曲の代表録音から出典を解決する。</summary>
    private IReadOnlyDictionary<int, IReadOnlyDictionary<int, SongRecording>>? _sungRecordingByAlias;

    /// <summary>
    /// 名義（person_alias_id）→ 曲（song_id）→ その名義が歌唱者の行（歌・コーラス・台詞）で参加した録音の ID。
    /// 音楽クレジットの「歌」の数は録音（歌唱ごとのバージョン）で数えるので、歌唱・コーラスの枠はここで録音を引く。
    /// </summary>
    private IReadOnlyDictionary<int, IReadOnlyDictionary<int, IReadOnlySet<int>>>? _sungRecordingIdsByAlias;

    /// <summary>本人の名義で歌（VOCALS。コーラスは除く）を担当した人物名義（ユニットの PERSON メンバーを含む。キャラクターの名義で歌った声優は含めない）。
    /// OGP カードで、声の出演をしたことのある歌手と、歌うこともある声優を分けるのに使う（<see cref="IsSinger"/>）。</summary>
    private HashSet<int>? _ownNameVocalAliases;

    /// <summary>
    /// character_id → プリキュアの変身後の名前と変身前の名前（プリキュアの台帳にいるキャラクターだけ）。
    /// 題の括弧（<see cref="BuildPersonTitleNote"/>）と説明文で、プリキュアの役を「キュアブラック・美墨なぎさ役」の形で言うのに使う。
    /// </summary>
    private Dictionary<int, (string Transform, string PreTransform)>? _precureTransformNameByCharacter;

    /// <summary>
    /// 人物名義 → 本人の名義で歌った、本線の TV シリーズの各話の主題歌（作品・OP か ED・使われた話数）。
    /// 録音の歌唱者の行に本人の名義が直に載っているもの（主名義かスラッシュの相方。歌〔VOCALS〕。本放送だけの主題歌は除く）だけで、
    /// ユニットのメンバーとして入っているだけの録音は数えない。説明文の「OP 主題歌（…）」「ED 主題歌（…）」に使う。
    /// </summary>
    private Dictionary<int, List<(int SeriesId, string Kind, int Episodes)>>? _themeVocalsByAlias;

    /// <summary>
    /// 本人の名義が録音の歌唱者の行に直に載っている人物名義（歌〔VOCALS〕）。声の出演のある人を歌った人と数えるかの見分けに使う
    /// （キャストのユニットのメンバーとしてキャラクターの歌を歌っただけの声優は、歌った人に数えない）。
    /// </summary>
    private HashSet<int>? _directOwnVocalAliases;

    /// <summary>character_id → キャラクターの種別（PRECURE・ALLY など）。説明文で、プリキュアの役・妖精の役を重い仕事として前に出すのに使う。</summary>
    private Dictionary<int, string>? _characterKindById;

    /// <summary>作品の slug → series_id。声の出演の行（slug を持つ）が映画の作品かを見分けるのに使う。</summary>
    private Dictionary<string, int>? _seriesIdBySlug;

    private readonly IConnectionFactory _factory;

    /// <summary>person_id → 「代表作（プリキュアを除く）」の表示行（並び順どおり）。<c>GenerateAsync</c> で並列レンダリングの前に 1 度だけ詰める。</summary>
    private IReadOnlyDictionary<int, IReadOnlyList<NotableWorkView>>? _notableWorksByPerson;
    /// <summary>person_id → 脚注（出典）と本文の番号。<c>GenerateAsync</c> で並列レンダリングの前に 1 度だけ詰める。</summary>
    private IReadOnlyDictionary<int, EntitySourceFootnotes>? _sourcesByPerson;
    /// <summary>人物 → 役職履歴の会社ごとのまとまり（並列レンダリングの前に全件から作る）。</summary>
    private IReadOnlyDictionary<int, IReadOnlyList<PositionGroupView>>? _positionGroupsByPerson;

    public PersonsGenerator(
        BuildContext ctx,
        PageRenderer page,
        IConnectionFactory factory,
        CreditInvolvementIndex index,
        RoleSuccessorResolver roleSuccessorResolver)
    {
        _ctx = ctx;
        _page = page;
        _factory = factory;
        _index = index;
        _roleSuccessorResolver = roleSuccessorResolver;
        _bgmCueRefs = new BgmCueRefResolver(ctx);

        _personsRepo = new PersonsRepository(factory);
        _aliasesRepo = new PersonAliasesRepository(factory);
        _aliasPersonsRepo = new PersonAliasPersonsRepository(factory);
        _characterAliasesRepo = new CharacterAliasesRepository(factory);
        _rolesRepo = new RolesRepository(factory);
        _companyAliasesRepo = new CompanyAliasesRepository(factory);
        _songMusicClassesRepo = new SongMusicClassesRepository(factory);
        _notableWorksRepo = new PersonNotableWorksRepository(factory);
        _sourcesRepo = new EntitySourcesRepository(factory);
        _positionsRepo = new PersonPositionsRepository(factory);
        _companiesRepo = new CompaniesRepository(factory);
        _discsRepo = new DiscsRepository(factory);
        _productsRepo = new ProductsRepository(factory);
    }

    public async Task GenerateAsync(CancellationToken ct = default)
    {
        _ctx.Logger.Section("Generating persons");

        // 全人物・全名義を一括ロード。
        var persons = await _personsRepo.GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false);
        var allAliases = await _aliasesRepo.GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false);
        var aliasById = allAliases.ToDictionary(a => a.AliasId);

        // プリキュアの台帳（キャラクター → 変身後の名前）。題の括弧で、プリキュアの役を変身後の名前で言うのに使う。
        if (_precureTransformNameByCharacter is null)
        {
            var transformNames = new Dictionary<int, (string Transform, string PreTransform)>();
            foreach (var pr in (await new PrecuresRepository(_factory).GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false)).OrderBy(x => x.PrecureId))
            {
                if (_ctx.CharacterAliasById.TryGetValue(pr.TransformAliasId, out var transformAlias) && !string.IsNullOrEmpty(transformAlias.Name))
                {
                    string pre = _ctx.CharacterAliasById.TryGetValue(pr.PreTransformAliasId, out var preAlias) ? _ctx.CharacterAliasNames.DisplayName(preAlias) : "";
                    transformNames.TryAdd(transformAlias.CharacterId, (transformAlias.Name, pre));
                }
            }
            _precureTransformNameByCharacter = transformNames;
        }
        _seriesIdBySlug ??= _ctx.Series.GroupBy(x => x.Slug, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.First().SeriesId, StringComparer.Ordinal);
        _characterKindById ??= (await new CharactersRepository(_factory).GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false))
            .ToDictionary(c => c.CharacterId, c => c.CharacterKind ?? "");

        // 役職マスタ（表示名 + display_order）を引いておく。
        if (_roleMap is null)
        {
            var allRoles = await _rolesRepo.GetAllAsync(ct).ConfigureAwait(false);
            _roleMap = allRoles.ToDictionary(r => r.RoleCode, StringComparer.Ordinal);
        }

        // 主題歌種別マスタ（OP / ED / INSERT 等のコード値 → 日本語表示名）も引く。
        // クレジット履歴で「オープニング主題歌 作曲」のような展開を組み立てるための辞書。
        // 形式上は episode_theme_songs.theme_kind が ENUM だが、コード値が song_music_classes.class_code と
        // 一致する運用なので、マスタ側の name_ja を流用して自然な日本語ラベルに展開する。
        if (_songMusicClassMap is null)
        {
            var allClasses = await _songMusicClassesRepo.GetAllAsync(ct).ConfigureAwait(false);
            _songMusicClassMap = allClasses.ToDictionary(c => c.ClassCode, StringComparer.Ordinal);
        }

        // person_id → alias_id 群の逆引きは SiteDataLoader が BuildContext.AliasIdsByPerson に
        // 全件辞書化済み。本ジェネレータ内でローカル辞書を持たず、共有辞書を直接参照する。
        _aliasesByPerson ??= _ctx.AliasIdsByPerson;
        _unitAliasIdsByMemberAlias ??= _ctx.UnitMembersByAlias
            .SelectMany(kv => kv.Value
                .Where(m => m.MemberKind == PersonAliasMemberKind.Person && m.MemberPersonAliasId.HasValue)
                .Select(m => (Member: m.MemberPersonAliasId!.Value, Unit: kv.Key)))
            .GroupBy(x => x.Member)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<int>)g.Select(x => x.Unit).Distinct().OrderBy(id => id).ToList());

        // 「楽曲」セクションの person_alias_id → (song_id, role_code) 索引を 1 度だけ前計算。
        // song_credits（作詞・作曲・編曲）と song_recording_singers（歌・コーラス）の両ソースから
        // person_alias_id をキーに集約する。後者は recording → song の解決を挟む。
        if (_songRolesByAlias is null)
        {
            var bucket = new Dictionary<int, List<(int SongId, string RoleCode)>>();
            foreach (var (songId, credits) in _ctx.SongCreditsBySong)
            {
                foreach (var c in credits)
                {
                    if (!bucket.TryGetValue(c.PersonAliasId, out var list))
                    {
                        list = new List<(int, string)>();
                        bucket[c.PersonAliasId] = list;
                    }
                    list.Add((songId, c.CreditRole));
                }
            }
            // 歌唱は 3 系統の人物名義を、いずれも当該人物の担当として記録する：
            //   (1) 主名義（PERSON 歌唱）               … PersonAliasId
            //   (2) スラッシュ並列の相方（PERSON 側）     … SlashPersonAliasId
            //   (3) キャラ歌唱(CHARACTER_WITH_CV)の声優   … VoicePersonAliasId（2 人目の声優 SlashVoicePersonAliasId も同じ扱い）
            // PersonAliasId だけ見ると、声優が「キャラ名義として歌った曲」を取りこぼす。
            // さらに名義がユニットなら、そのメンバー（PERSON メンバー / CHARACTER メンバーの声優）にも展開する
            // （展開は ExpandSingerParticipants に一本化）。
            // 歌系役職ページ /creators/roles/vocals/ と同じ合算に揃える。
            void AddSingerSong(int aliasId, int songId, string roleCode)
            {
                if (!bucket.TryGetValue(aliasId, out var list))
                {
                    list = new List<(int, string)>();
                    bucket[aliasId] = list;
                }
                list.Add((songId, roleCode));
            }
            // 歌った録音を alias × song_id 単位で記録する（出典・版をカードで正確に出すため）。
            // 同一曲を複数録音で歌っている場合は出典シリーズが最も早い録音を採用する。
            var sungRecByAlias = new Dictionary<int, Dictionary<int, SongRecording>>();
            var sungRecIdsByAlias = new Dictionary<int, Dictionary<int, HashSet<int>>>();
            var ownNameVocal = new HashSet<int>();
            // 本線の TV の各話の OP・ED に使われた録音と、作品・OP か ED ごとの話数（本放送だけの主題歌は除く）。
            var themeUseByRecording = new Dictionary<int, Dictionary<(int SeriesId, string Kind), int>>();
            foreach (var (themeEpisodeId, themeSongs) in _ctx.ThemeSongsByEpisode)
            {
                if (!_ctx.EpisodeById.TryGetValue(themeEpisodeId, out var themeEp) || !_ctx.IsMainlineTvSeries(themeEp.SeriesId)) continue;
                foreach (var t in themeSongs)
                {
                    if (t.IsBroadcastOnly || t.ThemeKind is not ("OP" or "ED")) continue;
                    if (!themeUseByRecording.TryGetValue(t.SongRecordingId, out var use))
                        themeUseByRecording[t.SongRecordingId] = use = new Dictionary<(int, string), int>();
                    var key = (themeEp.SeriesId, t.ThemeKind);
                    use[key] = use.TryGetValue(key, out int n) ? n + 1 : 1;
                }
            }
            var themeVocalsByAlias = new Dictionary<int, List<(int SeriesId, string Kind, int Episodes)>>();
            var directOwnVocal = new HashSet<int>();
            void AddSungRecording(int aliasId, SongRecording rec)
            {
                if (!sungRecByAlias.TryGetValue(aliasId, out var bySong))
                {
                    bySong = new Dictionary<int, SongRecording>();
                    sungRecByAlias[aliasId] = bySong;
                }
                if (!bySong.TryGetValue(rec.SongId, out var existing)
                    || _ctx.RecordingSeriesStart(rec) < _ctx.RecordingSeriesStart(existing))
                {
                    bySong[rec.SongId] = rec;
                }
            }
            foreach (var (recId, singers) in _ctx.SingersByRecording)
            {
                if (!_ctx.SongRecordingById.TryGetValue(recId, out var rec)) continue;
                foreach (var s in singers)
                {
                    if (s.BillingKind == SingerBillingKind.Person && string.Equals(s.RoleCode, "VOCALS", StringComparison.Ordinal))
                    {
                        foreach (var direct in new[] { s.PersonAliasId, s.SlashPersonAliasId })
                        {
                            if (direct is not int directAlias) continue;
                            directOwnVocal.Add(directAlias);
                            if (!themeUseByRecording.TryGetValue(s.SongRecordingId, out var use)) continue;
                            if (!themeVocalsByAlias.TryGetValue(directAlias, out var themes))
                                themeVocalsByAlias[directAlias] = themes = new List<(int, string, int)>();
                            foreach (var (key, count) in use) themes.Add((key.SeriesId, key.Kind, count));
                        }
                    }
                    // 1 行内で同じ人物名義が複数の参加者に現れても（スラッシュ並列キャラの同一声優など）1 回だけ記録する。
                    var seenInRow = new HashSet<int>();
                    foreach (var p in _ctx.ExpandSingerParticipants(s))
                    {
                        if (p.PersonAliasId is not int paid || !seenInRow.Add(paid)) continue;
                        AddSingerSong(paid, rec.SongId, s.RoleCode);
                        AddSungRecording(paid, rec);
                        if (!sungRecIdsByAlias.TryGetValue(paid, out var recsBySong))
                            sungRecIdsByAlias[paid] = recsBySong = new Dictionary<int, HashSet<int>>();
                        if (!recsBySong.TryGetValue(rec.SongId, out var recIds))
                            recsBySong[rec.SongId] = recIds = new HashSet<int>();
                        recIds.Add(rec.SongRecordingId);
                        if (p.CharacterAliasId is null && string.Equals(s.RoleCode, "VOCALS", StringComparison.Ordinal))
                            ownNameVocal.Add(paid);
                    }
                }
            }
            _songRolesByAlias = bucket.ToDictionary(
                kv => kv.Key,
                kv => (IReadOnlyList<(int SongId, string RoleCode)>)kv.Value);
            _sungRecordingByAlias = sungRecByAlias.ToDictionary(
                kv => kv.Key,
                kv => (IReadOnlyDictionary<int, SongRecording>)kv.Value);
            _sungRecordingIdsByAlias = sungRecIdsByAlias.ToDictionary(
                kv => kv.Key,
                kv => (IReadOnlyDictionary<int, IReadOnlySet<int>>)kv.Value.ToDictionary(x => x.Key, x => (IReadOnlySet<int>)x.Value));
            _ownNameVocalAliases = ownNameVocal;
            _themeVocalsByAlias = themeVocalsByAlias;
            _directOwnVocalAliases = directOwnVocal;
        }

        // song_id → recordings の索引も 1 度だけ組み立てておく（カード行の出典シリーズ解決用）。
        if (_recordingsBySong is null)
        {
            _recordingsBySong = _ctx.SongRecordingById.Values
                .GroupBy(r => r.SongId)
                .ToDictionary(
                    g => g.Key,
                    g => (IReadOnlyList<SongRecording>)g.OrderBy(r => r.SongRecordingId).ToList());
        }

        // 年表の組み立ても並列レンダリングの前に用意する（歌・劇伴・盤の日付は盤と商品を読んで決める）。
        _timelineBuilder ??= new CreditTimelineBuilder(
            _ctx,
            await MusicTimelineDates.LoadAsync(_ctx, _discsRepo, _productsRepo, ct).ConfigureAwait(false),
            _songRolesByAlias!,
            _sungRecordingByAlias!);

        // 「代表作（プリキュアを除く）」も並列レンダリングの前に全件を読み、人物ごとの表示行にしておく。
        if (_notableWorksByPerson is null)
        {
            var allWorks = await _notableWorksRepo.GetAllAsync(ct).ConfigureAwait(false);
            _notableWorksByPerson = allWorks
                .GroupBy(w => w.PersonId)
                .ToDictionary(
                    g => g.Key,
                    g => (IReadOnlyList<NotableWorkView>)g.Select(ToNotableWorkView).ToList());
        }

        // 出典も並列レンダリングの前に全件を読み、人物ごとの脚注と本文の番号にしておく。
        _sourcesByPerson ??= EntitySourceFootnotes.ByPerson(await _sourcesRepo.GetAllAsync(ct).ConfigureAwait(false));

        // 「役職履歴」も並列レンダリングの前に全件を読み、人物ごとに会社のまとまり（並び順で同じ会社が続く行）にしておく。
        if (_positionGroupsByPerson is null)
        {
            var allPositions = await _positionsRepo.GetAllAsync(ct).ConfigureAwait(false);
            // 見出しに添える会社名（役職履歴に出る会社だけ引く）。
            var companyNames = new Dictionary<int, string>();
            foreach (int cid in allPositions.Where(p => p.CompanyId.HasValue).Select(p => p.CompanyId!.Value).Distinct())
                if (await _companiesRepo.GetByIdAsync(cid, ct).ConfigureAwait(false) is { } company) companyNames[cid] = company.Name;
            _positionGroupsByPerson = allPositions
                .GroupBy(p => p.PersonId)
                .ToDictionary(g => g.Key, g => BuildPositionGroups(g.ToList(), companyNames));
        }

        // 人物索引は「クリエイター > スタッフ」（/creators/staff/）に集約。
        // 本ジェネレータは人物単体の詳細ページ（/people/{名前}/）生成に専念する。

        // 詳細ページ。関与が 1 件もない人物もページは作る（直リンク用）。
        // 2 相生成：レンダリング＋ファイル書き出し（出力先はページごとに別パス）は並列、
        // サマリ・進捗・sitemap 記録だけを元順序で逐次に行う。
        // 詳細ページ生成経路は本メソッド前半で確定済みの読み取り専用辞書（_aliasesByPerson /
        // _songRolesByAlias / _recordingsBySong 等）とスレッドセーフな描画ヘルパしか触らないため、
        // 人物単位で安全に並列化できる（sitemap.xml の URL 並びは逐次記録で決定論を維持）。
        var urlPaths = new string[persons.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, persons.Count),
            new ParallelOptions { CancellationToken = ct },
            (i, _) =>
            {
                urlPaths[i] = RenderDetail(persons[i], aliasById);
                return ValueTask.CompletedTask;
            }).ConfigureAwait(false);
        foreach (var urlPath in urlPaths)
        {
            _page.RecordWritten(urlPath, "persons");
        }

        _ctx.Logger.Success($"persons: {persons.Count} ページ");
        _ctx.Logger.Info("  " + TitleNoteStats.Summary());

        // ユニット（人物の行を持たない名義）の詳細ページ /units/{名前}/。人物と同じ曲の索引（_songRolesByAlias など）を使う
        // （ExpandSingerParticipants がユニットの名義自身も参加者として返すので、索引にユニットの名義の曲も載っている）。
        int unitCount = 0;
        foreach (var unitAliasId in _ctx.EntityUrls.UnitAliasIds)
        {
            if (!aliasById.TryGetValue(unitAliasId, out var unitAlias)) continue;
            _page.RecordWritten(RenderUnitDetail(unitAlias), "units");
            unitCount++;
        }
        _ctx.Logger.Success($"units: {unitCount} ページ");
    }

    /// <summary>
    /// ユニット詳細ページ <c>/units/{名前}/</c> をレンダリングしてファイルへ書き出し、URL パスを返す。
    /// 見出しはユニットの名義の表記、基本情報にメンバー（人物は人物詳細へ、キャラクターは声優つきでキャラクター詳細へ）、
    /// 本文に人物詳細と同じ「音楽クレジット」の節（ユニットの名義で関わった歌唱・コーラス・作詞・作曲・編曲・演奏など）を置く。
    /// </summary>
    private string RenderUnitDetail(PersonAlias unit)
    {
        string url = _ctx.EntityUrls.UnitUrl(unit.AliasId)!;
        // ピンポイントビルドで書かないページは、組み立てごと飛ばす。
        if (!_page.IsTarget(url)) return url;
        string name = unit.Name;
        var members = BuildUnitMembers(unit.AliasId);
        var aliasIds = new[] { unit.AliasId };
        var songCards = BuildPersonSongCards(aliasIds);
        foreach (var card in songCards)
            card.AliasUses = SongAliasUses(card.SongId, aliasIds).ToList();
        var musicSections = BuildPersonMusicSections(aliasIds, songCards, name);
        // 歌唱者（歌・コーラス・台詞）として参加したユニットか。歌唱の一覧へ戻るリンクとパンくずを出し分ける。
        bool isSinger = songCards.Any(c => c.Roles.Any(r => PathUtil.IsSingerRole(r.Code)));
        // 年表：ユニットの名義で関わった役職ごとの線表（本編クレジットに載っていればその役職も。参加のある期間だけ）。
        var unitMainInvolvements = _index.ByPersonAlias.TryGetValue(unit.AliasId, out var unitInvs)
            ? unitInvs.Where(IsMainInvolvement).ToList()
            : new List<Involvement>();
        var creditTimeline = _timelineBuilder!.BuildForPerson(
            aliasIds, unitMainInvolvements, BuildPersonInvolvementGroups(aliasIds, IsMainInvolvement));

        var content = new UnitDetailModel
        {
            Unit = new UnitView
            {
                Name = name,
                NameKana = unit.NameKana ?? "",
                Members = members
            },
            MusicSections = musicSections,
            CreditTimeline = creditTimeline,
            Timeline = creditTimeline?.Timeline,
            IsSinger = isSinger,
        };
        int songCount = content.MusicSongTotal;

        // meta description：「プリキュアの歌に参加したユニット（N 曲）。メンバー：…」（名前はページ名に出ている）
        var memberNames = members.Select(m => m.PlainName).Where(n => n.Length > 0).ToList();
        string memberSentence = memberNames.Count > 0 ? $"。メンバー：{string.Join("・", memberNames)}" : "";
        string metaDescription = $"プリキュアの歌に参加したユニット（{songCount} 曲）{memberSentence}";

        // 構造化データは Schema.org の MusicGroup 型（メンバーは名前だけを並べる）。
        var jsonLdDict = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "MusicGroup",
            ["name"] = name,
            ["description"] = metaDescription
        };
        if (!string.IsNullOrEmpty(_ctx.Config.BaseUrl)) jsonLdDict["url"] = _ctx.Config.BaseUrl + url;
        if (memberNames.Count > 0)
            jsonLdDict["member"] = memberNames.Select(n => new Dictionary<string, object?> { ["@type"] = "Person", ["name"] = n }).ToList();

        var layout = new LayoutModel
        {
            PageTitle = name,
            MetaDescription = metaDescription,
            // パンくずは、歌唱者として参加したユニットだけ「歴代プリキュア歌唱」を挟む。
            Breadcrumbs = isSinger
                ? new[]
                {
                    new BreadcrumbItem { Label = "ホーム", Url = "/" },
                    new BreadcrumbItem { Label = "歴代クリエイター", Url = PathUtil.CreatorsLandingUrl() },
                    new BreadcrumbItem { Label = "歴代プリキュア歌唱", Url = PathUtil.CreatorsSingersUrl() },
                    new BreadcrumbItem { Label = name, Url = "" }
                }
                : new[]
                {
                    new BreadcrumbItem { Label = "ホーム", Url = "/" },
                    new BreadcrumbItem { Label = "歴代クリエイター", Url = PathUtil.CreatorsLandingUrl() },
                    new BreadcrumbItem { Label = name, Url = "" }
                },
            OgType = "profile",
            JsonLd = JsonLdBuilder.Serialize(jsonLdDict),
            OgCard = BuildUnitOgCard(name, memberNames, songCards)
        };

        _page.RenderAndWriteFile(url, "units-detail.sbn", content, layout);
        return url;
    }

    /// <summary>
    /// ユニットのメンバーを表示順（member_seq）に並べる。人物のメンバーは名義の表記で人物詳細へリンクし（人物の行が無い名義は文字だけ）、
    /// キャラクターのメンバーはキャラクター詳細へのリンクに「(CV: 声優)」を添える（「/」で並べるもう一方の名義があれば続けて出す）。
    /// </summary>
    private IReadOnlyList<UnitMemberView> BuildUnitMembers(int unitAliasId)
    {
        if (!_ctx.UnitMembersByAlias.TryGetValue(unitAliasId, out var members)) return Array.Empty<UnitMemberView>();
        var personIdsByAlias = _personIdsByAliasForUnits ??= _ctx.AliasIdsByPerson
            .SelectMany(kv => kv.Value.Select(aid => (Alias: aid, Person: kv.Key)))
            .GroupBy(x => x.Alias)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Person).ToList());
        string PersonAliasHtml(int aliasId, out string plain)
        {
            plain = _ctx.PersonAliasById.TryGetValue(aliasId, out var a) ? a.GetDisplayName() : "";
            if (plain.Length == 0) return "";
            if (personIdsByAlias.TryGetValue(aliasId, out var pids) && pids.Count == 1)
                return $"<a href=\"{PathUtil.PersonUrl(pids[0])}\">{HtmlUtil.Escape(plain)}</a>";
            return HtmlUtil.Escape(plain);
        }
        string CharacterAliasHtml(int aliasId, out string plain)
        {
            plain = _ctx.CharacterAliasById.TryGetValue(aliasId, out var ca) ? ca.Name : "";
            if (plain.Length == 0 || ca is null) return HtmlUtil.Escape(plain);
            return $"<a href=\"{PathUtil.CharacterUrl(ca.CharacterId)}\">{HtmlUtil.Escape(plain)}</a>";
        }

        var result = new List<UnitMemberView>();
        foreach (var m in members.OrderBy(x => x.MemberSeq))
        {
            if (m.MemberKind == PersonAliasMemberKind.Person && m.MemberPersonAliasId is int paid)
            {
                string html = PersonAliasHtml(paid, out var plain);
                if (plain.Length > 0) result.Add(new UnitMemberView { Html = html, PlainName = plain });
            }
            else if (m.MemberCharacterAliasId is int caid)
            {
                string html = CharacterAliasHtml(caid, out var plain);
                if (m.MemberSlashCharacterAliasId is int scaid)
                {
                    html += " / " + CharacterAliasHtml(scaid, out var slashPlain);
                    plain += " / " + slashPlain;
                }
                if (m.MemberVoicePersonAliasId is int vpaid)
                {
                    string voice = PersonAliasHtml(vpaid, out var voicePlain);
                    if (voicePlain.Length > 0) html += $"<span class=\"unit-member-cv\">(CV: {voice})</span>";
                }
                if (plain.Length > 0) result.Add(new UnitMemberView { Html = html, PlainName = plain });
            }
        }
        return result;
    }

    /// <summary>
    /// ユニット詳細の OGP カード（プロフィール組み）。「ユニット名 → メンバー → 歌った曲 → 初参加の曲」の順。
    /// 色帯と透かしは音楽（紫、「ユニット」）。曲数は出さない（クレジットの入力が進むたびに変わり、数だけでは何を歌ったかが伝わらないため）。
    /// </summary>
    private static OgCardSpec BuildUnitOgCard(string name, IReadOnlyList<string> memberNames, IReadOnlyList<PersonSongCard> songCards)
    {
        var inline = memberNames.Count > 0
            ? new[] { new OgCardFactLine("メンバー", string.Join("・", memberNames.Take(6)) + (memberNames.Count > 6 ? " ほか" : "")) }
            : Array.Empty<OgCardFactLine>();
        var first = songCards.OrderBy(c => c.SortRecordingId).ThenBy(c => c.SongId).FirstOrDefault();
        return new OgCardSpec(Kicker: "", Title: name)
        {
            InlineFacts = inline,
            BandColorHex = OgCardColors.Music,
            Watermark = "ユニット",
            // 歌った曲（と、あれば作詞などの役職ごとの曲）を曲名で並べる。
            Facts = BuildSongGroupLines(songCards),
            FootFacts = first is null
                ? Array.Empty<OgCardFactLine>()
                : new[] { new OgCardFactLine("初参加", $"「{PrecureDataStars.TemplateRendering.JapaneseQuotes.InQuotes(first.Title)}」") }
        };
    }

    /// <summary>人物詳細ページ <c>/people/{名前}/</c> をレンダリングしてファイルへ書き出し、URL パスを返す。
    /// 並列レンダリングフェーズから複数スレッドで同時に呼ばれるため共有状態への書き込みは行わない
    /// （出力ファイルパスはページごとに異なるため書き出しは安全。サマリ・sitemap 記録は
    /// 呼び出し側が逐次フェーズで行う）。</summary>
    private string RenderDetail(
        Person person,
        IReadOnlyDictionary<int, PersonAlias> aliasById)
    {
        // ピンポイントビルドで書かないページは、組み立てごと飛ばす。
        string targetUrl = PathUtil.PersonUrl(person.PersonId);
        if (!_page.IsTarget(targetUrl)) return targetUrl;

        var aliasIds = _aliasesByPerson!.TryGetValue(person.PersonId, out var ids)
            ? ids
            : Array.Empty<int>();
        var aliases = aliasIds
            .Select(id => aliasById.TryGetValue(id, out var a) ? a : null)
            .Where(a => a is not null)
            .Cast<PersonAlias>()
            .ToList();

        // 名義の時系列順序付け：predecessor を逆方向にたどって最古の alias を root にし、
        // そこから successor チェーンで並べる。リング構造や複線がある場合は、
        // 解けたチェーンに含まれない alias を末尾にまとめて出す。
        var aliasViews = OrderAliasesChronologically(aliases);

        // 見出しは表示名義（本名義 → 公開中の名義 → 最新名義。URL と同じ EntityUrlRegistry の決定に従う）。
        // 表示名義の無い人物は正式名。
        string displayName = _ctx.EntityUrls.PersonDisplayName(person.PersonId) ?? person.FullName;
        string displayNameKana = _ctx.EntityUrls.PersonDisplayKana(person.PersonId) ?? (person.FullNameKana ?? "");
        // 見出し・ページタイトル・パンくず・OGP カードには、同姓同名の別人を見分ける添え書きを添えた名乗りを使う。
        // 名義との比較（別名義の欄を出すか等）と本文・JSON-LD には添え書きの無い displayName を使う。
        string displayLabel = _ctx.EntityUrls.PersonDisplayLabel(person.PersonId) ?? displayName;

        // 本編クレジットの欄で見る名義：本人の名義に、本人がメンバーに入っているユニットの名義を足したもの
        // （ユニットの名義でクレジットされた回も、名義ごとのセクションでユニットの名前の下に出す）。
        // 音楽クレジットはユニットのメンバーへの展開を曲の索引側で済ませているので、本人の名義だけで引く。
        // ユニットの名義の後ろにメンバーも 1 人ずつクレジットされている回（「Berryz工房」の後に 7 人が並ぶ声の出演など）は、
        // 本人の名義の関与と（作品・回・OP/ED・役職）が重なるので、重ならない関与を持つユニットの名義だけを足す。
        var ownCreditKeys = aliasIds
            .Where(_index.ByPersonAlias.ContainsKey)
            .SelectMany(id => _index.ByPersonAlias[id])
            .Where(IsMainInvolvement)
            .Select(CreditKey)
            .ToHashSet();
        var creditAliasIds = aliasIds
            .Concat(aliasIds
                .SelectMany(id => _unitAliasIdsByMemberAlias!.TryGetValue(id, out var units) ? units : Array.Empty<int>())
                .Where(unitId => _index.ByPersonAlias.TryGetValue(unitId, out var unitInvs)
                                 && unitInvs.Where(IsMainInvolvement).Any(inv => !ownCreditKeys.Contains(CreditKey(inv)))))
            .Distinct()
            .ToList();
        static (int, int?, string, string) CreditKey(Involvement inv) => (inv.SeriesId, inv.EpisodeId, inv.CreditKind, inv.RoleCode);

        // 役職別グループ化された関与一覧を組み立て（フラット、全名義横断）。
        // 本編クレジットの欄には本編のクレジット階層に載った関与だけを出す（主題歌・挿入歌経由の作家・歌唱と
        // 劇伴の作曲・編曲は音楽クレジットの欄に分ける）。
        var involvementGroups = BuildPersonInvolvementGroups(creditAliasIds, IsMainInvolvement);

        // クレジットのある名義が 2 つ以上あるとき、または 1 つでも見出しの名前（表示名義）と違うときは、
        // 名義単位のセクション（初登場順）に分ける（企業・団体詳細と同じ規律）。改名して見出しが現在の名前になった
        // 人物でも、クレジットされた当時の名義が分かるようにする。それ以外はテンプレ側が involvementGroups のフラット表示を使う。
        var involvementSections = BuildPersonAliasInvolvementSections(creditAliasIds, aliasById, displayName);

        // 表示用の欄には、ぷちきゅあ（YouTube の動画の概要欄のスタッフ）の行も混ぜる（PetitcureSectionBuilder.MergeIntoGroups）。
        // 年表・説明文・構造化データの役職・担当の数・OGP カードは、上の本編クレジットだけの欄と関与から作る（ぷちきゅあを数えない）。
        var (displayGroups, displaySections) = MergePetitcure(aliasIds, aliasById, involvementGroups, involvementSections);

        // クレジット合計バッジは role 別 EpisodeCount の単純合算ではなく distinct 話数・本数で出す。
        // 同一名義が同じ話数に複数役職でクレジットされている場合、role ごとの EpisodeCount を
        // 合算すると同じ話数を二重に数えてしまうため、全名義の関与を再度 InvolvementRowBuilder に
        // 通してシリーズ単位で distinct 集計する（CompaniesGenerator と同じ規律）。
        var allPersonInvolvements = creditAliasIds.Where(_index.ByPersonAlias.ContainsKey).SelectMany(id => _index.ByPersonAlias[id])
            .Where(IsMainInvolvement).ToList();
        var (_, creditEpisodeCountTotal, creditMovieCountTotal, creditOtonaEpisodeCountTotal) = InvolvementRowBuilder.BuildSeriesRows(_ctx, allPersonInvolvements);

        // 「音楽クレジット」セクション（作詞・作曲・編曲 / 演奏・コーラス等 / レコーディング / 音盤製作）。
        var songCards = BuildPersonSongCards(aliasIds);
        // 曲ごとに、どの役職でどの名義を使ったかを控えておく（音楽クレジットの小見出しごとに「〇〇 名義」を添えるため）。
        foreach (var card in songCards)
            card.AliasUses = SongAliasUses(card.SongId, aliasIds).ToList();
        var musicSections = BuildPersonMusicSections(aliasIds, songCards, displayName);
        // 誕生日表記：BirthYearVisibility=PUBLIC かつ BirthYear ありなら「YYYY年M月D日」、
        // 非公開もしくは未設定なら年抜きの「M月D日」。BirthMonth / BirthDay の片方でも未設定なら空文字。
        string birthday = FormatBirthday(person);
        // 没年月日表記：分かっている所まで（「2025年8月20日」「2016年10月」「2016年」）。没年が無ければ空文字。
        // 年しか分からないときは見出しを「没年」にする。
        string deathDate = FormatDeathDate(person);
        string deathDateLabel = person.DeathMonth is null ? "没年" : "没年月日";
        // 初参加：本編クレジット（声の出演を含む）のいちばん早い話。収録範囲外なら null。基本情報と OGP カードで使う。
        var firstAppearance = FirstAppearanceResolver.Resolve(_ctx, allPersonInvolvements);
        // 年表：役職・役柄ごとの線表（その人の参加のある期間だけ）。描ける参加が無ければ出さない。
        var creditTimeline = _timelineBuilder!.BuildForPerson(aliasIds, allPersonInvolvements, involvementGroups);

        var content = new PersonDetailModel
        {
            Person = new PersonView
            {
                PersonId = person.PersonId,
                DisplayName = displayLabel,
                DisplayNameKana = displayNameKana,
                FullName = person.FullName,
                FullNameKana = person.FullNameKana ?? "",
                NameEn = person.NameEn ?? "",
                Birthday = birthday,
                DeathDate = deathDate,
                DeathDateLabel = deathDateLabel,
                FirstAppearanceHtml = firstAppearance?.ToHtml() ?? "",
                OfficialUrl = person.OfficialUrl ?? "",
                AffiliationUrl = person.AffiliationUrl ?? "",
                LinkCollectionUrl = person.LinkCollectionUrl ?? "",
                XUrl = person.XUrl ?? "",
                XSubUrl = person.XSubUrl ?? "",
                BlueskyUrl = person.BlueskyUrl ?? "",
                InstagramUrl = person.InstagramUrl ?? "",
                YoutubeUrl = person.YoutubeUrl ?? "",
                BlogUrl = person.BlogUrl ?? "",
                PixivUrl = person.PixivUrl ?? "",
                PortfolioUrl = person.PortfolioUrl ?? "",
                WikipediaUrl = person.WikipediaUrl ?? ""
            },
            InvolvementGroups = displayGroups,
            InvolvementSections = displaySections,
            CreditEpisodeCountTotal = creditEpisodeCountTotal,
            CreditMovieCountTotal = creditMovieCountTotal,
            CreditOtonaEpisodeCountTotal = creditOtonaEpisodeCountTotal,
            CreditTimeline = creditTimeline,
            Timeline = creditTimeline?.Timeline,
            MusicSections = musicSections,
            NotableWorks =_notableWorksByPerson!.TryGetValue(person.PersonId, out var works)
                ? works
                : Array.Empty<NotableWorkView>(),
            PositionGroups = _positionGroupsByPerson!.TryGetValue(person.PersonId, out var positionGroups)
                ? positionGroups
                : Array.Empty<PositionGroupView>(),
            Sources = _sourcesByPerson!.TryGetValue(person.PersonId, out var sources)
                ? sources
                : EntitySourceFootnotes.Empty,
        };
        // 人物詳細の構造化データは Schema.org の Person 型。
        string baseUrl = _ctx.Config.BaseUrl;
        string personUrl = PathUtil.PersonUrl(person.PersonId);
        var alternateNames = aliasViews
            .Select(a => a.Name)
            .Where(n => !string.IsNullOrEmpty(n) && !string.Equals(n, displayName, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // MetaDescription を実データから組み立てる。
        // 「{人名}は、プリキュアシリーズで{役職1}({N話})・{役職2}({N話})などを担当。」を骨格にする。
        var petitcureEntries = PetitcureSectionBuilder.MetaDescriptionEntries(_ctx, aliasIds
            .SelectMany(id => _ctx.Petitcure.StaffByPersonAlias.TryGetValue(id, out var rows) ? rows : Array.Empty<PetitcureVideoStaff>()));
        var topVoice = TopVoiceRole(allPersonInvolvements, involvementGroups);
        // 歌った人として言うか。題の括弧・説明文・カードで同じ判定（IsSinger）を使う。
        bool sangAsSelf = IsSinger(aliasIds, allPersonInvolvements);
        var (metaDescription, headRoleCode, headRoleLabel) = BuildPersonMetaDescription(displayName, allPersonInvolvements, involvementGroups, musicSections,
            aliasIds, petitcureEntries, topVoice, sangAsSelf, songCards);

        // jobTitle は involvementGroups の RoleLabel（役職名 / 例：「監督」「脚本」）から
        // 担当話数の多い順で上位 3 件のラベルを取り出す。Count は当該役職での担当エピソード数。
        var topJobTitles = involvementGroups
            .OrderByDescending(g => g.Count)
            .Select(g => g.RoleLabel)
            .Where(label => !string.IsNullOrWhiteSpace(label) && label != "(役職未設定)")
            .Distinct(StringComparer.Ordinal)
            .Take(3)
            .ToList();

        var jsonLdDict = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "Person",
            ["name"] = displayName,
            // description は SERP のリッチスニペットや AI 検索エンジンの要約候補として参照される。
            // MetaDescription と同じ文面を入れて二重整合性を担保する。
            ["description"] = metaDescription
        };
        // 英語表記（persons.name_en、氏名全体のローマ字）は正式名の英語表記なので、見出しの名前が正式名と同じときだけ
        // 別名として添える（givenName は「名」だけを入れる欄なので氏名全体は入れない）。見出しが別の名義のときに
        // 正式名のローマ字を添えると、別の名義の読みが混ざって見える。
        var alternateNamesForJsonLd = alternateNames.ToList();
        if (!string.IsNullOrEmpty(person.NameEn) && string.Equals(displayName, person.FullName, StringComparison.Ordinal)
            && !alternateNamesForJsonLd.Contains(person.NameEn, StringComparer.Ordinal))
            alternateNamesForJsonLd.Add(person.NameEn);
        if (alternateNamesForJsonLd.Count > 0) jsonLdDict["alternateName"] = alternateNamesForJsonLd;
        if (!string.IsNullOrEmpty(baseUrl)) jsonLdDict["url"] = baseUrl + personUrl;
        if (topJobTitles.Count > 0)
        {
            // jobTitle は単一文字列でも配列でも有効（Schema.org 仕様）。Person の主要な役職を
            // 配列で複数並べる形式は職能横断を素直に表現できる（アニメスタッフは複数の役職を兼ねるため）。
            jsonLdDict["jobTitle"] = topJobTitles;
        }

        var jsonLd = JsonLdBuilder.Serialize(jsonLdDict);

        // 題（<title>・og:title・twitter:title）には、名前の後ろに「何をした人か」を括弧で添える（「石田 彰（コロン役）」）。
        // ページの見出し・パンくず・カードの見出しは名前だけのまま。
        var titleNote = BuildPersonTitleNote(allPersonInvolvements, topVoice, musicSections, sangAsSelf,
            BuildSongGroupLines(songCards).Select(l => l.Label).ToList(), petitcureEntries, headRoleCode, headRoleLabel,
            WritingRoleLabels(songCards, musicSections));
        TitleNoteStats.Record(titleNote.Rule);

        var layout = new LayoutModel
        {
            // 題の括弧は 1 つだけ。見分けの括弧（「佐藤 元 (アニメーター)」の「(アニメーター)」）は見出しと URL にだけ出し、
            // 題には括弧の無い名前を使う（「佐藤 元（アニメーター）」「佐藤 元（小松崎純一役）」）。題の括弧が無い人だけ、見分けの括弧を題に出す。
            PageTitle = titleNote.Text.Length > 0 ? $"{displayName}（{titleNote.Text}）" : displayLabel,
            MetaDescription = metaDescription,
            // パンくずの中間の段は、本人が載っている一覧（スタッフ → 声の出演 → 歌唱 → 音楽制作 の順で最初のもの）。
            // どの一覧にも載っていなければ中間の段を置かない。
            Breadcrumbs = CreatorListMembership.DetailBreadcrumbs(_ctx.CreatorLists.ListForPerson(person.PersonId), displayLabel),
            OgType = "profile",
            JsonLd = jsonLd,
            // カードの見出しも題と同じく、題の括弧（＝透かし）がある人は見分けの括弧の無い名前にする（透かしで見分けが付き、
            // 「佐藤 元 (アニメーター)」の見出しと「アニメーター」の透かしが同じ言葉で並ばないように）。
            OgCard = BuildOgCard(titleNote.Text.Length > 0 ? displayName : displayLabel, allPersonInvolvements, songCards, firstAppearance, sangAsSelf, titleNote.Text,
                aliasIds, petitcureEntries, musicSections)
        };

        _page.RenderAndWriteFile(personUrl, "persons-detail.sbn", content, layout);
        return personUrl;
    }

    /// <summary>
    /// 人物詳細ページの OGP カードを組み立てる（プロフィール組み）。
    /// 「氏名 → 何をしてきたか（役職ごとの作品、役職ごとの曲）→ 初参加」の順に置き、「プリキュアで何をしてきた人か」を事績で示す。
    /// 色帯は人物の青（声の出演しかない人物は緑、歌手と音楽だけの人は音楽の紫）、透かしは題の括弧と同じ役・役職（<paramref name="titleNote"/>。
    /// 「アニメーター」「レジーナ役」「キュアソード・剣崎真琴役 / 歌」など。題・説明文の頭・カードは同じ選び方で同じ役を出す）。
    /// 担当した話数・本数・曲数は出さない（役職を足した延べの数では仕事の大きさが読めず、クレジットの入力が進むたびに変わってしまうため）。
    /// 歌手（<paramref name="isSinger"/>）は曲の項目を先に、声の出演などの項目を後ろに並べ、初参加も最初の曲にする。
    /// それ以外の人は本編の役職の項目を先に、曲の項目を後ろに並べる（本編のクレジットが無い作詞家・作曲家は曲だけになる）。
    /// </summary>
    /// <param name="isSinger">
    /// 声の出演をしたことのある歌手と、歌うこともある声優を分ける。本人の名義で歌（コーラスは除く）を担当した録音があり、
    /// 本編のクレジットに主な役職（メインスタッフかオープニングの役職。主題歌・挿入歌の役職は除く）が無い人を歌手とする。声優がキャラクターの名義で歌った曲は数えない。
    /// </param>
    /// <param name="titleNote">題の括弧（<see cref="BuildPersonTitleNote"/>）。透かしに同じ文字を出す。空なら主な役職などで決める。</param>
    /// <param name="aliasIds">本人の名義。本編の役職も曲の項目も無い人（盤の演奏・録音・音盤製作だけの人）は、盤の音楽クレジットを項目にする
    /// （<see cref="BuildDiscCreditLines"/>）。</param>
    /// <param name="petitcureEntries">ぷちきゅあの項目。ほかの項目が何も無い人（ぷちきゅあだけの人）は、ぷちきゅあの役職を項目にする。</param>
    /// <param name="musicSections">音楽の区分。盤の音楽クレジットも無い人（劇伴が使った曲の作曲者など）は、区分の行（「役職　『作品』劇伴」）を項目にする。</param>
    private OgCardSpec BuildOgCard(
        string displayName,
        IReadOnlyList<Involvement> mainInvolvements,
        IReadOnlyList<PersonSongCard> songCards,
        FirstAppearance? firstAppearance,
        bool isSinger,
        string titleNote,
        IReadOnlyList<int> aliasIds,
        IReadOnlyList<string> petitcureEntries,
        IReadOnlyList<PersonMusicSection> musicSections)
    {
        // 曲の項目を別に並べる人は、主題歌・挿入歌の役職を本編の項目にしない（同じ仕事が二重に出るため）。
        var career = OgCareerCardParts.BuildCareerLines(_ctx, mainInvolvements, excludeSongRoles: songCards.Count > 0);
        var songs = BuildSongGroupLines(songCards);
        var facts = isSinger ? songs.Concat(career).ToList() : career.Concat(songs).ToList();
        // 本編の役職も曲の項目も無い人：盤の音楽クレジット（演奏・録音・音盤製作など）を項目にし、初参加はいちばん早い盤にする。
        OgCardFactLine? discDebut = null;
        if (facts.Count == 0)
        {
            var (discLines, debutLine) = BuildDiscCreditLines(aliasIds);
            facts = discLines.ToList();
            discDebut = debutLine;
        }
        // それも無い人（劇伴が使った曲〔著作物〕の作曲者など）：音楽の区分の行から、役職ごとに「『作品』劇伴」などを並べた段。
        if (facts.Count == 0)
        {
            facts = musicSections
                .SelectMany(sec => sec.Kinds.SelectMany(k => k.Items))
                .SelectMany(i => i.Roles.Select(r => (Role: r, Value: i.SubLabel.StartsWith("劇伴", StringComparison.Ordinal)
                    ? $"『{i.Title}』劇伴" : $"『{PrecureDataStars.TemplateRendering.JapaneseQuotes.InQuotes(i.Title)}』")))
                .GroupBy(x => x.Role.Code, StringComparer.Ordinal)
                .Select(g =>
                {
                    var items = g.Select(x => x.Value).Distinct(StringComparer.Ordinal).ToList();
                    string color = OgRolePalette.ColorFor(g.Key);
                    return (items.Count, Order: (int)g.First().Role.DisplayOrder, Line: new OgCardFactLine(g.First().Role.Label, "")
                    {
                        LabelColorHex = color.Length > 0 ? color : OgCardColors.Music,
                        Items = items.Take(OgCareerCardParts.GroupItemsMax).ToList(),
                        ItemsHaveMore = items.Count > OgCareerCardParts.GroupItemsMax
                    });
                })
                .OrderByDescending(x => x.Count).ThenBy(x => x.Order)
                .Select(x => x.Line)
                .ToList();
        }
        // それも無いぷちきゅあだけの人：ぷちきゅあの役職（「役職（2025年『ぷちきゅあ…』）」の役職と作品）を項目にする。
        if (facts.Count == 0)
        {
            facts = petitcureEntries.Select(e =>
            {
                int paren = e.IndexOf('（');
                if (paren <= 0 || !e.EndsWith('）')) return new OgCardFactLine("", e);
                string work = e[(paren + 1)..^1];
                int q = work.IndexOf('『');
                return new OgCardFactLine(e[..paren], q >= 0 ? work[q..] : work);
            }).ToList();
        }

        // 透かしは題の括弧と同じ役・役職。題の括弧が無い人だけ、主な役職（本編の役職が無く音楽だけの人は、曲のいちばん多い役職）。
        string mainRole = OgCareerCardParts.ResolveMainRoleLabel(_ctx, mainInvolvements);
        bool musicOnly = !isSinger && mainRole.Length == 0 && songs.Count > 0;
        string watermark = titleNote.Length > 0 ? titleNote : isSinger ? "歌" : musicOnly ? songs[0].Label : mainRole;

        bool voiceOnly = mainInvolvements.Count > 0 && mainInvolvements.All(i => i.IsVoiceCast);
        string bandColor = isSinger || musicOnly ? OgCardColors.Music : voiceOnly ? OgCardColors.VoiceActor : OgCardColors.Staff;

        // 初参加：歌手は最初の曲（出典の作品の早い順 → 録音の早い順）、それ以外は本編のいちばん早い話。
        OgCardFactLine? debut = null;
        if (isSinger)
        {
            var firstSong = songCards
                .OrderBy(c => c.SeriesStartDateRaw ?? DateOnly.MaxValue)
                .ThenBy(c => c.SortRecordingId)
                .FirstOrDefault();
            if (firstSong is not null)
            {
                string series = firstSong.SeriesTitle.Length > 0 ? $"『{firstSong.SeriesTitle}』" : "";
                debut = new OgCardFactLine("初参加", series + SongTitleItem(firstSong));
            }
        }
        else if (firstAppearance is not null)
        {
            debut = new OgCardFactLine("初参加", firstAppearance.ToPlainText());
        }
        else if (discDebut is not null)
        {
            debut = discDebut;
        }

        // 前置きは置かない。「クリエイター」と名乗らせなくても、氏名と担当役職の並びで何者かは伝わる。
        return new OgCardSpec(Kicker: "", Title: displayName)
        {
            BandColorHex = bandColor,
            Watermark = watermark,
            Facts = facts,
            FootFacts = debut is null ? Array.Empty<OgCardFactLine>() : new[] { debut }
        };
    }

    /// <summary>
    /// 本人の名義で歌った（コーラスを除く）人物を歌手とみなすかを決める。
    /// 本人の名義の歌があり、本編のクレジットに主な役職（<see cref="OgCareerCardParts.HasPrincipalStaffRole"/>）が無ければ歌手。
    /// 作曲家など主な役職を持つ人が本人の名義で歌った場合は、その役職の仕事を先に見せるため歌手にしない。
    /// 演技協力のような端の役職が 1 つあるだけの歌手は歌手のまま。
    /// 声の出演のある人は、本人の名義が録音の歌唱者の行に直に載っているときだけ歌手とする。キャストのユニットのメンバーとして
    /// キャラクターの歌を歌っただけの声優は、歌手に数えない。
    /// 題の括弧・説明文・OGP カードは、どれもこの判定を使う（同じ人が同じ扱いになる）。
    /// </summary>
    private bool IsSinger(IReadOnlyList<int> aliasIds, IReadOnlyList<Involvement> mainInvolvements)
    {
        if (_ownNameVocalAliases is null || !aliasIds.Any(_ownNameVocalAliases.Contains)) return false;
        if (OgCareerCardParts.HasPrincipalStaffRole(_ctx, mainInvolvements)) return false;
        return !mainInvolvements.Any(i => i.IsVoiceCast)
            || (_directOwnVocalAliases is not null && aliasIds.Any(_directOwnVocalAliases.Contains));
    }

    /// <summary>音楽の区分の「作詞・作曲・編曲」の名前（<see cref="BuildPersonMusicSections"/> の区分の名前と同じ）。</summary>
    private const string WritingSectionLabel = "作詞・作曲・編曲";

    /// <summary>音楽の区分の名前を、説明文・題で言う形にする（「演奏等」→「演奏」、「コーラスのみ」→「コーラス」）。</summary>
    private static string MusicSectionLabel(string label) => label.Replace("演奏等", "演奏").Replace("コーラスのみ", "コーラス");

    /// <summary>
    /// 作詞・作曲・編曲の区分で、その人がした役職の名前。曲の役職（作詞・作曲・編曲など）を曲の多い順 → 役職の表示順
    /// （題の括弧・カードの透かしと同じ並び）。曲の役職が無ければ、劇伴の作曲・編曲（話数の多い順）と、劇伴が使った曲（著作物）の役職。
    /// </summary>
    private IReadOnlyList<string> WritingRoleLabels(IReadOnlyList<PersonSongCard> songCards, IReadOnlyList<PersonMusicSection> musicSections)
    {
        var song = songCards
            .SelectMany(c => c.Roles.Where(r => MusicCreditViewBuilder.GroupOf(_ctx, r.Code) == MusicCreditGroups.Writing).Select(r => (Role: r, c.SongId)))
            .GroupBy(x => x.Role.Code, StringComparer.Ordinal)
            .Select(g => (g.First().Role.Label, Songs: g.Select(x => x.SongId).Distinct().Count(), g.First().Role.DisplayOrder))
            .OrderByDescending(x => x.Songs).ThenBy(x => x.DisplayOrder)
            .Select(x => x.Label)
            .ToList();
        if (song.Count > 0) return song;
        var writing = musicSections.FirstOrDefault(s => s.Label == WritingSectionLabel);
        if (writing is null) return Array.Empty<string>();
        return writing.Kinds
            .SelectMany(k => k.BgmGroups.Select(g => (Label: g.RoleLabel, N: g.EpisodeCount, Order: 0))
                .Concat(k.Items.SelectMany(i => i.Roles).Select(r => (Label: r.Label, N: 1, Order: (int)r.DisplayOrder))))
            .Where(x => !string.IsNullOrWhiteSpace(x.Label))
            .GroupBy(x => x.Label, StringComparer.Ordinal)
            .OrderByDescending(g => g.Sum(x => x.N)).ThenBy(g => g.Min(x => x.Order))
            .Select(g => g.Key)
            .ToList();
    }

    /// <summary>
    /// 盤の音楽クレジット（演奏・録音・音盤製作など）だけの人のカードの項目と初参加。役職ごとに 1 項目で、
    /// 値は関わった先の並び（発売日の早い順。入りきらない分は描画の側が後ろから落として「ほか」と添える）。
    /// 項目の並びは関わった先の多い役職 → 役職の表示順。初参加は、いちばん早い盤（「『盤の名前』（2008.3.5）」）。
    /// 値は、関わった曲・劇伴・盤（ページの本文と同じ並び。曲は「曲名」、劇伴は『作品』劇伴、盤は『盤の名前』。祥太さん 11-30「当然A」）。
    /// </summary>
    private (IReadOnlyList<OgCardFactLine> Lines, OgCardFactLine? Debut) BuildDiscCreditLines(IReadOnlyList<int> aliasIds)
    {
        var rows = aliasIds.Where(_ctx.MusicCredits.ByPersonAlias.ContainsKey)
            .SelectMany(id => _ctx.MusicCredits.ByPersonAlias[id])
            .ToList();
        if (rows.Count == 0) return (Array.Empty<OgCardFactLine>(), null);

        // 行の盤（出典の盤。盤そのものに付いた行はその盤）。
        Product? DiscOf(MusicCredit r)
            => (r.SourceProductCatalogNo ?? r.ProductCatalogNo) is string pc && _ctx.MusicCredits.ProductByCatalogNo.TryGetValue(pc, out var p) ? p : null;
        string ItemOf(MusicCredit r)
        {
            if (MusicCreditViewBuilder.DescribeTarget(_ctx, r) is not { } t) return "";
            return r.TargetKind switch
            {
                MusicCreditTargetKinds.Song or MusicCreditTargetKinds.SongRecording => $"「{PrecureDataStars.TemplateRendering.JapaneseQuotes.InQuotes(t.Title)}」",
                MusicCreditTargetKinds.BgmSession => $"『{t.Title}』劇伴",
                _ => $"『{PrecureDataStars.TemplateRendering.JapaneseQuotes.InQuotes(t.Title)}』",
            };
        }
        DateTime SortOf(MusicCredit r) => MusicCreditViewBuilder.DescribeTarget(_ctx, r) is { } t ? t.Sort : DateTime.MaxValue;

        var lines = rows
            .GroupBy(r => r.RoleCode, StringComparer.Ordinal)
            .Select(g =>
            {
                var items = g.Select(r => (Item: ItemOf(r), Sort: SortOf(r), Order: MusicCreditViewBuilder.TargetOrder(_ctx, r)))
                    .Where(x => x.Item.Length > 0)
                    .OrderBy(x => x.Sort).ThenBy(x => x.Order)
                    .Select(x => x.Item)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                int displayOrder = _roleMap!.TryGetValue(g.Key, out var role) ? role.DisplayOrder ?? 0 : 0;
                string color = OgRolePalette.ColorFor(g.Key);
                return (items.Count, displayOrder, Line: new OgCardFactLine(MusicCreditViewBuilder.RoleName(_ctx, g.Key), "")
                {
                    LabelColorHex = color.Length > 0 ? color : OgCardColors.Music,
                    Items = items.Take(OgCareerCardParts.GroupItemsMax).ToList(),
                    ItemsHaveMore = items.Count > OgCareerCardParts.GroupItemsMax
                });
            })
            .Where(x => x.Count > 0)
            .OrderByDescending(x => x.Count).ThenBy(x => x.displayOrder)
            .Select(x => x.Line)
            .ToList();

        var first = rows.Select(DiscOf).Where(d => d is not null).OrderBy(d => d!.ReleaseDate).ThenBy(d => d!.ProductCatalogNo, StringComparer.Ordinal).FirstOrDefault();
        OgCardFactLine? debut = first is null ? null
            : new OgCardFactLine("初参加", $"『{PrecureDataStars.TemplateRendering.JapaneseQuotes.InQuotes(first.Title)}』（{first.ReleaseDate.Year}.{first.ReleaseDate.Month}.{first.ReleaseDate.Day}）");
        return (lines, debut);
    }

    /// <summary>
    /// カードに並べる曲の項目。曲での役職（歌・作詞・作曲・編曲など）ごとに 1 項目で、値は曲名の並び（「歌　「曲名」「曲名」 ほか」）。
    /// 項目の並びは曲の多い役職 → 役職の表示順。項目の中の曲は、TV・映画のオープニング・エンディング主題歌 → それ以外で、
    /// 同じ段の中は出典の作品の早い順。入りきらない曲は描画の側が後ろから落として「ほか」と添える。
    /// </summary>
    private static IReadOnlyList<OgCardFactLine> BuildSongGroupLines(IReadOnlyList<PersonSongCard> songCards)
    {
        static bool IsThemeSong(PersonSongCard c) => c.BadgeClassSuffix is "op" or "ed" or "movie-op" or "movie-ed";
        return songCards
            .SelectMany(c => c.Roles.Select(r => (Role: r, Card: c)))
            .GroupBy(x => x.Role.Code, StringComparer.Ordinal)
            .Select(g =>
            {
                var songs = g.Select(x => x.Card)
                    .DistinctBy(c => c.SongId)
                    .OrderByDescending(IsThemeSong)
                    .ThenBy(c => c.SeriesStartDateRaw ?? DateOnly.MaxValue)
                    .ThenBy(c => c.SortRecordingId)
                    .ToList();
                var role = g.First().Role;
                string color = OgRolePalette.ColorFor(g.Key);
                return (songs.Count, role.DisplayOrder, Line: new OgCardFactLine(role.Label, "")
                {
                    LabelColorHex = color.Length > 0 ? color : OgCardColors.Music,
                    Items = songs.Take(OgCareerCardParts.GroupItemsMax).Select(SongTitleItem).ToList(),
                    ItemsHaveMore = songs.Count > OgCareerCardParts.GroupItemsMax
                });
            })
            .OrderByDescending(x => x.Count).ThenBy(x => x.DisplayOrder)
            .Select(x => x.Line)
            .ToList();
    }

    /// <summary>曲 1 件を項目にした値（「曲名」）。</summary>
    private static string SongTitleItem(PersonSongCard c) => $"「{PrecureDataStars.TemplateRendering.JapaneseQuotes.InQuotes(c.Title)}」";

    /// <summary>
    /// 人物詳細の meta description。主な仕事を「役職（2016年『作品』、2015年『作品』ほか）」の形で「／」でつなぎ、150 字ほどに収める。
    /// 名前はページ名に出ているので入れず、「〜を手がけてきた方です」のような情報のない言い回しも付けない。
    /// 項目は仕事の重さの順に並べる：
    /// <list type="number">
    ///   <item>主な役職（その作品のメインスタッフか、オープニングにクレジットされる役職）。役職マスタの表示順。</item>
    ///   <item>プリキュアの役・妖精の役（いちばん多く演じた役が、プリキュアの台帳にいるか、種別 PRECURE・ALLY のキャラクター）。</item>
    ///   <item>本人の名義で歌った、本線の TV シリーズの各話のオープニング主題歌（「OP 主題歌（2018年『作品』）」）。</item>
    ///   <item>同じくエンディング主題歌（「ED 主題歌（2007年『作品』、2017年『作品』ほか）」）。</item>
    ///   <item>ほかの声の役。</item>
    ///   <item>主でない役職。役職マスタの表示順。</item>
    /// </list>
    /// 1 回きりの仕事（声の役と主でない役職のうち、映画 1 本だけ・1 話だけのもの）は、もっと重い仕事がある人では出さない。
    /// 各役職の作品は担当量（話数。映画や作品単位の関与は 1 本）の多い順に 2 作まで選び、年の順に並べる。主題歌の作品は使われた話数の多い順に 2 作まで。
    /// 声の出演は「キャラ名役（2016年『作品』）」で、いちばん多く演じた役を言う（プリキュアの役は「キュアブラック・美墨なぎさ役」の形。
    /// 題の括弧と同じ役 <paramref name="topVoice"/>）。ほかにも役があれば「…）ほか 3 役」、役は 1 つでほかの作品にも出ていれば
    /// 「…ほか 2 作品）」と、残りの数を添える。
    /// 音楽の区分ごとの曲数・枚数（「作曲：歌 12 曲・劇伴 40 曲」）は、本編のクレジットが無い人と、歌った人（<paramref name="sangAsSelf"/>）で
    /// 各話の主題歌が無い人（映画の主題歌だけを歌った人など）に出す。
    /// どれも無くぷちきゅあだけに関わった人は、ぷちきゅあの役職（<paramref name="petitcureEntries"/>。数には使わない）。
    /// </summary>
    private (string Text, string? HeadRoleCode, string? HeadRoleLabel) BuildPersonMetaDescription(
        string displayName,
        IReadOnlyList<Involvement> involvements,
        IReadOnlyList<InvolvementGroup> involvementGroups,
        IReadOnlyList<PersonMusicSection> musicSections,
        IReadOnlyList<int> aliasIds,
        IReadOnlyList<string> petitcureEntries,
        TopVoice? topVoice,
        bool sangAsSelf,
        IReadOnlyList<PersonSongCard> songCards)
    {
        const int targetMaxChars = 150;
        var roleByCode = _ctx.RoleByCode;

        // 作品 1 行の重み。各話の内訳がある TV の行は話数、映画や作品単位の関与は 1。
        static int RowWeight(InvolvementSeriesRow r) => r.Episodes.Count > 0 ? r.Episodes.Count : 1;
        static IEnumerable<string> Characters(InvolvementSeriesRow r)
            => r.CharacterNames.Split('、', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // 役の数え方。同じキャラクターの別の名前（変身前と変身後など）を 2 役に数えないよう、キャラクター詳細へのリンク先で見分ける。
        // 個別ページを持たないキャラクター（リンク先が作品ごとのまとめのページ）と、リンクの無い名前は、名前で見分ける。
        static IEnumerable<string> CharacterKeys(InvolvementSeriesRow r)
        {
            var names = r.CharacterNames.Split('、', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var links = r.CharacterNamesHtml.Split('、', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (int i = 0; i < names.Length; i++)
            {
                var href = i < links.Length && names.Length == links.Length ? CharacterHrefRegex.Match(links[i]) : System.Text.RegularExpressions.Match.Empty;
                yield return href.Success && !href.Groups[1].Value.Contains("/guests/", StringComparison.Ordinal)
                    ? href.Groups[1].Value
                    : "name:" + names[i];
            }
        }
        int RoleOrder(InvolvementGroup g)
            => roleByCode.TryGetValue(g.RoleCode, out var role) && role.DisplayOrder is ushort o ? o : int.MaxValue;
        static string Work(string year, string title) => year.Length > 0 ? $"{year}年『{title}』" : $"『{title}』";

        var groups = involvementGroups
            .Where(g => !string.IsNullOrWhiteSpace(g.RoleLabel) && g.RoleLabel != "(役職未設定)" && g.Count > 0)
            .OrderBy(RoleOrder)
            .ThenByDescending(g => g.Count)
            .ToList();

        // 項目：重さの段（小さいほど重い）・段の中の並び・1 回きりの仕事か・文・役職（スタッフの役職の項目だけ。題の括弧に使う）。
        var entries = new List<(int Class, int Order, bool OneOff, string Text, string? RoleCode, string? RoleLabel)>();
        foreach (var g in groups)
        {
            var works = g.SeriesRows
                .GroupBy(r => r.SeriesTitle, StringComparer.Ordinal)
                .Select(x => (Title: x.Key, Year: x.First().SeriesStartYearLabel, Weight: x.Sum(RowWeight), Rows: x.ToList()))
                .OrderByDescending(x => x.Weight)
                .ToList();
            if (works.Count == 0) continue;
            // 映画 1 本だけ・1 話だけの仕事か。
            bool once = works.Sum(w => w.Weight) <= 1;
            if (g.HasCharacterColumn)
            {
                // 役は題の括弧と同じ役（topVoice。同じ選び方で引いた同じ役。プリキュアの役は「キュアブラック・美墨なぎさ」の形）。
                // 担当量のいちばん多い作品の行に役名が無くても、選んだ役で言う。選んだ役が無いときだけ、その作品の最初の役名。
                string character = topVoice?.Name ?? works[0].Rows.SelectMany(Characters).FirstOrDefault() ?? "";
                if (character.Length > 0)
                {
                    // 「ほか」だけで済ませず、残りの役の数（役が 1 つなら残りの作品の数）を言う。
                    int otherRoles = g.SeriesRows.SelectMany(CharacterKeys).Distinct(StringComparer.Ordinal).Count() - 1;
                    int otherWorks = works.Count - 1;
                    // 作品は、選んだ役（topVoice）を演じた作品のうち担当量のいちばん多いもの。プリキュアの役を先に選ぶので、
                    // 担当量のいちばん多い作品（works[0]）とは限らない。
                    var roleWork = topVoice is not null && topVoice.SeriesTitle.Length > 0
                        ? works.FirstOrDefault(w => string.Equals(w.Title, topVoice.SeriesTitle, StringComparison.Ordinal))
                        : works[0];
                    if (roleWork.Rows is null) roleWork = works[0];
                    string work = Work(roleWork.Year, roleWork.Title);
                    bool lead = topVoice is { Lead: true };
                    entries.Add((lead ? 2 : 5, 0, once && !lead,
                        otherRoles > 0 ? $"{character}役（{work}）ほか {otherRoles} 役"
                        : otherWorks > 0 ? $"{character}役（{work}ほか {otherWorks} 作品）"
                        : $"{character}役（{work}）", null, null));
                    continue;
                }
            }
            // 1 作品で関わった話が 3 話以下なら、話数を添える（「原画（2026年『名探偵プリキュア！』第12話）」）。
            // 少しだけ関わった方の説明文が作品名だけになり、どの回の方か分からないのを避ける。4 話以上と映画は作品名だけ。
            static string WorkWithEpisodes(string year, string title, List<InvolvementSeriesRow> rows)
            {
                var eps = rows.SelectMany(r => r.Episodes).Select(e => e.SeriesEpNo).Where(n => n > 0).Distinct().OrderBy(n => n).ToList();
                return eps.Count is > 0 and <= 3
                    ? Work(year, title) + string.Join("・", eps.Select(n => $"第{n}話"))
                    : Work(year, title);
            }
            bool principal = OgCareerCardParts.HasPrincipalStaffRole(_ctx,
                involvements.Where(i => !i.IsVoiceCast && string.Equals(i.RoleCode, g.RoleCode, StringComparison.Ordinal)).ToList());
            entries.Add((principal ? 1 : 6, RoleOrder(g), once && !principal,
                $"{g.RoleLabel}（{string.Join("、", works.Take(2).OrderBy(w => w.Year, StringComparer.Ordinal).Select(w => WorkWithEpisodes(w.Year, w.Title, w.Rows)))}{(works.Count > 2 ? "ほか" : "")}）",
                g.RoleCode, g.RoleLabel));
        }

        // 本人の名義で歌った、本線の TV の各話の主題歌。OP を先、ED を後ろ。作品は使われた話数の多い順に 2 作まで選び、年の順に並べる。
        var themes = aliasIds
            .SelectMany(id => _themeVocalsByAlias is not null && _themeVocalsByAlias.TryGetValue(id, out var list) ? list : new List<(int SeriesId, string Kind, int Episodes)>())
            .ToList();
        foreach (var (kind, cls) in new[] { ("OP", 3), ("ED", 4) })
        {
            var works = themes.Where(t => t.Kind == kind && _ctx.SeriesById.ContainsKey(t.SeriesId))
                .GroupBy(t => t.SeriesId)
                .Select(x => (Series: _ctx.SeriesById[x.Key], Episodes: x.Sum(t => t.Episodes)))
                .OrderByDescending(x => x.Episodes).ThenBy(x => x.Series.StartDate)
                .ToList();
            if (works.Count == 0) continue;
            entries.Add((cls, 0, false,
                $"{kind} 主題歌（{string.Join("、", works.Take(2).OrderBy(w => w.Series.StartDate).Select(w => Work(w.Series.StartDate.Year.ToString(), w.Series.Title)))}{(works.Count > 2 ? "ほか" : "")}）", null, null));
        }

        // 音楽の区分。本編のクレジットが無い人と、歌った人で各話の主題歌が無い人に出す。
        // 作詞・作曲・編曲の区分を先に（演奏・レコーディング・音盤製作より数段重い仕事。祥太さん 11-30）、ほかは件数の多い順。
        // 作詞・作曲・編曲の区分の名前は、その人がした役職だけをつなぐ（WritingRoleLabels。「作詞・作曲：歌 3 曲」。
        // 題の括弧「作詞」と頭がそろう）。ほかの区分の名前は MusicSectionLabel（「演奏」「コーラス」など）。
        var writingRoleLabels = WritingRoleLabels(songCards, musicSections);
        if (groups.Count == 0 || (sangAsSelf && themes.Count == 0))
        {
            int order = 0;
            foreach (var s in musicSections
                .Where(s => !string.IsNullOrWhiteSpace(s.Label) && s.SongCount + s.BgmCount + s.DiscCount > 0)
                .OrderBy(s => s.Label == WritingSectionLabel ? 0 : 1)
                .ThenByDescending(s => s.SongCount + s.BgmCount + s.DiscCount))
            {
                var counts = new List<string>();
                if (s.SongCount > 0) counts.Add($"歌 {s.SongCount} 曲");
                if (s.BgmCount > 0) counts.Add($"劇伴 {s.BgmCount} 曲");
                if (s.DiscCount > 0) counts.Add($"CD {s.DiscCount} 枚");
                string label = s.Label == WritingSectionLabel && writingRoleLabels.Count > 0 ? string.Join("・", writingRoleLabels) : MusicSectionLabel(s.Label);
                entries.Add((4, 100 + order++, false, $"{label}：{string.Join("・", counts)}", null, null));
            }
        }

        // もっと重い仕事がある人では、1 回きりの仕事を出さない。
        if (entries.Any(x => !x.OneOff)) entries.RemoveAll(x => x.OneOff);

        var ordered = entries.OrderBy(x => x.Class).ThenBy(x => x.Order).ToList();
        string text = JoinWithin(ordered.Select(x => x.Text), targetMaxChars);
        if (text.Length == 0) text = JoinWithin(petitcureEntries, targetMaxChars);
        // 頭の項目がスタッフの役職なら、その役職（題の括弧にも同じ役職を出す）。
        var head = ordered.FirstOrDefault();
        return (text.Length > 0 ? text : $"{displayName}さん", head.RoleCode, head.RoleLabel);
    }

    /// <summary>
    /// 人物詳細の題（&lt;title&gt;）で、名前の後ろの括弧に入れる「何をした人か」を決める。上から順に当てはめ、最初に当たったものを使う。
    /// 判定は OGP カードと説明文と同じものを使う。括弧の中身は縮めない。ほかにも仕事があっても「ほか」は付けない
    /// （ほかの仕事の数は説明文の「ほか 2 役」などで言う）。
    /// <list type="number">
    ///   <item>主な役職（その作品のメインスタッフか、オープニングにクレジットされる役職。<see cref="OgCareerCardParts.HasPrincipalStaffRole"/>）が
    ///     ある人：説明文の頭と同じ役職（役職の表示の順でいちばん前）。作画の役職（<see cref="AnimatorRoleCodes"/>）は「アニメーター」。</item>
    ///   <item>歌った人（<paramref name="sangAsSelf"/>。本人の名義で歌い、主な役職が無い人。声の出演のある人は、本人の名義が録音に直に
    ///     載っているときだけ）：「歌」。声の出演があり、選んだ役がプリキュアの役・仲間の役（か、映画の個別ページのあるキャラクターの役）なら「〇〇役 / 歌」
    ///     （役と歌は種類の違う仕事なので、半角の「/」で区切る）。</item>
    ///   <item>声の出演の人：説明文と同じ「いちばん多く演じた役」＋「役」。</item>
    ///   <item>主でない役職だけの人：説明文の頭と同じ役職（役職の表示の順でいちばん前。1 回きりの仕事を外した後）。作画の役職は「アニメーター」。</item>
    ///   <item>本編のクレジットが無く、音楽のクレジットだけの人：曲でいちばん多い役職（作詞・作曲・編曲など。カードの透かしと同じ）。
    ///     曲の役職が無ければ、件数のいちばん多い音楽の区分（演奏・レコーディングなど）。</item>
    ///   <item>ぷちきゅあだけの人：ぷちきゅあでの役職。</item>
    ///   <item>どれも無い人：括弧を付けない。</item>
    /// </list>
    /// プリキュアの台帳にいるキャラクターの役は、「変身後の名前・変身前の名前」で言う（「キュアブラック・美墨なぎさ役」）。
    /// </summary>
    /// <summary>
    /// 題の括弧で「アニメーター」と言う作画の役職（手描きの原画・動画・作画監督とその仲間）。デジタル彩色・CG のアニメーター・
    /// 背景レイアウトは入れない（祥太さん 11-30「アニメーターつったろ？」、11-29「デジタル彩色はあのメーターではないだろ」）。
    /// </summary>
    private static readonly HashSet<string> AnimatorRoleCodes = new(StringComparer.Ordinal)
    {
        "KEY_ANIMATION", "SECOND_KEY_ANIMATION", "IN_BETWEEN_ANIMATION", "IN_BETWEEN_CHECK",
        "ANIMATION_DIRECTOR", "CHIEF_ANIMATION_DIRECTOR", "ASSISTANT_ANIMATION_DIRECTOR",
        "EFFECT_ANIMATION_DIRECTOR", "ACTION_ANIMATION_DIRECTOR", "COOKING_ANIMATION_DIRECTOR", "ANIMAL_ANIMATION_DIRECTOR",
        "MAIN_ANIMATOR", "CHIEF_ANIMATOR", "LAYOUT_COOPERATION", "HISTORICAL_PRECURE_KEY_ANIMATION",
        "OPENING_KEY_ANIMATION", "ENDING_KEY_ANIMATION", "SUBTITLE_KEY_ANIMATION", "EYECATCH_KEY_ANIMATION", "OPED_ANIMATION_DIRECTOR",
        "OPANIM_KEY_ANIMATION", "OPANIM_SECOND_KEY_ANIMATION", "OPANIM_DIGITAL_IN_BETWEEN", "OPANIM_IN_BETWEEN_CHECK",
        "OPANIM_ANIMATION_DIRECTOR", "OPANIM_CHIEF_ANIMATION_DIRECTOR",
        "EDANIM_KEY_ANIMATION", "EDANIM_SECOND_KEY_ANIMATION", "EDANIM_IN_BETWEEN_ANIMATION", "EDANIM_IN_BETWEEN_CHECK", "EDANIM_ANIMATION_DIRECTOR",
    };

    private (string Text, int Rule) BuildPersonTitleNote(
        IReadOnlyList<Involvement> involvements,
        TopVoice? voice,
        IReadOnlyList<PersonMusicSection> musicSections,
        bool sangAsSelf,
        IReadOnlyList<string> songRoleLabels,
        IReadOnlyList<string> petitcureEntries,
        string? headRoleCode,
        string? headRoleLabel,
        IReadOnlyList<string> writingRoleLabels)
    {
        // スタッフの役職は、説明文の頭と同じ役職（役職の表示の順でいちばん前。1 回きりの仕事を外した後）。作画の役職は「アニメーター」。
        string StaffLabel()
        {
            if (headRoleCode is not null && AnimatorRoleCodes.Contains(headRoleCode)) return "アニメーター";
            if (!string.IsNullOrEmpty(headRoleLabel)) return headRoleLabel;
            return OgCareerCardParts.ResolveMainRoleLabel(_ctx, involvements);
        }
        var staffRoleCodes = involvements.Where(i => !i.IsVoiceCast && !string.IsNullOrEmpty(i.RoleCode))
            .Select(i => i.RoleCode).Distinct(StringComparer.Ordinal).ToList();

        if (OgCareerCardParts.HasPrincipalStaffRole(_ctx, involvements))
        {
            string label = StaffLabel();
            return label.Length == 0 ? ("", 7) : (label, 1);
        }
        if (sangAsSelf)
            return (voice is { Lead: true } ? $"{voice.Name}役 / 歌" : "歌", 2);
        if (voice is not null)
            return (voice.Name + "役", 3);
        if (staffRoleCodes.Count > 0)
        {
            string label = StaffLabel();
            return label.Length == 0 ? ("", 7) : (label, 4);
        }
        var sections = musicSections
            .Where(x => !string.IsNullOrWhiteSpace(x.Label) && x.SongCount + x.BgmCount + x.DiscCount > 0)
            .OrderByDescending(x => x.SongCount + x.BgmCount + x.DiscCount).ToList();
        // 曲での役職（作詞・作曲・編曲・歌など）のうち、曲のいちばん多いもの（カードの透かしと同じ）。
        if (songRoleLabels.Count > 0)
            return (songRoleLabels[0], 5);
        // 曲の役職が無い人：説明文と同じく作詞・作曲・編曲の区分を先に（劇伴でした役職の名前）、ほかは件数の多い区分。
        if (sections.Any(s => s.Label == WritingSectionLabel) && writingRoleLabels.Count > 0)
            return (writingRoleLabels[0], 5);
        if (sections.Count > 0)
            return (MusicSectionLabel(sections[0].Label), 5);
        if (petitcureEntries.Count > 0)
        {
            // ぷちきゅあの項目は「役職（2025年『ぷちきゅあ…』）」の形。役職の所だけを使う。
            int paren = petitcureEntries[0].IndexOf('（');
            return (paren > 0 ? petitcureEntries[0][..paren] : petitcureEntries[0], 6);
        }
        return ("", 7);
    }

    /// <summary>
    /// 題の括弧と説明文に出す、声の出演のいちばん多く演じた役。<paramref name="Name"/> は役名（プリキュアの台帳にいるキャラクターは
    /// 「変身後の名前・変身前の名前」、それ以外はクレジットの役名）、<paramref name="Featured"/> はプリキュアか個別ページを持つキャラクターか、
    /// <paramref name="Lead"/> はプリキュアの役・妖精の役か（プリキュアの台帳にいるか、種別 PRECURE・ALLY）、<paramref name="OtherRoles"/> はほかに演じた役の数、
    /// <paramref name="SeriesTitle"/> はその役を演じた作品（説明文の「〇〇役（2015年『作品』）」の作品）、
    /// <paramref name="MovieMinor"/> は映画の役で、個別ページの無いキャラクターの役（TV の役と主題歌の歌より軽い）。
    /// </summary>
    private sealed record TopVoice(string Name, bool Featured, bool Lead, int OtherRoles, string SeriesTitle, bool MovieMinor = false);

    /// <summary>
    /// 題の括弧・説明文・カードの透かしに出す役を引く。上から順に比べて選ぶ：
    /// <list type="number">
    ///   <item>プリキュアの役（プリキュアの台帳にいるか、種別 PRECURE）は何より先。プリキュアの役どうしは出た量の多い役。</item>
    ///   <item>名前のある役を 1 つでも持つ人は、名前のある役の中から選ぶ。個別ページのあるキャラクターの役（作品の中の種族・手下の名前を含む）と、
    ///     ふつうの言葉でない役名（<see cref="GenericRoleName"/>）が名前のある役。名前の無い役（「女性」「街の人々」など）しか無い人は、その中から選ぶ。</item>
    ///   <item>点の高い役。点 ＝ 出た量 × 種類の重み。出た量は TV（映画でない作品）の話数と、映画 1 本を TV の 3 話として数えたものの和
    ///     （<see cref="MovieEpisodeEquivalent"/>。同じキャラクターの別の名義も 1 つの役として数える）。重みは仲間 1.6・敵 1.0・とりまく人々 0.8
    ///     （種類の分からない役もここ）・個別ページの無い映画の役 0.3 で、10 倍の整数で掛ける（小数の誤差で同点が崩れないように）。</item>
    ///   <item>点が同じなら、種類の序列（仲間 ＞ 敵 ＞ とりまく人々）→ 候補の並び（担当量の多い作品の、最初にクレジットされた役）。</item>
    /// </list>
    /// 声の出演が無ければ null。
    /// </summary>
    private TopVoice? TopVoiceRole(IReadOnlyList<Involvement> involvements, IReadOnlyList<InvolvementGroup> involvementGroups)
    {
        var g = involvementGroups.FirstOrDefault(x => x.HasCharacterColumn && x.SeriesRows.Count > 0);
        if (g is null) return null;
        static int RowWeight(InvolvementSeriesRow r) => r.Episodes.Count > 0 ? r.Episodes.Count : 1;

        // 声の出演の関与のキャラクターと、そのキャラクターでクレジットされた役名。
        var voiceAliases = involvements
            .Where(i => i.IsVoiceCast && i.CharacterAliasId.HasValue && _ctx.CharacterAliasById.ContainsKey(i.CharacterAliasId.Value))
            .Select(i => (Inv: i, Alias: _ctx.CharacterAliasById[i.CharacterAliasId!.Value]))
            .ToList();
        var characterIds = voiceAliases.Select(x => x.Alias.CharacterId).Distinct().ToList();
        // リンク先の URL → キャラクター。個別ページを持たないキャラクターは作品ごとのまとめのページの URL を共有するので、
        // 1 つの URL に複数のキャラクターが当たることがある。そのときは役名で見分ける。
        // 行のリンク先は「#」より前だけを取っている（CharacterHrefRegex）ので、キャラクターの URL も「#」より前で比べる。
        static string UrlWithoutFragment(string url) { int hash = url.IndexOf('#'); return hash < 0 ? url : url[..hash]; }
        var charactersByUrl = characterIds.GroupBy(id => UrlWithoutFragment(PathUtil.CharacterUrl(id)), StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.ToList(), StringComparer.Ordinal);
        var labelsByCharacter = voiceAliases
            .GroupBy(x => x.Alias.CharacterId)
            .ToDictionary(x => x.Key, x => x.SelectMany(v => new[] { v.Alias.Name, VoiceRoleLabel(v.Inv, v.Alias) }).ToHashSet(StringComparer.Ordinal));
        int ResolveCharacter(string href, string name)
        {
            if (href.Length == 0 || !charactersByUrl.TryGetValue(href, out var ids)) return 0;
            if (ids.Count == 1) return ids[0];
            // 「A / B」の形の役名は、どれかの名前が合えばよい。
            var parts = name.Split(" / ");
            return ids.FirstOrDefault(id => labelsByCharacter.TryGetValue(id, out var labels) && parts.Any(labels.Contains));
        }
        bool IsPrecure(int characterId)
            => characterId != 0 && (_precureTransformNameByCharacter!.ContainsKey(characterId)
                || (_characterKindById!.TryGetValue(characterId, out var kind) && kind == "PRECURE"));
        // 役の重さの序列（小さいほど先）。4 は映画の軽い役（個別ページの無いキャラクターの役）。
        int Rank(int characterId, bool isMovie, bool ownPage)
        {
            string kind = characterId != 0 && _characterKindById!.TryGetValue(characterId, out var k) ? k : "";
            // 映画の役は、個別ページのあるキャラクター（映画の大事なゲストを含む）なら TV の役と同じ序列で比べ、無ければ後ろ。
            if (isMovie && !ownPage) return 4;
            if (IsPrecure(characterId)) return 0;
            // 種類の分からない役（リンクの無い役名、まとめのページを共有して見分けの付かない役）は、とりまく人々と同じに扱う。
            return kind switch { "ALLY" => 1, "VILLAIN" => 2, _ => 3 };
        }

        // 候補の役：作品の担当量の多い順 → 作品の中の行の並び → 行の中の役の並び。
        var candidates = new List<(string Name, string Href, int CharacterId, string SeriesTitle, bool IsMovie)>();
        foreach (var work in g.SeriesRows
            .GroupBy(r => r.SeriesTitle, StringComparer.Ordinal)
            .Select(x => (Title: x.Key, Weight: x.Sum(RowWeight), Rows: x.ToList()))
            .OrderByDescending(x => x.Weight))
        {
            foreach (var row in work.Rows)
            {
                bool isMovie = _seriesIdBySlug!.TryGetValue(row.SeriesSlug, out int rowSeriesId) && _ctx.IsMovieKindSeries(rowSeriesId);
                var names = row.CharacterNames.Split('、', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var links = row.CharacterNamesHtml.Split('、', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                for (int i = 0; i < names.Length; i++)
                {
                    var m = links.Length == names.Length ? CharacterHrefRegex.Match(links[i]) : System.Text.RegularExpressions.Match.Empty;
                    string href = m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value) : "";
                    int characterId = ResolveCharacter(href, names[i]);
                    candidates.Add((names[i], href, characterId, work.Title, isMovie));
                }
            }
        }
        if (candidates.Count == 0) return null;
        static bool OwnPage(string href) => href.Length > 0 && !href.Contains("/guests/", StringComparison.Ordinal);

        // その役で出た量：TV（映画でない作品）の話数 ＋ 映画 1 本を TV の 3 話として数える（MovieEpisodeEquivalent）。
        // 同じキャラクターの別の名義も 1 つの役として数える。見分けの付かない役は 1。
        var amountByCharacter = voiceAliases
            .GroupBy(x => x.Alias.CharacterId)
            .ToDictionary(x => x.Key, x =>
                x.Where(v => !_ctx.IsMovieKindSeries(v.Inv.SeriesId))
                    .Select(v => v.Inv.EpisodeId is int ep ? $"E{ep}" : $"S{v.Inv.SeriesId}").Distinct().Count()
                + MovieEpisodeEquivalent * x.Where(v => _ctx.IsMovieKindSeries(v.Inv.SeriesId)).Select(v => v.Inv.SeriesId).Distinct().Count());
        int Amount(int characterId) => characterId != 0 && amountByCharacter.TryGetValue(characterId, out int n) ? n : 1;
        // 種類の重みを 10 倍した整数（Rank：1 仲間 1.6・2 敵 1.0・3 とりまく人々 0.8・4 個別ページの無い映画の役 0.3）。
        // 小数で掛けると 3 × 0.8 が 2 × 1.2 より僅かに大きくなるような誤差で同点が崩れるので、整数で数える。
        int Weight(int rank) => rank switch { 1 => 16, 2 => 10, 3 => 8, _ => 3 };

        // 役の並べ方：
        //   1. プリキュアの役（プリキュアの台帳にいるか、種別 PRECURE）は何をおいても先（プリキュアの役どうしは出た量の多い役）
        //   2. 名前のある役を 1 つでも持つ人は、名前のある役の中から選ぶ。名前の無い役（「女性」「街の人々」のようなふつうの言葉の役。
        //      GenericRoleName）しか無い人は、その中から選ぶ
        //   3. 点の高い役：点 ＝ 出た量 × 種類の重み（仲間 1.6・敵 1.0・とりまく人々 0.8・個別ページの無い映画の役 0.3）
        //   4. 点が同じなら、種類の序列（仲間 ＞ 敵 ＞ とりまく人々）→ 候補の並び（担当量の多い作品の、最初にクレジットされた役）
        var ranked = candidates.Select((c, i) =>
            {
                int rank = Rank(c.CharacterId, c.IsMovie, OwnPage(c.Href));
                int amount = Amount(c.CharacterId);
                // 名前のある役か：個別ページのあるキャラクターの役（作品の中の種族・手下の名前を含む）か、ふつうの言葉でない役名。
                bool named = OwnPage(c.Href) || !GenericRoleName.IsGeneric(c.Name);
                return (c, i, Rank: rank, Precure: IsPrecure(c.CharacterId), Named: named, Amount: amount, Score: amount * Weight(rank));
            })
            .OrderBy(x => x.Precure ? 0 : 1)
            .ThenBy(x => x.Precure || x.Named ? 0 : 1)
            .ThenByDescending(x => x.Precure ? x.Amount : x.Score)
            .ThenBy(x => x.Rank)
            .ThenBy(x => x.i)
            .First();
        var pick = ranked.c;

        bool ownPage = OwnPage(pick.Href);
        string transformName = "", preTransformName = "";
        if (pick.CharacterId != 0 && _precureTransformNameByCharacter!.TryGetValue(pick.CharacterId, out var t))
            (transformName, preTransformName) = t;
        string pickKind = pick.CharacterId != 0 && _characterKindById!.TryGetValue(pick.CharacterId, out var k) ? k : "";

        string shown = transformName.Length == 0 ? pick.Name
            : preTransformName.Length > 0 ? $"{transformName}・{preTransformName}" : transformName;
        bool isPrecure = IsPrecure(pick.CharacterId);
        bool movieMinor = ranked.Rank >= 4;
        // 説明文で主題歌の歌より先に言う役：プリキュアの役・仲間の役と、映画の個別ページのあるキャラクターの役（映画の大事なゲスト）。
        // 映画の軽い役（個別ページの無い役）は、TV の役と主題歌の歌より後ろ。
        return new TopVoice(shown, isPrecure || ownPage,
            !movieMinor && (isPrecure || pickKind is "PRECURE" or "ALLY" || (pick.IsMovie && ownPage)),
            Math.Max(0, characterIds.Count - 1), pick.SeriesTitle, movieMinor);
    }

    /// <summary>声の役を選ぶときに、映画 1 本を TV の何話分として数えるか。</summary>
    private const int MovieEpisodeEquivalent = 3;

    /// <summary>声の出演の行のキャラクター名のリンク（<see cref="InvolvementSeriesRow.CharacterNamesHtml"/>）から、リンク先を取り出す。</summary>
    private static readonly System.Text.RegularExpressions.Regex CharacterHrefRegex =
        new(@"href=""([^""#]+)", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>項目を「／」でつなぎ、<paramref name="maxChars"/> を越える手前で止める（1 つ目は長くても入れる）。</summary>
    private static string JoinWithin(IEnumerable<string> entries, int maxChars)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var e in entries)
        {
            if (sb.Length > 0 && sb.Length + 1 + e.Length > maxChars) break;
            if (sb.Length > 0) sb.Append('／');
            sb.Append(e);
        }
        return sb.ToString();
    }

    /// <summary>人物の名義群を時系列に並べる（predecessor チェーンを上に辿って root を見つけ、 successor チェーンで下降）。チェーンに含まれなかった alias は末尾に並べる。</summary>
    private static IReadOnlyList<PersonAliasView> OrderAliasesChronologically(IReadOnlyList<PersonAlias> aliases)
    {
        if (aliases.Count == 0) return Array.Empty<PersonAliasView>();

        var byId = aliases.ToDictionary(a => a.AliasId);
        var visited = new HashSet<int>();
        var ordered = new List<PersonAlias>();

        // predecessor を持たない alias（チェーンの先頭候補）から開始。複数あればそれぞれの鎖を順に。
        foreach (var head in aliases.Where(a => a.PredecessorAliasId is null
            || !byId.ContainsKey(a.PredecessorAliasId!.Value)))
        {
            var cur = head;
            while (cur is not null && visited.Add(cur.AliasId))
            {
                ordered.Add(cur);
                if (cur.SuccessorAliasId is int nextId && byId.TryGetValue(nextId, out var next)) cur = next;
                else cur = null;
            }
        }

        // 上で訪問できなかった alias（チェーン構造異常時の取りこぼし）を末尾に追加。
        foreach (var a in aliases)
        {
            if (visited.Add(a.AliasId)) ordered.Add(a);
        }

        return ordered.Select(a => new PersonAliasView
        {
            AliasId = a.AliasId,
            Name = a.DisplayTextOverride ?? a.Name,
            NameKana = a.NameKana ?? "",
            NameEn = a.NameEn ?? "",
            ValidFrom = JpDateFormat.NullableDate(a.ValidFrom),
            ValidTo = JpDateFormat.NullableDate(a.ValidTo),
        }).ToList();
    }

    /// <summary>
    /// 人物詳細の表示用の役職の欄に、ぷちきゅあの行を混ぜる。名義ごとの節に分けて出す人物は、その名義の節に混ぜる
    /// （節が無い名義は、その名義の節を後ろに足す）。渡された欄・節は書き換えない。ぷちきゅあの行が無ければそのまま返す。
    /// </summary>
    private (IReadOnlyList<InvolvementGroup> Groups, IReadOnlyList<AliasInvolvementSection> Sections) MergePetitcure(
        IReadOnlyList<int> aliasIds,
        IReadOnlyDictionary<int, PersonAlias> aliasById,
        IReadOnlyList<InvolvementGroup> groups,
        IReadOnlyList<AliasInvolvementSection> sections)
    {
        var rowsByAlias = aliasIds
            .Where(_ctx.Petitcure.StaffByPersonAlias.ContainsKey)
            .Select(id => (AliasId: id, Rows: _ctx.Petitcure.StaffByPersonAlias[id]))
            .ToList();
        if (rowsByAlias.Count == 0) return (groups, sections);

        var mergedGroups = PetitcureSectionBuilder.MergeIntoGroups(_ctx, groups, rowsByAlias.SelectMany(x => x.Rows));
        if (sections.Count == 0) return (mergedGroups, sections);

        var mergedSections = sections.ToList();
        foreach (var (aliasId, rows) in rowsByAlias)
        {
            string aliasName = aliasById.TryGetValue(aliasId, out var a) ? (a.DisplayTextOverride ?? a.Name) : "";
            int index = mergedSections.FindIndex(x => string.Equals(x.AliasName, aliasName, StringComparison.Ordinal));
            var section = index < 0
                ? new AliasInvolvementSection { AliasName = aliasName }
                : new AliasInvolvementSection
                {
                    AliasName = mergedSections[index].AliasName,
                    Groups = mergedSections[index].Groups,
                    EpisodeCount = mergedSections[index].EpisodeCount,
                    MovieCount = mergedSections[index].MovieCount,
                    OtonaEpisodeCount = mergedSections[index].OtonaEpisodeCount,
                };
            section.Groups = PetitcureSectionBuilder.MergeIntoGroups(_ctx, section.Groups, rows);
            if (index < 0) mergedSections.Add(section); else mergedSections[index] = section;
        }
        return (mergedGroups, mergedSections);
    }

    /// <summary>
    /// 人物に紐付く alias_id 群から関与情報を集約し、役職別 → シリーズ単位の話数圧縮表記に編成する。
    /// 役職別 → シリーズ単位 1 行 + 話数を「#1〜4, 8」のように圧縮表示する。
    /// 全話担当のときは話数表記を省略し、代わりに「(全話)」マークを付ける。
    /// 声優役（CHARACTER_VOICE）のときは演じたキャラ名（シリーズ内全話分の連名）も併記する。
    /// シリーズ全体スコープ（episode_id NULL）の関与は別行として「（シリーズ全体）」で残す。
    /// シリーズ行の共通骨格（映画系判定・話数集合・全話判定・圧縮表記・行構築）は
    /// <see cref="InvolvementRowBuilder"/>（CompaniesGenerator と共用）に集約し、本メソッドは
    /// 役職グループ編成と人物詳細固有の付加情報（<see cref="ResolveSeriesRowExtras"/>）を担う。
    /// </summary>
    private IReadOnlyList<InvolvementGroup> BuildPersonInvolvementGroups(IReadOnlyList<int> aliasIds, Func<Involvement, bool> include)
    {
        var all = aliasIds
            .Where(_index.ByPersonAlias.ContainsKey)
            .SelectMany(id => _index.ByPersonAlias[id])
            .Where(include)
            .ToList();
        if (all.Count == 0) return Array.Empty<InvolvementGroup>();

        // 役職グループの並びは「その役職で当該人物が最初にクレジットされた位置」（初参加）昇順。
        // キーは (シリーズ放送開始日のシリアル値, series_id, シリーズ内話数, クレジット階層位置) の辞書順で、
        // CreatorsGenerator.FirstCreditAccumulator と同じ合成基準（roles.display_order には依存しない）。
        // 同じ日の映画と併映の短編は series_id の順（本編が先）。
        // シリーズ全体スコープ（episode_id=null）の関与は話数 0 として当該シリーズ内で最優先に扱う。
        (long StartDay, int SeriesId, int EpNo, long Pos) EarliestCreditKey(IEnumerable<Involvement> invs)
        {
            var best = (StartDay: long.MaxValue, SeriesId: int.MaxValue, EpNo: int.MaxValue, Pos: long.MaxValue);
            foreach (var inv in invs)
            {
                long day = _ctx.SeriesStartDate(inv.SeriesId).DayNumber;
                int epNo = inv.EpisodeId is int eid
                    ? (_ctx.LookupEpisode(inv.SeriesId, eid)?.SeriesEpNo ?? int.MaxValue)
                    : 0;
                var cand = (StartDay: day, inv.SeriesId, EpNo: epNo, Pos: inv.CreditPos);
                if (cand.CompareTo(best) < 0) best = cand;
            }
            return best;
        }

        // グループ分けキーは「カテゴリプレフィックスコード × 役職コード」の複合。
        static string CategoryPrefixOf(Involvement inv)
        {
            if (string.Equals(inv.EntryKind, "SONG_CREDIT", StringComparison.Ordinal)
                || string.Equals(inv.EntryKind, "RECORDING_SINGER", StringComparison.Ordinal))
            {
                return string.IsNullOrEmpty(inv.ThemeKind) ? "" : inv.ThemeKind!;
            }
            if (string.Equals(inv.EntryKind, "BGM_CUE_CREDIT", StringComparison.Ordinal))
            {
                return "BGM";
            }
            return "";
        }

        // カテゴリプレフィックスの表示順：プレフィックス無し → OP → ED → INSERT → BGM。
        // song_music_classes.display_order を踏襲し、BGM はマスタ外なので末尾固定。
        int CategoryOrder(string prefix)
        {
            if (string.IsNullOrEmpty(prefix)) return 0;
            if (string.Equals(prefix, "BGM", StringComparison.Ordinal)) return 99;
            if (_songMusicClassMap is not null && _songMusicClassMap.TryGetValue(prefix, out var m))
            {
                return m.DisplayOrder is byte d ? d : 100;
            }
            return 100;
        }

        // 役職ラベルに付与するカテゴリプレフィックスの日本語表現。
        //   - "OP"/"ED"/"INSERT" → song_music_classes.name_ja（オープニング主題歌／エンディング主題歌／挿入歌）
        //   - "BGM" → "劇伴"（マスタ外なのでハードコード）
        //   - 空文字 → 空文字
        // マスタ未登録の不明コードはコード値そのままで暫定表示し、データ不整合を視覚的に検知できるようにする。
        string CategoryPrefixLabel(string prefix)
        {
            if (string.IsNullOrEmpty(prefix)) return "";
            if (string.Equals(prefix, "BGM", StringComparison.Ordinal)) return "劇伴";
            if (_songMusicClassMap is not null && _songMusicClassMap.TryGetValue(prefix, out var m)
                && !string.IsNullOrEmpty(m.NameJa))
            {
                return m.NameJa;
            }
            return prefix;
        }

        var groups = new List<InvolvementGroup>();
        foreach (var roleGroup in all
            .GroupBy(i => (Prefix: CategoryPrefixOf(i), Role: i.RoleCode))
            .OrderBy(g => CategoryOrder(g.Key.Prefix))
            .ThenBy(g => EarliestCreditKey(g)))
        {
            string categoryPrefix = roleGroup.Key.Prefix;
            string roleCode = roleGroup.Key.Role;
            string baseRoleLabel = string.IsNullOrEmpty(roleCode) ? "(役職未設定)"
                : (_roleMap!.TryGetValue(roleCode, out var r) ? (r.NameJa ?? roleCode) : roleCode);
            // カテゴリプレフィックスがある場合は「オープニング主題歌 作曲」のように半角スペース区切りで連結。
            string prefixLabel = CategoryPrefixLabel(categoryPrefix);
            string roleLabel = string.IsNullOrEmpty(prefixLabel)
                ? baseRoleLabel
                : $"{prefixLabel} {baseRoleLabel}";

            // 役職グループ内をさらにシリーズ単位で集約。共通骨格（映画系判定 → 話数集合の収集 →
            // 全話判定 → 話数圧縮表記 → シリーズ全体スコープ行 → 行構築）は InvolvementRowBuilder に
            // 集約し、人物詳細固有の付加情報（演じたキャラ名・所属屋号ラベル）はフックで差し込む。
            var (seriesRows, episodeCountTotal, movieCountTotal, otonaEpisodeCountTotal) =
                InvolvementRowBuilder.BuildSeriesRows(_ctx, roleGroup, ResolveSeriesRowExtras);

            if (seriesRows.Count == 0) continue;

            // 役職別グループ見出しに付けるリンク先。役職詳細ページが実在する役職だけリンクする：
            // ・THEME_SONG 形式（OP/ED 主題歌・挿入歌のブロック見出し役職）は /creators/roles/ 配下に
            //   ページが生成されないためリンクなし（404 リンクを出さない）
            // ・VOICE_CAST 形式は声の出演一覧（/creators/voice-cast/）へ
            // ・役職コードが空（マスタ未登録）はリンクなし
            string roleUrl = "";
            if (!string.IsNullOrEmpty(roleCode))
            {
                string formatKind = _roleMap!.TryGetValue(roleCode, out var roleDef)
                    ? (roleDef.RoleFormatKind ?? "")
                    : "";
                roleUrl = formatKind switch
                {
                    "THEME_SONG" => "",
                    "VOICE_CAST" => PathUtil.CreatorsVoiceCastUrl(),
                    // 役職詳細ページを持たない役職（単発のイベント映像・スピンオフだけで使う役職）はリンクなし。
                    _ => PathUtil.HasRolePage(roleCode) ? PathUtil.CreatorsRoleUrl(roleCode) : ""
                };
                // 劇伴の作曲・編曲はリンクしない（作曲・編曲の役職詳細は楽曲の作家の一覧のため）。
                if (string.Equals(categoryPrefix, "BGM", StringComparison.Ordinal)) roleUrl = "";
            }
            // 声の出演で複数のキャラ（役）を演じている場合は、役を大くくりにしたサブセクションを組み立てる。
            // テンプレはこちらを優先描画し、各役の配下にシリーズと話数を出す（シリーズや映画をまたぐ役も
            // 1 つのくくりに通算される）。役が 1 つだけなら従来どおりシリーズ行に「— キャラ名」を併記する。
            var characterSections = BuildVoiceCharacterSections(roleGroup);
            // その役職を初めて担当（声の出演は出演）した回。見出しの下に「初担当 『作品』第N話（放送日）」の 1 行で添える。
            // 収録範囲より後の関与しか無い役職は求まらないので出さない。
            var firstCredit = FirstAppearanceResolver.Resolve(_ctx, roleGroup);
            bool isVoiceCast = _roleMap!.TryGetValue(roleCode, out var firstRoleDef)
                               && string.Equals(firstRoleDef.RoleFormatKind, "VOICE_CAST", StringComparison.Ordinal);

            groups.Add(new InvolvementGroup
            {
                RoleCode = roleCode,
                RoleLabel = roleLabel,
                RoleUrl = roleUrl,
                SeriesRows = seriesRows,
                CharacterSections = characterSections,
                FirstCreditHtml = firstCredit?.ToHtml() ?? "",
                FirstCreditLabel = isVoiceCast ? "初出演" : "初担当",
                EpisodeCount = episodeCountTotal,
                MovieCount = movieCountTotal,
                OtonaEpisodeCount = otonaEpisodeCountTotal,
                HasCharacterColumn = seriesRows.Any(r => !string.IsNullOrEmpty(r.CharacterNames))
            });
        }
        return groups;
    }

    /// <summary>
    /// クレジット履歴を「名義」単位のセクション（初登場順）に分けて組み立てる。
    /// クレジットのある名義が 2 つ以上あるとき、または 1 つだけでもその名義が見出しの名前（<paramref name="displayName"/>）と
    /// 違うときに非空リストを返す。それ以外は空リスト（呼び出し側が
    /// <see cref="BuildPersonInvolvementGroups"/> の全名義横断フラット表示にフォールバックする前提）。
    /// 各セクションの役職別グループは、当該名義 1 件だけを渡した <see cref="BuildPersonInvolvementGroups"/> の
    /// 再利用で組み立てる（声の出演の役（キャラ）大くくりサブセクションも自動的に引き継がれる）。
    /// 並びは <see cref="CompaniesGenerator"/> の屋号別セクションと同じ「最早クレジット位置」昇順。
    /// </summary>
    private IReadOnlyList<AliasInvolvementSection> BuildPersonAliasInvolvementSections(
        IReadOnlyList<int> aliasIds,
        IReadOnlyDictionary<int, PersonAlias> aliasById,
        string displayName)
    {
        var candidates = aliasIds.Where(id => _index.ByPersonAlias.ContainsKey(id) && _index.ByPersonAlias[id].Any(IsMainInvolvement)).ToList();
        if (candidates.Count == 0) return Array.Empty<AliasInvolvementSection>();
        if (candidates.Count == 1
            && (!aliasById.TryGetValue(candidates[0], out var onlyAlias)
                || string.Equals(onlyAlias.Name, displayName, StringComparison.Ordinal)))
            return Array.Empty<AliasInvolvementSection>();

        var sections = new List<(DateTime FirstAt, AliasInvolvementSection Section)>();
        foreach (var aliasId in candidates)
        {
            var groups = BuildPersonInvolvementGroups(new[] { aliasId }, IsMainInvolvement);
            if (groups.Count == 0) continue;

            DateTime firstAt = DateTime.MaxValue;
            foreach (var inv in _index.ByPersonAlias[aliasId].Where(IsMainInvolvement))
            {
                DateTime at = inv.EpisodeId is int eid && _ctx.LookupEpisode(inv.SeriesId, eid) is { } ep
                    ? ep.OnAirAt
                    : _ctx.SeriesStartDate(inv.SeriesId).ToDateTime(TimeOnly.MinValue);
                if (at < firstAt) firstAt = at;
            }

            string aliasName = aliasById.TryGetValue(aliasId, out var a) ? (a.DisplayTextOverride ?? a.Name) : "";
            if (string.IsNullOrEmpty(aliasName)) continue;

            // 名義見出しの合計バッジも role 別 EpisodeCount の単純合算ではなく distinct 集計にする。
            var (_, aliasEpisodeCount, aliasMovieCount, aliasOtonaEpisodeCount) = InvolvementRowBuilder.BuildSeriesRows(_ctx, _index.ByPersonAlias[aliasId].Where(IsMainInvolvement).ToList());

            sections.Add((firstAt, new AliasInvolvementSection
            {
                AliasName = aliasName,
                Groups = groups,
                EpisodeCount = aliasEpisodeCount,
                MovieCount = aliasMovieCount,
                OtonaEpisodeCount = aliasOtonaEpisodeCount
            }));
        }
        // 名義が 1 つだけのときも、入口の判定（見出しの名前と違う）を通っていればセクションを出す。
        return sections.Count > 0
            ? sections.OrderBy(s => s.FirstAt).Select(s => s.Section).ToList()
            : Array.Empty<AliasInvolvementSection>();
    }

    /// <summary>
    /// 人物詳細のシリーズ単位行に併記する付加情報（演じたキャラ名・所属屋号ラベル）を、
    /// 当該シリーズの関与群からスコープ別（シリーズ全体 / エピソード単位）に収集して解決する。
    /// <see cref="InvolvementRowBuilder.BuildSeriesRows"/> のフックとして役職×シリーズごとに呼ばれる。
    /// </summary>
    private InvolvementSeriesRowExtras ResolveSeriesRowExtras(IEnumerable<Involvement> invs)
    {
        // 演じたキャラは character_id 単位で初出順に集める（同名の別キャラも取りこぼさず、それぞれの詳細へリンクする）。
        // 表示名は最初に出てきた名義（character_aliases.name）。
        var seriesScopeCharacters = new List<(int CharacterId, string Name)>();
        var perEpisodeCharacters = new List<(int CharacterId, string Name)>();
        // 所属屋号 ID の集合をシリーズスコープ別・エピソード単位別に分けて収集。
        // 同一シリーズ内で複数の屋号で所属クレジットされる例（移籍など）があるため、
        // HashSet で重複排除し、後で名前解決して列挙する。
        // OrderedSet 相当の挙動が欲しいので「初出順を保つために」List + Contains で管理する。
        var seriesScopeAffiliationIds = new List<int>();
        var perEpisodeAffiliationIds = new List<int>();

        // 演じたキャラの役名は、クレジットされた順（話数 → 同じ回なら索引の並び＝クレジットの並び）に集める。
        var voiceInvs = invs
            .Select((inv, i) => (inv, i, ep: inv.EpisodeId is int e && _ctx.LookupEpisode(inv.SeriesId, e) is { } x ? x.SeriesEpNo : 0))
            .OrderBy(t => t.ep).ThenBy(t => t.i).Select(t => t.inv).ToList();
        foreach (var inv in voiceInvs)
        {
            if (inv.IsVoiceCast && inv.CharacterAliasId.HasValue)
                AddCharacter(inv.EpisodeId is int ? perEpisodeCharacters : seriesScopeCharacters, inv);
        }

        foreach (var inv in invs)
        {
            if (inv.EpisodeId is int)
            {
                // 所属屋号 ID を初出順で記録（人物詳細での所属併記用）。
                if (inv.AffiliationCompanyAliasId is int affId
                    && !perEpisodeAffiliationIds.Contains(affId))
                {
                    perEpisodeAffiliationIds.Add(affId);
                }
            }
            else
            {
                if (inv.AffiliationCompanyAliasId is int affIdS
                    && !seriesScopeAffiliationIds.Contains(affIdS))
                {
                    seriesScopeAffiliationIds.Add(affIdS);
                }
            }
        }

        // 所属屋号 ID 集合を表示名（テンプレ用ラベル）に解決する。
        // 屋号名は company_aliases.name 由来（display_text_override は使わない、当該人物の所属としての
        // 自然な屋号名を出すため）。複数屋号がある場合は「、」で連結。
        // 1 件も無いシリーズ行では空文字を返す（テンプレ側で「(屋号名)」全体を非表示にする）。
        string ResolveAffLabel(IReadOnlyList<int> ids)
        {
            if (ids.Count == 0) return "";
            var names = new List<string>(ids.Count);
            foreach (var id in ids)
            {
                var name = GetCompanyAliasName(id);
                if (!string.IsNullOrEmpty(name)) names.Add(name!);
            }
            return string.Join("、", names);
        }

        return new InvolvementSeriesRowExtras(
            SeriesScopeCharacterNames: string.Join("、", seriesScopeCharacters.Select(c => c.Name)),
            PerEpisodeCharacterNames: string.Join("、", perEpisodeCharacters.Select(c => c.Name)),
            SeriesScopeAffiliationsLabel: ResolveAffLabel(seriesScopeAffiliationIds),
            PerEpisodeAffiliationsLabel: ResolveAffLabel(perEpisodeAffiliationIds),
            SeriesScopeCharacterNamesHtml: CharacterLinksHtml(seriesScopeCharacters),
            PerEpisodeCharacterNamesHtml: CharacterLinksHtml(perEpisodeCharacters));

        // character_alias_id からキャラを引き、未登場の character_id なら初出順で追加する。
        // 同じキャラに別の役名でクレジットされていれば、その役名をクレジットされた順に「 / 」でつなぐ
        // （役ごとの見出しと同じ決まり。例「？？？ / ガオウ / スバル」「和実ゆい / キュアプレシャス」）。
        // 役名は VoiceRoleLabel（画面の役名があればそれ、無ければ名義）。
        void AddCharacter(List<(int CharacterId, string Name)> list, Involvement inv)
        {
            if (!_ctx.CharacterAliasById.TryGetValue(inv.CharacterAliasId!.Value, out var ca)) return;
            if (string.IsNullOrEmpty(ca.Name)) return;
            var name = VoiceRoleLabel(inv, ca);
            int i = list.FindIndex(c => c.CharacterId == ca.CharacterId);
            if (i < 0) { list.Add((ca.CharacterId, name)); return; }
            if (list[i].Name.Split(" / ").Contains(name)) return;
            list[i] = (ca.CharacterId, list[i].Name + " / " + name);
        }

        // キャラ名をキャラクター詳細（単発キャラはゲストキャラクターページの該当話）へのリンクにして「、」で連結する。
        static string CharacterLinksHtml(List<(int CharacterId, string Name)> list)
            => string.Join("、", list.Select(c =>
                $"<a href=\"{PathUtil.CharacterUrl(c.CharacterId)}\">{HtmlUtil.Escape(c.Name)}</a>"));
    }

    /// <summary>
    /// 声の出演のクレジットの役名。画面の役名（character_display_text）が名義と違えばそれを
    /// （正体を伏せた「？？？」、名乗りの見分けを付けた「ガオウ（狼）」など）、同じなら名義の名前を返す。
    /// 画面の役名の改行と、空白だけの違いは同じ役名として扱う。名義は苗字の無いものをフルネームの名義に置き換える（CharacterAliasNames）。
    /// </summary>
    private string VoiceRoleLabel(Involvement inv, CharacterAlias ca)
    {
        string aliasLabel = _ctx.CharacterAliasNames.DisplayName(ca);
        if (string.IsNullOrEmpty(inv.CharacterDisplayText)) return aliasLabel;
        string flat = inv.CharacterDisplayText.Replace("\r", "").Replace("\n", "");
        static string NoSpace(string t) => t.Replace(" ", "").Replace("　", "");
        return NoSpace(flat) == NoSpace(ca.Name) || NoSpace(flat) == NoSpace(aliasLabel) ? aliasLabel : flat;
    }

    /// <summary>
    /// 声の出演グループを「役（キャラクター）」単位のサブセクションに分ける。
    /// 対象は CharacterVoice 関与が複数キャラに跨る場合のみで、1 キャラ以下なら空リストを返す
    /// （テンプレは空のとき従来のシリーズ行表示にフォールバックする）。
    /// セクションの並びは役の初登場（シリーズ開始日 → 最早話数）順。各セクション内はシリーズ行
    /// （放送開始日順、話数の圧縮表記つき）。
    /// 見出しの役名は、その声優がそのキャラクターでクレジットされた役名（<see cref="VoiceRoleLabel"/>）をすべて、初めてクレジットされた順
    /// （シリーズ開始日 → 話数 → 同じ回なら索引の並び）に「 / 」でつないだもの（例：「謎の声 / クレッシェンドトーン」
    /// 「和実ゆい / キュアプレシャス」）。名義は苗字の無いものをフルネームの名義に置き換えて（CharacterAliasNames）から重なりを除く。
    /// </summary>
    private IReadOnlyList<CharacterRoleSection> BuildVoiceCharacterSections(IEnumerable<Involvement> roleGroup)
    {
        // キャラ ID → (役名ごとの初出キー, 表示順キー, シリーズ ID → 話数集合 / シリーズ全体スコープ有無)
        var byChar = new Dictionary<int, (Dictionary<string, (long Key, int Order)> Labels, long FirstKey, Dictionary<int, (HashSet<int> EpNos, bool SeriesScope)> Series)>();
        int order = 0;

        foreach (var inv in roleGroup)
        {
            order++;
            if (!inv.IsVoiceCast) continue;
            if (inv.CharacterAliasId is not int caId) continue;
            if (!_ctx.CharacterAliasById.TryGetValue(caId, out var ca)) continue;
            int charId = ca.CharacterId;

            // 初登場キー：シリーズ開始日（日数）×100000 + 話数（シリーズ全体スコープは末尾送り）。
            int epNo = 0;
            if (inv.EpisodeId is int eid && _ctx.LookupEpisode(inv.SeriesId, eid) is { } ep) epNo = ep.SeriesEpNo;
            long key = (long)_ctx.SeriesStartDate(inv.SeriesId).DayNumber * 100000
                       + (epNo == 0 ? 99999 : epNo);

            if (!byChar.TryGetValue(charId, out var acc))
            {
                acc = (new Dictionary<string, (long, int)>(StringComparer.Ordinal), key, new Dictionary<int, (HashSet<int>, bool)>());
                byChar[charId] = acc;
            }
            // 役名ごとに、いちばん早くクレジットされた位置を覚える。
            string label = VoiceRoleLabel(inv, ca);
            if (!acc.Labels.TryGetValue(label, out var first) || (key, order).CompareTo((first.Key, first.Order)) < 0)
            {
                acc.Labels[label] = (key, order);
            }
            if (key < acc.FirstKey)
            {
                acc = (acc.Labels, key, acc.Series);
                byChar[charId] = acc;
            }
            if (!acc.Series.TryGetValue(inv.SeriesId, out var s))
            {
                s = (new HashSet<int>(), false);
            }
            if (epNo > 0) s.EpNos.Add(epNo);
            else s.SeriesScope = true;
            acc.Series[inv.SeriesId] = s;
        }

        if (byChar.Count <= 1) return Array.Empty<CharacterRoleSection>();

        var sections = new List<CharacterRoleSection>();
        foreach (var kv in byChar.OrderBy(kv => kv.Value.FirstKey))
        {
            var rows = new List<InvolvementSeriesRow>();
            foreach (var sk in kv.Value.Series.OrderBy(s => _ctx.SeriesStartDate(s.Key)))
            {
                if (!_ctx.SeriesById.TryGetValue(sk.Key, out var series)) continue;
                var allSeriesEpNos = _ctx.EpisodesBySeries.TryGetValue(sk.Key, out var allEps)
                    ? allEps.Select(e => e.SeriesEpNo).ToList()
                    : new List<int>();
                bool isAll = sk.Value.EpNos.Count > 0 && allSeriesEpNos.Count > 0
                             && sk.Value.EpNos.SetEquals(allSeriesEpNos);
                string rangeLabel = sk.Value.EpNos.Count == 0
                    ? ""
                    : (isAll ? "" : EpisodeRangeCompressor.Compress(sk.Value.EpNos));
                rows.Add(new InvolvementSeriesRow
                {
                    SeriesSlug = series.Slug,
                    SeriesTitle = series.Title,
                    SeriesStartYearLabel = series.StartDate.Year.ToString(),
                    RangeLabel = rangeLabel,
                    IsAllEpisodes = isAll,
                    CharacterNames = "",
                    AffiliationsLabel = ""
                });
            }
            if (rows.Count == 0) continue;

            sections.Add(new CharacterRoleSection
            {
                CharacterLabel = string.Join(" / ", kv.Value.Labels
                    .OrderBy(l => l.Value.Key).ThenBy(l => l.Value.Order)
                    .Select(l => l.Key)),
                CharacterUrl = PathUtil.CharacterUrl(kv.Key),
                SeriesRows = rows
            });
        }
        return sections;
    }

    /// <summary>誕生日表記を組み立てる。 BirthYearVisibility=PUBLIC かつ BirthYear ありなら「YYYY年M月D日」、 非公開もしくは未設定なら年抜きの「M月D日」。 BirthMonth / BirthDay の片方でも未設定なら空文字を返す（誕生日行を出さない）。</summary>
    private static string FormatBirthday(Person p)
    {
        if (p.BirthMonth is not byte m || p.BirthDay is not byte d) return "";
        if (p.BirthYear is ushort y
            && string.Equals(p.BirthYearVisibility, "PUBLIC", StringComparison.Ordinal))
        {
            return $"{y}年{m}月{d}日";
        }
        return $"{m}月{d}日";
    }

    /// <summary>
    /// 没年月日表記を組み立てる。分かっている所までを「YYYY年M月D日」「YYYY年M月」「YYYY年」で返す。
    /// 没年が無い（存命・不明）なら空文字を返す（没年月日の行を出さない）。
    /// </summary>
    private static string FormatDeathDate(Person p)
    {
        if (p.DeathYear is not ushort y) return "";
        if (p.DeathMonth is not byte m) return $"{y}年";
        if (p.DeathDay is not byte d) return $"{y}年{m}月";
        return $"{y}年{m}月{d}日";
    }

    /// <summary>
    /// 構造化エントリ（song_credits / song_recording_singers）に紐付いた当該人物の担当楽曲をカード行群に集約する。
    /// 1 カード = 1 曲。同じ曲で複数役職（作詞 + 作曲 等）を持つ場合は同カード内に役職バッジを並べる。
    /// 出典シリーズ・タイトルは、その人が歌った曲は「歌った録音」から、作詞作曲編曲だけの曲は当該曲の
    /// 最古 recording から解決する。並びは「シリーズ開始年昇順 → 曲タイトル昇順」。
    /// 共通中間処理（song_id 単位の集約 → 歌った録音・出典・種別・役職バッジの解決）は
    /// <see cref="SongCardBuilder"/>（CharactersGenerator と共用）に集約し、本メソッドは
    /// 人物詳細用 DTO への射影と最終ソートだけを行う。
    /// </summary>
    private IReadOnlyList<PersonSongCard> BuildPersonSongCards(IReadOnlyList<int> aliasIds)
    {
        if (aliasIds.Count == 0 || _songRolesByAlias is null) return Array.Empty<PersonSongCard>();

        // 共通中間処理。歌唱が無く作詞作曲編曲だけの曲の出典解決用に、曲の代表録音索引
        // （_recordingsBySong）をフォールバックとして渡す（人物詳細のみの経路。
        // キャラ詳細は「歌った録音」だけで完結するため渡さない）。
        var cores = SongCardBuilder.BuildCores(
            _ctx, aliasIds, _songRolesByAlias, _sungRecordingByAlias, _recordingsBySong, _roleMap!);
        if (cores.Count == 0) return Array.Empty<PersonSongCard>();

        // 共通中間表現から人物詳細用 DTO へ射影。役職バッジは役職統計ページ
        // （/creators/roles/{code}/。歌唱系は歌唱ページ）への URL 付きバッジ（RoleBadgeView）に変換する。
        // 役職の詳細ページが無い役職は URL を空にして、札を文字だけで出す（PathUtil.SongCardRoleBadgeUrl）。
        var cards = new List<PersonSongCard>(cores.Count);
        foreach (var core in cores)
        {
            cards.Add(new PersonSongCard
            {
                SongId = core.SongId,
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
                    .Select(b => new RoleBadgeView
                    {
                        Code = b.Code,
                        Label = b.Label,
                        Url = PathUtil.SongCardRoleBadgeUrl(b.Code),
                        DisplayOrder = b.DisplayOrder
                    })
                    .ToList()
            });
        }

        // ソート：録音（recording）を共通軸にしたカタログ登場順（代表録音の recording_id 昇順）。
        // 歌は歌った録音の位置、作詞作曲は曲の初出録音の位置で並ぶ。同値は song_id で安定化。
        return cards
            .OrderBy(c => c.SortRecordingId)
            .ThenBy(c => c.SongId)
            .ToList();
    }


    /// <summary>
    /// 本編クレジットの関与か。主題歌・挿入歌経由の作家・歌唱（SONG_CREDIT / RECORDING_SINGER）と
    /// 劇伴の作曲・編曲（BGM_CUE_CREDIT）は音楽クレジットの欄で扱うので、本編クレジットの欄には出さない。
    /// 本編のクレジット階層に載る「音楽」などの役職は本編側に残る。
    /// </summary>
    private static bool IsMainInvolvement(Involvement inv)
        => inv.IsMainCredit;

    /// <summary>
    /// 「音楽クレジット」セクションを、区分（作詞・作曲・編曲 → 歌唱 → コーラスのみ → 演奏等 → レコーディング → 音盤製作）の見出しと、
    /// その中の関わった先（歌 → 劇伴 → 音盤）の枠に分けて組み立てる。本編クレジットの「役職 → シリーズの枠」と同じ見た目にし、
    /// 区分の見出しには件数の札（🎵 曲 / 🎼 劇伴 / 💿 盤）を、枠は既定で閉じて件数を添える。
    /// <list type="bullet">
    ///   <item><description>曲のカード（song_credits / song_recording_singers）は、担当した役職の区分ごとに振り分ける
    ///     （作詞と歌の両方を担当した曲は、それぞれの区分に役職を分けて出る）。</description></item>
    ///   <item><description>劇伴の作曲・編曲（bgm_cue_credits）は「作詞・作曲・編曲」に、シリーズごとの使用話数つきで出す。</description></item>
    ///   <item><description>劇伴の中で使われた曲（著作物）の作家（musical_work_credits）は「作詞・作曲・編曲」の劇伴の枠に、曲ごとの 1 行で出す。</description></item>
    ///   <item><description>劇伴の歌い手（bgm_cue_singers。スキャットなど）は「歌唱」（コーラスだけなら「コーラスのみ」）の劇伴の枠に、シリーズごとの 1 行で出す。</description></item>
    ///   <item><description>音盤の音楽クレジット（music_credits）は、紐付け先（曲・録音・劇伴セッション・商品）ごとに 1 行で出す。</description></item>
    /// </list>
    /// 何も無い区分は出さない。
    /// </summary>
    /// <summary>「歌」の数を数えるキー（録音 1 つ = 1 曲）。</summary>
    private static string RecordingKey(int songRecordingId) => "rec:" + songRecordingId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>曲のすべての録音のキー（作詞・作曲・編曲や、曲に付いた音楽クレジットの数え方）。</summary>
    private IEnumerable<string> AllRecordingKeys(int songId)
        => _recordingsBySong is not null && _recordingsBySong.TryGetValue(songId, out var recs)
            ? recs.Select(r => RecordingKey(r.SongRecordingId))
            : Array.Empty<string>();

    /// <summary>その人（名義の並び）が歌唱者の行で参加した、曲の録音のキー（歌唱・コーラスの数え方）。</summary>
    private IEnumerable<string> SungRecordingKeys(IReadOnlyList<int> aliasIds, int songId)
        => aliasIds
            .Where(id => _sungRecordingIdsByAlias is not null && _sungRecordingIdsByAlias.ContainsKey(id))
            .SelectMany(id => _sungRecordingIdsByAlias![id].TryGetValue(songId, out var recIds) ? recIds : (IEnumerable<int>)Array.Empty<int>())
            .Select(RecordingKey);

    private IReadOnlyList<PersonMusicSection> BuildPersonMusicSections(IReadOnlyList<int> aliasIds, IReadOnlyList<PersonSongCard> songCards, string displayName)
    {
        var bgmGroups = BuildPersonInvolvementGroups(aliasIds, inv => inv.EntryKind == "BGM_CUE_CREDIT");
        var musicRows = aliasIds
            .Where(_ctx.MusicCredits.ByPersonAlias.ContainsKey)
            .SelectMany(id => _ctx.MusicCredits.ByPersonAlias[id])
            .ToList();

        // 見出しは区分（作詞・作曲・編曲 / 歌唱 / コーラスのみ / 演奏等 / レコーディング / 音盤製作）、その中の枠は関わった先（歌 / 劇伴 / 音盤）。
        //   歌   … 曲のカードと、曲・録音に付いた音楽クレジット
        //   劇伴 … 劇伴の作曲・編曲と、劇伴セッションに付いた音楽クレジット
        //   音盤 … 商品（盤）に付いた音楽クレジット
        var songRows = musicRows.Where(r => r.TargetKind is MusicCreditTargetKinds.Song or MusicCreditTargetKinds.SongRecording).ToList();
        var sessionRows = musicRows.Where(r => r.TargetKind == MusicCreditTargetKinds.BgmSession).ToList();
        var productRows = musicRows.Where(r => r.TargetKind == MusicCreditTargetKinds.Product).ToList();
        var bgmCueItems = BuildBgmCueCreditItems(aliasIds);
        var musicalWorkItems = BuildMusicalWorkCreditItems(aliasIds);
        var bgmSingerItems = BuildBgmCueSingerItems(aliasIds, chorusOnly: false);
        var bgmChorusItems = BuildBgmCueSingerItems(aliasIds, chorusOnly: true);

        var sections = new List<PersonMusicSection>();

        // 区分：作詞・作曲・編曲 / 歌唱 / コーラスのみ / 演奏等 / レコーディング / 音盤製作。
        //   歌唱       … 曲のカードのうち、歌・台詞で参加した曲（同じ曲でコーラスもしていればバッジに並べる）
        //   コーラスのみ … 曲のカードのうち、歌唱者行のコーラスだけで参加した曲
        //   演奏等     … 音盤の音楽クレジットの演奏・コーラス等（ミュージシャン欄のコーラスもここ）
        bool IsSingerVoice(string code) => code is SongRecordingSingerRoles.Vocals or SongRecordingSingerRoles.Dialogue or SongRecordingSingerRoles.SpokenWord;
        var buckets = new (string Label, Func<PersonSongCard, IReadOnlyList<RoleBadgeView>> CardRoles, string? RowGroup)[]
        {
            ("作詞・作曲・編曲",
                c => c.Roles.Where(b => MusicCreditViewBuilder.GroupOf(_ctx, b.Code) == MusicCreditGroups.Writing).ToList(),
                MusicCreditGroups.Writing),
            ("歌唱",
                c => c.Roles.Any(b => IsSingerVoice(b.Code))
                    ? c.Roles.Where(b => PathUtil.IsSingerRole(b.Code)).ToList()
                    : Array.Empty<RoleBadgeView>(),
                null),
            ("コーラスのみ",
                c => !c.Roles.Any(b => IsSingerVoice(b.Code))
                    ? c.Roles.Where(b => b.Code == SongRecordingSingerRoles.Chorus).ToList()
                    : Array.Empty<RoleBadgeView>(),
                null),
            ("演奏等", _ => Array.Empty<RoleBadgeView>(), MusicCreditGroups.Performance),
            (MusicCreditGroups.Label(MusicCreditGroups.Recording), _ => Array.Empty<RoleBadgeView>(), MusicCreditGroups.Recording),
            (MusicCreditGroups.Label(MusicCreditGroups.Release), _ => Array.Empty<RoleBadgeView>(), MusicCreditGroups.Release),
        };
        foreach (var (label, cardRoles, rowGroup) in buckets)
        {
            bool InGroup(string roleCode) => rowGroup is not null && MusicCreditViewBuilder.GroupOf(_ctx, roleCode) == rowGroup;

            var cards = songCards
                .Select(c => (Card: c, Roles: cardRoles(c)))
                .Where(x => x.Roles.Count > 0)
                .Select(x =>
                {
                    // 小見出しの役職で使った名義のうち、本名義と違うものだけを「〇〇 名義」として添える。
                    var copy = x.Card.WithRoles(x.Roles);
                    var codes = x.Roles.Select(b => b.Code).ToHashSet(StringComparer.Ordinal);
                    copy.AliasNote = AliasNote(x.Card.AliasUses.Where(u => codes.Contains(u.RoleCode)).Select(u => u.AliasId), displayName);
                    return copy;
                })
                .ToList();
            var songItems = BuildMusicCreditItems(songRows.Where(r => InGroup(r.RoleCode)), displayName);

            var bgmItems = BuildMusicCreditItems(sessionRows.Where(r => InGroup(r.RoleCode)), displayName);
            bool isWriting = rowGroup == MusicCreditGroups.Writing;
            var groupBgm = isWriting ? bgmGroups : Array.Empty<InvolvementGroup>();
            if (isWriting)
                bgmItems = bgmCueItems.Concat(musicalWorkItems).Concat(bgmItems).ToList();
            else if (label == "歌唱")
                bgmItems = bgmSingerItems.Concat(bgmItems).ToList();
            else if (label == "コーラスのみ")
                bgmItems = bgmChorusItems.Concat(bgmItems).ToList();

            var discItems = BuildMusicCreditItems(productRows.Where(r => InGroup(r.RoleCode)), displayName);

            // 「歌」の数は録音（歌唱ごとのバージョン）で数える。作詞・作曲・編曲の曲はその曲のすべての録音、
            // 歌唱・コーラスの曲はその人が歌った録音、曲・録音に付いた音楽クレジットはその録音（曲に付いたものは曲のすべての録音）。
            var songKeys = cards.SelectMany(c => label is "歌唱" or "コーラスのみ"
                    ? SungRecordingKeys(aliasIds, c.SongId)
                    : AllRecordingKeys(c.SongId))
                .Concat(songRows.Where(r => InGroup(r.RoleCode)).SelectMany(r => r.SongRecordingId is int recId
                    ? new[] { RecordingKey(recId) }
                    : r.SongId is int sid ? AllRecordingKeys(sid) : Array.Empty<string>()))
                .ToHashSet(StringComparer.Ordinal);
            var bgmKeys = bgmItems.Select(it => MusicCreditCounting.Key(MusicCreditCounting.Bgm, it.Url, it.SubLabel)).ToHashSet(StringComparer.Ordinal);
            var discKeys = discItems.Select(it => MusicCreditCounting.Key(MusicCreditCounting.Disc, it.Url, it.SubLabel)).ToHashSet(StringComparer.Ordinal);

            var kinds = new List<PersonMusicKind>();
            if (cards.Count > 0 || songItems.Count > 0)
                kinds.Add(new PersonMusicKind { Label = MusicCreditCounting.Song, CountLabel = MusicCreditCounting.CountLabel(MusicCreditCounting.Song, songKeys.Count), SongCards = cards, Items = songItems });
            if (bgmItems.Count > 0 || groupBgm.Count > 0)
                kinds.Add(new PersonMusicKind { Label = MusicCreditCounting.Bgm, CountLabel = MusicCreditCounting.CountLabel(MusicCreditCounting.Bgm, bgmKeys.Count), BgmGroups = groupBgm, Items = bgmItems });
            if (discItems.Count > 0)
                kinds.Add(new PersonMusicKind { Label = MusicCreditCounting.Disc, CountLabel = MusicCreditCounting.CountLabel(MusicCreditCounting.Disc, discKeys.Count), Items = discItems });
            if (kinds.Count > 0)
                sections.Add(new PersonMusicSection
                {
                    Label = label,
                    Kinds = kinds,
                    SongKeys = songKeys,
                    BgmKeys = bgmKeys,
                    DiscKeys = discKeys
                });
        }
        return sections;
    }

    /// <summary>
    /// 劇伴の作曲・編曲（bgm_cue_credits）を、シリーズごとの 1 行（担当した役職のバッジ + 曲数）に束ねる。
    /// 本編での使用（episode_uses）の有無に関わらず、劇伴のクレジットそのものから出す。並びはシリーズの放送開始日順。
    /// </summary>
    private IReadOnlyList<PersonMusicCreditItem> BuildBgmCueCreditItems(IReadOnlyList<int> aliasIds)
    {
        var aliasSet = aliasIds.ToHashSet();
        var bySeries = new Dictionary<int, (HashSet<string> Cues, HashSet<string> Roles)>();
        foreach (var kv in _ctx.BgmCueCreditsByCue)
        {
            foreach (var c in kv.Value)
            {
                // 名義を持たない文字だけの行（entry_kind=TEXT）は人物に結び付かない。
                if (c.PersonAliasId is not int aliasId || !aliasSet.Contains(aliasId)) continue;
                if (!bySeries.TryGetValue(kv.Key.SeriesId, out var acc))
                {
                    acc = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
                    bySeries[kv.Key.SeriesId] = acc;
                }
                acc.Cues.Add(kv.Key.MNoDetail);
                acc.Roles.Add(c.CreditRole);
            }
        }
        return bySeries
            .Where(kv => _ctx.SeriesById.ContainsKey(kv.Key))
            .OrderBy(kv => _ctx.SeriesStartDate(kv.Key))
            .Select(kv =>
            {
                var series = _ctx.SeriesById[kv.Key];
                return new PersonMusicCreditItem
                {
                    Title = series.Title,
                    Url = PathUtil.BgmsForSeriesUrl(series.Slug),
                    SubLabel = $"劇伴 {kv.Value.Cues.Count}曲",
                    Roles = kv.Value.Roles
                        .Select(code => new RoleBadgeView
                        {
                            Code = code,
                            Label = MusicCreditViewBuilder.RoleName(_ctx, code),
                            Url = "",
                            DisplayOrder = _roleMap!.TryGetValue(code, out var role) ? role.DisplayOrder ?? 0 : 0
                        })
                        .OrderBy(b => b.DisplayOrder)
                        .ToList()
                };
            })
            .ToList();
    }

    /// <summary>
    /// 劇伴の中で使われた曲（著作物。musical_works）の作家（musical_work_credits）を、曲ごとの 1 行
    /// （担当した役職のバッジ + 曲名 + 「〇〇の劇伴で使用」）に束ねる。曲（著作物）は単独のページを持たないので、
    /// 行のリンク先はその曲を使っている劇伴の曲のカード（シリーズの放送開始日順で最初のもの）にする。
    /// どの劇伴の曲にも使われていない曲（著作物）は出さない。並びは最初に使われたシリーズの放送開始日順 → series_id →
    /// そのシリーズで最初に使われた劇伴の M 番号の順 → musical_work_id。
    /// </summary>
    private IReadOnlyList<PersonMusicCreditItem> BuildMusicalWorkCreditItems(IReadOnlyList<int> aliasIds)
    {
        var aliasSet = aliasIds.ToHashSet();
        var items = new List<(DateOnly Sort, int SeriesId, string MNoDetail, int WorkId, PersonMusicCreditItem Item)>();
        foreach (var (workId, credits) in _ctx.MusicalWorkCreditsByWork)
        {
            var roles = credits
                .Where(c => aliasSet.Contains(c.PersonAliasId))
                .Select(c => c.CreditRole)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (roles.Count == 0) continue;
            if (!_ctx.MusicalWorkById.TryGetValue(workId, out var work)) continue;
            if (!_ctx.BgmCuesBySourceWork.TryGetValue(workId, out var cueKeys)) continue;
            // 使われた劇伴の曲は、シリーズの放送開始日 → series_id → M 番号の順（MNoNaturalComparer。"M2" が "M10" より前）。
            var used = cueKeys
                .Select(k => (k.MNoDetail, Ref: _bgmCueRefs.Describe(k.SeriesId, k.MNoDetail)))
                .Where(x => x.Ref is not null)
                .OrderBy(x => _ctx.SeriesStartDate(x.Ref!.SeriesId))
                .ThenBy(x => x.Ref!.SeriesId)
                .ThenBy(x => x.MNoDetail, MNoNaturalComparer.Instance)
                .ToList();
            var refs = used.Select(x => x.Ref!).ToList();
            if (refs.Count == 0) continue;
            string seriesTitles = string.Join("、", refs.Select(r => r.SeriesTitle).Distinct(StringComparer.Ordinal));
            items.Add((_ctx.SeriesStartDate(refs[0].SeriesId), refs[0].SeriesId, used[0].MNoDetail, workId, new PersonMusicCreditItem
            {
                Title = work.Title,
                Url = refs[0].Url,
                SubLabel = $"{seriesTitles}の劇伴で使用",
                Roles = roles
                    .Select(code => new RoleBadgeView
                    {
                        Code = code,
                        Label = MusicCreditViewBuilder.RoleName(_ctx, code),
                        Url = "",
                        DisplayOrder = _roleMap!.TryGetValue(code, out var role) ? role.DisplayOrder ?? 0 : 0
                    })
                    .OrderBy(b => b.DisplayOrder)
                    .ToList()
            }));
        }
        return items
            .OrderBy(x => x.Sort)
            .ThenBy(x => x.SeriesId)
            .ThenBy(x => x.MNoDetail, MNoNaturalComparer.Instance)
            .ThenBy(x => x.WorkId)
            .Select(x => x.Item)
            .ToList();
    }

    /// <summary>
    /// 劇伴の歌い手（bgm_cue_singers）を、シリーズごとの 1 行（担当した役職のバッジ + 曲数）に束ねる。
    /// 歌唱者行は歌の録音と同じく参加者へ展開して照らすので、キャラ歌唱の声優・ユニットのメンバーの名義でも拾う。
    /// <paramref name="chorusOnly"/> が false なら歌・スキャットなどコーラス以外の役職で参加した曲を、
    /// true ならコーラスだけで参加した曲を数える。並びはシリーズの放送開始日順。
    /// </summary>
    private IReadOnlyList<PersonMusicCreditItem> BuildBgmCueSingerItems(IReadOnlyList<int> aliasIds, bool chorusOnly)
    {
        var aliasSet = aliasIds.ToHashSet();
        var bySeries = new Dictionary<int, (HashSet<string> Cues, HashSet<string> Roles)>();
        foreach (var kv in _ctx.BgmCueSingersByCue)
        {
            var roles = kv.Value
                .Where(s => _ctx.ExpandSingerParticipants(s).Any(p => p.PersonAliasId is int pid && aliasSet.Contains(pid)))
                .Select(s => s.RoleCode)
                .ToHashSet(StringComparer.Ordinal);
            if (roles.Count == 0) continue;
            bool onlyChorus = roles.All(r => r == SongRecordingSingerRoles.Chorus);
            if (onlyChorus != chorusOnly) continue;
            if (!bySeries.TryGetValue(kv.Key.SeriesId, out var acc))
            {
                acc = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
                bySeries[kv.Key.SeriesId] = acc;
            }
            acc.Cues.Add(kv.Key.MNoDetail);
            acc.Roles.UnionWith(roles);
        }
        return bySeries
            .Where(kv => _ctx.SeriesById.ContainsKey(kv.Key))
            .OrderBy(kv => _ctx.SeriesStartDate(kv.Key))
            .Select(kv =>
            {
                var series = _ctx.SeriesById[kv.Key];
                return new PersonMusicCreditItem
                {
                    Title = series.Title,
                    Url = PathUtil.BgmsForSeriesUrl(series.Slug),
                    SubLabel = $"劇伴 {kv.Value.Cues.Count}曲",
                    Roles = kv.Value.Roles
                        .Select(code => new RoleBadgeView
                        {
                            Code = code,
                            Label = MusicCreditViewBuilder.RoleName(_ctx, code),
                            Url = PathUtil.MusicRoleBadgeUrl(code),
                            DisplayOrder = _roleMap!.TryGetValue(code, out var role) ? role.DisplayOrder ?? 0 : 0
                        })
                        .OrderBy(b => b.DisplayOrder)
                        .ToList()
                };
            })
            .ToList();
    }

    /// <summary>
    /// 音盤の音楽クレジット行を、紐付け先（曲・録音・劇伴セッション・商品）ごとの 1 行に束ねる。並びは根拠の盤の発売日順。
    /// 同じ日付の行は、劇伴は series_id → 録音回、歌は盤の中の順（録音 ID。<see cref="MusicCreditViewBuilder.TargetOrder"/>）、
    /// 盤は品番の順（リンク先の URL が品番）。
    /// </summary>
    private IReadOnlyList<PersonMusicCreditItem> BuildMusicCreditItems(IEnumerable<MusicCredit> rows, string displayName)
    {
        var items = new List<(DateTime Sort, (long Series, long Target) Order, PersonMusicCreditItem Item)>();
        foreach (var g in rows.GroupBy(r => (r.TargetKind, r.SongId, r.SongRecordingId, r.BgmSeriesId, r.BgmSessionNo, r.ProductCatalogNo)))
        {
            var target = MusicCreditViewBuilder.DescribeTarget(_ctx, g.First());
            if (target is not { } t) continue;
            var (title, url, sub, sort) = t;
            foreach (var r in g)
            {
                if (MusicCreditViewBuilder.DescribeTarget(_ctx, r) is { } rt && rt.Sort < sort) sort = rt.Sort;
            }
            var roles = g.GroupBy(r => r.RoleCode, StringComparer.Ordinal)
                .Select(rg => new RoleBadgeView
                {
                    Code = rg.Key,
                    Label = MusicCreditViewBuilder.BadgeLabel(_ctx, rg.Key),
                    Url = PathUtil.MusicRoleBadgeUrl(rg.Key),
                    DisplayOrder = _roleMap!.TryGetValue(rg.Key, out var role) ? role.DisplayOrder ?? 0 : 0
                })
                .OrderBy(b => b.DisplayOrder)
                .ToList();
            string aliasNote = AliasNote(g.Where(r => r.PersonAliasId.HasValue).Select(r => r.PersonAliasId!.Value), displayName);
            items.Add((sort, (g.Key.BgmSeriesId ?? 0, MusicCreditViewBuilder.TargetOrder(_ctx, g.First())),
                new PersonMusicCreditItem { Title = title, Url = url, SubLabel = sub, Roles = roles, AliasNote = aliasNote }));
        }
        return items.OrderBy(x => x.Sort).ThenBy(x => x.Order).ThenBy(x => x.Item.Url, StringComparer.Ordinal).Select(x => x.Item).ToList();
    }

    /// <summary>
    /// 人物が曲に参加したときの（役職, 名義 ID）の組（作詞・作曲・編曲 song_credits、歌唱 song_recording_singers をユニットのメンバーまで展開、
    /// 音楽クレジット music_credits の曲・録音紐付け）。人物の名義に含まれるものだけ返す。
    /// </summary>
    private IEnumerable<(string RoleCode, int AliasId)> SongAliasUses(int songId, IReadOnlyList<int> aliasIds)
    {
        var mine = aliasIds.ToHashSet();
        if (_ctx.SongCreditsBySong.TryGetValue(songId, out var credits))
            foreach (var c in credits)
                if (mine.Contains(c.PersonAliasId)) yield return (c.CreditRole, c.PersonAliasId);
        if (_ctx.MusicCredits.BySong.TryGetValue(songId, out var songRows))
            foreach (var r in songRows)
                if (r.PersonAliasId is int a && mine.Contains(a)) yield return (r.RoleCode, a);
        if (_recordingsBySong is not null && _recordingsBySong.TryGetValue(songId, out var recs))
        {
            foreach (var rec in recs)
            {
                if (_ctx.SingersByRecording.TryGetValue(rec.SongRecordingId, out var singers))
                    foreach (var sg in singers)
                        foreach (var part in _ctx.ExpandSingerParticipants(sg))
                            if (part.PersonAliasId is int pa && mine.Contains(pa)) yield return (sg.RoleCode, pa);
                if (_ctx.MusicCredits.ByRecording.TryGetValue(rec.SongRecordingId, out var recRows))
                    foreach (var r in recRows)
                        if (r.PersonAliasId is int a && mine.Contains(a)) yield return (r.RoleCode, a);
            }
        }
    }

    /// <summary>
    /// 別名義での参加を示す注記。使った名義のうち見出し名（本名義）と違うもの（空白の違いを除く）を「〇〇・〇〇 名義」で返す。無ければ空文字。
    /// </summary>
    private string AliasNote(IEnumerable<int> usedAliasIds, string displayName)
    {
        static string Norm(string t) => t.Replace(" ", "").Replace("　", "");
        var names = usedAliasIds
            .Distinct()
            .Select(id => _ctx.PersonAliasById.TryGetValue(id, out var a) ? (a.DisplayTextOverride ?? a.Name) : null)
            .Where(n => !string.IsNullOrEmpty(n) && Norm(n!) != Norm(displayName))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return names.Count == 0 ? "" : $"{string.Join("・", names)} 名義";
    }

    /// <summary>company_alias_id から屋号名を引く。 BuildContext.CompanyAliasById に全件辞書化済みのため同期 lookup で完結する。</summary>
    private string? GetCompanyAliasName(int aliasId)
        => _ctx.CompanyAliasById.TryGetValue(aliasId, out var ca) ? ca.Name : null;

    /// <summary>代表作 1 行を表示行にする。時期は「2010」「2010–2012」の形（年が無ければ空文字）。</summary>
    private static NotableWorkView ToNotableWorkView(PersonNotableWork w) => new()
    {
        Period = w.YearFrom is int from
            ? (w.YearTo is int to && to != from ? $"{from}–{to}" : $"{from}")
            : "",
        Title = w.WorkTitle,
        Role = w.RoleLabel,
        Url = w.OfficialUrl ?? "",
        IsArchive = w.OfficialUrlIsArchive && !string.IsNullOrEmpty(w.OfficialUrl)
    };

    /// <summary>
    /// 人物の役職履歴（並び順どおり）を、同じ会社が続く行ごとのまとまりにする。
    /// 見出しは「役職履歴（会社名）」で、クレジットの役職と紛れないよう会社名を添える。会社の無い行は「役職履歴」だけ。
    /// 異動日は「平成27(2015)/06/01付」の形、日付不明は「？」。
    /// </summary>
    private static IReadOnlyList<PositionGroupView> BuildPositionGroups(IReadOnlyList<PersonPosition> rows, IReadOnlyDictionary<int, string> companyNames)
    {
        var groups = new List<PositionGroupView>();
        foreach (var r in rows)
        {
            var row = new PositionRowView
            {
                DateLabel = r.EffectiveDate is DateTime d ? WarekiDate.EffectiveLabel(d) : "？",
                Position = r.PositionText
            };
            if (groups.Count > 0 && groups[^1].CompanyId == r.CompanyId)
            {
                groups[^1].Rows.Add(row);
                continue;
            }
            string name = "", url = "";
            if (r.CompanyId is int cid && companyNames.TryGetValue(cid, out var companyName))
            {
                name = companyName;
                url = PathUtil.CompanyUrl(cid);
            }
            var group = new PositionGroupView { CompanyId = r.CompanyId, CompanyName = name, CompanyUrl = url };
            group.Rows.Add(row);
            groups.Add(group);
        }
        return groups;
    }

    // ─── テンプレ用 DTO 群 ───

    /// <summary>ユニット詳細で使う alias_id → person_id 群の逆引き（初回のユニットのページで 1 度だけ作る）。</summary>
    private Dictionary<int, List<int>>? _personIdsByAliasForUnits;

    /// <summary>ユニット詳細ページのモデル。</summary>
    private sealed class UnitDetailModel
    {
        public UnitView Unit { get; set; } = new();
        /// <summary>年表（基本情報の下の開閉の枠）。描ける参加が無ければ null（枠を出さない）。</summary>
        public CreditTimelineView? CreditTimeline { get; set; }
        /// <summary>年表の線表（<see cref="CreditTimeline"/> の中身。共通の部品 _role-timeline.sbn が Timeline の名で読む）。</summary>
        public RoleTimelineModel? Timeline { get; set; }
        /// <summary>音楽クレジットの節（人物詳細と同じ組み立て）。</summary>
        public IReadOnlyList<PersonMusicSection> MusicSections { get; set; } = Array.Empty<PersonMusicSection>();
        public int MusicSongTotal => MusicSections.SelectMany(s => s.SongKeys).Distinct(StringComparer.Ordinal).Count();
        public int MusicBgmTotal => MusicSections.SelectMany(s => s.BgmKeys).Distinct(StringComparer.Ordinal).Count();
        public int MusicDiscTotal => MusicSections.SelectMany(s => s.DiscKeys).Distinct(StringComparer.Ordinal).Count();
        /// <summary>歌唱者（歌・コーラス・台詞）として参加したユニットか。</summary>
        public bool IsSinger { get; set; }
    }

    private sealed class UnitView
    {
        public string Name { get; set; } = "";
        public string NameKana { get; set; } = "";
        public IReadOnlyList<UnitMemberView> Members { get; set; } = Array.Empty<UnitMemberView>();
    }

    /// <summary>ユニットのメンバー 1 人分（リンク済み HTML と、meta description・OGP 用の素の名前）。</summary>
    private sealed class UnitMemberView
    {
        public string Html { get; set; } = "";
        public string PlainName { get; set; } = "";
    }

    private sealed class PersonDetailModel
    {
        public PersonView Person { get; set; } = new();
        /// <summary>クレジット（フラット）。名義を横断した役職別グループ → シリーズ行。
        /// <see cref="InvolvementSections"/> が空（クレジットのある名義が 1 つだけ）のときにテンプレ側が使う。</summary>
        public IReadOnlyList<InvolvementGroup> InvolvementGroups { get; set; } = Array.Empty<InvolvementGroup>();
        /// <summary>クレジット（名義別）。クレジットのある名義が 2 つ以上あるとき、または 1 つでも見出しの名前と違うときに、
        /// 名義単位のセクション（初登場順）に分ける。各セクション内は役職別グループ → シリーズ行。
        /// それ以外は空（テンプレ側は <see cref="InvolvementGroups"/> のフラット表示にフォールバック）。</summary>
        public IReadOnlyList<AliasInvolvementSection> InvolvementSections { get; set; } = Array.Empty<AliasInvolvementSection>();
        /// <summary>クレジットセクション見出し横に出す合計担当話数（TV 系シリーズ横断）。</summary>
        public int CreditEpisodeCountTotal { get; set; }
        /// <summary>クレジットセクション見出し横に出す合計担当本数（映画系シリーズ横断）。</summary>
        public int CreditMovieCountTotal { get; set; }
        /// <summary>クレジットセクション見出し横に出す合計担当話数（大人向けシリーズ横断、🌙 ピル）。</summary>
        public int CreditOtonaEpisodeCountTotal { get; set; }
        /// <summary>年表（基本情報の下の開閉の枠）。描ける参加が無ければ null（枠を出さない）。</summary>
        public CreditTimelineView? CreditTimeline { get; set; }
        /// <summary>年表の線表（<see cref="CreditTimeline"/> の中身。共通の部品 _role-timeline.sbn が Timeline の名で読む）。</summary>
        public RoleTimelineModel? Timeline { get; set; }
        /// <summary>音楽クレジット（区分ごと。何も無い区分は含まない）。</summary>
        public IReadOnlyList<PersonMusicSection> MusicSections { get; set; } = Array.Empty<PersonMusicSection>();
        /// <summary>音楽クレジットの見出しの札（全区分を通して重複を除いた曲数・劇伴の件数・盤数）。</summary>
        public int MusicSongTotal => MusicSections.SelectMany(s => s.SongKeys).Distinct(StringComparer.Ordinal).Count();
        public int MusicBgmTotal => MusicSections.SelectMany(s => s.BgmKeys).Distinct(StringComparer.Ordinal).Count();
        public int MusicDiscTotal => MusicSections.SelectMany(s => s.DiscKeys).Distinct(StringComparer.Ordinal).Count();
        /// <summary>代表作（プリキュアを除く）（並び順どおり）。空なら「代表作（プリキュアを除く）」セクションを出さない。</summary>
        public IReadOnlyList<NotableWorkView> NotableWorks { get; set; } = Array.Empty<NotableWorkView>();
        /// <summary>役職履歴（会社ごとのまとまり。並び順どおり）。空なら「役職履歴」セクションを出さない。</summary>
        public IReadOnlyList<PositionGroupView> PositionGroups { get; set; } = Array.Empty<PositionGroupView>();
        /// <summary>プロフィールの出典（ページの一番下の脚注と、本文の項目に付ける番号）。脚注が無ければ脚注の欄を出さない。</summary>
        public EntitySourceFootnotes Sources { get; set; } = EntitySourceFootnotes.Empty;
    }

    /// <summary>役職履歴の、同じ会社が続く行のまとまり（見出し「役職履歴（会社名）」と表 1 つ）。</summary>
    private sealed class PositionGroupView
    {
        public int? CompanyId { get; set; }
        /// <summary>会社の正式名（会社の無い行は空文字）。</summary>
        public string CompanyName { get; set; } = "";
        /// <summary>企業詳細の URL（会社の無い行は空文字）。</summary>
        public string CompanyUrl { get; set; } = "";
        public List<PositionRowView> Rows { get; } = new();
    }

    /// <summary>役職履歴の 1 行。</summary>
    private sealed class PositionRowView
    {
        /// <summary>異動日（「平成27(2015)/06/01付」。日付不明は「？」）。</summary>
        public string DateLabel { get; set; } = "";
        /// <summary>役職（発表の表記どおり）。</summary>
        public string Position { get; set; } = "";
    }

    /// <summary>「代表作（プリキュアを除く）」の 1 行。</summary>
    private sealed class NotableWorkView
    {
        /// <summary>時期（「2010」「2010–2012」。不明なら空文字）。</summary>
        public string Period { get; set; } = "";
        /// <summary>作品名。</summary>
        public string Title { get; set; } = "";
        /// <summary>役職。</summary>
        public string Role { get; set; } = "";
        /// <summary>作品名からリンクする公式サイト（無ければ空文字）。</summary>
        public string Url { get; set; } = "";
        /// <summary>true なら <see cref="Url"/> は閉鎖済み公式サイトのアーカイブ。リンクの後ろにその旨を添える。</summary>
        public bool IsArchive { get; set; }
    }

    private sealed class PersonView
    {
        public int PersonId { get; set; }
        public string DisplayName { get; set; } = "";
        public string FullName { get; set; } = "";
        public string FullNameKana { get; set; } = "";
        /// <summary>見出し名（<see cref="DisplayName"/>）の読み。空文字なら読みの行を出さない。</summary>
        public string DisplayNameKana { get; set; } = "";
        public string NameEn { get; set; } = "";
        /// <summary>誕生日表記（「YYYY年M月D日」または「M月D日」、未設定時は空文字）。</summary>
        public string Birthday { get; set; } = "";
        /// <summary>没年月日表記（「YYYY年M月D日」「YYYY年M月」「YYYY年」、存命・不明なら空文字）。</summary>
        public string DeathDate { get; set; } = "";
        /// <summary>没年月日の行の見出し（年しか分からないときは「没年」、それ以外は「没年月日」）。</summary>
        public string DeathDateLabel { get; set; } = "";
        /// <summary>初参加の話（リンク付き HTML、<see cref="FirstAppearanceResolver"/>）。収録範囲外・該当なしは空文字。</summary>
        public string FirstAppearanceHtml { get; set; } = "";
        /// <summary>本人の公式サイト URL。詳細ページ末尾「外部リンク」セクションに出す。</summary>
        public string OfficialUrl { get; set; } = "";
        /// <summary>所属先（事務所・会社・楽団など）のサイトにある本人のプロフィールページ URL。「外部リンク」セクションに「所属先」として、公式ページの次に出す。</summary>
        public string AffiliationUrl { get; set; } = "";
        /// <summary>リンク集のページ URL（lit.link・linktr.ee など）。「外部リンク」セクションに「リンク集」として出す。</summary>
        public string LinkCollectionUrl { get; set; } = "";
        public string XUrl { get; set; } = "";
        /// <summary>2 つ目の X (Twitter) アカウント URL。「外部リンク」セクションに「X (Twitter) 2」として、1 つ目の X の次に出す。</summary>
        public string XSubUrl { get; set; } = "";
        public string BlueskyUrl { get; set; } = "";
        public string InstagramUrl { get; set; } = "";
        public string YoutubeUrl { get; set; } = "";
        /// <summary>ブログ URL（note・tumblr・アメーバブログなど）。「外部リンク」セクションに「ブログ」として出す。</summary>
        public string BlogUrl { get; set; } = "";
        public string PixivUrl { get; set; } = "";
        /// <summary>作品集のページ URL（ArtStation・Behance・carrd など）。「外部リンク」セクションに「ポートフォリオ」として出す。</summary>
        public string PortfolioUrl { get; set; } = "";
        /// <summary>本人の Wikipedia 記事 URL。「外部リンク」セクションの最後に「Wikipedia」として出す。</summary>
        public string WikipediaUrl { get; set; } = "";
    }

    /// <summary>音楽クレジットの大見出し 1 つ分（関わった先：歌 / 劇伴 / 音盤）。</summary>
    private sealed class PersonMusicSection
    {
        /// <summary>区分の名前（作詞・作曲・編曲 / 歌唱 / コーラスのみ / 演奏等 / レコーディング / 音盤製作）。</summary>
        public string Label { get; set; } = "";
        /// <summary>関わった先（歌 / 劇伴 / 音盤）の枠。何も無いものは含まない。</summary>
        public IReadOnlyList<PersonMusicKind> Kinds { get; set; } = Array.Empty<PersonMusicKind>();
        /// <summary>件数の札（🎵 曲 / 🎼 劇伴 / 💿 盤）。見出しの合計でも重複を除くため、数えたキーを持つ。</summary>
        public IReadOnlySet<string> SongKeys { get; set; } = new HashSet<string>();
        public IReadOnlySet<string> BgmKeys { get; set; } = new HashSet<string>();
        public IReadOnlySet<string> DiscKeys { get; set; } = new HashSet<string>();
        public int SongCount => SongKeys.Count;
        public int BgmCount => BgmKeys.Count;
        public int DiscCount => DiscKeys.Count;
    }

    /// <summary>区分の中の枠 1 つ分（歌 / 劇伴 / 音盤）。既定で閉じた開閉枠に入れる。</summary>
    private sealed class PersonMusicKind
    {
        public string Label { get; set; } = "";
        /// <summary>開閉ボタンに出す件数（「10曲」「7件」「8枚」）。</summary>
        public string CountLabel { get; set; } = "";
        /// <summary>担当した曲のカード（この区分の役職だけをバッジに持つ）。「歌」だけで使う。</summary>
        public IReadOnlyList<PersonSongCard> SongCards { get; set; } = Array.Empty<PersonSongCard>();
        /// <summary>劇伴の作曲・編曲（役職別グループ → シリーズ行）。作詞・作曲・編曲の区分だけで使う。</summary>
        public IReadOnlyList<InvolvementGroup> BgmGroups { get; set; } = Array.Empty<InvolvementGroup>();
        /// <summary>音盤の音楽クレジット（紐付け先ごとの行）。</summary>
        public IReadOnlyList<PersonMusicCreditItem> Items { get; set; } = Array.Empty<PersonMusicCreditItem>();
    }

    /// <summary>音盤の音楽クレジットの 1 行（紐付け先 1 つ分）。</summary>
    private sealed class PersonMusicCreditItem
    {
        public string Title { get; set; } = "";
        public string Url { get; set; } = "";
        /// <summary>補足（劇伴セッション名など）。</summary>
        public string SubLabel { get; set; } = "";
        public IReadOnlyList<RoleBadgeView> Roles { get; set; } = Array.Empty<RoleBadgeView>();
        /// <summary>別名義で参加したときの「〇〇 名義」（無ければ空文字）。</summary>
        public string AliasNote { get; set; } = "";
    }

    /// <summary>担当楽曲カード 1 行。1 曲につき 1 行で、複数役職は <see cref="Roles"/> に並べる。</summary>
    private sealed class PersonSongCard
    {
        /// <summary>別名義で参加したときの「〇〇 名義」（無ければ空文字）。音楽クレジットの小見出しごとに、その役職で使った名義から決める。</summary>
        public string AliasNote { get; set; } = "";

        /// <summary>この曲で人物が使った（役職, 名義 ID）の組。</summary>
        public IReadOnlyList<(string RoleCode, int AliasId)> AliasUses { get; set; } = Array.Empty<(string, int)>();

        /// <summary>役職バッジだけを差し替えた複製（音楽クレジットの区分ごとに振り分けるときに使う）。</summary>
        public PersonSongCard WithRoles(IReadOnlyList<RoleBadgeView> roles)
        {
            var copy = (PersonSongCard)MemberwiseClone();
            copy.Roles = roles;
            return copy;
        }

        public int SongId { get; set; }
        public string SongUrl { get; set; } = "";
        public string Title { get; set; } = "";
        /// <summary>代表 recording 由来の出典シリーズ名（解決できない場合は空文字）。</summary>
        public string SeriesTitle { get; set; } = "";
        public string SeriesUrl { get; set; } = "";
        /// <summary>出典シリーズの開始年（4 桁、未解決時は空文字）。テンプレで「(2004)」のように添える。</summary>
        public string SeriesStartYearLabel { get; set; } = "";
        /// <summary>並び替え用のシリーズ開始日原値（テンプレでは未参照・旧ソート用に残置）。</summary>
        public DateOnly? SeriesStartDateRaw { get; set; }
        /// <summary>並び替え用：代表録音の recording_id（テンプレでは未参照）。歌唱を含む曲は歌った録音、作詞作曲のみは曲の最古録音の id。</summary>
        public int SortRecordingId { get; set; }
        /// <summary>楽曲種別ラベル（OP / ED / イメージソング 等。代表録音の music_class_code 由来。未設定なら空文字）。</summary>
        public string MusicClassLabel { get; set; } = "";
        /// <summary>楽曲種別バッジ用クラス末尾（"op" / "movie-ed" 等。CSS の .songs-badge-{ここ} / .cat-{ここ} に対応。未設定なら空文字）。</summary>
        public string BadgeClassSuffix { get; set; } = "";
        /// <summary>当該曲での担当役職バッジ群（role_map.display_order 昇順）。</summary>
        public IReadOnlyList<RoleBadgeView> Roles { get; set; } = Array.Empty<RoleBadgeView>();
    }

    /// <summary>役職バッジ 1 個。役職コード（CSS の <c>data-role-code</c> に渡す）、表示ラベル、 役職統計ページ URL を持つ。担当楽曲カードのほか、必要に応じて他セクションでも流用できる素直な DTO。</summary>
    private sealed class RoleBadgeView
    {
        public string Code { get; set; } = "";
        public string Label { get; set; } = "";
        public string Url { get; set; } = "";
        /// <summary>並び替え用の表示順（role_map.display_order）。テンプレでは未参照。</summary>
        public int DisplayOrder { get; set; }
    }

    private sealed class PersonAliasView
    {
        public int AliasId { get; set; }
        public string Name { get; set; } = "";
        public string NameKana { get; set; } = "";
        public string NameEn { get; set; } = "";
        public string ValidFrom { get; set; } = "";
        public string ValidTo { get; set; } = "";
    }
}
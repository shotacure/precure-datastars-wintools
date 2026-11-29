using PrecureDataStars.Data.Db;
using PrecureDataStars.Data.Models;
using PrecureDataStars.Data.Repositories;
using PrecureDataStars.SiteBuilder.Pipeline;
using PrecureDataStars.SiteBuilder.Rendering;
using PrecureDataStars.SiteBuilder.Utilities;

namespace PrecureDataStars.SiteBuilder.Generators;

/// <summary>
/// シリーズ系ページ（一覧 + 個別）の生成。
/// <c>/series/</c> は全シリーズの索引、<c>/series/{slug}/</c> は各シリーズの詳細。
/// 一覧の構成：
/// <list type="number">
///   <item><description>TV シリーズセクション：放送開始順に連番付きで純粋な TV シリーズだけを並べる。
///     子作品（併映短編・子映画）は字下げ表示せず、映画系は下の映画セクションに出す。</description></item>
///   <item><description>映画セクション：親 TV を持たない単独映画系（秋映画・春映画など、<c>parent_series_id</c> が NULL）
///     を公開順に親作品として並べ、その下に親映画にぶら下がる子作品（併映短編・子映画）を字下げ表示する。
///     親映画タイトル先頭に「秋映画／春映画」のシーズンバッジを置く。子作品は自身の詳細ページへリンクする。</description></item>
///   <item><description>スピンオフセクション：<c>SPIN-OFF</c> 種別だけを放送順に連番付きで並べる。
///     セクション見出しから自明なので [スピンオフ] のテキストラベルは出さない。</description></item>
/// </list>
/// 同時上映の短編（MOVIE_SHORT）も含め、すべてのシリーズに単独詳細ページを生成する。短編は独自の
/// クレジット・主題歌・劇伴・ゲストキャラクターを持ち得るため、人物・キャラクター等の関与欄から
/// 短編へ直接リンクできるようにする。親映画詳細の「関連作品」にも短編を並べる。
/// 個別シリーズページのエピソード一覧は <see cref="SeriesKind.CreditAttachTo"/> が EPISODE のときだけ表示する。
/// 表構造ではなく <c>&lt;dl class="ep-list"&gt;</c> + <c>&lt;dt&gt;</c>（話数 + サブタイトル）+ <c>&lt;dd&gt;</c>
/// （字下げでスタッフ群）の縦並びレイアウト。
/// メインスタッフセクションは作品ごとの行（<c>series_key_staff_roles</c>）の役職を行の順・行の色で出し、
/// 全話担当者は名前のみ、部分担当者は「名前 (#1～4, 8)」表記。
/// 劇伴一覧はシリーズ詳細から除外し、別ページ <c>/bgms/{slug}/</c> へのリンク 1 本に置き換える。
/// </summary>
public sealed class SeriesGenerator
{
    private readonly BuildContext _ctx;
    private readonly PageRenderer _page;
    private readonly IConnectionFactory _factory;

    // ── スタッフ抽出用のクレジット階層は BuildContext（CreditsByEpisode / CreditsBySeries /
    //    CreditTree / RoleByCode / PersonAliasById）の事前展開辞書を同期 lookup で辿る形に
    //    純化済みのため、階層別 Repository は保持しない ──

    // ── スタッフ名リンク化（エピソード「行」のスタッフ群リンク化に使用） ──
    private readonly StaffNameLinkResolver _staffLinkResolver;

    // ── 役職統計詳細ページへの URL 組み立て用。
    private readonly RoleSuccessorResolver _roleSuccessorResolver;

    // ── メインスタッフ集計用 ──
    private readonly CreditInvolvementIndex _involvementIndex;
    private readonly PersonsRepository _personsRepo;
    private readonly PersonAliasPersonsRepository _personAliasPersonsRepo;

    // ── シリーズ × プリキュア紐付け。
    //    シリーズ詳細のプリキュアセクション、シリーズ一覧の複合行サブ情報の両方で使う。 ──
    private readonly SeriesPrecuresRepository _seriesPrecuresRepo;
    private readonly PrecuresRepository _precuresRepo;
    private readonly CharacterAliasesRepository _characterAliasesRepo;

    // ── キャラクター正式名称解決。
    //    シリーズ一覧プリキュアバッジの表記は characters.name を優先するため、
    //    character_aliases.character_id 経由で参照する characters マスタを全件キャッシュする。 ──
    private readonly CharactersRepository _charactersRepo;

    // ── 屋号解決。
    //    シリーズ一覧 TV サブ行のスタッフ欄で「人物名（東映アニメーション）」のように
    //    所属屋号を muted 表記で添えるため、CompanyAlias 全件を 1 度だけロードしてキャッシュする。 ──
    private readonly CompanyAliasesRepository _companyAliasesRepo;

    // ── シリーズ関係種別マスタ。
    private readonly SeriesRelationKindsRepository _seriesRelationKindsRepo;
    // 映画作品の BGM リスト（movie_bgm_cues。映画系シリーズ詳細でのみ使用）
    private readonly MovieBgmCuesRepository _movieBgmCuesRepo;
    // 映画 BGM の区分コード→和名解決に使う（track_content_kinds 共用）
    private readonly TrackContentKindsRepository _trackContentKindsRepo;

    /// <summary>SERIES スコープのクレジット階層を HTML に描画するレンダラ。
    /// EpisodeGenerator と同一の <see cref="CreditTreeRenderer"/> を使い回し、シリーズ詳細ページに
    /// 「クレジット」セクションを生やす（映画クレジット等の SERIES スコープを画面に出すため）。
    /// 構築時に <see cref="LookupCache"/> をローカルで生成して注入する。</summary>
    private readonly CreditTreeRenderer _creditRenderer;

    /// <summary>credit_kinds の表示名解決辞書（credit_kind コード → 日本語名）。 シリーズ詳細ページ生成時に「オープニングクレジット」「エンディングクレジット」等を h3 見出しに出すために使う。 初回ロード時にキャッシュして使い回す。</summary>
    private Dictionary<string, string>? _creditKindLabelMap;

    /// <summary>credit_kinds マスタ参照リポジトリ。 <see cref="_creditKindLabelMap"/> の初期化に使う。</summary>
    private readonly CreditKindsRepository _creditKindsRepo;

    /// <summary>SERIES スコープの主題歌 / OP / 挿入歌を引き当てるリポジトリ。 シリーズ詳細ページの「主題歌」セクション描画に使う。</summary>
    private readonly SeriesThemeSongsRepository _seriesThemeSongsRepo;

    /// <summary>series_theme_songs の全件を series_id 単位でグルーピングした遅延キャッシュ。 初回のシリーズ詳細生成時に 1 度だけ GetAllAsync でロードし、以降のページでは辞書 lookup で済ませる （旧実装はシリーズ詳細ページごとに GetBySeriesAsync を発火していた）。 各シリーズ内の並びは per-series 取得と同一（is_broadcast_only, seq 昇順）。</summary>
    private IReadOnlyDictionary<int, IReadOnlyList<SeriesThemeSong>>? _seriesThemeSongsBySeriesCache;

    /// <summary>主題歌行ビルダ（EpisodeGenerator と共通の整形ロジック）。 series_theme_songs 由来の descriptor を入力として <see cref="ThemeSongRow"/> 列に変換する。</summary>
    private readonly ThemeSongRowBuilder _themeSongRowBuilder;

    // ── 役職マスタ・name 解決の共通キャッシュ ──
    private IReadOnlyDictionary<string, Role>? _roleMap;
    private readonly Dictionary<int, PersonAlias?> _personAliasCache = new();

    // ── メインスタッフ集計用キャッシュ ──
    private IReadOnlyDictionary<int, IReadOnlyList<int>>? _aliasIdsByPersonIdCache;
    private IReadOnlyList<Person>? _allPersonsCache;
    private IReadOnlyDictionary<string, SeriesKind>? _seriesKindMapCache;

    // ── プリキュア集計用キャッシュ。
    //    series_id → そのシリーズに紐付くプリキュア表示行リスト（display_order 昇順）。
    //    シリーズ詳細・シリーズ一覧の両方からアクセスするので 1 度だけ構築する。 ──
    private IReadOnlyDictionary<int, IReadOnlyList<SeriesPrecureDisplay>>? _precureRowsBySeriesCache;

    // ── シリーズ一覧サブ行用：メインスタッフ簡易サマリ集計キャッシュ。
    //    series_id → 役職グループのリスト。
    //    各役職グループは作品ごとの行（series_key_staff_roles）の役職のどれかで、
    //    連名全員と所属屋号を含む構造化データを持つ。テンプレ側で色付きバッジ + 人物リンクとして描画する。
    //    行を持つ作品だけが集計対象。 ──
    private IReadOnlyDictionary<int, IReadOnlyList<KeyStaffRoleGroup>>? _keyStaffSummaryBySeriesCache;

    // ── 屋号 alias_id → 名前 マップ。
    //    シリーズ一覧 TV サブ行のスタッフ所属屋号ラベル解決に使用する。
    //    全 CompanyAlias を 1 度だけロードしてキャッシュ。 ──
    private IReadOnlyDictionary<int, string>? _companyAliasNameMapCache;

    // ── 関係種別マスタキャッシュ。
    //    関連作品セクションのバッジ表示で参照する：
    //      forward = 子→親方向（自身の親を関連作品リストに含めるときの親バッジ用、name_ja）
    //      reverse = 親→子方向（自身の子を関連作品リストに含めるときの子バッジ用、name_ja_reverse）
    //    両方向を 1 度に全件ロードして辞書として保持する。 ──
    private IReadOnlyDictionary<string, string>? _relationKindForwardLabelMapCache;
    private IReadOnlyDictionary<string, string>? _relationKindReverseLabelMapCache;

    // ── エピソード単位 staff サマリの memoize。
    //    シリーズ詳細ページ生成（GenerateDetailAsync 内）で各エピソードについて ExtractStaffSummary を
    //    呼び出すが、その結果を本キャッシュに溜め、後段 /episodes/ ランディング生成側
    //    （EpisodesIndexGenerator）からも参照できるようにする。
    //    キーは episode_id。エピソードが存在しないキー（=未抽出）は呼び出し側で対応。 ──
    private readonly Dictionary<int, EpisodeStaffSummary> _episodeStaffByIdCache = new();

    public SeriesGenerator(
        BuildContext ctx,
        PageRenderer page,
        IConnectionFactory factory,
        StaffNameLinkResolver staffLinkResolver,
        CreditInvolvementIndex involvementIndex,
        RoleSuccessorResolver roleSuccessorResolver)
    {
        _ctx = ctx;
        _page = page;
        _factory = factory;
        _staffLinkResolver = staffLinkResolver;
        _involvementIndex = involvementIndex;
        _roleSuccessorResolver = roleSuccessorResolver;

        _personsRepo = new PersonsRepository(factory);
        _personAliasPersonsRepo = new PersonAliasPersonsRepository(factory);
        _seriesPrecuresRepo = new SeriesPrecuresRepository(factory);
        _precuresRepo = new PrecuresRepository(factory);
        _characterAliasesRepo = new CharacterAliasesRepository(factory);
        _charactersRepo = new CharactersRepository(factory);
        _companyAliasesRepo = new CompanyAliasesRepository(factory);
        _seriesRelationKindsRepo = new SeriesRelationKindsRepository(factory);
        _movieBgmCuesRepo = new MovieBgmCuesRepository(factory);
        _trackContentKindsRepo = new TrackContentKindsRepository(factory);
        _creditKindsRepo = new CreditKindsRepository(factory);
        _seriesThemeSongsRepo = new SeriesThemeSongsRepository(factory);

        // 主題歌行ビルダ：song_credits / song_recording_singers / song_music_classes を内部で参照して
        // 各曲ブロックの HTML 群（作詞・作曲・編曲・歌・役職ラベルリンク）を組み立てる。
        // EpisodeGenerator 側の同等ロジック（BuildThemeRowsAsync）と同一仕様だが、共通化ではなく
        // 新規利用箇所のみで使う。
        _themeSongRowBuilder = new ThemeSongRowBuilder(
            ctx,
            staffLinkResolver,
            roleSuccessorResolver,
            new SongMusicClassesRepository(factory),
            new SongSizeVariantsRepository(factory));

        // SERIES スコープのクレジット階層描画用。EpisodeGenerator と同じパターンで構築：
        // LookupCache を BuildContext + 接続ファクトリから生成し、StaffNameLinkResolver を後注入。
        // 名義／屋号／ロゴ／キャラ／役職の ID → 名前解決は SiteDataLoader が事前展開した
        // BuildContext 由来の辞書を直接参照する形に純化済み（per-id GetByIdAsync 撲滅）。
        var lookupForCredits = new LookupCache(ctx, factory);
        lookupForCredits.SetStaffLinkResolver(staffLinkResolver);
        _creditRenderer = new CreditTreeRenderer(ctx, factory, lookupForCredits, staffLinkResolver);
    }

    public async Task GenerateAsync(CancellationToken ct = default)
    {
        _ctx.Logger.Section("Generating series");

        // シリーズ詳細・シリーズ一覧（複合行サブ情報）の両方でプリキュア紐付け / メインスタッフサマリを使うため、
        // 最初に 1 度だけ全件ロードしてキャッシュに詰めておく。
        await BuildPrecureRowsBySeriesCacheAsync(ct).ConfigureAwait(false);
        await BuildKeyStaffSummaryBySeriesCacheAsync(ct).ConfigureAwait(false);

        GenerateIndex();

        // 同時上映の短編（MOVIE_SHORT）を含む全シリーズに単独詳細ページを生成する。
        int generated = 0;
        foreach (var s in _ctx.Series)
        {
            await GenerateDetailAsync(s, ct).ConfigureAwait(false);
            generated++;
        }

        _ctx.Logger.Success($"series: {generated + 1} ページ");
    }

    /// <summary>
    /// シリーズ × プリキュア紐付け（<c>series_precures</c> テーブル）を全件ロードし、
    /// 表示用の行情報（変身前名・変身後名・声優名）に解決して
    /// <c>series_id → SeriesPrecureDisplay のリスト</c> にグルーピングしてキャッシュする。
    /// 解決には <c>precures</c> / <c>character_aliases</c> / <c>persons</c> の 3 マスタを使う。
    /// 各 alias / person の名前を最初に Dictionary 化して、紐付け 1 件ごとの引きを O(1) で済ませる。
    /// 並び順は <c>display_order ASC, precure_id ASC</c> でタイブレーク。
    /// <para>
    /// 作品単位の作品（映画など。<c>credit_attach_to='SERIES'</c>）は、その作品のクレジットの
    /// 声の出演（CHARACTER_VOICE）のうち、キャラの名義がプリキュアの名義（変身前・変身後・変身後 2・別形態）か、それらと同じキャラの名義に当たるものを
    /// その作品に出たプリキュアとする。その作品自身か親の TV シリーズ（<c>parent_series_id</c> が TV の作品）の
    /// <c>series_precures</c> に紐付くプリキュアを先に今までどおりの表記（変身前 / 変身後 (CV)）で出し、続けてそれ以外
    /// （客演）を略記（変身後の名前から「キュア」を除いたもの）で出す。クレジットが無い（プリキュアが 1 人も出ていない）
    /// 作品は、<c>series_precures</c> に行があっても出さない。
    /// <c>precures.counts_only_when_transformed</c> が 1 のプリキュア（キュアモフルン）は、その作品自身の <c>series_precures</c> に
    /// 行がある作品（変身した作品）でだけ数える。
    /// どちらもクレジットに出てくる順（OP → ED → そのほか、カード・ティア・グループ・役職・ブロック・エントリの順で最初に出た所）。
    /// </para>
    /// <para>
    /// オトナシリーズの作品（種別 OTONA）も同じく、各話のクレジット（話数順、話の中は OP → ED → そのほか）の声の出演から
    /// 出たプリキュアを引く。本編の数に混ぜないので <c>series_precures</c> には行を持たず、出たプリキュアはすべて
    /// 今までどおりの表記（変身前 / 変身後 (CV)）で出す。クレジットが無い作品は出さない。
    /// </para>
    /// </summary>
    private async Task BuildPrecureRowsBySeriesCacheAsync(CancellationToken ct)
    {
        // マスタ群を 1 度だけ取得して in-memory にバインド。
        var allPairs = await _seriesPrecuresRepo.GetAllAsync(ct).ConfigureAwait(false);
        var allPrecures = await _precuresRepo.GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false);
        var allAliases = await _characterAliasesRepo.GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false);
        // characters は表記の第一候補（characters.name 優先）に使う。alias から character_id を辿って引く。
        var allCharacters = await _charactersRepo.GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false);
        // persons は KeyStaff 集計でも使うキャッシュを流用（無ければここで埋める）。
        _allPersonsCache ??= await _personsRepo.GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false);

        var precureById = allPrecures.ToDictionary(p => p.PrecureId);
        var aliasById = allAliases.ToDictionary(a => a.AliasId);
        var characterById = allCharacters.ToDictionary(c => c.CharacterId);
        var personById = _allPersonsCache.ToDictionary(p => p.PersonId);

        // シリーズ別にグルーピングしながら、各エントリを表示行に解決していく。
        // GetAllAsync は (series_id, display_order, precure_id) 昇順で取れているのでそのまま素直に並べればよい。
        var dict = new Dictionary<int, List<SeriesPrecureDisplay>>();
        foreach (var sp in allPairs)
        {
            if (!precureById.TryGetValue(sp.PrecureId, out var precure)) continue;
            var row = MakeRow(precure);
            if (!dict.TryGetValue(sp.SeriesId, out var list))
            {
                list = new List<SeriesPrecureDisplay>();
                dict[sp.SeriesId] = list;
            }
            list.Add(row);
        }

        // プリキュアが所属する TV シリーズ（放送開始順）。略記を作品ごとの行にまとめるのに使う。
        var seriesStartById = _ctx.Series.ToDictionary(x => x.SeriesId, x => x.StartDate);
        var seriesOfPrecure = allPairs
            .Where(sp => seriesStartById.ContainsKey(sp.SeriesId))
            .GroupBy(sp => sp.PrecureId)
            .ToDictionary(g => g.Key, g => g.Select(sp => sp.SeriesId).OrderBy(id => seriesStartById[id]).ToList());
        // 映画の公開の時点で、そのプリキュアが最後に所属していた TV シリーズ（無印とMH なら MH、Yes!5 と GoGo! なら GoGo!）。
        // 公開より後の TV しか無ければ最初の TV。
        int HomeSeriesAt(int precureId, DateOnly at)
        {
            if (!seriesOfPrecure.TryGetValue(precureId, out var list) || list.Count == 0) return 0;
            var before = list.Where(id => seriesStartById[id] <= at).ToList();
            return before.Count > 0 ? before[^1] : list[0];
        }

        // 作品単位の作品（映画など）は、クレジットの声の出演から出たプリキュアを引く
        // （series_precures に行がある作品も、行はクレジットの表記を略さないかどうかの判定に使う）。
        var precureByAlias = new Dictionary<int, Precure>();
        // 台帳の名義と同じキャラの別の名義（「十六夜リコ」に対する「リコ」など）でクレジットされたときも拾えるよう、キャラでも引く
        var precureByCharacter = new Dictionary<int, Precure>();
        foreach (var p in allPrecures.OrderBy(p => p.PrecureId))
        {
            foreach (var aliasId in new int?[] { p.PreTransformAliasId, p.TransformAliasId, p.Transform2AliasId, p.AltFormAliasId })
            {
                if (aliasId is not int a) continue;
                precureByAlias.TryAdd(a, p);
                if (aliasById.TryGetValue(a, out var precureAlias)) precureByCharacter.TryAdd(precureAlias.CharacterId, p);
            }
        }
        // 変身した作品だけ数えるプリキュア（キュアモフルン）。その作品自身の series_precures に行がある作品（＝変身した作品）でだけ数える
        var countsOnlyWhenTransformedIds = new HashSet<int>(allPrecures.Where(p => p.CountsOnlyWhenTransformed).Select(p => p.PrecureId));
        foreach (var series in _ctx.Series)
        {
            if (!_ctx.SeriesKindByCode.TryGetValue(series.KindCode, out var kind)) continue;
            bool isSeriesScoped = string.Equals(kind.CreditAttachTo, "SERIES", StringComparison.Ordinal);
            // オトナシリーズの作品も、クレジットの声の出演から出たプリキュアを引く（本編の数に混ぜないので series_precures には行を持たない）
            bool isOtona = SeriesClassifier.IsOtona(series);
            if (!isSeriesScoped && !isOtona) continue;
            // 作品単位の作品は、クレジットに出たプリキュアだけを出す（クレジットが無ければ出さない）
            dict.Remove(series.SeriesId);
            // クレジットの並び：作品単位の作品は作品のクレジット、オトナシリーズの作品は話数順に各話のクレジット
            var orderedCredits = new List<Credit>();
            if (isSeriesScoped)
            {
                if (_ctx.CreditsBySeries.TryGetValue(series.SeriesId, out var seriesCredits))
                    orderedCredits.AddRange(OrderCreditsForPrecureScan(seriesCredits));
            }
            else if (_ctx.EpisodesBySeries.TryGetValue(series.SeriesId, out var otonaEpisodes))
            {
                foreach (var ep in otonaEpisodes.OrderBy(e => e.SeriesEpNo))
                    if (_ctx.CreditsByEpisode.TryGetValue(ep.EpisodeId, out var epCredits))
                        orderedCredits.AddRange(OrderCreditsForPrecureScan(epCredits));
            }
            if (orderedCredits.Count == 0) continue;
            var linkedIds = new HashSet<int>(allPairs.Where(x => x.SeriesId == series.SeriesId).Select(x => x.PrecureId));
            // クレジットに出てくる順（最初に出た所）で集める
            var found = new List<Precure>();
            var seen = new HashSet<int>();
            foreach (var credit in orderedCredits)
            {
                if (!_ctx.CreditTree.CardsByCreditId.TryGetValue(credit.CreditId, out var cards)) continue;
                foreach (var entry in cards.SelectMany(c => c.Tiers).SelectMany(t => t.Groups).SelectMany(g => g.Roles)
                             .SelectMany(r => r.Blocks).SelectMany(b => b.Entries))
                {
                    if (!string.Equals(entry.EntryKind, "CHARACTER_VOICE", StringComparison.Ordinal)) continue;
                    if (entry.CharacterAliasId is not int ca) continue;
                    if (!precureByAlias.TryGetValue(ca, out var hit)
                        && !(aliasById.TryGetValue(ca, out var creditedAlias) && precureByCharacter.TryGetValue(creditedAlias.CharacterId, out hit)))
                        continue;
                    if (countsOnlyWhenTransformedIds.Contains(hit!.PrecureId) && !linkedIds.Contains(hit.PrecureId)) continue;
                    if (seen.Add(hit.PrecureId)) found.Add(hit);
                }
            }
            if (found.Count == 0) continue;
            // その作品か親の TV シリーズに紐付くプリキュアは今までどおりの表記で先に、それ以外は略記で続ける。
            // オトナシリーズの作品は、出たプリキュアをすべて今までどおりの表記（変身前 / 変身後 (CV)）で出す（客演の略記は無い）。
            var ownIds = isOtona ? new HashSet<int>(found.Select(p => p.PrecureId)) : new HashSet<int>(linkedIds);
            if (series.ParentSeriesId is int parentId
                && _ctx.Series.FirstOrDefault(x => x.SeriesId == parentId) is { } parent
                && string.Equals(parent.KindCode, "TV", StringComparison.Ordinal))
            {
                foreach (var sp in allPairs.Where(x => x.SeriesId == parentId)) ownIds.Add(sp.PrecureId);
            }
            var rows = found.Where(p => ownIds.Contains(p.PrecureId)).Select(MakeRow).ToList();
            // 略記は所属の TV シリーズ（公開の時点で最後に所属していたもの）ごとにまとめる
            // （作品の順はクレジットに最初に出た順、作品の中はクレジット順）
            var abbreviated = found.Where(p => !ownIds.Contains(p.PrecureId)).ToList();
            var homeOf = abbreviated.ToDictionary(p => p.PrecureId, p => HomeSeriesAt(p.PrecureId, series.StartDate));
            foreach (var home in abbreviated.Select(p => homeOf[p.PrecureId]).Distinct().ToList())
            {
                foreach (var p in abbreviated.Where(p => homeOf[p.PrecureId] == home))
                {
                    var r = MakeRow(p);
                    r.Abbreviated = true;
                    r.HomeSeriesId = home;
                    rows.Add(r);
                }
            }
            dict[series.SeriesId] = rows;
        }

        _precureRowsBySeriesCache = dict.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<SeriesPrecureDisplay>)kv.Value);

        SeriesPrecureDisplay MakeRow(Precure precure)
        {
            string transformName = aliasById.TryGetValue(precure.TransformAliasId, out var trans)
                ? trans.Name : "";
            string preTransformName = aliasById.TryGetValue(precure.PreTransformAliasId, out var pre)
                ? pre.Name : "";
            string transform2Name = precure.Transform2AliasId is int t2AliasId
                && aliasById.TryGetValue(t2AliasId, out var t2Alias) ? t2Alias.Name : "";
            string voiceActorName = (precure.VoiceActorPersonId is int vid && personById.TryGetValue(vid, out var v))
                ? (v.FullName ?? "") : "";
            // 表記の第一候補：変身後名義が属するキャラクターの正式名称（characters.name）。
            // alias → character_id → characters の 2 段引き。解決できなければ空文字のままにし、
            // 後段（バッジ生成）で変身後名義へフォールバックさせる。
            string characterName = "";
            if (trans is not null && characterById.TryGetValue(trans.CharacterId, out var ch))
                characterName = ch.Name ?? "";

            return new SeriesPrecureDisplay
            {
                PrecureId = precure.PrecureId,
                // バッジ／プリキュア行のリンク先となる character_id。プリキュア詳細ページは
                // 廃止済みで /characters/{character_id}/ がプリキュア詳細を兼ねるため、変身後名義の
                // alias から character_id を解決して保持する（trans が解決できなかった場合は 0）。
                CharacterId = trans?.CharacterId ?? 0,
                TransformName = transformName,
                Transform2Name = transform2Name,
                PreTransformName = preTransformName,
                CharacterName = characterName,
                VoiceActorName = voiceActorName,
                VoiceActorPersonId = precure.VoiceActorPersonId,
                // バッジ地色（#RRGGBB）。未設定/不正値は後段でフォールバックバッジにする。
                KeyColor = precure.KeyColor ?? "",
                KeyColorGradient = precure.KeyColorGradient ?? ""
            };
        }
    }

    /// <summary>プリキュアを拾うときのクレジットの並び（OP → ED → そのほか、同じ種類の中は credit_seq → credit_id）。</summary>
    private static IEnumerable<Credit> OrderCreditsForPrecureScan(IEnumerable<Credit> credits)
        => credits
            .OrderBy(c => c.CreditKind == "OP" ? 0 : c.CreditKind == "ED" ? 1 : 2)
            .ThenBy(c => c.CreditSeq).ThenBy(c => c.CreditId);

    /// <summary>指定シリーズに紐付くプリキュア表示行リストを返す （無ければ空リスト）。</summary>
    private IReadOnlyList<SeriesPrecureDisplay> GetPrecureRows(int seriesId)
    {
        if (_precureRowsBySeriesCache is null) return Array.Empty<SeriesPrecureDisplay>();
        return _precureRowsBySeriesCache.TryGetValue(seriesId, out var list)
            ? list
            : Array.Empty<SeriesPrecureDisplay>();
    }

    /// <summary>
    /// 作品のメインスタッフの役職（<c>series_key_staff_roles</c> の行、並び順の順）を、
    /// 役職コード・役職名・バッジの色で返す。行の無い作品は空（メインスタッフを出さない）。
    /// 役職名は役職マスタの名前で、画面の役職の表記が違う人はクレジットの表記でバッジを分ける。
    /// どの役職をどの順・どの色で出すかは作品の行だけで決まり、作品の種別ごとの決まりは持たない。
    /// </summary>
    private IReadOnlyList<(string Code, string Label, string Color)> KeyStaffRoleSpecsFor(int seriesId)
    {
        if (!_ctx.KeyStaffRolesBySeries.TryGetValue(seriesId, out var rows)) return Array.Empty<(string, string, string)>();
        return rows
            .Select(r => (
                r.RoleCode,
                _ctx.RoleByCode.TryGetValue(r.RoleCode, out var role) ? role.NameJa : r.RoleCode,
                RoleBadgeColor.Normalize(r.BadgeColor)))
            .ToList();
    }

    /// <summary>
    /// シリーズ一覧のカード用のメインスタッフ簡易サマリを、メインスタッフの役職の行を持つ全作品について集計し、
    /// <c>series_id → 役職グループのリスト</c> としてキャッシュする。
    /// 役職ごとに構造化 DTO リストを返す。文字列ではなく構造化することで、
    /// リンク化・所属屋号付きでの表示や連名スタッフの保持ができる。
    /// 役職は作品詳細の <see cref="BuildMainStaffSectionsAsync"/> と同じく <see cref="KeyStaffRoleSpecsFor"/> の行で、
    /// 各役職に該当する全人物をクレジット順（当該シリーズ・役職での
    /// (EpisodeNo, CreditSeq, CreditSubSeq) lex min 昇順）で集めて <see cref="KeyStaffMember"/> として並べる。
    /// 同一エピソード内では各エントリの CreditSeq が一意なので、異なる人物がこの三つ組で完全に一致することはなく
    /// クレジット順だけで序列が確定する。担当エピソード数・kana 等の補助キーは使わない。
    /// 所属屋号（<c>Involvement.AffiliationCompanyAliasId</c>）も当該シリーズ内最頻のものを引き当てて添える。
    /// テンプレ側では役職バッジ（作品の行の色）+ 名前リンク + 所属屋号 の構造で描画される。
    /// 話ごとにクレジットが付く作品（credit_attach_to='EPISODE'）は話のクレジットから、
    /// 作品にクレジットが付く作品（'SERIES'）は作品のクレジットから集計する。
    /// </summary>
    private async Task BuildKeyStaffSummaryBySeriesCacheAsync(CancellationToken ct)
    {

        // 人物マスタと alias 群キャッシュ（シリーズ詳細用の BuildMainStaffSectionsAsync と共通）。
        // person → alias 群は SiteDataLoader が全件展開済みの BuildContext.AliasIdsByPerson
        // （alias_id 昇順、per-person GetByPersonAsync と同一の並び）から組み立てる
        // （旧実装は人物数分の GetByPersonAsync を発火する N+1 だった）。
        _allPersonsCache ??= await _personsRepo.GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false);
        if (_aliasIdsByPersonIdCache is null)
        {
            var dict0 = new Dictionary<int, IReadOnlyList<int>>();
            foreach (var p in _allPersonsCache)
            {
                dict0[p.PersonId] = _ctx.AliasIdsByPerson.TryGetValue(p.PersonId, out var aliasIds)
                    ? aliasIds
                    : Array.Empty<int>();
            }
            _aliasIdsByPersonIdCache = dict0;
        }

        // 屋号 alias_id → 名前 マップを 1 度だけロード（所属屋号ラベル解決用）。
        if (_companyAliasNameMapCache is null)
        {
            var allAliases = await _companyAliasesRepo.GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false);
            _companyAliasNameMapCache = allAliases
                .ToDictionary(a => a.AliasId, a => a.Name);
        }

        var summaryDict = new Dictionary<int, IReadOnlyList<KeyStaffRoleGroup>>();
        foreach (var s in _ctx.Series)
        {
            // 集計対象：メインスタッフの役職の行を持つ作品だけ。話ごとにクレジットが付く作品
            // （credit_attach_to='EPISODE'）と作品にクレジットが付く作品（'SERIES'）で、集めるクレジットと
            // クレジット順ソートの方針を切り替える。
            var roleSpecs = KeyStaffRoleSpecsFor(s.SeriesId);
            if (roleSpecs.Count == 0) continue;
            if (!_ctx.SeriesKindByCode.TryGetValue(s.KindCode, out var seriesKind)) continue;
            bool isMovieKind = string.Equals(seriesKind.CreditAttachTo, "SERIES", StringComparison.Ordinal);
            bool isTvKind = string.Equals(seriesKind.CreditAttachTo, "EPISODE", StringComparison.Ordinal);
            if (!isMovieKind && !isTvKind) continue;

            // TV はエピソードから話番号 → クレジット順ソートに使う。映画はエピソードを持たないので epNoByEpId は空。
            IReadOnlyDictionary<int, int>? epNoByEpId = null;
            if (isTvKind && _ctx.EpisodesBySeries.TryGetValue(s.SeriesId, out var epsT))
                epNoByEpId = epsT.ToDictionary(e => e.EpisodeId, e => e.SeriesEpNo);
            else if (isTvKind)
                continue; // TV だがエピソード未登録 → 集計対象外（従来挙動と同じ）

            var groups = new List<KeyStaffRoleGroup>();
            foreach (var spec in roleSpecs)
            {
                // 当該役職に該当する人物を全員集める。
                // 各人物について：所属屋号 alias_id 出現回数辞書 と
                // クレジット順ソート用の (EpisodeNo, CreditSeq, CreditSubSeq) lex min を求める。
                var members = new List<KeyStaffMember>();
                // この作品のこの役職にクレジットのある人物だけを見る（並びは人物マスタの順のまま）。
                var creditedPersonIds = PersonIdsCreditedIn(s.SeriesId, spec.Code);
                foreach (var p in _allPersonsCache)
                {
                    if (creditedPersonIds is null || !creditedPersonIds.Contains(p.PersonId)) continue;
                    if (!_aliasIdsByPersonIdCache.TryGetValue(p.PersonId, out var aliasIds)) continue;

                    var affiliationCounts = new Dictionary<int, int>();
                    // クレジット順ソートキーの lex min。
                    // TV：エピソードスコープ Involvement から (EpisodeNo, CreditSeq, CreditSubSeq) を取り、
                    //   1 件も該当が無ければ「当該役職に登場しない人物」として除外。
                    // 映画：SERIES スコープ Involvement から (0, CreditSeq, CreditSubSeq) を取る
                    //   （EpisodeNo は無いので 0 固定。CreditSeq/SubSeq でクレジット出現順を再現する）。
                    int sortEpNo = int.MaxValue;
                    int sortCreditSeq = int.MaxValue;
                    int sortCreditSubSeq = int.MaxValue;
                    // 最も早いクレジットでの、画面の役職の表記（役職名どおりなら null）。
                    string? firstRoleLabel = null;
                    // この作品のこの役職でクレジットされた名義と、それぞれが最初に出た所（名乗りは当時の名義で出す）
                    var creditedAliases = new Dictionary<int, (int Ep, int Seq, int Sub)>();
                    foreach (var aid in aliasIds)
                    {
                        if (!_involvementIndex.ByPersonAlias.TryGetValue(aid, out var invs)) continue;
                        foreach (var inv in invs)
                        {
                            if (inv.SeriesId != s.SeriesId) continue;
                            if (!string.Equals(inv.RoleCode, spec.Code, StringComparison.Ordinal)) continue;

                            if (isMovieKind)
                            {
                                // 映画は SERIES スコープのみ集計対象。EpisodeId が非 null（=エピソード残骸）の
                                // 場合はスキップ（基本的に映画系列にエピソードは無いが念のため）。
                                if (inv.EpisodeId is not null) continue;
                                NoteCreditedAlias(creditedAliases, aid, (0, inv.CreditSeq, inv.CreditSubSeq));
                                // EpisodeNo は仮想 0 に固定し、CreditSeq → CreditSubSeq で lex min を更新。
                                if (0 < sortEpNo
                                    || (0 == sortEpNo && inv.CreditSeq < sortCreditSeq)
                                    || (0 == sortEpNo && inv.CreditSeq == sortCreditSeq && inv.CreditSubSeq < sortCreditSubSeq))
                                {
                                    sortEpNo = 0;
                                    sortCreditSeq = inv.CreditSeq;
                                    sortCreditSubSeq = inv.CreditSubSeq;
                                    firstRoleLabel = inv.RoleLabelText;
                                }
                            }
                            else if (inv.EpisodeId is null)
                            {
                                // TV の作品に付くクレジット（話が出る前の公式の発表）にだけいる人は、話のクレジットから出た人の後ろに並べる
                                // （話のクレジットが入った人は、索引の側で作品に付くクレジットが外れている。BuildMainStaffSectionsAsync と同じ）。
                                NoteCreditedAlias(creditedAliases, aid, (AnnouncedSortEpNo, inv.CreditSeq, inv.CreditSubSeq));
                                if (AnnouncedSortEpNo < sortEpNo
                                    || (AnnouncedSortEpNo == sortEpNo && inv.CreditSeq < sortCreditSeq)
                                    || (AnnouncedSortEpNo == sortEpNo && inv.CreditSeq == sortCreditSeq && inv.CreditSubSeq < sortCreditSubSeq))
                                {
                                    sortEpNo = AnnouncedSortEpNo;
                                    sortCreditSeq = inv.CreditSeq;
                                    sortCreditSubSeq = inv.CreditSubSeq;
                                    firstRoleLabel = inv.RoleLabelText;
                                }
                            }
                            else if (inv.EpisodeId is int eid && epNoByEpId!.TryGetValue(eid, out var n))
                            {
                                NoteCreditedAlias(creditedAliases, aid, (n, inv.CreditSeq, inv.CreditSubSeq));
                                // TV：エピソードスコープのみクレジット順ソート対象。
                                if (n < sortEpNo
                                    || (n == sortEpNo && inv.CreditSeq < sortCreditSeq)
                                    || (n == sortEpNo && inv.CreditSeq == sortCreditSeq && inv.CreditSubSeq < sortCreditSubSeq))
                                {
                                    sortEpNo = n;
                                    sortCreditSeq = inv.CreditSeq;
                                    sortCreditSubSeq = inv.CreditSubSeq;
                                    firstRoleLabel = inv.RoleLabelText;
                                }
                            }
                            // 所属屋号 alias_id の出現回数
                            if (inv.AffiliationCompanyAliasId is int affId)
                            {
                                affiliationCounts.TryGetValue(affId, out var c);
                                affiliationCounts[affId] = c + 1;
                            }
                        }
                    }
                    if (sortEpNo == int.MaxValue) continue;

                    // 最頻所属屋号（同点は alias_id 昇順でタイブレーク）。
                    string affiliationLabel = "";
                    if (affiliationCounts.Count > 0)
                    {
                        var bestAffId = affiliationCounts
                            .OrderByDescending(kv => kv.Value)
                            .ThenBy(kv => kv.Key)
                            .First().Key;
                        if (_companyAliasNameMapCache.TryGetValue(bestAffId, out var nm))
                            affiliationLabel = nm;
                    }

                    var (creditedNames, currentNote) = CreditedAliasLabel(creditedAliases, p.PersonId, p.FullName);
                    members.Add(new KeyStaffMember
                    {
                        PersonId = p.PersonId,
                        DisplayName = creditedNames,
                        CurrentNameNote = currentNote,
                        AffiliationLabel = affiliationLabel,
                        CreditedRoleLabel = firstRoleLabel ?? spec.Label,
                        SortEpNo = sortEpNo,
                        SortCreditSeq = sortCreditSeq,
                        SortCreditSubSeq = sortCreditSubSeq
                    });
                }

                if (members.Count == 0) continue;

                // クレジット順（EpisodeNo → CreditSeq → CreditSubSeq の辞書順）昇順でソート。
                // 三つ組は人物ごとに lex min が異なる前提なのでこれだけで序列は確定する。
                members.Sort((a, b) =>
                {
                    int c = a.SortEpNo.CompareTo(b.SortEpNo);
                    if (c != 0) return c;
                    c = a.SortCreditSeq.CompareTo(b.SortCreditSeq);
                    if (c != 0) return c;
                    return a.SortCreditSubSeq.CompareTo(b.SortCreditSubSeq);
                });

                // 系譜代表の役職コード。リンク URL はこの代表コードを PathUtil 経由で
                // 小文字化して組み立てる（現行挙動どおり代表ページへ飛ばす）。
                var repRoleCode = _roleSuccessorResolver.GetRepresentative(spec.Code);
                // バッジの役職名は画面の表記どおり（役職はプロデューサーで画面は「企画」なら「企画」）。
                // 同じ役職でも表記の違う人は、表記ごとに別のバッジに分ける（並びは最初に出た人の順）。
                foreach (var byLabel in members.GroupBy(m => m.CreditedRoleLabel, StringComparer.Ordinal))
                {
                    groups.Add(new KeyStaffRoleGroup
                    {
                        RoleCode = spec.Code,
                        RepRoleCode = repRoleCode,
                        // テンプレ側はこの組み立て済み URL のみリンク href に使う。
                        // data-role-code 属性は RoleCode（実コード）を使う。バッジの色は作品の行の色を style で当てる。
                        RoleUrl = PathUtil.CreatorsRoleUrl(repRoleCode),
                        RoleLabel = byLabel.Key,
                        BadgeStyle = RoleBadgeColor.InlineStyle(spec.Color),
                        Members = byLabel.ToList()
                    });
                }
            }

            if (groups.Count > 0)
                summaryDict[s.SeriesId] = MergeSameMemberGroups(groups);
        }
        _keyStaffSummaryBySeriesCache = summaryDict;
    }

    /// <summary>
    /// 並んだ役職グループの人がまったく同じ（人物・名義・今の名乗り・所属の並びが一致）とき、後ろのグループのバッジを
    /// 前のグループの <see cref="KeyStaffRoleGroup.ExtraBadges"/> に移し、名前を 1 回だけ出す
    /// （映画のキャラクターデザインと総作画監督が同じ人なら「［キャラクターデザイン］［総作画監督］名前」）。
    /// 並びが離れた役職や、一部の人だけが重なる役職はまとめない。
    /// </summary>
    private static IReadOnlyList<KeyStaffRoleGroup> MergeSameMemberGroups(List<KeyStaffRoleGroup> groups)
    {
        var merged = new List<KeyStaffRoleGroup>(groups.Count);
        foreach (var g in groups)
        {
            var prev = merged.Count > 0 ? merged[^1] : null;
            if (prev is not null && SameMembers(prev.Members, g.Members))
            {
                prev.ExtraBadges.Add(new KeyStaffBadge
                {
                    RoleCode = g.RoleCode,
                    RoleUrl = g.RoleUrl,
                    RoleLabel = g.RoleLabel,
                    BadgeStyle = g.BadgeStyle
                });
                continue;
            }
            merged.Add(g);
        }
        return merged;

        static bool SameMembers(IReadOnlyList<KeyStaffMember> a, IReadOnlyList<KeyStaffMember> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].PersonId != b[i].PersonId
                    || !string.Equals(a[i].DisplayName, b[i].DisplayName, StringComparison.Ordinal)
                    || !string.Equals(a[i].CurrentNameNote, b[i].CurrentNameNote, StringComparison.Ordinal)
                    || !string.Equals(a[i].AffiliationLabel, b[i].AffiliationLabel, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }
    }

    /// <summary>指定シリーズのメインスタッフサマリ（役職グループのリスト）を返す。 データ無しのときは空リストを返す。</summary>
    private IReadOnlyList<KeyStaffRoleGroup> GetKeyStaffSummary(int seriesId)
    {
        if (_keyStaffSummaryBySeriesCache is not null && _keyStaffSummaryBySeriesCache.TryGetValue(seriesId, out var g))
            return g;
        // 本編クレジットの無いぷちきゅあは、YouTube の動画の概要欄のスタッフから組む（役職詳細へはリンクしない）。
        return PetitcureSectionBuilder.BuildKeyStaff(_ctx, seriesId)
            .Select(line => new KeyStaffRoleGroup
            {
                RoleLabel = line.RoleLabel,
                BadgeStyle = RoleBadgeColor.InlineStyle(line.Color),
                Members = line.Members
                    .Select(m => new KeyStaffMember { PersonId = m.PersonId, DisplayName = m.Name, AffiliationLabel = m.AffiliationLabel })
                    .ToList()
            })
            .ToList();
    }

    /// <summary>
    /// /episodes/ ランディングページ生成（<see cref="EpisodesIndexGenerator"/>）から参照される、
    /// エピソード単位 staff サマリの memoize キャッシュ。
    /// 本キャッシュは <see cref="ExtractStaffSummary"/> を経由したときだけ詰められる。
    /// <see cref="GenerateDetailAsync"/> が各 TV シリーズの全エピソードについて
    /// <c>ExtractStaffSummary</c> を呼ぶため、<see cref="GenerateAsync"/> 完了後は
    /// クレジット添付対象（credit_attach_to=EPISODE）のシリーズ配下エピソード全件が揃っている。
    /// </summary>
    public IReadOnlyDictionary<int, EpisodeStaffSummary> GetEpisodeStaffSummaries()
        => _episodeStaffByIdCache;

    /// <summary>指定 kind_code の単純な行リスト（TV / OTONA / SHORT / EVENT / SPIN-OFF 等の 1 行 1 シリーズの素直なテーブル用）を組み立てる共通ヘルパ。</summary>
    /// <param name="kindCode">対象シリーズ種別コード（例 "OTONA"）。完全一致のみ。</param>
    private IReadOnlyList<TvSeriesRow> BuildSimpleRowsByKind(string kindCode)
    {
        // credit_attach_to=EPISODE のシリーズ種別（TV / SPIN-OFF / OTONA / SHORT）は
        // 終了日未確定なら「〜」止め期間表記、終了日確定なら通常両端表記。
        // credit_attach_to=SERIES（EVENT 等）は継続概念を持たないので開始日単独表記。
        bool episodeAttaching = _ctx.SeriesKindByCode.TryGetValue(kindCode, out var kind)
            && string.Equals(kind.CreditAttachTo, "EPISODE", StringComparison.Ordinal);
        return _ctx.Series
            .Where(s => string.Equals(s.KindCode, kindCode, StringComparison.Ordinal))
            .OrderBy(s => s.StartDate)
            .ThenBy(s => s.SeriesId)
            .Select(s =>
            {
                var precureRows = GetPrecureRows(s.SeriesId);
                string period = JpDateFormat.SeriesPeriod(s, episodeAttaching);
                bool estimated = episodeAttaching && IsEpisodesEstimated(s);
                return new TvSeriesRow
                {
                    Slug = s.Slug,
                    Title = s.Title,
                    NavYear = s.StartDate.Year.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Period = period,
                    // 実話数が総話数に満たない継続中シリーズは「（見込）」を別 span で付与できるよう、
                    // 終了日が確定済みなら期間側にも見込み注記を出す（継続中＝EndDate=null は
                    // 期間が「〜」止めなので注記は総話数側のみ）。
                    PeriodEstimateNote = JpDateFormat.PeriodIsEstimated(s, estimated, DateOnly.FromDateTime(DateTime.Now)) ? EstimateNote : "",
                    EpisodesLabel = s.Episodes.HasValue ? $"全 {s.Episodes.Value} 話" : "",
                    EpisodesEstimateNote = (estimated && s.Episodes.HasValue) ? EpisodesEstimateSuffix : "",
                    PrecureBadges = BuildPrecureBadges(precureRows),
                    KeyStaffSummary = GetKeyStaffSummary(s.SeriesId)
                };
            })
            .ToList();
    }

    /// <summary>
    /// ここ 5 作の、キャラクターのビジュアルとキャストの発表日（放送が始まる年の 1 月、年明け最初の放送日の朝）。
    /// 次の作品のページの「これからの発表」の段に並べる。出典はコラム「次のプリキュアはいつ発表？」（/articles/announcement-timing/）。
    /// 新しい作品の発表が済んだら、その作品を足して古い 1 作を外す。
    /// </summary>
    private static readonly (string Slug, DateOnly AnnouncedOn)[] PastCastAnnouncements =
    {
        ("2022tv", new DateOnly(2022, 1, 9)),
        ("2023tv", new DateOnly(2023, 1, 8)),
        ("2024tv", new DateOnly(2024, 1, 7)),
        ("2025tv", new DateOnly(2025, 1, 5)),
        ("2026tv", new DateOnly(2026, 1, 11)),
    };

    /// <summary>「これからの発表」の段に並べる、ここ 5 作の発表日の行（作品名は作品のページへのリンク）。</summary>
    private IReadOnlyList<PastAnnouncementRow> BuildPastAnnouncements()
    {
        var rows = new List<PastAnnouncementRow>();
        foreach (var (slug, on) in PastCastAnnouncements)
        {
            var series = _ctx.Series.FirstOrDefault(x => string.Equals(x.Slug, slug, StringComparison.Ordinal));
            if (series is null) continue;
            rows.Add(new PastAnnouncementRow
            {
                Title = series.Title,
                Url = PathUtil.SeriesUrl(series.Slug),
                DateLabel = $"{on.Year}年{on.Month}月{on.Day}日({"日月火水木金土"[(int)on.DayOfWeek]})"
            });
        }
        return rows;
    }

    /// <summary>「これからの発表」の段の 1 行（過去の作品の発表日）。</summary>
    private sealed class PastAnnouncementRow
    {
        public string Title { get; set; } = "";
        public string Url { get; set; } = "";
        public string DateLabel { get; set; } = "";
    }

    /// <summary>放送見込み注記の表示文字列（「（見込）」）。テンプレ側で nowrap の別 span に入れて列幅のガタつきを防ぐ。</summary>
    private const string EstimateNote = "（見込）";

    /// <summary>放送中・放送前の作品の予定の総話数に添える「見込」（「全 49 話見込」の形。期間に添える <see cref="EstimateNote"/> と違い括弧を付けない）。</summary>
    private const string EpisodesEstimateSuffix = "見込";

    /// <summary>
    /// 「総話数見込み」判定。ビルド時点で終了していない（<c>end_date</c> が NULL もしくは
    /// ビルド時刻より未来）かつ総話数マスタ値（<see cref="Series.Episodes"/>）が入っている
    /// シリーズを見込み扱いにする。継続中のシリーズはマスタ値が後から増減する余地が残るため
    /// 「（見込）」を添えて確定値ではないことを明示する。
    /// 終了済みシリーズ（<c>end_date</c> がビルド時点以前）は実話数が総話数マスタ値に満たなくても
    /// 確定扱いとする（実話数とのギャップは単なるデータ入力残であって見込みとは別問題）。
    /// 総話数マスタ値が未設定（<c>null</c>）のシリーズは比較不能なので見込み扱いにしない。
    /// 呼び出し側で credit_attach_to=EPISODE を保証すること（本メソッドは種別を判定しない）。
    /// </summary>
    private bool IsEpisodesEstimated(Series s)
    {
        if (!s.Episodes.HasValue) return false;
        var today = DateOnly.FromDateTime(DateTime.Now);
        return !s.EndDate.HasValue || s.EndDate.Value > today;
    }

    /// <summary>
    /// 関連シリーズ行（親 / 子・続編・併映）の期間表記を組み立てる共通ヘルパ。
    /// credit_attach_to=EPISODE のシリーズは継続中（end_date=null）に「〜」止め表記、
    /// SERIES のシリーズは単独 or 両端表記を返す。
    /// </summary>
    private string FormatRelatedPeriod(Series s)
    {
        return JpDateFormat.SeriesPeriod(s, SeriesClassifier.IsEpisodeAttaching(s, _ctx.SeriesKindByCode));
    }

    /// <summary>
    /// シリーズ一覧の複合行サブ情報用：プリキュア群を色付きバッジのリストに整形する。
    /// 表記はキャラクター正式名称（<c>characters.name</c>）を優先し、解決できないときのみ
    /// 変身後名義へフォールバックする。声優が登録されていれば「 (CV: ○○)」を後置する。
    /// バッジの地色はプリキュアマスタの <c>key_color</c>。文字色は地色の相対輝度（WCAG 定義）から
    /// 暗グレー／明グレーを自動で選び、どんな地色でも本文が読めるようにする。地色が未設定または
    /// 不正値（<c>#RRGGBB</c> 形式でない）のプリキュアは、インライン色を持たない中立バッジにする
    /// （CSS 既定の淡色フォールバックで描画される）。
    /// 0 件のときは空リストを返す（テンプレ側でプリキュア欄を出さない判定に使う）。
    /// </summary>
    /// <summary>
    /// 映画のカード用：プリキュアのバッジを行のまとまりにする。今までどおりの表記のバッジは 1 つのまとまり（普通に折り返す）、
    /// 略記のバッジは出身の TV シリーズごとに 1 つのまとまり（作品の切れ目でだけ改行する）。
    /// </summary>
    private static IReadOnlyList<PrecureBadgeLine> BuildPrecureBadgeLines(IReadOnlyList<SeriesPrecureDisplay> rows)
    {
        var lines = new List<PrecureBadgeLine>();
        var full = rows.Where(r => !r.Abbreviated).ToList();
        if (full.Count > 0) lines.Add(new PrecureBadgeLine { Abbreviated = false, Badges = BuildPrecureBadges(full) });
        foreach (var g in rows.Where(r => r.Abbreviated).GroupBy(r => r.HomeSeriesId))
            lines.Add(new PrecureBadgeLine { Abbreviated = true, Badges = BuildPrecureBadges(g.ToList()) });
        return lines;
    }

    /// <summary>「キュア」で始まらないプリキュアの略記（変身後の名前 → 略記）。</summary>
    private static readonly IReadOnlyDictionary<string, string> NonCurePrecureShortNames = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["シャイニールミナス"] = "ルミナス",
        ["ミルキィローズ"] = "ローズ",
    };

    /// <summary>映画の客演のプリキュアの略記：変身後の名前の頭の「キュア」を除く（「キュア」で始まらない名前は <see cref="NonCurePrecureShortNames"/>）。</summary>
    private static string AbbreviatePrecureName(string transformName)
    {
        if (transformName.StartsWith("キュア", StringComparison.Ordinal) && transformName.Length > 3) return transformName[3..];
        return NonCurePrecureShortNames.TryGetValue(transformName, out var shortName) ? shortName : transformName;
    }

    private static IReadOnlyList<PrecureBadge> BuildPrecureBadges(IReadOnlyList<SeriesPrecureDisplay> rows)
    {
        if (rows.Count == 0) return Array.Empty<PrecureBadge>();
        var badges = new List<PrecureBadge>(rows.Count);
        foreach (var r in rows)
        {
            // 表記：「変身前 / 変身後 / 変身後 2」の名義名を「 / 」連結（歌唱の表記と同じ変身前 → 変身後の順。
            // NULL・空の名義は除外）。すべて空のときのみ変身後名義へフォールバック。
            // 声優ありなら「 (CV: ○○)」を後置。characters.name は表記には用いない。
            string baseName = PrecureNaming.JoinAliasNames(
                r.PreTransformName, r.TransformName, r.Transform2Name);
            if (string.IsNullOrEmpty(baseName)) baseName = r.TransformName;
            // 略記（映画の客演のプリキュア）は変身後の名前から「キュア」を除いたもの
            string label = r.Abbreviated && !string.IsNullOrEmpty(r.TransformName)
                ? AbbreviatePrecureName(r.TransformName)
                : string.IsNullOrEmpty(r.VoiceActorName)
                    ? baseName
                    : $"{baseName} (CV: {r.VoiceActorName})";

            // 地色 → 文字色・ボーダー色を解決。未設定/不正値は空文字（テンプレ側で無装飾バッジ）。
            var (bg, fg, border) = KeyColorBadge.Resolve(r.KeyColor, r.KeyColorGradient);

            badges.Add(new PrecureBadge
            {
                CharacterId = r.CharacterId,
                Label = label,
                BackgroundColor = bg,
                TextColor = fg,
                BorderColor = border
            });
        }
        return badges;
    }

    /// <summary>
    /// 尺（run_time_seconds）を表示用ラベルに整形する。
    /// 仕様：
    /// <list type="bullet">
    ///   <item>NULL / 0 以下 → 空文字</item>
    ///   <item>1 分以上 → "{M}分{SS}秒"（秒は 2 桁ゼロ詰めで「1分05秒」のように揃える、ちょうど 1 分は "1分00秒"）</item>
    ///   <item>1 分未満 → "{S}秒"（ゼロ詰めなし）</item>
    /// </list>
    /// シリーズ基本情報の「1 話あたりの尺」セルと、合同盤親映画の子作品行 RuntimeLabel で共通利用する。
    /// </summary>
    /// <summary>
    /// 年度順タブの段を組む。プリキュアの年度は TV シリーズの放送開始から次の TV シリーズの放送開始の前日まで（2 月〜翌 1 月）なので、
    /// 各作品を「放送開始・公開日がその日以降で最後の TV シリーズ」の年度に入れる（最初の TV より前の作品は最初の年度）。
    /// 年度の名前は TV シリーズの放送開始の年（「2004年度」）。段の中は放送開始・公開日の順（同じ日なら TV → 映画 → そのほか）。
    /// 項目の区分（<see cref="SeriesYearItem.Group"/>）は年度順タブの ON/OFF ボタンの単位で、tv / movie（秋映画）/ spring（春映画）/ spinoff（大人向け・ショート・イベント・スピンオフ）。
    /// </summary>
    private IReadOnlyList<SeriesYearGroup> BuildYearGroups(
        IReadOnlyList<TvSeriesRow> tvRows, IReadOnlyList<MovieSeriesRow> movieRows,
        IReadOnlyList<TvSeriesRow> otonaRows, IReadOnlyList<TvSeriesRow> shortRows,
        IReadOnlyList<TvSeriesRow> eventRows, IReadOnlyList<TvSeriesRow> spinOffRows)
    {
        var bySlug = _ctx.Series.GroupBy(s => s.Slug, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var tvStarts = _ctx.Series.Where(s => string.Equals(s.KindCode, "TV", StringComparison.Ordinal))
            .OrderBy(s => s.StartDate).ThenBy(s => s.SeriesId).ToList();
        if (tvStarts.Count == 0) return Array.Empty<SeriesYearGroup>();

        var items = new List<(DateOnly Date, int Order, SeriesYearItem Item)>();
        void Add(string slug, int order, SeriesYearItem item)
        {
            if (bySlug.TryGetValue(slug, out var s)) items.Add((s.StartDate, order, item));
        }
        foreach (var r in tvRows) Add(r.Slug, 0, new SeriesYearItem { Group = "tv", Tv = r });
        foreach (var r in movieRows)
            Add(r.Slug, 1, new SeriesYearItem { Group = r.SeasonBadgeClass == "movie-badge-spring" ? "spring" : "movie", Movie = r });
        foreach (var r in otonaRows.Concat(shortRows).Concat(eventRows).Concat(spinOffRows))
            Add(r.Slug, 2, new SeriesYearItem { Group = "spinoff", Simple = r });

        var groups = new List<SeriesYearGroup>();
        foreach (var g in items
            .GroupBy(x => tvStarts.LastOrDefault(t => t.StartDate <= x.Date) ?? tvStarts[0])
            .OrderBy(g => g.Key.StartDate))
        {
            groups.Add(new SeriesYearGroup
            {
                YearLabel = $"{g.Key.StartDate.Year}年度",
                Anchor = $"year-{g.Key.StartDate.Year}",
                Items = g.OrderBy(x => x.Date).ThenBy(x => x.Order).Select(x => x.Item).ToList()
            });
        }
        return groups;
    }

    /// <summary>
    /// 映画カードの上映時間の表示（本体と、同じ行に続けて添える補足）。
    /// 本体は長編（親の映画だけ）の尺「m分ss秒」。併映のある映画は、補足に「(上映総尺 m分ss秒)」（長編＋全併映）を添える
    /// （併映の尺が未登録なら補足なし）。
    /// 子がすべて SEGMENT の 3 本立て（親が自分の本編を持たないまとまり）は、親の上映時間（番組全体）か子の合計を本体にし、補足は出さない。
    /// </summary>
    private static (string Main, string Sub) BuildMovieRuntimeLabels(Series parent, IReadOnlyList<Series> children)
    {
        string Fmt(int sec) => FormatRuntimeSeconds((uint)sec);
        if (children.Count == 0)
            return (FormatRuntimeSeconds(parent.RunTimeSeconds), "");

        bool childrenKnown = children.All(c => c.RunTimeSeconds.HasValue);
        int childrenSum = childrenKnown ? children.Sum(c => (int)c.RunTimeSeconds!.Value) : 0;
        bool umbrella = children.All(c => string.Equals(c.RelationToParent, "SEGMENT", StringComparison.Ordinal));
        if (umbrella)
        {
            int? total = parent.RunTimeSeconds is ushort whole ? (int)whole : childrenKnown ? childrenSum : null;
            return (total is int t ? Fmt(t) : "", "");
        }
        if (parent.RunTimeSeconds is not ushort main) return ("", "");
        if (!childrenKnown) return (Fmt((int)main), "");
        return (Fmt((int)main), $"(上映総尺 {Fmt((int)main + childrenSum)})");
    }

    private static string FormatRuntimeSeconds(uint? sec)
    {
        if (!sec.HasValue || sec.Value == 0) return "";
        int total = (int)sec.Value;
        int m = total / 60;
        int s = total % 60;
        if (m > 0) return $"{m}分{s:D2}秒";
        return $"{s}秒";
    }

    /// <summary>映画系シリーズ判定。MOVIE（秋映画）／SPRING（春映画）／MOVIE_SHORT（秋映画併映短編）の 3 種。 一覧の映画セクションでまとめて扱う対象になる （親としての映画＝MOVIE/SPRING、子としての映画＝MOVIE_SHORT）。</summary>
    private static bool IsMovieKind(string kindCode)
        => string.Equals(kindCode, "MOVIE",       StringComparison.Ordinal)
        || string.Equals(kindCode, "SPRING",      StringComparison.Ordinal)
        || string.Equals(kindCode, "MOVIE_SHORT", StringComparison.Ordinal);

    /// <summary>シーズンバッジの CSS クラス名を返す。</summary>
    private static string GetSeasonBadgeClass(string kindCode) => kindCode switch
    {
        "MOVIE"  => "movie-badge-fall",
        "SPRING" => "movie-badge-spring",
        _        => string.Empty
    };

    /// <summary>シーズンバッジに表示するラベル文字列。MOVIE→「秋映画」、SPRING→「春映画」。</summary>
    private static string GetSeasonBadgeLabel(string kindCode) => kindCode switch
    {
        "MOVIE"  => "秋映画",
        "SPRING" => "春映画",
        _        => string.Empty
    };

    /// <summary><c>/series/</c> の索引ページ。TV / 映画 / スピンオフ の 3 セクション構成。</summary>
    private void GenerateIndex()
    {
        // TV シリーズだけを抽出（放送順）。
        var tvRows = BuildSimpleRowsByKind("TV");

        // 映画セクションの「子作品」候補は kind_code='MOVIE_SHORT' のみ。
        var movieShortByParent = _ctx.Series
            .Where(s => s.KindCode == "MOVIE_SHORT" && s.ParentSeriesId.HasValue)
            .GroupBy(s => s.ParentSeriesId!.Value)
            .ToDictionary(
                g => g.Key,
                g => g
                    .OrderBy(c => c.SeqInParent ?? byte.MaxValue)
                    .ThenBy(c => c.SeriesId)
                    .ToList());

        // 映画セクションの「親作品」候補は kind_code IN ('MOVIE','SPRING') 全て。
        var movieRows = _ctx.Series
            .Where(s => s.KindCode == "MOVIE" || s.KindCode == "SPRING")
            .OrderBy(s => s.StartDate)
            .ThenBy(s => s.SeriesId)
            .Select(m =>
            {
                var children = movieShortByParent.TryGetValue(m.SeriesId, out var kids)
                    ? kids
                    : new List<Series>();

                // 上映時間。長編（親の映画だけ）の尺を出し、併映のある映画は続けて「(上映総尺 …)」（長編＋全併映。どれかが未登録なら出さない）を添える。
                // 子がすべて SEGMENT の 3 本立ては、親に入れた上映時間（番組全体）か子の合計を尺として出す。
                var (runtimeLabel, runtimeSubLabel) = BuildMovieRuntimeLabels(m, children);
                // 左のもくじの子の行のラベル（上の段のシリーズ名の部分と下の段の副題）
                var (navPrefix, navMain) = MovieNavTitle.Split(m, _ctx.SeriesById);

                return new MovieSeriesRow
                {
                    Slug = m.Slug,
                    Title = m.Title,
                    NavYear = m.StartDate.Year.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    NavLabel = navMain,
                    NavPrefix = navPrefix,
                    Period = JpDateFormat.SeriesPeriod(m, ongoing: false),
                    SeasonBadgeClass = GetSeasonBadgeClass(m.KindCode),
                    SeasonBadgeLabel = GetSeasonBadgeLabel(m.KindCode),
                    RuntimeLabel = runtimeLabel,
                    RuntimeSubLabel = runtimeSubLabel,
                    // その映画に出たプリキュア（クレジットの声の出演から）。TV のカードと同じバッジで、略記は作品ごとに 1 行。
                    PrecureLines = BuildPrecureBadgeLines(GetPrecureRows(m.SeriesId)),
                    // 親映画のメインスタッフサマリ。子作品（MOVIE_SHORT）のスタッフは親カードに混ぜず、
                    // 子作品の行に子作品自身の SERIES-attached クレジットから集計したものを出す。
                    KeyStaffSummary = GetKeyStaffSummary(m.SeriesId),
                    Children = children
                        .Select(c => new RelatedSeriesRow
                        {
                            Slug = c.Slug,
                            Title = c.Title,
                            KindLabel = LookupKindLabel(c),
                            // 公開日は親映画と同じ運用のため、子作品行では出さない（カラム自体は空）。
                            Period = "",
                            // 子作品単体の尺を親と同じ尺カラム位置に出す。
                            // run_time_seconds 未登録（NULL）の子は空文字でセル空表示。
                            RuntimeLabel = FormatRuntimeSeconds(c.RunTimeSeconds),
                            // 行の頭の札：併映（COFEATURE）は「併映」、3 本立ての各作品（SEGMENT）は「同時上映」
                            RelationBadgeLabel = string.Equals(c.RelationToParent, "SEGMENT", StringComparison.Ordinal) ? "同時上映" : "併映",
                            // 子作品（併映短編）に出たプリキュア（クレジットの声の出演から。親が TV ではないので略記）
                            PrecureLines = BuildPrecureBadgeLines(GetPrecureRows(c.SeriesId)),
                            // 子作品（併映短編）自身のメインスタッフ。子作品自身の行の役職で集計する。
                            KeyStaffSummary = GetKeyStaffSummary(c.SeriesId)
                        })
                        .ToList()
                };
            })
            .ToList();

        // スピンオフ系セクション。
        // 映画セクションの下に OTONA → SHORT → EVENT → SPIN-OFF の順で並べる。
        // 各セクション内では放送開始日（または公開日）昇順 → series_id 昇順でタイブレーク。
        // 行 DTO は TV と共通の TvSeriesRow を流用（表形式・連番付与スタイルが同じため）。
        // 空のセクションはテンプレ側で表示自体を省略するので、ここでは件数を絞らず素直に kind_code で分けるだけでよい。
        var otonaRows    = BuildSimpleRowsByKind("OTONA");
        var shortRows    = BuildSimpleRowsByKind("SHORT");
        var eventRows    = BuildSimpleRowsByKind("EVENT");
        var spinOffRows  = BuildSimpleRowsByKind("SPIN-OFF");

        // 年度順タブ：同じ年度（TV シリーズの放送開始〜次の TV シリーズの放送開始の前日）の作品を 1 段にまとめる。
        var yearGroups = BuildYearGroups(tvRows, movieRows, otonaRows, shortRows, eventRows, spinOffRows);

        var content = new SeriesIndexModel
        {
            YearGroups = yearGroups,
            TvSeries = tvRows,
            MovieSeries = movieRows,
            OtonaSeries = otonaRows,
            ShortSeries = shortRows,
            EventSeries = eventRows,
            SpinOffSeries = spinOffRows,
            TotalCount = _ctx.Series.Count,
            MovieShortCount = _ctx.Series.Count(SeriesClassifier.IsMovieShortChild)
        };
        // meta description の作品数は公開の単位で数える（同時上映の短編は親の映画と 1 つに数え、重ねない）。
        int releaseCount = _ctx.Series.Count - _ctx.Series.Count(SeriesClassifier.IsMovieShortChild);
        int spinOffCount = _ctx.Series.Count(SeriesClassifier.IsSpinOff);
        int movieShortCount = _ctx.Series.Count(SeriesClassifier.IsMovieShortChild);
        var layout = new LayoutModel
        {
            PageTitle = "歴代プリキュアシリーズ",
            // カードの数は区分ごと（TV・映画・スピンオフ）に出し、合計は出さない。数は区分ごとの行数から採る。
            OgCard = new OgCardSpec(Kicker: "", Title: "歴代プリキュアシリーズ")
            {
                // カードのリード文（どんなページか。数の代わり、または数の下に添える）。
                // ページの冒頭文（series-index.sbn の .lead）と同じ文。数だけはページ側で添える。
                Subtitle = "初代から最新作まで、TV シリーズ・映画・スピンオフ大集合",
                Badges = new[]
                {
                    new OgCardBadge("TV", $"{tvRows.Count}作"),
                    new OgCardBadge("映画", $"{movieRows.Count}作"),
                    new OgCardBadge("スピンオフ", $"{spinOffCount}作")
                }
            },
            // ページの冒頭文（series-index.sbn の .lead）と同じ文。
            MetaDescription = $"初代から最新作まで、TV シリーズ・映画・スピンオフ {_ctx.Series.Count} 作品"
                + (movieShortCount > 0 ? $"（同時上映の短編 {movieShortCount} 本を含む）" : ""),
            // 一覧の構造化データ（ItemList）：全作品を放送開始・公開の順に、作品のページの URL と正式タイトルで。
            JsonLd = ItemListJsonLd.Build(_ctx.Config.BaseUrl, "歴代プリキュアシリーズ",
                _ctx.Series.OrderBy(s => s.StartDate).ThenBy(s => s.SeriesId).Select(s => (PathUtil.SeriesUrl(s.Slug), s.Title))),
            Breadcrumbs = new[]
            {
                new BreadcrumbItem { Label = "ホーム", Url = "/" },
                new BreadcrumbItem { Label = "歴代プリキュアシリーズ", Url = "" }
            }
        };
        _page.RenderAndWrite("/series/", "series", "series-index.sbn", content, layout);
    }

    /// <summary>
    /// シリーズ詳細の「前作 / 次作」ナビ用に、同じ系列の前後シリーズを引く。
    /// <list type="bullet">
    ///   <item>TV シリーズ（<c>TV</c>）：TV シリーズ同士だけを放送開始日順につなぐ。
    ///         スピンオフ（OTONA / SHORT / SPIN-OFF）は系列が別なので混ぜない。</item>
    ///   <item>映画（<c>MOVIE</c> / <c>SPRING</c>）：秋映画と春映画を公開日順の 1 本の列としてつなぐ。
    ///         併映短編（MOVIE_SHORT）は同日公開で本編と重なるうえ個別ページを持たないため列から外す。</item>
    ///   <item>それ以外（イベント等）：前後を持たない。</item>
    /// </list>
    /// 同日に複数作品が並ぶ場合は series_id 昇順で安定させる。
    /// </summary>
    private (Series? Prev, Series? Next) FindPrevNextSeries(Series s)
    {
        string[] chainKinds = s.KindCode switch
        {
            "TV" => new[] { "TV" },
            "MOVIE" or "SPRING" => new[] { "MOVIE", "SPRING" },
            _ => Array.Empty<string>()
        };
        if (chainKinds.Length == 0) return (null, null);

        var chain = _ctx.Series
            .Where(x => chainKinds.Contains(x.KindCode, StringComparer.Ordinal))
            .OrderBy(x => x.StartDate)
            .ThenBy(x => x.SeriesId)
            .ToList();

        int idx = chain.FindIndex(x => x.SeriesId == s.SeriesId);
        if (idx < 0) return (null, null);
        return (idx > 0 ? chain[idx - 1] : null,
                idx < chain.Count - 1 ? chain[idx + 1] : null);
    }

    /// <summary><c>/series/{slug}/</c> 個別シリーズページ。</summary>
    private async Task GenerateDetailAsync(Series s, CancellationToken ct)
    {
        bool hasEpisodes = false;
        if (_ctx.SeriesKindByCode.TryGetValue(s.KindCode, out var kind))
        {
            hasEpisodes = string.Equals(kind.CreditAttachTo, "EPISODE", StringComparison.Ordinal);
        }

        var (prevSeries, nextSeries) = FindPrevNextSeries(s);

        var eps = _ctx.EpisodesBySeries.TryGetValue(s.SeriesId, out var list) ? list : Array.Empty<Episode>();
        var epRows = new List<EpisodeIndexRow>();
        if (hasEpisodes)
        {
            // 役職マスタは BuildContext で事前展開済み（role_code → Role）。
            _roleMap ??= _ctx.RoleByCode;

            foreach (var e in eps.OrderBy(x => x.SeriesEpNo))
            {
                var staff = ExtractStaffSummary(e.EpisodeId, s.SeriesId);
                // stage B-6：ルビ付きサブタイトル HTML を流すが、シリーズ詳細のエピソード一覧では
                // 1 行表示にしたいので、データ内の改行表現 <br>（および念のため <br/>・<br />）を
                // 半角スペースへ置換する。ルビ要素（<ruby><rt>...</rt></ruby>）はインライン要素なので、
                // 改行を抜いても表示は崩れず、サブタイトル全体が 1 行で並ぶ。
                var titleRichRaw = e.TitleRichHtml ?? "";
                var titleRichInline = System.Text.RegularExpressions.Regex.Replace(
                    titleRichRaw,
                    @"<br\s*/?\s*>",
                    " ",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var revealAt = SubtitleGuardRenderer.RevealAtFor(e.EpisodeId, _ctx.SubtitleRevealAtByEpisodeId);
                epRows.Add(new EpisodeIndexRow
                {
                    SeriesEpNo = e.SeriesEpNo,
                    TitleDisplayHtml = SubtitleGuardRenderer.BuildEpisodeRowTitleHtml(titleRichInline, e.TitleText, revealAt, e.MagazineSubtitleStatus),
                    OnAirDate = JpDateFormat.BroadcastDotDate(e.OnAirAt),
                    EpisodeUrl = PathUtil.EpisodeUrl(s.Slug, e.SeriesEpNo),
                    // 札は作品の表の行の順・行の色。絵コンテと演出が同一人物（PERSON エントリのキー集合が一致 + どちらも非空）のときは、
                    // 2 つの役職を並べた 1 つの札（名前は 1 回）になっている。同一性判定は集合比較で行う。
                    StaffBadges = staff.Badges
                });
            }
        }

        // ぷちきゅあ（話・動画・概要欄のスタッフを専用の表に持つ作品）。放送の話の表には話が無いので、
        // エピソード一覧とスタッフは専用の索引から組む。どの数にも入れない。
        var petitcureEpisodeRows = PetitcureSectionBuilder.BuildEpisodeRows(_ctx, s.SeriesId);
        var petitcureLatest = PetitcureSectionBuilder.LatestVideo(_ctx, s.SeriesId);
        var petitcureStaffLines = PetitcureSectionBuilder.BuildStaffLines(_ctx, s.SeriesId);

        // 関連シリーズ（自分が親で、配下にいる作品）を 2 つのカテゴリに分ける。
        if (_relationKindReverseLabelMapCache is null || _relationKindForwardLabelMapCache is null)
        {
            var allRelKinds = await _seriesRelationKindsRepo.GetAllAsync(ct).ConfigureAwait(false);
            _relationKindForwardLabelMapCache = allRelKinds.ToDictionary(
                k => k.RelationCode,
                k => k.NameJa ?? "",
                StringComparer.Ordinal);
            _relationKindReverseLabelMapCache = allRelKinds.ToDictionary(
                k => k.RelationCode,
                k => k.NameJaReverse ?? "",
                StringComparer.Ordinal);
        }
        var relatedWorks = new List<RelatedSeriesRow>();
        // 1) 自身の親があれば、先頭に親を 1 件加える。バッジは name_ja（子→親方向）で表示。
        //    自身の RelationToParent コードを使って親に対する「子から見た関係名」を引く。
        if (s.ParentSeriesId is int pidForRelated
            && _ctx.SeriesById.TryGetValue(pidForRelated, out var parentForRelated))
        {
            relatedWorks.Add(new RelatedSeriesRow
            {
                Slug = parentForRelated.Slug,
                Title = parentForRelated.Title,
                KindLabel = LookupKindLabel(parentForRelated),
                Period = FormatRelatedPeriod(parentForRelated),
                RelationCode = s.RelationToParent ?? "",
                RelationLabelJa = (!string.IsNullOrEmpty(s.RelationToParent)
                    && _relationKindReverseLabelMapCache.TryGetValue(s.RelationToParent, out var parentLbl))
                    ? parentLbl
                    : ""
            });
        }
        // 2) 自身の子（自分が親に当たる全件）を公開日昇順で追加。バッジは name_ja_reverse（親→子方向）。
        var allRelated = _ctx.Series
            .Where(x => x.ParentSeriesId == s.SeriesId)
            .OrderBy(x => x.StartDate)
            .ToList();
        relatedWorks.AddRange(allRelated.Select(x => new RelatedSeriesRow
        {
            Slug = x.Slug,
            Title = x.Title,
            KindLabel = LookupKindLabel(x),
            Period = FormatRelatedPeriod(x),
            RelationCode = x.RelationToParent ?? "",
            RelationLabelJa = (!string.IsNullOrEmpty(x.RelationToParent)
                && _relationKindForwardLabelMapCache.TryGetValue(x.RelationToParent, out var childLbl))
                ? childLbl
                : ""
        }));

        // 親シリーズへのリンク。自分が子作品（続編 TV・映画・同時上映の短編など）の場合に、親への戻るリンクとして使う。
        RelatedSeriesRow? parent = null;
        if (s.ParentSeriesId is int pid && _ctx.SeriesById.TryGetValue(pid, out var p))
        {
            parent = new RelatedSeriesRow
            {
                Slug = p.Slug,
                Title = p.Title,
                KindLabel = LookupKindLabel(p),
                Period = FormatRelatedPeriod(p)
            };
        }

        // シリーズ詳細の基本情報・エピソード一覧見出し用の期間／話数。
        // credit_attach_to=EPISODE（TV/SPIN-OFF/OTONA/SHORT）は終了日未確定なら「〜」止め期間表記、
        // credit_attach_to=SERIES（MOVIE/MOVIE_SHORT/SPRING/EVENT）は開始日単独 or 両端表記。
        bool episodeAttaching = SeriesClassifier.IsEpisodeAttaching(s, _ctx.SeriesKindByCode);
        string seriesPeriod = JpDateFormat.SeriesPeriod(s, episodeAttaching);
        // 「期間」見出しラベルもクレジット添付方針で切り替え：エピソード単位なら「期間」、
        // シリーズ単位（映画系・イベント）なら単一時点なので「公開」とだけ出す。
        string periodLabel = episodeAttaching ? "期間" : "公開";
        // 尺の見出しラベルも同様に切り替え：エピソード単位なら「1 話あたりの尺」、
        // 映画系は 1 本ものなので「上映時間」。
        string runTimeLabel = episodeAttaching ? "1 話あたりの尺" : "上映時間";
        // 実話数が総話数に満たない継続中シリーズは「（見込）」を別 span 用注記として保持。
        // 終了日が確定済みのときのみ期間側へ注記（継続中は期間が「〜」止めなので総話数側のみ）。
        bool seriesEstimated = episodeAttaching && IsEpisodesEstimated(s);
        // EpisodeSection の総話数ラベル：マスタ値があれば「全 N 話」、無い場合は
        // 「継続中で総話数未確定」（episodeAttaching かつ EndDate=null）ならブランク、
        // それ以外（完結だが総話数マスタ未入力等）は登録済み実話数のフォールバック。
        string episodeSectionTotalLabel;
        if (s.Episodes.HasValue)
        {
            episodeSectionTotalLabel = $"全 {s.Episodes.Value} 話";
        }
        else if (episodeAttaching && !s.EndDate.HasValue)
        {
            episodeSectionTotalLabel = "";
        }
        else
        {
            episodeSectionTotalLabel = $"{epRows.Count} 話";
        }

        // Amazon Prime Video 配信リンクは ASIN + 現行アソシエイトタグから生成する。
        // 旧来の amazon_prime_distribution_url（フル URL / amzn.to 短縮リンク）は使わず、
        // /gp/video/detail/{ASIN}/?tag=... の形に統一する（タグの一元管理。短縮リンクの旧タグ混入も解消）。
        // ASIN 未登録のシリーズはリンクを出さない（空文字）。
        string amazonPrimeVideoUrl = "";
        if (!string.IsNullOrWhiteSpace(s.AmazonPrimeVideoAsin))
        {
            amazonPrimeVideoUrl = "https://www.amazon.co.jp/gp/video/detail/" + Uri.EscapeDataString(s.AmazonPrimeVideoAsin) + "/";
            string amazonTag = _ctx.Config.AmazonAssociateTag ?? "";
            if (amazonTag.Length > 0) amazonPrimeVideoUrl += "?tag=" + Uri.EscapeDataString(amazonTag);
        }

        var seriesView = new SeriesDetailView
        {
            Slug = s.Slug,
            Title = s.Title,
            TitleKana = s.TitleKana ?? "",
            TitleEn = s.TitleEn ?? "",
            KindLabel = LookupKindLabel(s),
            Period = seriesPeriod,
            PeriodLabel = periodLabel,
            PeriodEstimateNote = JpDateFormat.PeriodIsEstimated(s, seriesEstimated, DateOnly.FromDateTime(DateTime.Now)) ? EstimateNote : "",
            Episodes = s.Episodes?.ToString() ?? "",
            EpisodesEstimateNote = (seriesEstimated && s.Episodes.HasValue) ? EpisodesEstimateSuffix : "",
            RunTimeSeconds = FormatRuntimeSeconds(s.RunTimeSeconds),
            RunTimeLabel = runTimeLabel,            ToeiAnimOfficialSiteUrl = s.ToeiAnimOfficialSiteUrl ?? "",
            ToeiAnimLineupUrl = s.ToeiAnimLineupUrl ?? "",
            AbcOfficialSiteUrl = s.AbcOfficialSiteUrl ?? "",
            AmazonPrimeDistributionUrl = amazonPrimeVideoUrl,
            YoutubeTrailerId = YoutubeUtil.ExtractId(s.YoutubeTrailerUrl),
            HasEpisodeList = hasEpisodes,
            // エピソード一覧を /episodes/ ランディングと同一の episodes-index-section
            // 構造で描画するための見出し情報（単一シリーズなのでセクションは 1 個）。
            EpisodeSectionStartYearLabel = s.StartDate.Year.ToString(),
            EpisodeSectionPeriod = seriesPeriod,
            EpisodeSectionPeriodEstimateNote = JpDateFormat.PeriodIsEstimated(s, seriesEstimated, DateOnly.FromDateTime(DateTime.Now)) ? EstimateNote : "",
            EpisodeSectionTotalLabel = episodeSectionTotalLabel,
            EpisodeSectionTotalEstimateNote = (seriesEstimated && s.Episodes.HasValue) ? EstimateNote : ""
        };
        seriesView.HasExternalUrls =
            seriesView.ToeiAnimOfficialSiteUrl.Length > 0 ||
            seriesView.ToeiAnimLineupUrl.Length > 0 ||
            seriesView.AbcOfficialSiteUrl.Length > 0 ||
            seriesView.AmazonPrimeDistributionUrl.Length > 0;

        // メインスタッフセクション。
        var keyStaffSections = await BuildMainStaffSectionsAsync(s, eps, ct).ConfigureAwait(false);
        // 本編クレジットの無いぷちきゅあは、YouTube の動画の概要欄のスタッフからメインスタッフを組む（役職詳細へはリンクしない）。
        if (keyStaffSections.Count == 0)
        {
            keyStaffSections = PetitcureSectionBuilder.BuildKeyStaff(_ctx, s.SeriesId)
                .Select(line => new KeyStaffSection
                {
                    RoleLabel = line.RoleLabel,
                    BadgeColor = line.Color,
                    BadgeStyle = RoleBadgeColor.InlineStyle(line.Color),
                    Members = line.Members
                        .Select(m => new MainStaffRow { PersonId = m.PersonId, FullName = m.Name, AffiliationLabel = m.AffiliationLabel, RangeLabel = m.RangeLabel })
                        .ToList()
                })
                .ToList();
        }
        MarkSharedKeyStaffNames(keyStaffSections);
        var keyStaffCounts = BuildMovieKeyStaffCounts(s, keyStaffSections);

        // 当該シリーズに紐付くプリキュア一覧。
        // 表示行は事前にキャッシュ化された SeriesPrecureDisplay を SeriesPrecureRow に詰め替える
        // （DTO 分離はテンプレ用と内部用で同じ形でも責務を明確に分けるため）。
        var precureRows = GetPrecureRows(s.SeriesId)
            .Select(p => new SeriesPrecureRow
            {
                CharacterId = p.CharacterId,
                TransformName = p.TransformName,
                PreTransformName = p.PreTransformName,
                VoiceActorName = p.VoiceActorName,
                VoiceActorPersonId = p.VoiceActorPersonId,
                SwatchBackground = KeyColorBadge.SwatchBackground(p.KeyColor, p.KeyColorGradient)
            })
            .ToList();

        // 映画作品の BGM リスト。映画系シリーズ（MOVIE / MOVIE_SHORT / SPRING / EVENT）の
        var movieBgmRows = new List<MovieBgmCueRow>();
        if (IsMovieKind(s.KindCode) || string.Equals(s.KindCode, "EVENT", StringComparison.Ordinal))
        {
            var cues = await _movieBgmCuesRepo.GetBySeriesAsync(s.SeriesId, ct).ConfigureAwait(false);
            if (cues.Count > 0)
            {
                // track_content_kinds の和名辞書（kind_code → name_ja）。
                var kindNameByCode = new Dictionary<string, string>(StringComparer.Ordinal);
                var kinds = await _trackContentKindsRepo.GetAllAsync(ct).ConfigureAwait(false);
                foreach (var k in kinds) kindNameByCode[k.KindCode] = k.NameJa;

                foreach (var c in cues)
                {
                    movieBgmRows.Add(new MovieBgmCueRow
                    {
                        Seq = c.Seq,
                        SubSeq = c.SubSeq,
                        MNo = c.MNo ?? "",
                        KindLabel = kindNameByCode.TryGetValue(c.ContentKindCode, out var kn)
                            ? kn : c.ContentKindCode,
                        Title = c.Title ?? "",
                        IsUnused = c.IsUnused,
                        IsMissing = c.IsMissing,
                    });
                }
            }
        }

        // 主題歌・挿入歌を取得 → ThemeSongRowBuilder で表示用 HTML に展開。
        // 引き当て元はシリーズ種別で分かれる：
        //   - 映画系列（series_kinds.credit_attach_to='SERIES'）……series_theme_songs をそのまま使う
        //   - エピソードを持つ系列（同 'EPISODE'：TV / SPIN-OFF / OTONA / SHORT）
        //     ……episode_theme_songs をシリーズ単位に集約し、使用話数を範囲ラベルとして添える
        //   - 話を専用の表に持つ作品（ぷちきゅあ）……放送の話が無いので、映画系列と同じく series_theme_songs を使う
        // 後者は BuildContext.ThemeSongsByEpisode（SiteDataLoader が全件展開済み）だけで完結するので
        // DB 往復は発生しない。
        IReadOnlyList<ThemeSongDescriptor> themeDescriptors;
        if (hasEpisodes && petitcureEpisodeRows.Count == 0)
        {
            themeDescriptors = ThemeSongSeriesAggregator.Build(eps, _ctx.ThemeSongsByEpisode);
        }
        else
        {
            // series_theme_songs はシリーズ詳細ページごとに GetBySeriesAsync を発火せず、
            // 初回に 1 度だけ全件ロードして series_id 単位の辞書（is_broadcast_only, seq 昇順 ＝
            // per-series 取得と同一の並び）にグルーピングして使い回す。
            if (_seriesThemeSongsBySeriesCache is null)
            {
                _seriesThemeSongsBySeriesCache = (await _seriesThemeSongsRepo.GetAllAsync(ct).ConfigureAwait(false))
                    .GroupBy(t => t.SeriesId)
                    .ToDictionary(g => g.Key, g => (IReadOnlyList<SeriesThemeSong>)g.ToList());
            }
            var seriesThemes = _seriesThemeSongsBySeriesCache.TryGetValue(s.SeriesId, out var cachedSeriesThemes)
                ? cachedSeriesThemes
                : Array.Empty<SeriesThemeSong>();
            // その作品で流れたサイズが入っている行は、そのサイズの札と同じサイズの配信音源の再生ボタンを出す
            // （話数は添えないので、サイズごとの話数は空で渡す）。サイズの指定が無い行は、録音ごとに選んだ音源の
            // ボタンを 1 つ出す（流れたサイズとは限らない音源の扱い）。
            themeDescriptors = seriesThemes
                .Select(t => string.IsNullOrEmpty(t.SongSizeVariantCode)
                    ? new ThemeSongDescriptor(
                        t.SongRecordingId, t.ThemeKind, t.Seq, t.IsBroadcastOnly, t.UsageActuality)
                    : new ThemeSongDescriptor(
                        t.SongRecordingId, t.ThemeKind, t.Seq, t.IsBroadcastOnly, t.UsageActuality,
                        SizeVariantCodes: new string?[] { t.SongSizeVariantCode },
                        SizeEpisodeNos: new Dictionary<string, IReadOnlyCollection<int>>()))
                .ToList();
        }
        var themeRows = await _themeSongRowBuilder.BuildAsync(themeDescriptors, ct).ConfigureAwait(false);

        // SERIES スコープのクレジット階層を取得 → 各クレジットを CreditTreeRenderer で HTML 化。
        // 映画系列（MOVIE / MOVIE_SHORT / SPRING / EVENT）の OP/ED 等のクレジットがここに乗る。
        // TV 系列（series_kinds.credit_attach_to=EPISODE）では基本的に 0 件だが、シリーズ全体に紐付く
        // クレジット（特典ディスク用クレジット等）が稀に存在する可能性もあるため、種別を問わず描画する。
        if (_creditKindLabelMap is null)
        {
            var allKinds = await _creditKindsRepo.GetAllAsync(ct).ConfigureAwait(false);
            _creditKindLabelMap = allKinds.ToDictionary(k => k.KindCode, k => k.NameJa, StringComparer.Ordinal);
        }
        // SERIES スコープのクレジット行は SiteDataLoader が全件ロード済み（is_deleted=0）の辞書から引く
        // （EPISODE スコープのクレジットは series_id を持たない運用のため、旧 GetBySeriesAsync と同一の行集合になる）。
        // 描画は全版（本放送版を含む）の辞書から引く。
        var seriesCredits = (_ctx.CreditsBySeriesForDisplay.TryGetValue(s.SeriesId, out var cachedSeriesCredits)
                ? cachedSeriesCredits
                : (IReadOnlyList<Credit>)Array.Empty<Credit>())
            .Where(c => !c.IsDeleted)
            .OrderBy(c => c.CreditSeq)
            .ThenBy(c => c.CreditId)
            .ToList();
        var creditBlocks = new List<SeriesCreditBlockView>();
        foreach (var c in seriesCredits)
        {
            string html = await _creditRenderer.RenderAsync(c, _ctx.Logger, ct).ConfigureAwait(false);
            creditBlocks.Add(new SeriesCreditBlockView
            {
                CreditKindLabel = EpisodeGenerator.CreditHeadingLabel(c, _creditKindLabelMap),
                Html = html
            });
        }

        // 劇伴一覧へのボタン。劇伴一覧ページは劇伴が登録されたシリーズにだけあるので、
        // 自作品に劇伴があれば自作品の分、単独ページを持たない同時上映の短編に劇伴があればその分を公開日順に並べる
        // （3 本立ての映画のように、劇伴が短編ごとに分かれている作品があるため）。続編の TV など単独ページを
        // 持つ子作品は、それぞれのページに自分の劇伴一覧ボタンがあるのでここには並べない。
        var bgmLinks = new List<BgmLinkRow>();
        if (_ctx.HasBgmPage(s.SeriesId))
            bgmLinks.Add(new BgmLinkRow { Url = PathUtil.BgmsForSeriesUrl(s.Slug), Title = s.Title });
        foreach (var child in allRelated)
        {
            if (SeriesClassifier.IsMovieShortChild(child) && _ctx.HasBgmPage(child.SeriesId))
                bgmLinks.Add(new BgmLinkRow { Url = PathUtil.BgmsForSeriesUrl(child.Slug), Title = child.Title });
        }

        var content = new SeriesDetailModel
        {
            Series = seriesView,
            ShopSeriesId = _ctx.ShopSeriesIds.Contains(s.SeriesId) ? s.SeriesId : 0,
            RelatedArticles = BuildRelatedArticles(s),
            BgmLinks = bgmLinks,
            Episodes = epRows,
            PetitcureEpisodes = petitcureEpisodeRows,
            PetitcureLatestVideoId = petitcureLatest?.VideoId ?? "",
            PetitcureLatestVideoTitle = petitcureLatest?.TitleText ?? "",
            PetitcureStaff = petitcureStaffLines,
            PetitcureScheduleLabel = PetitcureSectionBuilder.ScheduleLabel(_ctx, s.SeriesId),
            RelatedWorks = relatedWorks,
            Parent = parent,
            KeyStaffSections = keyStaffSections,
            KeyStaffCounts = keyStaffCounts,
            // プリキュアの欄は TV 系（話を持つ作品）だけに出す。映画系はクレジットの声の出演で足りるので欄を出さない
            // （一覧は説明文と構造化データの出演者には使う）。
            Precures = hasEpisodes ? precureRows : Array.Empty<SeriesPrecureRow>(),
            MovieBgmCues = movieBgmRows,
            ThemeSongs = themeRows,
            CreditBlocks = creditBlocks,
            PrevUrl = prevSeries is null ? "" : PathUtil.SeriesUrl(prevSeries.Slug),
            PrevLabel = prevSeries?.Title ?? "",
            NextUrl = nextSeries is null ? "" : PathUtil.SeriesUrl(nextSeries.Slug),
            NextLabel = nextSeries?.Title ?? "",
            // 列の端（最初の TV シリーズ・最新の映画）でも、無い側を薄く出すためにナビ自体は表示する。
            HasPrevNextNav = s.KindCode is "TV" or "MOVIE" or "SPRING",
            // 「これからの発表」の段：放送が始まる前の本線の TV シリーズで、キャラクターもメインスタッフもまだ無いときだけ出す。
            UpcomingAnnouncements = _ctx.IsMainlineTvSeries(s.SeriesId)
                    && s.StartDate > DateOnly.FromDateTime(_ctx.BuildStartedAt.LocalDateTime)
                    && precureRows.Count == 0 && keyStaffSections.Count == 0
                ? BuildPastAnnouncements()
                : Array.Empty<PastAnnouncementRow>()
        };

        // 説明文を実データから動的構築する。
        // 「シリーズ名・放送開始年・話数・主役プリキュア声優」を含めて、SERP / OGP / Twitter Card で
        // シリーズ単位の個別性が立つようにする。140 字目安。
        // 本線の TV シリーズは、何作目か（放送開始の早い順の番号）と、放送が始まる前かを渡す。
        int mainlineOrdinal = _ctx.IsMainlineTvSeries(s.SeriesId)
            ? _ctx.Series.Where(x => _ctx.IsMainlineTvSeries(x.SeriesId)).OrderBy(x => x.StartDate).ThenBy(x => x.SeriesId)
                .Select((x, i) => (x.SeriesId, No: i + 1)).First(x => x.SeriesId == s.SeriesId).No
            : 0;
        bool notYetStarted = s.StartDate > DateOnly.FromDateTime(_ctx.BuildStartedAt.LocalDateTime);
        var metaDescription = BuildSeriesMetaDescription(s, precureRows, seriesEstimated, petitcureEpisodeRows.Count > 0,
            _ctx.Petitcure.EpisodesBySeries.TryGetValue(s.SeriesId, out var petitcureEps) && petitcureEps.Count > 0 ? petitcureEps.Max(e => (int)e.EpNo) : 0,
            mainlineOrdinal, notYetStarted);

        // JSON-LD（TVSeries / Movie）
        // 後段：略称（series.title_short）は生成・UI ともに一切使わない方針。
        // alternateName に title_short は出力しない。
        // description を MetaDescription と揃え、actor 配列に主役プリキュア声優を、
        // genre に「アニメ」を載せて TVSeries / Movie の構造化データを拡充する。
        string baseUrl = _ctx.Config.BaseUrl;
        string seriesUrl = PathUtil.SeriesUrl(s.Slug);
        var jsonLdDict = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = s.KindCode == "MOVIE" ? "Movie" : "TVSeries",
            ["name"] = s.Title,
            ["description"] = metaDescription,
            ["inLanguage"] = "ja",
            ["genre"] = "アニメ"
        };
        // 読み（series.title_kana）は別名として載せる（題の字と検索で打たれる字が違う作品のため）。略称は載せない。
        if (!string.IsNullOrWhiteSpace(s.TitleKana)) jsonLdDict["alternateName"] = s.TitleKana!.Trim();
        // 開始日が年や年月までしか確かでない作品（月日が仮）は startDate を出さない。
        if (s.IsStartDateExact) jsonLdDict["startDate"] = s.StartDate.ToString("yyyy-MM-dd");
        if (s.EndDate.HasValue) jsonLdDict["endDate"] = s.EndDate.Value.ToString("yyyy-MM-dd");
        if (s.Episodes.HasValue) jsonLdDict["numberOfEpisodes"] = s.Episodes.Value;
        if (!string.IsNullOrEmpty(baseUrl)) jsonLdDict["url"] = baseUrl + seriesUrl;

        // 主役プリキュアの声優を Person 型配列で actor プロパティに乗せる。
        // 声優名が登録されている行のみ採用し、空・null は除外。重複（兼役）は1人に集約する。
        // 個別人物詳細ページの URL が引けるなら sameAs として併記する想定もあるが、
        // 本リビジョンでは name と @type のみのシンプル構成に留める。
        var actors = precureRows
            .Select(p => p.VoiceActorName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.Ordinal)
            .Select(n => new Dictionary<string, object?>
            {
                ["@type"] = "Person",
                ["name"] = n
            })
            .ToArray();
        if (actors.Length > 0) jsonLdDict["actor"] = actors;

        var jsonLd = JsonLdBuilder.Serialize(jsonLdDict);

        var layout = new LayoutModel
        {
            PageTitle = s.Title,
            MetaDescription = metaDescription,
            Breadcrumbs = new[]
            {
                new BreadcrumbItem { Label = "ホーム", Url = "/" },
                new BreadcrumbItem { Label = "シリーズ一覧", Url = "/series/" },
                new BreadcrumbItem { Label = s.Title, Url = "" }
            },
            OgType = s.KindCode == "MOVIE" ? "video.movie" : "video.tv_show",
            JsonLd = jsonLd,
            OgCard = BuildOgCard(content, s.StartDate.Year, s.RunTimeSeconds, s.KindCode)
        };

        _page.RenderAndWrite(seriesUrl, "series", "series-detail.sbn", content, layout);
    }

    /// <summary>名義が最初に出た所（話数・クレジット順・サブ順）を、より前なら更新する。</summary>
    private static void NoteCreditedAlias(Dictionary<int, (int Ep, int Seq, int Sub)> credited, int aliasId, (int Ep, int Seq, int Sub) at)
    {
        if (!credited.TryGetValue(aliasId, out var cur) || at.CompareTo(cur) < 0) credited[aliasId] = at;
    }

    /// <summary>
    /// メインスタッフの名乗り：その作品のその役職でクレジットされた名義（最初に出た順。作品の途中で改名していれば「 / 」でつなぐ）と、
    /// サイトでの今の名乗り（表示名義）と違うときの今の名乗り（「上野 ケン (玖遠 らぎ)」の括弧の中。同じなら空）。
    /// 改名でも名義の使い分けでも添える（同じ人物だと分かるように）。名義が引けなければ今の名乗りだけ。
    /// </summary>
    private (string Names, string CurrentNote) CreditedAliasLabel(Dictionary<int, (int Ep, int Seq, int Sub)> credited, int personId, string? fallbackFullName)
    {
        // 名義と比べる今の名乗りは、同姓同名の別人を見分ける添え書きの無いもの（添え書きは名乗りではないので括弧にも出さない）。
        string current = _ctx.EntityUrls.PersonDisplayName(personId) ?? fallbackFullName ?? "";
        var names = credited.OrderBy(kv => kv.Value).Select(kv => _ctx.PersonAliasById.TryGetValue(kv.Key, out var a) ? a.GetDisplayName() : null)
            .Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.Ordinal).ToList();
        if (names.Count == 0) return (_ctx.EntityUrls.PersonDisplayLabel(personId) ?? current, "");
        string creditedNames = string.Join(" / ", names);
        // クレジットの名義に今の名乗りが含まれていれば括弧は要らない（空白・中黒の違いだけの表記の揺れも同じとみなす）
        string currentKey = NameKeyIgnoringSeparators(current);
        if (current.Length == 0 || names.Any(n => NameKeyIgnoringSeparators(n!) == currentKey)) return (creditedNames, "");
        return (creditedNames, current);
    }

    /// <summary>空白（半角・全角）と中黒（・／･）を除いた名前（表記の揺れだけの違いを同じとみなすため）。</summary>
    private static string NameKeyIgnoringSeparators(string name)
    {
        var sb = new System.Text.StringBuilder(name.Length);
        foreach (var ch in name)
            if (ch is not (' ' or '　' or '・' or '･')) sb.Append(ch);
        return sb.ToString();
    }

    /// <summary>
    /// カードに載せるスタッフ 1 名の表記。所属屋号があれば括弧で添える
    /// （サイト本体の主要スタッフ表と同じ「氏名（所属）」の形）。
    /// </summary>
    private static string FormatStaffMember(MainStaffRow member)
    {
        string name = member.CurrentNameNote.Length > 0 ? $"{member.FullName} ({member.CurrentNameNote})" : member.FullName;
        return string.IsNullOrWhiteSpace(member.AffiliationLabel) ? name : $"{name}（{member.AffiliationLabel}）";
    }

    /// <summary>
    /// シリーズ詳細ページの OGP カードを組み立てる。
    /// 「作品種別 → 作品名 → 放送期間と話数（映画は公開日と上映時間）の 1 行 → 主要スタッフ」の順に置き、
    /// 作品名だけでは分からない規模と座組がカード内で読み取れるようにする。
    /// 話数は大きな数にせず期間の行に添える（数に 1 段使うと、主要スタッフが入り切らずに欠ける）。
    /// </summary>
    private static OgCardSpec BuildOgCard(SeriesDetailModel content, int startYear, ushort? runTimeSeconds, string kindCode)
    {
        var view = content.Series;
        // 透かしに年を添えるのは、毎年作られる TV・映画（と、その流れのオトナシリーズ）だけ。単発のイベント映像・スピンオフ・
        // 配信のショートアニメ（ぷちきゅあ）は、年を添えず種別だけにする。
        bool watermarkWithoutYear = kindCode is "EVENT" or "SPIN-OFF" or "SHORT";

        // 話数を持たない作品（映画など）は、TV の各話カードと同じ組み（題名・公開日・主要スタッフだけを大きく）にする。
        bool isMovieLike = string.IsNullOrWhiteSpace(view.Episodes);
        // 上映時間は分の単位で足りる（秒まで出すとカードの 1 行が重くなる）。
        string runTimeMinutes = runTimeSeconds is ushort sec && sec > 0 ? $"{(int)Math.Round(sec / 60.0)}分" : "";
        // 話を専用の表に持つ作品（ぷちきゅあ）は YouTube で毎週配信する作品。日付の行は「公開」ではなく、配信した最新の話数を添える。
        var petitcureEpisodes = content.PetitcureEpisodes;
        bool isWebShort = petitcureEpisodes.Count > 0;
        string periodLine = isWebShort
            ? $"{view.Period}　{petitcureEpisodes[^1].EpLabel.Split('・')[^1]} まで配信"
            : isMovieLike
            // 開始日がまだ決まっていない作品の期間は「2027年放送予定」の形で言い切っているので、「公開」を足さない。
            ? string.Join("・", new[] { view.Period.Length == 0 ? "" : view.Period.EndsWith("予定", StringComparison.Ordinal) ? view.Period : $"{view.Period}公開", runTimeMinutes }.Where(x => x.Length > 0))
            : $"{view.Period}　全{view.Episodes}話{view.EpisodesEstimateNote}";

        // 主要スタッフは役職ごとに全員を出す。連名を落とすと「誰が作ったか」の答えが変わってしまう。
        // 役職名の色はエピソードカードと同じくサイトの役職バッジの配色に揃える。
        // 役職と担当者を 1 組にして横に流し込む（1 行 1 役職で積むとカードの高さに入り切らない）。
        var staff = content.KeyStaffSections
            .Where(s => s.Members.Count > 0 && !string.IsNullOrWhiteSpace(s.RoleLabel))
            .Select(s => new OgCardFactLine(s.RoleLabel, string.Join("、", s.Members.Select(FormatStaffMember)))
            {
                LabelColorHex = s.BadgeColor
            })
            .ToArray();

        if (isMovieLike)
        {
            // 映画など：各話カードと同じ疎の組み。「題名 → 公開日 → 主要スタッフ（役職色で流し込み）」。
            // 種別は左上の小さな前置きにせず、右上の透かしに公開年と並べて「2026秋映画」と大きく出す。
            return new OgCardSpec(
                Kicker: "",
                Title: view.Title)
            {
                Subtitle = periodLine,
                InlineFacts = staff,
                BandColorHex = OgCardColors.Episode,
                Watermark = (watermarkWithoutYear ? "" : startYear.ToString()) + (string.IsNullOrWhiteSpace(view.KindLabel) ? "映画" : view.KindLabel)
            };
        }

        return new OgCardSpec(
            Kicker: string.IsNullOrWhiteSpace(view.KindLabel) ? "シリーズ" : view.KindLabel,
            Title: view.Title)
        {
            // 放送期間と話数は見出しの下の補助行に置く（右上は透かしの放送開始年に譲る）。
            Subtitle = periodLine,
            InlineFacts = staff,
            BandColorHex = OgCardColors.Episode,
            // 透かしは放送開始年。23 年続くシリーズのどこかが、縮小表示でも分かる（年を添えない種別は種別の名前）。
            Watermark = watermarkWithoutYear && !string.IsNullOrWhiteSpace(view.KindLabel) ? view.KindLabel : startYear.ToString()
        };
    }

    /// <summary>
    /// シリーズ詳細の meta description。「2004 年 2 月放送開始の TV シリーズ（全 49 話）。キュアブラック（声：本名 陽子）、キュアホワイト（声：ゆかな）ほか」
    /// の形で 150 字ほどに収める（作品名はページ名に出ているので入れない）。
    /// 話数が見込み（<paramref name="episodesEstimated"/>）の作品は、本文の「（見込）」と同じく言い切らずに「（全 50 話の見込み）」とする。
    /// YouTube で配信するショートアニメ（<paramref name="isWebShort"/>。ぷちきゅあ）は「2025 年 4 月配信開始のショートアニメ（#86 まで配信）」とする（配信した最新の話数は <paramref name="webShortLatestEpNo"/>）。
    /// 本線の TV シリーズ（<paramref name="mainlineOrdinal"/> が 1 以上）は、プリキュアシリーズの何作目かを言う。
    /// 放送中・放送済みの作品は、説明文の最後に「。プリキュアシリーズ第1作」と添える（頭には置かない）。
    /// 放送が始まる前の作品（<paramref name="notYetStarted"/>）は、作品名で探されるので頭に置き、放送開始日を日まで言って「（見込）」を添え、
    /// キャラクターがまだ無ければ「キャラクター・キャストは未発表」と言う
    /// （「プリキュアシリーズ第24作『ファンたじっくプリキュア！』（ファンタジックプリキュア）。2027年2月7日（見込）放送開始の TV シリーズ（全 50 話見込）。キャラクター・キャストは未発表」）。
    /// </summary>
    private static string BuildSeriesMetaDescription(
        Series s,
        IReadOnlyList<SeriesPrecureRow> precureRows,
        bool episodesEstimated,
        bool isWebShort = false,
        int webShortLatestEpNo = 0,
        int mainlineOrdinal = 0,
        bool notYetStarted = false)
    {
        const int targetMaxChars = 150;
        bool isMovie = s.KindCode == "MOVIE" || s.KindCode == "MOVIE_SHORT" || s.KindCode == "SPRING";
        // 話を専用の表に持つ作品（ぷちきゅあ）は YouTube で配信するショートアニメ。
        string kindPhrase = isWebShort ? "のショートアニメ" : "の TV シリーズ";

        var sb = new System.Text.StringBuilder();
        string ordinalPhrase = mainlineOrdinal > 0 ? $"プリキュアシリーズ第{mainlineOrdinal}作" : "";
        // 放送が始まる前の本線の TV シリーズ：「プリキュアシリーズ第24作『作品名』（読み）。2027年2月7日（見込）放送開始の TV シリーズ（全 50 話見込）。…」
        if (notYetStarted && mainlineOrdinal > 0 && s.IsStartDateExact)
        {
            sb.Append(ordinalPhrase).Append('『').Append(s.Title).Append('』');
            if (!string.IsNullOrWhiteSpace(s.TitleKana)) sb.Append('（').Append(s.TitleKana!.Trim()).Append('）');
            sb.Append('。').Append(s.StartDate.Year).Append('年').Append(s.StartDate.Month).Append('月').Append(s.StartDate.Day).Append('日')
                .Append(EstimateNote).Append("放送開始の TV シリーズ");
            if (s.Episodes.HasValue && s.Episodes.Value > 0)
                sb.Append("（全 ").Append(s.Episodes.Value).Append(episodesEstimated ? " 話見込）" : " 話）");
            var announced = precureRows
                .Where(p => !string.IsNullOrWhiteSpace(p.TransformName) && !string.IsNullOrWhiteSpace(p.VoiceActorName))
                .Take(2).Select(p => $"{p.TransformName}（声：{p.VoiceActorName}）").ToList();
            if (announced.Count > 0)
            {
                bool moreAnnounced = precureRows.Count(p => !string.IsNullOrWhiteSpace(p.VoiceActorName)) > announced.Count;
                sb.Append('。').Append(string.Join("、", announced)).Append(moreAnnounced ? "ほか" : "");
            }
            else if (precureRows.Count == 0)
            {
                sb.Append("。キャラクター・キャストは未発表");
            }
            return sb.ToString();
        }
        // 読み（series.title_kana）のある作品は、頭に「『作品名』（読み）。」を置く。題の字と検索で打たれる字が違う作品
        // （『ファンたじっくプリキュア！』は「ファンタジックプリキュア」で探される）を、説明文でも見つけられるようにする。
        if (!string.IsNullOrWhiteSpace(s.TitleKana))
            sb.Append('『').Append(s.Title).Append("』（").Append(s.TitleKana!.Trim()).Append("）。");
        if (!s.IsStartDateExact)
        {
            // 開始日が年や年月までしか確かでない作品：「2027年放送予定の TV シリーズ」「2027年7月公開予定の映画」
            sb.Append(JpDateFormat.PlannedStart(s, broadcast: !isMovie)).Append(isMovie ? "の映画" : kindPhrase);
            return sb.ToString();
        }
        sb.Append(s.StartDate.Year).Append('年').Append(s.StartDate.Month).Append('月');
        if (isMovie)
        {
            sb.Append("公開の映画");
        }
        else
        {
            sb.Append(isWebShort ? "配信開始のショートアニメ" : "放送開始の TV シリーズ");
            // 配信中のショートアニメは、配信した最新の話数を添える（「（#86 まで配信）」）。
            if (isWebShort && webShortLatestEpNo > 0)
                sb.Append("（#").Append(webShortLatestEpNo).Append(" まで配信）");
            if (s.Episodes.HasValue && s.Episodes.Value > 0)
                sb.Append("（全 ").Append(s.Episodes.Value).Append(episodesEstimated ? " 話見込）" : " 話）");
        }

        // プリキュア（最大 2 名）：変身名（声：声優）。
        var precures = precureRows
            .Where(p => !string.IsNullOrWhiteSpace(p.TransformName) && !string.IsNullOrWhiteSpace(p.VoiceActorName))
            .Take(2)
            .Select(p => $"{p.TransformName}（声：{p.VoiceActorName}）")
            .ToList();
        if (precures.Count > 0)
        {
            bool more = precureRows.Count(p => !string.IsNullOrWhiteSpace(p.VoiceActorName)) > precures.Count;
            string fragment = "。" + string.Join("、", precures) + (more ? "ほか" : "");
            if (sb.Length + fragment.Length <= targetMaxChars) sb.Append(fragment);
        }
        // 本線の TV シリーズは、最後に何作目かを添える。
        if (ordinalPhrase.Length > 0) sb.Append('。').Append(ordinalPhrase);
        return sb.ToString();
    }

    /// <summary>
    /// 指定エピソードのクレジット階層から、その回の各話のスタッフの札（役職と担当者）を引く。
    /// 札に出す役職・並び・色は作品の表（<see cref="BuildContext.EpisodeStaffRolesBySeries"/>）の行で、
    /// 組み立ては <see cref="EpisodeStaffCards.BuildBadges"/>（エピソード詳細のスタッフ欄と共通）。行の無い作品は札が無い。
    /// 本メソッドの戻り値を <see cref="_episodeStaffByIdCache"/> に memoize するように変更。
    /// 同一エピソードで複数回呼ばれた場合はキャッシュから返す（実際にはシリーズ詳細ページ生成での 1 回のみだが、
    /// パイプライン後段 <see cref="EpisodesIndexGenerator"/> から <see cref="GetEpisodeStaffSummaries"/> 経由で
    /// 全エピソード分のサマリを参照させるための副次効果が主目的）。
    /// </summary>
    private EpisodeStaffSummary ExtractStaffSummary(int episodeId, int seriesId)
    {
        // 同一 episode_id について 2 回目以降の呼び出しはキャッシュから返す（メモ化）。
        if (_episodeStaffByIdCache.TryGetValue(episodeId, out var cached)) return cached;

        // クレジットと階層 6 段はすべて SiteDataLoader が事前展開済み（BuildContext.CreditsByEpisode /
        // CreditTree.CardsByCreditId）。本メソッドは per-episode に呼ばれるが、内部の DB アクセスは
        // 完全に消えて辞書 lookup と foreach だけで完結する。CreditTreeIndex は 5 段ネスト構造で
        // cards → tiers → groups → cardRoles → blocks → entries を直接辿れるため、6 階層 Repository への
        // GetBy*Async は不要。エントリの is_broadcast_only=0 フィルタは旧 per-block ロード時と同じ条件で適用。
        // 仮クレジット（正式入力までの仮）の回は、仮の credits を札に使う（ページのクレジットには出ない）。
        var credits = (_ctx.CreditsByEpisode.TryGetValue(episodeId, out var creditList)
                ? creditList
                : (IReadOnlyList<Credit>)Array.Empty<Credit>())
            .Concat(_ctx.ProvisionalCreditsByEpisode.TryGetValue(episodeId, out var provisionalList)
                ? provisionalList
                : (IReadOnlyList<Credit>)Array.Empty<Credit>())
            .Where(c => !c.IsDeleted);
        // 解禁前の話は、サブタイトルと同じく担当者の名前をぼかしの枠に入れる（解禁時刻を過ぎたら subtitle-embargo.js が外す）。
        var revealAt = SubtitleGuardRenderer.RevealAtFor(episodeId, _ctx.SubtitleRevealAtByEpisodeId);

        var result = new EpisodeStaffSummary
        {
            Badges = EpisodeStaffCards.BuildBadges(
                credits,
                _ctx.CreditTree.CardsByCreditId,
                _ctx.EpisodeStaffRolesBySeries.TryGetValue(seriesId, out var rows) ? rows : null,
                _roleMap!,
                ResolveStaffEntry,
                _ctx.CompanyAliasById,
                _ctx.LogoById)
                .Select(b => new EpisodeStaffBadge { Roles = b.Roles, NamesHtml = SubtitleGuardRenderer.GuardRichHtml(b.NamesHtml, revealAt) })
                .ToList()
        };
        // 本メソッドの結果を episode_id キーでキャッシュ。
        // 後段 EpisodesIndexGenerator で GetEpisodeStaffSummaries() 経由参照される。
        _episodeStaffByIdCache[episodeId] = result;
        return result;
    }

    /// <summary>PERSON / TEXT エントリから (重複判定キー, 表示用 HTML 文字列) を取り出す。返すのは名前だけで、会社の括弧は札を組む側が添える。</summary>
    private (string Key, string Html) ResolveStaffEntry(CreditBlockEntry e)
    {
        // DB アクセスは BuildContext 由来の辞書 lookup に置き換わったため、同期で完結する。
        switch (e.EntryKind)
        {
            case "PERSON":
                if (e.PersonAliasId is int pid)
                {
                    // person_alias は BuildContext.PersonAliasById で全件辞書化済み。
                    if (!_personAliasCache.TryGetValue(pid, out var pa))
                    {
                        pa = _ctx.PersonAliasById.TryGetValue(pid, out var found) ? found : null;
                        _personAliasCache[pid] = pa;
                    }
                    string? displayText = pa?.DisplayTextOverride ?? pa?.Name;
                    if (string.IsNullOrEmpty(displayText)) return ("", "");
                    string html = _staffLinkResolver.ResolveAsHtml(pid, displayText);
                    // 要約の欄なので、名義が本名義と違えば後ろに本名義を小さく添える（AliasNote）。
                    if (AliasNote.CurrentNameFor(_ctx, _staffLinkResolver, pid, displayText) is string current)
                        html += AliasNote.Html(current);
                    return ($"P:{pid}", html);
                }
                return ("", "");
            case "TEXT":
                {
                    string raw = e.RawText ?? "";
                    if (string.IsNullOrEmpty(raw)) return ("", "");
                    string html = _staffLinkResolver.ResolveAsHtml(null, raw);
                    return ($"T:{raw}", html);
                }
            default:
                return ("", "");
        }
    }

    /// <summary>
    /// シリーズの種別の表示用ラベル（series_kinds.name_ja）。映画の種別は公開の季節で呼び分けているので、
    /// 季節と公開月がずれた作品には実際の公開の季節を添える（延期などで公開時期が動いた作品のため）。
    /// 秋映画（併映を含む）が 9〜12 月以外の公開なら「（春公開）」、春映画が 6〜12 月の公開なら「（秋公開）」。
    /// 3 本立ての各作品（MOVIE_SHORT のうち親との関係が SEGMENT のもの）は短編とは限らないので、
    /// 「併映」ではなく、秋映画の名前に「(同時上映)」を添えて「秋映画(同時上映)」と呼ぶ。
    /// </summary>
    private string LookupKindLabel(Series series)
    {
        string label = _ctx.SeriesKindByCode.TryGetValue(series.KindCode, out var kind) ? kind.NameJa : series.KindCode;
        if (series.KindCode == "MOVIE_SHORT"
            && string.Equals(series.RelationToParent, "SEGMENT", StringComparison.Ordinal))
        {
            string movieName = _ctx.SeriesKindByCode.TryGetValue("MOVIE", out var movieKind) ? movieKind.NameJa : "秋映画";
            label = movieName + "(同時上映)";
        }
        // 公開の季節は月で決めるので、年だけが確かな作品（月が仮）では付けない。
        if (series.StartDatePrecision == Series.StartDatePrecisionYear) return label;
        int month = series.StartDate.Month;
        if (series.KindCode is "MOVIE" or "MOVIE_SHORT" && month is < 9)
            return label + "（春公開）";
        if (series.KindCode == "SPRING" && month >= 6)
            return label + "（秋公開）";
        return label;
    }

    /// <summary>
    /// (作品, 役職) → その作品のその役職にクレジットのある人物の person_id。メインスタッフの集計
    /// （<see cref="BuildKeyStaffSummaryBySeriesCacheAsync"/> と <see cref="BuildMainStaffSectionsAsync"/>）が、作品と役職ごとに
    /// 全人物の全クレジットを見直さずに済むよう、最初に使う時に 1 度だけ全クレジットから作る。
    /// </summary>
    private Dictionary<(int SeriesId, string RoleCode), HashSet<int>>? _personIdsBySeriesRoleCache;

    /// <summary>
    /// 作品 <paramref name="seriesId"/> の役職 <paramref name="roleCode"/> にクレジットのある人物の person_id（1 人もいなければ null）。
    /// <see cref="_aliasIdsByPersonIdCache"/> の確定後に呼ぶ。話のクレジットと作品のクレジットを区別しないので、
    /// 集計の側の条件（映画は作品のクレジットだけ、など）で外れる人物も含む。
    /// </summary>
    private HashSet<int>? PersonIdsCreditedIn(int seriesId, string roleCode)
    {
        if (_personIdsBySeriesRoleCache is null)
        {
            var map = new Dictionary<(int, string), HashSet<int>>();
            foreach (var (personId, aliasIds) in _aliasIdsByPersonIdCache!)
            {
                foreach (var aid in aliasIds)
                {
                    if (!_involvementIndex.ByPersonAlias.TryGetValue(aid, out var invs)) continue;
                    foreach (var inv in invs)
                    {
                        if (string.IsNullOrEmpty(inv.RoleCode)) continue;
                        var key = (inv.SeriesId, inv.RoleCode);
                        if (!map.TryGetValue(key, out var set)) map[key] = set = new HashSet<int>();
                        set.Add(personId);
                    }
                }
            }
            _personIdsBySeriesRoleCache = map;
        }
        return _personIdsBySeriesRoleCache.TryGetValue((seriesId, roleCode), out var ids) ? ids : null;
    }

    /// <summary>メインスタッフセクション群を構築する。 TV 系（credit_attach_to='EPISODE'）はエピソードスコープ Involvement から、 映画系（credit_attach_to='SERIES'、MOVIE / MOVIE_SHORT / SPRING / EVENT）は SERIES スコープ Involvement から集計する。役職・並び・バッジの色は作品の行（<see cref="KeyStaffRoleSpecsFor"/>）で、行の無い作品は空。</summary>
    /// <summary>
    /// 作品の回のうち OP のクレジット（<see cref="BuildContext.CreditsByEpisode"/> の CreditKind="OP"）が無い回について、
    /// 引き継ぎ元の回（それより前で OP のクレジットがある最後の回）の話数を返す。前に OP のある回が無い回は載せない。
    /// メインスタッフの範囲の判断だけで使う。
    /// </summary>
    private Dictionary<int, int> OpInheritanceFor(IReadOnlyList<Episode> eps)
    {
        var map = new Dictionary<int, int>();
        int? lastOp = null;
        foreach (var ep in eps.OrderBy(e => e.SeriesEpNo))
        {
            bool hasOp = _ctx.CreditsByEpisode.TryGetValue(ep.EpisodeId, out var credits)
                         && credits.Any(c => string.Equals(c.CreditKind, "OP", StringComparison.Ordinal));
            if (hasOp) lastOp = ep.SeriesEpNo;
            else if (lastOp is int from && from != ep.SeriesEpNo) map[ep.SeriesEpNo] = from;
        }
        return map;
    }

    /// <summary>
    /// TV のメインスタッフで、話数なしの人（作品に付くクレジット＝話が出る前の公式の発表にだけいる人）を並べるときの仮の話数。
    /// 話のクレジットから出た人（実在の話数）より後ろに来るよう、どの話数よりも大きく、映画の 0 とも重ならない値にする。
    /// </summary>
    private const int AnnouncedSortEpNo = int.MaxValue - 1;

    private async Task<IReadOnlyList<KeyStaffSection>> BuildMainStaffSectionsAsync(
        Series series, IReadOnlyList<Episode> eps, CancellationToken ct)
    {
        // シリーズ種別マスタは BuildContext で事前展開済み（kind_code → SeriesKind）。
        _seriesKindMapCache ??= _ctx.SeriesKindByCode;
        if (!_seriesKindMapCache.TryGetValue(series.KindCode, out var kind)) return Array.Empty<KeyStaffSection>();
        bool isMovieKind = string.Equals(kind.CreditAttachTo, "SERIES", StringComparison.Ordinal);
        bool isTvLike = string.Equals(kind.CreditAttachTo, "EPISODE", StringComparison.Ordinal);
        if (!isMovieKind && !isTvLike) return Array.Empty<KeyStaffSection>();

        if (_allPersonsCache is null)
            _allPersonsCache = await _personsRepo.GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false);
        if (_aliasIdsByPersonIdCache is null)
        {
            // person → alias 群は BuildContext.AliasIdsByPerson（alias_id 昇順、
            // per-person GetByPersonAsync と同一の並び）から組み立てる（N+1 撲滅）。
            var dict = new Dictionary<int, IReadOnlyList<int>>();
            foreach (var p in _allPersonsCache)
            {
                dict[p.PersonId] = _ctx.AliasIdsByPerson.TryGetValue(p.PersonId, out var aliasIds)
                    ? aliasIds
                    : Array.Empty<int>();
            }
            _aliasIdsByPersonIdCache = dict;
        }
        // 屋号 alias_id → 名前 マップ。
        // 一覧サブ行の集計（BuildKeyStaffSummaryBySeriesCacheAsync）でも同じキャッシュを使うが、
        // 詳細ページ生成パスから直接呼ばれるケースに備えてここでも遅延ロードしておく。
        if (_companyAliasNameMapCache is null)
        {
            var allAliases = await _companyAliasesRepo.GetAllAsync(includeDeleted: false, ct).ConfigureAwait(false);
            _companyAliasNameMapCache = allAliases.ToDictionary(a => a.AliasId, a => a.Name);
        }

        var roleSpecs = KeyStaffRoleSpecsFor(series.SeriesId);
        if (roleSpecs.Count == 0) return Array.Empty<KeyStaffSection>();

        // TV はエピソードから話番号集合と (epId → epNo) マップを作る。映画は eps が空 / 関係無し。
        var allEpisodeNos = isTvLike
            ? eps.Select(e => e.SeriesEpNo).Distinct().OrderBy(x => x).ToList()
            : new List<int>();
        var epNoByEpId = isTvLike
            ? eps.ToDictionary(e => e.EpisodeId, e => e.SeriesEpNo)
            : new Dictionary<int, int>();
        // 範囲（全話か、どの回か）の判断では、OP のクレジットが無い回は前の回の OP が続いているとみなす
        // （放送中の作品の、クレジットをまだ入れていない先の回や、ED だけの仮クレジットの回で、全員に範囲が付かないように）。
        // 回の話数 → 引き継ぎ元の回の話数（それより前で OP のクレジットがある最後の回）。前に OP のある回が無ければ引き継がない。
        var opInheritFrom = isTvLike ? OpInheritanceFor(eps) : new Dictionary<int, int>();

        var sections = new List<KeyStaffSection>();

        foreach (var spec in roleSpecs)
        {
            var rows = new List<MainStaffRow>();
            // この作品のこの役職にクレジットのある人物だけを見る（並びは人物マスタの順のまま）。
            var creditedPersonIds = PersonIdsCreditedIn(series.SeriesId, spec.Code);
            foreach (var p in _allPersonsCache)
            {
                if (creditedPersonIds is null || !creditedPersonIds.Contains(p.PersonId)) continue;
                if (!_aliasIdsByPersonIdCache.TryGetValue(p.PersonId, out var aliasIds)) continue;

                var episodeNos = new HashSet<int>();
                // この役職で OP にクレジットされた回（OP の無い回へ引き継ぐ元）。
                var opEpisodeNos = new HashSet<int>();
                // 所属屋号 alias_id の出現回数辞書（最頻 ID を「(屋号)」併記の表示元として採用）。
                var affiliationCounts = new Dictionary<int, int>();
                // クレジット順ソートキーの lex min。
                // TV はエピソード Involvement の (EpisodeNo, CreditSeq, CreditSubSeq) を、
                // 映画は SERIES Involvement の (0, CreditSeq, CreditSubSeq) を採用する
                //（映画はエピソード番号を持たないため EpisodeNo は仮想 0 で固定）。
                int sortEpNo = int.MaxValue;
                int sortCreditSeq = int.MaxValue;
                int sortCreditSubSeq = int.MaxValue;
                // 映画系で 1 件でも該当 Involvement が見つかったか（episodeNos に頼らない判定）。
                bool foundMovieInvolvement = false;
                // TV で、作品に付くクレジット（話が出る前の公式の発表）にだけいる人か。話のクレジットが入った人は、
                // 索引の側（CreditInvolvementIndex）で作品に付くクレジットが外れているので、ここに来るのは話数なしの人だけ。
                bool foundAnnouncedInvolvement = false;
                // 最も早いクレジットでの、画面の役職の表記（役職名どおりなら null）。
                string? firstRoleLabel = null;
                // この作品のこの役職でクレジットされた名義と、それぞれが最初に出た所（名乗りは当時の名義で出す）
                var creditedAliases = new Dictionary<int, (int Ep, int Seq, int Sub)>();
                foreach (var aid in aliasIds)
                {
                    if (!_involvementIndex.ByPersonAlias.TryGetValue(aid, out var invs)) continue;
                    foreach (var inv in invs)
                    {
                        if (inv.SeriesId != series.SeriesId) continue;
                        if (!string.Equals(inv.RoleCode, spec.Code, StringComparison.Ordinal)) continue;

                        if (isMovieKind)
                        {
                            // 映画は SERIES スコープのみ集計。EpisodeId が非 null の残骸はスキップ。
                            if (inv.EpisodeId is not null) continue;
                            foundMovieInvolvement = true;
                            NoteCreditedAlias(creditedAliases, aid, (0, inv.CreditSeq, inv.CreditSubSeq));
                            if (0 < sortEpNo
                                || (0 == sortEpNo && inv.CreditSeq < sortCreditSeq)
                                || (0 == sortEpNo && inv.CreditSeq == sortCreditSeq && inv.CreditSubSeq < sortCreditSubSeq))
                            {
                                sortEpNo = 0;
                                sortCreditSeq = inv.CreditSeq;
                                sortCreditSubSeq = inv.CreditSubSeq;
                                firstRoleLabel = inv.RoleLabelText;
                            }
                        }
                        else if (inv.EpisodeId is null)
                        {
                            // 話数なしの人は、話のクレジットから出た人の後ろに、作品に付くクレジットの順で並べる。
                            foundAnnouncedInvolvement = true;
                            NoteCreditedAlias(creditedAliases, aid, (AnnouncedSortEpNo, inv.CreditSeq, inv.CreditSubSeq));
                            if (AnnouncedSortEpNo < sortEpNo
                                || (AnnouncedSortEpNo == sortEpNo && inv.CreditSeq < sortCreditSeq)
                                || (AnnouncedSortEpNo == sortEpNo && inv.CreditSeq == sortCreditSeq && inv.CreditSubSeq < sortCreditSubSeq))
                            {
                                sortEpNo = AnnouncedSortEpNo;
                                sortCreditSeq = inv.CreditSeq;
                                sortCreditSubSeq = inv.CreditSubSeq;
                                firstRoleLabel = inv.RoleLabelText;
                            }
                        }
                        else if (inv.EpisodeId is int eid
                            && epNoByEpId.TryGetValue(eid, out var epNo))
                        {
                            episodeNos.Add(epNo);
                            if (string.Equals(inv.CreditKind, "OP", StringComparison.Ordinal)) opEpisodeNos.Add(epNo);
                            NoteCreditedAlias(creditedAliases, aid, (epNo, inv.CreditSeq, inv.CreditSubSeq));
                            // (EpisodeNo, CreditSeq, CreditSubSeq) の辞書順比較で lex min を更新。
                            if (epNo < sortEpNo
                                || (epNo == sortEpNo && inv.CreditSeq < sortCreditSeq)
                                || (epNo == sortEpNo && inv.CreditSeq == sortCreditSeq && inv.CreditSubSeq < sortCreditSubSeq))
                            {
                                sortEpNo = epNo;
                                sortCreditSeq = inv.CreditSeq;
                                sortCreditSubSeq = inv.CreditSubSeq;
                                firstRoleLabel = inv.RoleLabelText;
                            }
                        }
                        // 所属屋号 alias_id の出現回数（エピソードスコープ・SERIES スコープを問わず数える。
                        // シリーズ詳細のメインスタッフは数話単位の所属変更を捕捉する場ではないため、
                        // 当該役職に紐付いた全 Involvement の所属を母集団にして最頻 1 件を選ぶ）。
                        if (inv.AffiliationCompanyAliasId is int affId)
                        {
                            affiliationCounts.TryGetValue(affId, out var c);
                            affiliationCounts[affId] = c + 1;
                        }
                    }
                }
                // 該当者除外判定：TV は episode 関与と発表の関与がどちらも 0 件、映画は SERIES 関与 0 件で除外。
                if (isMovieKind ? !foundMovieInvolvement : episodeNos.Count == 0 && !foundAnnouncedInvolvement) continue;

                // OP のクレジットが無い回は、引き継ぎ元の回の OP にこの人がいれば、出た回に数える（範囲の判断の中だけ）。
                var rangeEpisodeNos = episodeNos;
                if (opInheritFrom.Count > 0 && opEpisodeNos.Count > 0)
                {
                    rangeEpisodeNos = new HashSet<int>(episodeNos);
                    foreach (var (target, source) in opInheritFrom)
                        if (opEpisodeNos.Contains(source)) rangeEpisodeNos.Add(target);
                }
                // 映画は話数集合を持たないので RangeLabel は常に空（テンプレ側で「(範囲)」非表示）。
                bool isAllEpisodes = isTvLike
                    && allEpisodeNos.Count > 0
                    && rangeEpisodeNos.SetEquals(allEpisodeNos);
                // 話数なしの人（作品に付くクレジットだけの人）も範囲を付けない。
                string rangeLabel = isMovieKind || isAllEpisodes || rangeEpisodeNos.Count == 0
                    ? string.Empty
                    : EpisodeRangeCompressor.Compress(rangeEpisodeNos);

                // 最頻所属屋号（同点は alias_id 昇順でタイブレーク）。
                // 一覧サブ行の KeyStaffMember.AffiliationLabel と同じ規律で揃える。
                string affiliationLabel = "";
                if (affiliationCounts.Count > 0)
                {
                    var bestAffId = affiliationCounts
                        .OrderByDescending(kv => kv.Value)
                        .ThenBy(kv => kv.Key)
                        .First().Key;
                    if (_companyAliasNameMapCache.TryGetValue(bestAffId, out var nm))
                        affiliationLabel = nm;
                }

                var credited = CreditedAliasLabel(creditedAliases, p.PersonId, p.FullName);
                rows.Add(new MainStaffRow
                {
                    PersonId = p.PersonId,
                    // 名乗りはこの作品でクレジットされた名義（改名した方も当時の名前で出す）。今の名乗りと違えば CurrentNameNote に今の名乗り。
                    FullName = credited.Names,
                    CurrentNameNote = credited.CurrentNote,
                    RangeLabel = rangeLabel,
                    AffiliationLabel = affiliationLabel,
                    CreditedRoleLabel = firstRoleLabel ?? spec.Label,
                    SortEpNo = sortEpNo,
                    SortCreditSeq = sortCreditSeq,
                    SortCreditSubSeq = sortCreditSubSeq
                });
            }

            if (rows.Count == 0) continue;

            // クレジット順（EpisodeNo → CreditSeq → CreditSubSeq の辞書順）昇順でソート。
            // 三つ組は人物ごとに lex min が異なる前提なのでこれだけで序列は確定する。
            rows.Sort((a, b) =>
            {
                int c = a.SortEpNo.CompareTo(b.SortEpNo);
                if (c != 0) return c;
                c = a.SortCreditSeq.CompareTo(b.SortCreditSeq);
                if (c != 0) return c;
                return a.SortCreditSubSeq.CompareTo(b.SortCreditSubSeq);
            });

            // バッジの役職名は画面の表記どおり（役職はプロデューサーで画面は「企画」なら「企画」）。
            // 同じ役職でも表記の違う人は、表記ごとに別の行に分ける（並びは最初に出た人の順）。
            foreach (var byLabel in rows.GroupBy(r => r.CreditedRoleLabel, StringComparer.Ordinal))
            {
                sections.Add(new KeyStaffSection
                {
                    RoleCode = spec.Code,
                    // バッジリンク先は PathUtil 経由で組み立て、URL パス上の役職コードを
                    // 小文字化する。現行挙動どおり spec.Code をそのまま対象にする
                    // （系譜代表への置換は行わない）。data-role-code 属性側は実コード（大文字）のまま使う。
                    RoleUrl = PathUtil.CreatorsRoleUrl(spec.Code),
                    RoleLabel = byLabel.Key,
                    // バッジの色は作品の行の色（style で当てる。OGP カードの役職名の色も同じ色）。
                    BadgeColor = spec.Color,
                    BadgeStyle = RoleBadgeColor.InlineStyle(spec.Color),
                    Members = byLabel.ToList()
                });
            }
        }

        return sections;
    }

    // ─── テンプレ用 DTO 群 ───

    private sealed class SeriesIndexModel
    {
        /// <summary>年度順タブの段（年度ごとの作品。放送開始・公開日の順）。</summary>
        public IReadOnlyList<SeriesYearGroup> YearGroups { get; set; } = Array.Empty<SeriesYearGroup>();
        public IReadOnlyList<TvSeriesRow> TvSeries { get; set; } = Array.Empty<TvSeriesRow>();
        /// <summary>映画セクション用：親映画 + ぶら下がる子作品 + シーズンバッジ情報。 映画セクションは親子配置に対応した <see cref="MovieSeriesRow"/> のリストで渡す。</summary>
        public IReadOnlyList<MovieSeriesRow> MovieSeries { get; set; } = Array.Empty<MovieSeriesRow>();
        /// <summary>大人向けスピンオフ（<c>kind_code='OTONA'</c>）セクション。 スピンオフは 4 種別に細分化して扱う。 行 DTO は TV と共通の <see cref="TvSeriesRow"/> を流用。</summary>
        public IReadOnlyList<TvSeriesRow> OtonaSeries { get; set; } = Array.Empty<TvSeriesRow>();
        /// <summary>ショートアニメ（<c>kind_code='SHORT'</c>）セクション。</summary>
        public IReadOnlyList<TvSeriesRow> ShortSeries { get; set; } = Array.Empty<TvSeriesRow>();
        /// <summary>イベント（<c>kind_code='EVENT'</c>）セクション。3D シアター等の上映イベント枠。</summary>
        public IReadOnlyList<TvSeriesRow> EventSeries { get; set; } = Array.Empty<TvSeriesRow>();
        /// <summary>スピンオフセクション（<c>kind_code='SPIN-OFF'</c>）。狭義のスピンオフ作品のみ。 スピンオフ系のうち OTONA / SHORT / EVENT は別セクションに分離し、 ここは純粋な SPIN-OFF のみに範囲縮小。行 DTO は TV と共通の <see cref="TvSeriesRow"/> を流用。</summary>
        public IReadOnlyList<TvSeriesRow> SpinOffSeries { get; set; } = Array.Empty<TvSeriesRow>();
        public int TotalCount { get; set; }
        /// <summary>全作品数のうち同時上映の短編（MOVIE_SHORT）の本数。トップの作品数（短編を親映画に含めて数える）と
        /// 食い違って見えないよう、リード文で「（同時上映の短編 N 本を含む）」と添える。</summary>
        public int MovieShortCount { get; set; }
    }

    /// <summary>年度順タブの 1 段（1 年度ぶんの作品）。</summary>
    private sealed class SeriesYearGroup
    {
        /// <summary>「2004年度」。</summary>
        public string YearLabel { get; set; } = "";
        /// <summary>段の id（「year-2004」）。</summary>
        public string Anchor { get; set; } = "";
        public IReadOnlyList<SeriesYearItem> Items { get; set; } = Array.Empty<SeriesYearItem>();
    }

    /// <summary>年度順タブの 1 作品。区分に応じて Tv / Movie / Simple のどれか 1 つが入る。</summary>
    private sealed class SeriesYearItem
    {
        /// <summary>ON/OFF ボタンの単位：tv / movie（秋映画）/ spring（春映画）/ spinoff（大人向け・ショート・イベント・スピンオフ）。</summary>
        public string Group { get; set; } = "";
        public TvSeriesRow? Tv { get; set; }
        public MovieSeriesRow? Movie { get; set; }
        public TvSeriesRow? Simple { get; set; }
    }

    /// <summary>TV シリーズ／スピンオフ一覧の 1 行分。連番付きの表形式で描画される。 <c>Children</c> プロパティは持たない（TV の下に子作品を字下げ表示しないため）。</summary>
    private sealed class TvSeriesRow
    {
        public string Slug { get; set; } = "";
        public string Title { get; set; } = "";
        /// <summary>左のもくじ（section-nav.js）の子の行に添える開始年（4 桁）。種類順の一覧で作品の行の data-section-nav-year に入れる。</summary>
        public string NavYear { get; set; } = "";
        public string Period { get; set; } = "";
        /// <summary>放送期間の見込み注記（「（見込）」または空文字）。 TV シリーズで終了日が確定済みかつ実話数が総話数未満のとき「（見込）」が入る。 テンプレ側で nowrap の別 span に入れ、列幅のガタつきを防ぐ。</summary>
        public string PeriodEstimateNote { get; set; } = "";
        public string EpisodesLabel { get; set; } = "";
        /// <summary>総話数の見込み注記（「（見込）」または空文字）。 TV シリーズで実話数が総話数マスタ値に満たないとき「（見込）」が入る。 テンプレ側で nowrap の別 span に入れ、列幅のガタつきを防ぐ。</summary>
        public string EpisodesEstimateNote { get; set; } = "";
        /// <summary>シリーズ一覧の複合行サブ情報用：プリキュアバッジ群。</summary>
        public IReadOnlyList<PrecureBadge> PrecureBadges { get; set; } = Array.Empty<PrecureBadge>();
        /// <summary>シリーズ一覧の複合行サブ情報用：メインスタッフ簡易サマリ。</summary>
        public IReadOnlyList<KeyStaffRoleGroup> KeyStaffSummary { get; set; } = Array.Empty<KeyStaffRoleGroup>();
    }

    /// <summary>シリーズ一覧 TV サブ行用：1 役職分の集計結果。</summary>
    private sealed class KeyStaffRoleGroup
    {
        /// <summary>役職コード（<c>data-role-code</c> 属性として出力）。</summary>
        public string RoleCode { get; set; } = "";
        /// <summary>代表 role_code（系譜クラスタ代表。集計・参照用に保持）。</summary>
        public string RepRoleCode { get; set; } = "";
        /// <summary>バッジリンク先の組み立て済み URL（<c>/creators/roles/{小文字代表コード}/</c>）。 テンプレ側はこの値のみリンク href に使い、生の役職コードを URL に直接埋めない。</summary>
        public string RoleUrl { get; set; } = "";
        /// <summary>表示ラベル（「プロデューサー」「シリーズ構成」等）。</summary>
        public string RoleLabel { get; set; } = "";
        /// <summary>バッジの style 属性の値（作品の行の色から作った地・字・枠の色。<see cref="RoleBadgeColor.InlineStyle"/>）。</summary>
        public string BadgeStyle { get; set; } = "";
        /// <summary>当該役職に該当する人物群（クレジット順 = (EpisodeNo, CreditSeq, CreditSubSeq) lex min 昇順）。</summary>
        public IReadOnlyList<KeyStaffMember> Members { get; set; } = Array.Empty<KeyStaffMember>();
        /// <summary>このグループと人がまったく同じで、すぐ後ろに並ぶ役職のバッジ（先頭のバッジの後ろに並べ、名前は 1 回だけ出す）。</summary>
        public List<KeyStaffBadge> ExtraBadges { get; } = new();
    }

    /// <summary>シリーズ一覧のメインスタッフで、先頭のバッジの後ろに並べる役職バッジ 1 つ分。</summary>
    private sealed class KeyStaffBadge
    {
        /// <summary>役職コード（<c>data-role-code</c> 属性として出力）。</summary>
        public string RoleCode { get; set; } = "";
        /// <summary>バッジリンク先の組み立て済み URL。</summary>
        public string RoleUrl { get; set; } = "";
        /// <summary>表示ラベル（画面の役職の表記）。</summary>
        public string RoleLabel { get; set; } = "";
        /// <summary>バッジの style 属性の値。</summary>
        public string BadgeStyle { get; set; } = "";
    }

    /// <summary>シリーズ一覧 TV サブ行用：1 役職グループ内の 1 名分。</summary>
    private sealed class KeyStaffMember
    {
        public int PersonId { get; set; }
        /// <summary>この作品のこの役職で最初にクレジットされたときの、画面の役職の表記（役職名どおりなら役職名）。バッジを表記ごとに分けるのに使う。</summary>
        public string CreditedRoleLabel { get; set; } = "";
        /// <summary>表示用人物名（この作品のこの役職でクレジットされた名義）。</summary>
        public string DisplayName { get; set; } = "";
        /// <summary>クレジットの名義が今の名乗りと違うときの今の名乗り（括弧で少し小さく添える）。同じなら空。</summary>
        public string CurrentNameNote { get; set; } = "";
        /// <summary>所属屋号の表示ラベル（当該シリーズ内最頻、<c>company_aliases.name</c> をそのまま使用）。 屋号未指定なら空文字でテンプレ側はカッコ含めて出さない。</summary>
        public string AffiliationLabel { get; set; } = "";
        /// <summary>クレジット順ソートキー第 1：当該シリーズ・役職での最小エピソード番号（テンプレでは未表示）。</summary>
        public int SortEpNo { get; set; }
        /// <summary>クレジット順ソートキー第 2：その最小エピソード番号内での最小 <c>CreditSeq</c>（テンプレでは未表示）。</summary>
        public int SortCreditSeq { get; set; }
        /// <summary>クレジット順ソートキー第 3：同 <c>CreditSeq</c> 内での最小 <c>CreditSubSeq</c>（テンプレでは未表示）。</summary>
        public int SortCreditSubSeq { get; set; }
    }

    /// <summary>シリーズ詳細・シリーズ一覧サブ行で使うプリキュア表示行。 <c>series_precures</c> の 1 紐付けを、変身前名・変身後名・正式名称・声優名・バッジ地色に 解決した表示用 DTO。</summary>
    private sealed class SeriesPrecureDisplay
    {
        public int PrecureId { get; set; }
        /// <summary>プリキュア詳細を兼ねる <c>/characters/{id}/</c> へのリンク用 ID。 precures.transform_alias_id 経由で解決済み。</summary>
        public int CharacterId { get; set; }
        public string TransformName { get; set; } = "";
        /// <summary>変身後 2（強化形態など）の名義名。無ければ空文字。</summary>
        public string Transform2Name { get; set; } = "";
        public string PreTransformName { get; set; } = "";
        /// <summary>変身後名義が属するキャラクターの正式名称（characters.name）。</summary>
        public string CharacterName { get; set; } = "";
        public string VoiceActorName { get; set; } = "";
        public int? VoiceActorPersonId { get; set; }
        /// <summary>シリーズ一覧プリキュアバッジの地色（<c>#RRGGBB</c>。未設定または不正値は空文字）。</summary>
        public string KeyColor { get; set; } = "";
        /// <summary>キーカラーのグラデーション（<c>precures.key_color_gradient</c>。無ければ空文字）。読める値ならバッジの地色はこちら。</summary>
        public string KeyColorGradient { get; set; } = "";
        /// <summary>略記（変身後の名前から「キュア」を除いたもの。変身前の名前と CV を出さない）。映画の客演（親の TV シリーズが無い作品は全員）。</summary>
        public bool Abbreviated { get; set; }
        /// <summary>略記のとき、映画の公開の時点で最後に所属していた TV シリーズ（略記はこの単位で 1 行にまとめる）。</summary>
        public int HomeSeriesId { get; set; }
    }

    /// <summary>シリーズ一覧 TV サブ行用：プリキュア 1 体分のバッジ表示データ。</summary>
    /// <summary>映画のカードのプリキュアのバッジの 1 まとまり。略記のまとまりは 1 作品ぶんで、作品の切れ目でだけ改行する。</summary>
    private sealed class PrecureBadgeLine
    {
        public bool Abbreviated { get; set; }
        public IReadOnlyList<PrecureBadge> Badges { get; set; } = Array.Empty<PrecureBadge>();
    }

    private sealed class PrecureBadge
    {
        /// <summary>キャラクター詳細 <c>/characters/{id}/</c> へのリンク用 ID（プリキュア詳細を兼ねる）。</summary>
        public int CharacterId { get; set; }
        /// <summary>バッジ表示テキスト（「美墨なぎさ (CV: 本名陽子)」等）。</summary>
        public string Label { get; set; } = "";
        /// <summary>地色（<c>#RRGGBB</c>、グラデーションのプリキュアは <c>linear-gradient(...)</c>）。空文字なら CSS 既定の淡色。</summary>
        public string BackgroundColor { get; set; } = "";
        /// <summary>文字色（地色輝度から自動算出した暗/明グレー）。空文字なら CSS 既定。</summary>
        public string TextColor { get; set; } = "";
        /// <summary>ボーダー色（文字色側に寄せた半透明）。空文字なら CSS 既定。</summary>
        public string BorderColor { get; set; } = "";
    }

    /// <summary>映画セクションの親映画行 DTO。 親映画 1 作品 + その下にぶら下がる子作品（'MOVIE_SHORT'）+ シーズンバッジ情報 + 尺合計ラベルを持つ。</summary>
    private sealed class MovieSeriesRow
    {
        public string Slug { get; set; } = "";
        public string Title { get; set; } = "";
        /// <summary>左のもくじ（section-nav.js）の子の行に添える公開年（4 桁）。種類順の一覧で作品の行の data-section-nav-year に入れる。</summary>
        public string NavYear { get; set; } = "";
        /// <summary>
        /// 左のもくじの子の行のラベル（下の段）。題名を <see cref="MovieNavTitle.Split"/> で「シリーズ名の部分」と「副題」に分けた副題。
        /// 分けられない題名は、題名をそのままここに入れる。ホバーで出す全文は題名（data-section-nav-title）。
        /// </summary>
        public string NavLabel { get; set; } = "";
        /// <summary>左のもくじの子の行の上の段に小さく出すシリーズ名の部分。分けられない題名は空。</summary>
        public string NavPrefix { get; set; } = "";
        public string Period { get; set; } = "";
        /// <summary>シーズンバッジ用 CSS クラス名（"movie-badge-fall" / "movie-badge-spring"）。空文字なら無印。</summary>
        public string SeasonBadgeClass { get; set; } = "";
        /// <summary>シーズンバッジに表示するラベル文字列（「秋映画」「春映画」）。</summary>
        public string SeasonBadgeLabel { get; set; } = "";
        /// <summary>上映時間の表示。長編（親の映画だけ）の尺「m分ss秒」。3 本立ては番組全体の尺。</summary>
        public string RuntimeLabel { get; set; } = "";
        /// <summary>上映時間に続けて同じ行に添える補足。併映のある映画の「(上映総尺 m分ss秒)」（長編＋全併映）。無ければ空。</summary>
        public string RuntimeSubLabel { get; set; } = "";
        /// <summary>その映画に出たプリキュアのバッジ（クレジットの声の出演から）のまとまり。</summary>
        public IReadOnlyList<PrecureBadgeLine> PrecureLines { get; set; } = Array.Empty<PrecureBadgeLine>();
        /// <summary>親映画にぶら下がる子作品（'MOVIE_SHORT' のみ、seq_in_parent 昇順）。タイトルは子作品の詳細ページへリンクする。</summary>
        public IReadOnlyList<RelatedSeriesRow> Children { get; set; } = Array.Empty<RelatedSeriesRow>();
        /// <summary>
        /// メインスタッフサマリ（プロデューサー / 脚本 / 監督 / キャラクターデザイン / 作画監督 / 美術監督 の 6 役職）。
        /// 各役職グループは <see cref="KeyStaffRoleGroup"/>。映画系列は SERIES-attached クレジット由来で集計する
        /// （TV 系の <see cref="TvSeriesRow.KeyStaffSummary"/> と同じテンプレ意匠で描画）。
        /// </summary>
        public IReadOnlyList<KeyStaffRoleGroup> KeyStaffSummary { get; set; } = Array.Empty<KeyStaffRoleGroup>();
    }

    private sealed class RelatedSeriesRow
    {
        public string Slug { get; set; } = "";
        public string Title { get; set; } = "";
        public string KindLabel { get; set; } = "";
        public string Period { get; set; } = "";
        /// <summary>子作品（MOVIE_SHORT・併映短編）単体の上映時間ラベル（「m分ss秒」形式）。</summary>
        public string RuntimeLabel { get; set; } = "";
        /// <summary>子作品（併映短編）自身のメインスタッフサマリ（映画カードの子作品行に出す）。クレジットが無ければ空。</summary>
        public IReadOnlyList<KeyStaffRoleGroup> KeyStaffSummary { get; set; } = Array.Empty<KeyStaffRoleGroup>();
        /// <summary>シリーズ一覧の映画カードの子作品行の頭の札（「併映」「同時上映」）。</summary>
        public string RelationBadgeLabel { get; set; } = "";
        /// <summary>子作品（併映短編）に出たプリキュアのバッジのまとまり（映画カードの子作品行に出す）。</summary>
        public IReadOnlyList<PrecureBadgeLine> PrecureLines { get; set; } = Array.Empty<PrecureBadgeLine>();
        /// <summary>親に対する関係種別コード。</summary>
        public string RelationCode { get; set; } = "";
        /// <summary>
        /// 親 → 子方向の関係表示名。
        /// 例：自身が無印 TV シリーズ、子が映画版なら「TVシリーズ」ではなく「映画」が逆向きで入る
        /// （「自分の映画版」という親側からの見え方）。SEQUEL の逆向きは「前作」ではなく
        /// 「続編」のままで、SEGMENT は「パート作品」、MOVIE は「映画」、COFEATURE は「併映」。
        /// マスタ未登録時や reverse 値空文字のフォールバック後で空のときはバッジを描画しない。
        /// </summary>
        public string RelationLabelJa { get; set; } = "";
    }

    /// <summary>
    /// 作品詳細の「関連記事」の節の行を組み立てる。手で入れた関連記事（<c>series_related_links</c>。precure.news の記事、
    /// その作品が主題のコラムなど）を並び順で並べる。同じ URL は先に出たほうだけを残す。
    /// </summary>
    private IReadOnlyList<RelatedArticleRow> BuildRelatedArticles(Series s)
    {
        var rows = new List<RelatedArticleRow>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (_ctx.RelatedLinksBySeries.TryGetValue(s.SeriesId, out var links))
        {
            foreach (var l in links)
            {
                if (!seen.Add(l.Url)) continue;
                rows.Add(new RelatedArticleRow
                {
                    Title = l.Title,
                    Url = l.Url,
                    SiteLabel = l.SiteLabel,
                    DateLabel = l.PublishedOn is DateTime d ? $"{d.Year}年{d.Month}月{d.Day}日" : "",
                    DateIso = l.PublishedOn?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? "",
                    // 別のサイトの記事は、外部サイトの節と同じく新しいタブで開く。
                    IsExternal = l.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase),
                });
            }
        }
        return rows;
    }

    /// <summary>作品詳細の「関連記事」の節の 1 行。</summary>
    private sealed class RelatedArticleRow
    {
        public string Title { get; set; } = "";
        public string Url { get; set; } = "";
        /// <summary>サイトの名前（precure.news・コラムなど）。題の脇に小さく出す。</summary>
        public string SiteLabel { get; set; } = "";
        /// <summary>記事の日付の表示（無ければ空）。</summary>
        public string DateLabel { get; set; } = "";
        /// <summary>time 要素の datetime 属性（"yyyy-MM-dd"。無ければ空）。</summary>
        public string DateIso { get; set; } = "";
        /// <summary>別のサイトの記事か（新しいタブで開く）。</summary>
        public bool IsExternal { get; set; }
    }

    private sealed class SeriesDetailModel
    {
        /// <summary>
        /// 「これからの発表」の段に並べる、ここ 5 作の発表日。放送が始まる前の本線の TV シリーズで、キャラクターもメインスタッフも
        /// まだ無いときだけ入る（空なら段を出さない）。
        /// </summary>
        public IReadOnlyList<PastAnnouncementRow> UpcomingAnnouncements { get; set; } = Array.Empty<PastAnnouncementRow>();
        public SeriesDetailView Series { get; set; } = new();
        /// <summary>販売中の商品の枠の置き場に書く作品 ID。この作品に出す設定の商品が無ければ 0（置き場を出さない）。</summary>
        public int ShopSeriesId { get; set; }
        /// <summary>「関連記事」の節の行（手で入れた関連記事の並び順）。空なら節ごと出さない。</summary>
        public IReadOnlyList<RelatedArticleRow> RelatedArticles { get; set; } = Array.Empty<RelatedArticleRow>();
        /// <summary>「劇伴」節のボタン（劇伴一覧ページがある自作品・子作品の分）。空なら節ごと出さない。</summary>
        public IReadOnlyList<BgmLinkRow> BgmLinks { get; set; } = Array.Empty<BgmLinkRow>();
        /// <summary>
        /// ぷちきゅあ（専用の表に話を持つ作品）の「エピソード一覧」の行。空なら通常のエピソード一覧（<see cref="Episodes"/>）を出す。
        /// </summary>
        public IReadOnlyList<PetitcureEpisodeRow> PetitcureEpisodes { get; set; } = Array.Empty<PetitcureEpisodeRow>();
        /// <summary>ぷちきゅあの基本情報の「配信」の欄（「毎週木曜 18:30」）。無ければ空（欄を出さない）。</summary>
        public string PetitcureScheduleLabel { get; set; } = "";
        /// <summary>ぷちきゅあのページの頭に埋め込む、いちばん新しい話の動画の ID。無ければ空。</summary>
        public string PetitcureLatestVideoId { get; set; } = "";
        /// <summary>上の動画の題（埋め込みの title と再生ボタンの読み上げに使う）。</summary>
        public string PetitcureLatestVideoTitle { get; set; } = "";
        /// <summary>ぷちきゅあの「スタッフ」の節の行（概要欄の役職名ごと）。空なら節ごと出さない。</summary>
        public IReadOnlyList<PetitcureStaffLine> PetitcureStaff { get; set; } = Array.Empty<PetitcureStaffLine>();
        public IReadOnlyList<EpisodeIndexRow> Episodes { get; set; } = Array.Empty<EpisodeIndexRow>();
        /// <summary>
        /// 「関連作品」セクション用。
        /// 親・子作品（続編・映画・同時上映の短編・スピンオフ等）を 1 つのリストにまとめて保持する。
        /// ソート順は公開日（StartDate）昇順、同日内は seq_in_parent → series_id 昇順。
        /// 各行は <see cref="RelatedSeriesRow.RelationLabelJa"/> で
        /// バッジ表示文字列（series_relation_kinds.name_ja_reverse）を持つ。
        /// </summary>
        public IReadOnlyList<RelatedSeriesRow> RelatedWorks { get; set; } = Array.Empty<RelatedSeriesRow>();
        public RelatedSeriesRow? Parent { get; set; }
        public IReadOnlyList<KeyStaffSection> KeyStaffSections { get; set; } = Array.Empty<KeyStaffSection>();
        /// <summary>映画だけで数えた、メインスタッフの役職ごと・人ごとの担当回数（映画の作品詳細のメインスタッフの下に出す）。映画でなければ空。</summary>
        public IReadOnlyList<KeyStaffCountRow> KeyStaffCounts { get; set; } = Array.Empty<KeyStaffCountRow>();
        /// <summary>このシリーズに登場するプリキュア一覧。</summary>
        public IReadOnlyList<SeriesPrecureRow> Precures { get; set; } = Array.Empty<SeriesPrecureRow>();
        /// <summary>映画作品の BGM リスト。映画系シリーズ（MOVIE / MOVIE_SHORT / SPRING / EVENT）のときのみ <c>movie_bgm_cues</c> から取得した行が入る。TV シリーズや 紐付けが 0 件のときは空で、テンプレ側はセクション自体を描画しない。 並び順は (seq, sub_seq, movie_bgm_cue_id) 昇順（リポジトリ側で確定済み）。</summary>
        public IReadOnlyList<MovieBgmCueRow> MovieBgmCues { get; set; } = Array.Empty<MovieBgmCueRow>();
        /// <summary>SERIES スコープの主題歌・挿入歌（映画系列 series_theme_songs 由来）。
        /// EpisodeGenerator の同名概念とは別データソース・同一表示仕様で、テンプレ側で同じ
        /// theme-songs セクション構造で描画される。0 件のときはテンプレ側でセクションごと非表示。</summary>
        public IReadOnlyList<ThemeSongRow> ThemeSongs { get; set; } = Array.Empty<ThemeSongRow>();
        /// <summary>SERIES スコープのクレジット階層 1 つ分の描画済み HTML（OP / ED / 特典等の credit_kind 単位）。
        /// EpisodeGenerator の同名概念と同様、テンプレ側で credit-section に h3 + HTML として展開される。
        /// 0 件の場合はテンプレ側でセクションごと非表示。</summary>
        public IReadOnlyList<SeriesCreditBlockView> CreditBlocks { get; set; } = Array.Empty<SeriesCreditBlockView>();
        /// <summary>前作へのリンク（同系列で 1 つ前の作品）。無ければ空文字でテンプレ側が無効カード表示に切り替える。</summary>
        public string PrevUrl { get; set; } = "";
        /// <summary>前作の作品名（フルタイトル）。</summary>
        public string PrevLabel { get; set; } = "";
        /// <summary>次作へのリンク（同系列で 1 つ後の作品）。無ければ空文字。</summary>
        public string NextUrl { get; set; } = "";
        /// <summary>次作の作品名（フルタイトル）。</summary>
        public string NextLabel { get; set; } = "";
        /// <summary>前後ナビ自体を出すか（TV シリーズと映画のみ true）。</summary>
        public bool HasPrevNextNav { get; set; }
    }

    /// <summary>シリーズ詳細ページのクレジットセクション 1 ブロック分の描画ビュー。
    /// EpisodeGenerator の同名 inner class と同一構造（CreditKindLabel + 描画済み HTML）。</summary>
    private sealed class SeriesCreditBlockView
    {
        public string CreditKindLabel { get; set; } = "";
        public string Html { get; set; } = "";
    }

    /// <summary>映画 BGM リストの 1 行 DTO（テンプレ描画用）。</summary>
    /// <summary>シリーズ詳細の「劇伴」節に並べる劇伴一覧ページへのボタン 1 つ分。</summary>
    private sealed class BgmLinkRow
    {
        public string Url { get; set; } = "";
        /// <summary>ボタンに出す作品名（『』で括るのはテンプレ側）。</summary>
        public string Title { get; set; } = "";
    }

    private sealed class MovieBgmCueRow
    {
        public int Seq { get; set; }
        public int SubSeq { get; set; }
        public string MNo { get; set; } = "";
        public string KindLabel { get; set; } = "";
        public string Title { get; set; } = "";
        public bool IsUnused { get; set; }
        public bool IsMissing { get; set; }
    }

    /// <summary>シリーズ詳細のプリキュアセクション行 DTO。 変身前名 / 変身後名 / 声優を 1 行で持ち、テンプレ側で表組みする。</summary>
    private sealed class SeriesPrecureRow
    {
        /// <summary>キャラクター詳細 <c>/characters/{id}/</c> へのリンク用 ID（プリキュア詳細を兼ねる）。</summary>
        public int CharacterId { get; set; }
        public string TransformName { get; set; } = "";
        public string PreTransformName { get; set; } = "";
        public string VoiceActorName { get; set; } = "";
        public int? VoiceActorPersonId { get; set; }
        /// <summary>行頭のキーカラーの正方形の地（<see cref="KeyColorBadge.SwatchBackground"/>。無ければ空文字）。</summary>
        public string SwatchBackground { get; set; } = "";
    }

    /// <summary>回数を数える「映画」の種別（映画・春映画・併映短編。長さを問わない。イベント映像は含めない）。</summary>
    private static bool IsCountedMovieKind(Series s)
        => s.KindCode is "MOVIE" or "MOVIE_SHORT" or "SPRING";

    /// <summary>
    /// 映画のメインスタッフの役職ごと・人ごとに、映画だけで数えた担当回数（公開日順の何本目か）と、前に同じ役職を担った映画からの空きを組み立てる。
    /// 数えるのは映画（<see cref="IsCountedMovieKind"/>。どんなに短くても映画なら対象）だけで、TV は混ぜない。初めてなら「初担当」。
    /// 映画でない作品、メインスタッフの無い作品は空。
    /// </summary>
    private IReadOnlyList<KeyStaffCountRow> BuildMovieKeyStaffCounts(Series s, IReadOnlyList<KeyStaffSection> sections)
    {
        if (!IsCountedMovieKind(s) || sections.Count == 0) return Array.Empty<KeyStaffCountRow>();
        var movies = _ctx.Series.Where(IsCountedMovieKind).OrderBy(x => x.StartDate).ThenBy(x => x.SeriesId).ToList();
        var rows = new List<KeyStaffCountRow>();
        foreach (var section in sections)
        {
            foreach (var m in section.Members)
            {
                // この人がこの役職でクレジットされた映画（公開日順）
                var credited = movies
                    .Where(x => PersonIdsCreditedIn(x.SeriesId, section.RoleCode)?.Contains(m.PersonId) == true)
                    .ToList();
                int index = credited.FindIndex(x => x.SeriesId == s.SeriesId);
                if (index < 0) continue;
                string gap = "";
                bool gapNotable = false;
                if (index > 0)
                {
                    var prev = credited[index - 1].StartDate.ToDateTime(TimeOnly.MinValue);
                    var cur = s.StartDate.ToDateTime(TimeOnly.MinValue);
                    gap = EpisodeGenerator.GapSinceLabel(prev, cur);
                    gapNotable = EpisodeGenerator.IsLongGap(prev, cur);
                }
                rows.Add(new KeyStaffCountRow
                {
                    RoleCode = section.RoleCode,
                    RoleLabel = section.RoleLabel,
                    BadgeStyle = section.BadgeStyle,
                    PersonId = m.PersonId,
                    Name = m.FullName,
                    Ordinal = index + 1,
                    GapLabel = gap,
                    IsGapNotable = gapNotable
                });
            }
        }
        return rows;
    }

    /// <summary>映画のメインスタッフの下に出す、役職ごと・人ごとの担当回数 1 行。</summary>
    private sealed class KeyStaffCountRow
    {
        public string RoleCode { get; set; } = "";
        public string RoleLabel { get; set; } = "";
        public string BadgeStyle { get; set; } = "";
        public int PersonId { get; set; }
        public string Name { get; set; } = "";
        /// <summary>映画だけで数えた何本目か（1 始まり）。</summary>
        public int Ordinal { get; set; }
        public bool IsFirst => Ordinal == 1;
        public bool IsOrdinalNotable => EpisodeGenerator.IsMilestoneOrdinal(Ordinal);
        /// <summary>前に同じ役職を担った映画からの空き（「1年2か月ぶり」）。初めてなら空。</summary>
        public string GapLabel { get; set; } = "";
        public bool IsGapNotable { get; set; }
    }

    /// <summary>
    /// 並んだ役職の担当者が同じ人の同じ並びのとき（キャラクターデザインと総作画監督を同じ人が担うなど）、
    /// 名前を先頭の役職に 1 回だけ出すよう印を付ける（<see cref="KeyStaffSection.NamesRowSpan"/>・<see cref="KeyStaffSection.NamesSharedWithPrevious"/>）。
    /// 名前はバッジの上下の真ん中に 1 回出る。役職の並びは変えない。
    /// </summary>
    private static void MarkSharedKeyStaffNames(IReadOnlyList<KeyStaffSection> sections)
    {
        static string Key(KeyStaffSection ks) => string.Join(",", ks.Members.Select(m => m.PersonId));
        int i = 0;
        while (i < sections.Count)
        {
            int j = i + 1;
            if (sections[i].Members.Count > 0)
                while (j < sections.Count && Key(sections[j]) == Key(sections[i])) j++;
            sections[i].NamesRowSpan = j - i;
            for (int k = i + 1; k < j; k++)
            {
                sections[k].NamesRowSpan = 0;
                sections[k].NamesSharedWithPrevious = true;
            }
            i = j;
        }
    }

    private sealed class KeyStaffSection
    {
        /// <summary>役職コード（data-role-code 属性用、実コードのまま）。</summary>
        public string RoleCode { get; set; } = "";
        /// <summary>役職統計ページへの組み立て済み URL（<c>/creators/roles/{小文字コード}/</c>）。 テンプレ側はこの値のみリンク href に使い、生の役職コードを URL に直接埋めない。</summary>
        public string RoleUrl { get; set; } = "";
        public string RoleLabel { get; set; } = "";
        /// <summary>作品の行のバッジの色（<c>#rrggbb</c>）。OGP カードの役職名の色に使う。</summary>
        public string BadgeColor { get; set; } = "";
        /// <summary>バッジの style 属性の値（<see cref="BadgeColor"/> から作った地・字・枠の色。<see cref="RoleBadgeColor.InlineStyle"/>）。</summary>
        public string BadgeStyle { get; set; } = "";
        public IReadOnlyList<MainStaffRow> Members { get; set; } = Array.Empty<MainStaffRow>();
        /// <summary>
        /// 続く役職と担当者が同じ並びのとき、先頭の役職に、その役職数（2 以上）を入れる。名前は先頭の 1 回だけ、バッジの上下の真ん中に出す。
        /// まとめない役職は 1。<see cref="NamesSharedWithPrevious"/> の役職は名前を出さないので 0。
        /// </summary>
        public int NamesRowSpan { get; set; } = 1;
        /// <summary>直前の役職と担当者が同じで、名前を直前の役職の欄にまとめた役職（名前を出さない）。</summary>
        public bool NamesSharedWithPrevious { get; set; }
    }

    private sealed class MainStaffRow
    {
        public int PersonId { get; set; }
        /// <summary>この作品のこの役職で最初にクレジットされたときの、画面の役職の表記（役職名どおりなら役職名）。行を表記ごとに分けるのに使う。</summary>
        public string CreditedRoleLabel { get; set; } = "";
        /// <summary>この作品のこの役職でクレジットされた名義。</summary>
        public string FullName { get; set; } = "";
        /// <summary>クレジットの名義が今の名乗りと違うときの今の名乗り（括弧で少し小さく添える）。同じなら空。</summary>
        public string CurrentNameNote { get; set; } = "";
        public string RangeLabel { get; set; } = "";
        /// <summary>所属屋号の表示ラベル（当該シリーズ・役職内最頻、<c>company_aliases.name</c> をそのまま使用）。 屋号未指定なら空文字でテンプレ側はカッコ含めて出さない。</summary>
        public string AffiliationLabel { get; set; } = "";
        /// <summary>クレジット順ソートキー第 1：当該シリーズ・役職での最小エピソード番号（テンプレでは未表示）。</summary>
        public int SortEpNo { get; set; }
        /// <summary>クレジット順ソートキー第 2：その最小エピソード番号内での最小 <c>CreditSeq</c>（テンプレでは未表示）。</summary>
        public int SortCreditSeq { get; set; }
        /// <summary>クレジット順ソートキー第 3：同 <c>CreditSeq</c> 内での最小 <c>CreditSubSeq</c>（テンプレでは未表示）。</summary>
        public int SortCreditSubSeq { get; set; }
    }

    private sealed class SeriesDetailView
    {
        public string Slug { get; set; } = "";
        public string Title { get; set; } = "";
        public string TitleKana { get; set; } = "";
        public string TitleEn { get; set; } = "";
        public string KindLabel { get; set; } = "";
        public string Period { get; set; } = "";
        /// <summary>「期間」見出しラベル。credit_attach_to=EPISODE なら「期間」、SERIES なら「公開」。テンプレの基本情報テーブル左セル文字列。</summary>
        public string PeriodLabel { get; set; } = "";
        /// <summary>期間の見込み注記（「（見込）」または空文字）。基本情報テーブルで nowrap span に入れる。</summary>
        public string PeriodEstimateNote { get; set; } = "";
        public string Episodes { get; set; } = "";
        /// <summary>総話数の見込み注記（「（見込）」または空文字）。基本情報テーブルで nowrap span に入れる。</summary>
        public string EpisodesEstimateNote { get; set; } = "";
        public string RunTimeSeconds { get; set; } = "";
        /// <summary>尺の見出しラベル。credit_attach_to=EPISODE なら「1 話あたりの尺」、SERIES（映画系）なら「上映時間」。</summary>
        public string RunTimeLabel { get; set; } = "";        public string ToeiAnimOfficialSiteUrl { get; set; } = "";
        public string ToeiAnimLineupUrl { get; set; } = "";
        public string AbcOfficialSiteUrl { get; set; } = "";
        public string AmazonPrimeDistributionUrl { get; set; } = "";
        /// <summary>本予告の YouTube 動画 ID（series.youtube_trailer_url から抽出）。 空でないときだけ基本情報の直前に埋め込みを出す。</summary>
        public string YoutubeTrailerId { get; set; } = "";
        public bool HasExternalUrls { get; set; }
        public bool HasEpisodeList { get; set; }
        /// <summary>エピソード一覧 episodes-index-section 見出し用：シリーズ開始年（西暦 4 桁）。</summary>
        public string EpisodeSectionStartYearLabel { get; set; } = "";
        /// <summary>エピソード一覧 episodes-index-section 見出し用：放送・公開期間（TV は「〜」止め対応済み）。</summary>
        public string EpisodeSectionPeriod { get; set; } = "";
        /// <summary>同見出しの放送期間見込み注記（「（見込）」または空文字）。</summary>
        public string EpisodeSectionPeriodEstimateNote { get; set; } = "";
        /// <summary>同見出しの話数ラベル（「全 N 話」、総話数未設定時は実話数「N 話」）。</summary>
        public string EpisodeSectionTotalLabel { get; set; } = "";
        /// <summary>同見出しの話数見込み注記（「（見込）」または空文字）。</summary>
        public string EpisodeSectionTotalEstimateNote { get; set; } = "";
    }

    private sealed class EpisodeIndexRow
    {
        public int SeriesEpNo { get; set; }
        /// <summary>
        /// サブタイトル表示用のガード済み HTML（ルビ付き優先、無ければエスケープ平文。
        /// 未解禁ならガード span で包まれた状態）。
        /// 行内の <c>\r\n</c> / <c>\n</c> は事前にスペースへ置換済み（series-detail のエピソード一覧では
        /// サブタイトルを 1 行で見せるため、ルビ HTML 内の改行はスペースに置換する）。
        /// </summary>
        public string TitleDisplayHtml { get; set; } = "";
        public string OnAirDate { get; set; } = "";
        /// <summary>エピソード詳細ページへの URL（<c>/series/{slug}/{seriesEpNo}/</c>）。 /episodes/ ランディングと同一の episodes-index-section 構造で サブタイトルをリンク化するために保持する。</summary>
        public string EpisodeUrl { get; set; } = "";
        /// <summary>
        /// その回の各話のスタッフの札（<see cref="EpisodeStaffSummary.Badges"/>。作品の表の行の順・行の色）。
        /// 絵コンテと演出が同じ人物（PERSON エントリの重複キー集合が一致 + 両方非空）の回は、2 つの役職を並べた 1 つの札で、
        /// テンプレ側でエピソード一覧の当該行を「絵コンテ・演出 ○○」の 1 表記に統合する。
        /// 空のときはスタッフ列ごと描画しない。
        /// </summary>
        public IReadOnlyList<EpisodeStaffBadge> StaffBadges { get; set; } = Array.Empty<EpisodeStaffBadge>();
    }

    // EpisodeStaffSummary は PrecureDataStars.SiteBuilder/Utilities/EpisodeStaffSummary.cs に
    // 公開クラスとして外出し（/episodes/ ランディング生成 EpisodesIndexGenerator からも参照する）。
}
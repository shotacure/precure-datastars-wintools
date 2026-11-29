using System.Globalization;
using PrecureDataStars.Data.Db;
using PrecureDataStars.Data.Models;
using PrecureDataStars.Data.Repositories;
using PrecureDataStars.SiteBuilder.Pipeline;
using PrecureDataStars.SiteBuilder.Rendering;
using PrecureDataStars.SiteBuilder.Utilities;
using PrecureDataStars.TemplateRendering;

namespace PrecureDataStars.SiteBuilder.Generators;

/// <summary>
/// エピソード詳細ページ <c>/series/{slug}/{seriesEpNo}/</c> の生成。
/// 本ジェネレータがサイト全体の中核。以下を 1 ページに集約する:
/// <list type="bullet">
///   <item>サブタイトル（プレーン + ルビ + かな）</item>
///   <item>外部 URL（東映あらすじ／ラインナップ／YouTube 予告）</item>
///   <item>放送日時（duration_minutes が登録されていれば「8:30〜9:00」形式の終了時刻併記）</item>
///   <item>フォーマット表（OA / 配信(Amazon Prime) / Blu-ray・DVD の累積タイムコード）</item>
///   <item>サブタイトル文字情報（初出 / 唯一 / N年Mか月ぶり、いま現在の参照点キャプション付き）</item>
///   <item>サブタイトル文字統計（title_char_stats JSON のカテゴリ別件数表示）</item>
///   <item>パート尺偏差値（AVANT/PART_A/PART_B シリーズ内・歴代、2 段ヘッダ表）</item>
///   <item>主題歌（OP / ED / 挿入歌、本放送限定行も区別表示。テーブルではなく縦リスト 1 行表現）</item>
///   <item>クレジット階層（OP / ED、役職／名義／屋号／ロゴをそれぞれの詳細ページにリンク）</item>
///   <item>前後話ページネーション（端ボタンに「#N サブタイトル」のラベル付き）</item>
/// </list>
/// </summary>
public sealed class EpisodeGenerator
{
    private readonly BuildContext _ctx;
    private readonly PageRenderer _page;
    private readonly IConnectionFactory _factory;

    // ── 既存リポジトリ群 ──
    // パート / 主題歌 / クレジット / 使用音声 / クレジット階層 6 段 / 名義などの per-page・per-id
    // 取得経路はすべて BuildContext の事前展開辞書（EpisodePartsByEpisode / ThemeSongsByEpisode /
    // CreditsByEpisode / EpisodeUsesByEpisode / SongCreditsBySong / SingersByRecording /
    // CreditTree / RoleByCode / PersonAliasById）への同期 lookup に置き換え済みのため、
    // ここに残るのは「ビルド中 1 度だけ遅延ロードする小型マスタ」のリポジトリのみ。
    private readonly CreditKindsRepository _creditKindsRepo;
    // stage B-7：主題歌・挿入歌セクションの種別ラベル（OP/ED/INSERT → 「オープニング主題歌」等）を
    // <c>song_music_classes</c> マスタから引くために追加。
    private readonly SongMusicClassesRepository _songMusicClassesRepo;

    // ── クレジット種別マスタの一括キャッシュ（kind_code → 表示名）。コンストラクタでは
    // 構築しない（GetAllAsync が非同期のため）。最初に必要になったタイミングで遅延ロードする。
    private IReadOnlyDictionary<string, string>? _creditKindLabelMap;

    // ── 音楽種別マスタ（song_music_classes）のキャッシュ（class_code → name_ja）。
    // stage B-7：主題歌・挿入歌セクションで <c>episode_theme_songs.theme_kind</c>
    // ("OP" / "ED" / "INSERT") を「オープニング主題歌」「エンディング主題歌」「挿入歌」と
    // 表示文字列に翻訳するためのマスタ参照。class_code は theme_kind と同じ表記体系で運用。
    private IReadOnlyDictionary<string, string>? _songMusicClassLabelMap;

    // ── 役職マスタキャッシュ（role_code → Role）。スタッフ抽出ロジックで使う。
    private IReadOnlyDictionary<string, Role>? _roleMap;

    // ── スタッフ名リンク化（人物名義 → 人物詳細ページへのリンク化用） ──
    private readonly StaffNameLinkResolver _staffLinkResolver;

    // ── 役職コードリンク化：エピソード詳細のスタッフセクションで
    //    脚本／絵コンテ／演出／作画監督／美術 の各役職ラベルを役職統計ページ
    //    /creators/roles/{rep_role_code}/ にリンクするのに使う。
    //    系譜代表の role_code を引くだけのため、Persons/CompaniesGenerator と同じ Resolver を共有する。
    private readonly RoleSuccessorResolver _roleSuccessorResolver;

    // ── チーフの顔ぶれ索引（組み合わせの通算回数）。パイプラインが全ジェネレータ共通で 1 度だけ
    //    構築する読み取り専用の索引で、スタッフセクションの「演出と作画監督の組み合わせ：通算 N 回目」に使う。
    private readonly EpisodeChiefStaffIndex _chiefIndex;

    // ── 歴代記録バッジ（h1 直下）。歴代でこの順位以内の尺を持つ回にだけバッジを出す。
    private const int RecordBadgeTopRank = 10;

    // ── シリーズ内の最長・最短バッジは、同種パートを持つ話がこの数以上あるシリーズでだけ出す
    //    （話数の少ないシリーズで「最長」が自明になるのを避ける）。
    private const int RecordBadgeMinSeriesTotal = 10;

    // ── 使用音声（episode_uses）の表示ラベル解決用マスタリポジトリ群 ──
    // episode_uses 行そのものは BuildContext.EpisodeUsesByEpisode から引く。
    // 各マスタ（トラック内容種別 / サイズ違い / パート違い）は初回参照時に 1 度だけ全件ロードして
    // 下記の遅延キャッシュ辞書に保持する（旧実装は使用音声を持つエピソードごとに毎回 GetAllAsync を
    // 発火しており、ページ数分の重複クエリが走っていた）。
    private readonly TrackContentKindsRepository _trackContentKindsRepo;
    private readonly SongSizeVariantsRepository _songSizeVariantsRepo;
    private readonly SongPartVariantsRepository _songPartVariantsRepo;

    // ── 使用音声マスタの遅延キャッシュ（ビルド中 1 度だけロードして全エピソードで使い回す） ──
    private IReadOnlyDictionary<string, TrackContentKind>? _trackKindMap;
    private IReadOnlyDictionary<string, SongSizeVariant>? _sizeVariantMap;
    private IReadOnlyDictionary<string, SongPartVariant>? _partVariantMap;

    // ── BGM リストの劇伴の行で引く辞書（使用曲の記録が 1 件でもあるビルドでだけ、並列フェーズの前に組む） ──
    // (series_id, m_no_detail) → 劇伴の曲、同じキー → 収録盤（発売日昇順。先頭が初出盤）。
    private IReadOnlyDictionary<(int SeriesId, string MNoDetail), BgmCue>? _bgmCueByKey;
    private IReadOnlyDictionary<(int SeriesId, string MNoDetail), List<BgmCueRecording>>? _bgmCueRecordings;

    // ── パート尺ヒストグラム（偏差値ゲージの背景分布）のキャッシュ ──
    // 偏差値 25〜75 を等幅ビンに割った棒高さ %（0〜100）の配列。シリーズ内スコープは
    // (series_id, part_type)、歴代全体スコープは part_type をキーに持つ。
    // 母集団・偏差値式は順位算出 SQL（GetAllPartLengthStatsAsync）と完全に一致させており、
    // 並列フェーズ前に EnsureSharedMastersLoadedAsync で一括構築する読み取り専用キャッシュ。
    private IReadOnlyDictionary<(int SeriesId, string PartType), int[]>? _seriesPartHist;
    private IReadOnlyDictionary<string, int[]>? _globalPartHist;

    // ── サブタイトル分析の偏差値カード（文字数・漢字率・記号率）のキャッシュ ──
    // 話の ID → カードの並び。母集団と数え方は歴代サブタイトル統計のページと同じで、
    // 並列フェーズ前に EnsureSharedMastersLoadedAsync で全話ぶんを一括で求める読み取り専用キャッシュ。
    private IReadOnlyDictionary<int, IReadOnlyList<SubtitleMetricCard>>? _subtitleMetricCards;

    // ── 描画ヘルパ ──
    private readonly TitleCharInfoRenderer _titleCharInfo;
    private readonly CreditTreeRenderer _creditRenderer;
    // 主題歌・挿入歌セクションの歌唱者連名／歌系役職ラベルの HTML 化（3 ジェネレータ共通ビルダ）。
    private readonly SingerHtmlBuilder _singerHtml;

    public EpisodeGenerator(
        BuildContext ctx,
        PageRenderer page,
        IConnectionFactory factory,
        StaffNameLinkResolver staffLinkResolver,
        RoleSuccessorResolver roleSuccessorResolver,
        EpisodeChiefStaffIndex chiefIndex)
    {
        _ctx = ctx;
        _page = page;
        _factory = factory;
        _staffLinkResolver = staffLinkResolver;
        _roleSuccessorResolver = roleSuccessorResolver;
        _chiefIndex = chiefIndex;
        _singerHtml = new SingerHtmlBuilder(staffLinkResolver, roleSuccessorResolver, ctx.UnitMembersByAlias);

        _creditKindsRepo = new CreditKindsRepository(factory);
        _songMusicClassesRepo = new SongMusicClassesRepository(factory);

        // 使用音声セクションの表示ラベル解決用マスタ Repository（初回参照時に 1 度だけ全件ロード）。
        _trackContentKindsRepo = new TrackContentKindsRepository(factory);
        _songSizeVariantsRepo = new SongSizeVariantsRepository(factory);
        _songPartVariantsRepo = new SongPartVariantsRepository(factory);

        // サブタイトル文字情報の初出 / 唯一 / N年Mか月ぶり判定は、ビルド開始時に SiteDataLoader が
        // 1 度だけ構築した TitleCharIndex（BuildContext 共有）への辞書参照で完結させる。
        _titleCharInfo = new TitleCharInfoRenderer(_ctx.TitleCharIndex, _ctx.SubtitleRevealAtByEpisodeId, _ctx.SeriesById);

        // クレジットレンダラ：Catalog 側 CreditPreviewRenderer と同一仕様。
        // 名義／屋号／ロゴ／キャラ／役職の ID → 名前解決はすべて SiteDataLoader が事前展開した
        // BuildContext 由来の辞書を直接参照する形に純化（per-id GetByIdAsync 完全撲滅）。
        // テンプレ展開時に DB 直クエリが必要なケース（例：THEME_SONGS ハンドラ）のために
        // 接続ファクトリのみ追加で受け取る。
        var lookup = new LookupCache(ctx, factory);
        // テンプレ展開時の {PERSONS} プレースホルダ等のリンク化のため、後注入で resolver を結ぶ。
        lookup.SetStaffLinkResolver(staffLinkResolver);

        // クレジット階層 6 段・役職マスタ・役職テンプレはすべて SiteDataLoader が
        // 事前展開済み（BuildContext.CreditTree / RoleByCode / RoleTemplateResolver）のため、
        // レンダラには BuildContext + 接続ファクトリ（テンプレ DSL の動的取得フック用）+
        // LookupCache + 人物リンク解決器だけを渡す。Repository 注入は不要。
        _creditRenderer = new CreditTreeRenderer(ctx, factory, lookup, staffLinkResolver);
    }

    public async Task GenerateAsync(CancellationToken ct = default)
    {
        _ctx.Logger.Section("Generating episodes");

        // 遅延ロード系のマスタキャッシュ（credit_kinds / song_music_classes / 使用音声マスタ 3 種）を
        // 並列フェーズに入る前に確定させる。以降の per-page 処理は共有状態への書き込みを持たない。
        await EnsureSharedMastersLoadedAsync(ct).ConfigureAwait(false);

        // ページ一覧を決定論的な順序（シリーズ順 → 話数順）で組み立てる。
        var jobs = new List<(Series Series, Episode Episode)>();
        foreach (var s in _ctx.Series)
        {
            if (!_ctx.EpisodesBySeries.TryGetValue(s.SeriesId, out var eps)) continue;
            foreach (var e in eps) jobs.Add((s, e));
        }

        // 2 相生成：レンダリング＋ファイル書き出し（出力先はページごとに別パス）は並列、
        // サマリ・進捗・sitemap 記録だけを元順序で逐次に行う。
        // ページ間に依存は無く、レンダ経路（BuildContext 辞書 / CreditTreeRenderer / LookupCache /
        // StaffNameLinkResolver / ScribanRenderer）は読み取り専用またはスレッドセーフであることを
        // 確認済み。記録を逐次に分離することで、sitemap.xml の URL 並びがビルドごとに揺れない
        // 決定論を保ったまま、レンダリングとファイル書き出しの時間をコア数で割る。
        var urlPaths = new string[jobs.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, jobs.Count),
            new ParallelOptions { CancellationToken = ct },
            async (i, token) =>
            {
                urlPaths[i] = await RenderOneAsync(jobs[i].Series, jobs[i].Episode, token).ConfigureAwait(false);
            }).ConfigureAwait(false);

        foreach (var urlPath in urlPaths)
        {
            _page.RecordWritten(urlPath, "episodes");
        }
        _ctx.Logger.Success($"episodes: {jobs.Count} ページ");
    }

    /// <summary>
    /// per-page の遅延初期化に頼っていたマスタキャッシュ群を、並列レンダリング開始前に一括で確定させる。
    /// 並列フェーズ中の lazy-init は「複数スレッドが同時に null 判定を通過して二重ロードする」無駄と
    /// 紙一重のため、ここで先に温めておく（以降の per-page 経路は読み取りのみになる）。
    /// </summary>
    private async Task EnsureSharedMastersLoadedAsync(CancellationToken ct)
    {
        EnsureThemeMastersLoaded();
        _roleMap ??= _ctx.RoleByCode;
        if (_creditKindLabelMap is null)
        {
            var allKinds = await _creditKindsRepo.GetAllAsync(ct).ConfigureAwait(false);
            _creditKindLabelMap = allKinds.ToDictionary(k => k.KindCode, k => k.NameJa, StringComparer.Ordinal);
        }
        if (_songMusicClassLabelMap is null)
        {
            var allClasses = await _songMusicClassesRepo.GetAllAsync(ct).ConfigureAwait(false);
            _songMusicClassLabelMap = allClasses.ToDictionary(c => c.ClassCode, c => c.NameJa, StringComparer.Ordinal);
        }
        if (_trackKindMap is null)
        {
            _trackKindMap = (await _trackContentKindsRepo.GetAllAsync(ct).ConfigureAwait(false))
                .ToDictionary(k => k.KindCode, StringComparer.Ordinal);
        }
        if (_sizeVariantMap is null)
        {
            _sizeVariantMap = (await _songSizeVariantsRepo.GetAllAsync(ct).ConfigureAwait(false))
                .ToDictionary(v => v.VariantCode, StringComparer.Ordinal);
        }
        if (_partVariantMap is null)
        {
            _partVariantMap = (await _songPartVariantsRepo.GetAllAsync(ct).ConfigureAwait(false))
                .ToDictionary(v => v.VariantCode, StringComparer.Ordinal);
        }
        if (_bgmCueByKey is null)
        {
            var cueByKey = new Dictionary<(int SeriesId, string MNoDetail), BgmCue>();
            foreach (var cue in _ctx.BgmCuesBySeries.Values.SelectMany(x => x)) cueByKey[(cue.SeriesId, cue.MNoDetail)] = cue;
            _bgmCueByKey = cueByKey;
        }
        if (_bgmCueRecordings is null)
        {
            // 収録盤は、使用曲の記録を出す回があるときだけ読む（無ければ空の辞書）。
            _bgmCueRecordings = _ctx.EpisodeUsesByEpisode.Count > 0
                ? await BgmCueRecordingsLoader.LoadAsync(_factory, ct).ConfigureAwait(false)
                : new Dictionary<(int SeriesId, string MNoDetail), List<BgmCueRecording>>();
        }
        if (_seriesPartHist is null || _globalPartHist is null)
        {
            BuildPartLengthHistograms();
        }
        if (_subtitleMetricCards is null)
        {
            // まだ出さない話（HiddenEpisodeIds）は、歴代サブタイトル統計のページと同じく母集団から除く。
            var metricsRepo = new SubtitleStatsRepository(_factory, _ctx.HiddenEpisodeIds.ToList());
            _subtitleMetricCards = SubtitleMetricStats.Build(
                await metricsRepo.GetTitleMetricsByEpisodeAsync(ct).ConfigureAwait(false));
        }
        _subtitleBuildPointCaption ??= BuildSubtitleCoverageCaption();
    }

    // ── サブタイトル分析専用の参照点キャプション（全ページ共通なので 1 度だけ組み立てる） ──
    private string? _subtitleBuildPointCaption;

    /// <summary>
    /// サブタイトル分析の参照点キャプションを組み立てる。
    /// 分析の母集団（<see cref="Pipeline.TitleCharIndex"/>）は「サブタイトル文字統計が登録済みの
    /// 全エピソード」であり、放送済みかどうかを問わない（先行判明したサブタイトルも登録され次第
    /// 比較対象になる）。そのためパート尺統計と同じ「最新放送済話」ではなく、サブタイトル統計
    /// ページのカバレッジラベルと同じ <see cref="StatsCoverageLabel.FindLatestTvEpisodeWithSubtitle"/>
    /// （サブタイトル登録済みの最新 TV 話。未放送回も対象）を参照点にする。
    /// 参照点が放送済みならパート尺統計側と同一書式（「『名探偵プリキュア！』第22話(2026.6.28)時点」）、
    /// まだ放送前なら「『名探偵プリキュア！』第36話(2026.10.4放送予定)まで」とする（<see cref="StatsCoverageLabel.BuildSubtitle"/>）。
    /// </summary>
    private string BuildSubtitleCoverageCaption()
    {
        return StatsCoverageLabel.BuildSubtitle(
            StatsCoverageLabel.FindLatestTvEpisodeWithSubtitle(_ctx), _ctx.BuildStartedAt);
    }

    /// <summary>偏差値ゲージ背景のヒストグラムのビン数。ビン幅は (75-25)/25 = 偏差値 2.0 刻み。</summary>
    private const int HistBinCount = 25;

    /// <summary>
    /// パート尺ヒストグラムを全 (シリーズ, パート種別) と全 (歴代, パート種別) について一括構築する。
    /// 母集団は順位・偏差値 SQL（<see cref="EpisodePartsRepository.GetAllPartLengthStatsAsync"/>）と
    /// 同一：非削除エピソード × AVANT/PART_A/PART_B の SUM(oa_length)。偏差値式も SQL と同じ
    /// 50 + 10 × (x - AVG) / STDDEV_POP を使い、ゲージ上のマーカー位置と分布が正確に重なるようにする。
    /// </summary>
    private void BuildPartLengthHistograms()
    {
        var statParts = new[] { "AVANT", "PART_A", "PART_B" };
        var seriesValues = new Dictionary<(int SeriesId, string PartType), List<int>>();
        var globalValues = new Dictionary<string, List<int>>(StringComparer.Ordinal);

        foreach (var (episodeId, parts) in _ctx.EpisodePartsByEpisode)
        {
            // EpisodeById は SiteDataLoader が非削除のみロード済み。引けないエピソードは母集団外。
            if (!_ctx.EpisodeById.TryGetValue(episodeId, out var ep)) continue;

            foreach (var grp in parts
                .Where(p => statParts.Contains(p.PartType, StringComparer.Ordinal) && p.OaLength.HasValue)
                .GroupBy(p => p.PartType, StringComparer.Ordinal))
            {
                int sum = grp.Sum(p => (int)p.OaLength!.Value);

                var seriesKey = (ep.SeriesId, grp.Key);
                if (!seriesValues.TryGetValue(seriesKey, out var sList))
                {
                    seriesValues[seriesKey] = sList = new List<int>();
                }
                sList.Add(sum);

                // 歴代の分布は本線の TV の話だけで作る（スピンオフの話はその作品の中の分布にだけ入れる）
                if (!_ctx.IsMainlineTvSeries(ep.SeriesId)) continue;
                if (!globalValues.TryGetValue(grp.Key, out var gList))
                {
                    globalValues[grp.Key] = gList = new List<int>();
                }
                gList.Add(sum);
            }
        }

        _seriesPartHist = seriesValues.ToDictionary(kv => kv.Key, kv => BuildHistogramBins(kv.Value));
        _globalPartHist = globalValues.ToDictionary(kv => kv.Key, kv => BuildHistogramBins(kv.Value), StringComparer.Ordinal);
    }

    /// <summary>尺秒のリストを偏差値 25〜75 のビンに割り、最頻ビン = 100 で正規化した高さ % 配列を返す。
    /// 範囲外の偏差値は端のビンに丸める（ゲージマーカーのクランプと同じ扱い）。
    /// 件数 1 以上のビンは最低 6% の高さを保証して「存在するが少ない」が見えるようにする。</summary>
    private static int[] BuildHistogramBins(List<int> seconds)
    {
        // SQL 側は NULLIF(std, 0) で偏差値 NULL（≒ 全話同尺）になるが、ここでは中央ビンに積む。
        // 計算はサブタイトル分析のゲージと共通（HensachiGauge）。
        return HensachiGauge.Bins(seconds.Select(v => (double)v).ToList());
    }

    /// <summary>エピソード 1 件分の詳細ページをレンダリングしてファイルへ書き出し、URL パスを返す。
    /// 並列レンダリングフェーズから複数スレッドで同時に呼ばれるため、本メソッド以下の経路は
    /// 共有状態への書き込みを行わない（出力ファイルパスはページごとに異なるため書き出しは安全。
    /// サマリ・sitemap 記録は呼び出し側が逐次フェーズで行う）。</summary>
    private async Task<string> RenderOneAsync(Series series, Episode ep, CancellationToken ct)
    {
        // ピンポイントビルドで書かないページは、組み立てごと飛ばす。
        string targetUrl = PathUtil.EpisodeUrl(series.Slug, ep.SeriesEpNo);
        if (!_page.IsTarget(targetUrl)) return targetUrl;

        // 同シリーズ内の前後話を引き当てる（一覧から自分のインデックスを探す）。
        var siblings = _ctx.EpisodesBySeries[series.SeriesId];
        var idx = -1;
        for (int i = 0; i < siblings.Count; i++)
        {
            if (siblings[i].EpisodeId == ep.EpisodeId) { idx = i; break; }
        }
        Episode? prev = (idx > 0) ? siblings[idx - 1] : null;
        Episode? next = (idx >= 0 && idx + 1 < siblings.Count) ? siblings[idx + 1] : null;

        // 物語が地続きの続編（series.relation_to_parent = 'SEQUEL'。『ふたりはプリキュア』→『Max Heart』、
        // 『Yes！プリキュア5』→『5GoGo！』の 2 組）では、シリーズ境界をまたいで前後話をつなぐ。
        // またいだ側はどの作品の話か分かるよう、ラベル先頭に『正式タイトル』を前置する
        // （前後話カードの URL も相手シリーズの slug で組む）。
        Series prevOwner = series;
        Series nextOwner = series;
        if (prev is null
            && string.Equals(series.RelationToParent, "SEQUEL", StringComparison.Ordinal)
            && series.ParentSeriesId is int parentId
            && _ctx.SeriesById.TryGetValue(parentId, out var predecessor)
            && _ctx.EpisodesBySeries.TryGetValue(parentId, out var predEpisodes)
            && predEpisodes.Count > 0)
        {
            prev = predEpisodes[^1];
            prevOwner = predecessor;
        }
        if (next is null)
        {
            var successor = _ctx.Series.FirstOrDefault(x =>
                x.ParentSeriesId == series.SeriesId
                && string.Equals(x.RelationToParent, "SEQUEL", StringComparison.Ordinal));
            if (successor is not null
                && _ctx.EpisodesBySeries.TryGetValue(successor.SeriesId, out var succEpisodes)
                && succEpisodes.Count > 0)
            {
                next = succEpisodes[0];
                nextOwner = successor;
            }
        }
        string prevSeriesPrefix = prevOwner.SeriesId != series.SeriesId ? $"『{prevOwner.Title}』" : "";
        string nextSeriesPrefix = nextOwner.SeriesId != series.SeriesId ? $"『{nextOwner.Title}』" : "";

        // サブタイトル解禁時刻（前話の予告がまだ放送されていない話を全ページでぼかす機能）。
        // 自分自身・前話・次話それぞれの解禁時刻を引いておく（無ければ null＝ガード不要）。
        DateTimeOffset? ownRevealAt = SubtitleGuardRenderer.RevealAtFor(ep.EpisodeId, _ctx.SubtitleRevealAtByEpisodeId);
        DateTimeOffset? prevRevealAt = prev != null
            ? SubtitleGuardRenderer.RevealAtFor(prev.EpisodeId, _ctx.SubtitleRevealAtByEpisodeId) : null;
        DateTimeOffset? nextRevealAt = next != null
            ? SubtitleGuardRenderer.RevealAtFor(next.EpisodeId, _ctx.SubtitleRevealAtByEpisodeId) : null;

        // パート群とフォーマット表（本放送は ep.OnAirAt を起点に絶対時刻、配信は series.vod_intro を起点に累積秒）。
        // パート行は SiteDataLoader が全件ロード済み（episode_seq 昇順を維持）の辞書から引く。
        var parts = _ctx.EpisodePartsByEpisode.TryGetValue(ep.EpisodeId, out var cachedParts)
            ? cachedParts
            : Array.Empty<EpisodePart>();
        var formatTable = FormatTableBuilder.Build(parts, ep.OnAirAt, series.VodIntro, _ctx);

        // パート尺偏差値（AVANT/PART_A/PART_B のみ。対象パートが無い場合は空リスト）。
        // 表内の値表記から接頭辞「○○プリキュア内」「歴代」を取り除き、ヘッダ側で
        // 「『○○プリキュア』 / 歴代プリキュア全体」を 2 段ヘッダで示す方針。
        // 全エピソード分の偏差値は SiteDataLoader でビルド開始時に 1 度だけ算出して
        // BuildContext に詰めてあるので、本ループでは episode_id 経由の辞書参照に切り替える
        // （per-page で全件 CTE 集計を繰り返さないため）。
        // スピンオフの話は本線の歴代の順位・偏差値の母集合に入らないので、尺の偏差値表と記録バッジを出さない。
        bool isMainlineEpisode = _ctx.IsMainlineTvSeries(series.SeriesId);
        var partLengthStats = isMainlineEpisode && _ctx.PartLengthStatsByEpisode.TryGetValue(ep.EpisodeId, out var cachedPartStats)
            ? cachedPartStats
            : (IReadOnlyList<EpisodePartsRepository.PartLengthStat>)Array.Empty<EpisodePartsRepository.PartLengthStat>();
        // カード見出しに出す「この回の実尺」。統計の母集団と同じく OA 尺をパート種別ごとに合算する
        // （同種パートが 1 話に複数あるケースも統計 SQL の SUM(oa_length) と揃う）。
        var oaSecondsByPartType = parts
            .Where(p => p.OaLength.HasValue)
            .GroupBy(p => p.PartType)
            .ToDictionary(g => g.Key, g => g.Sum(p => (int)p.OaLength!.Value));
        var partLengthStatRows = partLengthStats.Select(s => new PartLengthStatRow
        {
            PartName = s.PartTypeNameJa,
            PartCss = FormatTableBuilder.PaletteCss(s.PartType),
            DurationLabel = oaSecondsByPartType.TryGetValue(s.PartType, out var oaSec)
                ? HtmlUtil.FormatSeconds(oaSec)
                : "",
            SeriesRank = s.SeriesRank,
            SeriesTotal = s.SeriesTotal,
            SeriesHensachi = s.SeriesHensachi.ToString("0.00"),
            SeriesGaugePct = HensachiGaugePercent(s.SeriesHensachi),
            SeriesHist = _seriesPartHist!.TryGetValue((series.SeriesId, s.PartType), out var sHist)
                ? sHist
                : Array.Empty<int>(),
            GlobalRank = s.GlobalRank,
            GlobalTotal = s.GlobalTotal,
            GlobalHensachi = s.GlobalHensachi.ToString("0.00"),
            GlobalGaugePct = HensachiGaugePercent(s.GlobalHensachi),
            GlobalHist = _globalPartHist!.TryGetValue(s.PartType, out var gHist)
                ? gHist
                : Array.Empty<int>()
        }).ToList();

        // h1 直下の歴代記録バッジ（歴代 10 位以内、またはシリーズ内で最長・最短の尺を持つ回）。
        var recordBadges = BuildRecordBadges(partLengthStats);

        // パート尺統計表のヘッダ用に、当該シリーズの正式タイトル（series.title）をテンプレに渡す。
        // 後段：略称（series.title_short）は生成・UI ともに一切使わない方針に変更し、
        // シリーズ表記は正式名（Title）を使う。プロパティ名は SeriesTitleShortQuoted の
        // ままだが（既存テンプレ参照との互換のため）、中身は常に正式タイトルの『〜』囲み文字列となる。
        string seriesTitleShortQuoted = $"『{series.Title}』";

        // パート尺統計カードの「シリーズ内」スコープラベルには、サイト共通の「title_short を
        // 表示しない」ルールの例外として、当該シリーズの略称（series.title_short）を『』で
        // 括った表記を使う。狭いカード幅に正式タイトルが収まらないための個別最適。
        // title_short が未設定のシリーズは正式タイトルにフォールバックする。
        string seriesScopeShortQuoted = !string.IsNullOrWhiteSpace(series.TitleShort)
            ? $"『{series.TitleShort}』"
            : $"『{series.Title}』";

        // ビルド時点でサブタイトル解禁前の話か。ページタイトル・JSON-LD・共有文は、タブや共有先で
        // ぼかしの外に出るため、解禁前は題名を載せずに作り、解禁時刻を過ぎたら subtitle-embargo.js が差し替える。
        // サブタイトル分析の節と共有ボタンは作っておき、解禁時刻までは subtitle-embargo.js が隠す。
        bool ownEmbargoed = SubtitleGuardRenderer.IsEmbargoedAt(ownRevealAt, _ctx.BuildStartedAt);
        string ownRevealAtIso = ownEmbargoed ? SubtitleGuardRenderer.ToRevealAtIso(ownRevealAt!.Value) : "";

        // 文字情報 HTML を作る（既存 BuildTitleInformationPerCharAsync の移植）。
        // 解禁前の話も作り、題名の文字そのものが並ぶので、テンプレ側で解禁時刻つきの枠に入れて隠す。
        // サブタイトル分析（初登場の文字・ここだけの文字など）は本線の TV の話を母集合にするので、スピンオフの話には出さない。
        string titleCharInfoHtml = "";
        if (isMainlineEpisode && !string.IsNullOrEmpty(ep.TitleCharStats))
        {
            titleCharInfoHtml = await _titleCharInfo.RenderAsync(ep, ct).ConfigureAwait(false);
        }
        else if (isMainlineEpisode && !string.IsNullOrEmpty(ep.TitleText))
        {
            // サブタイトル未確定（誌面で未定 / 非公開）の話は統計対象が存在しないため警告しない。
            // 統計を作れるはずなのに欠けている話だけを警告に残す。
            _ctx.Logger.Warn(
                $"title_char_stats が未生成: episode_id={ep.EpisodeId} ({series.Slug} #{ep.SeriesEpNo})。" +
                "Catalog 側のサブタイトル編集で再計算してください。");
        }

        // 主題歌（OP / ED / 挿入歌）。
        // episode_theme_songs.seq 列が「エピソード内の劇中順」を表す汎用カラムなので、
        // seq 昇順が第 1 キー。OP/ED が冒頭・末尾とは限らない作品でも、運用者が seq に任意の順を
        // 入れていれば自然に再現される。
        // 同じ枠が本放送と円盤・配信で差し替えられているとき（is_broadcast_only=0 / 1 の 2 行並立）は、
        // 実際に先に流れた本放送限定行を先に置く。
        var themes = (_ctx.ThemeSongsByEpisode.TryGetValue(ep.EpisodeId, out var cachedThemes)
                ? cachedThemes
                : (IReadOnlyList<EpisodeThemeSong>)Array.Empty<EpisodeThemeSong>())
            .OrderBy(x => x.Seq)
            .ThenByDescending(x => x.IsBroadcastOnly)
            .ToList();
        var themeRows = await BuildThemeRowsAsync(themes, ct).ConfigureAwait(false);

        // クレジット階層（エピソードスコープのもののみ）。
        static int KindOrder(string k) => k switch { "OP" => 1, "ED" => 2, _ => 999 };
        // クレジット行は SiteDataLoader が全件ロード済み（is_deleted=0、credit_seq, credit_id 昇順）の
        // 辞書から引く。保険の論理削除フィルタは旧経路と同じく残す。
        var credits = (_ctx.CreditsByEpisode.TryGetValue(ep.EpisodeId, out var cachedCredits)
                ? cachedCredits
                : (IReadOnlyList<Credit>)Array.Empty<Credit>())
            .Where(c => !c.IsDeleted)
            .OrderBy(c => KindOrder(c.CreditKind))
            .ThenBy(c => c.CreditKind, StringComparer.Ordinal)
            .ToList();
        // 描画は全版（本放送版を含む）。同じ種別の中は 共通 → 本放送 → Blu-ray・配信 の順。
        var displayCredits = (_ctx.CreditsByEpisodeForDisplay.TryGetValue(ep.EpisodeId, out var cachedDisplayCredits)
                ? cachedDisplayCredits
                : (IReadOnlyList<Credit>)Array.Empty<Credit>())
            .Where(c => !c.IsDeleted)
            .OrderBy(c => KindOrder(c.CreditKind))
            .ThenBy(c => c.CreditKind, StringComparer.Ordinal)
            .ThenBy(c => CreditMediaVersions.SortOrder(c.MediaVersion))
            .ToList();

        // credit_kinds マスタから日本語名（"オープニングクレジット" / "エンディングクレジット" 等）を取り出す。
        // プレビュー側の RenderOneCreditFromDbAsync と同じ参照ルート。
        if (_creditKindLabelMap is null)
        {
            var allKinds = await _creditKindsRepo.GetAllAsync(ct).ConfigureAwait(false);
            _creditKindLabelMap = allKinds.ToDictionary(k => k.KindCode, k => k.NameJa, StringComparer.Ordinal);
        }

        var creditBlocks = new List<CreditBlockView>();
        foreach (var c in displayCredits)
        {
            var html = await _creditRenderer.RenderAsync(c, _ctx.Logger, ct).ConfigureAwait(false);
            creditBlocks.Add(new CreditBlockView
            {
                CreditKindLabel = CreditHeadingLabel(c, _creditKindLabelMap),
                Html = html
            });
        }

        // スタッフ情報（クレジット階層から、作品の表の行のある役職を抽出）。
        // クレジットセクションとは別に「主要スタッフ」セクションとして上部基本情報の近くに出す。
        // 仮クレジットの回は仮の credits（ページのクレジットには出さない）を足して札を作り、解禁前の話は名前をぼかしの枠に入れる。
        var staffCredits = _ctx.ProvisionalCreditsByEpisode.TryGetValue(ep.EpisodeId, out var provisionalCredits)
            ? credits.Concat(provisionalCredits.Where(c => !c.IsDeleted)).ToList()
            : credits;
        var staffRows = BuildStaffRows(staffCredits, series, ownRevealAt);

        // チーフの組み合わせの通算回数（絵コンテと演出 / 演出と作画監督 / 脚本・演出・作画監督）。スタッフ行の下に開閉の枠で添える。
        var staffCombos = BuildStaffCombos(series, ep);
        // 開閉の枠の中のカードは、役職ごと・人ごとのカード（何回目・前の回からどれくらいぶり）を先に、組み合わせのカードを後に並べる。
        var staffRoleCards = BuildStaffRoleCards(series, ep);
        // 数え方の断り。「『作品名』第N話まで」で、クレジットのある最新の TV の話を基準にする。
        string staffComboNote = _ctx.CreditCoverageEpisode is { } coverage
            ? $"（『{coverage.Series.Title}』第{coverage.Episode.SeriesEpNo}話までのデータで数えています）"
            : "";
        var staffComboCards = staffRoleCards.Concat(staffCombos).ToList();

        // BGM リスト（episode_uses）。パートごとのまとまりに、アバンからの通し番号を振る。
        var bgmList = BuildEpisodeBgmList(ep.EpisodeId);

        // 通算情報を 1 行にまとめる（基本情報を整理して行数を抑える）。
        // ラベルは「話数」「回数」を含めない短縮形（単位は値側の「第N話」「N話」「N回」が持つため、
        // タイルのラベルが長くて折り返す問題を避けつつ意味が通る）。
        // 各タイルには説明文（Help）を添え、テンプレ側でカード全体をツールチップのトリガにする。
        var totalsItems = new List<TotalsItem>
        {
            new TotalsItem
            {
                Label = "シリーズ内",
                Value = $"第{ep.SeriesEpNo}話",
                Help = $"『{series.Title}』内でのこのエピソードの話数です。"
            }
        };
        // 通算系の値は順序数ではなく累計数なので「第」を付けない（「1089話」「1103回」表記）。
        if (ep.TotalEpNo is int tep) totalsItems.Add(new TotalsItem
        {
            Label = "全プリキュアTV通算",
            Value = $"{tep}話",
            Help = "『ふたりはプリキュア』第1話から通算した、プリキュアTVシリーズ全体の話数です。"
        });
        if (ep.TotalOaNo is int toa) totalsItems.Add(new TotalsItem
        {
            Label = "全プリキュアTV通算放送",
            Value = $"{toa}回",
            Help = "『ふたりはプリキュア』第1話から通算した放送回数です。" +
                   "『映画プリキュアオールスターズNewStage』が放送された「スーパーヒーロー&ヒロイン夏休みスペシャル」（2013年8月25日）は除き、" +
                   "『ヒーリングっど♥プリキュア』と『デリシャスパーティ♡プリキュア』の各「おさらいセレクション」、" +
                   "および『映画HUGっと!プリキュア♡ふたりはプリキュア オールスターズメモリーズ』の3週連続放送は含みます。" +
                   "公式の放送1000回記念のカウントとも一致しています。"
        });
        if (ep.NitiasaOaNo is int nio) totalsItems.Add(new TotalsItem
        {
            Label = "全ニチアサ通算放送",
            Value = $"{nio}回",
            Help = "『とんがり帽子のメモル』が第29話でABC日曜朝8時30分枠へ移動し、いわゆる「ニチアサ」が始まった週から通算した放送回数です。" +
                   "ただし『新メイプルタウン物語とビックリマン』は毎週1回分としてカウントしています。" +
                   "また『ビックリマン』「きらきら特別増刊号」（1988年10月5日）は除き、" +
                   "「年末アニメ大会」（1988年12月28日）枠で振替放送となった『ビックリマン』第63話は含みます。" +
                   "プリキュア以降は全プリキュアTV通算放送と同期しています。"
        });

        // 「いま現在の参照点」キャプション。
        string buildPointCaption = BuildLatestAiredCaption(_ctx.LatestAiredTvEpisode);

        // ページネーション端ボタン用ラベル：上下ページネーションの「« 前話」「次話 »」を
        // 「« #N サブタイトル」「#N サブタイトル »」に置き換えるため。
        // サブタイトル部分は未解禁ならガード span で包む（番号自体はネタバレではないので素のまま）。
        // サブタイトル未確定話はプレースホルダ（ガード不要）で出す。
        string prevPagerLabelHtml = prev is not null
            ? $"#{prev.SeriesEpNo} {BuildSubtitleFragmentHtml(prev, prevRevealAt)}" : "";
        string nextPagerLabelHtml = next is not null
            ? $"#{next.SeriesEpNo} {BuildSubtitleFragmentHtml(next, nextRevealAt)}" : "";

        // アニメ雑誌サブタイトル掲載セクション。掲載状態フラグが登録され、かつ放送日を含む号が
        // 号マスタに登録されている場合のみ表示する（該当号が未登録なら担当号が確定しないため
        // 非表示のまま。号マスタへ当該号を登録すれば解消する）。
        string magazineStatusLabel = "", magazineStatusClass = "", magazineIssueLabel = "";
        if (ep.MagazineSubtitleStatus is { } magazineStatus)
        {
            var issue = MagazineIssueResolver.Resolve(_ctx.MagazineIssues, ep.OnAirDate);
            if (issue is null)
            {
                _ctx.Logger.Warn(
                    $"『{series.Title}』第{ep.SeriesEpNo}話: 雑誌掲載状態 {magazineStatus} が登録済みですが担当号を解決できず非表示（放送日を含む号が号マスタに未登録）");
            }
            else
            {
                magazineStatusLabel = MagazineSubtitleStatuses.LabelFor(magazineStatus);
                // バッジ配色用の CSS modifier（掲載=グリーン / 非公開=レッド / 未定=グレー塗り /
                // 掲載なし=枠線のみ。掲載なしだけ塗りを持たないのは「そこに枠が無かった」ことを
                // 視覚的に区別するため）。
                magazineStatusClass = magazineStatus switch
                {
                    MagazineSubtitleStatuses.Published => "magazine-subtitle-badge-published",
                    MagazineSubtitleStatuses.NotDisclosed => "magazine-subtitle-badge-not-disclosed",
                    MagazineSubtitleStatuses.NotListed => "magazine-subtitle-badge-not-listed",
                    _ => "magazine-subtitle-badge-undecided"
                };
                magazineIssueLabel =
                    $"{issue.IssueLabel} ({issue.ReleaseDate.Year}年{issue.ReleaseDate.Month}月{issue.ReleaseDate.Day}日発売)";
            }
        }

        // テンプレートに渡すモデル。
        var content = new EpisodeContentModel
        {
            ShopSeriesId = _ctx.ShopSeriesIds.Contains(series.SeriesId) ? series.SeriesId : 0,
            Series = new SeriesRefView
            {
                Slug = series.Slug,
                Title = series.Title,
                // 後段：略称（title_short）は使わない方針のため常に正式タイトルを詰める。
                // プロパティ名 TitleShort は既存テンプレ参照との互換のため温存。
                TitleShort = series.Title
            },
            Episode = new EpisodeView
            {
                SeriesEpNo = ep.SeriesEpNo,
                TotalEpNo = ep.TotalEpNo?.ToString() ?? "",
                TotalOaNo = ep.TotalOaNo?.ToString() ?? "",
                NitiasaOaNo = ep.NitiasaOaNo?.ToString() ?? "",
                TitleText = ep.TitleText,
                TitleRichHtml = ep.TitleRichHtml ?? "",  // ルビ付き HTML はそのまま流す
                TitleKana = ep.TitleKana ?? "",
                // h1「第N話「サブタイトル」」用（プレーンテキストをエスケープしてガード）。「」の中に置くので内側の「」は『』にする。
                SubtitleGuardedH1Html = SubtitleGuardRenderer.GuardPlainText(JapaneseQuotes.InQuotes(ep.TitleText), ownRevealAt),
                // サブタイトル未確定話のみ非空。テンプレ側は鉤括弧を出さず「第N話（サブタイトル「未定」）」の形で出す。
                SubtitlePlaceholder = string.IsNullOrEmpty(ep.TitleText) ? ep.TitleDisplayText : "",
                // subtitle-display 用（ルビ付き優先、無ければプレーン＋かな）。既存テンプレの分岐を
                // ここに集約し、テンプレ側は結果をそのまま出すだけにする。
                SubtitleGuardedDisplayHtml = BuildSubtitleDisplayHtml(ep, ownRevealAt),
                // 放送日時は「2004年2月1日 8:30〜9:00」フォーマット。
                // duration_minutes が NULL（尺未登録）のエピソードは「2004年2月1日 8:30」で出す。
                OnAirDateTime = FormatJpDateTimeWithDuration(ep.OnAirAt, ep.DurationMinutes),
                ToeiAnimSummaryUrl = ep.ToeiAnimSummaryUrl ?? "",
                ToeiAnimLineupUrl = ep.ToeiAnimLineupUrl ?? "",
                YoutubeTrailerUrl = ep.YoutubeTrailerUrl ?? "",
                // 埋め込み iframe 用に YouTube URL から動画 ID を抽出する（失敗時は空文字）。
                YoutubeId = YoutubeUtil.ExtractId(ep.YoutubeTrailerUrl),
                SpecialYoutubeTrailerUrl = ep.YoutubeSpecialTrailerUrl ?? "",
                SpecialYoutubeId = YoutubeUtil.ExtractId(ep.YoutubeSpecialTrailerUrl),
                CornerVideos = BuildCornerVideos(ep.EpisodeId)
            },
            FormatTable = formatTable,
            TitleCharInfoHtml = titleCharInfoHtml,
            TitleCharInfoRevealAt = ownRevealAtIso,
            // サブタイトル分析の節の中に出す偏差値カード。節と同じく本線の TV の話だけ（辞書に無い話は空）。
            SubtitleMetricCards = isMainlineEpisode && _subtitleMetricCards!.TryGetValue(ep.EpisodeId, out var metricCards)
                ? metricCards
                : Array.Empty<SubtitleMetricCard>(),
            PartLengthStats = partLengthStatRows,
            SeriesTitleShortQuoted = seriesTitleShortQuoted,
            SeriesScopeShortQuoted = seriesScopeShortQuoted,
            ThemeSongs = themeRows,
            CreditBlocks = creditBlocks,
            Staff = staffRows,
            StaffCombos = staffCombos,
            StaffRoleCards = staffRoleCards,
            StaffComboNote = staffComboNote,
            StaffComboCards = staffComboCards,
            RecordBadges = recordBadges,
            BgmList = bgmList,
            Totals = totalsItems,
            BuildPointCaption = buildPointCaption,
            SubtitleBuildPointCaption = _subtitleBuildPointCaption ?? "",
            CoverageLabel = _ctx.CreditCoverageLabel,
            MagazineStatusLabel = magazineStatusLabel,
            MagazineStatusClass = magazineStatusClass,
            MagazineIssueLabel = magazineIssueLabel,
            PrevUrl = prev != null ? PathUtil.EpisodeUrl(prevOwner.Slug, prev.SeriesEpNo) : "",
            PrevLabel = prev != null ? prevSeriesPrefix + BuildPagerTitleAttrLabel(prev, prevRevealAt) : "",
            NextUrl = next != null ? PathUtil.EpisodeUrl(nextOwner.Slug, next.SeriesEpNo) : "",
            NextLabel = next != null ? nextSeriesPrefix + BuildPagerTitleAttrLabel(next, nextRevealAt) : "",
            PrevPagerLabelHtml = prevPagerLabelHtml,
            NextPagerLabelHtml = nextPagerLabelHtml,
            // シリーズ境界をまたぐときだけ埋まる『正式タイトル』。カード内でサブタイトルの上に別行で出す。
            PrevSeriesTitle = prevSeriesPrefix,
            NextSeriesTitle = nextSeriesPrefix,
            // 次話が無いときの但し書き。放送中のシリーズなら続きが控えている意味で (COMING SOON) を出し、
            // 完結済みシリーズの最終話では何も出さない（前話が無いときと同じ空欄扱い）。
            NextAbsentLabel = (next == null && (series.EndDate is null || series.EndDate >= DateOnly.FromDateTime(DateTime.Now)))
                ? "(COMING SOON)"
                : "",
            // 同シリーズ全話分の話数ページネーションを「圧縮表示」用に整形しておく
            // （現在話の前後 ±2 件 + 先頭・末尾 + 省略記号「…」、典型的な Web ページネーション風）。
            Pagination = BuildPagination(siblings, ep, series.Slug)
        };

        // MetaDescription を実データから動的に組み立てる。
        // 単純な定型文「N話のフォーマット表・スタッフ・主題歌情報」だと全エピソードで重複コンテンツ化し、
        // SERP の CTR にも反映されにくいため、放送日・主要スタッフ 2 役職・OP/ED の楽曲名まで含めて
        // 個別性の高い 140 字目安の説明文を作る。
        // 解禁前の話は、ぼかしの外に出る meta description と JSON-LD にスタッフ名を載せない。
        var staffRowsForMeta = ownEmbargoed ? Array.Empty<StaffRow>() : staffRows;
        var metaDescription = BuildMetaDescription(series, ep, staffRowsForMeta);

        // エピソード詳細の構造化データは Schema.org の TVEpisode 型。
        string baseUrl = _ctx.Config.BaseUrl;
        string episodeUrl = PathUtil.EpisodeUrl(series.Slug, ep.SeriesEpNo);
        var jsonLdDict = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "TVEpisode",
            // サブタイトル未確定話は誌面文言の引用プレースホルダを構造化データに載せず「第N話」で識別する。
            // 解禁前の話も題名を載せず「第N話」にする。
            ["name"] = string.IsNullOrEmpty(ep.TitleText) || ownEmbargoed ? $"第{ep.SeriesEpNo}話" : ep.TitleText,
            ["episodeNumber"] = ep.SeriesEpNo,
            ["datePublished"] = ep.OnAirAt.ToString("yyyy-MM-dd"),
            ["inLanguage"] = "ja",
            // 構造化データの description は MetaDescription と同じ文面を流用。これにより検索エンジンが
            // 同じエピソードに関する記述として OGP と JSON-LD を整合的に解釈できる。
            ["description"] = metaDescription
        };
        if (!string.IsNullOrEmpty(baseUrl)) jsonLdDict["url"] = baseUrl + episodeUrl;
        // 親シリーズ参照を partOfSeries に埋め込み（TVEpisode → TVSeries の入れ子）。
        var partOfSeries = new Dictionary<string, object?>
        {
            ["@type"] = "TVSeries",
            ["name"] = series.Title
        };
        if (!string.IsNullOrEmpty(baseUrl)) partOfSeries["url"] = baseUrl + PathUtil.SeriesUrl(series.Slug);
        jsonLdDict["partOfSeries"] = partOfSeries;

        // 演出役職の人物（"演出" 単独行または「絵コンテ・演出」統合行から取り出す）を director プロパティに、
        // 脚本役職の人物を creator プロパティに、それぞれ Person 型の配列として埋め込む。
        // 単独役職に複数人いる場合は配列、1 人だけでも配列のまま渡す（Schema.org 仕様上いずれも有効）。
        // 人物が居ない場合は当該プロパティを出力しない。
        var directorPersons = ExtractDirectorPersons(staffRowsForMeta);
        if (directorPersons.Count > 0)
        {
            jsonLdDict["director"] = directorPersons
                .Select(name => new Dictionary<string, object?>
                {
                    ["@type"] = "Person",
                    ["name"] = name
                })
                .ToArray();
        }
        var screenplayPersons = ExtractScreenplayPersons(staffRowsForMeta);
        if (screenplayPersons.Count > 0)
        {
            // 脚本は creator ロールでラップ（"脚本" という日本語の役職名を roleName に明示）。
            jsonLdDict["creator"] = screenplayPersons
                .Select(name => new Dictionary<string, object?>
                {
                    ["@type"] = "Role",
                    ["roleName"] = "脚本",
                    ["creator"] = new Dictionary<string, object?>
                    {
                        ["@type"] = "Person",
                        ["name"] = name
                    }
                })
                .ToArray();
        }

        var jsonLd = JsonLdBuilder.Serialize(jsonLdDict);

        // シリーズタイトルは『』で囲む（ページ <title>・OG・シェア文に共通で反映される）。
        // サブタイトル未確定話は鉤括弧を出さず「第N話（サブタイトル「未定」）」の形にする。
        string fullPageTitle = string.IsNullOrEmpty(ep.TitleText)
            ? $"『{series.Title}』 第{ep.SeriesEpNo}話{ep.TitleDisplayText}"
            : $"『{series.Title}』 第{ep.SeriesEpNo}話「{JapaneseQuotes.InQuotes(ep.TitleText)}」";

        var layout = new LayoutModel
        {
            // 解禁前の話は「第N話」だけにする（共有文もここから作られる）。題名入りのタイトルは
            // RevealedPageTitle で渡し、解禁後に subtitle-embargo.js がタブのタイトルと共有文を差し替える。
            PageTitle = ownEmbargoed ? $"『{series.Title}』 第{ep.SeriesEpNo}話" : fullPageTitle,
            SubtitleRevealAt = ownRevealAtIso,
            RevealedPageTitle = ownEmbargoed ? fullPageTitle : "",
            MetaDescription = metaDescription,
            Breadcrumbs = new[]
            {
                new BreadcrumbItem { Label = "ホーム", Url = "/" },
                new BreadcrumbItem { Label = "歴代プリキュアシリーズ", Url = "/series/" },
                new BreadcrumbItem { Label = series.Title, Url = PathUtil.SeriesUrl(series.Slug) },
                new BreadcrumbItem { Label = $"第{ep.SeriesEpNo}話", Url = "" }
            },
            OgType = "video.episode",
            JsonLd = jsonLd
        };

        // 専用カードは解禁前の話も題名入りで作る。カードは画像なのでサイト側のガード（ぼかし＋解禁時刻での自動解除）を
        // 効かせられないため、解禁前の話は解禁時刻までページの共有ボタンを隠し（subtitle-embargo.js）、
        // サイトから共有させないことで題名入りのカードが広まるのを抑える。
        layout.OgCard = BuildOgCard(series, ep, content);

        // サブタイトル欄は、本編のテロップと同じ体裁（作品のテロップ書体・白い字に黒フチと影）の画像で見せる。
        // 解禁前の話も画像を描くが、画像はぼかせないので、ページでは解禁時刻を添えて、解禁されるか閲覧者が先の題を見る設定に
        // するまでは画像を隠し、ぼかした HTML のサブタイトルを出す（subtitle-embargo.js が切り替える）。
        // サブタイトル未確定の話はプレースホルダの HTML のまま。
        // 画像にするかの判定と材料は、ビルド冒頭の作り置きの確認と同じ SubtitleTelopRequest で決める。
        if (SubtitleTelopRequest.For(series, ep, _ctx) is { } telopRequest)
        {
            var telop = _page.RenderSubtitleTelop(telopRequest);
            if (telop is not null)
            {
                content.Episode.SubtitleTelopSrc = telop.Src;
                content.Episode.SubtitleTelopWidth = telop.Width;
                content.Episode.SubtitleTelopHeight = telop.Height;
                content.Episode.SubtitleTelopRevealAt = ownRevealAtIso;
            }
        }

        // レンダリングとファイル書き出しまでを並列フェーズ内で実施する。
        // サマリ・sitemap 記録は呼び出し側（GenerateAsync）が元のページ順で逐次実行する。
        _page.RenderAndWriteFile(episodeUrl, "episode-detail.sbn", content, layout);
        return episodeUrl;
    }

    // ════════════════════ OGP カード ════════════════════

    /// <summary>
    /// 統合ラベル（「絵コンテ・演出」）を、構成役職ごとに色を分けた断片列へ分解する。
    /// 単独役職の行は断片化しない（空配列を返し、呼び出し側の単色ラベルにフォールバックする）。
    /// </summary>
    private static IReadOnlyList<OgCardLabelPart> BuildLabelParts(StaffRow staff)
    {
        if (staff.SubRoleLinks.Count < 2) return Array.Empty<OgCardLabelPart>();

        var parts = new List<OgCardLabelPart>();
        foreach (var link in staff.SubRoleLinks)
        {
            // 区切りの「・」は色を持たせず、役職名だけを色分けする。
            if (parts.Count > 0) parts.Add(new OgCardLabelPart("・", ""));
            parts.Add(new OgCardLabelPart(link.Label, link.ColorHex));
        }
        return parts;
    }

    /// <summary>タグを含み得る表示文字列から素のテキストだけを取り出す（カードは画像なのでマークアップを持てない）。</summary>
    private static string StripTags(string html) =>
        System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(AliasNote.StripNotes(html), "<[^>]+>", "")).Trim();

    /// <summary>
    /// エピソード詳細ページの OGP カードを組み立てる。
    /// 載せるのは「話数・作品名（右上の透かし）→ サブタイトル（その作品の本編テロップの書体）→ 放送日 → 各話スタッフ」だけ。
    /// 通算話数や尺構成はカードでは読まれない情報なので載せず、見出しとスタッフを大きく組む。
    /// </summary>
    private OgCardSpec BuildOgCard(Series series, Episode ep, EpisodeContentModel content)
    {
        // メインスタッフは役職と担当者の対で流し込む（カード側でラベルと値を色分けして表示する）。
        var staff = content.Staff
            .Where(s => !string.IsNullOrWhiteSpace(s.NamesLine))
            .Select(s => new OgCardFactLine(s.RoleLabel, StripTags(s.NamesLine))
            {
                // 役職名の色はサイトの役職バッジと同じ色（作品の表の行の色）に揃える。
                LabelColorHex = s.ColorHex,
                // 「絵コンテ・演出」のような統合行は RoleCode を持たないので、
                // 構成役職ごとに色を分けた断片として組む（束ねた全体が無彩色に落ちるのを防ぐ）。
                LabelParts = BuildLabelParts(s)
            })
            .ToArray();

        return new OgCardSpec(
            // 作品名と話数は右上の透かし（話数を大きく、作品名をその脇に）で見せるので、前置きの行は置かない。
            Kicker: "",
            // サブタイトル未確定話は誌面文言のプレースホルダをそのまま主題に据える。
            Title: string.IsNullOrEmpty(ep.TitleText) ? ep.TitleDisplayText : ep.TitleText,
            // 放送日と放送枠（「2004年2月1日 8:30〜9:00」、深夜の回は前の日の「26:00〜26:30」）。枠の長さ（episodes.duration_minutes）が無い話は開始の時刻だけ。
            Subtitle: JpDateFormat.BroadcastDateTime(ep.OnAirAt, ep.DurationMinutes))
        {
            // サブタイトルはサイト本体と同じくルビ付きで組む（title_rich_html が無い話は素で組まれる）。
            TitleRubyHtml = ep.TitleRichHtml ?? "",
            // 作品の本編テロップと同じ書体（作品の書体の表のサブタイトルの行が指す fonts.render_font_name）。無ければ既定の見出し書体。
            TitleFontFamily = series.FontSubtitle ?? "",
            // サブタイトルは本編のテロップの体裁で組む。作品の書体の表に装飾があれば、エピソード詳細のテロップ画像と同じ装飾
            // （カード用に 1 行にし、外へ広く広がる光を狭める）で描き、無ければ白い字に黒フチと影で組む。
            TitleTelopStyle = true,
            // 振り仮名と装飾はサブタイトルテロップ（エピソード詳細のテロップ画像）と同じ作品ごと・回ごとの組み方で描く。
            TitleRubyProfile = SubtitleTelopRequest.For(series, ep, _ctx)?.Profile ?? SubtitleTelopProfile.FromSeries(series),
            BandColorHex = OgCardColors.Episode,
            Watermark = $"第{ep.SeriesEpNo}話",
            WatermarkAside = series.Title,
            InlineFacts = staff
        };
    }

    /// <summary>
    /// 「いま現在」キャプションを組み立てる。例: 「『キミとアイドルプリキュア♪』第14話(2026.5.3)時点」。
    /// サイト共通のカバレッジラベル（<see cref="Utilities.StatsCoverageLabel.EpisodePoint"/>）と同じ書式。
    /// 対象エピソードが存在しない場合は空文字を返す（テンプレ側で表示自体を抑止する）。
    /// シリーズ表記は正式名を使う（TitleShort は「『プリキュア』第N話時点」のような曖昧な表記を生むため使わない）。
    /// </summary>
    private static string BuildLatestAiredCaption((Series Series, Episode Episode)? latest)
        => latest is { } la ? StatsCoverageLabel.EpisodePoint(la.Series, la.Episode) : "";

    /// <summary>主題歌行を表示用 DTO に変換する（縦リスト 1 行表現）。 テンプレ側で「OP「タイトル」 うた：歌唱者」のように 1 行ずつ並べる前提。 楽曲タイトルは詳細ページへのリンクを張れるよう、SongLink プロパティで URL を渡す。</summary>
    // ── 主題歌・挿入歌セクション専用：構造化クレジット表示でマスタを参照するためのキャッシュ。
    //    全エピソードのループの最初に 1 度だけロードして、以後はメモリ参照で済ませる。
    private IReadOnlyDictionary<string, Role>? _themeRolesMap;
    private IReadOnlyDictionary<int, PersonAlias>? _themePersonAliasMap;
    private IReadOnlyDictionary<int, CharacterAlias>? _themeCharacterAliasMap;

    /// <summary>主題歌・挿入歌セクション用のマスタは BuildContext で事前展開済みのため、 単に参照を結びつけるだけの軽い同期処理。旧版は per-call DB 全件 SELECT 3 本を発火していた。</summary>
    private void EnsureThemeMastersLoaded()
    {
        _themeRolesMap ??= _ctx.RoleByCode;
        _themePersonAliasMap ??= _ctx.PersonAliasById;
        _themeCharacterAliasMap ??= _ctx.CharacterAliasById;
    }

    private async Task<IReadOnlyList<ThemeSongRow>> BuildThemeRowsAsync(
        IReadOnlyList<EpisodeThemeSong> themes,
        CancellationToken ct)
    {
        // 役職マスタ・名義マスタはエピソード横断で共有する（インスタンス変数キャッシュ）。
        EnsureThemeMastersLoaded();
        var roleMap = _themeRolesMap!;
        var personAliasMap = _themePersonAliasMap!;
        var characterAliasMap = _themeCharacterAliasMap!;

        // SongRecording / Song は SiteDataLoader が BuildContext.SongRecordingById /
        // SongById に全件辞書化済み。本ヘルパーは Task ベースを維持（呼び出し側互換）しつつ
        // 内部は同期辞書 lookup で完結する。
        Task<(SongRecording? rec, Song? song)> ResolveAsync(int srId)
        {
            SongRecording? rec = _ctx.SongRecordingById.TryGetValue(srId, out var r) ? r : null;
            Song? song = null;
            if (rec is not null && _ctx.SongById.TryGetValue(rec.SongId, out var s)) song = s;
            return Task.FromResult((rec, song));
        }

        // 構造化クレジット（song_credits / song_recording_singers）は SiteDataLoader が
        // 全件辞書化済み（BuildContext.SongCreditsBySong / SingersByRecording、並びは per-id 取得と同一）。
        // 旧実装の per-song / per-recording DB 引き＋ローカルキャッシュを同期 lookup に置き換える。
        Task<IReadOnlyList<SongCredit>> GetSongCreditsAsync(int songId)
            => Task.FromResult(_ctx.SongCreditsBySong.TryGetValue(songId, out var rows)
                ? rows
                : Array.Empty<SongCredit>());

        Task<IReadOnlyList<SongRecordingSinger>> GetSingersAsync(int songRecordingId)
            => Task.FromResult(_ctx.SingersByRecording.TryGetValue(songRecordingId, out var rows)
                ? rows
                : Array.Empty<SongRecordingSinger>());

        var rows = new List<ThemeSongRow>(themes.Count);
        // 同じ録音を OP・ED・挿入歌として何度か使った回は、カードを 1 枚にまとめる。
        // まとめるのは録音・インストゥルメンタルの印・本放送限定の印がすべて同じ行だけ（どれかが違えば見出しの書き方が変わるので別のカード）。
        // 2 回目以降の行は、最初の行のカードに区分バッジ・サイズ・再生ボタン・備考だけを足す。
        var rowByUsageKey = new Dictionary<(int SongRecordingId, bool IsInstrumental, bool IsBroadcastOnly), ThemeSongRow>();
        // サイズコード → サイズの名前（song_size_variants.name_ja）。
        var sizeLabelByCode = _sizeVariantMap is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : _sizeVariantMap.ToDictionary(kv => kv.Key, kv => kv.Value.NameJa, StringComparer.Ordinal);
        // seq 列が劇中順を表すため、Seq 昇順だけで劇中で流れる順番に並ぶ
        // （OP/ED/INSERT を区別する独自ソートは不要）。
        // 同じ枠の本放送 / 円盤・配信 差し替え（2 行並立）は、先に流れた本放送限定行を先に置く。
        // usage_actuality='CREDITED_NOT_BROADCAST' は
        // 「クレジットされているが実際には流れていない」ので、エピソード主題歌セクションには
        // 表示しない（クレジット側だけが事実として残る）。
        // 'BROADCAST_NOT_CREDITED' は逆に「クレジットなしで流れた」なので
        // エピソード側には表示する（クレジット側は CreditInvolvementIndex 巡回で除外済み）。
        foreach (var t in themes
            .Where(x => !string.Equals(x.UsageActuality, EpisodeThemeSongUsageActualities.CreditedNotBroadcast, StringComparison.Ordinal))
            .OrderBy(x => x.Seq)
            .ThenByDescending(x => x.IsBroadcastOnly))
        {
            var (rec, song) = await ResolveAsync(t.SongRecordingId).ConfigureAwait(false);
            // stage B-7：種別ラベルは song_music_classes マスタから NameJa を引く。
            // theme_kind と class_code は同じ表記体系（"OP" / "ED" / "INSERT" 等）で運用しているため、
            // theme_kind をそのままキーにできる。未登録コードのときは元の theme_kind 文字列を
            // フォールバックして表示（マスタ未投入や追加コードへの耐性）。
            // 遅延ロード：初回のみ song_music_classes 全件を取得して辞書化、以降はキャッシュ参照。
            if (_songMusicClassLabelMap is null)
            {
                var allClasses = await _songMusicClassesRepo.GetAllAsync(ct).ConfigureAwait(false);
                _songMusicClassLabelMap = allClasses.ToDictionary(c => c.ClassCode, c => c.NameJa, StringComparer.Ordinal);
            }
            string kindLabel = _songMusicClassLabelMap.TryGetValue(t.ThemeKind, out var classNameJa)
                ? classNameJa
                : t.ThemeKind;

            // その回で流れたサイズの名前（song_size_variants.name_ja）。サイズの指定が無ければ空でサイズを出さない。
            string sizeLabel = !string.IsNullOrEmpty(t.SongSizeVariantCode)
                && sizeLabelByCode.TryGetValue(t.SongSizeVariantCode!, out var sizeName)
                    ? sizeName
                    : "";

            // 再生ボタンで鳴らす配信音源（その回のサイズの音源があればそれ。無ければ歌入りで本編のサイズを優先。カラオケしか無ければ無し）。
            ThemeSongPlay? play = ThemeSongCardParts.ResolvePlay(
                _ctx.ThemeArtTracks, t.SongRecordingId, t.SongSizeVariantCode, sizeLabelByCode);

            var usageKey = (t.SongRecordingId, t.IsInstrumental == true, t.IsBroadcastOnly);
            if (rowByUsageKey.TryGetValue(usageKey, out var mergedRow))
            {
                ThemeSongCardParts.AddKind(mergedRow.Kinds, new ThemeSongKindEntry { Label = kindLabel });
                ThemeSongCardParts.AddDistinct(mergedRow.SizeLabels, sizeLabel);
                ThemeSongCardParts.AddPlay(mergedRow.Plays, play);
                continue;
            }

            // 楽曲詳細ページへのリンク URL を組み立てる（song_id が引けたときだけ）。
            // 録音単位のアンカー URL（筆頭録音はページ先頭、それ以外は #recording-N）。
            int? songId = song?.SongId;
            string songLink = songId.HasValue ? _ctx.SongLinkForRecording(t.SongRecordingId, songId.Value) : "";

            // 構造化クレジット由来の役職別 HTML を組む。
            // song_credits（作詞・作曲・編曲）と song_recording_singers（歌唱者）の両方を見て、
            // 構造化が無ければ Song.LyricistName / Song.ComposerName / Song.ArrangerName /
            // SongRecording.SingerName のフリーテキストにフォールバックする。
            string lyricsHtml = "";
            string lyricsRoleLabelHtml = "";
            string compositionHtml = "";
            string compositionRoleLabelHtml = "";
            string arrangementHtml = "";
            string arrangementRoleLabelHtml = "";
            string medleyArrangementHtml = "";
            string medleyArrangementRoleLabelHtml = "";
            IReadOnlyList<SongCredit> credits = Array.Empty<SongCredit>();
            if (song is not null)
            {
                credits = await GetSongCreditsAsync(song.SongId).ConfigureAwait(false);
                lyricsHtml = BuildCreditRoleHtml(credits, SongCreditRoles.Lyrics, song.LyricistName, personAliasMap);
                compositionHtml = BuildCreditRoleHtml(credits, SongCreditRoles.Composition, song.ComposerName, personAliasMap);
                arrangementHtml = BuildCreditRoleHtml(credits, SongCreditRoles.Arrangement, song.ArrangerName, personAliasMap);
                // 役職ラベルは roles マスタから引いてリンク化。未登録時はフォールバック固定文字列。
                lyricsRoleLabelHtml = _singerHtml.BuildSongRoleLabelLinkHtml(SongCreditRoles.Lyrics, roleMap, "作詞", credits);
                compositionRoleLabelHtml = _singerHtml.BuildSongRoleLabelLinkHtml(SongCreditRoles.Composition, roleMap, "作曲", credits);
                arrangementRoleLabelHtml = _singerHtml.BuildSongRoleLabelLinkHtml(SongCreditRoles.Arrangement, roleMap, "編曲", credits);
                // メドレー編曲（メドレーの曲の全体の編曲）は構造化行だけ。無い曲では行を出さない。
                medleyArrangementHtml = BuildCreditRoleHtml(credits, SongCreditRoles.MedleyArrangement, null, personAliasMap);
                if (!string.IsNullOrEmpty(medleyArrangementHtml))
                    medleyArrangementRoleLabelHtml = _singerHtml.BuildSongRoleLabelLinkHtml(SongCreditRoles.MedleyArrangement, roleMap, "メドレー編曲", credits);
            }

            string vocalistsHtml = "";
            // 歌唱者の平文（構造化優先。ビューの SingerName 用）。
            string vocalistsText = "";
            // stage B-5：「歌」役職ラベルもリンク化。役職統計ページに飛ばすことで、
            // 他の作詞・作曲・編曲と同じ扱いに揃える。テンプレ側ではハードコード文字列「歌」の代わりに
            // 本フィールドを描画する。rec が null（録音情報なし）でもラベル自体は出すケースは無いので
            // ここでは rec != null のときだけ解決する。
            string vocalistsRoleLabelHtml = "";
            // コーラス（BACKING_VOCALS 役）の行も歌と同じ青系バッジで併出する。
            // 該当録音にコーラス行が無ければ空文字列のままで、テンプレ側でも行を出さない。
            string chorusHtml = "";
            string chorusRoleLabelHtml = "";
            // 台詞（DIALOGUE 役）もコーラスと同じ扱いで併出する。該当行が無ければ空文字列のまま。
            string dialogueHtml = "";
            string dialogueRoleLabelHtml = "";
            string spokenWordHtml = "";
            string spokenWordRoleLabelHtml = "";
            if (rec is not null)
            {
                var singers = await GetSingersAsync(rec.SongRecordingId).ConfigureAwait(false);
                vocalistsHtml = _singerHtml.BuildVocalistsHtml(singers, rec.SingerName, personAliasMap, characterAliasMap);
                vocalistsText = CreditText.Vocalists(singers, rec.SingerName, personAliasMap, characterAliasMap, _ctx.UnitMembersByAlias);
                vocalistsRoleLabelHtml = _singerHtml.BuildSongRoleLabelLinkHtml(SongRecordingSingerRoles.Vocals, roleMap, "歌");
                chorusHtml = _singerHtml.BuildChorusHtml(singers, personAliasMap, characterAliasMap);
                if (!string.IsNullOrEmpty(chorusHtml))
                {
                    chorusRoleLabelHtml = _singerHtml.BuildSongRoleLabelLinkHtml(SongRecordingSingerRoles.Chorus, roleMap, "コーラス");
                }
                dialogueHtml = _singerHtml.BuildDialogueHtml(singers, personAliasMap, characterAliasMap);
                if (!string.IsNullOrEmpty(dialogueHtml))
                {
                    dialogueRoleLabelHtml = _singerHtml.BuildSongRoleLabelLinkHtml(SongRecordingSingerRoles.Dialogue, roleMap, "台詞");
                }
                // 語り（SPOKEN_WORD 役）も台詞と同じ扱いで併出する。該当行が無ければ空のまま。
                spokenWordHtml = _singerHtml.BuildSpokenWordHtml(singers, personAliasMap, characterAliasMap);
                if (!string.IsNullOrEmpty(spokenWordHtml))
                {
                    spokenWordRoleLabelHtml = _singerHtml.BuildSongRoleLabelLinkHtml(SongRecordingSingerRoles.SpokenWord, roleMap, "語り");
                }
            }

            // 表示タイトルは「曲名 + 半角SP + variant_label 接尾辞」（SongsGenerator displayTitle と同一慣例）。
            // variant_label は「(MOVIE EDIT)」等の版接尾辞のみを保持する前提。
            string displayTitle = song is not null
                ? SongDisplayTitle.Build(song.Title, rec?.VariantLabel)
                : "(曲名未登録)";

            var row = new ThemeSongRow
            {
                Title = displayTitle,
                SongTitle = song?.Title ?? "",
                SongLink = songLink,
                VariantLabel = "",
                SingerName = vocalistsText,
                LyricsHtml = lyricsHtml,
                LyricsRoleLabelHtml = lyricsRoleLabelHtml,
                CompositionHtml = compositionHtml,
                CompositionRoleLabelHtml = compositionRoleLabelHtml,
                ArrangementHtml = arrangementHtml,
                ArrangementRoleLabelHtml = arrangementRoleLabelHtml,
                MedleyArrangementHtml = medleyArrangementHtml,
                MedleyArrangementRoleLabelHtml = medleyArrangementRoleLabelHtml,
                VocalistsHtml = vocalistsHtml,
                VocalistsRoleLabelHtml = vocalistsRoleLabelHtml,
                ChorusHtml = chorusHtml,
                ChorusRoleLabelHtml = chorusRoleLabelHtml,
                DialogueHtml = dialogueHtml,
                DialogueRoleLabelHtml = dialogueRoleLabelHtml,
                SpokenWordHtml = spokenWordHtml,
                SpokenWordRoleLabelHtml = spokenWordRoleLabelHtml,
                CreditBadgesHtml = ThemeSongCreditBadges.Build(roleMap, credits,
                    vocalistsHtml, chorusHtml, dialogueHtml, spokenWordHtml,
                    lyricsHtml, compositionHtml, arrangementHtml, medleyArrangementHtml),
                IsBroadcastOnly = t.IsBroadcastOnly,
                IsInstrumental = t.IsInstrumental == true
            };
            row.Kinds.Add(new ThemeSongKindEntry { Label = kindLabel });
            ThemeSongCardParts.AddDistinct(row.SizeLabels, sizeLabel);
            ThemeSongCardParts.AddPlay(row.Plays, play);
            rowByUsageKey[usageKey] = row;
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>構造化 song_credits 行を「PrecedingSeparator + 名義リンク」の連結 HTML に整形する。 行が無く <paramref name="fallbackText"/> が非空ならフリーテキストの HTML エスケープ平文を返す。 SongsGenerator の同名ヘルパと同等のロジック。</summary>
    private string BuildCreditRoleHtml(
        IReadOnlyList<SongCredit> rows,
        string roleCode,
        string? fallbackText,
        IReadOnlyDictionary<int, PersonAlias> personAliasMap)
    {
        var roleRows = rows
            .Where(r => string.Equals(r.CreditRole, roleCode, StringComparison.Ordinal))
            .OrderBy(r => r.CreditSeq)
            .ToList();
        if (roleRows.Count == 0)
        {
            return string.IsNullOrEmpty(fallbackText) ? "" : HtmlUtil.Escape(fallbackText);
        }
        // 名義と盤に印刷された所属（例：岡部 啓一（MONACA）、所属の会社名だけ、名義だけ）。
        return SongCreditAffiliation.BuildNamesHtml(roleRows, _ctx.CompanyAliasById,
            row => personAliasMap.TryGetValue(row.PersonAliasId, out var alias)
                ? _staffLinkResolver.ResolveAsHtml(row.PersonAliasId, alias.GetDisplayName())
                : "[alias#" + row.PersonAliasId + "]",
            row => SongCreditAffiliation.PersonDisplayName(personAliasMap, row.PersonAliasId),
            (row, text) => _staffLinkResolver.ResolveAsHtml(row.PersonAliasId, text));
    }

    /// <summary>
    /// 当該エピソードの episode_uses 行群を、BGM リスト（パートごとのまとまり・アバンからの通し番号）の表示用 DTO に変換する。
    /// 作曲・編曲の札は、劇伴の行でいちばん多い顔ぶれを見出しの下に 1 回だけ出し、それと違う行にだけ行の札を出す。
    /// 参照するのは読み取り専用の BuildContext 辞書と、並列フェーズの前に確定させたキャッシュだけ。
    /// </summary>
    private EpisodeBgmList BuildEpisodeBgmList(int episodeId)
    {
        var uses = _ctx.EpisodeUsesByEpisode.TryGetValue(episodeId, out var cachedUses)
            ? cachedUses
            : Array.Empty<EpisodeUse>();
        if (uses.Count == 0) return EpisodeBgmList.Empty;

        var partTypeMap = _ctx.PartTypeByCode;
        int PartOrder(string partKind)
            => partTypeMap.TryGetValue(partKind, out var pt) ? (pt.DisplayOrder ?? byte.MaxValue) : byte.MaxValue;

        // パートの表示順 → パートの中の使用順に並べ、通し番号をアバンから続けて振る。
        // 枝番（sub_order > 0）の行は、同じ使用の続きとして同じ番号に「-枝番」を添える。
        var groups = new List<EpisodeBgmGroup>();
        var bgmRows = new List<EpisodeBgmRow>();
        int no = 0;
        foreach (var g in uses.GroupBy(u => u.PartKind).OrderBy(g => PartOrder(g.Key)))
        {
            var rows = new List<EpisodeBgmRow>();
            int lastUseOrder = -1;
            foreach (var u in g.OrderBy(u => u.UseOrder).ThenBy(u => u.SubOrder))
            {
                if (u.UseOrder != lastUseOrder) { no++; lastUseOrder = u.UseOrder; }
                var row = BuildEpisodeBgmRow(u);
                row.NoLabel = u.SubOrder > 0 ? $"{no}-{u.SubOrder}" : no.ToString();
                rows.Add(row);
                if (row.Kind == "BGM") bgmRows.Add(row);
            }
            groups.Add(new EpisodeBgmGroup
            {
                PartLabel = partTypeMap.TryGetValue(g.Key, out var pt) ? pt.NameJa : g.Key,
                Rows = rows
            });
        }

        // 見出しの下にまとめる顔ぶれ：劇伴の行の過半が同じ札のとき、その札を 1 回だけ出す。
        string commonStaffHtml = "";
        var top = bgmRows.Where(r => r.StaffHtml.Length > 0)
            .GroupBy(r => r.StaffHtml, StringComparer.Ordinal)
            .OrderByDescending(x => x.Count())
            .FirstOrDefault();
        if (top is not null && top.Count() * 2 > bgmRows.Count)
        {
            commonStaffHtml = top.Key;
            foreach (var r in bgmRows)
            {
                if (string.Equals(r.StaffHtml, commonStaffHtml, StringComparison.Ordinal)) r.StaffHtml = "";
            }
        }

        return new EpisodeBgmList
        {
            Groups = groups,
            CommonStaffHtml = commonStaffHtml,
            HasPlay = groups.Any(x => x.Rows.Any(r => r.ArtTrackId.Length > 0))
        };
    }

    /// <summary>
    /// 1 つの <see cref="EpisodeUse"/> 行を BGM リストの 1 行（<see cref="EpisodeBgmRow"/>）に変換する。
    /// 劇伴の行は M ナンバー・メニュー・作曲と編曲の札・初出盤のトラック・配信音源を、歌の行は曲名（楽曲詳細へのリンク）と
    /// 歌唱者・サイズなどの添え書きを持つ。配信音源の盤の決め方は劇伴詳細の曲のカードと同じ
    /// （初出盤。初出盤に無ければ音源のある最古の盤。会員限定なら誰でも再生できる盤を代わりに控える）。
    /// </summary>
    private EpisodeBgmRow BuildEpisodeBgmRow(EpisodeUse u)
    {
        var row = new EpisodeBgmRow
        {
            Kind = u.ContentKindCode,
            KindLabel = _trackKindMap!.TryGetValue(u.ContentKindCode, out var ck) ? ck.NameJa : u.ContentKindCode,
            DurationLabel = FormatDurationSeconds(u.DurationSeconds),
            IsBroadcastOnly = u.IsBroadcastOnly
        };

        switch (u.ContentKindCode)
        {
            case "SONG":
                if (u.SongRecordingId is int rid && _ctx.SongRecordingById.TryGetValue(rid, out var rec)
                    && _ctx.SongById.TryGetValue(rec.SongId, out var song))
                {
                    // タイトル：use_title_override があればそちら優先（特殊表記用）、なければ歌のタイトル。
                    row.Title = !string.IsNullOrEmpty(u.UseTitleOverride) ? u.UseTitleOverride! : song.Title;
                    // 録音単位のアンカー URL（筆頭録音はページ先頭、それ以外は #recording-N）。
                    row.SongLink = _ctx.SongRecordingAnchorUrlById.TryGetValue(rid, out var anchorUrl) ? anchorUrl : PathUtil.SongUrl(song.SongId);
                    var subParts = new List<string>();
                    string singerText = CreditText.Vocalists(
                        _ctx.SingersByRecording.TryGetValue(rid, out var recSingers) ? recSingers : null,
                        rec.SingerName, _ctx.PersonAliasById, _ctx.CharacterAliasById, _ctx.UnitMembersByAlias);
                    if (!string.IsNullOrEmpty(singerText)) subParts.Add(singerText);
                    if (!string.IsNullOrEmpty(u.SongSizeVariantCode)
                        && _sizeVariantMap!.TryGetValue(u.SongSizeVariantCode!, out var sv))
                        subParts.Add(sv.NameJa);
                    if (!string.IsNullOrEmpty(u.SongPartVariantCode)
                        && _partVariantMap!.TryGetValue(u.SongPartVariantCode!, out var pv))
                        subParts.Add(pv.NameJa);
                    if (!string.IsNullOrEmpty(rec.VariantLabel)) subParts.Add(rec.VariantLabel!);
                    row.SubTitle = string.Join(" / ", subParts);
                }
                else
                {
                    row.Title = u.UseTitleOverride ?? "(歌情報未登録)";
                }
                break;

            case "BGM":
                if (u.BgmSeriesId is int bsid && u.BgmMNoDetail is string mnd
                    && _bgmCueByKey!.TryGetValue((bsid, mnd), out var cue))
                {
                    var recs = _bgmCueRecordings!.TryGetValue((bsid, mnd), out var list)
                        ? list
                        : (IReadOnlyList<BgmCueRecording>)Array.Empty<BgmCueRecording>();
                    var first = recs.Count > 0 ? recs[0] : null;

                    // 仮 M 番号の曲は M ナンバーを出さず、メニューが無ければ初出盤のトラックタイトルで代える。
                    row.MNo = cue.IsTempMNo ? "" : cue.MNoDetail;
                    row.IsTempMNo = cue.IsTempMNo;
                    row.Title = !string.IsNullOrEmpty(u.UseTitleOverride) ? u.UseTitleOverride!
                        : !string.IsNullOrEmpty(cue.MenuTitle) ? cue.MenuTitle!
                        : cue.IsTempMNo && first is not null && first.TrackTitle.Length > 0 ? first.TrackTitle
                        : "(タイトル未登録)";
                    row.StaffHtml = BuildBgmCueStaffBadgesHtml(cue);
                    // 劇伴詳細（/bgms/{作品}/）の、この曲のカードへのリンク。
                    if (_ctx.SeriesById.TryGetValue(cue.SeriesId, out var cueSeries))
                        row.CueUrl = PathUtil.BgmCueAnchorUrl(cueSeries.Slug, cue.MNoDetail);

                    if (first is not null)
                    {
                        string discName = first.DiscTitleShort.Length > 0
                            ? first.DiscTitleShort
                            : SongsGenerator.FormatAlbumLabel(first.ProductTitleFull, first.DiscTitle, first.DiscNoInSet);
                        row.DiscLabel = $"{discName}-Tr.{first.TrackNo}";
                        row.DiscUrl = $"/products/{first.ProductCatalogNo}/#track-{first.DiscCatalogNo}-{first.TrackNo}-{first.SubOrder}";
                        row.DiscTitleFull = first.ProductTitleFull;
                        row.TrackTitle = first.TrackTitle;
                    }

                    var artSource = recs.FirstOrDefault(x => x.ArtTrackId.Length > 0);
                    var artAlt = artSource is { ArtTrackPremiumOnly: true }
                        ? recs.FirstOrDefault(x => x.ArtTrackId.Length > 0 && !x.ArtTrackPremiumOnly)
                        : null;
                    if (artSource is not null)
                    {
                        row.ArtTrackId = artSource.ArtTrackId;
                        row.ArtTrackPremiumOnly = artSource.ArtTrackPremiumOnly;
                        row.ArtTrackAlbum = SongsGenerator.FormatAlbumLabel(artSource.ProductTitleFull, artSource.DiscTitle, artSource.DiscNoInSet);
                        row.PlayTitle = cue.IsTempMNo ? row.Title : $"{cue.MNoDetail} {row.Title}";
                    }
                    if (artAlt is not null)
                    {
                        row.AltArtTrackId = artAlt.ArtTrackId;
                        row.AltArtTrackAlbum = SongsGenerator.FormatAlbumLabel(artAlt.ProductTitleFull, artAlt.DiscTitle, artAlt.DiscNoInSet);
                    }
                }
                else
                {
                    row.Title = u.UseTitleOverride ?? "(劇伴情報未登録)";
                }
                break;

            default:
                // DRAMA / RADIO / JINGLE / OTHER 等。
                row.Title = u.UseTitleOverride ?? "";
                break;
        }
        return row;
    }

    /// <summary>
    /// 劇伴の曲 1 件の作曲・編曲を「役職バッジ + 名義」のグループ（<c>.staff-badge-group</c>）の並びにした HTML。
    /// 構造化行（bgm_cue_credits）のある役職は credit_seq 順の名義（人物詳細へのリンク・所属つき）、無い役職は
    /// フリーテキスト（composer_name / arranger_name）の名前。作曲と編曲の名義が同じなら札を並べて名義を 1 回だけ出す。
    /// どちらも空なら空文字。
    /// </summary>
    private string BuildBgmCueStaffBadgesHtml(BgmCue cue)
    {
        string NamesHtml(string role, string? freeText)
        {
            var rows = _ctx.BgmCueCreditsByCue.TryGetValue((cue.SeriesId, cue.MNoDetail), out var credits)
                ? credits.Where(r => string.Equals(r.CreditRole, role, StringComparison.Ordinal)).OrderBy(r => r.CreditSeq).ToList()
                : new List<BgmCueCredit>();
            if (rows.Count == 0)
            {
                return string.IsNullOrWhiteSpace(freeText) ? "" : $"<span class=\"staff-name\">{HtmlUtil.Escape(freeText)}</span>";
            }
            string NameOf(BgmCueCredit r)
                => r.IsText ? (r.RawText ?? "")
                 : r.PersonAliasId is int id && _ctx.PersonAliasById.TryGetValue(id, out var pa) ? pa.GetDisplayName() : "";
            string LinkHtml(BgmCueCredit r, string text)
                => r.IsText ? $"<span class=\"staff-name\">{HtmlUtil.Escape(text)}</span>" : _staffLinkResolver.ResolveAsHtml(r.PersonAliasId, text);
            return SongCreditAffiliation.BuildNamesHtml(rows, _ctx.CompanyAliasById, r => LinkHtml(r, NameOf(r)), NameOf, LinkHtml, "、");
        }

        string composer = NamesHtml(BgmCueCreditRoles.Composition, cue.ComposerName);
        string arranger = NamesHtml(BgmCueCreditRoles.Arrangement, cue.ArrangerName);
        const string composerBadge = "<span class=\"role-badge role-badge-sm\" data-role-code=\"COMPOSITION\">作曲</span>";
        const string arrangerBadge = "<span class=\"role-badge role-badge-sm\" data-role-code=\"ARRANGEMENT\">編曲</span>";
        static string Group(string badges, string names) => $"<span class=\"staff-badge-group\">{badges}{names}</span>";

        if (composer.Length > 0 && string.Equals(composer, arranger, StringComparison.Ordinal))
            return Group(composerBadge + arrangerBadge, composer);
        var sb = new System.Text.StringBuilder();
        if (composer.Length > 0) sb.Append(Group(composerBadge, composer));
        if (arranger.Length > 0) sb.Append(Group(arrangerBadge, arranger));
        return sb.ToString();
    }

    /// <summary>使用尺の秒数を「m:ss」表記に整形。NULL は空文字。</summary>
    private static string FormatDurationSeconds(ushort? seconds)
    {
        if (!seconds.HasValue) return "";
        ushort s = seconds.Value;
        int min = s / 60;
        int sec = s % 60;
        return $"{min}:{sec:00}";
    }

    /// <summary>
    /// エピソード詳細の meta description。「放送日。役職：名前／役職：名前／役職：名前」（主要 3 役職。敬称略）を 150 字ほどに収める。
    /// 作品名・話数・サブタイトルはページ名に出ているので入れない。
    /// 主題歌はシリーズ単位で全話共通なので、その話固有の情報ではないため載せない。
    /// </summary>
    private static string BuildMetaDescription(Series series, Episode ep, IReadOnlyList<StaffRow> staffRows)
    {
        const int targetMaxChars = 150;

        var sb = new System.Text.StringBuilder();
        sb.Append(JpDateFormat.BroadcastDate(ep.OnAirAt)).Append("放送");

        var credits = new List<string>();
        foreach (var staff in staffRows)
        {
            if (credits.Count >= 3) break;
            if (string.IsNullOrWhiteSpace(staff.NamesLine)) continue;
            string seg = $"{staff.RoleLabel}：{StripHtmlTags(staff.NamesLine)}";
            if (sb.Length + 1 + string.Join("／", credits.Append(seg)).Length > targetMaxChars) break;
            credits.Add(seg);
        }
        if (credits.Count > 0) sb.Append('。').Append(string.Join("／", credits));
        return sb.ToString();
    }

    /// <summary>スタッフ行群から「演出」役職（役職コード EPISODE_DIRECTOR。単独行か、絵コンテ（STORYBOARD）との統合行）の人物名一覧を取り出す。</summary>
    private static List<string> ExtractDirectorPersons(IReadOnlyList<StaffRow> staffRows)
    {
        foreach (var row in staffRows)
        {
            if (row.RoleCode == EpisodeStaffCards.EpisodeDirectorCode
                || row.SubRoleLinks.Any(l => l.Code == EpisodeStaffCards.EpisodeDirectorCode))
            {
                return SplitNamesLine(row.NamesLine);
            }
        }
        return new List<string>();
    }

    /// <summary>脚本の役職コード（JSON-LD の creator に載せる役職）。</summary>
    private const string ScreenplayRoleCode = "SCREENPLAY";

    /// <summary>スタッフ行群から「脚本」役職（役職コード SCREENPLAY）の人物名一覧を取り出す。</summary>
    private static List<string> ExtractScreenplayPersons(IReadOnlyList<StaffRow> staffRows)
    {
        foreach (var row in staffRows)
        {
            if (row.RoleCode == ScreenplayRoleCode)
            {
                return SplitNamesLine(row.NamesLine);
            }
        }
        return new List<string>();
    }

    /// <summary>
    /// <see cref="StaffRow.NamesLine"/> のように「、」連結された日本語人名文字列を、個別の人名リストに割る
    ///。空白要素は除外、各人名の前後空白も除去する。
    /// 注意：<see cref="StaffRow.NamesLine"/> は実体としては <c>&lt;a href="..."&gt;人名&lt;/a&gt;</c> でラップされた
    /// HTML 断片の連結である。本メソッドの結果は JSON-LD の Person.name 値として使われるため、
    /// 各エントリから会社の括弧（<see cref="EpisodeStaffCards.AffiliationCssClass"/> の span）を除き、HTML タグを除去してプレーンテキスト化する。
    /// </summary>
    private static List<string> SplitNamesLine(string namesLine)
    {
        if (string.IsNullOrEmpty(namesLine)) return new List<string>();
        namesLine = System.Text.RegularExpressions.Regex.Replace(
            namesLine, "<span class=\"" + EpisodeStaffCards.AffiliationCssClass + "[^\"]*\">.*?</span>", "");
        return namesLine.Split('、', StringSplitOptions.RemoveEmptyEntries)
            .Select(n => StripHtmlTags(n).Trim())
            .Where(n => !string.IsNullOrEmpty(n))
            .ToList();
    }

    /// <summary>
    /// 入力文字列から HTML タグ（<c>&lt;...&gt;</c>）を素朴に取り除いてプレーンテキスト化する。
    /// HTML エンティティ（<c>&amp;amp;</c> 等）のデコードは行わない。スタッフ名・楽曲名のような
    /// 短い人手入力フィールドが想定で、<c>&lt;</c> のような特殊文字を含まない前提とする。
    /// 正規表現は素朴な「<c>&lt;</c> から <c>&gt;</c> までを 1 タグとみなす」非貪欲マッチで、
    /// 属性値内に <c>&gt;</c> を含むタグ（HTML としては不正だが理論上可能）は対象外。
    /// </summary>
    private static string StripHtmlTags(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        // 名前に添えた本名義の小書き（AliasNote）は、名義のまま出す所（meta description・構造化データ）には入れない。
        return System.Text.RegularExpressions.Regex.Replace(AliasNote.StripNotes(s), "<[^>]*>", "");
    }

    /// <summary>
    /// h1 直下の歴代記録バッジを組み立てる。アバンタイトル・A パート・B パートの OA 尺が
    /// 歴代 <see cref="RecordBadgeTopRank"/> 位以内（長い側・短い側のどちらも）ならそのランキングページへのバッジ、
    /// シリーズ内で最長・最短（同率含む）なら、歴代側のバッジが無いときに限りシリーズ別集計へのバッジを出す。
    /// 順位の母集団と同点の扱いはパート尺統計 SQL（RANK()）と同じ。
    /// </summary>
    private static IReadOnlyList<RecordBadge> BuildRecordBadges(IReadOnlyList<EpisodePartsRepository.PartLengthStat> stats)
    {
        var badges = new List<RecordBadge>();
        foreach (var s in stats)
        {
            string? slug = s.PartType switch
            {
                "AVANT" => "avant",
                "PART_A" => "part-a",
                "PART_B" => "part-b",
                _ => null
            };
            if (slug is null) continue;

            bool globalLongest = s.GlobalRank <= RecordBadgeTopRank;
            bool globalShortest = s.GlobalRankShortest <= RecordBadgeTopRank;
            if (globalLongest)
            {
                badges.Add(new RecordBadge
                {
                    Label = $"{s.PartTypeNameJa} 歴代 {s.GlobalRank} 位の長さ",
                    Url = $"/stats/episodes/{slug}/longest/",
                    Css = "is-global"
                });
            }
            if (globalShortest)
            {
                badges.Add(new RecordBadge
                {
                    Label = $"{s.PartTypeNameJa} 歴代 {s.GlobalRankShortest} 位の短さ",
                    Url = $"/stats/episodes/{slug}/shortest/",
                    Css = "is-global"
                });
            }
            if (s.SeriesTotal < RecordBadgeMinSeriesTotal) continue;
            if (s.SeriesRank == 1 && !globalLongest)
            {
                badges.Add(new RecordBadge
                {
                    Label = $"{s.PartTypeNameJa} シリーズ内で最長",
                    Url = "/stats/episodes/series-summary/",
                    Css = "is-series"
                });
            }
            if (s.SeriesRankShortest == 1 && !globalShortest)
            {
                badges.Add(new RecordBadge
                {
                    Label = $"{s.PartTypeNameJa} シリーズ内で最短",
                    Url = "/stats/episodes/series-summary/",
                    Css = "is-series"
                });
            }
        }
        return badges;
    }

    /// <summary>組み合わせの玉の列に全部の話を並べる上限。超えると、最初・今回の前後・最後の玉だけを出して間を「…」にする。</summary>
    private const int ComboBeadsMax = 30;

    /// <summary>上限を超えた組み合わせで、今回の前後に出す玉の数（片側）。</summary>
    private const int ComboBeadsWindow = 15;

    /// <summary>玉を小さく描く（is-dense）しきいの数。</summary>
    private const int ComboBeadsDense = 16;

    /// <summary>
    /// スタッフセクションに添える「チーフの組み合わせの通算回数」を組み立てる。
    /// 組み合わせごとに <see cref="EpisodeChiefStaffIndex.Lookup"/> で通算情報を引き、閉じた状態の 1 かたまり
    /// （役職の札と「通算 N 回目」。初回は「初」）と、開いた状態のカード（顔ぶれ・放送順の玉の列・
    /// 前回と次回のミニカード）の材料にする。構成役職のどれかが無い回（未収録・該当役職なし）は出さない。
    /// 絵コンテと演出を同じ方が兼ねた回は組み合わせとして出さない（兼任は珍しくないので、数えて見せる意味が薄い）。
    /// </summary>
    private IReadOnlyList<StaffComboRow> BuildStaffCombos(Series series, Episode ep)
    {
        var rows = new List<StaffComboRow>();
        foreach (var combo in EpisodeChiefStaffIndex.Combos)
        {
            var occurrence = _chiefIndex.Lookup(combo, ep.EpisodeId);
            if (occurrence is null) continue;

            // 兼任：組み合わせの役職がすべて同じ顔ぶれ（絵コンテと演出を同じ方が担当）。出さない。
            bool isSolo = occurrence.Members.Count > 1
                && occurrence.Members.All(m => m.Persons.Select(p => p.Key)
                    .SequenceEqual(occurrence.Members[0].Persons.Select(p => p.Key)));
            if (isSolo) continue;
            // 2 人以上いる役職を含む組み合わせ（その顔ぶれでの「初」は当たり前で、意味が無い）。出さない。
            if (occurrence.Members.Any(m => m.Persons.Count > 1)) continue;

            var badges = combo.ChiefRoles
                .Select(r => ChiefRoleBadge(r, series))
                .ToList();

            string namesHtml = string.Join("<span class=\"staff-combo-x\">×</span>",
                occurrence.Members.Select(m => string.Join("、", m.Persons.Select(ChiefPersonHtml))));

            int current = occurrence.Ordinal - 1;
            rows.Add(new StaffComboRow
            {
                Label = combo.Label,
                Badges = badges,
                Ordinal = occurrence.Ordinal,
                Total = occurrence.Total,
                FirstLabel = "初",
                NamesHtml = namesHtml,
                Beads = BuildComboBeads(occurrence.EpisodeIds, current),
                IsDense = Math.Min(occurrence.Total, ComboBeadsMax) > ComboBeadsDense,
                Prev = occurrence.PreviousEpisodeId is int prevId ? ComboNavOf(series, prevId) : null,
                Next = occurrence.NextEpisodeId is int nextId ? ComboNavOf(series, nextId) : null
            });
        }
        return rows;
    }

    /// <summary>
    /// スタッフセクションの「くわしく」に並べる、チーフの役職ごと・人ごとのカード（その方がその役職を担当したのは何回目か、
    /// 放送順で直前の話から続けての担当なら「N話連続」、間が空いたなら前に担当した回からどれくらい空いたか）を組み立てる。<see cref="EpisodeChiefStaffIndex.RoleOccurrences"/> の並び
    /// （脚本 → 絵コンテ → 演出 → 作画監督 → 美術、同じ役職の中はクレジットの順）で、カードの作りは組み合わせのカードと同じ。
    /// 初めての回は「初担当」。
    /// </summary>
    private IReadOnlyList<StaffComboRow> BuildStaffRoleCards(Series series, Episode ep)
    {
        var rows = new List<StaffComboRow>();
        foreach (var occurrence in _chiefIndex.RoleOccurrences(ep.EpisodeId))
        {
            // 放送順で直前の話からの連続担当は「N話連続」、間が空いたときは前に担当した回からの空き。
            // 赤で目立たせるのは、連続担当（2 話以上）と、26 週以上空いたときだけ。
            string gapLabel = "";
            bool isGapNotable = false;
            if (occurrence.Streak >= 2)
            {
                gapLabel = $"{occurrence.Streak}話連続";
                isGapNotable = true;
            }
            else if (occurrence.PreviousEpisodeId is int prevEpId
                && _ctx.EpisodeById.TryGetValue(prevEpId, out var prevEp))
            {
                gapLabel = GapSinceLabel(prevEp.OnAirAt, ep.OnAirAt);
                isGapNotable = IsLongGap(prevEp.OnAirAt, ep.OnAirAt);
            }

            rows.Add(new StaffComboRow
            {
                Label = $"{occurrence.RoleLabel} {occurrence.Person.Name}",
                Badges = new[] { ChiefRoleBadge(occurrence.ChiefRole, series) },
                Ordinal = occurrence.Ordinal,
                Total = occurrence.Total,
                FirstLabel = "初担当",
                GapLabel = gapLabel,
                IsGapNotable = isGapNotable,
                NamesHtml = ChiefPersonHtml(occurrence.Person),
                MiniName = occurrence.Person.CreditedName ?? occurrence.Person.Name,
                MiniCurrentNote = occurrence.Person.CurrentNote ?? "",
                Beads = BuildComboBeads(occurrence.EpisodeIds, occurrence.Ordinal - 1),
                IsDense = Math.Min(occurrence.Total, ComboBeadsMax) > ComboBeadsDense,
                Prev = occurrence.PreviousEpisodeId is int prevId ? ComboNavOf(series, prevId) : null,
                Next = occurrence.NextEpisodeId is int nextId ? ComboNavOf(series, nextId) : null
            });
        }
        return rows;
    }

    /// <summary>赤で目立たせる長い空きのしきい（週）。前に担当した回から 26 週以上空いたら目立たせる。</summary>
    internal const int NotableGapWeeks = 26;

    /// <summary>前の回から今回までの空きが、赤で目立たせる長さ（<see cref="NotableGapWeeks"/> 週以上）か。日差は <see cref="GapSinceLabel"/> と同じく放送日で数える。</summary>
    internal static bool IsLongGap(DateTime previousOnAirAt, DateTime currentOnAirAt)
        => (JpDateFormat.BroadcastDay(currentOnAirAt) - JpDateFormat.BroadcastDay(previousOnAirAt)).TotalDays >= NotableGapWeeks * 7;

    /// <summary>赤で目立たせる節目の回数か（10・25・50 回目、そのあとは 50 回ごと）。初めての回は別の文（初担当・初）で目立たせる。</summary>
    internal static bool IsMilestoneOrdinal(int ordinal)
        => ordinal == 10 || ordinal == 25 || (ordinal >= 50 && ordinal % 50 == 0);

    /// <summary>
    /// 前の回から今回までの空きを「N年Mか月ぶり」「Mか月ぶり」「N週ぶり」で返す。
    /// 月数はサブタイトル文字情報の「ぶり」と同じく、放送日の日差 ÷ 30.4375 の四捨五入。
    /// 12 か月以上は「N年Mか月ぶり」（M = 0 でも省略しない）、1 か月未満（四捨五入で 0）は週で数え、1 週に満たなければ空文字。
    /// </summary>
    internal static string GapSinceLabel(DateTime previousOnAirAt, DateTime currentOnAirAt)
    {
        double days = (JpDateFormat.BroadcastDay(currentOnAirAt) - JpDateFormat.BroadcastDay(previousOnAirAt)).TotalDays;
        int months = (int)Math.Round(days / 30.4375);
        if (months >= 12) return $"{months / 12}年{months % 12}か月ぶり";
        if (months >= 1) return $"{months}か月ぶり";
        int weeks = (int)(days / 7);
        return weeks >= 1 ? $"{weeks}週ぶり" : "";
    }

    /// <summary>チーフの区分 → カードの役職の札（色・表示名・役職のページ）。</summary>
    private StaffComboBadge ChiefRoleBadge(int chiefRole, Series series)
    {
        string code = ChiefRoleCode(chiefRole);
        string label = EpisodeChiefRoles.Label(chiefRole);
        return new StaffComboBadge { Code = code, Label = label, Url = CreatorsRoleUrlFor(code, label, series) ?? "" };
    }

    /// <summary>カードの顔ぶれの 1 人（人物ページがあればリンク）。</summary>
    /// <summary>
    /// 担当回数のカード（役職ごと・組み合わせ）の 1 人分。名前はその回にクレジットされた名義で、それが今の名乗りと違うときは
    /// 後ろに今の名乗りを小さく添える（作品のページのメインスタッフと同じ「上野 ケン (玖遠 らぎ)」の形。<see cref="AliasNote"/>）。
    /// </summary>
    private static string ChiefPersonHtml(ChiefPerson p)
    {
        string name = HtmlUtil.Escape(p.CreditedName ?? p.Name);
        string link = string.IsNullOrEmpty(p.Url)
            ? $"<span class=\"staff-name\">{name}</span>"
            : $"<a class=\"staff-name\" href=\"{p.Url}\">{name}</a>";
        return string.IsNullOrEmpty(p.CurrentNote) ? link : link + AliasNote.Html(p.CurrentNote);
    }

    /// <summary>チーフの区分 → 役職の札の色とリンク先に使う役職コード（スタッフ行の札と同じ）。</summary>
    private static string ChiefRoleCode(int chiefRole) => chiefRole switch
    {
        EpisodeChiefRoles.Screenplay => "SCREENPLAY",
        EpisodeChiefRoles.Storyboard => "STORYBOARD",
        EpisodeChiefRoles.EpisodeDirector => "EPISODE_DIRECTOR",
        EpisodeChiefRoles.AnimationDirector => "ANIMATION_DIRECTOR",
        EpisodeChiefRoles.ArtDirector => "ART_DIRECTOR_TV",
        _ => ""
    };

    /// <summary>
    /// 放送順の玉の列。今回より前は is-past、今回は is-current、後は is-future。年が前の玉から変わる玉に年を添える。
    /// 話が <see cref="ComboBeadsMax"/> を超えるときは、最初の玉・今回の前後 <see cref="ComboBeadsWindow"/> 個・最後の玉だけを出し、
    /// 間を「…」（<see cref="ComboBead.IsGap"/>）にする。
    /// 年の札は、出す玉が 7〜16 個で札が隣り合う列は下 2 けた（「05」）にする。玉を小さく描く列（<see cref="ComboBeadsDense"/> 個超）は、
    /// 前の札から出す玉の数 ÷ 8 個以上離れた玉にだけ付けて間引くので、札は詰まらず 4 けたのまま。
    /// </summary>
    private List<ComboBead> BuildComboBeads(IReadOnlyList<int> episodeIds, int current)
    {
        var shown = new List<int>();
        if (episodeIds.Count <= ComboBeadsMax)
        {
            for (int i = 0; i < episodeIds.Count; i++) shown.Add(i);
        }
        else
        {
            int lo = Math.Max(0, current - ComboBeadsWindow);
            int hi = Math.Min(episodeIds.Count - 1, current + ComboBeadsWindow);
            if (lo > 0) shown.Add(0);
            if (lo > 1) shown.Add(-1);
            for (int i = lo; i <= hi; i++) shown.Add(i);
            if (hi < episodeIds.Count - 2) shown.Add(-1);
            if (hi < episodeIds.Count - 1) shown.Add(episodeIds.Count - 1);
        }

        int beadCount = shown.Count(i => i >= 0);
        bool dense = beadCount > ComboBeadsDense;
        bool shortYear = beadCount > 6 && !dense;
        int labelGapMin = dense ? (beadCount + 7) / 8 : 1;

        var beads = new List<ComboBead>();
        int prevYear = 0;
        int lastLabelPos = int.MinValue / 2;
        foreach (int i in shown)
        {
            if (i < 0)
            {
                beads.Add(new ComboBead { IsGap = true });
                continue;
            }
            if (!_ctx.EpisodeById.TryGetValue(episodeIds[i], out var target)) continue;
            if (!_ctx.SeriesById.TryGetValue(target.SeriesId, out var owner)) continue;
            int year = target.OnAirAt.Year;
            int pos = beads.Count;
            bool showYear = year != prevYear && pos - lastLabelPos >= labelGapMin;
            if (showYear) lastLabelPos = pos;
            beads.Add(new ComboBead
            {
                Url = PathUtil.EpisodeUrl(owner.Slug, target.SeriesEpNo),
                Label = $"{i + 1} 回目：『{owner.Title}』 第{target.SeriesEpNo}話（{JpDateFormat.BroadcastDate(target.OnAirAt)}）",
                State = i < current ? "is-past" : i == current ? "is-current" : "is-future",
                YearLabel = !showYear ? "" : shortYear ? (year % 100).ToString("00") : year.ToString()
            });
            prevYear = year;
        }
        return beads;
    }

    /// <summary>前回・次回のミニカード。同じシリーズなら話数だけ、別シリーズなら作品名を添える。</summary>
    private ComboNav? ComboNavOf(Series current, int episodeId)
    {
        if (!_ctx.EpisodeById.TryGetValue(episodeId, out var target)) return null;
        if (!_ctx.SeriesById.TryGetValue(target.SeriesId, out var owner)) return null;
        return new ComboNav
        {
            Url = PathUtil.EpisodeUrl(owner.Slug, target.SeriesEpNo),
            EpisodeLabel = $"第{target.SeriesEpNo}話",
            SeriesTitle = owner.SeriesId == current.SeriesId ? "" : owner.Title,
            Title = $"『{owner.Title}』 第{target.SeriesEpNo}話（{JpDateFormat.BroadcastDate(target.OnAirAt)}）"
        };
    }

    /// <summary>
    /// クレジットの見出し（credit_kinds の日本語名）。版のあるクレジットは「オープニングクレジット（本放送）」のように版を添える。
    /// 作品詳細（SeriesGenerator）の SERIES スコープのクレジットの見出しにも使う。
    /// </summary>
    internal static string CreditHeadingLabel(Credit c, IReadOnlyDictionary<string, string> kindLabelMap)
    {
        string label = kindLabelMap.TryGetValue(c.CreditKind, out var nm) ? nm : c.CreditKind;
        return c.MediaVersion is null ? label : $"{label}（{CreditMediaVersions.LabelOf(c.MediaVersion)}）";
    }

    /// <summary>
    /// 主要スタッフ（各話のスタッフの札）の表示行を構築する。
    /// 札に出す役職・並び・色は作品の表（<see cref="BuildContext.EpisodeStaffRolesBySeries"/>）の行で、
    /// 読むカードと札の組み立ては <see cref="EpisodeStaffCards.BuildBadges"/>（作品のページのエピソード一覧と共通）。
    /// 行の無い作品は空（スタッフ欄を出さない）。
    /// </summary>
    private IReadOnlyList<StaffRow> BuildStaffRows(IReadOnlyList<Credit> credits, Series series, DateTimeOffset? revealAt)
    {
        // 役職マスタは BuildContext で事前展開済み（role_code → Role）。
        _roleMap ??= _ctx.RoleByCode;

        // 重複判定キーは PERSON エントリなら "P:{alias_id}"、TEXT エントリなら "T:{raw_text}" とし、
        // リンク化の有無に関わらず同一エントリを 1 度だけ表示する。絵コンテと演出の同一性判定にも同じキーの集合を使う。
        // 階層 6 段は SiteDataLoader が事前展開済みの BuildContext.CreditTree スナップショットを辿る
        // （旧実装はページごとに階層別 GetBy*Async を発火しており、エピソード数 × 階層分の
        // DB 往復が走っていた）。
        var badges = EpisodeStaffCards.BuildBadges(
            credits,
            _ctx.CreditTree.CardsByCreditId,
            _ctx.EpisodeStaffRolesBySeries.TryGetValue(series.SeriesId, out var staffRoles) ? staffRoles : null,
            _roleMap,
            ResolveStaffEntry,
            _ctx.CompanyAliasById,
            _ctx.LogoById)
            .Select(b => new EpisodeStaffBadge { Roles = b.Roles, NamesHtml = SubtitleGuardRenderer.GuardRichHtml(b.NamesHtml, revealAt) })
            .ToList();

        // 札 1 つを 1 行にする。HTML 断片を「、」で連結した文字列を NamesLine に詰める。テンプレ側では html.escape を
        // かけずにそのまま出力する（PERSON エントリは既に <a> タグでラップ済み、TEXT は escape 済み）。
        var rows = new List<StaffRow>(badges.Count);
        foreach (var b in badges)
        {
            if (b.Roles.Count >= 2)
            {
                // 絵コンテ・演出が同一集合（同じ重複キー集合）の回は、絵コンテの位置で 1 行だけ出す。
                // 例：絵コンテ＝伊藤 尚往、演出＝伊藤 尚往 → 「絵コンテ・演出 伊藤 尚往」
                rows.Add(new StaffRow
                {
                    // 表示ラベル文字列は「絵コンテ・演出」。テンプレ側でリンク分割するため、
                    // 構成役職それぞれの URL を SubRoleLinks にも詰める。
                    RoleLabel = string.Join("・", b.Roles.Select(r => r.Label)),
                    // 統合行では RoleCode は空文字（テンプレ側は SubRoleLinks の各 Code を使う）。
                    RoleCode = "",
                    RoleUrl = "",
                    SubRoleLinks = b.Roles
                        .Select(r => new StaffRoleLink { Code = r.RoleCode, Label = r.Label, Url = r.RoleUrl, BadgeStyle = r.BadgeStyle, ColorHex = r.ColorHex })
                        .ToList(),
                    NamesLine = b.NamesHtml
                });
                continue;
            }

            // 通常：1 役職 1 行で素直に出す。札の文字・色・リンク先は札のまま。
            var role = b.Roles[0];
            rows.Add(new StaffRow
            {
                RoleLabel = role.Label,
                RoleCode = role.RoleCode,
                RoleUrl = role.RoleUrl,
                BadgeStyle = role.BadgeStyle,
                ColorHex = role.ColorHex,
                SubRoleLinks = Array.Empty<StaffRoleLink>(),
                NamesLine = b.NamesHtml
            });
        }
        return rows;
    }

    /// <summary>
    /// 指定役職コード（or 表示名フォールバック）から、役職統計詳細ページ <c>/creators/roles/{rep}/</c> の
    /// URL を組み立てる。
    /// 1) コード候補そのままが <see cref="RoleSuccessorResolver"/> のクラスタに含まれていればそれを採用。
    /// 2) 含まれていなければ表示名候補（"脚本" 等）でマスタを走査し、ヒットしたコードのクラスタ代表を採用。
    /// 3) どちらでも引けないときは <c>null</c>（テンプレ側でリンク化を抑止）。
    /// </summary>
    private string? CreatorsRoleUrlFor(string preferredRoleCode, string fallbackNameJa, Series series)
    {
        // オトナシリーズの作品で美術（ART_DIRECTOR_TV）の札を引かれたときは、オトナシリーズのクレジットの役職が美術監督（ART_DIRECTOR）なので、美術監督の役職詳細を指す。
        if (_ctx.IsOtonaSeries(series.SeriesId) && string.Equals(preferredRoleCode, "ART_DIRECTOR_TV", StringComparison.Ordinal)
            && PathUtil.HasRolePage("ART_DIRECTOR"))
            return PathUtil.CreatorsRoleUrl("ART_DIRECTOR");
        // 役職マスタが未ロードならリンク化スキップ（直前段で必ずロードしているはずだが念のため）。
        if (_roleMap is null) return null;

        // 1) 推奨コードが存在すれば、その系譜代表 → URL。
        if (_roleMap.ContainsKey(preferredRoleCode))
        {
            string rep = _roleSuccessorResolver.GetRepresentative(preferredRoleCode);
            if (!string.IsNullOrEmpty(rep)) return PathUtil.CreatorsRoleUrl(rep);
        }

        // 2) name_ja フォールバック検索：表示名が一致する役職コードを 1 件採用。
        foreach (var (code, role) in _roleMap)
        {
            if (string.Equals(role.NameJa, fallbackNameJa, StringComparison.Ordinal))
            {
                string rep = _roleSuccessorResolver.GetRepresentative(code);
                if (!string.IsNullOrEmpty(rep)) return PathUtil.CreatorsRoleUrl(rep);
            }
        }

        return null;
    }

    /// <summary>
    /// スタッフ役職配下のエントリ 1 件から (重複判定キー, 表示用 HTML 文字列) を取り出す。
    /// PERSON エントリは <see cref="StaffNameLinkResolver"/> 経由で人物詳細ページへの &lt;a&gt; リンク HTML に
    /// 変換し、TEXT エントリは HTML エスケープのみ施したプレーンテキストにする。
    /// 重複判定キーは PERSON なら <c>"P:{alias_id}"</c>、TEXT なら <c>"T:{raw_text}"</c>。
    /// それ以外（CHARACTER_VOICE / COMPANY / LOGO）は空文字 + 空 HTML を返して呼び出し元で除外する。
    /// 返すのは名前だけ。会社の括弧は札を組む側（<see cref="EpisodeStaffCards.AffiliationSuffixHtml"/>）が後ろに添える。
    /// 名義の解決は BuildContext.PersonAliasById（削除済み込みの全件辞書）への同期 lookup で行う
    /// （per-id GetByIdAsync の DB 往復を撲滅。旧経路の GetByIdAsync も削除済み名義を返す仕様だったため
    /// 解決結果は同一）。
    /// </summary>
    private (string Key, string Html) ResolveStaffEntry(CreditBlockEntry e)
    {
        switch (e.EntryKind)
        {
            case "PERSON":
                if (e.PersonAliasId is int pid)
                {
                    var pa = _ctx.PersonAliasById.TryGetValue(pid, out var alias) ? alias : null;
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

    /// <summary>スタッフ役職配下のエントリ 1 件から表示用の人物名を取り出す（プレーンテキスト版）。 別文脈での利用を想定したユーティリティで、本ファイル内からは参照しない。 PERSON / TEXT のときだけ採用し、CHARACTER_VOICE / COMPANY / LOGO は null を返す。 所属（屋号）は表示しない（スタッフ一覧は素朴に「役職 — 名前、名前、名前」で出す方針）。 名義解決は <see cref="ResolveStaffEntry"/> と同じく BuildContext.PersonAliasById への同期 lookup。</summary>
    private string? ResolveStaffEntryName(CreditBlockEntry e)
    {
        switch (e.EntryKind)
        {
            case "PERSON":
                if (e.PersonAliasId is int pid)
                {
                    var pa = _ctx.PersonAliasById.TryGetValue(pid, out var alias) ? alias : null;
                    return pa?.DisplayTextOverride ?? pa?.Name;
                }
                return null;
            case "TEXT":
                return e.RawText;
            default:
                return null;
        }
    }

    /// <summary>放送日時を「2004年2月1日 8:30〜9:00」または「2004年2月1日 8:30」フォーマットで返す。 <paramref name="durationMinutes"/> が NULL（尺未登録）の場合は終了時刻を表示しない。 尺登録済みの場合は分単位で加算した終了時刻も併記する。 時刻部分は <c>H:mm</c>（先頭ゼロなし、分は 2 桁）。
    /// 深夜の回（開始が <see cref="JpDateFormat.LateNightEndHour"/> 時より前）は前の日の放送として、時刻に 24 を足して書く（「2025年1月11日 26:00〜26:30」）。</summary>
    private static string FormatJpDateTimeWithDuration(DateTime dt, byte? durationMinutes)
        => JpDateFormat.BroadcastDateTime(dt, durationMinutes);

    /// <summary>
    /// subtitle-display（サブタイトル本表示ブロック）の中身を組み立てる。
    /// title_rich_html があればそれを優先、無ければ title_text のエスケープ平文＋補助の title_kana。
    /// 未解禁なら組み立てた HTML 全体をガード span で包む。
    /// </summary>
    private static string BuildSubtitleDisplayHtml(Episode ep, DateTimeOffset? revealAt)
    {
        // サブタイトル未確定話はプレースホルダを muted で出す（誌面の案内の引用であり
        // ネタバレ要素が無いため embargo ガードは付けない。かな併記も無し）。
        if (string.IsNullOrEmpty(ep.TitleRichHtml) && string.IsNullOrEmpty(ep.TitleText))
        {
            return SubtitleGuardRenderer.BuildPlaceholderHtml(ep.MagazineSubtitleStatus);
        }

        string inner;
        if (!string.IsNullOrEmpty(ep.TitleRichHtml))
        {
            inner = ep.TitleRichHtml;
        }
        else
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(HtmlUtil.Escape(ep.TitleText));
            if (!string.IsNullOrEmpty(ep.TitleKana))
            {
                sb.Append("<div class=\"subtitle-kana\">").Append(HtmlUtil.Escape(ep.TitleKana)).Append("</div>");
            }
            inner = sb.ToString();
        }
        return SubtitleGuardRenderer.GuardRichHtml(inner, revealAt);
    }

    /// <summary>
    /// 前後話ページネーション端ボタンの title 属性用ラベル。ネイティブ <c>title</c> 属性は
    /// CSS でぼかせないため、未解禁のときはサブタイトルを含めず「第N話」のみを返す。
    /// サブタイトル未確定話はプレースホルダ（（サブタイトル「未定」）等）で出す。
    /// </summary>
    private static string BuildPagerTitleAttrLabel(Episode ep, DateTimeOffset? revealAt)
        => revealAt is not null ? $"第{ep.SeriesEpNo}話" : $"第{ep.SeriesEpNo}話 {ep.TitleDisplayText}";

    /// <summary>
    /// 「#N サブタイトル」系断片のサブタイトル部を組み立てる（前後話カード・ページネーション端ボタン用）。
    /// 確定サブタイトルは未解禁ならガード span で包み、未確定はプレースホルダをそのまま出す
    /// （誌面の案内の引用でありネタバレ要素が無いためガード不要）。
    /// </summary>
    private static string BuildSubtitleFragmentHtml(Episode ep, DateTimeOffset? revealAt)
        => string.IsNullOrEmpty(ep.TitleText)
            ? SubtitleGuardRenderer.BuildPlaceholderHtml(ep.MagazineSubtitleStatus)
            : SubtitleGuardRenderer.GuardPlainText(ep.TitleText, revealAt);

    /// <summary>同シリーズ全話の中から「現在話の前後 ±2 件 + 先頭 + 末尾」のページネーション項目を組み立てる。</summary>
    /// <param name="siblings">同シリーズ全話（順序不問）。</param>
    /// <param name="current">現在話。</param>
    /// <param name="seriesSlug">URL 組み立て用のシリーズ slug。</param>
    /// <param name="window">現在話の前後に表示する話数（既定 2 = 計 5 話を中央に表示）。</param>
    private static IReadOnlyList<PaginationItem> BuildPagination(
        IReadOnlyList<Episode> siblings,
        Episode current,
        string seriesSlug,
        int window = 2)
    {
        // 並びを SeriesEpNo 昇順に固定。
        var ordered = siblings.OrderBy(x => x.SeriesEpNo).ToList();
        if (ordered.Count == 0) return Array.Empty<PaginationItem>();

        int currentIdx = ordered.FindIndex(x => x.EpisodeId == current.EpisodeId);
        if (currentIdx < 0) currentIdx = 0;

        // 表示すべきインデックス（昇順、重複除去）を集める。
        // - 先頭（0）
        // - 末尾（Count-1）
        // - 現在の前後 ±window
        var indices = new SortedSet<int>();
        indices.Add(0);
        indices.Add(ordered.Count - 1);
        for (int i = currentIdx - window; i <= currentIdx + window; i++)
        {
            if (i >= 0 && i < ordered.Count) indices.Add(i);
        }

        // 隣接しない（差が 2 以上）箇所に省略記号を挟みつつアイテム化。
        var result = new List<PaginationItem>();
        int? prev = null;
        foreach (var idx in indices)
        {
            if (prev.HasValue && idx - prev.Value >= 2)
            {
                result.Add(new PaginationItem { IsEllipsis = true });
            }
            var ep = ordered[idx];
            result.Add(new PaginationItem
            {
                SeriesEpNo = ep.SeriesEpNo,
                Url = PathUtil.EpisodeUrl(seriesSlug, ep.SeriesEpNo),
                IsCurrent = ep.EpisodeId == current.EpisodeId
            });
            prev = idx;
        }
        return result;
    }

    // ─── テンプレ用 DTO 群 ───

    private sealed class EpisodeContentModel
    {
        public SeriesRefView Series { get; set; } = new();
        /// <summary>販売中の商品の枠の置き場に書く作品 ID。この話の作品に出す設定の商品が無ければ 0（置き場を出さない）。</summary>
        public int ShopSeriesId { get; set; }
        public EpisodeView Episode { get; set; } = new();
        public FormatTableModel FormatTable { get; set; } = new();
        public string TitleCharInfoHtml { get; set; } = "";
        /// <summary>
        /// ビルドの時点で解禁前の話の解禁時刻（ISO 8601）。空でなければ、テンプレ側はサブタイトル分析の節に解禁時刻を付け、
        /// 解禁されるか閲覧者が先の題を見る設定にするまで節ごと隠す（subtitle-embargo.js が切り替える）。
        /// </summary>
        public string TitleCharInfoRevealAt { get; set; } = "";
        /// <summary>
        /// サブタイトル分析の節に出す、文字数・漢字率・記号率の偏差値カード（作品の中と歴代での順位・偏差値）。
        /// 節の中に置くので、解禁前の話は節ごと隠れる。対象外の話は空。
        /// </summary>
        public IReadOnlyList<SubtitleMetricCard> SubtitleMetricCards { get; set; } = Array.Empty<SubtitleMetricCard>();
        public IReadOnlyList<PartLengthStatRow> PartLengthStats { get; set; } = Array.Empty<PartLengthStatRow>();
        /// <summary>パート尺統計表のヘッダで使う「『○○プリキュア』」（引用符込み）。 テンプレ側で 2 段ヘッダの上段ラベルとして展開する。</summary>
        public string SeriesTitleShortQuoted { get; set; } = "";
        /// <summary>パート尺統計カードの「シリーズ内」スコープラベルに使う略称表記（『たんプリ』など、引用符込み）。 サイト共通の title_short 非表示ルールの例外で、この箇所のみ series.title_short を『』で括る（未設定時は正式タイトル）。</summary>
        public string SeriesScopeShortQuoted { get; set; } = "";
        public IReadOnlyList<ThemeSongRow> ThemeSongs { get; set; } = Array.Empty<ThemeSongRow>();
        public IReadOnlyList<CreditBlockView> CreditBlocks { get; set; } = Array.Empty<CreditBlockView>();
        /// <summary>主要スタッフ情報（脚本／絵コンテ／演出／作画監督／美術）。クレジット階層から抽出した抜粋。</summary>
        public IReadOnlyList<StaffRow> Staff { get; set; } = Array.Empty<StaffRow>();
        /// <summary>チーフの組み合わせの通算回数（絵コンテと演出 / 演出と作画監督 / 脚本・演出・作画監督）。構成役職が揃わない組み合わせと、絵コンテと演出の兼任は入らない。</summary>
        public IReadOnlyList<StaffComboRow> StaffCombos { get; set; } = Array.Empty<StaffComboRow>();
        /// <summary>チーフの役職ごと・人ごとの通算回数（閉じた状態では組み合わせの行の上に 1 人 1 かたまりで出す）。</summary>
        public IReadOnlyList<StaffComboRow> StaffRoleCards { get; set; } = Array.Empty<StaffComboRow>();
        /// <summary>「くわしく」を開いたときの数え方の断り（「（『○○プリキュア』第N話までのデータで数えています）」）。基準の話が無ければ空文字。</summary>
        public string StaffComboNote { get; set; } = "";
        /// <summary>「くわしく」の中のカード（役職ごと・人ごとのカード → 組み合わせのカードの順）。</summary>
        public IReadOnlyList<StaffComboRow> StaffComboCards { get; set; } = Array.Empty<StaffComboRow>();
        /// <summary>h1 直下の歴代記録バッジ。歴代 10 位以内、またはシリーズ内で最長・最短の尺を持つ回だけ非空。</summary>
        public IReadOnlyList<RecordBadge> RecordBadges { get; set; } = Array.Empty<RecordBadge>();
        /// <summary>BGM リスト（episode_uses をパートごとにまとめ、アバンからの通し番号を振ったもの）。使用曲の記録が無い回は空で、テンプレ側で節ごと出さない。</summary>
        public EpisodeBgmList BgmList { get; set; } = EpisodeBgmList.Empty;
        /// <summary>通算情報の項目列（シリーズ内話数 + 全シリーズ通算 + ニチアサ通算 等）。テンプレ側で放送日時と並ぶファクトタイルとして描画。</summary>
        public IReadOnlyList<TotalsItem> Totals { get; set; } = Array.Empty<TotalsItem>();
        /// <summary>ビルド時刻時点の参照点キャプション（例：「『キミとアイドルプリキュア♪』第14話(2026.5.3)時点」）。 毎週変動するセクションの右下注記に出す。</summary>
        public string BuildPointCaption { get; set; } = "";
        /// <summary>サブタイトル分析専用の参照点（サブタイトル登録済みの最終話基準。放送済基準の BuildPointCaption とは別物）。</summary>
        public string SubtitleBuildPointCaption { get; set; } = "";
        /// <summary>クレジット横断のサイト全体カバレッジラベル。</summary>
        public string CoverageLabel { get; set; } = "";
        /// <summary>アニメ雑誌サブタイトル掲載セクションの状態バッジラベル（掲載 / 非公開 / 未定）。 空文字ならセクション自体を出さない（掲載状態未登録、または担当号未確定）。</summary>
        public string MagazineStatusLabel { get; set; } = "";
        /// <summary>状態バッジの配色用 CSS modifier クラス（magazine-subtitle-badge-published 等）。</summary>
        public string MagazineStatusClass { get; set; } = "";
        /// <summary>担当号と発売日の表記（例：「2026年9月号 (2026年8月7日発売)」）。</summary>
        public string MagazineIssueLabel { get; set; } = "";
        public string PrevUrl { get; set; } = "";
        public string PrevLabel { get; set; } = "";
        public string NextUrl { get; set; } = "";
        public string NextLabel { get; set; } = "";
        /// <summary>ページネーション端ボタンに表示する前話ラベル（例：「#3 〇〇〇」、ガード済み HTML）。前話が無いときは空文字。</summary>
        public string PrevPagerLabelHtml { get; set; } = "";
        /// <summary>ページネーション端ボタンに表示する次話ラベル（例：「#5 〇〇〇」、ガード済み HTML）。次話が無いときは空文字。</summary>
        public string NextPagerLabelHtml { get; set; } = "";
        /// <summary>次話が無いときに次話カードへ出す但し書き。 放送中シリーズの最新話は「(COMING SOON)」、完結済みシリーズの最終話は空文字（何も出さない）。</summary>
        public string NextAbsentLabel { get; set; } = "";
        /// <summary>前話が別シリーズ（続編元）のときの『正式タイトル』。同一シリーズ内なら空文字。</summary>
        public string PrevSeriesTitle { get; set; } = "";
        /// <summary>次話が別シリーズ（続編先）のときの『正式タイトル』。同一シリーズ内なら空文字。</summary>
        public string NextSeriesTitle { get; set; } = "";
        /// <summary>同シリーズ全話分の話数ページネーション。テンプレ側で上下 2 か所に展開する。</summary>
        public IReadOnlyList<PaginationItem> Pagination { get; set; } = Array.Empty<PaginationItem>();
    }

    /// <summary>エピソード詳細の BGM リスト（その回で流れた劇伴・歌などを、流れた順に並べたもの）。</summary>
    private sealed class EpisodeBgmList
    {
        /// <summary>使用曲の記録が無い回の空のリスト。</summary>
        public static readonly EpisodeBgmList Empty = new();
        /// <summary>パートごとのまとまり（パートの表示順）。0 件ならテンプレ側で節ごと出さない。</summary>
        public IReadOnlyList<EpisodeBgmGroup> Groups { get; set; } = Array.Empty<EpisodeBgmGroup>();
        /// <summary>見出しの下に 1 回だけ出す作曲・編曲の札（劇伴の行の過半が同じ顔ぶれのとき）。無ければ空文字。</summary>
        public string CommonStaffHtml { get; set; } = "";
        /// <summary>再生ボタンを持つ行が 1 つでもあるか（再生スクリプトを読み込むかの判定）。</summary>
        public bool HasPlay { get; set; }
    }

    /// <summary>BGM リストのパート 1 つ分。</summary>
    private sealed class EpisodeBgmGroup
    {
        /// <summary>パート種別の表示ラベル（例: "アバンタイトル"、"Aパート"）。</summary>
        public string PartLabel { get; set; } = "";
        /// <summary>このパートの行（use_order, sub_order 昇順）。</summary>
        public IReadOnlyList<EpisodeBgmRow> Rows { get; set; } = Array.Empty<EpisodeBgmRow>();
    }

    /// <summary>BGM リストの 1 行。劇伴なら M ナンバー・メニュー・初出盤のトラック・配信音源、歌なら曲名と楽曲詳細へのリンク。</summary>
    private sealed class EpisodeBgmRow
    {
        /// <summary>アバンからの通し番号（枝番の行は「5-1」）。</summary>
        public string NoLabel { get; set; } = "";
        /// <summary>内容種別コード（"BGM" / "SONG" / "DRAMA" など）。番号の丸の色と、M ナンバーの位置の出し分けに使う。</summary>
        public string Kind { get; set; } = "";
        /// <summary>内容種別の表示ラベル（"歌"、"劇伴"、"ドラマ" 等）。劇伴でない行で、M ナンバーの位置に札として出す。</summary>
        public string KindLabel { get; set; } = "";
        /// <summary>M ナンバー（劇伴の行だけ。仮 M 番号の曲と劇伴でない行は空文字）。</summary>
        public string MNo { get; set; } = "";
        /// <summary>仮 M 番号の曲か（M ナンバーの位置に「不明」と出す）。</summary>
        public bool IsTempMNo { get; set; }
        /// <summary>劇伴のメニュー、歌のタイトル、テキスト系の override 文字列など。</summary>
        public string Title { get; set; } = "";
        /// <summary>歌の行の添え書き（歌唱者・サイズ・パートなど）。劇伴の行は空文字。</summary>
        public string SubTitle { get; set; } = "";
        /// <summary>歌の行の楽曲詳細ページへのリンク（それ以外は空）。</summary>
        public string SongLink { get; set; } = "";
        /// <summary>劇伴の行の、劇伴詳細のその曲のカードへのリンク（それ以外は空）。カード全体のリンク先。</summary>
        public string CueUrl { get; set; } = "";
        /// <summary>この行にだけ出す作曲・編曲の札（見出しの下にまとめた顔ぶれと同じ行は空文字）。</summary>
        public string StaffHtml { get; set; } = "";
        /// <summary>初出盤のトラック（「{盤の略称}-Tr.{N}」）。収録盤が無ければ空文字。</summary>
        public string DiscLabel { get; set; } = "";
        /// <summary>初出盤の商品詳細の該当トラックへの URL。</summary>
        public string DiscUrl { get; set; } = "";
        /// <summary>初出盤の商品名（リンクの title 属性）。</summary>
        public string DiscTitleFull { get; set; } = "";
        /// <summary>初出盤でのトラックタイトル。無ければ空文字。</summary>
        public string TrackTitle { get; set; } = "";
        /// <summary>その回で流れた長さ（"m:ss" 形式）。秒数情報がなければ空文字。</summary>
        public string DurationLabel { get; set; } = "";
        /// <summary>配信音源（YouTube アートトラック）の動画 ID。空なら再生ボタンを出さない。</summary>
        public string ArtTrackId { get; set; } = "";
        /// <summary>配信音源が YouTube Music Premium 会員限定か。</summary>
        public bool ArtTrackPremiumOnly { get; set; }
        /// <summary>実際に鳴る音源が収録されているアルバム（プレイヤーの副題）。</summary>
        public string ArtTrackAlbum { get; set; } = "";
        /// <summary>音源が会員限定だったときの代わり（誰でも再生できる別の盤の同じ曲）。無ければ空文字。</summary>
        public string AltArtTrackId { get; set; } = "";
        /// <summary>代わりの音源が収録されているアルバム。</summary>
        public string AltArtTrackAlbum { get; set; } = "";
        /// <summary>プレイヤーに出す曲名（「M14 なぎさのテーマ」）。</summary>
        public string PlayTitle { get; set; } = "";
        /// <summary>本放送限定フラグ（「本放送のみ」を末尾に表示）。</summary>
        public bool IsBroadcastOnly { get; set; }
    }

    /// <summary>主要スタッフ 1 行（役職名 + 人物名のリスト）。</summary>
    private sealed class StaffRow
    {
        /// <summary>表示用役職名（札の文字。"脚本" / "絵コンテ" / "演出" / "総作画監督" / "作画監督" / "美術" / 統合行の "絵コンテ・演出" など）。</summary>
        public string RoleLabel { get; set; } = "";

        /// <summary>役職コード（バッジの data-role-code）。統合行は空文字。</summary>
        public string RoleCode { get; set; } = "";

        /// <summary>バッジの style 属性の値（作品の表の行の色から作った地・字・枠の色）。統合行は空文字（<see cref="SubRoleLinks"/> の各値を使う）。</summary>
        public string BadgeStyle { get; set; } = "";

        /// <summary>作品の表の行の色（<c>#rrggbb</c>）。OGP カードの役職名の色。統合行は空文字。</summary>
        public string ColorHex { get; set; } = "";

        /// <summary>役職統計詳細ページの URL。<c>"/creators/roles/{rep_role_code}/"</c> 形式。 空文字のときはテンプレ側でリンク化せずプレーンテキスト表示。 「絵コンテ・演出」統合行ではこの値ではなく <see cref="SubRoleLinks"/> を使う。</summary>
        public string RoleUrl { get; set; } = "";

        /// <summary>統合ラベル時の構成役職リンク群。</summary>
        public IReadOnlyList<StaffRoleLink> SubRoleLinks { get; set; } = Array.Empty<StaffRoleLink>();

        /// <summary>人物名（複数なら「、」で連結された文字列）。</summary>
        public string NamesLine { get; set; } = "";
    }

    /// <summary>統合ラベル「絵コンテ・演出」を分割描画するためのリンク 1 件分。 テンプレ側では <c>&lt;a href="{Url}"&gt;{Label}&lt;/a&gt;</c> として埋め込む。</summary>
    private sealed class StaffRoleLink
    {
        /// <summary>役職コード（バッジの data-role-code）。</summary>
        public string Code { get; set; } = "";
        public string Label { get; set; } = "";
        public string Url { get; set; } = "";
        /// <summary>バッジの style 属性の値（作品の表の行の色から作った地・字・枠の色）。</summary>
        public string BadgeStyle { get; set; } = "";
        /// <summary>作品の表の行の色（<c>#rrggbb</c>）。OGP カードの役職名の色。</summary>
        public string ColorHex { get; set; } = "";
    }

    /// <summary>
    /// チーフの組み合わせの通算回数、または役職ごと・人ごとの通算回数 1 件。
    /// 組み合わせは閉じた状態で「[絵コンテ]×[演出] 2 回目」、開いた状態はどちらもカード
    /// （「3 回中 2 回目」・顔ぶれ・放送順の玉の列・前回と次回のミニカード。役職ごとのカードは前の回からの空きも）。
    /// </summary>
    private sealed class StaffComboRow
    {
        /// <summary>畳んだ一覧で札の後ろに出す名前（字だけ。その回にクレジットされた名義。役職ごと・人ごとの項目だけ。組み合わせの項目は空）。</summary>
        public string MiniName { get; set; } = "";
        /// <summary>畳んだ一覧の名前が今の名乗りと違うときに、後ろに小さく添える今の名乗り（同じなら空）。</summary>
        public string MiniCurrentNote { get; set; } = "";
        /// <summary>カードの名前（組み合わせは「絵コンテと演出」など、役職ごとは「演出 志水 淳児」）。読み上げ用。</summary>
        public string Label { get; set; } = "";
        /// <summary>役職の札（組み合わせは組み合わせの役職の順、役職ごとは 1 つ）。</summary>
        public IReadOnlyList<StaffComboBadge> Badges { get; set; } = Array.Empty<StaffComboBadge>();
        /// <summary>この話が何回目か（1 始まり）。</summary>
        public int Ordinal { get; set; }
        /// <summary>収録済みの範囲での登場回数。</summary>
        public int Total { get; set; }
        /// <summary>初めての回か。</summary>
        public bool IsFirst => Ordinal == 1;
        /// <summary>回数を赤で目立たせるか（節目の回数。<see cref="IsMilestoneOrdinal"/>）。</summary>
        public bool IsOrdinalNotable => IsMilestoneOrdinal(Ordinal);
        /// <summary>初めての回に回数の代わりに出す文（組み合わせは「初」、役職ごとは「初担当」）。</summary>
        public string FirstLabel { get; set; } = "";
        /// <summary>連続担当（「3話連続」）か前の回からの空き（「1年10か月ぶり」など）。役職ごとのカードだけ。無ければ空文字。</summary>
        public string GapLabel { get; set; } = "";
        /// <summary><see cref="GapLabel"/> を赤で目立たせるか（連続担当と、26 週以上の空き）。</summary>
        public bool IsGapNotable { get; set; }
        /// <summary>顔ぶれ（人物ページへのリンク済み HTML 断片）。</summary>
        public string NamesHtml { get; set; } = "";        /// <summary>放送順の玉の列。</summary>
        public IReadOnlyList<ComboBead> Beads { get; set; } = Array.Empty<ComboBead>();
        /// <summary>玉を小さく描くか（玉が多い列）。</summary>
        public bool IsDense { get; set; }
        /// <summary>前回（初回なら null）。</summary>
        public ComboNav? Prev { get; set; }
        /// <summary>次回（最新なら null）。</summary>
        public ComboNav? Next { get; set; }
    }

    /// <summary>組み合わせの役職の札 1 つ。<see cref="Code"/> は札の色（data-role-code）、<see cref="Url"/> は役職のページ（空ならリンクしない）。</summary>
    private sealed class StaffComboBadge
    {
        public string Code { get; set; } = "";
        public string Label { get; set; } = "";
        public string Url { get; set; } = "";
    }

    /// <summary>放送順の玉 1 つ（その話へのリンク）。<see cref="IsGap"/> なら玉ではなく省略の「…」。</summary>
    private sealed class ComboBead
    {
        public bool IsGap { get; set; }
        public string Url { get; set; } = "";
        /// <summary>触れたときと読み上げの文（「9 回目：『ハピネスチャージプリキュア！』 第25話（2014年7月20日）」）。</summary>
        public string Label { get; set; } = "";
        /// <summary>is-past / is-current / is-future。</summary>
        public string State { get; set; } = "";
        /// <summary>玉の下に添える年（年が変わる玉だけ。間引いた玉と年が変わらない玉は空）。</summary>
        public string YearLabel { get; set; } = "";
    }

    /// <summary>前回・次回のミニカード。<see cref="SeriesTitle"/> は別の作品の話のときだけ入る。</summary>
    private sealed class ComboNav
    {
        public string Url { get; set; } = "";
        /// <summary>「第42話」。</summary>
        public string EpisodeLabel { get; set; } = "";
        public string SeriesTitle { get; set; } = "";
        /// <summary>触れたときの文（作品名・話数・放送日）。</summary>
        public string Title { get; set; } = "";
    }

    /// <summary>h1 直下の歴代記録バッジ 1 件（「Aパート 歴代 2 位の長さ」など）。</summary>
    private sealed class RecordBadge
    {
        public string Label { get; set; } = "";
        /// <summary>根拠のランキングページ。</summary>
        public string Url { get; set; } = "";
        /// <summary>配色の modifier（is-global = 歴代、is-series = シリーズ内）。</summary>
        public string Css { get; set; } = "";
    }

    /// <summary>通算情報 1 項目（ラベル + 値 + 任意の説明）。テンプレ側で「小ラベル＋値」の縦 2 段ファクトタイル 1 枚として描画する。</summary>
    private sealed class TotalsItem
    {
        public string Label { get; set; } = "";
        public string Value { get; set; } = "";
        /// <summary>数え方の定義などの説明文。非空ならタイル全体がツールチップのトリガになる（fact-has-help）。</summary>
        public string Help { get; set; } = "";
    }

    /// <summary>話数ページネーションの 1 項目。</summary>
    private sealed class PaginationItem
    {
        public int SeriesEpNo { get; set; }
        public string Url { get; set; } = "";
        public bool IsCurrent { get; set; }
        /// <summary>省略記号（…）を出すための仮想項目。SeriesEpNo / Url は無効。</summary>
        public bool IsEllipsis { get; set; }
    }

    private sealed class SeriesRefView
    {
        public string Slug { get; set; } = "";
        public string Title { get; set; } = "";
        public string TitleShort { get; set; } = "";
    }

    /// <summary>エピソード詳細のコーナーの動画の 1 見出し分（見出しと、video_seq の順の動画と、下に添える 1 行）。</summary>
    private sealed class CornerVideoGroup
    {
        public string Heading { get; set; } = "";
        public IReadOnlyList<CornerVideo> Videos { get; set; } = Array.Empty<CornerVideo>();
        /// <summary>動画の下に添える 1 行（空なら出さない）。</summary>
        public string Note { get; set; } = "";
    }

    private sealed class CornerVideo
    {
        public string YoutubeId { get; set; } = "";
        public string Title { get; set; } = "";
    }

    /// <summary>
    /// その回のパートに結び付けた YouTube の動画を、見出しごとにまとめる（パートの順。同じパートでも見出しが違えば分ける。
    /// まとまりの中は video_seq の順＝本放送のものが先）。見出しは動画の行の見出し（heading_text）、無ければパートの添え書き
    /// （supplement。コーナーの名前）、それも無ければ動画の題。動画の行の添え書き（note_text）は、まとまりの動画の下に 1 行で出す。
    /// </summary>
    private IReadOnlyList<CornerVideoGroup> BuildCornerVideos(int episodeId)
    {
        if (!_ctx.PartVideosByEpisode.TryGetValue(episodeId, out var videos) || videos.Count == 0)
            return Array.Empty<CornerVideoGroup>();
        _ctx.EpisodePartsByEpisode.TryGetValue(episodeId, out var parts);
        string HeadingOf(Data.EpisodePartVideo v)
        {
            if (!string.IsNullOrWhiteSpace(v.HeadingText)) return v.HeadingText!.Trim();
            var part = parts?.FirstOrDefault(p => p.EpisodeSeq == v.EpisodeSeq);
            return !string.IsNullOrWhiteSpace(part?.Supplement) ? part!.Supplement!.Trim() : v.TitleText;
        }
        return videos
            .OrderBy(v => v.EpisodeSeq).ThenBy(v => v.VideoSeq)
            .GroupBy(v => (v.EpisodeSeq, Heading: HeadingOf(v)))
            .Select(g => new CornerVideoGroup
            {
                Heading = g.Key.Heading,
                Videos = g.Select(v => new CornerVideo { YoutubeId = v.VideoId, Title = v.TitleText }).ToList(),
                Note = g.Select(v => v.NoteText?.Trim()).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? ""
            })
            .ToList();
    }

    private sealed class EpisodeView
    {
        public int SeriesEpNo { get; set; }
        public string TotalEpNo { get; set; } = "";
        public string TotalOaNo { get; set; } = "";
        public string NitiasaOaNo { get; set; } = "";
        public string TitleText { get; set; } = "";
        public string TitleRichHtml { get; set; } = "";
        public string TitleKana { get; set; } = "";
        /// <summary>h1「第N話「サブタイトル」」の「」内に埋め込む、ガード済み HTML。</summary>
        public string SubtitleGuardedH1Html { get; set; } = "";
        /// <summary>subtitle-display ブロックの中身（ガード済み HTML）。</summary>
        public string SubtitleGuardedDisplayHtml { get; set; } = "";
        /// <summary>
        /// サブタイトルのテロップ画像（サイトルートからのパス）と表示の幅・高さ（CSS ピクセル）。
        /// 空なら画像を作らなかった話で、テンプレ側は <see cref="SubtitleGuardedDisplayHtml"/> を出す。
        /// </summary>
        public string SubtitleTelopSrc { get; set; } = "";
        public int SubtitleTelopWidth { get; set; }
        public int SubtitleTelopHeight { get; set; }
        /// <summary>
        /// ビルドの時点で解禁前の話の解禁時刻（ISO 8601）。空でなければ、テンプレ側は画像と <see cref="SubtitleGuardedDisplayHtml"/> の両方を出し、
        /// 解禁されるか閲覧者が先の題を見る設定にするまで画像を隠す。
        /// </summary>
        public string SubtitleTelopRevealAt { get; set; } = "";
        /// <summary>放送日時を「2004年2月1日 8:30〜9:00」形式で。尺未登録時は終了時刻なし。</summary>
        public string OnAirDateTime { get; set; } = "";
        public string ToeiAnimSummaryUrl { get; set; } = "";
        public string ToeiAnimLineupUrl { get; set; } = "";
        public string YoutubeTrailerUrl { get; set; } = "";
        public string YoutubeId { get; set; } = "";
        /// <summary>特別予告（本放送時）の YouTube URL と抽出済み動画 ID。ID が空なら詳細ページに特別予告ブロックを出さない。</summary>
        public string SpecialYoutubeTrailerUrl { get; set; } = "";
        public string SpecialYoutubeId { get; set; } = "";
        /// <summary>パートに結び付けたコーナーの動画（パートの順。見出しはパートの添え書き）。無い回は空で、何も出さない。</summary>
        public IReadOnlyList<CornerVideoGroup> CornerVideos { get; set; } = Array.Empty<CornerVideoGroup>();
        /// <summary>サブタイトル未確定話のプレースホルダ（（サブタイトル「未定」）等）。確定話では空文字。 非空のときテンプレ側は h1 の鉤括弧を出さず「第N話（サブタイトル「未定」）」の形で描画する。</summary>
        public string SubtitlePlaceholder { get; set; } = "";
    }

    private sealed class PartLengthStatRow
    {
        public string PartName { get; set; } = "";
        /// <summary>フォーマット帯グラフと共用の色パレット CSS クラス（fmt-p-*）。カードのチップとゲージマーカーに使う。</summary>
        public string PartCss { get; set; } = "";
        /// <summary>この回の OA 実尺（mm:ss）。OA 尺未登録なら空でカード側非表示。</summary>
        public string DurationLabel { get; set; } = "";
        public int SeriesRank { get; set; }
        public int SeriesTotal { get; set; }
        public string SeriesHensachi { get; set; } = "";
        /// <summary>偏差値ゲージ（25〜75 スケール）上のマーカー位置（左から %）。style 属性用。</summary>
        public string SeriesGaugePct { get; set; } = "";
        /// <summary>シリーズ内分布のヒストグラム（ゲージ背景用の棒高さ % × 25 ビン）。</summary>
        public IReadOnlyList<int> SeriesHist { get; set; } = Array.Empty<int>();
        public int GlobalRank { get; set; }
        public int GlobalTotal { get; set; }
        public string GlobalHensachi { get; set; } = "";
        /// <summary>歴代側ゲージのマーカー位置（左から %）。style 属性用。</summary>
        public string GlobalGaugePct { get; set; } = "";
        /// <summary>歴代全体分布のヒストグラム（ゲージ背景用の棒高さ % × 25 ビン）。</summary>
        public IReadOnlyList<int> GlobalHist { get; set; } = Array.Empty<int>();
    }

    /// <summary>偏差値を 25〜75 スケールのゲージ位置（0〜100%）へ変換する。範囲外はゲージ端に丸める。</summary>
    private static string HensachiGaugePercent(double hensachi) => HensachiGauge.Percent(hensachi);

    /// <summary>主題歌 1 行（テーブルではなく縦リスト 1 行表現）の DTO。</summary>
    private sealed class ThemeSongRow
    {
        /// <summary>区分バッジの並び（"オープニング主題歌" / "エンディング主題歌" / "挿入歌"）。同じ録音を何度か使った回は使った順に複数。</summary>
        public List<ThemeSongKindEntry> Kinds { get; } = new();
        /// <summary>楽曲タイトル。テンプレ側で <c>「タイトル」</c> のようにカギ括弧で括る。
        /// 「親 song.title + 半角SP + variant_label 接尾辞」で組む（SongsGenerator displayTitle 慣例）。</summary>
        public string Title { get; set; } = "";
        /// <summary>親 song のタイトル（VariantLabel に依存しない常に <c>songs.title</c> の値）。
        /// テンプレ側で「収録は recording だが、クレジット文脈では親 song のタイトルで表示」したいときに使う。</summary>
        public string SongTitle { get; set; } = "";
        /// <summary>楽曲詳細ページへのリンク URL（song_id が引けたときだけセット）。</summary>
        public string SongLink { get; set; } = "";
        /// <summary>録音バージョン表記（例: "TV size"）。空文字なら表示しない。</summary>
        public string VariantLabel { get; set; } = "";
        /// <summary>歌唱者の平文（<see cref="CreditText.Vocalists"/> で構造化優先に解決済み。構造化行が無ければ <c>song_recordings.singer_name</c>）。 画面表示は <see cref="VocalistsHtml"/> を使う。</summary>
        public string SingerName { get; set; } = "";
        /// <summary>本放送限定フラグ（「（本放送のみ）」を末尾に併記する）。</summary>
        public bool IsBroadcastOnly { get; set; }
        /// <summary>この回ではインストゥルメンタルで使った印（曲名の後ろ、カギ括弧の内側に「（インストゥルメンタル）」を添える）。</summary>
        public bool IsInstrumental { get; set; }
        /// <summary>その回で流れたサイズの名前の並び（例: "TVサイズ Type.I"）。違うサイズだけを使った順に。曲名の後ろに緑のピルで出す。空なら出さない。</summary>
        public List<string> SizeLabels { get; } = new();
        /// <summary>再生ボタンの並び（サイズごと・使った順。鳴らす音源が同じなら 1 つ）。空ならボタンを出さない。</summary>
        public List<ThemeSongPlay> Plays { get; } = new();
        /// <summary>サイズの札を縦に並べる行（札が 2 つ以上のときだけ。札ごとにそのサイズの再生ボタン）。</summary>
        public List<ThemeSongSizeRow> SizeRows => ThemeSongCardParts.SizeRows(SizeLabels, Plays);
        /// <summary>カードの右上に置く再生ボタン（札を縦に並べるときは、どの札にも当たらないものだけ）。</summary>
        public List<ThemeSongPlay> LoosePlays => ThemeSongCardParts.LoosePlays(SizeLabels, Plays);

        // ── 構造化クレジット由来の HTML 群 ──
        /// <summary>作詞の表示用 HTML。</summary>
        public string LyricsHtml { get; set; } = "";
        /// <summary>「作詞」役職ラベル HTML（/creators/roles/{rep}/ リンク化済み、未登録時は平文）。</summary>
        public string LyricsRoleLabelHtml { get; set; } = "";
        /// <summary>作曲の表示用 HTML（仕様は <see cref="LyricsHtml"/> と同様）。</summary>
        public string CompositionHtml { get; set; } = "";
        /// <summary>「作曲」役職ラベル HTML。</summary>
        public string CompositionRoleLabelHtml { get; set; } = "";
        /// <summary>編曲の表示用 HTML（仕様は <see cref="LyricsHtml"/> と同様）。</summary>
        public string ArrangementHtml { get; set; } = "";
        /// <summary>「編曲」役職ラベル HTML。</summary>
        public string ArrangementRoleLabelHtml { get; set; } = "";
        /// <summary>メドレー編曲の表示用 HTML（構造化行だけ。無ければ空文字で、テンプレは行を出さない）。</summary>
        public string MedleyArrangementHtml { get; set; } = "";
        /// <summary>「メドレー編曲」役職ラベル HTML。</summary>
        public string MedleyArrangementRoleLabelHtml { get; set; } = "";
        /// <summary>歌唱者の表示用 HTML。</summary>
        public string VocalistsHtml { get; set; } = "";
        /// <summary>「歌」役職ラベル HTML。 他の作詞・作曲・編曲ラベルと同様に <c>/creators/roles/VOCALS/</c> へのリンク付き HTML。 未登録時はフォールバック固定文字列「歌」が入る。</summary>
        public string VocalistsRoleLabelHtml { get; set; } = "";
        /// <summary>コーラス（BACKING_VOCALS 役）連名の表示用 HTML。 該当録音にコーラス行が無ければ空文字列（テンプレ側で行ごと出さない）。</summary>
        public string ChorusHtml { get; set; } = "";
        /// <summary>「コーラス」役職ラベル HTML。 <see cref="ChorusHtml"/> が非空のときだけセットされる（<c>/creators/roles/BACKING_VOCALS/</c> へのリンク化済み HTML、未登録時はフォールバック固定文字列「コーラス」）。</summary>
        public string ChorusRoleLabelHtml { get; set; } = "";
        /// <summary>台詞（DIALOGUE 役）連名の表示用 HTML。 該当録音に台詞行が無ければ空文字列（テンプレ側で行ごと出さない）。</summary>
        public string DialogueHtml { get; set; } = "";
        /// <summary>「台詞」役職ラベル HTML。 <see cref="DialogueHtml"/> が非空のときだけセットされる（<c>/creators/roles/DIALOGUE/</c> へのリンク化済み HTML、未登録時はフォールバック固定文字列「台詞」）。</summary>
        public string DialogueRoleLabelHtml { get; set; } = "";
        /// <summary>語り（SPOKEN_WORD 役）連名の表示用 HTML。 該当録音に語りの行が無ければ空文字列（テンプレ側で行ごと出さない）。</summary>
        public string SpokenWordHtml { get; set; } = "";
        /// <summary>「語り」役職ラベル HTML。 <see cref="SpokenWordHtml"/> が非空のときだけセットされる。</summary>
        public string SpokenWordRoleLabelHtml { get; set; } = "";
        /// <summary>歌・作家の「役職バッジ + 名義」の並び（<see cref="ThemeSongCreditBadges.Build"/>）。テンプレはこれを
        /// <c>.staff-badges-row</c> の中に置く。名義がすべて空なら空文字。</summary>
        public string CreditBadgesHtml { get; set; } = "";
    }

    private sealed class CreditBlockView
    {
        public string CreditKindLabel { get; set; } = "";
        public string Html { get; set; } = "";
    }
}
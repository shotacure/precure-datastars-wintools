using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Dapper;
using PrecureDataStars.Catalog.Forms.Drafting;
using PrecureDataStars.Data;
using PrecureDataStars.Data.Models;
using PrecureDataStars.Data.Repositories;

namespace PrecureDataStars.Catalog.Forms;

/// <summary>
/// クレジット編集フォーム（<see cref="CreditEditorForm"/>）のツリーノード表示で使う
/// マスタ名解決のキャッシュ。
/// ツリー再構築時にエントリ毎の参照先（人物名義 / 企業屋号 / ロゴ / キャラクター名義 /
/// 歌録音 / 役職）をマスタから引いてプレビュー文字列を生成し、結果をキャッシュする。
/// 同フォーム内では同じ alias_id 等を何度も解決することが多いため、ヒット率の高い
/// シンプルな辞書キャッシュを採用する。
/// クレジットを別のものに切り替えるタイミングでキャッシュを破棄する必要は無い。
/// マスタ側が更新されてもセッション中は表示用の古い値を引きずるが、編集 UI 側で
/// 明示リロード（<see cref="ClearAll"/>）を呼べば再取得できる。B-1 段階では
/// マスタ更新がフォームをまたぐことは無い前提でキャッシュは破棄しない方針。
/// </summary>
internal sealed class LookupCache : ILookupCache
{
    private readonly PersonAliasesRepository _personAliasesRepo;
    private readonly CompanyAliasesRepository _companyAliasesRepo;
    private readonly LogosRepository _logosRepo;
    private readonly CharacterAliasesRepository _characterAliasesRepo;
    private readonly SongRecordingsRepository _songRecRepo;
    private readonly RolesRepository _rolesRepo;
    // 役職テンプレ展開時に episode_theme_songs を JOIN するために
    // 直接接続を取れる IConnectionFactory を保持しておく。
    private readonly PrecureDataStars.Data.Db.IConnectionFactory _factory;

    private readonly Dictionary<int, PersonAlias?> _personAliasCache = new();
    private readonly Dictionary<int, CompanyAlias?> _companyAliasCache = new();
    private readonly Dictionary<int, Logo?> _logoCache = new();
    private readonly Dictionary<int, CharacterAlias?> _characterAliasCache = new();
    private readonly Dictionary<int, SongRecording?> _songRecCache = new();
    private readonly Dictionary<string, Role?> _roleCache = new();
    private readonly Dictionary<int, string?> _seriesTitleCache = new();

    /// <summary>
    /// 「同名 alias 件数」事前展開辞書（CreditBulkInputEncoder の alias_id 明示記法出力判定用）。
    /// CreditBulkInputEncoder は「DB に同名 alias が複数存在する」エントリのラウンドトリップ性を
    /// 担保するため <c>#alias_id</c> を後置する。その判定を per-entry SELECT で叩くと N 件のクエリに
    /// なるため、初回参照時に全件ロード → name でグルーピングして件数辞書を保持し、以後は O(1) 参照。
    /// 重複統合等でマスタが更新された後にもう一度 Encoder を回したい場合は <see cref="ClearAll"/> で
    /// キャッシュ全消し。
    /// </summary>
    private Dictionary<string, int>? _personAliasNameCountMap;
    /// <summary>見分けの括弧の付いた人物の名義の alias_id（<see cref="IsDisambiguatedPersonAliasAsync"/>）。初回に 1 度だけ引く。</summary>
    private HashSet<int>? _disambiguatedPersonAliasIds;
    private Dictionary<string, int>? _characterAliasNameCountMap;
    private Dictionary<string, int>? _companyAliasNameCountMap;

    /// <summary>直近の <see cref="BuildEntryPreviewAsync"/> 結果（entry_id → プレビュー文字列）。 ツリー選択時に同期取得で使う。</summary>
    private readonly Dictionary<int, string> _entryPreviewCache = new();

    /// <summary>現セッションで「保存待ち」のマスタを引き当てるための Draft セッション参照。
    /// 各種 <c>Lookup*Async</c> / <c>Build*PreviewAsync</c> は ID が負数のとき DB ではなく
    /// このセッションの <c>PendingXxxAliases</c> / <c>PendingLogos</c> から表示名を解決し、
    /// 「⚠ 名前」プレフィクス付きで返す。未確定マスタが UI 上で視覚的に区別できるようにする
    /// （ステージD 仕上げ）。<c>null</c> のときは負数 ID の解決を行わず、従来挙動と同じ
    /// 「alias#-1 (未登録)」のような表示になる。</summary>
    private CreditDraftSession? _pendingSession;

    /// <summary>未確定マスタ名の前に付けるマーク。「保存待ち」を視覚化する。TreeView 等のプレーンテキスト経路向け。</summary>
    private const string PendingMark = "⚠ ";

    /// <summary>HTML プレビュー経路の未確定マスタを「⚠ + 名前」全体まとめて赤太字に包むラッパ。
    /// 名前本体は呼び出し側で HtmlEncode 済みの文字列を渡す。
    /// TreeView 側のノード全体赤色（PendingNodeColor = #cc0000）と意味論を揃える。</summary>
    private static string WrapPendingHtml(string encodedName)
        => $"<span style=\"color:#c00;font-weight:bold;\">⚠ {encodedName}</span>";

    public LookupCache(
        PersonAliasesRepository personAliasesRepo,
        CompanyAliasesRepository companyAliasesRepo,
        LogosRepository logosRepo,
        CharacterAliasesRepository characterAliasesRepo,
        SongRecordingsRepository songRecRepo,
        RolesRepository rolesRepo,
        PrecureDataStars.Data.Db.IConnectionFactory factory)
    {
        _personAliasesRepo = personAliasesRepo;
        _companyAliasesRepo = companyAliasesRepo;
        _logosRepo = logosRepo;
        _characterAliasesRepo = characterAliasesRepo;
        _songRecRepo = songRecRepo;
        _rolesRepo = rolesRepo;
        _factory = factory;
    }

    /// <summary>IConnectionFactory アクセサ。役職テンプレ展開時に <see cref="TemplateRendering.RoleTemplateRenderer"/> へ渡すために公開する。</summary>
    internal PrecureDataStars.Data.Db.IConnectionFactory Factory => _factory;

    /// <summary>キャッシュをすべて破棄する（マスタ更新後の明示リロード用）。</summary>
    public void ClearAll()
    {
        _personAliasCache.Clear();
        _companyAliasCache.Clear();
        _logoCache.Clear();
        _characterAliasCache.Clear();
        _songRecCache.Clear();
        _roleCache.Clear();
        _seriesTitleCache.Clear();
        _entryPreviewCache.Clear();
        _personAliasNameCountMap = null;
        _disambiguatedPersonAliasIds = null;
        _characterAliasNameCountMap = null;
        _companyAliasNameCountMap = null;
    }

    /// <summary>
    /// 「同名 person_alias 件数」を返す（CreditBulkInputEncoder の alias_id 明示記法出力判定用）。
    /// 初回呼び出し時に <see cref="PersonAliasesRepository.GetAllAsync"/> で全件取得して name 別件数辞書を構築、
    /// 以後はメモリ参照で O(1)。Encoder は件数 ≥ 2 のときに <c>#alias_id</c> を後置する判定で使う。
    /// </summary>
    public async Task<int> GetSameNamePersonAliasCountAsync(string name)
    {
        if (string.IsNullOrEmpty(name)) return 0;
        if (_personAliasNameCountMap is null)
        {
            var all = await _personAliasesRepo.GetAllAsync(includeDeleted: false);
            _personAliasNameCountMap = all
                .GroupBy(a => a.Name ?? string.Empty, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        }
        return _personAliasNameCountMap.TryGetValue(name, out var c) ? c : 0;
    }

    /// <summary>
    /// 名義の人物に見分けの括弧（persons.disambiguation）が付いているかを返す（CreditBulkInputEncoder の alias_id 明示記法出力判定用）。
    /// 括弧の付いた人物は、同じ名前の名義が 1 件だけでも「名前#alias_id」で書き出す（名前だけだと、読み戻すときに
    /// 同じ名前の別の人への取り違えの点検で止まるため）。
    /// </summary>
    public async Task<bool> IsDisambiguatedPersonAliasAsync(int aliasId)
    {
        _disambiguatedPersonAliasIds ??= new HashSet<int>(await _personAliasesRepo.GetAliasIdsOfDisambiguatedPersonsAsync());
        return _disambiguatedPersonAliasIds.Contains(aliasId);
    }

    /// <summary>「同名 character_alias 件数」を返す（用法は <see cref="GetSameNamePersonAliasCountAsync"/> と同様）。</summary>
    public async Task<int> GetSameNameCharacterAliasCountAsync(string name)
    {
        if (string.IsNullOrEmpty(name)) return 0;
        if (_characterAliasNameCountMap is null)
        {
            var all = await _characterAliasesRepo.GetAllAsync(includeDeleted: false);
            _characterAliasNameCountMap = all
                .GroupBy(a => a.Name ?? string.Empty, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        }
        return _characterAliasNameCountMap.TryGetValue(name, out var c) ? c : 0;
    }

    /// <summary>「同名 company_alias 件数」を返す（用法は <see cref="GetSameNamePersonAliasCountAsync"/> と同様）。</summary>
    public async Task<int> GetSameNameCompanyAliasCountAsync(string name)
    {
        if (string.IsNullOrEmpty(name)) return 0;
        if (_companyAliasNameCountMap is null)
        {
            var all = await _companyAliasesRepo.GetAllAsync(includeDeleted: false);
            _companyAliasNameCountMap = all
                .GroupBy(a => a.Name ?? string.Empty, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        }
        return _companyAliasNameCountMap.TryGetValue(name, out var c) ? c : 0;
    }

    /// <summary>Draft セッション参照を差し替える（クレジット切替時に親フォームが呼ぶ）。
    /// セッションが変わったら前セッションの負数 ID 解決結果は無効なので、プレビューキャッシュも
    /// クリアする（個別マスタキャッシュは正 ID のみが入っているため流用可）。</summary>
    internal void SetPendingSession(CreditDraftSession? session)
    {
        _pendingSession = session;
        _entryPreviewCache.Clear();
    }

    /// <summary>指定 ID が未確定マスタ（Pending）の負数仮 ID なら、Pending マップから引いた
    /// "⚠ 名前" 文字列を返す。該当 Pending が見つからない場合は null。
    /// 正数 ID または Session 未設定なら null を返す（呼び出し元が DB 経路にフォールバックする）。</summary>
    private string? ResolvePendingPersonAliasName(int aliasId)
    {
        if (aliasId >= 0 || _pendingSession is null) return null;
        return _pendingSession.PendingPersonAliases.TryGetValue(aliasId, out var pending)
            ? PendingMark + pending.AliasName
            : null;
    }

    private string? ResolvePendingCharacterAliasName(int aliasId)
    {
        if (aliasId >= 0 || _pendingSession is null) return null;
        return _pendingSession.PendingCharacterAliases.TryGetValue(aliasId, out var pending)
            ? PendingMark + pending.AliasName
            : null;
    }

    private string? ResolvePendingCompanyAliasName(int aliasId)
    {
        if (aliasId >= 0 || _pendingSession is null) return null;
        return _pendingSession.PendingCompanyAliases.TryGetValue(aliasId, out var pending)
            ? PendingMark + pending.AliasName
            : null;
    }

    /// <summary>Pending Logo の表示用文字列を組み立てて返す（"⚠ {親屋号名}  {CIラベル}" 形式）。
    /// 親屋号も Pending の場合は再帰的に Pending CompanyAlias を引く。</summary>
    private string? ResolvePendingLogoName(int logoId)
    {
        if (logoId >= 0 || _pendingSession is null) return null;
        if (!_pendingSession.PendingLogos.TryGetValue(logoId, out var pending)) return null;

        // 親屋号の表示名：正の実 ID なら従来通り DB 引き、負数なら Pending マップから。
        // ここでは同期的な表示文字列の組み立てが要るため、Pending 解決のみ同期で行い、
        // 実 ID 解決は呼び出し側に委ねる前提で「alias#{id}」フォールバックに留める。
        string parentName = pending.CompanyAliasId < 0
            ? (ResolvePendingCompanyAliasName(pending.CompanyAliasId) ?? $"alias#{pending.CompanyAliasId}")
            : $"alias#{pending.CompanyAliasId}";
        return $"{PendingMark}{parentName}  {pending.CiVersionLabel ?? ""}";
    }

    // ─── 公開：個別キャッシュの無効化 ───
    // QuickAdd ダイアログでマスタを新規投入した直後に呼び、対応する個別キャッシュ + プレビュー
    // キャッシュを破棄する。これにより、直後の RefreshPreviewsAsync で新 ID の名前解決が
    // 確実に DB から行われる（AUTO_INCREMENT で再利用された ID が古い値を返す事故を防ぐ）。

    /// <summary>person_alias_id 単位でキャッシュを無効化する。プレビューキャッシュも併せてクリア。</summary>
    public void InvalidatePersonAlias(int aliasId)
    {
        _personAliasCache.Remove(aliasId);
        _entryPreviewCache.Clear(); // プレビューはエントリ ID をキーにしているため一括で破棄
    }

    /// <summary>company_alias_id 単位でキャッシュを無効化する。</summary>
    public void InvalidateCompanyAlias(int aliasId)
    {
        _companyAliasCache.Remove(aliasId);
        // ロゴプレビューが屋号名を組み合わせるため、ロゴキャッシュも併せて破棄しておく
        _logoCache.Clear();
        _entryPreviewCache.Clear();
    }

    /// <summary>logo_id 単位でキャッシュを無効化する。</summary>
    public void InvalidateLogo(int logoId)
    {
        _logoCache.Remove(logoId);
        _entryPreviewCache.Clear();
    }

    /// <summary>character_alias_id 単位でキャッシュを無効化する。</summary>
    public void InvalidateCharacterAlias(int aliasId)
    {
        _characterAliasCache.Remove(aliasId);
        _entryPreviewCache.Clear();
    }

    // ─────────── 公開：単発 ID → 名前解決 ───────────
    // EntryEditorPanel が ID 入力欄の隣にプレビュー文字列を出すために使う。
    // 既存マスタの ID が入っていれば人間可読なラベルを、無ければ null を返す。

    /// <summary>person_alias_id → 名義名。未登録なら null。
    /// 負数 ID は Pending マスタの仮 ID として扱い、現セッションの <c>PendingPersonAliases</c> から
    /// "⚠ 名前" を返す。</summary>
    public async Task<string?> LookupPersonAliasNameAsync(int aliasId)
    {
        if (ResolvePendingPersonAliasName(aliasId) is string pendingName) return pendingName;
        var pa = await GetPersonAliasAsync(aliasId);
        return pa?.Name;
    }

    /// <summary>character_alias_id → キャラ名義名。未登録なら null。負数なら Pending 経路。</summary>
    public async Task<string?> LookupCharacterAliasNameAsync(int aliasId)
    {
        if (ResolvePendingCharacterAliasName(aliasId) is string pendingName) return pendingName;
        var ca = await GetCharacterAliasAsync(aliasId);
        return ca?.Name;
    }

    /// <summary>company_alias_id → 屋号名。未登録なら null。負数なら Pending 経路。</summary>
    public async Task<string?> LookupCompanyAliasNameAsync(int aliasId)
    {
        if (ResolvePendingCompanyAliasName(aliasId) is string pendingName) return pendingName;
        var ca = await GetCompanyAliasAsync(aliasId);
        return ca?.Name;
    }

    /// <summary>company_alias_id → クレジットの会社・ロゴのエントリに出す名前（クレジットでの表記があればそれ、無ければ屋号名）。未登録なら null。負数なら Pending 経路。</summary>
    public async Task<string?> LookupCompanyAliasCreditNameAsync(int aliasId)
    {
        if (ResolvePendingCompanyAliasName(aliasId) is string pendingName) return pendingName;
        var ca = await GetCompanyAliasAsync(aliasId);
        return ca?.CreditDisplayName();
    }

    /// <summary>series_id → 作品の正式タイトル。ブロック先頭の作品見出しの表示に使う。未登録なら null。</summary>
    public async Task<string?> LookupSeriesTitleAsync(int seriesId)
    {
        if (_seriesTitleCache.TryGetValue(seriesId, out var cached)) return cached;
        await using var conn = await _factory.CreateOpenedAsync();
        string? title = await conn.ExecuteScalarAsync<string?>(
            "SELECT title FROM series WHERE series_id = @seriesId;", new { seriesId });
        _seriesTitleCache[seriesId] = title;
        return title;
    }

    /// <summary>logo_id → "[屋号名]  [CI バージョンラベル]"。未登録なら null。負数なら Pending 経路。</summary>
    public async Task<string?> LookupLogoNameAsync(int logoId)
    {
        if (ResolvePendingLogoName(logoId) is string pendingName) return pendingName;
        var lg = await GetLogoAsync(logoId);
        if (lg is null) return null;
        var ca = await GetCompanyAliasAsync(lg.CompanyAliasId);
        string aliasName = ca?.Name ?? $"alias#{lg.CompanyAliasId}";
        return $"{aliasName}  {lg.CiVersionLabel}";
    }

    // ──────── HTML 版解決（クレジット内リンク化対応） ────────
    // Catalog 側プレビュー画面ではリンクは出さない方針（プレビューは編集中の見た目確認用途で、
    // 詳細ページへの遷移は不要）。なので各 HTML 版メソッドは表示名を取得して HTML エスケープした
    // 文字列を返すだけの素朴な実装。SiteBuilder 側 LookupCache 側ではこの実装をオーバーライド
    // して <a href> 付きの HTML 断片を返す。

    /// <summary>person_alias_id → 表示名を HTML エスケープしただけのプレーンテキスト。 プレビュー画面ではリンク不要のため、SiteBuilder 側のような <c>&lt;a href&gt;</c> ラップは行わない。
    /// 負数 ID なら Pending 経路で「⚠ + 名前」全体を赤太字で包んだ HTML を返す。</summary>
    public async Task<string?> LookupPersonAliasHtmlAsync(int aliasId)
    {
        if (aliasId < 0 && _pendingSession is not null
            && _pendingSession.PendingPersonAliases.TryGetValue(aliasId, out var pending))
        {
            return WrapPendingHtml(System.Net.WebUtility.HtmlEncode(pending.AliasName));
        }
        var pa = await GetPersonAliasAsync(aliasId);
        if (pa?.Name is not string name || string.IsNullOrEmpty(name)) return null;
        return System.Net.WebUtility.HtmlEncode(name);
    }

    /// <summary>character_alias_id → キャラ名を HTML エスケープしただけのプレーンテキスト。負数 ID は Pending 経路で ⚠ + 名前を赤太字。</summary>
    public async Task<string?> LookupCharacterAliasHtmlAsync(int aliasId)
    {
        if (aliasId < 0 && _pendingSession is not null
            && _pendingSession.PendingCharacterAliases.TryGetValue(aliasId, out var pending))
        {
            return WrapPendingHtml(System.Net.WebUtility.HtmlEncode(pending.AliasName));
        }
        var ca = await GetCharacterAliasAsync(aliasId);
        if (ca?.Name is not string name || string.IsNullOrEmpty(name)) return null;
        return System.Net.WebUtility.HtmlEncode(name);
    }

    /// <summary>company_alias_id → 屋号名（クレジットでの表記があればそれ）を HTML エスケープしただけのプレーンテキスト。負数 ID は Pending 経路で ⚠ + 名前を赤太字。</summary>
    public async Task<string?> LookupCompanyAliasHtmlAsync(int aliasId)
    {
        if (aliasId < 0 && _pendingSession is not null
            && _pendingSession.PendingCompanyAliases.TryGetValue(aliasId, out var pending))
        {
            return WrapPendingHtml(System.Net.WebUtility.HtmlEncode(pending.AliasName));
        }
        var ca = await GetCompanyAliasAsync(aliasId);
        if (ca is null || string.IsNullOrEmpty(ca.Name)) return null;
        return System.Net.WebUtility.HtmlEncode(ca.CreditDisplayName());
    }

    /// <summary>logo_id → ロゴ親屋号名を HTML エスケープしただけのプレーンテキスト。 CI バージョンラベルは付けず、屋号名のみを返す（テンプレ展開の通常運用に合わせる）。
    /// 負数 logo_id なら Pending 経路で「⚠ + 親屋号名」全体を赤太字で包んで返す（親屋号も Pending の場合は親側の名前を使う）。</summary>
    public async Task<string?> LookupLogoHtmlAsync(int logoId)
    {
        if (logoId < 0 && _pendingSession is not null
            && _pendingSession.PendingLogos.TryGetValue(logoId, out var pending))
        {
            // 親屋号の表示名を Pending または DB から解決。Logo 自体が Pending（=保存待ち）なので
            // 親屋号が確定済み（正の実 ID）であっても、Logo 経路全体としては Pending なので
            // 赤太字でラップする。
            string? parentName;
            if (pending.CompanyAliasId < 0)
            {
                parentName = _pendingSession.PendingCompanyAliases.TryGetValue(pending.CompanyAliasId, out var parentPending)
                    ? parentPending.AliasName
                    : null;
            }
            else
            {
                var parentCa = await GetCompanyAliasAsync(pending.CompanyAliasId);
                parentName = parentCa?.Name;
            }
            string label = !string.IsNullOrEmpty(parentName)
                ? parentName
                : (pending.CiVersionLabel ?? "");
            return WrapPendingHtml(System.Net.WebUtility.HtmlEncode(label));
        }
        var lg = await GetLogoAsync(logoId);
        if (lg is null) return null;
        var ca = await GetCompanyAliasAsync(lg.CompanyAliasId);
        if (ca is null) return null;
        return System.Net.WebUtility.HtmlEncode(ca.CreditDisplayName());
    }

    /// <summary>
    /// 役職コード → 役職表示名を HTML エスケープしただけのプレーンテキスト。
    /// テンプレ DSL の <c>{ROLE_LINK:code=ROLE_CODE}</c> プレースホルダ実装の解決経路として、
    /// <see cref="ILookupCache.LookupRoleHtmlAsync"/> を Catalog 側で実装する版。Catalog の
    /// クレジット編集プレビュー画面ではリンクは出さない方針（プレビューは編集中の見た目確認用途で、
    /// 詳細ページへの遷移は不要）なので、SiteBuilder 側の <c>&lt;a href&gt;</c> ラップ版とは異なり、
    /// HTML エスケープした表示名のみを返す。レンダラ側で <c>&lt;strong&gt;</c> ラップが付与されるので、
    /// プレビュー上では <c>&lt;strong&gt;漫画&lt;/strong&gt;</c> のような太字テキストとして表示される。
    /// 内部的には既存の <c>_roleCache</c>（<see cref="LookupRoleNameJaAsync"/> と共用）を利用し、
    /// 未登録の役職コードに対しては null を返す（レンダラ側で空文字に展開、太字タグも残らない）。
    /// </summary>
    public async Task<string?> LookupRoleHtmlAsync(string roleCode)
    {
        if (string.IsNullOrEmpty(roleCode)) return null;
        if (!_roleCache.TryGetValue(roleCode, out var role))
        {
            role = await _rolesRepo.GetByCodeAsync(roleCode);
            _roleCache[roleCode] = role;
        }
        var nameJa = role?.NameJa;
        if (string.IsNullOrEmpty(nameJa)) return null;
        return System.Net.WebUtility.HtmlEncode(nameJa);
    }

    /// <summary>役職コード + 呼び出し側指定ラベルから「リンクなしのプレーン HTML（=エスケープ済みテキスト）」を返す。 Catalog プレビュー画面はリンクなし表示で十分の方針と整合する。 <paramref name="label"/> が空文字のときは null を返す（呼び出し側の保険）。</summary>
    public Task<string?> LookupRoleHtmlWithLabelAsync(string roleCode, string label)
    {
        if (string.IsNullOrEmpty(label)) return Task.FromResult<string?>(null);
        return Task.FromResult<string?>(System.Net.WebUtility.HtmlEncode(label));
    }

    /// <summary>シリーズ ID + product_kind から先頭 1 件の商品を引き、商品タイトル + 商品詳細ページへの a タグ HTML を返す。 該当なしは null。テンプレ DSL の <c>{PRODUCT:kind=OST_MOVIE}</c> を Catalog プレビューで描画するための実装。 プレビューでもリンクを出して見え方を実サイトと揃える。</summary>
    public async Task<string?> LookupProductHtmlBySeriesAndKindAsync(int seriesId, string productKindCode, string? displayText = null)
    {
        if (seriesId <= 0 || string.IsNullOrEmpty(productKindCode)) return null;
        // EXISTS で discs 側を絞り込む（products × discs の JOIN だと 1 商品が複数ディスクを持つ場合に
        // 重複行が出るため DISTINCT が必要になり、その結果 ORDER BY p.release_date が SELECT 列に
        // 入っていないと ONLY_FULL_GROUP_BY 環境でエラーになる。EXISTS なら products 単体行のままで
        // 重複が出ず、ORDER BY も自由に書ける）。
        const string sql = """
            SELECT p.product_catalog_no AS CatalogNo, p.title AS Title
            FROM products p
            WHERE p.product_kind_code = @kind
              AND p.is_deleted = 0
              AND EXISTS (
                SELECT 1 FROM discs d
                WHERE d.product_catalog_no = p.product_catalog_no
                  AND d.series_id = @seriesId
                  AND d.is_deleted = 0
              )
            ORDER BY p.release_date ASC, p.product_catalog_no ASC
            LIMIT 1;
            """;
        await using var conn = await _factory.CreateOpenedAsync();
        var row = await conn.QuerySingleOrDefaultAsync<(string CatalogNo, string Title)?>(
            new Dapper.CommandDefinition(sql, new { seriesId, kind = productKindCode }));
        if (row is null) return null;
        var (catalogNo, title) = row.Value;
        if (string.IsNullOrEmpty(catalogNo) || string.IsNullOrEmpty(title)) return null;
        var url = $"/products/{System.Uri.EscapeDataString(catalogNo)}/";
        return $"<a href=\"{url}\">{System.Net.WebUtility.HtmlEncode(string.IsNullOrEmpty(displayText) ? title : displayText)}</a>";
    }

    /// <summary>logo_id → (屋号 alias_id, 屋号名, CI バージョンラベル) を分解した形で返す。 <see cref="Drafting.CreditBulkInputEncoder"/> が <c>[屋号#CIバージョン]</c> ないし <c>[屋号#alias_id#CIバージョン]</c> 構文を組み立てるために使用する。 未登録の logo_id（または屋号 alias）が指定された場合は null を返す。</summary>
    public async Task<(int CompanyAliasId, string CompanyAliasName, string CiVersionLabel)?> LookupLogoComponentsAsync(int logoId)
    {
        var lg = await GetLogoAsync(logoId);
        if (lg is null) return null;
        var ca = await GetCompanyAliasAsync(lg.CompanyAliasId);
        if (ca is null) return null;
        return (lg.CompanyAliasId, ca.Name, lg.CiVersionLabel);
    }

    /// <summary>役職コードから <c>name_ja</c> のみを返す。 <see cref="Drafting.CreditBulkInputEncoder"/> が <c>"役職名:"</c> 行を組み立てるために使用する。 未登録 / null コードの場合は null を返す（呼び出し側でフォールバック表記を選ぶ）。</summary>
    public async Task<string?> LookupRoleNameJaAsync(string? roleCode)
    {
        if (string.IsNullOrEmpty(roleCode)) return null;
        if (!_roleCache.TryGetValue(roleCode, out var role))
        {
            role = await _rolesRepo.GetByCodeAsync(roleCode);
            _roleCache[roleCode] = role;
        }
        return role?.NameJa;
    }

    /// <summary>song_recording_id → "recording#{id}  [歌手名] [variant]"。未登録なら null。</summary>
    public async Task<string?> LookupSongRecordingNameAsync(int recordingId)
    {
        var rec = await GetSongRecordingAsync(recordingId);
        if (rec is null) return null;
        string singer = rec.SingerName ?? "(歌手未指定)";
        string variant = string.IsNullOrEmpty(rec.VariantLabel) ? "" : $" [{rec.VariantLabel}]";
        return $"recording#{rec.SongRecordingId}  {singer}{variant}";
    }

    /// <summary>役職コードを名前文字列に解決する。NULL コード（自由記述ロール）は "(自由記述)" を返す。</summary>
    public async Task<string> ResolveRoleNameAsync(string? roleCode)
    {
        if (string.IsNullOrEmpty(roleCode)) return "(自由記述)";
        if (!_roleCache.TryGetValue(roleCode, out var role))
        {
            role = await _rolesRepo.GetByCodeAsync(roleCode);
            _roleCache[roleCode] = role;
        }
        return role is null ? $"{roleCode} (未登録)" : $"{roleCode}  {role.NameJa}";
    }

    /// <summary>エントリ 1 件のプレビュー文字列を組み立てる。EntryKind に応じて参照先を解決し、 「[種別] 名前 (補助情報)」形式の 1 行を返す。 本放送限定エントリ（<see cref="CreditBlockEntry.IsBroadcastOnly"/> = true）には 先頭に 🎬 マークを付けて区別できるようにする。</summary>
    public async Task<string> BuildEntryPreviewAsync(CreditBlockEntry e)
    {
        string body = e.EntryKind switch
        {
            "PERSON"          => await BuildPersonPreviewAsync(e),
            "CHARACTER_VOICE" => await BuildCharacterVoicePreviewAsync(e),
            "COMPANY"         => await BuildCompanyPreviewAsync(e),
            "LOGO"            => await BuildLogoPreviewAsync(e),
            "TEXT"            => $"\"{e.RawText ?? ""}\"",
            "BLANK"           => "（空き）",
            _                 => $"(未対応の EntryKind: {e.EntryKind})"
        };
        // 本放送限定マーク：is_broadcast_only=1 の行は本放送だけで表示される行であることを明示
        string preview = e.IsBroadcastOnly ? $"🎬[本放送] {body}" : body;
        _entryPreviewCache[e.EntryId] = preview;
        return preview;
    }

    /// <summary>直近にプレビュー化したエントリの文字列を同期取得する。 ツリーノード選択時の右ペイン更新で利用。キャッシュ未ヒットなら null。</summary>
    public string? LastPreviewFor(int entryId)
        => _entryPreviewCache.TryGetValue(entryId, out var s) ? s : null;

    // ─────────── 種別別の文字列組み立て ───────────

    private async Task<string> BuildPersonPreviewAsync(CreditBlockEntry e)
    {
        if (e.PersonAliasId is null) return "(person_alias 未指定)";
        // LookupPersonAliasNameAsync 経由で負数 ID なら Pending マップから "⚠ 名前" が返る。
        string main = await LookupPersonAliasNameAsync(e.PersonAliasId.Value)
                      ?? $"alias#{e.PersonAliasId} (未登録)";
        return main + await BuildAffiliationSuffixAsync(e);
    }

    private async Task<string> BuildCharacterVoicePreviewAsync(CreditBlockEntry e)
    {
        // 声優側（負数 ID は Pending 経路で "⚠ 名前"）
        string voiceLabel = "(声優未指定)";
        if (e.PersonAliasId.HasValue)
        {
            voiceLabel = await LookupPersonAliasNameAsync(e.PersonAliasId.Value)
                         ?? $"alias#{e.PersonAliasId}";
        }
        // キャラ側
        string charLabel;
        if (e.CharacterAliasId.HasValue)
        {
            charLabel = await LookupCharacterAliasNameAsync(e.CharacterAliasId.Value)
                        ?? $"char_alias#{e.CharacterAliasId}";
        }
        else if (!string.IsNullOrEmpty(e.RawCharacterText))
        {
            charLabel = $"\"{e.RawCharacterText}\"";
        }
        else
        {
            charLabel = "(キャラ未指定)";
        }
        // 声優側に所属（屋号 alias / 表示テキスト override）が付与されていればそれを後置。
        // DSL 入力 `(ABC / "ABCアナウンサー")` で書いたケースが正しく分解されているかをツリー上で
        // 即時に視認できるよう、両値あれば DSL と同じスラッシュ記法で並べて出す。
        return $"{charLabel} / {voiceLabel}" + await BuildAffiliationSuffixAsync(e);
    }

    /// <summary>
    /// エントリの「所属」表示用サフィクスを返す。先頭に半角スペースを含めた " (…)" 形式、
    /// 未設定なら空文字。表示書式は一括入力 DSL の `(屋号 / "テキスト")` を踏襲し、設定済みの
    /// フィールドだけで段階的に組み立てる：
    /// <list type="bullet">
    ///   <item><description><c>affiliation_company_alias_id</c> のみ → <c> (屋号名)</c></description></item>
    ///   <item><description><c>affiliation_text</c> のみ → <c> ("テキスト")</c>（ForceText 相当、DSL に揃えてクオート）</description></item>
    ///   <item><description>両方 → <c> (屋号名 / "テキスト")</c></description></item>
    /// </list>
    /// これにより TreeView と DSL 入力欄を見比べるだけで「屋号 alias と override テキストが
    /// それぞれ正しく分解されたか」を判定できる（CHARACTER_VOICE / PERSON 共通）。
    /// 負数 ID の屋号 alias は <see cref="LookupCompanyAliasNameAsync"/> 経由で <c>⚠ 名前</c> プレフィクスが付く。
    /// </summary>
    private async Task<string> BuildAffiliationSuffixAsync(CreditBlockEntry e)
    {
        string? aliasName = null;
        if (e.AffiliationCompanyAliasId.HasValue)
        {
            aliasName = await LookupCompanyAliasNameAsync(e.AffiliationCompanyAliasId.Value)
                        ?? $"alias#{e.AffiliationCompanyAliasId}";
        }
        string? text = string.IsNullOrEmpty(e.AffiliationText) ? null : e.AffiliationText;

        if (aliasName is not null && text is not null) return $" ({aliasName} / \"{text}\")";
        if (aliasName is not null) return $" ({aliasName})";
        if (text is not null) return $" (\"{text}\")";
        return "";
    }

    private async Task<string> BuildCompanyPreviewAsync(CreditBlockEntry e)
    {
        if (e.CompanyAliasId is null) return "(company_alias 未指定)";
        return await LookupCompanyAliasNameAsync(e.CompanyAliasId.Value)
               ?? $"alias#{e.CompanyAliasId} (未登録)";
    }

    private async Task<string> BuildLogoPreviewAsync(CreditBlockEntry e)
    {
        if (e.LogoId is null) return "(logo 未指定)";
        // LookupLogoNameAsync 経由で負数 ID は Pending Logo（親屋号も Pending なら ⚠⚠ で二重）。
        return await LookupLogoNameAsync(e.LogoId.Value)
               ?? $"logo#{e.LogoId} (未登録)";
    }

    // ─────────── キャッシュ付き個別解決 ───────────

    private async Task<PersonAlias?> GetPersonAliasAsync(int id)
    {
        if (_personAliasCache.TryGetValue(id, out var v)) return v;
        v = await _personAliasesRepo.GetByIdAsync(id);
        _personAliasCache[id] = v;
        return v;
    }

    private async Task<CompanyAlias?> GetCompanyAliasAsync(int id)
    {
        if (_companyAliasCache.TryGetValue(id, out var v)) return v;
        v = await _companyAliasesRepo.GetByIdAsync(id);
        _companyAliasCache[id] = v;
        return v;
    }

    private async Task<Logo?> GetLogoAsync(int id)
    {
        if (_logoCache.TryGetValue(id, out var v)) return v;
        v = await _logosRepo.GetByIdAsync(id);
        _logoCache[id] = v;
        return v;
    }

    /// <summary>ロゴ ID からロゴエンティティを取得する公開アクセサ。 クレジットプレビューレンダラがロゴエントリの表示時に「紐づく屋号名」を引くために、 ロゴから company_alias_id を取り出す経路として使う（CI ラベルは表示しない方針のため）。 内部キャッシュ <see cref="GetLogoAsync"/> を再利用する。</summary>
    internal Task<Logo?> GetLogoForRenderingAsync(int logoId) => GetLogoAsync(logoId);

    private async Task<CharacterAlias?> GetCharacterAliasAsync(int id)
    {
        if (_characterAliasCache.TryGetValue(id, out var v)) return v;
        v = await _characterAliasesRepo.GetByIdAsync(id);
        _characterAliasCache[id] = v;
        return v;
    }

    private async Task<SongRecording?> GetSongRecordingAsync(int id)
    {
        if (_songRecCache.TryGetValue(id, out var v)) return v;
        v = await _songRecRepo.GetByIdAsync(id);
        _songRecCache[id] = v;
        return v;
    }
}

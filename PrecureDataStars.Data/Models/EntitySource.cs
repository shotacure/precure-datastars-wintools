namespace PrecureDataStars.Data.Models;

/// <summary>
/// entity_sources テーブルに対応するエンティティモデル（PK: source_id）。
/// 人物・企業・キャラクターのプロフィール（読み・誕生日など）の出典 1 件（1 対象 × 1 ページ）。
/// <see cref="PersonId"/>・<see cref="CompanyId"/>・<see cref="CharacterId"/> のどれか 1 つだけを持つ。
/// 出典の種類（<see cref="SourceKind"/>）は Web のページか本（<see cref="EntitySourceKinds"/>）。
/// Web のページは、ページタイトル・見出し・発行者をページの表記を一字一句そのまま持ち、URL と確認日を持つ。
/// 本は、<see cref="PageTitle"/> に書名（表紙の題の形）、<see cref="Publisher"/> に出版社、
/// <see cref="PublishedOn"/> に発行日、<see cref="Pages"/> にページを持つ（URL と確認日は空でよい）。
/// サイトの人物・企業・キャラクターの詳細ページでは、<see cref="Supports"/> の項目に脚注の番号を付け、ページの一番下の脚注に出典を出す。
/// </summary>
public sealed class EntitySource
{
    /// <summary>主キー（AUTO_INCREMENT）。</summary>
    public int SourceId { get; set; }

    /// <summary>対象の人物（企業の出典なら null）。</summary>
    public int? PersonId { get; set; }

    /// <summary>対象の企業（人物・キャラクターの出典なら null）。</summary>
    public int? CompanyId { get; set; }

    /// <summary>対象のキャラクター（人物・企業の出典なら null）。</summary>
    public int? CharacterId { get; set; }

    /// <summary>対象ごとの並び順（小さい順。同じなら source_id 順）。脚注の番号の順になる。</summary>
    public int DisplayOrder { get; set; }

    /// <summary>この出典で裏付ける項目（<see cref="EntitySourceFields"/> の値をカンマでつないだもの。MySQL の SET 型）。空なら本文に番号を付けない。</summary>
    public string Supports { get; set; } = "";

    /// <summary>出典の種類（<see cref="EntitySourceKinds"/> の値。WEB＝Web のページ／BOOK＝本）。</summary>
    public string SourceKind { get; set; } = EntitySourceKinds.Web;

    /// <summary>ページタイトル（ページの &lt;title&gt; を一字一句そのまま）。本なら書名（表紙の題の形）。</summary>
    public string PageTitle { get; set; } = "";

    /// <summary>情報が載っている欄の見出し（ページの表記どおり）。無ければ null。</summary>
    public string? SectionTitle { get; set; }

    /// <summary>本のページ（「34」「34-35」。サイトでは「p.」を前に付けて出す）。Web のページなら null。</summary>
    public string? Pages { get; set; }

    /// <summary>発行者（ページの著作権表記の名前どおり）。本なら出版社。</summary>
    public string Publisher { get; set; } = "";

    /// <summary>本の発行日。Web のページなら null。</summary>
    public DateTime? PublishedOn { get; set; }

    /// <summary>開いたページの URL（見出しへの # 付きでもよい）。Web のページでは必須、本なら null。</summary>
    public string? Url { get; set; }

    /// <summary>そのページで確かめた日。Web のページでは必須、本なら null。</summary>
    public DateTime? CheckedOn { get; set; }

    /// <summary>本の出典か。</summary>
    public bool IsBook => SourceKind == EntitySourceKinds.Book;

    /// <summary>備考（内部用。サイトには出さない）。</summary>
    public string? Notes { get; set; }

    // ── 監査 ──

    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }

    /// <summary><see cref="Supports"/> を項目コードの並びに分ける。</summary>
    public IReadOnlyList<string> SupportCodes()
        => Supports.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>
/// 出典で裏付ける項目（<c>entity_sources.supports</c> の SET の値）。サイトの本文でその項目に脚注の番号を付ける。
/// </summary>
public static class EntitySourceFields
{
    /// <summary>読み（人物・企業）。見出しの下の読みの行。</summary>
    public const string Kana = "KANA";
    /// <summary>誕生日（人物）。</summary>
    public const string Birth = "BIRTH";
    /// <summary>没年（人物）。</summary>
    public const string Death = "DEATH";
    /// <summary>設立（企業）。</summary>
    public const string Founded = "FOUNDED";
    /// <summary>解散（企業）。</summary>
    public const string Dissolved = "DISSOLVED";
    /// <summary>メンバー（企業）。「所属としてクレジットされた方々」の見出し。</summary>
    public const string Members = "MEMBERS";
    /// <summary>学校（キャラクター。プリキュア情報の欄）。</summary>
    public const string School = "SCHOOL";
    /// <summary>学年・組（キャラクター。プリキュア情報の欄）。</summary>
    public const string SchoolClass = "SCHOOL_CLASS";
    /// <summary>家業（キャラクター。プリキュア情報の欄）。</summary>
    public const string FamilyBusiness = "FAMILY_BUSINESS";

    /// <summary>人物の出典で選べる項目（コード, 表示名）。</summary>
    public static readonly IReadOnlyList<(string Code, string Label)> ForPerson = new[]
    {
        (Kana, "読み"), (Birth, "誕生日"), (Death, "没年"),
    };

    /// <summary>企業の出典で選べる項目（コード, 表示名）。</summary>
    public static readonly IReadOnlyList<(string Code, string Label)> ForCompany = new[]
    {
        (Kana, "読み"), (Founded, "設立"), (Dissolved, "解散"), (Members, "メンバー"),
    };

    /// <summary>キャラクターの出典で選べる項目（コード, 表示名）。学校・学年・組・家業はプリキュアの台帳の欄。</summary>
    public static readonly IReadOnlyList<(string Code, string Label)> ForCharacter = new[]
    {
        (Kana, "読み"), (Birth, "誕生日"), (School, "学校"), (SchoolClass, "学年・組"), (FamilyBusiness, "家業"),
    };
}

/// <summary>出典の種類（<c>entity_sources.source_kind</c> の値）。</summary>
public static class EntitySourceKinds
{
    /// <summary>Web のページ（ページタイトル・発行者・URL・確認日）。</summary>
    public const string Web = "WEB";
    /// <summary>本（書名・出版社・発行日・ページ）。</summary>
    public const string Book = "BOOK";
}

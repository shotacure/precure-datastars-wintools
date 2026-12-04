#nullable enable
using System.Drawing;
using System.Windows.Forms;

namespace PrecureDataStars.Catalog.Forms;

/// <summary>
/// クレジット系マスタ管理フォーム。
/// <para>
/// タブ構成（15 タブ）：プリキュア（先頭・新設）／人物／人物名義／企業／企業屋号／
/// ロゴ／キャラクター／キャラクター名義／キャラクター続柄（新設）／家族関係（新設）／
/// 役職／役職テンプレート／エピソード主題歌／シリーズ種別／パート種別。
/// 声優キャスティングは「ノンクレを除いてクレジットされている事実 = キャスティング」という
/// 業務ルールに基づき credit_block_entries に一元化する（専用タブは持たない）。
/// </para>
/// <para>
/// 本ファイルは Designer 部（コントロール宣言と <see cref="InitializeComponent"/> による
/// レイアウト構築）。実ロジックは <c>CreditMastersEditorForm.cs</c> 側の partial で実装する。
/// プリキュア／続柄／家族関係の 3 タブは <c>CreditMastersEditorForm.PrecureTabs.cs</c> に
/// 分離している。
/// </para>
/// </summary>
partial class CreditMastersEditorForm
{
    private System.ComponentModel.IContainer? components = null;

    private TabControl tabControl = null!;

    // 15 タブ構成（先頭にプリキュア、続柄／家族関係を含む。声優キャスティング専用タブは持たない）
    private TabPage tabPrecures = null!;
    private TabPage tabPersons = null!;
    private TabPage tabPersonAliases = null!;
    private TabPage tabCompanies = null!;
    private TabPage tabCompanyAliases = null!;
    private TabPage tabLogos = null!;
    private TabPage tabCharacters = null!;
    private TabPage tabCharacterAliases = null!;
    private TabPage tabCharacterRelationKinds = null!;
    private TabPage tabCharacterFamilyRelations = null!;
    private TabPage tabRoles = null!;
    private TabPage tabRoleOverrides = null!;
    private TabPage tabEpisodeThemeSongs = null!;
    private TabPage tabSeriesKinds = null!;
    private TabPage tabPartTypes = null!;

    // ─────────────── 人物タブ ───────────────
    private DataGridView gridPersons = null!;
    private TextBox txtPFamily = null!;
    private TextBox txtPGiven = null!;
    private TextBox txtPFullName = null!;
    private TextBox txtPFullNameKana = null!;
    private TextBox txtPNameEn = null!;
    private TextBox txtPDisambiguation = null!;
    /// <summary>本名義（persons.primary_alias_id）の選択。先頭は「指定なし」、続けてその人物の名義。</summary>
    private ComboBox cboPPrimaryAlias = null!;
    private TextBox txtPNotes = null!;
    // 外部リンク 12 列。詳細ページ末尾の「外部リンク」セクションでアイコン付きリンクとして表示する。
    // Wikipedia だけは内部値として保持はするがサイト UI からはリンクしない（schema.org sameAs 等の将来用途のメモ）。
    private TextBox txtPOfficialUrl = null!;
    // 所属先（事務所・会社・楽団など）のサイトにある本人のプロフィールページ。本人の公式サイトとは別の欄。
    private TextBox txtPAffiliationUrl = null!;
    // リンク集（lit.link・linktr.ee など）。本人の公式サイトとは別の欄。
    private TextBox txtPLinkCollectionUrl = null!;
    private TextBox txtPXUrl = null!;
    // 2 つ目の X アカウント（言語違いなど）。
    private TextBox txtPXSubUrl = null!;
    private TextBox txtPBlueskyUrl = null!;
    private TextBox txtPInstagramUrl = null!;
    private TextBox txtPYoutubeUrl = null!;
    // ブログ（note・tumblr・アメーバブログなど）。本人の公式サイトとは別の欄。
    private TextBox txtPBlogUrl = null!;
    private TextBox txtPPixivUrl = null!;
    // 作品集のページ（ArtStation・Behance・carrd など）。
    private TextBox txtPPortfolioUrl = null!;
    private TextBox txtPWikipediaUrl = null!;
    // 誕生日入力欄（生年 NUD ＋「不明」チェック・公開可否コンボ・月／日コンボ）。
    private NumericUpDown nudPBirthYear = null!;
    private CheckBox chkPBirthYearUnknown = null!;
    private ComboBox cboPBirthYearVis = null!;
    private ComboBox cboPBirthMonth = null!;
    private ComboBox cboPBirthDay = null!;
    // 没年月日入力欄（没年 NUD ＋「なし」チェック・月／日コンボ）。「なし」は存命・不明。
    private NumericUpDown nudPDeathYear = null!;
    private CheckBox chkPDeathNone = null!;
    private ComboBox cboPDeathMonth = null!;
    private ComboBox cboPDeathDay = null!;
    private Button btnNewPerson = null!;
    private Button btnSavePerson = null!;
    private Button btnDeletePerson = null!;
    private Button btnPersonNotableWorks = null!;
    private Button btnPersonSources = null!;
    private Button btnPersonPositions = null!;

    // ─────────────── 企業タブ ───────────────
    private DataGridView gridCompanies = null!;
    private TextBox txtCName = null!;
    private TextBox txtCNameKana = null!;
    private TextBox txtCNameEn = null!;
    private DateTimePicker dtCFounded = null!;
    private CheckBox chkCFoundedNull = null!;
    private DateTimePicker dtCDissolved = null!;
    private CheckBox chkCDissolvedNull = null!;
    private TextBox txtCNotes = null!;
    // 外部リンク 11 列（人物と同じ並び。所属先の欄は無い）。
    private TextBox txtCOfficialUrl = null!;
    private TextBox txtCLinkCollectionUrl = null!;
    private TextBox txtCXUrl = null!;
    private TextBox txtCXSubUrl = null!;
    private TextBox txtCBlueskyUrl = null!;
    private TextBox txtCInstagramUrl = null!;
    private TextBox txtCYoutubeUrl = null!;
    private TextBox txtCBlogUrl = null!;
    private TextBox txtCPixivUrl = null!;
    private TextBox txtCPortfolioUrl = null!;
    private TextBox txtCWikipediaUrl = null!;
    private Button btnNewCompany = null!;
    private Button btnSaveCompany = null!;
    private Button btnDeleteCompany = null!;
    private Button btnCompanyRelations = null!;
    private Button btnCompanySources = null!;

    // ─────────────── キャラクタータブ ───────────────
    private DataGridView gridCharacters = null!;
    private TextBox txtChName = null!;
    private TextBox txtChNameKana = null!;
    private TextBox txtChNameEn = null!;
    private ComboBox cboChKind = null!;
    private TextBox txtChNotes = null!;
    // 外部リンク 2 列（公式 / Wikipedia）。キャラ運用は SNS を持たない方針なので人物・企業より絞っている。
    private TextBox txtChOfficialUrl = null!;
    private TextBox txtChWikipediaUrl = null!;
    private CheckBox chkChHasOwnPage = null!;
    // 誕生日入力欄（生年 NUD ＋「不明」チェック・公開可否コンボ・月／日コンボ）。
    private NumericUpDown nudChBirthYear = null!;
    private CheckBox chkChBirthYearUnknown = null!;
    private ComboBox cboChBirthYearVis = null!;
    private ComboBox cboChBirthMonth = null!;
    private ComboBox cboChBirthDay = null!;
    private Button btnNewCharacter = null!;
    private Button btnSaveCharacter = null!;
    private Button btnDeleteCharacter = null!;
    private Button btnCharacterSources = null!;

    // ─────────────── 声優キャスティングは専用タブを持たない ───────────────
    // credit_block_entries の CHARACTER_VOICE エントリで一元管理するため、関連 UI 群
    // （cboVcCharacter / gridVoiceCastings / numVcPersonId / lblVcPersonName /
    //  cboVcKind / dtVcFrom / chkVcFromNull / dtVcTo / chkVcToNull / txtVcNotes /
    //  btnNewVoiceCasting / btnSaveVoiceCasting / btnDeleteVoiceCasting / btnPickVcPersonId）
    // も全廃。声優のキャスティング情報は credit_block_entries（CHARACTER_VOICE エントリ）に
    // 統合された。

    // ─────────────── 役職タブ ───────────────
    private DataGridView gridRoles = null!;
    private TextBox txtRoleCode = null!;
    private TextBox txtRoleNameJa = null!;
    private TextBox txtRoleNameEn = null!;
    private ComboBox cboRoleFormatKind = null!;
    private NumericUpDown numRoleDisplayOrder = null!;
    // roles.hide_role_name_in_credit を切り替える CheckBox。
    // チェック時は HTML クレジット階層の左カラム（役職名）が空文字になる。
    // 集計（CreditInvolvementIndex / 役職別ランキング / 企業関与一覧）は role_code ベースで動くので影響なし。
    private CheckBox chkRoleHideRoleNameInCredit = null!;
    private Button btnSaveRole = null!;
    private Button btnDeleteRole = null!;

    // 役職系譜（多対多）編集ダイアログを開くためのボタン。
    // クリックハンドラはコードビハインド (CreditMastersEditorForm.cs) のコンストラクタで購読する。
    private Button btnEditRoleSuccessions = null!;
    private Button btnEditRoleRelations = null!;

    // ─────────────── 役職テンプレートタブ ───────────────
    private ComboBox cboOvSeries = null!;          // 上部の役職フィルタコンボ（フィールド名は転用）
    private DataGridView gridRoleOverrides = null!;
    private ComboBox cboOvRole = null!;
    // 詳細パネルのシリーズ選択コンボ（「（既定 / 全シリーズ）」または特定シリーズ）
    private ComboBox cboOvTemplateSeries = null!;
    private NumericUpDown numOvTemplateEpisodeNo = null!;
    private DateTimePicker dtOvFrom = null!;
    private DateTimePicker dtOvTo = null!;
    private CheckBox chkOvToNull = null!;
    private TextBox txtOvFormatTemplate = null!;
    private TextBox txtOvNotes = null!;
    private Button btnSaveOverride = null!;
    private Button btnDeleteOverride = null!;

    // ─────────────── エピソード主題歌タブ ───────────────
    private ComboBox cboEtsSeries = null!;
    private ComboBox cboEtsEpisode = null!;
    private DataGridView gridEpisodeThemeSongs = null!;
    private ComboBox cboEtsThemeKind = null!;
    private CheckBox chkEtsBroadcastOnly = null!;
    private NumericUpDown numEtsInsertSeq = null!;
    private NumericUpDown numEtsSongRecordingId = null!;
    // その回で流れたサイズ（先頭の「（指定なし）」が NULL）
    private ComboBox cboEtsSize = null!;
    private TextBox txtEtsNotes = null!;
    private Button btnSaveEts = null!;
    private Button btnDeleteEts = null!;
    private Button btnCopyEts = null!;
    private Button btnRangeCopyEts = null!;

    // ─────────────── シリーズ種別タブ ───────────────
    private DataGridView gridSeriesKinds = null!;
    private TextBox txtSkCode = null!;
    private TextBox txtSkNameJa = null!;
    private TextBox txtSkNameEn = null!;
    private ComboBox cboSkAttachTo = null!;
    private Button btnSaveSeriesKind = null!;
    private Button btnDeleteSeriesKind = null!;

    // ─────────────── パート種別タブ ───────────────
    private DataGridView gridPartTypes = null!;
    private TextBox txtPtCode = null!;
    private TextBox txtPtNameJa = null!;
    private TextBox txtPtNameEn = null!;
    private NumericUpDown numPtDisplayOrder = null!;
    private ComboBox cboPtDefaultCreditKind = null!;
    private CheckBox chkPtSingleton = null!;
    private Button btnSavePartType = null!;
    private Button btnDeletePartType = null!;

    // ─────────────── 人物名義タブ ───────────────
    private ComboBox cboPaPerson = null!;            // 人物選択コンボ
    private DataGridView gridPersonAliases = null!;
    private TextBox txtPaName = null!;
    private TextBox txtPaNameKana = null!;
    private TextBox txtPaNameEn = null!;
    private NumericUpDown numPaPredecessor = null!;  // 前任名義 ID（自参照、改名前リンク）
    private NumericUpDown numPaSuccessor = null!;    // 後任名義 ID（自参照、改名後リンク）
    private DateTimePicker dtPaFrom = null!;
    private CheckBox chkPaFromNull = null!;
    private DateTimePicker dtPaTo = null!;
    private CheckBox chkPaToNull = null!;
    private TextBox txtPaNotes = null!;
    // 表示上書きテキスト（ユニット名義などで定形外表示が必要なときに使う）と
    //              ユニットメンバー編集ダイアログ起動ボタン
    private TextBox txtPaDisplayOverride = null!;
    private Button btnPaEditMembers = null!;
    // 共同名義人物リスト（中間表 person_alias_persons の編集 UI）
    private ListBox lstPaJointPersons = null!;
    private NumericUpDown numPaJointPersonId = null!;
    private Button btnAddJointPerson = null!;
    private Button btnRemoveJointPerson = null!;
    private Button btnNewPersonAlias = null!;
    private Button btnSavePersonAlias = null!;
    private Button btnDeletePersonAlias = null!;

    // ─────────────── 企業屋号タブ ───────────────
    private ComboBox cboCaCompany = null!;           // 企業選択コンボ
    private DataGridView gridCompanyAliases = null!;
    private TextBox txtCaName = null!;
    private TextBox txtCaNameKana = null!;
    private TextBox txtCaNameEn = null!;
    private CheckBox chkCaOfficialName = null!;  // 正式名（社名）の名義（商号履歴に出す）
    private NumericUpDown numCaPredecessor = null!;  // 前任屋号 ID（自参照、改名・分社化前リンク）
    private NumericUpDown numCaSuccessor = null!;    // 後任屋号 ID（自参照、改名・分社化後リンク）
    private DateTimePicker dtCaFrom = null!;
    private CheckBox chkCaFromNull = null!;
    private DateTimePicker dtCaTo = null!;
    private CheckBox chkCaToNull = null!;
    private TextBox txtCaNotes = null!;
    private TextBox txtCaDisplayTextOverride = null!;  // クレジットでの表記（会社・ロゴのエントリ。空なら屋号名）
    private Button btnNewCompanyAlias = null!;
    private Button btnSaveCompanyAlias = null!;
    private Button btnDeleteCompanyAlias = null!;

    // ─────────────── ロゴタブ ───────────────
    private ComboBox cboLgCompany = null!;           // 企業選択コンボ（屋号コンボの絞り込み元）
    private ComboBox cboLgCompanyAlias = null!;      // 屋号選択コンボ（企業選択に連動）
    private DataGridView gridLogos = null!;
    private TextBox txtLgCiVersion = null!;          // CI バージョンラベル（必須）
    private DateTimePicker dtLgFrom = null!;
    private CheckBox chkLgFromNull = null!;
    private DateTimePicker dtLgTo = null!;
    private CheckBox chkLgToNull = null!;
    private TextBox txtLgDescription = null!;        // 概要説明（255 文字まで）
    private TextBox txtLgNotes = null!;
    private Button btnNewLogo = null!;
    private Button btnSaveLogo = null!;
    private Button btnDeleteLogo = null!;

    // ─────────────── キャラクター名義タブ ───────────────
    private ComboBox cboCaaCharacter = null!;        // キャラクター選択コンボ
    private DataGridView gridCharacterAliases = null!;
    private TextBox txtCaaName = null!;
    private TextBox txtCaaNameKana = null!;
    private TextBox txtCaaNameEn = null!;
    // character_aliases に valid_from / valid_to 列は無いため、対応する UI 入力欄も持たない。
    private TextBox txtCaaNotes = null!;
    private Button btnNewCharacterAlias = null!;
    private Button btnSaveCharacterAlias = null!;
    private Button btnDeleteCharacterAlias = null!;
    // 名寄せ機能：選択中のキャラ名義を別キャラに付け替え／改名するボタン
    private Button btnReassignCharacterAlias = null!;
    private Button btnRenameCharacterAlias = null!;

    // 名寄せ機能：人物名義タブ（PA）にも同様の付け替え／改名ボタンを追加
    private Button btnReassignPersonAlias = null!;
    private Button btnRenamePersonAlias = null!;

    // 名寄せ機能：企業屋号タブ（CA）にも同様の付け替え／改名ボタンを追加
    private Button btnReassignCompanyAlias = null!;
    private Button btnRenameCompanyAlias = null!;

    // ─────────────── ピッカー呼び出しボタン ───────────────
    // 既存の数値直入力欄の隣に「検索...」ボタンを配置し、押下でピッカーダイアログを開く構成。
    // 数値直入力自体も維持しているので、ID が手元にあるなら直入力でも従来通り操作できる。
    private Button btnPickEtsSongRecordingId = null!;     // エピソード主題歌タブ：song_recording_id
    private Button btnPickPaPredecessor = null!;          // 人物名義タブ：predecessor_alias_id
    private Button btnPickPaSuccessor = null!;            // 人物名義タブ：successor_alias_id
    private Button btnPickPaJointPersonId = null!;        // 人物名義タブ：共同名義 person_id
    private Button btnPickCaPredecessor = null!;          // 企業屋号タブ：predecessor_alias_id
    private Button btnPickCaSuccessor = null!;            // 企業屋号タブ：successor_alias_id

    protected override void Dispose(bool disposing)
    {
        if (disposing && components != null) components.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>
    /// グリッドの共通設定（読み取り専用・行選択モード・列自動幅・監査列非表示の前提）。
    /// </summary>
    private static void ConfigureListGrid(DataGridView grid)
    {
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.ReadOnly = true;
        grid.MultiSelect = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.RowHeadersVisible = false;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
    }

    /// <summary>
    /// ラベル + 入力欄の組を生成して、指定の親パネルに配置するヘルパ。
    /// 入力欄のサイズは呼び出し側で個別に上書き可能。
    /// </summary>
    private static void AddLabeledControl(Panel panel, string labelText, Control input, int x, int y, int labelWidth = 110, int inputWidth = 220)
    {
        var lbl = new Label { Text = labelText, Location = new Point(x, y + 4), Size = new Size(labelWidth, 20) };
        input.Location = new Point(x + labelWidth + 4, y);
        input.Size = new Size(inputWidth, 23);
        panel.Controls.Add(lbl);
        panel.Controls.Add(input);
    }

    /// <summary>
    /// 「日付 + NULL チェック」のコンボを配置するヘルパ。チェック時はピッカーを無効化する想定で
    /// 本体側で値を読み出す（Enabled の連動は呼び出し側で行う）。
    /// </summary>
    private static void AddDateWithNull(Panel panel, string labelText, DateTimePicker picker, CheckBox nullCheck, int x, int y, int labelWidth = 110)
    {
        var lbl = new Label { Text = labelText, Location = new Point(x, y + 4), Size = new Size(labelWidth, 20) };
        picker.Location = new Point(x + labelWidth + 4, y);
        picker.Size = new Size(150, 23);
        picker.Format = DateTimePickerFormat.Custom;
        picker.CustomFormat = "yyyy-MM-dd";
        nullCheck.Text = "未指定";
        nullCheck.Location = new Point(x + labelWidth + 4 + 156, y + 3);
        nullCheck.Size = new Size(70, 23);
        panel.Controls.Add(lbl);
        panel.Controls.Add(picker);
        panel.Controls.Add(nullCheck);
    }

    private void InitializeComponent()
    {
        tabControl = new TabControl();
        // タブ生成。先頭にプリキュア、続柄／家族関係を含む。
        tabPrecures = new TabPage { Text = "プリキュア" };
        tabPersons = new TabPage { Text = "人物" };
        tabPersonAliases = new TabPage { Text = "人物名義" };
        tabCompanies = new TabPage { Text = "企業" };
        tabCompanyAliases = new TabPage { Text = "企業屋号" };
        tabLogos = new TabPage { Text = "ロゴ" };
        tabCharacters = new TabPage { Text = "キャラクター" };
        tabCharacterAliases = new TabPage { Text = "キャラクター名義" };
        tabCharacterRelationKinds = new TabPage { Text = "キャラクター続柄" };
        tabCharacterFamilyRelations = new TabPage { Text = "家族関係" };
        tabRoles = new TabPage { Text = "役職" };
        tabRoleOverrides = new TabPage { Text = "役職テンプレート" };
        tabEpisodeThemeSongs = new TabPage { Text = "エピソード主題歌" };
        tabSeriesKinds = new TabPage { Text = "シリーズ種別" };
        tabPartTypes = new TabPage { Text = "パート種別" };

        // 各タブの内容構築。BuildPrecuresTab / BuildCharacterRelationKindsTab /
        // BuildCharacterFamilyRelationsTab は CreditMastersEditorForm.PrecureTabs.cs（partial）に定義。
        BuildPrecuresTab();
        BuildPersonsTab();
        BuildPersonAliasesTab();
        BuildCompaniesTab();
        BuildCompanyAliasesTab();
        BuildLogosTab();
        BuildCharactersTab();
        BuildCharacterAliasesTab();
        BuildCharacterRelationKindsTab();
        BuildCharacterFamilyRelationsTab();
        BuildRolesTab();
        BuildRoleOverridesTab();
        BuildEpisodeThemeSongsTab();
        BuildSeriesKindsTab();
        BuildPartTypesTab();

        tabControl.Dock = DockStyle.Fill;
        // タブ並び：プリキュアを先頭に置き、その後ろに既存マスタ群（親→名義→新マスタの順）。
        // 「親マスタ → その名義」を隣接させる構成は 踏襲。続柄／家族関係は
        // キャラクター名義の直後に置いて、キャラ系の編集動線をひと続きにする。
        tabControl.TabPages.AddRange(new TabPage[]
        {
            tabPrecures,
            tabPersons, tabPersonAliases,
            tabCompanies, tabCompanyAliases, tabLogos,
            tabCharacters, tabCharacterAliases,
            tabCharacterRelationKinds, tabCharacterFamilyRelations,
            tabRoles, tabRoleOverrides, tabEpisodeThemeSongs,
            tabSeriesKinds, tabPartTypes
        });

        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        // プリキュアタブの内容（変身名義 4 本＋肌色ピッカー＋家族グリッド）が
        // 1100x720 ではキツキツになるため、両方向に広く取る（横は SkinColorPicker 560 +
        // 一覧グリッド + 余白を考慮、縦は家族グリッドの確保を考慮）。
        ClientSize = new Size(1500, 850);
        Controls.Add(tabControl);
        Name = "CreditMastersEditorForm";
        Text = "クレジット系マスタ管理 - Catalog";
        StartPosition = FormStartPosition.CenterScreen;
    }

    // ====================================================================
    // 人物タブ
    // ====================================================================
    /// <summary>
    /// 「誕生日」入力行（生年 NumericUpDown ＋「不明」チェック・公開可否コンボ・
    /// 月／日コンボ）を 1 行に配置する共通ヘルパ。生年は「不明」チェック時は NULL 扱いで
    /// NUD を無効化する（チェック連動）。月／日は先頭項目「(未)」が NULL を表す。
    /// </summary>
    private static void AddBirthdayRow(
        Panel panel, int x, int y,
        out NumericUpDown nudYear, out CheckBox chkUnknown, out ComboBox cboVis,
        out ComboBox cboMonth, out ComboBox cboDay)
    {
        var lbl = new Label { Text = "誕生日", Location = new Point(x, y + 4), Size = new Size(110, 20) };
        nudYear = new NumericUpDown
        {
            Location = new Point(x + 114, y),
            Size = new Size(66, 23),
            Minimum = 1900,
            Maximum = 2155,
            ThousandsSeparator = false,
            Value = 2000,
            Enabled = false
        };
        chkUnknown = new CheckBox
        {
            Text = "不明",
            Checked = true,
            Location = new Point(x + 184, y + 2),
            Size = new Size(56, 22)
        };
        cboVis = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(x + 244, y),
            Size = new Size(94, 23)
        };
        cboVis.Items.AddRange(new object[] { "公開", "非公開" });
        cboVis.SelectedIndex = 0;
        cboMonth = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(x + 346, y),
            Size = new Size(58, 23)
        };
        cboMonth.Items.Add("(未)");
        for (int i = 1; i <= 12; i++) cboMonth.Items.Add(i);
        cboMonth.SelectedIndex = 0;
        var lblM = new Label { Text = "月", Location = new Point(x + 406, y + 4), Size = new Size(18, 20) };
        cboDay = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(x + 428, y),
            Size = new Size(58, 23)
        };
        cboDay.Items.Add("(未)");
        for (int i = 1; i <= 31; i++) cboDay.Items.Add(i);
        cboDay.SelectedIndex = 0;
        var lblD = new Label { Text = "日", Location = new Point(x + 488, y + 4), Size = new Size(18, 20) };

        // 「不明」チェックと生年 NUD の活性を連動させる。
        var nudYearRef = nudYear;
        var chkRef = chkUnknown;
        chkUnknown.CheckedChanged += (_, __) => nudYearRef.Enabled = !chkRef.Checked;

        panel.Controls.AddRange(new Control[]
        {
            lbl, nudYear, chkUnknown, cboVis, cboMonth, lblM, cboDay, lblD
        });
    }

    /// <summary>
    /// 「没年月日」入力行（没年 NumericUpDown ＋「なし」チェック・月／日コンボ）を 1 行に配置する。
    /// 「なし」チェック時は没年を NULL（存命・不明）とし、NUD を無効化する。月／日は先頭項目「(未)」が NULL を表す。
    /// 列の位置は誕生日の行にそろえ、公開可否の欄は持たない（没年月日は分かっていれば出す）。
    /// </summary>
    private static void AddDeathDateRow(
        Panel panel, int x, int y,
        out NumericUpDown nudYear, out CheckBox chkNone,
        out ComboBox cboMonth, out ComboBox cboDay)
    {
        var lbl = new Label { Text = "没年月日", Location = new Point(x, y + 4), Size = new Size(110, 20) };
        nudYear = new NumericUpDown
        {
            Location = new Point(x + 114, y),
            Size = new Size(66, 23),
            Minimum = 1900,
            Maximum = 2155,
            ThousandsSeparator = false,
            Value = 2000,
            Enabled = false
        };
        chkNone = new CheckBox
        {
            Text = "なし",
            Checked = true,
            Location = new Point(x + 184, y + 2),
            Size = new Size(56, 22)
        };
        cboMonth = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(x + 346, y),
            Size = new Size(58, 23)
        };
        cboMonth.Items.Add("(未)");
        for (int i = 1; i <= 12; i++) cboMonth.Items.Add(i);
        cboMonth.SelectedIndex = 0;
        var lblM = new Label { Text = "月", Location = new Point(x + 406, y + 4), Size = new Size(18, 20) };
        cboDay = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(x + 428, y),
            Size = new Size(58, 23)
        };
        cboDay.Items.Add("(未)");
        for (int i = 1; i <= 31; i++) cboDay.Items.Add(i);
        cboDay.SelectedIndex = 0;
        var lblD = new Label { Text = "日", Location = new Point(x + 488, y + 4), Size = new Size(18, 20) };

        // 「なし」チェックと没年 NUD の活性を連動させる。
        var nudYearRef = nudYear;
        var chkRef = chkNone;
        chkNone.CheckedChanged += (_, __) => nudYearRef.Enabled = !chkRef.Checked;

        panel.Controls.AddRange(new Control[]
        {
            lbl, nudYear, chkNone, cboMonth, lblM, cboDay, lblD
        });
    }

    private void BuildPersonsTab()
    {
        tabPersons.Padding = new Padding(8);
        gridPersons = new DataGridView { Dock = DockStyle.Top, Height = 340 };
        ConfigureListGrid(gridPersons);

        // 入力欄が縦に長いので、ウインドウが低くても下の欄まで届くようスクロールできる枠にする。
        var pnl = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18), AutoScroll = true };
        txtPFamily = new TextBox(); txtPGiven = new TextBox();
        txtPFullName = new TextBox(); txtPFullNameKana = new TextBox();
        txtPNameEn = new TextBox(); txtPNotes = new TextBox { Multiline = true };

        AddLabeledControl(pnl, "姓",            txtPFamily,       18,  18);
        AddLabeledControl(pnl, "名",            txtPGiven,        18,  50);
        AddLabeledControl(pnl, "フルネーム",    txtPFullName,     18,  82, inputWidth: 320);
        AddLabeledControl(pnl, "フルネーム(かな)", txtPFullNameKana, 18, 114, inputWidth: 320);
        AddLabeledControl(pnl, "英語表記",      txtPNameEn,       18, 146, inputWidth: 320);

        // 本名義：サイトの見出し・URL・一覧の行表記に使う名義。指定なしなら、いま公開している名義、
        // まだ公開していなければ TV 系のクレジットで最後に使われた名義になる。名前の欄と並べて置く。
        cboPPrimaryAlias = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            DisplayMember = "Label",
            ValueMember = "Id"
        };
        AddLabeledControl(pnl, "本名義", cboPPrimaryAlias, 18, 178, inputWidth: 320);

        AddBirthdayRow(pnl, 18, 210,
            out nudPBirthYear, out chkPBirthYearUnknown, out cboPBirthYearVis,
            out cboPBirthMonth, out cboPBirthDay);

        AddDeathDateRow(pnl, 18, 242,
            out nudPDeathYear, out chkPDeathNone,
            out cboPDeathMonth, out cboPDeathDay);

        var lblNotes = new Label { Text = "備考", Location = new Point(18, 282), Size = new Size(110, 20) };
        txtPNotes.Location = new Point(132, 278);
        txtPNotes.Size = new Size(450, 80);
        pnl.Controls.Add(lblNotes); pnl.Controls.Add(txtPNotes);

        // 外部リンク 12 行。詳細ページ末尾の「外部リンク」セクションでアイコン付きリンクとして、この並びで表示。
        // 公式ページは本人の公式サイト、所属先のページは事務所・会社・楽団などのサイトにある本人のプロフィール。
        // リンク集（lit.link など）・ブログ（note など）・作品集（ArtStation など）は公式ページの欄に入れず、それぞれの欄へ。
        // Wikipedia は内部値として保持するのみで、サイト UI からはリンクしない。
        txtPOfficialUrl = new TextBox(); txtPAffiliationUrl = new TextBox(); txtPLinkCollectionUrl = new TextBox();
        txtPXUrl = new TextBox(); txtPXSubUrl = new TextBox(); txtPBlueskyUrl = new TextBox();
        txtPInstagramUrl = new TextBox(); txtPYoutubeUrl = new TextBox(); txtPBlogUrl = new TextBox();
        txtPPixivUrl = new TextBox(); txtPPortfolioUrl = new TextBox(); txtPWikipediaUrl = new TextBox();
        AddLabeledControl(pnl, "公式ページ URL",  txtPOfficialUrl,       18, 368, inputWidth: 450);
        AddLabeledControl(pnl, "所属先のページ",  txtPAffiliationUrl,    18, 400, inputWidth: 450);
        AddLabeledControl(pnl, "リンク集",        txtPLinkCollectionUrl, 18, 432, inputWidth: 450);
        AddLabeledControl(pnl, "X (Twitter)",     txtPXUrl,              18, 464, inputWidth: 450);
        AddLabeledControl(pnl, "X (2 つ目)",      txtPXSubUrl,           18, 496, inputWidth: 450);
        AddLabeledControl(pnl, "Bluesky",         txtPBlueskyUrl,        18, 528, inputWidth: 450);
        AddLabeledControl(pnl, "Instagram",       txtPInstagramUrl,      18, 560, inputWidth: 450);
        AddLabeledControl(pnl, "YouTube",         txtPYoutubeUrl,        18, 592, inputWidth: 450);
        AddLabeledControl(pnl, "ブログ",          txtPBlogUrl,           18, 624, inputWidth: 450);
        AddLabeledControl(pnl, "pixiv",           txtPPixivUrl,          18, 656, inputWidth: 450);
        AddLabeledControl(pnl, "ポートフォリオ",  txtPPortfolioUrl,      18, 688, inputWidth: 450);
        AddLabeledControl(pnl, "Wikipedia", txtPWikipediaUrl,            18, 720, inputWidth: 450);

        // 同姓同名の別人を見分ける添え書き（例: 声優 / 背景美術）。サイトの URL と見出しに「名前 (添え書き)」で添える。
        txtPDisambiguation = new TextBox();
        AddLabeledControl(pnl, "添え書き",        txtPDisambiguation, 18, 752, inputWidth: 200);

        btnNewPerson = new Button { Text = "新規",       Location = new Point(620,  18), Size = new Size(140, 28) };
        btnSavePerson = new Button { Text = "保存 / 更新", Location = new Point(620,  50), Size = new Size(140, 28) };
        btnDeletePerson = new Button { Text = "選択行を削除", Location = new Point(620,  82), Size = new Size(140, 28) };
        // 代表作（プリキュアを除く）（person_notable_works）の編集ダイアログを開く。
        btnPersonNotableWorks = new Button { Text = "代表作…",   Location = new Point(620, 130), Size = new Size(140, 28) };
        // 役職履歴（person_positions）の編集ダイアログを開く。
        btnPersonPositions = new Button { Text = "役職履歴…", Location = new Point(620, 162), Size = new Size(140, 28) };
        // プロフィールの出典（entity_sources）の編集ダイアログを開く。
        btnPersonSources = new Button { Text = "出典…",     Location = new Point(620, 194), Size = new Size(140, 28) };
        pnl.Controls.AddRange(new Control[] { btnNewPerson, btnSavePerson, btnDeletePerson, btnPersonNotableWorks, btnPersonPositions, btnPersonSources });

        tabPersons.Controls.Add(pnl);
        tabPersons.Controls.Add(gridPersons);
    }

    // ====================================================================
    // 企業タブ
    // ====================================================================
    private void BuildCompaniesTab()
    {
        tabCompanies.Padding = new Padding(8);
        gridCompanies = new DataGridView { Dock = DockStyle.Top, Height = 340 };
        ConfigureListGrid(gridCompanies);

        // 外部リンクの行が下の一覧の高さを越えるので、人物タブと同じくスクロールできるようにする。
        var pnl = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18), AutoScroll = true };
        txtCName = new TextBox(); txtCNameKana = new TextBox(); txtCNameEn = new TextBox();
        dtCFounded = new DateTimePicker(); chkCFoundedNull = new CheckBox();
        dtCDissolved = new DateTimePicker(); chkCDissolvedNull = new CheckBox();
        txtCNotes = new TextBox { Multiline = true };

        AddLabeledControl(pnl, "正式名称",     txtCName,     18,  18, inputWidth: 320);
        AddLabeledControl(pnl, "正式名称(かな)", txtCNameKana, 18,  50, inputWidth: 320);
        AddLabeledControl(pnl, "英語表記",     txtCNameEn,   18,  82, inputWidth: 320);
        AddDateWithNull(pnl,  "設立日",        dtCFounded, chkCFoundedNull,   18, 114);
        AddDateWithNull(pnl,  "解散日",        dtCDissolved, chkCDissolvedNull, 18, 146);

        var lblNotes = new Label { Text = "備考", Location = new Point(18, 182), Size = new Size(110, 20) };
        txtCNotes.Location = new Point(132, 178);
        txtCNotes.Size = new Size(450, 80);
        pnl.Controls.Add(lblNotes); pnl.Controls.Add(txtCNotes);

        // 外部リンク 11 行（人物タブと並びを揃える）。Wikipedia は内部値のみ。
        txtCOfficialUrl = new TextBox(); txtCLinkCollectionUrl = new TextBox(); txtCXUrl = new TextBox();
        txtCXSubUrl = new TextBox(); txtCBlueskyUrl = new TextBox(); txtCInstagramUrl = new TextBox();
        txtCYoutubeUrl = new TextBox(); txtCBlogUrl = new TextBox(); txtCPixivUrl = new TextBox();
        txtCPortfolioUrl = new TextBox(); txtCWikipediaUrl = new TextBox();
        AddLabeledControl(pnl, "公式ページ URL",  txtCOfficialUrl,       18, 268, inputWidth: 450);
        AddLabeledControl(pnl, "リンク集",        txtCLinkCollectionUrl, 18, 300, inputWidth: 450);
        AddLabeledControl(pnl, "X (Twitter)",     txtCXUrl,              18, 332, inputWidth: 450);
        AddLabeledControl(pnl, "X (2 つ目)",      txtCXSubUrl,           18, 364, inputWidth: 450);
        AddLabeledControl(pnl, "Bluesky",         txtCBlueskyUrl,        18, 396, inputWidth: 450);
        AddLabeledControl(pnl, "Instagram",       txtCInstagramUrl,      18, 428, inputWidth: 450);
        AddLabeledControl(pnl, "YouTube",         txtCYoutubeUrl,        18, 460, inputWidth: 450);
        AddLabeledControl(pnl, "ブログ",          txtCBlogUrl,           18, 492, inputWidth: 450);
        AddLabeledControl(pnl, "pixiv",           txtCPixivUrl,          18, 524, inputWidth: 450);
        AddLabeledControl(pnl, "ポートフォリオ",  txtCPortfolioUrl,      18, 556, inputWidth: 450);
        AddLabeledControl(pnl, "Wikipedia", txtCWikipediaUrl,            18, 588, inputWidth: 450);

        btnNewCompany = new Button { Text = "新規",       Location = new Point(620,  18), Size = new Size(140, 28) };
        btnSaveCompany = new Button { Text = "保存 / 更新", Location = new Point(620,  50), Size = new Size(140, 28) };
        btnDeleteCompany = new Button { Text = "選択行を削除", Location = new Point(620,  82), Size = new Size(140, 28) };
        // 選択中の団体の関係（親・子・前身・後継）を編集するダイアログを開く。
        btnCompanyRelations = new Button { Text = "関係…",       Location = new Point(620, 130), Size = new Size(140, 28) };
        // プロフィールの出典（entity_sources）の編集ダイアログを開く。
        btnCompanySources = new Button { Text = "出典…",         Location = new Point(620, 162), Size = new Size(140, 28) };
        pnl.Controls.AddRange(new Control[] { btnNewCompany, btnSaveCompany, btnDeleteCompany, btnCompanyRelations, btnCompanySources });

        tabCompanies.Controls.Add(pnl);
        tabCompanies.Controls.Add(gridCompanies);
    }

    // ====================================================================
    // キャラクタータブ
    // ====================================================================
    private void BuildCharactersTab()
    {
        tabCharacters.Padding = new Padding(8);
        gridCharacters = new DataGridView { Dock = DockStyle.Top, Height = 340 };
        ConfigureListGrid(gridCharacters);

        var pnl = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18) };
        txtChName = new TextBox(); txtChNameKana = new TextBox(); txtChNameEn = new TextBox();
        // 旧コードでは "MAIN/SUPPORT/GUEST/MOB/OTHER" の文字列を Items に直書きしていたが、
        // character_kind がマスタ化されたので、Designer ではハードコードしない
        // （実体は .cs 側 BindCharacterKindCombo() で CharacterKindsRepository.GetAllAsync() の結果を
        //  DataSource にバインドする）。DropDownStyle と表示文字列の調整だけ行う。
        cboChKind = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            DisplayMember = "Display",   // BindCharacterKindCombo() でバインドする項目クラスのプロパティ
            ValueMember = "KindCode",
        };
        txtChNotes = new TextBox { Multiline = true };

        AddLabeledControl(pnl, "名前",     txtChName,     18,  18, inputWidth: 320);
        AddLabeledControl(pnl, "名前(かな)", txtChNameKana, 18,  50, inputWidth: 320);
        AddLabeledControl(pnl, "英語表記", txtChNameEn,   18,  82, inputWidth: 320);
        AddLabeledControl(pnl, "区分",     cboChKind,    18, 114, inputWidth: 160);
        // 個別ページを持つか（characters.has_own_page）。外すとサイトでは作品ごとの「その他のキャラクター」にまとめる。
        chkChHasOwnPage = new CheckBox
        {
            Text = "個別ページを持つ（外すと「その他」にまとめる）",
            Location = new Point(310, 115),
            AutoSize = true,
            Checked = true,
        };
        pnl.Controls.Add(chkChHasOwnPage);

        AddBirthdayRow(pnl, 18, 146,
            out nudChBirthYear, out chkChBirthYearUnknown, out cboChBirthYearVis,
            out cboChBirthMonth, out cboChBirthDay);

        var lblNotes = new Label { Text = "備考", Location = new Point(18, 186), Size = new Size(110, 20) };
        txtChNotes.Location = new Point(132, 182);
        txtChNotes.Size = new Size(450, 80);
        pnl.Controls.Add(lblNotes); pnl.Controls.Add(txtChNotes);

        // 外部リンク 2 行（公式 / Wikipedia）。Wikipedia は内部値のみ。
        txtChOfficialUrl = new TextBox(); txtChWikipediaUrl = new TextBox();
        AddLabeledControl(pnl, "公式ページ URL",  txtChOfficialUrl,  18, 272, inputWidth: 450);
        AddLabeledControl(pnl, "Wikipedia (内部)", txtChWikipediaUrl, 18, 304, inputWidth: 450);

        btnNewCharacter = new Button { Text = "新規",       Location = new Point(620,  18), Size = new Size(140, 28) };
        btnSaveCharacter = new Button { Text = "保存 / 更新", Location = new Point(620,  50), Size = new Size(140, 28) };
        btnDeleteCharacter = new Button { Text = "選択行を削除", Location = new Point(620,  82), Size = new Size(140, 28) };
        // プロフィールの出典（entity_sources）の編集ダイアログを開く。
        btnCharacterSources = new Button { Text = "出典…",       Location = new Point(620, 130), Size = new Size(140, 28) };
        pnl.Controls.AddRange(new Control[] { btnNewCharacter, btnSaveCharacter, btnDeleteCharacter, btnCharacterSources });

        tabCharacters.Controls.Add(pnl);
        tabCharacters.Controls.Add(gridCharacters);
    }


    // ====================================================================
    // 役職タブ
    // ====================================================================
    private void BuildRolesTab()
    {
        tabRoles.Padding = new Padding(8);
        gridRoles = new DataGridView { Dock = DockStyle.Top, Height = 340 };
        ConfigureListGrid(gridRoles);

        var pnl = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18) };
        txtRoleCode = new TextBox(); txtRoleNameJa = new TextBox(); txtRoleNameEn = new TextBox();
        cboRoleFormatKind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        cboRoleFormatKind.Items.AddRange(new object[]
        {
            "NORMAL", "SERIAL", "THEME_SONG", "VOICE_CAST", "COMPANY_ONLY", "LOGO_ONLY", "NOTICE"
        });
        // 書式テンプレは role_templates テーブルへ移管。
        // 役職の書式テンプレは専用の「役職テンプレート」タブで編集する（役職タブには入力欄を置かない）。
        numRoleDisplayOrder = new NumericUpDown { Maximum = 65535 };

        AddLabeledControl(pnl, "コード",       txtRoleCode,           18,  18, inputWidth: 200);
        AddLabeledControl(pnl, "名称(日)",     txtRoleNameJa,         18,  50, inputWidth: 320);
        AddLabeledControl(pnl, "名称(英)",     txtRoleNameEn,         18,  82, inputWidth: 320);
        AddLabeledControl(pnl, "書式区分",     cboRoleFormatKind,     18, 114, inputWidth: 200);
        AddLabeledControl(pnl, "表示順",       numRoleDisplayOrder,   18, 146, inputWidth: 100);

        // HTML クレジット階層で役職名カラムを抑止するフラグ。
        // CheckBox 自体にラベル機能があるので AddLabeledControl は使わず、説明文を Text に置く。
        chkRoleHideRoleNameInCredit = new CheckBox
        {
            Text = "クレジット HTML 描画で役職名カラムを非表示にする（屋号などを親役職末尾に並べる用）",
            Location = new Point(140, 178),
            AutoSize = true
        };
        pnl.Controls.Add(chkRoleHideRoleNameInCredit);

        // 役職は role_code が PK の単一マスタのため、UPSERT 1 ボタンと削除のみ。
        btnSaveRole = new Button { Text = "保存 / 更新", Location = new Point(620,  18), Size = new Size(140, 28) };
        btnDeleteRole = new Button { Text = "選択行を削除", Location = new Point(620,  50), Size = new Size(140, 28) };
        // 役職系譜編集ダイアログ起動ボタン。
        // 役職を選んでから押す前提なので、初期状態は非活性。OnRoleRowSelected で活性化する。
        btnEditRoleSuccessions = new Button { Text = "系譜…", Location = new Point(620, 82), Size = new Size(140, 28), Enabled = false };
        // 役職どうしの関連（段階・並列）の編集ダイアログ起動ボタン。系譜…と同じく役職を選ぶまでは非活性。
        btnEditRoleRelations = new Button { Text = "関連…", Location = new Point(620, 114), Size = new Size(140, 28), Enabled = false };
        pnl.Controls.AddRange(new Control[] { btnSaveRole, btnDeleteRole, btnEditRoleSuccessions, btnEditRoleRelations });

        tabRoles.Controls.Add(pnl);
        tabRoles.Controls.Add(gridRoles);
    }

    // ====================================================================
    // シリーズ書式上書きタブ
    // ====================================================================
    /// <summary>
    /// 「役職テンプレート」タブ（「シリーズ書式上書き」から転換）。
    /// <para>
    /// 上部の役職コンボで役職を選択 → そのテンプレ一覧（既定 + シリーズ別）が中段グリッドに出る。
    /// 下段の詳細パネルで `format_template` を **複数行 TextBox** で編集できる（テンプレは改行を含むため）。
    /// シリーズコンボの「（既定 / 全シリーズ）」を選ぶと series_id=NULL の既定テンプレ、特定シリーズを
    /// 選ぶとそのシリーズ専用テンプレを編集する。
    /// </para>
    /// </summary>
    private void BuildRoleOverridesTab()
    {
        // ─────────────────────────────────────────────────────────────
        // 役職テンプレートタブ
        // ─────────────────────────────────────────────────────────────
        // 構成:
        //   (a) ヘッダ説明文（このタブの使い方を 2 行で説明）
        //   (b) 上部の役職コンボ 1 個（フィルタ兼編集対象、cboOvSeries の役割をここで担う）
        //   (c) 一覧グリッド（同役職のテンプレ全部 = 既定 + 各シリーズ別）
        //   (d) 操作ボタン 3 個（+ 新規追加 / 💾 保存 / 🗑 削除）をグリッドの下に横並びで配置
        //   (e) 詳細編集パネル（シリーズ・書式テンプレ・備考）
        // フィールド名（cboOvSeries, gridRoleOverrides, cboOvRole, cboOvTemplateSeries,
        //   txtOvFormatTemplate, txtOvNotes, btnSaveOverride, btnDeleteOverride, dtOvFrom,
        //   dtOvTo, chkOvToNull）はソース全体での参照箇所が多いため維持している。
        //   dtOvFrom / dtOvTo / chkOvToNull は使わないが、コンパイル維持のため
        //   フィールドだけ生成して画面には追加しない。
        tabRoleOverrides.Padding = new Padding(8);

        // ── (a) ヘッダ説明 ──
        // 上端 8px の Padding 内に、2 行の説明文を出す。色は控えめなグレー、サイズも本文より少し小さめ。
        var lblHelp = new Label
        {
            Text = "役職テンプレートは「（既定 / 全シリーズ）」と「シリーズ別」の 2 段階で持てます。"
                 + "レンダリング時は (役職, シリーズ) → (役職, 既定) の優先順で解決されます。",
            Location = new Point(18, 8),
            Size = new Size(1040, 36),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            ForeColor = Color.DimGray,
            Font = new Font("Yu Gothic UI", 9F),
            AutoSize = false
        };

        // ── (b) 上部の役職コンボ（フィルタ兼編集対象） ──
        // 「役職フィルタ」というラベルだったところを「役職」に統一。
        var lblRole = new Label { Text = "役職", Location = new Point(18, 56), Size = new Size(60, 20) };
        cboOvSeries = new ComboBox  // 旧フィールド名を流用しつつ、実体は役職コンボ
        {
            Location = new Point(82, 52),
            Size = new Size(360, 23),
            DropDownStyle = ComboBoxStyle.DropDownList
        };

        // ── (c) 一覧グリッド ──
        // ヘッダ説明 + 役職コンボの分だけ Y 座標を下げる。
        gridRoleOverrides = new DataGridView
        {
            Location = new Point(18, 86),
            Size = new Size(1040, 200),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        ConfigureListGrid(gridRoleOverrides);

        // ── (d) 操作ボタン 3 個をグリッド直下に横並び ──
        // 「+ 新規追加」「💾 保存」「🗑 削除」を左から並べる。Anchor=Top で上端固定。
        // 操作ボタンはグリッド直下に置く（詳細パネル右上だと画面幅が狭いとき視認しづらいため）。
        var btnNewOverride = new Button
        {
            Text = "+ 新規追加",
            Location = new Point(18, 296),
            Size = new Size(120, 28),
            Anchor = AnchorStyles.Top | AnchorStyles.Left,
            Name = "btnNewOverride"
        };
        btnSaveOverride = new Button
        {
            Text = "💾 保存 / 更新",
            Location = new Point(148, 296),
            Size = new Size(140, 28),
            Anchor = AnchorStyles.Top | AnchorStyles.Left
        };
        btnDeleteOverride = new Button
        {
            Text = "🗑 選択行を削除",
            Location = new Point(298, 296),
            Size = new Size(140, 28),
            Anchor = AnchorStyles.Top | AnchorStyles.Left
        };

        // ── (e) 詳細編集パネル（グリッド + ボタンの下、Y=336 から） ──
        var pnl = new Panel
        {
            Location = new Point(0, 336),
            Size = new Size(1080, 320),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            Padding = new Padding(18)
        };

        cboOvRole = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Visible = false };
        // valid_from / valid_to は使わない。フィールドは他参照箇所の都合で残し、パネル外に置く。
        dtOvFrom = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Visible = false };
        dtOvTo = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Visible = false };
        chkOvToNull = new CheckBox { Text = "未指定", Visible = false };

        // 書式テンプレは改行を含む複数行入力に対応。
        txtOvFormatTemplate = new TextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = new Font("Consolas", 10F),
        };
        txtOvNotes = new TextBox { Multiline = true };

        // シリーズ選択用の専用コンボ。
        // 「（既定 / 全シリーズ）」エントリ + 全シリーズエントリを混在させて選ぶ。
        cboOvTemplateSeries = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };

        // 役職コンボは詳細パネル外（上部の cboOvSeries）に統一しているため、
        // ここではシリーズ・書式テンプレ・備考だけを配置する。役職は上のコンボに従う。
        AddLabeledControl(pnl, "シリーズ", cboOvTemplateSeries, 18, 18, inputWidth: 360);

        // 話数（そのシリーズの中の 1 話だけに効くテンプレにするとき）。0 ならシリーズ全体（または既定）のテンプレ。
        // 同じシリーズの中で、回によって画面の書式（項目の見出しなど）が違うときに使う。
        numOvTemplateEpisodeNo = new NumericUpDown { Minimum = 0, Maximum = 999, Value = 0 };
        AddLabeledControl(pnl, "話数（0=全話）", numOvTemplateEpisodeNo, 520, 18, inputWidth: 80);

        var lblFmt = new Label { Text = "書式テンプレ", Location = new Point(18, 54), Size = new Size(110, 20) };
        txtOvFormatTemplate.Location = new Point(132, 50);
        txtOvFormatTemplate.Size = new Size(900, 160);
        txtOvFormatTemplate.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        pnl.Controls.Add(lblFmt); pnl.Controls.Add(txtOvFormatTemplate);

        var lblNotes = new Label { Text = "備考", Location = new Point(18, 220), Size = new Size(110, 20) };
        txtOvNotes.Location = new Point(132, 216);
        txtOvNotes.Size = new Size(900, 60);
        txtOvNotes.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        pnl.Controls.Add(lblNotes); pnl.Controls.Add(txtOvNotes);

        // cboOvRole は使わないが他コードからの参照維持のためパネル外（不可視）に置く
        pnl.Controls.Add(cboOvRole);

        tabRoleOverrides.Controls.AddRange(new Control[]
        {
            lblHelp,
            lblRole, cboOvSeries,
            gridRoleOverrides,
            btnNewOverride, btnSaveOverride, btnDeleteOverride,
            pnl
        });
    }

    // ====================================================================
    // エピソード主題歌タブ
    // ====================================================================
    private void BuildEpisodeThemeSongsTab()
    {
        tabEpisodeThemeSongs.Padding = new Padding(8);

        var lblSeries = new Label { Text = "シリーズ", Location = new Point(18, 22), Size = new Size(80, 20) };
        cboEtsSeries = new ComboBox
        {
            Location = new Point(102, 18), Size = new Size(280, 23),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        var lblEp = new Label { Text = "エピソード", Location = new Point(400, 22), Size = new Size(80, 20) };
        cboEtsEpisode = new ComboBox
        {
            Location = new Point(484, 18), Size = new Size(360, 23),
            DropDownStyle = ComboBoxStyle.DropDownList
        };

        gridEpisodeThemeSongs = new DataGridView
        {
            Location = new Point(18, 50),
            Size = new Size(1040, 240),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        ConfigureListGrid(gridEpisodeThemeSongs);

        var pnl = new Panel
        {
            Location = new Point(0, 300),
            Size = new Size(1080, 360),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            Padding = new Padding(18)
        };

        cboEtsThemeKind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        cboEtsThemeKind.Items.AddRange(new object[] { "OP", "ED", "INSERT" });
        // 追加：本放送限定フラグのチェックボックス。
        // 既定は OFF（=0、本放送・Blu-ray・配信ともに同じ主題歌を表す既定行）。
        // ON（=1）にすると、同じ episode + theme_kind の既定行と並立する本放送限定の例外行になる。
        chkEtsBroadcastOnly = new CheckBox
        {
            Text = "本放送限定（既定 OFF = 全媒体共通）",
            Checked = false
        };
        numEtsInsertSeq = new NumericUpDown { Maximum = 255 };
        numEtsSongRecordingId = new NumericUpDown { Maximum = 9_999_999 };
        txtEtsNotes = new TextBox { Multiline = true };
        cboEtsSize = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };

        // 編集パネルの先頭に本放送限定チェックを配置（種別より上）。
        // これは PK の一部なので、ユーザーは「どの行（既定 / 本放送限定）を編集しているか」を
        // 最初に意識する流れにする。
        AddLabeledControl(pnl, "本放送フラグ",          chkEtsBroadcastOnly,       18,  18, inputWidth: 280);
        AddLabeledControl(pnl, "種別",                  cboEtsThemeKind,           18,  50, inputWidth: 120);
        AddLabeledControl(pnl, "通番（INSERT のみ）",  numEtsInsertSeq,           18,  82, inputWidth: 80);
        AddLabeledControl(pnl, "song_recording_id",    numEtsSongRecordingId,     18, 114, inputWidth: 110);
        // song_recording_id 右側に「検索...」ボタン
        btnPickEtsSongRecordingId = new Button
        {
            Text = "検索...",
            Location = new Point(252, 113),
            Size = new Size(70, 25)
        };
        pnl.Controls.Add(btnPickEtsSongRecordingId);

        // その回で流れたサイズ（エピソード詳細の主題歌の一覧で曲名の後ろに出す。指定なしならサイズを出さない）
        AddLabeledControl(pnl, "サイズ",                cboEtsSize,                18, 146, inputWidth: 200);

        // 備考欄を上に詰めた。
        // レーベル名はクレジット側の COMPANY エントリで持つ運用に整理（episode_theme_songs は楽曲の事実だけ）。
        var lblNotes = new Label { Text = "備考", Location = new Point(18, 182), Size = new Size(110, 20) };
        txtEtsNotes.Location = new Point(132, 178);
        txtEtsNotes.Size = new Size(450, 80);
        pnl.Controls.Add(lblNotes); pnl.Controls.Add(txtEtsNotes);

        btnSaveEts = new Button { Text = "保存 / 更新", Location = new Point(620,  18), Size = new Size(140, 28) };
        btnDeleteEts = new Button { Text = "選択行を削除", Location = new Point(620,  50), Size = new Size(140, 28) };
        // 追加：他話からのコピーボタン。EpisodeThemeSongCopyDialog を起動する。
        btnCopyEts = new Button { Text = "他話からコピー...", Location = new Point(620, 82), Size = new Size(140, 28) };
        // 範囲コピーボタン。EpisodeThemeSongRangeCopyDialog を起動する。
        // 1 話の主題歌を 2 話〜49 話に一括投入する用途を担う。
        btnRangeCopyEts = new Button { Text = "範囲コピー...", Location = new Point(620, 116), Size = new Size(140, 28) };
        pnl.Controls.AddRange(new Control[] { btnSaveEts, btnDeleteEts, btnCopyEts, btnRangeCopyEts });

        tabEpisodeThemeSongs.Controls.AddRange(new Control[]
        {
            lblSeries, cboEtsSeries, lblEp, cboEtsEpisode, gridEpisodeThemeSongs, pnl
        });
    }

    // ====================================================================
    // シリーズ種別タブ
    // ====================================================================
    private void BuildSeriesKindsTab()
    {
        tabSeriesKinds.Padding = new Padding(8);
        gridSeriesKinds = new DataGridView { Dock = DockStyle.Top, Height = 320 };
        ConfigureListGrid(gridSeriesKinds);

        var pnl = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18) };
        txtSkCode = new TextBox(); txtSkNameJa = new TextBox(); txtSkNameEn = new TextBox();
        cboSkAttachTo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        cboSkAttachTo.Items.AddRange(new object[] { "EPISODE", "SERIES" });

        AddLabeledControl(pnl, "コード",                txtSkCode,     18,  18, inputWidth: 220);
        AddLabeledControl(pnl, "名称(日)",              txtSkNameJa,   18,  50, inputWidth: 320);
        AddLabeledControl(pnl, "名称(英)",              txtSkNameEn,   18,  82, inputWidth: 320);
        AddLabeledControl(pnl, "クレジット紐付け先",    cboSkAttachTo, 18, 114, inputWidth: 160);

        btnSaveSeriesKind = new Button { Text = "保存 / 更新", Location = new Point(620,  18), Size = new Size(140, 28) };
        btnDeleteSeriesKind = new Button { Text = "選択行を削除", Location = new Point(620,  50), Size = new Size(140, 28) };
        pnl.Controls.AddRange(new Control[] { btnSaveSeriesKind, btnDeleteSeriesKind });

        tabSeriesKinds.Controls.Add(pnl);
        tabSeriesKinds.Controls.Add(gridSeriesKinds);
    }

    // ====================================================================
    // パート種別タブ
    // ====================================================================
    private void BuildPartTypesTab()
    {
        tabPartTypes.Padding = new Padding(8);
        gridPartTypes = new DataGridView { Dock = DockStyle.Top, Height = 320 };
        ConfigureListGrid(gridPartTypes);

        var pnl = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18) };
        txtPtCode = new TextBox(); txtPtNameJa = new TextBox(); txtPtNameEn = new TextBox();
        numPtDisplayOrder = new NumericUpDown { Maximum = 255 };
        cboPtDefaultCreditKind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        // 空欄項目で NULL を表現（"" を選択 = default_credit_kind = NULL）
        cboPtDefaultCreditKind.Items.AddRange(new object[] { "", "OP", "ED" });

        AddLabeledControl(pnl, "コード",         txtPtCode,             18,  18, inputWidth: 220);
        AddLabeledControl(pnl, "名称(日)",       txtPtNameJa,           18,  50, inputWidth: 320);
        AddLabeledControl(pnl, "名称(英)",       txtPtNameEn,           18,  82, inputWidth: 320);
        AddLabeledControl(pnl, "表示順",         numPtDisplayOrder,     18, 114, inputWidth: 100);
        AddLabeledControl(pnl, "規定クレジット種別", cboPtDefaultCreditKind, 18, 146, inputWidth: 120);

        // 「1 話 1 回まで」フラグ（part_types.singleton_per_episode）。
        // チェック時=1 話 1 回もの（重複入力を保存時に拒否）、未チェック=複数回出現可。
        chkPtSingleton = new CheckBox { Text = "1話1回まで（同種パートの重複を禁止）", Location = new Point(132, 178), AutoSize = true };
        pnl.Controls.Add(chkPtSingleton);

        btnSavePartType = new Button { Text = "保存 / 更新", Location = new Point(620,  18), Size = new Size(140, 28) };
        btnDeletePartType = new Button { Text = "選択行を削除", Location = new Point(620,  50), Size = new Size(140, 28) };
        pnl.Controls.AddRange(new Control[] { btnSavePartType, btnDeletePartType });

        tabPartTypes.Controls.Add(pnl);
        tabPartTypes.Controls.Add(gridPartTypes);
    }

    // ====================================================================
    // 人物名義タブ
    // ====================================================================
    /// <summary>
    /// 人物名義タブを構築する。上部に人物選択コンボ、中段に選択人物の名義一覧、
    /// 下段の編集パネルで名義の追加・編集・削除と、共同名義人物リスト
    /// （中間表 person_alias_persons）の編集を行う。
    /// 共同名義は通常 1 人だけだが、共同ペンネーム等の稀ケースのために中間表で多対多に対応する。
    /// </summary>
    private void BuildPersonAliasesTab()
    {
        tabPersonAliases.Padding = new Padding(8);

        // 上部：人物選択コンボ
        var lblPerson = new Label { Text = "人物", Location = new Point(18, 22), Size = new Size(60, 20) };
        cboPaPerson = new ComboBox
        {
            Location = new Point(82, 18), Size = new Size(360, 23),
            DropDownStyle = ComboBoxStyle.DropDownList
        };

        // 中段：選択人物に紐づく名義一覧
        gridPersonAliases = new DataGridView
        {
            Location = new Point(18, 50),
            Size = new Size(1040, 250),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        ConfigureListGrid(gridPersonAliases);

        // 下段：編集パネル
        var pnl = new Panel
        {
            Location = new Point(0, 310),
            Size = new Size(1080, 380),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            Padding = new Padding(18)
        };

        txtPaName = new TextBox();
        txtPaNameKana = new TextBox();
        txtPaNameEn = new TextBox();
        numPaPredecessor = new NumericUpDown { Maximum = 9_999_999 };
        numPaSuccessor = new NumericUpDown { Maximum = 9_999_999 };
        dtPaFrom = new DateTimePicker(); chkPaFromNull = new CheckBox();
        dtPaTo = new DateTimePicker(); chkPaToNull = new CheckBox();
        txtPaNotes = new TextBox { Multiline = true };

        AddLabeledControl(pnl, "名義名",        txtPaName,        18,  18, inputWidth: 320);
        AddLabeledControl(pnl, "名義名(かな)",  txtPaNameKana,    18,  50, inputWidth: 320);
        AddLabeledControl(pnl, "英語表記",      txtPaNameEn,      18,  82, inputWidth: 320);
        AddLabeledControl(pnl, "前任名義 ID",   numPaPredecessor, 18, 114, inputWidth: 110);
        // 前任名義 ID の右側に「検索...」ボタン
        btnPickPaPredecessor = new Button
        {
            Text = "検索...",
            Location = new Point(252, 113),
            Size = new Size(70, 25)
        };
        pnl.Controls.Add(btnPickPaPredecessor);

        AddLabeledControl(pnl, "後任名義 ID",   numPaSuccessor,   18, 146, inputWidth: 110);
        // 後任名義 ID の右側に「検索...」ボタン
        btnPickPaSuccessor = new Button
        {
            Text = "検索...",
            Location = new Point(252, 145),
            Size = new Size(70, 25)
        };
        pnl.Controls.Add(btnPickPaSuccessor);

        AddDateWithNull(pnl,  "有効開始日",     dtPaFrom, chkPaFromNull, 18, 178);
        AddDateWithNull(pnl,  "有効終了日",     dtPaTo,   chkPaToNull,   18, 210);

        var lblNotes = new Label { Text = "備考", Location = new Point(18, 246), Size = new Size(110, 20) };
        txtPaNotes.Location = new Point(132, 242);
        txtPaNotes.Size = new Size(450, 60);
        pnl.Controls.Add(lblNotes); pnl.Controls.Add(txtPaNotes);

        // display_text_override 入力欄。
        // ユニット名義などで定形外の長い表示文字列が必要なケース用。空のままなら name が表示に使われる。
        var lblPaOverride = new Label
        {
            Text = "表示上書き",
            Location = new Point(18, 314),
            Size = new Size(110, 20)
        };
        var lblPaOverrideHint = new Label
        {
            Text = "（空のまま=name を使用。例: \"プリキュアシンガーズ+1(五條真由美、池田 彩、…)\"）",
            Location = new Point(132, 336),
            Size = new Size(450, 16),
            ForeColor = Color.DimGray
        };
        txtPaDisplayOverride = new TextBox
        {
            Location = new Point(132, 310),
            Size = new Size(450, 23),
            MaxLength = 1024
        };
        pnl.Controls.AddRange(new Control[] { lblPaOverride, txtPaDisplayOverride, lblPaOverrideHint });

        // ユニットメンバー編集ボタン。
        // PersonAliasMembersEditDialog を開き、当該名義の構成メンバーを管理する。
        btnPaEditMembers = new Button
        {
            Text = "ユニットメンバー編集...",
            Location = new Point(132, 358),
            Size = new Size(180, 25)
        };
        pnl.Controls.Add(btnPaEditMembers);

        // 共同名義人物リスト（中間表）の編集 UI。通常は単独名義なので隅にコンパクトに置く。
        var lblJoint = new Label
        {
            Text = "共同名義人物（通常は選択中の 1 人のみ）",
            Location = new Point(620, 18),
            Size = new Size(280, 20)
        };
        lstPaJointPersons = new ListBox
        {
            Location = new Point(620, 42),
            Size = new Size(280, 100)
        };
        var lblAddJoint = new Label
        {
            Text = "追加 person_id",
            Location = new Point(620, 150),
            Size = new Size(110, 20)
        };
        numPaJointPersonId = new NumericUpDown
        {
            Location = new Point(736, 146),
            Size = new Size(80, 23),
            Maximum = 9_999_999
        };
        // 共同名義 person_id の追加用に「検索...」ボタンを横に追加
        btnPickPaJointPersonId = new Button
        {
            Text = "検索...",
            Location = new Point(820, 145),
            Size = new Size(60, 25)
        };
        btnAddJointPerson = new Button
        {
            Text = "追加",
            Location = new Point(884, 145),
            Size = new Size(40, 25)
        };
        btnRemoveJointPerson = new Button
        {
            Text = "選択を解除",
            Location = new Point(620, 178),
            Size = new Size(110, 25)
        };
        pnl.Controls.AddRange(new Control[]
        {
            lblJoint, lstPaJointPersons,
            lblAddJoint, numPaJointPersonId, btnPickPaJointPersonId, btnAddJointPerson, btnRemoveJointPerson
        });

        // メインボタン列
        btnNewPersonAlias = new Button { Text = "新規",       Location = new Point(620, 220), Size = new Size(140, 28) };
        btnSavePersonAlias = new Button { Text = "保存 / 更新", Location = new Point(620, 252), Size = new Size(140, 28) };
        btnDeletePersonAlias = new Button { Text = "選択行を削除", Location = new Point(620, 284), Size = new Size(140, 28) };
        // 名寄せ機能用の 2 ボタンを追加（既存ボタン群の右側に配置）。
        btnReassignPersonAlias = new Button { Text = "別人物に付け替え...", Location = new Point(770, 220), Size = new Size(180, 28) };
        btnRenamePersonAlias = new Button { Text = "この名義で改名...",     Location = new Point(770, 252), Size = new Size(180, 28) };
        pnl.Controls.AddRange(new Control[] {
            btnNewPersonAlias, btnSavePersonAlias, btnDeletePersonAlias,
            btnReassignPersonAlias, btnRenamePersonAlias
        });

        tabPersonAliases.Controls.AddRange(new Control[]
        {
            lblPerson, cboPaPerson, gridPersonAliases, pnl
        });
    }

    // ====================================================================
    // 企業屋号タブ
    // ====================================================================
    /// <summary>
    /// 企業屋号タブを構築する。屋号は時期によって変わる場合があり、改名・分社化の前後を
    /// predecessor / successor で自参照リンクする。共同名義のような中間表は持たない（屋号は
    /// 単一企業に従属するため）。
    /// </summary>
    private void BuildCompanyAliasesTab()
    {
        tabCompanyAliases.Padding = new Padding(8);

        var lblCompany = new Label { Text = "企業", Location = new Point(18, 22), Size = new Size(60, 20) };
        cboCaCompany = new ComboBox
        {
            Location = new Point(82, 18), Size = new Size(360, 23),
            DropDownStyle = ComboBoxStyle.DropDownList
        };

        gridCompanyAliases = new DataGridView
        {
            Location = new Point(18, 50),
            Size = new Size(1040, 280),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        ConfigureListGrid(gridCompanyAliases);

        var pnl = new Panel
        {
            Location = new Point(0, 340),
            Size = new Size(1080, 350),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            Padding = new Padding(18)
        };

        txtCaName = new TextBox();
        txtCaNameKana = new TextBox();
        txtCaNameEn = new TextBox();
        numCaPredecessor = new NumericUpDown { Maximum = 9_999_999 };
        numCaSuccessor = new NumericUpDown { Maximum = 9_999_999 };
        dtCaFrom = new DateTimePicker(); chkCaFromNull = new CheckBox();
        dtCaTo = new DateTimePicker(); chkCaToNull = new CheckBox();
        txtCaNotes = new TextBox { Multiline = true };
        txtCaDisplayTextOverride = new TextBox();

        AddLabeledControl(pnl, "屋号名",        txtCaName,        18,  18, inputWidth: 320);
        // 正式名（社名）の名義の印。企業詳細の「商号履歴」には印の付いた名義だけを出す。
        chkCaOfficialName = new CheckBox { Text = "正式名（社名）", Location = new Point(460, 19), Size = new Size(130, 22) };
        pnl.Controls.Add(chkCaOfficialName);
        AddLabeledControl(pnl, "屋号名(かな)",  txtCaNameKana,    18,  50, inputWidth: 320);
        AddLabeledControl(pnl, "英語表記",      txtCaNameEn,      18,  82, inputWidth: 320);
        AddLabeledControl(pnl, "前任屋号 ID",   numCaPredecessor, 18, 114, inputWidth: 110);
        // 前任屋号 ID の右側に「検索...」ボタン
        btnPickCaPredecessor = new Button
        {
            Text = "検索...",
            Location = new Point(252, 113),
            Size = new Size(70, 25)
        };
        pnl.Controls.Add(btnPickCaPredecessor);

        AddLabeledControl(pnl, "後任屋号 ID",   numCaSuccessor,   18, 146, inputWidth: 110);
        // 後任屋号 ID の右側に「検索...」ボタン
        btnPickCaSuccessor = new Button
        {
            Text = "検索...",
            Location = new Point(252, 145),
            Size = new Size(70, 25)
        };
        pnl.Controls.Add(btnPickCaSuccessor);

        AddDateWithNull(pnl,  "有効開始日",     dtCaFrom, chkCaFromNull, 18, 178);
        AddDateWithNull(pnl,  "有効終了日",     dtCaTo,   chkCaToNull,   18, 210);

        var lblNotes = new Label { Text = "備考", Location = new Point(18, 246), Size = new Size(110, 20) };
        txtCaNotes.Location = new Point(132, 242);
        txtCaNotes.Size = new Size(450, 60);
        pnl.Controls.Add(lblNotes); pnl.Controls.Add(txtCaNotes);

        // クレジットでの表記。会社・ロゴのエントリで屋号名の代わりに出す（文字の無いロゴの屋号「プリキュア15周年」を「(プリキュア15周年ロゴ)」と出すなど）。
        AddLabeledControl(pnl, "クレジット表記", txtCaDisplayTextOverride, 18, 310, inputWidth: 320);

        btnNewCompanyAlias = new Button { Text = "新規",       Location = new Point(620, 18), Size = new Size(140, 28) };
        btnSaveCompanyAlias = new Button { Text = "保存 / 更新", Location = new Point(620, 50), Size = new Size(140, 28) };
        btnDeleteCompanyAlias = new Button { Text = "選択行を削除", Location = new Point(620, 82), Size = new Size(140, 28) };
        // 名寄せ機能用の 2 ボタンを追加（既存ボタン群の下に配置）。
        btnReassignCompanyAlias = new Button { Text = "別企業に付け替え...", Location = new Point(620, 122), Size = new Size(180, 28) };
        btnRenameCompanyAlias = new Button { Text = "この屋号で改名...",     Location = new Point(620, 154), Size = new Size(180, 28) };
        pnl.Controls.AddRange(new Control[] {
            btnNewCompanyAlias, btnSaveCompanyAlias, btnDeleteCompanyAlias,
            btnReassignCompanyAlias, btnRenameCompanyAlias
        });

        tabCompanyAliases.Controls.AddRange(new Control[]
        {
            lblCompany, cboCaCompany, gridCompanyAliases, pnl
        });
    }

    // ====================================================================
    // ロゴタブ
    // ====================================================================
    /// <summary>
    /// ロゴタブを構築する。企業選択 → 屋号選択（連動）→ ロゴ一覧の 2 段絞り込み。
    /// 1 つの屋号に対して CI バージョンごとに複数のロゴを保持できる
    /// （UNIQUE は (company_alias_id, ci_version_label)）。
    /// </summary>
    private void BuildLogosTab()
    {
        tabLogos.Padding = new Padding(8);

        var lblCompany = new Label { Text = "企業", Location = new Point(18, 22), Size = new Size(60, 20) };
        cboLgCompany = new ComboBox
        {
            Location = new Point(82, 18), Size = new Size(280, 23),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        var lblAlias = new Label { Text = "屋号", Location = new Point(380, 22), Size = new Size(60, 20) };
        cboLgCompanyAlias = new ComboBox
        {
            Location = new Point(444, 18), Size = new Size(360, 23),
            DropDownStyle = ComboBoxStyle.DropDownList
        };

        gridLogos = new DataGridView
        {
            Location = new Point(18, 50),
            Size = new Size(1040, 250),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        ConfigureListGrid(gridLogos);

        var pnl = new Panel
        {
            Location = new Point(0, 310),
            Size = new Size(1080, 380),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            Padding = new Padding(18)
        };

        txtLgCiVersion = new TextBox();
        dtLgFrom = new DateTimePicker(); chkLgFromNull = new CheckBox();
        dtLgTo = new DateTimePicker(); chkLgToNull = new CheckBox();
        txtLgDescription = new TextBox();
        txtLgNotes = new TextBox { Multiline = true };

        AddLabeledControl(pnl, "CI バージョン", txtLgCiVersion,    18,  18, inputWidth: 320);
        AddDateWithNull(pnl,  "有効開始日",     dtLgFrom, chkLgFromNull, 18,  50);
        AddDateWithNull(pnl,  "有効終了日",     dtLgTo,   chkLgToNull,   18,  82);
        AddLabeledControl(pnl, "概要説明",      txtLgDescription, 18, 114, inputWidth: 450);

        var lblNotes = new Label { Text = "備考", Location = new Point(18, 150), Size = new Size(110, 20) };
        txtLgNotes.Location = new Point(132, 146);
        txtLgNotes.Size = new Size(450, 80);
        pnl.Controls.Add(lblNotes); pnl.Controls.Add(txtLgNotes);

        btnNewLogo = new Button { Text = "新規",       Location = new Point(620, 18), Size = new Size(140, 28) };
        btnSaveLogo = new Button { Text = "保存 / 更新", Location = new Point(620, 50), Size = new Size(140, 28) };
        btnDeleteLogo = new Button { Text = "選択行を削除", Location = new Point(620, 82), Size = new Size(140, 28) };
        pnl.Controls.AddRange(new Control[] { btnNewLogo, btnSaveLogo, btnDeleteLogo });

        tabLogos.Controls.AddRange(new Control[]
        {
            lblCompany, cboLgCompany, lblAlias, cboLgCompanyAlias, gridLogos, pnl
        });
    }

    // ====================================================================
    // キャラクター名義タブ
    // ====================================================================
    /// <summary>
    /// キャラクター名義タブを構築する。キャラ選択 → 名義一覧。キャラクター名義には
    /// 前後リンクや共同名義の概念は無い（同一キャラでも話数によって "なぎさ" / "キュアブラック" /
    /// "ブラック" と表記が変わるだけなので、各表記を期間付きで列挙するシンプル構造）。
    /// </summary>
    private void BuildCharacterAliasesTab()
    {
        tabCharacterAliases.Padding = new Padding(8);

        var lblChar = new Label { Text = "キャラクター", Location = new Point(18, 22), Size = new Size(100, 20) };
        cboCaaCharacter = new ComboBox
        {
            Location = new Point(122, 18), Size = new Size(360, 23),
            DropDownStyle = ComboBoxStyle.DropDownList
        };

        gridCharacterAliases = new DataGridView
        {
            Location = new Point(18, 50),
            Size = new Size(1040, 280),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        ConfigureListGrid(gridCharacterAliases);

        var pnl = new Panel
        {
            Location = new Point(0, 340),
            Size = new Size(1080, 350),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            Padding = new Padding(18)
        };

        txtCaaName = new TextBox();
        txtCaaNameKana = new TextBox();
        txtCaaNameEn = new TextBox();
        // 英語表記 (name_en) は Y=82 行に置く。備考は Y=150。
        txtCaaNotes = new TextBox { Multiline = true };

        AddLabeledControl(pnl, "名義名",        txtCaaName,     18,  18, inputWidth: 320);
        AddLabeledControl(pnl, "名義名(かな)",  txtCaaNameKana, 18,  50, inputWidth: 320);
        AddLabeledControl(pnl, "英語表記",      txtCaaNameEn,   18,  82, inputWidth: 320);

        var lblNotes = new Label { Text = "備考", Location = new Point(18, 150), Size = new Size(110, 20) };
        txtCaaNotes.Location = new Point(132, 146);
        txtCaaNotes.Size = new Size(450, 80);
        pnl.Controls.Add(lblNotes); pnl.Controls.Add(txtCaaNotes);

        btnNewCharacterAlias = new Button { Text = "新規",       Location = new Point(620, 18), Size = new Size(140, 28) };
        btnSaveCharacterAlias = new Button { Text = "保存 / 更新", Location = new Point(620, 50), Size = new Size(140, 28) };
        btnDeleteCharacterAlias = new Button { Text = "選択行を削除", Location = new Point(620, 82), Size = new Size(140, 28) };
        // 名寄せ機能用の 2 ボタンを追加。
        btnReassignCharacterAlias = new Button { Text = "別キャラに付け替え...", Location = new Point(620, 122), Size = new Size(180, 28) };
        btnRenameCharacterAlias = new Button { Text = "この名義で改名...",      Location = new Point(620, 154), Size = new Size(180, 28) };
        pnl.Controls.AddRange(new Control[] {
            btnNewCharacterAlias, btnSaveCharacterAlias, btnDeleteCharacterAlias,
            btnReassignCharacterAlias, btnRenameCharacterAlias
        });

        tabCharacterAliases.Controls.AddRange(new Control[]
        {
            lblChar, cboCaaCharacter, gridCharacterAliases, pnl
        });
    }
}
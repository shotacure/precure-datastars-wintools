USE `precure_datastars`;
-- MySQL dump 10.13  Distrib 8.0.43, for Win64 (x86_64)
--
-- Host: localhost    Database: precure_datastars
-- ------------------------------------------------------
-- Server version	8.0.43

/*!40101 SET @OLD_CHARACTER_SET_CLIENT=@@CHARACTER_SET_CLIENT */;
/*!40101 SET @OLD_CHARACTER_SET_RESULTS=@@CHARACTER_SET_RESULTS */;
/*!40101 SET @OLD_COLLATION_CONNECTION=@@COLLATION_CONNECTION */;
/*!50503 SET NAMES utf8 */;
/*!40103 SET @OLD_TIME_ZONE=@@TIME_ZONE */;
/*!40103 SET TIME_ZONE='+00:00' */;
/*!40014 SET @OLD_UNIQUE_CHECKS=@@UNIQUE_CHECKS, UNIQUE_CHECKS=0 */;
/*!40014 SET @OLD_FOREIGN_KEY_CHECKS=@@FOREIGN_KEY_CHECKS, FOREIGN_KEY_CHECKS=0 */;
/*!40101 SET @OLD_SQL_MODE=@@SQL_MODE, SQL_MODE='NO_AUTO_VALUE_ON_ZERO' */;
/*!40111 SET @OLD_SQL_NOTES=@@SQL_NOTES, SQL_NOTES=0 */;

--
-- Table structure for table `episode_parts`
--

DROP TABLE IF EXISTS `episode_parts`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `episode_parts` (
  `episode_id` int NOT NULL,
  `episode_seq` tinyint unsigned NOT NULL,
  `part_type` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `oa_length` smallint unsigned DEFAULT NULL,
  `disc_length` smallint unsigned DEFAULT NULL,
  `vod_length` smallint unsigned DEFAULT NULL,
  `supplement` varchar(255) DEFAULT NULL COMMENT '補足事項。パートの中身の添え書き（提供サイドスーパー・コーナー名など）で、サイトのフォーマットの表に出す',
  `notes` varchar(255) DEFAULT NULL,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  PRIMARY KEY (`episode_id`,`episode_seq`),
  KEY `fk_ep_parts_type` (`part_type`),
  KEY `ix_ep_parts_episode` (`episode_id`),
  CONSTRAINT `fk_ep_parts_episode` FOREIGN KEY (`episode_id`) REFERENCES `episodes` (`episode_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_ep_parts_type` FOREIGN KEY (`part_type`) REFERENCES `part_types` (`part_type`),
  CONSTRAINT `ck_disc_len_nonneg` CHECK (((`disc_length` is null) or (`disc_length` >= 0))),
  CONSTRAINT `ck_ep_seq_pos` CHECK ((`episode_seq` >= 1)),
  CONSTRAINT `ck_oa_len_nonneg` CHECK (((`oa_length` is null) or (`oa_length` >= 0))),
  CONSTRAINT `ck_vod_len_nonneg` CHECK (((`vod_length` is null) or (`vod_length` >= 0)))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `episodes`
--

DROP TABLE IF EXISTS `episodes`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `episodes` (
  `episode_id` int NOT NULL AUTO_INCREMENT,
  `series_id` int NOT NULL,
  `series_ep_no` int NOT NULL,
  `total_ep_no` int DEFAULT NULL,
  `total_oa_no` int DEFAULT NULL,
  `nitiasa_oa_no` int DEFAULT NULL,
  `title_text` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT 'サブタイトル（NULL=未確定。NULL は掲載状態が非公開/未定のときのみ許可）',
  `title_rich_html` text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `title_kana` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `title_char_stats` json DEFAULT NULL,
  `on_air_at` datetime NOT NULL,
  -- 1 話あたりの放送尺（分単位）。NULL 許可。SiteBuilder 側で
  -- 「8:30〜9:00」のような放送枠表示や、将来の番組枠管理（15 分番組混在）に使う。
  `duration_minutes` tinyint unsigned DEFAULT NULL,
  `toei_anim_summary_url` varchar(1024) DEFAULT NULL,
  `toei_anim_lineup_url` varchar(1024) DEFAULT NULL,
  `youtube_trailer_url` varchar(1024) DEFAULT NULL,
  `youtube_special_trailer_url` varchar(1024) DEFAULT NULL,
  `magazine_subtitle_status` enum('PUBLISHED','NOT_DISCLOSED','UNDECIDED','NOT_LISTED') DEFAULT NULL COMMENT 'アニメ雑誌でのサブタイトル掲載状態（NULL=データなし）',
  `notes` text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `is_provisional_credit` tinyint NOT NULL DEFAULT 0 COMMENT '1=この回の credits は正式入力までの仮（ページに出さず、各話の札・メインスタッフにだけ使う）',
  `is_uses_published` tinyint NOT NULL DEFAULT 0 COMMENT '1=この回の使用曲の記録（episode_uses）をサイトに出す。0 の回は、行があっても出さない',
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  `is_deleted` tinyint NOT NULL DEFAULT '0',
  `on_air_date` date GENERATED ALWAYS AS (cast(`on_air_at` as date)) STORED,
  PRIMARY KEY (`episode_id`),
  UNIQUE KEY `uq_series_ep` (`series_id`,`series_ep_no`),
  UNIQUE KEY `total_ep_no_UNIQUE` (`total_ep_no`),
  UNIQUE KEY `total_oa_no_UNIQUE` (`total_oa_no`),
  UNIQUE KEY `nitiasa_oa_no_UNIQUE` (`nitiasa_oa_no`),
  KEY `ix_series_air` (`series_id`,`on_air_at`),
  KEY `ix_air_at` (`on_air_at`),
  KEY `ix_on_air_date` (`on_air_date`),
  KEY `ix_series_on_air_date` (`series_id`,`on_air_date`),
  CONSTRAINT `fk_ep_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `ck_nitiasa_matches` CHECK (((`nitiasa_oa_no` is null) or (`total_oa_no` is null) or (`nitiasa_oa_no` = (`total_oa_no` + 978)))),
  CONSTRAINT `ck_nitiasa_oa_no_pos` CHECK (((`nitiasa_oa_no` is null) or (`nitiasa_oa_no` >= 1))),
  CONSTRAINT `ck_series_ep_no_pos` CHECK ((`series_ep_no` >= 1)),
  CONSTRAINT `ck_total_ep_no_pos` CHECK (((`total_ep_no` is null) or (`total_ep_no` >= 1))),
  CONSTRAINT `ck_total_oa_no_pos` CHECK (((`total_oa_no` is null) or (`total_oa_no` >= 1))),
  CONSTRAINT `ck_ep_title_or_magazine_reason` CHECK (((`title_text` is not null) or (coalesce(`magazine_subtitle_status`,_utf8mb4'') in (_utf8mb4'NOT_DISCLOSED',_utf8mb4'UNDECIDED',_utf8mb4'NOT_LISTED')))),
  CONSTRAINT `episodes_chk_1` CHECK (((`title_char_stats` is null) or json_valid(`title_char_stats`)))
) ENGINE=InnoDB AUTO_INCREMENT=1073 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `magazine_issues`
--
-- アニメ雑誌の号マスタ（各誌横並びの代表値）。誌名は持たず (号の年, 号の月) を複合 PK に、
-- 実際の発売日 1 つを代表値として持つ。ある号がサブタイトルを掲載する対象は
-- 「その号の発売日 〜 次号の発売日の前日」に放送されるエピソード。
-- 次号の発売予定日は先行登録する運用（最新号のカバー範囲を閉じるため）。
--

DROP TABLE IF EXISTS `magazine_issues`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `magazine_issues` (
  `issue_year`   smallint unsigned NOT NULL COMMENT '号の年（「2026年9月号」の 2026）',
  `issue_month`  tinyint unsigned  NOT NULL COMMENT '号の月（「2026年9月号」の 9）',
  `release_date` date              NOT NULL COMMENT '実際の発売日（各誌横並びの代表日）',
  `created_at`   timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`   timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  PRIMARY KEY (`issue_year`,`issue_month`),
  UNIQUE KEY `uq_magazine_issues_release_date` (`release_date`),
  CONSTRAINT `ck_magazine_issue_month` CHECK ((`issue_month` between 1 and 12))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='アニメ雑誌の号マスタ（各誌横並びの代表値）。サブタイトル掲載号の解決に使う';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `credit_kinds`
--
-- クレジット種別マスタ。OP=オープニングクレジット、ED=エンディングクレジット の 2 件をシードする。
-- 表示名 i18n や display_order を持てるようマスタ化されている。
--

DROP TABLE IF EXISTS `credit_kinds`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `credit_kinds` (
  `kind_code`     varchar(16)       NOT NULL,
  `name_ja`       varchar(64)       NOT NULL,
  `name_en`       varchar(64)           NULL,
  `display_order` smallint unsigned NOT NULL DEFAULT 0,
  `notes`         text                  NULL,
  `created_at`    datetime(6)       NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  `updated_at`    datetime(6)       NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
  `created_by`    varchar(64)           NULL,
  `updated_by`    varchar(64)           NULL,
  PRIMARY KEY (`kind_code`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

LOCK TABLES `credit_kinds` WRITE;
INSERT INTO `credit_kinds` (`kind_code`,`name_ja`,`name_en`,`display_order`,`created_by`,`updated_by`) VALUES
  ('OP', 'オープニングクレジット', 'Opening Credits', 10, 'schema_seed', 'schema_seed'),
  ('ED', 'エンディングクレジット', 'Ending Credits', 20, 'schema_seed', 'schema_seed');
UNLOCK TABLES;

--
-- Table structure for table `part_types`
--

DROP TABLE IF EXISTS `part_types`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `part_types` (
  `part_type` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `name_ja` varchar(64) NOT NULL,
  `name_en` varchar(64) DEFAULT NULL,
  `display_order` tinyint unsigned DEFAULT NULL,
  -- 当該パート種別が「規定で OP/ED クレジットを伴う」かを宣言する。
  -- OPENING=OP、ENDING=ED、それ以外=NULL（クレジットを伴わない）。
  -- credits.part_type が NULL のクレジットは、ここの値が credit_kind と一致する
  -- パート（OP=OPENING、ED=ENDING）で流れる、と解釈する。
  `default_credit_kind` varchar(16) DEFAULT NULL,
  -- 当該パート種別が「同一エピソード内に 1 回までしか出現しない」かを宣言する。
  -- 1（既定）=1 話 1 回もの（OP/ED/A・B・C パート・カウキャッチャー・CM1〜4・前後提供・予告など、構造上重複しない）。
  -- 0=同一話に複数回出現してよい（映画予告・各種告知など）。
  -- 重複禁止の強制はアプリ層（エピソード編集の保存バリデーション）が担う。
  `singleton_per_episode` tinyint(1) NOT NULL DEFAULT '1',
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  PRIMARY KEY (`part_type`),
  UNIQUE KEY `uq_part_types_display_order` (`display_order`),
  KEY `ix_part_types_default_credit_kind` (`default_credit_kind`),
  CONSTRAINT `fk_part_types_default_credit_kind`
    FOREIGN KEY (`default_credit_kind`) REFERENCES `credit_kinds` (`kind_code`)
    ON UPDATE CASCADE ON DELETE SET NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

-- part_types の初期データ。エピソード内パート種別 24 種。
-- 監査列（created_at/updated_at/created_by/updated_by）はデフォルト値に任せる。
-- default_credit_kind は OPENING=OP / ENDING=ED 以外は NULL。
-- singleton_per_episode は既定 1（1 話 1 回もの）。映画予告・各種告知・特別予告のみ 0（複数回出現可）。
LOCK TABLES `part_types` WRITE;
INSERT INTO `part_types` (`part_type`,`name_ja`,`name_en`,`display_order`,`default_credit_kind`,`singleton_per_episode`) VALUES
  ('AVANT',              'アバンタイトル',       'avant title',             1, NULL, 1),
  ('OPENING',            'オープニング',         'opening',                 2, 'OP', 1),
  ('SPONSOR_CREDIT_A',   '前提供クレジット',     'sponsor credit (pre)',    3, NULL, 1),
  ('CM1',                'CM①',                  'CM (1)',                  4, NULL, 1),
  ('PART_A',             'Aパート',              'A part',                  5, NULL, 1),
  ('CM2',                'CM②',                  'CM (2)',                  6, NULL, 1),
  ('PART_B',             'Bパート',              'B part',                  7, NULL, 1),
  ('CM3',                'CM③',                  'CM (3)',                  8, NULL, 1),
  ('ENDING',             'エンディング',         'ending',                  9, 'ED', 1),
  ('TRAILER',            '予告',                 'trailer',                10, NULL, 1),
  ('SPONSOR_CREDIT_B',   '後提供クレジット',     'sponsor credit (post)',  11, NULL, 1),
  ('END_CARD',           'エンドカード',         'end card',               12, NULL, 1),
  ('PRESENT_NOTICE',     'プレゼントのお知らせ', 'present notice',         13, NULL, 1),
  ('NEXT_SERIES_TRAILER','新番組予告',           'next series trailor',    14, NULL, 1),
  ('MOVIE_TRAILER',      '映画予告',             'movie trailer',          15, NULL, 0),
  ('BATON',              'バトンタッチ',         'baton pass',             16, NULL, 1),
  ('PART_C',             'Cパート',              'C part',                 17, NULL, 1),
  ('CORNER',             'コーナー',             'corner',                 18, NULL, 1),
  ('TVER_PROMOTION',     'TVer告知',             'TVer promotion',         19, NULL, 1),
  ('NOTICE',             '各種告知',             'notice',                 20, NULL, 0),
  ('CALL_YOUR_NAME',     '名前呼び企画',         'call your name',         21, NULL, 1),
  ('CM4',                'CM④',                  'CM (4)',                 22, NULL, 1),
  ('SPECIAL_TRAILER',    '特別予告',             'special trailer',        23, NULL, 0),
  ('COW_CATCHER',        'カウキャッチャー',     'cow catcher',            24, NULL, 1);
UNLOCK TABLES;

--
-- Table structure for table `series`
--

DROP TABLE IF EXISTS `series`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `series` (
  `series_id` int NOT NULL AUTO_INCREMENT,
  `kind_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `parent_series_id` int DEFAULT NULL,
  `relation_to_parent` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL,
  `seq_in_parent` tinyint unsigned DEFAULT NULL,
  `title` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `title_kana` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `title_short` varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `title_short_kana` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `title_en` varchar(255) DEFAULT NULL,
  `title_short_en` varchar(128) DEFAULT NULL,
  `slug` varchar(128) NOT NULL,
  `start_date` date NOT NULL,
  `start_date_precision` enum('DAY','MONTH','YEAR') NOT NULL DEFAULT 'DAY' COMMENT '開始日の確かさ（DAY=日付まで / MONTH=年月まで、日は仮 / YEAR=年まで、月日は仮）',
  `end_date` date DEFAULT NULL,
  `episodes` smallint unsigned DEFAULT NULL,
  `run_time_seconds` smallint unsigned DEFAULT NULL,
  `toei_anim_official_site_url` varchar(1024) DEFAULT NULL,
  `toei_anim_lineup_url` varchar(1024) DEFAULT NULL,
  `abc_official_site_url` varchar(1024) DEFAULT NULL,
  -- Amazon Prime Video の動画 ASIN（配信ページの ASIN）。SiteBuilder 側で現行アソシエイトタグを付けて
  -- /gp/video/detail/{ASIN}?tag=... を生成する。旧 amazon_prime_distribution_url（フル URL / 短縮リンク）は廃止。
  `amazon_prime_video_asin` varchar(16) DEFAULT NULL,
  -- 本予告の YouTube 動画 URL。シリーズ詳細ページで、登録があるシリーズだけ基本情報の直前に埋め込む。
  -- 列自体はシリーズ共通だが、運用上の登録対象は映画作品を想定している。
  `youtube_trailer_url` varchar(1024) DEFAULT NULL,
  -- 映倫審査番号（例: 27159）。映画のタイトルカードに併記される番号で、クレジットの役職 TITLE の
  -- テンプレ（role_templates）から {FILM_RATING_NO} で参照する。映画以外や未登録は NULL。
  `film_rating_no` varchar(16) DEFAULT NULL COMMENT '映倫審査番号（映画のタイトルカードに併記）',
  -- タイトルカードに CJ マークが付くか。役職 TITLE のテンプレから {CJ_MARK}（付く作品では「CJ」）で参照する。
  `film_cj_mark` tinyint(1) NOT NULL DEFAULT 0 COMMENT 'タイトルカードに CJ マークが付くか',
  `vod_intro` smallint unsigned DEFAULT NULL,
  -- 絵コンテ（STORYBOARD）と演出（EPISODE_DIRECTOR）のクレジットの出し方（サイトのクレジットと Catalog のプレビューで効く）。
  --   SEPARATE           それぞれの役職名で出す（映画など）
  --   MERGE              いつも「演出」にまとめる。同じ人なら「(絵コンテ・)演出 ｜ 名前」、違う人なら
  --                      「演出」の欄に「A (絵コンテ)」「B (演出)」と並べる（TV の無印〜ドキドキ!）
  --   MERGE_SAME_PERSON  同じ人のときだけ「(絵コンテ・)演出 ｜ 名前」にまとめ、違う人ならそれぞれの役職名で出す
  --                      （TV のハピネスチャージ以降）
  `storyboard_display` enum('SEPARATE','MERGE','MERGE_SAME_PERSON','JOIN_SAME_PERSON') NOT NULL DEFAULT 'SEPARATE' COMMENT '絵コンテと演出の出し方（SEPARATE=役職名ごと / MERGE=いつも演出にまとめる / MERGE_SAME_PERSON=同じ顔ぶれのときだけ(絵コンテ・)演出にまとめる / JOIN_SAME_PERSON=同じ顔ぶれのときだけ絵コンテ・演出にまとめる）',
  `is_provisional_credit` tinyint NOT NULL DEFAULT 0 COMMENT '1=この作品の credits は正式入力までの仮（ページに出さず、メインスタッフにだけ使う）',
  `is_uses_published` tinyint NOT NULL DEFAULT 0 COMMENT '1=この作品の使用曲の記録（series_uses）をサイトに出す。0 の作品は、行があっても出さない',
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  `is_deleted` tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`series_id`),
  UNIQUE KEY `uq_series_slug` (`slug`),
  UNIQUE KEY `uq_series_parent_relation_seq` (`parent_series_id`,`relation_to_parent`,`seq_in_parent`),
  KEY `ix_series_kind` (`kind_code`),
  KEY `ix_series_parent` (`parent_series_id`),
  KEY `ix_series_dates` (`start_date`),
  KEY `ix_series_relation_parent` (`relation_to_parent`,`parent_series_id`),
  KEY `ix_series_parent_rel_seq_date` (`parent_series_id`,`relation_to_parent`,`seq_in_parent`,`start_date`),
  CONSTRAINT `fk_series_kind` FOREIGN KEY (`kind_code`) REFERENCES `series_kinds` (`kind_code`),
  CONSTRAINT `fk_series_parent` FOREIGN KEY (`parent_series_id`) REFERENCES `series` (`series_id`) ON DELETE RESTRICT,
  CONSTRAINT `fk_series_relation` FOREIGN KEY (`relation_to_parent`) REFERENCES `series_relation_kinds` (`relation_code`),
  CONSTRAINT `ck_dates_order` CHECK (((`end_date` is null) or (`start_date` <= `end_date`))),
  CONSTRAINT `ck_parent_relation` CHECK ((((`parent_series_id` is null) and (`relation_to_parent` is null) and (`seq_in_parent` is null)) or ((`parent_series_id` is not null) and (`relation_to_parent` is not null)))),
  CONSTRAINT `ck_seq_cofeature` CHECK (((`relation_to_parent` <> _utf8mb4'COFEATURE') or ((`seq_in_parent` is not null) and (`seq_in_parent` >= 1)))),
  CONSTRAINT `ck_seq_segment` CHECK (((`relation_to_parent` <> _utf8mb4'SEGMENT') or ((`seq_in_parent` is not null) and (`seq_in_parent` >= 1)))),
  CONSTRAINT `ck_slug_format` CHECK (regexp_like(`slug`,_utf8mb4'^[a-z0-9-]+$'))
) ENGINE=InnoDB AUTO_INCREMENT=70 DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `series_subtitle_styles`
--

DROP TABLE IF EXISTS `series_subtitle_styles`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
-- シリーズごとのサブタイトルのテロップ画像（エピソード詳細ページ・OGP カード）の組み方。series と 1 対 1。
-- 書体はここには持たず、series_font_usages のサブタイトル・サブタイトルのルビの行（→ fonts.render_font_name）で引く。
-- 行の無いシリーズ・NULL の列は既定値で組む（SiteBuilder の SubtitleTelopProfile）。
CREATE TABLE `series_subtitle_styles` (
  `series_id` int NOT NULL,
  `subtitle_kerning` varchar(16) DEFAULT NULL COMMENT '字間の組み方 PROPORTIONAL / MONO（NULL は PROPORTIONAL）',
  `subtitle_letter_spacing_em` decimal(4,3) DEFAULT NULL COMMENT '親字の字間に足す空き（字の大きさ比、NULL は 0）',
  `subtitle_ruby_letter_spacing_em` decimal(4,3) DEFAULT NULL COMMENT '振り仮名の字間に足す空き（振り仮名の大きさ比、NULL は 0）',
  `subtitle_ruby_size_ratio` decimal(4,3) DEFAULT NULL COMMENT '振り仮名の大きさ（親字比、NULL は 0.300）',
  `subtitle_ruby_raise_ratio` decimal(4,3) DEFAULT NULL COMMENT '振り仮名のベースラインの高さ（親字比、NULL は 1.040）',
  `subtitle_ruby_oblique_deg` decimal(4,1) DEFAULT NULL COMMENT '振り仮名の斜体の角度（度、NULL は 0）',
  `subtitle_line_gap_ratio` decimal(4,3) DEFAULT NULL COMMENT '行と行のあいだの空き（親字比、NULL は既定）',
  `subtitle_line_gap_ratio_3` decimal(4,3) DEFAULT NULL COMMENT '3 行以上のときの行間（親字比、NULL は subtitle_line_gap_ratio と同じ）',
  `subtitle_line_gap_ratio_plain` decimal(4,3) DEFAULT NULL COMMENT '下の行に振り仮名が無いときの行間（親字比、NULL は subtitle_line_gap_ratio＋振り仮名の段）',
  `subtitle_ruby_overhang_ratio` decimal(4,3) DEFAULT NULL COMMENT '振り仮名が隣の字へはみ出せる最大幅（片側・親字比、NULL は振り仮名 1 字分）',
  `subtitle_ruby_line_edge` varchar(16) DEFAULT NULL COMMENT '行の端の振り仮名の扱い ALIGN / OVERHANG（NULL は行頭そろえ・行末はみ出し）',
  `subtitle_ruby_grouping` varchar(16) DEFAULT NULL COMMENT '振り仮名の置き方 MONO / JUKUGO / SPREAD（NULL は MONO）',
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  PRIMARY KEY (`series_id`),
  CONSTRAINT `fk_sss_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='シリーズごとのサブタイトルのテロップ画像の組み方';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `fonts`
--

DROP TABLE IF EXISTS `fonts`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
-- 作品で使われた書体のマスタ。1 行 = 放送で使われた書体 1 つ（書体名＋ウェイト）。書体の情報（フォントのページ・見本・
-- サブタイトルのテロップ画像・免責事項の使用フォント一覧）はすべてここから引く。見本とテロップ画像は render_font_name（手元の書体）で描き、
-- render_family_name・render_weight が放送の書体と違えば代用としてサイトに明記する（改刻版など代用でない描き方は render_note の文を添える）。
-- 手元に無い書体は render_font_name を NULL にする。値は SQL で入れる。
CREATE TABLE `fonts` (
  `font_id`           int           NOT NULL AUTO_INCREMENT,
  `foundry`           varchar(16)   NOT NULL COMMENT '書体の作り手 SHAKEN（写研）/ MORISAWA（モリサワ）/ FONTWORKS（フォントワークス）',
  `family_name`       varchar(64)   NOT NULL COMMENT '書体名（提供元の書き方。「ファン蘭」「UD丸ゴ_ラージ」）',
  `family_group`      varchar(64)   DEFAULT NULL COMMENT '同じページにまとめる書体の名前（写研の「石井中太ゴシック」「石井太ゴシック」を「石井ゴシック」に。NULL なら family_name）',
  `weight`            varchar(16)   DEFAULT NULL COMMENT 'ウェイト（「B」「DB」。ウェイトの無い書体・ウェイトの分からない書体は NULL）',
  `render_font_name`  varchar(64)   DEFAULT NULL COMMENT '見本・テロップ画像を描く手元の書体（Windows の書体名）。NULL なら描かない',
  `render_family_name` varchar(64)   DEFAULT NULL COMMENT '見本を描く書体の名前（NULL なら family_name と同じ）',
  `render_weight`     varchar(16)   DEFAULT NULL COMMENT '描く書体のウェイト。書体名かウェイトが放送の書体と違えば代用としてサイトに明記する',
  `render_note`       varchar(128)  DEFAULT NULL COMMENT '見本に添える注記の述部（主語「組見本は」「書体見本と組見本は」はサイトが付ける。NULL なら、書体名かウェイトが違うときに「代用」の文を自動で出す）',
  `license_kind`      varchar(16)   DEFAULT NULL COMMENT '描く書体のライセンス FONTWORKS_LETS / MORISAWA_FONTS',
  `product_url`       varchar(1024) DEFAULT NULL COMMENT '提供元の製品ページ（モリサワ・フォントワークス）',
  `archive_url`       varchar(1024) DEFAULT NULL COMMENT '写研アーカイブの書体のページ',
  `notes`             text          COMMENT '内部メモ（サイトに出さない）',
  `created_at`        timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`        timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  PRIMARY KEY (`font_id`),
  UNIQUE KEY `uq_fonts_family_weight` (`foundry`, `family_name`, `weight`),
  CONSTRAINT `ck_fonts_foundry` CHECK (`foundry` IN ('SHAKEN', 'MORISAWA', 'FONTWORKS')),
  CONSTRAINT `ck_fonts_license` CHECK (`license_kind` IS NULL OR `license_kind` IN ('FONTWORKS_LETS', 'MORISAWA_FONTS'))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='作品で使われた書体のマスタ';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `series_font_usages`
--

DROP TABLE IF EXISTS `series_font_usages`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
-- 作品のどこにどの書体を使ったか。1 行 = 作品 × 使う場所 × 時期（× 本放送だけの範囲）。字の大きさは画面の高さ 1080 換算の px（仮想ボディ）、
-- クレジットは人名（size_px）と役職名（role_size_px）。サブタイトルのテロップ画像の書体もここのサブタイトルの行から引く。値は SQL で入れる。
CREATE TABLE `series_font_usages` (
  `usage_id`           int               NOT NULL AUTO_INCREMENT,
  `series_id`          int               NOT NULL,
  `usage_kind`         varchar(24)       NOT NULL COMMENT '使う場所 OP_CREDIT / OP_LYRICS / OP_LYRICS_RUBY / SUBTITLE / SUBTITLE_RUBY / ED_CREDIT / ED_LYRICS / ED_LYRICS_RUBY',
  `period_no`          tinyint unsigned  NOT NULL DEFAULT 1 COMMENT '時期（1 = 前期・通期、2 = 後期 …）',
  `variant_no`         tinyint unsigned  NOT NULL DEFAULT 1 COMMENT '色違いの番号（同じ場所・時期で体裁の色だけが違うもの。1 から）',
  `variant_label`      varchar(32)       DEFAULT NULL COMMENT '色違いの呼び名（「ピンク」「水色」など。サイトに出す）',
  `is_broadcast_only`  tinyint(1)        NOT NULL DEFAULT 0 COMMENT '本放送だけの書体なら 1（BD などは通常の書体）',
  `first_episode_no`   smallint unsigned DEFAULT NULL COMMENT '使った最初の話（NULL は時期の全話）',
  `last_episode_no`    smallint unsigned DEFAULT NULL COMMENT '使った最後の話（NULL は時期の全話）',
  `font_id`            int               NOT NULL,
  `is_weight_unknown`  tinyint(1)        NOT NULL DEFAULT 0 COMMENT 'ウェイトが決めきれていなければ 1（サイトに「ウェイト不明」と出す）',
  `modification_note`  varchar(64)       DEFAULT NULL COMMENT '書体に手を加えた旨（「太め加工」など。サイトに出す）',
  `size_px`            decimal(5,1)      DEFAULT NULL COMMENT '字の大きさ（画面の高さ 1080 換算の px、仮想ボディ）。クレジットは人名',
  `oblique_deg`        decimal(3,1)      DEFAULT NULL COMMENT '斜体の角度（度、右に倒す。NULL は 0）',
  `ruby_raise_em`          decimal(4,3)      DEFAULT NULL COMMENT 'ルビのベースラインの、親字のベースラインからの高さ（親字の大きさに対する比）',
  `ruby_letter_spacing_em` decimal(4,3)      DEFAULT NULL COMMENT 'ルビの字と字の間に足す空き（ルビの大きさに対する比）',
  `ruby_grouping`          varchar(8)        DEFAULT NULL COMMENT 'ルビの置き方 MONO / JUKUGO / SPREAD',
  `role_size_px`       decimal(5,1)      DEFAULT NULL COMMENT 'クレジットの役職名の大きさ（同上）',
  `layout`             json              DEFAULT NULL COMMENT 'クレジットの組み方（画面の中の位置・役職名と人名の並び・人名の字取りと行送り・声の出演の組み。{version, screen, role, name, cast}。値は人名の字の大きさに対する比、画面の位置は画面の幅・高さに対する比）',
  `decoration`         json              DEFAULT NULL COMMENT '装飾（字の色・フチ・影・光彩。{version, fill, join, layers:[下から重ねる層]}。値は字の大きさに対する比。NULL はテロップの既定の体裁）',
  `display_note`       varchar(255)      DEFAULT NULL COMMENT 'サイトに添える注記',
  `notes`              text              COMMENT '内部メモ（サイトに出さない）',
  `created_at`         timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`         timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  PRIMARY KEY (`usage_id`),
  KEY `ix_sfu_series` (`series_id`, `usage_kind`, `period_no`),
  KEY `ix_sfu_font` (`font_id`),
  CONSTRAINT `fk_sfu_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_sfu_font`   FOREIGN KEY (`font_id`)   REFERENCES `fonts`  (`font_id`)   ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `ck_sfu_layout` CHECK (`layout` IS NULL OR json_valid(`layout`)),
  CONSTRAINT `ck_sfu_decoration` CHECK (`decoration` IS NULL OR json_valid(`decoration`)),
  CONSTRAINT `ck_sfu_ruby_grouping` CHECK (`ruby_grouping` IS NULL OR `ruby_grouping` IN ('MONO', 'JUKUGO', 'SPREAD')),
  CONSTRAINT `ck_sfu_usage_kind` CHECK (`usage_kind` IN ('OP_CREDIT', 'OP_LYRICS', 'OP_LYRICS_RUBY', 'SUBTITLE', 'SUBTITLE_RUBY', 'ED_CREDIT', 'ED_LYRICS', 'ED_LYRICS_RUBY'))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='作品のどこにどの書体を使ったか';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `series_kinds`
--

DROP TABLE IF EXISTS `series_kinds`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `series_kinds` (
  `kind_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `name_ja` varchar(64) NOT NULL,
  `name_en` varchar(64) DEFAULT NULL,
  -- 当該シリーズ種別のクレジットがシリーズ単位で付くか、
  -- エピソード単位で付くかを宣言する。
  -- TV / SPIN-OFF は EPISODE、MOVIE / MOVIE_SHORT / SPRING は SERIES が既定。
  `credit_attach_to` enum('SERIES','EPISODE') NOT NULL DEFAULT 'EPISODE',
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  PRIMARY KEY (`kind_code`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

-- series_kinds の初期データ。シリーズ種別 6 種。
-- MOVIE = 秋（夏〜秋公開）、SPRING = 春（春休み期）、MOVIE_SHORT = 秋映画の同時上映短編、
-- SPIN-OFF = 本編から派生した別枠作品。
-- credit_attach_to は TV/SPIN-OFF/OTONA/SHORT が EPISODE、映画系 3 種と EVENT が SERIES。
-- EVENT は 3D シアター上映等の特設枠（エピソード概念を持たずシリーズ単位でクレジットを保持）。
LOCK TABLES `series_kinds` WRITE;
INSERT INTO `series_kinds` (`kind_code`,`name_ja`,`name_en`,`credit_attach_to`) VALUES
  ('TV',         'TVシリーズ',   'Regular TV Series', 'EPISODE'),
  ('MOVIE',      '秋映画',       'Movie',             'SERIES'),
  ('MOVIE_SHORT','秋映画(併映)', 'Short Movie',       'SERIES'),
  ('SPRING',     '春映画',       'Spring Movie',      'SERIES'),
  ('SPIN-OFF',   'スピンオフ',   'Spin-off',          'EPISODE'),
  ('EVENT',      'イベント',     '3D Theater',        'SERIES');
UNLOCK TABLES;

--
-- Table structure for table `series_relation_kinds`
--

DROP TABLE IF EXISTS `series_relation_kinds`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `series_relation_kinds` (
  `relation_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `name_ja` varchar(64) NOT NULL,
  `name_en` varchar(64) DEFAULT NULL,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  PRIMARY KEY (`relation_code`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

-- series_relation_kinds の初期データ。シリーズ間関係 4 種。
-- SEQUEL = 続編、MOVIE = 本編に対応する映画、COFEATURE = 同時上映、
-- SEGMENT = 番組内パート（複数シリーズ合体編成時の内部構成要素）。
LOCK TABLES `series_relation_kinds` WRITE;
INSERT INTO `series_relation_kinds` (`relation_code`,`name_ja`,`name_en`) VALUES
  ('SEQUEL',   '続編', 'Sequel to'),
  ('MOVIE',    '映画', 'Movie version of'),
  ('COFEATURE','併映', 'Co-feature'),
  ('SEGMENT',  'パート','Segment of Program');
UNLOCK TABLES;

-- ===========================================================================
-- 音楽・映像カタログ系テーブル群
--   products        ... 販売単位としての商品（価格・発売日・レーベル等）
--   discs           ... 物理ディスク（CD/BD/DVD/DL。品番が主キー）
--   tracks          ... ディスク上の物理トラック（chapter も含む）
--   songs           ... 歌マスタ（作品としての 1 曲）
--   song_recordings ... 歌の録音バージョン（歌唱者違い・カラオケ・サイズ違い等）
--   bgm_cues        ... 劇伴マスタ（シリーズ × M 番号で 1 意）
--   bgm_recordings  ... 劇伴の録音バージョン（短縮版・再録等）
--
--   付随マスタ:
--   product_kinds / disc_kinds / track_content_kinds
--   song_music_classes / song_arrange_classes / song_size_variants
-- ===========================================================================

--
-- Table structure for table `product_kinds`
-- 商品種別マスタ（シングル・アルバム・サントラ・ドラマCD 等）
--

DROP TABLE IF EXISTS `product_kinds`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `product_kinds` (
  `kind_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `name_ja` varchar(64) NOT NULL,
  `name_en` varchar(64) DEFAULT NULL,
  `display_order` tinyint unsigned DEFAULT NULL,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  PRIMARY KEY (`kind_code`),
  UNIQUE KEY `uq_product_kinds_display_order` (`display_order`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `product_kinds`
--
LOCK TABLES `product_kinds` WRITE;
INSERT INTO `product_kinds` (`kind_code`,`name_ja`,`name_en`,`display_order`) VALUES
  ('DRAMA',             'ドラマ',                        'Drama CD',                    1),
  ('CHARA_ALBUM',       'キャラクターアルバム',          'Character Album',             2),
  ('CHARA_SINGLE',      'キャラクターシングル',          'Character Single',            3),
  ('LIVE_ALBUM',        'ライブアルバム',                'Live Album',                  4),
  ('LIVE_NOVELTY',      'ライブ特典スペシャルCD',        'Live Novelty CD',             5),
  ('THEME_SINGLE',      '主題歌シングル',                'Theme Song Single',           6),
  ('THEME_SINGLE_LATE', '後期主題歌シングル',            'Late Theme Song Single',      7),
  ('OST',               'オリジナル・サウンドトラック',  'Original Soundtrack',         8),
  ('OST_MOVIE',         '映画オリジナル・サウンドトラック','Movie Original Soundtrack', 9),
  ('RADIO',             'ラジオ',                        'Radio',                      10),
  ('TIE_UP',            'タイアップアーティスト',        'Tie-up Artist',              11),
  ('VOCAL_ALBUM',       'ボーカルアルバム',              'Vocal Album',                12),
  ('VOCAL_BEST',        'ボーカルベスト',                'Vocal Best',                 13),
  ('OTHER',             'その他',                        'Other',                      99);
UNLOCK TABLES;

--
-- Table structure for table `disc_kinds`
-- ディスク種別マスタ（物理形状ではなく「本編・特典・ボーナス」などの用途種別）
--

DROP TABLE IF EXISTS `disc_kinds`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `disc_kinds` (
  `kind_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `name_ja` varchar(64) NOT NULL,
  `name_en` varchar(64) DEFAULT NULL,
  `display_order` tinyint unsigned DEFAULT NULL,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  PRIMARY KEY (`kind_code`),
  UNIQUE KEY `uq_disc_kinds_display_order` (`display_order`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

-- disc_kinds は初期データを持たない。
-- ディスクの用途区分（本編・特典等）は運用時に Catalog GUI の「マスタ管理」タブから
-- プロジェクトの運用実態に合わせて登録する設計。

--
-- Table structure for table `track_content_kinds`
-- トラック内容種別マスタ（歌・劇伴・ドラマ・ラジオ 等）
--

DROP TABLE IF EXISTS `track_content_kinds`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `track_content_kinds` (
  `kind_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `name_ja` varchar(64) NOT NULL,
  `name_en` varchar(64) DEFAULT NULL,
  `display_order` tinyint unsigned DEFAULT NULL,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  PRIMARY KEY (`kind_code`),
  UNIQUE KEY `uq_track_content_kinds_display_order` (`display_order`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

LOCK TABLES `track_content_kinds` WRITE;
INSERT INTO `track_content_kinds` (`kind_code`,`name_ja`,`name_en`,`display_order`) VALUES
  ('SONG','歌','Song',1),
  ('BGM','劇伴','BGM',2),
  ('DRAMA','ドラマ','Drama',3),
  ('RADIO','ラジオ','Radio',4),
  ('LIVE','ライブ','Live',5),
  ('TIE_UP','タイアップ','Tie-up',6),
  ('OTHER','その他','Other',99);
UNLOCK TABLES;

--
-- Table structure for table `song_music_classes`
-- 曲の音楽種別マスタ（OP/ED/挿入歌/キャラソン 等）
--

DROP TABLE IF EXISTS `song_music_classes`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `song_music_classes` (
  `class_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `name_ja` varchar(64) NOT NULL,
  `name_en` varchar(64) DEFAULT NULL,
  `display_order` tinyint unsigned DEFAULT NULL,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  PRIMARY KEY (`class_code`),
  UNIQUE KEY `uq_song_music_classes_display_order` (`display_order`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

LOCK TABLES `song_music_classes` WRITE;
-- 映画主題歌は OP / ED / 挿入歌の 3 種類で持つ（『映画 OP か ED か挿入歌か』を
-- 判別できるようにするため。総称コードは持たない）。
-- display_order は UNIQUE 制約を満たす連番で付番する。
INSERT INTO `song_music_classes` (`class_code`,`name_ja`,`name_en`,`display_order`) VALUES
  ('OP','オープニング主題歌','Opening Theme',1),
  ('ED','エンディング主題歌','Ending Theme',2),
  ('INSERT','挿入歌','Insert Song',3),
  ('CHARA','キャラクターソング','Character Song',4),
  ('IMAGE','イメージソング','Image Song',5),
  ('MOVIE_OP','映画オープニング主題歌','Movie Opening Theme',6),
  ('MOVIE_ED','映画エンディング主題歌','Movie Ending Theme',7),
  ('MOVIE_INSERT','映画挿入歌','Movie Insert Song',8),
  ('OTHER','その他','Other',99);
UNLOCK TABLES;

--
-- Table structure for table `song_size_variants`
-- 曲のサイズ種別マスタ（TVサイズ・フル・ショート 等）
--

DROP TABLE IF EXISTS `song_size_variants`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `song_size_variants` (
  `variant_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `name_ja` varchar(64) NOT NULL,
  `name_en` varchar(64) DEFAULT NULL,
  `display_order` tinyint unsigned DEFAULT NULL,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  PRIMARY KEY (`variant_code`),
  UNIQUE KEY `uq_song_size_variants_display_order` (`display_order`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

LOCK TABLES `song_size_variants` WRITE;
INSERT INTO `song_size_variants` (`variant_code`,`name_ja`,`name_en`,`display_order`) VALUES
  ('FULL',         'フルサイズ',         'Full Size',          1),
  ('TV',           'TVサイズ',           'TV Size',            2),
  -- NEXT は次回予告サイズ（OP の短いインスト版）。tracks.content_kind='NEXT' の必須セットの一部。
  ('NEXT',         '次回予告',           'Next Preview',       3),
  ('MOVIE',        '映画サイズ',         'Movie Size',         4),
  ('SHORT',        'Short version',      'Short version',      5),
  ('TV_V1',        'TVサイズ歌詞1番',    'TV Size (V1)',       6),
  ('TV_V2',        'TVサイズ歌詞2番',    'TV Size (V2)',       7),
  ('TV_TYPE_I',    'TVサイズ Type.I',    'TV Size Type.I',     8),
  ('TV_TYPE_II',   'TVサイズ Type.II',   'TV Size Type.II',    9),
  ('TV_TYPE_III',  'TVサイズ Type.III',  'TV Size Type.III',  10),
  ('TV_TYPE_IV',   'TVサイズ Type.IV',   'TV Size Type.IV',   11),
  ('TV_TYPE_V',    'TVサイズ Type.V',    'TV Size Type.V',    12),
  ('MOV_1',        '第1楽章',            'Movement 1',        13),
  ('MOV_3',        '第3楽章',            'Movement 3',        14),
  ('LIVE_EDIT',    'LIVE Edit Ver.',     'Live Edit Version', 90),
  ('OTHER',        'その他',             'Other',             99);
UNLOCK TABLES;

--
-- Table structure for table `song_part_variants`
-- 曲のパート種別マスタ（ボーカル/カラオケ/ガイドメロディ等のバリエーション）
-- 旧データの tracks.song_type に相当する軸。size_variants とは直交し、
-- 1 トラックは (song_recording_id, size_variant_code, part_variant_code) で一意に特定される。
--

DROP TABLE IF EXISTS `song_part_variants`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `song_part_variants` (
  `variant_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `name_ja` varchar(64) NOT NULL,
  `name_en` varchar(64) DEFAULT NULL,
  `display_order` tinyint unsigned DEFAULT NULL,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  PRIMARY KEY (`variant_code`),
  UNIQUE KEY `uq_song_part_variants_display_order` (`display_order`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

LOCK TABLES `song_part_variants` WRITE;
INSERT INTO `song_part_variants` (`variant_code`,`name_ja`,`name_en`,`display_order`) VALUES
  ('VOCAL',          '歌入り',                                     'Vocal',                            1),
  ('INST',           'オリジナル・カラオケ',                       'Instrumental',                     2),
  ('INST_STR',       'ストリングス入りオリジナル・メロディ・カラオケ','Inst+Strings',                   3),
  ('INST_GUIDE',     'オリジナル・メロディ・カラオケ',             'Inst+Guide Melody',                4),
  ('INST_CHO',       'コーラス入りオリジナル・カラオケ',           'Inst+Chorus',                      5),
  ('INST_CHO_GUIDE', 'コーラス入りオリジナル・メロディ・カラオケ', 'Inst+Chorus+Guide',                6),
  ('INST_PART_VO',   'パート歌入りオリジナル・カラオケ',           'Inst+Partial Vocal',               7),
  ('OTHER',          'その他',                                     'Other',                           99);
UNLOCK TABLES;

--
-- Table structure for table `products`
-- 商品テーブル：価格・発売日・販売元などの「販売単位」メタ情報を管理する。
-- 主キーは「代表品番」(product_catalog_no)。1枚物は唯一のディスクの catalog_no、
-- 複数枚組は 1 枚目のディスクの catalog_no を採用する。
-- シリーズ所属 (series_id) は discs 側の属性として持つ。
--

--
-- Table structure for table `product_companies`
-- 商品（products）の発売元（label）／販売元（distributor）として紐付ける、
-- クレジット非依存の社名マスタ。クレジット系の companies / company_aliases とは独立。
-- 屋号系譜（前任/後任）は持たず、1 社 = 1 行・和名/かな/英名のみ保持する。
-- is_default_label / is_default_distributor は NewProductDialog の既定社指定フラグ。
-- 排他性（最大 1 行）はアプリ側（ProductCompaniesRepository 内のトランザクション）で担保する。
--

DROP TABLE IF EXISTS `product_companies`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `product_companies` (
  `product_company_id`     int NOT NULL AUTO_INCREMENT,
  `name_ja`                varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `name_kana`              varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `name_en`                varchar(128) DEFAULT NULL,
  `is_default_label`       tinyint NOT NULL DEFAULT '0',
  `is_default_distributor` tinyint NOT NULL DEFAULT '0',
  `notes`                  text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`             timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`             timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`             varchar(64) DEFAULT NULL,
  `updated_by`             varchar(64) DEFAULT NULL,
  `is_deleted`             tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`product_company_id`),
  KEY `ix_product_companies_name_ja`   (`name_ja`),
  KEY `ix_product_companies_name_kana` (`name_kana`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `products`
--

DROP TABLE IF EXISTS `products`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `products` (
  `product_catalog_no` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `title` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `title_short` varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `title_en` varchar(255) DEFAULT NULL,
  `product_kind_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  -- この盤のクレジット（音盤の音楽クレジット・楽曲クレジット）を確認・投入済みなら 1。クレジット情報が載っていないと
  -- 確認できた盤も 1。サイトの音楽系ページの「〇年〇月〇日発売「〇〇」時点の情報」の基準点に使う。
  `music_credits_checked` tinyint(1) NOT NULL DEFAULT 0,
  `release_date` date NOT NULL,
  `price_ex_tax` int DEFAULT NULL,
  `price_inc_tax` int DEFAULT NULL,
  `disc_count` tinyint unsigned NOT NULL DEFAULT '1',
  -- 商品の発売元（label）／販売元（distributor）は product_companies マスタへの FK 列で持つ。
  -- 列順は「disc_count → label_pc_id → distributor_pc_id → amazon_asin_*」の意味的な順序
  -- （流通系を中央に集約）。
  `label_product_company_id` int DEFAULT NULL,
  `distributor_product_company_id` int DEFAULT NULL,
  -- Amazon ASIN は同一商品でも物理パッケージとデジタル音源で別の値が割り当てられるため、
  -- 物理（CD/BD/DVD）向け・デジタル（Amazon Music の MP3 アルバム）向けを 2 列に分けて保持する。
  -- 商品詳細ページではそれぞれを「Amazon (CD)」「Amazon (デジタル)」として並列リンク表示する。
  `amazon_asin_cd` varchar(16) DEFAULT NULL,
  `amazon_asin_digital` varchar(16) DEFAULT NULL,
  -- ジャケット画像キャッシュ。画像実体は保存せず Amazon CDN URL のみ保持（ホットリンク運用）。
  -- CD とデジタルでジャケットが異なる場合があるため、両系統の URL を別列に保持し、
  -- 表示に使う方を cover_image_source で明示選択する。
  --   cover_image_url_cd      ... amazon_asin_cd から GetItems で取れた m.media-amazon.com URL
  --   cover_image_url_digital ... amazon_asin_digital から取れた m.media-amazon.com URL
  --   cover_image_source      ... 表示採用ソース（代表）。'amazon_cd' / 'amazon_digital' / NULL（未選択）
  --   cover_image_show_both   ... 商品詳細ページで CD・デジタル両方を並べて表示するか（1=両方 / 0=代表1枚）
  -- 一覧・ホーム・収録盤サムネは常に代表 1 枚。fetched_at は再取得（鮮度判定）に使う。
  `cover_image_url_cd` varchar(512) DEFAULT NULL,
  `cover_image_url_digital` varchar(512) DEFAULT NULL,
  `cover_image_source` varchar(16) DEFAULT NULL,
  `cover_image_show_both` tinyint(1) NOT NULL DEFAULT '0',
  `cover_image_fetched_at` datetime DEFAULT NULL,
  -- Amazon の CD の ASIN から取った EAN（JAN、13 桁）。画像と同じ GetItems で取り、画像と同じく毎日取り直す。
  -- 構造化データの gtin13 に使う（盤の mcn があればそちらが先）。
  `amazon_ean` varchar(13) DEFAULT NULL COMMENT 'Amazon の CD の ASIN から取った EAN（JAN）。画像と同じく毎日取り直す',
  `notes` text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  -- 外部リンク：詳細ページの末尾「外部リンク」セクションに公式ページとして出す。
  `official_url` varchar(1024) DEFAULT NULL,
  -- 配信音源（YouTube アートトラック）の取り込み：アルバムのプレイリスト ID（人が商品の画面で貼る）・取り込み状態・照合の時刻と、
  -- 発売後の探し（ArtTrackDetect）が最後に探しに行った時刻。再生に使う動画 ID はトラック（tracks.youtube_art_track_id）が持つ。
  `youtube_art_track_playlist_id` varchar(64) DEFAULT NULL COMMENT 'YouTube のアルバム自動生成プレイリスト ID（OLAK5uy_...）。取り込みの種であり、再生時は tracks.youtube_art_track_id を使う',
  `youtube_art_track_status` varchar(16) DEFAULT NULL COMMENT 'アートトラック取り込み状態：MATCHED / AMBIGUOUS / NOT_FOUND / MANUAL。NULL は未処理',
  `youtube_art_track_checked_at` datetime DEFAULT NULL COMMENT 'アートトラック取り込み・照合の最終実行時刻',
  `youtube_art_track_searched_at` datetime DEFAULT NULL COMMENT 'アートトラックを最後に探しに行った時刻（ArtTrackDetect。探す間を 3 日あける）',
  -- 配信版の ISRC を照らした Deezer の album id（DeezerIsrcSync が書く）。照合できなかった商品は NULL。
  `deezer_album_id` bigint DEFAULT NULL,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  `is_deleted` tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`product_catalog_no`),
  KEY `ix_products_kind` (`product_kind_code`),
  KEY `ix_products_release` (`release_date`),
  KEY `ix_products_label_pc` (`label_product_company_id`),
  KEY `ix_products_distributor_pc` (`distributor_product_company_id`),
  CONSTRAINT `fk_products_kind` FOREIGN KEY (`product_kind_code`) REFERENCES `product_kinds` (`kind_code`),
  CONSTRAINT `fk_products_label_pc` FOREIGN KEY (`label_product_company_id`) REFERENCES `product_companies` (`product_company_id`) ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_products_distributor_pc` FOREIGN KEY (`distributor_product_company_id`) REFERENCES `product_companies` (`product_company_id`) ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `ck_products_disc_count_pos` CHECK ((`disc_count` >= 1)),
  CONSTRAINT `ck_products_price_ex_nonneg` CHECK (((`price_ex_tax` is null) or (`price_ex_tax` >= 0))),
  CONSTRAINT `ck_products_price_inc_nonneg` CHECK (((`price_inc_tax` is null) or (`price_inc_tax` >= 0)))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `discs`
-- 物理ディスクテーブル：品番を主キーとする（商品が複数枚組でも品番は各ディスク固有）。
-- 単品商品は disc_no_in_set=NULL、複数枚組は 1,2,3... を格納する。
-- product_catalog_no は「商品の代表品番」を指し、複数枚組の場合は全ディスクが同じ代表品番を持つ。
-- シリーズ所属 (series_id) は本テーブル側の属性。NULL はオールスターズ扱い。
--
-- 長さ・構造情報の列は、メディアに応じて排他的に使う（どちらかが NULL）:
--   CD / CD_ROM:    total_tracks + total_length_frames を使用、num_chapters / total_length_ms は NULL
--   BD / DVD:       num_chapters + total_length_ms       を使用、total_tracks / total_length_frames は NULL
--   DL / OTHER:     いずれも NULL でよい（運用任意）
--

DROP TABLE IF EXISTS `discs`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `discs` (
  `catalog_no` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `product_catalog_no` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `title` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `title_short` varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `title_en` varchar(255) DEFAULT NULL,
  `series_id` int DEFAULT NULL,
  `disc_no_in_set` int unsigned DEFAULT NULL,
  `disc_kind_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL,
  `media_format` enum('CD','CD_ROM','DVD','BD','DL','OTHER') NOT NULL DEFAULT 'CD',
  `mcn` varchar(13) DEFAULT NULL,
  `total_tracks` tinyint unsigned DEFAULT NULL,
  `total_length_frames` int unsigned DEFAULT NULL,
  `total_length_ms` bigint unsigned DEFAULT NULL,
  `num_chapters` smallint unsigned DEFAULT NULL,
  `volume_label` varchar(64) DEFAULT NULL,
  `cd_text_album_title` varchar(255) DEFAULT NULL,
  `cd_text_album_performer` varchar(255) DEFAULT NULL,
  `cd_text_album_songwriter` varchar(255) DEFAULT NULL,
  `cd_text_album_composer` varchar(255) DEFAULT NULL,
  `cd_text_album_arranger` varchar(255) DEFAULT NULL,
  `cd_text_album_message` varchar(1024) DEFAULT NULL,
  `cd_text_disc_id` varchar(32) DEFAULT NULL,
  `cd_text_genre` varchar(64) DEFAULT NULL,
  `cddb_disc_id` char(8) DEFAULT NULL,
  `musicbrainz_disc_id` varchar(32) DEFAULT NULL,
  `last_read_at` datetime DEFAULT NULL,
  `notes` text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  `is_deleted` tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`catalog_no`),
  UNIQUE KEY `uq_discs_product_disc_no` (`product_catalog_no`,`disc_no_in_set`),
  KEY `ix_discs_product` (`product_catalog_no`),
  KEY `ix_discs_series` (`series_id`),
  KEY `ix_discs_mcn` (`mcn`),
  KEY `ix_discs_cddb` (`cddb_disc_id`),
  KEY `ix_discs_musicbrainz` (`musicbrainz_disc_id`),
  CONSTRAINT `fk_discs_product` FOREIGN KEY (`product_catalog_no`) REFERENCES `products` (`product_catalog_no`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_discs_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_discs_kind` FOREIGN KEY (`disc_kind_code`) REFERENCES `disc_kinds` (`kind_code`),
  CONSTRAINT `ck_discs_disc_no_pos` CHECK (((`disc_no_in_set` is null) or (`disc_no_in_set` >= 1))),
  CONSTRAINT `ck_discs_total_tracks_nonneg` CHECK (((`total_tracks` is null) or (`total_tracks` >= 0))),
  CONSTRAINT `ck_discs_total_length_nonneg` CHECK (((`total_length_frames` is null) or (`total_length_frames` >= 0))),
  CONSTRAINT `ck_discs_total_length_ms_nonneg` CHECK (((`total_length_ms` is null) or (`total_length_ms` >= 0))),
  CONSTRAINT `ck_discs_num_chapters_nonneg` CHECK (((`num_chapters` is null) or (`num_chapters` >= 0)))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `songs`
-- 歌マスタ：作品としての 1 曲（作詞・作曲者を軸にした 1 意）。
-- 歌唱者違いやアレンジ違いは song_recordings 側で表現する。
--

DROP TABLE IF EXISTS `songs`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `songs` (
  `song_id` int NOT NULL AUTO_INCREMENT,
  `title` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `title_kana` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- 音楽種別は録音単位で持つため songs には置かない（song_recordings.music_class_code を参照）。
  -- 出典シリーズも録音単位で持つため songs には置かない（song_recordings.series_id を参照。
  -- 同一曲のカバー版や別作品挿入歌への流用で文脈変化するため）。
  `lyricist_name` varchar(255) DEFAULT NULL,
  `lyricist_name_kana` varchar(255) DEFAULT NULL,
  `composer_name` varchar(255) DEFAULT NULL,
  `composer_name_kana` varchar(255) DEFAULT NULL,
  `arranger_name` varchar(255) DEFAULT NULL,
  `arranger_name_kana` varchar(255) DEFAULT NULL,
  `notes` text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  `is_deleted` tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`song_id`),
  KEY `ix_songs_title` (`title`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `song_recordings`
-- 歌の録音バージョン：同じ曲（= メロディ + アレンジ）に対する歌唱者違い・バリエーション違いを管理する。
-- 同じ曲 (song_id) に複数の録音が紐づく想定（例: 五條真由美版・うちやえゆか版・劇場版タイアップ版など）。
-- サイズ/パート（フル/TV/カラオケ等）は tracks 側の列で表現するため、ここには持たない。
--

DROP TABLE IF EXISTS `song_recordings`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `song_recordings` (
  `song_recording_id` int NOT NULL AUTO_INCREMENT,
  `song_id` int NOT NULL,
  -- 録音単位の出典シリーズ。NULL はオールスターズ・出典不明扱い。
  -- 同一曲のカバー版や別作品への挿入歌流用で出典が変わるため、録音単位で保持する。
  `series_id` int DEFAULT NULL,
  `singer_name` varchar(1024) DEFAULT NULL,
  `singer_name_kana` varchar(1024) DEFAULT NULL,
  `variant_label` varchar(128) DEFAULT NULL,
  -- 曲の音楽種別は録音単位で保持する（カバーやアレンジで「主題歌→キャラソン」のように文脈変化するため）。
  `music_class_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL,
  -- 公式 YouTube 動画 URL。楽曲詳細の録音セクションとシリーズ詳細の主題歌カードに埋め込む。
  `youtube_url` varchar(1024) DEFAULT NULL COMMENT '公式 YouTube 動画 URL',
  `notes` text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  `is_deleted` tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`song_recording_id`),
  KEY `ix_song_recordings_song` (`song_id`),
  KEY `ix_song_recordings_series` (`series_id`),
  KEY `ix_song_recordings_music_class` (`music_class_code`),
  CONSTRAINT `fk_song_recordings_song` FOREIGN KEY (`song_id`) REFERENCES `songs` (`song_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_song_recordings_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_song_recordings_music_class` FOREIGN KEY (`music_class_code`) REFERENCES `song_music_classes` (`class_code`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `bgm_sessions`
-- 劇伴の録音セッションマスタ。シリーズごとに session_no を 1, 2, 3, ... と採番する。
-- 同一シリーズ内にセッションが 1 つしか無くても session_no=1 を持つ（0 は使わない）。
-- 将来的に録音日・スタジオ名等の属性を追加するための器。
--

DROP TABLE IF EXISTS `bgm_sessions`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `bgm_sessions` (
  `series_id` int NOT NULL,
  `session_no` tinyint unsigned NOT NULL DEFAULT 1,
  `session_name` varchar(128) NOT NULL,
  -- 公開サイト（劇伴詳細ページ）のセッション見出し横に小さく添える補足説明（自由テキスト）。
  -- 録音日・スタジオ名等を想定。NULL なら見出し横に span を出さない。閲覧 UI 専用で検索対象外。
  `caption` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `notes` text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  PRIMARY KEY (`series_id`,`session_no`),
  CONSTRAINT `fk_bgm_sessions_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE RESTRICT ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `bgm_sections`
-- 録音セッション内の区分（BGM リスト上のセクション）。bgm_sessions の子テーブル。
-- section_no はセッションごとに 1, 2, 3, ... と採番し、セッション内の表示順を兼ねる。
-- 音源は bgm_cues.section_no で所属を持つ（NULL はセクション無し）。
-- 1 つのセッション内で所属ありと所属なしの音源を混在させない運用（DB では強制せず、
-- SiteBuilder がビルド時に混在を警告する）。
--

DROP TABLE IF EXISTS `bgm_sections`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `bgm_sections` (
  `series_id` int NOT NULL,
  `session_no` tinyint unsigned NOT NULL,
  `section_no` tinyint unsigned NOT NULL,
  `section_name` varchar(128) NOT NULL,
  `notes` text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  PRIMARY KEY (`series_id`,`session_no`,`section_no`),
  CONSTRAINT `fk_bgm_sections_session` FOREIGN KEY (`series_id`,`session_no`) REFERENCES `bgm_sessions` (`series_id`,`session_no`) ON DELETE RESTRICT ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `bgm_cues`
-- 劇伴（BGM）の音源 1 件 = 1 行。シリーズ × m_no_detail で 1 意。
-- m_no_detail は旧データ準拠の詳細表記（例: "M220b Rhythm Cut", "M01", "M224 ShortVer A"）。
-- 音源は (series_id, session_no, m_no_detail) の 3 階層に位置するが、シリーズ内では
-- m_no_detail だけで 1 意になる運用（同一シリーズ内で同じ m_no_detail が複数セッションに出現しない）のため、
-- PK は (series_id, m_no_detail)、session_no は属性として持つ。
-- m_no_class は枝番を畳んだグループキー（例: "M220"）。PK ではないが検索・ソート用にインデックスを張る。
--

DROP TABLE IF EXISTS `bgm_cues`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `bgm_cues` (
  `series_id` int NOT NULL,
  `m_no_detail` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `session_no` tinyint unsigned NOT NULL DEFAULT 1,
  -- 同一 bgm_session 内での並び順。Catalog 側の劇伴管理画面から DnD で更新可能。
  -- 0 は新規追加直後の暫定値。
  `seq_in_session` int NOT NULL DEFAULT 0,
  -- 所属セクション（→ bgm_sections）。NULL はセクション無し（セッション直下に並ぶ）。
  -- (series_id, session_no, section_no) の複合 FK なので、別セッションのセクションには所属できない。
  `section_no` tinyint unsigned DEFAULT NULL,
  `m_no_class` varchar(64) DEFAULT NULL,
  `menu_title` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `composer_name` varchar(255) DEFAULT NULL,
  `composer_name_kana` varchar(255) DEFAULT NULL,
  `arranger_name` varchar(255) DEFAULT NULL,
  `arranger_name_kana` varchar(255) DEFAULT NULL,
  `length_seconds` smallint unsigned DEFAULT NULL,
  `notes` text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  -- 仮 M 番号フラグ。
  -- M 番号が判明していない音源に対して "_temp_034108" のような暫定値を m_no_detail に入れている運用があるため、
  -- 「この行の m_no_detail は内部管理用の仮番号である」ことを示す。
  -- 1 の行は閲覧 UI / Web 公開側で m_no_detail を素で出さず「(Mナンバー不明)」等に差し替える。
  -- マスタメンテ画面ではフラグごと可視にして、判明した時点で実番号に直して 0 に戻す運用。
  `is_temp_m_no` tinyint NOT NULL DEFAULT 0,
  -- 欠番フラグ。番号としては存在するが音源が制作されていない。
  -- 欠番の行は M 番号・セッション・セクション・並び順を持ち、メニューは判明していれば入れる
  -- （メニューだけ決まって制作されなかった番号と、メニューも無い番号の両方がある）。作曲・編曲・尺は持たない。
  -- 公開サイトでは曲数・バージョン数から除き、劇伴詳細ではグレーのカードで区別して出す。
  `is_missing` tinyint NOT NULL DEFAULT 0,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  `is_deleted` tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`series_id`,`m_no_detail`),
  KEY `ix_bgm_cues_class` (`series_id`,`m_no_class`),
  KEY `ix_bgm_cues_session` (`series_id`,`session_no`),
  KEY `ix_bgm_cues_section` (`series_id`,`session_no`,`section_no`),
  CONSTRAINT `fk_bgm_cues_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_bgm_cues_session` FOREIGN KEY (`series_id`,`session_no`) REFERENCES `bgm_sessions` (`series_id`,`session_no`) ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_bgm_cues_section` FOREIGN KEY (`series_id`,`session_no`,`section_no`) REFERENCES `bgm_sections` (`series_id`,`session_no`,`section_no`) ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `ck_bgm_cues_length_nonneg` CHECK (((`length_seconds` is null) or (`length_seconds` >= 0)))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `movie_bgm_cues`
-- 映画作品の BGM リスト 1 行 = 1 キュー。bgm_cues（TV シリーズのセッション制・劇伴専用）
-- とは概念が異なるため別テーブルとして独立させる。映画にはセッションやパートの
-- 概念が無く、その映画固有の M ナンバー文字列・順序（seq）・サブ順序（sub_seq）と、
-- そのキュー自体が何か（劇伴／歌／その他＝tracks と共通の track_content_kinds 区分）
-- のみを持つ。さらに映画 BGM 特有の「未使用（音源は存在するが本編未使用）」と
-- 「欠番（そもそも制作されていない）」の概念を独立 2 フラグで保持する。
-- m_no は欠番では値が無いため NULL/空を許容し、自然キーにはせず代理キーを主キーにする。
-- series_id は映画系シリーズ（kind_code が MOVIE / MOVIE_SHORT / SPRING / EVENT の
-- いずれか）のみを許容する。MySQL の CHECK は他テーブル（series）を参照できないため、
-- この種別制約は BEFORE INSERT / BEFORE UPDATE トリガーで担保する（tracks 等と同じ流儀）。
--

DROP TABLE IF EXISTS `movie_bgm_cues`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `movie_bgm_cues` (
  `movie_bgm_cue_id` int NOT NULL AUTO_INCREMENT,
  `series_id` int NOT NULL,
  -- 映画内での並び順。0 は新規追加直後の暫定値（bgm_cues.seq_in_session と同じ運用）。
  `seq` int NOT NULL DEFAULT 0,
  -- サブ順序（同一 seq 内での枝番。組曲やバリエーション違いの並び等に使う）。
  `sub_seq` int NOT NULL DEFAULT 0,
  -- その映画固有の M ナンバー文字列（例: "M01", "M14B"）。欠番では値が無いため NULL 可。
  `m_no` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL,
  -- このキュー自体が何か。tracks と共通の track_content_kinds を参照（SONG/BGM/.../OTHER）。
  -- 既定は劇伴 'BGM'。
  `content_kind_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL DEFAULT 'BGM',
  -- 曲名・メニュー表記等（任意）。
  `title` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `notes` text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  -- 未使用フラグ：音源は存在するが本編では使われていないキュー。
  `is_unused` tinyint NOT NULL DEFAULT 0,
  -- 欠番フラグ：番号としては存在するがそもそも制作されていない（音源が存在しない）。
  `is_missing` tinyint NOT NULL DEFAULT 0,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  `is_deleted` tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`movie_bgm_cue_id`),
  UNIQUE KEY `uq_movie_bgm_cues_series_seq` (`series_id`,`seq`,`sub_seq`),
  KEY `ix_movie_bgm_cues_series_kind` (`series_id`,`content_kind_code`),
  KEY `ix_movie_bgm_cues_kind` (`content_kind_code`),
  CONSTRAINT `fk_movie_bgm_cues_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_movie_bgm_cues_kind` FOREIGN KEY (`content_kind_code`) REFERENCES `track_content_kinds` (`kind_code`) ON DELETE RESTRICT ON UPDATE CASCADE,
  -- 未使用と欠番は両立しない（音源があるのに存在しない、は矛盾）。排他を CHECK で担保。
  CONSTRAINT `ck_movie_bgm_cues_unused_missing_exclusive` CHECK (NOT (`is_unused` = 1 AND `is_missing` = 1))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- movie_bgm_cues の series_id は映画系シリーズ限定。MySQL の CHECK は他テーブルを
-- 参照できないため、INSERT / UPDATE 時に series.kind_code を検査するトリガーで担保する。
-- 許容 kind: MOVIE / MOVIE_SHORT / SPRING / EVENT。
--

DROP TRIGGER IF EXISTS `trg_movie_bgm_cues_bi_series_kind`;
DROP TRIGGER IF EXISTS `trg_movie_bgm_cues_bu_series_kind`;

DELIMITER ;;

CREATE TRIGGER `trg_movie_bgm_cues_bi_series_kind`
BEFORE INSERT ON `movie_bgm_cues`
FOR EACH ROW
BEGIN
  -- 紐づけ先 series が映画系 kind でなければ弾く。
  IF NOT EXISTS (
       SELECT 1 FROM `series`
        WHERE `series_id` = NEW.`series_id`
          AND `kind_code` IN ('MOVIE','MOVIE_SHORT','SPRING','EVENT')
     ) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'movie_bgm_cues: series_id must reference a movie-type series (kind_code in MOVIE, MOVIE_SHORT, SPRING, EVENT)';
  END IF;
END;;

CREATE TRIGGER `trg_movie_bgm_cues_bu_series_kind`
BEFORE UPDATE ON `movie_bgm_cues`
FOR EACH ROW
BEGIN
  IF NOT EXISTS (
       SELECT 1 FROM `series`
        WHERE `series_id` = NEW.`series_id`
          AND `kind_code` IN ('MOVIE','MOVIE_SHORT','SPRING','EVENT')
     ) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'movie_bgm_cues: series_id must reference a movie-type series (kind_code in MOVIE, MOVIE_SHORT, SPRING, EVENT)';
  END IF;
END;;

DELIMITER ;

--
-- Table structure for table `tracks`
-- 物理トラックテーブル：ディスクの物理位置を表す。
-- content_kind_code により、内容は SONG / BGM / DRAMA / RADIO / LIVE / TIE_UP / OTHER のいずれかに分類される。
-- SONG 時は song_recording_id、BGM 時は bgm_series_id + bgm_m_no_detail が NOT NULL となる整合性制約付き
-- （MySQL の CHECK は ON DELETE SET NULL と同列を参照する FK との併用が禁止されているため、
--  INSERT/UPDATE 時の整合性はトリガーで担保する）。
-- DRAMA / RADIO 等のタイトルは track_title_override に格納する。
-- track_title_override は SONG/BGM でも収録盤固有の表記を保持するために使用してよい。
--

DROP TABLE IF EXISTS `tracks`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `tracks` (
  `catalog_no` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `track_no` tinyint unsigned NOT NULL,
  `sub_order` tinyint unsigned NOT NULL DEFAULT 0,
  `content_kind_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL DEFAULT 'OTHER',
  `song_recording_id` int DEFAULT NULL,
  `song_size_variant_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL,
  `song_part_variant_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL,
  `bgm_series_id` int DEFAULT NULL,
  `bgm_m_no_detail` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL,
  `track_title_override` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `start_lba` int unsigned DEFAULT NULL,
  `length_frames` int unsigned DEFAULT NULL,
  -- 1 トラックに複数の曲・版が入っているとき、この行の曲・版がトラックのどこからどこまでか（フレーム。1/75 秒）。
  -- start_lba・length_frames と違い、枝番（sub_order > 0）の行にも持てる。分からなければ NULL。
  `sub_start_frames` int unsigned DEFAULT NULL COMMENT '1 トラックに複数の曲・版が入っているとき、この行の曲・版がトラックの先頭から何フレーム目で始まるか（1/75 秒）。分からなければ NULL',
  `sub_length_frames` int unsigned DEFAULT NULL COMMENT '1 トラックに複数の曲・版が入っているとき、この行の曲・版の長さ（フレーム。1/75 秒）。分からなければ NULL',
  `isrc` char(12) DEFAULT NULL,
  `is_data_track` tinyint(1) NOT NULL DEFAULT '0',
  `has_pre_emphasis` tinyint(1) NOT NULL DEFAULT '0',
  `is_copy_permitted` tinyint(1) NOT NULL DEFAULT '0',
  `cd_text_title` varchar(255) DEFAULT NULL,
  `cd_text_performer` varchar(255) DEFAULT NULL,
  `notes` varchar(1024) DEFAULT NULL,
  -- 配信音源（YouTube アートトラック）：再生に使う動画 ID・埋め込みの可否・再生の可否・確認の時刻（ArtTrackRefresh が 30 日以内に確かめ直す）と、
  -- 動画が YouTube に公開された時刻（配信が始まった日。トップの新着に使う）。
  `youtube_art_track_id` varchar(16) DEFAULT NULL COMMENT 'このトラックに対応する YouTube アートトラックの動画 ID。再生時はこの値を使う',
  `youtube_embeddable` tinyint(1) DEFAULT NULL COMMENT '埋め込み再生可否（videos.list の status.embeddable）。NULL は未確認で、再生ボタンを出さない',
  `youtube_playability` varchar(24) DEFAULT NULL COMMENT '配信音源の再生可否：OK / PREMIUM_ONLY / UNPLAYABLE。NULL は未確認。embeddable とは別軸で、埋め込み可でも Premium 限定のことがある',
  `youtube_checked_at` datetime DEFAULT NULL COMMENT '埋め込み可否の最終確認時刻。配信移管でアートトラックが消えるため定期的に再確認する',
  `youtube_published_at` datetime DEFAULT NULL COMMENT 'アートトラックの動画の公開の時刻（日本時間）。配信が始まった日として使う。CD の発売日とは別',
  -- 配信版の ISRC（DeezerIsrcSync が Deezer の公開 API から書く）。sub_order = 0 の親行にだけ持つ。
  -- CD と同じ値でも入れ、digital_isrc_checked_at が NULL なら未確認。
  `digital_isrc` char(12) DEFAULT NULL,
  `digital_isrc_checked_at` datetime DEFAULT NULL,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  PRIMARY KEY (`catalog_no`,`track_no`,`sub_order`),
  KEY `ix_tracks_content_kind` (`content_kind_code`),
  KEY `ix_tracks_song_recording` (`song_recording_id`),
  KEY `ix_tracks_song_size` (`song_size_variant_code`),
  KEY `ix_tracks_song_part` (`song_part_variant_code`),
  KEY `ix_tracks_bgm_ref` (`bgm_series_id`,`bgm_m_no_detail`),
  CONSTRAINT `fk_tracks_disc` FOREIGN KEY (`catalog_no`) REFERENCES `discs` (`catalog_no`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_tracks_content_kind` FOREIGN KEY (`content_kind_code`) REFERENCES `track_content_kinds` (`kind_code`),
  CONSTRAINT `fk_tracks_song_recording` FOREIGN KEY (`song_recording_id`) REFERENCES `song_recordings` (`song_recording_id`) ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_tracks_song_size` FOREIGN KEY (`song_size_variant_code`) REFERENCES `song_size_variants` (`variant_code`),
  CONSTRAINT `fk_tracks_song_part` FOREIGN KEY (`song_part_variant_code`) REFERENCES `song_part_variants` (`variant_code`),
  CONSTRAINT `fk_tracks_bgm_cue` FOREIGN KEY (`bgm_series_id`,`bgm_m_no_detail`) REFERENCES `bgm_cues` (`series_id`,`m_no_detail`) ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `ck_tracks_track_no_pos` CHECK ((`track_no` >= 1)),
  CONSTRAINT `ck_tracks_length_nonneg` CHECK (((`length_frames` is null) or (`length_frames` >= 0)))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `track_audio_fingerprints`
-- CD の各トラックの音から取った特徴量（ランドマーク指紋）と PCM 全体の SHA-256。
-- CDAnalyzer が READ CD で読んだ音から取る。物理トラック単位なので sub_order は常に 0。
--

DROP TABLE IF EXISTS `track_audio_fingerprints`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `track_audio_fingerprints` (
  `catalog_no` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL COMMENT '所属ディスクの品番（→ tracks）',
  `track_no` tinyint unsigned NOT NULL COMMENT 'トラック番号（→ tracks）',
  `sub_order` tinyint unsigned NOT NULL DEFAULT '0' COMMENT 'トラック内順序。物理トラック単位なので常に 0',
  `method_version` tinyint unsigned NOT NULL COMMENT '特徴量の取り方の版（LandmarkFingerprinter.MethodVersion）',
  `sample_rate_hz` int unsigned NOT NULL COMMENT '解析時のサンプリング周波数（Hz）',
  `fft_size` smallint unsigned NOT NULL COMMENT 'FFT の点数',
  `hop_samples` smallint unsigned NOT NULL COMMENT 'フレームの間隔（サンプル数）。フレーム番号 × これ ÷ sample_rate_hz が秒',
  `hash_count` int unsigned NOT NULL COMMENT '指紋の項目数',
  `duration_ms` int unsigned NOT NULL COMMENT '読んだ音の長さ（ミリ秒）',
  `pcm_sha256` char(64) NOT NULL COMMENT '読んだ PCM 全体（16 ビット LE ステレオ）の SHA-256（16 進小文字）',
  `fingerprint` longblob NOT NULL COMMENT '指紋のバイト列（1 項目 6 バイト：ハッシュ 3 バイト LE ＋ フレーム番号 3 バイト LE。時刻順）',
  `read_at` datetime NOT NULL COMMENT '音を読んだ日時',
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  PRIMARY KEY (`catalog_no`,`track_no`,`sub_order`),
  KEY `idx_track_audio_fingerprints_sha` (`pcm_sha256`),
  CONSTRAINT `fk_track_audio_fingerprints_track` FOREIGN KEY (`catalog_no`, `track_no`, `sub_order`) REFERENCES `tracks` (`catalog_no`, `track_no`, `sub_order`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='CD のトラックの音の特徴量（ランドマーク指紋）と PCM のハッシュ';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `video_chapters`
-- BD/DVD のチャプター情報を格納する物理層テーブル。`tracks` が CD-DA 専用なのと同様に、
-- `video_chapters` は光学ディスク (discs.media_format IN ('BD','DVD')) のチャプター専用。
-- BDAnalyzer の MPLS/IFO パース結果が投入される。title・part_type・notes は Catalog GUI 側で
-- 後から手動補完する前提で、読み取り直後は NULL。
-- 複合 PK (catalog_no, chapter_no) でシーケンシャルな 1 始まり。
-- start_time_ms はプレイリスト先頭からの開始時刻（ミリ秒）、duration_ms は各章の尺。
-- source_kind でパース元を区別（MPLS=Blu-ray .mpls、IFO=DVD .IFO、MANUAL=手動追加）。
--

DROP TABLE IF EXISTS `video_chapters`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `video_chapters` (
  `catalog_no` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `chapter_no` smallint unsigned NOT NULL,
  `title` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `part_type` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL,
  `start_time_ms` bigint unsigned NOT NULL,
  `duration_ms` bigint unsigned NOT NULL,
  `playlist_file` varchar(128) DEFAULT NULL,
  `source_kind` enum('MPLS','IFO','MANUAL') NOT NULL,
  `notes` varchar(1024) DEFAULT NULL,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64) DEFAULT NULL,
  `updated_by` varchar(64) DEFAULT NULL,
  `is_deleted` tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`catalog_no`,`chapter_no`),
  KEY `ix_video_chapters_part_type` (`part_type`),
  CONSTRAINT `fk_video_chapters_disc` FOREIGN KEY (`catalog_no`) REFERENCES `discs` (`catalog_no`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_video_chapters_part_type` FOREIGN KEY (`part_type`) REFERENCES `part_types` (`part_type`),
  CONSTRAINT `ck_video_chapters_chapter_no_pos` CHECK ((`chapter_no` >= 1))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Triggers for table `tracks`
-- content_kind_code と SONG/BGM 参照列の整合性、および複合 PK (catalog_no, track_no, sub_order) の
-- sub_order 分割行のルールをトリガーで担保する:
--   (1) content_kind_code に応じて song_recording_id / bgm_* が必須 or NULL でなければならない
--   (2) sub_order > 0 の行は物理情報 (start_lba / length_frames / isrc / is_data_track /
--       has_pre_emphasis / is_copy_permitted / cd_text_title / cd_text_performer) が全て NULL
--       でなければならない。物理情報は必ず sub_order=0 の親行にだけ持つ
--   (3) 同一 (catalog_no, track_no) に複数の sub_order 行がある場合、全ての行の
--       content_kind_code が一致していなければならない (SONG と BGM の混在を禁止)
-- BGM 参照は (bgm_series_id, bgm_m_no_detail) の 2 列セットで、
-- いずれか 1 つでも NOT NULL なら BGM とみなす運用（通常は 2 列すべて NOT NULL / すべて NULL のどちらか）。
--

DROP TRIGGER IF EXISTS `trg_tracks_bi_fk_consistency`;
DROP TRIGGER IF EXISTS `trg_tracks_bu_fk_consistency`;

DELIMITER ;;

CREATE TRIGGER `trg_tracks_bi_fk_consistency`
BEFORE INSERT ON `tracks`
FOR EACH ROW
BEGIN
  -- song_recording_id は content_kind_code = SONG / NEXT のときのみ許容。
  -- NEXT は次回予告トラックで「同シリーズの OP recording の予告サイズ・インストバージョン」を
  -- 指す紐付けとして使う（size='NEXT' + part='INST' 固定、後述のチェックで強制）。
  IF NEW.song_recording_id IS NOT NULL
     AND NEW.content_kind_code NOT IN ('SONG', 'NEXT') THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'tracks: song_recording_id requires content_kind_code IN (SONG, NEXT)';
  END IF;
  -- song_size_variant_code / song_part_variant_code も SONG / NEXT のときのみ許容。
  IF (NEW.song_size_variant_code IS NOT NULL OR NEW.song_part_variant_code IS NOT NULL)
     AND NEW.content_kind_code NOT IN ('SONG', 'NEXT') THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'tracks: song_size/part columns require content_kind_code IN (SONG, NEXT)';
  END IF;
  -- content_kind=BGM 以外のときに BGM 参照 2 列のいずれかが立っていたら弾く
  IF (NEW.bgm_series_id IS NOT NULL OR NEW.bgm_m_no_detail IS NOT NULL)
     AND NEW.content_kind_code <> 'BGM' THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'tracks: bgm_* columns require content_kind_code = BGM';
  END IF;
  -- SONG は song_recording_id が必須
  IF NEW.content_kind_code = 'SONG' AND NEW.song_recording_id IS NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'tracks: content_kind_code = SONG requires song_recording_id';
  END IF;
  -- NEXT は (song_recording_id NOT NULL + song_size_variant_code='NEXT' + song_part_variant_code='INST')
  -- がセットで必須。次回予告は必ず同シリーズの OP recording の予告サイズ・インストバージョンを
  -- 指す運用のため、size と part の値も固定化してデータの一貫性を担保する（緩い NULL 許容は持たない）。
  IF NEW.content_kind_code = 'NEXT' AND (
       NEW.song_recording_id IS NULL
       OR NEW.song_size_variant_code IS NULL OR NEW.song_size_variant_code <> 'NEXT'
       OR NEW.song_part_variant_code IS NULL OR NEW.song_part_variant_code <> 'INST'
     ) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'tracks: content_kind_code = NEXT requires (song_recording_id, song_size_variant_code = NEXT, song_part_variant_code = INST)';
  END IF;
  -- BGM は 2 列セットが必須（2 列すべて NOT NULL、または 2 列すべて NULL のどちらか）
  IF NEW.content_kind_code = 'BGM' AND
     (NEW.bgm_series_id IS NULL OR NEW.bgm_m_no_detail IS NULL) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'tracks: content_kind_code = BGM requires (bgm_series_id, bgm_m_no_detail) all NOT NULL';
  END IF;
  -- sub_order > 0 の行は物理情報を持てない（親 sub_order=0 行にだけ物理情報を持つ運用）
  IF NEW.sub_order > 0 AND (
       NEW.start_lba IS NOT NULL OR NEW.length_frames IS NOT NULL OR
       NEW.isrc IS NOT NULL OR
       NEW.is_data_track <> 0 OR NEW.has_pre_emphasis <> 0 OR NEW.is_copy_permitted <> 0 OR
       NEW.cd_text_title IS NOT NULL OR NEW.cd_text_performer IS NOT NULL
     ) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'tracks: sub_order > 0 rows must have NULL/0 for all physical columns (start_lba, length_frames, isrc, is_data_track, has_pre_emphasis, is_copy_permitted, cd_text_title, cd_text_performer)';
  END IF;
  -- 同一 (catalog_no, track_no) 内で content_kind_code が一致していなければ弾く。
  -- sub_order <> NEW.sub_order でフィルタしているため、自分自身の行（同じ sub_order）は比較対象にならない。
  -- これは ON DUPLICATE KEY UPDATE で BEFORE INSERT が先に発火した場合に、
  -- 既存の同一 PK 行（自分自身）が異なる content_kind_code を持っていても弾かれないための除外。
  -- sub_order 分割行（親 sub_order=0 と子 sub_order>0）の間での content_kind_code 不一致は引き続き検出する。
  --
  -- 加えて、同一 PK (catalog_no, track_no, sub_order) の行が既に存在する場合、この INSERT は
  -- 実質 ON DUPLICATE KEY UPDATE である。その場合 content_kind_code は UPDATE 句で書き換えられず
  -- （物理情報 UPSERT の呼び出し側は content_kind_code を保全する）、INSERT VALUES 側の暫定値
  -- （例: 'OTHER'）は DB に反映されない。整合性の最終判定は後続の BEFORE UPDATE トリガーが保全後の
  -- 確定値で行うため、同一 PK が既存する場合は本チェックをスキップし、UPSERT 時のメドレー分割行
  -- （sub_order>0 の兄弟行）に対する誤検知を防ぐ。真に新規 PK を別 content_kind_code で挿入する
  -- ケースは NOT EXISTS が真のままなので従来通り検出される。
  IF NOT EXISTS (
       SELECT 1 FROM tracks
        WHERE catalog_no = NEW.catalog_no
          AND track_no   = NEW.track_no
          AND sub_order  = NEW.sub_order
     )
     AND EXISTS (
       SELECT 1 FROM tracks
        WHERE catalog_no = NEW.catalog_no
          AND track_no   = NEW.track_no
          AND sub_order <> NEW.sub_order
          AND content_kind_code <> NEW.content_kind_code
     ) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'tracks: all sub_order rows in the same (catalog_no, track_no) must share the same content_kind_code';
  END IF;
END;;

CREATE TRIGGER `trg_tracks_bu_fk_consistency`
BEFORE UPDATE ON `tracks`
FOR EACH ROW
BEGIN
  -- FK の ON DELETE SET NULL カスケードも BEFORE UPDATE を発火させるため、
  -- 必須方向（SONG→recording_id NOT NULL 等）は INSERT トリガーだけに任せる。
  -- ここでは「禁止方向」のみチェックする。ただし NEXT の (recording / size / part) 必須セットは
  -- UPDATE 経路でも保全する必要があるため、本トリガでも該当チェックを行う。

  IF NEW.song_recording_id IS NOT NULL
     AND NEW.content_kind_code NOT IN ('SONG', 'NEXT') THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'tracks: song_recording_id requires content_kind_code IN (SONG, NEXT)';
  END IF;
  IF (NEW.song_size_variant_code IS NOT NULL OR NEW.song_part_variant_code IS NOT NULL)
     AND NEW.content_kind_code NOT IN ('SONG', 'NEXT') THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'tracks: song_size/part columns require content_kind_code IN (SONG, NEXT)';
  END IF;
  IF (NEW.bgm_series_id IS NOT NULL OR NEW.bgm_m_no_detail IS NOT NULL)
     AND NEW.content_kind_code <> 'BGM' THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'tracks: bgm_* columns require content_kind_code = BGM';
  END IF;
  -- NEXT の必須セット条件は UPDATE 経路でも保全する（INSERT トリガと同条件）。
  IF NEW.content_kind_code = 'NEXT' AND (
       NEW.song_recording_id IS NULL
       OR NEW.song_size_variant_code IS NULL OR NEW.song_size_variant_code <> 'NEXT'
       OR NEW.song_part_variant_code IS NULL OR NEW.song_part_variant_code <> 'INST'
     ) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'tracks: content_kind_code = NEXT requires (song_recording_id, song_size_variant_code = NEXT, song_part_variant_code = INST)';
  END IF;
  -- sub_order > 0 の行は物理情報を持てない
  IF NEW.sub_order > 0 AND (
       NEW.start_lba IS NOT NULL OR NEW.length_frames IS NOT NULL OR
       NEW.isrc IS NOT NULL OR
       NEW.is_data_track <> 0 OR NEW.has_pre_emphasis <> 0 OR NEW.is_copy_permitted <> 0 OR
       NEW.cd_text_title IS NOT NULL OR NEW.cd_text_performer IS NOT NULL
     ) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'tracks: sub_order > 0 rows must have NULL/0 for all physical columns';
  END IF;
  IF EXISTS (
       SELECT 1 FROM tracks
        WHERE catalog_no = NEW.catalog_no
          AND track_no   = NEW.track_no
          AND sub_order <> NEW.sub_order
          AND content_kind_code <> NEW.content_kind_code
     ) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'tracks: all sub_order rows in the same (catalog_no, track_no) must share the same content_kind_code';
  END IF;
END;;

DELIMITER ;

-- ===========================================================================
-- song_recording_bgm_assignments （SONG ↔ BGM 両性紐付け中間テーブル）
--   1 つの song_recordings が「歌として収録された」のと同時に「劇伴としても扱う」
--   ケースを表現する。tracks 本体は content_kind_code='SONG' / 'BGM' を排他選択する
--   仕様（trg_tracks_bi/bu_fk_consistency で強制）のままで、SONG なのに BGM 性も
--   持つ追加の関係をこの中間テーブルで表現する。
--
--   主キーは (song_recording_id, song_size_variant_code, song_part_variant_code,
--   bgm_series_id, bgm_m_no_detail) の 5 列複合。同一録音でも VOCAL（歌入り）と INST（カラオケ）等の
--   パート違いや、フルサイズと短い版などのサイズ違いで紐付く M ナンバーが変わるケースに対応する。
--   「パート区別なく」「サイズ区別なく」適用したい場合は、それぞれ song_part_variants /
--   song_size_variants マスタに sentinel として用意した '_ANY' を指定する
--   （NULL を許容して既定マッチさせる方式は採らない）。'_ANY' の行は tracks 側の値に関わらず
--   （NULL も含めて）当たり、実コードを指定した行は tracks 側の値が一致するトラックにだけ当たる。
--
--   表示側の利用：
--     - 劇伴詳細ページ /bgms/{slug}/ の cue カード収録盤リストに、この中間テーブル
--       経由で紐付くトラック（SONG）も普通に表示される。
--     - 商品詳細ページ /products/{catalog}/ のトラックカードで、SONG トラックでも
--       この中間テーブルに行があれば、歌の役職クレジット行の下に追加で
--       「シリーズ略記 + Mナンバー [メニュー]（→劇伴詳細リンク）」が出る。
--     - トラックカードの円バッジ色は SONG（赤）+ BGM（緑）の斜め分割塗りに変わる。
-- ===========================================================================

-- song_part_variants マスタに sentinel 行 '_ANY' を追加（パート区別なく適用するため）。
-- 実パート（VOCAL / INST / KARAOKE / 等）と並べて本テーブル専用の人工値として配置する。
-- name_ja は (指定なし)、display_order は NULL（既存パートの順序に割り込ませない）。
INSERT INTO `song_part_variants` (`variant_code`, `name_ja`, `display_order`)
VALUES ('_ANY', '(指定なし)', NULL)
ON DUPLICATE KEY UPDATE `name_ja` = VALUES(`name_ja`);

-- song_size_variants マスタにも同じ sentinel 行 '_ANY' を追加（サイズ区別なく適用するため）。
INSERT INTO `song_size_variants` (`variant_code`, `name_ja`, `display_order`)
VALUES ('_ANY', '(指定なし)', NULL)
ON DUPLICATE KEY UPDATE `name_ja` = VALUES(`name_ja`);

DROP TABLE IF EXISTS `song_recording_bgm_assignments`;
CREATE TABLE `song_recording_bgm_assignments` (
  `song_recording_id`      int NOT NULL,
  -- パート指定。実パートコード（'VOCAL' / 'INST' / 'KARAOKE' 等）か、
  -- パート区別なく適用する場合は sentinel '_ANY' を入れる。NULL は許容しない。
  `song_part_variant_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  -- サイズ指定。実サイズコード（'FULL' / 'TV' / 'SHORT' 等）か、
  -- サイズ区別なく適用する場合は sentinel '_ANY' を入れる。NULL は許容しない。
  `song_size_variant_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL DEFAULT '_ANY',
  `bgm_series_id`          int NOT NULL,
  `bgm_m_no_detail`        varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `created_at`             timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`             timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`             varchar(64) DEFAULT NULL,
  `updated_by`             varchar(64) DEFAULT NULL,
  PRIMARY KEY (`song_recording_id`, `song_size_variant_code`, `song_part_variant_code`, `bgm_series_id`, `bgm_m_no_detail`),
  KEY `ix_srba_cue` (`bgm_series_id`, `bgm_m_no_detail`),
  KEY `ix_srba_part` (`song_part_variant_code`),
  KEY `ix_srba_size` (`song_size_variant_code`),
  CONSTRAINT `fk_srba_recording` FOREIGN KEY (`song_recording_id`)
    REFERENCES `song_recordings` (`song_recording_id`)
    ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_srba_part` FOREIGN KEY (`song_part_variant_code`)
    REFERENCES `song_part_variants` (`variant_code`)
    ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_srba_size` FOREIGN KEY (`song_size_variant_code`)
    REFERENCES `song_size_variants` (`variant_code`)
    ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_srba_cue` FOREIGN KEY (`bgm_series_id`, `bgm_m_no_detail`)
    REFERENCES `bgm_cues` (`series_id`, `m_no_detail`)
    ON DELETE RESTRICT ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- tracks.content_kind_code の SONG → 他種別 変更を拒否するトリガー。
-- ある song_recording_id を参照している tracks 行があり、かつその song_recording_id が
-- song_recording_bgm_assignments に紐付いている状態で、tracks.content_kind_code を SONG から
-- 別の値（BGM / DRAMA / RADIO / JINGLE / CHAPTER / OTHER）に変えようとする UPDATE を拒否する。
-- 先に song_recording_bgm_assignments の対応行を手動で削除してから種別変更する運用とする。
-- これにより「中間テーブルに紐付いた録音が、いつの間にか SONG ではないトラックを指してる
-- 孤児状態」を構造的に防ぐ。
DROP TRIGGER IF EXISTS `trg_tracks_bu_block_kind_change_when_srba`;
DELIMITER ;;
CREATE TRIGGER `trg_tracks_bu_block_kind_change_when_srba`
BEFORE UPDATE ON `tracks`
FOR EACH ROW
BEGIN
  IF OLD.content_kind_code = 'SONG'
     AND NEW.content_kind_code <> 'SONG'
     AND OLD.song_recording_id IS NOT NULL
     AND EXISTS (
       SELECT 1 FROM song_recording_bgm_assignments
        WHERE song_recording_id = OLD.song_recording_id
     ) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'tracks: cannot change content_kind_code from SONG while this song_recording has rows in song_recording_bgm_assignments. Delete the assignment first.';
  END IF;
END;;
DELIMITER ;

-- ===========================================================================
-- クレジット管理基盤
--   persons / person_aliases / person_alias_persons
--     ... 人物マスタ・人物名義（時期別表記、前後リンク）・共同名義の多対多
--   companies / company_aliases / logos
--     ... 企業マスタ・屋号（前後リンク）・屋号配下の CI バージョン別ロゴ
--   characters / character_aliases
--     ... キャラクターマスタ（全プリキュア統一・series 非依存）と
--         キャラクター名義（話数別表記）。声優のキャスティング情報は
--         credit_block_entries（CHARACTER_VOICE エントリ）に登場している事実を
--         「キャスティング」とみなす運用。
--   precures
--     ... プリキュアの基本属性（変身前後の名義 4 本・誕生日・声優・肌色 HSL/RGB・
--         学校・クラス・家業）。
--   character_relation_kinds / character_family_relations
--     ... キャラクター続柄マスタと家族関係（characters 同士、双方向）。
--         プリキュア以外のキャラ（敵・とりまく人々）でも汎用的に使える。
--   roles / series_role_format_overrides
--     ... 役職マスタ（NORMAL/SERIAL/THEME_SONG/VOICE_CAST/COMPANY_ONLY/LOGO_ONLY）
--         ・シリーズ × 役職ごとの書式上書き（期間管理付き）
--   credits / credit_cards / credit_card_roles / credit_role_blocks /
--   credit_block_entries
--     ... クレジット本体。シリーズ or エピソードに紐付き、OP/ED の 2 種、
--         CARDS（複数枚）or ROLL（巻物）の 2 形式。カード内で役職を tier=1〜9 の
--         最大 9 段、ブロックで役職下のレイアウト（rows×cols）、エントリで実値（人物名義／
--         キャラクター名義／企業名義／ロゴ／歌録音／フリーテキスト）を持つ。
--   episode_theme_songs
--     ... エピソード × 主題歌（OP/ED 各 1、INSERT 複数可）の紐付け。
--         クレジットの THEME_SONG エントリはここから引いてレンダリングする。
-- ===========================================================================

--
-- Table structure for table `persons`
-- 人物マスタ。同一人物の同一性を持たせる単位。表記揺れは person_aliases で管理する。
--
DROP TABLE IF EXISTS `persons`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `persons` (
  `person_id`        int                                                                  NOT NULL AUTO_INCREMENT,
  `family_name`      varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_bin   DEFAULT NULL,
  `given_name`       varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_bin   DEFAULT NULL,
  `full_name`        varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_bin  NOT NULL,
  `full_name_kana`   varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks  DEFAULT NULL,
  -- 本名義：見出し・URL・一覧の行表記に使う名義。NULL なら公開中の名義 → TV 系のクレジットで最後に使われた名義。
  `primary_alias_id` int                                                                  DEFAULT NULL,
  `name_en`          varchar(128)                                                         DEFAULT NULL,
  -- 同姓同名の別人を見分ける添え書き（例: 声優 / 背景美術）。サイトの URL と名乗りに「名前 (添え書き)」の形で添える。
  `disambiguation`   varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks   DEFAULT NULL,
  `birth_year`             smallint unsigned                                              DEFAULT NULL,  -- 生年（西暦。不明は NULL）
  `birth_year_visibility`  varchar(16)                                                    NOT NULL DEFAULT 'PUBLIC',  -- PUBLIC=生成に出す / PRIVATE=出さない（本人スタンス尊重）
  `birth_month`            tinyint unsigned                                               DEFAULT NULL,
  `birth_day`              tinyint unsigned                                               DEFAULT NULL,
  -- 没年月日：年・月・日を別の列で持ち、一部だけ分かっている日付（「2016年」など）も表せる。
  -- 没年がある人物は、人物詳細に没年月日を出し、トップの「今日の記念日」で誕生日に年齢を添えない。
  `death_year`             smallint unsigned                                              DEFAULT NULL,  -- 没年（西暦。存命・不明は NULL）
  `death_month`            tinyint unsigned                                               DEFAULT NULL,
  `death_day`              tinyint unsigned                                               DEFAULT NULL,
  `notes`            text         CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  -- 外部リンク：詳細ページの末尾「外部リンク」セクションにアイコン付きで並ぶ。
  -- official_url は本人の公式サイト、affiliation_url は所属先（事務所・会社・楽団など）のサイトにある本人のプロフィールページ。
  -- link_collection_url はリンク集（lit.link・linktr.ee など）、blog_url はブログ（note・tumblr など）。
  -- x_sub_url は 2 つ目の X アカウント、portfolio_url は作品集のページ（ArtStation・Behance・carrd など）。
  -- wikipedia_url は本人の Wikipedia 記事で、外部リンクの最後に出す。
  `official_url`     varchar(1024) DEFAULT NULL COMMENT '本人の公式サイト URL（詳細ページに外部リンクとして表示）',
  `affiliation_url`  varchar(1024) DEFAULT NULL COMMENT '所属先（事務所・会社・楽団など）のサイトにある本人のプロフィールページ URL',
  `link_collection_url` varchar(1024) DEFAULT NULL COMMENT 'リンク集のページ URL（lit.link・linktr.ee など）',
  `x_url`            varchar(1024) DEFAULT NULL,
  `x_sub_url`        varchar(1024) DEFAULT NULL COMMENT '2 つ目の X (Twitter) プロフィール URL（言語違いなど）',
  `bluesky_url`      varchar(1024) DEFAULT NULL COMMENT 'Bluesky プロフィール URL',
  `instagram_url`    varchar(1024) DEFAULT NULL,
  `youtube_url`      varchar(1024) DEFAULT NULL,
  `blog_url`         varchar(1024) DEFAULT NULL COMMENT 'ブログ URL（note・tumblr など）',
  `pixiv_url`        varchar(1024) DEFAULT NULL COMMENT 'pixiv ユーザーページ URL',
  `portfolio_url`    varchar(1024) DEFAULT NULL COMMENT '作品集のページ URL（ArtStation・Behance・carrd など）',
  `wikipedia_url`    varchar(1024) DEFAULT NULL,
  `created_at`       timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`       timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`       varchar(64)  DEFAULT NULL,
  `updated_by`       varchar(64)  DEFAULT NULL,
  `is_deleted`       tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`person_id`),
  KEY `ix_persons_full_name`      (`full_name`),
  KEY `ix_persons_full_name_kana` (`full_name_kana`),
  KEY `ix_persons_primary_alias`  (`primary_alias_id`),
  CONSTRAINT `fk_persons_primary_alias` FOREIGN KEY (`primary_alias_id`) REFERENCES `person_aliases` (`alias_id`) ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `ck_persons_birth_year_visibility` CHECK (`birth_year_visibility` IN ('PUBLIC','PRIVATE')),
  CONSTRAINT `ck_persons_birth_month`           CHECK (`birth_month` IS NULL OR (`birth_month` BETWEEN 1 AND 12)),
  CONSTRAINT `ck_persons_birth_day`             CHECK (`birth_day`   IS NULL OR (`birth_day`   BETWEEN 1 AND 31)),
  CONSTRAINT `ck_persons_birth_day_needs_month` CHECK (`birth_day` IS NULL OR `birth_month` IS NOT NULL),
  CONSTRAINT `ck_persons_death_month`           CHECK (`death_month` IS NULL OR (`death_month` BETWEEN 1 AND 12)),
  CONSTRAINT `ck_persons_death_day`             CHECK (`death_day`   IS NULL OR (`death_day`   BETWEEN 1 AND 31)),
  CONSTRAINT `ck_persons_death_day_needs_month` CHECK (`death_day` IS NULL OR `death_month` IS NOT NULL),
  CONSTRAINT `ck_persons_death_month_needs_year` CHECK (`death_month` IS NULL OR `death_year` IS NOT NULL)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `entity_sources`
-- 人物・企業・キャラクターのプロフィール（読み・誕生日など）の出典（1 行 = 1 人物・1 企業・1 キャラクターのどれか × 1 ページ）。
-- person_id / company_id / character_id のどれか 1 つだけを持つ。supports はこの出典で裏付ける項目（本文の脚注の番号を付ける所）。
-- source_kind は出典の種類。WEB は page_title がページの <title> のまま、section_title は情報が載っている欄の見出し、
-- publisher は著作権表記の名前、url と checked_on（そのページで確かめた日）が要る。
-- BOOK は page_title が書名（表紙の題の形）、publisher が出版社、published_on が発行日、pages がページ（サイトでは p. を前に付ける）。
--
DROP TABLE IF EXISTS `entity_sources`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `entity_sources` (
  `source_id`      int                                                                 NOT NULL AUTO_INCREMENT,
  `person_id`      int                                                                 DEFAULT NULL,
  `company_id`     int                                                                 DEFAULT NULL,
  `character_id`   int                                                                 DEFAULT NULL,
  `display_order`  smallint unsigned                                                   NOT NULL DEFAULT 0,
  `supports`       set('KANA','BIRTH','DEATH','FOUNDED','DISSOLVED','MEMBERS','SCHOOL','SCHOOL_CLASS','FAMILY_BUSINESS') NOT NULL DEFAULT '' COMMENT 'この出典で裏付ける項目（本文の脚注の番号を付ける所）',
  `source_kind`    enum('WEB','BOOK')                                                  NOT NULL DEFAULT 'WEB' COMMENT '出典の種類（WEB＝Web のページ／BOOK＝本）',
  `page_title`     varchar(512) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL COMMENT 'ページタイトル（<title> のまま）',
  `section_title`  varchar(256) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT '情報が載っている欄の見出し（表記どおり）',
  `pages`          varchar(32)                                                         DEFAULT NULL COMMENT '本のページ（「34」「34-35」。サイトでは p. を前に付ける）',
  `publisher`      varchar(256) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL COMMENT '発行者（著作権表記の名前どおり）',
  `published_on`   date                                                                DEFAULT NULL COMMENT '本の発行日',
  `url`            varchar(1024)                                                       DEFAULT NULL COMMENT '開いたページの URL（WEB のとき必須）',
  `checked_on`     date                                                                DEFAULT NULL COMMENT 'そのページで確かめた日（WEB のとき必須）',
  `notes`          text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`     timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`     timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`     varchar(64) DEFAULT NULL,
  `updated_by`     varchar(64) DEFAULT NULL,
  PRIMARY KEY (`source_id`),
  KEY `ix_entity_sources_person`    (`person_id`, `display_order`),
  KEY `ix_entity_sources_company`   (`company_id`, `display_order`),
  KEY `ix_entity_sources_character` (`character_id`, `display_order`),
  CONSTRAINT `fk_entity_sources_person`    FOREIGN KEY (`person_id`)    REFERENCES `persons`    (`person_id`)    ON DELETE RESTRICT ON UPDATE RESTRICT,
  CONSTRAINT `fk_entity_sources_company`   FOREIGN KEY (`company_id`)   REFERENCES `companies`  (`company_id`)   ON DELETE RESTRICT ON UPDATE RESTRICT,
  CONSTRAINT `fk_entity_sources_character` FOREIGN KEY (`character_id`) REFERENCES `characters` (`character_id`) ON DELETE RESTRICT ON UPDATE RESTRICT,
  CONSTRAINT `ck_entity_sources_target`    CHECK (((`person_id` IS NOT NULL) + (`company_id` IS NOT NULL) + (`character_id` IS NOT NULL)) = 1),
  CONSTRAINT `ck_entity_sources_web`       CHECK ((`source_kind` <> 'WEB') OR (`url` IS NOT NULL AND `checked_on` IS NOT NULL))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='人物・企業・キャラクターのプロフィールの出典（Web のページ・本）';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `person_notable_works`
-- 人物のプリキュア以外の代表作（1 行 = 1 人物 × 1 作品 × 1 役職）。作品名・役職はテキスト。
-- official_url はサイトでリンクする作品の公式サイト。閉鎖済みでアーカイブに残る公式サイトで確かめたときは
-- アーカイブの URL を入れて official_url_is_archive = 1。source_url は裏取りに使ったスタッフ表（内部用）。
--
DROP TABLE IF EXISTS `person_notable_works`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `person_notable_works` (
  `work_id`                  int                                                                 NOT NULL AUTO_INCREMENT,
  `person_id`                int                                                                 NOT NULL,
  `display_order`            smallint unsigned                                                   NOT NULL DEFAULT 0,
  `work_title`               varchar(256) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `role_label`               varchar(64)  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `year_from`                smallint unsigned DEFAULT NULL,
  `year_to`                  smallint unsigned DEFAULT NULL,
  `official_url`             varchar(1024) DEFAULT NULL COMMENT '作品の公式サイト（サイトでリンクする先）',
  `official_url_is_archive`  tinyint(1) NOT NULL DEFAULT 0 COMMENT '1 なら official_url は閉鎖済み公式サイトのアーカイブ',
  `source_url`               varchar(1024) DEFAULT NULL COMMENT '裏取りに使ったスタッフ表のページ（内部用）',
  `notes`                    text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`               timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`               timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`               varchar(64) DEFAULT NULL,
  `updated_by`               varchar(64) DEFAULT NULL,
  PRIMARY KEY (`work_id`),
  KEY `ix_person_notable_works_person` (`person_id`, `display_order`),
  CONSTRAINT `fk_person_notable_works_person` FOREIGN KEY (`person_id`) REFERENCES `persons` (`person_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `ck_person_notable_works_years`  CHECK (`year_to` IS NULL OR (`year_from` IS NOT NULL AND `year_from` <= `year_to`)),
  CONSTRAINT `ck_person_notable_works_archive` CHECK (`official_url_is_archive` IN (0, 1))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='人物のプリキュア以外の代表作';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `person_positions`
-- 人物の役職履歴（会社での役職の移り変わり）。1 行 = 1 回の異動。effective_date が NULL なら日付不明（サイトは「？」）。
-- company_id はその役職の会社（任意。サイトの見出しに会社名を添える）。source_url は裏取りに使った発表のページ（内部用）。
--
DROP TABLE IF EXISTS `person_positions`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE。再実行しても副作用は無い。
-- =====================================================================

CREATE TABLE `person_positions` (
  `position_id`     int                                                                 NOT NULL AUTO_INCREMENT,
  `person_id`       int                                                                 NOT NULL,
  `company_id`      int                                                                 DEFAULT NULL COMMENT 'その役職の会社（companies.company_id）',
  `display_order`   smallint unsigned                                                   NOT NULL DEFAULT 0,
  `effective_date`  date                                                                DEFAULT NULL COMMENT '異動日。NULL は日付不明',
  `position_text`   varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL COMMENT '役職（発表の表記どおり）',
  `source_url`      varchar(1024) DEFAULT NULL COMMENT '裏取りに使った発表のページ（内部用）',
  `notes`           text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`      timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`      timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`      varchar(64) DEFAULT NULL,
  `updated_by`      varchar(64) DEFAULT NULL,
  PRIMARY KEY (`position_id`),
  KEY `ix_person_positions_person` (`person_id`, `display_order`),
  KEY `ix_person_positions_company` (`company_id`),
  CONSTRAINT `fk_person_positions_person`  FOREIGN KEY (`person_id`)  REFERENCES `persons`   (`person_id`)  ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_person_positions_company` FOREIGN KEY (`company_id`) REFERENCES `companies` (`company_id`) ON DELETE SET NULL ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='人物の役職履歴（会社での役職の移り変わり）';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `person_aliases`
-- 人物の名義（表記）マスタ。改名時は predecessor_alias_id / successor_alias_id で
-- 前後リンクし、データ的に同一人物の表記履歴を辿れる。
--
DROP TABLE IF EXISTS `person_aliases`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `person_aliases` (
  `alias_id`              int                                                                 NOT NULL AUTO_INCREMENT,
  `name`                  varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_bin NOT NULL,
  `name_kana`             varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `name_en`               varchar(128) DEFAULT NULL,
  -- 表示用上書き文字列。ユニット名義などで定形外の長い表記が必要なケース用。
  -- 非 NULL のときアプリ側の表示ロジックは name より優先してこの値を使う。
  `display_text_override` varchar(1024) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_bin DEFAULT NULL,
  `predecessor_alias_id`  int          DEFAULT NULL,
  `successor_alias_id`    int          DEFAULT NULL,
  `valid_from`            date         DEFAULT NULL,
  `valid_to`              date         DEFAULT NULL,
  `notes`                 text         CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`            timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`            timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`            varchar(64)  DEFAULT NULL,
  `updated_by`            varchar(64)  DEFAULT NULL,
  `is_deleted`            tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`alias_id`),
  KEY `ix_person_aliases_name`         (`name`),
  KEY `ix_person_aliases_name_kana`    (`name_kana`),
  KEY `ix_person_aliases_predecessor`  (`predecessor_alias_id`),
  KEY `ix_person_aliases_successor`    (`successor_alias_id`),
  CONSTRAINT `fk_person_aliases_predecessor` FOREIGN KEY (`predecessor_alias_id`) REFERENCES `person_aliases` (`alias_id`) ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_person_aliases_successor`   FOREIGN KEY (`successor_alias_id`)   REFERENCES `person_aliases` (`alias_id`) ON DELETE SET NULL ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `person_alias_persons`
-- 名義 ⇄ 人物の多対多。通常 1 alias = 1 person。共同名義（稀）のみ複数行が立つ。
--
DROP TABLE IF EXISTS `person_alias_persons`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `person_alias_persons` (
  `alias_id`   int             NOT NULL,
  `person_id`  int             NOT NULL,
  `person_seq` tinyint unsigned NOT NULL DEFAULT '1',
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  PRIMARY KEY (`alias_id`,`person_id`),
  UNIQUE KEY `uq_pap_alias_seq` (`alias_id`,`person_seq`),
  KEY `ix_pap_person` (`person_id`),
  CONSTRAINT `fk_pap_alias`  FOREIGN KEY (`alias_id`)  REFERENCES `person_aliases` (`alias_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_pap_person` FOREIGN KEY (`person_id`) REFERENCES `persons`        (`person_id`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `companies`
-- 企業マスタ。分社化等で別企業として登録する場合は新規レコードを立て、
-- company_aliases 側の前後リンクで系譜を辿る。
--
DROP TABLE IF EXISTS `companies`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `companies` (
  `company_id`      int                                                                 NOT NULL AUTO_INCREMENT,
  `name`            varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `name_kana`       varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `name_en`         varchar(128) DEFAULT NULL,
  `founded_date`    date         DEFAULT NULL,
  `dissolved_date`  date         DEFAULT NULL,
  `notes`           text         CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  -- 外部リンク：詳細ページの末尾「外部リンク」セクションにアイコン付きで並ぶ。
  -- link_collection_url はリンク集、blog_url はブログ、x_sub_url は 2 つ目の X アカウント、portfolio_url は作品集のページ。
  -- wikipedia_url は企業の Wikipedia 記事で、外部リンクの最後に出す。
  `official_url`    varchar(1024) DEFAULT NULL,
  `link_collection_url` varchar(1024) DEFAULT NULL COMMENT 'リンク集のページ URL（lit.link・linktr.ee など）',
  `x_url`           varchar(1024) DEFAULT NULL,
  `x_sub_url`       varchar(1024) DEFAULT NULL COMMENT '2 つ目の X (Twitter) アカウント URL（言語違いなど）',
  `bluesky_url`     varchar(1024) DEFAULT NULL COMMENT 'Bluesky アカウント URL',
  `instagram_url`   varchar(1024) DEFAULT NULL,
  `youtube_url`     varchar(1024) DEFAULT NULL,
  `blog_url`        varchar(1024) DEFAULT NULL COMMENT 'ブログ URL（note など）',
  `pixiv_url`       varchar(1024) DEFAULT NULL COMMENT 'pixiv ユーザーページ URL',
  `portfolio_url`   varchar(1024) DEFAULT NULL COMMENT '作品集のページ URL（ArtStation・Behance など）',
  `wikipedia_url`   varchar(1024) DEFAULT NULL,
  `created_at`      timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`      timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`      varchar(64)  DEFAULT NULL,
  `updated_by`      varchar(64)  DEFAULT NULL,
  `is_deleted`      tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`company_id`),
  KEY `ix_companies_name`      (`name`),
  KEY `ix_companies_name_kana` (`name_kana`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `company_aliases`
-- 企業の名義（屋号）マスタ。同じ企業の屋号変更・社名変更で前後の屋号を辿れるよう
-- predecessor_alias_id / successor_alias_id を持つ（FK は自テーブルへの自参照）。
-- 別企業どうしの系譜（分社化・合併など）と所属は company_relations で持つ。
-- is_official_name = 1 は正式名（社名）の名義。前身・後継と有効期間でたどって企業詳細の「商号履歴」に出す。
--
DROP TABLE IF EXISTS `company_aliases`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `company_aliases` (
  `alias_id`              int                                                                 NOT NULL AUTO_INCREMENT,
  `company_id`            int                                                                 NOT NULL,
  `name`                  varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `name_kana`             varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `name_en`               varchar(128) DEFAULT NULL,
  `is_official_name`      tinyint NOT NULL DEFAULT 0 COMMENT '1 なら正式名（社名）の名義。企業詳細の商号履歴に出す',
  `display_text_override` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT 'クレジットでの表記（会社・ロゴのエントリ）。NULL は名義の名前で出す',
  `credit_small_suffix`   varchar(64)  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT 'クレジットの表記の末尾のうち画面で小さめの字で出ている部分。NULL は名前全体をそのまま出す',
  `predecessor_alias_id`  int          DEFAULT NULL,
  `successor_alias_id`    int          DEFAULT NULL,
  `valid_from`            date         DEFAULT NULL,
  `valid_to`              date         DEFAULT NULL,
  `notes`                 text         CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`            timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`            timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`            varchar(64)  DEFAULT NULL,
  `updated_by`            varchar(64)  DEFAULT NULL,
  `is_deleted`            tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`alias_id`),
  KEY `ix_company_aliases_company`     (`company_id`),
  KEY `ix_company_aliases_name`        (`name`),
  KEY `ix_company_aliases_predecessor` (`predecessor_alias_id`),
  KEY `ix_company_aliases_successor`   (`successor_alias_id`),
  CONSTRAINT `fk_company_aliases_company`     FOREIGN KEY (`company_id`)           REFERENCES `companies`       (`company_id`) ON DELETE CASCADE   ON UPDATE CASCADE,
  CONSTRAINT `fk_company_aliases_predecessor` FOREIGN KEY (`predecessor_alias_id`) REFERENCES `company_aliases` (`alias_id`)   ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_company_aliases_successor`   FOREIGN KEY (`successor_alias_id`)   REFERENCES `company_aliases` (`alias_id`)   ON DELETE SET NULL ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `company_relations`
-- 企業・団体どうしの関係。PARENT は from が親・to が子（子会社・部署・編集部・雑誌など）、
-- SUCCESSOR は from の事業を to が引き継いだ（会社分割・合併・事業譲渡など、別法人どうしの系譜）。
-- 同じ会社の改名は company_aliases の predecessor / successor で持ち、ここには入れない。
--
DROP TABLE IF EXISTS `company_relations`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `company_relations` (
  `relation_id`      int                                                                NOT NULL AUTO_INCREMENT,
  `from_company_id`  int                                                                NOT NULL,
  `to_company_id`    int                                                                NOT NULL,
  `relation_kind`    enum('PARENT','SUCCESSOR')                                         NOT NULL,
  `relation_label`   varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `valid_from`       date DEFAULT NULL,
  `valid_to`         date DEFAULT NULL,
  `notes`            text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`       timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`       timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`       varchar(64) DEFAULT NULL,
  `updated_by`       varchar(64) DEFAULT NULL,
  PRIMARY KEY (`relation_id`),
  UNIQUE KEY `uq_company_relations` (`from_company_id`, `to_company_id`, `relation_kind`, `valid_from`),
  KEY `ix_company_relations_to` (`to_company_id`),
  CONSTRAINT `fk_company_relations_from` FOREIGN KEY (`from_company_id`) REFERENCES `companies` (`company_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_company_relations_to`   FOREIGN KEY (`to_company_id`)   REFERENCES `companies` (`company_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `ck_company_relations_period`   CHECK (`valid_from` IS NULL OR `valid_to` IS NULL OR `valid_from` <= `valid_to`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='企業・団体どうしの関係（所属・事業の引き継ぎ）';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `logos`
-- 屋号配下の CI バージョン別ロゴ。クレジット中で entry が指す対象は
-- 屋号（company_alias）か、特定 CI バージョンのロゴ（logo）かのいずれか。
--
DROP TABLE IF EXISTS `logos`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `logos` (
  `logo_id`           int                                                                NOT NULL AUTO_INCREMENT,
  `company_alias_id`  int                                                                NOT NULL,
  `ci_version_label`  varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `valid_from`        date  DEFAULT NULL,
  `valid_to`          date  DEFAULT NULL,
  `description`       varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `notes`             text  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`        timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`        timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`        varchar(64)  DEFAULT NULL,
  `updated_by`        varchar(64)  DEFAULT NULL,
  `is_deleted`        tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`logo_id`),
  UNIQUE KEY `uq_logos_alias_ci` (`company_alias_id`,`ci_version_label`),
  CONSTRAINT `fk_logos_company_alias` FOREIGN KEY (`company_alias_id`) REFERENCES `company_aliases` (`alias_id`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `character_kinds`
-- キャラクター区分マスタ。
-- 「プリキュア / 仲間たち / 敵 / とりまく人々」の 4 類型を保持する。
-- 運用者が後から類型を追加・改名できるよう独立テーブル化されている。
--
DROP TABLE IF EXISTS `character_kinds`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `character_kinds` (
  `character_kind` varchar(32)                                                       NOT NULL,
  `name_ja`        varchar(64)  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `name_en`        varchar(64)                                                         DEFAULT NULL,
  `display_order`  tinyint unsigned                                                    DEFAULT NULL,
  `notes`          text         CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`     timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`     timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`     varchar(64)  DEFAULT NULL,
  `updated_by`     varchar(64)  DEFAULT NULL,
  PRIMARY KEY (`character_kind`),
  UNIQUE KEY `uq_character_kinds_display_order` (`display_order`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- character_kinds の初期データ。プリキュア作品の典型的な人物分類 4 類型。
-- 業務側で必要があれば後から追加・並べ替えできる。
--
LOCK TABLES `character_kinds` WRITE;
INSERT INTO `character_kinds` (`character_kind`,`name_ja`,`name_en`,`display_order`) VALUES
  ('PRECURE',    'プリキュア',     'Precure',                10),
  ('ALLY',       '仲間たち',       'Allies',                 20),
  ('VILLAIN',    '敵',             'Villains',               30),
  ('SUPPORTING', 'とりまく人々',   'Supporting Characters',  40);
UNLOCK TABLES;

--
-- Table structure for table `characters`
-- キャラクターマスタ。全プリキュアを通じて統一的に管理（series_id は持たない）。
-- All Stars・春映画・コラボ等でシリーズをまたいで再登場するキャラは同一行を共有する。
-- character_kind は character_kinds マスタを参照する FK。
-- 区分は PRECURE / ALLY / VILLAIN / SUPPORTING の 4 類型。
--
DROP TABLE IF EXISTS `characters`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `characters` (
  `character_id`    int                                                                 NOT NULL AUTO_INCREMENT,
  `name`            varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `name_kana`       varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `name_en`         varchar(128) DEFAULT NULL,
  `character_kind`  varchar(32)                                                          NOT NULL DEFAULT 'PRECURE',
  `birth_year`            smallint unsigned                                              DEFAULT NULL,  -- 生年（西暦。不明は NULL）
  `birth_year_visibility` varchar(16)                                                    NOT NULL DEFAULT 'PUBLIC',  -- PUBLIC=生成に出す / PRIVATE=出さない
  `birth_month`           tinyint unsigned                                               DEFAULT NULL,
  `birth_day`             tinyint unsigned                                               DEFAULT NULL,
  `notes`           text  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  -- 外部リンク：official_url は詳細ページに公式ページとして出す。
  -- wikipedia_url は内部メモとして保持するだけで、サイト UI からはリンクしない。
  `official_url`    varchar(1024) DEFAULT NULL,
  `wikipedia_url`   varchar(1024) DEFAULT NULL,
  -- 個別ページを持つか。1 = /characters/{名前}/ を持つ、0 = 最初に登場した作品の「その他のキャラクター」のページ
  -- （/characters/guests/{作品}/）にまとめる。サイトはこの印だけで決める。
  `has_own_page`    tinyint(1) NOT NULL DEFAULT 1,
  `created_at`      timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`      timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`      varchar(64)  DEFAULT NULL,
  `updated_by`      varchar(64)  DEFAULT NULL,
  `is_deleted`      tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`character_id`),
  KEY `ix_characters_name`      (`name`),
  KEY `ix_characters_name_kana` (`name_kana`),
  KEY `ix_characters_kind`      (`character_kind`),
  CONSTRAINT `fk_characters_kind` FOREIGN KEY (`character_kind`) REFERENCES `character_kinds` (`character_kind`) ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `ck_characters_birth_year_visibility` CHECK (`birth_year_visibility` IN ('PUBLIC','PRIVATE')),
  CONSTRAINT `ck_characters_birth_month`           CHECK (`birth_month` IS NULL OR (`birth_month` BETWEEN 1 AND 12)),
  CONSTRAINT `ck_characters_birth_day`             CHECK (`birth_day`   IS NULL OR (`birth_day`   BETWEEN 1 AND 31)),
  CONSTRAINT `ck_characters_birth_day_needs_month` CHECK (`birth_day` IS NULL OR `birth_month` IS NOT NULL)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `character_aliases`
-- キャラクターの名義（表記）マスタ。話数・状況による表記揺れを記録する。
-- 例: "キュアブラック" / "ブラック" / "美墨なぎさ" / "ふたりはプリキュア　なぎさ"。
--
DROP TABLE IF EXISTS `character_aliases`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `character_aliases` (
  `alias_id`     int                                                                  NOT NULL AUTO_INCREMENT,
  `character_id` int                                                                  NOT NULL,
  `name`         varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks  NOT NULL,
  `name_kana`    varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks  DEFAULT NULL,
  `name_en`      varchar(128) DEFAULT NULL,
  -- alias 自体は時系列情報を持たず、表記揺れごとに別 alias 行として並存させる運用。
  -- 声優キャスティングの所在は credit_block_entries の CHARACTER_VOICE エントリ
  -- （実際にクレジットされた事実）として表現する（ノンクレ除いて、その役柄でクレジット
  -- されている＝キャスティング、という業務ルール）。
  `notes`        text  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`   timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`   timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`   varchar(64)  DEFAULT NULL,
  `updated_by`   varchar(64)  DEFAULT NULL,
  `is_deleted`   tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`alias_id`),
  KEY `ix_character_aliases_character` (`character_id`),
  KEY `ix_character_aliases_name`      (`name`),
  CONSTRAINT `fk_character_aliases_character` FOREIGN KEY (`character_id`) REFERENCES `characters` (`character_id`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `character_relation_kinds`
-- キャラクター続柄マスタ。「自分から見た続柄」を表すコード（FATHER / MOTHER /
-- BROTHER_OLDER / SISTER_YOUNGER / GRANDMOTHER 等）を持ち、family_relations から参照される。
--
DROP TABLE IF EXISTS `character_relation_kinds`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `character_relation_kinds` (
  `relation_code`   varchar(32)  CHARACTER SET utf8mb4 COLLATE utf8mb4_bin       NOT NULL,
  `name_ja`         varchar(64)  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `name_en`         varchar(64)  DEFAULT NULL,
  `display_order`   tinyint unsigned DEFAULT NULL,
  `notes`           text         CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`      timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`      timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`      varchar(64)  DEFAULT NULL,
  `updated_by`      varchar(64)  DEFAULT NULL,
  PRIMARY KEY (`relation_code`),
  UNIQUE KEY `uq_character_relation_kinds_display_order` (`display_order`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

-- character_relation_kinds の初期データ。プリキュア作品で頻出する続柄を網羅。
-- 業務側で必要があれば後から追加・並べ替え可能（display_order は 10 単位飛び番）。
LOCK TABLES `character_relation_kinds` WRITE;
INSERT INTO `character_relation_kinds` (`relation_code`,`name_ja`,`name_en`,`display_order`) VALUES
  ('FATHER',         '父',           'Father',                 10),
  ('MOTHER',         '母',           'Mother',                 20),
  ('BROTHER_OLDER',  '兄',           'Older Brother',          30),
  ('BROTHER_YOUNGER','弟',           'Younger Brother',        40),
  ('SISTER_OLDER',   '姉',           'Older Sister',           50),
  ('SISTER_YOUNGER', '妹',           'Younger Sister',         60),
  ('GRANDFATHER',    '祖父',         'Grandfather',            70),
  ('GRANDMOTHER',    '祖母',         'Grandmother',            80),
  ('UNCLE',          '叔父・伯父',   'Uncle',                  90),
  ('AUNT',           '叔母・伯母',   'Aunt',                  100),
  ('COUSIN',         'いとこ',       'Cousin',                110),
  ('PET',            'ペット',       'Pet',                   120),
  ('OTHER_FAMILY',   'その他家族',   'Other Family Member',   130);
UNLOCK TABLES;

--
-- Table structure for table `character_family_relations`
-- キャラクター ⇄ キャラクターの続柄関係（汎用、プリキュア以外でも使える）。
-- 1 行が「character_id から見た related_character_id の続柄」を表す。
-- 双方向で完全表現するときは、A→B（FATHER）と B→A（SISTER_YOUNGER 等）の 2 行を
-- 立てる運用（自動補完はトリガでは行わず、UI 側の明示操作に委ねる）。
--
DROP TABLE IF EXISTS `character_family_relations`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `character_family_relations` (
  `character_id`         int             NOT NULL,
  `related_character_id` int             NOT NULL,
  `relation_code`        varchar(32)  CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `display_order`        tinyint unsigned DEFAULT NULL,
  `notes`                text            CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`           timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`           timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`           varchar(64)     DEFAULT NULL,
  `updated_by`           varchar(64)     DEFAULT NULL,
  PRIMARY KEY (`character_id`,`related_character_id`,`relation_code`),
  KEY `ix_cfr_related`        (`related_character_id`),
  KEY `ix_cfr_relation_code`  (`relation_code`),
  CONSTRAINT `fk_cfr_character`     FOREIGN KEY (`character_id`)         REFERENCES `characters`             (`character_id`)  ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_cfr_related`       FOREIGN KEY (`related_character_id`) REFERENCES `characters`             (`character_id`)  ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_cfr_relation_kind` FOREIGN KEY (`relation_code`)        REFERENCES `character_relation_kinds`(`relation_code`) ON DELETE RESTRICT ON UPDATE CASCADE
  -- 自己参照禁止（character_id = related_character_id）。MySQL 8.0.16+ では「FK の参照
  -- アクション（CASCADE 等）で使う列を CHECK 制約から参照できない」(Error 3823) という制約があり、
  -- character_id / related_character_id がいずれも fk_cfr_character / fk_cfr_related の
  -- ON DELETE CASCADE / ON UPDATE CASCADE で使われている本表では CHECK が定義不能なため、
  -- 本テーブル直後の BEFORE INSERT / BEFORE UPDATE トリガ tr_cfr_check_no_self_bi / _bu で
  -- INSERT/UPDATE 時点に SIGNAL する方式で担保する（precures の character_id 整合性検証と
  -- 同じ運用パターン）。
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Triggers for table `character_family_relations`
-- 自己参照禁止（character_id = related_character_id）を SIGNAL で強制する。
-- CHECK 制約で表現できない MySQL 8.0 の制約（Error 3823）を回避するため、
-- precures の character_id 整合性検証と同じトリガパターンを採用。
--
DROP TRIGGER IF EXISTS `tr_cfr_check_no_self_bi`;
DROP TRIGGER IF EXISTS `tr_cfr_check_no_self_bu`;

DELIMITER ;;
CREATE TRIGGER `tr_cfr_check_no_self_bi` BEFORE INSERT ON `character_family_relations`
FOR EACH ROW
BEGIN
  IF NEW.character_id = NEW.related_character_id THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'character_family_relations: character_id and related_character_id must differ (self-relation forbidden)';
  END IF;
END;;
CREATE TRIGGER `tr_cfr_check_no_self_bu` BEFORE UPDATE ON `character_family_relations`
FOR EACH ROW
BEGIN
  IF NEW.character_id = NEW.related_character_id THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'character_family_relations: character_id and related_character_id must differ (self-relation forbidden)';
  END IF;
END;;
DELIMITER ;

--
-- Table structure for table `precures`
-- プリキュア本体マスタ。1 行 = 1 プリキュア。
-- 名義は character_aliases を参照する 4 本の FK で表現する：
--   pre_transform_alias_id ... 変身前（必須、例: 美墨なぎさ）
--   transform_alias_id     ... 変身後（必須、例: キュアブラック）
--   transform2_alias_id    ... 変身後 2（任意、強化形態など）
--   alt_form_alias_id      ... 別形態（任意）
-- これら 4 本の alias が指す character_id は同一でなければならない（変身前後で
-- 別キャラ扱いにするレギュラー枠は無いという業務ルール）。MySQL 8.0 の制約で
-- CHECK から別テーブルを参照できないため、整合性は BEFORE INSERT/UPDATE
-- トリガ tr_precures_check_character_bi / _bu で SIGNAL する方式で担保する。
--
-- 肌色は HSL（H 0-360 / S 0-100 / L 0-100）と RGB（R/G/B 0-255）の両方を持つ。
-- GUI 側で「HSL から復元した色」「RGB から復元した色」を並べて表示し、両者の
-- 整合性（CIE76 ΔE）を画面上で目視確認できる設計。
--
DROP TABLE IF EXISTS `precures`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `precures` (
  `precure_id`             int                NOT NULL AUTO_INCREMENT,
  `pre_transform_alias_id` int                NOT NULL,
  `transform_alias_id`     int                NOT NULL,
  `transform2_alias_id`    int                DEFAULT NULL,
  `alt_form_alias_id`      int                DEFAULT NULL,
  `counts_only_when_transformed` tinyint(1)   NOT NULL DEFAULT '0',  -- 1=作品単位の作品のプリキュアの欄で、その作品の series_precures に行がある作品（変身した作品）でだけ数える（キュアモフルン）
  `voice_actor_person_id`  int                DEFAULT NULL,
  `key_color`              char(7)            DEFAULT NULL,  -- シリーズ一覧プリキュアバッジの地色（#RRGGBB、NULL=未設定）
  `key_color_gradient`     varchar(512)       DEFAULT NULL,  -- キーカラーのグラデーション（「#RRGGBB 位置%」をカンマでつないだ左から右への色の並び、NULL=1 色のキーカラーだけ）
  `skin_color_h`           smallint unsigned  DEFAULT NULL,
  `skin_color_s`           tinyint unsigned   DEFAULT NULL,
  `skin_color_l`           tinyint unsigned   DEFAULT NULL,
  `skin_color_r`           tinyint unsigned   DEFAULT NULL,
  `skin_color_g`           tinyint unsigned   DEFAULT NULL,
  `skin_color_b`           tinyint unsigned   DEFAULT NULL,
  `school`                 varchar(128)       CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `school_class`           varchar(64)        CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `family_business`        varchar(255)       CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `notes`                  text               CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`             timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`             timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`             varchar(64)        DEFAULT NULL,
  `updated_by`             varchar(64)        DEFAULT NULL,
  `is_deleted`             tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`precure_id`),
  UNIQUE KEY `uq_precures_transform_alias`     (`transform_alias_id`),
  KEY `ix_precures_pre_transform_alias`        (`pre_transform_alias_id`),
  KEY `ix_precures_transform2_alias`           (`transform2_alias_id`),
  KEY `ix_precures_alt_form_alias`             (`alt_form_alias_id`),
  KEY `ix_precures_voice_actor`                (`voice_actor_person_id`),
  CONSTRAINT `fk_precures_pre_transform`  FOREIGN KEY (`pre_transform_alias_id`) REFERENCES `character_aliases` (`alias_id`)  ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_precures_transform`      FOREIGN KEY (`transform_alias_id`)     REFERENCES `character_aliases` (`alias_id`)  ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_precures_transform2`     FOREIGN KEY (`transform2_alias_id`)    REFERENCES `character_aliases` (`alias_id`)  ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_precures_alt_form`       FOREIGN KEY (`alt_form_alias_id`)      REFERENCES `character_aliases` (`alias_id`)  ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_precures_voice_actor`    FOREIGN KEY (`voice_actor_person_id`)  REFERENCES `persons`           (`person_id`) ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `ck_precures_key_color`      CHECK (`key_color`  IS NULL OR (`key_color`  REGEXP '^#[0-9A-Fa-f]{6}$')),
  CONSTRAINT `ck_precures_key_color_gradient` CHECK (`key_color_gradient` IS NULL OR (`key_color_gradient` REGEXP '^#[0-9A-Fa-f]{6} [0-9]{1,3}%(, #[0-9A-Fa-f]{6} [0-9]{1,3}%)+$')),
  CONSTRAINT `ck_precures_skin_h`         CHECK (`skin_color_h` IS NULL OR (`skin_color_h` BETWEEN 0 AND 360)),
  CONSTRAINT `ck_precures_skin_s`         CHECK (`skin_color_s` IS NULL OR (`skin_color_s` BETWEEN 0 AND 100)),
  CONSTRAINT `ck_precures_skin_l`         CHECK (`skin_color_l` IS NULL OR (`skin_color_l` BETWEEN 0 AND 100))
  -- skin_color_r / _g / _b は TINYINT UNSIGNED の型範囲が 0-255 と一致するため CHECK 不要。
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Triggers for table `precures`
-- 「変身前 / 変身後 / 変身後 2 / 別形態」の 4 alias が指す character_id が
-- すべて同一であることを INSERT / UPDATE のたびに検証する。NULL 列はスキップ。
-- MySQL 8.0 では CHECK 制約から別テーブル参照ができないため、トリガで SIGNAL。
--
DROP TRIGGER IF EXISTS `tr_precures_check_character_bi`;
DROP TRIGGER IF EXISTS `tr_precures_check_character_bu`;

DELIMITER ;;
CREATE TRIGGER `tr_precures_check_character_bi` BEFORE INSERT ON `precures`
FOR EACH ROW
BEGIN
  DECLARE c_pre   INT DEFAULT NULL;
  DECLARE c_main  INT DEFAULT NULL;
  DECLARE c_main2 INT DEFAULT NULL;
  DECLARE c_alt   INT DEFAULT NULL;
  SELECT character_id INTO c_pre   FROM character_aliases WHERE alias_id = NEW.pre_transform_alias_id;
  SELECT character_id INTO c_main  FROM character_aliases WHERE alias_id = NEW.transform_alias_id;
  IF NEW.transform2_alias_id IS NOT NULL THEN
    SELECT character_id INTO c_main2 FROM character_aliases WHERE alias_id = NEW.transform2_alias_id;
    IF c_main2 <> c_pre THEN
      SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'precures: transform2_alias_id must point to the same character as pre_transform_alias_id';
    END IF;
  END IF;
  IF NEW.alt_form_alias_id IS NOT NULL THEN
    SELECT character_id INTO c_alt FROM character_aliases WHERE alias_id = NEW.alt_form_alias_id;
    IF c_alt <> c_pre THEN
      SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'precures: alt_form_alias_id must point to the same character as pre_transform_alias_id';
    END IF;
  END IF;
  IF c_main <> c_pre THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'precures: transform_alias_id must point to the same character as pre_transform_alias_id';
  END IF;
END;;
CREATE TRIGGER `tr_precures_check_character_bu` BEFORE UPDATE ON `precures`
FOR EACH ROW
BEGIN
  DECLARE c_pre   INT DEFAULT NULL;
  DECLARE c_main  INT DEFAULT NULL;
  DECLARE c_main2 INT DEFAULT NULL;
  DECLARE c_alt   INT DEFAULT NULL;
  SELECT character_id INTO c_pre   FROM character_aliases WHERE alias_id = NEW.pre_transform_alias_id;
  SELECT character_id INTO c_main  FROM character_aliases WHERE alias_id = NEW.transform_alias_id;
  IF NEW.transform2_alias_id IS NOT NULL THEN
    SELECT character_id INTO c_main2 FROM character_aliases WHERE alias_id = NEW.transform2_alias_id;
    IF c_main2 <> c_pre THEN
      SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'precures: transform2_alias_id must point to the same character as pre_transform_alias_id';
    END IF;
  END IF;
  IF NEW.alt_form_alias_id IS NOT NULL THEN
    SELECT character_id INTO c_alt FROM character_aliases WHERE alias_id = NEW.alt_form_alias_id;
    IF c_alt <> c_pre THEN
      SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'precures: alt_form_alias_id must point to the same character as pre_transform_alias_id';
    END IF;
  END IF;
  IF c_main <> c_pre THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'precures: transform_alias_id must point to the same character as pre_transform_alias_id';
  END IF;
END;;
DELIMITER ;

--
-- Table structure for table `series_precures`
-- シリーズとプリキュアの多対多関連テーブル。1 プリキュアが複数シリーズに渡って
-- レギュラー出演するケース（クロスオーバー映画でのレギュラー扱い、続編シリーズで
-- 引き続き登場、変身前の姿で出てきて変身しない出演 等）に対応するため、純粋な
-- 多対多関連テーブルとして設計する。precures テーブル側に series_id 列は持たない。
--
-- display_order は同シリーズ内のプリキュア並び順（0 始まり、昇順表示、デフォルト 0）。
-- 同値時は precure_id 昇順でタイブレーク。複数プリキュアが居る作品で「主役 → サブ」の
-- 順序を明示的に制御する用途。
--

DROP TABLE IF EXISTS `series_precures`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `series_precures` (
  `series_id`     int                NOT NULL,
  `precure_id`    int                NOT NULL,
  `display_order` tinyint unsigned   NOT NULL DEFAULT 0,
  `created_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`    varchar(64)        DEFAULT NULL,
  `updated_by`    varchar(64)        DEFAULT NULL,
  PRIMARY KEY (`series_id`, `precure_id`),
  KEY `ix_series_precures_precure` (`precure_id`),
  CONSTRAINT `fk_series_precures_series`
    FOREIGN KEY (`series_id`)  REFERENCES `series`   (`series_id`)
    ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_series_precures_precure`
    FOREIGN KEY (`precure_id`) REFERENCES `precures` (`precure_id`)
    ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `roles`
-- クレジット内の役職マスタ。role_format_kind により entry の取り回しが変わる。
--   NORMAL       … 役職: 名義列（脚本／演出／作画監督 等）
--   SERIAL       … 連載。書式テンプレートは role_templates テーブルで持つ
--   THEME_SONG   … 主題歌。entry が song_recording を持つ
--   VOICE_CAST   … 声の出演。entry がキャラクター名義 + 人物名義のペアを持つ
--   COMPANY_ONLY … 企業のみが並ぶ役職（制作著作・製作協力・レーベル等）
--   LOGO_ONLY    … ロゴのみが並ぶ役職
--   NOTICE       … 表記のみの役職（著作権表記・映画のタイトルカード等）。クレジットに表示はするが、
--                  人物・企業の関与には数えず、役職詳細ページも作らない
-- 書式テンプレートは role_templates テーブルで持つ。
--
DROP TABLE IF EXISTS `roles`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `roles` (
  `role_code`               varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `name_ja`                 varchar(64)  NOT NULL,
  `name_en`                 varchar(64)  DEFAULT NULL,
  `role_format_kind`        enum('NORMAL','SERIAL','THEME_SONG','VOICE_CAST','COMPANY_ONLY','LOGO_ONLY','NOTICE') NOT NULL DEFAULT 'NORMAL',
  -- 音楽クレジットの区分。NULL は本編クレジットだけで使う役職。
  -- WRITING=作詞・作曲・編曲 / PERFORMANCE=演奏・コーラス等 / RECORDING=レコーディング / RELEASE=音盤製作。
  `music_credit_group`      enum('WRITING','PERFORMANCE','RECORDING','RELEASE') DEFAULT NULL,
  `display_order`           smallint unsigned DEFAULT NULL,
  -- HTML クレジット階層描画で左カラム（役職名）を表示するかの制御フラグ。
  -- 0=表示（既定）、1=非表示。
  -- 例：LABEL 役職は屋号だけを主題歌セクション末尾に並べて表示したいケースで 1 にする。
  -- 集計（CreditInvolvementIndex / 役職別ランキング / 企業関与一覧）には影響せず、
  -- 純粋に表示テンプレ側でのみ役職名カラムを抑止する。
  `hide_role_name_in_credit` tinyint NOT NULL DEFAULT '0',
  `notes`                   text  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`              timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`              timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`              varchar(64)  DEFAULT NULL,
  `updated_by`              varchar(64)  DEFAULT NULL,
  PRIMARY KEY (`role_code`),
  UNIQUE KEY `uq_roles_display_order` (`display_order`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

-- roles マスタの中身は運用者が業務側で投入する方針のため、schema.sql でも
-- データ INSERT は記載しない（テーブル定義のみ）。ダンプを取り直したときに
-- LOCK TABLES が再生成される可能性があるが、その場合はこの位置でデータ部分を
-- 取り除いて運用すること。

--
-- 作品ごとのメインスタッフの役職
--
-- シリーズ一覧のカードのバッジと、作品詳細のメインスタッフ（と作品詳細の OGP カード）は、
-- この表に行のある役職だけを display_order の順に、badge_color の色で出す。
-- 行の無い作品にはメインスタッフを出さない。バッジの地・枠・字の色は badge_color から作る。
--

DROP TABLE IF EXISTS `series_key_staff_roles`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `series_key_staff_roles` (
  `series_id`     int              NOT NULL COMMENT '作品',
  `role_code`     varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL COMMENT 'メインスタッフとして出す役職',
  `display_order` tinyint unsigned NOT NULL COMMENT '作品の中の並び順（小さいほど先）',
  `badge_color`   char(7)          NOT NULL COMMENT 'バッジの色（#rrggbb の小文字）',
  `created_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`    varchar(64) DEFAULT NULL,
  `updated_by`    varchar(64) DEFAULT NULL,
  PRIMARY KEY (`series_id`, `role_code`),
  KEY `ix_series_key_staff_roles_role` (`role_code`),
  CONSTRAINT `fk_series_key_staff_roles_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_series_key_staff_roles_role` FOREIGN KEY (`role_code`) REFERENCES `roles` (`role_code`) ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `ck_series_key_staff_roles_color` CHECK (regexp_like(`badge_color`, '^#[0-9a-f]{6}$', 'c'))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci
  COMMENT='作品ごとのメインスタッフの役職（シリーズ一覧のバッジ・作品詳細のメインスタッフ）';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- 音楽商品が Amazon で売られているかの状態
--
-- 「販売中の商品」の枠は、作品に結び付く音楽商品のうち、CD の ASIN があり、この表で売られているとされた商品を
-- 候補にする。状態は AmazonSync（--shop-check）が Creators API で確かめて書く。
--

DROP TABLE IF EXISTS `product_shop_states`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `product_shop_states` (
  `product_catalog_no` varchar(32)  CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL COMMENT '商品',
  `is_buyable`         tinyint(1)   NOT NULL COMMENT '売られているか（1＝候補にする・0＝しない）',
  `availability_type`  varchar(32)  DEFAULT NULL COMMENT 'Amazon が返した在庫の種別（IN_STOCK・PREORDER など）',
  `image_url`          varchar(512) DEFAULT NULL COMMENT '販売中の商品の枠に出す画像の URL（Amazon の小さい画像 medium。確かめるたびに取り直す）',
  `checked_at`         datetime     NOT NULL COMMENT '最後に確かめた時刻',
  PRIMARY KEY (`product_catalog_no`),
  CONSTRAINT `fk_product_shop_states_product` FOREIGN KEY (`product_catalog_no`) REFERENCES `products` (`product_catalog_no`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci
  COMMENT='音楽商品が Amazon で売られているかの状態（販売中の商品の枠の候補）';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- 作品ごとの販売中の商品
--
-- 「販売中の商品」の枠の候補のうち、手で入れる行（商品の表に無い Blu-ray など）。
-- is_enabled が 1 で is_buyable が 1 の行だけが候補になる（作品に結び付く音楽商品は product_shop_states）。
-- is_buyable・availability_type・image_url・checked_at は、AmazonSync（--shop-check）が
-- Creators API で確かめて書き戻す。
--

--
-- 作品ごとの関連記事（作品詳細の「関連記事」の節。別のサイトの記事など、手で入れる行）。
--

DROP TABLE IF EXISTS `series_related_links`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE。行は入れない。
-- =====================================================================

CREATE TABLE `series_related_links` (
  `link_id`       int               NOT NULL AUTO_INCREMENT,
  `series_id`     int               NOT NULL COMMENT '作品',
  `title`         varchar(255)      CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL COMMENT '記事の題（表示どおり）',
  `url`           varchar(512)      NOT NULL COMMENT '記事の URL',
  `site_label`    varchar(64)       NOT NULL COMMENT 'サイトの名前（precure.news など）',
  `published_on`  date              DEFAULT NULL COMMENT '記事の日付',
  `display_order` smallint unsigned NOT NULL COMMENT '並び順（小さいほど先）',
  `is_enabled`    tinyint(1)        NOT NULL DEFAULT '1' COMMENT '0 にすると出さない',
  `created_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`    varchar(64) DEFAULT NULL,
  `updated_by`    varchar(64) DEFAULT NULL,
  PRIMARY KEY (`link_id`),
  UNIQUE KEY `uq_series_related_links_series_url` (`series_id`, `url`),
  CONSTRAINT `fk_series_related_links_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci
  COMMENT='作品ごとの関連記事（作品詳細の「関連記事」の節）';
/*!40101 SET character_set_client = @saved_cs_client */;

DROP TABLE IF EXISTS `series_shop_items`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `series_shop_items` (
  `shop_item_id`       int               NOT NULL AUTO_INCREMENT,
  `series_id`          int               NOT NULL COMMENT '作品',
  `asin`               varchar(16)       NOT NULL COMMENT 'Amazon の ASIN',
  `title`              varchar(255)      CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL COMMENT '枠に出す商品名',
  `media_label`        varchar(32)       NOT NULL COMMENT '媒体の札（Blu-ray・CD など）',
  `product_catalog_no` varchar(32)       CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL COMMENT '音楽商品なら、その商品。商品詳細へのリンクに使う',
  `release_date`       date              DEFAULT NULL COMMENT '発売日（予約受付中の行に添える）',
  `display_order`      smallint unsigned NOT NULL COMMENT '並び順（小さいほど先）',
  `is_enabled`         tinyint(1)        NOT NULL DEFAULT '1' COMMENT '0 にすると、売られていても出さない',
  `is_buyable`         tinyint(1)        DEFAULT NULL COMMENT '売られているか（1＝出す・0＝出さない・NULL＝まだ確かめていない）',
  `availability_type`  varchar(32)       DEFAULT NULL COMMENT 'Amazon が返した在庫の種別（IN_STOCK・PREORDER など）',
  `image_url`          varchar(512)      DEFAULT NULL COMMENT '商品画像の URL（Amazon のもの。確かめるたびに取り直す）',
  `checked_at`         datetime          DEFAULT NULL COMMENT '最後に確かめた時刻',
  `created_at`         timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`         timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`         varchar(64) DEFAULT NULL,
  `updated_by`         varchar(64) DEFAULT NULL,
  PRIMARY KEY (`shop_item_id`),
  UNIQUE KEY `uq_series_shop_items_series_asin` (`series_id`, `asin`),
  KEY `ix_series_shop_items_product` (`product_catalog_no`),
  CONSTRAINT `fk_series_shop_items_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_series_shop_items_product` FOREIGN KEY (`product_catalog_no`) REFERENCES `products` (`product_catalog_no`) ON DELETE SET NULL ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci
  COMMENT='作品ごとの販売中の商品（作品詳細・各話の詳細・トップページの枠）';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- 作品ごとの各話のスタッフの札の役職
--
-- 作品のページのエピソード一覧・トップページのエピソード欄・/episodes/・エピソード詳細のスタッフ欄
-- （と各話の OGP カード）は、この表に行のある役職だけを display_order の順に、badge_color の色で出す。
-- 行の無い作品には札を出さない。札の地・枠・字の色は badge_color から作る。
--

DROP TABLE IF EXISTS `series_episode_staff_roles`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `series_episode_staff_roles` (
  `series_id`     int              NOT NULL COMMENT '作品',
  `role_code`     varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL COMMENT '各話の札に出す役職',
  `display_order` tinyint unsigned NOT NULL COMMENT '作品の中の並び順（小さいほど先）',
  `badge_color`   char(7)          NOT NULL COMMENT '札の色（#rrggbb の小文字）',
  `created_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`    varchar(64) DEFAULT NULL,
  `updated_by`    varchar(64) DEFAULT NULL,
  PRIMARY KEY (`series_id`, `role_code`),
  KEY `ix_series_episode_staff_roles_role` (`role_code`),
  CONSTRAINT `fk_series_episode_staff_roles_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_series_episode_staff_roles_role` FOREIGN KEY (`role_code`) REFERENCES `roles` (`role_code`) ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `ck_series_episode_staff_roles_color` CHECK (regexp_like(`badge_color`, '^#[0-9a-f]{6}$', 'c'))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci
  COMMENT='作品ごとの各話のスタッフの札の役職（エピソード一覧・トップ・エピソード詳細・/episodes/）';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- 役職系譜の関係テーブル
--
-- 役職の系譜（変更元 → 変更先）は分裂・併合を含む多対多の関係なので、
-- 独立した関係テーブルで保持する。
-- from_role_code → to_role_code の有向辺を 1 行 1 関係として持ち、
-- 「無向辺」とみなして連結成分（クラスタ）をたどる運用を想定。
-- クラスタ代表は display_order が最小の役職（同点は role_code 昇順）。
--
-- 自己ループ（from = to）の防止について：
-- 本来 CHECK 制約で from_role_code <> to_role_code を強制したいが、MySQL 8 では
-- FK の参照アクション（CASCADE 等）で変更される列を CHECK で参照できない仕様
-- （Error 3823）のため、DB 制約としては設定しない。
-- アプリ層（RoleSuccessionsRepository.UpsertAsync）で自己ループを弾く方針。
--

DROP TABLE IF EXISTS `role_successions`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `role_successions` (
  `from_role_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `to_role_code`   varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `notes`          text  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`     timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`     timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`     varchar(64) DEFAULT NULL,
  `updated_by`     varchar(64) DEFAULT NULL,
  PRIMARY KEY (`from_role_code`, `to_role_code`),
  KEY `idx_role_successions_to` (`to_role_code`),
  CONSTRAINT `fk_role_successions_from` FOREIGN KEY (`from_role_code`) REFERENCES `roles`(`role_code`) ON UPDATE CASCADE ON DELETE CASCADE,
  CONSTRAINT `fk_role_successions_to`   FOREIGN KEY (`to_role_code`)   REFERENCES `roles`(`role_code`) ON UPDATE CASCADE ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- 役職どうしの関連（段階・並列）の関係テーブル
--
-- 系譜（role_successions）が「同じ役職の名前の移り変わり」なのに対し、こちらは別の役職どうしの関係。
-- 集計は役職ごとに分けたまま、人物の歩み（演出助手を経て演出を初担当、など）と役職詳細の年表に使う。
--   STEP_UP  ：段階。from_role_code が前段階、to_role_code が後段階（向きあり）
--   PARALLEL ：並列。同じ段階で並んで担う役職（向きなし。role_code の小さいほうを from に置く）
-- 1 組の役職に関係は 1 つ（PK = from / to）。自己ループは role_successions と同じく
-- アプリ層（RoleRelationsRepository.UpsertAsync）で弾く。
--

DROP TABLE IF EXISTS `role_relations`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `role_relations` (
  `from_role_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `to_role_code`   varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `relation_kind`  enum('STEP_UP','PARALLEL') NOT NULL,
  `notes`          text  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`     timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`     timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`     varchar(64) DEFAULT NULL,
  `updated_by`     varchar(64) DEFAULT NULL,
  PRIMARY KEY (`from_role_code`, `to_role_code`),
  KEY `idx_role_relations_to` (`to_role_code`),
  CONSTRAINT `fk_role_relations_from` FOREIGN KEY (`from_role_code`) REFERENCES `roles`(`role_code`) ON UPDATE CASCADE ON DELETE CASCADE,
  CONSTRAINT `fk_role_relations_to`   FOREIGN KEY (`to_role_code`)   REFERENCES `roles`(`role_code`) ON UPDATE CASCADE ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `role_templates`
-- 役職テンプレート。既定テンプレ（全シリーズ共通）とシリーズ別・エピソード別の上書きを単一テーブルで管理する。
--   - series_id IS NULL ：既定テンプレ（全シリーズ共通）
--   - series_id IS NOT NULL, episode_id IS NULL：そのシリーズ専用のテンプレ
--   - episode_id IS NOT NULL：そのエピソード専用のテンプレ（series_id はそのエピソードのシリーズ）。
--     同じシリーズの中で、回によって画面の書式（項目の見出しなど）が違うときに使う
-- 解決ロジック：(role_code, episode_id) で検索 → (role_code, series_id) → 無ければ (role_code, NULL) フォールバック。
-- 期間制限（valid_from/valid_to）は持たない。
--
DROP TABLE IF EXISTS `role_templates`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `role_templates` (
  `template_id`     int          NOT NULL AUTO_INCREMENT,
  `role_code`       varchar(32)  CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `series_id`       int              NULL,
  `episode_id`      int              NULL COMMENT 'エピソード別のテンプレのエピソード（NULL=シリーズ別または既定）。series_id はそのエピソードのシリーズ',
  `format_template` text         NOT NULL,
  `content_header_override` varchar(256) NULL COMMENT 'コンテンツ領域に出すヘッダ文字列（左カラム役職名の代替）。非 NULL のときレンダラがヘッダを出力して左カラム役職名を抑止する。',
  `notes`           text             NULL,
  `created_at`      datetime(6)  NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  `updated_at`      datetime(6)  NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
  `created_by`      varchar(64)      NULL,
  `updated_by`      varchar(64)      NULL,
  PRIMARY KEY (`template_id`),
  UNIQUE KEY `uk_role_templates_role_series_episode` (`role_code`,`series_id`,`episode_id`),
  KEY `ix_role_templates_role` (`role_code`),
  KEY `ix_role_templates_series` (`series_id`),
  KEY `ix_role_templates_episode` (`episode_id`),
  CONSTRAINT `fk_role_templates_role`   FOREIGN KEY (`role_code`) REFERENCES `roles`  (`role_code`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_role_templates_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_role_templates_episode` FOREIGN KEY (`episode_id`) REFERENCES `episodes` (`episode_id`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `credits`
-- クレジット 1 件 = 1 行。シリーズ単位 or エピソード単位で、OP/ED 各 1 件を版（media_version）ごとに持つ。
-- 版は NULL（共通）が通常。本放送と Blu-ray・配信でクレジットのフォーマットが丸ごと違う作品（オトナシリーズ）だけ、
-- 同じ回・同じ種類を BROADCAST（本放送）と HOME_VIDEO（Blu-ray・配信）の 2 本で並べる。
-- SiteBuilder の集計は共通と Blu-ray・配信版だけで数え、本放送版は表示だけに使う。
-- 一部の差し替え（ロゴバージョン違い等）は個々のエントリ単位（credit_block_entries.is_broadcast_only）で行う。
-- scope=SERIES なら series_id 必須・episode_id NULL、scope=EPISODE はその逆。
-- part_type が NULL の行は「規定位置（part_types.default_credit_kind が
-- credit_kind と一致するパート）で流れる」を意味する。
--
-- なお scope_kind と series_id / episode_id の整合性は、本来 CHECK 制約で
-- 表現したいところだが、MySQL 8.0 では「ON DELETE CASCADE / SET NULL の参照
-- アクションを持つ FK が参照する列」を CHECK 制約に含めることができない
-- （Error 3823）ため、整合性チェックは下流の BEFORE INSERT/UPDATE トリガー
-- (trg_credits_b{i,u}_scope_consistency) として実装している。
--
DROP TABLE IF EXISTS `credits`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `credits` (
  `credit_id`         int                                                          NOT NULL AUTO_INCREMENT,
  `scope_kind`        enum('SERIES','EPISODE')                                     NOT NULL,
  `series_id`         int                                                          DEFAULT NULL,
  `episode_id`        int                                                          DEFAULT NULL,
  `credit_kind`       varchar(16)                                                  NOT NULL,
  -- 版：そのクレジットが出る媒体の組（BROADCAST = 本放送、BLURAY = Blu-ray、STREAMING = 配信。例 'BLURAY,STREAMING'）。NULL = 共通。
  `media_version`     set('BROADCAST','BLURAY','STREAMING')                        DEFAULT NULL,
  -- 一意制約用の生成列。MySQL の UNIQUE は NULL どうしを衝突させないため、NULL を空文字にして
  -- 共通（NULL）のクレジットも同じ回・同じ種類で 1 本までに抑える。
  `media_version_key` varchar(32) GENERATED ALWAYS AS (IFNULL(`media_version`, '')) STORED,
  -- 同一スコープ（同一エピソード／同一シリーズ）内でのクレジットの表示順。
  -- credits はクレジット階層の最上位だが、従来は順序カラムを持たず
  -- credit_kind の暗黙順（OP→ED）に依存していた。OP より ED を先に流す回や
  -- OP/ED 以外のクレジットが増えた場合に順序を表現できないため、明示カラムを設ける。
  -- 1 始まり。下位階層（card_seq 等）と同じく運用者が編集画面で並べ替える。
  `credit_seq`        smallint unsigned                                            NOT NULL DEFAULT 1,
  `part_type`         varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin        DEFAULT NULL,
  `presentation`      enum('CARDS','ROLL')                                         NOT NULL DEFAULT 'CARDS',
  `notes`             text  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`        timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`        timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`        varchar(64)  DEFAULT NULL,
  `updated_by`        varchar(64)  DEFAULT NULL,
  `is_deleted`        tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`credit_id`),
  UNIQUE KEY `uq_credit_series_kind_version`  (`series_id`,`credit_kind`,`media_version_key`),
  UNIQUE KEY `uq_credit_episode_kind_version` (`episode_id`,`credit_kind`,`media_version_key`),
  -- 同一スコープ内で credit_seq を一意にし、表示順の重複・破綻を防ぐ。
  -- series_id / episode_id は排他（scope_kind で一方のみ非 NULL）なので
  -- NULL を含む行同士は MySQL の UNIQUE では衝突しない（想定どおり）。
  UNIQUE KEY `uq_credit_series_seq`   (`series_id`,`credit_seq`),
  UNIQUE KEY `uq_credit_episode_seq`  (`episode_id`,`credit_seq`),
  KEY `ix_credit_part_type` (`part_type`),
  KEY `ix_credit_credit_kind` (`credit_kind`),
  CONSTRAINT `fk_credits_series`      FOREIGN KEY (`series_id`)   REFERENCES `series`       (`series_id`)  ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_credits_episode`     FOREIGN KEY (`episode_id`)  REFERENCES `episodes`     (`episode_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_credits_part_type`   FOREIGN KEY (`part_type`)   REFERENCES `part_types`   (`part_type`),
  CONSTRAINT `fk_credits_credit_kind` FOREIGN KEY (`credit_kind`) REFERENCES `credit_kinds` (`kind_code`)  ON DELETE RESTRICT ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `credit_cards`
-- クレジット内のカード 1 枚 = 1 行。presentation=ROLL のクレジットでは card_seq=1 の
-- 1 行のみが立ち、その下に複数の役職／ブロックがぶら下がる。
--
DROP TABLE IF EXISTS `credit_cards`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `credit_cards` (
  `card_id`    int             NOT NULL AUTO_INCREMENT,
  `credit_id`  int             NOT NULL,
  `card_seq`   tinyint unsigned NOT NULL,
  -- カードの見せ方（CARDS=1 画面ずつ切り替わるカード / ROLL=流れるロール）。映画の ED のように
  -- 1 つのクレジットの中でカード → ロール → カードと切り替わるため、カード単位で持つ。
  -- ロール部分は ROLL のカード 1 枚で表す。credits.presentation はクレジット全体の主な見せ方。
  `presentation` enum('CARDS','ROLL') NOT NULL DEFAULT 'CARDS' COMMENT 'カードの見せ方（CARDS=カード / ROLL=ロール）',
  -- カードの版：そのカードが出る媒体の組（BROADCAST = 本放送、BLURAY = Blu-ray、STREAMING = 配信。NULL = 共通）。
  -- 媒体によって違うカードだけ版を付け、2 つの版のカードを隣どうしに並べる。サイトは 1 組ずつ枠を作り、組の前の版を上・後ろの版を下に描く。
  -- 集計は組の後ろの版が本体（前の版のカードは、後ろの版のカードにいない人だけを数える）。
  `media_version` set('BROADCAST','BLURAY','STREAMING') DEFAULT NULL COMMENT 'カードの版（そのカードが出る媒体の組。BROADCAST=本放送、BLURAY=Blu-ray、STREAMING=配信、NULL=共通）',
  `notes`      text  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by` varchar(64)  DEFAULT NULL,
  `updated_by` varchar(64)  DEFAULT NULL,
  PRIMARY KEY (`card_id`),
  UNIQUE KEY `uq_credit_cards_credit_seq` (`credit_id`,`card_seq`),
  CONSTRAINT `fk_credit_cards_credit` FOREIGN KEY (`credit_id`) REFERENCES `credits` (`credit_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `ck_credit_cards_seq_pos` CHECK ((`card_seq` >= 1))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `credit_card_tiers`
-- カード内の Tier（段組）1 つ = 1 行。tier_no は 1〜9（横位置の違う役職のまとまりごとに段を分ける。
-- 例：2 列に並んだ役職の左の列＝1、右の列＝2、その下の中央＝3。流れるクレジットは横位置が変わるたびに段を足す）。
-- Tier を独立テーブルにすることで「ブランク Tier（役職ゼロの空 Tier）」も表現できる。
-- カードが新規作成されると tier_no=1 が 1 行自動投入される（CreditCardsRepository.InsertAsync で実装）。
--
DROP TABLE IF EXISTS `credit_card_tiers`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `credit_card_tiers` (
  `card_tier_id`  int             NOT NULL AUTO_INCREMENT,
  `card_id`       int             NOT NULL,
  `tier_no`       tinyint unsigned NOT NULL,
  -- 画面の上での位置。ティアは横位置の違うまとまり（左の列・右の列・下の中央など）で、tier_no は並び順だけを表す。
  -- position_v = 縦（T=上 / M=中 / B=下）、position_h = 横（L=左 / C=中央 / R=右）。NULL は未確認。
  -- サイトのクレジットはティアを縦に積んで出し、位置は表示に使わない（情報として持つ）。
  `position_v`    enum('T','M','B') DEFAULT NULL,
  `position_h`    enum('L','C','R') DEFAULT NULL,
  `notes`         text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`    varchar(64)  DEFAULT NULL,
  `updated_by`    varchar(64)  DEFAULT NULL,
  PRIMARY KEY (`card_tier_id`),
  UNIQUE KEY `uq_card_tier` (`card_id`,`tier_no`),
  CONSTRAINT `fk_card_tier_card`  FOREIGN KEY (`card_id`) REFERENCES `credit_cards` (`card_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `ck_card_tier_no`    CHECK ((`tier_no` BETWEEN 1 AND 9))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `credit_card_groups`
-- Tier 内の Group（サブグループ）1 つ = 1 行。group_no は 1 始まり。
-- 同 tier 内で役職同士が視覚的にサブグループを成すケース
-- （例：[美術監督・色彩設計] と [撮影監督・撮影助手] が同 tier の中で別塊として表示される）を表現する。
-- Tier が新規作成されると group_no=1 が 1 行自動投入される（CreditCardTiersRepository.InsertAsync で実装）。
-- group_no は単純なシーケンスで、ユーザーが「+ Group」したときにインクリメントされる。
--
DROP TABLE IF EXISTS `credit_card_groups`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `credit_card_groups` (
  `card_group_id` int             NOT NULL AUTO_INCREMENT,
  `card_tier_id`  int             NOT NULL,
  `group_no`      tinyint unsigned NOT NULL,
  `notes`         text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`    varchar(64)  DEFAULT NULL,
  `updated_by`    varchar(64)  DEFAULT NULL,
  PRIMARY KEY (`card_group_id`),
  UNIQUE KEY `uq_card_group` (`card_tier_id`,`group_no`),
  CONSTRAINT `fk_card_group_tier` FOREIGN KEY (`card_tier_id`) REFERENCES `credit_card_tiers` (`card_tier_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `ck_card_group_no`   CHECK ((`group_no` >= 1))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `credit_card_roles`
-- カード内に登場する役職 1 つ = 1 行。レイアウト位置は所属する Group（card_group_id）と
-- グループ内左右順（order_in_group）で表現する。
-- Card / Tier / Group の階層関係は FK チェーンで一意に決まる
-- （card_role → card_group → card_tier → card）。
-- role_code を NULL にできるのは「ブランクロール（ロゴ単独表示用の枠）」用途。
--
DROP TABLE IF EXISTS `credit_card_roles`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `credit_card_roles` (
  `card_role_id`   int                                                   NOT NULL AUTO_INCREMENT,
  `card_group_id`  int                                                   NOT NULL,
  `role_code`      varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL,
  `order_in_group` tinyint unsigned                                      NOT NULL,
  -- 人物エントリの所属（affiliation_company_alias_id / affiliation_text）の描画方法。
  -- SUFFIX = 名前右の `(屋号)` 後置（TV キャスト所属など従来挙動）、
  -- PREFIX = 名前左の屋号列（映画の「製作:」「配給:」「宣伝:」の 2 カラム表記）。
  -- 同じ役職コードでも作品ごとに切り替わるため、ロールマスタ側ではなくここに per-instance で持つ。
  `affiliation_layout` enum('SUFFIX','PREFIX')                            NOT NULL DEFAULT 'SUFFIX',
  -- 画面の役職の表記。役職マスタの name_ja と表記（中黒・送り仮名・長音など）が違うときだけ入れる。
  -- NULL なら name_ja で出す。クレジットの表示だけに使い、集計は role_code のまま。
  `role_label_text` varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- 画面に出た役職名の誤記。NULL なら誤記なし。表示は誤記（取り消し線）を 1 行目、正しい表記（role_label_text か name_ja）を
  -- 2 行目に改行して出す。集計は role_code のまま。
  `role_misprint_text` varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- 画面で 1 行にまとめて出る役職（「キャラクターデザイン・作画監督」など）の表示。
  -- データは役職ごとに分けて同じエントリを入れ、表示だけをまとめる（集計は役職ごとに分かれたまま）。
  -- join_previous = 1 なら直前の役職（同じグループの一つ前）と 1 行にまとめる。2 つ目以降の役職に立てる。
  -- join_separator = まとめた行での直前の役職との区切りの文字（「・」「／」など画面どおり）。NULL は区切りなし。
  -- まとめた行の役職名は、各役職の表記（role_label_text か name_ja）を区切りでつないで組み立てる。
  `join_previous`  tinyint                                               NOT NULL DEFAULT 0,
  `join_separator` varchar(16) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- 1 ならクレジットの表示でこの行の役職名を出さず、中身（会社・人物）だけを出す。集計・関与は role_code のまま。
  -- 画面で 1 つの見出しの下に会社ごとのスタッフが続くとき、2 社目の見出しの行に立てて見出しが 2 度出ないようにする。
  `hide_role_label` tinyint                                              NOT NULL DEFAULT 0,
  -- 1 ならこの行は画面にはクレジットされていない（クレジット漏れ）。データは入れて集計・関与に数え、表示だけ括弧で包んで示す。
  `not_on_screen`  tinyint                                               NOT NULL DEFAULT 0,
  -- 1 ならこの行の役職名（見出し）だけが画面にはクレジットされていない。名前・中身は画面に出ている
  -- （例：ED の原画の末尾に 1 人だけで出ている人が、実質は「料理作監」の担当）。データは入れて集計・関与に数え、
  -- 表示では役職名だけを全角の括弧で包んで薄くし、名前はふつうに出す。not_on_screen と同じ行に両方は立てない。
  `role_label_not_on_screen` tinyint                                     NOT NULL DEFAULT 0 COMMENT '1 ならこの行の役職名だけが画面にはクレジットされていない（名前は画面にある。表示は役職名だけ括弧で示す）',
  -- 主題歌ループが出す曲を絞る劇中順の範囲（"N" か "N-M"。episode_theme_songs.seq / series_theme_songs.seq）。NULL なら絞らない。
  -- その役職の行で役職テンプレートの {#THEME_SONGS} ループ（旧 {THEME_SONGS} も）が出す曲を、この範囲の曲だけにする
  -- （テンプレート側の seq= と両方あれば両方を満たす曲だけ）。主題歌の形式（roles.role_format_kind='THEME_SONG'）の役職でだけ意味を持つ。
  -- 主題歌のカードが 2 枚に分かれ、挿入歌がカードごとに分かれて出る回で、カードごとの曲を役職の行で指定する。
  `theme_song_seq` varchar(16)                                           DEFAULT NULL COMMENT '主題歌ループが出す曲の劇中順の範囲（"N" か "N-M"）。NULL なら絞らない',
  `notes`          text  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`     timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`     timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`     varchar(64)  DEFAULT NULL,
  `updated_by`     varchar(64)  DEFAULT NULL,
  PRIMARY KEY (`card_role_id`),
  UNIQUE KEY `uq_card_role_pos`  (`card_group_id`,`order_in_group`),
  KEY `ix_card_role_role` (`role_code`),
  CONSTRAINT `fk_card_role_group` FOREIGN KEY (`card_group_id`) REFERENCES `credit_card_groups` (`card_group_id`) ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_card_role_role`  FOREIGN KEY (`role_code`)     REFERENCES `roles`              (`role_code`)     ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `ck_card_role_order_pos` CHECK ((`order_in_group` >= 1)),
  CONSTRAINT `ck_card_role_not_on_screen_exclusive` CHECK ((not(((`not_on_screen` = 1) and (`role_label_not_on_screen` = 1)))))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `credit_role_blocks`
-- 役職下のブロック 1 つ = 1 行。多くは 1 役職 1 ブロック。
-- col_count はブロック内エントリを「何カラムで並べるか」の表示意図を保持する列。
-- 行数はカラム数とエントリ数の従属関係で実行時に決まるため、独立した行数列は持たない。
-- leading_company_alias_id にはブロック先頭に企業名を出すケースの企業名義を入れる。
-- leading_company2_alias_id は筆頭に 2 社が連名で出るときの 2 社目、leading_company_separator はその 2 社の間の字、
-- leading_company_suffix は筆頭の会社名の後ろに付く字（「スタジオトゥインクル/AMGA 撮影班」の「/」と「 撮影班」）。
-- heading_series_id / heading_text はブロック先頭の見出し（映画の声の出演の作品ごとのまとまりの頭に出る作品名、
-- 「特別出演」など）。作品を指すときは heading_series_id、画面の表記が作品の正式タイトルと違うときや
-- 作品ではない見出しは heading_text に画面どおりの文字を入れる。
-- heading_italic は見出しを画面どおり斜体で出すか（プリキュアオールスターズDX の声の出演の作品名など）。
--
DROP TABLE IF EXISTS `credit_role_blocks`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `credit_role_blocks` (
  `block_id`                  int             NOT NULL AUTO_INCREMENT,
  `card_role_id`              int             NOT NULL,
  `block_seq`                 tinyint unsigned NOT NULL,
  `col_count`                 tinyint unsigned NOT NULL DEFAULT '1',
  `continues_previous`        tinyint(1)      NOT NULL DEFAULT 0 COMMENT '1 なら前のブロックの続き。間に空きを入れず、列数だけ変えて続ける（役職の最初のブロックには付けない）',
  `leading_company_alias_id`  int             DEFAULT NULL,
  `leading_company_display_text` varchar(255) DEFAULT NULL COMMENT '筆頭の 1 社目の画面に出た会社名の表記。名義と空白・記号だけが違うときだけ。NULL は名義の名前のまま',
  `leading_company_not_on_screen` tinyint      NOT NULL DEFAULT 0 COMMENT '1 なら筆頭の会社は画面にはクレジットされていない（クレジット漏れ）。表示だけ括弧で包む',
  `leading_company2_alias_id` int             DEFAULT NULL COMMENT '筆頭の 2 社目の会社名義（company_aliases.alias_id）。2 社が連名で出るときの 2 社目。所属・集計に数える',
  `leading_company2_display_text` varchar(255) DEFAULT NULL COMMENT '筆頭の 2 社目の画面に出た会社名の表記。名義と空白・記号だけが違うときだけ。NULL は名義の名前のまま',
  `leading_company_separator` varchar(16) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT '筆頭の 2 社の間に出す字（画面の表記どおり。例 "/"）',
  `leading_company_suffix`    varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT '筆頭の会社名の後ろに付く字（画面の表記どおり。例 " 撮影班"）。1 社だけのときも使える',
  `leading_text`              varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT 'ブロックの筆頭の団体を文字だけで持つ（画面の表記どおり）。会社のデータは作らず、表示は筆頭の会社と同じく下の名前を字下げする',
  `heading_series_id`         int             DEFAULT NULL COMMENT 'ブロック先頭の見出しにする作品（series.series_id）。映画の声の出演の作品ごとのまとまりなど',
  `heading_text`              varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT 'ブロック先頭の見出しの文字（画面の表記どおり）。NULL なら作品の正式タイトル',
  `heading_italic`            tinyint(1) NOT NULL DEFAULT 0 COMMENT 'ブロック先頭の見出しを斜体で出すか（画面どおり）',
  `notes`                     text  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`                timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`                timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`                varchar(64)  DEFAULT NULL,
  `updated_by`                varchar(64)  DEFAULT NULL,
  PRIMARY KEY (`block_id`),
  UNIQUE KEY `uq_block_card_role_seq` (`card_role_id`,`block_seq`),
  KEY `ix_block_lead_company` (`leading_company_alias_id`),
  KEY `ix_block_lead_company2` (`leading_company2_alias_id`),
  KEY `fk_block_heading_series` (`heading_series_id`),
  CONSTRAINT `fk_block_card_role`    FOREIGN KEY (`card_role_id`)             REFERENCES `credit_card_roles` (`card_role_id`) ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_block_lead_company` FOREIGN KEY (`leading_company_alias_id`) REFERENCES `company_aliases`   (`alias_id`)     ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_block_lead_company2` FOREIGN KEY (`leading_company2_alias_id`) REFERENCES `company_aliases` (`alias_id`)    ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_block_heading_series` FOREIGN KEY (`heading_series_id`)      REFERENCES `series`            (`series_id`)    ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `ck_block_seq_pos`       CHECK ((`block_seq` >= 1)),
  CONSTRAINT `ck_block_col_count_pos` CHECK ((`col_count` >= 1))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `credit_block_entries`
-- ブロック内のエントリ 1 つ = 1 行。entry_kind に応じて参照先カラムが決まる:
--   PERSON          → person_alias_id
--   CHARACTER_VOICE → person_alias_id (声優側) + character_alias_id か raw_character_text
--   COMPANY         → company_alias_id
--   LOGO            → logo_id
--   TEXT            → raw_text (マスタ未登録のフリーテキスト)
--   BLANK           → 参照列はすべて NULL（複数列のブロックで、画面の並びの途中に何も書かれていない升。後ろのエントリの列をそろえる）
-- 主題歌の楽曲は episode_theme_songs が真実の源泉となり、クレジット側では
-- 役職レベルで episode_theme_songs を JOIN したテンプレ展開で表示する。
-- entry_kind と各参照列の整合性は trigger trg_credit_block_entries_* で担保する。
-- affiliation_company_alias_id / affiliation_text は人物名義の小カッコ所属用。
-- parallel_with_entry_id は「A / B」併記の相手 entry を自参照する任意フィールド。
-- 併記のエントリは独立した行にならず、相手（同じブロックの前のエントリ）の行に並べて描く。
-- 前後に付く字は parallel_prefix / parallel_suffix、小さい字で描くかは parallel_small。
-- character_unit_alias_id は声の出演の役名の後ろに小さいカッコで出すキャラのユニットの名義。
--
DROP TABLE IF EXISTS `credit_block_entries`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `credit_block_entries` (
  `entry_id`                       int             NOT NULL AUTO_INCREMENT,
  `block_id`                       int             NOT NULL,
  `is_broadcast_only`              tinyint(1)      NOT NULL DEFAULT 0,
  `entry_seq`                      smallint unsigned NOT NULL,
  `entry_kind`                     enum('PERSON','CHARACTER_VOICE','COMPANY','LOGO','TEXT','BLANK') NOT NULL,
  `person_alias_id`                int             DEFAULT NULL,
  `character_alias_id`             int             DEFAULT NULL,
  `raw_character_text`             varchar(128) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- ↓ クレジット時の誤記（事故）を「名義」とは別管理で持たせるためのフリーテキスト列群。
  --   NULL = 誤記なし。値があれば誤記あり（フラグは設けない）。マスタは汚さず、エントリ単位で完結させる。
  --   表示は「打ち消し線で誤記」 + 半角SP + 「正名義」を並べる運用（CreditPreviewRenderer / CreditTreeRenderer）。
  `person_misprint_text`           varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `person_display_text`            varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT '画面に出た人物名の表記揺れ。名義と空白・記号だけが違うときだけ。誤記ではない。NULL は名義の名前のまま',
  `character_misprint_text`        varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `character_display_text`         varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT '画面の組みどおりの役名。役名が画面で折れているとき（改行入り。改行を抜いた字はキャラの名義と同じ）か、画面が名義の頭を省いた後ろの部分だけのとき（名義より短い）。NULL は名義の名前のまま',
  -- 同じブロックで直前の CHARACTER_VOICE と役名・声優が同じ行の、画面での出し方。まとまりの最初の行と、前の行と続かない行は NULL。
  --   REPEAT = 毎行書く / TOP = まとまりの最初の行に 1 回だけ書き、以降の行は空き / MIDDLE = まとまりの縦の真ん中に 1 回だけ書く。
  --   描き方はこの値だけで決める（文字が同じかどうかでは決めない）。CHARACTER_VOICE のエントリにだけ付ける（ck_entry_same_layout_voice）。
  `same_character_layout`          enum('REPEAT','TOP','MIDDLE') DEFAULT NULL COMMENT '前の行と同じ役名のときの画面の組み方（REPEAT=毎行書く / TOP=最初の行に 1 回 / MIDDLE=縦の真ん中に 1 回）。前の行と続かない行は NULL',
  `same_person_layout`             enum('REPEAT','TOP','MIDDLE') DEFAULT NULL COMMENT '前の行と同じ声優のときの画面の組み方（REPEAT=毎行書く / TOP=最初の行に 1 回 / MIDDLE=縦の真ん中に 1 回）。前の行と続かない行は NULL',
  `company_misprint_text`          varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `company_display_text`           varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT '画面に出た企業名の表記揺れ。名義と空白・記号だけが違うときだけ。誤記ではない。NULL は名義の名前のまま',
  -- 人物名の代わりに画面に出た伏せ字表記（「謎の少女　？」の「？」など）。NULL = 伏せ字なし。
  --   名義（person_alias_id）は本来の人物に紐付けたまま持ち、表示は「伏せ字 (正名義)」の形にする。
  `person_masked_text`             varchar(32)  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `company_alias_id`               int             DEFAULT NULL,
  `logo_id`                        int             DEFAULT NULL,
  `raw_text`                       varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `affiliation_company_alias_id`   int             DEFAULT NULL,
  -- 人物名義（ユニット等）への所属参照。affiliation_company_alias_id と排他（トリガで担保）。
  -- 表示はテキスト同様（リンクなし）だが、構造的にマスタを指すことで正規化・逆引きを可能にする。
  `affiliation_person_alias_id`    int             DEFAULT NULL,
  -- 所属がロゴで出ているときのロゴの版（任意）。TV の「（ABC）」「（ADK）」など。表示は所属の会社名のまま変えない。
  `affiliation_logo_id`            int             DEFAULT NULL,
  `affiliation_text`               varchar(64)  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- 所属表記のインライン (1=名前 (所属)) / 別行 (0=名前\n(所属)) レイアウトフラグ。
  -- 入力時の表現を round-trip 保持するための表示ヒント。
  -- パース時はインライン記法なら 1、別行 `(所属)` 単独行を直前エントリに吸収するときは 0 になる。
  `affiliation_inline`             tinyint(1)      NOT NULL DEFAULT 1,
  `parallel_with_entry_id`         int             DEFAULT NULL,
  -- 併記のエントリの名前の前・後ろに付く字（「ダークマター／クマタ」の「／」、「野乃はな（キュアエール）」の「（」「）」）。NULL は何も付けない。
  `parallel_prefix`                varchar(8)   CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `parallel_suffix`                varchar(8)   CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- 1 なら併記のエントリ（前後の字を含む）を小さい字で描く。
  `parallel_small`                 tinyint(1)      NOT NULL DEFAULT 0,
  -- 声の出演の役名の後ろに小さいカッコで出すキャラのユニットの名義（「ヤギ（サファリア）」の「サファリア」）。
  --   ユニットは persons 行を持たない名義で、person_alias_members にキャラと声優の組をメンバーとして持つ。NULL は出さない。
--   CHARACTER_VOICE のエントリにだけ付ける（外部キーの SET NULL があり CHECK 制約に使えないので、入力の側で守る）。
  `character_unit_alias_id`        int             DEFAULT NULL COMMENT '声の出演の役名の後ろに小さいカッコで出すキャラのユニットの名義（person_aliases）。NULL は出さない',
  `notes`                        text  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`                     timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`                     timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`                     varchar(64)  DEFAULT NULL,
  `updated_by`                     varchar(64)  DEFAULT NULL,
  PRIMARY KEY (`entry_id`),
  -- is_broadcast_only を含めた 3 列 UNIQUE。
  -- 同一 (block_id, entry_seq) 位置に「円盤・配信用 (フラグ 0)」と「本放送用 (フラグ 1)」を
  -- 並立させてロゴ等の差し替えを表現する用途。
  UNIQUE KEY `uq_block_entries_block_seq` (`block_id`,`is_broadcast_only`,`entry_seq`),
  KEY `ix_be_person`         (`person_alias_id`),
  KEY `ix_be_character`      (`character_alias_id`),
  KEY `ix_be_company`        (`company_alias_id`),
  KEY `ix_be_logo`           (`logo_id`),
  KEY `ix_be_aff_company`    (`affiliation_company_alias_id`),
  KEY `ix_be_aff_person`     (`affiliation_person_alias_id`),
  KEY `ix_be_aff_logo`       (`affiliation_logo_id`),
  KEY `ix_be_parallel`       (`parallel_with_entry_id`),
  KEY `ix_be_character_unit` (`character_unit_alias_id`),
  CONSTRAINT `fk_be_block`             FOREIGN KEY (`block_id`)                     REFERENCES `credit_role_blocks`   (`block_id`)          ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_be_person_alias`      FOREIGN KEY (`person_alias_id`)              REFERENCES `person_aliases`       (`alias_id`)          ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_be_character_alias`   FOREIGN KEY (`character_alias_id`)           REFERENCES `character_aliases`    (`alias_id`)          ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_be_company_alias`     FOREIGN KEY (`company_alias_id`)             REFERENCES `company_aliases`      (`alias_id`)          ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_be_logo`              FOREIGN KEY (`logo_id`)                      REFERENCES `logos`                (`logo_id`)           ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_be_aff_company_alias` FOREIGN KEY (`affiliation_company_alias_id`) REFERENCES `company_aliases`      (`alias_id`)          ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_be_aff_person_alias`  FOREIGN KEY (`affiliation_person_alias_id`)  REFERENCES `person_aliases`       (`alias_id`)          ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_be_aff_logo`          FOREIGN KEY (`affiliation_logo_id`)          REFERENCES `logos`                (`logo_id`)           ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_be_parallel`          FOREIGN KEY (`parallel_with_entry_id`)       REFERENCES `credit_block_entries` (`entry_id`)          ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_be_character_unit_alias` FOREIGN KEY (`character_unit_alias_id`)   REFERENCES `person_aliases`       (`alias_id`)          ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `ck_be_seq_pos` CHECK ((`entry_seq` >= 1)),
  CONSTRAINT `ck_entry_same_layout_voice` CHECK ((`entry_kind` = 'CHARACTER_VOICE') OR (`same_character_layout` IS NULL AND `same_person_layout` IS NULL))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `episode_part_videos`
--

DROP TABLE IF EXISTS `episode_part_videos`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `episode_part_videos` (
  `episode_id`       int NOT NULL,
  `episode_seq`      tinyint unsigned NOT NULL COMMENT 'episode_parts の行（パートの順）',
  `video_seq`        tinyint unsigned NOT NULL DEFAULT '1' COMMENT 'パートの中の動画の順（1＝本放送のもの、2 からは別の ver.）',
  `video_id`         varchar(16) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL COMMENT 'YouTube の動画 ID',
  `channel`          enum('PETITCURE','PRECURE_OFFICIAL','TOEI_ANIMATION') NOT NULL COMMENT '投稿したチャンネル',
  `title_text`       varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL COMMENT 'YouTube の題（そのまま）',
  `heading_text`     varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT '見出し（空ならパートの添え書き）',
  `note_text`        varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT '動画の下に添える 1 行（空なら添えない）',
  `published_at`     datetime DEFAULT NULL COMMENT '公開の時刻（日本時間）',
  `duration_seconds` int unsigned DEFAULT NULL COMMENT '長さ（秒）',
  `notes`            text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`       timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`       timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`       varchar(64) DEFAULT NULL,
  `updated_by`       varchar(64) DEFAULT NULL,
  `is_deleted`       tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`episode_id`,`episode_seq`,`video_seq`),
  UNIQUE KEY `uq_episode_part_videos_video` (`video_id`),
  CONSTRAINT `fk_episode_part_videos_part` FOREIGN KEY (`episode_id`, `episode_seq`) REFERENCES `episode_parts` (`episode_id`, `episode_seq`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `ck_episode_part_videos_seq` CHECK ((`video_seq` >= 1))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `episode_theme_songs`
-- 各エピソードに紐づく OP 主題歌（最大 1）／ED 主題歌（最大 1）／挿入歌（複数可）。
-- is_broadcast_only=1 の追加行は本放送限定の例外的な主題歌を持たせたい場合に使う。
-- デフォルト 0 行が「本放送・Blu-ray・配信ともに同じ」を表す（多くの作品ではフラグ 0 行のみ）。
-- PK は 4 列複合 (episode_id, is_broadcast_only, theme_kind, seq)。
-- クレジットの THEME_SONG ロールエントリは、このテーブルから歌情報を引いて
-- レンダリングする想定。
-- seq は劇中で流れた順を表す汎用カラム（OP/ED/INSERT を区別せずエピソード単位で
-- 1, 2, 3, ... と劇中順）。
--
DROP TABLE IF EXISTS `episode_theme_songs`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `episode_theme_songs` (
  `episode_id`              int                                                  NOT NULL,
  `is_broadcast_only`       tinyint(1)                                           NOT NULL DEFAULT 0,
  `theme_kind`              enum('OP','ED','INSERT')                             NOT NULL,
  `seq`                     tinyint unsigned                                     NOT NULL DEFAULT '0',
  `usage_actuality`         enum('NORMAL','BROADCAST_NOT_CREDITED','CREDITED_NOT_BROADCAST') NOT NULL DEFAULT 'NORMAL',
  `song_recording_id`       int                                                  NOT NULL,
  -- その回で流れたサイズ（→ song_size_variants）。NULL なら指定なし。
  -- エピソード詳細の主題歌・挿入歌の一覧で曲名の後ろにサイズの名前を添え、再生ボタンは同じサイズの配信音源を優先する。
  -- シリーズ詳細は録音ごとにまとめるのでサイズを出さない。クレジットのカードでも使わない（画面の表記どおり）。
  `song_size_variant_code`  varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL COMMENT 'その回で流れたサイズ（→ song_size_variants）。NULL なら指定なし',
  -- クレジットの画面に出た曲名の誤記（画面の曲名を丸ごと、文字もそのまま）。NULL なら誤記なし。
  -- クレジットの主題歌の行でだけ、取り消し線で出してから正しい曲名（songs.title）を続ける。
  `title_misprint_text`     varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- クレジットの画面に出た曲名の表記（誤記ではない表記違い）。入っていればクレジットの主題歌の行の曲名をこの表記で出す
  -- （打ち消し線なし、リンク先は曲のまま）。NULL なら songs.title。title_misprint_text と両方あるときは誤記を優先し、この表記は使わない。
  `title_credited_text`     varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT 'クレジットの画面に出た曲名の表記（誤記ではない表記違い）。入っていればクレジットの行の曲名をこの表記で出す（打ち消し線なし、リンク先は曲のまま）',
  -- その回（その映画）ではインストゥルメンタルで使った印。紐付ける録音は元の歌の録音のまま。
  -- クレジットの曲名に「（インストゥルメンタル）」を添え、テンプレでは {?INSTRUMENTAL} で書き分ける。
  `is_instrumental`         tinyint(1) NOT NULL DEFAULT 0,
  `notes`                   text  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`              timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`              timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`              varchar(64)  DEFAULT NULL,
  `updated_by`              varchar(64)  DEFAULT NULL,
  PRIMARY KEY (`episode_id`,`is_broadcast_only`,`theme_kind`,`seq`),
  KEY `ix_ets_song_recording` (`song_recording_id`),
  KEY `ix_ets_song_size` (`song_size_variant_code`),
  CONSTRAINT `fk_ets_episode`        FOREIGN KEY (`episode_id`)             REFERENCES `episodes`        (`episode_id`)        ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_ets_song_recording` FOREIGN KEY (`song_recording_id`)      REFERENCES `song_recordings` (`song_recording_id`) ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_ets_song_size`      FOREIGN KEY (`song_size_variant_code`) REFERENCES `song_size_variants` (`variant_code`) ON DELETE RESTRICT ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `episode_theme_song_singers`
-- エピソードのクレジットの主題歌のカードに出た歌唱者。使った録音の歌唱者（song_recording_singers）と
-- 画面の歌唱者が違うときに、画面に出た歌唱者を名義でつないで持つ。行の形は song_recording_singers と同じで、
-- episode_theme_songs の 1 行（episode_id, is_broadcast_only, theme_kind, seq）に連なる。
-- 行がある主題歌は、クレジットのカードの歌（VOCALS）・コーラス（BACKING_VOCALS）をこちらで描く
-- （主題歌・挿入歌の一覧など、録音の情報として出す所は録音の歌唱者のまま）。
--
DROP TABLE IF EXISTS `episode_theme_song_singers`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `episode_theme_song_singers` (
  `episode_id`                int              NOT NULL,
  `is_broadcast_only`         tinyint(1)       NOT NULL DEFAULT 0,
  `theme_kind`                enum('OP','ED','INSERT') NOT NULL,
  `seq`                       tinyint unsigned NOT NULL,
  `role_code`                 varchar(64)      NOT NULL DEFAULT 'VOCALS',
  `singer_seq`                tinyint unsigned NOT NULL,
  `billing_kind`              enum('PERSON','CHARACTER_WITH_CV') NOT NULL,
  `person_alias_id`           int              DEFAULT NULL,
  `character_alias_id`        int              DEFAULT NULL,
  `voice_person_alias_id`     int              DEFAULT NULL,
  `slash_person_alias_id`     int              DEFAULT NULL,
  `slash_character_alias_id`  int              DEFAULT NULL,
  `slash_voice_person_alias_id` int            DEFAULT NULL,
  `voice_masked_text`         varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT '声優名を伏せて出た画面の字（「？？？」など）。NULL なら伏せていない。声優の名義は正体の人につないだまま持つ',
  `preceding_separator`       varchar(8)  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `affiliation_text`          varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `cv_label`                  varchar(8)  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `notes`                     text             CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`                timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`                timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`                varchar(64)      DEFAULT NULL,
  `updated_by`                varchar(64)      DEFAULT NULL,
  PRIMARY KEY (`episode_id`, `is_broadcast_only`, `theme_kind`, `seq`, `role_code`, `singer_seq`),
  KEY `ix_etss_role`            (`role_code`),
  KEY `ix_etss_person`          (`person_alias_id`),
  KEY `ix_etss_character`       (`character_alias_id`),
  KEY `ix_etss_voice`           (`voice_person_alias_id`),
  KEY `ix_etss_slash_person`    (`slash_person_alias_id`),
  KEY `ix_etss_slash_character` (`slash_character_alias_id`),
  KEY `ix_etss_slash_voice`     (`slash_voice_person_alias_id`),
  CONSTRAINT `ck_etss_seq_pos` CHECK (`singer_seq` >= 1),
  CONSTRAINT `ck_etss_kind_columns` CHECK (
       (`billing_kind` = 'PERSON'
          AND `person_alias_id`       IS NOT NULL
          AND `character_alias_id`    IS NULL
          AND `voice_person_alias_id` IS NULL
          AND `slash_character_alias_id` IS NULL
          AND `slash_voice_person_alias_id` IS NULL)
    OR (`billing_kind` = 'CHARACTER_WITH_CV'
          AND `character_alias_id`    IS NOT NULL
          AND `voice_person_alias_id` IS NOT NULL
          AND `person_alias_id`       IS NULL
          AND `slash_person_alias_id` IS NULL)
  ),
  CONSTRAINT `fk_etss_theme_song`      FOREIGN KEY (`episode_id`, `is_broadcast_only`, `theme_kind`, `seq`)
                                       REFERENCES `episode_theme_songs` (`episode_id`, `is_broadcast_only`, `theme_kind`, `seq`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_etss_role`            FOREIGN KEY (`role_code`)                REFERENCES `roles`             (`role_code`)         ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_etss_person`          FOREIGN KEY (`person_alias_id`)          REFERENCES `person_aliases`    (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_etss_character`       FOREIGN KEY (`character_alias_id`)       REFERENCES `character_aliases` (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_etss_voice`           FOREIGN KEY (`voice_person_alias_id`)    REFERENCES `person_aliases`    (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_etss_slash_person`    FOREIGN KEY (`slash_person_alias_id`)    REFERENCES `person_aliases`    (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_etss_slash_character` FOREIGN KEY (`slash_character_alias_id`) REFERENCES `character_aliases` (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_etss_slash_voice`     FOREIGN KEY (`slash_voice_person_alias_id`) REFERENCES `person_aliases` (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `series_theme_songs`
-- 映画系列（series_kinds.credit_attach_to='SERIES'）の主題歌・OP 主題歌・挿入歌を
-- シリーズ単位で持つ。episode_theme_songs のミラー構造で、episode_id を series_id に置き換えただけ。
-- 映画クレジットの「主題歌」「挿入歌」ブロックを役職テンプレ DSL から auto-expand する際の引き当て元。
-- usage_actuality / theme_kind / is_broadcast_only / seq の意味論は episode_theme_songs と同じ。
--
DROP TABLE IF EXISTS `series_theme_songs`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `series_theme_songs` (
  `series_id`               int                                                  NOT NULL,
  `is_broadcast_only`       tinyint(1)                                           NOT NULL DEFAULT 0,
  `theme_kind`              enum('OP','ED','INSERT')                             NOT NULL,
  `seq`                     tinyint unsigned                                     NOT NULL DEFAULT '0',
  `usage_actuality`         enum('NORMAL','BROADCAST_NOT_CREDITED','CREDITED_NOT_BROADCAST') NOT NULL DEFAULT 'NORMAL',
  `song_recording_id`       int                                                  NOT NULL,
  -- その作品で流れたサイズ（→ song_size_variants）。NULL なら指定なし。
  `song_size_variant_code`  varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL COMMENT 'その作品で流れたサイズ（→ song_size_variants）。NULL なら指定なし',
  -- クレジットの画面に出た曲名の誤記（画面の曲名を丸ごと、文字もそのまま）。NULL なら誤記なし。
  -- クレジットの主題歌の行でだけ、取り消し線で出してから正しい曲名（songs.title）を続ける。
  `title_misprint_text`     varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- クレジットの画面に出た曲名の表記（誤記ではない表記違い）。入っていればクレジットの主題歌の行の曲名をこの表記で出す
  -- （打ち消し線なし、リンク先は曲のまま）。NULL なら songs.title。title_misprint_text と両方あるときは誤記を優先し、この表記は使わない。
  `title_credited_text`     varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT 'クレジットの画面に出た曲名の表記（誤記ではない表記違い）。入っていればクレジットの行の曲名をこの表記で出す（打ち消し線なし、リンク先は曲のまま）',
  -- その回（その映画）ではインストゥルメンタルで使った印。紐付ける録音は元の歌の録音のまま。
  -- クレジットの曲名に「（インストゥルメンタル）」を添え、テンプレでは {?INSTRUMENTAL} で書き分ける。
  `is_instrumental`         tinyint(1) NOT NULL DEFAULT 0,
  `notes`                   text  CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`              timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`              timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`              varchar(64)  DEFAULT NULL,
  `updated_by`              varchar(64)  DEFAULT NULL,
  PRIMARY KEY (`series_id`,`is_broadcast_only`,`theme_kind`,`seq`),
  KEY `ix_sts_song_recording` (`song_recording_id`),
  KEY `ix_sts_song_size` (`song_size_variant_code`),
  CONSTRAINT `fk_sts_series`         FOREIGN KEY (`series_id`)         REFERENCES `series`          (`series_id`)         ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_sts_song_recording` FOREIGN KEY (`song_recording_id`) REFERENCES `song_recordings` (`song_recording_id`) ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_sts_song_size`      FOREIGN KEY (`song_size_variant_code`) REFERENCES `song_size_variants` (`variant_code`) ON DELETE RESTRICT ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `episode_uses`
-- 各エピソードのパート（アバン・OP・A パート・B パート・ED・予告 等）で使用された
-- 音声コンテンツ（歌・劇伴・ドラマパート・ラジオ・ジングル・その他）を記録するテーブル。
-- content_kind_code で SONG / BGM / DRAMA / RADIO / JINGLE / OTHER を区別し、
-- SONG なら song_recording_id、BGM なら (bgm_series_id, bgm_m_no_detail) を非 NULL とする
-- 整合性制約はトリガー側で担保（MySQL 8.0 では FK と参照アクションを含む CHECK が併用不可）。
-- SiteBuilder のエピソード詳細・劇伴詳細「使用回数」・楽曲詳細「使用エピソード」逆引きで使う。
--
DROP TABLE IF EXISTS `episode_uses`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `episode_uses` (
  `episode_id`        int                NOT NULL                COMMENT '対象エピソード（→ episodes.episode_id）',
  `part_kind`         varchar(32)        CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL
                                                                COMMENT 'パート種別（→ part_types.part_type）',
  `use_order`         tinyint unsigned   NOT NULL                COMMENT 'パート内の使用順（1 始まり）',
  `sub_order`         tinyint unsigned   NOT NULL DEFAULT 0      COMMENT '同 use_order 内のサブ順（メドレー時の連続曲の細分）',

  `content_kind_code` varchar(32)        CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL DEFAULT 'OTHER'
                                                                COMMENT '内容種別（→ track_content_kinds.kind_code、SONG/BGM/DRAMA/RADIO/JINGLE/OTHER）',

  -- SONG 用参照列。content_kind_code = SONG のときのみ非 NULL を許可（トリガで担保）。
  `song_recording_id`      int           DEFAULT NULL            COMMENT 'SONG 時：→ song_recordings.song_recording_id',
  `song_size_variant_code` varchar(32)   CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL
                                                                COMMENT 'SONG 時：歌のサイズ違い（→ song_size_variants.variant_code）',
  `song_part_variant_code` varchar(32)   CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL
                                                                COMMENT 'SONG 時：歌のパート違い（→ song_part_variants.variant_code）',

  -- BGM 用参照列。content_kind_code = BGM のときのみ両方 NOT NULL を要求（トリガで担保）。
  `bgm_series_id`     int                DEFAULT NULL            COMMENT 'BGM 時：→ bgm_cues.series_id（複合 FK 第 1 列）',
  `bgm_m_no_detail`   varchar(255)       CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL
                                                                COMMENT 'BGM 時：→ bgm_cues.m_no_detail（複合 FK 第 2 列）',

  -- テキスト系（DRAMA / RADIO / JINGLE / OTHER）の表示文字列。SONG / BGM では用途外。
  `use_title_override` varchar(255)      CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL
                                                                COMMENT '内容種別がテキスト系のときの表示文字列。歌・劇伴では使わない',

  -- 補助情報（任意）
  `scene_label`       varchar(255)       CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL
                                                                COMMENT '使用シーンの説明（例: ほのかとなぎさの再会）',
  `duration_seconds`  smallint unsigned  DEFAULT NULL            COMMENT '使用尺（秒）',
  `part_offset_ms` int unsigned DEFAULT NULL COMMENT 'パートの頭から使用が始まるまでの位置（ミリ秒）。分からなければ NULL',
  `duration_ms` int unsigned DEFAULT NULL COMMENT '使用尺（ミリ秒）。分からなければ NULL。duration_seconds は秒の値',
  `notes`             varchar(1024)      DEFAULT NULL            COMMENT '備考',
  `is_broadcast_only` tinyint(1)         NOT NULL DEFAULT 0      COMMENT '本放送のみ使用された場合に立てるフラグ',
  `is_listed` tinyint NOT NULL DEFAULT 1 COMMENT '1=使用曲の一覧に載せる行、0=記録だけして一覧には載せない行（OP・ED・予告などのパートの行は行ごとに選ぶ）',

  -- 監査
  `created_at`        timestamp          NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`        timestamp          NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`        varchar(64)        DEFAULT NULL,
  `updated_by`        varchar(64)        DEFAULT NULL,

  PRIMARY KEY (`episode_id`, `part_kind`, `use_order`, `sub_order`),
  KEY `ix_episode_uses_content_kind` (`content_kind_code`),
  KEY `ix_episode_uses_song_recording` (`song_recording_id`),
  KEY `ix_episode_uses_song_size` (`song_size_variant_code`),
  KEY `ix_episode_uses_song_part` (`song_part_variant_code`),
  -- 「この M ナンバーが使われたエピソード」逆引き用の重要インデックス。
  -- BGM 詳細ページ（将来）と SiteBuilder のシリーズ詳細「劇伴使用回数」列で使う。
  KEY `ix_episode_uses_bgm_ref` (`bgm_series_id`, `bgm_m_no_detail`),

  CONSTRAINT `fk_episode_uses_episode`
    FOREIGN KEY (`episode_id`) REFERENCES `episodes` (`episode_id`)
    ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_episode_uses_part_type`
    FOREIGN KEY (`part_kind`) REFERENCES `part_types` (`part_type`),
  CONSTRAINT `fk_episode_uses_content_kind`
    FOREIGN KEY (`content_kind_code`) REFERENCES `track_content_kinds` (`kind_code`),
  CONSTRAINT `fk_episode_uses_song_recording`
    FOREIGN KEY (`song_recording_id`) REFERENCES `song_recordings` (`song_recording_id`)
    ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_episode_uses_song_size`
    FOREIGN KEY (`song_size_variant_code`) REFERENCES `song_size_variants` (`variant_code`),
  CONSTRAINT `fk_episode_uses_song_part`
    FOREIGN KEY (`song_part_variant_code`) REFERENCES `song_part_variants` (`variant_code`),
  CONSTRAINT `fk_episode_uses_bgm_cue`
    FOREIGN KEY (`bgm_series_id`, `bgm_m_no_detail`) REFERENCES `bgm_cues` (`series_id`, `m_no_detail`)
    ON DELETE SET NULL ON UPDATE CASCADE,

  CONSTRAINT `ck_episode_uses_use_order_pos`
    CHECK ((`use_order` >= 1))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

-- 注意：episode_uses の content_kind_code ⇄ 各参照列の整合性は、本 schema.sql には
-- トリガ定義を含めない（純粋なテーブル定義スナップショットとする）。
-- trg_episode_uses_bi_fk_consistency / trg_episode_uses_bu_fk_consistency を
-- 別途適用する想定。

--
-- Table structure for table `series_uses`
-- 話を持たない作品（映画など）の中で使用された音声コンテンツを、作品ごとに記録するテーブル。
-- 中身は episode_uses と同じで、パートが無いぶん、位置は作品の本編の頭からのミリ秒（offset_ms）で持つ。
-- サイトに出すのは、series.is_uses_published = 1 の作品の、is_listed = 1 の行だけ。
--
DROP TABLE IF EXISTS `series_uses`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `series_uses` (
  `series_id`         int                NOT NULL                COMMENT '対象の作品（→ series.series_id）。話を持たない作品（映画など）',
  `use_order`         smallint unsigned  NOT NULL                COMMENT '作品の中の使用順（1 始まり。本編の頭からの位置の順）',
  `sub_order`         tinyint unsigned   NOT NULL DEFAULT 0      COMMENT '同 use_order 内のサブ順（メドレー時の連続曲の細分）',

  `content_kind_code` varchar(32)        CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL DEFAULT 'OTHER'
                                                                COMMENT '内容種別（→ track_content_kinds.kind_code、SONG/BGM/DRAMA/RADIO/JINGLE/OTHER）',

  `song_recording_id`      int           DEFAULT NULL            COMMENT 'SONG 時：→ song_recordings.song_recording_id',
  `song_size_variant_code` varchar(32)   CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL
                                                                COMMENT 'SONG 時：歌のサイズ違い（→ song_size_variants.variant_code）',
  `song_part_variant_code` varchar(32)   CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL
                                                                COMMENT 'SONG 時：歌のパート違い（→ song_part_variants.variant_code）',

  `bgm_series_id`     int                DEFAULT NULL            COMMENT 'BGM 時：→ bgm_cues.series_id（複合 FK 第 1 列）',
  `bgm_m_no_detail`   varchar(255)       CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL
                                                                COMMENT 'BGM 時：→ bgm_cues.m_no_detail（複合 FK 第 2 列）',

  `use_title_override` varchar(255)      CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL
                                                                COMMENT '内容種別がテキスト系のときの表示文字列。歌・劇伴では使わない',

  `scene_label`       varchar(255)       CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL
                                                                COMMENT '使用シーンの説明',
  `duration_seconds`  smallint unsigned  DEFAULT NULL            COMMENT '使用尺（秒）',
  `offset_ms`         int unsigned       DEFAULT NULL            COMMENT '作品の本編の頭から使用が始まるまでの位置（ミリ秒）。分からなければ NULL',
  `duration_ms`       int unsigned       DEFAULT NULL            COMMENT '使用尺（ミリ秒）。分からなければ NULL。duration_seconds は秒の値',
  `notes`             varchar(1024)      DEFAULT NULL            COMMENT '備考',
  `is_listed`         tinyint            NOT NULL DEFAULT 1      COMMENT '1=使用曲の一覧に載せる行、0=記録だけして一覧には載せない行',

  `created_at`        timestamp          NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`        timestamp          NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`        varchar(64)        DEFAULT NULL,
  `updated_by`        varchar(64)        DEFAULT NULL,

  PRIMARY KEY (`series_id`, `use_order`, `sub_order`),
  KEY `ix_series_uses_content_kind` (`content_kind_code`),
  KEY `ix_series_uses_song_recording` (`song_recording_id`),
  KEY `ix_series_uses_song_size` (`song_size_variant_code`),
  KEY `ix_series_uses_song_part` (`song_part_variant_code`),
  KEY `ix_series_uses_bgm_ref` (`bgm_series_id`, `bgm_m_no_detail`),

  CONSTRAINT `fk_series_uses_series`
    FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`)
    ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_series_uses_content_kind`
    FOREIGN KEY (`content_kind_code`) REFERENCES `track_content_kinds` (`kind_code`),
  CONSTRAINT `fk_series_uses_song_recording`
    FOREIGN KEY (`song_recording_id`) REFERENCES `song_recordings` (`song_recording_id`)
    ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_series_uses_song_size`
    FOREIGN KEY (`song_size_variant_code`) REFERENCES `song_size_variants` (`variant_code`),
  CONSTRAINT `fk_series_uses_song_part`
    FOREIGN KEY (`song_part_variant_code`) REFERENCES `song_part_variants` (`variant_code`),
  CONSTRAINT `fk_series_uses_bgm_cue`
    FOREIGN KEY (`bgm_series_id`, `bgm_m_no_detail`) REFERENCES `bgm_cues` (`series_id`, `m_no_detail`)
    ON DELETE SET NULL ON UPDATE CASCADE,

  CONSTRAINT `ck_series_uses_use_order_pos`
    CHECK ((`use_order` >= 1))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Triggers for tables `credits` and `credit_block_entries`
-- MySQL 8.0 では FK の参照アクション列を CHECK に含められない（Error 3823）ため、
-- credits の scope_kind ⇄ series_id/episode_id 排他、および
-- credit_block_entries の entry_kind ⇄ 各参照列の整合性は、
-- いずれも BEFORE INSERT/UPDATE トリガーで担保する（tracks と同パターン）。
--

DROP TRIGGER IF EXISTS `trg_credits_bi_scope_consistency`;
DROP TRIGGER IF EXISTS `trg_credits_bu_scope_consistency`;
DROP TRIGGER IF EXISTS `trg_credit_block_entries_bi_consistency`;
DROP TRIGGER IF EXISTS `trg_credit_block_entries_bu_consistency`;

DELIMITER ;;

CREATE TRIGGER `trg_credits_bi_scope_consistency`
BEFORE INSERT ON `credits`
FOR EACH ROW
BEGIN
  IF NEW.scope_kind = 'SERIES' AND (NEW.series_id IS NULL OR NEW.episode_id IS NOT NULL) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credits: scope_kind=SERIES requires series_id NOT NULL and episode_id NULL';
  END IF;
  IF NEW.scope_kind = 'EPISODE' AND (NEW.episode_id IS NULL OR NEW.series_id IS NOT NULL) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credits: scope_kind=EPISODE requires episode_id NOT NULL and series_id NULL';
  END IF;
END;;

CREATE TRIGGER `trg_credits_bu_scope_consistency`
BEFORE UPDATE ON `credits`
FOR EACH ROW
BEGIN
  IF NEW.scope_kind = 'SERIES' AND (NEW.series_id IS NULL OR NEW.episode_id IS NOT NULL) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credits: scope_kind=SERIES requires series_id NOT NULL and episode_id NULL';
  END IF;
  IF NEW.scope_kind = 'EPISODE' AND (NEW.episode_id IS NULL OR NEW.series_id IS NOT NULL) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credits: scope_kind=EPISODE requires episode_id NOT NULL and series_id NULL';
  END IF;
END;;

CREATE TRIGGER `trg_credit_block_entries_bi_consistency`
BEFORE INSERT ON `credit_block_entries`
FOR EACH ROW
BEGIN
  IF NEW.entry_kind = 'PERSON' AND NEW.person_alias_id IS NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: entry_kind=PERSON requires person_alias_id';
  END IF;
  IF NEW.entry_kind = 'CHARACTER_VOICE' AND NEW.person_alias_id IS NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: entry_kind=CHARACTER_VOICE requires person_alias_id (the seiyuu side)';
  END IF;
  IF NEW.entry_kind = 'CHARACTER_VOICE' AND NEW.character_alias_id IS NULL AND (NEW.raw_character_text IS NULL OR NEW.raw_character_text = '') THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: entry_kind=CHARACTER_VOICE requires character_alias_id or raw_character_text';
  END IF;
  IF NEW.entry_kind = 'COMPANY' AND NEW.company_alias_id IS NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: entry_kind=COMPANY requires company_alias_id';
  END IF;
  IF NEW.entry_kind = 'LOGO' AND NEW.logo_id IS NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: entry_kind=LOGO requires logo_id';
  END IF;
  IF NEW.entry_kind = 'TEXT' AND (NEW.raw_text IS NULL OR NEW.raw_text = '') THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: entry_kind=TEXT requires non-empty raw_text';
  END IF;

  IF NEW.entry_kind <> 'PERSON' AND NEW.entry_kind <> 'CHARACTER_VOICE' AND NEW.person_alias_id IS NOT NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: person_alias_id allowed only for entry_kind in (PERSON, CHARACTER_VOICE)';
  END IF;
  IF NEW.entry_kind <> 'CHARACTER_VOICE' AND (NEW.character_alias_id IS NOT NULL OR (NEW.raw_character_text IS NOT NULL AND NEW.raw_character_text <> '')) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: character_alias_id / raw_character_text allowed only for entry_kind=CHARACTER_VOICE';
  END IF;
  IF NEW.entry_kind <> 'COMPANY' AND NEW.company_alias_id IS NOT NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: company_alias_id allowed only for entry_kind=COMPANY';
  END IF;
  IF NEW.entry_kind <> 'LOGO' AND NEW.logo_id IS NOT NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: logo_id allowed only for entry_kind=LOGO';
  END IF;
  IF NEW.entry_kind <> 'TEXT' AND NEW.raw_text IS NOT NULL AND NEW.raw_text <> '' THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: raw_text allowed only for entry_kind=TEXT';
  END IF;
  -- 所属の構造参照（企業屋号 / 人物名義）は最大 1 つ。両立は禁止（affiliation_text の併記は可）。
  IF NEW.affiliation_company_alias_id IS NOT NULL AND NEW.affiliation_person_alias_id IS NOT NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: affiliation_company_alias_id and affiliation_person_alias_id are mutually exclusive';
  END IF;
END;;

CREATE TRIGGER `trg_credit_block_entries_bu_consistency`
BEFORE UPDATE ON `credit_block_entries`
FOR EACH ROW
BEGIN
  IF NEW.entry_kind = 'PERSON' AND NEW.person_alias_id IS NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: entry_kind=PERSON requires person_alias_id';
  END IF;
  IF NEW.entry_kind = 'CHARACTER_VOICE' AND NEW.person_alias_id IS NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: entry_kind=CHARACTER_VOICE requires person_alias_id (the seiyuu side)';
  END IF;
  IF NEW.entry_kind = 'CHARACTER_VOICE' AND NEW.character_alias_id IS NULL AND (NEW.raw_character_text IS NULL OR NEW.raw_character_text = '') THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: entry_kind=CHARACTER_VOICE requires character_alias_id or raw_character_text';
  END IF;
  IF NEW.entry_kind = 'COMPANY' AND NEW.company_alias_id IS NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: entry_kind=COMPANY requires company_alias_id';
  END IF;
  IF NEW.entry_kind = 'LOGO' AND NEW.logo_id IS NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: entry_kind=LOGO requires logo_id';
  END IF;
  IF NEW.entry_kind = 'TEXT' AND (NEW.raw_text IS NULL OR NEW.raw_text = '') THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: entry_kind=TEXT requires non-empty raw_text';
  END IF;
  IF NEW.entry_kind <> 'PERSON' AND NEW.entry_kind <> 'CHARACTER_VOICE' AND NEW.person_alias_id IS NOT NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: person_alias_id allowed only for entry_kind in (PERSON, CHARACTER_VOICE)';
  END IF;
  IF NEW.entry_kind <> 'CHARACTER_VOICE' AND (NEW.character_alias_id IS NOT NULL OR (NEW.raw_character_text IS NOT NULL AND NEW.raw_character_text <> '')) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: character_alias_id / raw_character_text allowed only for entry_kind=CHARACTER_VOICE';
  END IF;
  IF NEW.entry_kind <> 'COMPANY' AND NEW.company_alias_id IS NOT NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: company_alias_id allowed only for entry_kind=COMPANY';
  END IF;
  IF NEW.entry_kind <> 'LOGO' AND NEW.logo_id IS NOT NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: logo_id allowed only for entry_kind=LOGO';
  END IF;
  IF NEW.entry_kind <> 'TEXT' AND NEW.raw_text IS NOT NULL AND NEW.raw_text <> '' THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: raw_text allowed only for entry_kind=TEXT';
  END IF;
  -- 所属の構造参照（企業屋号 / 人物名義）は最大 1 つ。両立は禁止（affiliation_text の併記は可）。
  IF NEW.affiliation_company_alias_id IS NOT NULL AND NEW.affiliation_person_alias_id IS NOT NULL THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'credit_block_entries: affiliation_company_alias_id and affiliation_person_alias_id are mutually exclusive';
  END IF;
END;;

DELIMITER ;

-- ===========================================================================
-- 音楽系クレジット構造化テーブル群
-- ===========================================================================

--
-- Table structure for table `person_alias_members`
-- ユニット名義の構成メンバー（連名の中身）。
-- メンバーは PERSON（人物名義）または CHARACTER（キャラクター名義）。
-- ユニットのネスト（ユニットがユニットを内包）はトリガーで禁止。
-- 自己参照禁止（自分自身を PERSON メンバーにする）も同トリガーで担保する。
-- MySQL 8.0.16+ の「FK 参照アクション列を CHECK で参照不可」(Error 3823) 制限のため、
-- CHECK 制約ではなくトリガーで担保する。
--
DROP TABLE IF EXISTS `person_alias_members`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `person_alias_members` (
  `parent_alias_id`            int              NOT NULL,
  `member_seq`                 tinyint unsigned NOT NULL,
  `member_kind`                enum('PERSON','CHARACTER') NOT NULL,
  `member_person_alias_id`     int              DEFAULT NULL,
  `member_character_alias_id`  int              DEFAULT NULL,
  -- CHARACTER メンバーを演じる声優の名義（→ person_aliases.alias_id）。任意。
  -- ユニット名義で歌唱された録音を、キャラ経由で声優の歌唱関与にも展開するために使う。
  -- PERSON メンバーでは常に NULL（CHECK で担保）。
  `member_voice_person_alias_id` int            DEFAULT NULL,
  -- CHARACTER メンバーの「/」で並べるもう一方の名義（→ character_aliases.alias_id）。任意。
  -- 変身前と変身後を並べる「夢原のぞみ/キュアドリーム(CV:三瓶由布子)」の後者。声優は member_voice_person_alias_id を共有する。
  -- PERSON メンバーでは常に NULL（CHECK で担保）。
  `member_slash_character_alias_id` int         DEFAULT NULL,
  `notes`                      text             CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`                 timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`                 timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`                 varchar(64)      DEFAULT NULL,
  `updated_by`                 varchar(64)      DEFAULT NULL,
  PRIMARY KEY (`parent_alias_id`, `member_seq`),
  UNIQUE KEY `uq_pam_person_member`    (`parent_alias_id`, `member_person_alias_id`),
  UNIQUE KEY `uq_pam_character_member` (`parent_alias_id`, `member_character_alias_id`),
  KEY `ix_pam_member_person`    (`member_person_alias_id`),
  KEY `ix_pam_member_character` (`member_character_alias_id`),
  KEY `ix_pam_member_voice`     (`member_voice_person_alias_id`),
  KEY `ix_pam_member_slash_character` (`member_slash_character_alias_id`),
  CONSTRAINT `ck_pam_kind_columns` CHECK (
       (`member_kind` = 'PERSON'    AND `member_person_alias_id`    IS NOT NULL AND `member_character_alias_id` IS NULL AND `member_voice_person_alias_id` IS NULL AND `member_slash_character_alias_id` IS NULL)
    OR (`member_kind` = 'CHARACTER' AND `member_character_alias_id` IS NOT NULL AND `member_person_alias_id`    IS NULL)
  ),
  CONSTRAINT `fk_pam_parent`    FOREIGN KEY (`parent_alias_id`)           REFERENCES `person_aliases`    (`alias_id`) ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_pam_person`    FOREIGN KEY (`member_person_alias_id`)    REFERENCES `person_aliases`    (`alias_id`) ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_pam_character` FOREIGN KEY (`member_character_alias_id`) REFERENCES `character_aliases` (`alias_id`) ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_pam_voice`     FOREIGN KEY (`member_voice_person_alias_id`) REFERENCES `person_aliases` (`alias_id`) ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_pam_slash_character` FOREIGN KEY (`member_slash_character_alias_id`) REFERENCES `character_aliases` (`alias_id`) ON DELETE RESTRICT ON UPDATE NO ACTION
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- ネスト禁止 + 自己参照禁止トリガー（PERSON メンバーのみ対象）
--
DELIMITER ;;
CREATE TRIGGER `tr_pam_no_nested_unit_bi`
BEFORE INSERT ON `person_alias_members`
FOR EACH ROW
BEGIN
  IF NEW.member_kind = 'PERSON' THEN
    IF NEW.member_person_alias_id IS NOT NULL
       AND NEW.member_person_alias_id = NEW.parent_alias_id THEN
      SIGNAL SQLSTATE '45000'
        SET MESSAGE_TEXT = 'unit cannot contain itself as a member';
    END IF;
    IF EXISTS (SELECT 1 FROM person_alias_members
               WHERE parent_alias_id = NEW.member_person_alias_id) THEN
      SIGNAL SQLSTATE '45000'
        SET MESSAGE_TEXT = 'unit cannot contain another unit (member is already a unit)';
    END IF;
    IF EXISTS (SELECT 1 FROM person_alias_members
               WHERE member_kind = 'PERSON'
                 AND member_person_alias_id = NEW.parent_alias_id) THEN
      SIGNAL SQLSTATE '45000'
        SET MESSAGE_TEXT = 'unit cannot be nested (parent is already a member of another unit)';
    END IF;
  END IF;
END;;

CREATE TRIGGER `tr_pam_no_nested_unit_bu`
BEFORE UPDATE ON `person_alias_members`
FOR EACH ROW
BEGIN
  IF NEW.member_kind = 'PERSON' THEN
    IF NEW.member_person_alias_id IS NOT NULL
       AND NEW.member_person_alias_id = NEW.parent_alias_id THEN
      SIGNAL SQLSTATE '45000'
        SET MESSAGE_TEXT = 'unit cannot contain itself as a member';
    END IF;
    IF EXISTS (SELECT 1 FROM person_alias_members
               WHERE parent_alias_id = NEW.member_person_alias_id) THEN
      SIGNAL SQLSTATE '45000'
        SET MESSAGE_TEXT = 'unit cannot contain another unit (member is already a unit)';
    END IF;
    IF EXISTS (SELECT 1 FROM person_alias_members
               WHERE member_kind = 'PERSON'
                 AND member_person_alias_id = NEW.parent_alias_id) THEN
      SIGNAL SQLSTATE '45000'
        SET MESSAGE_TEXT = 'unit cannot be nested (parent is already a member of another unit)';
    END IF;
  END IF;
END;;
DELIMITER ;

--
-- Table structure for table `song_credits`
-- 歌の作家連名（作詞 / 作曲 / 編曲）を順序付きで保持。
-- 既存 songs.{lyricist|composer|arranger}_name はフォールバックとして温存。
-- 盤に作家の所属が印刷されているとき（「岡部啓一(MONACA)」など）は affiliation_company_alias_id / affiliation_text に持つ。
--
DROP TABLE IF EXISTS `song_credits`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `song_credits` (
  `song_id`             int              NOT NULL,
  `credit_role`         varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `credit_seq`          tinyint unsigned NOT NULL,
  `person_alias_id`     int              NOT NULL,
  `role_label_text`     varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT '盤の役職の表記（役職名と違うときだけ）。役職の連名の先頭行の値を使う',
  `preceding_separator` varchar(8) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `affiliation_company_alias_id` int DEFAULT NULL COMMENT '名義に添える所属の会社名義（company_aliases.alias_id）',
  `affiliation_text`    varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT '会社マスタに無い所属の自由記述（会社名義があればそちらを使う）',
  -- 所属の出し方。NAME_WITH_COMPANY = 名義のあとに所属を添える（既定）、COMPANY_ONLY = 名義を出さず所属の会社名だけ
  -- （盤に団体名だけが載っているとき）、NAME_ONLY = 所属を持ったまま名義だけ（盤には名前だけだが実質はその団体の仕事のとき）。
  -- どれもデータは人物＋所属で持つ。COMPANY_ONLY で所属が無い行は名義に戻して出す。
  `affiliation_display` enum('NAME_WITH_COMPANY','COMPANY_ONLY','NAME_ONLY') NOT NULL DEFAULT 'NAME_WITH_COMPANY' COMMENT '所属の出し方（名義＋所属 / 所属の会社名だけ / 名義だけ）',
  `notes`               text             CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`          timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`          timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`          varchar(64)      DEFAULT NULL,
  `updated_by`          varchar(64)      DEFAULT NULL,
  PRIMARY KEY (`song_id`, `credit_role`, `credit_seq`),
  KEY `ix_song_credits_alias` (`person_alias_id`),
  KEY `ix_song_credits_aff_company` (`affiliation_company_alias_id`),
  KEY `ix_song_credits_role` (`credit_role`),
  KEY `ix_song_credits_song` (`song_id`),
  CONSTRAINT `ck_song_credits_seq_pos` CHECK (`credit_seq` >= 1),
  CONSTRAINT `fk_song_credits_song`  FOREIGN KEY (`song_id`)         REFERENCES `songs`          (`song_id`)  ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_song_credits_alias` FOREIGN KEY (`person_alias_id`) REFERENCES `person_aliases` (`alias_id`) ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_song_credits_role`  FOREIGN KEY (`credit_role`)     REFERENCES `roles`          (`role_code`) ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_song_credits_aff_company` FOREIGN KEY (`affiliation_company_alias_id`) REFERENCES `company_aliases` (`alias_id`) ON DELETE SET NULL ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `song_medley_parts`
-- メドレーの中の曲を順序付きで持つ対応表（1 行 = メドレーの中の 1 曲）。
-- source_song_id は原曲（版違いは表記どおりの版の曲）。原曲の曲名・作詞・作曲・編曲は原曲（songs / song_credits）から引く。
--
DROP TABLE IF EXISTS `song_medley_parts`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `song_medley_parts` (
  `medley_song_id`      int              NOT NULL,
  `part_seq`            tinyint unsigned NOT NULL,
  `source_song_id`      int              DEFAULT NULL,
  `notes`               text             CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`          timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`          timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`          varchar(64)      DEFAULT NULL,
  `updated_by`          varchar(64)      DEFAULT NULL,
  PRIMARY KEY (`medley_song_id`, `part_seq`),
  KEY `ix_song_medley_parts_source` (`source_song_id`),
  CONSTRAINT `ck_song_medley_parts_seq_pos` CHECK (`part_seq` >= 1),
  CONSTRAINT `fk_song_medley_parts_medley` FOREIGN KEY (`medley_song_id`) REFERENCES `songs` (`song_id`) ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_song_medley_parts_source` FOREIGN KEY (`source_song_id`) REFERENCES `songs` (`song_id`) ON DELETE SET NULL ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `song_recording_singers`
-- 歌唱者連名。billing_kind = PERSON / CHARACTER_WITH_CV の 2 値。
-- 既存 song_recordings.singer_name はフォールバックとして温存。
--
DROP TABLE IF EXISTS `song_recording_singers`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `song_recording_singers` (
  `song_recording_id`         int              NOT NULL,
  `role_code`                 varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL DEFAULT 'VOCALS',
  `singer_seq`                tinyint unsigned NOT NULL,
  `billing_kind`              enum('PERSON','CHARACTER_WITH_CV') NOT NULL,
  `person_alias_id`           int              DEFAULT NULL,
  `character_alias_id`        int              DEFAULT NULL,
  `voice_person_alias_id`     int              DEFAULT NULL,
  `slash_person_alias_id`     int              DEFAULT NULL,
  `slash_character_alias_id`  int              DEFAULT NULL,
  -- CHARACTER_WITH_CV の行の 2 人目の声優の名義（→ person_aliases.alias_id）。任意。
  -- 1 つのキャラを姿によって 2 人の声優が演じる歌唱を「キャラ(CV:声優1 / 声優2)」と出す。PERSON の行では常に NULL（CHECK で担保）。
  `slash_voice_person_alias_id` int            DEFAULT NULL,
  `preceding_separator`       varchar(8) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `affiliation_text`          varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- CHARACTER_WITH_CV 行の声優の前に置く記号（「キャラ(CV:声優)」の "CV:" を初出盤の表記どおりに。例: "CV."）。NULL なら "CV:"。
  `cv_label`                  varchar(8) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- PERSON 行の名義がユニット名義のとき、表示でユニット名の後ろにメンバーを括弧書きで展開するか（1=展開）。
  -- 同じユニットでも歌の行では展開し、コーラスの行では名前だけ出す、のように行ごとに選ぶ。
  `expand_unit_members`       tinyint(1)       NOT NULL DEFAULT 0,
  `notes`                     text             CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`                timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`                timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`                varchar(64)      DEFAULT NULL,
  `updated_by`                varchar(64)      DEFAULT NULL,
  PRIMARY KEY (`song_recording_id`, `role_code`, `singer_seq`),
  KEY `ix_srs_role`            (`role_code`),
  KEY `ix_srs_person`          (`person_alias_id`),
  KEY `ix_srs_character`       (`character_alias_id`),
  KEY `ix_srs_voice`           (`voice_person_alias_id`),
  KEY `ix_srs_slash_person`    (`slash_person_alias_id`),
  KEY `ix_srs_slash_character` (`slash_character_alias_id`),
  KEY `ix_srs_slash_voice`     (`slash_voice_person_alias_id`),
  CONSTRAINT `ck_srs_seq_pos` CHECK (`singer_seq` >= 1),
  CONSTRAINT `ck_srs_kind_columns` CHECK (
       (`billing_kind` = 'PERSON'
          AND `person_alias_id`       IS NOT NULL
          AND `character_alias_id`    IS NULL
          AND `voice_person_alias_id` IS NULL
          AND `slash_character_alias_id` IS NULL
          AND `slash_voice_person_alias_id` IS NULL)
    OR (`billing_kind` = 'CHARACTER_WITH_CV'
          AND `character_alias_id`    IS NOT NULL
          AND `voice_person_alias_id` IS NOT NULL
          AND `person_alias_id`       IS NULL
          AND `slash_person_alias_id` IS NULL)
  ),
  CONSTRAINT `fk_srs_recording`        FOREIGN KEY (`song_recording_id`)        REFERENCES `song_recordings`   (`song_recording_id`) ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_srs_role`             FOREIGN KEY (`role_code`)                REFERENCES `roles`             (`role_code`)         ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_srs_person`           FOREIGN KEY (`person_alias_id`)          REFERENCES `person_aliases`    (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_srs_character`        FOREIGN KEY (`character_alias_id`)       REFERENCES `character_aliases` (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_srs_voice`            FOREIGN KEY (`voice_person_alias_id`)    REFERENCES `person_aliases`    (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_srs_slash_person`     FOREIGN KEY (`slash_person_alias_id`)    REFERENCES `person_aliases`    (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_srs_slash_character`  FOREIGN KEY (`slash_character_alias_id`) REFERENCES `character_aliases` (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_srs_slash_voice`      FOREIGN KEY (`slash_voice_person_alias_id`) REFERENCES `person_aliases` (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `bgm_cue_credits`
-- 劇伴の作家連名（作曲 / 編曲）。bgm_cues は (series_id, m_no_detail) 複合 PK。
-- 既存 bgm_cues.{composer|arranger}_name はフォールバックとして温存。
--
DROP TABLE IF EXISTS `music_credits`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
-- 音盤のブックレットに載る音楽クレジット（演奏・コーラス等 / レコーディング / 音盤製作）。
-- 1 行 = 1 名義。紐付け先は曲・録音・劇伴セッション・商品のいずれか 1 つ。
CREATE TABLE `music_credits` (
  `music_credit_id`              int NOT NULL AUTO_INCREMENT,
  -- 紐付け先。target_kind に対応する列だけを埋める（ck_music_credits_target）。
  `target_kind`                  enum('SONG','SONG_RECORDING','BGM_SESSION','PRODUCT') NOT NULL,
  `song_id`                      int DEFAULT NULL,
  `song_recording_id`            int DEFAULT NULL,
  `bgm_series_id`                int DEFAULT NULL,
  `bgm_session_no`               tinyint unsigned DEFAULT NULL,
  `product_catalog_no`           varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL,
  `role_code`                    varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  -- 紐付け先の中での表示順（盤の並び）。同じ役職の連名はこの順に並ぶ。
  `credit_seq`                   smallint unsigned NOT NULL,
  `entry_kind`                   enum('PERSON','CHARACTER','COMPANY','TEXT') NOT NULL,
  `person_alias_id`              int DEFAULT NULL,
  `character_alias_id`           int DEFAULT NULL,
  `company_alias_id`             int DEFAULT NULL,
  -- TEXT のときの表記（名義マスタに載せない名前）。
  `raw_text`                     varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- 盤の印刷表記が名義の表記と違うとき（ローマ字・大文字小文字・空白・誤記）の印刷どおりの表記。
  `printed_text`                 varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- printed_text が誤記（Fanky Y.K. など）なら 1。
  `is_misprint`                  tinyint(1) NOT NULL DEFAULT 0,
  -- 盤の役職の印刷表記（Guiter / Condu / レコーディングコーディネイト など）。NULL なら役職名で出す。
  `role_label_text`              varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- 編成の注記（Tp.3 / 86443 / ×8 / Vn×6、Vc×2 / 302st.304st. など）。
  `ensemble_note`                varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- 所属。屋号が名義マスタにあれば affiliation_company_alias_id、無ければ affiliation_text。
  `affiliation_company_alias_id` int DEFAULT NULL,
  `affiliation_text`             varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- 直前の名義との区切り（／ , & 、 など）。先頭や役職の切り替わりでは NULL。
  `preceding_separator`          varchar(8) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  -- このクレジットの根拠にした盤。
  `source_product_catalog_no`    varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL,
  `notes`                        text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`                   timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`                   timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`                   varchar(64) DEFAULT NULL,
  `updated_by`                   varchar(64) DEFAULT NULL,
  PRIMARY KEY (`music_credit_id`),
  KEY `ix_music_credits_song` (`song_id`),
  KEY `ix_music_credits_recording` (`song_recording_id`),
  KEY `ix_music_credits_session` (`bgm_series_id`, `bgm_session_no`),
  KEY `ix_music_credits_product` (`product_catalog_no`),
  KEY `ix_music_credits_role` (`role_code`),
  KEY `ix_music_credits_person` (`person_alias_id`),
  KEY `ix_music_credits_character` (`character_alias_id`),
  KEY `ix_music_credits_company` (`company_alias_id`),
  KEY `ix_music_credits_affiliation` (`affiliation_company_alias_id`),
  KEY `ix_music_credits_source` (`source_product_catalog_no`),
  -- CHECK が参照する列の FK は参照動作を RESTRICT に限る（MySQL は CASCADE / SET NULL の列を CHECK で参照できない）。
  CONSTRAINT `fk_music_credits_song`        FOREIGN KEY (`song_id`)           REFERENCES `songs` (`song_id`)                    ON DELETE RESTRICT ON UPDATE RESTRICT,
  CONSTRAINT `fk_music_credits_recording`   FOREIGN KEY (`song_recording_id`) REFERENCES `song_recordings` (`song_recording_id`) ON DELETE RESTRICT ON UPDATE RESTRICT,
  CONSTRAINT `fk_music_credits_session`     FOREIGN KEY (`bgm_series_id`, `bgm_session_no`) REFERENCES `bgm_sessions` (`series_id`, `session_no`) ON DELETE RESTRICT ON UPDATE RESTRICT,
  CONSTRAINT `fk_music_credits_product`     FOREIGN KEY (`product_catalog_no`) REFERENCES `products` (`product_catalog_no`) ON DELETE RESTRICT ON UPDATE RESTRICT,
  CONSTRAINT `fk_music_credits_role`        FOREIGN KEY (`role_code`)         REFERENCES `roles` (`role_code`)                  ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_music_credits_person`      FOREIGN KEY (`person_alias_id`)   REFERENCES `person_aliases` (`alias_id`)          ON DELETE RESTRICT ON UPDATE RESTRICT,
  CONSTRAINT `fk_music_credits_character`   FOREIGN KEY (`character_alias_id`) REFERENCES `character_aliases` (`alias_id`)      ON DELETE RESTRICT ON UPDATE RESTRICT,
  CONSTRAINT `fk_music_credits_company`     FOREIGN KEY (`company_alias_id`)  REFERENCES `company_aliases` (`alias_id`)         ON DELETE RESTRICT ON UPDATE RESTRICT,
  CONSTRAINT `fk_music_credits_affiliation` FOREIGN KEY (`affiliation_company_alias_id`) REFERENCES `company_aliases` (`alias_id`) ON DELETE RESTRICT ON UPDATE RESTRICT,
  CONSTRAINT `fk_music_credits_source`      FOREIGN KEY (`source_product_catalog_no`) REFERENCES `products` (`product_catalog_no`) ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `ck_music_credits_target` CHECK (
       (`target_kind` = 'SONG'           AND `song_id` IS NOT NULL AND `song_recording_id` IS NULL AND `bgm_series_id` IS NULL AND `bgm_session_no` IS NULL AND `product_catalog_no` IS NULL)
    OR (`target_kind` = 'SONG_RECORDING' AND `song_id` IS NULL AND `song_recording_id` IS NOT NULL AND `bgm_series_id` IS NULL AND `bgm_session_no` IS NULL AND `product_catalog_no` IS NULL)
    OR (`target_kind` = 'BGM_SESSION'    AND `song_id` IS NULL AND `song_recording_id` IS NULL AND `bgm_series_id` IS NOT NULL AND `bgm_session_no` IS NOT NULL AND `product_catalog_no` IS NULL)
    OR (`target_kind` = 'PRODUCT'        AND `song_id` IS NULL AND `song_recording_id` IS NULL AND `bgm_series_id` IS NULL AND `bgm_session_no` IS NULL AND `product_catalog_no` IS NOT NULL)),
  CONSTRAINT `ck_music_credits_entry` CHECK (
       (`entry_kind` = 'PERSON'    AND `person_alias_id` IS NOT NULL AND `character_alias_id` IS NULL AND `company_alias_id` IS NULL)
    OR (`entry_kind` = 'CHARACTER' AND `person_alias_id` IS NULL AND `character_alias_id` IS NOT NULL AND `company_alias_id` IS NULL)
    OR (`entry_kind` = 'COMPANY'   AND `person_alias_id` IS NULL AND `character_alias_id` IS NULL AND `company_alias_id` IS NOT NULL)
    OR (`entry_kind` = 'TEXT'      AND `person_alias_id` IS NULL AND `character_alias_id` IS NULL AND `company_alias_id` IS NULL AND `raw_text` IS NOT NULL)),
  CONSTRAINT `ck_music_credits_seq_pos` CHECK (`credit_seq` >= 1)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

DROP TABLE IF EXISTS `bgm_cue_credits`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `bgm_cue_credits` (
  `series_id`           int              NOT NULL,
  `m_no_detail`         varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `credit_role`         varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `credit_seq`          tinyint unsigned NOT NULL,
  `entry_kind`          enum('PERSON','TEXT') NOT NULL DEFAULT 'PERSON' COMMENT '行の種類（PERSON＝名義の行 / TEXT＝名義を持たない文字だけの行）',
  `person_alias_id`     int              DEFAULT NULL COMMENT 'PERSON の行の名義（person_aliases.alias_id）。TEXT の行では NULL',
  `raw_text`            varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT 'TEXT の行の表記（「不詳」など）',
  `preceding_separator` varchar(8) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `affiliation_company_alias_id` int DEFAULT NULL COMMENT '名義に添える所属の会社名義（company_aliases.alias_id）',
  `affiliation_text`    varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT '会社マスタに無い所属の自由記述（会社名義があればそちらを使う）',
  `affiliation_display` enum('NAME_WITH_COMPANY','COMPANY_ONLY','NAME_ONLY') NOT NULL DEFAULT 'NAME_WITH_COMPANY' COMMENT '所属の出し方（名義＋所属 / 所属の会社名だけ / 名義だけ）',
  `notes`               text             CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`          timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`          timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`          varchar(64)      DEFAULT NULL,
  `updated_by`          varchar(64)      DEFAULT NULL,
  PRIMARY KEY (`series_id`, `m_no_detail`, `credit_role`, `credit_seq`),
  KEY `ix_bgm_cue_credits_alias` (`person_alias_id`),
  KEY `ix_bgm_cue_credits_role` (`credit_role`),
  KEY `ix_bgm_cue_credits_cue` (`series_id`, `m_no_detail`),
  KEY `ix_bgm_cue_credits_aff_company` (`affiliation_company_alias_id`),
  CONSTRAINT `ck_bgm_cue_credits_seq_pos` CHECK (`credit_seq` >= 1),
  CONSTRAINT `fk_bgm_cue_credits_cue`   FOREIGN KEY (`series_id`, `m_no_detail`) REFERENCES `bgm_cues` (`series_id`, `m_no_detail`) ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_bgm_cue_credits_alias` FOREIGN KEY (`person_alias_id`)          REFERENCES `person_aliases` (`alias_id`)            ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_bgm_cue_credits_role`  FOREIGN KEY (`credit_role`)              REFERENCES `roles`          (`role_code`)           ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_bgm_cue_credits_aff_company` FOREIGN KEY (`affiliation_company_alias_id`) REFERENCES `company_aliases` (`alias_id`) ON DELETE SET NULL ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Triggers for table `bgm_cue_credits`
-- 行の種類（entry_kind）と名義・文字・所属の列の整合性は、credit_block_entries と同じく
-- BEFORE INSERT/UPDATE トリガーで担保する（MySQL 8.0 では FK の参照アクション列を CHECK に含められないため）。
--   PERSON … person_alias_id 必須、raw_text は NULL
--   TEXT   … raw_text 必須（空文字不可）、person_alias_id・affiliation_company_alias_id・affiliation_text は NULL
--

DROP TRIGGER IF EXISTS `trg_bgm_cue_credits_bi_consistency`;
DROP TRIGGER IF EXISTS `trg_bgm_cue_credits_bu_consistency`;

DELIMITER ;;

CREATE TRIGGER `trg_bgm_cue_credits_bi_consistency`
BEFORE INSERT ON `bgm_cue_credits`
FOR EACH ROW
BEGIN
  IF NEW.entry_kind = 'PERSON' AND (NEW.person_alias_id IS NULL OR NEW.raw_text IS NOT NULL) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'bgm_cue_credits: entry_kind=PERSON requires person_alias_id and no raw_text';
  END IF;
  IF NEW.entry_kind = 'TEXT' AND (NEW.raw_text IS NULL OR NEW.raw_text = '' OR NEW.person_alias_id IS NOT NULL
                                  OR NEW.affiliation_company_alias_id IS NOT NULL OR NEW.affiliation_text IS NOT NULL) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'bgm_cue_credits: entry_kind=TEXT requires non-empty raw_text and no person_alias_id / affiliation';
  END IF;
END;;

CREATE TRIGGER `trg_bgm_cue_credits_bu_consistency`
BEFORE UPDATE ON `bgm_cue_credits`
FOR EACH ROW
BEGIN
  IF NEW.entry_kind = 'PERSON' AND (NEW.person_alias_id IS NULL OR NEW.raw_text IS NOT NULL) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'bgm_cue_credits: entry_kind=PERSON requires person_alias_id and no raw_text';
  END IF;
  IF NEW.entry_kind = 'TEXT' AND (NEW.raw_text IS NULL OR NEW.raw_text = '' OR NEW.person_alias_id IS NOT NULL
                                  OR NEW.affiliation_company_alias_id IS NOT NULL OR NEW.affiliation_text IS NOT NULL) THEN
    SIGNAL SQLSTATE '45000'
      SET MESSAGE_TEXT = 'bgm_cue_credits: entry_kind=TEXT requires non-empty raw_text and no person_alias_id / affiliation';
  END IF;
END;;

DELIMITER ;

--
-- Table structure for table `bgm_cue_singers`
-- 劇伴の曲の歌い手（スキャットなど）の連名。列は song_recording_singers と同じ（billing_kind = PERSON / CHARACTER_WITH_CV）。
-- bgm_cues は (series_id, m_no_detail) 複合 PK。M 番号の付け替え・削除には bgm_cue_credits と同じく CASCADE で付いていく。
--
DROP TABLE IF EXISTS `bgm_cue_singers`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `bgm_cue_singers` (
  `series_id`                 int              NOT NULL,
  `m_no_detail`               varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `role_code`                 varchar(64)      NOT NULL DEFAULT 'VOCALS',
  `singer_seq`                tinyint unsigned NOT NULL,
  `billing_kind`              enum('PERSON','CHARACTER_WITH_CV') NOT NULL,
  `person_alias_id`           int              DEFAULT NULL,
  `character_alias_id`        int              DEFAULT NULL,
  `voice_person_alias_id`     int              DEFAULT NULL,
  `slash_person_alias_id`     int              DEFAULT NULL,
  `slash_character_alias_id`  int              DEFAULT NULL,
  `preceding_separator`       varchar(8) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `affiliation_text`          varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `expand_unit_members`       tinyint(1)       NOT NULL DEFAULT 0,
  `notes`                     text             CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`                timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`                timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`                varchar(64)      DEFAULT NULL,
  `updated_by`                varchar(64)      DEFAULT NULL,
  PRIMARY KEY (`series_id`, `m_no_detail`, `role_code`, `singer_seq`),
  KEY `ix_bcs_role`            (`role_code`),
  KEY `ix_bcs_person`          (`person_alias_id`),
  KEY `ix_bcs_character`       (`character_alias_id`),
  KEY `ix_bcs_voice`           (`voice_person_alias_id`),
  KEY `ix_bcs_slash_person`    (`slash_person_alias_id`),
  KEY `ix_bcs_slash_character` (`slash_character_alias_id`),
  CONSTRAINT `ck_bcs_seq_pos` CHECK (`singer_seq` >= 1),
  CONSTRAINT `ck_bcs_kind_columns` CHECK (
       (`billing_kind` = 'PERSON'
          AND `person_alias_id`       IS NOT NULL
          AND `character_alias_id`    IS NULL
          AND `voice_person_alias_id` IS NULL
          AND `slash_character_alias_id` IS NULL)
    OR (`billing_kind` = 'CHARACTER_WITH_CV'
          AND `character_alias_id`    IS NOT NULL
          AND `voice_person_alias_id` IS NOT NULL
          AND `person_alias_id`       IS NULL
          AND `slash_person_alias_id` IS NULL)
  ),
  CONSTRAINT `fk_bcs_cue`              FOREIGN KEY (`series_id`, `m_no_detail`)  REFERENCES `bgm_cues`          (`series_id`, `m_no_detail`) ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_bcs_role`             FOREIGN KEY (`role_code`)                REFERENCES `roles`             (`role_code`)         ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_bcs_person`           FOREIGN KEY (`person_alias_id`)          REFERENCES `person_aliases`    (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_bcs_character`        FOREIGN KEY (`character_alias_id`)       REFERENCES `character_aliases` (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_bcs_voice`            FOREIGN KEY (`voice_person_alias_id`)    REFERENCES `person_aliases`    (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_bcs_slash_person`     FOREIGN KEY (`slash_person_alias_id`)    REFERENCES `person_aliases`    (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_bcs_slash_character`  FOREIGN KEY (`slash_character_alias_id`) REFERENCES `character_aliases` (`alias_id`)          ON DELETE RESTRICT ON UPDATE NO ACTION
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `musical_works`
-- 曲（著作物）。歌でも劇伴でもない、JASRAC に登録された曲だけを入れる
-- （例：メドレーの劇伴の中にだけ出てくる曲で、どの盤にも単独では入っていないもの）。
-- 歌は songs、劇伴は bgm_cues で持ち、ここには入れない。劇伴の曲からは bgm_cue_source_parts で参照する。
--
DROP TABLE IF EXISTS `musical_works`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `musical_works` (
  `work_id`             int              NOT NULL AUTO_INCREMENT,
  `title`               varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `title_kana`          varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `jasrac_work_code`    varchar(16)  CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL COMMENT 'JASRAC の作品コード（例 242-0576-1）',
  `iswc`                varchar(20)  CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL COMMENT 'ISWC（例 T-927.548.991-3）',
  `notes`               text             CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`          timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`          timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`          varchar(64)      DEFAULT NULL,
  `updated_by`          varchar(64)      DEFAULT NULL,
  `is_deleted`          tinyint          NOT NULL DEFAULT '0',
  PRIMARY KEY (`work_id`),
  UNIQUE KEY `uq_musical_works_jasrac` (`jasrac_work_code`),
  UNIQUE KEY `uq_musical_works_iswc` (`iswc`),
  KEY `ix_musical_works_title` (`title`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `musical_work_credits`
-- 曲（著作物）の作家の連名。列は bgm_cue_credits と同じ流儀で、役職は song_credits と同じ役職コード
-- （LYRICS / COMPOSITION / ARRANGEMENT など）。曲（著作物）の削除には CASCADE で付いていく。
--
DROP TABLE IF EXISTS `musical_work_credits`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `musical_work_credits` (
  `work_id`             int              NOT NULL,
  `credit_role`         varchar(64)      NOT NULL,
  `credit_seq`          tinyint unsigned NOT NULL,
  `person_alias_id`     int              NOT NULL,
  `preceding_separator` varchar(8) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `notes`               text             CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`          timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`          timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`          varchar(64)      DEFAULT NULL,
  `updated_by`          varchar(64)      DEFAULT NULL,
  PRIMARY KEY (`work_id`, `credit_role`, `credit_seq`),
  KEY `ix_musical_work_credits_alias` (`person_alias_id`),
  KEY `ix_musical_work_credits_role` (`credit_role`),
  CONSTRAINT `ck_musical_work_credits_seq_pos` CHECK (`credit_seq` >= 1),
  CONSTRAINT `fk_musical_work_credits_work`  FOREIGN KEY (`work_id`)         REFERENCES `musical_works`  (`work_id`)   ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_musical_work_credits_alias` FOREIGN KEY (`person_alias_id`) REFERENCES `person_aliases` (`alias_id`)  ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_musical_work_credits_role`  FOREIGN KEY (`credit_role`)     REFERENCES `roles`          (`role_code`) ON DELETE RESTRICT ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `bgm_cue_source_parts`
-- 劇伴の曲（bgm_cues）が使っている曲を、曲の中で流れる順に持つ対応表（1 行 = 使われている 1 曲）。
-- source_song_id（歌）と source_work_id（曲（著作物））のどちらか一方だけを入れる（CHECK）。
-- M 番号の付け替え・劇伴の曲の削除には bgm_cue_credits と同じく CASCADE で付いていく。
-- 使われている歌・曲（著作物）は参照されている間は消せない（CHECK に使う列の外部キーは CASCADE / SET NULL にできないため RESTRICT）。
--
DROP TABLE IF EXISTS `bgm_cue_source_parts`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `bgm_cue_source_parts` (
  `series_id`           int              NOT NULL,
  `m_no_detail`         varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `part_seq`            tinyint unsigned NOT NULL,
  `source_song_id`      int              DEFAULT NULL,
  `source_work_id`      int              DEFAULT NULL,
  `notes`               text             CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`          timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`          timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`          varchar(64)      DEFAULT NULL,
  `updated_by`          varchar(64)      DEFAULT NULL,
  PRIMARY KEY (`series_id`, `m_no_detail`, `part_seq`),
  KEY `ix_bgm_cue_source_parts_song` (`source_song_id`),
  KEY `ix_bgm_cue_source_parts_work` (`source_work_id`),
  CONSTRAINT `ck_bgm_cue_source_parts_seq_pos` CHECK (`part_seq` >= 1),
  CONSTRAINT `ck_bgm_cue_source_parts_one_source` CHECK (
       (`source_song_id` IS NOT NULL AND `source_work_id` IS NULL)
    OR (`source_song_id` IS NULL     AND `source_work_id` IS NOT NULL)
  ),
  CONSTRAINT `fk_bgm_cue_source_parts_cue`  FOREIGN KEY (`series_id`, `m_no_detail`) REFERENCES `bgm_cues`      (`series_id`, `m_no_detail`) ON DELETE CASCADE  ON UPDATE CASCADE,
  CONSTRAINT `fk_bgm_cue_source_parts_song` FOREIGN KEY (`source_song_id`)           REFERENCES `songs`         (`song_id`)                  ON DELETE RESTRICT ON UPDATE NO ACTION,
  CONSTRAINT `fk_bgm_cue_source_parts_work` FOREIGN KEY (`source_work_id`)           REFERENCES `musical_works` (`work_id`)                  ON DELETE RESTRICT ON UPDATE NO ACTION
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `book_genres`
--
-- 書籍ジャンルマスタ。product_kinds と同じ流儀（コード PK + 和名 / 英名 / 表示順）。
-- 1 冊が複数ジャンルを持てるため、書籍との対応は book_genre_links（多対多）側で表現する。
--

DROP TABLE IF EXISTS `book_genres`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `book_genres` (
  `genre_code`    varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `name_ja`       varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `name_en`       varchar(64) DEFAULT NULL,
  `display_order` int NOT NULL,
  `created_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  PRIMARY KEY (`genre_code`),
  UNIQUE KEY `uq_book_genres_display_order` (`display_order`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='書籍ジャンルマスタ';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `book_genres`
--

LOCK TABLES `book_genres` WRITE;
INSERT INTO `book_genres` (`genre_code`,`name_ja`,`name_en`,`display_order`) VALUES
  ('SETTING_BOOK',     '設定資料集',           'Setting Material Book',  1),
  ('FAN_BOOK',         'ファンブック',         'Fan Book',               2),
  ('MOOK',             'ムック',               'Mook',                   3),
  ('ART_BOOK',         '画集・イラスト集',     'Art Book',               4),
  ('PICTURE_BOOK',     '絵本',                 'Picture Book',           5),
  ('COMIC',            'コミカライズ',         'Comic',                  6),
  ('NOVEL',            'ノベライズ',           'Novel',                  7),
  ('SCORE',            '楽譜・スコア',         'Musical Score',          8),
  ('MAGAZINE_SPECIAL', '雑誌増刊・別冊',       'Magazine Special',       9),
  ('GUIDE',            'ガイドブック',         'Guide Book',            10),
  ('ACTIVITY',         'ぬりえ・シール・知育', 'Activity Book',         11),
  ('OTHER',            'その他',               'Other',                 99);
UNLOCK TABLES;

--
-- Table structure for table `book_credit_roles`
--
-- 書籍役職マスタ。アニメクレジットの roles とは別系統（roles に混ぜると
-- /creators/roles/ の集計に書籍役職が混入するため）。
-- amazon_role_type は Creators API の contributors[].roleType（"author" / "editor" 等）
-- からの自動マッピング用。表示名 role（"著" / "編集"）より安定しているためこちらで引く。
--

DROP TABLE IF EXISTS `book_credit_roles`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `book_credit_roles` (
  `role_code`        varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `name_ja`          varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `name_en`          varchar(64) DEFAULT NULL,
  `amazon_role_type` varchar(64) DEFAULT NULL COMMENT 'Creators API contributors[].roleType の対応値',
  `display_order`    int NOT NULL,
  `created_at`       timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`       timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  PRIMARY KEY (`role_code`),
  UNIQUE KEY `uq_book_credit_roles_display_order` (`display_order`),
  KEY `ix_book_credit_roles_amazon_role_type` (`amazon_role_type`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='書籍役職マスタ（アニメクレジットの roles とは別系統）';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Dumping data for table `book_credit_roles`
--

LOCK TABLES `book_credit_roles` WRITE;
INSERT INTO `book_credit_roles` (`role_code`,`name_ja`,`name_en`,`amazon_role_type`,`display_order`) VALUES
  ('AUTHOR',          '著',           'Author',            'author',          1),
  ('ORIGINAL_AUTHOR', '原作',         'Original Author',   'original_author', 2),
  ('SUPERVISOR',      '監修',         'Supervisor',        'supervisor',      3),
  ('EDITOR',          '編集',         'Editor',            'editor',          4),
  ('WRITER',          '構成・執筆',   'Writer',            'writer',          5),
  ('ILLUSTRATOR',     'イラスト',     'Illustrator',       'illustrator',     6),
  ('COVER_ILLUST',    '表紙イラスト', 'Cover Illustrator', NULL,              7),
  ('DESIGNER',        'デザイン',     'Designer',          'designer',        8),
  ('PHOTOGRAPHER',    '撮影',         'Photographer',      'photographer',    9),
  ('TRANSLATOR',      '翻訳',         'Translator',        'translator',     10),
  ('PLANNER',         '企画',         'Planner',           NULL,             11),
  ('OTHER',           'その他',       'Other',             NULL,             99);
UNLOCK TABLES;

--
-- Blu-ray の bd_* テーブル群
-- BDMV の管理ファイル（暗号化されていない範囲）から読めるものを、ディスクから取れる識別子（CERTIFICATE/id.bdmv のディスク ID。
-- 無い盤は管理ファイルのハッシュ）だけを鍵にして貯める。商品・盤（products / discs）の登録を前提にせず、品番との結びつきは
-- bd_discs.catalog_no に後から任意で入れる。BDAnalyzer が盤単位で「全削除 → 置換」で投入する（bd_discs を消すと子はすべて消える）。
-- 時刻はミリ秒（45 kHz tick を換算）、コード値は規格のまま（読み方は README）。チャプターの尺は生の値で、
-- 話の最後のチャプターには 1 秒の余白が付く。話とパートの尺は episode_parts.disc_length を正とする。
--

DROP TABLE IF EXISTS `bd_clip_streams`;
DROP TABLE IF EXISTS `bd_clips`;
DROP TABLE IF EXISTS `bd_sub_paths`;
DROP TABLE IF EXISTS `bd_chapters`;
DROP TABLE IF EXISTS `bd_playlist_marks`;
DROP TABLE IF EXISTS `bd_play_items`;
DROP TABLE IF EXISTS `bd_playlists`;
DROP TABLE IF EXISTS `bd_movie_object_commands`;
DROP TABLE IF EXISTS `bd_movie_objects`;
DROP TABLE IF EXISTS `bd_titles`;
DROP TABLE IF EXISTS `bd_discs`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `bd_discs` (
  `disc_id`              char(32) NOT NULL COMMENT 'ディスク ID（CERTIFICATE/id.bdmv の 16 バイトの 16 進。無い盤は管理ファイルのハッシュ）',
  `disc_id_source`       enum('ID_BDMV','HASH') NOT NULL DEFAULT 'ID_BDMV' COMMENT 'disc_id の出どころ',
  `org_id`               char(8)  DEFAULT NULL COMMENT 'CERTIFICATE/id.bdmv の組織 ID（4 バイトの 16 進）',
  `volume_label`         varchar(64) DEFAULT NULL COMMENT 'UDF のボリュームラベル',
  `bdmt_name`            varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT 'ディスクの表示名（META/DL/bdmt_*.xml の name）',
  `bdmt_language`        char(3) DEFAULT NULL COMMENT 'ディスク名の言語（bdmt_jpn.xml → jpn）',
  `bdmt_thumbnail_count` tinyint unsigned DEFAULT NULL COMMENT 'ディスク名に添えられたサムネイル画像の数',
  `index_video_format`   tinyint unsigned DEFAULT NULL COMMENT 'index.bdmv の映像形式（規格のコード）',
  `index_frame_rate`     tinyint unsigned DEFAULT NULL COMMENT 'index.bdmv のフレームレート（規格のコード）',
  `first_playback_kind`  enum('NONE','HDMV','BDJ') DEFAULT NULL COMMENT '最初に再生されるオブジェクトの種別',
  `top_menu_kind`        enum('NONE','HDMV','BDJ') DEFAULT NULL COMMENT 'トップメニューのオブジェクトの種別',
  `title_count`          smallint unsigned DEFAULT NULL COMMENT 'index.bdmv のタイトル数',
  `playlist_count`       smallint unsigned DEFAULT NULL COMMENT 'PLAYLIST の .mpls の数',
  `clip_count`           smallint unsigned DEFAULT NULL COMMENT 'CLIPINF のクリップ数',
  `m2ts_total_bytes`     bigint unsigned DEFAULT NULL COMMENT 'STREAM/*.m2ts の合計サイズ（バイト）',
  `has_aacs`             tinyint NOT NULL DEFAULT 0 COMMENT 'AACS フォルダがあるか',
  `has_bdj`              tinyint NOT NULL DEFAULT 0 COMMENT 'BD-J オブジェクト（BDJO）があるか',
  `bdjo_count`           smallint unsigned DEFAULT NULL COMMENT 'BDJO/*.bdjo の数',
  `jar_count`            smallint unsigned DEFAULT NULL COMMENT 'JAR/*.jar の数',
  `sound_effect_count`   smallint unsigned DEFAULT NULL COMMENT 'AUXDATA/sound.bdmv のメニュー効果音の数',
  `series_id`            int DEFAULT NULL COMMENT '当てた作品（→ series。チャプターの尺の並びを各話のパートの円盤尺と突き合わせて決める）',
  `catalog_no`           varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin DEFAULT NULL COMMENT '結びつけた盤の品番（→ discs。任意。品番はディスクのデータには無い）',
  `first_read_at`        datetime DEFAULT NULL COMMENT '最初に読んだ日時',
  `last_read_at`         datetime DEFAULT NULL COMMENT '最後に読んだ日時',
  `created_at`           timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`           timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`           varchar(64) DEFAULT NULL,
  `updated_by`           varchar(64) DEFAULT NULL,
  PRIMARY KEY (`disc_id`),
  KEY `ix_bd_discs_catalog` (`catalog_no`),
  CONSTRAINT `fk_bd_discs_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_bd_discs_disc` FOREIGN KEY (`catalog_no`) REFERENCES `discs` (`catalog_no`) ON DELETE SET NULL ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='Blu-ray の盤（ディスク ID が鍵。商品・盤の登録を前提にしない）';

CREATE TABLE `bd_titles` (
  `disc_id`        char(32) NOT NULL,
  `title_no`       smallint unsigned NOT NULL COMMENT 'タイトル番号（0=最初の再生、65535=トップメニュー、1〜=タイトル）',
  `object_kind`    enum('HDMV','BDJ') NOT NULL COMMENT 'HDMV のムービーオブジェクトか BD-J オブジェクトか',
  `access_type`    tinyint unsigned DEFAULT NULL COMMENT 'タイトルのアクセス種別（規格のコード）',
  `playback_type`  tinyint unsigned DEFAULT NULL COMMENT '再生種別（規格のコード：0=映画、1=対話）',
  `mobj_no`        smallint unsigned DEFAULT NULL COMMENT 'HDMV のとき：参照するムービーオブジェクトの番号',
  `bdjo_file`      varchar(16) DEFAULT NULL COMMENT 'BD-J のとき：参照する BDJO のファイル名',
  `playlist_file`  varchar(16) DEFAULT NULL COMMENT 'HDMV のとき：ムービーオブジェクトが最初に再生するプレイリスト（命令から解いたもの）',
  `created_at`     timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `created_by`     varchar(64) DEFAULT NULL,
  PRIMARY KEY (`disc_id`, `title_no`),
  CONSTRAINT `fk_bd_titles_disc` FOREIGN KEY (`disc_id`) REFERENCES `bd_discs` (`disc_id`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='index.bdmv のタイトル一覧';

CREATE TABLE `bd_movie_objects` (
  `disc_id`            char(32) NOT NULL,
  `mobj_no`            smallint unsigned NOT NULL COMMENT 'ムービーオブジェクトの番号（0 始まり）',
  `resume_intention`   tinyint NOT NULL DEFAULT 0 COMMENT '中断からの再開を意図するか',
  `menu_call_mask`     tinyint NOT NULL DEFAULT 0 COMMENT 'メニュー呼び出しを禁止するか',
  `title_search_mask`  tinyint NOT NULL DEFAULT 0 COMMENT 'タイトル検索を禁止するか',
  `command_count`      smallint unsigned NOT NULL COMMENT 'ナビゲーション命令の数',
  `playlist_file`      varchar(16) DEFAULT NULL COMMENT '最初の PlayPL 系の命令が再生するプレイリスト（命令から解いたもの）',
  `created_at`         timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `created_by`         varchar(64) DEFAULT NULL,
  PRIMARY KEY (`disc_id`, `mobj_no`),
  CONSTRAINT `fk_bd_movie_objects_disc` FOREIGN KEY (`disc_id`) REFERENCES `bd_discs` (`disc_id`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='MovieObject.bdmv のムービーオブジェクト';

CREATE TABLE `bd_movie_object_commands` (
  `disc_id`      char(32) NOT NULL,
  `mobj_no`      smallint unsigned NOT NULL,
  `cmd_seq`      smallint unsigned NOT NULL COMMENT '命令の順（1 始まり）',
  `opcode_hex`   char(8) NOT NULL COMMENT '命令の 4 バイト（16 進 8 桁。生の値）',
  `dst_operand`  int unsigned NOT NULL COMMENT '第 1 オペランド',
  `src_operand`  int unsigned NOT NULL COMMENT '第 2 オペランド',
  PRIMARY KEY (`disc_id`, `mobj_no`, `cmd_seq`),
  CONSTRAINT `fk_bd_mobj_commands_mobj` FOREIGN KEY (`disc_id`, `mobj_no`) REFERENCES `bd_movie_objects` (`disc_id`, `mobj_no`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='ムービーオブジェクトのナビゲーション命令（生データ）';

CREATE TABLE `bd_playlists` (
  `disc_id`          char(32) NOT NULL,
  `playlist_file`    varchar(16) NOT NULL COMMENT 'プレイリストのファイル名（00000.mpls）',
  `duration_ms`      bigint unsigned NOT NULL COMMENT '総尺（PlayItem の in/out の合計、ミリ秒）',
  `play_item_count`  smallint unsigned NOT NULL,
  `sub_path_count`   smallint unsigned NOT NULL DEFAULT 0,
  `mark_count`       smallint unsigned NOT NULL DEFAULT 0 COMMENT 'PlayListMark の数',
  `playback_type`    tinyint unsigned DEFAULT NULL COMMENT '再生種別（規格のコード：1=連続、2=ランダム、3=シャッフル）',
  `uo_mask`          bigint unsigned DEFAULT NULL COMMENT 'ユーザー操作の禁止マスク（規格の 64 ビットをそのまま）',
  `playlist_kind`    enum('EPISODE','PLAY_ALL','FEATURE','BONUS','MENU','OTHER') DEFAULT NULL COMMENT 'プレイリストの種別（EPISODE=本編 1 話、PLAY_ALL=全話連続、FEATURE=作品単位の本編〔映画など〕、BONUS=特典、MENU、OTHER。NULL=未判定）',
  `episode_id`       int DEFAULT NULL COMMENT '本編 1 話のプレイリストが収める話（→ episodes）',
  `series_id`        int DEFAULT NULL COMMENT '作品単位の本編のプレイリストが収める作品（→ series。併映と続いているときは親の映画、3 本立ては親のまとまり）',
  `created_at`       timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `created_by`       varchar(64) DEFAULT NULL,
  PRIMARY KEY (`disc_id`, `playlist_file`),
  KEY `ix_bd_playlists_series` (`series_id`),
  CONSTRAINT `fk_bd_playlists_disc` FOREIGN KEY (`disc_id`) REFERENCES `bd_discs` (`disc_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_bd_playlists_episode` FOREIGN KEY (`episode_id`) REFERENCES `episodes` (`episode_id`) ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_bd_playlists_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE SET NULL ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='Blu-ray のプレイリスト（BDMV/PLAYLIST/*.mpls）';

CREATE TABLE `bd_play_items` (
  `disc_id`              char(32) NOT NULL,
  `playlist_file`        varchar(16) NOT NULL,
  `item_seq`             smallint unsigned NOT NULL COMMENT 'プレイリスト内の並び順（1 始まり）',
  `clip_file`            varchar(16) NOT NULL COMMENT '参照するクリップ（00001.m2ts）',
  `codec_id`             varchar(8)  NOT NULL DEFAULT 'M2TS',
  `in_time_ms`           bigint unsigned NOT NULL COMMENT 'クリップ内の再生開始時刻（ミリ秒）',
  `out_time_ms`          bigint unsigned NOT NULL COMMENT 'クリップ内の再生終了時刻（ミリ秒）',
  `playlist_offset_ms`   bigint unsigned NOT NULL COMMENT 'プレイリスト時間軸での、この区間の開始位置（ミリ秒）',
  `connection_condition` tinyint unsigned NOT NULL DEFAULT 1 COMMENT '前の区間とのつなぎ方（規格のコード：1=通常、5/6=シームレス）',
  `stc_id`               tinyint unsigned NOT NULL DEFAULT 0 COMMENT '参照する STC シーケンスの番号',
  PRIMARY KEY (`disc_id`, `playlist_file`, `item_seq`),
  KEY `ix_bd_play_items_clip` (`disc_id`, `clip_file`),
  CONSTRAINT `fk_bd_play_items_playlist` FOREIGN KEY (`disc_id`, `playlist_file`) REFERENCES `bd_playlists` (`disc_id`, `playlist_file`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='プレイリストの各区間（PlayItem）';

CREATE TABLE `bd_playlist_marks` (
  `disc_id`        char(32) NOT NULL,
  `playlist_file`  varchar(16) NOT NULL,
  `mark_seq`       smallint unsigned NOT NULL COMMENT 'マークの順（1 始まり）',
  `mark_type`      tinyint unsigned NOT NULL COMMENT 'マークの種別（規格のコード：1=Entry〔チャプター〕、2=Link）',
  `play_item_ref`  smallint unsigned NOT NULL COMMENT '参照する PlayItem の番号（0 始まり）',
  `time_ms`        bigint unsigned NOT NULL COMMENT 'マークの時刻（その PlayItem のクリップ内の時刻、ミリ秒）',
  `entry_es_pid`   smallint unsigned DEFAULT NULL COMMENT 'マークが指すエレメンタリストリームの PID（無ければ 0）',
  `duration_ms`    bigint unsigned NOT NULL DEFAULT 0 COMMENT 'マークの尺（ミリ秒。無ければ 0）',
  PRIMARY KEY (`disc_id`, `playlist_file`, `mark_seq`),
  CONSTRAINT `fk_bd_playlist_marks_playlist` FOREIGN KEY (`disc_id`, `playlist_file`) REFERENCES `bd_playlists` (`disc_id`, `playlist_file`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='プレイリストの全マーク（PlayListMark）';

CREATE TABLE `bd_chapters` (
  `disc_id`        char(32) NOT NULL,
  `playlist_file`  varchar(16) NOT NULL,
  `chapter_no`     smallint unsigned NOT NULL COMMENT 'プレイリスト内のチャプター番号（1 始まり。Entry マークで区切る）',
  `start_time_ms`  bigint unsigned NOT NULL COMMENT 'プレイリスト時間軸での開始時刻（ミリ秒。生の値）',
  `duration_ms`    bigint unsigned NOT NULL COMMENT '尺（ミリ秒。生の値。話の最後のチャプターには 1 秒の余白が付く）',
  `chapter_kind`   enum('EPISODE_PART','FEATURE','BLANK','BONUS','OTHER') DEFAULT NULL COMMENT 'チャプターの種別（EPISODE_PART=話のパート、FEATURE=作品単位の本編〔映画など〕、BLANK=余白、BONUS、OTHER。NULL=未判定）',
  `episode_id`     int DEFAULT NULL COMMENT 'チャプターが当たる話（→ episode_parts.episode_id）',
  `episode_seq`    tinyint unsigned DEFAULT NULL COMMENT 'チャプターが当たるパートの順（→ episode_parts.episode_seq）',
  `series_id`      int DEFAULT NULL COMMENT '作品単位の本編のチャプターが当たる作品（→ series。併映と続いているときは本編か併映か）',
  PRIMARY KEY (`disc_id`, `playlist_file`, `chapter_no`),
  KEY `ix_bd_chapters_episode` (`episode_id`, `episode_seq`),
  KEY `ix_bd_chapters_series` (`series_id`),
  CONSTRAINT `fk_bd_chapters_playlist` FOREIGN KEY (`disc_id`, `playlist_file`) REFERENCES `bd_playlists` (`disc_id`, `playlist_file`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_bd_chapters_episode_part` FOREIGN KEY (`episode_id`, `episode_seq`) REFERENCES `episode_parts` (`episode_id`, `episode_seq`) ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `fk_bd_chapters_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE SET NULL ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='プレイリストのチャプター（Entry マークで区切った生の区間）と当てた話のパート';

CREATE TABLE `bd_sub_paths` (
  `disc_id`              char(32) NOT NULL,
  `playlist_file`        varchar(16) NOT NULL,
  `sub_path_seq`         smallint unsigned NOT NULL COMMENT 'サブパスの順（1 始まり）',
  `sub_path_type`        tinyint unsigned NOT NULL COMMENT 'サブパスの種別（規格のコード）',
  `is_repeat`            tinyint NOT NULL DEFAULT 0,
  `sub_play_item_count`  smallint unsigned NOT NULL,
  `first_clip_file`      varchar(16) DEFAULT NULL COMMENT '最初のサブ PlayItem が参照するクリップ',
  PRIMARY KEY (`disc_id`, `playlist_file`, `sub_path_seq`),
  CONSTRAINT `fk_bd_sub_paths_playlist` FOREIGN KEY (`disc_id`, `playlist_file`) REFERENCES `bd_playlists` (`disc_id`, `playlist_file`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='プレイリストのサブパス';

CREATE TABLE `bd_clips` (
  `disc_id`                char(32) NOT NULL,
  `clip_file`              varchar(16) NOT NULL COMMENT 'クリップのファイル名（00001.m2ts）',
  `presentation_start_ms`  bigint unsigned DEFAULT NULL COMMENT '提示開始時刻（最初の STC シーケンス、ミリ秒）',
  `presentation_end_ms`    bigint unsigned DEFAULT NULL COMMENT '提示終了時刻（最後の STC シーケンス、ミリ秒）',
  `ts_recording_rate`      int unsigned DEFAULT NULL COMMENT 'TS の記録レート（バイト/秒）',
  `source_packets`         int unsigned DEFAULT NULL COMMENT 'ソースパケット数（192 バイト単位）',
  `application_type`       tinyint unsigned DEFAULT NULL COMMENT 'クリップの用途種別（規格のコード）',
  `clip_stream_type`       tinyint unsigned DEFAULT NULL COMMENT 'クリップのストリーム種別（規格のコード）',
  `file_size_bytes`        bigint unsigned DEFAULT NULL COMMENT 'STREAM/xxxxx.m2ts のファイルサイズ（バイト。中身は暗号化されていて読まない）',
  PRIMARY KEY (`disc_id`, `clip_file`),
  CONSTRAINT `fk_bd_clips_disc` FOREIGN KEY (`disc_id`) REFERENCES `bd_discs` (`disc_id`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='Blu-ray のクリップ（BDMV/CLIPINF/*.clpi）';

CREATE TABLE `bd_clip_streams` (
  `disc_id`             char(32) NOT NULL,
  `clip_file`           varchar(16) NOT NULL,
  `stream_pid`          smallint unsigned NOT NULL COMMENT 'ストリームの PID',
  `stream_kind`         enum('VIDEO','AUDIO','PG','IG','TEXT','OTHER') NOT NULL COMMENT 'ストリームの種別（符号化種別から判定）',
  `coding_type`         tinyint unsigned NOT NULL COMMENT '符号化種別（規格のコード：0x1B=H.264、0x80=LPCM、0x81=AC-3、0x82=DTS、0x90=PG 字幕 …）',
  `video_format`        tinyint unsigned DEFAULT NULL COMMENT '映像の形式（規格のコード：4=1080i、6=1080p …）',
  `frame_rate`          tinyint unsigned DEFAULT NULL COMMENT '映像のフレームレート（規格のコード：1=23.976、4=29.97 …）',
  `audio_presentation`  tinyint unsigned DEFAULT NULL COMMENT '音声の提示種別（規格のコード：1=モノラル、3=ステレオ、6=マルチチャンネル、12=ステレオ＋マルチ）',
  `sampling_rate`       tinyint unsigned DEFAULT NULL COMMENT '音声のサンプリング周波数（規格のコード：1=48 kHz、4=96 kHz、5=192 kHz …）',
  `language`            char(3) DEFAULT NULL COMMENT '言語コード（ISO 639-2。jpn など）',
  PRIMARY KEY (`disc_id`, `clip_file`, `stream_pid`),
  CONSTRAINT `fk_bd_clip_streams_clip` FOREIGN KEY (`disc_id`, `clip_file`) REFERENCES `bd_clips` (`disc_id`, `clip_file`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='クリップ内のストリーム（映像・音声・字幕）';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `books`
--
-- 書籍（紙 / Kindle）。音楽商品（products / discs）とは独立した系統。
-- 書籍には品番に相当する自然キーが無い（ISBN は紙のみで Kindle 版には無い）ため代理キー PK。
--
-- release_date は代表発売日（紙があれば紙の発売日、電子のみの本は配信日）。
-- release_date_kindle は Kindle 版が後日配信のときだけ入れる。
-- isbn13 は紙のみが持つ。Amazon からは externalIds.eans（13 桁）を採る
-- （isbns は ISBN-10 で紙の ASIN と同値になることが多く、13 桁の器には合わない）。
-- ISBN 以外の流通コードとして c_code（Cコード）/ magazine_code（雑誌コード）/
-- periodical_code（定期刊行物コード＝雑誌 JAN 18 桁）を持つ。書籍 JAN の 2 段目は
-- Cコードと税抜価格から導けるため持たない。雑誌コードは月号に年を含まず一意にならない。
-- 詳細ページの URL は ISBN-13 → 定期刊行物コード → Kindle ASIN → 紙の ASIN の順に最初にあるコード。
--
-- シリーズ所属は本テーブルではなく book_series（多対多）側の属性。行が 1 件も無ければ
-- オールスターズ／シリーズ横断として扱う。
--

DROP TABLE IF EXISTS `books`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `books` (
  `book_id`                      int NOT NULL AUTO_INCREMENT,
  `title`                        varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL,
  `title_kana`                   varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `title_en`                     varchar(255) DEFAULT NULL,
  -- 出版社。音楽商品の発売元／販売元と同じ product_companies マスタを流用する。
  `publisher_product_company_id` int DEFAULT NULL,
  `release_date`                 date NOT NULL COMMENT '代表発売日（紙があれば紙、電子のみなら配信日）',
  `release_date_kindle`          date DEFAULT NULL COMMENT 'Kindle 版が後日配信のときの配信日',
  `isbn13`                       char(13) DEFAULT NULL COMMENT '紙のみ。Amazon externalIds.eans 由来',
  `c_code`                       char(5) DEFAULT NULL COMMENT 'Cコード（"C" + 4 桁、例: C8776）',
  `magazine_code`                varchar(8) DEFAULT NULL COMMENT '雑誌コード（5 桁-月号、例: 66557-17）',
  `periodical_code`              varchar(18) DEFAULT NULL COMMENT '定期刊行物コード（雑誌 JAN、491 始まり 18 桁）',
  `page_count`                   smallint unsigned DEFAULT NULL,
  -- Amazon classifications.binding の生値（"ムック" / "大型本" / "単行本（ソフトカバー）" 等）。
  -- 取り込みの受け皿で、人手で整えた判型は trim_size に入れる。
  `binding_text`                 varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `trim_size`                    varchar(32) DEFAULT NULL COMMENT '判型（A4 / B5 / 新書判 等）',
  `price_ex_tax`                 int DEFAULT NULL,
  `price_inc_tax`                int DEFAULT NULL,
  -- 版の存在フラグ。ASIN 未取得でも「電子版は出ていない」は事実として持てるので独立させる。
  `has_print`                    tinyint(1) NOT NULL DEFAULT '1',
  `has_kindle`                   tinyint(1) NOT NULL DEFAULT '0',
  -- Amazon ASIN は紙と Kindle で別 ID が振られるため 2 列で持ち、詳細ページで並列リンクする。
  `amazon_asin_print`            varchar(16) DEFAULT NULL,
  `amazon_asin_kindle`           varchar(16) DEFAULT NULL,
  -- 表紙画像キャッシュ。実体は保存せず Amazon CDN URL のみ保持（ホットリンク運用）。
  --   cover_image_source    ... 表示採用ソース。'amazon_print' / 'amazon_kindle' / NULL（未選択）。既定は Kindle 優先
  --   cover_image_show_both ... 詳細ページで紙・Kindle 両方を並べるか（1=両方 / 0=代表 1 枚）
  `cover_image_url_print`        varchar(512) DEFAULT NULL,
  `cover_image_url_kindle`       varchar(512) DEFAULT NULL,
  `cover_image_source`           varchar(16) DEFAULT NULL,
  `cover_image_show_both`        tinyint(1) NOT NULL DEFAULT '0',
  `cover_image_fetched_at`       datetime DEFAULT NULL,
  -- 外部リンク：詳細ページ末尾の「外部リンク」セクションに公式ページとして出す。
  `official_url`                 varchar(1024) DEFAULT NULL,
  `notes`                        text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`                   timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`                   timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`                   varchar(64) DEFAULT NULL,
  `updated_by`                   varchar(64) DEFAULT NULL,
  `is_deleted`                   tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`book_id`),
  UNIQUE KEY `uq_books_isbn13` (`isbn13`),
  UNIQUE KEY `uq_books_periodical_code` (`periodical_code`),
  KEY `ix_books_release`   (`release_date`),
  KEY `ix_books_publisher` (`publisher_product_company_id`),
  KEY `ix_books_title`     (`title`),
  CONSTRAINT `fk_books_publisher_pc` FOREIGN KEY (`publisher_product_company_id`) REFERENCES `product_companies` (`product_company_id`) ON DELETE SET NULL ON UPDATE CASCADE,
  CONSTRAINT `ck_books_has_any_edition`     CHECK (((`has_print` = 1) or (`has_kindle` = 1))),
  CONSTRAINT `ck_books_price_ex_nonneg`     CHECK (((`price_ex_tax` is null) or (`price_ex_tax` >= 0))),
  CONSTRAINT `ck_books_price_inc_nonneg`    CHECK (((`price_inc_tax` is null) or (`price_inc_tax` >= 0)))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='書籍（紙 / Kindle）';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `book_series`
--
-- 書籍 ↔ シリーズ（多対多）。1 冊が複数シリーズにまたがる合同本・オールスターズ本に対応する。
-- 行が 1 件も無い書籍はオールスターズ／シリーズ横断として扱う（discs.series_id IS NULL と同義）。
--

DROP TABLE IF EXISTS `book_series`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `book_series` (
  `book_id`       int NOT NULL,
  `series_id`     int NOT NULL,
  `display_order` int NOT NULL DEFAULT '1',
  `created_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  PRIMARY KEY (`book_id`,`series_id`),
  KEY `ix_book_series_series` (`series_id`),
  CONSTRAINT `fk_book_series_book`   FOREIGN KEY (`book_id`)   REFERENCES `books`  (`book_id`)   ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_book_series_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='書籍 ↔ シリーズ（合同本対応の多対多）';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `book_genre_links`
--
-- 書籍 ↔ ジャンル（多対多）。「ムック かつ 設定資料集」のような複数ジャンルに対応する。
-- is_primary は索引ページで代表として出すジャンル。1 冊につき最大 1 行という排他性は
-- アプリ側（BooksRepository のトランザクション）で担保する。product_companies の
-- is_default_label / is_default_distributor と同じ流儀。
--

DROP TABLE IF EXISTS `book_genre_links`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `book_genre_links` (
  `book_id`    int NOT NULL,
  `genre_code` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `is_primary` tinyint(1) NOT NULL DEFAULT '0',
  `created_at` timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  PRIMARY KEY (`book_id`,`genre_code`),
  KEY `ix_book_genre_links_genre` (`genre_code`),
  CONSTRAINT `fk_book_genre_links_book`  FOREIGN KEY (`book_id`)    REFERENCES `books`       (`book_id`)    ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_book_genre_links_genre` FOREIGN KEY (`genre_code`) REFERENCES `book_genres` (`genre_code`) ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='書籍 ↔ ジャンル（多対多）';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `book_credits`
--
-- 書籍クレジット。person_alias_id（マスタ紐付け）と credit_text（フリーテキスト）の併用可で、
-- どちらか一方は必ず入る（ck_book_credits_alias_or_text）。両方入っている場合は
-- 「マスタに紐付いているが誌面の表記が別」を意味し、表示は credit_text、リンク先は alias に取る。
-- サイト表示では alias 紐付け有り = <a>（hover 下線）、テキストのみ = <span>（下線なし）。
--
-- person_alias_id の FK に参照アクションを付けないのは MySQL 8 の制限による
-- （参照アクションで書き換わる列は CHECK 制約に含められない）。alias_id は不変の
-- AUTO_INCREMENT PK で、名義の削除も is_deleted による論理削除運用のため既定の RESTRICT で足りる。
--

DROP TABLE IF EXISTS `book_credits`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `book_credits` (
  `book_credit_id`     int NOT NULL AUTO_INCREMENT,
  `book_id`            int NOT NULL,
  `role_code`          varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `person_alias_id`    int DEFAULT NULL,
  `credit_text`        varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL,
  `display_order`      int NOT NULL DEFAULT '1',
  `amazon_source_role` varchar(64) DEFAULT NULL COMMENT '取り込み由来の追跡用。Creators API の role / roleType 生値',
  `notes`              text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`         timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`         timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`         varchar(64) DEFAULT NULL,
  `updated_by`         varchar(64) DEFAULT NULL,
  `is_deleted`         tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`book_credit_id`),
  KEY `ix_book_credits_book`  (`book_id`,`display_order`),
  KEY `ix_book_credits_role`  (`role_code`),
  KEY `ix_book_credits_alias` (`person_alias_id`),
  CONSTRAINT `fk_book_credits_book`  FOREIGN KEY (`book_id`)         REFERENCES `books`             (`book_id`)   ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_book_credits_role`  FOREIGN KEY (`role_code`)       REFERENCES `book_credit_roles` (`role_code`) ON UPDATE CASCADE,
  CONSTRAINT `fk_book_credits_alias` FOREIGN KEY (`person_alias_id`) REFERENCES `person_aliases`    (`alias_id`),
  CONSTRAINT `ck_book_credits_alias_or_text` CHECK (((`person_alias_id` is not null) or (`credit_text` is not null)))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='書籍クレジット（マスタ紐付け + フリーテキスト併用）';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `legacy_entity_ids`
--
-- 旧 ID URL の台帳。サイトの人物・キャラクター・企業・書籍の詳細ページ URL は名前（書籍はコード）で作り、
-- 公開済みの旧 URL（/persons/123/ 等）は 301 で新 URL へ転送する。その「旧 ID → いまの実体」を持つ。
-- legacy_id は URL を切り替えた時点の ID で凍結し、以後変えない。実体側の列は entity_kind に対応する
-- 1 列だけを持つ（MySQL は参照アクション付きの列を CHECK に使えないため、登録側で守る）。
-- 実体の ID を振り直すと ON UPDATE CASCADE で追従するが、FOREIGN_KEY_CHECKS=0 で振り直すときは
-- CASCADE が働かないので振り直しスクリプト側で明示的に更新する。実体を統合するときは削除の前に
-- 統合先へ付け替える（付け替えずに削除すると ON DELETE CASCADE で行が消え、旧 URL は 404 になる）。
--

DROP TABLE IF EXISTS `legacy_entity_ids`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `legacy_entity_ids` (
  `entity_kind`   varchar(16) NOT NULL COMMENT 'PERSON / CHARACTER / COMPANY / BOOK',
  `legacy_id`     int NOT NULL COMMENT '公開済みの旧 URL に出ていた ID（凍結値）',
  `person_id`     int DEFAULT NULL,
  `character_id`  int DEFAULT NULL,
  `company_id`    int DEFAULT NULL,
  `book_id`       int DEFAULT NULL,
  `created_at`    timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  PRIMARY KEY (`entity_kind`, `legacy_id`),
  KEY `ix_lei_person`    (`person_id`),
  KEY `ix_lei_character` (`character_id`),
  KEY `ix_lei_company`   (`company_id`),
  KEY `ix_lei_book`      (`book_id`),
  CONSTRAINT `fk_lei_person`    FOREIGN KEY (`person_id`)    REFERENCES `persons` (`person_id`)       ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_lei_character` FOREIGN KEY (`character_id`) REFERENCES `characters` (`character_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_lei_company`   FOREIGN KEY (`company_id`)   REFERENCES `companies` (`company_id`)   ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_lei_book`      FOREIGN KEY (`book_id`)      REFERENCES `books` (`book_id`)          ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='旧 ID URL の台帳（URL 切り替え時点の ID を凍結）';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `published_entity_slugs`
--
-- 本番に公開した人物・キャラクター URL の記録。人物詳細は最新名義（全クレジット横断で最後に使われた名義）で名乗り、
-- URL も /people/{最新名義}/ で作るため、クレジットの入力が進むと URL が変わる。キャラクター詳細の URL
-- （/characters/{キャラ名}/）もキャラ名を変えると変わる。企業詳細の URL（/companies/{正式名}/）も正式名を直すと変わる。
-- 記録済みの旧 URL のうちいまの URL と違うものを、
-- SiteBuilder が転送表に載せて新 URL へ 301 で転送する。
-- 記録は SiteBuilder の本番デプロイ成功時に追記する（INSERT IGNORE、記録済みの行の持ち主は変えない）。
-- あわせて、いまの URL の行の last_published_at をデプロイ時刻に更新し、人物の「いま公開している名義」はその値が最も新しい行から選ぶ。
-- slug は完全一致で照合するため utf8mb4_bin。区分（entity_kind）に応じて person_id / character_id / company_id のどれか 1 つだけを持つ
-- （両列とも参照先の CASCADE を持つので MySQL では CHECK 制約にできず、書き込み側で守る）。
-- 人物・キャラクター・企業を統合するときは削除の前に person_id / character_id / company_id を統合先へ付け替える。
--

DROP TABLE IF EXISTS `published_entity_slugs`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `published_entity_slugs` (
  `entity_kind`  varchar(16) NOT NULL COMMENT 'PERSON / CHARACTER / COMPANY / UNIT',
  `slug`         varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL COMMENT '公開した URL のスラッグ（デコード済み）',
  `person_id`    int DEFAULT NULL COMMENT 'その URL で公開した人物（PERSON の行のみ）',
  `character_id` int DEFAULT NULL COMMENT 'その URL で公開したキャラクター（CHARACTER の行のみ）',
  `company_id`   int DEFAULT NULL COMMENT 'その URL で公開した企業（COMPANY の行のみ）',
  `person_alias_id` int DEFAULT NULL COMMENT 'その URL で公開したユニットの名義（UNIT の行のみ）',
  `created_at`   timestamp NULL DEFAULT CURRENT_TIMESTAMP COMMENT '最初に公開を記録した日時',
  `last_published_at` timestamp NULL DEFAULT NULL COMMENT '最後に本番で公開したデプロイの日時（デプロイのたびに更新）',
  PRIMARY KEY (`entity_kind`, `slug`),
  KEY `ix_pes_person` (`person_id`),
  KEY `ix_pes_character` (`character_id`),
  KEY `ix_pes_company` (`company_id`),
  KEY `ix_pes_person_alias` (`person_alias_id`),
  CONSTRAINT `fk_pes_person` FOREIGN KEY (`person_id`) REFERENCES `persons` (`person_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_pes_character` FOREIGN KEY (`character_id`) REFERENCES `characters` (`character_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_pes_company` FOREIGN KEY (`company_id`) REFERENCES `companies` (`company_id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_pes_person_alias` FOREIGN KEY (`person_alias_id`) REFERENCES `person_aliases` (`alias_id`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='本番に公開した人物・キャラクター・企業 URL の記録（旧名 URL の 301 転送用）';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `petitcure_episodes`
--
-- ショートアニメ「ぷちきゅあ」の話。サブタイトルは無く、話数と YouTube の題に付く飾りの言葉だけを持つ。
--

DROP TABLE IF EXISTS `petitcure_episodes`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `petitcure_episodes` (
  `petitcure_episode_id` int NOT NULL AUTO_INCREMENT,
  `series_id`            int NOT NULL,
  `ep_no`                smallint unsigned NOT NULL COMMENT '作品の中の話数',
  `title_decoration`     varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT 'YouTube の題に付く飾りの言葉（NULL=なし）',
  `notes`                text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`           timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`           timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`           varchar(64) DEFAULT NULL,
  `updated_by`           varchar(64) DEFAULT NULL,
  `is_deleted`           tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`petitcure_episode_id`),
  UNIQUE KEY `uq_petitcure_ep` (`series_id`,`ep_no`),
  CONSTRAINT `fk_petitcure_ep_series` FOREIGN KEY (`series_id`) REFERENCES `series` (`series_id`) ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `ck_petitcure_ep_no_pos` CHECK ((`ep_no` >= 1))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='ぷちきゅあの話';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `petitcure_videos`
--
-- ぷちきゅあの YouTube の動画。公開の時刻は日本時間。概要欄の全文はスタッフの出典。
--

DROP TABLE IF EXISTS `petitcure_videos`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `petitcure_videos` (
  `video_id`         varchar(16) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL COMMENT 'YouTube の動画 ID',
  `channel`          enum('PETITCURE','PRECURE_OFFICIAL','TOEI_ANIMATION') NOT NULL COMMENT '投稿したチャンネル',
  `video_kind`       enum('MAIN','SHORT') NOT NULL DEFAULT 'MAIN' COMMENT 'MAIN=通常の動画 / SHORT=ショート動画',
  `title_text`       varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL COMMENT 'YouTube の題（そのまま）',
  `published_at`     datetime NOT NULL COMMENT '公開の時刻（日本時間）',
  `duration_seconds` int unsigned DEFAULT NULL COMMENT '長さ（秒）',
  `description_text` text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks COMMENT '概要欄の全文（取った時点）',
  `fetched_at`       datetime DEFAULT NULL COMMENT '題・概要欄を取った日時（日本時間）',
  `notes`            text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`       timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`       timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`       varchar(64) DEFAULT NULL,
  `updated_by`       varchar(64) DEFAULT NULL,
  `is_deleted`       tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`video_id`),
  KEY `ix_petitcure_videos_published` (`published_at`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='ぷちきゅあの YouTube の動画';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `petitcure_video_episodes`
--
-- ぷちきゅあの動画と話の多対多（1 本に 2 話入る動画・同じ話の写しに対応）。
--

DROP TABLE IF EXISTS `petitcure_video_episodes`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `petitcure_video_episodes` (
  `video_id`             varchar(16) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `petitcure_episode_id` int NOT NULL,
  `created_at`           timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `created_by`           varchar(64) DEFAULT NULL,
  PRIMARY KEY (`video_id`,`petitcure_episode_id`),
  KEY `ix_petitcure_video_episodes_ep` (`petitcure_episode_id`),
  CONSTRAINT `fk_petitcure_ve_video`   FOREIGN KEY (`video_id`)             REFERENCES `petitcure_videos`   (`video_id`)             ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_petitcure_ve_episode` FOREIGN KEY (`petitcure_episode_id`) REFERENCES `petitcure_episodes` (`petitcure_episode_id`) ON DELETE CASCADE ON UPDATE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='ぷちきゅあの動画と話のつなぎ';
/*!40101 SET character_set_client = @saved_cs_client */;

--
-- Table structure for table `petitcure_video_staff`
--
-- ぷちきゅあの動画の概要欄のスタッフ。1 行 1 名。書かれたままの文字と、役職・名義へのつなぎを併せ持つ。
-- 人物と企業の名義の両方を埋めることはない（MySQL は参照アクション付きの列を CHECK に使えないため、登録側で守る）。
--

DROP TABLE IF EXISTS `petitcure_video_staff`;
/*!40101 SET @saved_cs_client     = @@character_set_client */;
/*!50503 SET character_set_client = utf8mb4 */;
CREATE TABLE `petitcure_video_staff` (
  `staff_id`                     int NOT NULL AUTO_INCREMENT,
  `video_id`                     varchar(16) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `display_order`                smallint unsigned NOT NULL COMMENT '概要欄の中の並び順（1 から）',
  `role_label_text`              varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL COMMENT '概要欄の役職名（そのまま）',
  `role_code`                    varchar(64) DEFAULT NULL COMMENT '役職マスタの役職（NULL=未決）',
  `name_text`                    varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks NOT NULL COMMENT '概要欄の名前（そのまま）',
  `person_alias_id`              int DEFAULT NULL COMMENT '人物の名義（NULL=未決か企業）',
  `company_alias_id`             int DEFAULT NULL COMMENT '企業/団体の名義（NULL=未決か人物）',
  `affiliation_text`             varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks DEFAULT NULL COMMENT '名前に添えた所属（そのまま。括弧は除く）',
  `affiliation_company_alias_id` int DEFAULT NULL COMMENT '所属の企業/団体の名義',
  `notes`                        text CHARACTER SET utf8mb4 COLLATE utf8mb4_ja_0900_as_cs_ks,
  `created_at`                   timestamp NULL DEFAULT CURRENT_TIMESTAMP,
  `updated_at`                   timestamp NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  `created_by`                   varchar(64) DEFAULT NULL,
  `updated_by`                   varchar(64) DEFAULT NULL,
  `is_deleted`                   tinyint NOT NULL DEFAULT '0',
  PRIMARY KEY (`staff_id`),
  UNIQUE KEY `uq_petitcure_staff_pos` (`video_id`,`display_order`),
  KEY `ix_petitcure_staff_role` (`role_code`),
  KEY `ix_petitcure_staff_person` (`person_alias_id`),
  KEY `ix_petitcure_staff_company` (`company_alias_id`),
  KEY `ix_petitcure_staff_affiliation` (`affiliation_company_alias_id`),
  CONSTRAINT `fk_petitcure_staff_video`       FOREIGN KEY (`video_id`)                     REFERENCES `petitcure_videos` (`video_id`)  ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `fk_petitcure_staff_role`        FOREIGN KEY (`role_code`)                    REFERENCES `roles`            (`role_code`) ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_petitcure_staff_person`      FOREIGN KEY (`person_alias_id`)              REFERENCES `person_aliases`   (`alias_id`)  ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_petitcure_staff_company`     FOREIGN KEY (`company_alias_id`)             REFERENCES `company_aliases`  (`alias_id`)  ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `fk_petitcure_staff_affiliation` FOREIGN KEY (`affiliation_company_alias_id`) REFERENCES `company_aliases`  (`alias_id`)  ON DELETE RESTRICT ON UPDATE CASCADE,
  CONSTRAINT `ck_petitcure_staff_order_pos`   CHECK ((`display_order` >= 1))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='ぷちきゅあの動画の概要欄のスタッフ';
/*!40101 SET character_set_client = @saved_cs_client */;

/*!40103 SET TIME_ZONE=@OLD_TIME_ZONE */;

/*!40101 SET SQL_MODE=@OLD_SQL_MODE */;
/*!40014 SET FOREIGN_KEY_CHECKS=@OLD_FOREIGN_KEY_CHECKS */;
/*!40014 SET UNIQUE_CHECKS=@OLD_UNIQUE_CHECKS */;
/*!40101 SET CHARACTER_SET_CLIENT=@OLD_CHARACTER_SET_CLIENT */;
/*!40101 SET CHARACTER_SET_RESULTS=@OLD_CHARACTER_SET_RESULTS */;
/*!40101 SET COLLATION_CONNECTION=@OLD_COLLATION_CONNECTION */;
/*!40111 SET SQL_NOTES=@OLD_SQL_NOTES */;

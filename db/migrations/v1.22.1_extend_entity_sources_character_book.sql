-- =====================================================================
-- v1.22.1_extend_entity_sources_character_book.sql
--
-- 出典の表 entity_sources を、キャラクターと本（書籍）の出典にも使えるようにする。
--   character_id  ：対象のキャラクター。person_id・company_id・character_id のどれか 1 つだけを持つ
--   source_kind   ：出典の種類。WEB（Web のページ）／BOOK（本）
--                     WEB  … page_title＝ページタイトル、publisher＝発行者、url と checked_on が要る
--                     BOOK … page_title＝書名（表紙の題の形）、publisher＝出版社、pages＝ページ、published_on＝発行日。
--                            url・checked_on は空でよい
--   pages         ：本のページ（「34」「34-35」。サイトでは「p.」を前に付けて出す）
--   published_on  ：本の発行日
--   supports      ：キャラクターの項目 SCHOOL（学校）・SCHOOL_CLASS（学年・組）・FAMILY_BUSINESS（家業）を足す。
--                     キャラクターの読み・誕生日は KANA・BIRTH を使う
--   url・checked_on は NULL を許す（WEB のときは CHECK で必須にする）。
--   外部キーは RESTRICT（MySQL は CASCADE の外部キーの列を CHECK に使えないため）。
--
-- 冪等性: 列・索引・外部キー・CHECK の有無を INFORMATION_SCHEMA で見てから ALTER する。既存の行の中身は変えない
--         （既存の行は source_kind の既定値 WEB になる）。
-- =====================================================================

DROP PROCEDURE IF EXISTS `tmp_extend_entity_sources`;

DELIMITER $$
CREATE PROCEDURE `tmp_extend_entity_sources`()
BEGIN
  -- character_id
  IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
                  WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'entity_sources' AND COLUMN_NAME = 'character_id') THEN
    ALTER TABLE `entity_sources`
      ADD COLUMN `character_id` int DEFAULT NULL AFTER `company_id`;
  END IF;

  IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.STATISTICS
                  WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'entity_sources' AND INDEX_NAME = 'ix_entity_sources_character') THEN
    ALTER TABLE `entity_sources`
      ADD KEY `ix_entity_sources_character` (`character_id`, `display_order`);
  END IF;

  IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS
                  WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'entity_sources' AND CONSTRAINT_NAME = 'fk_entity_sources_character') THEN
    ALTER TABLE `entity_sources`
      ADD CONSTRAINT `fk_entity_sources_character` FOREIGN KEY (`character_id`) REFERENCES `characters` (`character_id`) ON DELETE RESTRICT ON UPDATE RESTRICT;
  END IF;

  -- source_kind・pages・published_on
  IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
                  WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'entity_sources' AND COLUMN_NAME = 'source_kind') THEN
    ALTER TABLE `entity_sources`
      ADD COLUMN `source_kind` enum('WEB','BOOK') NOT NULL DEFAULT 'WEB' COMMENT '出典の種類（WEB＝Web のページ／BOOK＝本）' AFTER `supports`;
  END IF;

  IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
                  WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'entity_sources' AND COLUMN_NAME = 'pages') THEN
    ALTER TABLE `entity_sources`
      ADD COLUMN `pages` varchar(32) DEFAULT NULL COMMENT '本のページ（「34」「34-35」。サイトでは p. を前に付ける）' AFTER `section_title`;
  END IF;

  IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
                  WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'entity_sources' AND COLUMN_NAME = 'published_on') THEN
    ALTER TABLE `entity_sources`
      ADD COLUMN `published_on` date DEFAULT NULL COMMENT '本の発行日' AFTER `publisher`;
  END IF;

  -- supports にキャラクターの項目を足す（足し済みなら何もしない）
  IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
                  WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'entity_sources' AND COLUMN_NAME = 'supports'
                    AND COLUMN_TYPE LIKE '%FAMILY_BUSINESS%') THEN
    ALTER TABLE `entity_sources`
      MODIFY COLUMN `supports` set('KANA','BIRTH','DEATH','FOUNDED','DISSOLVED','MEMBERS','SCHOOL','SCHOOL_CLASS','FAMILY_BUSINESS') NOT NULL DEFAULT '' COMMENT 'この出典で裏付ける項目（本文の脚注の番号を付ける所）';
  END IF;

  -- url・checked_on は本の出典では空にできるようにする
  IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
              WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'entity_sources' AND COLUMN_NAME = 'url' AND IS_NULLABLE = 'NO') THEN
    ALTER TABLE `entity_sources`
      MODIFY COLUMN `url` varchar(1024) DEFAULT NULL COMMENT '開いたページの URL（WEB のとき必須）';
  END IF;

  IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
              WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'entity_sources' AND COLUMN_NAME = 'checked_on' AND IS_NULLABLE = 'NO') THEN
    ALTER TABLE `entity_sources`
      MODIFY COLUMN `checked_on` date DEFAULT NULL COMMENT 'そのページで確かめた日（WEB のとき必須）';
  END IF;

  -- 対象は 3 つのうちどれか 1 つ（前の CHECK は人物・企業の 2 つだけを見ていた）
  IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.CHECK_CONSTRAINTS
              WHERE CONSTRAINT_SCHEMA = DATABASE() AND CONSTRAINT_NAME = 'ck_entity_sources_target'
                AND CHECK_CLAUSE NOT LIKE '%character_id%') THEN
    ALTER TABLE `entity_sources` DROP CHECK `ck_entity_sources_target`;
  END IF;

  IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.CHECK_CONSTRAINTS
                  WHERE CONSTRAINT_SCHEMA = DATABASE() AND CONSTRAINT_NAME = 'ck_entity_sources_target') THEN
    ALTER TABLE `entity_sources`
      ADD CONSTRAINT `ck_entity_sources_target`
        CHECK (((`person_id` IS NOT NULL) + (`company_id` IS NOT NULL) + (`character_id` IS NOT NULL)) = 1);
  END IF;

  -- Web のページの出典は URL と確認日が要る
  IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.CHECK_CONSTRAINTS
                  WHERE CONSTRAINT_SCHEMA = DATABASE() AND CONSTRAINT_NAME = 'ck_entity_sources_web') THEN
    ALTER TABLE `entity_sources`
      ADD CONSTRAINT `ck_entity_sources_web`
        CHECK ((`source_kind` <> 'WEB') OR (`url` IS NOT NULL AND `checked_on` IS NOT NULL));
  END IF;
END$$
DELIMITER ;

CALL `tmp_extend_entity_sources`();
DROP PROCEDURE IF EXISTS `tmp_extend_entity_sources`;

ALTER TABLE `entity_sources` COMMENT = '人物・企業・キャラクターのプロフィールの出典（Web のページ・本）';

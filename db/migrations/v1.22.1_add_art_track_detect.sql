-- =====================================================================
-- v1.22.1_add_art_track_detect.sql
--
-- 配信音源（YouTube アートトラック）を発売後に見つけに行く（PrecureDataStars.ArtTrackDetect）ための列を足す。
--   products
--     youtube_art_track_searched_at  アートトラックを最後に探しに行った時刻（探す間を 3 日あけるため）
--   tracks
--     youtube_published_at           アートトラックの動画が YouTube に公開された時刻（日本時間）。
--                                    「配信が始まった日」としてトップの新着に使う。CD の発売日（概要欄の Released on）とは別
--
-- 冪等性: INFORMATION_SCHEMA.COLUMNS で列の有無を見てから ALTER する。行の中身は変えない
-- （youtube_published_at は ArtTrackRefresh の次の再確認と ArtTrackDetect が入れる）。
-- =====================================================================

SET @col_exists := (
  SELECT COUNT(*)
    FROM INFORMATION_SCHEMA.COLUMNS
   WHERE TABLE_SCHEMA = DATABASE()
     AND TABLE_NAME   = 'products'
     AND COLUMN_NAME  = 'youtube_art_track_searched_at');

SET @ddl := IF(@col_exists = 0,
  'ALTER TABLE `products` ADD COLUMN `youtube_art_track_searched_at` datetime DEFAULT NULL COMMENT ''アートトラックを最後に探しに行った時刻（ArtTrackDetect。探す間を 3 日あける）'' AFTER `youtube_art_track_checked_at`',
  'SELECT ''products.youtube_art_track_searched_at は既にあります'' AS note');

PREPARE stmt FROM @ddl;
EXECUTE stmt;
DEALLOCATE PREPARE stmt;

SET @col_exists := (
  SELECT COUNT(*)
    FROM INFORMATION_SCHEMA.COLUMNS
   WHERE TABLE_SCHEMA = DATABASE()
     AND TABLE_NAME   = 'tracks'
     AND COLUMN_NAME  = 'youtube_published_at');

SET @ddl := IF(@col_exists = 0,
  'ALTER TABLE `tracks` ADD COLUMN `youtube_published_at` datetime DEFAULT NULL COMMENT ''アートトラックの動画の公開の時刻（日本時間）。配信が始まった日として使う。CD の発売日とは別'' AFTER `youtube_checked_at`',
  'SELECT ''tracks.youtube_published_at は既にあります'' AS note');

PREPARE stmt FROM @ddl;
EXECUTE stmt;
DEALLOCATE PREPARE stmt;

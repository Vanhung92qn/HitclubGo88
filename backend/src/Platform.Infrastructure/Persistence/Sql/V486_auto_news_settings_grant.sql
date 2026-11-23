-- V486 (stamp 20261123160000): the automatic-news settings could never be saved (News & Mail lane; found 2026-11-23 by the lane's first
-- test of the admin's own path). V481's game.admin_set_auto_news_settings (SECURITY DEFINER, owned by news_mail_writer) updates the one
-- row WHERE only_row — and PostgreSQL asks SELECT on every column an UPDATE reads, while V481 granted news_mail_writer UPDATE only: the
-- page's "Lưu cài đặt" failed with 42501 "permission denied for table lobby_auto_news_settings", so jackpot news and the golden board
-- could not be turned on. The one column the setter reads, nothing more (V480 granted its own functions the columns they read the same
-- way). No data, no function changed.

GRANT SELECT (only_row) ON game.lobby_auto_news_settings TO news_mail_writer;

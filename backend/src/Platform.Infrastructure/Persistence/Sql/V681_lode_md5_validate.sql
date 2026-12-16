-- The slow half of V680 (Lô Đề Siêu Tốc MD5, 2303: docs/cong/go88/HOP-DONG-LO-DE.md §5–§8), stamp 20261220070100, in a transaction of
-- its own: VALIDATE reads the rows already there under SHARE UPDATE EXCLUSIVE — the hosts go on selling, closing and settling draws (as
-- V609 is to V585). Every row there was written under V130's checks, which V680's only widen for 2303 — but the commitment's, which a
-- row without a commitment meets — so none can fail; the scan is the price of CHECKs the catalog calls valid.
ALTER TABLE game.lode_draw VALIDATE CONSTRAINT ck_lode_draw_game;
ALTER TABLE game.lode_draw VALIDATE CONSTRAINT ck_lode_draw_key;
ALTER TABLE game.lode_draw VALIDATE CONSTRAINT ck_lode_draw_status;
ALTER TABLE game.lode_draw VALIDATE CONSTRAINT ck_lode_draw_closed;
ALTER TABLE game.lode_draw VALIDATE CONSTRAINT ck_lode_draw_sheet_when;
ALTER TABLE game.lode_draw VALIDATE CONSTRAINT ck_lode_draw_sheet_whose;
ALTER TABLE game.lode_draw VALIDATE CONSTRAINT ck_lode_draw_commitment;
ALTER TABLE game.lode_category VALIDATE CONSTRAINT ck_lode_category_game;

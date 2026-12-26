-- Lô Đề (gid 302) on the generation-B wire (docs/cong/go88/HOP-DONG-LO-DE.md §3.3, §3.4): what the Go88 and Hitclub clients
-- read differs from what the Sunwin one did, in two ways the database has to carry.
--   1. A station is named by a NUMBER on that wire — /lotte/cities, /lotte/all-provinces and /lotte/draw-schedule all answer
--      {id, …} and an order sends city_id —, and the client compares those ids with === (ABU:14-15). So every station gets a
--      number of its own, stable for good: the client caches the lists and an id that moved would buy a ticket at the wrong
--      station. The code stays the key (a draw's stream, a sheet's station): nothing else changes.
--   2. 302's catalog names its Central and South sub-modes as the Sunwin client read them, which is not how these clients
--      look them up (LodeController.setDanhDeData, LC:1441-1659): the Central shows the Lô Xiên tab (group "loxien", codes
--      loxien_2so/3so/4so) and its 3 Càng tab reads xiuchu_dau/duoi/dauduoi inside group "3cang"; the South's Lô Đá tab reads
--      da_2so/3so/4so. A group the client does not find throws in its own code and freezes the screen, so the rows are renamed
--      to the words these clients use. Prices, kinds and pay counts are untouched (the owner approved them on 2026-10-28).

-- ---------------------------------------------------------------------------------------------------
-- 1. A station's number
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.lode_station ADD COLUMN id smallint;

-- The numbers, once: the North 1, then the Central and the South in the order V132 seeded them (a region's main station
-- first, as the two sources list them). Written out rather than counted, so that a reader sees which station each id is.
UPDATE game.lode_station AS s SET id = given.id
  FROM (VALUES
    ('mienbac', 1),
    ('phuyen', 2), ('hue', 3), ('daklak', 4), ('quangnam', 5), ('danang', 6), ('khanhhoa', 7), ('binhdinh', 8),
    ('quangtri', 9), ('quangbinh', 10), ('gialai', 11), ('ninhthuan', 12), ('quangngai', 13), ('daknong', 14), ('kontum', 15),
    ('tphcm', 16), ('dongthap', 17), ('camau', 18), ('bentre', 19), ('vungtau', 20), ('baclieu', 21), ('dongnai', 22),
    ('cantho', 23), ('soctrang', 24), ('tayninh', 25), ('angiang', 26), ('binhthuan', 27), ('vinhlong', 28),
    ('binhduong', 29), ('travinh', 30), ('longan', 31), ('binhphuoc', 32), ('haugiang', 33), ('tiengiang', 34),
    ('kiengiang', 35), ('dalat', 36)) AS given (code, id)
 WHERE s.code = given.code;

-- A station without a number would be a station the client cannot name: the migration stops here rather than leave one.
DO $$
DECLARE
    missing integer;
BEGIN
    SELECT count(*) INTO missing FROM game.lode_station WHERE id IS NULL;
    IF missing > 0 THEN
        RAISE EXCEPTION 'game.lode_station has % station(s) this migration does not number; add them to its list', missing;
    END IF;
END
$$;

ALTER TABLE game.lode_station
    ALTER COLUMN id SET NOT NULL,
    ADD CONSTRAINT uq_lode_station_id UNIQUE (id),
    ADD CONSTRAINT ck_lode_station_id CHECK (id > 0);

COMMENT ON COLUMN game.lode_station.id IS
    'The station''s number on the generation-B wire (/lotte/cities, /lotte/all-provinces, /lotte/draw-schedule, an order''s city_id): never reused, never moved.';

-- ---------------------------------------------------------------------------------------------------
-- 2. 302's Central and South catalog, in the words these clients look up
-- ---------------------------------------------------------------------------------------------------

-- The Central's Lô Xiên: the client's Trung tab is Lô Xiên (the Lô Đá tab is hidden, LC:995-999) and reads group "loxien".
-- The rate is the Central's own (1 ăn 36 / 240 / 1.700), only the words change.
UPDATE game.lode_category SET type = 'loxien', group_name = 'Lô Xiên', code = 'loxien_2so', name = 'Xiên 2'
 WHERE game_id = 302 AND region = 2 AND code = 'loda_2so';
UPDATE game.lode_category SET type = 'loxien', group_name = 'Lô Xiên', code = 'loxien_3so', name = 'Xiên 3'
 WHERE game_id = 302 AND region = 2 AND code = 'loda_3so';
UPDATE game.lode_category SET type = 'loxien', group_name = 'Lô Xiên', code = 'loxien_4so', name = 'Xiên 4'
 WHERE game_id = 302 AND region = 2 AND code = 'loda_4so';

-- The Central's 3 Càng: the group keeps its name, its children are read under the South's codes (LC:1643-1665).
UPDATE game.lode_category SET code = 'xiuchu_dau' WHERE game_id = 302 AND region = 2 AND code = '3cang_dau';
UPDATE game.lode_category SET code = 'xiuchu_duoi' WHERE game_id = 302 AND region = 2 AND code = '3cang_duoi';
UPDATE game.lode_category SET code = 'xiuchu_dauduoi' WHERE game_id = 302 AND region = 2 AND code = '3cang_dauduoi';

-- The South's Lô Đá: the group keeps its name, its children are read as da_* (LC:1588-1614).
UPDATE game.lode_category SET code = 'da_2so' WHERE game_id = 302 AND region = 3 AND code = 'loda_2so';
UPDATE game.lode_category SET code = 'da_3so' WHERE game_id = 302 AND region = 3 AND code = 'loda_3so';
UPDATE game.lode_category SET code = 'da_4so' WHERE game_id = 302 AND region = 3 AND code = 'loda_4so';

-- Every code the clients look up is there, in the region that shows it: a renaming that missed a row would freeze a tab.
DO $$
DECLARE
    found integer;
BEGIN
    SELECT count(*) INTO found FROM game.lode_category
     WHERE game_id = 302
       AND ((region = 2 AND (type, code) IN (('loxien', 'loxien_2so'), ('loxien', 'loxien_3so'), ('loxien', 'loxien_4so'),
                                             ('3cang', 'xiuchu_dau'), ('3cang', 'xiuchu_duoi'), ('3cang', 'xiuchu_dauduoi')))
         OR (region = 3 AND (type, code) IN (('loda', 'da_2so'), ('loda', 'da_3so'), ('loda', 'da_4so'))));
    IF found <> 9 THEN
        RAISE EXCEPTION '302 catalog: % of the 9 renamed sub-modes are there', found;
    END IF;
END
$$;

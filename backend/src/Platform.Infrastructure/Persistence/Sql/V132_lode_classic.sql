-- Lô Đề (gid 302): the state lottery's stations and their calendar, its sheets kept for good, what each reading of the two
-- sources gave, and the game's catalog in the three regions (docs/THIET-KE-LO-DE.md §5.2, §4.2–4.3, §13 step 5).
--   game.lode_station      who draws on which day of the week, as the two sources name them
--   game.lode_sheet        a station's sheet of a day, once the two sources agreed on it (or an operator confirmed it): never
--                          updated, never deleted — the client's result calendar reaches back without end (ComboDatePicker.ts:50)
--   game.lode_sheet_fetch  one reading of one source's region page: when, what it answered, what it read
--   game.lode_category     302's sub-modes: the North's as 303's (27 numbers), the Central's and South's (18)

-- ---------------------------------------------------------------------------------------------------
-- The stations
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.lode_station (
    -- The client's city code (/cities, an order's city_code, the last part of a live key): never a "-", lower case as a
    -- draw's stream is (ck_lode_draw_stream: a 302 draw's stream is its station).
    code           text       PRIMARY KEY,
    -- Shown in the client's station picker.
    name           text       NOT NULL,
    -- 1 North, 2 Central, 3 South: the layout of its sheets.
    region         smallint   NOT NULL,
    -- The ISO days of the week it draws on, 1 Monday … 7 Sunday (the 2026 calendar: the sources agree on all seven days
    -- of 22–28 October).
    weekdays       smallint[] NOT NULL,
    -- Its place among its region's stations of a day: the main station first, as the sources list them.
    ord            smallint   NOT NULL,
    -- Its name in xskt.com.vn's feed and on minhngoc.net.vn's page (they differ for three stations).
    xskt_name      text       NOT NULL,
    minhngoc_name  text       NOT NULL,
    CONSTRAINT uq_lode_station_region UNIQUE (code, region),
    CONSTRAINT ck_lode_station_code CHECK (code ~ '^[a-z0-9]{1,16}$'),
    CONSTRAINT ck_lode_station_region CHECK (region IN (1, 2, 3)),
    CONSTRAINT ck_lode_station_weekdays CHECK (
        cardinality(weekdays) BETWEEN 1 AND 7 AND weekdays <@ ARRAY[1, 2, 3, 4, 5, 6, 7]::smallint[])
);

INSERT INTO game.lode_station (code, name, region, weekdays, ord, xskt_name, minhngoc_name) VALUES
    -- North: one draw a day, 18:15.
    ('mienbac', 'Miền Bắc', 1, '{1,2,3,4,5,6,7}', 1, 'Miền Bắc', 'Miền Bắc'),
    -- Central: 17:15.
    ('phuyen', 'Phú Yên', 2, '{1}', 1, 'Phú Yên', 'Phú Yên'),
    ('hue', 'Huế', 2, '{1,7}', 2, 'Thừa Thiên Huế', 'Huế'),
    ('daklak', 'Đắk Lắk', 2, '{2}', 1, 'Đắk Lắk', 'Đắk Lắk'),
    ('quangnam', 'Quảng Nam', 2, '{2}', 2, 'Quảng Nam', 'Quảng Nam'),
    ('danang', 'Đà Nẵng', 2, '{3,6}', 1, 'Đà Nẵng', 'Đà Nẵng'),
    ('khanhhoa', 'Khánh Hòa', 2, '{3,7}', 3, 'Khánh Hòa', 'Khánh Hòa'),
    ('binhdinh', 'Bình Định', 2, '{4}', 1, 'Bình Định', 'Bình Định'),
    ('quangtri', 'Quảng Trị', 2, '{4}', 2, 'Quảng Trị', 'Quảng Trị'),
    ('quangbinh', 'Quảng Bình', 2, '{4}', 3, 'Quảng Bình', 'Quảng Bình'),
    ('gialai', 'Gia Lai', 2, '{5}', 1, 'Gia Lai', 'Gia Lai'),
    ('ninhthuan', 'Ninh Thuận', 2, '{5}', 2, 'Ninh Thuận', 'Ninh Thuận'),
    ('quangngai', 'Quảng Ngãi', 2, '{6}', 2, 'Quảng Ngãi', 'Quảng Ngãi'),
    ('daknong', 'Đắk Nông', 2, '{6}', 3, 'Đắk Nông', 'Đắk Nông'),
    ('kontum', 'Kon Tum', 2, '{7}', 1, 'Kon Tum', 'Kon Tum'),
    -- South: 16:15.
    ('tphcm', 'Hồ Chí Minh', 3, '{1,6}', 1, 'Hồ Chí Minh', 'TP. HCM'),
    ('dongthap', 'Đồng Tháp', 3, '{1}', 2, 'Đồng Tháp', 'Đồng Tháp'),
    ('camau', 'Cà Mau', 3, '{1}', 3, 'Cà Mau', 'Cà Mau'),
    ('bentre', 'Bến Tre', 3, '{2}', 1, 'Bến Tre', 'Bến Tre'),
    ('vungtau', 'Vũng Tàu', 3, '{2}', 2, 'Vũng Tàu', 'Vũng Tàu'),
    ('baclieu', 'Bạc Liêu', 3, '{2}', 3, 'Bạc Liêu', 'Bạc Liêu'),
    ('dongnai', 'Đồng Nai', 3, '{3}', 1, 'Đồng Nai', 'Đồng Nai'),
    ('cantho', 'Cần Thơ', 3, '{3}', 2, 'Cần Thơ', 'Cần Thơ'),
    ('soctrang', 'Sóc Trăng', 3, '{3}', 3, 'Sóc Trăng', 'Sóc Trăng'),
    ('tayninh', 'Tây Ninh', 3, '{4}', 1, 'Tây Ninh', 'Tây Ninh'),
    ('angiang', 'An Giang', 3, '{4}', 2, 'An Giang', 'An Giang'),
    ('binhthuan', 'Bình Thuận', 3, '{4}', 3, 'Bình Thuận', 'Bình Thuận'),
    ('vinhlong', 'Vĩnh Long', 3, '{5}', 1, 'Vĩnh Long', 'Vĩnh Long'),
    ('binhduong', 'Bình Dương', 3, '{5}', 2, 'Bình Dương', 'Bình Dương'),
    ('travinh', 'Trà Vinh', 3, '{5}', 3, 'Trà Vinh', 'Trà Vinh'),
    ('longan', 'Long An', 3, '{6}', 2, 'Long An', 'Long An'),
    ('binhphuoc', 'Bình Phước', 3, '{6}', 3, 'Bình Phước', 'Bình Phước'),
    ('haugiang', 'Hậu Giang', 3, '{6}', 4, 'Hậu Giang', 'Hậu Giang'),
    ('tiengiang', 'Tiền Giang', 3, '{7}', 1, 'Tiền Giang', 'Tiền Giang'),
    ('kiengiang', 'Kiên Giang', 3, '{7}', 2, 'Kiên Giang', 'Kiên Giang'),
    ('dalat', 'Đà Lạt', 3, '{7}', 3, 'Lâm Đồng', 'Đà Lạt');

-- ---------------------------------------------------------------------------------------------------
-- The sheets, for good
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.lode_sheet (
    station     text        NOT NULL,
    region      smallint    NOT NULL,
    -- The day of the draw (its draw's draw_key).
    day         date        NOT NULL,
    -- In layout order, as a draw keeps its sheet (game.lode_sheet_fits).
    sheet       text[]      NOT NULL,
    -- 4 the two sources agreed on it · 5 an operator confirmed it by hand (as a draw's sheet_from).
    sheet_from  smallint    NOT NULL,
    recorded_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (station, day),
    CONSTRAINT fk_lode_sheet_station FOREIGN KEY (station, region) REFERENCES game.lode_station (code, region),
    CONSTRAINT ck_lode_sheet_fits CHECK (game.lode_sheet_fits(region, sheet)),
    CONSTRAINT ck_lode_sheet_from CHECK (sheet_from IN (4, 5))
);

-- A Lô Đề draw is written its station's kept sheet of its day, as kept — its numbers, and whence —, and no other: whoever
-- writes it, it settles on the state's results only. Assert-only (CLAUDE.md §8): it decides nothing, it refuses — AFTER the
-- row's own checks, so that a sheet that does not fit is still told as one (ck_lode_draw_sheet).
CREATE FUNCTION game.lode_draw_assert_kept_sheet() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (
        SELECT FROM game.lode_sheet AS s
         WHERE s.station = NEW.stream AND s.day = NEW.business_day AND s.region = NEW.region
           AND s.sheet = NEW.sheet AND s.sheet_from = NEW.sheet_from) THEN
        RAISE EXCEPTION 'lode draw % is written a sheet that % does not keep for %', NEW.id, NEW.stream, NEW.business_day
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_lode_draw_assert_kept_sheet
    AFTER UPDATE OF sheet ON game.lode_draw
    FOR EACH ROW
    WHEN (NEW.game_id = 302 AND NEW.sheet IS NOT NULL AND OLD.sheet IS NULL)
    EXECUTE FUNCTION game.lode_draw_assert_kept_sheet();

-- ---------------------------------------------------------------------------------------------------
-- What each reading of a source gave
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.lode_sheet_fetch (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- 1 xskt.com.vn (its RSS feed) · 2 minhngoc.net.vn (its region page).
    source       smallint    NOT NULL,
    region       smallint    NOT NULL,
    fetched_at   timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- The answer's HTTP status; 0 when none came (a timeout, a refused connection).
    http_status  smallint    NOT NULL,
    body_sha256  bytea,
    -- The whole sheets it read, and the first few things that did not read (a station being drawn, a block of an odd shape).
    sheets       integer     NOT NULL,
    problems     text[]      NOT NULL,
    -- Why the page as a whole did not read, when it did not.
    failure      text,
    CONSTRAINT ck_lode_sheet_fetch_source CHECK (source IN (1, 2) AND region IN (1, 2, 3)),
    CONSTRAINT ck_lode_sheet_fetch_counts CHECK (sheets >= 0 AND http_status BETWEEN 0 AND 999)
);

CREATE INDEX ix_lode_sheet_fetch_at ON game.lode_sheet_fetch (fetched_at);

-- ---------------------------------------------------------------------------------------------------
-- 302's catalog: the six groups each region's client shows (docs/HOP-DONG-LO-DE.md §3.4, chosen by index), at the prices the
-- owner approved on 2026-10-28 (Games.LoDe.Paytable.Approved; a test reads these rows against it).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lode_category (game_id, region, id, type, type_ord, group_name, code, name, ord, bet_kind, pay_count, rate_bp, guide) VALUES
    -- North: as Lô Đề Nhanh's, 27 numbers.
    (302, 1, 1, 'loto', 1, 'Bao Lô', 'loto_2so', 'Lô 2 Số', 1, 1, 27, 980000,
     'Đánh 2 chữ số cuối của 27 giải. Mỗi lần số về ăn gấp {{ODDS}} lần tiền một con. Ví dụ: đánh lô 79, một con 1K, thanh toán 27K; bảng giải có hai số tận cùng 79 thì ăn hai lần.'),
    (302, 1, 2, 'loto', 1, 'Bao Lô', 'loto_3so', 'Lô 3 Số', 2, 2, 23, 9500000,
     'Đánh 3 chữ số cuối của 23 giải có từ 3 chữ số trở lên. Mỗi lần số về ăn gấp {{ODDS}} lần tiền một con. Ví dụ: đánh lô 3 số 179, một con 1K, thanh toán 23K.'),
    (302, 1, 3, 'loxien', 2, 'Lô Xiên', 'loxien_2so', 'Xiên 2', 1, 3, 1, 170000,
     'Chọn 2 số, cả 2 số phải có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Thiếu một số là vé thua.'),
    (302, 1, 4, 'loxien', 2, 'Lô Xiên', 'loxien_3so', 'Xiên 3', 2, 4, 1, 750000,
     'Chọn 3 số, cả 3 số phải có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Thiếu một số là vé thua.'),
    (302, 1, 5, 'loxien', 2, 'Lô Xiên', 'loxien_4so', 'Xiên 4', 3, 5, 1, 3500000,
     'Chọn 4 số, cả 4 số phải có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Thiếu một số là vé thua.'),
    (302, 1, 6, 'dauduoi', 4, 'Đầu Đuôi', 'dauduoi_dau', 'Đầu', 1, 9, 1, 98000,
     'Đánh chữ số hàng chục của 2 số cuối giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 12345 có đầu là 4.'),
    (302, 1, 7, 'dauduoi', 4, 'Đầu Đuôi', 'dauduoi_duoi', 'Đuôi', 2, 10, 1, 98000,
     'Đánh chữ số cuối cùng của giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 12345 có đuôi là 5.'),
    (302, 1, 8, 'de', 5, 'Đánh Đề', 'de_dau', 'Đề Đầu', 1, 12, 1, 980000,
     'Đánh 2 chữ số cuối của giải Nhất. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Nhất 54321 thì đề đầu là 21.'),
    (302, 1, 9, 'de', 5, 'Đánh Đề', 'de_dacbiet', 'Đề Đặc Biệt', 2, 11, 1, 980000,
     'Đánh 2 chữ số cuối của giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 12345 thì đề là 45.'),
    (302, 1, 10, '3cang', 6, '3 Càng', '3cang', '3 Càng', 1, 14, 1, 9500000,
     'Đánh 3 chữ số cuối của giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 12345 thì 3 càng là 345.'),
    (302, 1, 11, 'lotruot', 3, 'Lô Trượt', 'lotruot4', 'Trượt Xiên 4', 1, 6, 1, 29000,
     'Chọn 4 số, không số nào được có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Chỉ cần một số về là vé thua.'),
    (302, 1, 12, 'lotruot', 3, 'Lô Trượt', 'lotruot8', 'Trượt Xiên 8', 2, 7, 1, 90000,
     'Chọn 8 số, không số nào được có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Chỉ cần một số về là vé thua.'),
    (302, 1, 13, 'lotruot', 3, 'Lô Trượt', 'lotruot10', 'Trượt Xiên 10', 3, 8, 1, 160000,
     'Chọn 10 số, không số nào được có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Chỉ cần một số về là vé thua.'),
    -- Central: 18 numbers; Lô Đá for Lô Xiên; 3 Càng's three heads and tails (§4.2: G7 the head, the special's last three the tail).
    (302, 2, 1, 'loto', 1, 'Bao Lô', 'loto_2so', 'Lô 2 Số', 1, 1, 18, 980000,
     'Đánh 2 chữ số cuối của 18 giải. Mỗi lần số về ăn gấp {{ODDS}} lần tiền một con. Ví dụ: đánh lô 79, một con 1K, thanh toán 18K; bảng giải có hai số tận cùng 79 thì ăn hai lần.'),
    (302, 2, 2, 'loto', 1, 'Bao Lô', 'loto_3so', 'Lô 3 Số', 2, 2, 17, 9500000,
     'Đánh 3 chữ số cuối của 17 giải có từ 3 chữ số trở lên. Mỗi lần số về ăn gấp {{ODDS}} lần tiền một con. Ví dụ: đánh lô 3 số 179, một con 1K, thanh toán 17K.'),
    (302, 2, 3, 'loda', 2, 'Lô Đá', 'loda_2so', 'Đá 2', 1, 3, 1, 360000,
     'Chọn 2 số, cả 2 số phải có trong 2 chữ số cuối của 18 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Thiếu một số là vé thua.'),
    (302, 2, 4, 'loda', 2, 'Lô Đá', 'loda_3so', 'Đá 3', 2, 4, 1, 2400000,
     'Chọn 3 số, cả 3 số phải có trong 2 chữ số cuối của 18 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Thiếu một số là vé thua.'),
    (302, 2, 5, 'loda', 2, 'Lô Đá', 'loda_4so', 'Đá 4', 3, 5, 1, 17000000,
     'Chọn 4 số, cả 4 số phải có trong 2 chữ số cuối của 18 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Thiếu một số là vé thua.'),
    (302, 2, 6, 'dauduoi', 4, 'Đầu Đuôi', 'dauduoi_dau', 'Đầu', 1, 9, 1, 98000,
     'Đánh chữ số hàng chục của 2 số cuối giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 123456 có đầu là 5.'),
    (302, 2, 7, 'dauduoi', 4, 'Đầu Đuôi', 'dauduoi_duoi', 'Đuôi', 2, 10, 1, 98000,
     'Đánh chữ số cuối cùng của giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 123456 có đuôi là 6.'),
    (302, 2, 8, 'de', 5, 'Đánh Đề', 'de_dau', 'Đề Đầu', 1, 12, 1, 980000,
     'Đánh 2 chữ số của giải Tám. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Tám 21 thì đề đầu là 21.'),
    (302, 2, 9, 'de', 5, 'Đánh Đề', 'de_dacbiet', 'Đề Đặc Biệt', 2, 11, 1, 980000,
     'Đánh 2 chữ số cuối của giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 123456 thì đề là 56.'),
    (302, 2, 10, '3cang', 6, '3 Càng', '3cang_dau', '3 Càng Đầu', 1, 15, 1, 9500000,
     'Đánh 3 chữ số của giải Bảy. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Bảy 321 thì 3 càng đầu là 321.'),
    (302, 2, 11, '3cang', 6, '3 Càng', '3cang_duoi', '3 Càng Đuôi', 2, 14, 1, 9500000,
     'Đánh 3 chữ số cuối của giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 123456 thì 3 càng đuôi là 456.'),
    (302, 2, 12, '3cang', 6, '3 Càng', '3cang_dauduoi', '3 Càng Đầu Đuôi', 3, 16, 2, 9500000,
     'Đánh cả giải Bảy và 3 chữ số cuối của giải Đặc Biệt, thanh toán 2 lần tiền một con. Mỗi lần số về ăn gấp {{ODDS}} lần tiền một con, về cả hai thì ăn hai lần.'),
    (302, 2, 13, 'lotruot', 3, 'Lô Trượt', 'lotruot4', 'Trượt Xiên 4', 1, 6, 1, 20000,
     'Chọn 4 số, không số nào được có trong 2 chữ số cuối của 18 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Chỉ cần một số về là vé thua.'),
    (302, 2, 14, 'lotruot', 3, 'Lô Trượt', 'lotruot8', 'Trượt Xiên 8', 2, 7, 1, 43000,
     'Chọn 8 số, không số nào được có trong 2 chữ số cuối của 18 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Chỉ cần một số về là vé thua.'),
    (302, 2, 15, 'lotruot', 3, 'Lô Trượt', 'lotruot10', 'Trượt Xiên 10', 3, 8, 1, 64000,
     'Chọn 10 số, không số nào được có trong 2 chữ số cuối của 18 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Chỉ cần một số về là vé thua.'),
    -- South: as the Central, but Đánh Đề adds its Đầu-Đuôi first and Xỉu Chủ stands for 3 Càng (no 3cang group: L5).
    (302, 3, 1, 'loto', 1, 'Bao Lô', 'loto_2so', 'Lô 2 Số', 1, 1, 18, 980000,
     'Đánh 2 chữ số cuối của 18 giải. Mỗi lần số về ăn gấp {{ODDS}} lần tiền một con. Ví dụ: đánh lô 79, một con 1K, thanh toán 18K; bảng giải có hai số tận cùng 79 thì ăn hai lần.'),
    (302, 3, 2, 'loto', 1, 'Bao Lô', 'loto_3so', 'Lô 3 Số', 2, 2, 17, 9500000,
     'Đánh 3 chữ số cuối của 17 giải có từ 3 chữ số trở lên. Mỗi lần số về ăn gấp {{ODDS}} lần tiền một con. Ví dụ: đánh lô 3 số 179, một con 1K, thanh toán 17K.'),
    (302, 3, 3, 'loda', 2, 'Lô Đá', 'loda_2so', 'Đá 2', 1, 3, 1, 360000,
     'Chọn 2 số, cả 2 số phải có trong 2 chữ số cuối của 18 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Thiếu một số là vé thua.'),
    (302, 3, 4, 'loda', 2, 'Lô Đá', 'loda_3so', 'Đá 3', 2, 4, 1, 2400000,
     'Chọn 3 số, cả 3 số phải có trong 2 chữ số cuối của 18 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Thiếu một số là vé thua.'),
    (302, 3, 5, 'loda', 2, 'Lô Đá', 'loda_4so', 'Đá 4', 3, 5, 1, 17000000,
     'Chọn 4 số, cả 4 số phải có trong 2 chữ số cuối của 18 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Thiếu một số là vé thua.'),
    (302, 3, 6, 'dauduoi', 4, 'Đầu Đuôi', 'dauduoi_dau', 'Đầu', 1, 9, 1, 98000,
     'Đánh chữ số hàng chục của 2 số cuối giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 123456 có đầu là 5.'),
    (302, 3, 7, 'dauduoi', 4, 'Đầu Đuôi', 'dauduoi_duoi', 'Đuôi', 2, 10, 1, 98000,
     'Đánh chữ số cuối cùng của giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 123456 có đuôi là 6.'),
    (302, 3, 8, 'de', 5, 'Đánh Đề', 'de_dauduoi', 'Đề Đầu Đuôi', 1, 13, 2, 980000,
     'Đánh cả giải Tám và 2 chữ số cuối của giải Đặc Biệt, thanh toán 2 lần tiền một con. Mỗi lần số về ăn gấp {{ODDS}} lần tiền một con, về cả hai thì ăn hai lần.'),
    (302, 3, 9, 'de', 5, 'Đánh Đề', 'de_dau', 'Đề Đầu', 2, 12, 1, 980000,
     'Đánh 2 chữ số của giải Tám. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Tám 21 thì đề đầu là 21.'),
    (302, 3, 10, 'de', 5, 'Đánh Đề', 'de_dacbiet', 'Đề Đặc Biệt', 3, 11, 1, 980000,
     'Đánh 2 chữ số cuối của giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 123456 thì đề là 56.'),
    (302, 3, 11, 'xiuchu', 6, 'Xỉu Chủ', 'xiuchu_dau', 'Xỉu Chủ Đầu', 1, 15, 1, 9500000,
     'Đánh 3 chữ số của giải Bảy. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Bảy 321 thì xỉu chủ đầu là 321.'),
    (302, 3, 12, 'xiuchu', 6, 'Xỉu Chủ', 'xiuchu_duoi', 'Xỉu Chủ Đuôi', 2, 14, 1, 9500000,
     'Đánh 3 chữ số cuối của giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 123456 thì xỉu chủ đuôi là 456.'),
    (302, 3, 13, 'xiuchu', 6, 'Xỉu Chủ', 'xiuchu_dauduoi', 'Xỉu Chủ Đầu Đuôi', 3, 16, 2, 9500000,
     'Đánh cả giải Bảy và 3 chữ số cuối của giải Đặc Biệt, thanh toán 2 lần tiền một con. Mỗi lần số về ăn gấp {{ODDS}} lần tiền một con, về cả hai thì ăn hai lần.'),
    (302, 3, 14, 'lotruot', 3, 'Lô Trượt', 'lotruot4', 'Trượt Xiên 4', 1, 6, 1, 20000,
     'Chọn 4 số, không số nào được có trong 2 chữ số cuối của 18 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Chỉ cần một số về là vé thua.'),
    (302, 3, 15, 'lotruot', 3, 'Lô Trượt', 'lotruot8', 'Trượt Xiên 8', 2, 7, 1, 43000,
     'Chọn 8 số, không số nào được có trong 2 chữ số cuối của 18 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Chỉ cần một số về là vé thua.'),
    (302, 3, 16, 'lotruot', 3, 'Lô Trượt', 'lotruot10', 'Trượt Xiên 10', 3, 8, 1, 64000,
     'Chọn 10 số, không số nào được có trong 2 chữ số cuối của 18 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Chỉ cần một số về là vé thua.');

-- ---------------------------------------------------------------------------------------------------
-- The runtime role
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.lode_station TO platform_app;
-- A published result is kept as it was read: inserted once, never updated, never deleted (no grant for either).
GRANT SELECT, INSERT ON game.lode_sheet TO platform_app;
GRANT SELECT, INSERT ON game.lode_sheet_fetch TO platform_app;

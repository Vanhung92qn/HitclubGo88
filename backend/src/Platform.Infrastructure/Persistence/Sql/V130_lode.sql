-- Lô Đề (gid 302, bundle lode) and Lô Đề Nhanh (gid 303, bundle lodesieutoc): the family's draws, tickets and catalog, the
-- escrow kind of a draw, the lease rows and the switches — inserted CLOSED (docs/THIET-KE-LO-DE.md §6, approved 2026-10-28).
-- V130: the lane's own number (V100–V119 are other lanes'); it applies after V094 by its stamp.
--
-- A house game played on draws: a ticket (one bet kind, its numbers, a stake per number) is for ONE draw; the draw's sheet
-- of prizes decides every ticket of it; the house pays the winners and keeps the rest (house_capital). Business decisions —
-- what a ticket costs and pays, which tickets are sold, how a sheet is read — live in C# (Games.LoDe,
-- Platform.Infrastructure.Games.LoDe). This file declares what must hold whatever the code does:
--   * a draw takes tickets only while it is open, and only before its close on the database's clock         (trigger)
--   * a draw has no sheet while it takes tickets; its sheet is written once and never changes; a sheet fits the layout
--     of its region (27 numbers in the North, 18 elsewhere, each of its prize's digits)          (CHECK, assert-only trigger)
--   * a draw moves only 1 → 2 → 3, 1 → 4 or 2 → 4, and nothing it was opened with changes        (assert-only trigger)
--   * a Lô Đề Nhanh draw (303) is closed WITH its sheet — it is drawn at the close, when its tickets are frozen  (CHECK)
--   * one open draw per stream of Lô Đề Nhanh; a draw's key is unique in its game and stream     (partial unique, UNIQUE)
--   * a ticket's cost is its stake × pay count × numbers (once for Xiên, Đá and trượt tickets), within the clients' caps;
--     its result is written once, only by the settlement of its draw                                  (CHECK, trigger)
-- Money never moves here: tickets, settlements and voids are ledger transactions that write these rows in the same
-- database transaction (PostgresLedger.PostWithinLockedAsync).

-- ---------------------------------------------------------------------------------------------------
-- Draws
-- ---------------------------------------------------------------------------------------------------

-- Whether a sheet fits the layout of a region: 27 numbers in the North (Lô Đề Nhanh's draws too), 18 in the Central and
-- South — each with exactly its prize's digits, in layout order, the special prize first (Games.LoDe.SheetLayout). Checked
-- against the published draws of 20–28 October 2026.
CREATE FUNCTION game.lode_sheet_fits(region smallint, sheet text[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT array_ndims(sheet) = 1
           AND coalesce(
               array_agg(char_length(s.number) ORDER BY s.at)
                   = CASE WHEN region = 1
                          THEN ARRAY[5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 3, 3, 3, 2, 2, 2, 2]
                          ELSE ARRAY[6, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 4, 4, 4, 4, 3, 2] END
               AND bool_and(s.number ~ '^[0-9]+$'),
               false)
      FROM unnest(sheet) WITH ORDINALITY AS s(number, at)
$$;

CREATE TABLE game.lode_draw (
    id              bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid: 302 Lô Đề (the state lottery's results), 303 Lô Đề Nhanh (the server's own draws).
    game_id         smallint    NOT NULL,
    -- 303: the stream, its period in seconds as the client's game list names it ("60", "180", "300"). 302: the station's
    -- code — never with a "-": the client splits its live keys on it (docs/HOP-DONG-LO-DE.md §3.3).
    stream          text        NOT NULL,
    -- 303: "yyyyMMdd-NNNN", the client's draw id (Games.LoDe.StreamDraw.Key). 302: "yyyyMMdd", the day of the draw.
    draw_key        text        NOT NULL,
    -- The business day the draw belongs to (Asia/Ho_Chi_Minh: Platform.Core.Time.BusinessCalendar).
    business_day    date        NOT NULL,
    -- 1 North, 2 Central, 3 South (the client's REGIONS): the layout of the sheet. Lô Đề Nhanh's are northern sheets.
    region          smallint    NOT NULL,
    -- 1 open (takes tickets) · 2 closed (tickets frozen) · 3 settled · 4 voided.
    status          smallint    NOT NULL DEFAULT 1,
    -- The schedule, set at the open: tickets from opens_at until closes_at; the settlement not before settles_at (303: the
    -- end of the client's reveal of the sheet, so a balance never tells the result before the machine has shown it).
    opens_at        timestamptz NOT NULL,
    closes_at       timestamptz NOT NULL,
    settles_at      timestamptz NOT NULL,
    closed_at       timestamptz,
    settled_at      timestamptz,
    voided_at       timestamptz,
    -- The sheet, in layout order; written once: 303 at the close, 302 when two sources agree on the state's results.
    sheet           text[],
    -- How the sheet was decided: 1 drawn (the cryptographic generator) · 2 set by the admin · 3 chosen by the auto-lose
    -- lever · 4 read from the sources · 5 confirmed by hand by an operator.
    sheet_from      smallint,
    drawn_at        timestamptz,
    CONSTRAINT uq_lode_draw_key UNIQUE (game_id, stream, draw_key),
    CONSTRAINT ck_lode_draw_game CHECK (game_id IN (302, 303)),
    CONSTRAINT ck_lode_draw_stream CHECK (stream ~ '^[a-z0-9]{1,16}$'),
    CONSTRAINT ck_lode_draw_key CHECK (
        (game_id = 303 AND draw_key ~ '^[0-9]{8}-[0-9]{4}$') OR (game_id = 302 AND draw_key ~ '^[0-9]{8}$')),
    CONSTRAINT ck_lode_draw_day CHECK (to_char(business_day, 'YYYYMMDD') = left(draw_key, 8)),
    CONSTRAINT ck_lode_draw_region CHECK (region IN (1, 2, 3) AND (game_id = 302 OR region = 1)),
    CONSTRAINT ck_lode_draw_status CHECK (status IN (1, 2, 3, 4)),
    CONSTRAINT ck_lode_draw_schedule CHECK (opens_at < closes_at AND closes_at <= settles_at),
    CONSTRAINT ck_lode_draw_closed CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_lode_draw_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_lode_draw_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    CONSTRAINT ck_lode_draw_sheet CHECK (sheet IS NULL OR game.lode_sheet_fits(region, sheet)),
    CONSTRAINT ck_lode_draw_sheet_told CHECK (
        (sheet IS NULL) = (sheet_from IS NULL) AND (sheet IS NULL) = (drawn_at IS NULL) AND sheet_from BETWEEN 1 AND 5),
    -- No sheet while tickets are taken; none settled without one; Lô Đề Nhanh closes with its sheet.
    CONSTRAINT ck_lode_draw_sheet_when CHECK (
        (status <> 1 OR sheet IS NULL) AND (status <> 3 OR sheet IS NOT NULL)
        AND (game_id <> 303 OR status IN (1, 4) OR sheet IS NOT NULL)),
    -- Whose sheet it is: Lô Đề settles on the state lottery's results only (read from the sources or confirmed by hand —
    -- never drawn, set or chosen here); Lô Đề Nhanh's is the server's own (drawn, set by the admin, chosen by auto-lose).
    CONSTRAINT ck_lode_draw_sheet_whose CHECK (
        sheet_from IS NULL OR (game_id = 302 AND sheet_from IN (4, 5)) OR (game_id = 303 AND sheet_from IN (1, 2, 3)))
);

-- One open draw per stream of Lô Đề Nhanh: the next opens as the last closes, and two drivers cannot both open one.
-- (Lô Đề keeps a week of draws open per station: the client sells tickets up to six days ahead.)
CREATE UNIQUE INDEX uq_lode_draw_open_stream ON game.lode_draw (game_id, stream) WHERE status = 1 AND game_id = 303;

-- A stream's draws, newest first: what the client's time-left, results and analytics read.
CREATE INDEX ix_lode_draw_stream ON game.lode_draw (game_id, stream, id DESC);

-- A game's draws still to end, open or closed: what its driver reads every turn, and the reconciliation's live checks. A few
-- rows of a table that grows by two thousand a day.
CREATE INDEX ix_lode_draw_live ON game.lode_draw (game_id, id) WHERE status IN (1, 2);

-- A game's draws of one business day: the day's top winners.
CREATE INDEX ix_lode_draw_day ON game.lode_draw (game_id, business_day);

-- Every UPDATE of a draw is a transition — or, on a closed draw of Lô Đề, the writing of its sheet — and nothing it was
-- opened with changes; a sheet once written never changes. A close is not before closes_at and a settlement not before
-- settles_at, on the database's clock. Assert-only: it decides nothing, it refuses (CLAUDE.md §8).
CREATE FUNCTION game.lode_draw_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 4))
         OR (OLD.status = 2 AND NEW.status IN (3, 4))
         OR (OLD.status = 2 AND NEW.status = 2 AND OLD.sheet IS NULL AND NEW.sheet IS NOT NULL)) THEN
        RAISE EXCEPTION 'lode draw % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.stream, NEW.draw_key, NEW.business_day, NEW.region, NEW.opens_at, NEW.closes_at, NEW.settles_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.stream, OLD.draw_key, OLD.business_day, OLD.region, OLD.opens_at, OLD.closes_at, OLD.settles_at) THEN
        RAISE EXCEPTION 'lode draw % keeps the key and the schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.sheet IS NOT NULL AND (NEW.sheet, NEW.sheet_from, NEW.drawn_at) IS DISTINCT FROM (OLD.sheet, OLD.sheet_from, OLD.drawn_at) THEN
        RAISE EXCEPTION 'lode draw % keeps the sheet it was drawn with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'lode draw % keeps the time it was closed at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status = 1 AND NEW.status = 2 AND clock_timestamp() < OLD.closes_at THEN
        RAISE EXCEPTION 'lode draw % closes at %, not before', OLD.id, OLD.closes_at
            USING ERRCODE = 'GAM05';
    END IF;

    IF NEW.status = 3 AND clock_timestamp() < OLD.settles_at THEN
        RAISE EXCEPTION 'lode draw % is settled at % at the earliest: a balance must not tell its result before it is shown',
                        OLD.id, OLD.settles_at
            USING ERRCODE = 'GAM05';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_lode_draw_assert_update
    BEFORE UPDATE ON game.lode_draw
    FOR EACH ROW EXECUTE FUNCTION game.lode_draw_assert_update();

-- ---------------------------------------------------------------------------------------------------
-- Tickets
-- ---------------------------------------------------------------------------------------------------

-- Whether a ticket's numbers are numbers: one to ten, each of one to three digits, all of the same length, none twice. Which
-- length a kind takes is the code's (Games.LoDe.BetKinds); a number twice would let a Xiên win on one number.
CREATE FUNCTION game.lode_numbers_fit(numbers text[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT array_ndims(numbers) = 1
           AND cardinality(numbers) BETWEEN 1 AND 10
           AND coalesce(bool_and(n IS NOT NULL AND n ~ '^[0-9]{1,3}$'), false)
           AND count(DISTINCT n) = cardinality(numbers)
           AND count(DISTINCT char_length(n)) = 1
      FROM unnest(numbers) AS n
$$;

-- One row per ticket sold: one POST of the client. The price it was sold at is kept with it — a catalog change applies
-- to the tickets sold after it.
CREATE TABLE game.lode_ticket (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the server when the POST arrives (the client sends no id): the ledger key of the sale is made of it, so a
    -- sale whose outcome was not known is sent again under the same key, never under a new one (CLAUDE.md rule 10).
    request_id   uuid        NOT NULL,
    draw_id      bigint      NOT NULL REFERENCES game.lode_draw (id),
    player_id    bigint      NOT NULL REFERENCES identity.player (id),
    -- The login that bought it (no foreign key: ended logins are deleted by housekeeping, tickets never are).
    login_id     bigint      NOT NULL,
    -- The catalog row it was bought as (game.lode_category of its draw's game and region): its name in the history.
    category_id  smallint    NOT NULL,
    -- Games.LoDe.BetKind: what the numbers are compared with.
    bet_kind     smallint    NOT NULL,
    -- As the player picked them, leading zeros kept.
    numbers      text[]      NOT NULL,
    unit_stake   bigint      NOT NULL,
    pay_count    smallint    NOT NULL,
    -- "1 ăn N" in ten-thousandths (98 is 980000; 2.9 is 29000).
    rate_bp      bigint      NOT NULL,
    cost         bigint      NOT NULL,
    placed_at    timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- Written once, by the settlement of its draw: its matches and what it got back.
    hits         integer,
    returned     bigint,
    CONSTRAINT uq_lode_ticket_request UNIQUE (request_id),
    CONSTRAINT ck_lode_ticket_kind CHECK (bet_kind BETWEEN 1 AND 16),
    CONSTRAINT ck_lode_ticket_numbers CHECK (game.lode_numbers_fit(numbers)),
    CONSTRAINT ck_lode_ticket_price CHECK (unit_stake >= 1000 AND pay_count >= 1 AND rate_bp >= 1),
    -- Xiên, Đá and trượt tickets (kinds 3 to 8) cost once for the whole ticket; the others once per number.
    CONSTRAINT ck_lode_ticket_cost CHECK (
        cost BETWEEN 1 AND 900000000
        AND cost = unit_stake * pay_count * (CASE WHEN bet_kind BETWEEN 3 AND 8 THEN 1 ELSE cardinality(numbers) END)),
    CONSTRAINT ck_lode_ticket_result CHECK (
        (hits IS NULL) = (returned IS NULL) AND hits >= 0 AND returned BETWEEN 0 AND 9007199254740991)
);

-- A draw's tickets in sale order: the settlement, the void, the reconciliation.
CREATE INDEX ix_lode_ticket_draw ON game.lode_ticket (draw_id, id);
-- A player's tickets, newest first: the client's history.
CREATE INDEX ix_lode_ticket_player ON game.lode_ticket (player_id, id DESC);

-- Every statement that inserts tickets: each ticket's draw is open and its close has not come on the database's clock.
-- The draw is read FOR SHARE — the lock a sale takes on it — so a sale that slips in beside a close waits for it, and is
-- then refused (as V014 does for Sicbo's bets). The clock is checked here too: a draw whose driver is late to close it
-- takes no ticket after its close all the same. And each ticket is sold as an ENABLED row of its draw's catalog — that
-- row's kind, pay count and rate exactly: a ticket at a price of its own cannot be inserted (review round 1).
CREATE FUNCTION game.lode_ticket_assert_insert() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT d.id, d.status, d.closes_at
          FROM game.lode_draw AS d
         WHERE d.id = ANY (ARRAY(SELECT DISTINCT w.draw_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 OR clock_timestamp() >= seen.closes_at THEN
            RAISE EXCEPTION 'lode draw % takes no ticket (status %, closes at %)', seen.id, seen.status, seen.closes_at
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    FOR seen IN
        SELECT w.id, w.category_id
          FROM written AS w
          JOIN game.lode_draw AS d ON d.id = w.draw_id
          LEFT JOIN game.lode_category AS c
                 ON c.game_id = d.game_id AND c.region = d.region AND c.id = w.category_id AND c.enabled
         WHERE c.id IS NULL OR (c.bet_kind, c.pay_count, c.rate_bp) IS DISTINCT FROM (w.bet_kind, w.pay_count, w.rate_bp)
    LOOP
        RAISE EXCEPTION 'lode ticket % is not sold as the enabled catalog row % of its draw: kind, pay count and rate are that row''s',
                        seen.id, seen.category_id
            USING ERRCODE = 'GAM06';
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_lode_ticket_assert_insert
    AFTER INSERT ON game.lode_ticket
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.lode_ticket_assert_insert();

-- Every updated ticket: only its result changes, once, and only once its draw is settled — the settlement moves the draw
-- first, then writes what each ticket got. BEFORE and without effect of its own (CLAUDE.md §3.3).
CREATE FUNCTION game.lode_ticket_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    draw_status smallint;
BEGIN
    IF (NEW.id, NEW.request_id, NEW.draw_id, NEW.player_id, NEW.login_id, NEW.category_id, NEW.bet_kind, NEW.numbers,
        NEW.unit_stake, NEW.pay_count, NEW.rate_bp, NEW.cost, NEW.placed_at)
       IS DISTINCT FROM
       (OLD.id, OLD.request_id, OLD.draw_id, OLD.player_id, OLD.login_id, OLD.category_id, OLD.bet_kind, OLD.numbers,
        OLD.unit_stake, OLD.pay_count, OLD.rate_bp, OLD.cost, OLD.placed_at) THEN
        RAISE EXCEPTION 'lode ticket % keeps what it was sold as', OLD.id
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'lode ticket % has its result already', OLD.id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT d.status INTO draw_status FROM game.lode_draw AS d WHERE d.id = NEW.draw_id;
    IF draw_status <> 3 THEN
        RAISE EXCEPTION 'the result of lode ticket % is written by the settlement of its draw (status %)', OLD.id, draw_status
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_lode_ticket_assert_update
    BEFORE UPDATE ON game.lode_ticket
    FOR EACH ROW EXECUTE FUNCTION game.lode_ticket_assert_update();

-- ---------------------------------------------------------------------------------------------------
-- The catalog: what the clients' /categories show and what a ticket is sold at
-- ---------------------------------------------------------------------------------------------------

-- One row per sub-mode of a game in a region. A group (`type`) is shown under its `group_name`; its rows in `ord` order —
-- Lô Đề's client picks a sub-mode by its place in the group (docs/HOP-DONG-LO-DE.md §3.4). `id` is what the client sends
-- back as category_id; Lô Đề Nhanh's three trượt rows must be 11, 12 and 13 (its history tells them by those ids, §2.5).
CREATE TABLE game.lode_category (
    game_id     smallint NOT NULL,
    region      smallint NOT NULL,
    id          smallint NOT NULL,
    type        text     NOT NULL,
    type_ord    smallint NOT NULL,
    group_name  text     NOT NULL,
    code        text     NOT NULL,
    name        text     NOT NULL,
    ord         smallint NOT NULL,
    bet_kind    smallint NOT NULL,
    pay_count   smallint NOT NULL,
    rate_bp     bigint   NOT NULL,
    -- Two sentences at least, joined by ". " — the client reads the second without looking (§2.5); {{ODDS}} is the rate.
    guide       text     NOT NULL,
    enabled     boolean  NOT NULL DEFAULT true,
    PRIMARY KEY (game_id, region, id),
    CONSTRAINT uq_lode_category_code UNIQUE (game_id, region, code),
    CONSTRAINT uq_lode_category_place UNIQUE (game_id, region, type, ord),
    CONSTRAINT ck_lode_category_game CHECK (game_id IN (302, 303) AND region IN (1, 2, 3) AND (game_id = 302 OR region = 1)),
    CONSTRAINT ck_lode_category_kind CHECK (bet_kind BETWEEN 1 AND 16),
    CONSTRAINT ck_lode_category_price CHECK (pay_count >= 1 AND rate_bp >= 1),
    CONSTRAINT ck_lode_category_guide CHECK (strpos(guide, '. ') > 0)
);

-- Lô Đề Nhanh (303): northern sheets, the six groups its client shows (LDSTController.ts:572-584), at the prices the
-- owner approved on 2026-10-28 (Games.LoDe.Paytable.Approved; a test reads these rows against it).
INSERT INTO game.lode_category (game_id, region, id, type, type_ord, group_name, code, name, ord, bet_kind, pay_count, rate_bp, guide) VALUES
    (303, 1, 1, 'loto', 1, 'Bao Lô', 'loto_2so', 'Lô 2 Số', 1, 1, 27, 980000,
     'Đánh 2 chữ số cuối của 27 giải. Mỗi lần số về ăn gấp {{ODDS}} lần tiền một con. Ví dụ: đánh lô 79, một con 1K, thanh toán 27K; bảng giải có hai số tận cùng 79 thì thắng 2 x 1K x {{ODDS}}.'),
    (303, 1, 2, 'loto', 1, 'Bao Lô', 'loto_3so', 'Lô 3 Số', 2, 2, 23, 9500000,
     'Đánh 3 chữ số cuối của 23 giải có từ 3 chữ số trở lên. Mỗi lần số về ăn gấp {{ODDS}} lần tiền một con. Ví dụ: đánh lô 3 số 179, một con 1K, thanh toán 23K.'),
    (303, 1, 3, 'loxien', 2, 'Lô Xiên', 'loxien_2so', 'Xiên 2', 1, 3, 1, 170000,
     'Chọn 2 số, cả 2 số phải có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Ví dụ: xiên 12 - 34 cược 1K, cả 12 và 34 cùng về thì thắng 1K x {{ODDS}}.'),
    (303, 1, 4, 'loxien', 2, 'Lô Xiên', 'loxien_3so', 'Xiên 3', 2, 4, 1, 750000,
     'Chọn 3 số, cả 3 số phải có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Thiếu một số là vé thua.'),
    (303, 1, 5, 'loxien', 2, 'Lô Xiên', 'loxien_4so', 'Xiên 4', 3, 5, 1, 3500000,
     'Chọn 4 số, cả 4 số phải có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Thiếu một số là vé thua.'),
    (303, 1, 6, 'dauduoi', 4, 'Đầu Đuôi', 'dauduoi_dau', 'Đầu', 1, 9, 1, 98000,
     'Đánh chữ số hàng chục của 2 số cuối giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 12345 có đầu là 4.'),
    (303, 1, 7, 'dauduoi', 4, 'Đầu Đuôi', 'dauduoi_duoi', 'Đuôi', 2, 10, 1, 98000,
     'Đánh chữ số cuối cùng của giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 12345 có đuôi là 5.'),
    (303, 1, 8, 'de', 5, 'Đánh Đề', 'de_dau', 'Đề Đầu', 1, 12, 1, 980000,
     'Đánh 2 chữ số cuối của giải Nhất. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Nhất 54321 thì đề đầu là 21.'),
    (303, 1, 9, 'de', 5, 'Đánh Đề', 'de_dacbiet', 'Đề Đặc Biệt', 2, 11, 1, 980000,
     'Đánh 2 chữ số cuối của giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 12345 thì đề là 45.'),
    (303, 1, 10, '3cang', 6, '3 Càng', '3cang', '3 Càng', 1, 14, 1, 9500000,
     'Đánh 3 chữ số cuối của giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 12345 thì 3 càng là 345.'),
    (303, 1, 11, 'lotruot', 3, 'Lô Trượt', 'lotruot4', 'Trượt Xiên 4', 1, 6, 1, 29000,
     'Chọn 4 số, không số nào được có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Chỉ cần một số về là vé thua.'),
    (303, 1, 12, 'lotruot', 3, 'Lô Trượt', 'lotruot8', 'Trượt Xiên 8', 2, 7, 1, 90000,
     'Chọn 8 số, không số nào được có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Chỉ cần một số về là vé thua.'),
    (303, 1, 13, 'lotruot', 3, 'Lô Trượt', 'lotruot10', 'Trượt Xiên 10', 3, 8, 1, 160000,
     'Chọn 10 số, không số nào được có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Chỉ cần một số về là vé thua.');

-- ---------------------------------------------------------------------------------------------------
-- The ledger: a draw's escrow, owned by its game.lode_draw id. (24 and 25 are taken by other lanes: Baccarat, Rồng Hổ.)
-- ---------------------------------------------------------------------------------------------------

INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (26, 'lo_de_draw_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------
-- The games' lease rows and their switches, CLOSED: an operator opens each (game-switch 303 open).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (302), (303);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note) VALUES
    (302, false, now(), 'migration V130', 'Lô Đề is brought in closed: it opens with game-switch 302 open'),
    (303, false, now(), 'migration V130', 'Lô Đề Nhanh is brought in closed: it opens with game-switch 303 open');

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.lode_draw, game.lode_ticket, game.lode_category TO platform_app;

-- A draw is inserted open, with everything it is played under; only a transition — or its sheet — moves it.
GRANT INSERT (game_id, stream, draw_key, business_day, region, opens_at, closes_at, settles_at) ON game.lode_draw TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at, sheet, sheet_from, drawn_at) ON game.lode_draw TO platform_app;

GRANT INSERT (request_id, draw_id, player_id, login_id, category_id, bet_kind, numbers, unit_stake, pay_count, rate_bp, cost)
    ON game.lode_ticket TO platform_app;
GRANT UPDATE (hits, returned) ON game.lode_ticket TO platform_app;

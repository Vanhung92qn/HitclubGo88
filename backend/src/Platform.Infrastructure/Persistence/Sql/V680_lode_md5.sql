-- V680: Lô Đề Siêu Tốc MD5 (canonical id 2303), the gen-B clients' Lô Đề Nhanh (their gid 1005, lobby tile mn_1005;
-- docs/cong/go88/HOP-DONG-LO-DE.md §5–§8): the same family as 302 and 303 (game.lode_*), another machine. Its sheet is drawn when a
-- draw OPENS and committed to by an md5 shown before any ticket; a player may buy tickets for draws not yet open (Nuôi số), each one
-- ticket of its own. The lane's number V680 and its stamp (20261220070000) are from the lead's block for chat #7 (2026-12-16).
--
-- On EVERY database of this line (CLAUDE.md §9). While the game is closed nothing writes a row of it: its switch is inserted CLOSED.
--
-- What it brings, on the family's tables:
--   * game.lode_draw takes 2303. A draw of 2303 may be SCHEDULED (status 0): a row made for a draw that is not open yet, so that a
--     Nuôi số ticket has a draw to be sold for; it has no sheet. It opens 0 → 1 with its sheet, or is inserted open with it (1). From
--     its opening it has its sheet, and its commitment: commit_key (32 letters and digits, drawn by a cryptographic source) and md5
--     — CHECKED against them, so the database itself holds the md5 to the string it was made from (Games.LoDe.Md5.LoDeMd5Commitment:
--     "#" + draw_key + "{" + the 27 numbers joined by "-" + "}" + commit_key, the md5 of its UTF-8 bytes, lowercase hex). The sheet and
--     the commitment are written once and never change: the origin a closed draw shows hashes to the md5 published at its open.
--     A 2303 sheet is drawn (1) or set by the admin for the stream's next draw (2) — never chosen by auto-lose: the owner's answer to
--     the contract's question 2 is pending, and its option A has none.
--   * A scheduled draw takes tickets as an open one does: before its close, on the database's clock.
--   * One open draw per stream of 2303, as of 303.
--   * game.lode_category takes 2303: the 13 rows of the client's fixed ids (betTypeId 1–13, SC:32-56), each in the group the client
--     names by its own id (categoryId 1–6: type_ord), at 303's prices (Games.LoDe.Paytable.Approved).
--   * game.lode_md5_result_set: the admin's set result of a 2303 stream, one pending a stream, laid on the stream's NEXT draw to open
--     (the owner's A21: "admin đặt kết quả cho kỳ kế") — never on one open already: its sheet is committed — and its one writer,
--     game.admin_set_lode_md5_result, result_setter's (as V133's for 303).
--   * The lease row and the switch of 2303, CLOSED.
-- No new escrow or reference kind: a 2303 draw's escrow is kind 26 and its reference 13, as every Lô Đề draw's. The new columns are the
-- draw row's own: P7b's compaction deletes them with it (ledger.compact_rounds, unchanged).
--
-- Live-safe: two nullable columns (no rewrite), constraints replaced NOT VALID (no scan under the lock; V681 validates them), one
-- partial index, two trigger functions replaced, rows and grants. The ALTERs take game.lode_draw's and game.lode_category's ACCESS
-- EXCLUSIVE lock until this migration commits: a sale, a close or a settlement of Lô Đề waits for the rest of this migration, which
-- scans nothing but the index's build. Each lock is asked under the migrator's lock timeout (LiveMigration): held by the game, the
-- migration gives way (55P03) and is tried again whole.
--
-- Not while a compaction runs (as V509, V555, V581): the compactor's advisory lock (LedgerCompactor.LockKey), taken FIRST, makes this
-- wait for a run in progress and refuses one that would start meanwhile, until this commits — a batch deleting draws behind a
-- migration that held game.lode_draw while it waited for the run's lock would be a deadlock.
SELECT pg_advisory_xact_lock(4850180330788967473);

-- ---------------------------------------------------------------------------------------------------------------------
-- Draws
-- ---------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.lode_draw
    -- 2303: the secret tail of the committed string, drawn at the open with the sheet.
    ADD COLUMN commit_key text,
    -- 2303: what the client is shown from the open: md5("#" || draw_key || "{" || the sheet joined by "-" || "}" || commit_key).
    ADD COLUMN md5 text;

ALTER TABLE game.lode_draw
    DROP CONSTRAINT ck_lode_draw_game,
    DROP CONSTRAINT ck_lode_draw_key,
    DROP CONSTRAINT ck_lode_draw_status,
    DROP CONSTRAINT ck_lode_draw_closed,
    DROP CONSTRAINT ck_lode_draw_sheet_when,
    DROP CONSTRAINT ck_lode_draw_sheet_whose;

ALTER TABLE game.lode_draw
    ADD CONSTRAINT ck_lode_draw_game CHECK (game_id IN (302, 303, 2303)) NOT VALID,
    ADD CONSTRAINT ck_lode_draw_key CHECK (
        (game_id IN (303, 2303) AND draw_key ~ '^[0-9]{8}-[0-9]{4}$') OR (game_id = 302 AND draw_key ~ '^[0-9]{8}$')) NOT VALID,
    -- 0 scheduled (2303 only: a draw made for the tickets bought ahead, not open yet) · 1 open · 2 closed · 3 settled · 4 voided.
    ADD CONSTRAINT ck_lode_draw_status CHECK (status IN (0, 1, 2, 3, 4) AND (status <> 0 OR game_id = 2303)) NOT VALID,
    ADD CONSTRAINT ck_lode_draw_closed CHECK (
        (closed_at IS NULL) = (status IN (0, 1)) AND (closed_at IS NULL OR closed_at >= opens_at)) NOT VALID,
    -- No sheet while 302 or 303 take tickets, none settled without one, 303 closes with its sheet; a 2303 draw has its sheet from its
    -- opening on (a scheduled one has none; a voided one may have either).
    ADD CONSTRAINT ck_lode_draw_sheet_when CHECK (
        (status <> 1 OR sheet IS NULL OR game_id = 2303) AND (status <> 3 OR sheet IS NOT NULL)
        AND (game_id <> 303 OR status IN (1, 4) OR sheet IS NOT NULL)
        AND (game_id <> 2303 OR status = 4 OR (status = 0) = (sheet IS NULL))) NOT VALID,
    -- Lô Đề's sheets are the state's (read, or confirmed by hand); Lô Đề Nhanh's the server's (drawn, set, chosen by auto-lose);
    -- Siêu Tốc MD5's drawn or set by the admin for the stream's next draw — no auto-lose (the contract's question 2, option A).
    ADD CONSTRAINT ck_lode_draw_sheet_whose CHECK (
        sheet_from IS NULL OR (game_id = 302 AND sheet_from IN (4, 5)) OR (game_id = 303 AND sheet_from IN (1, 2, 3))
        OR (game_id = 2303 AND sheet_from IN (1, 2))) NOT VALID,
    -- The commitment: 2303's alone, with its sheet and only with it, and the md5 IS the string's.
    ADD CONSTRAINT ck_lode_draw_commitment CHECK (
        (commit_key IS NULL) = (md5 IS NULL)
        AND (commit_key IS NULL OR game_id = 2303)
        AND (game_id <> 2303 OR (commit_key IS NULL) = (sheet IS NULL))
        AND (commit_key IS NULL
             OR (commit_key ~ '^[0-9A-Za-z]{32}$'
                 AND md5 = md5('#' || draw_key || '{' || array_to_string(sheet, '-') || '}' || commit_key)))) NOT VALID;

-- One open draw per stream of Siêu Tốc MD5, as of Lô Đề Nhanh: the next opens as the last closes, and two drivers cannot both open one.
-- (Its scheduled draws are many per stream: a player buys up to twenty draws ahead.)
CREATE UNIQUE INDEX uq_lode_draw_open_stream_md5 ON game.lode_draw (game_id, stream) WHERE status = 1 AND game_id = 2303;

-- The live draws with the scheduled ones among them: the 2303 driver's turn and the reconciler's live checks read status IN (0, 1, 2),
-- which does not imply V130's ix_lode_draw_live (1, 2). Without this index they read every ended draw (LoDeMd5PlanTests: the driver
-- 100 013 rows, the escrow and schedule checks 430 013 by a sequential scan, against the fourteen live).
CREATE INDEX ix_lode_draw_live_md5 ON game.lode_draw (game_id, id) WHERE status IN (0, 1, 2);

-- V130's assertion, and: a scheduled draw (2303) is opened (0 → 1) — its sheet and commitment written with the opening — or voided
-- (0 → 4); the commitment, like the sheet, is written once and never changes. Assert-only: it decides nothing, it refuses.
CREATE OR REPLACE FUNCTION game.lode_draw_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 0 AND NEW.status IN (1, 4))
         OR (OLD.status = 1 AND NEW.status IN (2, 4))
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

    IF OLD.sheet IS NOT NULL
       AND (NEW.sheet, NEW.sheet_from, NEW.drawn_at, NEW.commit_key, NEW.md5)
           IS DISTINCT FROM (OLD.sheet, OLD.sheet_from, OLD.drawn_at, OLD.commit_key, OLD.md5) THEN
        RAISE EXCEPTION 'lode draw % keeps the sheet it was drawn with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status NOT IN (0, 1) AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'lode draw % keeps the time it was closed at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status = 1 AND NEW.status = 2 AND clock_timestamp() < OLD.closes_at THEN
        RAISE EXCEPTION 'lode draw % closes at %, not before', OLD.id, OLD.closes_at
            USING ERRCODE = 'GAM05';
    END IF;

    IF OLD.status = 0 AND NEW.status = 1 AND clock_timestamp() < OLD.opens_at THEN
        RAISE EXCEPTION 'lode draw % opens at %, not before: its sheet is drawn at its opening', OLD.id, OLD.opens_at
            USING ERRCODE = 'GAM05';
    END IF;

    -- Never opened at or past its close: from then on, it is the scheduled draw a driver voids and refunds.
    IF OLD.status = 0 AND NEW.status = 1 AND clock_timestamp() >= OLD.closes_at THEN
        RAISE EXCEPTION 'lode draw % closed at %: a scheduled draw is not opened past its close', OLD.id, OLD.closes_at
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

-- ---------------------------------------------------------------------------------------------------------------------
-- Tickets
-- ---------------------------------------------------------------------------------------------------------------------

-- V130's assertion, and: a scheduled draw of 2303 takes tickets as an open one does (a Nuôi số ticket for a draw ahead) — before its
-- close on the database's clock, read FOR SHARE: its opening (FOR UPDATE) waits for a sale in flight, or the sale for the opening.
CREATE OR REPLACE FUNCTION game.lode_ticket_assert_insert() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT d.id, d.game_id, d.status, d.closes_at
          FROM game.lode_draw AS d
         WHERE d.id = ANY (ARRAY(SELECT DISTINCT w.draw_id FROM written AS w))
           FOR SHARE
    LOOP
        IF NOT (seen.status = 1 OR (seen.status = 0 AND seen.game_id = 2303)) OR clock_timestamp() >= seen.closes_at THEN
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

-- ---------------------------------------------------------------------------------------------------------------------
-- The catalog
-- ---------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.lode_category DROP CONSTRAINT ck_lode_category_game;
ALTER TABLE game.lode_category
    ADD CONSTRAINT ck_lode_category_game CHECK (
        game_id IN (302, 303, 2303) AND region IN (1, 2, 3) AND (game_id = 302 OR region = 1)) NOT VALID;

-- Siêu Tốc MD5 (2303): northern sheets; the client asks a ticket by these ids — betTypeId 1–13 and its group's categoryId 1–6, constants
-- of its own (SC:32-56: 1 Đánh Lô, 2 Lô Xiên, 3 Đầu Đuôi, 4 Đánh Đề, 5 Ba Càng, 6 Lô Trượt) — so a row's id is its betTypeId and its
-- type_ord its categoryId. The prices and guides are Lô Đề Nhanh's (V130; Games.LoDe.Paytable.Approved), {{ODDS}} the rate.
INSERT INTO game.lode_category (game_id, region, id, type, type_ord, group_name, code, name, ord, bet_kind, pay_count, rate_bp, guide) VALUES
    (2303, 1, 1, 'loto', 1, 'Đánh Lô', 'loto_2so', 'Lô 2 Số', 1, 1, 27, 980000,
     'Đánh 2 chữ số cuối của 27 giải. Mỗi lần số về ăn gấp {{ODDS}} lần tiền một con. Ví dụ: đánh lô 79, một con 1K, thanh toán 27K; bảng giải có hai số tận cùng 79 thì thắng 2 x 1K x {{ODDS}}.'),
    (2303, 1, 2, 'loto', 1, 'Đánh Lô', 'loto_3so', 'Lô 3 Số', 2, 2, 23, 9500000,
     'Đánh 3 chữ số cuối của 23 giải có từ 3 chữ số trở lên. Mỗi lần số về ăn gấp {{ODDS}} lần tiền một con. Ví dụ: đánh lô 3 số 179, một con 1K, thanh toán 23K.'),
    (2303, 1, 3, 'loxien', 2, 'Lô Xiên', 'loxien_2so', 'Xiên 2', 1, 3, 1, 170000,
     'Chọn 2 số, cả 2 số phải có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Ví dụ: xiên 12 - 34 cược 1K, cả 12 và 34 cùng về thì thắng 1K x {{ODDS}}.'),
    (2303, 1, 4, 'loxien', 2, 'Lô Xiên', 'loxien_3so', 'Xiên 3', 2, 4, 1, 750000,
     'Chọn 3 số, cả 3 số phải có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Thiếu một số là vé thua.'),
    (2303, 1, 5, 'loxien', 2, 'Lô Xiên', 'loxien_4so', 'Xiên 4', 3, 5, 1, 3500000,
     'Chọn 4 số, cả 4 số phải có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Thiếu một số là vé thua.'),
    (2303, 1, 6, 'dauduoi', 3, 'Đầu Đuôi', 'dauduoi_dau', 'Đầu', 1, 9, 1, 98000,
     'Đánh chữ số hàng chục của 2 số cuối giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 12345 có đầu là 4.'),
    (2303, 1, 7, 'dauduoi', 3, 'Đầu Đuôi', 'dauduoi_duoi', 'Đuôi', 2, 10, 1, 98000,
     'Đánh chữ số cuối cùng của giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 12345 có đuôi là 5.'),
    (2303, 1, 8, 'de', 4, 'Đánh Đề', 'de_dau', 'Đề Đầu', 1, 12, 1, 980000,
     'Đánh 2 chữ số cuối của giải Nhất. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Nhất 54321 thì đề đầu là 21.'),
    (2303, 1, 9, 'de', 4, 'Đánh Đề', 'de_dacbiet', 'Đề Đặc Biệt', 2, 11, 1, 980000,
     'Đánh 2 chữ số cuối của giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 12345 thì đề là 45.'),
    (2303, 1, 10, '3cang', 5, 'Ba Càng', '3cang', 'Ba Càng', 1, 14, 1, 9500000,
     'Đánh 3 chữ số cuối của giải Đặc Biệt. Trúng ăn gấp {{ODDS}} lần tiền một con. Ví dụ: giải Đặc Biệt 12345 thì 3 càng là 345.'),
    (2303, 1, 11, 'lotruot', 6, 'Lô Trượt', 'lotruot4', 'Trượt Xiên 4', 1, 6, 1, 29000,
     'Chọn 4 số, không số nào được có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Chỉ cần một số về là vé thua.'),
    (2303, 1, 12, 'lotruot', 6, 'Lô Trượt', 'lotruot8', 'Trượt Xiên 8', 2, 7, 1, 90000,
     'Chọn 8 số, không số nào được có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Chỉ cần một số về là vé thua.'),
    (2303, 1, 13, 'lotruot', 6, 'Lô Trượt', 'lotruot10', 'Trượt Xiên 10', 3, 8, 1, 160000,
     'Chọn 10 số, không số nào được có trong 2 chữ số cuối của 27 giải. Thắng gấp {{ODDS}} lần tiền cược, mỗi vé tính một lần. Chỉ cần một số về là vé thua.');

-- ---------------------------------------------------------------------------------------------------------------------
-- 2303's set result: for the stream's next draw to open.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.lode_md5_result_set (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id     smallint    NOT NULL,
    stream      text        NOT NULL,
    -- The special prize set; numbers, when given, the whole sheet (the North's 27, the special first), else the rest is drawn.
    special     text        NOT NULL,
    numbers     text[],
    -- 1 pending, 2 applied (laid on a draw at its opening), 3 cancelled.
    status      smallint    NOT NULL DEFAULT 1,
    created_by  text        NOT NULL,
    note        text,
    created_at  timestamptz NOT NULL DEFAULT now(),
    applied_at  timestamptz,
    -- The draw it was laid on, by its key: no foreign key — P7b's compaction deletes a draw and leaves what the admin did.
    draw_key    text,
    reason      text,
    CONSTRAINT ck_lmrs_game CHECK (game_id = 2303),
    CONSTRAINT ck_lmrs_stream CHECK (stream ~ '^[a-z0-9]{1,16}$'),
    CONSTRAINT ck_lmrs_special CHECK (special ~ '^[0-9]{5}$'),
    CONSTRAINT ck_lmrs_numbers CHECK (numbers IS NULL OR (cardinality(numbers) = 27 AND numbers[1] = special)),
    CONSTRAINT ck_lmrs_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_lmrs_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_lmrs_note CHECK (note IS NULL OR length(note) <= 500),
    CONSTRAINT ck_lmrs_applied CHECK ((status = 2) = (applied_at IS NOT NULL) AND (status = 2) = (draw_key IS NOT NULL)),
    CONSTRAINT ck_lmrs_reason CHECK (reason IS NULL OR (status = 3 AND length(reason) <= 500))
);

CREATE UNIQUE INDEX uq_lode_md5_result_set_pending ON game.lode_md5_result_set (game_id, stream) WHERE status = 1;

-- Assert only (CLAUDE.md section 3.3): pending goes to applied or cancelled, nothing else, ever; what was set never changes.
CREATE FUNCTION game.lode_md5_result_set_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.status <> 1 OR NEW.status NOT IN (2, 3) THEN
        RAISE EXCEPTION 'lode md5 result set % goes from % to %: only a pending one is applied or cancelled, and a finished one never changes', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.stream, NEW.special, NEW.numbers, NEW.created_by, NEW.note, NEW.created_at)
       IS DISTINCT FROM (OLD.game_id, OLD.stream, OLD.special, OLD.numbers, OLD.created_by, OLD.note, OLD.created_at) THEN
        RAISE EXCEPTION 'lode md5 result set % keeps what was set', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_lode_md5_result_set_assert_transition
    BEFORE UPDATE ON game.lode_md5_result_set
    FOR EACH ROW EXECUTE FUNCTION game.lode_md5_result_set_assert_transition();

-- The host applies a pending one at an opening; the admin page reads and cancels (a clear). Nobody inserts but the set function,
-- nobody deletes.
GRANT SELECT ON game.lode_md5_result_set TO platform_app;
GRANT UPDATE (status, applied_at, draw_key, reason) ON game.lode_md5_result_set TO platform_app;
GRANT SELECT ON game.lode_md5_result_set TO backoffice_app;
GRANT UPDATE (status, reason) ON game.lode_md5_result_set TO backoffice_app;
GRANT SELECT ON game.lode_md5_result_set TO admin_board_reader;

-- The one writer: a stream's set, replacing its pending one, for the next draw the stream opens. Every number of a whole sheet has
-- the digits of its prize (the North's: 10 of five, 10 of four, 3 of three, 4 of two) — a sheet an opening could not lay is never
-- stored. A stream's sets run one after the other ('LDM5' and the stream): the second replaces the first instead of meeting its row
-- in the unique index. An opening that began before the set committed does not see it: the set waits for the opening after.
CREATE FUNCTION game.admin_set_lode_md5_result(p_stream text, p_special text, p_numbers text[], p_by text, p_note text) RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    digits   constant int[] := ARRAY[5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 3, 3, 3, 2, 2, 2, 2];
    v_set_id bigint;
BEGIN
    IF p_stream IS NULL OR p_stream !~ '^[a-z0-9]{1,16}$' THEN
        RETURN jsonb_build_object('refused', 'stream');
    END IF;

    IF p_special IS NULL OR p_special !~ '^[0-9]{5}$' THEN
        RETURN jsonb_build_object('refused', 'special');
    END IF;

    IF p_numbers IS NOT NULL THEN
        IF cardinality(p_numbers) <> 27 OR p_numbers[1] IS DISTINCT FROM p_special THEN
            RETURN jsonb_build_object('refused', 'numbers');
        END IF;

        FOR i IN 1 .. 27 LOOP
            IF p_numbers[i] IS NULL OR p_numbers[i] !~ ('^[0-9]{' || digits[i] || '}$') THEN
                RETURN jsonb_build_object('refused', 'numbers');
            END IF;
        END LOOP;
    END IF;

    PERFORM pg_advisory_xact_lock(1279544629, hashtext(p_stream));

    UPDATE game.lode_md5_result_set SET status = 3, reason = 'Thay bằng lệnh mới.'
     WHERE game_id = 2303 AND stream = p_stream AND status = 1;

    INSERT INTO game.lode_md5_result_set (game_id, stream, special, numbers, created_by, note)
         VALUES (2303, p_stream, p_special, p_numbers, p_by, p_note)
      RETURNING id INTO v_set_id;

    RETURN jsonb_build_object('id', v_set_id);
END
$$;

REVOKE ALL ON FUNCTION game.admin_set_lode_md5_result(text, text, text[], text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_lode_md5_result(text, text, text[], text, text) TO backoffice_app;

GRANT SELECT (id, game_id, stream, status) ON game.lode_md5_result_set TO result_setter;
GRANT INSERT (game_id, stream, special, numbers, created_by, note) ON game.lode_md5_result_set TO result_setter;
GRANT UPDATE (status, reason) ON game.lode_md5_result_set TO result_setter;
ALTER FUNCTION game.admin_set_lode_md5_result(text, text, text[], text, text) OWNER TO result_setter;

-- ---------------------------------------------------------------------------------------------------------------------
-- The lease row and the switch, CLOSED: an operator opens it (game-switch 2303 open).
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (2303);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2303, false, now(), 'migration V680', 'Lo De Sieu Toc MD5, for the gen-B portals, is brought in closed: it opens with game-switch 2303 open');

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role
-- ---------------------------------------------------------------------------------------------------------------------

-- A 2303 draw is inserted scheduled (status 0, nothing drawn) or open with its sheet and commitment; a scheduled one is opened by an
-- UPDATE that writes them. Nothing else of a draw becomes writable: a 302 or 303 draw inserted with a status or a sheet of its own is
-- refused by its CHECKs (ck_lode_draw_status, ck_lode_draw_sheet_when, ck_lode_draw_commitment), and a status past 1 needs a time no
-- INSERT may write (ck_lode_draw_closed, ck_lode_draw_settled, ck_lode_draw_voided).
GRANT INSERT (status, sheet, sheet_from, drawn_at, commit_key, md5) ON game.lode_draw TO platform_app;
GRANT UPDATE (commit_key, md5) ON game.lode_draw TO platform_app;

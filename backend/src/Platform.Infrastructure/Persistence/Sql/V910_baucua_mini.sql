-- Bầu Cua Mini (gid 4012, the generation-B clients' ktmn_5998): the third version of the BauCua family, after the classic 12,
-- Lộc Thú 16, 2012 FourReels and 3012 Bonus (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md). It reuses the family's tables — rounds,
-- positions, gate totals, bets — and the family's escrow kind (AccountKind.BauCuaRoundEscrow 23) and reference
-- (LedgerReferenceKind.BauCuaRound 7): they carry game_id (CLAUDE.md §2), so a version adds no table and no account kind.
--
-- What this migration adds:
--   * game.baucua_round.jp_ticket — the round's six-digit lucky number, drawn at the open by the cryptographic source and
--     never changed. Only this version draws one (every other version keeps NULL): the client's "kết quả gần đây" popup
--     draws it for EVERY round (StaticPopupController5998.js:65, formatJackpotNo), so it is part of the round's result and
--     is kept with the dice. The transition trigger gets it in the list of what never changes.
--   * the game's lease row and its switch, CLOSED (the lead opens it after the deploy: game-switch 4012 open);
--   * its jackpot pool (docs/THIET-KE-HU.md model A, version 2): one pool, shown to the client under the key
--     5998-JP-DAILOC. 50,000,000 seed, 650 ten-thousandths of a round's stakes, no cap — the family's numbers (2012's
--     V980/V640). 🔴 It never pops by itself: only an operator's ask pops it (THIET-KE-HU §2, the owner 2026-12-26), and a
--     pop is shared by TOTAL stake in the round, so the ask stands on one gate, 0, as Aviator's does. "Đại Cát" is no pool:
--     no client surface shows a second number (the lead, 2026-12-27).
--
-- Money never moves here. The CHECK is added NOT VALID and validated by V911 in its own transaction: the scan does not
-- stop the hosts (V641 did the same for V640's reels).

-- ---------------------------------------------------------------------------------------------------
-- The round's lucky number
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.baucua_round
    ADD COLUMN jp_ticket integer;

-- Six digits, as the client pads them (RNGBaseUtil.formatJackpotNo, width 6).
ALTER TABLE game.baucua_round
    ADD CONSTRAINT ck_baucua_round_jp_ticket CHECK (jp_ticket IS NULL OR jp_ticket BETWEEN 0 AND 999999)
    NOT VALID;

-- Every UPDATE of a round is one of the four transitions; the number, the stake, the schedule and now the lucky number never
-- change, and the result changes only at the close. V640's checks, with jp_ticket added to the first list. Assert-only: it
-- decides nothing, it refuses (CLAUDE.md §8).
CREATE OR REPLACE FUNCTION game.baucua_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'baucua round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    -- The game, number, min stake, schedule and lucky number never change, in any transition.
    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.reveals_at, NEW.settles_at,
        NEW.ends_at, NEW.jp_ticket)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.reveals_at, OLD.settles_at,
        OLD.ends_at, OLD.jp_ticket) THEN
        RAISE EXCEPTION 'baucua round % keeps the number, schedule and lucky number it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The result (three dice, Lộc Thú's two reels, 2012's four cells) may change ONLY at the close (status 1 -> 2) — where the
    -- cryptographic roll, a jackpot pop, and the admin's intervention are all finalised before the client is shown anything. It
    -- is immutable once the round is closed.
    IF (NEW.die1, NEW.die2, NEW.die3, NEW.reel1, NEW.reel2, NEW.reel3, NEW.reel4)
       IS DISTINCT FROM
       (OLD.die1, OLD.die2, OLD.die3, OLD.reel1, OLD.reel2, OLD.reel3, OLD.reel4)
       AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'baucua round % keeps its result once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'baucua round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

-- ---------------------------------------------------------------------------------------------------
-- The game's lease row, its switch CLOSED, and its jackpot pool
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (4012);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (4012, false, now(), 'migration V910', 'Bau Cua Mini (ktmn_5998) is brought in closed: it opens with game-switch 4012 open');

-- One pool, the family's numbers: 50,000,000 seed, 650 ten-thousandths of a round's stakes, no cap.
INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at)
VALUES (4012, 50000000, 50000000, 650, NULL, now());

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: the lucky number is written at the open and never again.
-- ---------------------------------------------------------------------------------------------------

GRANT INSERT (jp_ticket) ON game.baucua_round TO platform_app;

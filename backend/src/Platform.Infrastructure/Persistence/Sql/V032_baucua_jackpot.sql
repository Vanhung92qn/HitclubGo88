-- Bầu Cua's jackpot (docs/THIET-KE-HU.md, "Bầu Cua theo Mô hình A" — the owner, 2026-10-18: "không thiết kế tự nổ, chỉ
-- được nổ qua admin khi admin set, bám tài liệu") on the core of V031. On main since 2026-10-22 by the owner's order, its
-- number V032 kept. LAB ONLY (THIET-KE-HU §8).
--
--   * The two pools, with the owner's numbers: Lộc Thú (16) 40,000,000 to start and after every pop, 650 ten-thousandths
--     of a round's stakes (players' and virtual table's) added, up to 200,000,000; the classic (12) 5,000,000, 650, up to
--     50,000,000.
--   * Lộc Thú's two reels (the slot machine "minislot"): drawn at the open with the dice by the cryptographic generator and
--     kept on the round's row as the dice are — they were only decoration before, two animals hashed from the round's
--     number. NULL for the classic's rounds and for every round before this migration.
--   * The one exception to "a round keeps the result it was opened with" (V021's GAM02): a round CLOSING (1 -> 2) with no
--     position at all — no wallet bet in it, not a coin of anybody's — whose popped jackpot ask of this very round (the
--     operator's, decided in the same transaction) recorded exactly the result now laid: the asked gate's animal on all
--     three dice, and on both reels for Lộc Thú. Nothing else may change a result, ever.
--
-- Live: two rows in game.jackpot_pool (new rows); two NULL columns on game.baucua_round (metadata only) and their CHECK
-- added NOT VALID then validated (the validation reads the table without stopping its writers); the trigger's function
-- replaced (CREATE OR REPLACE keeps the trigger, its owner and grants); grants. Each lock is waited for no longer than the
-- migrator's lock timeout, and given way to like every other.

INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at) VALUES
    (16, 40000000, 40000000, 650, 200000000, now()),
    (12, 5000000, 5000000, 650, 50000000, now());

ALTER TABLE game.baucua_round
    ADD COLUMN reel1 smallint,
    ADD COLUMN reel2 smallint;

ALTER TABLE game.baucua_round
    ADD CONSTRAINT ck_baucua_round_reels CHECK ((reel1 IS NULL) = (reel2 IS NULL) AND (reel1 IS NULL OR (reel1 BETWEEN 0 AND 5 AND reel2 BETWEEN 0 AND 5)))
    NOT VALID;

ALTER TABLE game.baucua_round VALIDATE CONSTRAINT ck_baucua_round_reels;

-- Every UPDATE of a round is one of the four transitions, and nothing it was opened with changes - its result drawn at the
-- open included - but for the jackpot's one exception (above). Assert-only: it decides nothing, it refuses (CLAUDE.md
-- section 8). V021's checks, unchanged, with the result's taken apart from the schedule's.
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

    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.reveals_at, NEW.settles_at,
        NEW.ends_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.reveals_at, OLD.settles_at,
        OLD.ends_at) THEN
        RAISE EXCEPTION 'baucua round % keeps the result and the schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.die1, NEW.die2, NEW.die3, NEW.reel1, NEW.reel2) IS DISTINCT FROM (OLD.die1, OLD.die2, OLD.die3, OLD.reel1, OLD.reel2)
       AND NOT (OLD.status = 1 AND NEW.status = 2
                AND NEW.die1 = NEW.die2 AND NEW.die2 = NEW.die3
                AND (OLD.reel1 IS NULL) = (NEW.reel1 IS NULL)
                AND (NEW.reel1 IS NULL OR (NEW.reel1 = NEW.die1 AND NEW.reel2 = NEW.die1))
                AND NOT EXISTS (SELECT 1 FROM game.baucua_round_player AS p WHERE p.round_id = OLD.id)
                AND EXISTS (SELECT 1
                              FROM game.jackpot_pop AS j
                             WHERE j.game_id = OLD.game_id AND j.round_id = OLD.id AND j.status = 2 AND j.gate = NEW.die1
                               AND j.results = CASE WHEN NEW.reel1 IS NULL
                                                    THEN ARRAY[NEW.die1, NEW.die2, NEW.die3]
                                                    ELSE ARRAY[NEW.die1, NEW.die2, NEW.die3, NEW.reel1, NEW.reel2] END)) THEN
        RAISE EXCEPTION 'baucua round % keeps the result and the schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'baucua round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

-- The runtime role draws the reels at the open, and lays a popped ask's result at the close (the trigger above decides).
GRANT INSERT (reel1, reel2) ON game.baucua_round TO platform_app;
GRANT UPDATE (die1, die2, die3, reel1, reel2) ON game.baucua_round TO platform_app;

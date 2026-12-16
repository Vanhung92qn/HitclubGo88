-- Bầu Cua 2012, FourReels — the Hitclub and Go88 Bầu Cua (docs/cong/go88/HOP-DONG-BAU-CUA.md §1, §9, §19 H2; game-dot3 lane #3, the
-- lead's numbers V640–V649 and the stamps 2026122003xxxx). A version of the family on its tables (V021): one house room on the
-- generation-B clients' card socket, named 14 by them; the classic version's rules, money and schedule, but its jackpot pops when FOUR
-- mini-slot cells show one animal — the dice play no part — and it is shared with the real players on the gate (docs/THIET-KE-HU.md
-- model A version 2, the lead's L-B3). 2000 + 12, as docs/cong/README.md §5 lays down.
--
-- On EVERY database: nothing writes a 2012 row until a host registers the version, and its switch comes in CLOSED.
--
--   1. 2012's lease row and its switch, CLOSED: an operator opens it (game-switch 2012 open), and not before the owner says so.
--   2. Its jackpot pool: the classic's numbers (the lead, L-B3) — 5,000,000 to start and after every pop, 650 ten-thousandths of a
--      round's stakes, no cap. The pool runs only with its configuration switch on (Jackpot:Games:2012:Enabled), off by default.
--   3. Two more reel columns on game.baucua_round, reel3 and reel4: a 2012 round keeps its four cells in reel1…reel4, as Lộc Thú's
--      two are in reel1 and reel2 (V032). NULL for every round of 12 and 16.
--   4. Two CHECKs, NOT VALID (V641 validates them): the cells pair as the reels do — reel3 and reel4 together, never without reel1, each
--      0…5 (ck_baucua_round_reels of V032 stays as it is beside it) —, and a 2012 round has its four cells, never four alike while it
--      takes bets: only a pop lays four alike, at the close (1 → 2). "Four alike ⇒ it popped" cannot be written on the row (the pop is
--      in game.jackpot_pop, and since V046 the close may change a result freely): the rule and its tests hold it (§9.2).
--   5. The round's trigger (V046's, unchanged but for this): reel3 and reel4 are part of the result — changed at the close (1 → 2)
--      only, never once the round is closed.
--   6. The runtime role draws the cells at the open and lays a pop's at the close: INSERT and UPDATE of reel3, reel4.
--   7. The admin board of Bầu Cua (V048) shows a closed round's reels and those of its recent results: all four for 2012, Lộc Thú's
--      two. Replaced: its owner (admin_board_reader, V140) and its grant stay; it reads whole rows of game.baucua_round already.
--
-- Live: no row is updated, so no trigger runs; the two columns are metadata only; each CHECK is added NOT VALID, which reads no row
-- (the lock is held for a moment, not for a scan of game.baucua_round, a table every round of 12 and 16 since they opened is in);
-- the trigger's function and the board's are replaced (CREATE OR REPLACE keeps their triggers, owners and grants). The migrator waits
-- for each lock no longer than its lock timeout before it gives way and tries again (LiveMigration). Backward compatible with the
-- colour still serving while this applies: its rounds are 12's and 16's, which every CHECK admits as before, and its statements name
-- no new column.

-- ---------------------------------------------------------------------------------------------------
-- 1. 2012's lease row and its switch, CLOSED.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (2012);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2012, false, now(), 'migration V640', 'Bầu Cua FourReels (Hitclub, Go88) is brought in closed: it opens with game-switch 2012 open');

-- ---------------------------------------------------------------------------------------------------
-- 2. Its jackpot pool.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at)
VALUES (2012, 5000000, 5000000, 650, NULL, now());

-- ---------------------------------------------------------------------------------------------------
-- 3, 4. The four cells, and their CHECKs.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.baucua_round
    ADD COLUMN reel3 smallint,
    ADD COLUMN reel4 smallint;

ALTER TABLE game.baucua_round
    ADD CONSTRAINT ck_baucua_round_more_reels
    CHECK ((reel3 IS NULL) = (reel4 IS NULL)
           AND (reel3 IS NULL OR (reel1 IS NOT NULL AND reel3 BETWEEN 0 AND 5 AND reel4 BETWEEN 0 AND 5)))
    NOT VALID;

ALTER TABLE game.baucua_round
    ADD CONSTRAINT ck_baucua_round_four_reels
    CHECK (game_id <> 2012
           OR (reel4 IS NOT NULL
               AND (status <> 1 OR NOT (reel1 = reel2 AND reel2 = reel3 AND reel3 = reel4))))
    NOT VALID;

-- ---------------------------------------------------------------------------------------------------
-- 5. The round's trigger: the four cells are part of the result.
-- ---------------------------------------------------------------------------------------------------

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

    -- The game, number, min stake and schedule never change, in any transition.
    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.reveals_at, NEW.settles_at,
        NEW.ends_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.reveals_at, OLD.settles_at,
        OLD.ends_at) THEN
        RAISE EXCEPTION 'baucua round % keeps the number and schedule it was opened with', OLD.id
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
-- 6. The runtime role draws the cells at the open, and lays a pop's at the close (the trigger above decides when).
-- ---------------------------------------------------------------------------------------------------

GRANT INSERT (reel3, reel4) ON game.baucua_round TO platform_app;
GRANT UPDATE (reel3, reel4) ON game.baucua_round TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- 7. The admin board: V048's, with the reels of a closed round and of its recent results.
-- ---------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.baucua_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.gn, r.status, r.opens_at, r.betting_at, r.closes_at, r.reveals_at, r.settles_at, r.die1, r.die2, r.die3,
               r.reel1, r.reel2, r.reel3, r.reel4
          FROM game.baucua_round AS r
         WHERE r.game_id = p_game_id AND r.status IN (1, 2, 5)
         ORDER BY r.gn DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT l.gn,
                       l.status,
                       l.opens_at   AS "opensAt",
                       l.betting_at AS "bettingAt",
                       l.closes_at  AS "closesAt",
                       l.reveals_at AS "revealsAt",
                       l.settles_at AS "settlesAt",
                       CASE WHEN l.status = 2 THEN l.die1 END AS die1,
                       CASE WHEN l.status = 2 THEN l.die2 END AS die2,
                       CASE WHEN l.status = 2 THEN l.die3 END AS die3,
                       CASE WHEN l.status = 2 AND l.reel1 IS NOT NULL
                            THEN array_remove(ARRAY[l.reel1, l.reel2, l.reel3, l.reel4], NULL) END AS reels
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gate', g.gate, 'stake', g.stake) ORDER BY g.gate)
              FROM game.baucua_round_gate AS g JOIN live AS l ON l.id = g.round_id
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gn', h.gn, 'die1', h.die1, 'die2', h.die2, 'die3', h.die3, 'reels', h.reels) ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.die1, r.die2, r.die3,
                       CASE WHEN r.reel1 IS NOT NULL THEN array_remove(ARRAY[r.reel1, r.reel2, r.reel3, r.reel4], NULL) END AS reels
                  FROM game.baucua_round AS r
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.gn DESC
                 LIMIT 20
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.die1, o.die2, o.die3, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.baucua_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        'jackpot', (
            SELECT to_jsonb(z) FROM (
                SELECT pl.amount AS pot, pl.seed, pl.cap
                  FROM game.jackpot_pool AS pl
                 WHERE pl.game_id = p_game_id
            ) AS z
        )
    );
$$;

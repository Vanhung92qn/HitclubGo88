-- Sicbo Super, canonical id 3407 (3000 + 407, docs/cong/README.md §5): the generation-B clients' second Sicbo, bundle ktek_rng_3932,
-- scene R3932 on the cc30 socket of Hitclub and Go88 (docs/cong/go88/THIET-KE-SICBO-SUPER.md; ticket 37 of đợt 4; range V1005-V1014,
-- EF 2026122821xxxx).
--
-- Like Dragon (V1005) it brings no account kind, no reference kind and no round table of its own: the 52 gates, what each pays and how
-- a round settles are the family's (Games.Sicbo), every row of a round is already keyed by game_id, and the four places that count a
-- game's rounds already read Sicbo by game_id. What it DOES bring is one thing Dragon has not: "Tụ Phú Quý".
--
-- 🔴 Tụ Phú Quý (docs/cong/go88/THIET-KE-SICBO-SUPER.md §4, the former operator's own rules page content_bonus.png): when BETTING
-- CLOSES, each gate has its own chance of having its rate replaced by a higher one for that round. It is not the toad of 407
-- (game.sicbo_round.bonus_gate / bonus_multiplier): the toad is drawn with the dice at the open and lands on one winning gate, this is
-- drawn at the close, before anybody knows the result, and lands on any number of gates. So it needs rows, not a pair of columns.
--
-- game.sicbo_round_rich_gate holds them. A NEW TABLE rather than new columns on game.sicbo_round, which the lead asked for, because:
--   * it needs no backfill at all, which was the point of asking for nullable columns (V554's lesson, 2026-12-08: a backfill UPDATE on
--     a populated table fired a BEFORE UPDATE transition assert and killed the migrator);
--   * a round may raise up to 42 gates, so a pair of columns cannot hold it;
--   * every invariant the rules enforce in C# is then enforced here too, by CHECK and by key, not by convention (CLAUDE.md §3): a gate
--     once per round, a raise always above the gate's own rate, a "×2" badge that is exactly twice and a "×3" that is exactly three
--     times, and never a raise on "Cược một mặt" (gates 33-38), whose return is a ladder of three that one raised rate cannot say.
-- Rounds of 407 and 2407 simply have no rows here.
--
-- Live-safe: one new table, two inserted rows, no lock any running round waits on.

-- ---------------------------------------------------------------------------------------------------
-- The gates Tụ Phú Quý raised, written in the transaction that closes the round and never touched again.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.sicbo_round_rich_gate (
    round_id       bigint   NOT NULL REFERENCES game.sicbo_round (id),
    gate           smallint NOT NULL,
    -- The gate's own rate, so a frame and a settlement read the round's numbers and never the paytable of the day.
    normal_payout  smallint NOT NULL,
    -- The raised rate: what the client prints and what the bet gets back per coin.
    payout         smallint NOT NULL,
    -- The client's bonusType: 1 no badge, 2 "×2", 3 "×3" (GameDefine3932.js:236-240).
    badge          smallint NOT NULL,
    PRIMARY KEY (round_id, gate),
    CONSTRAINT ck_sicbo_round_rich_gate_gate CHECK (gate BETWEEN 1 AND 52),
    CONSTRAINT ck_sicbo_round_rich_gate_not_single_face CHECK (gate NOT BETWEEN 33 AND 38),
    CONSTRAINT ck_sicbo_round_rich_gate_normal CHECK (normal_payout BETWEEN 1 AND 181),
    CONSTRAINT ck_sicbo_round_rich_gate_badge CHECK (badge IN (1, 2, 3)),
    CONSTRAINT ck_sicbo_round_rich_gate_payout CHECK (
        payout > normal_payout
        AND (badge <> 2 OR payout = 2 * normal_payout)
        AND (badge <> 3 OR payout = 3 * normal_payout))
);

-- Written ONLY in the transaction that closes the round: the close moves the round to 2 first, so by the time this fires the round it
-- names is closed. The round is read FOR SHARE, the lock a bet batch takes on it, so a statement that slips in beside a close waits for
-- it and is then judged against the status the close left.
CREATE FUNCTION game.sicbo_assert_rich_gates_written_at_close() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.sicbo_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 2 THEN
            RAISE EXCEPTION 'sicbo round % is not being closed (status %): its rich gates are drawn once, at the close',
                            seen.id, seen.status
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_sicbo_round_rich_gate_assert_insert_at_close
    AFTER INSERT ON game.sicbo_round_rich_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.sicbo_assert_rich_gates_written_at_close();

-- And never rewritten or deleted: a round that is cut off mid-way comes back to the gates it drew. The runtime role has no UPDATE or
-- DELETE grant either; this is the second lock on the same door.
CREATE FUNCTION game.sicbo_rich_gate_never_changes() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    RAISE EXCEPTION 'a sicbo rich gate is written once, at the close: game.sicbo_round_rich_gate takes no %', lower(TG_OP)
        USING ERRCODE = 'GAM03';
END
$$;

CREATE TRIGGER trg_sicbo_round_rich_gate_never_changes
    BEFORE UPDATE OR DELETE ON game.sicbo_round_rich_gate
    FOR EACH ROW EXECUTE FUNCTION game.sicbo_rich_gate_never_changes();

-- ---------------------------------------------------------------------------------------------------
-- The game itself: its lease row and its switch, CLOSED. An operator opens it (game-switch 3407 open).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (3407);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (3407, false, now(), 'migration V1009', 'Sicbo Super (gen-B 3932) is brought in closed: it opens with game-switch 3407 open');

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.sicbo_round_rich_gate TO platform_app;
GRANT INSERT (round_id, gate, normal_payout, payout, badge) ON game.sicbo_round_rich_gate TO platform_app;

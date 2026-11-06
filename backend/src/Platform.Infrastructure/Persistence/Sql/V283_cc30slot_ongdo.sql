-- Ông Đồ (418), the second version of the cc30 slot family (docs/THIET-KE-SLOT-CC30.md §16, OD1-OD9 approved 2026-11-07). V283: the
-- lane's own number; its stamp (20261107140000) sorts after every stamp of main when it was merged (20261107102000, Poker AOF's), clear
-- of the ranges the lanes of 2026-11-07 hold (11xxxx to 13xxxx). First stamped 20261106180000, after main's newest when written.
--
-- The family's tables carry it as they are (V280): a session is a paid spin and the free spins it opens. New here:
--   * its 16 jackpots (Hũ Lộc MAJOR, Hũ Tài GRAND of each of its eight bets) and its switch CLOSED, served by each player's session;
--   * what a player carries of a version from one session to the next, by bet level: Ông Đồ's ribbon of seven cells, which only
--     that level's spins slide. Written by the runtime role in the step's own database transaction (Cc30SlotSessionStore), never
--     money, never taken by the compaction. An operator's order keeps nothing in it: one that sent a gold in waits in
--     game.cc30_slot_force, as any order, for the spin that takes it (OD6);
--   * a session of extra level 0: Ông Đồ's one extra level is keyed 0 (EXTRA_BETS {0: 1}, Config9932.ts:38-41);
--   * OD9 (the lead's L3 of Na Tra's review, docs/NHAT-KY.md 2026-11-06): an operator's order leaves waiting once - applied or
--     cancelled - and what it orders never changes as it does; applied or cancelled, it never changes again. Until now only the
--     code held it (a conditional update and its row count, M12); this makes it the database's, whoever writes.
--
-- What must hold whatever the code does:
--   * one carry per player, game and bet level, a JSON object                                        (primary key, CHECK)
--   * an order moves waiting -> applied or waiting -> cancelled, once, its content fixed as it moves  (assert-only trigger)
--
-- Live: a new table (its foreign key to identity.player locks that table for the time of the statement, as V280's), rows of four
-- reference tables, a CHECK widened on game.cc30_slot_session (validated over the few rows Na Tra has written), a trigger on
-- game.cc30_slot_force; no lock a running session holds past its transaction, which the migrator gives way to.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots (OD7): a seed of 200 bets for Hũ Lộc and 2,000 for Hũ Tài (DEFAULT_TRIAL_JACKPOT, Config9932.ts:44-61), fed 0.5% and
-- 1% of every paid spin (TutorialData9932.json trialJpl: +1,250 and +2,500 a spin of 250,000). A coin is a fiftieth of a bet:
-- 10,000 and 100,000 coins. Games.Slots.OngDo.OngDoGame.Pools says the same; Cc30SlotSchemaTests holds the two together.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 418, level.key, tier.code, tier.seed_coins * level.coin, tier.bp
  FROM (VALUES (1::smallint, 20::bigint), (2::smallint, 100::bigint), (3::smallint, 200::bigint), (4::smallint, 500::bigint),
               (5::smallint, 1000::bigint), (6::smallint, 2000::bigint), (7::smallint, 5000::bigint), (8::smallint, 20000::bigint)) AS level(key, coin)
 CROSS JOIN (VALUES (3::smallint, 10000::bigint, 50), (4::smallint, 100000::bigint, 100)) AS tier(code, seed_coins, bp);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: an operator opens it (game-switch 418 open). No lease: nothing drives a session.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (418, false, now(), 'migration V283', 'Ông Đồ is brought in closed: it opens with game-switch 418 open');

-- Served by each player's own session, as Na Tra (V280): the deploy's game probe has no driver and no round to judge.
INSERT INTO game.session_game (game_id) VALUES (418);

-- ---------------------------------------------------------------------------------------------------
-- A session of extra level 0 (Ông Đồ's one). Every row already holds 1 to 9: the wider CHECK holds them all.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.cc30_slot_session
    DROP CONSTRAINT ck_cc30_slot_session_levels,
    ADD CONSTRAINT ck_cc30_slot_session_levels CHECK (bet_level BETWEEN 1 AND 9 AND extra_level BETWEEN 0 AND 9);

-- ---------------------------------------------------------------------------------------------------
-- What a player carries of a version, by bet level (Games.Slots.Cc30.Cc30SlotCarries): the version's own JSON
-- (Games.Slots.OngDo.OngDoCarry for 418). A level the player never played has no row: the version knows what it starts from.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.cc30_slot_carry (
    player_id  bigint      NOT NULL REFERENCES identity.player (id),
    game_id    smallint    NOT NULL,
    -- The client's bet key (Games.Slots.Cc30.CoinBet.BetLevel).
    bet_level  smallint    NOT NULL,
    -- What the last step of a session of this level left of it: the version reads it back as it wrote it.
    state      jsonb       NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT pk_cc30_slot_carry PRIMARY KEY (player_id, game_id, bet_level),
    CONSTRAINT ck_cc30_slot_carry_bet_level CHECK (bet_level BETWEEN 1 AND 9),
    CONSTRAINT ck_cc30_slot_carry_state CHECK (jsonb_typeof(state) = 'object')
);

-- Written in the step's own transaction, under the locks the step takes already: a paid spin locks the player's main account (two
-- spins of one player never write it at once), a later step moves its session with a conditional update (one open session a player
-- and game). Never deleted: a player's ribbon is theirs for as long as they play.
GRANT SELECT, INSERT (player_id, game_id, bet_level, state, updated_at), UPDATE (state, updated_at) ON game.cc30_slot_carry TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- OD9: an operator's order leaves waiting once, what it orders fixed as it does. While it waits, a new order of the same player and
-- game takes its place (V282's admin_order_cc30_slot_spin, the later of two at once) - its content may change then, nothing else of
-- it. The compaction deletes an applied order with its session (V281): a DELETE is no change of state.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.cc30_slot_force_moves_once() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.game_id IS DISTINCT FROM OLD.game_id OR NEW.player_id IS DISTINCT FROM OLD.player_id THEN
        RAISE EXCEPTION 'cc30 slot order %: whose order it is, and of which game, never changes', OLD.id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_cc30_slot_force_moves_once';
    END IF;

    IF OLD.status <> 1 THEN
        RAISE EXCEPTION 'cc30 slot order %: an order applied or cancelled never changes', OLD.id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_cc30_slot_force_moves_once';
    END IF;

    IF NEW.status <> 1
       AND (NEW.kind, NEW.tier, NEW.created_by, NEW.created_at) IS DISTINCT FROM (OLD.kind, OLD.tier, OLD.created_by, OLD.created_at) THEN
        RAISE EXCEPTION 'cc30 slot order %: what an order orders never changes as it is applied or cancelled', OLD.id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_cc30_slot_force_moves_once';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_cc30_slot_force_moves_once
    BEFORE UPDATE ON game.cc30_slot_force
    FOR EACH ROW EXECUTE FUNCTION game.cc30_slot_force_moves_once();

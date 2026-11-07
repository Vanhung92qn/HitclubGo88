-- Chắn's levers (gid 408, docs/THIET-KE-CHAN.md section 15, step 11; owner approved 2026-11-07, Q17-Q23). The sandbox allows them
-- (docs/TINH-NANG-CHO-PHEP.md): the bias by label, one player's order for its next round (Thiên Ù - win early - never win), the game's
-- auto-lose percent (game.result_control, V044/V045). Every one plays at the dealer's flip, in the flip's own transaction: nobody has seen
-- a card before it, so the deck may be chosen again there; the stock policy chosen with it (fed seats, starved seats) is part of the
-- round's setup from then on, deterministic, so a replay draws the same cards. They play only while the lab is closed (sign-up closed):
-- the C# side's gate (the host's ChanRoundStore.LeversOn, the admin's ChanAdmin), as for every game.
--
-- Nothing here decides a card (C#: Games.Chan.DealSteering, StockPolicy; Platform.Infrastructure.Games.Chan). This file declares the
-- settings, the orders, the steer of a round, and who may write them.
--
-- Live: three new tables and their rows, grants; no lock a running round holds.

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's settings: the bias by label (in this percent of rounds, the strongest hands to the highest ranks: TEST 6, BOT 2, VIP 7, the
-- others) and whether the bots play (Q21: on the admin page, on by default).
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.chan_settings (
    game_id      smallint    PRIMARY KEY REFERENCES game.game_switch (game_id),
    bias_percent smallint    NOT NULL DEFAULT 0,
    rank_test    smallint    NOT NULL DEFAULT 3,
    rank_bot     smallint    NOT NULL DEFAULT 2,
    rank_vip     smallint    NOT NULL DEFAULT 0,
    rank_other   smallint    NOT NULL DEFAULT 0,
    bots         boolean     NOT NULL DEFAULT true,
    updated_by   text        NOT NULL,
    updated_at   timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_chan_settings_percent CHECK (bias_percent BETWEEN 0 AND 100),
    CONSTRAINT ck_chan_settings_ranks CHECK (rank_test BETWEEN 0 AND 4 AND rank_bot BETWEEN 0 AND 4 AND rank_vip BETWEEN 0 AND 4
                                             AND rank_other BETWEEN 0 AND 4),
    CONSTRAINT ck_chan_settings_by CHECK (updated_by ~ '^(admin|worker):[a-z0-9_]{3,32}$')
);

INSERT INTO game.chan_settings (game_id, updated_by) VALUES (408, 'worker:migration');

-- ---------------------------------------------------------------------------------------------------------------------
-- A player's order for its next round of the game: 1 Thiên Ù (it deals, twenty winning cards) - 2 win early (the strongest hand, the stock
-- feeds it and starves the others) - 3 never win (the weakest hand, the stock starves it). One pending order per player and game; the
-- flip that applies it says so in the same transaction. round_id names the round without a key: P7b deletes old rounds, orders stay.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.chan_hand_order (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id     smallint    NOT NULL REFERENCES game.game_switch (game_id),
    player_id   bigint      NOT NULL REFERENCES identity.player (id),
    kind        smallint    NOT NULL,
    -- 1 pending - 2 applied - 3 cancelled.
    status      smallint    NOT NULL DEFAULT 1,
    created_by  text        NOT NULL,
    note        text,
    created_at  timestamptz NOT NULL DEFAULT now(),
    round_id    bigint,
    applied_at  timestamptz,
    reason      text,
    CONSTRAINT ck_chan_hand_order_kind CHECK (kind IN (1, 2, 3)),
    CONSTRAINT ck_chan_hand_order_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_chan_hand_order_applied CHECK ((status = 2) = (round_id IS NOT NULL) AND (round_id IS NULL) = (applied_at IS NULL)),
    CONSTRAINT ck_chan_hand_order_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_chan_hand_order_note CHECK (note IS NULL OR length(note) <= 500),
    CONSTRAINT ck_chan_hand_order_reason CHECK (reason IS NULL OR length(reason) <= 200)
);

CREATE UNIQUE INDEX uq_chan_hand_order_pending ON game.chan_hand_order (game_id, player_id) WHERE status = 1;
CREATE INDEX ix_chan_hand_order_game ON game.chan_hand_order (game_id, id DESC);

-- An order moves once, from pending; what it asked never changes (assert-only: nothing is written here).
CREATE FUNCTION game.chan_hand_order_assert_update()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.status <> 1 AND NEW IS DISTINCT FROM OLD THEN
        RAISE EXCEPTION 'chan hand order %: it moved already (status %)', OLD.id, OLD.status
            USING ERRCODE = 'GAM02';
    END IF;

    IF NEW.status = 1 AND NEW IS DISTINCT FROM OLD THEN
        RAISE EXCEPTION 'chan hand order %: a pending order only moves to applied or cancelled', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.id, NEW.game_id, NEW.player_id, NEW.kind, NEW.created_by, NEW.note, NEW.created_at)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.player_id, OLD.kind, OLD.created_by, OLD.note, OLD.created_at) THEN
        RAISE EXCEPTION 'chan hand order %: what it asked never changes', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_chan_hand_order_assert_update BEFORE UPDATE ON game.chan_hand_order
    FOR EACH ROW EXECUTE FUNCTION game.chan_hand_order_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- The lever that played on a round, at its flip: 1 bias - 2 Thiên Ù - 3 win early - 4 never win (an order's) - 5 auto lose. The deck as
-- dealt (chan_round.deck stays the one drawn at the start) and the stock policy: the seats (places) fed, the seats starved. A round's
-- replay starts from these (ChanRoundStore). Written once, with the flip, while the round is in play; never changed.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.chan_steer (
    round_id      bigint      PRIMARY KEY REFERENCES game.chan_round (id),
    lever         smallint    NOT NULL,
    order_id      bigint      REFERENCES game.chan_hand_order (id),
    target_player bigint,
    deck          smallint[]  NOT NULL,
    fed           smallint[]  NOT NULL,
    starved       smallint[]  NOT NULL,
    created_at    timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_chan_steer_lever CHECK (lever BETWEEN 1 AND 5 AND (lever IN (2, 3, 4)) = (order_id IS NOT NULL)
                                          AND (lever IN (2, 3, 4)) = (target_player IS NOT NULL)),
    CONSTRAINT ck_chan_steer_deck CHECK (cardinality(deck) = 100 AND 0 <= ALL (deck) AND 99 >= ALL (deck)),
    CONSTRAINT ck_chan_steer_seats CHECK (cardinality(fed) <= 4 AND cardinality(starved) <= 4 AND 0 <= ALL (fed) AND 3 >= ALL (fed)
                                          AND 0 <= ALL (starved) AND 3 >= ALL (starved) AND NOT (fed && starved))
);

-- A steer is written once, for a round in play, its deck every card once and its seats the round's (assert-only).
CREATE FUNCTION game.chan_steer_assert_insert()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_seats integer;
BEGIN
    SELECT cardinality(r.player_ids) INTO v_seats FROM game.chan_round AS r WHERE r.id = NEW.round_id AND r.status = 1 AND r.ended_at IS NULL;
    IF v_seats IS NULL THEN
        RAISE EXCEPTION 'chan round %: steered while not in play', NEW.round_id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (SELECT count(DISTINCT c) FROM unnest(NEW.deck) AS c) <> 100 THEN
        RAISE EXCEPTION 'chan round %: a steered deck holds each card once', NEW.round_id
            USING ERRCODE = 'GAM02';
    END IF;

    IF v_seats <= ANY (NEW.fed) OR v_seats <= ANY (NEW.starved) THEN
        RAISE EXCEPTION 'chan round %: a stock policy names a seat off the table', NEW.round_id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_chan_steer_assert_insert BEFORE INSERT ON game.chan_steer
    FOR EACH ROW EXECUTE FUNCTION game.chan_steer_assert_insert();

-- ---------------------------------------------------------------------------------------------------------------------
-- The runtime role: reads the levers, applies an order (conditional on its status), writes a round's steer with its flip.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.chan_settings, game.chan_hand_order, game.chan_steer TO platform_app;
GRANT UPDATE (status, round_id, applied_at, reason) ON game.chan_hand_order TO platform_app;
GRANT INSERT (round_id, lever, order_id, target_player, deck, fed, starved) ON game.chan_steer TO platform_app;

-- P7b takes a round's steer with it (ledger.compact_rounds, V321's Chắn branch).
GRANT SELECT (round_id), DELETE ON game.chan_steer TO ledger_compactor;

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's role: the settings, the orders and their cancelling — written directly, one transaction with the audit line (ChanAdmin).
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.chan_settings TO backoffice_app;
GRANT UPDATE (bias_percent, rank_test, rank_bot, rank_vip, rank_other, bots, updated_by, updated_at) ON game.chan_settings TO backoffice_app;
GRANT SELECT ON game.chan_hand_order TO backoffice_app;
GRANT INSERT (game_id, player_id, kind, created_by, note) ON game.chan_hand_order TO backoffice_app;
GRANT UPDATE (status, reason) ON game.chan_hand_order TO backoffice_app;

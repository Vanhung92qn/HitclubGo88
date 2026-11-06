-- Xi Dach (the game family; first version "Hoang Gia", gid 422, cc30 service "3966"): its tables - public ones listed in the lobby,
-- solo ones made for one player - their seats, the players' auto-draw setting, the rounds, the hands, the bets and the positions,
-- the escrow kind of its rounds, its lease row and its switch - inserted CLOSED (docs/THIET-KE-XI-HOANG-GIA.md section 5, owner
-- approved 2026-11-06).
--
-- A house game played in turns: every hand stands against the dealer (house_capital), who plays by a plan laid once the players
-- are done; no rake. Business decisions - what a hand is, who wins, what a bet takes or pays, what the dealer draws - live in C#
-- (Games.XiDach, Platform.Infrastructure.Games.XiDach). This file declares what must hold whatever the code does:
--   * a round moves only 1 -> 2 -> 3 -> 4, 1 -> 5 (nobody bet) or 1 -> 6 (voided): never voided once dealt - its results start to
--     show in the draw phase (CHECK, assert-only trigger)
--   * its number, table, limits and opening times never change; the deal writes the draw phase, the plan the dealer's whole hand and
--     the end of the round, once; a solo round's betting may only end earlier, the draw phase only earlier, and a plan laid late
--     starts the dealer's phase later (assert-only trigger)
--   * at most one live round (1, 2 or 3) per table; game numbers are unique per game                   (partial unique index, UNIQUE)
--   * hands are dealt with their round (2), take cards only while it draws and never lose one, stand once; the cards they were
--     checked against are written once (triggers); a draw or a stand is applied once for its command id         (PRIMARY KEY)
--   * bets and positions are written only while their round takes bets; a position's result is written once, at the settlement
--     (triggers); a bet names a gate of the client's four and, for a cross bet, another player's hand 0 (CHECK)
--   * a player sits at one table of the game at a time                                                 (partial unique index)
-- Money never moves here: bets, the settlement and voids are ledger transactions that write these rows in the same database
-- transaction (PostgresLedger.PostWithinLockedAsync).

-- ---------------------------------------------------------------------------------------------------------------------
-- Tables and seats
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.xidach_table (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid (422 for "Hoang Gia"): the family's tables of every version, told apart by it.
    game_id     smallint    NOT NULL,
    -- 1 public (the lobby's list, five seats) - 2 solo (one player's, three hands).
    kind        smallint    NOT NULL,
    -- The solo table's player; none for a public table.
    owner_id    bigint      REFERENCES identity.player (id),
    -- The least main stake ("muc cuoc", tbi[3]), the least wallet to sit ("tien vao ban"), the most main stake of a hand (tbi[4]),
    -- the least and most side or cross stake (mxa). Whole coins.
    stake       bigint      NOT NULL,
    entry       bigint      NOT NULL,
    main_most   bigint      NOT NULL,
    side_least  bigint      NOT NULL,
    side_most   bigint      NOT NULL,
    capacity    smallint    NOT NULL,
    -- Opens rounds with nobody seated, so that game-probe sees the game move once its switch is open (Blackjack's room 0).
    always_on   boolean     NOT NULL DEFAULT false,
    -- Bumped by every change the narrators of every host must tell (a seat, a bet, a card): they read the table again when it moves.
    seq         bigint      NOT NULL DEFAULT 0,
    created_at  timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_xidach_table_kind CHECK (kind IN (1, 2)),
    CONSTRAINT ck_xidach_table_owner CHECK ((kind = 2) = (owner_id IS NOT NULL)),
    CONSTRAINT ck_xidach_table_capacity CHECK ((kind = 1 AND capacity BETWEEN 2 AND 5) OR (kind = 2 AND capacity = 1)),
    -- A double win pays three times a main stake, a pair sixteen times its stake: every payout fits the client's 2^53 - 1.
    CONSTRAINT ck_xidach_table_money CHECK (
        stake >= 1000 AND main_most >= stake AND main_most <= 3002399751580330 AND entry >= stake
        AND side_least >= 1000 AND side_most >= side_least AND side_most <= 562949953421311),
    CONSTRAINT ck_xidach_table_always_on CHECK (NOT always_on OR kind = 1),
    CONSTRAINT ck_xidach_table_seq CHECK (seq >= 0)
);

-- One solo table per player and game: made at its first visit, kept after.
CREATE UNIQUE INDEX uq_xidach_table_solo ON game.xidach_table (game_id, owner_id) WHERE kind = 2;

-- What a table is, never changes; its seq only grows. Assert-only (CLAUDE.md section 8).
CREATE FUNCTION game.xidach_table_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.game_id, NEW.kind, NEW.owner_id, NEW.stake, NEW.entry, NEW.main_most, NEW.side_least, NEW.side_most, NEW.capacity, NEW.always_on)
       IS DISTINCT FROM
       (OLD.id, OLD.game_id, OLD.kind, OLD.owner_id, OLD.stake, OLD.entry, OLD.main_most, OLD.side_least, OLD.side_most, OLD.capacity, OLD.always_on)
       OR NEW.seq <= OLD.seq THEN
        RAISE EXCEPTION 'xidach table % keeps what it is; only its seq grows', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_xidach_table_assert_update
    BEFORE UPDATE ON game.xidach_table
    FOR EACH ROW EXECUTE FUNCTION game.xidach_table_assert_update();

-- A player at a table: from joining to leaving. Rounds count the ones in a row it sat out without any stake (mời ra, Q15: "Không cược").
CREATE TABLE game.xidach_seat (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    table_id      bigint      NOT NULL REFERENCES game.xidach_table (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    joined_at     timestamptz NOT NULL,
    -- Refreshed while a socket of the player watches the table: a seat nobody watches and holding no stake is closed.
    last_seen_at  timestamptz NOT NULL,
    left_at       timestamptz,
    idle_rounds   smallint    NOT NULL DEFAULT 0,
    CONSTRAINT ck_xidach_seat_left CHECK (left_at IS NULL OR left_at >= joined_at),
    CONSTRAINT ck_xidach_seat_idle CHECK (idle_rounds >= 0)
);

-- A player sits at one table of the game at a time.
CREATE UNIQUE INDEX uq_xidach_seat_player ON game.xidach_seat (player_id) WHERE left_at IS NULL;
CREATE INDEX ix_xidach_seat_table ON game.xidach_seat (table_id) WHERE left_at IS NULL;

CREATE FUNCTION game.xidach_seat_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.table_id, NEW.player_id, NEW.joined_at) IS DISTINCT FROM (OLD.id, OLD.table_id, OLD.player_id, OLD.joined_at)
       OR (OLD.left_at IS NOT NULL AND NEW IS DISTINCT FROM OLD) THEN
        RAISE EXCEPTION 'xidach seat % keeps its table, its player and its joining, and a left seat changes no more', OLD.id
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_xidach_seat_assert_update
    BEFORE UPDATE ON game.xidach_seat
    FOR EACH ROW EXECUTE FUNCTION game.xidach_seat_assert_update();

-- The player's "chong non" (auto draw) setting: told back in adc, kept across tables (the client sends it, PopupSetting3966.ts:88-97).
CREATE TABLE game.xidach_setting (
    player_id        bigint      PRIMARY KEY REFERENCES identity.player (id),
    auto_draw        boolean     NOT NULL,
    auto_draw_score  smallint    NOT NULL,
    updated_at       timestamptz NOT NULL,
    -- AUTO_DRAW_POINT of the client (Config3966.ts:271-274).
    CONSTRAINT ck_xidach_setting_score CHECK (auto_draw_score BETWEEN 16 AND 18)
);

-- ---------------------------------------------------------------------------------------------------------------------
-- Rounds and hands
-- ---------------------------------------------------------------------------------------------------------------------

-- The game numbers players see: one sequence for the family's tables, so that the driver and a solo player's "Ván mới" - on any host -
-- never draw the same one (gaps do not matter; uq_xidach_round_gn still holds per game).
CREATE SEQUENCE game.xidach_round_gn AS bigint;

CREATE TABLE game.xidach_round (
    id             bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id        smallint    NOT NULL,
    table_id       bigint      NOT NULL REFERENCES game.xidach_table (id),
    -- The game number players see ("#" + gn), from game.xidach_round_gn.
    gn             bigint      NOT NULL,
    -- 1 betting - 2 drawing (dealt) - 3 dealer (its plan laid) - 4 settled - 5 ended, nobody bet - 6 voided (never dealt).
    status         smallint    NOT NULL DEFAULT 1,
    -- Which strategy laid the dealer's plan (Games.XiDach.DealerPlan): a later version reads an older round by its own.
    rules_version  smallint    NOT NULL,
    solo           boolean     NOT NULL,
    -- The table's limits, copied when the round opens.
    stake          bigint      NOT NULL,
    main_most      bigint      NOT NULL,
    side_least     bigint      NOT NULL,
    side_most      bigint      NOT NULL,
    -- The phases (Games.XiDach.XiDachClock): 0 from opens_at, 4 from betting_at, 5 from closes_at, 6 from dealt_at, 7 from draw_at,
    -- 8 from host_at, 9 from result_at, 10 from finish_at, 11 from end_at; the next round may open from ends_at.
    opens_at       timestamptz NOT NULL,
    betting_at     timestamptz NOT NULL,
    closes_at      timestamptz NOT NULL,
    dealt_at       timestamptz,
    draw_at        timestamptz,
    -- "Chong non" draws for the hands that ask it from here (6 s before the draw phase ends).
    auto_draw_at   timestamptz,
    host_at        timestamptz,
    result_at      timestamptz,
    finish_at      timestamptz,
    end_at         timestamptz,
    ends_at        timestamptz,
    -- A solo round's hand to play and when its turn ends (cpl).
    turn_hand      smallint,
    turn_ends_at   timestamptz,
    -- The dealer's cards, 0..51: two from the deal, the whole hand once the plan is laid. Never on the wire before they turn over.
    dealer_cards   smallint[],
    -- A lever chose the dealer's cards rather than a fair draw (docs/THIET-KE-ADMIN-CAN-THIEP.md; stage 2).
    steered        boolean     NOT NULL DEFAULT false,
    settled_at     timestamptz,
    voided_at      timestamptz,
    CONSTRAINT uq_xidach_round_gn UNIQUE (game_id, gn),
    CONSTRAINT ck_xidach_round_gn CHECK (gn >= 1),
    CONSTRAINT ck_xidach_round_status CHECK (status IN (1, 2, 3, 4, 5, 6)),
    CONSTRAINT ck_xidach_round_rules CHECK (rules_version = 1),
    CONSTRAINT ck_xidach_round_limits CHECK (
        stake >= 1000 AND main_most >= stake AND main_most <= 3002399751580330 AND side_least >= 1000 AND side_most >= side_least
        AND side_most <= 562949953421311),
    CONSTRAINT ck_xidach_round_opening CHECK (opens_at < betting_at AND betting_at <= closes_at),
    -- The deal writes the draw phase, the plan the rest: each in its order.
    CONSTRAINT ck_xidach_round_dealt CHECK (
        (dealt_at IS NULL) = (status IN (1, 5, 6)) AND (draw_at IS NULL) = (dealt_at IS NULL) AND (host_at IS NULL) = (dealt_at IS NULL)
        AND (auto_draw_at IS NULL) = (dealt_at IS NULL)
        -- host_at may come before auto_draw_at: the draw phase ends early once every hand is done, and then nothing auto-draws.
        AND (dealt_at IS NULL OR (closes_at <= dealt_at AND dealt_at < draw_at AND draw_at < host_at AND draw_at <= auto_draw_at))),
    CONSTRAINT ck_xidach_round_planned CHECK (
        (result_at IS NULL) = (status IN (1, 2, 5, 6)) AND (finish_at IS NULL) = (result_at IS NULL) AND (end_at IS NULL) = (result_at IS NULL)
        AND (result_at IS NULL OR (host_at < result_at AND result_at < finish_at AND finish_at < end_at))),
    CONSTRAINT ck_xidach_round_ends CHECK ((ends_at IS NULL) = (status IN (1, 2, 6)) AND (end_at IS NULL OR end_at < ends_at)),
    CONSTRAINT ck_xidach_round_turn CHECK (
        (turn_hand IS NULL) = (turn_ends_at IS NULL) AND (turn_hand IS NULL OR (solo AND status = 2 AND turn_hand BETWEEN 0 AND 2))),
    CONSTRAINT ck_xidach_round_dealer CHECK (
        (dealer_cards IS NULL) = (status IN (1, 5, 6))
        AND (dealer_cards IS NULL OR (cardinality(dealer_cards) BETWEEN 2 AND 5 AND array_ndims(dealer_cards) = 1
                                      AND array_position(dealer_cards, NULL) IS NULL AND 0 <= ALL (dealer_cards) AND 51 >= ALL (dealer_cards)))
        AND (status <> 2 OR cardinality(dealer_cards) = 2)),
    CONSTRAINT ck_xidach_round_settled CHECK ((settled_at IS NULL) = (status <> 4)),
    CONSTRAINT ck_xidach_round_voided CHECK ((voided_at IS NULL) = (status <> 6)),
    CONSTRAINT ck_xidach_round_steered CHECK (NOT steered OR status IN (2, 3, 4))
);

-- One live round per table: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_xidach_round_live ON game.xidach_round (table_id) WHERE status IN (1, 2, 3);
CREATE INDEX ix_xidach_round_table ON game.xidach_round (table_id, id DESC);

-- Every UPDATE of a round is one of its transitions or what its phase may write. Assert-only: it decides nothing, it refuses.
CREATE FUNCTION game.xidach_round_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT (NEW.status = OLD.status
            OR (OLD.status = 1 AND NEW.status IN (2, 5, 6))
            OR (OLD.status = 2 AND NEW.status = 3)
            OR (OLD.status = 3 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'xidach round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.table_id, NEW.gn, NEW.rules_version, NEW.solo, NEW.stake, NEW.main_most, NEW.side_least, NEW.side_most,
        NEW.opens_at, NEW.betting_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.table_id, OLD.gn, OLD.rules_version, OLD.solo, OLD.stake, OLD.main_most, OLD.side_least, OLD.side_most,
        OLD.opens_at, OLD.betting_at) THEN
        RAISE EXCEPTION 'xidach round % keeps its number, table, limits and opening', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- Betting ends only earlier: a solo player's "Bat dau" (confirm-bet), while it still takes bets.
    IF NEW.closes_at IS DISTINCT FROM OLD.closes_at AND NOT (OLD.status = 1 AND NEW.closes_at < OLD.closes_at) THEN
        RAISE EXCEPTION 'xidach round % may only end its betting earlier, while betting', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The deal writes the draw phase and the dealer's two cards; then the draw phase may only end earlier, and a solo turn move.
    IF (NEW.dealt_at, NEW.draw_at, NEW.auto_draw_at) IS DISTINCT FROM (OLD.dealt_at, OLD.draw_at, OLD.auto_draw_at)
       AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'xidach round % is dealt once', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The draw phase ends earlier once every hand is done; a plan laid late starts the dealer's phase when it is laid, never earlier.
    IF NEW.host_at IS DISTINCT FROM OLD.host_at
       AND NOT ((OLD.status = 1 AND NEW.status = 2)
                OR (OLD.status = 2 AND NEW.status = 2 AND NEW.host_at < OLD.host_at)
                OR (OLD.status = 2 AND NEW.status = 3 AND NEW.host_at > OLD.host_at)) THEN
        RAISE EXCEPTION 'xidach round %: the draw phase only ends earlier while drawing, and the dealer''s phase only starts later', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.turn_hand, NEW.turn_ends_at) IS DISTINCT FROM (OLD.turn_hand, OLD.turn_ends_at) AND NOT (NEW.status = 2 OR (OLD.status = 2 AND NEW.status = 3)) THEN
        RAISE EXCEPTION 'xidach round %: a solo turn moves only while drawing', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The plan writes the dealer's whole hand - its two first cards kept - and the rest of the round, once.
    IF (NEW.result_at, NEW.finish_at, NEW.end_at, NEW.ends_at) IS DISTINCT FROM (OLD.result_at, OLD.finish_at, OLD.end_at, OLD.ends_at)
       AND NOT ((OLD.status = 2 AND NEW.status = 3) OR (OLD.status = 1 AND NEW.status = 5)) THEN
        RAISE EXCEPTION 'xidach round % is planned once', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF NEW.dealer_cards IS DISTINCT FROM OLD.dealer_cards
       AND NOT ((OLD.status = 1 AND NEW.status = 2)
                OR (OLD.status = 2 AND NEW.status = 3 AND NEW.dealer_cards[1:2] = OLD.dealer_cards)) THEN
        RAISE EXCEPTION 'xidach round %: the dealer is dealt two cards, and draws the rest once, by its plan', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF NEW.steered IS DISTINCT FROM OLD.steered AND NOT ((OLD.status = 1 AND NEW.status = 2) OR (OLD.status = 2 AND NEW.status = 3)) THEN
        RAISE EXCEPTION 'xidach round %: only the deal or the plan steers it', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_xidach_round_assert_update
    BEFORE UPDATE ON game.xidach_round
    FOR EACH ROW EXECUTE FUNCTION game.xidach_round_assert_update();

-- A hand: one of a player's (0 at a public table; 0 middle, 1 left, 2 right at a solo one), dealt with its round.
CREATE TABLE game.xidach_hand (
    round_id      bigint      NOT NULL REFERENCES game.xidach_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    hand_no       smallint    NOT NULL,
    -- Its cards, 0..51, in the order they came; never on the wire to another player before the hand turns over.
    cards         smallint[]  NOT NULL,
    -- The player stood, or its time ran out while it could still draw.
    stood         boolean     NOT NULL DEFAULT false,
    -- "Chong non" drew for it: the player may no longer draw (0039).
    auto_drawn    boolean     NOT NULL DEFAULT false,
    -- How many of the dealer's cards its result is fixed against: 2 for a natural on either side (written with the deal), the
    -- count at its check otherwise (written with the plan).
    dealer_count  smallint,
    PRIMARY KEY (round_id, player_id, hand_no),
    CONSTRAINT ck_xidach_hand_no CHECK (hand_no BETWEEN 0 AND 2),
    CONSTRAINT ck_xidach_hand_cards CHECK (
        cardinality(cards) BETWEEN 2 AND 5 AND array_ndims(cards) = 1 AND array_position(cards, NULL) IS NULL
        AND 0 <= ALL (cards) AND 51 >= ALL (cards)),
    CONSTRAINT ck_xidach_hand_dealer_count CHECK (dealer_count BETWEEN 2 AND 5)
);

-- Hands are dealt with their round: inserted once it is 2 (the deal moves it first, in the same transaction).
CREATE FUNCTION game.xidach_hand_assert_insert() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status FROM game.xidach_round AS r WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w)) FOR SHARE
    LOOP
        IF seen.status <> 2 THEN
            RAISE EXCEPTION 'xidach round % is not being dealt (status %): it takes no hand', seen.id, seen.status
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_xidach_hand_assert_insert
    AFTER INSERT ON game.xidach_hand
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xidach_hand_assert_insert();

-- A hand takes cards only while its round draws and never loses one; it stands and auto-draws once; the cards its result is fixed
-- against are written once, by the plan (the round 3). BEFORE and without effect of its own (CLAUDE.md section 3.3).
CREATE FUNCTION game.xidach_hand_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.hand_no) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.hand_no) THEN
        RAISE EXCEPTION 'a xidach hand keeps its round, its player and its number'
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.xidach_round AS r WHERE r.id = NEW.round_id;

    IF (NEW.cards, NEW.stood, NEW.auto_drawn) IS DISTINCT FROM (OLD.cards, OLD.stood, OLD.auto_drawn)
       AND (round_status <> 2 OR cardinality(NEW.cards) < cardinality(OLD.cards)
            OR NEW.cards[1:cardinality(OLD.cards)] <> OLD.cards
            OR (OLD.stood AND NOT NEW.stood) OR (OLD.auto_drawn AND NOT NEW.auto_drawn)) THEN
        RAISE EXCEPTION 'xidach hand of player % in round %: cards are only added, and only while the round draws (status %)',
                        OLD.player_id, OLD.round_id, round_status
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.dealer_count IS DISTINCT FROM OLD.dealer_count AND (OLD.dealer_count IS NOT NULL OR round_status <> 3) THEN
        RAISE EXCEPTION 'xidach hand of player % in round %: what its result is fixed against is written once, by the plan',
                        OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_xidach_hand_assert_update
    BEFORE UPDATE ON game.xidach_hand
    FOR EACH ROW EXECUTE FUNCTION game.xidach_hand_assert_update();

-- A draw or a stand the client sent, by its command id. The client sends a command again - the same id - while no answer came
-- (a public draw or stand up to 100 times, GameState3966.ts:718-732): a second card for one command is a card the player never asked
-- for. The command is written in the transaction that applies it; found here, it is applied already and nothing more is done.
CREATE TABLE game.xidach_move (
    round_id    bigint      NOT NULL REFERENCES game.xidach_round (id),
    player_id   bigint      NOT NULL REFERENCES identity.player (id),
    command_id  text        NOT NULL,
    -- 1 draw - 2 stand; the hand it was for.
    kind        smallint    NOT NULL,
    hand_no     smallint    NOT NULL,
    made_at     timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id, command_id),
    CONSTRAINT ck_xidach_move_command CHECK (command_id ~ '^[A-Za-z0-9_-]{1,64}$'),
    CONSTRAINT ck_xidach_move_kind CHECK (kind IN (1, 2) AND hand_no BETWEEN 0 AND 2)
);

-- ---------------------------------------------------------------------------------------------------------------------
-- Positions and bets
-- ---------------------------------------------------------------------------------------------------------------------

-- One row per player and round: what the bets took, and - written once, by the settlement - what came back, what a double loss
-- asked on top and what of it the wallet held. The settlement is ONE ledger transaction (CLAUDE.md rule 4): the player's main account
-- takes returned - extra_paid, a debit when the double loss asks more than came back (uq_entry_transaction_account: one entry per
-- account); a void leaves the result empty - the round's status says its stake came back.
CREATE TABLE game.xidach_round_player (
    round_id      bigint      NOT NULL REFERENCES game.xidach_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    extra_due     bigint,
    extra_paid    bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    CONSTRAINT ck_xidach_round_player_stake CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_xidach_round_player_result CHECK (
        (returned IS NULL) = (extra_due IS NULL) AND (extra_due IS NULL) = (extra_paid IS NULL)
        AND (returned IS NULL OR (returned BETWEEN 0 AND 9007199254740991 AND extra_due >= 0 AND extra_paid BETWEEN 0 AND extra_due)))
);

CREATE INDEX ix_xidach_round_player_player ON game.xidach_round_player (player_id, round_id DESC);

-- One row per gate of a request that took money: the TOTAL the player asked for on it and what that took (the client sends totals,
-- BettingGateManager3966.ts:184-200). A total is taken once (UNIQUE): a resent request finds it.
CREATE TABLE game.xidach_bet (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    round_id    bigint      NOT NULL,
    player_id   bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id    bigint      NOT NULL,
    -- The client's command id; letters, digits, '-' and '_' only.
    command_id  text        NOT NULL,
    hand_no     smallint    NOT NULL,
    -- 1 main ("tu chinh") - 2 the dealer's pair ("Cai Doi") - 3 the hand's pair ("Con Doi") - 4 a cross bet ("danh bien").
    gate        smallint    NOT NULL,
    -- A cross bet's target: another player of the table, on its hand 0.
    target_id   bigint,
    total       bigint      NOT NULL,
    amount      bigint      NOT NULL,
    placed_at   timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_xidach_bet_total UNIQUE NULLS NOT DISTINCT (round_id, player_id, hand_no, gate, target_id, total),
    CONSTRAINT fk_xidach_bet_position FOREIGN KEY (round_id, player_id) REFERENCES game.xidach_round_player (round_id, player_id),
    CONSTRAINT ck_xidach_bet_command CHECK (command_id ~ '^[A-Za-z0-9_-]{1,64}$'),
    CONSTRAINT ck_xidach_bet_gate CHECK (gate BETWEEN 1 AND 4 AND hand_no BETWEEN 0 AND 2 AND (gate NOT IN (2, 4) OR hand_no = 0)),
    CONSTRAINT ck_xidach_bet_target CHECK ((gate = 4) = (target_id IS NOT NULL) AND target_id IS DISTINCT FROM player_id),
    CONSTRAINT ck_xidach_bet_amount CHECK (amount BETWEEN 1 AND total AND total <= 9007199254740991)
);

CREATE INDEX ix_xidach_bet_round ON game.xidach_bet (round_id, id);

-- Every statement that inserts bets or positions: all their rounds take bets. The round is read FOR SHARE - the lock a bet takes
-- on it - so a statement that slips in beside the deal waits for it, and is then refused (as V250 does for Xeng).
CREATE FUNCTION game.xidach_assert_written_while_betting() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status FROM game.xidach_round AS r WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w)) FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'xidach round % no longer takes bets (status %): game.% takes no % for it', seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_xidach_bet_assert_insert_betting
    AFTER INSERT ON game.xidach_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xidach_assert_written_while_betting();

CREATE TRIGGER trg_xidach_round_player_assert_insert_betting
    AFTER INSERT ON game.xidach_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xidach_assert_written_while_betting();

-- Every updated position: its key never changes; while it has no result its stake only grows, and only while its round takes bets;
-- its result is written once, with its stake as it was, once the round is settled - the settlement moves the round first.
CREATE FUNCTION game.xidach_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a xidach position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the xidach position of player % in round % has its result already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.xidach_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND (round_status <> 1 OR NEW.stake <= OLD.stake) THEN
        RAISE EXCEPTION 'the xidach position of player % in round % only grows, while its round takes bets (status %, stake % to %)',
                        OLD.player_id, OLD.round_id, round_status, OLD.stake, NEW.stake
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 4 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the result of a xidach position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_xidach_round_player_assert_update
    BEFORE UPDATE ON game.xidach_round_player
    FOR EACH ROW EXECUTE FUNCTION game.xidach_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: a Xi Dach round's escrow, owned by its game.xidach_round id.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.XiDachRoundEscrow (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (66, 'xi_dach_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- The public tables (docs/THIET-KE-XI-HOANG-GIA.md section 4.3, Q12): three tiers of two tables, five seats. The lobby's rows take
-- their background from what it takes to sit (RoomItem3966.ts:22-24: 2,000 / 200,000 / 2,000,000); the first runs with nobody.
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.xidach_table (game_id, kind, stake, entry, main_most, side_least, side_most, capacity, always_on) VALUES
    (422, 1, 1000, 2000, 200000, 1000, 20000, 5, true),
    (422, 1, 1000, 2000, 200000, 1000, 20000, 5, false),
    (422, 1, 100000, 200000, 20000000, 1000, 2000000, 5, false),
    (422, 1, 100000, 200000, 20000000, 1000, 2000000, 5, false),
    (422, 1, 1000000, 2000000, 200000000, 1000, 20000000, 5, false),
    (422, 1, 1000000, 2000000, 200000000, 1000, 20000000, 5, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: an operator opens it (game-switch 422 open).
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (422);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (422, false, now(), 'migration V260', 'Xi Hoang Gia is brought in closed: it opens with game-switch 422 open');

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.xidach_table, game.xidach_seat, game.xidach_setting, game.xidach_round, game.xidach_hand,
                game.xidach_round_player, game.xidach_bet TO platform_app;

-- A solo table is made for its player at its first visit; a table's seq moves with what its narrators must tell.
GRANT INSERT (game_id, kind, owner_id, stake, entry, main_most, side_least, side_most, capacity) ON game.xidach_table TO platform_app;
GRANT UPDATE (seq) ON game.xidach_table TO platform_app;

GRANT INSERT (table_id, player_id, joined_at, last_seen_at) ON game.xidach_seat TO platform_app;
GRANT UPDATE (last_seen_at, left_at, idle_rounds) ON game.xidach_seat TO platform_app;

GRANT INSERT (player_id, auto_draw, auto_draw_score, updated_at) ON game.xidach_setting TO platform_app;
GRANT UPDATE (auto_draw, auto_draw_score, updated_at) ON game.xidach_setting TO platform_app;

GRANT USAGE ON SEQUENCE game.xidach_round_gn TO platform_app;
GRANT INSERT (game_id, table_id, gn, rules_version, solo, stake, main_most, side_least, side_most, opens_at, betting_at, closes_at)
    ON game.xidach_round TO platform_app;
GRANT UPDATE (status, closes_at, dealt_at, draw_at, auto_draw_at, host_at, result_at, finish_at, end_at, ends_at, turn_hand,
              turn_ends_at, dealer_cards, steered, settled_at, voided_at) ON game.xidach_round TO platform_app;

GRANT INSERT (round_id, player_id, hand_no, cards, dealer_count) ON game.xidach_hand TO platform_app;
GRANT UPDATE (cards, stood, auto_drawn, dealer_count) ON game.xidach_hand TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.xidach_round_player TO platform_app;
GRANT UPDATE (stake, returned, extra_due, extra_paid) ON game.xidach_round_player TO platform_app;

GRANT INSERT (round_id, player_id, login_id, command_id, hand_no, gate, target_id, total, amount) ON game.xidach_bet TO platform_app;

GRANT SELECT ON game.xidach_move TO platform_app;
GRANT INSERT (round_id, player_id, command_id, kind, hand_no) ON game.xidach_move TO platform_app;

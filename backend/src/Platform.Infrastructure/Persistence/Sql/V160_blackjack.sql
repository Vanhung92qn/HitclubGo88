-- Blackjack (the game family; one version so far, gid 13): its rooms, seats, rounds, hands, pair bets and what is told at each
-- room (docs/THIET-KE-BLACKJACK.md section 5). A game of the house on zone "Simms", not a card table: the money is the player's
-- wallet, a round's escrow and the house, as Bau Cua's and Xoc Dia's (the card tables' Sum(net) + rake = 0 has no place for it).
-- Lane V160-V169. The round lives here and nowhere else: any host can take a command and any host can drive, so a host's death
-- or a change of colour loses nothing.
--
-- Live: only new tables, one new row in each of ledger.account_kind, game.lease and game.game_switch. The game comes in CLOSED.

-- ---------------------------------------------------------------------------------------------------
-- Rooms: one table a stake (owner 2026-11-01, Q2). The row is what every write at the room queues on, accounts first: its seq
-- orders everything told there.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.blackjack_room (
    game_id  smallint NOT NULL,
    room     smallint NOT NULL,
    stake    bigint   NOT NULL,
    seq      bigint   NOT NULL DEFAULT 0,
    PRIMARY KEY (game_id, room),
    CONSTRAINT ck_blackjack_room_room CHECK (room BETWEEN 0 AND 9999),
    CONSTRAINT ck_blackjack_room_stake CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_blackjack_room_seq CHECK (seq >= 0)
);

INSERT INTO game.blackjack_room (game_id, room, stake) VALUES
    (13, 0, 100), (13, 1, 500), (13, 2, 1000), (13, 3, 2000), (13, 4, 5000), (13, 5, 10000),
    (13, 6, 20000), (13, 7, 50000), (13, 8, 100000), (13, 9, 200000), (13, 10, 500000), (13, 11, 1000000);

-- ---------------------------------------------------------------------------------------------------
-- Seats: one sitting a row, left_at when it ended. One player a seat in a game, one player a seat number, by index.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.blackjack_seat (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id       smallint    NOT NULL,
    room          smallint    NOT NULL,
    seat          smallint    NOT NULL,
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    -- As the session named the player at the join: every host's snapshot lists it.
    display_name  text        NOT NULL,
    joined_at     timestamptz NOT NULL DEFAULT now(),
    left_at       timestamptz,
    -- Refreshed by the host whose socket watches the room; old and with nothing at stake, the driver ends the sitting.
    last_seen_at  timestamptz NOT NULL DEFAULT now(),
    -- Rounds in a row the seat placed no bet.
    idle_rounds   integer     NOT NULL DEFAULT 0,
    CONSTRAINT fk_blackjack_seat_room FOREIGN KEY (game_id, room) REFERENCES game.blackjack_room (game_id, room),
    CONSTRAINT ck_blackjack_seat_seat CHECK (seat BETWEEN 0 AND 4),
    CONSTRAINT ck_blackjack_seat_idle CHECK (idle_rounds >= 0)
);

CREATE UNIQUE INDEX uq_blackjack_seat_place ON game.blackjack_seat (game_id, room, seat) WHERE left_at IS NULL;
CREATE UNIQUE INDEX uq_blackjack_seat_player ON game.blackjack_seat (game_id, player_id) WHERE left_at IS NULL;

-- ---------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.blackjack_round (
    id             bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id        smallint    NOT NULL,
    room           smallint    NOT NULL,
    -- The game number of the round in the game.
    gn             bigint      NOT NULL,
    -- 1 betting - 2 dealing (bets frozen) - 3 checking - 4 playing - 5 dealer's turn - 6 settled; 7 frozen to void - 8 voided.
    status         smallint    NOT NULL DEFAULT 1,
    stake          bigint      NOT NULL,
    opens_at       timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- When betting ends, and when it did (by closing, or frozen to void).
    closes_at      timestamptz NOT NULL,
    closed_at      timestamptz,
    -- When the phase the round is in ends, on the database's clock.
    phase_ends_at  timestamptz NOT NULL,
    -- When the next round of the room may open: the client has cleared the table.
    ends_at        timestamptz,
    -- The dealer's cards: the up card, the hole card, what it drew. Only ever added to. The hole card leaves this column at the
    -- settlement's frame and not before (docs/HOP-DONG-BLACKJACK.md section 8): it is in no row of game.blackjack_event until then.
    dealer_cards   smallint[]  NOT NULL DEFAULT '{}',
    -- Whose turn: an index among the round's seats and an index among its hands.
    turn_seat      smallint,
    turn_hand      smallint,
    -- A 1003 was told. A dealer's blackjack under an up ten-valued card is told by the 1012 alone.
    deal_told      boolean     NOT NULL DEFAULT false,
    -- The last move, told by the 1012 as its fP: public cards only.
    last_move      jsonb,
    settled_at     timestamptz,
    voided_at      timestamptz,
    CONSTRAINT fk_blackjack_round_room FOREIGN KEY (game_id, room) REFERENCES game.blackjack_room (game_id, room),
    CONSTRAINT uq_blackjack_round_gn UNIQUE (game_id, gn),
    CONSTRAINT ck_blackjack_round_gn CHECK (gn >= 1),
    CONSTRAINT ck_blackjack_round_status CHECK (status BETWEEN 1 AND 8),
    CONSTRAINT ck_blackjack_round_stake CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_blackjack_round_closed CHECK ((closed_at IS NULL) = (status = 1)),
    CONSTRAINT ck_blackjack_round_settled CHECK ((settled_at IS NULL) = (status <> 6)),
    CONSTRAINT ck_blackjack_round_voided CHECK ((voided_at IS NULL) = (status <> 8)),
    CONSTRAINT ck_blackjack_round_ended CHECK ((ends_at IS NOT NULL) = (status IN (6, 8))),
    CONSTRAINT ck_blackjack_round_turn CHECK ((turn_seat IS NOT NULL) = (status = 4) AND (turn_hand IS NOT NULL) = (status = 4)),
    CONSTRAINT ck_blackjack_round_cards CHECK (
        array_position(dealer_cards, NULL) IS NULL AND 0 <= ALL (dealer_cards) AND 51 >= ALL (dealer_cards)
        AND (cardinality(dealer_cards) >= 2 OR status IN (1, 2, 6, 7, 8)))
);

-- One live round a room.
CREATE UNIQUE INDEX uq_blackjack_round_live ON game.blackjack_round (game_id, room) WHERE status NOT IN (6, 8);
-- A room's newest round: every read of the tables.
CREATE INDEX ix_blackjack_round_room ON game.blackjack_round (game_id, room, id DESC);

-- A round moves by its own steps and a dealer's cards are only ever added to: an assertion, never a side effect.
CREATE FUNCTION game.blackjack_round_assert_step() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF TG_OP = 'INSERT' THEN
        IF NEW.status <> 1 OR cardinality(NEW.dealer_cards) <> 0 THEN
            RAISE EXCEPTION 'A Blackjack round is inserted betting, with no cards.';
        END IF;
        RETURN NEW;
    END IF;

    IF NEW.status <> OLD.status AND NOT (
           (OLD.status = 1 AND NEW.status IN (2, 7))
        OR (OLD.status = 2 AND NEW.status IN (3, 5, 6, 7))
        OR (OLD.status = 3 AND NEW.status IN (4, 5, 7))
        OR (OLD.status = 4 AND NEW.status IN (5, 7))
        OR (OLD.status = 5 AND NEW.status IN (6, 7))
        OR (OLD.status = 7 AND NEW.status = 8)) THEN
        RAISE EXCEPTION 'A Blackjack round cannot go from status % to %.', OLD.status, NEW.status;
    END IF;

    IF NEW.dealer_cards[1:cardinality(OLD.dealer_cards)] IS DISTINCT FROM OLD.dealer_cards
       AND cardinality(OLD.dealer_cards) > 0 THEN
        RAISE EXCEPTION 'The cards of a Blackjack dealer are only ever added to.';
    END IF;

    IF cardinality(NEW.dealer_cards) > cardinality(OLD.dealer_cards) AND cardinality(OLD.dealer_cards) > 0 AND NEW.status <> 6 THEN
        RAISE EXCEPTION 'A Blackjack dealer draws in its settlement.';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER tg_blackjack_round_assert_step BEFORE INSERT OR UPDATE ON game.blackjack_round
    FOR EACH ROW EXECUTE FUNCTION game.blackjack_round_assert_step();

-- One row a player a round: bet its main bet as placed, stake everything it put in, returned everything it got back so far.
CREATE TABLE game.blackjack_round_player (
    round_id      bigint      NOT NULL REFERENCES game.blackjack_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    seat          smallint    NOT NULL,
    bet           bigint      NOT NULL DEFAULT 0,
    insurance     bigint      NOT NULL DEFAULT 0,
    pair_staked   bigint      NOT NULL DEFAULT 0,
    -- 0 in the round, 1 surrendered, 2 even money: Games.Blackjack.SeatExit.
    exit          smallint    NOT NULL DEFAULT 0,
    stake         bigint      NOT NULL,
    returned      bigint      NOT NULL DEFAULT 0,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    CONSTRAINT ck_blackjack_round_player_money CHECK (
        bet >= 0 AND insurance >= 0 AND pair_staked >= 0 AND stake BETWEEN 1 AND 9007199254740991
        AND returned BETWEEN 0 AND 9007199254740991 AND stake >= bet + insurance + pair_staked),
    CONSTRAINT ck_blackjack_round_player_exit CHECK (exit IN (0, 1, 2)),
    CONSTRAINT ck_blackjack_round_player_seat CHECK (seat BETWEEN 0 AND 4)
);

CREATE INDEX ix_blackjack_round_player_player ON game.blackjack_round_player (player_id, round_id DESC);

-- The dealt hands: hand_no 1 is the wire's hand, played first; 2 the wire's 2hand after a split. Written at the deal, moved on by
-- the moves, closed by the settlement.
CREATE TABLE game.blackjack_hand (
    round_id   bigint     NOT NULL,
    player_id  bigint     NOT NULL,
    hand_no    smallint   NOT NULL,
    cards      smallint[] NOT NULL,
    bet        bigint     NOT NULL,
    doubled    boolean    NOT NULL DEFAULT false,
    done       boolean    NOT NULL DEFAULT false,
    -- Games.Blackjack.HandResult and what it brought back, at the settlement: none for a seat that left the round.
    result     smallint,
    returned   bigint,
    PRIMARY KEY (round_id, player_id, hand_no),
    CONSTRAINT fk_blackjack_hand_player FOREIGN KEY (round_id, player_id) REFERENCES game.blackjack_round_player (round_id, player_id),
    CONSTRAINT ck_blackjack_hand_no CHECK (hand_no IN (1, 2)),
    CONSTRAINT ck_blackjack_hand_cards CHECK (
        cardinality(cards) >= 2 AND array_position(cards, NULL) IS NULL AND 0 <= ALL (cards) AND 51 >= ALL (cards)),
    CONSTRAINT ck_blackjack_hand_bet CHECK (bet BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_blackjack_hand_result CHECK (
        (result IS NULL) = (returned IS NULL) AND (result IS NULL OR result BETWEEN 1 AND 4) AND (returned IS NULL OR returned >= 0))
);

-- A bet on the two first cards of a seat of the round: ended at the deal.
CREATE TABLE game.blackjack_pair_bet (
    round_id   bigint  NOT NULL,
    bettor_id  bigint  NOT NULL,
    target_id  bigint  NOT NULL,
    amount     bigint  NOT NULL,
    won        boolean,
    returned   bigint,
    PRIMARY KEY (round_id, bettor_id, target_id),
    CONSTRAINT fk_blackjack_pair_bettor FOREIGN KEY (round_id, bettor_id) REFERENCES game.blackjack_round_player (round_id, player_id),
    CONSTRAINT fk_blackjack_pair_target FOREIGN KEY (round_id, target_id) REFERENCES game.blackjack_round_player (round_id, player_id),
    CONSTRAINT ck_blackjack_pair_amount CHECK (amount BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_blackjack_pair_end CHECK ((won IS NULL) = (returned IS NULL) AND (returned IS NULL OR returned >= 0))
);

CREATE INDEX ix_blackjack_pair_target ON game.blackjack_pair_bet (round_id, target_id);

-- ---------------------------------------------------------------------------------------------------
-- What is told at a room, in the order it happened: what every host's narrator reads, public by construction — only what any
-- player at the table may see. Not a record of the game: the rows above are that, and the driver deletes what is old.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.blackjack_event (
    game_id  smallint    NOT NULL,
    room     smallint    NOT NULL,
    seq      bigint      NOT NULL,
    at       timestamptz NOT NULL DEFAULT clock_timestamp(),
    body     jsonb       NOT NULL,
    PRIMARY KEY (game_id, room, seq),
    CONSTRAINT fk_blackjack_event_room FOREIGN KEY (game_id, room) REFERENCES game.blackjack_room (game_id, room)
);

CREATE INDEX ix_blackjack_event_at ON game.blackjack_event (at);

-- ---------------------------------------------------------------------------------------------------
-- The ledger: a round's escrow, owned by its game.blackjack_round id.
-- ---------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.BlackjackRoundEscrow (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (27, 'blackjack_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: an operator opens it (game-switch 13 open).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (13);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (13, false, now(), 'migration V160', 'Blackjack is brought in closed: it opens with game-switch 13 open');

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward; only what is told, which is no record, is ever deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.blackjack_room, game.blackjack_seat, game.blackjack_round, game.blackjack_round_player,
                game.blackjack_hand, game.blackjack_pair_bet, game.blackjack_event TO platform_app;

GRANT UPDATE (seq) ON game.blackjack_room TO platform_app;

GRANT INSERT (game_id, room, seat, player_id, display_name) ON game.blackjack_seat TO platform_app;
GRANT UPDATE (left_at, last_seen_at, idle_rounds) ON game.blackjack_seat TO platform_app;

GRANT INSERT (game_id, room, gn, stake, closes_at, phase_ends_at) ON game.blackjack_round TO platform_app;
GRANT UPDATE (status, closed_at, phase_ends_at, ends_at, dealer_cards, turn_seat, turn_hand, deal_told, last_move, settled_at, voided_at)
    ON game.blackjack_round TO platform_app;

GRANT INSERT (round_id, player_id, seat, bet, pair_staked, stake) ON game.blackjack_round_player TO platform_app;
GRANT UPDATE (bet, insurance, pair_staked, exit, stake, returned) ON game.blackjack_round_player TO platform_app;

GRANT INSERT (round_id, player_id, hand_no, cards, bet, done) ON game.blackjack_hand TO platform_app;
GRANT UPDATE (cards, bet, doubled, done, result, returned) ON game.blackjack_hand TO platform_app;

GRANT INSERT (round_id, bettor_id, target_id, amount) ON game.blackjack_pair_bet TO platform_app;
GRANT UPDATE (amount, won, returned) ON game.blackjack_pair_bet TO platform_app;

GRANT INSERT (game_id, room, seq, body), DELETE ON game.blackjack_event TO platform_app;

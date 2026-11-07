-- Live games (gid 305 Tài Xỉu Live, 306 Xóc Đĩa Live): the upstream round mirror the feed keeps
-- (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3, Pha B). V351: the Live lane's own number (block V350-V359), applies after every
-- number already on main by its stamp (20261108351000).
--
-- The feed (one process, the worker) records what the Dealer's upstream says: a round opens for betting (cmd 1955) and then
-- its physical result is known (cmd 1956). This table is the SOURCE OF TRUTH for the Dealer's result; our own game host
-- (Pha C) reads it to open its betting window and to SETTLE our players' bets against it. No money is here — our players'
-- bets and the settlement are ledger transactions (Pha C). We do NOT mirror the upstream's bet totals or viewer counts: our
-- players' money is our own.
--
-- The result is written ONCE (first write wins, result_raw was null): a second, differing result from upstream never
-- overwrites a result our settlement may already have paid out on (the feed logs the anomaly instead).

CREATE TABLE game.live_round (
    game_id         integer     NOT NULL,
    -- The upstream session id (sid). Unique within a game.
    session_id      bigint      NOT NULL,
    -- 1 betting open (seen at 1955/1950) · 2 result known (seen at 1956).
    phase           smallint    NOT NULL,
    -- The betting window as upstream timed it (epoch millis on the wire; stored as the instants).
    bet_open_at     timestamptz,
    bet_close_at    timestamptz,
    -- The betting window length upstream announced, in seconds (timeBet).
    time_bet        integer,
    -- The authoritative upstream result string: "345" (Tài Xỉu, three dice) or "3" (Xóc Đĩa, red-coin count). Null until 1956.
    result_raw      text,
    -- The parsed convenience form, each game its own shape: {"dice":[3,4,5],"sum":12} or {"reds":3}. Null until 1956.
    result          jsonb,
    -- The upstream's own bet-type result string (betTypeResult), kept verbatim for the admin view and reconciliation.
    bet_type_result text,
    -- The jackpot result string upstream sent with the round, if any.
    jackpot_raw     text,
    is_jackpot      boolean     NOT NULL DEFAULT false,
    dealer_name     text,
    first_seen_at   timestamptz NOT NULL DEFAULT clock_timestamp(),
    result_at       timestamptz,
    updated_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (game_id, session_id),
    CONSTRAINT ck_live_round_game CHECK (game_id IN (305, 306, 323)),
    CONSTRAINT ck_live_round_phase CHECK (phase IN (1, 2)),
    -- A result known (phase 2) has its raw string and the instant it arrived; an open round (phase 1) has neither.
    CONSTRAINT ck_live_round_result CHECK (((phase = 2) = (result_raw IS NOT NULL)) AND ((result_raw IS NOT NULL) = (result_at IS NOT NULL)))
);

-- The game host's live zone reads the newest rounds of a game; the admin view lists recent rounds.
CREATE INDEX ix_live_round_recent ON game.live_round (game_id, session_id DESC);

-- ---------------------------------------------------------------------------------------------------
-- Privileges. The worker's feed inserts a round and updates it to its result; the game host and the
-- backoffice read. This is a mirror, not a money ledger, so the feed may rewrite a round's state.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT, INSERT, UPDATE ON game.live_round TO platform_app;
GRANT SELECT ON game.live_round TO backoffice_app;

-- Live core lane, live-core-7 (docs/THIET-KE-LIVE.md §5.15): every Sunwin jackpot pop the feed saw on Tài Xỉu Live (305) or Xóc Đĩa Live
-- (306), whether our table had a round on it or anyone bet there — kept for ever, written once — for the clients' jackpot history (1963; the
-- owner's choice (b) of 13/11: "Sunwin's real pops, the ranking with virtual guests"). A pop is a Dealer round whose result and jackpot
-- result the game's own rules say pop (ILiveJackpotRules.PoppedGates, the rules our shares are paid by): the feed carries no "pop" frame of
-- its own (isJackpot is false and the 1956 winners empty on every round captured). The worker's recorder (LiveSunwinPopRecorder) writes it.
-- No money here: what our table shared on such a round is game.live_jackpot_pop (V389).
CREATE TABLE game.live_sunwin_pop (
    game_id     integer     NOT NULL,
    session_id  bigint      NOT NULL,
    -- When the database recorded the round's result (game.live_round.result_recorded_at): the pop's time.
    popped_at   timestamptz NOT NULL,
    -- When the Dealer's round opened betting, as upstream timed it (game.live_round.bet_open_at); null when the feed did not see it.
    opens_at    timestamptz,
    -- The jackpot that popped: the round's amount at result (1956), else the one it opened with (1955); null when the feed recorded neither.
    jackpot     bigint,
    result_raw  text        NOT NULL,
    jackpot_raw text        NOT NULL,
    -- The gates it popped on, by the game's rules.
    gates       smallint[]  NOT NULL,
    recorded_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- Newest first per game: this key's index, read backwards.
    PRIMARY KEY (game_id, session_id),
    CONSTRAINT fk_live_sunwin_pop_round FOREIGN KEY (game_id, session_id) REFERENCES game.live_round (game_id, session_id),
    CONSTRAINT ck_live_sunwin_pop_game CHECK (game_id IN (305, 306)),
    CONSTRAINT ck_live_sunwin_pop_gates CHECK (cardinality(gates) BETWEEN 1 AND 16),
    CONSTRAINT ck_live_sunwin_pop_jackpot CHECK (jackpot IS NULL OR jackpot BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_live_sunwin_pop_raws CHECK (length(result_raw) BETWEEN 1 AND 512 AND length(jackpot_raw) BETWEEN 1 AND 64)
);

-- Written once: the runtime role inserts (ON CONFLICT DO NOTHING) and reads, never updates or deletes.
GRANT SELECT, INSERT ON game.live_sunwin_pop TO platform_app;
GRANT SELECT ON game.live_sunwin_pop TO backoffice_app;

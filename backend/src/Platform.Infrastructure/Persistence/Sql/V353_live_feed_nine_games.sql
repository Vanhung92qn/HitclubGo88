-- Live core lane, C1 (docs/THIET-KE-LIVE.md §4.4): the upstream round mirror game.live_round takes the nine live games and keeps
-- its Dealer result written ONCE in the database itself, not only in the feed's WHERE. V353; it applies after V352 by its stamp
-- (20261112170000). No money here: our players' bets and their settlement are the money layer's (V354, §5).
--
-- The nine games (docs/THIET-KE-LIVE.md §1): Tài Xỉu Live 305 and Xóc Đĩa Live 306 (Sunwin type-1), and the seven C5 tables —
-- Rồng Hổ 320, Xóc Đĩa 321, Sicbo 322, Bầu Cua 323, Baccarat 324, Tài Xỉu Jackpot 327, Xóc Đĩa Jackpot 329 (C5GameOptions.All).
-- game_id stays integer (the owner's lead, 2026-11-12): this table is a mirror, not a money round; the money layer's own round table
-- is smallint like every money round table, and references this one across the two types (one btree operator family).

ALTER TABLE game.live_round DROP CONSTRAINT ck_live_round_game;
ALTER TABLE game.live_round
    ADD CONSTRAINT ck_live_round_game CHECK (game_id IN (305, 306, 320, 321, 322, 323, 324, 327, 329));

-- The round's id on the wire, when the upstream names it besides its number (C5: roundId "77784-<ms>", next to roundNumber, which
-- is session_id here). The feed keeps it as it first saw the round open; the game lanes echo it in the frames their clients read.
ALTER TABLE game.live_round ADD COLUMN round_key text;
ALTER TABLE game.live_round
    ADD CONSTRAINT ck_live_round_key CHECK (round_key IS NULL OR length(round_key) BETWEEN 1 AND 64);

-- When the database recorded the result (its own clock, clock_timestamp()), beside result_at (the feed's clock). The money layer
-- compares it with its own close (docs/THIET-KE-LIVE.md §5.6: a result recorded before our close voids the round).
ALTER TABLE game.live_round ADD COLUMN result_recorded_at timestamptz;
UPDATE game.live_round SET result_recorded_at = result_at WHERE result_raw IS NOT NULL;
ALTER TABLE game.live_round
    ADD CONSTRAINT ck_live_round_recorded CHECK ((result_raw IS NOT NULL) = (result_recorded_at IS NOT NULL));

-- The result is written ONCE (CLAUDE.md §3 rules 18, 20; docs/THIET-KE-LIVE.md §4.4). The feed's statements already skip a row
-- that has its result; this asserts it for every writer, platform_app included. Assert only — it raises, it changes nothing
-- (CLAUDE.md §3.3: a BEFORE trigger has no side effect).
CREATE FUNCTION game.live_round_assert_result_once() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.phase = 2
       AND (NEW.phase, NEW.result_raw, NEW.result, NEW.result_at, NEW.result_recorded_at, NEW.bet_type_result, NEW.jackpot_raw,
            NEW.is_jackpot, NEW.round_key)
           IS DISTINCT FROM
           (OLD.phase, OLD.result_raw, OLD.result, OLD.result_at, OLD.result_recorded_at, OLD.bet_type_result, OLD.jackpot_raw,
            OLD.is_jackpot, OLD.round_key) THEN
        RAISE EXCEPTION 'live round %/% already has its Dealer result: it is written once', OLD.game_id, OLD.session_id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_live_round_assert_result_once
    BEFORE UPDATE ON game.live_round
    FOR EACH ROW EXECUTE FUNCTION game.live_round_assert_result_once();

-- A differing result upstream sent for a round whose result was already recorded: kept as an anomaly, never applied, never paid on
-- (docs/THIET-KE-LIVE.md §5.6). One row per distinct differing result; a repeat counts.
CREATE TABLE game.live_round_conflict (
    game_id       integer     NOT NULL,
    session_id    bigint      NOT NULL,
    incoming_raw  text        NOT NULL,
    stored_raw    text        NOT NULL,
    first_seen_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    last_seen_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    seen          integer     NOT NULL DEFAULT 1,
    PRIMARY KEY (game_id, session_id, incoming_raw),
    CONSTRAINT fk_live_round_conflict_round FOREIGN KEY (game_id, session_id) REFERENCES game.live_round (game_id, session_id),
    CONSTRAINT ck_live_round_conflict_raw CHECK (length(incoming_raw) BETWEEN 1 AND 512 AND length(stored_raw) BETWEEN 1 AND 512),
    CONSTRAINT ck_live_round_conflict_differs CHECK (incoming_raw <> stored_raw),
    CONSTRAINT ck_live_round_conflict_seen CHECK (seen >= 1 AND last_seen_at >= first_seen_at)
);

-- The video tickets the broker keeps (C3a): the nine games, and 316 kept from V351.
ALTER TABLE game.live_video_token DROP CONSTRAINT ck_live_video_token_game;
ALTER TABLE game.live_video_token
    ADD CONSTRAINT ck_live_video_token_game CHECK (game_id IN (305, 306, 316, 320, 321, 322, 323, 324, 327, 329));

-- ---------------------------------------------------------------------------------------------------
-- Privileges. The worker's feed records a conflict and counts its repeats; the backoffice reads it.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT, INSERT ON game.live_round_conflict TO platform_app;
GRANT UPDATE (last_seen_at, seen) ON game.live_round_conflict TO platform_app;
GRANT SELECT ON game.live_round_conflict TO backoffice_app;

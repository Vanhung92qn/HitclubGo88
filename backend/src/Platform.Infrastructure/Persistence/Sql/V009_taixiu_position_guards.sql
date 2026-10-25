-- Tài Xỉu: a round's positions and bets follow their round, and a stored outcome is written once
-- (review P5.6 round 1, finding M-2; docs/THIET-KE-P5.md §4.6, §10.1).
--
-- V006's header says of a round with dice that "its dice and outcome never change once drawn (same trigger)". That
-- trigger is on game.round: it keeps the dice, `matched` and the close time. What each PLAYER was told when the round
-- closed — game.round_player.(refund, payout, rake) and game.bet.refund — was kept by the code alone: the runtime role's
-- column privileges let it rewrite them in any round status, and a rewrite that kept the round's sums was paid by the
-- settlement and passed the reconciler. This file makes it structure, for every role, the owner included:
--   * a position or a bet is inserted, and changed, only while its round is open (status 1)       (statement triggers)
--   * so an outcome is written only while its round is still open: the close writes it before the last statement of
--     its transaction moves the round to closed (TaiXiuRoundStore.CloseAsync)
--   * an outcome is written once: a position or a bet that has it never changes again              (row triggers)
--   * a position never changes its round, player, side or the time of its first bet; a bet nothing but its refund
--                                                                                                 (row triggers)
--
-- Assert-only (CLAUDE.md §8): the triggers decide nothing and write nothing. The statement triggers read the round FOR
-- SHARE — the lock a bet batch takes on it — so that what they saw still holds when their transaction commits: a
-- statement that slips in beside a close waits for it, and is then refused.
--
-- Cost. The round is looked up ONCE per statement, however many rows the statement writes (a bet batch writes up to 256
-- bets in a statement, a close every bet of the round). The row triggers look nothing up: they compare the old row with
-- the new one. Comparing them in a statement trigger instead, by joining its two transition tables, was measured and
-- dropped: those tables have no index, the planner joins them by nested loop when it expects few rows, and plpgsql keeps
-- the plan of a small statement for a large one — a 50,000-row statement after ten one-row statements in the same
-- session did not finish in five minutes (PostgreSQL 18.6). Forced to hash, the join cost the same as the row triggers.
-- Measured through the store on the local test cluster, before → after this file: a batch of one bet 7.8 → 8.2 ms, of
-- 256 bets 84.9 → 88.2 ms; the close of a round holding 46,080 bets 0.94 → 1.02 s.
--
-- What the triggers cannot tell is WHICH transaction writes the outcome of an open round. An outcome written before the
-- close makes the close's own write a second one, which is refused: the round then stands still, reported by the
-- reconciler (GameKeepsItsSchedule), rather than pay a number the close did not compute.
-- Not covered: DELETE and TRUNCATE (the runtime role has neither privilege on these tables), and game.round_side.
-- Tests rewrite these rows on purpose as the owner with SET LOCAL session_replication_role = replica, which only a
-- superuser can set.

-- ---------------------------------------------------------------------------------------------------
-- Every statement that inserts or updates positions or bets: all their rounds are open. One function for the four
-- triggers — each names its new rows `written`, and both tables have the round_id it reads.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    -- An array, not a join with the transition table: the round is always found through its key.
    FOR seen IN
        SELECT r.id, r.status
          FROM game.round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_round_player_assert_insert_open
    AFTER INSERT ON game.round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.assert_written_while_round_open();

CREATE TRIGGER trg_round_player_assert_update_open
    AFTER UPDATE ON game.round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.assert_written_while_round_open();

CREATE TRIGGER trg_bet_assert_insert_open
    AFTER INSERT ON game.bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.assert_written_while_round_open();

CREATE TRIGGER trg_bet_assert_update_open
    AFTER UPDATE ON game.bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.assert_written_while_round_open();

-- ---------------------------------------------------------------------------------------------------
-- Every updated position: what identifies it never changes, and once its outcome is stored nothing does. BEFORE, and
-- without any effect of its own (CLAUDE.md §3.3): it only compares the row with what would replace it.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.round_player_assert_change() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.side, NEW.placed_at)
       IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.side, OLD.placed_at) THEN
        RAISE EXCEPTION 'position of player % in round % keeps its round, player, side and the time of its first bet',
                        OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    -- The three outcome columns are NULL together or not at all (ck_round_player_outcome).
    IF OLD.refund IS NOT NULL AND NEW IS DISTINCT FROM OLD THEN
        RAISE EXCEPTION 'position of player % in round % has its outcome stored: nothing in it changes any more',
                        OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_round_player_assert_change
    BEFORE UPDATE ON game.round_player
    FOR EACH ROW EXECUTE FUNCTION game.round_player_assert_change();

-- Every updated bet: nothing of it changes but its refund, and that once.
CREATE FUNCTION game.bet_assert_change() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.request_id, NEW.round_id, NEW.player_id, NEW.login_id, NEW.side, NEW.amount, NEW.placed_at)
       IS DISTINCT FROM
       (OLD.id, OLD.request_id, OLD.round_id, OLD.player_id, OLD.login_id, OLD.side, OLD.amount, OLD.placed_at) THEN
        RAISE EXCEPTION 'bet % of round %: nothing of a bet changes but its refund', OLD.id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.refund IS NOT NULL AND NEW.refund IS DISTINCT FROM OLD.refund THEN
        RAISE EXCEPTION 'bet % of round % has its refund stored: it does not change any more', OLD.id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_bet_assert_change
    BEFORE UPDATE ON game.bet
    FOR EACH ROW EXECUTE FUNCTION game.bet_assert_change();

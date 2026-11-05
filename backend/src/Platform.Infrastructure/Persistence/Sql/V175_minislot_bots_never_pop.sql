-- V175: a bot never pops a mini slot's jackpot (owner, 2026-11-05: "Không cho bot nổ luôn, admin set là user đang quay là được
-- rồi, bot chỉ lâu lâu quay để hũ tăng"). A bot's spin takes no order and draws again a draw that would pop (SpinChooser,
-- SlotSpinStore); here the operator's order is for players only:
--   * game.admin_order_slot_spin, replaced (its owner, result_setter, stays): a bot's name finds no player.
--   * an order waiting for a bot, from before, is cancelled: no bot spin would ever apply it.
-- Live-safe: a function replaced, a column grant, an update of the few rows waiting for a bot.

CREATE OR REPLACE FUNCTION game.admin_order_slot_spin(p_game_id smallint, p_username text, p_symbols smallint[], p_by text) RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    player bigint;
    placed bigint;
BEGIN
    -- Players only: a bot (kind 2) never pops, so no order is ever a bot's.
    SELECT p.id INTO player FROM identity.player AS p WHERE p.username = p_username AND p.kind <> 2;
    IF NOT FOUND THEN
        RETURN NULL;
    END IF;

    -- A spin that holds the waiting order is let finish: it applies it, and this one then waits for the next spin.
    UPDATE game.slot_force AS f SET status = 3 WHERE f.game_id = p_game_id AND f.player_id = player AND f.status = 1;
    -- Two orders at once: the later waits for the earlier at the index, and takes its place.
    INSERT INTO game.slot_force (game_id, player_id, symbols, created_by)
    VALUES (p_game_id, player, p_symbols, p_by)
    ON CONFLICT (game_id, player_id) WHERE status = 1
    DO UPDATE SET symbols = EXCLUDED.symbols, created_by = EXCLUDED.created_by, created_at = clock_timestamp()
    RETURNING id INTO placed;
    RETURN placed;
END
$$;

GRANT SELECT (kind) ON identity.player TO result_setter;

UPDATE game.slot_force AS f
   SET status = 3
  FROM identity.player AS p
 WHERE p.id = f.player_id AND p.kind = 2 AND f.status = 1;

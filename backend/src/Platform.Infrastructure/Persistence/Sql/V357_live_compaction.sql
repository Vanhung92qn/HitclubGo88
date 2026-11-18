-- Live core lane, C2.5b (docs/THIET-KE-LIVE.md §5.10): P7b for the live games' rounds - reference kind 32, escrow kind 73, one
-- money layer for the nine games (V356). A round's ledger transactions all name it (reference 32, the round's id): each bet batch
-- (bet, 20) moves main accounts into the round's escrow, its settlement (settle, 21) the escrow to the players, the rake account
-- and the house, its refund (void, 22) the escrow back to the main accounts. An ended round's escrow is empty.
--   * report.round_positions: a player's position of a settled (3) or voided (4) round - its stake; settled, what came back
--     (returned, after the rake the player bore, on the win part alone) against it; voided, the stake back.
--   * ledger.compactable_rounds, ledger.overdue_rounds: settled and voided rounds, the game's newest round kept (as Chắn's).
--   * ledger.compact_rounds: kind 32 asked, its escrow kind 73; the round's bets, its positions and the round itself counted,
--     recorded in rows_deleted and deleted - bets first (a bet names its position), then positions, then the round - exactly as
--     counted, or LDG08. The Dealer's round (game.live_round, the feed's mirror) stays: it is not money, and the history of
--     the table reads it.
--   * ledger.sweep_orphan_escrows: an empty escrow of kind 73 whose round does not exist goes too.
--
-- Rebuilt on the newest definitions on the lane's base (origin/main 4bead235): V341's round_positions, compactable_rounds,
-- overdue_rounds and sweep_orphan_escrows (V341_banca_compaction.sql) and V345's compact_rounds (V345_banca_cannon.sql), copied
-- whole, with only the live rounds' branches added. Its EF stamp (20261112172000) is after every one of theirs: applied last, it
-- carries every branch. A later migration that replaces these starts from THESE definitions; a lane merged beside this one
-- rebuilds the chain on the newest (whoever merges does, at the merge).
--
-- report.round_positions reads the rounds and the positions, and the admin boards read it through report.player_lifetime as
-- admin_board_reader (V140): that role reads the columns it needs too. Neither role reads a bet, a login or a result.
--
-- Live: a CHECK widened on a table of a few rows, an index on a table the closed games keep empty, grants, functions replaced.

ALTER TABLE ledger.compaction_batch
    DROP CONSTRAINT ck_compaction_batch_kind,
    ADD CONSTRAINT ck_compaction_batch_kind CHECK (reference_kind IN (2, 3, 5, 6, 7, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 25, 26, 28, 29, 30, 32));

-- What the statistics and ledger.compactable_rounds read: the ended rounds by when they ended.
CREATE INDEX ix_live_bet_round_ended ON game.live_bet_round ((coalesce(settled_at, voided_at))) WHERE status IN (3, 4);

-- Exactly the columns the five functions read.
GRANT SELECT (id, game_id, status, settled_at, voided_at), DELETE ON game.live_bet_round TO ledger_compactor;
GRANT SELECT (round_id, player_id, stake, returned, rake), DELETE ON game.live_bet_player TO ledger_compactor;
GRANT SELECT (round_id), DELETE ON game.live_bet TO ledger_compactor;

GRANT SELECT (id, game_id, status, settled_at, voided_at) ON game.live_bet_round TO admin_board_reader;
GRANT SELECT (round_id, player_id, stake, returned, rake) ON game.live_bet_player TO admin_board_reader;

CREATE OR REPLACE FUNCTION report.round_positions(p_from timestamptz, p_until timestamptz, p_players bigint[] DEFAULT NULL)
    RETURNS TABLE (player_id bigint, game_id smallint, reference_kind smallint, round_id bigint, ended_at timestamptz,
                   rounds integer, voided_rounds integer, staked bigint, voided bigint, refunded bigint,
                   won bigint, lost bigint, rake bigint, table_stake bigint)
    LANGUAGE sql
    STABLE
AS $$
    -- Tài Xỉu: settled 3 (refund + payout came back), voided 4 (the stake came back).
    SELECT p.player_id, r.game_id, 2::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           p.stake,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           CASE WHEN r.status = 3 THEN p.refund ELSE 0 END,
           greatest(n.net, 0), greatest(-n.net, 0),
           CASE WHEN r.status = 3 THEN p.rake ELSE 0 END,
           0::bigint
      FROM game.round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN p.refund + p.payout - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Sicbo: settled 3 (returned came back), voided 4 (the stake came back); no rake.
    SELECT p.player_id, r.game_id, 5::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           p.stake,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.sicbo_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.sicbo_round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN p.returned - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Xoc Dia (V023): settled 3 (returned came back), voided 4 (the stake came back); no rake.
    SELECT p.player_id, r.game_id, 6::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           p.stake,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.xocdia_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.xocdia_round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN p.returned - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Bau Cua (V021): settled 3 (returned came back), voided 4 (the stake came back); no rake.
    SELECT p.player_id, r.game_id, 7::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           p.stake,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.baucua_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.baucua_round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN p.returned - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Rong Ho (V100): settled 3 (returned came back - a tie's refunds included), voided 4 (the stake came back); no rake.
    SELECT p.player_id, r.game_id, 12::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           p.stake,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.rongho_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.rongho_round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN p.returned - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Roulette (V190): settled 3 (returned came back), voided 4 (the stake came back); no rake. What a player cancelled went in
    -- and came back at once: staked counts it, refunded names it, the net is the live stake's. A player left with no stake
    -- plays no round. A settled position with no stake has no result, hence the coalesce.
    SELECT p.player_id, r.game_id, 17::smallint, r.id, e.ended_at,
           (r.status = 3 AND p.stake > 0)::integer, (r.status = 4 AND p.stake > 0)::integer,
           p.stake + p.cancelled,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           p.cancelled,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.roulette_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.roulette_round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN coalesce(p.returned, 0) - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Xeng (V250): settled 3 (returned came back), voided 4 (the stake came back); no rake (as Baccarat's).
    SELECT p.player_id, r.game_id, 22::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           p.stake,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.xeng_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.xeng_round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN p.returned - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Sun Rong (V230): settled 3 (returned came back), voided 4 (the stake came back); no rake.
    SELECT p.player_id, r.game_id, 20::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           p.stake,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.sunrong_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.sunrong_round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN p.returned - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Qilin (V290): settled 3 (returned came back), voided 4 (the stake came back); no rake.
    SELECT p.player_id, r.game_id, 26::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           p.stake,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.qilin_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.qilin_round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN p.returned - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Xi Dach (V260): settled 4, voided 6 (the stake came back); no rake. An empty round (5) has no position. The settlement nets
    -- what came back with what a double loss asked on top into one leg, returned - extra_paid: staked counts what that leg took
    -- beyond the stake, what came back is the leg when it credits - the main account's own debits and credits of the round.
    SELECT p.player_id, r.game_id, 23::smallint, r.id, e.ended_at,
           (r.status = 4)::integer, (r.status = 6)::integer,
           p.stake + CASE WHEN r.status = 4 THEN greatest(p.extra_paid - p.returned, 0) ELSE 0 END,
           CASE WHEN r.status = 6 THEN p.stake ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.xidach_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.xidach_round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 4 THEN p.returned - p.extra_paid - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (4, 6)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Cờ Úp (V330): settled 3, voided 4 (each player's ten stakes came back). A round holds ten stakes of each of its two players -
    -- the most either may lose, card games' hold: staked - from its start to its settlement; settled, each got back ten stakes and its
    -- net - the gainer the amount less the rake (the rake is the gainer's), the other minus the amount, nothing when nobody gains -
    -- in one leg of its own. The table's stake is the wager (table_stake, as a card game's).
    SELECT s.player_id, r.game_id, 29::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           10 * r.stake,
           CASE WHEN r.status = 4 THEN 10 * r.stake ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           CASE WHEN r.status = 3 AND r.gainer = s.side THEN r.rake ELSE 0 END,
           CASE WHEN r.status = 3 THEN r.stake ELSE 0 END
      FROM game.coup_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
     CROSS JOIN LATERAL (VALUES (1::smallint, r.red_player), (2::smallint, r.black_player)) AS s(side, player_id)
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 AND r.gainer = s.side THEN r.amount - r.rake
                                     WHEN r.status = 3 AND r.gainer IS NOT NULL THEN -r.amount
                                     ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR s.player_id = ANY (p_players))
    UNION ALL
    -- Baccarat (V150): settled 3 (returned came back - a tie's Player and Banker refunds included), voided 4 (the stake came back); no rake.
    SELECT p.player_id, r.game_id, 11::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           p.stake,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.baccarat_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.baccarat_round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN p.returned - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Trên Dưới (V180): a session that ended: stopped 2 (its credit came back), lost 3 (nothing did); what its third ace paid came
    -- back too. No void, no rake.
    SELECT s.player_id, s.game_id, 16::smallint, s.id, s.ended_at,
           1::integer, 0::integer,
           s.stake,
           0::bigint,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.trenduoi_session AS s
     CROSS JOIN LATERAL (SELECT CASE WHEN s.status = 2 THEN s.credit ELSE 0 END + coalesce(s.jackpot_won, 0) - s.stake AS net) AS n
     WHERE s.status IN (2, 3)
       AND s.ended_at >= p_from AND s.ended_at < p_until
       AND (p_players IS NULL OR s.player_id = ANY (p_players))
    UNION ALL
    -- Blackjack (V160): settled 6, voided 8. returned holds everything that came back to the player over the round — a pair bet at the deal,
    -- a surrender, even money, the settlement, a void's refund — so what it won or lost is that against everything it staked, in both; no rake.
    SELECT p.player_id, r.game_id, 14::smallint, r.id, e.ended_at,
           (r.status = 6)::integer, (r.status = 8)::integer,
           p.stake,
           CASE WHEN r.status = 8 THEN least(p.returned, p.stake) ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.blackjack_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.blackjack_round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT p.returned - p.stake AS net) AS n
     WHERE r.status IN (6, 8)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Lô Đề (V130): a player's tickets of a draw are its position — settled 3 (what they got back came back), voided 4 (what
    -- they cost came back); no rake. Draws without a ticket have no position. Joined and grouped, so that a call for some
    -- players starts from their tickets (ix_lode_ticket_player) — never one probe per draw of the window (review of V131).
    SELECT t.player_id, d.game_id, 13::smallint, d.id, e.ended_at,
           (d.status = 3)::integer, (d.status = 4)::integer,
           sum(t.cost)::bigint,
           (CASE WHEN d.status = 4 THEN sum(t.cost) ELSE 0 END)::bigint,
           0::bigint,
           greatest(CASE WHEN d.status = 3 THEN sum(coalesce(t.returned, 0)) - sum(t.cost) ELSE 0 END, 0)::bigint,
           greatest(CASE WHEN d.status = 3 THEN sum(t.cost) - sum(coalesce(t.returned, 0)) ELSE 0 END, 0)::bigint,
           0::bigint,
           0::bigint
      FROM game.lode_draw AS d
     CROSS JOIN LATERAL (SELECT coalesce(d.settled_at, d.voided_at) AS ended_at) AS e
      JOIN game.lode_ticket AS t ON t.draw_id = d.id
     WHERE d.status IN (3, 4)
       AND coalesce(d.settled_at, d.voided_at) >= p_from AND coalesce(d.settled_at, d.voided_at) < p_until
       AND (p_players IS NULL OR t.player_id = ANY (p_players))
     GROUP BY d.id, t.player_id, e.ended_at
    UNION ALL
    -- Mini slots (V170): a spin is ended the moment it is written. Its one transaction nets the player's main account, so
    -- the position is what that account actually moved: "staked" is what left it, "won" what came to it. Won less lost is
    -- right; turnover is on game.slot_spin.total_bet, while its row lasts. A big slot's free spin (V220) left nothing of the
    -- account - the house bet in its place - and a bonus round paid into it with the spin.
    SELECT s.player_id, s.game_id, 15::smallint, s.id, s.created_at,
           1, 0,
           greatest(n.net, 0)::bigint,
           0::bigint,
           0::bigint,
           greatest(-n.net, 0)::bigint, greatest(n.net, 0)::bigint,
           0::bigint,
           0::bigint
      FROM game.slot_spin AS s
     CROSS JOIN LATERAL (SELECT CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END - s.won - s.bonus_won - s.jackpot_won AS net) AS n
     WHERE s.created_at >= p_from AND s.created_at < p_until
       AND (p_players IS NULL OR s.player_id = ANY (p_players))
    UNION ALL
    -- The cc30 slot family (V280): a finished session. Its paid spin is one transaction that nets the player's main account (the
    -- bet out, what that spin paid in) and its later steps only pay in: "staked" is what left the account, won less lost the
    -- session's net - all it paid less its bet (the mini slots' rule, V170). No void, no rake; turnover is on
    -- game.cc30_slot_session.total_bet, while its row lasts.
    SELECT s.player_id, s.game_id, 25::smallint, s.id, s.finished_at,
           1::integer, 0::integer,
           greatest(s.total_bet - f.won - f.jackpot_won - f.boost, 0)::bigint,
           0::bigint,
           0::bigint,
           greatest(s.won - s.total_bet, 0)::bigint, greatest(s.total_bet - s.won, 0)::bigint,
           0::bigint,
           0::bigint
      FROM game.cc30_slot_session AS s
      JOIN game.cc30_slot_step AS f ON f.session_id = s.id AND f.version = 1
     WHERE s.status = 2
       AND s.finished_at >= p_from AND s.finished_at < p_until
       AND (p_players IS NULL OR s.player_id = ANY (p_players))
    UNION ALL
    -- Bắn Cá (V340): a closed session. Its buy-in and its top-ups left the main account for the session's escrow (kind 72)
    -- and its close paid the escrow back: "staked" is what left the account, won less lost the session's net - what came
    -- back less what went in. Its bullets moved only the escrow and the house, inside the session. No void, no rake; the
    -- bullets' turnover is on game.banca_session.staked, while its row lasts.
    SELECT s.player_id, s.game_id, 30::smallint, s.id, s.closed_at,
           1::integer, 0::integer,
           s.buy_in + s.top_ups,
           0::bigint,
           0::bigint,
           greatest(s.cashed_out - s.buy_in - s.top_ups, 0)::bigint, greatest(s.buy_in + s.top_ups - s.cashed_out, 0)::bigint,
           0::bigint,
           0::bigint
      FROM game.banca_session AS s
     WHERE s.status = 2
       AND s.closed_at >= p_from AND s.closed_at < p_until
       AND (p_players IS NULL OR s.player_id = ANY (p_players))
    UNION ALL
    -- The big slots' X2 (V220): a gamble that ended - collected 3 (its credit came back), lost 4 (nothing did). Its win left the
    -- main account at its first pick and its credit came back at its collect, in transactions of their own: staked is the win
    -- gambled, what came back is the credit. No void, no rake.
    SELECT g.player_id, g.game_id, 19::smallint, g.id, g.ended_at,
           1::integer, 0::integer,
           g.base,
           0::bigint,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.slot_gamble AS g
     CROSS JOIN LATERAL (SELECT CASE WHEN g.status = 3 THEN g.credit ELSE 0 END - g.base AS net) AS n
     WHERE g.status IN (3, 4)
       AND g.ended_at >= p_from AND g.ended_at < p_until
       AND (p_players IS NULL OR g.player_id = ANY (p_players))
    UNION ALL
    -- Aviator (V200): a player's bets of a round are its position - joined and grouped as Lo De's tickets. Settled 3 or voided 4:
    -- a cashed-out bet's net is what it won less its stake, a lost one's is its stake, a refunded one came back whole (voided) -
    -- a flight voided in the air keeps the cash-outs it had. No rake.
    SELECT b.player_id, r.game_id, 18::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           sum(b.stake)::bigint,
           coalesce(sum(b.stake) FILTER (WHERE b.status = 4), 0)::bigint,
           0::bigint,
           greatest(coalesce(sum(b.won - b.stake) FILTER (WHERE b.status = 2), 0) - coalesce(sum(b.stake) FILTER (WHERE b.status = 3), 0), 0)::bigint,
           greatest(coalesce(sum(b.stake) FILTER (WHERE b.status = 3), 0) - coalesce(sum(b.won - b.stake) FILTER (WHERE b.status = 2), 0), 0)::bigint,
           0::bigint,
           0::bigint
      FROM game.aviator_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.aviator_bet AS b ON b.round_id = r.id
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR b.player_id = ANY (p_players))
     GROUP BY r.id, b.player_id, e.ended_at
    UNION ALL
    -- Keno (V240): settled 3 (returned came back - side bets and tickets alike), voided 4 (the stake came back); no rake, no
    -- cancel. A settled round wrote every position's result.
    SELECT p.player_id, r.game_id, 21::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           p.stake,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.keno_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.keno_round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN p.returned - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Chắn (V320): settled 2 (the hold and the net came back, the net after the seat's rake), voided 3 (the hold came back).
    SELECT s.player_id, r.game_id, 28::smallint, r.id, e.ended_at,
           (r.status = 2)::integer, (r.status = 3)::integer,
           s.hold,
           CASE WHEN r.status = 3 THEN s.hold ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           CASE WHEN r.status = 2 THEN s.rake ELSE 0 END,
           CASE WHEN r.status = 2 THEN r.stake ELSE 0 END
      FROM game.chan_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.chan_round_seat AS s ON s.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 2 THEN s.net ELSE 0 END AS net) AS n
     WHERE r.status IN (2, 3)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR s.player_id = ANY (p_players))
    UNION ALL
    -- Live (V356): the nine livestream games' one money layer. Settled 3 (returned came back - after the rake the player bore,
    -- on the win part alone), voided 4 (the stake came back).
    SELECT p.player_id, r.game_id, 32::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           p.stake,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           CASE WHEN r.status = 3 THEN p.rake ELSE 0 END,
           0::bigint
      FROM game.live_bet_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.live_bet_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN p.returned - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Card games of the hold-per-round model (V050): settled 2 (hold + net came back, the net after the seat's rake),
    -- voided 3 (the hold came back). The table stack's rounds are not here.
    SELECT s.player_id, r.game_id, 3::smallint, r.id, r.ended_at,
           (r.status = 2)::integer, (r.status = 3)::integer,
           s.hold,
           CASE WHEN r.status = 3 THEN s.hold ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           CASE WHEN r.status = 2 THEN s.rake ELSE 0 END,
           CASE WHEN r.status = 2 THEN r.stake ELSE 0 END
      FROM game.card_round AS r
      JOIN game.card_round_seat AS s ON s.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 2 THEN s.net ELSE 0 END AS net) AS n
     WHERE r.status IN (2, 3) AND r.money_model = 1
       AND r.ended_at >= p_from AND r.ended_at < p_until
       AND (p_players IS NULL OR s.player_id = ANY (p_players))
$$;


CREATE OR REPLACE FUNCTION ledger.compactable_rounds(p_limit timestamptz)
    RETURNS TABLE (reference_kind smallint, round_id bigint, ended_at timestamptz)
    LANGUAGE sql
    STABLE
AS $$
    WITH lim AS (SELECT p_limit AS until),
    newest_round AS (SELECT n.game_id, max(n.sid) AS sid FROM game.round AS n GROUP BY n.game_id),
    newest_sicbo AS (SELECT n.game_id, max(n.gn) AS gn FROM game.sicbo_round AS n GROUP BY n.game_id),
    newest_xocdia AS (SELECT n.game_id, n.room, max(n.gn) AS gn FROM game.xocdia_round AS n GROUP BY n.game_id, n.room),
    newest_baucua AS (SELECT n.game_id, max(n.gn) AS gn FROM game.baucua_round AS n GROUP BY n.game_id),
    newest_rongho AS (SELECT n.game_id, max(n.gn) AS gn FROM game.rongho_round AS n GROUP BY n.game_id),
    newest_baccarat AS (SELECT n.game_id, max(n.gn) AS gn FROM game.baccarat_round AS n GROUP BY n.game_id),
    newest_blackjack AS (SELECT n.game_id, max(n.gn) AS gn FROM game.blackjack_round AS n GROUP BY n.game_id),
    newest_trenduoi AS (SELECT n.game_id, max(n.id) AS id FROM game.trenduoi_session AS n GROUP BY n.game_id),
    newest_roulette AS (SELECT n.game_id, max(n.gn) AS gn FROM game.roulette_round AS n GROUP BY n.game_id),
    newest_aviator AS (SELECT n.game_id, max(n.gn) AS gn FROM game.aviator_round AS n GROUP BY n.game_id),
    newest_xeng AS (SELECT n.game_id, max(n.gn) AS gn FROM game.xeng_round AS n GROUP BY n.game_id),
    newest_sunrong AS (SELECT n.game_id, max(n.gn) AS gn FROM game.sunrong_round AS n GROUP BY n.game_id),
    newest_xidach AS (SELECT n.game_id, max(n.gn) AS gn FROM game.xidach_round AS n GROUP BY n.game_id),
    newest_qilin AS (SELECT n.game_id, max(n.gn) AS gn FROM game.qilin_round AS n GROUP BY n.game_id),
    newest_coup AS (SELECT n.game_id, max(n.gn) AS gn FROM game.coup_round AS n GROUP BY n.game_id),
    newest_keno AS (SELECT n.game_id, max(n.gn) AS gn FROM game.keno_round AS n GROUP BY n.game_id),
    newest_lode AS (SELECT n.game_id, n.stream, max(n.id) AS id FROM game.lode_draw AS n GROUP BY n.game_id, n.stream),
    newest_slot AS (SELECT n.game_id, max(n.id) AS id FROM game.slot_spin AS n GROUP BY n.game_id),
    newest_gamble AS (SELECT n.game_id, max(n.id) AS id FROM game.slot_gamble AS n GROUP BY n.game_id),
    newest_cc30slot AS (SELECT n.game_id, max(n.id) AS id FROM game.cc30_slot_session AS n GROUP BY n.game_id),
    newest_chan AS (SELECT n.game_id, max(n.id) AS id FROM game.chan_round AS n GROUP BY n.game_id),
    newest_banca AS (SELECT n.game_id, max(n.id) AS id FROM game.banca_session AS n GROUP BY n.game_id),
    newest_live AS (SELECT n.game_id, max(n.id) AS id FROM game.live_bet_round AS n GROUP BY n.game_id),
    newest_card AS (SELECT n.game_id, max(n.id) AS id FROM game.card_round AS n GROUP BY n.game_id)
    SELECT 2::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.round AS r
      JOIN newest_round AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.sid < m.sid
    UNION ALL
    SELECT 5::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.sicbo_round AS r
      JOIN newest_sicbo AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 6::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.xocdia_round AS r
      JOIN newest_xocdia AS m ON m.game_id = r.game_id AND m.room = r.room
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 7::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.baucua_round AS r
      JOIN newest_baucua AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 12::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.rongho_round AS r
      JOIN newest_rongho AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 11::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.baccarat_round AS r
      JOIN newest_baccarat AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 14::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.blackjack_round AS r
      JOIN newest_blackjack AS m ON m.game_id = r.game_id
     WHERE r.status IN (6, 8) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 16::smallint, r.id, r.ended_at
      FROM lim, game.trenduoi_session AS r
      JOIN newest_trenduoi AS m ON m.game_id = r.game_id
     WHERE r.status IN (2, 3) AND r.ended_at < lim.until AND r.id < m.id
        UNION ALL
    SELECT 17::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.roulette_round AS r
      JOIN newest_roulette AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 18::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.aviator_round AS r
      JOIN newest_aviator AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 22::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.xeng_round AS r
      JOIN newest_xeng AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 20::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.sunrong_round AS r
      JOIN newest_sunrong AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 23::smallint, r.id, coalesce(r.settled_at, r.voided_at, r.ends_at)
      FROM lim, game.xidach_round AS r
      JOIN newest_xidach AS m ON m.game_id = r.game_id
     WHERE r.status IN (4, 5, 6) AND coalesce(r.settled_at, r.voided_at, r.ends_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 26::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.qilin_round AS r
      JOIN newest_qilin AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 29::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.coup_round AS r
      JOIN newest_coup AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 21::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.keno_round AS r
      JOIN newest_keno AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 13::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.lode_draw AS r
      JOIN newest_lode AS m ON m.game_id = r.game_id AND m.stream = r.stream
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.id < m.id
    UNION ALL
    SELECT 15::smallint, r.id, r.created_at
      FROM lim, game.slot_spin AS r
      JOIN newest_slot AS m ON m.game_id = r.game_id
     WHERE r.created_at < lim.until AND r.id < m.id
    UNION ALL
    SELECT 19::smallint, r.id, r.ended_at
      FROM lim, game.slot_gamble AS r
      JOIN newest_gamble AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND r.ended_at < lim.until AND r.id < m.id
    UNION ALL
    SELECT 25::smallint, r.id, r.finished_at
      FROM lim, game.cc30_slot_session AS r
      JOIN newest_cc30slot AS m ON m.game_id = r.game_id
     WHERE r.status = 2 AND r.finished_at < lim.until AND r.id < m.id
    UNION ALL
    SELECT 28::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.chan_round AS r
      JOIN newest_chan AS m ON m.game_id = r.game_id
     WHERE r.status IN (2, 3) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.id < m.id
    UNION ALL
    SELECT 30::smallint, r.id, r.closed_at
      FROM lim, game.banca_session AS r
      JOIN newest_banca AS m ON m.game_id = r.game_id
     WHERE r.status = 2 AND r.closed_at < lim.until AND r.id < m.id
    UNION ALL
    SELECT 32::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.live_bet_round AS r
      JOIN newest_live AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.id < m.id
    UNION ALL
    SELECT 3::smallint, r.id, r.ended_at
      FROM lim, game.card_round AS r
      JOIN newest_card AS m ON m.game_id = r.game_id
     WHERE r.status IN (2, 3) AND r.money_model = 1 AND r.ended_at < lim.until AND r.id < m.id
$$;


CREATE OR REPLACE FUNCTION ledger.overdue_rounds(p_limit timestamptz)
    RETURNS TABLE (reference_kind smallint, round_id bigint, ended_at timestamptz)
    LANGUAGE sql
    STABLE
AS $$
    WITH ended AS (
        SELECT 2::smallint AS kind, r.game_id, 0::smallint AS part, r.sid AS rank, r.id, coalesce(r.settled_at, r.voided_at) AS ended_at
          FROM game.round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 5::smallint, r.game_id, 0::smallint, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.sicbo_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 6::smallint, r.game_id, r.room, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.xocdia_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 7::smallint, r.game_id, 0::smallint, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.baucua_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 12::smallint, r.game_id, 0::smallint, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.rongho_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 11::smallint, r.game_id, 0::smallint, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.baccarat_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 15::smallint, r.game_id, 0::smallint, r.id, r.id, r.created_at
          FROM game.slot_spin AS r
         WHERE r.created_at < p_limit
        UNION ALL
        SELECT 19::smallint, r.game_id, 0::smallint, r.id, r.id, r.ended_at
          FROM game.slot_gamble AS r
         WHERE r.status IN (3, 4) AND r.ended_at < p_limit
        UNION ALL
        SELECT 16::smallint, r.game_id, 0::smallint, r.id, r.id, r.ended_at
          FROM game.trenduoi_session AS r
         WHERE r.status IN (2, 3) AND r.ended_at < p_limit
        UNION ALL
        SELECT 25::smallint, r.game_id, 0::smallint, r.id, r.id, r.finished_at
          FROM game.cc30_slot_session AS r
         WHERE r.status = 2 AND r.finished_at < p_limit
        UNION ALL
        SELECT 30::smallint, r.game_id, 0::smallint, r.id, r.id, r.closed_at
          FROM game.banca_session AS r
         WHERE r.status = 2 AND r.closed_at < p_limit
        UNION ALL
        SELECT 17::smallint, r.game_id, 0::smallint, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.roulette_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 18::smallint, r.game_id, 0::smallint, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.aviator_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 22::smallint, r.game_id, 0::smallint, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.xeng_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 20::smallint, r.game_id, 0::smallint, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.sunrong_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 23::smallint, r.game_id, 0::smallint, r.gn, r.id, coalesce(r.settled_at, r.voided_at, r.ends_at)
          FROM game.xidach_round AS r
         WHERE r.status IN (4, 5, 6) AND coalesce(r.settled_at, r.voided_at, r.ends_at) < p_limit
        UNION ALL
        SELECT 26::smallint, r.game_id, 0::smallint, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.qilin_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 29::smallint, r.game_id, 0::smallint, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.coup_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 21::smallint, r.game_id, 0::smallint, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.keno_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 14::smallint, r.game_id, 0::smallint, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.blackjack_round AS r
         WHERE r.status IN (6, 8) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 28::smallint, r.game_id, 0::smallint, r.id, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.chan_round AS r
         WHERE r.status IN (2, 3) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 32::smallint, r.game_id, 0::smallint, r.id, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.live_bet_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 3::smallint, r.game_id, 0::smallint, r.id, r.id, r.ended_at
          FROM game.card_round AS r
         WHERE r.status IN (2, 3) AND r.money_model = 1 AND r.ended_at < p_limit
    ), last AS (
        SELECT e.kind, e.game_id, e.part, max(e.rank) AS rank FROM ended AS e GROUP BY e.kind, e.game_id, e.part
    )
    SELECT e.kind, e.id, e.ended_at
      FROM ended AS e
      JOIN last AS l ON l.kind = e.kind AND l.game_id = e.game_id AND l.part = e.part
     WHERE e.rank < l.rank
    UNION ALL
    -- Lô Đề: its streams and stations are text, not a part's number — the same rule, written on its own.
    SELECT 13::smallint, d.id, coalesce(d.settled_at, d.voided_at)
      FROM game.lode_draw AS d
     WHERE d.status IN (3, 4) AND coalesce(d.settled_at, d.voided_at) < p_limit
       AND EXISTS (SELECT 1
                     FROM game.lode_draw AS n
                    WHERE n.game_id = d.game_id AND n.stream = d.stream AND n.id > d.id
                      AND n.status IN (3, 4) AND coalesce(n.settled_at, n.voided_at) < p_limit)
$$;


CREATE OR REPLACE FUNCTION ledger.compact_rounds(p_run bigint, p_reference_kind smallint, p_round_ids bigint[])
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    run            ledger.compaction_run;
    asked          integer := coalesce(cardinality(p_round_ids), 0);
    allowed        integer;
    escrow_kind    smallint := CASE p_reference_kind WHEN 2 THEN 20 WHEN 5 THEN 21 WHEN 6 THEN 22 WHEN 7 THEN 23 WHEN 12 THEN 25 WHEN 13 THEN 26 WHEN 16 THEN 29 WHEN 11 THEN 24 WHEN 14 THEN 27 WHEN 17 THEN 60 WHEN 18 THEN 61 WHEN 19 THEN 62 WHEN 20 THEN 63 WHEN 21 THEN 64 WHEN 22 THEN 65 WHEN 26 THEN 68 WHEN 23 THEN 66 WHEN 28 THEN 70 WHEN 29 THEN 71 WHEN 30 THEN 72 WHEN 32 THEN 73 END;
    bad_escrow     bigint;
    bad            record;
    n_transactions integer;
    n_entries      integer;
    n_escrow_entries integer;
    n_escrows      integer;
    first_round    bigint;
    last_round     bigint;
    ended_from     timestamptz;
    ended_until    timestamptz;
    game_rows      jsonb;
    batch          bigint;
    imbalance      numeric;
    recorded       bigint;
    deleted        integer;
    counted        integer;
    game_table     text;
BEGIN
    SELECT * INTO run FROM ledger.compaction_run AS r WHERE r.id = p_run FOR UPDATE;
    IF NOT FOUND OR run.finished_at IS NOT NULL THEN
        RAISE EXCEPTION 'compaction run % is not open', p_run USING ERRCODE = 'LDG07';
    END IF;

    IF p_reference_kind NOT IN (2, 3, 5, 6, 7, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 25, 26, 28, 29, 30, 32) OR asked NOT BETWEEN 1 AND 10000
       OR (SELECT count(DISTINCT x) FROM unnest(p_round_ids) AS x) <> asked THEN
        RAISE EXCEPTION 'a batch is 1 to 10000 distinct rounds of kind 2, 3, 5, 6, 7, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 25, 26, 28, 29, 30 or 32 (asked: % of kind %)', asked, p_reference_kind
            USING ERRCODE = 'LDG07';
    END IF;

    -- Every round asked is compactable now — or nothing is done.
    SELECT count(*), min(c.round_id), max(c.round_id), min(c.ended_at), max(c.ended_at)
      INTO allowed, first_round, last_round, ended_from, ended_until
      FROM ledger.compactable_rounds(ledger.compaction_limit(run.cutoff)) AS c
     WHERE c.reference_kind = p_reference_kind AND c.round_id = ANY (p_round_ids);
    IF allowed <> asked THEN
        RAISE EXCEPTION 'batch of run %: % of the % rounds of kind % asked may not be compacted (not ended, not before the limit %, or the newest of their game)',
                        p_run, asked - allowed, asked, p_reference_kind, ledger.compaction_limit(run.cutoff)
            USING ERRCODE = 'LDG08';
    END IF;

    -- A round's escrow goes with it only empty, and only with every entry it ever had among the batch's.
    IF escrow_kind IS NOT NULL THEN
        SELECT a.id INTO bad_escrow
          FROM ledger.account AS a
         WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids)
           AND (a.balance <> 0
                OR EXISTS (SELECT 1
                             FROM ledger.entry AS e
                             JOIN ledger.transaction AS t ON t.id = e.transaction_id
                            WHERE e.account_id = a.id
                              -- coalesce: a transaction with no reference must count as another's, not vanish in a NULL.
                              AND NOT coalesce(t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids), false)))
         LIMIT 1;
        IF FOUND THEN
            RAISE EXCEPTION 'batch of run %: the escrow account % of its rounds is not empty, or has entries of other transactions', p_run, bad_escrow
                USING ERRCODE = 'LDG08';
        END IF;
    END IF;

    -- Coins minted against a round never go with it: minting stays recognisable (V002, coin_issue).
    SELECT t.reference_id AS round_id, t.id AS transaction_id INTO bad
      FROM ledger.transaction AS t
      JOIN ledger.entry AS e ON e.transaction_id = t.id
      JOIN ledger.account AS a ON a.id = e.account_id
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids) AND a.kind = 90
     ORDER BY t.reference_id, t.id
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: round % has ledger transaction % with an entry on coin_issuance — coins minted against a round are never compacted; nothing is compacted',
                        p_run, bad.round_id, bad.transaction_id
            USING ERRCODE = 'LDG08';
    END IF;

    -- Only the kinds a round of this kind posts: a bet, a settlement and a void (Tài Xỉu, Sicbo); a hold, a settlement and
    -- a void (card games, Chắn). Anything else that names the round is not the round's to take with it.
    SELECT t.reference_id AS round_id, t.id AS transaction_id, t.kind INTO bad
      FROM ledger.transaction AS t
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids)
       AND t.kind <> ALL (CASE p_reference_kind WHEN 3 THEN ARRAY[23, 21, 22] WHEN 28 THEN ARRAY[23, 21, 22] ELSE ARRAY[20, 21, 22] END::smallint[])
     ORDER BY t.reference_id, t.id
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: round % has ledger transaction % of kind %, which a round of reference kind % never posts; nothing is compacted',
                        p_run, bad.round_id, bad.transaction_id, bad.kind, p_reference_kind
            USING ERRCODE = 'LDG08';
    END IF;

    -- Each player's main account moved exactly as the batch's positions say, game by game: debited what it staked,
    -- credited what came back (staked + won - lost) — the identity N3 checks over the compacted part, checked here
    -- while the rows to judge by are still there. A batch that passes this can never turn N3 red.
    SELECT x.* INTO bad
      FROM (
        WITH posted AS (
            SELECT a.owner_id AS player_id, g.game_id,
                   coalesce(sum(-e.amount) FILTER (WHERE e.amount < 0), 0) AS debited,
                   coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0) AS credited,
                   array_agg(DISTINCT t.reference_id ORDER BY t.reference_id) AS rounds
              FROM ledger.transaction AS t
              JOIN (SELECT r.id, r.game_id FROM game.round AS r WHERE p_reference_kind = 2 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.sicbo_round AS r WHERE p_reference_kind = 5 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.xocdia_round AS r WHERE p_reference_kind = 6 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.baucua_round AS r WHERE p_reference_kind = 7 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.rongho_round AS r WHERE p_reference_kind = 12 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.baccarat_round AS r WHERE p_reference_kind = 11 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.blackjack_round AS r WHERE p_reference_kind = 14 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.trenduoi_session AS r WHERE p_reference_kind = 16 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.roulette_round AS r WHERE p_reference_kind = 17 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.aviator_round AS r WHERE p_reference_kind = 18 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.xeng_round AS r WHERE p_reference_kind = 22 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.sunrong_round AS r WHERE p_reference_kind = 20 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.xidach_round AS r WHERE p_reference_kind = 23 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.qilin_round AS r WHERE p_reference_kind = 26 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.coup_round AS r WHERE p_reference_kind = 29 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.keno_round AS r WHERE p_reference_kind = 21 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.lode_draw AS r WHERE p_reference_kind = 13 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.slot_spin AS r WHERE p_reference_kind = 15 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.slot_gamble AS r WHERE p_reference_kind = 19 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.cc30_slot_session AS r WHERE p_reference_kind = 25 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.chan_round AS r WHERE p_reference_kind = 28 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.banca_session AS r WHERE p_reference_kind = 30 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.live_bet_round AS r WHERE p_reference_kind = 32 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.card_round AS r WHERE p_reference_kind = 3 AND r.id = ANY (p_round_ids)) AS g
                ON g.id = t.reference_id
              JOIN ledger.entry AS e ON e.transaction_id = t.id
              JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = 1
             WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids)
             GROUP BY a.owner_id, g.game_id
        ), said AS (
            SELECT p.player_id, p.game_id, sum(p.staked) AS staked, sum(p.staked + p.won - p.lost) AS returned,
                   array_agg(DISTINCT p.round_id ORDER BY p.round_id) AS rounds
              FROM report.round_positions('-infinity'::timestamptz, 'infinity'::timestamptz) AS p
             WHERE p.reference_kind = p_reference_kind AND p.round_id = ANY (p_round_ids)
             GROUP BY p.player_id, p.game_id
        )
        SELECT coalesce(o.player_id, s.player_id) AS player_id, coalesce(o.game_id, s.game_id) AS game_id,
               array_to_string(coalesce(o.rounds, s.rounds), ', ') AS rounds,
               coalesce(o.debited, 0) AS debited, coalesce(o.credited, 0) AS credited,
               coalesce(s.staked, 0) AS staked, coalesce(s.returned, 0) AS returned
          FROM posted AS o
          FULL JOIN said AS s ON s.player_id = o.player_id AND s.game_id = o.game_id
         WHERE coalesce(o.debited, 0) <> coalesce(s.staked, 0) OR coalesce(o.credited, 0) <> coalesce(s.returned, 0)
         ORDER BY 1, 2
         LIMIT 1) AS x;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: player %, game %, round(s) %: the rounds'' ledger transactions debited its main account % and credited it %, its positions say % staked and % returned — the money did not move as the rows say; nothing is compacted',
                        p_run, bad.player_id, bad.game_id, bad.rounds, bad.debited, bad.credited, bad.staked, bad.returned
            USING ERRCODE = 'LDG08';
    END IF;

    -- What will go, counted before anything goes.
    SELECT count(*) INTO n_transactions
      FROM ledger.transaction AS t
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);

    SELECT count(*), count(*) FILTER (WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids))
      INTO n_entries, n_escrow_entries
      FROM ledger.transaction AS t
      JOIN ledger.entry AS e ON e.transaction_id = t.id
      JOIN ledger.account AS a ON a.id = e.account_id
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);

    SELECT count(*) INTO n_escrows
      FROM ledger.account AS a
     WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids);

    IF p_reference_kind = 2 THEN
        SELECT jsonb_build_object(
                   'game.bet',          (SELECT count(*) FROM game.bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.round_player', (SELECT count(*) FROM game.round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.round_side',   (SELECT count(*) FROM game.round_side AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.crowd_chunk',  (SELECT count(*) FROM game.crowd_chunk AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 5 THEN
        SELECT jsonb_build_object(
                   'game.sicbo_bet',          (SELECT count(*) FROM game.sicbo_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round_gate',   (SELECT count(*) FROM game.sicbo_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round_player', (SELECT count(*) FROM game.sicbo_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 7 THEN
        SELECT jsonb_build_object(
                   'game.baucua_bet',          (SELECT count(*) FROM game.baucua_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baucua_round_gate',   (SELECT count(*) FROM game.baucua_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baucua_round_player', (SELECT count(*) FROM game.baucua_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baucua_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 12 THEN
        SELECT jsonb_build_object(
                   'game.rongho_bet',          (SELECT count(*) FROM game.rongho_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.rongho_round_gate',   (SELECT count(*) FROM game.rongho_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.rongho_round_player', (SELECT count(*) FROM game.rongho_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.rongho_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 17 THEN
        SELECT jsonb_build_object(
                   'game.roulette_bet',          (SELECT count(*) FROM game.roulette_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_cancel',       (SELECT count(*) FROM game.roulette_cancel AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_round_gate',   (SELECT count(*) FROM game.roulette_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_round_player', (SELECT count(*) FROM game.roulette_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 11 THEN
        SELECT jsonb_build_object(
                   'game.baccarat_bet',          (SELECT count(*) FROM game.baccarat_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baccarat_round_gate',   (SELECT count(*) FROM game.baccarat_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baccarat_round_player', (SELECT count(*) FROM game.baccarat_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baccarat_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 14 THEN
        SELECT jsonb_build_object(
                   'game.blackjack_hand',         (SELECT count(*) FROM game.blackjack_hand AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.blackjack_pair_bet',     (SELECT count(*) FROM game.blackjack_pair_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.blackjack_round_player', (SELECT count(*) FROM game.blackjack_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.blackjack_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 16 THEN
        SELECT jsonb_build_object(
                   'game.trenduoi_result_override', (SELECT count(*) FROM game.trenduoi_result_override AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.trenduoi_step',            (SELECT count(*) FROM game.trenduoi_step AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.trenduoi_session',         asked)
          INTO game_rows;
    ELSIF p_reference_kind = 18 THEN
        SELECT jsonb_build_object(
                   'game.aviator_bet',   (SELECT count(*) FROM game.aviator_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.aviator_round', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 22 THEN
        SELECT jsonb_build_object(
                   'game.xeng_bet',          (SELECT count(*) FROM game.xeng_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xeng_round_gate',   (SELECT count(*) FROM game.xeng_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xeng_round_player', (SELECT count(*) FROM game.xeng_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xeng_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 20 THEN
        SELECT jsonb_build_object(
                   'game.sunrong_bet',          (SELECT count(*) FROM game.sunrong_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sunrong_round_gate',   (SELECT count(*) FROM game.sunrong_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sunrong_round_player', (SELECT count(*) FROM game.sunrong_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sunrong_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 23 THEN
        SELECT jsonb_build_object(
                   'game.xidach_bet',          (SELECT count(*) FROM game.xidach_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_guest_bet',    (SELECT count(*) FROM game.xidach_guest_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_move',         (SELECT count(*) FROM game.xidach_move AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_hand',         (SELECT count(*) FROM game.xidach_hand AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_round_player', (SELECT count(*) FROM game.xidach_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 26 THEN
        SELECT jsonb_build_object(
                   'game.qilin_bet',          (SELECT count(*) FROM game.qilin_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.qilin_round_gate',   (SELECT count(*) FROM game.qilin_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.qilin_round_player', (SELECT count(*) FROM game.qilin_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.qilin_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 29 THEN
        SELECT jsonb_build_object(
                   'game.coup_move',  (SELECT count(*) FROM game.coup_move AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.coup_round', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 21 THEN
        SELECT jsonb_build_object(
                   'game.keno_bet',          (SELECT count(*) FROM game.keno_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_ticket',       (SELECT count(*) FROM game.keno_ticket AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_round_gate',   (SELECT count(*) FROM game.keno_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_round_player', (SELECT count(*) FROM game.keno_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 13 THEN
        SELECT jsonb_build_object(
                   'game.lode_ticket', (SELECT count(*) FROM game.lode_ticket AS x WHERE x.draw_id = ANY (p_round_ids)),
                   'game.lode_draw',   asked)
          INTO game_rows;
    ELSIF p_reference_kind = 15 THEN
        SELECT jsonb_build_object('game.slot_spin', asked) INTO game_rows;
    ELSIF p_reference_kind = 19 THEN
        SELECT jsonb_build_object(
                   'game.slot_gamble_step', (SELECT count(*) FROM game.slot_gamble_step AS x WHERE x.gamble_id = ANY (p_round_ids)),
                   'game.slot_gamble',      asked)
          INTO game_rows;
    ELSIF p_reference_kind = 25 THEN
        SELECT jsonb_build_object(
                   'game.cc30_slot_force',   (SELECT count(*) FROM game.cc30_slot_force AS x WHERE x.applied_session_id = ANY (p_round_ids)),
                   'game.cc30_slot_step',    (SELECT count(*) FROM game.cc30_slot_step AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.cc30_slot_session', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 28 THEN
        SELECT jsonb_build_object(
                   'game.chan_move',       (SELECT count(*) FROM game.chan_move AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.chan_steer',      (SELECT count(*) FROM game.chan_steer AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.chan_round_seat', (SELECT count(*) FROM game.chan_round_seat AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.chan_round',      asked)
          INTO game_rows;
    ELSIF p_reference_kind = 30 THEN
        SELECT jsonb_build_object(
                   'game.banca_kill',    (SELECT count(*) FROM game.banca_kill AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_award',   (SELECT count(*) FROM game.banca_award AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_pop',     (SELECT count(*) FROM game.banca_pop AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_cannon_shot', (SELECT count(*) FROM game.banca_cannon_shot AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_cannon',  (SELECT count(*) FROM game.banca_cannon AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_bullet',  (SELECT count(*) FROM game.banca_bullet AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_batch',   (SELECT count(*) FROM game.banca_batch AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_session', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 32 THEN
        SELECT jsonb_build_object(
                   'game.live_bet',        (SELECT count(*) FROM game.live_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.live_bet_player', (SELECT count(*) FROM game.live_bet_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.live_bet_round',  asked)
          INTO game_rows;
    ELSIF p_reference_kind = 6 THEN
        SELECT jsonb_build_object(
                   'game.xocdia_bet',          (SELECT count(*) FROM game.xocdia_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xocdia_round_gate',   (SELECT count(*) FROM game.xocdia_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xocdia_round_player', (SELECT count(*) FROM game.xocdia_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xocdia_round',        asked)
          INTO game_rows;
    ELSE
        SELECT jsonb_build_object(
                   'game.card_round_seat', (SELECT count(*) FROM game.card_round_seat AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.card_round',      asked)
          INTO game_rows;
    END IF;

    INSERT INTO ledger.compaction_batch (run_id, reference_kind, rounds, first_round_id, last_round_id, ended_from, ended_until,
                                         transactions, entries, escrow_entries, escrows, rows_deleted)
    VALUES (p_run, p_reference_kind, asked, first_round, last_round, ended_from, ended_until,
            n_transactions, n_entries, n_escrow_entries, n_escrows, game_rows)
    RETURNING id INTO batch;

    -- What leaves each account, per game: the record that keeps balance = compacted + remaining entries.
    INSERT INTO ledger.compaction_account (batch_id, account_id, game_id, debited, credited, entries, first_seq, last_seq)
    SELECT batch, e.account_id, g.game_id,
           coalesce(sum(-e.amount) FILTER (WHERE e.amount < 0), 0),
           coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0),
           count(*), min(e.account_seq), max(e.account_seq)
      FROM ledger.transaction AS t
      JOIN (SELECT r.id, r.game_id FROM game.round AS r WHERE p_reference_kind = 2 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.sicbo_round AS r WHERE p_reference_kind = 5 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.xocdia_round AS r WHERE p_reference_kind = 6 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.baucua_round AS r WHERE p_reference_kind = 7 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.rongho_round AS r WHERE p_reference_kind = 12 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.baccarat_round AS r WHERE p_reference_kind = 11 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.blackjack_round AS r WHERE p_reference_kind = 14 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.trenduoi_session AS r WHERE p_reference_kind = 16 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.roulette_round AS r WHERE p_reference_kind = 17 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.aviator_round AS r WHERE p_reference_kind = 18 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.xeng_round AS r WHERE p_reference_kind = 22 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.sunrong_round AS r WHERE p_reference_kind = 20 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.xidach_round AS r WHERE p_reference_kind = 23 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.qilin_round AS r WHERE p_reference_kind = 26 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.coup_round AS r WHERE p_reference_kind = 29 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.keno_round AS r WHERE p_reference_kind = 21 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.lode_draw AS r WHERE p_reference_kind = 13 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.slot_spin AS r WHERE p_reference_kind = 15 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.slot_gamble AS r WHERE p_reference_kind = 19 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.cc30_slot_session AS r WHERE p_reference_kind = 25 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.chan_round AS r WHERE p_reference_kind = 28 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.banca_session AS r WHERE p_reference_kind = 30 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.live_bet_round AS r WHERE p_reference_kind = 32 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.card_round AS r WHERE p_reference_kind = 3 AND r.id = ANY (p_round_ids)) AS g
        ON g.id = t.reference_id
      JOIN ledger.entry AS e ON e.transaction_id = t.id
      JOIN ledger.account AS a ON a.id = e.account_id
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids)
       AND NOT (a.kind IS NOT DISTINCT FROM escrow_kind AND a.owner_id = ANY (p_round_ids))
     GROUP BY e.account_id, g.game_id;

    -- Whole transactions sum to zero and every escrow that goes is empty: what is recorded sums to zero too.
    SELECT coalesce(sum(c.credited - c.debited), 0), coalesce(sum(c.entries), 0)
      INTO imbalance, recorded
      FROM ledger.compaction_account AS c
     WHERE c.batch_id = batch;
    IF imbalance <> 0 OR recorded + n_escrow_entries <> n_entries THEN
        RAISE EXCEPTION 'batch % of run %: what it records sums to % (entries recorded % + escrow % of %)',
                        batch, p_run, imbalance, recorded, n_escrow_entries, n_entries
            USING ERRCODE = 'LDG08';
    END IF;

    -- Then it goes: the game's rows (children first), the ledger's, the escrows, the rounds. Each delete removes
    -- exactly what was counted.
    FOR game_table, counted IN
        SELECT k, v::integer
          FROM jsonb_each_text(game_rows) AS j(k, v)
         ORDER BY CASE k WHEN 'game.bet' THEN 1 WHEN 'game.sicbo_bet' THEN 1 WHEN 'game.card_round_seat' THEN 1
                         WHEN 'game.baucua_bet' THEN 1 WHEN 'game.xocdia_bet' THEN 1 WHEN 'game.rongho_bet' THEN 1
                         WHEN 'game.baccarat_bet' THEN 1
                         WHEN 'game.blackjack_hand' THEN 1 WHEN 'game.blackjack_pair_bet' THEN 1
                         WHEN 'game.blackjack_round_player' THEN 3
                         WHEN 'game.roulette_bet' THEN 1 WHEN 'game.roulette_cancel' THEN 2 WHEN 'game.roulette_round_gate' THEN 3 WHEN 'game.roulette_round_player' THEN 4
                         WHEN 'game.aviator_bet' THEN 1
                         WHEN 'game.xeng_bet' THEN 1 WHEN 'game.xeng_round_gate' THEN 2 WHEN 'game.xeng_round_player' THEN 3
                         WHEN 'game.sunrong_bet' THEN 1 WHEN 'game.sunrong_round_gate' THEN 2 WHEN 'game.sunrong_round_player' THEN 3
                         WHEN 'game.xidach_bet' THEN 1 WHEN 'game.xidach_guest_bet' THEN 1 WHEN 'game.xidach_move' THEN 1 WHEN 'game.xidach_hand' THEN 1 WHEN 'game.xidach_round_player' THEN 2
                         WHEN 'game.chan_move' THEN 1 WHEN 'game.chan_round_seat' THEN 1 WHEN 'game.chan_steer' THEN 1
                         WHEN 'game.qilin_bet' THEN 1 WHEN 'game.qilin_round_gate' THEN 2 WHEN 'game.qilin_round_player' THEN 3
                         WHEN 'game.coup_move' THEN 1
                         WHEN 'game.keno_bet' THEN 1 WHEN 'game.keno_ticket' THEN 2 WHEN 'game.keno_round_gate' THEN 3 WHEN 'game.keno_round_player' THEN 4
                         WHEN 'game.lode_ticket' THEN 1
                         WHEN 'game.cc30_slot_force' THEN 1 WHEN 'game.cc30_slot_step' THEN 2
                         WHEN 'game.banca_kill' THEN 1 WHEN 'game.banca_award' THEN 1 WHEN 'game.banca_cannon_shot' THEN 2 WHEN 'game.banca_cannon' THEN 3
                         WHEN 'game.banca_pop' THEN 4 WHEN 'game.banca_bullet' THEN 5 WHEN 'game.banca_batch' THEN 6
                         WHEN 'game.round_player' THEN 2 WHEN 'game.sicbo_round_gate' THEN 2 WHEN 'game.baucua_round_gate' THEN 2 WHEN 'game.xocdia_round_gate' THEN 2 WHEN 'game.rongho_round_gate' THEN 2 WHEN 'game.baccarat_round_gate' THEN 2
                         WHEN 'game.round_side' THEN 3 WHEN 'game.sicbo_round_player' THEN 3 WHEN 'game.baucua_round_player' THEN 3 WHEN 'game.xocdia_round_player' THEN 3 WHEN 'game.rongho_round_player' THEN 3 WHEN 'game.baccarat_round_player' THEN 3
                         WHEN 'game.live_bet' THEN 1 WHEN 'game.live_bet_player' THEN 2
                         WHEN 'game.crowd_chunk' THEN 4
                         ELSE 9 END
    LOOP
        IF game_table IN ('game.round', 'game.sicbo_round', 'game.baucua_round', 'game.xocdia_round', 'game.rongho_round', 'game.lode_draw', 'game.baccarat_round', 'game.blackjack_round', 'game.slot_spin', 'game.trenduoi_session', 'game.roulette_round', 'game.aviator_round', 'game.slot_gamble', 'game.keno_round', 'game.xeng_round', 'game.sunrong_round', 'game.qilin_round', 'game.coup_round', 'game.xidach_round', 'game.cc30_slot_session', 'game.chan_round', 'game.banca_session', 'game.live_bet_round', 'game.card_round') THEN
            CONTINUE;  -- the rounds go last, after the ledger
        END IF;

        -- A Lô Đề ticket names its draw by draw_id, Trên Dưới's rows, a cc30 slot's steps and a Bắn Cá session's catches, awards,
        -- frog guns and their shots, pops, bullets and batches their session by session_id, a cc30 slot's applied orders theirs by applied_session_id, an X2's picks their
        -- gamble by gamble_id; every other child its round by round_id.
        EXECUTE format('DELETE FROM %s AS x WHERE x.%I = ANY ($1)', game_table,
                       CASE game_table WHEN 'game.lode_ticket' THEN 'draw_id' WHEN 'game.trenduoi_step' THEN 'session_id' WHEN 'game.trenduoi_result_override' THEN 'session_id' WHEN 'game.slot_gamble_step' THEN 'gamble_id' WHEN 'game.cc30_slot_step' THEN 'session_id' WHEN 'game.cc30_slot_force' THEN 'applied_session_id' WHEN 'game.banca_kill' THEN 'session_id' WHEN 'game.banca_award' THEN 'session_id' WHEN 'game.banca_pop' THEN 'session_id' WHEN 'game.banca_cannon_shot' THEN 'session_id' WHEN 'game.banca_cannon' THEN 'session_id' WHEN 'game.banca_bullet' THEN 'session_id' WHEN 'game.banca_batch' THEN 'session_id' ELSE 'round_id' END)
            USING p_round_ids;
        GET DIAGNOSTICS deleted = ROW_COUNT;
        IF deleted <> counted THEN
            RAISE EXCEPTION 'batch % of run %: % rows of % deleted, % counted', batch, p_run, deleted, game_table, counted
                USING ERRCODE = 'LDG08';
        END IF;
    END LOOP;

    DELETE FROM ledger.entry AS e
     USING ledger.transaction AS t
     WHERE e.transaction_id = t.id AND t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> n_entries THEN
        RAISE EXCEPTION 'batch % of run %: % entries deleted, % counted', batch, p_run, deleted, n_entries USING ERRCODE = 'LDG08';
    END IF;

    DELETE FROM ledger.transaction AS t WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> n_transactions THEN
        RAISE EXCEPTION 'batch % of run %: % transactions deleted, % counted', batch, p_run, deleted, n_transactions USING ERRCODE = 'LDG08';
    END IF;

    IF escrow_kind IS NOT NULL THEN
        DELETE FROM ledger.account AS a WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids);
        GET DIAGNOSTICS deleted = ROW_COUNT;
        IF deleted <> n_escrows THEN
            RAISE EXCEPTION 'batch % of run %: % escrow accounts deleted, % counted', batch, p_run, deleted, n_escrows USING ERRCODE = 'LDG08';
        END IF;
    END IF;

    IF p_reference_kind = 2 THEN
        DELETE FROM game.round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 5 THEN
        DELETE FROM game.sicbo_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 7 THEN
        DELETE FROM game.baucua_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 6 THEN
        DELETE FROM game.xocdia_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 12 THEN
        DELETE FROM game.rongho_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 17 THEN
        DELETE FROM game.roulette_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 11 THEN
        DELETE FROM game.baccarat_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 14 THEN
        DELETE FROM game.blackjack_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 16 THEN
        DELETE FROM game.trenduoi_session AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 18 THEN
        DELETE FROM game.aviator_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 22 THEN
        DELETE FROM game.xeng_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 20 THEN
        DELETE FROM game.sunrong_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 23 THEN
        DELETE FROM game.xidach_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 26 THEN
        DELETE FROM game.qilin_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 29 THEN
        DELETE FROM game.coup_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 21 THEN
        DELETE FROM game.keno_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 13 THEN
        DELETE FROM game.lode_draw AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 15 THEN
        DELETE FROM game.slot_spin AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 25 THEN
        DELETE FROM game.cc30_slot_session AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 19 THEN
        DELETE FROM game.slot_gamble AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 28 THEN
        DELETE FROM game.chan_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 30 THEN
        DELETE FROM game.banca_session AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 32 THEN
        DELETE FROM game.live_bet_round AS r WHERE r.id = ANY (p_round_ids);
    ELSE
        -- Its hold's answer stays: the tombstone that refuses the round id to a hold sent again (THIET-KE-P7B §3).
        DELETE FROM game.card_round AS r WHERE r.id = ANY (p_round_ids);
    END IF;
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> asked THEN
        RAISE EXCEPTION 'batch % of run %: % rounds deleted, % asked', batch, p_run, deleted, asked USING ERRCODE = 'LDG08';
    END IF;

    RETURN batch;
END
$$;


CREATE OR REPLACE FUNCTION ledger.sweep_orphan_escrows()
    RETURNS integer
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    swept integer;
BEGIN
    DELETE FROM ledger.account AS a
     WHERE ((a.kind = 20 AND NOT EXISTS (SELECT 1 FROM game.round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 21 AND NOT EXISTS (SELECT 1 FROM game.sicbo_round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 23 AND NOT EXISTS (SELECT 1 FROM game.baucua_round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 22 AND NOT EXISTS (SELECT 1 FROM game.xocdia_round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 25 AND NOT EXISTS (SELECT 1 FROM game.rongho_round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 26 AND NOT EXISTS (SELECT 1 FROM game.lode_draw AS r WHERE r.id = a.owner_id))
            OR (a.kind = 24 AND NOT EXISTS (SELECT 1 FROM game.baccarat_round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 27 AND NOT EXISTS (SELECT 1 FROM game.blackjack_round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 29 AND NOT EXISTS (SELECT 1 FROM game.trenduoi_session AS r WHERE r.id = a.owner_id))
            OR (a.kind = 60 AND NOT EXISTS (SELECT 1 FROM game.roulette_round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 61 AND NOT EXISTS (SELECT 1 FROM game.aviator_round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 62 AND NOT EXISTS (SELECT 1 FROM game.slot_gamble AS r WHERE r.id = a.owner_id))
            OR (a.kind = 64 AND NOT EXISTS (SELECT 1 FROM game.keno_round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 65 AND NOT EXISTS (SELECT 1 FROM game.xeng_round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 63 AND NOT EXISTS (SELECT 1 FROM game.sunrong_round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 68 AND NOT EXISTS (SELECT 1 FROM game.qilin_round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 66 AND NOT EXISTS (SELECT 1 FROM game.xidach_round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 70 AND NOT EXISTS (SELECT 1 FROM game.chan_round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 71 AND NOT EXISTS (SELECT 1 FROM game.coup_round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 72 AND NOT EXISTS (SELECT 1 FROM game.banca_session AS r WHERE r.id = a.owner_id))
            OR (a.kind = 73 AND NOT EXISTS (SELECT 1 FROM game.live_bet_round AS r WHERE r.id = a.owner_id)))
       AND a.balance = 0 AND a.entry_seq = 0
       AND NOT EXISTS (SELECT 1 FROM ledger.entry AS e WHERE e.account_id = a.id);
    GET DIAGNOSTICS swept = ROW_COUNT;
    RETURN swept;
END
$$;

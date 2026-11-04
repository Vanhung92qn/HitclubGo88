-- The admin's own section for the card games (the owner, 2026-11-02: "Mục Riêng Dành Cho game Bài ... tất tần tật"; plan
-- approved 2026-11-03): what its pages read of the card tables, as read-only columns to backoffice_app — the tables and who
-- sits at them, every round with its record (the history replays it: the deal and every move), every seat of a round, the
-- table servers and their switches, the "báo quây" reports, the buy-ins. Nothing here writes: the section's actions (close a
-- table, void a stuck round, a game's switch) go through functions of their own, each audited. A seat's login address and
-- device stay out of it.

GRANT SELECT (id, game_id, host_slot, host_epoch, stake, seats, status, opened_at, closed_at, close_requested_at) ON game.card_table TO backoffice_app;

GRANT SELECT (id, table_id, game_id, host_slot, host_epoch, status, stake, hold, dealt, rake_bp, rules_version, parameters, held_at,
              ended_at, collected, rake, void_reason, quarantined_at, record_format, record, voided_by, void_note, money_model)
    ON game.card_round TO backoffice_app;

GRANT SELECT (round_id, seat, player_id, actor_kind, hold, net, rake, balance_after, turns, machine_turns, chips_after)
    ON game.card_round_seat TO backoffice_app;

GRANT SELECT (id, table_id, seat, player_id, seated_at, left_at) ON game.card_seat TO backoffice_app;

GRANT SELECT (slot, state, epoch, heartbeat_at, ready_at, retire_by, suspect_at) ON game.card_host TO backoffice_app;

GRANT SELECT ON game.card_host_switch, game.card_report TO backoffice_app;

GRANT SELECT (seat_row_id, n, applied, refusal, intent, answered_at) ON game.card_buy_in TO backoffice_app;

-- Tài Xỉu: when the lease was taken (review P5.6 round 1, findings D-3 and D-5; the owner's E7, docs/THIET-KE-P5.md §4.8).
--
-- E7: a round whose close NO DRIVER WAS PRESENT FOR is refunded whole, never played late; a driver that held the lease
-- when betting had to close closes the round, however late. "Was a driver present" used to be decided once, in the
-- driver's memory, on the host's clock, right after it took the lease: a single failed read at that moment and the next
-- turn closed a round its close had been missed for, and paid it.
--
-- The lease now carries the fact: acquired_at, the database's clock at the acquisition that set its epoch — never moved
-- by a renewal. The close of a round is refused under a lease acquired after that round's close time, and such a round
-- can be frozen as "missed" under that lease only (TaiXiuRoundStore.CloseAsync, FreezeMissedCloseAsync): the decision is
-- two columns compared in the statement, the same at every attempt, whoever asks.
-- (Later, review P5.6 round 4, D4-1 — no change of schema: an acquisition asked again by the holder id the row already
-- names, the lease unexpired, moves the epoch and KEEPS this stamp: TaiXiuRoundStore.TryAcquireLeaseAsync. Round 5,
-- D5-3: expired or not — as a renewal revives a lapsed lease nobody took.)
--
-- A lease already held when this runs keeps '-infinity': its holder counts as present for the round it is driving — it
-- is the driver that is running it.
ALTER TABLE game.lease ADD COLUMN acquired_at timestamptz NOT NULL DEFAULT '-infinity';

GRANT UPDATE (acquired_at) ON game.lease TO platform_app;

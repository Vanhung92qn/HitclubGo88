-- V558 (stamp 20261211120000): B5 of the operations upgrade (docs/THIET-KE-P7B.md §3) — the compaction's batches by kind and last id,
-- for the read a transaction that CREATES a slot spin (kind 15), an X2 gamble (19) or a cc30 session (25) makes once it wrote the row
-- (LedgerTransactionContext.CompactionReachedAsync).
--
-- Those three take their id from a sequence before the transaction and name their ledger key after the request (sl:spin:<request>,
-- sl:x2:start:<id>, cc30slot:<id>:1). Asked again after P7b compacted the row and its transaction, the request found its key free and
-- its row's unique keys gone: it was played a second time under its old id — a bet charged again and drawn anew, nobody asking for it.
-- Only an ended login stood in the way, by chance: a login lives thirty days, as long as P7b waits, and a bot's never ends. Now the
-- transaction refuses when a batch of its kind ends at its id or past it: a new id never is, every id P7b took being thirty days old.
--
-- The read runs in every such transaction — every spin of every slot, the bots' too — on a table that grows with each night's run (633
-- batches on 2026-12-12, a score a night): one probe of this index instead of a scan of the whole table.
--
-- Not while a compaction runs (as V509, V555, V557): the compactor's advisory lock, taken first, makes this wait for a run in progress and
-- refuses one that would start meanwhile, until this commits. Live-safe: the table is a few hundred rows, written once a night.
SELECT pg_advisory_xact_lock(4850180330788967473);

CREATE INDEX ix_compaction_batch_kind_last ON ledger.compaction_batch (reference_kind, last_round_id);

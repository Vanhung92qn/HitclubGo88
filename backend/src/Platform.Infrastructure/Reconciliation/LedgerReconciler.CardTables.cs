using Platform.Core.Ledger;
using Platform.Infrastructure.Tables;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// The card tables (docs/THIET-KE-P6.md §5.17; step P6.2b): every check reads the rows of game.card_* against the ledger's
// own entries, in the same read-only REPEATABLE READ snapshot as the ledger's checks — a hold, a settlement or a void
// commits its rows and its entries together, so a snapshot sees both or neither. Each names the round (or the player,
// or the sitting, or the ledger transaction) that breaks it, and says what the rows say against what the ledger posted.
//
// Two money models (docs/THIET-KE-VI-BAN.md §9). HOLD-PER-ROUND: a table stack holds exactly its player's live holds.
// THE TABLE STACK (card_round.money_model 2; a game's model in game.card_game): a stack holds the chips of its player's
// sitting, across rounds — explained by an open seat, a round that holds it, or a sitting just ended whose cash-out is
// the sweeper's (R1); a round posts no hold and no void, and its settlement moves chips between stacks (R2); an ended
// sitting pays back what it bought and won (R3). A stack is of the model of its player's LAST sitting (one seat per
// player at a time: V013 uq_card_seat_player) — the hold model's check is for the others (R4).
public sealed class CardTablesReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "CardTables";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.TableRound, LedgerReferenceKind.CardRakeCollection, LedgerReferenceKind.TableStackRound, LedgerReferenceKind.CardSeat], [AccountKind.PlayerTableStack, AccountKind.HouseRakePending]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.CardTableStackHoldsItsLiveHolds, CardTableStackSql),
        new SqlCheck(ReconciliationCheck.CardRoundPostsWhatItsRowsSay, CardRoundPostingsSql),
        new SqlCheck(ReconciliationCheck.CardRoundPostsWhatItsRowsSay, CardStackRoundPostingsSql),
        new SqlCheck(ReconciliationCheck.CardStackIsExplained, CardStackStrandedSql),
        new SqlCheck(ReconciliationCheck.CardSittingPaysBackItsChips, CardSittingPaidBackSql),
        new SqlCheck(ReconciliationCheck.CardStackMovesOnlyAtTheTables, CardStackMovesSql),
        new SqlCheck(ReconciliationCheck.CardSittingMovesItsPlayersOwnChips, CardSittingTransfersSql),
        new SqlCheck(ReconciliationCheck.CardRoundRowsAddUp, CardRoundRowsSql),
        new SqlCheck(ReconciliationCheck.CardRoundHasExactlyItsTransactions, CardRoundTransactionsSql),
        new SqlCheck(ReconciliationCheck.CardRakeIsAccountedFor, CardRakeSql),
        new SqlCheck(ReconciliationCheck.NoQuarantinedCardRound, CardRoundQuarantinedSql),
        new SqlCheck(ReconciliationCheck.NoCardRoundLeftInDoubt, CardRoundInDoubtSql),
        new SqlCheck(ReconciliationCheck.NoCardRoundOutlivesItsHost, CardRoundOutlivesItsHostSql),
    ];

    // The LAST sitting of player <player>, and the model its table stack is of: that of the sitting's game (none: the hold
    // model) — with the sitting's id, its table, its beginning and its end. Read for that one player along
    // ix_card_seat_player_sittings (player_id, id DESC): the last sittings of EVERY player, read to keep a few hundred, cost
    // 1.14 million buffers a check on production, in two checks a run (R1 and R4, 2026-11-25; docs/THIET-KE-VONG-DOI-DU-
    // LIEU.md §12, step 8c). The player is bounded from both sides, not equated, and the order names both columns: equated,
    // the player drops out of the order, and the planner may walk the primary key backward filtering on the player — every
    // newer sitting of everyone read to reach a stack stranded long ago (100,000 for one probe in the tests; production picks
    // the index today, on an estimate that can turn). Bounded, only that index gives the order without a sort.
    private static string LastSittingOf(string player) => $$"""
        SELECT s.id AS sitting, s.table_id, s.seated_at, s.left_at, coalesce(g.money_model, 1) AS model
          FROM game.card_seat AS s
          JOIN game.card_table AS t ON t.id = s.table_id
          LEFT JOIN game.card_game AS g ON g.game_id = t.game_id
         WHERE s.player_id >= {{player}} AND s.player_id <= {{player}}
         ORDER BY s.player_id, s.id DESC
         LIMIT 1
        """;

    // R4 — every table stack OF THE HOLD MODEL holds exactly the holds of its player's rounds of that model that are playing
    // or quarantined — both ways: money in a stack that no such round explains, and such a round whose hold is not in the
    // stack. "At least" is the brake's word inside a transaction; here it is "exactly" (the money a fault buried shows here
    // first). A stack whose player last sat at a table of the table stack is R1's.
    internal static readonly string CardTableStackSql = $$"""
        SELECT coalesce(a.owner_id, h.player_id),
               format('player %s: the table stack holds %s, and the rounds playing or quarantined hold %s of theirs (%s)',
                      coalesce(a.owner_id, h.player_id), coalesce(a.balance, 0), coalesce(h.held, 0), coalesce(h.rounds, 'no round')),
               count(*) OVER ()
          FROM (SELECT s.owner_id, s.balance FROM ledger.account AS s WHERE s.kind = {{(short)AccountKind.PlayerTableStack}}) AS a
          FULL JOIN (SELECT seat.player_id, sum(seat.hold) AS held, string_agg('round ' || r.id, ', ' ORDER BY r.id) AS rounds
                       FROM game.card_round AS r
                       JOIN game.card_round_seat AS seat ON seat.round_id = r.id
                      WHERE r.status IN ({{(short)CardRoundStatus.Playing}}, {{(short)CardRoundStatus.Quarantined}})
                        AND r.money_model = {{(short)CardMoneyModel.HoldPerRound}}
                      GROUP BY seat.player_id) AS h
                 ON h.player_id = a.owner_id
         WHERE coalesce(a.balance, 0) <> coalesce(h.held, 0)
           AND NOT EXISTS (SELECT 1 FROM ({{LastSittingOf("coalesce(a.owner_id, h.player_id)")}}) AS last
                            WHERE last.model = {{(short)CardMoneyModel.TableStack}})
         ORDER BY 1
         LIMIT $1
        """;

    // R1 — a table stack of the TABLE-STACK model is explained (B1). Its player's last sitting OPEN: the stack is EXACTLY
    // what that sitting bought and what its settled rounds gave it — no chip moves inside a round, and a buy-in and a
    // settlement commit their rows and their entries together, so every snapshot sees it whole (review round 2, L5). Its
    // last sitting ENDED, the stack above 0: a round playing or quarantined holds the player, or that sitting — or the last
    // of the player's rounds of the model — ended less than CardStackStrandedAfter ago (the cash-out of stacks nobody uses
    // is on its way). Otherwise its chips are stranded: a cash-out that never ran, or chips put there after it ran. The last
    // sittings read are those of the table stacks' owners — no other player is joined, in either part — one row a player,
    // whatever stacks the player owns, as when the last sitting of every player was read.
    internal static readonly string CardStackStrandedSql = $$"""
        WITH last AS (
            SELECT stacked.owner_id AS player_id, l.sitting, l.table_id, l.seated_at, l.left_at, l.model
              FROM (SELECT DISTINCT a.owner_id FROM ledger.account AS a WHERE a.kind = {{(short)AccountKind.PlayerTableStack}}) AS stacked
             CROSS JOIN LATERAL ({{LastSittingOf("stacked.owner_id")}}) AS l
        )
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (
            SELECT a.owner_id,
                   format('player %s: the table stack holds %s, and its open sitting %s bought %s and won %s in its rounds: %s is not accounted for',
                          a.owner_id, a.balance, last.sitting, o.bought, o.won, a.balance - o.bought - o.won)
              FROM ledger.account AS a
              JOIN last ON last.player_id = a.owner_id AND last.model = {{(short)CardMoneyModel.TableStack}} AND last.left_at IS NULL
             CROSS JOIN LATERAL (
                   SELECT coalesce((SELECT sum(e.amount)
                                      FROM ledger.transaction AS t
                                      JOIN ledger.entry AS e ON e.transaction_id = t.id AND e.account_id = a.id
                                     WHERE t.reference_kind = {{LedgerReferenceKind.CardSeat}} AND t.reference_id = last.sitting
                                       AND t.kind = {{(short)TransactionKind.TableBuyIn}}), 0) AS bought,
                          coalesce((SELECT sum(seat.net)
                                      FROM game.card_round AS r
                                      JOIN game.card_round_seat AS seat ON seat.round_id = r.id AND seat.player_id = a.owner_id
                                     WHERE r.table_id = last.table_id AND r.money_model = {{(short)CardMoneyModel.TableStack}}
                                       AND r.status = {{(short)CardRoundStatus.Settled}} AND r.held_at >= last.seated_at), 0) AS won) AS o
             WHERE a.kind = {{(short)AccountKind.PlayerTableStack}} AND a.balance <> o.bought + o.won
            UNION ALL
            SELECT a.owner_id,
                   format('player %s: the table stack holds %s and nothing explains it — no open seat, no round playing or quarantined holds it, and its last sitting %s, at a table of the table stack, ended %s ago: its cash-out (tx:card-cashout:%s) %s',
                          a.owner_id, a.balance, last.sitting, date_trunc('second', now() - last.left_at), last.sitting,
                          CASE WHEN EXISTS (SELECT 1 FROM ledger.transaction AS t WHERE t.idempotency_key = 'tx:card-cashout:' || last.sitting)
                               THEN 'is applied: something else put these chips there after it'
                               ELSE 'never ran' END)
              FROM ledger.account AS a
              JOIN last ON last.player_id = a.owner_id AND last.model = {{(short)CardMoneyModel.TableStack}} AND last.left_at IS NOT NULL
             WHERE a.kind = {{(short)AccountKind.PlayerTableStack}} AND a.balance > 0
               AND NOT EXISTS (SELECT 1 FROM game.card_round AS r
                                 JOIN game.card_round_seat AS dealt ON dealt.round_id = r.id
                                WHERE dealt.player_id = a.owner_id
                                  AND r.status IN ({{(short)CardRoundStatus.Playing}}, {{(short)CardRoundStatus.Quarantined}}))
               AND greatest(last.left_at,
                            (SELECT max(r.ended_at) FROM game.card_round AS r
                               JOIN game.card_round_seat AS dealt ON dealt.round_id = r.id
                              WHERE dealt.player_id = a.owner_id AND r.money_model = {{(short)CardMoneyModel.TableStack}}))
                   < now() - {{(long)CardStackStrandedAfter.TotalMilliseconds}} * interval '1 millisecond'
               ) AS v(subject, detail)
         ORDER BY v.subject
         LIMIT $1
        """;

    // M1 (review round 2) — what moves a table stack: a card round of the hold model (its hold, settlement or void, under
    // reference 3), a settlement between the stacks (reference 9), a sitting's buy-in or cash-out (reference 10) — nothing
    // else. Read from the stacks (by kind) to their entries, as the safes' check. One line a transaction.
    //
    // Every entry ever posted on a table stack is read (1.6 million on production, 2026-12-14), and its transaction with it.
    // "t.id + 0" is a fence for the planner, not a slip: on "t.id = e.transaction_id" it probed transaction_pkey once an
    // entry, in one process — 8.1 million buffers, 15.3 s a run on production; "+ 0" takes the index away, and the planner
    // hashes the transactions instead, in parallel workers (on a copy of production: 15–22 s → 10.4 s, 4.9 million
    // buffers). The same rows: t.id + 0 is t.id.
    private static readonly string CardStackMovesSql = $$"""
        SELECT t.id,
               format('ledger transaction %s (kind %s, reference %s/%s, key %s) moves the table stack of player %s by %s: only a card round, a settlement between the stacks, or a sitting''s buy-in or cash-out moves a table stack',
                      t.id, t.kind, coalesce(t.reference_kind::text, 'none'), coalesce(t.reference_id::text, 'none'), t.idempotency_key,
                      string_agg(s.owner_id::text, ', ' ORDER BY s.owner_id), string_agg(e.amount::text, ', ' ORDER BY s.owner_id)),
               count(*) OVER ()
          FROM ledger.account AS s
          JOIN ledger.entry AS e ON e.account_id = s.id
          -- "+ 0" is a fence for the planner, not a slip (the comment above): one transaction_pkey probe an entry without it.
          JOIN ledger.transaction AS t ON t.id + 0 = e.transaction_id
         WHERE s.kind = {{(short)AccountKind.PlayerTableStack}}
           AND NOT ((coalesce(t.reference_kind, 0) = {{LedgerReferenceKind.TableRound}}
                     AND t.kind IN ({{(short)TransactionKind.TableHold}}, {{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}}))
                 OR (coalesce(t.reference_kind, 0) = {{LedgerReferenceKind.TableStackRound}} AND t.kind = {{(short)TransactionKind.Settle}})
                 OR (coalesce(t.reference_kind, 0) = {{LedgerReferenceKind.CardSeat}}
                     AND t.kind IN ({{(short)TransactionKind.TableBuyIn}}, {{(short)TransactionKind.TableCashOut}})))
         GROUP BY t.id
         ORDER BY t.id
         LIMIT $1
        """;

    // M1 (review round 2) — every transaction referenced as a sitting (reference 10), read from the other end: a buy-in
    // moves its sitting's OWN player's main account to that player's own table stack, a cash-out the stack back — two
    // entries, nothing else, and the sitting exists. What the stacks' check cannot see: the main side paid to somebody else.
    //
    // Each transaction's entries are read once, joined to it and grouped by it: how many there are, how many are its
    // player's main account the right way, how many its player's stack the right way — what were three subqueries a
    // transaction, the two EXISTS planned as hashed subplans that read every entry on every main account (3.2 million)
    // and on every table stack (1.6 million) at every run: 17.7 s a run on production (2026-12-14; on a copy 15.4–17.5 s
    // and 7.2 million buffers, 8.4 s and 0.73 million this way). The same verdict: grouped by the transaction (and its
    // sitting, one at most: the primary key), the rows are exactly its entries, each with its account (entry.account_id
    // is NOT NULL and a foreign key); with no entry, one row whose entry is NULL — counted as 0 entries, matching neither
    // side. A count above 0 is an EXISTS.
    private static readonly string CardSittingTransfersSql = $$"""
        SELECT t.id,
               format('ledger transaction %s (kind %s, key %s) is referenced as sitting %s, of player %s: a sitting''s buy-in moves its player''s own main account to its own table stack, and its cash-out the stack back, in two entries and nothing else',
                      t.id, t.kind, t.idempotency_key, t.reference_id, coalesce(st.player_id::text, 'nobody: there is no such sitting')),
               count(*) OVER ()
          FROM ledger.transaction AS t
          LEFT JOIN game.card_seat AS st ON st.id = t.reference_id
          LEFT JOIN ledger.entry AS e ON e.transaction_id = t.id
          LEFT JOIN ledger.account AS a ON a.id = e.account_id
         WHERE t.reference_kind = {{LedgerReferenceKind.CardSeat}}
         GROUP BY t.id, st.id
        HAVING NOT (st.id IS NOT NULL
                    AND t.kind IN ({{(short)TransactionKind.TableBuyIn}}, {{(short)TransactionKind.TableCashOut}})
                    AND count(e.transaction_id) = 2
                    AND count(*) FILTER (WHERE a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = st.player_id
                                           AND sign(e.amount) = CASE t.kind WHEN {{(short)TransactionKind.TableBuyIn}} THEN -1 ELSE 1 END) > 0
                    AND count(*) FILTER (WHERE a.kind = {{(short)AccountKind.PlayerTableStack}} AND a.owner_id = st.player_id
                                           AND sign(e.amount) = CASE t.kind WHEN {{(short)TransactionKind.TableBuyIn}} THEN 1 ELSE -1 END) > 0)
         ORDER BY t.id
         LIMIT $1
        """;

    // R3 — an ENDED sitting at a table of the table stack, none of whose rounds still plays or is quarantined, paid back
    // what it bought and what its settled rounds gave it, to the coin: its cash-out's entry on the stack is −(bought + won).
    // A sitting with no cash-out must have nothing to pay back — once CardStackStrandedAfter has passed since its end and
    // its last round's (until then the cash-out of stacks nobody uses is on its way). Its rounds: those of its player at
    // its table dealt while it was open.
    //
    // Every sitting ever ended is proved at every run, so each source is read ONCE for all of them and joined by sitting:
    // the sittings' buy-ins and cash-outs on their players' own stacks grouped by (sitting, player), the rounds of the
    // table stack grouped by the sitting each falls in (player, table, dealt while open). A sitting with no buy-in, no
    // cash-out or no round meets nothing in its join: bought 0, paid NULL (no cash-out), won 0, live 0, ended NULL —
    // what a subquery over no row gave. (It read the rounds per sitting, by player: a bot's every round once for each of
    // its sittings — 28.8 s on 41,195 sittings in production on 2026-11-07, 0.4 s this way, the same figures for every
    // sitting.)
    //
    // The buy-ins and cash-outs read their entries one transaction at a time: the LATERAL … OFFSET 0 below is a fence for
    // the planner (docs/THIET-KE-VONG-DOI-DU-LIEU.md §13.2). Joined plainly, the planner started from the 454 table stacks
    // instead — every entry on them (the hold model's holds and settlements, reference kind 3, the table stack's
    // settlements, 9, with the buy-ins and cash-outs), a transaction_pkey probe each: the whole check 3.5–8.7 s a run on
    // production (2026-11-26), this part alone over 5 s by EXPLAIN ANALYZE. OFFSET 0 keeps the planner from flattening the
    // subquery, and a subquery that takes t.id cannot be started from: the entries read are the buy-ins' and cash-outs'
    // own, two each — 487,500 transactions on production, this part 1.8 s by EXPLAIN ANALYZE; P7b keeps them to about 30
    // days of closed tables, and the tables it must keep whole. The probes run in one process: t.id is a parameter of the
    // outer loop, which parallel workers are not given, so the transactions are gathered first ("+ 0" instead, probing in
    // parallel workers, took 0.8 s). That is the price, chosen (the lead, 2026-11-26): a run every 5 minutes does not feel
    // the second, and "+ 0" alone leaves the planner free to read every entry with a scan once the tables grow. Tài Xỉu's
    // check takes "+ 0" (TaiXiuRoundsReconciliation.RoundPaidSql): under its reference kind sit every round's bets, under this one
    // (CardSeat) only buy-ins and cash-outs.
    //
    // The sittings are NOT MATERIALIZED: a fence for the planner too (§13.2). Named twice — by the rounds and by the money — a CTE is
    // computed once, and planned from what is guessed of it: card_game (seven rows) has never been vacuumed nor analyzed on production
    // (reltuples −1: the planner takes it for 2,550 games, 13 of them the table stack's), and its 246,075 ended sittings were guessed at
    // 2,944 (2026-11-26). So the rounds were read from every sitting — a probe of card_round by its table each, some 16 rounds read for
    // one kept, 4.2 million buffers, in one process: the whole check 4.2 s by EXPLAIN ANALYZE under the run's own settings, about 2.1 s
    // of it the rounds (by difference: 1.0 s run alone, inlined). Inlined, each use is planned on its own: the rounds come from the
    // 33,570 tables of the table stack, a parallel worker with them — the whole check 2.9 s. The price: the sittings' join runs for
    // each use (some 290,000 buffers). Once card_game is vacuumed (its anti-wraparound vacuum will come), the guess changes; the fence
    // stays right either way: each use planned on its own.
    //
    // The tables of the table stack: their game among an array of its games, read ONCE (an InitPlan), the table's game_id "+ 0" — two
    // fences for the planner too (§13.2). Joined, card_game was a table of the plan, planned by its statistics: when V607 gave it its
    // sixth game of the table stack (2026-12-15), the plan test's rounds part (card_game analyzed there, no round) started from them —
    // card_game × card_round, a Materialize run once a game, 26 times with twenty games more. An array plans nothing, however many games
    // there are or whatever is guessed of them; "+ 0" keeps the planner from card_table.game_id's statistics too, which would take most
    // tables for the table stack's and read every round of every table (41,200 rounds for 11,200, in the rounds' plan test). With
    // both, the guess is fixed and small, as production's never analyzed card_game gave it: the rounds from the tables, one probe each.
    internal static readonly string CardSittingPaidBackSql = $$"""
        -- NOT MATERIALIZED is a fence for the planner, not a slip (the comment above): computed once, the sittings were guessed at
        -- 2,944 for 246,075, and the rounds read from every one of them — the whole check 4.2 s on production, 2.9 s inlined.
        -- "+ 0 = ANY (ARRAY(…))" is a fence too: joined, card_game's rows planned the rounds part, run once for each game of the table stack.
        WITH sitting AS NOT MATERIALIZED (
            SELECT s.id, s.player_id, s.table_id, s.seated_at, s.left_at
              FROM game.card_seat AS s
              JOIN game.card_table AS t ON t.id = s.table_id
             WHERE s.left_at IS NOT NULL
               AND t.game_id + 0 = ANY (ARRAY(SELECT g.game_id FROM game.card_game AS g WHERE g.money_model = {{(short)CardMoneyModel.TableStack}}))
        ), transfers AS (
            SELECT t.reference_id AS id, a.owner_id AS player_id,
                   coalesce(sum(e.amount) FILTER (WHERE t.kind = {{(short)TransactionKind.TableBuyIn}}), 0) AS bought,
                   -sum(e.amount) FILTER (WHERE t.kind = {{(short)TransactionKind.TableCashOut}}) AS paid
              FROM ledger.transaction AS t
              -- LATERAL … OFFSET 0 is a fence for the planner, not a slip (the comment above): joined plainly, this check
              -- reads every entry on every table stack again — the whole check 3.5–8.7 s a run on production.
              CROSS JOIN LATERAL (SELECT en.account_id, en.amount
                                    FROM ledger.entry AS en
                                   WHERE en.transaction_id = t.id
                                  OFFSET 0) AS e
              JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = {{(short)AccountKind.PlayerTableStack}}
             WHERE t.reference_kind = {{LedgerReferenceKind.CardSeat}}
               AND t.kind IN ({{(short)TransactionKind.TableBuyIn}}, {{(short)TransactionKind.TableCashOut}})
             GROUP BY t.reference_id, a.owner_id
        ), rounds AS (
            SELECT st.id,
                   coalesce(sum(seat.net) FILTER (WHERE r.status = {{(short)CardRoundStatus.Settled}}), 0) AS won,
                   count(*) FILTER (WHERE r.status IN ({{(short)CardRoundStatus.Playing}}, {{(short)CardRoundStatus.Quarantined}})) AS live,
                   max(r.ended_at) AS ended
              FROM game.card_round AS r
              JOIN game.card_round_seat AS seat ON seat.round_id = r.id
              JOIN sitting AS st ON st.player_id = seat.player_id AND st.table_id = r.table_id
                                AND r.held_at >= st.seated_at AND r.held_at <= st.left_at
             WHERE r.money_model = {{(short)CardMoneyModel.TableStack}}
             GROUP BY st.id
        ), money AS (
            SELECT st.id, st.player_id, st.left_at, coalesce(x.bought, 0) AS bought, x.paid,
                   coalesce(rd.won, 0) AS won, coalesce(rd.live, 0) AS live, rd.ended
              FROM sitting AS st
              LEFT JOIN transfers AS x ON x.id = st.id AND x.player_id = st.player_id
              LEFT JOIN rounds AS rd ON rd.id = st.id
        )
        SELECT m.id,
               format('sitting %s of player %s bought %s and won %s in its rounds, and %s',
                      m.id, m.player_id, m.bought, m.won,
                      CASE WHEN m.paid IS NULL THEN format('nothing was paid back %s after it ended', date_trunc('second', now() - greatest(m.left_at, m.ended)))
                           ELSE format('its cash-out paid back %s: %s is not accounted for', m.paid, m.bought + m.won - m.paid) END),
               count(*) OVER ()
          FROM money AS m
         WHERE m.live = 0
           AND m.bought + m.won <> coalesce(m.paid, 0)
           AND (m.paid IS NOT NULL
                OR greatest(m.left_at, m.ended) < now() - {{(long)CardStackStrandedAfter.TotalMilliseconds}} * interval '1 millisecond')
         ORDER BY m.id
         LIMIT $1
        """;

    // What each ledger transaction of a round posted, account by account, against what the round's rows say it posts:
    // the hold — each seat's main −hold and its OWN table stack +hold; the settlement — each seat's stack −hold, its main
    // +(hold + net) (nothing when that is 0: a zero entry is not posted), the round's rake on the pending account its id
    // names, and what the house paid into it off the house's capital (V761: −house_paid, nothing when that is 0); the void —
    // each seat's stack −hold and main +hold. Per account and per player, not per total: a hold that took A's main twice and
    // B's not at all sums right, and is found here.
    private static readonly string CardRoundPostingsSql = $$"""
        WITH tx AS (
            SELECT t.id, t.kind, t.reference_id AS round_id
              FROM ledger.transaction AS t
             WHERE t.reference_kind = {{LedgerReferenceKind.TableRound}}
               AND t.kind IN ({{(short)TransactionKind.TableHold}}, {{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})
        ), expected AS (
            SELECT tx.round_id, tx.id AS transaction_id, a.id AS account_id, sum(x.amount) AS amount
              FROM tx
              JOIN game.card_round_seat AS seat ON seat.round_id = tx.round_id
             CROSS JOIN LATERAL (VALUES
                     ({{(short)AccountKind.PlayerMain}}, CASE tx.kind WHEN {{(short)TransactionKind.TableHold}} THEN -seat.hold
                                                                      WHEN {{(short)TransactionKind.VoidRefund}} THEN seat.hold
                                                                      ELSE seat.hold + seat.net END),
                     ({{(short)AccountKind.PlayerTableStack}}, CASE tx.kind WHEN {{(short)TransactionKind.TableHold}} THEN seat.hold ELSE -seat.hold END)
                 ) AS x(kind, amount)
              JOIN ledger.account AS a ON a.kind = x.kind AND a.owner_id = seat.player_id AND a.asset = 1
             GROUP BY tx.round_id, tx.id, a.id
            UNION ALL
            SELECT tx.round_id, tx.id, a.id, r.rake
              FROM tx
              JOIN game.card_round AS r ON r.id = tx.round_id
              JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.HouseRakePending}}
                                      AND a.owner_id = mod(r.id, {{CardTableStore.RakeShards}}) AND a.asset = 1
             WHERE tx.kind = {{(short)TransactionKind.Settle}} AND r.rake <> 0
            UNION ALL
            SELECT tx.round_id, tx.id, a.id, -r.house_paid
              FROM tx
              JOIN game.card_round AS r ON r.id = tx.round_id
              JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.HouseCapital}} AND a.owner_id IS NULL AND a.asset = 1
             WHERE tx.kind = {{(short)TransactionKind.Settle}} AND r.house_paid <> 0
        ), posted AS (
            SELECT tx.round_id, e.transaction_id, e.account_id, e.amount
              FROM tx
              JOIN ledger.entry AS e ON e.transaction_id = tx.id
        ), wrong AS (
            SELECT coalesce(x.round_id, p.round_id) AS round_id, coalesce(x.transaction_id, p.transaction_id) AS transaction_id,
                   coalesce(x.account_id, p.account_id) AS account_id, x.amount AS expected, p.amount AS posted
              FROM expected AS x
              FULL JOIN posted AS p ON p.transaction_id = x.transaction_id AND p.account_id = x.account_id
             WHERE coalesce(x.amount, 0) IS DISTINCT FROM coalesce(p.amount, 0)
        )
        SELECT w.round_id,
               format('round %s: %s postings of its ledger transactions are not what its rows say; the first: transaction %s posts %s on account %s (kind %s, owner %s), the rows say %s',
                      w.round_id, count(*),
                      (array_agg(w.transaction_id ORDER BY w.transaction_id, w.account_id))[1],
                      coalesce((array_agg(w.posted ORDER BY w.transaction_id, w.account_id))[1]::text, 'nothing'),
                      (array_agg(w.account_id ORDER BY w.transaction_id, w.account_id))[1],
                      (array_agg(a.kind ORDER BY w.transaction_id, w.account_id))[1],
                      coalesce((array_agg(a.owner_id ORDER BY w.transaction_id, w.account_id))[1]::text, 'none'),
                      coalesce((array_agg(w.expected ORDER BY w.transaction_id, w.account_id))[1]::text, 'nothing')),
               count(*) OVER ()
          FROM wrong AS w
          JOIN ledger.account AS a ON a.id = w.account_id
         GROUP BY w.round_id
         ORDER BY w.round_id
         LIMIT $1
        """;

    // R2 — what the settlement of a round of the TABLE STACK posted (reference kind 9), account by account, against its rows:
    // each seat's own stack ±net (nothing for a net of 0: a zero entry is not posted), and the round's rake on the pending
    // account its id names. A settlement of that reference for a round with no results posts against nothing, and is found;
    // a transaction of any other kind under it is CardRoundTransactionsSql's.
    private static readonly string CardStackRoundPostingsSql = $$"""
        WITH tx AS (
            SELECT t.id, t.reference_id AS round_id
              FROM ledger.transaction AS t
             WHERE t.reference_kind = {{LedgerReferenceKind.TableStackRound}} AND t.kind = {{(short)TransactionKind.Settle}}
        ), expected AS (
            SELECT tx.round_id, tx.id AS transaction_id, a.id AS account_id, sum(seat.net) AS amount
              FROM tx
              JOIN game.card_round_seat AS seat ON seat.round_id = tx.round_id AND seat.net <> 0
              JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.PlayerTableStack}} AND a.owner_id = seat.player_id AND a.asset = 1
             GROUP BY tx.round_id, tx.id, a.id
            UNION ALL
            SELECT tx.round_id, tx.id, a.id, r.rake
              FROM tx
              JOIN game.card_round AS r ON r.id = tx.round_id
              JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.HouseRakePending}}
                                      AND a.owner_id = mod(r.id, {{CardTableStore.RakeShards}}) AND a.asset = 1
             WHERE r.rake <> 0
        ), posted AS (
            SELECT tx.round_id, e.transaction_id, e.account_id, e.amount
              FROM tx
              JOIN ledger.entry AS e ON e.transaction_id = tx.id
        ), wrong AS (
            SELECT coalesce(x.round_id, p.round_id) AS round_id, coalesce(x.transaction_id, p.transaction_id) AS transaction_id,
                   coalesce(x.account_id, p.account_id) AS account_id, x.amount AS expected, p.amount AS posted
              FROM expected AS x
              FULL JOIN posted AS p ON p.transaction_id = x.transaction_id AND p.account_id = x.account_id
             WHERE coalesce(x.amount, 0) IS DISTINCT FROM coalesce(p.amount, 0)
        )
        SELECT w.round_id,
               format('round %s (the table stack): %s postings of its settlement are not what its rows say; the first: transaction %s posts %s on account %s (kind %s, owner %s), the rows say %s',
                      w.round_id, count(*),
                      (array_agg(w.transaction_id ORDER BY w.transaction_id, w.account_id))[1],
                      coalesce((array_agg(w.posted ORDER BY w.transaction_id, w.account_id))[1]::text, 'nothing'),
                      (array_agg(w.account_id ORDER BY w.transaction_id, w.account_id))[1],
                      (array_agg(a.kind ORDER BY w.transaction_id, w.account_id))[1],
                      coalesce((array_agg(a.owner_id ORDER BY w.transaction_id, w.account_id))[1]::text, 'none'),
                      coalesce((array_agg(w.expected ORDER BY w.transaction_id, w.account_id))[1]::text, 'nothing')),
               count(*) OVER ()
          FROM wrong AS w
          JOIN ledger.account AS a ON a.id = w.account_id
         GROUP BY w.round_id
         ORDER BY w.round_id
         LIMIT $1
        """;

    // A round's own rows add up, as the settlement's brake required — re-read from what was written: every seat dealt in
    // has a row holding the round's hold; a settled round has every seat's result, its nets and its rake sum to what the
    // house paid into it (V761: 0 but at a game whose rounds the house pays), its rake is its seats' rake, its base and its
    // rake are within their bounds (an integer division: the bound is exact at every amount); and each seat's balance after
    // is where its main account's entry left it. What the house paid a round is within 0 and its stake times its game's
    // house_bonus_stakes as the game says it NOW (a migration that lowers a game's bound finds its rounds above it here), and
    // is 0 but on a settled round of the hold model. (A seat that lost exactly its hold has no entry on its main account, and
    // nothing to compare.) A round of the TABLE STACK (R2): each seat holds its chips at the deal — at least the stake, at
    // most the round's hold, the largest of them —; the base is within what every seat but the poorest holds; and each seat's
    // chips after are its chips and its net, where the settlement's entry on its stack left them (a seat with a net of 0 has
    // no entry, and its chips after are its chips).
    //
    // That last entry is found among the settlement's OWN entries — the entry joined to its account, the pair joined to the
    // settlement and the seat's player — not from the stacks: joining the account first (kind, asset, player), the planner
    // walked uq_account_owner over all 454 table stacks for every round of the table stack (a merge join), 58 million
    // buffers a run, this check 30–113 s on production (2026-12-14; 17.5 s on a copy, 5.3 s this way). It is the same
    // entry: a player has at most one table stack of asset 1 (uq_account_owner UNIQUE (kind, owner_id, asset), V002), and
    // a transaction at most one entry on an account (uq_entry_transaction_account) — at most one row a seat, either way.
    private static readonly string CardRoundRowsSql = $$"""
        SELECT r.id,
               format('round %s (status %s): %s', r.id, r.status, concat_ws('; ',
                   CASE WHEN s.seats <> r.dealt THEN format('%s seat rows for %s seats dealt', s.seats, r.dealt) END,
                   CASE WHEN s.other_hold > 0 AND r.money_model = {{(short)CardMoneyModel.TableStack}}
                        THEN format('%s seats hold chips above the round''s largest %s or below its stake %s', s.other_hold, r.hold, r.stake)
                        WHEN s.other_hold > 0 THEN format('%s seats hold other than the round''s hold %s', s.other_hold, r.hold) END,
                   CASE WHEN r.status = 2 AND s.unsettled > 0 THEN format('%s seats have no result', s.unsettled) END,
                   CASE WHEN r.status = 2 AND s.nets + r.rake <> r.house_paid
                        THEN CASE WHEN r.house_paid = 0 THEN format('the nets and the rake sum to %s', s.nets + r.rake)
                                  ELSE format('the nets and the rake sum to %s, not to the %s the house paid', s.nets + r.rake, r.house_paid) END END,
                   CASE WHEN r.house_paid < 0 OR r.house_paid > r.stake * coalesce(g.house_bonus_stakes, 0)
                        THEN format('the house paid %s, not within 0 and %s (its stake times its game''s house_bonus_stakes)',
                                    r.house_paid, r.stake * coalesce(g.house_bonus_stakes, 0))
                        WHEN r.house_paid <> 0 AND (r.status <> 2 OR r.money_model <> {{(short)CardMoneyModel.HoldPerRound}})
                        THEN format('the house paid %s into a round that is not a settled round of the hold model', r.house_paid) END,
                   CASE WHEN r.status = 2 AND s.rakes <> r.rake THEN format('the rake %s is not its seats'' rake %s', r.rake, s.rakes) END,
                   CASE WHEN r.status = 2 AND (r.collected < 0 OR r.collected > s.others_hold)
                        THEN format('the rake''s base %s is not within what the other seats hold', r.collected) END,
                   CASE WHEN r.status = 2 AND (r.rake < 0 OR r.rake > div(r.collected::numeric * r.rake_bp, 10000))
                        THEN format('the rake %s is above %s basis points of its base %s', r.rake, r.rake_bp, r.collected) END,
                   CASE WHEN r.status = 2 AND s.below_hold > 0 THEN format('%s seats lost more than their hold', s.below_hold) END,
                   CASE WHEN r.status = 2 AND b.wrong > 0 THEN format('%s seats'' balance after is not where the settlement left their main account', b.wrong) END,
                   CASE WHEN r.status = 2 AND c.wrong > 0 THEN format('%s seats'' chips after are not their chips and their net where the settlement left their stack', c.wrong) END)),
               count(*) OVER ()
          FROM game.card_round AS r
          LEFT JOIN game.card_game AS g ON g.game_id = r.game_id
         CROSS JOIN LATERAL (SELECT count(*) AS seats,
                                    count(*) FILTER (WHERE CASE r.money_model WHEN {{(short)CardMoneyModel.TableStack}}
                                                                THEN seat.hold > r.hold OR seat.hold < r.stake
                                                                ELSE seat.hold <> r.hold END) AS other_hold,
                                    CASE r.money_model WHEN {{(short)CardMoneyModel.TableStack}}
                                         THEN coalesce(sum(seat.hold) - min(seat.hold), 0)
                                         ELSE (r.dealt - 1) * r.hold END AS others_hold,
                                    count(*) FILTER (WHERE seat.net IS NULL) AS unsettled,
                                    count(*) FILTER (WHERE seat.net < -seat.hold) AS below_hold,
                                    coalesce(sum(seat.net), 0) AS nets,
                                    coalesce(sum(seat.rake), 0) AS rakes
                               FROM game.card_round_seat AS seat
                              WHERE seat.round_id = r.id) AS s
         CROSS JOIN LATERAL (SELECT count(*) AS wrong
                               FROM game.card_round_seat AS seat
                               JOIN ledger.transaction AS t ON t.reference_kind = {{LedgerReferenceKind.TableRound}} AND t.reference_id = r.id
                                                           AND t.kind = {{(short)TransactionKind.Settle}}
                               JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = seat.player_id AND a.asset = 1
                               JOIN ledger.entry AS e ON e.transaction_id = t.id AND e.account_id = a.id
                              WHERE seat.round_id = r.id AND seat.balance_after IS DISTINCT FROM e.balance_after) AS b
         CROSS JOIN LATERAL (SELECT count(*) AS wrong
                               FROM game.card_round_seat AS seat
                               LEFT JOIN ledger.transaction AS t ON t.reference_kind = {{LedgerReferenceKind.TableStackRound}} AND t.reference_id = r.id
                               -- The settlement's own entries, not the stacks' (the comment above): 58 million buffers the other way.
                               LEFT JOIN (ledger.entry AS e
                                          JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = {{(short)AccountKind.PlayerTableStack}} AND a.asset = 1)
                                      ON e.transaction_id = t.id AND a.owner_id = seat.player_id
                              WHERE seat.round_id = r.id AND r.money_model = {{(short)CardMoneyModel.TableStack}} AND r.status = 2
                                AND (seat.chips_after IS DISTINCT FROM seat.hold + seat.net
                                     OR (e.transaction_id IS NOT NULL AND e.balance_after IS DISTINCT FROM seat.chips_after))) AS c
         WHERE s.seats <> r.dealt OR s.other_hold > 0
            OR r.house_paid < 0 OR r.house_paid > r.stake * coalesce(g.house_bonus_stakes, 0)
            OR (r.house_paid <> 0 AND (r.status <> 2 OR r.money_model <> {{(short)CardMoneyModel.HoldPerRound}}))
            OR (r.status = 2 AND (s.unsettled > 0 OR s.nets + r.rake <> r.house_paid OR s.rakes <> r.rake OR s.below_hold > 0 OR b.wrong > 0 OR c.wrong > 0
                                  OR r.collected < 0 OR r.collected > s.others_hold
                                  OR r.rake < 0 OR r.rake > div(r.collected::numeric * r.rake_bp, 10000)))
         ORDER BY r.id
         LIMIT $1
        """;

    // A round has exactly its ledger transactions. Of the hold model, under reference kind 3: one hold, then one settlement
    // (settled) or one void (voided), nothing else (playing or quarantined: the hold alone). Of the TABLE STACK, under
    // reference kind 9 (R2): one settlement when it is settled and moved a chip or took a rake, and nothing else — no hold,
    // no void: its deal and its void move no coin. No transaction of either reference refers to a card round that does not
    // exist.
    private static readonly string CardRoundTransactionsSql = $$"""
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (
            SELECT r.id,
                   CASE r.money_model
                        WHEN {{(short)CardMoneyModel.TableStack}}
                        THEN format('round %s (status %s, the table stack) has %s settlements between its stacks and %s other ledger transactions: it must have %s and nothing else',
                                    r.id, r.status, x.stack_settles, x.holds + x.settles + x.voids + x.others + x.stack_others,
                                    CASE WHEN r.status = 2 AND x.moved THEN 'one settlement' ELSE 'no settlement' END)
                        ELSE format('round %s (status %s) has %s holds, %s settlements, %s voids and %s other ledger transactions: it must have one hold%s and nothing else',
                                    r.id, r.status, x.holds, x.settles, x.voids, x.others + x.stack_settles + x.stack_others,
                                    CASE r.status WHEN 2 THEN ' and one settlement' WHEN 3 THEN ' and one void' ELSE '' END) END,
                   0::bigint
              FROM game.card_round AS r
             CROSS JOIN LATERAL (SELECT count(*) FILTER (WHERE t.reference_kind = {{LedgerReferenceKind.TableRound}} AND t.kind = {{(short)TransactionKind.TableHold}}) AS holds,
                                        count(*) FILTER (WHERE t.reference_kind = {{LedgerReferenceKind.TableRound}} AND t.kind = {{(short)TransactionKind.Settle}}) AS settles,
                                        count(*) FILTER (WHERE t.reference_kind = {{LedgerReferenceKind.TableRound}} AND t.kind = {{(short)TransactionKind.VoidRefund}}) AS voids,
                                        count(*) FILTER (WHERE t.reference_kind = {{LedgerReferenceKind.TableRound}}
                                                           AND t.kind NOT IN ({{(short)TransactionKind.TableHold}}, {{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})) AS others,
                                        count(*) FILTER (WHERE t.reference_kind = {{LedgerReferenceKind.TableStackRound}} AND t.kind = {{(short)TransactionKind.Settle}}) AS stack_settles,
                                        count(*) FILTER (WHERE t.reference_kind = {{LedgerReferenceKind.TableStackRound}} AND t.kind <> {{(short)TransactionKind.Settle}}) AS stack_others,
                                        coalesce(r.rake, 0) <> 0
                                            OR EXISTS (SELECT 1 FROM game.card_round_seat AS seat WHERE seat.round_id = r.id AND seat.net <> 0) AS moved
                                   FROM ledger.transaction AS t
                                  WHERE t.reference_kind IN ({{LedgerReferenceKind.TableRound}}, {{LedgerReferenceKind.TableStackRound}})
                                    AND t.reference_id = r.id) AS x
             WHERE CASE r.money_model
                        WHEN {{(short)CardMoneyModel.TableStack}}
                        THEN x.holds + x.settles + x.voids + x.others + x.stack_others <> 0
                             OR x.stack_settles <> (r.status = 2 AND x.moved)::int
                        ELSE x.holds <> 1 OR x.settles <> (r.status = 2)::int OR x.voids <> (r.status = 3)::int
                             OR x.others + x.stack_settles + x.stack_others <> 0 END
            UNION ALL
            SELECT t.reference_id,
                   format('ledger transaction %s refers to card round %s, which does not exist', t.id, t.reference_id),
                   0::bigint
              FROM ledger.transaction AS t
             WHERE t.reference_kind IN ({{LedgerReferenceKind.TableRound}}, {{LedgerReferenceKind.TableStackRound}})
               AND NOT EXISTS (SELECT 1 FROM game.card_round AS r WHERE r.id = t.reference_id)
               ) AS v(subject, detail, unused)
         ORDER BY v.subject
         LIMIT $1
        """;

    // The pending rake accounts are credited by card rounds' settlements and debited by collections, and by nothing else; a
    // collection moves from them into house_rake and touches nothing else; and every coin of rake the settled rounds
    // took is there: in the pending accounts, or collected into house_rake. The rake of the rounds a compaction removed
    // is what it recorded reaching the pending accounts (docs/THIET-KE-P7B.md §7.1); collections are never compacted, so
    // what was collected stays whole.
    private static readonly string CardRakeSql = $$"""
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (
            SELECT t.id,
                   format('ledger transaction %s (kind %s, reference %s/%s) posts %s on the pending rake account of shard %s: only a card round''s settlement credits it, only a collection of the pending rake debits it',
                          t.id, t.kind, t.reference_kind, t.reference_id, e.amount, a.owner_id),
                   0::bigint
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = {{(short)AccountKind.HouseRakePending}}
              JOIN ledger.transaction AS t ON t.id = e.transaction_id
             WHERE NOT ((t.kind = {{(short)TransactionKind.Settle}}
                         AND coalesce(t.reference_kind, 0) IN ({{LedgerReferenceKind.TableRound}}, {{LedgerReferenceKind.TableStackRound}})
                         AND e.amount > 0)
                     OR (t.kind = {{(short)TransactionKind.Transfer}} AND coalesce(t.reference_kind, 0) = {{LedgerReferenceKind.CardRakeCollection}} AND e.amount < 0))
            UNION ALL
            SELECT t.id,
                   format('ledger transaction %s, a collection of the pending card rake, posts %s on account %s of kind %s: a collection debits the pending rake accounts and credits house_rake, nothing else',
                          t.id, e.amount, a.id, a.kind),
                   0::bigint
              FROM ledger.transaction AS t
              JOIN ledger.entry AS e ON e.transaction_id = t.id
              JOIN ledger.account AS a ON a.id = e.account_id
             WHERE t.reference_kind = {{LedgerReferenceKind.CardRakeCollection}}
               AND NOT (t.kind = {{(short)TransactionKind.Transfer}}
                        AND ((a.kind = {{(short)AccountKind.HouseRakePending}} AND e.amount < 0) OR (a.kind = {{(short)AccountKind.HouseRake}} AND e.amount > 0)))
            UNION ALL
            SELECT NULL::bigint,
                   format('the settled card rounds took %s in rake; the pending rake accounts hold %s and the collections moved %s into house_rake: %s is not accounted for',
                          taken.amount, pending.amount, collected.amount, taken.amount - pending.amount - collected.amount),
                   0::bigint
              FROM (SELECT coalesce((SELECT sum(r.rake) FROM game.card_round AS r WHERE r.status = {{(short)CardRoundStatus.Settled}}), 0)
                         + coalesce((SELECT sum(ca.credited - ca.debited)
                                       FROM ledger.compaction_account AS ca
                                       JOIN ledger.account AS a ON a.id = ca.account_id AND a.kind = {{(short)AccountKind.HouseRakePending}}), 0) AS amount) AS taken,
                   (SELECT coalesce(sum(a.balance), 0) AS amount FROM ledger.account AS a WHERE a.kind = {{(short)AccountKind.HouseRakePending}}) AS pending,
                   (SELECT coalesce(sum(e.amount), 0) AS amount
                      FROM ledger.transaction AS t
                      JOIN ledger.entry AS e ON e.transaction_id = t.id
                      JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = {{(short)AccountKind.HouseRake}}
                     WHERE t.reference_kind = {{LedgerReferenceKind.CardRakeCollection}}) AS collected
             WHERE taken.amount <> pending.amount + collected.amount
               ) AS v(subject, detail, unused)
         ORDER BY v.subject
         LIMIT $1
        """;

    // A quarantined round: its holds are frozen until somebody looks. An Error at every run until an operator voids it.
    private static readonly string CardRoundQuarantinedSql = $$"""
        SELECT r.id,
               format('round %s of table %s has been quarantined since %s: its %s seats'' holds of %s are frozen — examine it, then void it by hand (tables-void --round %s)',
                      r.id, r.table_id, to_char(r.quarantined_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'), r.dealt, r.hold, r.id),
               count(*) OVER ()
          FROM game.card_round AS r
         WHERE r.status = {{(short)CardRoundStatus.Quarantined}}
         ORDER BY r.id
         LIMIT $1
        """;

    // A round playing under an epoch its slot has left (the slot's next start sweeps it: what lingers was missed), or for
    // longer than any round lasts (a host that hangs is restarted by nobody and fenced by nobody before the reaper exists).
    private static readonly string CardRoundOutlivesItsHostSql = $$"""
        SELECT r.id,
               format('round %s of table %s (slot %s, epoch %s) %s: its holds stay held while it plays',
                      r.id, r.table_id, r.host_slot, r.host_epoch,
                      CASE WHEN h.epoch > r.host_epoch
                           THEN format('plays under an epoch its slot has left (the slot is at epoch %s): the slot''s next start should have swept it — void it by hand (tables-void --round %s)', h.epoch, r.id)
                           ELSE format('has been playing for %s: no round lasts that long — its host hangs; restart it (its start voids the round)', date_trunc('second', now() - r.held_at)) END),
               count(*) OVER ()
          FROM game.card_round AS r
          JOIN game.card_host AS h ON h.slot = r.host_slot
         WHERE r.status = {{(short)CardRoundStatus.Playing}}
           AND (h.epoch > r.host_epoch
                OR r.held_at < now() - {{(long)CardRoundOutlivesItsHostAfter.TotalMilliseconds}} * interval '1 millisecond')
         ORDER BY r.id
         LIMIT $1
        """;

    // A round playing under a table that closed longer ago than the resolver's grace and two of its passes: nobody ends it.
    private static readonly string CardRoundInDoubtSql = $$"""
        SELECT r.id,
               format('round %s of table %s has been playing under its CLOSED table for %s: it is in doubt, and its holds stay held until it is ended — void it by hand (tables-void --round %s), or run the resolver',
                      r.id, r.table_id, date_trunc('second', now() - t.closed_at), r.id),
               count(*) OVER ()
          FROM game.card_round AS r
          JOIN game.card_table AS t ON t.id = r.table_id
         WHERE r.status = {{(short)CardRoundStatus.Playing}} AND t.status = 2
           AND t.closed_at < now() - {{(long)CardRoundInDoubtAfter.TotalMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}

public sealed partial class LedgerReconciler
{
    /// <summary>
    /// How long a round may play under its CLOSED table before it is reported in doubt: the resolver's grace
    /// (<see cref="CardTableStore.DoubtGrace"/>) and two of its passes, 15 s apart (§5.16).
    /// </summary>
    public static readonly TimeSpan CardRoundInDoubtAfter = CardTableStore.DoubtGrace + TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long after its sitting ended — or the last round that held it ended, whichever is later — a stack of the table
    /// stack may still hold chips nothing else explains: the cash-out of stacks nobody uses runs every 15 s
    /// (<see cref="DoubtResolverService"/>); two minutes is many of its passes (docs/THIET-KE-VI-BAN.md §9 R1).
    /// </summary>
    public static readonly TimeSpan CardStackStrandedAfter = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long a card round may play before it is reported (§5.17, NoCardRoundOutlivesItsHost): no round of Tiến Lên lasts
    /// near it — a round still playing then belongs to a host that hangs, its players and their holds with it. The longest
    /// by design is a round staged for a person (docs/THIET-KE-BOT-GAME-BAI.md §4.8): held up to half an hour, and its turns
    /// before and after — TableStagedRoundTests ties that hold to this number.
    /// </summary>
    public static readonly TimeSpan CardRoundOutlivesItsHostAfter = TimeSpan.FromMinutes(90);
}

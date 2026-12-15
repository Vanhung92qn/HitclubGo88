using System.Globalization;
using Games.BanCa;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.BanCa;

namespace Platform.Infrastructure.Reconciliation;

// Bắn Cá (docs/THIET-KE-BAN-CA.md §6, §13): a session keeps the player's whole buy-in in its own escrow (kind 72, owner = the
// session's id) and every ledger transaction of a session references it (BanCaSession, the session's id): its buy-in and its
// top-ups (banca:in:<id>, banca:up:<id>:<n>: main account → escrow), each batch whose money does not net to nothing
// (banca:b:<id>:<seq>: escrow ↔ house — and in rooms 3 and 4 the room's jackpot), its close (banca:out:<id>: the bullets still
// flying refunded house → escrow, the escrow back to the main account). A version's room jackpot (JackpotReal, owner the version's
// game id × 1 000 000 000 + the room: Thiềm Thừ's 400 000 000 003 and …004, Hải Thần's 2 400 000 000 003) is seeded once
// (BanCaSessionStore.SeedKeyOf: banca:seed:<room> for 400, banca:seed:<game>:<room> for another; house → jackpot) and moves after
// that only with its room's batches: their bullets' share in, a pop out and its seed back (V343). Hải Thần's room 4 has two, its gods'
// (V605; owner + pot × 1 000: 2 400 000 079 004 and 2 400 000 039 004, keys banca:seed:2400:4:79 and …:39), each full at its row's
// full_at: a batch of the room puts into each its bullets' share as far as that fills it, the rest stays the house's (the portal lead's
// D2 of 2026-12-15: what each took is read from the ledger, its entry plus what it popped less its seed). Each check reads game.banca_*
// against the ledger's own entries in the same snapshot as the others — a batch commits its rows and its entries together — and
// names the session that breaks it. What a compaction took is gone with its rows and its transactions alike (V341, V344): the
// balances keep it, and the ledger's own checks hold them to it.
public sealed class BanCaReconciliation : IReconciliationCheckSet, IReconciliationNoticeSet
{
    /// <inheritdoc/>
    public string Name => "BanCa";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.BanCaSession], [AccountKind.BanCaSessionEscrow, AccountKind.JackpotReal]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.BanCaEscrowHoldsWhatTheSessionSays, BanCaEscrowSql),
        new SqlCheck(ReconciliationCheck.BanCaBatchMovedAsItSays, BanCaBatchSql),
        new SqlCheck(ReconciliationCheck.BanCaMainMovedAsTheSessionSays, BanCaMainSql),
        new SqlCheck(ReconciliationCheck.BanCaSessionHasOnlyItsTransactions, BanCaStrangerSql),
        new SqlCheck(ReconciliationCheck.BanCaBulletGoesOneWay, BanCaBulletSql),
        new SqlCheck(ReconciliationCheck.BanCaBatchesLeadToTheSession, BanCaBatchesSql),
        new SqlCheck(ReconciliationCheck.BanCaLaserPaidWithinItsBudget, BanCaLaserSql),
        new SqlCheck(ReconciliationCheck.BanCaAlongComesWithItsFeature, BanCaAlongSql),
        new SqlCheck(ReconciliationCheck.BanCaPopPaidWhatItsJackpotHeld, BanCaPopSql),
        new SqlCheck(ReconciliationCheck.BanCaJackpotMovesOnlyWithItsRoom, BanCaJackpotMovesSql),
        new SqlCheck(ReconciliationCheck.BanCaJackpotHoldsItsSeed, BanCaJackpotSeedSql),
        new SqlCheck(ReconciliationCheck.BanCaRoarKilledWithinItsWorth, BanCaRoarSql),
        new SqlCheck(ReconciliationCheck.BanCaCannonFiresWhatItWasGranted, BanCaCannonSql),
        new SqlCheck(ReconciliationCheck.BanCaCannonShotGoesOneWay, BanCaCannonShotSql),
        new SqlCheck(ReconciliationCheck.BanCaMiniBossBrokeInOrder, BanCaMiniBossSql),
        new SqlCheck(ReconciliationCheck.BanCaLuckyFishOfItsVersion, BanCaLuckySql),
        new SqlCheck(ReconciliationCheck.BanCaGodItemOfItsRoom, BanCaGodItemSql),
    ];

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationNoticeStep> Notices { get; } =
    [
        new SqlNotice(nameof(BanCaIdleNoticeSql), BanCaIdleNoticeSql),
    ];

    // An open session's escrow holds what its own sums say: its buy-in and top-ups, less the bullets charged, plus the catches paid
    // and the bullets refunded. A closed one holds nothing: its close paid all of it back.
    private static readonly string BanCaEscrowSql = $$"""
        SELECT s.id,
               format('Bắn Cá session %s (player %s, %s): its sums say its escrow holds %s, the escrow holds %s',
                      s.id, s.player_id, CASE WHEN s.status = 1 THEN 'open' ELSE 'closed' END, v.holds, coalesce(a.balance, 0)),
               count(*) OVER ()
          FROM game.banca_session AS s
         CROSS JOIN LATERAL (SELECT CASE WHEN s.status = 1 THEN s.buy_in + s.top_ups - s.staked + s.won + s.refunded ELSE 0 END AS holds) AS v
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.BanCaSessionEscrow}} AND a.owner_id = s.id
         WHERE coalesce(a.balance, 0) <> v.holds
         ORDER BY s.id
         LIMIT $1
        """;

    // Each batch moved what its row says, in its own transaction: the escrow its catches, awards, pops and refunds less its charges;
    // in rooms 3 and 4 its room's jackpot the share of the bullets it resolved (BossJackpots.ContributionOf: 1% of each, rounded
    // down) less what it popped plus the seed that refilled it; the house the rest; no other account a coin. A batch that moves none
    // of that has no transaction. The close's batch (the bullets it refunded) is the close's: its money is in banca:out, which
    // BanCaMainSql and BanCaEscrowSql read.
    // In a room of the gods (its jackpots full somewhere, V605) each of its two jackpots took c of that share K — c its entry in the batch's
    // transaction plus what the batch popped of it less the seed that refilled it (the portal lead's D2): 0 <= c <= K (R2); less than K
    // only if the jackpot is full after the batch — its entry ends at its full_at (R3) or, with no entry, it was full at some time (R4, a
    // necessary condition only: a batch with no entry has no place among the jackpot's entries; a jackpot whose entries were compacted
    // away is not asked). The batch has a transaction when its escrow moves or it pops, may have one when its bullets owe a share, and
    // moves no jackpot of its room's one (pot 0) — which such a room has not. (R1, nothing above full_at: BanCaJackpotSeedSql.)
    private static readonly string BanCaBatchSql = $$"""
        WITH capped AS MATERIALIZED (
            SELECT q.game_id, q.room_kind, q.pot_kind, q.full_at, qa.id AS account_id,
                   EXISTS (SELECT 1 FROM ledger.entry AS f WHERE f.account_id = qa.id AND f.balance_after = q.full_at)
                   OR (SELECT count(*) FROM ledger.entry AS f WHERE f.account_id = qa.id) < qa.entry_seq AS was_full
              FROM game.banca_jackpot AS q
              LEFT JOIN ledger.account AS qa ON qa.kind = {{(short)AccountKind.JackpotReal}} AND qa.owner_id = {{PotJackpotOwner("q")}}
             WHERE q.full_at IS NOT NULL)
        SELECT b.session_id,
               format('Bắn Cá session %s batch %s: it says %s to the escrow and %s to its room''s jackpot; its transaction %s moved the escrow %s, the jackpot %s and the house %s (%s entries on other accounts)',
                      b.session_id, b.seq, v.net, v.pool, coalesce(x.id::text, 'none'), coalesce(m.escrow, 0), coalesce(m.pool, 0), coalesce(m.house, 0), coalesce(m.strangers, 0))
                   || coalesce(g.says, ''),
               count(*) OVER ()
          FROM game.banca_batch AS b
          JOIN game.banca_session AS s ON s.id = b.session_id
          JOIN game.banca_desk AS d ON d.id = s.desk_id
          LEFT JOIN (SELECT u.session_id, u.resolved_seq, sum(u.bet * {{BossJackpots.ContributionBasisPoints}} / 10000) AS share
                       FROM game.banca_bullet AS u
                       JOIN game.banca_session AS us ON us.id = u.session_id
                       JOIN game.banca_desk AS ud ON ud.id = us.desk_id
                      WHERE u.outcome IN (1, 2, 4, 5) AND ud.room_kind IN (3, 4)
                      GROUP BY u.session_id, u.resolved_seq) AS c ON c.session_id = b.session_id AND c.resolved_seq = b.seq
          LEFT JOIN (SELECT p.session_id, p.seq, sum(p.amount) AS paid, sum(p.reseed) AS reseeded
                       FROM game.banca_pop AS p
                      GROUP BY p.session_id, p.seq) AS j ON j.session_id = b.session_id AND j.seq = b.seq
         CROSS JOIN LATERAL (SELECT b.won + b.refunded - b.staked AS net,
                                    coalesce(c.share, 0) - coalesce(j.paid, 0) + coalesce(j.reseeded, 0) AS pool,
                                    (b.won + b.refunded - b.staked <> 0 OR coalesce(c.share, 0) <> 0 OR j.session_id IS NOT NULL) AS moves,
                                    b.intent_hash = sha256(convert_to(format('banca:out:%s', b.session_id), 'UTF8')) AS closing) AS v
          LEFT JOIN ledger.transaction AS x ON x.idempotency_key = format('banca:b:%s:%s', b.session_id, b.seq)
          LEFT JOIN LATERAL (SELECT coalesce(sum(e.amount) FILTER (WHERE a.kind = {{(short)AccountKind.BanCaSessionEscrow}} AND a.owner_id = b.session_id), 0) AS escrow,
                                    coalesce(sum(e.amount) FILTER (WHERE a.kind = {{(short)AccountKind.JackpotReal}} AND a.owner_id = {{DeskJackpotOwner}}), 0) AS pool,
                                    coalesce(sum(e.amount) FILTER (WHERE a.kind = {{(short)AccountKind.HouseCapital}}), 0) AS house,
                                    coalesce(sum(e.amount) FILTER (WHERE a.id IN (SELECT p.account_id FROM capped AS p WHERE p.game_id = d.game_id AND p.room_kind = d.room_kind AND p.account_id IS NOT NULL)), 0) AS pots,
                                    count(*) FILTER (WHERE NOT ((a.kind = {{(short)AccountKind.BanCaSessionEscrow}} AND a.owner_id = b.session_id)
                                                                OR (a.kind = {{(short)AccountKind.JackpotReal}} AND a.owner_id = {{DeskJackpotOwner}})
                                                                OR a.kind = {{(short)AccountKind.HouseCapital}}
                                                                OR a.id IN (SELECT p.account_id FROM capped AS p WHERE p.game_id = d.game_id AND p.room_kind = d.room_kind AND p.account_id IS NOT NULL))) AS strangers
                               FROM ledger.entry AS e
                               JOIN ledger.account AS a ON a.id = e.account_id
                              WHERE e.transaction_id = x.id) AS m ON true
          LEFT JOIN LATERAL (SELECT count(*) FILTER (WHERE r.c < 0 OR r.c > r.k
                                                       OR (r.c < r.k AND r.entry_id IS NOT NULL AND r.after <> r.full_at)
                                                       OR (r.c < r.k AND r.entry_id IS NULL AND NOT r.was_full)) AS broken,
                                    string_agg(format('; jackpot %s of the gods took %s of its share %s (%s, full at %s)', r.pot_kind, r.c, r.k,
                                                      CASE WHEN r.entry_id IS NULL THEN 'no entry' ELSE format('its entry ends at %s', r.after) END, r.full_at),
                                               '' ORDER BY r.pot_kind) AS says
                               FROM (SELECT p.pot_kind, p.full_at, p.was_full, coalesce(c.share, 0) AS k, e.id AS entry_id, e.balance_after AS after,
                                            coalesce(e.amount, 0) + coalesce(o.paid, 0) - coalesce(o.reseeded, 0) AS c
                                       FROM capped AS p
                                       LEFT JOIN ledger.entry AS e ON e.transaction_id = x.id AND e.account_id = p.account_id
                                       LEFT JOIN LATERAL (SELECT sum(w.amount) AS paid, sum(w.reseed) AS reseeded
                                                            FROM game.banca_pop AS w
                                                           WHERE w.session_id = b.session_id AND w.seq = b.seq AND w.pot_kind = p.pot_kind) AS o ON true
                                      WHERE p.game_id = d.game_id AND p.room_kind = d.room_kind) AS r
                             HAVING count(*) > 0) AS g ON true
         WHERE NOT v.closing
           AND ((g.broken IS NULL
                 AND ((v.moves AND (x.id IS NULL OR x.reference_kind IS DISTINCT FROM {{LedgerReferenceKind.BanCaSession}}
                                    OR x.reference_id IS DISTINCT FROM b.session_id OR m.escrow <> v.net OR m.pool <> v.pool
                                    OR m.house <> -v.net - v.pool OR m.strangers > 0))
                      OR (NOT v.moves AND x.id IS NOT NULL)))
                OR (g.broken IS NOT NULL
                    AND (g.broken > 0
                         OR (x.id IS NULL AND (v.net <> 0 OR j.session_id IS NOT NULL))
                         OR (x.id IS NOT NULL AND (x.reference_kind IS DISTINCT FROM {{LedgerReferenceKind.BanCaSession}} OR x.reference_id IS DISTINCT FROM b.session_id
                                                   OR m.escrow <> v.net OR m.pool <> 0 OR m.house <> -v.net - m.pots OR m.strangers > 0
                                                   OR NOT (v.net <> 0 OR j.session_id IS NOT NULL OR coalesce(c.share, 0) <> 0))))))
         ORDER BY b.session_id, b.seq
         LIMIT $1
        """;

    // What a session moved on its player's main account: its buy-in and top-ups out, what its close paid back in.
    private static readonly string BanCaMainSql = $$"""
        SELECT s.id,
               format('Bắn Cá session %s (player %s, %s): its player''s main account moved %s, the session says %s',
                      s.id, s.player_id, CASE WHEN s.status = 1 THEN 'open' ELSE 'closed' END, coalesce(m.amount, 0), v.says),
               count(*) OVER ()
          FROM game.banca_session AS s
         CROSS JOIN LATERAL (SELECT coalesce(s.cashed_out, 0) - s.buy_in - s.top_ups AS says) AS v
          LEFT JOIN LATERAL (SELECT sum(e.amount) AS amount
                               FROM ledger.transaction AS t
                               JOIN ledger.entry AS e ON e.transaction_id = t.id
                               JOIN ledger.account AS a ON a.id = e.account_id
                              WHERE t.reference_kind = {{LedgerReferenceKind.BanCaSession}} AND t.reference_id = s.id
                                AND a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = s.player_id) AS m ON true
         WHERE coalesce(m.amount, 0) <> v.says
         ORDER BY s.id
         LIMIT $1
        """;

    // Every transaction that names a session is its buy-in, one of its top-ups, one of its batches or its close: none in its name
    // under another key. (One that names a session which does not exist is RoundOrphansSql's.) A batch's key names its number: the
    // batch is looked up by its primary key — not every batch of the session keyed for every transaction, N² a session of N batches.
    private static readonly string BanCaStrangerSql = $$"""
        SELECT x.reference_id,
               format('ledger transaction %s (key %s) refers to Bắn Cá session %s, and is none of its buy-in, top-ups, batches or close',
                      x.id, x.idempotency_key, x.reference_id),
               count(*) OVER ()
          FROM ledger.transaction AS x
          JOIN game.banca_session AS s ON s.id = x.reference_id
          LEFT JOIN game.banca_batch AS b
                 ON b.session_id = s.id
                AND b.seq = CASE WHEN x.idempotency_key ~ '^banca:b:[0-9]+:[0-9]{1,9}$' THEN split_part(x.idempotency_key, ':', 4)::integer END
         WHERE x.reference_kind = {{LedgerReferenceKind.BanCaSession}}
           AND x.idempotency_key <> format('banca:in:%s', s.id)
           AND NOT (s.status = 2 AND x.idempotency_key = format('banca:out:%s', s.id))
           AND NOT EXISTS (SELECT 1 FROM generate_series(1, s.top_up_count) AS n(n) WHERE x.idempotency_key = format('banca:up:%s:%s', s.id, n.n))
           AND NOT (b.session_id IS NOT NULL AND x.idempotency_key = format('banca:b:%s:%s', s.id, b.seq))
         ORDER BY x.id
         LIMIT $1
        """;

    // Each bullet goes ONE way, once: missed (1), caught (2), refunded (3), won an award of a boss (4) or popped a jackpot (5), in a
    // batch of its session no earlier than the one that charged it; one still flying only while its session is open. A caught bullet
    // has its own catch, an awarded one its award, a popping one its pop — and only those: in the batch that resolved it, of its bet
    // (the foreign keys hold an award's and a pop's), a catch paying bet × multiplier. (What came along a catch names the catch, a
    // roar's fish their bullet's award: BanCaAlongSql, BanCaRoarSql.)
    private static readonly string BanCaBulletSql = """
        SELECT b.session_id,
               format('Bắn Cá session %s (%s, batch %s) bullet %s (bet %s, charged in batch %s): outcome %s, resolved in batch %s, its catch %s, its award %s, its pop %s',
                      b.session_id, CASE WHEN s.status = 1 THEN 'open' ELSE 'closed' END, s.batch_seq, b.bullet_id, b.bet, b.fired_seq,
                      coalesce(b.outcome::text, 'none'), coalesce(b.resolved_seq::text, 'none'),
                      CASE WHEN k.bullet_id IS NULL THEN 'none' ELSE format('fish %s in batch %s, bet %s x %s = %s', k.fish_id, k.seq, k.bet, k.multiplier, k.won) END,
                      CASE WHEN w.bullet_id IS NULL THEN 'none' ELSE format('kind %s #%s in batch %s, %s', w.kind, w.ordinal, w.seq, w.won) END,
                      CASE WHEN p.bullet_id IS NULL THEN 'none' ELSE format('pop %s in batch %s, %s', p.id, p.seq, p.amount) END),
               count(*) OVER ()
          FROM game.banca_bullet AS b
          JOIN game.banca_session AS s ON s.id = b.session_id
          LEFT JOIN game.banca_kill AS k ON k.session_id = b.session_id AND k.bullet_id = b.bullet_id AND k.via = 0
          LEFT JOIN game.banca_award AS w ON w.session_id = b.session_id AND w.bullet_id = b.bullet_id
          LEFT JOIN game.banca_pop AS p ON p.session_id = b.session_id AND p.bullet_id = b.bullet_id
         WHERE b.fired_seq NOT BETWEEN 1 AND s.batch_seq
            OR (b.outcome IS NULL AND (s.status <> 1 OR b.resolved_seq IS NOT NULL))
            OR (b.outcome IS NOT NULL AND (b.outcome NOT IN (1, 2, 3, 4, 5) OR b.resolved_seq IS NULL OR b.resolved_seq < b.fired_seq OR b.resolved_seq > s.batch_seq))
            OR coalesce(b.outcome = 2, false) <> (k.bullet_id IS NOT NULL)
            OR coalesce(b.outcome = 4, false) <> (w.bullet_id IS NOT NULL)
            OR coalesce(b.outcome = 5, false) <> (p.bullet_id IS NOT NULL)
            OR (k.bullet_id IS NOT NULL AND (k.bet <> b.bet OR k.won <> k.bet * k.multiplier OR k.seq IS DISTINCT FROM b.resolved_seq))
            OR (w.bullet_id IS NOT NULL AND w.seq IS DISTINCT FROM b.resolved_seq)
            OR (p.bullet_id IS NOT NULL AND p.seq IS DISTINCT FROM b.resolved_seq)
         ORDER BY b.session_id, b.bullet_id
         LIMIT $1
        """;

    // A session's batches are its numbers 1 to the one it stands at, and together they staked, paid and refunded what it says; so did
    // its bullets (each charged one's bet; each refunded one's), and its catches, its awards and its pops together.
    private static readonly string BanCaBatchesSql = """
        SELECT s.id,
               format('Bắn Cá session %s (batch %s; staked %s, won %s, refunded %s): its %s batches run %s to %s and sum %s, %s, %s; its bullets staked %s and refunded %s; its catches won %s, its awards %s, its pops %s',
                      s.id, s.batch_seq, s.staked, s.won, s.refunded, c.batches, coalesce(c.first::text, 'none'), coalesce(c.last::text, 'none'),
                      c.staked, c.won, c.refunded, u.staked, u.refunded, k.won, w.won, p.won),
               count(*) OVER ()
          FROM game.banca_session AS s
         CROSS JOIN LATERAL (SELECT count(*) AS batches, min(b.seq) AS first, max(b.seq) AS last, coalesce(sum(b.staked), 0) AS staked,
                                    coalesce(sum(b.won), 0) AS won, coalesce(sum(b.refunded), 0) AS refunded
                               FROM game.banca_batch AS b
                              WHERE b.session_id = s.id) AS c
         CROSS JOIN LATERAL (SELECT coalesce(sum(x.bet), 0) AS staked, coalesce(sum(x.bet) FILTER (WHERE x.outcome = 3), 0) AS refunded
                               FROM game.banca_bullet AS x
                              WHERE x.session_id = s.id) AS u
         CROSS JOIN LATERAL (SELECT coalesce(sum(x.won), 0) AS won FROM game.banca_kill AS x WHERE x.session_id = s.id) AS k
         CROSS JOIN LATERAL (SELECT coalesce(sum(x.won), 0) AS won FROM game.banca_award AS x WHERE x.session_id = s.id) AS w
         CROSS JOIN LATERAL (SELECT coalesce(sum(x.amount), 0) AS won FROM game.banca_pop AS x WHERE x.session_id = s.id) AS p
         WHERE c.batches <> s.batch_seq OR (c.batches > 0 AND (c.first <> 1 OR c.last <> s.batch_seq))
            OR c.staked <> s.staked OR c.won <> s.won OR c.refunded <> s.refunded
            OR u.staked <> s.staked OR u.refunded <> s.refunded OR k.won + w.won + p.won <> s.won
         ORDER BY s.id
         LIMIT $1
        """;

    // A laser (V342, docs/THIET-KE-BAN-CA.md §9.1) paid what its row says: fired, its beam's fish — each at the laser's bet, the
    // foreign key holds it — worth exactly what it spent (at most its budget, the row's CHECK), all in the batch that fired it;
    // held or expired, no fish at all. A laser whose firing session was compacted has its fish gone with that session.
    private static readonly string BanCaLaserSql = """
        SELECT coalesce(l.fired_session_id, l.granted_session_id),
               format('Bắn Cá laser %s (player %s, status %s, bet %s, budget %s, spent %s): its beam killed %s fish worth %s, %s of them outside the batch that fired it',
                      l.id, l.player_id, l.status, l.bet, l.budget, coalesce(l.spent::text, 'none'), k.fish, k.worth, k.strays),
               count(*) OVER ()
          FROM game.banca_laser AS l
         CROSS JOIN LATERAL (SELECT count(*) AS fish, coalesce(sum(x.multiplier), 0) AS worth,
                                    count(*) FILTER (WHERE x.session_id IS DISTINCT FROM l.fired_session_id OR x.seq IS DISTINCT FROM l.fired_seq) AS strays
                               FROM game.banca_kill AS x
                              WHERE x.laser_id = l.id) AS k
         WHERE (l.status = 2 AND EXISTS (SELECT 1 FROM game.banca_session AS s WHERE s.id = l.fired_session_id) AND (k.worth <> l.spent OR k.strays > 0))
            OR (l.status <> 2 AND k.fish > 0)
         ORDER BY 1, l.id
         LIMIT $1
        """;

    // What a catch took along came with a special fish of its desk's version that takes fish along, by its rule (docs/THIET-KE-BAN-CA.md
    // §9.1, §2.8): the bomb's blast the version's plain fish only, at most its largest budget; the king its soldiers, at most eight; a
    // school's leader its own followers, at most its school; Trấn Hải Thần its four guards. Each version by its own rules
    // (BanCaAlongRows, BanCaAlongBounds: the desk's game id), never the union of the versions'. (Its bullet, its bet and its batch are the
    // catch's: the foreign key holds them.) One pass: each fish taken along joined to its catch by the catch's primary key — not every
    // catch of the desk scanned for each catch, K² a desk.
    private static readonly string BanCaAlongSql = $$"""
        SELECT a.session_id,
               format('Bắn Cá session %s: fish %s (kind %s, game %s) caught in batch %s took along %s fish worth %s, %s of a kind it does not take',
                      a.session_id, a.fish_id, a.fish_kind, a.game_id, a.seq, a.fish, a.worth, a.strangers),
               count(*) OVER ()
          FROM (SELECT c.session_id, c.fish_id, c.fish_kind, c.seq, d.game_id,
                       count(*) AS fish, coalesce(sum(x.multiplier), 0) AS worth,
                       count(*) FILTER (WHERE r.along_kind IS NULL) AS strangers
                  FROM game.banca_kill AS x
                  JOIN game.banca_kill AS c ON c.desk_id = x.desk_id AND c.fish_id = x.cause_fish_id
                  JOIN game.banca_desk AS d ON d.id = c.desk_id
                  LEFT JOIN (VALUES {{BanCaAlongRows}}) AS r(game_id, cause_kind, along_kind)
                         ON r.game_id = d.game_id AND r.cause_kind = c.fish_kind AND r.along_kind = x.fish_kind
                 WHERE x.cause_fish_id IS NOT NULL
                 GROUP BY c.desk_id, c.fish_id, c.session_id, c.fish_kind, c.seq, d.game_id) AS a
          LEFT JOIN (VALUES {{BanCaAlongBounds}}) AS b(game_id, cause_kind, most_fish, most_worth)
                 ON b.game_id = a.game_id AND b.cause_kind = a.fish_kind
         WHERE a.strangers > 0 OR a.fish > b.most_fish OR a.worth > b.most_worth
         ORDER BY a.session_id, a.fish_id
         LIMIT $1
        """;

    // A pop (V343, docs/THIET-KE-BAN-CA.md §10.1) is of its desk's room and paid what its jackpot held — its room's one, or the god's its
    // cause names (V605: the pop's pot): the jackpot's own entry in
    // the popping batch's transaction tells what it held before (balance_after − amount) — a pop whose seed and share exactly make up
    // what it paid moves the jackpot nothing, and BanCaBatchSql holds that. The dragon's pop is the seventh ball of its visit: its
    // session holds the six before it.
    private static readonly string BanCaPopSql = $$"""
        SELECT p.session_id,
               format('Bắn Cá pop %s (room %s, session %s batch %s, cause %s) paid %s at a desk of room %s; its jackpot held %s before the batch; its session holds %s balls of the visit',
                      p.id, p.room_kind, p.session_id, p.seq, p.cause, p.amount, d.room_kind, coalesce((e.balance_after - e.amount)::text, 'unknown'), coalesce(n.balls, 0)),
               count(*) OVER ()
          FROM game.banca_pop AS p
          JOIN game.banca_session AS s ON s.id = p.session_id
          JOIN game.banca_desk AS d ON d.id = s.desk_id
          LEFT JOIN ledger.transaction AS x ON x.idempotency_key = format('banca:b:%s:%s', p.session_id, p.seq)
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.JackpotReal}} AND a.owner_id = {{BanCaGame.JackpotOwnerSql("d.game_id", "p.room_kind", "p.pot_kind")}}
          LEFT JOIN ledger.entry AS e ON e.transaction_id = x.id AND e.account_id = a.id
          LEFT JOIN LATERAL (SELECT count(*) AS balls
                               FROM game.banca_award AS w
                              WHERE w.session_id = p.session_id AND w.desk_id = p.desk_id AND w.boss_fish_id = p.boss_fish_id
                                AND w.kind = {{(short)BanCaAwardKind.Ball}}) AS n ON p.cause = {{(short)BanCaPopCause.DragonBall}}
         WHERE p.room_kind <> d.room_kind
            OR (e.id IS NOT NULL AND e.balance_after - e.amount <> p.amount)
            OR (p.cause = {{(short)BanCaPopCause.DragonBall}} AND coalesce(n.balls, 0) <> {{DragonBalls.ForJackpot - 1}})
         ORDER BY p.session_id, p.id
         LIMIT $1
        """;

    // A version's room jackpot (owner the version's game id × 10^9 + its pot × 1 000 + the room; pot 0 a room's one, V605) moves only by its
    // seed (BanCaSessionStore.SeedKeySql) and
    // the batches of the sessions at that version's desks of that room: no other transaction moves it a coin. Read from the LEDGER, by
    // each version's whole range of owners — [game × 10^9, (game + 1) × 10^9) for every game of BanCaVersions.All, ranges that never
    // meet — not from game.banca_jackpot: an account of the range that no row of game.banca_jackpot names (room 1's, a room the version
    // does not have) is read too, and every entry on it is named, none forgiven — no seed and no batch makes one. Named by its owner.
    private static readonly string BanCaJackpotMovesSql = $$"""
        SELECT a.owner_id,
               format('Bắn Cá jackpot of game %s room %s (account %s%s): ledger transaction %s (key %s) moved it %s, and is neither its seed nor a batch of a session in its room',
                      g.game_id,
                      CASE WHEN (a.owner_id - g.first_owner) / 1000 = 0 THEN (a.owner_id - g.first_owner)::text
                           ELSE format('%s pot %s', (a.owner_id - g.first_owner) % 1000, (a.owner_id - g.first_owner) / 1000) END,
                      a.id, CASE WHEN j.game_id IS NULL THEN ', a room without a jackpot of the game' ELSE '' END,
                      x.id, x.idempotency_key, e.amount),
               count(*) OVER ()
          FROM (VALUES {{BanCaJackpotOwnerRanges}}) AS g(game_id, first_owner, next_owner)
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.JackpotReal}} AND a.owner_id >= g.first_owner AND a.owner_id < g.next_owner
          LEFT JOIN game.banca_jackpot AS j
                 ON j.game_id = g.game_id AND j.room_kind = (a.owner_id - g.first_owner) % 1000 AND j.pot_kind = (a.owner_id - g.first_owner) / 1000
          JOIN ledger.entry AS e ON e.account_id = a.id
          JOIN ledger.transaction AS x ON x.id = e.transaction_id
          LEFT JOIN game.banca_session AS s ON x.reference_kind = {{LedgerReferenceKind.BanCaSession}} AND s.id = x.reference_id
          LEFT JOIN game.banca_desk AS d ON d.id = s.desk_id
         WHERE j.game_id IS NULL
            OR (x.idempotency_key <> {{BanCaSessionStore.SeedKeySql("j.game_id", "j.room_kind", "j.pot_kind")}}
                AND NOT ((d.game_id, d.room_kind) IS NOT DISTINCT FROM (j.game_id, j.room_kind) AND x.idempotency_key LIKE format('banca:b:%s:%%', s.id)))
         ORDER BY 1, x.id
         LIMIT $1
        """;

    // Each version's room jackpot that was written holds its seed at the least: the seed came first (BanCaSessionStore.SeedJackpotAsync,
    // before the room's first desk), and a pop seeds it again in the same transaction. A god's (V605) never went above where it is full,
    // in any entry still kept (R1 of the portal lead's D2). Every row of game.banca_jackpot, named by its owner.
    private static readonly string BanCaJackpotSeedSql = $$"""
        SELECT a.owner_id,
               CASE WHEN a.balance < j.seed AND a.entry_seq > 0
                    THEN format('Bắn Cá jackpot of game %s room %s holds %s, under its seed %s', j.game_id, j.room_kind, a.balance, j.seed)
                    ELSE format('Bắn Cá jackpot of game %s room %s pot %s held %s, above where it is full %s', j.game_id, j.room_kind, j.pot_kind, f.most, j.full_at) END,
               count(*) OVER ()
          FROM game.banca_jackpot AS j
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.JackpotReal}} AND a.owner_id = {{PotJackpotOwner("j")}}
          LEFT JOIN LATERAL (SELECT max(e.balance_after) AS most FROM ledger.entry AS e WHERE e.account_id = a.id AND j.full_at IS NOT NULL) AS f ON true
         WHERE (a.balance < j.seed AND a.entry_seq > 0)
            OR f.most > j.full_at
         ORDER BY 1
         LIMIT $1
        """;

    // An item of the golden god (award kind 5, V605; docs/THIET-KE-BAN-CA.md §2.9) only at a desk of a room of the gods — its jackpots full
    // somewhere (Hải Thần's room 4). Its pay is its row's CHECK's (its ItemID's multiplier of its bet); its bullet's one way BanCaBulletSql's.
    // Read through ix_banca_award_god_item (V606): the items only.
    private static readonly string BanCaGodItemSql = $$"""
        SELECT w.session_id,
               format('Bắn Cá session %s bullet %s (batch %s): an item of the golden god (#%s, x%s, %s) at desk %s of game %s room %s, which is no room of the gods',
                      w.session_id, w.bullet_id, w.seq, w.ordinal, w.multiplier, w.won, w.desk_id, d.game_id, d.room_kind),
               count(*) OVER ()
          FROM game.banca_award AS w
          JOIN game.banca_desk AS d ON d.id = w.desk_id
         WHERE w.kind = {{(short)BanCaAwardKind.GodItem}}
           AND NOT EXISTS (SELECT 1 FROM game.banca_jackpot AS j WHERE j.game_id = d.game_id AND j.room_kind = d.room_kind AND j.full_at IS NOT NULL)
         ORDER BY w.session_id, w.bullet_id
         LIMIT $1
        """;

    // The golden frog's roar (its first stage, docs §10.1) killed the screen's fish as the bomb's blast does: its desk's version's plain
    // fish only, worth at most the roar's budget, its award's ×60. (Its fish name the roar of their bullet: the trigger trg_banca_kill_roar
    // holds that.)
    private static readonly string BanCaRoarSql = $$"""
        SELECT w.session_id,
               format('Bắn Cá session %s: the frog''s roar of bullet %s (batch %s, budget %s) killed %s fish worth %s, %s of a kind it does not take',
                      w.session_id, w.bullet_id, w.seq, w.multiplier, k.fish, k.worth, k.strangers),
               count(*) OVER ()
          FROM game.banca_award AS w
          JOIN game.banca_desk AS d ON d.id = w.desk_id
         CROSS JOIN LATERAL (SELECT count(*) AS fish, coalesce(sum(x.multiplier), 0) AS worth,
                                    count(*) FILTER (WHERE NOT {{PlainOfVersion("d.game_id", "x.fish_kind")}}) AS strangers
                               FROM game.banca_kill AS x
                              WHERE x.session_id = w.session_id AND x.seq = w.seq AND x.bullet_id = w.bullet_id AND x.via = 3) AS k
         WHERE w.kind = {{(short)BanCaAwardKind.FrogStage}} AND w.ordinal = 1 AND (k.worth > w.multiplier OR k.strangers > 0)
         ORDER BY w.session_id, w.bullet_id
         LIMIT $1
        """;

    // A frog gun (V345, docs §10.1) was granted by its session's frog pop — the foreign key holds the pop, of its session, in its batch;
    // here: the frog's (cause 2, 3), at its room's lowest bullet, with the gun's bullets — and fired what its shots say, as many as it
    // counts, none well after its time (a batch checks the time when it starts). Live only while its session is open.
    private static readonly string BanCaCannonSql = $$"""
        SELECT c.session_id,
               format('Bắn Cá frog gun %s (session %s, pop %s of cause %s; bet %s, the room''s lowest %s; %s bullets, %s fired, status %s): %s shots, %s after its time; its session %s',
                      c.id, c.session_id, c.pop_id, p.cause, c.bet, r.bets[1], c.bullets, c.fired, c.status, n.shots, n.late,
                      CASE WHEN s.status = 1 THEN 'open' ELSE 'closed' END),
               count(*) OVER ()
          FROM game.banca_cannon AS c
          JOIN game.banca_pop AS p ON p.id = c.pop_id
          JOIN game.banca_session AS s ON s.id = c.session_id
          JOIN game.banca_desk AS d ON d.id = s.desk_id
          JOIN game.banca_room AS r ON r.game_id = d.game_id AND r.room_kind = d.room_kind
         CROSS JOIN LATERAL (SELECT count(*) AS shots, count(*) FILTER (WHERE x.fired_at > c.expires_at + interval '30 seconds') AS late
                               FROM game.banca_cannon_shot AS x
                              WHERE x.cannon_id = c.id) AS n
         WHERE p.cause NOT IN ({{(short)BanCaPopCause.FrogStage}}, {{(short)BanCaPopCause.FrogCritical}})
            OR c.bet <> r.bets[1]
            OR c.bullets <> {{FrogCannon.Bullets}}
            OR n.shots <> c.fired
            OR n.late > 0
            OR (c.status = 1 AND s.status <> 1)
         ORDER BY c.session_id, c.id
         LIMIT $1
        """;

    // Each free bullet goes one way, once: missed (1), caught (2) or dropped (3), no earlier than the batch that fired it and no later
    // than the batch its session stands at; one still flying only while its session is open. A caught one has its catch (via 4) — and
    // only a caught one: in the batch that resolved it, a plain fish of its desk's version (the row's CHECK holds the pay and the gun's
    // multiplier).
    private static readonly string BanCaCannonShotSql = $$"""
        SELECT x.session_id,
               format('Bắn Cá session %s (%s, batch %s) free bullet %s (gun %s, fired in batch %s): outcome %s, resolved in batch %s, its catch %s',
                      x.session_id, CASE WHEN s.status = 1 THEN 'open' ELSE 'closed' END, s.batch_seq, x.bullet_id, x.cannon_id, x.fired_seq,
                      coalesce(x.outcome::text, 'none'), coalesce(x.resolved_seq::text, 'none'),
                      CASE WHEN k.cannon_bullet_id IS NULL THEN 'none' ELSE format('fish %s (kind %s) in batch %s, x%s x%s', k.fish_id, k.fish_kind, k.seq, k.multiplier, k.boost) END),
               count(*) OVER ()
          FROM game.banca_cannon_shot AS x
          JOIN game.banca_session AS s ON s.id = x.session_id
          JOIN game.banca_desk AS d ON d.id = s.desk_id
          LEFT JOIN game.banca_kill AS k ON k.session_id = x.session_id AND k.cannon_bullet_id = x.bullet_id AND k.via = 4
         WHERE x.fired_seq NOT BETWEEN 1 AND s.batch_seq
            OR (x.outcome IS NULL AND s.status <> 1)
            OR x.resolved_seq > s.batch_seq
            OR coalesce(x.outcome = 2, false) <> (k.cannon_bullet_id IS NOT NULL)
            OR (k.cannon_bullet_id IS NOT NULL AND (k.seq IS DISTINCT FROM x.resolved_seq OR NOT {{PlainOfVersion("d.game_id", "k.fish_kind")}}))
         ORDER BY x.session_id, x.bullet_id
         LIMIT $1
        """;

    // Trấn Hải Thần (docs/THIET-KE-BAN-CA.md §2.8, V601) only at a desk of a version that has it (BanCaRules.HasKind): each piece of its
    // armour (an award of kind 4 above the fin's 1) broken once — V602's index —, in its order (shield, trident, bracer, helmet: their
    // ItemIDs 5, 4, 2, 3), one after another in time; its row (game.banca_miniboss) there with any piece, its stage at least the last
    // piece in that order (a compaction takes a session's pieces with it, the stage keeps them); caught (its kill, the gem's ×150 by a
    // bullet, never lucky) only with its row at 5. Read from its awards and its rows — a few a parade —, its kill by its primary key.
    // Named by its desk.
    private static readonly string BanCaMiniBossSql = $$"""
        SELECT b.desk_id,
               format('Bắn Cá desk %s (game %s) Trấn Hải Thần %s: its row %s; its pieces (ItemIDs, in the order written) %s, %s of them out of order; its catch %s',
                      b.desk_id, d.game_id, b.boss_fish_id, coalesce('at stage ' || m.stage::text, 'none'), coalesce(w.ordinals, 'none'), w.reversed,
                      CASE WHEN k.fish_id IS NULL THEN 'none' ELSE format('kind %s via %s x%s lucky %s', k.fish_kind, k.via, k.multiplier, k.lucky) END),
               count(*) OVER ()
          FROM (SELECT desk_id, boss_fish_id FROM game.banca_award WHERE kind = {{(short)BanCaAwardKind.BossItem}}
                UNION
                SELECT desk_id, boss_fish_id FROM game.banca_miniboss) AS b
          JOIN game.banca_desk AS d ON d.id = b.desk_id
          LEFT JOIN game.banca_miniboss AS m ON m.desk_id = b.desk_id AND m.boss_fish_id = b.boss_fish_id
         CROSS JOIN LATERAL (SELECT count(*) AS pieces, count(DISTINCT y.place) AS places, coalesce(max(y.place), 0) AS last,
                                    count(*) FILTER (WHERE y.place < y.before) AS reversed,
                                    string_agg(y.ordinal::text, ',' ORDER BY y.won_at, y.bullet_id) AS ordinals
                               FROM (SELECT x.ordinal, x.won_at, x.bullet_id, array_position({{MiniBossOrderSql}}, x.ordinal::integer) AS place,
                                            lag(array_position({{MiniBossOrderSql}}, x.ordinal::integer)) OVER (ORDER BY x.won_at, x.bullet_id) AS before
                                       FROM game.banca_award AS x
                                      WHERE x.desk_id = b.desk_id AND x.boss_fish_id = b.boss_fish_id
                                        AND x.kind = {{(short)BanCaAwardKind.BossItem}} AND x.ordinal <> {{(int)MiniBossItem.Fin}}) AS y) AS w
          LEFT JOIN game.banca_kill AS k ON k.desk_id = b.desk_id AND k.fish_id = b.boss_fish_id
         WHERE d.game_id NOT IN ({{MiniBossVersions}})
            OR (w.pieces > 0 AND m.desk_id IS NULL)
            OR w.places <> w.pieces OR w.reversed > 0
            OR w.last > coalesce(m.stage, 0)
            OR (k.fish_id IS NOT NULL AND (m.stage IS DISTINCT FROM {{MiniBoss.BreakOrder.Count + 1}} OR k.fish_kind <> {{MiniBoss.Kind}} OR k.via <> 0
                                           OR k.multiplier <> {{MiniBoss.GemMultiplier}} OR k.lucky <> {{LuckyFish.None}}))
         ORDER BY 1, b.boss_fish_id
         LIMIT $1
        """;

    // A lucky fish (docs/THIET-KE-BAN-CA.md §2.8, V601): only at a desk of a version and room whose world draws them (WorldPlan.LuckyPercent),
    // a plain fish of that version, caught by a bullet (via 0) or a laser's beam (via 2) — never taken along: a bomb spares it (the row's
    // CHECK says so too). Its times are in its multiplier (the CHECK). Read through ix_banca_kill_lucky (V602): the lucky fish only.
    private static readonly string BanCaLuckySql = $$"""
        SELECT k.session_id,
               format('Bắn Cá session %s: fish %s (kind %s, x%s, lucky %s, via %s) at a desk of game %s room %s, where no such fish is lucky',
                      k.session_id, k.fish_id, k.fish_kind, k.multiplier, k.lucky, k.via, d.game_id, d.room_kind),
               count(*) OVER ()
          FROM game.banca_kill AS k
          JOIN game.banca_desk AS d ON d.id = k.desk_id
         WHERE k.lucky > {{LuckyFish.None}}
           AND (k.via NOT IN (0, 2) OR (d.game_id, d.room_kind, k.fish_kind) NOT IN (VALUES {{BanCaLuckyRows}}))
         ORDER BY k.session_id, k.fish_id
         LIMIT $1
        """;

    // The jackpot of a batch's room: its desk's version's (BanCaGame.JackpotOwnerOf, from the desk's own game id).
    private static string DeskJackpotOwner => BanCaGame.JackpotOwnerSql("d.game_id", "d.room_kind");

    // The owner of the jackpot a row of game.banca_jackpot (alias <row>) names: its game's, its room's, its pot's (pot 0: as before V605).
    private static string PotJackpotOwner(string row) => BanCaGame.JackpotOwnerSql($"{row}.game_id", $"{row}.room_kind", $"{row}.pot_kind");

    // Each version's range of jackpot owners, as SQL rows (game id, first owner, the next game's first owner): BanCaGame.JackpotOwnerBaseOf.
    private static string BanCaJackpotOwnerRanges => string.Join(", ", BanCaVersions.All.Select(game =>
        $"({game}::smallint, {BanCaGame.JackpotOwnerBaseOf(game)}::bigint, {BanCaGame.JackpotOwnerBaseOf((short)(game + 1))}::bigint)"));

    // Whether a fish of kind <kind> is plain in the version of game <game> (docs/THIET-KE-BAN-CA.md §2.6, SpecialFish.Blastable): what its
    // blast, its beam, its roar and its free bullets take. SQL over the versions' rows (game id, kind), never the union of their kinds.
    private static string PlainOfVersion(string game, string kind) => $"({game}, {kind}) IN (VALUES {BanCaPlainRows})";

    private static string BanCaPlainRows => string.Join(", ", BanCaRules.All.SelectMany(rules => rules.Kinds
        .Where(kind => SpecialFish.Blastable(rules, kind.Kind))
        .Select(kind => $"({rules.GameId}::smallint, {kind.Kind})")));

    // What a catch takes along in each version, as SQL rows (game id, the caught kind, a kind it takes): the bomb the version's plain fish,
    // the king its soldiers, a school's leader its followers, Trấn Hải Thần its guards — each where the version has it.
    private static string BanCaAlongRows => string.Join(", ", AlongRules.SelectMany(rule => rule.Takes
        .Select(along => $"({rule.GameId}::smallint, {rule.Cause}, {along})")));

    // The most each takes, as SQL rows (game id, the caught kind, the most fish, the most worth; null: no bound of its own): the bomb its
    // largest budget, the king eight soldiers, a leader its school, Trấn Hải Thần its four guards.
    private static string BanCaAlongBounds => string.Join(", ", AlongRules.Select(rule =>
        $"({rule.GameId}::smallint, {rule.Cause}, {rule.MostFish?.ToString(CultureInfo.InvariantCulture) ?? "NULL"}::bigint, {rule.MostWorth?.ToString(CultureInfo.InvariantCulture) ?? "NULL"}::bigint)"));

    // Each version's rules of what comes along a catch (docs §9.1, §2.8): its own kinds, its own parades' schools. A leader that takes two
    // kinds along in one version's parades has no one rule: none may.
    private static IEnumerable<(short GameId, int Cause, IReadOnlyList<int> Takes, int? MostFish, int? MostWorth)> AlongRules => BanCaRules.All
        .SelectMany(rules =>
        {
            var plain = rules.Kinds.Where(kind => SpecialFish.Blastable(rules, kind.Kind)).Select(kind => kind.Kind).ToList();
            var schools = rules.Parades
                .SelectMany(shape => shape.Schools.Select(school =>
                    (Leader: shape.SlotKinds[school.LeaderSlot], Follower: shape.SlotKinds[school.FirstFollower], school.Followers)))
                .GroupBy(school => school.Leader)
                .Select(group => group.Select(school => school.Follower).Distinct().Count() == 1
                    ? (rules.GameId, Cause: group.Key, Takes: (IReadOnlyList<int>)new List<int> { group.First().Follower }, MostFish: (int?)group.Max(school => school.Followers), MostWorth: (int?)null)
                    : throw new InvalidOperationException($"School leader {group.Key} of game {rules.GameId} takes two kinds along."));
            var rest = new List<(short GameId, int Cause, IReadOnlyList<int> Takes, int? MostFish, int? MostWorth)>();
            if (rules.HasKind(FishKinds.BombFish))
            {
                rest.Add((rules.GameId, FishKinds.BombFish, plain, null, SpecialFish.BombMostBudget));
            }

            if (rules.HasKind(FishKinds.KingFish))
            {
                rest.Add((rules.GameId, FishKinds.KingFish, [SpecialFish.SoldierKind], SpecialFish.KingSoldiers, null));
            }

            if (rules.HasKind(MiniBoss.Kind))
            {
                rest.Add((rules.GameId, MiniBoss.Kind, MiniBoss.GuardKinds, MiniBoss.GuardKinds.Count, null));
            }

            return rest.Concat(schools);
        });

    // The versions that have Trấn Hải Thần, as SQL (their game ids), and its pieces' order (their ItemIDs) as an SQL array.
    private static string MiniBossVersions => string.Join(", ", BanCaRules.All.Where(rules => rules.HasKind(MiniBoss.Kind)).Select(rules => rules.GameId));

    private static string MiniBossOrderSql => $"ARRAY[{string.Join(", ", MiniBoss.BreakOrder.Select(item => (int)item))}]";

    // Where a fish may be lucky, as SQL rows (game id, room, kind): each room whose world draws lucky fish (WorldPlan.LuckyPercent), its
    // version's plain fish of a normal phase (FishSchedule.LuckOf: a fixed or a ranged one).
    private static string BanCaLuckyRows => string.Join(", ", BanCaRules.All.SelectMany(rules => rules.Rooms
        .Where(room => rules.PlanOf(room).LuckyPercent > 0)
        .SelectMany(room => rules.Kinds
            .Where(kind => kind.Role is FishRole.Fixed or FishRole.Ranged)
            .Select(kind => $"({rules.GameId}::smallint, {(short)room}::smallint, {kind.Kind})"))));

    // A seat that stops firing is sent away after minutes (Q10) and the sweep closes a session nobody holds: one open half an hour
    // with no batch means no host serves it — told every run, for an operator to look at; its money is safe in its escrow, so it
    // is no violation and leaves a run clean (ReconciliationNotice, as a game left closed by its switch).
    private static readonly string BanCaIdleNoticeSql = """
        SELECT s.id,
               format('Bắn Cá session %s (player %s, desk %s, seat %s) has been open since %s, its last batch %s: the idle kick and the sweep close such a session within minutes — look at the hosts',
                      s.id, s.player_id, s.desk_id, s.seat, s.opened_at, coalesce(s.last_batch_at::text, 'never'))
          FROM game.banca_session AS s
         WHERE s.status = 1 AND coalesce(s.last_batch_at, s.opened_at) < clock_timestamp() - interval '30 minutes'
         ORDER BY s.id
         LIMIT $1
        """;
}

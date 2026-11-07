using Games.BanCa;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Reconciliation;

// Bắn Cá (docs/THIET-KE-BAN-CA.md §6, §13): a session keeps the player's whole buy-in in its own escrow (kind 72, owner = the
// session's id) and every ledger transaction of a session references it (BanCaSession, the session's id): its buy-in and its
// top-ups (banca:in:<id>, banca:up:<id>:<n>: main account → escrow), each batch whose money does not net to nothing
// (banca:b:<id>:<seq>: escrow ↔ house), its close (banca:out:<id>: the bullets still flying refunded house → escrow, the escrow
// back to the main account). Each check reads game.banca_* against the ledger's own entries in the same snapshot as the others —
// a batch commits its rows and its entries together — and names the session that breaks it. What a compaction took is gone with
// its rows and its transactions alike (V341): the balances keep it, and the ledger's own checks hold them to it.
public sealed partial class LedgerReconciler
{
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

    // Each batch moved what its row says, in its own transaction: the escrow its catches and refunds less its charges, the house the
    // opposite, no other account a coin. A batch whose money nets to nothing has no transaction. The close's batch (the bullets it
    // refunded) is the close's: its money is in banca:out, which BanCaMainSql and BanCaEscrowSql read.
    private static readonly string BanCaBatchSql = $$"""
        SELECT b.session_id,
               format('Bắn Cá session %s batch %s: it says %s to the escrow; its transaction %s moved the escrow %s and the house %s (%s entries on other accounts)',
                      b.session_id, b.seq, v.net, coalesce(x.id::text, 'none'), coalesce(m.escrow, 0), coalesce(m.house, 0), coalesce(m.strangers, 0)),
               count(*) OVER ()
          FROM game.banca_batch AS b
         CROSS JOIN LATERAL (SELECT b.won + b.refunded - b.staked AS net,
                                    b.intent_hash = sha256(convert_to(format('banca:out:%s', b.session_id), 'UTF8')) AS closing) AS v
          LEFT JOIN ledger.transaction AS x ON x.idempotency_key = format('banca:b:%s:%s', b.session_id, b.seq)
          LEFT JOIN LATERAL (SELECT coalesce(sum(e.amount) FILTER (WHERE a.kind = {{(short)AccountKind.BanCaSessionEscrow}} AND a.owner_id = b.session_id), 0) AS escrow,
                                    coalesce(sum(e.amount) FILTER (WHERE a.kind = {{(short)AccountKind.HouseCapital}}), 0) AS house,
                                    count(*) FILTER (WHERE NOT ((a.kind = {{(short)AccountKind.BanCaSessionEscrow}} AND a.owner_id = b.session_id)
                                                                OR a.kind = {{(short)AccountKind.HouseCapital}})) AS strangers
                               FROM ledger.entry AS e
                               JOIN ledger.account AS a ON a.id = e.account_id
                              WHERE e.transaction_id = x.id) AS m ON true
         WHERE NOT v.closing
           AND ((v.net <> 0 AND (x.id IS NULL OR x.reference_kind IS DISTINCT FROM {{LedgerReferenceKind.BanCaSession}}
                                 OR x.reference_id IS DISTINCT FROM b.session_id OR m.escrow <> v.net OR m.house <> -v.net OR m.strangers > 0))
                OR (v.net = 0 AND x.id IS NOT NULL))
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
    // under another key. (One that names a session which does not exist is RoundOrphansSql's.)
    private static readonly string BanCaStrangerSql = $$"""
        SELECT x.reference_id,
               format('ledger transaction %s (key %s) refers to Bắn Cá session %s, and is none of its buy-in, top-ups, batches or close',
                      x.id, x.idempotency_key, x.reference_id),
               count(*) OVER ()
          FROM ledger.transaction AS x
          JOIN game.banca_session AS s ON s.id = x.reference_id
         WHERE x.reference_kind = {{LedgerReferenceKind.BanCaSession}}
           AND x.idempotency_key <> format('banca:in:%s', s.id)
           AND NOT (s.status = 2 AND x.idempotency_key = format('banca:out:%s', s.id))
           AND NOT EXISTS (SELECT 1 FROM generate_series(1, s.top_up_count) AS n(n) WHERE x.idempotency_key = format('banca:up:%s:%s', s.id, n.n))
           AND NOT EXISTS (SELECT 1 FROM game.banca_batch AS b WHERE b.session_id = s.id AND x.idempotency_key = format('banca:b:%s:%s', s.id, b.seq))
         ORDER BY x.id
         LIMIT $1
        """;

    // Each bullet goes ONE way, once: missed (1), caught (2) or refunded (3), in a batch of its session no earlier than the one that
    // charged it; one still flying only while its session is open. A caught bullet has its catch — and only a caught one: of its
    // bet, paying bet × multiplier, in the batch that resolved it. (What its catch took along names the catch: BanCaAlongSql.)
    private static readonly string BanCaBulletSql = """
        SELECT b.session_id,
               format('Bắn Cá session %s (%s, batch %s) bullet %s (bet %s, charged in batch %s): outcome %s, resolved in batch %s, its catch %s',
                      b.session_id, CASE WHEN s.status = 1 THEN 'open' ELSE 'closed' END, s.batch_seq, b.bullet_id, b.bet, b.fired_seq,
                      coalesce(b.outcome::text, 'none'), coalesce(b.resolved_seq::text, 'none'),
                      CASE WHEN k.bullet_id IS NULL THEN 'none' ELSE format('fish %s in batch %s, bet %s x %s = %s', k.fish_id, k.seq, k.bet, k.multiplier, k.won) END),
               count(*) OVER ()
          FROM game.banca_bullet AS b
          JOIN game.banca_session AS s ON s.id = b.session_id
          LEFT JOIN game.banca_kill AS k ON k.session_id = b.session_id AND k.bullet_id = b.bullet_id AND k.cause_fish_id IS NULL
         WHERE b.fired_seq NOT BETWEEN 1 AND s.batch_seq
            OR (b.outcome IS NULL AND (s.status <> 1 OR b.resolved_seq IS NOT NULL))
            OR (b.outcome IS NOT NULL AND (b.outcome NOT IN (1, 2, 3) OR b.resolved_seq IS NULL OR b.resolved_seq < b.fired_seq OR b.resolved_seq > s.batch_seq))
            OR coalesce(b.outcome = 2, false) <> (k.bullet_id IS NOT NULL)
            OR (k.bullet_id IS NOT NULL AND (k.bet <> b.bet OR k.won <> k.bet * k.multiplier OR k.seq IS DISTINCT FROM b.resolved_seq))
         ORDER BY b.session_id, b.bullet_id
         LIMIT $1
        """;

    // A session's batches are its numbers 1 to the one it stands at, and together they staked, paid and refunded what it says; so did
    // its bullets (each charged one's bet; each refunded one's) and its catches.
    private static readonly string BanCaBatchesSql = """
        SELECT s.id,
               format('Bắn Cá session %s (batch %s; staked %s, won %s, refunded %s): its %s batches run %s to %s and sum %s, %s, %s; its bullets staked %s and refunded %s; its catches won %s',
                      s.id, s.batch_seq, s.staked, s.won, s.refunded, c.batches, coalesce(c.first::text, 'none'), coalesce(c.last::text, 'none'),
                      c.staked, c.won, c.refunded, u.staked, u.refunded, k.won),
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
         WHERE c.batches <> s.batch_seq OR (c.batches > 0 AND (c.first <> 1 OR c.last <> s.batch_seq))
            OR c.staked <> s.staked OR c.won <> s.won OR c.refunded <> s.refunded
            OR u.staked <> s.staked OR u.refunded <> s.refunded OR k.won <> s.won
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

    // What a catch took along came with a special fish that takes fish along, by its rule (docs/THIET-KE-BAN-CA.md §9.1): the bomb's
    // blast plain fish only, at most its largest budget; the king its soldiers, at most eight; a school's leader its own followers,
    // at most its school. (Its bullet, its bet and its batch are the catch's: the foreign key holds them.)
    private static readonly string BanCaAlongSql = $$"""
        SELECT c.session_id,
               format('Bắn Cá session %s: fish %s (kind %s) caught in batch %s took along %s fish worth %s, %s of a kind it does not take',
                      c.session_id, c.fish_id, c.fish_kind, c.seq, a.fish, a.worth, a.strangers),
               count(*) OVER ()
          FROM game.banca_kill AS c
         CROSS JOIN LATERAL (SELECT count(*) AS fish, coalesce(sum(x.multiplier), 0) AS worth,
                                    count(*) FILTER (WHERE NOT CASE c.fish_kind
                                                               WHEN {{FishKinds.BombFish}} THEN x.fish_kind IN ({{BlastableKinds}})
                                                               WHEN {{FishKinds.KingFish}} THEN x.fish_kind = {{SpecialFish.SoldierKind}}
                                                               {{LeaderFollowerCases}}
                                                               ELSE false END) AS strangers
                               FROM game.banca_kill AS x
                              WHERE x.desk_id = c.desk_id AND x.cause_fish_id = c.fish_id) AS a
         WHERE a.fish > 0
           AND (a.strangers > 0
                OR (c.fish_kind = {{FishKinds.BombFish}} AND a.worth > {{SpecialFish.BombMostBudget}})
                OR (c.fish_kind = {{FishKinds.KingFish}} AND a.fish > {{SpecialFish.KingSoldiers}})
                {{LeaderSchoolBounds}})
         ORDER BY c.session_id, c.fish_id
         LIMIT $1
        """;

    private static string BlastableKinds => string.Join(", ", FishKinds.All.Where(kind => SpecialFish.Blastable(kind.Kind)).Select(kind => kind.Kind));

    private static string LeaderFollowerCases => string.Join(" ", Parades.Of(4).Schools.Select(school =>
        $"WHEN {Parades.Of(4).SlotKinds[school.LeaderSlot]} THEN x.fish_kind = {Parades.Of(4).SlotKinds[school.FirstFollower]}"));

    private static string LeaderSchoolBounds => string.Join(" ", Parades.Of(4).Schools.Select(school =>
        $"OR (c.fish_kind = {Parades.Of(4).SlotKinds[school.LeaderSlot]} AND a.fish > {school.Followers})"));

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

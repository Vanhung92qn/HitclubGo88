using System.Globalization;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Live.Money;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// Sunwin's jackpot shared on our tables (docs/THIET-KE-LIVE.md §5.14, live-core-4): a pop pays its players' shares in ONE transfer from the
/// house's capital referenced to the pop's round (34), and its shares add up to the jackpot it was decided on. And the portal's own jackpot of
/// 2305 and 2306 (docs/THIET-KE-HU.md §13.10), whose pops and their money are the shared jackpot's (<see cref="ReconciliationCheck.JackpotPopPaidItsRealPlayers"/>):
/// here, that a pop stands on its live round.
/// </summary>
public sealed class LiveJackpotReconciliation : IReconciliationCheckSet, IReconciliationNoticeSet
{
    /// <inheritdoc/>
    public string Name => "LiveJackpot";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.LiveJackpotPop], []);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.LivestreamJackpotPopPaidItsShares, LivestreamJackpotPaidSql),
        new SqlCheck(ReconciliationCheck.LivestreamJackpotSharedAsItsAmountSays, LivestreamJackpotSharedSql),
        new SqlCheck(ReconciliationCheck.LivestreamJackpotSharesAreItsRoundsBets, LivestreamJackpotBetsSql),
        new SqlCheck(ReconciliationCheck.LivestreamJackpotOnSunwinsWord, LivestreamJackpotOnSunwinsWordSql),
        new CollectedCheck(
            ReconciliationCheck.LivestreamJackpotPoppedAsItsRulesSay,
            (run, cancellationToken) => CollectLivestreamJackpotPopsAsync(run.Connection, run.Transaction, run.LiveRules, run.Violations, cancellationToken)),
        new SqlCheck(ReconciliationCheck.LivePortalPopSharedEveryWalletOnItsGate, PortalPopWalletsSql),
        new SqlCheck(ReconciliationCheck.LiveSourcePopCameToSomething, SourcePopsSql),
    ];

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationNoticeStep> Notices { get; } =
    [
        new CollectedNotice(
            nameof(CollectSunwinAndTheRulesApartAsync),
            (run, cancellationToken) => CollectSunwinAndTheRulesApartAsync(run.Connection, run.Transaction, run.LiveRules, run.Notices, cancellationToken)),
        new CollectedNotice(
            nameof(CollectJackpotNotStartedAsync),
            (run, cancellationToken) => CollectJackpotNotStartedAsync(run.Connection, run.Transaction, run.LiveRules, run.Notices, cancellationToken)),
    ];

    // Every transaction referenced as a live jackpot pop is the one transfer of a pop that paid: the house's capital pays exactly what the pop
    // says it paid, and each player's share with a won goes into that player's main account — nothing else, once. And every pop that says it
    // paid has its transaction. The subject is our round. What the next check cannot see: a pop paid twice, to another account, another sum.
    private static readonly string LivestreamJackpotPaidSql = $$"""
        WITH pops AS (SELECT p.round_id, p.paid, p.game_id, p.session_id FROM game.live_jackpot_pop AS p WHERE p.paid > 0),
        txs AS (SELECT t.id, t.kind, t.reference_id, t.idempotency_key
                  FROM ledger.transaction AS t WHERE t.reference_kind = {{LedgerReferenceKind.LiveJackpotPop}})
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT tx.reference_id AS subject,
                       format('ledger transaction %s (kind %s, key %s) is referenced as the live jackpot pop of round %s, but is not its one transfer in which %s',
                              tx.id, tx.kind, tx.idempotency_key, tx.reference_id,
                              CASE WHEN p.round_id IS NULL THEN 'a pop that paid stands for it (there is none)'
                                   ELSE format('the house''s capital pays %s and each player''s share goes into that player''s main account', p.paid) END) AS detail
                  FROM txs AS tx
                  LEFT JOIN pops AS p ON p.round_id = tx.reference_id
                 WHERE p.round_id IS NULL
                    OR tx.kind <> {{(short)TransactionKind.Transfer}}
                    OR EXISTS (SELECT 1 FROM txs AS other WHERE other.reference_id = tx.reference_id AND other.id <> tx.id)
                    OR (SELECT count(*) FROM ledger.entry AS e WHERE e.transaction_id = tx.id)
                       <> 1 + (SELECT count(*) FROM game.live_jackpot_share AS s
                                WHERE s.game_id = p.game_id AND s.session_id = p.session_id AND s.wallet AND s.won > 0)
                    OR NOT EXISTS (SELECT 1 FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id
                                    WHERE e.transaction_id = tx.id AND a.kind = {{(short)AccountKind.HouseCapital}} AND e.amount = -p.paid)
                    OR EXISTS (SELECT 1 FROM game.live_jackpot_share AS s
                                WHERE s.game_id = p.game_id AND s.session_id = p.session_id AND s.wallet AND s.won > 0
                                  AND NOT EXISTS (SELECT 1 FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id
                                                   WHERE e.transaction_id = tx.id AND a.kind = {{(short)AccountKind.PlayerMain}}
                                                     AND a.owner_id = s.person_id AND e.amount = s.won))
                UNION ALL
                SELECT p.round_id,
                       format('the live jackpot pop of round %s (game %s, Dealer #%s) says the house paid %s, but no transaction is referenced as it',
                              p.round_id, p.game_id, p.session_id, p.paid)
                  FROM pops AS p
                 WHERE NOT EXISTS (SELECT 1 FROM txs AS tx WHERE tx.reference_id = p.round_id)) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // Every pop shared is shared as its amount says: its shares add up to the jackpot exactly, their stakes to what the pop says was staked,
    // its players' to what it paid, and each share is its stake's part of the jackpot, floored, or one more (the floors' leftover, one each:
    // JackpotShares.Split). A pop not shared has no share. The subject is our round.
    private static readonly string LivestreamJackpotSharedSql = """
        WITH sums AS (
            SELECT p.round_id, p.game_id, p.session_id, p.reason, p.jackpot, p.staked, p.paid,
                   coalesce(sum(s.won), 0) AS won, coalesce(sum(s.stake), 0) AS stake, coalesce(sum(s.won) FILTER (WHERE s.wallet), 0) AS wallet,
                   count(s.person_id) AS shares,
                   -- NULLIF: a pop not shared reckons no part (its shares, if any, are named below).
                   count(*) FILTER (WHERE s.won < floor(p.jackpot::numeric * s.stake / NULLIF(p.staked, 0))
                                       OR s.won > floor(p.jackpot::numeric * s.stake / NULLIF(p.staked, 0)) + 1) AS off
              FROM game.live_jackpot_pop AS p
              LEFT JOIN game.live_jackpot_share AS s ON s.game_id = p.game_id AND s.session_id = p.session_id
             GROUP BY p.round_id, p.game_id, p.session_id, p.reason, p.jackpot, p.staked, p.paid)
        SELECT v.round_id,
               format('the live jackpot pop of round %s (game %s, Dealer #%s, reason %s) %s',
                      v.round_id, v.game_id, v.session_id, v.reason,
                      CASE WHEN v.reason <> 0 THEN format('is not shared, yet has %s shares', v.shares)
                           ELSE format('shares %s of a jackpot of %s, on %s staked of %s said, its players %s of %s paid, %s shares off their part',
                                       v.won, v.jackpot, v.stake, v.staked, v.wallet, v.paid, v.off) END),
               count(*) OVER ()
          FROM sums AS v
         WHERE CASE WHEN v.reason <> 0 THEN v.shares > 0
                    ELSE v.won <> v.jackpot OR v.stake <> v.staked OR v.wallet <> v.paid OR v.off > 0 OR v.shares = 0 END
         ORDER BY v.round_id
         LIMIT $1
        """;

    // Every pop shared stands on its round as the round stands (review of live-core-4, H1 and M3): its round is closed or settled — never
    // voided, its stakes went back — and marked paid exactly when the pop paid; every round marked paid has a pop that paid, of this jackpot
    // or of the portal's own (PortalPopWalletsSql holds that one to its round); and while its
    // bets are kept (P7b deletes them with the round), its players' shares are its players' bets on the popped gates, player by player —
    // none missing, none more, none another stake. The guests' shares cannot be checked so: what the table showed is let go once the pop is
    // decided. The subject is our round.
    private static readonly string LivestreamJackpotBetsSql = $$"""
        WITH shared AS (SELECT p.round_id, p.game_id, p.session_id, p.gates, p.paid
                          FROM game.live_jackpot_pop AS p WHERE p.reason = 0),
        bets AS (SELECT s.round_id, b.player_id, sum(b.amount)::bigint AS stake
                   FROM shared AS s JOIN game.live_bet AS b ON b.round_id = s.round_id AND b.gate = ANY (s.gates)
                  GROUP BY s.round_id, b.player_id),
        wallets AS (SELECT s.round_id, x.person_id AS player_id, x.stake
                      FROM shared AS s JOIN game.live_jackpot_share AS x ON x.game_id = s.game_id AND x.session_id = s.session_id AND x.wallet)
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT s.round_id AS subject,
                       format('the live jackpot pop of round %s (game %s, Dealer #%s) is shared, but its round is %s',
                              s.round_id, s.game_id, s.session_id,
                              CASE WHEN r.id IS NULL THEN 'gone (its pop paid on stakes no round holds)'
                                   ELSE format('in status %s, marked paid %s, for a pop that paid %s', r.status, r.jackpot_paid, s.paid) END) AS detail
                  FROM shared AS s
                  LEFT JOIN game.live_bet_round AS r ON r.id = s.round_id
                 WHERE (r.id IS NOT NULL AND (r.status NOT IN ({{(short)LiveBetRoundStatus.Closed}}, {{(short)LiveBetRoundStatus.Settled}})
                                               OR r.jackpot_paid <> (s.paid > 0)))
                UNION ALL
                SELECT r.id,
                       format('live round %s (game %s, Dealer #%s) is marked paid a jackpot pop, but no pop of it paid', r.id, r.game_id, r.session_id)
                  FROM game.live_bet_round AS r
                 WHERE r.jackpot_paid
                   AND NOT EXISTS (SELECT 1 FROM game.live_jackpot_pop AS p WHERE p.round_id = r.id AND p.reason = 0 AND p.paid > 0)
                   AND NOT EXISTS (SELECT 1 FROM game.jackpot_pop AS p JOIN game.jackpot_share AS s ON s.pop_id = p.id AND s.wallet
                                    WHERE p.game_id = r.game_id AND p.round_id = r.id AND p.status = {{(short)JackpotPopStatus.Popped}})
                UNION ALL
                SELECT coalesce(b.round_id, w.round_id),
                       format('the live jackpot pop of round %s gives player %s a share on %s staked, but the round''s bets on its gates are %s',
                              coalesce(b.round_id, w.round_id), coalesce(b.player_id, w.player_id), coalesce(w.stake::text, 'no share'),
                              coalesce(b.stake::text, 'none'))
                  FROM bets AS b
                  FULL JOIN wallets AS w ON w.round_id = b.round_id AND w.player_id = b.player_id
                 WHERE (b.stake IS DISTINCT FROM w.stake)
                   -- Bets kept: a round whose bets P7b let go is not looked at for them.
                   AND EXISTS (SELECT 1 FROM game.live_bet AS k WHERE k.round_id = coalesce(b.round_id, w.round_id))) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // Every pop of a live table's jackpot (the shared jackpot's: game.jackpot_pop of a gid with live rounds, an operator's ask or the source's pop
    // each: a handful) stands on its round: the round is marked paid exactly when the pop has a player's share, and is then closed or
    // settled — never refunded, its stakes paid a pop —; and while its bets are kept, the players' shares are the players' bets on the popped
    // gate, player by player (docs/THIET-KE-HU.md §5, as Bát Môn's). A pop of the source's shared once its round had settled marks no round: a
    // settled one is past any refund. The shares' transfer and their sum are the shared jackpot's own checks.
    // The subject is the pop.
    private static readonly string PortalPopWalletsSql = $$"""
        WITH pops AS (
            SELECT p.id, p.game_id, p.round_id, p.gn, p.gate, r.status, r.jackpot_paid,
                   EXISTS (SELECT 1 FROM game.live_source_pop_outcome AS o WHERE o.pop_id = p.id AND o.late) AS late,
                   EXISTS (SELECT 1 FROM game.jackpot_share AS s WHERE s.pop_id = p.id AND s.wallet) AS shared,
                   EXISTS (SELECT 1 FROM game.live_bet AS k WHERE k.round_id = p.round_id) AS kept
              FROM game.jackpot_pop    AS p
              JOIN game.live_bet_round AS r ON r.id = p.round_id AND r.game_id = p.game_id
             WHERE p.status = {{(short)JackpotPopStatus.Popped}})
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT p.id AS subject,
                       format('jackpot pop %s of live game %s (round %s, Dealer #%s) %s a player, but its round is in status %s, marked paid %s',
                              p.id, p.game_id, p.round_id, p.gn, CASE WHEN p.shared THEN 'shares' ELSE 'does not share' END, p.status, p.jackpot_paid) AS detail
                  FROM pops AS p
                 WHERE p.jackpot_paid <> (p.shared AND NOT p.late)
                    OR (p.shared AND p.status NOT IN ({{(short)LiveBetRoundStatus.Closed}}, {{(short)LiveBetRoundStatus.Settled}}))
                UNION ALL
                SELECT p.id,
                       format('jackpot pop %s of live game %s (round %s, gate %s): player %s bet %s on the gate, its share holds a stake of %s',
                              p.id, p.game_id, p.round_id, p.gate, d.player_id, coalesce(d.staked, 0), coalesce(d.stake, 0))
                  FROM pops AS p
                 CROSS JOIN LATERAL (SELECT coalesce(b.player_id, s.player_id) AS player_id, b.staked, s.stake
                                       FROM (SELECT bet.player_id, sum(bet.amount) AS staked
                                               FROM game.live_bet AS bet
                                              WHERE bet.round_id = p.round_id AND bet.gate = p.gate
                                              GROUP BY bet.player_id) AS b
                                       FULL JOIN (SELECT x.player_id, x.stake
                                                    FROM game.jackpot_share AS x
                                                   WHERE x.pop_id = p.id AND x.wallet) AS s
                                              ON s.player_id = b.player_id) AS d
                 WHERE p.kept AND coalesce(d.staked, 0) <> coalesce(d.stake, 0)) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // The source's pops and what came of them (V813), both ways, from the few there are. Known whole for ten minutes on a round of ours that ended
    // since pops are shared, with a player's bet on the gate, and nothing decided: a player is owed. Not shared for a reason the round does not
    // bear out: refunded, or nobody of ours on the gate. Shared as another pop than the source's: another round, gate or game, or a pop called
    // the source's that no outcome holds. Its amount may differ from the source's word: shared with the result, it is what the table showed.
    // The subject is the source's round.
    private static readonly string SourcePopsSql = $$"""
        WITH pops AS (
            SELECT s.game_id, s.session_id, s.gate, r.id AS round_id, r.status, o.pop_id, o.reason,
                   (r.opens_at >= w.since AND s.gate IS NOT NULL AND s.amount_told_at < clock_timestamp() - interval '10 minutes'
                    AND coalesce(r.settled_at, r.voided_at) < clock_timestamp() - interval '10 minutes') AS due,
                   EXISTS (SELECT 1 FROM game.live_bet AS b WHERE b.round_id = r.id AND b.gate = s.gate) AS staked
              FROM game.live_source_pop AS s
              JOIN game.live_source_pay AS w ON w.game_id = s.game_id
              JOIN game.live_bet_round  AS r ON r.game_id = s.game_id AND r.session_id = s.session_id
              LEFT JOIN game.live_source_pop_outcome AS o ON o.game_id = s.game_id AND o.session_id = s.session_id)
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT p.session_id AS subject,
                       format('the source''s pop of live game %s, round #%s, gate %s, has players of ours on it and nothing came of it', p.game_id, p.session_id, p.gate) AS detail
                  FROM pops AS p
                 WHERE p.due AND p.staked AND p.pop_id IS NULL AND p.reason IS NULL
                UNION ALL
                SELECT p.session_id,
                       format('the source''s pop of live game %s, round #%s, was not shared for reason %s, but round %s is in status %s, a player on gate %s: %s',
                              p.game_id, p.session_id, p.reason, p.round_id, p.status, p.gate, p.staked)
                  FROM pops AS p
                 WHERE (p.reason = {{(short)LiveSourcePopUnshared.RoundVoided}} AND p.status <> {{(short)LiveBetRoundStatus.Voided}})
                    OR (p.reason = {{(short)LiveSourcePopUnshared.NoPlayer}} AND p.staked)
                UNION ALL
                SELECT j.gn,
                       format('jackpot pop %s of live game %s (round %s, #%s, gate %s) is called its source''s, but no outcome of a pop the source told there holds it',
                              j.id, j.game_id, j.round_id, j.gn, j.gate)
                  FROM game.jackpot_pop AS j
                 WHERE j.origin = {{(short)JackpotPopOrigin.Source}}
                   AND NOT EXISTS (SELECT 1
                                     FROM game.live_source_pop_outcome AS o
                                     JOIN game.live_source_pop         AS s ON s.game_id = o.game_id AND s.session_id = o.session_id
                                    WHERE o.pop_id = j.id AND o.game_id = j.game_id AND o.session_id = j.gn AND o.round_id = j.round_id AND s.gate = j.gate)
                UNION ALL
                SELECT o.session_id, format('the source''s pop of live game %s, round #%s, is held shared as jackpot pop %s, which is not its source''s', o.game_id, o.session_id, o.pop_id)
                  FROM game.live_source_pop_outcome AS o
                  JOIN game.jackpot_pop AS j ON j.id = o.pop_id
                 WHERE j.origin <> {{(short)JackpotPopOrigin.Source}}) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // Every pop stands on a Dealer round Sunwin itself popped (live-core-8, after 13/11's false pops on 306): a pop of our table, or one of
    // Sunwin's pops recorded for the history, on a round whose is_jackpot is not true is a violation — whatever the rules said. The subject:
    // our round for a pop of ours, the Dealer's number for a recorded one.
    private static readonly string LivestreamJackpotOnSunwinsWordSql = """
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT p.round_id AS subject,
                       format('the live jackpot pop of round %s (game %s, Dealer #%s, paid %s) stands on a Dealer round Sunwin did not pop',
                              p.round_id, p.game_id, p.session_id, p.paid) AS detail
                  FROM game.live_jackpot_pop AS p
                  JOIN game.live_round AS l ON l.game_id = p.game_id AND l.session_id = p.session_id
                 WHERE NOT l.is_jackpot
                UNION ALL
                SELECT s.session_id,
                       format('Sunwin''s pop of game %s, Dealer #%s, is recorded, but Sunwin did not pop that round', s.game_id, s.session_id)
                  FROM game.live_sunwin_pop AS s
                  JOIN game.live_round AS l ON l.game_id = s.game_id AND l.session_id = s.session_id
                 WHERE NOT l.is_jackpot) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    /// <summary>
    /// A notice, not a violation (the lead's review of step B, 2026-11-18): a game whose rules pay a jackpot whose start
    /// (<c>game.live_jackpot_start</c>, V434) is still not yet ('infinity') while rounds of ours of it settled within
    /// <see cref="JackpotNotStartedWindow"/>. Its start is set by the first decision of a host that pays its pops, so its driver settles them
    /// undecided — and <see cref="ReconciliationCheck.LivestreamJackpotPoppedAsItsRulesSay"/>, held from the start on, is blind to the very
    /// fault it is there to catch. Right after a deploy it may say so once, while the old hosts settle their last rounds. The subject is the
    /// game.
    /// </summary>
    /// <returns>The games it looked at.</returns>
    private static async Task<int> CollectJackpotNotStartedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ILiveRulesCatalog catalog,
        ICollection<ReconciliationNotice> notices,
        CancellationToken cancellationToken)
    {
        var games = LiveJackpotStore.Games.Where(game => catalog.RulesOf(game) is ILiveJackpotRules).Order().ToArray();
        if (games.Length == 0)
        {
            return 0;
        }

        await using var command = new NpgsqlCommand(
            """
            SELECT r.game_id, count(*)
              FROM game.live_bet_round AS r
              JOIN game.live_jackpot_start AS s ON s.game_id = r.game_id
             WHERE r.game_id = ANY ($1) AND s.since = 'infinity'::timestamptz
               AND r.status = 3 AND r.settled_at > now() - $2 * interval '1 millisecond'
             GROUP BY r.game_id
             ORDER BY r.game_id
            """,
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = games });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)JackpotNotStartedWindow.TotalMilliseconds });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var game = reader.GetInt16(0);
            notices.Add(new ReconciliationNotice(game, string.Create(CultureInfo.InvariantCulture,
                $"game {game}'s rules pay a jackpot but its jackpot has not started (game.live_jackpot_start 'infinity') while {reader.GetInt64(1)} round(s) of ours settled in the last hour: its driver settles them without deciding their pops, and {ReconciliationCheck.LivestreamJackpotPoppedAsItsRulesSay} cannot see it")));
        }

        return games.Length;
    }

    /// <summary>
    /// Notices, not violations (live-core-9): the Dealer rounds of a jackpot game within <see cref="SunwinApartWindow"/> where Sunwin's own word
    /// (<c>is_jackpot</c>) and the game's rules part — either way, each closed on failure by live-core-8 and so otherwise silent:
    /// <list type="bullet">
    /// <item>Sunwin popped, but the rules name no gate (or its jackpot result was never recorded): nothing paid, nothing in the history, at
    /// the very pop the players see in Sunwin's own — the lane's rule is NARROWER than Sunwin's;</item>
    /// <item>the rules name gates, but Sunwin did not pop: nothing paid (the rule is WIDER than Sunwin's — 306 on 13/11).</item>
    /// </list>
    /// The subject is the Dealer's number; at most <see cref="MaxListedPerCheck"/> notices.
    /// </summary>
    /// <returns>The rounds it looked at.</returns>
    private static async Task<int> CollectSunwinAndTheRulesApartAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ILiveRulesCatalog catalog,
        ICollection<ReconciliationNotice> notices,
        CancellationToken cancellationToken)
    {
        var games = LiveJackpotStore.Games.Where(game => catalog.RulesOf(game) is ILiveJackpotRules).Order().Select(game => (int)game).ToArray();
        if (games.Length == 0)
        {
            return 0;
        }

        var rounds = new List<(int Game, long Session, string Result, string? Jackpot, bool SunwinPopped)>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT l.game_id, l.session_id, l.result_raw, l.jackpot_raw, l.is_jackpot
              FROM game.live_round AS l
             WHERE l.game_id = ANY ($1) AND l.phase = 2 AND (l.is_jackpot OR l.jackpot_raw IS NOT NULL)
               AND l.result_recorded_at > now() - $2 * interval '1 millisecond'
             ORDER BY l.game_id, l.session_id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer, Value = games });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)SunwinApartWindow.TotalMilliseconds });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds.Add((reader.GetInt32(0), reader.GetInt64(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetBoolean(4)));
            }
        }

        var listed = 0;
        foreach (var round in rounds)
        {
            if (listed >= MaxListedPerCheck)
            {
                break;
            }

            var gates = round.Jackpot is null ? null : LiveJackpotStore.GatesOf(catalog, (short)round.Game, round.Result, round.Jackpot, sunwinPopped: true);
            string? detail = (round.SunwinPopped, round.Jackpot, gates) switch
            {
                (true, null, _) => string.Create(CultureInfo.InvariantCulture,
                    $"Sunwin popped game {round.Game}'s jackpot on Dealer #{round.Session}, but its jackpot result (1962) was never recorded: no gate, nothing paid or in the history"),
                (true, _, null) => string.Create(CultureInfo.InvariantCulture,
                    $"Sunwin popped game {round.Game}'s jackpot on Dealer #{round.Session} ('{round.Result}' / '{round.Jackpot}'), but the game's rules name no gate: nothing paid or in the history — the lane's rule is narrower than Sunwin's"),
                (false, _, { } named) => string.Create(CultureInfo.InvariantCulture,
                    $"game {round.Game}'s rules pop the jackpot on gate(s) {string.Join(',', named)} on Dealer #{round.Session} ('{round.Result}' / '{round.Jackpot}'), but Sunwin did not pop it: nothing paid — the lane's rule is wider than Sunwin's"),
                _ => null,
            };
            if (detail is not null)
            {
                notices.Add(new ReconciliationNotice(round.Session, detail));
                listed++;
            }
        }

        return rounds.Count;
    }

    /// <summary>
    /// <see cref="ReconciliationCheck.LivestreamJackpotPoppedAsItsRulesSay"/>: every round of a jackpot game (<see cref="ILiveJackpotRules"/>)
    /// ended within the window whose Dealer round carries its jackpot (V388: decided under live-core-4) has a pop exactly when Sunwin says it
    /// popped (<c>is_jackpot</c>, live-core-8) and its rules name gates, on exactly the gates they name: a SETTLED round always (its driver decided before settling);
    /// a voided one only for the pop it has — a round voided before its result, or by an operator, decides none (review of live-core-4, L2).
    /// A missed pop, a pop the rules do not give, or one on other gates is a violation — never a failed run. Only the rounds ended from the
    /// game's jackpot start on (<c>game.live_jackpot_start</c>, V434; the lead's review of step B): a C5 jackpot table turned on keeps its
    /// rounds settled by the hosts before it, undecided, in the window for two days, and they are no violation.
    /// </summary>
    /// <returns>The rounds it looked at: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectLivestreamJackpotPopsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ILiveRulesCatalog catalog,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        var games = Platform.Infrastructure.Games.Live.LiveFakeFeed.Games
            .Select(game => (short)game).Where(game => catalog.RulesOf(game) is ILiveJackpotRules).Order().ToArray();
        if (games.Length == 0)
        {
            return 0;
        }

        var rounds = new List<(long Id, short Game, string Result, string Jackpot, short[]? Popped, bool SunwinPopped)>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT r.id, r.game_id, l.result_raw, l.jackpot_raw, p.gates, r.status, l.is_jackpot
              FROM game.live_bet_round AS r
              JOIN game.live_round AS l ON l.game_id = r.game_id AND l.session_id = r.session_id
              LEFT JOIN game.live_jackpot_pop AS p ON p.round_id = r.id
             WHERE r.game_id = ANY ($1) AND (r.status = 3 OR (r.status = 4 AND p.round_id IS NOT NULL))
               AND coalesce(r.settled_at, r.voided_at) > now() - $2 * interval '1 millisecond'
               -- Only from the game's jackpot start (V434): a round settled before it was settled by a host that decided no pop for the
               -- game. A game with no start is held to its rules over the whole window.
               AND coalesce(r.settled_at, r.voided_at)
                   >= coalesce((SELECT s.since FROM game.live_jackpot_start AS s WHERE s.game_id = r.game_id), '-infinity'::timestamptz)
               AND l.jackpot_amount IS NOT NULL AND l.result_raw IS NOT NULL AND l.jackpot_raw IS NOT NULL
             ORDER BY r.id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = games });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)LivestreamResettleWindow.TotalMilliseconds });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds.Add((reader.GetInt64(0), reader.GetInt16(1), reader.GetString(2), reader.GetString(3),
                            reader.IsDBNull(4) ? null : reader.GetFieldValue<short[]>(4), reader.GetBoolean(6)));
            }
        }

        long broken = 0;
        var listed = 0;
        foreach (var round in rounds)
        {
            string? detail = null;
            try
            {
                // Sunwin's own word first (live-core-8): the rules say which gates, never whether it popped.
                var rules = (ILiveJackpotRules)catalog.RulesOf(round.Game)!;
                var expected = round.SunwinPopped && rules.PoppedGates(round.Result, round.Jackpot) is { Count: > 0 } gates
                    ? gates.Distinct().Order().ToArray()
                    : null;
                var stored = round.Popped?.Order().ToArray();
                if (expected is null && stored is not null)
                {
                    detail = string.Create(CultureInfo.InvariantCulture,
                        $"Live round {round.Id} (game {round.Game}) has a jackpot pop on gate(s) {string.Join(',', stored)}, but {(round.SunwinPopped ? "its rules give none" : "Sunwin did not pop it")} on '{round.Result}' / '{round.Jackpot}'");
                }
                else if (expected is not null && (stored is null || !expected.SequenceEqual(stored)))
                {
                    var found = stored is null ? "it has no pop" : "its pop is on " + string.Join(',', stored);
                    detail = string.Create(CultureInfo.InvariantCulture,
                        $"Live round {round.Id} (game {round.Game}): its rules pop the jackpot on gate(s) {string.Join(',', expected)} on '{round.Result}' / '{round.Jackpot}', but {found}");
                }
            }
            catch (Exception unread) when (unread is not OperationCanceledException)
            {
                detail = string.Create(CultureInfo.InvariantCulture, $"Live round {round.Id} (game {round.Game}): its jackpot rules cannot read it: {unread.Message}");
            }

            if (detail is null)
            {
                continue;
            }

            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(ReconciliationCheck.LivestreamJackpotPoppedAsItsRulesSay, round.Id, detail));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.LivestreamJackpotPoppedAsItsRulesSay,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.LivestreamJackpotPoppedAsItsRulesSay} are not listed"));
        }

        return rounds.Count;
    }
}

public sealed partial class LedgerReconciler
{
    /// <summary>How far back the notice of a jackpot not started looks for rounds of ours settled: an hour.</summary>
    public static readonly TimeSpan JackpotNotStartedWindow = TimeSpan.FromHours(1);

    /// <summary>How far back the notice of Sunwin's word and the rules apart looks: a week, as an operator reads the notices.</summary>
    public static readonly TimeSpan SunwinApartWindow = TimeSpan.FromDays(7);
}

using System.Globalization;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live.Money;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// The nine live games' ONE money layer (docs/THIET-KE-LIVE.md §5.9): a round of ours keeps its money in its own escrow (live_round_escrow,
// owner = round id) and every ledger transaction of a round references it (LiveRound, round id). Keno's checks without its tickets, its
// gates and its jackpots, and with the Dealer's result: what a round was settled on is what its Dealer round holds, and every bet was
// taken before that result and our close. "Livestream": "LiveRound" already names a round not ended (ReconciliationCheck).
public sealed class LiveReconciliation : IReconciliationCheckSet, IReconciliationNoticeSet
{
    /// <inheritdoc/>
    public string Name => "Live";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.LiveRound], [AccountKind.LiveRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.LivestreamEndedRoundEscrowIsEmpty, LivestreamEndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.LivestreamOpenRoundEscrowHoldsItsBets, LivestreamOpenRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.LivestreamRoundPaidEachPlayerItsReturn, LivestreamRoundPaidSql),
        new SqlCheck(ReconciliationCheck.LivestreamRoundSettledOnTheDealersResult, LivestreamSettledOnTheDealerSql),
        new SqlCheck(ReconciliationCheck.LivestreamRoundRakeIsBooked, LivestreamRakeSql),
        new SqlCheck(ReconciliationCheck.LivestreamRoundMovesOnlyItsOwn, LivestreamRoundStrangerSql),
        new SqlCheck(ReconciliationCheck.LivestreamBetsTakenWhileOpen, LivestreamBetsTakenWhileOpenSql),
        new SqlCheck(ReconciliationCheck.LivestreamGameKeepsItsSchedule, LivestreamScheduleSql),
        new CollectedCheck(
            ReconciliationCheck.LivestreamRoundPaidAsItsResultSays,
            (run, cancellationToken) => CollectLivestreamResettledAsync(run.Connection, run.Transaction, run.LiveRules, run.Violations, cancellationToken)),
    ];

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationNoticeStep> Notices { get; } =
    [
        new SqlNotice(nameof(LivestreamBetsAfterARefundedResultNoticeSql), LivestreamBetsAfterARefundedResultNoticeSql),
        new SqlNotice(nameof(LivestreamBetsAfterTheLockNoticeSql), LivestreamBetsAfterTheLockNoticeSql),
    ];

    /// <summary>A round not ended this long after its close stands where no driver left it (any void-after is far shorter).</summary>
    private const long LivestreamStuckMilliseconds = 60 * 60 * 1000;

    /// <summary>
    /// <see cref="ReconciliationCheck.LivestreamRoundPaidAsItsResultSays"/>: every round settled within the window is settled AGAIN by its
    /// game's rules (<see cref="LiveSettlement.Settle"/>) from its stored result, bets and the rake it was settled with (<c>rake_bp</c>: a rake
    /// changed since is not a violation), and each player's stored stake, return and rake compared with what the rules give. A round whose
    /// game has no rules, whose result the rules cannot read, or whose bets they cannot price is a violation too — never a failed run.
    /// </summary>
    /// <returns>The rounds it settled again: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectLivestreamResettledAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ILiveRulesCatalog catalog,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        var rounds = new Dictionary<long, (short Game, string Result, int RakeBp, Dictionary<long, (long Stake, long Returned, long Rake)> Stored, List<LiveStake> Bets)>();
        var window = new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)LivestreamResettleWindow.TotalMilliseconds };
        await using (var command = new NpgsqlCommand(
            """
            SELECT r.id, r.game_id, r.result_raw, r.rake_bp, p.player_id, p.stake, coalesce(p.returned, -1), coalesce(p.rake, -1)
              FROM game.live_bet_round AS r
              JOIN game.live_bet_player AS p ON p.round_id = r.id
             WHERE r.status = 3 AND r.settled_at > now() - $1 * interval '1 millisecond'
             ORDER BY r.id, p.player_id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(window);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetInt64(0);
                if (!rounds.TryGetValue(id, out var round))
                {
                    rounds[id] = round = (reader.GetInt16(1), reader.GetString(2), reader.GetInt32(3), [], []);
                }

                round.Stored[reader.GetInt64(4)] = (reader.GetInt64(5), reader.GetInt64(6), reader.GetInt64(7));
            }
        }

        if (rounds.Count == 0)
        {
            return 0;
        }

        await using (var command = new NpgsqlCommand(
            "SELECT b.round_id, b.player_id, b.gate, b.amount FROM game.live_bet AS b WHERE b.round_id = ANY ($1) ORDER BY b.round_id, b.id",
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds.Keys.ToArray() });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds[reader.GetInt64(0)].Bets.Add(new LiveStake(reader.GetInt64(1), reader.GetInt16(2), reader.GetInt64(3)));
            }
        }

        long broken = 0;
        var listed = 0;
        foreach (var (id, round) in rounds.OrderBy(pair => pair.Key))
        {
            string? detail = null;
            if (catalog.RulesOf(round.Game) is not { } rules)
            {
                detail = string.Create(CultureInfo.InvariantCulture, $"Live round {id} (game {round.Game}) cannot be settled again: its game has no rules");
            }
            else
            {
                try
                {
                    if (LiveSettlement.Settle(rules, round.Result, round.Bets, round.RakeBp) is not { } settled)
                    {
                        detail = string.Create(CultureInfo.InvariantCulture, $"Live round {id} (game {round.Game}) was settled on '{round.Result}', which its rules cannot read");
                    }
                    else
                    {
                        var given = settled.Players.ToDictionary(player => player.PlayerId, player => (player.Stake, player.Returned, player.Rake));
                        var wrong = round.Stored.Where(stored => !given.TryGetValue(stored.Key, out var rule) || rule != stored.Value).ToList();
                        if (wrong.Count > 0 || given.Count != round.Stored.Count)
                        {
                            var first = wrong.Count > 0 ? wrong[0].Key : given.Keys.First(player => !round.Stored.ContainsKey(player));
                            detail = string.Create(
                                CultureInfo.InvariantCulture,
                                $"Live round {id} (game {round.Game}) on '{round.Result}': {Math.Max(wrong.Count, 1)} players store another stake, return or rake than its rules give, "
                                + $"the first is player {first} — {round.Stored.GetValueOrDefault(first)} stored, {given.GetValueOrDefault(first)} by the rules");
                        }
                    }
                }
                catch (Exception unsettled) when (unsettled is not OperationCanceledException)
                {
                    // A gate without a return, a return or a payout out of range, rules that throw: the round's own violation.
                    detail = string.Create(CultureInfo.InvariantCulture, $"Live round {id} (game {round.Game}) cannot be settled again from what it stores: {unsettled.Message}");
                }
            }

            if (detail is null)
            {
                continue;
            }

            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(ReconciliationCheck.LivestreamRoundPaidAsItsResultSays, id, detail));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.LivestreamRoundPaidAsItsResultSays,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.LivestreamRoundPaidAsItsResultSays} are not listed"));
        }

        return rounds.Count;
    }

    // A live round settled or refunded has emptied its escrow.
    private static readonly string LivestreamEndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Live round %s (game %s, Dealer round %s, status %s) has ended, but its escrow holds %s', r.id, r.game_id, r.session_id, r.status, a.balance),
               count(*) OVER ()
          FROM game.live_bet_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.LiveRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)LiveBetRoundStatus.Settled}}, {{(short)LiveBetRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live round not ended holds its stakes three times over: its escrow, its bets and its positions.
    private static readonly string LivestreamOpenRoundEscrowSql = $$"""
        SELECT r.id,
               format('Live round %s (game %s, status %s): its escrow holds %s, its bets sum to %s, its positions to %s',
                      r.id, r.game_id, r.status, coalesce(a.balance, 0), b.total, p.total),
               count(*) OVER ()
          FROM game.live_bet_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.LiveRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.live_bet AS bet WHERE bet.round_id = r.id) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.live_bet_player AS pos WHERE pos.round_id = r.id) AS p
         WHERE r.status IN ({{(short)LiveBetRoundStatus.Open}}, {{(short)LiveBetRoundStatus.Closed}}, {{(short)LiveBetRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> b.total OR b.total <> p.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // What the ledger did to each player's MAIN account in a live round, against its rows: debited the stake; credited the stored return of a
    // settled round (a loser nothing, with no entry for it), the stake of a refunded one, nothing yet of a round not ended. And each player's
    // bets sum to their position's stake, whatever the round's status (review of C2.6: a refund pays the positions, not the bets).
    private static readonly string LivestreamRoundPaidSql = $$"""
        SELECT r.id,
               format('Live round %s (game %s, status %s): %s players were not moved as their position says, the first is player %s',
                      r.id, r.game_id, r.status, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.live_bet_round AS r
          JOIN game.live_bet_player AS p ON p.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id,
                            sum(e.amount) FILTER (WHERE e.amount > 0) AS credited,
                            sum(-e.amount) FILTER (WHERE e.amount < 0) AS debited
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{LedgerReferenceKind.LiveRound}}
                        AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS moved
                 ON moved.round_id = r.id AND moved.player_id = p.player_id
          LEFT JOIN (SELECT b.round_id, b.player_id, sum(b.amount) AS total FROM game.live_bet AS b GROUP BY b.round_id, b.player_id) AS bets
                 ON bets.round_id = r.id AND bets.player_id = p.player_id
         WHERE coalesce(moved.debited, 0) <> p.stake
            OR coalesce(bets.total, 0) <> p.stake
            OR (r.status = {{(short)LiveBetRoundStatus.Settled}} AND (p.returned IS NULL OR coalesce(moved.credited, 0) <> p.returned))
            OR (r.status = {{(short)LiveBetRoundStatus.Voided}} AND coalesce(moved.credited, 0) <> p.stake)
            OR (r.status NOT IN ({{(short)LiveBetRoundStatus.Settled}}, {{(short)LiveBetRoundStatus.Voided}})
                AND (p.returned IS NOT NULL OR coalesce(moved.credited, 0) <> 0))
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // A settled live round was settled on the result its Dealer round holds (the mirror writes it once, V353), and that result was recorded
    // at or after our close: one recorded before it may have been seen while bets were taken, and is voided, never paid (§5.6; review of C2.6).
    private static readonly string LivestreamSettledOnTheDealerSql = $$"""
        SELECT r.id,
               CASE WHEN r.result_raw IS DISTINCT FROM l.result_raw
                    THEN format('Live round %s (game %s) was settled on %L; its Dealer round %s holds %L', r.id, r.game_id, r.result_raw, r.session_id, l.result_raw)
                    ELSE format('Live round %s (game %s) was settled on the result of Dealer round %s recorded at %s, not after its close at %s',
                                r.id, r.game_id, r.session_id,
                                coalesce(to_char(l.result_recorded_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"'), '-'),
                                to_char(r.closes_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"'))
               END,
               count(*) OVER ()
          FROM game.live_bet_round AS r
          JOIN game.live_round AS l ON l.game_id = r.game_id AND l.session_id = r.session_id
         WHERE r.status = {{(short)LiveBetRoundStatus.Settled}}
           AND (r.result_raw IS DISTINCT FROM l.result_raw OR NOT coalesce(l.result_recorded_at >= r.closes_at, false))
         ORDER BY r.id
         LIMIT $1
        """;

    // A live round's rake is the rake account's: what its positions say it took is what its transactions credited the rake account, and
    // none of them ever takes from it (review of C2.6: a rake booked to the house's capital, or winners paid out of the rake, is said).
    private static readonly string LivestreamRakeSql = $$"""
        SELECT r.id,
               format('Live round %s (game %s): its positions took %s of rake, its transactions credited the rake account %s and debited it %s',
                      r.id, r.game_id, coalesce(p.rake, 0), coalesce(m.credited, 0), coalesce(m.debited, 0)),
               count(*) OVER ()
          FROM game.live_bet_round AS r
          LEFT JOIN (SELECT pos.round_id, sum(pos.rake) AS rake FROM game.live_bet_player AS pos GROUP BY pos.round_id) AS p ON p.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id,
                            sum(e.amount) FILTER (WHERE e.amount > 0) AS credited,
                            sum(-e.amount) FILTER (WHERE e.amount < 0) AS debited
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{LedgerReferenceKind.LiveRound}} AND a.kind = {{(short)AccountKind.HouseRake}}
                      GROUP BY t.reference_id) AS m ON m.round_id = r.id
         WHERE coalesce(p.rake, 0) <> coalesce(m.credited, 0) OR coalesce(m.debited, 0) <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live round's transactions are its bets, its settlement and its void, and they move only its players' main accounts, its escrow and,
    // at its settlement, the house's capital and rake.
    private static readonly string LivestreamRoundStrangerSql = $$"""
        SELECT t.reference_id,
               format('ledger transaction %s (kind %s) of live round %s posts %s on account %s of kind %s (owner %s): a live round moves only its players'' main accounts, its escrow and the house, by its bets, its settlement or its void',
                      t.id, t.kind, t.reference_id, e.amount, a.id, a.kind, a.owner_id),
               count(*) OVER ()
          FROM ledger.transaction AS t
          JOIN ledger.entry AS e ON e.transaction_id = t.id
          JOIN ledger.account AS a ON a.id = e.account_id
         WHERE t.reference_kind = {{LedgerReferenceKind.LiveRound}}
           AND (t.kind NOT IN ({{(short)TransactionKind.Bet}}, {{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})
                OR NOT ((a.kind = {{(short)AccountKind.PlayerMain}}
                         AND EXISTS (SELECT 1 FROM game.live_bet_player AS p WHERE p.round_id = t.reference_id AND p.player_id = a.owner_id))
                        OR (a.kind = {{(short)AccountKind.LiveRoundEscrow}} AND a.owner_id = t.reference_id)
                        OR (a.kind IN ({{(short)AccountKind.HouseCapital}}, {{(short)AccountKind.HouseRake}}) AND t.kind = {{(short)TransactionKind.Settle}})))
         ORDER BY t.reference_id, t.id
         LIMIT $1
        """;

    // Every bet was placed inside its round's window and before its Dealer's result was recorded: placed_at is its batch transaction's start,
    // which came before the batch read the round open and the Dealer betting. One exception to the second half (the lead's Q-R3,
    // docs/THIET-KE-NGUON-LIVE-CHUNG.md §8.5): a round its driver voided because the Dealer's result was recorded before our close refunded every
    // stake whole — a receiving server of a relay takes bets while the result is on its way to it, the source's time already in the mirror —
    // so its bets after the result are counted by LivestreamBetsAfterARefundedResultNoticeSql instead. A bet outside its window is a
    // violation in every round.
    private static readonly string LivestreamBetsTakenWhileOpenSql = $$"""
        SELECT r.id,
               format('Live round %s (game %s): %s bets were placed outside its window %s to %s or at or after its Dealer''s result %s, the first is bet %s',
                      r.id, r.game_id, count(*),
                      to_char(r.opens_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"'),
                      to_char(r.closes_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"'),
                      coalesce(to_char(l.result_recorded_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"'), '-'), min(b.id)),
               count(*) OVER ()
          FROM game.live_bet_round AS r
          JOIN game.live_round AS l ON l.game_id = r.game_id AND l.session_id = r.session_id
          JOIN game.live_bet AS b ON b.round_id = r.id
         WHERE b.placed_at < r.opens_at OR b.placed_at >= r.closes_at
            OR (l.result_recorded_at IS NOT NULL AND b.placed_at >= l.result_recorded_at
                AND NOT (r.status = {{(short)LiveBetRoundStatus.Voided}} AND r.void_reason = {{(short)LiveVoidReason.ResultBeforeClose}}))
         GROUP BY r.id, l.result_recorded_at
         ORDER BY r.id
         LIMIT $1
        """;

    // A notice, not a violation (Q-R3): the rounds voided within the last hour because their Dealer's result was recorded before our close that
    // had taken bets at or after that result — refunded whole, so no money is at stake; how often a receiving server's relay latency lets one in.
    private static readonly string LivestreamBetsAfterARefundedResultNoticeSql = $$"""
        SELECT r.id,
               format('Live round %s (game %s) took %s bets at or after its Dealer''s result recorded at %s, and was voided for that result: every stake refunded',
                      r.id, r.game_id, count(*), to_char(l.result_recorded_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"'))
          FROM game.live_bet_round AS r
          JOIN game.live_round AS l ON l.game_id = r.game_id AND l.session_id = r.session_id
          JOIN game.live_bet AS b ON b.round_id = r.id
         WHERE r.status = {{(short)LiveBetRoundStatus.Voided}} AND r.void_reason = {{(short)LiveVoidReason.ResultBeforeClose}}
           AND r.voided_at > now() - interval '1 hour'
           AND l.result_recorded_at IS NOT NULL AND b.placed_at >= l.result_recorded_at
         GROUP BY r.id, r.game_id, l.result_recorded_at
         ORDER BY r.id
         LIMIT $1
        """;

    // A notice, not a violation (the lead's Q-R2): the rounds closed within the last hour that took bets at or after their Dealer's lock. On a
    // source none can (a lock waits for the bets that hold the round, and refuses the next: V451); on a receiving server of a relay the lock
    // carries the source's time and reaches it a relay latency later — the bets taken meanwhile, when the lucky numbers or the multiplier may
    // already show, counted here: the exposure measured, after the fact.
    private static readonly string LivestreamBetsAfterTheLockNoticeSql = """
        SELECT r.id,
               format('Live round %s (game %s) took %s bets at or after its Dealer''s lock at %s',
                      r.id, r.game_id, count(*), to_char(l.locked_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"'))
          FROM game.live_bet_round AS r
          JOIN game.live_round AS l ON l.game_id = r.game_id AND l.session_id = r.session_id
          JOIN game.live_bet AS b ON b.round_id = r.id
         WHERE r.closes_at > now() - interval '1 hour'
           AND l.locked_at IS NOT NULL AND b.placed_at >= l.locked_at
         GROUP BY r.id, r.game_id, l.locked_at
         ORDER BY r.id
         LIMIT $1
        """;

    // A live round open past its close and the grace — no driver closes it, and no next round of the game can open —, or not ended an hour
    // after its close: its stakes sit in its escrow. now(): the snapshot's own time.
    private static readonly string LivestreamScheduleSql = $$"""
        SELECT r.id,
               format('Live round %s (game %s) still stands at status %s, %s after its close', r.id, r.game_id, r.status, date_trunc('second', now() - r.closes_at)),
               count(*) OVER ()
          FROM game.live_bet_round AS r
         WHERE (r.status = {{(short)LiveBetRoundStatus.Open}} AND now() > r.closes_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond')
            OR (r.status IN ({{(short)LiveBetRoundStatus.Closed}}, {{(short)LiveBetRoundStatus.Voiding}})
                AND now() > r.closes_at + {{LivestreamStuckMilliseconds}} * interval '1 millisecond')
         ORDER BY r.id
         LIMIT $1
        """;
}

public sealed partial class LedgerReconciler
{
    /// <summary>How far back live rounds are settled again: as Keno's, what one run reads stays small.</summary>
    internal static readonly TimeSpan LivestreamResettleWindow = TimeSpan.FromDays(2);

    /// <summary>The games' rules when the host gave none: the lanes' catalog.</summary>
    internal static readonly ILiveRulesCatalog DefaultLiveRules = new LiveRulesCatalog();
}

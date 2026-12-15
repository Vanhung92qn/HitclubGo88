using System.Globalization;
using Games.Keno;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Keno;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Keno (docs/THIET-KE-KENO.md §4.11), every version of the family: its rounds keep their money in their own escrow (keno_round_escrow,
// owner = round id) and every ledger transaction of a round references it (KenoRound, round id). The checks of Roulette's
// (LedgerReconciler.Roulette.cs) without its cancels and with the tickets: a round's stakes are its side bets AND its tickets, in its
// escrow, its positions and the ledger alike; a gate total is its side bets alone; and a ticket was bought while its round was open.
public sealed class KenoReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "Keno";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.KenoRound], [AccountKind.KenoRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.KenoEndedRoundEscrowIsEmpty, KenoEndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.KenoLiveRoundEscrowHoldsItsStakes, KenoLiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.KenoPositionsEqualTheirBetsAndTickets, KenoPositionsSql),
        new SqlCheck(ReconciliationCheck.KenoGateTotalsEqualTheBets, KenoGateTotalsSql),
        new SqlCheck(ReconciliationCheck.KenoRoundPaidEachPlayerItsReturn, KenoRoundPaidSql),
        new SqlCheck(ReconciliationCheck.KenoTicketsBoughtWhileOpen, KenoTicketsBoughtWhileOpenSql),
        new SqlCheck(ReconciliationCheck.KenoGameKeepsItsSchedule, KenoScheduleSql),
        new CollectedCheck(
            ReconciliationCheck.KenoRoundGotWhatItsBallsSay,
            (run, cancellationToken) => CollectKenoResettledAsync(run.Connection, run.Transaction, run.Violations, cancellationToken)),
        new SqlCheck(ReconciliationCheck.KenoPopSharedEveryWinningTicket, KenoPopTicketsSql),
    ];

    /// <summary>How far back rounds are settled again: as Roulette's, what this one run reads stays small.</summary>
    private static readonly TimeSpan KenoResettleWindow = TimeSpan.FromDays(2);

    /// <summary>
    /// <see cref="ReconciliationCheck.KenoRoundGotWhatItsBallsSay"/>: every round settled within the window is settled AGAIN by the family's rules
    /// (<see cref="RoundRules.Settle"/>) from its stored balls, side bets and tickets, and each player's stored return compared with what the
    /// rules give. A round the rules refuse to read — balls that are not ten different of the forty, a ticket that is not one — is a violation too.
    /// </summary>
    /// <returns>The rounds it settled again: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectKenoResettledAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        var rounds = new Dictionary<long, (short[] Balls, Dictionary<long, long> Stored, List<PlacedBet> Bets, List<PlacedTicket> Tickets)>();
        var window = new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)KenoResettleWindow.TotalMilliseconds };
        await using (var command = new NpgsqlCommand(
            $"""
            SELECT r.id, r.balls, p.player_id, coalesce(p.returned, -1)
              FROM game.keno_round AS r
              JOIN game.keno_round_player AS p ON p.round_id = r.id
             WHERE r.status = {(short)KenoRoundStatus.Settled} AND r.settled_at > now() - $1 * interval '1 millisecond'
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
                    rounds[id] = round = (reader.IsDBNull(1) ? [] : reader.GetFieldValue<short[]>(1), [], [], []);
                }

                round.Stored[reader.GetInt64(2)] = reader.GetInt64(3);
            }
        }

        if (rounds.Count == 0)
        {
            return 0;
        }

        var ids = new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds.Keys.ToArray() };
        await using (var command = new NpgsqlCommand(
            "SELECT b.round_id, b.id, b.player_id, b.gate, b.amount FROM game.keno_bet AS b WHERE b.round_id = ANY ($1) ORDER BY b.round_id, b.id",
            connection,
            transaction))
        {
            command.Parameters.Add(ids);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds[reader.GetInt64(0)].Bets.Add(new PlacedBet(reader.GetInt64(1), reader.GetInt64(2), reader.GetInt16(3), reader.GetInt64(4)));
            }
        }

        await using (var command = new NpgsqlCommand(
            "SELECT t.round_id, t.id, t.player_id, t.ticket_index, t.numbers, t.amount FROM game.keno_ticket AS t WHERE t.round_id = ANY ($1) ORDER BY t.round_id, t.id",
            connection,
            transaction))
        {
            command.Parameters.Add(ids.Clone());
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds[reader.GetInt64(0)].Tickets.Add(new PlacedTicket(
                    reader.GetInt64(1), reader.GetInt64(2), reader.GetInt32(3), [.. reader.GetFieldValue<short[]>(4).Select(n => (int)n)], reader.GetInt64(5)));
            }
        }

        // The tiers each round popped (V243: a pool is 10 x the game + the tier): a ticket of a popped tier the balls hold in full is a winner of
        // the pop, paid by its share (KenoPopSharedEveryWinningTicket), not a violation.
        var popped = new Dictionary<long, HashSet<JackpotTier>>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT p.round_id, p.gate
              FROM game.jackpot_pop AS p
              JOIN game.keno_round AS r ON r.id = p.round_id AND p.game_id = r.game_id * 10 + p.gate
             WHERE p.status = 2 AND p.round_id = ANY ($1)
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(ids.Clone());
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!popped.TryGetValue(reader.GetInt64(0), out var tiers))
                {
                    popped[reader.GetInt64(0)] = tiers = [];
                }

                tiers.Add((JackpotTier)reader.GetInt16(1));
            }
        }

        long broken = 0;
        var listed = 0;
        foreach (var (id, round) in rounds.OrderBy(pair => pair.Key))
        {
            string? detail = null;
            try
            {
                var balls = Draw.Of(round.Balls.Select(ball => (int)ball));
                var given = RoundRules.Settle(balls, round.Bets, round.Tickets).Players.ToDictionary(player => player.PlayerId, player => player.Returned);
                var wrong = round.Stored.Where(stored => given.GetValueOrDefault(stored.Key, -1) != stored.Value).ToList();
                var tiers = popped.GetValueOrDefault(id);
                if (Jackpots.Hit(balls, round.Tickets).Where(hit => tiers is null || !tiers.Contains(hit.Tier)).ToList() is { Count: > 0 } jackpots)
                {
                    // The rules pay such a ticket nothing and the stored return agrees: only this tells that a jackpot ticket was hit in full
                    // while its jackpot did not pop — what the close never draws.
                    detail = string.Create(
                        CultureInfo.InvariantCulture,
                        $"Keno round {id} on {balls}: ticket {jackpots[0].Ticket.TicketId} of player {jackpots[0].Ticket.PlayerId} hits a jackpot in full "
                        + $"({jackpots.Count} such tickets) while its jackpot did not pop: the rules paid it nothing");
                }
                else if (wrong.Count > 0)
                {
                    detail = string.Create(
                        CultureInfo.InvariantCulture,
                        $"Keno round {id} on {balls}: {wrong.Count} players store another return than the balls give, the first is player "
                        + $"{wrong[0].Key} — {wrong[0].Value} stored, {given.GetValueOrDefault(wrong[0].Key, -1)} by the balls");
                }
            }
            catch (ArgumentException unreadable)
            {
                detail = string.Create(CultureInfo.InvariantCulture, $"Keno round {id} cannot be settled again from what it stores: {unreadable.Message}");
            }

            if (detail is null)
            {
                continue;
            }

            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(ReconciliationCheck.KenoRoundGotWhatItsBallsSay, id, detail));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.KenoRoundGotWhatItsBallsSay,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.KenoRoundGotWhatItsBallsSay} are not listed"));
        }

        return rounds.Count;
    }

    // A popped Keno jackpot (V243: pool 10 x the game + the tier) against its round's tickets of the tier the balls hold in full, player by player, both
    // ways: each player holding such tickets has a real player's share on exactly their summed price, and no real player's share is of anyone else.
    // Read while the round is there (the compaction removes it with its tickets).
    private const string KenoPopTicketsSql = """
        SELECT p.id,
               format('Keno jackpot pop %s (round %s, JP%s): player %s holds %s on tickets of the tier the balls hold in full, its real player''s share a stake of %s',
                      p.id, p.round_id, p.gate, d.player_id, coalesce(d.staked, 0), coalesce(d.stake, 0)),
               count(*) OVER ()
          FROM game.jackpot_pop AS p
          JOIN game.keno_round AS r ON r.id = p.round_id AND p.game_id = r.game_id * 10 + p.gate
         CROSS JOIN LATERAL (
               SELECT coalesce(t.player_id, s.player_id) AS player_id, t.staked, s.stake
                 FROM (SELECT ticket.player_id, sum(ticket.amount) AS staked
                         FROM game.keno_ticket AS ticket
                        WHERE ticket.round_id = p.round_id AND cardinality(ticket.numbers) = p.gate AND ticket.numbers <@ r.balls
                        GROUP BY ticket.player_id) AS t
                 FULL JOIN (SELECT x.player_id, x.stake
                              FROM game.jackpot_share AS x
                             WHERE x.pop_id = p.id AND x.wallet) AS s ON s.player_id = t.player_id) AS d
         WHERE p.status = 2
           AND coalesce(d.staked, 0) <> coalesce(d.stake, 0)
         ORDER BY p.id
         LIMIT $1
        """;

    // A Keno round settled or refunded has emptied its escrow.
    private static readonly string KenoEndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Keno round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.gn, r.status, a.balance),
               count(*) OVER ()
          FROM game.keno_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.KenoRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)KenoRoundStatus.Settled}}, {{(short)KenoRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live Keno round's escrow holds exactly its side bets and its tickets, and its positions hold them too: the three records of its stakes.
    private static readonly string KenoLiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Keno round %s (#%s, status %s): its escrow holds %s, its side bets and tickets sum to %s + %s, its positions to %s',
                      r.id, r.gn, r.status, coalesce(a.balance, 0), b.total, t.total, p.total),
               count(*) OVER ()
          FROM game.keno_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.KenoRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.keno_bet AS bet WHERE bet.round_id = r.id) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(ticket.amount), 0) AS total FROM game.keno_ticket AS ticket WHERE ticket.round_id = r.id) AS t
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.keno_round_player AS pos WHERE pos.round_id = r.id) AS p
         WHERE r.status IN ({{(short)KenoRoundStatus.Open}}, {{(short)KenoRoundStatus.Closed}}, {{(short)KenoRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> b.total + t.total OR b.total + t.total <> p.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position's stake is the sum of its player's side bets and tickets in the round, both ways.
    private const string KenoPositionsSql = """
        SELECT coalesce(p.round_id, s.round_id),
               format('Keno round %s: %s players hold a position that is not the sum of their side bets and tickets, the first is player %s',
                      coalesce(p.round_id, s.round_id), count(*), min(coalesce(p.player_id, s.player_id))),
               count(*) OVER ()
          FROM game.keno_round_player AS p
          FULL JOIN (SELECT x.round_id, x.player_id, sum(x.amount) AS amount
                       FROM (SELECT bet.round_id, bet.player_id, bet.amount FROM game.keno_bet AS bet
                             UNION ALL
                             SELECT ticket.round_id, ticket.player_id, ticket.amount FROM game.keno_ticket AS ticket) AS x
                      GROUP BY x.round_id, x.player_id) AS s
                 ON s.round_id = p.round_id AND s.player_id = p.player_id
         WHERE coalesce(p.stake, 0) <> coalesce(s.amount, 0)
         GROUP BY coalesce(p.round_id, s.round_id)
         ORDER BY 1
         LIMIT $1
        """;

    // Every gate total is the sum of the gate's side bets, both ways (tickets are not on a gate).
    private const string KenoGateTotalsSql = """
        SELECT coalesce(g.round_id, b.round_id),
               format('Keno round %s: gate %s says %s, its side bets sum to %s',
                      coalesce(g.round_id, b.round_id), coalesce(g.gate, b.gate), coalesce(g.stake, 0), coalesce(b.amount, 0)),
               count(*) OVER ()
          FROM game.keno_round_gate AS g
          FULL JOIN (SELECT bet.round_id, bet.gate, sum(bet.amount) AS amount
                       FROM game.keno_bet AS bet
                      GROUP BY bet.round_id, bet.gate) AS b
                 ON b.round_id = g.round_id AND b.gate = g.gate
         WHERE coalesce(g.stake, 0) <> coalesce(b.amount, 0)
         ORDER BY 1
         LIMIT $1
        """;

    // What the ledger did to each player's MAIN account in a round, against its rows: debited all they staked — side bets and tickets
    // — and credited what the round stored for them: a settled round its return (every player of it has one), a refunded round the
    // stake, a live round nothing yet. A loser is credited nothing, and has no entry for it.
    private static readonly string KenoRoundPaidSql = $$"""
        SELECT r.id,
               format('Keno round %s (#%s, status %s): %s players were not moved as their position says, the first is player %s',
                      r.id, r.gn, r.status, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.keno_round AS r
          JOIN game.keno_round_player AS p ON p.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id,
                            sum(e.amount) FILTER (WHERE e.amount > 0) AS credited,
                            sum(-e.amount) FILTER (WHERE e.amount < 0) AS debited
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{LedgerReferenceKind.KenoRound}}
                        AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS moved
                 ON moved.round_id = r.id AND moved.player_id = p.player_id
         WHERE coalesce(moved.debited, 0) <> p.stake
            OR (r.status = {{(short)KenoRoundStatus.Settled}} AND (p.returned IS NULL OR coalesce(moved.credited, 0) <> p.returned))
            OR (r.status = {{(short)KenoRoundStatus.Voided}} AND coalesce(moved.credited, 0) <> p.stake)
            OR (r.status NOT IN ({{(short)KenoRoundStatus.Settled}}, {{(short)KenoRoundStatus.Voided}})
                AND (p.returned IS NOT NULL OR coalesce(moved.credited, 0) <> 0))
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // Every ticket was bought while its round took tickets: before its close time (its transaction began before the order read it
    // open, and bought_at is that transaction's start).
    private const string KenoTicketsBoughtWhileOpenSql = """
        SELECT r.id,
               format('Keno round %s (#%s): %s tickets were bought at or after its close time %s, the first is ticket %s',
                      r.id, r.gn, count(*), to_char(r.closes_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"'), min(t.id)),
               count(*) OVER ()
          FROM game.keno_round AS r
          JOIN game.keno_ticket AS t ON t.round_id = r.id
         WHERE t.bought_at >= r.closes_at
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // A Keno round still live past its settlement time and the grace: nobody settles or refunds it, its stakes sit in its escrow and the
    // game stands still (one round live at a time). now(): the snapshot's own time.
    private static readonly string KenoScheduleSql = $$"""
        SELECT r.id,
               format('Keno round %s (#%s) is still live (status %s) %s after it was due to settle: the game stands still',
                      r.id, r.gn, r.status, date_trunc('second', now() - r.settles_at)),
               count(*) OVER ()
          FROM game.keno_round AS r
         WHERE r.status IN ({{(short)KenoRoundStatus.Open}}, {{(short)KenoRoundStatus.Closed}}, {{(short)KenoRoundStatus.Voiding}})
           AND now() > r.settles_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}

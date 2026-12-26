using Games.BatMon;
using Npgsql;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.BatMon;

/// <summary>What a player staked on one gate of a round.</summary>
public readonly record struct BatMonGateStake(int Gate, long Stake);

/// <summary>
/// One round of a player of Bát Môn as its bet history shows it (docs/cong/go88/HOP-DONG-BAT-MON.md §10): played to its settlement — its
/// four cells, its X2 cells, what it gave back, stake included, the jackpot share apart — or refunded whole (no cell: a voided round was
/// never revealed).
/// </summary>
/// <param name="Counter">The round's number: the client's sid.</param>
/// <param name="FirstBetAt">When the player first bet in the round (what the history shows, not the round's opening).</param>
/// <param name="Outcome">The round's four cells; null for a refunded round.</param>
/// <param name="Bonus">The round's X2 cells; null for a refunded round.</param>
/// <param name="Returned">What the settlement gave back (its stakes again, refunded) — never the jackpot share, a transfer of its own.</param>
/// <param name="Gates">Each gate the player bet on, ascending, with its stake.</param>
public sealed record BatMonPlayerRound(
    long Counter, DateTimeOffset FirstBetAt, Outcome? Outcome, BonusCells? Bonus, long Stake, long Returned, IReadOnlyList<BatMonGateStake> Gates)
{
    public bool Refunded => Outcome is null;

    /// <summary>What the round gave back, less what was staked: 0 for a refunded round.</summary>
    public long Net => Returned - Stake;
}

/// <summary>A page of a player's history, and how many rounds the whole history holds (at most <see cref="BatMonHistoryStore.MaxPlayerRounds"/>).</summary>
public sealed record BatMonPlayerHistoryPage(int Total, IReadOnlyList<BatMonPlayerRound> Rounds);

/// <summary>A player's net winnings over the settled rounds of a period, with the name the lobby shows.</summary>
public sealed record BatMonWinner(long PlayerId, string DisplayName, long Net);

/// <summary>
/// Bát Môn's REST reads (contract §10): a player's bet history (<c>vgmn_99</c>, C7a) and the day's winners (<c>top/vgmn_99/daily/win</c>,
/// C7c). Read-only, as the runtime role, each one statement bounded by <see cref="ReadStatement"/>. A settled round's return is computed
/// again with the game's own rule under its cells, by the table its row keeps (<see cref="RoundRules.Settle"/>), and must be what the
/// settlement wrote — a refund what was staked — or the read fails (CLAUDE.md rule 20). Never a round still being played: neither its
/// cells nor its X2 cells leave here before its settlement (contract §7).
/// </summary>
public sealed class BatMonHistoryStore(NpgsqlDataSource dataSource)
{
    /// <summary>The bound of one read: a page, or a day's winners.</summary>
    public static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    /// <summary>The rounds a player's history goes back to, newest first.</summary>
    public const int MaxPlayerRounds = 500;

    private const short GameId = BatMonGame.GameId;

    /// <summary>A real player's position: no test account, no crowd name (kind 3), no closed account (status 3).</summary>
    private const string RealPlayer =
        """
        NOT EXISTS (SELECT FROM identity.player AS t
                     WHERE t.id = p.player_id AND (t.is_test_account OR t.kind = 3 OR t.status = 3))
        """;

    /// <summary>
    /// The page of a player's settled and refunded rounds that skips the newest <paramref name="skip"/> and holds at most
    /// <paramref name="take"/>, newest first, among its newest <see cref="MaxPlayerRounds"/>; with how many those are.
    /// </summary>
    public async Task<BatMonPlayerHistoryPage> ReadPlayerHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        // `mine` walks ix_batmon_round_player_player (player, round DESC); the page's bets come by ix_batmon_bet_round. One row per bet of the
        // page, and one row with only the count when the page is empty.
        await using var command = dataSource.CreateCommand(
            $"""
            WITH mine AS (
                SELECT p.round_id, p.stake, p.returned, p.first_bet_at
                  FROM game.batmon_round_player AS p
                  JOIN game.batmon_round AS r ON r.id = p.round_id
                 WHERE p.player_id = $1 AND r.game_id = $2
                   AND r.status IN ({(short)BatMonRoundStatus.Settled}, {(short)BatMonRoundStatus.Voided})
                 ORDER BY p.round_id DESC
                 LIMIT $3),
            page AS (
                SELECT m.round_id, m.stake, m.returned, m.first_bet_at
                  FROM mine AS m
                 ORDER BY m.round_id DESC
                OFFSET $4
                 LIMIT $5)
            SELECT (SELECT count(*) FROM mine)::integer,
                   r.id, r.counter, r.status, pg.first_bet_at, r.result, r.bonus, pg.stake, pg.returned, b.gate, b.amount, r.rules_version
              FROM (SELECT 1) AS one
              LEFT JOIN page AS pg ON true
              LEFT JOIN game.batmon_round AS r ON r.id = pg.round_id
              LEFT JOIN game.batmon_bet AS b ON b.round_id = pg.round_id AND b.player_id = $1
             ORDER BY r.id DESC, b.gate, b.id
            """,
            ReadStatement);
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = playerId });
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = GameId });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = MaxPlayerRounds });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = skip });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = take });

        var total = 0;
        var read = new List<Read>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                total = reader.GetInt32(0);
                if (reader.IsDBNull(1))
                {
                    continue;
                }

                var roundId = reader.GetInt64(1);
                if (read.Count == 0 || read[^1].Id != roundId)
                {
                    read.Add(new Read(
                        roundId,
                        reader.GetInt64(2),
                        reader.GetInt16(3) == (short)BatMonRoundStatus.Settled,
                        reader.GetFieldValue<DateTimeOffset>(4),
                        reader.IsDBNull(5) ? null : Outcome.OfCells(Cells(reader, 5)),
                        reader.IsDBNull(6) ? null : BonusCells.OfCells(Cells(reader, 6)),
                        reader.GetInt64(7),
                        reader.IsDBNull(8) ? null : reader.GetInt64(8),
                        reader.GetInt16(11),
                        []));
                }

                if (reader.IsDBNull(9))
                {
                    throw new InvalidOperationException($"Player {playerId} has a position in Bat Mon round {roundId} without a bet.");
                }

                read[^1].Bets.Add(new PlacedBet(playerId, reader.GetInt16(9), reader.GetInt64(10)));
            }
        }

        return new BatMonPlayerHistoryPage(total, [.. read.Select(round => round.Settled ? Settled(round, playerId) : Refunded(round, playerId))]);
    }

    /// <summary>
    /// The real players whose net winnings — returns less stakes, the jackpot shares apart — over the rounds settled in
    /// [<paramref name="settledFrom"/>, <paramref name="settledUntil"/>) are above 0, the most first, at most <paramref name="count"/>.
    /// </summary>
    public async Task<IReadOnlyList<BatMonWinner>> ReadTopWinnersAsync(
        DateTimeOffset settledFrom, DateTimeOffset settledUntil, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // The window's rounds by ix_batmon_round_settled (game_id, settled_at DESC) WHERE status = 3; their positions by the primary key.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT w.player_id, pl.display_name, w.net
              FROM (SELECT p.player_id, sum(p.returned - p.stake)::bigint AS net
                      FROM game.batmon_round AS r
                      JOIN game.batmon_round_player AS p ON p.round_id = r.id
                     WHERE r.game_id = $1 AND r.status = {(short)BatMonRoundStatus.Settled}
                       AND r.settled_at >= $2 AND r.settled_at < $3
                       AND {RealPlayer}
                     GROUP BY p.player_id
                    HAVING sum(p.returned - p.stake) > 0) AS w
              JOIN identity.player AS pl ON pl.id = w.player_id
             ORDER BY w.net DESC, w.player_id
             LIMIT $4
            """,
            ReadStatement);
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = GameId });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = settledFrom });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = settledUntil });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = count });

        var winners = new List<BatMonWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new BatMonWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    /// <summary>A settled round, its return computed again under its cells: what the settlement wrote, or the read fails.</summary>
    private static BatMonPlayerRound Settled(Read round, long playerId)
    {
        if (round.Returned is not { } written || round.Outcome is not { } outcome || round.Bonus is not { } bonus)
        {
            throw new InvalidOperationException($"Bat Mon round {round.Id} is settled without its cells, its X2 cells or the return of player {playerId}.");
        }

        var settlement = RoundRules.Settle(outcome, bonus, round.Bets, round.RulesVersion);
        if (settlement.Staked != round.Stake || settlement.ReturnedByPlayer[playerId] != written)
        {
            throw new InvalidOperationException(
                $"Bat Mon round {round.Id}: player {playerId}'s bets add up to {settlement.Staked} staked and {settlement.ReturnedByPlayer[playerId]} "
                + $"returned under its cells, the settlement wrote {round.Stake} and {written}.");
        }

        return new BatMonPlayerRound(round.Counter, round.FirstBetAt, outcome, bonus, round.Stake, written, GatesOf(round.Bets));
    }

    /// <summary>A refunded round: its stakes back — never its cells (it was not revealed) nor a return written by a settlement.</summary>
    private static BatMonPlayerRound Refunded(Read round, long playerId)
    {
        var staked = round.Bets.Sum(bet => bet.Amount);
        if (staked != round.Stake || round.Returned is not null || round.Outcome is not null || round.Bonus is not null)
        {
            throw new InvalidOperationException(
                $"Bat Mon round {round.Id}: player {playerId}'s refunded bets add up to {staked}, its position holds {round.Stake}"
                + $"{(round.Returned is { } written ? $" and a return of {written}" : "")}"
                + $"{(round.Outcome is not null || round.Bonus is not null ? " and the round holds cells" : "")}.");
        }

        return new BatMonPlayerRound(round.Counter, round.FirstBetAt, null, null, round.Stake, round.Stake, GatesOf(round.Bets));
    }

    private static List<BatMonGateStake> GatesOf(IEnumerable<PlacedBet> bets) =>
        [.. bets.GroupBy(bet => bet.Gate).OrderBy(gate => gate.Key).Select(gate => new BatMonGateStake(gate.Key, gate.Sum(bet => bet.Amount)))];

    private static int[] Cells(NpgsqlDataReader reader, int ordinal) => [.. reader.GetFieldValue<short[]>(ordinal).Select(cell => (int)cell)];

    private sealed record Read(
        long Id,
        long Counter,
        bool Settled,
        DateTimeOffset FirstBetAt,
        Outcome? Outcome,
        BonusCells? Bonus,
        long Stake,
        long? Returned,
        short RulesVersion,
        List<PlacedBet> Bets);
}

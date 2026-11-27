using Games.Roulette;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Roulette;

/// <summary>What a player staked on one gate of a round, and what the settlement gave back for it.</summary>
public sealed record RouletteGateResult(int GateId, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <summary>One settled round of a player: its number, the player's totals and each gate it still held at the close (ascending).</summary>
public sealed record RoulettePlayerRound(long Gn, DateTimeOffset OpensAt, int Number, long Stake, long Returned, IReadOnlyList<RouletteGateResult> Gates)
{
    public long Net => Returned - Stake;
}

/// <summary>A page of a player's history, and how many rounds the whole history holds (at most <see cref="RouletteHistoryStore.MaxPlayerRounds"/>).</summary>
public sealed record RoulettePlayerHistoryPage(int Total, IReadOnlyList<RoulettePlayerRound> Rounds);

/// <summary>A player of the day's top winners: its net winnings over the window, always above 0.</summary>
public sealed record RouletteDayWinner(long PlayerId, string DisplayName, long Net);

/// <summary>A name of the crowd (kind 3) — no wallet, no login —, with when it was made: what the virtual table shows.</summary>
public sealed record RouletteCrowdName(long PlayerId, string DisplayName, DateTimeOffset CreatedAt);

/// <summary>
/// The reads behind a Roulette version's popups (docs/THIET-KE-ROULETTE.md §4.9): a player's settled rounds and the day's top winners. Read-only, as the runtime
/// role, each one statement bounded by <see cref="ReadStatement"/>. The family's store: the game id is a parameter. The results the statistics are drawn from are the
/// round store's (<see cref="IRouletteRoundStore.ReadResultsAsync"/>).
/// </summary>
/// <remarks>
/// 🔴 A round's number leaves the database here only once it is settled: that is the start of phase 4, the frame that throws the ball. A cancelled bet is never
/// shown: the money came back. A round whose every bet was cancelled has <c>stake = 0</c> and no line: it netted to nothing.
/// </remarks>
public sealed class RouletteHistoryStore(NpgsqlDataSource dataSource, short gameId)
{
    /// <summary>The time one read may take: what a game host gives one query (DatabaseWork.DatabaseBudget, 5 s).</summary>
    public static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    /// <summary>The rounds a player's history goes back to, newest first: as many as Sicbo's and Baccarat's.</summary>
    public const int MaxPlayerRounds = 500;

    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    /// <summary>
    /// The page of a player's settled rounds that skips the newest <paramref name="skip"/> and holds at most <paramref name="take"/>, newest first, among its newest
    /// <see cref="MaxPlayerRounds"/>; with how many those are. What each gate returned is computed again from the round's live bets and number with the game's own
    /// rules (<see cref="RoundRules.Settle"/>), and must add up to what the settlement wrote for the player — or the read fails.
    /// </summary>
    public async Task<RoulettePlayerHistoryPage> ReadPlayerHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH mine AS (
                SELECT p.round_id, p.stake, p.returned
                  FROM game.roulette_round_player AS p
                  JOIN game.roulette_round AS r ON r.id = p.round_id
                 WHERE p.player_id = $1 AND r.game_id = $2 AND r.status = {(short)RouletteRoundStatus.Settled} AND p.stake > 0
                 ORDER BY p.round_id DESC
                 LIMIT $3),
            page AS (
                SELECT m.round_id, m.stake, m.returned
                  FROM mine AS m
                 ORDER BY m.round_id DESC
                OFFSET $4
                 LIMIT $5)
            SELECT (SELECT count(*) FROM mine)::integer,
                   r.id, r.gn, r.opens_at, r.result, pg.stake, pg.returned, b.id, b.gate, b.amount
              FROM (SELECT 1) AS one
              LEFT JOIN page AS pg ON true
              LEFT JOIN game.roulette_round AS r ON r.id = pg.round_id
              LEFT JOIN game.roulette_bet AS b ON b.round_id = pg.round_id AND b.player_id = $1 AND b.cancelled_by IS NULL
             ORDER BY r.id DESC, b.id
            """,
            ReadStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Integer(MaxPlayerRounds));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(take));

        var total = 0;
        var pageRounds = new List<(long Id, long Gn, DateTimeOffset OpensAt, int Number, long Stake, long Returned, List<PlacedBet> Bets)>();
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
                if (pageRounds.Count == 0 || pageRounds[^1].Id != roundId)
                {
                    pageRounds.Add((
                        roundId,
                        reader.GetInt64(2),
                        reader.GetFieldValue<DateTimeOffset>(3),
                        reader.IsDBNull(4) ? throw new InvalidOperationException($"Roulette round {roundId} is settled without a number.") : reader.GetInt16(4),
                        reader.GetInt64(5),
                        reader.IsDBNull(6) ? throw new InvalidOperationException($"Roulette round {roundId} is settled without the result of player {playerId}.") : reader.GetInt64(6),
                        []));
                }

                if (reader.IsDBNull(7))
                {
                    throw new InvalidOperationException($"Player {playerId} has a position in Roulette round {roundId} without a live bet.");
                }

                pageRounds[^1].Bets.Add(new PlacedBet(reader.GetInt64(7), playerId, reader.GetInt16(8), reader.GetInt64(9)));
            }
        }

        var rounds = new List<RoulettePlayerRound>(pageRounds.Count);
        foreach (var round in pageRounds)
        {
            var outcome = RoundRules.Settle(round.Bets, round.Number);
            if (outcome.TotalStake != round.Stake || outcome.TotalReturned != round.Returned)
            {
                throw new InvalidOperationException(
                    $"Roulette round {round.Id}: player {playerId}'s live bets add up to {outcome.TotalStake} staked and {outcome.TotalReturned} returned, "
                    + $"the settlement wrote {round.Stake} and {round.Returned}.");
            }

            var gates = outcome.Bets
                .GroupBy(bet => bet.GateId)
                .OrderBy(gate => gate.Key)
                .Select(gate => new RouletteGateResult(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Returned)))
                .ToList();
            rounds.Add(new RoulettePlayerRound(round.Gn, round.OpensAt, round.Number, round.Stake, round.Returned, gates));
        }

        return new RoulettePlayerHistoryPage(total, rounds);
    }

    /// <summary>
    /// The players whose net winnings over the rounds settled in [<paramref name="settledFrom"/>, <paramref name="settledUntil"/>) are above 0, best first (ties by player
    /// id), at most <paramref name="count"/>; test accounts and the crowd (kind 3) left out, as Sicbo's ranking does.
    /// </summary>
    public async Task<IReadOnlyList<RouletteDayWinner>> ReadTopWinnersAsync(
        DateTimeOffset settledFrom, DateTimeOffset settledUntil, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // As Sicbo's: the window's rounds found by game number from the newest that opened before its start.
        await using var command = dataSource.CreateCommand(
            """
            SELECT w.player_id, pl.display_name, w.net
              FROM (SELECT p.player_id, sum(p.returned - p.stake)::bigint AS net
                      FROM game.roulette_round AS r
                      JOIN game.roulette_round_player AS p ON p.round_id = r.id
                     WHERE r.game_id = $1
                       AND r.gn >= coalesce((SELECT b.gn
                                               FROM game.roulette_round AS b
                                              WHERE b.game_id = $1 AND b.opens_at < $2
                                              ORDER BY b.gn DESC
                                              LIMIT 1), 0)
                       AND r.status = 3 AND r.settled_at >= $2 AND r.settled_at < $3
                       AND NOT EXISTS (SELECT FROM identity.player AS t
                                        WHERE t.id = p.player_id AND (t.is_test_account OR t.kind = 3 OR t.status = 3))
                     GROUP BY p.player_id
                    HAVING sum(p.returned - p.stake) > 0) AS w
              JOIN identity.player AS pl ON pl.id = w.player_id
             ORDER BY w.net DESC, w.player_id
             LIMIT $4
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Timestamp(settledFrom));
        command.Parameters.Add(Timestamp(settledUntil));
        command.Parameters.Add(Integer(count));

        var winners = new List<RouletteDayWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new RouletteDayWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    /// <summary>
    /// The crowd's names (kind 3) the virtual table and its top may show, by id: no test account, no game's crowd pool — as Sicbo's and Baccarat's read them. Names only, with when each was made (what CrowdNames splits
    /// them by).
    /// </summary>
    public async Task<IReadOnlyList<RouletteCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT p.id, p.display_name, p.created_at
              FROM identity.player AS p
             WHERE p.kind = 3
               AND NOT p.is_test_account
               AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
             ORDER BY p.id
            """,
            ReadStatement);
        var names = new List<RouletteCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new RouletteCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value.ToUniversalTime() };
}

using Games.Xeng;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Xeng;

/// <summary>What a player staked on one gate of a round, and what the settlement gave back for it.</summary>
public sealed record XengGateResult(int GateId, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <summary>One settled round of a player: its result, the player's totals and each gate it bet (ascending).</summary>
public sealed record XengPlayerRound(long Gn, DateTimeOffset OpensAt, RoundResult Result, long Stake, long Returned, IReadOnlyList<XengGateResult> Gates)
{
    public long Net => Returned - Stake;
}

/// <summary>A page of a player's history, and how many rounds the whole history holds (at most <see cref="XengHistoryStore.MaxPlayerRounds"/>).</summary>
public sealed record XengPlayerHistoryPage(int Total, IReadOnlyList<XengPlayerRound> Rounds);

/// <summary>A player of the day's top winners: its net winnings over the window, always above 0.</summary>
public sealed record XengDayWinner(long PlayerId, string DisplayName, long Net);

/// <summary>A crowd name (kind 3) the virtual table and its top may show, and when it was made — what CrowdNames splits the names by.</summary>
public sealed record XengCrowdName(long PlayerId, string DisplayName, DateTimeOffset CreatedAt);

/// <summary>
/// The reads behind a Xèng version's popups and its JACKPOT board (docs/THIET-KE-XENG.md §4.8): a player's settled rounds, the day's top
/// winners, the names of a round's players. Read-only, as the runtime role, each one statement bounded by <see cref="ReadStatement"/>.
/// The family's store: the game id is a parameter.
/// </summary>
/// <remarks>
/// 🔴 A round's result leaves the database here only once it is settled — phase 4, after the light has stopped in phase 3.
/// </remarks>
public sealed class XengHistoryStore(NpgsqlDataSource dataSource, short gameId)
{
    /// <summary>The time one read may take: what a game host gives one query (DatabaseWork.DatabaseBudget, 5 s).</summary>
    public static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    /// <summary>The rounds a player's history goes back to, newest first: as many as Sicbo's, Baccarat's and Roulette's.</summary>
    public const int MaxPlayerRounds = 500;

    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    /// <summary>
    /// The page of a player's settled rounds that skips the newest <paramref name="skip"/> and holds at most <paramref name="take"/>, newest first, among its newest
    /// <see cref="MaxPlayerRounds"/>; with how many those are. What each gate returned is computed again from the round's bets and result with the game's own rules
    /// (<see cref="RoundRules.Settle"/>), and must add up to what the settlement wrote for the player — or the read fails.
    /// </summary>
    public async Task<XengPlayerHistoryPage> ReadPlayerHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH mine AS (
                SELECT p.round_id, p.stake, p.returned
                  FROM game.xeng_round_player AS p
                  JOIN game.xeng_round AS r ON r.id = p.round_id
                 WHERE p.player_id = $1 AND r.game_id = $2 AND r.status = {(short)XengRoundStatus.Settled}
                 ORDER BY p.round_id DESC
                 LIMIT $3),
            page AS (
                SELECT m.round_id, m.stake, m.returned
                  FROM mine AS m
                 ORDER BY m.round_id DESC
                OFFSET $4
                 LIMIT $5)
            SELECT (SELECT count(*) FROM mine)::integer,
                   r.id, r.gn, r.opens_at, r.score, r.cells, pg.stake, pg.returned, b.id, b.gate, b.amount
              FROM (SELECT 1) AS one
              LEFT JOIN page AS pg ON true
              LEFT JOIN game.xeng_round AS r ON r.id = pg.round_id
              LEFT JOIN game.xeng_bet AS b ON b.round_id = pg.round_id AND b.player_id = $1
             ORDER BY r.id DESC, b.id
            """,
            ReadStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Integer(MaxPlayerRounds));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(take));

        var total = 0;
        var pageRounds = new List<(long Id, long Gn, DateTimeOffset OpensAt, RoundResult Result, long Stake, long Returned, List<PlacedBet> Bets)>();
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
                        reader.IsDBNull(4)
                            ? throw new InvalidOperationException($"Xeng round {roundId} is settled without a result.")
                            : RoundResult.Of(reader.GetInt16(4), [.. reader.GetFieldValue<short[]>(5).Select(cell => (int)cell)]),
                        reader.GetInt64(6),
                        reader.IsDBNull(7) ? throw new InvalidOperationException($"Xeng round {roundId} is settled without the result of player {playerId}.") : reader.GetInt64(7),
                        []));
                }

                if (reader.IsDBNull(8))
                {
                    throw new InvalidOperationException($"Player {playerId} has a position in Xeng round {roundId} without a bet.");
                }

                pageRounds[^1].Bets.Add(new PlacedBet(reader.GetInt64(8), playerId, reader.GetInt16(9), reader.GetInt64(10)));
            }
        }

        var rounds = new List<XengPlayerRound>(pageRounds.Count);
        foreach (var round in pageRounds)
        {
            var outcome = RoundRules.Settle(round.Bets, round.Result);
            if (outcome.TotalStake != round.Stake || outcome.TotalReturned != round.Returned)
            {
                throw new InvalidOperationException(
                    $"Xeng round {round.Id}: player {playerId}'s bets add up to {outcome.TotalStake} staked and {outcome.TotalReturned} returned, "
                    + $"the settlement wrote {round.Stake} and {round.Returned}.");
            }

            var gates = outcome.Bets
                .GroupBy(bet => bet.GateId)
                .OrderBy(gate => gate.Key)
                .Select(gate => new XengGateResult(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Returned)))
                .ToList();
            rounds.Add(new XengPlayerRound(round.Gn, round.OpensAt, round.Result, round.Stake, round.Returned, gates));
        }

        return new XengPlayerHistoryPage(total, rounds);
    }

    /// <summary>
    /// The players whose net winnings over the rounds settled in [<paramref name="settledFrom"/>, <paramref name="settledUntil"/>) are above 0, best first (ties by player
    /// id), at most <paramref name="count"/>; test accounts and the crowd (kind 3) left out, as Sicbo's ranking does.
    /// </summary>
    public async Task<IReadOnlyList<XengDayWinner>> ReadTopWinnersAsync(
        DateTimeOffset settledFrom, DateTimeOffset settledUntil, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // As Roulette's: the window's rounds found by game number from the newest that opened before its start.
        await using var command = dataSource.CreateCommand(
            """
            SELECT w.player_id, pl.display_name, w.net
              FROM (SELECT p.player_id, sum(p.returned - p.stake)::bigint AS net
                      FROM game.xeng_round AS r
                      JOIN game.xeng_round_player AS p ON p.round_id = r.id
                     WHERE r.game_id = $1
                       AND r.gn >= coalesce((SELECT b.gn
                                               FROM game.xeng_round AS b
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

        var winners = new List<XengDayWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new XengDayWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    /// <summary>
    /// The display name of each player who holds a position in round <paramref name="roundId"/>: the JACKPOT board names every winner, and a winner may have left the
    /// table before phase 4.
    /// </summary>
    public async Task<IReadOnlyDictionary<long, string>> ReadRoundNamesAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT p.player_id, pl.display_name
              FROM game.xeng_round_player AS p
              JOIN identity.player AS pl ON pl.id = p.player_id
             WHERE p.round_id = $1
            """,
            ReadStatement);
        command.Parameters.Add(Bigint(roundId));
        var names = new Dictionary<long, string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names[reader.GetInt64(0)] = reader.GetString(1);
        }

        return names;
    }

    /// <summary>
    /// The crowd's names (kind 3) the virtual table and its top may show, by id: no test account, no game's crowd pool — as Roulette's, Sicbo's and Baccarat's read
    /// them. Names only, with when each was made (what CrowdNames splits them by).
    /// </summary>
    public async Task<IReadOnlyList<XengCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken)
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
        var names = new List<XengCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new XengCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };
}

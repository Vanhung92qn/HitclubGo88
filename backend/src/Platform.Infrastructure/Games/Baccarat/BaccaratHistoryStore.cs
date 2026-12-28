using Games.Baccarat;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Baccarat;

/// <summary>A round whose result phase has started, as the statistics popup and the history show it.</summary>
/// <param name="Steered">The close laid another coup (an admin lever): <see cref="Md5"/> was the dealt coup's and does not open with this one.</param>
public sealed record BaccaratResultRecord(long Gn, DateTimeOffset OpensAt, Coup Coup, string Key, int KeyIndex, string Md5, bool Steered);

/// <summary>What a player staked on one gate of a round, and what the settlement gave back for it (a tie's refund included).</summary>
public sealed record BaccaratGateResult(int GateId, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <summary>One settled round of a player: the round's result, the player's totals and each gate it bet on (ascending).</summary>
public sealed record BaccaratPlayerRound(BaccaratResultRecord Round, long Stake, long Returned, IReadOnlyList<BaccaratGateResult> Gates)
{
    public long Net => Returned - Stake;
}

/// <summary>A page of a player's history, and how many rounds the whole history holds (at most <see cref="BaccaratHistoryStore.MaxPlayerRounds"/>).</summary>
public sealed record BaccaratPlayerHistoryPage(int Total, IReadOnlyList<BaccaratPlayerRound> Rounds);

/// <summary>A player of the day's top winners: its net winnings over the window, always above 0.</summary>
/// <param name="AvatarId">The avatar it chose; null for none, as a virtual racer's always is.</param>
public sealed record BaccaratDayWinner(long PlayerId, string DisplayName, long Net, short? AvatarId = null);

/// <summary>A name of the crowd (kind 3) — no wallet, no login —, with when it was made: what the virtual table shows.</summary>
public sealed record BaccaratCrowdName(long PlayerId, string DisplayName, DateTimeOffset CreatedAt);

/// <summary>
/// The reads behind a Baccarat version's popups (docs/THIET-KE-BACCARAT.md §4.7): the results the statistics and the road are
/// drawn from, a player's settled rounds and the day's top winners. Read-only, as the runtime role, each one statement
/// bounded by <see cref="ReadStatement"/>. The family's store: the game id is a parameter.
/// </summary>
/// <remarks>
/// 🔴 A round's coup and its key leave the database here only once its result phase has started (<c>reveals_at &lt;=
/// clock_timestamp()</c>, the database's clock as the round's schedule is): before it, the client's MD5 would be opened before
/// the bets close — and the close may yet steer it. Voided rounds are never shown: they have no result.
/// </remarks>
public sealed class BaccaratHistoryStore(NpgsqlDataSource dataSource, short gameId)
{
    /// <summary>The time one read may take: what a game host gives one query (DatabaseWork.DatabaseBudget, 5 s).</summary>
    public static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    /// <summary>The rounds a player's history goes back to, newest first: as many as Sicbo's (SicboHistoryStore.MaxPlayerRounds).</summary>
    public const int MaxPlayerRounds = 500;

    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    /// <summary>
    /// The version's rates, picked from its game id: the read of a player's history re-settles a round by the table it was paid by.
    /// 🔴 Asked by that read and never while the store is built: the live versions (324, 328) read the crowd's names from this store
    /// and have no table here (<see cref="BaccaratVariants"/>), and their hosted services ended the whole game host at its start
    /// (production, 2026-12-28).
    /// </summary>
    private Paytable Paytable => BaccaratVariants.PaytableOf(GameId);

    /// <summary>The newest <paramref name="count"/> rounds whose result phase has started — closed or settled, never voided — newest first.</summary>
    public async Task<IReadOnlyList<BaccaratResultRecord>> ReadResultsAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {ResultColumns}
              FROM game.baccarat_round AS r
             WHERE r.game_id = $1 AND r.status IN ({Played}) AND r.reveals_at <= clock_timestamp()
             ORDER BY r.gn DESC
             LIMIT $2
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Integer(count));
        var results = new List<BaccaratResultRecord>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadResult(reader, 0));
        }

        return results;
    }

    /// <summary>
    /// The page of a player's settled rounds that skips the newest <paramref name="skip"/> and holds at most
    /// <paramref name="take"/>, newest first, among its newest <see cref="MaxPlayerRounds"/>; with how many those are. What
    /// each gate returned is computed again from the round's bets and coup with the game's own rules
    /// (<see cref="RoundRules.Settle"/>), and must add up to what the settlement wrote for the player — or the read fails.
    /// </summary>
    public async Task<BaccaratPlayerHistoryPage> ReadPlayerHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH mine AS (
                SELECT p.round_id, p.stake, p.returned
                  FROM game.baccarat_round_player AS p
                  JOIN game.baccarat_round AS r ON r.id = p.round_id
                 WHERE p.player_id = $1 AND r.game_id = $2 AND r.status = {(short)BaccaratRoundStatus.Settled}
                   AND r.reveals_at <= clock_timestamp()
                 ORDER BY p.round_id DESC
                 LIMIT $3),
            page AS (
                SELECT m.round_id, m.stake, m.returned
                  FROM mine AS m
                 ORDER BY m.round_id DESC
                OFFSET $4
                 LIMIT $5)
            SELECT (SELECT count(*) FROM mine)::integer,
                   r.id, {ResultColumns}, pg.stake, pg.returned, b.id, b.gate, b.amount
              FROM (SELECT 1) AS one
              LEFT JOIN page AS pg ON true
              LEFT JOIN game.baccarat_round AS r ON r.id = pg.round_id
              LEFT JOIN game.baccarat_bet AS b ON b.round_id = pg.round_id AND b.player_id = $1
             ORDER BY r.id DESC, b.id
            """,
            ReadStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Integer(MaxPlayerRounds));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(take));

        const int After = 2 + ResultColumnCount;
        var total = 0;
        var pageRounds = new List<(long Id, BaccaratResultRecord Round, long Stake, long Returned, List<PlacedBet> Bets)>();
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
                        ReadResult(reader, 2),
                        reader.GetInt64(After),
                        reader.IsDBNull(After + 1) ? throw new InvalidOperationException($"Baccarat round {roundId} is settled without the result of player {playerId}.") : reader.GetInt64(After + 1),
                        []));
                }

                if (reader.IsDBNull(After + 2))
                {
                    throw new InvalidOperationException($"Player {playerId} has a position in Baccarat round {roundId} without a bet.");
                }

                pageRounds[^1].Bets.Add(new PlacedBet(reader.GetInt64(After + 2), playerId, reader.GetInt16(After + 3), reader.GetInt64(After + 4)));
            }
        }

        var rounds = new List<BaccaratPlayerRound>(pageRounds.Count);
        foreach (var round in pageRounds)
        {
            var outcome = RoundRules.Settle(round.Bets, round.Round.Coup, Paytable);
            if (outcome.TotalStake != round.Stake || outcome.TotalReturned != round.Returned)
            {
                throw new InvalidOperationException(
                    $"Baccarat round {round.Id}: player {playerId}'s bets add up to {outcome.TotalStake} staked and {outcome.TotalReturned} returned, "
                    + $"the settlement wrote {round.Stake} and {round.Returned}.");
            }

            var gates = outcome.Bets
                .GroupBy(bet => bet.GateId)
                .OrderBy(gate => gate.Key)
                .Select(gate => new BaccaratGateResult(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Returned)))
                .ToList();
            rounds.Add(new BaccaratPlayerRound(round.Round, round.Stake, round.Returned, gates));
        }

        return new BaccaratPlayerHistoryPage(total, rounds);
    }

    /// <summary>
    /// The players whose net winnings over the rounds settled in [<paramref name="settledFrom"/>, <paramref name="settledUntil"/>)
    /// are above 0, best first (ties by player id), at most <paramref name="count"/>; test accounts and the crowd (kind 3) left
    /// out, as Sicbo's ranking does (SicboHistoryStore.ReadTopWinnersAsync).
    /// </summary>
    public async Task<IReadOnlyList<BaccaratDayWinner>> ReadTopWinnersAsync(
        DateTimeOffset settledFrom, DateTimeOffset settledUntil, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // As Sicbo's: the window's rounds found by game number from the newest that opened before its start.
        await using var command = dataSource.CreateCommand(
            """
            SELECT w.player_id, pl.display_name, w.net, pl.avatar_id
              FROM (SELECT p.player_id, sum(p.returned - p.stake)::bigint AS net
                      FROM game.baccarat_round AS r
                      JOIN game.baccarat_round_player AS p ON p.round_id = r.id
                     WHERE r.game_id = $1
                       AND r.gn >= coalesce((SELECT b.gn
                                               FROM game.baccarat_round AS b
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

        var winners = new List<BaccaratDayWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new BaccaratDayWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), reader.IsDBNull(3) ? null : reader.GetInt16(3)));
        }

        return winners;
    }

    /// <summary>
    /// The crowd's names (kind 3) the virtual table and its top may show, by id: no test account, no game's crowd pool — as
    /// Sicbo's and Rồng Hổ's read them. Names only, with when each was made (what CrowdNames splits them by).
    /// </summary>
    public async Task<IReadOnlyList<BaccaratCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken)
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
        var names = new List<BaccaratCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new BaccaratCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }

    /// <summary>Closed (its result phase may have started) or settled: a round played to its result.</summary>
    private const string Played = "2, 3";

    private const string ResultColumns = "r.gn, r.opens_at, r.player_cards, r.banker_cards, r.result_key, r.key_index, r.md5, r.steered";

    private const int ResultColumnCount = 8;

    private static BaccaratResultRecord ReadResult(NpgsqlDataReader reader, int first)
    {
        IReadOnlyList<Card> Hand(int ordinal) => [.. reader.GetFieldValue<short[]>(ordinal).Select(code => new Card(code))];
        return new BaccaratResultRecord(
            reader.GetInt64(first),
            reader.GetFieldValue<DateTimeOffset>(first + 1),
            new Coup(Hand(first + 2), Hand(first + 3)),
            reader.GetString(first + 4),
            reader.GetInt16(first + 5),
            reader.GetString(first + 6),
            reader.GetBoolean(first + 7));
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value.ToUniversalTime() };
}

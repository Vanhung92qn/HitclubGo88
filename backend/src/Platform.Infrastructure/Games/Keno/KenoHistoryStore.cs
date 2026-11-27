using System.Globalization;
using Games.Keno;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Keno;

/// <summary>One settled round of a player: its balls, the player's totals, what each side gate and each ticket of the player staked and returned.</summary>
public sealed record KenoPlayerRoundResult(
    long Gn,
    DateTimeOffset OpensAt,
    Draw Balls,
    long Stake,
    long Returned,
    IReadOnlyList<BetResult> Bets,
    IReadOnlyList<TicketResult> Tickets);

/// <summary>A page of a player's history, and how many rounds the whole history holds (at most <see cref="KenoHistoryStore.MaxPlayerRounds"/>).</summary>
public sealed record KenoPlayerHistoryPage(int Total, IReadOnlyList<KenoPlayerRoundResult> Rounds);

/// <summary>A player of the day's top winners: its net winnings over the window, always above 0.</summary>
public sealed record KenoDayWinner(long PlayerId, string DisplayName, long Net);

/// <summary>A settled round's balls with its number: what the statistics popup is drawn from.</summary>
public sealed record KenoSettledRound(long Gn, Draw Balls);

/// <summary>A name of the crowd (kind 3) — no wallet, no login —, with when it was made: what the virtual table shows (docs/THIET-KE-KENO.md §4.14).</summary>
public sealed record KenoCrowdName(long PlayerId, string DisplayName, DateTimeOffset CreatedAt);

/// <summary>
/// A popped Keno jackpot as its round's last frame and its history show it (docs/THIET-KE-KENO.md §4.15): the core's pop (game.jackpot_pop, its pool the
/// tier's) and shares, with what V243 keeps beside them — the round's ten balls, each winner's ticket. <see cref="Balls"/> and a winner's
/// <see cref="KenoJackpotRecordWinner.Numbers"/> are null only for a pop written without them, which no close does.
/// </summary>
public sealed record KenoJackpotRecord(long PopId, JackpotTier Tier, long Gn, DateTimeOffset DecidedAt, long Amount, IReadOnlyList<int>? Balls, IReadOnlyList<KenoJackpotRecordWinner> Winners);

/// <summary>A name a Keno pop was shared to: a real player's share (<see cref="Wallet"/>, paid) or a name of the virtual table's; its ticket's numbers.</summary>
public sealed record KenoJackpotRecordWinner(long PlayerId, string DisplayName, long Won, bool Wallet, IReadOnlyList<int>? Numbers);

/// <summary>
/// The reads behind Keno's popups (docs/THIET-KE-KENO.md §4.9): a player's settled rounds, the day's top winners, the settled rounds of the
/// statistics. Read-only, as the runtime role, each one statement bounded by <see cref="ReadStatement"/>. The family's store: the game id is a
/// parameter.
/// </summary>
/// <remarks>🔴 A round's balls leave the database here only once it is settled — after its whole fall on the table (phase 3 ends with the settlement).</remarks>
public sealed class KenoHistoryStore(NpgsqlDataSource dataSource, short gameId)
{
    /// <summary>The time one read may take: what a game host gives one query (DatabaseWork.DatabaseBudget, 5 s).</summary>
    public static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    /// <summary>The rounds a player's history goes back to, newest first: as many as Sicbo's, Baccarat's and Roulette's.</summary>
    public const int MaxPlayerRounds = 500;

    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    /// <summary>
    /// The page of a player's settled rounds that skips the newest <paramref name="skip"/> and holds at most <paramref name="take"/>, newest first,
    /// among its newest <see cref="MaxPlayerRounds"/>; with how many those are. What each side bet and ticket returned is computed again from the
    /// round's balls with the game's own rules (<see cref="RoundRules.Settle"/>: every bet and ticket stands alone), and must add up to what the
    /// settlement wrote for the player — or the read fails.
    /// </summary>
    public async Task<KenoPlayerHistoryPage> ReadPlayerHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH mine AS (
                SELECT p.round_id, p.stake, p.returned
                  FROM game.keno_round_player AS p
                  JOIN game.keno_round AS r ON r.id = p.round_id
                 WHERE p.player_id = $1 AND r.game_id = $2 AND r.status = {(short)KenoRoundStatus.Settled}
                 ORDER BY p.round_id DESC
                 LIMIT $3),
            page AS (
                SELECT m.round_id, m.stake, m.returned
                  FROM mine AS m
                 ORDER BY m.round_id DESC
                OFFSET $4
                 LIMIT $5)
            SELECT (SELECT count(*) FROM mine)::integer,
                   r.id, r.gn, r.opens_at, r.balls, pg.stake, pg.returned,
                   coalesce((SELECT array_agg(b.id ORDER BY b.id) FROM game.keno_bet AS b WHERE b.round_id = r.id AND b.player_id = $1), ARRAY[]::bigint[]),
                   coalesce((SELECT array_agg(b.gate ORDER BY b.id) FROM game.keno_bet AS b WHERE b.round_id = r.id AND b.player_id = $1), ARRAY[]::smallint[]),
                   coalesce((SELECT array_agg(b.amount ORDER BY b.id) FROM game.keno_bet AS b WHERE b.round_id = r.id AND b.player_id = $1), ARRAY[]::bigint[]),
                   coalesce((SELECT array_agg(t.id ORDER BY t.id) FROM game.keno_ticket AS t WHERE t.round_id = r.id AND t.player_id = $1), ARRAY[]::bigint[]),
                   coalesce((SELECT array_agg(t.ticket_index ORDER BY t.id) FROM game.keno_ticket AS t WHERE t.round_id = r.id AND t.player_id = $1), ARRAY[]::integer[]),
                   coalesce((SELECT array_agg(array_to_string(t.numbers, ',') ORDER BY t.id) FROM game.keno_ticket AS t WHERE t.round_id = r.id AND t.player_id = $1), ARRAY[]::text[]),
                   coalesce((SELECT array_agg(t.amount ORDER BY t.id) FROM game.keno_ticket AS t WHERE t.round_id = r.id AND t.player_id = $1), ARRAY[]::bigint[])
              FROM (SELECT 1) AS one
              LEFT JOIN page AS pg ON true
              LEFT JOIN game.keno_round AS r ON r.id = pg.round_id
             ORDER BY r.id DESC
            """,
            ReadStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Integer(MaxPlayerRounds));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(take));
        var total = 0;
        var rounds = new List<KenoPlayerRoundResult>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            total = reader.GetInt32(0);
            if (reader.IsDBNull(1))
            {
                continue;
            }

            var roundId = reader.GetInt64(1);
            var balls = reader.IsDBNull(4)
                ? throw new InvalidOperationException($"Keno round {roundId} is settled without balls.")
                : Draw.Of(reader.GetFieldValue<short[]>(4).Select(ball => (int)ball));
            var stake = reader.GetInt64(5);
            var returned = reader.IsDBNull(6)
                ? throw new InvalidOperationException($"Keno round {roundId} is settled without the result of player {playerId}.")
                : reader.GetInt64(6);
            var betIds = reader.GetFieldValue<long[]>(7);
            var gates = reader.GetFieldValue<short[]>(8);
            var amounts = reader.GetFieldValue<long[]>(9);
            var ticketIds = reader.GetFieldValue<long[]>(10);
            var indexes = reader.GetFieldValue<int[]>(11);
            var numbers = reader.GetFieldValue<string[]>(12);
            var prices = reader.GetFieldValue<long[]>(13);
            var bets = betIds.Select((id, i) => new PlacedBet(id, playerId, gates[i], amounts[i])).ToList();
            var tickets = ticketIds.Select((id, i) => new PlacedTicket(id, playerId, indexes[i], [.. numbers[i].Split(',').Select(number => int.Parse(number, CultureInfo.InvariantCulture))], prices[i])).ToList();
            var outcome = RoundRules.Settle(balls, bets, tickets);
            if (outcome.TotalStake != stake || outcome.TotalReturned != returned)
            {
                throw new InvalidOperationException(
                    $"Keno round {roundId}: player {playerId}'s bets and tickets add up to {outcome.TotalStake} staked and {outcome.TotalReturned} returned, "
                    + $"the settlement wrote {stake} and {returned}.");
            }

            rounds.Add(new KenoPlayerRoundResult(reader.GetInt64(2), reader.GetFieldValue<DateTimeOffset>(3), balls, stake, returned, outcome.Bets, outcome.Tickets));
        }

        return new KenoPlayerHistoryPage(total, rounds);
    }

    /// <summary>
    /// The players whose net winnings over the rounds settled in [<paramref name="settledFrom"/>, <paramref name="settledUntil"/>) are above 0, best
    /// first (ties by player id), at most <paramref name="count"/>; test accounts and the crowd (kind 3) left out, as Roulette's ranking does.
    /// </summary>
    public async Task<IReadOnlyList<KenoDayWinner>> ReadTopWinnersAsync(DateTimeOffset settledFrom, DateTimeOffset settledUntil, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // As Roulette's: the window's rounds found by game number from the newest that opened before its start.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT w.player_id, pl.display_name, w.net
              FROM (SELECT p.player_id, sum(p.returned - p.stake)::bigint AS net
                      FROM game.keno_round AS r
                      JOIN game.keno_round_player AS p ON p.round_id = r.id
                     WHERE r.game_id = $1
                       AND r.gn >= coalesce((SELECT b.gn
                                               FROM game.keno_round AS b
                                              WHERE b.game_id = $1 AND b.opens_at < $2
                                              ORDER BY b.gn DESC
                                              LIMIT 1), 0)
                       AND r.status = {(short)KenoRoundStatus.Settled} AND r.settled_at >= $2 AND r.settled_at < $3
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
        var winners = new List<KenoDayWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new KenoDayWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    /// <summary>The newest settled rounds, newest first, at most <paramref name="limit"/>: their numbers and balls — the statistics popup's.</summary>
    public async Task<IReadOnlyList<KenoSettledRound>> ReadSettledRoundsAsync(int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        await using var command = dataSource.CreateCommand(
            $"SELECT r.gn, r.balls FROM game.keno_round AS r WHERE r.game_id = $1 AND r.status = {(short)KenoRoundStatus.Settled} ORDER BY r.gn DESC LIMIT $2",
            ReadStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Integer(limit));
        var rounds = new List<KenoSettledRound>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rounds.Add(new KenoSettledRound(reader.GetInt64(0), Draw.Of(reader.GetFieldValue<short[]>(1).Select(ball => (int)ball))));
        }

        return rounds;
    }

    /// <summary>
    /// A page of the game's popped jackpots, both tiers, newest first, each with its <paramref name="winnersEach"/> largest shares, and how many pops
    /// there are: the history popup's (docs/HOP-DONG-KENO.md §7.4). 🔴 Only pops whose round is settled (or gone with the compaction, which takes ended
    /// rounds alone): a round pops at its CLOSE, and its row holds the round's ten balls — listed before the settlement, the popup would show them
    /// before they fall (<see cref="PoppedAndSettled"/>).
    /// </summary>
    public async Task<(IReadOnlyList<KenoJackpotRecord> Pops, long Count)> ReadJackpotHistoryAsync(int skip, int limit, int winnersEach, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(winnersEach, 1);
        long count;
        await using (var counting = dataSource.CreateCommand($"SELECT count(*) FROM game.jackpot_pop AS p WHERE {PoppedAndSettled}", ReadStatement))
        {
            counting.Parameters.Add(Pools());
            count = (long)(await counting.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? 0L);
        }

        await using var command = dataSource.CreateCommand(
            $"""
            SELECT p.id, p.game_id, p.gn, p.decided_at, p.amount, r.balls
              FROM game.jackpot_pop AS p
              LEFT JOIN game.keno_jackpot_round AS r ON r.pop_id = p.id
             WHERE {PoppedAndSettled}
             ORDER BY p.id DESC
             LIMIT $2 OFFSET $3
            """,
            ReadStatement);
        command.Parameters.Add(Pools());
        command.Parameters.Add(Integer(limit));
        command.Parameters.Add(Integer(skip));
        return (await ReadPopsAsync(command, winnersEach, cancellationToken).ConfigureAwait(false), count);
    }

    /// <summary>Round <paramref name="roundId"/>'s popped jackpot, if it popped, with every share: what its <c>pfe</c> tells.</summary>
    public async Task<KenoJackpotRecord?> ReadRoundJackpotAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT p.id, p.game_id, p.gn, p.decided_at, p.amount, r.balls
              FROM game.jackpot_pop AS p
              LEFT JOIN game.keno_jackpot_round AS r ON r.pop_id = p.id
             WHERE p.game_id = ANY ($1) AND p.round_id = $2 AND p.status = 2
            """,
            ReadStatement);
        command.Parameters.Add(Pools());
        command.Parameters.Add(Bigint(roundId));
        return (await ReadPopsAsync(command, int.MaxValue, cancellationToken).ConfigureAwait(false)).SingleOrDefault();
    }

    /// <summary>
    /// <paramref name="tier"/>'s pool as the game has told it, for the lobby's icon: 🔴 while the round that popped it is closed and not yet settled
    /// — its balls still to fall — the amount it popped, never the seed the pop left, which would tell it popped before the balls do; otherwise the
    /// pool. Null: the game has no pool of that tier.
    /// </summary>
    public async Task<long?> ReadShownPoolAsync(JackpotTier tier, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT coalesce((SELECT p.amount
                               FROM game.jackpot_pop AS p
                               JOIN game.keno_round AS k ON k.id = p.round_id
                              WHERE p.game_id = j.game_id AND p.status = 2 AND k.status = {(short)KenoRoundStatus.Closed}
                              ORDER BY p.id DESC
                              LIMIT 1),
                            j.amount)
              FROM game.jackpot_pool AS j
             WHERE j.game_id = $1
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(KenoJackpots.PoolOf(GameId, tier)));
        var amount = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return amount is null or DBNull ? null : (long)amount;
    }

    // The pops a command reads (id, pool, gn, decided_at, amount, balls), each with its `winnersEach` largest shares and their tickets.
    private async Task<List<KenoJackpotRecord>> ReadPopsAsync(NpgsqlCommand command, int winnersEach, CancellationToken cancellationToken)
    {
        var pops = new List<(long Id, JackpotTier Tier, long Gn, DateTimeOffset At, long Amount, IReadOnlyList<int>? Balls)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                pops.Add((
                    reader.GetInt64(0),
                    KenoJackpots.TierOf(GameId, reader.GetInt16(1)) ?? throw new InvalidOperationException($"Pool {reader.GetInt16(1)} is not one of game {GameId}'s."),
                    reader.GetInt64(2),
                    reader.GetFieldValue<DateTimeOffset>(3),
                    reader.GetInt64(4),
                    reader.IsDBNull(5) ? null : [.. reader.GetFieldValue<short[]>(5).Select(ball => (int)ball)]));
            }
        }

        if (pops.Count == 0)
        {
            return [];
        }

        var winners = pops.ToDictionary(pop => pop.Id, _ => new List<KenoJackpotRecordWinner>());
        await using (var shares = dataSource.CreateCommand(
            """
            SELECT ranked.pop_id, ranked.player_id, ranked.display_name, ranked.won, ranked.wallet, t.numbers
              FROM (SELECT s.pop_id, s.player_id, s.display_name, s.won, s.wallet,
                           row_number() OVER (PARTITION BY s.pop_id ORDER BY s.won DESC, s.player_id) AS place
                      FROM game.jackpot_share AS s
                     WHERE s.pop_id = ANY ($1)) AS ranked
              LEFT JOIN game.keno_jackpot_ticket AS t ON t.pop_id = ranked.pop_id AND t.player_id = ranked.player_id
             WHERE ranked.place <= $2
             ORDER BY ranked.pop_id, ranked.place
            """,
            ReadStatement))
        {
            shares.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = pops.Select(pop => pop.Id).ToArray() });
            shares.Parameters.Add(Integer(winnersEach));
            await using var reader = await shares.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                winners[reader.GetInt64(0)].Add(new KenoJackpotRecordWinner(
                    reader.GetInt64(1),
                    reader.GetString(2),
                    reader.GetInt64(3),
                    reader.GetBoolean(4),
                    reader.IsDBNull(5) ? null : [.. reader.GetFieldValue<short[]>(5).Select(number => (int)number)]));
            }
        }

        return [.. pops.Select(pop => new KenoJackpotRecord(pop.Id, pop.Tier, pop.Gn, pop.At, pop.Amount, pop.Balls, winners[pop.Id]))];
    }

    // A pop of the game's pools ($1) whose round is settled, or no longer there: the compaction removes ended rounds only, and a closed round only settles.
    private static readonly string PoppedAndSettled =
        $"p.game_id = ANY ($1) AND p.status = 2 AND NOT EXISTS (SELECT 1 FROM game.keno_round AS k WHERE k.id = p.round_id AND k.status <> {(short)KenoRoundStatus.Settled})";

    private NpgsqlParameter Pools() =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = KenoJackpots.PoolsOf(GameId).ToArray() };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    /// <summary>
    /// The crowd's names (kind 3, not test accounts) the virtual table draws its guests and its top's racers from, in id order — Roulette's read: names
    /// only, no money (a crowd name has no wallet), and none of Tài Xỉu's money crowd (game.crowd_pool), whose names bet for real.
    /// </summary>
    public async Task<IReadOnlyList<KenoCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken)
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
        var names = new List<KenoCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new KenoCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };
}

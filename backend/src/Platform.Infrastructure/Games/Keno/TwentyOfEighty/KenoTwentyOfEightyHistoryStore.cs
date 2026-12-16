using Games.Keno.TwentyOfEighty;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Keno.TwentyOfEighty;

/// <summary>The table as the wire tells it: its newest round (its balls only once settled), when its first round opened, the database's clock at the read.</summary>
public sealed record KenoTwentyOfEightyTableRead(KenoTwentyOfEightyRoundRecord? Latest, DateTimeOffset? FirstOpenedAt, DateTimeOffset Clock);

/// <summary>A day the player bet on (the business calendar's), with its first and last bet and what it staked that day, in coins.</summary>
public sealed record KenoTwentyOfEightyBetDay(DateOnly Day, DateTimeOffset First, DateTimeOffset Last, long Staked);

/// <summary>
/// One of the player's bets with what its round says of it: the round's number, its status and — once SETTLED only — its balls. A round
/// closed and not yet settled tells no ball here (docs/cong/go88/HOP-DONG-KENO.md §3.4).
/// </summary>
public sealed record KenoTwentyOfEightyPlayerBet(KenoTwentyOfEightyBetRecord Bet, long Counter, KenoTwentyOfEightyRoundStatus RoundStatus, TwentyOfEightyDraw? Balls)
{
    /// <summary>The bet's net, in coins: a win its stake × (rate − 1), a loss minus its stake; nothing while its round is not settled, or voided.</summary>
    public long Net => RoundStatus != KenoTwentyOfEightyRoundStatus.Settled ? 0
        : Won ? checked(Bet.Amount * (Bet.RateHundredths - 100)) / 100 : -Bet.Amount;

    /// <summary>The bet won: its round is settled and its gate is one of the balls' winners.</summary>
    public bool Won => RoundStatus == KenoTwentyOfEightyRoundStatus.Settled && Balls is { } balls && TwentyOfEightyOutcome.Of(balls).Wins(Bet.Type);
}

/// <summary>A bet as the room's chat tells it (docs/cong/go88/HOP-DONG-KENO.md §6): who placed it — the name the pages show —, its gate, its coins, when.</summary>
public sealed record KenoTwentyOfEightyTicket(long BetId, string PlayerName, TwentyOfEightyBetType Type, long Amount, DateTimeOffset PlacedAt);

/// <summary>
/// What Keno 2415's REST reads (docs/cong/go88/HOP-DONG-KENO.md §4): the table, the published rounds, a player's days and bets — and the
/// chat's newest tickets (§6). Read-only; a round's balls leave here only once it is settled — the settlement's COMMIT is what publishes them.
/// </summary>
public sealed class KenoTwentyOfEightyHistoryStore(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan Quick = KenoTwentyOfEightyRoundStore.QuickStatement;

    private const short GameId = TwentyOfEightyGame.GameId;

    private const short TableId = TwentyOfEightyGame.TableId;

    public async Task<KenoTwentyOfEightyTableRead> ReadTableAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {KenoTwentyOfEightyRoundStore.RoundColumns},
                   (SELECT min(f.opens_at) FROM game.keno_twenty_of_eighty_round AS f WHERE f.game_id = $1 AND f.table_id = $2),
                   clock_timestamp()
              FROM (SELECT 1) AS one
              LEFT JOIN LATERAL (SELECT newest.* FROM game.keno_twenty_of_eighty_round AS newest
                                  WHERE newest.game_id = $1 AND newest.table_id = $2
                                  ORDER BY newest.counter DESC LIMIT 1) AS r ON true
            """,
            Quick);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(TableId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        const int After = KenoTwentyOfEightyRoundStore.RoundColumnCount;
        var latest = reader.IsDBNull(0) ? null : KenoTwentyOfEightyRoundStore.ReadRound(reader);
        return new KenoTwentyOfEightyTableRead(
            // The balls of a round not yet settled never leave the store: the table read tells none of them.
            latest is { Status: not KenoTwentyOfEightyRoundStatus.Settled } ? latest with { Balls = null } : latest,
            reader.IsDBNull(After) ? null : reader.GetFieldValue<DateTimeOffset>(After),
            reader.GetFieldValue<DateTimeOffset>(After + 1));
    }

    /// <summary>A round of the table by its id, once SETTLED; null otherwise — open, closed and not yet published, voided, or none.</summary>
    public async Task<KenoTwentyOfEightyRoundRecord?> ReadPublishedAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"{KenoTwentyOfEightyRoundStore.SelectRound} WHERE r.id = $1 AND r.game_id = $2 AND r.status = {(short)KenoTwentyOfEightyRoundStatus.Settled}",
            Quick);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? KenoTwentyOfEightyRoundStore.ReadRound(reader) : null;
    }

    /// <summary>
    /// The table's settled rounds, newest first, a page of them, with how many there are: all of them, or those settled in [<paramref name="from"/>,
    /// <paramref name="to"/>) when given (a business day).
    /// </summary>
    public async Task<(IReadOnlyList<KenoTwentyOfEightyRoundRecord> Rounds, long Total)> ReadPublishedAsync(
        DateTimeOffset? from, DateTimeOffset? to, int offset, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        const string Within =
            "r.game_id = $1 AND r.table_id = $2 AND r.status = 3 AND ($3::timestamptz IS NULL OR r.settled_at >= $3) AND ($4::timestamptz IS NULL OR r.settled_at < $4)";
        var rounds = new List<KenoTwentyOfEightyRoundRecord>();
        long total;
        await using (var batch = dataSource.CreateBatch())
        {
            var page = new NpgsqlBatchCommand($"{KenoTwentyOfEightyRoundStore.SelectRound} WHERE {Within} ORDER BY r.settled_at DESC, r.id DESC OFFSET $5 LIMIT $6");
            var count = new NpgsqlBatchCommand($"SELECT count(*) FROM game.keno_twenty_of_eighty_round AS r WHERE {Within}");
            foreach (var command in new[] { page, count })
            {
                command.Parameters.Add(Smallint(GameId));
                command.Parameters.Add(Smallint(TableId));
                command.Parameters.Add(Timestamp(from));
                command.Parameters.Add(Timestamp(to));
            }

            page.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = offset });
            page.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
            batch.BatchCommands.Add(page);
            batch.BatchCommands.Add(count);
            batch.Timeout = (int)Quick.TotalSeconds;
            await using var reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds.Add(KenoTwentyOfEightyRoundStore.ReadRound(reader));
            }

            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            total = reader.GetInt64(0);
        }

        return (rounds, total);
    }

    /// <summary>
    /// The days the player bet on, newest first, a page of them: days of <paramref name="timeZone"/> — the business calendar's zone, its one
    /// place (CLAUDE.md rule 14), handed in by the caller.
    /// </summary>
    public async Task<IReadOnlyList<KenoTwentyOfEightyBetDay>> ReadBetDaysAsync(
        long playerId, string timeZone, int offset, int limit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(timeZone);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        await using var command = dataSource.CreateCommand(
            """
            SELECT (b.placed_at AT TIME ZONE $2)::date AS day, min(b.placed_at), max(b.placed_at), sum(b.amount)::bigint
              FROM game.keno_twenty_of_eighty_bet AS b
             WHERE b.player_id = $1
             GROUP BY day
             ORDER BY day DESC
            OFFSET $3 LIMIT $4
            """,
            Quick);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = timeZone });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = offset });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        var days = new List<KenoTwentyOfEightyBetDay>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            days.Add(new KenoTwentyOfEightyBetDay(
                reader.GetFieldValue<DateOnly>(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetFieldValue<DateTimeOffset>(2), reader.GetInt64(3)));
        }

        return days;
    }

    /// <summary>The player's bets placed in [<paramref name="from"/>, <paramref name="to"/>), oldest first, each with what its round says of it.</summary>
    public async Task<IReadOnlyList<KenoTwentyOfEightyPlayerBet>> ReadBetsAsync(
        long playerId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT b.id, b.request_id, b.round_id, b.player_id, b.bet_type, b.amount, b.rate, b.placed_at,
                   r.counter, r.status, CASE WHEN r.status = {(short)KenoTwentyOfEightyRoundStatus.Settled} THEN r.balls END
              FROM game.keno_twenty_of_eighty_bet AS b
              JOIN game.keno_twenty_of_eighty_round AS r ON r.id = b.round_id
             WHERE b.player_id = $1 AND b.placed_at >= $2 AND b.placed_at < $3
             ORDER BY b.placed_at, b.id
            """,
            Quick);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Timestamp(from));
        command.Parameters.Add(Timestamp(to));
        var bets = new List<KenoTwentyOfEightyPlayerBet>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bets.Add(new KenoTwentyOfEightyPlayerBet(
                KenoTwentyOfEightyRoundStore.ReadBet(reader),
                reader.GetInt64(8),
                (KenoTwentyOfEightyRoundStatus)reader.GetInt16(9),
                reader.IsDBNull(10) ? null : TwentyOfEightyDraw.FromOrder(reader.GetFieldValue<short[]>(10).Select(ball => (int)ball))));
        }

        return bets;
    }

    /// <summary>
    /// The game's newest <paramref name="count"/> bets, oldest first, each under its player's display name: the tickets a page that opens the
    /// chat is told (§6). Every bet placed, whatever became of its round — a ticket tells a bet made, not its result.
    /// </summary>
    public async Task<IReadOnlyList<KenoTwentyOfEightyTicket>> ReadRecentTicketsAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        await using var command = dataSource.CreateCommand(
            """
            SELECT b.id, p.display_name, b.bet_type, b.amount, b.placed_at
              FROM game.keno_twenty_of_eighty_bet AS b
              JOIN identity.player AS p ON p.id = b.player_id
             ORDER BY b.id DESC
             LIMIT $1
            """,
            Quick);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = count });
        var tickets = new List<KenoTwentyOfEightyTicket>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tickets.Add(new KenoTwentyOfEightyTicket(
                reader.GetInt64(0), reader.GetString(1), (TwentyOfEightyBetType)reader.GetInt16(2), reader.GetInt64(3),
                reader.GetFieldValue<DateTimeOffset>(4)));
        }

        tickets.Reverse();
        return tickets;
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value is { } at ? at : DBNull.Value };
}

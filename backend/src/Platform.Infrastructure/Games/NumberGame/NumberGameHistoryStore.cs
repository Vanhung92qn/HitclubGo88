using Games.NumberGame;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.NumberGame;

/// <summary>A finished round as the result list shows it (contract §4.2): its number, when it ended, and the balls it may publish.</summary>
public sealed record NumberGameFinishedRound(long Id, short TableId, long Counter, DateTimeOffset FinishedAt, IReadOnlyList<int> Balls);

/// <summary>What a round's balls are to a page asking for them (contract §5.3): nothing at all until the round is done.</summary>
/// <param name="Finished">Every window of it has run: only then do the balls go out.</param>
public sealed record NumberGameBallsRead(short TableId, bool Finished, IReadOnlyList<int> Balls);

/// <summary>
/// One bet of the player as the bet history shows it (contract §4.3). <see cref="Returned"/> is what came BACK, stake included — the
/// client's <c>amount_win</c> — which is nothing while the window that settles it has not run, and nothing when it lost.
/// </summary>
public sealed record NumberGamePlayerBet(
    long Id,
    long SegmentId,
    short TableId,
    DateTimeOffset PlacedAt,
    NumberGameBet Bet,
    long Amount,
    int RateHundredths,
    string Note,
    NumberGameSegmentStatus SettleStatus,
    long Returned)
{
    /// <summary>Waiting for its window, or done.</summary>
    public bool Waiting => SettleStatus is not (NumberGameSegmentStatus.Settled or NumberGameSegmentStatus.Voided);

    /// <summary>
    /// 🔴 A refunded bet is told as a WIN of exactly its stake: the client has no state for a voided round, and shows a loss in red
    /// without changing the amount (contract §4.3, the lead 2026-12-27).
    /// </summary>
    public bool Won => !Waiting && Returned > 0;
}

/// <summary>
/// One bet as the chat's ticket board shows it (contract §6): who placed it, at which table, the gate as the CLIENT wrote it — part [1]
/// of the line the client sent with the bet — and the coins. A ticket tells a bet made, never what became of it.
/// </summary>
public sealed record NumberGameTicket(long BetId, string PlayerName, short TableId, string GateLabel, long Amount, DateTimeOffset PlacedAt)
{
    /// <summary>The gate's label the client wrote, read out of its own line (<c>"[0] @ 1.91;Tài;Number Wheel;Turbo Number Game"</c>).</summary>
    public static string LabelOf(string note)
    {
        ArgumentNullException.ThrowIfNull(note);
        var parts = note.Split(';');
        return parts.Length > 1 ? parts[1] : string.Empty;
    }
}

/// <summary>
/// What Number Game 609's REST reads (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §4): finished rounds of a table on a day, the balls of one
/// round, and a player's bets at a table on a day. Reads only; the money is the round store's.
/// </summary>
public sealed class NumberGameHistoryStore(NpgsqlDataSource dataSource)
{
    /// <summary>Reads of a page: a few rows by an index, bounded.</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(3);

    private const short GameId = NumberGameGame.GameId;

    /// <summary>Only a settled window's ball may go out (contract §3.4); the others are not read.</summary>
    private const string PublishedBalls =
        """
        (SELECT array_agg(d.ball ORDER BY d.segment)
           FROM game.number_game_segment AS d
          WHERE d.round_id = r.id AND d.status = 3)
        """;

    /// <summary>
    /// The table's rounds that are over, on the day of <paramref name="day"/> in <paramref name="timeZone"/>, newest first — and how many
    /// there are, for the pager (contract §4.2). A voided round is over too: it shows with the balls it managed to publish.
    /// </summary>
    public async Task<(IReadOnlyList<NumberGameFinishedRound> Rounds, long Total)> ReadFinishedAsync(
        short tableId, DateOnly day, string timeZone, int offset, int limit, CancellationToken cancellationToken)
    {
        var rounds = new List<NumberGameFinishedRound>(limit);
        long total = 0;
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.id, r.table_id, r.counter, coalesce(r.settled_at, r.voided_at), {PublishedBalls}, count(*) OVER ()
              FROM game.number_game_round AS r
             WHERE r.game_id = $1 AND r.table_id = $2
               AND r.status IN ({(short)NumberGameRoundStatus.Settled}, {(short)NumberGameRoundStatus.Voided})
               AND (coalesce(r.settled_at, r.voided_at) AT TIME ZONE $3)::date = $4
             ORDER BY r.id DESC
             OFFSET $5 LIMIT $6
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(tableId));
        command.Parameters.Add(Text(timeZone));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
        command.Parameters.Add(Integer(offset));
        command.Parameters.Add(Integer(limit));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            total = reader.GetInt64(5);
            rounds.Add(new NumberGameFinishedRound(
                reader.GetInt64(0),
                reader.GetInt16(1),
                reader.GetInt64(2),
                reader.GetFieldValue<DateTimeOffset>(3),
                Balls(reader, 4)));
        }

        return (rounds, total);
    }

    /// <summary>One round's balls, for a page watching it (contract §5.3): null when it is no round of this game.</summary>
    public async Task<NumberGameBallsRead?> ReadBallsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.table_id,
                   r.status IN ({(short)NumberGameRoundStatus.Settled}, {(short)NumberGameRoundStatus.Voided}),
                   {PublishedBalls}
              FROM game.number_game_round AS r
             WHERE r.id = $1 AND r.game_id = $2
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var finished = reader.GetBoolean(1);
        return new NumberGameBallsRead(reader.GetInt16(0), finished, finished ? Balls(reader, 2) : []);
    }

    /// <summary>
    /// The player's bets at the table on the day of <paramref name="day"/> in <paramref name="timeZone"/>, newest first, and how many
    /// there are (contract §4.3). What came back is the position's share of the bet: a window pays its players, so a bet's own return is
    /// worked out from its rate and the balls — nothing while its window has not run.
    /// </summary>
    public async Task<(IReadOnlyList<NumberGamePlayerBet> Bets, long Total)> ReadBetsAsync(
        long playerId, short tableId, DateOnly day, string timeZone, int offset, int limit, CancellationToken cancellationToken)
    {
        var bets = new List<NumberGamePlayerBet>(limit);
        long total = 0;
        await using var command = dataSource.CreateCommand(
            """
            SELECT b.id, b.settle_segment_id, r.table_id, b.placed_at, b.bet_kind, b.bet_index, b.segment, b.amount, b.rate, b.bet_desc,
                   w.status,
                   (SELECT array_agg(d.ball ORDER BY d.segment)
                      FROM game.number_game_segment AS d
                     WHERE d.round_id = b.round_id AND d.segment <= b.settle_segment AND d.ball IS NOT NULL),
                   count(*) OVER ()
              FROM game.number_game_bet AS b
              JOIN game.number_game_round AS r ON r.id = b.round_id
              JOIN game.number_game_segment AS w ON w.id = b.settle_segment_id
             WHERE b.player_id = $1 AND r.game_id = $2 AND r.table_id = $3
               AND (b.placed_at AT TIME ZONE $4)::date = $5
             ORDER BY b.id DESC
             OFFSET $6 LIMIT $7
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(tableId));
        command.Parameters.Add(Text(timeZone));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
        command.Parameters.Add(Integer(offset));
        command.Parameters.Add(Integer(limit));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            total = reader.GetInt64(12);
            var table = reader.GetInt16(2);
            var bet = new NumberGameBet((NumberGameBetKind)reader.GetInt16(4), reader.GetInt16(5));
            var segment = reader.GetInt16(6);
            var amount = reader.GetInt64(7);
            var rate = reader.GetInt16(8);
            var status = (NumberGameSegmentStatus)reader.GetInt16(10);
            bets.Add(new NumberGamePlayerBet(
                reader.GetInt64(0),
                reader.GetInt64(1),
                table,
                reader.GetFieldValue<DateTimeOffset>(3),
                bet,
                amount,
                rate,
                reader.GetString(9),
                status,
                ReturnedBy(status, table, bet, segment, amount, rate, Balls(reader, 11))));
        }

        return (bets, total);
    }

    /// <summary>
    /// What one bet came back as: its stake when its window was voided (the refund), its stake × its rate when the balls it settles on
    /// make it win, nothing otherwise. Worked out by the rules, from the rate the bet was TAKEN at.
    /// </summary>
    private static long ReturnedBy(
        NumberGameSegmentStatus status, short tableId, NumberGameBet bet, short segment, long amount, int rate, IReadOnlyList<int> balls)
    {
        if (status == NumberGameSegmentStatus.Voided)
        {
            return amount;
        }

        if (status != NumberGameSegmentStatus.Settled)
        {
            return 0;
        }

        var pool = NumberGamePool.After(NumberGameBoard.Of(NumberGameTable.ById(tableId).Variant), balls);
        return NumberGameRules.ReturnOf(new NumberGamePlacedBet(0, bet, segment, amount, rate), pool);
    }

    /// <summary>
    /// The game's newest <paramref name="count"/> bets, oldest first, each under its player's display name: the tickets a page that opens
    /// the chat is told (§6). Every bet placed, whatever became of its window.
    /// </summary>
    public async Task<IReadOnlyList<NumberGameTicket>> ReadRecentTicketsAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        await using var command = dataSource.CreateCommand(
            """
            SELECT b.id, p.display_name, r.table_id, b.bet_desc, b.amount, b.placed_at
              FROM game.number_game_bet AS b
              JOIN game.number_game_round AS r ON r.id = b.round_id
              JOIN identity.player AS p ON p.id = b.player_id
             ORDER BY b.id DESC
             LIMIT $1
            """,
            QuickStatement);
        command.Parameters.Add(Integer(count));
        var tickets = new List<NumberGameTicket>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tickets.Add(new NumberGameTicket(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetInt16(2),
                NumberGameTicket.LabelOf(reader.GetString(3)),
                reader.GetInt64(4),
                reader.GetFieldValue<DateTimeOffset>(5)));
        }

        tickets.Reverse();
        return tickets;
    }

    private static IReadOnlyList<int> Balls(NpgsqlDataReader reader, int at) =>
        reader.IsDBNull(at) ? [] : [.. reader.GetFieldValue<short[]>(at).Select(ball => (int)ball)];

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };
}

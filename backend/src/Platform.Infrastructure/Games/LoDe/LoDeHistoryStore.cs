using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.LoDe;

/// <summary>A stream's draws as its time-left shows them: its open draw, its newest drawn ones (newest first), the database's clock.</summary>
public sealed record LoDeStreamView(DateTimeOffset Now, LoDeDrawRecord? Open, IReadOnlyList<LoDeDrawRecord> Drawn);

/// <summary>A page of draws whose sheet the client has been shown, newest first, and how many there are in all.</summary>
public sealed record LoDeDrawPage(IReadOnlyList<LoDeDrawRecord> Draws, int Total);

/// <summary>One ticket of a player, with its draw and the name of its sub-mode, as the history shows it.</summary>
public sealed record LoDeTicketLine(LoDeTicketRecord Ticket, LoDeDrawRecord Draw, string CategoryName);

/// <summary>A page of a player's tickets, newest first, and how many there are in all.</summary>
public sealed record LoDeTicketPage(IReadOnlyList<LoDeTicketLine> Lines, int Total);

/// <summary>A player's net winnings over a business day's settled draws.</summary>
public sealed record LoDeWinner(long PlayerId, string DisplayName, long Net);

/// <summary>A player's net winnings over a span of days of Lô Đề's draws, and the station it made the most at.</summary>
public sealed record LoDeStationWinner(long PlayerId, string DisplayName, long Net, string Station);

/// <summary>One of the crowd's names (kind 3) a Lô Đề screen may show: its id, its name, and when it was made.</summary>
public sealed record LoDeCrowdName(long PlayerId, string DisplayName, DateTimeOffset CreatedAt);

/// <summary>
/// What Lô Đề's REST calls read (docs/HOP-DONG-LO-DE.md §2): a stream's draws for its time-left, its results, a player's
/// tickets, the sheets its statistics count, a day's winners — and the crowd's names its bot chat and virtual top show
/// (docs/THIET-KE-LO-DE.md §18). Read-only, as the runtime role, each one statement bounded by
/// <see cref="ReadStatement"/>. A sheet is only ever read here once the client has been shown it: a draw is <i>drawn</i> once
/// it is closed or settled (voided draws are no draw to show), and <i>revealed</i> once its settlement time — the end of its
/// reveal window — has come on the database's clock. The game is a parameter: the family's tables hold both games.
/// </summary>
public sealed class LoDeHistoryStore(NpgsqlDataSource dataSource)
{
    public static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    private const string Drawn = "d.status IN (2, 3)";

    /// <summary>
    /// The stream's open draw (there is one at most, V130) and its <paramref name="drawn"/> newest drawn draws, newest first —
    /// the newest of them may still be in its reveal window: it is the one the client's machine shows.
    /// </summary>
    public async Task<LoDeStreamView> ReadStreamAsync(short gameId, string stream, int drawn, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(drawn, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            SELECT {LoDeDrawStore.DrawColumns}, clock.at
              FROM clock
              LEFT JOIN ((SELECT * FROM game.lode_draw AS n
                           WHERE n.game_id = $1 AND n.stream = $2 AND n.status = 1)
                         UNION ALL
                         (SELECT * FROM game.lode_draw AS n
                           WHERE n.game_id = $1 AND n.stream = $2 AND n.status IN (2, 3)
                           ORDER BY n.id DESC
                           LIMIT $3)) AS d ON true
             ORDER BY d.id DESC
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Text(stream));
        command.Parameters.Add(Integer(drawn));

        LoDeDrawRecord? open = null;
        var drawnDraws = new List<LoDeDrawRecord>(drawn);
        DateTimeOffset? now = null;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            now = reader.GetFieldValue<DateTimeOffset>(LoDeDrawStore.DrawColumnCount);
            if (reader.IsDBNull(0))
            {
                continue;
            }

            var draw = LoDeDrawStore.ReadDraw(reader);
            if (draw.Status == LoDeDrawStatus.Open)
            {
                open = draw;
            }
            else
            {
                drawnDraws.Add(draw);
            }
        }

        return new LoDeStreamView(now ?? throw new InvalidOperationException("The clock row was not read."), open, drawnDraws);
    }

    /// <summary>A page of the stream's revealed draws, newest first, from the <paramref name="skip"/>-th on.</summary>
    public async Task<LoDeDrawPage> ReadRevealedAsync(short gameId, string stream, int skip, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        int total;
        await using (var counted = dataSource.CreateCommand(
            $"""
            SELECT count(*)::integer
              FROM game.lode_draw AS d
             WHERE d.game_id = $1 AND d.stream = $2 AND {Drawn} AND d.settles_at <= clock_timestamp()
            """,
            ReadStatement))
        {
            counted.Parameters.Add(Smallint(gameId));
            counted.Parameters.Add(Text(stream));
            total = await counted.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as int?
                ?? throw new InvalidOperationException("The draws were not counted.");
        }

        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {LoDeDrawStore.DrawColumns}
              FROM game.lode_draw AS d
             WHERE d.game_id = $1 AND d.stream = $2 AND {Drawn} AND d.settles_at <= clock_timestamp()
             ORDER BY d.id DESC
            OFFSET $3
             LIMIT $4
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Text(stream));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(count));
        return new LoDeDrawPage(await ReadDrawsAsync(command, cancellationToken).ConfigureAwait(false), total);
    }

    /// <summary>One revealed draw of the stream by its key; null when there is none (unknown, still to reveal, voided).</summary>
    public async Task<LoDeDrawRecord?> ReadRevealedAsync(short gameId, string stream, string drawKey, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {LoDeDrawStore.DrawColumns}
              FROM game.lode_draw AS d
             WHERE d.game_id = $1 AND d.stream = $2 AND d.draw_key = $3 AND {Drawn} AND d.settles_at <= clock_timestamp()
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Text(stream));
        command.Parameters.Add(Text(drawKey));
        var draws = await ReadDrawsAsync(command, cancellationToken).ConfigureAwait(false);
        return draws.Count == 0 ? null : draws[0];
    }

    /// <summary>The sheets of the stream's <paramref name="count"/> newest revealed draws, newest first: what its statistics count.</summary>
    public async Task<IReadOnlyList<LoDeDrawRecord>> ReadRevealedSheetsAsync(short gameId, string stream, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {LoDeDrawStore.DrawColumns}
              FROM game.lode_draw AS d
             WHERE d.game_id = $1 AND d.stream = $2 AND {Drawn} AND d.settles_at <= clock_timestamp()
             ORDER BY d.id DESC
             LIMIT $3
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Text(stream));
        command.Parameters.Add(Integer(count));
        return await ReadDrawsAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A page of the player's tickets of the stream, newest first, each with its draw and its sub-mode's name.</summary>
    public async Task<LoDeTicketPage> ReadPlayerTicketsAsync(
        short gameId, string stream, long playerId, int skip, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        int total;
        await using (var counted = dataSource.CreateCommand(
            """
            SELECT count(*)::integer
              FROM game.lode_ticket AS t
              JOIN game.lode_draw AS d ON d.id = t.draw_id
             WHERE t.player_id = $1 AND d.game_id = $2 AND d.stream = $3
            """,
            ReadStatement))
        {
            counted.Parameters.Add(Bigint(playerId));
            counted.Parameters.Add(Smallint(gameId));
            counted.Parameters.Add(Text(stream));
            total = await counted.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as int?
                ?? throw new InvalidOperationException("The tickets were not counted.");
        }

        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {LoDeDrawStore.TicketColumns}, {LoDeDrawStore.DrawColumns}, coalesce(c.name, '')
              FROM game.lode_ticket AS t
              JOIN game.lode_draw AS d ON d.id = t.draw_id
              LEFT JOIN game.lode_category AS c ON c.game_id = d.game_id AND c.region = d.region AND c.id = t.category_id
             WHERE t.player_id = $1 AND d.game_id = $2 AND d.stream = $3
             ORDER BY t.id DESC
            OFFSET $4
             LIMIT $5
            """,
            ReadStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Text(stream));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(count));
        var lines = new List<LoDeTicketLine>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var drawAt = LoDeDrawStore.TicketColumnCount;
            lines.Add(new LoDeTicketLine(
                LoDeDrawStore.ReadTicket(reader),
                LoDeDrawStore.ReadDraw(reader, drawAt),
                reader.GetString(drawAt + LoDeDrawStore.DrawColumnCount)));
        }

        return new LoDeTicketPage(lines, total);
    }

    /// <summary>
    /// The players whose settled tickets of the game's <paramref name="day"/> (the draws' business day) won them more than
    /// they cost, best first, at most <paramref name="count"/>. Test accounts and the crowd's names are left out, as every
    /// game's top leaves them out (SicboHistoryStore.ReadTopWinnersAsync).
    /// </summary>
    public async Task<IReadOnlyList<LoDeWinner>> ReadWinnersAsync(short gameId, DateOnly day, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            """
            SELECT w.player_id, pl.display_name, w.net
              FROM (SELECT t.player_id, sum(t.returned - t.cost)::bigint AS net
                      FROM game.lode_draw AS d
                      JOIN game.lode_ticket AS t ON t.draw_id = d.id
                     WHERE d.game_id = $1 AND d.business_day = $2 AND d.status = 3
                       AND NOT EXISTS (SELECT FROM identity.player AS p
                                        WHERE p.id = t.player_id AND (p.is_test_account OR p.kind = 3 OR p.status = 3))
                     GROUP BY t.player_id
                    HAVING sum(t.returned - t.cost) > 0) AS w
              JOIN identity.player AS pl ON pl.id = w.player_id
             ORDER BY w.net DESC, w.player_id
             LIMIT $3
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
        command.Parameters.Add(Integer(count));
        var winners = new List<LoDeWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new LoDeWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    /// <summary>
    /// The players whose settled tickets of the game's draws of the days <paramref name="from"/> to <paramref name="to"/> won
    /// them more than they cost, best first, at most <paramref name="count"/> — each with the station it made the most at (Lô
    /// Đề's ranking names one, HOP-DONG-LO-DE.md §3.8). Test accounts and the crowd's names are left out, as every top leaves them.
    /// </summary>
    public async Task<IReadOnlyList<LoDeStationWinner>> ReadWinnersAsync(
        short gameId, DateOnly from, DateOnly to, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            """
            WITH made AS (
                SELECT t.player_id, d.stream, sum(t.returned - t.cost)::bigint AS net
                  FROM game.lode_draw AS d
                  JOIN game.lode_ticket AS t ON t.draw_id = d.id
                 WHERE d.game_id = $1 AND d.business_day BETWEEN $2 AND $3 AND d.status = 3
                   AND NOT EXISTS (SELECT FROM identity.player AS p
                                    WHERE p.id = t.player_id AND (p.is_test_account OR p.kind = 3 OR p.status = 3))
                 GROUP BY t.player_id, d.stream),
            players AS (
                SELECT player_id, sum(net)::bigint AS net,
                       (array_agg(stream ORDER BY net DESC, stream))[1] AS best
                  FROM made
                 GROUP BY player_id
                HAVING sum(net) > 0)
            SELECT w.player_id, pl.display_name, w.net, w.best
              FROM players AS w
              JOIN identity.player AS pl ON pl.id = w.player_id
             ORDER BY w.net DESC, w.player_id
             LIMIT $4
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = from });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = to });
        command.Parameters.Add(Integer(count));
        var winners = new List<LoDeStationWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new LoDeStationWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), reader.GetString(3)));
        }

        return winners;
    }

    /// <summary>A page of the player's tickets of the game's draws of the days <paramref name="from"/> to <paramref name="to"/>, newest first.</summary>
    public async Task<LoDeTicketPage> ReadPlayerTicketsAsync(
        short gameId, long playerId, DateOnly from, DateOnly to, int skip, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        int total;
        await using (var counted = dataSource.CreateCommand(
            """
            SELECT count(*)::integer
              FROM game.lode_ticket AS t
              JOIN game.lode_draw AS d ON d.id = t.draw_id
             WHERE t.player_id = $1 AND d.game_id = $2 AND d.business_day BETWEEN $3 AND $4
            """,
            ReadStatement))
        {
            counted.Parameters.Add(Bigint(playerId));
            counted.Parameters.Add(Smallint(gameId));
            counted.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = from });
            counted.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = to });
            total = await counted.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as int?
                ?? throw new InvalidOperationException("The tickets were not counted.");
        }

        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {LoDeDrawStore.TicketColumns}, {LoDeDrawStore.DrawColumns}, coalesce(c.name, '')
              FROM game.lode_ticket AS t
              JOIN game.lode_draw AS d ON d.id = t.draw_id
              LEFT JOIN game.lode_category AS c ON c.game_id = d.game_id AND c.region = d.region AND c.id = t.category_id
             WHERE t.player_id = $1 AND d.game_id = $2 AND d.business_day BETWEEN $3 AND $4
             ORDER BY t.id DESC
            OFFSET $5
             LIMIT $6
            """,
            ReadStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = from });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = to });
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(count));
        var lines = new List<LoDeTicketLine>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var drawAt = LoDeDrawStore.TicketColumnCount;
            lines.Add(new LoDeTicketLine(
                LoDeDrawStore.ReadTicket(reader),
                LoDeDrawStore.ReadDraw(reader, drawAt),
                reader.GetString(drawAt + LoDeDrawStore.DrawColumnCount)));
        }

        return new LoDeTicketPage(lines, total);
    }

    /// <summary>
    /// The crowd's names (kind 3) the chat and the virtual top may show, by id: no test account, no game's crowd pool — as
    /// Sicbo's and Baccarat's read them. Names only, with when each was made (what CrowdNames splits them by).
    /// </summary>
    public async Task<IReadOnlyList<LoDeCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken)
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
        var names = new List<LoDeCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new LoDeCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }

    private static async Task<IReadOnlyList<LoDeDrawRecord>> ReadDrawsAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var draws = new List<LoDeDrawRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            draws.Add(LoDeDrawStore.ReadDraw(reader));
        }

        return draws;
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };
}

using System.Data;
using Games.LoDe;
using Games.LoDe.Md5;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.LoDe.Md5;

/// <summary>A Siêu Tốc MD5 draw with its commitment: <see cref="CommitKey"/> and <see cref="Md5"/> from its opening on (V680).</summary>
public sealed record LoDeMd5Draw(LoDeDrawRecord Draw, string? CommitKey, string? Md5)
{
    /// <summary>The string the md5 is of (<see cref="LoDeMd5Commitment.Origin"/>); null before the draw has its sheet.</summary>
    public string? Origin => Draw.Sheet is { } sheet && CommitKey is { } key ? LoDeMd5Commitment.Origin(Draw.DrawKey, sheet, key) : null;
}

/// <summary>What a socket is told of one stream: its open draw (with its md5) and its newest settled draws, newest first.</summary>
public sealed record LoDeMd5StreamView(string Stream, LoDeMd5Draw? Open, IReadOnlyList<LoDeMd5Draw> Settled);

/// <summary>Every stream's view and the database's clock, as one statement read them.</summary>
public sealed record LoDeMd5Board(DateTimeOffset Now, IReadOnlyList<LoDeMd5StreamView> Streams);

/// <summary>A set result of a Siêu Tốc MD5 stream, pending for its next opening (game.lode_md5_result_set, V680).</summary>
public sealed record LoDeMd5SetResult(long Id, string Special, IReadOnlyList<string>? Numbers);

/// <summary>
/// Siêu Tốc MD5's own statements on the family's tables (docs/cong/go88/HOP-DONG-LO-DE.md §5–§8; V680): its draws are the family's rows
/// (<see cref="LoDeDrawStore"/> closes, settles and voids them, and sells their tickets), but they are scheduled ahead for the tickets of
/// Nuôi số, and opened WITH their sheet and its commitment. What the client is shown is read here too, under one rule ("không lộ", §7):
/// no sheet, origin or key of a draw before it is SETTLED — the frame 201 follows the settlement's COMMIT, and every read that tells a
/// sheet tells only a settled draw's. The game is a parameter, as the family's: the game host passes 2303.
/// </summary>
public sealed partial class LoDeMd5Store(NpgsqlDataSource dataSource, ILogger<LoDeMd5Store>? logger = null)
{
    /// <summary>A read the sockets and the REST make, bounded as the family's history reads are.</summary>
    public static readonly TimeSpan ReadStatement = LoDeHistoryStore.ReadStatement;

    // The opening's reading of the admin's set result: undone alone when it fails (as the family's close's levers).
    private const string SetSavepoint = "set_result";

    private const string Columns = $"{LoDeDrawStore.DrawColumns}, d.commit_key, d.md5";

    private const int ColumnCount = LoDeDrawStore.DrawColumnCount + 2;

    // ---------------------------------------------------------------------------------------------------------------------
    // Draws ahead and openings
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The draw <paramref name="plan"/> lays out, made SCHEDULED (status 0, nothing drawn) when there is none, for a ticket bought ahead
    /// of it — or the row already there, whatever its status (a sale into it decides whether it still takes tickets). Null when it is
    /// none and cannot be made: the game is closed by its switch, or the draw's close has already come on the database's clock. No lease:
    /// a schedule moves no money and decides nothing; the draw's opening is the driver's.
    /// </summary>
    public async Task<LoDeDrawRecord?> ScheduleAsync(short gameId, LoDeDrawPlan plan, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        await using (var insert = dataSource.CreateCommand(
            $"""
            INSERT INTO game.lode_draw (game_id, stream, draw_key, business_day, region, opens_at, closes_at, settles_at, status)
            SELECT $1, $2, $3, $4, $5, $6, $7, $8, {(short)LoDeDrawStatus.Scheduled}
             WHERE {GameSwitchStore.IsOpen("$1")} AND $7 > clock_timestamp()
            ON CONFLICT DO NOTHING
            RETURNING {LoDeDrawStore.DrawColumns.Replace("d.", string.Empty, StringComparison.Ordinal)}
            """,
            LoDeDrawStore.QuickStatement))
        {
            AddPlan(insert, gameId, plan);
            if (await ReadOneAsync(insert, cancellationToken).ConfigureAwait(false) is { } made)
            {
                return made;
            }
        }

        // A statement of its own: its snapshot sees a row another request committed while the insert above stood aside for it.
        await using var read = dataSource.CreateCommand(
            $"SELECT {LoDeDrawStore.DrawColumns} FROM game.lode_draw AS d WHERE d.game_id = $1 AND d.stream = $2 AND d.draw_key = $3",
            LoDeDrawStore.QuickStatement);
        read.Parameters.Add(Smallint(gameId));
        read.Parameters.Add(Text(plan.Stream));
        read.Parameters.Add(Text(plan.DrawKey));
        return await ReadOneAsync(read, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens the draw <paramref name="plan"/> lays out WITH its sheet and its commitment, in ONE transaction: the stream's pending set
    /// result (<paramref name="leversOn"/>: the lab gate, as every game's) or <paramref name="random"/> decides the sheet, a key of
    /// <see cref="LoDeMd5Commitment.KeyLength"/> characters is drawn from <paramref name="random"/>, and the md5 of the string is written
    /// with them — the database holds it to them (V680). A draw scheduled already (tickets bought ahead) is opened 0 → 1, locked FOR
    /// UPDATE first: a sale in flight into it is waited for. Null when it cannot open: the lease is not held, the switch is closed, its
    /// time to take tickets has not begun or has passed on the database's clock, the stream has an open draw, or the draw is there and
    /// no longer scheduled. The set result laid is marked applied, with the draw's key, in the same transaction.
    /// The statement that opens asks the lease and the close AGAIN, on the clock of its own moment: the first look is taken before the
    /// wait for the draw's row, and a lease lost or a close passed during that wait would open a draw another host may be voiding.
    /// </summary>
    public async Task<LoDeMd5Draw?> OpenAsync(LoDeLease lease, LoDeDrawPlan plan, IRandomSource random, bool leversOn, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(random);
        if (plan.Region != Region.North)
        {
            throw new ArgumentException("A Siêu Tốc MD5 draw is drawn on the North's sheet.", nameof(plan));
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        await using (var may = new NpgsqlCommand(
            $"""
            SELECT {LoDeDrawStore.HeldBy(null, "$1", "$2", "$3")}
               AND {GameSwitchStore.IsOpen("$3")}
               AND $5 <= clock_timestamp() AND $6 > clock_timestamp()
               AND NOT EXISTS (SELECT 1 FROM game.lode_draw AS o WHERE o.game_id = $3 AND o.stream = $4 AND o.status = {(short)LoDeDrawStatus.Open})
            """,
            connection,
            transaction))
        {
            LoDeDrawStore.AddLease(may, lease);
            may.Parameters.Add(Text(plan.Stream));
            may.Parameters.Add(Timestamp(plan.OpensAt));
            may.Parameters.Add(Timestamp(plan.ClosesAt));
            if (await may.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                return null;
            }
        }

        LoDeDrawRecord? scheduled;
        await using (var held = new NpgsqlCommand(
            $"SELECT {LoDeDrawStore.DrawColumns} FROM game.lode_draw AS d WHERE d.game_id = $1 AND d.stream = $2 AND d.draw_key = $3 FOR UPDATE",
            connection,
            transaction))
        {
            held.Parameters.Add(Smallint(lease.GameId));
            held.Parameters.Add(Text(plan.Stream));
            held.Parameters.Add(Text(plan.DrawKey));
            scheduled = await ReadOneAsync(held, cancellationToken).ConfigureAwait(false);
        }

        if (scheduled is { Status: not LoDeDrawStatus.Scheduled })
        {
            return null;
        }

        var set = leversOn ? await ReadSetAsync(connection, transaction, lease.GameId, plan, cancellationToken).ConfigureAwait(false) : null;
        var (sheet, from) = SheetOf(set, random);
        var key = LoDeMd5Commitment.DrawKey(random);
        var md5 = LoDeMd5Commitment.Md5Of(LoDeMd5Commitment.Origin(plan.DrawKey, sheet, key));

        LoDeMd5Draw? opened;
        await using (var open = new NpgsqlCommand(
            scheduled is { } due
                ? $"""
                  UPDATE game.lode_draw AS d
                     SET status = {(short)LoDeDrawStatus.Open}, sheet = $2, sheet_from = $3, drawn_at = clock_timestamp(), commit_key = $4, md5 = $5
                   WHERE d.id = $1 AND d.status = {(short)LoDeDrawStatus.Scheduled}
                     AND d.opens_at <= clock_timestamp() AND d.closes_at > clock_timestamp()
                     AND {LoDeDrawStore.HeldBy("d", "$6", "$7", "$8")}
                  RETURNING {Columns}
                  """
                : $"""
                  INSERT INTO game.lode_draw AS d (game_id, stream, draw_key, business_day, region, opens_at, closes_at, settles_at,
                                                   status, sheet, sheet_from, drawn_at, commit_key, md5)
                  SELECT $1, $2, $3, $4, $5, $6, $7, $8, {(short)LoDeDrawStatus.Open}, $9, $10, clock_timestamp(), $11, $12
                   WHERE $6 <= clock_timestamp() AND $7 > clock_timestamp()
                     AND {LoDeDrawStore.HeldBy(null, "$13", "$14", "$15")}
                  ON CONFLICT DO NOTHING
                  RETURNING {Columns}
                  """,
            connection,
            transaction))
        {
            if (scheduled is { } row)
            {
                open.Parameters.Add(Bigint(row.Id));
            }
            else
            {
                AddPlan(open, lease.GameId, plan);
            }

            open.Parameters.Add(Texts(sheet.Numbers));
            open.Parameters.Add(Smallint((short)from));
            open.Parameters.Add(Text(key));
            open.Parameters.Add(Text(md5));
            LoDeDrawStore.AddLease(open, lease);
            await using var reader = await open.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            opened = await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadMd5(reader) : null;
        }

        if (opened is null)
        {
            // Inserted meanwhile — scheduled by a sale ahead, or opened by a driver that had the lease — or, while this waited, the lease
            // was lost or the close passed: nothing is opened, and the next turn (this host's or the lease's holder's) finds it.
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return null;
        }

        if (set is not null)
        {
            await EndSetAsync(connection, transaction, set, from == LoDeSheetSource.Set ? opened.Draw.DrawKey : null, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return opened;
    }

    /// <summary>
    /// The database's clock: the one every draw opens, closes and takes tickets by, and the drivers step by — so a count of draws from
    /// "now" (Nuôi số's j-th draw ahead) lands where they do, whatever the host's own clock says.
    /// </summary>
    public async Task<DateTimeOffset> ReadClockAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT clock_timestamp()");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? reader.GetFieldValue<DateTimeOffset>(0)
            : throw new InvalidOperationException("The database's clock was not read.");
    }

    /// <summary>
    /// <see cref="ReadLiveDrawsAsync"/>'s statement, each turn of a driver: $1 the game. Read through ix_lode_draw_live_md5 (V680), as the
    /// plan test holds it (LoDeMd5PlanTests).
    /// </summary>
    internal static readonly string LiveDrawsSql = $"""
        WITH clock AS (SELECT clock_timestamp() AS at)
        SELECT {LoDeDrawStore.DrawColumns}, clock.at
          FROM clock
          LEFT JOIN game.lode_draw AS d
            ON d.game_id = $1
           AND (d.status IN ({(short)LoDeDrawStatus.Open}, {(short)LoDeDrawStatus.Closed})
                OR (d.status = {(short)LoDeDrawStatus.Scheduled} AND d.opens_at <= clock.at))
         ORDER BY d.id
        """;

    /// <summary>
    /// The game's draws still to end that a driver steps — open, closed, and scheduled ones whose time to open has come (the scheduled
    /// draws further ahead wait) — oldest first, and the database's clock as the same statement read it.
    /// </summary>
    public async Task<LoDeLiveDraws> ReadLiveDrawsAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(LiveDrawsSql, LoDeDrawStore.QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        var draws = new List<LoDeDrawRecord>();
        DateTimeOffset? now = null;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            now = reader.GetFieldValue<DateTimeOffset>(LoDeDrawStore.DrawColumnCount);
            if (!reader.IsDBNull(0))
            {
                draws.Add(LoDeDrawStore.ReadDraw(reader));
            }
        }

        return new LoDeLiveDraws(now ?? throw new InvalidOperationException("The clock row was not read."), draws);
    }

    /// <summary>The stream's open draw — the one a ticket is sold into now; null between two draws, or while the game is paused.</summary>
    public async Task<LoDeDrawRecord?> ReadOpenAsync(short gameId, string stream, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT {LoDeDrawStore.DrawColumns} FROM game.lode_draw AS d WHERE d.game_id = $1 AND d.stream = $2 AND d.status = {(short)LoDeDrawStatus.Open}",
            LoDeDrawStore.QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Text(stream));
        return await ReadOneAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The stream's pending set result, locked for this opening; null when none — or when it could not be read (said, and drawn).</summary>
    private async Task<LoDeMd5SetResult?> ReadSetAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, LoDeDrawPlan plan, CancellationToken cancellationToken)
    {
        await transaction.SaveAsync(SetSavepoint, cancellationToken).ConfigureAwait(false);
        try
        {
            await using var read = new NpgsqlCommand(
                """
                SELECT s.id, s.special, s.numbers FROM game.lode_md5_result_set AS s
                 WHERE s.game_id = $1 AND s.stream = $2 AND s.status = 1
                   FOR UPDATE SKIP LOCKED
                """,
                connection,
                transaction);
            read.Parameters.Add(Smallint(gameId));
            read.Parameters.Add(Text(plan.Stream));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                ? new LoDeMd5SetResult(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? null : reader.GetFieldValue<string[]>(2))
                : null;
        }
        catch (PostgresException error)
        {
            // A set that cannot be read forces nothing: the draw is drawn, the set stays pending for the next opening. Said as an error:
            // one that lasts (a grant lost) silences every set of the game.
            await transaction.RollbackAsync(SetSavepoint, cancellationToken).ConfigureAwait(false);
            if (logger is not null)
            {
                Log.SetUnread(logger, error, plan.DrawKey, plan.Stream, error.SqlState);
            }

            return null;
        }
    }

    /// <summary>The sheet of an opening: the set one when it reads as the North's, else drawn by the cryptographic generator.</summary>
    private static (PrizeSheet Sheet, LoDeSheetSource From) SheetOf(LoDeMd5SetResult? set, IRandomSource random)
    {
        if (set is not null)
        {
            try
            {
                return (set.Numbers is { } numbers ? new PrizeSheet(SheetLayout.North, numbers) : AutoLose.WithSpecial(SheetLayout.North, set.Special, random),
                    LoDeSheetSource.Set);
            }
            catch (ArgumentException)
            {
                // Never laid: the opening cancels it (EndSetAsync) and the draw is drawn.
            }
        }

        return (PrizeSheet.Draw(SheetLayout.North, random), LoDeSheetSource.Drawn);
    }

    /// <summary>The opening's set result after it: applied to <paramref name="drawKey"/> when its sheet was laid, else cancelled.</summary>
    private static async Task EndSetAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, LoDeMd5SetResult set, string? drawKey, CancellationToken cancellationToken)
    {
        await using var end = new NpgsqlCommand(
            drawKey is not null
                ? "UPDATE game.lode_md5_result_set SET status = 2, applied_at = clock_timestamp(), draw_key = $2 WHERE id = $1 AND status = 1"
                : "UPDATE game.lode_md5_result_set SET status = 3, reason = 'Bảng giải của lệnh không đọc được — lệnh bị huỷ, kỳ quay bằng máy.' WHERE id = $1 AND status = 1",
            connection,
            transaction);
        end.Parameters.Add(Bigint(set.Id));
        if (drawKey is not null)
        {
            end.Parameters.Add(Text(drawKey));
        }

        if (await end.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Lô Đề MD5 set result {set.Id} was locked pending and did not end.");
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // What the client is shown: a sheet only of a SETTLED draw
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Every stream's open draw (its md5, never its sheet) and its <paramref name="settled"/> newest settled draws, newest first, with
    /// the database's clock: what the socket's frames 100, 200 and 201 are made of. A stream with neither is in it, empty.
    /// </summary>
    public async Task<LoDeMd5Board> ReadBoardAsync(short gameId, IReadOnlyList<string> streams, int settled, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(streams);
        ArgumentOutOfRangeException.ThrowIfLessThan(settled, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            SELECT s.stream, {Columns}, clock.at
              FROM clock
             CROSS JOIN unnest($2::text[]) AS s (stream)
              LEFT JOIN LATERAL ((SELECT * FROM game.lode_draw AS n
                                   WHERE n.game_id = $1 AND n.stream = s.stream AND n.status = {(short)LoDeDrawStatus.Open})
                                 UNION ALL
                                 (SELECT * FROM game.lode_draw AS n
                                   WHERE n.game_id = $1 AND n.stream = s.stream AND n.status = {(short)LoDeDrawStatus.Settled}
                                   ORDER BY n.id DESC
                                   LIMIT $3)) AS d ON true
             ORDER BY s.stream, d.id DESC
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Texts(streams));
        command.Parameters.Add(Integer(settled));
        var open = new Dictionary<string, LoDeMd5Draw>(StringComparer.Ordinal);
        var shown = streams.ToDictionary(stream => stream, _ => new List<LoDeMd5Draw>(), StringComparer.Ordinal);
        DateTimeOffset? now = null;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                now = reader.GetFieldValue<DateTimeOffset>(1 + ColumnCount);
                if (reader.IsDBNull(1))
                {
                    continue;
                }

                var draw = ReadMd5(reader, 1);
                if (draw.Draw.Status == LoDeDrawStatus.Open)
                {
                    open[draw.Draw.Stream] = Unrevealed(draw);
                }
                else
                {
                    shown[draw.Draw.Stream].Add(draw);
                }
            }
        }

        return new LoDeMd5Board(
            now ?? throw new InvalidOperationException("The clock row was not read."),
            [.. streams.Select(stream => new LoDeMd5StreamView(stream, open.GetValueOrDefault(stream), shown[stream]))]);
    }

    /// <summary>
    /// The stream's settled draws of the business days <paramref name="from"/> to <paramref name="to"/>, newest first, at most
    /// <paramref name="count"/>: the results popup's page (HOP-DONG-LO-DE.md §5.6).
    /// </summary>
    public async Task<IReadOnlyList<LoDeMd5Draw>> ReadSettledAsync(
        short gameId, string stream, DateOnly from, DateOnly to, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {Columns}
              FROM game.lode_draw AS d
             WHERE d.game_id = $1 AND d.stream = $2 AND d.status = {(short)LoDeDrawStatus.Settled} AND d.business_day BETWEEN $3 AND $4
             ORDER BY d.id DESC
             LIMIT $5
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Text(stream));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = from });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = to });
        command.Parameters.Add(Integer(count));
        return await ReadManyAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>One settled draw of the stream by its key; null when there is none (unknown, open, scheduled, voided, not settled yet).</summary>
    public async Task<LoDeMd5Draw?> ReadSettledAsync(short gameId, string stream, string drawKey, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {Columns}
              FROM game.lode_draw AS d
             WHERE d.game_id = $1 AND d.stream = $2 AND d.draw_key = $3 AND d.status = {(short)LoDeDrawStatus.Settled}
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Text(stream));
        command.Parameters.Add(Text(drawKey));
        var draws = await ReadManyAsync(command, cancellationToken).ConfigureAwait(false);
        return draws.Count == 0 ? null : draws[0];
    }

    /// <summary>The sheets of the stream's <paramref name="count"/> newest settled draws, newest first: what its statistics count.</summary>
    public async Task<IReadOnlyList<PrizeSheet>> ReadSettledSheetsAsync(short gameId, string stream, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {Columns}
              FROM game.lode_draw AS d
             WHERE d.game_id = $1 AND d.stream = $2 AND d.status = {(short)LoDeDrawStatus.Settled}
             ORDER BY d.id DESC
             LIMIT $3
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Text(stream));
        command.Parameters.Add(Integer(count));
        var draws = await ReadManyAsync(command, cancellationToken).ConfigureAwait(false);
        return [.. draws.Select(draw => draw.Draw.Sheet ?? throw new InvalidOperationException($"Lô Đề draw {draw.Draw.Id} is settled without a sheet."))];
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Rows and parameters
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>An open draw as the client may know it: its md5 and schedule, never its sheet or key.</summary>
    private static LoDeMd5Draw Unrevealed(LoDeMd5Draw draw) =>
        new(draw.Draw with { Sheet = null, SheetFrom = null, DrawnAt = null }, null, draw.Md5);

    private static LoDeMd5Draw ReadMd5(NpgsqlDataReader reader, int at = 0) => new(
        LoDeDrawStore.ReadDraw(reader, at),
        reader.IsDBNull(at + LoDeDrawStore.DrawColumnCount) ? null : reader.GetString(at + LoDeDrawStore.DrawColumnCount),
        reader.IsDBNull(at + LoDeDrawStore.DrawColumnCount + 1) ? null : reader.GetString(at + LoDeDrawStore.DrawColumnCount + 1));

    private static async Task<LoDeDrawRecord?> ReadOneAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? LoDeDrawStore.ReadDraw(reader) : null;
    }

    private static async Task<IReadOnlyList<LoDeMd5Draw>> ReadManyAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var draws = new List<LoDeMd5Draw>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            draws.Add(ReadMd5(reader));
        }

        return draws;
    }

    /// <summary>$1 game, $2 stream, $3 key, $4 business day, $5 region, $6 opens, $7 closes, $8 settles.</summary>
    private static void AddPlan(NpgsqlCommand command, short gameId, LoDeDrawPlan plan)
    {
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Text(plan.Stream));
        command.Parameters.Add(Text(plan.DrawKey));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = plan.BusinessDay });
        command.Parameters.Add(Smallint((short)plan.Region));
        command.Parameters.Add(Timestamp(plan.OpensAt));
        command.Parameters.Add(Timestamp(plan.ClosesAt));
        command.Parameters.Add(Timestamp(plan.SettlesAt));
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter Texts(IEnumerable<string> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = values.ToArray() };

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề MD5 draw {DrawKey} (stream {Stream}): its set result could not be read ({SqlState}); drawn by the generator — a set result waits for the stream's next opening")]
        public static partial void SetUnread(ILogger logger, Exception exception, string drawKey, string stream, string sqlState);
    }
}

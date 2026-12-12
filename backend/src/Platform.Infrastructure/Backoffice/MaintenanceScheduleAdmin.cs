using System.Data;
using System.Net;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Maintenance;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// Where a window stands, by the database's clock (<see cref="MaintenanceScheduleAdmin.StateOf"/>): <c>scheduled</c> · <c>running</c> ·
/// <c>ending</c> (over or cancelled while it ran: the worker ends it at its next pass) · <c>ended</c> · <c>missed</c> (its time went by while no
/// worker ran: it never began) · <c>cancelled</c> (before it began).
/// </summary>
public enum MaintenanceWindowState
{
    Scheduled,
    Running,
    Ending,
    Ended,
    Missed,
    Cancelled,
}

/// <summary>
/// A window as the page reads it (game.maintenance_window, V561): its target (the game, or none for the whole site, and its name), times,
/// note, who scheduled and cancelled it, the worker's progress (began, whether its close changed the switch, ended) and its state.
/// </summary>
public sealed record MaintenanceWindowLine(
    long Id,
    short? GameId,
    string Target,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    string? Note,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CancelledAt,
    string? CancelledBy,
    DateTimeOffset? BeganAt,
    bool? ClosedSwitch,
    DateTimeOffset? EndedAt,
    string State);

/// <summary>A person let in while the site's window runs (game.maintenance_pass): who, whether a test account, who added them, when, why.</summary>
public sealed record MaintenancePassLine(long PlayerId, string Username, string DisplayName, bool TestAccount, string AddedBy, DateTimeOffset AddedAt, string? Note);

/// <summary>A person NOT on the list — told on the page so it is plain who a window of the site keeps out (the test accounts among them).</summary>
public sealed record MaintenancePersonLine(long PlayerId, string Username, string DisplayName, bool TestAccount);

/// <summary>A game a window can close: its id, its name as players read it (<see cref="MaintenanceWords.NameOf"/>), whether it is open now.</summary>
public sealed record MaintenanceGameLine(short GameId, string Name, bool Open);

/// <summary>The numbers the page words its form with — the server's own.</summary>
public sealed record MaintenanceLimits(double MostDays, double NoticeLeadHours, double PeriodSeconds, int MostNote);

/// <summary>
/// Hệ thống › Lịch bảo trì as the page reads it (docs/THIET-KE-VONG-DOI-DU-LIEU.md §23): the database's clock, the windows not over and those
/// over within <see cref="MaintenanceScheduleAdmin.Kept"/>, the pass list, the persons not on it (the first <see cref="MaintenanceScheduleAdmin.OthersShown"/>
/// and how many in all), and the games a window can close.
/// </summary>
public sealed record MaintenanceScheduleView(
    DateTimeOffset Now,
    IReadOnlyList<MaintenanceWindowLine> Windows,
    IReadOnlyList<MaintenancePassLine> Passes,
    IReadOnlyList<MaintenancePersonLine> Others,
    long OthersCount,
    IReadOnlyList<MaintenanceGameLine> Games,
    MaintenanceLimits Limits);

/// <summary>What became of a window the page sent.</summary>
public enum MaintenanceCreateOutcome
{
    /// <summary>Written and audited.</summary>
    Created,

    /// <summary>Sent again under its request id: the first answer, not audited twice.</summary>
    Replayed,

    /// <summary>Another window was sent under this request id (MNT01): nothing written.</summary>
    Conflict,

    /// <summary>It starts now or earlier (MNT02): nothing written.</summary>
    StartsPast,

    /// <summary>It ends before it starts, or lasts longer than seven days (MNT03): nothing written.</summary>
    BadPeriod,

    /// <summary>The game has no switch (MNT04): nothing written.</summary>
    NoGame,

    /// <summary>A note longer than <see cref="MaintenanceScheduleAdmin.MostNote"/>: nothing written.</summary>
    BadNote,

    /// <summary>It overlaps a window of the same target in force (23P01): nothing written; <see cref="MaintenanceCreateResult.Overlapping"/> names it.</summary>
    Overlaps,
}

public sealed record MaintenanceCreateResult(MaintenanceCreateOutcome Outcome, MaintenanceWindowLine? Window, long? Overlapping = null);

/// <summary>What became of a cancel.</summary>
public enum MaintenanceCancelOutcome
{
    /// <summary>Cancelled and audited: before its start it never runs; while it runs the worker ends it at its next pass.</summary>
    Cancelled,
    AlreadyCancelled,
    AlreadyOver,
    NotFound,
}

/// <summary>What became of a change of the pass list.</summary>
public enum MaintenancePassOutcome
{
    /// <summary>Added, or taken off, and audited.</summary>
    Done,

    /// <summary>Nothing to do: on the list already, or not on it.</summary>
    Unchanged,

    /// <summary>No person by that name (a bot or a crowd name is none) (MNT06).</summary>
    NotFound,

    /// <summary>An empty name, or a note longer than <see cref="MaintenanceScheduleAdmin.MostNote"/>.</summary>
    BadRequest,
}

public sealed record MaintenancePassResult(MaintenancePassOutcome Outcome, long? PlayerId);

/// <summary>
/// The admin's page "Lịch bảo trì" (V561, docs/THIET-KE-VONG-DOI-DU-LIEU.md §23): read as backoffice_app in one snapshot; written through the
/// functions of maintenance_admin (game.admin_create_maintenance_window, admin_cancel_maintenance_window, admin_add_maintenance_pass,
/// admin_remove_maintenance_pass) and audited in the same transaction, with the admin the session says. A window's request id is its
/// idempotency key: sent again, the first answer; another window under it, refused loudly.
/// </summary>
public sealed class MaintenanceScheduleAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>The longest note (V561's CHECKs).</summary>
    public const int MostNote = 200;

    /// <summary>The persons not on the list the page names; the count says how many in all.</summary>
    public const int OthersShown = 50;

    /// <summary>The windows over the page still shows: a month back.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromDays(30);

    /// <summary>The windows the page shows at the most.</summary>
    public const int WindowsShown = 200;

    private const string WindowColumns = """
        w.id, w.game_id, w.starts_at, w.ends_at, w.note, w.created_by_name, w.created_at, w.cancelled_at, w.cancelled_by_name,
        w.began_at, w.closed_switch, w.ended_at, clock_timestamp()
        """;

    /// <summary>Where a window stands at <paramref name="now"/>, from its row.</summary>
    public static MaintenanceWindowState StateOf(
        DateTimeOffset now, DateTimeOffset startsAt, DateTimeOffset endsAt, DateTimeOffset? cancelledAt, DateTimeOffset? beganAt, DateTimeOffset? endedAt)
    {
        if (endedAt is not null)
        {
            return beganAt is not null ? MaintenanceWindowState.Ended : cancelledAt is null ? MaintenanceWindowState.Missed : MaintenanceWindowState.Cancelled;
        }

        if (cancelledAt is not null)
        {
            return beganAt is null ? MaintenanceWindowState.Cancelled : MaintenanceWindowState.Ending;
        }

        if (now < startsAt)
        {
            return MaintenanceWindowState.Scheduled;
        }

        if (now < endsAt)
        {
            return MaintenanceWindowState.Running;
        }

        return beganAt is null ? MaintenanceWindowState.Missed : MaintenanceWindowState.Ending;
    }

    /// <summary>The state as the page reads it: <c>scheduled</c>, <c>running</c>, <c>ending</c>, <c>ended</c>, <c>missed</c>, <c>cancelled</c>.</summary>
    public static string NameOf(MaintenanceWindowState state) => state switch
    {
        MaintenanceWindowState.Scheduled => "scheduled",
        MaintenanceWindowState.Running => "running",
        MaintenanceWindowState.Ending => "ending",
        MaintenanceWindowState.Ended => "ended",
        MaintenanceWindowState.Missed => "missed",
        MaintenanceWindowState.Cancelled => "cancelled",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };

    public async Task<MaintenanceScheduleView> ReadAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);

        DateTimeOffset now;
        await using (var clock = new NpgsqlCommand("SELECT clock_timestamp()", connection, transaction))
        await using (var reader = await clock.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            now = reader.GetFieldValue<DateTimeOffset>(0);
        }

        var windows = await ReadAsync(
            connection, transaction,
            $"""
            SELECT {WindowColumns}
              FROM game.maintenance_window AS w
             -- When it was over: ended by the worker; or cancelled before it began; or not yet (its end, in the future or just gone by).
             WHERE coalesce(w.ended_at, CASE WHEN w.cancelled_at IS NOT NULL AND w.began_at IS NULL THEN w.cancelled_at END, w.ends_at)
                   >= clock_timestamp() - $1
             ORDER BY w.starts_at DESC, w.id DESC
             LIMIT $2
            """,
            command =>
            {
                command.Parameters.Add(new NpgsqlParameter<TimeSpan> { TypedValue = Kept });
                command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = WindowsShown });
            },
            reader => WindowOf(reader, now),
            cancellationToken).ConfigureAwait(false);

        var passes = await ReadAsync(
            connection, transaction,
            """
            SELECT mp.player_id, p.username, p.display_name, p.is_test_account, mp.added_by_name, mp.added_at, mp.note
              FROM game.maintenance_pass AS mp
              JOIN identity.player AS p ON p.id = mp.player_id
             ORDER BY mp.player_id
            """,
            null,
            reader => new MaintenancePassLine(
                reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3), reader.GetString(4),
                reader.GetFieldValue<DateTimeOffset>(5), reader.IsDBNull(6) ? null : reader.GetString(6)),
            cancellationToken).ConfigureAwait(false);

        const string OthersWhere = """
              FROM identity.player AS p
             WHERE p.kind = 1
               AND NOT EXISTS (SELECT 1 FROM game.maintenance_pass AS mp WHERE mp.player_id = p.id)
            """;
        var others = await ReadAsync(
            connection, transaction,
            $"SELECT p.id, p.username, p.display_name, p.is_test_account {OthersWhere} ORDER BY p.id LIMIT $1",
            command => command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = OthersShown }),
            reader => new MaintenancePersonLine(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3)),
            cancellationToken).ConfigureAwait(false);

        long othersCount;
        await using (var count = new NpgsqlCommand($"SELECT count(*) {OthersWhere}", connection, transaction))
        {
            othersCount = (long)(await count.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var games = await ReadAsync(
            connection, transaction,
            "SELECT s.game_id, s.open FROM game.game_switch AS s ORDER BY s.game_id",
            null,
            reader => new MaintenanceGameLine(reader.GetInt16(0), MaintenanceWords.NameOf(reader.GetInt16(0)), reader.GetBoolean(1)),
            cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new MaintenanceScheduleView(
            now, windows, passes, others, othersCount, games,
            new MaintenanceLimits(7, MaintenanceWords.NoticeLead.TotalHours, MaintenanceWindowService.Period.TotalSeconds, MostNote));
    }

    /// <summary>
    /// A window of <paramref name="admin"/>: written by game.admin_create_maintenance_window and audited ("maintenance.window.create", the
    /// window, its target, times, note and request id) in one transaction. Sent again under <paramref name="requestId"/>: the first answer,
    /// not audited again. The note is trimmed; empty is none. One that overlaps a window in force of its target is refused and named.
    /// </summary>
    public async Task<MaintenanceCreateResult> CreateAsync(
        Guid requestId, short? gameId, DateTimeOffset startsAt, DateTimeOffset endsAt, string? note, AdminPrincipal admin, IPAddress? ip,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(admin);
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note is { Length: > MostNote })
        {
            return new MaintenanceCreateResult(MaintenanceCreateOutcome.BadNote, null);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        long windowId;
        bool replayed;
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            try
            {
                await using (var command = new NpgsqlCommand(
                    "SELECT window_id, replayed FROM game.admin_create_maintenance_window($1, $2, $3, $4, $5, $6, $7)", connection, transaction))
                {
                    command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = admin.UserId });
                    command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = admin.Username });
                    command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = requestId });
                    command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId is { } game ? game : DBNull.Value });
                    command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = startsAt.ToUniversalTime() });
                    command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = endsAt.ToUniversalTime() });
                    command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
                    await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                    windowId = reader.GetInt64(0);
                    replayed = reader.GetBoolean(1);
                }

                if (!replayed)
                {
                    await BackofficeAudit.WriteAsync(
                        connection, transaction, admin.UserId, "maintenance.window.create", "maintenance_window:" + windowId,
                        JsonSerializer.Serialize(new { game = gameId, starts = startsAt.ToUniversalTime(), ends = endsAt.ToUniversalTime(), note, request = requestId }),
                        ip, cancellationToken).ConfigureAwait(false);
                }

                var window = await ReadWindowAsync(connection, transaction, windowId, cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
                return new MaintenanceCreateResult(replayed ? MaintenanceCreateOutcome.Replayed : MaintenanceCreateOutcome.Created, window);
            }
            catch (PostgresException ex) when (ex.SqlState is "MNT01" or "MNT02" or "MNT03" or "MNT04" or PostgresErrorCodes.ExclusionViolation)
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                if (ex.SqlState != PostgresErrorCodes.ExclusionViolation)
                {
                    return new MaintenanceCreateResult(
                        ex.SqlState switch
                        {
                            "MNT01" => MaintenanceCreateOutcome.Conflict,
                            "MNT02" => MaintenanceCreateOutcome.StartsPast,
                            "MNT03" => MaintenanceCreateOutcome.BadPeriod,
                            _ => MaintenanceCreateOutcome.NoGame,
                        },
                        null);
                }
            }
        }

        // The overlap: which window it is, read after the rollback — the page names it.
        await using var overlap = new NpgsqlCommand(
            """
            SELECT w.id
              FROM game.maintenance_window AS w
             WHERE coalesce(w.game_id::integer, -1) = coalesce($1::integer, -1)
               AND tstzrange(w.starts_at, w.ends_at) && tstzrange($2, $3)
               AND (w.cancelled_at IS NULL OR (w.began_at IS NOT NULL AND w.ended_at IS NULL))
             ORDER BY w.starts_at
             LIMIT 1
            """,
            connection);
        overlap.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId is { } target ? target : DBNull.Value });
        overlap.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = startsAt.ToUniversalTime() });
        overlap.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = endsAt.ToUniversalTime() });
        var overlapping = await overlap.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long other ? other : (long?)null;
        return new MaintenanceCreateResult(MaintenanceCreateOutcome.Overlaps, null, overlapping);
    }

    /// <summary>A cancel of <paramref name="admin"/>, audited ("maintenance.window.cancel") when it cancelled.</summary>
    public async Task<(MaintenanceCancelOutcome Outcome, MaintenanceWindowLine? Window)> CancelAsync(
        long windowId, AdminPrincipal admin, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(admin);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        short answer;
        try
        {
            await using var command = new NpgsqlCommand("SELECT game.admin_cancel_maintenance_window($1, $2, $3)", connection, transaction);
            command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = admin.UserId });
            command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = admin.Username });
            command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = windowId });
            answer = (short)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }
        catch (PostgresException ex) when (ex.SqlState == "MNT05")
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return (MaintenanceCancelOutcome.NotFound, null);
        }

        var outcome = answer switch
        {
            1 => MaintenanceCancelOutcome.Cancelled,
            2 => MaintenanceCancelOutcome.AlreadyCancelled,
            3 => MaintenanceCancelOutcome.AlreadyOver,
            _ => throw new InvalidOperationException($"game.admin_cancel_maintenance_window answered {answer}, which no outcome is written for."),
        };
        if (outcome == MaintenanceCancelOutcome.Cancelled)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, admin.UserId, "maintenance.window.cancel", "maintenance_window:" + windowId, null, ip, cancellationToken)
                .ConfigureAwait(false);
        }

        var window = await ReadWindowAsync(connection, transaction, windowId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return (outcome, window);
    }

    /// <summary>A person let in while the site's window runs, by user name; audited ("maintenance.pass.add") when it added them.</summary>
    public async Task<MaintenancePassResult> AddPassAsync(string? username, string? note, AdminPrincipal admin, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(admin);
        username = username?.Trim();
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (string.IsNullOrEmpty(username) || username.Length > 64 || note is { Length: > MostNote })
        {
            return new MaintenancePassResult(MaintenancePassOutcome.BadRequest, null);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        long person;
        bool added;
        try
        {
            await using var command = new NpgsqlCommand("SELECT person, added FROM game.admin_add_maintenance_pass($1, $2, $3, $4)", connection, transaction);
            command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = admin.UserId });
            command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = admin.Username });
            command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = username });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            person = reader.GetInt64(0);
            added = reader.GetBoolean(1);
        }
        catch (PostgresException ex) when (ex.SqlState == "MNT06")
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return new MaintenancePassResult(MaintenancePassOutcome.NotFound, null);
        }

        if (added)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, admin.UserId, "maintenance.pass.add", "player:" + person, JsonSerializer.Serialize(new { note }), ip, cancellationToken)
                .ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new MaintenancePassResult(added ? MaintenancePassOutcome.Done : MaintenancePassOutcome.Unchanged, person);
    }

    /// <summary>A person taken off the list; audited ("maintenance.pass.remove") when they were on it.</summary>
    public async Task<MaintenancePassResult> RemovePassAsync(long playerId, AdminPrincipal admin, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(admin);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        bool removed;
        await using (var command = new NpgsqlCommand("SELECT game.admin_remove_maintenance_pass($1, $2)", connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = admin.UserId });
            command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = playerId });
            removed = (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        if (removed)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, admin.UserId, "maintenance.pass.remove", "player:" + playerId, null, ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new MaintenancePassResult(removed ? MaintenancePassOutcome.Done : MaintenancePassOutcome.Unchanged, playerId);
    }

    private static async Task<MaintenanceWindowLine?> ReadWindowAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long windowId, CancellationToken cancellationToken)
    {
        await using var read = new NpgsqlCommand($"SELECT {WindowColumns} FROM game.maintenance_window AS w WHERE w.id = $1", connection, transaction);
        read.Parameters.Add(new NpgsqlParameter<long> { TypedValue = windowId });
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? WindowOf(reader, reader.GetFieldValue<DateTimeOffset>(12)) : null;
    }

    private static MaintenanceWindowLine WindowOf(NpgsqlDataReader reader, DateTimeOffset now)
    {
        short? game = reader.IsDBNull(1) ? null : reader.GetInt16(1);
        var startsAt = reader.GetFieldValue<DateTimeOffset>(2);
        var endsAt = reader.GetFieldValue<DateTimeOffset>(3);
        var cancelledAt = NullableAt(reader, 7);
        var beganAt = NullableAt(reader, 9);
        var endedAt = NullableAt(reader, 11);
        return new MaintenanceWindowLine(
            reader.GetInt64(0),
            game,
            game is { } id ? MaintenanceWords.NameOf(id) : "Toàn hệ thống",
            startsAt,
            endsAt,
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.GetString(5),
            reader.GetFieldValue<DateTimeOffset>(6),
            cancelledAt,
            reader.IsDBNull(8) ? null : reader.GetString(8),
            beganAt,
            reader.IsDBNull(10) ? null : reader.GetBoolean(10),
            endedAt,
            NameOf(StateOf(now, startsAt, endsAt, cancelledAt, beganAt, endedAt)));
    }

    private static DateTimeOffset? NullableAt(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

    private static async Task<List<T>> ReadAsync<T>(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        Action<NpgsqlCommand>? parameters,
        Func<NpgsqlDataReader, T> row,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        parameters?.Invoke(command);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(row(reader));
        }

        return rows;
    }
}

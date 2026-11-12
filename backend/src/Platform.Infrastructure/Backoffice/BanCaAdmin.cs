using System.Globalization;
using System.Net;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What a lever of the Bắn Cá page came to.</summary>
public enum BanCaAdminResult
{
    Ok,

    /// <summary>Public sign-up is open (the lab gate): no lever.</summary>
    Disabled,

    /// <summary>Nothing to do: no such room, a pop order pending already, none pending to cancel.</summary>
    Nothing,
}

/// <summary>
/// The Bắn Cá page of the admin panel (docs/THIET-KE-BAN-CA.md §11), connected as backoffice_app, which reaches the game only through
/// V346's functions. Every write is audited in the same transaction, a refused one too. The levers: a room's return, an order that a
/// player pop a room's jackpot (and its cancel, a brake). The auto-lose dial is the shared one (<see cref="GameAutoLoseAdmin"/>). None
/// moves money here: the game hosts read the levers and the hits go on through the ledger as always.
/// </summary>
public sealed class BanCaAdmin(NpgsqlDataSource dataSource, IConfiguration configuration, BusinessCalendar calendar, TimeProvider time)
{
    /// <summary>
    /// The page's board as one JSON document (V346) for the business day of now, and whether the levers act at all; with the rooms'
    /// virtual pops switches (V347, <c>virtual</c>).
    /// </summary>
    public async Task<string> BoardAsync(CancellationToken cancellationToken)
    {
        var day = calendar.BusinessDayOf(time.GetUtcNow());
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            "SELECT jsonb_set(jsonb_set(game.banca_admin_board($1, $2, $3), '{virtual}', game.admin_banca_virtual_board()), '{bots}', coalesce(game.admin_banca_bots(), 'null'::jsonb))::text",
            connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = calendar.StartOf(day) });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = IdentityOptions.RegistrationClosed(configuration) });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>The business day of now, as the section's pages count it (BusinessCalendar, CLAUDE.md rule 14).</summary>
    public DateOnly Today => calendar.BusinessDayOf(time.GetUtcNow());

    /// <summary>The section's overview (V348): the activity of the business day of now, from its start to the next day's.</summary>
    public async Task<string> DayAsync(CancellationToken cancellationToken)
    {
        var day = Today;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.banca_admin_day($1, $2)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = calendar.StartOf(day) });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = calendar.StartOf(day.AddDays(1)) });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>The sessions of the business days <paramref name="from"/>..<paramref name="to"/> (V348), newest first: a page and the total.</summary>
    public async Task<string> SessionsAsync(DateOnly from, DateOnly to, short? room, string? search, int offset, int limit, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.banca_admin_sessions($1, $2, $3, $4, $5, $6)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = from });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = to });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = room.HasValue ? room.Value : DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = string.IsNullOrWhiteSpace(search) ? DBNull.Value : search.Trim() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = offset });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>One session in full (V348), or null: no such session, or a compaction took it.</summary>
    public async Task<string?> SessionAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.banca_admin_session($1)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    /// <summary>The statistics of the business days <paramref name="from"/>..<paramref name="to"/> (V349).</summary>
    public async Task<string> StatsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.banca_admin_stats($1, $2)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = from });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = to });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>The players of the business days <paramref name="from"/>..<paramref name="to"/> (V349), most staked first: a page and the total.</summary>
    public async Task<string> PlayersAsync(DateOnly from, DateOnly to, string? search, int offset, int limit, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.banca_admin_players($1, $2, $3, $4, $5)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = from });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = to });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = string.IsNullOrWhiteSpace(search) ? DBNull.Value : search.Trim() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = offset });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>
    /// The guests' switch (V349, docs/THIET-KE-BAN-CA.md §12.2): on with at most <paramref name="mostPerDesk"/> a desk (0–3), or off.
    /// The hosts read it within 30 seconds, inside their configuration. Turning them on is a lever, refused while public sign-up is open;
    /// off is a brake. A count out of 0–3 writes nothing.
    /// </summary>
    public Task<BanCaAdminResult> SetBotsAsync(bool enabled, int mostPerDesk, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            "banca.bots.set",
            "game:400",
            string.Create(CultureInfo.InvariantCulture, $"{{\"enabled\":{(enabled ? "true" : "false")},\"mostPerDesk\":{mostPerDesk}}}"),
            actorUserId,
            ip,
            (connection, transaction) =>
            {
                var command = new NpgsqlCommand("SELECT game.admin_set_banca_bots($1, $2, $3)", connection, transaction);
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = enabled });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)Math.Clamp(mostPerDesk, -1, 4) });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = $"admin:{actorUsername}" });
                return command;
            },
            cancellationToken,
            brake: !enabled);

    /// <summary>A room's return, in parts of ten thousand (the next hits are decided at it). Refused while public sign-up is open.</summary>
    public Task<BanCaAdminResult> SetRtpAsync(short room, int rtpBasisPoints, long actorUserId, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            "banca.rtp.set",
            $"room:{room}",
            string.Create(CultureInfo.InvariantCulture, $"{{\"rtpBp\":{rtpBasisPoints}}}"),
            actorUserId,
            ip,
            (connection, transaction) =>
            {
                var command = new NpgsqlCommand("SELECT game.admin_set_banca_rtp($1, $2)", connection, transaction);
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = room });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = rtpBasisPoints });
                return command;
            },
            cancellationToken);

    /// <summary>An order that the player pop the room's jackpot at its next pop. Refused while public sign-up is open; one pending a room.</summary>
    public Task<BanCaAdminResult> OrderPopAsync(short room, long playerId, string? note, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            "banca.pop.order",
            $"room:{room}",
            string.Create(CultureInfo.InvariantCulture, $"{{\"playerId\":{playerId}}}"),
            actorUserId,
            ip,
            (connection, transaction) =>
            {
                var command = new NpgsqlCommand("SELECT game.admin_order_banca_pop($1, $2, $3, $4)", connection, transaction);
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = room });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = $"admin:{actorUsername}" });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
                return command;
            },
            cancellationToken);

    /// <summary>
    /// A jackpot room's virtual pops on or off (V347, docs/THIET-KE-BAN-CA.md §12.3): the pops its jackpot history shows beside the real
    /// ones. A lever like the slots' (V350): turning it ON is refused while public sign-up is open; turning it off is a brake.
    /// </summary>
    public Task<BanCaAdminResult> SetVirtualAsync(short room, bool enabled, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            "banca.virtual.set",
            $"room:{room}",
            enabled ? "{\"enabled\":true}" : "{\"enabled\":false}",
            actorUserId,
            ip,
            (connection, transaction) =>
            {
                var command = new NpgsqlCommand("SELECT game.admin_set_banca_virtual_board($1, $2, $3)", connection, transaction);
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = room });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = enabled });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = $"admin:{actorUsername}" });
                return command;
            },
            cancellationToken,
            brake: !enabled);

    /// <summary>The room's pending pop order cancelled — a brake: allowed whatever the sign-up.</summary>
    public Task<BanCaAdminResult> CancelPopAsync(short room, long actorUserId, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            "banca.pop.cancel",
            $"room:{room}",
            "{}",
            actorUserId,
            ip,
            (connection, transaction) =>
            {
                var command = new NpgsqlCommand("SELECT game.admin_cancel_banca_pop($1)", connection, transaction);
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = room });
                return command;
            },
            cancellationToken,
            brake: true);

    private async Task<BanCaAdminResult> WriteAsync(
        string action,
        string target,
        string detail,
        long actorUserId,
        IPAddress? ip,
        Func<NpgsqlConnection, NpgsqlTransaction, NpgsqlCommand> write,
        CancellationToken cancellationToken,
        bool brake = false)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (!brake && !IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, action + ".refused", target, "{\"reason\":\"sign_up_open\"}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return BanCaAdminResult.Disabled;
        }

        await using (var command = write(connection, transaction))
        {
            if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null or DBNull)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return BanCaAdminResult.Nothing;
            }
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, action, target, detail, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return BanCaAdminResult.Ok;
    }
}

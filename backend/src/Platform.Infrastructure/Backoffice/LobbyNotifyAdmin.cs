using System.Net;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Lobby;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What an admin's change to the ticker's lines came to.</summary>
public enum LobbyNotifyOutcome
{
    /// <summary>Written, with its audit row.</summary>
    Done,

    /// <summary>No such line (or, for a move, it is already first / last): nothing written.</summary>
    NotFound,

    /// <summary>The line cannot be shown (<see cref="LobbyNotifyResult.Reason"/>, <see cref="LobbyTickerLines.RefusalOf"/>): nothing written.</summary>
    Refused,

    /// <summary>There are <see cref="LobbyTickerLines.MostLines"/> lines already: nothing written.</summary>
    Full,
}

/// <summary>A change's outcome; <see cref="Id"/> is the new line's, <see cref="Reason"/> a refusal's code.</summary>
public sealed record LobbyNotifyResult(LobbyNotifyOutcome Outcome, long? Id = null, string? Reason = null);

/// <summary>
/// The lobby ticker's lines at the admin panel ("Notify", V483; the owner, 2026-11-23), connected as backoffice_app: each change through a
/// SECURITY DEFINER function (news_mail_writer) with its audit row, in one transaction; the list through admin_board_reader's read. A line
/// is checked first with the game hosts' own rule (<see cref="LobbyTickerLines.RefusalOf"/>, with this site's domain), then by the
/// table's CHECKs. The admin host writes no lobby row: the game hosts read the table and push the lines.
/// </summary>
public sealed class LobbyNotifyAdmin(NpgsqlDataSource dataSource, string? domain)
{
    /// <summary>The site's host, upper-case, as a line shows it; null when <c>Platform:PublicOrigin</c> is not set.</summary>
    public string? Domain => domain;

    /// <summary>Every line (on or off), in order, as JSON.</summary>
    public async Task<string> ListAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.admin_notify_lines()::text", connection);
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "[]";
    }

    /// <summary>Adds a line at the end, on.</summary>
    public Task<LobbyNotifyResult> AddAsync(string text, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        var line = text.Trim(' ');
        if (LobbyTickerLines.RefusalOf(line, domain) is { } reason)
        {
            return Task.FromResult(new LobbyNotifyResult(LobbyNotifyOutcome.Refused, Reason: reason));
        }

        return WriteAsync(
            "SELECT game.admin_add_notify_line($1, $2)",
            command =>
            {
                command.Parameters.Add(Text(line));
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.notify.add",
            answer => (answer as long?, JsonSerializer.Serialize(new { text = line })),
            actorUserId,
            ip,
            cancellationToken);
    }

    /// <summary>Changes a line's words and whether it is on.</summary>
    public Task<LobbyNotifyResult> UpdateAsync(
        long id, string text, bool enabled, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        var line = text.Trim(' ');
        if (LobbyTickerLines.RefusalOf(line, domain) is { } reason)
        {
            return Task.FromResult(new LobbyNotifyResult(LobbyNotifyOutcome.Refused, Reason: reason));
        }

        return WriteAsync(
            "SELECT game.admin_update_notify_line($1, $2, $3, $4)",
            command =>
            {
                command.Parameters.Add(Bigint(id));
                command.Parameters.Add(Text(line));
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = enabled });
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.notify.update",
            answer => answer is true ? (id, JsonSerializer.Serialize(new { text = line, enabled })) : (null, null),
            actorUserId,
            ip,
            cancellationToken);
    }

    /// <summary>Removes a line; its audit row keeps what it said.</summary>
    public Task<LobbyNotifyResult> DeleteAsync(long id, long actorUserId, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            "SELECT game.admin_delete_notify_line($1)",
            command => command.Parameters.Add(Bigint(id)),
            "lobby.notify.delete",
            answer => answer is string said ? (id, JsonSerializer.Serialize(new { text = said })) : (null, null),
            actorUserId,
            ip,
            cancellationToken);

    /// <summary>Moves a line one place up (<paramref name="up"/>) or down; <see cref="LobbyNotifyOutcome.NotFound"/> at the list's edge.</summary>
    public Task<LobbyNotifyResult> MoveAsync(long id, bool up, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            "SELECT game.admin_move_notify_line($1, $2, $3)",
            command =>
            {
                command.Parameters.Add(Bigint(id));
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = up });
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.notify.move",
            answer => answer is true ? (id, JsonSerializer.Serialize(new { up })) : (null, null),
            actorUserId,
            ip,
            cancellationToken);

    // Runs one write function, turning its answer into the line it touched and the audit's detail ((null, _) = nothing done), and
    // writes the audit row in the same transaction.
    private async Task<LobbyNotifyResult> WriteAsync(
        string sql, Action<NpgsqlCommand> bind, string action, Func<object?, (long? Id, string? Detail)> read, long actorUserId, IPAddress? ip,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        object? answer;
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            bind(command);
            try
            {
                answer = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == "NTF01")
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return new LobbyNotifyResult(LobbyNotifyOutcome.Full);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.CheckViolation)
            {
                // The table's CHECK is the last word on plain text (its class of control characters may be wider than .NET's).
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return new LobbyNotifyResult(LobbyNotifyOutcome.Refused, Reason: "not_plain");
            }
        }

        var (id, detail) = read(answer is DBNull ? null : answer);
        if (id is null)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return new LobbyNotifyResult(LobbyNotifyOutcome.NotFound);
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, action, "notify_line:" + id, detail, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new LobbyNotifyResult(LobbyNotifyOutcome.Done, id);
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter By(string actorUsername) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = "admin:" + actorUsername };
}

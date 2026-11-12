using System.Security.Cryptography;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// The C5 live pages' agent tickets (docs/THIET-KE-LIVE.md §6.2, V359): a page asks one under its login ("SPORT?command=get-token") and opens
/// its game socket with it — family B again with the SAME URL after a few seconds of silence, so a ticket lives as long as its login, at
/// most 12 hours. 256 random bits from the cryptographic generator, given once; only their SHA-256 is kept. A ticket opens what its login
/// opens: it reads as nobody once the login has ended.
/// </summary>
public sealed class LiveAgentTickets(NpgsqlDataSource dataSource, TimeProvider time)
{
    /// <summary>The longest a ticket lives (a login may end sooner: the ticket with it).</summary>
    public static readonly TimeSpan MostLife = TimeSpan.FromHours(12);

    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>An hour of expired tickets at most (<see cref="LiveAgentTicketSweep.Interval"/>): a page load each.</summary>
    private static readonly TimeSpan SweepStatement = TimeSpan.FromSeconds(30);

    /// <summary>
    /// A new ticket for <paramref name="loginId"/> — the only time its value is seen — or null when the login has ended (or is no
    /// login): no ticket for it. The Api answers that as it answers an ended session (status 500: the page refreshes its token).
    /// </summary>
    public async Task<string?> IssueAsync(long loginId, CancellationToken cancellationToken)
    {
        var ticket = Base64Url(RandomNumberGenerator.GetBytes(32));
        var now = time.GetUtcNow();
        await using var command = dataSource.CreateCommand(
            $"""
            INSERT INTO game.live_agent_ticket (ticket_hash, login_id, created_at, expires_at)
            SELECT $1, l.id, now(), LEAST(now() + $3 * interval '1 second', l.expires_at)
              FROM identity.login AS l
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE l.id = $2 AND l.expires_at > now() AND {LoginStateSql.IsLive("$4", "$5")}
            """,
            QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = HashOf(ticket) });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = loginId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)MostLife.TotalSeconds });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now - LoginPolicy.IdleLimit });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1 ? ticket : null;
    }

    /// <summary>
    /// Who <paramref name="ticket"/> stands for: its login's session while the ticket has not expired AND its login lives (not revoked,
    /// not past its lifetime, not idle, its player not locked — <see cref="LoginStateSql"/>); null otherwise, or for a value that is no
    /// ticket at all.
    /// </summary>
    public async Task<Session?> ResolveAsync(string? ticket, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(ticket) || ticket.Length > 64)
        {
            return null;
        }

        var now = time.GetUtcNow();
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT p.id, l.id, p.username, p.display_name
              FROM game.live_agent_ticket AS t
              JOIN identity.login AS l ON l.id = t.login_id
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE t.ticket_hash = $1 AND t.expires_at > now() AND {LoginStateSql.IsLive("$2", "$3")}
            """,
            QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = HashOf(ticket) });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now - LoginPolicy.IdleLimit });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new Session(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3))
            : null;
    }

    /// <summary>The expired tickets deleted: housekeeping (<see cref="LiveAgentTicketSweep"/>). Returns how many went.</summary>
    public async Task<int> SweepExpiredAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("DELETE FROM game.live_agent_ticket AS t WHERE t.expires_at <= now()", SweepStatement);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static byte[] HashOf(string ticket) => SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ticket));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

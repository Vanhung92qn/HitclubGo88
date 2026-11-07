using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What setting Sun Rồng's result came to.</summary>
public enum SunRongResultSetResult
{
    /// <summary>The order waits for the close of the round taking bets.</summary>
    Set,

    /// <summary>Public sign-up is open: the lab gate.</summary>
    Disabled,

    /// <summary>No round takes bets, or it is in its last second: nothing can take the order.</summary>
    Closed,
}

/// <summary>What a set came to; <paramref name="Gn"/> is the round it is for (or was refused for).</summary>
public sealed record SunRongResultSetOutcome(SunRongResultSetResult Result, long? Gn = null);

/// <summary>
/// The admin panel's lever on Sun Rồng's result (P8), connected as backoffice_app (docs/THIET-KE-SUN-RONG.md §9; the owner's Q6: a
/// colour). A set is for the round taking bets: game.admin_set_sunrong_result (V232, owned by result_setter) writes an order the
/// round's close applies — a segment of the colour, drawn — and replaces the one that waited. Refused while public sign-up is open
/// (the lab gate). Clearing cancels an order that waits. Every set, refusal and clear writes an audit.event row in the same
/// transaction.
/// </summary>
public sealed class SunRongResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>The board, as one JSON document built by the read-only gate (V232, version 2 in V234).</summary>
    public async Task<string> TableAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.sunrong_admin_table($1)::text", connection);
        command.Parameters.Add(Smallint(gameId));
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>
    /// The rounds that ended since <paramref name="since"/> — the start of the business day, which the caller computes with the business
    /// calendar (CLAUDE.md rule 14) — as one JSON document built by the read-only V234 gate: totals, the colours landed, each player, the
    /// rounds bet in.
    /// </summary>
    public async Task<string> DayAsync(short gameId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.sunrong_admin_day($1, $2)::text", connection);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since.ToUniversalTime() });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>Round <paramref name="gn"/> as the page opens it (V234): its turn, its colours, its players, its lever orders, its jackpot asks; null when there is none.</summary>
    public async Task<string?> RoundAsync(short gameId, long gn, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.sunrong_admin_round($1, $2)::text", connection);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = gn });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    /// <summary>Sets the colour (1 Vàng .. 7 Trắng) of the round taking bets; the caller checks it is one.</summary>
    public async Task<SunRongResultSetOutcome> SetAsync(
        short gameId, int gem, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var colour = gem.ToString(CultureInfo.InvariantCulture);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "sunrong.result.set.refused", $"game:{gameId}",
                $"{{\"gem\":{colour},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new SunRongResultSetOutcome(SunRongResultSetResult.Disabled);
        }

        JsonElement answer;
        await using (var set = new NpgsqlCommand("SELECT game.admin_set_sunrong_result($1, $2, $3, $4)::text", connection, transaction))
        {
            set.Parameters.Add(Smallint(gameId));
            set.Parameters.Add(Smallint((short)gem));
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = $"admin:{actorUsername}" });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            var text = (string?)await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("game.admin_set_sunrong_result answered NULL.");
            using var document = JsonDocument.Parse(text);
            answer = document.RootElement.Clone();
        }

        long? gn = answer.TryGetProperty("gn", out var number) ? number.GetInt64() : null;
        var at = gn?.ToString(CultureInfo.InvariantCulture) ?? "null";
        if (answer.TryGetProperty("refused", out var refused))
        {
            var reason = refused.GetString() == "gem" ? "gem" : "closed";
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "sunrong.result.set.refused", $"game:{gameId}",
                $"{{\"gem\":{colour},\"gn\":{at},\"reason\":\"{reason}\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new SunRongResultSetOutcome(SunRongResultSetResult.Closed, gn);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "sunrong.result.set", $"game:{gameId}",
            $"{{\"gem\":{colour},\"gn\":{at}}}", ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new SunRongResultSetOutcome(SunRongResultSetResult.Set, gn);
    }

    /// <summary>Cancels the order that waits, if any. A round already closed keeps its result.</summary>
    public async Task<bool> ClearAsync(short gameId, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int cancelled;
        await using (var command = new NpgsqlCommand(
            "UPDATE game.sunrong_result_override SET status = 3, reason = 'Admin huỷ lệnh.' WHERE game_id = $1 AND status = 1", connection, transaction))
        {
            command.Parameters.Add(Smallint(gameId));
            cancelled = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "sunrong.result.clear", $"game:{gameId}", null, ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };
}

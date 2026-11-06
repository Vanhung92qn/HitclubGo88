using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Games.Sicbo;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>A pending Sicbo set result: the round it is for, three dice in order, a bonus or none.</summary>
public sealed record SicboResultOverrideRow(long RoundId, Dice Dice, RoundBonus? Bonus, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

public enum SicboResultSetResult
{
    Ok,

    /// <summary>Public sign-up is open: the levers are off (the lab gate).</summary>
    Disabled,

    /// <summary>No round is taking bets a second from its close: between two rounds, or about to close.</summary>
    Closed,
}

/// <summary>What a set came to; <paramref name="Gn"/> is the round it is for, when one took it.</summary>
public sealed record SicboResultSetOutcome(SicboResultSetResult Result, SicboResultOverrideRow? Pending, long? Gn = null);

/// <summary>
/// The admin panel's set result (chỉnh cầu, P8) for Sicbo (gid 407; docs/THIET-KE-SICBO-ADMIN.md §3.5–3.6), connected as
/// backoffice_app. A set is for the round taking bets (the owner's Q1 of 2026-11-06, as Rồng Hổ's V104):
/// game.admin_set_sicbo_result (V300) writes it for that round — refused between two rounds and in its last second — replacing
/// any pending one, and only that round's CLOSE applies it (SicboRoundStore close, before auto-lose). Its dice and bonus are
/// checked by the game's own rules before anything is written (<see cref="ResultOrder"/>: the caller hands one in). Refused
/// while public sign-up is open (the lab gate). Clearing cancels a pending one. Every set, refusal and clear writes an
/// audit.event row in the same transaction.
/// </summary>
public sealed class SicboResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>The client's gid: the one Sicbo.</summary>
    public const short GameId = 407;

    private const string PendingSql =
        """
        SELECT round_id, die1, die2, die3, bonus_gate, bonus_multiplier, created_by, created_at, note
          FROM game.sicbo_result_override
         WHERE game_id = $1 AND status = 1
        """;

    public async Task<SicboResultOverrideRow?> PendingAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(PendingSql, connection);
        command.Parameters.Add(Smallint(GameId));
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets (or replaces) what the round taking bets is laid with at its close. Refused while sign-up is open
    /// (<see cref="SicboResultSetResult.Disabled"/>) and when no round is taking bets (<see cref="SicboResultSetResult.Closed"/>).
    /// </summary>
    public async Task<SicboResultSetOutcome> SetAsync(
        ResultOrder order, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        var by = $"admin:{actorUsername}";
        var detail = Detail(order);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "sicbo.result.set.refused", $"game:{GameId}",
                $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new SicboResultSetOutcome(SicboResultSetResult.Disabled, null);
        }

        JsonElement answer;
        await using (var set = new NpgsqlCommand("SELECT game.admin_set_sicbo_result($1, $2, $3, $4, $5, $6, $7, $8)::text", connection, transaction))
        {
            set.Parameters.Add(Smallint(GameId));
            set.Parameters.Add(Smallint((short)order.Dice.First));
            set.Parameters.Add(Smallint((short)order.Dice.Second));
            set.Parameters.Add(Smallint((short)order.Dice.Third));
            set.Parameters.Add(OptionalSmallint(order.Bonus?.GateId));
            set.Parameters.Add(OptionalSmallint(order.Bonus?.Multiplier));
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            var text = (string?)await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("game.admin_set_sicbo_result answered NULL.");
            using var document = JsonDocument.Parse(text);
            answer = document.RootElement.Clone();
        }

        if (answer.TryGetProperty("refused", out _))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "sicbo.result.set.refused", $"game:{GameId}",
                $"{{{detail},\"reason\":\"closed\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new SicboResultSetOutcome(SicboResultSetResult.Closed, null);
        }

        var gn = answer.GetProperty("gn").GetInt64();
        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "sicbo.result.set", $"game:{GameId}",
            $"{{{detail},\"gn\":{gn.ToString(CultureInfo.InvariantCulture)}}}", ip, cancellationToken).ConfigureAwait(false);

        SicboResultOverrideRow? pending;
        await using (var read = new NpgsqlCommand(PendingSql, connection, transaction))
        {
            read.Parameters.Add(Smallint(GameId));
            pending = await ReadRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new SicboResultSetOutcome(SicboResultSetResult.Ok, pending, gn);
    }

    /// <summary>Cancels the pending set result, if any: a brake, allowed whether sign-up is open or not.</summary>
    public async Task<bool> ClearAsync(long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int cancelled;
        await using (var command = new NpgsqlCommand(
            "UPDATE game.sicbo_result_override SET status = 3, reason = 'Admin huỷ lệnh.' WHERE game_id = $1 AND status = 1", connection, transaction))
        {
            command.Parameters.Add(Smallint(GameId));
            cancelled = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "sicbo.result.clear", $"game:{GameId}", null, ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    private static string Detail(ResultOrder order) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"\"dice\":[{order.Dice.First},{order.Dice.Second},{order.Dice.Third}],\"bonus\":{(order.Bonus is { } bonus ? $"{{\"gate\":{bonus.GateId},\"multiple\":{bonus.Multiplier}}}" : "null")}");

    private static async Task<SicboResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new SicboResultOverrideRow(
            reader.GetInt64(0),
            new Dice(reader.GetInt16(1), reader.GetInt16(2), reader.GetInt16(3)),
            await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : new RoundBonus(reader.GetInt16(4), reader.GetInt16(5)),
            reader.GetString(6),
            reader.GetFieldValue<DateTimeOffset>(7),
            await reader.IsDBNullAsync(8, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(8));
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter OptionalSmallint(int? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value is { } given ? (object)(short)given : DBNull.Value };
}

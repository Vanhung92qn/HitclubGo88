using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// A pending Rồng Hổ Ktek admin set result: EITHER a coup kind (Games.RongHo.CoupKind 0..4: Dragon black, Dragon red, Tiger
/// black, Tiger red, Tie) OR the two cards (card kinds 0..51, 4 × (rank − 1) + suit), never both.
/// </summary>
public sealed record RongHoKtekResultOverrideRow(short GameId, int? CoupKind, int? DragonCard, int? TigerCard, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

public enum RongHoKtekResultSetResult
{
    Ok,
    Disabled,

    /// <summary>No round is taking bets a second from its close: between two rounds, or about to close.</summary>
    Closed,

    /// <summary>The round running has a jackpot ask that stands: a pop lays its own result.</summary>
    Popping,
}

/// <summary>What a set came to; <paramref name="Gn"/> is the round it is for (or was refused for), when there is one.</summary>
public sealed record RongHoKtekResultSetOutcome(RongHoKtekResultSetResult Result, RongHoKtekResultOverrideRow? Pending, long? Gn = null);

/// <summary>
/// The admin panel's set result (chỉnh cầu, P8) for Rồng Hổ Ktek (2507), connected as backoffice_app. A set is for the round running
/// (V104; the owner, 2026-10-29: "set trong phiên đang chạy"): game.admin_set_rongho_result writes it for the round taking bets
/// — refused between two rounds or in its last second, and while a jackpot ask stands for it — replacing any pending
/// override, and only that round's CLOSE applies it (RongHoRoundStore close, with precedence over the jackpot and
/// auto-lose): a coup kind is dealt there from the cryptographic shoe, two named cards are laid as they are. The hash the round
/// published does NOT move with them (the splice is not binding, docs/cong/go88/HOP-DONG-RONG-HO-3919.md §7): a steered round keeps
/// its hash and no longer matches its cards. Refused while
/// public sign-up is open (the lab gate). Clearing cancels a pending override. Every set, refusal and clear writes an
/// audit.event row in the same transaction. Mirrors <see cref="BauCuaResultAdmin"/> (docs/THIET-KE-RONG-HO.md §8).
/// The family's SQL (game.rongho_result_override, game.admin_set_rongho_result, game.rongho_admin_table) takes the gid: one
/// function serves every version of the family, 2507 the only one this line plays.
/// </summary>
public sealed class RongHoKtekResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    private const string PendingSql =
        "SELECT game_id, coup_kind, dragon_card, tiger_card, created_by, created_at, note FROM game.rongho_result_override WHERE game_id = $1 AND status = 1";

    /// <summary>The live Rồng Hổ board, as one JSON document built by the read-only V102 gate.</summary>
    public async Task<string> TableAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.rongho_admin_table($1)::text", connection);
        command.Parameters.Add(Smallint(gameId));
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    public async Task<RongHoKtekResultOverrideRow?> PendingAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(PendingSql, connection);
        command.Parameters.Add(Smallint(gameId));
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets (or replaces) what the round running is forced to at its close: a coup kind, or the two cards. The caller passes
    /// exactly one of the two (V102's CHECK refuses anything else). Refused while sign-up is open, when no round is taking bets
    /// (<see cref="RongHoKtekResultSetResult.Closed"/>), and while a jackpot ask stands for the round
    /// (<see cref="RongHoKtekResultSetResult.Popping"/>).
    /// </summary>
    public async Task<RongHoKtekResultSetOutcome> SetAsync(
        short gameId, int? coupKind, int? dragonCard, int? tigerCard, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var by = $"admin:{actorUsername}";
        var detail = coupKind is { } kind ? $"\"coupKind\":{kind}" : $"\"dragonCard\":{dragonCard},\"tigerCard\":{tigerCard}";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "rongho.result.set.refused", $"game:{gameId}",
                $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new RongHoKtekResultSetOutcome(RongHoKtekResultSetResult.Disabled, null);
        }

        JsonElement answer;
        await using (var set = new NpgsqlCommand("SELECT game.admin_set_rongho_result($1, $2, $3, $4, $5, $6)::text", connection, transaction))
        {
            set.Parameters.Add(Smallint(gameId));
            set.Parameters.Add(OptionalSmallint(coupKind));
            set.Parameters.Add(OptionalSmallint(dragonCard));
            set.Parameters.Add(OptionalSmallint(tigerCard));
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            var text = (string?)await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("game.admin_set_rongho_result answered NULL.");
            using var document = JsonDocument.Parse(text);
            answer = document.RootElement.Clone();
        }

        long? gn = answer.TryGetProperty("gn", out var number) ? number.GetInt64() : null;
        if (answer.TryGetProperty("refused", out var refused))
        {
            var why = refused.GetString();
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "rongho.result.set.refused", $"game:{gameId}",
                $"{{{detail},\"reason\":\"{(why == "popping" ? "popping" : "closed")}\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new RongHoKtekResultSetOutcome(why == "popping" ? RongHoKtekResultSetResult.Popping : RongHoKtekResultSetResult.Closed, null, gn);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "rongho.result.set", $"game:{gameId}", $"{{{detail},\"gn\":{gn?.ToString(CultureInfo.InvariantCulture) ?? "null"}}}", ip, cancellationToken).ConfigureAwait(false);

        RongHoKtekResultOverrideRow? pending;
        await using (var read = new NpgsqlCommand(PendingSql, connection, transaction))
        {
            read.Parameters.Add(Smallint(gameId));
            pending = await ReadRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new RongHoKtekResultSetOutcome(RongHoKtekResultSetResult.Ok, pending, gn);
    }

    public async Task<bool> ClearAsync(short gameId, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        var cancelled = await CancelPendingAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "rongho.result.clear", $"game:{gameId}", null, ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    private static async Task<int> CancelPendingAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.rongho_result_override SET status = 3, reason = 'Admin huỷ lệnh.' WHERE game_id = $1 AND status = 1", connection, transaction);
        command.Parameters.Add(Smallint(gameId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<RongHoKtekResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new RongHoKtekResultOverrideRow(
            reader.GetInt16(0),
            await reader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt16(1),
            await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt16(2),
            await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt16(3),
            reader.GetString(4),
            reader.GetFieldValue<DateTimeOffset>(5),
            await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(6));
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter OptionalSmallint(int? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value is { } v ? (object)(short)v : DBNull.Value };
}

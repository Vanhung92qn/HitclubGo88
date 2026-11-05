using System.Globalization;
using System.Net;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What a lever of the Trên Dưới page came to.</summary>
public enum TrenDuoiAdminResult
{
    Ok,

    /// <summary>Public sign-up is open (the lab gate): no lever.</summary>
    Disabled,

    /// <summary>The amount is under the jackpot's seed: not done.</summary>
    BelowSeed,
}

/// <summary>
/// The Trên Dưới page of the admin panel (docs/THIET-KE-TREN-DUOI.md §9), connected as backoffice_app, which reaches the game
/// only through V182's and V183's functions. Every write is audited in the same transaction, a refused one too. The levers: a card for a
/// player's next guess, an amount a jackpot is to be set to. Neither moves money here: the card is read by that guess's
/// transaction, the amount carried out by a game host through the ledger.
/// </summary>
public sealed class TrenDuoiAdmin(NpgsqlDataSource dataSource, IConfiguration configuration, BusinessCalendar calendar, TimeProvider time)
{
    /// <summary>
    /// The page's board as one JSON document, built by the read-only V183 function for the business day of now (and its first
    /// instant, which the day's hours count from) — and whether the levers act at all: they do only while public sign-up is closed.
    /// </summary>
    public async Task<string> BoardAsync(CancellationToken cancellationToken)
    {
        var day = calendar.BusinessDayOf(time.GetUtcNow());
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT (game.trenduoi_admin_board($1, $2) || jsonb_build_object('leversOn', $3))::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = calendar.StartOf(day) });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = IdentityOptions.RegistrationClosed(configuration) });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>The card the player's next guess shows, in place of any card pending. Refused while public sign-up is open.</summary>
    public Task<TrenDuoiAdminResult> SetCardAsync(long playerId, short card, string? note, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            "trenduoi.card.set",
            $"player:{playerId}",
            string.Create(CultureInfo.InvariantCulture, $"{{\"card\":{card}}}"),
            actorUserId,
            ip,
            (connection, transaction) =>
            {
                var command = new NpgsqlCommand("SELECT game.admin_set_trenduoi_card($1, $2, $3, $4)", connection, transaction);
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = card });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = $"admin:{actorUsername}" });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
                return command;
            },
            cancellationToken);

    public Task<TrenDuoiAdminResult> ClearCardAsync(long playerId, long actorUserId, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            "trenduoi.card.clear",
            $"player:{playerId}",
            "{}",
            actorUserId,
            ip,
            (connection, transaction) =>
            {
                var command = new NpgsqlCommand("SELECT game.admin_clear_trenduoi_card($1)", connection, transaction);
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
                return command;
            },
            cancellationToken);

    /// <summary>What the jackpot of a stake is to hold: an order, carried out through the ledger by a game host's next turn.</summary>
    public Task<TrenDuoiAdminResult> SetJackpotAsync(long stake, long amount, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            "trenduoi.jackpot.set",
            $"stake:{stake}",
            string.Create(CultureInfo.InvariantCulture, $"{{\"amount\":{amount}}}"),
            actorUserId,
            ip,
            (connection, transaction) =>
            {
                var command = new NpgsqlCommand("SELECT game.admin_set_trenduoi_jackpot($1, $2, $3)", connection, transaction);
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = stake });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = amount });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = $"admin:{actorUsername}" });
                return command;
            },
            cancellationToken);

    private async Task<TrenDuoiAdminResult> WriteAsync(
        string action,
        string target,
        string detail,
        long actorUserId,
        IPAddress? ip,
        Func<NpgsqlConnection, NpgsqlTransaction, NpgsqlCommand> write,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, action + ".refused", target, "{\"reason\":\"sign_up_open\"}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return TrenDuoiAdminResult.Disabled;
        }

        await using (var command = write(connection, transaction))
        {
            if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null or DBNull)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return TrenDuoiAdminResult.BelowSeed;
            }
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, action, target, detail, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return TrenDuoiAdminResult.Ok;
    }
}

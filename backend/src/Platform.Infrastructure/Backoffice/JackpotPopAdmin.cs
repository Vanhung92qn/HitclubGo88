using System.Data;
using System.Globalization;
using System.Net;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

public enum JackpotPopAskResult
{
    /// <summary>The ask was written; the game's next empty-round close pops it (Model A, LAB).</summary>
    Asked,

    /// <summary>No open round, or a pop was already asked/popped for the open round.</summary>
    NotAsked,

    /// <summary>Sign-up is open: the jackpot pop (LAB) is off.</summary>
    Disabled,
}

/// <summary>
/// The admin panel's "nổ hũ" (jackpot pop, P8, Model A LAB) for the jackpot games (Bầu Cua, Xóc Đĩa), connected as
/// backoffice_app. It asks a pop of the game's open round through the narrow SECURITY DEFINER function
/// <c>game.admin_ask_baucua_jackpot</c> (so this role never reads game.baucua_round or writes game.jackpot_pop itself); the
/// game's next close with no wallet bet decides it and divides the pool to the virtual table's names. Refused while public
/// sign-up is open. Every ask writes an audit.event row.
/// </summary>
public sealed class JackpotPopAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>
    /// Asks a pop. <paramref name="room"/> present routes to Xóc Đĩa's per-room ask (only its jackpot room pops); null is
    /// Bầu Cua's per-game ask. Both are narrow SECURITY DEFINER functions — this role reads no round and writes no
    /// jackpot_pop itself. Returns NotAsked when there is no open round or a pop was already asked/popped for it.
    /// </summary>
    /// <summary>Rồng Hổ's gid: its pops go through its own ask function (V103), on gates 1 Rồng, 2 Hổ, 3 Hòa.</summary>
    public const short RongHoGameId = 507;

    public async Task<JackpotPopAskResult> AskAsync(
        short gameId, int gate, int? room, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var by = $"admin:{actorUsername}";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "jackpot.pop.refused", $"game:{gameId}",
                $"{{\"gate\":{gate},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return JackpotPopAskResult.Disabled;
        }

        long? popId;
        await using (var ask = room is not null
            ? new NpgsqlCommand("SELECT game.admin_ask_xocdia_jackpot($1, $2, $3, $4, $5)", connection, transaction)
            : gameId == RongHoGameId
                ? new NpgsqlCommand("SELECT game.admin_ask_rongho_jackpot($1, $2, $3, $4)", connection, transaction)
                : new NpgsqlCommand("SELECT game.admin_ask_baucua_jackpot($1, $2, $3, $4)", connection, transaction))
        {
            ask.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            if (room is { } theRoom)
            {
                ask.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)theRoom });
            }

            ask.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)gate });
            ask.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            ask.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            popId = await ask.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long id ? id : null;
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, popId is null ? "jackpot.pop.not_asked" : "jackpot.pop.asked", $"game:{gameId}",
            $"{{\"gate\":{gate}{(room is { } rm ? $",\"room\":{rm}" : string.Empty)}{(popId is { } pid ? $",\"popId\":{pid.ToString(CultureInfo.InvariantCulture)}" : string.Empty)}}}", ip, cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return popId is null ? JackpotPopAskResult.NotAsked : JackpotPopAskResult.Asked;
    }
}

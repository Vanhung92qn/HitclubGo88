using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.CoUp;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.CoUp;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

public enum CoUpAdminResult
{
    Ok,

    /// <summary>Public sign-up is open: the levers are off (the lab gate).</summary>
    Disabled,

    /// <summary>No such player or table.</summary>
    NotFound,

    /// <summary>A value outside its bounds, or an arrangement that is not each side's exact set (nothing changed).</summary>
    OutOfBounds,

    /// <summary>A void asked of a round that is not being played (nothing written).</summary>
    NotLive,
}

/// <summary>What a write came to: the order written, when one was.</summary>
public sealed record CoUpAdminOutcome(CoUpAdminResult Result, long? Id = null);

/// <summary>The bias by label as the admin writes it (<c>game.coup_bias</c>, V333, bounded there).</summary>
public sealed record CoUpBiasInput(short BiasPercent, short RankTest, short RankBot, short RankVip, short RankOther);

/// <summary>The bots' settings as the admin writes them (<c>game.coup_bot_settings</c>, V332–V336, bounded there).</summary>
public sealed record CoUpBotsInput(
    bool Enabled, short Skill, int JoinMinMs, int JoinMaxMs, short RoundsMin, short RoundsMax, short RematchPercent, long? StakeMax, short GivePercent);

/// <summary>
/// An arrangement order: strong or weak for a player's next round (<see cref="PlayerId"/>), or the exact thirty digits for a table's next
/// round (<see cref="TableId"/>, <see cref="Arrangement"/> — Red's fifteen then Black's, in starting-square order).
/// </summary>
public sealed record CoUpOrderInput(CoUpOrderKind Kind, long? PlayerId, long? TableId, string? Arrangement, string? Note);

// The page's writes (docs/THIET-KE-CO-UP.md §11, step D4), connected as backoffice_app, each one transaction with its audit line (as Chắn's page).
// The levers — a bias above 0, an order, a give percent above 0, Siêu cao thủ — are refused while public sign-up is open (the lab gate),
// audited as refused; the brakes — cancelling an order, the bias at 0, the bots' switch, a void — always go.
public sealed partial class CoUpAdmin
{
    private const string Replaced = "Thay bằng lệnh mới.";
    private const string Cancelled = "Admin huỷ lệnh.";

    /// <summary>The bias by label (above 0, a lever: the gate).</summary>
    public Task<CoUpAdminOutcome> SetBiasAsync(CoUpBiasInput bias, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bias);
        var detail = string.Create(
            CultureInfo.InvariantCulture,
            $"\"bias\":{bias.BiasPercent},\"ranks\":[{bias.RankTest},{bias.RankBot},{bias.RankVip},{bias.RankOther}]");
        return WriteAsync(
            bias.BiasPercent > 0, "coup.bias.set", detail, actorUserId, ip,
            async (connection, transaction, token) =>
            {
                await using var update = new NpgsqlCommand(
                    """
                    UPDATE game.coup_bias
                       SET bias_percent = $2, rank_test = $3, rank_bot = $4, rank_vip = $5, rank_other = $6, updated_by = $7, updated_at = now()
                     WHERE game_id = $1
                    """,
                    connection,
                    transaction);
                update.Parameters.Add(Smallint(GameId));
                update.Parameters.Add(Smallint(bias.BiasPercent));
                update.Parameters.Add(Smallint(bias.RankTest));
                update.Parameters.Add(Smallint(bias.RankBot));
                update.Parameters.Add(Smallint(bias.RankVip));
                update.Parameters.Add(Smallint(bias.RankOther));
                update.Parameters.Add(Text($"admin:{actorUsername}"));
                await update.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return new CoUpAdminOutcome(CoUpAdminResult.Ok);
            },
            cancellationToken);
    }

    /// <summary>The bots' settings (a give percent above 0, or Siêu cao thủ, is a lever: the gate).</summary>
    public Task<CoUpAdminOutcome> SetBotsAsync(CoUpBotsInput bots, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bots);
        var detail = string.Create(
            CultureInfo.InvariantCulture,
            $"\"enabled\":{(bots.Enabled ? "true" : "false")},\"skill\":{bots.Skill},\"join\":[{bots.JoinMinMs},{bots.JoinMaxMs}],\"rounds\":[{bots.RoundsMin},{bots.RoundsMax}],\"rematch\":{bots.RematchPercent},\"stakeMax\":{(bots.StakeMax is { } most ? most.ToString(CultureInfo.InvariantCulture) : "null")},\"give\":{bots.GivePercent}");
        return WriteAsync(
            bots.GivePercent > 0 || bots.Skill == 4, "coup.bots.set", detail, actorUserId, ip,
            async (connection, transaction, token) =>
            {
                await using var update = new NpgsqlCommand(
                    """
                    UPDATE game.coup_bot_settings
                       SET enabled = $2, skill = $3, join_min_ms = $4, join_max_ms = $5, rounds_min = $6, rounds_max = $7, rematch_percent = $8,
                           stake_max = $9, give_percent = $10, changed_by = $11, changed_at = now()
                     WHERE game_id = $1
                    """,
                    connection,
                    transaction);
                update.Parameters.Add(Smallint(GameId));
                update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = bots.Enabled });
                update.Parameters.Add(Smallint(bots.Skill));
                update.Parameters.Add(Integer(bots.JoinMinMs));
                update.Parameters.Add(Integer(bots.JoinMaxMs));
                update.Parameters.Add(Smallint(bots.RoundsMin));
                update.Parameters.Add(Smallint(bots.RoundsMax));
                update.Parameters.Add(Smallint(bots.RematchPercent));
                update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = bots.StakeMax is { } stake ? stake : DBNull.Value });
                update.Parameters.Add(Smallint(bots.GivePercent));
                update.Parameters.Add(Text($"admin:{actorUsername}"));
                await update.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return new CoUpAdminOutcome(CoUpAdminResult.Ok);
            },
            cancellationToken);
    }

    /// <summary>An arrangement order (a lever), replacing the player's — or the table's — pending one.</summary>
    public Task<CoUpAdminOutcome> OrderAsync(CoUpOrderInput order, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        var exact = order.Kind == CoUpOrderKind.Exact;
        var detail = string.Create(
            CultureInfo.InvariantCulture,
            $"\"kind\":{(short)order.Kind},\"player\":{(order.PlayerId is { } p ? p.ToString(CultureInfo.InvariantCulture) : "null")},\"table\":{(order.TableId is { } t ? t.ToString(CultureInfo.InvariantCulture) : "null")}");
        if (exact ? order.TableId is null || !Valid(order.Arrangement) : order.PlayerId is null || order.Kind is not (CoUpOrderKind.Strong or CoUpOrderKind.Weak))
        {
            return Task.FromResult(new CoUpAdminOutcome(CoUpAdminResult.OutOfBounds));
        }

        return WriteAsync(
            true, "coup.order.set", detail, actorUserId, ip,
            async (connection, transaction, token) =>
            {
                await using (var replace = new NpgsqlCommand(
                    exact
                        ? "UPDATE game.coup_arrangement_order SET status = 3, reason = $3 WHERE game_id = $1 AND table_id = $2 AND status = 1"
                        : "UPDATE game.coup_arrangement_order SET status = 3, reason = $3 WHERE game_id = $1 AND player_id = $2 AND status = 1",
                    connection,
                    transaction))
                {
                    replace.Parameters.Add(Smallint(GameId));
                    replace.Parameters.Add(Bigint(exact ? order.TableId!.Value : order.PlayerId!.Value));
                    replace.Parameters.Add(Text(Replaced));
                    await replace.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                await using var insert = new NpgsqlCommand(
                    """
                    INSERT INTO game.coup_arrangement_order (game_id, kind, player_id, table_id, arrangement, created_by, note)
                    VALUES ($1, $2, $3, $4, $5, $6, $7)
                    RETURNING id
                    """,
                    connection,
                    transaction);
                insert.Parameters.Add(Smallint(GameId));
                insert.Parameters.Add(Smallint((short)order.Kind));
                insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = exact ? DBNull.Value : order.PlayerId!.Value });
                insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = exact ? order.TableId!.Value : DBNull.Value });
                insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = exact ? order.Arrangement! : DBNull.Value });
                insert.Parameters.Add(Text($"admin:{actorUsername}"));
                insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)order.Note ?? DBNull.Value });
                return new CoUpAdminOutcome(CoUpAdminResult.Ok, (long)(await insert.ExecuteScalarAsync(token).ConfigureAwait(false))!);
            },
            cancellationToken);
    }

    /// <summary>Cancels a pending order: a brake, whether sign-up is open or not. False when it was not pending.</summary>
    public async Task<bool> CancelOrderAsync(long orderId, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int cancelled;
        await using (var command = new NpgsqlCommand(
            "UPDATE game.coup_arrangement_order SET status = 3, reason = $3 WHERE id = $1 AND game_id = $2 AND status = 1", connection, transaction))
        {
            command.Parameters.Add(Bigint(orderId));
            command.Parameters.Add(Smallint(GameId));
            command.Parameters.Add(Text(Cancelled));
            cancelled = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "coup.order.cancel", $"game:{GameId}",
                string.Create(CultureInfo.InvariantCulture, $"{{\"order\":{orderId}}}"), ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>
    /// Asks the host that drives the tables to void a round being played (Q22: any live round): both players get their ten stakes back. A
    /// brake: it goes whether sign-up is open or not. Asking again for the same round while the first waits changes nothing.
    /// </summary>
    public async Task<CoUpAdminOutcome> VoidRoundAsync(long roundId, string? note, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (await ReadAsync("SELECT game.coup_admin_round($1, $2)::text", null, roundId, cancellationToken).ConfigureAwait(false) is not { } round
            || round["status"]!.GetValue<short>() is not ((short)CoUpRoundStatus.Playing or (short)CoUpRoundStatus.Ended))
        {
            return new CoUpAdminOutcome(CoUpAdminResult.NotLive);
        }

        var detail = string.Create(CultureInfo.InvariantCulture, $"\"round\":{roundId}");
        return await WriteAsync(
                false, "coup.void.ask", detail, actorUserId, ip,
                async (connection, transaction, token) =>
                {
                    await using var insert = new NpgsqlCommand(
                        """
                        INSERT INTO game.coup_void_order (game_id, round_id, created_by, note) VALUES ($1, $2, $3, $4)
                        ON CONFLICT (round_id) WHERE status = 1 DO NOTHING
                        RETURNING id
                        """,
                        connection,
                        transaction);
                    insert.Parameters.Add(Smallint(GameId));
                    insert.Parameters.Add(Bigint(roundId));
                    insert.Parameters.Add(Text($"admin:{actorUsername}"));
                    insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
                    return new CoUpAdminOutcome(CoUpAdminResult.Ok, await insert.ExecuteScalarAsync(token).ConfigureAwait(false) as long?);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    // The void orders the board shows: the latest twenty, the pending first.
    private async Task<JsonArray> VoidOrdersAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            """
            SELECT coalesce(jsonb_agg(jsonb_build_object('id', v.id, 'roundId', v.round_id, 'status', v.status, 'createdBy', v.created_by, 'note', v.note,
                                                         'createdAt', v.created_at, 'doneAt', v.done_at, 'reason', v.reason)
                                      ORDER BY v.status = 1 DESC, v.id DESC), '[]'::jsonb)::text
              FROM (SELECT * FROM game.coup_void_order WHERE game_id = $1 ORDER BY status = 1 DESC, id DESC LIMIT 20) AS v
            """,
            connection);
        command.Parameters.Add(Smallint(GameId));
        return JsonNode.Parse((string)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!)!.AsArray();
    }

    // An exact order's thirty digits: each side's exact set, as the rules read it (the table's CHECK holds the same).
    private static bool Valid(string? arrangement)
    {
        if (arrangement is null)
        {
            return false;
        }

        try
        {
            Arrangement.Parse(arrangement);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    // One write and its audit line, one transaction. A lever is refused while sign-up is open (audited as refused); a value the database's
    // CHECK refuses, or a player or table it does not know, changes nothing (the savepoint), and is said.
    private async Task<CoUpAdminOutcome> WriteAsync(
        bool lever,
        string action,
        string detail,
        long actorUserId,
        IPAddress? ip,
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<CoUpAdminOutcome>> write,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        if (lever && !IdentityOptions.RegistrationClosed(configuration))
        {
            await RefusedAsync(connection, transaction, action, detail, "sign_up_open", actorUserId, ip, cancellationToken).ConfigureAwait(false);
            return new CoUpAdminOutcome(CoUpAdminResult.Disabled);
        }

        await transaction.SaveAsync("write", cancellationToken).ConfigureAwait(false);
        CoUpAdminOutcome outcome;
        try
        {
            outcome = await write(connection, transaction, cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.CheckViolation or PostgresErrorCodes.ForeignKeyViolation)
        {
            await transaction.RollbackAsync("write", cancellationToken).ConfigureAwait(false);
            var result = ex.SqlState == PostgresErrorCodes.ForeignKeyViolation ? CoUpAdminResult.NotFound : CoUpAdminResult.OutOfBounds;
            await RefusedAsync(connection, transaction, action, detail, result.ToString().ToLowerInvariant(), actorUserId, ip, cancellationToken).ConfigureAwait(false);
            return new CoUpAdminOutcome(result);
        }

        var id = outcome.Id is { } written ? string.Create(CultureInfo.InvariantCulture, $",\"id\":{written}") : string.Empty;
        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, action, $"game:{GameId}", $"{{{detail}{id}}}", ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return outcome;
    }

    private static async Task RefusedAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string action, string detail, string reason, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, $"{action}.refused", $"game:{GameId}", $"{{{detail},\"reason\":\"{reason}\"}}", ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };
}

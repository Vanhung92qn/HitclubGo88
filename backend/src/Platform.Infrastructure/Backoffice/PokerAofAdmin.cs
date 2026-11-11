using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

public enum PokerAofAdminResult
{
    Ok,

    /// <summary>Public sign-up is open: the levers are off (the lab gate).</summary>
    Disabled,

    /// <summary>No such player, or a player not dealt in the hand (or folded already).</summary>
    NoPlayer,

    /// <summary>No hand of the game still acting by that id.</summary>
    NoHand,

    /// <summary>A value outside its bounds (the database's CHECK refused it; nothing changed).</summary>
    OutOfBounds,
}

/// <summary>What a write came to: the order written, when one was.</summary>
public sealed record PokerAofAdminOutcome(PokerAofAdminResult Result, long? Id = null);

/// <summary>A player's set hand: 1 the strongest, 2 the weakest of many deals, 3 the two cards named (Games.Poker.Card codes).</summary>
public sealed record PokerHoleOrderInput(long PlayerId, short Wish, short[]? Named, string? Note);

/// <summary>The bots' settings as the admin writes them (<c>game.poker_bot_settings</c>, V312, bounded there).</summary>
public sealed record PokerBotSettingsInput(
    bool Enabled, short Skill, short WaitingPerGroup, int JoinMinMs, int JoinMaxMs, int ThinkMinMs, int ThinkMaxMs, short HandsMin, short HandsMax);

/// <summary>
/// The admin panel's Poker AOF page (gid 426; docs/THIET-KE-POKER-AOF.md §11), connected as backoffice_app: the board (V313's
/// game.poker_admin_table — every open table and its hand with every hole, the orders, the last hands, the business day), the bias by label,
/// a player's set hand, a hand's set winner (game.admin_order_poker_winner) and their cancelling, the bots' settings. The levers are refused
/// while public sign-up is open (the lab gate) — cancelling one, turning the bias to 0 and the bots' settings are not levers and always go.
/// Every write, and every refusal of the gate, writes an audit.event row in its transaction.
/// </summary>
public sealed class PokerAofAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>The client's gid: Poker AOF, the family's cc30 version.</summary>
    public const short GameId = 426;

    private const string Replaced = "Thay bằng lệnh mới.";
    private const string Cancelled = "Admin huỷ lệnh.";

    /// <summary>The board, its business day from <paramref name="since"/> (the day's start, from the business calendar).</summary>
    public async Task<string> BoardAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.poker_admin_table($1, $2)::text", connection);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since.ToUniversalTime() });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("game.poker_admin_table answered NULL.");
    }

    /// <summary>
    /// The business day from <paramref name="since"/> (V314's game.poker_admin_day): totals, each level, the players, a ten-minute series —
    /// read every 15 s by the page, apart from the board.
    /// </summary>
    public async Task<string> DayAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.poker_admin_day($1, $2)::text", connection);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since.ToUniversalTime() });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("game.poker_admin_day answered NULL.");
    }

    /// <summary>The bias: in <paramref name="percent"/> of the deals, the strongest holes to the highest ranks. Above 0, a lever (the gate).</summary>
    public async Task<PokerAofAdminOutcome> SetBiasAsync(
        short percent, short rankTest, short rankBot, short rankVip, short rankOther, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        var detail = string.Create(
            CultureInfo.InvariantCulture, $"\"percent\":{percent},\"ranks\":[{rankTest},{rankBot},{rankVip},{rankOther}]");
        return await WriteAsync(
            percent > 0, "pokeraof.bias.set", detail, actorUserId, ip,
            async (connection, transaction, token) =>
            {
                await using var update = new NpgsqlCommand(
                    """
                    UPDATE game.poker_deal_bias
                       SET percent = $2, rank_test = $3, rank_bot = $4, rank_vip = $5, rank_other = $6, updated_by = $7, updated_at = now()
                     WHERE game_id = $1
                    """,
                    connection,
                    transaction);
                update.Parameters.Add(Smallint(GameId));
                update.Parameters.Add(Smallint(percent));
                update.Parameters.Add(Smallint(rankTest));
                update.Parameters.Add(Smallint(rankBot));
                update.Parameters.Add(Smallint(rankVip));
                update.Parameters.Add(Smallint(rankOther));
                update.Parameters.Add(Text($"admin:{actorUsername}"));
                await update.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return new PokerAofAdminOutcome(PokerAofAdminResult.Ok);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A player's set hand for its next deal of the game, replacing its pending one.</summary>
    public async Task<PokerAofAdminOutcome> OrderHoleAsync(PokerHoleOrderInput order, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        var named = order.Named is { } cards ? $"[{string.Join(',', cards.Select(c => c.ToString(CultureInfo.InvariantCulture)))}]" : "null";
        var detail = string.Create(CultureInfo.InvariantCulture, $"\"player\":{order.PlayerId},\"wish\":{order.Wish},\"named\":{named}");
        return await WriteAsync(
            true, "pokeraof.hole.set", detail, actorUserId, ip,
            async (connection, transaction, token) =>
            {
                await using (var replace = new NpgsqlCommand(
                    "UPDATE game.poker_hole_order SET status = 3, reason = $3 WHERE game_id = $1 AND player_id = $2 AND status = 1", connection, transaction))
                {
                    replace.Parameters.Add(Smallint(GameId));
                    replace.Parameters.Add(Bigint(order.PlayerId));
                    replace.Parameters.Add(Text(Replaced));
                    await replace.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                await using var insert = new NpgsqlCommand(
                    "INSERT INTO game.poker_hole_order (game_id, player_id, wish, named, created_by, note) VALUES ($1, $2, $3, $4, $5, $6) RETURNING id",
                    connection,
                    transaction);
                insert.Parameters.Add(Smallint(GameId));
                insert.Parameters.Add(Bigint(order.PlayerId));
                insert.Parameters.Add(Smallint(order.Wish));
                insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = (object?)order.Named ?? DBNull.Value });
                insert.Parameters.Add(Text($"admin:{actorUsername}"));
                insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)order.Note ?? DBNull.Value });
                return new PokerAofAdminOutcome(PokerAofAdminResult.Ok, (long)(await insert.ExecuteScalarAsync(token).ConfigureAwait(false))!);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A hand's set winner, for a hand still acting and a player in it (game.admin_order_poker_winner), replacing its pending one.</summary>
    public async Task<PokerAofAdminOutcome> OrderWinnerAsync(
        long handId, long playerId, string? note, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        var detail = string.Create(CultureInfo.InvariantCulture, $"\"hand\":{handId},\"player\":{playerId}");
        return await WriteAsync(
            true, "pokeraof.winner.set", detail, actorUserId, ip,
            async (connection, transaction, token) =>
            {
                await using var set = new NpgsqlCommand("SELECT game.admin_order_poker_winner($1, $2, $3, $4, $5)::text", connection, transaction);
                set.Parameters.Add(Smallint(GameId));
                set.Parameters.Add(Bigint(handId));
                set.Parameters.Add(Bigint(playerId));
                set.Parameters.Add(Text($"admin:{actorUsername}"));
                set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
                var text = (string?)await set.ExecuteScalarAsync(token).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("game.admin_order_poker_winner answered NULL.");
                using var answer = JsonDocument.Parse(text);
                if (answer.RootElement.TryGetProperty("refused", out var refused))
                {
                    return new PokerAofAdminOutcome(refused.GetString() == "player" ? PokerAofAdminResult.NoPlayer : PokerAofAdminResult.NoHand);
                }

                return new PokerAofAdminOutcome(PokerAofAdminResult.Ok, answer.RootElement.GetProperty("id").GetInt64());
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Cancels a pending set hand: a brake, whether sign-up is open or not.</summary>
    public Task<bool> CancelHoleAsync(long orderId, long actorUserId, IPAddress? ip, CancellationToken cancellationToken) =>
        CancelAsync("UPDATE game.poker_hole_order SET status = 3, reason = $2 WHERE id = $1 AND game_id = 426 AND status = 1", orderId, "pokeraof.hole.cancel", actorUserId, ip, cancellationToken);

    /// <summary>Cancels a pending set winner: a brake, whether sign-up is open or not.</summary>
    public Task<bool> CancelWinnerAsync(long orderId, long actorUserId, IPAddress? ip, CancellationToken cancellationToken) =>
        CancelAsync("UPDATE game.poker_winner_order SET status = 3, reason = $2 WHERE id = $1 AND status = 1", orderId, "pokeraof.winner.cancel", actorUserId, ip, cancellationToken);

    /// <summary>The bots' settings: not a lever, whether sign-up is open or not.</summary>
    public async Task<PokerAofAdminOutcome> SetBotsAsync(PokerBotSettingsInput bots, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bots);
        var detail = JsonSerializer.Serialize(bots)[1..^1];
        return await WriteAsync(
            false, "pokeraof.bots.set", detail, actorUserId, ip,
            async (connection, transaction, token) =>
            {
                await using var update = new NpgsqlCommand(
                    """
                    UPDATE game.poker_bot_settings
                       SET enabled = $2, skill = $3, waiting_per_group = $4, join_min_ms = $5, join_max_ms = $6, think_min_ms = $7, think_max_ms = $8,
                           hands_min = $9, hands_max = $10, changed_by = $11, changed_at = now()
                     WHERE game_id = $1
                    """,
                    connection,
                    transaction);
                update.Parameters.Add(Smallint(GameId));
                update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = bots.Enabled });
                update.Parameters.Add(Smallint(bots.Skill));
                update.Parameters.Add(Smallint(bots.WaitingPerGroup));
                update.Parameters.Add(Integer(bots.JoinMinMs));
                update.Parameters.Add(Integer(bots.JoinMaxMs));
                update.Parameters.Add(Integer(bots.ThinkMinMs));
                update.Parameters.Add(Integer(bots.ThinkMaxMs));
                update.Parameters.Add(Smallint(bots.HandsMin));
                update.Parameters.Add(Smallint(bots.HandsMax));
                update.Parameters.Add(Text($"admin:{actorUsername}"));
                await update.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return new PokerAofAdminOutcome(PokerAofAdminResult.Ok);
            },
            cancellationToken).ConfigureAwait(false);
    }

    // One write and its audit line, one transaction. A lever is refused while sign-up is open (audited as refused); a value the database's
    // CHECK refuses, or a player it does not know, changes nothing (the savepoint), and is said.
    private async Task<PokerAofAdminOutcome> WriteAsync(
        bool lever,
        string action,
        string detail,
        long actorUserId,
        IPAddress? ip,
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<PokerAofAdminOutcome>> write,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        if (lever && !IdentityOptions.RegistrationClosed(configuration))
        {
            await RefusedAsync(connection, transaction, action, detail, "sign_up_open", actorUserId, ip, cancellationToken).ConfigureAwait(false);
            return new PokerAofAdminOutcome(PokerAofAdminResult.Disabled);
        }

        await transaction.SaveAsync("write", cancellationToken).ConfigureAwait(false);
        PokerAofAdminOutcome outcome;
        try
        {
            outcome = await write(connection, transaction, cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.CheckViolation or PostgresErrorCodes.ForeignKeyViolation)
        {
            await transaction.RollbackAsync("write", cancellationToken).ConfigureAwait(false);
            var result = ex.SqlState == PostgresErrorCodes.ForeignKeyViolation ? PokerAofAdminResult.NoPlayer : PokerAofAdminResult.OutOfBounds;
            await RefusedAsync(connection, transaction, action, detail, result.ToString().ToLowerInvariant(), actorUserId, ip, cancellationToken).ConfigureAwait(false);
            return new PokerAofAdminOutcome(result);
        }

        if (outcome.Result != PokerAofAdminResult.Ok)
        {
            await RefusedAsync(connection, transaction, action, detail, outcome.Result.ToString().ToLowerInvariant(), actorUserId, ip, cancellationToken).ConfigureAwait(false);
            return outcome;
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

    private async Task<bool> CancelAsync(string statement, long orderId, string action, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int cancelled;
        await using (var command = new NpgsqlCommand(statement, connection, transaction))
        {
            command.Parameters.Add(Bigint(orderId));
            command.Parameters.Add(Text(Cancelled));
            cancelled = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, action, $"game:{GameId}",
                string.Create(CultureInfo.InvariantCulture, $"{{\"order\":{orderId}}}"), ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };
}

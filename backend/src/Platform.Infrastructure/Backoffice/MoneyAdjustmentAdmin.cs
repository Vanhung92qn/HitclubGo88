using System.Net;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.MoneyAdjustments;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What an admin's money adjustment order came to at the admin host.</summary>
public enum MoneyAdjustmentOrderResult
{
    /// <summary>The order is written (or was, by the same request with the same content): the worker carries it out.</summary>
    Ordered,

    /// <summary>No such player.</summary>
    NotFound,

    /// <summary>The player is not a person (a bot, a crowd name): the owner's rule, 2026-11-22.</summary>
    NotAPerson,

    /// <summary>The request id is an order already, with another content (CLAUDE.md rule 3): nothing written.</summary>
    Conflict,
}

/// <summary>An order's result and, when written, its id — the page then asks the order until the worker answered it.</summary>
public sealed record MoneyAdjustmentOrdered(MoneyAdjustmentOrderResult Result, long? OrderId);

/// <summary>
/// The admin's money adjustments of a person's main account (V475; docs/THIET-KE-NAP-RUT.md §2), connected as backoffice_app: the
/// order written through <c>game.admin_order_money_adjust</c> (SECURITY DEFINER, money_adjuster) with its audit row, in one
/// transaction; the orders read through <c>game.admin_money_adjust_list</c> (admin_board_reader). The admin host moves no coin:
/// the worker carries the order out (<see cref="MoneyAdjustmentStore"/>), and the page asks the order until it is answered.
/// </summary>
public sealed class MoneyAdjustmentAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>The longest reason (V475's ck_admin_money_adjust_reason).</summary>
    public const int MaxReasonLength = 200;

    /// <summary>Orders a page of the list shows at the most (the read function's own bound).</summary>
    public const int MaxPageSize = 200;

    /// <summary>
    /// Orders <paramref name="amount"/> coins added to (positive) or taken from (negative) the person's main account. The same
    /// <paramref name="requestId"/> with the same content is the same order; with another content, <see cref="MoneyAdjustmentOrderResult.Conflict"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The amount is 0 or beyond the bound, or the reason is empty or too long: the caller's checks.</exception>
    public async Task<MoneyAdjustmentOrdered> OrderAsync(
        Guid requestId,
        long playerId,
        long amount,
        string reason,
        long actorUserId,
        string actorUsername,
        IPAddress? ip,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reason);
        ArgumentNullException.ThrowIfNull(actorUsername);
        if (amount == 0 || amount is > MoneyAdjustmentStore.MostAmount or < -MoneyAdjustmentStore.MostAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "An adjustment moves 1 to 1.000.000.000.000 coins either way.");
        }

        if (reason.Length is 0 or > MaxReasonLength)
        {
            throw new ArgumentException("A reason has 1 to 200 characters.", nameof(reason));
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var who = new NpgsqlCommand("SELECT p.kind FROM identity.player AS p WHERE p.id = $1", connection, transaction))
        {
            who.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
            switch (await who.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))
            {
                case null or DBNull:
                    return new MoneyAdjustmentOrdered(MoneyAdjustmentOrderResult.NotFound, null);
                case short kind when kind != MoneyAdjustmentStore.PersonKind:
                    return new MoneyAdjustmentOrdered(MoneyAdjustmentOrderResult.NotAPerson, null);
            }
        }

        long orderId;
        await using (var order = new NpgsqlCommand("SELECT game.admin_order_money_adjust($1, $2, $3, $4, $5)", connection, transaction))
        {
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = requestId });
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = amount });
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = reason });
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = "admin:" + actorUsername });
            try
            {
                orderId = (long)(await order.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
            }
            catch (PostgresException ex) when (ex.SqlState == "ADJ01")
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return new MoneyAdjustmentOrdered(MoneyAdjustmentOrderResult.Conflict, null);
            }
        }

        var detail = JsonSerializer.Serialize(new { orderId, requestId, amount, reason });
        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "player.money.adjust", "player:" + playerId, detail, ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new MoneyAdjustmentOrdered(MoneyAdjustmentOrderResult.Ordered, orderId);
    }

    /// <summary>
    /// The newest orders, as JSON (an array, newest first): of one player, or the one order <paramref name="orderId"/>, or all;
    /// <paramref name="before"/> pages back by id.
    /// </summary>
    public async Task<string> ListAsync(long? playerId, long? orderId, long? before, int limit, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.admin_money_adjust_list($1, $2, $3, $4)::text", connection);
        command.Parameters.Add(Nullable(playerId));
        command.Parameters.Add(Nullable(orderId));
        command.Parameters.Add(Nullable(before));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = Math.Clamp(limit, 1, MaxPageSize) });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "[]";
    }

    private static NpgsqlParameter Nullable(long? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value.HasValue ? value.Value : DBNull.Value };
}

using System.Globalization;
using System.Net;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What an admin's order to move the promotion budget came to at the admin host.</summary>
public enum PromoBudgetOrderResult
{
    /// <summary>The move is written (or was, by the same request id with the same content): the worker carries it out.</summary>
    Ordered,

    /// <summary>The request id is a move already, with another amount or note (CLAUDE.md rule 3): nothing written.</summary>
    Conflict,

    /// <summary>
    /// Another request of the same id is being written right now and this one cannot read it yet: nothing is written HERE, and the same
    /// request id sent again tells. Never a new id — that would be a second move.
    /// </summary>
    NotKnown,
}

/// <summary>An order's result and, when it is written, the move's id — the page then asks the move until the worker answered it.</summary>
public sealed record PromoBudgetOrdered(PromoBudgetOrderResult Result, long? MoveId);

/// <summary>
/// The promotion budget at the admin panel ("Quỹ khuyến mãi", ticket 06 item 3; V842 over V775), connected as backoffice_app.
/// <list type="bullet">
/// <item>The admin host moves NO coin, as it moves none for a player's adjustment (V475): it writes the move's four columns — the key,
///   the amount, who asked and the note — with its audit row in ONE transaction, and the worker's pass (PromoBudgetService) carries it
///   out. backoffice_app holds INSERT on those columns alone, so the page can never say a move is done.</item>
/// <item>The key is the page's own request id, one a form: sent twice (a double click, a browser that sent it again) the UNIQUE of
///   request_key makes the second the same move, and the coins move once. With another amount or note the same id is a
///   <see cref="PromoBudgetOrderResult.Conflict"/> and nothing is written.</item>
/// <item>The reads — what the budget holds, what the quests have been paid, the moves — are admin_board_reader's functions.</item>
/// </list>
/// </summary>
public sealed class PromoBudgetAdmin(NpgsqlDataSource dataSource, BusinessCalendar calendar, TimeProvider time)
{
    /// <summary>The longest note (V775's ck_promo_budget_move_note).</summary>
    public const int MaxNoteLength = 500;

    /// <summary>Moves a page of the list shows at the most (the read function's own bound).</summary>
    public const int MostMoves = 200;

    /// <summary>The move's key for a page's request id: the id alone, so the same form sent twice is one move.</summary>
    public static string KeyOf(Guid requestId) =>
        string.Create(CultureInfo.InvariantCulture, $"admin-{requestId:N}");

    /// <summary>What the page shows at the top, as JSON: the budget, what the quests have been paid, the moves still waiting.</summary>
    public async Task<string> BoardAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT lobby.admin_promo_budget($1)::text", connection);
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.TimestampTz,
            Value = calendar.StartOf(AdminDays.Today(calendar, time)).ToUniversalTime(),
        });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The promotion budget's board read nothing.");
    }

    /// <summary>
    /// The moves, newest first, as JSON: one page of <paramref name="limit"/> from before move <paramref name="before"/> (null: the newest).
    /// </summary>
    public async Task<string> MovesAsync(long? before, int limit, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT lobby.admin_promo_budget_moves($1, $2)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = before is { } id ? id : DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = Math.Clamp(limit, 1, MostMoves) });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "[]";
    }

    /// <summary>One move as JSON, for the page to ask again until the worker has answered it; null when there is no such move.</summary>
    public async Task<string?> MoveAsync(long moveId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT lobby.admin_promo_budget_move($1)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = moveId });
        // No such move: the function answers NULL, which comes back as DBNull — not a string to cast.
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    /// <summary>
    /// Orders <paramref name="amount"/> coins into the budget (positive) or back out of it (negative). The same
    /// <paramref name="requestId"/> with the same content is the same move; with another content,
    /// <see cref="PromoBudgetOrderResult.Conflict"/>.
    /// </summary>
    /// <exception cref="ArgumentException">An amount or note the move's table refuses: nothing written.</exception>
    public async Task<PromoBudgetOrdered> OrderAsync(
        Guid requestId,
        long amount,
        string note,
        long actorUserId,
        string actorUsername,
        IPAddress? ip,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(note);
        ArgumentNullException.ThrowIfNull(actorUsername);
        if (requestId == Guid.Empty)
        {
            throw new ArgumentException("A request id of its own, one a form.", nameof(requestId));
        }

        // A range, not Math.Abs: long.MinValue has no absolute value and would throw.
        if (amount == 0 || amount > MoneyLimits.MaxAbsoluteAmount || amount < -MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "A move is 1 to 9.007.199.254.740.991 coins either way.");
        }

        if (note.Trim().Length is 0 or > MaxNoteLength)
        {
            throw new ArgumentException("A note has 1 to 500 characters.", nameof(note));
        }

        var key = KeyOf(requestId);
        var requestedBy = "admin:" + actorUsername;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        long moveId;
        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO lobby.promo_budget_move (request_key, amount, requested_by, note) VALUES ($1, $2, $3, $4)
            ON CONFLICT DO NOTHING
            RETURNING id
            """,
            connection,
            transaction))
        {
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = key });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = amount });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = requestedBy });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = note });
            switch (await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))
            {
                case long written:
                    moveId = written;
                    break;
                default:
                    // The key is written already: the same content is the same move (its id, no second audit row), another content a
                    // conflict. Nothing of this transaction is kept either way.
                    var already = await AlreadyAsync(connection, transaction, key, amount, requestedBy, note, cancellationToken).ConfigureAwait(false);
                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    return already;
            }
        }

        var detail = JsonSerializer.Serialize(new { moveId, requestId, amount, note });
        await BackofficeAudit
            .WriteAsync(connection, transaction, actorUserId, "lobby.promo_budget.move", "promo-budget-move:" + moveId, detail, ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new PromoBudgetOrdered(PromoBudgetOrderResult.Ordered, moveId);
    }

    // The move the key names, when this request did not write it: the same content is the same move; another content is a conflict; and
    // a row this transaction cannot read yet (another request of the same id, still open) is not known — the same id again tells.
    private static async Task<PromoBudgetOrdered> AlreadyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string key,
        long amount,
        string requestedBy,
        string note,
        CancellationToken cancellationToken)
    {
        await using var read = new NpgsqlCommand(
            "SELECT m.id, m.amount = $2 AND m.requested_by = $3 AND m.note = $4 FROM lobby.promo_budget_move AS m WHERE m.request_key = $1",
            connection,
            transaction);
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = key });
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = amount });
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = requestedBy });
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = note });
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return new PromoBudgetOrdered(PromoBudgetOrderResult.NotKnown, null);
        }

        return reader.GetBoolean(1)
            ? new PromoBudgetOrdered(PromoBudgetOrderResult.Ordered, reader.GetInt64(0))
            : new PromoBudgetOrdered(PromoBudgetOrderResult.Conflict, null);
    }
}

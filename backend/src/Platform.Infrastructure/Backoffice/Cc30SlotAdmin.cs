using System.Data;
using System.Net;
using System.Text.Json;
using Games.Slots;
using Games.Slots.Cc30;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// The cc30 slot family's panel on the mini slots' page, connected as backoffice_app (docs/THIET-KE-SLOT-CC30.md §9, Q6): a game's
/// board, its auto-lose, and an order for a player's next paid spin. Levers change a paid spin's outcome, never how it is booked
/// (Cc30SlotSessionStore), and only while public sign-up is closed (docs/TINH-NANG-CHO-PHEP.md). Every write and refusal leaves an
/// audit.event row in the same transaction, as the mini slots' (<see cref="SlotAdmin"/>).
/// </summary>
public sealed class Cc30SlotAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>Someone stepped within this long of the board's moment: they are playing now (the panel's "Đang chơi").</summary>
    public static readonly TimeSpan PlayingWithin = TimeSpan.FromMinutes(5);

    /// <summary>How many sessions one read of <see cref="StepsAsync"/> answers for; the board lists thirty (V963).</summary>
    public const int MostSessions = 30;

    /// <summary>How many steps of a session one read of <see cref="StepsAsync"/> answers with; a Witcher session runs to ten (V963).</summary>
    public const int MostSteps = 16;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>
    /// The board of a game over the business days [<paramref name="from"/>, <paramref name="to"/>] at <paramref name="now"/>, one JSON
    /// document: <c>{now, today, virtualOn, board}</c>, the board as game.admin_cc30_slot_board tells it (V282), with the game's virtual
    /// jackpot history's switch (V1129; written by <see cref="SlotAdmin.SetVirtualBoardAsync"/>) read in the same statement.
    /// </summary>
    public async Task<string> BoardAsync(short gameId, DateTimeOffset now, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(to, from);
        var days = new DateOnly[to.DayNumber - from.DayNumber + 1];
        var since = new DateTimeOffset[days.Length];
        var until = new DateTimeOffset[days.Length];
        for (var i = 0; i < days.Length; i++)
        {
            days[i] = from.AddDays(i);
            since[i] = Calendar.StartOf(days[i]).ToUniversalTime();
            until[i] = Calendar.StartOf(days[i].AddDays(1)).ToUniversalTime();
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            """
            SELECT jsonb_build_object(
                       'now', $1::timestamptz,
                       'today', $2::date,
                       'virtualOn', game.admin_slot_virtual_board($3),
                       'board', game.admin_cc30_slot_board($3, $4, $5, $6, $7::date[], $8::timestamptz[], $9::timestamptz[]))::text
            """,
            connection);
        command.Parameters.Add(Instant(now.ToUniversalTime()));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = Calendar.BusinessDayOf(now) });
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Instant(since[0]));
        command.Parameters.Add(Instant(until[^1]));
        command.Parameters.Add(Instant((now - PlayingWithin).ToUniversalTime()));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Date, Value = days });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, Value = since });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, Value = until });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>
    /// The levers of the versions <paramref name="gameIds"/> name, one JSON array (V962): each one's switch, auto-lose, how many
    /// orders wait and what its pools hold. The list the family's page and the Auto thua page open with; a board is read for one
    /// game at a time.
    /// </summary>
    public async Task<string> LeversAsync(IReadOnlyList<short> gameIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gameIds);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.admin_cc30_slot_levers($1)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = gameIds.ToArray() });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "[]";
    }

    /// <summary>
    /// The steps of the sessions <paramref name="sessionIds"/> names, one JSON array (V963): what the page reads the grids back
    /// from. Bounded on both sides - the first thirty ids, <paramref name="steps"/> steps of a session and never more than sixteen -
    /// and an open session's steps come without what the player has not seen.
    /// </summary>
    /// <param name="steps">How many steps of a session to read, from its first; raised to 1 and lowered to 16.</param>
    public async Task<string> StepsAsync(short gameId, IReadOnlyList<long> sessionIds, int steps, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionIds);
        if (sessionIds.Count == 0)
        {
            return "[]";
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.admin_cc30_slot_steps($1, $2, $3)::text", connection);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = sessionIds.Take(MostSessions).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = Math.Clamp(steps, 1, MostSteps) });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "[]";
    }

    /// <summary>Parts of ten thousand of a game's paid spins drawn again until they open nothing; 0 for none.</summary>
    public async Task<SlotOrderResult> SetAutoLoseAsync(short gameId, int bp, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (Cc30Slots.Of(gameId) is null || bp is < 0 or > PayRates.Scale)
        {
            return SlotOrderResult.Refused;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await AuditAsync(connection, transaction, actorUserId, "cc30slot.autolose.refused", gameId, JsonSerializer.Serialize(new { bp, reason = "sign_up_open" }), ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return SlotOrderResult.Disabled;
        }

        await using (var set = new NpgsqlCommand("SELECT game.admin_set_cc30_slot_auto_lose($1, $2, $3)", connection, transaction))
        {
            set.Parameters.Add(Smallint(gameId));
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = bp });
            set.Parameters.Add(Text($"admin:{actorUsername}"));
            await set.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await AuditAsync(connection, transaction, actorUserId, "cc30slot.autolose.set", gameId, JsonSerializer.Serialize(new { bp }), ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return SlotOrderResult.Ok;
    }

    /// <summary>
    /// Orders a player's next paid spin of a game: an order kind of the version, with the tier a kind names. Replaces the one waiting.
    /// Refused for a kind the version has no bet to lay at (<see cref="ICc30Slot.Fits"/> at none of its bets): an order that waits for
    /// a spin it can never fit would wait forever.
    /// </summary>
    public async Task<SlotOrderResult> OrderAsync(
        short gameId, string username, short kind, short? tier, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        if (Cc30Slots.Of(gameId) is not { } slot || !CanLay(slot, new Cc30SlotOrder(kind, tier is { } t ? (JackpotTier)t : null)))
        {
            return SlotOrderResult.Refused;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        var detail = JsonSerializer.Serialize(new { username, kind, tier });
        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await AuditAsync(connection, transaction, actorUserId, "cc30slot.order.refused", gameId, detail, ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return SlotOrderResult.Disabled;
        }

        object? placed;
        await using (var order = new NpgsqlCommand("SELECT game.admin_order_cc30_slot_spin($1, $2, $3, $4, $5)", connection, transaction))
        {
            order.Parameters.Add(Smallint(gameId));
            order.Parameters.Add(Text(username));
            order.Parameters.Add(Smallint(kind));
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = tier is { } named ? named : DBNull.Value });
            order.Parameters.Add(Text($"admin:{actorUsername}"));
            placed = await order.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        }

        await AuditAsync(connection, transaction, actorUserId, placed is long ? "cc30slot.order.set" : "cc30slot.order.refused", gameId, detail, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return placed is long ? SlotOrderResult.Ok : SlotOrderResult.NoSuchPlayer;
    }

    /// <summary>Cancels what waits for a player's next paid spin of a game: false when nothing did.</summary>
    public async Task<bool> CancelOrderAsync(short gameId, string username, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int cancelled;
        await using (var cancel = new NpgsqlCommand("SELECT game.admin_cancel_cc30_slot_orders($1, $2)", connection, transaction))
        {
            cancel.Parameters.Add(Smallint(gameId));
            cancel.Parameters.Add(Text(username));
            cancelled = (int)(await cancel.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        if (cancelled > 0)
        {
            await AuditAsync(connection, transaction, actorUserId, "cc30slot.order.cancel", gameId, JsonSerializer.Serialize(new { username }), ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>Whether some bet of the version takes the order: its kind is one of the version's, its tier one the bet can pop.</summary>
    private static bool CanLay(ICc30Slot slot, Cc30SlotOrder order) => slot.Bets.All.Any(bet => slot.Fits(order, bet));

    private static Task AuditAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long actorUserId, string action, short gameId, string detail, IPAddress? ip, CancellationToken cancellationToken) =>
        BackofficeAudit.WriteAsync(connection, transaction, actorUserId, action, $"game:{gameId}", detail, ip, cancellationToken);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Instant(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };
}

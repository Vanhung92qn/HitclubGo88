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

public enum SlotOrderResult
{
    Ok,

    /// <summary>Public sign-up is open: the lab gate of every lever (docs/TINH-NANG-CHO-PHEP.md is about a private sandbox).</summary>
    Disabled,

    /// <summary>The game is no mini slot, or the symbols are none it can show.</summary>
    Refused,

    NoSuchPlayer,
}

/// <summary>
/// The admin panel's slot page, connected as backoffice_app (docs/THIET-KE-MINI-SLOT.md §8, docs/THIET-KE-SLOT-LON.md §9): the board,
/// a game's auto-lose, a big slot's X2 lose lever and an order for a player's next spin. Levers change a spin's or a pick's outcome,
/// never how it is booked (SlotSpinStore, SlotGambleStore). Every write and refusal leaves an audit.event row in the same transaction.
/// </summary>
public sealed class SlotAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>A person spun within this long of the watch's moment: they are playing now (the page's "Đang chơi").</summary>
    public static readonly TimeSpan PlayingWithin = TimeSpan.FromMinutes(5);

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>
    /// The board of a game over the business days [<paramref name="from"/>, <paramref name="to"/>], one JSON document, with its virtual
    /// board's switch (<c>virtualOn</c>, V350) read in the same statement.
    /// </summary>
    public async Task<string> BoardAsync(short gameId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            "SELECT jsonb_set(game.admin_slot_board($1, $2, $3)::jsonb, '{virtualOn}', to_jsonb(game.admin_slot_virtual_board($1)))::text", connection);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Instant(Calendar.StartOf(from)));
        command.Parameters.Add(Instant(Calendar.StartOf(to.AddDays(1))));
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>
    /// The page's watch in one statement, so one snapshot (V174): every mini slot's tile, who is playing now in any of them and how
    /// their business day stands, what each game kept today, and the business days [<paramref name="from"/>, <paramref name="to"/>]
    /// of one game — of every mini slot when <paramref name="gameId"/> is null. Today is <paramref name="now"/>'s by the business
    /// calendar. Who is playing is read for every game at once: the page's tiles count them, its table shows the game it is on.
    /// </summary>
    public async Task<string> WatchAsync(short? gameId, DateTimeOffset now, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(to, from);
        var today = Calendar.BusinessDayOf(now);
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
                       'games', game.admin_slot_games(),
                       'live', game.admin_slot_live(NULL::smallint, $4::timestamptz, $5::timestamptz),
                       'todayByGame', game.admin_slot_period(NULL::smallint, ARRAY[$2::date], ARRAY[$4::timestamptz], ARRAY[$6::timestamptz]) -> 'games',
                       'period', game.admin_slot_period($3::smallint, $7::date[], $8::timestamptz[], $9::timestamptz[]))::text
            """,
            connection);
        command.Parameters.Add(Instant(now.ToUniversalTime()));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = today });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (object?)gameId ?? DBNull.Value });
        command.Parameters.Add(Instant(Calendar.StartOf(today).ToUniversalTime()));
        command.Parameters.Add(Instant((now - PlayingWithin).ToUniversalTime()));
        command.Parameters.Add(Instant(Calendar.StartOf(today.AddDays(1)).ToUniversalTime()));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Date, Value = days });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, Value = since });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, Value = until });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>Parts of ten thousand of a game's spins that draw until they pay nothing; 0 for none.</summary>
    public async Task<SlotOrderResult> SetAutoLoseAsync(short gameId, int bp, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (SlotMachines.Of(gameId) is null || bp is < 0 or > PayRates.Scale)
        {
            return SlotOrderResult.Refused;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await AuditAsync(connection, transaction, actorUserId, "slot.autolose.refused", gameId, JsonSerializer.Serialize(new { bp, reason = "sign_up_open" }), ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return SlotOrderResult.Disabled;
        }

        await using (var set = new NpgsqlCommand("SELECT game.admin_set_slot_auto_lose($1, $2, $3)", connection, transaction))
        {
            set.Parameters.Add(Smallint(gameId));
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = bp });
            set.Parameters.Add(Text($"admin:{actorUsername}"));
            await set.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await AuditAsync(connection, transaction, actorUserId, "slot.autolose.set", gameId, JsonSerializer.Serialize(new { bp }), ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return SlotOrderResult.Ok;
    }

    /// <summary>
    /// Parts of ten thousand of a big slot's X2 picks that would have won and lose instead, marked steered (docs/THIET-KE-SLOT-LON.md
    /// §9); 0 for none. Refused for a game without X2.
    /// </summary>
    public async Task<SlotOrderResult> SetGambleLoseAsync(short gameId, int bp, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (SlotMachines.Of(gameId) is not { Gamble: not null } || bp is < 0 or > PayRates.Scale)
        {
            return SlotOrderResult.Refused;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await AuditAsync(connection, transaction, actorUserId, "slot.gamblelose.refused", gameId, JsonSerializer.Serialize(new { bp, reason = "sign_up_open" }), ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return SlotOrderResult.Disabled;
        }

        await using (var set = new NpgsqlCommand("SELECT game.admin_set_slot_gamble_lose($1, $2, $3)", connection, transaction))
        {
            set.Parameters.Add(Smallint(gameId));
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = bp });
            set.Parameters.Add(Text($"admin:{actorUsername}"));
            await set.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await AuditAsync(connection, transaction, actorUserId, "slot.gamblelose.set", gameId, JsonSerializer.Serialize(new { bp }), ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return SlotOrderResult.Ok;
    }

    /// <summary>
    /// Turns a game's bots on or off (docs/THIET-KE-MINI-SLOT.md §12, docs/THIET-KE-SLOT-LON.md §19): bots of the card reserve spin
    /// it and the jackpot grows as the owner set it; a bot never pops it. A lever like the others: turning it ON is refused while
    /// public sign-up is open, and for a game no bot spins. Turning it off is the brake, and a brake is never refused (CLAUDE.md
    /// rule 16).
    /// </summary>
    public async Task<SlotOrderResult> SetBotsAsync(short gameId, bool enabled, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (SlotMachines.Of(gameId) is not { } machine || (enabled && !machine.JackpotBots))
        {
            return SlotOrderResult.Refused;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        if (enabled && !IdentityOptions.RegistrationClosed(configuration))
        {
            await AuditAsync(connection, transaction, actorUserId, "slot.bots.refused", gameId, JsonSerializer.Serialize(new { enabled, reason = "sign_up_open" }), ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return SlotOrderResult.Disabled;
        }

        await using (var set = new NpgsqlCommand("SELECT game.admin_set_slot_bots($1, $2, $3)", connection, transaction))
        {
            set.Parameters.Add(Smallint(gameId));
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = enabled });
            set.Parameters.Add(Text($"admin:{actorUsername}"));
            if (await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                throw new InvalidOperationException($"Game {gameId} is a mini slot in code and has no pools in the database.");
            }
        }

        await AuditAsync(connection, transaction, actorUserId, "slot.bots.set", gameId, JsonSerializer.Serialize(new { enabled }), ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return SlotOrderResult.Ok;
    }

    /// <summary>Whether a game has a virtual board to turn: a mini or big slot, or a version of the cc30 family with a jackpot (V1129).</summary>
    public static bool KeepsVirtualBoard(int gameId) => SlotMachines.Of(gameId) is not null || Cc30Slots.Of(gameId) is { Jackpots.Tiers.Count: > 0 };

    /// <summary>
    /// Turns a game's virtual board on or off (docs/THIET-KE-SLOT-LON.md §19, VH3): the virtual pops and big wins its jackpot history
    /// and its top show beside the real ones. A lever like the bots: turning it ON is refused while public sign-up is open; turning it
    /// off is never refused. A game with none (<see cref="KeepsVirtualBoard"/>) is refused.
    /// </summary>
    public async Task<SlotOrderResult> SetVirtualBoardAsync(short gameId, bool enabled, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (!KeepsVirtualBoard(gameId))
        {
            return SlotOrderResult.Refused;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        if (enabled && !IdentityOptions.RegistrationClosed(configuration))
        {
            await AuditAsync(connection, transaction, actorUserId, "slot.virtual.refused", gameId, JsonSerializer.Serialize(new { enabled, reason = "sign_up_open" }), ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return SlotOrderResult.Disabled;
        }

        await using (var set = new NpgsqlCommand("SELECT game.admin_set_slot_virtual_board($1, $2, $3)", connection, transaction))
        {
            set.Parameters.Add(Smallint(gameId));
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = enabled });
            set.Parameters.Add(Text($"admin:{actorUsername}"));
            if (await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                throw new InvalidOperationException($"Game {gameId} is a slot in code and has no pools in the database.");
            }
        }

        await AuditAsync(connection, transaction, actorUserId, "slot.virtual.set", gameId, JsonSerializer.Serialize(new { enabled }), ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return SlotOrderResult.Ok;
    }

    /// <summary>
    /// Orders a player's next spin of a game: these symbols, or a pop when null. Replaces the one waiting. Whether a spin's
    /// bet can read them as anything is the machine's: a pop lands on a line the spin plays, and a version that draws more than
    /// the grid an operator lays (Mèo Tài Lộc's tumble) takes the grid alone and finishes it when the spin comes.
    /// </summary>
    public async Task<SlotOrderResult> OrderAsync(
        short gameId, string username, IReadOnlyList<short>? symbols, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        if (SlotMachines.Of(gameId) is not { } machine || (symbols is not null && !machine.AcceptsOrder(symbols)))
        {
            return SlotOrderResult.Refused;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        var detail = JsonSerializer.Serialize(new { username, symbols });
        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await AuditAsync(connection, transaction, actorUserId, "slot.order.refused", gameId, detail, ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return SlotOrderResult.Disabled;
        }

        object? placed;
        await using (var order = new NpgsqlCommand("SELECT game.admin_order_slot_spin($1, $2, $3, $4)", connection, transaction))
        {
            order.Parameters.Add(Smallint(gameId));
            order.Parameters.Add(Text(username));
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = symbols is null ? DBNull.Value : symbols.ToArray() });
            order.Parameters.Add(Text($"admin:{actorUsername}"));
            placed = await order.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        }

        await AuditAsync(connection, transaction, actorUserId, placed is long ? "slot.order.set" : "slot.order.refused", gameId, detail, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return placed is long ? SlotOrderResult.Ok : SlotOrderResult.NoSuchPlayer;
    }

    /// <summary>Cancels what waits for a player's next spin of a game: false when nothing did.</summary>
    public async Task<bool> CancelOrderAsync(short gameId, string username, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int cancelled;
        await using (var cancel = new NpgsqlCommand("SELECT game.admin_cancel_slot_orders($1, $2)", connection, transaction))
        {
            cancel.Parameters.Add(Smallint(gameId));
            cancel.Parameters.Add(Text(username));
            cancelled = (int)(await cancel.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        if (cancelled > 0)
        {
            await AuditAsync(connection, transaction, actorUserId, "slot.order.cancel", gameId, JsonSerializer.Serialize(new { username }), ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    private static Task AuditAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long actorUserId, string action, short gameId, string detail, IPAddress? ip, CancellationToken cancellationToken) =>
        BackofficeAudit.WriteAsync(connection, transaction, actorUserId, action, $"game:{gameId}", detail, ip, cancellationToken);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Instant(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };
}

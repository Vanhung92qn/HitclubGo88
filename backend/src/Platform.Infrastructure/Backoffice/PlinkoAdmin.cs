using System.Data;
using System.Net;
using System.Text.Json;
using Games.Plinko;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What an operator's lever did. The same words the slots' page uses (<see cref="SlotOrderResult"/>).</summary>
public enum PlinkoOrderResult
{
    Ok,

    /// <summary>Public sign-up is open: the lab gate every lever that CHANGES an outcome passes (docs/TINH-NANG-CHO-PHEP.md).</summary>
    Disabled,

    /// <summary>No such bet level, ball count or bin; or a pop that names no pool.</summary>
    Refused,

    NoSuchPlayer,
}

/// <summary>A jackpot of one bet level: what its account holds, and the spin that last emptied it.</summary>
public sealed record PlinkoPoolLine(
    long Stake, long Amount, long Seed, int ContributionBp, long Pops, long LastPopWon, DateTimeOffset? LastPopAt, string? LastPopName);

/// <summary>
/// What a span of the game did. <paramref name="Day"/> names the business day of a day's line and is null for the whole span.
/// <paramref name="HouseNet"/> is what the house account kept: what was bet, less what went into the pools, less what the bins,
/// the wheel and the mini games paid, less what the house put back after a pop. The jackpot itself is the pool's money, so it
/// is counted in <paramref name="Paid"/> and not against the house.
/// </summary>
public sealed record PlinkoFigures(
    string? Day, long Spins, long Minis, long Players, long TotalBet, long Paid, long JackpotWon, long HouseNet);

/// <summary>One spin as the page lists it. <paramref name="Kind"/>: 1 a paid spin · 2 the mini game a won "Thử Vận May" opened.</summary>
public sealed record PlinkoSpinLine(
    long Id, short Kind, string Username, string DisplayName, bool Test, long Stake, int Balls, long TotalBet, long Paid,
    long JackpotWon, int? WheelBp, short OutcomeFrom, DateTimeOffset At);

/// <summary>An order waiting for a player's next drop.</summary>
public sealed record PlinkoOrderLine(
    long Id, string Username, string DisplayName, IReadOnlyList<short> Steps, bool Pop, long? Stake, string CreatedBy, DateTimeOffset CreatedAt);

/// <summary>A player over the span the board asked for.</summary>
public sealed record PlinkoPlayerLine(string Username, string DisplayName, bool Test, long Spins, long TotalBet, long Paid, long HouseNet);

/// <summary>
/// The admin panel's Plinko page (608), connected as backoffice_app (docs/cong/go88/HOP-DONG-PLINKO.md §15, V891 and V892): the board — the
/// switch, the auto-lose dial, the five jackpots, what the game kept over a span of business days, the newest drops, the orders
/// waiting — and the two levers: an order for a named player's next drop, and the same order made to pop one pool.
/// <para>
/// A lever changes what a drop SHOWS, never how it is booked: the spin is still one ledger transaction written by the runtime
/// (<c>PlinkoSpinStore</c>), and this role may not write <c>game.plinko_spin</c> at all. Every write and every refusal leaves an
/// <c>audit.event</c> row in the same transaction.
/// </para>
/// </summary>
public sealed class PlinkoAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    public const short GameId = PlinkoGame.GameId;

    /// <summary>How many of the newest drops the page lists, and how many players of the span.</summary>
    private const int Listed = 30;

    private const int TopPlayers = 20;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly TimeSpan Statement = TimeSpan.FromSeconds(15);

    /// <summary>Whether an order may name this bin: a distance from the middle the board has (ck_plinko_force_bins, V892).</summary>
    public static bool IsBin(int step) => step is >= Board.Middle and < Board.Steps;

    /// <summary>
    /// The page's board over the business days [<paramref name="from"/>, <paramref name="to"/>]. Read on one connection, each
    /// statement its own: nothing here decides money, so it needs no snapshot of them all.
    /// </summary>
    public async Task<PlinkoBoard> BoardAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(to, from);
        var days = new DateTime[to.DayNumber - from.DayNumber + 1];
        var since = new DateTimeOffset[days.Length];
        var until = new DateTimeOffset[days.Length];
        for (var i = 0; i < days.Length; i++)
        {
            var day = from.AddDays(i);
            days[i] = day.ToDateTime(TimeOnly.MinValue);
            since[i] = Calendar.StartOf(day).ToUniversalTime();
            until[i] = Calendar.StartOf(day.AddDays(1)).ToUniversalTime();
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var (open, autoLoseBp) = await StateAsync(connection, cancellationToken).ConfigureAwait(false);
        return new PlinkoBoard(
            open,
            autoLoseBp,
            PlinkoGame.BetLevels,
            PlinkoGame.BallCounts,
            [.. PlinkoGame.BallCounts.Select(LuckyWheel.BarThreshold)],
            Board.Steps,
            [.. Board.Multipliers],
            await PoolsAsync(connection, cancellationToken).ConfigureAwait(false),
            await PeriodAsync(connection, since[0], until[^1], cancellationToken).ConfigureAwait(false),
            await DaysAsync(connection, days, since, until, cancellationToken).ConfigureAwait(false),
            await SpinsAsync(connection, cancellationToken).ConfigureAwait(false),
            await OrdersAsync(connection, cancellationToken).ConfigureAwait(false),
            await PlayersAsync(connection, since[0], until[^1], cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Orders where every ball of <paramref name="username"/>'s next drop of the game falls, as distances from the middle bin; it
    /// replaces the one waiting. <paramref name="stake"/> names the bet level the order is for, or null for any. The order waits
    /// until that player drops exactly this many balls (at that level, where one is named): a drop of another shape leaves it
    /// waiting (<c>PlinkoSpinStore.ReadLeversAsync</c>).
    /// </summary>
    public Task<PlinkoOrderResult> OrderAsync(
        string username, IReadOnlyList<int> steps, long? stake, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return PlinkoGame.IsBallCount(steps.Count) && steps.All(IsBin) && (stake is null || PlinkoGame.IsBetLevel(stake.Value))
            ? WriteOrderAsync(username, steps, pop: false, stake, actorUserId, actorUsername, ip, cancellationToken)
            : Task.FromResult(PlinkoOrderResult.Refused);
    }

    /// <summary>
    /// Orders that <paramref name="username"/>'s next drop of <paramref name="balls"/> balls at <paramref name="stake"/> pop that
    /// level's jackpot. The jackpot lives in the mini game, which only the lucky wheel's BONUS slice opens, which only a full Spin
    /// Bonus bar earns — so the order puts every ball in the middle bin, and the bar fills as the client watches it fill
    /// (contract §14). It is an order like any other: it waits until that player drops that many balls at that level.
    /// </summary>
    public Task<PlinkoOrderResult> PopAsync(
        string username, long stake, int balls, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken) =>
        PlinkoGame.IsBetLevel(stake) && PlinkoGame.IsBallCount(balls)
            ? WriteOrderAsync(
                username, [.. Enumerable.Repeat(Board.Middle, balls)], pop: true, stake, actorUserId, actorUsername, ip, cancellationToken)
            : Task.FromResult(PlinkoOrderResult.Refused);

    /// <summary>Cancels what waits for a player's next drop: false when nothing did.</summary>
    public async Task<bool> CancelOrderAsync(string username, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        var cancelled = await CancelWaitingAsync(connection, transaction, username, cancellationToken).ConfigureAwait(false);
        if (cancelled > 0)
        {
            await AuditAsync(connection, transaction, actorUserId, "plinko.order.cancel", JsonSerializer.Serialize(new { username }), ip, cancellationToken)
                .ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>
    /// Parts of ten thousand of the game's drops whose balls are drawn only from the losing bins; 0 for none. Turning the dial UP is
    /// refused while public sign-up is open (the lab gate); turning it off is the brake, and a brake is never refused (CLAUDE.md
    /// rule 16).
    /// </summary>
    public async Task<PlinkoOrderResult> SetAutoLoseAsync(
        int bp, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (bp is < 0 or > PayRates.Scale)
        {
            return PlinkoOrderResult.Refused;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        var detail = JsonSerializer.Serialize(new { bp });
        if (bp > 0 && !IdentityOptions.RegistrationClosed(configuration))
        {
            await AuditAsync(connection, transaction, actorUserId, "plinko.autolose.refused", detail, ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return PlinkoOrderResult.Disabled;
        }

        await using (var set = new NpgsqlCommand(
            """
            INSERT INTO game.plinko_lever (game_id, auto_lose_bp, changed_by) VALUES ($1, $2, $3)
                ON CONFLICT (game_id) DO UPDATE SET auto_lose_bp = excluded.auto_lose_bp, changed_at = clock_timestamp(), changed_by = excluded.changed_by
            """,
            connection,
            transaction))
        {
            set.Parameters.Add(Smallint(GameId));
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = bp });
            set.Parameters.Add(Text($"admin:{actorUsername}"));
            await set.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await AuditAsync(connection, transaction, actorUserId, "plinko.autolose.set", detail, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return PlinkoOrderResult.Ok;
    }

    private async Task<PlinkoOrderResult> WriteOrderAsync(
        string username,
        IReadOnlyList<int> steps,
        bool pop,
        long? stake,
        long actorUserId,
        string actorUsername,
        IPAddress? ip,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        var detail = JsonSerializer.Serialize(new { username, steps, pop, stake });
        var action = pop ? "plinko.pop" : "plinko.order";
        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await AuditAsync(connection, transaction, actorUserId, $"{action}.refused", detail, ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return PlinkoOrderResult.Disabled;
        }

        // The one waiting goes first: uq_plinko_force_waiting holds one per player, and an operator's newest word is the one to keep.
        await CancelWaitingAsync(connection, transaction, username, cancellationToken).ConfigureAwait(false);
        object? placed;
        await using (var order = new NpgsqlCommand(
            """
            INSERT INTO game.plinko_force (game_id, player_id, steps, pop, stake, created_by)
            SELECT $1, p.id, $3, $4, $5, $6 FROM identity.player AS p WHERE p.username = $2
            RETURNING id
            """,
            connection,
            transaction))
        {
            order.Parameters.Add(Smallint(GameId));
            order.Parameters.Add(Text(username));
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = steps.Select(step => (short)step).ToArray() });
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = pop });
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)stake ?? DBNull.Value });
            order.Parameters.Add(Text($"admin:{actorUsername}"));
            placed = await order.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        }

        await AuditAsync(connection, transaction, actorUserId, placed is long ? $"{action}.set" : $"{action}.refused", detail, ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return placed is long ? PlinkoOrderResult.Ok : PlinkoOrderResult.NoSuchPlayer;
    }

    private static async Task<int> CancelWaitingAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string username, CancellationToken cancellationToken)
    {
        await using var cancel = new NpgsqlCommand(
            """
            UPDATE game.plinko_force AS f SET status = 3
              FROM identity.player AS p
             WHERE p.id = f.player_id AND p.username = $2 AND f.game_id = $1 AND f.status = 1
            """,
            connection,
            transaction);
        cancel.Parameters.Add(Smallint(GameId));
        cancel.Parameters.Add(Text(username));
        return await cancel.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<(bool Open, int AutoLoseBp)> StateAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT coalesce((SELECT s.open FROM game.game_switch AS s WHERE s.game_id = $1), false),
                   coalesce((SELECT l.auto_lose_bp FROM game.plinko_lever AS l WHERE l.game_id = $1), 0)
            """,
            connection) { CommandTimeout = (int)Statement.TotalSeconds };
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return (reader.GetBoolean(0), reader.GetInt32(1));
    }

    private static async Task<IReadOnlyList<PlinkoPoolLine>> PoolsAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT p.stake, greatest(coalesce(a.balance, 0), p.seed), p.seed, p.contribution_bp,
                   coalesce(c.pops, 0), coalesce(last.jackpot_won, 0), last.created_at, who.display_name
              FROM game.plinko_pool AS p
              LEFT JOIN ledger.account AS a ON a.kind = $2 AND a.owner_id = p.id
              LEFT JOIN LATERAL (SELECT count(*) AS pops FROM game.plinko_spin AS s WHERE s.pool_id = p.id AND s.jackpot_won > 0) AS c ON true
              LEFT JOIN LATERAL (SELECT s.jackpot_won, s.created_at, s.player_id FROM game.plinko_spin AS s
                                  WHERE s.pool_id = p.id AND s.jackpot_won > 0 ORDER BY s.id DESC LIMIT 1) AS last ON true
              LEFT JOIN identity.player AS who ON who.id = last.player_id
             WHERE p.game_id = $1
             ORDER BY p.stake
            """,
            connection) { CommandTimeout = (int)Statement.TotalSeconds };
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint((short)AccountKind.PlinkoJackpot));
        var pools = new List<PlinkoPoolLine>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pools.Add(new PlinkoPoolLine(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetInt64(2),
                reader.GetInt32(3),
                reader.GetInt64(4),
                reader.GetInt64(5),
                await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetFieldValue<DateTimeOffset>(6),
                await reader.IsDBNullAsync(7, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(7)));
        }

        return pools;
    }

    private static async Task<PlinkoFigures> PeriodAsync(
        NpgsqlConnection connection, DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"{FiguresSelect} FROM game.plinko_spin AS s WHERE s.game_id = $1 AND s.created_at >= $2 AND s.created_at < $3", connection)
            { CommandTimeout = (int)Statement.TotalSeconds };
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Instant(since));
        command.Parameters.Add(Instant(until));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return Figures(reader, null);
    }

    private static async Task<IReadOnlyList<PlinkoFigures>> DaysAsync(
        NpgsqlConnection connection, DateTime[] days, DateTimeOffset[] since, DateTimeOffset[] until, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT to_char(d.day, 'YYYY-MM-DD'), {FiguresColumns}
              FROM unnest($2::date[], $3::timestamptz[], $4::timestamptz[]) AS d(day, since, until)
              LEFT JOIN game.plinko_spin AS s ON s.game_id = $1 AND s.created_at >= d.since AND s.created_at < d.until
             GROUP BY d.day
             ORDER BY d.day
            """,
            connection) { CommandTimeout = (int)Statement.TotalSeconds };
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Date, Value = days });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, Value = since });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, Value = until });
        var lines = new List<PlinkoFigures>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            lines.Add(Figures(reader, reader.GetString(0)));
        }

        return lines;
    }

    private static async Task<IReadOnlyList<PlinkoSpinLine>> SpinsAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT s.id, s.kind, p.username, p.display_name, p.is_test_account, s.stake, s.balls, s.total_bet,
                   s.bins_won + s.wheel_won + s.mini_won + s.jackpot_won, s.jackpot_won, s.wheel_bp, s.outcome_from, s.created_at
              FROM game.plinko_spin AS s
              JOIN identity.player AS p ON p.id = s.player_id
             WHERE s.game_id = $1
             ORDER BY s.id DESC
             LIMIT {Listed}
            """,
            connection) { CommandTimeout = (int)Statement.TotalSeconds };
        command.Parameters.Add(Smallint(GameId));
        var spins = new List<PlinkoSpinLine>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            spins.Add(new PlinkoSpinLine(
                reader.GetInt64(0),
                reader.GetInt16(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetBoolean(4),
                reader.GetInt64(5),
                reader.GetInt16(6),
                reader.GetInt64(7),
                reader.GetInt64(8),
                reader.GetInt64(9),
                await reader.IsDBNullAsync(10, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt32(10),
                reader.GetInt16(11),
                reader.GetFieldValue<DateTimeOffset>(12)));
        }

        return spins;
    }

    private static async Task<IReadOnlyList<PlinkoOrderLine>> OrdersAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT f.id, p.username, p.display_name, f.steps, f.pop, f.stake, f.created_by, f.created_at
              FROM game.plinko_force AS f
              JOIN identity.player AS p ON p.id = f.player_id
             WHERE f.game_id = $1 AND f.status = 1
             ORDER BY f.id
            """,
            connection) { CommandTimeout = (int)Statement.TotalSeconds };
        command.Parameters.Add(Smallint(GameId));
        var orders = new List<PlinkoOrderLine>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            orders.Add(new PlinkoOrderLine(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                await reader.GetFieldValueAsync<short[]>(3, cancellationToken).ConfigureAwait(false),
                reader.GetBoolean(4),
                await reader.IsDBNullAsync(5, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt64(5),
                reader.GetString(6),
                reader.GetFieldValue<DateTimeOffset>(7)));
        }

        return orders;
    }

    private static async Task<IReadOnlyList<PlinkoPlayerLine>> PlayersAsync(
        NpgsqlConnection connection, DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT p.username, p.display_name, p.is_test_account,
                   count(s.id) FILTER (WHERE s.kind = 1),
                   coalesce(sum(s.total_bet), 0),
                   coalesce(sum(s.bins_won + s.wheel_won + s.mini_won + s.jackpot_won), 0),
                   coalesce(sum(s.total_bet - s.contribution - s.bins_won - s.wheel_won - s.mini_won - s.top_up), 0)
              FROM game.plinko_spin AS s
              JOIN identity.player AS p ON p.id = s.player_id
             WHERE s.game_id = $1 AND s.created_at >= $2 AND s.created_at < $3
             GROUP BY p.id, p.username, p.display_name, p.is_test_account
             ORDER BY coalesce(sum(s.total_bet), 0) DESC, p.username
             LIMIT {TopPlayers}
            """,
            connection) { CommandTimeout = (int)Statement.TotalSeconds };
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Instant(since));
        command.Parameters.Add(Instant(until));
        var players = new List<PlinkoPlayerLine>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            players.Add(new PlinkoPlayerLine(
                reader.GetString(0), reader.GetString(1), reader.GetBoolean(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5), reader.GetInt64(6)));
        }

        return players;
    }

    /// <summary>What the house kept, worked out from the spin's own columns — the same sum PlinkoSpinStore posts to the house account.</summary>
    private const string FiguresColumns =
        """
        count(s.id) FILTER (WHERE s.kind = 1),
        count(s.id) FILTER (WHERE s.kind = 2),
        count(DISTINCT s.player_id),
        coalesce(sum(s.total_bet), 0),
        coalesce(sum(s.bins_won + s.wheel_won + s.mini_won + s.jackpot_won), 0),
        coalesce(sum(s.jackpot_won), 0),
        coalesce(sum(s.total_bet - s.contribution - s.bins_won - s.wheel_won - s.mini_won - s.top_up), 0)
        """;

    private const string FiguresSelect = $"SELECT NULL::text, {FiguresColumns}";

    private static PlinkoFigures Figures(NpgsqlDataReader reader, string? day) =>
        new(day, reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5), reader.GetInt64(6), reader.GetInt64(7));

    private static Task AuditAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long actorUserId, string action, string detail, IPAddress? ip, CancellationToken cancellationToken) =>
        BackofficeAudit.WriteAsync(connection, transaction, actorUserId, action, $"game:{GameId}", detail, ip, cancellationToken);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Instant(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };
}

/// <summary>The Plinko page's board, whole (<see cref="PlinkoAdmin.BoardAsync"/>).</summary>
/// <param name="BetLevels">What one ball may be bet, and <paramref name="BallCounts"/> how many balls a drop may have — from the
/// rules themselves (<see cref="PlinkoGame"/>), so the page cannot offer an order the rules refuse.</param>
/// <param name="Bars">How many middle-bin balls fill the Spin Bonus bar at each of <paramref name="BallCounts"/>.</param>
/// <param name="Bins">How many distances from the middle the board has, and <paramref name="Multipliers"/> what each pays.</param>
public sealed record PlinkoBoard(
    bool Open,
    int AutoLoseBp,
    IReadOnlyList<long> BetLevels,
    IReadOnlyList<int> BallCounts,
    IReadOnlyList<int> Bars,
    int Bins,
    IReadOnlyList<decimal> Multipliers,
    IReadOnlyList<PlinkoPoolLine> Pools,
    PlinkoFigures Period,
    IReadOnlyList<PlinkoFigures> Days,
    IReadOnlyList<PlinkoSpinLine> Spins,
    IReadOnlyList<PlinkoOrderLine> Orders,
    IReadOnlyList<PlinkoPlayerLine> Players);

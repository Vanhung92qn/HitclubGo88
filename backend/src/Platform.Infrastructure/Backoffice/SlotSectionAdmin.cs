using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// The admin panel's Slot section (docs/THIET-KE-ADMIN-SLOT.md, owner 2026-11-21: S1–S4): the reads of the seventeen slot games — the spin
/// games of game.slot_spin and the cc30 family's play sessions — as backoffice_app, which reaches them only through the
/// <c>game.slot_admin_*</c> functions (V470–). Read-only: the section's levers stay <see cref="SlotAdmin"/>'s and
/// <see cref="Cc30SlotAdmin"/>'s, their writes and audit unchanged. Days are the business calendar's (CLAUDE.md rule 14): every bound
/// handed to SQL is an instant computed here.
/// </summary>
public sealed class SlotSectionAdmin(NpgsqlDataSource dataSource, BusinessCalendar calendar, TimeProvider time)
{
    /// <summary>A person who played within this long of now is playing now (the section's "Đang chơi"), as the Mini Slot page counts it.</summary>
    public static readonly TimeSpan PlayingWithin = SlotAdmin.PlayingWithin;

    /// <summary>A cc30 session untouched this long is waiting long (the overview warns of it).</summary>
    public static readonly TimeSpan WaitingLong = TimeSpan.FromHours(1);

    /// <summary>A gamble untouched this long is playing long: the hosts' sweeper collects one idle for two minutes (SlotGambleSweeper.Idle).</summary>
    public static readonly TimeSpan GambleLong = TimeSpan.FromMinutes(10);

    /// <summary>The business day of now.</summary>
    public DateOnly Today => calendar.BusinessDayOf(time.GetUtcNow());

    /// <summary>
    /// The overview (V470) in one statement, so one snapshot: each game's tile for the business day of now, and the newest reconciliation
    /// run's slot violations (report.reconcile_run, V212, read as backoffice_app: the run's checks are named, a slot check names a slot).
    /// </summary>
    public async Task<string> OverviewAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var today = calendar.BusinessDayOf(now);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            """
            SELECT jsonb_build_object(
                       'now', $1::timestamptz,
                       'today', $2::date,
                       'playingWithinMinutes', $7::integer,
                       'games', game.slot_admin_overview($3, $4, $5, $6, $8),
                       'reconcile', (SELECT jsonb_build_object(
                                                'ranAt', r.ran_at,
                                                'clean', r.clean,
                                                'failed', r.failed,
                                                'violations', (SELECT count(*) FROM jsonb_array_elements(r.violations) AS v WHERE v ->> 'check' ILIKE '%slot%'),
                                                'lines', coalesce((SELECT jsonb_agg(v) FROM (SELECT v FROM jsonb_array_elements(r.violations) AS v
                                                                                            WHERE v ->> 'check' ILIKE '%slot%' LIMIT 20) AS x), '[]'::jsonb))
                                       FROM report.reconcile_run AS r
                                      ORDER BY r.id DESC
                                      LIMIT 1))::text
            """,
            connection);
        command.Parameters.Add(Instant(now));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = today });
        command.Parameters.Add(Instant(calendar.StartOf(today)));
        command.Parameters.Add(Instant(calendar.StartOf(today.AddDays(1))));
        command.Parameters.Add(Instant(now - PlayingWithin));
        command.Parameters.Add(Instant(now - WaitingLong));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (int)PlayingWithin.TotalMinutes });
        command.Parameters.Add(Instant(now - GambleLong));
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>Who is playing now in any of the games (V470), with their business day of now in that game.</summary>
    public async Task<string> LiveAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var today = calendar.BusinessDayOf(now);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            "SELECT jsonb_build_object('now', $1::timestamptz, 'today', $2::date, 'live', game.slot_admin_live($3, $4))::text", connection);
        command.Parameters.Add(Instant(now));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = today });
        command.Parameters.Add(Instant(calendar.StartOf(today)));
        command.Parameters.Add(Instant(now - PlayingWithin));
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>
    /// The spins and sessions of the business days <paramref name="from"/>..<paramref name="to"/> (V471), newest first: a page, how many
    /// there are and their sums. <paramref name="games"/> null: every game; <paramref name="bots"/>: the bots' spins instead of the people's.
    /// </summary>
    public async Task<string> PlaysAsync(
        DateOnly from, DateOnly to, short[]? games, string? search, long? level, short? source, bool bots, bool pops, long? leastPaid, int offset, int limit,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            "SELECT jsonb_build_object('from', $12::date, 'to', $13::date, 'page', game.slot_admin_plays($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11))::text",
            connection);
        command.Parameters.Add(Instant(calendar.StartOf(from)));
        command.Parameters.Add(Instant(calendar.StartOf(to.AddDays(1))));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = (object?)games ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = string.IsNullOrWhiteSpace(search) ? DBNull.Value : search.Trim() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)level ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (object?)source ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = bots });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = pops });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)leastPaid ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = offset });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = from });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = to });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>One spin replayed (V471), or null: no such spin, or the compaction took it.</summary>
    public Task<string?> SpinAsync(long id, CancellationToken cancellationToken) => OneAsync("SELECT game.slot_admin_spin($1)::text", id, cancellationToken);

    /// <summary>One cc30 session replayed (V471), or null: no such session, or the compaction took it.</summary>
    public Task<string?> SessionAsync(long id, CancellationToken cancellationToken) => OneAsync("SELECT game.slot_admin_session($1)::text", id, cancellationToken);

    /// <summary>
    /// The statistics of the business days <paramref name="from"/>..<paramref name="to"/> (V473) of <paramref name="games"/> (null: every
    /// game): each day from its summary, its raw rows or its net, as far as each still is.
    /// </summary>
    public async Task<string> StatsAsync(DateOnly from, DateOnly to, short[]? games, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(to, from);
        var days = new DateOnly[to.DayNumber - from.DayNumber + 1];
        var since = new DateTimeOffset[days.Length];
        var until = new DateTimeOffset[days.Length];
        for (var i = 0; i < days.Length; i++)
        {
            days[i] = from.AddDays(i);
            since[i] = calendar.StartOf(days[i]).ToUniversalTime();
            until[i] = calendar.StartOf(days[i].AddDays(1)).ToUniversalTime();
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            "SELECT jsonb_build_object('from', $5::date, 'to', $6::date, 'today', $7::date, 'stats', game.slot_admin_stats($1, $2, $3, $4))::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Date, Value = days });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, Value = since });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, Value = until });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = (object?)games ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = from });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = to });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = Today });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>The people of the business days <paramref name="from"/>..<paramref name="to"/> (V473), most put in first: a page and the total.</summary>
    public async Task<string> PlayersAsync(DateOnly from, DateOnly to, string? search, int offset, int limit, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            "SELECT jsonb_build_object('from', $6::date, 'to', $7::date, 'page', game.slot_admin_players($1, $2, $3, $4, $5))::text", connection);
        command.Parameters.Add(Instant(calendar.StartOf(from)));
        command.Parameters.Add(Instant(calendar.StartOf(to.AddDays(1))));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = string.IsNullOrWhiteSpace(search) ? DBNull.Value : search.Trim() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = offset });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = from });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = to });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>One person over the business days <paramref name="from"/>..<paramref name="to"/>, game by game (V473), or null: no such player.</summary>
    public async Task<string?> PlayerAsync(long playerId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            "SELECT CASE WHEN b.body -> 'player' = 'null'::jsonb THEN NULL ELSE b.body::text END FROM (SELECT game.slot_admin_player($1, $2, $3) AS body) AS b",
            connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        command.Parameters.Add(Instant(calendar.StartOf(from)));
        command.Parameters.Add(Instant(calendar.StartOf(to.AddDays(1))));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    /// <summary>An order waiting longer than this is an old one (the operations page marks it).</summary>
    public static readonly TimeSpan OldOrder = TimeSpan.FromDays(1);

    /// <summary>Every pool of the games as it stands, and the pops and the pools' feeds of the business days <paramref name="from"/>..<paramref name="to"/> (V474).</summary>
    public async Task<string> JackpotsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            "SELECT jsonb_build_object('from', $3::date, 'to', $4::date, 'jackpots', game.slot_admin_jackpots($1, $2))::text", connection);
        command.Parameters.Add(Instant(calendar.StartOf(from)));
        command.Parameters.Add(Instant(calendar.StartOf(to.AddDays(1))));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = from });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = to });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>
    /// The operations page in one statement, so one snapshot (V474): sessions waiting, gambles playing, free spins held, orders waiting, the
    /// switches — and, read as backoffice_app, the switches' history from the admin's audit (the worker's game-switch command writes none)
    /// and the newest week of reconciliation runs (report.reconcile_run, V212).
    /// </summary>
    public async Task<string> OperationsAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            """
            WITH ops AS (SELECT game.slot_admin_operations($2, $3) AS o)
            SELECT jsonb_build_object(
                       'now', $1::timestamptz,
                       'operations', ops.o,
                       'switchLog', coalesce((
                           SELECT jsonb_agg(jsonb_build_object('at', e.occurred_at, 'action', e.action, 'target', e.target, 'actor', u.username) ORDER BY e.id DESC)
                             FROM (SELECT * FROM audit.event AS e
                                    WHERE e.action IN ('game.open', 'game.close')
                                      AND e.target IN (SELECT 'game_switch:' || (x ->> 'gameId') FROM jsonb_array_elements(ops.o -> 'switches') AS x)
                                    ORDER BY e.id DESC LIMIT 40) AS e
                             LEFT JOIN backoffice.admin_user AS u ON u.id = e.actor_user_id), '[]'::jsonb),
                       'reconcile', coalesce((
                           SELECT jsonb_agg(jsonb_build_object('ranAt', r.ran_at, 'clean', r.clean, 'failed', r.failed,
                                                               'violations', r.violations, 'notices', r.notices) ORDER BY r.id DESC)
                             FROM (SELECT * FROM report.reconcile_run AS r ORDER BY r.id DESC LIMIT 8) AS r), '[]'::jsonb))::text
              FROM ops
            """,
            connection);
        command.Parameters.Add(Instant(now));
        command.Parameters.Add(Instant(now - WaitingLong));
        command.Parameters.Add(Instant(now - OldOrder));
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>
    /// What the open sessions of <paramref name="ids"/> (null: every open session) drew ahead (V474, docs/THIET-KE-ADMIN-SLOT.md §7): their
    /// state. A finished session is never answered.
    /// </summary>
    public async Task<string> AheadAsync(long[]? ids, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.slot_admin_ahead($1)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = (object?)ids ?? DBNull.Value });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "[]";
    }

    private async Task<string?> OneAsync(string sql, long id, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    private static NpgsqlParameter Instant(DateTimeOffset at) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = at.ToUniversalTime() };
}

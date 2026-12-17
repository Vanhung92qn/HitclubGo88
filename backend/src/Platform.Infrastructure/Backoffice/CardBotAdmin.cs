using System.Data;
using System.Globalization;
using System.Net;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Tables;

namespace Platform.Infrastructure.Backoffice;

/// <summary>The bots' reserve at a glance: how many bots there are, and the coins in their main wallets.</summary>
public sealed record CardBotReserveSummary(long Bots, long Coins);

/// <summary>
/// A bot seated now (an open sitting, <c>game.card_seat</c>): its game, table and seat, since when, its main balance, and
/// the rounds settled at that table since it sat down with its net of them; <paramref name="Waiting"/> when nobody but bots
/// sits at its table — a bot that waits for a person (docs/THIET-KE-BOT-GAME-BAI.md §4.7).
/// </summary>
public sealed record CardBotSitting(
    short GameId, long TableId, long Stake, short Seats, short Seat, long PlayerId, string Username, DateTimeOffset SeatedAt, long Rounds, long Net, long Balance, bool Waiting);

/// <summary>One card game's bots since an instant: the rounds settled with a bot dealt in, how many bots, their net and the rake they paid.</summary>
/// <param name="HousePaid">What the house paid into those rounds (V761: Cào Rùa's bonus; 0 at every other game), once a round: to a person or
/// to a bot — the part a bot took is in <paramref name="Net"/>.</param>
public sealed record CardBotDay(short GameId, long Rounds, long Bots, long Net, long Rake, long HousePaid);

/// <summary>
/// One card game's rounds of bots alone since an instant — staged for a person (docs/THIET-KE-BOT-GAME-BAI.md §4.8): how many
/// were settled, and the rake the bots paid in them (what goes from the bots' wallets to the house, and nowhere in <see cref="CardBotDay"/>).
/// </summary>
/// <param name="HousePaid">What the house paid into them (V761: Cào Rùa's bonus; 0 at every other game), once a round: all of it to the bots,
/// from the house against the rake.</param>
public sealed record CardBotStagedDay(short GameId, long Rounds, long Rake, long HousePaid);

/// <summary>The bots whose main balance is at least <paramref name="Least"/> and under <paramref name="Most"/> (null: no top), and their coins.</summary>
public sealed record CardBotBand(long Least, long? Most, long Bots, long Coins);

public enum CardBotSetResult
{
    Ok,
    NotACardGame,

    /// <summary>A value outside its bounds: the database's CHECK refused the row, and nothing changed.</summary>
    OutOfBounds,

    /// <summary>
    /// More bots seated at the peak than the wallet bots can give (docs/THIET-KE-QUAN-LY-BOT.md §8): every enabled card game's peak
    /// together would pass the bots with a live login less what the director keeps for the other games — and this change raises it.
    /// Nothing changed.
    /// </summary>
    OverReserve,
}

/// <summary>
/// The admin panel's card-game bots (docs/THIET-KE-BOT-GAME-BAI.md §7.1), connected as backoffice_app: every card game's
/// settings (<c>game.card_bot_settings</c>, V094) and the reserve at a glance; one game's settings written in one
/// transaction with its audit line. The database bounds every value; the game host reads the rows every two seconds. And
/// the bots at work, read from the tables and the rounds (V097): who sits where now, each game's money since the business
/// day began, the reserve by balance; and every game's bots switched off at once.
/// </summary>
public sealed class CardBotAdmin(NpgsqlDataSource dataSource, TimeProvider? time = null)
{
    private const string SelectAll = "SELECT " + CardBotSettingsStore.Columns + " FROM game.card_bot_settings ORDER BY game_id";

    /// <summary>The bands of <see cref="BandsAsync"/>: the lower bound of each, in coins — the reserve was dealt 20 M to 500 M.</summary>
    public static IReadOnlyList<long> BandFloors { get; } = [0, 20_000_000, 50_000_000, 100_000_000, 200_000_000, 500_000_000];

    /// <summary>Every card game's row, by game.</summary>
    public async Task<IReadOnlyList<CardBotSettingsRow>> SettingsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(SelectAll);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<CardBotSettingsRow>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(CardBotSettingsStore.Read(reader));
        }

        return rows;
    }

    /// <summary>
    /// Each card game with no row yet (in game.card_game, not in game.card_bot_settings), by game, as the row the database makes for it from
    /// its game alone (<see cref="Unstored"/>): the page shows it, and saving it makes that row (<see cref="SetAsync"/>).
    /// </summary>
    public async Task<IReadOnlyList<CardBotSettingsRow>> UnstoredAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT g.game_id
              FROM game.card_game AS g
             WHERE NOT EXISTS (SELECT 1 FROM game.card_bot_settings AS s WHERE s.game_id = g.game_id)
             ORDER BY g.game_id
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<CardBotSettingsRow>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(Unstored(reader.GetInt16(0)));
        }

        return rows;
    }

    /// <summary>
    /// A card game's row as the database makes it from the game alone: its columns' defaults (V094, V095 list_peak, V098 the giving) —
    /// off, 8 bots a table, the owner's numbers. CardBotAdminTests holds it to the database's own.
    /// </summary>
    public static CardBotSettingsRow Unstored(short gameId) => new(
        gameId,
        Enabled: false,
        BotsPerTable: 8,
        JoinMinMs: 2_000,
        JoinMaxMs: 8_000,
        StakeMin: null,
        StakeMax: null,
        RoundsMin: 5,
        RoundsMax: 30,
        ThinkMinMs: 600,
        ThinkMaxMs: 5_000,
        ArrangeMinMs: 15_000,
        ArrangeMaxMs: 45_000,
        Skill: 3,
        DecoyTables: 0,
        BuyInMinStakes: 20,
        BuyInMaxStakes: 60,
        LossCap: 500_000,
        RecoveryMode: 1,
        RecoveryExit: 0,
        RecoverWithPeopleOnly: true,
        ListPeak: 40,
        GivePercent: 25,
        GiveAuto: true,
        WinDeals: true);

    /// <summary>How many bots (kind 2) there are, and the coins in their main wallets (ledger.account kind 1).</summary>
    public async Task<CardBotReserveSummary> ReserveAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT count(*), coalesce(sum(a.balance), 0)::bigint
              FROM identity.player AS p
              LEFT JOIN ledger.account AS a ON a.owner_id = p.id AND a.kind = 1
             WHERE p.kind = 2
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new CardBotReserveSummary(reader.GetInt64(0), reader.GetInt64(1));
    }

    /// <summary>Every bot seated now, by game, table and seat; what it played at its table since it sat down; whether it waits for a person there.</summary>
    public async Task<IReadOnlyList<CardBotSitting>> SittingsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT t.game_id, s.table_id, t.stake, t.seats, s.seat, p.id, p.username, s.seated_at, played.rounds, played.net, coalesce(a.balance, 0)::bigint,
                   NOT EXISTS (SELECT 1
                                 FROM game.card_seat AS o
                                 JOIN identity.player AS op ON op.id = o.player_id
                                WHERE o.table_id = s.table_id AND o.left_at IS NULL AND op.kind <> 2) AS waiting
              FROM game.card_seat AS s
              JOIN identity.player AS p ON p.id = s.player_id
              JOIN game.card_table AS t ON t.id = s.table_id
              LEFT JOIN ledger.account AS a ON a.owner_id = p.id AND a.kind = 1
             CROSS JOIN LATERAL (SELECT count(*) AS rounds, coalesce(sum(rs.net), 0)::bigint AS net
                                   FROM game.card_round_seat AS rs
                                   JOIN game.card_round AS r ON r.id = rs.round_id
                                  WHERE rs.player_id = s.player_id AND r.table_id = s.table_id AND r.held_at >= s.seated_at AND r.status = 2) AS played
             WHERE s.left_at IS NULL AND p.kind = 2
             ORDER BY t.game_id, s.table_id, s.seat
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<CardBotSitting>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new CardBotSitting(
                reader.GetInt16(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt16(3), reader.GetInt16(4), reader.GetInt64(5), reader.GetString(6),
                reader.GetFieldValue<DateTimeOffset>(7), reader.GetInt64(8), reader.GetInt64(9), reader.GetInt64(10), reader.GetBoolean(11)));
        }

        return rows;
    }

    /// <summary>
    /// Each card game's bots in the rounds SETTLED at or after <paramref name="since"/> that dealt a person in — the ledger's
    /// own nets — by game; a game whose bots played none is left out. A round of bots alone, staged for a person
    /// (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E), is not counted (the owner 2026-10-29), as the host's recovery does not.
    /// </summary>
    public async Task<IReadOnlyList<CardBotDay>> DayAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        // The first round that ended since then bounds the walk to the day's (as the host's recovery reads it). What the house paid
        // is the round's, not a seat's: summed over the rounds, not over their bots' seats.
        await using var command = dataSource.CreateCommand(
            """
            WITH day AS (SELECT min(id) AS first FROM game.card_round WHERE status IN (2, 3) AND ended_at >= $1),
            seats AS (SELECT r.game_id, r.id AS round_id, r.house_paid, rs.player_id, rs.net, rs.rake
                        FROM day, game.card_round_seat AS rs
                        JOIN game.card_round AS r ON r.id = rs.round_id
                        JOIN identity.player AS p ON p.id = rs.player_id
                       WHERE rs.round_id >= day.first AND r.status = 2 AND r.ended_at >= $1 AND p.kind = 2
                         AND EXISTS (SELECT 1
                                       FROM game.card_round_seat AS o
                                       JOIN identity.player AS op ON op.id = o.player_id
                                      WHERE o.round_id = r.id AND op.kind <> 2)),
            paid AS (SELECT DISTINCT s.round_id, s.game_id, s.house_paid FROM seats AS s)
            SELECT s.game_id, count(DISTINCT s.round_id), count(DISTINCT s.player_id), coalesce(sum(s.net), 0)::bigint, coalesce(sum(s.rake), 0)::bigint,
                   (SELECT coalesce(sum(h.house_paid), 0)::bigint FROM paid AS h WHERE h.game_id = s.game_id)
              FROM seats AS s
             GROUP BY s.game_id
             ORDER BY s.game_id
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since.ToUniversalTime() });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<CardBotDay>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new CardBotDay(reader.GetInt16(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5)));
        }

        return rows;
    }

    /// <summary>
    /// Each card game's rounds of bots alone SETTLED at or after <paramref name="since"/> — staged for a person
    /// (docs/THIET-KE-BOT-GAME-BAI.md §4.8), none of <see cref="DayAsync"/> — and the rake the bots paid in them, by game; a
    /// game with none is left out (the lead's review of part E, L3; the owner 2026-10-30: a read-only line).
    /// </summary>
    public async Task<IReadOnlyList<CardBotStagedDay>> StagedDayAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        // The day's rounds as DayAsync bounds them; the rounds no seat of which is anybody but a bot. What the house paid, once a
        // round, as DayAsync.
        await using var command = dataSource.CreateCommand(
            """
            WITH day AS (SELECT min(id) AS first FROM game.card_round WHERE status IN (2, 3) AND ended_at >= $1),
            seats AS (SELECT r.game_id, r.id AS round_id, r.house_paid, rs.rake
                        FROM day, game.card_round_seat AS rs
                        JOIN game.card_round AS r ON r.id = rs.round_id
                       WHERE rs.round_id >= day.first AND r.status = 2 AND r.ended_at >= $1
                         AND NOT EXISTS (SELECT 1
                                           FROM game.card_round_seat AS o
                                           JOIN identity.player AS op ON op.id = o.player_id
                                          WHERE o.round_id = r.id AND op.kind <> 2)),
            paid AS (SELECT DISTINCT s.round_id, s.game_id, s.house_paid FROM seats AS s)
            SELECT s.game_id, count(DISTINCT s.round_id), coalesce(sum(s.rake), 0)::bigint,
                   (SELECT coalesce(sum(h.house_paid), 0)::bigint FROM paid AS h WHERE h.game_id = s.game_id)
              FROM seats AS s
             GROUP BY s.game_id
             ORDER BY s.game_id
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since.ToUniversalTime() });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<CardBotStagedDay>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new CardBotStagedDay(reader.GetInt16(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3)));
        }

        return rows;
    }

    /// <summary>The bots (kind 2) by the main balance they hold, one row per band of <see cref="BandFloors"/>, every band given.</summary>
    public async Task<IReadOnlyList<CardBotBand>> BandsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT width_bucket(coalesce(a.balance, 0), $1), count(*), coalesce(sum(a.balance), 0)::bigint
              FROM identity.player AS p
              LEFT JOIN ledger.account AS a ON a.owner_id = p.id AND a.kind = 1
             WHERE p.kind = 2
             GROUP BY 1
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = BandFloors.ToArray() });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var counted = new Dictionary<int, (long Bots, long Coins)>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            counted[reader.GetInt32(0)] = (reader.GetInt64(1), reader.GetInt64(2));
        }

        // width_bucket counts from 1 for the first floor; a balance below it (none: balances are never negative) is bucket 0.
        return
        [
            .. BandFloors.Select((least, at) => new CardBotBand(
                least, at + 1 < BandFloors.Count ? BandFloors[at + 1] : null, counted.GetValueOrDefault(at + 1).Bots, counted.GetValueOrDefault(at + 1).Coins)),
        ];
    }

    /// <summary>
    /// Every card game's bots switched off in one transaction ("Gọi bot rời hết"): each bot leaves its table at the end of
    /// the round it plays, and no bot sits down. The number of games it switched off; audited <c>card.bots.stop</c>.
    /// </summary>
    public async Task<int> StopAllAsync(long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int stopped;
        await using (var stop = new NpgsqlCommand(
            "UPDATE game.card_bot_settings SET enabled = false, updated_by = $1, updated_at = now() WHERE enabled", connection, transaction))
        {
            stop.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = $"admin:{actorUsername}" });
            stopped = await stop.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "card.bots.stop", "game:*", string.Create(CultureInfo.InvariantCulture, $"{{\"games\":{stopped}}}"), ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return stopped;
    }

    /// <summary>
    /// One card game's settings, as given: the row is made when the game has none, then every value of it set; a value out
    /// of its bounds is refused by the database and nothing changes. Audited <c>card.bots.set</c>.
    /// </summary>
    public async Task<CardBotSetResult> SetAsync(CardBotSettingsRow row, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        await using (var known = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM game.card_game WHERE game_id = $1)", connection, transaction))
        {
            known.Parameters.Add(Smallint(row.GameId));
            if (!(bool)(await known.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!)
            {
                return CardBotSetResult.NotACardGame;
            }
        }

        var peakBefore = await PeakDemandAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        var by = $"admin:{actorUsername}";
        await using (var made = new NpgsqlCommand(
            "INSERT INTO game.card_bot_settings (game_id, updated_by) VALUES ($1, $2) ON CONFLICT (game_id) DO NOTHING", connection, transaction))
        {
            made.Parameters.Add(Smallint(row.GameId));
            made.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            await made.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var update = new NpgsqlCommand(
            """
            UPDATE game.card_bot_settings
               SET enabled = $2, bots_per_table = $3, join_min_ms = $4, join_max_ms = $5, stake_min = $6, stake_max = $7,
                   rounds_min = $8, rounds_max = $9, think_min_ms = $10, think_max_ms = $11, arrange_min_ms = $12, arrange_max_ms = $13,
                   skill = $14, decoy_tables = $15, buy_in_min_stakes = $16, buy_in_max_stakes = $17, loss_cap = $18,
                   recovery_mode = $19, recovery_exit = $20, recover_with_people_only = $21, list_peak = $23, give_percent = $24, give_auto = $25, win_deals = $26,
                   updated_by = $22, updated_at = now()
             WHERE game_id = $1
            """,
            connection,
            transaction))
        {
            update.Parameters.Add(Smallint(row.GameId));
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = row.Enabled });
            update.Parameters.Add(Smallint(row.BotsPerTable));
            update.Parameters.Add(Integer(row.JoinMinMs));
            update.Parameters.Add(Integer(row.JoinMaxMs));
            update.Parameters.Add(Bigint(row.StakeMin));
            update.Parameters.Add(Bigint(row.StakeMax));
            update.Parameters.Add(Smallint(row.RoundsMin));
            update.Parameters.Add(Smallint(row.RoundsMax));
            update.Parameters.Add(Integer(row.ThinkMinMs));
            update.Parameters.Add(Integer(row.ThinkMaxMs));
            update.Parameters.Add(Integer(row.ArrangeMinMs));
            update.Parameters.Add(Integer(row.ArrangeMaxMs));
            update.Parameters.Add(Smallint(row.Skill));
            update.Parameters.Add(Smallint(row.DecoyTables));
            update.Parameters.Add(Smallint(row.BuyInMinStakes));
            update.Parameters.Add(Smallint(row.BuyInMaxStakes));
            update.Parameters.Add(Bigint(row.LossCap));
            update.Parameters.Add(Smallint(row.RecoveryMode));
            update.Parameters.Add(Bigint(row.RecoveryExit));
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = row.RecoverWithPeopleOnly });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            update.Parameters.Add(Smallint(row.ListPeak));
            update.Parameters.Add(Smallint(row.GivePercent));
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = row.GiveAuto });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = row.WinDeals });
            try
            {
                await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.CheckViolation)
            {
                return CardBotSetResult.OutOfBounds;
            }
        }

        // The shared reserve (CardBotDirector keeps max(10, 10%) for the slots, Trên Dưới): a change that
        // raises every enabled game's peak past what is left is refused; one that lowers it always lands, whatever the reserve.
        var peakAfter = await PeakDemandAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        if (peakAfter > peakBefore && peakAfter > await RoomAsync(connection, transaction, (time ?? TimeProvider.System).GetUtcNow(), cancellationToken).ConfigureAwait(false))
        {
            return CardBotSetResult.OverReserve;
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "card.bots.set", $"game:{row.GameId.ToString(CultureInfo.InvariantCulture)}", Audited(row), ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return CardBotSetResult.Ok;
    }

    /// <summary>The wallet bots the card games may seat at the peak: those with a live login, less max(10, 10%) for the other games.</summary>
    public static long Room(long live) => Math.Max(0, live - Math.Max(10, live / 10));

    // Every enabled card game's bots seated at the peak (list_peak), as this transaction sees them.
    private static async Task<long> PeakDemandAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT coalesce(sum(list_peak) FILTER (WHERE enabled), 0) FROM game.card_bot_settings", connection, transaction);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
    }

    // The room the reserve leaves the card games at `now` (V442's live count, on the application's clock as LoginStateSql).
    private static async Task<long> RoomAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT (game.admin_bot_wallets($1, $2) ->> 'live')::bigint", connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now - Platform.Core.Identity.LoginPolicy.IdleLimit });
        return Room((long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!);
    }

    private static string Audited(CardBotSettingsRow row) => string.Create(
        CultureInfo.InvariantCulture,
        $"{{\"enabled\":{(row.Enabled ? "true" : "false")},\"botsPerTable\":{row.BotsPerTable},\"joinMs\":[{row.JoinMinMs},{row.JoinMaxMs}],\"rounds\":[{row.RoundsMin},{row.RoundsMax}],\"thinkMs\":[{row.ThinkMinMs},{row.ThinkMaxMs}],\"skill\":{row.Skill},\"lossCap\":{row.LossCap},\"recoveryMode\":{row.RecoveryMode},\"listPeak\":{row.ListPeak},\"givePercent\":{row.GivePercent},\"giveAuto\":{(row.GiveAuto ? "true" : "false")},\"winDeals\":{(row.WinDeals ? "true" : "false")}}}");

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long? value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value is { } v ? v : DBNull.Value };
}

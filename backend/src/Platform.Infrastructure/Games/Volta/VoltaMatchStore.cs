using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Volta;

/// <summary>
/// Where the Volta feed records what the pages show of the provider's matches (docs/THIET-KE-VOLTA.md §B.5.5) — beside the round mirror
/// <c>game.live_round</c>, which the money reads. An interface so the live monitor, which shares the feed and keeps nothing in the database,
/// takes none.
/// </summary>
public interface IVoltaMatchSink
{
    /// <summary>Records a match as the provider shows it now; what is known is kept when a later sighting leaves it out.</summary>
    Task RecordMatchAsync(VoltaMatchSighting match, CancellationToken cancellationToken);

    /// <summary>Records that the feed had a game frame now, with the provider's player page base when the feed read one.</summary>
    Task RecordFrameAsync(short gameId, string? videoBase, CancellationToken cancellationToken);

    /// <summary>Records Volta S's jackpot as the provider shows it (display only).</summary>
    Task RecordJackpotAsync(short gameId, long amount, string slots, bool won, CancellationToken cancellationToken);

    /// <summary>Removes the matches first seen longer ago than <paramref name="keep"/>; the number removed.</summary>
    Task<int> SweepAsync(TimeSpan keep, CancellationToken cancellationToken);
}

/// <summary>
/// One sighting of a match, made safe to keep: the names the table allows, an optional value that does not fit left out (never a match
/// lost to a long logo URL). <see cref="Of"/> refuses a match it cannot keep — no names, no start — by returning null.
/// </summary>
public sealed record VoltaMatchSighting(
    short GameId,
    long EventId,
    string Home,
    string Away,
    DateTimeOffset StartsAt,
    DateTimeOffset? FinishesAt,
    string? HomeLogo,
    string? AwayLogo,
    string? VideoLink,
    string? Hash,
    string? ResultCode,
    string? HeadToHeadJson)
{
    /// <summary>The longest team name kept.</summary>
    public const int MostNameLength = 128;

    /// <summary>The longest logo URL kept.</summary>
    public const int MostLogoLength = 512;

    /// <summary>The longest clip link kept.</summary>
    public const int MostVideoLength = 1024;

    /// <summary>The longest hash kept.</summary>
    public const int MostHashLength = 128;

    /// <summary>The longest result code kept (313's field 30: the string the hash is the MD5 of).</summary>
    public const int MostResultCodeLength = 512;

    /// <summary>The longest head-to-head JSON kept (the table bounds its stored size).</summary>
    public const int MostHeadToHeadLength = 8192;

    /// <summary>A sighting the table can keep, or null for a match without a number, a name or a start.</summary>
    public static VoltaMatchSighting? Of(
        short gameId, long eventId, string? home, string? away, DateTimeOffset? startsAt, DateTimeOffset? finishesAt,
        string? homeLogo, string? awayLogo, string? videoLink, string? hash, string? resultCode, string? headToHeadJson)
    {
        if (eventId <= 0 || startsAt is not { } starts || !IsName(home) || !IsName(away))
        {
            return null;
        }

        return new VoltaMatchSighting(
            gameId, eventId, home!, away!, starts, finishesAt,
            Fit(homeLogo, MostLogoLength), Fit(awayLogo, MostLogoLength), Fit(videoLink, MostVideoLength), Fit(hash, MostHashLength),
            Fit(resultCode, MostResultCodeLength), Fit(headToHeadJson, MostHeadToHeadLength));
    }

    private static bool IsName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= MostNameLength;

    private static string? Fit(string? value, int most) => string.IsNullOrEmpty(value) || value.Length > most ? null : value;
}

/// <summary>A match as the table holds it, for the game hosts.</summary>
public sealed record VoltaMatchRow(
    short GameId,
    long EventId,
    string Home,
    string Away,
    DateTimeOffset StartsAt,
    DateTimeOffset? FinishesAt,
    string? HomeLogo,
    string? AwayLogo,
    string? VideoLink,
    string? Hash,
    string? ResultCode,
    string? HeadToHeadJson,
    DateTimeOffset FirstSeenAt);

/// <summary>A game's feed as the table holds it: the player page base, the last game frame, Volta S's jackpot.</summary>
public sealed record VoltaFeedRow(
    short GameId, string? VideoBase, DateTimeOffset LastFrameAt, long? JackpotAmount, string? JackpotSlots, bool JackpotWon,
    DateTimeOffset? JackpotSeenAt);

/// <summary>
/// The tables <c>game.volta_match</c> and <c>game.volta_feed</c> (V457): written by the worker's feed, read by the game hosts (and the API for
/// a lobby icon's jackpot).
/// </summary>
public sealed class VoltaMatchStore(NpgsqlDataSource dataSource) : IVoltaMatchSink
{
    /// <summary>The lobby's boot read waits no longer (as the other icons' readers).</summary>
    private static readonly TimeSpan IconStatement = TimeSpan.FromSeconds(2);

    public Task RecordMatchAsync(VoltaMatchSighting match, CancellationToken cancellationToken) =>
        RecordMatchAsync(null, null, match, cancellationToken);

    /// <summary>
    /// The same writes on a transaction of the caller's, with the instants the caller gives instead of the database's clock — a relay's
    /// receiving server (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11), which applies a source row whole with the source's times. The caller commits.
    /// </summary>
    public VoltaMatchWriter On(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        return new VoltaMatchWriter(this, connection, transaction);
    }

    internal async Task RecordMatchAsync(NpgsqlConnection? connection, NpgsqlTransaction? transaction, VoltaMatchSighting match, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(match);
        await using var command = Command(connection, transaction,
            """
            INSERT INTO game.volta_match AS m
                (game_id, event_id, home, away, starts_at, finishes_at, home_logo, away_logo, video_link, hash, result_code, head_to_head)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12::jsonb)
            ON CONFLICT (game_id, event_id) DO UPDATE
               SET home = EXCLUDED.home,
                   away = EXCLUDED.away,
                   starts_at = EXCLUDED.starts_at,
                   finishes_at = COALESCE(EXCLUDED.finishes_at, m.finishes_at),
                   home_logo = COALESCE(EXCLUDED.home_logo, m.home_logo),
                   away_logo = COALESCE(EXCLUDED.away_logo, m.away_logo),
                   video_link = COALESCE(EXCLUDED.video_link, m.video_link),
                   hash = COALESCE(EXCLUDED.hash, m.hash),
                   result_code = COALESCE(EXCLUDED.result_code, m.result_code),
                   head_to_head = COALESCE(EXCLUDED.head_to_head, m.head_to_head),
                   updated_at = now()
             WHERE (m.home, m.away, m.starts_at, m.finishes_at, m.home_logo, m.away_logo, m.video_link, m.hash, m.result_code, m.head_to_head)
                   IS DISTINCT FROM
                   (EXCLUDED.home, EXCLUDED.away, EXCLUDED.starts_at, COALESCE(EXCLUDED.finishes_at, m.finishes_at),
                    COALESCE(EXCLUDED.home_logo, m.home_logo), COALESCE(EXCLUDED.away_logo, m.away_logo),
                    COALESCE(EXCLUDED.video_link, m.video_link), COALESCE(EXCLUDED.hash, m.hash),
                    COALESCE(EXCLUDED.result_code, m.result_code),
                    COALESCE(EXCLUDED.head_to_head, m.head_to_head))
            """);
        command.Parameters.Add(Smallint(match.GameId));
        command.Parameters.Add(Bigint(match.EventId));
        command.Parameters.Add(Text(match.Home));
        command.Parameters.Add(Text(match.Away));
        command.Parameters.Add(TimestampTz(match.StartsAt));
        command.Parameters.Add(NullableTimestampTz(match.FinishesAt));
        command.Parameters.Add(NullableText(match.HomeLogo));
        command.Parameters.Add(NullableText(match.AwayLogo));
        command.Parameters.Add(NullableText(match.VideoLink));
        command.Parameters.Add(NullableText(match.Hash));
        command.Parameters.Add(NullableText(match.ResultCode));
        command.Parameters.Add(NullableText(match.HeadToHeadJson));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task RecordFrameAsync(short gameId, string? videoBase, CancellationToken cancellationToken) =>
        RecordFrameAsync(null, null, gameId, videoBase, null, cancellationToken);

    internal async Task RecordFrameAsync(
        NpgsqlConnection? connection, NpgsqlTransaction? transaction, short gameId, string? videoBase, DateTimeOffset? at, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction,
            """
            INSERT INTO game.volta_feed AS f (game_id, video_base, last_frame_at) VALUES ($1, $2, COALESCE($3, now()))
            ON CONFLICT (game_id) DO UPDATE
               SET video_base = COALESCE(EXCLUDED.video_base, f.video_base), last_frame_at = EXCLUDED.last_frame_at
            """);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(NullableText(string.IsNullOrEmpty(videoBase) || videoBase.Length > 512 ? null : videoBase));
        command.Parameters.Add(NullableTimestampTz(at));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task RecordJackpotAsync(short gameId, long amount, string slots, bool won, CancellationToken cancellationToken) =>
        RecordJackpotAsync(null, null, gameId, amount, slots, won, null, cancellationToken);

    internal async Task RecordJackpotAsync(
        NpgsqlConnection? connection, NpgsqlTransaction? transaction, short gameId, long amount, string slots, bool won, DateTimeOffset? at,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        await using var command = Command(connection, transaction,
            """
            INSERT INTO game.volta_feed AS f (game_id, last_frame_at, jackpot_amount, jackpot_slots, jackpot_won, jackpot_seen_at)
            VALUES ($1, COALESCE($5, now()), $2, $3, $4, COALESCE($5, now()))
            ON CONFLICT (game_id) DO UPDATE
               SET jackpot_amount = EXCLUDED.jackpot_amount, jackpot_slots = EXCLUDED.jackpot_slots,
                   jackpot_won = EXCLUDED.jackpot_won, jackpot_seen_at = EXCLUDED.jackpot_seen_at
            """);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(amount));
        command.Parameters.Add(Text(slots));
        command.Parameters.Add(Boolean(won));
        command.Parameters.Add(NullableTimestampTz(at));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> SweepAsync(TimeSpan keep, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(keep, TimeSpan.FromDays(1));
        await using var command = dataSource.CreateCommand("DELETE FROM game.volta_match WHERE first_seen_at < now() - $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = keep });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The game's <paramref name="count"/> matches with the latest start, latest first.</summary>
    public async Task<IReadOnlyList<VoltaMatchRow>> ReadNewestAsync(short gameId, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        await using var command = dataSource.CreateCommand(
            """
            SELECT game_id, event_id, home, away, starts_at, finishes_at, home_logo, away_logo, video_link, hash, result_code, head_to_head::text, first_seen_at
              FROM game.volta_match WHERE game_id = $1 ORDER BY starts_at DESC, event_id DESC LIMIT $2
            """);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = count });
        var rows = new List<VoltaMatchRow>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new VoltaMatchRow(
                reader.GetInt16(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3),
                reader.GetFieldValue<DateTimeOffset>(4), NullableTime(reader, 5),
                NullableString(reader, 6), NullableString(reader, 7), NullableString(reader, 8), NullableString(reader, 9),
                NullableString(reader, 10), NullableString(reader, 11), reader.GetFieldValue<DateTimeOffset>(12)));
        }

        return rows;
    }

    /// <summary>The game's feed row, or null before the feed's first frame.</summary>
    public async Task<VoltaFeedRow?> ReadFeedAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT game_id, video_base, last_frame_at, jackpot_amount, jackpot_slots, jackpot_won, jackpot_seen_at
              FROM game.volta_feed WHERE game_id = $1
            """);
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new VoltaFeedRow(
            reader.GetInt16(0), NullableString(reader, 1), reader.GetFieldValue<DateTimeOffset>(2),
            reader.IsDBNull(3) ? null : reader.GetInt64(3), NullableString(reader, 4), reader.GetBoolean(5), NullableTime(reader, 6));
    }

    /// <summary>
    /// The provider's jackpot of <paramref name="gameId"/> as its lobby icon shows it (<c>/api100/gameapi/public/jackpot/all</c>, read once a
    /// boot; BEConfigLoaderView.ts:462-471 emits it as <c>update-jackpot-&lt;gid&gt;</c> to the icon's JackpotItemView): the amount the feed
    /// last saw — the number the game's own jackpot box shows (type 4). Display only: nobody is paid on it (Q-V7). None while the game's
    /// switch is closed or before the feed saw one: never a 0 made up.
    /// </summary>
    public async Task<long?> ReadIconJackpotAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT f.jackpot_amount
              FROM game.volta_feed AS f
              JOIN game.game_switch AS sw ON sw.game_id = f.game_id AND sw.open
             WHERE f.game_id = $1 AND f.jackpot_amount > 0
            """,
            IconStatement);
        command.Parameters.Add(Smallint(gameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
    }

    private NpgsqlCommand Command(NpgsqlConnection? connection, NpgsqlTransaction? transaction, string sql) =>
        connection is null ? dataSource.CreateCommand(sql) : new NpgsqlCommand(sql, connection, transaction);

    private static string? NullableString(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static DateTimeOffset? NullableTime(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter NullableText(string? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value is null ? DBNull.Value : value };

    private static NpgsqlParameter Boolean(bool value) => new() { NpgsqlDbType = NpgsqlDbType.Boolean, Value = value };

    private static NpgsqlParameter TimestampTz(DateTimeOffset value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value.ToUniversalTime() };

    private static NpgsqlParameter NullableTimestampTz(DateTimeOffset? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value is { } v ? v.ToUniversalTime() : DBNull.Value };
}

/// <summary>
/// <see cref="VoltaMatchStore"/>'s writes on one transaction of the caller's, with the instants the caller gives (a relay's receiving server:
/// the source's <c>last_frame_at</c> and <c>jackpot_seen_at</c>, docs/THIET-KE-NGUON-LIVE-CHUNG.md §8.4). The caller commits.
/// </summary>
public sealed class VoltaMatchWriter
{
    private readonly VoltaMatchStore _store;
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;

    internal VoltaMatchWriter(VoltaMatchStore store, NpgsqlConnection connection, NpgsqlTransaction transaction) =>
        (_store, _connection, _transaction) = (store, connection, transaction);

    /// <summary><see cref="VoltaMatchStore.RecordMatchAsync(VoltaMatchSighting, CancellationToken)"/>.</summary>
    public Task RecordMatchAsync(VoltaMatchSighting match, CancellationToken cancellationToken) =>
        _store.RecordMatchAsync(_connection, _transaction, match, cancellationToken);

    /// <summary><see cref="VoltaMatchStore.RecordFrameAsync(short, string?, CancellationToken)"/>, the frame seen at <paramref name="at"/>.</summary>
    public Task RecordFrameAsync(short gameId, string? videoBase, DateTimeOffset at, CancellationToken cancellationToken) =>
        _store.RecordFrameAsync(_connection, _transaction, gameId, videoBase, at, cancellationToken);

    /// <summary><see cref="VoltaMatchStore.RecordJackpotAsync(short, long, string, bool, CancellationToken)"/>, the jackpot seen at <paramref name="at"/>.</summary>
    public Task RecordJackpotAsync(short gameId, long amount, string slots, bool won, DateTimeOffset at, CancellationToken cancellationToken) =>
        _store.RecordJackpotAsync(_connection, _transaction, gameId, amount, slots, won, at, cancellationToken);
}

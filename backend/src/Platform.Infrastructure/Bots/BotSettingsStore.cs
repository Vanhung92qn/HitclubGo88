using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Bots;

/// <summary>What one read of the bot settings found: the versions after the ones a reader knew, and every cancel in its window.</summary>
/// <param name="Versions">New versions, by version, each with all its games.</param>
/// <param name="Cancelled">The versions cancelled before they held, from the oldest a reader needs.</param>
/// <param name="Floor">The oldest version a reader needs: the last that held before its window, or the first after it.</param>
public sealed record BotSettingsRead(IReadOnlyList<BotSettings> Versions, IReadOnlySet<long> Cancelled, long Floor);

/// <summary>A game host's read, as the admin page shows it: which version it applies, the newest it saw, what it refused.</summary>
public sealed record BotSettingsHostRead(string Host, long? AppliedVersion, long? NewestSeen, string? Refused, DateTimeOffset SeenAt);

/// <summary>The bot settings (V440) as the game hosts read them, and their reads as they report them.</summary>
public interface IBotSettingsStore
{
    /// <summary>
    /// The versions after <paramref name="knownVersion"/> from the oldest a reader needs — the last version that held more than
    /// <paramref name="window"/> ago (a name's stint and the business day reach back that far) — and the cancels from there.
    /// </summary>
    Task<BotSettingsRead> ReadAsync(long knownVersion, TimeSpan window, CancellationToken cancellationToken);

    /// <summary>What <paramref name="host"/> applies now: one row a host, written over at each read.</summary>
    Task ReportAsync(string host, long? appliedVersion, long? newestSeen, string? refused, CancellationToken cancellationToken);
}

/// <summary>The bot settings in PostgreSQL (docs/THIET-KE-QUAN-LY-BOT.md §4, §5).</summary>
public sealed class BotSettingsStore(NpgsqlDataSource dataSource) : IBotSettingsStore
{
    /// <summary>A read of a few rows by their keys: a host's settings loop asks it every few seconds.</summary>
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(5);

    // The oldest version a reader needs: the newest that held before the window, or the first one when none did.
    private const string FloorSql = """
        SELECT coalesce(
            (SELECT max(v.version) FROM game.bot_settings_version AS v WHERE v.effective_at <= now() - $1::interval),
            (SELECT min(v.version) FROM game.bot_settings_version AS v),
            0)
        """;

    internal const string GameColumns = """
        g.version, g.game_id, g.visible, g.seats_size, g.seats_stay, g.guests_size, g.guests_stay, g.day_permille, g.racers,
        g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
        g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
        """;

    public async Task<BotSettingsRead> ReadAsync(long knownVersion, TimeSpan window, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        // One snapshot for the three statements: a version and its games, saved in one transaction, are read whole or not at all.
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);

        long floor;
        await using (var command = new NpgsqlCommand(FloorSql, connection, transaction) { CommandTimeout = (int)Quick.TotalSeconds })
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = window });
            floor = (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var from = Math.Max(floor, knownVersion + 1);
        var heads = new List<(long Version, long? Base, DateTimeOffset EffectiveAt, long Reserve, DateTimeOffset CreatedAt, long? By, string? Note)>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT v.version, v.base_version, v.effective_at, v.reserve, v.created_at, v.created_by, v.note
              FROM game.bot_settings_version AS v
             WHERE v.version >= $1
             ORDER BY v.version
            """, connection, transaction) { CommandTimeout = (int)Quick.TotalSeconds })
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = from });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                heads.Add((
                    reader.GetInt64(0),
                    reader.IsDBNull(1) ? null : reader.GetInt64(1),
                    reader.GetFieldValue<DateTimeOffset>(2),
                    reader.GetInt32(3),
                    reader.GetFieldValue<DateTimeOffset>(4),
                    reader.IsDBNull(5) ? null : reader.GetInt64(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6)));
            }
        }

        var games = new Dictionary<long, List<BotGameSettings>>();
        if (heads.Count > 0)
        {
            await using var command = new NpgsqlCommand(
                $"SELECT {GameColumns} FROM game.bot_game_settings AS g WHERE g.version >= $1 ORDER BY g.version, g.game_id",
                connection, transaction) { CommandTimeout = (int)Quick.TotalSeconds };
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = from });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var version = reader.GetInt64(0);
                if (!games.TryGetValue(version, out var list))
                {
                    games[version] = list = [];
                }

                list.Add(ReadGame(reader));
            }
        }

        var cancelled = new HashSet<long>();
        await using (var command = new NpgsqlCommand(
            "SELECT c.version FROM game.bot_settings_cancel AS c WHERE c.version >= $1", connection, transaction) { CommandTimeout = (int)Quick.TotalSeconds })
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = floor });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                cancelled.Add(reader.GetInt64(0));
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        var versions = heads
            .Select(head => new BotSettings(head.Version, head.Base, head.EffectiveAt, head.Reserve, games.GetValueOrDefault(head.Version) ?? [], head.CreatedAt, head.By, head.Note))
            .ToList();
        return new BotSettingsRead(versions, cancelled, floor);
    }

    public async Task ReportAsync(string host, long? appliedVersion, long? newestSeen, string? refused, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO game.bot_settings_host (host, applied_version, newest_seen, refused, seen_at)
            VALUES ($1, $2, $3, $4, now())
            ON CONFLICT (host) DO UPDATE
               SET applied_version = EXCLUDED.applied_version, newest_seen = EXCLUDED.newest_seen,
                   refused = EXCLUDED.refused, seen_at = EXCLUDED.seen_at
            """, Quick);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = host.Length > 128 ? host[..128] : host });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)appliedVersion ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)newestSeen ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Text,
            Value = refused is null ? DBNull.Value : refused.Length > 1000 ? refused[..1000] : refused,
        });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    // One game's row: the GameColumns in order, from the version (0) on.
    internal static BotGameSettings ReadGame(NpgsqlDataReader reader) => new(
        GameId: reader.GetInt16(1),
        Visible: reader.GetBoolean(2),
        Seats: new CrowdPlace(reader.GetInt32(3), (double)reader.GetDecimal(4)),
        Guests: new CrowdPlace(reader.GetInt32(5), (double)reader.GetDecimal(6)),
        Day: reader.GetFieldValue<short[]>(7),
        Racers: reader.GetInt32(8),
        PerDeskMost: Short(reader, 9),
        BetPercent: Short(reader, 10),
        AudiencePeak: reader.IsDBNull(11) ? null : reader.GetInt32(11),
        ChatOn: reader.IsDBNull(12) ? null : reader.GetBoolean(12),
        ChatPerHour: reader.IsDBNull(13) ? null : reader.GetInt32(13),
        IconPermille: Short(reader, 14),
        TalkUnwatched: reader.IsDBNull(15) ? null : reader.GetBoolean(15),
        HistoryLines: Short(reader, 16),
        TipEverySeconds: Short(reader, 17),
        TipsPerMinute: Short(reader, 18),
        TopOn: reader.IsDBNull(19) ? null : reader.GetBoolean(19),
        LeaderLeast: reader.IsDBNull(20) ? null : reader.GetInt64(20),
        LeaderMost: reader.IsDBNull(21) ? null : reader.GetInt64(21));

    private static short? Short(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetInt16(ordinal);
}

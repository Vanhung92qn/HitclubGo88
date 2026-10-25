using System.Globalization;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Games.Crowd;

/// <summary>
/// The knobs of a game's crowd (P7c, V019 game.crowd_settings; docs/THIET-KE-P7C.md §14): the crowd director reads them at
/// every round. Amounts in coins, times in milliseconds, shares in percent; <see cref="HourlyPercent"/> holds 24 values,
/// local hours 0 to 23.
/// </summary>
public sealed record CrowdSettings(
    short GameId,
    bool Enabled,
    int PeakBettors,
    long PeakStake,
    IReadOnlyList<short> HourlyPercent,
    short JitterPercent,
    int ChunkMs,
    long ShareMax,
    long CounterCap,
    long CounterStepMax,
    short CounterPercent,
    int CounterQuietMs,
    DateTimeOffset ChangedAt,
    string ChangedBy)
{
    /// <summary>Big entries a round at the peak hour, both sides together (P7d, V026): 0, none — the entries are off.</summary>
    public short BigEntriesPeak { get; init; }

    /// <summary>A big entry's mean amount.</summary>
    public long BigStakeMean { get; init; } = 100_000_000;

    /// <summary>A big entry's most: 500 million at most, never under the mean.</summary>
    public long BigStakeMax { get; init; } = 500_000_000;
}

/// <summary>
/// Reads a game's crowd settings and changes one of them — the operator's worker command today, the admin pages later (owner,
/// 2026-10-13: "chỉnh trong admin bao nhiêu tùy thích"). The database bounds every value (V019's CHECKs): a value out of
/// bounds is refused there, never run.
/// </summary>
public sealed class CrowdSettingsStore(NpgsqlDataSource dataSource)
{
    /// <summary>The settings a person may change, by their names (the table's columns).</summary>
    public static readonly IReadOnlyList<string> Keys =
    [
        "enabled", "peak_bettors", "peak_stake", "hourly_percent", "jitter_percent", "chunk_ms", "share_max", "counter_cap",
        "counter_step_max", "counter_percent", "counter_quiet_ms", "big_entries_peak", "big_stake_mean", "big_stake_max",
    ];

    /// <summary>The game's crowd settings, or null if the game has no crowd.</summary>
    public async Task<CrowdSettings?> ReadAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap,
                   counter_step_max, counter_percent, counter_quiet_ms, changed_at, changed_by,
                   big_entries_peak, big_stake_mean, big_stake_max
              FROM game.crowd_settings
             WHERE game_id = $1
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new CrowdSettings(
            gameId,
            reader.GetBoolean(0),
            reader.GetInt32(1),
            reader.GetInt64(2),
            reader.GetFieldValue<short[]>(3),
            reader.GetInt16(4),
            reader.GetInt32(5),
            reader.GetInt64(6),
            reader.GetInt64(7),
            reader.GetInt64(8),
            reader.GetInt16(9),
            reader.GetInt32(10),
            reader.GetFieldValue<DateTimeOffset>(11),
            reader.GetString(12))
        {
            BigEntriesPeak = reader.GetInt16(13),
            BigStakeMean = reader.GetInt64(14),
            BigStakeMax = reader.GetInt64(15),
        };
    }

    /// <summary>
    /// Sets one setting, given as text the way a person types it — "true", "5000000000", or the 24 hours as
    /// "62,52,42,…". Returns false if the game has no crowd. An unknown setting or a value that is not of its kind throws
    /// <see cref="ArgumentException"/>; a value out of its bounds is refused by the database (check_violation).
    /// </summary>
    public async Task<bool> SetAsync(short gameId, string key, string value, string by, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(by);

        var parameter = key switch
        {
            "enabled" => bool.TryParse(value, out var enabled)
                ? new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = enabled }
                : throw NotOfItsKind(key, value, "true or false"),
            "peak_bettors" or "chunk_ms" or "counter_quiet_ms" => int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                ? new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = number }
                : throw NotOfItsKind(key, value, "a whole number"),
            "peak_stake" or "share_max" or "counter_cap" or "counter_step_max" or "big_stake_mean" or "big_stake_max" => long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var amount)
                ? new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = amount }
                : throw NotOfItsKind(key, value, "a whole number of coins"),
            "jitter_percent" or "counter_percent" => short.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var percent)
                ? new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = percent }
                : throw NotOfItsKind(key, value, "a whole percent"),
            "big_entries_peak" => short.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var entries)
                ? new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = entries }
                : throw NotOfItsKind(key, value, "a whole number of entries"),
            "hourly_percent" => new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = Hours(key, value) },
            _ => throw new ArgumentException($"'{key}' is no crowd setting; one of: {string.Join(", ", Keys)}.", nameof(key)),
        };

        // The column's name is the closed list's own, never what was typed.
        var column = Keys.Single(k => string.Equals(k, key, StringComparison.Ordinal));
        await using var command = dataSource.CreateCommand(
            $"UPDATE game.crowd_settings SET {column} = $2, changed_at = $3, changed_by = $4 WHERE game_id = $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(parameter);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>A setting as text, exactly as <see cref="SetAsync"/> takes it back.</summary>
    public static string TextOf(CrowdSettings settings, string key)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return key switch
        {
            "enabled" => settings.Enabled ? "true" : "false",
            "peak_bettors" => Invariant(settings.PeakBettors),
            "peak_stake" => Invariant(settings.PeakStake),
            "hourly_percent" => string.Join(',', settings.HourlyPercent.Select(hour => Invariant(hour))),
            "jitter_percent" => Invariant(settings.JitterPercent),
            "chunk_ms" => Invariant(settings.ChunkMs),
            "share_max" => Invariant(settings.ShareMax),
            "counter_cap" => Invariant(settings.CounterCap),
            "counter_step_max" => Invariant(settings.CounterStepMax),
            "counter_percent" => Invariant(settings.CounterPercent),
            "counter_quiet_ms" => Invariant(settings.CounterQuietMs),
            "big_entries_peak" => Invariant(settings.BigEntriesPeak),
            "big_stake_mean" => Invariant(settings.BigStakeMean),
            "big_stake_max" => Invariant(settings.BigStakeMax),
            _ => throw new ArgumentException($"'{key}' is no crowd setting; one of: {string.Join(", ", Keys)}.", nameof(key)),
        };
    }

    private static string Invariant(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static short[] Hours(string key, string value)
    {
        var parts = value.Split(',', StringSplitOptions.TrimEntries);
        var hours = new short[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!short.TryParse(parts[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out hours[i]))
            {
                throw NotOfItsKind(key, value, "24 whole percents separated by commas");
            }
        }

        return hours;
    }

    private static ArgumentException NotOfItsKind(string key, string value, string kind) =>
        new($"'{value}' is not {kind}, as {key} takes.", nameof(value));
}

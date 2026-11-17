using System.Net;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Backoffice;

/// <summary>The wallet bots' stock (V442 <c>game.admin_bot_wallets</c>).</summary>
/// <param name="Busy">Bots busy now by system: <c>card:&lt;gid&gt;</c>, <c>poker:&lt;gid&gt;</c>, <c>chan</c>, <c>coup</c>, <c>trenduoi</c>, <c>slot:&lt;gid&gt;</c>.</param>
public sealed record BotWallets(long Total, long Live, long Coins, long BusyBots, long Idle, IReadOnlyDictionary<string, long> Busy, IReadOnlyList<BotWalletBand> Bands);

/// <summary>Wallet bots whose balance is in [Least; Most) (Most null: no top).</summary>
public sealed record BotWalletBand(long Least, long? Most, long Bots, long Coins);

/// <summary>A Tài Xỉu crowd pool: real coins betting under the crowd's names.</summary>
public sealed record BotCrowdPool(short GameId, short Side, long PlayerId, string Name, long Balance);

/// <summary>Tài Xỉu's crowd as the page shows it: its settings row (as stored) and its pools.</summary>
public sealed record BotCrowdPools(JsonElement? Settings, IReadOnlyList<BotCrowdPool> Pools);

/// <summary>A version with whether it was cancelled before it held.</summary>
public sealed record BotSettingsVersion(BotSettings Settings, bool Cancelled);

/// <summary>What a save did.</summary>
public enum BotSettingsSaveOutcome
{
    /// <summary>Saved: it holds from its effective time on every host.</summary>
    Saved,

    /// <summary>Another save landed on the same base first: read again and redo.</summary>
    Conflict,

    /// <summary>It breaks a rule: nothing saved (the problems say which).</summary>
    Refused,

    /// <summary>Nothing changed: nothing saved.</summary>
    Unchanged,
}

public sealed record BotSettingsSave(BotSettingsSaveOutcome Outcome, long? Version, DateTimeOffset? EffectiveAt, IReadOnlyList<string> Problems);

/// <summary>
/// The admin page "Bot & bàn ảo" (docs/THIET-KE-QUAN-LY-BOT.md §9): the bot settings' versions and every host's read, the crowd's
/// names, the wallet bots' stock and Tài Xỉu's crowd — and the one way to change the settings: a new version, the next of its base,
/// held 90 s later on every host, audited in the same transaction.
/// </summary>
public sealed class BotAdmin(NpgsqlDataSource dataSource, TimeProvider time)
{
    /// <summary>How long after a save a version holds: every host reads its settings every 10 s (V440 asks for 60 at least).</summary>
    public static readonly TimeSpan HoldsAfter = TimeSpan.FromSeconds(90);

    /// <summary>How long the crowd's names are kept between two reads: names are made by a worker command, rarely.</summary>
    public static readonly TimeSpan NamesKeptFor = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(10);

    // The crowd's names as last read, and when: the one piece of state, swapped whole.
    private volatile NamesRead? _names;

    /// <summary>The newest <paramref name="newest"/> versions with their games, newest first, each with whether it was cancelled.</summary>
    public async Task<IReadOnlyList<BotSettingsVersion>> VersionsAsync(int newest, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(newest);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);

        var heads = new List<(long Version, long? Base, DateTimeOffset Effective, long Reserve, DateTimeOffset Created, long? By, string? Note, bool Cancelled)>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT v.version, v.base_version, v.effective_at, v.reserve, v.created_at, v.created_by, v.note,
                   EXISTS (SELECT 1 FROM game.bot_settings_cancel AS c WHERE c.version = v.version)
              FROM game.bot_settings_version AS v
             ORDER BY v.version DESC
             LIMIT $1
            """, connection, transaction) { CommandTimeout = (int)Quick.TotalSeconds })
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = newest });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                heads.Add((reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1), reader.GetFieldValue<DateTimeOffset>(2), reader.GetInt32(3),
                    reader.GetFieldValue<DateTimeOffset>(4), reader.IsDBNull(5) ? null : reader.GetInt64(5), reader.IsDBNull(6) ? null : reader.GetString(6),
                    reader.GetBoolean(7)));
            }
        }

        var games = new Dictionary<long, List<BotGameSettings>>();
        if (heads.Count > 0)
        {
            await using var command = new NpgsqlCommand(
                $"SELECT {BotSettingsStore.GameColumns} FROM game.bot_game_settings AS g WHERE g.version >= $1 ORDER BY g.version, g.game_id",
                connection, transaction) { CommandTimeout = (int)Quick.TotalSeconds };
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = heads[^1].Version });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var version = reader.GetInt64(0);
                if (!games.TryGetValue(version, out var list))
                {
                    games[version] = list = [];
                }

                list.Add(BotSettingsStore.ReadGame(reader));
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return [.. heads.Select(head => new BotSettingsVersion(
            new BotSettings(head.Version, head.Base, head.Effective, head.Reserve, games.GetValueOrDefault(head.Version) ?? [], head.Created, head.By, head.Note),
            head.Cancelled))];
    }

    /// <summary>The admins' usernames by id: who saved a version.</summary>
    public async Task<IReadOnlyDictionary<long, string>> AdminNamesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT u.id, u.username FROM backoffice.admin_user AS u", Quick);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var names = new Dictionary<long, string>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names[reader.GetInt64(0)] = reader.GetString(1);
        }

        return names;
    }

    /// <summary>Every game host's last read.</summary>
    public async Task<IReadOnlyList<BotSettingsHostRead>> HostsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT h.host, h.applied_version, h.newest_seen, h.refused, h.seen_at FROM game.bot_settings_host AS h ORDER BY h.seen_at DESC", Quick);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var hosts = new List<BotSettingsHostRead>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            hosts.Add(new BotSettingsHostRead(
                reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetInt64(2),
                reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetFieldValue<DateTimeOffset>(4)));
        }

        return hosts;
    }

    /// <summary>The crowd's names as every host splits them (V442), read again every <see cref="NamesKeptFor"/>.</summary>
    public async Task<IReadOnlyList<CrowdIdentity>> CrowdNamesAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (_names is { } kept && now - kept.At < NamesKeptFor)
        {
            return kept.Names;
        }

        await using var command = dataSource.CreateCommand("SELECT id FROM game.admin_bot_crowd_ids()", Quick);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var names = new List<CrowdIdentity>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            // A name's creation time matters to Tài Xỉu's rounds only, never to where it shows.
            names.Add(new CrowdIdentity(reader.GetInt64(0), DateTimeOffset.UnixEpoch));
        }

        _names = new NamesRead(now, names);
        return names;
    }

    /// <summary>The wallet bots' stock now (V442); a login lives if used within <paramref name="idleLimit"/>.</summary>
    public async Task<BotWallets> WalletsAsync(TimeSpan idleLimit, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var command = dataSource.CreateCommand("SELECT game.admin_bot_wallets($1, $2)", Quick);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now - idleLimit });
        var json = (string)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return new BotWallets(
            root.GetProperty("total").GetInt64(),
            root.GetProperty("live").GetInt64(),
            root.GetProperty("coins").GetInt64(),
            root.GetProperty("busyBots").GetInt64(),
            root.GetProperty("idle").GetInt64(),
            root.GetProperty("busy").EnumerateObject().ToDictionary(property => property.Name, property => property.Value.GetInt64()),
            [.. root.GetProperty("bands").EnumerateArray().Select(band => new BotWalletBand(
                band.GetProperty("least").GetInt64(),
                band.GetProperty("most").ValueKind == JsonValueKind.Null ? null : band.GetProperty("most").GetInt64(),
                band.GetProperty("bots").GetInt64(),
                band.GetProperty("coins").GetInt64()))]);
    }

    /// <summary>Tài Xỉu's crowd: its settings row and its pools (V442).</summary>
    public async Task<BotCrowdPools> CrowdPoolsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT game.admin_bot_crowd_pools()", Quick);
        var json = (string)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var settings = root.GetProperty("settings");
        return new BotCrowdPools(
            settings.ValueKind == JsonValueKind.Null ? null : settings.Clone(),
            [.. root.GetProperty("pools").EnumerateArray().Select(pool => new BotCrowdPool(
                pool.GetProperty("gameId").GetInt16(), pool.GetProperty("side").GetInt16(), pool.GetProperty("playerId").GetInt64(),
                pool.GetProperty("name").GetString() ?? "", pool.GetProperty("balance").GetInt64()))]);
    }

    /// <summary>
    /// Saves a new version: <paramref name="games"/> replace their game's knobs in <paramref name="baseVersion"/> (a game not given
    /// keeps its own), <paramref name="reserve"/> the crowd's reserve when given. Checked against every rule before anything is
    /// written; the next of its base or nothing (another save landed first: <see cref="BotSettingsSaveOutcome.Conflict"/>); held
    /// <see cref="HoldsAfter"/> later; audited in the same transaction.
    /// </summary>
    public async Task<BotSettingsSave> SaveAsync(
        long baseVersion, IReadOnlyList<BotGameSettings> games, long? reserve, string? note,
        long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(games);
        // The chain goes on from the newest version, cancelled or not; the content from the newest that was not cancelled.
        var versions = await VersionsAsync(20, cancellationToken).ConfigureAwait(false);
        if (versions.Count == 0 || versions[0].Settings.Version != baseVersion || versions.FirstOrDefault(version => !version.Cancelled) is not { } standing)
        {
            return new BotSettingsSave(BotSettingsSaveOutcome.Conflict, null, null, []);
        }

        var current = standing.Settings;
        var proposed = Proposed(current, games, reserve, time.GetUtcNow() + HoldsAfter, baseVersion);
        var problems = proposed.Problems();
        if (problems.Count > 0)
        {
            return new BotSettingsSave(BotSettingsSaveOutcome.Refused, null, null, problems);
        }

        var changes = Changes(current, proposed);
        if (changes.Count == 0)
        {
            return new BotSettingsSave(BotSettingsSaveOutcome.Unchanged, null, null, []);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        DateTimeOffset effectiveAt;
        try
        {
            await using (var command = new NpgsqlCommand(
                """
                INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
                VALUES ($1, $2, now() + $3::interval, $4, $5, $6)
                RETURNING effective_at
                """, connection, transaction) { CommandTimeout = (int)Quick.TotalSeconds })
            {
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = baseVersion + 1 });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = baseVersion });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = HoldsAfter });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = checked((int)proposed.Reserve) });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = actorUserId });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)Trimmed(note) ?? DBNull.Value });
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                effectiveAt = reader.GetFieldValue<DateTimeOffset>(0);
            }

            foreach (var game in proposed.Games.Values.OrderBy(game => game.GameId))
            {
                await InsertGameAsync(connection, transaction, baseVersion + 1, game, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (PostgresException fault) when (fault.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // Another save took the next version first.
            return new BotSettingsSave(BotSettingsSaveOutcome.Conflict, null, null, []);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "bots.settings.save", $"version:{baseVersion + 1}",
            JsonSerializer.Serialize(new { by = actorUsername, baseVersion, version = baseVersion + 1, effectiveAt, note = Trimmed(note), changes }),
            ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new BotSettingsSave(BotSettingsSaveOutcome.Saved, baseVersion + 1, effectiveAt, []);
    }

    /// <summary>Cancels <paramref name="version"/> before it holds (the newest only, a minute or more before its time). False when too late.</summary>
    public async Task<bool> CancelAsync(long version, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var command = new NpgsqlCommand(
                "INSERT INTO game.bot_settings_cancel (version, cancelled_by) VALUES ($1, $2)", connection, transaction) { CommandTimeout = (int)Quick.TotalSeconds };
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = version });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = actorUserId });
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException fault) when (fault.SqlState is PostgresErrorCodes.CheckViolation or PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation)
        {
            return false;
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "bots.settings.cancel", $"version:{version}",
            JsonSerializer.Serialize(new { by = actorUsername, version }), ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Sets Tài Xỉu's crowd's numbers (V444): how many bet at the evening's peak, the share of that each hour (24 values, 0–100), the
    /// big players' entries at the peak. The money knobs stay the worker command's. The table's checks bound every value: a value out
    /// of them is refused (false) and nothing changes. Audited, before and after, in the same transaction.
    /// </summary>
    public async Task<bool> SetCrowdAsync(
        int peakBettors, IReadOnlyList<short> hourlyPercent, short bigEntriesPeak, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hourlyPercent);
        if (hourlyPercent.Count != CrowdDay.Hours)
        {
            return false;
        }

        var before = await CrowdPoolsAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var command = new NpgsqlCommand("SELECT game.admin_set_crowd_settings($1, $2, $3, $4)", connection, transaction)
                { CommandTimeout = (int)Quick.TotalSeconds };
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = peakBettors });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = hourlyPercent.ToArray() });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = bigEntriesPeak });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = $"admin:{actorUsername}" });
            if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                return false;
            }
        }
        catch (PostgresException fault) when (fault.SqlState == PostgresErrorCodes.CheckViolation)
        {
            return false;
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "bots.crowd.set", "game:100",
            JsonSerializer.Serialize(new { by = actorUsername, before = before.Settings, peakBettors, hourlyPercent, bigEntriesPeak }),
            ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    /// <summary>The version a save would make: the base with <paramref name="games"/> in place, from <paramref name="effectiveAt"/>.</summary>
    public static BotSettings Proposed(BotSettings current, IReadOnlyList<BotGameSettings> games, long? reserve, DateTimeOffset effectiveAt, long? baseVersion = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(games);
        var merged = current.Games.ToDictionary(game => game.Key, game => game.Value);
        foreach (var game in games)
        {
            merged[game.GameId] = game;
        }

        var after = baseVersion ?? current.Version;
        return new BotSettings(after + 1, after, effectiveAt, reserve ?? current.Reserve, merged.Values);
    }

    /// <summary>What differs between two versions, knob by knob: <c>{game, knob, from, to}</c> (game 0: the reserve).</summary>
    public static IReadOnlyList<BotSettingChange> Changes(BotSettings before, BotSettings after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var changes = new List<BotSettingChange>();
        if (before.Reserve != after.Reserve)
        {
            changes.Add(new BotSettingChange(0, "reserve", before.Reserve.ToString(System.Globalization.CultureInfo.InvariantCulture), after.Reserve.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        foreach (var game in before.Games.Keys.Union(after.Games.Keys).Order())
        {
            var a = before.Of(game);
            var b = after.Of(game);
            foreach (var (knob, from, to) in Knobs(a).Zip(Knobs(b), (x, y) => (x.Knob, x.Value, y.Value)))
            {
                if (from != to)
                {
                    changes.Add(new BotSettingChange(game, knob, from, to));
                }
            }
        }

        return changes;
    }

    // Every knob of a game as text, in one order; a game missing is every knob empty.
    private static IEnumerable<(string Knob, string? Value)> Knobs(BotGameSettings? game)
    {
        static string? Of(object? value) => value switch
        {
            null => null,
            bool flag => flag ? "true" : "false",
            double number => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
            IFormattable number => number.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            _ => value.ToString(),
        };

        yield return ("visible", Of(game?.Visible));
        yield return ("seatsSize", Of(game?.Seats.Size));
        yield return ("seatsStay", Of(game?.Seats.StayMinutes));
        yield return ("guestsSize", Of(game?.Guests.Size));
        yield return ("guestsStay", Of(game?.Guests.StayMinutes));
        yield return ("day", game is null ? null : string.Join(',', game.Day));
        yield return ("racers", Of(game?.Racers));
        yield return ("perDeskMost", Of(game?.PerDeskMost));
        yield return ("betPercent", Of(game?.BetPercent));
        yield return ("audiencePeak", Of(game?.AudiencePeak));
        yield return ("chatOn", Of(game?.ChatOn));
        yield return ("chatPerHour", Of(game?.ChatPerHour));
        yield return ("iconPermille", Of(game?.IconPermille));
        yield return ("talkUnwatched", Of(game?.TalkUnwatched));
        yield return ("historyLines", Of(game?.HistoryLines));
        yield return ("tipEverySeconds", Of(game?.TipEverySeconds));
        yield return ("tipsPerMinute", Of(game?.TipsPerMinute));
        yield return ("topOn", Of(game?.TopOn));
        yield return ("leaderLeast", Of(game?.LeaderLeast));
        yield return ("leaderMost", Of(game?.LeaderMost));
    }

    private static string? Trimmed(string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
        {
            return null;
        }

        var trimmed = note.Trim();
        return trimmed.Length > 200 ? trimmed[..200] : trimmed;
    }

    private static async Task InsertGameAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long version, BotGameSettings game, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO game.bot_game_settings (
                version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched, history_lines,
                tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17, $18, $19, $20, $21, $22)
            """, connection, transaction) { CommandTimeout = (int)Quick.TotalSeconds };
        void Add(NpgsqlDbType type, object? value) => command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = type, Value = value ?? DBNull.Value });
        Add(NpgsqlDbType.Bigint, version);
        Add(NpgsqlDbType.Smallint, game.GameId);
        Add(NpgsqlDbType.Boolean, game.Visible);
        Add(NpgsqlDbType.Integer, checked((int)game.Seats.Size));
        Add(NpgsqlDbType.Numeric, (decimal)game.Seats.StayMinutes);
        Add(NpgsqlDbType.Integer, checked((int)game.Guests.Size));
        Add(NpgsqlDbType.Numeric, (decimal)game.Guests.StayMinutes);
        Add(NpgsqlDbType.Array | NpgsqlDbType.Smallint, game.Day.ToArray());
        Add(NpgsqlDbType.Integer, checked((int)game.Racers));
        Add(NpgsqlDbType.Smallint, game.PerDeskMost);
        Add(NpgsqlDbType.Smallint, game.BetPercent);
        Add(NpgsqlDbType.Integer, game.AudiencePeak);
        Add(NpgsqlDbType.Boolean, game.ChatOn);
        Add(NpgsqlDbType.Integer, game.ChatPerHour);
        Add(NpgsqlDbType.Smallint, game.IconPermille);
        Add(NpgsqlDbType.Boolean, game.TalkUnwatched);
        Add(NpgsqlDbType.Smallint, game.HistoryLines);
        Add(NpgsqlDbType.Smallint, game.TipEverySeconds);
        Add(NpgsqlDbType.Smallint, game.TipsPerMinute);
        Add(NpgsqlDbType.Boolean, game.TopOn);
        Add(NpgsqlDbType.Bigint, game.LeaderLeast);
        Add(NpgsqlDbType.Bigint, game.LeaderMost);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed record NamesRead(DateTimeOffset At, IReadOnlyList<CrowdIdentity> Names);
}

/// <summary>One knob that a save changes: <see cref="GameId"/> 0 for the crowd's reserve.</summary>
public sealed record BotSettingChange(short GameId, string Knob, string? From, string? To);

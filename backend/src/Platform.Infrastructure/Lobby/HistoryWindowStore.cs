using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// A player's own bet-history window (V843's lobby.history_setting): the retention they picked, in seconds — null while they picked none —,
/// and when they last pressed "XOÁ", null while they never cleared.
/// </summary>
public sealed record HistoryWindow(int? BetRetentionSeconds, int? InvRetentionSeconds, DateTimeOffset? ClearedAt);

/// <summary>
/// The generation-B client's "tự xoá lịch sử cược" (ticket 06 item 5, the lead's way C): what the player asked to be left out of their own
/// history pages, and nothing else. The settings popup picks a window out of the client's ten (T607/RMCDeleteLSCConfig.ts:7
/// <c>lsTimeSec</c>, in SECONDS, 0 its "Không lưu lịch sử"); the button marks "cleared now".
/// <list type="bullet">
/// <item>🔴 Nothing here deletes a row. The history pages leave lines out, at one place (SimmsJsonRest.HistorySetting.cs); the rounds, the
/// spins, the tickets, the ledger and every admin page stay whole.</item>
/// <item>A player who asked for nothing has no row: <see cref="CutAsync"/> is null and their history is whole. The window is the player's
/// choice, so it bites only once they chose it (the lead, 27/12) — a row written by the button alone carries the mark and no window.</item>
/// <item>A window the client cannot show is refused, never stored (rule 16): <see cref="SaveAsync"/> writes nothing and says so. The
/// table's CHECK is the backstop.</item>
/// </list>
/// </summary>
public sealed class HistoryWindowStore(NpgsqlDataSource dataSource, TimeProvider time)
{
    /// <summary>The client's ten windows, in seconds, in its own order (RMCDeleteLSCConfig.ts:7); 0 keeps nothing.</summary>
    public static readonly int[] Windows = [86400, 43200, 21600, 10800, 3600, 1800, 900, 300, 60, 0];

    /// <summary>What a player who picked no window is told: the longest the client can show. No window of theirs hides anything.</summary>
    public const int UnchosenSeconds = 86400;

    /// <summary>Whether <paramref name="seconds"/> is one of the client's ten.</summary>
    public static bool IsWindow(int seconds) => Array.IndexOf(Windows, seconds) >= 0;

    /// <summary>The player's row, null while they have none.</summary>
    public async Task<HistoryWindow?> ReadAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT s.bet_retention_seconds, s.inv_retention_seconds, s.bet_cleared_at
              FROM lobby.history_setting AS s
             WHERE s.player_id = $1
            """);
        command.Parameters.Add(Bigint(playerId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new HistoryWindow(
            await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt32(0),
            await reader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt32(1),
            await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? null : reader.GetFieldValue<DateTimeOffset>(2));
    }

    /// <summary>
    /// The oldest moment a line of this player's bet history is still shown: everything of theirs placed at or before it is left out. Null
    /// when nothing of theirs is hidden — no row, or a row with no window and no mark.
    /// </summary>
    public async Task<DateTimeOffset?> CutAsync(long playerId, CancellationToken cancellationToken)
    {
        if (await ReadAsync(playerId, cancellationToken).ConfigureAwait(false) is not { } window)
        {
            return null;
        }

        // The window moves with the clock; the mark stands still. Whichever hides more is the cut.
        var kept = window.BetRetentionSeconds is { } seconds ? time.GetUtcNow() - TimeSpan.FromSeconds(seconds) : (DateTimeOffset?)null;
        return (kept, window.ClearedAt) switch
        {
            ({ } edge, { } cleared) => cleared > edge ? cleared : edge,
            ({ } edge, null) => edge,
            (null, var cleared) => cleared,
        };
    }

    /// <summary>
    /// The windows the player picked. <paramref name="invRetentionSeconds"/> is null where the client sent none (it sends the transaction
    /// history's only sometimes: AutoDeleteHistory.ts:237-239), and what is stored then stays. False: a window the client cannot show —
    /// nothing written.
    /// </summary>
    public async Task<bool> SaveAsync(long playerId, int betRetentionSeconds, int? invRetentionSeconds, CancellationToken cancellationToken)
    {
        if (!IsWindow(betRetentionSeconds) || (invRetentionSeconds is { } inv && !IsWindow(inv)))
        {
            return false;
        }

        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO lobby.history_setting (player_id, bet_retention_seconds, inv_retention_seconds)
            VALUES ($1, $2, $3)
            ON CONFLICT (player_id) DO UPDATE
               SET bet_retention_seconds = EXCLUDED.bet_retention_seconds,
                   inv_retention_seconds = COALESCE(EXCLUDED.inv_retention_seconds, lobby.history_setting.inv_retention_seconds),
                   changed_at = clock_timestamp()
            """);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Integer(betRetentionSeconds));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (object?)invRetentionSeconds ?? DBNull.Value });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// "XOÁ": from now on the player's history pages start after this moment. A row of their own is written for it, with no window: clearing
    /// hides what came before and keeps everything that comes after.
    /// </summary>
    public async Task ClearBetsAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO lobby.history_setting (player_id, bet_cleared_at)
            VALUES ($1, clock_timestamp())
            ON CONFLICT (player_id) DO UPDATE
               SET bet_cleared_at = clock_timestamp(),
                   changed_at = clock_timestamp()
            """);
        command.Parameters.Add(Bigint(playerId));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };
}

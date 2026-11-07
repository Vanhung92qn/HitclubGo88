using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// Where the feed records the upstream rounds (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3). An interface so the bring-up probe
/// can watch the feed against a console store, with no database.
/// </summary>
public interface ILiveRoundStore
{
    /// <summary>Records a round open for betting (phase 1), idempotent while it is still open.</summary>
    Task OpenAsync(
        int gameId, long sessionId, DateTimeOffset? betOpenAt, DateTimeOffset? betCloseAt, int? timeBet,
        bool isJackpot, string? dealerName, CancellationToken cancellationToken);

    /// <summary>Records a round's Dealer result (phase 2), first write wins.</summary>
    Task<LiveSettleOutcome> SettleAsync(
        int gameId, long sessionId, string resultRaw, string? resultJson, string? betTypeResult,
        string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, CancellationToken cancellationToken);
}

/// <summary>
/// Writes the upstream round mirror <c>game.live_round</c> (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3): the feed opens a round
/// (1955) and settles it with the Dealer's result (1956). The result is written ONCE — a second, differing result from
/// upstream never overwrites what our settlement may already have paid out on (the feed logs that anomaly). The game host
/// (Pha C) reads these rows to run and settle our players' bets.
/// </summary>
public sealed class LiveRoundStore(NpgsqlDataSource dataSource) : ILiveRoundStore
{
    /// <summary>
    /// Records a round open for betting (phase 1). Idempotent: seen again while still open, its window and dealer are
    /// refreshed; once a result is in (phase 2), nothing here changes it.
    /// </summary>
    public async Task OpenAsync(
        int gameId, long sessionId, DateTimeOffset? betOpenAt, DateTimeOffset? betCloseAt, int? timeBet,
        bool isJackpot, string? dealerName, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet, is_jackpot, dealer_name)
            VALUES ($1, $2, 1, $3, $4, $5, $6, $7)
            ON CONFLICT (game_id, session_id) DO UPDATE
               SET bet_open_at = EXCLUDED.bet_open_at,
                   bet_close_at = EXCLUDED.bet_close_at,
                   time_bet = EXCLUDED.time_bet,
                   is_jackpot = EXCLUDED.is_jackpot,
                   dealer_name = EXCLUDED.dealer_name,
                   updated_at = now()
             WHERE game.live_round.phase = 1
            """);
        command.Parameters.Add(Integer(gameId));
        command.Parameters.Add(Bigint(sessionId));
        command.Parameters.Add(NullableTimestampTz(betOpenAt));
        command.Parameters.Add(NullableTimestampTz(betCloseAt));
        command.Parameters.Add(NullableInteger(timeBet));
        command.Parameters.Add(Boolean(isJackpot));
        command.Parameters.Add(NullableText(dealerName));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Records a round's Dealer result (phase 2), first write wins. Returns whether it settled the round, or found one
    /// already settled — with the same result or (an upstream anomaly) a different one, whose stored result it carries back.
    /// </summary>
    public async Task<LiveSettleOutcome> SettleAsync(
        int gameId, long sessionId, string resultRaw, string? resultJson, string? betTypeResult,
        string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, CancellationToken cancellationToken)
    {
        await using (var upsert = dataSource.CreateCommand(
            """
            INSERT INTO game.live_round
                (game_id, session_id, phase, result_raw, result, bet_type_result, jackpot_raw, is_jackpot, result_at)
            VALUES ($1, $2, 2, $3, $4::jsonb, $5, $6, $7, $8)
            ON CONFLICT (game_id, session_id) DO UPDATE
               SET phase = 2,
                   result_raw = EXCLUDED.result_raw,
                   result = EXCLUDED.result,
                   bet_type_result = EXCLUDED.bet_type_result,
                   jackpot_raw = EXCLUDED.jackpot_raw,
                   is_jackpot = EXCLUDED.is_jackpot,
                   result_at = EXCLUDED.result_at,
                   updated_at = now()
             WHERE game.live_round.result_raw IS NULL
            RETURNING result_raw
            """))
        {
            upsert.Parameters.Add(Integer(gameId));
            upsert.Parameters.Add(Bigint(sessionId));
            upsert.Parameters.Add(Text(resultRaw));
            upsert.Parameters.Add(NullableText(resultJson));
            upsert.Parameters.Add(NullableText(betTypeResult));
            upsert.Parameters.Add(NullableText(jackpotRaw));
            upsert.Parameters.Add(Boolean(isJackpot));
            upsert.Parameters.Add(TimestampTz(resultAt));
            var settled = await upsert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            if (settled is not null)
            {
                return new LiveSettleOutcome(LiveSettleResult.Settled, resultRaw);
            }
        }

        // The round already carried a result: it was not ours to write. Read it to say whether upstream just contradicted it.
        var existing = await ReadResultRawAsync(gameId, sessionId, cancellationToken).ConfigureAwait(false);
        var same = string.Equals(existing, resultRaw, StringComparison.Ordinal);
        return new LiveSettleOutcome(same ? LiveSettleResult.AlreadySameResult : LiveSettleResult.AlreadyDifferentResult, existing);
    }

    private async Task<string?> ReadResultRawAsync(int gameId, long sessionId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT result_raw FROM game.live_round WHERE game_id = $1 AND session_id = $2");
        command.Parameters.Add(Integer(gameId));
        command.Parameters.Add(Bigint(sessionId));
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value as string;
    }

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter NullableInteger(int? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter NullableText(string? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Boolean(bool value) => new() { NpgsqlDbType = NpgsqlDbType.Boolean, Value = value };

    private static NpgsqlParameter TimestampTz(DateTimeOffset value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter NullableTimestampTz(DateTimeOffset? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)value ?? DBNull.Value };
}

/// <summary>What <see cref="LiveRoundStore.SettleAsync"/> did.</summary>
public enum LiveSettleResult
{
    /// <summary>This result settled the round (it was open).</summary>
    Settled,

    /// <summary>The round was already settled with the same result — a harmless repeat.</summary>
    AlreadySameResult,

    /// <summary>🔴 The round was already settled with a DIFFERENT result: an upstream anomaly the feed logs, never overwrites.</summary>
    AlreadyDifferentResult,
}

/// <summary>The outcome of a settle, with the result string now stored for the round.</summary>
public readonly record struct LiveSettleOutcome(LiveSettleResult Result, string? StoredResultRaw);

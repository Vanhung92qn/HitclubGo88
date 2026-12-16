using Npgsql;
using NpgsqlTypes;
using Platform.Core.Live;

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

    /// <summary>
    /// Records a round open for betting with the id its upstream names it by on the wire (C5's <c>roundId</c>, beside the round
    /// number that is the session id; docs/THIET-KE-LIVE.md §4.4). A store that keeps no key — the live monitor's, in memory —
    /// takes the plain <see cref="OpenAsync"/>.
    /// </summary>
    Task OpenWithKeyAsync(
        int gameId, long sessionId, string? roundKey, DateTimeOffset? betOpenAt, DateTimeOffset? betCloseAt, int? timeBet,
        bool isJackpot, string? dealerName, CancellationToken cancellationToken) =>
        OpenAsync(gameId, sessionId, betOpenAt, betCloseAt, timeBet, isJackpot, dealerName, cancellationToken);

    /// <summary>Records a round's Dealer result (phase 2), first write wins.</summary>
    Task<LiveSettleOutcome> SettleAsync(
        int gameId, long sessionId, string resultRaw, string? resultJson, string? betTypeResult,
        string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, CancellationToken cancellationToken);

    /// <summary>
    /// Records a round's Dealer result seen in a table's history (Sunwin's <c>htr</c> of 1950), with when its betting opened as that row
    /// says (<c>st</c>): what the pages show of the round (htr[].st, TaiXiuLiveStreamController.ts:1206). A store that keeps no open time —
    /// the live monitor's, in memory — takes the plain <see cref="SettleAsync"/>.
    /// </summary>
    Task<LiveSettleOutcome> SettleFromHistoryAsync(
        int gameId, long sessionId, DateTimeOffset? betOpenAt, string resultRaw, string? resultJson, string? betTypeResult,
        string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, CancellationToken cancellationToken) =>
        SettleAsync(gameId, sessionId, resultRaw, resultJson, betTypeResult, jackpotRaw, isJackpot, resultAt, cancellationToken);

    /// <summary>
    /// Records what upstream says of an OPEN round's jackpot (docs/THIET-KE-LIVE.md §5.14; Sunwin: 1955's amount, 1962's jackpot result,
    /// 1956's amount and contribution, just before its result). Each value is written once and only while the round is open; a value
    /// already there is kept. A round not yet open is left alone: the share-out pays only on the amount the round opened with. A
    /// store that keeps no jackpot — the live monitor's, in memory — takes this no-op.
    /// </summary>
    Task RecordJackpotAsync(int gameId, long sessionId, LiveJackpotSighting sighting, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    /// <summary>
    /// Records that a lightning table's Dealer has LOCKED an open round (live-core-11): <c>locked_at</c>, the database's clock, written once
    /// — no round of ours opens and no bet is taken on it from then on —, and <paramref name="lightning"/> (its one form,
    /// <see cref="LiveLightning"/>) as the pages may show it while the round has no result: it may change until the result, which brings
    /// the final one. Null: none readable yet, the one shown is kept. False when the round is not known open here. A store that keeps no
    /// lock — the live monitor's, in memory — takes this no-op.
    /// </summary>
    Task<bool> RecordLockAsync(int gameId, long sessionId, string? lightning, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    /// <summary>
    /// Records a LIGHTNING table's Dealer result (phase 2), first write wins, as '&lt;result&gt;|&lt;lightning&gt;' with the multipliers
    /// of the very frame that brought the result — a 101 'result'/'starting' frame or a history row; never a 104, which carries none —;
    /// a table whose slot names its lightning (live-core-15) with its 104 or history row and the lightning of the round's slot. The round's
    /// lightning becomes that one and is kept. A store that keeps no lightning composes what it is given.
    /// </summary>
    Task<LiveSettleOutcome> SettleWithLightningAsync(
        int gameId, long sessionId, string resultRaw, string lightning, string? resultJson,
        string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, CancellationToken cancellationToken) =>
        SettleAsync(gameId, sessionId, LiveLightning.Compose(resultRaw, lightning), resultJson, betTypeResult: null, jackpotRaw, isJackpot, resultAt, cancellationToken);
}

/// <summary>
/// One sighting of a round's jackpot: what a frame says, the rest null. <paramref name="Amount"/> is the jackpot as the round opened
/// (Sunwin 1955; a C5 table's <c>jackpotAmounts</c> meter, or its GRAND tier), <paramref name="AmountAtResult"/> as its result came
/// (Sunwin 1956), <paramref name="Accumulation"/> the round's contribution (1956), <paramref name="MinorAmount"/> a two-tier C5 table's
/// MINOR meter (Xóc Đĩa JP's <c>minorJP</c>), <paramref name="Raw"/> the jackpot result string (Sunwin 1962/1956: "3,4", "5,3,2,1"; a C5
/// table's <c>jackpot</c> slot comma-joined, or a slotless table's placeholder).
/// </summary>
public sealed record LiveJackpotSighting(
    long? Amount = null, long? AmountAtResult = null, long? Accumulation = null, string? Raw = null, long? MinorAmount = null)
{
    /// <summary>Whether the frame said anything of the jackpot.</summary>
    public bool IsEmpty => Amount is null && AmountAtResult is null && Accumulation is null && MinorAmount is null && string.IsNullOrEmpty(Raw);
}

/// <summary>
/// Writes the upstream round mirror <c>game.live_round</c> (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3): the feed opens a round
/// (1955) and settles it with the Dealer's result (1956). The result is written ONCE — a second, differing result from
/// upstream never overwrites what our settlement may already have paid out on: it is kept in <c>game.live_round_conflict</c>
/// (docs/THIET-KE-LIVE.md §4.4), and the database asserts the write-once itself (V353). The game host (Pha C) reads these rows
/// to run and settle our players' bets.
/// </summary>
public sealed class LiveRoundStore(NpgsqlDataSource dataSource) : ILiveRoundStore
{
    /// <summary>The games whose results carry a lightning (<see cref="C5.C5GameOptions.HasLightning"/>): never settled without one.</summary>
    public static IReadOnlySet<int> CarriesLightning { get; } =
        new HashSet<int>(C5.C5GameOptions.All.Where(game => game.HasLightning).Select(game => game.GameId));

    /// <summary>
    /// The same doors on a transaction of the caller's, with the instants the caller gives instead of the database's clock — a relay's
    /// receiving server (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11), which applies a source row whole in one transaction with the source's times.
    /// The statements are this store's own: the result written once, a differing one kept as a conflict.
    /// </summary>
    public LiveRoundWriter On(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        return new LiveRoundWriter(new Doors(dataSource, connection, transaction));
    }

    /// <summary>
    /// Records a round open for betting (phase 1). Idempotent: seen again while still open, its window and dealer are
    /// refreshed; once a result is in (phase 2), nothing here changes it.
    /// </summary>
    public Task OpenAsync(
        int gameId, long sessionId, DateTimeOffset? betOpenAt, DateTimeOffset? betCloseAt, int? timeBet,
        bool isJackpot, string? dealerName, CancellationToken cancellationToken) =>
        OpenWithKeyAsync(gameId, sessionId, roundKey: null, betOpenAt, betCloseAt, timeBet, isJackpot, dealerName, cancellationToken);

    /// <summary>
    /// <see cref="OpenAsync"/> with the round's wire key. The key is kept as first seen: a later sighting without one never
    /// clears it.
    /// </summary>
    public Task OpenWithKeyAsync(
        int gameId, long sessionId, string? roundKey, DateTimeOffset? betOpenAt, DateTimeOffset? betCloseAt, int? timeBet,
        bool isJackpot, string? dealerName, CancellationToken cancellationToken) =>
        new Doors(dataSource).OpenAsync(gameId, sessionId, roundKey, betOpenAt, betCloseAt, timeBet, isJackpot, dealerName, firstSeenAt: null, cancellationToken);

    /// <summary>
    /// Records a round's Dealer result (phase 2), first write wins, with the database's own instant of it
    /// (<c>result_recorded_at</c>). Returns whether it settled the round, or found one already settled — with the same result or
    /// (an upstream anomaly) a different one, whose stored result it carries back and which is recorded as a conflict.
    /// <para>
    /// 🔴 A table whose results carry a lightning (<see cref="C5.C5GameOptions.HasLightning"/>) is never settled here, without one: it
    /// would pay as if the Dealer named no multiplier (live-core-15: Xóc Đĩa JP's rules read a result without its lightning as an old round's,
    /// at the base rate). Its result goes through <see cref="SettleWithLightningAsync"/>; this throws, nothing written.
    /// </para>
    /// </summary>
    public Task<LiveSettleOutcome> SettleAsync(
        int gameId, long sessionId, string resultRaw, string? resultJson, string? betTypeResult,
        string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, CancellationToken cancellationToken) =>
        new Doors(dataSource).SettleAsync(gameId, sessionId, resultRaw, resultJson, betTypeResult, jackpotRaw, isJackpot, resultAt, resultRecordedAt: null, cancellationToken);

    /// <summary>
    /// <see cref="SettleAsync"/>, then the round's open time where nothing has said it yet (a round first seen in a history, or recorded
    /// before the feed read <c>st</c>). The open time is no part of the result: the write-once assertion (V353) lets it be, and nothing of
    /// the money reads it — it is what the pages show.
    /// </summary>
    public async Task<LiveSettleOutcome> SettleFromHistoryAsync(
        int gameId, long sessionId, DateTimeOffset? betOpenAt, string resultRaw, string? resultJson, string? betTypeResult,
        string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, CancellationToken cancellationToken)
    {
        var outcome = await SettleAsync(gameId, sessionId, resultRaw, resultJson, betTypeResult, jackpotRaw, isJackpot, resultAt, cancellationToken)
            .ConfigureAwait(false);
        if (betOpenAt is { } openedAt)
        {
            await new Doors(dataSource).RecordOpenTimeAsync(gameId, sessionId, openedAt, cancellationToken).ConfigureAwait(false);
        }

        return outcome;
    }

    /// <summary>
    /// <see cref="ILiveRoundStore.RecordJackpotAsync"/>: each value written once (a value there is kept), only while the round is open (phase 1).
    /// A round not yet seen open is not created: the share-out pays only on the amount the round opened with (§5.14, Q-J3).
    /// </summary>
    public Task RecordJackpotAsync(int gameId, long sessionId, LiveJackpotSighting sighting, CancellationToken cancellationToken) =>
        new Doors(dataSource).RecordJackpotAsync(gameId, sessionId, sighting, cancellationToken);

    /// <inheritdoc />
    public async Task<bool> RecordLockAsync(int gameId, long sessionId, string? lightning, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var locked = await new Doors(dataSource, connection, transaction).RecordLockAsync(gameId, sessionId, lightning, lockedAt: null, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return locked;
    }

    /// <inheritdoc />
    public Task<LiveSettleOutcome> SettleWithLightningAsync(
        int gameId, long sessionId, string resultRaw, string lightning, string? resultJson,
        string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, CancellationToken cancellationToken) =>
        new Doors(dataSource).SettleWithLightningAsync(
            gameId, sessionId, resultRaw, lightning, resultJson, jackpotRaw, isJackpot, resultAt, resultRecordedAt: null, lockedAt: null, cancellationToken);

    /// <summary>
    /// The statements of the doors, run either each on a connection of the data source (the feed's doors), or all on one connection and
    /// transaction of the caller's (<see cref="On"/>). An instant left null is the database's clock, where the statement has always taken it.
    /// </summary>
    internal sealed class Doors(NpgsqlDataSource dataSource, NpgsqlConnection? connection = null, NpgsqlTransaction? transaction = null)
    {
        private NpgsqlCommand Command(string sql) =>
            connection is null ? dataSource.CreateCommand(sql) : new NpgsqlCommand(sql, connection, transaction);

        public async Task OpenAsync(
            int gameId, long sessionId, string? roundKey, DateTimeOffset? betOpenAt, DateTimeOffset? betCloseAt, int? timeBet,
            bool isJackpot, string? dealerName, DateTimeOffset? firstSeenAt, CancellationToken cancellationToken)
        {
            await using var command = Command(
                """
                INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet, is_jackpot, dealer_name, round_key, first_seen_at)
                VALUES ($1, $2, 1, $3, $4, $5, $6, $7, $8, COALESCE($9, clock_timestamp()))
                ON CONFLICT (game_id, session_id) DO UPDATE
                   SET bet_open_at = EXCLUDED.bet_open_at,
                       bet_close_at = EXCLUDED.bet_close_at,
                       time_bet = EXCLUDED.time_bet,
                       is_jackpot = EXCLUDED.is_jackpot,
                       dealer_name = EXCLUDED.dealer_name,
                       round_key = COALESCE(game.live_round.round_key, EXCLUDED.round_key),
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
            command.Parameters.Add(NullableText(roundKey));
            command.Parameters.Add(NullableTimestampTz(firstSeenAt));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        public async Task<LiveSettleOutcome> SettleAsync(
            int gameId, long sessionId, string resultRaw, string? resultJson, string? betTypeResult,
            string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, DateTimeOffset? resultRecordedAt, CancellationToken cancellationToken)
        {
            if (CarriesLightning.Contains(gameId))
            {
                throw new InvalidOperationException(
                    $"Live game {gameId}'s results carry a lightning: round {sessionId}'s result '{resultRaw}' is recorded with it, never without.");
            }

            await using (var upsert = Command(
                """
                INSERT INTO game.live_round
                    (game_id, session_id, phase, result_raw, result, bet_type_result, jackpot_raw, is_jackpot, result_at, result_recorded_at)
                VALUES ($1, $2, 2, $3, $4::jsonb, $5, $6, $7, $8, COALESCE($9, clock_timestamp()))
                ON CONFLICT (game_id, session_id) DO UPDATE
                   SET phase = 2,
                       result_raw = EXCLUDED.result_raw,
                       result = EXCLUDED.result,
                       bet_type_result = EXCLUDED.bet_type_result,
                       -- 1962 may have written it while the round was open: kept (a history row carries none; V388 asserts it).
                       jackpot_raw = COALESCE(game.live_round.jackpot_raw, EXCLUDED.jackpot_raw),
                       is_jackpot = EXCLUDED.is_jackpot,
                       result_at = EXCLUDED.result_at,
                       -- The clock when the row is taken (after the bets that held it): never EXCLUDED's, read before the wait.
                       result_recorded_at = COALESCE($9, clock_timestamp()),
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
                upsert.Parameters.Add(NullableTimestampTz(resultRecordedAt));
                var settled = await upsert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                if (settled is not null)
                {
                    return new LiveSettleOutcome(LiveSettleResult.Settled, resultRaw);
                }
            }

            // The round already carried a result: it was not ours to write. Read it to say whether upstream just contradicted it.
            var existing = await ReadResultRawAsync(gameId, sessionId, cancellationToken).ConfigureAwait(false);
            if (string.Equals(existing, resultRaw, StringComparison.Ordinal))
            {
                return new LiveSettleOutcome(LiveSettleResult.AlreadySameResult, existing);
            }

            if (existing is not null)
            {
                await RecordConflictAsync(gameId, sessionId, resultRaw, existing, cancellationToken).ConfigureAwait(false);
            }

            return new LiveSettleOutcome(LiveSettleResult.AlreadyDifferentResult, existing);
        }

        /// <summary>
        /// The round's open time where nothing has said it yet, in any phase: a value there is kept. It is written in a transaction of its own
        /// after the result (<see cref="SettleFromHistoryAsync"/>), so a relay's receiving server may hold the round settled before it comes:
        /// the receiver writes it through this door too (docs/THIET-KE-NGUON-LIVE-CHUNG.md §13.10).
        /// </summary>
        public async Task RecordOpenTimeAsync(int gameId, long sessionId, DateTimeOffset betOpenAt, CancellationToken cancellationToken)
        {
            await using var opened = Command(
                """
                UPDATE game.live_round SET bet_open_at = $3, updated_at = now()
                 WHERE game_id = $1 AND session_id = $2 AND bet_open_at IS NULL
                """);
            opened.Parameters.Add(Integer(gameId));
            opened.Parameters.Add(Bigint(sessionId));
            opened.Parameters.Add(TimestampTz(betOpenAt));
            await opened.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        public async Task RecordJackpotAsync(int gameId, long sessionId, LiveJackpotSighting sighting, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(sighting);
            if (sighting.IsEmpty)
            {
                return;
            }

            await using var command = Command(
                """
                UPDATE game.live_round
                   SET jackpot_amount = COALESCE(jackpot_amount, $3),
                       jackpot_amount_at_result = COALESCE(jackpot_amount_at_result, $4),
                       jackpot_accumulation = COALESCE(jackpot_accumulation, $5),
                       jackpot_raw = COALESCE(jackpot_raw, $6),
                       jackpot_amount_minor = COALESCE(jackpot_amount_minor, $7),
                       updated_at = now()
                 WHERE game_id = $1 AND session_id = $2 AND phase = 1
                """);
            command.Parameters.Add(Integer(gameId));
            command.Parameters.Add(Bigint(sessionId));
            command.Parameters.Add(NullableBigint(sighting.Amount));
            command.Parameters.Add(NullableBigint(sighting.AmountAtResult));
            command.Parameters.Add(NullableBigint(sighting.Accumulation));
            command.Parameters.Add(NullableText(string.IsNullOrEmpty(sighting.Raw) ? null : sighting.Raw));
            command.Parameters.Add(NullableBigint(sighting.MinorAmount));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>The lock, on the doors' connection and transaction (the caller commits).</summary>
        public async Task<bool> RecordLockAsync(int gameId, long sessionId, string? lightning, DateTimeOffset? lockedAt, CancellationToken cancellationToken)
        {
            if (lightning is not null && !LiveLightning.TryReadLightning(lightning, out _))
            {
                throw new ArgumentException($"'{lightning}' is not a lightning in its one form.", nameof(lightning));
            }

            // The row first, FOR NO KEY UPDATE: it waits for every bet batch that holds the round FOR SHARE and holds off the next ones, so
            // the lock's instant — taken AFTER, in the same transaction — is later than every bet that went in (a bet's placed_at is its
            // transaction's start). An UPDATE alone would stamp its clock before that wait (review of live-core-11, round 2).
            await using (var hold = Command("SELECT 1 FROM game.live_round WHERE game_id = $1 AND session_id = $2 AND phase = 1 FOR NO KEY UPDATE"))
            {
                hold.Parameters.Add(Integer(gameId));
                hold.Parameters.Add(Bigint(sessionId));
                if (await hold.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null)
                {
                    return false;
                }
            }

            await using var write = Command(
                """
                UPDATE game.live_round
                   SET locked_at = COALESCE(locked_at, $4, clock_timestamp()),
                       lightning = COALESCE($3, lightning),
                       updated_at = now()
                 WHERE game_id = $1 AND session_id = $2 AND phase = 1
                """);
            write.Parameters.Add(Integer(gameId));
            write.Parameters.Add(Bigint(sessionId));
            write.Parameters.Add(NullableText(lightning));
            write.Parameters.Add(NullableTimestampTz(lockedAt));
            return await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        public async Task<LiveSettleOutcome> SettleWithLightningAsync(
            int gameId, long sessionId, string resultRaw, string lightning, string? resultJson,
            string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, DateTimeOffset? resultRecordedAt, DateTimeOffset? lockedAt,
            CancellationToken cancellationToken)
        {
            // The composed string first: it refuses a lightning not in its one form before anything is written.
            var composed = LiveLightning.Compose(resultRaw, lightning);

            // The result and the lightning of the same frame, written together: the round's lightning becomes this one (what the pages were
            // shown before may have been a frame early), and a round first seen here is created locked.
            await using (var settle = Command(
                """
                INSERT INTO game.live_round
                    (game_id, session_id, phase, result_raw, result, jackpot_raw, is_jackpot, result_at, result_recorded_at, lightning, locked_at)
                VALUES ($1, $2, 2, $3, $4::jsonb, $5, $6, $7, COALESCE($9, clock_timestamp()), $8, COALESCE($10, clock_timestamp()))
                ON CONFLICT (game_id, session_id) DO UPDATE
                   SET phase = 2,
                       result_raw = EXCLUDED.result_raw,
                       result = EXCLUDED.result,
                       jackpot_raw = COALESCE(game.live_round.jackpot_raw, EXCLUDED.jackpot_raw),
                       is_jackpot = EXCLUDED.is_jackpot,
                       result_at = EXCLUDED.result_at,
                       result_recorded_at = COALESCE($9, clock_timestamp()),
                       lightning = EXCLUDED.lightning,
                       locked_at = COALESCE(game.live_round.locked_at, $10, clock_timestamp()),
                       updated_at = now()
                 WHERE game.live_round.result_raw IS NULL
                RETURNING result_raw
                """))
            {
                settle.Parameters.Add(Integer(gameId));
                settle.Parameters.Add(Bigint(sessionId));
                settle.Parameters.Add(Text(composed));
                settle.Parameters.Add(NullableText(resultJson));
                settle.Parameters.Add(NullableText(jackpotRaw));
                settle.Parameters.Add(Boolean(isJackpot));
                settle.Parameters.Add(TimestampTz(resultAt));
                settle.Parameters.Add(Text(lightning));
                settle.Parameters.Add(NullableTimestampTz(resultRecordedAt));
                settle.Parameters.Add(NullableTimestampTz(lockedAt));
                if (await settle.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string settled)
                {
                    return new LiveSettleOutcome(LiveSettleResult.Settled, settled);
                }
            }

            // The round already had its result: a repeat, or upstream contradicting it (recorded, never applied).
            var (stored, storedLightning) = await ReadResultAndLightningAsync(gameId, sessionId, cancellationToken).ConfigureAwait(false);
            if (string.Equals(stored, composed, StringComparison.Ordinal) || IsItsPlainForm(stored, storedLightning, resultRaw, lightning))
            {
                return new LiveSettleOutcome(LiveSettleResult.AlreadySameResult, stored);
            }

            if (stored is not null)
            {
                await RecordConflictAsync(gameId, sessionId, composed, stored, cancellationToken).ConfigureAwait(false);
            }

            return new LiveSettleOutcome(LiveSettleResult.AlreadyDifferentResult, stored);
        }

        private async Task RecordConflictAsync(int gameId, long sessionId, string incomingRaw, string storedRaw, CancellationToken cancellationToken)
        {
            await using var command = Command(
                """
                INSERT INTO game.live_round_conflict (game_id, session_id, incoming_raw, stored_raw)
                VALUES ($1, $2, $3, $4)
                ON CONFLICT (game_id, session_id, incoming_raw) DO UPDATE
                   SET seen = game.live_round_conflict.seen + 1,
                       last_seen_at = clock_timestamp()
                """);
            command.Parameters.Add(Integer(gameId));
            command.Parameters.Add(Bigint(sessionId));
            command.Parameters.Add(Text(incomingRaw));
            command.Parameters.Add(Text(storedRaw));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        private async Task<(string? ResultRaw, string? Lightning)> ReadResultAndLightningAsync(int gameId, long sessionId, CancellationToken cancellationToken)
        {
            await using var command = Command("SELECT result_raw, lightning FROM game.live_round WHERE game_id = $1 AND session_id = $2");
            command.Parameters.Add(Integer(gameId));
            command.Parameters.Add(Bigint(sessionId));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                ? (reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1))
                : (null, null);
        }

        private async Task<string?> ReadResultRawAsync(int gameId, long sessionId, CancellationToken cancellationToken)
        {
            await using var command = Command("SELECT result_raw FROM game.live_round WHERE game_id = $1 AND session_id = $2");
            command.Parameters.Add(Integer(gameId));
            command.Parameters.Add(Bigint(sessionId));
            var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return value as string;
        }
    }

    /// <summary>
    /// A round recorded PLAIN — before its table carried a lightning, so with none stored — told again with the same result and no
    /// lightning: upstream contradicts nothing. The result is the one stored, and the stored row said nothing of a lightning (prod, 19/11,
    /// the deploy of live-core-15: each connection's history backfill met a lightning table's last 100 rounds, recorded plain, and wrote '3'
    /// against '3|' as 100 conflicts and 100 errors). The same result WITH a lightning stays a contradiction: it names a multiplier the round was not
    /// settled on. A row recorded with its lightning is compared whole, its result alone never (a result may hold the separator itself).
    /// </summary>
    private static bool IsItsPlainForm(string? stored, string? storedLightning, string resultRaw, string lightning) =>
        storedLightning is null && lightning.Length == 0 && string.Equals(stored, resultRaw, StringComparison.Ordinal);

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter NullableInteger(int? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter NullableBigint(long? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter NullableText(string? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Boolean(bool value) => new() { NpgsqlDbType = NpgsqlDbType.Boolean, Value = value };

    private static NpgsqlParameter TimestampTz(DateTimeOffset value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter NullableTimestampTz(DateTimeOffset? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)value ?? DBNull.Value };
}

/// <summary>
/// <see cref="LiveRoundStore"/>'s doors on one transaction of the caller's, with the instants the caller gives (a relay's receiving server:
/// the source's <c>first_seen_at</c>, <c>locked_at</c>, <c>result_recorded_at</c>, docs/THIET-KE-NGUON-LIVE-CHUNG.md §8.4). The caller commits.
/// </summary>
public sealed class LiveRoundWriter
{
    private readonly LiveRoundStore.Doors _doors;

    internal LiveRoundWriter(LiveRoundStore.Doors doors) => _doors = doors;

    /// <summary><see cref="LiveRoundStore.OpenWithKeyAsync"/>, first seen at <paramref name="firstSeenAt"/>.</summary>
    public Task OpenWithKeyAsync(
        int gameId, long sessionId, string? roundKey, DateTimeOffset? betOpenAt, DateTimeOffset? betCloseAt, int? timeBet,
        bool isJackpot, string? dealerName, DateTimeOffset firstSeenAt, CancellationToken cancellationToken) =>
        _doors.OpenAsync(gameId, sessionId, roundKey, betOpenAt, betCloseAt, timeBet, isJackpot, dealerName, firstSeenAt, cancellationToken);

    /// <summary><see cref="LiveRoundStore.RecordJackpotAsync"/>.</summary>
    public Task RecordJackpotAsync(int gameId, long sessionId, LiveJackpotSighting sighting, CancellationToken cancellationToken) =>
        _doors.RecordJackpotAsync(gameId, sessionId, sighting, cancellationToken);

    /// <summary>The open time <see cref="LiveRoundStore.SettleFromHistoryAsync"/> writes after the result: only where the round has none yet.</summary>
    public Task RecordOpenTimeAsync(int gameId, long sessionId, DateTimeOffset betOpenAt, CancellationToken cancellationToken) =>
        _doors.RecordOpenTimeAsync(gameId, sessionId, betOpenAt, cancellationToken);

    /// <summary><see cref="LiveRoundStore.RecordLockAsync"/>, locked at <paramref name="lockedAt"/>.</summary>
    public Task<bool> RecordLockAsync(int gameId, long sessionId, string? lightning, DateTimeOffset lockedAt, CancellationToken cancellationToken) =>
        _doors.RecordLockAsync(gameId, sessionId, lightning, lockedAt, cancellationToken);

    /// <summary><see cref="LiveRoundStore.SettleAsync"/>, recorded at <paramref name="resultRecordedAt"/>.</summary>
    public Task<LiveSettleOutcome> SettleAsync(
        int gameId, long sessionId, string resultRaw, string? resultJson, string? betTypeResult,
        string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, DateTimeOffset resultRecordedAt, CancellationToken cancellationToken) =>
        _doors.SettleAsync(gameId, sessionId, resultRaw, resultJson, betTypeResult, jackpotRaw, isJackpot, resultAt, resultRecordedAt, cancellationToken);

    /// <summary>
    /// <see cref="LiveRoundStore.SettleWithLightningAsync"/>, recorded at <paramref name="resultRecordedAt"/>; a round not yet locked is locked at
    /// <paramref name="lockedAt"/> (the record's own lock, else the result's instant).
    /// </summary>
    public Task<LiveSettleOutcome> SettleWithLightningAsync(
        int gameId, long sessionId, string resultRaw, string lightning, string? resultJson,
        string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, DateTimeOffset resultRecordedAt, DateTimeOffset? lockedAt,
        CancellationToken cancellationToken) =>
        _doors.SettleWithLightningAsync(
            gameId, sessionId, resultRaw, lightning, resultJson, jackpotRaw, isJackpot, resultAt, resultRecordedAt, lockedAt ?? resultRecordedAt, cancellationToken);
}

/// <summary>What <see cref="LiveRoundStore.SettleAsync"/> did.</summary>
public enum LiveSettleResult
{
    /// <summary>This result settled the round (it was open).</summary>
    Settled,

    /// <summary>
    /// The round was already settled with the same result — a harmless repeat. For a lightning table also the result it recorded plain,
    /// before it carried a lightning, told again with none (<see cref="LiveRoundStore.SettleWithLightningAsync"/>).
    /// </summary>
    AlreadySameResult,

    /// <summary>🔴 The round was already settled with a DIFFERENT result: an upstream anomaly, recorded, never applied.</summary>
    AlreadyDifferentResult,
}

/// <summary>The outcome of a settle, with the result string now stored for the round.</summary>
public readonly record struct LiveSettleOutcome(LiveSettleResult Result, string? StoredResultRaw);

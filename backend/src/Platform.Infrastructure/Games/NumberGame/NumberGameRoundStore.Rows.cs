using System.Globalization;
using Games.NumberGame;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.NumberGame;

/// <summary>The rows of <see cref="NumberGameRoundStore"/>: the statements it reads, how it reads them, and its lease fence.</summary>
public sealed partial class NumberGameRoundStore
{
    // ---------------------------------------------------------------------------------------------------------------------
    // Rows
    // ---------------------------------------------------------------------------------------------------------------------

    internal const string RoundColumns =
        "r.id, r.table_id, r.counter, r.status, r.opens_at, r.segment_seconds, r.ends_at, r.settled_at, r.voided_at";

    internal const int RoundColumnCount = 9;

    internal const string SegmentColumns =
        "s.id, s.round_id, s.table_id, s.segment, s.status, s.opens_at, s.closes_at, s.ball, s.steered, s.closed_at, s.settled_at";

    internal const string BetColumns =
        """
        b.id, b.request_id, b.round_id, b.segment, b.segment_id, b.settle_segment, b.settle_segment_id, b.player_id,
        b.bet_kind, b.bet_index, b.amount, b.rate, b.bet_desc, b.placed_at
        """;

    internal const string SelectBet = $"SELECT {BetColumns} FROM game.number_game_bet AS b";

    /// <summary>A window's bets as the rules take them — the Warrior bets of the first window among the third's — in placement order.</summary>
    internal const string SegmentBetsSql =
        """
        SELECT b.player_id, b.bet_kind, b.bet_index, b.segment, b.amount, b.rate
          FROM game.number_game_bet AS b
         WHERE b.settle_segment_id = $1
         ORDER BY b.id
        """;

    /// <summary>
    /// A round and its three windows in one statement: <paramref name="roundTail"/> is the WHERE (and ORDER BY and LIMIT) that picks the
    /// round, written against the alias <c>q</c>.
    /// </summary>
    internal static string StateSql(string roundTail) =>
        $"""
        SELECT {RoundColumns}, {SegmentColumns}
          FROM (SELECT * FROM game.number_game_round AS q {roundTail}) AS r
          JOIN game.number_game_segment AS s ON s.round_id = r.id
         ORDER BY s.segment
        """;

    private static async Task<NumberGameRoundState?> ReadStateAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using (command)
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            NumberGameRoundRecord? round = null;
            var segments = new List<NumberGameSegmentRecord>(NumberGameGame.Segments);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                round ??= ReadRound(reader);
                segments.Add(ReadSegment(reader, RoundColumnCount));
            }

            if (round is null)
            {
                return null;
            }

            if (segments.Count != NumberGameGame.Segments)
            {
                throw new InvalidOperationException(
                    $"Number game 609 round {round.Id} has {segments.Count} windows, not {NumberGameGame.Segments}.");
            }

            return new NumberGameRoundState(round, segments);
        }
    }

    private static async Task<NumberGameRoundRecord?> ReadRoundOnlyAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using (command)
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRound(reader) : null;
        }
    }

    /// <summary>A round as its row has it (<see cref="RoundColumns"/>, from ordinal 0).</summary>
    internal static NumberGameRoundRecord ReadRound(NpgsqlDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return new NumberGameRoundRecord(
            reader.GetInt64(0),
            reader.GetInt16(1),
            reader.GetInt64(2),
            (NumberGameRoundStatus)reader.GetInt16(3),
            reader.GetFieldValue<DateTimeOffset>(4),
            reader.GetInt16(5),
            reader.GetFieldValue<DateTimeOffset>(6),
            reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7),
            reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8));
    }

    /// <summary>A window as its row has it (<see cref="SegmentColumns"/>, from <paramref name="at"/>).</summary>
    internal static NumberGameSegmentRecord ReadSegment(NpgsqlDataReader reader, int at)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return new NumberGameSegmentRecord(
            reader.GetInt64(at),
            reader.GetInt64(at + 1),
            reader.GetInt16(at + 2),
            reader.GetInt16(at + 3),
            (NumberGameSegmentStatus)reader.GetInt16(at + 4),
            reader.GetFieldValue<DateTimeOffset>(at + 5),
            reader.GetFieldValue<DateTimeOffset>(at + 6),
            reader.IsDBNull(at + 7) ? null : reader.GetInt16(at + 7),
            reader.GetBoolean(at + 8),
            reader.IsDBNull(at + 9) ? null : reader.GetFieldValue<DateTimeOffset>(at + 9),
            reader.IsDBNull(at + 10) ? null : reader.GetFieldValue<DateTimeOffset>(at + 10));
    }

    /// <summary>A bet as its row has it (<see cref="BetColumns"/>).</summary>
    internal static NumberGameBetRecord ReadBet(NpgsqlDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return new NumberGameBetRecord(
            reader.GetInt64(0),
            reader.GetGuid(1),
            reader.GetInt64(2),
            reader.GetInt16(3),
            reader.GetInt64(4),
            reader.GetInt16(5),
            reader.GetInt64(6),
            reader.GetInt64(7),
            new NumberGameBet((NumberGameBetKind)reader.GetInt16(8), reader.GetInt16(9)),
            reader.GetInt64(10),
            reader.GetInt16(11),
            reader.GetString(12),
            reader.GetFieldValue<DateTimeOffset>(13));
    }

    private static async Task<IReadOnlyList<NumberGamePlacedBet>> ReadPlacedBetsAsync(
        NpgsqlCommand command, long settleSegmentId, CancellationToken cancellationToken)
    {
        await using (command)
        {
            command.Parameters.Add(Bigint(settleSegmentId));
            var bets = new List<NumberGamePlacedBet>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bets.Add(new NumberGamePlacedBet(
                    reader.GetInt64(0),
                    new NumberGameBet((NumberGameBetKind)reader.GetInt16(1), reader.GetInt16(2)),
                    reader.GetInt16(3),
                    reader.GetInt64(4),
                    reader.GetInt16(5)));
            }

            return bets;
        }
    }

    /// <summary>The three windows of a round, read FOR SHARE: the lock a bet holds, so a close waits for it or it finds the window closed.</summary>
    private static async Task<IReadOnlyList<NumberGameSegmentRecord>> ReadWindowsForShareAsync(
        LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            $"SELECT {SegmentColumns} FROM game.number_game_segment AS s WHERE s.round_id = $1 ORDER BY s.segment FOR SHARE");
        command.Parameters.Add(Bigint(roundId));
        var windows = new List<NumberGameSegmentRecord>(NumberGameGame.Segments);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            windows.Add(ReadSegment(reader, 0));
        }

        return windows;
    }

    /// <summary>The round a window belongs to, if it is a window of this game.</summary>
    private async Task<long?> ReadRoundIdOfSegmentAsync(long segmentId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT s.round_id
              FROM game.number_game_segment AS s
              JOIN game.number_game_round AS r ON r.id = s.round_id
             WHERE s.id = $1 AND r.game_id = $2
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(segmentId));
        command.Parameters.Add(Smallint(GameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
    }

    /// <summary>A window takes bets: open, and the database's clock between its open and its close.</summary>
    private const string TakingBets =
        "s.status = 1 AND clock_timestamp() >= s.opens_at AND clock_timestamp() < s.closes_at";

    /// <summary>A look that locks nothing: the window is this game's and takes bets now, on the database's clock.</summary>
    private async Task<bool> TakesBetsAsync(long segmentId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT EXISTS (SELECT 1
                             FROM game.number_game_segment AS s
                             JOIN game.number_game_round AS r ON r.id = s.round_id
                            WHERE s.id = $1 AND r.game_id = $2 AND {TakingBets})
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(segmentId));
        command.Parameters.Add(Smallint(GameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>The same, inside the bet's transaction and after its FOR SHARE: the database's clock decides, not the row that was read.</summary>
    private static async Task<bool> TakesBetsNowAsync(LedgerTransactionContext context, long segmentId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            $"SELECT {TakingBets} FROM game.number_game_segment AS s WHERE s.id = $1");
        command.Parameters.Add(Bigint(segmentId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>The login is live now and is the player's (<see cref="LoginStateSql"/>, the application's clock).</summary>
    private static async Task<bool> IsLiveLoginOfAsync(
        LedgerTransactionContext context, long loginId, long playerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            $"""
            SELECT EXISTS (SELECT 1
                             FROM identity.login AS l
                             JOIN identity.player AS p ON p.id = l.player_id
                            WHERE l.id = $1 AND l.player_id = $4 AND {LoginStateSql.IsLive("$2", "$3")})
            """);
        command.Parameters.Add(Bigint(loginId));
        command.Parameters.Add(Timestamp(now));
        command.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
        command.Parameters.Add(Bigint(playerId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private async Task<List<long>> ReadPlayersOfSegmentAsync(long segmentId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT p.player_id FROM game.number_game_round_player AS p WHERE p.segment_id = $1 ORDER BY p.player_id");
        command.Parameters.Add(Bigint(segmentId));
        return await ReadLongsAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<long>> ReadUnpaidPlayersOfRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT DISTINCT p.player_id
              FROM game.number_game_round_player AS p
              JOIN game.number_game_segment AS s ON s.id = p.segment_id
             WHERE s.round_id = $1 AND p.returned IS NULL
             ORDER BY p.player_id
            """);
        command.Parameters.Add(Bigint(roundId));
        return await ReadLongsAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<List<long>> ReadLongsAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var values = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            values.Add(reader.GetInt64(0));
        }

        return values;
    }

    /// <summary>What each player has staked on one window.</summary>
    private static async Task<Dictionary<long, long>> ReadPositionsAsync(
        LedgerTransactionContext context, long segmentId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            "SELECT p.player_id, p.stake FROM game.number_game_round_player AS p WHERE p.segment_id = $1");
        command.Parameters.Add(Bigint(segmentId));
        var positions = new Dictionary<long, long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            positions.Add(reader.GetInt64(0), reader.GetInt64(1));
        }

        return positions;
    }

    /// <summary>Every position of a round the escrow still holds money for.</summary>
    private static async Task<List<(long SegmentId, long PlayerId, long Stake)>> ReadUnpaidPositionsAsync(
        LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            """
            SELECT p.segment_id, p.player_id, p.stake
              FROM game.number_game_round_player AS p
              JOIN game.number_game_segment AS s ON s.id = p.segment_id
             WHERE s.round_id = $1 AND p.returned IS NULL
             ORDER BY p.segment_id, p.player_id
            """);
        command.Parameters.Add(Bigint(roundId));
        var rows = new List<(long, long, long)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add((reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2)));
        }

        return rows;
    }

    /// <summary>What the escrow of a round should be holding: the stakes of every position of it that has not been paid out.</summary>
    private static async Task<long> ReadUnpaidStakeAsync(LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            """
            SELECT coalesce(sum(p.stake), 0)
              FROM game.number_game_round_player AS p
              JOIN game.number_game_segment AS s ON s.id = p.segment_id
             WHERE s.round_id = $1 AND p.returned IS NULL
            """);
        command.Parameters.Add(Bigint(roundId));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
    }

    /// <summary>The balls of a round, in window order, stopping at the first window that has none.</summary>
    private static async Task<List<int>> ReadBallsAsync(LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            "SELECT s.ball FROM game.number_game_segment AS s WHERE s.round_id = $1 ORDER BY s.segment");
        command.Parameters.Add(Bigint(roundId));
        var balls = new List<int>(NumberGameGame.Segments);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (reader.IsDBNull(0))
            {
                break;
            }

            balls.Add(reader.GetInt16(0));
        }

        return balls;
    }

    /// <summary>Writes each position's result, once; the trigger holds it to a window that has settled or been voided.</summary>
    private static async Task WriteResultsAsync(
        LedgerTransactionContext context,
        IReadOnlyList<(long SegmentId, long PlayerId, long Returned)> results,
        CancellationToken cancellationToken)
    {
        if (results.Count == 0)
        {
            return;
        }

        await using var command = context.CreateCommand(
            """
            UPDATE game.number_game_round_player AS p
               SET returned = v.returned
              FROM unnest($1::bigint[], $2::bigint[], $3::bigint[]) AS v(segment_id, player_id, returned)
             WHERE p.segment_id = v.segment_id AND p.player_id = v.player_id
            """);
        command.Parameters.Add(Bigints(results.Select(row => row.SegmentId)));
        command.Parameters.Add(Bigints(results.Select(row => row.PlayerId)));
        command.Parameters.Add(Bigints(results.Select(row => row.Returned)));
        var written = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (written != results.Count)
        {
            throw new InvalidOperationException($"Number game 609: {written} results written for {results.Count} positions.");
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The fence and parameters (game.lease of game 609)
    // ---------------------------------------------------------------------------------------------------------------------

    private static string HeldBy(string? round, string holder, string epoch, string game, string? and = null) => $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {(round is null ? game : $"{round}.game_id")} AND held.game_id = {game}
                   AND held.holder_id = {holder} AND held.epoch = {epoch} AND held.expires_at > clock_timestamp(){(and is null ? "" : $" AND {and}")})
        """;

    /// <summary>The holder was there before the window's close: the alias <c>s</c> is that window.</summary>
    private const string PresentAtClose = "held.acquired_at <= s.closes_at";

    /// <summary>The same, written against a round (<c>r</c>) whose open window is the one that matters.</summary>
    private const string PresentAtCloseOfOpenSegment =
        "held.acquired_at <= (SELECT o.closes_at FROM game.number_game_segment AS o WHERE o.round_id = r.id AND o.status = 1)";

    private const string AbsentAtCloseOfOpenSegment =
        "held.acquired_at > (SELECT o.closes_at FROM game.number_game_segment AS o WHERE o.round_id = r.id AND o.status = 1)";

    private const string NoCloseOverdue =
        """
        NOT EXISTS (SELECT 1
                      FROM game.number_game_segment AS due
                      JOIN game.number_game_round AS dr ON dr.id = due.round_id
                     WHERE dr.game_id = l.game_id AND due.status = 1 AND due.closes_at < clock.at)
        """;

    private const string OwnLeaseRow = "l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2";

    private const string LeaseRow = $"{OwnLeaseRow} AND l.expires_at > clock_timestamp()";

    /// <summary>$1 the holder, $2 the epoch, $3 the game.</summary>
    private static void AddLease(NpgsqlCommand command, NumberGameLease lease)
    {
        command.Parameters.Add(Uuid(lease.HolderId));
        command.Parameters.Add(Bigint(lease.Epoch));
        command.Parameters.Add(Smallint(GameId));
    }

    private static int Milliseconds(TimeSpan span) => checked((int)span.TotalMilliseconds);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Uuid(Guid value) => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter Bigints(IEnumerable<long> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = values.ToArray() };

    /// <summary>A transition inside a ledger transaction did not apply: the work rolls everything back.</summary>
    private sealed class TransitionRefusedException() : Exception("The number game 609 transition did not apply.");

    /// <summary>The frozen round names a player the settlement or void did not lock: everything rolls back.</summary>
    private sealed class LockListOutdatedException() : Exception("The number game 609 round changed after its accounts to lock were read.");

    /// <summary>A bet refused under lock: the work rolls back, the ledger applies nothing.</summary>
    private sealed class BetRefusedException(NumberGameBetRefusal refusal, long balance) : Exception("The number game 609 bet was refused.")
    {
        public NumberGameBetRefusal Refusal { get; } = refusal;

        public long Balance { get; } = balance;
    }

    /// <summary>
    /// The line of a close whose levers the database refused, held back as Keno's are (<c>KenoTwentyOfEightyRoundStore.LeverLines</c>):
    /// six tables close a window every twenty seconds at the fastest, and a close that fails is tried again each second and would say it
    /// each time. The first is written at once, then at most one each <see cref="Window"/>, saying how many were held back since.
    /// </summary>
    internal sealed class LeverLines(ILogger logger)
    {
        public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

        private readonly Lock _lock = new();
        private bool _started;
        private long _nextAt;
        private long _heldBack;

        public void Write(TimeProvider time, PostgresException error, long roundId, short segment)
        {
            ArgumentNullException.ThrowIfNull(time);
            ArgumentNullException.ThrowIfNull(error);
            var now = time.GetTimestamp();
            long heldBack;
            lock (_lock)
            {
                if (_started && now < _nextAt)
                {
                    _heldBack++;
                    return;
                }

                _started = true;
                _nextAt = now + (long)(Window.TotalSeconds * time.TimestampFrequency);
                heldBack = _heldBack;
                _heldBack = 0;
            }

            Log.LeversRefused(logger, error, roundId, segment, error.SqlState, heldBack);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Number game 609 round {RoundId} window {Segment}: the database refused its levers ({SqlState}); closed on a fair draw — a set result for it stays pending; {HeldBack} more since the last line")]
        public static partial void LeversRefused(ILogger logger, Exception exception, long roundId, short segment, string sqlState, long heldBack);
    }
}

using System.Data;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Games.Live.Relay;

/// <summary>
/// The relay's source side (docs/THIET-KE-NGUON-LIVE-CHUNG.md §2.1): what changed in the four relayed tables since a receiver's cursor,
/// read in ONE snapshot with the cursor the receiver goes on from.
/// <list type="bullet">
/// <item><b>By transaction, never by time or sequence.</b> Every row says the transaction that wrote it last (<c>written_xid</c>, V550). A
/// row is new to a receiver when that transaction was not visible in the snapshot of the receiver's last read
/// (<c>pg_visible_in_snapshot</c>). A writer that took a smaller number, or an earlier <c>now()</c>, and committed later is still new
/// at the next read — a high-water mark would have passed it for good — and a long write transaction anywhere in the cluster delays
/// nothing but its own rows.</item>
/// <item><b>One snapshot.</b> The read runs in one REPEATABLE READ, READ ONLY transaction: its first statement takes the snapshot, the
/// cursor handed back IS that snapshot, and the four tables are read in it. A cursor from a later snapshot than the rows' would count
/// as handed a write that committed in between, and lose it.</item>
/// <item><b>Full reads.</b> No cursor, a cursor of another cluster (<c>system_identifier</c>: a restore into a new one — the dumped
/// written_xid values come back with it), or one from beyond this snapshot (a history this cluster does not have): the newest rows
/// instead — each game's <see cref="RoundsPerGame"/> rounds and <see cref="MatchesPerGame"/> matches, every ticket and feed row.</item>
/// <item><b>Exactly the contract's columns</b> (§8.3): the SELECTs name them; nothing of money, of a player or of an account.</item>
/// <item><b>Only the receiver's games</b> (<see cref="LiveRelayGames"/>): every read, full or of changes, of every table, hands the rows of
/// the games the receiver's database admits — a row it refused would stop its relay for good.</item>
/// </list>
/// </summary>
public sealed partial class LiveRelaySource(NpgsqlDataSource dataSource, ILogger<LiveRelaySource> logger)
{
    /// <summary>The rounds of a game a full read hands: as many as a live table keeps (the game host's <c>LiveTables.ResultsKept</c>).</summary>
    public const int RoundsPerGame = 200;

    /// <summary>The matches of a Volta game a full read hands: as many as its board reads (the game host's <c>VoltaBoard.Rows</c>).</summary>
    public const int MatchesPerGame = 60;

    /// <summary>A change read handing more rows than this is logged (the lead's Q-R1): a burst, or one transaction writing many rows.</summary>
    public const int ManyRows = 1000;

    private const string RoundColumns =
        """
        l.written_xid, l.game_id, l.session_id, l.phase, l.bet_open_at, l.bet_close_at, l.time_bet, l.first_seen_at, l.dealer_name,
        l.round_key, l.is_jackpot, l.jackpot_amount, l.jackpot_amount_at_result, l.jackpot_accumulation, l.jackpot_amount_minor,
        l.jackpot_raw, l.locked_at, l.lightning, l.result_raw, l.result::text, l.bet_type_result, l.result_at, l.result_recorded_at
        """;

    private const string TokenColumns =
        "v.written_xid, v.game_id, v.provider, v.stream_name, v.token, v.obtained_at, v.renew_at, v.expires_at, v.player_page, v.player_page_nosound";

    private const string MatchColumns =
        """
        m.written_xid, m.game_id, m.event_id, m.home, m.away, m.home_logo, m.away_logo, m.starts_at, m.finishes_at, m.video_link, m.hash,
        m.result_code, m.head_to_head::text
        """;

    private const string FeedColumns =
        "f.written_xid, f.game_id, f.video_base, f.last_frame_at, f.jackpot_amount, f.jackpot_slots, f.jackpot_won, f.jackpot_seen_at";

    /// <summary>
    /// Whether a row's writer is new to the receiver: not visible in its last snapshot. The first half bounds the index scan — a writer
    /// below that snapshot's xmin was visible in it, or never committed (its row versions are seen by no one).
    /// </summary>
    private static string IsNew(string alias) =>
        $"{alias}.written_xid >= pg_snapshot_xmin($2::pg_snapshot) AND NOT pg_visible_in_snapshot({alias}.written_xid, $2::pg_snapshot)";

    /// <summary>
    /// The changes since <paramref name="after"/> of a receiver that names no games: those of <see cref="LiveRelayGames.Undeclared"/>.
    /// </summary>
    public Task<LiveRelayChanges> ReadAsync(LiveRelayCursor? after, CancellationToken cancellationToken) =>
        ReadAsync(after, LiveRelayGames.Undeclared, cancellationToken);

    /// <summary>
    /// The changes of <paramref name="games"/> since <paramref name="after"/>, in one snapshot, and the cursor that snapshot is. A full
    /// read when <paramref name="after"/> is null or not of this history. The video tickets also carry Sunwin's 316
    /// (<see cref="LiveRelayGames.TicketGames"/>).
    /// </summary>
    public async Task<LiveRelayChanges> ReadAsync(LiveRelayCursor? after, IReadOnlySet<int> games, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(games);
        int[] liveGames = [.. games.Order()];
        var ticketGames = LiveRelayGames.TicketGames(games);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
        await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
        {
            await readOnly.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // The transaction's first query takes its snapshot: this one, which is the cursor handed back.
        LiveRelayCursor next;
        DateTimeOffset sourceTime;
        await using (var snapshot = new NpgsqlCommand(
            "SELECT s.system_identifier::text, pg_current_snapshot()::text, clock_timestamp() FROM pg_control_system() AS s",
            connection,
            transaction))
        await using (var reader = await snapshot.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The relay's source read no snapshot.");
            }

            next = new LiveRelayCursor(reader.GetString(0), reader.GetString(1));
            sourceTime = reader.GetFieldValue<DateTimeOffset>(2);
        }

        var full = after is null || after.SystemIdentifier != next.SystemIdentifier || after.Xmax > next.Xmax;
        var since = full ? null : after!.Snapshot;
        // $1 the games, $2 the cursor's snapshot (a read of changes only).
        var rounds = await ReadAsync(
            connection, transaction, liveGames, since,
            full
                ? FullRoundsSql
                : $"SELECT {RoundColumns} FROM game.live_round AS l WHERE {IsNew("l")} AND l.game_id = ANY($1) ORDER BY l.written_xid, l.game_id, l.session_id",
            ReadRound, cancellationToken).ConfigureAwait(false);
        var tokens = await ReadAsync(
            connection, transaction, ticketGames, since,
            full
                ? $"SELECT {TokenColumns} FROM game.live_video_token AS v WHERE v.game_id = ANY($1) ORDER BY v.game_id"
                : $"SELECT {TokenColumns} FROM game.live_video_token AS v WHERE {IsNew("v")} AND v.game_id = ANY($1) ORDER BY v.written_xid, v.game_id",
            ReadToken, cancellationToken).ConfigureAwait(false);
        var matches = await ReadAsync(
            connection, transaction, liveGames, since,
            full
                ? FullMatchesSql
                : $"SELECT {MatchColumns} FROM game.volta_match AS m WHERE {IsNew("m")} AND m.game_id = ANY($1) ORDER BY m.written_xid, m.game_id, m.event_id",
            ReadMatch, cancellationToken).ConfigureAwait(false);
        var feeds = await ReadAsync(
            connection, transaction, liveGames, since,
            full
                ? $"SELECT {FeedColumns} FROM game.volta_feed AS f WHERE f.game_id = ANY($1) ORDER BY f.game_id"
                : $"SELECT {FeedColumns} FROM game.volta_feed AS f WHERE {IsNew("f")} AND f.game_id = ANY($1) ORDER BY f.written_xid, f.game_id",
            ReadFeed, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        var changes = new LiveRelayChanges(after?.ToString(), next.ToString(), sourceTime, next.SystemIdentifier, full, rounds, tokens, matches, feeds);
        if (!full && changes.Count > ManyRows)
        {
            Log.ManyRows(logger, changes.Count, ManyRows, after!.ToString());
        }

        return changes;
    }

    /// <summary>Each game's newest rounds, game by game over the (game, session) index (a skip scan: the mirror keeps a month).</summary>
    private static readonly string FullRoundsSql =
        $"""
        WITH RECURSIVE games AS (
             (SELECT r.game_id FROM game.live_round AS r ORDER BY r.game_id LIMIT 1)
             UNION ALL
             SELECT (SELECT r.game_id FROM game.live_round AS r WHERE r.game_id > g.game_id ORDER BY r.game_id LIMIT 1)
               FROM games AS g
              WHERE g.game_id IS NOT NULL)
        SELECT {RoundColumns}
          FROM games AS g
         CROSS JOIN LATERAL (SELECT * FROM game.live_round AS x
                              WHERE x.game_id = g.game_id AND x.game_id = ANY($1)
                              ORDER BY x.session_id DESC
                              LIMIT {RoundsPerGame}) AS l
         WHERE g.game_id IS NOT NULL
         ORDER BY l.game_id, l.session_id
        """;

    private static readonly string FullMatchesSql =
        $"""
        SELECT {MatchColumns}
          FROM (SELECT DISTINCT d.game_id FROM game.volta_match AS d WHERE d.game_id = ANY($1)) AS g
         CROSS JOIN LATERAL (SELECT * FROM game.volta_match AS x
                              WHERE x.game_id = g.game_id
                              ORDER BY x.starts_at DESC, x.event_id DESC
                              LIMIT {MatchesPerGame}) AS m
         ORDER BY m.game_id, m.event_id
        """;

    private static async Task<IReadOnlyList<T>> ReadAsync<T>(
        NpgsqlConnection connection, NpgsqlTransaction transaction, int[] games, string? since, string sql, Func<NpgsqlDataReader, T> row,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer, Value = games });
        if (since is not null)
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = since });
        }

        var rows = new List<T>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(row(reader));
        }

        return rows;
    }

    private static LiveRelayRound ReadRound(NpgsqlDataReader r) => new(
        Xid(r, 0), r.GetInt32(1), r.GetInt64(2), r.GetInt16(3), Time(r, 4), Time(r, 5), r.IsDBNull(6) ? null : r.GetInt32(6),
        r.GetFieldValue<DateTimeOffset>(7), Text(r, 8), Text(r, 9), r.GetBoolean(10), Long(r, 11), Long(r, 12), Long(r, 13), Long(r, 14),
        Text(r, 15), Time(r, 16), Text(r, 17), Text(r, 18), Text(r, 19), Text(r, 20), Time(r, 21), Time(r, 22));

    private static LiveRelayVideoToken ReadToken(NpgsqlDataReader r) => new(
        Xid(r, 0), r.GetInt32(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetFieldValue<DateTimeOffset>(5),
        r.GetFieldValue<DateTimeOffset>(6), r.GetFieldValue<DateTimeOffset>(7), r.GetString(8), Text(r, 9));

    private static LiveRelayVoltaMatch ReadMatch(NpgsqlDataReader r) => new(
        Xid(r, 0), r.GetInt16(1), r.GetInt64(2), r.GetString(3), r.GetString(4), Text(r, 5), Text(r, 6), r.GetFieldValue<DateTimeOffset>(7),
        Time(r, 8), Text(r, 9), Text(r, 10), Text(r, 11), Text(r, 12));

    private static LiveRelayVoltaFeed ReadFeed(NpgsqlDataReader r) => new(
        Xid(r, 0), r.GetInt16(1), Text(r, 2), r.GetFieldValue<DateTimeOffset>(3), Long(r, 4), Text(r, 5), r.GetBoolean(6), Time(r, 7));

    private static ulong? Xid(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetFieldValue<ulong>(i);

    private static string? Text(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static long? Long(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);

    private static DateTimeOffset? Time(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateTimeOffset>(i);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Live relay source: one change read handed {Count} rows (more than {Most}) after {After}")]
        public static partial void ManyRows(ILogger logger, int count, int most, string after);
    }
}

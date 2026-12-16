using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Live.Relay;

namespace Platform.Ledger.Tests.Live.Relay;

/// <summary>
/// The relay's source side as the Sunwin stack runs it (docs/THIET-KE-NGUON-LIVE-CHUNG.md §2.1): this repo serves no relay, it receives one.
/// What the receiver is tested against — the changes of the four relayed tables since a cursor, read in ONE snapshot with the cursor the
/// receiver goes on from.
/// <list type="bullet">
/// <item><b>By transaction.</b> A row is new to a receiver when its writer (<c>written_xid</c>) was not visible in the snapshot of the
/// receiver's last read (<c>pg_visible_in_snapshot</c>).</item>
/// <item><b>One snapshot.</b> One REPEATABLE READ, READ ONLY transaction: its first statement takes the snapshot, and the cursor handed back
/// IS that snapshot.</item>
/// <item><b>Full reads.</b> No cursor, a cursor of another cluster (a restore into a new one) or one from beyond this snapshot: the newest rows
/// instead — each game's <see cref="RoundsPerGame"/> rounds and <see cref="MatchesPerGame"/> matches, every ticket and feed row.</item>
/// <item><b>The games.</b> Those the receiver names (<see cref="LiveRelayGames.QueryName"/>), their tickets and Sunwin's 316 with them; a
/// receiver that names none is handed every game the source has, as the Sunwin stack's source does whatever is named (the clean-up plan's
/// R1, docs/KE-HOACH-DON-SUNWIN.md).</item>
/// </list>
/// </summary>
internal sealed class RelaySource(NpgsqlDataSource dataSource)
{
    /// <summary>The rounds of a game a full read hands.</summary>
    public const int RoundsPerGame = 200;

    /// <summary>The matches of a Volta game a full read hands.</summary>
    public const int MatchesPerGame = 60;

    /// <summary>The video ticket of Sunwin's 316, handed with the games a receiver names.</summary>
    private const int SunwinVideoTicketGame = 316;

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

    /// <summary>The games of a read: $1, every game when null.</summary>
    private static string Of(string alias) => $"($1::integer[] IS NULL OR {alias}.game_id = ANY($1))";

    /// <summary>Whether a row's writer is new to the receiver: not visible in its last snapshot ($2).</summary>
    private static string IsNew(string alias) =>
        $"{alias}.written_xid >= pg_snapshot_xmin($2::pg_snapshot) AND NOT pg_visible_in_snapshot({alias}.written_xid, $2::pg_snapshot)";

    /// <summary>The changes since <paramref name="after"/> of every game.</summary>
    public Task<LiveRelayChanges> ReadAsync(RelayCursor? after, CancellationToken cancellationToken) => ReadAsync(after, null, cancellationToken);

    /// <summary>
    /// The changes of <paramref name="games"/> (every game when null) since <paramref name="after"/>, in one snapshot, and the cursor that
    /// snapshot is. A full read when <paramref name="after"/> is null or not of this history.
    /// </summary>
    public async Task<LiveRelayChanges> ReadAsync(RelayCursor? after, IReadOnlySet<int>? games, CancellationToken cancellationToken)
    {
        int[]? liveGames = games is null ? null : [.. games.Order()];
        int[]? ticketGames = games is null ? null : [.. games.Append(SunwinVideoTicketGame).Distinct().Order()];

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
        {
            await readOnly.ExecuteNonQueryAsync(cancellationToken);
        }

        // The transaction's first query takes its snapshot: this one, which is the cursor handed back.
        RelayCursor next;
        DateTimeOffset sourceTime;
        await using (var snapshot = new NpgsqlCommand(
            "SELECT s.system_identifier::text, pg_current_snapshot()::text, clock_timestamp() FROM pg_control_system() AS s",
            connection,
            transaction))
        await using (var reader = await snapshot.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The relay's source read no snapshot.");
            }

            next = new RelayCursor(reader.GetString(0), reader.GetString(1));
            sourceTime = reader.GetFieldValue<DateTimeOffset>(2);
        }

        var full = after is null || after.SystemIdentifier != next.SystemIdentifier || after.Xmax > next.Xmax;
        var since = full ? null : after!.Snapshot;
        var rounds = await ReadAsync(
            connection, transaction, liveGames, since,
            full
                ? FullRoundsSql
                : $"SELECT {RoundColumns} FROM game.live_round AS l WHERE {IsNew("l")} AND {Of("l")} ORDER BY l.written_xid, l.game_id, l.session_id",
            ReadRound, cancellationToken);
        var tokens = await ReadAsync(
            connection, transaction, ticketGames, since,
            full
                ? $"SELECT {TokenColumns} FROM game.live_video_token AS v WHERE {Of("v")} ORDER BY v.game_id"
                : $"SELECT {TokenColumns} FROM game.live_video_token AS v WHERE {IsNew("v")} AND {Of("v")} ORDER BY v.written_xid, v.game_id",
            ReadToken, cancellationToken);
        var matches = await ReadAsync(
            connection, transaction, liveGames, since,
            full
                ? FullMatchesSql
                : $"SELECT {MatchColumns} FROM game.volta_match AS m WHERE {IsNew("m")} AND {Of("m")} ORDER BY m.written_xid, m.game_id, m.event_id",
            ReadMatch, cancellationToken);
        var feeds = await ReadAsync(
            connection, transaction, liveGames, since,
            full
                ? $"SELECT {FeedColumns} FROM game.volta_feed AS f WHERE {Of("f")} ORDER BY f.game_id"
                : $"SELECT {FeedColumns} FROM game.volta_feed AS f WHERE {IsNew("f")} AND {Of("f")} ORDER BY f.written_xid, f.game_id",
            ReadFeed, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new LiveRelayChanges(after?.ToString(), next.ToString(), sourceTime, next.SystemIdentifier, full, rounds, tokens, matches, feeds);
    }

    /// <summary>Each game's newest rounds, game by game over the (game, session) index.</summary>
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
                              WHERE x.game_id = g.game_id AND {Of("x")}
                              ORDER BY x.session_id DESC
                              LIMIT {RoundsPerGame}) AS l
         WHERE g.game_id IS NOT NULL
         ORDER BY l.game_id, l.session_id
        """;

    private static readonly string FullMatchesSql =
        $"""
        SELECT {MatchColumns}
          FROM (SELECT DISTINCT d.game_id FROM game.volta_match AS d WHERE {Of("d")}) AS g
         CROSS JOIN LATERAL (SELECT * FROM game.volta_match AS x
                              WHERE x.game_id = g.game_id
                              ORDER BY x.starts_at DESC, x.event_id DESC
                              LIMIT {MatchesPerGame}) AS m
         ORDER BY m.game_id, m.event_id
        """;

    private static async Task<IReadOnlyList<T>> ReadAsync<T>(
        NpgsqlConnection connection, NpgsqlTransaction transaction, int[]? games, string? since, string sql, Func<NpgsqlDataReader, T> row,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer, Value = (object?)games ?? DBNull.Value });
        if (since is not null)
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = since });
        }

        var rows = new List<T>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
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
}

/// <summary>
/// Where a receiver is in the source's history: the source cluster's <c>system_identifier</c> and the snapshot the receiver last read with
/// (<c>pg_snapshot</c> text, <c>xmin:xmax:xip,…</c>). On the wire <c>&lt;system identifier&gt;/&lt;snapshot&gt;</c>.
/// </summary>
internal sealed partial record RelayCursor(string SystemIdentifier, string Snapshot)
{
    /// <summary>The snapshot's xmax: no writer at or above it was visible in it.</summary>
    public ulong Xmax
    {
        get
        {
            var first = Snapshot.IndexOf(':', StringComparison.Ordinal) + 1;
            var second = Snapshot.IndexOf(':', first);
            return ulong.Parse(Snapshot.AsSpan(first, second - first), NumberStyles.None, CultureInfo.InvariantCulture);
        }
    }

    /// <inheritdoc />
    public override string ToString() => $"{SystemIdentifier}/{Snapshot}";

    /// <summary>A cursor read from its wire form, or null for anything else.</summary>
    public static RelayCursor? TryRead(string? text) =>
        text is not null && text.Length <= 16384 && Form().Match(text) is { Success: true } match
            ? new RelayCursor(match.Groups["system"].Value, match.Groups["snapshot"].Value)
            : null;

    /// <summary>The cursor <paramref name="changes"/> hands on.</summary>
    public static RelayCursor Of(LiveRelayChanges changes) =>
        TryRead(changes.Next) ?? throw new InvalidOperationException($"not a cursor: {changes.Next}");

    [GeneratedRegex(@"^(?<system>[0-9]{1,20})/(?<snapshot>[0-9]{1,20}:[0-9]{1,20}:([0-9]{1,20}(,[0-9]{1,20})*)?)$", RegexOptions.CultureInvariant)]
    private static partial Regex Form();
}

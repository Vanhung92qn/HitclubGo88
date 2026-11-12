using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// What the live monitor reads of the Dealer round mirror once it holds no Sunwin socket of its own (docs/THIET-KE-LIVE.md
/// §4.7 (a): the worker is the only one holding the seed's Sunwin socket, the dashboard's 305/306 tiles read the mirror back).
/// For each game: its newest rounds — the newest is the tile's current round, the settled ones its history (newest first), and
/// the newest write among them the tile's freshness (<c>updated_at</c>, which the feed stamps at the open and at the result).
/// It needs exactly what the monitor's login role holds (live_monitor_reader, V355): SELECT on game.live_round. One query per
/// poll, a bounded slice per game on an index of (game_id, session_id) — on prod the planner walks the primary key backward,
/// 0.12 ms and 84 buffers for two games (2026-11-13) — never a scan of a game's whole mirror, which only grows.
/// </summary>
public sealed class LiveRoundSnapshotReader(NpgsqlDataSource dataSource)
{
    /// <summary>The settled rounds a tile shows: the 20 newest (the read contract of §4.7).</summary>
    public const int HistoryKept = 20;

    /// <summary>The newest rounds read per game: the history, with room for rounds whose result never came.</summary>
    public const int RoundsRead = 40;

    /// <summary>Each asked game's tile; a game with no round in the mirror has an empty one (no round, no history, never written).</summary>
    public async Task<IReadOnlyDictionary<int, LiveRoundSnapshot>> ReadAsync(IReadOnlyCollection<int> gameIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gameIds);
        var rounds = gameIds.Distinct().ToDictionary(id => id, _ => new List<LiveRoundRow>());
        await using var command = dataSource.CreateCommand(
            """
            SELECT g.game_id, r.session_id, r.phase, r.bet_open_at, r.bet_close_at, r.time_bet, r.dealer_name, r.result_raw,
                   r.result_at, r.updated_at
              FROM unnest($1) AS g(game_id)
             CROSS JOIN LATERAL (
                   SELECT session_id, phase, bet_open_at, bet_close_at, time_bet, dealer_name, result_raw, result_at, updated_at
                     FROM game.live_round
                    WHERE game_id = g.game_id
                    ORDER BY session_id DESC
                    LIMIT $2) AS r
             ORDER BY g.game_id, r.session_id DESC
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer, Value = rounds.Keys.ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = RoundsRead });
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds[reader.GetInt32(0)].Add(new LiveRoundRow(
                    reader.GetInt64(1),
                    reader.GetInt16(2),
                    TimeOrNull(reader, 3),
                    TimeOrNull(reader, 4),
                    reader.IsDBNull(5) ? null : reader.GetInt32(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7),
                    TimeOrNull(reader, 8),
                    reader.GetFieldValue<DateTimeOffset>(9)));
            }
        }

        return rounds.ToDictionary(pair => pair.Key, pair => LiveRoundSnapshot.Of(pair.Key, pair.Value));
    }

    private static DateTimeOffset? TimeOrNull(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);
}

/// <summary>One round of the mirror as the monitor reads it (phase 1 betting open, 2 the Dealer's result known).</summary>
public sealed record LiveRoundRow(
    long SessionId, short Phase, DateTimeOffset? BetOpenAt, DateTimeOffset? BetCloseAt, int? TimeBet, string? DealerName,
    string? ResultRaw, DateTimeOffset? ResultAt, DateTimeOffset UpdatedAt)
{
    /// <summary>The Dealer's result is known.</summary>
    public bool IsSettled => Phase == 2 && ResultRaw is not null;
}

/// <summary>
/// A game's tile read from the mirror: its newest round (or none), its newest settled rounds newest first (at most
/// <see cref="LiveRoundSnapshotReader.HistoryKept"/>), and its newest write — the tile's freshness, null if never written.
/// </summary>
public sealed record LiveRoundSnapshot(int GameId, LiveRoundRow? Current, IReadOnlyList<LiveRoundRow> History, DateTimeOffset? LastWriteAt)
{
    internal static LiveRoundSnapshot Of(int gameId, List<LiveRoundRow> newestFirst) =>
        new(
            gameId,
            newestFirst.Count > 0 ? newestFirst[0] : null,
            newestFirst.Where(round => round.IsSettled).Take(LiveRoundSnapshotReader.HistoryKept).ToList(),
            newestFirst.Count > 0 ? newestFirst.Max(round => round.UpdatedAt) : null);
}

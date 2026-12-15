using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>
/// One round of a player's in-game bet history (<see cref="LiveBetStore.ReadPlayerRoundsAsync"/>): the Dealer's round it was laid on, where
/// it stands, what the player put on each gate, what came back, and the Dealer's result. The frame is the game lane's (Xóc Đĩa Live 1954,
/// XocDiaLiveStreamController.ts:958-995; Bầu Cua live 106, C5BCLHistoryBetPopup.ts:115-134; the other C5 tables' 211/218).
/// </summary>
/// <param name="SessionId">The Dealer's round number: the "#" players see.</param>
/// <param name="FirstBetAt">When the player's first bet of the round was taken.</param>
/// <param name="EndedAt">When the round was settled or refunded; null while it is in play.</param>
/// <param name="Stakes">The player's bets summed per gate (the gates of the game's rules).</param>
/// <param name="Stake">All the player put on the round.</param>
/// <param name="Returned">
/// Settled: what came back to the main account, after the rake on the win part. Refunded: the stake, given back whole. In play (open, closed,
/// or being refunded): null — nothing came back yet.
/// </param>
/// <param name="Rake">Settled: the rake the player bore. Refunded: 0. In play: null.</param>
/// <param name="ResultRaw">The Dealer's result the round was settled on, as the money layer stored it; null before it is settled.</param>
public sealed record LivePlayerRound(
    long RoundId,
    long SessionId,
    LiveBetRoundStatus Status,
    LiveVoidReason? VoidReason,
    DateTimeOffset FirstBetAt,
    DateTimeOffset? EndedAt,
    IReadOnlyDictionary<short, long> Stakes,
    long Stake,
    long? Returned,
    long? Rake,
    string? ResultRaw)
{
    /// <summary>What the round did to the player's main account — what came back less what was put on it; null while it is in play.</summary>
    public long? Net => Returned - Stake;
}

/// <summary>A page of a player's rounds of one game, newest first, and how many there are in all (the same rounds).</summary>
public sealed record LivePlayerRounds(long Count, IReadOnlyList<LivePlayerRound> Rounds);

/// <summary>
/// One gate of one of a player's rounds (<see cref="LivePlayerRoundReader.ReadGatesAsync"/>): a row of the generation-B C5 bet history, whose
/// cells read one gate a row (docs/cong/THIET-KE-C5-DOI-B.md §2.9, Q1).
/// </summary>
/// <param name="Round">The whole round, every gate's stake: what the gate's price is checked against.</param>
/// <param name="Gate">The row's gate; what the player put on it is <c>Round.Stakes[Gate]</c>.</param>
public sealed record LivePlayerGate(LivePlayerRound Round, short Gate);

/// <summary>A page of a player's (round, gate) pairs of one game, newest round first and its gates in order, and how many pairs there are in all.</summary>
public sealed record LivePlayerGates(long Count, IReadOnlyList<LivePlayerGate> Gates);

/// <summary>
/// A player's own rounds of a Live game, read only (<see cref="ReadAsync"/>): the in-game history of the live seats, through
/// <see cref="LiveBetStore.ReadPlayerRoundsAsync"/>, and the generation-B bet history over REST (docs/cong/go88/HOP-DONG-LIVE.md §5), which
/// holds no store that moves money. It needs what the runtime role holds: SELECT on game.live_bet_* (V356).
/// </summary>
public sealed class LivePlayerRoundReader(NpgsqlDataSource dataSource)
{
    /// <summary>The most rounds a page of a player's history may ask for.</summary>
    public const int MostRoundsPerPage = 100;

    /// <summary>
    /// A page of <paramref name="playerId"/>'s rounds of <paramref name="gameId"/>, newest first, and how many there are in all — the player's
    /// OWN positions only: nobody else's round, in play or not, is ever read. Ended rounds (settled or refunded) only, or —
    /// <paramref name="inPlayToo"/> — the player's rounds still in play as well (open, closed waiting for the Dealer, being refunded: Bầu Cua
    /// live shows them "Chờ Kết Quả"). <see cref="LivePlayerRounds.Count"/> counts what the page is drawn from. Paged on the players'
    /// index (<c>ix_live_bet_player_player</c>: player, round newest first).
    /// </summary>
    /// <remarks>
    /// What P7b compacts is gone whole (V357): a round ended more than 30 days ago — but each game's newest — leaves the live tables with its
    /// bets and positions, and only the day's statistics stay (report.*). The history, and its count, are of the rounds still kept. What a
    /// gate returned is not stored: a lane that shows it prices the round's stakes by its rules on <see cref="LivePlayerRound.ResultRaw"/>, and
    /// checks the gates add up to <see cref="LivePlayerRound.Returned"/> (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.5).
    /// </remarks>
    public async Task<LivePlayerRounds> ReadAsync(
        short gameId, long playerId, int skip, int limit, bool inPlayToo, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostRoundsPerPage);

        const string Positions = "FROM game.live_bet_player AS p JOIN game.live_bet_round AS r ON r.id = p.round_id";
        var mine = "WHERE p.player_id = $1 AND r.game_id = $2"
            + (inPlayToo ? "" : $" AND r.status IN ({(short)LiveBetRoundStatus.Settled}, {(short)LiveBetRoundStatus.Voided})");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var batch = new NpgsqlBatch(connection)
        {
            BatchCommands =
            {
                Command($"SELECT count(*) {Positions} {mine}"),
                Command(
                    $$"""
                    SELECT r.id, r.session_id, r.status, r.void_reason, p.first_bet_at, coalesce(r.settled_at, r.voided_at),
                           p.stake, p.returned, p.rake, r.result_raw, coalesce(g.gates, '{}'), coalesce(g.amounts, '{}')
                      {{Positions}}
                      -- The player's own bets of the round, summed per gate.
                      LEFT JOIN LATERAL (SELECT array_agg(x.gate ORDER BY x.gate) AS gates, array_agg(x.total ORDER BY x.gate) AS amounts
                                           FROM (SELECT b.gate, sum(b.amount)::bigint AS total
                                                   FROM game.live_bet AS b
                                                  WHERE b.round_id = p.round_id AND b.player_id = p.player_id
                                                  GROUP BY b.gate) AS x) AS g ON true
                     {{mine}}
                     ORDER BY p.round_id DESC
                     OFFSET $3 LIMIT $4
                    """,
                    skip,
                    limit),
            },
            // As BoundedStatements does for a command: whole seconds, never 0 (Npgsql's "wait for ever").
            Timeout = checked((int)Math.Ceiling(LiveBetStore.QuickStatement.TotalSeconds)),
        };

        await using var reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        var count = reader.GetInt64(0);
        await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
        var rounds = new List<LivePlayerRound>(limit);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rounds.Add(RoundOf(reader));
        }

        return new LivePlayerRounds(count, rounds);

        NpgsqlBatchCommand Command(string sql, params int[] page) => PlayerCommand(sql, playerId, gameId, page);
    }

    /// <summary>
    /// A page of <paramref name="playerId"/>'s (round, gate) pairs of <paramref name="gameId"/> — one a gate the player bet on in a round —,
    /// newest round first and its gates in order, with each pair's whole round (every gate's stake, as <see cref="ReadAsync"/> reads it), and
    /// how many pairs there are in all: the generation-B C5 bet history, one gate a row (docs/cong/THIET-KE-C5-DOI-B.md §2.9, Q1). The
    /// player's OWN positions only, rounds in play too. Read only, as <see cref="ReadAsync"/>.
    /// </summary>
    public async Task<LivePlayerGates> ReadGatesAsync(short gameId, long playerId, int skip, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostRoundsPerPage);

        // The player's positions of the game, a row per gate the player bet on in the round.
        const string Pairs =
            """
            FROM game.live_bet_player AS p JOIN game.live_bet_round AS r ON r.id = p.round_id
                 CROSS JOIN LATERAL (SELECT DISTINCT b.gate FROM game.live_bet AS b WHERE b.round_id = p.round_id AND b.player_id = p.player_id) AS g
            WHERE p.player_id = $1 AND r.game_id = $2
            """;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var batch = new NpgsqlBatch(connection)
        {
            BatchCommands =
            {
                PlayerCommand($"SELECT count(*) {Pairs}", playerId, gameId),
                PlayerCommand(
                    $$"""
                    WITH page AS (SELECT p.round_id, g.gate {{Pairs}} ORDER BY p.round_id DESC, g.gate OFFSET $3 LIMIT $4)
                    SELECT r.id, r.session_id, r.status, r.void_reason, p.first_bet_at, coalesce(r.settled_at, r.voided_at),
                           p.stake, p.returned, p.rake, r.result_raw, coalesce(s.gates, '{}'), coalesce(s.amounts, '{}'), page.gate
                      FROM page
                      JOIN game.live_bet_player AS p ON p.round_id = page.round_id AND p.player_id = $1
                      JOIN game.live_bet_round AS r ON r.id = p.round_id
                      -- The player's own bets of the round, summed per gate: every gate, whichever the page holds.
                      LEFT JOIN LATERAL (SELECT array_agg(x.gate ORDER BY x.gate) AS gates, array_agg(x.total ORDER BY x.gate) AS amounts
                                           FROM (SELECT b.gate, sum(b.amount)::bigint AS total
                                                   FROM game.live_bet AS b
                                                  WHERE b.round_id = p.round_id AND b.player_id = p.player_id
                                                  GROUP BY b.gate) AS x) AS s ON true
                     ORDER BY page.round_id DESC, page.gate
                    """,
                    playerId,
                    gameId,
                    skip,
                    limit),
            },
            // As BoundedStatements does for a command: whole seconds, never 0 (Npgsql's "wait for ever").
            Timeout = checked((int)Math.Ceiling(LiveBetStore.QuickStatement.TotalSeconds)),
        };

        await using var reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        var count = reader.GetInt64(0);
        await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
        var gates = new List<LivePlayerGate>(limit);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            gates.Add(new LivePlayerGate(RoundOf(reader), reader.GetInt16(12)));
        }

        return new LivePlayerGates(count, gates);
    }

    /// <summary>A round read from the first twelve columns both pages select, in their order.</summary>
    private static LivePlayerRound RoundOf(NpgsqlDataReader reader)
    {
        var status = (LiveBetRoundStatus)reader.GetInt16(2);
        var stake = reader.GetInt64(6);
        var gates = reader.GetFieldValue<short[]>(10);
        var amounts = reader.GetFieldValue<long[]>(11);
        var stakes = new Dictionary<short, long>(gates.Length);
        for (var i = 0; i < gates.Length; i++)
        {
            stakes[gates[i]] = amounts[i];
        }

        // Settled: the settlement's own columns. Refunded: the stake came back whole, whatever those columns hold. In play: nothing yet.
        var (returned, rake) = status switch
        {
            LiveBetRoundStatus.Settled => ((long?)reader.GetInt64(7), (long?)reader.GetInt64(8)),
            LiveBetRoundStatus.Voided => (stake, 0L),
            _ => ((long?)null, (long?)null),
        };
        return new LivePlayerRound(
            reader.GetInt64(0),
            reader.GetInt64(1),
            status,
            reader.IsDBNull(3) ? null : (LiveVoidReason)reader.GetInt16(3),
            reader.GetFieldValue<DateTimeOffset>(4),
            reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
            stakes,
            stake,
            returned,
            rake,
            status == LiveBetRoundStatus.Settled && !reader.IsDBNull(9) ? reader.GetString(9) : null);
    }

    private static NpgsqlBatchCommand PlayerCommand(string sql, long playerId, short gameId, params int[] page)
    {
        var command = new NpgsqlBatchCommand(sql);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        command.Parameters.Add(Smallint(gameId));
        foreach (var value in page)
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = value });
        }

        return command;
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };
}

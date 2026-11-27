using Games.Qilin;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Qilin;

/// <summary>A settled round as the soi cầu shows it: its number, its walk, its gems.</summary>
public sealed record QilinResultRecord(long Gn, Walk Walk, SlotGems Gems)
{
    /// <summary>The colour gate of the stop.</summary>
    public Gate Colour => Board.ColourOf(Walk.End);

    /// <summary>The parity gate of the stop.</summary>
    public Gate Parity => Board.ParityOf(Walk.End);

    /// <summary>Whether the round popped the jackpot (three alike gems: V290 keeps that a pop).</summary>
    public bool Popped => Gems.AllAlike;
}

/// <summary>What a player staked on one gate of a round, and what it got back.</summary>
public readonly record struct QilinGateResult(Gate Gate, long Stake, long Returned);

/// <summary>A name a pop was shared to, as the jackpot history shows it: its stake on the popped gate and its share.</summary>
public readonly record struct QilinJackpotWinnerLine(string DisplayName, long Stake, long Won);

/// <summary>A pop of a round that ended, as the jackpot history shows it: when it was decided, the round, the amount, the gate, its largest shares.</summary>
public sealed record QilinJackpotPopLine(DateTimeOffset At, long Gn, long Amount, Gate Gate, IReadOnlyList<QilinJackpotWinnerLine> Winners);

/// <summary>
/// One round of a player's history: its number, when the player first bet, the stop (null when refunded), what the player staked and
/// got back in all, and gate by gate.
/// </summary>
public sealed record QilinPlayerRound(long Gn, DateTimeOffset FirstBetAt, int? Stop, long Stake, long Returned, IReadOnlyList<QilinGateResult> Gates)
{
    public long Net => Returned - Stake;
}

/// <summary>A page of a player's history, and how many rounds it has in all (up to <see cref="QilinHistoryStore.MaxPlayerRounds"/>).</summary>
public sealed record QilinPlayerHistoryPage(int Total, IReadOnlyList<QilinPlayerRound> Rounds);

/// <summary>A player of the day's ranking: its net winnings (the client's column "Tiền thắng").</summary>
public sealed record QilinWinner(long PlayerId, string DisplayName, long Net);

/// <summary>
/// The reads behind Kỳ Lân's soi cầu, bet history and ranking: the last settled rounds, a player's rounds, the day's best winners.
/// Read-only, as the runtime role, each one statement bounded by <see cref="ReadStatement"/> — on the pattern of Sun Rồng's history
/// store.
/// </summary>
/// <remarks>
/// 🔴 No read here can carry a result before its time: a round's throw is in its row only from its close (V290), and these reads take
/// settled rounds — whose result the client was told — and refunded ones, which never had a throw.
/// </remarks>
/// <param name="gameId">The game whose rounds are read (the rounds' game_id).</param>
public sealed class QilinHistoryStore(NpgsqlDataSource dataSource, short gameId)
{
    /// <summary>The time one read may take: what a game host gives one query (DatabaseWork.DatabaseBudget, 5 s).</summary>
    public static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    /// <summary>The rounds a player's history goes back to, newest first: as many as Sun Rồng's.</summary>
    public const int MaxPlayerRounds = 500;

    /// <summary>The newest <paramref name="count"/> settled rounds, newest first.</summary>
    public async Task<IReadOnlyList<QilinResultRecord>> ReadLastResultsAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.gn, r.start_position, r.d1, r.d2, r.d3, r.gem1, r.gem2, r.gem3
              FROM game.qilin_round AS r
             WHERE r.game_id = $1 AND r.status = {(short)QilinRoundStatus.Settled}
             ORDER BY r.gn DESC
             LIMIT $2
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(count));

        var results = new List<QilinResultRecord>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new QilinResultRecord(
                reader.GetInt64(0),
                new Walk(reader.GetInt16(1), new Dice(reader.GetInt16(2), reader.GetInt16(3), reader.GetInt16(4))),
                new SlotGems(Gates.Of(reader.GetInt16(5)), Gates.Of(reader.GetInt16(6)), Gates.Of(reader.GetInt16(7)))));
        }

        return results;
    }

    /// <summary>
    /// The page of a player's rounds — settled or refunded — that skips the newest <paramref name="skip"/> and holds at most
    /// <paramref name="take"/>, newest first, among its newest <see cref="MaxPlayerRounds"/>; with how many those are. What each gate
    /// returned is computed again from the round's bets and stored walk with the game's own rules (<see cref="RoundRules.Settle"/>),
    /// and must add up to what the settlement wrote for the player — or the read fails. A refunded round returned every stake.
    /// </summary>
    public async Task<QilinPlayerHistoryPage> ReadPlayerHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH mine AS (
                SELECT p.round_id, p.stake, p.returned, p.first_bet_at
                  FROM game.qilin_round_player AS p
                  JOIN game.qilin_round AS r ON r.id = p.round_id
                 WHERE p.player_id = $1 AND r.game_id = $2
                   AND r.status IN ({(short)QilinRoundStatus.Settled}, {(short)QilinRoundStatus.Voided})
                 ORDER BY p.round_id DESC
                 LIMIT $3),
            page AS (
                SELECT m.round_id, m.stake, m.returned, m.first_bet_at
                  FROM mine AS m
                 ORDER BY m.round_id DESC
                OFFSET $4
                 LIMIT $5)
            SELECT (SELECT count(*) FROM mine)::integer,
                   r.id, r.gn, pg.first_bet_at, r.status, r.start_position, r.d1, r.d2, r.d3,
                   pg.stake, pg.returned, b.id, b.gate, b.amount
              FROM (SELECT 1) AS one
              LEFT JOIN page AS pg ON true
              LEFT JOIN game.qilin_round AS r ON r.id = pg.round_id
              LEFT JOIN game.qilin_bet AS b ON b.round_id = pg.round_id AND b.player_id = $1
             ORDER BY r.id DESC, b.id
            """,
            ReadStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(MaxPlayerRounds));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(take));

        var total = 0;
        var pageRounds = new List<(long Id, long Gn, DateTimeOffset FirstBetAt, Walk? Walk, long Stake, long? Returned, List<PlacedBet> Bets)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                total = reader.GetInt32(0);
                if (reader.IsDBNull(1))
                {
                    continue;
                }

                var roundId = reader.GetInt64(1);
                if (pageRounds.Count == 0 || pageRounds[^1].Id != roundId)
                {
                    var settled = (QilinRoundStatus)reader.GetInt16(4) == QilinRoundStatus.Settled;
                    pageRounds.Add((
                        roundId,
                        reader.GetInt64(2),
                        reader.GetFieldValue<DateTimeOffset>(3),
                        settled ? new Walk(reader.GetInt16(5), new Dice(reader.GetInt16(6), reader.GetInt16(7), reader.GetInt16(8))) : null,
                        reader.GetInt64(9),
                        reader.IsDBNull(10) ? null : reader.GetInt64(10),
                        []));
                }

                if (reader.IsDBNull(11))
                {
                    throw new InvalidOperationException($"Player {playerId} has a position in Qilin round {roundId} without a bet.");
                }

                pageRounds[^1].Bets.Add(new PlacedBet(reader.GetInt64(11), playerId, Gates.Of(reader.GetInt16(12)), reader.GetInt64(13)));
            }
        }

        var rounds = new List<QilinPlayerRound>(pageRounds.Count);
        foreach (var round in pageRounds)
        {
            rounds.Add(round.Walk is { } walk
                ? Settled(round.Id, playerId, round.Gn, round.FirstBetAt, walk, round.Stake, round.Returned, round.Bets)
                : Refunded(round.Id, playerId, round.Gn, round.FirstBetAt, round.Stake, round.Returned, round.Bets));
        }

        return new QilinPlayerHistoryPage(total, rounds);
    }

    private static QilinPlayerRound Settled(
        long roundId, long playerId, long gn, DateTimeOffset firstBetAt, Walk walk, long stake, long? returned, List<PlacedBet> bets)
    {
        var outcome = RoundRules.Settle(bets, walk);
        if (returned is null || outcome.TotalStake != stake || outcome.TotalReturned != returned)
        {
            throw new InvalidOperationException(
                $"Qilin round {roundId}: player {playerId}'s bets add up to {outcome.TotalStake} staked and {outcome.TotalReturned} returned, "
                + $"the settlement wrote {stake} and {(returned is { } written ? written : "nothing")}.");
        }

        var gates = outcome.Bets
            .GroupBy(bet => bet.Gate)
            .OrderBy(gate => gate.Key)
            .Select(gate => new QilinGateResult(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Returned)))
            .ToList();
        return new QilinPlayerRound(gn, firstBetAt, walk.End, stake, outcome.TotalReturned, gates);
    }

    private static QilinPlayerRound Refunded(
        long roundId, long playerId, long gn, DateTimeOffset firstBetAt, long stake, long? returned, List<PlacedBet> bets)
    {
        // A refund writes no result: what came back is the stake, bet by bet.
        if (returned is not null || bets.Sum(bet => bet.Amount) != stake)
        {
            throw new InvalidOperationException($"Qilin round {roundId} was refunded, and player {playerId}'s position is not its bets.");
        }

        var gates = bets
            .GroupBy(bet => bet.Gate)
            .OrderBy(gate => gate.Key)
            .Select(gate => new QilinGateResult(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Amount)))
            .ToList();
        return new QilinPlayerRound(gn, firstBetAt, null, stake, stake, gates);
    }

    /// <summary>
    /// The players whose net winnings over the rounds settled in [<paramref name="settledFrom"/>, <paramref name="settledUntil"/>) are
    /// above 0, best first (ties by player id), at most <paramref name="count"/>; test accounts and the crowd (kind 3) left out, as in Sun
    /// Rồng's. The client's ranking is "Tiền thắng" (rankingPopup.prefab shows sprites/Main/Popup/Text_tienthang.png).
    /// </summary>
    public async Task<IReadOnlyList<QilinWinner>> ReadTopWinnersAsync(
        DateTimeOffset settledFrom, DateTimeOffset settledUntil, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // The window's rounds are found by game number (as Sun Rồng's): from the newest round that opened before the start.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT w.player_id, pl.display_name, w.net
              FROM (SELECT p.player_id, sum(p.returned - p.stake)::bigint AS net
                      FROM game.qilin_round AS r
                      JOIN game.qilin_round_player AS p ON p.round_id = r.id
                     WHERE r.game_id = $1
                       AND r.gn >= coalesce((SELECT b.gn
                                               FROM game.qilin_round AS b
                                              WHERE b.game_id = $1 AND b.opens_at < $2
                                              ORDER BY b.gn DESC
                                              LIMIT 1), 0)
                       AND r.status = {(short)QilinRoundStatus.Settled} AND r.settled_at >= $2 AND r.settled_at < $3
                       AND {NotTestNorCrowd}
                     GROUP BY p.player_id
                    HAVING sum(p.returned - p.stake) > 0) AS w
              JOIN identity.player AS pl ON pl.id = w.player_id
             ORDER BY w.net DESC, w.player_id
             LIMIT $4
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Timestamp(settledFrom));
        command.Parameters.Add(Timestamp(settledUntil));
        command.Parameters.Add(Integer(count));

        var winners = new List<QilinWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new QilinWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    /// <summary>
    /// The pool as the game has told it, for the lobby's list (docs/THIET-KE-QILIN.md §11): a round's close decides its pop and puts the
    /// pool back at its seed while the qilin still walks — until that round is settled (its result told), what it popped; otherwise the
    /// pool. One statement, one snapshot. Null when the game has no pool.
    /// </summary>
    public async Task<long?> ReadShownPoolAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT coalesce((SELECT p.amount
                               FROM game.jackpot_pop AS p
                               JOIN game.qilin_round AS r ON r.id = p.round_id AND r.game_id = p.game_id
                              WHERE p.game_id = j.game_id AND p.status = 2 AND r.status <> {(short)QilinRoundStatus.Settled}
                              ORDER BY p.id DESC
                              LIMIT 1),
                            j.amount)
              FROM game.jackpot_pool AS j
             WHERE j.game_id = $1
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        var amount = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return amount is null or DBNull ? null : (long)amount;
    }

    /// <summary>The crowd's names: kind 3, never a test account, never one of Tài Xỉu's two pools (docs/THIET-KE-BOT-CHUNG.md §2.1).</summary>
    public async Task<IReadOnlyList<QilinCrowdName>> ReadCrowdIdentitiesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT p.id, p.display_name, p.created_at
              FROM identity.player AS p
             WHERE p.kind = 3
               AND NOT p.is_test_account
               AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
             ORDER BY p.id
            """,
            ReadStatement);
        var names = new List<QilinCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new QilinCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }

    /// <summary>The shares of a pop the history shows at most.</summary>
    public const int WinnersShown = 25;

    /// <summary>
    /// A page of the game's pops, newest first, each with its <see cref="WinnersShown"/> largest shares, and how many there are. 🔴 Only
    /// the pops of rounds that ended: a popped round still walking has told nobody its gate yet (its payout frame comes at the
    /// settlement), so its pop waits. A round compacted away (P7b) ended long ago.
    /// </summary>
    public async Task<(IReadOnlyList<QilinJackpotPopLine> Pops, long Count)> ReadJackpotPopsAsync(int skip, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        var ended = $"""
            SELECT p.id, p.gn, p.amount, p.gate, coalesce(p.decided_at, p.asked_at) AS at
              FROM game.jackpot_pop AS p
             WHERE p.game_id = $1 AND p.status = 2
               AND NOT EXISTS (SELECT 1 FROM game.qilin_round AS r
                                WHERE r.id = p.round_id AND r.game_id = p.game_id AND r.status <> {(short)QilinRoundStatus.Settled})
            """;
        var pops = new List<(long Id, long Gn, long Amount, short Gate, DateTimeOffset At)>(limit);
        long count = 0;
        await using (var command = dataSource.CreateCommand(
            $"""
            WITH ended AS ({ended})
            SELECT (SELECT count(*) FROM ended), page.id, page.gn, page.amount, page.gate, page.at
              FROM (SELECT 1) AS one
              LEFT JOIN LATERAL (SELECT * FROM ended ORDER BY ended.id DESC OFFSET $2 LIMIT $3) AS page ON true
            """,
            ReadStatement))
        {
            command.Parameters.Add(Smallint(gameId));
            command.Parameters.Add(Integer(skip));
            command.Parameters.Add(Integer(limit));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                count = reader.GetInt64(0);
                if (!reader.IsDBNull(1))
                {
                    pops.Add((reader.GetInt64(1), reader.GetInt64(2), reader.IsDBNull(3) ? 0 : reader.GetInt64(3), reader.GetInt16(4),
                        reader.GetFieldValue<DateTimeOffset>(5)));
                }
            }
        }

        if (pops.Count == 0)
        {
            return ([], count);
        }

        var winners = pops.ToDictionary(pop => pop.Id, _ => new List<QilinJackpotWinnerLine>());
        await using (var command = dataSource.CreateCommand(
            """
            SELECT ranked.pop_id, ranked.display_name, ranked.stake, ranked.won
              FROM (SELECT s.pop_id, s.display_name, s.stake, s.won,
                           row_number() OVER (PARTITION BY s.pop_id ORDER BY s.won DESC, s.player_id) AS place
                      FROM game.jackpot_share AS s
                     WHERE s.pop_id = ANY ($1)) AS ranked
             WHERE ranked.place <= $2
             ORDER BY ranked.pop_id, ranked.place
            """,
            ReadStatement))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = pops.Select(pop => pop.Id).ToArray() });
            command.Parameters.Add(Integer(WinnersShown));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                winners[reader.GetInt64(0)].Add(new QilinJackpotWinnerLine(reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3)));
            }
        }

        return ([.. pops.Select(pop => new QilinJackpotPopLine(pop.At, pop.Gn, pop.Amount, Gates.Of(pop.Gate), winners[pop.Id]))], count);
    }

    /// <summary>The position's player (<c>p.player_id</c>) is neither a test account nor of the crowd (kind 3).</summary>
    private const string NotTestNorCrowd =
        """
        NOT EXISTS (SELECT FROM identity.player AS t
                     WHERE t.id = p.player_id AND (t.is_test_account OR t.kind = 3 OR t.status = 3))
        """;

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value.ToUniversalTime() };
}

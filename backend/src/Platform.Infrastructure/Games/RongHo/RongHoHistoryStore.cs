using Games.RongHo;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.RongHo;

/// <summary>
/// A round whose cards were shown, as the soi cầu and a waiting table show it: its number, its cards, and the five gems of a
/// version that has a slot (null for one without — the Ktek bundle, V1075).
/// </summary>
public sealed record RongHoResultRecord(long Gn, DateTimeOffset OpensAt, Coup Coup, SlotGems? Gems);

/// <summary>What a player staked on one gate of a round, and what the settlement gave back for it.</summary>
public sealed record RongHoGateResult(int Gate, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <summary>
/// One settled round of a player: when it first bet in the round (what the history shows, not the round's opening), the
/// round's cards, the player's totals and each gate it bet on (ascending), with the round's commitment where its version has
/// one (<see cref="RoundCommitment"/>: the Ktek bundle 2507 always, the Dual bundle 507 never).
/// </summary>
public sealed record RongHoPlayerRound(
    long Gn,
    DateTimeOffset FirstBetAt,
    Coup Coup,
    long Stake,
    long Returned,
    IReadOnlyList<RongHoGateResult> Gates,
    RoundCommitment? Commitment = null)
{
    public long Net => Returned - Stake;
}

/// <summary>A page of a player's history, and how many rounds the whole history holds (at most <see cref="RongHoHistoryStore.MaxPlayerRounds"/>).</summary>
public sealed record RongHoPlayerHistoryPage(int Total, IReadOnlyList<RongHoPlayerRound> Rounds);

/// <summary>A player of the day's top winners: its net winnings over the window, always above 0.</summary>
public sealed record RongHoWinner(long PlayerId, string DisplayName, long Net);

/// <summary>A player of one round and what it has staked in it, over every gate.</summary>
public sealed record RongHoBettor(long PlayerId, string DisplayName, long Stake);

/// <summary>A guest as the virtual table and the virtual top know it: its id and its name, never its money.</summary>
public sealed record RongHoBot(long PlayerId, string DisplayName);

/// <summary>A crowd name (kind 3) as read: its id, its name, and when it was made — what CrowdNames places it by.</summary>
public readonly record struct RongHoCrowdName(long Id, string DisplayName, DateTimeOffset CreatedAt)
{
    public CrowdIdentity Identity => new(Id, CreatedAt);
}

/// <summary>
/// The reads behind Rồng Hổ's soi cầu, bet history and honour board and the seats of its table: the last results, a player's
/// settled rounds, the day's top winners and the biggest bettors of a round. Read-only, as the runtime role, each one
/// statement bounded by <see cref="ReadStatement"/> — on the pattern of Bầu Cua's history store.
/// </summary>
/// <remarks>
/// 🔴 The game's fairness: a round's cards are in its row from the open, so they leave the database here only once its
/// cards are shown (<c>reveals_at &lt;= clock_timestamp()</c>, the database's clock as the round's schedule is) — before it,
/// an open round's would be a sure bet (CLAUDE.md rule 17). Voided rounds are never shown: they have no result.
/// </remarks>
/// <param name="gameId">The game whose rounds are read (the rounds' game_id); the crowd's names are every game's.</param>
public sealed class RongHoHistoryStore(NpgsqlDataSource dataSource, short gameId, IRongHoBoard? board = null)
{
    /// <summary>
    /// The version whose rounds this store reads. Needed only to work a settled round out again
    /// (<see cref="ReadPlayerHistoryAsync"/>); a caller that only reads names or results may leave it out, and asking for it
    /// then throws rather than falling back on a version's paytable that is not this game's (CLAUDE.md rule 20).
    /// </summary>
    private IRongHoBoard Board => board
        ?? throw new InvalidOperationException($"The history store of game {gameId} was built without its board: it cannot work a round out again.");

    /// <summary>The time one read may take: what a game host gives one query (DatabaseWork.DatabaseBudget, 5 s).</summary>
    public static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    /// <summary>The rounds a player's history goes back to, newest first: as many as Bầu Cua's.</summary>
    public const int MaxPlayerRounds = 500;

    /// <summary>
    /// The newest <paramref name="count"/> rounds whose cards were shown — closed or settled, never voided — newest first.
    /// </summary>
    public async Task<IReadOnlyList<RongHoResultRecord>> ReadLastResultsAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.gn, r.opens_at, r.dragon_card, r.tiger_card, r.gem1, r.gem2, r.gem3, r.gem4, r.gem5
              FROM game.rongho_round AS r
             WHERE r.game_id = $1 AND r.status IN ({(short)RongHoRoundStatus.Closed}, {(short)RongHoRoundStatus.Settled})
               AND r.reveals_at <= clock_timestamp()
             ORDER BY r.gn DESC
             LIMIT $2
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(count));

        var results = new List<RongHoResultRecord>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var gems = reader.IsDBNull(4)
                ? (SlotGems?)null
                : new SlotGems(reader.GetInt16(4), reader.GetInt16(5), reader.GetInt16(6), reader.GetInt16(7), reader.GetInt16(8));
            results.Add(new RongHoResultRecord(reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), ReadCoup(reader, 2), gems));
        }

        return results;
    }

    /// <summary>
    /// The page of a player's settled rounds that skips the newest <paramref name="skip"/> and holds at most
    /// <paramref name="take"/>, newest first, among its newest <see cref="MaxPlayerRounds"/>; with how many those are. What
    /// each gate returned is computed again from the round's bets and cards with THIS version's rules
    /// (<see cref="IRongHoBoard.Settle"/>), and must add up to what the settlement wrote for the player — or the read fails.
    /// </summary>
    public async Task<RongHoPlayerHistoryPage> ReadPlayerHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH mine AS (
                SELECT p.round_id, p.stake, p.returned, p.first_bet_at
                  FROM game.rongho_round_player AS p
                  JOIN game.rongho_round AS r ON r.id = p.round_id
                 WHERE p.player_id = $1 AND r.game_id = $2 AND r.status = {(short)RongHoRoundStatus.Settled}
                   AND r.reveals_at <= clock_timestamp()
                 ORDER BY p.round_id DESC
                 LIMIT $3),
            page AS (
                SELECT m.round_id, m.stake, m.returned, m.first_bet_at
                  FROM mine AS m
                 ORDER BY m.round_id DESC
                OFFSET $4
                 LIMIT $5)
            SELECT (SELECT count(*) FROM mine)::integer,
                   r.id, r.gn, pg.first_bet_at, r.dragon_card, r.tiger_card,
                   pg.stake, pg.returned, b.id, b.gate, b.amount,
                   r.result_key, r.key_index, r.md5
              FROM (SELECT 1) AS one
              LEFT JOIN page AS pg ON true
              LEFT JOIN game.rongho_round AS r ON r.id = pg.round_id
              LEFT JOIN game.rongho_bet AS b ON b.round_id = pg.round_id AND b.player_id = $1
             ORDER BY r.id DESC, b.id
            """,
            ReadStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(MaxPlayerRounds));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(take));

        var total = 0;
        var pageRounds = new List<(long Id, long Gn, DateTimeOffset FirstBetAt, Coup Coup, long Stake, long Returned, RoundCommitment? Commitment, List<PlacedBet> Bets)>();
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
                    pageRounds.Add((
                        roundId,
                        reader.GetInt64(2),
                        reader.GetFieldValue<DateTimeOffset>(3),
                        ReadCoup(reader, 4),
                        reader.GetInt64(6),
                        reader.IsDBNull(7) ? throw new InvalidOperationException($"Rong Ho round {roundId} is settled without the result of player {playerId}.") : reader.GetInt64(7),
                        // The three go in together or not at all (V1075 ck_rongho_round_commitment_parts).
                        reader.IsDBNull(13) ? null : new RoundCommitment(reader.GetString(11), reader.GetInt16(12), reader.GetString(13)),
                        []));
                }

                if (reader.IsDBNull(8))
                {
                    throw new InvalidOperationException($"Player {playerId} has a position in Rong Ho round {roundId} without a bet.");
                }

                pageRounds[^1].Bets.Add(new PlacedBet(reader.GetInt64(8), playerId, reader.GetInt16(9), reader.GetInt64(10)));
            }
        }

        var rounds = new List<RongHoPlayerRound>(pageRounds.Count);
        foreach (var round in pageRounds)
        {
            var outcome = Board.Settle(round.Bets, round.Coup);
            if (outcome.TotalStake != round.Stake || outcome.TotalReturned != round.Returned)
            {
                throw new InvalidOperationException(
                    $"Rong Ho round {round.Id}: player {playerId}'s bets add up to {outcome.TotalStake} staked and {outcome.TotalReturned} returned, "
                    + $"the settlement wrote {round.Stake} and {round.Returned}.");
            }

            var gates = outcome.Bets
                .GroupBy(bet => bet.GateId)
                .OrderBy(gate => gate.Key)
                .Select(gate => new RongHoGateResult(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Returned)))
                .ToList();
            rounds.Add(new RongHoPlayerRound(round.Gn, round.FirstBetAt, round.Coup, round.Stake, round.Returned, gates, round.Commitment));
        }

        return new RongHoPlayerHistoryPage(total, rounds);
    }

    /// <summary>
    /// The players whose net winnings over the rounds settled in [<paramref name="settledFrom"/>, <paramref name="settledUntil"/>)
    /// are above 0, best first (ties by player id), at most <paramref name="count"/>; test accounts and the crowd (kind 3)
    /// left out, as in Bầu Cua's.
    /// </summary>
    public async Task<IReadOnlyList<RongHoWinner>> ReadTopWinnersAsync(
        DateTimeOffset settledFrom, DateTimeOffset settledUntil, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // The window's rounds are found by game number (as Bầu Cua's): from the newest round that opened before the start.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT w.player_id, pl.display_name, w.net
              FROM (SELECT p.player_id, sum(p.returned - p.stake)::bigint AS net
                      FROM game.rongho_round AS r
                      JOIN game.rongho_round_player AS p ON p.round_id = r.id
                     WHERE r.game_id = $1
                       AND r.gn >= coalesce((SELECT b.gn
                                               FROM game.rongho_round AS b
                                              WHERE b.game_id = $1 AND b.opens_at < $2
                                              ORDER BY b.gn DESC
                                              LIMIT 1), 0)
                       AND r.status = {(short)RongHoRoundStatus.Settled} AND r.settled_at >= $2 AND r.settled_at < $3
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

        var winners = new List<RongHoWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new RongHoWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    /// <summary>
    /// The players of round <paramref name="roundId"/> by what they have staked in it — most first, ties by player id — at most
    /// <paramref name="count"/>. Test accounts and the crowd left out. No card is read: stakes are not the round's secret.
    /// </summary>
    public async Task<IReadOnlyList<RongHoBettor>> ReadTopBettorsAsync(long roundId, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT p.player_id, pl.display_name, p.stake
              FROM game.rongho_round_player AS p
              JOIN identity.player AS pl ON pl.id = p.player_id
             WHERE p.round_id = $1
               AND {NotTestNorCrowd}
             ORDER BY p.stake DESC, p.player_id
             LIMIT $2
            """,
            ReadStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Integer(count));

        var bettors = new List<RongHoBettor>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bettors.Add(new RongHoBettor(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return bettors;
    }

    /// <summary>
    /// The crowd's names (kind 3) the virtual table and the virtual top are given by CrowdNames: every one but the crowd's
    /// pools — they hold real money — and test accounts, in id order. Names only: a guest's money at the table is the table's.
    /// </summary>
    public async Task<IReadOnlyList<RongHoCrowdName>> ReadCrowdIdentitiesAsync(CancellationToken cancellationToken)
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
        var names = new List<RongHoCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new RongHoCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }

    /// <summary>The position's player (<c>p.player_id</c>) is neither a test account nor of the crowd (kind 3).</summary>
    private const string NotTestNorCrowd =
        """
        NOT EXISTS (SELECT FROM identity.player AS t
                     WHERE t.id = p.player_id AND (t.is_test_account OR t.kind = 3 OR t.status = 3))
        """;

    /// <summary>dragon_card, tiger_card from <paramref name="first"/> on.</summary>
    private static Coup ReadCoup(NpgsqlDataReader reader, int first) =>
        new(Card.OfKind(reader.GetInt16(first)), Card.OfKind(reader.GetInt16(first + 1)));

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value.ToUniversalTime() };
}

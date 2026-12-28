using Games.BauCua;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.BauCua;

/// <summary>
/// A round whose result phase has started, as the results history shows it: its game number, when it opened, its three
/// animals and its slot reels: Lộc Thú's two, FourReels' four (none for the classic's rounds and the rounds before V032).
/// </summary>
/// <param name="LuckyNumber">The round's six-digit lucky number (V910): Bầu Cua Mini's rounds alone have one.</param>
public sealed record BauCuaResultRecord(long Gn, DateTimeOffset OpensAt, Dice Dice, BauCuaReels? Reels = null, int? LuckyNumber = null);

/// <summary>What a player staked on one gate of a round, and what the settlement gave back for it.</summary>
public sealed record BauCuaGateResult(int Gate, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <summary>
/// One settled round of a player: when it first bet in the round (what the history shows, not the round's opening), the
/// round's three animals, the player's totals and each gate it bet on (ascending).
/// </summary>
/// <param name="LuckyNumber">The round's six-digit lucky number (V910): Bầu Cua Mini's rounds alone have one.</param>
/// <param name="JackpotWon">What a pop of this round paid THIS player's wallet; 0 when the round did not pop or it took no share.</param>
public sealed record BauCuaPlayerRound(
    long Gn,
    DateTimeOffset FirstBetAt,
    Dice Dice,
    long Stake,
    long Returned,
    IReadOnlyList<BauCuaGateResult> Gates,
    int? LuckyNumber = null,
    long JackpotWon = 0)
{
    public long Net => Returned - Stake;
}

/// <summary>A page of a player's history, and how many rounds the whole history holds (at most <see cref="BauCuaHistoryStore.MaxPlayerRounds"/>).</summary>
public sealed record BauCuaPlayerHistoryPage(int Total, IReadOnlyList<BauCuaPlayerRound> Rounds);

/// <summary>A player of the day's top winners: its net winnings over the window, always above 0.</summary>
public sealed record BauCuaWinner(long PlayerId, string DisplayName, long Net);

/// <summary>A player of one round and what it has staked in it, over every gate.</summary>
/// <param name="AvatarId">The avatar it chose; null for none.</param>
public sealed record BauCuaBettor(long PlayerId, string DisplayName, long Stake, short? AvatarId = null);

/// <summary>A guest as the virtual table and the virtual top know it: its id and its name, never its money.</summary>
public sealed record BauCuaBot(long PlayerId, string DisplayName);

/// <summary>A crowd name (kind 3) as read: its id, its name, and when it was made — what CrowdNames places it by.</summary>
public readonly record struct BauCuaCrowdName(long Id, string DisplayName, DateTimeOffset CreatedAt)
{
    public CrowdIdentity Identity => new(Id, CreatedAt);
}

/// <summary>
/// The reads behind Bau Cua's history and honour board (docs/THIET-KE-BAU-CUA.md §2, §7 B5) and the seats of its table: the
/// last results, a player's settled rounds, the day's top winners and the biggest bettors of a round. Read-only, as the
/// runtime role, each one statement bounded by <see cref="ReadStatement"/> — on the pattern of Sicbo's history store.
/// </summary>
/// <remarks>
/// <para>
/// 🔴 The game's fairness: a round's three animals are drawn when it OPENS and are in its row from then on (V021), so they
/// leave the database here only once its result phase has started (<c>reveals_at &lt;= clock_timestamp()</c>, the
/// database's clock as the round's schedule is) — before it, the result of a round still being played would be out, and
/// an open round's would be a sure bet. Voided rounds are never shown: they have no result.
/// </para>
/// <para>
/// Every read rests on what V021 and <see cref="BauCuaRoundStore.OpenAsync"/> hold together: one live round per game, and
/// the next opens only once the last is no longer live (and, when settled, has ended) — so game numbers, the instants
/// rounds open at and the instants settled rounds were settled at all rise together.
/// </para>
/// </remarks>
/// <param name="gameId">The Bầu Cua version whose rounds are read (the rounds' game_id); the crowd's names are every game's.</param>
public sealed class BauCuaHistoryStore(NpgsqlDataSource dataSource, short gameId)
{
    /// <summary>The time one read may take: what a game host gives one query (DatabaseWork.DatabaseBudget, 5 s).</summary>
    public static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    /// <summary>The rounds a player's history goes back to, newest first: as many as Tài Xỉu's bet history shows (TaiXiuClassicBetHistoryCommand.MaxItems).</summary>
    public const int MaxPlayerRounds = 500;

    /// <summary>
    /// The newest <paramref name="count"/> rounds whose result phase has started — closed or settled, never voided — newest
    /// first (<see cref="BauCuaResultRecord"/>).
    /// </summary>
    public async Task<IReadOnlyList<BauCuaResultRecord>> ReadLastResultsAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // Walks the (game_id, gn) index down from the newest round: a round open or frozen to void, a voided one and a closed
        // one still before its result are skipped, the rest are taken until `count`. Closed (its result phase may have
        // started) or settled: a round played to its result.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.gn, r.opens_at, r.die1, r.die2, r.die3, r.reel1, r.reel2, r.reel3, r.reel4, r.jp_ticket
              FROM game.baucua_round AS r
             WHERE r.game_id = $1 AND r.status IN ({(short)BauCuaRoundStatus.Closed}, {(short)BauCuaRoundStatus.Settled})
               AND r.reveals_at <= clock_timestamp()
             ORDER BY r.gn DESC
             LIMIT $2
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(count));

        var results = new List<BauCuaResultRecord>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var reels = reader.IsDBNull(5)
                ? (BauCuaReels?)null
                : new BauCuaReels(
                    (Animal)reader.GetInt16(5),
                    (Animal)reader.GetInt16(6),
                    reader.IsDBNull(7) ? null : (Animal)reader.GetInt16(7),
                    reader.IsDBNull(8) ? null : (Animal)reader.GetInt16(8));
            results.Add(new BauCuaResultRecord(
                reader.GetInt64(0),
                reader.GetFieldValue<DateTimeOffset>(1),
                ReadDice(reader, 2),
                reels,
                reader.IsDBNull(9) ? null : reader.GetInt32(9)));
        }

        return results;
    }

    /// <summary>
    /// The page of a player's settled rounds that skips the newest <paramref name="skip"/> and holds at most
    /// <paramref name="take"/>, newest first, among its newest <see cref="MaxPlayerRounds"/>; with how many those are. What
    /// each gate returned is computed again from the round's bets and result with the game's own rules
    /// (<see cref="RoundRules.Settle"/>), and must add up to what the settlement wrote for the player — or the read fails.
    /// </summary>
    public async Task<BauCuaPlayerHistoryPage> ReadPlayerHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        // `mine` walks ix_baucua_round_player_player (player, round DESC); the page's bets come by the request key's index
        // (round, player, …). One row per bet of the page, and one row with only the count when the page is empty.
        await using var command = dataSource.CreateCommand(
            $"""
            WITH mine AS (
                SELECT p.round_id, p.stake, p.returned, p.first_bet_at
                  FROM game.baucua_round_player AS p
                  JOIN game.baucua_round AS r ON r.id = p.round_id
                 WHERE p.player_id = $1 AND r.game_id = $2 AND r.status = {(short)BauCuaRoundStatus.Settled}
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
                   r.id, r.gn, pg.first_bet_at, r.die1, r.die2, r.die3,
                   pg.stake, pg.returned, b.id, b.gate, b.amount,
                   r.jp_ticket, sh.won
              FROM (SELECT 1) AS one
              LEFT JOIN page AS pg ON true
              LEFT JOIN game.baucua_round AS r ON r.id = pg.round_id
              LEFT JOIN game.baucua_bet AS b ON b.round_id = pg.round_id AND b.player_id = $1
              LEFT JOIN game.jackpot_pop AS jp
                     ON jp.round_id = pg.round_id AND jp.game_id = $2 AND jp.status = {(short)JackpotPopStatus.Popped}
              LEFT JOIN game.jackpot_share AS sh
                     ON sh.pop_id = jp.id AND sh.player_id = $1 AND sh.wallet
             ORDER BY r.id DESC, b.id
            """,
            ReadStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(MaxPlayerRounds));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(take));

        var total = 0;
        var pageRounds = new List<(long Id, long Gn, DateTimeOffset FirstBetAt, Dice Dice, long Stake, long Returned, int? LuckyNumber, long JackpotWon, List<PlacedBet> Bets)>();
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
                        ReadDice(reader, 4),
                        reader.GetInt64(7),
                        reader.IsDBNull(8) ? throw new InvalidOperationException($"Bau Cua round {roundId} is settled without the result of player {playerId}.") : reader.GetInt64(8),
                        reader.IsDBNull(12) ? null : reader.GetInt32(12),
                        reader.IsDBNull(13) ? 0 : reader.GetInt64(13),
                        []));
                }

                if (reader.IsDBNull(9))
                {
                    throw new InvalidOperationException($"Player {playerId} has a position in Bau Cua round {roundId} without a bet.");
                }

                pageRounds[^1].Bets.Add(new PlacedBet(reader.GetInt64(9), playerId, reader.GetInt16(10), reader.GetInt64(11)));
            }
        }

        var rounds = new List<BauCuaPlayerRound>(pageRounds.Count);
        foreach (var round in pageRounds)
        {
            var outcome = RoundRules.Settle(round.Bets, round.Dice);
            if (outcome.TotalStake != round.Stake || outcome.TotalReturned != round.Returned)
            {
                throw new InvalidOperationException(
                    $"Bau Cua round {round.Id}: player {playerId}'s bets add up to {outcome.TotalStake} staked and {outcome.TotalReturned} returned, "
                    + $"the settlement wrote {round.Stake} and {round.Returned}.");
            }

            var gates = outcome.Bets
                .GroupBy(bet => bet.GateId)
                .OrderBy(gate => gate.Key)
                .Select(gate => new BauCuaGateResult(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Returned)))
                .ToList();
            rounds.Add(new BauCuaPlayerRound(
                round.Gn, round.FirstBetAt, round.Dice, round.Stake, round.Returned, gates, round.LuckyNumber, round.JackpotWon));
        }

        return new BauCuaPlayerHistoryPage(total, rounds);
    }

    /// <summary>
    /// The players whose net winnings — what the round returned less what they staked — over the rounds settled in
    /// [<paramref name="settledFrom"/>, <paramref name="settledUntil"/>) are above 0, best first (ties by player id), at most
    /// <paramref name="count"/>; test accounts and the crowd (kind 3, P7c) left out, as in Tài Xỉu's ranking (TaiXiuRankingStore).
    /// </summary>
    public async Task<IReadOnlyList<BauCuaWinner>> ReadTopWinnersAsync(
        DateTimeOffset settledFrom, DateTimeOffset settledUntil, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // No index on settled_at: the rounds of the window are found by game number. A round settled at or after the start
        // opened at or after the newest round that opened before it (`b`): every older one was settled before that one
        // opened. `b` walks the (game_id, gn) index down from the newest round and stops at the first that opened before
        // the start — the window's rounds and one more — and the rounds from it on are an index range.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT w.player_id, pl.display_name, w.net
              FROM (SELECT p.player_id, sum(p.returned - p.stake)::bigint AS net
                      FROM game.baucua_round AS r
                      JOIN game.baucua_round_player AS p ON p.round_id = r.id
                     WHERE r.game_id = $1
                       AND r.gn >= coalesce((SELECT b.gn
                                               FROM game.baucua_round AS b
                                              WHERE b.game_id = $1 AND b.opens_at < $2
                                              ORDER BY b.gn DESC
                                              LIMIT 1), 0)
                       AND r.status = {(short)BauCuaRoundStatus.Settled} AND r.settled_at >= $2 AND r.settled_at < $3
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

        var winners = new List<BauCuaWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new BauCuaWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    /// <summary>
    /// The players of round <paramref name="roundId"/> by what they have staked in it over every gate — most first, ties by
    /// player id — at most <paramref name="count"/>: the round's biggest bettors, who are seated at the table. Test accounts
    /// and the crowd (kind 3, P7c) left out, as from the top winners. No result is read: stakes are not the round's secret.
    /// </summary>
    public async Task<IReadOnlyList<BauCuaBettor>> ReadTopBettorsAsync(long roundId, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // The round's positions come by their key (round, player); a round's players are sorted in memory.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT p.player_id, pl.display_name, p.stake, pl.avatar_id
              FROM game.baucua_round_player AS p
              JOIN identity.player AS pl ON pl.id = p.player_id
             WHERE p.round_id = $1
               AND {NotTestNorCrowd}
             ORDER BY p.stake DESC, p.player_id
             LIMIT $2
            """,
            ReadStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Integer(count));

        var bettors = new List<BauCuaBettor>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bettors.Add(new BauCuaBettor(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), reader.IsDBNull(3) ? null : reader.GetInt16(3)));
        }

        return bettors;
    }

    /// <summary>
    /// The crowd's names (kind 3, P7c) the virtual table and the virtual top are given by CrowdNames (docs/THIET-KE-BOT-CHUNG.md
    /// §2.1; owner, 2026-10-16: a name for every seat, guest and racer): every one but the crowd's pools — they hold real money
    /// (TaiXiuClassicCrowdStore.ReadIdentitiesAsync leaves them out alike) — and test accounts, in id order. Names only: a guest's money
    /// at the table is the table's own.
    /// </summary>
    public async Task<IReadOnlyList<BauCuaCrowdName>> ReadCrowdIdentitiesAsync(CancellationToken cancellationToken)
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
        var names = new List<BauCuaCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new BauCuaCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }

    /// <summary>
    /// The version's jackpot pool for the generation-B lobby's row (its 10000; docs/cong/go88/HOP-DONG-BAU-CUA.md §9.1), as its table has
    /// told it: the pool, unless a round neither paid nor refunded popped it — 🔴 the pop is decided at the round's close, the pool back at
    /// its seed, and the table tells it with the 1407 alone — then what that round popped. Only while the game is open, its switch read in
    /// the same statement. Null when the game is closed or has no pool.
    /// </summary>
    public async Task<long?> ReadLobbyPoolAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT coalesce((SELECT p.amount
                               FROM game.jackpot_pop AS p
                               JOIN game.baucua_round AS r ON r.id = p.round_id AND r.game_id = p.game_id
                              WHERE p.game_id = j.game_id AND p.status = {(short)JackpotPopStatus.Popped}
                                AND r.status NOT IN ({(short)BauCuaRoundStatus.Settled}, {(short)BauCuaRoundStatus.Voided})
                              ORDER BY p.id DESC
                              LIMIT 1),
                            j.amount)
              FROM game.jackpot_pool AS j
             WHERE j.game_id = $1 AND {GameSwitchStore.IsOpen("j.game_id")}
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        var amount = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return amount is null or DBNull ? null : (long)amount;
    }

    /// <summary>The position's player (<c>p.player_id</c>) is neither a test account nor of the crowd (kind 3, P7c).</summary>
    private const string NotTestNorCrowd =
        """
        NOT EXISTS (SELECT FROM identity.player AS t
                     WHERE t.id = p.player_id AND (t.is_test_account OR t.kind = 3 OR t.status = 3))
        """;

    /// <summary>die1, die2, die3 from <paramref name="first"/> on.</summary>
    private static Dice ReadDice(NpgsqlDataReader reader, int first) =>
        new((Animal)reader.GetInt16(first), (Animal)reader.GetInt16(first + 1), (Animal)reader.GetInt16(first + 2));

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value.ToUniversalTime() };
}

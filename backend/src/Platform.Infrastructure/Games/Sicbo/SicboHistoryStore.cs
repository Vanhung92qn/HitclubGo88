using Games.Sicbo;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Sicbo;

/// <summary>
/// A round whose result phase has started, as the results history shows it, with the most recent bonus at or before it:
/// <see cref="LastBonus"/> null when none was found, and <see cref="LastBonusCount"/> the rounds from that bonus's round to
/// this one by game number, the bonus's own round counted as 1 (0 without a bonus) — the live game's
/// <c>prevBonusResults</c> / <c>lastBonusCount</c> (docs/HOP-DONG-SICBO.md §2). <see cref="Md5"/> is the MD5 shown before the
/// bets (the row's column): in a round its close steered (V300) it opens with the dice drawn at the open, not with
/// <see cref="Draw"/> (the owner's Q4 of 2026-11-06: one MD5 a round).
/// </summary>
public sealed record SicboResultRecord(long Gn, DateTimeOffset OpensAt, RoundDraw Draw, string Md5, RoundBonus? LastBonus, long LastBonusCount);

/// <summary>What a player staked on one gate of a round, and what the settlement gave back for it.</summary>
public sealed record SicboGateResult(int GateId, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <summary>
/// One settled round of a player: the round's result, the MD5 shown before its bets (as <see cref="SicboResultRecord.Md5"/>),
/// the player's totals and each gate it bet on (ascending).
/// </summary>
public sealed record SicboPlayerRound(long Gn, DateTimeOffset OpensAt, RoundDraw Draw, string Md5, long Stake, long Returned, IReadOnlyList<SicboGateResult> Gates)
{
    public long Net => Returned - Stake;

    /// <summary>
    /// The round's own id, to read what only that round's own table holds — Sicbo Super's raised gates
    /// (<c>game.sicbo_round_rich_gate</c>), which its history popup shows beside each gate. 0 only where a caller builds a
    /// page itself (a test).
    /// </summary>
    public long RoundId { get; init; }
}

/// <summary>A page of a player's history, and how many rounds the whole history holds (at most <see cref="SicboHistoryStore.MaxPlayerRounds"/>).</summary>
public sealed record SicboPlayerHistoryPage(int Total, IReadOnlyList<SicboPlayerRound> Rounds);

/// <summary>A player of the day's top winners: its net winnings over the window, always above 0.</summary>
/// <param name="AvatarId">The avatar it chose; null for none, as a virtual racer's always is.</param>
public sealed record SicboWinner(long PlayerId, string DisplayName, long Net, short? AvatarId = null);

/// <summary>
/// The reads behind Sicbo's history popups (docs/THIET-KE-SICBO.md §4.7): the last results, a player's settled rounds and the
/// day's top winners. Read-only, as the runtime role, each one statement bounded by <see cref="ReadStatement"/>.
/// </summary>
/// <remarks>
/// <para>
/// 🔴 A round's key — and its dice and bonus — leave the database here only once its result phase has started
/// (<c>reveals_at &lt;= clock_timestamp()</c>, the database's clock as the round's schedule is): before it, the client's MD5
/// would be opened before the bets close. Voided rounds are never shown: they have no result.
/// </para>
/// <para>
/// Every read rests on what V014 and <see cref="SicboRoundStore.OpenAsync"/> hold together: one live round per game, and the
/// next opens only once the last is no longer live (and, when settled, has ended) — so game numbers, the instants rounds
/// open at and the instants settled rounds were settled at all rise together.
/// </para>
/// </remarks>
/// <param name="gameId">The version whose rounds are read (<see cref="SicboVariants"/>): every statement names it.</param>
public sealed class SicboHistoryStore(NpgsqlDataSource dataSource, short gameId)
{
    /// <summary>The time one read may take: what a game host gives one query (DatabaseWork.DatabaseBudget, 5 s).</summary>
    public static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How far back, in rounds before the oldest result listed, the last bonus is looked for: at the approved chance of 3 %
    /// (BonusOdds.Approved) 1,000 rounds without one happen with a probability of 0.97^1000 ≈ 6·10⁻¹⁴ — some 16 hours of
    /// rounds. It keeps the read bounded where no bonus exists at all; past it a result is shown without one.
    /// </summary>
    public const int BonusLookBack = 1_000;

    /// <summary>The rounds a player's history goes back to, newest first: as many as Tài Xỉu's bet history shows (TaiXiuClassicBetHistoryCommand.MaxItems).</summary>
    public const int MaxPlayerRounds = 500;

    /// <summary>
    /// The newest <paramref name="count"/> rounds whose result phase has started — closed or settled, never voided — newest
    /// first, each with the most recent bonus at or before it (<see cref="SicboResultRecord"/>).
    /// </summary>
    public async Task<IReadOnlyList<SicboResultRecord>> ReadLastResultsAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // `listed` walks the (game_id, gn) index down from the newest round: the live round and a voided one are skipped,
        // the rest are taken until `count`. `earlier` is the one bonus before the oldest listed, within BonusLookBack rounds
        // of it: an index range of that many rounds at the most.
        await using var command = dataSource.CreateCommand(
            $"""
            WITH listed AS (
                SELECT r.gn, r.opens_at, r.die1, r.die2, r.die3, r.bonus_gate, r.bonus_multiplier, r.result_key, r.md5, r.key_r
                  FROM game.sicbo_round AS r
                 WHERE r.game_id = $1 AND r.status IN ({Played}) AND r.reveals_at <= clock_timestamp()
                 ORDER BY r.gn DESC
                 LIMIT $2),
            earlier AS (
                SELECT p.gn, p.bonus_gate, p.bonus_multiplier
                  FROM game.sicbo_round AS p
                 WHERE p.game_id = $1 AND p.status IN ({Played}) AND p.bonus_gate IS NOT NULL
                   AND p.gn < (SELECT min(m.gn) FROM listed AS m)
                   AND p.gn >= (SELECT min(m.gn) FROM listed AS m) - $3
                 ORDER BY p.gn DESC
                 LIMIT 1)
            SELECT l.gn, l.opens_at, l.die1, l.die2, l.die3, l.bonus_gate, l.bonus_multiplier, l.result_key,
                   e.gn, e.bonus_gate, e.bonus_multiplier, l.md5, l.key_r
              FROM listed AS l
              LEFT JOIN earlier AS e ON true
             ORDER BY l.gn DESC
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(count));
        command.Parameters.Add(Integer(BonusLookBack));

        var rounds = new List<(long Gn, DateTimeOffset OpensAt, RoundDraw Draw, string Md5)>(count);
        (long Gn, RoundBonus Bonus)? earlier = null;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds.Add((reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), ReadDraw(reader, 2, 12), reader.GetString(11)));
                if (!reader.IsDBNull(8))
                {
                    earlier = (reader.GetInt64(8), new RoundBonus(reader.GetInt16(9), reader.GetInt16(10)));
                }
            }
        }

        return WithLastBonus(rounds, earlier);
    }

    /// <summary>
    /// The page of a player's settled rounds that skips the newest <paramref name="skip"/> and holds at most
    /// <paramref name="take"/>, newest first, among its newest <see cref="MaxPlayerRounds"/>; with how many those are. What
    /// each gate returned is computed again from the round's bets and result with the game's own rules
    /// (<see cref="RoundRules.Settle"/>), and must add up to what the settlement wrote for the player — or the read fails.
    /// </summary>
    public async Task<SicboPlayerHistoryPage> ReadPlayerHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        // `mine` walks ix_sicbo_round_player_player (player, round DESC); the page's bets come by the request key's index
        // (round, player, …). One row per bet of the page, and one row with only the count when the page is empty.
        await using var command = dataSource.CreateCommand(
            $"""
            WITH mine AS (
                SELECT p.round_id, p.stake, p.returned
                  FROM game.sicbo_round_player AS p
                  JOIN game.sicbo_round AS r ON r.id = p.round_id
                 WHERE p.player_id = $1 AND r.game_id = $2 AND r.status = {(short)SicboRoundStatus.Settled}
                   AND r.reveals_at <= clock_timestamp()
                 ORDER BY p.round_id DESC
                 LIMIT $3),
            page AS (
                SELECT m.round_id, m.stake, m.returned
                  FROM mine AS m
                 ORDER BY m.round_id DESC
                OFFSET $4
                 LIMIT $5)
            SELECT (SELECT count(*) FROM mine)::integer,
                   r.id, r.gn, r.opens_at, r.die1, r.die2, r.die3, r.bonus_gate, r.bonus_multiplier, r.result_key,
                   pg.stake, pg.returned, b.id, b.gate, b.amount, r.md5, r.key_r
              FROM (SELECT 1) AS one
              LEFT JOIN page AS pg ON true
              LEFT JOIN game.sicbo_round AS r ON r.id = pg.round_id
              LEFT JOIN game.sicbo_bet AS b ON b.round_id = pg.round_id AND b.player_id = $1
             ORDER BY r.id DESC, b.id
            """,
            ReadStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(MaxPlayerRounds));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(take));

        var total = 0;
        var pageRounds = new List<(long Id, long Gn, DateTimeOffset OpensAt, RoundDraw Draw, string Md5, long Stake, long Returned, List<PlacedBet> Bets)>();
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
                        ReadDraw(reader, 4, 16),
                        reader.GetString(15),
                        reader.GetInt64(10),
                        reader.IsDBNull(11) ? throw new InvalidOperationException($"Sicbo round {roundId} is settled without the result of player {playerId}.") : reader.GetInt64(11),
                        []));
                }

                if (reader.IsDBNull(12))
                {
                    throw new InvalidOperationException($"Player {playerId} has a position in Sicbo round {roundId} without a bet.");
                }

                pageRounds[^1].Bets.Add(new PlacedBet(reader.GetInt64(12), playerId, reader.GetInt16(13), reader.GetInt64(14)));
            }
        }

        var rounds = new List<SicboPlayerRound>(pageRounds.Count);
        foreach (var round in pageRounds)
        {
            var outcome = RoundRules.Settle(round.Bets, round.Draw.Dice, round.Draw.Bonus);
            if (outcome.TotalStake != round.Stake || outcome.TotalReturned != round.Returned)
            {
                throw new InvalidOperationException(
                    $"Sicbo round {round.Id}: player {playerId}'s bets add up to {outcome.TotalStake} staked and {outcome.TotalReturned} returned, "
                    + $"the settlement wrote {round.Stake} and {round.Returned}.");
            }

            var gates = outcome.Bets
                .GroupBy(bet => bet.GateId)
                .OrderBy(gate => gate.Key)
                .Select(gate => new SicboGateResult(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Returned)))
                .ToList();
            rounds.Add(new SicboPlayerRound(round.Gn, round.OpensAt, round.Draw, round.Md5, round.Stake, round.Returned, gates)
            {
                RoundId = round.Id,
            });
        }

        return new SicboPlayerHistoryPage(total, rounds);
    }

    /// <summary>
    /// The players whose net winnings — what the round returned less what they staked — over the rounds settled in
    /// [<paramref name="settledFrom"/>, <paramref name="settledUntil"/>) are above 0, best first (ties by player id), at most
    /// <paramref name="count"/>; test accounts and the crowd (kind 3, P7c) left out, as in Tài Xỉu's ranking (TaiXiuRankingStore).
    /// </summary>
    public async Task<IReadOnlyList<SicboWinner>> ReadTopWinnersAsync(
        DateTimeOffset settledFrom, DateTimeOffset settledUntil, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // No index on settled_at: the rounds of the window are found by game number. A round settled at or after the start
        // opened at or after the newest round that opened before it (`b`): every older one was settled before that one
        // opened. `b` walks the (game_id, gn) index down from the newest round and stops at the first that opened before
        // the start — the window's rounds and one more — and the rounds from it on are an index range.
        await using var command = dataSource.CreateCommand(
            """
            SELECT w.player_id, pl.display_name, w.net, pl.avatar_id
              FROM (SELECT p.player_id, sum(p.returned - p.stake)::bigint AS net
                      FROM game.sicbo_round AS r
                      JOIN game.sicbo_round_player AS p ON p.round_id = r.id
                     WHERE r.game_id = $1
                       AND r.gn >= coalesce((SELECT b.gn
                                               FROM game.sicbo_round AS b
                                              WHERE b.game_id = $1 AND b.opens_at < $2
                                              ORDER BY b.gn DESC
                                              LIMIT 1), 0)
                       AND r.status = 3 AND r.settled_at >= $2 AND r.settled_at < $3
                       AND NOT EXISTS (SELECT FROM identity.player AS t
                                        WHERE t.id = p.player_id AND (t.is_test_account OR t.kind = 3 OR t.status = 3))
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

        var winners = new List<SicboWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new SicboWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), reader.IsDBNull(3) ? null : reader.GetInt16(3)));
        }

        return winners;
    }

    /// <summary>
    /// The crowd's names (kind 3, P7c), by id: names the virtual table's top winners are drawn from — they hold no wallet and
    /// are never seated at the Sicbo table (SicboVirtualTop). Test accounts left out, and every game's pool: Tài Xỉu's two pools
    /// are players of kind 3 with names like people's, never shown as one (docs/THIET-KE-BOT-CHUNG.md §2.1; as
    /// TaiXiuClassicCrowdStore.ReadIdentitiesAsync reads the crowd).
    /// </summary>
    public Task<IReadOnlyList<SicboCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken) =>
        ReadCrowdNamesAsync(dataSource, cancellationToken);

    /// <summary>
    /// The crowd's names (<see cref="ReadCrowdNamesAsync(CancellationToken)"/>) without a version's store: the pool is the
    /// platform's, one for every game, so the read names no game id (the Live table reads it this way).
    /// </summary>
    public static async Task<IReadOnlyList<SicboCrowdName>> ReadCrowdNamesAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        await using var command = dataSource.CreateCommand(CrowdNamesSql, ReadStatement);
        return await ReadCrowdNamesAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The crowd's names as both Sicbo stores read them (<see cref="ReadCrowdNamesAsync(CancellationToken)"/>): one query, one place.</summary>
    internal const string CrowdNamesSql =
        """
        SELECT p.id, p.display_name, p.created_at
          FROM identity.player AS p
         WHERE p.kind = 3
           AND NOT p.is_test_account
           AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
         ORDER BY p.id
        """;

    /// <summary>Runs <paramref name="command"/> (<see cref="CrowdNamesSql"/>) and reads the names it answers.</summary>
    internal static async Task<IReadOnlyList<SicboCrowdName>> ReadCrowdNamesAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var crowd = new List<SicboCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            crowd.Add(new SicboCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return crowd;
    }

    /// <summary>
    /// Gives each round, newest first, the most recent bonus at or before it: walking up from the oldest, starting from
    /// <paramref name="earlier"/> (the last bonus before the oldest), a round with a bonus becomes the last bonus itself.
    /// </summary>
    private static SicboResultRecord[] WithLastBonus(
        List<(long Gn, DateTimeOffset OpensAt, RoundDraw Draw, string Md5)> newestFirst, (long Gn, RoundBonus Bonus)? earlier)
    {
        var results = new SicboResultRecord[newestFirst.Count];
        var last = earlier;
        for (var i = newestFirst.Count - 1; i >= 0; i--)
        {
            var round = newestFirst[i];
            if (round.Draw.Bonus is { } bonus)
            {
                last = (round.Gn, bonus);
            }

            results[i] = new SicboResultRecord(
                round.Gn,
                round.OpensAt,
                round.Draw,
                round.Md5,
                last?.Bonus,
                last is { } found ? round.Gn - found.Gn + 1 : 0);
        }

        return results;
    }

    /// <summary>Closed (its result phase may have started) or settled: a round played to its result.</summary>
    private const string Played = "2, 3";

    /// <summary>die1, die2, die3, bonus_gate, bonus_multiplier, result_key from <paramref name="first"/> on; key_r at <paramref name="keyR"/> (appended, so no ordinal shifts).</summary>
    private static RoundDraw ReadDraw(NpgsqlDataReader reader, int first, int keyR)
    {
        var dice = new Dice(reader.GetInt16(first), reader.GetInt16(first + 1), reader.GetInt16(first + 2));
        RoundBonus? bonus = reader.IsDBNull(first + 3) ? null : new RoundBonus(reader.GetInt16(first + 3), reader.GetInt16(first + 4));
        return new RoundDraw(dice, bonus, reader.GetString(keyR), reader.GetString(first + 5));
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value.ToUniversalTime() };
}

using Games.Aviator;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Aviator;

/// <summary>
/// The reads behind Aviator's rate history, bet history and ranking. Read-only, as the runtime role, each one statement bounded by
/// <see cref="ReadStatement"/>. 🔴 A crash point leaves the database here only from a settled round: a voided one never flew to
/// its end, and a live one's would be a sure bet (CLAUDE.md rule 17).
/// </summary>
/// <param name="gameId">The game whose rounds are read.</param>
public sealed class AviatorHistoryStore(NpgsqlDataSource dataSource, short gameId)
{
    // The game's version: how its pops recorded their crash (AviatorPopResults). A gid no version has throws here.
    private readonly AviatorVersion _version = AviatorVersions.Of(gameId);

    /// <summary>The time one read may take: what a game host gives one query (DatabaseWork.DatabaseBudget, 5 s).</summary>
    public static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    /// <summary>The most rates the client keeps (AviatorDataManager.ts:242).</summary>
    public const int MostResults = 100;

    /// <summary>
    /// What a round that popped the jackpot adds to its rate in the strip: the client draws a rate above ×100 on the jackpot's ground and
    /// shows it less 100 (AviatorSessionRateItemView.ts:82; its own round's end adds the same, AviatorDataManager.ts:259).
    /// </summary>
    public const int JackpotMark = 10_000;

    /// <summary>The shares a pop's line in the history carries, the largest first: the detail scrolls.</summary>
    public const int WinnersShown = 25;

    /// <summary>The crowd's names: kind 3, never a test account, never one of Tài Xỉu's two pools (docs/THIET-KE-BOT-CHUNG.md §2.1).</summary>
    public async Task<IReadOnlyList<AviatorCrowdName>> ReadCrowdIdentitiesAsync(CancellationToken cancellationToken)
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
        var names = new List<AviatorCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new AviatorCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }

    /// <summary>
    /// The last settled rounds' crash points in whole hundredths, oldest first (<c>gr</c>); a round that popped the jackpot carries
    /// <see cref="JackpotMark"/> on top, as the client marks it.
    /// </summary>
    public Task<IReadOnlyList<int>> ReadResultsAsync(int count, CancellationToken cancellationToken) =>
        ReadCrashesAsync(count, JackpotMark, cancellationToken);

    /// <summary>
    /// The last settled rounds' crash points in whole hundredths, oldest first, as they are: a round that popped carries no mark (Classic's
    /// <c>htr</c>, docs/cong/go88/HOP-DONG-AVIATOR.md §5.1 — its client shows the rate it is given).
    /// </summary>
    public Task<IReadOnlyList<int>> ReadCrashRatesAsync(int count, CancellationToken cancellationToken) =>
        ReadCrashesAsync(count, 0, cancellationToken);

    private async Task<IReadOnlyList<int>> ReadCrashesAsync(int count, int popMark, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT last.crash_rate + CASE WHEN last.jackpot THEN {popMark} ELSE 0 END
              FROM (SELECT r.gn, r.crash_rate, r.jackpot
                      FROM game.aviator_round AS r
                     WHERE r.game_id = $1 AND r.status = {(short)AviatorRoundStatus.Settled}
                     ORDER BY r.gn DESC
                     LIMIT $2) AS last
             ORDER BY last.gn
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(count));
        var results = new List<int>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(reader.GetInt32(0));
        }

        return results;
    }

    // The pool of game.jackpot_pool AS j as the game has told it (ReadShownPoolAsync): what a round still in the air popped, else the pool.
    private static readonly string ShownAmount = $"""
        coalesce((SELECT p.amount
                    FROM game.jackpot_pop AS p
                    JOIN game.aviator_round AS r ON r.id = p.round_id AND r.game_id = p.game_id
                   WHERE p.game_id = j.game_id AND p.status = 2
                     AND r.status NOT IN ({(short)AviatorRoundStatus.Settled}, {(short)AviatorRoundStatus.Voided})
                   ORDER BY p.id DESC
                   LIMIT 1),
                 j.amount)
        """;

    /// <summary>
    /// The pool as the game has told it, for the lobby's list (docs/THIET-KE-AVIATOR.md §17.4): the pool, unless a round still in the air
    /// popped it — 🔴 its pop was decided at its take-off and the pool is back at its seed, which would say the round pops before its
    /// feathers do — then what that round popped: the pool as its take-off would have left it had it not popped. One statement, one
    /// snapshot. Null when the game has no pool.
    /// </summary>
    public async Task<long?> ReadShownPoolAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {ShownAmount}
              FROM game.jackpot_pool AS j
             WHERE j.game_id = $1
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        var amount = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return amount is null or DBNull ? null : (long)amount;
    }

    /// <summary>
    /// The pool of the generation-B lobby's row (its 10000, docs/cong/go88/HOP-DONG-AVIATOR.md §8), as <see cref="ReadShownPoolAsync"/> reads
    /// it — 🔴 only while the game is open, its switch read in the same statement (as Tài Xỉu's row): a game closed shows no row, and no
    /// switch closed between two reads shows one. Null when the game is closed or has no pool.
    /// </summary>
    public async Task<long?> ReadLobbyPoolAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {ShownAmount}
              FROM game.jackpot_pool AS j
             WHERE j.game_id = $1 AND {GameSwitchStore.IsOpen("j.game_id")}
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        var amount = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return amount is null or DBNull ? null : (long)amount;
    }

    /// <summary>
    /// A page of the game's pops, newest first, each with its <see cref="WinnersShown"/> largest shares, and how many pops there are.
    /// 🔴 Only the pops of rounds that have ended — settled, refunded, or compacted away long after: a round's pop is decided, and
    /// written with its crash, at its take-off, and a pop of the round in the air would tell who is going to win, and where the bird dies.
    /// </summary>
    public async Task<(IReadOnlyList<AviatorJackpotPopLine> Pops, long Count)> ReadJackpotPopsAsync(int skip, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        var ended = $"""
            SELECT p.id, p.gn, p.amount, p.results, coalesce(p.decided_at, p.asked_at) AS at
              FROM game.jackpot_pop AS p
             WHERE p.game_id = $1 AND p.status = 2
               AND NOT EXISTS (SELECT 1 FROM game.aviator_round AS r
                                WHERE r.id = p.round_id AND r.game_id = p.game_id
                                  AND r.status NOT IN ({(short)AviatorRoundStatus.Settled}, {(short)AviatorRoundStatus.Voided}))
            """;
        var pops = new List<(long Id, long Gn, long Amount, int CrashRate, DateTimeOffset At)>(limit);
        long count = 0;
        await using (var command = dataSource.CreateCommand(
            $"""
            WITH ended AS ({ended})
            SELECT (SELECT count(*) FROM ended), page.id, page.gn, page.amount, page.results, page.at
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
                    pops.Add((reader.GetInt64(1), reader.GetInt64(2), reader.IsDBNull(3) ? 0 : reader.GetInt64(3),
                        // The crash as its version recorded it (AviatorPopResults): Classic's in two parts.
                        AviatorPopResults.CrashOf(_version, reader.IsDBNull(4) ? null : [.. reader.GetFieldValue<short[]>(4).Select(result => (int)result)]),
                        reader.GetFieldValue<DateTimeOffset>(5)));
                }
            }
        }

        if (pops.Count == 0)
        {
            return ([], count);
        }

        var winners = pops.ToDictionary(pop => pop.Id, _ => new List<AviatorJackpotWinnerLine>());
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
                winners[reader.GetInt64(0)].Add(new AviatorJackpotWinnerLine(reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3)));
            }
        }

        return ([.. pops.Select(pop => new AviatorJackpotPopLine(pop.At, pop.Gn, pop.Amount, pop.CrashRate, winners[pop.Id]))], count);
    }

    /// <summary>
    /// A page of a player's ended bets, newest first, with how many there are. A bet of a live round has no line yet: its round's crash
    /// point must not leave, and its fate is not known.
    /// </summary>
    public async Task<AviatorPlayerHistoryPage> ReadPlayerBetsAsync(long playerId, int skip, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        var ended = $"r.game_id = $1 AND b.player_id = $2 AND r.status IN ({(short)AviatorRoundStatus.Settled}, {(short)AviatorRoundStatus.Voided})";
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT (SELECT count(*) FROM game.aviator_bet AS b JOIN game.aviator_round AS r ON r.id = b.round_id WHERE {ended}),
                   page.gn, page.crash, page.status, page.stake, page.cash_rate, page.won
              FROM (SELECT 1) AS one
              LEFT JOIN LATERAL (
                   SELECT r.gn, CASE WHEN r.status = {(short)AviatorRoundStatus.Settled} THEN r.crash_rate END AS crash, b.status, b.stake, b.cash_rate, b.won
                     FROM game.aviator_bet AS b
                     JOIN game.aviator_round AS r ON r.id = b.round_id
                    WHERE {ended}
                    ORDER BY b.id DESC
                   OFFSET $3 LIMIT $4) AS page ON true
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(limit));
        long total = 0;
        var bets = new List<AviatorPlayerBet>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            total = reader.GetInt64(0);
            if (!reader.IsDBNull(1))
            {
                bets.Add(new AviatorPlayerBet(
                    reader.GetInt64(1),
                    reader.IsDBNull(2) ? null : reader.GetInt32(2),
                    (AviatorBetStatus)reader.GetInt16(3),
                    reader.GetInt64(4),
                    reader.IsDBNull(5) ? null : reader.GetInt32(5),
                    reader.IsDBNull(6) ? null : reader.GetInt64(6)));
            }
        }

        return new AviatorPlayerHistoryPage(total, bets);
    }

    /// <summary>
    /// A page of a player's bets of rounds that ended — settled or refunded —, newest first, with how many there are, for the
    /// generation-B bet history (<see cref="AviatorBetLine"/>): each with the player's share of its round's pop, if one was decided — a
    /// decided pop is paid whichever way its round ends —, and all of the player's bets in that round, those off the page too. 🔴 A bet
    /// of a live round has no line: its round's crash and its pop must not leave before the bird has died.
    /// </summary>
    public async Task<AviatorBetLinePage> ReadBetLinesAsync(long playerId, int skip, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH ended AS (
                SELECT b.id, b.round_id, r.gn, b.placed_at, b.eid, b.stake, b.status, b.cash_rate, b.won
                  FROM game.aviator_bet AS b
                  JOIN game.aviator_round AS r ON r.id = b.round_id
                 WHERE r.game_id = $1 AND b.player_id = $2
                   AND r.status IN ({(short)AviatorRoundStatus.Settled}, {(short)AviatorRoundStatus.Voided}))
            SELECT (SELECT count(*) FROM ended),
                   page.gn, page.placed_at, page.eid, page.stake, page.status, page.cash_rate, page.won,
                   coalesce((SELECT sum(s.won)
                               FROM game.jackpot_pop AS p
                               JOIN game.jackpot_share AS s ON s.pop_id = p.id
                              WHERE p.game_id = $1 AND p.round_id = page.round_id AND p.status = 2
                                AND s.player_id = $2 AND s.wallet), 0)::bigint,
                   ARRAY(SELECT o.eid FROM game.aviator_bet AS o WHERE o.round_id = page.round_id AND o.player_id = $2 ORDER BY o.eid),
                   ARRAY(SELECT o.stake FROM game.aviator_bet AS o WHERE o.round_id = page.round_id AND o.player_id = $2 ORDER BY o.eid)
              FROM (SELECT 1) AS one
              LEFT JOIN LATERAL (SELECT * FROM ended ORDER BY ended.id DESC OFFSET $3 LIMIT $4) AS page ON true
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(limit));
        long total = 0;
        var bets = new List<AviatorBetLine>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            total = reader.GetInt64(0);
            if (reader.IsDBNull(1))
            {
                continue;
            }

            var eids = reader.GetFieldValue<short[]>(9);
            var stakes = reader.GetFieldValue<long[]>(10);
            bets.Add(new AviatorBetLine(
                reader.GetInt64(1),
                reader.GetFieldValue<DateTimeOffset>(2),
                reader.GetInt16(3),
                reader.GetInt64(4),
                (AviatorBetStatus)reader.GetInt16(5),
                reader.IsDBNull(6) ? null : reader.GetInt32(6),
                reader.IsDBNull(7) ? null : reader.GetInt64(7),
                reader.GetInt64(8),
                [.. eids.Zip(stakes, (eid, stake) => new AviatorPanelStake(eid, stake))]));
        }

        return new AviatorBetLinePage(total, bets);
    }

    /// <summary>The cash-out of the player's newest bet on the panel, when that bet was won: what a brag tells, from what it stored.</summary>
    public async Task<(int Rate, long Won)?> ReadNewestWinAsync(long playerId, int panel, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT b.status, b.cash_rate, b.won
              FROM game.aviator_bet AS b
              JOIN game.aviator_round AS r ON r.id = b.round_id
             WHERE r.game_id = $1 AND b.player_id = $2 AND b.eid = $3
             ORDER BY b.id DESC
             LIMIT 1
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)panel });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) && reader.GetInt16(0) == (short)AviatorBetStatus.CashedOut
            ? (reader.GetInt32(1), reader.GetInt64(2))
            : null;
    }

    /// <summary>
    /// The players whose net winnings over the rounds ended in the window are above 0, best first (ties by player id), at most
    /// <paramref name="count"/>; test accounts and the crowd (kind 3) left out, as in the other games'.
    /// </summary>
    public async Task<IReadOnlyList<AviatorWinner>> ReadTopWinnersAsync(DateTimeOffset from, DateTimeOffset until, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT w.player_id, pl.display_name, w.net
              FROM (SELECT b.player_id,
                           sum(CASE b.status WHEN {(short)AviatorBetStatus.CashedOut} THEN b.won - b.stake
                                             WHEN {(short)AviatorBetStatus.Lost} THEN -b.stake ELSE 0 END)::bigint AS net
                      FROM game.aviator_round AS r
                      JOIN game.aviator_bet AS b ON b.round_id = r.id
                     WHERE r.game_id = $1
                       AND r.gn >= coalesce((SELECT o.gn FROM game.aviator_round AS o
                                              WHERE o.game_id = $1 AND o.opens_at < $2 ORDER BY o.gn DESC LIMIT 1), 0)
                       AND r.status IN ({(short)AviatorRoundStatus.Settled}, {(short)AviatorRoundStatus.Voided})
                       AND coalesce(r.settled_at, r.voided_at) >= $2 AND coalesce(r.settled_at, r.voided_at) < $3
                       AND NOT EXISTS (SELECT FROM identity.player AS t WHERE t.id = b.player_id AND (t.is_test_account OR t.kind = 3 OR t.status = 3))
                     GROUP BY b.player_id) AS w
              JOIN identity.player AS pl ON pl.id = w.player_id
             WHERE w.net > 0
             ORDER BY w.net DESC, w.player_id
             LIMIT $4
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = from.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = until.ToUniversalTime() });
        command.Parameters.Add(Integer(count));
        var winners = new List<AviatorWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new AviatorWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };
}

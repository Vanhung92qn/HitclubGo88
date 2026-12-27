using Games.RussianRoulette;
using Npgsql;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.RussianRoulette;

/// <summary>The narrator's and the lobby's reads of Russian Roulette's rounds: nothing here locks or writes, and nothing here reads a round's draw.</summary>
public sealed partial class RussianRouletteRoundStore
{
    public async Task<RussianRouletteRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT latest.*, clock.at
              FROM (SELECT clock_timestamp() AS at) AS clock
              LEFT JOIN LATERAL ({SelectRound} WHERE r.game_id = $1 ORDER BY r.counter DESC LIMIT 1) AS latest ON true
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The clock's row did not come back: the latest round of Russian Roulette cannot be read.");
        }

        return new RussianRouletteRoundSeen(reader.IsDBNull(0) ? null : ReadRound(reader), reader.GetFieldValue<DateTimeOffset>(RoundColumnCount));
    }

    public async Task<IReadOnlyList<RussianRoulettePaidRound>> ReadPaidRoundsAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // Walks the (game_id, counter) key down from the newest round, the settled ones taken until `count`.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.id, r.counter, r.starter, r.winner, r.chamber
              FROM game.russianroulette_round AS r
             WHERE r.game_id = $1 AND r.status = {(short)RussianRouletteRoundStatus.Settled}
             ORDER BY r.counter DESC
             LIMIT $2
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Integer(count));
        var rounds = new List<RussianRoulettePaidRound>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rounds.Add(new RussianRoulettePaidRound(
                reader.GetInt64(0),
                reader.GetInt64(1),
                Outcome.OfWire([reader.GetInt16(2), reader.GetInt16(3), reader.GetInt16(4)])));
        }

        return rounds;
    }

    public async Task<IReadOnlyList<RussianRouletteJackpotLine>> ReadJackpotHistoryAsync(int limit, int winnersEach, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(winnersEach, 1);
        var pops = new List<(long PopId, long RoundId, long Counter, DateTimeOffset At, long Amount, Outcome Outcome, JackpotReels Reels)>(limit);
        await using (var command = dataSource.CreateCommand(
            $"""
            SELECT p.id, p.round_id, r.counter, p.decided_at, p.amount, r.starter, r.winner, r.chamber, r.reels
              FROM game.jackpot_pop AS p
              JOIN game.russianroulette_round AS r ON r.id = p.round_id AND r.game_id = p.game_id
             WHERE p.game_id = $1 AND p.status = {(short)JackpotPopStatus.Popped} AND r.status = {(short)RussianRouletteRoundStatus.Settled}
             ORDER BY p.id DESC
             LIMIT $2
            """,
            QuickStatement))
        {
            command.Parameters.Add(Smallint(GameId));
            command.Parameters.Add(Integer(limit));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                pops.Add((
                    reader.GetInt64(0),
                    reader.GetInt64(1),
                    reader.GetInt64(2),
                    reader.GetFieldValue<DateTimeOffset>(3),
                    reader.GetInt64(4),
                    Outcome.OfWire([reader.GetInt16(5), reader.GetInt16(6), reader.GetInt16(7)]),
                    JackpotReels.Of([.. reader.GetFieldValue<short[]>(8).Select(symbol => (int)symbol)])));
            }
        }

        if (pops.Count == 0)
        {
            return [];
        }

        var winners = pops.ToDictionary(pop => pop.PopId, _ => new List<JackpotShare>());
        await using (var command = dataSource.CreateCommand(
            """
            SELECT ranked.pop_id, ranked.player_id, ranked.display_name, ranked.stake, ranked.won, ranked.wallet
              FROM (SELECT s.*, row_number() OVER (PARTITION BY s.pop_id ORDER BY s.won DESC, s.player_id) AS place
                      FROM game.jackpot_share AS s
                     WHERE s.pop_id = ANY ($1)) AS ranked
             WHERE ranked.place <= $2
             ORDER BY ranked.pop_id, ranked.place
            """,
            QuickStatement))
        {
            command.Parameters.Add(Bigints(pops.Select(pop => pop.PopId)));
            command.Parameters.Add(Integer(winnersEach));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                winners[reader.GetInt64(0)].Add(
                    new JackpotShare(reader.GetInt64(1), reader.GetString(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetBoolean(5)));
            }
        }

        return [.. pops.Select(pop => new RussianRouletteJackpotLine(
            pop.PopId, pop.RoundId, pop.Counter, pop.At, pop.Amount, pop.Outcome, pop.Reels, winners[pop.PopId]))];
    }

    public Task<long?> ReadLobbyPoolAsync(CancellationToken cancellationToken) =>
        ReadPoolAsTellingAsync(GameSwitchStore.IsOpen("j.game_id"), cancellationToken);

    public Task<long?> ReadShownPoolAsync(CancellationToken cancellationToken) => ReadPoolAsTellingAsync("true", cancellationToken);

    /// <summary>The pool, or what a round neither paid nor refunded popped (the lobby's and the table's), where <paramref name="filter"/> holds of it.</summary>
    private async Task<long?> ReadPoolAsTellingAsync(string filter, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT coalesce((SELECT p.amount
                               FROM game.jackpot_pop AS p
                               JOIN game.russianroulette_round AS r ON r.id = p.round_id AND r.game_id = p.game_id
                              WHERE p.game_id = j.game_id AND p.status = {(short)JackpotPopStatus.Popped}
                                AND r.status NOT IN ({(short)RussianRouletteRoundStatus.Settled}, {(short)RussianRouletteRoundStatus.Voided})
                              ORDER BY p.id DESC
                              LIMIT 1),
                            j.amount)
              FROM game.jackpot_pool AS j
             WHERE j.game_id = $1 AND {filter}
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        var amount = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return amount is null or DBNull ? null : (long)amount;
    }
}

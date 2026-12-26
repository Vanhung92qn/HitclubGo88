using Games.BauCua;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.BauCua.Bonus;

/// <summary>
/// One round of a player of Bầu Cua Bonus as its bet history shows it (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §10): played to its
/// settlement — its dice, its cells, what each gate the player bet on gave back, stake included — or refunded whole (no dice, no cells:
/// a refunded round was never revealed, and its cells were never drawn).
/// </summary>
/// <param name="FirstBetAt">When the player first bet in the round (what the history shows, not the round's opening).</param>
/// <param name="Dice">The round's three animals; null for a refunded round.</param>
/// <param name="Gates">Each gate the player bet on, ascending: its stake and what it gave back (its stake again, refunded).</param>
public sealed record BauCuaBonusPlayerRound(
    long Gn, DateTimeOffset FirstBetAt, Dice? Dice, IReadOnlyList<BonusCell> Cells, long Stake, long Returned, IReadOnlyList<BauCuaGateResult> Gates)
{
    public bool Refunded => Dice is null;

    /// <summary>What the round gave back, less what was staked: 0 for a refunded round.</summary>
    public long Net => Returned - Stake;
}

/// <summary>A page of a player's history, and how many rounds the whole history holds (at most <see cref="BauCuaBonusHistoryStore.MaxPlayerRounds"/>).</summary>
public sealed record BauCuaBonusPlayerHistoryPage(int Total, IReadOnlyList<BauCuaBonusPlayerRound> Rounds);

/// <summary>
/// The bet history of Bầu Cua Bonus (its REST <c>vgmn_97</c>, C7a): a player's rounds — settled or refunded —, newest first. Read-only, as
/// the runtime role, one statement bounded by <see cref="BauCuaHistoryStore.ReadStatement"/>. The version's own read beside the family's
/// (<see cref="BauCuaHistoryStore.ReadPlayerHistoryAsync"/>, which knows no cell and no refund): what each gate gave back is computed again
/// with the game's own rule under the round's cells (<see cref="RoundRules.Settle(IReadOnlyList{PlacedBet}, Dice, IReadOnlyList{BonusCell})"/>)
/// and must add up to what the settlement wrote for the player — a refund to what was staked — or the read fails (CLAUDE.md rule 20).
/// </summary>
/// <param name="gameId">The version whose rounds are read (3012).</param>
public sealed class BauCuaBonusHistoryStore(NpgsqlDataSource dataSource, short gameId)
{
    /// <summary>The rounds a player's history goes back to, newest first: the family's (<see cref="BauCuaHistoryStore.MaxPlayerRounds"/>).</summary>
    public const int MaxPlayerRounds = BauCuaHistoryStore.MaxPlayerRounds;

    /// <summary>
    /// The page of a player's settled and refunded rounds that skips the newest <paramref name="skip"/> and holds at most
    /// <paramref name="take"/>, newest first, among its newest <see cref="MaxPlayerRounds"/>; with how many those are. Never a round still
    /// being played: neither its dice nor its cells leave here before its settlement (contract §7).
    /// </summary>
    public async Task<BauCuaBonusPlayerHistoryPage> ReadPlayerHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        // As the family's read: `mine` walks ix_baucua_round_player_player (player, round DESC), the page's bets come by the request
        // key's index; one row per bet of the page, and one row with only the count when the page is empty.
        await using var command = dataSource.CreateCommand(
            $"""
            WITH mine AS (
                SELECT p.round_id, p.stake, p.returned, p.first_bet_at
                  FROM game.baucua_round_player AS p
                  JOIN game.baucua_round AS r ON r.id = p.round_id
                 WHERE p.player_id = $1 AND r.game_id = $2
                   AND r.status IN ({(short)BauCuaRoundStatus.Settled}, {(short)BauCuaRoundStatus.Voided})
                 ORDER BY p.round_id DESC
                 LIMIT $3),
            page AS (
                SELECT m.round_id, m.stake, m.returned, m.first_bet_at
                  FROM mine AS m
                 ORDER BY m.round_id DESC
                OFFSET $4
                 LIMIT $5)
            SELECT (SELECT count(*) FROM mine)::integer,
                   r.id, r.gn, r.status, pg.first_bet_at, r.die1, r.die2, r.die3, r.bonus_gates, r.bonus_dice, r.bonus_payouts,
                   pg.stake, pg.returned, b.id, b.gate, b.amount
              FROM (SELECT 1) AS one
              LEFT JOIN page AS pg ON true
              LEFT JOIN game.baucua_round AS r ON r.id = pg.round_id
              LEFT JOIN game.baucua_bet AS b ON b.round_id = pg.round_id AND b.player_id = $1
             ORDER BY r.id DESC, b.id
            """,
            BauCuaHistoryStore.ReadStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = MaxPlayerRounds });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = skip });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = take });

        var total = 0;
        var read = new List<Read>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                total = reader.GetInt32(0);
                if (reader.IsDBNull(1))
                {
                    continue;
                }

                ReadRow(reader, 1, playerId, read);
            }
        }

        return new BauCuaBonusPlayerHistoryPage(total, [.. read.Select(round => round.Settled ? Settled(round, playerId) : Refunded(round, playerId))]);
    }

    /// <summary>
    /// The player's rounds of game <paramref name="gameId"/> among <paramref name="roundIds"/> that are settled or refunded, by round id, read
    /// in the caller's transaction: the generation-B all-games history's (ticket C, C2b-2), whose <c>vgmn_97</c> cell reads a round as this
    /// history writes it. The same reading as <see cref="ReadPlayerHistoryAsync"/>: a settled round's gates are computed again under its
    /// cells, or the read fails.
    /// </summary>
    public static async Task<IReadOnlyDictionary<long, BauCuaBonusPlayerRound>> ReadPlayerRoundsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, long playerId, long[] roundIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roundIds);
        await using var command = new NpgsqlCommand(
            $"""
            SELECT r.id, r.gn, r.status, p.first_bet_at, r.die1, r.die2, r.die3, r.bonus_gates, r.bonus_dice, r.bonus_payouts,
                   p.stake, p.returned, b.id, b.gate, b.amount
              FROM game.baucua_round AS r
              JOIN game.baucua_round_player AS p ON p.round_id = r.id AND p.player_id = $2
              LEFT JOIN game.baucua_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND r.game_id = $3
               AND r.status IN ({(short)BauCuaRoundStatus.Settled}, {(short)BauCuaRoundStatus.Voided})
             ORDER BY r.id, b.id
            """,
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = roundIds });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        var read = new List<Read>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                ReadRow(reader, 0, playerId, read);
            }
        }

        return read.ToDictionary(round => round.Id, round => round.Settled ? Settled(round, playerId) : Refunded(round, playerId));
    }

    /// <summary>
    /// A row of a round and one of its bets, from column <paramref name="at"/> on — id, gn, status, first bet, three dice, three cell columns,
    /// stake, returned, and the bet's id, gate and amount —, into <paramref name="read"/>: a new round, or the next bet of the last one.
    /// </summary>
    private static void ReadRow(NpgsqlDataReader reader, int at, long playerId, List<Read> read)
    {
        var roundId = reader.GetInt64(at);
        if (read.Count == 0 || read[^1].Id != roundId)
        {
            var settled = reader.GetInt16(at + 2) == (short)BauCuaRoundStatus.Settled;
            read.Add(new Read(
                roundId,
                reader.GetInt64(at + 1),
                settled,
                reader.GetFieldValue<DateTimeOffset>(at + 3),
                new Dice((Animal)reader.GetInt16(at + 4), (Animal)reader.GetInt16(at + 5), (Animal)reader.GetInt16(at + 6)),
                BauCuaRoundStore.CellsOf(reader, at + 7),
                reader.GetInt64(at + 10),
                reader.IsDBNull(at + 11) ? null : reader.GetInt64(at + 11),
                []));
        }

        if (reader.IsDBNull(at + 12))
        {
            throw new InvalidOperationException($"Player {playerId} has a position in Bau Cua round {roundId} without a bet.");
        }

        read[^1].Bets.Add(new PlacedBet(reader.GetInt64(at + 12), playerId, reader.GetInt16(at + 13), reader.GetInt64(at + 14)));
    }

    /// <summary>A settled round, each gate's return computed again under its cells: what the settlement wrote, or the read fails.</summary>
    private static BauCuaBonusPlayerRound Settled(Read round, long playerId)
    {
        if (round.Returned is not { } written)
        {
            throw new InvalidOperationException($"Bau Cua round {round.Id} is settled without the result of player {playerId}.");
        }

        var outcome = RoundRules.Settle(round.Bets, round.Dice, round.Cells);
        if (outcome.TotalStake != round.Stake || outcome.TotalReturned != written)
        {
            throw new InvalidOperationException(
                $"Bau Cua round {round.Id}: player {playerId}'s bets add up to {outcome.TotalStake} staked and {outcome.TotalReturned} returned "
                + $"under its cells, the settlement wrote {round.Stake} and {written}.");
        }

        var gates = outcome.Bets
            .GroupBy(bet => bet.GateId)
            .OrderBy(gate => gate.Key)
            .Select(gate => new BauCuaGateResult(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Returned)))
            .ToList();
        return new BauCuaBonusPlayerRound(round.Gn, round.FirstBetAt, round.Dice, round.Cells, round.Stake, written, gates);
    }

    /// <summary>A refunded round: its stakes back, gate by gate — never its dice (it was not revealed), nor any cell (it never closed).</summary>
    private static BauCuaBonusPlayerRound Refunded(Read round, long playerId)
    {
        var staked = round.Bets.Sum(bet => bet.Amount);
        if (staked != round.Stake || round.Returned is not null || round.Cells.Count != 0)
        {
            throw new InvalidOperationException(
                $"Bau Cua round {round.Id}: player {playerId}'s refunded bets add up to {staked}, its position holds {round.Stake}"
                + $"{(round.Returned is { } written ? $" and a result of {written}" : "")}{(round.Cells.Count != 0 ? " and the round holds cells" : "")}.");
        }

        var gates = round.Bets
            .GroupBy(bet => bet.GateId)
            .OrderBy(gate => gate.Key)
            .Select(gate => new BauCuaGateResult(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Amount)))
            .ToList();
        return new BauCuaBonusPlayerRound(round.Gn, round.FirstBetAt, null, [], round.Stake, round.Stake, gates);
    }

    private sealed record Read(
        long Id, long Gn, bool Settled, DateTimeOffset FirstBetAt, Dice Dice, IReadOnlyList<BonusCell> Cells, long Stake, long? Returned, List<PlacedBet> Bets);
}

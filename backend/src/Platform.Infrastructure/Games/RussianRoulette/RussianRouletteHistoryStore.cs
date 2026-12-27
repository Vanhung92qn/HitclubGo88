using Games.RussianRoulette;
using Npgsql;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.RussianRoulette;

/// <summary>What a player staked on one gate of a round (the client's eid: 10 green, 11 red, 1..6 the chambers).</summary>
public readonly record struct RussianRouletteHistoryGate(int Entry, long Stake);

/// <summary>
/// One round of a player of Russian Roulette as its bet history shows it (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §10): played to its
/// settlement — the outcome it showed, what it gave back, stake included, the jackpot share apart — or refunded whole (no outcome: a voided
/// round was never revealed, and the outcome drawn at its open never leaves the database).
/// </summary>
/// <param name="Counter">The round's number: the client's sid.</param>
/// <param name="FirstBetAt">When the player first bet in the round (what the history shows, not the round's opening).</param>
/// <param name="Outcome">What the round showed; null for a refunded round.</param>
/// <param name="Returned">What the settlement gave back (its stakes again, refunded) — never the jackpot share, a transfer of its own.</param>
/// <param name="JackpotShare">The share of the round's pop paid to the player's wallet; 0 without one.</param>
/// <param name="Md5">The hash the round's open published, whatever became of the round: the detail shows it beside the string.</param>
/// <param name="ResultKey">The key the hash was made of; null for a refunded round, which never told its string.</param>
/// <param name="Gates">Each gate the player bet on, in Entries.All's order, with its stake.</param>
public sealed record RussianRoulettePlayerRound(
    long Counter,
    DateTimeOffset FirstBetAt,
    Outcome? Outcome,
    long Stake,
    long Returned,
    long JackpotShare,
    string Md5,
    string? ResultKey,
    IReadOnlyList<RussianRouletteHistoryGate> Gates)
{
    public bool Refunded => Outcome is null;

    /// <summary>What the round gave back, less what was staked: 0 for a refunded round. 🔴 The jackpot's share is NOT in it (contract §10).</summary>
    public long Net => Returned - Stake;

    /// <summary>The string the round told (<c>rs.t</c>); null for a refunded round.</summary>
    public string? ResultText => Outcome is { } outcome && ResultKey is { } key ? Commitment.ResultText(Counter, outcome, key) : null;
}

/// <summary>A page of a player's history, and how many rounds the whole history holds (at most <see cref="RussianRouletteHistoryStore.MaxPlayerRounds"/>).</summary>
public sealed record RussianRoulettePlayerHistoryPage(int Total, IReadOnlyList<RussianRoulettePlayerRound> Rounds);

/// <summary>A player's net winnings over the settled rounds of a period, with the name the lobby shows.</summary>
public sealed record RussianRouletteWinner(long PlayerId, string DisplayName, long Net);

/// <summary>
/// Russian Roulette's REST reads (contract §10): a player's bet history (<c>vgmn_98</c>, C7a) and the day's winners
/// (<c>top/vgmn_98/daily/win</c>, C7c). Read-only, as the runtime role, each one statement bounded by <see cref="ReadStatement"/>. A settled
/// round's return is computed again with the game's own rule under the outcome it showed (<see cref="RoundRules.Settle"/>) and must be what
/// the settlement wrote — a refund what was staked — or the read fails (CLAUDE.md rule 20). 🔴 Never a round still being played, and never
/// the outcome DRAWN at a round's open: the outcome shown is read only from a settled round (contract §7).
/// </summary>
public sealed class RussianRouletteHistoryStore(NpgsqlDataSource dataSource)
{
    /// <summary>The bound of one read: a page, or a day's winners.</summary>
    public static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    /// <summary>The rounds a player's history goes back to, newest first.</summary>
    public const int MaxPlayerRounds = 500;

    private const short GameId = RussianRouletteGame.GameId;

    /// <summary>A real player's position: no test account, no crowd name (kind 3), no closed account (status 3).</summary>
    private const string RealPlayer =
        """
        NOT EXISTS (SELECT FROM identity.player AS t
                     WHERE t.id = p.player_id AND (t.is_test_account OR t.kind = 3 OR t.status = 3))
        """;

    /// <summary>
    /// The page of a player's settled and refunded rounds that skips the newest <paramref name="skip"/> and holds at most
    /// <paramref name="take"/>, newest first, among its newest <see cref="MaxPlayerRounds"/>; with how many those are.
    /// </summary>
    public async Task<RussianRoulettePlayerHistoryPage> ReadPlayerHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        // `mine` walks ix_russianroulette_round_player_player (player, round DESC); the page's bets come by ix_russianroulette_bet_round. One row per bet of the
        // page, and one row with only the count when the page is empty. The result only of a settled round: a voided one never showed one.
        await using var command = dataSource.CreateCommand(
            $"""
            WITH mine AS (
                SELECT p.round_id, p.stake, p.returned, p.first_bet_at
                  FROM game.russianroulette_round_player AS p
                  JOIN game.russianroulette_round AS r ON r.id = p.round_id
                 WHERE p.player_id = $1 AND r.game_id = $2
                   AND r.status IN ({(short)RussianRouletteRoundStatus.Settled}, {(short)RussianRouletteRoundStatus.Voided})
                 ORDER BY p.round_id DESC
                 LIMIT $3),
            page AS (
                SELECT m.round_id, m.stake, m.returned, m.first_bet_at
                  FROM mine AS m
                 ORDER BY m.round_id DESC
                OFFSET $4
                 LIMIT $5)
            SELECT (SELECT count(*) FROM mine)::integer,
                   r.id, r.counter, r.status, pg.first_bet_at,
                   CASE WHEN r.status = {(short)RussianRouletteRoundStatus.Settled} THEN r.starter END,
                   CASE WHEN r.status = {(short)RussianRouletteRoundStatus.Settled} THEN r.winner END,
                   CASE WHEN r.status = {(short)RussianRouletteRoundStatus.Settled} THEN r.chamber END,
                   pg.stake, pg.returned, b.entry, b.amount,
                   r.md5,
                   CASE WHEN r.status = {(short)RussianRouletteRoundStatus.Settled} THEN r.result_key END,
                   coalesce((SELECT sum(s.won)
                               FROM game.jackpot_pop AS j
                               JOIN game.jackpot_share AS s ON s.pop_id = j.id
                              WHERE j.game_id = $2 AND j.round_id = r.id AND j.status = {(short)JackpotPopStatus.Popped}
                                AND s.wallet AND s.player_id = $1), 0)::bigint
              FROM (SELECT 1) AS one
              LEFT JOIN page AS pg ON true
              LEFT JOIN game.russianroulette_round AS r ON r.id = pg.round_id
              LEFT JOIN game.russianroulette_bet AS b ON b.round_id = pg.round_id AND b.player_id = $1
             ORDER BY r.id DESC, b.entry, b.id
            """,
            ReadStatement);
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = playerId });
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = GameId });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = MaxPlayerRounds });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = skip });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = take });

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

                var roundId = reader.GetInt64(1);
                if (read.Count == 0 || read[^1].Id != roundId)
                {
                    read.Add(new Read(
                        roundId,
                        reader.GetInt64(2),
                        reader.GetInt16(3) == (short)RussianRouletteRoundStatus.Settled,
                        reader.GetFieldValue<DateTimeOffset>(4),
                        reader.IsDBNull(5) ? null : Outcome.OfWire([reader.GetInt16(5), reader.GetInt16(6), reader.GetInt16(7)]),
                        reader.GetInt64(8),
                        reader.IsDBNull(9) ? null : reader.GetInt64(9),
                        reader.GetString(12),
                        reader.IsDBNull(13) ? null : reader.GetString(13),
                        reader.GetInt64(14),
                        []));
                }

                if (reader.IsDBNull(10))
                {
                    throw new InvalidOperationException($"Player {playerId} has a position in Russian Roulette round {roundId} without a bet.");
                }

                read[^1].Bets.Add(new PlacedBet(playerId, reader.GetInt16(10), reader.GetInt64(11)));
            }
        }

        return new RussianRoulettePlayerHistoryPage(total, [.. read.Select(round => round.Settled ? Settled(round, playerId) : Refunded(round, playerId))]);
    }

    /// <summary>
    /// The real players whose net winnings — returns less stakes, the jackpot shares apart — over the rounds settled in
    /// [<paramref name="settledFrom"/>, <paramref name="settledUntil"/>) are above 0, the most first, at most <paramref name="count"/>.
    /// </summary>
    public async Task<IReadOnlyList<RussianRouletteWinner>> ReadTopWinnersAsync(
        DateTimeOffset settledFrom, DateTimeOffset settledUntil, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // The window's rounds by ix_russianroulette_round_settled (game_id, settled_at DESC) WHERE status = 3; their positions by the primary key.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT w.player_id, pl.display_name, w.net
              FROM (SELECT p.player_id, sum(p.returned - p.stake)::bigint AS net
                      FROM game.russianroulette_round AS r
                      JOIN game.russianroulette_round_player AS p ON p.round_id = r.id
                     WHERE r.game_id = $1 AND r.status = {(short)RussianRouletteRoundStatus.Settled}
                       AND r.settled_at >= $2 AND r.settled_at < $3
                       AND {RealPlayer}
                     GROUP BY p.player_id
                    HAVING sum(p.returned - p.stake) > 0) AS w
              JOIN identity.player AS pl ON pl.id = w.player_id
             ORDER BY w.net DESC, w.player_id
             LIMIT $4
            """,
            ReadStatement);
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = GameId });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = settledFrom });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = settledUntil });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = count });

        var winners = new List<RussianRouletteWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new RussianRouletteWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    /// <summary>A settled round, its return computed again under the outcome it showed: what the settlement wrote, or the read fails.</summary>
    private static RussianRoulettePlayerRound Settled(Read round, long playerId)
    {
        if (round.Returned is not { } written || round.Outcome is not { } outcome)
        {
            throw new InvalidOperationException($"Russian Roulette round {round.Id} is settled without its outcome or the return of player {playerId}.");
        }

        var settlement = RoundRules.Settle(outcome, round.Bets);
        if (settlement.Staked != round.Stake || settlement.ReturnedByPlayer[playerId] != written)
        {
            throw new InvalidOperationException(
                $"Russian Roulette round {round.Id}: player {playerId}'s bets add up to {settlement.Staked} staked and {settlement.ReturnedByPlayer[playerId]} "
                + $"returned under its outcome, the settlement wrote {round.Stake} and {written}.");
        }

        return new RussianRoulettePlayerRound(
            round.Counter,
            round.FirstBetAt,
            outcome,
            round.Stake,
            written,
            round.JackpotShare,
            round.Md5,
            round.ResultKey ?? throw new InvalidOperationException($"Russian Roulette round {round.Id} is settled and shows no key."),
            GatesOf(round.Bets));
    }

    /// <summary>A refunded round: its stakes back — never an outcome (it showed none) nor a return written by a settlement.</summary>
    private static RussianRoulettePlayerRound Refunded(Read round, long playerId)
    {
        var staked = round.Bets.Sum(bet => bet.Amount);
        if (staked != round.Stake || round.Returned is not null || round.Outcome is not null)
        {
            throw new InvalidOperationException(
                $"Russian Roulette round {round.Id}: player {playerId}'s refunded bets add up to {staked}, its position holds {round.Stake}"
                + $"{(round.Returned is { } written ? $" and a return of {written}" : "")}"
                + $"{(round.Outcome is not null ? " and the round shows an outcome" : "")}.");
        }

        return new RussianRoulettePlayerRound(
            round.Counter, round.FirstBetAt, null, round.Stake, round.Stake, 0, round.Md5, null, GatesOf(round.Bets));
    }

    private static List<RussianRouletteHistoryGate> GatesOf(IEnumerable<PlacedBet> bets) =>
        [.. bets.GroupBy(bet => bet.Entry)
               .OrderBy(entry => Entries.IndexOf(entry.Key))
               .Select(entry => new RussianRouletteHistoryGate(entry.Key, entry.Sum(bet => bet.Amount)))];

    private sealed record Read(
        long Id,
        long Counter,
        bool Settled,
        DateTimeOffset FirstBetAt,
        Outcome? Outcome,
        long Stake,
        long? Returned,
        string Md5,
        string? ResultKey,
        long JackpotShare,
        List<PlacedBet> Bets);
}

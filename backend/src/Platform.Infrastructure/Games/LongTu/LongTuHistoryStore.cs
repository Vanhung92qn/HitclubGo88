using Games.LongTu;
using Npgsql;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.LongTu;

/// <summary>What a player staked on one cell of a round and what that cell gave back.</summary>
/// <param name="Turn">The betting turn, 0..2 (the wire's and the rules' own numbering).</param>
/// <param name="Side">The side the stake backs.</param>
/// <param name="Stake">What went on the cell, all its bets together.</param>
/// <param name="Returned">
/// What came back off this cell, stake included: each of its bets at the quote IT was taken at (<see cref="RoundRules.ReturnOf"/>), or the
/// stake again when the round was refunded.
/// </param>
public readonly record struct LongTuCellBet(int Turn, BetSide Side, long Stake, long Returned);

/// <summary>
/// One round of a player of Long Tu as its bet history shows it (docs/cong/go88/HOP-DONG-LONG-TU.md §10): played to its settlement — who
/// won and what it gave back, stake included — or refunded whole (no result: a voided round never showed one, and the deal drawn at its
/// open never leaves the database).
/// </summary>
/// <param name="Counter">The round's number: the client's sid.</param>
/// <param name="FirstBetAt">When the player first bet in the round (what the history shows, not the round's opening).</param>
/// <param name="Result">Who won; null for a refunded round.</param>
/// <param name="Quotes">The round's six quotes, turn 0 first — what it published when it opened.</param>
/// <param name="Shown">The cards the round showed, four a side; both empty for a refunded round, which showed none (§7).</param>
/// <param name="Returned">What the settlement gave back (its stakes again, refunded).</param>
/// <param name="Cells">Each cell the player bet on, turn 0 blue first, with its stake and its return.</param>
public sealed record LongTuPlayerRound(
    long Counter,
    DateTimeOffset FirstBetAt,
    RoundOutcome? Result,
    IReadOnlyList<TurnOdds> Quotes,
    LongTuShownCards Shown,
    long Stake,
    long Returned,
    IReadOnlyList<LongTuCellBet> Cells)
{
    public bool Refunded => Result is null;

    /// <summary>What the round gave back, less what was staked: 0 for a refunded round.</summary>
    public long Net => Returned - Stake;
}

/// <summary>The cards a round showed, four a side, in the order they were turned over; both empty for a round that showed none.</summary>
public sealed record LongTuShownCards(IReadOnlyList<int> Blue, IReadOnlyList<int> Red)
{
    public static readonly LongTuShownCards None = new([], []);

    /// <summary>Blue's cards together; 0 when it showed none.</summary>
    public int BlueScore => Deck.ScoreOf(Blue);

    /// <summary>Red's.</summary>
    public int RedScore => Deck.ScoreOf(Red);
}

/// <summary>A page of a player's history, and how many rounds the whole history holds (at most <see cref="LongTuHistoryStore.MaxPlayerRounds"/>).</summary>
public sealed record LongTuPlayerHistoryPage(int Total, IReadOnlyList<LongTuPlayerRound> Rounds);

/// <summary>A player's net winnings over the settled rounds of a period, with the name the lobby shows.</summary>
public sealed record LongTuWinner(long PlayerId, string DisplayName, long Net);

/// <summary>
/// Long Tu's REST reads (contract §10): a player's bet history (<c>vgmn_203</c>) and a period's winners, which the game's own client never
/// asks for — the shared ranking does (SimmsJsonRest.RankingGames). Read-only, as the runtime role, each one statement bounded by
/// <see cref="ReadStatement"/>. A settled round's return is computed again with the game's own rule, under the result it showed and at the
/// quote each bet was TAKEN at, and must be what the settlement wrote — a refund what was staked — or the read fails (CLAUDE.md rule 20).
/// 🔴 Never a round still being played, and never the deal DRAWN at a round's open: the result is read only from a settled round (§7).
/// </summary>
public sealed class LongTuHistoryStore(NpgsqlDataSource dataSource)
{
    /// <summary>The bound of one read: a page, or a period's winners.</summary>
    public static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    /// <summary>The rounds a player's history goes back to, newest first.</summary>
    public const int MaxPlayerRounds = 500;

    private const short GameId = LongTuGame.GameId;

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
    public async Task<LongTuPlayerHistoryPage> ReadPlayerHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        // `mine` walks ix_longtu_round_player_player (player, round DESC); the page's bets come by ix_longtu_bet_round. One row per bet of
        // the page, and one row with only the count when the page is empty. The result only of a settled round: a voided one showed none.
        await using var command = dataSource.CreateCommand(
            $"""
            WITH mine AS (
                SELECT p.round_id, p.stake, p.returned, p.first_bet_at
                  FROM game.longtu_round_player AS p
                  JOIN game.longtu_round AS r ON r.id = p.round_id
                 WHERE p.player_id = $1 AND r.game_id = $2
                   AND r.status IN ({(short)LongTuRoundStatus.Settled}, {(short)LongTuRoundStatus.Voided})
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
                   CASE WHEN r.status = {(short)LongTuRoundStatus.Settled} THEN r.result END,
                   r.odds_blue, r.odds_red, r.shown_blue, r.shown_red,
                   pg.stake, pg.returned, b.turn, b.side, b.amount, b.odds
              FROM (SELECT 1) AS one
              LEFT JOIN page AS pg ON true
              LEFT JOIN game.longtu_round AS r ON r.id = pg.round_id
              LEFT JOIN game.longtu_bet AS b ON b.round_id = pg.round_id AND b.player_id = $1
             ORDER BY r.id DESC, b.turn, b.side, b.id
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
                        reader.GetInt16(3) == (short)LongTuRoundStatus.Settled,
                        reader.GetFieldValue<DateTimeOffset>(4),
                        reader.IsDBNull(5) ? null : (RoundOutcome)reader.GetInt16(5),
                        QuotesOf(reader, 6, 7),
                        reader.IsDBNull(8) ? LongTuShownCards.None : new LongTuShownCards(Cards(reader, 8), Cards(reader, 9)),
                        reader.GetInt64(10),
                        reader.IsDBNull(11) ? null : reader.GetInt64(11),
                        []));
                }

                if (reader.IsDBNull(12))
                {
                    throw new InvalidOperationException($"Player {playerId} has a position in Long Tu round {roundId} without a bet.");
                }

                read[^1].Bets.Add(new PlacedBet(
                    playerId, reader.GetInt16(12), (BetSide)reader.GetInt16(13), reader.GetInt64(14), reader.GetInt16(15)));
            }
        }

        return new LongTuPlayerHistoryPage(total, [.. read.Select(round => round.Settled ? Settled(round, playerId) : Refunded(round, playerId))]);
    }

    /// <summary>
    /// The real players whose net winnings — returns less stakes — over the rounds settled in [<paramref name="settledFrom"/>,
    /// <paramref name="settledUntil"/>) are above 0, the most first, at most <paramref name="count"/>.
    /// </summary>
    public async Task<IReadOnlyList<LongTuWinner>> ReadTopWinnersAsync(
        DateTimeOffset settledFrom, DateTimeOffset settledUntil, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // The window's rounds by ix_longtu_round_settled (game_id, settled_at DESC) WHERE status = 3; their positions by the primary key.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT w.player_id, pl.display_name, w.net
              FROM (SELECT p.player_id, sum(p.returned - p.stake)::bigint AS net
                      FROM game.longtu_round AS r
                      JOIN game.longtu_round_player AS p ON p.round_id = r.id
                     WHERE r.game_id = $1 AND r.status = {(short)LongTuRoundStatus.Settled}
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

        var winners = new List<LongTuWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new LongTuWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    /// <summary>A settled round, its return computed again under the result it showed: what the settlement wrote, or the read fails.</summary>
    private static LongTuPlayerRound Settled(Read round, long playerId)
    {
        if (round.Returned is not { } written || round.Result is not { } result)
        {
            throw new InvalidOperationException($"Long Tu round {round.Id} is settled without its result or the return of player {playerId}.");
        }

        var settlement = RoundRules.Settle(result, round.Bets);
        if (settlement.Staked != round.Stake || settlement.ReturnedByPlayer[playerId] != written)
        {
            throw new InvalidOperationException(
                $"Long Tu round {round.Id}: player {playerId}'s bets add up to {settlement.Staked} staked and {settlement.ReturnedByPlayer[playerId]} "
                + $"returned under its result, the settlement wrote {round.Stake} and {written}.");
        }

        if (round.Shown.Blue.Count != Deck.PerSide || round.Shown.Red.Count != Deck.PerSide)
        {
            throw new InvalidOperationException(
                $"Long Tu round {round.Id} is settled and shows {round.Shown.Blue.Count} and {round.Shown.Red.Count} cards.");
        }

        return new LongTuPlayerRound(
            round.Counter, round.FirstBetAt, result, round.Quotes, round.Shown, round.Stake, written, CellsOf(round.Bets, result));
    }

    /// <summary>A refunded round: its stakes back — never a result (it showed none) nor a return written by a settlement.</summary>
    private static LongTuPlayerRound Refunded(Read round, long playerId)
    {
        var staked = round.Bets.Sum(bet => bet.Amount);
        if (staked != round.Stake || round.Returned is not null || round.Result is not null)
        {
            throw new InvalidOperationException(
                $"Long Tu round {round.Id}: player {playerId}'s refunded bets add up to {staked}, its position holds {round.Stake}"
                + $"{(round.Returned is { } written ? $" and a return of {written}" : "")}"
                + $"{(round.Result is not null ? " and the round shows a result" : "")}.");
        }

        if (round.Shown.Blue.Count != 0 || round.Shown.Red.Count != 0)
        {
            throw new InvalidOperationException($"Long Tu round {round.Id} was refunded and yet shows cards.");
        }

        return new LongTuPlayerRound(
            round.Counter, round.FirstBetAt, null, round.Quotes, round.Shown, round.Stake, round.Stake, CellsOf(round.Bets, null));
    }

    /// <summary>
    /// Each cell the player bet on, turn 0 blue first, with everything it staked there and what came back off it — each bet at the quote it
    /// was taken at (<paramref name="result"/> null: the round was refunded, so every stake came back).
    /// </summary>
    private static List<LongTuCellBet> CellsOf(IEnumerable<PlacedBet> bets, RoundOutcome? result) =>
        [.. bets
            .GroupBy(bet => (bet.Turn, bet.Side))
            .OrderBy(cell => CellIndex.Of(cell.Key.Turn, cell.Key.Side))
            .Select(cell => new LongTuCellBet(
                cell.Key.Turn,
                cell.Key.Side,
                cell.Sum(bet => bet.Amount),
                result is { } outcome ? cell.Sum(bet => RoundRules.ReturnOf(bet, outcome)) : cell.Sum(bet => bet.Amount)))];

    /// <summary>A side's cards as card codes; an empty array when the column is null.</summary>
    private static int[] Cards(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? [] : [.. reader.GetFieldValue<short[]>(ordinal).Select(card => (int)card)];

    /// <summary>The round's quotes as its two columns hold them: one entry a turn, blue and red together.</summary>
    private static TurnOdds[] QuotesOf(NpgsqlDataReader reader, int blueOrdinal, int redOrdinal)
    {
        var blue = reader.GetFieldValue<short[]>(blueOrdinal);
        var red = reader.GetFieldValue<short[]>(redOrdinal);
        if (blue.Length != RoundRules.Turns || red.Length != RoundRules.Turns)
        {
            throw new InvalidOperationException(
                $"A Long Tu round quotes {RoundRules.Turns} turns a side; its row holds {blue.Length} and {red.Length}.");
        }

        return [.. Enumerable.Range(0, RoundRules.Turns).Select(turn => new TurnOdds(blue[turn], red[turn]))];
    }

    private sealed record Read(
        long Id,
        long Counter,
        bool Settled,
        DateTimeOffset FirstBetAt,
        RoundOutcome? Result,
        IReadOnlyList<TurnOdds> Quotes,
        LongTuShownCards Shown,
        long Stake,
        long? Returned,
        List<PlacedBet> Bets);
}

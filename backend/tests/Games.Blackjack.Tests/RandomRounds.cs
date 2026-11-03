namespace Games.Blackjack.Tests;

/// <summary>One move as the long runs and the corpus record it.</summary>
internal sealed record PlayedMove(long PlayerId, MoveKind Move, long Charged, long Released, long Paid);

/// <summary>A whole round played by chance: the deal, every move, and how it ended.</summary>
internal sealed record PlayedRound(
    IReadOnlyList<SeatBet> Bets,
    IReadOnlyList<PairBet> PairBets,
    DealOutcome Deal,
    IReadOnlyList<PlayedMove> Moves,
    Round Final);

/// <summary>Rounds played by chance through every legal move: reproducible, never for money.</summary>
internal static class RandomRounds
{
    private static readonly MoveKind[] Everything = Enum.GetValues<MoveKind>();

    public static PlayedRound Play(Random random, IRandomSource cards)
    {
        var count = 1 + random.Next(5);
        var bets = Enumerable.Range(0, count)
            .Select(seat => new SeatBet(seat, seat + 1, 100 * (1 + random.Next(50))))
            .ToList();
        var pairBets = new List<PairBet>();
        foreach (var bettor in bets)
        {
            foreach (var target in bets)
            {
                if (random.Next(4) == 0)
                {
                    pairBets.Add(new PairBet(bettor.PlayerId, target.PlayerId, 100 * (1 + random.Next(10))));
                }
            }
        }

        var deal = Round.Deal(bets, pairBets, cards);
        var round = deal.Round;
        var moves = new List<PlayedMove>();

        if (round.Phase == RoundPhase.Checking)
        {
            foreach (var seat in round.Seats)
            {
                if (random.Next(3) == 0)
                {
                    round = Try(round, seat.PlayerId, Everything[4 + random.Next(3)], cards, moves);
                }
            }

            round = round.EndChecking();
        }

        for (var steps = 0; round.Phase == RoundPhase.Playing; steps++)
        {
            Assert.True(steps < 1_000, "A round did not end.");
            var player = round.TurnPlayer!.Value;
            var move = random.Next(6) switch
            {
                0 or 1 => MoveKind.Hit,
                2 or 3 => MoveKind.Stand,
                4 => MoveKind.DoubleDown,
                _ => MoveKind.Split,
            };
            round = Try(round, player, move, cards, moves);
        }

        if (round.Phase == RoundPhase.DealerTurn)
        {
            round = round.PlayDealer(cards);
        }

        return new PlayedRound(bets, pairBets, deal, moves, round);
    }

    private static Round Try(Round round, long player, MoveKind move, IRandomSource cards, List<PlayedMove> moves)
    {
        var result = round.Apply(player, move, cards);
        if (result.Refusal is not null)
        {
            Assert.Same(round, result.Round);
            Assert.Equal((0L, 0L, 0L), (result.Charged, result.Released, result.Paid));
            return round;
        }

        moves.Add(new PlayedMove(player, move, result.Charged, result.Released, result.Paid));
        return result.Round;
    }
}

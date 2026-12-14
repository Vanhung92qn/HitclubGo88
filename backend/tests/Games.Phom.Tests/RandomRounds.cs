namespace Games.Phom.Tests;

/// <summary>
/// A player that picks a random move the rules take — eats when it may, lays all or part of its melds, sends, throws any
/// card it may — and now and then lets the machine move for it. Random, so the rounds go where a sensible player would not.
/// </summary>
internal static class RandomRounds
{
    public static Move Choose(RoundState state, Random random, out bool byMachine)
    {
        var seat = state.TurnSeat ?? throw new InvalidOperationException("The round is over.");
        byMachine = random.Next(10) == 0;
        if (byMachine)
        {
            return Round.TimeoutMove(state);
        }

        var own = state.SeatOf(seat);
        if (!own.HasActed && Melds.IsDryWin(own.Hand) && random.Next(2) == 0)
        {
            return Move.Declare;
        }

        if (state.Step == TurnStep.Take)
        {
            return Round.Check(state, seat, Move.Eat) is null && random.Next(4) != 0 ? Move.Eat : Move.Draw;
        }

        // Under rules where a lay or a send down to one card wins (PhomRuleSet.WinsWithOneCardLeft), a hand that wins in its laying
        // turn now and then wins so: it lays every meld but a card it can send onto another seat's meld (sent below), or every meld.
        // Only those rules draw a number here, so Sunwin's rounds are the ones they always were.
        if (state.Rules.WinsWithOneCardLeft && state.IsLayingTurn && !own.HasLaid
            && Round.Wins(own.Hand, own.Eaten) is { Deadwood.Count: 1 } wins && random.Next(2) == 0)
        {
            var targets = state.Table.Where(m => m.Seat != seat).ToList();
            foreach (var card in wins.Melded.Except(own.Eaten))
            {
                var kept = wins.Melded.Without(card);
                if (Melds.Place(targets, CardSet.Of(card)) is not null && Round.Check(state, seat, Move.Lay(kept)) is null)
                {
                    return Move.Lay(kept);
                }
            }

            return Move.Lay(wins.Melded);
        }

        if (!own.HasLaid && Round.Wins(own.Hand, own.Eaten) is not null && random.Next(5) != 0)
        {
            return Move.Declare;
        }

        if (state.IsLayingTurn && !own.HasLaid && Melds.Best(own.Hand, own.Eaten) is { Melds.IsEmpty: false } best)
        {
            var lay = random.Next(3) switch
            {
                0 => Move.Lay(CardSet.Empty),
                1 => Move.Lay(best.Melded),
                _ => Move.Lay(SomeMelds(best, own.Eaten, random)),
            };
            if (Round.Check(state, seat, lay) is null)
            {
                return lay;
            }

            // Every meld of the hand: leaves nothing in it only for a winning hand, which declares above most times.
            if (Round.Check(state, seat, Move.Lay(best.Melded)) is null)
            {
                return Move.Lay(best.Melded);
            }
        }

        // Under those rules, a seat in its laying turn that can send all but one card does: it wins.
        if (state.Rules.WinsWithOneCardLeft && state.IsLayingTurn && own.HasLaid)
        {
            var all = Melds.Sendable([.. state.Table.Where(m => m.Seat != seat)], own.Hand);
            if (all.Count == own.Hand.Count - 1 && Round.Check(state, seat, Move.Send(all)) is null)
            {
                return Move.Send(all);
            }
        }

        if (own.HasLaid && random.Next(2) == 0)
        {
            var targets = state.Table.Where(m => m.Seat != seat).ToList();
            var sendable = Melds.Sendable(targets, own.Hand);
            if (!sendable.IsEmpty)
            {
                var some = CardSet.Of([.. sendable.Where(_ => random.Next(2) == 0)]);
                if (!some.IsEmpty && Round.Check(state, seat, Move.Send(some)) is null)
                {
                    return Move.Send(some);
                }

                if (Round.Check(state, seat, Move.Send(sendable)) is null)
                {
                    return Move.Send(sendable);
                }
            }
        }

        var throwable = own.Hand.Where(card => Round.Check(state, seat, Move.Discard(card)) is null).ToList();
        if (throwable.Count == 0)
        {
            // Nothing may be thrown: the seat must lay (or declare) first — the machine knows how.
            byMachine = true;
            return Round.TimeoutMove(state);
        }

        return Move.Discard(throwable[random.Next(throwable.Count)]);
    }

    // The melds holding eaten cards, and each other meld of the arrangement or not.
    private static CardSet SomeMelds(Arrangement best, CardSet eaten, Random random)
    {
        var cards = CardSet.Empty;
        foreach (var meld in best.Melds)
        {
            if (meld.Cards.Overlaps(eaten) || random.Next(2) == 0)
            {
                cards = cards.Union(meld.Cards);
            }
        }

        return cards;
    }
}

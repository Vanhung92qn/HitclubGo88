using System.Collections.Immutable;

namespace Games.Chan;

/// <summary>
/// What one seat sees of a round (docs/THIET-KE-CHAN.md §10; CLAUDE.md rule 17): exactly what its frames tell it — its own hand and its own
/// record, every seat's laid groups and spot (face up on the table), how many cards each seat holds, who is flagged, the card in question,
/// the stock's size, what it may do now and until when. Never another seat's hand, never the stock's cards. A bot's brain is given this
/// and nothing else.
/// </summary>
/// <param name="Place">The seat's place in the playing order.</param>
/// <param name="Own">The seat's own state: its hand, its laid groups, its record of skips, eats and discards, its faults.</param>
/// <param name="Win">The seat's own win, when it won: what it calls on.</param>
public sealed record SeatSight(
    int Place,
    int Seats,
    WinRule Rule,
    Stage Stage,
    SeatState Own,
    ImmutableArray<int> HandCounts,
    ImmutableArray<ImmutableArray<LaidSet>> Laid,
    ImmutableArray<ImmutableArray<Card>> Spots,
    ImmutableArray<bool> Flagged,
    Card? Offered,
    Exposure? Exposure,
    int StockCount,
    int? StockGroup,
    SeatOptions Options,
    long? Deadline,
    WinContext? Win)
{
    /// <summary>The seat's sight of <paramref name="round"/>: what its frames carry, built from the round in one place.</summary>
    public static SeatSight Of(Round round, int place)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentOutOfRangeException.ThrowIfNegative(place);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(place, round.SeatCount);
        return new SeatSight(
            place,
            round.SeatCount,
            round.Setup.Rule,
            round.Stage,
            round.Seats[place],
            [.. round.Seats.Select(seat => seat.Hand.Length)],
            [.. round.Seats.Select(seat => seat.Laid)],
            [.. round.Seats.Select(seat => seat.Spot)],
            [.. round.Seats.Select(seat => seat.Flagged)],
            round.Offered,
            round.Exposure,
            round.Stock.Length,
            round.StockGroup,
            round.OptionsOf(place),
            round.Awaited.FirstOrDefault(entry => entry.Seat == place)?.Deadline,
            round.Winner == place ? round.Win : null);
    }

    /// <summary>The card the seat is asked about now: the one offered to its turn, or the one in question.</summary>
    public Card? Target => Stage == Stage.Turn ? Offered : Exposure?.Card;
}

/// <summary>
/// The Mốc brain (docs/THIET-KE-CHAN.md §10, owner decision Q13): written by hand, from the seat's sight only. Wins when it can, claims when
/// it commits no fault, eats a same pair when it commits none (a rank pair only with a loose card), discards a loose card that commits none,
/// calls the reading that pays most. A choice between equals goes to the random source, so two bots do not play alike.
/// </summary>
public static class ChanBrain
{
    /// <summary>The seat's move now, or null when it has nothing to do.</summary>
    public static Move? Decide(SeatSight sight, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(sight);
        ArgumentNullException.ThrowIfNull(random);
        var options = sight.Options;
        if (options == SeatOptions.None)
        {
            return null;
        }

        if (options.HasFlag(SeatOptions.ChooseDealer))
        {
            // The stock group, then another to turn: a drawer's own choice, not the machine's fixed one.
            if (sight.StockGroup is not { } stock)
            {
                return new Move.ChooseStock(1 + random.NextBelow(RoundSetup.Groups));
            }

            var flip = 1 + random.NextBelow(RoundSetup.Groups - 1);
            return new Move.ChooseFlip(flip >= stock ? flip + 1 : flip);
        }

        if (options.HasFlag(SeatOptions.Call) && sight.Win is { } win)
        {
            var readings = WinPatterns.Readings(win);
            return new Move.CallOut(readings.OrderByDescending(reading => reading.Points).First());
        }

        if (options.HasFlag(SeatOptions.DeclareWin))
        {
            return new Move.DeclareWin();
        }

        if (options.HasFlag(SeatOptions.ClaimWin))
        {
            return new Move.ClaimWin();
        }

        if (options.HasFlag(SeatOptions.Claim))
        {
            return sight.Target is { } claimed && Faults.OnClaim(sight.Own, claimed.Face).Count == 0 ? new Move.Claim() : new Move.SkipClaim();
        }

        if (options.HasFlag(SeatOptions.SkipClaim))
        {
            return new Move.SkipClaim();
        }

        if (options.HasFlag(SeatOptions.Discard))
        {
            return new Move.Discard(Loosest(sight.Own, random));
        }

        if (options.HasFlag(SeatOptions.ReturnCard))
        {
            return new Move.ReturnCard(Loosest(sight.Own, random));
        }

        if (options.HasFlag(SeatOptions.Eat) && sight.Target is { } target && EatWith(sight.Own, target) is { } mate)
        {
            return new Move.Eat(mate);
        }

        return options.HasFlag(SeatOptions.Draw) ? new Move.Draw() : options.HasFlag(SeatOptions.Pass) ? new Move.Pass() : null;
    }

    /// <summary>
    /// The hand card to eat <paramref name="target"/> with, committing no fault: one of its face (a same pair), or — only from a loose card,
    /// one in no pair of the hand — one of its rank. None: draw (or pass).
    /// </summary>
    private static Card? EatWith(SeatState own, Card target)
    {
        var same = own.Hand.Where(card => card.Face == target.Face && Faults.OnEat(own, card.Face, target.Face).Count == 0).ToList();
        if (same.Count > 0)
        {
            return same[0];
        }

        return own.Hand
            .Where(card => card.Face.MakesRankPairWith(target.Face) && IsLoose(own, card) && Faults.OnEat(own, card.Face, target.Face).Count == 0)
            .Select(card => (Card?)card)
            .FirstOrDefault();
    }

    /// <summary>The card to discard (or return): the one that commits no fault, a loose one before one of a pair; equals drawn at random.</summary>
    private static Card Loosest(SeatState own, IRandomSource random)
    {
        var scored = own.Hand
            .Select(card => (Card: card, Cost: (Faults.OnDiscard(own, card.Face).Count * 100) + (own.Count(card.Face) >= 2 ? 10 : 0) + (IsLoose(own, card) ? 0 : 5)))
            .ToList();
        var best = scored.Min(entry => entry.Cost);
        var choices = scored.Where(entry => entry.Cost == best).Select(entry => entry.Card).ToList();
        return choices[random.NextBelow(choices.Count)];
    }

    /// <summary>A card in no pair of the hand: alone of its face, with no other face of its rank beside it.</summary>
    private static bool IsLoose(SeatState own, Card card) =>
        own.Count(card.Face) == 1 && !own.Hand.Any(other => other.Face.MakesRankPairWith(card.Face));
}

using System.Collections.Immutable;
using System.Text;

namespace Games.Chan.Tests;

/// <summary>One call made on a round, so a round can be replayed exactly.</summary>
internal abstract record Call
{
    public sealed record Play(int Seat, Move Move, long At) : Call;

    public sealed record Tick(long At) : Call;
}

/// <summary>Plays whole rounds with random legal moves, letting clocks run out now and then; records every call.</summary>
internal static class RandomRounds
{
    public static RoundSetup Setup(Random random, int seats, WinRule rule = WinRule.Free) =>
        new(seats, [.. Card.Deck.OrderBy(_ => random.Next())], random.Next(seats), [.. Enumerable.Range(0, seats).Select(_ => random.Next(4) == 0)], rule);

    /// <summary>Plays a round to its end; returns the final round, every call made and every event.</summary>
    public static (Round Round, List<Call> Calls, List<RoundEvent> Events) Play(Random random, RoundSetup setup, Action<Round>? check = null)
    {
        var now = 1_000_000L;
        var start = Round.Start(setup, now);
        var round = start.Round;
        var calls = new List<Call>();
        var events = new List<RoundEvent>(start.Events);
        for (var guard = 0; round.Stage != Stage.Ended; guard++)
        {
            if (guard > 5_000)
            {
                throw new InvalidOperationException("The round never ends.");
            }

            check?.Invoke(round);
            if (round.Awaited.IsEmpty || random.Next(8) == 0)
            {
                now = Math.Max(now, round.NextDeadline!.Value);
                calls.Add(new Call.Tick(now));
                var ticked = Round.Elapse(round, now);
                AssertMoments(ticked);
                round = ticked.Round;
                events.AddRange(ticked.Events);
                continue;
            }

            var awaited = round.Awaited[random.Next(round.Awaited.Length)];
            now += random.Next(0, 2_000);
            if (now > awaited.Deadline)
            {
                now = awaited.Deadline;
            }

            var move = Choose(random, round, awaited);
            calls.Add(new Call.Play(awaited.Seat, move, now));
            var step = Round.Apply(round, awaited.Seat, move, now);
            if (!step.Accepted)
            {
                throw new InvalidOperationException($"A legal move was refused: {move} by {awaited.Seat} in {round.Stage}: {step.Refused}.");
            }

            AssertMoments(step);
            round = step.Round;
            events.AddRange(step.Events);
        }

        check?.Invoke(round);
        return (round, calls, events);
    }

    /// <summary>A change told one action at a time: its moments hold its events in order, and the last leaves the change's round.</summary>
    public static void AssertMoments(RoundChange change)
    {
        Assert.Equal(change.Events, change.Moments.SelectMany(moment => moment.Events));
        Assert.All(change.Moments, moment => Assert.NotEmpty(moment.Events));
        if (!change.Moments.IsEmpty)
        {
            Assert.Same(change.Round, change.Moments[^1].Round);
        }
    }

    public static Round Replay(RoundSetup setup, IEnumerable<Call> calls)
    {
        var round = Round.Start(setup, 1_000_000L).Round;
        foreach (var call in calls)
        {
            var step = call switch
            {
                Call.Play play => Round.Apply(round, play.Seat, play.Move, play.At),
                Call.Tick tick => Round.Elapse(round, tick.At),
                _ => throw new InvalidOperationException(),
            };
            round = step.Round;
        }

        return round;
    }

    /// <summary>Everything about a round that matters, as text: two rounds with the same fingerprint are the same.</summary>
    public static string Fingerprint(Round round)
    {
        var text = new StringBuilder();
        text.Append(round.Stage).Append('|').Append(round.Actor).Append('|').Append(round.Winner).Append('|').Append(round.DrawnBy)
            .Append('|').Append(round.Verdict?.Outcome).Append(round.Verdict?.Points).Append('|').Append(string.Join(',', round.Stock.Select(card => card.Id)));
        foreach (var seat in round.Seats)
        {
            text.Append("||").Append(string.Join(',', seat.Hand.Select(card => card.Id)))
                .Append('|').Append(string.Join(';', seat.Laid.Select(set => $"{set.Kind}:{string.Join(',', set.Cards.Select(card => card.Id))}")))
                .Append('|').Append(string.Join(',', seat.Spot.Select(card => card.Id)))
                .Append('|').Append(string.Join(',', seat.Faults)).Append('|').Append(seat.Flagged).Append(seat.Hanging).Append(seat.SkippedWin).Append(seat.Claims);
        }

        return text.ToString();
    }

    /// <summary>Every card is somewhere exactly once: a hand, a laid group, a spot, the stock, or the drawn card in question.</summary>
    public static void AssertCardsKept(Round round)
    {
        if (round.Stage == Stage.DealerDraw)
        {
            return;
        }

        var places = round.Seats.SelectMany(seat => seat.Hand.Concat(seat.Laid.SelectMany(set => set.Cards)).Concat(seat.Spot))
            .Concat(round.Stock)
            .ToList();
        if (places.Count == Card.DeckSize - 1)
        {
            // The card just drawn has no place yet (its window, the drawer's choice, or the win on it).
            Assert.True(round.Exposure?.Kind == ExposureKind.Drawn, $"a card has no place in {round.Stage}, exposure {round.Exposure}, missing {string.Join(',', Card.Deck.Except(places))}");
            places.Add(round.Exposure!.Card);
        }

        Assert.Equal(Card.DeckSize, places.Count);
        Assert.Equal(Card.DeckSize, places.Distinct().Count());
        foreach (var seat in round.Seats)
        {
            Assert.InRange(seat.CardCount, HandShape.CardsToWin - 1, HandShape.CardsToWin);
        }
    }

    private static Move Choose(Random random, Round round, Awaited awaited)
    {
        var seat = round.Seats[awaited.Seat];
        var options = awaited.Options;
        if (options.HasFlag(SeatOptions.ChooseDealer))
        {
            return round.StockGroup is null
                ? new Move.ChooseStock(random.Next(1, 6))
                : new Move.ChooseFlip(Enumerable.Range(1, 5).Where(group => group != round.StockGroup).OrderBy(_ => random.Next()).First());
        }

        if (options.HasFlag(SeatOptions.Call))
        {
            var readings = WinPatterns.Readings(round.Win!);
            return random.Next(10) switch
            {
                < 6 => new Move.CallOut(readings[random.Next(readings.Count)]),
                < 8 => new Move.CallOut(PatternTally.Of((Pattern.Plain, 1))),
                _ => new Move.CallOut(PatternTally.Of(((Pattern)Enum.GetValues<Pattern>()[random.Next(23)], 1))),
            };
        }

        if (options.HasFlag(SeatOptions.DeclareWin))
        {
            return random.Next(10) < 8 ? new Move.DeclareWin() : new Move.SkipWin();
        }

        if (options.HasFlag(SeatOptions.ClaimWin))
        {
            return random.Next(10) < 8 ? new Move.ClaimWin() : new Move.SkipClaimWin();
        }

        if (options.HasFlag(SeatOptions.Claim))
        {
            return random.Next(10) < 7 ? new Move.Claim() : new Move.SkipClaim();
        }

        if (options.HasFlag(SeatOptions.Discard) || options.HasFlag(SeatOptions.ReturnCard))
        {
            // Mostly a loose card (no pair in hand), sometimes any card.
            var loose = seat.Hand.Where(card => seat.Count(card.Face) == 1 && !seat.Hand.Any(other => other.Face.MakesRankPairWith(card.Face))).ToList();
            var card = loose.Count > 0 && random.Next(10) < 8 ? loose[random.Next(loose.Count)] : seat.Hand[random.Next(seat.Hand.Length)];
            return options.HasFlag(SeatOptions.Discard) ? new Move.Discard(card) : new Move.ReturnCard(card);
        }

        var target = round.Stage == Stage.Turn ? round.Offered!.Value : round.Exposure!.Card;
        if (options.HasFlag(SeatOptions.Eat))
        {
            var mates = seat.Hand.Where(card => card.Face.PairsWith(target.Face)).ToList();
            var same = mates.Where(card => card.Face == target.Face).ToList();
            if (same.Count > 0 && random.Next(10) < 8)
            {
                return new Move.Eat(same[random.Next(same.Count)]);
            }

            if (random.Next(10) < 3)
            {
                return new Move.Eat(mates[random.Next(mates.Count)]);
            }
        }

        return options.HasFlag(SeatOptions.Draw) ? new Move.Draw() : new Move.Pass();
    }

    public static ImmutableArray<T> Arr<T>(params T[] items) => [.. items];
}

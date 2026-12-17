using System.Collections.Immutable;

namespace Games.Catte;

/// <summary>What the bots at a table want of one round (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F).</summary>
public enum RoundIntent
{
    /// <summary>Take the round from the people at the table.</summary>
    Win = 1,

    /// <summary>"Nhả": let a person win it, as cheaply as can be and with moves a player would make.</summary>
    Give = 2,
}

/// <summary>Another seat of a round as the super-expert sees it: its seat, its cards left, and whether a person plays them.</summary>
public readonly record struct SeenHand(int Seat, CardSet Hand, bool IsPerson);

/// <summary>
/// "Siêu cao thủ", the one brain of the seated bots (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F; a sandbox feature the owner asked
/// for: docs/TINH-NANG-CHO-PHEP.md). It reads every hand, so nothing of the round is left to chance but what the other seats will
/// do: every move the rules take from it now is played out to the round's end — the baseline at every seat, a person now and then
/// a move at random —, and paid by the REAL settlement: tricks, seats shut out, aces burnt, the showdown. Where a person sits the
/// bots are one side: what the people lose is what they win. Told to give the round, the move that lets a person win and leaves the
/// bots the least to pay is worth more than any bills; the other bots, in the rounds played out, lay their strongest card in round 5
/// and keep their weakest for the showdown. A seat whose truth does not fit what it knows — a hand of the wrong size, a card twice —
/// plays as the baseline does.
/// </summary>
public sealed class SuperExpertBrain
{
    /// <summary>How many times every move is played out: the first with the baseline at every seat, the others with the people's moves now and then at random.</summary>
    public const int DefaultPlayouts = 8;

    /// <summary>How far, in stakes a playout, another move must come above the baseline's to be played: noise leaves the natural move alone.</summary>
    public const double DefaultMargin = 0.25;

    /// <summary>What a person's win is worth to bots told to give the round, in stakes: more than any bills.</summary>
    internal const long GiveWorth = 1_000;

    // One move in this many of a person's, in a playout after the first, is drawn at random: a person is no baseline.
    private const int PersonStrays = 4;

    // The settlement is in stakes: one stake values every move as any other would.
    private const long Stake = 1;

    private static readonly BaselineBrain Baseline = new();
    private static readonly NoviceBrain Novice = new();

    private readonly int _playouts;
    private readonly double _margin;

    public SuperExpertBrain(int playouts = DefaultPlayouts, double margin = DefaultMargin)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(playouts, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(margin);
        (_playouts, _margin) = (playouts, margin);
    }

    /// <summary>The move of the seat <paramref name="memory"/> belongs to, seeing every other seat's cards (<paramref name="others"/>, one each).</summary>
    public Move Decide(SeatMemory memory, ImmutableArray<SeenHand> others, RoundIntent intent, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        var baseline = Baseline.Decide(memory, random);
        if (Rebuild(memory, others) is not { } state)
        {
            return baseline;
        }

        var people = others.Where(other => other.IsPerson).Select(other => other.Seat).ToImmutableHashSet();
        var giving = intent == RoundIntent.Give && !people.IsEmpty;
        var natural = giving ? GivingMove(memory, baseline) : baseline;
        var moves = memory.LegalMoves().Where(move => move != natural).Prepend(natural).ToArray();
        if (moves.Length < 2)
        {
            return natural;
        }

        var worth = new long[moves.Length];
        for (var playout = 0; playout < _playouts; playout++)
        {
            for (var at = 0; at < moves.Length; at++)
            {
                worth[at] += PlayOut(state, memory.Seat, moves[at], people, giving, strays: playout > 0, random);
            }
        }

        var best = 0;
        for (var at = 1; at < moves.Length; at++)
        {
            if (worth[at] > worth[best])
            {
                best = at;
            }
        }

        return best != 0 && worth[best] - worth[0] > _margin * _playouts ? moves[best] : natural;
    }

    /// <summary>
    /// The round as it is now, every hand as the truth shows it; null when the truth does not fit what the seat knows. The cards
    /// played before the round being played take no part in what is left of the round: they are set down face down, unknown.
    /// </summary>
    internal static RoundState? Rebuild(SeatMemory memory, ImmutableArray<SeenHand> others)
    {
        if (others.IsDefault || memory.Seats.Length != others.Length + 1 || memory.RoundNumber is < 1 or > Round.ShowRound)
        {
            return null;
        }

        var held = memory.Hand;
        var trick = memory.Trick.Select(played => played.Seat).ToImmutableArray();
        var seats = ImmutableArray.CreateBuilder<SeatState>(memory.Seats.Length);
        foreach (var seen in memory.Seats)
        {
            CardSet hand;
            if (seen.Seat == memory.Seat)
            {
                hand = memory.Hand;
            }
            else if (others.Where(other => other.Seat == seen.Seat).Select(other => (CardSet?)other.Hand).FirstOrDefault() is { } truth && !truth.Overlaps(held))
            {
                hand = truth;
                held = held.Union(truth);
            }
            else
            {
                return null;
            }

            var played = Deal.HandSize - seen.CardsLeft;
            var inTrick = memory.Trick.Where(card => card.Seat == seen.Seat).ToArray();
            var expected = memory.RoundNumber - (inTrick.Length == 1 ? 0 : 1);
            if (hand.Count != seen.CardsLeft || inTrick.Length > 1 || played != expected)
            {
                return null;
            }

            var cards = ImmutableArray.CreateBuilder<PlayedCard>(played);
            for (var round = 1; round <= played; round++)
            {
                var card = round == memory.RoundNumber && inTrick.Length == 1 ? inTrick[0].Card : null;
                cards.Add(new PlayedCard(card ?? new Card(0), FaceUp: card is not null, Beaten: false));
            }

            seats.Add(new SeatState(seen.Seat, hand, cards.MoveToImmutable(), seen.TricksWon, seen.ShutOut));
        }

        var leader = trick.IsEmpty ? memory.Seat : trick[0];
        return new RoundState(seats.MoveToImmutable(), memory.Seats[0].Seat, memory.RoundNumber, leader, trick, memory.Seat, [], outcome: null);
    }

    /// <summary>What a seat of a round knows, as the game host's reader builds it.</summary>
    internal static SeatMemory MemoryOf(RoundState state, int seat) =>
        new(
            seat,
            state.HandOf(seat),
            state.RoundNumber,
            [.. state.Trick.Select(other => state.SeatOf(other).Played[state.RoundNumber - 1] is { FaceUp: true } shown ? new TrickCard(other, shown.Card) : new TrickCard(other, null))],
            [.. state.Seats.Select(other => new SeenSeat(other.Seat, other.Hand.Count, other.TricksWon, other.ShutOut))]);

    // What a bot told to give the round does when nothing is weighed: as the baseline in rounds 1 to 4, where a trick spares it a
    // seat shut out; in round 5 its strongest card, so that the weakest is left for the showdown.
    private static Move GivingMove(SeatMemory memory, Move baseline) =>
        memory.RoundNumber == Round.ShowRound ? Move.Up(memory.Hand.MaxBy(card => (card.Rank * Card.SuitCount) + (int)card.Suit)) : baseline;

    /// <summary>What <paramref name="move"/> comes to for the bots' side: the round from now, played out and settled.</summary>
    private static long PlayOut(RoundState state, int seat, Move move, ImmutableHashSet<int> people, bool giving, bool strays, IShuffleSource random)
    {
        var next = move;
        for (var moves = 0; ; moves++)
        {
            var result = Round.Apply(state, seat, next);
            if (!result.Accepted)
            {
                throw new InvalidOperationException($"A played-out move the rules refuse ({result.Refusal}): {next} by seat {seat}.");
            }

            state = result.State;
            if (state.Outcome is { } outcome)
            {
                return ValueOf(outcome, seat, people, giving);
            }

            if (moves >= RoundTranscript.MostMoves)
            {
                throw new InvalidOperationException("A played-out round that does not end.");
            }

            seat = state.TurnSeat!.Value;
            var memory = MemoryOf(state, seat);
            var person = people.Contains(seat);
            next = person && strays && random.NextBelow(PersonStrays) == 0 ? Novice.Decide(memory, random) : Baseline.Decide(memory, random);
            next = giving && !person ? GivingMove(memory, next) : next;
        }
    }

    // What the end of a round is worth to the bots' side: the people's money, or, where no person sits, the deciding seat's own;
    // and told to give the round, a person's win above any bills.
    private static long ValueOf(RoundOutcome outcome, int me, ImmutableHashSet<int> people, bool giving)
    {
        long value = 0;
        foreach (var settled in Settlement.Settle(outcome, Stake, rakeBasisPoints: 0).Seats)
        {
            if (people.IsEmpty)
            {
                value += settled.Seat == me ? settled.Net : 0;
            }
            else if (people.Contains(settled.Seat))
            {
                value -= settled.Net;
            }
        }

        if (!giving)
        {
            return value;
        }

        return people.Contains(outcome.WinnerSeat) ? value + GiveWorth : value - GiveWorth;
    }
}

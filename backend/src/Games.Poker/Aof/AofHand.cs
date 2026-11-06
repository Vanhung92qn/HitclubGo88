using System.Collections.Immutable;
using Platform.Core.Ledger;

namespace Games.Poker.Aof;

/// <summary>
/// What a seat did in a hand of All-in or Fold (docs/THIET-KE-POKER-AOF.md §4): the client knows no other move
/// (GameDefine7985.ts:73-80).
/// </summary>
public enum AofAction : byte
{
    /// <summary>Not acted: not yet, or never had to (left alone, or nothing left to answer).</summary>
    None = 0,

    /// <summary>Every chip on the table in.</summary>
    AllIn = 1,

    /// <summary>Out of the hand; what it put in (a blind) stays in the pot.</summary>
    Fold = 2,

    /// <summary>Its time ran out: the machine folded it (A10). A fold in every way that counts money.</summary>
    TimedOut = 3,
}

/// <summary>The two moves a seat to act may make.</summary>
public enum AofMove : byte
{
    AllIn = 1,
    Fold = 2,
}

/// <summary>Why a move was refused. A refusal changes nothing (the client's <c>ep 0047</c>).</summary>
public enum AofRefusal
{
    /// <summary>Nobody acts any more in this hand.</summary>
    Closed = 1,

    /// <summary>The seat was not dealt in.</summary>
    NotInHand = 2,

    /// <summary>Another seat is to act — or this one has already acted.</summary>
    NotYourTurn = 3,
}

/// <summary>A seat during a hand.</summary>
/// <param name="Chips">What it had on the table at the deal: the most it can lose.</param>
/// <param name="Committed">What it has put in: its blind, or all of <paramref name="Chips"/> once it went all in.</param>
public readonly record struct AofSeat(int Seat, long Chips, long Committed, AofAction Action)
{
    /// <summary>It is out of the hand.</summary>
    public bool Folded => Action is AofAction.Fold or AofAction.TimedOut;

    /// <summary>Every chip it had is in — by its all-in, or by a blind that took the last of its chips.</summary>
    public bool IsAllIn => !Folded && Committed == Chips;

    /// <summary>What it still has on the table.</summary>
    public long Remaining => Chips - Committed;
}

/// <summary>
/// What a hand is dealt from: the seats and their chips, the blinds and the button — all decided before a card exists. The
/// positions are Hold'em's (the Poker family's R4–R6, docs/THIET-KE-POKER.md §3): the small blind after the button, the big
/// blind after it; two seats: the button is the small blind. Seats act once each, from the seat after the big blind round to
/// the big blind (two seats: the small blind first).
/// </summary>
public sealed class AofSetup
{
    /// <param name="chips">Every seat dealt in, and none else, with what it has on the table: at least 1.</param>
    /// <param name="smallBlind">The small blind; the big blind is twice it (A5).</param>
    /// <param name="button">The dealer's button: a seat dealt in (<see cref="NextButton"/>).</param>
    public AofSetup(IReadOnlyDictionary<int, long> chips, long smallBlind, int button)
    {
        ArgumentNullException.ThrowIfNull(chips);
        if (smallBlind < 1 || smallBlind > MoneyLimits.MaxAbsoluteAmount / RoundSetup.BigBlindStakes)
        {
            throw new ArgumentOutOfRangeException(nameof(smallBlind), smallBlind, "A small blind is at least 1, and its big blind at most 2^53 - 1.");
        }

        if (chips.Count is < Deal.MinimumPlayers or > Deal.MaximumPlayers)
        {
            throw new ArgumentException($"A hand has {Deal.MinimumPlayers} to {Deal.MaximumPlayers} seats, not {chips.Count}.", nameof(chips));
        }

        foreach (var (seat, amount) in chips)
        {
            if (seat < 0)
            {
                throw new ArgumentException($"Seat {seat} is negative.", nameof(chips));
            }

            if (amount < 1 || amount > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentException($"Seat {seat} has {amount} chips: a seat dealt in has at least 1 and at most 2^53 - 1.", nameof(chips));
            }
        }

        if (!chips.ContainsKey(button))
        {
            throw new ArgumentException($"Seat {button} has the button but was not dealt in.", nameof(button));
        }

        Chips = chips.ToImmutableSortedDictionary();
        SmallBlind = smallBlind;
        Button = button;
        var seats = Chips.Keys.ToArray();
        var buttonAt = Array.IndexOf(seats, button);
        var smallAt = seats.Length == Deal.MinimumPlayers ? buttonAt : (buttonAt + 1) % seats.Length;
        var bigAt = (smallAt + 1) % seats.Length;
        SmallBlindSeat = seats[smallAt];
        BigBlindSeat = seats[bigAt];
        Order = [.. Enumerable.Range(1, seats.Length).Select(i => seats[(bigAt + i) % seats.Length])];
    }

    /// <summary>By ascending seat.</summary>
    public ImmutableSortedDictionary<int, long> Chips { get; }

    public long SmallBlind { get; }

    public long BigBlind => SmallBlind * RoundSetup.BigBlindStakes;

    public int Button { get; }

    public int SmallBlindSeat { get; }

    public int BigBlindSeat { get; }

    /// <summary>The order the seats act in: the seat after the big blind first, the big blind last.</summary>
    public ImmutableArray<int> Order { get; }

    /// <summary>
    /// The button of a table's next hand (R4): the first seat dealt in after the previous button, around the table — whether
    /// that seat was dealt in again or not; at the table's first hand a seat drawn by <paramref name="source"/>.
    /// </summary>
    /// <param name="seats">The seats dealt in.</param>
    public static int NextButton(IReadOnlyCollection<int> seats, int? previousButton, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(seats);
        ArgumentNullException.ThrowIfNull(source);
        var ordered = seats.Order().ToArray();
        if (ordered.Length == 0)
        {
            throw new ArgumentException("No seat is dealt in.", nameof(seats));
        }

        if (previousButton is not { } before)
        {
            return ordered[source.NextBelow(ordered.Length)];
        }

        foreach (var seat in ordered)
        {
            if (seat > before)
            {
                return seat;
            }
        }

        return ordered[0];
    }
}

/// <summary>
/// A hand of All-in or Fold at one moment (docs/THIET-KE-POKER-AOF.md §4.1–4.2). Immutable: a move gives a new hand. The
/// blinds are in from the start; each seat acts at most once, all in or fold; the hand closes when one seat is left in, or
/// when no seat has anything left to decide. It holds no card: the holes and the board are the table's, and only the
/// settlement needs them (<see cref="AofSettlement"/>).
/// </summary>
public sealed class AofHand
{
    private AofHand(AofSetup setup, ImmutableArray<AofSeat> seats)
    {
        Setup = setup;
        Seats = seats;
        TurnSeat = NextToAct(setup, seats);
    }

    public AofSetup Setup { get; }

    /// <summary>Every seat dealt in, ascending.</summary>
    public ImmutableArray<AofSeat> Seats { get; }

    /// <summary>The seat to act; null once the hand is closed.</summary>
    public int? TurnSeat { get; }

    /// <summary>Nobody acts any more: the hand can be settled.</summary>
    public bool IsClosed => TurnSeat is null;

    /// <summary>The seats still in, ascending.</summary>
    public ImmutableArray<int> Contenders => [.. Seats.Where(s => !s.Folded).Select(s => s.Seat)];

    /// <summary>The hands are compared: closed with two seats or more still in. Only then is a board turned.</summary>
    public bool Showdown => IsClosed && Contenders.Length >= Deal.MinimumPlayers;

    /// <summary>Everything put in so far.</summary>
    public long Pot => Seats.Sum(s => s.Committed);

    /// <summary>The blinds posted: the small blind's, then the big blind's — each at most the chips of its seat.</summary>
    public static AofHand Start(AofSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ImmutableArray<AofSeat> seats =
        [
            .. setup.Chips.Select(pair => new AofSeat(pair.Key, pair.Value, Blind(setup, pair.Key, pair.Value), AofAction.None)),
        ];
        return new AofHand(setup, seats);
    }

    /// <summary>The hand as the moves made it, from the setup: what a stored hand is read back as.</summary>
    /// <param name="actions">Each seat that acted and what it did, in the order the moves were made.</param>
    public static AofHand Replay(AofSetup setup, IEnumerable<(int Seat, AofAction Action)> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        var hand = Start(setup);
        foreach (var (seat, action) in actions)
        {
            hand = action switch
            {
                AofAction.AllIn => hand.Act(seat, AofMove.AllIn),
                AofAction.Fold => hand.Act(seat, AofMove.Fold),
                AofAction.TimedOut when hand.TurnSeat == seat => hand.TimeOut(),
                AofAction.TimedOut => throw new InvalidOperationException($"Seat {seat} timed out out of turn."),
                _ => throw new ArgumentException($"Seat {seat} cannot have acted {action}.", nameof(actions)),
            };
        }

        return hand;
    }

    public AofSeat SeatOf(int seat)
    {
        foreach (var s in Seats)
        {
            if (s.Seat == seat)
            {
                return s;
            }
        }

        throw new ArgumentException($"Seat {seat} is not in the hand.", nameof(seat));
    }

    /// <summary>Why <paramref name="seat"/> may not move now; null when it may.</summary>
    public AofRefusal? Check(int seat)
    {
        if (IsClosed)
        {
            return AofRefusal.Closed;
        }

        if (!Seats.Any(s => s.Seat == seat))
        {
            return AofRefusal.NotInHand;
        }

        return TurnSeat == seat ? null : AofRefusal.NotYourTurn;
    }

    /// <summary>The seat to act moves. A refused move throws: <see cref="Check"/> first.</summary>
    public AofHand Act(int seat, AofMove move)
    {
        if (Check(seat) is { } refusal)
        {
            throw new InvalidOperationException($"Seat {seat} may not move: {refusal}.");
        }

        return move switch
        {
            AofMove.AllIn => With(seat, s => s with { Committed = s.Chips, Action = AofAction.AllIn }),
            AofMove.Fold => With(seat, s => s with { Action = AofAction.Fold }),
            _ => throw new ArgumentOutOfRangeException(nameof(move), move, "All in or fold."),
        };
    }

    /// <summary>The seat to act ran out of time: the machine folds it (A10).</summary>
    public AofHand TimeOut()
    {
        if (TurnSeat is not { } seat)
        {
            throw new InvalidOperationException("Nobody is to act: the hand is closed.");
        }

        return With(seat, s => s with { Action = AofAction.TimedOut });
    }

    private AofHand With(int seat, Func<AofSeat, AofSeat> change) =>
        new(Setup, [.. Seats.Select(s => s.Seat == seat ? change(s) : s)]);

    private static long Blind(AofSetup setup, int seat, long chips)
    {
        var blind = seat == setup.BigBlindSeat ? setup.BigBlind : seat == setup.SmallBlindSeat ? setup.SmallBlind : 0;
        return Math.Min(blind, chips);
    }

    // The first seat, in the order of the hand, that has not acted and has something to decide. A seat has nothing to decide
    // when it has no chip left, or when every other seat still in has stopped (all in) at no more than it already put in —
    // nobody could take more from it or give it more. One seat left in: nobody acts.
    private static int? NextToAct(AofSetup setup, ImmutableArray<AofSeat> seats)
    {
        if (seats.Count(s => !s.Folded) < Deal.MinimumPlayers)
        {
            return null;
        }

        foreach (var seat in setup.Order)
        {
            var me = seats.First(s => s.Seat == seat);
            if (me.Action != AofAction.None || me.Remaining == 0)
            {
                continue;
            }

            var others = seats.Where(s => s.Seat != seat && !s.Folded).ToArray();
            var settled = others.All(s => s.IsAllIn) && others.Max(s => s.Committed) <= me.Committed;
            if (!settled)
            {
                return seat;
            }
        }

        return null;
    }
}

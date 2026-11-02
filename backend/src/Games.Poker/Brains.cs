namespace Games.Poker;

/// <summary>
/// The betting both the baseline and the expert do on the share of the pot they reckon (docs/THIET-KE-BOT-GAME-BAI.md §5.6): a hand
/// that takes well over its part of the pot is raised, by more of the pot the surer it is, twice a street at the most; a free look is
/// taken; a bet is followed when the pot pays for the risk.
/// </summary>
internal static class BettingFrame
{
    // The hand's share of the pot against a fair part of it (one in as many seats as are in): raised above the first, by more above the others.
    private const double RaiseAt = 1.25;
    private const double BiggerAt = 1.6;
    private const double BiggestAt = 2.2;

    // Heads up, a fair part is a half and a share of twice that means nothing: what a hand that takes nearly all of the pot is.
    private const double NearlySure = 0.9;

    // How much of the pot after the call a raise puts in above it.
    private const int Half = 50;
    private const int ThreeQuarters = 75;
    private const int Whole = 100;

    // Raises of a seat on one street at the most: two strong hands do not raise each other all in for nothing.
    private const int MostStreetRaises = 2;

    /// <summary>A raise that would put in this share of what the seat could put in is the whole of it: a player does not hold back the rest.</summary>
    private const int CommittedPercent = 60;

    public static Move Bet(SeatMemory memory, double share, double raiseAtPlus = 0)
    {
        var edge = share * memory.SeatsIn;
        if (edge >= RaiseAt + raiseAtPlus && memory.StreetRaises < MostStreetRaises && memory.RaiseRange is { } range)
        {
            var part = share >= NearlySure || edge >= BiggestAt ? Whole : edge >= BiggerAt ? ThreeQuarters : Half;
            return Move.Raise(Sized(memory, part, range));
        }

        if (memory.ToCall == 0)
        {
            return Move.Check;
        }

        return share * (memory.Pot + memory.ToCall) >= memory.ToCall ? Move.Call : Move.Fold;
    }

    /// <summary>
    /// A raise of so many hundredths of the pot after the call: at least two big blinds before the flop and one after it, on the
    /// table's steps of the stake — as the client's slider offers them — and everything when it comes near that anyway.
    /// </summary>
    public static long Sized(SeatMemory memory, int part, RaiseRange range)
    {
        var bigBlind = memory.Stake * RoundSetup.BigBlindStakes;
        var wanted = Math.Max((memory.Pot + memory.ToCall) * part / Whole, memory.IsPreflop ? 2 * bigBlind : bigBlind);
        return InSteps(wanted, memory.Stake, range);
    }

    /// <summary>On the table's steps of the stake, within what the seat may raise; near the most it is the most, which is a step too.</summary>
    public static long InSteps(long extra, long stake, RaiseRange range) =>
        extra >= range.Most * CommittedPercent / 100 ? range.Most : Math.Clamp(extra / stake * stake, range.Least, range.Most);
}

/// <summary>
/// "Mốc" (docs/THIET-KE-BOT-GAME-BAI.md §5.6): bets on how much of the pot its hole takes against hands dealt at random
/// (<see cref="PokerOdds"/>). It reads no player and never bluffs: the baseline the expert must beat.
/// </summary>
public sealed class BaselineBrain : ISeatBrain
{
    /// <summary>The deals of the unseen cards a decision is measured over.</summary>
    public const int Deals = 400;

    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        return BettingFrame.Bet(memory, PokerOdds.Share(memory.Hole, memory.Board, memory.Opponents, Deals, random));
    }
}

/// <summary>
/// "Cao thủ" (docs/THIET-KE-BOT-GAME-BAI.md §5.6): the baseline's way of betting on a share that READS the table. A deal of the unseen
/// cards counts as often as the seats still in would have bet as they did with the holes it gave them: each raise before the flop
/// weighs a hole by its place among all holes (<see cref="HoleStrength.Preflop"/>) cubed, each raise after it by the place of the hand it
/// makes on this board, and a seat that only followed a bet by the place once. A hand is raised less readily with seats yet to act, and
/// when everybody still in has checked to it and few are in, it now and then bets with nothing, at the sizes of a real hand. Every figure is public.
/// </summary>
/// <param name="bluffPercent">The share of those spots, out of 100, in which it bets a hand it would not raise.</param>
public sealed class ExpertBrain(int bluffPercent = ExpertBrain.DefaultBluffPercent) : ISeatBrain
{
    /// <inheritdoc cref="ExpertBrain" path="/param[@name='bluffPercent']"/>
    public const int DefaultBluffPercent = 20;

    /// <summary>The deals of the unseen cards a decision is measured over: more than the baseline's, for the weights thin them out.</summary>
    public const int Deals = 800;

    /// <summary>The power of a hole's place each raise of a seat weighs its deals by.</summary>
    public const double RaiseSharpness = 3;

    /// <summary>The power for a seat that followed a bet without raising.</summary>
    public const double CallSharpness = 1;

    // What each seat yet to act adds to what a hand must be worth to raise.
    private const double PerSeatYetToAct = 0.1;

    // More seats than this in the pot and somebody holds something: no bluff.
    private const int MostSeatsToBluff = 3;

    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        var board = memory.IsPreflop ? null : HoleStrength.ReadBoard(memory.Board, memory.Hole.First, memory.Hole.Second);
        var share = PokerOdds.Share(memory.Hole, memory.Board, memory.Opponents, Deals, random, (opponent, hole) => Weight(opponent, hole, board));
        var move = BettingFrame.Bet(memory, share, PerSeatYetToAct * memory.YetToAct);
        if (move == Move.Check && CheckedToIt(memory) && memory.RaiseRange is { } range && random.NextBelow(100) < bluffPercent)
        {
            return Move.Raise(BettingFrame.Sized(memory, random.NextBelow(2) == 0 ? 50 : 75, range));
        }

        return move;
    }

    /// <summary>How likely a seat that bet as <paramref name="opponent"/> did holds <paramref name="hole"/>, but for a factor every hole shares.</summary>
    internal static double Weight(Opponent opponent, Hole hole, HoleStrength.OnBoard? board)
    {
        var weight = 1.0;
        if (opponent.PreflopRaises > 0)
        {
            weight *= Math.Pow(HoleStrength.Preflop(hole), RaiseSharpness * opponent.PreflopRaises);
        }

        if (opponent.LaterRaises > 0 && board is not null)
        {
            weight *= Math.Pow(board.Of(hole), RaiseSharpness * opponent.LaterRaises);
        }
        else if (opponent.CalledABet && opponent.Raises == 0)
        {
            weight *= Math.Pow(board?.Of(hole) ?? HoleStrength.Preflop(hole), CallSharpness);
        }

        return weight;
    }

    // After the flop nobody has bet on this street, everybody still in has passed, and few are in.
    private static bool CheckedToIt(SeatMemory memory) =>
        !memory.IsPreflop && memory.MaxBet == 0 && memory.SeatsIn <= MostSeatsToBluff && memory.YetToAct == 0;
}

/// <summary>
/// "Mới tập": checks or calls mostly, raises the least now and then, folds one time in four when there is something to call —
/// whatever it holds. The floor every other way of betting is measured against.
/// </summary>
public sealed class NoviceBrain : ISeatBrain
{
    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        var draw = random.NextBelow(8);
        if (draw == 0 && memory.RaiseRange is { } range)
        {
            return Move.Raise(range.Least);
        }

        if (memory.ToCall == 0)
        {
            return Move.Check;
        }

        return draw <= 2 ? Move.Fold : Move.Call;
    }
}

using System.Collections.Immutable;

namespace Games.Phom;

/// <summary>
/// What ONE seat knows of the round it plays, and nothing wider (CLAUDE.md rule 17): its own cards and the cards it ate, and
/// what the whole table sees — its discards on the table, the melds the other seats laid — with the server's own word on
/// what it may do (<c>ssc</c>, <c>cfl</c>), as its client is told. A bot decides from this alone; the game host builds it
/// from the frames the seat receives.
/// </summary>
/// <param name="Hand">The seat's cards now, its eaten cards included.</param>
/// <param name="Eaten">The cards it ate and has not laid: each goes into a meld of its own.</param>
/// <param name="HasLaid">It has laid its melds.</param>
/// <param name="Discards">How many of its discards lie on the table: three at the start of a turn make it its laying turn.</param>
/// <param name="Step">Where it is in its turn: to draw or eat first, or to act.</param>
/// <param name="MayEat">It may eat the last discard now (the client's eat button, <c>ssc</c>).</param>
/// <param name="MayDeclareDry">Its dealt hand is a dry win and it has not moved (<c>cfl</c>).</param>
/// <param name="OthersMelds">The melds the other seats laid: what it may send cards onto.</param>
public sealed record SeatMemory(
    CardSet Hand, CardSet Eaten, bool HasLaid, int Discards, TurnStep Step, bool MayEat, bool MayDeclareDry, ImmutableArray<LaidMeld> OthersMelds)
{
    /// <summary>The turn that starts with three of its discards on the table, before it has laid: the round's rule (<see cref="RoundState.IsLayingTurn"/>).</summary>
    public bool IsLayingTurn => Discards == Deal.TurnsPerSeat - 1 && !HasLaid;

    /// <summary>The whole table as every seat sees it, when the seat followed the round from its deal; null when it does not know it all (a resume, a frame that did not fit).</summary>
    public SeenTable? Table { get; init; }
}

/// <summary>A seat as the whole table sees it: how many cards it holds, the cards it ate and has not laid, its discards on the table, when it laid, whether it has moved.</summary>
/// <param name="Cards">The cards it holds, its eaten cards included.</param>
/// <param name="LaidOrder">The place of its lay among the round's lays, 0 first; null until it lays.</param>
public readonly record struct SeenSeat(int Cards, CardSet Eaten, ImmutableArray<Card> Discards, int? LaidOrder, bool HasActed);

/// <summary>
/// What the whole table sees of a round (docs/THIET-KE-BOT-GAME-BAI.md §5.5) — and of the seat itself, the last move of its
/// turn and the card it drew. Seats are numbered from the seat that sees: 0 itself, then 1, 2… in the order of play — in
/// <see cref="Seats"/>, in the melds, the discard and the eats alike.
/// </summary>
/// <param name="Melds">Every meld laid, sends included, by its number.</param>
/// <param name="Stock">The cards left to draw.</param>
/// <param name="LastDiscard">The last discard, until the seat after its thrower draws or eats: at the start of this seat's turn, the card it may eat.</param>
/// <param name="Eats">Every eat of the round, in order.</param>
/// <param name="LastMove">The seat's last move in this turn; null before its first.</param>
/// <param name="Drawn">The card it drew, when its last move was a draw.</param>
public sealed record SeenTable(
    ImmutableArray<SeenSeat> Seats, ImmutableArray<LaidMeld> Melds, int Stock, (int Seat, Card Card)? LastDiscard, ImmutableArray<Eat> Eats, MoveKind? LastMove, Card? Drawn);

/// <summary>A bot's way of playing Phỏm: from what its seat knows, its move when it is to act. Pure; every random choice from <paramref name="random"/>.</summary>
public interface ISeatBrain
{
    Move Decide(SeatMemory memory, IShuffleSource random);
}

/// <summary>
/// "Mốc" (docs/THIET-KE-BOT-GAME-BAI.md §5.5): the move the rules make for a seat whose time ran out
/// (<see cref="Round.TimeoutMove"/>) — declare a dry win or a winning hand, lay the melds that leave the fewest points in
/// the laying turn, send what extends another seat's meld, throw the highest card left out of a meld — and it eats every
/// discard it may: an eat makes a meld, and its victim pays for it.
/// </summary>
public sealed class BaselineBrain : ISeatBrain
{
    // "Ù" leaves one card over at the most: the card the winner shows instead of throwing (the rules' own reckoning).
    private const int WinningDeadwood = 1;

    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        if (memory.MayDeclareDry)
        {
            return Move.Declare;
        }

        if (memory.Step == TurnStep.Take)
        {
            return memory.MayEat ? Move.Eat : Move.Draw;
        }

        if (!memory.HasLaid && Melds.Tightest(memory.Hand, memory.Eaten) is { } tightest && tightest.Deadwood.Count <= WinningDeadwood)
        {
            return Move.Declare;
        }

        var best = Melds.Best(memory.Hand, memory.Eaten);
        if (memory.IsLayingTurn && best is { Melds.IsEmpty: false })
        {
            return Move.Lay(best.Melded);
        }

        if (memory.HasLaid)
        {
            foreach (var card in Melds.Sendable(memory.OthersMelds, memory.Hand))
            {
                if (Melds.Place(memory.OthersMelds, CardSet.Of(card)) is not null)
                {
                    return Move.Send(CardSet.Of(card));
                }
            }

            return Move.Discard(memory.Hand.Highest);
        }

        return Move.Discard(best is { Deadwood.IsEmpty: false } ? best.Deadwood.Highest : Throwable(memory).Highest);
    }

    // The cards the seat may throw: not an eaten card, nor one an eaten card needs for its meld.
    internal static CardSet Throwable(SeatMemory memory)
    {
        var throwable = CardSet.Empty;
        foreach (var card in memory.Hand.Except(memory.Eaten))
        {
            if (Melds.CanLayEaten(memory.Hand.Without(card), memory.Eaten))
            {
                throwable = throwable.With(card);
            }
        }

        return throwable;
    }
}

/// <summary>
/// "Mới tập": draws — eats half the time it may —, lays what the rules ask it to lay, never sends, and throws a card drawn
/// at random among those it may throw. The floor every other way of playing is measured against.
/// </summary>
public sealed class NoviceBrain : ISeatBrain
{
    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        if (memory.MayDeclareDry)
        {
            return Move.Declare;
        }

        if (memory.Step == TurnStep.Take)
        {
            return memory.MayEat && random.NextBelow(2) == 0 ? Move.Eat : Move.Draw;
        }

        if (memory.IsLayingTurn && Melds.Best(memory.Hand, memory.Eaten) is { Melds.IsEmpty: false } best)
        {
            return Move.Lay(best.Melded);
        }

        var throwable = memory.HasLaid ? memory.Hand : BaselineBrain.Throwable(memory);
        var cards = throwable.ToArray();
        return Move.Discard(cards[random.NextBelow(cards.Length)]);
    }
}

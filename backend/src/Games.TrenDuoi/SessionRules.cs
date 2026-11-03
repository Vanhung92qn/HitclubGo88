namespace Games.TrenDuoi;

/// <summary>How a guess ended.</summary>
public enum GuessResult : short
{
    /// <summary>The new card is on the guessed side: the credit becomes what the guess paid.</summary>
    Won = 1,

    /// <summary>The new card has the same value: nothing changes but the card showing (Q1, approved 2026-11-01).</summary>
    Tied = 2,

    /// <summary>The new card is on the other side: the credit is lost and the session is over.</summary>
    Lost = 3,
}

/// <summary>A session as a guess reads it.</summary>
/// <param name="Current">The card showing.</param>
/// <param name="Credit"><c>crd</c>: what the player holds now.</param>
/// <param name="Aces">The aces collected so far, the first card's included (TrenDuoiGameView.ts:322).</param>
/// <param name="JackpotWon">The jackpot was already won in this session: the client's lamps stop at three, it pays once.</param>
public readonly record struct SessionState(Card Current, long Credit, int Aces, bool JackpotWon);

/// <summary>What a guess made of a session.</summary>
/// <param name="HitJackpot">This card is the third ace of a session that has not won the jackpot.</param>
public readonly record struct GuessOutcome(GuessResult Result, Card Card, long Credit, int Aces, bool HitJackpot)
{
    public bool Ended => Result == GuessResult.Lost;
}

/// <summary>
/// One session of Trên Dưới, pure: a stake, a first card, guesses until the player stops or loses. The numbers on the
/// client's rules image (docs/HOP-DONG-TREN-DUOI.md §10) and the owner's answers to what it leaves out
/// (docs/THIET-KE-TREN-DUOI.md §13).
/// </summary>
public static class SessionRules
{
    /// <summary>The five chips of the client (TrenDuoiGameView.ts:52), and nothing else.</summary>
    public static readonly IReadOnlyList<long> Stakes = [1_000, 10_000, 50_000, 100_000, 500_000];

    /// <summary>The aces of a session that win the jackpot: the client has three lamps (the prefab's <c>mVecAAA</c>).</summary>
    public const int AcesForJackpot = 3;

    public static bool IsStake(long amount) => Stakes.Contains(amount);

    /// <summary>The session as its first card opens it: the stake is the credit.</summary>
    public static SessionState Open(long stake, Card first)
    {
        if (!IsStake(stake))
        {
            throw new ArgumentOutOfRangeException(nameof(stake), stake, "Not one of the client's chips.");
        }

        return new SessionState(first, stake, first.IsAce ? 1 : 0, false);
    }

    /// <summary>
    /// A guess of <paramref name="direction"/> on the session, with <paramref name="card"/> the next card — the one stored
    /// when the card showing was revealed, never drawn here. A guess the client cannot make (up on an ace, down on a two) is
    /// the caller's to refuse before it comes here.
    /// </summary>
    public static GuessOutcome Guess(SessionState state, Direction direction, Card card)
    {
        if (!Paytable.CanGuess(state.Current, direction))
        {
            throw new ArgumentException($"{direction} cannot be guessed on card {state.Current}.", nameof(direction));
        }

        if (card.Value != state.Current.Value && card.Value > state.Current.Value != (direction == Direction.Up))
        {
            // An ace that loses is not collected: the session is over before it counts.
            return new GuessOutcome(GuessResult.Lost, card, 0, state.Aces, false);
        }

        var aces = state.Aces + (card.IsAce ? 1 : 0);
        var hit = !state.JackpotWon && aces >= AcesForJackpot;
        return card.Value == state.Current.Value
            ? new GuessOutcome(GuessResult.Tied, card, state.Credit, aces, hit)
            : new GuessOutcome(GuessResult.Won, card, Paytable.Paid(state.Credit, state.Current, direction), aces, hit);
    }

    /// <summary>
    /// The credit is too high for another guess: what a guess could pay from this card is over <paramref name="ceiling"/>
    /// (the wire's <c>ng</c>: the arrows lock, "LƯỢT MỚI" stays). Keeps every amount within what the client's JavaScript
    /// holds (CLAUDE.md rule 13).
    /// </summary>
    public static bool AtCeiling(long credit, Card card, long ceiling) =>
        Paytable.Paid(credit, card, Direction.Up) > ceiling || Paytable.Paid(credit, card, Direction.Down) > ceiling;

    /// <summary>
    /// The guess the game makes when the time runs out (the rules image: "game sẽ ngẫu nhiên chọn"): one of the guesses
    /// that can be made. Drawn with the next card and stored, so that every attempt of the game's guess makes the same one.
    /// </summary>
    public static Direction AutoDirection(Card card, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!Paytable.CanGuess(card, Direction.Up))
        {
            return Direction.Down;
        }

        if (!Paytable.CanGuess(card, Direction.Down))
        {
            return Direction.Up;
        }

        return source.NextBelow(2) == 0 ? Direction.Down : Direction.Up;
    }

    /// <summary>A share of a stake, in ten-thousandths, floored: what a session adds to its stake's jackpot.</summary>
    public static long Contribution(long stake, int basisPoints) => (long)((Int128)stake * basisPoints / Paytable.FactorScale);
}

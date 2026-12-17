using System.Collections.Immutable;

namespace Platform.GameHost.Tables;

// The admin's levers over a card deal (docs/THIET-KE-CAN-THIEP-GAME-BAI.md, owner's approval of 2026-10-28): NOT one of
// the frozen seams. A game that implements it may have its deals steered — the bias by label and the one-round set
// hand —, by the frame picking ONE of several candidate deals the game itself drew (or, for a named hand it builds,
// built: DrawHolding); a game that does not is dealt the way ITableGame.Deal deals, always. Nothing here sends a card
// anywhere: a candidate lives in the host's memory until it is chosen (its round is played) or dropped (nobody ever
// hears of it).

/// <summary>
/// A game whose deal can be steered: its <see cref="ITableGame.Deal"/> split in two — the cards drawn, then the round made
/// of them — and the cards a seat was dealt judged. <c>Deal(request, random)</c> IS
/// <c>Round(request, Draw(request, random))</c>: a game has one way to deal, and the levers only choose among its deals.
/// </summary>
internal interface ISteerableDeal
{
    /// <summary>
    /// The hands a one-round set hand may name: codes the admin page lists (Liêng <c>triple</c>, Tiến Lên
    /// <c>instant_win</c>…). Lower-case letters and underscores; empty for a game that names none.
    /// </summary>
    ImmutableArray<string> NamedHands { get; }

    /// <summary>
    /// The cards of one deal of <paramref name="request"/>, every random choice drawn from <paramref name="random"/>
    /// exactly as <see cref="ITableGame.Deal"/> draws them. Opaque to the frame: it only hands them back.
    /// </summary>
    object Draw(DealRequest request, IRandomSource random);

    /// <summary>
    /// How strong <paramref name="seat"/>'s cards of <paramref name="drawn"/> are as dealt: larger is stronger, between
    /// the seats of one deal and between two deals of the game. 0 or more, below 2^53. Pure.
    /// </summary>
    long Strength(object drawn, int seat);

    /// <summary>Whether <paramref name="seat"/> was dealt the named hand <paramref name="named"/> (one of <see cref="NamedHands"/>). Pure.</summary>
    bool Holds(object drawn, int seat, string named);

    /// <summary>The round of cards this game drew for the same <paramref name="request"/>: what <see cref="ITableGame.Deal"/> returns for them.</summary>
    ITableRound Round(DealRequest request, object drawn);

    /// <summary>
    /// A deal of <paramref name="request"/> BUILT so that <paramref name="seat"/> holds the named hand <paramref name="named"/>
    /// (one of <see cref="NamedHands"/>), every other card drawn from <paramref name="random"/> as <see cref="Draw"/> draws them.
    /// The frame plays it as it would a drawn deal (<see cref="Round"/>). Asked only for an admin's set hand that names a hand.
    /// Null, the default: the game builds none, and the frame looks for the hand among deals it draws
    /// (<see cref="TableDealer.NamedCandidates"/>). A game builds only a hand too rare for that search to find: Cào Rùa's
    /// J♥ Q♥ K♥, which 20,000 drawn deals miss four times in ten.
    /// </summary>
    object? DrawHolding(DealRequest request, IRandomSource random, int seat, string named) => null;
}

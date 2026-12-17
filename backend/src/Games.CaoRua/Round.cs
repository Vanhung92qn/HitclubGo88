using System.Collections.Immutable;

namespace Games.CaoRua;

/// <summary>Why the rules refused a seat's reveal.</summary>
public enum RevealRefusal
{
    /// <summary>The seat was not dealt in.</summary>
    NotDealt = 1,

    /// <summary>A code is not one of the seat's three cards.</summary>
    NotInHand = 2,
}

/// <summary>
/// A round being played: its deal, and the cards each seat has turned over for the table to see, in the order it did. The
/// round's end is the deal's alone (<see cref="RoundOutcome.Of"/>); what is turned over only decides what everybody is shown.
/// <para>It holds every hand: it stays where the round stays, never on a wire.</para>
/// </summary>
public sealed class RoundState
{
    internal RoundState(Deal deal, ImmutableDictionary<int, ImmutableArray<Card>> revealed)
    {
        Deal = deal;
        Revealed = revealed;
    }

    public Deal Deal { get; }

    /// <summary>Every dealt seat's cards turned over, in the order it turned them.</summary>
    public ImmutableDictionary<int, ImmutableArray<Card>> Revealed { get; }

    /// <summary>Every dealt seat has turned its three cards over.</summary>
    public bool AllRevealed => Revealed.Values.All(cards => cards.Length == Deal.HandSize);

    public ImmutableArray<Card> RevealedOf(int seat) =>
        Revealed.TryGetValue(seat, out var cards) ? cards : throw new ArgumentException($"Seat {seat} is not in the round.", nameof(seat));
}

/// <summary>What a reveal did: the round after it, and the cards it turned over that nobody had seen — none when it turned nothing new.</summary>
public readonly record struct RevealResult(RoundState State, ImmutableArray<Card> Turned, RevealRefusal? Refusal);

/// <summary>
/// The round's one move (docs/cong/go88/HOP-DONG-CAO-RUA.md §7.2): a seat turns some of its own cards over. The codes it names must
/// all be its own cards, or nothing is turned; those it turned before are passed over; what is left is turned, in the order named
/// — and is all the table is told.
/// </summary>
public static class Round
{
    public static RoundState Start(Deal deal)
    {
        ArgumentNullException.ThrowIfNull(deal);
        return new RoundState(deal, deal.Hands.ToImmutableDictionary(hand => hand.Seat, _ => ImmutableArray<Card>.Empty));
    }

    public static RevealResult Reveal(RoundState state, int seat, IReadOnlyList<int> codes)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(codes);
        if (!state.Revealed.TryGetValue(seat, out var before))
        {
            return new RevealResult(state, [], RevealRefusal.NotDealt);
        }

        var hand = state.Deal.HandOf(seat);
        if (codes.Any(code => !hand.Any(card => card.Code == code)))
        {
            return new RevealResult(state, [], RevealRefusal.NotInHand);
        }

        var turned = codes.Distinct().Select(code => new Card(code)).Where(card => !before.Contains(card)).ToImmutableArray();
        return turned.IsEmpty
            ? new RevealResult(state, [], null)
            : new RevealResult(new RoundState(state.Deal, state.Revealed.SetItem(seat, before.AddRange(turned))), turned, null);
    }
}

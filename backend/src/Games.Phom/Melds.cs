using System.Collections.Immutable;

namespace Games.Phom;

/// <summary>A meld on the table: its number, the seat that laid it, and its cards as they are now (sends add to them).</summary>
/// <param name="Id">
/// The client's <c>meid</c>: one number per meld of a round, from 1 up, never reused — a send names the meld it goes to by
/// it, whoever laid it (AlonePhomFullScreenGameView.ts:1860-1872).
/// </param>
public sealed record LaidMeld(int Id, int Seat, Meld Meld);

/// <summary>One card sent ("gửi") onto the meld <paramref name="MeldId"/>.</summary>
public readonly record struct SentCard(int MeldId, Card Card);

/// <summary>
/// A hand arranged: melds that share no card, and the cards left over ("bài rác"), whose points are what the hand costs
/// at the end of a round.
/// </summary>
public sealed record Arrangement(ImmutableArray<Meld> Melds, CardSet Deadwood)
{
    /// <summary>Every card in a meld.</summary>
    public CardSet Melded => Melds.Aggregate(CardSet.Empty, (all, meld) => all.Union(meld.Cards));
}

/// <summary>
/// The searches over a hand the rules need. Every one honours the eaten cards ("cây ăn"): an eaten card stays in the
/// hand until it is laid, it must be laid in a meld, and two eaten cards are never in one meld. A hand is at most ten
/// cards, so each search looks at every arrangement there is — no heuristic decides a rule.
/// </summary>
public static class Melds
{
    /// <summary>
    /// The arrangement that leaves the fewest points over — what the server lays for a seat that asks it to, or whose time
    /// ran out — with every eaten card in a meld of its own. Equal points: the fewer cards over; then the first found.
    /// Null when the eaten cards cannot all be laid.
    /// </summary>
    public static Arrangement? Best(CardSet hand, CardSet eaten) =>
        new Search(hand, eaten, deadwoodAllowed: true, byPoints: true).Run();

    /// <summary>The arrangement that leaves the fewest CARDS over (then the fewest points): what "ù" asks of a hand.</summary>
    public static Arrangement? Tightest(CardSet hand, CardSet eaten) =>
        new Search(hand, eaten, deadwoodAllowed: true, byPoints: false).Run();

    /// <summary>Whether the eaten cards can still all be laid, each in a meld of its own, from this hand.</summary>
    public static bool CanLayEaten(CardSet hand, CardSet eaten) => Best(hand, eaten) is not null;

    /// <summary>
    /// The cards split into melds with NOTHING left over, each eaten card among them in a meld of its own — what a seat
    /// lays ("hạ"). Null when there is no such split.
    /// </summary>
    public static ImmutableArray<Meld>? Partition(CardSet cards, CardSet eaten) =>
        new Search(cards, eaten, deadwoodAllowed: false, byPoints: true).Run()?.Melds;

    /// <summary>
    /// A "cạ": two cards that a third would make a meld of — a pair of one face, or two cards of one suit whose faces are
    /// one or two apart.
    /// </summary>
    public static bool HasPartialMeld(CardSet hand)
    {
        Card? previous = null;
        foreach (var card in hand)
        {
            if (previous is { } before && before.Face == card.Face)
            {
                return true;
            }

            previous = card;
        }

        foreach (var card in hand)
        {
            foreach (var other in hand)
            {
                if (other > card && other.Suit == card.Suit && other.Face - card.Face <= 2)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// "Ù khan" (owner decision 2026-10-26): the hand as dealt has no meld and no <see cref="HasPartialMeld">cạ</see>.
    /// </summary>
    public static bool IsDryWin(CardSet hand) => !HasPartialMeld(hand);

    /// <summary>
    /// Where the cards go when they are sent ("gửi") onto the melds on the table — each card onto a meld it extends, one
    /// after the other, so two cards may extend one run (6 then 7 onto 3-4-5). Every card must find a place; null when
    /// they cannot all be placed. Of the ways that place them all, the first in the order of the cards, then of the melds.
    /// </summary>
    public static ImmutableArray<SentCard>? Place(IReadOnlyList<LaidMeld> targets, CardSet cards)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var current = targets.Select(target => target.Meld).ToArray();
        var placed = new List<SentCard>(cards.Count);
        var failed = new HashSet<string>(StringComparer.Ordinal);
        return Place(targets, current, cards, placed, failed) ? [.. placed] : null;
    }

    /// <summary>
    /// The cards of the hand a seat could send onto the melds on the table, all at once — what the client offers to send
    /// (<c>sAMC</c>). Always leaves a card in the hand to throw: a seat ends its turn with a discard.
    /// </summary>
    public static CardSet Sendable(IReadOnlyList<LaidMeld> targets, CardSet hand)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var sendable = CardSet.Empty;
        bool grew;
        do
        {
            grew = false;
            foreach (var card in hand.Except(sendable))
            {
                if (sendable.Count + 1 < hand.Count && Place(targets, sendable.With(card)) is not null)
                {
                    sendable = sendable.With(card);
                    grew = true;
                }
            }
        }
        while (grew);

        return sendable;
    }

    private static bool Place(IReadOnlyList<LaidMeld> targets, Meld[] current, CardSet left, List<SentCard> placed, HashSet<string> failed)
    {
        if (left.IsEmpty)
        {
            return true;
        }

        var key = string.Join(',', current.Select(meld => meld.Cards.Bits)) + "|" + left.Bits;
        if (failed.Contains(key))
        {
            return false;
        }

        foreach (var card in left)
        {
            for (var i = 0; i < current.Length; i++)
            {
                if (current[i].Extend(card) is not { } extended)
                {
                    continue;
                }

                var before = current[i];
                current[i] = extended;
                placed.Add(new SentCard(targets[i].Id, card));
                if (Place(targets, current, left.Without(card), placed, failed))
                {
                    return true;
                }

                placed.RemoveAt(placed.Count - 1);
                current[i] = before;
            }
        }

        failed.Add(key);
        return false;
    }

    // A walk over every split of a hand into melds and cards left over: the lowest card not yet placed is either left over
    // or the lowest card of a meld made of cards not yet placed - so every split is met exactly once.
    private sealed class Search
    {
        private readonly CardSet _eaten;
        private readonly bool _deadwoodAllowed;
        private readonly bool _byPoints;
        private readonly List<Meld>[] _byLowest = new List<Meld>[Card.DeckSize];
        private readonly CardSet _hand;
        private readonly Stack<Meld> _chosen = new();
        private (int First, int Second)? _bestKey;
        private Arrangement? _best;

        public Search(CardSet hand, CardSet eaten, bool deadwoodAllowed, bool byPoints)
        {
            if (!hand.ContainsAll(eaten))
            {
                throw new ArgumentException("The eaten cards are cards of the hand.", nameof(eaten));
            }

            _hand = hand;
            _eaten = eaten;
            _deadwoodAllowed = deadwoodAllowed;
            _byPoints = byPoints;
            foreach (var meld in Meld.AllIn(hand))
            {
                if (meld.Cards.Intersect(eaten).Count <= 1)
                {
                    (_byLowest[meld.Cards.Lowest.Code] ??= []).Add(meld);
                }
            }
        }

        public Arrangement? Run()
        {
            Walk(_hand, CardSet.Empty);
            return _best;
        }

        private void Walk(CardSet free, CardSet deadwood)
        {
            // What is left over only grows down a walk: once it is no better than the best found, nothing below can be.
            var key = Key(deadwood);
            if (_bestKey is { } best && key.CompareTo(best) >= 0)
            {
                return;
            }

            if (free.IsEmpty)
            {
                _bestKey = key;
                _best = new Arrangement([.. Enumerable.Reverse(_chosen)], deadwood);
                return;
            }

            var card = free.Lowest;
            if (_byLowest[card.Code] is { } melds)
            {
                foreach (var meld in melds)
                {
                    if (free.ContainsAll(meld.Cards))
                    {
                        _chosen.Push(meld);
                        Walk(free.Except(meld.Cards), deadwood);
                        _chosen.Pop();
                    }
                }
            }

            if (_deadwoodAllowed && !_eaten.Contains(card))
            {
                Walk(free.Without(card), deadwood.With(card));
            }
        }

        private (int First, int Second) Key(CardSet deadwood) =>
            _byPoints ? (deadwood.Points, deadwood.Count) : (deadwood.Count, deadwood.Points);
    }
}

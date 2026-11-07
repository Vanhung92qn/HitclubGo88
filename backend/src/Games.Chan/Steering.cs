using System.Collections.Immutable;

namespace Games.Chan;

/// <summary>
/// Which seats the stock feeds and which it starves (docs/THIET-KE-CHAN.md §15.2, owner-approved 2026-11-07) — part of a steered round's
/// setup and deterministic, so a replay draws the same cards. A draw takes the first stock card a fed seat wins on and no starved seat
/// does; failing that, the first no starved seat wins on; failing that, one the fewest starved seats win on — any card of the stock: one
/// always stays (a stock of one is a draw), whichever it is. The cards passed over go to the bottom (<see cref="Round"/>'s draw): the stock the call phase
/// opens (<c>nc</c>) then reads as dealt, the cards a starved seat waited on deep in it. "Wins on" is the very test the rules open a win
/// window with (<see cref="HandShape.IsWin"/>; a flagged seat never wins). Nobody sees the stock's order before it — only its count and
/// each card as it is drawn — so taking the i-th card is invisible.
/// </summary>
public sealed record StockPolicy(ImmutableArray<int> Fed, ImmutableArray<int> Starved)
{
    public static StockPolicy None { get; } = new([], []);

    public bool IsNone => Fed.IsDefaultOrEmpty && Starved.IsDefaultOrEmpty;

    /// <summary>
    /// The index in the stock of the card a draw takes now: the one that lets the fewest starved seats win; among those, one a fed seat
    /// wins on; then the topmost. With no policy, the top card.
    /// </summary>
    public int Pick(Round round)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (IsNone)
        {
            return 0;
        }

        var fed = WinningFaces(round, Fed);
        var starved = Starved.IsDefaultOrEmpty ? [] : Starved.Select(seat => WinningFaces(round, [seat])).ToArray();
        var best = 0;
        var bestKey = int.MaxValue;
        for (var index = 0; index < round.Stock.Length; index++)
        {
            var face = round.Stock[index].Face;
            var key = (starved.Count(faces => faces.Contains(face)) * 2) + (fed.Contains(face) ? 0 : 1);
            if (key < bestKey)
            {
                best = index;
                bestKey = key;
            }
        }

        return best;
    }

    /// <summary>The faces one more card of which makes one of <paramref name="seats"/> win (none for a flagged seat).</summary>
    public static IReadOnlySet<Face> WinningFaces(Round round, ImmutableArray<int> seats)
    {
        ArgumentNullException.ThrowIfNull(round);
        var faces = new HashSet<Face>();
        if (seats.IsDefaultOrEmpty)
        {
            return faces;
        }

        foreach (var seat in seats)
        {
            var state = round.Seats[seat];
            if (state.Flagged)
            {
                continue;
            }

            var hand = state.Hand.Select(card => card.Face).ToArray();
            for (var value = 0; value < Face.Count; value++)
            {
                // A face the hand holds four of has no fifth card.
                var face = new Face(value);
                if (hand.Count(held => held == face) < Card.CopiesPerFace && HandShape.IsWin(state.LaidPairs, hand.Append(face)))
                {
                    faces.Add(face);
                }
            }
        }

        return faces;
    }

    /// <summary>Whether the policy names seats of a table of <paramref name="seats"/>, none both fed and starved.</summary>
    public bool Fits(int seats) =>
        IsNone
        || (Fed.All(seat => seat >= 0 && seat < seats) && Starved.All(seat => seat >= 0 && seat < seats)
            && Fed.Distinct().Count() == Fed.Length && Starved.Distinct().Count() == Starved.Length && !Fed.Intersect(Starved).Any());
}

/// <summary>
/// The deal a lever chooses at the dealer's flip (docs/THIET-KE-CHAN.md §15.2–15.3): nobody has seen a card before it — the groups
/// lie face down until the flip turns the dealer card — so the 100 cards may be chosen again there, the drawer's stock and flip groups
/// kept. Candidates are dealt by the rules themselves (<see cref="Dealt"/>), so a chosen deck deals exactly what it was chosen for.
/// </summary>
public static class DealSteering
{
    /// <summary>The candidate deals a bias, a strongest or a weakest hand is chosen among.</summary>
    public const int Candidates = 64;

    /// <summary>The tries at building a heaven win (each one nearly always succeeds).</summary>
    public const int HeavenAttempts = 200;

    /// <summary>
    /// A hand's strength: the most pairs it makes, then its same pairs (×16). Same pairs first make the most pairs: in a rank, T cards
    /// give ⌊T/2⌋ pairs either way, and the Chi Chi only pairs with itself.
    /// </summary>
    public static int Strength(IEnumerable<Card> hand)
    {
        ArgumentNullException.ThrowIfNull(hand);
        var counts = new int[Face.Count];
        foreach (var card in hand)
        {
            counts[card.Face.Value]++;
        }

        var same = counts.Sum(count => count / 2);
        var pairs = counts[Face.ChiChiValue] / 2;
        for (var rank = Face.LowestRank; rank <= Face.HighestRank; rank++)
        {
            pairs += Enum.GetValues<Suit>().Sum(suit => counts[Face.Of(rank, suit).Value]) / 2;
        }

        return (pairs * 16) + same;
    }

    /// <summary>The round right after the deal of <paramref name="setup"/>, the drawer having chosen these groups.</summary>
    public static Round Dealt(RoundSetup setup, int stockGroup, int flipGroup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        var round = Round.Start(setup, 0).Round;
        var stock = Round.Apply(round, setup.Drawer, new Move.ChooseStock(stockGroup), 0);
        var flip = Round.Apply(stock.Round, setup.Drawer, new Move.ChooseFlip(flipGroup), 0);
        if (!stock.Accepted || !flip.Accepted || flip.Round.Stage != Stage.Dealt)
        {
            throw new ArgumentException($"Groups {stockGroup} and {flipGroup} do not deal.", nameof(flipGroup));
        }

        return flip.Round;
    }

    /// <summary>
    /// The candidate whose seats' strengths agree best with <paramref name="ranks"/> (one per seat: a higher rank, a stronger hand) —
    /// for every two seats of different ranks, +1 when the higher one holds the stronger hand, −1 when the weaker. Null when every seat
    /// has the same rank: there is nothing to steer.
    /// </summary>
    public static ImmutableArray<Card>? Bias(RoundSetup setup, int stockGroup, int flipGroup, IReadOnlyList<int> ranks, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(ranks);
        if (ranks.Count != setup.Seats || ranks.Distinct().Count() < 2)
        {
            return null;
        }

        return Best(setup, stockGroup, flipGroup, random, strengths =>
        {
            var agreement = 0;
            for (var a = 0; a < ranks.Count; a++)
            {
                for (var b = a + 1; b < ranks.Count; b++)
                {
                    agreement += Math.Sign(ranks[a] - ranks[b]) * Math.Sign(strengths[a] - strengths[b]);
                }
            }

            return agreement;
        });
    }

    /// <summary>The candidate giving <paramref name="target"/> the strongest hand against the best of the others.</summary>
    public static ImmutableArray<Card> Strongest(RoundSetup setup, int stockGroup, int flipGroup, int target, IRandomSource random) =>
        Best(setup, stockGroup, flipGroup, random, strengths => (strengths[target] * 1024) + (strengths[target] - Others(strengths, target).Max()));

    /// <summary>The candidate giving <paramref name="target"/> the weakest hand against the best of the others.</summary>
    public static ImmutableArray<Card> Weakest(RoundSetup setup, int stockGroup, int flipGroup, int target, IRandomSource random) =>
        Best(setup, stockGroup, flipGroup, random, strengths => (-strengths[target] * 1024) + (Others(strengths, target).Max() - strengths[target]));

    /// <summary>
    /// A deck that makes <paramref name="target"/> the dealer with twenty cards that win as dealt (Thiên Ù): ten pairs, six same pairs
    /// or more, built at random; the dealer card is one of them whose rank counts from the drawer to the target, on top of the flip group,
    /// the twentieth on top of the stock (the dealer's extra card); the other 80 cards shuffled into the rest. Checked by dealing it with
    /// the rules; null if no try passed.
    /// </summary>
    public static ImmutableArray<Card>? HeavenWin(RoundSetup setup, int stockGroup, int flipGroup, int target, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(random);
        var offset = ((target - setup.Drawer) % setup.Seats + setup.Seats) % setup.Seats;
        for (var attempt = 0; attempt < HeavenAttempts; attempt++)
        {
            var hand = WinningHand(random);
            var dealerCards = hand.Where(card => (card.Face.Rank - 1) % setup.Seats == offset).ToList();
            if (dealerCards.Count == 0)
            {
                continue;
            }

            var flipped = dealerCards[random.NextBelow(dealerCards.Count)];
            var rest = Shuffled(hand.Where(card => card != flipped), random);
            var others = new Queue<Card>(Shuffled(Card.Deck.Except(hand), random));
            var deck = new Card?[Card.DeckSize];
            var flipAt = (flipGroup - 1) * RoundSetup.GroupSize;
            deck[flipAt] = flipped;
            for (var i = 0; i < RoundSetup.GroupSize - 1; i++)
            {
                deck[flipAt + 1 + i] = rest[i];
            }

            deck[(stockGroup - 1) * RoundSetup.GroupSize] = rest[^1];
            for (var i = 0; i < deck.Length; i++)
            {
                deck[i] ??= others.Dequeue();
            }

            ImmutableArray<Card> built = [.. deck.Select(card => card!.Value)];
            var dealt = Dealt(setup with { Deck = built }, stockGroup, flipGroup);
            if (dealt.Dealer == target && HandShape.IsWin(LaidPairs.None, dealt.Seats[target].Hand.Select(card => card.Face)))
            {
                return built;
            }
        }

        return null;
    }

    /// <summary>Twenty cards in ten pairs, six to ten of them same pairs, the rest rank pairs (not the Chi Chi), drawn at random.</summary>
    private static List<Card> WinningHand(IRandomSource random)
    {
        var left = Enumerable.Repeat(Card.CopiesPerFace, Face.Count).ToArray();
        var faces = new List<Face>();
        var same = HandShape.SamePairsToWin + random.NextBelow(HandShape.PairsToWin - HandShape.SamePairsToWin + 1);
        for (var i = 0; i < same; i++)
        {
            var open = Enumerable.Range(0, Face.Count).Where(value => left[value] >= 2).ToList();
            var face = open[random.NextBelow(open.Count)];
            left[face] -= 2;
            faces.Add(new Face(face));
            faces.Add(new Face(face));
        }

        for (var i = same; i < HandShape.PairsToWin; i++)
        {
            var open = new List<(int A, int B)>();
            for (var a = 0; a < Face.ChiChiValue; a++)
            {
                for (var b = a + 1; b < Face.ChiChiValue; b++)
                {
                    if (left[a] > 0 && left[b] > 0 && new Face(a).MakesRankPairWith(new Face(b)))
                    {
                        open.Add((a, b));
                    }
                }
            }

            var (first, second) = open[random.NextBelow(open.Count)];
            left[first]--;
            left[second]--;
            faces.Add(new Face(first));
            faces.Add(new Face(second));
        }

        // Concrete cards: for each face, distinct copies at random.
        var cards = new List<Card>();
        foreach (var group in faces.GroupBy(face => face))
        {
            var copies = Shuffled(Enumerable.Range(0, Card.CopiesPerFace), random);
            cards.AddRange(copies.Take(group.Count()).Select(copy => Card.Of(group.Key, copy)));
        }

        return cards;
    }

    private static ImmutableArray<Card> Best(RoundSetup setup, int stockGroup, int flipGroup, IRandomSource random, Func<int[], int> score)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(random);
        ImmutableArray<Card> best = [];
        var bestScore = int.MinValue;
        for (var candidate = 0; candidate < Candidates; candidate++)
        {
            var deck = Shuffle.Deck(random);
            var dealt = Dealt(setup with { Deck = deck }, stockGroup, flipGroup);
            var value = score([.. dealt.Seats.Select(seat => Strength(seat.Hand))]);
            if (value > bestScore)
            {
                best = deck;
                bestScore = value;
            }
        }

        return best;
    }

    private static IEnumerable<int> Others(int[] strengths, int target) => strengths.Where((_, seat) => seat != target);

    private static T[] Shuffled<T>(IEnumerable<T> items, IRandomSource random)
    {
        var array = items.ToArray();
        for (var i = array.Length - 1; i > 0; i--)
        {
            var j = random.NextBelow(i + 1);
            (array[i], array[j]) = (array[j], array[i]);
        }

        return array;
    }
}

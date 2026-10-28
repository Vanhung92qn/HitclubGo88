using System.Security.Cryptography;

namespace Games.RongHo;

/// <summary>
/// The shoe: <see cref="Decks"/> decks, reshuffled for every round — no shoe state carries from one round to the next (the
/// client has no "new shoe" event, and independent rounds keep the odds exact: docs/THIET-KE-RONG-HO.md §3.1). A deal is an
/// ordered pair of two different cards of the 416: the Dragon's, then the Tiger's, every pair equally likely.
/// </summary>
public static class Shoe
{
    public const int Decks = 8;

    /// <summary>The cards in the shoe: 416.</summary>
    public const int Size = Decks * Card.Kinds;

    /// <summary>Every ordered pair of two different cards of the shoe: 416 × 415 = 172,640 deals.</summary>
    public const int Deals = Size * (Size - 1);

    private static readonly int[] KindWeights = WeighKinds();

    /// <summary>One deal from <paramref name="source"/>: two different positions of the shoe, the Dragon's first.</summary>
    public static Coup Deal(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var dragon = source.NextBelow(Size);
        var tiger = source.NextBelow(Size - 1);
        if (tiger >= dragon)
        {
            // Skip the Dragon's own card: the Tiger draws from the other 415.
            tiger++;
        }

        return new Coup(CardAt(dragon), CardAt(tiger));
    }

    /// <summary>
    /// One deal of <paramref name="kind"/> from <paramref name="source"/>, every physical deal of that kind equally likely —
    /// what a forced result (auto-lose, the admin's set result) deals, so it looks like any other deal of its kind. One draw,
    /// no retry loop: the draw picks a deal among the kind's <see cref="DealsOf"/> by walking the 52 × 52 card pairs.
    /// </summary>
    public static Coup DealOf(CoupKind kind, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return DealAt(kind, source.NextBelow(DealsOf(kind)));
    }

    /// <summary>
    /// One deal among every physical deal of <paramref name="kinds"/> together, from <paramref name="source"/>: each kind as
    /// often as the shoe deals it, not each kind alike — what auto-lose's best kinds and a jackpot's side (Rồng: black or red)
    /// deal. One draw over the union, kind by kind in the order given, each its <see cref="DealsOf"/> wide.
    /// </summary>
    public static Coup DealOfAny(IReadOnlyList<CoupKind> kinds, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfZero(kinds.Count);
        var left = source.NextBelow(kinds.Sum(DealsOf));
        foreach (var kind in kinds)
        {
            if (left < DealsOf(kind))
            {
                return DealAt(kind, left);
            }

            left -= DealsOf(kind);
        }

        throw new InvalidOperationException("The draw over the kinds' deals fell outside them.");
    }

    /// <summary>
    /// The deal of <paramref name="kind"/> at <paramref name="index"/> among its <see cref="DealsOf"/>, in the walk's order
    /// (the 52 × 52 card pairs, each as often as the shoe holds it): what <see cref="DealOf"/> and auto-lose's draw over several
    /// kinds land on.
    /// </summary>
    public static Coup DealAt(CoupKind kind, int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, DealsOf(kind));
        var left = index;
        for (var dragon = 0; dragon < Card.Kinds; dragon++)
        {
            for (var tiger = 0; tiger < Card.Kinds; tiger++)
            {
                var coup = new Coup(Card.OfKind(dragon), Card.OfKind(tiger));
                if (coup.Kind != kind)
                {
                    continue;
                }

                var weight = Weight(dragon, tiger);
                if (left < weight)
                {
                    return coup;
                }

                left -= weight;
            }
        }

        throw new InvalidOperationException($"The walk over {kind}'s deals ended without a deal: the weights are wrong.");
    }

    /// <summary>How many of the 172,640 deals are of <paramref name="kind"/>.</summary>
    public static int DealsOf(CoupKind kind) =>
        Enum.IsDefined(kind) ? KindWeights[(int)kind] : throw new ArgumentOutOfRangeException(nameof(kind), kind, "An undefined coup kind.");

    /// <summary>
    /// How many deals give the Dragon a card of kind <paramref name="dragonKind"/> and the Tiger one of kind
    /// <paramref name="tigerKind"/>: 8 × 8, or 8 × 7 when both are the same card (the shoe holds 8 of each).
    /// </summary>
    public static int Weight(int dragonKind, int tigerKind) =>
        dragonKind == tigerKind ? Decks * (Decks - 1) : Decks * Decks;

    /// <summary>The card at <paramref name="position"/> of the shoe: the 52 kinds, eight times over.</summary>
    private static Card CardAt(int position) => Card.OfKind(position % Card.Kinds);

    private static int[] WeighKinds()
    {
        var weights = new int[Enum.GetValues<CoupKind>().Length];
        for (var dragon = 0; dragon < Card.Kinds; dragon++)
        {
            for (var tiger = 0; tiger < Card.Kinds; tiger++)
            {
                weights[(int)Coup.KindOf(Card.OfKind(dragon), Card.OfKind(tiger))] += Weight(dragon, tiger);
            }
        }

        return weights;
    }
}

/// <summary>Where every random choice of a round comes from: injected, so the rules hold no randomness of their own and tests
/// can script the draws.</summary>
public interface IRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by
/// rejection, so every value is exactly equally likely — no modulo bias.
/// </summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}

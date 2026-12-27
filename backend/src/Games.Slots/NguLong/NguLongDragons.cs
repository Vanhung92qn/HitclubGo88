namespace Games.Slots.NguLong;

/// <summary>
/// One of the free game's dragons (Sprites/_2/Info_page5.png): how many free spins it gives, and the multipliers its wild
/// carries, each with its weight. The player picks one when the free game opens and again at every retrigger, so no dragon may
/// be worth more than another: the weights are chosen so that every option pays the same share of the stake over a whole free
/// game, retriggers counted (docs/cong/go88/THIET-KE-SLOT-NGU-LONG.md §6).
/// </summary>
/// <param name="Option">What the client sends as <c>fo</c>'s argument and shows as <c>extend.fgoi</c>: 1 to 7, left to right.</param>
/// <param name="Name">The dragon's name on the option screen.</param>
/// <param name="Spins">The free spins it gives; 0 for the mystery dragon, which gives another's.</param>
/// <param name="Multipliers">Each multiplier its wild may carry, with its weight; empty for the mystery dragon.</param>
public sealed record NguLongDragon(int Option, string Name, int Spins, IReadOnlyList<(int Multiplier, int Weight)> Multipliers)
{
    /// <summary>The multiplier this dragon's wild carries on one free spin.</summary>
    public int DrawMultiplier(IRandomSource random) => NguLongDragons.Pick(Multipliers, random);
}

/// <summary>
/// The seven dragons of Ngũ Long's free game, in the order the client draws their buttons (Info_page5.png). The fourth, Tử Long,
/// is the mystery dragon: it gives one of the other six, drawn when the player picks it.
/// </summary>
public static class NguLongDragons
{
    /// <summary>Tử Long, the mystery dragon (Info_page5.png, "Rồng Bí Ẩn"): one of the other six, drawn for the player.</summary>
    public const int Mystery = 4;

    /// <summary>The seven options, by their key. Weights are in parts of a thousand.</summary>
    public static IReadOnlyList<NguLongDragon> All { get; } =
    [
        new(1, "Ngân Long", 25, [(2, 51), (3, 191), (5, 758)]),
        new(2, "Hỏa Long", 20, [(3, 51), (5, 633), (8, 316)]),
        new(3, "Hắc Long", 15, [(5, 50), (8, 801), (10, 149)]),
        new(Mystery, "Tử Long", 0, []),
        new(5, "Thanh Long", 13, [(8, 345), (10, 604), (15, 51)]),
        new(6, "Kim Long", 10, [(10, 599), (15, 351), (30, 50)]),
        new(7, "Lục Long", 6, [(15, 570), (30, 379), (40, 51)]),
    ];

    /// <summary>The six dragons the mystery one draws from.</summary>
    public static IReadOnlyList<NguLongDragon> Plain { get; } = [.. All.Where(dragon => dragon.Option != Mystery)];

    /// <summary>The dragon of an option; null for a number that names none.</summary>
    public static NguLongDragon? Of(int option) => All.FirstOrDefault(dragon => dragon.Option == option);

    /// <summary>
    /// The dragon a pick gives: the one picked, or — for the mystery dragon — one of the other six, each equally likely. What the
    /// client shows as <c>extend.fgoi</c> is this one, so a mystery pick shows the dragon it drew.
    /// </summary>
    public static NguLongDragon? Picked(int option, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Of(option) is not { } dragon ? null
            : dragon.Option == Mystery ? Plain[random.NextBelow(Plain.Count)]
            : dragon;
    }

    /// <summary>One entry of a weighted table, each weight its share of the whole.</summary>
    internal static int Pick(IReadOnlyList<(int Multiplier, int Weight)> weights, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(weights);
        ArgumentNullException.ThrowIfNull(random);
        if (weights.Count == 0 || weights.Any(entry => entry.Weight < 1))
        {
            throw new ArgumentException("A weighted table has at least one entry, each of weight 1 or more.", nameof(weights));
        }

        var draw = random.NextBelow(weights.Sum(entry => entry.Weight));
        foreach (var (multiplier, weight) in weights)
        {
            if (draw < weight)
            {
                return multiplier;
            }

            draw -= weight;
        }

        throw new InvalidOperationException("A weighted table that drew past its own total.");
    }
}

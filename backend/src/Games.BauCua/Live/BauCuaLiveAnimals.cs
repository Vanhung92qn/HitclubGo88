namespace Games.BauCua.Live;

/// <summary>
/// The six animals as the live table's wire names them, and as the live money layer stores a bet on them (docs/HOP-DONG-BAU-CUA-LIVE.md
/// §4). The C5 page spells each animal in lower case and compares it exactly (c5-baucua-livestream r000/C5BCLDataManager.ts:48-55;
/// <c>parseStringToResult</c> is the identity, r007/C5BCLHelper.ts:23-25): <c>deer</c>, <c>gourd</c>, <c>chicken</c> (the
/// <see cref="Animal.Rooster"/>), <c>fish</c>, <c>crab</c>, <c>shrimp</c> — the family's <see cref="Animal"/> order. A gate of the money
/// layer is 1..999, so an animal's gate is its <see cref="Animal"/> value plus one. Pure.
/// </summary>
public static class BauCuaLiveAnimals
{
    /// <summary>The longest result the Dealer can give: three of the longest name and two dashes.</summary>
    public const int MostResultLength = 23;

    /// <summary>Every animal, in the family's order (index = <see cref="Animal"/> value).</summary>
    public static IReadOnlyList<Animal> All { get; } = BauCua.Gates.All;

    /// <summary>Each animal's wire name, by <see cref="Animal"/> value.</summary>
    public static IReadOnlyList<string> WireNames { get; } = ["deer", "gourd", "chicken", "fish", "crab", "shrimp"];

    /// <summary>Each animal's Vietnamese name, as the page shows it (r007/C5BCLHelper.ts:27-42), by <see cref="Animal"/> value.</summary>
    public static IReadOnlyList<string> Words { get; } = ["Nai", "Bầu", "Gà", "Cá", "Cua", "Tôm"];

    /// <summary>The wire name of <paramref name="animal"/>.</summary>
    public static string NameOf(Animal animal) => WireNames[Index(animal)];

    /// <summary>The Vietnamese name of <paramref name="animal"/>.</summary>
    public static string WordOf(Animal animal) => Words[Index(animal)];

    /// <summary>The animal a wire name names, compared exactly (lower case, nothing around it); false for anything else.</summary>
    public static bool TryAnimal(string? name, out Animal animal)
    {
        for (var i = 0; i < WireNames.Count; i++)
        {
            if (string.Equals(WireNames[i], name, StringComparison.Ordinal))
            {
                animal = (Animal)i;
                return true;
            }
        }

        animal = default;
        return false;
    }

    /// <summary>The gate a bet on <paramref name="animal"/> is stored under (<c>game.live_bet.gate</c>): 1..6.</summary>
    public static short GateOf(Animal animal) => (short)(Index(animal) + 1);

    /// <summary>The animal of a stored gate; false for a gate that is not one of the six.</summary>
    public static bool TryAnimalOfGate(short gate, out Animal animal)
    {
        if (gate is >= 1 and <= 6)
        {
            animal = (Animal)(gate - 1);
            return true;
        }

        animal = default;
        return false;
    }

    /// <summary>
    /// The three dice of a Dealer result as <c>game.live_round.result_raw</c> keeps it — exactly three wire names joined by <c>-</c>, in the
    /// order the upstream sent them (<c>gourd-gourd-chicken</c>; docs/THIET-KE-LIVE.md §4.3, all 632 rounds measured on prod 2026-11-12).
    /// Null for anything else: never read on a guess.
    /// </summary>
    public static Dice? DiceOf(string? resultRaw)
    {
        if (resultRaw is null || resultRaw.Length > MostResultLength)
        {
            return null;
        }

        var parts = resultRaw.Split('-');
        if (parts.Length != 3
            || !TryAnimal(parts[0], out var first)
            || !TryAnimal(parts[1], out var second)
            || !TryAnimal(parts[2], out var third))
        {
            return null;
        }

        return new Dice(first, second, third);
    }

    private static int Index(Animal animal) =>
        BauCua.Gates.IsValid((int)animal)
            ? (int)animal
            : throw new ArgumentOutOfRangeException(nameof(animal), animal, "An animal is one of the six (0 to 5).");
}
